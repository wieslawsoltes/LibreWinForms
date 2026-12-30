using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;
using PerfCompare;

namespace PerfWinForms;

public static class Launch
{
    public static string Scenario { get; set; } = "gauntlet";
    public static int Tier { get; set; } = 5;
    public static int Freeze { get; set; }
    public static double RunSeconds { get; set; }
    public static string FontsFolder { get; set; } = "";
    public static string ChatFolder { get; set; } = "";
    public static BenchMetrics Metrics { get; private set; } = null!;

    public static void InitFromEnvironment()
    {
        // Allow optional positional "scenario:tier" argument in addition to PERF_SCENARIO/PERF_TIER env vars.
        string[] cmdArgs = Environment.GetCommandLineArgs();
        if (cmdArgs.Length > 1 && cmdArgs[1].Contains(':') &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PERF_SCENARIO")))
        {
            string[] parts = cmdArgs[1].Split(':', 2);
            Environment.SetEnvironmentVariable("PERF_SCENARIO", parts[0]);
            if (int.TryParse(parts[1], out _))
                Environment.SetEnvironmentVariable("PERF_TIER", parts[1]);
        }

        Scenario = (Environment.GetEnvironmentVariable("PERF_SCENARIO") ?? "gauntlet").Trim().ToLowerInvariant();
        if (Scenario is not ("gauntlet" or "wall" or "patchwork"))
            Scenario = "gauntlet";
        Tier = BenchMetrics.ReadIntEnv("PERF_TIER", 5);
        Freeze = BenchMetrics.ReadIntEnv("PERF_FREEZE", 0);
        RunSeconds = BenchMetrics.ReadDoubleEnv("PERF_RUN_SECONDS", 0);
        FontsFolder = BenchMetrics.ResolveAssetFolder("PERF_FONTS", "fonts");
        ChatFolder = BenchMetrics.ResolveAssetFolder("PERF_CHAT", "chat-assets");

        string framework =
#if LIBREWINFORMS_FERROUI
            "librewinforms-ferroui";
#elif LIBREWINFORMS
            "librewinforms";
#else
            "dotnet-winforms";
#endif
        Metrics = new BenchMetrics(framework, Scenario, Tier, Freeze, RunSeconds);
    }

    public static void Log(string line)
    {
        Console.WriteLine(line);
        Console.Out.Flush();
    }
}

public static class DeviceFonts
{
    private static PrivateFontCollection? _collection;
    private static FontFamily? _roboto;
    private static FontFamily? _mono;

    public static void EnsureLoaded()
    {
        if (_collection is not null) return;
        _collection = new PrivateFontCollection();
        TryAdd("Roboto-Regular.ttf");
        TryAdd("Roboto-Bold.ttf");
        TryAdd("DejaVuSansMono.ttf");
        foreach (var fam in _collection.Families)
        {
            if (fam.Name.Contains("Roboto", StringComparison.OrdinalIgnoreCase))
                _roboto ??= fam;
            else if (fam.Name.Contains("DejaVu", StringComparison.OrdinalIgnoreCase))
                _mono ??= fam;
        }
        _roboto ??= FontFamily.GenericSansSerif;
        _mono ??= FontFamily.GenericMonospace;
    }

    private static void TryAdd(string fileName)
    {
        string path = Path.Combine(Launch.FontsFolder, fileName);
        if (File.Exists(path))
        {
            try { _collection!.AddFontFile(path); return; }
            catch { /* Fallback to embedded resource or generic family */ }
        }

        try
        {
            var asm = typeof(DeviceFonts).Assembly;
            string? resName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(fileName, StringComparison.OrdinalIgnoreCase));
            if (resName is not null)
            {
                using Stream? stream = asm.GetManifestResourceStream(resName);
                if (stream is not null)
                {
                    byte[] bytes = new byte[stream.Length];
                    stream.ReadExactly(bytes);
                    IntPtr ptr = System.Runtime.InteropServices.Marshal.AllocCoTaskMem(bytes.Length);
                    try
                    {
                        System.Runtime.InteropServices.Marshal.Copy(bytes, 0, ptr, bytes.Length);
                        _collection!.AddMemoryFont(ptr, bytes.Length);
                    }
                    finally
                    {
                        System.Runtime.InteropServices.Marshal.FreeCoTaskMem(ptr);
                    }
                }
            }
        }
        catch { /* Fallback to generic family if font load unavailable */ }
    }

    public static FontFamily Roboto
    {
        get { EnsureLoaded(); return _roboto!; }
    }

    public static FontFamily Mono
    {
        get { EnsureLoaded(); return _mono!; }
    }
}

