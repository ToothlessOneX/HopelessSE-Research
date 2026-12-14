// HopelessBiosphere - Pulsar plugin. Our own sea-floor voxel materials (with foliage: the same layer as grass), placed where
// Hopeless Water has water: its sea and its lakes, at their real levels. Needs Hopeless Water; with no Water it does nothing.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using HopelessBiosphere.Core;
using Sandbox.Definitions;
using VRage.Game;
using VRage.Plugins;
using VRage.Utils;
using Sandbox.Game.World;

namespace HopelessBiosphere
{
    public class Plugin : IPlugin
    {
        public const string Version = "0.77.0";
        internal static string Folder;                         // the plugin's own folder (Data\ and Textures\ live here)
        internal static readonly SeabedSettings Settings = new SeabedSettings();
        internal static SeabedPlan Plan;
        int _tick;

        public void Init(object gameInstance)
        {
            // Our own folder under the game's user data: Pulsar may load a plugin from memory, so the DLL's location is not used.
            Folder = Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceEngineers"), "HopelessBiosphere");
            string moved = Rename.MoveOldFolder(Folder);        // v0.39.0: the plugin was HopelessSeabed; its folder moves here on the first start
            Directory.CreateDirectory(Folder);
            _log = Path.Combine(Folder, "HopelessBiosphere.log");
            try { if (File.Exists(_log)) File.Copy(_log, Path.Combine(Folder, "HopelessBiosphere.previous.log"), true); File.WriteAllText(_log, ""); } catch { }
            Log("HopelessBiosphere v" + Version + " by David Mulkey (Hopeless Engineering). Folder: " + Folder);
            Log("rename: " + moved);
            Unpack.All(Folder);
            PartAssembler.Run(Folder);                          // large payloads arrive as <name>.partNN + .sha256 (split-parts); joined here
            FishPack.Run(Folder);                               // the fish models and textures arrive as one pack (tools/fish_pack.py)
            AssetCheck.Run(Folder);
            SeabedConfig.Load(Path.Combine(Folder, "HopelessBiosphere.cfg"), Settings);
            Plan = new SeabedPlan(Settings);
            Log("settings: kelp " + Settings.KelpMinDepth + "-" + Settings.KelpMaxDepth + " m on slopes " + Settings.RockSlopeDeg + "-" + Settings.MaxSlopeDeg
                + " deg; seagrass " + Settings.SeagrassMinDepth + "-" + Settings.SeagrassMaxDepth.ToString("F1") + " m (Kd " + Settings.WaterKd + ") under " + Settings.RockSlopeDeg + " deg; kelp water " + Settings.KelpMinTempC + "-" + Settings.KelpMaxTempC + " C");
            new Harmony("HopelessEngineering.HopelessBiosphere").PatchAll(typeof(Plugin).Assembly);
            Gauges();
            Crowd.Init(); WolfLife.Init(); PeopleLayer.Init(); CityLayer.Init();
            Log("patched: InitVoxelMaterials (our materials), GetMaterialForPosition (" + (SeabedSwap.Patched ? "transpiler in place" : "TRANSPILER NOT APPLIED") + "), ComputeCombinedMaterialAndSurface (" + (SeabedSwapEnv.Patched ? "transpiler in place" : "TRANSPILER NOT APPLIED") + "), LoadDefinitions (our Mod folder), environment Prepare (kelp mappings)");
            Log("kelp canopy: low canopy from " + Settings.KelpMinDepth + " m, giant kelp to the surface from " + Settings.KelpCanopyTop + " to " + Settings.KelpCanopyBottom + " m (13 bands of 2 m), kelp park below to " + Settings.KelpMaxDepth + " m; coral zones: crest to " + Settings.CoralCrestDepth + " m, table canopy to " + Settings.CoralSlopeDepth + " m, deep below; chance per item spot " + Settings.KelpDensity);
        }

