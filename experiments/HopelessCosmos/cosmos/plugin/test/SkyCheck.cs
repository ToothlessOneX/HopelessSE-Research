// SkyCheck (2026-11-07): Hopeless Cosmos's sky, MEASURED outside the game (the same Sky.cs / Bodies.cs the plugin runs).
// Each check prints what it measured and PASS or FAIL. Built against VRage.Math only.
//   1 DAY     sunrise to sunrise on the equator (elevation crossing 0, upward), at an equinox, = the body's day
//   2 YEAR    the declination's period and its range = the year and +-tilt
//   3 POLES   at 80 deg N: midsummer -> the sun never sets in a day; midwinter -> it never rises
//   4 SLIDE   flying straight out from the surface to 3 x the gravity limit: the largest turn of the sun per km (no jumps)
//   5 MOON    flying from the planet to its moon: the largest turn per km where the two frames meet. Limit 5 deg/km: the Star
//             System's Earth-Moon gap between their gravity limits is only ~63 km, and the two days differ (2 h and 59 h), so the
//             turn cannot be spread wider; 5 deg/km at the game's 100 m/s is 0.5 deg/s, a slow drift (the Earth-like day moves the
//             sun 0.05 deg/s). Measured 2026-11-07: 3.64 deg/km.
//   6 DISC    the disc from the Earth-like planet = 2.86 deg (1,000 km sun, 20,000 km away); intensity there = the game's 50
using System;
using System.Collections.Generic;
using HopelessCosmos;
using VRageMath;

