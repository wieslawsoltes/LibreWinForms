// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using FerroUI.Host.Interop;
using LibreWinForms.Drawing.Abstractions;

namespace LibreWinForms.FerroUI;

/// <summary>
/// Pluggable <see cref="ILibreDrawingBackend"/> backed by <c>ferroui_host_capi</c>
/// (<c>ferro_host_bitmap_*</c>, <c>ferro_host_geometry_*</c>, <c>ferro_host_text_measure_utf8</c>,
/// <c>ferro_host_glyph_run_create_utf8</c>, and <c>'FHS1'</c> <see cref="FerroDrawingCommandSink"/>).
/// </summary>
public sealed class FerroDrawingBackend :
    ILibreDrawingBackend,
    ILibreBitmapBackend,
    ILibreGeometryBackend,
    ILibreTextShapingBackend
{
    public const string BackendName = "FerroUI";

    private readonly FerroHostRuntime? _runtime;
    private readonly bool _ownsRuntime;
    private bool _disposed;

    public FerroDrawingBackend(FerroHostRuntime? runtime = null, bool ownsRuntime = false)
    {
        _runtime = runtime;
        _ownsRuntime = ownsRuntime;
    }

    public string Name => BackendName;

    public ILibreBitmapBackend Bitmaps => this;

    public ILibreGeometryBackend Geometries => this;

    public ILibreTextShapingBackend TextShaping => this;

    public ILibreDrawingCommandSink CreateCommandSink()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new FerroDrawingCommandSink();
    }

    public ILibreDrawingBitmap CreateBitmapRgba(int width, int height, int stride, ReadOnlySpan<byte> rgbaPixels)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, checked(width * 4));
        if (rgbaPixels.Length < checked(stride * height))
        {
            throw new ArgumentException("RGBA pixel span is smaller than stride * height.", nameof(rgbaPixels));
        }

        FerroRenderer renderer = RequireRenderer();
        FerroBitmap bitmap = renderer.CreateBitmapRgba((uint)width, (uint)height, (uint)stride, rgbaPixels);
        return new FerroDrawingBitmap(bitmap, width, height);
    }

    public ILibreDrawingBitmap DecodeBitmap(ReadOnlySpan<byte> encodedBytes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (encodedBytes.IsEmpty)
        {
            throw new ArgumentException("Encoded image bytes must not be empty.", nameof(encodedBytes));
        }

        FerroRenderer renderer = RequireRenderer();
        FerroBitmap bitmap = renderer.DecodeBitmap(encodedBytes);
        bitmap.GetSize(out uint w, out uint h);
        return new FerroDrawingBitmap(bitmap, checked((int)w), checked((int)h));
    }

    public ILibreDrawingGeometry CreatePathGeometry(
        ReadOnlySpan<LibreDrawingPathVerb> verbs,
        ReadOnlySpan<float> coords,
        LibreDrawingFillRule fillRule = LibreDrawingFillRule.NonZero)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        FerroRenderer renderer = RequireRenderer();

        FerroHostPathVerb[]? rented = null;
        Span<FerroHostPathVerb> ferroVerbs = verbs.Length <= 64
            ? stackalloc FerroHostPathVerb[verbs.Length]
            : (rented = ArrayPool<FerroHostPathVerb>.Shared.Rent(verbs.Length)).AsSpan(0, verbs.Length);
        try
        {
            for (int i = 0; i < verbs.Length; i++)
            {
                ferroVerbs[i] = (FerroHostPathVerb)(byte)verbs[i];
            }

            FerroGeometry geometry = renderer.CreatePathGeometry(
                ferroVerbs,
                coords,
                fillRule == LibreDrawingFillRule.EvenOdd ? FerroHostFillRule.EvenOdd : FerroHostFillRule.NonZero);
            return new FerroDrawingGeometry(geometry);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<FerroHostPathVerb>.Shared.Return(rented);
            }
        }
    }

    public ILibreDrawingGeometry CombineGeometry(
        ILibreDrawingGeometry first,
        ILibreDrawingGeometry second,
        LibreDrawingGeometryCombineMode mode)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        if (first is not FerroDrawingGeometry firstFerro)
        {
            throw new ArgumentException("First geometry was not created by FerroDrawingBackend.", nameof(first));
        }

        if (second is not FerroDrawingGeometry secondFerro)
        {
            throw new ArgumentException("Second geometry was not created by FerroDrawingBackend.", nameof(second));
        }

        FerroRenderer renderer = RequireRenderer();
        FerroGeometry combined = renderer.CombineGeometry(
            firstFerro.NativeGeometry,
            secondFerro.NativeGeometry,
            (FerroHostGeometryCombineMode)(uint)mode);
        return new FerroDrawingGeometry(combined);
    }

    public LibreDrawingTextMetrics MeasureText(
        ReadOnlySpan<char> text,
        in LibreDrawingFontSpec font,
        float maxWidth = 0f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        FerroRenderer? renderer = _runtime?.TryGetRenderer();
        if (renderer is not null)
        {
            FerroHostTextMetrics metrics = renderer.MeasureText(
                text,
                font.FontSize,
                font.FamilyName.AsSpan(),
                font.Weight,
                (uint)font.Slant,
                maxWidth);
            return new LibreDrawingTextMetrics(
                metrics.Width,
                metrics.Height,
                metrics.Ascent,
                metrics.Descent,
                metrics.LineHeight,
                metrics.LineCount);
        }

        return EstimateFallbackTextMetrics(text, in font, maxWidth);
    }

    public ILibreDrawingGlyphRun CreateGlyphRun(
        ReadOnlySpan<char> text,
        in LibreDrawingFontSpec font)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        FerroRenderer renderer = RequireRenderer();
        FerroGlyphRun run = renderer.CreateGlyphRun(
            text,
            font.FontSize,
            font.FamilyName.AsSpan(),
            font.Weight,
            (uint)font.Slant);
        FerroHostTextMetrics metrics = renderer.MeasureText(
            text,
            font.FontSize,
            font.FamilyName.AsSpan(),
            font.Weight,
            (uint)font.Slant,
            maxWidth: 0f);
        return new FerroDrawingGlyphRun(
            run,
            new LibreDrawingTextMetrics(
                metrics.Width,
                metrics.Height,
                metrics.Ascent,
                metrics.Descent,
                metrics.LineHeight,
                metrics.LineCount));
    }

    internal static LibreDrawingTextMetrics EstimateFallbackTextMetrics(
        ReadOnlySpan<char> text,
        in LibreDrawingFontSpec font,
        float maxWidth)
    {
        float size = font.FontSize > 0f ? font.FontSize : 12f;
        float lineHeight = MathF.Ceiling(size * 1.25f);
        float ascent = size * 0.8f;
        float descent = size * 0.2f;

        if (text.IsEmpty)
        {
            return new LibreDrawingTextMetrics(0f, lineHeight, ascent, descent, lineHeight, 1u);
        }

        float avgAdvance = size * 0.58f;
        uint lines = 1u;
        float maxLineWidth = 0f;
        float currentLineWidth = 0f;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r')
            {
                continue;
            }

            if (c == '\n')
            {
                if (currentLineWidth > maxLineWidth)
                {
                    maxLineWidth = currentLineWidth;
                }

                currentLineWidth = 0f;
                lines++;
                continue;
            }

            currentLineWidth += avgAdvance;
            if (maxWidth > 0f && currentLineWidth > maxWidth && currentLineWidth > avgAdvance)
            {
                if (currentLineWidth - avgAdvance > maxLineWidth)
                {
                    maxLineWidth = currentLineWidth - avgAdvance;
                }

                currentLineWidth = avgAdvance;
                lines++;
            }
        }

        if (currentLineWidth > maxLineWidth)
        {
            maxLineWidth = currentLineWidth;
        }

        return new LibreDrawingTextMetrics(
            maxLineWidth,
            lines * lineHeight,
            ascent,
            descent,
            lineHeight,
            lines);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsRuntime)
        {
            _runtime?.Dispose();
        }
    }

    private FerroRenderer RequireRenderer()
    {
        if (_runtime is null)
        {
            throw new PlatformNotSupportedException(
                "FerroDrawingBackend was created in offline ring-encoding mode without a FerroHostRuntime.");
        }

        return _runtime.Renderer;
    }
}

