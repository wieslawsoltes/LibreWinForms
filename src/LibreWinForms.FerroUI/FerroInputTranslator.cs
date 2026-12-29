// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using FerroUI.Host.Interop;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

/// <summary>
/// Zero-allocation translators between FerroUI Host C ABI <c>'FHE1'</c> event records, cursors,
/// window states, and canonical <see cref="LibreWinForms.Platform"/> types.
/// </summary>
public static class FerroInputTranslator
{
    /// <summary>WinForms canonical wheel delta per mouse wheel detent (WHEEL_DELTA = 120).</summary>
    public const int WheelDeltaPerDetent = 120;

    /// <summary>
    /// Maps FerroUI <c>KeyModifiers</c> bitflags (<c>Alt=1, Control=2, Shift=4, Meta=8</c>)
    /// into <see cref="LibreInputModifiers"/> (<c>Shift=1, Control=2, Alt=4, Meta=8</c>).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static LibreInputModifiers TranslateModifiers(uint ferroModifiers)
    {
        LibreInputModifiers result = LibreInputModifiers.None;
        if ((ferroModifiers & 1u) != 0)
        {
            result |= LibreInputModifiers.Alt;
        }

        if ((ferroModifiers & 2u) != 0)
        {
            result |= LibreInputModifiers.Control;
        }

        if ((ferroModifiers & 4u) != 0)
        {
            result |= LibreInputModifiers.Shift;
        }

        if ((ferroModifiers & 8u) != 0)
        {
            result |= LibreInputModifiers.Meta;
        }

        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static LibreNativePointerModifiers TranslateNativePointerModifiers(uint ferroModifiers)
    {
        LibreNativePointerModifiers result = LibreNativePointerModifiers.None;
        if ((ferroModifiers & 1u) != 0)
        {
            result |= LibreNativePointerModifiers.Alt;
        }

        if ((ferroModifiers & 2u) != 0)
        {
            result |= LibreNativePointerModifiers.Control;
        }

        if ((ferroModifiers & 4u) != 0)
        {
            result |= LibreNativePointerModifiers.Shift;
        }

        if ((ferroModifiers & 8u) != 0)
        {
            result |= LibreNativePointerModifiers.Meta;
        }

        return result;
    }

    /// <summary>Maps FerroUI <c>MouseButton</c> wire code (<c>0=Left, 1=Right, 2=Middle, 3=Back, 4=Forward</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static LibrePointerButton TranslatePointerButton(int buttonCode) => buttonCode switch
    {
        0 => LibrePointerButton.Primary,
        1 => LibrePointerButton.Secondary,
        2 => LibrePointerButton.Middle,
        3 => LibrePointerButton.XButton1,
        4 => LibrePointerButton.XButton2,
        _ => LibrePointerButton.None,
    };

    /// <summary>
    /// Maps FerroUI <c>Key</c> discriminants (from <c>FerroUI.Windowing.Contracts/input/key.rs</c>)
    /// into backend-neutral <see cref="LibreKey"/> values.
    /// </summary>
    public static LibreKey TranslateKey(int ferroKey) => ferroKey switch
    {
        2 => LibreKey.Backspace,
        3 => LibreKey.Tab,
        6 => LibreKey.Enter,
        7 => LibreKey.Pause,
        8 => LibreKey.CapsLock,
        13 => LibreKey.Escape,
        18 => LibreKey.Space,
        19 => LibreKey.PageUp,
        20 => LibreKey.PageDown,
        21 => LibreKey.End,
        22 => LibreKey.Home,
        23 => LibreKey.Left,
        24 => LibreKey.Up,
        25 => LibreKey.Right,
        26 => LibreKey.Down,
        30 => LibreKey.PrintScreen,
        31 => LibreKey.Insert,
        32 => LibreKey.Delete,
        >= 34 and <= 43 => (LibreKey)((int)LibreKey.D0 + (ferroKey - 34)),
        >= 44 and <= 69 => (LibreKey)((int)LibreKey.A + (ferroKey - 44)),
        70 => LibreKey.LeftMeta,
        71 => LibreKey.RightMeta,
        72 => LibreKey.Menu,
        >= 74 and <= 83 => (LibreKey)((int)LibreKey.NumPad0 + (ferroKey - 74)),
        84 => LibreKey.NumPadMultiply,
        85 => LibreKey.NumPadAdd,
        87 => LibreKey.NumPadSubtract,
        88 => LibreKey.NumPadDecimal,
        89 => LibreKey.NumPadDivide,
        >= 90 and <= 113 => (LibreKey)((int)LibreKey.F1 + (ferroKey - 90)),
        114 => LibreKey.NumLock,
        115 => LibreKey.ScrollLock,
        116 => LibreKey.LeftShift,
        117 => LibreKey.RightShift,
        118 => LibreKey.LeftControl,
        119 => LibreKey.RightControl,
        120 => LibreKey.LeftAlt,
        121 => LibreKey.RightAlt,
        140 => LibreKey.Semicolon,
        141 => LibreKey.Equal,
        142 => LibreKey.Comma,
        143 => LibreKey.Minus,
        144 => LibreKey.Period,
        145 => LibreKey.Slash,
        146 => LibreKey.GraveAccent,
        149 => LibreKey.LeftBracket,
        150 => LibreKey.Backslash,
        151 => LibreKey.RightBracket,
        152 => LibreKey.Apostrophe,
        154 => LibreKey.Backslash,
        _ => LibreKey.Unknown,
    };

    public static FerroHostStandardCursor TranslateCursor(LibreCursorShape shape) => shape switch
    {
        LibreCursorShape.Arrow => FerroHostStandardCursor.Arrow,
        LibreCursorShape.AppStarting => FerroHostStandardCursor.AppStarting,
        LibreCursorShape.Cross => FerroHostStandardCursor.Cross,
        LibreCursorShape.IBeam => FerroHostStandardCursor.IBeam,
        LibreCursorShape.Wait => FerroHostStandardCursor.Wait,
        LibreCursorShape.No => FerroHostStandardCursor.No,
        LibreCursorShape.SizeAll => FerroHostStandardCursor.SizeAll,
        LibreCursorShape.SizeNESW => FerroHostStandardCursor.TopRightCorner,
        LibreCursorShape.SizeNS => FerroHostStandardCursor.SizeNorthSouth,
        LibreCursorShape.SizeNWSE => FerroHostStandardCursor.TopLeftCorner,
        LibreCursorShape.SizeWE => FerroHostStandardCursor.SizeWestEast,
        LibreCursorShape.UpArrow => FerroHostStandardCursor.UpArrow,
        LibreCursorShape.Help => FerroHostStandardCursor.Help,
        LibreCursorShape.Hand => FerroHostStandardCursor.Hand,
        LibreCursorShape.HSplit => FerroHostStandardCursor.SizeNorthSouth,
        LibreCursorShape.VSplit => FerroHostStandardCursor.SizeWestEast,
        LibreCursorShape.NoMove2D => FerroHostStandardCursor.SizeAll,
        LibreCursorShape.NoMoveHoriz => FerroHostStandardCursor.SizeWestEast,
        LibreCursorShape.NoMoveVert => FerroHostStandardCursor.SizeNorthSouth,
        LibreCursorShape.PanEast => FerroHostStandardCursor.RightSide,
        LibreCursorShape.PanNE => FerroHostStandardCursor.TopRightCorner,
        LibreCursorShape.PanNorth => FerroHostStandardCursor.TopSide,
        LibreCursorShape.PanNW => FerroHostStandardCursor.TopLeftCorner,
        LibreCursorShape.PanSE => FerroHostStandardCursor.BottomRightCorner,
        LibreCursorShape.PanSouth => FerroHostStandardCursor.BottomSide,
        LibreCursorShape.PanSW => FerroHostStandardCursor.BottomLeftCorner,
        LibreCursorShape.PanWest => FerroHostStandardCursor.LeftSide,
        _ => FerroHostStandardCursor.Arrow,
    };

    public static LibreWindowState TranslateWindowState(FerroHostWindowState state) => state switch
    {
        FerroHostWindowState.Minimized => LibreWindowState.Minimized,
        FerroHostWindowState.Maximized => LibreWindowState.Maximized,
        FerroHostWindowState.FullScreen => LibreWindowState.FullScreen,
        _ => LibreWindowState.Normal,
    };

    public static FerroHostWindowState ToFerroWindowState(LibreWindowState state) => state switch
    {
        LibreWindowState.Minimized => FerroHostWindowState.Minimized,
        LibreWindowState.Maximized => FerroHostWindowState.Maximized,
        LibreWindowState.FullScreen => FerroHostWindowState.FullScreen,
        _ => FerroHostWindowState.Normal,
    };

    /// <summary>
    /// Attempts to translate an <c>'FHE1'</c> event record into a canonical <see cref="LibreInputEvent"/>.
    /// Returns <see langword="false"/> for window-lifecycle events (resize, move, close, redraw, etc.)
    /// that are dispatched via dedicated <see cref="ILibreWindowEvents"/> callbacks.
    /// </summary>
    public static bool TryTranslateInputEvent(
        in FerroHostEventRecord record,
        LibreWindowCoordinateMode coordinateMode,
        double dpiScale,
        double framebufferScale,
        out LibreInputEvent inputEvent)
    {
        long timestamp = unchecked((long)record.TimestampMs);
        double timestampSeconds = record.TimestampMs * 0.001d;

        switch (record.Kind)
        {
            case FerroHostEventKind.Focused:
            {
                bool focused = FerroEventReader.UnpackFocused(in record);
                inputEvent = new LibreInputEvent(
                    focused ? LibreInputEventKind.FocusGained : LibreInputEventKind.FocusLost,
                    timestamp,
                    LibreInputModifiers.None,
                    LibreKey.Unknown,
                    Text: null,
                    Position: default,
                    Delta: default,
                    Button: LibrePointerButton.None);
                return true;
            }

            case FerroHostEventKind.Key:
            {
                FerroEventReader.UnpackKey(in record, out bool isPressed, out uint rawMods, out int keyCode, out _, out _);
                inputEvent = new LibreInputEvent(
                    isPressed ? LibreInputEventKind.KeyDown : LibreInputEventKind.KeyUp,
                    timestamp,
                    TranslateModifiers(rawMods),
                    TranslateKey(keyCode),
                    Text: null,
                    Position: default,
                    Delta: default,
                    Button: LibrePointerButton.None);
                return true;
            }

            case FerroHostEventKind.TextInput:
            {
                string text = FerroEventReader.DecodeInlineString(in record);
                if (string.IsNullOrEmpty(text))
                {
                    inputEvent = default;
                    return false;
                }

                inputEvent = new LibreInputEvent(
                    LibreInputEventKind.TextInput,
                    timestamp,
                    LibreInputModifiers.None,
                    LibreKey.Unknown,
                    text,
                    Position: default,
                    Delta: default,
                    Button: LibrePointerButton.None);
                return true;
            }

            case FerroHostEventKind.Ime:
            {
                FerroEventReader.UnpackIme(in record, out FerroHostImeKind imeKind, out _, out _);
                if (imeKind == FerroHostImeKind.Commit)
                {
                    string committed = FerroEventReader.DecodeInlineString(in record);
                    if (!string.IsNullOrEmpty(committed))
                    {
                        inputEvent = new LibreInputEvent(
                            LibreInputEventKind.TextInput,
                            timestamp,
                            LibreInputModifiers.None,
                            LibreKey.Unknown,
                            committed,
                            Position: default,
                            Delta: default,
                            Button: LibrePointerButton.None);
                        return true;
                    }
                }

                inputEvent = default;
                return false;
            }

            case FerroHostEventKind.PointerMoved:
            {
                FerroEventReader.UnpackPointerMoved(in record, out float x, out float y, out uint rawMods, out _, out _);
                LibrePoint managedPos = LibreWindowCoordinates.ToManagedPoint(x, y, coordinateMode, dpiScale, framebufferScale);
                inputEvent = new LibreInputEvent(
                    LibreInputEventKind.PointerMove,
                    timestamp,
                    TranslateModifiers(rawMods),
                    LibreKey.Unknown,
                    Text: null,
                    managedPos,
                    Delta: default,
                    Button: LibrePointerButton.None)
                {
                    NativePointer = new LibreNativePointerMetadata(
                        LibreNativePointerKind.Move,
                        x,
                        y,
                        timestampSeconds,
                        Button: -1,
                        ClickCount: 0,
                        TranslateNativePointerModifiers(rawMods)),
                };
                return true;
            }

            case FerroHostEventKind.PointerButton:
            {
                FerroEventReader.UnpackPointerButton(
                    in record,
                    out float x,
                    out float y,
                    out bool isPressed,
                    out uint rawMods,
                    out int buttonCode,
                    out _);
                LibrePoint managedPos = LibreWindowCoordinates.ToManagedPoint(x, y, coordinateMode, dpiScale, framebufferScale);
                inputEvent = new LibreInputEvent(
                    isPressed ? LibreInputEventKind.PointerDown : LibreInputEventKind.PointerUp,
                    timestamp,
                    TranslateModifiers(rawMods),
                    LibreKey.Unknown,
                    Text: null,
                    managedPos,
                    Delta: default,
                    TranslatePointerButton(buttonCode))
                {
                    NativePointer = new LibreNativePointerMetadata(
                        isPressed ? LibreNativePointerKind.Down : LibreNativePointerKind.Up,
                        x,
                        y,
                        timestampSeconds,
                        buttonCode,
                        ClickCount: isPressed ? 1 : 0,
                        TranslateNativePointerModifiers(rawMods)),
                };
                return true;
            }

            case FerroHostEventKind.PointerWheel:
            {
                FerroEventReader.UnpackPointerWheel(
                    in record,
                    out float x,
                    out float y,
                    out float deltaX,
                    out float deltaY,
                    out uint rawMods,
                    out _);
                LibrePoint managedPos = LibreWindowCoordinates.ToManagedPoint(x, y, coordinateMode, dpiScale, framebufferScale);
                int wheelX = (int)Math.Round(deltaX * WheelDeltaPerDetent, MidpointRounding.AwayFromZero);
                int wheelY = (int)Math.Round(deltaY * WheelDeltaPerDetent, MidpointRounding.AwayFromZero);
                inputEvent = new LibreInputEvent(
                    LibreInputEventKind.PointerWheel,
                    timestamp,
                    TranslateModifiers(rawMods),
                    LibreKey.Unknown,
                    Text: null,
                    managedPos,
                    new LibrePoint(wheelX, wheelY),
                    Button: LibrePointerButton.None)
                {
                    NativePointer = new LibreNativePointerMetadata(
                        LibreNativePointerKind.Scroll,
                        x,
                        y,
                        timestampSeconds,
                        Button: -1,
                        ClickCount: 0,
                        TranslateNativePointerModifiers(rawMods)),
                };
                return true;
            }

            case FerroHostEventKind.PointerLeft:
            case FerroHostEventKind.PointerCancel:
            {
                LibrePoint managedPos = LibreWindowCoordinates.ToManagedPoint(
                    record.F32_0,
                    record.F32_1,
                    coordinateMode,
                    dpiScale,
                    framebufferScale);
                inputEvent = new LibreInputEvent(
                    LibreInputEventKind.PointerLeave,
                    timestamp,
                    TranslateModifiers(record.Flags),
                    LibreKey.Unknown,
                    Text: null,
                    managedPos,
                    Delta: default,
                    Button: LibrePointerButton.None)
                {
                    NativePointer = new LibreNativePointerMetadata(
                        LibreNativePointerKind.Leave,
                        record.F32_0,
                        record.F32_1,
                        timestampSeconds,
                        Button: -1,
                        ClickCount: 0,
                        TranslateNativePointerModifiers(record.Flags)),
                };
                return true;
            }

            case FerroHostEventKind.Touch:
            {
                FerroEventReader.UnpackTouch(
                    in record,
                    out float tx,
                    out float ty,
                    out _,
                    out uint phase,
                    out uint rawMods,
                    out _);
                LibrePoint managedPos = LibreWindowCoordinates.ToManagedPoint(tx, ty, coordinateMode, dpiScale, framebufferScale);
                (LibreInputEventKind evtKind, LibreNativePointerKind nativeKind, LibrePointerButton btn, int btnCode, int clicks) = phase switch
                {
                    0u => (LibreInputEventKind.PointerDown, LibreNativePointerKind.Down, LibrePointerButton.Primary, 0, 1),
                    1u => (LibreInputEventKind.PointerMove, LibreNativePointerKind.Move, LibrePointerButton.None, -1, 0),
                    2u => (LibreInputEventKind.PointerUp, LibreNativePointerKind.Up, LibrePointerButton.Primary, 0, 0),
                    _ => (LibreInputEventKind.PointerLeave, LibreNativePointerKind.Leave, LibrePointerButton.None, -1, 0),
                };
                inputEvent = new LibreInputEvent(
                    evtKind,
                    timestamp,
                    TranslateModifiers(rawMods),
                    LibreKey.Unknown,
                    Text: null,
                    managedPos,
                    Delta: default,
                    Button: btn)
                {
                    NativePointer = new LibreNativePointerMetadata(
                        nativeKind,
                        tx,
                        ty,
                        timestampSeconds,
                        Button: btnCode,
                        ClickCount: clicks,
                        TranslateNativePointerModifiers(rawMods)),
                };
                return true;
            }

            case FerroHostEventKind.PinchGesture:
            {
                FerroEventReader.UnpackPinchGesture(
                    in record,
                    out float gx,
                    out float gy,
                    out float dx,
                    out float dy,
                    out _,
                    out uint rawMods);
                LibrePoint managedPos = LibreWindowCoordinates.ToManagedPoint(gx, gy, coordinateMode, dpiScale, framebufferScale);
                int wheelX = (int)Math.Round(dx * WheelDeltaPerDetent, MidpointRounding.AwayFromZero);
                int wheelY = (int)Math.Round(dy * WheelDeltaPerDetent, MidpointRounding.AwayFromZero);
                inputEvent = new LibreInputEvent(
                    LibreInputEventKind.PointerWheel,
                    timestamp,
                    TranslateModifiers(rawMods) | LibreInputModifiers.Control,
                    LibreKey.Unknown,
                    Text: null,
                    managedPos,
                    new LibrePoint(wheelX, wheelY),
                    Button: LibrePointerButton.None)
                {
                    NativePointer = new LibreNativePointerMetadata(
                        LibreNativePointerKind.Scroll,
                        gx,
                        gy,
                        timestampSeconds,
                        Button: -1,
                        ClickCount: 0,
                        TranslateNativePointerModifiers(rawMods) | LibreNativePointerModifiers.Control),
                };
                return true;
            }

            default:
                inputEvent = default;
                return false;
        }
    }
}
