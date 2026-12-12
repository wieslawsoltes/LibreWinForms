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
    [Fact]
    public void PortableFormBackgroundClickKeepsKeyboardOnActiveControl()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ClientSize = new Size(300, 200), ShowIcon = false };
        using TextBox box = new() { Bounds = new Rectangle(10, 10, 200, 24) };
        form.Controls.Add(box);
        form.ActiveControl = box;
        form.Show();
        platform.SendInput(LibreInputEventKind.FocusGained);
        box.Focused.Should().BeTrue();

        // Win32 passes a container's focus on to its ActiveControl, so the text box keeps the keyboard.
        LibrePoint background = new(150, 150);
        platform.SendInput(LibreInputEventKind.PointerDown, position: background, button: LibrePointerButton.Primary);
        platform.SendInput(LibreInputEventKind.PointerUp, position: background, button: LibrePointerButton.Primary);

        form.ActiveControl.Should().BeSameAs(box);
        box.Focused.Should().BeTrue();
        platform.SendInput(LibreInputEventKind.TextInput, text: "x");
        box.Text.Should().Be("x");
    }

    [Fact]
    public void PortableFocusOnFormWithoutActiveControlFocusesForm()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ClientSize = new Size(300, 200), ShowIcon = false };
        form.Show();
        platform.SendInput(LibreInputEventKind.FocusGained);

        form.Focus();

        form.Focused.Should().BeTrue();
    }
}
