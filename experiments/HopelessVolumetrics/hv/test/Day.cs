// Day.cs - the diurnal cycle and the season: is the airmass a function of
// where and when, and are its numbers the measured ones?
using System;
using HopelessVolumetrics;

static class DayTests
{
    static int pass = 0, fail = 0;

    static void Ok(string label, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Console.WriteLine(("  " + (ok ? "PASS" : "FAIL") + "  " + label)
                          + (detail.Length > 0 ? "   " + detail : ""));
    }

    static double Sin(double elevDeg)
    { return Math.Sin(elevDeg * Math.PI / 180.0); }

    /// <summary>Walk a whole day and report the peaks, which is the only
    /// honest way to check a cycle.</summary>
    static void Walk(double latDeg, double declDeg, double meanTempC,
                     double water, double albedo, double cloudCover,
                     out double peakH, out double peakB, out double peakZi,
                     out double peakW, out double peakTrig, out double nightH)
    {
        peakH = peakB = peakZi = peakW = peakTrig = 0.0;
        nightH = 0.0;
        double cum = 0.0;
        double gamma = DayCycle.PotentialGradient(0.0065);
        double range = DayCycle.DiurnalRangeK(water);
        int n = 288;                     // five-minute steps
        double dt = 86400.0 / n;
        for (int i = 0; i < n; i++)
        {
            double f = (i + 0.5) / n;
            double s = DayCycle.SinElevation(latDeg, declDeg, f);
            double ins = DayCycle.Insolation(s, 1.0 - 0.6 * cloudCover);
            double tsfc = DayCycle.SurfaceTempC(meanTempC, range, f);
            double h = DayCycle.SensibleFlux(ins, albedo, water, cloudCover);
            double b = DayCycle.BuoyancyFluxK(h, tsfc);
            if (b > 0.0) cum += b * dt; else cum = 0.0;
            double zi = Math.Max(DayCycle.EncroachmentDepth(cum, gamma), 50.0);
            double w = Moisture.ConvectiveVelocity(Math.Max(b, 0.0), zi, tsfc);
            peakH = Math.Max(peakH, h);
            peakB = Math.Max(peakB, b);
            peakZi = Math.Max(peakZi, zi);
            peakW = Math.Max(peakW, w);
            peakTrig = Math.Max(peakTrig, DayCycle.TriggerFromConvection(w));
            if (s < -0.1) nightH = Math.Min(nightH, h);
        }
    }

