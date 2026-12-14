// StandItems (v0.53.0, owner 2026-11-03: a generator "that can work in tandem with our placement system"; "I dont want floating objects";
// "keen does not get to own anything"; old saves do not matter). The game's item spots, made into stands by Core/StandGen.cs.
// Measured in the game IL (research/stand_generator_study.md):
// - MyProceduralLogicalSector .ctor: spot count = sector area x MyWorldEnvironmentDefinition.ItemDensity (Keen 0.0034).
//   -> AddOurBiomes' Prepare postfix sets ItemDensity = stands.spots (0.08: 431 trees/ha measured in Tests/StandGenSim.cs).
// - ComputeRandomItemPosition: one random spot (basisX * rnd(-1,1) + basisY * rnd(-1,1)).
//   -> replaced: StandGen.Candidate, a jittered grid in a scrambled order (2-4 m between trees, any first part spread over the sector).
// - GetItemForPosition(ref MySurfaceParams surface, int lod): one weighted draw from the mappings that pass at the spot.
//   -> postfix: on our tropical grounds the stand rule decides tree / shrub / nothing; trees are sunk 0.4 m x tan(slope) + 0.05 m.
//      On every other ground (our biomes without a stand rule yet, the seabed, Keen ground not yet ours) the draw is kept at the old
//      rate (1 in stands.spots / 0.0034), so those places look as before until their own rule is measured.
// - surface.Normal.Z is the cosine of the slope (the mapping rule reads Normal.Z the same way); surface.Position is relative to the
//   sector's WorldPos (QuerySurfaceParameters subtracts it); up is -Gravity.
// What else this changes: every environment gets 23.5 x more spots, so the game makes 23.5 x more ground queries per sector (cost probed
// below: stand.query_ms). stands.on 0: spots, positions and draws are the game's own again (Keen's 0.0034).
// Multiplayer: all machines must run this plugin (the same spots come from the same seed and rules).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using Sandbox.Definitions;
using Sandbox.Game.WorldEnvironment;
using Sandbox.Game.Entities.Planet;
using Sandbox.Game.Entities;
using Sandbox.Game.WorldEnvironment.Definitions;
using VRage.Utils;
using VRageMath;
using HopelessBiosphere.Core;

namespace HopelessBiosphere
{
    static class StandItems
    {
        internal const double KeenSpots = 0.0034;   // MyProceduralEnvironmentDefinition.FromLegacyPlanet (IL)
        internal static bool Active => Plugin.Settings.StandsOn;

        /// <summary>The stand rules of a ground (tree and shrub kinds), or none.</summary>
        sealed class Ground { public StandGen.Rule Tree, Shrub; public string TreeClass, ShrubClass; }
        static readonly Dictionary<string, Ground> Grounds = new Dictionary<string, Ground>();
        static bool _prepared;
        static void PrepareRules()
        {
            if (_prepared) return;
            lock (Grounds)
            {
                if (_prepared) return;
                StandGen.SpotsPerM2 = Math.Max(KeenSpots, Plugin.Settings.StandsSpots);
                var s = Plugin.Settings;
                // Tropical: trees 430/ha (BCI >= 10 cm, research/tree_roster.md) on the floor; the herb ground (gaps) in the settings' ratio.
                // Shrubs: the settings' old rate a hectare (chance x 34 spots/ha), put in the openings. Clustering: Condit et al. 2000
                // (BCI species aggregated); lattice 22 m, radius 9 m, floor 0.35, 12 % openings, slope 45 deg: GAME CHOICE (StandGenSim).
                Func<double, int, StandGen.Rule> tree = (ph, salt) => new StandGen.Rule { Name = "tree", Seed = 11, SpotSalt = salt, PerHa = ph, StandM = 22, RadiusM = 9, Floor = 0.35, Empty = 0.12, MaxSlopeDeg = 45 };
                Func<double, int, StandGen.Rule> shrub = (ph, salt) => new StandGen.Rule { Name = "shrub", Seed = 11, SpotSalt = salt, PerHa = ph, StandM = 22, RadiusM = 9, Floor = 0.35, Empty = 0.12, MaxSlopeDeg = 45, Openings = true };
                double perHa = s.TropicalTreesPerHa, ratio = s.TropicalTrees > 0 ? s.TropicalHerbTrees / s.TropicalTrees : 0;
                Grounds["HS_TropicalFloor"] = new Ground { Tree = tree(perHa, 1), Shrub = shrub(s.TropicalShrubs * KeenSpots * 1e4, 2), TreeClass = "HS_TropicalTrees", ShrubClass = "HS_TropicalShrubs" };
                Grounds["HS_TropicalHerb"] = new Ground { Tree = tree(perHa * ratio, 3), Shrub = shrub(s.TropicalHerbShrubs * KeenSpots * 1e4, 4), TreeClass = "HS_TropicalTrees", ShrubClass = "HS_TropicalShrubs" };
                foreach (var g in Grounds.Values) { StandGen.Prepare(g.Tree); StandGen.Prepare(g.Shrub); }
                Plugin.Log("stands: " + StandGen.SpotsPerM2 + " spots/m2 (Keen " + KeenSpots + "); " + string.Join("; ", Grounds.Keys) + "; tree field mean " + Grounds["HS_TropicalFloor"].Tree.MeanField.ToString("0.000"));
                _prepared = true;
            }
        }

