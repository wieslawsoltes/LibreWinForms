// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;

namespace LibreWinForms.Platform;

/// <summary>Selects the top-level platform backend stack hosting LibreWinForms.</summary>
public enum LibrePlatformBackendKind
{
    Auto = 0,
    FerroUI = 1,
    SilkNetProGPU = 2,
}

/// <summary>Selects the OS/headless windowing backend used by a pluggable platform provider.</summary>
public enum LibreWindowBackendKind
{
    Auto = 0,
    Headless = 1,
    Win32 = 2,
    MacOS = 3,
    Wayland = 4,
    X11 = 5,
    Vnc = 6,
    Android = 7,
    IOS = 8,
    Browser = 9,
    LinuxFb = 10,
}

/// <summary>Selects the 2D rendering engine used by a pluggable platform provider.</summary>
public enum LibreRenderBackendKind
{
    Auto = 0,
    Skia = 1,
    VelloCpu = 2,
    VelloHybrid = 3,
    VelloGpu = 4,
    Direct2D = 5,
    Quartz = 6,
    ProGpu = 7,
    ProGpuRust = 8,
    SoftwareHeadless = 9,
    SkiaGraphite = 10,
}

/// <summary>Typed configuration used when resolving and constructing a pluggable platform backend.</summary>
public sealed record LibrePlatformSelectionOptions(
    LibrePlatformBackendKind PlatformBackend = LibrePlatformBackendKind.Auto,
    LibreWindowBackendKind WindowBackend = LibreWindowBackendKind.Auto,
    LibreRenderBackendKind RenderBackend = LibreRenderBackendKind.Auto,
    bool EnableNativeModalSessions = false,
    bool ForceFullRedraw = false,
    bool DisableDirtyRects = false,
    bool DisableOcclusionCulling = false,
    IReadOnlyDictionary<string, string>? Properties = null)
{
    public const string PlatformEnvVar = "LIBREWINFORMS_PLATFORM";
    public const string WindowBackendEnvVar = "LIBREWINFORMS_WINDOW_BACKEND";
    public const string RenderBackendEnvVar = "LIBREWINFORMS_RENDER_BACKEND";

    public static LibrePlatformSelectionOptions Default { get; } = new();

    /// <summary>Reads backend selection overrides from standard LibreWinForms environment variables.</summary>
    public static LibrePlatformSelectionOptions FromEnvironment(
        LibrePlatformSelectionOptions? baseOptions = null,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        LibrePlatformSelectionOptions current = baseOptions ?? Default;
        Func<string, string?> lookup = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;

        LibrePlatformBackendKind platform = current.PlatformBackend;
        if (platform == LibrePlatformBackendKind.Auto
            && TryParsePlatformBackend(lookup(PlatformEnvVar), out LibrePlatformBackendKind envPlatform))
        {
            platform = envPlatform;
        }

        LibreWindowBackendKind windowBackend = current.WindowBackend;
        if (windowBackend == LibreWindowBackendKind.Auto
            && TryParseWindowBackend(lookup(WindowBackendEnvVar), out LibreWindowBackendKind envWindow))
        {
            windowBackend = envWindow;
        }

        LibreRenderBackendKind renderBackend = current.RenderBackend;
        if (renderBackend == LibreRenderBackendKind.Auto
            && TryParseRenderBackend(lookup(RenderBackendEnvVar), out LibreRenderBackendKind envRender))
        {
            renderBackend = envRender;
        }

        return current with
        {
            PlatformBackend = platform,
            WindowBackend = windowBackend,
            RenderBackend = renderBackend,
        };
    }

    public static bool TryParsePlatformBackend(string? value, out LibrePlatformBackendKind kind)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            kind = LibrePlatformBackendKind.Auto;
            return false;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "auto":
                kind = LibrePlatformBackendKind.Auto;
                return true;
            case "ferroui":
            case "ferro":
                kind = LibrePlatformBackendKind.FerroUI;
                return true;
            case "silknet":
            case "silknetprogpu":
            case "progpu":
                kind = LibrePlatformBackendKind.SilkNetProGPU;
                return true;
            default:
                kind = LibrePlatformBackendKind.Auto;
                return false;
        }
    }

    public static bool TryParseWindowBackend(string? value, out LibreWindowBackendKind kind)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            kind = LibreWindowBackendKind.Auto;
            return false;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "auto":
                kind = LibreWindowBackendKind.Auto;
                return true;
            case "headless":
                kind = LibreWindowBackendKind.Headless;
                return true;
            case "win32":
            case "windows":
                kind = LibreWindowBackendKind.Win32;
                return true;
            case "macos":
            case "osx":
            case "appkit":
                kind = LibreWindowBackendKind.MacOS;
                return true;
            case "wayland":
                kind = LibreWindowBackendKind.Wayland;
                return true;
            case "x11":
            case "xlib":
            case "xcb":
                kind = LibreWindowBackendKind.X11;
                return true;
            case "vnc":
                kind = LibreWindowBackendKind.Vnc;
                return true;
            case "android":
                kind = LibreWindowBackendKind.Android;
                return true;
            case "ios":
            case "uikit":
                kind = LibreWindowBackendKind.IOS;
                return true;
            case "browser":
            case "web":
            case "wasm":
                kind = LibreWindowBackendKind.Browser;
                return true;
            case "linuxfb":
            case "linux-fb":
            case "linuxframebuffer":
            case "linux-framebuffer":
            case "fbdev":
                kind = LibreWindowBackendKind.LinuxFb;
                return true;
            default:
                kind = LibreWindowBackendKind.Auto;
                return false;
        }
    }

    public static bool TryParseRenderBackend(string? value, out LibreRenderBackendKind kind)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            kind = LibreRenderBackendKind.Auto;
            return false;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "auto":
                kind = LibreRenderBackendKind.Auto;
                return true;
            case "skia":
                kind = LibreRenderBackendKind.Skia;
                return true;
            case "skiagraphite":
            case "skia-graphite":
            case "skia_graphite":
            case "graphite":
                kind = LibreRenderBackendKind.SkiaGraphite;
                return true;
            case "vellocpu":
            case "vello-cpu":
            case "vello_cpu":
                kind = LibreRenderBackendKind.VelloCpu;
                return true;
            case "vellohybrid":
            case "vello-hybrid":
            case "vello_hybrid":
                kind = LibreRenderBackendKind.VelloHybrid;
                return true;
            case "vellogpu":
            case "vello-gpu":
            case "vello_gpu":
                kind = LibreRenderBackendKind.VelloGpu;
                return true;
            case "direct2d":
            case "d2d":
                kind = LibreRenderBackendKind.Direct2D;
                return true;
            case "quartz":
            case "coregraphics":
                kind = LibreRenderBackendKind.Quartz;
                return true;
            case "progpu":
                kind = LibreRenderBackendKind.ProGpu;
                return true;
            case "progpurust":
            case "progpu-rust":
            case "progpu_rust":
                kind = LibreRenderBackendKind.ProGpuRust;
                return true;
            case "softwareheadless":
            case "software-headless":
            case "software_headless":
            case "headless":
            case "software":
                kind = LibreRenderBackendKind.SoftwareHeadless;
                return true;
            default:
                kind = LibreRenderBackendKind.Auto;
                return false;
        }
    }
}

