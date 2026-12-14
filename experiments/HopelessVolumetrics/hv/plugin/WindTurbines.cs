// WindTurbines.cs - the simulation's wind, delivered to the game's turbines.
//
// THE FIRST THING IN THIS PLUGIN WITH A GAMEPLAY CONSEQUENCE. Everything else
// it does is visual: clouds, storms, lightning, a weather screen. A player
// flying through all of it does nothing differently. This changes what a base
// produces, and therefore where a player builds one.
//
// WHAT THE GAME DOES TODAY, read out of its own IL rather than assumed:
//
//     MyPlanet.GetWindSpeed(worldPosition)
//         = GetAirDensity(worldPosition) * Atmosphere.MaxWindSpeed
//
// MaxWindSpeed is 80 for every stock planet. There is no direction in it, no
// weather, no time of day, no season, no storm - a turbine's output is a
// function of ALTITUDE ALONE. SpaceEngineers.Game's MySharedWindComponent
// calls that one method and caches the result per grid, so this single hook
// reaches every wind turbine in the world.
//
// A POSTFIX, NOT A PREFIX, and that choice is most of why this is small: the
// game has already computed its own density and its own MaxWindSpeed by the
// time we are called, so the patch has one job - multiply by how windy this
// place is against a typical one. The altitude behaviour players already know
// is preserved exactly, because it is still the game's own number underneath.
using System;
using System.Reflection;
using HarmonyLib;
using Sandbox.Game.Entities;
using VRageMath;

namespace HopelessVolumetrics.Plugin
{
    internal static class WindTurbines
    {
        internal static bool Patched;

        /// <summary>The typical surface wind for this planet, m/s. Solved once
        /// and reused: it is 888 evaluations of the wind field, which is far
        /// too much to do inside a method the game may call per grid per
        /// update.</summary>
        internal static double Typical;
        static bool s_haveTypical;

        /// <summary>How many times the patch has run, and how many of those
        /// left the stock value alone. SelfTest reads these: a patch that is
        /// installed but never reached, or that always falls through, looks
        /// exactly like a working one from outside.</summary>
        internal static long Calls, Passed;
        internal static double LastRatio = 1.0;

        internal static bool Apply(Harmony h)
        {
            if (Patched) return true;
            try
            {
                var planet = AccessTools.TypeByName("Sandbox.Game.Entities.MyPlanet");
                if (planet == null) { Log.Line("WindTurbines: MyPlanet not found"); return false; }
                var m = AccessTools.Method(planet, "GetWindSpeed", new Type[] { typeof(Vector3D) });
                if (m == null) { Log.Line("WindTurbines: GetWindSpeed not found"); return false; }
                h.Patch(m, null, new HarmonyMethod(
                    typeof(WindTurbines).GetMethod("WindPostfix",
                        BindingFlags.Static | BindingFlags.NonPublic)));
                Patched = true;
                Log.Line("WindTurbines: patched MyPlanet.GetWindSpeed");
                return true;
            }
            catch (Exception e) { Log.Ex("WindTurbines.Apply", e); return false; }
        }

        /// <summary>The typical wind for the current synoptic state, solved at
        /// most once per state.</summary>
        internal static double TypicalFor(Synoptic syn)
        {
            if (!s_haveTypical)
            {
                Typical = WindPower.TypicalSurfaceSpeed(
                    Layers.Wind, syn, WeatherField.AnemometerHeightM);
                s_haveTypical = true;
            }
            return Typical;
        }

        /// <summary>Drop the cached typical wind. Called when the airmass is
        /// rebuilt, because Layers.Wind is one of its inputs.</summary>
        internal static void Invalidate() { s_haveTypical = false; }

        static void WindPostfix(MyPlanet __instance, Vector3D worldPosition,
                                 ref float __result)
        {
            long tp = Perf.Start();
            try
            {
                Calls++;
                // Vacuum, or off the planet entirely: the game's answer is
                // already right and there is nothing to scale.
                if (__result <= 0.0f || float.IsNaN(__result)) { Passed++; return; }

                if (__instance == null) { Passed++; return; }
                Vector3D up = worldPosition - __instance.PositionComp.GetPosition();
                double len = up.Length();
                if (len <= 1.0) { Passed++; return; }
                up /= len;

                // The planet's own frame, the same convention Weather.cs and
                // the cloud shader use: y is up in the engine's world.
                double latDeg = Math.Asin(Math.Max(Math.Min(up.Y, 1.0), -1.0))
                              * 180.0 / Math.PI;
                double lonRad = Math.Atan2(up.Z, up.X);

                // Deterministic, and the same one Weather.Build uses.
                var syn = Synoptic.Earthlike();
                double typical = TypicalFor(syn);
                if (!(typical > 0.0)) { Passed++; return; }

                double sim = Layers.Wind.SpeedAtPoint(
                    syn, latDeg, lonRad, WeatherField.AnemometerHeightM);
                double ratio = WindPower.Scale(sim, typical);
                LastRatio = ratio;
                __result = (float)(__result * ratio);
            }
            catch (Exception e)
            {
                // NEVER let this throw into the game's power path. A turbine
                // that stops working because of an exception here is a bug
                // report about the base, not about the weather.
                Passed++;
                Log.Ex("WindTurbines.WindPostfix", e);
            }
            finally { Perf.Stop(Perf.Wind, tp); }
        }
    }
}
