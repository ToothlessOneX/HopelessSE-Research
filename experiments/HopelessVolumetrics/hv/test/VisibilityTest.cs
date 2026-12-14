// VisibilityTest.cs - what a player can actually see, in weather.
//
// The second gameplay patch, and like the wind one the checks are about what
// someone flying a ship would notice rather than about the arithmetic.
using System;
using HopelessVolumetrics;

static class VisibilityTest
{
    static int pass, fail;

    static void Ok(string what, bool cond, string detail)
    {
        if (cond) { pass++; Console.WriteLine("  PASS  " + what + "   " + detail); }
        else { fail++; Console.WriteLine("  FAIL  " + what + "   " + detail); }
    }

    static void Range(string what, double v, double lo, double hi, string unit)
    {
        Ok(what, v >= lo && v <= hi,
           v.ToString("F0") + unit + " in " + lo.ToString("F0") + ".."
             + hi.ToString("F0") + unit);
    }

    static void Main()
    {
        Console.WriteLine("VISIBILITY, AS A PLAYER EXPERIENCES IT");

        // THE CONVERSION IS AN IDENTITY, NOT A FIT. The engine's fog is
        // 1 - exp(-dist * density), which is Beer-Lambert with density as the
        // extinction coefficient; Koschmieder visibility is 3.912 / extinction.
        // So at exactly the visibility distance, a thing must be 98 per cent
        // obscured - that IS the definition of the visibility.
        foreach (double v in new double[] { 50.0, 200.0, 500.0, 1000.0 })
        {
            double ob = Visibility.ObscuredAt(v, v);
            Ok("at the visibility distance a thing is 98 per cent gone, which "
               + "is what visibility MEANS",
               Math.Abs(ob - 0.98) < 0.005,
               v.ToString("F0") + " m: " + (100.0 * ob).ToString("F1")
                 + " per cent obscured");
        }

        Ok("and the conversion round-trips",
           Math.Abs(Visibility.VisibilityFrom(Visibility.FogDensity(300.0)) - 300.0)
             < 1e-9, "300 m -> density -> 300 m");

        // WHAT THE WEATHER ACTUALLY DOES, from the simulation's own relations.
        double lightRain = WeatherTypes.RainVisibilityM(2.0);
        double heavyRain = WeatherTypes.RainVisibilityM(25.0);
        double torrent = WeatherTypes.RainVisibilityM(100.0);
        Range("light rain barely closes in", lightRain, 3000.0, 12000.0, " m");
        Range("heavy rain brings it down to a mile or so", heavyRain,
              800.0, 3000.0, " m");
        Ok("and a downpour is worse still", torrent < heavyRain,
           torrent.ToString("F0") + " m against " + heavyRain.ToString("F0") + " m");

        double lightSnow = WeatherTypes.SnowVisibilityM(1.0);
        double heavySnow = WeatherTypes.SnowVisibilityM(10.0);
        Ok("SNOW HIDES MORE THAN RAIN AT THE SAME RATE, which is why a "
           + "blizzard is dangerous and a downpour is merely wet",
           WeatherTypes.SnowVisibilityM(10.0) < WeatherTypes.RainVisibilityM(10.0),
           "at 10 mm/h: snow " + heavySnow.ToString("F0") + " m against rain "
             + WeatherTypes.RainVisibilityM(10.0).ToString("F0") + " m");
        Ok("and heavier snow hides more than lighter snow",
           heavySnow < lightSnow,
           lightSnow.ToString("F0") + " m -> " + heavySnow.ToString("F0") + " m");

        // THE ENGINE'S LIMIT, asserted rather than left in a comment. The fog
        // distance is clamped to a kilometre, so anything the model says is
        // thicker than that is reproduced exactly and anything thinner is a
        // haze that stops deepening.
        Ok("fog and heavy snow are inside what the engine can draw honestly",
           Visibility.WithinEngineRange(heavySnow)
             && Visibility.WithinEngineRange(200.0),
           "snow at 10 mm/h is " + heavySnow.ToString("F0") + " m, under the "
             + Visibility.EngineFogClampM.ToString("F0") + " m clamp");
        Ok("and light rain is not, so it shows as haze rather than as a wall",
           !Visibility.WithinEngineRange(lightRain),
           lightRain.ToString("F0") + " m is past the clamp");

        // A player flying at 100 m/s wants to know how much warning they get.
        double fogV = 100.0;
        Ok("IN THICK FOG A SHIP AT 100 M/S HAS ABOUT A SECOND OF WARNING",
           Visibility.ObscuredAt(100.0, fogV) > 0.97,
           "a cliff 100 m away is "
             + (100.0 * Visibility.ObscuredAt(100.0, fogV)).ToString("F0")
             + " per cent hidden at " + fogV.ToString("F0") + " m visibility");
        Ok("while in clear air the same cliff is plainly there",
           Visibility.ObscuredAt(100.0, 20000.0) < 0.05,
           (100.0 * Visibility.ObscuredAt(100.0, 20000.0)).ToString("F1")
             + " per cent at 20 km visibility");

        // SAFETY, the same standard the wind patch holds to.
        Ok("a visibility the model cannot give leaves the fog alone",
           Visibility.FogDensity(double.NaN) == 0.0
             && Visibility.FogDensity(0.0) == 0.0
             && Visibility.FogDensity(-5.0) == 0.0, "density 0, no override");
        Ok("and absurd visibilities are clamped rather than passed to the "
           + "engine",
           Visibility.FogDensity(0.001) == WeatherTypes.Koschmieder / Visibility.MinVisibilityM
             && Visibility.FogDensity(1e12) == WeatherTypes.Koschmieder / Visibility.MaxVisibilityM,
           "clamped to " + Visibility.MinVisibilityM.ToString("F0") + ".."
             + Visibility.MaxVisibilityM.ToString("F0") + " m");

        // MONOTONE: thicker weather must never mean clearer air.
        bool mono = true;
        double prev = -1.0;
        for (double r = 0.5; r <= 120.0; r *= 1.3)
        {
            double ob = Visibility.ObscuredAt(500.0, WeatherTypes.RainVisibilityM(r));
            if (ob < prev - 1e-12) mono = false;
            prev = ob;
        }
        Ok("heavier rain never makes the air clearer", mono,
           "monotone across 0.5 to 120 mm/h at 500 m");

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " VISIBILITY CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
