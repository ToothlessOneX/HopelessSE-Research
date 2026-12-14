// TAKING THE WEATHER OFF THE GAME.
//
// WHAT SPACE ENGINEERS DOES, read out of Sandbox.Game.dll rather than
// assumed. MySectorWeatherComponent.UpdatePlanetDataServer runs on a timer and
// calls CreateRandomWeather(planet) for each planet with players near it. That
// method picks a weather from the planet's generator list at random, gives it
// a random position, a random radius, a random lifetime and a random
// intensity, and lets it go. Nothing about it depends on the time of day, the
// season, the latitude, the terrain, or on what the weather was five minutes
// ago. A desert can have a thunderstorm. A pole can have a heat wave. It is a
// slot machine with good particle effects.
//
// WHAT THIS DOES INSTEAD. The dice are stopped - a Harmony prefix on
// CreateRandomWeather returns false, so the game never spawns another weather
// of its own - and the simulation drives the game's own weather API in its
// place:
//
//     MySession.Static.WeatherEffects.SetWeather(name, radius, position,
//                                                verbose, velocity, length,
//                                                intensity)
//
// The name comes from the model's own classification (GameWeather), which is
// tested offline. The position is where the player is. The VELOCITY is the
// model's steering wind, turned into a world vector through the planet's own
// frame, so the system moves the way the model says the weather moves. The
// length is how long a system of that size takes to pass at that wind. The
// intensity is the model's intensity.
//
// The particle velocity override is set from the surface wind as well, so the
// rain falls at the angle this planet's wind actually implies rather than
// straight down.
//
// WHAT THIS CANNOT DO, said plainly. Weather is server state. On a client-side
// plugin against a dedicated server that does not have it, SetWeather is a
// local write the server will overwrite, and the suppression of
// CreateRandomWeather does not apply to the server either. It works in single
// player, and on a server running the plugin.
using System;
using System.Collections.Generic;
using HarmonyLib;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.SessionComponents;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game;
using VRageMath;

namespace HopelessVolumetrics.Plugin
{
    internal static class WeatherDirector
    {
        /// <summary>How often the model is asked what the weather is, seconds
        /// of real time. The forecast behind it is cached for fifteen, and a
        /// weather effect that changed more often than that would flicker.
        /// </summary>
        const double DecideSeconds = 10.0;

        /// <summary>How much the intensity has to move before the effect is
        /// replaced. Replacing it restarts the particle system, so doing it
        /// for a one per cent change would be visible and pointless.</summary>
        const double IntensityStep = 0.15;

        internal static bool Patched;
        internal static long Suppressed;        // random weathers refused
        internal static long Set;               // ours put in their place
        internal static string Current = "none";
        internal static WeatherKind CurrentKind = WeatherKind.Clear;
        internal static double CurrentIntensity;
        internal static string LastError;
        internal static string Note = "not run yet";

        static DateTime s_lastDecide = DateTime.MinValue;
        static Vector3D s_lastPos;
        static bool s_haveWeather;

        // ---- stopping the dice --------------------------------------------

        internal static void Apply(Harmony harmony)
        {
            try
            {
                // The three-argument form is the one that does the work; the
                // two-argument overload forwards to it, so patching this one
                // catches the timer, the chat command and the debug menu
                // alike.
                var target = AccessTools.Method(
                    typeof(MySectorWeatherComponent), "CreateRandomWeather",
                    new Type[] { typeof(MyPlanet), typeof(Action<string>),
                                 typeof(int?) });
                if (target == null)
                {
                    LastError = "CreateRandomWeather(MyPlanet, Action<string>,"
                              + " int?) not found";
                    Log.Line("weather director: " + LastError);
                    return;
                }
                harmony.Patch(target, new HarmonyMethod(
                    typeof(WeatherDirector).GetMethod("NoRandomWeather",
                        System.Reflection.BindingFlags.Static
                        | System.Reflection.BindingFlags.NonPublic)));
                Patched = true;
                Log.Line("weather director: the game's random weather is"
                         + " switched off; this plugin decides the weather");
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Log.Ex("WeatherDirector.Apply", e);
            }
        }

