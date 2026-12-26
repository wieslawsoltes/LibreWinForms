// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using FerroUI.Host.Interop;
using FluentAssertions;
using LibreWinForms.Drawing.Abstractions;
using Xunit;

namespace LibreWinForms.FerroUI.Tests;

public sealed class FerroDrawingCommandSinkTests
{
    [Fact]
    public void EncodesAll19DrawingOperationsIntoValidFhs1CommandRing()
    {
        using FerroDrawingCommandSink sink = new();
        using FakeBitmap bitmap = new(handle: 0x0000_0001_0000_0010UL, width: 64, height: 32);
        using FakeGeometry geometry = new(handle: 0x0000_0001_0000_0020UL);
        using FakeGlyphRun glyphRun = new(handle: 0x0000_0001_0000_0030UL);

        LibreDrawingColor red = new(255, 0, 0, 255);
        LibreDrawingColor blue = new(0, 0, 255, 255);
        LibreDrawingPen pen = new(blue, Width: 2.5f, LineCap: LibreDrawingLineCap.Round);
        LibreDrawingFontSpec font = new("DejaVu Sans", 14f, Weight: 700u, Slant: LibreDrawingFontSlant.Italic);

        // Exercise every single drawing & state operation on ILibreDrawingCommandSink:
        sink.Clear(LibreDrawingColor.White);
        sink.PushTransform(LibreDrawingMatrix3x2.CreateTranslation(10f, 20f));
        sink.PushClip(new LibreDrawingRectF(0f, 0f, 300f, 200f), radiusX: 4f, radiusY: 4f);
        sink.PushGeometryClip(geometry);
        sink.PushOpacity(0.85f);
        sink.PushBlendMode(LibreDrawingBlendMode.Multiply);

        sink.DrawRectangle(new LibreDrawingRectF(5f, 5f, 100f, 40f), red, pen, radiusX: 6f, radiusY: 6f);
        sink.DrawLinearGradientRectangle(
            new LibreDrawingRectF(10f, 50f, 120f, 30f),
            new LibreDrawingPointF(10f, 50f),
            new LibreDrawingPointF(130f, 80f),
            [new LibreDrawingGradientStop(0f, red), new LibreDrawingGradientStop(1f, blue)]);
        sink.DrawEllipse(60f, 100f, 25f, 15f, red, pen);
        sink.DrawLine(0f, 0f, 100f, 50f, pen);
        sink.DrawPath(geometry, red, pen);
        sink.DrawBitmap(bitmap, new LibreDrawingRectF(0, 0, 64, 32), new LibreDrawingRectF(10, 10, 64, 32), opacity: 0.9f);
        sink.DrawBitmapWithEffect(
            bitmap,
            new LibreDrawingRectF(0, 0, 64, 32),
            new LibreDrawingRectF(20, 20, 64, 32),
            new LibreDrawingImageEffect(LibreDrawingImageEffectKind.Tint, TintColor: new LibreDrawingColor(0, 255, 0, 128)));
        sink.DrawText("Hello FerroUI!".AsSpan(), in font, 12f, 24f, LibreDrawingColor.Black, maxWidth: 200f);
        sink.DrawGlyphRun(glyphRun, 12f, 44f, blue);
        sink.DrawHintedGlyphs(geometry, new LibreDrawingPointF(3f, 4f), new LibreDrawingRectF(0, 0, 16, 16), red);
        sink.DrawVertexMesh(
            [
                new LibreDrawingVertex(0f, 0f, red),
                new LibreDrawingVertex(20f, 0f, red),
                new LibreDrawingVertex(10f, 20f, red),
            ],
            [0u, 1u, 2u]);
        sink.DrawUiQuads([LibreDrawingUiQuad.CreateSolidRect(0f, 0f, 50f, 20f, blue)]);

        sink.PopBlendMode();
        sink.PopOpacity();
        sink.PopGeometryClip();
        sink.PopClip();
        sink.PopTransform();

        ReadOnlySpan<byte> ring = sink.GetWrittenRingSpan();
        List<FerroHostSceneOp> ops = DecodeSceneOps(ring, out uint headerCount, out uint headerTotalBytes);

        headerTotalBytes.Should().Be((uint)ring.Length);
        headerCount.Should().Be((uint)ops.Count);
        sink.CommandCount.Should().Be(ops.Count);

        ops.Should().Contain(FerroHostSceneOp.DrawClear);
        ops.Should().Contain(FerroHostSceneOp.PushTransform);
        ops.Should().Contain(FerroHostSceneOp.PushClipRect);
        ops.Should().Contain(FerroHostSceneOp.PushClipGeometry);
        ops.Should().Contain(FerroHostSceneOp.PushOpacity);
        ops.Should().Contain(FerroHostSceneOp.PushBlendMode);
        ops.Should().Contain(FerroHostSceneOp.DrawRect);
        ops.Should().Contain(FerroHostSceneOp.DrawLinearGradientRect);
        ops.Should().Contain(FerroHostSceneOp.DrawEllipse);
        ops.Should().Contain(FerroHostSceneOp.DrawLine);
        ops.Should().Contain(FerroHostSceneOp.DrawGeometry);
        ops.Should().Contain(FerroHostSceneOp.DrawBitmap);
        ops.Should().Contain(FerroHostSceneOp.DrawTextUtf8);
        ops.Should().Contain(FerroHostSceneOp.DrawGlyphRun);
        ops.Should().Contain(FerroHostSceneOp.DrawUiQuads);
        ops.Count(op => op == FerroHostSceneOp.Pop).Should().Be(7); // 5 explicit pops + 1 tint blend pop + 1 hinted glyph transform pop
    }

