// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using FerroUI.Host.Interop;
using FluentAssertions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.FerroUI.Tests;

public sealed class FerroEventTranslationTests
{
    [Fact]
    public void TranslateModifiers_CorrectlyMapsSwappedAltAndShiftBits()
    {
        // FerroUI: Alt=1, Control=2, Shift=4, Meta=8
        // LibreWinForms: Shift=1, Control=2, Alt=4, Meta=8
        FerroInputTranslator.TranslateModifiers(1u).Should().Be(LibreInputModifiers.Alt);
        FerroInputTranslator.TranslateModifiers(2u).Should().Be(LibreInputModifiers.Control);
        FerroInputTranslator.TranslateModifiers(4u).Should().Be(LibreInputModifiers.Shift);
        FerroInputTranslator.TranslateModifiers(8u).Should().Be(LibreInputModifiers.Meta);
        FerroInputTranslator.TranslateModifiers(1u | 2u | 4u | 8u).Should().Be(
            LibreInputModifiers.Alt | LibreInputModifiers.Control | LibreInputModifiers.Shift | LibreInputModifiers.Meta);
    }

    [Fact]
    public void TranslateKey_MapsLettersDigitsFunctionsNavigationAndPunctuation()
    {
        FerroInputTranslator.TranslateKey(44).Should().Be(LibreKey.A);
        FerroInputTranslator.TranslateKey(69).Should().Be(LibreKey.Z);
        FerroInputTranslator.TranslateKey(34).Should().Be(LibreKey.D0);
        FerroInputTranslator.TranslateKey(43).Should().Be(LibreKey.D9);
        FerroInputTranslator.TranslateKey(90).Should().Be(LibreKey.F1);
        FerroInputTranslator.TranslateKey(101).Should().Be(LibreKey.F12);
        FerroInputTranslator.TranslateKey(6).Should().Be(LibreKey.Enter);
        FerroInputTranslator.TranslateKey(3).Should().Be(LibreKey.Tab);
        FerroInputTranslator.TranslateKey(13).Should().Be(LibreKey.Escape);
        FerroInputTranslator.TranslateKey(2).Should().Be(LibreKey.Backspace);
        FerroInputTranslator.TranslateKey(18).Should().Be(LibreKey.Space);
        FerroInputTranslator.TranslateKey(23).Should().Be(LibreKey.Left);
        FerroInputTranslator.TranslateKey(24).Should().Be(LibreKey.Up);
        FerroInputTranslator.TranslateKey(25).Should().Be(LibreKey.Right);
        FerroInputTranslator.TranslateKey(26).Should().Be(LibreKey.Down);
        FerroInputTranslator.TranslateKey(116).Should().Be(LibreKey.LeftShift);
        FerroInputTranslator.TranslateKey(118).Should().Be(LibreKey.LeftControl);
        FerroInputTranslator.TranslateKey(120).Should().Be(LibreKey.LeftAlt);
        FerroInputTranslator.TranslateKey(140).Should().Be(LibreKey.Semicolon);
        FerroInputTranslator.TranslateKey(99999).Should().Be(LibreKey.Unknown);
    }

