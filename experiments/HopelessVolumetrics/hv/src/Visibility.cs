// Visibility.cs - the simulation's visibility, in the units the engine's fog
// actually uses.
//
// WHY THIS IS A SHORT FILE, and why that is the point.
//
// WeatherType.cs has computed visibility for a long time - in rain from the
// Marshall-Palmer drop distribution, in snow from a measured relation, in fog
// from the fog's own liquid water - and every one of those is a Koschmieder
// visibility: the distance at which contrast falls to two per cent, which is
// V = 3.912 / sigma for an extinction coefficient sigma.
//
// The engine's fog, read out of Lighting/Fog.hlsli rather than assumed, is
//
//     FogUniform(dist, density) = 1 - exp(-dist * density)
//     colour = lerp(colour, fogColour, mult * FogUniform(dist, density))
//
// which is Beer-Lambert with `density` AS the extinction coefficient. So the
// two meet exactly and the conversion is one division. Nothing here is fitted
// or tuned; the simulation was already speaking the engine's language and
// nobody had introduced them.
//
// MySectorWeatherComponent exposes FogDensityOverride and
// FogMultiplierOverride as nullable properties with public setters, and
// replaces FogProperties.FogDensity with the override on every weather update.
// So this needs no Harmony patch at all - which is worth saying, because a
// patch into the engine's render path would have been a far worse way to do
// the same thing.
using System;

namespace HopelessVolumetrics
{
    public static class Visibility
    {
        /// <summary>The engine clamps the distance it fogs over, from
        /// Lighting/Fog.hlsli:
        ///
        ///     dist = clamp(dist, 0, 1000);
        ///
        /// so fog cannot thicken beyond a kilometre however far away a thing
        /// is. Visibilities SHORTER than this are reproduced exactly;
        /// visibilities longer than it are rendered as a haze that stops
        /// deepening at 1 km. Stated rather than worked around: it is the
        /// engine's limit, and a plugin cannot move it from here.</summary>
        public const double EngineFogClampM = 1000.0;

        /// <summary>Thickest fog worth asking for. At a visibility of ten
        /// metres the extinction is already 0.39 per metre and the player
        /// cannot see their own landing gear; below that the number stops
        /// meaning anything and starts risking a float problem in the
        /// engine.</summary>
        public const double MinVisibilityM = 10.0;

        /// <summary>Thinnest. Past this the fog is below a per cent at the
        /// engine's own clamp distance and setting it is indistinguishable
        /// from leaving it alone.</summary>
        public const double MaxVisibilityM = 100000.0;

        /// <summary>The extinction coefficient, per metre, for a Koschmieder
        /// visibility - which is exactly what the engine wants as
        /// FogDensity.</summary>
        public static double FogDensity(double visibilityM)
        {
            double v = visibilityM;
            if (double.IsNaN(v) || v <= 0.0) return 0.0;
            if (v < MinVisibilityM) v = MinVisibilityM;
            if (v > MaxVisibilityM) v = MaxVisibilityM;
            return WeatherTypes.Koschmieder / v;
        }

        /// <summary>And back again, so a test can check the round trip rather
        /// than trusting one direction of the arithmetic.</summary>
        public static double VisibilityFrom(double fogDensity)
        {
            if (fogDensity <= 0.0) return double.PositiveInfinity;
            return WeatherTypes.Koschmieder / fogDensity;
        }

        /// <summary>How obscured something at this distance will ACTUALLY be
        /// on screen, including the engine's clamp. This is the number a
        /// player experiences, so it is the one the tests assert.</summary>
        public static double ObscuredAt(double distM, double visibilityM,
                                         double multiplier = 1.0)
        {
            if (distM <= 0.0) return 0.0;
            double d = Math.Min(distM, EngineFogClampM);
            double f = multiplier * (1.0 - Math.Exp(-d * FogDensity(visibilityM)));
            return f < 0.0 ? 0.0 : (f > 1.0 ? 1.0 : f);
        }

        /// <summary>True when the simulated visibility is short enough that the
        /// engine can show it honestly - that is, within the clamp.
        ///
        /// Worth having as a test rather than a comment: it is the difference
        /// between "the fog is as thick as the model says" and "the fog is as
        /// thick as the engine can draw".</summary>
        public static bool WithinEngineRange(double visibilityM)
        {
            return visibilityM > 0.0 && visibilityM <= EngineFogClampM;
        }
    }
}
