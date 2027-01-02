// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using FerroUI.Host.Interop;
using LibreWinForms.Drawing.Abstractions;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

/// <summary>
/// Extended frame-scoped retained control layer providing both canonical <see cref="System.Drawing.Graphics"/>
/// and direct zero-P/Invoke <see cref="ILibreDrawingCommandSink"/> access into the control's <c>'FHS1'</c> visual.
/// </summary>
public interface IFerroPaintLayer : ILibrePaintLayer
{
    /// <summary>The native compositor visual ID owned by this control layer.</summary>
    uint VisualId { get; }

    /// <summary><see langword="true"/> when the layer was skipped because it did not intersect the dirty rect.</summary>
    bool IsRetainedUnchanged { get; }

    /// <summary>
    /// Direct zero-allocation <c>'FHS1'</c> command sink for this layer, or <see langword="null"/>
    /// when <see cref="IsRetainedUnchanged"/> is <see langword="true"/>.
    /// </summary>
    ILibreDrawingCommandSink? CommandSink { get; }
}

/// <summary>
/// Frame-scoped <see cref="ILibreRetainedPaintFrame"/> backed by <see cref="FerroRetainedSceneTree"/>
/// and <see cref="FerroSceneWriter"/> (<c>'FHS1'</c>).
/// </summary>
public sealed class FerroRetainedPaintFrame : ILibreRetainedPaintFrame
{
    private readonly FerroRetainedSceneTree _tree;
    private readonly FerroSceneWriter _frameWriter;
    private readonly FerroSceneWriter _fallbackWriter;
    private readonly Func<LibreRectangle, FerroGraphicsSurface?>? _graphicsSurfaceFactory;
    private readonly FerroRenderer? _renderer;
    private readonly double _scale;
    private readonly ReadOnlyMemory<LibreRectangle> _dirtyRectangles;
    private readonly LibreRectangle[]? _singleDirtyFallback;
    private readonly HashSet<LibreHandle> _visited = [];
    private readonly List<uint> _orderedVisualIds = [];
    private FerroDrawingCommandSink? _fallbackSink;
    private FerroGraphicsSurface? _fallbackSurface;
    private ILibreVectorRecordingSession? _fallbackVectorSession;
    private bool _ownsFallbackSurface;
    private bool _fallbackStarted;
    private int _repaintedLayers;
    private int _reusedLayers;
    private int _deduplicatedLayers;
    private bool _completed;

    internal FerroRetainedPaintFrame(
        FerroRetainedSceneTree tree,
        FerroSceneWriter frameWriter,
        FerroSceneWriter fallbackWriter,
        LibreRectangle surfaceBounds,
        LibreRectangle dirtyRectangle,
        Func<LibreRectangle, FerroGraphicsSurface?>? graphicsSurfaceFactory,
        FerroRenderer? renderer,
        double scale = 1d,
        ReadOnlyMemory<LibreRectangle>? dirtyRectangles = null)
    {
        _tree = tree ?? throw new ArgumentNullException(nameof(tree));
        _frameWriter = frameWriter ?? throw new ArgumentNullException(nameof(frameWriter));
        _fallbackWriter = fallbackWriter ?? throw new ArgumentNullException(nameof(fallbackWriter));
        SurfaceBounds = surfaceBounds;
        DirtyRectangle = dirtyRectangle;
        _graphicsSurfaceFactory = graphicsSurfaceFactory;
        _renderer = renderer;
        _scale = double.IsFinite(scale) && scale > 0d ? Math.Clamp(scale, 0.5d, 4d) : 1d;
        if (dirtyRectangles.HasValue)
        {
            _dirtyRectangles = dirtyRectangles.Value;
        }
        else
        {
            _singleDirtyFallback = [dirtyRectangle];
            _dirtyRectangles = _singleDirtyFallback;
        }
    }

    public LibreRectangle SurfaceBounds { get; }

    public LibreRectangle DirtyRectangle { get; }

    /// <summary>
    /// Direct zero-P/Invoke <c>'FHS1'</c> command sink targeting Band 1 (fallback visual).
    /// </summary>
    public ILibreDrawingCommandSink FallbackSink
    {
        get
        {
            ObjectDisposedException.ThrowIf(_completed, this);
            EnsureFallbackStarted();
            _fallbackSink ??= new FerroDrawingCommandSink(_fallbackWriter, ownsWriter: false);
            return _fallbackSink;
        }
    }

    /// <summary>
    /// Lazily creates a canonical <see cref="System.Drawing.Graphics"/> surface for Band 1 (fallback visual).
    /// Accessing only <see cref="FallbackSink"/> or <see cref="OpenFerroLayer"/> avoids allocating any
    /// <see cref="System.Drawing.Bitmap"/> or <see cref="System.Drawing.Graphics"/> instance.
    /// </summary>
    public Graphics Graphics
    {
        get
        {
            ObjectDisposedException.ThrowIf(_completed, this);
            if (_fallbackVectorSession is not null)
            {
                return _fallbackVectorSession.Graphics;
            }

            if (_fallbackSurface is null)
            {
                EnsureFallbackStarted();
                if (_graphicsSurfaceFactory is not null)
                {
                    _fallbackSurface = CreateGraphicsSurface(SurfaceBounds);
                    _ownsFallbackSurface = true;
                }
                else if (_renderer is not null
                    && _tree.AcquireReusableFallbackVectorSession(
                        Math.Max(1, SurfaceBounds.Width),
                        Math.Max(1, SurfaceBounds.Height),
                        _scale) is { } vectorSession)
                {
                    _fallbackVectorSession = vectorSession;
                    return _fallbackVectorSession.Graphics;
                }
                else
                {
                    _fallbackSurface = _tree.AcquireReusableFallbackSurface(
                        Math.Max(1, SurfaceBounds.Width),
                        Math.Max(1, SurfaceBounds.Height),
                        _scale);
                    _ownsFallbackSurface = false;
                }
            }

            return _fallbackSurface.Graphics;
        }
    }

    public ILibrePaintLayer OpenLayer(
        LibreHandle target,
        LibreRectangle bounds,
        LibreRectangle clipRectangle)
        => OpenFerroLayer(target, bounds, clipRectangle, isOpaqueContent: false);

    public ILibrePaintLayer OpenLayer(
        LibreHandle target,
        LibreRectangle bounds,
        LibreRectangle clipRectangle,
        bool isOpaqueContent)
        => OpenFerroLayer(target, bounds, clipRectangle, isOpaqueContent);

