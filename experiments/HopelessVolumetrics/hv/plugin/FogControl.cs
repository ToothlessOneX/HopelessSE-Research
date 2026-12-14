// FogControl.cs - the simulation's visibility, delivered to the player's eyes.
//
// The second thing in this plugin with a gameplay consequence. A ship at
// 100 m/s in the fog this produces has about a second of warning, which is a
// reason to slow down, fly higher, or wait - decisions the weather could not
// previously ask anyone to make.
//
// NO HARMONY PATCH, and that is worth saying. MySectorWeatherComponent carries
//
//     Nullable<float> FogDensityOverride      { get; set; }
//     Nullable<float> FogMultiplierOverride   { get; set; }
//
// as public properties, and on every weather update it replaces
// FogProperties.FogDensity with the override when one is set. So this is a
// property assignment rather than a patch into the engine's render path.
//
// THE UNITS ARE AN IDENTITY. Lighting/Fog.hlsli computes
//
//     1 - exp(-dist * density)
//
// which is Beer-Lambert with density as the extinction coefficient, and the
// simulation's visibilities are Koschmieder visibilities - the distance at
// which contrast falls to two per cent, V = 3.912 / sigma. So the conversion
// is one division and nothing is fitted. src/Visibility.cs holds it, with no
// game types, so the test suite checks the number the engine receives.
using System;
using Sandbox.Game.World;

namespace HopelessVolumetrics.Plugin
{
    internal static class FogControl
    {
        /// <summary>Set while we are driving the fog, so Release can put it
        /// back exactly as we found it.</summary>
        internal static bool Driving;

        /// <summary>What the engine was last told, for the self test and the
        /// status command. A control that is installed but never reaches the
        /// engine looks identical from outside.</summary>
        internal static double LastVisibilityM = double.NaN;
        internal static double LastDensity;
        internal static long Applied, Released;

        /// <summary>Visibility past which we stop overriding and hand the fog
        /// back to the game.
        ///
        /// The engine clamps its fog distance to a kilometre, so a visibility
        /// much longer than that is a haze the engine cannot deepen anyway -
        /// and leaving the stock fog alone in clear air means a world without
        /// weather looks exactly as it always did. Twice the clamp: far enough
        /// that the handover is never visible, close enough that real haze
        /// still reads.</summary>
        internal const double DriveBelowM = 2.0 * Visibility.EngineFogClampM;

        internal static void Tick(WeatherFrame frame)
        {
            try
            {
                if (MySession.Static == null) return;
                var fx = MySession.Static.WeatherEffects;
                if (fx == null) return;
                if (frame == null) { Release(); return; }

                double v = frame.Now.VisibilityM;
                if (double.IsNaN(v) || v <= 0.0 || v >= DriveBelowM)
                {
                    // Clear enough that the game's own fog is the better
                    // answer. Hand it back rather than hold it at a value it
                    // would not have chosen.
                    Release();
                    return;
                }

                double density = Visibility.FogDensity(v);
                if (!(density > 0.0)) { Release(); return; }

                fx.FogDensityOverride = (float)density;
                // Full obscuration at the visibility distance is the DEFINITION
                // of the visibility, so the multiplier has to be one or the
                // fog can never close in however thick the model says it is.
                fx.FogMultiplierOverride = 1.0f;
                LastVisibilityM = v;
                LastDensity = density;
                if (!Driving) { Driving = true; Applied++; }
            }
            catch (Exception e)
            {
                // Never throw into the weather update. A world that stops
                // ticking its weather because the fog maths went wrong is a
                // far worse outcome than fog that does not change.
                Log.Ex("FogControl.Tick", e);
                Release();
            }
        }

        /// <summary>Give the fog back to the engine. Called when the air is
        /// clear, on any fault, and on shutdown - a world played without this
        /// plugin afterwards must not be left in our fog for ever.</summary>
        internal static void Release()
        {
            try
            {
                if (!Driving) return;
                if (MySession.Static != null)
                {
                    var fx = MySession.Static.WeatherEffects;
                    if (fx != null)
                    {
                        fx.FogDensityOverride = null;
                        fx.FogMultiplierOverride = null;
                    }
                }
                Driving = false;
                LastVisibilityM = double.NaN;
                LastDensity = 0.0;
                Released++;
            }
            catch (Exception) { }
        }
    }
}
