// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FerroUI.Host.Interop;

namespace LibreWinForms.FerroUI;

/// <summary>
/// Owns the native FerroUI Host session handles (<see cref="FerroEventLoop"/>, <see cref="FerroRenderer"/>,
/// and <see cref="FerroCompositor"/>) with deterministic reverse-order teardown.
/// </summary>
public sealed class FerroHostRuntime : IDisposable
{
    private readonly Lock _initLock = new();
    private readonly FerroPlatformOptions _options;
    private FerroEventLoop? _eventLoop;
    private FerroRenderer? _renderer;
    private FerroCompositor? _compositor;
    private bool _disposed;

    public FerroHostRuntime(FerroPlatformOptions? options = null)
    {
        _options = options ?? FerroPlatformOptions.Default;

        if (!string.IsNullOrWhiteSpace(_options.NativeLibraryPath))
        {
            FerroHostLibraryLoader.TryLoad(_options.NativeLibraryPath, out _);
        }

        if (!_options.LazyNativeInitialization)
        {
            EnsureInitialized();
        }
    }

    public FerroPlatformOptions Options => _options;

    public bool IsNativeAvailable => FerroHostLibraryLoader.IsAvailable;

    public bool IsInitialized => Volatile.Read(ref _compositor) is not null;

    public FerroHostCapabilities Capabilities => FerroHostLibraryLoader.Capabilities;

    public FerroEventLoop EventLoop
    {
        get
        {
            EnsureEventLoopInitialized();
            return _eventLoop!;
        }
    }

    public FerroRenderer Renderer
    {
        get
        {
            EnsureRendererInitialized();
            return _renderer!;
        }
    }

    public FerroCompositor Compositor
    {
        get
        {
            EnsureInitialized();
            return _compositor!;
        }
    }

    internal FerroEventLoop? TryGetEventLoop()
    {
        if (_disposed)
        {
            return null;
        }

        FerroEventLoop? current = Volatile.Read(ref _eventLoop);
        if (current is not null)
        {
            return current;
        }

        if (!FerroHostLibraryLoader.IsAvailable)
        {
            return null;
        }

        EnsureEventLoopInitialized();
        return _eventLoop;
    }

    internal FerroRenderer? TryGetRenderer()
    {
        if (_disposed)
        {
            return null;
        }

        FerroRenderer? current = Volatile.Read(ref _renderer);
        if (current is not null)
        {
            return current;
        }

        if (!FerroHostLibraryLoader.IsAvailable)
        {
            return null;
        }

        EnsureRendererInitialized();
        return _renderer;
    }

    public void EnsureInitialized()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Volatile.Read(ref _compositor) is not null)
        {
            return;
        }

        lock (_initLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            EnsureNativeLoadedLocked();
            _eventLoop ??= FerroEventLoop.Create(ResolveEffectiveWindowBackend(_options.WindowBackend));
            _renderer ??= FerroRenderer.Create(
                _options.RenderBackend,
                _options.MaxGpuCacheBytes > 0
                    ? FerroHostRendererConfig.CreateDefault(_options.MaxGpuCacheBytes)
                    : null);
            _compositor ??= _renderer.CreateCompositor(
                FerroHostCompositorConfig.CreateDefault(_options.CompositorFlags, _options.MaxDirtyRects));
        }
    }

    private static FerroHostWindowBackend ResolveEffectiveWindowBackend(FerroHostWindowBackend requested)
    {
        FerroHostCapabilities caps = FerroHostLibraryLoader.Capabilities;
        if (requested == FerroHostWindowBackend.Android && (caps & FerroHostCapabilities.WinAndroid) == 0)
        {
            return FerroHostWindowBackend.Headless;
        }

        if (requested == FerroHostWindowBackend.IOS && (caps & FerroHostCapabilities.WinIOS) == 0)
        {
            return FerroHostWindowBackend.Headless;
        }

        if (requested == FerroHostWindowBackend.Browser && (caps & FerroHostCapabilities.WinBrowser) == 0)
        {
            return FerroHostWindowBackend.Headless;
        }

        if (requested == FerroHostWindowBackend.Auto &&
            (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS() || OperatingSystem.IsBrowser()))
        {
            return FerroHostWindowBackend.Headless;
        }

        return requested;
    }

    private void EnsureEventLoopInitialized()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Volatile.Read(ref _eventLoop) is not null)
        {
            return;
        }

        lock (_initLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            EnsureNativeLoadedLocked();
            _eventLoop ??= FerroEventLoop.Create(ResolveEffectiveWindowBackend(_options.WindowBackend));
        }
    }

    private void EnsureRendererInitialized()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Volatile.Read(ref _renderer) is not null)
        {
            return;
        }

        lock (_initLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            EnsureNativeLoadedLocked();
            // Ensure the OS EventLoop initializes first so ambient IPlatformGraphics
            // (MetalPlatformGraphics, Win32Platform, FerroX11Platform) is published in
            // FerroLocator before GPU renderers (Quartz, ProGpu, ProGpuRust, Skia,
            // SkiaGraphite, VelloGpu, VelloHybrid, Direct2D) create their contexts.
            if (_eventLoop is null || _eventLoop.IsDisposed)
            {
                try
                {
                    _eventLoop = FerroEventLoop.Create(ResolveEffectiveWindowBackend(_options.WindowBackend));
                }
                catch (FerroHostException)
                {
                    // Allow pure offscreen/headless renderers to proceed even if native windowing is unavailable.
                }
            }

            _renderer ??= FerroRenderer.Create(
                _options.RenderBackend,
                _options.MaxGpuCacheBytes > 0
                    ? FerroHostRendererConfig.CreateDefault(_options.MaxGpuCacheBytes)
                    : null);
        }
    }

    private void EnsureNativeLoadedLocked()
    {
        if (!string.IsNullOrWhiteSpace(_options.NativeLibraryPath) && !FerroHostLibraryLoader.IsAvailable)
        {
            if (!FerroHostLibraryLoader.TryLoad(_options.NativeLibraryPath, out string? error))
            {
                throw new DllNotFoundException(
                    error ?? $"Unable to load FerroUI native host library from '{_options.NativeLibraryPath}'.");
            }
        }
    }

    public void Dispose()
    {
        FerroCompositor? compositor;
        FerroRenderer? renderer;
        FerroEventLoop? eventLoop;

        lock (_initLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            compositor = _compositor;
            renderer = _renderer;
            eventLoop = _eventLoop;
            _compositor = null;
            _renderer = null;
            _eventLoop = null;
        }

        compositor?.Dispose();
        renderer?.Dispose();
        eventLoop?.Dispose();
    }
}