    public IFerroPaintLayer OpenFerroLayer(
        LibreHandle target,
        LibreRectangle bounds,
        LibreRectangle clipRectangle,
        bool isOpaqueContent = false)
    {
        ObjectDisposedException.ThrowIf(_completed, this);
        if (target.IsNull)
        {
            throw new ArgumentException("A retained paint layer requires a live control handle.", nameof(target));
        }

        if (!_visited.Add(target))
        {
            throw new InvalidOperationException("A control can open only one retained layer per paint frame.");
        }

        FerroRetainedSceneTree.LayerOpenResult result = _tree.OpenOrReuseLayer(
            target,
            bounds,
            clipRectangle,
            _dirtyRectangles.Span,
            _orderedVisualIds,
            isOpaqueContent);

        if (!result.NeedsRepaint)
        {
            _reusedLayers++;
            return new EmptyFerroPaintLayer(result.State.VisualId);
        }

        _repaintedLayers++;
        uint targetVisualId = result.ActivePatch?.VisualId ?? result.State.VisualId;
        bool useScratch = _tree.TryAcquireLayerScratch(out FerroSceneWriter targetWriter);
        if (!useScratch)
        {
            _frameWriter.BeginDrawList(targetVisualId);
        }

        return new RecordingFerroPaintLayer(
            this,
            result.State,
            result.ActivePatch,
            _frameWriter,
            targetWriter,
            useScratch,
            bounds,
            clipRectangle,
            result.PartialLocalDirtyRect,
            _renderer,
            _scale);
    }

    internal void MarkLayerDeduplicated()
    {
        _deduplicatedLayers++;
    }

    internal void Complete()
    {
        if (_completed)
        {
            return;
        }

        _completed = true;

        if (_fallbackVectorSession is not null)
        {
            if (_renderer is not null)
            {
                List<IDisposable> activeResources = _tree.SwapFallbackFrameResources();
                FerroVectorDrawSink sink = new(_fallbackWriter, _renderer, _tree, activeResources);
                _fallbackVectorSession.ReplayTo(sink);
            }

            _fallbackVectorSession = null;
        }
        else if (_fallbackSurface is not null)
        {
            if (_renderer is not null)
            {
                FerroBitmap? bitmap = _fallbackSurface.UploadToFerroBitmap(_renderer);
                _tree.ReplaceFallbackBitmap(bitmap);
                if (bitmap is not null)
                {
                    _fallbackWriter.DrawBitmap(
                        bitmap,
                        0f,
                        0f,
                        _fallbackSurface.Width,
                        _fallbackSurface.Height,
                        0f,
                        0f,
                        SurfaceBounds.Width,
                        SurfaceBounds.Height);
                }
            }

            if (_ownsFallbackSurface)
            {
                _fallbackSurface.Dispose();
            }

            _fallbackSurface = null;
            _ownsFallbackSurface = false;
        }

        _fallbackSink?.Dispose();
        _fallbackSink = null;

        _tree.CompleteFrame(
            _visited,
            _orderedVisualIds,
            _repaintedLayers,
            _reusedLayers,
            _deduplicatedLayers,
            _fallbackStarted);
    }

    private void EnsureFallbackStarted()
    {
        if (!_fallbackStarted)
        {
            _fallbackStarted = true;
            _fallbackWriter.BeginDrawList(FerroRetainedSceneTree.FallbackVisualId);
        }
    }

    internal bool HasCustomGraphicsSurfaceFactory => _graphicsSurfaceFactory is not null;

    internal FerroGraphicsSurface CreateGraphicsSurface(LibreRectangle bounds)
    {
        FerroGraphicsSurface? custom = _graphicsSurfaceFactory?.Invoke(bounds);
        if (custom is not null)
        {
            return custom;
        }

        return FerroGraphicsSurface.CreateBitmapBacked(
            Math.Max(1, bounds.Width),
            Math.Max(1, bounds.Height),
            scale: _scale);
    }

    private sealed class RecordingFerroPaintLayer : IFerroPaintLayer
    {
        private readonly FerroRetainedPaintFrame _owner;
        private readonly FerroRetainedSceneTree.RetainedLayerState _state;
        private readonly FerroRetainedSceneTree.PatchVisualState? _activePatch;
        private readonly FerroSceneWriter _frameWriter;
        private readonly FerroSceneWriter _writer;
        private readonly bool _usesScratchWriter;
        private readonly LibreRectangle _bounds;
        private readonly LibreRectangle _clipRectangle;
        private readonly LibreRectangle? _partialLocalDirtyRect;
        private readonly FerroRenderer? _renderer;
        private readonly double _scale;
        private readonly FerroDrawingCommandSink _sink;
        private FerroGraphicsSurface? _surface;
        private ILibreVectorRecordingSession? _vectorSession;
        private bool _ownsSurface;
        private bool _usedPartialDirty;
        private int _disposed;

        internal RecordingFerroPaintLayer(
            FerroRetainedPaintFrame owner,
            FerroRetainedSceneTree.RetainedLayerState state,
            FerroRetainedSceneTree.PatchVisualState? activePatch,
            FerroSceneWriter frameWriter,
            FerroSceneWriter writer,
            bool usesScratchWriter,
            LibreRectangle bounds,
            LibreRectangle clipRectangle,
            LibreRectangle? partialLocalDirtyRect,
            FerroRenderer? renderer,
            double scale)
        {
            _owner = owner;
            _state = state;
            _activePatch = activePatch;
            _frameWriter = frameWriter;
            _writer = writer;
            _usesScratchWriter = usesScratchWriter;
            _bounds = bounds;
            _clipRectangle = clipRectangle;
            _partialLocalDirtyRect = partialLocalDirtyRect;
            _renderer = renderer;
            _scale = scale;
            _sink = new FerroDrawingCommandSink(writer, ownsWriter: false);
        }

        public uint VisualId => _activePatch?.VisualId ?? _state.VisualId;

        public bool IsRetainedUnchanged => false;

        public ILibreDrawingCommandSink? CommandSink => Volatile.Read(ref _disposed) == 0 ? _sink : null;

        public LibreRectangle? PartialLocalClipRectangle => _activePatch is not null ? _partialLocalDirtyRect : null;

        public Graphics? Graphics
        {
            get
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return null;
                }

                if (_vectorSession is not null)
                {
                    return _vectorSession.Graphics;
                }

