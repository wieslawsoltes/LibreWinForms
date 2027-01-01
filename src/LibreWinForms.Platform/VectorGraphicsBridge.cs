// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;

#if LIBREWINFORMS_PROGPU_SYSTEM_DRAWING
using System.Numerics;
using ProGPU.Backend;
using ProGPU.Scene;
using ProGPU.Text;
using ProGPU.Vector;
using Silk.NET.WebGPU;
#endif

namespace LibreWinForms.Platform;

/// <summary>Backend-agnostic vector path verbs matching FerroUI <c>FerroHostPathVerb</c>.</summary>
public enum LibreVectorPathVerb : byte
{
    MoveTo = 0,
    LineTo = 1,
    QuadTo = 2,
    CubicTo = 3,
    ArcTo = 4,
    Close = 5,
}

/// <summary>Backend-agnostic path fill rule matching FerroUI <c>FerroHostFillRule</c>.</summary>
public enum LibreVectorFillRule : byte
{
    NonZero = 0,
    EvenOdd = 1,
}

/// <summary>Backend-agnostic stroke line cap matching FerroUI <c>FerroHostLineCap</c>.</summary>
public enum LibreVectorLineCap : byte
{
    Flat = 0,
    Round = 1,
    Square = 2,
}

/// <summary>Backend-agnostic stroke line join matching FerroUI <c>FerroHostLineJoin</c>.</summary>
public enum LibreVectorLineJoin : byte
{
    Miter = 0,
    Bevel = 1,
    Round = 2,
}

/// <summary>Backend-agnostic gradient spread method matching FerroUI <c>FerroHostGradientSpread</c>.</summary>
public enum LibreVectorGradientSpread : byte
{
    Pad = 0,
    Reflect = 1,
    Repeat = 2,
}

/// <summary>Backend-agnostic gradient stop (<c>0xRRGGBBAA</c> packed color).</summary>
public readonly record struct LibreVectorGradientStop(float Offset, uint Rgba8);

/// <summary>
/// Backend-agnostic sink for replaying recorded <see cref="Graphics"/> vector commands directly
/// into a native compositor (e.g. FerroUI <c>'FHS1'</c>) without intermediate offscreen rasterization.
/// </summary>
public interface ILibreVectorDrawSink
{
    void DrawRect(
        float x,
        float y,
        float width,
        float height,
        float rx,
        float ry,
        uint fillRgba8,
        uint strokeRgba8,
        float strokeWidth);

    void DrawLinearGradientRect(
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
        ReadOnlySpan<LibreVectorGradientStop> stops);

    void DrawRadialGradientRect(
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
        LibreVectorGradientSpread spread);

    void DrawEllipse(
        float centerX,
        float centerY,
        float radiusX,
        float radiusY,
        uint fillRgba8,
        uint strokeRgba8,
        float strokeWidth);

    void DrawLine(
        float x1,
        float y1,
        float x2,
        float y2,
        uint strokeRgba8,
        float strokeWidth,
        LibreVectorLineCap cap);

    void DrawPolyline(
        ReadOnlySpan<float> pointsXy,
        uint strokeRgba8,
        float strokeWidth,
        LibreVectorLineCap cap,
        LibreVectorLineJoin join,
        bool closed)
    {
        int pointCount = pointsXy.Length / 2;
        if (pointCount < 2 || strokeRgba8 == 0u || strokeWidth <= 0f)
        {
            return;
        }

        Span<LibreVectorPathVerb> verbs = pointCount + (closed ? 1 : 0) <= 64
            ? stackalloc LibreVectorPathVerb[pointCount + (closed ? 1 : 0)]
            : new LibreVectorPathVerb[pointCount + (closed ? 1 : 0)];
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

    void DrawPath(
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
        ReadOnlySpan<float> dashes);

    void DrawLinearGradientPath(
        ReadOnlySpan<LibreVectorPathVerb> verbs,
        ReadOnlySpan<float> coords,
        LibreVectorFillRule fillRule,
        float x0,
        float y0,
        float x1,
        float y1,
        ReadOnlySpan<LibreVectorGradientStop> stops,
        LibreVectorGradientSpread spread);

    void DrawRadialGradientPath(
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
        LibreVectorGradientSpread spread);

    void DrawText(
        float x,
        float baselineY,
        ReadOnlySpan<char> text,
        float fontSize,
        uint rgba8,
        float maxWidth,
        ReadOnlySpan<char> family,
        uint weight,
        uint slant);

    void DrawPositionedGlyphRun(
        object fontCacheKey,
        ReadOnlySpan<byte> fontBytes,
        uint faceIndex,
        float fontSize,
        ReadOnlySpan<ushort> glyphIds,
        ReadOnlySpan<float> advances,
        ReadOnlySpan<float> offsetsXy,
        float baselineX,
        float baselineY,
        uint rgba8);

    void DrawTexture(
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
        float opacity);

    void PushClipRect(float x, float y, float width, float height, float rx = 0f, float ry = 0f);

    void PushClipPath(ReadOnlySpan<LibreVectorPathVerb> verbs, ReadOnlySpan<float> coords, LibreVectorFillRule fillRule);

    void PushTransform(float m11, float m12, float m21, float m22, float m31, float m32);

    void PushOpacity(float opacity);

    void PushBlendMode(uint blendMode);

    void Pop(uint count = 1u);
}

/// <summary>
/// Reusable recording session providing a standard <see cref="System.Drawing.Graphics"/> recorder
/// whose recorded vector commands can be replayed directly into any <see cref="ILibreVectorDrawSink"/>.
/// </summary>
public interface ILibreVectorRecordingSession : IDisposable
{
    Graphics Graphics { get; }

    void Reset(int width, int height, float dpiX = 96f, float dpiY = 96f);

    bool ReplayTo(ILibreVectorDrawSink sink);
}

/// <summary>
/// Callback invoked by portable host integrations (such as WPF <c>WindowsFormsHost</c>) to paint
/// a hosted WinForms control subtree directly into a caller-supplied <see cref="Graphics"/>
/// without intermediate bitmap allocation or GPU readback.
/// </summary>
public delegate bool LibrePortableControlPaintDispatcher(nint handle, Graphics graphics, Rectangle surfaceBounds);

/// <summary>
/// Process-wide hook enabling host integrations to render logical portable WinForms controls
/// directly into an <see cref="ILibreVectorRecordingSession"/> <see cref="Graphics"/>.
/// </summary>
public static class LibrePortablePaintHost
{
    private static LibrePortableControlPaintDispatcher? s_controlDispatcher;

    public static void RegisterControlDispatcher(LibrePortableControlPaintDispatcher? dispatcher)
        => Volatile.Write(ref s_controlDispatcher, dispatcher);

    public static bool TryPaintControl(nint handle, Graphics graphics, Rectangle surfaceBounds)
    {
        ArgumentNullException.ThrowIfNull(graphics);
        if (handle == 0)
        {
            return false;
        }

        LibrePortableControlPaintDispatcher? dispatcher = Volatile.Read(ref s_controlDispatcher);
        return dispatcher is not null && dispatcher(handle, graphics, surfaceBounds);
    }
}

/// <summary>
/// Creates direct vector <see cref="Graphics"/> recording sessions when the ProGPU portable
/// <c>System.Drawing.Common</c> assembly is active, eliminating intermediate bitmap rasterization.
/// </summary>
public static class LibreVectorGraphicsBridge
{
    public static bool IsSupported
    {
        get
        {
#if LIBREWINFORMS_PROGPU_SYSTEM_DRAWING
            return true;
#else
            return false;
#endif
        }
    }

    public static ILibreVectorRecordingSession? TryCreateSession(
        int width,
        int height,
        float dpiX = 96f,
        float dpiY = 96f)
    {
#if LIBREWINFORMS_PROGPU_SYSTEM_DRAWING
        return new ProGpuVectorRecordingSession(
            Math.Max(1, width),
            Math.Max(1, height),
            dpiX,
            dpiY);
#else
        _ = width;
        _ = height;
        _ = dpiX;
        _ = dpiY;
        return null;
#endif
    }
}

#if LIBREWINFORMS_PROGPU_SYSTEM_DRAWING
internal sealed class ProGpuVectorRecordingSession : ILibreVectorRecordingSession
{
    private readonly record struct DirectCpuBitmapDraw(
        object CacheKey,
        uint Generation,
        int Width,
        int Height,
        Func<byte[]> ReadRgbaPixels);

    private readonly DrawingContext _context = new();
    private Graphics? _graphics;
    private Dictionary<int, DirectCpuBitmapDraw>? _directCpuBitmaps;
    private readonly List<LibreVectorPathVerb> _verbsScratch = new(64);
    private readonly List<float> _coordsScratch = new(128);
    private readonly List<LibreVectorGradientStop> _stopsScratch = new(8);
    private readonly List<float> _dashesScratch = new(8);
    private float[] _advancesScratch = new float[128];
    private float[] _offsetsScratch = new float[256];
    private int _width;
    private int _height;
    private float _dpiX;
    private float _dpiY;
    private bool _disposed;

    public ProGpuVectorRecordingSession(int width, int height, float dpiX, float dpiY)
    {
        Reset(width, height, dpiX, dpiY);
    }

