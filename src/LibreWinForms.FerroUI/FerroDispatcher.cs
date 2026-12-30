// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using FerroUI.Host.Interop;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

internal interface IFerroLoopParticipant
{
    void Pump();

    /// <summary>
    /// Optional milliseconds until this participant next requires work (<see langword="null"/> if idle).
    /// Enables zero-sleep event-driven waits in <see cref="FerroDispatcher"/>.
    /// </summary>
    int? GetNextWakeDelayMs(long nowTickMs) => null;
}

/// <summary>
/// Event-driven WinForms dispatcher backed by <see cref="FerroEventLoop"/> (<c>'FHE1'</c> event ring)
/// with thread-safe <c>Wake()</c>/<c>PostUserEvent()</c> wakeup and zero 1ms polling sleeps.
/// Supports <see cref="Run"/>, <see cref="RunNested"/> (modal dialogs), and <see cref="PumpOnce()"/>
/// (<c>Application.DoEvents</c>).
/// </summary>
public sealed class FerroDispatcher : ILibreDispatcher, ILibreThreadDispatcherProvider, IDisposable
{
    private const int InitialEventRingCapacity = 64 * 1024;
    private const int DefaultIdleWaitMs = 25;

    private readonly int _threadId = Environment.CurrentManagedThreadId;
    private readonly FerroDispatcher _provider;
    private readonly FerroHostRuntime? _runtime;
    private readonly bool _ownsRuntime;
    private readonly ConcurrentDictionary<int, FerroDispatcher> _threadDispatchers;
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly ConcurrentQueue<(ulong Tag, ulong Payload)> _localUserEvents = new();
    private readonly AutoResetEvent _wake = new(initialState: false);
    private readonly Lock _participantsLock = new();
    private readonly List<IFerroLoopParticipant> _participants = [];
    private readonly Dictionary<ulong, Action<FerroHostEventRecord>> _windowHandlers = [];
    private byte[] _eventRingBuffer;
    private volatile bool _exitRequested;
    private bool _disposed;

    public FerroDispatcher(FerroHostRuntime? runtime = null, bool ownsRuntime = false)
    {
        _runtime = runtime;
        _ownsRuntime = ownsRuntime;
        _provider = this;
        _threadDispatchers = new ConcurrentDictionary<int, FerroDispatcher>();
        _threadDispatchers.TryAdd(_threadId, this);
        _eventRingBuffer = ArrayPool<byte>.Shared.Rent(InitialEventRingCapacity);
    }

    private FerroDispatcher(FerroDispatcher provider)
    {
        _runtime = null;
        _ownsRuntime = false;
        _provider = provider;
        _threadDispatchers = provider._threadDispatchers;
        _eventRingBuffer = ArrayPool<byte>.Shared.Rent(InitialEventRingCapacity);
    }

    /// <summary>Raised on the UI thread when an <c>'FHE1'</c> <c>USER_EVENT</c> record is pumped.</summary>
    public event Action<ulong, ulong>? UserEventReceived;

    /// <summary>Raised when safe-area or system-bar insets change on mobile/desktop.</summary>
    public event Action<ulong, float, float, float, float, bool>? InsetsChanged;

    /// <summary>Raised when the virtual keyboard (IME input pane) opens, closes, or resizes.</summary>
    public event Action<ulong, bool, float, float, float, float>? InputPaneChanged;

    /// <summary>Raised on Android/mobile back button or predictive-back gesture.</summary>
    public event Action<ulong, uint, float, float, float, int>? BackRequested;

    /// <summary>Raised when an asynchronous native host operation (such as file dialog) completes.</summary>
    public event Action<ulong, int, int>? AsyncResultReceived;

    /// <summary>Raised when native OS/browser drag-and-drop events occur.</summary>
    public event Action<ulong, uint, uint, float, float, uint, string?>? DragDropReceived;

    /// <summary>Raised when the OS dark/light theme or high-contrast setting changes.</summary>
    public event Action<bool, bool>? ThemeChanged;

    public bool IsExternalPumped => _runtime?.Options.ResolveExternalPumped() ?? OperatingSystem.IsBrowser();

    public int ManagedThreadId => _threadId;

    public bool CheckAccess() => Environment.CurrentManagedThreadId == _threadId;

    public ILibreDispatcher GetForCurrentThread()
    {
        ObjectDisposedException.ThrowIf(_provider._disposed, _provider);
        int threadId = Environment.CurrentManagedThreadId;
        return _threadDispatchers.GetOrAdd(
            threadId,
            static (_, provider) => new FerroDispatcher(provider),
            _provider);
    }