static class SkyCheck
{
    static int fails;
    static void Check(string what, bool ok, string detail) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what + "  " + detail); if (!ok) fails++; }

    static SkyBody Make(string name, string gen, Vector3D c, double radius, double g, double hill)
    {
        string why; var p = Bodies.For(gen, out why);
        return new SkyBody
        {
            Name = name, Centre = c, Radius = radius, Source = why,
            GravityLimit = hill * Math.Pow(g / 0.05, 1.0 / 7),      // the game's rule: g falls as (hill/r)^7 (falloff 7) to 0.05 g
            DaySeconds = Bodies.DaySeconds(p.DayHours), YearSeconds = Bodies.YearSeconds(p.YearDays), TiltDeg = p.TiltDeg, Retrograde = p.Retrograde,
        };
    }

    static double Turn(Vector3D a, Vector3D b) { return MathHelper.ToDegrees(Math.Acos(MathHelper.Clamp(Vector3D.Dot(a, b), -1, 1))); }
    static double Elev(SkyBody b, Vector3D up, double t) { return Vector3D.Dot(b.SunDirection(t), up); }

    static int Main()
    {
        // the game's Star System (tools/starsystem): EarthLike at 0, its Moon 178 km away; the sun 20,000 km out
        var earth = Make("EarthLike", "EarthLike", Vector3D.Zero, 60000, 1.0, 67200);
        var moon = Make("Moon", "Moon", new Vector3D(16.4e3, 136.4e3, -113.6e3), 9500, 0.25, 9785);
        var mars = Make("Mars", "Mars", new Vector3D(1031.1e3, 131.1e3, 1631.1e3), 60000, 0.9, 67200);
        var sky = new Sky { SunPos = new Vector3D(0, 0, -Bodies.EarthLikeOrbit), SunRadius = Bodies.SunDiameter / 2, RefDistance = Bodies.EarthLikeOrbit, Bodies = new[] { earth, moon, mars } };
        Console.WriteLine("bodies: " + string.Join("; ", Array.ConvertAll(sky.Bodies, b => b.Name + " day " + (b.DaySeconds / 3600).ToString("0.###") + " h, year " + (b.YearSeconds / 86400).ToString("0.##") + " real days, tilt " + b.TiltDeg + ", gravity to " + (b.GravityLimit / 1000).ToString("0.0") + " km (" + b.Source + ")")));

        // 1 DAY at an equinox (t near 0 or half a year: declination 0)
        foreach (var b in new[] { earth, mars, moon })
        {
            var up = new Vector3D(1, 0, 0); double dt = b.DaySeconds / 20000;
            var rises = new List<double>(); double prev = Elev(b, up, 0);
            for (double t = dt; t < b.DaySeconds * 3.2 && rises.Count < 3; t += dt) { double e = Elev(b, up, t); if (prev < 0 && e >= 0) rises.Add(t); prev = e; }
            double measured = rises.Count >= 2 ? rises[rises.Count - 1] - rises[rises.Count - 2] : double.NaN;
            Check("DAY " + b.Name, Math.Abs(measured / b.DaySeconds - 1) < 0.01, "sunrise to sunrise " + (measured / 3600).ToString("0.0000") + " h, the day is " + (b.DaySeconds / 3600).ToString("0.0000") + " h");
        }

        // 2 YEAR: declination range and period
        foreach (var b in new[] { earth, mars })
        {
            double max = -99, min = 99, tMax = 0; int n = 20000;
            for (int i = 0; i < n; i++) { double t = b.YearSeconds * i / n; double d = b.Declination(t); if (d > max) { max = d; tMax = t; } if (d < min) min = d; }
            double next = 0; for (int i = 1; i < n * 2; i++) { double t = tMax + b.YearSeconds * 0.5 + b.YearSeconds * i / n; if (b.Declination(t) >= max - 1e-6) { next = t; break; } }
            Check("YEAR " + b.Name, Math.Abs(max - b.TiltDeg) < 0.01 && Math.Abs(min + b.TiltDeg) < 0.01 && Math.Abs((next - tMax) / b.YearSeconds - 1) < 0.01,
                "declination " + min.ToString("0.00") + " to " + max.ToString("0.00") + " deg (tilt " + b.TiltDeg + "), midsummer to midsummer " + ((next - tMax) / 86400).ToString("0.00") + " real days (year " + (b.YearSeconds / 86400).ToString("0.00") + ")");
        }

        // 3 POLES at 80 N on the Earth-like planet
        {
            var b = earth; double lat = MathHelper.ToRadians(80);
            Func<double, double, double> minmax = (t0, sign) => { double m = sign > 0 ? 9 : -9; for (int i = 0; i <= 2000; i++) { double t = t0 + b.DaySeconds * i / 2000; for (int k = 0; k < 4; k++) { double lon = k * Math.PI / 2; var up = new Vector3D(Math.Cos(lat) * Math.Cos(lon), Math.Sin(lat), Math.Cos(lat) * Math.Sin(lon)); double e = Elev(b, up, t); m = sign > 0 ? Math.Min(m, e) : Math.Max(m, e); } } return m; };
            double tSummer = 0, tWinter = 0, best = -99, worst = 99; for (int i = 0; i < 4000; i++) { double t = b.YearSeconds * i / 4000; double d = b.Declination(t); if (d > best) { best = d; tSummer = t; } if (d < worst) { worst = d; tWinter = t; } }
            double lowest = minmax(tSummer, 1), highest = minmax(tWinter, -1);
            Check("POLAR DAY 80N", lowest > 0, "midsummer: the sun's lowest over a day " + MathHelper.ToDegrees(Math.Asin(lowest)).ToString("0.0") + " deg (must stay above 0)");
            Check("POLAR NIGHT 80N", highest < 0, "midwinter: the sun's highest over a day " + MathHelper.ToDegrees(Math.Asin(highest)).ToString("0.0") + " deg (must stay below 0)");
        }

        // 4 SLIDE: straight out from EarthLike's surface (toward +X) to 3 x its gravity limit
        {
            double t = earth.DaySeconds * 0.37, worst = 0, at = 0; Vector3D prev = Vector3D.Zero;
            for (double r = earth.Radius; r < earth.GravityLimit * 3; r += 1000)
            {
                var a = sky.At(new Vector3D(r, 0, 0), t).ToSun;
                if (r > earth.Radius) { double dg = Turn(prev, a); if (dg > worst) { worst = dg; at = r; } }
                prev = a;
            }
            Check("SLIDE EarthLike", worst < 3, "largest sun turn " + worst.ToString("0.00") + " deg per km, at " + (at / 1000).ToString("0") + " km from the centre (gravity limit " + (earth.GravityLimit / 1000).ToString("0") + " km; the slide ends at " + ((earth.GravityLimit + Math.Max(earth.GravityLimit * sky.BlendWidth, sky.BlendMin)) / 1000).ToString("0") + " km)");
        }

        // 5 MOON: EarthLike centre to the Moon's centre in 1 km steps
        {
            double t = earth.DaySeconds * 0.81, worst = 0, at = 0; Vector3D prev = Vector3D.Zero; var d = moon.Centre - earth.Centre; double L = d.Length(); d /= L;
            for (double s = earth.Radius; s < L - moon.Radius; s += 1000)
            {
                var ans = sky.At(earth.Centre + d * s, t);
                if (s > earth.Radius) { double dg = Turn(prev, ans.ToSun); if (dg > worst) { worst = dg; at = s; } }
                prev = ans.ToSun;
            }
            Check("SLIDE EarthLike->Moon", worst < 5, "largest sun turn " + worst.ToString("0.00") + " deg per km, at " + (at / 1000).ToString("0") + " km from EarthLike (Moon's gravity from " + ((L - moon.GravityLimit) / 1000).ToString("0") + " km)");
        }

        // 6 DISC and intensity at the Earth-like planet
        {
            var a = sky.At(new Vector3D(0, earth.Radius + 2, 0), 1234);
            Check("DISC EarthLike", Math.Abs(a.DiscDeg - 2.865) < 0.01, "disc " + a.DiscDeg.ToString("0.000") + " deg (a sphere: 2 asin(500/20000) = 2.865), sun " + (a.SunDistance / 1000).ToString("0") + " km away");
            Check("LIGHT EarthLike", Math.Abs(a.Intensity - 50) < 0.5, "intensity " + a.Intensity.ToString("0.0") + " (the game's 50 at the Earth-like orbit)");
            var m = sky.At(mars.Centre + new Vector3D(0, mars.Radius + 2, 0), 1234);
            Console.WriteLine("     Mars from its surface: disc " + m.DiscDeg.ToString("0.000") + " deg, intensity " + m.Intensity.ToString("0.0") + ", sun " + (m.SunDistance / 1000).ToString("0") + " km away (the game's Star System spacing)");
        }
        Console.WriteLine(fails == 0 ? "SKYCHECK OK" : "SKYCHECK: " + fails + " FAIL");
        return fails;
    }
}
