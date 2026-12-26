// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace LibreWinForms.Platform;

/// <summary>
/// Optional capability interface implemented by platform windows that support custom
/// tightly-packed RGBA8 pointer cursors without altering the binary <see cref="ILibreWindow"/> contract.
/// </summary>
public interface ILibreCustomCursorWindow
{
    /// <summary>
    /// Applies a tightly packed RGBA8 cursor bitmap (<c>width * height * 4</c> bytes) with the
    /// specified hotspot coordinates to this top-level window.
    /// </summary>
    void SetCustomCursor(ReadOnlySpan<byte> rgbaPixels, int width, int height, int hotspotX, int hotspotY);
}
