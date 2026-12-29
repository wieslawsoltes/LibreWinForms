// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FerroUI.Host.Interop;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

/// <summary>
/// Clipboard service bridging rich in-process <see cref="ILibreDataTransfer"/> objects and
/// native OS UTF-8 text via <c>ferro_host_clipboard_{get,set}_text_utf8</c>.
/// </summary>
public sealed class FerroClipboardService : ILibreClipboardService
{
    private static readonly string[] s_textFormats = ["UnicodeText", "System.String", "Text"];

    private readonly ILibreDispatcher _dispatcher;
    private readonly Func<string?> _readSystemText;
    private readonly Action<string> _writeSystemText;
    private ILibreDataTransfer? _managedData;
    private string? _publishedText;

    public FerroClipboardService(ILibreDispatcher dispatcher, FerroHostRuntime runtime)
        : this(
            dispatcher,
            () => runtime.TryGetEventLoop()?.GetClipboardText(),
            text => runtime.TryGetEventLoop()?.SetClipboardText(text))
    {
        ArgumentNullException.ThrowIfNull(runtime);
    }

    public FerroClipboardService(
        ILibreDispatcher dispatcher,
        Func<string?> readSystemText,
        Action<string> writeSystemText)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _readSystemText = readSystemText ?? throw new ArgumentNullException(nameof(readSystemText));
        _writeSystemText = writeSystemText ?? throw new ArgumentNullException(nameof(writeSystemText));
    }

    public bool IsSupported => true;

    public void Clear()
        => Send(() =>
        {
            _managedData = null;
            _publishedText = null;
            TryWriteSystemText(string.Empty);
        });

    public ILibreDataTransfer? GetData()
    {
        ILibreDataTransfer? result = null;
        Send(() =>
        {
            string? systemText = TryReadSystemText();
            if (!string.IsNullOrEmpty(systemText))
            {
                result = string.Equals(systemText, _publishedText, StringComparison.Ordinal)
                    ? _managedData
                    : new TextDataTransfer(systemText);
                return;
            }

            result = _publishedText is null ? _managedData : null;
        });

        return result;
    }

    public void SetData(ILibreDataTransfer data, bool persist, int retryTimes, int retryDelay)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentOutOfRangeException.ThrowIfNegative(retryTimes);
        ArgumentOutOfRangeException.ThrowIfNegative(retryDelay);

        Send(() =>
        {
            _managedData = data;
            _publishedText = ExtractText(data);
            if (_publishedText is not null)
            {
                TryWriteSystemText(_publishedText);
            }
        });
    }

    private void Send(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            _dispatcher.Send(action);
        }
    }

    private string? TryReadSystemText()
    {
        try
        {
            return _readSystemText();
        }
        catch (Exception ex) when (IsClipboardUnavailable(ex))
        {
            return _publishedText;
        }
    }

    private void TryWriteSystemText(string text)
    {
        try
        {
            _writeSystemText(text);
        }
        catch (Exception ex) when (IsClipboardUnavailable(ex))
        {
            // Headless or offline sessions retain the in-process data transfer object.
        }
    }

    private static string? ExtractText(ILibreDataTransfer data)
    {
        foreach (string format in s_textFormats)
        {
            if (data.Contains(format, autoConvert: true)
                && data.GetData(format, autoConvert: true) is string text)
            {
                return text;
            }
        }

        return null;
    }

    private static bool IsClipboardUnavailable(Exception ex)
        => ex is DllNotFoundException
            or EntryPointNotFoundException
            or FerroHostException
            or InvalidOperationException
            or ObjectDisposedException;

    private sealed class TextDataTransfer(string text) : ILibreDataTransfer
    {
        public IReadOnlyList<string> Formats => s_textFormats;

        public bool Contains(string format, bool autoConvert)
            => s_textFormats.Contains(format, StringComparer.Ordinal);

        public object? GetData(string format, bool autoConvert)
            => Contains(format, autoConvert) ? text : null;
    }
}
