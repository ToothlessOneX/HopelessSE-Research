// Handshake.cs - the three-plugin contract, exercised for real without the
// game: a delegate published under the AppDomain key and consumed through it,
// exactly as Hydro will.
using System;
using HopelessVolumetrics;

static class HandshakeTests
{
    static int pass = 0, fail = 0;

    static void Ok(string label, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Console.WriteLine(("  " + (ok ? "PASS" : "FAIL") + "  " + label)
                          + (detail.Length > 0 ? "   " + detail : ""));
    }

    // ---- THE CONSUMER, COPIED FROM HOPELESSHYDRO'S src/VolWeather.cs -------
    // Deliberately a copy and not a shared file: Hydro is a separate plugin
    // with no reference to this one, so what is tested here has to be what
    // Hydro actually wrote. If these drift apart, that is the thing worth
    // finding out about, and the version in the key is what stops a drift
    // from being silent in the game.
    const string HydroKey = "HopelessVolumetrics.Weather/3";
    const int HydroFields = 14;
    const int HydroWindSpeed = 0, HydroWindHeading = 1, HydroRain = 2,
              HydroRunoff = 3, HydroSnowSwe = 10, HydroSnowDepth = 11,
              HydroSnowAlbedo = 12, HydroSnowOutflow = 13;

    static readonly double[] Buf = new double[HydroFields];
    static bool hydroBroken;

    static bool HydroRead(double x, double y, double z)
    {
        if (hydroBroken) return false;
        var f = AppDomain.CurrentDomain.GetData(HydroKey)
                as Func<double, double, double, double[], bool>;
        if (f == null) return false;
        try
        {
            if (!f(x, y, z, Buf)) return false;
            for (int i = 0; i < HydroFields; i++)
                if (double.IsNaN(Buf[i]) || double.IsInfinity(Buf[i]))
                    return false;
            return true;
        }
        catch (Exception) { hydroBroken = true; return false; }
    }

