// LandSwap (v0.41.0): the land half of the material swap. On dry ground of a planet with Hopeless Water's climate (manifest v6: CLIM +
// PREC), the game's soft surface material (grass, soil, forest floor, mossy rock, sand) becomes one of the place's biome mix
// (Core/LandCover.cs, Data/landcover.csv). The game's own layers under it are kept (our material takes the top layer's depth); its cliffs,
// stone, snow and ice are never touched (ice is Hopeless Water's / Hydro's). Terrain shape is not changed.
// What else this changes: trees and bushes follow the ground material (the game's EarthLike EnvironmentItems rules), so where the mix has
// tree-free materials (tundra, grassland, desert; open patches of savanna and shrubland) the game's forest map places no trees; forests
// keep their trees. Mining: every material used here yields Stone (as the game's grass and soil do).
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HopelessBiosphere.Core;
using Sandbox.Definitions;
using Sandbox.Engine.Voxels.Planet;
using Sandbox.Game.Entities;
using VRage.Game;
using VRageMath;

namespace HopelessBiosphere
{
    sealed class LandView
    {
        public ClimateGrid G; public double K = 1, Shift, R;
        public Dictionary<object, object[]> Derived;   // the game's PlanetMaterial -> ours for each LandCover slot (null: not a soft surface)
        public string Note;
    }

    sealed class RefEq : IEqualityComparer<object>
    {
        public static readonly RefEq I = new RefEq();
        public new bool Equals(object a, object b) { return ReferenceEquals(a, b); }
        public int GetHashCode(object o) { return RuntimeHelpers.GetHashCode(o); }
    }

    static class LandSwap
    {
        /// <summary>The game's surface materials we may replace: EarthLike's soft ground (measured in PlanetGeneratorDefinitions.sbc 2026-11-02).</summary>
        internal static readonly HashSet<string> Soft = new HashSet<string> { "Grass", "Grass_old", "Woods_grass", "Rocks_grass", "Soil", "Sand_02" };
        internal const float MaxSlopeDeg = 40;   // GAME CHOICE: steeper ground keeps the game's own material
        internal static readonly float MinCosSlope = (float)Math.Cos(MaxSlopeDeg * Math.PI / 180);
        internal static long Swaps, Kept, Steep, Frost, NoSoft; internal static readonly long[] ByBiome = new long[LandCover.Count];
        static string _loaded; internal static string LoadNote = "not loaded";

        internal static bool Load()
        {
            if (_loaded != null) return _loaded == "ok";
            try
            {
                using (var s = typeof(LandSwap).Assembly.GetManifestResourceStream("HS/Data/landcover.csv"))
                {
                    if (s == null) { _loaded = LoadNote = "Data/landcover.csv missing from the DLL"; return false; }
                    var err = LandCover.Load(new StreamReader(s).ReadToEnd());
                    _loaded = err ?? "ok"; LoadNote = err ?? (LandCover.Materials.Length + " ground materials in " + LandCover.Count + " mixes");
                }
            }
            catch (Exception e) { _loaded = LoadNote = "landcover.csv: " + e.Message; }
            Plugin.Log("land cover: " + LoadNote);
            return _loaded == "ok";
        }

        /// <summary>Game thread, from WaterLink.Build: the planet's land view, or null (no v6 climate, land off, or materials missing).</summary>
        internal static LandView Build(MyPlanet planet, object manifest, double k, double shift, double R)
        {
            string name = planet.Generator != null ? planet.Generator.Id.SubtypeName : planet.StorageName;
            if (!Plugin.Settings.LandOn) { Probe.Set("land." + name, "off (land.on 0)"); return null; }
            if (!Load()) { Probe.Set("land." + name, "off: " + LoadNote); return null; }
            var mt = manifest.GetType();
            Func<string, object> F = n => { var f = mt.GetField(n); return f == null ? null : f.GetValue(manifest); };
            var g = new ClimateGrid { W = Convert.ToInt32(F("ClimW") ?? 0), H = Convert.ToInt32(F("ClimH") ?? 0), Lapse = Convert.ToSingle(F("Lapse") ?? 0f),
                Mean = F("ClimMean") as float[], Elev = F("ClimElev") as float[], Rain = F("ClimPrecip") as float[], Warm = F("ClimWarm") as float[] };
            if (!g.Ok) { Say(name, "Water's climate has no rain map (Hopeless Water before 0.10.1, or its model before v6): the game's land is kept"); return null; }
            var provider = planet.Provider.Material;
            float minLayer = planet.Generator != null ? planet.Generator.MinimumSurfaceLayerDepth : 0;
            var mats = new MyVoxelMaterialDefinition[LandCover.Materials.Length]; var use = new string[mats.Length];
            for (int i = 0; i < mats.Length; i++)
            {
                use[i] = LandCover.Materials[i]; mats[i] = MyDefinitionManager.Static.GetVoxelMaterialDefinition(use[i]); string fb;
                if ((mats[i] == null || !LandItems.GroundOn(use[i])) && LandCover.Fallback.TryGetValue(use[i], out fb))   // our own ground not loaded: the game's ground it stands in for
                { Say(name, "our ground " + use[i] + (mats[i] == null ? " is not loaded" : " is off (its biome setting is 0)") + ": " + fb + " in its place (no grass cards or plants there)"); use[i] = fb; mats[i] = MyDefinitionManager.Static.GetVoxelMaterialDefinition(fb); }
                if (mats[i] == null) { Say(name, "voxel material " + use[i] + " missing: the game's land is kept"); return null; }
            }
            var derived = new Dictionary<object, object[]>(RefEq.I); int soft = 0, all = 0;
            foreach (var pm in GameMaterials(provider))
            {
                if (pm == null || derived.ContainsKey(pm)) continue; all++;
                var top = TopMaterial(pm); object[] ours = null;
                if (top != null && Soft.Contains(top.Id.SubtypeName))
                {
                    ours = new object[mats.Length]; soft++;
                    for (int i = 0; i < mats.Length; i++) ours[i] = Derive(pm, use[i], minLayer);
                }
                derived[pm] = ours;
            }
            var v = new LandView { G = g, K = k, Shift = shift, R = R, Derived = derived };
            v.Note = "climate " + g.W + " x " + g.H + "; " + soft + " of the game's " + all + " surface materials replaceable, " + mats.Length + " ground materials";
            Say(name, "land biomes on: " + v.Note);
            return v;
        }

