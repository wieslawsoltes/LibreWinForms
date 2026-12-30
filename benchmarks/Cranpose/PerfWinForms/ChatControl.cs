using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PerfCompare;

namespace PerfWinForms;

sealed class ChatFeed
{
    private readonly BlockingCollection<ChatToken>? _tokens;
    private int _inlineCount;

    public ChatFeed()
    {
        if (!OperatingSystem.IsBrowser())
        {
            _tokens = new(ChatData.TokensPerFrame * 4);
            new Thread(Run) { IsBackground = true, Name = "chat-data" }.Start();
        }
    }

    private void Run()
    {
        int count = 0;
        while (true)
        {
            count += 1;
            _tokens!.Add(ChatData.TokenAfter(count));
        }
    }

    public bool TryTake(out ChatToken token)
    {
        if (_tokens is not null)
        {
            return _tokens.TryTake(out token);
        }

        _inlineCount += 1;
        token = ChatData.TokenAfter(_inlineCount);
        return true;
    }
}

static class WinChatAssets
{
    public static readonly Lazy<Bitmap[]> Gif = new(() =>
    {
        byte[] gifBytes;
        string diskPath = Path.Combine(Launch.ChatFolder, "spin.gif");
        if (File.Exists(diskPath))
        {
            gifBytes = File.ReadAllBytes(diskPath);
        }
        else
        {
            var asm = typeof(WinChatAssets).Assembly;
            string? resName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("spin.gif", StringComparison.OrdinalIgnoreCase));
            if (resName is null)
                throw new FileNotFoundException("spin.gif not found on disk or embedded resources.", diskPath);
            using Stream s = asm.GetManifestResourceStream(resName)!;
            gifBytes = new byte[s.Length];
            s.ReadExactly(gifBytes);
        }
        var (w, h, frames) = ChatGif.Decode(gifBytes);
        return frames.Select(rgba =>
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            var rect = new Rectangle(0, 0, w, h);
            var data = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                var bgra = new byte[w * 4];
                for (int y = 0; y < h; y++)
                {
                    int src = y * w * 4;
                    for (int x = 0; x < w; x++)
                    {
                        bgra[x * 4] = rgba[src + x * 4 + 2];
                        bgra[x * 4 + 1] = rgba[src + x * 4 + 1];
                        bgra[x * 4 + 2] = rgba[src + x * 4];
                        bgra[x * 4 + 3] = rgba[src + x * 4 + 3];
                    }
                    Marshal.Copy(bgra, 0, data.Scan0 + y * data.Stride, bgra.Length);
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            return bmp;
        }).ToArray();
    });
}

public sealed class ChatControl : DoubleBufferedControl, IPerfWinFormsScreen
{
    private readonly ChatFeed _feed = new();
    private readonly ChatListSurface _list;
    private readonly StatusBarControl _status;

    public ChatControl()
    {
        BackColor = Look.Argb(ChatData.BackgroundArgb);
        _status = new StatusBarControl { Dock = DockStyle.Bottom, Height = (int)ChatData.StatusHeight };
        _list = new ChatListSurface { Dock = DockStyle.Fill };
        Controls.Add(_list);
        Controls.Add(_status);
    }

    public void OnAnimationFrame(int frame)
    {
        ChatToken? last = null;
        for (int taken = 0; taken < ChatData.TokensPerFrame && _feed.TryTake(out var token); taken++)
            last = token;

        string? statusText = null;
        if (last is { } arrived)
        {
            statusText = ChatData.Status(arrived);
            _list.UpdateToken(arrived, frame);
        }
        else
        {
            _list.UpdateGif(frame);
        }
        _status.UpdateStatus(frame, statusText);
    }

    sealed class ChatListSurface : DoubleBufferedControl
    {
        private static readonly SolidBrush BgBrush = new(Look.Argb(ChatData.BackgroundArgb));
        private static readonly SolidBrush UserBrush = new(Look.Argb(ChatData.UserArgb));
        private static readonly SolidBrush PanelBrush = new(Look.Argb(ChatData.PanelArgb));
        private static readonly SolidBrush KeywordBrush = new(Look.Argb(ChatData.CodeArgb(CodeKind.Keyword)));
        private static readonly SolidBrush TextBrush = new(Look.Argb(ChatData.CodeArgb(CodeKind.Text)));
        private static readonly SolidBrush NumBrush = new(Look.Argb(ChatData.CodeArgb(CodeKind.Number)));
        private static readonly SolidBrush CommentBrush = new(Look.Argb(ChatData.CodeArgb(CodeKind.Comment)));

