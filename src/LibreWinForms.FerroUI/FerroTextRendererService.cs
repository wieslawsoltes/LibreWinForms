// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using LibreWinForms.Drawing.Abstractions;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

/// <summary>
/// Portable WinForms text measurement and rendering service backed by
/// <c>ferro_host_text_measure_utf8</c> and <c>ferro_host_glyph_run_create_utf8</c>.
/// </summary>
public sealed class FerroTextRendererService : ILibreTextRendererService, ILibreFontAutoScaleMetrics
{
    private const string DefaultFamilyName = "Sans-Serif";
    private const float DefaultFontSizePixels = 12f;
    private const int MeasureCacheGenerationLimit = 2048;

    private readonly FerroDrawingBackend _drawingBackend;

    [ThreadStatic]
    private static MeasureTextCache? s_measureCache;

    [ThreadStatic]
    private static Dictionary<LibreTextFormat, StringFormat>? s_stringFormatCache;

    [ThreadStatic]
    private static Dictionary<int, SolidBrush>? s_solidBrushCache;

    private readonly record struct MeasureTextKey(
        string Text,
        string Family,
        int SizePxBits,
        uint Weight,
        LibreDrawingFontSlant Slant,
        int MaxWidthBits,
        LibreTextFormat Format);

    private sealed class MeasureTextCache
    {
        private Dictionary<MeasureTextKey, Size> _current = new(256);
        private Dictionary<MeasureTextKey, Size> _previous = new(256);

        public bool TryGet(in MeasureTextKey key, out Size size)
        {
            if (_current.TryGetValue(key, out size))
            {
                return true;
            }

            if (_previous.TryGetValue(key, out size))
            {
                if (_current.Count >= MeasureCacheGenerationLimit)
                {
                    Rotate();
                }

                _current[key] = size;
                return true;
            }

            return false;
        }

        public void Set(in MeasureTextKey key, Size size)
        {
            if (_current.Count >= MeasureCacheGenerationLimit)
            {
                Rotate();
            }

            _current[key] = size;
        }

        private void Rotate()
        {
            Dictionary<MeasureTextKey, Size> old = _previous;
            old.Clear();
            _previous = _current;
            _current = old;
        }
    }

    private static SolidBrush GetCachedSolidBrush(Color color)
    {
        Dictionary<int, SolidBrush> cache = s_solidBrushCache ??= new Dictionary<int, SolidBrush>(32);
        int argb = color.ToArgb();
        if (cache.TryGetValue(argb, out SolidBrush? brush))
        {
            return brush;
        }

        if (cache.Count >= 128)
        {
            cache.Clear();
        }

        brush = new SolidBrush(color);
        cache[argb] = brush;
        return brush;
    }

    private static StringFormat GetCachedStringFormat(LibreTextFormat format)
    {
        Dictionary<LibreTextFormat, StringFormat> cache = s_stringFormatCache ??= new Dictionary<LibreTextFormat, StringFormat>(16);
        if (cache.TryGetValue(format, out StringFormat? sf))
        {
            return sf;
        }

        if (cache.Count >= 64)
        {
            cache.Clear();
        }

        sf = CreateStringFormat(format);
        cache[format] = sf;
        return sf;
    }

    public FerroTextRendererService(FerroDrawingBackend drawingBackend)
    {
        _drawingBackend = drawingBackend ?? throw new ArgumentNullException(nameof(drawingBackend));
    }

    public FerroTextRendererService(FerroHostRuntime? runtime = null)
        : this(new FerroDrawingBackend(runtime, ownsRuntime: false))
    {
    }

