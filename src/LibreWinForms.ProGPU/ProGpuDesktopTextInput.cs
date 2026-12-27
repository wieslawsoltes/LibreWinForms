// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using LibreWinForms.Platform;
using ProGPU.Backend;
using Silk.NET.Windowing;

namespace LibreWinForms.ProGPU;

/// <summary>
/// Connects a Silk window to ProGPU's built-in desktop IME bridge (macOS NSTextInputClient, Windows IMM32,
/// Linux Wayland text-input-v3, Linux X11 IBus) without any external package dependencies.
/// The window's <see cref="ILibreTextInputEvents"/> supplies caret geometry and renders active preedit;
/// committed text arrives as ordinary text input.
/// </summary>
internal sealed class ProGpuDesktopTextInput : IDisposable
{
    private readonly IWindow _window;
    private readonly ILibreTextInputEvents _events;
    private readonly Action<string> _commit;
    private readonly Func<double> _managedPerNative;
    private INativeDesktopTextInputSession? _session;
    private SentCaret? _sent;
    private bool _sentPassword;
    private bool _attachFailed;
    private bool _disposed;

    private readonly record struct SentCaret(
        object Target,
        double X,
        double Y,
        double Width,
        double Height,
        bool IsPassword,
        bool IsMultiline);

    private ProGpuDesktopTextInput(
        IWindow window,
        ILibreTextInputEvents events,
        Action<string> commit,
        Func<double> managedPerNative)
    {
        _window = window;
        _events = events;
        _commit = commit;
        _managedPerNative = managedPerNative;
    }

    /// <summary>True on X11/IBus, where the window passes each key to the input method before handling it.</summary>
    internal bool ForwardsKeys => _session is { ForwardsKeys: true };

    /// <summary>Creates a desktop IME adapter for a window when its event receiver supports <see cref="ILibreTextInputEvents"/>.</summary>
    internal static ProGpuDesktopTextInput? TryCreate(
        IWindow window,
        ILibreWindowEvents events,
        Action<string> commit,
        Func<double> managedPerNative)
    {
        if (events is not ILibreTextInputEvents textEvents)
            return null;

        return new ProGpuDesktopTextInput(window, textEvents, commit, managedPerNative);
    }

    /// <summary>Configures Linux X11 before GLFW starts so GLFW's XIM bridge does not conflict with IBus.</summary>
    internal static void PrepareX11BeforeGlfw() => NativeDesktopTextInput.PrepareX11BeforeGlfw();

    /// <summary>Attaches to the platform desktop input method immediately (before surface mapping on Wayland).</summary>
    internal void Attach() => _ = EnsureSession();

    /// <summary>Passes a key to the input method before the window handles it (X11/IBus only).</summary>
    internal bool ProcessKey(LibreKey key, bool shift, bool control)
    {
        if (!ForwardsKeys || _sent is null || _sent.Value.IsPassword || GetVirtualKey(key) is not { } virtualKey)
            return false;

        return _session!.ProcessKeyEvent(virtualKey, shift, control);
    }

    /// <summary>Pumps pending IME events and synchronizes focus, password state, and caret geometry.</summary>
    internal void Update()
    {
        if (_disposed)
            return;

        _session?.Pump();

        // A password is typed key by key, never composed; read-only or non-text controls take nothing.
        if (!_events.TryGetTextInput(out LibreTextInput input) || input.IsPassword)
        {
            bool isPassword = input.Target is not null && input.IsPassword;
            if (isPassword)
            {
                if (_sent is not null || !_sentPassword)
                {
                    _sent = null;
                    _sentPassword = true;
                    _session?.UpdateState(new NativeTextInputState(0, 0, 1, 1, IsPassword: true));
                }
            }
            else if (_sent is not null || _sentPassword)
            {
                _sent = null;
                _sentPassword = false;
                _session?.NotifyFocusLeave();
            }

            return;
        }

        double scale = _managedPerNative();
        if (!double.IsFinite(scale) || scale <= 0)
            scale = 1;

        var caret = new SentCaret(
            input.Target,
            Math.Floor(input.CaretX / scale),
            Math.Floor(input.CaretY / scale),
            Math.Max(1, Math.Ceiling(input.CaretWidth / scale)),
            Math.Max(1, Math.Ceiling(input.CaretHeight / scale)),
            input.IsPassword,
            input.IsMultiline);

        if (_sent == caret || !EnsureSession())
            return;

        var nativeState = new NativeTextInputState(
            caret.X,
            caret.Y,
            caret.Width,
            caret.Height,
            caret.IsPassword,
            caret.IsMultiline);

        bool newTarget = _sent is not { } sent || !ReferenceEquals(sent.Target, caret.Target);
        if (newTarget && _sent is not null)
            _session!.NotifyFocusLeave();

        _sent = caret;
        _sentPassword = false;
        if (newTarget)
            _session!.NotifyFocusEnter(nativeState);
        else
            _session!.UpdateState(nativeState);
    }

    private bool EnsureSession()
    {
        if (_disposed)
            return false;
        if (_session is not null)
            return true;
        if (_attachFailed)
            return false;

        INativeDesktopTextInputSession? session = NativeDesktopTextInput.TryAttach(_window);
        if (session is null)
        {
            _attachFailed = true;
            return false;
        }

        session.CompositionChanged += OnCompositionChanged;
        session.TextCommitted += OnTextCommitted;
        _session = session;
        return true;
    }

    private void OnCompositionChanged(string text, int caret)
    {
        if (!_disposed)
            _events.SetComposition(text, caret);
    }

    private void OnTextCommitted(string text)
    {
        if (!_disposed && text.Length > 0)
            _commit(text);
    }

    /// <summary>Maps a <see cref="LibreKey"/> to its Windows virtual key code for X11/IBus forwarding.</summary>
    internal static int? GetVirtualKey(LibreKey key) => key switch
    {
        >= LibreKey.A and <= LibreKey.Z => 'A' + (key - LibreKey.A),
        >= LibreKey.D0 and <= LibreKey.D9 => '0' + (key - LibreKey.D0),
        LibreKey.Backspace => 0x08,
        LibreKey.Tab => 0x09,
        LibreKey.Enter or LibreKey.NumPadEnter => 0x0D,
        LibreKey.Escape => 0x1B,
        LibreKey.Space => 0x20,
        LibreKey.PageUp => 0x21,
        LibreKey.PageDown => 0x22,
        LibreKey.End => 0x23,
        LibreKey.Home => 0x24,
        LibreKey.Left => 0x25,
        LibreKey.Up => 0x26,
        LibreKey.Right => 0x27,
        LibreKey.Down => 0x28,
        LibreKey.Delete => 0x2E,
        LibreKey.Semicolon => 186,
        LibreKey.Equal => 187,
        LibreKey.Comma => 188,
        LibreKey.Minus => 189,
        LibreKey.Period => 190,
        LibreKey.Slash => 191,
        LibreKey.GraveAccent => 192,
        LibreKey.LeftBracket => 219,
        LibreKey.Backslash => 220,
        LibreKey.RightBracket => 221,
        LibreKey.Apostrophe => 222,
        _ => null,
    };

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _sent = null;
        _sentPassword = false;
        if (_session is not null)
        {
            _session.CompositionChanged -= OnCompositionChanged;
            _session.TextCommitted -= OnTextCommitted;
            _session.Dispose();
            _session = null;
        }
    }
}