                if (_surface is null)
                {
                    RectangleF localClip = new(
                        _clipRectangle.X - _bounds.X,
                        _clipRectangle.Y - _bounds.Y,
                        _clipRectangle.Width,
                        _clipRectangle.Height);

                    if (!_owner.HasCustomGraphicsSurfaceFactory
                        && _renderer is not null
                        && _state.AcquireReusableVectorSession(
                            Math.Max(1, _bounds.Width),
                            Math.Max(1, _bounds.Height),
                            _scale) is { } vectorSession)
                    {
                        _vectorSession = vectorSession;
                        RectangleF effectiveClip = _activePatch is not null && _partialLocalDirtyRect is { } partial
                            ? RectangleF.Intersect(localClip, new RectangleF(partial.X, partial.Y, partial.Width, partial.Height))
                            : localClip;
                        _vectorSession.Graphics.SetClip(effectiveClip);
                        return _vectorSession.Graphics;
                    }

                    if (_owner.HasCustomGraphicsSurfaceFactory)
                    {
                        _surface = _owner.CreateGraphicsSurface(_bounds);
                        _ownsSurface = true;
                        _usedPartialDirty = false;
                        _surface.Graphics.SetClip(localClip);
                    }
                    else
                    {
                        _surface = _state.AcquireReusableSurface(
                            Math.Max(1, _bounds.Width),
                            Math.Max(1, _bounds.Height),
                            _scale,
                            out bool reusedExisting);
                        _ownsSurface = false;

                        if (reusedExisting && _state.HasPaintedContent && _partialLocalDirtyRect is { } dirty)
                        {
                            RectangleF dirtyF = new(dirty.X, dirty.Y, dirty.Width, dirty.Height);
                            RectangleF effectiveClip = RectangleF.Intersect(localClip, dirtyF);
                            if (effectiveClip.Width > 0f && effectiveClip.Height > 0f)
                            {
                                _surface.PrepareForPartialReuse(effectiveClip);
                                _usedPartialDirty = true;
                            }
                            else
                            {
                                _surface.PrepareForReuse();
                                _surface.Graphics.SetClip(localClip);
                                _usedPartialDirty = false;
                            }
                        }
                        else
                        {
                            if (reusedExisting)
                            {
                                _surface.PrepareForReuse();
                            }

                            _surface.Graphics.SetClip(localClip);
                            _usedPartialDirty = false;
                        }
                    }
                }

