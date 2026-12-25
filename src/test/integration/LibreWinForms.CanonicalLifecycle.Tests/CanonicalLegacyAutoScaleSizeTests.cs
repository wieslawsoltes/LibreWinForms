// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using FluentAssertions;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Fact]
    public void PortableLegacyAutoScaleSizeMeasuresForTheScreen()
    {
        if (RunDpiCaseInNewProcess()) return;
        HeadlessPlatform platform = PrepareFontAutoScalePlatform(2, HighDpiMode.SystemAware);
        using Font font = new(FontFamily.GenericSansSerif, 8.25f);
#pragma warning disable CS0618 // Forms that set AutoScaleBaseSize still call it.
        SizeF size = Form.GetAutoScaleSize(font);
#pragma warning restore CS0618
        size.Height.Should().Be((float)Math.Ceiling(font.GetHeight(192f)));
        size.Width.Should().BeGreaterThan(0);
        platform.LastMeasuredDpi.Should().Be(192f);
    }
}
