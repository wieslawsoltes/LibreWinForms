// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using System.Windows.Forms.VisualStyles;
using LibreWinForms.Platform;

#pragma warning disable RS0016 // Portable overrides implement inherited API without adding new public contracts.

namespace System.Windows.Forms;

/// <summary>
///  Stands in for the track bar of comctl32: <see cref="_value"/> is the position, and this class paints it and moves it.
/// </summary>
public partial class TrackBar : IPortableMessageTarget
{
    private sealed class PortablePress(PortablePointerDispatchContext dispatch, int direction, int offset, Point point)
    {
        internal PortablePointerDispatchContext Dispatch { get; } = dispatch;

        /// <summary>The way a press beside the thumb pages, -1 to the left or top and 1 to the right or bottom; 0 on the thumb.</summary>
        internal int Direction { get; } = direction;

        /// <summary>From the start of the thumb to the pointer.</summary>
        internal int Offset { get; } = offset;
        internal Point Point { get; set; } = point;
        internal IDisposable? Timer { get; set; }
    }

    private PortablePress? _portablePress;
    private bool _portableHot;

    // The control paints nothing in the direction of the layout, so both kinds of right to left run from the right.
    private bool IsPortableReversed => _orientation == Orientation.Vertical || RightToLeft == RightToLeft.Yes;

    // comctl32 counts from the top, and does not know of right to left without mirroring (see SetTrackBarPosition).
    private bool IsPortablePositionReflected
        => _orientation == Orientation.Vertical || (RightToLeft == RightToLeft.Yes && !IsMirrored);

    bool IPortableMessageTarget.TryProcessPortableMessage(uint message, WPARAM wParam, LPARAM lParam, out LRESULT result)
    {
        result = default;
        switch (message)
        {
            case PInvokeCore.WM_USER: // TBM_GETPOS
                result = (LRESULT)(nint)(IsPortablePositionReflected ? _minimum + _maximum - _value : _value);
                return true;

            // The fields of the control hold what these set.
            case PInvoke.TBM_SETPOS:
            case PInvoke.TBM_SETRANGEMIN:
            case PInvoke.TBM_SETRANGEMAX:
            case PInvoke.TBM_SETTICFREQ:
                Invalidate();
                return true;
            case PInvoke.TBM_SETPAGESIZE:
            case PInvoke.TBM_SETLINESIZE:
                return true;
            default:
                return false;
        }
    }

    /// <summary>Along: the axis the thumb moves on. Across: the other one.</summary>
    private readonly record struct PortableGeometry(bool Vertical, Rectangle Track, Rectangle Thumb, int Start, int Travel)
    {
        internal int Along(Point point) => Vertical ? point.Y : point.X;
        internal int ThumbStart => Vertical ? Thumb.Y : Thumb.X;
        internal int ThumbLength => Vertical ? Thumb.Height : Thumb.Width;

        internal int DirectionTo(Point point)
            => Along(point) < ThumbStart ? -1 : Along(point) >= ThumbStart + ThumbLength ? 1 : 0;
    }

    private PortableGeometry GetPortableGeometry()
    {
        bool vertical = _orientation == Orientation.Vertical;
        Size client = ClientSize;
        int length = vertical ? client.Height : client.Width;
        int breadth = vertical ? client.Width : client.Height;

        // The sizes of the themed control at 96 dpi.
        int margin = LogicalToDeviceUnits(8);
        int thumbLength = LogicalToDeviceUnits(11);
        int thumbBreadth = Math.Min(LogicalToDeviceUnits(21), breadth);
        int across = Math.Clamp(
            LogicalToDeviceUnits(_tickStyle is TickStyle.TopLeft or TickStyle.Both ? 10 : 2),
            0,
            breadth - thumbBreadth);
        int trackBreadth = Math.Min(LogicalToDeviceUnits(4), breadth);
        int trackAcross = across + (thumbBreadth - trackBreadth) / 2;
        int travel = Math.Max(0, length - 2 * margin - thumbLength);
        int along = margin + GetPortableOffset(_value, travel);

        return new(
            vertical,
            Place(margin, trackAcross, Math.Max(0, length - 2 * margin), trackBreadth),
            Place(along, across, thumbLength, thumbBreadth),
            margin,
            travel);

        Rectangle Place(int along, int across, int length, int breadth)
            => vertical ? new(across, along, breadth, length) : new(along, across, length, breadth);
    }

