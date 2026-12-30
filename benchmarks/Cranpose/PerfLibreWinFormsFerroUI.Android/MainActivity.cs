using System.Runtime.InteropServices;
using Android.App;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Views;
using FerroUI.Host.Interop;
using LibreWinForms.FerroUI;

namespace PerfWinForms;

[Activity(
    Label = "Cranpose LibreWinForms (FerroUI)",
    MainLauncher = true,
    Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.KeyboardHidden | ConfigChanges.UiMode)]
public sealed class MainActivity : Activity, ISurfaceHolderCallback, Choreographer.IFrameCallback
{
    private SurfaceView? _surfaceView;
    private FerroExternalHostSession? _host;
    private PerfForm? _form;
    private Android.Graphics.Bitmap? _blitBitmap;
    private bool _running;

    [DllImport("android")]
    private static extern IntPtr ANativeWindow_fromSurface(IntPtr jniEnv, IntPtr surface);

    [DllImport("android")]
    private static extern void ANativeWindow_release(IntPtr window);

    private IntPtr _nativeWindow;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        RequestWindowFeature(WindowFeatures.NoTitle);

        Launch.InitFromEnvironment();
        Launch.Scenario = Intent?.GetStringExtra("scenario") ?? Launch.Scenario;
        int intentTier = Intent?.GetIntExtra("tier", Launch.Tier) ?? Launch.Tier;
        Launch.Tier = intentTier;

        _host = FerroExternalHostSession.AttachOrCreate(
            FerroHostWindowBackend.Headless,
            FerroHostRenderBackend.VelloCpu);

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        DeviceFonts.EnsureLoaded();

        _form = Application.Start(() => new PerfForm());

        _surfaceView = new SurfaceView(this);
        _surfaceView.Holder?.AddCallback(this);
        SetContentView(_surfaceView);
    }

    public void SurfaceCreated(ISurfaceHolder holder)
    {
        if (holder.Surface is null || _host is null) return;
        float density = Resources?.DisplayMetrics?.Density ?? 1f;
        int w = Math.Max(1, _surfaceView?.Width ?? 1080);
        int h = Math.Max(1, _surfaceView?.Height ?? 1920);
        _nativeWindow = ANativeWindow_fromSurface(JNIEnv.Handle, holder.Surface.Handle);
        _host.AttachSurface(
            FerroHostRawWindowKind.AndroidNdk,
            FerroHostRawDisplayKind.Android,
            (ulong)_nativeWindow,
            0UL,
            (uint)w,
            (uint)h,
            density);
        _running = true;
        Choreographer.Instance?.PostFrameCallback(this);
    }

    public void SurfaceChanged(ISurfaceHolder holder, Format format, int width, int height)
    {
        float density = Resources?.DisplayMetrics?.Density ?? 1f;
        _host?.Resize((uint)Math.Max(1, width), (uint)Math.Max(1, height), density);
    }

    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        _running = false;
        _host?.DetachSurface();
        if (_nativeWindow != IntPtr.Zero)
        {
            ANativeWindow_release(_nativeWindow);
            _nativeWindow = IntPtr.Zero;
        }
    }

    public void DoFrame(long frameTimeNanos)
    {
        if (!_running || _host is null) return;
        _host.StepFrame(frameTimeNanos / 1_000_000.0);

        // Blit offscreen compositor pixels onto Android SurfaceView when running VelloCpu fallback
        if (_surfaceView?.Holder is { Surface.IsValid: true } holder)
        {
            byte[] rgba = _host.ReadFrameRgba(out uint rw, out uint rh, out _);
            if (rgba.Length >= (int)(rw * rh * 4) && rw > 0 && rh > 0)
            {
                if (_blitBitmap is null || _blitBitmap.Width != (int)rw || _blitBitmap.Height != (int)rh)
                {
                    _blitBitmap?.Recycle();
                    _blitBitmap?.Dispose();
                    _blitBitmap = Android.Graphics.Bitmap.CreateBitmap((int)rw, (int)rh, Android.Graphics.Bitmap.Config.Argb8888!);
                }

                using var buf = Java.Nio.ByteBuffer.Wrap(rgba);
                _blitBitmap.CopyPixelsFromBuffer(buf);

                Canvas? canvas = null;
                try
                {
                    canvas = holder.LockCanvas();
                    if (canvas is not null)
                    {
                        canvas.DrawBitmap(_blitBitmap, null, new Rect(0, 0, canvas.Width, canvas.Height), null);
                    }
                }
                catch (Java.Lang.IllegalArgumentException)
                {
                    // Native GPU swapchain owns ANativeWindow directly; skip CPU blit.
                }
                finally
                {
                    if (canvas is not null)
                    {
                        holder.UnlockCanvasAndPost(canvas);
                    }
                }
            }
        }

        Choreographer.Instance?.PostFrameCallback(this);
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is not null && _host is not null)
        {
            float density = Resources?.DisplayMetrics?.Density ?? 1f;
            float x = e.GetX() / density;
            float y = e.GetY() / density;
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    _host.InjectPointerButton(x, y, 0, true);
                    break;
                case MotionEventActions.Move:
                    _host.InjectPointerMove(x, y);
                    break;
                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    _host.InjectPointerButton(x, y, 0, false);
                    break;
            }
        }
        return base.OnTouchEvent(e);
    }

    protected override void OnDestroy()
    {
        _running = false;
        _form?.Dispose();
        _host?.Dispose();
        base.OnDestroy();
    }
}
