using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using PerfCompare;
using static PerfCompare.PerfData;

namespace PerfWinForms;

public static class Look
{
    public static readonly Color WhiteColor = Color.White;
    public static readonly Color InkColor = Argb(0xFF111827);
    public static readonly Color BodyColor = Argb(0xFF374151);
    public static readonly Color MutedColor = Argb(0xFF6B7280);
    public static readonly Color HairlineColor = Argb(0xFFE5E7EB);
    public static readonly Color PanelColor = Argb(0xFFE2E8F0);
    public static readonly Color UpColor = Argb(0xFF16A34A);
    public static readonly Color DownColor = Argb(0xFFDC2626);
    public static readonly Color TopBarColor = Argb(WallData.TopBarArgb);
    public static readonly Color WallBgColor = Argb(WallData.BackgroundArgb);
    public static readonly Color GauntletBgColor = Argb(0xFFEEF0F5);

    public static readonly SolidBrush White = new(Color.White);
    public static readonly SolidBrush Black = new(Color.Black);
    public static readonly SolidBrush Ink = new(InkColor);
    public static readonly SolidBrush Body = new(BodyColor);
    public static readonly SolidBrush Muted = new(MutedColor);
    public static readonly SolidBrush Hairline = new(HairlineColor);
    public static readonly SolidBrush Panel = new(PanelColor);
    public static readonly SolidBrush Up = new(UpColor);
    public static readonly SolidBrush Down = new(DownColor);
    public static readonly SolidBrush TopBarFill = new(TopBarColor);
    public static readonly SolidBrush WallBg = new(WallBgColor);
    public static readonly SolidBrush GauntletBg = new(GauntletBgColor);
    public static readonly SolidBrush ShadowBrush = new(Color.FromArgb(0x3D, 0, 0, 0));
    public static readonly Pen HairlinePen = new(HairlineColor, 1f);
    public static readonly Pen CursorPen = new(Color.White, (float)WallData.CursorWidth);

    public static readonly SolidBrush[] LevelBg = [new(Argb(0xFFF1F5F9)), new(Argb(0xFFCBD5E1))];
    public static readonly SolidBrush[] Palette = PaletteArgb.Select(a => new SolidBrush(Argb(a))).ToArray();
    public static readonly SolidBrush[] ChipBg = ChipBackgroundArgb.Select(a => new SolidBrush(Argb(a))).ToArray();
    public static readonly SolidBrush[] GradientEnd = GradientEndArgb.Select(a => new SolidBrush(Argb(a))).ToArray();
    public static readonly Pen[] PalettePens = PaletteArgb.Select(a => new Pen(Argb(a), PatchworkData.ChartStroke)).ToArray();

    public static readonly StringFormat TightFormat = CreateTightFormat();
    public static readonly StringFormat EllipsisFormat = CreateEllipsisFormat();
    public static readonly StringFormat CenterFormat = CreateCenterFormat();
    public static readonly StringFormat WrapFormat = CreateWrapFormat();

    private static readonly Dictionary<(bool Mono, bool Bold, int SizeTenths), Font> FontCache = new();

    public static Color Argb(uint argb) => Color.FromArgb(
        (int)((argb >> 24) & 0xFF),
        (int)((argb >> 16) & 0xFF),
        (int)((argb >> 8) & 0xFF),
        (int)(argb & 0xFF));

    public static Font GetFont(double dipSize, bool bold = false, bool mono = false)
    {
        // Convert CSS/WPF DIPs (96 DPI) to GDI+ points (72 DPI): pt = dip * 72 / 96.
        float px = (float)Math.Max(1.0, dipSize);
        int keySize = Math.Max(10, (int)Math.Round(px * 10f));
        var key = (mono, bold, keySize);
        if (!FontCache.TryGetValue(key, out var font))
        {
            var fam = mono ? DeviceFonts.Mono : DeviceFonts.Roboto;
            var style = bold ? FontStyle.Bold : FontStyle.Regular;
            font = new Font(fam, keySize / 10f, style, GraphicsUnit.Pixel);
            FontCache[key] = font;
        }
        return font;
    }

