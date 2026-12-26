using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace LightTodo.Widget
{
    public static class BackdropTests
    {
        private const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        public static void Run()
        {
            TestCadence();
            var bytes = new byte[256];
            var ptr = System.Runtime.InteropServices.Marshal.AllocHGlobal(bytes.Length);
            try
            {
                System.Runtime.InteropServices.Marshal.Copy(bytes, 0, ptr, bytes.Length);
                Require(RoundedBackdrop.CaptureChanged(ptr, bytes.Length), "first capture");
                Require(!RoundedBackdrop.CaptureChanged(ptr, bytes.Length), "static content");
                System.Runtime.InteropServices.Marshal.WriteByte(ptr, 255, 1);
                Require(RoundedBackdrop.CaptureChanged(ptr, bytes.Length), "last pixel changed");
            }
            finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(ptr); }
            TestLifecycle();
        }

        private static void TestCadence()
        {
            var cadence = typeof(RoundedBackdrop).Assembly.GetType("LightTodo.Widget.BackdropCadence");
            Require(cadence != null, "缺少 backdrop 30fps 帧调度器");
            Require((int)cadence.GetField("TargetFramesPerSecond", StaticMembers).GetValue(null) == 30,
                "backdrop 必须明确限制为 30fps");
            var interval = (long)cadence.GetField("FrameIntervalTicks", StaticMembers).GetValue(null);
            Require(Math.Abs(interval - Stopwatch.Frequency / 30.0) <= 1,
                "帧间隔必须为 1/30 秒");
            var wait = cadence.GetMethod("WaitMilliseconds", StaticMembers);
            var next = cadence.GetMethod("NextDeadline", StaticMembers);
            Require(wait != null && next != null, "帧调度器必须提供等待与下一帧截止时间计算");
            var expectedWait = (int)Math.Ceiling(interval * 1000.0 / Stopwatch.Frequency);
            Require((int)wait.Invoke(null, new object[] { 0L, interval }) == expectedWait,
                "下一帧之前必须等待，不能忙等");
            Require((int)wait.Invoke(null, new object[] { interval, interval }) == 0,
                "已到截止时间时必须立即采集");
            Require((long)next.Invoke(null, new object[] { 0L, interval / 2 }) == interval,
                "帧截止时间必须保持固定节奏");
            var late = interval * 8;
            Require((long)next.Invoke(null, new object[] { 0L, late }) == late + interval,
                "落后时必须跳过失帧，不能补发造成突发");
        }

        private static void TestLifecycle()
        {
            var window = new Window
            {
                Width = 64,
                Height = 64,
                Left = 0,
                Top = 0,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                ShowInTaskbar = false,
                ShowActivated = false,
            };
            var target = new Image();
            window.Content = target;
            new WindowInteropHelper(window).EnsureHandle();
            RoundedBackdrop.Start(window, target);
            try
            {
                Thread.Sleep(80);
                Require(ReadInt("publishedFrames") == 0, "隐藏窗口必须暂停屏幕采集");

                var watch = Stopwatch.StartNew();
                var cpuBefore = Process.GetCurrentProcess().TotalProcessorTime;
                window.Show();
                Thread.Sleep(350);
                watch.Stop();
                var cpuUsed = Process.GetCurrentProcess().TotalProcessorTime - cpuBefore;
                var visibleFrames = ReadInt("publishedFrames");
                Require(visibleFrames > 0, "窗口恢复可见后必须恢复屏幕采集");
                var maximumFrames = (int)Math.Ceiling(watch.Elapsed.TotalSeconds * 30) + 2;
                Require(visibleFrames <= maximumFrames,
                    "可见期间采集不能超过 30fps：" + visibleFrames + " 帧 / " + watch.ElapsedMilliseconds + "ms");
                Require(ReadInt("posted") == 1, "UI 繁忙时必须合并待呈现帧");
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
                Require(target.Source != null, "可见窗口必须呈现最新玻璃帧");
                var presentedSource = target.Source;
                // Force a new frame even when the captured desktop is completely still.
                window.Width = 72;
                SpinWait.SpinUntil(() => ReadInt("posted") == 1, 1000);
                Require(ReadInt("posted") == 1 && ReadBool("frameReady"), "关闭测试前必须保留一帧待处理回调");

                window.Hide();
                Thread.Sleep(50);
                var hiddenFrames = ReadInt("publishedFrames");
                Thread.Sleep(100);
                Require(ReadInt("publishedFrames") == hiddenFrames, "隐藏后不得继续采集");

                var worker = typeof(RoundedBackdrop).GetField("worker", StaticMembers).GetValue(null) as Thread;
                RoundedBackdrop.Stop();
                Require(worker == null || !worker.IsAlive, "Stop 必须等待后台线程终止");
                Require(ReadInt("timerBeginCalls") == 1 && ReadInt("timerEndCalls") == 1,
                    "timeBeginPeriod/timeEndPeriod 必须按成功调用配对");
                window.Close();
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
                Require(ReferenceEquals(target.Source, presentedSource) && ReadBool("frameReady"),
                    "关闭后不得执行已排队的 backdrop UI 回调");
                Console.WriteLine("backdrop: " + visibleFrames + " frames / " + watch.ElapsedMilliseconds
                    + " ms; cpu=" + cpuUsed.TotalMilliseconds.ToString("F1") + " ms; hidden=" + hiddenFrames
                    + "; stopped=" + (worker == null || !worker.IsAlive));
            }
            finally
            {
                RoundedBackdrop.Stop();
                if (window.IsLoaded) window.Close();
            }
        }

        private static int ReadInt(string name)
        {
            var field = typeof(RoundedBackdrop).GetField(name, StaticMembers);
            Require(field != null, "缺少 backdrop 生命周期诊断字段 " + name);
            return (int)field.GetValue(null);
        }

        private static bool ReadBool(string name)
        {
            var field = typeof(RoundedBackdrop).GetField(name, StaticMembers);
            Require(field != null, "缺少 backdrop 帧状态字段 " + name);
            return (bool)field.GetValue(null);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
