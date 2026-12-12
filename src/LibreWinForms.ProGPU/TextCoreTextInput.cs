// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using LeXtudio.UI.Text.Core;
using LibreWinForms.Platform;
using Silk.NET.Windowing;

namespace LibreWinForms.ProGPU;

/// <summary>
/// The input method of the desktop (macOS text input, IBus on X11, text-input-v3 on Wayland) for one native window,
/// through TextCore. The window's <see cref="ILibreTextInputEvents"/> says where the caret is and shows what is being
/// composed; the final text arrives as ordinary text input.
/// </summary>
/// <remarks>
/// <para>
/// TextCore edits a document; here the document is only the text being composed, so it is empty between
/// compositions and the window's own text never has to be copied out. Caret positions are in GLFW window
/// coordinates, which are what every TextCore adapter takes: points on macOS, surface units on Wayland and pixels
/// on X11, so the scale passed to TextCore is 1.
/// </para>
/// </remarks>
internal sealed class TextCoreTextInput : IDisposable
{
    private readonly IWindow _window;
    private readonly ILibreTextInputEvents _events;
    private readonly Action<string> _commit;
    private readonly Func<double> _managedPerNative;
    private readonly bool _forwardsKeys;
    private CoreTextEditContext? _context;
    private Caret? _sent;
    private bool _attachFailed;

    // The composition, which is the whole of TextCore's document.
    private string _text = string.Empty;
    private int _caret;
    private bool _isComposing;
    // Where the caret was when the composition began: the input method puts its candidates there.
    private Caret? _compositionAnchor;

    private readonly record struct Caret(object Target, double X, double Y, double Width, double Height);

    private TextCoreTextInput(IWindow window, ILibreTextInputEvents events, Action<string> commit,
        Func<double> managedPerNative, bool forwardsKeys)
    {
        _window = window;
        _events = events;
        _commit = commit;
        _managedPerNative = managedPerNative;
        _forwardsKeys = forwardsKeys;
    }

    /// <summary>True on X11, where the window passes each key to the input method before it handles the key.</summary>
    internal bool ForwardsKeys => _forwardsKeys && _context is not null;

    /// <summary>The input method for a window, or null where TextCore has none for this desktop.</summary>
    /// <param name="managedPerNative">Managed units per native window unit (2 for device pixels on a Retina Mac).</param>
    internal static TextCoreTextInput? TryCreate(IWindow window, ILibreWindowEvents events, Action<string> commit,
        Func<double> managedPerNative)
    {
        if (events is not ILibreTextInputEvents textEvents)
            return null;
        bool x11 = OperatingSystem.IsLinux() && window.Native?.Wayland is null && window.Native?.X11 is not null;
        if (!OperatingSystem.IsMacOS() && !(OperatingSystem.IsLinux() && (window.Native?.Wayland is not null || x11)))
            return null;
        return new TextCoreTextInput(window, textEvents, commit, managedPerNative, x11);
    }

    /// <summary>
    /// On X11 GLFW passes keys to the input method over XIM, which shows no composition in the window and puts the
    /// candidates anywhere. Where TextCore can reach the input method over IBus instead (IBus itself, or Fcitx 5's
    /// IBus frontend), GLFW is told to open no XIM before it starts.
    /// </summary>
    internal static void PrepareX11BeforeGlfw()
    {
        string? display = Environment.GetEnvironmentVariable("DISPLAY");
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(display) || !HasIBusAddress(display))
            return;

