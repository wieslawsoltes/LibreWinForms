// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using FluentAssertions;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    // In Windows Forms the position of a control belongs to its device context: a program neither sees it in
    // Graphics.Transform nor loses it by a reset.
    [Theory]
    [InlineData("ResetTransform", 2, 3)]
    [InlineData("SetTransform", 3, 5)]
    [InlineData("AppendTranslate", 5, 7)]
    [InlineData("AppendScale", 4, 6)]
    [InlineData("AppendMultiply", 4, 6)]
    [InlineData("ParentBackground", 2, 3)]
    public void PortablePaint_KeepsTheControlInPlace(string step, int x, int y)
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        PointF device = default;
        bool started = false;
        PaintEventHandler paint = (_, e) =>
        {
            Graphics g = e.Graphics;
            started = g.Transform.IsIdentity;
            switch (step)
            {
                case "SetTransform": g.Transform = new Matrix(1, 0, 0, 1, 1, 2); break;
                case "AppendTranslate": g.TranslateTransform(3, 4, MatrixOrder.Append); break;
                case "AppendScale": g.ScaleTransform(2, 2, MatrixOrder.Append); break;
                case "AppendMultiply": g.MultiplyTransform(new Matrix(2, 0, 0, 2, 0, 0), MatrixOrder.Append); break;
                default: g.TranslateTransform(1, 1); g.ResetTransform(); break;
            }

            PointF[] point = [new(2, 3)];
            g.TransformPoints(CoordinateSpace.Device, CoordinateSpace.World, point);
            device = point[0];
            g.FillRectangle(Brushes.Red, 2, 3, 1, 1);
        };
        using Panel root = new() { Size = new(60, 50), BackColor = Color.White };
        Panel child = new();
        child.Bounds = new(20, 10, 30, 30);
        child.BackColor = Color.Lime;
        root.Controls.Add(child);
        Point origin = child.Location;

        if (step == "ParentBackground")
        {
            // The transparent child has its parent paint what is behind it, at the parent's place.
            child.BackColor = Color.Transparent;
            child.Location = new(1, 1);
            origin = Point.Empty;
            root.Paint += paint;
        }
        else
        {
            child.Paint += paint;
        }

        using Bitmap bitmap = new(60, 50);
        root.DrawToBitmap(bitmap, new(0, 0, 60, 50));

        started.Should().BeTrue("the position is no part of the program's transform");
        device.Should().Be(new PointF(x, y));
        bitmap.GetPixel(origin.X + x, origin.Y + y).ToArgb().Should().Be(Color.Red.ToArgb());
    }

    [Fact]
    public void PortablePaint_ResetClipStaysInsideTheControl()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        RectangleF visible = default;
        using Panel root = new() { Size = new(60, 50), BackColor = Color.White };
        Panel child = new() { Bounds = new(20, 10, 30, 30) };
        root.Controls.Add(child);
        child.Paint += (_, e) =>
        {
            e.Graphics.SetClip(new Rectangle(0, 0, 2, 2));
            e.Graphics.ResetClip();
            visible = e.Graphics.VisibleClipBounds;
            e.Graphics.FillRectangle(Brushes.Red, -100, -100, 500, 500);
        };
        using Bitmap bitmap = new(60, 50);
        root.DrawToBitmap(bitmap, new(0, 0, 60, 50));

        visible.Should().Be(new RectangleF(0, 0, 30, 30));
        for (int y = 0; y < 50; y++)
        {
            for (int x = 0; x < 60; x++)
            {
                bool inside = x >= 20 && x < 50 && y >= 10 && y < 40;
                bitmap.GetPixel(x, y).ToArgb().Should().Be((inside ? Color.Red : Color.White).ToArgb(), $"pixel {x},{y}");
            }
        }
    }
}
