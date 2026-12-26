// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using FerroUI.Host.Interop;
using FluentAssertions;
using LibreWinForms.Drawing.Abstractions;
using Xunit;

namespace LibreWinForms.FerroUI.Tests;

public sealed class DrawingBackendRegistryTests : IDisposable
{
    public DrawingBackendRegistryTests()
    {
        LibreDrawingBackendRegistry.Clear();
    }

    public void Dispose()
    {
        LibreDrawingBackendRegistry.Clear();
    }

    [Fact]
    public void RegisterSwitchAndUnregister_WorksAcrossMultipleBackends()
    {
        int ferroCreated = 0;
        LibreDrawingBackendRegistry.Register("FerroUI", () =>
        {
            ferroCreated++;
            return new FerroDrawingBackend();
        });

        using NamedStubDrawingBackend proGpuStub = new("ProGPU");
        LibreDrawingBackendRegistry.RegisterInstance(proGpuStub);

        LibreDrawingBackendRegistry.DefaultBackendName.Should().Be("FerroUI");
        LibreDrawingBackendRegistry.GetRegisteredNames().Should().Contain(["FerroUI", "ProGPU"]);
        ferroCreated.Should().Be(0);

        ILibreDrawingBackend first = LibreDrawingBackendRegistry.GetDefault();
        ILibreDrawingBackend second = LibreDrawingBackendRegistry.GetDefault();
        first.Should().BeSameAs(second);
        first.Name.Should().Be("FerroUI");
        ferroCreated.Should().Be(1);

        // Switch default to ProGPU
        LibreDrawingBackendRegistry.SetDefault("ProGPU");
        LibreDrawingBackendRegistry.DefaultBackendName.Should().Be("ProGPU");
        LibreDrawingBackendRegistry.GetDefault().Should().BeSameAs(proGpuStub);

        // Unregister ProGPU -> default falls back to FerroUI
        LibreDrawingBackendRegistry.Unregister("ProGPU").Should().BeTrue();
        LibreDrawingBackendRegistry.DefaultBackendName.Should().Be("FerroUI");
        LibreDrawingBackendRegistry.GetDefault().Should().BeSameAs(first);

        // Unregister remaining backend -> TryGetDefault returns false and GetDefault throws
        LibreDrawingBackendRegistry.Unregister("FerroUI").Should().BeTrue();
        LibreDrawingBackendRegistry.TryGetDefault(out _).Should().BeFalse();
        Action getDefault = () => _ = LibreDrawingBackendRegistry.GetDefault();
        getDefault.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void DrawingPrimitives_ConvertColorsAndMatchUiQuadAbiLayout()
    {
        LibreDrawingColor color = new(0x12, 0x34, 0x56, 0x78);
        color.ToRgba8().Should().Be(0x12345678u);
        LibreDrawingColor.FromRgba8(0x12345678u).Should().Be(color);
        color.ToArgb().Should().Be(unchecked((int)0x78123456));
        LibreDrawingColor.FromArgb(unchecked((int)0x78123456)).Should().Be(color);

        Unsafe.SizeOf<LibreDrawingUiQuad>().Should().Be(120);
        Unsafe.SizeOf<LibreDrawingUiQuad>().Should().Be(Unsafe.SizeOf<FerroHostUiQuad>());

        LibreDrawingRectF a = new(10, 20, 100, 50);
        LibreDrawingRectF b = new(50, 40, 20, 20);
        LibreDrawingRectF c = new(200, 200, 10, 10);
        a.IntersectsWith(b).Should().BeTrue();
        a.IntersectsWith(c).Should().BeFalse();
    }

    private sealed class NamedStubDrawingBackend(string name) : ILibreDrawingBackend
    {
        private readonly FerroDrawingBackend _inner = new();

        public string Name { get; } = name;

        public ILibreBitmapBackend Bitmaps => _inner.Bitmaps;

        public ILibreGeometryBackend Geometries => _inner.Geometries;

        public ILibreTextShapingBackend TextShaping => _inner.TextShaping;

        public ILibreDrawingCommandSink CreateCommandSink() => _inner.CreateCommandSink();

        public void Dispose() => _inner.Dispose();
    }
}
