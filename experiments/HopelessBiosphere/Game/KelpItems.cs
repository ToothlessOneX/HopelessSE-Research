// HopelessBiosphere - 3D kelp plants (environment items, like the game's bushes) on our kelp rock.
// 1) Our folder's "Mod" subfolder joins the game's definition load as one more mod context, so the game itself reads
//    Mod\Data\HopelessBiosphere_Kelp.sbc (models, model collections, item classes) and finds Mod\Models\*.mwm and their textures.
// 2) Every planet environment gets one mapping per kelp depth band: our voxel material -> our item class, any biome.
// Measured in the game's IL (2026-10-31): MyDefinitionManager.LoadData builds the context and set lists and calls
// LoadDefinitions(contexts, sets); MyProceduralEnvironmentDefinition.Prepare turns m_ob.EnvironmentMappings into
// MaterialEnvironmentMappings keyed by (biome, material index); MyProceduralLogicalSector.GetItemForPosition looks up the
// surface sample's (Biome, Material) -- the material our SwapEnv gives -- and the item's Density is a chance per item spot.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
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

namespace HopelessBiosphere
{
    static class KelpMod
    {
        internal static string ModPath { get { return Path.Combine(Plugin.Folder, "Mod"); } }
        internal const string ItemType = "HS_Kelp";
        /// <summary>Voxel material -> item class (same subtype as its model collection), per depth band.</summary>
        /// <summary>Voxel material -> item class (same subtype as its model collection) -> chance per item spot. 2026-11-01: kelp and coral are
        /// patches about 20 m across that make a canopy (tools/make_kelpcanopy.py, make_coralcanopy.py); kelp has a band per 2 m of depth.</summary>
        internal static readonly string[] BandMat, BandItem; static readonly int[] BandDensity;   // density: 0 kelp, 1 seagrass, 2 shells, 3 lake plants, 4 marsh, 5 ice, 6 coral
        static KelpMod()
        {
            var m = new List<string> { "HS_KelpReef", "HS_KelpReefMid", "HS_KelpReefDeep", "HS_Seagrass", "HS_SeabedSand", "HS_LakeBed", "HS_SaltMarsh", "HS_SaltMarshLow", "HS_IceShore", "HS_CoralReef", "HS_CoralReefMid", "HS_CoralReefDeep" };
            var it = new List<string> { "HS_KelpShallow", "HS_KelpMid", "HS_KelpDeep", "HS_SeagrassBed", "HS_ShellBeds", "HS_LakePlants", "HS_MarshHigh", "HS_MarshLow", "HS_IceBoulders", "HS_CoralColonies", "HS_CoralColoniesMid", "HS_CoralColoniesDeep" };
            var d = new List<int> { 0, 0, 0, 1, 2, 3, 4, 4, 5, 6, 6, 6 };
            for (int k = 6; k < 30; k += 2) { m.Add("HS_KelpCanopy" + k.ToString("00")); it.Add("HS_KelpBand" + k.ToString("00")); d.Add(0); }
            BandMat = m.ToArray(); BandItem = it.ToArray(); BandDensity = d.ToArray();
        }
        /// <summary>Models the readback expects (HopelessBiosphere_Kelp.sbc).</summary>
        internal static IEnumerable<string> ModelNames()
        {
            foreach (var s in new[] { "HS_KelpShort", "HS_KelpMid", "HS_KelpTall", "HS_CoralBrain", "HS_CoralStaghorn", "HS_CoralTable", "HS_KelpLowCanopy", "HS_KelpPark", "HS_SeagrassPatch", "HS_SeagrassMeadow", "HS_UrchinRock", "HS_Boulders", "HS_ShellBed", "HS_ShellScatter", "HS_TapeGrassBed", "HS_TapeGrassPatch", "HS_WaterweedMat", "HS_Pondweed", "HS_CordgrassShort", "HS_CordgrassTall", "HS_IceBoulderGroup", "HS_IceErratic", "HS_CoralCrest", "HS_CoralSlope", "HS_CoralDeep" }) yield return s;
            for (int k = 4; k < 30; k += 2) yield return "HS_KelpCanopy" + k.ToString("00");
        }
        /// <summary>Chance per item spot for mapping i.</summary>
        internal static float Density(int i)
        {
            var S = Plugin.Settings; int k = BandDensity[i];
            float v = k == 0 ? S.KelpDensity : k == 1 ? S.SeagrassDensity : k == 2 ? S.ShellDensity : k == 3 ? S.LakePlantDensity : k == 4 ? S.MarshDensity : k == 5 ? S.IceBoulderDensity : S.CoralDensity;
            return Math.Max(0f, Math.Min(1f, v));
        }
        internal static int EnvironmentsGiven;
    }