        /// <summary>A prefix that always declines. Returning false skips the
        /// original entirely, so no random weather is ever created - and
        /// nothing else in UpdatePlanetDataServer is touched, which matters
        /// because the same method is what EXPIRES old weather. Suppressing
        /// the scheduler and keeping the sweeper is exactly the split that is
        /// wanted.</summary>
        static bool NoRandomWeather()
        {
            Suppressed++;
            return false;
        }

        // ---- putting ours there -------------------------------------------

        internal static void Tick()
        {
            try
            {
                if (MySession.Static == null) return;
                var fx = MySession.Static.WeatherEffects;
                if (fx == null) { Note = "no weather component yet"; return; }

                var now = DateTime.UtcNow;
                if ((now - s_lastDecide).TotalSeconds < DecideSeconds) return;
                s_lastDecide = now;

                if (!Weather.HasPlace)
                { Note = "no planet under the camera"; return; }
                var frame = Weather.Frame();
                if (frame == null || !frame.Valid)
                { Note = "no forecast yet"; return; }

                var cam = MyAPIGateway.Session.Camera;
                if (cam == null) return;
                Vector3D pos = cam.Position;
                s_lastPos = pos;

                var planet = MyGamePruningStructure.GetClosestPlanet(pos);
                if (planet == null) { Note = "not near a planet"; return; }

                // The fog follows the simulated visibility every tick, not
                // only when the weather NAME changes: rain thickening from
                // 2 mm/h to 25 closes the air from seven kilometres to one
                // and a half without ever stopping being "rain".
                FogControl.Tick(frame);

                var kind = frame.Now.Kind;
                double intensity = Intensity(frame);

                bool changed = kind != CurrentKind
                    || Math.Abs(intensity - CurrentIntensity) >= IntensityStep
                    || !s_haveWeather;
                if (!changed) { Note = Describe(); return; }

                // Clear our own first. RemoveWeather takes a position and
                // removes whatever is over it, which is ours because nothing
                // else is making any.
                try { fx.RemoveWeather(pos); } catch (Exception) { }
                s_haveWeather = false;

                var family = GameWeather.FamilyOf(SubtypeOf(planet),
                                 planet.HasAtmosphere);
                var names = GameWeather.Names(kind, intensity, family);
                if (names.Count == 0)
                {
                    CurrentKind = kind;
                    CurrentIntensity = intensity;
                    Current = "none";
                    Note = Describe();
                    return;
                }

                Vector3D velocity = WindVector(pos, planet, frame);
                double radius = GameWeather.SystemRadiusM(
                    Weather.PlanetRadiusM, Synoptic.Earthlike().WaveNumber);
                int length = (int)GameWeather.SystemSeconds(
                    Weather.PlanetRadiusM, Math.Max(frame.Now.WindSpeedMs, 1.0),
                    Synoptic.Earthlike().WaveNumber);

                string used = null;
                for (int i = 0; i < names.Count; i++)
                {
                    bool ok = false;
                    try
                    {
                        ok = fx.SetWeather(names[i], (float)radius, pos,
                                 false, velocity, length,
                                 (float)Math.Max(intensity, 0.05));
                    }
                    catch (Exception e) { LastError = e.Message; }
                    if (ok) { used = names[i]; break; }
                }

                CurrentKind = kind;
                CurrentIntensity = intensity;
                if (used != null)
                {
                    Current = used;
                    s_haveWeather = true;
                    Set++;
                }
                else
                {
                    Current = "none";
                    LastError = "no effect out of " + string.Join(", ",
                                    names.ToArray()) + " was accepted";
                }

                // THE RAIN FALLS THE WAY THE WIND BLOWS. The game draws its
                // precipitation particles straight down unless told
                // otherwise; this is the model's own surface wind, so a gale
                // drives the rain sideways and a calm does not.
                try
                {
                    fx.ParticleVelocityOverride = (Vector3)velocity;
                }
                catch (Exception) { }

                Note = Describe();
                Log.Line("weather: " + Note);
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Log.Ex("WeatherDirector.Tick", e);
            }
        }