    private int GetPortableOffset(int value, int travel)
    {
        long range = (long)_maximum - _minimum;
        double fraction = range <= 0 ? 0 : Math.Clamp(((double)value - _minimum) / range, 0, 1);
        return (int)Math.Round(travel * (IsPortableReversed ? 1 - fraction : fraction));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        PortableGeometry geometry = GetPortableGeometry();
        Graphics graphics = e.Graphics;
        PaintPortableTicks(graphics, geometry);

        TrackBarThumbState state = !Enabled ? TrackBarThumbState.Disabled
            : _portablePress is { Direction: 0 } ? TrackBarThumbState.Pressed
            : _portableHot ? TrackBarThumbState.Hot
            : TrackBarThumbState.Normal;
        if (TrackBarRenderer.IsSupported)
        {
            if (geometry.Vertical)
            {
                TrackBarRenderer.DrawVerticalTrack(graphics, geometry.Track);
                TrackBarRenderer.DrawVerticalThumb(graphics, geometry.Thumb, state);
            }
            else
            {
                TrackBarRenderer.DrawHorizontalTrack(graphics, geometry.Track);
                TrackBarRenderer.DrawHorizontalThumb(graphics, geometry.Thumb, state);
            }
        }
        else
        {
            ControlPaint.DrawBorder3D(graphics, geometry.Track, Border3DStyle.SunkenOuter);
            ControlPaint.DrawButton(graphics, geometry.Thumb, Enabled ? ButtonState.Normal : ButtonState.Inactive);
        }

        if (Focused && ShowFocusCues)
        {
            ControlPaint.DrawFocusRectangle(graphics, ClientRectangle);
        }

        base.OnPaint(e);
    }

    private void PaintPortableTicks(Graphics graphics, in PortableGeometry geometry)
    {
        if (_tickStyle == TickStyle.None)
        {
            return;
        }

        int gap = LogicalToDeviceUnits(2);
        int length = LogicalToDeviceUnits(4);
        int width = Math.Max(1, LogicalToDeviceUnits(1));
        int center = geometry.Start + geometry.ThumbLength / 2;
        int travel = geometry.Travel;
        bool vertical = geometry.Vertical;
        Rectangle thumb = geometry.Thumb;
        using SolidBrush brush = new(SystemColors.ControlDark);

        Draw(_minimum);
        Draw(_maximum);
        long range = (long)_maximum - _minimum;
        if (_tickFrequency > 0 && range > 0 && travel > 0)
        {
            // Closer than every second pixel, the ticks would look like a solid line.
            long step = Math.Max(_tickFrequency, (2 * range + travel - 1) / travel);
            for (long value = _minimum + step; value < _maximum; value += step)
            {
                Draw((int)value);
            }
        }

        void Draw(int value)
        {
            int along = center + GetPortableOffset(value, travel);
            if (_tickStyle is TickStyle.TopLeft or TickStyle.Both)
            {
                Fill(along, (vertical ? thumb.Left : thumb.Top) - gap - length);
            }

            if (_tickStyle is TickStyle.BottomRight or TickStyle.Both)
            {
                Fill(along, (vertical ? thumb.Right : thumb.Bottom) + gap);
            }
        }

        void Fill(int along, int across)
            => graphics.FillRectangle(brush, vertical ? new(across, along, length, width) : new Rectangle(along, across, width, length));
    }

    /// <summary>Moves the thumb for the user, which raises <see cref="Scroll"/> too.</summary>
    private void ScrollPortable(long value)
    {
        int next = (int)Math.Clamp(value, _minimum, _maximum);
        if (next == _value)
        {
            return;
        }

        _value = next;
        Invalidate();
        OnScroll(EventArgs.Empty);
        OnValueChanged(EventArgs.Empty);
    }

    /// <summary>Moves by the change of the position that comctl32 would make.</summary>
    private void MovePortable(long change) => ScrollPortable(IsPortablePositionReflected ? _value - change : _value + change);

    internal override void ProcessPortableDefaultKeyMessage(ref Message message)
    {
        if (!Enabled || message.MsgInternal != PInvokeCore.WM_KEYDOWN)
        {
            return;
        }

        // The arrows left and right follow the screen, also in a mirrored control.
        int right = _orientation == Orientation.Horizontal && IsMirrored ? -_smallChange : _smallChange;
        switch ((Keys)(int)message.WParamInternal)
        {
            case Keys.Left:
                MovePortable(-right);
                break;
            case Keys.Right:
                MovePortable(right);
                break;
            case Keys.Up:
                MovePortable(-_smallChange);
                break;
            case Keys.Down:
                MovePortable(_smallChange);
                break;
            case Keys.PageUp:
                MovePortable(-_largeChange);
                break;
            case Keys.PageDown:
                MovePortable(_largeChange);
                break;
            case Keys.Home:
                ScrollPortable(IsPortablePositionReflected ? _maximum : _minimum);
                break;
            case Keys.End:
                ScrollPortable(IsPortablePositionReflected ? _minimum : _maximum);
                break;
        }
    }

    internal override bool ProcessPortableMouseDownDefault(MouseEventArgs e, in PortablePointerDispatchContext context)
    {
        if (e.Button != MouseButtons.Left || !Enabled)
        {
            return context.IsCurrent;
        }

        EndPortablePress();
        PortableGeometry geometry = GetPortableGeometry();
        PortablePress press = new(context, geometry.DirectionTo(e.Location), geometry.Along(e.Location) - geometry.ThumbStart, e.Location);
        _portablePress = press;
        Invalidate();
        if (press.Direction != 0)
        {
            PagePortablePress(press, first: true);
        }

        return context.IsCurrent;
    }

