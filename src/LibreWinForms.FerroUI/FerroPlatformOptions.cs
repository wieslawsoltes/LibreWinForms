// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FerroUI.Host.Interop;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

/// <summary>Selects how <see cref="FerroDispatcher"/> drives the event loop.</summary>
public enum FerroHostLoopMode
{
    /// <summary>Blocking on desktop; automatically <see cref="ExternalPumped"/> on Browser WASM.</summary>
    Auto = 0,

    /// <summary>Desktop blocking message loop driven by <c>Application.Run</c>.</summary>
    Blocking = 1,

    /// <summary>Non-blocking externally-driven loop pumped by Choreographer, CADisplayLink, or requestAnimationFrame.</summary>
    ExternalPumped = 2,
}

/// <summary>Configuration options for creating and registering the standalone FerroUI platform backend.</summary>
public sealed record FerroPlatformOptions
{
    public const string WindowBackendEnvVar = "FERROUI_WINDOW_BACKEND";
    public const string RenderBackendEnvVar = "FERROUI_RENDER_BACKEND";

    public static FerroPlatformOptions Default { get; } = new();

    public FerroHostWindowBackend WindowBackend { get; init; } = FerroHostWindowBackend.Auto;

    public FerroHostRenderBackend RenderBackend { get; init; } = FerroHostRenderBackend.Auto;

    public FerroHostLoopMode LoopMode { get; init; } = FerroHostLoopMode.Auto;

    /// <summary>
    /// When <see langword="true"/> (or <see langword="null"/> on Android/iOS/Browser), popups render
    /// inside the owner window's Band-4 adorner overlay instead of spawning secondary OS top-level windows.
    /// </summary>
    public bool? SingleViewPopups { get; init; }

    public FerroHostCompositorFlags CompositorFlags { get; init; } = FerroHostCompositorFlags.None;

    internal bool ResolveExternalPumped() => LoopMode switch
    {
        FerroHostLoopMode.ExternalPumped => true,
        FerroHostLoopMode.Blocking => false,
        _ => OperatingSystem.IsBrowser() || OperatingSystem.IsAndroid() || OperatingSystem.IsIOS(),
    };

    internal bool ResolveSingleViewPopups()
        => SingleViewPopups ?? (OperatingSystem.IsBrowser() || OperatingSystem.IsAndroid() || OperatingSystem.IsIOS());

    public uint MaxDirtyRects { get; init; }

    public ulong MaxGpuCacheBytes { get; init; }

    /// <summary>Optional explicit path to the native <c>ferroui_host_capi</c> shared library.</summary>
    public string? NativeLibraryPath { get; init; }

    /// <summary>
    /// When <see langword="true"/>, allows constructing service instances even when the native host
    /// library is initialized lazily on first window/render use.
    /// </summary>
    public bool LazyNativeInitialization { get; init; } = true;

    public bool EnableNativeModalSessions { get; init; }

    /// <summary>Maps a backend-neutral <see cref="LibrePlatformSelectionOptions"/> into FerroUI options.</summary>
    public static FerroPlatformOptions FromSelectionOptions(LibrePlatformSelectionOptions? options)
    {
        LibrePlatformSelectionOptions resolved = LibrePlatformSelectionOptions.FromEnvironment(options);
        FerroHostCompositorFlags compositorFlags = FerroHostCompositorFlags.None;
        if (resolved.DisableDirtyRects)
        {
            compositorFlags |= FerroHostCompositorFlags.DisableDirtyRects;
        }

        if (resolved.DisableOcclusionCulling)
        {
            compositorFlags |= FerroHostCompositorFlags.DisableOcclusion;
        }

        if (resolved.ForceFullRedraw)
        {
            compositorFlags |= FerroHostCompositorFlags.ForceFullRedraw;
        }

        string? nativeLibraryPath = null;
        if (resolved.Properties is not null
            && resolved.Properties.TryGetValue("NativeLibraryPath", out string? configuredPath))
        {
            nativeLibraryPath = configuredPath;
        }

        return new FerroPlatformOptions
        {
            WindowBackend = ToFerroWindowBackend(resolved.WindowBackend),
            RenderBackend = ToFerroRenderBackend(resolved.RenderBackend),
            CompositorFlags = compositorFlags,
            NativeLibraryPath = nativeLibraryPath,
            EnableNativeModalSessions = resolved.EnableNativeModalSessions,
        };
    }

