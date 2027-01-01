// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Windows.Win32;

internal static class RegisteredMessage
{
    private static uint s_wmMouseEnterMessage;
    private static uint s_wmUnSubclass;

    public static MessageId WM_MOUSEENTER
    {
        get
        {
            if (s_wmMouseEnterMessage == 0)
            {
#if LIBREWINFORMS_PORTABLE
                s_wmMouseEnterMessage = 0xC004;
#else
                s_wmMouseEnterMessage = PInvoke.RegisterWindowMessage("WinFormsMouseEnter");
#endif
            }

            return s_wmMouseEnterMessage;
        }
    }

    public static MessageId WM_UIUNSUBCLASS
    {
        get
        {
            if (s_wmUnSubclass == 0)
            {
#if LIBREWINFORMS_PORTABLE
                s_wmUnSubclass = 0xC005;
#else
                s_wmUnSubclass = PInvoke.RegisterWindowMessage("WinFormsUnSubclass");
#endif
            }

            return s_wmUnSubclass;
        }
    }
}
