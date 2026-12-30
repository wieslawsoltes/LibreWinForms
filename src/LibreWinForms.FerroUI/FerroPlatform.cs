// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using FerroUI.Host.Interop;
using LibreWinForms.Drawing.Abstractions;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

/// <summary>
/// Entry point for creating and registering the standalone FerroUI windowing, retained compositor,
/// and 2D rendering backend for LibreWinForms (zero Silk.NET and zero ProGPU dependencies).
/// </summary>
public static class FerroPlatform
{
    public static FerroHostRuntime? CurrentRuntime { get; private set; }
    public static FerroDispatcher? CurrentDispatcher { get; private set; }
    public static FerroWindowService? CurrentWindowService { get; private set; }
    public static FerroMonitorService? CurrentMonitorService { get; private set; }
    public static FerroNativePlatformServices? CurrentNativeServices { get; private set; }

    public static LibrePlatformServices CreateServices(FerroPlatformOptions? options = null)
    {
        FerroPlatformOptions resolved = FerroPlatformOptions.FromEnvironment(options);
        FerroHostRuntime runtime = new(resolved);
        try
        {
            FerroDispatcher dispatcher = new(runtime, ownsRuntime: true);
            ManagedLibreHandleRegistry handles = new();
            FerroTimerService timers = new(dispatcher);
            FerroMonitorService monitors = new(runtime);
            FerroWindowService windows = new(dispatcher, handles, runtime);
            FerroPaintService painting = new(dispatcher, handles, windows);
            FerroPopupSurfaceService popups = new(dispatcher, windows, painting, singleViewMode: resolved.ResolveSingleViewPopups());
            FerroDrawingBackend drawingBackend = new(runtime, ownsRuntime: false);
            FerroTextRendererService textRenderer = new(drawingBackend);
            FerroFontCatalog fontCatalog = new();
            FerroClipboardService clipboard = new(dispatcher, runtime);
            FerroNativePlatformServices nativeServices = new(runtime, dispatcher, windows);

            CurrentRuntime = runtime;
            CurrentDispatcher = dispatcher;
            CurrentWindowService = windows;
            CurrentMonitorService = monitors;
            CurrentNativeServices = nativeServices;

            LibreDrawingBackendRegistry.RegisterInstance(drawingBackend, setAsDefault: true);

            return new LibrePlatformServices(
                dispatcher,
                timers,
                handles,
                windows,
                monitors,
                painting,
                UnsupportedLibreDesktopCaptureService.Instance,
                UnsupportedLibreNativeFontInteropService.Instance,
                UnsupportedLibreNativeGraphicsInteropService.Instance,
                UnsupportedLibreVisualStyleService.Instance,
                DefaultLibreSystemSettingsService.Instance,
                textRenderer,
                DefaultLibrePowerStatusService.Instance,
                new ManagedLibreMessageBoxService(
                    dispatcher,
                    handles,
                    windows,
                    monitors,
                    painting,
                    textRenderer),
                new ManagedLibreColorDialogService(
                    dispatcher,
                    handles,
                    windows,
                    monitors,
                    painting,
                    textRenderer),
                new ManagedLibreFontDialogService(
                    dispatcher,
                    handles,
                    windows,
                    monitors,
                    painting,
                    textRenderer,
                    fontCatalog),
                UnsupportedLibreFileDialogService.Instance,
                new DefaultLibreInputLanguageService(CultureInfo.CurrentCulture),
                UnsupportedLibreDragDropService.Instance,
                popups,
                clipboard);
        }
        catch
        {
            runtime.Dispose();
            throw;
        }
    }

    public static LibrePlatformServices CreateServices(
        FerroHostWindowBackend windowBackend,
        FerroHostRenderBackend renderBackend = FerroHostRenderBackend.Auto)
        => CreateServices(new FerroPlatformOptions
        {
            WindowBackend = windowBackend,
            RenderBackend = renderBackend,
        });

    public static void Register(FerroPlatformOptions? options = null)
    {
        RegisterProvider();
        LibrePlatform.Register(CreateServices(options));
    }

    public static void Register(
        FerroHostWindowBackend windowBackend,
        FerroHostRenderBackend renderBackend = FerroHostRenderBackend.Auto)
        => Register(new FerroPlatformOptions
        {
            WindowBackend = windowBackend,
            RenderBackend = renderBackend,
        });

    /// <summary>
    /// Registers <see cref="FerroPlatformProvider"/> with <see cref="LibrePlatformRegistry"/>
    /// without eagerly initializing a process-wide <see cref="LibrePlatform"/> instance.
    /// </summary>
    public static void RegisterProvider()
    {
        LibrePlatformRegistry.RegisterProvider(FerroPlatformProvider.Instance);
    }
}
