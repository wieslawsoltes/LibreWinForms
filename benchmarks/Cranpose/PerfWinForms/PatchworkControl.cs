using System.Drawing;
using System.Windows.Forms;
using PerfCompare;
using static PerfCompare.PatchworkData;

namespace PerfWinForms;

sealed record WinPatchGrid(PatchTiles Tiles, float Width, float Height)
{
    public float TileWidth => Tiles.Width;
    public float TileHeight => Tiles.Height;

    public static PointF Cell(int index, int columns, float width, float height) =>
        new(Gap + index % columns * (width + Gap), Gap + index / columns * (height + Gap));
}

public sealed class PatchworkControl : DoubleBufferedControl, IPerfWinFormsScreen
{
    const float AreaWidth = (float)WallData.DesktopWidth;
    const float AreaHeight = (float)(WallData.DesktopHeight - WallData.TopBarHeight - WallData.ClockHeight);

    private readonly ClockBar _clock;
    private readonly List<IPerfWinFormsScreen> _animated = [];

    public PatchworkControl(int tierIndex)
    {
        var tier = WallData.Tier(tierIndex);
        float patchW = MathF.Floor((AreaWidth - ChatData.Width) / PatchColumns);
        float patchH = MathF.Floor(AreaHeight / PatchRows);
        var grid = new WinPatchGrid(Tiles((float)tier.Width, (float)tier.Height, patchW, patchH), patchW, patchH);

        BackColor = Look.WallBgColor;
        var topBar = new TopBarControl("Patchwork");
        _clock = new ClockBar
        {
            Location = new Point(0, (int)WallData.TopBarHeight),
            Size = new Size((int)AreaWidth, (int)WallData.ClockHeight),
        };

        int bodyY = (int)(WallData.TopBarHeight + WallData.ClockHeight);
        SuspendLayout();
        Controls.Add(topBar);
        Controls.Add(_clock);

        for (int index = 0; index < PatchColumns * PatchRows; index++)
        {
            var patch = Build((Patch)index, grid);
            patch.Location = new Point((int)(index % PatchColumns * patchW), bodyY + (int)(index / PatchColumns * patchH));
            patch.Size = new Size((int)patchW, (int)patchH);
            Controls.Add(patch);
            if (patch is IPerfWinFormsScreen anim) _animated.Add(anim);
        }

        var chat = new ChatControl
        {
            Location = new Point((int)(AreaWidth - ChatData.Width), bodyY),
            Size = new Size((int)ChatData.Width, (int)AreaHeight),
        };
        Controls.Add(chat);
        _animated.Add(chat);
        ResumeLayout(false);
    }

    public void OnAnimationFrame(int frame)
    {
        _clock.SetFrame(frame);
        foreach (var item in _animated) item.OnAnimationFrame(frame);
    }

    private static Control Build(Patch patch, WinPatchGrid grid) => patch switch
    {
        Patch.Still => new StillPatch(grid),
        Patch.Charts => new ChartsPatch(grid),
        Patch.Recolor => new RecolorPatch(grid),
        Patch.Cards => new CardsPatch(grid),
        Patch.Reorder => new ReorderPatch(grid),
        Patch.Deep => new DeepPatch(grid),
        Patch.Scroll => new ScrollPatch(grid),
        Patch.Paragraph => new ParagraphPatch(grid),
        _ => new PilePatch(grid),
    };

    sealed class ClockBar : DoubleBufferedControl
    {
        private string _text = WallData.Clock(0);
        public ClockBar() => BackColor = Look.WallBgColor;

        public void SetFrame(int frame)
        {
            _text = WallData.Clock(frame);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.FillRectangle(Look.WallBg, ClientRectangle);
            var sf = new StringFormat(Look.TightFormat) { LineAlignment = StringAlignment.Center };
            g.DrawString(_text, Look.GetFont(WallData.ClockText), Look.White, new RectangleF(8, 0, Width - 16, Height), sf);
        }
    }