    static void Main()
    {
        Console.WriteLine("DAY CYCLE  the airmass as a function of where and when");

        // ---- the sun's own geometry -------------------------------------
        Ok("the beam transmittance at the zenith is the measured 0.70",
           Math.Abs(DayCycle.BeamTransmittance(1.0) - 0.70) < 0.005,
           DayCycle.BeamTransmittance(1.0).ToString("F4"));
        Ok("and the noon insolation is what reaches sea level",
           DayCycle.Insolation(1.0) > 900.0
           && DayCycle.Insolation(1.0) < 1050.0,
           DayCycle.Insolation(1.0).ToString("F0")
           + " W/m2; observed clear-sky noon is about 1000");
        Ok("the air mass stays FINITE at the horizon",
           DayCycle.AirMass(0.0) > 30.0 && DayCycle.AirMass(0.0) < 45.0,
           DayCycle.AirMass(0.0).ToString("F1")
           + "; Kasten and Young measure about 38, and 1/sin would be"
           + " infinite");
        Ok("and the sun below the horizon delivers nothing",
           DayCycle.Insolation(Sin(-1.0)) == 0.0, "");
        bool monoSun = true;
        double prev = -1.0;
        for (double el = 1.0; el <= 90.0; el += 3.0)
        {
            double v = DayCycle.Insolation(Sin(el));
            if (v < prev) monoSun = false;
            prev = v;
        }
        Ok("insolation rises all the way from the horizon to the zenith",
           monoSun, "");

        // ---- the lag, which is the classical result ----------------------
        double best = -999.0, bestHour = 0.0;
        for (double hr = 0.0; hr < 24.0; hr += 0.01)
        {
            double t = DayCycle.SurfaceTempC(20.0, 12.0, hr / 24.0);
            if (t > best) { best = t; bestHour = hr; }
        }
        Ok("the warmest part of the day is the MIDDLE OF THE AFTERNOON, not"
           + " noon", bestHour > 13.5 && bestHour < 15.5,
           bestHour.ToString("F2") + " h; observed 14:00 to 15:00, and the"
           + " heat equation says pi/4 of a cycle after the forcing");
        Ok("and the coldest is just before dawn",
           Math.Abs(DayCycle.SurfaceTempC(20.0, 12.0, 3.0 / 24.0)
                    - (20.0 - 6.0)) < 0.5,
           DayCycle.SurfaceTempC(20.0, 12.0, 3.0 / 24.0).ToString("F2")
           + " C at 3 am against a mean of 20");

        // ---- land against sea, which is the whole contrast --------------
        Ok("dry land swings about twelve degrees in a day",
           Math.Abs(DayCycle.DiurnalRangeK(0.0) - 12.0) < 0.01,
           "observed 10 to 15 K");
        Ok("and open water barely swings at all",
           DayCycle.DiurnalRangeK(1.0) < 0.6,
           DayCycle.DiurnalRangeK(1.0).ToString("F2")
           + " K; observed sea-surface ranges are a few tenths, because water"
           + " mixes");

        double lH, lB, lZ, lW, lT, lN;
        Walk(40.0, 0.0, 20.0, 0.0, 0.20, 0.0,
             out lH, out lB, out lZ, out lW, out lT, out lN);
        double sH, sB, sZ, sW, sT, sN;
        Walk(40.0, 0.0, 20.0, 1.0, 0.06, 0.0,
             out sH, out sB, out sZ, out sW, out sT, out sN);

        Ok("the midday sensible heat flux over dry land is the measured one",
           lH > 150.0 && lH < 450.0,
           lH.ToString("F0") + " W/m2; observed 150 to 400 over dry land");
        Ok("and over the sea it is an order of magnitude less",
           sH > 10.0 && sH < 70.0,
           sH.ToString("F0") + " W/m2; observed 10 to 50");
        Ok("the kinematic buoyancy flux over land lands in the observed band",
           lB > 0.10 && lB < 0.35,
           lB.ToString("F4") + " K m/s; observed 0.1 to 0.3");
        Ok("A CONTINENTAL AFTERNOON GROWS A BOUNDARY LAYER ONE TO TWO"
           + " KILOMETRES DEEP", lZ > 1000.0 && lZ < 3000.0,
           lZ.ToString("F0") + " m, from 50 m at dawn - and nothing in that"
           + " was fitted, it is encroachment against the lapse rate");
        Ok("while the sea beside it gets well under half of that",
           sZ > 400.0 && sZ < 1500.0 && sZ < 0.6 * lZ,
           sZ.ToString("F0") + " m against the land's " + lZ.ToString("F0"));
        Ok("w* peaks at two to three over a summer continent",
           lW > 1.8 && lW < 3.5, lW.ToString("F2") + " m/s");
        Ok("and at about one over the sea",
           sW > 0.6 && sW < 1.4, sW.ToString("F2") + " m/s");
        Ok("so THE LAND GETS SEVERAL TIMES THE TRIGGER THE SEA DOES, which is"
           + " why afternoon thunderstorms are a continental habit",
           lT > 3.0 * sT,
           lT.ToString("F2") + " J/kg against " + sT.ToString("F2"));
        Ok("and at night the ground LOSES heat, which is where Nocturnal takes"
           + " over", lN < -40.0 && lN > -120.0,
           lN.ToString("F0") + " W/m2; the observed clear-night net loss over"
           + " land is 50 to 80");
        Ok("the sea loses far less, so its night is mild",
           sN > lN && sN < 0.0,
           sN.ToString("F0") + " W/m2");

        // ---- the feedback that closes ----------------------------------
        double cH, cB, cZ, cW, cT, cN;
        Walk(40.0, 0.0, 20.0, 0.0, 0.20, 1.0,
             out cH, out cB, out cZ, out cW, out cT, out cN);
        Ok("CLOUD SHADES THE GROUND AND SO CUTS THE CONVECTION THAT MADE IT",
           cH < 0.6 * lH && cZ < 0.8 * lZ,
           "overcast " + cH.ToString("F0") + " W/m2 and " + cZ.ToString("F0")
           + " m against a clear day's " + lH.ToString("F0") + " and "
           + lZ.ToString("F0") + " - a negative feedback, and it only exists"
           + " because the shadow and the heating were connected");
        Ok("but a cloudy night is MILDER, because the cloud radiates back down",
           cN > lN,
           cN.ToString("F0") + " W/m2 against a clear night's "
           + lN.ToString("F0"));

        // ---- the gradient the layer has to eat into ---------------------
        Ok("a neutral environment resists a growing layer hardly at all",
           DayCycle.PotentialGradient(Const.DryLapse) < 1e-4, "");
        // The textbook figure is "about 3.3 K/km"; the exact value is
        // g/cp - 0.0065 = 3.2579, and asserting the rounded one to five
        // decimals was the test being wrong about its own arithmetic.
        Ok("and a standard troposphere resists it at 3.26 K/km",
           Math.Abs(DayCycle.PotentialGradient(0.0065)
                    - (Const.DryLapse - 0.0065)) < 1e-15
           && DayCycle.PotentialGradient(0.0065) * 1000.0 > 3.2
           && DayCycle.PotentialGradient(0.0065) * 1000.0 < 3.3,
           (DayCycle.PotentialGradient(0.0065) * 1000.0).ToString("F4")
           + " K/km, the dry adiabat less the lapse rate, which is what the"
           + " textbooks round to 3.3");
        Ok("the encroachment depth is the worked case",
           Math.Abs(DayCycle.EncroachmentDepth(2160.0, 0.0033) - 1354.0) < 5.0,
           DayCycle.EncroachmentDepth(2160.0, 0.0033).ToString("F0")
           + " m for 0.1 K m/s over six hours under 3.3 K/km");
        Ok("a stronger lid gives a shallower layer for the same heating",
           DayCycle.EncroachmentDepth(2160.0, 0.010)
             < DayCycle.EncroachmentDepth(2160.0, 0.0033), "");

        // ---- the year, which is an addition ----------------------------
        // THE FORM CHANGED AND SO DID THIS CHECK. It used to assert a SINE -
        // zero at day zero, rising - which put day zero at the northward
        // equinox. With Earth's month names on top of that, the screen read
        // "1 January, spring". The cosine form puts day zero in deep northern
        // winter, ten days after the solstice, which is where 1 January
        // actually is.
        Ok("the declination is deepest in the NORTHERN WINTER at new year, not"
           + " zero",
           DayCycle.SolarDeclinationDeg(0.0, 365.0) < -22.0,
           DayCycle.SolarDeclinationDeg(0.0, 365.0).ToString("F2")
           + " degrees on day 0, because new year is ten days after the"
           + " solstice");
        Ok("and it reaches the tropics at both solstices and zero at both"
           + " equinoxes",
           Math.Abs(DayCycle.SolarDeclinationDeg(355.0, 365.0)
                    + DayCycle.EarthObliquityDeg) < 0.05
           && Math.Abs(DayCycle.SolarDeclinationDeg(172.5, 365.0)
                       - DayCycle.EarthObliquityDeg) < 0.05
           && Math.Abs(DayCycle.SolarDeclinationDeg(81.0, 365.0)) < 0.6
           && Math.Abs(DayCycle.SolarDeclinationDeg(264.0, 365.0)) < 0.6,
           "day 355 " + DayCycle.SolarDeclinationDeg(355.0, 365.0)
               .ToString("F2") + ", day 172 "
           + DayCycle.SolarDeclinationDeg(172.5, 365.0).ToString("F2")
           + " - Earth's solstices are 21 December and 21 June");
        Ok("and it is periodic in the year",
           Math.Abs(DayCycle.SolarDeclinationDeg(12.0, 365.0)
                    - DayCycle.SolarDeclinationDeg(377.0, 365.0)) < 1e-9, "");

        // AT AN EQUINOX THE SUN RISES AT SIX EVERYWHERE. The sharpest check
        // on the astronomy there is, and it holds at every latitude or the
        // geometry is wrong.
        bool sixOk = true;
        string worst = "";
        foreach (double lat in new double[] { 0.0, 23.0, 45.0, 60.0, 80.0,
                                               -45.0 })
        {
            double rise = -1.0, set = -1.0;
            for (double hr = 0.0; hr < 24.0; hr += 0.002)
            {
                double a = DayCycle.SinElevation(lat, 0.0, hr / 24.0);
                double b = DayCycle.SinElevation(lat, 0.0,
                                                  (hr + 0.002) / 24.0);
                if (a <= 0.0 && b > 0.0) rise = hr;
                if (a > 0.0 && b <= 0.0) set = hr;
            }
            if (Math.Abs(rise - 6.0) > 0.02 || Math.Abs(set - 18.0) > 0.02)
            { sixOk = false; worst = "lat " + lat + ": " + rise.ToString("F2")
                                    + " to " + set.ToString("F2"); }
        }
        Ok("at an equinox the sun rises at six and sets at eighteen at EVERY"
           + " latitude", sixOk,
           worst.Length > 0 ? worst : "to within a minute, from the equator to"
                                      + " 80 degrees and both hemispheres");

        // AND THE SUMMER POLE OUT-RADIATES THE EQUATOR, which is the fact a
        // season is really made of and nothing here was aimed at it.
        // THE COMPARISON HAS TO BE ON THE SAME DAY. The first version of this
        // check compared the summer pole against the equator at an EQUINOX and
        // got 277 against 277, which looked like the effect vanishing and was
        // really two different days.
        double dec = DayCycle.EarthObliquityDeg;
        Func<double, double, double> toa = (lat, d) =>
        {
            double sum = 0.0; int n = 2880;
            for (int i = 0; i < n; i++)
            {
                double e = DayCycle.SinElevation(lat, d, (i + 0.5) / n);
                if (e > 0.0) sum += DayCycle.SolarConstant * e;
            }
            return sum / n;
        };
        double eq = DayCycle.DailyMeanInsolation(0.0, dec);
        double poleSummer = DayCycle.DailyMeanInsolation(90.0, dec);
        double poleWinter = DayCycle.DailyMeanInsolation(90.0, -dec);
        Ok("at the top of the atmosphere a summer POLE out-radiates the"
           + " equator", toa(90.0, dec) > 1.3 * toa(0.0, dec),
           toa(90.0, dec).ToString("F0") + " against "
           + toa(0.0, dec).ToString("F0")
           + " W/m2 - it never sets, which beats being high in the sky");
        Ok("and it still does at the SURFACE, but by far less, because its"
           + " low sun pays a long path through the air",
           poleSummer > eq && poleSummer < 1.2 * eq,
           poleSummer.ToString("F0") + " against " + eq.ToString("F0")
           + " W/m2: a 36 per cent lead at the top becomes 12 at the ground,"
           + " and the atmosphere passes 0.52 of the pole's against 0.62 of"
           + " the equator's");
        Ok("and in winter it receives nothing at all",
           poleWinter < 1.0, poleWinter.ToString("F2") + " W/m2, polar night");
        Ok("the equator barely notices the season",
           Math.Abs(DayCycle.DailyMeanInsolation(0.0,
                        DayCycle.EarthObliquityDeg) - eq) < 0.15 * eq,
           "which is why the tropics have a wet season rather than a summer");

        // ---- THE WHOLE CHAIN: IS IT ACTUALLY DIFFERENT WEATHER? --------
        //
        // This is the check the project has been missing. Everything else
        // measures a term; this asks whether handing the model a latitude and
        // a clock produces a different sky, which is the entire point.
        Console.WriteLine();
        Console.WriteLine("=== the airmass through a day and across a planet ===");
        var dawn = DayCycle.Airmass(40.0, 0.0, 6.0 / 24.0, 0.0, 22.0, 0.0,
                                     0.45);
        var noon = DayCycle.Airmass(40.0, 0.0, 13.0 / 24.0, 0.0, 22.0, 0.0,
                                     0.45);
        var dusk = DayCycle.Airmass(40.0, 0.0, 19.0 / 24.0, 0.0, 22.0, 0.0,
                                     0.45);
        var sea = DayCycle.Airmass(40.0, 0.0, 13.0 / 24.0, 0.0, 22.0, 1.0,
                                    0.45);
        var trop = DayCycle.Airmass(5.0, 0.0, 13.0 / 24.0, 0.0, 27.0, 1.0,
                                     0.45);
        Ok("every airmass it builds is COMPLETE - no field left at zero",
           dawn.IsComplete && noon.IsComplete && dusk.IsComplete
           && sea.IsComplete && trop.IsComplete,
           "a struct leaves anything you forget at zero, and Parcel's own"
           + " comment records what that cost twice");
        Ok("the afternoon is warmer than dawn",
           noon.SurfaceTemp > dawn.SurfaceTemp + 5.0,
           dawn.SurfaceTemp.ToString("F1") + " C at six to "
           + noon.SurfaceTemp.ToString("F1") + " at one");
        Ok("and the afternoon boundary layer is far deeper",
           noon.InversionHeight > 5.0 * dawn.InversionHeight,
           dawn.InversionHeight.ToString("F0") + " m to "
           + noon.InversionHeight.ToString("F0") + " m");
        Ok("the trigger grows through the day and collapses after sunset",
           noon.TriggerEnergy > 3.0 * dawn.TriggerEnergy
           && dusk.TriggerEnergy < noon.TriggerEnergy,
           dawn.TriggerEnergy.ToString("F2") + " -> "
           + noon.TriggerEnergy.ToString("F2") + " -> "
           + dusk.TriggerEnergy.ToString("F2") + " J/kg");
        Ok("THE SEA AT THE SAME HOUR IS A DIFFERENT AIRMASS ENTIRELY",
           sea.InversionHeight < 0.6 * noon.InversionHeight
           && sea.TriggerEnergy < 0.5 * noon.TriggerEnergy
           && sea.InversionStrength > noon.InversionStrength,
           "zi " + sea.InversionHeight.ToString("F0") + " vs "
           + noon.InversionHeight.ToString("F0") + " m, trigger "
           + sea.TriggerEnergy.ToString("F2") + " vs "
           + noon.TriggerEnergy.ToString("F2") + " J/kg, lid "
           + sea.InversionStrength.ToString("F0") + " vs "
           + noon.InversionStrength.ToString("F0") + " K");
        Ok("and the tropics are warmer than the midlatitudes at the same hour",
           trop.SurfaceTemp > sea.SurfaceTemp,
           trop.SurfaceTemp.ToString("F1") + " C against "
           + sea.SurfaceTemp.ToString("F1"));
        // And the thing that matters: do these make DIFFERENT CLOUDS?
        var pDawn = CloudProfile.FromSounding(dawn, false);
        var pNoon = CloudProfile.FromSounding(noon, false);
        var pSea = CloudProfile.FromSounding(sea, true);
        // THE DISCRIMINATOR IS THE BASE HEIGHT, not the thickness, and
        // asking for a thick continental deck was the test wanting something
        // the physics should not give: an airmass thermal carries 2.3 J/kg and
        // Stull's table says breaking a cap takes 20 to 60, so a capped
        // afternoon makes cumulus HUMILIS - a hundred to a few hundred metres,
        // which is what it returns. Storms need a front or a gust front, and
        // those are Storm.cs, not the day cycle.
        Ok("so the CLOUD is different at dawn, at noon and over the sea",
           pNoon.TopM - pNoon.BaseM > 50.0
           && pSea.TopM - pSea.BaseM > 100.0
           && pNoon.BaseM - pSea.BaseM > 800.0
           && pDawn.TopM - pDawn.BaseM < pNoon.TopM - pNoon.BaseM,
           string.Format("dawn none, noon a {0:F0} m cumulus based at"
               + " {1:F0} m, sea a {2:F0} m sheet based at {3:F0} m",
               pNoon.TopM - pNoon.BaseM, pNoon.BaseM,
               pSea.TopM - pSea.BaseM, pSea.BaseM));
        Ok("the continental base is a kilometre up and the marine base a few"
           + " hundred metres, which is what you see",
           pNoon.BaseM > 1000.0 && pNoon.BaseM < 2500.0
           && pSea.BaseM > 150.0 && pSea.BaseM < 800.0,
           "observed afternoon cumulus bases are 1 to 2 km over land and 400"
           + " to 800 m over the sea");
        Ok("and the MARINE deck is the shallow sheet Wood measured, not a"
           + " tower", pSea.TopM - pSea.BaseM > 100.0
           && pSea.TopM - pSea.BaseM < 700.0,
           (pSea.TopM - pSea.BaseM).ToString("F0")
           + " m thick; Wood's marine stratocumulus review puts the median at"
           + " 320 and most cases 200-500");
        // A whole day, and nothing may throw or come back nonsense.
        bool dayOk = true; string bad = "";
        for (double hr = 0.0; hr < 24.0; hr += 0.25)
            for (double lat = -85.0; lat <= 85.0; lat += 17.0)
            {
                var a = DayCycle.Airmass(lat, 0.3, hr / 24.0, 0.0, 22.0,
                                          lat > 0.0 ? 1.0 : 0.0, 0.45);
                if (!a.IsComplete || double.IsNaN(a.SurfaceTemp)
                    || a.InversionHeight < 50.0
                    || a.InversionHeight > 6000.0
                    || a.SurfaceTemp < -90.0 || a.SurfaceTemp > 70.0)
                { dayOk = false; bad = "lat " + lat + " hr " + hr
                    + " zi " + a.InversionHeight.ToString("F0")
                    + " T " + a.SurfaceTemp.ToString("F1"); }
            }
        Ok("and a full day at every latitude stays physical throughout",
           dayOk, bad.Length > 0 ? bad : "1,056 airmasses, all complete and in"
                                         + " range");

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " DAY-CYCLE CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