        /// <summary>Called by AddOurBiomes' Prepare postfix: the environment's spot count.</summary>
        internal static void SetDensity(MyProceduralEnvironmentDefinition env)
        {
            if (!Active) return;
            PrepareRules();
            env.ItemDensity = StandGen.SpotsPerM2;
            Probe.Set("stand.spots_per_m2", StandGen.SpotsPerM2.ToString("0.0000"));
        }

        // ---- per environment: which ground (by voxel material index) has a stand rule, and the runtime items of its classes
        sealed class EnvCache { public Ground[] ByMat = new Ground[256]; public MyRuntimeEnvironmentItemInfo[] Tree = new MyRuntimeEnvironmentItemInfo[256], Shrub = new MyRuntimeEnvironmentItemInfo[256]; }
        static readonly ConditionalWeakTable<MyProceduralEnvironmentDefinition, EnvCache> Envs = new ConditionalWeakTable<MyProceduralEnvironmentDefinition, EnvCache>();
        static EnvCache Cache(MyProceduralEnvironmentDefinition env)
        {
            return Envs.GetValue(env, e =>
            {
                PrepareRules(); var c = new EnvCache(); var dm = MyDefinitionManager.Static;
                foreach (var kv in Grounds)
                {
                    var mat = dm.GetVoxelMaterialDefinition(kv.Key); if (mat == null) continue;
                    MyRuntimeEnvironmentItemInfo t = null, b = null;
                    if (e.Items != null) foreach (var it in e.Items)
                    {
                        if (it == null || it.Type == null) continue;
                        if (it.Type.Name == "Tree" && it.Subtype == MyStringHash.GetOrCompute(kv.Value.TreeClass)) t = it;
                        if (it.Type.Name == "Bush" && it.Subtype == MyStringHash.GetOrCompute(kv.Value.ShrubClass)) b = it;
                    }
                    if (t == null || b == null) { Plugin.Log("stands: environment " + e.Id.SubtypeName + ": " + kv.Key + " has no Tree " + kv.Value.TreeClass + " / Bush " + kv.Value.ShrubClass + " item; left to the game's draw"); continue; }
                    c.ByMat[mat.Index] = kv.Value; c.Tree[mat.Index] = t; c.Shrub[mat.Index] = b;
                }
                return c;
            });
        }

        // ---- spots: the jittered grid
        sealed class Counter { public int N, Side; }
        static readonly ConditionalWeakTable<MyProceduralLogicalSector, Counter> Counters = new ConditionalWeakTable<MyProceduralLogicalSector, Counter>();
        static readonly FieldInfo FTotal = AccessTools.Field(typeof(MyProceduralLogicalSector), "m_itemCountTotal"), FSeed = AccessTools.Field(typeof(MyProceduralLogicalSector), "m_seed"),
            FBx = AccessTools.Field(typeof(MyProceduralLogicalSector), "m_basisX"), FBy = AccessTools.Field(typeof(MyProceduralLogicalSector), "m_basisY"),
            FEnv = AccessTools.Field(typeof(MyProceduralLogicalSector), "m_environment"), FCand = AccessTools.Field(typeof(MyProceduralLogicalSector), "m_candidates");

