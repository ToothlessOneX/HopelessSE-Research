// StormDraw.cs - the storm as the RENDERER receives it.
//
// test/Storm.cs checks the physics. This checks the handover, which is where
// it was lost: Storm.cs computed a tower, an anvil and a gust front for as
// long as it has existed, no other file in the simulation referenced it, and
// not one of the 57 shader defines carried it. A planet whose physics knew the
// height of a cumulonimbus could only draw a 520 m boundary-layer deck.
using System;
using System.Collections.Generic;
using HopelessVolumetrics;

static class StormDrawTest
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
           v.ToString("F0") + unit + " in " + lo.ToString("F0") + ".." + hi.ToString("F0") + unit);
    }

    static Sounding StormDay()
    {
        var s = Sounding.Airmass(32.0, 24.0, 0.0070, 1800.0, 3.0,
                                 Parcel.OrdinaryTrigger,
                                 Parcel.TradeInversionThickness, -60.0,
                                 Const.P0, 0.55);
        Humidity.Equilibrium(ref s, 18000.0, 180, false);
        return s;
    }

    static string Get(List<KeyValuePair<string, string>> d, string k)
    {
        foreach (var kv in d) if (kv.Key == k) return kv.Value;
        return null;
    }

    static double Num(List<KeyValuePair<string, string>> d, string k)
    {
        string v = Get(d, k);
        return v == null ? double.NaN
             : double.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
    }

    static void Main()
    {
        Console.WriteLine("STORM, AS THE RENDERER GETS IT");

        var air = StormDay();
        var st = Storms.ForRender(air, false);

        Ok("storm-day air raises a storm", st.Exists,
           "base " + st.BaseM.ToString("F0") + " m, top " + st.TopM.ToString("F0") + " m");

        // The core is the calibrated typical cell, so the TOP is the thing to
        // check against observation - and it is the number the renderer uses
        // to size the slab.
        Range("and its top is a real cumulonimbus height, not a tuned one",
              st.TopM, Storms.ObservedTypicalTopM * 0.85, Storms.ObservedMaxTopM, " m");

        // Bounded against the observed RANGE rather than the 24 km average,
        // because this airmass spreads into a thinner outflow layer than
        // AnvilRadius' worked example and a thinner layer spreads further.
        Range("the anvil is anvil-sized", 2.0 * st.AnvilRadiusM,
              10000.0, 100000.0, " m");
        Ok("and it is wider than the tower that made it",
           st.AnvilRadiusM > st.CoreRadiusM * 2.0,
           "anvil r " + st.AnvilRadiusM.ToString("F0") + " m vs core "
             + st.CoreRadiusM.ToString("F0") + " m");

        Ok("the overshooting top is above the neutral level, by construction",
           st.TopM > st.NeutralM && st.OvershootM > 0.0,
           "neutral " + st.NeutralM.ToString("F0") + " m, overshoot "
             + st.OvershootM.ToString("F0") + " m");

        // The spacing the renderer lays storms out on is not a chosen number.
        double spacing = Storms.InflowLimitedRadius(st);
        Ok("storm spacing is the inflow reach, so two storms cannot share air",
           Math.Abs(spacing - st.GustFrontSpeed * st.LifetimeSeconds) < 1.0
             && spacing > 0.0,
           spacing.ToString("F0") + " m = " + st.GustFrontSpeed.ToString("F1")
             + " m/s over " + st.LifetimeSeconds.ToString("F0") + " s");
        Ok("and a storm fits inside its own spacing",
           st.CoreRadiusM * 2.0 < spacing,
           "core " + (2.0 * st.CoreRadiusM).ToString("F0") + " m across, spacing "
             + spacing.ToString("F0") + " m");

        // ORDINARY AIR RAISES NOTHING, and that is the common case. If this
        // ever passes, every sky on the planet grows thunderstorms.
        var calm = Sounding.Standard(22.0, 14.0);
        Ok("ordinary air raises no storm at all",
           !Storms.ForRender(calm, false).Exists, "Exists false");

        // THE DEFINES.
        var cp = CloudProfile.FromSounding(air, false);
        var wind = WindProfile.Default(11.0, 0.7);
        UpperDeck mid, high; double lift;
        UpperCloud.ForPlanet(air, 60000.0, UpperCloud.DefaultUpperRh,
                             out mid, out high, out lift);

        var with = Defines.Build(60000.0, cp, cp, wind, mid, high, Synoptic.Earthlike(), st);
        var without = Defines.Build(60000.0, cp, cp, wind, mid, high, Synoptic.Earthlike(),
                                     new Storm());

        Ok("the shader is told there is a storm", Num(with, "HV_STORM") == 1.0,
           "HV_STORM " + Get(with, "HV_STORM"));
        Ok("and told there is not, when there is not",
           Num(without, "HV_STORM") == 0.0, "HV_STORM " + Get(without, "HV_STORM"));

        string[] geom = { "HV_STORM_BASE", "HV_STORM_TOP", "HV_STORM_NEUTRAL",
                          "HV_STORM_CORE_R", "HV_STORM_ANVIL_R",
                          "HV_STORM_ANVIL_THICK", "HV_STORM_COLD_DEPTH",
                          "HV_STORM_GUST", "HV_STORM_SPACING", "HV_STORM_LIFE" };
        bool allThere = true, allZero = true;
        foreach (string k in geom)
        {
            if (!(Num(with, k) > 0.0)) allThere = false;
            if (Num(without, k) > 1.0) allZero = false;   // SPACING floors at 1
        }
        Ok("every piece of geometry the renderer needs is carried", allThere,
           geom.Length + " defines, all non-zero");
        Ok("and all of it reads zero with no storm", allZero, "nothing to draw");

        Ok("the emitted top is the simulation's top, not a copy of it",
           Math.Abs(Num(with, "HV_STORM_TOP") - st.TopM) < 1e-6,
           Num(with, "HV_STORM_TOP").ToString("F1") + " m");

        // THE SLAB HAS TO REACH IT. A top the march never gets to is clipped
        // flat by the shell, which is the overshooting-cloud-top bug one level
        // up: a 14 km tower through a 12 km slab is a storm with its head cut
        // off.
        double slabHi = Num(with, "HV_SLAB_HI");
        Ok("AND THE MARCH'S SLAB REACHES THE STORM TOP", slabHi >= st.TopM - 1e-6,
           "slab to " + slabHi.ToString("F0") + " m, storm top "
             + st.TopM.ToString("F0") + " m");
        Ok("which it would not have without the storm",
           Num(without, "HV_SLAB_HI") < st.TopM,
           "slab without the storm " + Num(without, "HV_SLAB_HI").ToString("F0") + " m");

        // The renderer's stride cap uses the anvil as the thinnest storm
        // feature; if that is ever thinner than a deck the cap is wrong.
        Ok("the anvil is the thinnest thing in the storm, which is what the "
           + "march's stride cap assumes",
           st.AnvilThicknessM >= Storms.AnvilThinM
             && st.AnvilThicknessM <= Storms.AnvilThickM,
           st.AnvilThicknessM.ToString("F0") + " m");

        // ---------------------------------------------------------------
        // LIGHTNING. Electrification.cs has computed all of this since before
        // the renderer existed, and fed Forecast and WeatherField with it -
        // never the shader.
        var fl = Electrification.ForRender(air, st, false);
        Ok("the storm-day storm is electrified", fl.Electrified,
           "charging zone " + fl.ZoneDepthM.ToString("F0") + " m deep");

        Ok("it flashes at a rate, and the rate is per STORM not per grid box",
           fl.PerMinute > 0.0, fl.PerMinute.ToString("F2") + " per minute");

        // The published rate is per 1296 km^2. One storm owns pi r^2 of
        // ground, r being the reach it gathers inflow over. Check the
        // conversion rather than trusting it.
        bool elRaw; double zoneRaw, rawPerMin, initRaw;
        Electrification.Assess(air, st, false, out elRaw, out zoneRaw,
                                out rawPerMin, out initRaw);
        double reach = Storms.InflowLimitedRadius(st);
        double areaKm2 = Math.PI * reach * reach / 1.0e6;
        double want = rawPerMin * (areaKm2 / Electrification.PriceRindAreaKm2);
        Ok("and the area conversion is the one it claims",
           Math.Abs(fl.PerMinute - want) < 1e-9,
           areaKm2.ToString("F0") + " km2 per storm against Price and Rind's "
             + Electrification.PriceRindAreaKm2.ToString("F0") + " km2");

        // THE FLASH STARTS HIGH, and that is the physics, not a choice: the
        // runaway breakdown threshold falls with air density, so the field
        // reaches it first near the top of the charging zone.
        Ok("the flash starts inside the cloud, above its base",
           fl.InitiationM > st.BaseM && fl.InitiationM < st.TopM,
           fl.InitiationM.ToString("F0") + " m, between base "
             + st.BaseM.ToString("F0") + " and top " + st.TopM.ToString("F0"));
        Ok("and in the upper half of it, where the air is thin enough to "
           + "break down first",
           fl.InitiationM > 0.5 * (st.BaseM + st.TopM),
           fl.InitiationM.ToString("F0") + " m vs midpoint "
             + (0.5 * (st.BaseM + st.TopM)).ToString("F0") + " m");

        Ok("ordinary air makes no lightning",
           !Electrification.ForRender(calm, Storms.ForRender(calm, false), false)
                .Electrified, "not electrified");

        var lit = Defines.Build(60000.0, cp, cp, wind, mid, high,
                                 Synoptic.Earthlike(), st, fl);
        Ok("the shader is told the storm flashes", Num(lit, "HV_FLASH") == 1.0,
           "HV_FLASH " + Get(lit, "HV_FLASH"));
        Ok("with a rate, a height and a zone depth it can site the light by",
           Num(lit, "HV_FLASH_RATE") > 0.0 && Num(lit, "HV_FLASH_M") > 0.0
             && Num(lit, "HV_FLASH_ZONE") > 0.0,
           Num(lit, "HV_FLASH_RATE").ToString("F2") + " per min at "
             + Num(lit, "HV_FLASH_M").ToString("F0") + " m");
        Ok("and the flash duration is the observed one, not a frame count",
           Math.Abs(Num(lit, "HV_FLASH_SECONDS")
                    - Electrification.FlashSeconds) < 1e-9,
           Electrification.FlashSeconds.ToString("F2")
             + " s - three or four return strokes");
        Ok("a storm with no charge tells the shader nothing to draw",
           Num(with, "HV_FLASH") == 0.0, "HV_FLASH 0 when unassessed");

        // The renderer flashes each storm on its own clock from the rate, so
        // the period has to be a sane number of seconds.
        double period = 60.0 / fl.PerMinute;
        Range("the flash period is seconds, not minutes or milliseconds",
              period, 0.5, 120.0, " s");
        Ok("and a flash is a small part of its own period, so it reads as a "
           + "flash rather than a lamp",
           Electrification.FlashSeconds < 0.25 * period,
           (100.0 * Electrification.FlashSeconds / period).ToString("F1")
             + " per cent duty");

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " STORMDRAW CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
