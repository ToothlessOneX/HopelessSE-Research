// WHICH PLANET DEFINITION MAKES EACH GENERATED BODY.
//
// HopelessGalaxies is standalone (owner, 2026-10-22): it does not need ProceduralSystems v2, so it cannot
// spawn v2's ProcSys_* worlds unless a server adds them. By default it builds every body from the EIGHT
// base-game planet generators, chosen by what the catalogue's climate says the body is.
//
// THE GAME'S PLANETS, AS THE GAME BUILDS THEM -- measured 2026-10-11 from
// Content/Data/PlanetGeneratorDefinitions.sbc, not from what the names mean in the real solar system:
//
//   EarthLike  breathable, O2 0.9    grass, snow, sand, soil, rock          -> liveable worlds
//   Alien      breathable, O2 0.1    four alien grasses, alien snow/sand    -> liveable, dimmer
//   Pertam     breathable, O2 0.8    cracked soil, dusty rock, sand, grass  -> dry
//   Triton     breathable, O2 0.8    THE SAME material set as Pertam        -> dry   (not an ice world)
//   Mars       NOT breathable        Mars rock and soil                     -> barren
//   Titan      NOT breathable        THE SAME material set as Mars          -> barren (not a methane world)
//   Europa     NOT breathable        Ice, Ice_02 and nothing else           -> ice
//   Moon       no atmosphere         Moon rock and soil                     -> airless
//
// So the kind word the map already shows (BodyKind.Kind: ice / scorched / desert / ocean / young /
// temperate) picks a POOL, and the body's own seed picks inside the pool. Moons pick from the moon pools,
// split at the frost line exactly the way the catalogue splits moon abundance.
//
// DETERMINISM IS THE CONTRACT. The same body must get the same world on every machine and every reload,
// so the choice is a pure function of the body's seed and its climate -- never a counter, which would move
// every later body's world when one earlier body was declined.
//
// A POOL ENTRY THAT IS NOT A LOADED DEFINITION IS SKIPPED, NOT SPAWNED. The game side passes `exists`;
// a typo in the config therefore falls back to the next pool instead of making SpawnPlanet return null.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public sealed class GeneratorPools
    {
        public string[] Temperate = { "EarthLike", "Alien" };
        public string[] Ocean     = { "EarthLike" };
        public string[] Young     = { "EarthLike", "Alien" };
        public string[] Desert    = { "Pertam", "Triton" };
        public string[] Scorched  = { "Mars", "Titan" };
        public string[] Ice       = { "Europa" };
        public string[] MoonInner = { "Moon" };
        public string[] MoonOuter = { "Europa", "Titan", "Moon" };

        /// <summary>The pool for a kind word, as BodyKind.Kind spells it.</summary>
        public string[] ForKind(string kind)
        {
            switch (kind)
            {
                case "ice":      return Ice;
                case "scorched": return Scorched;
                case "desert":   return Desert;
                case "ocean":    return Ocean;
                case "young":    return Young;
                default:         return Temperate;
            }
        }

        /// <summary>Every subtype named anywhere, for a startup check.</summary>
        public IEnumerable<string> All()
        {
            foreach (var p in new[] { Temperate, Ocean, Young, Desert, Scorched, Ice, MoonInner, MoonOuter })
                if (p != null) foreach (var s in p) if (!string.IsNullOrEmpty(s)) yield return s;
        }
    }

    public static class GeneratorPick
    {
        /// <summary>The order pools are tried when the first choice has nothing loadable in it.</summary>
        static readonly string[] Fallback = { "temperate", "desert", "scorched", "ice" };

        /// <summary>
        /// The definition subtype for one generated body, or null when nothing in any pool exists.
        /// `exists` answers "is this planet generator loaded in this game"; null means "assume yes"
        /// (the offline harness).
        /// </summary>
        public static string For(Body b, GeneratorPools pools, Func<string, bool> exists)
        {
            if (pools == null) return null;
            string[] first;
            if (b.IsMoon)
            {
                bool outer = b.OrbitAu >= Catalogue.FrostLineAu * Math.Sqrt(Math.Max(b.Luminosity, 1e-6));
                first = outer ? pools.MoonOuter : pools.MoonInner;
            }
            else first = pools.ForKind(KindOf(b));

            string got = Pick(first, b.Seed, exists);
            if (got != null) return got;
            if (b.IsMoon) { got = Pick(pools.MoonInner, b.Seed, exists) ?? Pick(pools.MoonOuter, b.Seed, exists); if (got != null) return got; }
            foreach (var k in Fallback) { got = Pick(pools.ForKind(k), b.Seed, exists); if (got != null) return got; }
            return null;
        }

        /// <summary>The kind word the map shows for this body. One function, so the map and the pick agree.</summary>
        public static string KindOf(Body b)
        {
            try { return BodyKind.Kind(Climate.For(b.Seed, b.Luminosity, b.OrbitAu, b.Gravity)); }
            catch (Exception) { return "temperate"; }
        }

        static string Pick(string[] pool, ulong seed, Func<string, bool> exists)
        {
            if (pool == null || pool.Length == 0) return null;
            // A start index from the seed, then walk the pool so a missing entry does not change which of
            // the remaining ones a body gets more than it must.
            ulong h = seed * 0x9E3779B97F4A7C15UL; h ^= h >> 31; h *= 0xBF58476D1CE4E5B9UL; h ^= h >> 29;
            int start = (int)(h % (ulong)pool.Length);
            for (int i = 0; i < pool.Length; i++)
            {
                string s = pool[(start + i) % pool.Length];
                if (string.IsNullOrEmpty(s)) continue;
                if (exists == null || exists(s)) return s;
            }
            return null;
        }
    }
}
