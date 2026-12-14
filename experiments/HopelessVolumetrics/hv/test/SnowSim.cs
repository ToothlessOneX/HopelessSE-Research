// SnowSim.cs - what the snow spin-up costs the game thread, frame by frame.
// The step is the REAL plugin code (plugin/SnowWork.cs, plugin/SoilStore.cs)
// with the user's own cached climatology and terrain. The frame loop below is
// SnowStore.Spin's loop (10 lines, copied: it calls Save and Log, which need
// the game); its budget check is the same.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using HopelessVolumetrics;
using HopelessVolumetrics.Plugin;

static class SnowSim
{
    static void Main(string[] a)
    {
        string climPath = a[0], hfPath = a[1];
        int maxFrames = a.Length > 2 ? int.Parse(a[2]) : 3000;
        bool warm = a.Length > 3 && a[3] == "warm";
        Climatology.Open(60000.0, 7200.0, 15.0, 365.0, 23.44);
        byte[] payload; string why;
        long ck = Convert.ToInt64(Path.GetFileNameWithoutExtension(climPath).Split('-')[2], 16);
        if (Store.Unwrap(File.ReadAllBytes(climPath), Climatology.Kind, ck, out payload, out why))
            Console.WriteLine("climatology cache: " + Climatology.FromBytes(payload) + " cells filled");
        else Console.WriteLine("climatology cache not read: " + why + " (cold table)");
        long hk = Convert.ToInt64(Path.GetFileNameWithoutExtension(hfPath).Split('-')[2], 16);
        HeightField hf = null;
        if (Store.Unwrap(File.ReadAllBytes(hfPath), HeightField.Kind, hk, out payload, out why))
            hf = HeightField.FromBytes(payload);
        Console.WriteLine(hf != null ? "terrain: size " + hf.Size + " radius " + hf.RadiusM : "terrain not read: " + why);
        if (warm) { var sw0 = Stopwatch.StartNew(); Climatology.FillAll(); Console.WriteLine("FillAll " + sw0.Elapsed.TotalSeconds.ToString("F1") + " s"); }

        SnowWork.Field = new SnowField(SnowWork.Size, 60000.0);
        if (a.Length > 3 && a[3] == "worker")
        {
            // 0.42.0 path: SnowStore.SpinAll on its worker = Moment + StepOnce per step.
            if (hf != null) SnowWork.Field.SetGround(new FieldTerrain(hf));
            var all = Stopwatch.StartNew(); var per = new List<double>(); var one = new Stopwatch();
            for (double h = 0; h < 365.0 * 24.0; h += 3.0)
            {
                one.Restart(); double d = h / 24.0;
                SnowWork.Zonal.Moment(d - Math.Floor(d), d - Math.Floor(d / 365.0) * 365.0);
                SnowWork.StepOnce(d, 3.0); per.Add(one.Elapsed.TotalMilliseconds);
                if (((int)h) % (24*30) == 0) { var c = SnowWork.Zonal.At(70.0); var e = SnowWork.Zonal.At(0.0); Console.WriteLine(string.Format("  day {0,3}: snow {1,12:N0} t | lat 70: {2,6:F1} C rain@full {3:F3} mm/h filled {4} | eq: {5:F1} C", d, SnowWork.Field.TotalWaterKg()/1000.0, c.SurfaceTempC, c.RainMmPerHourAtFullCover, c.Filled, e.SurfaceTempC)); }
            }
            var q = per.ToArray(); Array.Sort(q);
            Console.WriteLine(string.Format("WORKER spin-up: {0} steps in {1:F1} s; step p50 {2:F1} ms, p99 {3:F1}, worst {4:F1} ms; snow held {5:N0} t; game thread 0 steps",
                q.Length, all.Elapsed.TotalSeconds, q[q.Length/2], q[(int)(q.Length*0.99)], q[q.Length-1], SnowWork.Field.TotalWaterKg()/1000.0));
            return;
        }
        if (hf != null) SnowWork.Field.SetGround(new FieldTerrain(hf));
        double done = 0, wanted = 365.0 * 24.0, budget = 2.0, stepH = 3.0;
        var frames = new List<double>(); int stepsDone = 0;
        var clock = new Stopwatch();
        for (int fr = 0; fr < maxFrames && done < wanted; fr++)
        {
            clock.Restart();
            while (done < wanted && clock.Elapsed.TotalMilliseconds < budget)
            {
                double day = done / 24.0, yd = 365.0;
                SnowWork.Zonal.Begin(day - Math.Floor(day), day - Math.Floor(day / yd) * yd);
                if (!SnowWork.Zonal.Advance(2)) break;
                SnowWork.StepOnce(day, stepH);
                done += stepH; stepsDone++;
            }
            frames.Add(clock.Elapsed.TotalMilliseconds);
        }
        var s = frames.ToArray(); double sum = 0; foreach (var v in s) sum += v; Array.Sort(s);
        int over = 0; foreach (var v in s) if (v > 16.7) over++;
        Console.WriteLine(string.Format("SPIN-UP {0} frames: {1} steps of {2} ({3:F1}%), game thread mean {4:F2} ms, p50 {5:F2}, p99 {6:F2}, worst {7:F2} ms, {8} frames over 16.7 ms",
            s.Length, stepsDone, (int)(wanted / stepH), 100.0 * done / wanted, sum / s.Length, s[s.Length / 2], s[(int)(s.Length * 0.99)], s[s.Length - 1], over));
        Console.WriteLine(string.Format("  at this rate the year takes {0:F0} frames = {1:F1} min at 60 fps", s.Length * wanted / Math.Max(done, 1), s.Length * wanted / Math.Max(done, 1) / 3600.0));
    }
}
