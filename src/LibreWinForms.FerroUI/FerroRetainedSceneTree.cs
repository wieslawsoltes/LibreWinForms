// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Buffers.Binary;
using FerroUI.Host.Interop;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

/// <summary>
/// <para>
/// Manages the 5-band retained compositor visual tree for a single WinForms window inside
/// <c>ferroui-compositor</c> via pooled <c>'FHS1'</c> binary rings:
/// </para>
/// <list type="number">
///   <item>Band 1 (<see cref="FallbackVisualId"/>): Window-level fallback draw list.</item>
///   <item>Band 2 (<see cref="ControlLayersContainerId"/>): Per-<see cref="LibreHandle"/> retained control layers with unchanged-control dirty culling and native hit-test tags.</item>
///   <item>Band 3 (<see cref="TransientVisualId"/>): Transient immediate draw list (<c>ILibrePaintService.CreateGraphics</c>).</item>
///   <item>Band 4 (<see cref="AdornerContainerId"/>): Per-<see cref="LibreAdornerId"/> retained adorner layers.</item>
///   <item>Band 5 (<see cref="ReversibleVisualId"/>): Reversible screen-space feedback overlay.</item>
/// </list>
/// <para>
/// Emits all structural diffs, dirty layers, and <c>CommitAndRender</c> in a single <c>'FHS1'</c>
/// command ring submission (1 P/Invoke per frame).
/// </para>
/// </summary>
public sealed class FerroRetainedSceneTree : IDisposable
{
    public const uint RootVisualId = 1u;
    public const uint FallbackVisualId = 2u;
    public const uint ControlLayersContainerId = 3u;
    public const uint TransientVisualId = 4u;
    public const uint AdornerContainerId = 5u;
    public const uint ReversibleVisualId = 6u;
    private const uint FirstDynamicVisualId = 1000u;

    private const int FallbackZIndex = 0;
    private const int ControlLayersZIndex = 100;
    private const int TransientZIndex = 200;
    private const int AdornerZIndex = 300;
    private const int ReversibleZIndex = 400;

    private readonly Dictionary<LibreHandle, RetainedLayerState> _layers = [];
    private readonly List<uint> _lastCommittedLayerOrder = [];
    private readonly Dictionary<LibreAdornerId, AdornerLayerState> _adorners = [];
    private readonly FerroSceneWriter _pendingWriter = new(16 * 1024);
    private readonly FerroSceneWriter _fallbackWriter = new(8 * 1024);
    private byte[] _mergedRingBuffer = ArrayPool<byte>.Shared.Rent(32 * 1024);
    private FerroBitmap? _fallbackBitmap;
    private FerroBitmap? _transientBitmap;
    private uint _nextVisualId = FirstDynamicVisualId;
    private bool _rootInitialized;
    private LibreRectangle _lastSurfaceBounds;
    private uint _clearColorRgba8 = FerroHostColor.White;
    private bool _disposed;

    internal void ReplaceFallbackBitmap(FerroBitmap? bitmap)
    {
        FerroBitmap? previous = Interlocked.Exchange(ref _fallbackBitmap, bitmap);
        previous?.Dispose();
    }

    internal void ReplaceTransientBitmap(FerroBitmap? bitmap)
    {
        FerroBitmap? previous = Interlocked.Exchange(ref _transientBitmap, bitmap);
        previous?.Dispose();
    }

    public int RetainedLayerCount => _layers.Count;

    public int AdornerCount => _adorners.Count;

    public int LastFrameRepaintedLayerCount { get; private set; }

    public int LastFrameReusedLayerCount { get; private set; }

    public int LastFrameRemovedLayerCount { get; private set; }

    public uint ClearColorRgba8
    {
        get => _clearColorRgba8;
        set
        {
            if (_clearColorRgba8 != value)
            {
                _clearColorRgba8 = value;
                if (_rootInitialized)
                {
                    _pendingWriter.SetClearColor(value);
                }
            }
        }
    }

    public bool TryGetVisualId(LibreHandle controlHandle, out uint visualId)
    {
        if (_layers.TryGetValue(controlHandle, out RetainedLayerState? state))
        {
            visualId = state.VisualId;
            return true;
        }

        visualId = 0u;
        return false;
    }

