// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Numerics;
using LibreWinForms.Platform;
using ProGPU.Scene;
using Xunit;

namespace LibreWinForms.ProGPU.Tests;

public sealed class ProGpuRetainedPaintOptimizationTests
{
    [Fact]
    public void RetainedPaintLayerVisualImplementsOwnedIncrementalCacheAndBounds()
    {
        var visual = new ProGpuRetainedPaintLayerVisual { Size = new Vector2(120, 40) };
        Assert.IsAssignableFrom<IOwnedRenderCommandCache>(visual);
        Assert.IsAssignableFrom<IIncrementalRenderCommandCache>(visual);
        Assert.False(visual.HasRenderCommands);
        Assert.Equal(new Rect(0, 0, 120, 40), visual.LocalRenderBounds);

        using (Graphics g = Graphics.FromProGpuDrawingContext(visual.Context))
        {
            g.FillRectangle(Brushes.Blue, 0, 0, 20, 20);
        }

        Assert.True(visual.HasRenderCommands);
        Assert.True(visual.RenderCommandCount > 0);
        Assert.Same(visual.Context, visual.GetOrUpdateRenderCommandCache());
    }

    [Fact]
    public void RetainedPaintFrameReusesScratchBuffersAndTracksPartialRedrawEligibility()
    {
        var root = new ContainerVisual();
        var fallback = new ProGpuRetainedPaintLayerVisual();
        var transient = new ProGpuRetainedPaintLayerVisual();
        var adorners = new ContainerVisual();
        var reversible = new ProGpuRetainedPaintLayerVisual();
        root.AddChild(fallback);
        root.AddTopmostChild(transient);
        root.AddTopmostChild(adorners);
        root.AddTopmostChild(reversible);

        var layers = new Dictionary<LibreHandle, ProGpuRetainedPaintLayerVisual>();
        var orderedScratch = new List<Visual>();
        var visitedScratch = new HashSet<LibreHandle>();
        var staleScratch = new List<LibreHandle>();
        var h1 = new LibreHandle((nint)1, LibreHandleKind.LogicalControl);
        var h2 = new LibreHandle((nint)2, LibreHandleKind.LogicalControl);
        var surface = new LibreRectangle(0, 0, 400, 200);

        // Frame 1: Initial creation of 2 layers requires full redraw.
        var frame1 = new ProGpuRetainedPaintFrame(
            root, fallback, transient, adorners, reversible,
            layers, orderedScratch, visitedScratch, staleScratch,
            surface, surface);
        using (ILibrePaintLayer l1 = frame1.OpenLayer(h1, new(0, 0, 400, 100), new(0, 0, 400, 100)))
        {
            l1.Graphics!.FillRectangle(Brushes.Red, 0, 0, 400, 100);
        }

        using (ILibrePaintLayer l2 = frame1.OpenLayer(h2, new(0, 100, 400, 100), new(0, 100, 400, 100)))
        {
            l2.Graphics!.FillRectangle(Brushes.Green, 0, 0, 400, 100);
        }

        frame1.Complete();
        Assert.True(frame1.RequiresFullRedraw);
        Assert.Empty(orderedScratch);
        Assert.Empty(visitedScratch);

        // Frame 2: Partial dirty rect hitting ONLY h2 does NOT require full redraw and skips h1!
        long h1Version = layers[h1].SubtreeContentVersion;
        var frame2 = new ProGpuRetainedPaintFrame(
            root, fallback, transient, adorners, reversible,
            layers, orderedScratch, visitedScratch, staleScratch,
            surface, new LibreRectangle(0, 100, 400, 100));
        using (ILibrePaintLayer l1 = frame2.OpenLayer(h1, new(0, 0, 400, 100), new(0, 0, 400, 100)))
        {
            Assert.Null(l1.Graphics);
        }

        using (ILibrePaintLayer l2 = frame2.OpenLayer(h2, new(0, 100, 400, 100), new(0, 100, 400, 100)))
        {
            Assert.NotNull(l2.Graphics);
            l2.Graphics!.FillRectangle(Brushes.Yellow, 0, 0, 400, 100);
        }

        frame2.Complete();
        Assert.False(frame2.RequiresFullRedraw);
        Assert.Equal(h1Version, layers[h1].SubtreeContentVersion);

        // Frame 3: Removing h2 triggers RequiresFullRedraw.
        var frame3 = new ProGpuRetainedPaintFrame(
            root, fallback, transient, adorners, reversible,
            layers, orderedScratch, visitedScratch, staleScratch,
            surface, new LibreRectangle(0, 0, 400, 100));
        using (ILibrePaintLayer l1 = frame3.OpenLayer(h1, new(0, 0, 400, 100), new(0, 0, 400, 100)))
        {
            l1.Graphics!.FillRectangle(Brushes.Red, 0, 0, 400, 100);
        }

        frame3.Complete();
        Assert.True(frame3.RequiresFullRedraw);
        Assert.False(layers.ContainsKey(h2));
    }
}
