// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FerroUI.Host.Interop;
using FluentAssertions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.FerroUI.Tests;

public sealed class PlatformRegistryTests : IDisposable
{
    public PlatformRegistryTests()
    {
        LibrePlatformRegistry.ClearProviders();
    }

    public void Dispose()
    {
        LibrePlatformRegistry.ClearProviders();
    }

    [Fact]
    public void RegisterAndResolve_SelectsHighestPriorityAvailableProviderInAutoMode()
    {
        FakePlatformProvider silk = new("SilkNetProGPU", LibrePlatformBackendKind.SilkNetProGPU, priority: 50, available: true);
        FakePlatformProvider ferro = new("FerroUI", LibrePlatformBackendKind.FerroUI, priority: 100, available: true);

        LibrePlatformRegistry.RegisterProvider(silk);
        LibrePlatformRegistry.RegisterProvider(ferro);

        ILibrePlatformProvider resolved = LibrePlatformRegistry.ResolveProvider();

        resolved.Should().BeSameAs(ferro);
        LibrePlatformRegistry.GetProviders().Select(p => p.Descriptor.Name).Should().ContainInOrder("FerroUI", "SilkNetProGPU");
    }

    [Fact]
    public void Resolve_FallsBackToAvailableProviderWhenHigherPriorityUnavailable()
    {
        FakePlatformProvider ferroUnavailable = new("FerroUI", LibrePlatformBackendKind.FerroUI, priority: 100, available: false);
        FakePlatformProvider silkAvailable = new("SilkNetProGPU", LibrePlatformBackendKind.SilkNetProGPU, priority: 50, available: true);

        LibrePlatformRegistry.RegisterProvider(ferroUnavailable);
        LibrePlatformRegistry.RegisterProvider(silkAvailable);

        ILibrePlatformProvider resolved = LibrePlatformRegistry.ResolveProvider();

        resolved.Should().BeSameAs(silkAvailable);
    }

    [Fact]
    public void Resolve_RespectsExplicitBackendAndEnvironmentOverrides()
    {
        FakePlatformProvider ferro = new("FerroUI", LibrePlatformBackendKind.FerroUI, priority: 100, available: true);
        FakePlatformProvider silk = new("SilkNetProGPU", LibrePlatformBackendKind.SilkNetProGPU, priority: 50, available: true);
        LibrePlatformRegistry.RegisterProvider(ferro);
        LibrePlatformRegistry.RegisterProvider(silk);

        // Explicit option selects SilkNetProGPU
        ILibrePlatformProvider explicitProvider = LibrePlatformRegistry.ResolveProvider(
            new LibrePlatformSelectionOptions(PlatformBackend: LibrePlatformBackendKind.SilkNetProGPU));
        explicitProvider.Should().BeSameAs(silk);

        // Environment variable selects SilkNetProGPU when option is Auto
        Dictionary<string, string?> env = new()
        {
            [LibrePlatformSelectionOptions.PlatformEnvVar] = "silknet",
            [LibrePlatformSelectionOptions.WindowBackendEnvVar] = "headless",
            [LibrePlatformSelectionOptions.RenderBackendEnvVar] = "skia",
        };
        LibrePlatformSelectionOptions envOptions = LibrePlatformSelectionOptions.FromEnvironment(
            null,
            key => env.GetValueOrDefault(key));
        envOptions.PlatformBackend.Should().Be(LibrePlatformBackendKind.SilkNetProGPU);
        envOptions.WindowBackend.Should().Be(LibreWindowBackendKind.Headless);
        envOptions.RenderBackend.Should().Be(LibreRenderBackendKind.Skia);

        ILibrePlatformProvider envProvider = LibrePlatformRegistry.ResolveProvider(
            options: null,
            getEnvironmentVariable: key => env.GetValueOrDefault(key));
        envProvider.Should().BeSameAs(silk);
    }

    [Fact]
    public void Resolve_FiltersBySupportedWindowAndRenderBackends()
    {
        FakePlatformProvider limited = new(
            "Limited",
            LibrePlatformBackendKind.SilkNetProGPU,
            priority: 200,
            available: true,
            windows: [LibreWindowBackendKind.X11],
            renderers: [LibreRenderBackendKind.ProGpu]);
        FerroPlatformProvider ferro = new(priority: 100, availabilityProbe: () => true);

        LibrePlatformRegistry.RegisterProvider(limited);
        LibrePlatformRegistry.RegisterProvider(ferro);

        ILibrePlatformProvider resolved = LibrePlatformRegistry.ResolveProvider(
            new LibrePlatformSelectionOptions(
                PlatformBackend: LibrePlatformBackendKind.Auto,
                WindowBackend: LibreWindowBackendKind.Headless,
                RenderBackend: LibreRenderBackendKind.VelloCpu));

        resolved.Should().BeSameAs(ferro);
    }

