// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FerroUI.Host.Interop;
using FluentAssertions;
using LibreWinForms.Drawing.Abstractions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.FerroUI.Tests;

public sealed class FerroRetainedSceneTreeTests
{
    [Fact]
    public void RetainedFiveBandLifecycle_SkipsUnchangedControlsAndCleansRemovedLayers()
    {
        ManagedLibreHandleRegistry handles = new();
        LibreHandle ctrlA = handles.Allocate(new object(), LibreHandleKind.LogicalControl);
        LibreHandle ctrlB = handles.Allocate(new object(), LibreHandleKind.LogicalControl);
        LibreHandle ctrlC = handles.Allocate(new object(), LibreHandleKind.LogicalControl);
        LibreRectangle surface = new(0, 0, 400, 300);

        using FerroRetainedSceneTree tree = new();

        // Frame 1: Full dirty rect creates 5-band root + 3 retained control layers + concurrent fallback
        FerroRetainedPaintFrame frame1 = tree.BeginFrame(surface, dirtyRectangle: surface);
        frame1.FallbackSink.Clear(LibreDrawingColor.White);

        using (IFerroPaintLayer layerA = frame1.OpenFerroLayer(ctrlA, new LibreRectangle(10, 10, 80, 40), new LibreRectangle(10, 10, 80, 40)))
        {
            layerA.IsRetainedUnchanged.Should().BeFalse();
            layerA.CommandSink.Should().NotBeNull();
            layerA.CommandSink!.DrawRectangle(new LibreDrawingRectF(0, 0, 80, 40), new LibreDrawingColor(255, 0, 0), pen: null);
        }

        using (IFerroPaintLayer layerB = frame1.OpenFerroLayer(ctrlB, new LibreRectangle(120, 10, 80, 40), new LibreRectangle(120, 10, 80, 40)))
        {
            layerB.IsRetainedUnchanged.Should().BeFalse();
            layerB.CommandSink!.DrawRectangle(new LibreDrawingRectF(0, 0, 80, 40), new LibreDrawingColor(0, 255, 0), pen: null);
        }

        using (IFerroPaintLayer layerC = frame1.OpenFerroLayer(ctrlC, new LibreRectangle(240, 10, 80, 40), new LibreRectangle(240, 10, 80, 40)))
        {
            layerC.IsRetainedUnchanged.Should().BeFalse();
            layerC.CommandSink!.DrawRectangle(new LibreDrawingRectF(0, 0, 80, 40), new LibreDrawingColor(0, 0, 255), pen: null);
        }

        frame1.Complete();

        tree.RetainedLayerCount.Should().Be(3);
        tree.LastFrameRepaintedLayerCount.Should().Be(3);
        tree.LastFrameReusedLayerCount.Should().Be(0);
        tree.LastFrameRemovedLayerCount.Should().Be(0);
        tree.TryGetVisualId(ctrlA, out uint visA).Should().BeTrue();
        tree.TryGetVisualId(ctrlB, out uint visB).Should().BeTrue();
        tree.TryGetVisualId(ctrlC, out uint visC).Should().BeTrue();
        tree.TryGetControlHandle(visA, out LibreHandle resolvedA).Should().BeTrue();
        resolvedA.Should().Be(ctrlA);

        ReadOnlySpan<byte> ring1 = tree.BuildRingSpan(includeCommitAndRender: true, timestampSec: 0.016);
        List<FerroHostSceneOp> ops1 = FerroDrawingCommandSinkTests.DecodeSceneOps(ring1, out _, out _);
        ops1.Should().Contain(FerroHostSceneOp.TargetSetRoot);
        ops1.Should().Contain(FerroHostSceneOp.VisualSetTag);
        ops1.Should().Contain(FerroHostSceneOp.VisualSetHitTestVisible);
        ops1.Should().Contain(FerroHostSceneOp.DrawClear); // merged fallback
        ops1.Count(op => op == FerroHostSceneOp.VisualBeginDrawList).Should().Be(4); // fallback + A + B + C
        ops1[^1].Should().Be(FerroHostSceneOp.CommitAndRender); // always last in single merged ring!
        tree.ResetPendingWriters();

        // Frame 2: Partial dirty rect overlapping ONLY ctrlB -> ctrlA and ctrlC are culled (reused untouched!)
        FerroRetainedPaintFrame frame2 = tree.BeginFrame(surface, dirtyRectangle: new LibreRectangle(125, 15, 20, 20));
        using (IFerroPaintLayer layerA2 = frame2.OpenFerroLayer(ctrlA, new LibreRectangle(10, 10, 80, 40), new LibreRectangle(10, 10, 80, 40)))
        {
            layerA2.IsRetainedUnchanged.Should().BeTrue();
            layerA2.Graphics.Should().BeNull();
            layerA2.CommandSink.Should().BeNull();
            layerA2.VisualId.Should().Be(visA);
        }

        using (IFerroPaintLayer layerB2 = frame2.OpenFerroLayer(ctrlB, new LibreRectangle(120, 10, 80, 40), new LibreRectangle(120, 10, 80, 40)))
        {
            layerB2.IsRetainedUnchanged.Should().BeFalse();
            layerB2.CommandSink.Should().NotBeNull();
            layerB2.VisualId.Should().Be(visB);
            layerB2.CommandSink!.DrawRectangle(new LibreDrawingRectF(0, 0, 80, 40), new LibreDrawingColor(255, 255, 0), pen: null);
        }

        using (IFerroPaintLayer layerC2 = frame2.OpenFerroLayer(ctrlC, new LibreRectangle(240, 10, 80, 40), new LibreRectangle(240, 10, 80, 40)))
        {
            layerC2.IsRetainedUnchanged.Should().BeTrue();
            layerC2.Graphics.Should().BeNull();
            layerC2.CommandSink.Should().BeNull();
            layerC2.VisualId.Should().Be(visC);
        }

        frame2.Complete();

        tree.LastFrameRepaintedLayerCount.Should().Be(1);
        tree.LastFrameReusedLayerCount.Should().Be(2);
        tree.LastFrameRemovedLayerCount.Should().Be(0);

        ReadOnlySpan<byte> ring2 = tree.BuildRingSpan(includeCommitAndRender: true, timestampSec: 0.032);
        List<FerroHostSceneOp> ops2 = FerroDrawingCommandSinkTests.DecodeSceneOps(ring2, out _, out _);
        ops2.Count(op => op == FerroHostSceneOp.VisualBeginDrawList).Should().Be(1); // ONLY ctrlB repainted!
        ops2.Should().NotContain(FerroHostSceneOp.VisualClearChildren); // Z-order unchanged!
        tree.ResetPendingWriters();

        // Frame 3: ctrlC omitted (removed) and ctrlA/ctrlB swapped in Z-order
        FerroRetainedPaintFrame frame3 = tree.BeginFrame(surface, dirtyRectangle: new LibreRectangle(0, 0, 0, 0));
        using (IFerroPaintLayer layerB3 = frame3.OpenFerroLayer(ctrlB, new LibreRectangle(120, 10, 80, 40), new LibreRectangle(120, 10, 80, 40)))
        {
            layerB3.IsRetainedUnchanged.Should().BeTrue();
        }

        using (IFerroPaintLayer layerA3 = frame3.OpenFerroLayer(ctrlA, new LibreRectangle(10, 10, 80, 40), new LibreRectangle(10, 10, 80, 40)))
        {
            layerA3.IsRetainedUnchanged.Should().BeTrue();
        }

        frame3.Complete();

        tree.RetainedLayerCount.Should().Be(2);
        tree.LastFrameRemovedLayerCount.Should().Be(1);
        tree.TryGetVisualId(ctrlC, out _).Should().BeFalse();

        ReadOnlySpan<byte> ring3 = tree.BuildRingSpan();
        List<FerroHostSceneOp> ops3 = FerroDrawingCommandSinkTests.DecodeSceneOps(ring3, out _, out _);
        ops3.Should().Contain(FerroHostSceneOp.VisualRemoveChild);
        ops3.Should().Contain(FerroHostSceneOp.VisualDestroy);
        ops3.Should().Contain(FerroHostSceneOp.VisualClearChildren);
        ops3.Count(op => op == FerroHostSceneOp.VisualAddChild).Should().Be(2);
    }

