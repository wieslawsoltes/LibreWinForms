// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using LibreWinForms.Platform;
using LibreWinForms.ProGPU;
using LibreWinForms.ProGPU.Tests;
using ProGPU.Backend;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Fact]
    public void PortableTrackBar_KeepsItsValueWithAHandle()
    {
        RunTrackBar(static _ => { }, (_, _, bar) =>
        {
            Assert.True(bar.IsHandleCreated);
            Assert.Equal(5, bar.Value);
            int changes = 0, scrolls = 0;
            bar.ValueChanged += (_, _) => changes++;
            bar.Scroll += (_, _) => scrolls++;
            bar.Value = 7;
            Assert.Equal(7, bar.Value);
            Assert.Equal((1, 0), (changes, scrolls));

            bar.Maximum = 6;
            Assert.Equal(6, bar.Value);
            bar.SetRange(-20, -10);
            Assert.Equal(-10, bar.Value);
            bar.SetRange(int.MinValue, int.MaxValue);
            bar.Value = int.MaxValue;
            Assert.Equal(int.MaxValue, bar.Value);

            bar.SetRange(0, 1000);
            bar.TickFrequency = 7;
            bar.LargeChange = 50;
            bar.SmallChange = 2;
            bar.TickStyle = TickStyle.Both;
            bar.Orientation = Orientation.Vertical;
            bar.RightToLeft = RightToLeft.Yes;
            bar.RightToLeftLayout = true;
            bar.Value = 321;
            Assert.Equal(321, bar.Value);
        });
    }

    public static TheoryData<Orientation, RightToLeft, bool, int> TrackBarKeyCases => new()
    {
        // The last one: the change that the key Right makes.
        { Orientation.Horizontal, RightToLeft.No, false, 1 },
        { Orientation.Horizontal, RightToLeft.Yes, false, -1 },
        { Orientation.Horizontal, RightToLeft.Yes, true, -1 },
        { Orientation.Vertical, RightToLeft.No, false, -1 },
    };

    [Theory]
    [MemberData(nameof(TrackBarKeyCases))]
    public void PortableTrackBar_KeysFollowTheScreen(Orientation orientation, RightToLeft rightToLeft, bool mirrored, int right)
    {
        RunTrackBar(
            bar => (bar.Orientation, bar.RightToLeft, bar.RightToLeftLayout) = (orientation, rightToLeft, mirrored),
            (platform, _, bar) =>
            {
                int changes = 0, scrolls = 0;
                bar.ValueChanged += (_, _) => changes++;
                bar.Scroll += (_, _) => scrolls++;
                bar.Focus();
                Press(LibreKey.Right, 5 + right);
                Press(LibreKey.Left, 5);

                // The others follow the position of the native control, which is mirrored with the layout.
                int down = mirrored ? 1 : right;
                Press(LibreKey.Down, 5 + down);
                Press(LibreKey.Up, 5);
                Press(LibreKey.PageDown, 5 + 3 * down);
                Press(LibreKey.PageUp, 5);
                Press(LibreKey.End, down > 0 ? 10 : 0);
                Press(LibreKey.Home, down > 0 ? 0 : 10);
                Assert.Equal((8, 8), (changes, scrolls));
                Press(LibreKey.Home, down > 0 ? 0 : 10);
                Assert.Equal((8, 8), (changes, scrolls));

                void Press(LibreKey key, int expected)
                {
                    platform.SendInput(LibreInputEventKind.KeyDown, key: key);
                    platform.SendInput(LibreInputEventKind.KeyUp, key: key);
                    Assert.Equal(expected, bar.Value);
                }
            });
    }

    [Theory]
    [InlineData(Orientation.Horizontal, RightToLeft.No)]
    [InlineData(Orientation.Horizontal, RightToLeft.Yes)]
    [InlineData(Orientation.Vertical, RightToLeft.No)]
    public void PortableTrackBar_DragsTheThumbAndPagesBesideIt(Orientation orientation, RightToLeft rightToLeft)
    {
        RunTrackBar(bar => (bar.Orientation, bar.RightToLeft) = (orientation, rightToLeft), (platform, form, bar) =>
        {
            bool vertical = orientation == Orientation.Vertical;
            int length = vertical ? bar.Height : bar.Width;
            int atEnd = vertical || rightToLeft == RightToLeft.Yes ? 0 : 10;
            List<int> scrolls = [];
            bar.Scroll += (_, _) => scrolls.Add(bar.Value);

            // The value 5 of 0 to 10 has the thumb in the middle.
            Send(LibreInputEventKind.PointerMove, length / 2);
            Send(LibreInputEventKind.PointerDown, length / 2);
            Assert.True(bar.Focused);
            Assert.Equal(5, bar.Value);
            Send(LibreInputEventKind.PointerMove, length + 50);
            Assert.Equal(atEnd, bar.Value);
            Send(LibreInputEventKind.PointerMove, length / 2);
            Assert.Equal(5, bar.Value);
            Send(LibreInputEventKind.PointerUp, length / 2);
            Assert.Equal([atEnd, 5], scrolls);
            Send(LibreInputEventKind.PointerMove, length - 1);
            Assert.Equal(5, bar.Value);

            // Beside the thumb it pages, and again while the button is down, until the thumb is there.
            int page = atEnd == 0 ? -3 : 3;
            Send(LibreInputEventKind.PointerDown, length - 1);
            Assert.Equal(5 + page, bar.Value);
            platform.FireTimer();
            Assert.Equal(atEnd, bar.Value);
            platform.FireTimer();
            Assert.Equal(atEnd, bar.Value);
            Send(LibreInputEventKind.PointerUp, length - 1);
            Assert.Equal([atEnd, 5, 5 + page, atEnd], scrolls);

            void Send(LibreInputEventKind kind, int along)
                => platform.SendInput(kind,
                    position: TrackBarPoint(form, bar, vertical ? new(bar.Width / 3, along) : new(along, bar.Height / 3)),
                    button: LibrePointerButton.Primary);
        });
    }

    [Fact]
    public void PortableTrackBar_HandlerCanEndThePressOrTheControl()
    {
        foreach (Action<TrackBar> end in new Action<TrackBar>[]
        {
            static bar => bar.Enabled = false,
            static bar => bar.Orientation = Orientation.Vertical,
            static bar => bar.Dispose(),
        })
        {
            RunTrackBar(static _ => { }, (platform, form, bar) =>
            {
                bar.Scroll += (_, _) => end(bar);
                LibrePoint position = TrackBarPoint(form, bar, new(bar.Width - 1, bar.Height / 3));
                platform.SendInput(LibreInputEventKind.PointerMove, position: position);
                platform.SendInput(LibreInputEventKind.PointerDown, position: position, button: LibrePointerButton.Primary);
                Assert.Equal(8, bar.Value);
                platform.SendInput(LibreInputEventKind.PointerUp, position: position, button: LibrePointerButton.Primary);
                Assert.Equal(8, bar.Value);
            });
        }
    }

    [Theory]
    [InlineData(Orientation.Horizontal, TickStyle.None, true)]
    [InlineData(Orientation.Horizontal, TickStyle.TopLeft, false)]
    [InlineData(Orientation.Horizontal, TickStyle.BottomRight, true)]
    [InlineData(Orientation.Horizontal, TickStyle.Both, true)]
    [InlineData(Orientation.Vertical, TickStyle.BottomRight, true)]
    [InlineData(Orientation.Vertical, TickStyle.Both, false)]
    public void PortableTrackBar_PaintsThumbAndTicks(Orientation orientation, TickStyle ticks, bool visualStyles)
    {
        RunTrackBar(bar => (bar.Orientation, bar.TickStyle, bar.BackColor) = (orientation, ticks, Color.Lime), (_, _, bar) =>
        {
            using Bitmap low = Draw(0);
            using Bitmap high = Draw(10);
            bool vertical = orientation == Orientation.Vertical;
            int middle = vertical ? low.Height / 2 : low.Width / 2;
            Assert.True(PaintedIn(low, before: !vertical) > PaintedIn(high, before: !vertical));
            Assert.True(PaintedIn(low, before: vertical) < PaintedIn(high, before: vertical));

            bar.TickStyle = TickStyle.None;
            using Bitmap without = Draw(0);
            int difference = Painted(low, 0, int.MaxValue) - Painted(without, 0, int.MaxValue);
            Assert.Equal(ticks != TickStyle.None, difference > 0);

            // A large range must not take long, or ask for more ticks than there are pixels.
            bar.TickStyle = ticks;
            bar.SetRange(int.MinValue, int.MaxValue);
            using Bitmap large = Draw(0);

            Bitmap Draw(int value)
            {
                bar.Value = value;
                Bitmap bitmap = new(bar.Width, bar.Height);
                bar.DrawToBitmap(bitmap, new(Point.Empty, bar.Size));
                return bitmap;
            }

            int PaintedIn(Bitmap bitmap, bool before) => before ? Painted(bitmap, 0, middle) : Painted(bitmap, middle, int.MaxValue);

            int Painted(Bitmap bitmap, int from, int to)
            {
                int count = 0;
                for (int x = 0; x < bitmap.Width; x++)
                {
                    for (int y = 0; y < bitmap.Height; y++)
                    {
                        int along = vertical ? y : x;
                        if (along >= from && along < to && bitmap.GetPixel(x, y).ToArgb() != Color.Lime.ToArgb())
                        {
                            count++;
                        }
                    }
                }

                return count;
            }
        }, visualStyles);
    }

    [Fact]
    public void PortableTrackBar_TakesTheNativeVerticalWheel()
    {
        RunTrackBar(static _ => { }, (platform, form, bar) =>
        {
            using NativePointerTestContext provider = new();
            SourcePointerTarget target = new(form, input => platform.SendControlInput(form, input));
            using NativePointerInput subscription = new(provider, target);
            target.Subscription = subscription;
            int scrolls = 0;
            bar.Scroll += (_, _) => scrolls++;
            LibrePoint position = TrackBarPoint(form, bar, new(bar.Width / 2, bar.Height / 2));
            Emit(2);
            Assert.Equal(7, bar.Value);
            Emit(-4);
            Assert.Equal(3, bar.Value);
            Emit(-100);
            Assert.Equal(0, bar.Value);
            Emit(-1);
            Assert.Equal(0, bar.Value);
            Assert.Equal(3, scrolls);

            void Emit(double lines)
                => provider.Emit(ScrollPacket(NativePointerScrollUnit.Lines, 0, lines) with { X = position.X, Y = position.Y });
        });
    }

    private static LibrePoint TrackBarPoint(Form form, TrackBar bar, Point point)
    {
        Point location = form.PointToClient(bar.PointToScreen(point));
        return new(location.X, location.Y);
    }

    private static void RunTrackBar(Action<TrackBar> set, Action<HeadlessPlatform, Form, TrackBar> action, bool visualStyles = true)
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        if (visualStyles)
        {
            Application.EnableVisualStyles();
        }

        using Form form = new() { ClientSize = new Size(360, 260), AutoScaleMode = AutoScaleMode.None, ShowIcon = false };
        using TrackBar bar = new() { Location = new Point(10, 10), LargeChange = 3, Value = 5 };
        set(bar);
        if (bar.Orientation == Orientation.Vertical)
        {
            bar.Height = 200;
        }
        else
        {
            bar.Width = 200;
        }

        form.Controls.Add(bar);
        form.Show();
        platform.SendInput(LibreInputEventKind.FocusGained);
        action(platform, form, bar);
    }
}
