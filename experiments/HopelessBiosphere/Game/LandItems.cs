// HopelessBiosphere - our own biome plants as the game's own trees and bushes (v0.43.0 savanna, v0.44.0 boreal), the way Game/KelpItems.cs puts
// kelp on our sea floor. Our ground materials (Data/HopelessBiosphere_VoxelMaterials.template.sbc, written by tools/gen_land_materials.py) are in
// none of Keen's EnvironmentItems rules, so no Keen tree or bush stands on them; each planet environment gets one mapping per ground material ->
// our item classes (Mod\Data\HopelessBiosphere_Land.sbc, written by tools/gen_land_sbc.py), any biome value. The item types are the
// environment's own "Tree" (cut down into logs, as Keen's) and "Bush" (breakable), made for every legacy planet by
// MyWorldEnvironmentDefinition.FromLegacyPlanet (measured in the IL 2026-11-03: ItemTypes Tree, Bush, Forageable, VoxelMap; ItemsPerSqMeter
// 0.0034, sector 200 m, random scan). Item choice per spot (MyProceduralLogicalSector.GetItemForPosition, IL): one weighted draw per mapping.
// What else this changes: a biome that is on gets "no trees" (85) in the forest map (Core/ForestPlan.cs), so Keen adds nothing to that biome's
// other grounds (savanna: Soil, DustyRocks3; boreal: Grass_old lichen, Rocks_grass). <biome>.on 0: our grounds fall back to the game's
// (Game/LandSwap.cs) and nothing is added for that biome.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Sandbox.Definitions;
using Sandbox.Game.WorldEnvironment.Definitions;
using Sandbox.Game.WorldEnvironment.ObjectBuilders;
using VRage.Game;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;
using HopelessBiosphere.Core;