                return _surface.Graphics;
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            List<IDisposable> targetResources = _activePatch is not null
                ? _activePatch.ActiveResources
                : _state.ActiveVectorResources;
            bool hadPriorEphemeralResources = targetResources.Count > 0;
            bool usedNonUniformBitmap = false;
            try
            {
                if (_vectorSession is not null)
                {
                    if (_renderer is not null)
                    {
                        _owner._tree.RetireResources(targetResources);
                        bool shiftedPatch = _activePatch is not null
                            && (_activePatch.LocalClip.X != 0 || _activePatch.LocalClip.Y != 0);
                        if (shiftedPatch)
                        {
                            _writer.PushTransform(
                                1f, 0f, 0f, 1f,
                                -_activePatch!.LocalClip.X,
                                -_activePatch.LocalClip.Y);
                        }

                        FerroVectorDrawSink vectorSink = new(
                            _writer,
                            _renderer,
                            _owner._tree,
                            targetResources);
                        _vectorSession.ReplayTo(vectorSink);

                        if (shiftedPatch)
                        {
                            _writer.Pop(1u);
                        }
                    }

                    _state.HasPaintedContent = true;
                    _state.HasVectorContent = true;
                    if (_activePatch is null)
                    {
                        _state.PaintedLocalClip = _state.LocalClip;
                    }

                    _vectorSession = null;
                }
                else if (_surface is not null)
                {
                    if (_renderer is not null)
                    {
                        _surface.EmitLayerToSceneWriter(
                            _writer,
                            _renderer,
                            _state,
                            _bounds,
                            _usedPartialDirty ? _partialLocalDirtyRect : null);
                        usedNonUniformBitmap = !_state.UniformRgba8.HasValue;
                    }

                    _state.HasPaintedContent = true;
                    _state.HasVectorContent = false;
                    if (_activePatch is null)
                    {
                        _state.PaintedLocalClip = _state.LocalClip;
                    }

                    if (_ownsSurface)
                    {
                        _surface.Dispose();
                    }

                    _surface = null;
                    _ownsSurface = false;
                }
                else
                {
                    _state.HasPaintedContent = true;
                    if (_activePatch is null)
                    {
                        _state.PaintedLocalClip = _state.LocalClip;
                    }
                }

                _sink.Dispose();
                uint targetVisualId = _activePatch?.VisualId ?? _state.VisualId;
                if (_usesScratchWriter)
                {
                    ReadOnlySpan<byte> body = _writer.GetBodySpan();
                    uint opCount = _writer.CommandCount;
                    if (_activePatch is null)
                    {
                        _state.LastBaseCommandCount = opCount;
                    }

                    bool canDeduplicate = _activePatch is null
                        && !hadPriorEphemeralResources
                        && targetResources.Count == 0
                        && !usedNonUniformBitmap;
                    if (_activePatch is not null || _state.ShouldEmitDrawList(body, canDeduplicate))
                    {
                        _frameWriter.BeginDrawList(targetVisualId);
                        if (!body.IsEmpty && opCount > 0u)
                        {
                            _frameWriter.AppendRawCommands(body, opCount);
                        }

                        _frameWriter.EndDrawList();
                    }
                    else
                    {
                        _owner.MarkLayerDeduplicated();
                    }
                }
                else
                {
                    _frameWriter.EndDrawList();
                }
            }
            finally
            {
                if (_usesScratchWriter)
                {
                    _owner._tree.ReleaseLayerScratch();
                }
            }
        }
    }

    private sealed class EmptyFerroPaintLayer(uint visualId) : IFerroPaintLayer
    {
        public uint VisualId { get; } = visualId;

        public bool IsRetainedUnchanged => true;

        public ILibreDrawingCommandSink? CommandSink => null;

        public Graphics? Graphics => null;

        public void Dispose()
        {
        }
    }

    private sealed unsafe class FerroVectorDrawSink(
        FerroSceneWriter writer,
        FerroRenderer renderer,
        FerroRetainedSceneTree tree,
        List<IDisposable> activeResources) : ILibreVectorDrawSink
    {
        private readonly bool _supportsInlinePath = FerroHostLibraryLoader.HasSlot(renderer.Api, 75);

        public void DrawRect(
            float x,
            float y,
            float width,
            float height,
            float rx,
            float ry,
            uint fillRgba8,
            uint strokeRgba8,
            float strokeWidth)
            => writer.DrawRect(x, y, width, height, rx, ry, fillRgba8, strokeRgba8, strokeWidth);

        public void DrawLinearGradientRect(
            float x,
            float y,
            float width,
            float height,
            float rx,
            float ry,
            float x0,
            float y0,
            float x1,
            float y1,
            ReadOnlySpan<LibreVectorGradientStop> stops)
        {
            if (stops.IsEmpty)
            {
                return;
            }

            if (Unsafe.SizeOf<LibreVectorGradientStop>() == Unsafe.SizeOf<FerroHostGradientStop>())
            {
                writer.DrawLinearGradientRect(
                    x, y, width, height, rx, ry, x0, y0, x1, y1,
                    MemoryMarshal.Cast<LibreVectorGradientStop, FerroHostGradientStop>(stops));
                return;
            }

            FerroHostGradientStop[]? rented = null;
            Span<FerroHostGradientStop> buf = stops.Length <= 16
                ? stackalloc FerroHostGradientStop[stops.Length]
                : (rented = ArrayPool<FerroHostGradientStop>.Shared.Rent(stops.Length)).AsSpan(0, stops.Length);
            try
            {
                for (int i = 0; i < stops.Length; i++)
                {
                    buf[i] = new FerroHostGradientStop(stops[i].Offset, stops[i].Rgba8);
                }

                writer.DrawLinearGradientRect(x, y, width, height, rx, ry, x0, y0, x1, y1, buf);
            }
            finally
            {
                if (rented is not null)
                {
                    ArrayPool<FerroHostGradientStop>.Shared.Return(rented);
                }
            }
        }

        public void DrawRadialGradientRect(
            float x,
            float y,
            float width,
            float height,
            float rx,
            float ry,
            float centerX,
            float centerY,
            float originX,
            float originY,
            float radiusX,
            float radiusY,
            ReadOnlySpan<LibreVectorGradientStop> stops,
            LibreVectorGradientSpread spread)
        {
            if (stops.IsEmpty)
            {
                return;
            }

            if (Unsafe.SizeOf<LibreVectorGradientStop>() == Unsafe.SizeOf<FerroHostGradientStop>())
            {
                writer.DrawRadialGradientRect(
                    x, y, width, height, rx, ry, centerX, centerY, originX, originY, radiusX, radiusY,
                    MemoryMarshal.Cast<LibreVectorGradientStop, FerroHostGradientStop>(stops),
                    (FerroHostGradientSpread)(uint)spread);
                return;
            }

            FerroHostGradientStop[]? rented = null;
            Span<FerroHostGradientStop> buf = stops.Length <= 16
                ? stackalloc FerroHostGradientStop[stops.Length]
                : (rented = ArrayPool<FerroHostGradientStop>.Shared.Rent(stops.Length)).AsSpan(0, stops.Length);
            try
            {
                for (int i = 0; i < stops.Length; i++)
                {
                    buf[i] = new FerroHostGradientStop(stops[i].Offset, stops[i].Rgba8);
                }

                writer.DrawRadialGradientRect(
                    x,
                    y,
                    width,
                    height,
                    rx,
                    ry,
                    centerX,
                    centerY,
                    originX,
                    originY,
                    radiusX,
                    radiusY,
                    buf,
                    (FerroHostGradientSpread)(uint)spread);
            }
            finally
            {
                if (rented is not null)
                {
                    ArrayPool<FerroHostGradientStop>.Shared.Return(rented);
                }
            }
        }

        public void DrawEllipse(
            float centerX,
            float centerY,
            float radiusX,
            float radiusY,
            uint fillRgba8,
            uint strokeRgba8,
            float strokeWidth)
            => writer.DrawEllipse(centerX, centerY, radiusX, radiusY, fillRgba8, strokeRgba8, strokeWidth);

        public void DrawLine(
            float x1,
            float y1,
            float x2,
            float y2,
            uint strokeRgba8,
            float strokeWidth,
            LibreVectorLineCap cap)
            => writer.DrawLine(x1, y1, x2, y2, strokeRgba8, strokeWidth, (FerroHostLineCap)(uint)cap);

        public unsafe void DrawPolyline(
            ReadOnlySpan<float> pointsXy,
            uint strokeRgba8,
            float strokeWidth,
            LibreVectorLineCap cap,
            LibreVectorLineJoin join,
            bool closed)
        {
            if (pointsXy.Length < 4 || strokeRgba8 == 0u || strokeWidth <= 0f)
            {
                return;
            }

            if (FerroHostLibraryLoader.HasSlot(renderer.Api, 62))
            {
                writer.DrawPolyline(
                    pointsXy,
                    strokeRgba8,
                    strokeWidth,
                    (FerroHostLineCap)(uint)cap,
                    (FerroHostLineJoin)(uint)join,
                    closed);
                return;
            }

            int pointCount = pointsXy.Length / 2;
            int verbCount = pointCount + (closed ? 1 : 0);
            Span<LibreVectorPathVerb> verbs = verbCount <= 64
                ? stackalloc LibreVectorPathVerb[verbCount]
                : new LibreVectorPathVerb[verbCount];
            verbs[0] = LibreVectorPathVerb.MoveTo;
            for (int i = 1; i < pointCount; i++)
            {
                verbs[i] = LibreVectorPathVerb.LineTo;
            }

            if (closed)
            {
                verbs[pointCount] = LibreVectorPathVerb.Close;
            }

            DrawPath(verbs, pointsXy[..(pointCount * 2)], LibreVectorFillRule.NonZero, 0u, strokeRgba8, strokeWidth, cap, join, 10f, 0f, []);
        }

        public void DrawPath(
            ReadOnlySpan<LibreVectorPathVerb> verbs,
            ReadOnlySpan<float> coords,
            LibreVectorFillRule fillRule,
            uint fillRgba8,
            uint strokeRgba8,
            float strokeWidth,
            LibreVectorLineCap cap,
            LibreVectorLineJoin join,
            float miterLimit,
            float dashOffset,
            ReadOnlySpan<float> dashes)
        {
            if (verbs.IsEmpty)
            {
                return;
            }

            ReadOnlySpan<FerroHostPathVerb> hostVerbs = MemoryMarshal.Cast<LibreVectorPathVerb, FerroHostPathVerb>(verbs);
            if (_supportsInlinePath && dashes.IsEmpty && verbs.Length <= 4096)
            {
                writer.DrawPathInline(
                    hostVerbs,
                    coords,
                    fillRgba8,
                    strokeRgba8,
                    strokeWidth,
                    (FerroHostFillRule)(uint)fillRule,
                    (FerroHostLineCap)(uint)cap,
                    (FerroHostLineJoin)(uint)join,
                    miterLimit);
                return;
            }

            FerroGeometry geom = renderer.CreatePathGeometry(hostVerbs, coords, (FerroHostFillRule)(uint)fillRule);
            activeResources.Add(geom);

            bool hasExtendedStroke = strokeRgba8 != 0u
                && strokeWidth > 0f
                && (!dashes.IsEmpty || cap != LibreVectorLineCap.Flat || join != LibreVectorLineJoin.Miter);
            if (hasExtendedStroke)
            {
                if (fillRgba8 != 0u)
                {
                    writer.DrawGeometry(geom.Handle, fillRgba8, 0u, 0f);
                }

                writer.DrawStrokeGeometryExt(
                    geom.Handle,
                    strokeRgba8,
                    strokeWidth,
                    (FerroHostLineCap)(uint)cap,
                    (FerroHostLineJoin)(uint)join,
                    miterLimit,
                    dashOffset,
                    dashes);
            }
            else
            {
                writer.DrawGeometry(geom.Handle, fillRgba8, strokeRgba8, strokeWidth);
            }
        }

        public void DrawLinearGradientPath(
            ReadOnlySpan<LibreVectorPathVerb> verbs,
            ReadOnlySpan<float> coords,
            LibreVectorFillRule fillRule,
            float x0,
            float y0,
            float x1,
            float y1,
            ReadOnlySpan<LibreVectorGradientStop> stops,
            LibreVectorGradientSpread spread)
        {
            if (verbs.IsEmpty || stops.IsEmpty)
            {
                return;
            }

            ReadOnlySpan<FerroHostPathVerb> hostVerbs = MemoryMarshal.Cast<LibreVectorPathVerb, FerroHostPathVerb>(verbs);
            FerroGeometry geom = renderer.CreatePathGeometry(hostVerbs, coords, (FerroHostFillRule)(uint)fillRule);
            activeResources.Add(geom);

            FerroHostGradientStop[]? rented = null;
            Span<FerroHostGradientStop> buf = stops.Length <= 16
                ? stackalloc FerroHostGradientStop[stops.Length]
                : (rented = ArrayPool<FerroHostGradientStop>.Shared.Rent(stops.Length)).AsSpan(0, stops.Length);
            try
            {
                for (int i = 0; i < stops.Length; i++)
                {
                    buf[i] = new FerroHostGradientStop(stops[i].Offset, stops[i].Rgba8);
                }

                writer.DrawLinearGradientGeometry(
                    geom.Handle,
                    x0,
                    y0,
                    x1,
                    y1,
                    buf,
                    (FerroHostGradientSpread)(uint)spread);
            }
            finally
            {
                if (rented is not null)
                {
                    ArrayPool<FerroHostGradientStop>.Shared.Return(rented);
                }
            }
        }

        public void DrawRadialGradientPath(
            ReadOnlySpan<LibreVectorPathVerb> verbs,
            ReadOnlySpan<float> coords,
            LibreVectorFillRule fillRule,
            float centerX,
            float centerY,
            float originX,
            float originY,
            float radiusX,
            float radiusY,
            ReadOnlySpan<LibreVectorGradientStop> stops,
            LibreVectorGradientSpread spread)
        {
            if (verbs.IsEmpty || stops.IsEmpty)
            {
                return;
            }

            ReadOnlySpan<FerroHostPathVerb> hostVerbs = MemoryMarshal.Cast<LibreVectorPathVerb, FerroHostPathVerb>(verbs);
            FerroGeometry geom = renderer.CreatePathGeometry(hostVerbs, coords, (FerroHostFillRule)(uint)fillRule);
            activeResources.Add(geom);

            FerroHostGradientStop[]? rented = null;
            Span<FerroHostGradientStop> buf = stops.Length <= 16
                ? stackalloc FerroHostGradientStop[stops.Length]
                : (rented = ArrayPool<FerroHostGradientStop>.Shared.Rent(stops.Length)).AsSpan(0, stops.Length);
            try
            {
                for (int i = 0; i < stops.Length; i++)
                {
                    buf[i] = new FerroHostGradientStop(stops[i].Offset, stops[i].Rgba8);
                }

                writer.DrawRadialGradientGeometry(
                    geom.Handle,
                    centerX,
                    centerY,
                    originX,
                    originY,
                    radiusX,
                    radiusY,
                    buf,
                    (FerroHostGradientSpread)(uint)spread);
            }
            finally
            {
                if (rented is not null)
                {
                    ArrayPool<FerroHostGradientStop>.Shared.Return(rented);
                }
            }
        }

        public void DrawText(
            float x,
            float baselineY,
            ReadOnlySpan<char> text,
            float fontSize,
            uint rgba8,
            float maxWidth,
            ReadOnlySpan<char> family,
            uint weight,
            uint slant)
            => writer.DrawText(x, baselineY, text, fontSize, rgba8, maxWidth, family, weight, slant);

        public unsafe void DrawPositionedGlyphRun(
            object fontCacheKey,
            ReadOnlySpan<byte> fontBytes,
            uint faceIndex,
            float fontSize,
            ReadOnlySpan<ushort> glyphIds,
            ReadOnlySpan<float> advances,
            ReadOnlySpan<float> offsetsXy,
            float baselineX,
            float baselineY,
            uint rgba8)
        {
            if (glyphIds.IsEmpty || fontBytes.IsEmpty)
            {
                return;
            }

            FerroFont font = tree.GetOrLoadFont(renderer, fontCacheKey, fontBytes, faceIndex);
            if (FerroHostLibraryLoader.HasSlot(renderer.Api, 62))
            {
                writer.DrawPositionedGlyphs(
                    font.Handle,
                    fontSize,
                    baselineX,
                    baselineY,
                    rgba8,
                    glyphIds,
                    advances,
                    offsetsXy);
                return;
            }

            FerroGlyphRun run = renderer.CreatePositionedGlyphRun(
                font,
                fontSize,
                glyphIds,
                advances,
                offsetsXy,
                baselineX,
                baselineY);
            activeResources.Add(run);
            writer.DrawGlyphRun(run.Handle, 0f, 0f, rgba8);
        }

        public void DrawTexture(
            object textureCacheKey,
            uint textureGeneration,
            int width,
            int height,
            Func<byte[]> readRgbaPixels,
            float srcX,
            float srcY,
            float srcWidth,
            float srcHeight,
            float dstX,
            float dstY,
            float dstWidth,
            float dstHeight,
            float opacity)
        {
            FerroBitmap bmp = tree.GetOrUploadTexture(
                renderer,
                textureCacheKey,
                textureGeneration,
                width,
                height,
                readRgbaPixels);
            writer.DrawBitmap(bmp.Handle, srcX, srcY, srcWidth, srcHeight, dstX, dstY, dstWidth, dstHeight, opacity);
        }

        public void PushClipRect(float x, float y, float width, float height, float rx = 0f, float ry = 0f)
            => writer.PushClipRect(x, y, width, height, rx, ry);

        public void PushClipPath(ReadOnlySpan<LibreVectorPathVerb> verbs, ReadOnlySpan<float> coords, LibreVectorFillRule fillRule)
        {
            if (verbs.IsEmpty)
            {
                return;
            }

            ReadOnlySpan<FerroHostPathVerb> hostVerbs = MemoryMarshal.Cast<LibreVectorPathVerb, FerroHostPathVerb>(verbs);
            if (_supportsInlinePath && verbs.Length <= 4096)
            {
                writer.PushClipPathInline(hostVerbs, coords, (FerroHostFillRule)(uint)fillRule);
                return;
            }

            FerroGeometry geom = renderer.CreatePathGeometry(hostVerbs, coords, (FerroHostFillRule)(uint)fillRule);
            activeResources.Add(geom);
            writer.PushClipGeometry(geom.Handle);
        }

        public void PushTransform(float m11, float m12, float m21, float m22, float m31, float m32)
            => writer.PushTransform(m11, m12, m21, m22, m31, m32);

        public void PushOpacity(float opacity)
            => writer.PushOpacity(opacity);

        public void PushBlendMode(uint blendMode)
            => writer.PushBlendMode((FerroHostBlendMode)blendMode);

        public void Pop(uint count = 1u)
            => writer.Pop(count);
    }
}