public static class Clock
{
    public static int Frame { get; private set; }
    public static int Advance() => ++Frame;
}

public interface IPerfWinFormsScreen
{
    void OnAnimationFrame(int frame);
}

public sealed class PerfForm : Form
{
    private readonly Control _view;
    private readonly IPerfWinFormsScreen _screen;
    private readonly System.Windows.Forms.Timer _watchdog;
    private bool _running;
    private bool _framePending;
    private bool _closed;
    private bool _screenshotCaptured;
    private readonly string? _screenshotPath = Environment.GetEnvironmentVariable("PERF_SCREENSHOT_PATH");

    public PerfForm()
    {
        Text = Launch.Scenario switch
        {
            "patchwork" => "Patchwork",
            "wall" => "Still wall",
            _ => "Gauntlet",
        };
        ClientSize = new Size((int)WallData.DesktopWidth, (int)WallData.DesktopHeight);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;

        Control view = Launch.Scenario switch
        {
            "wall" => new WallControl(Launch.Tier),
            "patchwork" => new PatchworkControl(Launch.Tier),
            _ => new GauntletControl(Launch.Tier),
        };
        view.Dock = DockStyle.Fill;
        _view = view;
        _screen = (IPerfWinFormsScreen)view;
        Controls.Add(view);

        // Drive continuous frames cleanly via a 1ms Timer + Application.Idle pump so
        // every frame paints and presents through the real WinForms message/paint loop.
        _watchdog = new System.Windows.Forms.Timer { Interval = 1 };
        _watchdog.Tick += (_, _) => StepFrame();

        Shown += (_, _) =>
        {
            _running = true;
            Application.Idle += OnApplicationIdle;
            _watchdog.Start();
            StepFrame();
        };

        FormClosed += (_, _) =>
        {
            _closed = true;
            _running = false;
            _watchdog.Stop();
            _watchdog.Dispose();
            Application.Idle -= OnApplicationIdle;
        };
    }

    private void OnApplicationIdle(object? sender, EventArgs e)
    {
        if (_running && !_framePending && !_closed)
            StepFrame();
    }

    private void StepFrame()
    {
        if (!_running || _framePending || _closed || IsDisposed) return;
        _framePending = true;
        try
        {
            int frame = Clock.Advance();
            _screen.OnAnimationFrame(frame);
            // Force immediate synchronous paint & present on dirty child controls
            // as well as the form so Win32 GDI WinForms measures real paint cost.
            UpdateTree(_view);
            Update();

            if (!_screenshotCaptured && !string.IsNullOrWhiteSpace(_screenshotPath) && frame >= 10)
            {
                TrySaveScreenshot(_screenshotPath);
                _screenshotCaptured = true;
            }

            if (Launch.Metrics.OnFrame(frame, Launch.Log))
            {
                if (!_screenshotCaptured && !string.IsNullOrWhiteSpace(_screenshotPath))
                {
                    TrySaveScreenshot(_screenshotPath);
                    _screenshotCaptured = true;
                }

                _running = false;
                _watchdog.Stop();
                Close();
                return;
            }

            if (Launch.Freeze > 0 && frame >= Launch.Freeze)
            {
                _running = false;
                _watchdog.Stop();
            }
        }
        finally
        {
            _framePending = false;
        }
    }

    private static void UpdateTree(Control control)
    {
        control.Update();
        var children = control.Controls;
        for (int i = 0; i < children.Count; i++)
        {
            UpdateTree(children[i]);
        }
    }

    private void TrySaveScreenshot(string path)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

#if LIBREWINFORMS_FERROUI
            if (LibreWinForms.Platform.LibrePlatform.Current.Windows is LibreWinForms.FerroUI.FerroWindowService windowService
                && windowService.FirstOpenWindow is { } ferroWindow)
            {
                byte[] png = ferroWindow.EncodePng();
                if (png.Length > 0)
                {
                    File.WriteAllBytes(path, png);
                    Launch.Log($"PERF_SCREENSHOT {path} ({png.Length} bytes)");
                    return;
                }
            }
#endif
            using var bmp = new Bitmap(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height));
            DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            Launch.Log($"PERF_SCREENSHOT {path}");
        }
        catch (Exception ex)
        {
            Launch.Log($"PERF_SCREENSHOT_ERROR {ex.Message}");
        }
    }
}

#if !LIBREWINFORMS_ANDROID && !LIBREWINFORMS_BROWSER
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Launch.InitFromEnvironment();
        Application.EnableVisualStyles();
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.SetCompatibleTextRenderingDefault(false);
        DeviceFonts.EnsureLoaded();
        using var form = new PerfForm();
        Application.Run(form);
    }
}
#endif