namespace HopelessBiosphere
{
    static class LandItems
    {
        /// <summary>One of our biomes: its grounds, item classes, and per ground the (Tree|Bush, class, chance a spot) items.</summary>
        sealed class Biome
        {
            public string Name; public Func<bool> On; public Action<bool> Own; public string[] Grounds; public string[] Classes;
            public Func<string, Tuple<string, string, float>[]> Items;
            public string State = "not yet";
        }
        static float C01(float v) { return Math.Max(0f, Math.Min(1f, v)); }
        static Tuple<string, string, float>[] Two(string t1, string c1, float d1, string t2, string c2, float d2)
        { d1 = C01(d1); d2 = C01(Math.Min(d2, 1f - d1)); return new[] { Tuple.Create(t1, c1, d1), Tuple.Create(t2, c2, d2) }; }
        static readonly Biome[] Biomes =
        {
            new Biome { Name = "savanna", On = () => Plugin.Settings.SavannaOn, Own = b => ForestPlan.OwnSavanna = b,
                Grounds = new[] { "HS_SavannaLong", "HS_SavannaShort" }, Classes = new[] { "HS_SavannaTrees", "HS_SavannaShrubs" },
                Items = g => g == "HS_SavannaLong" ? Two("Tree", "HS_SavannaTrees", Plugin.Settings.SavannaTrees, "Bush", "HS_SavannaShrubs", Plugin.Settings.SavannaShrubs)
                                                   : new[] { Tuple.Create("Bush", "HS_SavannaShrubs", C01(Plugin.Settings.SavannaPlainShrubs)) } },
            new Biome { Name = "boreal", On = () => Plugin.Settings.BorealOn, Own = b => ForestPlan.OwnBoreal = b,
                Grounds = new[] { "HS_BorealFloor", "HS_BorealMeadow" }, Classes = new[] { "HS_BorealTrees", "HS_BorealShrubs" },
                Items = g => g == "HS_BorealFloor" ? Two("Tree", "HS_BorealTrees", Plugin.Settings.BorealTrees, "Bush", "HS_BorealShrubs", Plugin.Settings.BorealShrubs)
                                                   : Two("Tree", "HS_BorealTrees", Plugin.Settings.BorealOpenTrees, "Bush", "HS_BorealShrubs", Plugin.Settings.BorealOpenShrubs) },
            new Biome { Name = "deciduous", On = () => Plugin.Settings.DeciduousOn, Own = b => ForestPlan.OwnDeciduous = b,
                Grounds = new[] { "HS_DeciduousFloor", "HS_DeciduousHerb" }, Classes = new[] { "HS_DeciduousTrees", "HS_DeciduousShrubs" },
                Items = g => g == "HS_DeciduousFloor" ? Two("Tree", "HS_DeciduousTrees", Plugin.Settings.DeciduousTrees, "Bush", "HS_DeciduousShrubs", Plugin.Settings.DeciduousShrubs)
                                                      : Two("Tree", "HS_DeciduousTrees", Plugin.Settings.DeciduousHerbTrees, "Bush", "HS_DeciduousShrubs", Plugin.Settings.DeciduousHerbShrubs) },
            new Biome { Name = "tropical", On = () => Plugin.Settings.TropicalOn, Own = b => ForestPlan.OwnTropical = b,
                Grounds = new[] { "HS_TropicalFloor", "HS_TropicalHerb" }, Classes = new[] { "HS_TropicalTrees", "HS_TropicalShrubs" },
                Items = g => g == "HS_TropicalFloor" ? Two("Tree", "HS_TropicalTrees", Plugin.Settings.TropicalTrees, "Bush", "HS_TropicalShrubs", Plugin.Settings.TropicalShrubs)
                                                     : Two("Tree", "HS_TropicalTrees", Plugin.Settings.TropicalHerbTrees, "Bush", "HS_TropicalShrubs", Plugin.Settings.TropicalHerbShrubs) },
            new Biome { Name = "temperate", On = () => Plugin.Settings.TemperateOn, Own = b => ForestPlan.OwnTemperate = b,
                Grounds = new[] { "HS_TemperateFloor", "HS_TemperateHerb" }, Classes = new[] { "HS_TemperateTrees", "HS_TemperateShrubs" },
                Items = g => g == "HS_TemperateFloor" ? Two("Tree", "HS_TemperateTrees", Plugin.Settings.TemperateTrees, "Bush", "HS_TemperateShrubs", Plugin.Settings.TemperateShrubs)
                                                      : Two("Tree", "HS_TemperateTrees", Plugin.Settings.TemperateHerbTrees, "Bush", "HS_TemperateShrubs", Plugin.Settings.TemperateHerbShrubs) },
            new Biome { Name = "desert", On = () => Plugin.Settings.DesertOn, Own = b => { },     // the game has no trees in the desert: nothing to take over in ForestPlan
                Grounds = new[] { "HS_DesertScrub", "HS_DesertWash" }, Classes = new[] { "HS_DesertTrees", "HS_DesertShrubs", "HS_DesertWashTrees" },
                Items = g => g == "HS_DesertScrub" ? Two("Tree", "HS_DesertTrees", Plugin.Settings.DesertTrees, "Bush", "HS_DesertShrubs", Plugin.Settings.DesertShrubs)
                                                   : Two("Tree", "HS_DesertWashTrees", Plugin.Settings.DesertWashTrees, "Bush", "HS_DesertShrubs", Plugin.Settings.DesertWashShrubs) },
            new Biome { Name = "grassland", On = () => Plugin.Settings.GrasslandOn, Own = b => { },   // the game has no trees in grassland: nothing to take over in ForestPlan
                Grounds = new[] { "HS_PrairieUpland", "HS_PrairieSwale" }, Classes = new[] { "HS_PrairieShrubs" },
                Items = g => new[] { Tuple.Create("Bush", "HS_PrairieShrubs", C01(g == "HS_PrairieUpland" ? Plugin.Settings.GrasslandShrubs : Plugin.Settings.GrasslandSwaleShrubs)) } },
            new Biome { Name = "tundra", On = () => Plugin.Settings.TundraOn, Own = b => { },   // the game has no trees in the tundra: nothing to take over in ForestPlan
                Grounds = new[] { "HS_TundraShrub", "HS_TundraHeath" }, Classes = new[] { "HS_TundraShrubs", "HS_TundraHeathShrubs" },
                Items = g => new[] { g == "HS_TundraShrub" ? Tuple.Create("Bush", "HS_TundraShrubs", C01(Plugin.Settings.TundraShrubs))
                                                           : Tuple.Create("Bush", "HS_TundraHeathShrubs", C01(Plugin.Settings.TundraHeathShrubs)) } },
            new Biome { Name = "colddesert", On = () => Plugin.Settings.ColdDesertOn, Own = b => { },   // the game has no trees in the cold desert: nothing to take over in ForestPlan
                Grounds = new[] { "HS_SageSteppe", "HS_SaltDesert" }, Classes = new[] { "HS_ColdDesertTrees", "HS_SageShrubs", "HS_SaltShrubs" },
                Items = g => g == "HS_SageSteppe" ? Two("Tree", "HS_ColdDesertTrees", Plugin.Settings.ColdDesertTrees, "Bush", "HS_SageShrubs", Plugin.Settings.ColdDesertShrubs)
                                                  : new[] { Tuple.Create("Bush", "HS_SaltShrubs", C01(Plugin.Settings.ColdDesertSaltShrubs)) } },
            new Biome { Name = "chaparral", On = () => Plugin.Settings.ChaparralOn, Own = b => ForestPlan.OwnChaparral = b,
                Grounds = new[] { "HS_ChaparralFloor", "HS_ChaparralGrass" }, Classes = new[] { "HS_ChaparralTrees", "HS_ChaparralShrubs" },
                Items = g => g == "HS_ChaparralFloor" ? Two("Tree", "HS_ChaparralTrees", Plugin.Settings.ChaparralTrees, "Bush", "HS_ChaparralShrubs", Plugin.Settings.ChaparralShrubs)
                                                      : Two("Tree", "HS_ChaparralTrees", Plugin.Settings.ChaparralGrassTrees, "Bush", "HS_ChaparralShrubs", Plugin.Settings.ChaparralGrassShrubs) },
        };
        internal static int EnvironmentsGiven; internal static string CannabisState = "not yet";
        internal static string State { get { return string.Join("; ", Biomes.Select(b => b.Name + " " + b.State)) + "; cannabis " + CannabisState; } }

