// HOPELESS VOLUMETRICS -- a Pulsar plugin for Space Engineers.
// By David Mulkey (Hopeless Engineering).
//
// Space Engineers draws clouds as a painted sphere: a flat RGB constant times
// a sphere-normal lambert term, with every bit of apparent structure coming
// from one alpha mask. Its four layers all sit between 6.8 and 14.4 km, which
// the WMO calls the high etage - so the game has no low or middle cloud at
// all, and that is why its skies read as wallpaper.
//
// This replaces the cloud pixel shader with a raymarch through a real density
// field, and points the layers at textures built for the job. Two Harmony
// patches, no engine files touched, no mod required.
using System;
using HarmonyLib;
using Sandbox.ModAPI;
using VRage.Plugins;

namespace HopelessVolumetrics.Plugin
{
    public class Plugin : IPlugin
    {
        Harmony _harmony;
        bool _chatHooked;
        bool _reported;

        public void Init(object gameInstance)
        {
            Log.Open();
            Log.Line(Brand.Credit + "  v" + Brand.Version);
            try
            {
                _harmony = new Harmony("HopelessEngineering." + Brand.Prefix);
                Layers.FindTextures();
                Shaders.Apply(_harmony);
                Layers.Apply(_harmony);
                // The weather app's entry in every screen's script list. It
                // has to be a patch: Pulsar's plugins are in neither of the
                // two assembly sets MyTextSurfaceScriptFactory looks in.
                ScriptRegister.Apply(_harmony);
                // AND THE WEATHER ITSELF. The game's random weather is
                // switched off here and this plugin's physics drives the
                // game's own weather API in its place.
                WeatherDirector.Apply(_harmony);
                // The first patch in this plugin with a gameplay consequence:
                // every wind turbine in the world starts following the
                // simulated wind instead of air density times a constant.
                WindTurbines.Apply(_harmony);
                // And put the weather where Hydro and Water look for it. The
                // same AppDomain-key convention those two already use with
                // each other, so neither has to care which plugin loaded
                // first.
                WeatherBridge.Publish();
                Log.Line("chat command " + Brand.Command + " (not ready until a world is loaded)");
            }
            catch (Exception e) { Log.Ex("Plugin.Init", e); }
        }

        public void Update()
        {
            try
            {
                if (!_chatHooked && MyAPIGateway.Utilities != null)
                {
                    MyAPIGateway.Utilities.MessageEntered += OnMessage;
                    _chatHooked = true;
                    Log.Line("chat hooked; " + Brand.Command + " is live");
                }
                // One unprompted line once the shader has actually been
                // substituted, so the log says whether this worked without
                // anyone having to ask.
                FrameTime.Tick();
                long tAll = Perf.Start();
                // THE CLOCK. Without this the airmass is a hardcoded
                // afternoon and nothing in the model ever changes.
                long t = Perf.Start();
                Weather.Tick();
                Perf.Stop(Perf.Weather, t);
                // Offered the first time a session exists, and once only.
                t = Perf.Start();
                WeatherControls.Ensure();
                Perf.Stop(Perf.Controls, t);
                t = Perf.Start();
                WeatherDirector.Tick();
                Perf.Stop(Perf.Director, t);
                Perf.Frame((Perf.Start() - tAll) * 1000.0
                           / System.Diagnostics.Stopwatch.Frequency);
                if (!_reported && Shaders.Hits > 0)
                {
                    _reported = true;
                    Log.Line("shader substituted " + Shaders.Hits + " time(s); last seen as "
                             + Shaders.LastSeen);
                }
            }
            catch (Exception e) { Log.Ex("Plugin.Update", e); }
        }

