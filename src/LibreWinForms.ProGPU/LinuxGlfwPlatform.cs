// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using ProGPU.Backend;
using Silk.NET.GLFW;

namespace LibreWinForms.ProGPU;

/// <summary>Chooses the window system of GLFW in a Wayland session on Linux.</summary>
/// <remarks>
/// <para>
/// GLFW gives a popup no owner on Wayland, so <see cref="NativePopupWindow"/> refuses it and no menu can open. With
/// XWayland the windows, and the popups with them, go to X11.
/// </para>
/// </remarks>
internal static class LinuxGlfwPlatform
{
    // GLFW 3.4: GLFW_PLATFORM and GLFW_PLATFORM_X11.
    private const int PlatformHint = 0x00050003;
    private const int PlatformX11 = 0x00060004;

    /// <summary>Has an effect only before the first use of GLFW, which reads the hint when it initializes.</summary>
    internal static void ConfigureBeforeGlfw()
    {
        if (!OperatingSystem.IsLinux()
            || GlfwProvider.GLFW.IsValueCreated
            || !PrefersX11(
                Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
                Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"),
                Environment.GetEnvironmentVariable("DISPLAY")))
        {
            return;
        }

        // This call can be the first to load the library.
        GlfwLibraryResolver.EnsureRegistered();
        GlfwProvider.UninitializedGLFW.Value.InitHint((InitHint)PlatformHint, PlatformX11);
    }

    /// <summary>Whether this is a Wayland session with an X server. In every other session GLFW chooses itself.</summary>
    internal static bool PrefersX11(string? sessionType, string? waylandDisplay, string? x11Display)
        => !string.IsNullOrWhiteSpace(x11Display)
            && (!string.IsNullOrWhiteSpace(waylandDisplay)
                || string.Equals(sessionType, "wayland", StringComparison.OrdinalIgnoreCase));
}
