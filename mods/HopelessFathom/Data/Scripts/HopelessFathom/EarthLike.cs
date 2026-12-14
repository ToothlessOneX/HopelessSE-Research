// =============================================================================
//  FATHOM -- WHERE AN EARTHLIKE'S SEA COMES FROM
//  Hopeless Engineering.
// =============================================================================
//
//  This is the ONE seam between Fathom and the world. Everything else in this mod
//  is physics that does not care which planet it is on: the spectrum, the
//  shoaling, the break types, the foam, the spray ballistics, the Ekman spiral and
//  the buoyancy all take numbers and give numbers.
//
//  In ProcSys v3 a planet's climate came out of the generator -- parse v3's own
//  synthesized subtype name, look the key up in its config, and solve a climate
//  from the body's seed, luminosity, orbit and gravity. A vanilla EarthLike has
//  none of that: no seed, no orbit, no star. So this file supplies what the water
//  needs, and is honest about which parts are measured and which are chosen.
//
//  ---------------------------------------------------------------------------
//  WHAT IS MEASURED
//
//    gravity        off the planet's own generator definition. Real.
//    the ice line   SOLVED, by the same energy-balance model the water was built
//                   against -- and then CROSS-CHECKED against EarthLike's own
//                   snow bands, which is the part worth having. Keen's
//                   PlanetGeneratorDefinitions.sbc places Snow and Ice_03 under
//                   <Latitude Min="80" Max="90"/> and friends, so the game itself
//                   states where that planet is frozen. Two independent answers.
//    the waterline  a QUANTILE OVER REAL SAMPLED SURFACE RADII, not a sphere.
//                   One number decides how much is sea; where the coastline
//                   actually falls is measured off the planet.
//
//  WHAT IS CHOSEN, AND SAYS SO
//
//    OceanFraction  how much of EarthLike is sea. A vanilla planet has no orbit
//                   and no star, so THERE IS NOTHING TO DERIVE THIS FROM, and
//                   inventing a derivation would be worse than admitting a
//                   choice. Jakaria's mod authors it per planet subtype too.
//                   0.709 is Earth's -- the one defensible anchor for a planet
//                   whose whole premise is being Earth-like.
//
//  ---------------------------------------------------------------------------
//  AND IT SETTLES A CONTRADICTION THIS CODE HAS CARRIED SINCE 2026-09-28.
//
//  `Climate.SeaLevel` has had two meanings at once. It is DERIVED as a terrain
//  parameter -- `Clamp(Lerp(0.62, 0.3, Aridity) + IceFraction * 0.06, ...)` -- and
//  it is CONSUMED by the renderer as an AREA QUANTILE of ground radii. Those are
//  different quantities, and the record states the cost of confusing them: a v3
//  Earth came out 46.7% land against the 29.1% its own aridity claimed, "a 61%
//  error, in the right ballpark, with no symptom."
//
//  **FATHOM HAS EXACTLY ONE CONSUMER OF IT, SO IT GETS EXACTLY ONE MEANING: THE
//  FRACTION OF THE SURFACE THAT IS SEA.** Aridity is then set to its complement so
//  nothing downstream can disagree with it. That is not a fix to the v3 question --
//  that one is still open there -- it is this mod refusing to inherit it.

using System;
using Sandbox.Game.Entities;        // MyPlanet -- whitelisted, measured 2026-10-03
using Sandbox.ModAPI;

namespace HopelessFathom
{
    public static class EarthLike
    {
        /// <summary>
        /// Generator subtypes enabled in a new world before its water-selection file exists.
        /// Players can change the saved allowlist with `/water on` and `/water off`.
        /// </summary>
        // 2026-11-06 (owner: "every planet in the base solar system that can support water just like the plug-in"): the base
        // system's planets that Hopeless Waters' manifests give water -- EarthLike (sea + lakes), Alien (lakes, bloom), Mars (lakes),
        // Pertam (lakes), Titan (methane sea, water and methane lakes). Europa, Moon and Triton have none in the plugin either.
        public static string[] Subtypes = new[] { "EarthLike", "Alien", "Mars", "Pertam", "Titan" };

        /// <summary>Fallback wet fraction used before a generic world's basin map is ready.</summary>
        public static double GenericOceanFraction = 0.127;

        /// <summary>
        /// How much of the surface is sea. **CHOSEN, NOT DERIVED** -- see the header. Earth's
        /// ocean is 70.9% of its surface and an EarthLike's premise is being Earth-like, so that
        /// is the anchor. Lower it for more land.
        /// </summary>

        /// <summary>
        /// *** 0.709 WAS WRONG, AND IT WAS MY ERROR. ***
        ///
        /// This used to be 0.709 -- Earth's measured ocean fraction -- with a comment saying it was
        /// CHOSEN rather than derived. It was worse than chosen: it was a constant lifted from one
        /// planet and applied to another with a completely different shape.
        ///
        /// The base game's EarthLike heightmap was read off disk and measured. HillParams run
        /// -0.01 to 0.12, so on a 60 km radius the terrain spans -504 m to +7,080 m, but the SHAPE
        /// is the point: the hypsometric curve is UNIMODAL AND MOUNTAINOUS, mean elevation about
        /// +1,900 m, and HALF THE SURFACE ABOVE +1,736 m. Earth's curve is bimodal -- continental
        /// shelf near 0 m, abyssal plain near -4,000 m. This planet has no deep flat place for an
        /// ocean, and no single level makes one connected sea: at +180 m the water is already 134
        /// separate basins, the largest 1.14% of the surface.
        ///
        /// As a sea-level quantile, 0.709 lands at +2,522 m and drowns 71% of the world. That is
        /// not an ocean, it is a flood with mountain tops in it.
        ///
        /// 0.127 is what this planet actually holds: the water fraction the lake solver produces
        /// at the chosen fill fraction (Lakes.cs), measured at 12.7% over 305 lakes. It feeds
        /// Climate's aridity -- 1 - 0.127, correctly a dry world -- and serves as the single-level
        /// fallback if the lake solver has not finished or fails.
        ///
        /// EARTH'S CONSTANTS ARE ONLY EARTH'S ON EARTH'S HYPSOMETRY.
        /// </summary>
        public static double OceanFraction = 0.127;   // MEASURED off this planet -- see below

