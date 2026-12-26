using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PerfCompare;
using static PerfCompare.PerfData;

namespace PerfWinForms;

public sealed class GauntletControl : DoubleBufferedControl, IPerfWinFormsScreen
{
    const float ScrollPerFrame = 3f;

    private readonly Tier _tier;
    private readonly Ticker[] _tickers;
    private readonly Post[] _posts;
    private readonly Bitmap[] _avatars;
    private readonly Pen[] _sparkPens;
    private readonly Color[] _sparkColors;
    private readonly TopBarControl _topBar;
    private readonly GauntletSurface _surface;

    public GauntletControl(int tierIndex)
    {
        _tier = GauntletTier(tierIndex);
        _tickers = Tickers(_tier.Tickers);
        _posts = Posts();
        _avatars = Enumerable.Range(0, AvatarCount).Select(BuildAvatar).ToArray();
        _sparkColors = PaletteArgb.Select(Look.Argb).ToArray();
        _sparkPens = _sparkColors.Select(c => new Pen(c, Math.Max(0.75f, 1.5f * _tier.Scale))).ToArray();

        BackColor = Look.GauntletBgColor;
        _topBar = new TopBarControl("Gauntlet");
        _surface = new GauntletSurface(_tier, _tickers, _posts, _avatars, _sparkPens, _sparkColors)
        {
            Dock = DockStyle.Fill,
        };
        Controls.Add(_surface);
        Controls.Add(_topBar);
    }

    public void OnAnimationFrame(int frame)
    {
        _surface.Advance(frame);
    }