        void OnMessage(string text, ref bool sendToOthers)
        {
            if (text == null) return;
            var t = text.Trim();
            if (!t.StartsWith(Brand.Command, StringComparison.OrdinalIgnoreCase)) return;
            sendToOthers = false;
            var arg = t.Length > Brand.Command.Length
                    ? t.Substring(Brand.Command.Length).Trim().ToLowerInvariant() : "";
            try
            {
                if (arg == "" || arg == "status") Status();
                else if (arg == "selftest") SelfTest.Run(Say);
                else if (arg == "frametime" || arg.StartsWith("frametime ",
                             StringComparison.Ordinal))
                {
                    if (FrameTime.Running) Say("already timing");
                    else
                    {
                        var rest = arg.Length > 9 ? arg.Substring(9).Trim() : "";
                        int n = 300;
                        var bits = rest.Split(' ');
                        if (bits.Length > 0 && bits[0].Length > 0)
                            int.TryParse(bits[0], out n);
                        string label = bits.Length > 1
                            ? string.Join(" ", bits, 1, bits.Length - 1) : "";
                        FrameTime.Start(n > 0 ? n : 300, label, Say);
                    }
                }
                else if (arg == "screens") Screens();
                else if (arg == "sky") Sky();
                else if (arg == "weather")
                {
                    var buf = new double[WeatherBridge.Fields];
                    double sl = Layers.SeaLevel > 1000.0
                        ? Layers.SeaLevel : Layers.NominalSeaLevel;
                    if (!WeatherBridge.Sample(sl, 0.0, 0.0, buf))
                        Say("weather bridge has nothing yet: "
                            + WeatherBridge.Status());
                    else
                    {
                        Say(string.Format(
                            "wind {0:F1} m/s at {1:F0} deg, rain {2:F2} mm/h, "
                            + "rivers x{3:F2}",
                            buf[WeatherBridge.WindSpeed],
                            buf[WeatherBridge.WindHeading] * 180.0 / Math.PI,
                            buf[WeatherBridge.RainMmPerHour],
                            buf[WeatherBridge.RunoffMultiplier]));
                        Say(string.Format(
                            "cloud {0:F0} to {1:F0} m, {2:F1} flashes/min, "
                            + "surface {3:F1} C",
                            buf[WeatherBridge.CloudBase],
                            buf[WeatherBridge.CloudTop],
                            buf[WeatherBridge.FlashesPerMinute],
                            buf[WeatherBridge.SurfaceTempC]));
                        Say(string.Format(
                            "dew {0:F1} C, evaporation {1:F2} mm/day",
                            buf[WeatherBridge.DewPointC],
                            buf[WeatherBridge.EvaporationMmPerDay]));
                        Say(WeatherBridge.Status());
                        Say(WaterLookup.Status());
                        Say(Closure.Status());
                        Say(Weather.Note);
                        Say(string.Format(
                            "day {0:F2} of this world, {1:F0}% through it;"
                            + " no calendar exists in the game so this is a"
                            + " COUNT, not a date",
                            Weather.DayNumber,
                            Weather.DayFraction * 100.0));
                    }
                }
                else Say("unknown. try: " + Brand.Command
                         + " status | selftest | frametime [frames] [label] "
                         + "| weather | screens | sky");
            }
            catch (Exception e) { Log.Ex("OnMessage", e); Say("error, see the log"); }
        }

        static void Say(string s)
        {
            Log.Line("chat: " + s);
            try { MyAPIGateway.Utilities.ShowMessage(Brand.Prefix, s); } catch { }
        }

        /// <summary>Is the app actually on offer, and is anything drawing it?
        /// Two different claims, reported separately, because a plugin that
        /// loads cleanly and offers nothing looks exactly like one that
        /// works.</summary>
        void Screens()
        {
            Say(ScriptRegister.Status());
            Say("terminal controls "
                + (WeatherControls.Hooked ? "offered (" + WeatherControls.Count
                    + ")" : "NOT HOOKED"));
            Say(WeatherScreen.LiveCount + " screen(s) running it, "
                + WeatherScreen.Draws + " draw(s)");
            if (WeatherScreen.Draws > 0)
                Say("last draw " + WeatherScreen.LastSprites + " sprites in "
                    + WeatherScreen.LastDrawMs.ToString("F2") + " ms");
            Say(WeatherScreen.LastNote);
            if (WeatherScreen.LiveCount == 0)
                Say("to put it on a screen: the block's terminal, Content >"
                    + " Script, then \"" + WeatherScreen.DisplayName + "\"");
        }

