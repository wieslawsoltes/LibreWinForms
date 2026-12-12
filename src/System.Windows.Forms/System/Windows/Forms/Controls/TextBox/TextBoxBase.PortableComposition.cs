// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

namespace System.Windows.Forms;

public abstract partial class TextBoxBase
{
    // What the desktop's input method is composing, shown at the caret until it commits the final text.
    private string _portableComposition = string.Empty;
    private int _portableCompositionCaret = -1;

    /// <summary>Where the caret is in client coordinates, and whether the text is hidden; false when there is none.</summary>
    /// <remarks>
    ///  <para>
    ///   The input method asks on every frame, so an editor answers from what it last painted rather than laying
    ///   its text out again.
    ///  </para>
    /// </remarks>
    private protected virtual bool TryGetPortableCompositionAnchor(out RectangleF caret, out bool password)
    {
        caret = default;
        password = false;
        return false;
    }

    /// <summary>Where the input method's text goes, in client coordinates; false when this editor takes no text now.</summary>
    internal bool TryGetPortableTextInputCaret(out RectangleF caret, out bool password)
        => TryGetPortableCompositionAnchor(out caret, out password)
            && Focused && Enabled && !ReadOnly && IsHandleCreated && !IsDisposed && !caret.IsEmpty;

    internal void SetPortableComposition(string text, int caret)
    {
        text ??= string.Empty;
        if (_portableComposition == text && _portableCompositionCaret == caret)
            return;
        _portableComposition = text;
        _portableCompositionCaret = text.Length == 0 ? -1 : Math.Clamp(caret, -1, text.Length);
        Invalidate();
    }

    /// <summary>Drops the composition without painting; the editor that lost the focus repaints anyway.</summary>
    private protected void ClearPortableComposition()
    {
        _portableComposition = string.Empty;
        _portableCompositionCaret = -1;
    }

    // A bounded proposal: the portable text renderer measures nothing against an empty one.
    private static readonly Size s_portableCompositionMeasure = new(short.MaxValue, short.MaxValue);

    private protected bool HasPortableComposition => _portableComposition.Length > 0;

    /// <summary>Draws the composition over the text at the caret, underlined, with the input method's caret.</summary>
    private protected void PaintPortableComposition(Graphics graphics)
    {
        if (!HasPortableComposition || !Focused || !TryGetPortableCompositionAnchor(out RectangleF anchor, out _)
            || anchor.IsEmpty)
        {
            return;
        }

        const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        Size size = TextRenderer.MeasureText(graphics, _portableComposition, Font, s_portableCompositionMeasure, flags);
        int height = Math.Max(size.Height, (int)Math.Ceiling(anchor.Height));
        var box = new Rectangle((int)Math.Floor(anchor.X), (int)Math.Floor(anchor.Y), size.Width, height);
        using (var background = new SolidBrush(BackColor))
            graphics.FillRectangle(background, box);
        TextRenderer.DrawText(graphics, _portableComposition, Font, box, ForeColor, flags);
        using var ink = new SolidBrush(ForeColor);
        graphics.FillRectangle(ink, box.X, box.Bottom - 1, box.Width, 1);
        if (_portableCompositionCaret >= 0)
        {
            int x = _portableCompositionCaret == 0 ? 0 : TextRenderer.MeasureText(graphics,
                _portableComposition[.._portableCompositionCaret], Font, s_portableCompositionMeasure, flags).Width;
            graphics.FillRectangle(ink, box.X + x, box.Y, Math.Max(1, SystemInformation.CaretWidth), box.Height);
        }
    }
}
#endif