/// <summary>Describes a pluggable LibreWinForms platform backend provider and its supported targets.</summary>
public sealed record LibrePlatformBackendDescriptor(
    string Name,
    LibrePlatformBackendKind Kind,
    int Priority,
    IReadOnlyList<LibreWindowBackendKind> SupportedWindowBackends,
    IReadOnlyList<LibreRenderBackendKind> SupportedRenderBackends,
    string? Description = null);

/// <summary>Factory contract for a pluggable LibreWinForms platform backend (FerroUI, SilkNetProGPU, etc.).</summary>
public interface ILibrePlatformProvider
{
    LibrePlatformBackendDescriptor Descriptor { get; }

    bool IsAvailable(LibrePlatformSelectionOptions options);

    LibrePlatformServices CreateServices(LibrePlatformSelectionOptions options);
}

/// <summary>
/// Thread-safe provider registry supporting explicit and environment-driven platform backend selection.
/// </summary>
public static class LibrePlatformRegistry
{
    private static readonly Lock s_lock = new();
    private static readonly List<ILibrePlatformProvider> s_providers = [];

    public static void RegisterProvider(ILibrePlatformProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(provider.Descriptor);
        ArgumentException.ThrowIfNullOrWhiteSpace(provider.Descriptor.Name);

        lock (s_lock)
        {
            s_providers.RemoveAll(existing =>
                existing.Descriptor.Kind == provider.Descriptor.Kind
                && string.Equals(existing.Descriptor.Name, provider.Descriptor.Name, StringComparison.OrdinalIgnoreCase));
            s_providers.Add(provider);
        }
    }

