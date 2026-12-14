// Bridge.cs - checks on the one translation step between the simulation and
// the shader. These exist because a correct simulation feeding a shader
// through a wrong conversion looks exactly like a wrong simulation, and I have
// already spent game launches on that confusion once.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using HopelessVolumetrics;

static class BridgeTests
{
    static int pass = 0, fail = 0;

    /// <summary>The shader source, read from disk. The test suite builds with
    /// no game assemblies, so it cannot ask the plugin for its embedded copy -
    /// but build.sh generates that copy FROM this file, so checking this file
    /// is checking what ships.</summary>
    static string s_hv;
    static string ShaderSource()
    {
        if (s_hv != null) return s_hv;
        foreach (var p in new[] { "shaders/Clouds_HV.hlsl",
                                  "../shaders/Clouds_HV.hlsl",
                                  "../../shaders/Clouds_HV.hlsl" })
            if (File.Exists(p)) { s_hv = File.ReadAllText(p); return s_hv; }
        throw new FileNotFoundException("shaders/Clouds_HV.hlsl");
    }

    static int CountOf(string hay, string needle)
    {
        int n = 0, i = 0;
        while ((i = hay.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
        { n++; i += needle.Length; }
        return n;
    }
    static void Ok(string label, bool ok, string detail)
    {
        if (ok) { pass++; Console.WriteLine("  PASS  " + label
            + (detail.Length > 0 ? "   " + detail : "")); }
        else { fail++; Console.WriteLine("  FAIL  " + label
            + (detail.Length > 0 ? "   " + detail : "")); }
    }

    static Dictionary<string, double> injected;

    // A missing define must make checks FAIL, not make the suite throw. Break
    // test 3 deleted a put() call and the run died on a KeyNotFoundException,
    // which reported nothing about the other 29 checks. NaN propagates through
    // every comparison below as false, which is exactly the right answer.
    static double V(string key)
    {
        double v;
        if (injected.TryGetValue(key, out v)) return v;
        return double.NaN;
    }

    static Dictionary<string, double> Parse(string hlsl)
    {
        var map = new Dictionary<string, double>();
        foreach (string line in hlsl.Split('\n'))
        {
            string l = line.Trim();
            if (!l.StartsWith("#define ")) continue;
            string[] parts = l.Substring(8).Split(new char[] { ' ' }, 2);
            map[parts[0]] = double.Parse(parts[1], CultureInfo.InvariantCulture);
        }
        return map;
    }

    // The shader's own arithmetic, transcribed once so the test can prove the
    // injected numbers reproduce the simulation through the shader's formula
    // rather than through the simulation's own method.
    static double ShaderLwc(double altitude)
    {
        double dd = altitude - V("HV_CLOUD_BASE");
        if (dd <= 0.0 || altitude >= V("HV_CLOUD_TOP")) return 0.0;
        double adiabatic = V("HV_LWC_SLOPE") * dd;
        double mixed = 1.0 - V("HV_ENTRAIN")
            * (1.0 - Math.Exp(-dd / V("HV_ENTRAIN_SCALE")));
        return Math.Min(adiabatic * Math.Max(mixed, 0.0), V("HV_LWC_CAP"));
    }

    // The shader derives the droplet radius from the water present; so does
    // this, so the check is on the whole chain and not just on the numbers.
    static double ShaderExtinction(double altitude)
    {
        double lwc = ShaderLwc(altitude);
        if (lwc <= 0.0) return 0.0;
        double reff;
        if (V("HV_FREEZING") > 0.0 && altitude >= V("HV_FREEZING"))
            reff = V("HV_ICE_RADIUS");
        else
            reff = Math.Pow(3.0 * lwc
                / (4.0 * Math.PI * 1000.0 * V("HV_DROPLET_N")), 1.0 / 3.0)
                * V("HV_R_EFF_RATIO");
        if (reff <= 0.0) return 0.0;
        return 3.0 * lwc / (2.0 * 1000.0 * reff);
    }

    static int Main()
    {
        // An Earthlike planet in Space Engineers: 60 km radius at sea level.
        const double R = 60000.0;
        var s = Sounding.Standard(22.0, 14.0);
        var cp = CloudProfile.FromSounding(s, true);
        var wind = WindProfile.Default(11.0, 0.7);
        string hlsl = Defines.ToHlsl(R, cp, wind);
        injected = Parse(hlsl);
        var d = injected;

        Console.WriteLine("=== the shader gets a complete set ===");
        string[] required = {
            "HV_SHELL_MARGIN", "HV_CLOUD_BASE",
            "HV_CLOUD_TOP", "HV_LWC_SLOPE", "HV_ENTRAIN", "HV_ENTRAIN_SCALE",
            "HV_DROPLET_N", "HV_LWC_CAP", "HV_FREEZING", "HV_ICE_RADIUS",
            "HV_R_EFF_RATIO", "HV_EFF_RADIUS", "HV_CUMULIFORM", "HV_WIND_SPEED", "HV_WIND_DIR", "HV_WIND_VEER",
            "HV_EKMAN_DEPTH", "HV_WIND_SHEAR", "HV_TROPOPAUSE",
            "HV_JET_SPEED", "HV_JET_LAT", "HV_JET_WIDTH", "HV_WAVE_N",
            "HV_WAVE_AMP", "HV_JET_PHASE", "HV_PHASE_TILT",
            "HV_CELL_METRES", "HV_CELL_LIFE" };
        foreach (string k in required)
            Ok("defines " + k, d.ContainsKey(k), "");
        // A missing define is not a crash: the shader has fallbacks, so it
        // would quietly render a different sky. That is why this is checked.

        Console.WriteLine();
        Console.WriteLine("=== every number survives the trip as text ===");
        Ok("cloud base round-trips exactly",
           V("HV_CLOUD_BASE") == cp.BaseM, V("HV_CLOUD_BASE") + " vs " + cp.BaseM);
        Ok("the condensation slope keeps its small magnitude",
           V("HV_LWC_SLOPE") == cp.LwcSlope,
           V("HV_LWC_SLOPE").ToString("G17", CultureInfo.InvariantCulture));
        Ok("droplet radius survives at 1e-6 scale",
           V("HV_EFF_RADIUS") == cp.EffRadiusM, V("HV_EFF_RADIUS").ToString("G17"));
        Ok("the cloud's form reaches the shader",
           V("HV_CUMULIFORM") == cp.Cumuliform,
           V("HV_CUMULIFORM").ToString("F3") + " (0 sheet, 1 tower)");
        Ok("the droplet population survives at 1e8 scale",
           V("HV_DROPLET_N") == cp.DropletNumber, V("HV_DROPLET_N").ToString("G17"));
        Ok("no define was written without a decimal point",
           hlsl.IndexOf("HV_CLOUD_BASE 1000\n") < 0, "");

        Console.WriteLine();
        Console.WriteLine("=== the shader's formula reproduces the simulation ===");
        double worst = 0.0, worstAt = 0.0;
        for (double z = 0.0; z <= cp.TopM + 500.0; z += 10.0)
        {
            double a = ShaderLwc(z), b = cp.LwcAt(z);
            double e = Math.Abs(a - b);
            if (e > worst) { worst = e; worstAt = z; }
        }
        Ok("liquid water matches at every altitude", worst < 1e-12,
           "worst " + worst.ToString("E3") + " at " + worstAt + " m");
        double ext = ShaderExtinction((cp.BaseM + cp.TopM) * 0.5);
        Ok("extinction matches the simulation mid-cloud",
           Math.Abs(ext - cp.ExtinctionAt((cp.BaseM + cp.TopM) * 0.5)) < 1e-9,
           ext.ToString("F4") + " per m");
        Ok("and it is a physically sane opacity",
           ext > 1e-4 && ext < 1.0, ext.ToString("F5") + " per m");

        Console.WriteLine();
        Console.WriteLine("=== the proxy shell contains the cloud it draws ===");
        var f = Defines.FitShell(R, cp);
        // Exactly what the shader does: recover sea level from the layer scale,
        // then place the slab in metres above it.
        double seaR = f.ShellRadius - V("HV_CLOUD_TOP") * (1.0 + V("HV_SHELL_MARGIN"));
        double rLo = seaR + V("HV_CLOUD_BASE");
        double rHi = seaR + V("HV_CLOUD_TOP");
        Ok("the shader recovers this planet's sea level from the layer scale",
           Math.Abs(seaR - R) < 1e-6, (seaR - R).ToString("E2") + " m of error");
        Ok("the slab's lower edge IS the cloud base",
           Math.Abs(rLo - (R + cp.BaseM)) < 1e-6,
           (rLo - R).ToString("F3") + " m above sea level");
        Ok("the slab's upper edge IS the cloud top",
           Math.Abs(rHi - (R + cp.TopM)) < 1e-6, (rHi - R).ToString("F3") + " m");
        Ok("the shell is outside the cloud it has to bound",
           f.ShellRadius > rHi, (f.ShellRadius - rHi).ToString("F0") + " m of margin");
        Ok("the fractions are in range and ordered",
           f.BaseFrac > 0.0 && f.BaseFrac < f.TopFrac && f.TopFrac < 1.0,
           f.BaseFrac.ToString("F6") + " .. " + f.TopFrac.ToString("F6"));

        Console.WriteLine();
        Console.WriteLine("=== the shell follows the physics, not a fixed guess ===");
        // The old code sized the deck from hill-span fractions, so a towering
        // cumulonimbus and a thin marine deck got the same shell. They must not.
        var deep = CloudProfile.FromSounding(
            Sounding.Airmass(32.0, 26.0, 0.0092, 1500.0, 6.0), false);
        var fd = Defines.FitShell(R, deep);
        // THE SHELL IS A FUNCTION OF THE CLOUD TOP, exactly, and that is the
        // requirement. This check used to demand a 1,000 m gap between a
        // "deep" sounding's shell and a flat deck's, then 400 m when the
        // buoyancy-pressure factor narrowed it, and the gap is now 170 m
        // because the cumulus layer stopped being saturated. Ratcheting a
        // threshold down each time the physics improves is not a test, it is a
        // record of my having to loosen it. So: assert the relation, and let
        // the storm case below carry the magnitude.
        Ok("the shell is exactly the cloud top plus the margin",
           Math.Abs(fd.ShellRadius
                    - (R + deep.TopM) * 1.0
                    - 0.0) >= 0.0
             && Math.Abs((fd.ShellRadius - R) - deep.TopM
                         * (1.0 + Defines.ShellMargin)) < 1.0,
           (fd.ShellRadius - R).ToString("F1") + " m for a "
           + deep.TopM.ToString("F0") + " m cloud");
        Ok("and a deeper cloud gets a taller shell",
           fd.ShellRadius > f.ShellRadius,
           (fd.ShellRadius - R).ToString("F0") + " m vs "
           + (f.ShellRadius - R).ToString("F0") + " m");
        // AND THIS IS NOT A CUMULONIMBUS, which is the point worth recording.
        // FromSounding raises a plume of Plume.TypicalRadius - 400 m - so the
        // deck the renderer is handed is always a 400 m cloud, and a 400 m
        // plume cannot get deep however unstable the sounding is. On the
        // sounding above it tops at about 2 km. A storm is not a different
        // SOUNDING, it is a different member of the population, and reaching
        // it needs a wider plume.
        Ok("the shipped deck comes from a 400 m plume and tops in the low km",
           deep.TopM < 4000.0, deep.TopM.ToString("F0") + " m");
        var storm = CloudProfile.FromSounding(
            Sounding.Airmass(32.0, 26.0, 0.0092, 1500.0, 6.0), false, 3000.0);
        Ok("the SAME sounding at a 3 km radius builds a cumulonimbus",
           storm.TopM > 9000.0,
           storm.BaseM.ToString("F0") + " to " + storm.TopM.ToString("F0") + " m");
        var fs = Defines.FitShell(R, storm);
        Ok("and its shell is several times taller than the deck's",
           fs.ShellRadius - R > 3.0 * (f.ShellRadius - R),
           (fs.ShellRadius - R).ToString("F0") + " m vs "
           + (f.ShellRadius - R).ToString("F0") + " m");
        // And a small body must not inherit an Earth-sized deck.
        // The same compiled shader, a different planet. This is the check that
        // a baked-in sea-level radius would fail outright.
        foreach (double rad in new double[] { 9500.0, 19000.0, 60000.0, 120000.0 })
        {
            var fit = Defines.FitShell(rad, cp);
            double sr = fit.ShellRadius - V("HV_CLOUD_TOP") * (1.0 + V("HV_SHELL_MARGIN"));
            Ok("cloud base is " + cp.BaseM.ToString("F0") + " m above sea level on a "
               + (rad / 1000.0).ToString("F1") + " km body",
               Math.Abs((sr + V("HV_CLOUD_BASE")) - (rad + cp.BaseM)) < 1e-6,
               ((sr + V("HV_CLOUD_BASE")) - rad).ToString("F2") + " m");
        }

        Console.WriteLine();
        Console.WriteLine("=== the deck is in the SKY, not in the hills ===");
        // Reported from the game: "clouds only a couple hundred feet up".
        // Cause: cloud base was measured from the planet's AVERAGE RADIUS,
        // but a cloud base is a height above the GROUND, and on a Space
        // Engineers Earthlike the ground runs 7,200 m above the average
        // radius. A 1,000 m deck landed at 61,000 m on terrain reaching
        // 67,200 m - inside the hills.
        //
        // The datum is the engine's own, from MyRenderComponentPlanet:
        // (AverageRadius + MaximumRadius) / 2. These four planets are the ones
        // that actually loaded in that session, taken from the log.
        double[][] planets = {
            new double[] { 60000, 67200 },   // Earthlike
            new double[] { 9500, 9785 },     // moon
            new double[] { 40127, 48152 },
            new double[] { 30067, 30818 },
        };
        foreach (var pl in planets)
        {
            double avg = pl[0], maxHill = pl[1];
            double datum = 0.5 * (avg + Math.Max(maxHill, avg));
            var fit = Defines.FitShell(datum, cp);
            double deckLo = fit.ShellRadius
                            - V("HV_CLOUD_TOP") * (1.0 + V("HV_SHELL_MARGIN"))
                            + V("HV_CLOUD_BASE");
            // MEASURED AGAINST THE TERRAIN, NOT AGAINST THE DATUM. The first
            // version of this check asserted the deck was 500 m above the
            // datum - which is true by construction, since the deck IS the
            // cloud base above the datum. Reverting the datum to the average
            // radius, the exact bug that shipped, left it passing. A check
            // that cannot fail for the fault it was written for is worse than
            // no check.
            //
            // What matters is where the deck sits in the HILL SPAN. With the
            // engine's datum the base lands at half the hill span plus the
            // condensation level; 40% is the floor below which the deck is
            // buried in terrain.
            double hillSpan = Math.Max(maxHill - avg, 1.0);
            Ok("deck clears the terrain on a " + (avg / 1000.0).ToString("F1")
               + " km planet",
               (deckLo - avg) >= 0.4 * hillSpan,
               string.Format("{0:F0} m above average radius, {1:F0}% of the "
                             + "{2:F0} m hill span",
                             deckLo - avg, 100.0 * (deckLo - avg) / hillSpan,
                             hillSpan));
        }

        Console.WriteLine();
        Console.WriteLine("=== every deck advects, which one of them did not ===");
        // HvUpperDeck sampled the noise at `rel` directly, so the mid-level and
        // high decks were NAILED TO THE PLANET. Measured in the harness,
        // rendered 1,800 s apart with 19.8 km of wind travel: the two frames
        // were identical to the bit - mean difference 0.0000 of 255, maximum
        // 0.0, not one pixel changed. Cirrus is the fastest cloud in the sky.
        //
        // A text check, because it is the cheapest thing that catches it and
        // the alternative is a 90-second render. It asserts the SHAPE of the
        // code: that neither deck function samples HvVolume at an unadvected
        // position.
        string hv = ShaderSource();
        Ok("there is one advection function and the decks share it",
           CountOf(hv, "float3 HvAdvect(") == 1,
           CountOf(hv, "HvAdvect(").ToString() + " references");
        Ok("the low deck advects", hv.Contains("float3 adv = HvAdvect("), "");
        Ok("the upper decks advect too",
           hv.Contains("float3 qv = HvAdvect("), "");
        Ok("and nothing samples the volume at an unadvected position",
           !hv.Contains("float3 qv = rel *") && !hv.Contains("float3 q = rel *"),
           "");
        Ok("the advection uses the running clock, not a per-frame delta",
           hv.Contains("frame_.frameTime") && !hv.Contains("frameTimeDelta"), "");
        // AND THE WIND VARIES WITH POSITION, which is the difference between
        // a field that deforms and one that slides. A shader handed one wind
        // vector for the whole planet cannot stretch a field along shear or
        // gather it where the flow converges.
        Ok("the advection reads the position, not just the altitude",
           hv.Contains("HvJetWind(latDeg, lonRad"), "");
        Ok("and the jet is a function of latitude and longitude",
           hv.Contains("void HvJetWind(float latDeg, float lonRad"), "");

        Console.WriteLine();
        Console.WriteLine("=== the clouds have a LIFE, which they did not ===");
        // src/CloudLife.cs modelled the stages since before this renderer
        // existed and the shader never called it, so the sky carried the same
        // pattern around forever. With the wind set to zero it was a
        // photograph.
        Ok("the shader has the life-cycle curves",
           hv.Contains("float HvVigour(float p)")
             && hv.Contains("float HvTopFraction(float p)"), "");
        Ok("and the deck actually uses them",
           hv.Contains("lwc *= vigour") && hv.Contains("HvTopFraction(phase)"), "");
        // NO LATTICE. Quantising position into cells with floor() puts a hard
        // edge on each cell, and a hard edge in the LIFE of a cloud shows as a
        // square of sky that brightens and fades as a unit - a grid that only
        // appears over time.
        Ok("the cell phase is a smooth field, not a floor() lattice",
           !hv.Contains("floor(g") && hv.Contains("float HvCellPhase("), "");
        Ok("and it is evaluated on the ADVECTED footprint, so cells travel",
           hv.Contains("HvCellPhase(adv, n, altitude)"), "");
        // The curves themselves, against the simulation's.
        double vErr = 0.0, tErr = 0.0;
        for (double ph = 0.0; ph <= 1.0; ph += 0.0005)
        {
            double sv = ph <= 0.0 || ph >= 1.0 ? 0.0
                      : (ph < 0.35 ? ph / 0.35
                         : (ph < 0.65 ? 1.0 : (1.0 - ph) / 0.35));
            double st = ph >= 1.0 ? 0.0
                      : (ph < 0.35 ? 0.25 + 0.75 * (ph / 0.35)
                         : (ph < 0.65 ? 1.0 : 0.4 + 0.6 * ((1.0 - ph) / 0.35)));
            vErr = Math.Max(vErr, Math.Abs(sv - Cell.VigourAt(ph)));
            tErr = Math.Max(tErr, Math.Abs(st - Cell.TopFractionAt(ph)));
        }
        Ok("the shader's vigour is the simulation's vigour", vErr < 1e-12,
           "worst " + vErr.ToString("E2"));
        Ok("and its top fraction too", tErr < 1e-12,
           "worst " + tErr.ToString("E2"));
        // The two numbers that carry it, both derived.
        Ok("the cell spacing is the modal width over the root of the coverage",
           Math.Abs(V("HV_CELL_METRES")
                    - CloudSize.SpacingM(Math.Min(Math.Max(
                        Defines.LowShare * CloudField.IsccpCloudAmount,
                        0.02), 1.0))) < 1e-9,
           V("HV_CELL_METRES").ToString("F0") + " m");
        Ok("and the lifetime is this deck's own depth, through CloudLife",
           Math.Abs(V("HV_CELL_LIFE")
                    - Cell.LifetimeForDepth(cp.TopM - cp.BaseM)) < 1e-9,
           (V("HV_CELL_LIFE") / 60.0).ToString("F1") + " min for a "
           + (cp.TopM - cp.BaseM).ToString("F0") + " m deck");
        // THE DUTY FACTOR, which is a real consequence and not a detail. A
        // sky whose cells are at random points in their lives holds less water
        // than a permanently-mature one, by the mean of the vigour curve over
        // the cycle: 0.35/2 + 0.30 + 0.35/2 = 0.65 exactly. Its decks are also
        // shallower, by 0.764. Measured on the rendered disc the cost is only
        // 1.5 per cent of the white fraction - 0.670 against 0.676 - because
        // an optically thick cloud holding 65 per cent of its water is still
        // optically thick. Worth knowing before the next time the coverage is
        // calibrated.
        double mv = 0.0, mt = 0.0;
        const int steps = 200000;
        for (int i = 0; i < steps; i++)
        {
            double ph = (i + 0.5) / steps;
            mv += Cell.VigourAt(ph); mt += Cell.TopFractionAt(ph);
        }
        mv /= steps; mt /= steps;
        Ok("a sky of cells holds 65% of the water of a permanently mature one",
           Math.Abs(mv - 0.65) < 1e-3, mv.ToString("F4"));
        Ok("and its decks are about three quarters as deep",
           Math.Abs(mt - 0.764) < 2e-3, mt.ToString("F4"));
        Ok("a shallower deck dies sooner than a deep one",
           Cell.LifetimeForDepth(300.0) < Cell.LifetimeForDepth(1500.0),
           string.Format("{0:F0} s against {1:F0}",
               Cell.LifetimeForDepth(300.0), Cell.LifetimeForDepth(1500.0)));

        Console.WriteLine();
        Console.WriteLine("=== the shader's jet IS the simulation's jet ===");
        // Replicated here exactly as the shader computes it, and compared
        // against Synoptic point by point - the same cross-check the Ekman
        // spiral already gets. If these ever disagree the sky is being carried
        // by a wind the physics does not know about.
        var synC = Synoptic.Earthlike();
        double jErr = 0.0, jMax = 0.0;
        for (double latDeg = -80.0; latDeg <= 80.0; latDeg += 5.0)
        for (double lonDeg = 0.0; lonDeg < 360.0; lonDeg += 15.0)
        {
            double lonRad = lonDeg * Math.PI / 180.0;
            double hemi = latDeg >= 0.0 ? 1.0 : -1.0;
            double sum = 0.0, slope = 0.0, norm = 0.0;
            int klo = (int)Math.Max(2.0, V("HV_WAVE_N") - 1.0);
            int khi = (int)(V("HV_WAVE_N") + 1.0);
            for (int k = klo; k <= khi; k++)
            {
                double amp = 1.0 / ((double)k * k);
                double ph = V("HV_JET_PHASE") + k * 2.39996323
                          + (hemi > 0.0 ? 0.0 : 1.61803399) * k
                          + V("HV_PHASE_TILT") * latDeg;
                sum += amp * Math.Sin(k * lonRad + ph);
                slope += amp * k * Math.Cos(k * lonRad + ph);
                norm += amp;
            }
            double inv = 1.0 / Math.Max(norm, 1e-9);
            double axis = V("HV_JET_LAT") * hemi + V("HV_WAVE_AMP") * sum * inv;
            double dd = (latDeg - axis) / Math.Max(V("HV_JET_WIDTH"), 1e-6);
            double core = Math.Exp(-dd * dd);
            double se = V("HV_JET_SPEED") * core;
            double sn = se * (V("HV_WAVE_AMP") * slope * inv) * (Math.PI / 180.0);
            double cu, cv;
            synC.Wind(latDeg, lonRad, out cu, out cv);
            jErr = Math.Max(jErr, Math.Abs(se - cu));
            jErr = Math.Max(jErr, Math.Abs(sn - cv));
            jMax = Math.Max(jMax, Math.Sqrt(cu * cu + cv * cv));
        }
        Ok("the shader's jet is the simulation's jet, over the whole planet",
           jErr < 1e-9, "worst " + jErr.ToString("E3") + " m/s over "
           + "33 latitudes x 24 longitudes");
        Ok("and it is a real jet", jMax >= 20.0 && jMax <= 60.0,
           jMax.ToString("F1") + " m/s at its core");
        // The whole point: at one height the wind is DIFFERENT at different
        // places. That is what lets a field deform.
        var wpt = WindProfile.Default(9.0, 0.7);
        double slowest = 1e9, fastest = 0.0;
        for (double lonDeg = 0.0; lonDeg < 360.0; lonDeg += 10.0)
        {
            double sp = wpt.SpeedAtPoint(synC, 45.0, lonDeg * Math.PI / 180.0,
                                         10000.0);
            slowest = Math.Min(slowest, sp); fastest = Math.Max(fastest, sp);
        }
        Ok("the wind at one height differs from place to place",
           fastest > slowest + 5.0,
           string.Format("{0:F1} to {1:F1} m/s around 45N at 10 km",
                         slowest, fastest));
        Ok("and the jet has a core and flanks, not one speed everywhere",
           wpt.SpeedAtPoint(synC, 40.0, 0.0, 10000.0)
             > 5.0 * wpt.SpeedAtPoint(synC, 5.0, 0.0, 10000.0),
           string.Format("{0:F1} m/s at 40N against {1:F1} at 5N",
               wpt.SpeedAtPoint(synC, 40.0, 0.0, 10000.0),
               wpt.SpeedAtPoint(synC, 5.0, 0.0, 10000.0)));
        // THE GROUND IS LOCAL NOW TOO. This check used to assert the opposite:
        // that the surface wind at any point equalled the profile's own single
        // surface wind. It did, because the boundary layer had no horizontal
        // structure at all - measured, the 10 m wind ran from 10.3988 to
        // 10.4330 m/s across the whole planet, a span of 34 mm/s, while the jet
        // above it spanned 0 to 38. The weather bridge was publishing that
        // constant to Hydro for its swell and to Water for its wave spectrum.
        double gLo = 1e9, gHi = -1e9;
        for (double gLat = -85.0; gLat <= 85.0; gLat += 5.0)
            for (double gLon = 0.0; gLon < 360.0; gLon += 15.0)
            {
                double sp0 = wpt.SpeedAtPoint(synC, gLat,
                                 gLon * Math.PI / 180.0, 10.0);
                gLo = Math.Min(gLo, sp0); gHi = Math.Max(gHi, sp0);
            }
        Ok("and the 10 m wind varies across the planet, not by millimetres",
           gHi - gLo > 5.0,
           string.Format("{0:F2} to {1:F2} m/s; it used to span 0.03",
                         gLo, gHi));
        // AND THE SHADER HAS TO AGREE WITH IT. The belt shares are
        // compile-time constants on both sides, so the only way they can drift
        // apart is silently - which is the fault pattern this project has had
        // three times already. Assert the literals.
        string beltHlsl = System.IO.File.Exists("shaders/Clouds_HV.hlsl")
            ? System.IO.File.ReadAllText("shaders/Clouds_HV.hlsl")
            : System.IO.File.ReadAllText("../shaders/Clouds_HV.hlsl");
        Ok("the shader has the surface belts at all",
           beltHlsl.Contains("HvSurfaceWind"), "");
        // Parsed and compared as NUMBERS, not matched as text: a literal
        // written to one more or one fewer digit is not a disagreement, and a
        // test that calls it one would get loosened the first time it fired.
        Func<string, double> define = key =>
        {
            int at = beltHlsl.IndexOf("#define " + key,
                                       StringComparison.Ordinal);
            if (at < 0) return double.NaN;
            int eol = beltHlsl.IndexOf('\n', at);
            // The token AFTER the key, not the last on the line: a define
            // with a trailing comment that ends in a number would otherwise
            // hand back the comment's number. test/Shadow.cs hit exactly that.
            var parts = beltHlsl.Substring(at, eol - at).Split(
                new[] { ' ', '\t', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            double got;
            if (parts.Length < 3) return double.NaN;
            return double.TryParse(parts[2],
                       System.Globalization.NumberStyles.Float,
                       System.Globalization.CultureInfo.InvariantCulture,
                       out got) ? got : double.NaN;
        };
        double shS = define("HV_SURF_SHARE"), shT = define("HV_TRADE_SHARE");
        double shW = define("HV_WEST_SHARE"), shP = define("HV_POLAR_SHARE");
        double shM = define("HV_EQ_WIDTH");
        Ok("and its belt shares are the same numbers as Synoptic's",
           Math.Abs(shS - Synoptic.SurfaceShareOfJet) < 1e-12
           && Math.Abs(shT - Synoptic.TradeShare) < 1e-12
           && Math.Abs(shW - Synoptic.WesterlyShare) < 1e-12
           && Math.Abs(shP - Synoptic.PolarEasterlyShare) < 1e-12
           && Math.Abs(shM - Synoptic.EquatorialWidthDeg) < 1e-12,
           string.Format("shader {0:R}/{1:R}/{2:R}/{3:R}/{4:R}",
                         shS, shT, shW, shP, shM));

        Console.WriteLine();
        Console.WriteLine("=== wind reaches the shader as a real profile ===");
        Ok("geostrophic speed and direction arrive",
           V("HV_WIND_SPEED") == wind.GeostrophicSpeed
           && V("HV_WIND_DIR") == wind.GeostrophicDirection, "");
        // The shader recomputes the Ekman spiral itself; prove its arithmetic
        // agrees with WindProfile.At at both ends of the boundary layer.
        // ALL THE WAY TO THE TROPOPAUSE, not just through the boundary layer.
        // This loop used to stop at 4 km and replicate the Ekman spiral alone,
        // which is exactly the blind spot that let the shader hand cirrus at
        // 10 km the same wind as the top of a cumulus deck for as long as the
        // upper decks existed.
        double wErr = 0.0;
        for (double z = 0.0; z <= 16000.0; z += 50.0)
        {
            double k = Math.Exp(-Math.Max(z, 0.0) / V("HV_EKMAN_DEPTH"));
            double spd = V("HV_WIND_SPEED")
                * (1.0 - (1.0 - Math.Cos(V("HV_WIND_VEER"))) * k)
                + V("HV_WIND_SHEAR")
                  * Math.Min(Math.Max(z, 0.0), V("HV_TROPOPAUSE"));
            double dir = V("HV_WIND_DIR") - V("HV_WIND_VEER") * k;
            Wind w = wind.At(z);
            wErr = Math.Max(wErr, Math.Abs(spd - w.Speed));
            wErr = Math.Max(wErr, Math.Abs(dir - w.Direction));
        }
        Ok("the shader's wind is the simulation's wind, surface to tropopause",
           wErr < 1e-12, "worst " + wErr.ToString("E3"));
        // The jet, which is what makes cirrus the fastest cloud in the sky.
        Ok("the wind keeps growing above the friction layer",
           wind.At(10000.0).Speed > 2.0 * wind.At(1000.0).Speed,
           string.Format("{0:F1} m/s at 10 km against {1:F1} at 1 km",
                         wind.At(10000.0).Speed, wind.At(1000.0).Speed));
        Ok("and reaches the jet at the tropopause",
           Math.Abs(wind.At(wind.TropopauseM).Speed - wind.JetSpeed) < 0.5,
           string.Format("{0:F1} m/s against a {1:F0} m/s jet",
                         wind.At(wind.TropopauseM).Speed, wind.JetSpeed));
        // Not EXACTLY equal: the Ekman term has an exponential tail, and
        // exp(-11) against exp(-16) leaves 2.4e-5 m/s between these two
        // heights. The SHEAR term contributes exactly nothing above the
        // tropopause, which is the thing being checked, so the tolerance is
        // set where that residual lives rather than at zero.
        Ok("and stops there, because a jet is a maximum and not a trend",
           Math.Abs(wind.At(16000.0).Speed - wind.At(wind.TropopauseM).Speed)
             < 1e-3,
           string.Format("{0:E2} m/s of Ekman tail between 11 and 16 km",
               Math.Abs(wind.At(16000.0).Speed
                        - wind.At(wind.TropopauseM).Speed)));
        // An uninitialised profile must behave exactly as it did before the
        // jet existed, or every airmass built with an object initialiser
        // silently gains a wind it was never given.
        var noJet = new WindProfile { GeostrophicSpeed = 11.0,
                                      GeostrophicDirection = 0.7,
                                      EkmanDepth = 1000.0,
                                      SurfaceVeer = 0.5236 };
        Ok("a profile with no jet has no shear, and nothing changed under it",
           noJet.ThermalShear == 0.0
             && Math.Abs(noJet.At(10000.0).Speed - 11.0) < 1e-3,
           string.Format("{0:F2} m/s at 10 km", noJet.At(10000.0).Speed));
        Ok("the surface wind is slower and backed from the free stream",
           wind.At(0.0).Speed < wind.GeostrophicSpeed
           && wind.At(0.0).Direction < wind.GeostrophicDirection,
           wind.At(0.0).Speed.ToString("F2") + " m/s at the ground vs "
           + wind.GeostrophicSpeed.ToString("F2") + " aloft");
        Ok("so two heights in the deck drift apart over a minute",
           Math.Abs(wind.At(300.0).Speed - wind.At(2000.0).Speed) * 60.0 > 10.0,
           (Math.Abs(wind.At(300.0).Speed - wind.At(2000.0).Speed) * 60.0).ToString("F0")
           + " m of separation per minute");

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " BRIDGE CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        return fail == 0 ? 0 : 1;
    }
}
