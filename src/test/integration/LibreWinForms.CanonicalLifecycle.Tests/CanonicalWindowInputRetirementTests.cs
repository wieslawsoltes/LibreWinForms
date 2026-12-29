// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Windows.Forms;
using FluentAssertions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    // Losing the focus clears the modifiers, but native disposal need not deliver FocusLost: a window that goes
    // away while a modifier is down never sees the key released.
    [Fact]
    public void PortableClosingWindowForgetsTheModifiersItReceived()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        Form form = new() { ShowIcon = false };
        form.Show();
        platform.SendInput(LibreInputEventKind.KeyDown, modifiers: LibreInputModifiers.Shift, key: LibreKey.LeftShift);
        Control.ModifierKeys.Should().Be(Keys.Shift);

        form.Dispose();

        Control.ModifierKeys.Should().Be(Keys.None);
    }

    [Fact]
    public void PortableHidingWindowForgetsTheModifiersItReceived()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ShowIcon = false };
        form.Show();
        platform.SendInput(LibreInputEventKind.KeyDown, modifiers: LibreInputModifiers.Control, key: LibreKey.LeftControl);
        Control.ModifierKeys.Should().Be(Keys.Control);

        form.Hide();

        Control.ModifierKeys.Should().Be(Keys.None);
    }

    // The next window must not start with a modifier nobody is holding.
    [Fact]
    public void PortableWindowShownAfterAClosedOneStartsWithoutModifiers()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        Form first = new() { ShowIcon = false };
        first.Show();
        platform.SendInput(LibreInputEventKind.KeyDown, modifiers: LibreInputModifiers.Shift, key: LibreKey.LeftShift);
        first.Dispose();

        using Form second = new() { ShowIcon = false };
        second.Show();

        Control.ModifierKeys.Should().Be(Keys.None);
    }
}
