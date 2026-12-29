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
public sealed class FerroTextRendererService : ILibreTextRendererService
{
    private const string DefaultFamilyName = "Sans-Serif";
    private const float DefaultFontSizePixels = 12f;

    private readonly FerroDrawingBackend _drawingBackend;

    public FerroTextRendererService(FerroDrawingBackend drawingBackend)
    {
        _drawingBackend = drawingBackend ?? throw new ArgumentNullException(nameof(drawingBackend));
    }

    public FerroTextRendererService(FerroHostRuntime? runtime = null)
        : this(new FerroDrawingBackend(runtime, ownsRuntime: false))
    {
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

        LibreDrawingTextMetrics metrics = _drawingBackend.TextShaping.MeasureText(
            processed.AsSpan(),
            in spec,
            maxWidth);

        int horizontalPadding = ResolveHorizontalPadding(format, spec.FontSize);
        int width = Math.Max(0, (int)MathF.Ceiling(metrics.Width) + horizontalPadding);
        int height = Math.Max(0, (int)MathF.Ceiling(metrics.Height));
        return new Size(width, height);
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
            using SolidBrush bgBrush = new(backColor);
            graphics.FillRectangle(bgBrush, bounds);
        }

        if (text.Length == 0)
        {
            return;
        }

        string processed = StripAccessKeyPrefix(text, format);
        using StringFormat sf = CreateStringFormat(format);
        using SolidBrush fgBrush = new(foreColor);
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
