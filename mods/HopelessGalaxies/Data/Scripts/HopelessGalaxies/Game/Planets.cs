// WHAT THE GAME'S PLANET DEFINITIONS SAY, AND WHERE A SPAWNED PLANET ACTUALLY LANDS.
//
// THE CORNER IS NOT centre - size/2. SpawnPlanet takes the MIN CORNER of the planet's voxel storage, and the
// engine sizes that storage as the next power of two above diameter x (1 + HillParams.Max) -- an 85 km planet
// gets a 131,072 m cube and lands 22.8 km per axis away from where `centre - size/2` would put it. This model
// is ProceduralSystems v2's PlanetGeometry (checked there against eight bodies from a real spawn log, every
// offset reproduced to the tenth of a kilometre); here the hill maximum is read from the loaded definition
// instead of a table, because a standalone mod spawns whatever generators the world has.
using System;
using System.Collections.Generic;
using Sandbox.Definitions;
using VRageMath;

namespace HopelessGalaxies
{
    public static class Planets
    {
        public const float DefaultHillMax = 0.20f;
        static Dictionary<string, float> s_hill;

        /// <summary>Read once per session: every loaded planet generator and its hill maximum.</summary>
        public static void Refresh()
        {
            s_hill = new Dictionary<string, float>();
            try
            {
                foreach (var d in MyDefinitionManager.Static.GetPlanetsGeneratorsDefinitions())
                {
                    if (d == null || !d.Enabled) continue;
                    float h = d.HillParams.Max;
                    s_hill[d.Id.SubtypeName] = h > 0f && h < 5f ? h : DefaultHillMax;
                }
            }
            catch (Exception e) { Log.Error("planets: could not list the planet generators", e); }
        }

        public static bool Exists(string subtype)
        {
            if (s_hill == null) Refresh();
            return subtype != null && s_hill.ContainsKey(subtype);
        }

        public static int Count { get { if (s_hill == null) Refresh(); return s_hill.Count; } }

        public static float HillMaxFor(string subtype)
        {
            if (s_hill == null) Refresh();
            float h;
            return subtype != null && s_hill.TryGetValue(subtype, out h) ? h : DefaultHillMax;
        }

        public static double StorageSize(double diameter, string generator)
        {
            double needed = diameter * (1.0 + HillMaxFor(generator));
            double size = 64.0;
            for (int i = 0; i < 40 && size < needed; i++) size *= 2.0;     // bounded: a NaN must not hang a load
            return size;
        }

        public static Vector3D MinCornerFor(Vector3D centre, double diameter, string generator)
        {
            double half = StorageSize(diameter, generator) * 0.5;
            return centre - new Vector3D(half, half, half);
        }
    }
}