        /// <summary>Hand the weather back to the game. Called on unload, so a
        /// world played without the plugin afterwards is not left with our
        /// last effect sitting over it for ever.</summary>
        internal static void Release()
        {
            try
            {
                if (MySession.Static == null) return;
                var fx = MySession.Static.WeatherEffects;
                if (fx == null) return;
                FogControl.Release();
                if (s_haveWeather) { fx.RemoveWeather(s_lastPos); }
                fx.ParticleVelocityOverride = null;
                s_haveWeather = false;
            }
            catch (Exception) { }
        }

        /// <summary>How hard it is, on the scale the game's own intensity
        /// uses. The model's kind already carries its own measure, and this
        /// only guards the ends.</summary>
        static double Intensity(WeatherFrame f)
        {
            double v = 0.0;
            var k = f.Now.Kind;
            if (k == WeatherKind.Fog)
                v = f.Now.VisibilityM > 0.0
                    ? 1.0 - Math.Min(f.Now.VisibilityM / 1000.0, 1.0) : 1.0;
            else if (k == WeatherKind.Snow || k == WeatherKind.HeavySnow
                     || k == WeatherKind.Blizzard || k == WeatherKind.Sleet)
                v = Math.Min(f.Now.RainMmPerHour / 2.0, 1.0);
            else if (k == WeatherKind.Thunderstorm
                     || k == WeatherKind.SevereThunderstorm
                     || k == WeatherKind.Hail)
                v = Math.Min(f.Now.FlashesPerMinute / 10.0, 1.0);
            else if (k == WeatherKind.DustStorm || k == WeatherKind.HighWind)
                v = Math.Min(f.Now.WindSpeedMs / 30.0, 1.0);
            else
                v = Math.Min(f.Now.RainMmPerHour / 10.0, 1.0);
            return Math.Min(Math.Max(v, 0.05), 1.0);
        }

        /// <summary>The model's wind as a world vector.
        ///
        /// The model works in the planet's own tangent frame - east and north
        /// - and the game wants a world direction. The frame is built the same
        /// way Weather.Tick builds the latitude: the engine's y axis is the
        /// planet's north, so east is up crossed with it and north is east
        /// crossed with up. Getting this wrong would send every system the
        /// wrong way round the planet, which is why it is written out rather
        /// than guessed at.</summary>
        static Vector3D WindVector(Vector3D pos, MyPlanet planet,
                                   WeatherFrame f)
        {
            Vector3D up = pos - planet.PositionComp.GetPosition();
            double r = up.Length();
            if (r < 1.0) return Vector3D.Zero;
            up /= r;
            Vector3D east = Vector3D.Cross(up, Vector3D.Up);
            if (east.LengthSquared() < 1e-9)
                east = Vector3D.Cross(up, Vector3D.Right);
            east = Vector3D.Normalize(east);
            Vector3D north = Vector3D.Normalize(Vector3D.Cross(east, up));
            double h = f.Now.WindHeadingRad;
            double speed = Math.Max(f.Now.WindSpeedMs, 0.0);
            return (east * Math.Cos(h) + north * Math.Sin(h)) * speed;
        }

        static string SubtypeOf(MyPlanet planet)
        {
            try
            {
                if (planet.Generator != null && planet.Generator.Id.SubtypeName != null)
                    return planet.Generator.Id.SubtypeName;
            }
            catch (Exception) { }
            return "";
        }

        internal static string Describe()
        {
            return WeatherTypes.Name(CurrentKind) + " at "
                 + (CurrentIntensity * 100.0).ToString("F0") + " per cent, as "
                 + (Current.Length > 0 ? Current : "no effect")
                 + "; " + Suppressed + " random weather(s) refused, "
                 + Set + " of ours set";
        }

        internal static string Status()
        {
            return "weather director " + (Patched ? "ON" : "OFF")
                 + " - " + Describe()
                 + (LastError != null ? "; last error " + LastError : "");
        }
    }
}