        [HarmonyPatch(typeof(MyProceduralLogicalSector), "ComputeRandomItemPosition")]
        static class Spots
        {
            static bool Prefix(MyProceduralLogicalSector __instance, ref Vector3 __result)
            {
                if (!Active) return true;
                try
                {
                    var c = Counters.GetOrCreateValue(__instance);
                    if (c.Side == 0) { int total = (int)FTotal.GetValue(__instance); c.Side = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(total))); Probe.Count("stand.sectors"); }
                    double u, v; StandGen.Candidate(c.N++, c.Side, (int)FSeed.GetValue(__instance), out u, out v);
                    __result = (Vector3)FBx.GetValue(__instance) * (float)u + (Vector3)FBy.GetValue(__instance) * (float)v;
                    return false;
                }
                catch (Exception e) { Probe.Error("stand.spot", e); return true; }
            }
        }

        [HarmonyPatch(typeof(MyProceduralLogicalSector), "GetItemForPosition")]
        static class Draw
        {
            static long _ticks, _calls;
            static void Postfix(MyProceduralLogicalSector __instance, ref MySurfaceParams __0, ref MyRuntimeEnvironmentItemInfo __result)
            {
                if (Active) Decide(__instance, ref __0, ref __result);
                if (__result != null) NoLandPlantInWater(__instance, ref __0, ref __result);   // v0.53.2: always, stands on or off
            }
            static void Decide(MyProceduralLogicalSector __instance, ref MySurfaceParams __0, ref MyRuntimeEnvironmentItemInfo __result)
            {
                long t0 = Stopwatch.GetTimestamp();
                try
                {
                    var env = FEnv.GetValue(__instance) as MyProceduralEnvironmentDefinition; if (env == null) return;
                    var c = Cache(env); var g = c.ByMat[__0.Material];
                    var wp = __instance.WorldPos + (Vector3D)__0.Position;
                    if (g == null && OurBiomeOnKeenGround(__instance, c, ref __0, ref __result, wp)) return;
                    if (g == null)
                    {
                        // not (yet) a stand ground: the game's draw at the old rate (same look as before the stands)
                        if (__result != null && StandGen.Spot(wp.X, wp.Y, wp.Z, 77) >= KeenSpots / StandGen.SpotsPerM2) { __result = null; Probe.Count("stand.thinned_other"); }
                        else if (__result != null) Probe.Count("stand.kept_other");
                        return;
                    }
                    var cand = FCand.GetValue(__instance) as System.Collections.IList;
                    if (cand == null || cand.Count == 0) { Probe.Count("stand.no_mapping"); return; }   // no mapping passed (height, slope...): nothing here, as the game decided
                    bool cannabis = __result != null && __result.Subtype == MyStringHash.GetOrCompute("HS_Cannabis");
                    double cs = __0.Normal.Z, p; var keep = StandGen.Keep(g.Tree, wp.X, wp.Y, wp.Z, cs, out p);
                    if (keep == 0)
                    {
                        __result = c.Tree[__0.Material];
                        // sink (Terrain fit): lower the tree by its base radius x tan(slope) + 5 cm so the downhill side of the base is in the ground
                        double sl = Math.Acos(Math.Max(-1, Math.Min(1, cs))), sink = 0.4 * Math.Tan(Math.Min(sl, 1.2)) + 0.05;
                        var up = -Vector3.Normalize(__0.Gravity); __0.Position -= up * (float)sink;
                        Probe.Count("stand.trees"); Probe.Count("stand.sink_mm", (long)(sink * 1000)); if (sl * 180 / Math.PI > 30) Probe.Count("stand.trees_over_30deg");
                    }
                    else if (cannabis && StandGen.Spot(wp.X, wp.Y, wp.Z, 78) < KeenSpots / StandGen.SpotsPerM2) Probe.Count("stand.cannabis");
                    else if (StandGen.Keep(g.Shrub, wp.X, wp.Y, wp.Z, cs, out p) == 0) { __result = c.Shrub[__0.Material]; Probe.Count("stand.shrubs"); }
                    else { __result = null; Probe.Count(keep == 1 ? "stand.too_steep" : "stand.empty"); }
                }
                catch (Exception e) { Probe.Error("stand.draw", e); }
                finally
                {
                    long n = Interlocked.Increment(ref _calls); Interlocked.Add(ref _ticks, Stopwatch.GetTimestamp() - t0);
                    if ((n & 0x3FFF) == 0) Probe.Set("stand.rule_us_per_spot", (Interlocked.Read(ref _ticks) * 1e6 / Stopwatch.Frequency / n).ToString("0.00"));
                }
            }
        }

        // ---- v0.53.2 (owner 2026-11-03: "some still get placed below the waters surface. trees in real life do not grow when completely
        // submerged"): no land plant under Hopeless Water's water. Land plants are the game's Tree and Bush item types (ours and Keen's,
        // cannabis too); the sea-floor plants have their own type (HS_Kelp) and boulders are VoxelMap, so they are not touched. The water
        // surface is Water's own (the same lookup as the seabed swap: the sea inside its mask and on its near shore, else a lake). Ground
        // under that surface by any depth: the plant is dropped. No Water view for the planet yet: kept, and counted (stand.water_unknown).
        sealed class PlanetInfo { public MyPlanet Planet; public Vector3D Centre; public WaterView View; }
        static readonly ConditionalWeakTable<object, PlanetInfo> Planets = new ConditionalWeakTable<object, PlanetInfo>();
        static readonly PropertyInfo PPlanet = AccessTools.Property(typeof(MyPlanetEnvironmentComponent), "Planet");
        static int _saidWater;
        static PlanetInfo Info(MyProceduralLogicalSector sector)
        {
            var owner = sector.Owner as MyPlanetEnvironmentComponent; if (owner == null) return null;
            PlanetInfo pi;
            if (Planets.TryGetValue(owner, out pi) && pi.View != null) return pi;
            var planet = PPlanet.GetValue(owner, null) as MyPlanet; if (planet == null) return null;
            WaterView v = null; foreach (var x in WaterLink.Views) if (x.Provider == planet.Provider.Material) v = x;
            if (v == null) return null;
            pi = new PlanetInfo { Planet = planet, Centre = planet.PositionComp.GetPosition(), View = v };
            lock (Planets) { Planets.Remove(owner); Planets.Add(owner, pi); }
            return pi;
        }
        static void NoLandPlantInWater(MyProceduralLogicalSector sector, ref MySurfaceParams surface, ref MyRuntimeEnvironmentItemInfo item)
        {
            try
            {
                var tn = item.Type == null ? null : item.Type.Name; if (tn != "Tree" && tn != "Bush") return;
                var pi = Info(sector); if (pi == null) { Probe.Count("stand.water_unknown"); return; }
                var wp = sector.WorldPos + (Vector3D)surface.Position; var r = wp - pi.Centre; double ground = r.Length(); var d = r / ground;
                var view = pi.View; double level = double.NaN;
                if (!double.IsNaN(view.Sea) && (view.Ocean(d) || (view.OceanNear != null && ground < view.Sea && view.OceanNear(d)))) level = view.Sea;
                else { int L = view.LakeAt(d); if (L >= 0 && L < view.LakeLevel.Length) level = view.LakeLevel[L]; }
                if (double.IsNaN(level) || ground >= level) return;
                Probe.Count(tn == "Tree" ? "stand.water_trees_dropped" : "stand.water_bushes_dropped");
                if (_saidWater < 5 && Interlocked.Increment(ref _saidWater) <= 5) Plugin.Log("stands: " + tn + " " + item.Subtype + " dropped: ground " + (level - ground).ToString("F2") + " m under the water surface (" + view.Name + ")");
                item = null;
            }
            catch (Exception e) { Probe.Error("stand.water", e); }
        }

        // ---- v0.53.3 (owner: "keen does not get to own anything"): a spot on one of Keen's ground materials that our land cover uses
        // (Soil, Rocks_grass, DustyRocks 1-3, PertamSand, CrackedSoil, DesertRocks, Grass_old) inside one of our biomes (the same biome
        // rule as the ground swap: LandCover.BiomeAt at the spot's own height on Water's climate) is decided by our biome, never by Keen:
        // - tropical: the measured stand rule of HS_TropicalFloor (BCI's 430 trees/ha are over the whole plot, bare soil too);
        // - the other biomes: their main ground's items at the old per-spot rate (GAME CHOICE until each biome's stand rule is measured);
        //   on rock (Rocks_grass, DesertRocks) shrubs only (GAME CHOICE).
        // Steeper than 50 deg (Keen's own tree rule): nothing. Frost (the game's ground) or no Water view: the game's draw, thinned as before.
        static readonly bool[] KeenLand = new bool[256]; static bool _keenLandReady;
        static readonly Dictionary<int, MyRuntimeEnvironmentItemInfo> ItemByClass = new Dictionary<int, MyRuntimeEnvironmentItemInfo>();
        static MyRuntimeEnvironmentItemInfo Item(MyProceduralEnvironmentDefinition env, string type, string cls)
        {
            int key = (type + ":" + cls + ":" + env.Id.SubtypeName).GetHashCode(); MyRuntimeEnvironmentItemInfo it;
            lock (ItemByClass)
            {
                if (ItemByClass.TryGetValue(key, out it)) return it;
                var h = MyStringHash.GetOrCompute(cls); it = null;
                if (env.Items != null) foreach (var x in env.Items) if (x != null && x.Type != null && x.Type.Name == type && x.Subtype == h) { it = x; break; }
                ItemByClass[key] = it; return it;
            }
        }
        static bool OurBiomeOnKeenGround(MyProceduralLogicalSector sector, EnvCache c, ref MySurfaceParams surface, ref MyRuntimeEnvironmentItemInfo result, Vector3D wp)
        {
            if (!_keenLandReady)
            {
                var dm = MyDefinitionManager.Static;
                foreach (var m in LandCover.Materials) { if (m == null || m.StartsWith("HS_")) continue; var d = dm.GetVoxelMaterialDefinition(m); if (d != null) KeenLand[d.Index] = true; }
                _keenLandReady = true;
            }
            if (!KeenLand[surface.Material]) return false;
            var pi = Info(sector); if (pi == null || pi.View.Land == null || pi.View.Land.G == null) { Probe.Count("stand.keen_ground_no_view"); return false; }
            var l = pi.View.Land; var r = wp - pi.Centre; double ground = r.Length(); double surfM = (ground - l.Shift) / l.K - l.R;
            int b = LandCover.BiomeAt(l.G, r.X, r.Y, r.Z, surfM); if (b == LandCover.Frost) return false;
            var env = FEnv.GetValue(sector) as MyProceduralEnvironmentDefinition; double cs = surface.Normal.Z;
            if (cs < 0.6428) { result = null; Probe.Count("stand.keen_ground_steep"); return true; }   // cos 50 deg
            string name = LandCover.Names[b];
            if (b == LandCover.TropicalRain)
            {
                var g = Grounds["HS_TropicalFloor"]; double p;
                if (StandGen.Keep(g.Tree, wp.X, wp.Y, wp.Z, cs, out p) == 0) { result = Item(env, "Tree", g.TreeClass); if (result != null) { Sink(ref surface, cs); Probe.Count("stand.keen_ground_trees"); } }
                else if (StandGen.Keep(g.Shrub, wp.X, wp.Y, wp.Z, cs, out p) == 0) { result = Item(env, "Bush", g.ShrubClass); Probe.Count("stand.keen_ground_shrubs"); }
                else result = null;
                return true;
            }
            var items = LandItems.MainItems(name); result = null;
            if (items == null) { Probe.Count("stand.keen_ground_biome_off"); return true; }
            var mat = MyDefinitionManager.Static.GetVoxelMaterialDefinition(surface.Material); bool rock = mat != null && (mat.Id.SubtypeName == "Rocks_grass" || mat.Id.SubtypeName == "DesertRocks");
            double u = StandGen.Spot(wp.X, wp.Y, wp.Z, 79) / (KeenSpots / StandGen.SpotsPerM2), acc = 0;   // the game's one draw, at the old rate
            foreach (var t in items)
            {
                acc += t.Item3; if (u >= acc) continue;
                if (rock && t.Item1 == "Tree") break;
                result = Item(env, t.Item1, t.Item2); if (result != null) Probe.Count("stand.keen_ground_" + name + "_" + t.Item1.ToLowerInvariant());
                break;
            }
            return true;
        }
        static void Sink(ref MySurfaceParams s, double cs)
        {
            double sl = Math.Acos(Math.Max(-1, Math.Min(1, cs))), sink = 0.4 * Math.Tan(Math.Min(sl, 1.2)) + 0.05;
            var up = -Vector3.Normalize(s.Gravity); s.Position -= up * (float)sink;
        }

        // ---- probe: the game's own scan time per sector (ScanItems holds the 23.5 x ground queries)
        [HarmonyPatch(typeof(MyProceduralLogicalSector), "ScanItems")]
        static class ScanTime
        {
            static void Prefix(out long __state) { __state = Stopwatch.GetTimestamp(); }
            static void Postfix(long __state) { if (Active) Probe.Time("stand.scan_ms", (Stopwatch.GetTimestamp() - __state) * 1000.0 / Stopwatch.Frequency); }
        }
    }
}