        /// <summary>
        /// Earth's insolation and orbit, because an EarthLike is meant to be at Earth's distance
        /// from a Sun-like star. These feed the energy-balance solve that produces the ice line,
        /// so they are inputs to a measurement rather than decoration.
        /// </summary>
        public const double Luminosity = 1.0;
        public const double OrbitAu    = 1.0;

        /// <summary>Does Fathom put a sea on this planet?</summary>
        public static bool Covers(MyPlanet planet)
        {
            if (planet == null || planet.Generator == null) return false;
            string n = planet.Generator.Id.SubtypeName;
            return PlanetWaterSelection.IsEnabled(n);
        }

        /// <summary>
        /// A STABLE seed for this planet, so the same world gives the same sea on every load.
        ///
        /// Taken from the storage name rather than the EntityId: an EntityId is assigned when the
        /// entity is created and is NOT the same across loads, so seeding from it would redraw the
        /// sea every time the world opened. The storage name is part of the save.
        /// </summary>
        public static ulong SeedOf(MyPlanet planet)
        {
            string s = planet == null ? null : planet.StorageName;
            if (string.IsNullOrEmpty(s)) s = "EarthLike";
            // FNV-1a, 64-bit. Any stable hash would do; this one is short and has no
            // framework dependency, which matters because String.GetHashCode is explicitly
            // not guaranteed stable between runtimes.
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < s.Length; i++)
            {
                h ^= s[i];
                h *= 1099511628211UL;
            }
            return h;
        }

        /// <summary>
        /// The climate the water reads. Replaces v3's
        /// `Config.TryBodyForKey` -> `Climate.For(body...)` chain, which is the only thing the
        /// water ever wanted from the generator.
        /// </summary>
        public static Climate ClimateFor(MyPlanet planet)
        {
            if (!Covers(planet)) return null;
            try
            {
                string subtype = planet.Generator.Id.SubtypeName;
                bool earthLike = string.Equals(subtype, "EarthLike", StringComparison.OrdinalIgnoreCase);
                double g = planet.Generator.SurfaceGravity;
                if (!(g > 0.0)) g = 1.0;

                var m = new Climate.Measured();
                m.Use           = true;
                m.OceanFraction = Clamp01(earthLike ? OceanFraction : GenericOceanFraction);
                m.PressureKPa   = Pressure.EarthSeaLevelKPa;   // neutral fallback; generator APIs omit pressure
                m.Fluid         = "Water";

                // A modded generator normally has no orbital/climate metadata available through
                // MyPlanet. Use the stable temperate water fallback only to register it; Lakes
                // replaces this provisional global level with local depression levels as soon
                // as it samples the generator's actual surface.
                double luminosity = earthLike ? Luminosity : 1.0;
                double orbitAu = earthLike ? OrbitAu : 1.0;
                return Climate.For(SeedOf(planet), luminosity, orbitAu, g, m);
            }
            catch (Exception e)
            {
                FathomLog.Line("[Fathom] climate for " + (planet == null ? "?" : planet.StorageName)
                             + " failed: " + e.Message + " -- no sea on it");
                return null;
            }
        }

        /// <summary>
        /// EarthLike's OWN answer for where it is frozen, read out of the planet definition the
        /// game loaded: the lowest latitude at which one of its material rules lays down snow or
        /// ice. This is Keen's number, not ours.
        ///
        /// It is a CROSS-CHECK, not the source -- the ice line the sea actually uses comes from
        /// the energy-balance solve, which is what the whole sea-ice path was built and gated
        /// against. Two independent answers agreeing is the strongest evidence this project
        /// produces; the gap between them is worth logging either way.
        ///
        /// Returns NaN when the definition has no icy rule to read, which is an answer and not a
        /// failure -- a planet with no snow in its own tables is telling us something.
        /// </summary>
        public static double DefinitionIceLineDeg(MyPlanet planet)
        {
            if (planet == null || planet.Generator == null) return double.NaN;
            double lowest = double.NaN;
            try
            {
                var groups = planet.Generator.MaterialGroups;
                if (groups == null) return double.NaN;
                for (int gi = 0; gi < groups.Length; gi++)
                {
                    var rules = groups[gi].MaterialRules;
                    if (rules == null) continue;
                    for (int ri = 0; ri < rules.Length; ri++)
                    {
                        var rule = rules[ri];
                        if (!LaysIce(rule)) continue;
                        double lo = Math.Abs(rule.Latitude.Min);
                        if (double.IsNaN(lowest) || lo < lowest) lowest = lo;
                    }
                }
            }
            catch (Exception) { return double.NaN; }
            return lowest;
        }

        static bool LaysIce(VRage.Game.MyPlanetMaterialPlacementRule rule)
        {
            if (rule.Layers != null)
                for (int i = 0; i < rule.Layers.Length; i++)
                    if (IsIcy(rule.Layers[i].Material)) return true;
            return IsIcy(rule.Material);
        }

        static bool IsIcy(string material)
        {
            if (string.IsNullOrEmpty(material)) return false;
            return material.IndexOf("Snow", StringComparison.OrdinalIgnoreCase) >= 0
                || material.IndexOf("Ice",  StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static double Clamp01(double v) { return v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v); }
    }
}
