// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Numerics;
using LibreWinForms.Platform;
using ProGPU.Scene;

namespace LibreWinForms.ProGPU;

internal sealed class ProGpuRetainedPaintLayerVisual : ContainerVisual,
    IOwnedRenderCommandCache,
    IIncrementalRenderCommandCache
{
    public DrawingContext Context { get; } = new();

    public bool HasRenderCommands => Context.Commands.Count != 0;

    public bool CanCacheIncrementalPage => Context.Commands.Count >= 8;

    public DrawingContext GetOrUpdateRenderCommandCache() => Context;

    public int RenderCommandCount => Context.Commands.Count;

    public RenderCommand GetRenderCommand(int index) => Context.Commands[index];

    public override Rect? LocalRenderBounds =>
        Size.X > 0f && Size.Y > 0f
            ? new Rect(Vector2.Zero, Size)
            : null;

    public override void OnRender(DrawingContext context)
    {
        context.Append(Context);
    }
}

internal sealed class ProGpuRetainedPaintFrame : ILibreRetainedPaintFrame
{
    private readonly ContainerVisual _root;
    private readonly Visual _fallbackVisual;
    private readonly DrawingContext _fallbackContext;
    private readonly Visual _transientVisual;
    private readonly ContainerVisual _adornerRoot;
    private readonly Visual _reversibleVisual;
    private readonly Dictionary<LibreHandle, DrawingVisual>? _legacyLayers;
    private readonly Dictionary<LibreHandle, ProGpuRetainedPaintLayerVisual>? _retainedLayers;
    private readonly List<Visual> _orderedLayers;
    private readonly HashSet<LibreHandle> _visited;
    private readonly List<LibreHandle> _staleTargets;
    private readonly List<LibreRectangle>? _dirtyRectangles;
    private bool _completed;
    private readonly float _targetDpi;
    private readonly float? _glyphRasterDpiScale;
    private readonly bool _hadFallbackCommandsBeforeFrame;

    internal ProGpuRetainedPaintFrame(
        ContainerVisual root,
        DrawingVisual fallbackVisual,
        DrawingVisual transientVisual,
        ContainerVisual adornerRoot,
        DrawingVisual reversibleVisual,
        Dictionary<LibreHandle, DrawingVisual> layers,
        LibreRectangle surfaceBounds,
        LibreRectangle dirtyRectangle,
        float targetDpi = 96f,
        float? glyphRasterDpiScale = null)
    {
        _root = root;
        _fallbackVisual = fallbackVisual;
        _fallbackContext = fallbackVisual.Context;
        _transientVisual = transientVisual;
        _adornerRoot = adornerRoot;
        _reversibleVisual = reversibleVisual;
        _legacyLayers = layers;
        _retainedLayers = null;
        _orderedLayers = [];
        _visited = [];
        _staleTargets = [];
        SurfaceBounds = surfaceBounds;
        DirtyRectangle = dirtyRectangle;
        _targetDpi = targetDpi;
        _glyphRasterDpiScale = glyphRasterDpiScale;
        _hadFallbackCommandsBeforeFrame = _fallbackContext.Commands.Count != 0;

        Graphics = CreateGraphics(
            _fallbackContext,
            new RectangleF(0f, 0f, surfaceBounds.Width, surfaceBounds.Height));
        _fallbackContext.Clear();
    }