        static void Say(string planet, string what) { Probe.Set("land." + planet, what); Plugin.Log("land " + planet + ": " + what); }

        /// <summary>Every PlanetMaterial the provider can return as a surface: its rules (per biome map value), its material table, its default.</summary>
        static IEnumerable<object> GameMaterials(MyPlanetMaterialProvider p)
        {
            var t = typeof(MyPlanetMaterialProvider);
            var biomes = AccessTools.Field(t, "m_biomes").GetValue(p) as System.Collections.IDictionary;
            if (biomes != null)
                foreach (var b in biomes.Values)
                {
                    var rules = AccessTools.Field(b.GetType(), "Rules").GetValue(b) as System.Collections.IEnumerable;
                    if (rules != null) foreach (var r in rules) yield return r;
                }
            var table = AccessTools.Field(t, "m_materials").GetValue(p) as System.Collections.IDictionary;
            if (table != null) foreach (var m in table.Values) yield return m;
            yield return AccessTools.Field(t, "m_defaultMaterial").GetValue(p);
        }

        static readonly System.Reflection.FieldInfo FLayers = AccessTools.Field(SeabedSwap.TMat, "Layers"), FMat = AccessTools.Field(SeabedSwap.TMat, "Material"), FDepth = AccessTools.Field(SeabedSwap.TMat, "Depth");
        static readonly Type TVox = AccessTools.Inner(typeof(MyPlanetMaterialProvider), "VoxelMaterial");
        static readonly System.Reflection.FieldInfo FVMat = AccessTools.Field(TVox, "Material"), FVDepth = AccessTools.Field(TVox, "Depth");

        static MyVoxelMaterialDefinition TopMaterial(object pm)
        {
            var layers = FLayers.GetValue(pm) as Array;
            if (layers != null && layers.Length > 0) return FVMat.GetValue(layers.GetValue(0)) as MyVoxelMaterialDefinition;
            return FMat.GetValue(pm) as MyVoxelMaterialDefinition;
        }

        /// <summary>A copy of the game's material with its top layer made 'name' (the layers under it kept; the top layer's own "bare" twin,
        /// which the game adds under a foliage material, is dropped: the game's constructor adds ours again if ours has one).</summary>
        static object Derive(object pm, string name, float minLayer)
        {
            var layers = FLayers.GetValue(pm) as Array; MyPlanetMaterialDefinition def;
            if (layers != null && layers.Length > 0)
            {
                var top = FVMat.GetValue(layers.GetValue(0)) as MyVoxelMaterialDefinition;
                var list = new List<MyPlanetMaterialLayer>(); float topDepth = (float)FVDepth.GetValue(layers.GetValue(0)); int start = 1;
                if (layers.Length > 1 && top != null && !string.IsNullOrEmpty(top.BareVariant))
                {
                    var second = FVMat.GetValue(layers.GetValue(1)) as MyVoxelMaterialDefinition;
                    if (second != null && second.Id.SubtypeName == top.BareVariant) { topDepth += (float)FVDepth.GetValue(layers.GetValue(1)); start = 2; }
                }
                list.Add(new MyPlanetMaterialLayer { Material = name, Depth = topDepth });
                for (int i = start; i < layers.Length; i++)
                {
                    var m = FVMat.GetValue(layers.GetValue(i)) as MyVoxelMaterialDefinition;
                    list.Add(new MyPlanetMaterialLayer { Material = m.Id.SubtypeName, Depth = (float)FVDepth.GetValue(layers.GetValue(i)) });
                }
                def = new MyPlanetMaterialDefinition { Layers = list.ToArray() };
            }
            else def = new MyPlanetMaterialDefinition { Material = name, MaxDepth = (float)FDepth.GetValue(pm) };
            return AccessTools.Constructor(SeabedSwap.TMat, new[] { typeof(MyPlanetMaterialDefinition), typeof(float) }).Invoke(new object[] { def, minLayer });
        }

        /// <summary>Worker thread: our ground for a dry point, or the game's. ground = radius of the ground (m from the centre).</summary>
        internal static object Apply(LandView l, object mat, Vector3D d, double ground, float cosSlope)
        {
            object[] ours; if (!l.Derived.TryGetValue(mat, out ours) || ours == null) { NoSoft++; return mat; }
            if (cosSlope < MinCosSlope) { Steep++; return mat; }
            double surfM = (ground - l.Shift) / l.K - l.R;
            double px = d.X * ground, py = d.Y * ground, pz = d.Z * ground;
            int b = LandCover.BiomeAt(l.G, px, py, pz, surfM);
            if (b == LandCover.Frost) { Frost++; return mat; }
            int slot = LandCover.Pick(b, px, py, pz);
            Swaps++; ByBiome[b]++;
            return ours[slot] ?? mat;
        }
    }
}