    private static Bitmap BuildAvatar(int index)
    {
        var rgba = AvatarRgba(index);
        var bmp = new Bitmap(AvatarSize, AvatarSize, PixelFormat.Format32bppArgb);
        var rect = new Rectangle(0, 0, AvatarSize, AvatarSize);
        var data = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            var bgra = new byte[AvatarSize * 4];
            for (int y = 0; y < AvatarSize; y++)
            {
                int srcRow = y * AvatarSize * 4;
                for (int x = 0; x < AvatarSize; x++)
                {
                    int s = srcRow + x * 4;
                    int d = x * 4;
                    bgra[d] = rgba[s + 2];
                    bgra[d + 1] = rgba[s + 1];
                    bgra[d + 2] = rgba[s];
                    bgra[d + 3] = rgba[s + 3];
                }
                Marshal.Copy(bgra, 0, data.Scan0 + y * data.Stride, bgra.Length);
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        return bmp;
    }

    sealed class GauntletSurface : DoubleBufferedControl
    {
        private static readonly string[] FooterLabels = ["likes", "replies", "shares"];
        private static readonly SolidBrush LayerBg = new(Look.Argb(0xC01E293B));
        private static readonly SolidBrush NestedBg = new(Look.Argb(0xE6FFFFFF));

        private readonly Tier _tier;
        private readonly Ticker[] _tickers;
        private readonly Post[] _posts;
        private readonly Bitmap[] _avatars;
        private readonly Pen[] _sparkPens;
        private readonly Color[] _sparkColors;
        private readonly PointF[] _sparkLinePts = new PointF[SparkPoints];
        private readonly PointF[] _sparkAreaPts = new PointF[SparkPoints + 2];
        private int _frame;

        public GauntletSurface(
            Tier tier,
            Ticker[] tickers,
            Post[] posts,
            Bitmap[] avatars,
            Pen[] sparkPens,
            Color[] sparkColors)
        {
            _tier = tier;
            _tickers = tickers;
            _posts = posts;
            _avatars = avatars;
            _sparkPens = sparkPens;
            _sparkColors = sparkColors;
            BackColor = Look.GauntletBgColor;
        }

        public void Advance(int frame)
        {
            _frame = frame;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillRectangle(Look.GauntletBg, ClientRectangle);

            float s = _tier.Scale;
            float contentW = MathF.Round(Width * WidthFraction(_frame));
            if (contentW < 20f) contentW = Width;

            // 1. Ticker strip
            float tickerHeight = DrawTickerStrip(g, contentW, s);

            // 2. Virtualized scrolling list area
            var listClip = new RectangleF(0, tickerHeight, contentW, Math.Max(1f, Height - tickerHeight));
            var saved = g.Save();
            g.SetClip(listClip);

            float scrollY = _frame * ScrollPerFrame;
            float cardRowH = MathF.Max(42f, 200f * s);
            float clusterH = MathF.Max(26f, (_tier.Depth + 1) * (14f * s + 3f * s) + 12f * s);
            float blockH = CardRowsPerCluster * cardRowH + clusterH;
            float yStart = tickerHeight + 8f * s;

            int firstBlock = Math.Max(0, (int)(scrollY / blockH) - 1);
            int lastBlock = (int)((scrollY + listClip.Height) / blockH) + 1;

            for (int block = firstBlock; block <= lastBlock; block++)
            {
                float blockTop = yStart + block * blockH - scrollY;
                for (int r = 0; r < CardRowsPerCluster; r++)
                {
                    float rowTop = blockTop + r * cardRowH;
                    if (rowTop + cardRowH < listClip.Top || rowTop > listClip.Bottom) continue;
                    int firstCard = (block * CardRowsPerCluster + r) * _tier.Columns;
                    DrawCardRow(g, firstCard, rowTop, contentW, cardRowH - 8f * s, s);
                }

                float clusterTop = blockTop + CardRowsPerCluster * cardRowH;
                if (clusterTop + clusterH >= listClip.Top && clusterTop <= listClip.Bottom)
                {
                    DrawCluster(g, block, 8f * s, clusterTop, contentW - 16f * s, clusterH - 8f * s, s);
                }
            }

            // 3. Stacked translucent tilted layers over the list
            for (int layer = 0; layer < _tier.Layers; layer++)
            {
                DrawStackedLayer(g, layer, tickerHeight);
            }

            g.Restore(saved);
        }

        private float DrawTickerStrip(Graphics g, float contentW, float s)
        {
            float pad = 6f * s;
            float gap = 4f * s;
            float tileH = MathF.Max(8f, 18f * s);
            float tileW = MathF.Max(28f, 118f * s);
            int perRow = Math.Max(1, (int)MathF.Floor((contentW - pad * 2f + gap) / (tileW + gap)));
            int rows = (_tickers.Length + perRow - 1) / perRow;
            float panelH = pad * 2f + rows * tileH + Math.Max(0, rows - 1) * gap;
            g.FillRectangle(Look.Panel, 0, 0, contentW, panelH);

            var symFont = Look.GetFont(10 * s, bold: true);
            var valFont = Look.GetFont(10 * s, bold: false);

            for (int i = 0; i < _tickers.Length; i++)
            {
                int r = i / perRow;
                int c = i % perRow;
                float x = pad + c * (tileW + gap);
                float y = pad + r * (tileH + gap);
                var rect = new RectangleF(x, y, tileW, tileH);
                Look.FillRoundedRect(g, Look.White, rect, 6f * s);

                var q = _tickers[i];
                int cents = TickerCents(q, _frame);
                float ix = x + 4f * s;
                float iy = y + 2f * s;
                g.DrawString(q.Symbol, symFont, Look.Ink, ix, iy, Look.TightFormat);
                g.DrawString(CentsText(cents), valFont, Look.Body, ix + 28f * s, iy, Look.TightFormat);
                g.DrawString(ChangeText(q, cents), valFont, cents >= q.BaseCents ? Look.Up : Look.Down, ix + 62f * s, iy, Look.TightFormat);

                float barW = 20f * s;
                float barH = MathF.Max(1.5f, 4f * s);
                float barX = rect.Right - barW - 4f * s;
                float barY = y + (tileH - barH) * 0.5f;
                Look.FillRoundedRect(g, Look.Hairline, new RectangleF(barX, barY, barW, barH), 2f * s);
                float share = (float)Math.Clamp((cents - q.BaseCents + q.SwingCents) / (2.0 * q.SwingCents), 0, 1);
                if (share > 0)
                    Look.FillRoundedRect(g, Look.Palette[i % Look.Palette.Length], new RectangleF(barX, barY, barW * share, barH), 2f * s);
            }

            return panelH;
        }

        private void DrawCardRow(Graphics g, int firstCard, float top, float contentW, float rowH, float s)
        {
            float margin = 8f * s;
            float gap = 8f * s;
            float cardW = (contentW - margin * 2f - gap * (_tier.Columns - 1)) / _tier.Columns;
            if (cardW < 6f) return;

            for (int c = 0; c < _tier.Columns; c++)
            {
                int card = firstCard + c;
                float x = margin + c * (cardW + gap);
                DrawCard(g, _posts[card % PostCount], _avatars[card % AvatarCount], card, x, top, cardW, rowH, s);
            }
        }

        private void DrawCard(Graphics g, Post post, Bitmap avatar, int card, float x, float y, float w, float h, float s)
        {
            float rad = 12f * s;
            var cardRect = new RectangleF(x, y, w, h);
            Look.FillRoundedRect(g, Look.ShadowBrush, new RectangleF(x, y + s, w, h), rad);
            Look.FillRoundedRect(g, Look.White, cardRect, rad);
            Look.DrawRoundedRect(g, Look.HairlinePen, cardRect, rad);

            float pad = 10f * s;
            float ix = x + pad;
            float iy = y + pad;
            float iw = MathF.Max(4f, w - pad * 2f);

            // Header: circular avatar + title + subtitle
            float av = MathF.Max(6f, 32f * s);
            var avRect = new RectangleF(ix, iy, av, av);
            using (var circle = new GraphicsPath())
            {
                circle.AddEllipse(avRect);
                var prevClip = g.Clip;
                g.SetClip(circle, CombineMode.Intersect);
                g.DrawImage(avatar, avRect);
                g.Clip = prevClip;
            }

            float tx = ix + av + 8f * s;
            float tw = MathF.Max(2f, iw - av - 8f * s);
            var titleFont = Look.GetFont(13 * s, bold: true);
            var subFont = Look.GetFont(11 * s, bold: false);
            float titleH = MathF.Max(4f, 13f * s * 1.4f * 2f);
            g.DrawString(post.Title, titleFont, Look.Ink, new RectangleF(tx, iy, tw, titleH), Look.WrapFormat);
            var (firstTag, tagColor) = post.Tags[0];
            g.DrawString($"by {post.Author} · {firstTag}", subFont, Look.GradientEnd[tagColor],
                new RectangleF(tx, iy + titleH * 0.65f, tw, 11f * s * 1.4f), Look.EllipsisFormat);

            float cy = iy + MathF.Max(av, titleH + 8f * s) + 4f * s;

            // Body
            float bodyH = MathF.Max(6f, 12f * s * 1.4f * 3f);
            g.DrawString(post.Body, Look.GetFont(12 * s), Look.Body, new RectangleF(ix, cy, iw, bodyH), Look.WrapFormat);
            cy += bodyH + 4f * s;

            // Progress bar + percent
            int permille = ProgressPermille(card, _frame);
            float barH = MathF.Max(2f, 6f * s);
            float pctW = 28f * s;
            float barW = MathF.Max(4f, iw - pctW - 4f * s);
            Look.FillRoundedRect(g, Look.Hairline, new RectangleF(ix, cy, barW, barH), 3f * s);
            Look.FillRoundedRect(g, Look.Palette[card % Look.Palette.Length],
                new RectangleF(ix, cy, barW * (permille / 1000f), barH), 3f * s);
            g.DrawString($"{permille / 10}%", Look.GetFont(10 * s), Look.Muted,
                new RectangleF(ix + barW + 4f * s, cy - 2f * s, pctW, 12f * s), Look.TightFormat);
            cy += MathF.Max(barH, 10f * s) + 4f * s;

            // 48-point sparkline with gradient fill
            float sparkH = MathF.Max(6f, 36f * s);
            if (cy + sparkH < y + h - 10f * s)
            {
                float step = iw / (SparkPoints - 1);
                _sparkAreaPts[0] = new PointF(ix, cy + sparkH);
                for (int p = 0; p < SparkPoints; p++)
                {
                    var pt = new PointF(ix + p * step, cy + sparkH * (1f - SparkValue(card, p, _frame)));
                    _sparkLinePts[p] = pt;
                    _sparkAreaPts[p + 1] = pt;
                }
                _sparkAreaPts[SparkPoints + 1] = new PointF(ix + iw, cy + sparkH);

                var col = _sparkColors[post.Color];
                using (var grad = new LinearGradientBrush(
                    new PointF(ix, cy),
                    new PointF(ix, cy + sparkH),
                    Color.FromArgb(0x40, col),
                    Color.FromArgb(0x00, col)))
                {
                    g.FillPolygon(grad, _sparkAreaPts);
                }
                g.DrawLines(_sparkPens[post.Color], _sparkLinePts);
                cy += sparkH + 4f * s;
            }

            // Chips
            float chipH = MathF.Max(4f, 14f * s);
            float cx = ix;
            var chipFont = Look.GetFont(10 * s);
            for (int t = 0; t < post.Tags.Length; t++)
            {
                var (tagText, color) = post.Tags[t];
                float cw = MathF.Max(10f * s, tagText.Length * 6f * s + 12f * s);
                if (cx + cw > ix + iw) break;
                var cr = new RectangleF(cx, cy, cw, chipH);
                Look.FillRoundedRect(g, Look.ChipBg[color], cr, 8f * s);
                g.DrawString(tagText, chipFont, Look.GradientEnd[color], cr, Look.CenterFormat);
                cx += cw + 4f * s;
            }
            cy += chipH + 4f * s;

            // Footer 3 counters
            float colW = iw / 3f;
            var statFont = Look.GetFont(12 * s, bold: true);
            var lblFont = Look.GetFont(9 * s);
            for (int f = 0; f < 3; f++)
            {
                float fx = ix + f * colW;
                if (f > 0) g.DrawLine(Look.HairlinePen, fx, cy, fx, Math.Min(y + h - pad, cy + 20f * s));
                g.DrawString(post.Stats[f], statFont, Look.Ink, new RectangleF(fx, cy, colW, 12f * s), Look.CenterFormat);
                g.DrawString(FooterLabels[f], lblFont, Look.Muted, new RectangleF(fx, cy + 11f * s, colW, 10f * s), Look.CenterFormat);
            }

            // Tilting translucent HOT badge on every 5th card
            if (card % 5 == 0)
            {
                float bw = MathF.Max(14f * s, 28f * s);
                float bh = MathF.Max(6f * s, 14f * s);
                float bx = x + w - bw - 6f * s;
                float by = y + 6f * s;
                var state = g.Save();
                g.TranslateTransform(bx + bw * 0.5f, by + bh * 0.5f);
                g.RotateTransform(BadgeDegrees(card, _frame));
                var br = new RectangleF(-bw * 0.5f, -bh * 0.5f, bw, bh);
                Look.FillRoundedRect(g, Look.Palette[0], br, 8f * s);
                g.DrawString("HOT", Look.GetFont(9 * s, bold: true), Look.White, br, Look.CenterFormat);
                g.Restore(state);
            }
        }

        private void DrawCluster(Graphics g, int cluster, float x, float y, float w, float h, float s)
        {
            var font = Look.GetFont(9 * s);
            float curX = x, curY = y, curW = w, curH = h;
            int maxDraw = Math.Min(_tier.Depth, 24);
            for (int level = _tier.Depth; level >= _tier.Depth - maxDraw && curW > 6f && curH > 4f; level--)
            {
                Look.FillRoundedRect(g, Look.LevelBg[level % 2], new RectangleF(curX, curY, curW, curH), 4f * s);
                float chipW = (curW - 8f * s) / 3f;
                float chipH = MathF.Max(3f, 11f * s);
                for (int c = 0; c < 3; c++)
                {
                    var cr = new RectangleF(curX + 3f * s + c * (chipW + 2f * s), curY + s, chipW, chipH);
                    Look.FillRoundedRect(g, Look.Palette[(level + c + cluster) % Look.Palette.Length], cr, 2f * s);
                    if (chipH >= 5f)
                        g.DrawString($"C{cluster}.L{level}.{c}", font, Look.White, cr, Look.TightFormat);
                }
                curX += 3f * s;
                curY += chipH + 2f * s;
                curW -= 4f * s;
                curH -= chipH + 3f * s;
            }
        }

        private void DrawStackedLayer(Graphics g, int layer, float topOffset)
        {
            const float panelW = 220f;
            float cellsH = _tier.LayerRows * 25f;
            float panelH = 10f + 18f + 8f + cellsH + 8f + 46f + 10f;
            float lx = LayerX(layer, _frame);
            float ly = topOffset + LayerY(layer, _frame);
            float deg = LayerDegrees(layer, _frame);

            var outer = g.Save();
            g.TranslateTransform(lx + panelW * 0.5f, ly + panelH * 0.5f);
            g.RotateTransform(deg);
            g.TranslateTransform(-panelW * 0.5f, -panelH * 0.5f);

            Look.FillRoundedRect(g, LayerBg, new RectangleF(0, 0, panelW, panelH), 12f);
            g.DrawString($"Layer {layer + 1}", Look.GetFont(13, bold: true), Look.White, 10f, 10f, Look.TightFormat);

            var cellFont = Look.GetFont(9);
            float y = 34f;
            for (int r = 0; r < _tier.LayerRows; r++)
            {
                for (int c = 0; c < LayerColumns; c++)
                {
                    int cell = r * LayerColumns + c;
                    var cr = new RectangleF(10f + c * 25f, y + r * 25f, 22f, 22f);
                    Look.FillRoundedRect(g, Look.Palette[LayerCellColor(layer, cell)], cr, 4f);
                    g.DrawString($"{cell + 1}", cellFont, Look.White, cr, Look.CenterFormat);
                }
            }

            float ny = y + cellsH + 8f;
            var nestedRect = new RectangleF(10f, ny, panelW - 20f, 44f);
            var inner = g.Save();
            g.TranslateTransform(nestedRect.X + nestedRect.Width * 0.5f, nestedRect.Y + nestedRect.Height * 0.5f);
            g.RotateTransform(-deg);
            g.TranslateTransform(-nestedRect.Width * 0.5f, -nestedRect.Height * 0.5f);
            Look.FillRoundedRect(g, NestedBg, new RectangleF(0, 0, nestedRect.Width, nestedRect.Height), 8f);
            g.DrawString($"Nested in layer {layer + 1}", Look.GetFont(11, bold: true), Look.Ink, 8f, 6f, Look.TightFormat);
            g.DrawString("Tilts against its panel", Look.GetFont(11), Look.Body, 8f, 22f, Look.TightFormat);
            g.Restore(inner);

            g.Restore(outer);
        }
    }
}
