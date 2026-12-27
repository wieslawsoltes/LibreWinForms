// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

namespace System.Windows.Forms;

public partial class TextBox
{
    private protected override bool TryGetPortableCompositionAnchor(out RectangleF caret, out bool password)
    {
        caret = _portableCaretBounds;
        password = _useSystemPasswordChar || _passwordChar != '\0';
        return true;
    }
}
#endif
