// 2026-11-06 WATER COLOUR AND CLARITY BY TYPE AND PLACE, ported from Hopeless Waters (src/Worlds/WaterOptics.cs, 2026-10-31).
// Owner (for Waters): "the color shouldn't be a catch all it should be dependent on the type of water and the location", and
// "It needs to be natural, but not blindingly dark". Owner (for Fathom, 2026-11-05): get Fathom closer to what the water plug-in
// does, for the workshop. Mod-safe: no shader, no reflection, plain arithmetic.
//
// WHAT FATHOM HAD BEFORE. One colour for every body on the planet (the sea's Jerlov spectrum), and under water the engine fog's
// colour went LINEARLY TO BLACK over 400 m (FogBlackoutDepthM), a painted constant with no water in it.
//
// WHAT THIS GIVES.
//   1. A type per body, from its place (temperature at its level, height over the sea, size, outlet): Waters' Classify rules.
//   2. Under water the fog's light falls as the water's own Kd says (Beer-Lambert of downwelling light, E(z) = E(0) exp(-Kd z)),
//      never under a floor, so deep water is a dark water colour and NEVER BLACK (the VRAGE3 note, vault 2026-10-08: deep water
//      never goes black).
//   3. Green and brown water (coastal, eutrophic, humic) take their Forel-Ule hue on the surface and under it. A brown lake is
//      not blue underneath (owner, Waters 2026-10-31: "when the waters surface is brown it shouldnt switch to blue underneath").
//   The blue types keep the hue Fathom already draws (its own spectrum), so the sea David tested does not change colour.
//
// WHERE THE NUMBERS COME FROM (the same sources as Waters; see its header for the long form)
//   Hue: Forel-Ule (FU) class chromaticity, Novoa, Wernand & van der Woerd 2013, J. Eur. Opt. Soc. 8, 13057.
//   Kd490 and Secchi: MEDIANS per FU class, Pitarch, van der Woerd, Brewin & Zielinski 2019, Remote Sens. Environ. 231, 111249.
//   Glacial: Secchi 2 m UNSOURCED (inside the published spread, Peoples et al. 2025); Kd = 0.93 / Secchi (Koenings & Edmundson
//   1991, Limnol. Oceanogr. 36, 91).
//   Natural sight under water: y = 4.8 / c (Zaneveld & Pegau 2003), c = 7.5 / Secchi - Kd (Aas et al. 2014, Ocean Sci. 10, 177).
//   Engine fog: Content/Shaders/Lighting/Fog.hlsli is fog = mult * (1 - exp(-dist * density)) (read by Revale, Waters FogShader
//   header), so the density is an extinction per metre and sight = 4.8 / density.
//
// GAME CHOICES (marked, all Waters' values that David accepted):
//   SunFloor 0.12   the light left at the eye is never under 12% (Waters UnderwaterModel.SunLeft floor).
//   ColourFloor 0.02 the fog colour's brightest channel is never under this (Waters GameMinBright).
//   SurfaceBright 0.34 Fathom's own surface brightness (PlanetWater.Tint), so the crossing has no step.
//   The sun is taken overhead (no Snell slant): a mod has no clean sun direction here; marked.
//   Fathom has no inflow per lake, so Waters' glacial test (meltwater inflow) is reduced to cold and high: marked.
using System;
using VRageMath;

namespace HopelessFathom
{
    public enum WaterType : byte { WarmOpen = 0, CoolOpen = 1, Coastal = 2, SandShallow = 3, Mountain = 4, Glacial = 5, Eutrophic = 6, Humic = 7, River = 8 }

    public static class WaterTypes
    {
        /// <summary>Off: the old look (one spectrum, linear fade to black under water). Kept switchable.</summary>
        public static bool Enabled = true;

        public const int Count = 9;
        public const WaterType Default = WaterType.CoolOpen;
        public const double SunFloor = 0.12, ColourFloor = 0.02, SurfaceBright = 0.34;   // GAME CHOICE (header)
        public const double SightK = 4.8, SecchiGamma = 7.5;

        // per type: FU, Kd490 (m^-1), Secchi (m). Pitarch 2019 medians; Glacial see header.
        static readonly int[] FUc = { 2, 5, 8, 4, 4, 5, 11, 16, 14 };
        static readonly double[] KdT = { 0.037, 0.099, 0.372, 0.069, 0.069, 0.465, 0.781, 2.061, 1.345 };
        static readonly double[] SdT = { 25.12, 9.95, 3.32, 13.63, 13.63, 2.0, 1.66, 0.73, 1.01 };
        // FU hue (Novoa 2013 chromaticity -> linear sRGB, max 1) for the green and brown types; null = keep Fathom's blue.
        static readonly Vector3?[] HueT =
        {
            null, null,
            new Vector3(0.252f, 1f, 0.373f),     // Coastal   FU 8
            null, null, null,                    // SandShallow, Mountain, Glacial
            new Vector3(0.597f, 1f, 0.116f),     // Eutrophic FU 11
            new Vector3(1f, 0.641f, 0.055f),     // Humic     FU 16
            new Vector3(1f, 0.917f, 0.087f),     // River     FU 14 (Fathom draws no rivers; kept so the table equals Waters')
        };

