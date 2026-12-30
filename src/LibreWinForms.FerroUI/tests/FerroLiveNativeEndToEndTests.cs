// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FerroUI.Host.Interop;
using FluentAssertions;
using LibreWinForms.Drawing.Abstractions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.FerroUI.Tests;

public sealed class FerroLiveNativeEndToEndTests
{
    [Fact]
    public unsafe void NativeAbiStructs_MatchFerroHostCHeaderExactByteSizes()
    {
        sizeof(FerroHostEventRingHeader).Should().Be(16);
        sizeof(FerroHostEventRecord).Should().Be(96);
        sizeof(FerroHostSceneRingHeader).Should().Be(16);
        sizeof(FerroHostWindowMetrics).Should().Be(40);
        sizeof(FerroHostRawHandles).Should().Be(32);
        sizeof(FerroHostScreenInfo).Should().Be(48);
        sizeof(FerroHostRendererConfig).Should().Be(16);
        sizeof(FerroHostCompositorConfig).Should().Be(16);
        sizeof(FerroHostFrameStats).Should().Be(32);
        sizeof(FerroHostHitResult).Should().Be(24);
        sizeof(FerroHostRectF).Should().Be(16);
        sizeof(FerroHostTextMetrics).Should().Be(24);
        sizeof(FerroHostGradientStop).Should().Be(8);
        sizeof(FerroHostUiQuad).Should().Be(120);
        // Header + 74 function pointers (8 bytes for 2 u32s + 74 * sizeof(nint), ABI v1.3)
        sizeof(FerroHostApi).Should().Be(8 + (74 * sizeof(nint)));
    }