    /// <summary>Probe 4: our Mod folder is loaded by the game like a mod (its own context and definition set).</summary>
    [HarmonyPatch]
    static class AddKelpMod
    {
        static MethodBase TargetMethod()
        {
            return typeof(MyDefinitionManager).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .First(m => m.Name == "LoadDefinitions" && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == typeof(List<MyModContext>));
        }
        static readonly FieldInfo Sets = AccessTools.Field(typeof(MyDefinitionManager), "m_modDefinitionSets");
        static readonly Type TSet = AccessTools.Inner(typeof(MyDefinitionManager), "DefinitionSet");
        static readonly PropertyInfo PModId = AccessTools.Property(typeof(MyModContext), "ModId");

        static void Prefix(MyDefinitionManager __instance, List<MyModContext> __0, IList __1)
        {
            try
            {
                string path = KelpMod.ModPath;
                if (!File.Exists(Path.Combine(path, "Data", "HopelessBiosphere_Kelp.sbc"))) { Plugin.Log("kelp: Mod\\Data\\HopelessBiosphere_Kelp.sbc missing; no 3D kelp"); return; }
                foreach (var c in __0) if (c != null && string.Equals(c.ModPath, path, StringComparison.OrdinalIgnoreCase)) return;
                var ctx = new MyModContext();
                ctx.Init("HopelessBiosphere", null, path);
                try { PModId.SetValue(ctx, "HopelessBiosphere", null); } catch { }
                var dict = (IDictionary)Sets.GetValue(__instance);
                object set = dict.Contains(path) ? dict[path] : null;
                if (set == null) { set = Activator.CreateInstance(TSet, true); dict[path] = set; }
                __0.Add(ctx); __1.Add(set);
                Plugin.Log("kelp: our Mod folder joins the definition load (" + __0.Count + " contexts): " + path);
            }
            catch (Exception e) { Probe.Error("kelp.mod_context", e); }
        }

        /// <summary>Probe: what the game made of our file (read back from the definition manager).</summary>
        static void Postfix()
        {
            try
            {
                var dm = MyDefinitionManager.Static; int models = 0, cols = 0, classes = 0;
                foreach (var s in KelpMod.ModelNames())
                {
                    MyPhysicalModelDefinition m;
                    if (dm.TryGetDefinition(new MyDefinitionId(typeof(MyObjectBuilder_PhysicalModelDefinition), s), out m) && m != null)
                    { models++; if (!File.Exists(m.Model)) Plugin.Log("kelp: model file not found: " + m.Model); }
                }
                for (int i = 0; i < KelpMod.BandItem.Length; i++)
                {
                    string sub = KelpMod.BandItem[i];
                    MyPhysicalModelCollectionDefinition c;
                    if (dm.TryGetDefinition(new MyDefinitionId(typeof(MyObjectBuilder_PhysicalModelCollectionDefinition), sub), out c) && c != null) cols++;
                    MyEnvironmentItemsDefinition e;
                    if (dm.TryGetDefinition(new MyDefinitionId(typeof(MyObjectBuilder_DestroyableItems), sub), out e) && e != null) classes++;
                }
                LandItems.Readback();
                if (models + cols + classes > 0 || KelpMod.EnvironmentsGiven == 0)
                    Plugin.Log("kelp definitions loaded: " + models + "/" + KelpMod.ModelNames().Count() + " models, " + cols + "/" + KelpMod.BandItem.Length + " model collections, " + classes + "/" + KelpMod.BandItem.Length + " item classes");
            }
            catch (Exception e) { Probe.Error("kelp.definitions", e); }
        }
    }

    /// <summary>Probe 5: every planet environment maps our kelp rock (each depth band) to its kelp item class, in every biome.</summary>
    [HarmonyPatch(typeof(MyProceduralEnvironmentDefinition), "Prepare")]
    static class AddKelpEnvironment
    {
        static readonly FieldInfo Ob = AccessTools.Field(typeof(MyProceduralEnvironmentDefinition), "m_ob");
        static int[] _allBiomes;