    internal ProGpuRetainedPaintFrame(
        ContainerVisual root,
        ProGpuRetainedPaintLayerVisual fallbackVisual,
        ProGpuRetainedPaintLayerVisual transientVisual,
        ContainerVisual adornerRoot,
        ProGpuRetainedPaintLayerVisual reversibleVisual,
        Dictionary<LibreHandle, ProGpuRetainedPaintLayerVisual> layers,
        List<Visual> orderedLayersScratch,
        HashSet<LibreHandle> visitedScratch,
        List<LibreHandle> staleTargetsScratch,
        LibreRectangle surfaceBounds,
        LibreRectangle dirtyRectangle,
        List<LibreRectangle>? dirtyRectangles = null,
        float targetDpi = 96f,
        float? glyphRasterDpiScale = null)
    {
        _root = root;
        _fallbackVisual = fallbackVisual;
        _fallbackContext = fallbackVisual.Context;
        _transientVisual = transientVisual;
        _adornerRoot = adornerRoot;
        _reversibleVisual = reversibleVisual;
        _legacyLayers = null;
        _retainedLayers = layers;
        _orderedLayers = orderedLayersScratch;
        _visited = visitedScratch;
        _staleTargets = staleTargetsScratch;
        _dirtyRectangles = dirtyRectangles;
        _orderedLayers.Clear();
        _visited.Clear();
        _staleTargets.Clear();
        SurfaceBounds = surfaceBounds;
        DirtyRectangle = dirtyRectangle;
        _targetDpi = targetDpi;
        _glyphRasterDpiScale = glyphRasterDpiScale;
        _hadFallbackCommandsBeforeFrame = _fallbackContext.Commands.Count != 0;

        Graphics = CreateGraphics(
            _fallbackContext,
            new RectangleF(0f, 0f, surfaceBounds.Width, surfaceBounds.Height));
        _fallbackContext.Clear();
    }

    public Graphics Graphics { get; }

    public LibreRectangle SurfaceBounds { get; }

    public LibreRectangle DirtyRectangle { get; }

    internal bool RequiresFullRedraw { get; private set; }

    public ILibrePaintLayer OpenLayer(
        LibreHandle target,
        LibreRectangle bounds,
        LibreRectangle clipRectangle)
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

        Visual visual;
        DrawingContext visualContext;
        bool isNew;
        if (_retainedLayers is not null)
        {
            isNew = !_retainedLayers.TryGetValue(target, out ProGpuRetainedPaintLayerVisual? retainedVisual);
            if (isNew)
            {
                retainedVisual = new ProGpuRetainedPaintLayerVisual();
                _retainedLayers.Add(target, retainedVisual);
                RequiresFullRedraw = true;
            }

            visual = retainedVisual!;
            visualContext = retainedVisual!.Context;
        }
        else
        {
            isNew = !_legacyLayers!.TryGetValue(target, out DrawingVisual? legacyVisual);
            if (isNew)
            {
                legacyVisual = new DrawingVisual();
                _legacyLayers.Add(target, legacyVisual);
                RequiresFullRedraw = true;
            }

            visual = legacyVisual!;
            visualContext = legacyVisual!.Context;
        }

        _orderedLayers.Add(visual);
        Vector2 newOffset = new(bounds.X, bounds.Y);
        Vector2 newSize = new(bounds.Width, bounds.Height);
        Rect newClip = new(
            clipRectangle.X - bounds.X,
            clipRectangle.Y - bounds.Y,
            clipRectangle.Width,
            clipRectangle.Height);

        if (!isNew && (visual.Offset != newOffset || visual.Size != newSize || visual.ClipBounds != newClip))
        {
            RequiresFullRedraw = true;
        }

        visual.Offset = newOffset;
        visual.Size = newSize;
        visual.ClipBounds = newClip;

        if (!isNew && !IntersectsDirty(bounds))
        {
            return EmptyPaintLayer.Instance;
        }