/// <summary>
/// Bitmap-backed <see cref="System.Drawing.Graphics"/> surface that bridges canonical GDI+ drawing calls
/// into FerroUI's RGBA8 native bitmap upload path.
/// </summary>
public sealed class FerroGraphicsSurface : IDisposable
{
    private readonly Bitmap _bitmap;
    private readonly Graphics _graphics;
    private readonly Action<FerroGraphicsSurface>? _onDispose;
    private readonly double _scale;
    private byte[]? _rgbaBuffer;
    private GCHandle _rgbaHandle;
    private BitmapData? _fullLockData;
    private byte[]? _subRectScratch;
    private GCHandle _subRectHandle;
    private BitmapData? _subRectLockData;
    private bool _hasValidRgbaCache;
    private int _disposed;

    private FerroGraphicsSurface(Bitmap bitmap, Graphics graphics, double scale, Action<FerroGraphicsSurface>? onDispose)
    {
        _bitmap = bitmap;
        _graphics = graphics;
        _scale = scale;
        _onDispose = onDispose;
    }

    ~FerroGraphicsSurface()
    {
        ReleasePinnedBuffers();
    }

    public int Width => _bitmap.Width;

    public int Height => _bitmap.Height;

    public double Scale => _scale;

    public Graphics Graphics => _graphics;