        static void Prefix(MyProceduralEnvironmentDefinition __instance)
        {
            try
            {
                var ob = Ob.GetValue(__instance) as MyObjectBuilder_ProceduralWorldEnvironment;
                if (ob == null) return;
                var dm = MyDefinitionManager.Static;
                if (dm.GetVoxelMaterialDefinition("HS_KelpReef") == null) { Plugin.Log("kelp: environment " + __instance.Id.SubtypeName + " left as is (our kelp materials are not loaded)"); return; }
                MyPhysicalModelCollectionDefinition col;
                if (!dm.TryGetDefinition(new MyDefinitionId(typeof(MyObjectBuilder_PhysicalModelCollectionDefinition), "HS_KelpShallow"), out col) || col == null)
                { Plugin.Log("kelp: environment " + __instance.Id.SubtypeName + " left as is (our kelp definitions are not loaded)"); return; }
                var maps = ob.EnvironmentMappings == null ? new List<MyProceduralEnvironmentMapping>() : new List<MyProceduralEnvironmentMapping>(ob.EnvironmentMappings);
                foreach (var m in maps) if (m != null && m.Materials != null && Array.IndexOf(m.Materials, "HS_KelpReef") >= 0) return;   // done already

                // our item type: a bush (static models near the player, breakable), copied from the environment's own "Bush" type
                var types = ob.ItemTypes == null ? new List<MyEnvironmentItemTypeDefinition>() : new List<MyEnvironmentItemTypeDefinition>(ob.ItemTypes);
                if (!types.Any(t => t != null && t.Name == KelpMod.ItemType))
                {
                    var bush = types.FirstOrDefault(t => t != null && t.Name == "Bush");
                    var mine = new MyEnvironmentItemTypeDefinition { Name = KelpMod.ItemType, LodFrom = 0, LodTo = -1 };
                    if (bush != null) { mine.Provider = bush.Provider; mine.Proxies = bush.Proxies; mine.LodFrom = bush.LodFrom; mine.LodTo = bush.LodTo; }
                    else
                    {
                        mine.Provider = new SerializableDefinitionId(typeof(MyObjectBuilder_ProceduralEnvironmentModuleDefinition), "Static");
                        mine.Proxies = new[] { new SerializableDefinitionId(typeof(MyObjectBuilder_EnvironmentModuleProxyDefinition), "Breakable") };
                    }
                    types.Add(mine); ob.ItemTypes = types.ToArray();
                }

                if (_allBiomes == null) { _allBiomes = new int[256]; for (int i = 0; i < 256; i++) _allBiomes[i] = i; }   // the sea floor is any biome
                float d = KelpMod.Density(0);
                for (int b = 0; b < KelpMod.BandMat.Length; b++)
                    maps.Add(new MyProceduralEnvironmentMapping
                    {
                        Materials = new[] { KelpMod.BandMat[b] },
                        Biomes = _allBiomes,
                        Items = new[] { new MyEnvironmentItemInfo { Type = KelpMod.ItemType, Subtype = MyStringHash.GetOrCompute(KelpMod.BandItem[b]), Density = KelpMod.Density(b) } },
                        Height = new SerializableRange(-10, 10),                    // the material already holds depth, slope and water
                        Latitude = new SymmetricSerializableRange(-90, 90, true),
                        Longitude = new SerializableRange(-180, 180),
                        Slope = new SerializableRange(-1000, 1000),
                    });
                ob.EnvironmentMappings = maps.ToArray();
                KelpMod.EnvironmentsGiven++;
                Plugin.Log("kelp: environment " + __instance.Id.SubtypeName + " given " + KelpMod.BandMat.Length + " mappings: kelp canopy (low canopy, 13 giant-kelp bands 4-30 m, deep park; density " + d + "), seagrass (" + KelpMod.Density(3) + "), shells on sand (" + KelpMod.Density(4) + "), lake plants (" + KelpMod.Density(5) + "), salt marsh (" + KelpMod.Density(6) + "), ice-shore boulders (" + KelpMod.Density(8) + "), coral crest/slope/deep (" + KelpMod.Density(9) + ")");
            }
            catch (Exception e) { Probe.Error("kelp.environment", e); }
        }

        /// <summary>Probe: the game's own table now holds our (biome, material) keys.</summary>
        static void Postfix(MyProceduralEnvironmentDefinition __instance)
        {
            try
            {
                var mat = MyDefinitionManager.Static.GetVoxelMaterialDefinition("HS_KelpReefDeep");
                if (mat == null || __instance.MaterialEnvironmentMappings == null) return;
                int keys = 0;
                foreach (var k in __instance.MaterialEnvironmentMappings.Keys) if (k.Material == mat.Index) keys++;
                Plugin.Log("kelp: environment " + __instance.Id.SubtypeName + " prepared, " + keys + " biome keys for HS_KelpReefDeep (index " + mat.Index + ")");
            }
            catch (Exception e) { Probe.Error("kelp.environment_readback", e); }
        }
    }
}
