using System.Drawing;
using System.Runtime.CompilerServices;
using ProGPU.Backend;
using Xunit;

namespace ProGPU.SystemDrawing.Tests;

public sealed class BitmapLifetimeQualityTests
{
    [Fact]
    public void DisposeToleratesAnObjectWhoseConstructorDidNotInitializeDerivedFields()
    {
        var bitmap = (Bitmap)RuntimeHelpers.GetUninitializedObject(typeof(Bitmap));

        bitmap.Dispose();
    }

    // WgpuContext.Dispose holds the device's lock while it asks every bitmap on that device to keep its pixels. An
    // operation that waits for the device while it holds the bitmap's own lock never lets that disposal finish.
    [Theory]
    [InlineData("GetPixel")]
    [InlineData("SetPixel")]
    [InlineData("Clone")]
    [InlineData("Flush")]
    [InlineData("Lease")]
    [InlineData("LeaseRelease")]
    [InlineData("Dispose")]
    public void DeviceDisposalDoesNotDeadlockWithAnOperationOnAnotherThread(string operation)
    {
        using var other = new WgpuContext();
        other.Initialize(null);
        var context = new WgpuContext();
        context.Initialize(null);
        var bitmap = new Bitmap(4, 4);
        bitmap.SetPixel(1, 2, Color.Red);
        Assert.True(bitmap.TryAcquireGpuTextureLease(context, out var lease));
        if (operation != "LeaseRelease")
        {
            lease.Dispose();
        }

        if (operation is "Flush" or "Dispose")
        {
            using Graphics graphics = Graphics.FromImage(bitmap);
            graphics.FillRectangle(Brushes.Red, 1, 2, 1, 1);
        }

        Color read = Color.Red;
        Exception? failure = null;
        using var deviceLocked = new ManualResetEventSlim();
        using var workerBlocked = new ManualResetEventSlim();
        Thread worker = Start(() =>
        {
            using var current = WgpuContext.PushCurrent(other);
            deviceLocked.Wait();
            switch (operation)
            {
                case "GetPixel": read = bitmap.GetPixel(1, 2); break;
                case "SetPixel": bitmap.SetPixel(0, 0, Color.Blue); break;
                case "Clone": bitmap.Clone(new Rectangle(0, 0, 4, 4), bitmap.PixelFormat).Dispose(); break;
                case "Flush": bitmap.Flush(); break;
                case "Lease":
                    Assert.True(bitmap.TryAcquireGpuTextureLease(other, out var migrated));
                    migrated.Dispose();
                    break;
                case "LeaseRelease": lease.Dispose(); break;
                case "Dispose": bitmap.Dispose(); break;
            }
        });
        Thread disposer = Start(() =>
        {
            lock (context.RenderLock)
            {
                deviceLocked.Set();
                // Long enough for the worker to reach the device's lock; an operation that needs none just finishes.
                SpinWait.SpinUntil(() => workerBlocked.IsSet || !worker.IsAlive, TimeSpan.FromSeconds(10));
                context.Dispose();
            }
        });
        SpinWait.SpinUntil(() => deviceLocked.IsSet &&
            (!worker.IsAlive || (worker.ThreadState & ThreadState.WaitSleepJoin) != 0), TimeSpan.FromSeconds(10));
        Thread.Sleep(50);
        workerBlocked.Set();

        bool finished = disposer.Join(TimeSpan.FromSeconds(10)) & worker.Join(TimeSpan.FromSeconds(10));
        if (!finished)
        {
            // Release the process-wide lock, or every later test hangs too.
            disposer.Interrupt();
            worker.Interrupt();
            disposer.Join(TimeSpan.FromSeconds(5));
            worker.Join(TimeSpan.FromSeconds(5));
        }

        Assert.True(finished, "The device's disposal and the bitmap wait for each other.");
        Assert.Null(failure);
        Assert.True(context.IsDisposed);
        if (operation != "Dispose")
        {
            using var current = WgpuContext.PushCurrent(other);
            Assert.Equal(Color.Red.ToArgb(), read.ToArgb());
            Assert.Equal(Color.Red.ToArgb(), bitmap.GetPixel(1, 2).ToArgb());
            bitmap.Dispose();
        }

        Thread Start(Action action)
        {
            var thread = new Thread(() =>
            {
                try { action(); }
                catch (Exception exception) { Interlocked.CompareExchange(ref failure, exception, null); }
            }) { IsBackground = true };
            thread.Start();
            return thread;
        }
    }
}
