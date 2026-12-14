// Night.cs - the nocturnal boundary layer, checked against Stull's own
// published worked examples. That is the strongest validation available:
// not "does this look plausible" but "does it reproduce the numbers printed
// in the textbook the equations came from".
using System;
using HopelessVolumetrics;

static class NightTests
{
    static int pass = 0, fail = 0;
    static void Ok(string label, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Console.WriteLine("  " + (ok ? "PASS" : "FAIL") + "  " + label
                          + (detail.Length > 0 ? "   " + detail : ""));
    }
    static void Near(string label, double got, double want, double tol, string unit)
    {
        Ok(label, Math.Abs(got - want) <= tol,
           string.Format("got {0:F2}{2}, book says {1:F2}{2}", got, want, unit));
    }

    static int Main()
    {
        Console.WriteLine("=== Stull ch.18, worked example: 12-hour night, Q = -1000 K m ===");
        double t12 = 12.0 * 3600.0, Q = -1000.0;
        double he10 = Nocturnal.StableEFoldDepth(10.0, t12);
        double he5 = Nocturnal.StableEFoldDepth(5.0, t12);
        Near("e-folding depth at 10 m/s", he10, 175.0, 2.0, " m");
        Near("  stable layer depth (5 x e-folding)", 5.0 * he10, 875.0, 10.0, " m");
        Near("  surface cooling", Nocturnal.SurfaceCoolingFrom(Q, he10), -5.71, 0.05, " C");
        Near("e-folding depth at 5 m/s", he5, 104.0, 2.0, " m");
        Near("  stable layer depth", 5.0 * he5, 520.0, 10.0, " m");
        Near("  surface cooling", Nocturnal.SurfaceCoolingFrom(Q, he5), -9.62, 0.05, " C");
        Ok("a calm night cools the surface MORE than a windy one",
           Nocturnal.SurfaceCoolingFrom(Q, he5) < Nocturnal.SurfaceCoolingFrom(Q, he10),
           "wind stirs the cold away from the ground into a deeper, milder layer");

        Console.WriteLine();
        Console.WriteLine("=== Stull ch.6.8, worked example: fog onset ===");
        // T_RL = 20 C, T_d = 10 C, M = 1 m/s, F_H = -0.02 K m/s  ->  1.563 h
        double t0 = Nocturnal.FogOnsetSeconds(1.0, 20.0 - 10.0, -0.02) / 3600.0;
        Near("fog begins after", t0, 1.563, 0.01, " h");

        Console.WriteLine();
        Console.WriteLine("=== what makes fog likely, and what holds it off ===");
        // Honest about what the equation says: with a nearly calm wind it
        // fogs readily - Stull's own example gives 1.56 h for a 10 K dew
        // point depression at 1 m/s. What makes fog UNCOMMON is that the
        // onset time goes as M^(3/2) and as the SQUARE of the dew point
        // depression, so a breeze or dry air pushes it past dawn. The checks
        // here are on those dependencies, which is what the physics asserts,
        // rather than on an absolute rarity I would be inventing.
        var calm = new Nocturnal { WindSpeed = 1.0, Hours = 12.0, CloudCover = 0.0 };
        var breezy = new Nocturnal { WindSpeed = 6.0, Hours = 12.0, CloudCover = 0.0 };
        var cloudy = new Nocturnal { WindSpeed = 1.0, Hours = 12.0, CloudCover = 1.0 };
        double tHumid = calm.FogOnsetHours(15.0, 9.0);    // 6 K spread
        double tDry = calm.FogOnsetHours(15.0, 3.0);      // 12 K spread
        double tBreezy = breezy.FogOnsetHours(15.0, 9.0);
        double tCloudy = cloudy.FogOnsetHours(15.0, 9.0);
        Ok("drier air fogs later - the spread enters squared",
           tDry > tHumid * 3.0,
           string.Format("{0:F1} h dry vs {1:F1} h humid", tDry, tHumid));
        Ok("wind fogs later - it enters as M^(3/2)",
           tBreezy > tHumid * 10.0,
           string.Format("{0:F1} h at 6 m/s vs {1:F1} h at 1 m/s", tBreezy, tHumid));
        Ok("cloud overhead fogs later - the ground stops losing heat",
           tCloudy > tHumid * 10.0,
           string.Format("{0:F1} h overcast vs {1:F1} h clear", tCloudy, tHumid));
        var windyDry = new Nocturnal { WindSpeed = 10.0, Hours = 12.0, CloudCover = 0.0 };
        Ok("a windy, moderately dry night never fogs before dawn",
           windyDry.FogOnsetHours(15.0, 5.0) > 12.0,
           string.Format("{0:F0} h, and the night is 12", windyDry.FogOnsetHours(15.0, 5.0)));

        Console.WriteLine();
        Console.WriteLine("=== dew is ordinary, fog is not ===");
        // A clear night cools the surface 5-10 K, so on a humid day the
        // surface WILL reach its dew point. That is dew, and it is why dew is
        // common; only when eq. 6.10 is satisfied does it become fog.
        // 4 m/s was my guess at "breezy" and the equation disagreed - it fogs
        // after 3.6 h. Radiation fog genuinely wants light wind; 8 m/s is a
        // real breeze and it holds fog off all night.
        var ordinary = Sounding.Standard(22.0, 14.0);
        var dewNight = new Nocturnal { WindSpeed = 8.0, Hours = 8.0, CloudCover = 0.0 };
        var dewAir = dewNight.Apply(ordinary);
        Ok("a breezy clear night gives dew, not fog",
           !dewNight.Fogs(ordinary.SurfaceTemp, ordinary.SurfaceDewPoint)
           && Parcel.CloudBase(dewAir) > 0.0,
           string.Format("surface {0:F1} C, condensation level {1:F0} m",
                         dewAir.SurfaceTemp, Parcel.CloudBase(dewAir)));

        Console.WriteLine();
        Console.WriteLine("=== and some nights the sky simply goes clear ===");
        // Reported from the game: "the night sky then becomes clear". Dry air
        // with a breeze: the daytime deck dies with the convection and nothing
        // replaces it, because the surface never reaches its dew point.
        var dryDay = Sounding.Standard(24.0, 6.0);        // 18 K spread
        var dryProf = CloudProfile.FromSounding(dryDay, false);
        var dryNight = new Nocturnal { WindSpeed = 7.0, Hours = 7.0, CloudCover = 0.1 };
        var dryAir = dryNight.Apply(dryDay);
        var dryNightProf = CloudProfile.FromSounding(dryAir, false);
        Console.WriteLine(string.Format(
            "        dry day:   cloud {0:F0}..{1:F0} m, tau {2:F1}",
            dryProf.BaseM, dryProf.TopM, dryProf.VerticalOpticalDepth()));
        Console.WriteLine(string.Format(
            "        dry night: cloud {0:F0}..{1:F0} m, tau {2:F1}",
            dryNightProf.BaseM, dryNightProf.TopM,
            dryNightProf.VerticalOpticalDepth()));
        Ok("no fog on a dry breezy night",
           !dryNight.Fogs(dryDay.SurfaceTemp, dryDay.SurfaceDewPoint), "");
        Ok("and no cloud either - the sky is clear",
           dryNightProf.VerticalOpticalDepth() < 1.0,
           string.Format("optical depth {0:F2}", dryNightProf.VerticalOpticalDepth()));

        Console.WriteLine();
        Console.WriteLine("=== the stable layer is shallow, as observed (20-500 m) ===");
        bool inRange = true;
        string worst = "";
        for (double m = 1.0; m <= 8.0; m += 1.0)
            for (double h = 2.0; h <= 12.0; h += 2.0)
            {
                var n = new Nocturnal { WindSpeed = m, Hours = h, CloudCover = 0.0 };
                if (n.Depth < 10.0 || n.Depth > 900.0)
                { inRange = false; worst = string.Format("{0:F0} m at {1:F0} m/s, {2:F0} h", n.Depth, m, h); }
            }
        Ok("depth stays in the observed band across wind and time", inRange,
           worst.Length > 0 ? worst : "10..900 m throughout");
        var early = new Nocturnal { WindSpeed = 3.0, Hours = 1.0, CloudCover = 0.0 };
        var late = new Nocturnal { WindSpeed = 3.0, Hours = 9.0, CloudCover = 0.0 };
        Ok("it deepens through the night, fast at first then slowly",
           late.Depth > early.Depth && late.Depth < early.Depth * 3.5,
           string.Format("{0:F0} m at 1 h, {1:F0} m at 9 h (sqrt of time)",
                         early.Depth, late.Depth));

        Console.WriteLine();
        Console.WriteLine("=== THE SKY CLEARS AT NIGHT, with no rule saying so ===");
        // A fair-weather cumulus day: base 1000 m under a 1500 m lid.
        var day = Sounding.Standard(22.0, 14.0);
        var dayProf = CloudProfile.FromSounding(day, false);
        var night6 = new Nocturnal { WindSpeed = 3.0, Hours = 6.0, CloudCover = 0.4 }
                     .Apply(day);
        var nightProf = CloudProfile.FromSounding(night6, false);
        Console.WriteLine(string.Format(
            "        day:   surface {0:F1} C, lid {1:F0} m -> cloud {2:F0}..{3:F0} m, tau {4:F0}",
            day.SurfaceTemp, day.InversionHeight, dayProf.BaseM, dayProf.TopM,
            dayProf.VerticalOpticalDepth()));
        Console.WriteLine(string.Format(
            "        night: surface {0:F1} C, lid {1:F0} m -> cloud {2:F0}..{3:F0} m, tau {4:F0}",
            night6.SurfaceTemp, night6.InversionHeight, nightProf.BaseM,
            nightProf.TopM, nightProf.VerticalOpticalDepth()));
        Ok("the nocturnal inversion is far shallower than the daytime mixed layer",
           night6.InversionHeight < day.InversionHeight * 0.4,
           string.Format("{0:F0} m vs {1:F0} m", night6.InversionHeight,
                         day.InversionHeight));
        Ok("the surface has cooled",
           night6.SurfaceTemp < day.SurfaceTemp - 1.0,
           string.Format("{0:F1} C cooler", day.SurfaceTemp - night6.SurfaceTemp));
        Ok("the daytime cumulus deck is GONE by night",
           nightProf.VerticalOpticalDepth() < dayProf.VerticalOpticalDepth() * 0.5,
           string.Format("optical depth {0:F0} -> {1:F0}",
                         dayProf.VerticalOpticalDepth(),
                         nightProf.VerticalOpticalDepth()));

        Console.WriteLine();
        Console.WriteLine("=== and on a cold, humid, calm night it comes to the ground ===");
        var fogAir = Sounding.Standard(12.0, 10.5);    // 1.5 K dew point spread
        var fogNight = new Nocturnal { WindSpeed = 1.0, Hours = 8.0, CloudCover = 0.0 };
        double onset = fogNight.FogOnsetHours(fogAir.SurfaceTemp, fogAir.SurfaceDewPoint);
        double depth = fogNight.FogDepth(fogAir.SurfaceTemp, fogAir.SurfaceDewPoint);
        Ok("fog forms before dawn", onset < 8.0,
           string.Format("{0:F2} h after sunset", onset));
        Ok("and is a shallow layer, tens to a couple of hundred metres deep",
           depth > 5.0 && depth < 300.0, string.Format("{0:F0} m deep", depth));
        var nightFogged = fogNight.Apply(fogAir);
        Ok("the air is at its dew point, so cloud base is the ground",
           Parcel.CloudBase(nightFogged) < 50.0,
           string.Format("condensation level {0:F0} m",
                         Parcel.CloudBase(nightFogged)));

        Console.WriteLine();
        Console.WriteLine(fail == 0 ? "ALL " + pass + " NIGHT CHECKS PASSED"
                                    : pass + " passed, " + fail + " FAILED");
        return fail == 0 ? 0 : 1;
    }
}