    /// <summary>Resolves FerroUI options from <c>LIBREWINFORMS_*</c> and <c>FERROUI_*</c> environment variables.</summary>
    public static FerroPlatformOptions FromEnvironment(
        FerroPlatformOptions? baseOptions = null,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        FerroPlatformOptions current = baseOptions ?? Default;
        Func<string, string?> lookup = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;

        FerroHostWindowBackend windowBackend = current.WindowBackend;
        if (windowBackend == FerroHostWindowBackend.Auto)
        {
            string? raw = lookup(WindowBackendEnvVar) ?? lookup(LibrePlatformSelectionOptions.WindowBackendEnvVar);
            if (LibrePlatformSelectionOptions.TryParseWindowBackend(raw, out LibreWindowBackendKind parsedWindow))
            {
                windowBackend = ToFerroWindowBackend(parsedWindow);
            }
            else if (string.Equals(raw?.Trim(), "linuxfb", StringComparison.OrdinalIgnoreCase))
            {
                windowBackend = FerroHostWindowBackend.LinuxFb;
            }
        }

        FerroHostRenderBackend renderBackend = current.RenderBackend;
        if (renderBackend == FerroHostRenderBackend.Auto)
        {
            string? raw = lookup(RenderBackendEnvVar) ?? lookup(LibrePlatformSelectionOptions.RenderBackendEnvVar);
            if (LibrePlatformSelectionOptions.TryParseRenderBackend(raw, out LibreRenderBackendKind parsedRender))
            {
                renderBackend = ToFerroRenderBackend(parsedRender);
            }
        }

        string? libraryPath = current.NativeLibraryPath ?? lookup(FerroHostLibraryLoader.EnvVarPath);

        return current with
        {
            WindowBackend = windowBackend,
            RenderBackend = renderBackend,
            NativeLibraryPath = libraryPath,
        };
    }

    public static FerroHostWindowBackend ToFerroWindowBackend(LibreWindowBackendKind kind) => kind switch
    {
        LibreWindowBackendKind.Auto => FerroHostWindowBackend.Auto,
        LibreWindowBackendKind.Headless => FerroHostWindowBackend.Headless,
        LibreWindowBackendKind.Win32 => FerroHostWindowBackend.Win32,
        LibreWindowBackendKind.MacOS => FerroHostWindowBackend.MacOS,
        LibreWindowBackendKind.Wayland => FerroHostWindowBackend.Wayland,
        LibreWindowBackendKind.X11 => FerroHostWindowBackend.X11,
        LibreWindowBackendKind.Vnc => FerroHostWindowBackend.Vnc,
        LibreWindowBackendKind.IOS => FerroHostWindowBackend.IOS,
        LibreWindowBackendKind.Android => FerroHostWindowBackend.Android,
        LibreWindowBackendKind.Browser => FerroHostWindowBackend.Browser,
        LibreWindowBackendKind.LinuxFb => FerroHostWindowBackend.LinuxFb,
        _ => FerroHostWindowBackend.Auto,
    };

    public static FerroHostRenderBackend ToFerroRenderBackend(LibreRenderBackendKind kind) => kind switch
    {
        LibreRenderBackendKind.Auto => FerroHostRenderBackend.Auto,
        LibreRenderBackendKind.VelloCpu => FerroHostRenderBackend.VelloCpu,
        LibreRenderBackendKind.VelloHybrid => FerroHostRenderBackend.VelloHybrid,
        LibreRenderBackendKind.VelloGpu => FerroHostRenderBackend.VelloGpu,
        LibreRenderBackendKind.Skia => FerroHostRenderBackend.Skia,
        LibreRenderBackendKind.SkiaGraphite => FerroHostRenderBackend.SkiaGraphite,
        LibreRenderBackendKind.Direct2D => FerroHostRenderBackend.Direct2D,
        LibreRenderBackendKind.Quartz => FerroHostRenderBackend.Quartz,
        LibreRenderBackendKind.ProGpu => FerroHostRenderBackend.ProGpu,
        LibreRenderBackendKind.ProGpuRust => FerroHostRenderBackend.ProGpuRust,
        LibreRenderBackendKind.SoftwareHeadless => FerroHostRenderBackend.SoftwareHeadless,
        _ => FerroHostRenderBackend.Auto,
    };
}
