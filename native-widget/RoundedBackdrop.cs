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
        private static Thread worker;
        private static int running;
        private static int posted;
        private static byte[] pixels;
        private static byte[] scratch;
        private static byte[] blurTemp;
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

        public static void Start(Window window, System.Windows.Controls.Image target)
        {
            if (Interlocked.CompareExchange(ref running, 1, 0) != 0) return;
            timeBeginPeriod(1);
            var hwnd = new WindowInteropHelper(window).Handle;
            var dispatcher = window.Dispatcher;
            worker = new Thread(delegate () { Loop(hwnd, target, dispatcher); });
            worker.IsBackground = true;
            worker.Priority = ThreadPriority.AboveNormal;
            worker.Start();
        }

        public static void Stop()
        {
            Interlocked.Exchange(ref running, 0);
            timeEndPeriod(1);
        }

        private static void Loop(IntPtr hwnd, System.Windows.Controls.Image target, Dispatcher dispatcher)
        {
            while (Thread.VolatileRead(ref running) == 1)
            {
                if (!Publish(hwnd)) continue;
                if (Interlocked.CompareExchange(ref posted, 1, 0) != 0) continue;
                dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(delegate
                {
                    try { Present(target); }
                    finally { Interlocked.Exchange(ref posted, 0); }
                }));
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
            Blur(shot, BlurRadius);
            var data = shot.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var length = data.Stride * height;
                if (scratch == null || scratch.Length != length) scratch = new byte[length];
                Marshal.Copy(data.Scan0, scratch, 0, length);
                lock (Gate)
                {
                    var swap = pixels;
                    pixels = scratch;
                    scratch = swap;
                    pixelWidth = width;
                    pixelHeight = height;
                    pixelStride = data.Stride;
                    frameReady = true;
                }
            }
            finally
            {
                shot.UnlockBits(data);
            }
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
                frameReady = false;
                buffer = pixels;
                width = pixelWidth;
                height = pixelHeight;
                stride = pixelStride;
            }
            if (bitmap == null || bitmap.PixelWidth != width || bitmap.PixelHeight != height)
            {
                bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
                target.Source = bitmap;
            }
            bitmap.WritePixels(new Int32Rect(0, 0, width, height), buffer, stride, 0);
        }

        private static unsafe void Blur(Bitmap bitmap, int radius)
        {
            var width = bitmap.Width;
            var height = bitmap.Height;
            var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var stride = data.Stride;
                var length = stride * height;
                if (blurTemp == null || blurTemp.Length != length) blurTemp = new byte[length];
                var source = (byte*)data.Scan0;
                fixed (byte* temp = blurTemp)
                {
                    Box(source, temp, width, height, stride, radius, true);
                    Box(temp, source, width, height, stride, radius, false);
                    Box(source, temp, width, height, stride, radius, true);
                    Marshal.Copy(blurTemp, 0, (IntPtr)source, length);
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }

        private static unsafe void Box(byte* source, byte* dest, int width, int height, int stride, int radius, bool horizontal)
        {
            var window = radius * 2 + 1;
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
            shot = new Bitmap(width, height);
            cachedWidth = width;
            cachedHeight = height;
        }
    }
}
