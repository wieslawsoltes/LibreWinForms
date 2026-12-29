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
public sealed class FerroLibreWindow : ILibreWindow, ILibreCustomCursorWindow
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
    private LibreRectangle? _pendingDirtyRect;
    private bool _paintPending;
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
                _renderTarget.Resize(
                    (uint)Math.Max(1, value.Width),
                    (uint)Math.Max(1, value.Height),
                    (float)_framebufferScale);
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
            _showInTaskbar = value;
        }
    }

    public bool CanMinimize
    {
        get => _canMinimize;
        set
        {
            ThrowIfDisposed();
            _canMinimize = value;
        }
    }

    public bool CanMaximize
    {
        get => _canMaximize;
        set
        {
            ThrowIfDisposed();
            _canMaximize = value;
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
            _opacity = Math.Clamp(value, 0d, 1d);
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
        if (value == LibreWindowZOrder.Front && _visible)
        {
            _nativeWindow.Show();
        }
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
    }

    public void SetIcons(IReadOnlyList<LibreWindowIcon> icons)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(icons);

        if (icons.Count == 0)
        {
            _nativeWindow.SetIconRgba(0u, 0u, []);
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
        }

        _nativeWindow.Show();
    }

    public void RequestPaint(LibreRectangle? dirtyRectangle)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        LibreRectangle surface = new(0, 0, Math.Max(1, _bounds.Width), Math.Max(1, _bounds.Height));
        LibreRectangle requested = dirtyRectangle ?? surface;
        _pendingDirtyRect = _pendingDirtyRect is { } existing
            ? Union(existing, requested)
            : requested;
        _paintPending = true;
        _nativeWindow.RequestRedraw();
        _dispatcher.Wake();
    }

    public void PresentPendingPaint()
    {
        if (Volatile.Read(ref _disposed) != 0 || !_paintPending)
        {
            return;
        }

        LibreRectangle surfaceBounds = new(0, 0, Math.Max(1, _bounds.Width), Math.Max(1, _bounds.Height));
        LibreRectangle dirty = _pendingDirtyRect ?? surfaceBounds;
        _pendingDirtyRect = null;
        _paintPending = false;

        FerroRetainedPaintFrame frame = _sceneTree.BeginFrame(
            surfaceBounds,
            dirty,
            graphicsSurfaceFactory: null,
            renderer: _runtime.Renderer);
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
                _renderTarget.Resize((uint)Math.Max(1, w), (uint)Math.Max(1, h), (float)_framebufferScale);
                _events.BoundsChanged(_bounds);
                RequestPaint(dirtyRectangle: null);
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

                    _renderTarget.Resize(
                        (uint)Math.Max(1, _bounds.Width),
                        (uint)Math.Max(1, _bounds.Height),
                        (float)_framebufferScale);
                    _events.PresentationScaleChanged(scale);
                    RequestPaint(dirtyRectangle: null);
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
                LibreRectangle? dirty = dw > 0f && dh > 0f
                    ? new LibreRectangle(
                        (int)Math.Floor(dx),
                        (int)Math.Floor(dy),
                        Math.Max(1, (int)Math.Ceiling(dw)),
                        Math.Max(1, (int)Math.Ceiling(dh)))
                    : null;
                RequestPaint(dirty);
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

            default:
            {
                if (FerroInputTranslator.TryTranslateInputEvent(
                        in record,
                        CoordinateMode,
                        _dpiScale,
                        _framebufferScale,
                        out LibreInputEvent inputEvent))
                {
                    _events.Input(in inputEvent);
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
