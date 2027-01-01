// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using LibreWinForms.Platform;
using ProGPU.Backend;

namespace LibreWinForms.ProGPU;

/// <summary>Creates and registers the source-built ProGPU/Silk.NET WinForms backend.</summary>
public static class ProGpuPlatform
{
    /// <summary>Creates the normal source backend with explicit native-dialog admission.</summary>
    public static LibrePlatformServices CreateServices(bool enableNativeModalSessions)
        => CreateServices(
            UnsupportedLibreDesktopCaptureService.Instance,
            UnsupportedLibreNativeFontInteropService.Instance,
            UnsupportedLibreNativeGraphicsInteropService.Instance,
            enableNativeModalSessions);

    /// <summary>Creates the backend with an explicit immutable DX12 compiler policy.</summary>
    public static LibrePlatformServices CreateServices(bool enableNativeModalSessions, WgpuDx12CompilerOptions? dx12CompilerOptions)
        => CreateServices(
            UnsupportedLibreDesktopCaptureService.Instance,
            UnsupportedLibreNativeFontInteropService.Instance,
            UnsupportedLibreNativeGraphicsInteropService.Instance,
            enableNativeModalSessions, dx12CompilerOptions);

    public static LibrePlatformServices CreateServices()
        => CreateServices(
            UnsupportedLibreDesktopCaptureService.Instance,
            UnsupportedLibreNativeFontInteropService.Instance,
            UnsupportedLibreNativeGraphicsInteropService.Instance);

    public static LibrePlatformServices CreateServices(
        ILibreDesktopCaptureService desktopCapture)
        => CreateServices(
            desktopCapture,
            UnsupportedLibreNativeFontInteropService.Instance,
            UnsupportedLibreNativeGraphicsInteropService.Instance);

    public static LibrePlatformServices CreateServices(
        ILibreDesktopCaptureService desktopCapture,
        ILibreNativeFontInteropService nativeFonts,
        ILibreNativeGraphicsInteropService nativeGraphics)
        => CreateServices(desktopCapture, nativeFonts, nativeGraphics, enableNativeModalSessions: false);

    public static LibrePlatformServices CreateServices(
        ILibreDesktopCaptureService desktopCapture,
        ILibreNativeFontInteropService nativeFonts,
        ILibreNativeGraphicsInteropService nativeGraphics,
        bool enableNativeModalSessions)
        => CreateServices(desktopCapture, nativeFonts, nativeGraphics, enableNativeModalSessions, null);

    private static LibrePlatformServices CreateServices(
        ILibreDesktopCaptureService desktopCapture,
        ILibreNativeFontInteropService nativeFonts,
        ILibreNativeGraphicsInteropService nativeGraphics,
        bool enableNativeModalSessions,
        WgpuDx12CompilerOptions? dx12CompilerOptions)
    {
        ArgumentNullException.ThrowIfNull(desktopCapture);
        ArgumentNullException.ThrowIfNull(nativeFonts);
        ArgumentNullException.ThrowIfNull(nativeGraphics);
        // Before anything starts GLFW, which reads XMODIFIERS once.
        ProGpuDesktopTextInput.PrepareX11BeforeGlfw();
        ProGpuDispatcher dispatcher = new();
        ManagedLibreHandleRegistry handles = new();
        ProGpuTimerService timers = new(dispatcher);
        SilkMonitorService monitors = new();
        SilkWindowService windows = new(dispatcher, handles, monitors)
        {
            EnableNativeModalSessions = enableNativeModalSessions,
            Dx12CompilerOptions = dx12CompilerOptions,
        };
        ProGpuDragDropService dragDrop = new(dispatcher, windows);
        ProGpuPaintService painting = new(dispatcher, handles, windows);
        ProGpuPopupSurfaceService popups = new(dispatcher, windows, painting);
        ProGpuTextRendererService textRenderer = new();
        ILibreFileDialogService fileDialogs = OperatingSystem.IsLinux()
            ? new PreferredLinuxLibreFileDialogService(
                new XdgDesktopPortalLibreFileDialogService(
                    dispatcher,
                    new TmdsXdgFileChooserPortal(),
                    new ProGpuXdgPortalParentWindowProvider(
                        handles,
                        new LibWaylandXdgForeignPortalParentExporter(),
                        ownsWayland: true)),
                new ZenityLibreFileDialogService(dispatcher))
            : OperatingSystem.IsMacOS()
                ? new MacOsAppKitFileDialogService(dispatcher, handles)
                : UnsupportedLibreFileDialogService.Instance;
        ProGpuDesktopCaptureService captureBridge = new(desktopCapture);
        ProGpuNativeDrawingInteropService nativeBridge;
        try
        {
            nativeBridge = new ProGpuNativeDrawingInteropService(nativeFonts, nativeGraphics);
        }
        catch
        {
            captureBridge.Dispose();
            if (fileDialogs is IDisposable disposableFileDialogs)
            {
                disposableFileDialogs.Dispose();
            }

            throw;
        }

        return new LibrePlatformServices(
            dispatcher,
            timers,
            handles,
            windows,
            monitors,
            painting,
            captureBridge,
            nativeBridge,
            nativeBridge,
            new ProGpuVisualStyleService(),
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
                new ProGpuFontCatalog()),
            fileDialogs,
            new DefaultLibreInputLanguageService(CultureInfo.CurrentCulture),
            dragDrop,
            popups,
            new ProGpuClipboardService(dispatcher));
    }

    public static void Register() => RegisterCore(CreateServices);

    public static void Register(bool enableNativeModalSessions)
        => RegisterCore(() => CreateServices(enableNativeModalSessions));

    public static void Register(bool enableNativeModalSessions, WgpuDx12CompilerOptions? dx12CompilerOptions)
        => RegisterCore(() => CreateServices(enableNativeModalSessions, dx12CompilerOptions));

    public static void Register(ILibreDesktopCaptureService desktopCapture)
        => RegisterCore(() => CreateServices(desktopCapture));

    public static void Register(
        ILibreDesktopCaptureService desktopCapture,
        ILibreNativeFontInteropService nativeFonts,
        ILibreNativeGraphicsInteropService nativeGraphics)
        => RegisterCore(() => CreateServices(desktopCapture, nativeFonts, nativeGraphics));

    private static void RegisterCore(Func<LibrePlatformServices> createServices)
    {
        if (LibrePlatform.IsRegistered)
        {
            throw new InvalidOperationException("A LibreWinForms platform backend is already registered.");
        }

        LibrePlatformServices services = createServices();
        try
        {
            LibrePlatform.Register(services);
        }
        catch
        {
            services.Dispose();
            throw;
        }
    }
}
