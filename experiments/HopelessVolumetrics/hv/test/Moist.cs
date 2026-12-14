// Moist.cs - the surface water budget: does the cycle actually close?
//
// Every check here is on a number that was MEASURED first and written down
// second. The headline one is that a trade airmass over a 29 C sea settles at
// a near-surface relative humidity in the observed 75 to 80 per cent band
// without anything in the model having been aimed at it.
using System;
using HopelessVolumetrics;

static class MoistTests
{
    static int pass = 0, fail = 0;

    static void Ok(string label, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Console.WriteLine(("  " + (ok ? "PASS" : "FAIL") + "  " + label)
                          + (detail.Length > 0 ? "   " + detail : ""));
    }

    static Sounding Trade(double dew)
    {
        return Sounding.Airmass(27.0, dew, 0.0065, 2000.0, 6.0, 4.0, 150.0);
    }
    static Sounding Sc(double dew)
    {
        return Sounding.Airmass(15.0, dew, 0.0065, 800.0, 10.0, 2.0, 50.0);
    }
    static Sounding WarmPool(double dew)
    {
        return Sounding.Airmass(29.0, dew, 0.0065, 1500.0, 3.0, 60.0, 100.0);
    }

    static void Main()
    {
        Console.WriteLine("MOISTURE  the water budget that closes the cycle");

        // ---- the residual, and why bisection is safe on it ----------------
        double prev = double.MaxValue;
        bool mono = true;
        double e, p, d;
        for (double dew = 10.0; dew <= 26.0; dew += 2.0)
        {
            double r = Moisture.ColumnResidual(Trade(22.0), dew, 29.0, 1.0,
                           7.0, 0.20, true, 1500.0, 0.0, out e, out p, out d);
            if (r > prev) mono = false;
            prev = r;
        }
        Ok("residual falls monotonically with the dew point", mono,
           "so bisection cannot miss the root");

        double rLo = Moisture.ColumnResidual(Trade(22.0), 12.0, 29.0, 1.0, 7.0,
                         0.20, true, 1500.0, 0.0, out e, out p, out d);
        double eLo = e;
        double rHi = Moisture.ColumnResidual(Trade(22.0), 26.0, 29.0, 1.0, 7.0,
                         0.20, true, 1500.0, 0.0, out e, out p, out d);
        Ok("the root is bracketed: dry air gains water, moist air loses it",
           rLo > 0.0 && rHi < 0.0,
           "E-P-D  " + (rLo * 86400.0).ToString("F1") + " -> "
           + (rHi * 86400.0).ToString("F1") + " mm/day");
        Ok("evaporation FALLS as the air moistens", eLo > e,
           (eLo * 86400.0).ToString("F2") + " -> "
           + (e * 86400.0).ToString("F2") + " mm/day");
        double pDry, pWet;
        Moisture.ColumnResidual(Trade(22.0), 16.0, 29.0, 1.0, 7.0, 0.20, true,
                                1500.0, 0.0, out e, out pDry, out d);
        Moisture.ColumnResidual(Trade(22.0), 25.0, 29.0, 1.0, 7.0, 0.20, true,
                                1500.0, 0.0, out e, out pWet, out d);
        Ok("precipitation RISES as the air moistens", pWet > pDry,
           (pDry * 86400.0).ToString("F2") + " -> "
           + (pWet * 86400.0).ToString("F2") + " mm/day");

        // ---- the headline: the observed marine humidity, unaimed-at -------
        var t = Trade(22.0);
        var bt = Moisture.Close(ref t, 29.0, 1.0, 7.0, 0.20, true);
        Ok("a trade airmass over a 29 C sea balances locally", bt.Balanced,
           "residual " + bt.ResidualMmPerDay.ToString("F4") + " mm/day");
        Ok("and lands in the OBSERVED marine surface humidity band",
           bt.NearSurfaceRh >= 0.75 && bt.NearSurfaceRh <= 0.85,
           "RH " + bt.NearSurfaceRh.ToString("F3") + " vs observed 0.75-0.80,"
           + " dew " + bt.DewPointC.ToString("F2") + " C");

        // ---- the answer must not depend on where it started ---------------
        var a1 = Trade(8.0); var a2 = Trade(22.0); var a3 = Trade(26.9);
        double d1 = Moisture.Close(ref a1, 29.0, 1.0, 7.0, 0.20, true).DewPointC;
        double d2 = Moisture.Close(ref a2, 29.0, 1.0, 7.0, 0.20, true).DewPointC;
        double d3 = Moisture.Close(ref a3, 29.0, 1.0, 7.0, 0.20, true).DewPointC;
        Ok("the closure is independent of the starting dew point",
           Math.Abs(d1 - d2) < 0.01 && Math.Abs(d2 - d3) < 0.01,
           "from 8 C, 22 C, 26.9 C -> " + d1.ToString("F3") + ", "
           + d2.ToString("F3") + ", " + d3.ToString("F3"));
        Ok("and it writes the answer back into the sounding",
           Math.Abs(a1.SurfaceDewPoint - d1) < 1e-9,
           "the dew point is no longer an input");

        // ---- surface humidity is nearly invariant to SST ------------------
        double rhMin = 1.0, rhMax = 0.0;
        for (double sst = 18.0; sst <= 31.0; sst += 1.0)
        {
            var s = Sounding.Airmass(sst - 2.0, sst - 7.0, 0.0065, 2000.0, 6.0,
                                      4.0, 150.0);
            double rh = Moisture.Close(ref s, sst, 1.0, 7.0, 0.20,
                                        true).NearSurfaceRh;
            rhMin = Math.Min(rhMin, rh); rhMax = Math.Max(rhMax, rh);
        }
        Ok("surface humidity is nearly invariant to SST over 18-31 C",
           rhMax - rhMin < 0.10 && rhMin > 0.70 && rhMax < 0.90,
           "RH " + rhMin.ToString("F3") + " to " + rhMax.ToString("F3")
           + "; the observed ocean holds about 0.80 at every SST");

        // ---- the two regimes where the LOCAL budget really does not close -
        var sc = Sc(12.0);
        var bsc = Moisture.Close(ref sc, 16.0, 1.0, 8.0, 0.80, true);
        Ok("a non-precipitating Sc deck does not balance locally",
           !bsc.Balanced && bsc.NearSurfaceRh > 0.95,
           "RH " + bsc.NearSurfaceRh.ToString("F3") + ", residual "
           + bsc.ResidualMmPerDay.ToString("F2")
           + " mm/day with nowhere to put it");
        Ok("and Balanced is never claimed while the residual is open",
           !bsc.Balanced
           || Math.Abs(bsc.ResidualMmPerDay)
              <= Moisture.BalanceToleranceMmPerDay, "");
        // THE TWO WAYS A CLOSURE CAN FAIL, and each needs its own check -
        // break-testing found that neither was covered by anything above.
        //
        // One: the root is OUTSIDE the bracket, so the answer is a clamp. The
        // Sc deck runs to saturation at its own air temperature and sits
        // there; reporting that as a balance would be a lie about a fog bank.
        Ok("a column clamped at saturation is reported as NOT balanced",
           Math.Abs(bsc.DewPointC - 15.0) < 1e-9 && !bsc.Balanced,
           "dew " + bsc.DewPointC.ToString("F2")
           + " C, which is the air temperature - it is saturated, not solved");
        // Two: the root is inside the bracket but the residual JUMPED over
        // zero rather than crossing it, because WeatherField.SurfaceRain
        // switches branch when a storm acquires a cold pool. Bisection closes
        // the bracket to a hundredth of a degree and the budget is still open
        // by nearly 3 mm/day. That is a regime boundary.
        var cont = Sounding.Airmass(30.0, 20.0, 0.0075, 1800.0, 5.0, 40.0,
                                     100.0);
        var bc = Moisture.Close(ref cont, 34.0, 0.10, 4.0, 0.35, false);
        Ok("a column that bisects onto a STEP is reported as not balanced"
           + " either", !bc.Balanced && Math.Abs(bc.ResidualMmPerDay) > 1.0,
           "residual " + bc.ResidualMmPerDay.ToString("F2")
           + " mm/day at a bracket a hundredth of a degree wide");

        // ---- the import term, and the ITCZ it makes possible --------------
        var wp0 = WarmPool(24.0);
        var bwp0 = Moisture.Close(ref wp0, 31.0, 1.0, 5.0, 0.45, true);
        double q0 = WarmPool(24.0).SurfaceMixingRatio;
        double imp = Moisture.MoistureConvergence(q0, -2.0e-5, 1500.0, 29.0);
        Ok("convergence is an IMPORT and divergence an export", imp > 0.0
           && Moisture.MoistureConvergence(q0, 2.0e-5, 1500.0, 29.0) < 0.0,
           "div -2e-5 /s brings in "
           + (imp * 86400.0).ToString("F1") + " mm/day");
        var wp = WarmPool(24.0);
        var bwp = Moisture.Close(ref wp, 31.0, 1.0, 5.0, 0.45, true, 1500.0,
                                  imp);
        Ok("with the observed ITCZ convergence the warm pool moistens",
           bwp.DewPointC > bwp0.DewPointC + 3.0,
           "dew " + bwp0.DewPointC.ToString("F2") + " -> "
           + bwp.DewPointC.ToString("F2") + " C");
        Ok("to the observed warm-pool dew point and humidity",
           bwp.DewPointC > 24.0 && bwp.DewPointC < 26.5
           && bwp.NearSurfaceRh > 0.75 && bwp.NearSurfaceRh < 0.85,
           "dew " + bwp.DewPointC.ToString("F2") + " C, RH "
           + bwp.NearSurfaceRh.ToString("F3")
           + "; observed warm pool is about 25 C and 0.80");
        Ok("and it rains far more than it evaporates, which is what a rain"
           + " belt is", bwp.PrecipMmPerDay > 3.0 * bwp.EvaporationMmPerDay,
           "P " + bwp.PrecipMmPerDay.ToString("F1") + " vs E "
           + bwp.EvaporationMmPerDay.ToString("F1") + " mm/day");

        var sc2 = Sc(12.0);
        double qsc = Sc(12.0).SurfaceMixingRatio;
        double exp2 = Moisture.MoistureConvergence(qsc, 3.0e-6, 800.0, 15.0);
        var bsc2 = Moisture.Close(ref sc2, 16.0, 1.0, 8.0, 0.80, true, 1500.0,
                                   exp2);
        Ok("subtropical divergence pulls the Sc deck off saturation",
           bsc2.Balanced && bsc2.NearSurfaceRh > 0.80
           && bsc2.NearSurfaceRh < 0.96,
           "RH " + bsc2.NearSurfaceRh.ToString("F3")
           + " vs the observed 0.85-0.90 under marine Sc");

        // ---- no water, no source -----------------------------------------
        var des = Sounding.Airmass(40.0, 5.0, 0.0090, 3500.0, 3.0, 10.0, 300.0);
        var bd = Moisture.Close(ref des, 48.0, 0.0, 5.0, 0.05, false);
        Ok("with no open water and no rain the surface air is what subsided",
           bd.NearSurfaceRh < 0.15 && bd.EvaporationMmPerDay < 0.01,
           "RH " + bd.NearSurfaceRh.ToString("F3") + ", E "
           + bd.EvaporationMmPerDay.ToString("F3") + " mm/day");
        // AND A ZERO RESIDUAL IS NOT A BALANCE WHEN EVERY TERM IS ZERO. A
        // desert's budget closes at any dew point you like, because there is
        // nothing on either side of it, so the dew point is UNDETERMINED
        // rather than solved and the honest report is not balanced. Breaking
        // the bracket test on purpose showed nothing else catches this: the
        // residual tolerance passes it, because the residual really is zero.
        Ok("but a budget with nothing in it is undetermined, not balanced",
           !bd.Balanced && Math.Abs(bd.ResidualMmPerDay) < 0.01,
           "residual " + bd.ResidualMmPerDay.ToString("F4")
           + " mm/day and every term zero");

        // ---- land evaporation is supply-limited --------------------------
        double dry = Moisture.LandEvaporation(34.0, 30.0, 0.55, 4.0, 0.0);
        double wet = Moisture.LandEvaporation(34.0, 30.0, 0.55, 4.0, 50.0);
        double demand = WeatherField.OpenWaterEvaporation(34.0, 30.0, 0.55,
                                                           4.0);
        Ok("dry land cannot evaporate", dry == 0.0, "no rain, no supply");
        Ok("and a drenched surface evaporates at the demand, not above it",
           Math.Abs(wet - demand) < 1e-12,
           (wet * 86400.0).ToString("F2") + " mm/day, capped at the bulk flux");
        // The crossover is BELOW half a millimetre an hour, measured: a whole
        // millimetre an hour sustained is 24 mm a day, which already beats a
        // 10 mm/day evaporative demand. The first version of this check asked
        // about 1 mm/h and was simply asking the wrong question.
        double mid = Moisture.LandEvaporation(34.0, 30.0, 0.55, 4.0, 0.3);
        Ok("in between, only what soaked in is available",
           mid > 0.0 && mid < demand,
           (mid * 86400.0).ToString("F2") + " mm/day from 0.3 mm/h, against a "
           + (demand * 86400.0).ToString("F2") + " mm/day demand");
        double lots = Moisture.LandEvaporation(34.0, 30.0, 0.55, 4.0, 1.0);
        Ok("and a millimetre an hour is already more than the air can take",
           Math.Abs(lots - demand) < 1e-12,
           "24 mm/day of rain against a 10 mm/day demand");

        // ---- the surface fluxes ------------------------------------------
        double heat = Moisture.SensibleFluxK(29.0, 27.0, 7.0);
        double buoy = Moisture.BuoyancyFluxK(29.0, 27.0, 0.80, 7.0, 1.0);
        double moist = buoy - heat;
        Ok("over a tropical sea the heat and moisture parts of the buoyancy"
           + " flux are near parity",
           moist > heat / 3.0 && moist < heat * 3.0,
           "heat " + heat.ToString("F4") + ", moisture " + moist.ToString("F4")
           + " K m/s at a 2 K air-sea difference");
        double heat1 = Moisture.SensibleFluxK(28.0, 27.0, 7.0);
        double moist1 = Moisture.BuoyancyFluxK(28.0, 27.0, 0.80, 7.0, 1.0)
                        - heat1;
        Ok("and at the 1 K difference the tropics usually has, moisture leads",
           moist1 > heat1,
           "heat " + heat1.ToString("F4") + ", moisture "
           + moist1.ToString("F4") + " K m/s");
        // The Bowen ratio is the SAME fluxes weighted for enthalpy instead of
        // buoyancy, and comes out near 0.1 as measured - the two statements
        // coexist because 0.61*theta is 183 K and Lv/cp is 2500.
        double wq = moist / (0.61 * 300.15);
        double bowen = (heat * Const.Cpd) / (wq * Const.Lv);
        Ok("while the Bowen ratio over the same surface is about a tenth,"
           + " as measured", bowen > 0.05 && bowen < 0.25,
           "Bowen " + bowen.ToString("F3"));
        double wstar = Moisture.ConvectiveVelocity(buoy, 600.0, 27.0);
        Ok("w* over a tropical sea is about a metre a second",
           wstar > 0.5 && wstar < 1.5, wstar.ToString("F2") + " m/s");
        double wstarLand = Moisture.ConvectiveVelocity(0.15, 1500.0, 30.0);
        Ok("and two to three over a heated continent",
           wstarLand > 1.8 && wstarLand < 3.5,
           wstarLand.ToString("F2") + " m/s at 0.15 K m/s over 1500 m");

        double weWeak = Moisture.EntrainmentVelocity(0.03, 2.0);
        double weStrong = Moisture.EntrainmentVelocity(0.03, 12.0);
        Ok("a STRONGER lid is entrained more slowly", weStrong < weWeak,
           (weWeak * 1000.0).ToString("F2") + " vs "
           + (weStrong * 1000.0).ToString("F2") + " mm/s");
        Ok("and a marine boundary layer entrains a few mm/s",
           weStrong > 0.0003 && weStrong < 0.010,
           (weStrong * 1000.0).ToString("F2")
           + " mm/s; observed under marine Sc is 3 to 7");
        double weHot = Moisture.EntrainmentVelocity(0.15, 1.0);
        Ok("a heated continent entrains centimetres a second, which is a"
           + " boundary layer that climbs", weHot > 0.02,
           (weHot * 1000.0).ToString("F1") + " mm/s = "
           + (weHot * 3600.0).ToString("F0") + " m/h");

        // ---- the dew-point inversion round-trips -------------------------
        var rt = Trade(21.37);
        double back = Moisture.DewPointFromMixingRatio(rt.SurfaceMixingRatio,
                          rt.SurfacePressure);
        Ok("a mixing ratio converts back to the dew point it came from",
           Math.Abs(back - 21.37) < 0.01, back.ToString("F4") + " C");

        // ---- and the whole thing through WeatherField --------------------
        var wind = WindProfile.Default(8.0, 0.0);
        var syn = Synoptic.Earthlike();
        var open = WeatherField.At(Trade(14.0), wind, syn, 12.0, 0.4, 0.20,
                                    true, 1500.0);
        var closed = WeatherField.At(Trade(14.0), wind, syn, 12.0, 0.4, 0.20,
                                      true, 1500.0, 29.0, 1.0);
        Ok("WeatherField leaves the dew point alone when nothing says what is"
           + " under the point",
           Math.Abs(open.DewPointC - 14.0) < 1e-9 && !open.BudgetClosed,
           "dew " + open.DewPointC.ToString("F2") + " C, as built");
        Ok("and closes it when the water temperature is known",
           closed.BudgetClosed && closed.DewPointC > 20.0
           && closed.EvaporationMmPerDay > 1.0,
           "dew " + closed.DewPointC.ToString("F2") + " C, E "
           + closed.EvaporationMmPerDay.ToString("F2") + " mm/day");
        Ok("and the closed column rains while the dry one does not",
           closed.RainMmPerHour > open.RainMmPerHour,
           open.RainMmPerHour.ToString("F3") + " -> "
           + closed.RainMmPerHour.ToString("F3") + " mm/h");

        // ---- CAN A PLANET THIS SIZE HAVE A LOCAL HUMIDITY AT ALL? --------
        //
        // This is the honest answer to a gap this project listed twice as a
        // limitation - "one airmass for the whole planet". It turns out not to
        // be a limitation at 60 km.
        double qT = 0.018, ziT = 2000.0;
        double eT = WeatherField.OpenWaterEvaporation(29.0, 27.0, 0.80, 7.0);
        double tq = Moisture.MixingTime(qT, ziT, eT, 27.0);
        Ok("the surface needs about a week to set the humidity over it",
           tq / 86400.0 > 4.0 && tq / 86400.0 < 10.0,
           (tq / 86400.0).ToString("F2") + " days to replace what the"
           + " boundary layer holds");
        double locEarth = Moisture.LocalityNumber(qT, ziT, eT, 27.0,
                              Moisture.EarthRadiusM, 7.0);
        double locSe = Moisture.LocalityNumber(qT, ziT, eT, 27.0, 60000.0,
                                                7.0);
        Ok("EARTH sits right at the boundary where a local humidity means"
           + " something", locEarth > 0.5 && locEarth < 2.0,
           "locality " + locEarth.ToString("F3")
           + "; a climate zone is 3,340 km and the trades cross it in "
           + (Moisture.TransitTime(Moisture.EarthRadiusM, 7.0)
              / 86400.0).ToString("F1") + " days - which is WHY Earth has"
           + " climate zones to name");
        Ok("a 60 km planet is nowhere near it", locSe < 0.05,
           "locality " + locSe.ToString("F5") + ", "
           + (locEarth / locSe).ToString("F0")
           + " times less local than Earth - so one airmass for the whole"
           + " planet is what a planet that size HAS");
        Ok("and the locality scales with the planet, nothing else",
           Math.Abs(locEarth / locSe
                    - Moisture.EarthRadiusM / 60000.0) < 0.01,
           "the ratio is the radius ratio, "
           + (Moisture.EarthRadiusM / 60000.0).ToString("F1"));
        Ok("a faster wind makes a column LESS local, not more",
           Moisture.LocalityNumber(qT, ziT, eT, 27.0, 6.371e6, 20.0)
             < locEarth, "air that crosses a zone sooner has less time to"
             + " take on its character");

        Console.WriteLine();
        Console.WriteLine("  " + pass + " passed, " + fail + " failed");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
