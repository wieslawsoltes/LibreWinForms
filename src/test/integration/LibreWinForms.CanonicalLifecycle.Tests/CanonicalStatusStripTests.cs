// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using FluentAssertions;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    // The sizing grip is drawn while the form is not maximized. The form tells that; no window of the system is asked.
    [Theory]
    [InlineData(FormWindowState.Normal, true)]
    [InlineData(FormWindowState.Maximized, false)]
    public void PortableStatusStrip_PaintsItsSizingGrip(FormWindowState state, bool grip)
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ClientSize = new Size(300, 200), AutoScaleMode = AutoScaleMode.None, ShowIcon = false };
        using StatusStrip strip = new();
        strip.Items.Add(new ToolStripStatusLabel("Ready"));
        form.Controls.Add(strip);
        form.Show();
        form.WindowState = state;

        using Bitmap with = PaintStatusStrip(strip);
        strip.SizingGrip = false;
        using Bitmap without = PaintStatusStrip(strip);

        DiffersAtTheEnd(with, without).Should().Be(grip);
    }

    private static Bitmap PaintStatusStrip(StatusStrip strip)
    {
        Bitmap bitmap = new(strip.Width, strip.Height);
        strip.DrawToBitmap(bitmap, new Rectangle(Point.Empty, strip.Size));
        return bitmap;
    }

    private static bool DiffersAtTheEnd(Bitmap first, Bitmap second)
    {
        first.Size.Should().Be(second.Size);
        for (int y = 0; y < first.Height; y++)
        {
            for (int x = Math.Max(0, first.Width - 16); x < first.Width; x++)
            {
                if (first.GetPixel(x, y) != second.GetPixel(x, y))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
