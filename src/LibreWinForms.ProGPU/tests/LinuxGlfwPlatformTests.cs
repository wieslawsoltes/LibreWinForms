// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

namespace LibreWinForms.ProGPU.Tests;

public class LinuxGlfwPlatformTests
{
    [Theory]
    [InlineData("wayland", "wayland-0", ":0", true)]
    [InlineData("Wayland", null, ":0", true)]
    [InlineData(null, "wayland-0", ":0", true)]
    [InlineData("wayland", "wayland-0", null, false)]
    [InlineData("wayland", "wayland-0", " ", false)]
    [InlineData("x11", null, ":0", false)]
    [InlineData(null, null, ":0", false)]
    [InlineData(null, null, null, false)]
    public void PrefersX11OnlyInAWaylandSessionWithAnXServer(string? session, string? wayland, string? x11, bool expected)
        => Assert.Equal(expected, LinuxGlfwPlatform.PrefersX11(session, wayland, x11));
}