    public void Release(ILibreDispatcher dispatcher)
    {
        if (dispatcher is not FerroDispatcher released
            || !ReferenceEquals(_provider, released._provider))
        {
            throw new ArgumentException("The dispatcher was not created by this provider.", nameof(dispatcher));
        }

        if (ReferenceEquals(released, _provider))
        {
            return;
        }

        if (!_threadDispatchers.TryGetValue(released.ManagedThreadId, out FerroDispatcher? registered)
            || !ReferenceEquals(registered, released)
            || !_threadDispatchers.TryRemove(released.ManagedThreadId, out registered)
            || !ReferenceEquals(registered, released))
        {
            throw new ArgumentException("The dispatcher is no longer registered with this provider.", nameof(dispatcher));
        }

        released.DisposeScope();
    }

    public void Post(Action callback)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(callback);
        _work.Enqueue(callback);
        Wake();
    }

    public void Send(Action callback)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(callback);

        if (CheckAccess())
        {
            callback();
            return;
        }

        ExceptionDispatchInfo? error = null;
        using ManualResetEventSlim completed = new();
        Post(() =>
        {
            try
            {
                callback();
            }
            catch (Exception exception)
            {
                error = ExceptionDispatchInfo.Capture(exception);
            }
            finally
            {
                completed.Set();
            }
        });
        completed.Wait();
        error?.Throw();
    }

    /// <summary>
    /// Thread-safe wakeup for a blocked <see cref="PumpOnce()"/> / <see cref="Run"/> wait.
    /// Signals both the native <see cref="FerroEventLoop"/> (when active) and managed wait handle.
    /// </summary>
    public void Wake()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _wake.Set();
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        FerroEventLoop? loop = _runtime?.TryGetEventLoop();
        if (loop is not null && !loop.IsDisposed)
        {
            try
            {
                loop.Wake();
            }
            catch (ObjectDisposedException)
            {
            }
            catch (FerroHostException)
            {
            }
        }
    }

    /// <summary>
    /// Thread-safe posting of a custom <c>(tag, payload)</c> user event through the native
    /// <c>'FHE1'</c> event ring (or local fallback queue when running without a native event loop).
    /// </summary>
    public void PostUserEvent(ulong tag, ulong payload)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        FerroEventLoop? loop = _runtime?.TryGetEventLoop();
        if (loop is not null && !loop.IsDisposed)
        {
            loop.PostUserEvent(tag, payload);
            return;
        }

        _localUserEvents.Enqueue((tag, payload));
        Wake();
    }

    public void PumpOnce() => PumpOnce(maxWaitMs: null);

    /// <summary>
    /// Executes one full event-loop turn: drains queued managed work, pumps native <c>'FHE1'</c>
    /// events directly via <see cref="FerroEventReader"/>, and ticks loop participants.
    /// </summary>
    public void PumpOnce(int? maxWaitMs)
    {
        VerifyAccess();

        bool didWork = DrainManagedWork();
        didWork |= DrainLocalUserEvents();

        FerroEventLoop? loop = _runtime?.TryGetEventLoop();
        if (loop is not null && !loop.IsDisposed)
        {
            uint waitMs = didWork || !_work.IsEmpty || _exitRequested
                ? 0u
                : (uint)Math.Max(0, ComputeWaitTimeoutMs(maxWaitMs));
            PumpNativeEventRing(loop, waitMs);
            DrainManagedWork();
        }

        PumpParticipants();

        if (loop is null && !didWork && _work.IsEmpty && _localUserEvents.IsEmpty && !_exitRequested)
        {
            int waitMs = ComputeWaitTimeoutMs(maxWaitMs);
            if (waitMs > 0)
            {
                _wake.WaitOne(waitMs);
            }
        }
    }

    /// <summary>
    /// Executes one non-blocking frame turn suitable for Android Choreographer, iOS CADisplayLink,
    /// and Browser <c>requestAnimationFrame</c> loops. Never blocks on OS wait handles.
    /// </summary>
    public void StepFrame(double timestampMs = 0d)
    {
        _ = timestampMs;
        PumpOnce(maxWaitMs: 0);
    }

    /// <summary>
    /// Injects synthetic host events (from Android View/Activity, iOS UIKit, or Browser JS)
    /// into the native <c>'FHE1'</c> ring or directly dispatches them if native loop is absent.
    /// </summary>
    public void InjectEvents(ReadOnlySpan<FerroHostEventRecord> records)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (records.IsEmpty)
        {
            return;
        }

        FerroEventLoop? loop = _runtime?.TryGetEventLoop();
        if (loop is not null && !loop.IsDisposed)
        {
            loop.InjectEvents(records);
            return;
        }

        if (CheckAccess())
        {
            for (int i = 0; i < records.Length; i++)
            {
                DispatchEventRecord(in records[i]);
            }
        }
        else
        {
            FerroHostEventRecord[] copy = records.ToArray();
            Post(() =>
            {
                for (int i = 0; i < copy.Length; i++)
                {
                    DispatchEventRecord(in copy[i]);
                }
            });
        }
    }

    public void Run(CancellationToken cancellationToken)
    {
        VerifyAccess();
        _exitRequested = false;
        if (IsExternalPumped)
        {
            // Mobile & Browser hosts own the OS frame loop; perform initial layout/paint turn and return.
            StepFrame(0d);
            return;
        }

        RunNested(() => !_exitRequested, cancellationToken);
    }

    public void RunNested(Func<bool> continueCondition, CancellationToken cancellationToken)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(continueCondition);

        if (IsExternalPumped)
        {
            if (continueCondition())
            {
                StepFrame(0d);
            }

            return;
        }

        while (continueCondition())
        {
            cancellationToken.ThrowIfCancellationRequested();
            PumpOnce();
        }
    }

    public void RequestExit()
    {
        _exitRequested = true;
        Wake();
    }

    /// <summary>Dispatches a pre-built <c>'FHE1'</c> event ring buffer directly through this dispatcher.</summary>
    public int DispatchEventRing(ReadOnlySpan<byte> ringBytes)
    {
        VerifyAccess();
        FerroEventReader reader = new(ringBytes);
        if (!reader.IsValid)
        {
            return 0;
        }

        int count = 0;
        while (reader.TryReadNext(out FerroHostEventRecord record))
        {
            DispatchEventRecord(in record);
            count++;
        }

        return count;
    }

    internal void RegisterWindowHandler(ulong nativeWindowHandle, Action<FerroHostEventRecord> handler)
    {
        VerifyAccess();
        _windowHandlers[nativeWindowHandle] = handler;
    }

    internal void UnregisterWindowHandler(ulong nativeWindowHandle)
    {
        if (CheckAccess())
        {
            _windowHandlers.Remove(nativeWindowHandle);
        }
        else if (!_disposed)
        {
            Post(() => _windowHandlers.Remove(nativeWindowHandle));
        }
    }

    internal void Register(IFerroLoopParticipant participant)
    {
        VerifyAccess();
        lock (_participantsLock)
        {
            _participants.Add(participant);
        }
    }

    internal void Unregister(IFerroLoopParticipant participant)
    {
        lock (_participantsLock)
        {
            _participants.Remove(participant);
        }
    }

    public void Dispose()
    {
        if (!ReferenceEquals(this, _provider))
        {
            _provider.Release(this);
            return;
        }

        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (FerroDispatcher dispatcher in _threadDispatchers.Values)
        {
            if (!ReferenceEquals(dispatcher, this))
            {
                dispatcher.DisposeScope();
            }
        }

        _threadDispatchers.Clear();
        _exitRequested = true;
        _wake.Set();
        _wake.Dispose();
        ReturnEventRingBuffer();
        if (_ownsRuntime)
        {
            _runtime?.Dispose();
        }
    }

    private bool DrainManagedWork()
    {
        bool ran = false;
        while (_work.TryDequeue(out Action? callback))
        {
            ran = true;
            callback();
        }

        return ran;
    }

    private bool DrainLocalUserEvents()
    {
        bool ran = false;
        while (_localUserEvents.TryDequeue(out (ulong Tag, ulong Payload) item))
        {
            ran = true;
            UserEventReceived?.Invoke(item.Tag, item.Payload);
        }

        return ran;
    }

    private void PumpNativeEventRing(FerroEventLoop loop, uint timeoutMs)
    {
        try
        {
            FerroEventReader reader = loop.PumpEvents(_eventRingBuffer, timeoutMs, out _);
            while (reader.TryReadNext(out FerroHostEventRecord record))
            {
                DispatchEventRecord(in record);
            }
        }
        catch (FerroHostException ex) when (ex.Status == FerroHostStatus.BufferTooSmall)
        {
            GrowEventRingBuffer();
            FerroEventReader reader = loop.PumpEvents(_eventRingBuffer, timeoutMs: 0u, out _);
            while (reader.TryReadNext(out FerroHostEventRecord record))
            {
                DispatchEventRecord(in record);
            }
        }
    }

    private void DispatchEventRecord(in FerroHostEventRecord record)
    {
        if (record.Kind == FerroHostEventKind.UserEvent)
        {
            FerroEventReader.UnpackUserEvent(in record, out ulong tag, out ulong payload);
            UserEventReceived?.Invoke(tag, payload);
            return;
        }

        if (record.Kind == FerroHostEventKind.Exiting)
        {
            _exitRequested = true;
            return;
        }

        if (record.Kind == FerroHostEventKind.InsetsChanged)
        {
            FerroEventReader.UnpackInsetsChanged(in record, out float l, out float t, out float r, out float b, out bool edge);
            InsetsChanged?.Invoke(record.Window, l, t, r, b, edge);
            return;
        }

        if (record.Kind == FerroHostEventKind.InputPaneChanged)
        {
            FerroEventReader.UnpackInputPaneChanged(in record, out bool open, out float x, out float y, out float w, out float h);
            InputPaneChanged?.Invoke(record.Window, open, x, y, w, h);
            return;
        }

        if (record.Kind == FerroHostEventKind.BackRequested)
        {
            FerroEventReader.UnpackBackRequested(in record, out uint phase, out float progress, out float x, out float y, out int edge);
            BackRequested?.Invoke(record.Window, phase, progress, x, y, edge);
            return;
        }

        if (record.Kind == FerroHostEventKind.AsyncResult)
        {
            FerroEventReader.UnpackAsyncResult(in record, out ulong reqId, out int status, out int byteLen);
            AsyncResultReceived?.Invoke(reqId, status, byteLen);
            return;
        }

        if (record.Kind == FerroHostEventKind.DragDrop)
        {
            FerroEventReader.UnpackDragDrop(in record, out uint kind, out uint effects, out float x, out float y, out uint mods);
            string? text = record.TextLen > 0u ? FerroEventReader.DecodeInlineString(in record) : null;
            DragDropReceived?.Invoke(record.Window, kind, effects, x, y, mods, text);
            return;
        }

        if (record.Kind == FerroHostEventKind.ThemeChanged)
        {
            bool isDark = FerroEventReader.UnpackThemeIsDark(in record);
            bool isHighContrast = (record.Flags & 2u) != 0u;
            ThemeChanged?.Invoke(isDark, isHighContrast);
            return;
        }

        if (record.Window != FerroHostConstants.HandleNull
            && _windowHandlers.TryGetValue(record.Window, out Action<FerroHostEventRecord>? handler))
        {
            handler(record);
        }
    }

    private void PumpParticipants()
    {
        IFerroLoopParticipant[] participants;
        lock (_participantsLock)
        {
            if (_participants.Count == 0)
            {
                return;
            }

            participants = [.. _participants];
        }

        foreach (IFerroLoopParticipant participant in participants)
        {
            participant.Pump();
        }
    }

    private int ComputeWaitTimeoutMs(int? maxWaitMs)
    {
        int waitMs = maxWaitMs ?? DefaultIdleWaitMs;
        if (waitMs <= 0)
        {
            return 0;
        }

        long now = Environment.TickCount64;
        lock (_participantsLock)
        {
            for (int i = 0; i < _participants.Count; i++)
            {
                int? delay = _participants[i].GetNextWakeDelayMs(now);
                if (delay.HasValue && delay.Value < waitMs)
                {
                    waitMs = Math.Max(0, delay.Value);
                    if (waitMs == 0)
                    {
                        break;
                    }
                }
            }
        }

        return waitMs;
    }

    private void GrowEventRingBuffer()
    {
        int newSize = checked(_eventRingBuffer.Length * 2);
        byte[] old = _eventRingBuffer;
        _eventRingBuffer = ArrayPool<byte>.Shared.Rent(newSize);
        if (old.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(old);
        }
    }

    private void ReturnEventRingBuffer()
    {
        byte[] buf = Interlocked.Exchange(ref _eventRingBuffer, []);
        if (buf.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(buf);
        }
    }

    private void VerifyAccess()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!CheckAccess())
        {
            throw new InvalidOperationException("The FerroUI dispatcher must be used from its owning thread.");
        }
    }

    private void DisposeScope()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _exitRequested = true;
        _wake.Set();
        _wake.Dispose();
        ReturnEventRingBuffer();
    }
}
