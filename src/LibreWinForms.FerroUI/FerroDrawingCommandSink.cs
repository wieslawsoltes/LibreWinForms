// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FerroUI.Host.Interop;
using LibreWinForms.Drawing.Abstractions;

namespace LibreWinForms.FerroUI;

/// <summary>
/// High-performance <see cref="ILibreDrawingCommandSink"/> that encodes all 19+ portable 2D drawing
/// operations directly into a pooled <see cref="FerroSceneWriter"/> (<c>'FHS1'</c> ring buffer) with
/// zero per-draw P/Invoke overhead.
/// </summary>
public sealed class FerroDrawingCommandSink : ILibreDrawingCommandSink
{
    private readonly FerroSceneWriter _writer;
    private readonly bool _ownsWriter;
    private readonly FerroCompositor? _compositor;
    private readonly FerroRenderTarget? _target;
    private int _clipDepth;
    private int _geometryClipDepth;
    private int _transformDepth;
    private int _opacityDepth;
    private int _blendModeDepth;
    private int _commandsEncoded;
    private bool _disposed;

    public FerroDrawingCommandSink(int initialCapacity = 16 * 1024)
        : this(new FerroSceneWriter(initialCapacity), ownsWriter: true, compositor: null, target: null)
    {
    }

    public FerroDrawingCommandSink(
        FerroSceneWriter writer,
        bool ownsWriter = false,
        FerroCompositor? compositor = null,
        FerroRenderTarget? target = null)
    {
        _writer = writer ?? throw new ArgumentNullException(nameof(writer));
        _ownsWriter = ownsWriter;
        _compositor = compositor;
        _target = target;
    }

    /// <summary>Underlying pooled <c>'FHS1'</c> scene command ring writer.</summary>
    public FerroSceneWriter Writer => _writer;

    public int CommandCount => _commandsEncoded;