    public static void FillRoundedRect(Graphics g, Brush brush, RectangleF rect, float radius)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return;
        float r = Math.Min(radius, Math.Min(rect.Width, rect.Height) * 0.5f);
        if (r < 0.75f)
        {
            g.FillRectangle(brush, rect);
            return;
        }
        using var path = CreateRoundedRectPath(rect, r);
        g.FillPath(brush, path);
    }

    public static void DrawRoundedRect(Graphics g, Pen pen, RectangleF rect, float radius)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return;
        float r = Math.Min(radius, Math.Min(rect.Width, rect.Height) * 0.5f);
        if (r < 0.75f)
        {
            g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
            return;
        }
        using var path = CreateRoundedRectPath(rect, r);
        g.DrawPath(pen, path);
    }

    public static GraphicsPath CreateRoundedRectPath(RectangleF rect, float r)
    {
        var path = new GraphicsPath();
        float d = r * 2f;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void DrawTile(
        Graphics g,
        RectangleF rect,
        int index,
        Brush fill,
        float textHeight,
        float padding)
    {
        FillRoundedRect(g, fill, rect, (float)WallData.Corner);
        if (textHeight < 3.5f || rect.Width < 3f || rect.Height < 3f)
            return;

        float labelSize = textHeight * 0.30f;
        float valueSize = textHeight * 0.26f;
        float dot = textHeight * 0.22f;
        float ix = rect.X + padding;
        float iy = rect.Y + padding;
        float iw = Math.Max(1f, rect.Width - padding * 2f);

        var prevClip = g.Clip;
        g.SetClip(rect, CombineMode.Intersect);
        var labelFont = GetFont(labelSize, bold: true);
        g.DrawString(WallData.Label(index), labelFont, White, new RectangleF(ix, iy, iw, labelSize * 1.3f), TightFormat);

        float row2Y = iy + labelSize * 1.15f;
        var spotBrush = ChipBg[index / Palette.Length % ChipBg.Length];
        g.FillEllipse(spotBrush, ix, row2Y + Math.Max(0, (valueSize - dot) * 0.5f), dot, dot);
        var valueFont = GetFont(valueSize, bold: false);
        g.DrawString(WallData.Value(index), valueFont, White,
            new RectangleF(ix + dot * 1.5f, row2Y, Math.Max(1f, iw - dot * 1.5f), valueSize * 1.3f), TightFormat);
        g.Clip = prevClip;
    }

    private static StringFormat CreateTightFormat()
    {
        var fmt = (StringFormat)StringFormat.GenericTypographic.Clone();
        fmt.FormatFlags |= StringFormatFlags.NoWrap;
        return fmt;
    }

    private static StringFormat CreateEllipsisFormat()
    {
        var fmt = (StringFormat)StringFormat.GenericTypographic.Clone();
        fmt.FormatFlags |= StringFormatFlags.NoWrap;
        fmt.Trimming = StringTrimming.EllipsisCharacter;
        return fmt;
    }

    private static StringFormat CreateCenterFormat()
    {
        var fmt = (StringFormat)StringFormat.GenericTypographic.Clone();
        fmt.Alignment = StringAlignment.Center;
        fmt.LineAlignment = StringAlignment.Center;
        fmt.FormatFlags |= StringFormatFlags.NoWrap;
        return fmt;
    }

    private static StringFormat CreateWrapFormat()
    {
        var fmt = (StringFormat)StringFormat.GenericTypographic.Clone();
        fmt.Trimming = StringTrimming.EllipsisCharacter;
        return fmt;
    }
}

public abstract class DoubleBufferedControl : Control
{
    protected DoubleBufferedControl()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);
        UpdateStyles();
    }
}

public sealed class TopBarControl : DoubleBufferedControl
{
    private readonly string _title;

    public TopBarControl(string title)
    {
        _title = title;
        Height = (int)WallData.TopBarHeight;
        Dock = DockStyle.Top;
        BackColor = Look.TopBarColor;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.FillRectangle(Look.TopBarFill, ClientRectangle);
        var font = Look.GetFont(20, bold: true);
        var sf = new StringFormat(Look.TightFormat) { LineAlignment = StringAlignment.Center };
        g.DrawString(_title, font, Look.White, new RectangleF(16, 0, Width - 32, Height), sf);
    }
}
