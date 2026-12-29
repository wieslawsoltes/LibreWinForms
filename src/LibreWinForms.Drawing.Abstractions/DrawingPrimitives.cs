// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace LibreWinForms.Drawing.Abstractions;

/// <summary>An immutable RGBA8 color value with explicit channel access and packed conversions.</summary>
public readonly record struct LibreDrawingColor(byte R, byte G, byte B, byte A = 255)
{
    public static LibreDrawingColor Transparent => new(0, 0, 0, 0);

    public static LibreDrawingColor Black => new(0, 0, 0, 255);

    public static LibreDrawingColor White => new(255, 255, 255, 255);

    public bool IsTransparent => A == 0;

    /// <summary>Packs this color into <c>0xRRGGBBAA</c> layout (matching FerroUI Host C ABI).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint ToRgba8() => ((uint)R << 24) | ((uint)G << 16) | ((uint)B << 8) | A;

    /// <summary>Packs this color into <c>0xAARRGGBB</c> layout (matching System.Drawing.Color.ToArgb).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ToArgb() => unchecked((int)(((uint)A << 24) | ((uint)R << 16) | ((uint)G << 8) | B));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static LibreDrawingColor FromRgba8(uint rgba8)
        => new(
            (byte)((rgba8 >> 24) & 0xFFu),
            (byte)((rgba8 >> 16) & 0xFFu),
            (byte)((rgba8 >> 8) & 0xFFu),
            (byte)(rgba8 & 0xFFu));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static LibreDrawingColor FromArgb(int argb)
    {
        uint u = unchecked((uint)argb);
        return new(
            (byte)((u >> 16) & 0xFFu),
            (byte)((u >> 8) & 0xFFu),
            (byte)(u & 0xFFu),
            (byte)((u >> 24) & 0xFFu));
    }
}

/// <summary>Backend-neutral 2D floating-point coordinate.</summary>
public readonly record struct LibreDrawingPointF(float X, float Y);

/// <summary>Backend-neutral 2D floating-point size.</summary>
public readonly record struct LibreDrawingSizeF(float Width, float Height)
{
    public bool IsEmpty => Width <= 0f || Height <= 0f;
}

/// <summary>Backend-neutral 2D floating-point rectangle.</summary>
public readonly record struct LibreDrawingRectF(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;

    public float Bottom => Y + Height;

    public bool IsEmpty => Width <= 0f || Height <= 0f;

    public bool IntersectsWith(LibreDrawingRectF other)
        => !IsEmpty
            && !other.IsEmpty
            && X < other.Right
            && other.X < Right
            && Y < other.Bottom
            && other.Y < Bottom;
}

/// <summary>Backend-neutral 2D affine transform matrix in row-vector layout.</summary>
public readonly record struct LibreDrawingMatrix3x2(
    float M11,
    float M12,
    float M21,
    float M22,
    float M31,
    float M32)
{
    public static LibreDrawingMatrix3x2 Identity => new(1f, 0f, 0f, 1f, 0f, 0f);

    public bool IsIdentity => M11 == 1f && M12 == 0f && M21 == 0f && M22 == 1f && M31 == 0f && M32 == 0f;

    public static LibreDrawingMatrix3x2 CreateTranslation(float dx, float dy)
        => new(1f, 0f, 0f, 1f, dx, dy);

    public static LibreDrawingMatrix3x2 CreateScale(float sx, float sy)
        => new(sx, 0f, 0f, sy, 0f, 0f);

    public Matrix3x2 ToSystemMatrix3x2() => new(M11, M12, M21, M22, M31, M32);

    public static LibreDrawingMatrix3x2 FromSystemMatrix3x2(Matrix3x2 matrix)
        => new(matrix.M11, matrix.M12, matrix.M21, matrix.M22, matrix.M31, matrix.M32);
}

public enum LibreDrawingLineCap : uint
{
    Flat = 0,
    Round = 1,
    Square = 2,
}

public enum LibreDrawingLineJoin : uint
{
    Miter = 0,
    Bevel = 1,
    Round = 2,
}

public enum LibreDrawingFillRule : uint
{
    EvenOdd = 0,
    NonZero = 1,
}

public enum LibreDrawingGeometryCombineMode : uint
{
    Union = 0,
    Intersect = 1,
    Xor = 2,
    Exclude = 3,
}

/// <summary>Path geometry verbs matching the backend-neutral vector path representation.</summary>
public enum LibreDrawingPathVerb : byte
{
    /// <summary>2 floats: x, y.</summary>
    MoveTo = 0,

    /// <summary>2 floats: x, y.</summary>
    LineTo = 1,

    /// <summary>4 floats: cx, cy, x, y.</summary>
    QuadTo = 2,

    /// <summary>6 floats: c1x, c1y, c2x, c2y, x, y.</summary>
    CubicTo = 3,

    /// <summary>7 floats: x, y, rx, ry, rotDeg, largeArc, sweepCw.</summary>
    ArcTo = 4,

    /// <summary>0 floats.</summary>
    Close = 5,
}