    [Fact]
    public void LiveNativeHeadlessEndToEnd_VerifiesWindowUserEventRetainedFramePixelsHitTestAndDrawingOps()
    {
        if (!FerroHostLibraryLoader.IsAvailable)
        {
            // Native ferroui_host_capi binary is not staged in this environment;
            // verify graceful unavailable reporting and pass cleanly in CI.
            FerroHostLibraryLoader.Capabilities.Should().Be(FerroHostCapabilities.None);
            return;
        }

        using LibrePlatformServices services = FerroPlatform.CreateServices(
            FerroHostWindowBackend.Headless,
            FerroHostRenderBackend.Auto);

        FerroDispatcher dispatcher = (FerroDispatcher)services.Dispatcher;
        ManagedLibreHandleRegistry handles = (ManagedLibreHandleRegistry)services.Handles;

        // 1. Verify 'FHE1' UserEvent round-trip through native FerroEventLoop
        List<(ulong Tag, ulong Payload)> userEvents = [];
        dispatcher.UserEventReceived += (tag, payload) => userEvents.Add((tag, payload));
        dispatcher.PostUserEvent(0x42UL, 0xDEAD_BEEFUL);
        dispatcher.PumpOnce(maxWaitMs: 0);
        userEvents.Should().Contain((0x42UL, 0xDEAD_BEEFUL));

        // 2. Create headless FerroLibreWindow and exercise properties + custom RGBA cursor + icons
        LibreHandle controlA = handles.Allocate(new object(), LibreHandleKind.LogicalControl);
        LibreHandle controlB = handles.Allocate(new object(), LibreHandleKind.LogicalControl);
        int paintCount = 0;

        TestWindowEvents events = new(frame =>
        {
            paintCount++;
            FerroRetainedPaintFrame ferroFrame = (FerroRetainedPaintFrame)frame;
            ferroFrame.FallbackSink.Clear(LibreDrawingColor.White);

            using (IFerroPaintLayer layerA = ferroFrame.OpenFerroLayer(
                controlA,
                new LibreRectangle(10, 10, 60, 40),
                new LibreRectangle(10, 10, 60, 40)))
            {
                layerA.CommandSink?.DrawRectangle(
                    new LibreDrawingRectF(0, 0, 60, 40),
                    new LibreDrawingColor(255, 0, 0, 255),
                    pen: null);
            }

            using IFerroPaintLayer layerB = ferroFrame.OpenFerroLayer(
                controlB,
                new LibreRectangle(100, 10, 60, 40),
                new LibreRectangle(100, 10, 60, 40));
            layerB.CommandSink?.DrawRectangle(
                new LibreDrawingRectF(0, 0, 60, 40),
                new LibreDrawingColor(0, 0, 255, 255),
                pen: null);
        });

        using FerroLibreWindow window = (FerroLibreWindow)services.Windows.Create(
            new LibreWindowCreateOptions(
                "FerroUI Live E2E",
                new LibreRectangle(0, 0, 200, 120),
                LibreWindowOptions.Visible | LibreWindowOptions.Decorated | LibreWindowOptions.Resizable,
                Owner: default),
            events);

        byte[] cursorRgba = new byte[4 * 4 * 4];
        cursorRgba.AsSpan().Fill(255);
        window.SetCustomCursor(cursorRgba, width: 4, height: 4, hotspotX: 1, hotspotY: 1);
        window.SetIcons([new LibreWindowIcon(4, 4, cursorRgba)]);
        _ = window.GetRawHandles();

        // 3. Render Frame 1 (full dirty) and verify RGBA readback + PNG header + hit-testing
        services.Painting.InvalidateAll(window.Handle);
        services.Painting.Present(window.Handle);
        paintCount.Should().Be(1);
        window.SceneTree.LastFrameRepaintedLayerCount.Should().Be(2);

        byte[] rgba = window.ReadPixelsRgba(out uint width, out uint height, out uint stride);
        width.Should().BeGreaterThanOrEqualTo(200u);
        height.Should().BeGreaterThanOrEqualTo(120u);
        rgba.Length.Should().BeGreaterThanOrEqualTo((int)(stride * height));

        // Verify red pixel inside control A (30, 25) and blue pixel inside control B (125, 25)
        int offsetA = (int)((25 * stride) + (30 * 4));
        rgba[offsetA + 0].Should().BeGreaterThan(200);
        rgba[offsetA + 2].Should().BeLessThan(50);

        int offsetB = (int)((25 * stride) + (125 * 4));
        rgba[offsetB + 0].Should().BeLessThan(50);
        rgba[offsetB + 2].Should().BeGreaterThan(200);

        byte[] png = window.EncodePng();
        png.Length.Should().BeGreaterThan(8);
        png[0].Should().Be(0x89);
        png[1].Should().Be((byte)'P');
        png[2].Should().Be((byte)'N');
        png[3].Should().Be((byte)'G');

        // 4. Native compositor hit-test returns controlA's LibreHandle tag
        Span<FerroHostHitResult> hits = stackalloc FerroHostHitResult[4];
        int hitCount = window.HitTestPoint(30f, 25f, hits);
        hitCount.Should().BeGreaterThan(0);
        hits[0].UserTag.Should().Be(unchecked((ulong)(long)controlA.Value));

        // 5. Partial dirty rect only repaints control B and retains control A unchanged
        services.Painting.Invalidate(window.Handle, new LibreRectangle(100, 10, 60, 40));
        services.Painting.Present(window.Handle);
        window.SceneTree.LastFrameRepaintedLayerCount.Should().Be(1);
        window.SceneTree.LastFrameReusedLayerCount.Should().Be(1);

        // 6. Native drawing backend resources: bitmap + path geometry + boolean combine + text measure + glyph run
        ILibreDrawingBackend drawingBackend = LibreDrawingBackendRegistry.GetDefault();
        using ILibreDrawingBitmap nativeBmp = drawingBackend.Bitmaps.CreateBitmapRgba(4, 4, 16, cursorRgba);
        nativeBmp.Width.Should().Be(4);
        nativeBmp.Height.Should().Be(4);
        nativeBmp.NativeHandle.Should().NotBe(FerroHostConstants.HandleNull);

        using ILibreDrawingGeometry rectGeom = drawingBackend.Geometries.CreatePathGeometry(
            [
                LibreDrawingPathVerb.MoveTo,
                LibreDrawingPathVerb.LineTo,
                LibreDrawingPathVerb.LineTo,
                LibreDrawingPathVerb.LineTo,
                LibreDrawingPathVerb.Close,
            ],
            [0f, 0f, 50f, 0f, 50f, 50f, 0f, 50f]);
        rectGeom.HitTest(25f, 25f).Should().BeTrue();
        rectGeom.HitTest(80f, 80f).Should().BeFalse();
        rectGeom.GetBounds().Width.Should().BeApproximately(50f, 0.5f);

        LibreDrawingFontSpec font = new("Sans-Serif", 16f);
        LibreDrawingTextMetrics metrics = drawingBackend.TextShaping.MeasureText("FerroUI", in font);
        metrics.Width.Should().BeGreaterThan(0f);
        metrics.Height.Should().BeGreaterThan(0f);

        using ILibreDrawingGlyphRun run = drawingBackend.TextShaping.CreateGlyphRun("FerroUI", in font);
        run.NativeHandle.Should().NotBe(FerroHostConstants.HandleNull);
    }

    private sealed class TestWindowEvents(Action<ILibrePaintFrame> onPaint) : ILibreWindowEvents
    {
        public bool Closing() => true;

        public void Closed()
        {
        }

        public void BoundsChanged(LibreRectangle bounds)
        {
        }

        public void StateChanged(LibreWindowState state)
        {
        }

        public void PresentationScaleChanged(double scale)
        {
        }

        public void PaintRequested(ILibrePaintFrame frame) => onPaint(frame);

        public void Input(in LibreInputEvent inputEvent)
        {
        }
    }
}
