// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using System.Text;
using FerroUI.Host.Interop;

namespace LibreWinForms.FerroUI;

/// <summary>
/// Exposes FerroUI Host C-ABI v1.3 native platform services (theme, URI launcher, safe-area insets,
/// soft keyboard IME options, Android back navigation, haptics, and async file dialogs) to LibreWinForms apps.
/// </summary>
public sealed class FerroNativePlatformServices
{
    private readonly FerroHostRuntime _runtime;
    private readonly FerroDispatcher _dispatcher;
    private readonly FerroWindowService _windows;

    public FerroNativePlatformServices(
        FerroHostRuntime runtime,
        FerroDispatcher dispatcher,
        FerroWindowService windows)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _windows = windows ?? throw new ArgumentNullException(nameof(windows));
    }

    public FerroHostThemeInfo GetSystemTheme()
    {
        FerroEventLoop? loop = _runtime.TryGetEventLoop();
        if (loop is not null && !loop.IsDisposed)
        {
            return loop.GetTheme();
        }

        return default;
    }

    public bool TryLaunchUri(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
        {
            return false;
        }

        FerroEventLoop? loop = _runtime.TryGetEventLoop();
        if (loop is not null && !loop.IsDisposed)
        {
            return loop.TryLaunchUri(uri);
        }

        return false;
    }

    public unsafe ulong TryOpenFileDialogAsync(
        FerroHostFileDialogKind kind,
        string? title = null,
        string? suggestedFileName = null,
        string? filters = null,
        bool allowMultiple = false)
    {
        FerroEventLoop? loop = _runtime.TryGetEventLoop();
        if (loop is null || loop.IsDisposed)
        {
            return 0UL;
        }

        byte[]? titleBytes = string.IsNullOrEmpty(title) ? null : Encoding.UTF8.GetBytes(title);
        byte[]? nameBytes = string.IsNullOrEmpty(suggestedFileName) ? null : Encoding.UTF8.GetBytes(suggestedFileName);
        byte[]? filterBytes = string.IsNullOrEmpty(filters) ? null : Encoding.UTF8.GetBytes(filters);
        fixed (byte* pTitle = titleBytes)
        fixed (byte* pName = nameBytes)
        fixed (byte* pFilter = filterBytes)
        {
            FerroHostFileDialogDesc desc = new()
            {
                StructSize = (uint)sizeof(FerroHostFileDialogDesc),
                Kind = kind,
                Flags = allowMultiple ? 1u : 0u,
                TitleUtf8 = pTitle,
                TitleLen = (uint)(titleBytes?.Length ?? 0),
                SuggestedNameUtf8 = pName,
                SuggestedNameLen = (uint)(nameBytes?.Length ?? 0),
                FiltersUtf8 = pFilter,
                FiltersLen = (uint)(filterBytes?.Length ?? 0),
            };
            FerroWindow? owner = _windows.FirstOpenWindow?.NativeWindow;
            return loop.TryOpenFileDialogAsync(owner, in desc);
        }
    }

    public string ReadAsyncResultUtf8(ulong requestId)
    {
        FerroEventLoop? loop = _runtime.TryGetEventLoop();
        if (loop is null || loop.IsDisposed)
        {
            return string.Empty;
        }

        return loop.ReadAsyncResultUtf8(requestId);
    }

    public FerroHostInsets GetPrimaryWindowInsets()
        => _windows.FirstOpenWindow?.GetInsets() ?? default;

    public void SetPrimaryBackHandled(bool canGoBack)
        => _windows.FirstOpenWindow?.SetBackHandled(canGoBack);

    public void TriggerHapticFeedback(uint actionCode = 0u, uint feedbackType = 3u)
        => _windows.FirstOpenWindow?.TriggerHapticFeedback(actionCode, feedbackType);

    public void InjectEvents(ReadOnlySpan<FerroHostEventRecord> records)
        => _dispatcher.InjectEvents(records);
}

/// <summary>
/// Minimal unified host controller for Android (<c>Activity</c>/<c>SurfaceView</c>),
/// iOS (<c>CAMetalLayer</c>/<c>CADisplayLink</c>), and Browser WASM (<c>&lt;canvas&gt;</c>/<c>requestAnimationFrame</c>).
/// Drives an existing unmodified WinForms <c>Form</c> without blocking the OS UI thread.
/// </summary>
public sealed class FerroExternalHostSession : IDisposable
{
    private readonly FerroDispatcher _dispatcher;
    private readonly FerroWindowService _windows;
    private readonly FerroMonitorService _monitors;
    private bool _disposed;

