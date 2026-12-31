// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FerroUI.Host.Interop;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

/// <summary>
/// Creates and tracks <see cref="FerroLibreWindow"/> instances on the FerroUI standalone windowing
/// and compositor host, pumping pending paints cleanly on the dispatcher loop.
/// </summary>
public sealed class FerroWindowService : ILibreWindowService, IFerroLoopParticipant, IDisposable
{
    private readonly FerroDispatcher _dispatcher;
    private readonly ILibreHandleRegistry _handles;
    private readonly FerroHostRuntime _runtime;
    private readonly FerroReversibleDrawingStore _reversibleStore = new();
    private readonly Lock _windowsLock = new();
    private readonly List<FerroLibreWindow> _windows = [];
    private PendingExternalSurface? _pendingExternalSurface;
    private bool _disposed;

    private readonly record struct PendingExternalSurface(
        FerroHostRawHandles Handles,
        uint PhysicalWidth,
        uint PhysicalHeight,
        float ScaleFactor);

    public FerroWindowService(
        FerroDispatcher dispatcher,
        ILibreHandleRegistry handles,
        FerroHostRuntime runtime)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _handles = handles ?? throw new ArgumentNullException(nameof(handles));
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _dispatcher.Register(this);
    }

    public int OpenWindowCount
    {
        get
        {
            lock (_windowsLock)
            {
                return _windows.Count;
            }
        }
    }

    public FerroLibreWindow? TryGetWindow(LibreHandle handle)
    {
        lock (_windowsLock)
        {
            for (int i = 0; i < _windows.Count; i++)
            {
                if (_windows[i].Handle == handle)
                {
                    return _windows[i];
                }
            }
        }

        return null;
    }

    public FerroLibreWindow? FirstOpenWindow
    {
        get
        {
            lock (_windowsLock)
            {
                return _windows.Count > 0 ? _windows[0] : null;
            }
        }
    }

    public ILibreWindow Create(in LibreWindowCreateOptions options, ILibreWindowEvents events)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(events);

        FerroDispatcher threadDispatcher = (FerroDispatcher)_dispatcher.GetForCurrentThread();
        FerroLibreWindow window = new(this, threadDispatcher, _handles, _runtime, in options, events);
        PendingExternalSurface? pendingSurface;
        lock (_windowsLock)
        {
            bool isFirst = _windows.Count == 0;
            _windows.Add(window);
            pendingSurface = isFirst ? _pendingExternalSurface : null;
        }

        if (pendingSurface is { } ps)
        {
            FerroHostRawHandles handles = ps.Handles;
            window.AttachExternalSurface(in handles, ps.PhysicalWidth, ps.PhysicalHeight, ps.ScaleFactor);
        }

        IReadOnlyList<FerroReversibleDrawingOperation> activeReversible = _reversibleStore.Snapshot();
        if (activeReversible.Count > 0)
        {
            window.ApplyReversibleOperations(activeReversible);
        }

        return window;
    }

    internal void ToggleReversibleDrawing(FerroReversibleDrawingOperation operation)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IReadOnlyList<FerroReversibleDrawingOperation> snapshot = _reversibleStore.Toggle(operation);
        FerroLibreWindow[] windows = SnapshotWindows();
        foreach (FerroLibreWindow window in windows)
        {
            window.ApplyReversibleOperations(snapshot);
        }
    }

    internal void SetPendingExternalSurface(
        in FerroHostRawHandles handles,
        uint physicalWidth,
        uint physicalHeight,
        float scaleFactor)
    {
        lock (_windowsLock)
        {
            _pendingExternalSurface = new PendingExternalSurface(handles, physicalWidth, physicalHeight, scaleFactor);
        }
    }

    internal void ClearPendingExternalSurface()
    {
        lock (_windowsLock)
        {
            _pendingExternalSurface = null;
        }
    }

    internal void UnregisterWindow(FerroLibreWindow window)
    {
        lock (_windowsLock)
        {
            _windows.Remove(window);
        }
    }

    int? IFerroLoopParticipant.GetNextWakeDelayMs(long nowTickMs)
    {
        lock (_windowsLock)
        {
            for (int i = 0; i < _windows.Count; i++)
            {
                if (_windows[i].HasPendingPaint)
                {
                    return 0;
                }
            }
        }

        return null;
    }

    void IFerroLoopParticipant.Pump()
    {
        FerroLibreWindow[] windows = SnapshotWindows();
        for (int i = 0; i < windows.Length; i++)
        {
            if (windows[i].HasPendingPaint)
            {
                windows[i].PresentPendingPaint();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _dispatcher.Unregister(this);

        FerroLibreWindow[] windows = SnapshotWindows();
        foreach (FerroLibreWindow window in windows)
        {
            window.Dispose();
        }
    }

    private FerroLibreWindow[] SnapshotWindows()
    {
        lock (_windowsLock)
        {
            return _windows.Count == 0 ? [] : [.. _windows];
        }
    }
}