    [Fact]
    public void Fhe1EventRing_ZeroAllocationReaderTranslatesPointerKeyTextImeAndFocusEvents()
    {
        FerroHostEventRecord keyDown = new()
        {
            Kind = FerroHostEventKind.Key,
            Flags = 1u | ((2u | 4u) << 4), // pressed + Ctrl + Shift
            Window = 100UL,
            TimestampMs = 1234UL,
            I32_0 = 46, // Key::C
        };

        FerroHostEventRecord textInput = CreateInlineTextRecord(
            FerroHostEventKind.TextInput,
            flags: 0u,
            window: 100UL,
            timestampMs: 1235UL,
            text: "Żółć!");

        FerroHostEventRecord pointerDown = new()
        {
            Kind = FerroHostEventKind.PointerButton,
            Flags = 1u | (1u << 4), // pressed + Alt
            Window = 100UL,
            TimestampMs = 1236UL,
            F32_0 = 50f,
            F32_1 = 25f,
            I32_0 = 1, // Right -> Secondary
        };

        FerroHostEventRecord pointerWheel = new()
        {
            Kind = FerroHostEventKind.PointerWheel,
            Flags = 2u, // Control
            Window = 100UL,
            TimestampMs = 1237UL,
            F32_0 = 50f,
            F32_1 = 25f,
            F32_2 = 0.5f,
            F32_3 = -1.0f,
        };

        FerroHostEventRecord imeCommit = CreateInlineTextRecord(
            FerroHostEventKind.Ime,
            flags: (uint)FerroHostImeKind.Commit,
            window: 100UL,
            timestampMs: 1238UL,
            text: "日本語");

        FerroHostEventRecord focused = new()
        {
            Kind = FerroHostEventKind.Focused,
            Flags = 1u,
            Window = 100UL,
            TimestampMs = 1239UL,
        };

        byte[] ring = BuildEventRing(keyDown, textInput, pointerDown, pointerWheel, imeCommit, focused);
        FerroEventReader reader = new(ring);

        reader.IsValid.Should().BeTrue();
        reader.EventCount.Should().Be(6);

        List<LibreInputEvent> translated = [];
        foreach (FerroHostEventRecord rec in reader)
        {
            if (FerroInputTranslator.TryTranslateInputEvent(
                in rec,
                LibreWindowCoordinateMode.DevicePixels,
                dpiScale: 2.0,
                framebufferScale: 2.0,
                out LibreInputEvent ev))
            {
                translated.Add(ev);
            }
        }

        translated.Should().HaveCount(6);

        translated[0].Kind.Should().Be(LibreInputEventKind.KeyDown);
        translated[0].Key.Should().Be(LibreKey.C);
        translated[0].Modifiers.Should().Be(LibreInputModifiers.Control | LibreInputModifiers.Shift);

        translated[1].Kind.Should().Be(LibreInputEventKind.TextInput);
        translated[1].Text.Should().Be("Żółć!");

        translated[2].Kind.Should().Be(LibreInputEventKind.PointerDown);
        translated[2].Button.Should().Be(LibrePointerButton.Secondary);
        translated[2].Modifiers.Should().Be(LibreInputModifiers.Alt);
        translated[2].Position.Should().Be(new LibrePoint(100, 50)); // scaled by 2x DevicePixels

        translated[3].Kind.Should().Be(LibreInputEventKind.PointerWheel);
        translated[3].Delta.Should().Be(new LibrePoint(60, -120));
        translated[3].Modifiers.Should().Be(LibreInputModifiers.Control);

        translated[4].Kind.Should().Be(LibreInputEventKind.TextInput);
        translated[4].Text.Should().Be("日本語");

        translated[5].Kind.Should().Be(LibreInputEventKind.FocusGained);
    }

    [Fact]
    public void Dispatcher_DispatchEventRingDeliversUserEvent()
    {
        using FerroDispatcher dispatcher = new();
        List<(ulong Tag, ulong Payload)> received = [];
        dispatcher.UserEventReceived += (tag, payload) => received.Add((tag, payload));

        FerroHostEventRecord userEvent = new()
        {
            Kind = FerroHostEventKind.UserEvent,
            U64_0 = 0xCAFE_BABEu,
            U64_1 = 0x1234_5678_9ABC_DEF0UL,
        };

        byte[] ring = BuildEventRing(userEvent);
        int dispatched = dispatcher.DispatchEventRing(ring);

        dispatched.Should().Be(1);
        received.Should().ContainSingle().Which.Should().Be((0xCAFE_BABEu, 0x1234_5678_9ABC_DEF0UL));
    }

    [Fact]
    public void TranslateCursorAndWindowState_RoundTripsAllStandardValues()
    {
        FerroInputTranslator.TranslateCursor(LibreCursorShape.Arrow).Should().Be(FerroHostStandardCursor.Arrow);
        FerroInputTranslator.TranslateCursor(LibreCursorShape.IBeam).Should().Be(FerroHostStandardCursor.IBeam);
        FerroInputTranslator.TranslateCursor(LibreCursorShape.Hand).Should().Be(FerroHostStandardCursor.Hand);
        FerroInputTranslator.TranslateCursor(LibreCursorShape.Wait).Should().Be(FerroHostStandardCursor.Wait);
        FerroInputTranslator.TranslateCursor(LibreCursorShape.SizeWE).Should().Be(FerroHostStandardCursor.SizeWestEast);
        FerroInputTranslator.TranslateCursor(LibreCursorShape.SizeNS).Should().Be(FerroHostStandardCursor.SizeNorthSouth);

        foreach (LibreWindowState state in Enum.GetValues<LibreWindowState>())
        {
            FerroHostWindowState ferro = FerroInputTranslator.ToFerroWindowState(state);
            FerroInputTranslator.TranslateWindowState(ferro).Should().Be(state);
        }
    }

