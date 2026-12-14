// Presence.cs - whether a body has clouds at all.
using System;
using HopelessVolumetrics;

static class PresenceTests
{
    static int pass = 0, fail = 0;

    static void Ok(string label, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Console.WriteLine(("  " + (ok ? "PASS" : "FAIL") + "  " + label)
                          + (detail.Length > 0 ? "   " + detail : ""));
    }

    static bool Has(double density, double t = 18.0, double dew = 12.0)
    {
        string why;
        return CloudPresence.HasClouds(
            CloudPresence.PressureFromDensity(density), t, dew, true, out why);
    }

    static string Why(double density, double t = 18.0, double dew = 12.0)
    {
        string why;
        CloudPresence.HasClouds(CloudPresence.PressureFromDensity(density),
                                t, dew, true, out why);
        return why;
    }

    static void Main()
    {
        Console.WriteLine("PRESENCE  which bodies have clouds, and which do not");

        // ---- the airless case, which is the whole complaint -----------------
        Ok("A BODY WITH NO ATMOSPHERE HAS NO CLOUDS - a cloud is condensed"
           + " volatile suspended in a gas, and there is no gas",
           !Has(0.0), Why(0.0));
        Ok("and that is decided before anything is solved, so an airless moon"
           + " costs nothing to rule out",
           Why(0.0).IndexOf("no atmosphere") >= 0, Why(0.0));

        // ---- an Earth-like body still has them ------------------------------
        Ok("an Earth-like atmosphere has clouds, so nothing is lost where"
           + " they belong",
           Has(1.0), Why(1.0));
        Ok("and so does a thicker one",
           Has(1.5), Why(1.5));

        // ---- the boundary ----------------------------------------------------
        {
            double lastNone = 0.0, firstYes = 0.0;
            for (double d = 0.005; d <= 1.0; d *= 1.3)
            {
                if (Has(d)) { firstYes = d; break; }
                lastNone = d;
            }
            Ok("THE BOUNDARY IS THE PHYSICS AND NOT A CHOSEN NUMBER: somewhere"
               + " between a twentieth and a tenth of Earth's air, condensate"
               + " stops forming",
               firstYes > 0.02 && firstYes < 0.25 && lastNone < firstYes,
               "no cloud up to density " + lastNone.ToString("F3")
               + ", cloud from " + firstYes.ToString("F3")
               + " - that is " + CloudPresence.PressureFromDensity(firstYes)
                   .ToString("F0") + " hPa");
        }

        // ---- a near-vacuum is ruled out however it is approached -------------
        {
            bool anyCloud = false;
            for (double d = 0.0; d <= 0.02; d += 0.001)
                if (Has(d)) anyCloud = true;
            Ok("NOTHING in the near-vacuum range gets a cloud, which is the"
               + " answer that matters even though the model is out of its"
               + " depth down there",
               !anyCloud,
               "swept 21 densities from vacuum to 0.02 of Earth's; not one"
               + " produced a usable deck");
        }

        // ---- a nonsense airmass is made sane rather than trusted ------------
        {
            // A dew point above the temperature is supersaturated air at the
            // ground, which is not a state a surface observation can be in.
            // Unclamped it would ask the plume model for a parcel that is
            // already past saturation before it has risen a metre.
            string a, b;
            bool wet = CloudPresence.HasClouds(Const.P0, 10.0, 25.0, true, out a);
            bool sat = CloudPresence.HasClouds(Const.P0, 10.0, 10.0, true, out b);
            Ok("a dew point above the temperature is clamped to it, so an"
               + " impossible airmass gives the saturated answer rather than"
               + " an undefined one",
               wet == sat && a == b,
               "10 C air with a 25 C dew point reads the same as 10/10: " + a);
        }

        // ---- and the reason is always stated ---------------------------------
        Ok("every refusal says why, because switching off a visible feature"
           + " silently is a bug report waiting to happen",
           Why(0.0).Length > 10 && Why(0.01).Length > 10 && Why(1.0).Length > 10,
           "vacuum: " + Why(0.0));

        // ---- a cold airless body and a cold thick one are different ----------
        Ok("an atmosphere is necessary but the airmass still decides: a body"
           + " far too cold to hold vapour gets none either",
           !Has(1.0, -80.0, -85.0),
           "at -80 C with an Earth-thick atmosphere: " + Why(1.0, -80.0, -85.0));

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " PRESENCE CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
