// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Diagnostics;
using System.Drawing;
using FerroUI.Host.Interop;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

/// <summary>
/// Top-level WinForms window backed by native <see cref="FerroWindow"/>,
/// <see cref="FerroRenderTarget"/>, and a 5-band <see cref="FerroRetainedSceneTree"/>.
/// Implements both <see cref="ILibreWindow"/> and <see cref="ILibreCustomCursorWindow"/>.
/// </summary>
public sealed class FerroLibreWindow : ILibreWindow, ILibreCustomCursorWindow, ILibreModalWindow
{
    private readonly FerroWindowService _service;
    private readonly FerroDispatcher _dispatcher;
    private readonly ILibreHandleRegistry _handles;
    private readonly ILibreWindowEvents _events;
    private readonly FerroHostRuntime _runtime;
    private readonly FerroWindow _nativeWindow;
    private readonly FerroRenderTarget _renderTarget;
    private readonly FerroRetainedSceneTree _sceneTree = new();
    private readonly long _startTimestamp = Stopwatch.GetTimestamp();

    private string _title;
    private LibreHandle _owner;
    private LibreRectangle _bounds;
    private LibreWindowState _state;
    private bool _visible;
    private bool _enabled = true;
    private bool _topMost;
    private LibreWindowBorder _border;
    private bool _showInTaskbar;
    private bool _canMinimize;
    private bool _canMaximize;
    private bool _canClose;
    private double _opacity;
    private double _dpiScale;
    private double _framebufferScale;
    private LibreCursorShape _cursorShape = LibreCursorShape.Arrow;
    private bool _cursorVisible = true;
    private LibreSize _minimumSize;
    private LibreSize _maximumSize;
    private readonly LibreRectangle[] _pendingDirtyRects = new LibreRectangle[64];
    private readonly LibreRectangle[] _presentDirtyScratch = new LibreRectangle[64];
    private int _pendingDirtyCount;
    private bool _fullDirty;
    private bool _boundsSyncPending;
    private bool _paintPending;
    private bool _hasPresentedFrame;
    private bool _isPresenting;
    private bool _modalActive;
    private FerroLibreWindow? _disabledModalOwner;
    private bool _imeActive;
    private bool _closedNotified;
    private int _disposed;

    internal FerroLibreWindow(
        FerroWindowService service,
        FerroDispatcher dispatcher,
        ILibreHandleRegistry handles,
        FerroHostRuntime runtime,
        in LibreWindowCreateOptions options,
        ILibreWindowEvents events)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _handles = handles ?? throw new ArgumentNullException(nameof(handles));
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _events = events ?? throw new ArgumentNullException(nameof(events));

        _title = options.Title ?? string.Empty;
        _owner = options.Owner;
        _bounds = options.Bounds;
        _state = options.InitialState;
        _visible = options.Options.HasFlag(LibreWindowOptions.Visible);
        _topMost = options.Options.HasFlag(LibreWindowOptions.TopMost);
        _showInTaskbar = options.ShowInTaskbar;
        _canMinimize = options.CanMinimize;
        _canMaximize = options.CanMaximize;
        _canClose = options.CanClose;
        _opacity = Math.Clamp(options.Opacity, 0d, 1d);
        CoordinateMode = options.CoordinateMode;
        _dpiScale = double.IsFinite(options.InitialDpiScale) && options.InitialDpiScale > 0d
            ? options.InitialDpiScale
            : 1d;
        _framebufferScale = _dpiScale;
        _minimumSize = options.MinimumSize;
        _maximumSize = options.MaximumSize;
        _border = ResolveInitialBorder(options.Options);

        FerroHostWindowFlags flags = FerroHostWindowFlags.None;
        if (options.Options.HasFlag(LibreWindowOptions.Resizable))
        {
            flags |= FerroHostWindowFlags.Resizable;
        }

        if (_canMinimize)
        {
            flags |= FerroHostWindowFlags.Minimizable;
        }

        if (_canMaximize)
        {
            flags |= FerroHostWindowFlags.Maximizable;
        }

        if (_visible)
        {
            flags |= FerroHostWindowFlags.Visible;
        }

        if (_topMost)
        {
            flags |= FerroHostWindowFlags.Topmost;
        }

        if (_showInTaskbar)
        {
            flags |= FerroHostWindowFlags.ShowInTaskbar;
        }

        if (_bounds.X != 0 || _bounds.Y != 0)
        {
            flags |= FerroHostWindowFlags.HasPosition;
        }

        if (options.Options.HasFlag(LibreWindowOptions.Popup))
        {
            flags |= FerroHostWindowFlags.Popup | FerroHostWindowFlags.NonActivating;
        }

        if (options.Options.HasFlag(LibreWindowOptions.InputTransparent))
        {
            flags |= FerroHostWindowFlags.InputTransparent;
        }

        if (options.Options.HasFlag(LibreWindowOptions.ToolWindow) && options.Options.HasFlag(LibreWindowOptions.Popup))
        {
            flags |= FerroHostWindowFlags.Transparent;
        }

        FerroHostWindowDecorations decorations = ToFerroDecorations(_border);
        float initialW = Math.Max(1, _bounds.Width);
        float initialH = Math.Max(1, _bounds.Height);