        private int _lastBlock = -1;
        private int _lastShown;
        private int _frame;

        public ChatListSurface() => BackColor = Look.Argb(ChatData.BackgroundArgb);

        public void UpdateToken(ChatToken token, int frame)
        {
            _lastBlock = token.Block;
            _lastShown = token.Shown;
            _frame = frame;
            Invalidate();
        }

        public void UpdateGif(int frame)
        {
            _frame = frame;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.FillRectangle(BgBrush, e.ClipRectangle);
            if (_lastBlock < 0) return;

            float pad = 8f;
            float w = Width - pad * 2f;
            float y = Height - pad;

            // Render bottom-up from the latest block so the list stays pinned to the end.
            for (int blockIndex = _lastBlock; blockIndex >= 0 && y > -40f; blockIndex--)
            {
                int shown = blockIndex == _lastBlock ? _lastShown : int.MaxValue;
                var block = ChatData.Turn[blockIndex % ChatData.Turn.Length];
                float bh = MeasureBlock(g, block, blockIndex, shown, w);
                y -= bh;
                if (y + bh >= 0)
                    DrawBlock(g, block, blockIndex, shown, pad, y, w, bh);
                y -= 8f;
            }
        }

        private float MeasureBlock(Graphics g, ChatBlock block, int blockIndex, int shown, float w)
        {
            switch (block.Kind)
            {
                case ChatKind.User:
                    return g.MeasureString(block.Text, Look.GetFont(ChatData.Text), (int)(w - 24)).Height + 12f;
                case ChatKind.Heading:
                case ChatKind.Paragraph:
                {
                    int now = ChatData.ShownChars(block.Text, shown);
                    string text = $"{ChatData.TurnLabel(ChatData.TurnOf(blockIndex))} {block.Text.AsSpan(0, now)}";
                    var font = Look.GetFont(block.Kind == ChatKind.Heading ? ChatData.HeadingText : ChatData.Text, block.Kind == ChatKind.Heading);
                    return g.MeasureString(text, font, (int)w).Height + 2f;
                }
                case ChatKind.Code:
                {
                    int now = ChatData.ShownChars(block.Text, shown);
                    string text = $"// {ChatData.TurnLabel(ChatData.TurnOf(blockIndex))}\n{block.Text.AsSpan(0, now)}";
                    return g.MeasureString(text, Look.GetFont(ChatData.CodeText, mono: true), (int)(w - 16)).Height + 16f;
                }
                case ChatKind.Table:
                    return Math.Min(shown, block.Rows!.Length) * 20f;
                case ChatKind.Gif:
                    return ChatData.GifSize;
                default:
                    return 28f;
            }
        }

