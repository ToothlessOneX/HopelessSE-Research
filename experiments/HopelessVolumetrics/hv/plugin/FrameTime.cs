// How long a frame takes, because nobody has ever measured it.
//
// Revale's budget for this pass is under 3 ms at 1080p, and every performance
// number this project has is a WORK RATIO from a software rasteriser running
// headless - lavapipe, which tells you how much work the shader asked for and
// nothing at all about how long a GPU takes to do it. The storm work queued
// behind this measurement is a tower primitive and a deeper light march, worth
// about +30 percent each in those ratios, and +30 percent of an unknown is an
// unknown. So: measure it.
//
// WHAT THIS CAN AND CANNOT SEE, said plainly up front.
//
// It samples WALL CLOCK between Update calls, so what it reports is the whole
// frame - CPU, GPU, present, vsync, the lot - not the cloud pass. There is no
// timestamp query available here. Two things make it useful anyway:
//
//   - the cloud pass cost scales with how much SKY is on screen, and nothing
//     else in the frame does in the same way, so sweeping the camera from
//     straight down to the horizon moves the cloud cost from almost nothing to
//     its maximum while the rest of the frame stays roughly put. The spread
//     across that sweep bounds the pass.
//
//   - the same sweep run with the plugin disabled gives the baseline to
//     subtract. That is two sessions and it is the only honest way to get the
//     absolute number.
//
// VSYNC WILL LIE TO YOU. If the frame rate is pinned at a refresh multiple the
// samples are measuring the monitor, not the shader, and every attitude will
// read the same. The report says so rather than leaving it to be noticed.
using System;
using System.Diagnostics;

namespace HopelessVolumetrics.Plugin
{
    internal static class FrameTime
    {
        const int MaxSamples = 2000;
        static readonly double[] s_ms = new double[MaxSamples];
        static int s_count;
        static bool s_running;
        static int s_want;
        static Stopwatch s_watch;
        static long s_last;
        static Action<string> s_say;
        static string s_label;

        internal static bool Running { get { return s_running; } }

        internal static void Start(int frames, string label, Action<string> say)
        {
            s_want = Math.Max(Math.Min(frames, MaxSamples), 30);
            s_count = 0;
            s_label = label ?? "";
            s_say = say;
            s_watch = Stopwatch.StartNew();
            s_last = s_watch.ElapsedTicks;
            s_running = true;
            say("timing " + s_want + " frames" + (s_label.Length > 0 ? " [" + s_label + "]" : "")
                + " - hold the camera still");
        }

        /// <summary>Called once per frame from Plugin.Update. The FIRST interval
        /// after Start is discarded: it spans the command being typed, the chat
        /// box closing and this method being reached for the first time, and on
        /// every run it came back tens of milliseconds long and dragged the
        /// mean with it.</summary>
        internal static void Tick()
        {
            if (!s_running || s_watch == null) return;
            long now = s_watch.ElapsedTicks;
            double ms = (now - s_last) * 1000.0 / Stopwatch.Frequency;
            s_last = now;
            if (s_count == 0 && ms > 100.0) return;      // the command's own frame
            if (s_count < MaxSamples) s_ms[s_count++] = ms;
            if (s_count >= s_want) Finish();
        }

        static void Finish()
        {
            s_running = false;
            var a = new double[s_count];
            Array.Copy(s_ms, a, s_count);
            Array.Sort(a);
            double sum = 0.0;
            foreach (double v in a) sum += v;
            double mean = sum / a.Length;
            double med = Pct(a, 0.50), p95 = Pct(a, 0.95), p99 = Pct(a, 0.99);
            double lo = a[0], hi = a[a.Length - 1];

            Report("frames " + a.Length + (s_label.Length > 0 ? "  [" + s_label + "]" : ""));
            Report(string.Format("median {0:F2} ms ({1:F0} fps)   mean {2:F2}   "
                                 + "min {3:F2}   p95 {4:F2}   p99 {5:F2}   max {6:F2}",
                                 med, med > 0.0 ? 1000.0 / med : 0.0, mean, lo, p95, p99, hi));

            // VSYNC DETECTION. If the samples cluster tightly on a refresh
            // interval the measurement is of the monitor and not of this
            // shader, and reporting a median without saying so would be
            // reporting the monitor's refresh rate as a shader cost.
            int near = 0;
            foreach (double v in a) if (Math.Abs(v - med) < 0.35) near++;
            double frac = (double)near / a.Length;
            double[] refresh = { 16.667, 11.111, 8.333, 6.944, 6.061, 4.167, 2.778 };
            double closest = 0.0;
            foreach (double r in refresh)
                if (Math.Abs(med - r) < 0.5 && (closest == 0.0
                    || Math.Abs(med - r) < Math.Abs(med - closest))) closest = r;
            if (frac > 0.80 && closest > 0.0)
                Report(string.Format("WARNING: {0:P0} of frames within 0.35 ms of the median and "
                    + "the median is {1:F2} ms, a {2:F0} Hz refresh interval. This is VSYNC. "
                    + "Turn it off or the numbers are the monitor, not the shader.",
                    frac, med, 1000.0 / closest));
            else if (frac > 0.90)
                Report(string.Format("note: {0:P0} of frames within 0.35 ms of the median - "
                    + "something is capping the frame rate.", frac));
            s_say = null;
        }

        static double Pct(double[] sorted, double p)
        {
            if (sorted.Length == 0) return 0.0;
            int i = (int)(p * (sorted.Length - 1) + 0.5);
            return sorted[Math.Max(Math.Min(i, sorted.Length - 1), 0)];
        }

        static void Report(string s)
        {
            Log.Line("frametime " + s);
            if (s_say != null) s_say(s);
        }
    }
}