    sealed class StillPatch(WinPatchGrid grid) : DoubleBufferedControl
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.FillRectangle(Look.WallBg, e.ClipRectangle);
            float pad = grid.TileHeight * 0.06f;
            for (int i = 0; i < grid.Tiles.Count; i++)
            {
                var pt = WinPatchGrid.Cell(i, grid.Tiles.Columns, grid.TileWidth, grid.TileHeight);
                var rect = new RectangleF(pt.X, pt.Y, grid.TileWidth, grid.TileHeight);
                if (!rect.IntersectsWith(e.ClipRectangle)) continue;
                Look.DrawTile(g, rect, i, Look.Palette[i % Look.Palette.Length], grid.TileHeight, pad);
            }
        }
    }

    sealed class ChartsPatch : DoubleBufferedControl
    {
        private readonly (PointF[] Points, Pen Pen)[] _lines;

        public ChartsPatch(WinPatchGrid grid)
        {
            BackColor = Look.WallBgColor;
            var (cols, rows) = Pairs(grid.Tiles.Columns, grid.Tiles.Rows);
            float w = PatchworkData.Double(grid.TileWidth);
            float h = PatchworkData.Double(grid.TileHeight);
            _lines = new (PointF[], Pen)[cols * rows];
            for (int i = 0; i < _lines.Length; i++)
            {
                var origin = WinPatchGrid.Cell(i, cols, w, h);
                float step = w / (ChartPoints - 1);
                var pts = new PointF[ChartPoints];
                for (int p = 0; p < ChartPoints; p++)
                    pts[p] = new PointF(origin.X + p * step, origin.Y + h * (1f - ChartValue(i, p)));
                _lines[i] = (pts, Look.PalettePens[ChartColor(i)]);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.FillRectangle(Look.WallBg, e.ClipRectangle);
            foreach (var (pts, pen) in _lines)
                g.DrawLines(pen, pts);
        }
    }

    sealed class RecolorPatch : DoubleBufferedControl, IPerfWinFormsScreen
    {
        private readonly WinPatchGrid _grid;
        private readonly InTurn _turn;
        private int _frame;

        public RecolorPatch(WinPatchGrid grid)
        {
            _grid = grid;
            _turn = grid.Tiles.InTurn;
            BackColor = Look.WallBgColor;
        }

        public void OnAnimationFrame(int frame)
        {
            _frame = frame;
            int row = _turn.ChangedRow(frame);
            int y = Math.Max(0, (int)MathF.Floor(Gap + row * (_grid.TileHeight + Gap)) - 1);
            int h = (int)MathF.Ceiling(_grid.TileHeight) + 2;
            Invalidate(new Rectangle(0, y, Width, h));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var clip = e.ClipRectangle;
            g.FillRectangle(Look.WallBg, clip);
            float strideY = _grid.TileHeight + Gap;
            int firstRow = Math.Max(0, (int)MathF.Floor((clip.Top - Gap) / strideY));
            int lastRow = Math.Min(_grid.Tiles.Rows - 1, (int)MathF.Ceiling((clip.Bottom - Gap) / strideY));
            float pad = _grid.TileHeight * 0.06f;

            for (int r = firstRow; r <= lastRow; r++)
            {
                for (int c = 0; c < _grid.Tiles.Columns; c++)
                {
                    int index = r * _grid.Tiles.Columns + c;
                    var pt = WinPatchGrid.Cell(index, _grid.Tiles.Columns, _grid.TileWidth, _grid.TileHeight);
                    var rect = new RectangleF(pt.X, pt.Y, _grid.TileWidth, _grid.TileHeight);
                    Look.DrawTile(g, rect, index, Look.Palette[RecolorColor(index, _frame, _turn)], _grid.TileHeight, pad);
                }
            }
        }
    }

    sealed class CardsPatch : DoubleBufferedControl, IPerfWinFormsScreen
    {
        private readonly WinPatchGrid _grid;
        private readonly Cards _cards;
        private readonly PatchCardControl?[] _placed;
        private readonly Dictionary<int, PatchCardControl> _shown = [];
        private readonly Stack<PatchCardControl> _spare = [];
        private int _move = -1;

        public CardsPatch(WinPatchGrid grid)
        {
            _grid = grid;
            _cards = Cards.Of(grid.Tiles.Columns, grid.Tiles.Rows, grid.TileHeight, grid.Height);
            _placed = new PatchCardControl?[_cards.Places];
            BackColor = Look.WallBgColor;
            Show(0);
        }

        public void OnAnimationFrame(int frame) => Show(frame);

        private void Show(int frame)
        {
            int moves = frame / CardFrames;
            if (moves != _move)
            {
                _move = moves;
                Place(moves * CardFrames);
            }
            for (int place = 0; place < _placed.Length; place++)
            {
                if (_placed[place] is { } card)
                {
                    int top = (int)MathF.Round(_cards.Place(place, frame)?.Top ?? -_cards.Height);
                    if (card.Top != top) card.Top = top;
                }
            }
        }

        private void Place(int begun)
        {
            var ids = new int?[_placed.Length];
            for (int p = 0; p < ids.Length; p++) ids[p] = _cards.Place(p, begun)?.Id;

            foreach (var (id, card) in _shown.ToArray())
            {
                if (ids.Contains(id)) continue;
                _shown.Remove(id);
                Controls.Remove(card);
                _spare.Push(card);
            }

            for (int p = 0; p < ids.Length; p++)
            {
                if (ids[p] is not { } id)
                {
                    _placed[p] = null;
                    continue;
                }
                if (!_shown.TryGetValue(id, out var card))
                {
                    card = _spare.Count > 0 ? _spare.Pop() : new PatchCardControl(_grid, _cards);
                    card.Bind(id);
                    _shown[id] = card;
                    Controls.Add(card);
                }
                card.BringToFront();
                _placed[p] = card;
            }
        }
    }

    sealed class PatchCardControl : DoubleBufferedControl
    {
        private readonly WinPatchGrid _grid;
        private readonly Cards _cards;
        private int _id;

        public PatchCardControl(WinPatchGrid grid, Cards cards)
        {
            _grid = grid;
            _cards = cards;
            BackColor = Look.WallBgColor;
            Location = new Point((int)Gap, 0);
            Size = new Size((int)MathF.Ceiling(ReorderWidth(cards.Columns, grid.TileWidth)), (int)MathF.Ceiling(cards.Height));
        }

        public void Bind(int id)
        {
            if (_id == id && Width > 0) return;
            _id = id;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.FillRectangle(Look.WallBg, e.ClipRectangle);
            float pad = _grid.TileHeight * 0.06f;
            var headerRect = new RectangleF(0, 0, Width, _grid.TileHeight);
            Look.FillRoundedRect(g, Look.GradientEnd[_id % Look.GradientEnd.Length], headerRect, (float)WallData.Corner);
            if (_grid.TileHeight >= 3.5f)
            {
                g.DrawString(CardTitle(_id), Look.GetFont(_grid.TileHeight * 0.30f, bold: true), Look.White,
                    new RectangleF(pad, pad, Width - pad * 2f, _grid.TileHeight), Look.TightFormat);
            }

            for (int r = 0; r < _cards.Rows; r++)
            {
                float y = _grid.TileHeight + Gap + r * (_grid.TileHeight + Gap);
                for (int c = 0; c < _cards.Columns; c++)
                {
                    int tile = r * _cards.Columns + c;
                    int index = CardTile(_id, tile, _cards.Tiles);
                    float x = c * (_grid.TileWidth + Gap);
                    var rect = new RectangleF(x, y, _grid.TileWidth, _grid.TileHeight);
                    Look.DrawTile(g, rect, index, Look.Palette[index % Look.Palette.Length], _grid.TileHeight, pad);
                }
            }
        }
    }

    sealed class ReorderPatch : DoubleBufferedControl, IPerfWinFormsScreen
    {
        private readonly WinPatchGrid _grid;
        private readonly int[] _order;
        private int _swapped = -1;

        public ReorderPatch(WinPatchGrid grid)
        {
            _grid = grid;
            int count = ReorderCount(grid.Tiles.Count);
            _order = Enumerable.Range(0, count).ToArray();
            BackColor = Look.WallBgColor;
            OnAnimationFrame(0);
        }

        public void OnAnimationFrame(int frame)
        {
            if (_order.Length < 2) return;
            int swap = ReorderSwap(frame, _order.Length);
            if (swap == _swapped) return;
            if (_swapped >= 0) (_order[_swapped], _order[_swapped + 1]) = (_order[_swapped + 1], _order[_swapped]);
            (_order[swap], _order[swap + 1]) = (_order[swap + 1], _order[swap]);
            _swapped = swap;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.FillRectangle(Look.WallBg, e.ClipRectangle);
            float x = Gap, y = Gap;
            float pad = _grid.TileHeight * 0.06f;
            for (int i = 0; i < _order.Length; i++)
            {
                int item = _order[i];
                float w = ReorderWidth(ReorderUnits(item), _grid.TileWidth);
                if (x > Gap && x + w > Width - Gap)
                {
                    x = Gap;
                    y += _grid.TileHeight + Gap;
                    if (y > Height) break;
                }
                var rect = new RectangleF(x, y, w, _grid.TileHeight);
                Look.DrawTile(g, rect, item, Look.Palette[item % Look.Palette.Length], _grid.TileHeight, pad);
                x += w + Gap;
            }
        }
    }

    sealed class DeepPatch : DoubleBufferedControl, IPerfWinFormsScreen
    {
        private readonly WinPatchGrid _grid;
        private readonly InTurn _turn;
        private readonly float _w;
        private readonly float _h;
        private int _frame;

        public DeepPatch(WinPatchGrid grid)
        {
            _grid = grid;
            var (cols, rows) = Pairs(grid.Tiles.Columns, grid.Tiles.Rows);
            _turn = new InTurn(cols, rows);
            _w = PatchworkData.Double(grid.TileWidth);
            _h = PatchworkData.Double(grid.TileHeight);
            BackColor = Look.WallBgColor;
        }

        public void OnAnimationFrame(int frame)
        {
            _frame = frame;
            int row = _turn.ChangedRow(frame);
            int y = Math.Max(0, (int)MathF.Floor(Gap + row * (_h + Gap)) - 1);
            Invalidate(new Rectangle(0, y, Width, (int)MathF.Ceiling(_h) + 2));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var clip = e.ClipRectangle;
            g.FillRectangle(Look.WallBg, clip);
            float padStep = _grid.TileHeight * 0.06f;
            float strideY = _h + Gap;
            int firstRow = Math.Max(0, (int)MathF.Floor((clip.Top - Gap) / strideY));
            int lastRow = Math.Min(_turn.Rows - 1, (int)MathF.Ceiling((clip.Bottom - Gap) / strideY));
            var font = Look.GetFont(_grid.TileHeight * 0.30f, bold: true);

            for (int r = firstRow; r <= lastRow; r++)
            {
                for (int c = 0; c < _turn.Columns; c++)
                {
                    int index = r * _turn.Columns + c;
                    var pt = WinPatchGrid.Cell(index, _turn.Columns, _w, _h);
                    for (int level = 0; level < Depth; level++)
                    {
                        float inset = level * padStep;
                        float bw = _w - inset * 2f;
                        float bh = _h - inset * 2f;
                        if (bw <= 0 || bh <= 0) break;
                        g.FillRectangle(Look.Palette[DeepColor(index, level)], pt.X + inset, pt.Y + inset, bw, bh);
                    }
                    if (_grid.TileHeight >= 3.5f)
                    {
                        float inner = Depth * padStep;
                        g.DrawString(DeepNumber(index, _frame, _turn).ToString("D3"), font, Look.White,
                            pt.X + inner, pt.Y + inner, Look.TightFormat);
                    }
                }
            }
        }
    }

    sealed class ScrollPatch : DoubleBufferedControl, IPerfWinFormsScreen
    {
        private readonly WinPatchGrid _grid;
        private readonly int _total;
        private readonly int _visible;
        private int _firstRow;

        public ScrollPatch(WinPatchGrid grid)
        {
            _grid = grid;
            _total = ScrollRows(grid.Tiles.Columns);
            _visible = grid.Tiles.Rows;
            BackColor = Look.WallBgColor;
        }

        public void OnAnimationFrame(int frame)
        {
            _firstRow = ScrollFirst(frame, _total, _visible);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.FillRectangle(Look.WallBg, e.ClipRectangle);
            float pad = _grid.TileHeight * 0.06f;
            for (int r = 0; r <= _visible; r++)
            {
                int rowIndex = _firstRow + r;
                if (rowIndex >= _total) break;
                float y = Gap + r * (_grid.TileHeight + Gap);
                if (y > Height) break;
                for (int c = 0; c < _grid.Tiles.Columns; c++)
                {
                    int index = rowIndex * _grid.Tiles.Columns + c;
                    float x = Gap + c * (_grid.TileWidth + Gap);
                    var rect = new RectangleF(x, y, _grid.TileWidth, _grid.TileHeight);
                    Look.DrawTile(g, rect, index, Look.Palette[index % Look.Palette.Length], _grid.TileHeight, pad);
                }
            }
        }
    }

    sealed class ParagraphPatch : DoubleBufferedControl, IPerfWinFormsScreen
    {
        private readonly WinPatchGrid _grid;
        private readonly char[] _characters;
        private readonly int _words;
        private string _text;
        private int _changed;

        public ParagraphPatch(WinPatchGrid grid)
        {
            _grid = grid;
            _words = ParagraphWords(grid.Tiles.Count);
            _text = Paragraph(0, _words);
            _characters = _text.ToCharArray();
            _changed = ParagraphChanged(0, _words);
            BackColor = Look.WallBgColor;
        }

        public void OnAnimationFrame(int frame)
        {
            _changed.TryFormat(_characters.AsSpan(_changed * 6, 5), out _, "D5");
            _changed = ParagraphChanged(frame, _words);
            (frame % 100_000).TryFormat(_characters.AsSpan(_changed * 6, 5), out _, "D5");
            _text = new string(_characters);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.FillRectangle(Look.WallBg, e.ClipRectangle);
            var font = Look.GetFont(_grid.TileHeight * 0.30f);
            g.DrawString(_text, font, Look.White, new RectangleF(Gap, Gap, Width - 2 * Gap, Height - 2 * Gap), Look.WrapFormat);
        }
    }

    sealed class PilePatch : DoubleBufferedControl, IPerfWinFormsScreen
    {
        private static readonly SolidBrush[] Translucent = PerfData.PaletteArgb
            .Select(argb => new SolidBrush(Look.Argb((argb & 0xFFFFFF) | ((uint)PileAlpha << 24))))
            .ToArray();
        private static readonly SolidBrush Opaque = new(Look.Argb(PileOpaqueArgb));

        private readonly WinPatchGrid _grid;
        private readonly int _cols;
        private readonly int _rows;
        private readonly float _w;
        private readonly float _h;
        private int _opaque;

        public PilePatch(WinPatchGrid grid)
        {
            _grid = grid;
            (_cols, _rows) = PileGrid(grid.Tiles.Columns, grid.Tiles.Rows);
            _w = PatchworkData.Double(grid.TileWidth);
            _h = PatchworkData.Double(grid.TileHeight);
            _opaque = PileOpaque(0, _cols * _rows);
            BackColor = Look.WallBgColor;
        }

        public void OnAnimationFrame(int frame)
        {
            int next = PileOpaque(frame, _cols * _rows);
            if (next == _opaque) return;
            InvalidateTile(_opaque);
            _opaque = next;
            InvalidateTile(_opaque);
        }

        private void InvalidateTile(int index)
        {
            var pt = WinPatchGrid.Cell(index, _cols, _grid.TileWidth, _grid.TileHeight);
            Invalidate(new Rectangle((int)pt.X - 1, (int)pt.Y - 1, (int)MathF.Ceiling(_w) + 2, (int)MathF.Ceiling(_h) + 2));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var clip = e.ClipRectangle;
            g.FillRectangle(Look.WallBg, clip);
            int total = _cols * _rows;
            for (int i = 0; i < total; i++)
            {
                var pt = WinPatchGrid.Cell(i, _cols, _grid.TileWidth, _grid.TileHeight);
                var rect = new RectangleF(pt.X, pt.Y, _w, _h);
                if (!rect.IntersectsWith(clip)) continue;
                var fill = i == _opaque ? Opaque : Translucent[i % Translucent.Length];
                Look.DrawTile(g, rect, i, fill, _grid.TileHeight, 0f);
            }
        }
    }
}
