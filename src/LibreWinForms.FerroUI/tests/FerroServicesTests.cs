// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using FerroUI.Host.Interop;
using FluentAssertions;
using LibreWinForms.Drawing.Abstractions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.FerroUI.Tests;

public sealed class FerroServicesTests
{
    [Fact]
    public void FerroClipboardService_BridgesRichInProcessDataAndSystemText()
    {
        using FerroDispatcher dispatcher = new();
        string? osText = null;
        FerroClipboardService clipboard = new(
            dispatcher,
            readSystemText: () => osText,
            writeSystemText: text => osText = text);

        clipboard.IsSupported.Should().BeTrue();
        clipboard.GetData().Should().BeNull();

        // Rich in-process payload with text representation publishes text to OS and keeps rich object
        DictionaryDataTransfer rich = new(new Dictionary<string, object?>
        {
            ["UnicodeText"] = "Hello FerroUI",
            ["CustomFormat"] = 42,
        });
        clipboard.SetData(rich, persist: true, retryTimes: 1, retryDelay: 0);

        osText.Should().Be("Hello FerroUI");
        ILibreDataTransfer? retrieved = clipboard.GetData();
        retrieved.Should().BeSameAs(rich);
        retrieved!.GetData("CustomFormat", autoConvert: false).Should().Be(42);

        // External process mutates OS clipboard text -> returns external TextDataTransfer
        osText = "External OS Clipboard";
        ILibreDataTransfer? external = clipboard.GetData();
        external.Should().NotBeSameAs(rich);
        external!.GetData("UnicodeText", autoConvert: true).Should().Be("External OS Clipboard");

        // Rich payload without text survives even when OS clipboard is empty
        osText = string.Empty;
        DictionaryDataTransfer binaryOnly = new(new Dictionary<string, object?>
        {
            ["CustomBinary"] = new byte[] { 1, 2, 3 },
        });
        clipboard.SetData(binaryOnly, persist: false, retryTimes: 0, retryDelay: 0);
        clipboard.GetData().Should().BeSameAs(binaryOnly);

        // Clear resets both OS and managed payload
        clipboard.Clear();
        osText.Should().BeEmpty();
        clipboard.GetData().Should().BeNull();
    }

    [Fact]
    public void FerroTimerService_FiresOneShotAndRepeatingTimersAndCancelsOnDispose()
    {
        using FerroDispatcher dispatcher = new();
        using FerroTimerService timers = new(dispatcher);

        int oneShotCount = 0;
        int repeatingCount = 0;

        using IDisposable oneShot = timers.Start(TimeSpan.FromMilliseconds(5), repeating: false, () => oneShotCount++);
        IDisposable repeating = timers.Start(TimeSpan.FromMilliseconds(5), repeating: true, () =>
        {
            repeatingCount++;
            if (repeatingCount >= 3)
            {
                dispatcher.RequestExit();
            }
        });

        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(5));
        dispatcher.Run(cts.Token);
        repeating.Dispose();

        oneShotCount.Should().Be(1);
        repeatingCount.Should().BeGreaterThanOrEqualTo(3);