        public void Update()
        {
            // v0.22.0: every part runs in its own timer and fault probe (one failing part no longer stops the others or goes unseen)
            try { if (MySession.Static != null && MySession.Static.Ready) { using (new ProbeTimer("time.commands")) { Commands.Hook(); Commands.Tick(); } } } catch (Exception e) { Probe.Error("commands", e); }
            if (_tick % 10 == 0) try { using (new ProbeTimer("time.surge")) SurgeSway.Tick(); } catch (Exception e) { Probe.Error("surge", e); }
            try { using (new ProbeTimer("time.fish_test")) FishTest.Tick(1.0 / 60); } catch (Exception e) { Probe.Error("fish_test", e); }
            try { using (new ProbeTimer("time.fish_world")) FishWorld.Tick(1.0 / 60); } catch (Exception e) { Probe.Error("fish_world", e); }
            try { using (new ProbeTimer("time.benthos")) Benthos.Tick(1.0 / 60); } catch (Exception e) { Probe.Error("benthos", e); }
            if (Settings.CrowdOn) try { using (new ProbeTimer("time.wolves")) WolfLife.Tick(1.0 / 60); } catch (Exception e) { Probe.Error("wolves", e); }
            try { using (new ProbeTimer("time.wild")) Wild.Tick(); } catch (Exception e) { Probe.Error("wild", e); }
            try { using (new ProbeTimer("time.city_spawn")) Station.Tick(); } catch (Exception e) { Probe.Error("city.spawn", e); }   // v0.65.0: one city grid a frame
            try { using (new ProbeTimer("time.crowd")) Crowd.Tick(1.0 / 60); } catch (Exception e) { Probe.Error("crowd", e); }
            try { using (new ProbeTimer("time.cities")) CityLayer.Tick(); } catch (Exception e) { Probe.Error("cities", e); }   // v0.68.0: cities that place themselves
            try { using (new ProbeTimer("time.people")) PeopleLayer.Tick(1.0 / 60); } catch (Exception e) { Probe.Error("people", e); }   // v0.67.0: the city's residents
            Probe.Count("plugin.frames");
            Probe.Set("plugin.session", MySession.Static == null ? "no session" : !MySession.Static.Ready ? "session loading" : "session ready: " + MySession.Static.Name);
            Probe.Tick();
            if (++_tick % 120 != 0) return;                     // every 2 s on the game thread
            if (_tick % 3600 == 0) Log("status: " + SeabedSwap.Asks + " submerged samples asked, " + SeabedSwap.Swaps + " given our material (" + SeabedSwap.EnvAsks + " of the asks from the environment path), " + SeabedSwap.KelpTooWarmOrCold + " kelp spots left bare (water temperature), " + WaterLink.Views.Length + " planets with water, 3D kelp in " + KelpMod.EnvironmentsGiven + " planet environments; by kind: seagrass " + SeabedSwap.ByKind[1] + ", kelp " + SeabedSwap.ByKind[2] + "/" + KelpCanopySamples() + "/" + SeabedSwap.ByKind[6] + " (low canopy/surface canopy/park), sand " + SeabedSwap.ByKind[3] + ", lake bed " + SeabedSwap.ByKind[4] + ", beach " + SeabedSwap.ByKind[7] + ", shingle " + SeabedSwap.ByKind[8] + ", salt marsh " + SeabedSwap.ByKind[9] + "/" + SeabedSwap.ByKind[10] + " (high/low), ice shore " + SeabedSwap.ByKind[11] + ", coral reef " + SeabedSwap.ByKind[12] + "/" + SeabedSwap.ByKind[14] + "/" + SeabedSwap.ByKind[15] + " (crest/table canopy/deep), deep-sea ooze " + SeabedSwap.ByKind[13] + ", subtidal rock " + SeabedSwap.ByKind[28] + ", lake rock " + SeabedSwap.ByKind[29] + "; still vanilla under water: " + SeabedSwap.SubmergedVanilla + " (" + SeabedSwap.EnvSubmergedVanilla + " of them tree/item placement); environments rescanned " + WaterLink.EnvRefreshes + "; wild fish: " + FishWorld.Visible + " shown (" + FishWorld.Species + " species; the food web expects " + FishWorld.Expected.ToString("0") + " in 40 m; limit fish.visible " + Settings.FishVisible + "; " + FishWorld.OnDemand + " cells made where you swam" + (FishWorld.Visible == 0 ? "; none because: " + FishWorld.WhyNone : "") + ")" + "; bottom animals: " + Benthos.Note + "; surge sway: " + SurgeSway.Note + " (" + SurgeSway.Frames + " render frames)");
            try { using (new ProbeTimer("time.water_link")) WaterLink.Refresh(); } catch (Exception e) { Probe.Error("water_link", e); }
        }
        public void Dispose() { }
        /// <summary>Probe gauges for parts that keep their own fields (hot paths, read only when reporting).</summary>
        static void Gauges()
        {
            Probe.Gauge("swap.asks", () => SeabedSwap.Asks + " samples asked on planets with water (" + SeabedSwap.EnvAsks + " from tree/item placement)");
            Probe.Gauge("swap.ours", () => SeabedSwap.Swaps + " given our material");
            Probe.Gauge("swap.vanilla", () => "dry or outside any water " + SeabedSwap.NoneDry + ", above the water line " + SeabedSwap.NoneAbove + ", under water " + SeabedSwap.SubmergedVanilla + " (" + SeabedSwap.EnvSubmergedVanilla + " tree/item placement; other liquids " + SeabedSwap.NoneOtherLiquid + "), our material not loaded " + SeabedSwap.NoMaterial + ", asked before the seabed was on for that planet " + SeabedSwap.NoView + " (" + SeabedSwap.EnvNoView + " tree/item placement: rescanned when the seabed comes on)");
            Probe.Gauge("swap.kinds", () => string.Join(", ", Enumerable.Range(1, SeabedSwap.Names.Length - 1).Where(i => SeabedSwap.ByKind[i] > 0).Select(i => SeabedSwap.Names[i] + " " + SeabedSwap.ByKind[i])));
            Probe.Gauge("land.swaps", () => LandSwap.Swaps + " dry samples given a biome ground; kept the game's: frost " + LandSwap.Frost + ", steep " + LandSwap.Steep + ", not soft ground " + LandSwap.NoSoft);
            Probe.Gauge("land.biomes", () => string.Join(", ", Enumerable.Range(0, LandCover.Count).Where(i => LandSwap.ByBiome[i] > 0).Select(i => LandCover.Names[i] + " " + LandSwap.ByBiome[i])));
            Probe.Gauge("forest.map", () => ForestMap.Note);
            Probe.Gauge("land", () => LandItems.State + "; environments given our plants: " + LandItems.EnvironmentsGiven + "; trees from us: savanna " + ForestPlan.OwnSavanna + ", boreal " + ForestPlan.OwnBoreal);
            Probe.Gauge("swap.kelp_too_warm_or_cold", () => SeabedSwap.KelpTooWarmOrCold.ToString());
            Probe.Gauge("water.planets", () => WaterLink.Views.Length + " planets with water: " + string.Join(", ", WaterLink.Views.Select(v => v.Name + (double.IsNaN(v.Sea) ? "" : " sea " + v.Sea.ToString("F0") + " m " + v.SeaKind) + " " + v.LakeLevel.Length + " lakes")) + "; environments rescanned " + WaterLink.EnvRefreshes);
            Probe.Gauge("kelp.environments", () => KelpMod.EnvironmentsGiven + " planet environments given our 3D items");
            Probe.Gauge("surge.state", () => SurgeSway.Note + " (" + SurgeSway.Frames + " render frames)");
            Probe.Gauge("fish_world.state", FishWorld.State);
            Probe.Gauge("benthos.shown", () => Benthos.Note + "; limit benthos.visible " + Settings.BenthosVisible);
            Probe.Gauge("fish_world.shown", () => FishWorld.Visible + " wild fish shown, " + FishWorld.Species + " species; the food web expects " + FishWorld.Expected.ToString("0") + " in 40 m; limit fish.visible " + Settings.FishVisible + "; moving them " + FishWorld.MoveMs.ToString("0.000") + " ms a frame" + (FishWorld.Visible == 0 ? "; none because: " + FishWorld.WhyNone : ""));
            Probe.Gauge("fish_test.state", () => FishTest.Note);
            Probe.Gauge("fish_shader.state", () => FishShader.Note);
            Probe.Gauge("eco.core", () => "food-web steps " + EcoWeb.Steps + ", bad values repaired " + EcoWeb.Repairs + " (in " + EcoWeb.RepairedCells + " cell steps)");
            Probe.Gauge("foliage_guard.skipped", () => FoliagePartsGuard.Skipped + " foliage parts skipped over the game's 32-part limit");
            Probe.Gauge("assets.check", () => AssetCheck.Ok + " ok, " + AssetCheck.Bad + " missing or wrong");
        }
        static string _log; static readonly object _logLock = new object();
        /// <summary>Probe log: the game's log and our own file (HopelessBiosphere.log beside the data).</summary>
        static long KelpCanopySamples() { long n = SeabedSwap.ByKind[5]; for (int i = 16; i < 28; i++) n += SeabedSwap.ByKind[i]; return n; }
        internal static void Log(string s)
        {
            try { if (MyLog.Default != null) MyLog.Default.WriteLine("[HopelessBiosphere] " + s); } catch { }
            try { lock (_logLock) File.AppendAllText(_log, DateTime.Now.ToString("HH:mm:ss.fff ") + s + "\r\n"); } catch { }
        }
    }