/// <summary>Porter-Duff and separable blend modes supported across drawing backends.</summary>
public enum LibreDrawingBlendMode : uint
{
    SourceOver = 1,
    Source = 2,
    Destination = 3,
    DestinationOver = 4,
    SourceIn = 5,
    DestinationIn = 6,
    SourceOut = 7,
    DestinationOut = 8,
    SourceAtop = 9,
    DestinationAtop = 10,
    Xor = 11,
    Plus = 12,
    Screen = 13,
    Overlay = 14,
    Darken = 15,
    Lighten = 16,
    ColorDodge = 17,
    ColorBurn = 18,
    HardLight = 19,
    SoftLight = 20,
    Difference = 21,
    Exclusion = 22,
    Multiply = 23,
    Hue = 24,
    Saturation = 25,
    Color = 26,
    Luminosity = 27,
}

/// <summary>A single offset/color stop inside a linear gradient.</summary>
public readonly record struct LibreDrawingGradientStop(float Offset, LibreDrawingColor Color);

/// <summary>Immutable stroke styling passed to drawing operations.</summary>
public readonly record struct LibreDrawingPen(
    LibreDrawingColor Color,
    float Width = 1f,
    LibreDrawingLineCap LineCap = LibreDrawingLineCap.Flat,
    LibreDrawingLineJoin LineJoin = LibreDrawingLineJoin.Miter,
    float MiterLimit = 10f);

/// <summary>Font slant styles matching portable shaping backends.</summary>
public enum LibreDrawingFontSlant : uint
{
    Normal = 0,
    Italic = 1,
    Oblique = 2,
}

/// <summary>Backend-neutral font descriptor for text measurement, shaping, and drawing.</summary>
public readonly record struct LibreDrawingFontSpec(
    string FamilyName,
    float FontSize,
    uint Weight = 400u,
    LibreDrawingFontSlant Slant = LibreDrawingFontSlant.Normal);

/// <summary>Backend-neutral measured text dimensions and vertical metrics.</summary>
public readonly record struct LibreDrawingTextMetrics(
    float Width,
    float Height,
    float Ascent,
    float Descent,
    float LineHeight,
    uint LineCount);

public enum LibreDrawingImageEffectKind : uint
{
    None = 0,
    Blur = 1,
    ColorMatrix = 2,
    BrightnessContrast = 3,
    Tint = 4,
}

/// <summary>Optional bitmap filter/effect descriptor for <see cref="ILibreDrawingCommandSink.DrawBitmapWithEffect"/>.</summary>
public readonly record struct LibreDrawingImageEffect(
    LibreDrawingImageEffectKind Kind,
    float Radius = 0f,
    float Intensity = 1f,
    LibreDrawingColor TintColor = default);

/// <summary>A 2D colored vertex used by <see cref="ILibreDrawingCommandSink.DrawVertexMesh"/>.</summary>
public readonly record struct LibreDrawingVertex(float X, float Y, LibreDrawingColor Color);

[Flags]
public enum LibreDrawingUiQuadFlags : uint
{
    None = 0,
    HasFill = 1u << 0,
    HasBorder = 1u << 1,
    HasClip = 1u << 2,
    IsRounded = 1u << 3,
}

/// <summary>
/// 120-byte GPU-aligned UI quad primitive for high-throughput batched control rendering.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct LibreDrawingUiQuad : IEquatable<LibreDrawingUiQuad>
{
    public float BoundsX;
    public float BoundsY;
    public float BoundsWidth;
    public float BoundsHeight;

    public float RadiusTopLeft;
    public float RadiusTopRight;
    public float RadiusBottomRight;
    public float RadiusBottomLeft;

    public float FillR;
    public float FillG;
    public float FillB;
    public float FillA;

    public float BorderR;
    public float BorderG;
    public float BorderB;
    public float BorderA;

    public float ClipX;
    public float ClipY;
    public float ClipWidth;
    public float ClipHeight;

    public float M11;
    public float M12;
    public float M21;
    public float M22;
    public float M31;
    public float M32;

    public float BorderWidth;
    public float Opacity;
    public uint DrawOrder;
    public LibreDrawingUiQuadFlags Flags;

    public static LibreDrawingUiQuad CreateSolidRect(
        float x,
        float y,
        float width,
        float height,
        LibreDrawingColor fill,
        float opacity = 1f) => new()
    {
        BoundsX = x,
        BoundsY = y,
        BoundsWidth = width,
        BoundsHeight = height,
        FillR = fill.R / 255f,
        FillG = fill.G / 255f,
        FillB = fill.B / 255f,
        FillA = fill.A / 255f,
        M11 = 1f,
        M22 = 1f,
        Opacity = opacity,
        Flags = LibreDrawingUiQuadFlags.HasFill,
    };

    public readonly bool Equals(LibreDrawingUiQuad other)
        => MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in this, 1))
            .SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in other, 1)));

    public override readonly bool Equals(object? obj)
        => obj is LibreDrawingUiQuad other && Equals(other);

    public override readonly int GetHashCode()
    {
        HashCode hash = default;
        hash.AddBytes(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in this, 1)));
        return hash.ToHashCode();
    }

    public static bool operator ==(LibreDrawingUiQuad left, LibreDrawingUiQuad right) => left.Equals(right);

    public static bool operator !=(LibreDrawingUiQuad left, LibreDrawingUiQuad right) => !left.Equals(right);
}
