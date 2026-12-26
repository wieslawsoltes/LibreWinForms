using System.Drawing;
using System.Windows.Forms;
using PerfCompare;

namespace PerfWinForms;

/// <summary>
/// Still wall in idiomatic WinForms: top bar, clock control, and one child WallRowControl
/// per grid row (184 controls at tier 20, well within Win32 HWND limits while giving each
/// row its own retained ProGpuRetainedPaintFrame layer). Each frame invalidates ONLY the
/// clock control, the previous cursor's row rect, and the new cursor's row rect.
/// </summary>
public sealed class WallControl : DoubleBufferedControl, IPerfWinFormsScreen
{
    const double WallWidth = WallData.DesktopWidth;
    const double WallHeight = WallData.DesktopHeight - WallData.TopBarHeight - WallData.ClockHeight;

    private readonly (double Width, double Height) _tier;
    private readonly int _columns;
    private readonly int _rows;
    private readonly int _tiles;
    private readonly ClockBarControl _clock;
    private readonly WallRowControl[] _rowControls;
    private int _cursorIndex = -1;

    public WallControl(int tierIndex)
    {
        _tier = WallData.Tier(tierIndex);
        (_columns, _rows) = WallData.Grid(_tier, WallWidth, WallHeight);
        _tiles = _columns * _rows;

        BackColor = Look.WallBgColor;
        var topBar = new TopBarControl("Still wall");
        _clock = new ClockBarControl
        {
            Location = new Point(0, (int)WallData.TopBarHeight),
            Size = new Size((int)WallWidth, (int)WallData.ClockHeight),
        };

        var wallHost = new WallHostPanel
        {
            Location = new Point(0, (int)(WallData.TopBarHeight + WallData.ClockHeight)),
            Size = new Size((int)WallWidth, (int)WallHeight),
            BackColor = Look.WallBgColor,
        };

        _rowControls = new WallRowControl[_rows];
        int rowHeight = Math.Max(1, (int)Math.Ceiling(_tier.Height + WallData.Gap));
        SuspendLayout();
        wallHost.SuspendLayout();
        for (int r = 0; r < _rows; r++)
        {
            int y = (int)Math.Floor(WallData.Gap + r * (_tier.Height + WallData.Gap));
            var row = new WallRowControl(r, _columns, _tier)
            {
                Location = new Point(0, y),
                Size = new Size((int)WallWidth, rowHeight),
            };
            _rowControls[r] = row;
            wallHost.Controls.Add(row);
        }
        wallHost.ResumeLayout(false);

        Controls.Add(topBar);
        Controls.Add(_clock);
        Controls.Add(wallHost);
        ResumeLayout(false);

        Show(0);
    }

    public void OnAnimationFrame(int frame) => Show(frame);

    private void Show(int frame)
    {
        _clock.SetFrame(frame);

        int next = WallData.Cursor(frame, _tiles);
        if (next == _cursorIndex) return;

        if (_cursorIndex >= 0)
        {
            int oldRow = _cursorIndex / _columns;
            int oldCol = _cursorIndex % _columns;
            _rowControls[oldRow].SetCursorColumn(-1, oldCol);
        }

        _cursorIndex = next;
        int newRow = next / _columns;
        int newCol = next % _columns;
        _rowControls[newRow].SetCursorColumn(newCol, newCol);
    }

    sealed class WallHostPanel : Panel
    {
        public WallHostPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
    }

    sealed class ClockBarControl : DoubleBufferedControl
    {
        private static readonly StringFormat ClockFormat = new(Look.TightFormat) { LineAlignment = StringAlignment.Center };
        private string _text = WallData.Clock(0);

        public ClockBarControl() => BackColor = Look.WallBgColor;

        public void SetFrame(int frame)
        {
            _text = WallData.Clock(frame);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.FillRectangle(Look.WallBg, ClientRectangle);
            g.DrawString(_text, Look.GetFont(WallData.ClockText), Look.White, new RectangleF(8, 0, Width - 16, Height), ClockFormat);
        }
    }

    sealed class WallRowControl : DoubleBufferedControl
    {
        private readonly int _row;
        private readonly int _columns;
        private readonly (double Width, double Height) _tier;
        private int _cursorColumn = -1;

        public WallRowControl(int row, int columns, (double Width, double Height) tier)
        {
            _row = row;
            _columns = columns;
            _tier = tier;
            BackColor = Look.WallBgColor;
        }

        public void SetCursorColumn(int cursorCol, int dirtyCol)
        {
            _cursorColumn = cursorCol;
            float x = (float)(WallData.Gap + dirtyCol * (_tier.Width + WallData.Gap)) - 3f;
            int ix = Math.Max(0, (int)MathF.Floor(x));
            int iw = (int)MathF.Ceiling((float)_tier.Width + 6f);
            Invalidate(new Rectangle(ix, 0, iw, Height));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var clip = e.ClipRectangle;
            g.FillRectangle(Look.WallBg, clip);

            float tw = (float)_tier.Width;
            float th = (float)_tier.Height;
            float stride = tw + (float)WallData.Gap;
            float pad = th * 0.06f;

            int firstCol = Math.Max(0, (int)MathF.Floor((clip.Left - (float)WallData.Gap) / stride));
            int lastCol = Math.Min(_columns - 1, (int)MathF.Ceiling((clip.Right - (float)WallData.Gap) / stride));

            for (int col = firstCol; col <= lastCol; col++)
            {
                int index = _row * _columns + col;
                float x = (float)WallData.Gap + col * stride;
                var rect = new RectangleF(x, 0, tw, th);
                Look.DrawTile(g, rect, index, Look.Palette[index % Look.Palette.Length], th, pad);
                if (col == _cursorColumn)
                    Look.DrawRoundedRect(g, Look.CursorPen, rect, (float)WallData.Corner);
            }
        }
    }
}
