// Every public thing this plugin does gets probed here, because a plugin that
// loads cleanly and does nothing looks exactly like a plugin that works.
// Run it in game with: /volumetrics selftest
using System;
using System.IO;
using System.Reflection;

namespace HopelessVolumetrics.Plugin
{
    internal static class SelfTest
    {
        static int CountOf(string hay, string needle)
        {
            int n = 0, i = 0;
            while ((i = hay.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        internal static void Run(Action<string> say)
        {
            int pass = 0, fail = 0;
            Action<string, bool, string> check = (name, ok, detail) =>
            {
                if (ok) pass++; else fail++;
                var line = (ok ? "PASS  " : "FAIL  ") + name + (string.IsNullOrEmpty(detail) ? "" : "   " + detail);
                Log.Line("selftest " + line);
                if (!ok) say(line);
            };

            // --- wind turbines, the one gameplay patch ------------------
            //
            // A patch that is installed but never reached, or that always
            // falls through to the stock value, looks exactly like a working
            // one from outside. So these probe the behaviour, not the install.
            check("wind patch is installed", WindTurbines.Patched,
                  WindTurbines.Calls + " calls, " + WindTurbines.Passed
                    + " left at the stock value");
            {
                var syn = Synoptic.Earthlike();
                double typical = WindTurbines.TypicalFor(syn);
                check("the planet has a typical wind, and it is a wind speed",
                      typical > 0.5 && typical < 30.0,
                      typical.ToString("F2") + " m/s");
                // At the typical wind a turbine must produce EXACTLY what the
                // unmodded game gives it, or every existing base changes the
                // moment this plugin loads.
                double atTypical = WindPower.Scale(typical, typical);
                check("at the typical wind a turbine is unchanged from vanilla",
                      Math.Abs(atTypical - 1.0) < 1e-9,
                      "x" + atTypical.ToString("F4"));
                check("a calm costs power and a gust pays",
                      WindPower.Scale(typical * 0.3, typical) < 0.5
                        && WindPower.Scale(typical * 1.7, typical) > 1.4,
                      "x" + WindPower.Scale(typical * 0.3, typical).ToString("F2")
                        + " and x"
                        + WindPower.Scale(typical * 1.7, typical).ToString("F2"));
                check("nothing the weather does exceeds the ceiling",
                      Math.Abs(WindPower.Scale(typical * 99.0, typical)
                               - WindPower.Ceiling) < 1e-9,
                      "x" + WindPower.Ceiling.ToString("F1"));
                check("no site is a dead loss - the calm floor holds",
                      WindPower.Scale(0.0, typical) > 0.0,
                      "x" + WindPower.Scale(0.0, typical).ToString("F3")
                        + " at dead calm");
                check("a simulation that cannot answer leaves vanilla alone",
                      WindPower.Scale(double.NaN, typical) == 1.0
                        && WindPower.Scale(5.0, 0.0) == 1.0, "x1 both ways");
                // And it must actually VARY, or this is an expensive constant.
                double a = Layers.Wind.SpeedAtPoint(syn, 5.0, 0.0,
                                                     WeatherField.AnemometerHeightM);
                double b = Layers.Wind.SpeedAtPoint(syn, 45.0, 1.5,
                                                     WeatherField.AnemometerHeightM);
                check("and the wind varies with place, which vanilla cannot",
                      Math.Abs(a - b) > 0.1,
                      a.ToString("F1") + " vs " + b.ToString("F1") + " m/s");
            }

            // --- fog, the second gameplay patch -------------------------
            //
            // The conversion is an identity, not a fit: the engine's fog is
            // 1 - exp(-dist * density), Beer-Lambert with density as the
            // extinction coefficient, and the simulation's visibilities are
            // Koschmieder visibilities. So at the visibility distance a thing
            // must be 98 per cent obscured, which IS what visibility means.
            check("fog density is the engine's own extinction coefficient",
                  Math.Abs(Visibility.ObscuredAt(300.0, 300.0) - 0.98) < 0.005,
                  (100.0 * Visibility.ObscuredAt(300.0, 300.0)).ToString("F1")
                    + " per cent obscured at 300 m in 300 m visibility");
            check("and it round-trips",
                  Math.Abs(Visibility.VisibilityFrom(
                               Visibility.FogDensity(250.0)) - 250.0) < 1e-9,
                  "250 m -> density -> 250 m");
            check("snow closes the air harder than rain at the same rate",
                  WeatherTypes.SnowVisibilityM(10.0)
                    < WeatherTypes.RainVisibilityM(10.0),
                  WeatherTypes.SnowVisibilityM(10.0).ToString("F0")
                    + " m against "
                    + WeatherTypes.RainVisibilityM(10.0).ToString("F0") + " m");
            check("a visibility the model cannot give leaves the fog alone",
                  Visibility.FogDensity(double.NaN) == 0.0
                    && Visibility.FogDensity(0.0) == 0.0, "density 0");
            check("and clear air hands the fog back to the game",
                  FogControl.DriveBelowM > Visibility.EngineFogClampM,
                  "driven below " + FogControl.DriveBelowM.ToString("F0")
                    + " m, engine clamp "
                    + Visibility.EngineFogClampM.ToString("F0") + " m");
            check("fog control state is consistent",
                  !FogControl.Driving || FogControl.LastDensity > 0.0,
                  FogControl.Driving
                    ? "driving at " + FogControl.LastVisibilityM.ToString("F0")
                        + " m visibility"
                    : "not driving; " + FogControl.Applied + " applied, "
                        + FogControl.Released + " released");

            // --- identity -----------------------------------------------------
            check("brand decodes", Brand.Text.StartsWith("HopelessVolumetrics"), Brand.Prefix);
            check("command derives from the table", Brand.Command == "/volumetrics", Brand.Command);
            check("credit has no id tail", !Brand.Credit.Contains("id="), "");
            // Flip a byte in the identity table and the command must change.
            // Tests the TABLE, not the value: byte 0 only moves the folder name.
            try
            {
                var f = typeof(Brand).GetField("Table", BindingFlags.Static | BindingFlags.NonPublic);
                var t = (byte[])f.GetValue(null);
                var cache = typeof(Brand).GetField("s_text", BindingFlags.Static | BindingFlags.NonPublic);
                byte keep = t[10]; var keepText = (string)cache.GetValue(null);
                t[10] ^= 0x01; cache.SetValue(null, null);
                bool moved = Brand.Command != "/volumetrics";
                t[10] = keep; cache.SetValue(null, keepText);
                check("identity table is load-bearing", moved, "flipping a byte changes the command");
            }
            catch (Exception e) { check("identity table is load-bearing", false, e.Message); }

            // --- the shader patch ---------------------------------------------
            check("the 11-argument MyShaderCompiler.Compile resolves",
                  Shaders.FindCompile11() != null, "");
            check("shader patch applied", Shaders.Patched, "");
            check("payload markers present in the embedded shader",
                  Shaders.Payload() != null,
                  Shaders.Payload() == null ? "(missing)" : Shaders.Payload().Length + " chars");
            check("payload carries a pixel shader",
                  Shaders.Payload() != null && Shaders.Payload().Contains("__pixel_shader"), "");

            // The path matcher must catch the cloud shader in ANYONE'S copy.
            // HopelessWater flattens the name, and missing that is exactly how
            // the first build ended up with yellow clouds.
            check("matches the stock path",
                  Shaders.IsCloudShader(@"X:\g\Content\Shaders\Transparent\Clouds\Clouds.hlsl"), "");
            check("matches another plugin's flattened copy",
                  Shaders.IsCloudShader(@"X:\a\HopelessWater\Shaders\Fog\Transparent_Clouds_Clouds.hlsl"), "");
            check("ignores other shaders",
                  !Shaders.IsCloudShader(@"X:\g\Content\Shaders\Transparent\Atmosphere\AtmosphereGBuffer.hlsl"), "");

            // The splice itself, against a stand-in with the same anchors the
            // real file has. Proves the transformation, not just that it ran.
            const string fake =
                "cbuffer CloudsConstants : register(b1) { matrix World; matrix ViewProj; float4 Color; };\n" +
                "Texture2D<float4> ColorMetalTexture : register(t0);\n" +
                "Texture2D<float> AlphamaskTexture : register(t1);\n" +
                "void __vertex_shader(VsInputVertex v, out PsInput o) { o = (PsInput)0; }\n" +
                "void __pixel_shader(PsInput input, out float4 output : SV_Target0)\n" +
                "{\n    if (true) { output = float4(1,1,0,1); }\n}\n" +
                "// trailing content that must survive\n";
            string err;
            var spliced = Shaders.Splice(fake, out err);
            check("splice succeeds on a stock-shaped source", spliced != null, err ?? "");
            if (spliced != null)
            {
                check("splice widens the alphamask to 4 channels",
                      spliced.Contains("Texture2D<float4> AlphamaskTexture : register(t1);"), "");
                check("splice removes the original pixel shader body",
                      !spliced.Contains("output = float4(1,1,0,1);"), "");
                check("splice keeps the vertex shader", spliced.Contains("__vertex_shader"), "");
                check("splice keeps content after the function",
                      spliced.Contains("trailing content that must survive"), "");
                check("splice leaves exactly one pixel shader",
                      CountOf(spliced, "void __pixel_shader(") == 1,
                      CountOf(spliced, "void __pixel_shader(").ToString());
                check("spliced source is marked", spliced.Contains(Shaders.Marker), "");
                string e2;
                check("splice refuses a source it already spliced",
                      Shaders.Splice(spliced, out e2) == null, "");
            }
            // It must REFUSE rather than guess when an anchor is wrong.
            string e3;
            check("splice refuses a source with no pixel shader",
                  Shaders.Splice("Texture2D<float> AlphamaskTexture : register(t1);\n", out e3) == null, e3 ?? "");
            string e4;
            check("splice refuses a source with two pixel shaders",
                  Shaders.Splice(fake + fake, out e4) == null, e4 ?? "");

            check("shader actually spliced in game", Shaders.Hits > 0,
                  Shaders.Hits + " hit(s), " + Shaders.Skipped + " skipped, "
                  + Shaders.Failed + " failed"
                  + (Shaders.LastError == null ? "" : "; last error: " + Shaders.LastError));

            // --- the layer patch ----------------------------------------------
            check("layer patch applied", Layers.Patched, "");
            check("textures found", Layers.TextureStem != null, Layers.TextureStem ?? "(missing)");
            if (Layers.TextureStem != null)
            {
                var dir = Path.GetDirectoryName(Layers.TextureStem);
                check("weather map present",
                      File.Exists(Path.Combine(dir, "hv_clouds_cm.dds")), "");
                check("shape atlas present",
                      File.Exists(Path.Combine(dir, "hv_clouds_alphamask.dds")), "");
            }
            check("a planet radius was recorded", Layers.SeaLevel > 1000.0,
                  Layers.SeaLevel.ToString("F0") + " m");
            check("a cloud layer was rewritten", Layers.Rewritten > 0,
                  Layers.Rewritten + " rewritten, " + Layers.Disabled + " disabled");
            // The deck must clear most terrain but stay under the peaks, and the
            // shell must enclose it - on ANY planet, including small moons.
            foreach (var pl in new[] {
                new double[]{60000,67200}, new double[]{9500,9785}, new double[]{30067,30818} })
            {
                double sea = pl[0], mh = pl[1];
                double sh = Layers.ShellRadiusFor(sea, mh);
                double seaR = sh - Layers.Profile.TopM
                              * (1.0 + HopelessVolumetrics.Defines.ShellMargin);
                double lo = seaR + Layers.Profile.BaseM;
                double hi = seaR + Layers.Profile.TopM;
                string tag = "sea " + sea.ToString("F0");
                check(tag + ": deck base is above sea level", lo > sea,
                      (lo - sea).ToString("F0") + " m");
                check(tag + ": deck base is below the peaks", lo < mh,
                      (lo - sea).ToString("F0") + " vs hill " + (mh - sea).ToString("F0"));
                check(tag + ": deck has thickness", hi > lo, (hi - lo).ToString("F0") + " m");
                check(tag + ": shell encloses the deck", sh > hi,
                      (sh - hi).ToString("F0") + " m of clearance");
            }
            check("shader fractions are the ones the plugin injects",
                  Shaders.Defines().Contains("HV_BASE_FRAC")
                  && Shaders.Defines().Contains("HV_TOP_FRAC"), "");
            check("no parameter is smuggled through Color",
                  !Shaders.Payload().Contains("Color.x") && !Shaders.Payload().Contains("Color.w"),
                  "the engine scales Color before the shader sees it");

            // --- the physics that actually ships ------------------------------
            //
            // The simulation files are compiled INTO this dll, so the numbers
            // the game gets are the numbers the test suite checked. These
            // probes exist because that is a claim, and a claim about what is
            // running in the game has to be checkable from inside the game.
            try
            {
                check("entrainment is the published 0.2/R",
                      Math.Abs(HopelessVolumetrics.Plume.EntrainmentRate(500.0) - 4.0e-4) < 1e-12,
                      "Simpson and Wiggert 1969");
                // Size sets depth. If this stops being true every cloud on the
                // planet has the same optical depth again, which is the fault
                // this version exists to fix.
                var conv = HopelessVolumetrics.Sounding.Airmass(
                    30.0, 25.0, 0.0065, 1200.0, 4.0,
                    HopelessVolumetrics.Parcel.OrdinaryTrigger, 50.0, -56.5,
                    HopelessVolumetrics.Const.P0, 0.70);
                var pSmall = HopelessVolumetrics.Plume.Rise(conv, 100.0);
                var pBig = HopelessVolumetrics.Plume.Rise(conv, 1500.0);
                double dS = HopelessVolumetrics.Plume.Top(pSmall)
                          - HopelessVolumetrics.Plume.Base(pSmall);
                double dB = HopelessVolumetrics.Plume.Top(pBig)
                          - HopelessVolumetrics.Plume.Base(pBig);
                check("a wide plume goes far deeper than a narrow one",
                      dB > dS * 4.0,
                      dS.ToString("F0") + " m at R=100 vs " + dB.ToString("F0") + " m at R=1500");
                // Wood (2012): marine stratocumulus median 320 m thick,
                // 40-150 g/m2. The whole point of the rebuild.
                var sc = HopelessVolumetrics.Sounding.Airmass(
                    15.0, 11.0, 0.0065, 800.0, 12.0, 2.0, 40.0, -56.5,
                    HopelessVolumetrics.Const.P0, 0.20);
                var scP = HopelessVolumetrics.Plume.Rise(sc, 400.0);
                double scD = HopelessVolumetrics.Plume.Top(scP)
                           - HopelessVolumetrics.Plume.Base(scP);
                double scW = HopelessVolumetrics.Plume.WaterPath(scP) * 1000.0;
                check("a marine deck lands in Wood's measured band",
                      scD >= 200.0 && scD <= 500.0 && scW >= 40.0 && scW <= 150.0,
                      scD.ToString("F0") + " m, " + scW.ToString("F0")
                      + " g/m2 (observed 200-500 m, 40-150 g/m2)");
                // Stull eq. 6.6, one tabulated value, as a guard that the
                // distribution did not get re-read wrong again.
                check("Stull's cloud size distribution is intact",
                      Math.Abs(HopelessVolumetrics.CloudSize.Density(550.0) * 100.0
                               - 0.0710) < 0.0008,
                      "f(550 m) = "
                      + (HopelessVolumetrics.CloudSize.Density(550.0) * 100.0).ToString("F5")
                      + ", Stull prints 0.0710");
                // And the deck the renderer is actually drawing right now.
                check("the shipped profile has a real deck",
                      Layers.Profile.TopM > Layers.Profile.BaseM
                      && Layers.Profile.VerticalOpticalDepth() > 0.5,
                      "base " + Layers.Profile.BaseM.ToString("F0")
                      + " m, top " + Layers.Profile.TopM.ToString("F0")
                      + " m, tau " + Layers.Profile.VerticalOpticalDepth().ToString("F1"));
                check("and the night profile is shallower than the day one",
                      Layers.NightProfile.TopM - Layers.NightProfile.BaseM
                        < Layers.Profile.TopM - Layers.Profile.BaseM,
                      (Layers.NightProfile.TopM - Layers.NightProfile.BaseM).ToString("F0")
                      + " m at night vs "
                      + (Layers.Profile.TopM - Layers.Profile.BaseM).ToString("F0") + " m by day");
                // The scale-invariant coverage field. Its exponent is derived
                // from Lovejoy's measured cloud-perimeter dimension, and the
                // weather map is built from it, so if it is wrong in the
                // shipped dll the planet is smooth and nothing else complains.
                check("the Hurst exponent is 2 minus Lovejoy's dimension",
                      Math.Abs(HopelessVolumetrics.CloudField.HurstFor(
                          HopelessVolumetrics.CloudField.LovejoyDimension) - 0.65) < 1e-12,
                      "D = 1.35 so H = 0.65");
                var cf = HopelessVolumetrics.CloudField.Earthlike();
                cf.Octaves = HopelessVolumetrics.CloudField.OctavesFor(2048);
                double fs = 0.0, fs2 = 0.0;
                int fn = 0;
                for (int k = 0; k < 4000; k++)
                {
                    double la = -90.0 + 180.0 * ((k * 7919) % 997) / 997.0;
                    double lo = 2.0 * Math.PI * ((k * 104729) % 991) / 991.0;
                    double v = cf.FractalAt(la, lo);
                    fs += v; fs2 += v * v; fn++;
                }
                double fm = fs / fn, fsd = Math.Sqrt(fs2 / fn - fm * fm);
                check("the coverage field has unit variance, as the amplitude claims",
                      fsd > 0.9 && fsd < 1.1,
                      "sd " + fsd.ToString("F3"));
                // Cloud-top radiative cooling, which is what makes a night
                // under a deck different from a clear night. If this is wrong
                // in the shipped dll the deck collapses into fog every night
                // and nothing else complains.
                check("longwave absorption is in Wood's measured band",
                      HopelessVolumetrics.Radiation.LwMassAbsorption >= 100.0
                      && HopelessVolumetrics.Radiation.LwMassAbsorption <= 160.0,
                      HopelessVolumetrics.Radiation.LwMassAbsorption.ToString("F0")
                      + " m2/kg");
                check("a thick deck is a longwave blackbody and a thin veil is not",
                      HopelessVolumetrics.Radiation.Emissivity(0.100) > 0.99
                      && HopelessVolumetrics.Radiation.Emissivity(0.005) < 0.60,
                      "100 g/m2 -> "
                      + HopelessVolumetrics.Radiation.Emissivity(0.100).ToString("F3")
                      + ", 5 g/m2 -> "
                      + HopelessVolumetrics.Radiation.Emissivity(0.005).ToString("F3"));
                double wsRad = HopelessVolumetrics.Radiation.ConvectiveVelocity(
                    HopelessVolumetrics.Radiation.NetCooling(0.100, 0.20, -1.0),
                    600.0, 1.1, 285.0);
                check("the cloud-top circulation lands in Wood's measured w* band",
                      wsRad >= 0.25 && wsRad <= 1.25,
                      wsRad.ToString("F2") + " m/s (Wood 0.25-1.25)");
                // And the behaviour it buys: the deck survives the night.
                var nAir = Layers.Airmass;
                var nDeck = Layers.Profile;
                var probe = new HopelessVolumetrics.Nocturnal
                {
                    WindSpeed = Layers.Wind.At(10.0).Speed,
                    Hours = Layers.NightHours,
                    CloudCover = 1.0
                };
                var clearNight = HopelessVolumetrics.CloudProfile.FromSounding(
                    probe.Apply(nAir), true);
                var cloudNight = HopelessVolumetrics.CloudProfile.FromSounding(
                    probe.Apply(nAir, nDeck), true);
                check("an overcast night keeps more deck than a clear one",
                      cloudNight.TopM - cloudNight.BaseM
                        >= clearNight.TopM - clearNight.BaseM,
                      (cloudNight.TopM - cloudNight.BaseM).ToString("F0")
                      + " m overcast vs "
                      + (clearNight.TopM - clearNight.BaseM).ToString("F0") + " m clear");
                check("and no seam at the dateline",
                      Math.Abs(cf.FractalAt(17.0, -Math.PI + 1e-9)
                               - cf.FractalAt(17.0, Math.PI - 1e-9)) < 1e-5, "");

                // THE STACK. About forty per cent of the Earth's cloud area is
                // above the boundary layer and none of it used to be drawn.
                check("a mid-level deck exists and sits above the low one",
                      Layers.MidDeck.Exists
                      && Layers.MidDeck.BaseM > Layers.Profile.TopM,
                      Layers.MidDeck.Exists
                        ? string.Format("{0:F0}..{1:F0} m, {2:F1} C at top, tau {3:F2}",
                            Layers.MidDeck.BaseM, Layers.MidDeck.TopM,
                            Layers.MidDeck.TopTempC, Layers.MidDeck.OpticalDepth)
                        : "none for this airmass");
                check("a cirrus deck exists and is a VEIL, not a cloud",
                      Layers.HighDeck.Exists && Layers.HighDeck.OpticalDepth < 1.0,
                      Layers.HighDeck.Exists
                        ? string.Format("{0:F0}..{1:F0} m, tau {2:F2} (observed 0.39)",
                            Layers.HighDeck.BaseM, Layers.HighDeck.TopM,
                            Layers.HighDeck.OpticalDepth)
                        : "none for this airmass");
                check("the ice saturation curve is below the liquid one",
                      HopelessVolumetrics.Thermo.IceToLiquidSaturation(-40.0) < 0.7
                      && HopelessVolumetrics.Thermo.IceToLiquidSaturation(0.0) > 0.99,
                      "e_i/e_w at -40 C is "
                      + HopelessVolumetrics.Thermo.IceToLiquidSaturation(-40.0).ToString("F3"));
                // THE INVERSE THAT MUST BE EXACT. The shell is fitted above the
                // whole stack and the shader subtracts the same number to
                // recover the ground. Getting these out of step is the fault
                // that once put the deck a couple of hundred feet overhead,
                // and with cirrus in the stack the error would be eleven
                // kilometres.
                double probeSea = 60000.0, probeHill = 67200.0;
                double shellP = Layers.ShellRadiusFor(probeSea, probeHill);
                double datumP = Layers.GroundDatum(probeSea, probeHill);
                double recov = shellP - Layers.SlabTop
                               * (1.0 + HopelessVolumetrics.Defines.ShellMargin);
                check("the shader recovers the ground datum from the shell exactly",
                      Math.Abs(recov - datumP) < 0.5,
                      string.Format("{0:F1} m against {1:F1} m", recov, datumP));
            }
            catch (Exception e) { check("the physics probes run at all", false, e.Message); }

            // --- the bridge, which another plugin reads ----------------------
            //
            // This is the only surface of this plugin that something OUTSIDE it
            // calls, so it is the one place where getting the contract wrong is
            // somebody else's crash. Probed in the game because that is the
            // only place Layers has a real airmass and Hydro might be loaded.
            try
            {
                // PUBLISHED, AND READ BACK OUT OF THE APPDOMAIN. Not "we
                // called SetData and it did not throw" - actually fetched
                // under the key a consumer will use, cast to the delegate
                // type a consumer will cast to, and invoked.
                string rt;
                bool bound = WeatherBridge.RoundTrip(out rt);
                check("the bridge is published where Hydro and Water look,"
                      + " under " + WeatherBridge.Key
                      + ", and answers when fetched back out",
                      bound, rt);

                check("the bridge's field count covers every index it defines",
                      WeatherBridge.Fields
                        == WeatherBridge.SnowOutflowMmPerHour + 1,
                      WeatherBridge.Fields + " fields, highest index "
                      + WeatherBridge.SnowOutflowMmPerHour);

                // A SHORT ARRAY MUST BE REFUSED, NOT OVERRUN. A v1 consumer
                // allocating eight doubles against a v2 publisher is exactly
                // the case the version number exists for, and the publisher has
                // to survive it even if the consumer ignored the version.
                var shortBuf = new double[WeatherBridge.Fields - 1];
                for (int i = 0; i < shortBuf.Length; i++) shortBuf[i] = -1.0;
                bool tookShort = WeatherBridge.Sample(60000.0, 0.0, 0.0,
                                                       shortBuf);
                bool untouched = true;
                foreach (var v in shortBuf) if (v != -1.0) untouched = false;
                check("an undersized array is refused and left alone",
                      !tookShort && untouched,
                      "a v1 consumer cannot be made to read past its buffer");
                check("and a null array is refused rather than thrown at",
                      !WeatherBridge.Sample(60000.0, 0.0, 0.0, null), "");

                var buf = new double[WeatherBridge.Fields];
                double sl = Layers.SeaLevel > 1000.0 ? Layers.SeaLevel
                                                      : Layers.NominalSeaLevel;
                bool ok = WeatherBridge.Sample(sl, 0.0, 0.0, buf);
                check("the bridge answers once an airmass exists",
                      ok == WeatherBridge.Ready,
                      ok ? "sampled" : "not ready: " + WeatherBridge.Status());
                if (ok)
                {
                    check("the wind it reports is a real speed and heading",
                          buf[WeatherBridge.WindSpeed] >= 0.0
                          && buf[WeatherBridge.WindSpeed] < 200.0
                          && Math.Abs(buf[WeatherBridge.WindHeading])
                             <= Math.PI + 1e-9,
                          string.Format("{0:F1} m/s at {1:F0} deg",
                              buf[WeatherBridge.WindSpeed],
                              buf[WeatherBridge.WindHeading] * 180.0
                              / Math.PI));
                    check("the rain is an area mean, not a core flux",
                          buf[WeatherBridge.RainMmPerHour] >= 0.0
                          && buf[WeatherBridge.RainMmPerHour] < 200.0,
                          buf[WeatherBridge.RainMmPerHour].ToString("F2")
                          + " mm/h; the world record for an hour is 305");
                    // THE SNOWPACK, which is the field Hydro has to read
                    // instead of the snowfall. A consumer that puts snow into
                    // its rivers on the day it falls has a river that rises in
                    // midwinter and runs dry in spring.
                    check("the snow it reports is a store, and a depth that"
                          + " matches that store's own density",
                          buf[WeatherBridge.SnowSweMm] >= 0.0
                          && buf[WeatherBridge.SnowDepthMm]
                             >= buf[WeatherBridge.SnowSweMm] - 1e-6,
                          string.Format("{0:F1} mm of water standing {1:F1} mm"
                              + " deep, so a density of {2:F0} kg/m3",
                              buf[WeatherBridge.SnowSweMm],
                              buf[WeatherBridge.SnowDepthMm],
                              buf[WeatherBridge.SnowDepthMm] > 0.0
                                ? buf[WeatherBridge.SnowSweMm] * 1000.0
                                  / buf[WeatherBridge.SnowDepthMm]
                                : 0.0));
                    check("its albedo is zero on bare ground and in the snow"
                          + " range where there is snow",
                          buf[WeatherBridge.SnowSweMm] <= 0.01
                            ? buf[WeatherBridge.SnowAlbedo] == 0.0
                            : (buf[WeatherBridge.SnowAlbedo] >= 0.4
                               && buf[WeatherBridge.SnowAlbedo] <= 0.9),
                          buf[WeatherBridge.SnowAlbedo].ToString("F2"));
                    check("and the meltwater it hands over is a rate, not the"
                          + " snowfall",
                          buf[WeatherBridge.SnowOutflowMmPerHour] >= 0.0
                          && buf[WeatherBridge.SnowOutflowMmPerHour] < 500.0,
                          buf[WeatherBridge.SnowOutflowMmPerHour].ToString("F2")
                          + " mm/h out of the pack against "
                          + buf[WeatherBridge.RainMmPerHour].ToString("F2")
                          + " mm/h falling as rain");
                    check("the runoff multiplier is at least one",
                          buf[WeatherBridge.RunoffMultiplier] >= 1.0,
                          "rivers x"
                          + buf[WeatherBridge.RunoffMultiplier].ToString("F2"));
                    // THE CLOSED CYCLE, IN GAME. A dew point above the air
                    // temperature is not a humid day, it is a bug, and the
                    // closure is new enough to be worth asserting it where it
                    // actually runs.
                    check("the dew point never exceeds the air temperature",
                          buf[WeatherBridge.DewPointC]
                          <= buf[WeatherBridge.SurfaceTempC] + 1e-6,
                          string.Format("dew {0:F2} C, air {1:F2} C",
                              buf[WeatherBridge.DewPointC],
                              buf[WeatherBridge.SurfaceTempC]));
                    check("and the evaporation is zero or positive, never a"
                          + " sink",
                          buf[WeatherBridge.EvaporationMmPerDay] >= 0.0,
                          buf[WeatherBridge.EvaporationMmPerDay]
                              .ToString("F2") + " mm/day");

                    // The cache has to be TRANSPARENT: sampling the same point
                    // twice must give the same answer, and the second must not
                    // have solved again. A cache that changes the answer is
                    // worse than no cache.
                    long solves = Closure.Misses;
                    var buf2 = new double[WeatherBridge.Fields];
                    WeatherBridge.Sample(sl, 0.0, 0.0, buf2);
                    bool same = true;
                    for (int i = 0; i < buf.Length; i++)
                        if (buf[i] != buf2[i]) same = false;
                    check("the closure cache is transparent",
                          same && Closure.Misses == solves, Closure.Status());
                }
                check("the water lookup reports its state without throwing",
                      !string.IsNullOrEmpty(WaterLookup.Status()),
                      WaterLookup.Status());
            }
            catch (Exception e)
            { check("the bridge probes run at all", false, e.Message); }

            // --- the clock, which is what makes it weather --------------
            //
            // Layers.Airmass was a hardcoded afternoon and SetAirmass was
            // called from nowhere, so the game had ONE weather forever. These
            // probe that it is now a function of the clock and the place, in
            // the only environment where there is a clock to read.
            try
            {
                check("the airmass is no longer the hardcoded default",
                      Weather.Rebuilds > 0,
                      Weather.Rebuilds + " rebuilds; " + Weather.Note);
                check("and a planet centre has been found, so cloud shadows"
                      + " can be spliced", Layers.ShadowReady,
                      Layers.ShadowReady
                        ? string.Format("{0:F0},{1:F0},{2:F0}",
                              Layers.PlanetCentre.X, Layers.PlanetCentre.Y,
                              Layers.PlanetCentre.Z)
                        : "not near a planet yet");
                check("the day fraction is a fraction",
                      Weather.DayFraction >= 0.0 && Weather.DayFraction < 1.0,
                      Weather.DayFraction.ToString("F4"));
                check("the sun's elevation is a cosine",
                      Weather.SunElevationSin >= -1.0001
                      && Weather.SunElevationSin <= 1.0001,
                      Weather.SunElevationSin.ToString("F4"));
                check("the latitude is a latitude",
                      Weather.LatDeg >= -90.0 && Weather.LatDeg <= 90.0,
                      Weather.LatDeg.ToString("F2") + " deg");
                // THE AIRMASS MUST BE COMPLETE. A Sounding is a struct, so
                // anything left unset is zero, and Parcel's own comment
                // records two debugging sessions lost to exactly that.
                check("the airmass it built is complete",
                      Layers.Airmass.IsComplete,
                      string.Format("{0:F1} C, dew {1:F1}, zi {2:F0} m,"
                          + " lid {3:F1} K, trigger {4:F2} J/kg",
                          Layers.Airmass.SurfaceTemp,
                          Layers.Airmass.SurfaceDewPoint,
                          Layers.Airmass.InversionHeight,
                          Layers.Airmass.InversionStrength,
                          Layers.Airmass.TriggerEnergy));
                check("and the day count is a count, not a date",
                      Weather.DayNumber >= 0.0,
                      "day " + Weather.DayNumber.ToString("F2")
                      + " of this world");
            }
            catch (Exception e)
            { check("the clock probes run at all", false, e.Message); }

            // --- the weather app, on a screen ----------------------------
            //
            // TWO DIFFERENT CLAIMS, probed separately. "The patch applied" and
            // "the terminal really offers it" are not the same thing, and only
            // the second one is what a player sees.
            try
            {
                int total;
                bool listed = ScriptRegister.Verify(out total);
                check("the weather app is in the screen's script list",
                      listed, ScriptRegister.Status());
                check("and the terminal controls are offered",
                      WeatherControls.Hooked && WeatherControls.Count > 0,
                      WeatherControls.Count + " controls, hooked "
                      + WeatherControls.Hooked);

                // A REAL PAGE, BUILT HERE AND MEASURED. Not a mock: the same
                // call a screen makes, against the live model, at a real
                // surface size. If the layout can throw or spill off a screen
                // in this world, this says so without anyone having to go and
                // look at a panel.
                var canvas = new Canvas(512f, 512f);
                canvas.Fg = Hue.Foreground(200, 214, 228);
                canvas.Bg = Hue.Ground(10, 42, 68);
                var frame = Weather.Frame();
                WeatherFace.Build(canvas, frame, new ScreenOptions());
                check("a page builds from the live model",
                      canvas.Items.Count > 1,
                      canvas.Items.Count + " sprites"
                      + (frame == null ? " (no planet, so the 'no planet'"
                                         + " page)" : ""));
                int outside = 0;
                var full = new Box(0f, 0f, 512f, 512f);
                foreach (var patch in canvas.Items)
                    if (!full.Holds(patch, 1.0f)) outside++;
                check("and every part of it lands on the screen", outside == 0,
                      outside == 0 ? "measured in this world, at this latitude"
                                   : outside + " patches outside");

                // The panel and Custom Data have to be one setting, not two.
                string data = ScreenOptions.Set("", "Page", "Days");
                check("a setting written by the panel reads back the same",
                      ScreenOptions.Parse(data).Page == Page.Days,
                      data.Replace("\n", " | "));
            }
            catch (Exception e)
            { check("the screen probes run at all", false, e.Message); }

            // --- the weather itself --------------------------------------
            //
            // TWO CLAIMS AGAIN, and the second is the one that matters: "the
            // patch applied" is not "the game has stopped making its own
            // weather".
            try
            {
                check("the game's random weather generator is patched",
                      WeatherDirector.Patched, WeatherDirector.Status());
                var f = Weather.Frame();
                if (f != null && f.Valid)
                {
                    check("the model names the weather and what is falling",
                          WeatherTypes.Name(f.Now.Kind).Length > 0,
                          WeatherTypes.Name(f.Now.Kind) + ", "
                          + Precipitation.Name(f.Now.Phase) + " at "
                          + f.Now.RainMmPerHour.ToString("F2") + " mm/h ("
                          + f.Now.ConvectiveMmPerHour.ToString("F2")
                          + " convective + "
                          + f.Now.StratiformMmPerHour.ToString("F2")
                          + " large-scale)");
                    check("and it maps onto an effect this game ships",
                          f.Now.Kind == WeatherKind.Clear
                          || f.Now.Kind == WeatherKind.Cloudy
                          || f.Now.Kind == WeatherKind.Overcast
                          || GameWeather.Names(f.Now.Kind, 0.5,
                                 WeatherFamily.Earthlike).Count > 0,
                          "a clear sky correctly has no effect at all");
                    // The mean circulation is what gives a planet an
                    // equatorial rain belt and a subtropical desert, and it is
                    // built once per world. If it is missing, every forecast
                    // silently loses half its rain.
                    check("the mean circulation was built for this planet",
                          Climatology.Context.Cells != null,
                          Climatology.Context.Cells != null
                            ? Climatology.Context.Cells.N + " latitude bands,"
                              + " equator "
                              + (Overturning.AscentAt(Climatology.Context.Cells,
                                     0.0) * 1000.0).ToString("F2") + " mm/s"
                            : "NOT BUILT");
                    check("and the water budget is closed against this"
                          + " planet's own evaporation",
                          Climatology.Context.MeanEvaporationMmPerDay > 0.1,
                          Climatology.Context.MeanEvaporationMmPerDay
                              .ToString("F2") + " mm/day evaporated, "
                          + (Climatology.Context.SupplyFactor * 100.0)
                              .ToString("F0")
                          + " per cent of the condensation allowed");
                }
                else check("a forecast exists to drive the weather from",
                           false, f == null ? "no planet" : f.Why);
            }
            catch (Exception e)
            { check("the weather probes run at all", false, e.Message); }

            say("selftest: " + pass + " passed, " + fail + " failed"
                + (fail == 0 ? "" : " - see the log"));
            Log.Line("selftest: " + pass + " passed, " + fail + " failed");
        }
    }
}