    [Fact]
    public void Fhe1EventRing_TranslatesTouchPinchGestureAndPointerCancelEvents()
    {
        FerroHostEventRecord touchDown = new()
        {
            Kind = FerroHostEventKind.Touch,
            Flags = 0u, // phase 0 = began
            Window = 200UL,
            TimestampMs = 2000UL,
            F32_0 = 40f,
            F32_1 = 80f,
            F32_2 = 0.75f,
            I32_0 = 1,
        };

        FerroHostEventRecord touchMove = new()
        {
            Kind = FerroHostEventKind.Touch,
            Flags = 1u, // phase 1 = moved
            Window = 200UL,
            TimestampMs = 2001UL,
            F32_0 = 45f,
            F32_1 = 82f,
            I32_0 = 1,
        };

        FerroHostEventRecord touchUp = new()
        {
            Kind = FerroHostEventKind.Touch,
            Flags = 2u, // phase 2 = ended
            Window = 200UL,
            TimestampMs = 2002UL,
            F32_0 = 45f,
            F32_1 = 82f,
            I32_0 = 1,
        };

        FerroHostEventRecord pointerCancel = new()
        {
            Kind = FerroHostEventKind.PointerCancel,
            Flags = 0u,
            Window = 200UL,
            TimestampMs = 2003UL,
            F32_0 = 45f,
            F32_1 = 82f,
        };

        FerroHostEventRecord pinch = new()
        {
            Kind = FerroHostEventKind.PinchGesture,
            Flags = 0u,
            Window = 200UL,
            TimestampMs = 2004UL,
            F32_0 = 100f,
            F32_1 = 100f,
            F32_2 = 1.25f, // +25% zoom
        };

        byte[] ring = BuildEventRing(touchDown, touchMove, touchUp, pointerCancel, pinch);
        FerroEventReader reader = new(ring);
        reader.IsValid.Should().BeTrue();
        reader.EventCount.Should().Be(5);

        List<LibreInputEvent> translated = [];
        foreach (FerroHostEventRecord rec in reader.AsSpan())
        {
            if (FerroInputTranslator.TryTranslateInputEvent(
                in rec,
                LibreWindowCoordinateMode.DevicePixels,
                dpiScale: 1.0,
                framebufferScale: 1.0,
                out LibreInputEvent ev))
            {
                translated.Add(ev);
            }
        }

        translated.Should().HaveCount(5);
        translated[0].Kind.Should().Be(LibreInputEventKind.PointerDown);
        translated[0].Button.Should().Be(LibrePointerButton.Primary);
        translated[1].Kind.Should().Be(LibreInputEventKind.PointerMove);
        translated[2].Kind.Should().Be(LibreInputEventKind.PointerUp);
        translated[3].Kind.Should().Be(LibreInputEventKind.PointerLeave);
        translated[4].Kind.Should().Be(LibreInputEventKind.PointerWheel);
        translated[4].Modifiers.Should().Be(LibreInputModifiers.Control);
    }

    private static FerroHostEventRecord CreateInlineTextRecord(
        FerroHostEventKind kind,
        uint flags,
        ulong window,
        ulong timestampMs,
        string text)
    {
        FerroHostEventRecord rec = new()
        {
            Kind = kind,
            Flags = flags,
            Window = window,
            TimestampMs = timestampMs,
        };
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        rec.TextLen = (uint)bytes.Length;
        Span<byte> dst = rec.TextUtf8;
        bytes.AsSpan().CopyTo(dst);
        return rec;
    }

    private static byte[] BuildEventRing(params FerroHostEventRecord[] records)
    {
        const int HeaderSize = 16;
        const int RecordSize = 96;
        int total = HeaderSize + (records.Length * RecordSize);
        byte[] buffer = new byte[total];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(0, 4), FerroHostConstants.EventRingMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4, 4), FerroHostConstants.EventRingVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(8, 4), (uint)records.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(12, 4), (uint)total);
        for (int i = 0; i < records.Length; i++)
        {
            FerroHostEventRecord rec = records[i];
            MemoryMarshal.Write(buffer.AsSpan(HeaderSize + (i * RecordSize), RecordSize), in rec);
        }

        return buffer;
    }
}
