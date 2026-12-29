// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    // A Details ListView asked user32 for its header window when a font changed.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PortableDetailsListViewFollowsAFontChange(bool ofTheParent)
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ShowIcon = false };
        ListView list = new() { View = View.Details };
        list.Columns.Add("Name");
        list.Items.Add("One");
        form.Controls.Add(list);
        form.Show();
        using Font font = new(form.Font.FontFamily, form.Font.Size + 4);

        if (ofTheParent)
        {
            form.Font = font;
        }
        else
        {
            list.Font = font;
        }

        Assert.Equal(font, list.Font);
    }
}