    private FerroExternalHostSession(
        FerroDispatcher dispatcher,
        FerroWindowService windows,
        FerroMonitorService monitors)
    {
        _dispatcher = dispatcher;
        _windows = windows;
        _monitors = monitors;
    }

    /// <summary>
    /// Ensures FerroUI is registered in non-blocking <see cref="FerroHostLoopMode.ExternalPumped"/> mode
    /// and returns the active host session controller.
    /// </summary>
    public static FerroExternalHostSession AttachOrCreate(
        FerroHostWindowBackend windowBackend = FerroHostWindowBackend.Auto,
        FerroHostRenderBackend renderBackend = FerroHostRenderBackend.Auto)
    {
        if (FerroPlatform.CurrentDispatcher is null || FerroPlatform.CurrentWindowService is null || FerroPlatform.CurrentMonitorService is null)
        {
            FerroPlatform.Register(new FerroPlatformOptions
            {
                WindowBackend = windowBackend,
                RenderBackend = renderBackend,
                LoopMode = FerroHostLoopMode.ExternalPumped,
                SingleViewPopups = true,
            });
        }

        return new FerroExternalHostSession(
            FerroPlatform.CurrentDispatcher!,
            FerroPlatform.CurrentWindowService!,
            FerroPlatform.CurrentMonitorService!);
    }

    public FerroLibreWindow? PrimaryWindow => _windows.FirstOpenWindow;

    public FerroHostRenderBackend ActiveRenderBackend
        => FerroPlatform.CurrentRuntime?.TryGetRenderer()?.Backend ?? FerroHostRenderBackend.Auto;

    public void AttachSurface(
        FerroHostRawWindowKind windowKind,
        FerroHostRawDisplayKind displayKind,
        ulong windowPtr,
        ulong displayPtr,
        uint physicalWidth,
        uint physicalHeight,
        float scaleFactor)
    {
        float s = float.IsFinite(scaleFactor) && scaleFactor is > 0f and <= 8f ? scaleFactor : 1f;
        int logicalW = Math.Max(1, (int)Math.Round(physicalWidth / (double)s, MidpointRounding.AwayFromZero));
        int logicalH = Math.Max(1, (int)Math.Round(physicalHeight / (double)s, MidpointRounding.AwayFromZero));
        _monitors.UpdateViewport(logicalW, logicalH, s);

        FerroHostRawHandles handles = new()
        {
            WindowKind = windowKind,
            DisplayKind = displayKind,
            WindowPtr = windowPtr,
            DisplayPtr = displayPtr,
        };
        _windows.SetPendingExternalSurface(in handles, physicalWidth, physicalHeight, s);

        if (_windows.FirstOpenWindow is { } window)
        {
            window.AttachExternalSurface(in handles, physicalWidth, physicalHeight, s);
        }
    }

    public void Resize(uint physicalWidth, uint physicalHeight, float scaleFactor)
    {
        float s = float.IsFinite(scaleFactor) && scaleFactor is > 0f and <= 8f ? scaleFactor : 1f;
        int logicalW = Math.Max(1, (int)Math.Round(physicalWidth / (double)s, MidpointRounding.AwayFromZero));
        int logicalH = Math.Max(1, (int)Math.Round(physicalHeight / (double)s, MidpointRounding.AwayFromZero));
        _monitors.UpdateViewport(logicalW, logicalH, s);
        _windows.FirstOpenWindow?.NotifyExternalResize(physicalWidth, physicalHeight, s);
    }

    public void DetachSurface()
    {
        _windows.ClearPendingExternalSurface();
        _windows.FirstOpenWindow?.DetachExternalSurface();
    }

    public void StepFrame(double timestampMs)
    {
        if (!_disposed)
        {
            _dispatcher.StepFrame(timestampMs);
        }
    }

    public void InjectPointerMove(float x, float y, uint modifiers = 0u)
    {
        if (_windows.FirstOpenWindow is not { } win)
        {
            return;
        }

        FerroHostEventRecord rec = new()
        {
            Kind = FerroHostEventKind.PointerMoved,
            Window = win.NativeWindowHandle,
            F32_0 = x,
            F32_1 = y,
            Flags = modifiers,
        };
        _dispatcher.InjectEvents(MemoryMarshal.CreateReadOnlySpan(ref rec, 1));
    }

