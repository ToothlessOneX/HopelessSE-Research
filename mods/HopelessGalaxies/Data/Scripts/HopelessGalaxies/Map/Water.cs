// WATER, TRIMMED TO WHAT THE MAP ACTUALLY ASKS FOR.
//
// v3's Water.cs is 60 KB of renderer plumbing and it depends on plugin internals
// (Patch_PlanetInit, PlanetWater, Seas) that cannot exist in a mod. The MAP needs
// FIVE members of it, measured across Climate.cs, Globe.cs and MapGlobes.cs:
//
//     Water.Kind (enum)   Water.Enabled   Water.SeasPossible
//     Water.For(Climate)  Water.RadiusFraction(Climate, hillMin, hillMax)
//
// `For` and `RadiusFraction` are PURE FUNCTIONS OF CLIMATE -- no entities, no
// renderer, no plugin -- so they are carried across verbatim and the map colours
// a globe's sea exactly as the plugin does. Nothing else is brought over.
//
// SeasPossible was once "is Water Mod installed?", and v3's own comment records
// that this made the map report no seas anywhere in a world without it --
// "consistently, and wrongly". In a standalone mod there is nothing to ask, so
// it is simply true: whether a body HAS a sea is `For(climate) != Kind.None`,
// which is a property of the world, not of someone's mod list.
//
// WATER RENDERING IS FATHOM'S JOB, NOT THIS MOD'S. HopelessSystemMap draws a map.
using HopelessGalaxies.Core;

namespace HopelessGalaxies.Map
{
    public static class Water
    {
        public enum Kind { None, Water, Methane, Lava }

        /// <summary>Draw seas on the map at all.</summary>
        public static bool Enabled = true;

        /// <summary>Always true here -- see the header. A sea's existence is the climate's
        /// answer, not an installed mod's.</summary>
        public static bool SeasPossible { get { return true; } }

        /// <summary>What fluid this climate's sea is made of. Verbatim from v3.</summary>
        public static Kind For(Climate c)
        {
            if (c.IceFraction > 0.55) return Kind.None;     // the sea is the ice
            if (c.Insolation > 2.5 && c.Tectonics > 0.5) return Kind.Lava;
            if (c.Aridity > 0.92) return Kind.None;
            if (c.IceFraction > 0.30 && c.Gravity > 0.55) return Kind.Methane;
            return Kind.Water;
        }

        /// <summary>Where that sea's surface sits, as a multiple of the planet's MINIMUM
        /// radius. Verbatim from v3 so a globe on the map and the world itself cannot
        /// disagree about a shoreline.</summary>
        public static float RadiusFraction(Climate c, float hillMin, float hillMax)
        {
            double level = c.SeaLevel;
            if (level < 0.05) level = 0.05;
            if (level > 0.95) level = 0.95;
            double f = 1.0 + level * (hillMax - hillMin) / (1.0 + hillMin);
            if (f < 1.0001) f = 1.0001;
            if (f > 1.74) f = 1.74;
            return (float)f;
        }
    }
}
