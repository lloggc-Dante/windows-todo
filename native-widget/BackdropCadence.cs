using System;
using System.Diagnostics;

namespace LightTodo.Widget
{
    internal static class BackdropCadence
    {
        internal const int TargetFramesPerSecond = 30;
        internal static readonly long FrameIntervalTicks = Stopwatch.Frequency / TargetFramesPerSecond;

        internal static int WaitMilliseconds(long now, long deadline)
        {
            if (deadline <= now) return 0;
            var milliseconds = (deadline - now) * 1000.0 / Stopwatch.Frequency;
            if (milliseconds >= int.MaxValue) return int.MaxValue;
            return Math.Max(1, (int)Math.Ceiling(milliseconds));
        }

        internal static long NextDeadline(long deadline, long now)
        {
            var next = deadline + FrameIntervalTicks;
            return next > now ? next : now + FrameIntervalTicks;
        }
    }
}
