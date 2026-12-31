// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using FerroUI.Host.Interop;
using Xunit;

namespace LibreWinForms.FerroUI.Tests;

public sealed class FerroAllPlatformTests
{
    [Fact]
    public void AbiV13StructSizesMatchNativeHeader()
    {
        Assert.Equal(48, Unsafe.SizeOf<FerroHostInsets>());
        Assert.Equal(32, Unsafe.SizeOf<FerroHostTextInputOptions>());
        Assert.Equal(32, Unsafe.SizeOf<FerroHostThemeInfo>());
        Assert.Equal(96, Unsafe.SizeOf<FerroHostEventRecord>());
        Assert.Equal(120, Unsafe.SizeOf<FerroHostUiQuad>());
    }

    [Fact]
    public void ExternalPumpedDispatcherStepFrameAndNonBlockingRun()
    {
        using var runtime = new FerroHostRuntime(new FerroPlatformOptions
        {
            WindowBackend = FerroHostWindowBackend.Headless,
            LoopMode = FerroHostLoopMode.ExternalPumped,
            LazyNativeInitialization = true,
        });
        using var dispatcher = new FerroDispatcher(runtime, ownsRuntime: false);
        Assert.True(dispatcher.IsExternalPumped);

        bool ran = false;
        dispatcher.Post(() => ran = true);
        dispatcher.StepFrame(16.6);
        Assert.True(ran);

        // ExternalPumped Run must return immediately without blocking the OS UI thread.
        bool ranInRun = false;
        dispatcher.Post(() => ranInRun = true);
        dispatcher.Run(CancellationToken.None);
        Assert.True(ranInRun);
    }

    [Fact]
    public void DispatcherInjectsAndRoutesV13MobileBrowserEvents()
    {
        using var dispatcher = new FerroDispatcher(runtime: null, ownsRuntime: false);

        float insetTop = 0f;
        bool paneOpen = false;
        uint backPhase = 0u;
        ulong asyncId = 0UL;
        bool isDark = false;

        dispatcher.InsetsChanged += (_, _, top, _, _, _) => insetTop = top;
        dispatcher.InputPaneChanged += (_, open, _, _, _, _) => paneOpen = open;
        dispatcher.BackRequested += (_, phase, _, _, _, _) => backPhase = phase;
        dispatcher.AsyncResultReceived += (id, _, _) => asyncId = id;
        dispatcher.ThemeChanged += (dark, _) => isDark = dark;

        FerroHostEventRecord[] records =
        [
            new() { Kind = FerroHostEventKind.InsetsChanged, Window = 1, F32_1 = 44f, Flags = 1u },
            new() { Kind = FerroHostEventKind.InputPaneChanged, Window = 1, Flags = 1u, F32_3 = 280f },
            new() { Kind = FerroHostEventKind.BackRequested, Window = 1, Flags = 2u },
            new() { Kind = FerroHostEventKind.AsyncResult, U64_0 = 99UL, I32_0 = 0, I32_1 = 16 },
            new() { Kind = FerroHostEventKind.ThemeChanged, Flags = 1u },
        ];
        dispatcher.InjectEvents(records);

        Assert.Equal(44f, insetTop);
        Assert.True(paneOpen);
        Assert.Equal(2u, backPhase);
        Assert.Equal(99UL, asyncId);
        Assert.True(isDark);
    }

    [Fact]
    public void MonitorServiceUpdateViewportRetainsDimensions()
    {
        var monitorService = new FerroMonitorService(() =>
        [
            new FerroHostScreenInfo
            {
                BoundsW = 1080,
                BoundsH = 2400,
                WorkW = 1080,
                WorkH = 2300,
                Scaling = 3.0f,
                IsPrimary = 1u,
            },
        ]);
        monitorService.UpdateViewport(412, 915, 2.625);
        var monitors = monitorService.GetMonitors();
        Assert.Single(monitors);
        Assert.Equal(1080, monitors[0].Bounds.Width);
        Assert.Equal(3.0, monitors[0].DpiScale);
    }
}