        /// <summary>For Game/LandSwap.cs: is the biome that owns this ground on? (Grounds not ours: true.)</summary>
        /// <summary>v0.53.3 (we own the whole surface): a biome's main ground items (Tree|Bush, class, chance a spot at Keen's 0.0034), for the
        /// Keen ground materials inside that biome (Game/StandItems.cs). Name = LandCover's biome name. Null: biome unknown or off.</summary>
        internal static Tuple<string, string, float>[] MainItems(string landCoverName)
        {
            string n = landCoverName == "temperate_rain" ? "temperate" : landCoverName == "tropical_rain" ? "tropical" : landCoverName == "shrubland" ? "chaparral" : landCoverName == "cold_desert" ? "colddesert" : landCoverName;
            foreach (var b in Biomes) if (b.Name == n) return b.On() && b.State == "on" ? b.Items(b.Grounds[0]) : null;
            return null;
        }

        internal static bool GroundOn(string ground)
        {
            foreach (var b in Biomes) if (Array.IndexOf(b.Grounds, ground) >= 0) return b.On();
            return true;
        }
        static bool Ready(Biome b)
        {
            if (!b.On()) { b.State = "off (" + b.Name + ".on 0)"; return false; }
            var dm = MyDefinitionManager.Static;
            foreach (var m in b.Grounds) if (dm.GetVoxelMaterialDefinition(m) == null) { b.State = "ground " + m + " not loaded"; return false; }
            MyPhysicalModelCollectionDefinition c;
            foreach (var s in b.Classes)
                if (!dm.TryGetDefinition(new MyDefinitionId(typeof(MyObjectBuilder_PhysicalModelCollectionDefinition), s), out c) || c == null) { b.State = "model collection " + s + " not loaded (Mod\\Data\\HopelessBiosphere_Land.sbc)"; return false; }
            b.State = "on"; return true;
        }

