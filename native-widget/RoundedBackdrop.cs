using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LightTodo.Widget
{
    public static class RoundedBackdrop
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        private static readonly object Gate = new object();
        private static readonly object LifecycleGate = new object();
        private static Thread worker;
        private static AutoResetEvent wakeSignal;
        private static Window owner;
        private static int running;
        private static int visible;
        private static int generation;
        private static int posted;
        private static int publishedFrames;
        private static int timerBeginCalls;
        private static int timerEndCalls;
        private static byte[] pixels;
        private static byte[] scratch;
        private static byte[] previousCapture;

        private static int pixelWidth;
        private static int pixelHeight;
        private static int pixelStride;
        private static bool frameReady;
        private static WriteableBitmap bitmap;
        private static Bitmap shot;
        private const int BlurRadius = 8;
        private static int cachedWidth;
        private static int cachedHeight;

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

        [DllImport("winmm.dll")]
        private static extern uint timeBeginPeriod(uint period);

        [DllImport("winmm.dll")]
        private static extern uint timeEndPeriod(uint period);

        [DllImport("msvcrt.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int memcmp(IntPtr a, byte[] b, UIntPtr count);

        internal static bool CaptureChanged(IntPtr source, int length)
        {
            if (previousCapture == null || previousCapture.Length != length)
                previousCapture = new byte[length];
            else if (memcmp(source, previousCapture, (UIntPtr)(uint)length) == 0)
                return false;
            Marshal.Copy(source, previousCapture, 0, length);
            return true;
        }

        public static void Start(Window window, System.Windows.Controls.Image target)
        {
            lock (LifecycleGate)
            {
                if (Thread.VolatileRead(ref running) == 1) return;
                generation++;
                Interlocked.Exchange(ref posted, 0);
                Interlocked.Exchange(ref publishedFrames, 0);
                Interlocked.Exchange(ref timerBeginCalls, 0);
                Interlocked.Exchange(ref timerEndCalls, 0);
                lock (Gate) frameReady = false;
                bitmap = null;
                owner = window;
                Interlocked.Exchange(ref visible, window.IsVisible ? 1 : 0);
                wakeSignal = new AutoResetEvent(false);
                var hwnd = new WindowInteropHelper(window).Handle;
                var dispatcher = window.Dispatcher;
                var session = generation;
                worker = new Thread(delegate () { Loop(hwnd, target, dispatcher, session); });
                worker.IsBackground = true;
                worker.Priority = ThreadPriority.Normal;
                window.IsVisibleChanged += OnWindowVisibilityChanged;
                Interlocked.Exchange(ref running, 1);
                try
                {
                    worker.Start();
                }
                catch
                {
                    Interlocked.Exchange(ref running, 0);
                    window.IsVisibleChanged -= OnWindowVisibilityChanged;
                    owner = null;
                    wakeSignal.Dispose();
                    wakeSignal = null;
                    worker = null;
                    throw;
                }
            }
        }

        public static void Stop()
        {
            lock (LifecycleGate)
            {
                Interlocked.Exchange(ref running, 0);
                Interlocked.Exchange(ref visible, 0);
                generation++;
                Interlocked.Exchange(ref posted, 0);
                if (owner != null) owner.IsVisibleChanged -= OnWindowVisibilityChanged;
                owner = null;
                if (wakeSignal != null) wakeSignal.Set();
                if (worker != null && worker != Thread.CurrentThread) worker.Join();
                worker = null;
                if (wakeSignal != null) wakeSignal.Dispose();
                wakeSignal = null;
                if (shot != null) shot.Dispose();
                shot = null;
                previousCapture = null;
                cachedWidth = 0;
                cachedHeight = 0;
            }
        }

        private static void OnWindowVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
        {
            Interlocked.Exchange(ref visible, (bool)args.NewValue && Thread.VolatileRead(ref running) == 1 ? 1 : 0);
            if (wakeSignal != null) wakeSignal.Set();
        }

        private static void Loop(IntPtr hwnd, System.Windows.Controls.Image target, Dispatcher dispatcher, int session)
        {
            var timerStarted = timeBeginPeriod(1) == 0;
            if (timerStarted) Interlocked.Increment(ref timerBeginCalls);
            try
            {
                var deadline = Stopwatch.GetTimestamp();
                while (Thread.VolatileRead(ref running) == 1 && Thread.VolatileRead(ref generation) == session)
                {
                    if (Thread.VolatileRead(ref visible) == 0)
                    {
                        wakeSignal.WaitOne();
                        deadline = Stopwatch.GetTimestamp();
                        continue;
                    }
                    var now = Stopwatch.GetTimestamp();
                    var wait = BackdropCadence.WaitMilliseconds(now, deadline);
                    if (wait > 0)
                    {
                        wakeSignal.WaitOne(wait);
                        continue;
                    }
                    if (Publish(hwnd) && Thread.VolatileRead(ref running) == 1
                        && Thread.VolatileRead(ref generation) == session && Thread.VolatileRead(ref visible) == 1)
                    {
                        QueuePresent(target, dispatcher, session);
                    }
                    deadline = BackdropCadence.NextDeadline(deadline, Stopwatch.GetTimestamp());
                }
            }
            finally
            {
                if (timerStarted)
                {
                    timeEndPeriod(1);
                    Interlocked.Increment(ref timerEndCalls);
                }
            }
        }

        private static void QueuePresent(System.Windows.Controls.Image target, Dispatcher dispatcher, int session)
        {
            if (Interlocked.CompareExchange(ref posted, 1, 0) != 0) return;
            if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            {
                Interlocked.Exchange(ref posted, 0);
                return;
            }
            try
            {
                dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    try
                    {
                        if (Thread.VolatileRead(ref running) == 1 && Thread.VolatileRead(ref generation) == session
                            && Thread.VolatileRead(ref visible) == 1) Present(target);
                    }
                    finally
                    {
                        if (Thread.VolatileRead(ref generation) == session) Interlocked.Exchange(ref posted, 0);
                    }
                }));
            }
            catch (InvalidOperationException)
            {
                if (Thread.VolatileRead(ref generation) == session) Interlocked.Exchange(ref posted, 0);
            }
        }

        private static bool Publish(IntPtr hwnd)
        {
            NativeRect rect;
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out rect)) return false;
            var width = rect.Right - rect.Left;
            var height = rect.Bottom - rect.Top;
            if (width < 2 || height < 2) return false;
            EnsureBitmaps(width, height);
            using (var graphics = Graphics.FromImage(shot))
                graphics.CopyFromScreen(rect.Left, rect.Top, 0, 0, new System.Drawing.Size(width, height));
            if (!Blur(shot))
            {
                // Retry a pending frame if WPF was busy or the window was hidden.
                lock (Gate) return frameReady;
            }
            // Format32bppArgb uses four bytes per pixel, with no row padding.
            lock (Gate)
            {
                var swap = pixels;
                pixels = scratch;
                scratch = swap;
                pixelWidth = width;
                pixelHeight = height;
                pixelStride = width * 4;
                frameReady = true;
            }
            Interlocked.Increment(ref publishedFrames);
            return true;
        }

        private static void Present(System.Windows.Controls.Image target)
        {
            byte[] buffer;
            int width;
            int height;
            int stride;
            lock (Gate)
            {
                if (!frameReady || pixels == null) return;
                width = pixelWidth;
                height = pixelHeight;
                stride = pixelStride;
                buffer = pixels;
            }
            if (bitmap == null || bitmap.PixelWidth != width || bitmap.PixelHeight != height)
            {
                bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
                target.Source = bitmap;
            }
            if (!bitmap.TryLock(new Duration(TimeSpan.Zero))) return;
            try
            {
                lock (Gate)
                {
                    if (buffer != pixels || width != pixelWidth || height != pixelHeight) return;
                    if (bitmap.BackBufferStride == stride)
                        Marshal.Copy(buffer, 0, bitmap.BackBuffer, stride * height);
                    else
                        for (int row = 0; row < height; row++)
                            Marshal.Copy(buffer, row * stride, IntPtr.Add(bitmap.BackBuffer, row * bitmap.BackBufferStride), stride);
                    frameReady = false;
                }
                bitmap.AddDirtyRect(new Int32Rect(0, 0, width, height));
            }
            finally { bitmap.Unlock(); }
        }

        private static unsafe bool Blur(Bitmap bitmap)
        {
            var width = bitmap.Width;
            var height = bitmap.Height;
            var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var stride = data.Stride;
                if (stride != width * 4) throw new InvalidOperationException("Unexpected BGRA stride");
                var length = stride * height;
                if (!CaptureChanged(data.Scan0, length)) return false;
                if (scratch == null || scratch.Length != length) scratch = new byte[length];
                var source = (byte*)data.Scan0;
                fixed (byte* temp = scratch)
                {
                    Box(source, temp, width, height, stride, true);
                    Box(temp, source, width, height, stride, false);
                    Box(source, temp, width, height, stride, true);
                    // The last pass writes directly into the next presentation buffer.
                    return true;
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }

        private static unsafe void Box(byte* source, byte* dest, int width, int height, int stride, bool horizontal)
        {
            const int radius = BlurRadius;
            const int window = radius * 2 + 1;
            if (horizontal)
            {
                for (var y = 0; y < height; y++)
                {
                    var row = source + y * stride;
                    var outRow = dest + y * stride;
                    var blue = 0;
                    var green = 0;
                    var red = 0;
                    var alpha = 0;
                    for (var i = -radius; i <= radius; i++)
                    {
                        var x = i < 0 ? 0 : (i >= width ? width - 1 : i);
                        var pixel = row + x * 4;
                        blue += pixel[0];
                        green += pixel[1];
                        red += pixel[2];
                        alpha += pixel[3];
                    }
                    for (var x = 0; x < width; x++)
                    {
                        var pixel = outRow + x * 4;
                        pixel[0] = (byte)(blue / window);
                        pixel[1] = (byte)(green / window);
                        pixel[2] = (byte)(red / window);
                        pixel[3] = (byte)(alpha / window);
                        var remove = x - radius;
                        if (remove < 0) remove = 0;
                        var add = x + radius + 1;
                        if (add >= width) add = width - 1;
                        var removePixel = row + remove * 4;
                        var addPixel = row + add * 4;
                        blue += addPixel[0] - removePixel[0];
                        green += addPixel[1] - removePixel[1];
                        red += addPixel[2] - removePixel[2];
                        alpha += addPixel[3] - removePixel[3];
                    }
                }
                return;
            }
            for (var x = 0; x < width; x++)
            {
                var blue = 0;
                var green = 0;
                var red = 0;
                var alpha = 0;
                for (var i = -radius; i <= radius; i++)
                {
                    var y = i < 0 ? 0 : (i >= height ? height - 1 : i);
                    var pixel = source + y * stride + x * 4;
                    blue += pixel[0];
                    green += pixel[1];
                    red += pixel[2];
                    alpha += pixel[3];
                }
                for (var y = 0; y < height; y++)
                {
                    var pixel = dest + y * stride + x * 4;
                    pixel[0] = (byte)(blue / window);
                    pixel[1] = (byte)(green / window);
                    pixel[2] = (byte)(red / window);
                    pixel[3] = (byte)(alpha / window);
                    var remove = y - radius;
                    if (remove < 0) remove = 0;
                    var add = y + radius + 1;
                    if (add >= height) add = height - 1;
                    var removePixel = source + remove * stride + x * 4;
                    var addPixel = source + add * stride + x * 4;
                    blue += addPixel[0] - removePixel[0];
                    green += addPixel[1] - removePixel[1];
                    red += addPixel[2] - removePixel[2];
                    alpha += addPixel[3] - removePixel[3];
                }
            }
        }

        private static void EnsureBitmaps(int width, int height)
        {
            if (shot != null && cachedWidth == width && cachedHeight == height) return;
            if (shot != null) shot.Dispose();
            previousCapture = null;
            shot = new Bitmap(width, height);
            cachedWidth = width;
            cachedHeight = height;
        }
    }
}