        private void DrawBlock(Graphics g, ChatBlock block, int blockIndex, int shown, float x, float y, float w, float h)
        {
            switch (block.Kind)
            {
                case ChatKind.User:
                {
                    var rect = new RectangleF(x + 24f, y, w - 24f, h);
                    Look.FillRoundedRect(g, UserBrush, rect, 10f);
                    g.DrawString(block.Text, Look.GetFont(ChatData.Text), Look.White,
                        new RectangleF(rect.X + 10f, rect.Y + 6f, rect.Width - 20f, rect.Height - 12f), Look.WrapFormat);
                    break;
                }
                case ChatKind.Heading:
                case ChatKind.Paragraph:
                {
                    int now = ChatData.ShownChars(block.Text, shown);
                    string text = $"{ChatData.TurnLabel(ChatData.TurnOf(blockIndex))} {block.Text.AsSpan(0, now)}";
                    var font = Look.GetFont(block.Kind == ChatKind.Heading ? ChatData.HeadingText : ChatData.Text, block.Kind == ChatKind.Heading);
                    g.DrawString(text, font, Look.White, new RectangleF(x, y, w, h), Look.WrapFormat);
                    break;
                }
                case ChatKind.Code:
                {
                    Look.FillRoundedRect(g, PanelBrush, new RectangleF(x, y, w, h), 6f);
                    int now = ChatData.ShownChars(block.Text, shown);
                    var mono = Look.GetFont(ChatData.CodeText, mono: true);
                    string head = $"// {ChatData.TurnLabel(ChatData.TurnOf(blockIndex))}";
                    g.DrawString(head, mono, CommentBrush, x + 8f, y + 8f, Look.TightFormat);
                    string visible = block.Text[..now];
                    g.DrawString(visible, mono, TextBrush, new RectangleF(x + 8f, y + 22f, w - 16f, Math.Max(4f, h - 26f)), Look.WrapFormat);
                    break;
                }
                case ChatKind.Table:
                {
                    int count = Math.Min(shown, block.Rows!.Length);
                    float colW = (w - 12f) / 4f;
                    for (int r = 0; r < count; r++)
                    {
                        float ry = y + r * 20f;
                        if (r == 0 || r % 2 == 1)
                            g.FillRectangle(PanelBrush, x, ry, w, 20f);
                        var font = Look.GetFont(ChatData.CodeText, bold: r == 0);
                        for (int c = 0; c < block.Rows[r].Length; c++)
                            g.DrawString(block.Rows[r][c], font, Look.White, new RectangleF(x + 6f + c * colW, ry + 3f, colW, 16f), Look.TightFormat);
                    }
                    break;
                }
                case ChatKind.Gif:
                {
                    var frames = WinChatAssets.Gif.Value;
                    var bmp = frames[ChatData.GifFrame(_frame, frames.Length)];
                    g.DrawImage(bmp, x, y, ChatData.GifSize, ChatData.GifSize);
                    break;
                }
                case ChatKind.Buttons:
                {
                    float bx = x;
                    var font = Look.GetFont(ChatData.Text, bold: true);
                    foreach (var label in block.Labels!)
                    {
                        float bw = g.MeasureString(label, font).Width + 20f;
                        var br = new RectangleF(bx, y, bw, 26f);
                        Look.FillRoundedRect(g, UserBrush, br, 6f);
                        g.DrawString(label, font, Look.White, br, Look.CenterFormat);
                        bx += bw + 8f;
                    }
                    break;
                }
            }
        }
    }

    sealed class StatusBarControl : DoubleBufferedControl
    {
        private static readonly SolidBrush PanelBrush = new(Look.Argb(ChatData.PanelArgb));
        private static readonly Pen RingBgPen = new(Look.Argb(0xFF3B4A7A), 2f);
        private static readonly Pen Arc1Pen = new(Look.Argb(0xFF14B8A6), 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        private static readonly Pen Arc2Pen = new(Look.Argb(0xFF3B82F6), 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        private static readonly Color DimColor = Look.Argb(ChatData.ShimmerDimArgb);
        private static readonly Color BrightColor = Look.Argb(ChatData.ShimmerBrightArgb);

        private int _frame;
        private string _status = "Reading… (000000 tokens)";

        public StatusBarControl() => BackColor = Look.Argb(ChatData.PanelArgb);

        public void UpdateStatus(int frame, string? text)
        {
            _frame = frame;
            if (text is not null) _status = text;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillRectangle(PanelBrush, ClientRectangle);

            // Rotating SVG-equivalent progress spinner
            float cx = 8f + ChatData.SpinnerSize * 0.5f;
            float cy = Height * 0.5f;
            var saved = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(_frame * ChatData.SpinDegrees);
            var r = new RectangleF(-6f, -6f, 12f, 12f);
            g.DrawEllipse(RingBgPen, r);
            g.DrawArc(Arc1Pen, r, -90, 90);
            g.DrawArc(Arc2Pen, r, 0, 90);
            g.Restore(saved);

            // Shimmer gradient text
            float start = _frame * ChatData.ShimmerStep % ChatData.ShimmerSpan;
            using var shimmer = new LinearGradientBrush(
                new PointF(start, 0),
                new PointF(start + ChatData.ShimmerSpan, 0),
                DimColor,
                DimColor);
            shimmer.InterpolationColors = new ColorBlend
            {
                Colors = [DimColor, BrightColor, DimColor],
                Positions = [0f, 0.5f, 1f],
            };
            shimmer.WrapMode = WrapMode.Tile;

            var sf = new StringFormat(Look.TightFormat) { LineAlignment = StringAlignment.Center };
            g.DrawString(_status, Look.GetFont(ChatData.Text), shimmer, new RectangleF(30f, 0, Width - 38f, Height), sf);
        }
    }
}