    public Graphics Graphics
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_graphics is null)
            {
                _graphics = Graphics.FromProGpuDrawingContext(
                    _context,
                    new RectangleF(0f, 0f, _width, _height),
                    Matrix4x4.Identity,
                    _dpiX,
                    _dpiY,
                    RecordDirectCpuBitmap);
            }

            return _graphics;
        }
    }

    private void RecordDirectCpuBitmap(
        int commandIndex,
        object cacheKey,
        uint generation,
        int width,
        int height,
        Func<byte[]> readRgbaPixels)
    {
        (_directCpuBitmaps ??= []).Add(
            commandIndex,
            new DirectCpuBitmapDraw(cacheKey, generation, width, height, readRgbaPixels));
    }

    public void Reset(int width, int height, float dpiX = 96f, float dpiY = 96f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _graphics?.Dispose();
        _graphics = null;
        _context.Clear();
        _directCpuBitmaps?.Clear();
        _width = Math.Max(1, width);
        _height = Math.Max(1, height);
        _dpiX = float.IsFinite(dpiX) && dpiX > 0f ? dpiX : 96f;
        _dpiY = float.IsFinite(dpiY) && dpiY > 0f ? dpiY : 96f;
    }

    public bool ReplayTo(ILibreVectorDrawSink sink)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(sink);

        // Disposing Graphics flushes and pops any implicit clip/compositing scopes recorded by Graphics.
        _graphics?.Dispose();
        _graphics = null;

        int count = _context.Commands.Count;
        if (count == 0)
        {
            return true;
        }

        // Track push depth per scope kind so unbalanced or transformed clips pop the exact depth.
        Stack<uint>? scopePopCounts = null;
        uint openScopes = 0u;
        bool ok = true;

        try
        {
            for (int i = 0; i < count; i++)
            {
                RenderCommand cmd = _context.Commands[i];
                switch (cmd.Type)
                {
                    case RenderCommandType.DrawRect:
                        EmitRectCommand(sink, in cmd, 0f, 0f);
                        break;

                    case RenderCommandType.DrawRoundedRect:
                    {
                        float rx = cmd.RadiusX > 0f ? cmd.RadiusX : cmd.CornerRadius;
                        float ry = cmd.RadiusY > 0f ? cmd.RadiusY : rx;
                        EmitRectCommand(sink, in cmd, rx, ry);
                        break;
                    }

                    case RenderCommandType.DrawEllipse:
                    case RenderCommandType.DrawCircle:
                        EmitEllipseCommand(sink, in cmd);
                        break;

                    case RenderCommandType.DrawLine:
                        EmitLineCommand(sink, in cmd);
                        break;

                    case RenderCommandType.DrawPath:
                        EmitPathCommand(sink, in cmd);
                        break;

                    case RenderCommandType.DrawPolyline:
                        EmitPolylineCommand(sink, in cmd);
                        break;

                    case RenderCommandType.DrawBezier:
                    case RenderCommandType.DrawCubicBezier:
                        EmitBezierCommand(sink, in cmd);
                        break;

                    case RenderCommandType.FillTriangle:
                    case RenderCommandType.FillQuad:
                        EmitPolygonCommand(sink, in cmd);
                        break;

                    case RenderCommandType.DrawText:
                        EmitTextCommand(sink, in cmd);
                        break;

                    case RenderCommandType.DrawGlyphRun:
                        EmitGlyphRunCommand(sink, in cmd);
                        break;

                    case RenderCommandType.DrawTexture:
                        EmitTextureCommand(sink, i, in cmd);
                        break;

                    case RenderCommandType.PushClip:
                    {
                        uint pushed = EmitClipRect(sink, cmd.Rect, in cmd.Transform);
                        (scopePopCounts ??= new Stack<uint>(8)).Push(pushed);
                        openScopes += pushed;
                        break;
                    }

                    case RenderCommandType.PopClip:
                        PopTrackedScope(sink, scopePopCounts, ref openScopes);
                        break;

                    case RenderCommandType.PushGeometryClip:
                    {
                        uint pushed = cmd.Path is not null
                            ? EmitClipGeometry(sink, cmd.Path, in cmd.Transform)
                            : 0u;
                        (scopePopCounts ??= new Stack<uint>(8)).Push(pushed);
                        openScopes += pushed;
                        break;
                    }

                    case RenderCommandType.PopGeometryClip:
                        PopTrackedScope(sink, scopePopCounts, ref openScopes);
                        break;

                    case RenderCommandType.PushOpacity:
                        sink.PushOpacity(Math.Clamp(cmd.FontSize, 0f, 1f));
                        (scopePopCounts ??= new Stack<uint>(8)).Push(1u);
                        openScopes++;
                        break;

                    case RenderCommandType.PopOpacity:
                        PopTrackedScope(sink, scopePopCounts, ref openScopes);
                        break;

                    case RenderCommandType.PushBlendMode:
                        sink.PushBlendMode(MapBlendMode((GpuBlendMode)cmd.IntParam));
                        (scopePopCounts ??= new Stack<uint>(8)).Push(1u);
                        openScopes++;
                        break;

                    case RenderCommandType.PopBlendMode:
                        PopTrackedScope(sink, scopePopCounts, ref openScopes);
                        break;

                    case RenderCommandType.DrawHintedGlyphs:
                        EmitHintedGlyphsCommand(sink, in cmd);
                        break;

                    case RenderCommandType.PushOpacityMask:
                    case RenderCommandType.PopOpacityMask:
                    case RenderCommandType.DrawVertexMesh:
                        // No-op or unsupported advanced command; gracefully skip without aborting vector replay.
                        break;

                    default:
                        break;
                }
            }
        }
        finally
        {
            if (openScopes > 0u)
            {
                sink.Pop(openScopes);
            }
        }

        return ok;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _graphics?.Dispose();
        _graphics = null;
        _context.Clear();
    }

    private static void PopTrackedScope(ILibreVectorDrawSink sink, Stack<uint>? stack, ref uint openScopes)
    {
        if (stack is { Count: > 0 })
        {
            uint n = stack.Pop();
            if (n > 0u)
            {
                sink.Pop(n);
                openScopes = openScopes >= n ? openScopes - n : 0u;
            }
        }
    }

    private void EmitRectCommand(ILibreVectorDrawSink sink, in RenderCommand cmd, float rx, float ry)
    {
        float x = cmd.Rect.X;
        float y = cmd.Rect.Y;
        float w = cmd.Rect.Width;
        float h = cmd.Rect.Height;
        if (w <= 0f || h <= 0f)
        {
            return;
        }

        bool pushedTransform = PushIfNonIdentityTransform(sink, in cmd.Transform);
        try
        {
            uint strokeRgba = ExtractPenStroke(cmd.Pen, out float strokeWidth, out _, out _, out _, out _);

            if (cmd.Brush is LinearGradientBrush lgb && PopulateGradientStops(lgb.Stops, lgb.Opacity))
            {
                TransformGradientPoint(lgb.StartPoint, lgb.CoordinateTransform, out float x0, out float y0);
                TransformGradientPoint(lgb.EndPoint, lgb.CoordinateTransform, out float x1, out float y1);
                sink.DrawLinearGradientRect(
                    x,
                    y,
                    w,
                    h,
                    rx,
                    ry,
                    x0,
                    y0,
                    x1,
                    y1,
                    System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_stopsScratch));
                if (strokeRgba != 0u && strokeWidth > 0f)
                {
                    sink.DrawRect(x, y, w, h, rx, ry, 0u, strokeRgba, strokeWidth);
                }

                return;
            }

            if (cmd.Brush is RadialGradientBrush rgb && PopulateGradientStops(rgb.Stops, rgb.Opacity))
            {
                TransformGradientPoint(rgb.Center, rgb.CoordinateTransform, out float cx, out float cy);
                TransformGradientPoint(rgb.GradientOrigin, rgb.CoordinateTransform, out float ox, out float oy);
                sink.DrawRadialGradientRect(
                    x,
                    y,
                    w,
                    h,
                    rx,
                    ry,
                    cx,
                    cy,
                    ox,
                    oy,
                    rgb.RadiusX,
                    rgb.RadiusY,
                    System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_stopsScratch),
                    MapSpread(rgb.SpreadMethod));
                if (strokeRgba != 0u && strokeWidth > 0f)
                {
                    sink.DrawRect(x, y, w, h, rx, ry, 0u, strokeRgba, strokeWidth);
                }

                return;
            }

            uint fillRgba = ExtractSolidColorRgba(cmd.Brush);
            if (fillRgba != 0u || (strokeRgba != 0u && strokeWidth > 0f))
            {
                sink.DrawRect(x, y, w, h, rx, ry, fillRgba, strokeRgba, strokeWidth);
            }
        }
        finally
        {
            if (pushedTransform)
            {
                sink.Pop(1u);
            }
        }
    }

    private static void EmitEllipseCommand(ILibreVectorDrawSink sink, in RenderCommand cmd)
    {
        float rx = cmd.RadiusX;
        float ry = cmd.Type == RenderCommandType.DrawCircle ? cmd.RadiusX : cmd.RadiusY;
        if (rx <= 0f || ry <= 0f)
        {
            return;
        }

        uint fillRgba = ExtractSolidColorRgba(cmd.Brush);
        uint strokeRgba = ExtractPenStroke(cmd.Pen, out float strokeWidth, out _, out _, out _, out _);
        if (fillRgba == 0u && (strokeRgba == 0u || strokeWidth <= 0f))
        {
            return;
        }

        bool pushedTransform = PushIfNonIdentityTransform(sink, in cmd.Transform);
        try
        {
            sink.DrawEllipse(cmd.Position2.X, cmd.Position2.Y, rx, ry, fillRgba, strokeRgba, strokeWidth);
        }
        finally
        {
            if (pushedTransform)
            {
                sink.Pop(1u);
            }
        }
    }

    private void EmitLineCommand(ILibreVectorDrawSink sink, in RenderCommand cmd)
    {
        uint strokeRgba = ExtractPenStroke(cmd.Pen, out float strokeWidth, out LibreVectorLineCap cap, out _, out _, out _);
        if (strokeRgba == 0u || strokeWidth <= 0f)
        {
            return;
        }

        bool pushedTransform = PushIfNonIdentityTransform(sink, in cmd.Transform);
        try
        {
            if (cmd.Pen is { HasDashPattern: true })
            {
                _verbsScratch.Clear();
                _coordsScratch.Clear();
                _verbsScratch.Add(LibreVectorPathVerb.MoveTo);
                _coordsScratch.Add(cmd.Position.X);
                _coordsScratch.Add(cmd.Position.Y);
                _verbsScratch.Add(LibreVectorPathVerb.LineTo);
                _coordsScratch.Add(cmd.Position2.X);
                _coordsScratch.Add(cmd.Position2.Y);
                PopulateDashes(cmd.Pen);
                sink.DrawPath(
                    System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_verbsScratch),
                    System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_coordsScratch),
                    LibreVectorFillRule.NonZero,
                    0u,
                    strokeRgba,
                    strokeWidth,
                    cap,
                    MapLineJoin(cmd.Pen.LineJoin),
                    cmd.Pen.MiterLimit,
                    (float)cmd.Pen.DashOffset,
                    System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_dashesScratch));
            }
            else
            {
                sink.DrawLine(cmd.Position.X, cmd.Position.Y, cmd.Position2.X, cmd.Position2.Y, strokeRgba, strokeWidth, cap);
            }
        }
        finally
        {
            if (pushedTransform)
            {
                sink.Pop(1u);
            }
        }
    }

    private void EmitPathCommand(ILibreVectorDrawSink sink, in RenderCommand cmd)
    {
        PathGeometry? path = cmd.Path;
        if (path is null)
        {
            return;
        }

        bool pushedTransform = PushIfNonIdentityTransform(sink, in cmd.Transform);
        try
        {
            uint strokeRgba = ExtractPenStroke(
                cmd.Pen,
                out float strokeWidth,
                out LibreVectorLineCap cap,
                out LibreVectorLineJoin join,
                out float miterLimit,
                out float dashOffset);
            bool hasDashes = cmd.Pen is { HasDashPattern: true };

            // Zero-P/Invoke analytical fast path for axis-aligned rounded rectangles (e.g. Look.FillRoundedRect)
            // and simple axis-aligned rectangles.
            if (!hasDashes && TryExtractAxisAlignedRoundedRect(path, out float rxX, out float rxY, out float rxW, out float rxH, out float cornerRx, out float cornerRy))
            {
                if (cmd.Brush is LinearGradientBrush lgb && PopulateGradientStops(lgb.Stops, lgb.Opacity))
                {
                    TransformGradientPoint(lgb.StartPoint, lgb.CoordinateTransform, out float x0, out float y0);
                    TransformGradientPoint(lgb.EndPoint, lgb.CoordinateTransform, out float x1, out float y1);
                    sink.DrawLinearGradientRect(
                        rxX,
                        rxY,
                        rxW,
                        rxH,
                        cornerRx,
                        cornerRy,
                        x0,
                        y0,
                        x1,
                        y1,
                        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_stopsScratch));
                    if (strokeRgba != 0u && strokeWidth > 0f)
                    {
                        sink.DrawRect(rxX, rxY, rxW, rxH, cornerRx, cornerRy, 0u, strokeRgba, strokeWidth);
                    }

                    return;
                }

                if (cmd.Brush is RadialGradientBrush rgb && PopulateGradientStops(rgb.Stops, rgb.Opacity))
                {
                    TransformGradientPoint(rgb.Center, rgb.CoordinateTransform, out float cx, out float cy);
                    TransformGradientPoint(rgb.GradientOrigin, rgb.CoordinateTransform, out float ox, out float oy);
                    sink.DrawRadialGradientRect(
                        rxX,
                        rxY,
                        rxW,
                        rxH,
                        cornerRx,
                        cornerRy,
                        cx,
                        cy,
                        ox,
                        oy,
                        rgb.RadiusX,
                        rgb.RadiusY,
                        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_stopsScratch),
                        MapSpread(rgb.SpreadMethod));
                    if (strokeRgba != 0u && strokeWidth > 0f)
                    {
                        sink.DrawRect(rxX, rxY, rxW, rxH, cornerRx, cornerRy, 0u, strokeRgba, strokeWidth);
                    }

                    return;
                }

                uint solidFill = ExtractSolidColorRgba(cmd.Brush);
                if (solidFill != 0u || (strokeRgba != 0u && strokeWidth > 0f))
                {
                    sink.DrawRect(rxX, rxY, rxW, rxH, cornerRx, cornerRy, solidFill, strokeRgba, strokeWidth);
                }

                return;
            }

            if (!PopulatePathBuffers(path))
            {
                return;
            }

            ReadOnlySpan<LibreVectorPathVerb> verbs = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_verbsScratch);
            ReadOnlySpan<float> coords = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_coordsScratch);
            LibreVectorFillRule fillRule = path.FillRule == FillRule.EvenOdd
                ? LibreVectorFillRule.EvenOdd
                : LibreVectorFillRule.NonZero;

            if (cmd.Brush is LinearGradientBrush lgBrush && PopulateGradientStops(lgBrush.Stops, lgBrush.Opacity))
            {
                TransformGradientPoint(lgBrush.StartPoint, lgBrush.CoordinateTransform, out float x0, out float y0);
                TransformGradientPoint(lgBrush.EndPoint, lgBrush.CoordinateTransform, out float x1, out float y1);
                sink.DrawLinearGradientPath(
                    verbs,
                    coords,
                    fillRule,
                    x0,
                    y0,
                    x1,
                    y1,
                    System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_stopsScratch),
                    MapSpread(lgBrush.SpreadMethod));
                if (strokeRgba != 0u && strokeWidth > 0f)
                {
                    PopulateDashes(cmd.Pen);
                    sink.DrawPath(
                        verbs,
                        coords,
                        fillRule,
                        0u,
                        strokeRgba,
                        strokeWidth,
                        cap,
                        join,
                        miterLimit,
                        dashOffset,
                        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_dashesScratch));
                }

                return;
            }

            if (cmd.Brush is RadialGradientBrush rgBrush && PopulateGradientStops(rgBrush.Stops, rgBrush.Opacity))
            {
                TransformGradientPoint(rgBrush.Center, rgBrush.CoordinateTransform, out float cx, out float cy);
                TransformGradientPoint(rgBrush.GradientOrigin, rgBrush.CoordinateTransform, out float ox, out float oy);
                sink.DrawRadialGradientPath(
                    verbs,
                    coords,
                    fillRule,
                    cx,
                    cy,
                    ox,
                    oy,
                    rgBrush.RadiusX,
                    rgBrush.RadiusY,
                    System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_stopsScratch),
                    MapSpread(rgBrush.SpreadMethod));
                if (strokeRgba != 0u && strokeWidth > 0f)
                {
                    PopulateDashes(cmd.Pen);
                    sink.DrawPath(
                        verbs,
                        coords,
                        fillRule,
                        0u,
                        strokeRgba,
                        strokeWidth,
                        cap,
                        join,
                        miterLimit,
                        dashOffset,
                        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_dashesScratch));
                }

                return;
            }

            uint fillRgba = ExtractSolidColorRgba(cmd.Brush);
            if (fillRgba == 0u && (strokeRgba == 0u || strokeWidth <= 0f))
            {
                return;
            }

            PopulateDashes(cmd.Pen);
            sink.DrawPath(
                verbs,
                coords,
                fillRule,
                fillRgba,
                strokeRgba,
                strokeWidth,
                cap,
                join,
                miterLimit,
                dashOffset,
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_dashesScratch));
        }
        finally
        {
            if (pushedTransform)
            {
                sink.Pop(1u);
            }
        }
    }

    private void EmitPolylineCommand(ILibreVectorDrawSink sink, in RenderCommand cmd)
    {
        uint fillRgba = ExtractSolidColorRgba(cmd.Brush);
        uint strokeRgba = ExtractPenStroke(
            cmd.Pen,
            out float strokeWidth,
            out LibreVectorLineCap cap,
            out LibreVectorLineJoin join,
            out float miterLimit,
            out float dashOffset);
        if (fillRgba == 0u && (strokeRgba == 0u || strokeWidth <= 0f))
        {
            return;
        }

        _verbsScratch.Clear();
        _coordsScratch.Clear();

        if (cmd.PointBufferCount >= 2 && cmd.PointBufferOffset >= 0 && cmd.PointBufferOffset + cmd.PointBufferCount <= _context.PointBuffer.Count)
        {
            Vector2 p0 = _context.PointBuffer[cmd.PointBufferOffset];
            _verbsScratch.Add(LibreVectorPathVerb.MoveTo);
            _coordsScratch.Add(p0.X);
            _coordsScratch.Add(p0.Y);
            for (int i = 1; i < cmd.PointBufferCount; i++)
            {
                Vector2 pt = _context.PointBuffer[cmd.PointBufferOffset + i];
                _verbsScratch.Add(LibreVectorPathVerb.LineTo);
                _coordsScratch.Add(pt.X);
                _coordsScratch.Add(pt.Y);
            }
        }
        else if (cmd.PolylinePoints is { Length: >= 2 } pts)
        {
            _verbsScratch.Add(LibreVectorPathVerb.MoveTo);
            _coordsScratch.Add(pts[0].X);
            _coordsScratch.Add(pts[0].Y);
            for (int i = 1; i < pts.Length; i++)
            {
                _verbsScratch.Add(LibreVectorPathVerb.LineTo);
                _coordsScratch.Add(pts[i].X);
                _coordsScratch.Add(pts[i].Y);
            }
        }
        else
        {
            return;
        }

        if (cmd.IsClosed)
        {
            _verbsScratch.Add(LibreVectorPathVerb.Close);
        }

        bool pushedTransform = PushIfNonIdentityTransform(sink, in cmd.Transform);
        try
        {
            PopulateDashes(cmd.Pen);
            if (fillRgba == 0u && strokeRgba != 0u && strokeWidth > 0f && _dashesScratch.Count == 0)
            {
                sink.DrawPolyline(
                    System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_coordsScratch),
                    strokeRgba,
                    strokeWidth,
                    cap,
                    join,
                    cmd.IsClosed);
                return;
            }

            sink.DrawPath(
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_verbsScratch),
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_coordsScratch),
                LibreVectorFillRule.NonZero,
                fillRgba,
                strokeRgba,
                strokeWidth,
                cap,
                join,
                miterLimit,
                dashOffset,
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_dashesScratch));
        }
        finally
        {
            if (pushedTransform)
            {
                sink.Pop(1u);
            }
        }
    }

    private void EmitBezierCommand(ILibreVectorDrawSink sink, in RenderCommand cmd)
    {
        uint strokeRgba = ExtractPenStroke(
            cmd.Pen,
            out float strokeWidth,
            out LibreVectorLineCap cap,
            out LibreVectorLineJoin join,
            out float miterLimit,
            out float dashOffset);
        if (strokeRgba == 0u || strokeWidth <= 0f)
        {
            return;
        }

        _verbsScratch.Clear();
        _coordsScratch.Clear();
        _verbsScratch.Add(LibreVectorPathVerb.MoveTo);
        _coordsScratch.Add(cmd.Position.X);
        _coordsScratch.Add(cmd.Position.Y);
        if (cmd.Type == RenderCommandType.DrawBezier)
        {
            _verbsScratch.Add(LibreVectorPathVerb.QuadTo);
            _coordsScratch.Add(cmd.Position2.X);
            _coordsScratch.Add(cmd.Position2.Y);
            _coordsScratch.Add(cmd.Position3.X);
            _coordsScratch.Add(cmd.Position3.Y);
        }
        else
        {
            _verbsScratch.Add(LibreVectorPathVerb.CubicTo);
            _coordsScratch.Add(cmd.Position2.X);
            _coordsScratch.Add(cmd.Position2.Y);
            _coordsScratch.Add(cmd.Position3.X);
            _coordsScratch.Add(cmd.Position3.Y);
            _coordsScratch.Add(cmd.Position4.X);
            _coordsScratch.Add(cmd.Position4.Y);
        }

        bool pushedTransform = PushIfNonIdentityTransform(sink, in cmd.Transform);
        try
        {
            PopulateDashes(cmd.Pen);
            sink.DrawPath(
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_verbsScratch),
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_coordsScratch),
                LibreVectorFillRule.NonZero,
                0u,
                strokeRgba,
                strokeWidth,
                cap,
                join,
                miterLimit,
                dashOffset,
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_dashesScratch));
        }
        finally
        {
            if (pushedTransform)
            {
                sink.Pop(1u);
            }
        }
    }

    private void EmitPolygonCommand(ILibreVectorDrawSink sink, in RenderCommand cmd)
    {
        uint fillRgba = ExtractSolidColorRgba(cmd.Brush);
        if (fillRgba == 0u)
        {
            return;
        }

        _verbsScratch.Clear();
        _coordsScratch.Clear();
        _verbsScratch.Add(LibreVectorPathVerb.MoveTo);
        _coordsScratch.Add(cmd.Position.X);
        _coordsScratch.Add(cmd.Position.Y);
        _verbsScratch.Add(LibreVectorPathVerb.LineTo);
        _coordsScratch.Add(cmd.Position2.X);
        _coordsScratch.Add(cmd.Position2.Y);
        _verbsScratch.Add(LibreVectorPathVerb.LineTo);
        _coordsScratch.Add(cmd.Position3.X);
        _coordsScratch.Add(cmd.Position3.Y);
        if (cmd.Type == RenderCommandType.FillQuad)
        {
            _verbsScratch.Add(LibreVectorPathVerb.LineTo);
            _coordsScratch.Add(cmd.Position4.X);
            _coordsScratch.Add(cmd.Position4.Y);
        }

        _verbsScratch.Add(LibreVectorPathVerb.Close);

        bool pushedTransform = PushIfNonIdentityTransform(sink, in cmd.Transform);
        try
        {
            sink.DrawPath(
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_verbsScratch),
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_coordsScratch),
                LibreVectorFillRule.NonZero,
                fillRgba,
                0u,
                0f,
                LibreVectorLineCap.Flat,
                LibreVectorLineJoin.Miter,
                10f,
                0f,
                []);
        }
        finally
        {
            if (pushedTransform)
            {
                sink.Pop(1u);
            }
        }
    }

    private static void EmitTextCommand(ILibreVectorDrawSink sink, in RenderCommand cmd)
    {
        if (string.IsNullOrEmpty(cmd.Text))
        {
            return;
        }

        uint colorRgba = ExtractTextColorRgba(cmd.Brush);
        if (colorRgba == 0u)
        {
            return;
        }

        float fontSize = cmd.FontSize > 0f ? cmd.FontSize : 12f;
        float baselineOffset = cmd.Font is { UnitsPerEm: > 0 } f
            ? fontSize * f.Ascender / f.UnitsPerEm
            : fontSize * 0.8f;
        float maxWidth = cmd.Rect.Width > 0f ? cmd.Rect.Width : 0f;
        string family = cmd.Font?.FamilyName ?? string.Empty;
        uint weight = cmd.IsBold ? 700u : (cmd.Font is { WeightClass: > 0 } fw ? fw.WeightClass : 400u);
        uint slant = (cmd.IsItalic || cmd.Font is { IsItalic: true }) ? 1u : 0u;

        bool pushedTransform = PushIfNonIdentityTransform(sink, in cmd.Transform);
        try
        {
            sink.DrawText(
                cmd.Position.X,
                cmd.Position.Y + baselineOffset,
                cmd.Text.AsSpan(),
                fontSize,
                colorRgba,
                maxWidth,
                family.AsSpan(),
                weight,
                slant);
        }
        finally
        {
            if (pushedTransform)
            {
                sink.Pop(1u);
            }
        }
    }

    private void EmitGlyphRunCommand(ILibreVectorDrawSink sink, in RenderCommand cmd)
    {
        TtfFont? font = cmd.Font;
        ushort[]? indices = cmd.GlyphIndices;
        Vector2[]? positions = cmd.GlyphPositions;
        if (font is null || indices is null || positions is null)
        {
            return;
        }

        int start = Math.Max(0, cmd.GlyphRangeStart);
        int count = cmd.GlyphRangeCount > 0 ? cmd.GlyphRangeCount : indices.Length - start;
        if (count <= 0 || start + count > indices.Length || start + count > positions.Length)
        {
            return;
        }

        uint colorRgba = ExtractTextColorRgba(cmd.Brush);
        if (colorRgba == 0u)
        {
            return;
        }

        ReadOnlySpan<byte> fontBytes = font.FontData.Span;
        if (fontBytes.IsEmpty)
        {
            return;
        }

        float fontSize = cmd.FontSize > 0f ? cmd.FontSize : 12f;
        if (_advancesScratch.Length < count)
        {
            _advancesScratch = new float[Math.Max(count, _advancesScratch.Length * 2)];
        }

        bool hasVerticalDelta = false;
        Vector2 firstPos = positions[start];
        for (int i = 0; i < count; i++)
        {
            Vector2 p = positions[start + i];
            if (MathF.Abs(p.Y - firstPos.Y) > 0.01f)
            {
                hasVerticalDelta = true;
            }

            if (i + 1 < count)
            {
                _advancesScratch[i] = positions[start + i + 1].X - p.X;
            }
            else
            {
                _advancesScratch[i] = 0f;
            }
        }

        ReadOnlySpan<float> offsetsSpan = [];
        if (hasVerticalDelta)
        {
            int needed = count * 2;
            if (_offsetsScratch.Length < needed)
            {
                _offsetsScratch = new float[Math.Max(needed, _offsetsScratch.Length * 2)];
            }

            for (int i = 0; i < count; i++)
            {
                _offsetsScratch[i * 2] = 0f;
                _offsetsScratch[i * 2 + 1] = positions[start + i].Y - firstPos.Y;
            }

            offsetsSpan = _offsetsScratch.AsSpan(0, needed);
        }

        bool pushedTransform = PushIfNonIdentityTransform(sink, in cmd.Transform);
        try
        {
            sink.DrawPositionedGlyphRun(
                font,
                fontBytes,
                (uint)Math.Max(0, font.FaceIndex),
                fontSize,
                indices.AsSpan(start, count),
                _advancesScratch.AsSpan(0, count),
                offsetsSpan,
                cmd.Position.X + firstPos.X,
                cmd.Position.Y + firstPos.Y,
                colorRgba);
        }
        finally
        {
            if (pushedTransform)
            {
                sink.Pop(1u);
            }
        }
    }

    private void EmitHintedGlyphsCommand(ILibreVectorDrawSink sink, in RenderCommand cmd)
    {
        HintedGlyphGeometry? geom = cmd.HintedGlyphGeometry;
        if (geom is null || geom.IsDisposed || geom.OutlineCount == 0 || geom.OccurrenceCount == 0)
        {
            return;
        }

        uint colorRgba = ExtractTextColorRgba(cmd.Brush);
        if (colorRgba == 0u)
        {
            return;
        }

        float invDpi = geom.DpiScale > 0f ? 1f / geom.DpiScale : 1f;
        ReadOnlySpan<GpuGlyphRecord> outlines = geom.Outlines;
        ReadOnlySpan<GpuSegment> segments = geom.Segments;
        _verbsScratch.Clear();
        _coordsScratch.Clear();

        int occCount = geom.OccurrenceCount;
        bool hasShaping = geom.HasShapingMetadata;
        for (int i = 0; i < occCount; i++)
        {
            uint outlineIdx;
            Vector2 pos;
            if (hasShaping)
            {
                HintedGlyphOccurrence occ = geom.Occurrences[i];
                outlineIdx = occ.OutlineIndex;
                pos = cmd.Position + occ.Position;
            }
            else
            {
                FontGlyphPlacement pl = geom.FontPlacements[i];
                outlineIdx = pl.OutlineIndex;
                pos = cmd.Position + pl.Position;
            }

            if (outlineIdx >= (uint)outlines.Length)
            {
                continue;
            }

            GpuGlyphRecord rec = outlines[(int)outlineIdx];
            if (rec.SegmentCount == 0)
            {
                continue;
            }

            Vector2 lastEnd = new(float.NaN, float.NaN);
            bool figureOpen = false;
            int endSeg = (int)(rec.StartSegment + rec.SegmentCount);
            for (int s = (int)rec.StartSegment; s < endSeg && s < segments.Length; s++)
            {
                GpuSegment seg = segments[s];
                Vector2 p0 = pos + (seg.P0 * invDpi);
                Vector2 p1 = pos + (seg.P1 * invDpi);
                Vector2 p2 = pos + (seg.P2 * invDpi);

                if (!figureOpen || Vector2.DistanceSquared(p0, lastEnd) > 1e-4f)
                {
                    if (figureOpen)
                    {
                        _verbsScratch.Add(LibreVectorPathVerb.Close);
                    }

                    _verbsScratch.Add(LibreVectorPathVerb.MoveTo);
                    _coordsScratch.Add(p0.X);
                    _coordsScratch.Add(p0.Y);
                    figureOpen = true;
                }

                if (seg.SegmentType == 2)
                {
                    _verbsScratch.Add(LibreVectorPathVerb.QuadTo);
                    _coordsScratch.Add(p1.X);
                    _coordsScratch.Add(p1.Y);
                    _coordsScratch.Add(p2.X);
                    _coordsScratch.Add(p2.Y);
                    lastEnd = p2;
                }
                else
                {
                    _verbsScratch.Add(LibreVectorPathVerb.LineTo);
                    _coordsScratch.Add(p1.X);
                    _coordsScratch.Add(p1.Y);
                    lastEnd = p1;
                }
            }

            if (figureOpen)
            {
                _verbsScratch.Add(LibreVectorPathVerb.Close);
            }
        }

        if (_verbsScratch.Count == 0)
        {
            return;
        }

        bool pushedTransform = PushIfNonIdentityTransform(sink, in cmd.Transform);
        try
        {
            sink.DrawPath(
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_verbsScratch),
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_coordsScratch),
                LibreVectorFillRule.NonZero,
                colorRgba,
                0u,
                0f,
                LibreVectorLineCap.Flat,
                LibreVectorLineJoin.Miter,
                10f,
                0f,
                []);
        }
        finally
        {
            if (pushedTransform)
            {
                sink.Pop(1u);
            }
        }
    }

    private void EmitTextureCommand(ILibreVectorDrawSink sink, int commandIndex, in RenderCommand cmd)
    {
        if (cmd.Texture is null
            && _directCpuBitmaps is not null
            && _directCpuBitmaps.TryGetValue(commandIndex, out DirectCpuBitmapDraw cpu))
        {
            if (cpu.Width <= 0 || cpu.Height <= 0)
            {
                return;
            }

            float cSrcX = cmd.SrcRect.Width > 0f ? cmd.SrcRect.X : 0f;
            float cSrcY = cmd.SrcRect.Height > 0f ? cmd.SrcRect.Y : 0f;
            float cSrcW = cmd.SrcRect.Width > 0f ? cmd.SrcRect.Width : cpu.Width;
            float cSrcH = cmd.SrcRect.Height > 0f ? cmd.SrcRect.Height : cpu.Height;
            float cDstX = cmd.Rect.X;
            float cDstY = cmd.Rect.Y;
            float cDstW = cmd.Rect.Width > 0f ? cmd.Rect.Width : cSrcW;
            float cDstH = cmd.Rect.Height > 0f ? cmd.Rect.Height : cSrcH;
            float cOpacity = cmd.HasTextureOpacity ? Math.Clamp(cmd.TextureOpacity, 0f, 1f) : 1f;

            bool pushedCpuTransform = PushIfNonIdentityTransform(sink, in cmd.Transform);
            try
            {
                sink.DrawTexture(
                    cpu.CacheKey,
                    cpu.Generation,
                    cpu.Width,
                    cpu.Height,
                    cpu.ReadRgbaPixels,
                    cSrcX,
                    cSrcY,
                    cSrcW,
                    cSrcH,
                    cDstX,
                    cDstY,
                    cDstW,
                    cDstH,
                    cOpacity);
            }
            finally
            {
                if (pushedCpuTransform)
                {
                    sink.Pop(1u);
                }
            }

            return;
        }

        GpuTexture? tex = cmd.Texture;
        if (tex is null || tex.IsDisposed || tex.Width == 0 || tex.Height == 0)
        {
            return;
        }

        float srcX = cmd.SrcRect.Width > 0f ? cmd.SrcRect.X : 0f;
        float srcY = cmd.SrcRect.Height > 0f ? cmd.SrcRect.Y : 0f;
        float srcW = cmd.SrcRect.Width > 0f ? cmd.SrcRect.Width : tex.Width;
        float srcH = cmd.SrcRect.Height > 0f ? cmd.SrcRect.Height : tex.Height;
        float dstX = cmd.Rect.X;
        float dstY = cmd.Rect.Y;
        float dstW = cmd.Rect.Width > 0f ? cmd.Rect.Width : srcW;
        float dstH = cmd.Rect.Height > 0f ? cmd.Rect.Height : srcH;
        float opacity = cmd.HasTextureOpacity ? Math.Clamp(cmd.TextureOpacity, 0f, 1f) : 1f;

        bool pushedTransform = PushIfNonIdentityTransform(sink, in cmd.Transform);
        try
        {
            sink.DrawTexture(
                tex,
                tex.Generation,
                (int)tex.Width,
                (int)tex.Height,
                () => ReadTextureRgbaPixels(tex),
                srcX,
                srcY,
                srcW,
                srcH,
                dstX,
                dstY,
                dstW,
                dstH,
                opacity);
        }
        finally
        {
            if (pushedTransform)
            {
                sink.Pop(1u);
            }
        }
    }

    private static byte[] ReadTextureRgbaPixels(GpuTexture texture)
    {
        byte[] raw = texture.ReadPixels();
        if (texture.Format is TextureFormat.Bgra8Unorm or TextureFormat.Bgra8UnormSrgb)
        {
            for (int i = 0; i + 3 < raw.Length; i += 4)
            {
                (raw[i], raw[i + 2]) = (raw[i + 2], raw[i]);
            }
        }

        return raw;
    }

    private uint EmitClipRect(ILibreVectorDrawSink sink, Rect rect, in Matrix4x4 transform)
    {
        if (IsIdentity2D(in transform))
        {
            sink.PushClipRect(rect.X, rect.Y, rect.Width, rect.Height);
            return 1u;
        }

        if (MathF.Abs(transform.M12) < 1e-6f && MathF.Abs(transform.M21) < 1e-6f)
        {
            float x0 = rect.X * transform.M11 + transform.M41;
            float y0 = rect.Y * transform.M22 + transform.M42;
            float x1 = (rect.X + rect.Width) * transform.M11 + transform.M41;
            float y1 = (rect.Y + rect.Height) * transform.M22 + transform.M42;
            float minX = MathF.Min(x0, x1);
            float minY = MathF.Min(y0, y1);
            sink.PushClipRect(minX, minY, MathF.Abs(x1 - x0), MathF.Abs(y1 - y0));
            return 1u;
        }

        _verbsScratch.Clear();
        _coordsScratch.Clear();
        float rx0 = rect.X;
        float ry0 = rect.Y;
        float rx1 = rect.X + rect.Width;
        float ry1 = rect.Y + rect.Height;
        _verbsScratch.Add(LibreVectorPathVerb.MoveTo);
        AppendTransformedPoint(rx0, ry0, in transform);
        _verbsScratch.Add(LibreVectorPathVerb.LineTo);
        AppendTransformedPoint(rx1, ry0, in transform);
        _verbsScratch.Add(LibreVectorPathVerb.LineTo);
        AppendTransformedPoint(rx1, ry1, in transform);
        _verbsScratch.Add(LibreVectorPathVerb.LineTo);
        AppendTransformedPoint(rx0, ry1, in transform);
        _verbsScratch.Add(LibreVectorPathVerb.Close);
        sink.PushClipPath(
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_verbsScratch),
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_coordsScratch),
            LibreVectorFillRule.NonZero);
        return 1u;
    }

    private void AppendTransformedPoint(float x, float y, in Matrix4x4 transform)
    {
        _coordsScratch.Add(x * transform.M11 + y * transform.M21 + transform.M41);
        _coordsScratch.Add(x * transform.M12 + y * transform.M22 + transform.M42);
    }

    private uint EmitClipGeometry(ILibreVectorDrawSink sink, PathGeometry path, in Matrix4x4 transform)
    {
        if (path.IsCombined && path.Op == (int)PathBooleanOperation.Intersect && path.PathA is not null && path.PathB is not null)
        {
            uint a = EmitClipGeometry(sink, path.PathA, in transform);
            uint b = EmitClipGeometry(sink, path.PathB, in transform);
            return a + b;
        }

        bool isIdentity = IsIdentity2D(in transform);
        if (TryExtractAxisAlignedRoundedRect(path, out float x, out float y, out float w, out float h, out float rx, out float ry)
            && (isIdentity || (MathF.Abs(transform.M12) < 1e-6f && MathF.Abs(transform.M21) < 1e-6f)))
        {
            if (!isIdentity)
            {
                float x0 = x * transform.M11 + transform.M41;
                float y0 = y * transform.M22 + transform.M42;
                float x1 = (x + w) * transform.M11 + transform.M41;
                float y1 = (y + h) * transform.M22 + transform.M42;
                x = MathF.Min(x0, x1);
                y = MathF.Min(y0, y1);
                w = MathF.Abs(x1 - x0);
                h = MathF.Abs(y1 - y0);
                rx *= MathF.Abs(transform.M11);
                ry *= MathF.Abs(transform.M22);
            }

            sink.PushClipRect(x, y, w, h, rx, ry);
            return 1u;
        }

        if (!PopulatePathBuffers(path))
        {
            return 0u;
        }

        if (!isIdentity)
        {
            for (int i = 0; i + 1 < _coordsScratch.Count; i += 2)
            {
                float px = _coordsScratch[i];
                float py = _coordsScratch[i + 1];
                _coordsScratch[i] = px * transform.M11 + py * transform.M21 + transform.M41;
                _coordsScratch[i + 1] = px * transform.M12 + py * transform.M22 + transform.M42;
            }
        }

        LibreVectorFillRule fillRule = path.FillRule == FillRule.EvenOdd
            ? LibreVectorFillRule.EvenOdd
            : LibreVectorFillRule.NonZero;
        sink.PushClipPath(
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_verbsScratch),
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_coordsScratch),
            fillRule);
        return 1u;
    }

    private bool PopulatePathBuffers(PathGeometry path)
    {
        _verbsScratch.Clear();
        _coordsScratch.Clear();

        if (path.IsCombined)
        {
            // For non-intersect combined paths, emit operand A's contours as a graceful fallback.
            if (path.PathA is not null)
            {
                return PopulatePathBuffers(path.PathA);
            }

            return false;
        }

        List<PathFigure> figures = path.Figures;
        for (int f = 0; f < figures.Count; f++)
        {
            PathFigure fig = figures[f];
            Vector2 current = fig.StartPoint;
            _verbsScratch.Add(LibreVectorPathVerb.MoveTo);
            _coordsScratch.Add(current.X);
            _coordsScratch.Add(current.Y);

            List<PathSegment> segs = fig.Segments;
            for (int s = 0; s < segs.Count; s++)
            {
                switch (segs[s])
                {
                    case LineSegment line:
                        _verbsScratch.Add(LibreVectorPathVerb.LineTo);
                        _coordsScratch.Add(line.Point.X);
                        _coordsScratch.Add(line.Point.Y);
                        current = line.Point;
                        break;

                    case QuadraticBezierSegment quad:
                        _verbsScratch.Add(LibreVectorPathVerb.QuadTo);
                        _coordsScratch.Add(quad.ControlPoint.X);
                        _coordsScratch.Add(quad.ControlPoint.Y);
                        _coordsScratch.Add(quad.Point.X);
                        _coordsScratch.Add(quad.Point.Y);
                        current = quad.Point;
                        break;

                    case CubicBezierSegment cubic:
                        _verbsScratch.Add(LibreVectorPathVerb.CubicTo);
                        _coordsScratch.Add(cubic.ControlPoint1.X);
                        _coordsScratch.Add(cubic.ControlPoint1.Y);
                        _coordsScratch.Add(cubic.ControlPoint2.X);
                        _coordsScratch.Add(cubic.ControlPoint2.Y);
                        _coordsScratch.Add(cubic.Point.X);
                        _coordsScratch.Add(cubic.Point.Y);
                        current = cubic.Point;
                        break;

                    case ArcSegment arc:
                        AppendSvgArcAsCubics(
                            current,
                            arc.Point,
                            arc.Size.X,
                            arc.Size.Y,
                            arc.RotationAngle,
                            arc.IsLargeArc,
                            arc.SweepDirection == SweepDirection.Clockwise);
                        current = arc.Point;
                        break;

                    case RationalQuadraticBezierSegment rquad:
                        _verbsScratch.Add(LibreVectorPathVerb.QuadTo);
                        _coordsScratch.Add(rquad.ControlPoint.X);
                        _coordsScratch.Add(rquad.ControlPoint.Y);
                        _coordsScratch.Add(rquad.Point.X);
                        _coordsScratch.Add(rquad.Point.Y);
                        current = rquad.Point;
                        break;

                    case RationalCubicBezierSegment rcubic:
                        _verbsScratch.Add(LibreVectorPathVerb.CubicTo);
                        _coordsScratch.Add(rcubic.ControlPoint1.X);
                        _coordsScratch.Add(rcubic.ControlPoint1.Y);
                        _coordsScratch.Add(rcubic.ControlPoint2.X);
                        _coordsScratch.Add(rcubic.ControlPoint2.Y);
                        _coordsScratch.Add(rcubic.Point.X);
                        _coordsScratch.Add(rcubic.Point.Y);
                        current = rcubic.Point;
                        break;
                }
            }

            if (fig.IsClosed)
            {
                _verbsScratch.Add(LibreVectorPathVerb.Close);
            }
        }

        return _verbsScratch.Count > 0;
    }

    private void AppendSvgArcAsCubics(
        Vector2 start,
        Vector2 end,
        float rxIn,
        float ryIn,
        float xAxisRotationDeg,
        bool isLargeArc,
        bool isClockwise)
    {
        if (Vector2.DistanceSquared(start, end) < 1e-8f)
        {
            return;
        }

        double rx = Math.Abs(rxIn);
        double ry = Math.Abs(ryIn);
        if (rx < 1e-6 || ry < 1e-6)
        {
            _verbsScratch.Add(LibreVectorPathVerb.LineTo);
            _coordsScratch.Add(end.X);
            _coordsScratch.Add(end.Y);
            return;
        }

        double phi = xAxisRotationDeg * Math.PI / 180.0;
        double cosPhi = Math.Cos(phi);
        double sinPhi = Math.Sin(phi);

        double dx2 = (start.X - end.X) * 0.5;
        double dy2 = (start.Y - end.Y) * 0.5;
        double x1p = cosPhi * dx2 + sinPhi * dy2;
        double y1p = -sinPhi * dx2 + cosPhi * dy2;

        double rxSq = rx * rx;
        double rySq = ry * ry;
        double x1pSq = x1p * x1p;
        double y1pSq = y1p * y1p;

        double radiiCheck = x1pSq / rxSq + y1pSq / rySq;
        if (radiiCheck > 1.0)
        {
            double scale = Math.Sqrt(radiiCheck);
            rx *= scale;
            ry *= scale;
            rxSq = rx * rx;
            rySq = ry * ry;
        }

        double num = Math.Max(0.0, rxSq * rySq - rxSq * y1pSq - rySq * x1pSq);
        double den = rxSq * y1pSq + rySq * x1pSq;
        double coef = den > 1e-12 ? Math.Sqrt(num / den) : 0.0;
        if (isLargeArc == isClockwise)
        {
            coef = -coef;
        }

        double cxp = coef * (rx * y1p / ry);
        double cyp = coef * -(ry * x1p / rx);

        double cx = cosPhi * cxp - sinPhi * cyp + (start.X + end.X) * 0.5;
        double cy = sinPhi * cxp + cosPhi * cyp + (start.Y + end.Y) * 0.5;

        double ux = (x1p - cxp) / rx;
        double uy = (y1p - cyp) / ry;
        double vx = (-x1p - cxp) / rx;
        double vy = (-y1p - cyp) / ry;

        double startAngle = Math.Atan2(uy, ux);
        double deltaAngle = Math.Atan2(ux * vy - uy * vx, ux * vx + uy * vy);
        if (!isClockwise && deltaAngle > 0.0)
        {
            deltaAngle -= 2.0 * Math.PI;
        }
        else if (isClockwise && deltaAngle < 0.0)
        {
            deltaAngle += 2.0 * Math.PI;
        }

        int segmentCount = Math.Max(1, (int)Math.Ceiling(Math.Abs(deltaAngle) / (Math.PI * 0.5)));
        double segAngle = deltaAngle / segmentCount;
        double alpha = (4.0 / 3.0) * Math.Tan(segAngle * 0.25);

        double curAngle = startAngle;
        for (int i = 0; i < segmentCount; i++)
        {
            double nextAngle = curAngle + segAngle;
            double cos1 = Math.Cos(curAngle);
            double sin1 = Math.Sin(curAngle);
            double cos2 = Math.Cos(nextAngle);
            double sin2 = Math.Sin(nextAngle);

            double p1x = cos1 - alpha * sin1;
            double p1y = sin1 + alpha * cos1;
            double p2x = cos2 + alpha * sin2;
            double p2y = sin2 - alpha * cos2;

            float cp1x = (float)(cx + cosPhi * rx * p1x - sinPhi * ry * p1y);
            float cp1y = (float)(cy + sinPhi * rx * p1x + cosPhi * ry * p1y);
            float cp2x = (float)(cx + cosPhi * rx * p2x - sinPhi * ry * p2y);
            float cp2y = (float)(cy + sinPhi * rx * p2x + cosPhi * ry * p2y);
            float ex = i == segmentCount - 1 ? end.X : (float)(cx + cosPhi * rx * cos2 - sinPhi * ry * sin2);
            float ey = i == segmentCount - 1 ? end.Y : (float)(cy + sinPhi * rx * cos2 + cosPhi * ry * sin2);

            _verbsScratch.Add(LibreVectorPathVerb.CubicTo);
            _coordsScratch.Add(cp1x);
            _coordsScratch.Add(cp1y);
            _coordsScratch.Add(cp2x);
            _coordsScratch.Add(cp2y);
            _coordsScratch.Add(ex);
            _coordsScratch.Add(ey);

            curAngle = nextAngle;
        }
    }

    /// <summary>
    /// Fast-path detector recognizing axis-aligned rectangles and rounded rectangles built via
    /// <c>GraphicsPath</c> (4 lines OR 4 clockwise 90° corner arcs + straight edges), allowing
    /// FerroUI's analytical GPU rounded-rect primitive with zero <c>CreatePathGeometry</c> P/Invokes.
    /// </summary>
    private static bool TryExtractAxisAlignedRoundedRect(
        PathGeometry path,
        out float x,
        out float y,
        out float width,
        out float height,
        out float rx,
        out float ry)
    {
        x = y = width = height = rx = ry = 0f;
        if (path.IsCombined || path.Figures.Count != 1)
        {
            return false;
        }

        PathFigure fig = path.Figures[0];
        if (!fig.IsClosed)
        {
            return false;
        }

        List<PathSegment> segs = fig.Segments;
        const float Eps = 0.02f;

        // Case 0: Axis-aligned ellipse created via AddEllipse (2 180-degree ArcSegments with equal radii).
        if (segs.Count == 2 && segs[0] is ArcSegment ea0 && segs[1] is ArcSegment ea1)
        {
            if (MathF.Abs(ea0.RotationAngle) <= Eps && MathF.Abs(ea1.RotationAngle) <= Eps)
            {
                float erx = MathF.Abs(ea0.Size.X);
                float ery = MathF.Abs(ea0.Size.Y);
                if (erx > Eps && ery > Eps
                    && MathF.Abs(MathF.Abs(ea1.Size.X) - erx) <= 0.1f
                    && MathF.Abs(MathF.Abs(ea1.Size.Y) - ery) <= 0.1f)
                {
                    Vector2 p0 = fig.StartPoint;
                    Vector2 p1 = ea0.Point;
                    Vector2 p2 = ea1.Point;
                    if (MathF.Abs(p2.X - p0.X) <= 0.15f && MathF.Abs(p2.Y - p0.Y) <= 0.15f)
                    {
                        bool horizSplit = MathF.Abs(p1.Y - p0.Y) <= 0.15f && MathF.Abs(MathF.Abs(p1.X - p0.X) - (2f * erx)) <= 0.2f;
                        bool vertSplit = MathF.Abs(p1.X - p0.X) <= 0.15f && MathF.Abs(MathF.Abs(p1.Y - p0.Y) - (2f * ery)) <= 0.2f;
                        if (horizSplit || vertSplit)
                        {
                            float cx = (p0.X + p1.X) * 0.5f;
                            float cy = (p0.Y + p1.Y) * 0.5f;
                            x = cx - erx;
                            y = cy - ery;
                            width = erx * 2f;
                            height = ery * 2f;
                            rx = erx;
                            ry = ery;
                            return true;
                        }
                    }
                }
            }
        }

        // Case 1: Axis-aligned rectangle (3 or 4 LineSegments).
        if (segs.Count is 3 or 4)
        {
            Vector2 p0 = fig.StartPoint;
            float minX = p0.X, maxX = p0.X, minY = p0.Y, maxY = p0.Y;
            Vector2 prev = p0;
            for (int i = 0; i < segs.Count; i++)
            {
                if (segs[i] is not LineSegment ls)
                {
                    goto CheckRoundedRect;
                }

                Vector2 pt = ls.Point;
                bool horiz = MathF.Abs(pt.Y - prev.Y) <= Eps;
                bool vert = MathF.Abs(pt.X - prev.X) <= Eps;
                if (!horiz && !vert)
                {
                    return false;
                }

                minX = MathF.Min(minX, pt.X);
                maxX = MathF.Max(maxX, pt.X);
                minY = MathF.Min(minY, pt.Y);
                maxY = MathF.Max(maxY, pt.Y);
                prev = pt;
            }

            // Closing segment back to p0 must also be axis-aligned.
            if (MathF.Abs(p0.X - prev.X) > Eps && MathF.Abs(p0.Y - prev.Y) > Eps)
            {
                return false;
            }

            x = minX;
            y = minY;
            width = maxX - minX;
            height = maxY - minY;
            return width > 0f && height > 0f;
        }

    CheckRoundedRect:
        // Case 2: Standard AddArc(180,90) + AddArc(270,90) + AddArc(0,90) + AddArc(90,90) + CloseFigure (7 or 8 segments).
        if (segs.Count is 7 or 8)
        {
            int arcCount = 0;
            float commonRx = -1f;
            float commonRy = -1f;
            Vector2 prev = fig.StartPoint;
            float minX = prev.X, maxX = prev.X, minY = prev.Y, maxY = prev.Y;

            for (int i = 0; i < segs.Count; i++)
            {
                if (segs[i] is ArcSegment arc)
                {
                    if (arc.IsLargeArc || arc.SweepDirection != SweepDirection.Clockwise || MathF.Abs(arc.RotationAngle) > Eps)
                    {
                        return false;
                    }

                    float arx = MathF.Abs(arc.Size.X);
                    float ary = MathF.Abs(arc.Size.Y);
                    if (arx <= Eps || ary <= Eps)
                    {
                        return false;
                    }

                    if (commonRx < 0f)
                    {
                        commonRx = arx;
                        commonRy = ary;
                    }
                    else if (MathF.Abs(arx - commonRx) > 0.1f || MathF.Abs(ary - commonRy) > 0.1f)
                    {
                        return false;
                    }

                    // Quarter arc spans exactly +/-rx in X and +/-ry in Y.
                    if (MathF.Abs(MathF.Abs(arc.Point.X - prev.X) - arx) > 0.15f
                        || MathF.Abs(MathF.Abs(arc.Point.Y - prev.Y) - ary) > 0.15f)
                    {
                        return false;
                    }

                    arcCount++;
                    prev = arc.Point;
                    minX = MathF.Min(minX, prev.X);
                    maxX = MathF.Max(maxX, prev.X);
                    minY = MathF.Min(minY, prev.Y);
                    maxY = MathF.Max(maxY, prev.Y);
                }
                else if (segs[i] is LineSegment ls)
                {
                    Vector2 pt = ls.Point;
                    if (MathF.Abs(pt.Y - prev.Y) > Eps && MathF.Abs(pt.X - prev.X) > Eps)
                    {
                        return false;
                    }

                    prev = pt;
                    minX = MathF.Min(minX, prev.X);
                    maxX = MathF.Max(maxX, prev.X);
                    minY = MathF.Min(minY, prev.Y);
                    maxY = MathF.Max(maxY, prev.Y);
                }
                else
                {
                    return false;
                }
            }

            if (arcCount == 4 && commonRx > 0f && commonRy > 0f)
            {
                x = minX;
                y = minY;
                width = maxX - minX;
                height = maxY - minY;
                rx = MathF.Min(commonRx, width * 0.5f);
                ry = MathF.Min(commonRy, height * 0.5f);
                return width > 0f && height > 0f;
            }
        }

        return false;
    }

    private bool PopulateGradientStops(GradientStop[]? stops, float opacity)
    {
        _stopsScratch.Clear();
        if (stops is null || stops.Length == 0)
        {
            return false;
        }

        float op = Math.Clamp(opacity, 0f, 1f);
        for (int i = 0; i < stops.Length; i++)
        {
            Vector4 c = stops[i].Color;
            c.W *= op;
            _stopsScratch.Add(new LibreVectorGradientStop(stops[i].Offset, PackColorRgba8(c)));
        }

        return _stopsScratch.Count > 0;
    }

    private void PopulateDashes(ProGPU.Vector.Pen? pen)
    {
        _dashesScratch.Clear();
        if (pen?.DashArray is { Length: > 0 } dashes)
        {
            for (int i = 0; i < dashes.Length; i++)
            {
                _dashesScratch.Add((float)dashes[i]);
            }
        }
    }

    private static void TransformGradientPoint(Vector2 pt, Matrix4x4 transform, out float x, out float y)
    {
        if (IsIdentity2D(in transform))
        {
            x = pt.X;
            y = pt.Y;
            return;
        }

        Vector2 t = Vector2.Transform(pt, transform);
        x = t.X;
        y = t.Y;
    }

    private static bool PushIfNonIdentityTransform(ILibreVectorDrawSink sink, in Matrix4x4 transform)
    {
        if (IsIdentity2D(in transform))
        {
            return false;
        }

        sink.PushTransform(
            transform.M11,
            transform.M12,
            transform.M21,
            transform.M22,
            transform.M41,
            transform.M42);
        return true;
    }

    private static bool IsIdentity2D(in Matrix4x4 m)
    {
        // Note: default(Matrix4x4) has M11==0 && M22==0 which DrawingContext uses to mean "no transform".
        if (m.M11 == 0f && m.M12 == 0f && m.M21 == 0f && m.M22 == 0f && m.M41 == 0f && m.M42 == 0f)
        {
            return true;
        }

        return MathF.Abs(m.M11 - 1f) < 1e-6f
            && MathF.Abs(m.M12) < 1e-6f
            && MathF.Abs(m.M21) < 1e-6f
            && MathF.Abs(m.M22 - 1f) < 1e-6f
            && MathF.Abs(m.M41) < 1e-6f
            && MathF.Abs(m.M42) < 1e-6f;
    }

    private static uint ExtractSolidColorRgba(ProGPU.Vector.Brush? brush)
    {
        if (brush is SolidColorBrush scb)
        {
            Vector4 c = scb.Color;
            c.W *= Math.Clamp(scb.Opacity, 0f, 1f);
            return PackColorRgba8(c);
        }

        return 0u;
    }

    private static uint ExtractTextColorRgba(ProGPU.Vector.Brush? brush)
    {
        if (brush is SolidColorBrush scb)
        {
            Vector4 c = scb.Color;
            c.W *= Math.Clamp(scb.Opacity, 0f, 1f);
            return PackColorRgba8(c);
        }

        if (brush is LinearGradientBrush lgb && lgb.Stops is { Length: > 0 })
        {
            Vector4 c = lgb.Stops[lgb.Stops.Length / 2].Color;
            c.W *= Math.Clamp(lgb.Opacity, 0f, 1f);
            return PackColorRgba8(c);
        }

        if (brush is RadialGradientBrush rgb && rgb.Stops is { Length: > 0 })
        {
            Vector4 c = rgb.Stops[0].Color;
            c.W *= Math.Clamp(rgb.Opacity, 0f, 1f);
            return PackColorRgba8(c);
        }

        return 0u;
    }

    private static uint ExtractPenStroke(
        ProGPU.Vector.Pen? pen,
        out float strokeWidth,
        out LibreVectorLineCap cap,
        out LibreVectorLineJoin join,
        out float miterLimit,
        out float dashOffset)
    {
        if (pen is null)
        {
            strokeWidth = 0f;
            cap = LibreVectorLineCap.Flat;
            join = LibreVectorLineJoin.Miter;
            miterLimit = 10f;
            dashOffset = 0f;
            return 0u;
        }

        strokeWidth = pen.IsHairline ? 1f : pen.Thickness;
        if (strokeWidth <= 0f)
        {
            cap = LibreVectorLineCap.Flat;
            join = LibreVectorLineJoin.Miter;
            miterLimit = 10f;
            dashOffset = 0f;
            return 0u;
        }

        cap = MapLineCap(pen.StartLineCap);
        join = MapLineJoin(pen.LineJoin);
        miterLimit = pen.MiterLimit;
        dashOffset = (float)pen.DashOffset;
        return ExtractTextColorRgba(pen.Brush);
    }

    private static uint PackColorRgba8(Vector4 c)
    {
        uint r = (uint)Math.Clamp((int)MathF.Round(c.X * 255f), 0, 255);
        uint g = (uint)Math.Clamp((int)MathF.Round(c.Y * 255f), 0, 255);
        uint b = (uint)Math.Clamp((int)MathF.Round(c.Z * 255f), 0, 255);
        uint a = (uint)Math.Clamp((int)MathF.Round(c.W * 255f), 0, 255);
        if (a == 0u)
        {
            return 0u;
        }

        return (r << 24) | (g << 16) | (b << 8) | a;
    }

    private static LibreVectorLineCap MapLineCap(PenLineCap cap) => cap switch
    {
        PenLineCap.Round => LibreVectorLineCap.Round,
        PenLineCap.Square => LibreVectorLineCap.Square,
        _ => LibreVectorLineCap.Flat,
    };

    private static LibreVectorLineJoin MapLineJoin(PenLineJoin join) => join switch
    {
        PenLineJoin.Bevel => LibreVectorLineJoin.Bevel,
        PenLineJoin.Round => LibreVectorLineJoin.Round,
        _ => LibreVectorLineJoin.Miter,
    };

    private static LibreVectorGradientSpread MapSpread(GradientSpreadMethod spread) => spread switch
    {
        GradientSpreadMethod.Reflect => LibreVectorGradientSpread.Reflect,
        GradientSpreadMethod.Repeat => LibreVectorGradientSpread.Repeat,
        _ => LibreVectorGradientSpread.Pad,
    };

    private static uint MapBlendMode(GpuBlendMode mode) => mode switch
    {
        GpuBlendMode.SrcOver => 1u,
        GpuBlendMode.Src => 2u,
        GpuBlendMode.Clear => 2u,
        GpuBlendMode.Dst => 3u,
        GpuBlendMode.DstOver => 4u,
        GpuBlendMode.SrcIn => 5u,
        GpuBlendMode.DstIn => 6u,
        GpuBlendMode.SrcOut => 7u,
        GpuBlendMode.DstOut => 8u,
        GpuBlendMode.SrcAtop => 9u,
        GpuBlendMode.DstAtop => 10u,
        GpuBlendMode.Xor => 11u,
        GpuBlendMode.Plus => 12u,
        GpuBlendMode.Screen => 13u,
        GpuBlendMode.Overlay => 14u,
        GpuBlendMode.Darken => 15u,
        GpuBlendMode.Lighten => 16u,
        GpuBlendMode.ColorDodge => 17u,
        GpuBlendMode.ColorBurn => 18u,
        GpuBlendMode.HardLight => 19u,
        GpuBlendMode.SoftLight => 20u,
        GpuBlendMode.Difference => 21u,
        GpuBlendMode.Exclusion => 22u,
        GpuBlendMode.Multiply => 23u,
        GpuBlendMode.Hue => 24u,
        GpuBlendMode.Saturation => 25u,
        GpuBlendMode.Color => 26u,
        GpuBlendMode.Luminosity => 27u,
        _ => 1u,
    };
}
#endif
