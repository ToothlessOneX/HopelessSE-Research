// Shadow.cs - do clouds darken the ground by the right amount?
//
// The whole point of this file is that the obvious answer, exp(-tau), is wrong
// by twenty orders of magnitude, and that there is a published fit which is
// right to 1.3 per cent. Several checks below compare the two on purpose.
using System;
using HopelessVolumetrics;

static class ShadowTests
{
    static int pass = 0, fail = 0;

    static void Ok(string label, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Console.WriteLine(("  " + (ok ? "PASS" : "FAIL") + "  " + label)
                          + (detail.Length > 0 ? "   " + detail : ""));
    }

    const double Shell = 65232.0;   // the Earthlike's cloud shell, from the log
    const double Deck = 520.0;      // its deck thickness, from the log
    static double Mu(double elevDeg)
    { return Math.Sin(elevDeg * Math.PI / 180.0); }

    static void Main()
    {
        Console.WriteLine("CLOUD SHADOW  Fitzpatrick, Brandt and Warren (2004)");

        // ---- the limits that have to be exact --------------------------
        bool clearOk = true;
        for (double el = 1.0; el <= 90.0; el += 7.0)
            for (double al = 0.0; al <= 0.9; al += 0.1)
                if (Math.Abs(CloudShadow.Transmittance(0.0, Mu(el), al) - 1.0)
                    > 1e-9) clearOk = false;
        Ok("a clear sky passes everything, at every sun and every albedo",
           clearOk, "T = 1 exactly where tau = 0");
        Ok("and so the direct beam is untouched",
           CloudShadow.DirectBeamFactor(0.0, 0.5, 0.15) == 1.0, "");

        // ---- monotonicity, which is the shape of the physics -----------
        bool monoTau = true;
        double prev = 2.0;
        for (double tau = 0.5; tau <= 100.0; tau *= 1.3)
        {
            double t = CloudShadow.Transmittance(tau, 0.5, 0.15);
            if (t > prev + 1e-12) monoTau = false;
            prev = t;
        }
        Ok("a thicker cloud always passes less", monoTau, "");
        bool monoSun = true;
        prev = -1.0;
        for (double el = 2.0; el <= 90.0; el += 4.0)
        {
            double t = CloudShadow.Transmittance(15.0, Mu(el), 0.15);
            if (t < prev - 1e-12) monoSun = false;
            prev = t;
        }
        Ok("a higher sun always gets more light through", monoSun,
           "T at tau 15 goes "
           + CloudShadow.Transmittance(15.0, Mu(2.0), 0.15).ToString("F3")
           + " at 2 deg to "
           + CloudShadow.Transmittance(15.0, 1.0, 0.15).ToString("F3")
           + " overhead");
        Ok("and BRIGHTER GROUND shadows less, because light bounces between"
           + " the surface and the cloud base",
           CloudShadow.Transmittance(20.0, 0.5, 0.83)
             > 2.0 * CloudShadow.Transmittance(20.0, 0.5, 0.05),
           "snow " + CloudShadow.Transmittance(20.0, 0.5, 0.83).ToString("F3")
           + " against dark ground "
           + CloudShadow.Transmittance(20.0, 0.5, 0.05).ToString("F3")
           + " at tau 20");

        // ---- THE CHECK AGAINST THE PAPER'S OWN NUMBER ------------------
        //
        // Fig. 7 of the paper: a measured transmittance of 0.35 over a surface
        // of albedo 0.1 corresponds to an optical depth of 13.8. The zenith
        // angle of that example is not stated, so this checks the model at a
        // representative one rather than claiming a figure match.
        double paperT = CloudShadow.Transmittance(13.8, 0.5, 0.1);
        Ok("the paper's own worked example comes back out",
           Math.Abs(paperT - 0.35) < 0.03,
           "T = " + paperT.ToString("F3") + " at tau 13.8, against the"
           + " paper's 0.35");

        // ---- and why exp(-tau) is not an option ------------------------
        double t50 = CloudShadow.Transmittance(50.0, 1.0, 0.15);
        Ok("a thick overcast is GREY, not black", t50 > 0.1 && t50 < 0.3,
           "T = " + t50.ToString("F3")
           + "; the observed range under thick stratus is 0.10 to 0.30");
        Ok("which Beer-Lambert gets wrong by twenty orders of magnitude",
           t50 / Math.Exp(-50.0) > 1e18,
           "exp(-50) = " + Math.Exp(-50.0).ToString("E1")
           + " against " + t50.ToString("F3")
           + " - droplets SCATTER, they do not absorb");

        // ---- the total on the ground, which is the observable ----------
        //
        // The renderer adds an ambient term and then the sun, so only the sun
        // is ours to scale; DirectBeamFactor is built so the TOTAL comes out at
        // the published transmittance. Check that it does.
        bool totalOk = true;
        string worst = "";
        foreach (double tau in new double[] { 1, 2, 5, 10, 20 })
        {
            double T = CloudShadow.Transmittance(tau, 0.5, 0.15);
            double s = CloudShadow.DirectBeamFactor(tau, 0.5, 0.15);
            double f = CloudShadow.ClearSkyDiffuseFraction;
            double total = f + (1.0 - f) * s;
            if (Math.Abs(total - T) > 0.005)
            { totalOk = false; worst = "tau " + tau + ": " + total.ToString("F3")
                                      + " vs " + T.ToString("F3"); }
        }
        Ok("scaling only the sun still lands the TOTAL on the published"
           + " transmittance", totalOk,
           worst.Length > 0 ? worst : "to within 0.005 over tau 1 to 20");
        Ok("and a cloud thick enough kills the direct beam outright,"
           + " leaving the sky to light the ground",
           CloudShadow.DirectBeamFactor(88.0, 0.5, 0.15) == 0.0,
           "which is why an overcast has no shadows in it at all");

        // ---- the finite-cloud side leak -------------------------------
        Ok("a layer that goes on forever leaks nothing out of its sides",
           CloudShadow.FiniteCloudLeak(520.0, 1e9) < 1e-5, "");
        Ok("and a tall narrow cloud leaks almost everything",
           CloudShadow.FiniteCloudLeak(5000.0, 50.0) > 0.98, "");
        double leak = CloudShadow.FiniteCloudLeak(Deck, CloudSize.ModeWidthM);
        Ok("the commonest cumulus in a 520 m deck leaks about four tenths",
           leak > 0.35 && leak < 0.45,
           "leak " + leak.ToString("F3") + " for Stull's "
           + CloudSize.ModeWidthM.ToString("F0") + " m mode width");
        Ok("so an ISOLATED cloud shadows harder than an overcast of the same"
           + " optical depth",
           CloudShadow.At(12.0, 1.0, 0.25, Mu(75.0), 0.15, Deck, Shell,
                          CloudSize.ModeWidthM)
             < CloudShadow.At(12.0, 1.0, 1.00, Mu(75.0), 0.15, Deck, Shell,
                              CloudSize.ModeWidthM) - 0.05,
           "isolated "
           + CloudShadow.At(12.0, 1.0, 0.25, Mu(75.0), 0.15, Deck, Shell,
                            CloudSize.ModeWidthM).ToString("F3")
           + " against overcast "
           + CloudShadow.At(12.0, 1.0, 1.00, Mu(75.0), 0.15, Deck, Shell,
                            CloudSize.ModeWidthM).ToString("F3"));
        Ok("and a gap in the cover lets the sun straight through, which is"
           + " what dappled light is",
           CloudShadow.At(12.0, 0.0, 0.25, Mu(50.0), 0.15, Deck, Shell,
                          CloudSize.ModeWidthM) == 1.0, "");

        // ---- the slant path -------------------------------------------
        Ok("the sun straight overhead sees the deck's own optical depth",
           Math.Abs(CloudShadow.SlantOpticalDepth(10.0, 1.0, Deck, Shell)
                    - 10.0) < 1e-9, "");
        Ok("and at thirty degrees elevation it sees twice as much",
           Math.Abs(CloudShadow.SlantOpticalDepth(10.0, Mu(30.0), Deck, Shell)
                    - 20.0) < 1e-6,
           "the air-mass factor, 1/sin(elevation)");
        double grazing = CloudShadow.SlantOpticalDepth(10.0, Mu(0.1), Deck,
                                                        Shell);
        double cap = 10.0 * Math.Sqrt(2.0 * Shell * Deck) / Deck;
        Ok("at the horizon it SATURATES instead of diverging, because the"
           + " deck is curved", Math.Abs(grazing - cap) < 1e-6,
           "capped at " + (cap / 10.0).ToString("F1")
           + " times the vertical path, which is sqrt(2Rh)/h");

        // ---- where the shadow lands -----------------------------------
        Ok("the sun overhead puts a cloud's shadow directly beneath it",
           CloudShadow.ShadowOffsetM(1500.0, 1.0) < 1e-9, "");
        Ok("at forty-five degrees the shadow is displaced by the cloud's own"
           + " height",
           Math.Abs(CloudShadow.ShadowOffsetM(1500.0, Mu(45.0)) - 1500.0)
             < 1.0, "1500 m base, 1500 m offset");
        Ok("and in the evening it is kilometres away from the cloud",
           CloudShadow.ShadowOffsetM(1500.0, Mu(15.0)) > 5000.0,
           CloudShadow.ShadowOffsetM(1500.0, Mu(15.0)).ToString("F0")
           + " m at fifteen degrees - which is most of why cloud shadows"
           + " read as real");

        // ---- the soft edge --------------------------------------------
        double pen = CloudShadow.PenumbraM(1500.0, 1.0);
        Ok("a cloud shadow's edge is soft, because the sun is half a degree"
           + " wide", pen > 10.0 && pen < 20.0,
           pen.ToString("F1") + " m of penumbra from a 1500 m base");
        Ok("and softer when the sun is low",
           CloudShadow.PenumbraM(1500.0, Mu(15.0)) > 3.0 * pen,
           CloudShadow.PenumbraM(1500.0, Mu(15.0)).ToString("F0")
           + " m at fifteen degrees");

        // ---- the geometry on a round world ----------------------------
        double up = CloudShadow.ShellCrossingM(60000.0, 0.0, 0.0,
                                                1.0, 0.0, 0.0, Shell);
        Ok("a sun ray straight up crosses the shell at the deck's height",
           Math.Abs(up - (Shell - 60000.0)) < 1.0,
           up.ToString("F0") + " m, and the shell is "
           + (Shell - 60000.0).ToString("F0") + " m up");
        double slant45 = CloudShadow.ShellCrossingM(60000.0, 0.0, 0.0,
                             Math.Sin(Math.PI / 4.0), 0.0,
                             Math.Cos(Math.PI / 4.0), Shell);
        Ok("and a slanted one travels further to get there", slant45 > up,
           slant45.ToString("F0") + " m at forty-five degrees");
        Ok("the crossing grows as the sun drops, which is what carries a"
           + " shadow around the curve of the planet",
           CloudShadow.ShellCrossingM(60000.0, 0.0, 0.0,
               Math.Sin(10.0 * Math.PI / 180.0), 0.0,
               Math.Cos(10.0 * Math.PI / 180.0), Shell) > 3.0 * up, "");
        Ok("a degenerate sun direction is refused rather than dividing by"
           + " zero",
           CloudShadow.ShellCrossingM(60000.0, 0.0, 0.0, 0.0, 0.0, 0.0, Shell)
             < 0.0, "");

        // ---- THE SHADER MUST BE THE SAME PHYSICS -----------------------
        //
        // The shadow runs in the engine's light pass, so the numbers live
        // twice: here and in shaders/Shadow_HV.hlsl. Three faults in this
        // project have been an artifact quietly diverging from the simulation,
        // so the constants are parsed out of the HLSL and compared as NUMBERS.
        string hl = System.IO.File.Exists("shaders/Shadow_HV.hlsl")
            ? System.IO.File.ReadAllText("shaders/Shadow_HV.hlsl")
            : System.IO.File.ReadAllText("../shaders/Shadow_HV.hlsl");
        Func<string, double> def = key =>
        {
            int at = hl.IndexOf("#define " + key, StringComparison.Ordinal);
            if (at < 0) return double.NaN;
            int eol = hl.IndexOf('\n', at);
            // THE TOKEN AFTER THE KEY, not the last one on the line. The
            // first version took the last, and a define whose trailing comment
            // ends in a number - "0.637... // 2^-H, H = 2 - 1.35" - handed
            // back 1.35. The check failed loudly, which is the point of
            // parsing rather than string-matching, but it was the parser that
            // was wrong and not the shader.
            var parts = hl.Substring(at, eol - at).Split(
                new[] { ' ', '\t', '\r' },
                StringSplitOptions.RemoveEmptyEntries);
            double g;
            // parts[0] is "#define", parts[1] is the key, parts[2] is the value
            if (parts.Length < 3) return double.NaN;
            return double.TryParse(parts[2],
                       System.Globalization.NumberStyles.Float,
                       System.Globalization.CultureInfo.InvariantCulture,
                       out g) ? g : double.NaN;
        };
        var fld = CloudField.Earthlike();
        Ok("the shader samples the SAME scale-invariant field the weather map"
           + " was baked from",
           def("HV_SHADOW_SEED") == fld.Seed
           && def("HV_SHADOW_OCTAVES") == fld.Octaves
           && def("HV_SHADOW_BASEWAVE") == CloudField.BaseWaveNumber
           && Math.Abs(def("HV_SHADOW_AMPDECAY")
                       - Math.Pow(2.0, -fld.Hurst)) < 1e-12,
           "seed " + fld.Seed + ", " + fld.Octaves + " octaves, base wave "
           + CloudField.BaseWaveNumber + ", amp decay "
           + Math.Pow(2.0, -fld.Hurst).ToString("F6"));
        Ok("and normalises it with the same two measured constants",
           Math.Abs(def("HV_OCTAVE_MEAN") - CloudField.OctaveMean) < 1e-12
           && Math.Abs(def("HV_OCTAVE_SD") - CloudField.OctaveSd) < 1e-12,
           "mean " + CloudField.OctaveMean + ", sd " + CloudField.OctaveSd);
        // The transmittance coefficients, which are the published fit.
        Ok("the shader's transmittance is the published fit, coefficient for"
           + " coefficient",
           hl.Contains(CloudShadow.A1.ToString("0.00"))
           && hl.Contains(CloudShadow.K1.ToString("0.0000"))
           && hl.Contains(CloudShadow.K2.ToString("0.0000"))
           && hl.Contains(CloudShadow.K3.ToString("0.0000"))
           && hl.Contains(CloudShadow.C.ToString("0.0000"))
           && hl.Contains(CloudShadow.D.ToString("0.0000")),
           "a1 " + CloudShadow.A1 + ", k1 " + CloudShadow.K1 + ", c "
           + CloudShadow.C + ", d " + CloudShadow.D);
        // THE AXIS SWAP, which is the one that would be invisible.
        Ok("and it swaps the axes, because the engine's up is y and the"
           + " simulation's latitude is z",
           hl.Contains("float3 sim = float3(n.x, n.z, n.y);"),
           "without it the shadows are a rotated copy of the cloud field -"
           + " good-looking and in the wrong places");
        Ok("the shader hooks the light pass and nothing else",
           hl.Contains("HvCloudShadow") && hl.Contains("HV_PLANET_CENTRE")
           && !hl.Contains("Texture2D"),
           "no texture of its own: the light pass has no slot for one, so the"
           + " cover is recomputed");

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " CLOUD-SHADOW CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
