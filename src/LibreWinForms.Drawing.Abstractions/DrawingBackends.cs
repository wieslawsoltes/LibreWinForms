// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace LibreWinForms.Drawing.Abstractions;

/// <summary>Creates and decodes immutable 2D bitmaps for a pluggable drawing backend.</summary>
public interface ILibreBitmapBackend
{
    ILibreDrawingBitmap CreateBitmapRgba(int width, int height, int stride, ReadOnlySpan<byte> rgbaPixels);

    ILibreDrawingBitmap DecodeBitmap(ReadOnlySpan<byte> encodedBytes);
}

/// <summary>Constructs and combines immutable vector geometries for a pluggable drawing backend.</summary>
public interface ILibreGeometryBackend
{
    ILibreDrawingGeometry CreatePathGeometry(
        ReadOnlySpan<LibreDrawingPathVerb> verbs,
        ReadOnlySpan<float> coords,
        LibreDrawingFillRule fillRule = LibreDrawingFillRule.NonZero);

    ILibreDrawingGeometry CombineGeometry(
        ILibreDrawingGeometry first,
        ILibreDrawingGeometry second,
        LibreDrawingGeometryCombineMode mode);
}

/// <summary>Measures UTF-16 text and creates reusable shaped glyph runs.</summary>
public interface ILibreTextShapingBackend
{
    LibreDrawingTextMetrics MeasureText(
        ReadOnlySpan<char> text,
        in LibreDrawingFontSpec font,
        float maxWidth = 0f);

    ILibreDrawingGlyphRun CreateGlyphRun(
        ReadOnlySpan<char> text,
        in LibreDrawingFontSpec font);
}

/// <summary>
/// Backend-agnostic 2D drawing command sink mirroring the portable System.Drawing.Common
/// recording seam (rectangles, gradients, ellipses, lines, paths, bitmaps, image effects,
/// text, glyph runs, hinted glyphs, vertex meshes, UI quads, clips, transforms, opacity,
/// and blend modes).
/// </summary>
public interface ILibreDrawingCommandSink : IDisposable
{
    /// <summary>Number of drawing/state commands encoded since the last reset or flush.</summary>
    int CommandCount { get; }

    void Clear(LibreDrawingColor color);

    void DrawRectangle(
        LibreDrawingRectF rect,
        LibreDrawingColor? fillColor,
        LibreDrawingPen? pen,
        float radiusX = 0f,
        float radiusY = 0f);

    void DrawLinearGradientRectangle(
        LibreDrawingRectF rect,
        LibreDrawingPointF start,
        LibreDrawingPointF end,
        ReadOnlySpan<LibreDrawingGradientStop> stops,
        float radiusX = 0f,
        float radiusY = 0f);

    void DrawEllipse(
        float centerX,
        float centerY,
        float radiusX,
        float radiusY,
        LibreDrawingColor? fillColor,
        LibreDrawingPen? pen);

    void DrawLine(
        float x1,
        float y1,
        float x2,
        float y2,
        LibreDrawingPen pen);

    void DrawPath(
        ILibreDrawingGeometry geometry,
        LibreDrawingColor? fillColor,
        LibreDrawingPen? pen);

    void DrawBitmap(
        ILibreDrawingBitmap bitmap,
        LibreDrawingRectF sourceRect,
        LibreDrawingRectF destinationRect,
        float opacity = 1f);

    void DrawBitmapWithEffect(
        ILibreDrawingBitmap bitmap,
        LibreDrawingRectF sourceRect,
        LibreDrawingRectF destinationRect,
        in LibreDrawingImageEffect effect,
        float opacity = 1f);

    void DrawText(
        ReadOnlySpan<char> text,
        in LibreDrawingFontSpec font,
        float x,
        float y,
        LibreDrawingColor color,
        float maxWidth = 0f);

    void DrawGlyphRun(
        ILibreDrawingGlyphRun glyphRun,
        float x,
        float y,
        LibreDrawingColor color);

    void DrawHintedGlyphs(
        ILibreDrawingGeometry glyphGeometry,
        LibreDrawingPointF origin,
        LibreDrawingRectF inkBounds,
        LibreDrawingColor color);

    void DrawVertexMesh(
        ReadOnlySpan<LibreDrawingVertex> vertices,
        ReadOnlySpan<uint> indices);

    void DrawUiQuads(ReadOnlySpan<LibreDrawingUiQuad> quads);

    void PushClip(LibreDrawingRectF rect, float radiusX = 0f, float radiusY = 0f);

    void PopClip();

    void PushGeometryClip(ILibreDrawingGeometry geometry);

    void PopGeometryClip();

    void PushTransform(in LibreDrawingMatrix3x2 transform);

    void PopTransform();

    void PushOpacity(float opacity);

    void PopOpacity();

    void PushBlendMode(LibreDrawingBlendMode blendMode);

    void PopBlendMode();

    void Flush();
}

/// <summary>Top-level pluggable 2D drawing backend providing resources and command sinks.</summary>
public interface ILibreDrawingBackend : IDisposable
{
    string Name { get; }

    ILibreBitmapBackend Bitmaps { get; }

    ILibreGeometryBackend Geometries { get; }

    ILibreTextShapingBackend TextShaping { get; }

    ILibreDrawingCommandSink CreateCommandSink();
}