    /// <summary>Returns the complete encoded <c>'FHS1'</c> ring bytes (including 16-byte header).</summary>
    public ReadOnlySpan<byte> GetWrittenRingSpan()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _writer.GetWrittenSpan();
    }

    public void Reset()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _writer.Reset();
        _clipDepth = 0;
        _geometryClipDepth = 0;
        _transformDepth = 0;
        _opacityDepth = 0;
        _blendModeDepth = 0;
        _commandsEncoded = 0;
    }

    public void Clear(LibreDrawingColor color)
    {
        ThrowIfDisposed();
        _writer.DrawClear(color.ToRgba8());
        _commandsEncoded++;
    }

    public void DrawRectangle(
        LibreDrawingRectF rect,
        LibreDrawingColor? fillColor,
        LibreDrawingPen? pen,
        float radiusX = 0f,
        float radiusY = 0f)
    {
        ThrowIfDisposed();
        uint fill = fillColor?.ToRgba8() ?? 0u;
        uint stroke = pen?.Color.ToRgba8() ?? 0u;
        float strokeWidth = pen?.Width ?? 0f;
        if (fill == 0u && (stroke == 0u || strokeWidth <= 0f))
        {
            return;
        }

        _writer.DrawRect(rect.X, rect.Y, rect.Width, rect.Height, radiusX, radiusY, fill, stroke, strokeWidth);
        _commandsEncoded++;
    }

    public void DrawLinearGradientRectangle(
        LibreDrawingRectF rect,
        LibreDrawingPointF start,
        LibreDrawingPointF end,
        ReadOnlySpan<LibreDrawingGradientStop> stops,
        float radiusX = 0f,
        float radiusY = 0f)
    {
        ThrowIfDisposed();
        if (stops.IsEmpty)
        {
            return;
        }

        FerroHostGradientStop[]? rented = null;
        Span<FerroHostGradientStop> buffer = stops.Length <= 16
            ? stackalloc FerroHostGradientStop[stops.Length]
            : (rented = ArrayPool<FerroHostGradientStop>.Shared.Rent(stops.Length)).AsSpan(0, stops.Length);
        try
        {
            for (int i = 0; i < stops.Length; i++)
            {
                buffer[i] = new FerroHostGradientStop(stops[i].Offset, stops[i].Color.ToRgba8());
            }

            _writer.DrawLinearGradientRect(
                rect.X,
                rect.Y,
                rect.Width,
                rect.Height,
                radiusX,
                radiusY,
                start.X,
                start.Y,
                end.X,
                end.Y,
                buffer);
            _commandsEncoded++;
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
        LibreDrawingColor? fillColor,
        LibreDrawingPen? pen)
    {
        ThrowIfDisposed();
        uint fill = fillColor?.ToRgba8() ?? 0u;
        uint stroke = pen?.Color.ToRgba8() ?? 0u;
        float strokeWidth = pen?.Width ?? 0f;
        if (fill == 0u && (stroke == 0u || strokeWidth <= 0f))
        {
            return;
        }

        _writer.DrawEllipse(centerX, centerY, radiusX, radiusY, fill, stroke, strokeWidth);
        _commandsEncoded++;
    }

    public void DrawLine(float x1, float y1, float x2, float y2, LibreDrawingPen pen)
    {
        ThrowIfDisposed();
        uint stroke = pen.Color.ToRgba8();
        if (stroke == 0u || pen.Width <= 0f)
        {
            return;
        }

        _writer.DrawLine(x1, y1, x2, y2, stroke, pen.Width, ToFerroLineCap(pen.LineCap));
        _commandsEncoded++;
    }

    public void DrawPath(
        ILibreDrawingGeometry geometry,
        LibreDrawingColor? fillColor,
        LibreDrawingPen? pen)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(geometry);
        if (geometry.NativeHandle == FerroHostConstants.HandleNull)
        {
            throw new ArgumentException("Geometry does not carry a valid FerroUI native handle.", nameof(geometry));
        }

        uint fill = fillColor?.ToRgba8() ?? 0u;
        uint stroke = pen?.Color.ToRgba8() ?? 0u;
        float strokeWidth = pen?.Width ?? 0f;
        if (fill == 0u && (stroke == 0u || strokeWidth <= 0f))
        {
            return;
        }

        _writer.DrawGeometry(geometry.NativeHandle, fill, stroke, strokeWidth);
        _commandsEncoded++;
    }

    public void DrawBitmap(
        ILibreDrawingBitmap bitmap,
        LibreDrawingRectF sourceRect,
        LibreDrawingRectF destinationRect,
        float opacity = 1f)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(bitmap);
        if (bitmap.NativeHandle == FerroHostConstants.HandleNull)
        {
            throw new ArgumentException("Bitmap does not carry a valid FerroUI native handle.", nameof(bitmap));
        }

        _writer.DrawBitmap(
            bitmap.NativeHandle,
            sourceRect.X,
            sourceRect.Y,
            sourceRect.Width,
            sourceRect.Height,
            destinationRect.X,
            destinationRect.Y,
            destinationRect.Width,
            destinationRect.Height,
            Math.Clamp(opacity, 0f, 1f));
        _commandsEncoded++;
    }

    public void DrawBitmapWithEffect(
        ILibreDrawingBitmap bitmap,
        LibreDrawingRectF sourceRect,
        LibreDrawingRectF destinationRect,
        in LibreDrawingImageEffect effect,
        float opacity = 1f)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(bitmap);
        if (bitmap.NativeHandle == FerroHostConstants.HandleNull)
        {
            throw new ArgumentException("Bitmap does not carry a valid FerroUI native handle.", nameof(bitmap));
        }

        float effectiveOpacity = Math.Clamp(opacity, 0f, 1f);
        if (effect.Kind == LibreDrawingImageEffectKind.Tint && !effect.TintColor.IsTransparent)
        {
            _writer.DrawBitmap(
                bitmap.NativeHandle,
                sourceRect.X,
                sourceRect.Y,
                sourceRect.Width,
                sourceRect.Height,
                destinationRect.X,
                destinationRect.Y,
                destinationRect.Width,
                destinationRect.Height,
                effectiveOpacity);
            _writer.PushBlendMode(FerroHostBlendMode.SourceAtop);
            _writer.DrawRect(
                destinationRect.X,
                destinationRect.Y,
                destinationRect.Width,
                destinationRect.Height,
                0f,
                0f,
                effect.TintColor.ToRgba8(),
                0u,
                0f);
            _writer.Pop(1u);
            _commandsEncoded += 4;
            return;
        }

        _writer.DrawBitmap(
            bitmap.NativeHandle,
            sourceRect.X,
            sourceRect.Y,
            sourceRect.Width,
            sourceRect.Height,
            destinationRect.X,
            destinationRect.Y,
            destinationRect.Width,
            destinationRect.Height,
            effectiveOpacity);
        _commandsEncoded++;
    }

    public void DrawText(
        ReadOnlySpan<char> text,
        in LibreDrawingFontSpec font,
        float x,
        float y,
        LibreDrawingColor color,
        float maxWidth = 0f)
    {
        ThrowIfDisposed();
        if (text.IsEmpty)
        {
            return;
        }

        _writer.DrawText(
            x,
            y,
            text,
            font.FontSize,
            color.ToRgba8(),
            maxWidth,
            font.FamilyName.AsSpan(),
            font.Weight,
            (uint)font.Slant);
        _commandsEncoded++;
    }

    public void DrawGlyphRun(
        ILibreDrawingGlyphRun glyphRun,
        float x,
        float y,
        LibreDrawingColor color)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(glyphRun);
        if (glyphRun.NativeHandle == FerroHostConstants.HandleNull)
        {
            throw new ArgumentException("Glyph run does not carry a valid FerroUI native handle.", nameof(glyphRun));
        }

        _writer.DrawGlyphRun(glyphRun.NativeHandle, x, y, color.ToRgba8());
        _commandsEncoded++;
    }

    public void DrawHintedGlyphs(
        ILibreDrawingGeometry glyphGeometry,
        LibreDrawingPointF origin,
        LibreDrawingRectF inkBounds,
        LibreDrawingColor color)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(glyphGeometry);
        if (glyphGeometry.NativeHandle == FerroHostConstants.HandleNull)
        {
            throw new ArgumentException("Glyph geometry does not carry a valid FerroUI native handle.", nameof(glyphGeometry));
        }

        bool translate = origin.X != 0f || origin.Y != 0f;
        if (translate)
        {
            _writer.PushTransform(1f, 0f, 0f, 1f, origin.X, origin.Y);
            _commandsEncoded++;
        }

        _writer.DrawGeometry(glyphGeometry.NativeHandle, color.ToRgba8(), 0u, 0f);
        _commandsEncoded++;

        if (translate)
        {
            _writer.Pop(1u);
            _commandsEncoded++;
        }
    }

    public void DrawVertexMesh(
        ReadOnlySpan<LibreDrawingVertex> vertices,
        ReadOnlySpan<uint> indices)
    {
        ThrowIfDisposed();
        if (vertices.IsEmpty || indices.Length < 3)
        {
            return;
        }

        // Fast bounded quad/triangle-edge lowering onto 'FHS1' primitives without per-vertex P/Invoke.
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            uint i0 = indices[i];
            uint i1 = indices[i + 1];
            uint i2 = indices[i + 2];
            if (i0 >= (uint)vertices.Length || i1 >= (uint)vertices.Length || i2 >= (uint)vertices.Length)
            {
                continue;
            }

            LibreDrawingVertex v0 = vertices[(int)i0];
            LibreDrawingVertex v1 = vertices[(int)i1];
            LibreDrawingVertex v2 = vertices[(int)i2];

            float minX = MathF.Min(v0.X, MathF.Min(v1.X, v2.X));
            float minY = MathF.Min(v0.Y, MathF.Min(v1.Y, v2.Y));
            float maxX = MathF.Max(v0.X, MathF.Max(v1.X, v2.X));
            float maxY = MathF.Max(v0.Y, MathF.Max(v1.Y, v2.Y));

            byte r = (byte)((v0.Color.R + v1.Color.R + v2.Color.R) / 3);
            byte g = (byte)((v0.Color.G + v1.Color.G + v2.Color.G) / 3);
            byte b = (byte)((v0.Color.B + v1.Color.B + v2.Color.B) / 3);
            byte a = (byte)((v0.Color.A + v1.Color.A + v2.Color.A) / 3);
            uint rgba = FerroHostColor.FromRgba(r, g, b, a);
            if (rgba != 0u && maxX > minX && maxY > minY)
            {
                _writer.DrawRect(minX, minY, maxX - minX, maxY - minY, 0f, 0f, rgba, 0u, 0f);
                _commandsEncoded++;
            }
        }
    }

    public void DrawUiQuads(ReadOnlySpan<LibreDrawingUiQuad> quads)
    {
        ThrowIfDisposed();
        if (quads.IsEmpty)
        {
            return;
        }

        // LibreDrawingUiQuad and FerroHostUiQuad are bit-for-bit identical 120-byte sequential structs.
        if (Unsafe.SizeOf<LibreDrawingUiQuad>() == Unsafe.SizeOf<FerroHostUiQuad>())
        {
            ReadOnlySpan<FerroHostUiQuad> reinterpreted = MemoryMarshal.Cast<LibreDrawingUiQuad, FerroHostUiQuad>(quads);
            _writer.DrawUiQuads(reinterpreted);
            _commandsEncoded++;
            return;
        }

        FerroHostUiQuad[] rented = ArrayPool<FerroHostUiQuad>.Shared.Rent(quads.Length);
        try
        {
            for (int i = 0; i < quads.Length; i++)
            {
                ref readonly LibreDrawingUiQuad src = ref quads[i];
                rented[i] = new FerroHostUiQuad
                {
                    BoundsX = src.BoundsX,
                    BoundsY = src.BoundsY,
                    BoundsWidth = src.BoundsWidth,
                    BoundsHeight = src.BoundsHeight,
                    RadiusTopLeft = src.RadiusTopLeft,
                    RadiusTopRight = src.RadiusTopRight,
                    RadiusBottomRight = src.RadiusBottomRight,
                    RadiusBottomLeft = src.RadiusBottomLeft,
                    FillR = src.FillR,
                    FillG = src.FillG,
                    FillB = src.FillB,
                    FillA = src.FillA,
                    BorderR = src.BorderR,
                    BorderG = src.BorderG,
                    BorderB = src.BorderB,
                    BorderA = src.BorderA,
                    ClipX = src.ClipX,
                    ClipY = src.ClipY,
                    ClipWidth = src.ClipWidth,
                    ClipHeight = src.ClipHeight,
                    M11 = src.M11,
                    M12 = src.M12,
                    M21 = src.M21,
                    M22 = src.M22,
                    M31 = src.M31,
                    M32 = src.M32,
                    BorderWidth = src.BorderWidth,
                    Opacity = src.Opacity,
                    DrawOrder = src.DrawOrder,
                    Flags = (FerroHostUiQuadFlags)src.Flags,
                };
            }

            _writer.DrawUiQuads(rented.AsSpan(0, quads.Length));
            _commandsEncoded++;
        }
        finally
        {
            ArrayPool<FerroHostUiQuad>.Shared.Return(rented);
        }
    }

    public void PushClip(LibreDrawingRectF rect, float radiusX = 0f, float radiusY = 0f)
    {
        ThrowIfDisposed();
        _writer.PushClipRect(rect.X, rect.Y, rect.Width, rect.Height, radiusX, radiusY);
        _clipDepth++;
        _commandsEncoded++;
    }

    public void PopClip()
    {
        ThrowIfDisposed();
        if (_clipDepth <= 0)
        {
            throw new InvalidOperationException("Cannot pop clip: clip stack is empty.");
        }

        _clipDepth--;
        _writer.Pop(1u);
        _commandsEncoded++;
    }

    public void PushGeometryClip(ILibreDrawingGeometry geometry)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(geometry);
        if (geometry.NativeHandle == FerroHostConstants.HandleNull)
        {
            throw new ArgumentException("Geometry does not carry a valid FerroUI native handle.", nameof(geometry));
        }

        _writer.PushClipGeometry(geometry.NativeHandle);
        _geometryClipDepth++;
        _commandsEncoded++;
    }

    public void PopGeometryClip()
    {
        ThrowIfDisposed();
        if (_geometryClipDepth <= 0)
        {
            throw new InvalidOperationException("Cannot pop geometry clip: geometry clip stack is empty.");
        }

        _geometryClipDepth--;
        _writer.Pop(1u);
        _commandsEncoded++;
    }

    public void PushTransform(in LibreDrawingMatrix3x2 transform)
    {
        ThrowIfDisposed();
        _writer.PushTransform(
            transform.M11,
            transform.M12,
            transform.M21,
            transform.M22,
            transform.M31,
            transform.M32);
        _transformDepth++;
        _commandsEncoded++;
    }

    public void PopTransform()
    {
        ThrowIfDisposed();
        if (_transformDepth <= 0)
        {
            throw new InvalidOperationException("Cannot pop transform: transform stack is empty.");
        }

        _transformDepth--;
        _writer.Pop(1u);
        _commandsEncoded++;
    }

    public void PushOpacity(float opacity)
    {
        ThrowIfDisposed();
        _writer.PushOpacity(Math.Clamp(opacity, 0f, 1f));
        _opacityDepth++;
        _commandsEncoded++;
    }

    public void PopOpacity()
    {
        ThrowIfDisposed();
        if (_opacityDepth <= 0)
        {
            throw new InvalidOperationException("Cannot pop opacity: opacity stack is empty.");
        }

        _opacityDepth--;
        _writer.Pop(1u);
        _commandsEncoded++;
    }

    public void PushBlendMode(LibreDrawingBlendMode blendMode)
    {
        ThrowIfDisposed();
        _writer.PushBlendMode(ToFerroBlendMode(blendMode));
        _blendModeDepth++;
        _commandsEncoded++;
    }

    public void PopBlendMode()
    {
        ThrowIfDisposed();
        if (_blendModeDepth <= 0)
        {
            throw new InvalidOperationException("Cannot pop blend mode: blend mode stack is empty.");
        }

        _blendModeDepth--;
        _writer.Pop(1u);
        _commandsEncoded++;
    }

    public void Flush()
    {
        ThrowIfDisposed();
        if (_compositor is not null && _target is not null && _writer.CommandCount > 0)
        {
            _writer.Flush(_compositor, _target);
            _commandsEncoded = 0;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsWriter)
        {
            _writer.Dispose();
        }
    }

    internal static FerroHostLineCap ToFerroLineCap(LibreDrawingLineCap cap) => cap switch
    {
        LibreDrawingLineCap.Round => FerroHostLineCap.Round,
        LibreDrawingLineCap.Square => FerroHostLineCap.Square,
        _ => FerroHostLineCap.Flat,
    };

    internal static FerroHostBlendMode ToFerroBlendMode(LibreDrawingBlendMode mode)
        => (FerroHostBlendMode)(uint)mode;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