    [Fact]
    public void DuplicateLayerOpenInSameFrame_ThrowsInvalidOperationException()
    {
        ManagedLibreHandleRegistry handles = new();
        LibreHandle ctrl = handles.Allocate(new object(), LibreHandleKind.LogicalControl);
        LibreRectangle bounds = new(0, 0, 100, 100);

        using FerroRetainedSceneTree tree = new();
        FerroRetainedPaintFrame frame = tree.BeginFrame(bounds, bounds);
        using (frame.OpenLayer(ctrl, bounds, bounds))
        {
        }

        Action duplicate = () => _ = frame.OpenLayer(ctrl, bounds, bounds);
        duplicate.Should().Throw<InvalidOperationException>();
        frame.Complete();
    }

    [Fact]
    public void TransientAdornerAndReversibleBands_EmitExpectedFhs1OpsAndToggleCleanly()
    {
        using FerroRetainedSceneTree tree = new();
        tree.EnsureRootInitialized(new LibreRectangle(0, 0, 300, 200));
        tree.ResetPendingWriters();

        // Band 3: Transient
        tree.CommitTransientDrawList(sink =>
            sink.DrawLine(0, 0, 100, 100, new LibreDrawingPen(LibreDrawingColor.Black, 2f)));

        // Band 4: Adorner create, replace, remove (including idempotent remove)
        LibreAdornerId adornerId = new(77);
        tree.CommitAdorner(
            adornerId,
            new LibreRectangle(20, 20, 60, 30),
            new LibreRectangle(20, 20, 60, 30),
            sink => sink.DrawRectangle(new LibreDrawingRectF(0, 0, 60, 30), new LibreDrawingColor(255, 128, 0, 200), pen: null));
        tree.AdornerCount.Should().Be(1);

        // Band 5: Reversible drawing store toggle ON -> emit DrawRect/DrawLine -> toggle OFF -> empty
        FerroReversibleDrawingStore store = new();
        FerroReversibleDrawingOperation frameOp = FerroReversibleDrawingOperation.CreateFrame(
            new LibreRectangle(10, 10, 50, 40),
            new LibreArgbColor(unchecked((int)0xFFFFFFFF)),
            LibreReversibleFrameStyle.Thick);
        FerroReversibleDrawingOperation lineOp = FerroReversibleDrawingOperation.CreateLine(
            new LibrePoint(5, 5),
            new LibrePoint(90, 90),
            new LibreArgbColor(unchecked((int)0xFF000000)));
        FerroReversibleDrawingOperation fillOp = FerroReversibleDrawingOperation.CreateFillRectangle(
            new LibreRectangle(30, 30, 20, 20),
            new LibreArgbColor(unchecked((int)0xFF808080)));

        _ = store.Toggle(frameOp);
        _ = store.Toggle(lineOp);
        IReadOnlyList<FerroReversibleDrawingOperation> active = store.Toggle(fillOp);
        active.Should().HaveCount(3);
        tree.UpdateReversibleOperations(new LibrePoint(0, 0), active);

        ReadOnlySpan<byte> ring = tree.BuildRingSpan();
        List<FerroHostSceneOp> ops = FerroDrawingCommandSinkTests.DecodeSceneOps(ring, out _, out _);
        ops.Should().Contain(FerroHostSceneOp.DrawLine);
        ops.Should().Contain(FerroHostSceneOp.DrawRect);
        tree.ResetPendingWriters();

        // Toggle all three OFF -> empty snapshot
        _ = store.Toggle(frameOp);
        _ = store.Toggle(lineOp);
        store.Toggle(fillOp).Should().BeEmpty();

        // Remove adorner twice (second remove is idempotent)
        tree.RemoveAdorner(adornerId).Should().BeTrue();
        tree.RemoveAdorner(adornerId).Should().BeFalse();
        tree.AdornerCount.Should().Be(0);
    }