        [HarmonyPatch(typeof(MyProceduralEnvironmentDefinition), "Prepare")]
        static class AddOurBiomes
        {
            static readonly FieldInfo Ob = AccessTools.Field(typeof(MyProceduralEnvironmentDefinition), "m_ob");
            static int[] _allBiomes;
            static void Prefix(MyProceduralEnvironmentDefinition __instance)
            {
                try
                {
                    var ob = Ob.GetValue(__instance) as MyObjectBuilder_ProceduralWorldEnvironment;
                    if (ob == null) return;
                    var maps = ob.EnvironmentMappings == null ? new List<MyProceduralEnvironmentMapping>() : new List<MyProceduralEnvironmentMapping>(ob.EnvironmentMappings);
                    var types = ob.ItemTypes == null ? new string[0] : ob.ItemTypes.Where(x => x != null).Select(x => x.Name).ToArray();
                    if (_allBiomes == null) { _allBiomes = new int[256]; for (int i = 0; i < 256; i++) _allBiomes[i] = i; }
                    int added = 0; var said = new List<string>();
                    foreach (var b in Biomes)
                    {
                        if (!Ready(b)) { said.Add(b.Name + " left as is (" + b.State + ")"); continue; }
                        if (!types.Contains("Tree") || !types.Contains("Bush")) { said.Add(b.Name + ": no Tree/Bush item types (" + string.Join(", ", types) + ")"); continue; }
                        b.Own(true);
                        if (maps.Any(m => m != null && m.Materials != null && Array.IndexOf(m.Materials, b.Grounds[0]) >= 0)) continue;   // done already
                        foreach (var g in b.Grounds)
                        {
                            var items = b.Items(g).Where(t => t.Item3 > 0).Select(t => new MyEnvironmentItemInfo { Type = t.Item1, Subtype = MyStringHash.GetOrCompute(t.Item2), Density = t.Item3 }).ToArray();
                            if (items.Length == 0) continue;
                            maps.Add(new MyProceduralEnvironmentMapping
                            {
                                Materials = new[] { g }, Biomes = _allBiomes, Items = items,
                                Height = new SerializableRange(-10, 10), Latitude = new SymmetricSerializableRange(-90, 90, true),
                                Longitude = new SerializableRange(-180, 180),
                                Slope = new SerializableRange(0, 50),                    // Keen's tree rules: slope 0-50 (EarthLike EnvironmentItems)
                            });
                            added++; said.Add(g + " -> " + string.Join(" + ", items.Select(x => x.Type + " " + x.Subtype + " " + x.Density)));
                        }
                    }
                    added += AddCannabis(maps, types, said);
                    if (added > 0) { ob.EnvironmentMappings = maps.ToArray(); EnvironmentsGiven++; }
                    Plugin.Log("land plants: environment " + __instance.Id.SubtypeName + " given " + added + " mappings: " + string.Join("; ", said));
                }
                catch (Exception e) { Probe.Error("land.environment", e); }
            }
            /// <summary>v0.44.1 wild cannabis: one more item (Bush, class HS_Cannabis, cannabis.chance) in every mapping that already holds a Tree or
            /// Bush (vegetated ground, Keen's and ours), not on snow or ice grounds (GAME CHOICE). Measured in the IL (2026-11-03): a mapping's items
            /// are drawn by density, and densities summing under 1 leave the rest of the spot empty (MyEnvironmentItemMapping.PrepareSampler), so a
            /// small extra density takes from the empty share and leaves every other plant's rate as it was (where the sum stays under 1).
            /// Adding a separate mapping instead would not work: when several mappings pass at a spot, one is chosen at random
            /// (MyProceduralLogicalSector.GetItemForPosition), which would halve Keen's trees there. Returns the count of mappings changed.</summary>
            static int AddCannabis(List<MyProceduralEnvironmentMapping> maps, string[] types, List<string> said)
            {
                if (!Plugin.Settings.CannabisOn) { CannabisState = "off (cannabis.on 0)"; return 0; }
                MyPhysicalModelCollectionDefinition c;
                if (!MyDefinitionManager.Static.TryGetDefinition(new MyDefinitionId(typeof(MyObjectBuilder_PhysicalModelCollectionDefinition), "HS_Cannabis"), out c) || c == null) { CannabisState = "model collection HS_Cannabis not loaded"; return 0; }
                if (!types.Contains("Bush")) { CannabisState = "no Bush item type"; return 0; }
                var sub = MyStringHash.GetOrCompute("HS_Cannabis"); float d = C01(Plugin.Settings.CannabisChance); int n = 0, sumOver = 0;
                foreach (var m in maps)
                {
                    if (m == null || m.Items == null || m.Materials == null) continue;
                    if (!m.Items.Any(i => i.Type == "Tree" || i.Type == "Bush") || m.Items.Any(i => i.Subtype == sub)) continue;
                    if (m.Materials.Any(x => x != null && (x.IndexOf("Snow", StringComparison.OrdinalIgnoreCase) >= 0 || x.IndexOf("Ice", StringComparison.OrdinalIgnoreCase) >= 0))) continue;
                    if (m.Items.Sum(i => i.Density) + d > 1f) sumOver++;
                    m.Items = m.Items.Concat(new[] { new MyEnvironmentItemInfo { Type = "Bush", Subtype = sub, Density = d } }).ToArray(); n++;
                }
                CannabisState = "on: " + n + " mappings, chance " + d + (sumOver > 0 ? ", " + sumOver + " of them over 1 (their other plants lose a little)" : "");
                if (n > 0) said.Add("cannabis " + CannabisState);
                return n;
            }
            /// <summary>Probe: the game's own table holds our (biome, material) keys.</summary>
            static void Postfix(MyProceduralEnvironmentDefinition __instance)
            {
                try { StandItems.SetDensity(__instance); } catch (Exception e) { Probe.Error("stand.density", e); }   // v0.53.0 stands: the spot count
                try
                {
                    if (__instance.MaterialEnvironmentMappings == null) return;
                    var parts = new List<string>();
                    foreach (var b in Biomes)
                        foreach (var g in b.Grounds)
                        {
                            var mat = MyDefinitionManager.Static.GetVoxelMaterialDefinition(g); if (mat == null) continue;
                            int keys = 0; foreach (var k in __instance.MaterialEnvironmentMappings.Keys) if (k.Material == mat.Index) keys++;
                            parts.Add(g + " " + keys);
                        }
                    if (parts.Count > 0) Plugin.Log("land plants: environment " + __instance.Id.SubtypeName + " prepared, biome keys: " + string.Join(", ", parts));
                }
                catch (Exception e) { Probe.Error("land.environment_readback", e); }
            }
        }

        /// <summary>Probe at definition load: our plant models and classes, as the game read them.</summary>
        internal static void Readback()
        {
            try
            {
                var dm = MyDefinitionManager.Static; var parts = new List<string>(); int nofile = 0;
                foreach (var s in Biomes.SelectMany(b => b.Classes).Concat(new[] { "HS_Cannabis" }))
                    {
                        MyPhysicalModelCollectionDefinition c; int n = 0;
                        if (dm.TryGetDefinition(new MyDefinitionId(typeof(MyObjectBuilder_PhysicalModelCollectionDefinition), s), out c) && c != null)
                            foreach (var id in c.Items)
                            {
                                MyPhysicalModelDefinition m;
                                if (!dm.TryGetDefinition(id, out m) || m == null) continue;
                                n++; if (!System.IO.File.Exists(m.Model)) { nofile++; Plugin.Log("land plants: model file not found: " + m.Model); }
                            }
                        parts.Add(s + " " + n + " models");
                    }
                Plugin.Log("land plant definitions loaded: " + string.Join(", ", parts) + (nofile > 0 ? "; " + nofile + " files missing" : ""));
            }
            catch (Exception e) { Probe.Error("land.definitions", e); }
        }
    }
}
