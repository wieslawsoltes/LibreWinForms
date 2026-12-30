// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
namespace Windows.Win32;

/// <summary>
///  A control whose native window class does not exist off Windows and that answers the messages of that class itself.
/// </summary>
internal interface IPortableMessageTarget
{
    /// <summary>
    ///  Answers <paramref name="message"/>, or returns <see langword="false"/> when it is not one of the class's messages.
    /// </summary>
    bool TryProcessPortableMessage(uint message, WPARAM wParam, LPARAM lParam, out LRESULT result);
}
#endif