    public bool MatchesSize(int logicalWidth, int logicalHeight, double scale)
    {
        double clamped = double.IsFinite(scale) && scale > 0d ? Math.Clamp(scale, 0.5d, 4d) : 1d;
        int targetW = Math.Max(1, (int)Math.Ceiling(Math.Max(1, logicalWidth) * clamped));
        int targetH = Math.Max(1, (int)Math.Ceiling(Math.Max(1, logicalHeight) * clamped));
        return _bitmap.Width == targetW
            && _bitmap.Height == targetH
            && Math.Abs(_scale - clamped) < 0.001d;
    }

    /// <summary>Resets clip, transform, and clears pixels to transparent for zero-allocation surface reuse.</summary>
    public void PrepareForReuse()
    {
        _graphics.ResetClip();
        _graphics.ResetTransform();
        _graphics.Clear(Color.Transparent);
        if (Math.Abs(_scale - 1d) > 0.001d)
        {
            _graphics.ScaleTransform((float)_scale, (float)_scale);
        }

        _hasValidRgbaCache = false;
    }

    /// <summary>
    /// Resets transform, sets clip to <paramref name="localDirtyClip"/>, and clears only that dirty
    /// sub-rectangle so unchanged pixels on large retained containers stay untouched.
    /// </summary>
    internal void PrepareForPartialReuse(RectangleF localDirtyClip)
    {
        _graphics.ResetClip();
        _graphics.ResetTransform();
        if (Math.Abs(_scale - 1d) > 0.001d)
        {
            _graphics.ScaleTransform((float)_scale, (float)_scale);
        }

        _graphics.SetClip(localDirtyClip);
        CompositingMode prevMode = _graphics.CompositingMode;
        _graphics.CompositingMode = CompositingMode.SourceCopy;
        try
        {
            using SolidBrush clearBrush = new(Color.Transparent);
            _graphics.FillRectangle(clearBrush, localDirtyClip);
        }
        finally
        {
            _graphics.CompositingMode = prevMode;
        }
    }