    public static bool UnregisterProvider(LibrePlatformBackendKind kind)
    {
        lock (s_lock)
        {
            return s_providers.RemoveAll(existing => existing.Descriptor.Kind == kind) > 0;
        }
    }

    public static bool UnregisterProvider(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        lock (s_lock)
        {
            return s_providers.RemoveAll(existing =>
                string.Equals(existing.Descriptor.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;
        }
    }

    public static void ClearProviders()
    {
        lock (s_lock)
        {
            s_providers.Clear();
        }
    }

    public static IReadOnlyList<ILibrePlatformProvider> GetProviders()
    {
        lock (s_lock)
        {
            return [.. s_providers.OrderByDescending(p => p.Descriptor.Priority)];
        }
    }

    public static bool TryGetProvider(
        LibrePlatformBackendKind kind,
        [NotNullWhen(true)] out ILibrePlatformProvider? provider)
    {
        lock (s_lock)
        {
            provider = s_providers
                .Where(p => p.Descriptor.Kind == kind)
                .OrderByDescending(p => p.Descriptor.Priority)
                .FirstOrDefault();
            return provider is not null;
        }
    }

    public static bool TryResolveProvider(
        LibrePlatformSelectionOptions? options,
        [NotNullWhen(true)] out ILibrePlatformProvider? provider,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        LibrePlatformSelectionOptions resolved = LibrePlatformSelectionOptions.FromEnvironment(
            options,
            getEnvironmentVariable);

        IReadOnlyList<ILibrePlatformProvider> snapshot = GetProviders();

        if (resolved.PlatformBackend != LibrePlatformBackendKind.Auto)
        {
            foreach (ILibrePlatformProvider candidate in snapshot)
            {
                if (candidate.Descriptor.Kind == resolved.PlatformBackend
                    && SupportsSelection(candidate.Descriptor, resolved)
                    && candidate.IsAvailable(resolved))
                {
                    provider = candidate;
                    return true;
                }
            }

            provider = null;
            return false;
        }

        foreach (ILibrePlatformProvider candidate in snapshot)
        {
            if (SupportsSelection(candidate.Descriptor, resolved)
                && candidate.IsAvailable(resolved))
            {
                provider = candidate;
                return true;
            }
        }

        provider = null;
        return false;
    }

    public static ILibrePlatformProvider ResolveProvider(
        LibrePlatformSelectionOptions? options = null,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        if (TryResolveProvider(options, out ILibrePlatformProvider? provider, getEnvironmentVariable))
        {
            return provider;
        }

        LibrePlatformSelectionOptions resolved = LibrePlatformSelectionOptions.FromEnvironment(
            options,
            getEnvironmentVariable);
        throw new InvalidOperationException(
            $"No available LibreWinForms platform provider matched selection "
            + $"(Platform={resolved.PlatformBackend}, Window={resolved.WindowBackend}, Render={resolved.RenderBackend}).");
    }

    public static LibrePlatformServices CreateServices(
        LibrePlatformSelectionOptions? options = null,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        LibrePlatformSelectionOptions resolved = LibrePlatformSelectionOptions.FromEnvironment(
            options,
            getEnvironmentVariable);
        ILibrePlatformProvider provider = ResolveProvider(resolved, getEnvironmentVariable);
        return provider.CreateServices(resolved);
    }

    public static void RegisterFromRegistry(
        LibrePlatformSelectionOptions? options = null,
        Func<string, string?>? getEnvironmentVariable = null)
        => LibrePlatform.Register(CreateServices(options, getEnvironmentVariable));

    private static bool SupportsSelection(
        LibrePlatformBackendDescriptor descriptor,
        LibrePlatformSelectionOptions options)
    {
        if (options.WindowBackend != LibreWindowBackendKind.Auto
            && descriptor.SupportedWindowBackends.Count > 0
            && !descriptor.SupportedWindowBackends.Contains(options.WindowBackend))
        {
            return false;
        }

        if (options.RenderBackend != LibreRenderBackendKind.Auto
            && descriptor.SupportedRenderBackends.Count > 0
            && !descriptor.SupportedRenderBackends.Contains(options.RenderBackend))
        {
            return false;
        }

        return true;
    }
}