    [Fact]
    public void PopOnEmptyStateStack_ThrowsInvalidOperationException()
    {
        using FerroDrawingCommandSink sink = new();

        Action popClip = () => sink.PopClip();
        Action popGeom = () => sink.PopGeometryClip();
        Action popTransform = () => sink.PopTransform();
        Action popOpacity = () => sink.PopOpacity();
        Action popBlend = () => sink.PopBlendMode();

        popClip.Should().Throw<InvalidOperationException>();
        popGeom.Should().Throw<InvalidOperationException>();
        popTransform.Should().Throw<InvalidOperationException>();
        popOpacity.Should().Throw<InvalidOperationException>();
        popBlend.Should().Throw<InvalidOperationException>();
    }

    internal static List<FerroHostSceneOp> DecodeSceneOps(
        ReadOnlySpan<byte> ring,
        out uint opCount,
        out uint totalBytes)
    {
        ring.Length.Should().BeGreaterThanOrEqualTo(16);
        BinaryPrimitives.ReadUInt32LittleEndian(ring[0..4]).Should().Be(FerroHostConstants.SceneRingMagic);
        BinaryPrimitives.ReadUInt32LittleEndian(ring[4..8]).Should().Be(FerroHostConstants.SceneRingVersion);
        opCount = BinaryPrimitives.ReadUInt32LittleEndian(ring[8..12]);
        totalBytes = BinaryPrimitives.ReadUInt32LittleEndian(ring[12..16]);
        totalBytes.Should().Be((uint)ring.Length);

        List<FerroHostSceneOp> ops = [];
        int cursor = 16;
        while (cursor < ring.Length)
        {
            uint word0 = BinaryPrimitives.ReadUInt32LittleEndian(ring.Slice(cursor, 4));
            FerroHostSceneOp op = (FerroHostSceneOp)(word0 & 0xFFu);
            uint sizeWords = word0 >> 16;
            int cmdBytes = sizeWords > 0
                ? (int)(sizeWords * 4u)
                : (int)BinaryPrimitives.ReadUInt32LittleEndian(ring.Slice(cursor + 4, 4));
            cmdBytes.Should().BeGreaterThanOrEqualTo(4);
            (cmdBytes % 4).Should().Be(0);
            ops.Add(op);
            cursor += cmdBytes;
        }

        cursor.Should().Be(ring.Length);
        return ops;
    }

    private sealed class FakeBitmap(ulong handle, int width, int height) : ILibreDrawingBitmap
    {
        public int Width { get; } = width;

        public int Height { get; } = height;

        public ulong NativeHandle { get; } = handle;

        public void Dispose()
        {
        }
    }

    private sealed class FakeGeometry(ulong handle) : ILibreDrawingGeometry
    {
        public ulong NativeHandle { get; } = handle;

        public LibreDrawingRectF GetBounds() => new(0, 0, 10, 10);

        public bool HitTest(float x, float y, float strokeWidth = 0f) => true;

        public void Dispose()
        {
        }
    }

    private sealed class FakeGlyphRun(ulong handle) : ILibreDrawingGlyphRun
    {
        public ulong NativeHandle { get; } = handle;

        public LibreDrawingTextMetrics Metrics => new(40f, 16f, 12f, 4f, 16f, 1u);

        public void Dispose()
        {
        }
    }
}