        /// <summary>What the weather is, where it came from, and whether the
        /// game's own weather really is switched off.</summary>
        void Sky()
        {
            Say(WeatherDirector.Status());
            var f = Weather.Frame();
            if (f == null || !f.Valid)
            { Say("no forecast yet: " + (f == null ? "no planet" : f.Why)); return; }
            var n = f.Now;
            Say(string.Format("{0}: {1:F1} C, dew {2:F1}, cloud {3}, wind"
                + " {4:F1} m/s", WeatherTypes.Name(n.Kind), n.TempC,
                n.DewPointC, Report.Oktas(n.CloudCover), n.WindSpeedMs));
            Say(string.Format("{0} {1:F2} mm/h ({2:F2} convective +"
                + " {3:F2} large-scale)", Precipitation.Name(n.Phase),
                n.RainMmPerHour, n.ConvectiveMmPerHour,
                n.StratiformMmPerHour));
            if (n.SnowDepthMmPerHour > 0.0)
                Say(string.Format("piling up at {0:F1} mm/h of depth",
                    n.SnowDepthMmPerHour));
            if (n.HailDiameterM > 0.0)
                Say(string.Format("hail up to {0:F0} mm",
                    n.HailDiameterM * 1000.0));
            Say(string.Format("visibility {0}",
                n.VisibilityM > 1e6 ? "unlimited"
                    : n.VisibilityM.ToString("F0") + " m"));
            Say(string.Format("ascent: mean circulation {0:F2} mm/s, wave"
                + " {1:F2} mm/s, ground {2:F0} mm/s",
                n.MeanAscentMs * 1000.0, n.WaveAscentMs * 1000.0,
                n.OrographicMs * 1000.0));
            Say(string.Format("ground {0:F0} m; the hills upwind took {1:F0}"
                + " per cent of the air's water and left it {2:F1} K warmer",
                n.GroundM, n.DryingRatio * 100.0, n.FoehnWarmingK));
            Say(Terrain.Status());
            Say("clouds on this body: "
                + (Layers.BodyHasClouds ? "YES - " : "NONE - ")
                + Layers.BodyCloudNote
                + (Layers.BodiesWithout > 0
                   ? string.Format("  ({0:N0} bodies ruled out so far)",
                                   Layers.BodiesWithout) : ""));
            Say(string.Format(
                "airmass: {0:N0} rebuilds, {1:N0} skipped because the sounding"
                + " had not moved ({2:P0} saved; each one is a plume rise, a"
                + " night profile and the upper decks)",
                Layers.s_rebuilds, Layers.s_skippedRebuilds,
                Layers.s_rebuilds + Layers.s_skippedRebuilds > 0
                    ? Layers.s_skippedRebuilds
                      / (double)(Layers.s_rebuilds + Layers.s_skippedRebuilds)
                    : 0.0));
            Say(SnowStore.Status());
            Say(SoilStore.Status());
            Say(Cache.Status());
            var ctx = Climatology.Context;
            Say(string.Format("this planet evaporates {0:F2} mm/day and the"
                + " water budget allows {1:F0} per cent of what the"
                + " circulation would condense",
                ctx.MeanEvaporationMmPerDay, ctx.SupplyFactor * 100.0));
        }

        void Status()
        {
            Say("shader patch " + (Shaders.Patched ? "applied" : "NOT APPLIED")
                + ", spliced " + Shaders.Hits + "x, skipped " + Shaders.Skipped
                + ", failed " + Shaders.Failed);
            if (Shaders.LastError != null) Say("last splice error: " + Shaders.LastError);
            if (Shaders.LastSeen != null) Say("source: " + Shaders.LastSeen);
            Say("layer patch " + (Layers.Patched ? "applied" : "NOT APPLIED")
                + ", rewritten " + Layers.Rewritten + ", disabled " + Layers.Disabled);
            Say("textures " + (Layers.TextureStem ?? "MISSING"));
            double sh = Layers.ShellRadiusFor(Layers.SeaLevel, Layers.MaxHill);
            double gd = Layers.GroundDatum(Layers.SeaLevel, Layers.MaxHill);
            Say(string.Format("avg radius {0:F0} m, max hill {1:F0} m, ground datum {2:F0} m",
                              Layers.SeaLevel, Layers.MaxHill, gd));
            Say(string.Format("night deck {0:F0}..{1:F0} m above the ground, "
                              + "optical depth {2:F1} (day {3:F1})",
                              Layers.NightProfile.BaseM, Layers.NightProfile.TopM,
                              Layers.NightProfile.VerticalOpticalDepth(),
                              Layers.Profile.VerticalOpticalDepth()));
            Say(string.Format("shell {0:F0} m, deck {1:F0}..{2:F0} m above the ground "
                              + "({3:F0}..{4:F0} m above average radius)",
                              sh, Layers.Profile.BaseM, Layers.Profile.TopM,
                              gd + Layers.Profile.BaseM - Layers.SeaLevel,
                              gd + Layers.Profile.TopM - Layers.SeaLevel));
            if (Shaders.Hits == 0)
                Say("the shader has not been compiled yet - if clouds look stock, the "
                    + "precompiled cache may be serving the old one");
        }

        public void Dispose()
        {
            try
            {
                if (_harmony != null) _harmony.UnpatchAll(_harmony.Id);
                WeatherControls.Unhook();
                WeatherScreen.ForgetAll();
                WeatherDirector.Release();
                // One last write, so a session's work is not thrown away.
                Weather.SaveClimatology(true);
                if (_chatHooked && MyAPIGateway.Utilities != null)
                    MyAPIGateway.Utilities.MessageEntered -= OnMessage;
            }
            catch { }
            Log.Line("unloaded");
            Log.Close();
        }
    }
}