    private bool IsCurrentPortablePress(PortablePress press) => ReferenceEquals(_portablePress, press) && press.Dispatch.IsCurrentPress;

    // Pages until the thumb has reached the pointer, as long as the button is down.
    private void PagePortablePress(PortablePress press, bool first)
    {
        press.Timer?.Dispose();
        press.Timer = null;
        if (IsCurrentPortablePress(press) && GetPortableGeometry().DirectionTo(press.Point) == press.Direction)
        {
            int change = press.Direction * _largeChange;
            ScrollPortable(IsPortableReversed ? (long)_value - change : (long)_value + change);
        }

        // The handlers may have ended the press.
        if (IsCurrentPortablePress(press))
        {
            press.Timer = LibrePlatform.Current.Timers.Start(
                TimeSpan.FromMilliseconds(first ? 400 : 60),
                repeating: false,
                () => PagePortablePress(press, first: false));
        }
    }

    internal override bool ProcessPortableMouseMoveDefault(MouseEventArgs e, in PortablePointerDispatchContext context)
    {
        PortableGeometry geometry = GetPortableGeometry();
        bool hot = geometry.Thumb.Contains(e.Location);
        if (hot != _portableHot)
        {
            _portableHot = hot;
            Invalidate();
        }

        if (_portablePress is not { } press)
        {
            return context.IsCurrent;
        }

        if (!IsCurrentPortablePress(press))
        {
            EndPortablePress();
            return context.IsCurrent;
        }

        press.Point = e.Location;
        if (press.Direction == 0 && geometry.Travel > 0)
        {
            double fraction = Math.Clamp(
                ((double)geometry.Along(e.Location) - press.Offset - geometry.Start) / geometry.Travel, 0, 1);
            double range = (double)_maximum - _minimum;
            ScrollPortable(_minimum + (long)Math.Round(range * (IsPortableReversed ? 1 - fraction : fraction)));
        }

        return context.IsCurrent;
    }

    internal override void InvokePortableMouseUp(MouseEventArgs e, bool? nativeDoubleClick,
        bool nativeClickEligible, Func<bool>? isCurrentRelease)
    {
        if (e.Button == MouseButtons.Left)
        {
            EndPortablePress();
        }

        base.InvokePortableMouseUp(e, nativeDoubleClick, nativeClickEligible, isCurrentRelease);
    }

    private void EndPortablePress()
    {
        if (_portablePress is { } press)
        {
            _portablePress = null;
            press.Timer?.Dispose();
            press.Timer = null;
            Invalidate();
        }
    }

    internal override void OnPortableCaptureReplaced() => EndPortablePress();

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        EndPortablePress();
        base.OnMouseCaptureChanged(e);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        EndPortablePress();
        base.OnHandleDestroyed(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _portableHot = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        Invalidate();
        base.OnLostFocus(e);
    }

    // The wheel of backends that report lines or points instead of wheel notches. Like OnMouseWheel it takes only the
    // vertical one, and moves by one for each line.
    internal override PortableScrollFrame? CapturePortableScrollFrame(in LibreNativeScrollMetadata scroll,
        in PortablePointerDispatchContext dispatch)
        => dispatch.IsCurrent && Enabled && (scroll.Y != 0 || scroll.X == 0) && (long)_maximum - _minimum <= int.MaxValue
            ? new PortableTrackBarFrame(_value, _minimum, _maximum, Font.Height)
            : null;

    private sealed class PortableTrackBarFrame(int value, int minimum, int maximum, int line) : PortableScrollFrame
    {
        private readonly (int, int, int, int) _state = (value, minimum, maximum, line);

        internal int Value => value;

        internal override bool Matches(PortableScrollFrame previous)
            => previous is PortableTrackBarFrame frame && frame._state == _state;

        internal override PortableScrollPlan Plan(in LibreNativeScrollMetadata scroll, double x, double y)
        {
            double lines = scroll.Unit == LibreNativeScrollUnit.Points ? scroll.Y * scroll.PointScale / line : scroll.Y;
            (int position, double tail) = AccumulatePortableScroll(value - maximum, minimum - maximum, lines, y);
            return new PortableTrackBarPlan(new(position + maximum, minimum, maximum, line), tail);
        }
    }

    private sealed class PortableTrackBarPlan(PortableTrackBarFrame frame, double y) : PortableScrollPlan(frame, 0, y)
    {
        internal override bool Apply(Control consumer, in PortablePointerDispatchContext dispatch)
        {
            if (!dispatch.IsCurrent)
            {
                return false;
            }

            ((TrackBar)consumer).ScrollPortable(frame.Value);
            return dispatch.IsCurrent;
        }
    }
}
#endif