    public bool TryGetControlHandle(uint visualId, out LibreHandle controlHandle)
    {
        foreach ((LibreHandle handle, RetainedLayerState state) in _layers)
        {
            if (state.VisualId == visualId)
            {
                controlHandle = handle;
                return true;
            }
        }

        controlHandle = default;
        return false;
    }

    /// <summary>Ensures the 5-band static root hierarchy is emitted into the current command ring.</summary>
    public void EnsureRootInitialized(LibreRectangle surfaceBounds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_rootInitialized)
        {
            _rootInitialized = true;
            _pendingWriter.SetClearColor(_clearColorRgba8);

            _pendingWriter.CreateVisual(RootVisualId, FerroHostVisualKind.Container);
            _pendingWriter.CreateVisual(FallbackVisualId, FerroHostVisualKind.DrawList);
            _pendingWriter.CreateVisual(ControlLayersContainerId, FerroHostVisualKind.Container);
            _pendingWriter.CreateVisual(TransientVisualId, FerroHostVisualKind.DrawList);
            _pendingWriter.CreateVisual(AdornerContainerId, FerroHostVisualKind.Container);
            _pendingWriter.CreateVisual(ReversibleVisualId, FerroHostVisualKind.DrawList);

            _pendingWriter.SetHitTestVisible(RootVisualId, false);
            _pendingWriter.SetHitTestVisible(FallbackVisualId, false);
            _pendingWriter.SetHitTestVisible(ControlLayersContainerId, false);
            _pendingWriter.SetHitTestVisible(TransientVisualId, false);
            _pendingWriter.SetHitTestVisible(AdornerContainerId, false);
            _pendingWriter.SetHitTestVisible(ReversibleVisualId, false);

            _pendingWriter.AddChild(RootVisualId, FallbackVisualId, FallbackZIndex);
            _pendingWriter.AddChild(RootVisualId, ControlLayersContainerId, ControlLayersZIndex);
            _pendingWriter.AddChild(RootVisualId, TransientVisualId, TransientZIndex);
            _pendingWriter.AddChild(RootVisualId, AdornerContainerId, AdornerZIndex);
            _pendingWriter.AddChild(RootVisualId, ReversibleVisualId, ReversibleZIndex);

            _pendingWriter.SetRoot(RootVisualId);
            UpdateSurfaceBoundsLocked(surfaceBounds);
        }
        else if (_lastSurfaceBounds != surfaceBounds)
        {
            UpdateSurfaceBoundsLocked(surfaceBounds);
        }
    }

    internal FerroRetainedPaintFrame BeginFrame(
        LibreRectangle surfaceBounds,
        LibreRectangle dirtyRectangle,
        Func<LibreRectangle, FerroGraphicsSurface?>? graphicsSurfaceFactory = null,
        FerroRenderer? renderer = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureRootInitialized(surfaceBounds);
        _fallbackWriter.Reset();
        return new FerroRetainedPaintFrame(
            this,
            _pendingWriter,
            _fallbackWriter,
            surfaceBounds,
            dirtyRectangle,
            graphicsSurfaceFactory,
            renderer);
    }

    internal LayerOpenResult OpenOrReuseLayer(
        LibreHandle target,
        LibreRectangle bounds,
        LibreRectangle clipRectangle,
        LibreRectangle dirtyRectangle,
        List<uint> frameOrder)
    {
        bool isNew = !_layers.TryGetValue(target, out RetainedLayerState? state);
        if (isNew)
        {
            uint visualId = _nextVisualId++;
            state = new RetainedLayerState(visualId);
            _layers.Add(target, state);
            _pendingWriter.CreateVisual(visualId, FerroHostVisualKind.DrawList);
            _pendingWriter.SetTag(visualId, unchecked((ulong)(long)target.Value));
            _pendingWriter.SetHitTestVisible(visualId, true);
            _pendingWriter.SetVisible(visualId, true);
        }

        frameOrder.Add(state!.VisualId);

        bool boundsChanged = isNew || state.Bounds != bounds;
        if (boundsChanged)
        {
            state.Bounds = bounds;
            _pendingWriter.SetBounds(state.VisualId, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }

        LibreRectangle localClip = new(
            clipRectangle.X - bounds.X,
            clipRectangle.Y - bounds.Y,
            clipRectangle.Width,
            clipRectangle.Height);
        bool clipChanged = isNew || state.LocalClip != localClip;
        if (clipChanged)
        {
            state.LocalClip = localClip;
            _pendingWriter.SetClipRect(
                state.VisualId,
                localClip.X,
                localClip.Y,
                localClip.Width,
                localClip.Height);
        }

        bool needsRepaint = isNew || boundsChanged || Intersects(bounds, dirtyRectangle);
        return new LayerOpenResult(state, needsRepaint);
    }

    internal void CompleteFrame(
        HashSet<LibreHandle> visited,
        List<uint> orderedLayerVisualIds,
        int repaintedCount,
        int reusedCount,
        bool fallbackDirty)
    {
        LastFrameRepaintedLayerCount = repaintedCount;
        LastFrameReusedLayerCount = reusedCount;

        int removedCount = 0;
        if (_layers.Count != visited.Count)
        {
            List<LibreHandle>? toRemove = null;
            foreach (LibreHandle handle in _layers.Keys)
            {
                if (!visited.Contains(handle))
                {
                    toRemove ??= [];
                    toRemove.Add(handle);
                }
            }

            if (toRemove is not null)
            {
                for (int i = 0; i < toRemove.Count; i++)
                {
                    LibreHandle dead = toRemove[i];
                    if (_layers.Remove(dead, out RetainedLayerState? state))
                    {
                        state.Dispose();
                        _pendingWriter.RemoveChild(ControlLayersContainerId, state.VisualId);
                        _pendingWriter.DestroyVisual(state.VisualId);
                        removedCount++;
                    }
                }
            }
        }

        LastFrameRemovedLayerCount = removedCount;

        if (!SequenceEquals(_lastCommittedLayerOrder, orderedLayerVisualIds))
        {
            _pendingWriter.ClearChildren(ControlLayersContainerId);
            for (int i = 0; i < orderedLayerVisualIds.Count; i++)
            {
                _pendingWriter.AddChild(ControlLayersContainerId, orderedLayerVisualIds[i], i);
            }

            _lastCommittedLayerOrder.Clear();
            _lastCommittedLayerOrder.AddRange(orderedLayerVisualIds);
        }

        if (fallbackDirty)
        {
            // Fallback draw list was recorded concurrently into _fallbackWriter while layers were
            // opened sequentially into _pendingWriter. Wrap it cleanly for merged single-ring flush.
            _fallbackWriter.EndDrawList();
        }
    }

    /// <summary>Updates the transient draw list (Band 3) with a single bitmap blit or custom commands.</summary>
    internal void CommitTransientDrawList(Action<FerroDrawingCommandSink> record)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(record);

        _pendingWriter.BeginDrawList(TransientVisualId);
        using FerroDrawingCommandSink sink = new(_pendingWriter, ownsWriter: false);
        record(sink);
        _pendingWriter.EndDrawList();
    }

    /// <summary>Replaces or creates a retained adorner layer (Band 4).</summary>
    internal void CommitAdorner(
        LibreAdornerId adornerId,
        LibreRectangle bounds,
        LibreRectangle clipRectangle,
        Action<FerroDrawingCommandSink> record,
        FerroBitmap? ownedBitmap = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(record);

        if (!_adorners.TryGetValue(adornerId, out AdornerLayerState? state))
        {
            uint visualId = _nextVisualId++;
            state = new AdornerLayerState(visualId);
            _adorners.Add(adornerId, state);
            _pendingWriter.CreateVisual(visualId, FerroHostVisualKind.DrawList);
            _pendingWriter.SetTag(visualId, unchecked((ulong)adornerId.Value));
            _pendingWriter.SetHitTestVisible(visualId, false);
            _pendingWriter.AddChild(AdornerContainerId, visualId, _adorners.Count);
        }

        state.ReplaceOwnedBitmap(ownedBitmap);
        _pendingWriter.SetBounds(state.VisualId, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        _pendingWriter.SetClipRect(
            state.VisualId,
            clipRectangle.X - bounds.X,
            clipRectangle.Y - bounds.Y,
            clipRectangle.Width,
            clipRectangle.Height);
        _pendingWriter.BeginDrawList(state.VisualId);
        using (FerroDrawingCommandSink sink = new(_pendingWriter, ownsWriter: false))
        {
            record(sink);
        }

        _pendingWriter.EndDrawList();
    }

    /// <summary>Removes an existing adorner layer (Band 4); missing IDs are idempotent.</summary>
    internal bool RemoveAdorner(LibreAdornerId adornerId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_adorners.Remove(adornerId, out AdornerLayerState? state))
        {
            return false;
        }

        state.Dispose();
        _pendingWriter.RemoveChild(AdornerContainerId, state.VisualId);
        _pendingWriter.DestroyVisual(state.VisualId);
        return true;
    }

    /// <summary>Re-encodes the reversible overlay band (Band 5) in window-local coordinates.</summary>
    internal void UpdateReversibleOperations(
        LibrePoint windowOrigin,
        IReadOnlyList<FerroReversibleDrawingOperation> operations)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _pendingWriter.BeginDrawList(ReversibleVisualId);
        FerroReversibleDrawingStore.EncodeOperations(_pendingWriter, windowOrigin, operations);
        _pendingWriter.EndDrawList();
    }

    /// <summary>
    /// Finalizes the merged single <c>'FHS1'</c> ring buffer (structural diffs + fallback +
    /// dirty layers + transient + adorners + reversible + optional <c>CommitAndRender</c>)
    /// and returns the contiguous byte span ready for a single <c>compositor_submit_ring</c> call.
    /// </summary>
    public ReadOnlySpan<byte> BuildRingSpan(bool includeCommitAndRender = false, double timestampSec = 0d)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (includeCommitAndRender)
        {
            _pendingWriter.CommitAndRender(timestampSec);
        }

        ReadOnlySpan<byte> mainSpan = _pendingWriter.CommandCount > 0
            ? _pendingWriter.GetWrittenSpan()
            : [];
        ReadOnlySpan<byte> fallbackSpan = _fallbackWriter.CommandCount > 0
            ? _fallbackWriter.GetWrittenSpan()
            : [];

        if (fallbackSpan.IsEmpty)
        {
            return mainSpan;
        }

        if (mainSpan.IsEmpty)
        {
            return fallbackSpan;
        }

        // Merge fallback draw list + main ring into one contiguous 'FHS1' buffer (1 P/Invoke!).
        // Place fallback AFTER structural root creation if mainSpan creates root, or combine directly:
        // Since _pendingWriter already emitted root creation before layer ops, appending fallback
        // commands right before CommitAndRender (or at the end) guarantees FallbackVisualId exists!
        const int HeaderSize = 16;
        uint mainOps = BinaryPrimitives.ReadUInt32LittleEndian(mainSpan[8..12]);
        uint fallbackOps = BinaryPrimitives.ReadUInt32LittleEndian(fallbackSpan[8..12]);
        int mainBodyLen = mainSpan.Length - HeaderSize;
        int fallbackBodyLen = fallbackSpan.Length - HeaderSize;
        int totalBytes = checked(HeaderSize + mainBodyLen + fallbackBodyLen);

        EnsureMergedCapacity(totalBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(_mergedRingBuffer.AsSpan(0, 4), FerroHostConstants.SceneRingMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(_mergedRingBuffer.AsSpan(4, 4), FerroHostConstants.SceneRingVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(_mergedRingBuffer.AsSpan(8, 4), checked(mainOps + fallbackOps));
        BinaryPrimitives.WriteUInt32LittleEndian(_mergedRingBuffer.AsSpan(12, 4), (uint)totalBytes);

        // If CommitAndRender was emitted at the very end of mainSpan (12-byte fixed command),
        // insert fallback commands just before CommitAndRender so the rendered frame includes them.
        int commitTailLen = includeCommitAndRender ? 12 : 0;
        int mainPrefixLen = mainBodyLen - commitTailLen;
        mainSpan.Slice(HeaderSize, mainPrefixLen).CopyTo(_mergedRingBuffer.AsSpan(HeaderSize, mainPrefixLen));
        fallbackSpan.Slice(HeaderSize, fallbackBodyLen).CopyTo(_mergedRingBuffer.AsSpan(HeaderSize + mainPrefixLen, fallbackBodyLen));
        if (commitTailLen > 0)
        {
            mainSpan.Slice(HeaderSize + mainPrefixLen, commitTailLen)
                .CopyTo(_mergedRingBuffer.AsSpan(HeaderSize + mainPrefixLen + fallbackBodyLen, commitTailLen));
        }

        return _mergedRingBuffer.AsSpan(0, totalBytes);
    }

    /// <summary>
    /// Submits the complete pending <c>'FHS1'</c> ring to <paramref name="compositor"/> / <paramref name="target"/>
    /// in a single native P/Invoke and renders the frame, returning native compositor statistics.
    /// </summary>
    public FerroHostFrameStats FlushAndRender(
        FerroCompositor compositor,
        FerroRenderTarget target,
        double timestampSec)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(compositor);
        ArgumentNullException.ThrowIfNull(target);

        ReadOnlySpan<byte> ring = BuildRingSpan(includeCommitAndRender: false);
        if (!ring.IsEmpty)
        {
            compositor.SubmitRing(target, ring);
        }

        ResetPendingWriters();
        return compositor.RenderFrame(target, timestampSec);
    }

    /// <summary>Resets pending ring writers after inspecting or submitting <see cref="BuildRingSpan"/>.</summary>
    public void ResetPendingWriters()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _pendingWriter.Reset();
        _fallbackWriter.Reset();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReplaceFallbackBitmap(null);
        ReplaceTransientBitmap(null);
        foreach (RetainedLayerState layer in _layers.Values)
        {
            layer.Dispose();
        }

        _layers.Clear();
        foreach (AdornerLayerState adorner in _adorners.Values)
        {
            adorner.Dispose();
        }

        _adorners.Clear();
        _lastCommittedLayerOrder.Clear();
        _pendingWriter.Dispose();
        _fallbackWriter.Dispose();

        byte[] buf = _mergedRingBuffer;
        _mergedRingBuffer = [];
        if (buf.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(buf);
        }
    }

    private void UpdateSurfaceBoundsLocked(LibreRectangle surfaceBounds)
    {
        _lastSurfaceBounds = surfaceBounds;
        float w = Math.Max(0, surfaceBounds.Width);
        float h = Math.Max(0, surfaceBounds.Height);
        _pendingWriter.SetBounds(RootVisualId, 0f, 0f, w, h);
        _pendingWriter.SetBounds(FallbackVisualId, 0f, 0f, w, h);
        _pendingWriter.SetBounds(ControlLayersContainerId, 0f, 0f, w, h);
        _pendingWriter.SetBounds(TransientVisualId, 0f, 0f, w, h);
        _pendingWriter.SetBounds(AdornerContainerId, 0f, 0f, w, h);
        _pendingWriter.SetBounds(ReversibleVisualId, 0f, 0f, w, h);
    }

    private void EnsureMergedCapacity(int requiredBytes)
    {
        if (_mergedRingBuffer.Length >= requiredBytes)
        {
            return;
        }

        int newSize = Math.Max(_mergedRingBuffer.Length, 16 * 1024);
        while (newSize < requiredBytes)
        {
            newSize = checked(newSize * 2);
        }

        byte[] old = _mergedRingBuffer;
        _mergedRingBuffer = ArrayPool<byte>.Shared.Rent(newSize);
        if (old.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(old);
        }
    }

    internal static bool Intersects(LibreRectangle left, LibreRectangle right)
        => left.Width > 0
            && left.Height > 0
            && right.Width > 0
            && right.Height > 0
            && left.X < right.Right
            && right.X < left.Right
            && left.Y < right.Bottom
            && right.Y < left.Bottom;

    private static bool SequenceEquals(List<uint> left, List<uint> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (int i = 0; i < left.Count; i++)
        {
            if (left[i] != right[i])
            {
                return false;
            }
        }

        return true;
    }

    internal readonly record struct LayerOpenResult(RetainedLayerState State, bool NeedsRepaint);

    internal sealed class RetainedLayerState(uint visualId) : IDisposable
    {
        private FerroBitmap? _ownedBitmap;

        internal uint VisualId { get; } = visualId;

        internal LibreRectangle Bounds { get; set; }

        internal LibreRectangle LocalClip { get; set; }

        internal void ReplaceOwnedBitmap(FerroBitmap? bitmap)
        {
            FerroBitmap? previous = Interlocked.Exchange(ref _ownedBitmap, bitmap);
            previous?.Dispose();
        }

        public void Dispose() => ReplaceOwnedBitmap(null);
    }

    private sealed class AdornerLayerState(uint visualId) : IDisposable
    {
        private FerroBitmap? _ownedBitmap;

        internal uint VisualId { get; } = visualId;

        internal void ReplaceOwnedBitmap(FerroBitmap? bitmap)
        {
            FerroBitmap? previous = Interlocked.Exchange(ref _ownedBitmap, bitmap);
            previous?.Dispose();
        }

        public void Dispose() => ReplaceOwnedBitmap(null);
    }
}