        visualContext.Clear();
        Graphics graphics = CreateGraphics(
            visualContext,
            new RectangleF(0f, 0f, bounds.Width, bounds.Height));
        graphics.SetClip(new RectangleF(
            clipRectangle.X - bounds.X,
            clipRectangle.Y - bounds.Y,
            clipRectangle.Width,
            clipRectangle.Height));
        return new RecordingPaintLayer(graphics, visual);
    }

    private Graphics CreateGraphics(DrawingContext context, RectangleF bounds)
        => _glyphRasterDpiScale is { } scale
            ? Graphics.FromProGpuDrawingContext(context, bounds, Matrix4x4.Identity,
                _targetDpi, _targetDpi, scale)
            : Graphics.FromProGpuDrawingContext(context, bounds, Matrix4x4.Identity,
                _targetDpi, _targetDpi);

    internal void Complete()
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        Graphics.Dispose();

        bool hasFallbackCommandsNow = _fallbackContext.Commands.Count != 0;
        if (hasFallbackCommandsNow || _hadFallbackCommandsBeforeFrame)
        {
            _fallbackVisual.Invalidate();
            RequiresFullRedraw = true;
        }

        _staleTargets.Clear();
        if (_retainedLayers is not null)
        {
            foreach (LibreHandle target in _retainedLayers.Keys)
            {
                if (!_visited.Contains(target))
                {
                    _staleTargets.Add(target);
                }
            }

            for (int i = 0; i < _staleTargets.Count; i++)
            {
                LibreHandle target = _staleTargets[i];
                if (_retainedLayers.Remove(target, out ProGpuRetainedPaintLayerVisual? visual))
                {
                    visual.Context.Clear();
                    RequiresFullRedraw = true;
                }
            }
        }
        else if (_legacyLayers is not null)
        {
            foreach (LibreHandle target in _legacyLayers.Keys)
            {
                if (!_visited.Contains(target))
                {
                    _staleTargets.Add(target);
                }
            }

            for (int i = 0; i < _staleTargets.Count; i++)
            {
                LibreHandle target = _staleTargets[i];
                if (_legacyLayers.Remove(target, out DrawingVisual? visual))
                {
                    visual.Context.Clear();
                    RequiresFullRedraw = true;
                }
            }
        }

        if (!HasExpectedVisualOrder())
        {
            RequiresFullRedraw = true;
            _root.ClearChildren();
            _root.AddChild(_fallbackVisual);
            for (int i = 0; i < _orderedLayers.Count; i++)
            {
                _root.AddChild(_orderedLayers[i]);
            }

            _root.AddTopmostChild(_transientVisual);
            _root.AddTopmostChild(_adornerRoot);
            _root.AddTopmostChild(_reversibleVisual);
        }

        _orderedLayers.Clear();
        _visited.Clear();
        _staleTargets.Clear();
    }

    private bool HasExpectedVisualOrder()
    {
        IReadOnlyList<Visual> children = _root.Children;
        if (children.Count != _orderedLayers.Count + 4
            || !ReferenceEquals(children[0], _fallbackVisual)
            || !ReferenceEquals(children[^3], _transientVisual)
            || !ReferenceEquals(children[^2], _adornerRoot)
            || !ReferenceEquals(children[^1], _reversibleVisual))
        {
            return false;
        }

        for (int index = 0; index < _orderedLayers.Count; index++)
        {
            if (!ReferenceEquals(children[index + 1], _orderedLayers[index]))
            {
                return false;
            }
        }

        return true;
    }

    private bool IntersectsDirty(LibreRectangle bounds)
    {
        if (_dirtyRectangles is { Count: > 0 } rects)
        {
            for (int i = 0; i < rects.Count; i++)
            {
                if (Intersects(bounds, rects[i]))
                {
                    return true;
                }
            }

            return false;
        }

        return Intersects(bounds, DirtyRectangle);
    }

    private static bool Intersects(LibreRectangle left, LibreRectangle right)
        => left.Width > 0
            && left.Height > 0
            && right.Width > 0
            && right.Height > 0
            && left.X < right.Right
            && right.X < left.Right
            && left.Y < right.Bottom
            && right.Y < left.Bottom;

    private sealed class RecordingPaintLayer(Graphics graphics, Visual visual) : ILibrePaintLayer
    {
        private Graphics? _graphics = graphics;

        public Graphics? Graphics => _graphics;

        public void Dispose()
        {
            Graphics? recorder = Interlocked.Exchange(ref _graphics, null);
            if (recorder is null)
            {
                return;
            }

            recorder.Dispose();
            visual.Invalidate();
        }
    }

    private sealed class EmptyPaintLayer : ILibrePaintLayer
    {
        internal static EmptyPaintLayer Instance { get; } = new();

        public Graphics? Graphics => null;

        public void Dispose()
        {
        }
    }
}
