// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using FluentAssertions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    // The grid confines the cursor while the button is down; that must not fail where nothing can confine it.
    [Fact]
    public void DataGridViewColumn_IsResizedByTheMouse()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form window = new() { ShowIcon = false, ClientSize = new Size(400, 200) };
        DataGridView grid = new() { Dock = DockStyle.Fill, RowHeadersVisible = false };
        grid.Columns.Add("a", "Name");
        grid.Columns.Add("b", "Value");
        window.Controls.Add(grid);
        window.Show();
        int before = grid.Columns[0].Width;

        Point edge = window.PointToClient(grid.PointToScreen(new Point(grid.GetColumnDisplayRectangle(0, false).Right - 1, 8)));
        Send(LibreInputEventKind.PointerMove, edge);
        Send(LibreInputEventKind.PointerDown, edge);
        Send(LibreInputEventKind.PointerMove, edge + new Size(20, 0));
        Send(LibreInputEventKind.PointerMove, edge + new Size(40, 0));
        Send(LibreInputEventKind.PointerUp, edge + new Size(40, 0));
        grid.Columns[0].Width.Should().Be(before + 40);

        void Send(LibreInputEventKind kind, Point point)
            => platform.SendControlInput(window, new LibreInputEvent(kind, 1, LibreInputModifiers.None, LibreKey.Unknown, null,
                new LibrePoint(point.X, point.Y), default,
                kind == LibreInputEventKind.PointerMove ? LibrePointerButton.None : LibrePointerButton.Primary));
    }
}
