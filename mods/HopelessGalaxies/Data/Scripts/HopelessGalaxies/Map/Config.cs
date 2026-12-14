// THE MOD'S OWN CONFIG. NOT THE PLUGIN'S.
//
// v3's Config.cs is the PLUGIN's configuration -- Paint, Markers, Worlds,
// SpectatorSpeed and the rest -- and pulling it across dragged in half the
// plugin. Measured: the entire map needs exactly THREE members of it.
//
//     Config.SeedKey(ulong)          -> Catalogue.SeedKey, pure arithmetic
//     Config.GalaxySpacing           -> one number
//     Config.TryBodyForKey(int, out) -> a lookup into the body index
//
// So the boundary is drawn here instead of carrying the plugin's config into a
// mod that has no plugin. RegisterCatalogue is kept because that is how the body
// index is filled, and in the mod it will be filled from THE SAVE'S OWN PLANETS
// (MyAPIGateway.Entities.GetEntities -> MyPlanet) rather than from a generated
// galaxy -- which is the whole point of HopelessSystemMap and the one piece of
// real work the port still owes.
using System.Collections.Generic;
using HopelessGalaxies.Core;

namespace HopelessGalaxies.Map
{
    public static class Config
    {
        /// <summary>Metres between systems on the galaxy view. The plugin read this from
        /// procsys3.cfg; a mod with no generated galaxy only needs a scale.</summary>
        public static double GalaxySpacing = 12000000;   // 12 000 km

        static readonly Dictionary<int, Body> s_bySeed = new Dictionary<int, Body>();

        /// <summary>The same key the catalogue uses, so the two cannot disagree.</summary>
        public static int SeedKey(ulong s) { return Catalogue.SeedKey(s); }

        /// <summary>Fill the body index. In this mod the list comes from the planets
        /// actually present in the save, base-game or modded.</summary>
        public static void RegisterCatalogue(List<Body> bodies)
        {
            s_bySeed.Clear();
            if (bodies == null) return;
            foreach (var b in bodies) s_bySeed[SeedKey(b.Seed)] = b;
        }

        /// <summary>Body is a STRUCT, so this is a Try rather than a null: default(Body) is a
        /// real body at the origin with zero radius, a far worse answer than "no".</summary>
        public static bool TryBodyForKey(int key, out Body b)
        {
            return s_bySeed.TryGetValue(key, out b);
        }

        /// <summary>True once RegisterCatalogue has run for this session.</summary>
        public static bool HasCatalogue { get { return s_bySeed.Count > 0; } }
    }
}