    /// <summary>Probe 1: our materials join the game's list just before it gives every material an index and sends them to the renderer.</summary>
    [HarmonyPatch(typeof(MyDefinitionManager), "InitVoxelMaterials", new Type[0])]
    static class AddMaterials
    {
        static readonly MethodInfo Load = AccessTools.Method(typeof(MyDefinitionManager), "LoadVoxelMaterials");
        static void Prefix(MyDefinitionManager __instance)
        {
            try
            {
                string tpl = Path.Combine(Plugin.Folder, "Data", "HopelessBiosphere_VoxelMaterials.template.sbc");
                string sbc = Path.Combine(Plugin.Folder, "Data", "HopelessBiosphere_VoxelMaterials.sbc");
                string text = File.ReadAllText(tpl).Replace("{FOLDER}", Plugin.Folder).Replace("{CONTENT}", VRage.FileSystem.MyFileSystem.ContentPath);   // our card textures and the game's own ground textures, by full path
                string stamp = "<!-- stamp " + TemplateStamp.Of(text) + " -->";
                if (!File.Exists(sbc) || !File.ReadAllText(sbc).StartsWith(stamp)) { File.WriteAllText(sbc, stamp + "\n" + text.Substring(text.IndexOf("<Definitions"))); Plugin.Log("material file written, " + stamp); }
                var cards = Path.Combine(Plugin.Folder, "Mod", "Textures", "Land", "Cards");                      // the land grass cards (v0.43.0): same 512 card format
                foreach (var f in Directory.GetFiles(Path.Combine(Plugin.Folder, "Textures", "Seabed"), "*.dds").Concat(Directory.Exists(cards) ? Directory.GetFiles(cards, "*.dds") : new string[0]))
                    if (new FileInfo(f).Length != 349680 && new FileInfo(f).Length != 349700) Plugin.Log("WARNING texture size unexpected: " + f);
                var ctx = new MyModContext(); ctx.Init("HopelessBiosphere", sbc, Plugin.Folder);
                var list = new List<MyVoxelMaterialDefinition>();
                Load.Invoke(Load.IsStatic ? null : __instance, new object[] { sbc, ctx, list });   // an instance method in the game (measured 2026-10-31)
                var set = AccessTools.Property(typeof(MyDefinitionManager), "m_definitions").GetValue(__instance);
                var byName = (Dictionary<string, MyVoxelMaterialDefinition>)AccessTools.Field(set.GetType(), "m_voxelMaterialsByName").GetValue(set);
                foreach (var m in list)
                {
                    string n = m.Id.SubtypeName;
                    if (byName.ContainsKey(n)) { Plugin.Log("material " + n + " already present, kept the existing one"); continue; }
                    byName[n] = m;
                    Plugin.Log("material added: " + n + (m.RenderParams.Foliage.HasValue ? " (foliage)" : ""));
                }
                Plugin.Log("voxel materials now " + byName.Count + " of 256");
            }
            catch (Exception e) { Probe.Error("materials.add", e); }
        }
    }
}