    [Fact]
    public void FerroPlatformOptions_MapsSelectionOptionsAndEnvironmentAccurately()
    {
        LibrePlatformSelectionOptions selection = new(
            PlatformBackend: LibrePlatformBackendKind.FerroUI,
            WindowBackend: LibreWindowBackendKind.Wayland,
            RenderBackend: LibreRenderBackendKind.VelloGpu,
            EnableNativeModalSessions: true,
            ForceFullRedraw: true,
            DisableDirtyRects: true,
            DisableOcclusionCulling: true,
            Properties: new Dictionary<string, string> { ["NativeLibraryPath"] = "/tmp/libferroui_host_capi.so" });

        FerroPlatformOptions mapped = FerroPlatformOptions.FromSelectionOptions(selection);

        mapped.WindowBackend.Should().Be(FerroHostWindowBackend.Wayland);
        mapped.RenderBackend.Should().Be(FerroHostRenderBackend.VelloGpu);
        mapped.EnableNativeModalSessions.Should().BeTrue();
        mapped.CompositorFlags.Should().HaveFlag(FerroHostCompositorFlags.ForceFullRedraw);
        mapped.CompositorFlags.Should().HaveFlag(FerroHostCompositorFlags.DisableDirtyRects);
        mapped.CompositorFlags.Should().HaveFlag(FerroHostCompositorFlags.DisableOcclusion);
        mapped.NativeLibraryPath.Should().Be("/tmp/libferroui_host_capi.so");

        Dictionary<string, string?> env = new()
        {
            [FerroPlatformOptions.WindowBackendEnvVar] = "vnc",
            [FerroPlatformOptions.RenderBackendEnvVar] = "progpu-rust",
            [FerroHostLibraryLoader.EnvVarPath] = "/custom/ferro.so",
        };
        FerroPlatformOptions fromEnv = FerroPlatformOptions.FromEnvironment(
            null,
            key => env.GetValueOrDefault(key));

        fromEnv.WindowBackend.Should().Be(FerroHostWindowBackend.Vnc);
        fromEnv.RenderBackend.Should().Be(FerroHostRenderBackend.ProGpuRust);
        fromEnv.NativeLibraryPath.Should().Be("/custom/ferro.so");
    }

    [Fact]
    public void CustomCursorCapability_ImplementsOptionalInterfaceWithoutModifyingILibreWindow()
    {
        FakeCustomCursorWindow window = new();
        byte[] rgba = new byte[4 * 4 * 4];
        rgba[0] = 255;
        rgba[3] = 255;

        ILibreCustomCursorWindow customCursorWindow = window;
        customCursorWindow.SetCustomCursor(rgba, width: 4, height: 4, hotspotX: 1, hotspotY: 2);

        window.LastWidth.Should().Be(4);
        window.LastHeight.Should().Be(4);
        window.LastHotspotX.Should().Be(1);
        window.LastHotspotY.Should().Be(2);
        window.LastByteLength.Should().Be(64);
    }

    private sealed class FakePlatformProvider : ILibrePlatformProvider
    {
        private readonly bool _available;

        public FakePlatformProvider(
            string name,
            LibrePlatformBackendKind kind,
            int priority,
            bool available,
            LibreWindowBackendKind[]? windows = null,
            LibreRenderBackendKind[]? renderers = null)
        {
            _available = available;
            Descriptor = new LibrePlatformBackendDescriptor(
                name,
                kind,
                priority,
                windows ?? [LibreWindowBackendKind.Auto, LibreWindowBackendKind.Headless, LibreWindowBackendKind.X11],
                renderers ?? [LibreRenderBackendKind.Auto, LibreRenderBackendKind.Skia, LibreRenderBackendKind.ProGpu]);
        }

        public LibrePlatformBackendDescriptor Descriptor { get; }

        public bool IsAvailable(LibrePlatformSelectionOptions options) => _available;

        public LibrePlatformServices CreateServices(LibrePlatformSelectionOptions options)
            => FerroPlatform.CreateServices(FerroPlatformOptions.FromSelectionOptions(options));
    }

    private sealed class FakeCustomCursorWindow : ILibreCustomCursorWindow
    {
        public int LastWidth { get; private set; }

        public int LastHeight { get; private set; }

        public int LastHotspotX { get; private set; }

        public int LastHotspotY { get; private set; }

        public int LastByteLength { get; private set; }

        public void SetCustomCursor(ReadOnlySpan<byte> rgbaPixels, int width, int height, int hotspotX, int hotspotY)
        {
            LastWidth = width;
            LastHeight = height;
            LastHotspotX = hotspotX;
            LastHotspotY = hotspotY;
            LastByteLength = rgbaPixels.Length;
        }
    }
}
