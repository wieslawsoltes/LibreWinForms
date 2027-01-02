// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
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
    private readonly FerroSceneWriter _layerScratchWriter = new(8 * 1024);
    private readonly List<ulong> _retiredHandlesScratch = [];
    private bool _layerScratchInUse;
    private byte[] _mergedRingBuffer = ArrayPool<byte>.Shared.Rent(32 * 1024);
    private FerroBitmap? _fallbackBitmap;
    private FerroBitmap? _transientBitmap;
    private FerroGraphicsSurface? _reusableFallbackSurface;
    private ILibreVectorRecordingSession? _reusableFallbackVectorSession;
    private readonly Dictionary<object, FerroFont> _cachedFonts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, (uint Generation, int Width, int Height, FerroBitmap Bitmap)> _cachedTextures = new(ReferenceEqualityComparer.Instance);
    private readonly List<IDisposable> _retiredFrameResources = [];
    private readonly List<IDisposable> _fallbackFrameResources = [];
    private bool _hasTransientContent;
    private uint _nextVisualId = FirstDynamicVisualId;
    private bool _rootInitialized;
    private bool _supportsV14Batch;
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

    public int LastFrameDeduplicatedLayerCount { get; private set; }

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

    internal FerroGraphicsSurface AcquireReusableFallbackSurface(int logicalWidth, int logicalHeight, double scale)
    {
        if (_reusableFallbackSurface is not null && _reusableFallbackSurface.MatchesSize(logicalWidth, logicalHeight, scale))
        {
            _reusableFallbackSurface.PrepareForReuse();
            return _reusableFallbackSurface;
        }

        _reusableFallbackSurface?.Dispose();
        _reusableFallbackSurface = FerroGraphicsSurface.CreateBitmapBacked(logicalWidth, logicalHeight, onDispose: null, scale: scale);
        return _reusableFallbackSurface;
    }

    internal ILibreVectorRecordingSession? AcquireReusableFallbackVectorSession(int logicalWidth, int logicalHeight, double scale = 1d)
    {
        if (!LibreVectorGraphicsBridge.IsSupported)
        {
            return null;
        }

        float dpi = (float)(96d * (double.IsFinite(scale) && scale > 0d ? Math.Clamp(scale, 0.5d, 4d) : 1d));
        if (_reusableFallbackVectorSession is not null)
        {
            _reusableFallbackVectorSession.Reset(logicalWidth, logicalHeight, dpi, dpi);
            return _reusableFallbackVectorSession;
        }

        _reusableFallbackVectorSession = LibreVectorGraphicsBridge.TryCreateSession(logicalWidth, logicalHeight, dpi, dpi);
        return _reusableFallbackVectorSession;
    }

    internal bool TryAcquireLayerScratch(out FerroSceneWriter writer)
    {
        if (!_layerScratchInUse)
        {
            _layerScratchInUse = true;
            _layerScratchWriter.Reset();
            writer = _layerScratchWriter;
            return true;
        }

        writer = _pendingWriter;
        return false;
    }

    internal void ReleaseLayerScratch()
    {
        _layerScratchInUse = false;
    }

    internal FerroFont GetOrLoadFont(FerroRenderer renderer, object cacheKey, ReadOnlySpan<byte> fontBytes, uint faceIndex)
    {
        if (_cachedFonts.TryGetValue(cacheKey, out FerroFont? existing) && !existing.IsDisposed)
        {
            return existing;
        }

        if (_cachedFonts.Count >= 128)
        {
            foreach (FerroFont font in _cachedFonts.Values)
            {
                _retiredFrameResources.Add(font);
            }

            _cachedFonts.Clear();
        }

        FerroFont loaded = renderer.LoadFontBytes(fontBytes, faceIndex);
        _cachedFonts[cacheKey] = loaded;
        return loaded;
    }

    internal FerroBitmap GetOrUploadTexture(
        FerroRenderer renderer,
        object cacheKey,
        uint generation,
        int width,
        int height,
        Func<byte[]> readRgbaPixels)
    {
        if (_cachedTextures.TryGetValue(cacheKey, out (uint Generation, int Width, int Height, FerroBitmap Bitmap) entry)
            && !entry.Bitmap.IsDisposed)
        {
            if (entry.Generation == generation && entry.Width == width && entry.Height == height)
            {
                return entry.Bitmap;
            }

            if (entry.Width == width && entry.Height == height && renderer.SupportsBitmapUpdate)
            {
                byte[] updatedRgba = readRgbaPixels();
                uint updatedStride = checked((uint)width * 4u);
                if (renderer.TryUpdateBitmapRgba(entry.Bitmap, 0u, 0u, (uint)width, (uint)height, updatedStride, updatedRgba))
                {
                    _cachedTextures[cacheKey] = (generation, width, height, entry.Bitmap);
                    return entry.Bitmap;
                }
            }
        }

        if (entry.Bitmap is not null)
        {
            _retiredFrameResources.Add(entry.Bitmap);
        }
        else if (_cachedTextures.Count >= 256)
        {
            foreach ((uint _, int _, int _, FerroBitmap bmp) in _cachedTextures.Values)
            {
                _retiredFrameResources.Add(bmp);
            }

            _cachedTextures.Clear();
        }

        byte[] rgba = readRgbaPixels();
        uint stride = checked((uint)width * 4u);
        FerroBitmap uploaded = renderer.CreateBitmapRgba((uint)width, (uint)height, stride, rgba);
        _cachedTextures[cacheKey] = (generation, width, height, uploaded);
        return uploaded;
    }

    internal void RetireResources(List<IDisposable> resources)
    {
        if (resources.Count > 0)
        {
            _retiredFrameResources.AddRange(resources);
            resources.Clear();
        }
    }

    internal List<IDisposable> SwapFallbackFrameResources()
    {
        RetireResources(_fallbackFrameResources);
        return _fallbackFrameResources;
    }

    private unsafe void DrainRetiredFrameResources()
    {
        int count = _retiredFrameResources.Count;
        if (count == 0)
        {
            return;
        }

        _retiredHandlesScratch.Clear();
        FerroHostApi* batchApi = null;
        for (int i = 0; i < count; i++)
        {
            IDisposable resource = _retiredFrameResources[i];
            if (resource is FerroHostHandleBase nativeHandle)
            {
                ulong raw = nativeHandle.DetachForBatchRelease();
                if (raw != FerroHostConstants.HandleNull)
                {
                    if (batchApi == null)
                    {
                        batchApi = nativeHandle.Api;
                    }

                    if (nativeHandle.Api == batchApi)
                    {
                        _retiredHandlesScratch.Add(raw);
                    }
                    else
                    {
                        nativeHandle.Api->ReleaseAny(raw);
                    }
                }
            }
            else
            {
                resource.Dispose();
            }
        }

        if (_retiredHandlesScratch.Count > 0 && batchApi != null)
        {
            FerroHostHandleBase.ReleaseBatch(batchApi, CollectionsMarshal.AsSpan(_retiredHandlesScratch));
            _retiredHandlesScratch.Clear();
        }

        _retiredFrameResources.Clear();
    }

    internal void ClearTransientIfActive()
    {
        if (!_hasTransientContent)
        {
            return;
        }

        _hasTransientContent = false;
        ReplaceTransientBitmap(null);
        if (_rootInitialized)
        {
            _pendingWriter.BeginDrawList(TransientVisualId);
            _pendingWriter.EndDrawList();
        }
    }

    internal unsafe FerroRetainedPaintFrame BeginFrame(
        LibreRectangle surfaceBounds,
        LibreRectangle dirtyRectangle,
        Func<LibreRectangle, FerroGraphicsSurface?>? graphicsSurfaceFactory = null,
        FerroRenderer? renderer = null,
        double scale = 1d,
        ReadOnlyMemory<LibreRectangle>? dirtyRectangles = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _supportsV14Batch = renderer is not null && FerroHostLibraryLoader.HasSlot(renderer.Api, 75);
        EnsureRootInitialized(surfaceBounds);
        ClearTransientIfActive();
        _fallbackWriter.Reset();
        return new FerroRetainedPaintFrame(
            this,
            _pendingWriter,
            _fallbackWriter,
            surfaceBounds,
            dirtyRectangle,
            graphicsSurfaceFactory,
            renderer,
            scale,
            dirtyRectangles);
    }

    internal LayerOpenResult OpenOrReuseLayer(
        LibreHandle target,
        LibreRectangle bounds,
        LibreRectangle clipRectangle,
        ReadOnlySpan<LibreRectangle> dirtyRectangles,
        List<uint> frameOrder,
        bool isOpaqueContent = false)
    {
        LibreRectangle localClip = new(
            clipRectangle.X - bounds.X,
            clipRectangle.Y - bounds.Y,
            clipRectangle.Width,
            clipRectangle.Height);

        bool isNew = !_layers.TryGetValue(target, out RetainedLayerState? state);
        if (isNew)
        {
            uint visualId = _nextVisualId++;
            state = new RetainedLayerState(visualId)
            {
                Bounds = bounds,
                LocalClip = localClip,
            };
            _layers.Add(target, state);
            _pendingWriter.CreateVisual(visualId, FerroHostVisualKind.DrawList);
            if (_supportsV14Batch)
            {
                _pendingWriter.UpdateVisualBatch(
                    visualId,
                    FerroHostVisualUpdateMask.Bounds
                    | FerroHostVisualUpdateMask.ClipRect
                    | FerroHostVisualUpdateMask.Visible
                    | FerroHostVisualUpdateMask.HitTestVisible
                    | FerroHostVisualUpdateMask.Tag,
                    x: bounds.X,
                    y: bounds.Y,
                    width: bounds.Width,
                    height: bounds.Height,
                    visible: true,
                    hasClipRect: true,
                    clipX: localClip.X,
                    clipY: localClip.Y,
                    clipW: localClip.Width,
                    clipH: localClip.Height,
                    userTag: unchecked((ulong)(long)target.Value),
                    hitTestVisible: true);
            }
            else
            {
                _pendingWriter.SetTag(visualId, unchecked((ulong)(long)target.Value));
                _pendingWriter.SetHitTestVisible(visualId, true);
                _pendingWriter.SetVisible(visualId, true);
                _pendingWriter.SetBounds(visualId, bounds.X, bounds.Y, bounds.Width, bounds.Height);
                _pendingWriter.SetClipRect(visualId, localClip.X, localClip.Y, localClip.Width, localClip.Height);
            }
        }

        frameOrder.Add(state!.VisualId);

        bool sizeChanged = isNew
            || state.Bounds.Width != bounds.Width
            || state.Bounds.Height != bounds.Height;
        bool positionChanged = !isNew
            && (state.Bounds.X != bounds.X || state.Bounds.Y != bounds.Y);
        bool boundsChanged = isNew || sizeChanged || positionChanged;
        bool clipChanged = isNew || state.LocalClip != localClip;
        bool clipExpanded = !isNew && state.HasPaintedContent && !Contains(state.PaintedLocalClip, localClip);

        if (!isNew)
        {
            if (boundsChanged && clipChanged && _supportsV14Batch)
            {
                state.Bounds = bounds;
                state.LocalClip = localClip;
                _pendingWriter.UpdateVisualBatch(
                    state.VisualId,
                    FerroHostVisualUpdateMask.Bounds | FerroHostVisualUpdateMask.ClipRect,
                    x: bounds.X,
                    y: bounds.Y,
                    width: bounds.Width,
                    height: bounds.Height,
                    hasClipRect: true,
                    clipX: localClip.X,
                    clipY: localClip.Y,
                    clipW: localClip.Width,
                    clipH: localClip.Height);
                if (sizeChanged)
                {
                    state.InvalidateDrawListCache();
                }
            }
            else
            {
                if (boundsChanged)
                {
                    state.Bounds = bounds;
                    _pendingWriter.SetBounds(state.VisualId, bounds.X, bounds.Y, bounds.Width, bounds.Height);
                    if (sizeChanged)
                    {
                        state.InvalidateDrawListCache();
                    }
                }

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
            }
        }

        bool intersectsAny = false;
        LibreRectangle localDirtyUnion = default;
        bool hasLocalDirty = false;
        for (int i = 0; i < dirtyRectangles.Length; i++)
        {
            LibreRectangle dirty = dirtyRectangles[i];
            if (Intersects(bounds, dirty))
            {
                intersectsAny = true;
                int x1 = Math.Max(bounds.X, dirty.X) - bounds.X;
                int y1 = Math.Max(bounds.Y, dirty.Y) - bounds.Y;
                int x2 = Math.Min(bounds.Right, dirty.Right) - bounds.X;
                int y2 = Math.Min(bounds.Bottom, dirty.Bottom) - bounds.Y;
                if (x2 > x1 && y2 > y1)
                {
                    LibreRectangle localPiece = new(x1, y1, x2 - x1, y2 - y1);
                    if (!hasLocalDirty)
                    {
                        localDirtyUnion = localPiece;
                        hasLocalDirty = true;
                    }
                    else
                    {
                        int ux1 = Math.Min(localDirtyUnion.X, localPiece.X);
                        int uy1 = Math.Min(localDirtyUnion.Y, localPiece.Y);
                        int ux2 = Math.Max(localDirtyUnion.Right, localPiece.Right);
                        int uy2 = Math.Max(localDirtyUnion.Bottom, localPiece.Bottom);
                        localDirtyUnion = new LibreRectangle(ux1, uy1, ux2 - ux1, uy2 - uy1);
                    }
                }
            }
        }

        bool isPartialDirty = !isNew
            && !boundsChanged
            && !clipChanged
            && !clipExpanded
            && state.HasPaintedContent
            && hasLocalDirty
            && (localDirtyUnion.X > 0
                || localDirtyUnion.Y > 0
                || localDirtyUnion.Width < bounds.Width
                || localDirtyUnion.Height < bounds.Height);

        // Pure translation fast path: when only position changed (size unchanged, painted clip still
        // covers localClip, already painted, and not intersecting any dirty rect), SetBounds alone
        // moves the retained visual (and any active overlay patches) on the GPU!
        bool needsRepaint = isNew || sizeChanged || clipExpanded || !state.HasPaintedContent || intersectsAny;

        PatchVisualState? activePatch = null;
        LibreRectangle? effectivePartialRect = null;

        if (needsRepaint)
        {
            if (isPartialDirty && isOpaqueContent && state.HasVectorContent && state.LastBaseCommandCount >= 200u)
            {
                LibreRectangle clippedPatch = IntersectRect(localDirtyUnion, localClip);
                long fullArea = (long)bounds.Width * bounds.Height;
                long patchArea = (long)clippedPatch.Width * clippedPatch.Height;
                if (clippedPatch.Width > 0 && clippedPatch.Height > 0 && patchArea * 4L <= fullArea)
                {
                    activePatch = AcquireOrCompactPatchVisual(state, bounds, clippedPatch);
                    if (activePatch is not null)
                    {
                        effectivePartialRect = clippedPatch;
                    }
                }
            }

            if (activePatch is null)
            {
                // Full repaint of base layer: retire any accumulated partial overlay patches.
                DestroyLayerPatches(state);
                effectivePartialRect = isPartialDirty ? localDirtyUnion : null;
            }
        }

        // Patches are attached as children of state.VisualId with parent-local bounds matching
        // their dirty sub-rect, so they move automatically with state.VisualId and NEVER disturb
        // ControlLayersContainerId's child list (zero full-window structural redraw!).
        return new LayerOpenResult(state, needsRepaint, effectivePartialRect, activePatch);
    }

    private const int MaxPatchesPerLayer = 16;

    private PatchVisualState? AcquireOrCompactPatchVisual(
        RetainedLayerState state,
        LibreRectangle bounds,
        LibreRectangle localPatchClip)
    {
        _ = bounds;
        List<PatchVisualState> patches = state.GetOrCreatePatches();

        // Fast reuse: if an existing patch has identical rect and no later patch overlaps it, reuse in-place!
        for (int i = patches.Count - 1; i >= 0; i--)
        {
            PatchVisualState candidate = patches[i];
            if (candidate.LocalClip == localPatchClip)
            {
                bool occludedAbove = false;
                for (int j = i + 1; j < patches.Count; j++)
                {
                    if (Intersects(patches[j].LocalClip, localPatchClip))
                    {
                        occludedAbove = true;
                        break;
                    }
                }

                if (!occludedAbove)
                {
                    return candidate;
                }

                break;
            }
        }

        // Prune any prior patches completely covered by this opaque patch.
        for (int i = patches.Count - 1; i >= 0; i--)
        {
            if (Contains(localPatchClip, patches[i].LocalClip))
            {
                PatchVisualState covered = patches[i];
                patches.RemoveAt(i);
                RetireResources(covered.ActiveResources);
                covered.Dispose();
                _pendingWriter.RemoveChild(state.VisualId, covered.VisualId);
                _pendingWriter.DestroyVisual(covered.VisualId);
            }
        }

        if (patches.Count >= MaxPatchesPerLayer)
        {
            // Too many distinct patches accumulated: trigger clean full-layer compaction.
            return null;
        }

        uint patchId = _nextVisualId++;
        int patchZ = state.NextPatchZIndex();
        PatchVisualState created = new(patchId, localPatchClip);
        patches.Add(created);
        _pendingWriter.CreateVisual(patchId, FerroHostVisualKind.DrawList);
        if (_supportsV14Batch)
        {
            _pendingWriter.UpdateVisualBatch(
                patchId,
                FerroHostVisualUpdateMask.Bounds
                | FerroHostVisualUpdateMask.ClipRect
                | FerroHostVisualUpdateMask.Visible
                | FerroHostVisualUpdateMask.HitTestVisible,
                x: localPatchClip.X,
                y: localPatchClip.Y,
                width: localPatchClip.Width,
                height: localPatchClip.Height,
                visible: true,
                hasClipRect: true,
                clipX: 0f,
                clipY: 0f,
                clipW: localPatchClip.Width,
                clipH: localPatchClip.Height,
                hitTestVisible: false);
        }
        else
        {
            _pendingWriter.SetHitTestVisible(patchId, false);
            _pendingWriter.SetVisible(patchId, true);
            _pendingWriter.SetBounds(patchId, localPatchClip.X, localPatchClip.Y, localPatchClip.Width, localPatchClip.Height);
            _pendingWriter.SetClipRect(patchId, 0f, 0f, localPatchClip.Width, localPatchClip.Height);
        }

        _pendingWriter.AddChild(state.VisualId, patchId, patchZ);
        return created;
    }

    private void DestroyLayerPatches(RetainedLayerState state)
    {
        if (state.Patches is not { Count: > 0 } patches)
        {
            return;
        }

        for (int i = 0; i < patches.Count; i++)
        {
            PatchVisualState patch = patches[i];
            RetireResources(patch.ActiveResources);
            patch.Dispose();
            _pendingWriter.RemoveChild(state.VisualId, patch.VisualId);
            _pendingWriter.DestroyVisual(patch.VisualId);
        }

        patches.Clear();
    }

    internal void CompleteFrame(
        HashSet<LibreHandle> visited,
        List<uint> orderedLayerVisualIds,
        int repaintedCount,
        int reusedCount,
        int deduplicatedCount,
        bool fallbackDirty)
    {
        LastFrameRepaintedLayerCount = repaintedCount;
        LastFrameReusedLayerCount = reusedCount;
        LastFrameDeduplicatedLayerCount = deduplicatedCount;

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
                        DestroyLayerPatches(state);
                        RetireResources(state.ActiveVectorResources);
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
            if (_supportsV14Batch)
            {
                _pendingWriter.SetChildren(ControlLayersContainerId, CollectionsMarshal.AsSpan(orderedLayerVisualIds));
            }
            else
            {
                _pendingWriter.ClearChildren(ControlLayersContainerId);
                for (int i = 0; i < orderedLayerVisualIds.Count; i++)
                {
                    _pendingWriter.AddChild(ControlLayersContainerId, orderedLayerVisualIds[i], i);
                }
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

        _hasTransientContent = true;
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
        FerroHostFrameStats stats = compositor.SubmitAndRenderRing(target, ring, timestampSec);
        ResetPendingWriters();
        DrainRetiredFrameResources();
        return stats;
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
        _reusableFallbackVectorSession?.Dispose();
        _reusableFallbackVectorSession = null;
        _reusableFallbackSurface?.Dispose();
        _reusableFallbackSurface = null;
        ReplaceFallbackBitmap(null);
        ReplaceTransientBitmap(null);
        RetireResources(_fallbackFrameResources);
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
        DrainRetiredFrameResources();
        foreach (FerroFont font in _cachedFonts.Values)
        {
            font.Dispose();
        }

        _cachedFonts.Clear();
        foreach ((uint _, int _, int _, FerroBitmap bmp) in _cachedTextures.Values)
        {
            bmp.Dispose();
        }

        _cachedTextures.Clear();
        _lastCommittedLayerOrder.Clear();
        _pendingWriter.Dispose();
        _fallbackWriter.Dispose();
        _layerScratchWriter.Dispose();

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

    internal static bool Contains(LibreRectangle outer, LibreRectangle inner)
        => outer.Width > 0
            && outer.Height > 0
            && inner.X >= outer.X
            && inner.Y >= outer.Y
            && inner.Right <= outer.Right
            && inner.Bottom <= outer.Bottom;

    internal static LibreRectangle IntersectRect(LibreRectangle a, LibreRectangle b)
    {
        int x1 = Math.Max(a.X, b.X);
        int y1 = Math.Max(a.Y, b.Y);
        int x2 = Math.Min(a.Right, b.Right);
        int y2 = Math.Min(a.Bottom, b.Bottom);
        return x2 > x1 && y2 > y1 ? new LibreRectangle(x1, y1, x2 - x1, y2 - y1) : default;
    }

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

    internal readonly record struct LayerOpenResult(
        RetainedLayerState State,
        bool NeedsRepaint,
        LibreRectangle? PartialLocalDirtyRect = null,
        PatchVisualState? ActivePatch = null);

    internal sealed class PatchVisualState(uint visualId, LibreRectangle localClip) : IDisposable
    {
        private readonly List<IDisposable> _activeResources = [];

        internal uint VisualId { get; } = visualId;

        internal LibreRectangle LocalClip { get; } = localClip;

        internal List<IDisposable> ActiveResources => _activeResources;

        public void Dispose()
        {
            for (int i = 0; i < _activeResources.Count; i++)
            {
                _activeResources[i].Dispose();
            }

            _activeResources.Clear();
        }
    }

    internal sealed class RetainedLayerState(uint visualId) : IDisposable
    {
        private FerroBitmap? _ownedBitmap;
        private int _ownedBitmapWidth;
        private int _ownedBitmapHeight;
        private FerroGraphicsSurface? _reusableSurface;
        private ILibreVectorRecordingSession? _vectorSession;
        private readonly List<IDisposable> _activeVectorResources = [];
        private List<PatchVisualState>? _patches;
        private int _nextPatchZIndex;
        private byte[]? _lastDrawListBytes;
        private int _lastDrawListLen;
        private ulong _lastDrawListHash;
        private bool _hasLastDrawList;

        internal uint VisualId { get; } = visualId;

        internal LibreRectangle Bounds { get; set; }

        internal LibreRectangle LocalClip { get; set; }

        internal LibreRectangle PaintedLocalClip { get; set; }

        internal bool HasPaintedContent { get; set; }

        internal bool HasVectorContent { get; set; }

        internal uint LastBaseCommandCount { get; set; }

        internal uint? UniformRgba8 { get; set; }

        internal List<IDisposable> ActiveVectorResources => _activeVectorResources;

        internal List<PatchVisualState>? Patches => _patches;

        internal List<PatchVisualState> GetOrCreatePatches() => _patches ??= [];

        internal int NextPatchZIndex() => ++_nextPatchZIndex;

        internal FerroBitmap? OwnedBitmap => _ownedBitmap;

        internal int OwnedBitmapWidth => _ownedBitmapWidth;

        internal int OwnedBitmapHeight => _ownedBitmapHeight;

        internal void InvalidateDrawListCache()
        {
            _hasLastDrawList = false;
            _lastDrawListLen = 0;
        }

        internal bool ShouldEmitDrawList(ReadOnlySpan<byte> recordedBody, bool canDeduplicate)
        {
            if (!canDeduplicate)
            {
                _hasLastDrawList = false;
                _lastDrawListLen = 0;
                return true;
            }

            ulong hash = ComputeFnv1a64(recordedBody);
            if (_hasLastDrawList
                && _lastDrawListLen == recordedBody.Length
                && _lastDrawListHash == hash
                && _lastDrawListBytes is not null
                && recordedBody.SequenceEqual(_lastDrawListBytes.AsSpan(0, _lastDrawListLen)))
            {
                return false;
            }

            if (recordedBody.Length > 0)
            {
                if (_lastDrawListBytes is null || _lastDrawListBytes.Length < recordedBody.Length)
                {
                    _lastDrawListBytes = new byte[Math.Max(recordedBody.Length, 256)];
                }

                recordedBody.CopyTo(_lastDrawListBytes);
            }

            _lastDrawListLen = recordedBody.Length;
            _lastDrawListHash = hash;
            _hasLastDrawList = true;
            return true;
        }

        private static ulong ComputeFnv1a64(ReadOnlySpan<byte> data)
        {
            const ulong OffsetBasis = 14695981039346656037UL;
            const ulong Prime = 1099511628211UL;
            ulong hash = OffsetBasis;
            ReadOnlySpan<ulong> words = MemoryMarshal.Cast<byte, ulong>(data);
            for (int w = 0; w < words.Length; w++)
            {
                hash ^= words[w];
                hash *= Prime;
            }

            int i = words.Length * 8;
            for (; i < data.Length; i++)
            {
                hash ^= data[i];
                hash *= Prime;
            }

            return hash;
        }

        internal ILibreVectorRecordingSession? AcquireReusableVectorSession(int logicalWidth, int logicalHeight, double scale = 1d)
        {
            if (!LibreVectorGraphicsBridge.IsSupported)
            {
                return null;
            }

            float dpi = (float)(96d * (double.IsFinite(scale) && scale > 0d ? Math.Clamp(scale, 0.5d, 4d) : 1d));
            if (_vectorSession is not null)
            {
                _vectorSession.Reset(logicalWidth, logicalHeight, dpi, dpi);
                return _vectorSession;
            }

            _vectorSession = LibreVectorGraphicsBridge.TryCreateSession(logicalWidth, logicalHeight, dpi, dpi);
            return _vectorSession;
        }

        internal FerroGraphicsSurface AcquireReusableSurface(
            int logicalWidth,
            int logicalHeight,
            double scale,
            out bool reusedExisting)
        {
            if (_reusableSurface is not null && _reusableSurface.MatchesSize(logicalWidth, logicalHeight, scale))
            {
                reusedExisting = true;
                return _reusableSurface;
            }

            _reusableSurface?.Dispose();
            _reusableSurface = FerroGraphicsSurface.CreateBitmapBacked(logicalWidth, logicalHeight, onDispose: null, scale: scale);
            HasPaintedContent = false;
            UniformRgba8 = null;
            reusedExisting = false;
            return _reusableSurface;
        }

        internal void ReplaceOwnedBitmap(FerroBitmap? bitmap, int width = 0, int height = 0)
        {
            _ownedBitmapWidth = bitmap is not null ? width : 0;
            _ownedBitmapHeight = bitmap is not null ? height : 0;
            FerroBitmap? previous = Interlocked.Exchange(ref _ownedBitmap, bitmap);
            previous?.Dispose();
        }

        public void Dispose()
        {
            if (_patches is not null)
            {
                for (int i = 0; i < _patches.Count; i++)
                {
                    _patches[i].Dispose();
                }

                _patches.Clear();
            }

            _vectorSession?.Dispose();
            _vectorSession = null;
            for (int i = 0; i < _activeVectorResources.Count; i++)
            {
                _activeVectorResources[i].Dispose();
            }

            _activeVectorResources.Clear();
            _reusableSurface?.Dispose();
            _reusableSurface = null;
            HasPaintedContent = false;
            HasVectorContent = false;
            LastBaseCommandCount = 0u;
            PaintedLocalClip = default;
            UniformRgba8 = null;
            InvalidateDrawListCache();
            ReplaceOwnedBitmap(null);
        }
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
