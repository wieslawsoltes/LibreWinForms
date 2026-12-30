using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Windows.Forms;
using FerroUI.Host.Interop;
using LibreWinForms.FerroUI;

namespace PerfWinForms;

[SupportedOSPlatform("browser")]
public static partial class BrowserEntry
{
    private static FerroExternalHostSession? s_host;
    private static PerfForm? s_form;
    private static uint s_lastW;
    private static uint s_lastH;

    public static void Main()
    {
        // Stage embedded TrueType fonts and chat assets into Browser MEMFS.
        string fontDir = System.IO.Path.Combine(AppContext.BaseDirectory, "fonts");
        string chatDir = System.IO.Path.Combine(AppContext.BaseDirectory, "chat-assets");
        System.IO.Directory.CreateDirectory(fontDir);
        System.IO.Directory.CreateDirectory(chatDir);
        foreach (string res in typeof(BrowserEntry).Assembly.GetManifestResourceNames())
        {
            string? target = res.StartsWith("fonts.", StringComparison.Ordinal)
                ? System.IO.Path.Combine(fontDir, res["fonts.".Length..])
                : res.StartsWith("chat-assets.", StringComparison.Ordinal)
                    ? System.IO.Path.Combine(chatDir, res["chat-assets.".Length..])
                    : null;
            if (target is not null && !System.IO.File.Exists(target))
            {
                using var stream = typeof(BrowserEntry).Assembly.GetManifestResourceStream(res);
                if (stream is not null)
                {
                    using var fs = System.IO.File.Create(target);
                    stream.CopyTo(fs);
                }
            }
        }
        Environment.SetEnvironmentVariable("PERF_FONTS", fontDir);
        Environment.SetEnvironmentVariable("PERF_CHAT", chatDir);
    }

    [JSExport]
    public static void Start(string scenario, int tier)
    {
        if (!string.IsNullOrWhiteSpace(scenario))
            Environment.SetEnvironmentVariable("PERF_SCENARIO", scenario);
        Environment.SetEnvironmentVariable("PERF_TIER", tier.ToString());

        Launch.InitFromEnvironment();
        s_host = FerroExternalHostSession.AttachOrCreate(
            FerroHostWindowBackend.Headless,
            FerroHostRenderBackend.VelloCpu);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        DeviceFonts.EnsureLoaded();
        s_form = (PerfForm)Application.Start(() => new PerfForm());
        s_host.Resize(1280u, 820u, 1.0f);
    }

    [JSExport]
    public static void Resize(int width, int height, double dpr)
        => s_host?.Resize((uint)Math.Max(1, width), (uint)Math.Max(1, height), (float)dpr);

    [JSExport]
    public static byte[] StepAndReadFrame(double timestampMs)
    {
        if (s_host is null) return [];
        s_host.StepFrame(timestampMs);
        return s_host.ReadFrameRgba(out s_lastW, out s_lastH, out _);
    }

    [JSExport]
    public static int GetFrameWidth() => (int)s_lastW;

    [JSExport]
    public static int GetFrameHeight() => (int)s_lastH;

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
