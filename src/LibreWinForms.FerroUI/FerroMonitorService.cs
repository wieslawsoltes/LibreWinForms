// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FerroUI.Host.Interop;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

/// <summary>
/// Display monitor service backed by <c>ferro_host_screens_enumerate</c>.
/// </summary>
public sealed class FerroMonitorService : ILibreMonitorService
{
    private readonly Func<FerroHostScreenInfo[]> _enumerateScreens;
    private readonly bool _allowEmptyFallback;
    private int _fallbackWidth = 1280;
    private int _fallbackHeight = 720;
    private double _fallbackScale = 1d;

    public FerroMonitorService(FerroHostRuntime runtime)
        : this(
            () =>
            {
                ArgumentNullException.ThrowIfNull(runtime);
                try
                {
                    return runtime.EventLoop.EnumerateScreens();
                }
                catch (FerroHostException)
                {
                    return [];
                }
            },
            allowEmptyFallback: runtime?.Options.WindowBackend == FerroHostWindowBackend.Headless
                || OperatingSystem.IsBrowser()
                || OperatingSystem.IsAndroid()
                || OperatingSystem.IsIOS()
                || OperatingSystem.IsLinux())
    {
    }

    public FerroMonitorService(Func<FerroHostScreenInfo[]> enumerateScreens)
        : this(enumerateScreens, allowEmptyFallback: false)
    {
    }

    private FerroMonitorService(Func<FerroHostScreenInfo[]> enumerateScreens, bool allowEmptyFallback)
    {
        _enumerateScreens = enumerateScreens ?? throw new ArgumentNullException(nameof(enumerateScreens));
        _allowEmptyFallback = allowEmptyFallback;
    }

    /// <summary>Updates the virtual primary display dimensions used on mobile/browser single-view hosts.</summary>
    public void UpdateViewport(int width, int height, double scale = 1d)
    {
        if (width > 0)
        {
            _fallbackWidth = width;
        }

        if (height > 0)
        {
            _fallbackHeight = height;
        }

        if (double.IsFinite(scale) && scale is > 0d and <= 8d)
        {
            _fallbackScale = scale;
        }
    }

    public IReadOnlyList<LibreMonitor> GetMonitors()
    {
        FerroHostScreenInfo[] screens = _enumerateScreens();
        if (screens.Length == 0)
        {
            if (_allowEmptyFallback || OperatingSystem.IsBrowser() || OperatingSystem.IsAndroid() || OperatingSystem.IsIOS())
            {
                LibreRectangle fallbackBounds = new(0, 0, _fallbackWidth, _fallbackHeight);
                return
                [
                    new LibreMonitor(
                        Id: "ferro-screen-0",
                        Bounds: fallbackBounds,
                        WorkArea: fallbackBounds,
                        DpiScale: _fallbackScale,
                        IsPrimary: true,
                        BitsPerPixel: 32,
                        DisplayName: "DISPLAY1")
                    {
                        NativeCoordinateScale = _fallbackScale,
                    },
                ];
            }

            throw new PlatformNotSupportedException("FerroUI host returned an empty monitor inventory.");
        }

        LibreMonitor[] result = new LibreMonitor[screens.Length];
        bool hasPrimary = false;
        for (int i = 0; i < screens.Length; i++)
        {
            FerroHostScreenInfo s = screens[i];
            double scale = float.IsFinite(s.Scaling) && s.Scaling > 0f && s.Scaling <= 8f
                ? s.Scaling
                : 1d;
            LibreRectangle bounds = new(s.BoundsX, s.BoundsY, Math.Max(0, s.BoundsW), Math.Max(0, s.BoundsH));
            LibreRectangle workArea = s.WorkW > 0 && s.WorkH > 0
                ? new LibreRectangle(s.WorkX, s.WorkY, s.WorkW, s.WorkH)
                : bounds;
            bool isPrimary = s.IsPrimary != 0u;
            hasPrimary |= isPrimary;

            result[i] = new LibreMonitor(
                Id: $"ferro-screen-{i}",
                Bounds: bounds,
                WorkArea: workArea,
                DpiScale: scale,
                IsPrimary: isPrimary,
                BitsPerPixel: 32,
                DisplayName: $"DISPLAY{i + 1}")
            {
                NativeCoordinateScale = scale,
            };
        }

        if (!hasPrimary)
        {
            result[0] = result[0] with { IsPrimary = true };
        }

        return result;
    }

    public LibreMonitor GetNearest(LibreRectangle bounds)
        => LibreMonitorSelection.GetNearest(GetMonitors(), bounds);
}
