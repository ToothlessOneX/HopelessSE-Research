// Perf.cs - 0.42.0: what each system costs ON THE GAME THREAD, measured in the
// game and written to the log once a minute, so a slow frame can be traced to
// the system that took it instead of guessed at.
using System;
using System.Diagnostics;
using System.Text;

namespace HopelessVolumetrics.Plugin
{
    internal static class Perf
    {
        internal const int Weather = 0, Director = 1, Controls = 2, Wind = 3, Screen = 4, Count = 5;
        static readonly string[] Names = { "weather", "director", "controls", "wind postfix", "screen" };
        static readonly double[] s_sum = new double[Count];
        static readonly double[] s_max = new double[Count];
        static readonly long[] s_n = new long[Count];
        static readonly double[] s_frameMax = new double[1];
        static long s_frames;
        static double s_frameSumMs, s_worstFrameMs;
        static readonly Stopwatch s_clock = Stopwatch.StartNew();
        static double s_lastLog;

        internal static long Start() { return Stopwatch.GetTimestamp(); }

        internal static void Stop(int sys, long t0)
        {
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            s_sum[sys] += ms; s_n[sys]++;
            if (ms > s_max[sys]) s_max[sys] = ms;
        }

        /// <summary>Once per Update, with that Update's whole time.</summary>
        internal static void Frame(double ms)
        {
            s_frames++; s_frameSumMs += ms;
            if (ms > s_worstFrameMs) s_worstFrameMs = ms;
            double now = s_clock.Elapsed.TotalSeconds;
            if (now - s_lastLog < 60.0) return;
            s_lastLog = now;
            Log.Line(Line());
            Array.Clear(s_sum, 0, Count); Array.Clear(s_max, 0, Count); Array.Clear(s_n, 0, Count);
            s_frames = 0; s_frameSumMs = 0; s_worstFrameMs = 0;
        }

        internal static string Line()
        {
            var sb = new StringBuilder();
            sb.AppendFormat("perf (game thread, last minute): {0} updates, plugin mean {1:F3} ms, worst {2:F2} ms |",
                s_frames, s_frames > 0 ? s_frameSumMs / s_frames : 0.0, s_worstFrameMs);
            for (int i = 0; i < Count; i++)
                if (s_n[i] > 0)
                    sb.AppendFormat(" {0}: {1} calls, {2:F2} ms total, worst {3:F3} ms;",
                        Names[i], s_n[i], s_sum[i], s_max[i]);
            sb.AppendFormat(" | off the game thread: forecast build last {0:F0} ms, worst {1:F0} ms; snow step last {2:F0} ms, worst {3:F0} ms; {4}",
                HopelessVolumetrics.Plugin.Weather.LastForecastMs,
                HopelessVolumetrics.Plugin.Weather.MaxForecastMs,
                SnowStore.LastStepMs, SnowStore.MaxStepMs, SnowStore.Note);
            return sb.ToString();
        }
    }
}
