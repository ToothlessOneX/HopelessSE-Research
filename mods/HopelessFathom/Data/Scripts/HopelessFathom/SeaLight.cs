// Hopeless Fathom -- DOWNWELLING LIGHT, as an actual light.
//
// THE OPENING
// -----------
// `Sandbox.Game.Lights` is an open ModApi namespace, which nothing in this
// project had noticed until the whitelist was decoded. `MyLights.AddLight()` is
// STATIC and returns a `MyLight` carrying Position, Color, Range, Intensity,
// Falloff, GlossFactor, DiffuseFactor, LightOn and LightType. So a mod can put a
// real light in the world -- one the engine lights geometry with -- without going
// anywhere near the renderer.
//
// WHAT IT IS FOR, AND WHAT IT IS NOT
// ----------------------------------
// The underwater view is already the engine's volumetric fog
// (FogDensityOverride / FogColorOverride), and that is the right mechanism: it
// darkens with DISTANCE THROUGH the water, which is why a torch still works down
// there. Fog is the correct answer to "how far can I see" and it is a
// DIRECTIONLESS answer. What it cannot say is which way the light came from.
//
// Real water underneath is lit from ABOVE. Downwelling irradiance falls as
// exp(-Kd * depth) and the spectrum narrows as it goes -- red is gone at 15.6 m
// on this planet, green at 53.1, blue not until 116.9 -- which is why deep water
// reads blue-green and why a diver's own shadow falls on the bed beneath them.
// One light above the camera, coloured by the water's own transmittance at that
// depth, puts that direction back.
//
// *** THIS IS NOT CAUSTICS. *** Caustics are a focused projection of the
// surface's refraction onto the bed and need a projector or a texture, which a
// point light cannot do. Saying so here so nobody reads this file as a caustics
// implementation and wonders why the pattern never appears.
//
// ONE LIGHT, NOT A FIELD OF THEM. It follows the camera, so it costs the same
// whatever the depth, and it is removed the moment the camera leaves the water.
using System;
using Sandbox.ModAPI;
using Sandbox.Game.Lights;
using VRageMath;

namespace HopelessFathom
{
    public static class SeaLight
    {
        public static bool Enabled = true;

        /// <summary>Metres ABOVE the camera the light sits -- the direction light comes from.</summary>
        public static double HeightM = 12.0;

        /// <summary>Light range as a multiple of the photic depth, clamped below.</summary>
        public static double RangeFromPhotic = 0.45;
        public static double RangeMinM = 20.0;
        public static double RangeMaxM = 120.0;

        /// <summary>Peak intensity just under the surface. Falls with depth from there.</summary>
        public static float SurfaceIntensity = 1.6f;

        /// <summary>Falloff exponent. 1 is linear, 2 is inverse-square-ish in SE's model.</summary>
        public static float Falloff = 1.4f;

        public static bool Live { get { return s_light != null; } }
        public static int Failures;
        static MyLight s_light;
        static bool s_dead;
        static double s_lastDepth = -1.0;

        /// <summary>
        /// Called from the sim half with the camera's depth. Positive means submerged.
        /// </summary>
        public static void Update(Vector3D eye, Vector3D up, double depthM, double photicM)
        {
            if (!Enabled || s_dead) { Off(); return; }
            try
            {
                if (!(depthM > 0.0))
                {
                    // Above the waterline there is no downwelling to represent; the sky is
                    // already lighting everything directly.
                    Off();
                    return;
                }

                if (s_light == null)
                {
                    s_light = MyLights.AddLight();
                    if (s_light == null) { s_dead = true; return; }
                    s_light.Start("HopelessFathom_Downwelling");
                    // MyLightType has exactly two values -- DEFAULT = 0 and SPOTLIGHT = 1.
                    // There is no POINT; DEFAULT *is* the point light. Read from the enum's own
                    // literals rather than assumed, because "POINT" is the name every other
                    // engine uses and it compiles nowhere here.
                    s_light.LightType = MyLightType.DEFAULT;
                    s_light.LightOn = true;
                }

                // The colour IS the water's transmittance at this depth. WaterTint already
                // integrates Pope & Fry absorption over the path, so this is not a hand-picked
                // blue -- it is the spectrum that actually survives to here, and it narrows on
                // its own as the camera descends.
                Vector4 t = PlanetWater.WaterTint(depthM);
                s_light.Color = new Color(
                    MathHelper.Clamp(t.X, 0f, 1f),
                    MathHelper.Clamp(t.Y, 0f, 1f),
                    MathHelper.Clamp(t.Z, 0f, 1f));

                // Intensity falls as the Beer-Lambert fraction still arriving. Photic depth is
                // the 1% level by definition, so depth/photic is a natural normaliser and the
                // light is all but gone by the time the eye is past it.
                double frac = photicM > 1.0 ? Math.Exp(-4.605 * (depthM / photicM)) : 0.0;
                s_light.Intensity = (float)(SurfaceIntensity * MathHelper.Clamp(frac, 0.0, 1.0));

                double range = MathHelper.Clamp(photicM * RangeFromPhotic, RangeMinM, RangeMaxM);
                s_light.Range = (float)range;
                s_light.Falloff = Falloff;
                // Above the camera, toward the surface, but never ABOVE the surface -- a light
                // in the air would light the sea from outside and defeat the point.
                double lift = Math.Min(HeightM, Math.Max(0.5, depthM * 0.8));
                s_light.Position = eye + up * lift;
                s_light.UpdateLight();
                s_lastDepth = depthM;
            }
            catch (Exception e)
            {
                Failures++;
                if (Failures > 4)
                {
                    s_dead = true;
                    FathomLog.Line("sealight: off after " + Failures + " failures -- " + e.Message);
                }
                Off();
            }
        }

        public static void Off()
        {
            if (s_light == null) return;
            try { s_light.LightOn = false; s_light.UpdateLight(); MyLights.RemoveLight(s_light); }
            catch { }
            s_light = null;
            s_lastDepth = -1.0;
        }

        public static void Forget() { Off(); s_dead = false; Failures = 0; }

        public static string Report()
        {
            return "sealight=" + (s_dead ? "OFF" : (s_light != null
                   ? ("on at " + s_lastDepth.ToString("0") + " m deep") : "above water"));
        }
    }
}
