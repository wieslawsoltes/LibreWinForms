// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace LibreWinForms.Platform;

/// <summary>
/// Where the text with the keyboard focus takes text, for the desktop's input method: the caret in logical units
/// from the top left of the window's content.
/// </summary>
public readonly record struct LibreTextInput(
    object Target,
    double CaretX,
    double CaretY,
    double CaretWidth,
    double CaretHeight,
    bool IsPassword,
    bool IsMultiline);

/// <summary>
/// Optional on <see cref="ILibreWindowEvents"/>: a window that tells the desktop's input method about its focused
/// text and shows what the input method is composing. The final text arrives as ordinary text input.
/// </summary>
public interface ILibreTextInputEvents
{
    /// <returns>False when nothing with the keyboard focus takes text.</returns>
    bool TryGetTextInput(out LibreTextInput input);

    /// <summary>
    /// Shows <paramref name="text"/> at the caret as text the input method is still composing; empty when it has
    /// finished.
    /// </summary>
    /// <param name="caret">Where the input method's own caret is in the text, or -1 to show none.</param>
    void SetComposition(string text, int caret);
}