    public static FerroGraphicsSurface CreateBitmapBacked(
        int width,
        int height,
        Action<FerroGraphicsSurface>? onDispose = null,
        double scale = 1d)
    {
        double clamped = double.IsFinite(scale) && scale > 0d ? Math.Clamp(scale, 0.5d, 4d) : 1d;
        int safeWidth = Math.Max(1, (int)Math.Ceiling(Math.Max(1, width) * clamped));
        int safeHeight = Math.Max(1, (int)Math.Ceiling(Math.Max(1, height) * clamped));
        Bitmap bitmap = new(safeWidth, safeHeight, PixelFormat.Format32bppArgb);
        try
        {
            if (Math.Abs(clamped - 1d) > 0.001d)
            {
                float dpi = (float)(96d * clamped);
                bitmap.SetResolution(dpi, dpi);
            }

            Graphics graphics = Graphics.FromImage(bitmap);
            if (Math.Abs(clamped - 1d) > 0.001d)
            {
                graphics.ScaleTransform((float)clamped, (float)clamped);
            }

            return new FerroGraphicsSurface(bitmap, graphics, clamped, onDispose);
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Fast-path layer emission into the <c>'FHS1'</c> scene writer:
    /// uses caller-owned pinned <c>UserInputBuffer</c> <c>LockBits</c> (zero LOH allocation),
    /// dirty-subrect locking on reused layers, and SIMD uniform-solid-color detection so solid
    /// container controls emit a 32-byte <c>DrawRect</c> with zero GPU texture uploads.
    /// </summary>
    internal unsafe void EmitLayerToSceneWriter(
        FerroSceneWriter writer,
        FerroRenderer renderer,
        FerroRetainedSceneTree.RetainedLayerState state,
        LibreRectangle logicalBounds,
        LibreRectangle? partialLocalDirtyRect)
    {
        int width = _bitmap.Width;
        int height = _bitmap.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        _graphics.Flush();

        Rectangle? dirtyPx = partialLocalDirtyRect is { } dirtyLogical
            ? ToClampedPixelRect(dirtyLogical, width, height, _scale)
            : null;

        // Ultra-fast path: container was previously a uniform solid color and only a sub-rect was touched.
        // Lock ONLY the tiny dirty sub-rect (e.g. 44x32 = 5 KB instead of 36 MB!) and check if still uniform.
        if (dirtyPx is { } subRect && state.UniformRgba8 is { } prevUniform)
        {
            int subStride = checked(subRect.Width * 4);
            int subBytes = checked(subStride * subRect.Height);
            byte[] scratch = EnsureSubRectScratch(subBytes, subStride);
            LockBitsZeroAlloc(subRect, _subRectLockData!);
            fixed (byte* p = scratch)
            {
                SwizzleBgraToRgbaRow(p, p, subBytes);
                if (IsUniformRgba32(p, subBytes / 4, out uint subUniform) && subUniform == prevUniform)
                {
                    if ((prevUniform & 0xFFu) != 0u)
                    {
                        writer.DrawRect(0f, 0f, logicalBounds.Width, logicalBounds.Height, 0f, 0f, prevUniform, 0u, 0f);
                    }

                    return;
                }
            }

            // Container stopped being uniform; fall through to full capture.
            state.UniformRgba8 = null;
            _hasValidRgbaCache = false;
            dirtyPx = null;
        }

        int fullStride = checked(width * 4);
        int totalBytes = checked(fullStride * height);
        byte[] rgba = EnsureFullRgbaBuffer(totalBytes, fullStride);

        if (dirtyPx is { } patchRect && _hasValidRgbaCache)
        {
            // Partial sub-rect lock & SIMD swizzle directly into the cached full RGBA buffer!
            int patchStride = checked(patchRect.Width * 4);
            int patchBytes = checked(patchStride * patchRect.Height);
            byte[] scratch = EnsureSubRectScratch(patchBytes, patchStride);
            LockBitsZeroAlloc(patchRect, _subRectLockData!);
            fixed (byte* srcBase = scratch)
            fixed (byte* dstBase = rgba)
            {
                int dstXBytes = patchRect.X * 4;
                for (int y = 0; y < patchRect.Height; y++)
                {
                    byte* srcRow = srcBase + ((nint)y * patchStride);
                    byte* dstRow = dstBase + ((nint)(patchRect.Y + y) * fullStride) + dstXBytes;
                    SwizzleBgraToRgbaRow(srcRow, dstRow, patchStride);
                }
            }
        }
        else
        {
            LockBitsZeroAlloc(new Rectangle(0, 0, width, height), _fullLockData!);
            fixed (byte* p = rgba)
            {
                SwizzleBgraToRgbaRow(p, p, totalBytes);
                if (IsUniformRgba32(p, totalBytes / 4, out uint uniformRgba))
                {
                    state.UniformRgba8 = uniformRgba;
                    state.ReplaceOwnedBitmap(null);
                    _hasValidRgbaCache = true;
                    if ((uniformRgba & 0xFFu) != 0u)
                    {
                        writer.DrawRect(0f, 0f, logicalBounds.Width, logicalBounds.Height, 0f, 0f, uniformRgba, 0u, 0f);
                    }

                    return;
                }
            }

            state.UniformRgba8 = null;
            _hasValidRgbaCache = true;
        }

        FerroBitmap uploaded;
        if (state.OwnedBitmap is { IsDisposed: false } existingBmp
            && state.OwnedBitmapWidth == width
            && state.OwnedBitmapHeight == height
            && renderer.SupportsBitmapUpdate)
        {
            bool updated;
            if (dirtyPx is { } sub && _hasValidRgbaCache)
            {
                int subStride = checked(sub.Width * 4);
                int subBytes = checked(subStride * sub.Height);
                byte[] scratch = EnsureSubRectScratch(subBytes, subStride);
                // Re-use already-swizzled sub-rect from rgba into scratch or copy contiguous rows.
                fixed (byte* srcFull = rgba)
                fixed (byte* dstSub = scratch)
                {
                    int srcXBytes = sub.X * 4;
                    for (int y = 0; y < sub.Height; y++)
                    {
                        Buffer.MemoryCopy(
                            srcFull + ((nint)(sub.Y + y) * fullStride) + srcXBytes,
                            dstSub + ((nint)y * subStride),
                            subStride,
                            subStride);
                    }
                }

                updated = renderer.TryUpdateBitmapRgba(
                    existingBmp,
                    (uint)sub.X,
                    (uint)sub.Y,
                    (uint)sub.Width,
                    (uint)sub.Height,
                    (uint)subStride,
                    scratch.AsSpan(0, subBytes));
            }
            else
            {
                updated = renderer.TryUpdateBitmapRgba(
                    existingBmp,
                    0u,
                    0u,
                    (uint)width,
                    (uint)height,
                    (uint)fullStride,
                    rgba.AsSpan(0, totalBytes));
            }

            if (updated)
            {
                uploaded = existingBmp;
            }
            else
            {
                uploaded = renderer.CreateBitmapRgba((uint)width, (uint)height, (uint)fullStride, rgba.AsSpan(0, totalBytes));
                state.ReplaceOwnedBitmap(uploaded, width, height);
            }
        }
        else
        {
            uploaded = renderer.CreateBitmapRgba((uint)width, (uint)height, (uint)fullStride, rgba.AsSpan(0, totalBytes));
            state.ReplaceOwnedBitmap(uploaded, width, height);
        }

        writer.DrawBitmap(
            uploaded,
            0f,
            0f,
            width,
            height,
            0f,
            0f,
            logicalBounds.Width,
            logicalBounds.Height);
    }

    /// <summary>
    /// Converts the bitmap's 32bpp BGRA pixels into tightly packed RGBA8 using caller-owned pinned
    /// <c>UserInputBuffer</c> <c>LockBits</c> and in-place SIMD shuffles (zero LOH allocation) and
    /// uploads into a native <see cref="FerroBitmap"/>.
    /// </summary>
    public unsafe FerroBitmap? UploadToFerroBitmap(FerroRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        int width = _bitmap.Width;
        int height = _bitmap.Height;
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        _graphics.Flush();
        int dstStride = checked(width * 4);
        int totalBytes = checked(dstStride * height);
        byte[] rgba = EnsureFullRgbaBuffer(totalBytes, dstStride);
        LockBitsZeroAlloc(new Rectangle(0, 0, width, height), _fullLockData!);
        fixed (byte* p = rgba)
        {
            SwizzleBgraToRgbaRow(p, p, totalBytes);
        }

        _hasValidRgbaCache = true;
        return renderer.CreateBitmapRgba((uint)width, (uint)height, (uint)dstStride, rgba.AsSpan(0, totalBytes));
    }

    private byte[] EnsureFullRgbaBuffer(int totalBytes, int stride)
    {
        if (_rgbaBuffer is null || _rgbaBuffer.Length < totalBytes)
        {
            if (_rgbaHandle.IsAllocated)
            {
                _rgbaHandle.Free();
            }

            _rgbaBuffer = new byte[totalBytes];
            _rgbaHandle = GCHandle.Alloc(_rgbaBuffer, GCHandleType.Pinned);
            _fullLockData = new BitmapData
            {
                Scan0 = _rgbaHandle.AddrOfPinnedObject(),
                Stride = stride,
            };
            _hasValidRgbaCache = false;
        }
        else
        {
            _fullLockData!.Stride = stride;
        }

        return _rgbaBuffer;
    }

    private byte[] EnsureSubRectScratch(int requiredBytes, int stride)
    {
        if (_subRectScratch is null || _subRectScratch.Length < requiredBytes)
        {
            if (_subRectHandle.IsAllocated)
            {
                _subRectHandle.Free();
            }

            int allocBytes = Math.Max(requiredBytes, 64 * 1024);
            _subRectScratch = new byte[allocBytes];
            _subRectHandle = GCHandle.Alloc(_subRectScratch, GCHandleType.Pinned);
            _subRectLockData = new BitmapData
            {
                Scan0 = _subRectHandle.AddrOfPinnedObject(),
                Stride = stride,
            };
        }
        else
        {
            _subRectLockData!.Stride = stride;
        }

        return _subRectScratch;
    }

    private void LockBitsZeroAlloc(Rectangle rect, BitmapData userData)
    {
        BitmapData locked = _bitmap.LockBits(
            rect,
            ImageLockMode.ReadOnly | ImageLockMode.UserInputBuffer,
            PixelFormat.Format32bppArgb,
            userData);
        _bitmap.UnlockBits(locked);
    }

    private static Rectangle? ToClampedPixelRect(LibreRectangle logical, int pixelWidth, int pixelHeight, double scale)
    {
        int x1 = Math.Max(0, (int)Math.Floor(logical.X * scale) - 1);
        int y1 = Math.Max(0, (int)Math.Floor(logical.Y * scale) - 1);
        int x2 = Math.Min(pixelWidth, (int)Math.Ceiling(logical.Right * scale) + 1);
        int y2 = Math.Min(pixelHeight, (int)Math.Ceiling(logical.Bottom * scale) + 1);
        if (x2 <= x1 || y2 <= y1)
        {
            return null;
        }

        if (x1 == 0 && y1 == 0 && x2 == pixelWidth && y2 == pixelHeight)
        {
            return null;
        }

        return new Rectangle(x1, y1, x2 - x1, y2 - y1);
    }

    /// <summary>
    /// Checks whether all RGBA8 pixels equal the first pixel; returns packed <c>0xRRGGBBAA</c>
    /// matching <see cref="FerroSceneWriter.DrawRect"/> color encoding.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static unsafe bool IsUniformRgba32(byte* rgbaBytes, int pixelCount, out uint packedRgba8)
    {
        if (pixelCount <= 0)
        {
            packedRgba8 = 0u;
            return true;
        }

        uint* pixels = (uint*)rgbaBytes;
        uint first = pixels[0];
        int i = 1;

        if (Avx2.IsSupported && pixelCount >= 8)
        {
            Vector256<uint> expected = Vector256.Create(first);
            int limit = pixelCount - 8;
            for (; i <= limit; i += 8)
            {
                Vector256<uint> v = Avx.LoadVector256(pixels + i);
                if (!Avx2.CompareEqual(v, expected).Equals(Vector256<uint>.AllBitsSet))
                {
                    packedRgba8 = 0u;
                    return false;
                }
            }
        }
        else if (AdvSimd.Arm64.IsSupported && pixelCount >= 4)
        {
            Vector128<uint> expected = Vector128.Create(first);
            int limit = pixelCount - 4;
            for (; i <= limit; i += 4)
            {
                Vector128<uint> v = AdvSimd.LoadVector128(pixels + i);
                Vector128<uint> eq = AdvSimd.CompareEqual(v, expected);
                if (AdvSimd.Arm64.MinAcross(eq).ToScalar() == 0u)
                {
                    packedRgba8 = 0u;
                    return false;
                }
            }
        }

        for (; i < pixelCount; i++)
        {
            if (pixels[i] != first)
            {
                packedRgba8 = 0u;
                return false;
            }
        }

        // Convert little-endian RGBA byte order [R, G, B, A] -> packed 0xRRGGBBAA
        packedRgba8 = ((uint)rgbaBytes[0] << 24)
            | ((uint)rgbaBytes[1] << 16)
            | ((uint)rgbaBytes[2] << 8)
            | rgbaBytes[3];
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static unsafe void SwizzleBgraToRgbaRow(byte* src, byte* dst, int byteCount)
    {
        int x = 0;
        if (Avx2.IsSupported && byteCount >= 32)
        {
            Vector256<byte> mask256 = Vector256.Create(
                (byte)2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15,
                2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15);
            int limit = byteCount - 32;
            for (; x <= limit; x += 32)
            {
                Vector256<byte> v = Avx.LoadVector256(src + x);
                Avx.Store(dst + x, Avx2.Shuffle(v, mask256));
            }
        }

        if (byteCount - x >= 16)
        {
            if (AdvSimd.Arm64.IsSupported)
            {
                Vector128<byte> mask128 = Vector128.Create(
                    (byte)2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15);
                int limit = byteCount - 16;
                for (; x <= limit; x += 16)
                {
                    Vector128<byte> v = AdvSimd.LoadVector128(src + x);
                    AdvSimd.Store(dst + x, AdvSimd.Arm64.VectorTableLookup(v, mask128));
                }
            }
            else if (Ssse3.IsSupported)
            {
                Vector128<byte> mask128 = Vector128.Create(
                    (byte)2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15);
                int limit = byteCount - 16;
                for (; x <= limit; x += 16)
                {
                    Vector128<byte> v = Sse2.LoadVector128(src + x);
                    Sse2.Store(dst + x, Ssse3.Shuffle(v, mask128));
                }
            }
        }

        for (; x < byteCount; x += 4)
        {
            byte b = src[x + 0];
            byte g = src[x + 1];
            byte r = src[x + 2];
            byte a = src[x + 3];
            dst[x + 0] = r;
            dst[x + 1] = g;
            dst[x + 2] = b;
            dst[x + 3] = a;
        }
    }

    private void ReleasePinnedBuffers()
    {
        if (_rgbaHandle.IsAllocated)
        {
            _rgbaHandle.Free();
        }

        if (_subRectHandle.IsAllocated)
        {
            _subRectHandle.Free();
        }

        _rgbaBuffer = null;
        _subRectScratch = null;
        _fullLockData = null;
        _subRectLockData = null;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _onDispose?.Invoke(this);
        }
        finally
        {
            ReleasePinnedBuffers();
            _graphics.Dispose();
            _bitmap.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