    public void InjectPointerButton(float x, float y, int buttonCode, bool pressed, uint modifiers = 0u)
    {
        if (_windows.FirstOpenWindow is not { } win)
        {
            return;
        }

        FerroHostEventRecord rec = new()
        {
            Kind = FerroHostEventKind.PointerButton,
            Window = win.NativeWindowHandle,
            F32_0 = x,
            F32_1 = y,
            I32_0 = buttonCode,
            Flags = (pressed ? 1u : 0u) | ((modifiers & 0x3Fu) << 8),
        };
        _dispatcher.InjectEvents(MemoryMarshal.CreateReadOnlySpan(ref rec, 1));
    }

    public void InjectPointerWheel(float x, float y, float deltaX, float deltaY, uint modifiers = 0u)
    {
        if (_windows.FirstOpenWindow is not { } win)
        {
            return;
        }

        FerroHostEventRecord rec = new()
        {
            Kind = FerroHostEventKind.PointerWheel,
            Window = win.NativeWindowHandle,
            F32_0 = x,
            F32_1 = y,
            F32_2 = deltaX,
            F32_3 = deltaY,
            Flags = modifiers,
        };
        _dispatcher.InjectEvents(MemoryMarshal.CreateReadOnlySpan(ref rec, 1));
    }

    public void InjectKey(int ferroKey, bool pressed, uint modifiers = 0u)
    {
        if (_windows.FirstOpenWindow is not { } win)
        {
            return;
        }

        FerroHostEventRecord rec = new()
        {
            Kind = FerroHostEventKind.Key,
            Window = win.NativeWindowHandle,
            I32_0 = ferroKey,
            I32_1 = ferroKey,
            Flags = (pressed ? 1u : 0u) | ((modifiers & 0x3Fu) << 8),
        };
        _dispatcher.InjectEvents(MemoryMarshal.CreateReadOnlySpan(ref rec, 1));
    }

    public void InjectText(string text)
    {
        if (string.IsNullOrEmpty(text) || _windows.FirstOpenWindow is not { } win)
        {
            return;
        }

        Span<byte> utf8 = stackalloc byte[28];
        int written = Encoding.UTF8.GetBytes(text.AsSpan(0, Math.Min(text.Length, 7)), utf8);
        FerroHostEventRecord rec = new()
        {
            Kind = FerroHostEventKind.TextInput,
            Window = win.NativeWindowHandle,
            TextLen = (uint)written,
        };
        for (int i = 0; i < written; i++)
        {
            rec.TextUtf8[i] = utf8[i];
        }

        _dispatcher.InjectEvents(MemoryMarshal.CreateReadOnlySpan(ref rec, 1));
    }

    public void InjectInsets(float left, float top, float right, float bottom, bool edgeToEdge = true)
    {
        if (_windows.FirstOpenWindow is not { } win)
        {
            return;
        }

        FerroHostEventRecord rec = new()
        {
            Kind = FerroHostEventKind.InsetsChanged,
            Window = win.NativeWindowHandle,
            F32_0 = left,
            F32_1 = top,
            F32_2 = right,
            F32_3 = bottom,
            Flags = edgeToEdge ? 1u : 0u,
        };
        _dispatcher.InjectEvents(MemoryMarshal.CreateReadOnlySpan(ref rec, 1));
    }

    public void InjectBackRequested(uint phase = 1u, float progress = 1f)
    {
        if (_windows.FirstOpenWindow is not { } win)
        {
            return;
        }

        FerroHostEventRecord rec = new()
        {
            Kind = FerroHostEventKind.BackRequested,
            Window = win.NativeWindowHandle,
            Flags = phase,
            F32_0 = progress,
        };
        _dispatcher.InjectEvents(MemoryMarshal.CreateReadOnlySpan(ref rec, 1));
    }

    public byte[] ReadFrameRgba(out uint width, out uint height, out uint stride)
    {
        if (_windows.FirstOpenWindow is { } win)
        {
            return win.ReadPixelsRgba(out width, out height, out stride);
        }

        width = 0;
        height = 0;
        stride = 0;
        return [];
    }

    public void Dispose()
    {
        _disposed = true;
    }
}
