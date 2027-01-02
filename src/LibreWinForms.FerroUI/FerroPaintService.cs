// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

/// <summary>
/// Implements <see cref="ILibrePaintService"/>, <see cref="ILibreAdornerService"/>, and
/// <see cref="ILibreReversibleDrawingService"/> on top of FerroUI's 5-band retained compositor.
/// </summary>
public sealed class FerroPaintService : ILibrePaintService, ILibreAdornerService, ILibreReversibleDrawingService
{
    private readonly FerroDispatcher _dispatcher;
    private readonly ILibreHandleRegistry _handles;
    private readonly FerroWindowService _windows;

    public FerroPaintService(
        FerroDispatcher dispatcher,
        ILibreHandleRegistry handles,
        FerroWindowService windows)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _handles = handles ?? throw new ArgumentNullException(nameof(handles));
        _windows = windows ?? throw new ArgumentNullException(nameof(windows));
    }

    public Graphics CreateGraphics(
        LibreHandle target,
        LibrePoint origin,
        LibreRectangle clipRectangle)
    {
        if (_handles.TryGet(target, out FerroLibreWindow? window))
        {
            return window.CreateTransientGraphics(origin, clipRectangle);
        }

        if (!_handles.TryGet<object>(target, out _))
        {
            throw new ArgumentException(
                "The handle does not identify a live FerroUI window or logical control.",
                nameof(target));
        }

        int width = Math.Max(1, clipRectangle.Width);
        int height = Math.Max(1, clipRectangle.Height);
        return FerroGraphicsSurface.CreateBitmapBacked(width, height).Graphics;
    }

    public void Invalidate(LibreHandle target, LibreRectangle dirtyRectangle)
        => SchedulePaint(target, dirtyRectangle);

    public void InvalidateAll(LibreHandle target)
        => SchedulePaint(target, dirtyRectangle: null);

    public void RequestBoundsSync(LibreHandle target, LibreRectangle oldBounds, LibreRectangle newBounds)
    {
        FerroLibreWindow window = ResolveFerroWindow(target);
        FerroDispatcher dispatcher = window.Dispatcher;
        if (dispatcher.CheckAccess())
        {
            window.RequestBoundsSync();
        }
        else
        {
            dispatcher.Post(window.RequestBoundsSync);
        }
    }

    public void Present(LibreHandle target)
    {
        ILibreWindow window = ResolveAnyWindow(target);
        FerroDispatcher dispatcher = window is FerroLibreWindow ferroWindow
            ? ferroWindow.Dispatcher
            : _dispatcher;
        if (dispatcher.CheckAccess())
        {
            window.PresentPendingPaint();
        }
        else
        {
            dispatcher.Send(window.PresentPendingPaint);
        }
    }

    public Graphics CreateGraphics(
        LibreHandle owner,
        LibreAdornerId adorner,
        LibreRectangle bounds,
        LibreRectangle clipRectangle)
        => ResolveFerroWindow(owner).CreateAdornerGraphics(adorner, bounds, clipRectangle);

    public void Remove(LibreHandle owner, LibreAdornerId adorner)
        => ResolveFerroWindow(owner).RemoveAdorner(adorner);

    public void DrawFrame(
        LibreRectangle rectangle,
        LibreArgbColor backColor,
        LibreReversibleFrameStyle style)
        => _windows.ToggleReversibleDrawing(
            FerroReversibleDrawingOperation.CreateFrame(rectangle, backColor, style));

    public void DrawLine(LibrePoint start, LibrePoint end, LibreArgbColor backColor)
        => _windows.ToggleReversibleDrawing(
            FerroReversibleDrawingOperation.CreateLine(start, end, backColor));

    public void FillRectangle(LibreRectangle rectangle, LibreArgbColor backColor)
        => _windows.ToggleReversibleDrawing(
            FerroReversibleDrawingOperation.CreateFillRectangle(rectangle, backColor));

    private void SchedulePaint(LibreHandle target, LibreRectangle? dirtyRectangle)
    {
        FerroLibreWindow window = ResolveFerroWindow(target);
        FerroDispatcher dispatcher = window.Dispatcher;
        if (dispatcher.CheckAccess())
        {
            window.RequestPaint(dirtyRectangle);
        }
        else
        {
            dispatcher.Post(() => window.RequestPaint(dirtyRectangle));
        }
    }

    private FerroLibreWindow ResolveFerroWindow(LibreHandle target)
        => _handles.TryGet(target, out FerroLibreWindow? window)
            ? window
            : throw new ArgumentException("The handle does not identify a live FerroUI window.", nameof(target));

    private ILibreWindow ResolveAnyWindow(LibreHandle target)
        => _handles.TryGet(target, out ILibreWindow? window)
            ? window
            : throw new ArgumentException("The handle does not identify a live platform window.", nameof(target));
}
