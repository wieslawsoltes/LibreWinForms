// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using FluentAssertions;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    // Windows repaints the parent where a child window appears, moves or goes. A logical child has to ask for it.
    [Theory]
    [InlineData("move")]
    [InlineData("resize")]
    [InlineData("hide")]
    [InlineData("show")]
    [InlineData("add")]
    [InlineData("remove")]
    [InlineData("order")]
    public void PortableChildChange_RepaintsItsPlaceInTheParent(string change)
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ShowIcon = false, ClientSize = new Size(320, 100) };
        using Control child = new() { Bounds = new Rectangle(10, 10, 80, 40) };
        using Control other = new() { Bounds = new Rectangle(50, 20, 80, 40) };
        form.Controls.Add(child);
        if (change is "show")
        {
            child.Visible = false;
        }

        if (change is "order" or "remove")
        {
            form.Controls.Add(other);
        }

        form.Show();
        form.Invalidate();
        form.Update();
        int formPaints = 0;
        form.Paint += (_, _) => formPaints++;

        switch (change)
        {
            case "move": child.Left = 150; break;
            case "resize": child.Width = 40; break;
            case "hide": child.Visible = false; break;
            case "show": child.Visible = true; break;
            case "add": form.Controls.Add(other); break;
            case "remove": form.Controls.Remove(other); break;
            case "order": other.BringToFront(); break;
        }

        form.Update();

        formPaints.Should().BePositive(change);
    }
}