        int countAfterDispose = repeatingCount;
        Thread.Sleep(20);
        dispatcher.PumpOnce(maxWaitMs: 0);
        repeatingCount.Should().Be(countAfterDispose);
    }

    [Fact]
    public void FerroMonitorService_MapsScreenInfoAndSelectsNearestMonitor()
    {
        FerroHostScreenInfo[] screens =
        [
            new FerroHostScreenInfo
            {
                BoundsX = 0,
                BoundsY = 0,
                BoundsW = 1920,
                BoundsH = 1080,
                WorkX = 0,
                WorkY = 0,
                WorkW = 1920,
                WorkH = 1040,
                Scaling = 1.0f,
                IsPrimary = 1u,
            },
            new FerroHostScreenInfo
            {
                BoundsX = 1920,
                BoundsY = 0,
                BoundsW = 2560,
                BoundsH = 1440,
                WorkX = 1920,
                WorkY = 0,
                WorkW = 2560,
                WorkH = 1400,
                Scaling = 2.0f,
                IsPrimary = 0u,
            },
        ];

        FerroMonitorService monitors = new(() => screens);
        IReadOnlyList<LibreMonitor> all = monitors.GetMonitors();

        all.Should().HaveCount(2);
        all[0].IsPrimary.Should().BeTrue();
        all[0].Bounds.Should().Be(new LibreRectangle(0, 0, 1920, 1080));
        all[0].WorkArea.Should().Be(new LibreRectangle(0, 0, 1920, 1040));
        all[0].DpiScale.Should().Be(1.0);
        all[0].NativeCoordinateScale.Should().Be(1.0);

        all[1].IsPrimary.Should().BeFalse();
        all[1].DpiScale.Should().Be(2.0);
        all[1].NativeCoordinateScale.Should().Be(2.0);

        LibreMonitor nearestRight = monitors.GetNearest(new LibreRectangle(2100, 100, 400, 300));
        nearestRight.Id.Should().Be("ferro-screen-1");

        FerroMonitorService empty = new(() => []);
        Action getEmpty = () => _ = empty.GetMonitors();
        getEmpty.Should().Throw<PlatformNotSupportedException>();
    }

    [Fact]
    public void FerroDispatcher_SupportsCrossThreadSendRunNestedAndPerThreadScopes()
    {
        using FerroDispatcher dispatcher = new();
        dispatcher.CheckAccess().Should().BeTrue();
        dispatcher.GetForCurrentThread().Should().BeSameAs(dispatcher);

        int posted = 0;
        dispatcher.Post(() => posted++);
        dispatcher.PumpOnce(maxWaitMs: 0);
        posted.Should().Be(1);

        // RunNested terminates cleanly once condition turns false
        int nestedSteps = 0;
        dispatcher.Post(() => nestedSteps++);
        dispatcher.RunNested(() => nestedSteps < 1, CancellationToken.None);
        nestedSteps.Should().Be(1);

        // Cross-thread Send marshals work back to UI thread and propagates exceptions
        int uiThreadObserved = 0;
        Exception? crossThreadError = null;
        Thread worker = new(() =>
        {
            dispatcher.Send(() => uiThreadObserved = Environment.CurrentManagedThreadId);
            try
            {
                dispatcher.Send(() => throw new InvalidOperationException("marshaled-failure"));
            }
            catch (Exception ex)
            {
                crossThreadError = ex;
            }
            finally
            {
                dispatcher.RequestExit();
            }
        });
        worker.Start();

        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(5));
        dispatcher.Run(cts.Token);
        worker.Join(TimeSpan.FromSeconds(5)).Should().BeTrue();

        uiThreadObserved.Should().Be(dispatcher.ManagedThreadId);
        crossThreadError.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be("marshaled-failure");

        // Independent secondary thread scope
        int secondaryThreadId = 0;
        ILibreDispatcher? secondaryDispatcher = null;
        Thread secondary = new(() =>
        {
            secondaryThreadId = Environment.CurrentManagedThreadId;
            secondaryDispatcher = dispatcher.GetForCurrentThread();
            secondaryDispatcher.CheckAccess().Should().BeTrue();
            dispatcher.Release(secondaryDispatcher);
        });
        secondary.Start();
        secondary.Join(TimeSpan.FromSeconds(5)).Should().BeTrue();
        secondaryDispatcher.Should().NotBeNull();
        secondaryDispatcher!.ManagedThreadId.Should().Be(secondaryThreadId);
    }

    [Fact]
    public void FerroTextRendererAndFontCatalog_MeasureDrawAndDiscoverFontsWithoutProGpu()
    {
        FerroTextRendererService textRenderer = new();
        Size singleLine = textRenderer.MeasureText(
            graphics: null,
            "&Save File",
            font: null,
            Size.Empty,
            LibreTextFormat.SingleLine | LibreTextFormat.NoPadding);
        singleLine.Width.Should().BeGreaterThan(0);
        singleLine.Height.Should().BeGreaterThan(0);

        Size wrapped = textRenderer.MeasureText(
            graphics: null,
            "One Two Three Four Five Six Seven Eight",
            font: null,
            new Size(60, 0),
            LibreTextFormat.WordBreak | LibreTextFormat.NoPadding);
        wrapped.Height.Should().BeGreaterThan(singleLine.Height);

        using FerroDrawingCommandSink sink = new();
        LibreDrawingFontSpec fontSpec = new("Sans-Serif", 14f);
        textRenderer.DrawText(
            sink,
            "Click &OK",
            in fontSpec,
            new LibreDrawingRectF(10, 20, 120, 30),
            LibreDrawingColor.Black,
            LibreDrawingColor.White,
            LibreTextFormat.HorizontalCenter | LibreTextFormat.VerticalCenter);

        List<FerroHostSceneOp> ops = FerroDrawingCommandSinkTests.DecodeSceneOps(
            sink.GetWrittenRingSpan(),
            out _,
            out _);
        ops.Should().Contain(FerroHostSceneOp.PushClipRect);
        ops.Should().Contain(FerroHostSceneOp.DrawRect);
        ops.Should().Contain(FerroHostSceneOp.DrawTextUtf8);
        ops.Should().Contain(FerroHostSceneOp.Pop);

        FerroFontCatalog catalog = new();
        IReadOnlyList<LibreFontFamilyInfo> families = catalog.GetFamilies();
        families.Should().NotBeEmpty();
    }

    [Fact]
    public void FerroPlatformCreateServices_WiresAllServicesIncludingManagedDialogsAndDisposesCleanly()
    {
        using LibrePlatformServices services = FerroPlatform.CreateServices(
            new FerroPlatformOptions
            {
                WindowBackend = FerroHostWindowBackend.Headless,
                RenderBackend = FerroHostRenderBackend.SoftwareHeadless,
                LazyNativeInitialization = true,
            });

        services.Dispatcher.Should().BeOfType<FerroDispatcher>();
        services.ThreadDispatchers.Should().BeSameAs(services.Dispatcher);
        services.Timers.Should().BeOfType<FerroTimerService>();
        services.Handles.Should().BeOfType<ManagedLibreHandleRegistry>();
        services.Windows.Should().BeOfType<FerroWindowService>();
        services.Monitors.Should().BeOfType<FerroMonitorService>();
        services.Painting.Should().BeOfType<FerroPaintService>();
        services.Adorners.Should().BeSameAs(services.Painting);
        services.ReversibleDrawing.Should().BeSameAs(services.Painting);
        services.TextRenderer.Should().BeOfType<FerroTextRendererService>();
        services.MessageBoxes.Should().BeOfType<ManagedLibreMessageBoxService>();
        services.ColorDialogs.Should().BeOfType<ManagedLibreColorDialogService>();
        services.FontDialogs.Should().BeOfType<ManagedLibreFontDialogService>();
        services.Popups.Should().BeOfType<FerroPopupSurfaceService>();
        services.Clipboard.Should().BeOfType<FerroClipboardService>();

        LibreDrawingBackendRegistry.TryGet(FerroDrawingBackend.BackendName, out ILibreDrawingBackend? backend).Should().BeTrue();
        backend.Should().BeOfType<FerroDrawingBackend>();
    }

    private sealed class DictionaryDataTransfer(Dictionary<string, object?> data) : ILibreDataTransfer
    {
        public IReadOnlyList<string> Formats => [.. data.Keys];

        public bool Contains(string format, bool autoConvert) => data.ContainsKey(format);

        public object? GetData(string format, bool autoConvert)
            => data.TryGetValue(format, out object? value) ? value : null;
    }
}
