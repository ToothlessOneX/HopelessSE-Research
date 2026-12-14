// PerfSim.cs - what each Volumetrics system costs on the game thread, measured
// off the game with the REAL simulation code (src/*.cs), called the way the
// plugin calls it (plugin/Weather.cs, Layers.cs, WindTurbines.cs).
//
// Labelled limits: runs under Mono here, the game runs .NET Framework 4.8;
// the ratios between systems hold, the absolute ms are this machine's.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using HopelessVolumetrics;

static class PerfSim
{
    const double R = 60000.0, DayLen = 7200.0, Y = 365.0, Tilt = 23.44, MeanT = 15.0;

    static string Stats(List<double> ms)
    {
        var a = ms.ToArray(); Array.Sort(a);
        double sum = 0; foreach (var v in a) sum += v;
        return string.Format("n {0,5}  mean {1,8:F3}  p50 {2,8:F3}  p99 {3,8:F3}  worst {4,8:F3} ms",
            a.Length, sum / a.Length, a[a.Length / 2], a[Math.Min(a.Length - 1, (int)(a.Length * 0.99))], a[a.Length - 1]);
    }

    static void Main(string[] args)
    {
        double lat = args.Length > 0 ? double.Parse(args[0]) : 35.0;
        var sw = new Stopwatch();
        var wind = WindProfile.Default(12.0, 0.0);

        // warm the JIT on a throwaway table so the first timed call is not the compiler
        Climatology.Open(R, DayLen, MeanT, Y, Tilt);
        WeatherFrame.Build(-60, 0.3, 3.0, 0.0, double.NaN, Y, Tilt, Climatology.LoopYears, wind, Climatology.Context, 12, 2.0, 5, 3.0);

        // 1. THE FORECAST, a fresh planet (empty table), every 15 s of real time as Weather.Frame does.
        // Game time per 15 s real at the 2 h day: 15/7200 of a day.
        Climatology.Open(R, DayLen, MeanT, Y, Tilt);
        var cold = new List<double>(); var fills = new List<long>();
        double day = 100.25;
        for (int i = 0; i < 40; i++)
        {
            long f0 = Climatology.Fills;
            sw.Restart();
            var fr = WeatherFrame.Build(lat, 0.3, day, 0.0, double.NaN, Y, Tilt, Climatology.LoopYears, wind, Climatology.Context, 12, 2.0, 5, 3.0);
            sw.Stop();
            cold.Add(sw.Elapsed.TotalMilliseconds); fills.Add(Climatology.Fills - f0);
            if (i < 8 || i % 10 == 0)
                Console.WriteLine(string.Format("  forecast #{0,2}: {1,9:F2} ms, {2,4} new cells, kind now {3}", i, sw.Elapsed.TotalMilliseconds, Climatology.Fills - f0, fr.Now.Kind));
            day += 15.0 / DayLen;
        }
        Console.WriteLine("FORECAST (fresh table)  " + Stats(cold));

        // 2. one cell, measured on its own
        var one = new List<double>();
        Climatology.Open(R, DayLen, MeanT, Y, Tilt);
        for (int h = 0; h < 24; h++)
        {
            sw.Restart(); Climatology.At(lat, h / 24.0 + 0.01, 100, 0.0); sw.Stop();
            one.Add(sw.Elapsed.TotalMilliseconds);
        }
        Console.WriteLine("CLIMATE CELLS (4-cell lookup, cold)  " + Stats(one));

        // 3. the forecast with every needed cell already in the table (a cached world)
        var warm = new List<double>();
        for (int i = 0; i < 40; i++)
        {
            sw.Restart();
            WeatherFrame.Build(lat, 0.3, day, 0.0, double.NaN, Y, Tilt, Climatology.LoopYears, wind, Climatology.Context, 12, 2.0, 5, 3.0);
            sw.Stop(); warm.Add(sw.Elapsed.TotalMilliseconds);
        }
        Console.WriteLine("FORECAST (warm table)   " + Stats(warm));

        // 4. MyPlanet.GetWindSpeed postfix: per CALL
        var windMs = new List<double>();
        var rnd = new Random(1);
        for (int i = 0; i < 20000; i++)
        {
            double la = rnd.NextDouble() * 160 - 80, lo = rnd.NextDouble() * 6.28 - 3.14;
            sw.Restart();
            var syn = Synoptic.Earthlike();
            double s = wind.SpeedAtPoint(syn, la, lo, WeatherField.AnemometerHeightM);
            sw.Stop(); windMs.Add(sw.Elapsed.TotalMilliseconds);
        }
        Console.WriteLine("WIND postfix per call   " + Stats(windMs));

        // 5. Layers.SetAirmass rebuild (profile, storm, flash)
        var reb = new List<double>();
        for (int i = 0; i < 24; i++)
        {
            var snd = DayCycle.Airmass(lat, 0.3, i / 24.0, 0.0, MeanT, 0.0, 0.2);
            sw.Restart();
            var p = CloudProfile.FromSounding(snd, false);
            var st = Storms.ForRender(snd, false);
            var fl = Electrification.ForRender(snd, st, false);
            sw.Stop(); reb.Add(sw.Elapsed.TotalMilliseconds);
        }
        Console.WriteLine("AIRMASS rebuild (part)  " + Stats(reb));
    }
}