    public bool TryGetFontAutoScaleHeight(Font font, int referenceDpi, out int height)
    {
        ArgumentNullException.ThrowIfNull(font);
        float dpi = referenceDpi > 0 ? referenceDpi : 96f;
        LibreDrawingFontSpec spec = ToFontSpec(font, dpi);
        LibreDrawingTextMetrics metrics = _drawingBackend.TextShaping.MeasureText("Mg".AsSpan(), in spec, maxWidth: 0f);
        float rawHeight = metrics.Height > 0f
            ? metrics.Height
            : (metrics.Ascent + metrics.Descent > 0f ? metrics.Ascent + metrics.Descent : spec.FontSize * 1.25f);
        height = Math.Max(1, (int)MathF.Round(rawHeight, MidpointRounding.AwayFromZero));
        return true;
    }

    public Size MeasureText(
        Graphics? graphics,
        string text,
        Font? font,
        Size proposedSize,
        LibreTextFormat format)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length == 0)
        {
            return Size.Empty;
        }

        string processed = StripAccessKeyPrefix(text, format);
        float dpi = graphics is not null ? SafeDpiY(graphics) : 96f;
        LibreDrawingFontSpec spec = ToFontSpec(font, dpi);
        float maxWidth = format.HasFlag(LibreTextFormat.WordBreak) && proposedSize.Width > 0
            ? proposedSize.Width
            : 0f;

        MeasureTextCache? cache = null;
        MeasureTextKey key = default;
        if (processed.Length <= 256)
        {
            cache = s_measureCache ??= new MeasureTextCache();
            key = new MeasureTextKey(
                processed,
                spec.FamilyName,
                BitConverter.SingleToInt32Bits(spec.FontSize),
                spec.Weight,
                spec.Slant,
                BitConverter.SingleToInt32Bits(maxWidth),
                format);
            if (cache.TryGet(in key, out Size cached))
            {
                return cached;
            }
        }

        LibreDrawingTextMetrics metrics = _drawingBackend.TextShaping.MeasureText(
            processed.AsSpan(),
            in spec,
            maxWidth);

        int horizontalPadding = ResolveHorizontalPadding(format, spec.FontSize);
        int width = Math.Max(0, (int)MathF.Ceiling(metrics.Width) + horizontalPadding);
        int height = Math.Max(0, (int)MathF.Ceiling(metrics.Height));
        Size measured = new(width, height);
        cache?.Set(in key, measured);
        return measured;
    }

    public void DrawText(
        Graphics graphics,
        string text,
        Font? font,
        Rectangle bounds,
        Color foreColor,
        Color backColor,
        LibreTextFormat format)
    {
        ArgumentNullException.ThrowIfNull(graphics);
        ArgumentNullException.ThrowIfNull(text);

        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        if (backColor != Color.Transparent && backColor.A > 0)
        {
            graphics.FillRectangle(GetCachedSolidBrush(backColor), bounds);
        }

        if (text.Length == 0)
        {
            return;
        }

        string processed = StripAccessKeyPrefix(text, format);
        StringFormat sf = GetCachedStringFormat(format);
        SolidBrush fgBrush = GetCachedSolidBrush(foreColor);
        Font effectiveFont = font ?? SystemFonts.DefaultFont;
        graphics.DrawString(processed, effectiveFont, fgBrush, bounds, sf);
    }

    /// <summary>
    /// Direct zero-P/Invoke text rendering into a <see cref="ILibreDrawingCommandSink"/> (<c>'FHS1'</c> ring),
    /// honoring alignment, background fill, clipping, and wrapping.
    /// </summary>
    public void DrawText(
        ILibreDrawingCommandSink sink,
        string text,
        in LibreDrawingFontSpec font,
        LibreDrawingRectF bounds,
        LibreDrawingColor foreColor,
        LibreDrawingColor? backColor,
        LibreTextFormat format)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(text);

        if (bounds.IsEmpty)
        {
            return;
        }

        bool clipped = !format.HasFlag(LibreTextFormat.NoClipping);
        if (clipped)
        {
            sink.PushClip(bounds);
        }

        try
        {
            if (backColor is { IsTransparent: false } bg)
            {
                sink.DrawRectangle(bounds, bg, pen: null);
            }

            if (text.Length == 0)
            {
                return;
            }

            string processed = StripAccessKeyPrefix(text, format);
            float maxWidth = format.HasFlag(LibreTextFormat.WordBreak) ? bounds.Width : 0f;
            if ((format.HasFlag(LibreTextFormat.EndEllipsis) || format.HasFlag(LibreTextFormat.WordEllipsis))
                && bounds.Width > 0f
                && !format.HasFlag(LibreTextFormat.WordBreak))
            {
                processed = ApplyEllipsisIfNeeded(
                    processed,
                    in font,
                    bounds.Width,
                    wordBoundary: format.HasFlag(LibreTextFormat.WordEllipsis));
            }

            LibreDrawingTextMetrics metrics = _drawingBackend.TextShaping.MeasureText(
                processed.AsSpan(),
                in font,
                maxWidth);

            float x = bounds.X;
            if (format.HasFlag(LibreTextFormat.HorizontalCenter))
            {
                x += MathF.Max(0f, (bounds.Width - metrics.Width) * 0.5f);
            }
            else if (format.HasFlag(LibreTextFormat.Right))
            {
                x += MathF.Max(0f, bounds.Width - metrics.Width);
            }

            float y = bounds.Y;
            if (format.HasFlag(LibreTextFormat.VerticalCenter))
            {
                y += MathF.Max(0f, (bounds.Height - metrics.Height) * 0.5f);
            }
            else if (format.HasFlag(LibreTextFormat.Bottom))
            {
                y += MathF.Max(0f, bounds.Height - metrics.Height);
            }

            sink.DrawText(processed.AsSpan(), in font, x, y, foreColor, maxWidth);
        }
        finally
        {
            if (clipped)
            {
                sink.PopClip();
            }
        }
    }

    /// <summary>Creates a reusable native shaped glyph run via <c>ferro_host_glyph_run_create_utf8</c>.</summary>
    public ILibreDrawingGlyphRun CreateGlyphRun(ReadOnlySpan<char> text, in LibreDrawingFontSpec font)
        => _drawingBackend.TextShaping.CreateGlyphRun(text, in font);

    public static LibreDrawingFontSpec ToFontSpec(Font? font, float dpiY = 96f)
    {
        if (font is null)
        {
            return new LibreDrawingFontSpec(DefaultFamilyName, DefaultFontSizePixels, 400u, LibreDrawingFontSlant.Normal);
        }

        string family = string.IsNullOrWhiteSpace(font.Name) ? DefaultFamilyName : font.Name;
        float sizePx = font.Unit switch
        {
            GraphicsUnit.Pixel => font.Size,
            GraphicsUnit.Point => font.Size * dpiY / 72f,
            GraphicsUnit.Inch => font.Size * dpiY,
            GraphicsUnit.Millimeter => font.Size * dpiY / 25.4f,
            GraphicsUnit.Document => font.Size * dpiY / 300f,
            _ => font.Size * dpiY / 72f,
        };
        uint weight = font.Bold ? 700u : 400u;
        LibreDrawingFontSlant slant = font.Italic ? LibreDrawingFontSlant.Italic : LibreDrawingFontSlant.Normal;
        return new LibreDrawingFontSpec(family, MathF.Max(1f, sizePx), weight, slant);
    }

    private static float SafeDpiY(Graphics graphics)
    {
        try
        {
            float dpi = graphics.DpiY;
            return float.IsFinite(dpi) && dpi > 0f ? dpi : 96f;
        }
        catch (PlatformNotSupportedException)
        {
            return 96f;
        }
    }

    private static int ResolveHorizontalPadding(LibreTextFormat format, float fontSizePx)
    {
        if (format.HasFlag(LibreTextFormat.NoPadding))
        {
            return 0;
        }

        if (format.HasFlag(LibreTextFormat.LeftAndRightPadding))
        {
            return (int)MathF.Ceiling(fontSizePx * 0.35f);
        }

        return (int)MathF.Ceiling(fontSizePx * 0.25f);
    }

    private string ApplyEllipsisIfNeeded(
        string text,
        in LibreDrawingFontSpec font,
        float availableWidth,
        bool wordBoundary)
    {
        LibreDrawingTextMetrics full = _drawingBackend.TextShaping.MeasureText(text.AsSpan(), in font, maxWidth: 0f);
        if (full.Width <= availableWidth || text.Length == 0)
        {
            return text;
        }

        const string Ellipsis = "...";
        LibreDrawingTextMetrics ellipsisMetrics = _drawingBackend.TextShaping.MeasureText(Ellipsis.AsSpan(), in font, maxWidth: 0f);
        if (ellipsisMetrics.Width >= availableWidth)
        {
            return Ellipsis;
        }

        int low = 0;
        int high = text.Length;
        while (low < high)
        {
            int mid = (low + high + 1) / 2;
            string candidate = string.Concat(text.AsSpan(0, mid), Ellipsis);
            LibreDrawingTextMetrics m = _drawingBackend.TextShaping.MeasureText(candidate.AsSpan(), in font, maxWidth: 0f);
            if (m.Width <= availableWidth)
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }

        int cut = low;
        if (wordBoundary && cut > 0 && cut < text.Length)
        {
            int spaceIdx = text.AsSpan(0, cut).LastIndexOf(' ');
            if (spaceIdx > 0)
            {
                cut = spaceIdx;
            }
        }

        return cut > 0 ? string.Concat(text.AsSpan(0, cut).TrimEnd(), Ellipsis) : Ellipsis;
    }

    private static string StripAccessKeyPrefix(string text, LibreTextFormat format)
    {
        if (format.HasFlag(LibreTextFormat.NoPrefix) || !text.Contains('&', StringComparison.Ordinal))
        {
            return text;
        }

        Span<char> buffer = text.Length <= 256 ? stackalloc char[text.Length] : new char[text.Length];
        int dst = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '&' && i + 1 < text.Length)
            {
                if (text[i + 1] == '&')
                {
                    buffer[dst++] = '&';
                    i++;
                }

                continue;
            }

            buffer[dst++] = text[i];
        }

        return new string(buffer[..dst]);
    }

    private static StringFormat CreateStringFormat(LibreTextFormat format)
    {
        StringFormat sf = new(StringFormat.GenericTypographic);
        if (format.HasFlag(LibreTextFormat.HorizontalCenter))
        {
            sf.Alignment = StringAlignment.Center;
        }
        else if (format.HasFlag(LibreTextFormat.Right))
        {
            sf.Alignment = StringAlignment.Far;
        }

        if (format.HasFlag(LibreTextFormat.VerticalCenter))
        {
            sf.LineAlignment = StringAlignment.Center;
        }
        else if (format.HasFlag(LibreTextFormat.Bottom))
        {
            sf.LineAlignment = StringAlignment.Far;
        }

        if (format.HasFlag(LibreTextFormat.NoClipping))
        {
            sf.FormatFlags |= StringFormatFlags.NoClip;
        }

        if (format.HasFlag(LibreTextFormat.SingleLine) || !format.HasFlag(LibreTextFormat.WordBreak))
        {
            sf.FormatFlags |= StringFormatFlags.NoWrap;
        }

        if (format.HasFlag(LibreTextFormat.EndEllipsis))
        {
            sf.Trimming = StringTrimming.EllipsisCharacter;
        }
        else if (format.HasFlag(LibreTextFormat.WordEllipsis))
        {
            sf.Trimming = StringTrimming.EllipsisWord;
        }
        else if (format.HasFlag(LibreTextFormat.PathEllipsis))
        {
            sf.Trimming = StringTrimming.EllipsisPath;
        }

        return sf;
    }
}