/// <summary>Managed handle wrapper exposing a native <see cref="FerroBitmap"/> as <see cref="ILibreDrawingBitmap"/>.</summary>
public sealed class FerroDrawingBitmap : ILibreDrawingBitmap
{
    private readonly FerroBitmap _bitmap;

    internal FerroDrawingBitmap(FerroBitmap bitmap, int width, int height)
    {
        _bitmap = bitmap ?? throw new ArgumentNullException(nameof(bitmap));
        Width = width;
        Height = height;
    }

    public int Width { get; }

    public int Height { get; }

    public ulong NativeHandle => _bitmap.IsDisposed ? FerroHostConstants.HandleNull : _bitmap.Handle;

    internal FerroBitmap NativeBitmap => _bitmap;

    public void Dispose() => _bitmap.Dispose();
}

/// <summary>Managed handle wrapper exposing a native <see cref="FerroGeometry"/> as <see cref="ILibreDrawingGeometry"/>.</summary>
public sealed class FerroDrawingGeometry : ILibreDrawingGeometry
{
    private readonly FerroGeometry _geometry;

    internal FerroDrawingGeometry(FerroGeometry geometry)
    {
        _geometry = geometry ?? throw new ArgumentNullException(nameof(geometry));
    }

    public ulong NativeHandle => _geometry.IsDisposed ? FerroHostConstants.HandleNull : _geometry.Handle;

    internal FerroGeometry NativeGeometry => _geometry;

    public LibreDrawingRectF GetBounds()
    {
        FerroHostRectF bounds = _geometry.GetBounds();
        return new LibreDrawingRectF(bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    public bool HitTest(float x, float y, float strokeWidth = 0f)
        => _geometry.HitTest(x, y, strokeWidth);

    public void Dispose() => _geometry.Dispose();
}

/// <summary>Managed handle wrapper exposing a native <see cref="FerroGlyphRun"/> as <see cref="ILibreDrawingGlyphRun"/>.</summary>
public sealed class FerroDrawingGlyphRun : ILibreDrawingGlyphRun
{
    private readonly FerroGlyphRun _glyphRun;

    internal FerroDrawingGlyphRun(FerroGlyphRun glyphRun, LibreDrawingTextMetrics metrics)
    {
        _glyphRun = glyphRun ?? throw new ArgumentNullException(nameof(glyphRun));
        Metrics = metrics;
    }

    public ulong NativeHandle => _glyphRun.IsDisposed ? FerroHostConstants.HandleNull : _glyphRun.Handle;

    public LibreDrawingTextMetrics Metrics { get; }

    public void Dispose() => _glyphRun.Dispose();
}