    [Fact]
    public void IdenticalDrawListRepaint_DeduplicatesAndSkipsHostUpload()
    {
        ManagedLibreHandleRegistry handles = new();
        LibreHandle ctrl = handles.Allocate(new object(), LibreHandleKind.LogicalControl);
        LibreRectangle bounds = new(10, 10, 100, 50);

        using FerroRetainedSceneTree tree = new();

        FerroRetainedPaintFrame frame1 = tree.BeginFrame(new LibreRectangle(0, 0, 200, 200), dirtyRectangle: new LibreRectangle(0, 0, 200, 200));
        using (IFerroPaintLayer layer1 = frame1.OpenFerroLayer(ctrl, bounds, bounds))
        {
            layer1.CommandSink!.DrawRectangle(new LibreDrawingRectF(0, 0, 100, 50), new LibreDrawingColor(10, 20, 30), pen: null);
        }

        frame1.Complete();
        _ = tree.BuildRingSpan();
        tree.ResetPendingWriters();

        // Frame 2: dirty rect overlaps ctrl, caller redraws identical commands -> byte-for-byte dedup skips VisualBeginDrawList!
        FerroRetainedPaintFrame frame2 = tree.BeginFrame(new LibreRectangle(0, 0, 200, 200), dirtyRectangle: new LibreRectangle(0, 0, 200, 200));
        using (IFerroPaintLayer layer2 = frame2.OpenFerroLayer(ctrl, bounds, bounds))
        {
            layer2.IsRetainedUnchanged.Should().BeFalse();
            layer2.CommandSink!.DrawRectangle(new LibreDrawingRectF(0, 0, 100, 50), new LibreDrawingColor(10, 20, 30), pen: null);
        }

        frame2.Complete();
        tree.LastFrameDeduplicatedLayerCount.Should().Be(1);
        ReadOnlySpan<byte> ring2 = tree.BuildRingSpan();
        ring2.IsEmpty.Should().BeTrue();
        tree.ResetPendingWriters();

        // Frame 3: pure translation (moved X/Y, same size, non-overlapping dirty rect) -> updates offset WITHOUT repaint!
        LibreRectangle movedBounds = new(45, 60, 100, 50);
        FerroRetainedPaintFrame frame3 = tree.BeginFrame(new LibreRectangle(0, 0, 200, 200), dirtyRectangle: new LibreRectangle(0, 0, 0, 0));
        using (IFerroPaintLayer layer3 = frame3.OpenFerroLayer(ctrl, movedBounds, movedBounds))
        {
            layer3.IsRetainedUnchanged.Should().BeTrue();
            layer3.CommandSink.Should().BeNull();
        }

        frame3.Complete();
        ReadOnlySpan<byte> ring3 = tree.BuildRingSpan();
        List<FerroHostSceneOp> ops3 = FerroDrawingCommandSinkTests.DecodeSceneOps(ring3, out _, out _);
        ops3.Should().Contain(FerroHostSceneOp.VisualSetBounds);
        ops3.Should().NotContain(FerroHostSceneOp.VisualBeginDrawList);
    }
}