        _runtime.EnsureInitialized();
        _nativeWindow = CreateNativeWindow(_runtime.EventLoop, _title, initialW, initialH, flags, decorations, _state, _bounds, _minimumSize, _maximumSize);
        try
        {
            _renderTarget = _runtime.Compositor.CreateWindowTarget(_nativeWindow);
        }
        catch
        {
            _nativeWindow.Dispose();
            throw;
        }

        try
        {
            SyncMetricsFromNative();
            if (_opacity < 0.999d)
            {
                _nativeWindow.SetOpacity((float)_opacity);
            }

            if (!_owner.IsNull && _handles.TryGet(_owner, out FerroLibreWindow? ownerWindow))
            {
                _nativeWindow.SetParent(ownerWindow._nativeWindow);
            }

            Handle = _handles.Allocate(this, LibreHandleKind.Window);
            _dispatcher.RegisterWindowHandler(_nativeWindow.Handle, OnNativeEvent);
            _sceneTree.EnsureRootInitialized(new LibreRectangle(0, 0, Math.Max(1, _bounds.Width), Math.Max(1, _bounds.Height)));
        }
        catch
        {
            _renderTarget.Dispose();
            _nativeWindow.Dispose();
            throw;
        }
    }

    public LibreHandle Handle { get; }

    public ulong NativeWindowHandle => _nativeWindow.IsDisposed ? FerroHostConstants.HandleNull : _nativeWindow.Handle;

    public FerroWindow NativeWindow => _nativeWindow;

    public FerroRenderTarget RenderTarget => _renderTarget;

    public FerroRetainedSceneTree SceneTree => _sceneTree;

    public FerroHostFrameStats LastFrameStats { get; private set; }

    internal FerroDispatcher Dispatcher => _dispatcher;

    internal bool HasPendingPaint => _paintPending && Volatile.Read(ref _disposed) == 0;

    public string Title
    {
        get => _title;
        set
        {
            ThrowIfDisposed();
            string normalized = value ?? string.Empty;
            if (string.Equals(_title, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _title = normalized;
            _nativeWindow.SetTitle(normalized);
        }
    }

    public LibreHandle Owner
    {
        get => _owner;
        set
        {
            ThrowIfDisposed();
            if (_owner == value)
            {
                return;
            }

            _owner = value;
            FerroWindow? parent = !value.IsNull && _handles.TryGet(value, out FerroLibreWindow? ownerWindow)
                ? ownerWindow._nativeWindow
                : null;
            _nativeWindow.SetParent(parent);
        }
    }

    public LibreRectangle Bounds
    {
        get => _bounds;
        set
        {
            ThrowIfDisposed();
            if (_bounds == value)
            {
                return;
            }

            _bounds = value;
            LibreRectangle nativeBounds = LibreWindowCoordinates.ToNative(value, CoordinateMode, _dpiScale, _framebufferScale);
            _nativeWindow.SetPosition(nativeBounds.X, nativeBounds.Y);
            if (nativeBounds.Width > 0 && nativeBounds.Height > 0)
            {
                _nativeWindow.SetSize(nativeBounds.Width, nativeBounds.Height);
                uint physW = (uint)Math.Max(1, (int)Math.Round(nativeBounds.Width * _framebufferScale, MidpointRounding.AwayFromZero));
                uint physH = (uint)Math.Max(1, (int)Math.Round(nativeBounds.Height * _framebufferScale, MidpointRounding.AwayFromZero));
                _renderTarget.Resize(physW, physH, (float)_framebufferScale);
            }
        }
    }

    public LibreWindowState State
    {
        get => _state;
        set
        {
            ThrowIfDisposed();
            if (_state == value)
            {
                return;
            }

            _state = value;
            _nativeWindow.SetState(FerroInputTranslator.ToFerroWindowState(value));
        }
    }

    public bool Visible => _visible;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            ThrowIfDisposed();
            if (_enabled == value)
            {
                return;
            }

            _enabled = value;
            _nativeWindow.SetEnabled(value);
        }
    }

    public bool TopMost
    {
        get => _topMost;
        set
        {
            ThrowIfDisposed();
            if (_topMost == value)
            {
                return;
            }

            _topMost = value;
            _nativeWindow.SetTopmost(value);
        }
    }

    public LibreWindowBorder Border
    {
        get => _border;
        set
        {
            ThrowIfDisposed();
            if (_border == value)
            {
                return;
            }

            _border = value;
            _nativeWindow.SetDecorations(ToFerroDecorations(value));
        }
    }

    public bool ShowInTaskbar
    {
        get => _showInTaskbar;
        set
        {
            ThrowIfDisposed();
            if (_showInTaskbar == value)
            {
                return;
            }

            _showInTaskbar = value;
            _nativeWindow.SetChromeFlags(
                FerroHostWindowFlags.ShowInTaskbar,
                value ? FerroHostWindowFlags.ShowInTaskbar : FerroHostWindowFlags.None);
        }
    }

    public bool CanMinimize
    {
        get => _canMinimize;
        set
        {
            ThrowIfDisposed();
            if (_canMinimize == value)
            {
                return;
            }

            _canMinimize = value;
            _nativeWindow.SetChromeFlags(
                FerroHostWindowFlags.Minimizable,
                value ? FerroHostWindowFlags.Minimizable : FerroHostWindowFlags.None);
        }
    }

    public bool CanMaximize
    {
        get => _canMaximize;
        set
        {
            ThrowIfDisposed();
            if (_canMaximize == value)
            {
                return;
            }

            _canMaximize = value;
            _nativeWindow.SetChromeFlags(
                FerroHostWindowFlags.Maximizable,
                value ? FerroHostWindowFlags.Maximizable : FerroHostWindowFlags.None);
        }
    }

    public bool CanClose
    {
        get => _canClose;
        set
        {
            ThrowIfDisposed();
            _canClose = value;
        }
    }

    public double Opacity
    {
        get => _opacity;
        set
        {
            ThrowIfDisposed();
            double clamped = Math.Clamp(value, 0d, 1d);
            if (Math.Abs(_opacity - clamped) < 0.0001d)
            {
                return;
            }

            _opacity = clamped;
            _nativeWindow.SetOpacity((float)clamped);
        }
    }

    public LibreWindowCoordinateMode CoordinateMode { get; }

    public double FramebufferScale => _framebufferScale;

    public double DpiScale => _dpiScale;

    public FerroHostRawHandles GetRawHandles()
    {
        ThrowIfDisposed();
        return _nativeWindow.GetRawHandles();
    }

    public void SetZOrder(LibreWindowZOrder value)
    {
        ThrowIfDisposed();
        if (!_visible)
        {
            return;
        }

        _nativeWindow.SetZOrder(value switch
        {
            LibreWindowZOrder.Back => FerroHostZOrderMode.Back,
            _ => FerroHostZOrderMode.FrontNoActivate,
        });
    }

    public void SetCursor(LibreCursorShape shape)
    {
        ThrowIfDisposed();
        _cursorShape = shape;
        if (_cursorVisible)
        {
            _nativeWindow.SetCursor(FerroInputTranslator.TranslateCursor(shape));
        }
    }

    public void SetCursorVisible(bool visible)
    {
        ThrowIfDisposed();
        if (_cursorVisible == visible)
        {
            return;
        }

        _cursorVisible = visible;
        _nativeWindow.SetCursor(visible
            ? FerroInputTranslator.TranslateCursor(_cursorShape)
            : FerroHostStandardCursor.None);
    }

    public void SetCustomCursor(ReadOnlySpan<byte> rgbaPixels, int width, int height, int hotspotX, int hotspotY)
    {
        ThrowIfDisposed();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        int expectedLength = checked(checked(width * height) * 4);
        if (rgbaPixels.Length != expectedLength)
        {
            throw new ArgumentException(
                $"Custom cursor RGBA8 data must be exactly {expectedLength} bytes.",
                nameof(rgbaPixels));
        }

        _nativeWindow.SetCustomCursorRgba((uint)width, (uint)height, hotspotX, hotspotY, rgbaPixels);
    }

    public void SetImeRect(float x, float y, float width, float height)
    {
        ThrowIfDisposed();
        _nativeWindow.SetImeRect(x, y, width, height);
    }

    public void SetSizeConstraints(LibreSize minimum, LibreSize maximum)
    {
        ThrowIfDisposed();
        _minimumSize = minimum;
        _maximumSize = maximum;
        _nativeWindow.SetSizeConstraints(
            Math.Max(0, minimum.Width),
            Math.Max(0, minimum.Height),
            Math.Max(0, maximum.Width),
            Math.Max(0, maximum.Height));
    }

    public void SetIcons(IReadOnlyList<LibreWindowIcon> icons)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(icons);

        if (icons.Count == 0)
        {
            return;
        }

        // Select the icon closest to 32x32 (standard taskbar/titlebar size).
        LibreWindowIcon best = icons[0];
        int bestScore = Math.Abs(best.Width - 32) + Math.Abs(best.Height - 32);
        for (int i = 1; i < icons.Count; i++)
        {
            int score = Math.Abs(icons[i].Width - 32) + Math.Abs(icons[i].Height - 32);
            if (score < bestScore)
            {
                best = icons[i];
                bestScore = score;
            }
        }

        if (best.Width <= 0 || best.Height <= 0 || best.PixelByteLength < checked(best.Width * best.Height * 4))
        {
            return;
        }

        byte[] rented = ArrayPool<byte>.Shared.Rent(best.PixelByteLength);
        try
        {
            Span<byte> pixels = rented.AsSpan(0, best.PixelByteLength);
            best.CopyPixelsTo(pixels);
            _nativeWindow.SetIconRgba((uint)best.Width, (uint)best.Height, pixels);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    public void Show()
    {
        ThrowIfDisposed();
        _visible = true;
        _nativeWindow.Show();
        RequestPaint(dirtyRectangle: null);
    }

    public void Hide()
    {
        ThrowIfDisposed();
        _visible = false;
        _nativeWindow.Hide();
    }

    public void Activate()
    {
        ThrowIfDisposed();
        if (!_visible)
        {
            _visible = true;
            _nativeWindow.Show();
        }

        _nativeWindow.Activate();
    }

    bool ILibreModalWindow.BeginModalDialog()
    {
        if (!_runtime.Options.EnableNativeModalSessions)
        {
            return false;
        }

        ThrowIfDisposed();
        if (_modalActive)
        {
            return true;
        }

        _modalActive = true;
        if (!_owner.IsNull && _handles.TryGet(_owner, out FerroLibreWindow? ownerWindow) && Volatile.Read(ref ownerWindow._disposed) == 0)
        {
            if (ownerWindow.Enabled)
            {
                ownerWindow.Enabled = false;
                _disabledModalOwner = ownerWindow;
            }
        }

        _nativeWindow.Activate();
        return true;
    }

    void ILibreModalWindow.ReleaseModalDialog(Action completed)
    {
        ArgumentNullException.ThrowIfNull(completed);
        ReleaseModalOwnerIfNeeded();
        if (_dispatcher.CheckAccess())
        {
            completed();
        }
        else
        {
            _dispatcher.Post(completed);
        }
    }

    private void ReleaseModalOwnerIfNeeded()
    {
        _modalActive = false;
        FerroLibreWindow? owner = Interlocked.Exchange(ref _disabledModalOwner, null);
        if (owner is not null && Volatile.Read(ref owner._disposed) == 0)
        {
            owner.Enabled = true;
            owner.Activate();
        }
    }

    public void RequestPaint(LibreRectangle? dirtyRectangle)
        => EnqueueDirtyPaint(dirtyRectangle, requestNativeRedraw: false);

    /// <summary>
    /// Schedules a lightweight retained-tree bounds synchronization pass without enqueueing
    /// dirty paint rectangles (opaque child translations move via <c>SetBounds</c> on the GPU).
    /// </summary>
    public void RequestBoundsSync()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (!_hasPresentedFrame)
        {
            EnqueueDirtyPaint(dirtyRectangle: null, requestNativeRedraw: false);
            return;
        }

        _boundsSyncPending = true;
        bool wasPending = _paintPending;
        _paintPending = true;
        if (!wasPending || !_dispatcher.CheckAccess())
        {
            _dispatcher.Wake();
        }
    }

    private void EnqueueDirtyPaint(LibreRectangle? dirtyRectangle, bool requestNativeRedraw)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (dirtyRectangle is null || _fullDirty)
        {
            _fullDirty = true;
            _pendingDirtyCount = 0;
        }
        else
        {
            LibreRectangle rect = dirtyRectangle.Value;
            if (rect.Width > 0 && rect.Height > 0)
            {
                bool merged = false;
                for (int i = 0; i < _pendingDirtyCount; i++)
                {
                    if (FerroRetainedSceneTree.Intersects(_pendingDirtyRects[i], rect))
                    {
                        _pendingDirtyRects[i] = Union(_pendingDirtyRects[i], rect);
                        merged = true;
                        break;
                    }
                }

                if (!merged)
                {
                    if (_pendingDirtyCount < _pendingDirtyRects.Length)
                    {
                        _pendingDirtyRects[_pendingDirtyCount++] = rect;
                    }
                    else
                    {
                        // Merge into the existing dirty rect that produces the smallest area expansion,
                        // avoiding a catastrophic fallback to full-window repaint.
                        int bestIndex = 0;
                        long bestDelta = long.MaxValue;
                        for (int i = 0; i < _pendingDirtyCount; i++)
                        {
                            LibreRectangle candidate = Union(_pendingDirtyRects[i], rect);
                            long oldArea = (long)_pendingDirtyRects[i].Width * _pendingDirtyRects[i].Height;
                            long newArea = (long)candidate.Width * candidate.Height;
                            long delta = newArea - oldArea;
                            if (delta < bestDelta)
                            {
                                bestDelta = delta;
                                bestIndex = i;
                            }
                        }

                        _pendingDirtyRects[bestIndex] = Union(_pendingDirtyRects[bestIndex], rect);
                    }
                }
            }
        }

        bool wasPending = _paintPending;
        _paintPending = true;
        if (requestNativeRedraw)
        {
            _nativeWindow.RequestRedraw();
        }

        if (!wasPending || !_dispatcher.CheckAccess())
        {
            _dispatcher.Wake();
        }
    }

    public void PresentPendingPaint()
    {
        if (Volatile.Read(ref _disposed) != 0 || !_paintPending || !_visible || _isPresenting)
        {
            return;
        }

        _isPresenting = true;
        try
        {
            LibreRectangle surfaceBounds = new(0, 0, Math.Max(1, _bounds.Width), Math.Max(1, _bounds.Height));
            ReadOnlyMemory<LibreRectangle> dirtyRectsMemory;
            LibreRectangle dirtyUnion;
            if (_fullDirty || (_pendingDirtyCount == 0 && !_boundsSyncPending))
            {
                dirtyUnion = surfaceBounds;
                _presentDirtyScratch[0] = surfaceBounds;
                dirtyRectsMemory = _presentDirtyScratch.AsMemory(0, 1);
            }
            else if (_pendingDirtyCount == 0)
            {
                // Pure bounds/location sync pass: 0 dirty rects so unchanged controls skip OnPaint!
                dirtyUnion = default;
                dirtyRectsMemory = ReadOnlyMemory<LibreRectangle>.Empty;
            }
            else
            {
                dirtyUnion = _pendingDirtyRects[0];
                _presentDirtyScratch[0] = _pendingDirtyRects[0];
                for (int i = 1; i < _pendingDirtyCount; i++)
                {
                    _presentDirtyScratch[i] = _pendingDirtyRects[i];
                    dirtyUnion = Union(dirtyUnion, _pendingDirtyRects[i]);
                }

                dirtyRectsMemory = _presentDirtyScratch.AsMemory(0, _pendingDirtyCount);
            }

            _pendingDirtyCount = 0;
            _fullDirty = false;
            _boundsSyncPending = false;
            _paintPending = false;

            SyncImeFromEvents();

            FerroRetainedPaintFrame frame = _sceneTree.BeginFrame(
                surfaceBounds,
                dirtyUnion,
                graphicsSurfaceFactory: null,
                renderer: _runtime.Renderer,
                scale: _framebufferScale,
                dirtyRectangles: dirtyRectsMemory);
            try
            {
                _events.PaintRequested(frame);
            }
            finally
            {
                frame.Complete();
            }

            double timestampSec = Stopwatch.GetElapsedTime(_startTimestamp).TotalSeconds;
            LastFrameStats = _sceneTree.FlushAndRender(_runtime.Compositor, _renderTarget, timestampSec);
            _hasPresentedFrame = true;
        }
        finally
        {
            _isPresenting = false;
        }
    }

    private void SyncImeFromEvents()
    {
        if (_events is not ILibreTextInputEvents textInput)
        {
            return;
        }

        if (textInput.TryGetTextInput(out LibreTextInput info))
        {
            if (!_imeActive)
            {
                _imeActive = true;
                _nativeWindow.SetImeActive(true);
            }

            _nativeWindow.SetImeRect(
                (float)info.CaretX,
                (float)info.CaretY,
                MathF.Max(1f, (float)info.CaretWidth),
                MathF.Max(1f, (float)info.CaretHeight));
        }
        else if (_imeActive)
        {
            _imeActive = false;
            _nativeWindow.SetImeActive(false);
        }
    }

    public int HitTestPoint(float x, float y, Span<FerroHostHitResult> buffer)
    {
        ThrowIfDisposed();
        return _renderTarget.HitTestPoint(x, y, buffer);
    }

    public byte[] ReadPixelsRgba(out uint width, out uint height, out uint stride)
    {
        ThrowIfDisposed();
        return _renderTarget.ReadPixelsRgba(out width, out height, out stride);
    }

    public byte[] EncodePng()
    {
        ThrowIfDisposed();
        return _renderTarget.EncodePng();
    }

    /// <summary>
    /// Attaches or rebinds an externally owned OS surface (Android <c>ANativeWindow*</c>,
    /// iOS <c>CAMetalLayer*</c>, or Browser <c>&lt;canvas&gt;</c>) via Host C-ABI v1.3 slot 65
    /// without destroying the retained 5-band scene tree.
    /// </summary>
    public void AttachExternalSurface(
        in FerroHostRawHandles rawHandles,
        uint physicalWidth,
        uint physicalHeight,
        float scaleFactor)
    {
        ThrowIfDisposed();
        uint w = Math.Max(1u, physicalWidth);
        uint h = Math.Max(1u, physicalHeight);
        float s = float.IsFinite(scaleFactor) && scaleFactor is > 0f and <= 8f ? scaleFactor : 1f;
        _renderTarget.SetRawHandle(rawHandles, w, h, s);
        NotifyExternalResize(w, h, s);
    }

    /// <summary>
    /// Detaches the external surface (e.g. Android <c>surfaceDestroyed</c>) while preserving
    /// the entire retained visual tree for instant rebind on <c>surfaceCreated</c>.
    /// </summary>
    public void DetachExternalSurface()
    {
        ThrowIfDisposed();
        _renderTarget.SetRawHandle(null, 1u, 1u, (float)_framebufferScale);
    }

    /// <summary>Updates window bounds/DPI and queues a full repaint after an external host viewport change.</summary>
    public void NotifyExternalResize(uint physicalWidth, uint physicalHeight, float scaleFactor)
    {
        ThrowIfDisposed();
        float s = float.IsFinite(scaleFactor) && scaleFactor is > 0f and <= 8f ? scaleFactor : 1f;
        _framebufferScale = s;
        _dpiScale = s;
        int logicalW = Math.Max(1, (int)Math.Round(physicalWidth / (double)s, MidpointRounding.AwayFromZero));
        int logicalH = Math.Max(1, (int)Math.Round(physicalHeight / (double)s, MidpointRounding.AwayFromZero));
        _bounds = new LibreRectangle(0, 0, logicalW, logicalH);
        _renderTarget.Resize(Math.Max(1u, physicalWidth), Math.Max(1u, physicalHeight), s);
        _events.PresentationScaleChanged(s);
        _events.BoundsChanged(_bounds);
        RequestPaint(dirtyRectangle: null);
    }

    public FerroHostInsets GetInsets()
    {
        ThrowIfDisposed();
        return _nativeWindow.GetInsets();
    }

    public void SetTextInputOptions(in FerroHostTextInputOptions options)
    {
        ThrowIfDisposed();
        _nativeWindow.SetTextInputOptions(in options);
    }

    public void SetBackHandled(bool canGoBack)
    {
        ThrowIfDisposed();
        _nativeWindow.SetBackHandled(canGoBack);
    }

    public void TriggerHapticFeedback(uint actionCode = 0u, uint feedbackType = 3u)
    {
        ThrowIfDisposed();
        _nativeWindow.TriggerHapticFeedback(actionCode, feedbackType);
    }

    internal Graphics CreateTransientGraphics(LibrePoint origin, LibreRectangle clipRectangle)
    {
        ThrowIfDisposed();
        int width = Math.Max(1, clipRectangle.Width > 0 ? clipRectangle.Width : _bounds.Width);
        int height = Math.Max(1, clipRectangle.Height > 0 ? clipRectangle.Height : _bounds.Height);
        FerroGraphicsSurface surface = FerroGraphicsSurface.CreateBitmapBacked(
            width,
            height,
            onDispose: committed =>
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return;
                }

                FerroBitmap? bitmap = committed.UploadToFerroBitmap(_runtime.Renderer);
                _sceneTree.ReplaceTransientBitmap(bitmap);
                _sceneTree.CommitTransientDrawList(sink =>
                {
                    if (bitmap is not null)
                    {
                        sink.Writer.DrawBitmap(
                            bitmap,
                            0f,
                            0f,
                            committed.Width,
                            committed.Height,
                            origin.X,
                            origin.Y,
                            width,
                            height);
                    }
                });
                double timestampSec = Stopwatch.GetElapsedTime(_startTimestamp).TotalSeconds;
                LastFrameStats = _sceneTree.FlushAndRender(_runtime.Compositor, _renderTarget, timestampSec);
            });
        return surface.Graphics;
    }

    internal Graphics CreateAdornerGraphics(
        LibreAdornerId adorner,
        LibreRectangle bounds,
        LibreRectangle clipRectangle)
    {
        ThrowIfDisposed();
        int width = Math.Max(1, bounds.Width);
        int height = Math.Max(1, bounds.Height);
        FerroGraphicsSurface surface = FerroGraphicsSurface.CreateBitmapBacked(
            width,
            height,
            onDispose: committed =>
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return;
                }

                FerroBitmap? bitmap = committed.UploadToFerroBitmap(_runtime.Renderer);
                _sceneTree.CommitAdorner(
                    adorner,
                    bounds,
                    clipRectangle,
                    sink =>
                    {
                        if (bitmap is not null)
                        {
                            sink.Writer.DrawBitmap(
                                bitmap,
                                0f,
                                0f,
                                committed.Width,
                                committed.Height,
                                0f,
                                0f,
                                bounds.Width,
                                bounds.Height);
                        }
                    },
                    bitmap);
                double timestampSec = Stopwatch.GetElapsedTime(_startTimestamp).TotalSeconds;
                LastFrameStats = _sceneTree.FlushAndRender(_runtime.Compositor, _renderTarget, timestampSec);
            });
        return surface.Graphics;
    }

    internal void RemoveAdorner(LibreAdornerId adorner)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (_sceneTree.RemoveAdorner(adorner))
        {
            double timestampSec = Stopwatch.GetElapsedTime(_startTimestamp).TotalSeconds;
            LastFrameStats = _sceneTree.FlushAndRender(_runtime.Compositor, _renderTarget, timestampSec);
            _hasPresentedFrame = true;
        }
    }

    internal void ApplyReversibleOperations(IReadOnlyList<FerroReversibleDrawingOperation> operations)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        _sceneTree.UpdateReversibleOperations(new LibrePoint(_bounds.X, _bounds.Y), operations);
        double timestampSec = Stopwatch.GetElapsedTime(_startTimestamp).TotalSeconds;
        LastFrameStats = _sceneTree.FlushAndRender(_runtime.Compositor, _renderTarget, timestampSec);
    }

    public void Close()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (!_events.Closing())
        {
            return;
        }

        Dispose();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _paintPending = false;
        _visible = false;
        ReleaseModalOwnerIfNeeded();
        if (!_nativeWindow.IsDisposed)
        {
            _dispatcher.UnregisterWindowHandler(_nativeWindow.Handle);
        }

        _service.UnregisterWindow(this);
        _handles.Release(Handle);
        _sceneTree.Dispose();
        _renderTarget.Dispose();
        _nativeWindow.Dispose();

        if (!_closedNotified)
        {
            _closedNotified = true;
            _events.Closed();
        }
    }

    private void OnNativeEvent(FerroHostEventRecord record)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        switch (record.Kind)
        {
            case FerroHostEventKind.Resized:
            {
                FerroEventReader.UnpackResized(
                    in record,
                    out float logicalW,
                    out float logicalH,
                    out int physicalW,
                    out int physicalH,
                    out _);
                int w = CoordinateMode == LibreWindowCoordinateMode.DevicePixels && physicalW > 0
                    ? physicalW
                    : Math.Max(1, (int)Math.Round(logicalW, MidpointRounding.AwayFromZero));
                int h = CoordinateMode == LibreWindowCoordinateMode.DevicePixels && physicalH > 0
                    ? physicalH
                    : Math.Max(1, (int)Math.Round(logicalH, MidpointRounding.AwayFromZero));
                _bounds = _bounds with { Width = w, Height = h };
                uint targetW = physicalW > 0 ? (uint)physicalW : (uint)Math.Max(1, (int)Math.Round(logicalW * _framebufferScale, MidpointRounding.AwayFromZero));
                uint targetH = physicalH > 0 ? (uint)physicalH : (uint)Math.Max(1, (int)Math.Round(logicalH * _framebufferScale, MidpointRounding.AwayFromZero));
                _renderTarget.Resize(targetW, targetH, (float)_framebufferScale);
                _events.BoundsChanged(_bounds);
                EnqueueDirtyPaint(dirtyRectangle: null, requestNativeRedraw: false);
                return;
            }

            case FerroHostEventKind.Moved:
            {
                FerroEventReader.UnpackMoved(in record, out int x, out int y);
                _bounds = _bounds with { X = x, Y = y };
                _events.BoundsChanged(_bounds);
                return;
            }

            case FerroHostEventKind.ScaleFactorChanged:
            {
                FerroEventReader.UnpackScaleFactorChanged(
                    in record,
                    out double scale,
                    out float newW,
                    out float newH);
                if (double.IsFinite(scale) && scale > 0d && scale <= 8d)
                {
                    _framebufferScale = scale;
                    if (CoordinateMode == LibreWindowCoordinateMode.DevicePixels)
                    {
                        _dpiScale = scale;
                    }

                    if (newW > 0f && newH > 0f)
                    {
                        _bounds = _bounds with
                        {
                            Width = Math.Max(1, (int)Math.Round(newW, MidpointRounding.AwayFromZero)),
                            Height = Math.Max(1, (int)Math.Round(newH, MidpointRounding.AwayFromZero)),
                        };
                    }

                    uint targetW = (uint)Math.Max(1, (int)Math.Round(_bounds.Width * _framebufferScale, MidpointRounding.AwayFromZero));
                    uint targetH = (uint)Math.Max(1, (int)Math.Round(_bounds.Height * _framebufferScale, MidpointRounding.AwayFromZero));
                    _renderTarget.Resize(targetW, targetH, (float)_framebufferScale);
                    _events.PresentationScaleChanged(scale);
                    EnqueueDirtyPaint(dirtyRectangle: null, requestNativeRedraw: false);
                }

                return;
            }

            case FerroHostEventKind.CloseRequested:
            {
                if (_canClose && _events.Closing())
                {
                    Dispose();
                }

                return;
            }

            case FerroHostEventKind.RedrawRequested:
            {
                FerroEventReader.UnpackRedrawRect(in record, out float dx, out float dy, out float dw, out float dh);
                if (dw > 0f && dh > 0f)
                {
                    LibreRectangle dirty = new(
                        (int)Math.Floor(dx),
                        (int)Math.Floor(dy),
                        Math.Max(1, (int)Math.Ceiling(dw)),
                        Math.Max(1, (int)Math.Ceiling(dh)));
                    EnqueueDirtyPaint(dirty, requestNativeRedraw: false);
                }
                else if (!_hasPresentedFrame)
                {
                    EnqueueDirtyPaint(dirtyRectangle: null, requestNativeRedraw: false);
                }
                else if (!_paintPending && _visible && !_isPresenting)
                {
                    // Retained compositor already holds all control layers; re-present without invalidating every control.
                    double ts = Stopwatch.GetElapsedTime(_startTimestamp).TotalSeconds;
                    LastFrameStats = _runtime.Compositor.RenderFrame(_renderTarget, ts);
                }

                return;
            }

            case FerroHostEventKind.Ime:
            {
                if (!_enabled)
                {
                    return;
                }

                FerroEventReader.UnpackIme(in record, out FerroHostImeKind imeKind, out int caretStart, out _);
                string text = record.TextLen > 0u ? FerroEventReader.DecodeInlineString(in record) : string.Empty;
                if (imeKind == FerroHostImeKind.Preedit && _events is ILibreTextInputEvents preeditEvents)
                {
                    preeditEvents.SetComposition(text, caretStart);
                    return;
                }

                if (imeKind == FerroHostImeKind.Disabled && _events is ILibreTextInputEvents disabledEvents)
                {
                    disabledEvents.SetComposition(string.Empty, -1);
                    return;
                }

                if (imeKind == FerroHostImeKind.Commit)
                {
                    if (_events is ILibreTextInputEvents commitEvents)
                    {
                        commitEvents.SetComposition(string.Empty, -1);
                    }

                    if (text.Length > 0)
                    {
                        LibreInputEvent commitInput = new(
                            LibreInputEventKind.TextInput,
                            Environment.TickCount64,
                            LibreInputModifiers.None,
                            default,
                            text,
                            default,
                            default,
                            LibrePointerButton.None);
                        _events.Input(in commitInput);
                    }
                }

                return;
            }

            case FerroHostEventKind.WindowStateChanged:
            {
                FerroEventReader.UnpackWindowStateChanged(in record, out FerroHostWindowState ferroState, out _);
                LibreWindowState next = FerroInputTranslator.TranslateWindowState(ferroState);
                if (_state != next)
                {
                    _state = next;
                    _events.StateChanged(next);
                }

                return;
            }

            case FerroHostEventKind.Destroyed:
            {
                Dispose();
                return;
            }

            case FerroHostEventKind.Suspended:
            case FerroHostEventKind.MemoryWarning:
                return;

            case FerroHostEventKind.ThemeChanged:
            {
                EnqueueDirtyPaint(dirtyRectangle: null, requestNativeRedraw: false);
                return;
            }

            default:
            {
                if (!_enabled && record.Kind is FerroHostEventKind.Key
                    or FerroHostEventKind.TextInput
                    or FerroHostEventKind.PointerMoved
                    or FerroHostEventKind.PointerButton
                    or FerroHostEventKind.PointerWheel
                    or FerroHostEventKind.Touch
                    or FerroHostEventKind.PinchGesture)
                {
                    return;
                }

                if (FerroInputTranslator.TryTranslateInputEvent(
                        in record,
                        CoordinateMode,
                        _dpiScale,
                        _framebufferScale,
                        out LibreInputEvent inputEvent))
                {
                    _events.Input(in inputEvent);
                    if (record.Kind is FerroHostEventKind.Focused or FerroHostEventKind.Key or FerroHostEventKind.PointerButton)
                    {
                        SyncImeFromEvents();
                    }
                }

                return;
            }
        }
    }

    private void SyncMetricsFromNative()
    {
        try
        {
            FerroHostWindowMetrics metrics = _nativeWindow.GetMetrics();
            if (metrics.ScaleFactor is > 0f and <= 8f)
            {
                _framebufferScale = metrics.ScaleFactor;
                if (CoordinateMode == LibreWindowCoordinateMode.DevicePixels)
                {
                    _dpiScale = metrics.ScaleFactor;
                }
            }

            if (metrics.LogicalWidth > 0f && metrics.LogicalHeight > 0f)
            {
                int w = CoordinateMode == LibreWindowCoordinateMode.DevicePixels && metrics.PhysicalWidth > 0
                    ? (int)metrics.PhysicalWidth
                    : Math.Max(1, (int)Math.Round(metrics.LogicalWidth, MidpointRounding.AwayFromZero));
                int h = CoordinateMode == LibreWindowCoordinateMode.DevicePixels && metrics.PhysicalHeight > 0
                    ? (int)metrics.PhysicalHeight
                    : Math.Max(1, (int)Math.Round(metrics.LogicalHeight, MidpointRounding.AwayFromZero));
                _bounds = new LibreRectangle(metrics.PosX, metrics.PosY, w, h);
            }
        }
        catch (FerroHostException)
        {
        }
    }

    private static unsafe FerroWindow CreateNativeWindow(
        FerroEventLoop loop,
        string title,
        float width,
        float height,
        FerroHostWindowFlags flags,
        FerroHostWindowDecorations decorations,
        LibreWindowState initialState,
        LibreRectangle bounds,
        LibreSize minSize,
        LibreSize maxSize)
    {
        FerroHostWindowDesc desc = FerroHostWindowDesc.CreateDefault(width, height);
        desc.Flags = flags;
        desc.Decorations = decorations;
        desc.InitialState = FerroInputTranslator.ToFerroWindowState(initialState);
        desc.X = bounds.X;
        desc.Y = bounds.Y;
        desc.MinWidth = Math.Max(0, minSize.Width);
        desc.MinHeight = Math.Max(0, minSize.Height);
        desc.MaxWidth = Math.Max(0, maxSize.Width);
        desc.MaxHeight = Math.Max(0, maxSize.Height);

        if (string.IsNullOrEmpty(title))
        {
            return loop.CreateWindow(in desc);
        }

        byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(title);
        fixed (byte* ptr = utf8)
        {
            desc.TitleUtf8 = ptr;
            desc.TitleLen = (uint)utf8.Length;
            return loop.CreateWindow(in desc);
        }
    }

    private static LibreWindowBorder ResolveInitialBorder(LibreWindowOptions options)
    {
        if (!options.HasFlag(LibreWindowOptions.Decorated))
        {
            return LibreWindowBorder.Hidden;
        }

        return options.HasFlag(LibreWindowOptions.Resizable)
            ? LibreWindowBorder.Resizable
            : LibreWindowBorder.Fixed;
    }

    private static FerroHostWindowDecorations ToFerroDecorations(LibreWindowBorder border) => border switch
    {
        LibreWindowBorder.Hidden => FerroHostWindowDecorations.None,
        LibreWindowBorder.Fixed => FerroHostWindowDecorations.BorderOnly,
        _ => FerroHostWindowDecorations.Full,
    };

    private static LibreRectangle Union(LibreRectangle left, LibreRectangle right)
    {
        int x1 = Math.Min(left.X, right.X);
        int y1 = Math.Min(left.Y, right.Y);
        int x2 = Math.Max(left.Right, right.Right);
        int y2 = Math.Max(left.Bottom, right.Bottom);
        return new LibreRectangle(x1, y1, Math.Max(0, x2 - x1), Math.Max(0, y2 - y1));
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
}
