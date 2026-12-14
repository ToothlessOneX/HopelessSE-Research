using System;
using System.Diagnostics;

namespace HopelessFathom
{
    /// <summary>Paired timings for simulation, render frames, and synchronous surface rebuilds.</summary>
    public static class WaterPerformance
    {
        const int Capacity = 180;
        const int SimUpdate = 0;
        const int RenderTotal = 1;
        const int RenderSurface = 2;
        const int RebuildEvent = 3;
        const int TickGap = 4;
        const int WaterStep = 5;
        const int RebuildPerFrame = 6;
        const int FrameHasRebuild = 7;
        const int Metrics = 8;

        static readonly double[][] s_values = new double[Metrics][];
        static readonly int[] s_next = new int[Metrics];
        static readonly int[] s_count = new int[Metrics];
        static long s_lastTick;
        static readonly long s_frequency = Stopwatch.Frequency;

        static bool s_renderActive;
        static double s_rebuildThisRenderMs;
        static int s_rebuildsThisRender;
        static int s_orphanRebuilds;
        static int s_pairViolations;

        static WaterPerformance()
        {
            for (int i = 0; i < Metrics; i++) s_values[i] = new double[Capacity];
        }

        public static long BeginTick()
        {
            long now = Stopwatch.GetTimestamp();
            if (s_lastTick != 0) Add(TickGap, (now - s_lastTick) * 1000.0 / s_frequency);
            s_lastTick = now;
            return now;
        }

        public static long Begin() { return Stopwatch.GetTimestamp(); }

        public static long BeginRender()
        {
            s_rebuildThisRenderMs = 0.0;
            s_rebuildsThisRender = 0;
            s_renderActive = true;
            return Begin();
        }

        public static double ElapsedMs(long start)
        { return (Stopwatch.GetTimestamp() - start) * 1000.0 / s_frequency; }

        public static void RecordTick(long start) { Add(SimUpdate, ElapsedMs(start)); }
        public static void RecordWaterStep(long start) { Add(WaterStep, ElapsedMs(start)); }

        public static void RecordRender(long start)
        {
            double totalMs = ElapsedMs(start);
            double rebuildMs = s_rebuildThisRenderMs;
            int rebuilds = s_rebuildsThisRender;
            s_renderActive = false;

            Add(RenderTotal, totalMs);
            Add(RebuildPerFrame, rebuildMs);
            Add(RenderSurface, Math.Max(0.0, totalMs - rebuildMs));
            Add(FrameHasRebuild, rebuilds > 0 ? 1.0 : 0.0);
            if (rebuildMs > totalMs + 0.05) s_pairViolations++;
        }

        public static void RecordRebuild(double ms)
        {
            Add(RebuildEvent, Math.Max(0.0, ms));
            if (s_renderActive)
            {
                s_rebuildThisRenderMs += Math.Max(0.0, ms);
                s_rebuildsThisRender++;
            }
            else s_orphanRebuilds++;
        }

        static void Add(int metric, double value)
        {
            s_values[metric][s_next[metric]] = value;
            s_next[metric] = (s_next[metric] + 1) % Capacity;
            if (s_count[metric] < Capacity) s_count[metric]++;
        }

        static string Stats(int metric)
        {
            int n = s_count[metric];
            if (n == 0) return "n/a";
            double[] sorted = new double[n];
            double sum = 0.0, max = 0.0;
            for (int i = 0; i < n; i++)
            {
                double v = s_values[metric][i];
                sorted[i] = v; sum += v;
                if (v > max) max = v;
            }
            Array.Sort(sorted);
            double p95 = sorted[(int)Math.Ceiling((n - 1) * 0.95)];
            return "n=" + n + " avg " + (sum / n).ToString("0.00") + " p95 " + p95.ToString("0.00")
                 + " max " + max.ToString("0.00") + " ms";
        }

        static int NonzeroCount(int metric)
        {
            int count = 0;
            for (int i = 0; i < s_count[metric]; i++)
                if (s_values[metric][i] > 0.0) count++;
            return count;
        }

        public static string[] Report()
        {
            return new string[]
            {
                "water perf (up to " + Capacity + " recent samples): Fathom callback " + Stats(SimUpdate)
                    + " | engine tick gap " + Stats(TickGap),
                "water perf: water simulation step " + Stats(WaterStep),
                "water perf: render work excluding paired rebuilds " + Stats(RenderSurface),
                "water perf: render total " + Stats(RenderTotal) + " | rebuild time per frame "
                    + Stats(RebuildPerFrame) + " | frames with rebuild " + NonzeroCount(FrameHasRebuild)
                    + "/" + s_count[RenderTotal],
                "water perf: rebuild event " + Stats(RebuildEvent) + " | orphan rebuilds " + s_orphanRebuilds
                    + " | render/rebuild pair violations " + s_pairViolations + " since reset"
                    + " | target frame 16.67 ms"
            };
        }

        public static void Reset()
        {
            for (int i = 0; i < Metrics; i++) { s_next[i] = 0; s_count[i] = 0; }
            s_lastTick = 0;
            s_renderActive = false;
            s_rebuildThisRenderMs = 0.0;
            s_rebuildsThisRender = 0;
            s_orphanRebuilds = s_pairViolations = 0;
        }
    }
}
