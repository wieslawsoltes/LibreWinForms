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
    // Editors lay their text out, and so place their caret, only with the retained text layout.
    [Fact]
    public void PortableInputMethodComposesInTextBox()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        ComposeInEditor("TextBox");
    }

    [Fact]
    public void PortableInputMethodComposesInMaskedTextBox()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        ComposeInEditor("MaskedTextBox");
    }

    [Fact]
    public void PortableInputMethodComposesInEditableComboBox()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        ComposeInEditor("ComboBox");
    }

    private void ComposeInEditor(string kind)
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ClientSize = new Size(300, 200), ShowIcon = false };
        using Control editor = kind switch
        {
            "TextBox" => new TextBox(),
            "MaskedTextBox" => new MaskedTextBox(),
            _ => new ComboBox { DropDownStyle = ComboBoxStyle.DropDown },
        };
        editor.Bounds = new Rectangle(20, 40, 200, 24);
        form.Controls.Add(editor);
        form.ActiveControl = editor;
        form.Show();
        platform.SendInput(LibreInputEventKind.FocusGained);
        PaintPortableFrames(platform, form);

        var textInput = platform.GetWindowEvents(form).Should().BeAssignableTo<ILibreTextInputEvents>().Subject;
        textInput.TryGetTextInput(out LibreTextInput input).Should().BeTrue();
        // The editable ComboBox composes in its edit child.
        var target = input.Target.Should().BeAssignableTo<TextBoxBase>().Subject;
        (ReferenceEquals(target, editor) || target.Parent == editor).Should().BeTrue();
        input.IsPassword.Should().BeFalse();
        // The caret is in window (form client) coordinates, inside the editor that composes.
        Point origin = form.PointToClient(target.PointToScreen(Point.Empty));
        input.CaretX.Should().BeInRange(origin.X, origin.X + target.Width);
        input.CaretY.Should().BeInRange(origin.Y, origin.Y + target.Height);
        input.CaretHeight.Should().BePositive();

        // The retained text layout draws through the real renderer, so read the state rather than the drawn text.
        textInput.SetComposition("ni hao", 6);
        HasComposition(target).Should().BeTrue();
        PaintPortableFrames(platform, form);

        textInput.SetComposition(string.Empty, -1);
        HasComposition(target).Should().BeFalse();
        PaintPortableFrames(platform, form);

        // Null text is treated as empty and never throws.
        textInput.SetComposition(null!, -1);
        HasComposition(target).Should().BeFalse();

        platform.SendInput(LibreInputEventKind.TextInput, text: "你好");
        editor.Text.Should().Be("你好");
    }

    [Fact]
    public void PortableInputMethodSeesMaskedPasswordAsPassword()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ClientSize = new Size(300, 200), ShowIcon = false };
        using MaskedTextBox box = new() { Bounds = new Rectangle(20, 40, 200, 24), PasswordChar = '*' };
        form.Controls.Add(box);
        form.ActiveControl = box;
        form.Show();
        platform.SendInput(LibreInputEventKind.FocusGained);
        PaintPortableFrames(platform, form);

        var textInput = (ILibreTextInputEvents)platform.GetWindowEvents(form);
        textInput.TryGetTextInput(out LibreTextInput input).Should().BeTrue();
        input.IsPassword.Should().BeTrue();
    }

    private static bool HasComposition(TextBoxBase editor)
        => (bool)typeof(TextBoxBase).GetProperty("HasPortableComposition",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(editor)!;

    // The headless window posts its paint; run it so the editors lay out and record their caret.
    private static void PaintPortableFrames(HeadlessPlatform platform, Form form)
    {
        form.Invalidate(invalidateChildren: true);
        for (int i = 0; i < 32; i++)
            platform.PumpOnce();
    }
}
