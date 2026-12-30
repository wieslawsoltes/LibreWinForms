using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using FerroUI.Host.Interop;
using LibreWinForms.FerroUI;

namespace PerfWinForms;

[SupportedOSPlatform("browser")]
public static partial class BrowserEntry
{
    private static FerroExternalHostSession? s_host;
    private static PerfForm? s_form;

    public static void Main()
    {
        Launch.InitFromEnvironment();
        s_host = FerroExternalHostSession.AttachOrCreate(
            FerroHostWindowBackend.Headless,
            FerroHostRenderBackend.VelloCpu);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        DeviceFonts.EnsureLoaded();
        s_form = Application.Start(() => new PerfForm());
    }

    [JSExport]
    public static void Resize(int width, int height, double dpr)
        => s_host?.Resize((uint)Math.Max(1, width), (uint)Math.Max(1, height), (float)dpr);

    [JSExport]
    public static byte[] StepAndReadFrame(double timestampMs)
    {
        if (s_host is null) return [];
        s_host.StepFrame(timestampMs);
        return s_host.ReadFrameRgba(out _, out _, out _);
    }

    [JSExport]
    public static void OnPointerMove(double x, double y, int mods)
        => s_host?.InjectPointerMove((float)x, (float)y, (uint)mods);

    [JSExport]
    public static void OnPointerButton(double x, double y, int button, bool pressed, int mods)
        => s_host?.InjectPointerButton((float)x, (float)y, button, pressed, (uint)mods);

    [JSExport]
    public static void OnWheel(double x, double y, double dx, double dy, int mods)
        => s_host?.InjectPointerWheel((float)x, (float)y, (float)dx, (float)dy, (uint)mods);

    [JSExport]
    public static void OnKey(int keyCode, bool pressed, int mods)
        => s_host?.InjectKey(keyCode, pressed, (uint)mods);

    [JSExport]
    public static void OnText(string text)
        => s_host?.InjectText(text);
}