        // GLFW reads the variable from the C environment, which Environment.SetEnvironmentVariable does not change.
        _ = setenv("XMODIFIERS", "@im=none", 1);
    }

    private static bool HasIBusAddress(string display)
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IBUS_ADDRESS")))
            return true;

        try
        {
            string? config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrEmpty(config))
                config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");

            string number = display[(display.IndexOf(':') + 1)..].Split('.')[0];
            string directory = Path.Combine(config, "ibus", "bus");
            return Directory.Exists(directory) && Directory.GetFiles(directory, $"*-unix-{number}").Length > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    [DllImport("libc", EntryPoint = "setenv")]
    private static extern int setenv(string name, string value, int overwrite);

    /// <summary>Connects to the input method now rather than when text first takes the keyboard focus.</summary>
    internal void Attach() => EnsureContext();

    /// <summary>Passes a key to the input method before the window handles it (X11 only).</summary>
    /// <returns>True when the input method took the key: the window must ignore it and the text it makes.</returns>
    internal bool ProcessKey(LibreKey key, bool shift, bool control)
    {
        if (!ForwardsKeys || _sent is null || GetVirtualKey(key) is not { } virtualKey)
            return false;
        return _context!.ProcessKeyEvent(virtualKey, shift, control);
    }

    /// <summary>Tells the input method what has the keyboard focus and where its caret is.</summary>
    internal void Update()
    {
        // A password is typed key by key, never composed; read-only or non-text controls take nothing.
        if (!_events.TryGetTextInput(out LibreTextInput input) || input.IsPassword)
        {
            if (_sent is not null)
            {
                _sent = null;
                EndComposition(commit: false);
                _context?.NotifyFocusLeave();
            }

            return;
        }

        double scale = _managedPerNative();
        if (!double.IsFinite(scale) || scale <= 0)
            scale = 1;
        var caret = new Caret(
            input.Target,
            Math.Floor(input.CaretX / scale),
            Math.Floor(input.CaretY / scale),
            Math.Max(1, Math.Ceiling(input.CaretWidth / scale)),
            Math.Max(1, Math.Ceiling(input.CaretHeight / scale)));
        if (_sent == caret || !EnsureContext())
            return;

        CoreTextEditContext context = _context!;
        bool newTarget = _sent is not { } sent || !ReferenceEquals(sent.Target, caret.Target);
        if (newTarget && _sent is not null)
        {
            EndComposition(commit: false);
            context.NotifyFocusLeave();
        }

        _sent = caret;
        if (newTarget)
        {
            // IBus forgets a caret it was told before the focus came.
            context.NotifySelectionChanged(new CoreTextRange { StartCaretPosition = 0, EndCaretPosition = 0 });
            context.NotifyFocusEnter();
        }

        NotifyCaret();
    }

    private Caret? Anchor => (_isComposing ? _compositionAnchor : null) ?? _sent;

    private void NotifyCaret()
    {
        if (Anchor is { } caret)
            _context?.NotifyCaretRectChanged(caret.X, caret.Y, caret.Width, caret.Height, 1);
    }

    private bool EnsureContext()
    {
        if (_context is not null)
            return true;
        if (_attachFailed)
            return false;

        var context = CoreTextServicesManager.GetForCurrentView().CreateEditContext();
        context.TextRequested += (_, e) => e.Request.Text = _text;
        context.SelectionRequested += (_, e) =>
        {
            e.Request.StartCaretPosition = _caret;
            e.Request.EndCaretPosition = _caret;
        };
        context.CompositionStarted += (_, _) =>
        {
            _isComposing = true;
            _compositionAnchor = _sent;
            NotifyCaret();
        };
        context.CompositionCompleted += (_, _) => EndComposition(commit: true);
        context.TextUpdating += (_, e) => OnTextUpdating(e);
        context.LayoutRequested += (_, e) => OnLayoutRequested(e);
        context.FocusRemoved += (_, _) => EndComposition(commit: false);

        Silk.NET.Core.Contexts.INativeWindow? native = _window.Native;
        bool attached = OperatingSystem.IsMacOS()
            ? native?.Cocoa is { } cocoa && cocoa != 0 && context.AttachToWindowHandle(cocoa)
            : native?.Wayland is { } wayland
                ? context.AttachToWaylandSurface(wayland.Display, wayland.Surface)
                : native?.X11 is { } x11 && context.AttachToWindowHandle((nint)x11.Window, x11.Display);
        if (!attached)
        {
            // Nothing to type into here (no input method, or none this desktop offers): keys go to the window as before.
            _attachFailed = true;
            context.Dispose();
            return false;
        }

        _context = context;
        return true;
    }

    private void OnTextUpdating(CoreTextTextUpdatingEventArgs e)
    {
        int start = Math.Clamp(e.Range.StartCaretPosition, 0, _text.Length);
        int end = Math.Clamp(e.Range.EndCaretPosition, start, _text.Length);
        _text = string.Concat(_text.AsSpan(0, start), e.NewText, _text.AsSpan(end));
        _caret = Math.Clamp(e.NewSelection.EndCaretPosition, 0, _text.Length);
        if (_isComposing)
        {
            _events.SetComposition(_text, _caret);
            return;
        }

        // Text without a composition, such as a key the input method lets through: it is final at once.
        string text = _text;
        ResetText();
        if (text.Length > 0)
            _commit(text);
    }

    // The bridge keeps only what is being composed. Once that is handed over, the input method must count from an
    // empty text again: an adapter left at the end of the old text would place the next composition past it.
    private void ResetText()
    {
        _text = string.Empty;
        _caret = 0;
        _context?.NotifySelectionChanged(new CoreTextRange { StartCaretPosition = 0, EndCaretPosition = 0 });
    }

    private void EndComposition(bool commit)
    {
        string text = _text;
        bool wasComposing = _isComposing;
        ResetText();
        _isComposing = false;
        _compositionAnchor = null;
        if (wasComposing)
        {
            // The final text replaces what was composed, so that goes first.
            _events.SetComposition(string.Empty, -1);
        }

        if (commit && text.Length > 0)
            _commit(text);
    }

    private void OnLayoutRequested(CoreTextLayoutRequestedEventArgs e)
    {
        // Screen coordinates of the caret where the composition began: the window knows no layout of the composed text.
        if (Anchor is not { } caret)
            return;

        var bounds = e.Request.LayoutBounds;
        var origin = _window.Position;
        bounds.TextBounds = new CoreTextRect
        {
            X = origin.X + caret.X, Y = origin.Y + caret.Y, Width = caret.Width, Height = caret.Height,
        };
    }

    /// <summary>The Windows virtual key of a key, which is what TextCore takes.</summary>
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
        _sent = null;
        _context?.Dispose();
        _context = null;
    }
}
