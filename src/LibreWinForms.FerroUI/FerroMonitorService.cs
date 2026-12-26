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

    public FerroMonitorService(FerroHostRuntime runtime)
        : this(() =>
        {
            ArgumentNullException.ThrowIfNull(runtime);
            return runtime.EventLoop.EnumerateScreens();
        })
    {
    }

    public FerroMonitorService(Func<FerroHostScreenInfo[]> enumerateScreens)
    {
        _enumerateScreens = enumerateScreens ?? throw new ArgumentNullException(nameof(enumerateScreens));
    }

    public IReadOnlyList<LibreMonitor> GetMonitors()
    {
        FerroHostScreenInfo[] screens = _enumerateScreens();
        if (screens.Length == 0)
        {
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
