// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

/// <summary>
/// Owns undecorated, non-activating FerroUI popup windows whose retained content is recorded
/// via <see cref="ILibreAdornerService"/> without exposing native handles.
/// </summary>
public sealed class FerroPopupSurfaceService : ILibrePopupSurfaceService, IDisposable
{
    private static readonly LibreAdornerId s_contentAdorner = new(1);

    private readonly ILibreDispatcher _dispatcher;
    private readonly ILibreWindowService _windows;
    private readonly ILibreAdornerService _adorners;
    private readonly bool _singleViewMode;
    private readonly Dictionary<PopupKey, Session> _sessions = [];
    private readonly HashSet<PopupKey> _inlinePopups = [];
    private bool _disposed;

    public FerroPopupSurfaceService(
        ILibreDispatcher dispatcher,
        ILibreWindowService windows,
        ILibreAdornerService adorners,
        bool singleViewMode = false)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _windows = windows ?? throw new ArgumentNullException(nameof(windows));
        _adorners = adorners ?? throw new ArgumentNullException(nameof(adorners));
        _singleViewMode = singleViewMode;
    }

    public Graphics CreateGraphics(in LibrePopupSurfaceRequest request)
    {
        VerifyAccess();
        Validate(in request);
        PopupKey key = new(request.Owner, request.Popup);

        // Single-view hosts (Android, iOS, Browser) render popups into the owner window's Band-4 adorner overlay.
        if (_singleViewMode)
        {
            _inlinePopups.Add(key);
            LibreAdornerId adornerId = ToInlineAdornerId(request.Popup);
            LibreRectangle localBounds = request.ScreenBounds;
            return _adorners.CreateGraphics(request.Owner, adornerId, localBounds, localBounds);
        }

        if (_sessions.TryGetValue(key, out Session? session) && !session.CanUpdate(in request))
        {
            Remove(key, session);
            session = null;
        }

        if (session is null)
        {
            session = new Session(this, key, _windows, in request);
            _sessions.Add(key, session);
        }
        else
        {
            session.Update(in request);
        }

        try
        {
            LibreRectangle localBounds = new(0, 0, request.ScreenBounds.Width, request.ScreenBounds.Height);
            Graphics graphics = _adorners.CreateGraphics(
                session.Window.Handle,
                s_contentAdorner,
                localBounds,
                localBounds);
            session.Show();
            return graphics;
        }
        catch
        {
            Remove(key, session);
            throw;
        }
    }

    public void Hide(LibreHandle owner, LibrePopupId popup)
    {
        VerifyAccess();
        if (owner.IsNull)
        {
            throw new ArgumentException("A popup owner cannot be null.", nameof(owner));
        }

        if (popup.IsNull)
        {
            throw new ArgumentException("A popup identity cannot be null.", nameof(popup));
        }

        PopupKey key = new(owner, popup);
        if (_singleViewMode && _inlinePopups.Remove(key))
        {
            _adorners.Remove(owner, ToInlineAdornerId(popup));
            return;
        }

        if (_sessions.Remove(key, out Session? session))
        {
            session.Dispose();
        }
    }

    private static LibreAdornerId ToInlineAdornerId(LibrePopupId popup)
        => new(unchecked(0x4000_0000 + (int)(popup.GetHashCode() & 0x3FFF_FFFF)));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Session[] sessions = [.. _sessions.Values];
        _sessions.Clear();
        foreach (Session session in sessions)
        {
            session.Dispose();
        }
    }

    private void VerifyAccess()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_dispatcher.CheckAccess())
        {
            throw new InvalidOperationException("Popup surfaces must be updated on the owning dispatcher thread.");
        }
    }

    private static void Validate(in LibrePopupSurfaceRequest request)
    {
        if (request.Owner.IsNull)
        {
            throw new ArgumentException("A popup owner cannot be null.", nameof(request));
        }

        if (request.Popup.IsNull)
        {
            throw new ArgumentException("A popup identity cannot be null.", nameof(request));
        }

        if (request.ScreenBounds.Width <= 0 || request.ScreenBounds.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Popup dimensions must be positive.");
        }

        if (!double.IsFinite(request.DpiScale) || request.DpiScale is <= 0d or > 8d)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Popup DPI scale must be finite and in the range (0, 8].");
        }
    }

    private void Remove(PopupKey key, Session session)
    {
        _sessions.Remove(key);
        session.Dispose();
    }

    private void OnSessionClosed(PopupKey key, Session session)
    {
        if (_sessions.TryGetValue(key, out Session? current) && ReferenceEquals(current, session))
        {
            _sessions.Remove(key);
        }
    }

    private readonly record struct PopupKey(LibreHandle Owner, LibrePopupId Popup);

    private sealed class Session : ILibreWindowEvents, IDisposable
    {
        private readonly FerroPopupSurfaceService _service;
        private readonly PopupKey _key;
        private readonly bool _inputTransparent;
        private readonly double _dpiScale;
        private readonly LibreWindowCoordinateMode _coordinateMode;
        private bool _disposed;

        internal Session(
            FerroPopupSurfaceService service,
            PopupKey key,
            ILibreWindowService windows,
            in LibrePopupSurfaceRequest request)
        {
            _service = service;
            _key = key;
            _inputTransparent = request.InputTransparent;
            _dpiScale = request.DpiScale;
            _coordinateMode = request.CoordinateMode;
            LibreSize fixedSize = new(request.ScreenBounds.Width, request.ScreenBounds.Height);
            LibreWindowOptions options = LibreWindowOptions.TopMost
                | LibreWindowOptions.ToolWindow
                | LibreWindowOptions.Popup;
            if (request.InputTransparent)
            {
                options |= LibreWindowOptions.InputTransparent;
            }

            Window = windows.Create(
                new LibreWindowCreateOptions(
                    string.Empty,
                    request.ScreenBounds,
                    options,
                    request.Owner,
                    request.CoordinateMode,
                    request.DpiScale,
                    LibreWindowState.Normal,
                    ShowInTaskbar: false,
                    CanMinimize: false,
                    CanMaximize: false,
                    MinimumSize: fixedSize,
                    MaximumSize: fixedSize,
                    CanClose: false),
                this);
        }

        internal ILibreWindow Window { get; }

        internal bool CanUpdate(in LibrePopupSurfaceRequest request)
            => _inputTransparent == request.InputTransparent
                && _coordinateMode == request.CoordinateMode
                && Math.Abs(_dpiScale - request.DpiScale) < 0.0001;

        internal void Update(in LibrePopupSurfaceRequest request)
        {
            Window.Bounds = request.ScreenBounds;
            LibreSize fixedSize = new(request.ScreenBounds.Width, request.ScreenBounds.Height);
            Window.SetSizeConstraints(fixedSize, fixedSize);
        }

        internal void Show()
        {
            if (!Window.Visible)
            {
                Window.Show();
            }

            Window.SetZOrder(LibreWindowZOrder.Front);
        }

        public bool Closing() => true;

        public void Closed() => _service.OnSessionClosed(_key, this);

        public void BoundsChanged(LibreRectangle bounds)
        {
        }

        public void StateChanged(LibreWindowState state)
        {
        }

        public void PresentationScaleChanged(double scale)
        {
        }

        public void PaintRequested(ILibrePaintFrame frame)
        {
        }

        public void Input(in LibreInputEvent inputEvent)
        {
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Window.Dispose();
        }
    }
}
