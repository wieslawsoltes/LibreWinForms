// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FerroUI.Host.Interop;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

/// <summary>
/// Pluggable <see cref="ILibrePlatformProvider"/> exposing the standalone FerroUI windowing,
/// compositor, and multi-backend rendering stack to <see cref="LibrePlatformRegistry"/>.
/// </summary>
public sealed class FerroPlatformProvider : ILibrePlatformProvider
{
    public const int DefaultPriority = 100;

    private static readonly LibreWindowBackendKind[] s_supportedWindows =
    [
        LibreWindowBackendKind.Auto,
        LibreWindowBackendKind.Headless,
        LibreWindowBackendKind.Win32,
        LibreWindowBackendKind.MacOS,
        LibreWindowBackendKind.Wayland,
        LibreWindowBackendKind.X11,
        LibreWindowBackendKind.Vnc,
        LibreWindowBackendKind.Android,
        LibreWindowBackendKind.IOS,
        LibreWindowBackendKind.Browser,
        LibreWindowBackendKind.LinuxFb,
    ];

    private static readonly LibreRenderBackendKind[] s_supportedRenderers =
    [
        LibreRenderBackendKind.Auto,
        LibreRenderBackendKind.Skia,
        LibreRenderBackendKind.SkiaGraphite,
        LibreRenderBackendKind.VelloCpu,
        LibreRenderBackendKind.VelloHybrid,
        LibreRenderBackendKind.VelloGpu,
        LibreRenderBackendKind.Direct2D,
        LibreRenderBackendKind.Quartz,
        LibreRenderBackendKind.ProGpu,
        LibreRenderBackendKind.ProGpuRust,
        LibreRenderBackendKind.SoftwareHeadless,
    ];

    public static FerroPlatformProvider Instance { get; } = new();

    public FerroPlatformProvider(int priority = DefaultPriority, Func<bool>? availabilityProbe = null)
    {
        _availabilityProbe = availabilityProbe;
        Descriptor = new LibrePlatformBackendDescriptor(
            Name: "FerroUI",
            Kind: LibrePlatformBackendKind.FerroUI,
            Priority: priority,
            SupportedWindowBackends: s_supportedWindows,
            SupportedRenderBackends: s_supportedRenderers,
            Description: "Standalone FerroUI windowing, retained compositor, and multi-backend 2D rendering stack.");
    }

    private readonly Func<bool>? _availabilityProbe;

    public LibrePlatformBackendDescriptor Descriptor { get; }

    public bool IsAvailable(LibrePlatformSelectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (_availabilityProbe is not null)
        {
            return _availabilityProbe();
        }

        if (options.Properties is not null
            && options.Properties.TryGetValue("NativeLibraryPath", out string? path)
            && !string.IsNullOrWhiteSpace(path))
        {
            return FerroHostLibraryLoader.TryLoad(path, out _);
        }

        return FerroHostLibraryLoader.IsAvailable;
    }

    public LibrePlatformServices CreateServices(LibrePlatformSelectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return FerroPlatform.CreateServices(FerroPlatformOptions.FromSelectionOptions(options));
    }
}