        public static int FU(WaterType t) { return FUc[(int)t]; }
        public static double Kd(WaterType t) { return KdT[(int)t]; }
        public static double Secchi(WaterType t) { return SdT[(int)t]; }
        public static bool HasOwnHue(WaterType t) { return HueT[(int)t].HasValue; }
        public static Vector3 Hue(WaterType t) { return HueT[(int)t] ?? Vector3.Zero; }

        /// <summary>The natural black-target sight in this water, metres (y = 4.8 / c, c = 7.5 / Secchi - Kd).</summary>
        public static double NaturalSight(WaterType t)
        {
            double c = Math.Max(0.01, SecchiGamma / SdT[(int)t] - KdT[(int)t]);
            return SightK / c;
        }

        /// <summary>Waters' Classify, with what Fathom knows. areaKm2 NaN = small (not in the lake catalogue); outlet unknown = true.</summary>
        public static WaterType Classify(bool sea, double tempC, double altitudeM, double areaKm2, bool endorheic)
        {
            if (double.IsNaN(tempC)) return Default;
            if (sea) return tempC >= 20.0 ? WaterType.WarmOpen : WaterType.CoolOpen;
            if (tempC < 0.0 && altitudeM > 800.0) return WaterType.Glacial;                      // GAME CHOICE: no inflow data
            if (altitudeM > 1200.0 || tempC < 2.0) return WaterType.Mountain;                    // high or cold: clear
            if (tempC >= 16.0 && altitudeM < 600.0) return WaterType.Eutrophic;                  // warm lowland: algae
            bool small = double.IsNaN(areaKm2) || areaKm2 < 20.0;
            if (tempC < 10.0 && altitudeM < 500.0 && small) return WaterType.Humic;              // cool lowland, small: forest water
            if (endorheic && tempC >= 10.0) return WaterType.Eutrophic;                          // closed and warm: nutrients stay
            return WaterType.Mountain;
        }

        /// <summary>Light left at the eye's depth, 0..1: E(z)/E(0) = exp(-Kd z), never under SunFloor. kdScale turns real Kd into game Kd.</summary>
        public static double LightAt(WaterType t, double depthGameM, double kdScale)
        {
            if (!(depthGameM > 0.0)) return 1.0;
            double k = KdT[(int)t] * (kdScale > 0.0 ? kdScale : 1.0);
            return Math.Max(SunFloor, Math.Exp(-k * depthGameM));
        }

        /// <summary>The fog colour under this water: the hue (the type's own, or Fathom's blue 'blue') at the surface brightness, times
        /// the light left, never under ColourFloor on its brightest channel.</summary>
        public static Vector3 FogColour(WaterType t, Vector3 blue, double depthGameM, double kdScale)
        {
            Vector3 h = HueT[(int)t] ?? blue;
            float m = Math.Max(h.X, Math.Max(h.Y, h.Z));
            if (m <= 1e-6f) h = new Vector3(0.05f, 0.4f, 1f); else h /= m;
            double level = SurfaceBright * LightAt(t, depthGameM, kdScale);
            if (level < ColourFloor) level = ColourFloor;
            return h * (float)level;
        }

        // ---- 2026-11-06 LIQUIDS THAT ARE NOT WATER, as Hopeless Waters draws them (Worlds/LiquidFog.cs, the shader's HW_BODY_*) ----
        //   methane  K 0.15 /m (GAMEPLAY: Titan amber, the owner's choice), tea-amber hue 1 : 0.47 : 0.12
        //   bloom    K 1.0 /m (GAMEPLAY: a dense bloom, the bed gone within a metre or two), green-brown hue 0.59 : 1 : 0.35
        //   under it: the engine fog at density K, colour hue x 0.10 x exp(-depth K / 3) (CHOSEN in Waters: "darker with depth at a
        //   third of the liquid's rate"); Waters also scales by daylight and immersion, which Fathom does not read here.
        public static byte LiquidHere = WaterLiquids.WaterKind;
        public static bool OddLiquid { get { return LiquidHere == WaterLiquids.MethaneKind || LiquidHere == WaterLiquids.BloomKind; } }
        public static Vector3 LiquidHue(byte kind) { return kind == WaterLiquids.BloomKind ? new Vector3(0.59f, 1f, 0.35f) : new Vector3(1f, 0.47f, 0.12f); }
        public static double LiquidK(byte kind) { return kind == WaterLiquids.BloomKind ? 1.0 : 0.15; }
        public static void LiquidFog(byte kind, double depth, out Vector3 colour, out float density)
        {
            double k = LiquidK(kind), mb = 0.10 * Math.Exp(-Math.Max(0, depth) * k / 3);
            colour = LiquidHue(kind) * (float)mb;
            density = (float)k;
        }

        // ---- the probe: what the eye's water is, and why ----
        public static WaterType Here = Default;
        public static string Why = "not classified yet";
        public static int Changes;
        public static string Describe(WaterType t)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return string.Format(inv, "type {0} (FU {1}), Kd490 {2:0.000} /m, Secchi {3:0.00} m, natural sight {4:0.0} m, {5} hue",
                t, FUc[(int)t], KdT[(int)t], SdT[(int)t], NaturalSight(t), HasOwnHue(t) ? "own FU" : "Fathom blue");
        }
    }
}