    static void Main()
    {
        Console.WriteLine("HANDSHAKE  the contract between the three plugins");

        // ---- the contract agrees with itself -------------------------------
        Ok("the key carries the version, so the two cannot drift apart",
           BridgeContract.Key == BridgeContract.KeyFor(BridgeContract.Version),
           BridgeContract.Key);
        Ok("and HOPELESSHYDRO'S OWN KEY AND LAYOUT MATCH THIS PUBLISHER'S -"
           + " the check that would have caught a drift between two"
           + " separately compiled plugins",
           HydroKey == BridgeContract.Key
           && HydroFields == BridgeContract.Fields
           && HydroWindSpeed == BridgeContract.WindSpeed
           && HydroWindHeading == BridgeContract.WindHeading
           && HydroRain == BridgeContract.RainMmPerHour
           && HydroRunoff == BridgeContract.RunoffMultiplier
           && HydroSnowSwe == BridgeContract.SnowSweMm
           && HydroSnowDepth == BridgeContract.SnowDepthMm
           && HydroSnowAlbedo == BridgeContract.SnowAlbedo
           && HydroSnowOutflow == BridgeContract.SnowOutflowMmPerHour,
           "all 14 fields and the key agree");

        // ---- nothing published yet -----------------------------------------
        Ok("WITH NO PUBLISHER THE CONSUMER GETS NOTHING AND KEEPS ITS OWN"
           + " FALLBACK - which is how Hydro behaved before this existed, so"
           + " a player without Volumetrics loses nothing",
           !HydroRead(60000.0, 0.0, 0.0),
           "no key in the AppDomain, no answer, no exception");

        // ---- publish, the way the plugin does ------------------------------
        double rain = 0.0, melt = 0.0;
        bool ready = true;
        Func<double, double, double, double[], bool> publisher =
            (x, y, z, into) =>
            {
                if (into == null || into.Length < BridgeContract.Fields)
                    return false;
                if (!ready) return false;
                into[BridgeContract.WindSpeed] = 7.4;
                into[BridgeContract.WindHeading] = 1.1;
                into[BridgeContract.RainMmPerHour] = rain;
                into[BridgeContract.SnowSweMm] = 420.0;
                into[BridgeContract.SnowDepthMm] = 1100.0;
                into[BridgeContract.SnowAlbedo] = 0.72;
                into[BridgeContract.SnowOutflowMmPerHour] = melt;
                into[BridgeContract.RunoffMultiplier] =
                    WeatherField.RunoffMultiplierFrom(rain, melt);
                return true;
            };
        AppDomain.CurrentDomain.SetData(BridgeContract.Key, publisher);

        Ok("published under the key, the consumer finds it and reads it",
           HydroRead(60000.0, 0.0, 0.0)
           && Math.Abs(Buf[HydroWindSpeed] - 7.4) < 1e-12,
           "wind " + Buf[HydroWindSpeed].ToString("F1") + " m/s, heading "
           + (Buf[HydroWindHeading] * 180.0 / Math.PI).ToString("F0") + " deg");

        // ---- A WINTER, AND THEN THE THAW -----------------------------------
        rain = 0.0; melt = 0.0;                       // snowing hard, no melt
        HydroRead(60000.0, 0.0, 0.0);
        double winterRivers = Buf[HydroRunoff];
        double winterPack = Buf[HydroSnowSwe];

        rain = 0.0; melt = 30.0 / 24.0;               // a dry 30 mm/day thaw
        HydroRead(60000.0, 0.0, 0.0);
        double thawRivers = Buf[HydroRunoff];

        Ok("A WINTER OF SNOW LEAVES THE RIVERS ALONE - 420 mm of water sitting"
           + " on the ground and the rivers do not move",
           Math.Abs(winterRivers - 1.0) < 1e-12 && winterPack > 400.0,
           "rivers x" + winterRivers.ToString("F3") + " while the pack holds "
           + winterPack.ToString("F0") + " mm");
        Ok("AND THEN THE THAW ARRIVES WITH NO RAIN AT ALL AND THEY RISE -"
           + " which is the whole reason for the snowpack, and a thing Hydro"
           + " could not do before: its table gave snow no water whatsoever",
           thawRivers > winterRivers + 1e-6,
           "rivers x" + thawRivers.ToString("F3") + " on a dry spring day,"
           + " from meltwater alone");

        // ---- the guards ----------------------------------------------------
        ready = false;
        Ok("a publisher with nothing to say declines, and declining is NOT"
           + " the same as reporting calm and dry",
           !HydroRead(60000.0, 0.0, 0.0),
           "false means keep your own numbers for this frame");
        ready = true;

        rain = double.NaN;
        Ok("A NaN IS REFUSED RATHER THAN SPREAD - it would have reached the"
           + " wind, the waves and the rivers and been very hard to trace",
           !HydroRead(60000.0, 0.0, 0.0),
           "one bad field and the whole sample is dropped");
        rain = 2.0;

        // A publisher built against a LATER contract than the consumer.
        AppDomain.CurrentDomain.SetData(BridgeContract.Key, null);
        AppDomain.CurrentDomain.SetData(BridgeContract.KeyFor(4), publisher);
        Ok("a publisher that has moved on to /4 is INVISIBLE to a /3 consumer,"
           + " rather than being half-understood",
           !HydroRead(60000.0, 0.0, 0.0),
           "the version is in the key, so a layout change cannot be misread");

        // And a key holding something that is not the delegate at all.
        AppDomain.CurrentDomain.SetData(BridgeContract.Key, "not a delegate");
        Ok("and a key holding the wrong type is refused by the cast rather"
           + " than throwing",
           !HydroRead(60000.0, 0.0, 0.0), "as-cast returns null");

        // A partner that throws is never asked again.
        AppDomain.CurrentDomain.SetData(BridgeContract.Key,
            (Func<double, double, double, double[], bool>)
                ((x, y, z, into) => { throw new InvalidOperationException("boom"); }));
        bool first = HydroRead(60000.0, 0.0, 0.0);
        AppDomain.CurrentDomain.SetData(BridgeContract.Key, publisher);
        bool afterward = HydroRead(60000.0, 0.0, 0.0);
        Ok("a partner that throws is never asked again, so one bad plugin"
           + " cannot cost a frame's work forever",
           !first && !afterward,
           "Hydro falls back to its own table for the rest of the session,"
           + " which is where it started");

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " HANDSHAKE CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
