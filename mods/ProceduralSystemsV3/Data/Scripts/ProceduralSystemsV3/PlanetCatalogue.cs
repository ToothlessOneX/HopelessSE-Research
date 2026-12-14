using System;
using System.Collections.Generic;
using Sandbox.Definitions;

namespace ProceduralSystemsV3
{
    /// <summary>Discovers loaded planet generators and records each deliberate exclusion.</summary>
    internal static class PlanetCatalogue
    {
        private static readonly HashSet<string> StockAndExamples =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "EarthLike", "Mars", "Alien", "Moon", "Europa", "Titan", "Triton", "Pertam",
            "EarthLikeModExample", "EarthLikeTutorial", "MarsTutorial", "MoonTutorial", "SystemTestMap"
        };

        private static readonly string[] ExcludedNameWords =
            { "tutorial", "example", "debug", "testmap", "placeholder", "template" };

        private static readonly HashSet<string> NonWorldDefinitions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "RealStar", "RealGasGiant"
        };

        public sealed class Entry
        {
            public string Subtype;
            public float HillMax;
            public float GravityG;
            public bool IsMoonLike;
        }

        public static List<Entry> Discover()
        {
            var result = new List<Entry>();
            var definitions = MyDefinitionManager.Static.GetPlanetsGeneratorsDefinitions();
            if (definitions == null) return result;

            foreach (var definition in definitions)
            {
                if (definition == null) continue;
                string subtype = definition.Id.SubtypeName;
                if (string.IsNullOrWhiteSpace(subtype)) continue;
                subtype = subtype.Trim();

                string exclusion = GetExclusion(definition, subtype);
                if (exclusion != null)
                {
                    Log.Info("Planet discovery skipped '" + subtype + "': " + exclusion + ".");
                    continue;
                }

                float gravity = SafeGravity(definition);
                float hillMax = SafeHillMax(definition);
                bool hasAtmosphere = SafeHasAtmosphere(definition);
                result.Add(new Entry
                {
                    Subtype = subtype,
                    HillMax = hillMax,
                    GravityG = gravity,
                    IsMoonLike = !hasAtmosphere && gravity > 0f && gravity <= 0.5f
                });
            }

            result.Sort(delegate (Entry a, Entry b)
            {
                return string.CompareOrdinal(a.Subtype, b.Subtype);
            });
            Log.Info("Planet discovery found " + result.Count + " candidate generator definition(s).");
            return result;
        }

        private static string GetExclusion(MyPlanetGeneratorDefinition definition, string subtype)
        {
            if (StockAndExamples.Contains(subtype))
                return "base-game planet or teaching example, loaded whether or not a Workshop planet mod was selected";
            if (subtype.StartsWith("ProcSys_", StringComparison.OrdinalIgnoreCase))
                return "reserved for the legacy Procedural Systems planet definitions";
            if (NonWorldDefinitions.Contains(subtype))
                return "known non-world generator used for scenery, not an ordinary planet";
            if (ContainsAny(subtype, "black hole", "blackhole", "singularity"))
                return "subtype identifies a black-hole/singularity body, which needs dedicated placement support";

            foreach (string word in ExcludedNameWords)
                if (subtype.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)
                    return "subtype contains the default excluded word '" + word + "' (v2 permits changing this list)";

            float gravity = SafeGravity(definition);
            if (gravity > 5f)
                return gravity.ToString("0.##") + "g exceeds v2's documented 5g ordinary-world ceiling";

            if (HasUnboundedAtmosphere(definition))
                return "atmosphere limit exceeds 1,000,000 m; v2 documents this as causing world-scale fog/gravity effects";

            return null;
        }

        private static bool ContainsAny(string value, params string[] words)
        {
            foreach (string word in words)
                if (value.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static float SafeGravity(MyPlanetGeneratorDefinition definition)
        {
            try
            {
                float value = definition.SurfaceGravity;
                return float.IsNaN(value) || float.IsInfinity(value) ? 1f : value;
            }
            catch { return 1f; }
        }

        private static float SafeHillMax(MyPlanetGeneratorDefinition definition)
        {
            try
            {
                float value = definition.HillParams.Max;
                return !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f && value <= 1f
                    ? value : 0.20f;
            }
            catch { return 0.20f; }
        }

        private static bool SafeHasAtmosphere(MyPlanetGeneratorDefinition definition)
        {
            try { return definition.HasAtmosphere; }
            catch { return false; }
        }

        private static bool HasUnboundedAtmosphere(MyPlanetGeneratorDefinition definition)
        {
            try
            {
                return definition.HasAtmosphere &&
                    definition.Atmosphere.LimitAltitude > 1000000f;
            }
            catch { return false; }
        }
    }
}
