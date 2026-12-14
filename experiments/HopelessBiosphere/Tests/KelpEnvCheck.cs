// KelpEnvCheck: the real Prepare (patched by our real Harmony patches) on a legacy-style environment, with our materials and kelp
// collection placed in the real MyDefinitionManager. Checks the game's own MaterialEnvironmentMappings gets our (biome, material)
// keys and that the game's GetItemForPosition-style lookup finds a kelp item for each band. (saved test)
using System; using System.Collections; using System.Collections.Generic; using System.Linq; using System.Reflection; using HarmonyLib;
using Sandbox.Definitions; using Sandbox.Game.WorldEnvironment.Definitions; using Sandbox.Game.WorldEnvironment.ObjectBuilders;
using VRage.Game; using VRage.ObjectBuilders; using VRage.Utils;
class KelpEnvCheck { static void LogErr(string message, object[] args) { Console.WriteLine("GAME LOG: " + (args == null ? message : string.Format(message, args))); }
 static int Main() {
  int fail = 0; var F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
  var asm = typeof(HopelessBiosphere.Plugin).Assembly;
  asm.GetType("HopelessBiosphere.Plugin").GetField("Folder", F).SetValue(null, "/tmp/claude-0/hsfolder");
  MyLog.Default = new MyLog(false); try { MyLog.Default.Init("/tmp/claude-0/hsfolder/game.log", new System.Text.StringBuilder("t")); } catch (Exception e) { Console.WriteLine("log init: " + e.Message); }
  new Harmony("seabed.test").PatchAll(asm);
  new Harmony("seabed.test.log").Patch(AccessTools.Method(typeof(MyLogExtensions), "Error", new[] { typeof(MyLog), typeof(string), typeof(object[]) }), new HarmonyMethod(typeof(KelpEnvCheck).GetMethod("LogErr", F)));
  new Harmony("seabed.test.log2").Patch(AccessTools.Method(typeof(MyLogExtensions), "Warning", new[] { typeof(MyLog), typeof(string), typeof(object[]) }), new HarmonyMethod(typeof(KelpEnvCheck).GetMethod("LogErr", F)));
  var dm = MyDefinitionManager.Static;
  var set = typeof(MyDefinitionManager).GetProperty("m_definitions", F).GetValue(dm);
  var byName = (Dictionary<string, MyVoxelMaterialDefinition>)set.GetType().GetField("m_voxelMaterialsByName", F).GetValue(set);
  var byIdx = (Dictionary<byte, MyVoxelMaterialDefinition>)set.GetType().GetField("m_voxelMaterialsByIndex", F).GetValue(set);
  byte ix = 100;
  var km = asm.GetType("HopelessBiosphere.KelpMod"); var bandMat = (string[])km.GetField("BandMat", F).GetValue(null); var bandItem = (string[])km.GetField("BandItem", F).GetValue(null);
  Console.WriteLine("mappings in the plugin: " + bandMat.Length);
  foreach (var n in new[] { "Grass" }.Concat(bandMat)) { var m = new MyVoxelMaterialDefinition(); m.Id = new MyDefinitionId(typeof(MyObjectBuilder_VoxelMaterialDefinition), n); m.Index = ix; byName[n] = m; byIdx[ix] = m; ix++; }
  var byId = (IDictionary)set.GetType().GetField("m_definitionsById", F).GetValue(set);
  var col = new MyPhysicalModelCollectionDefinition(); col.Id = new MyDefinitionId(typeof(MyObjectBuilder_PhysicalModelCollectionDefinition), "HS_KelpShallow"); byId[col.Id] = col;
  // a legacy environment like FromLegacyPlanet makes: Bush type and one grass mapping in biome 87
  var ob = new MyObjectBuilder_ProceduralWorldEnvironment();
  var st = new SerializableDefinitionId(typeof(MyObjectBuilder_ProceduralEnvironmentModuleDefinition), "Static");
  var br = new SerializableDefinitionId(typeof(MyObjectBuilder_EnvironmentModuleProxyDefinition), "Breakable");
  ob.ItemTypes = new[] { new MyEnvironmentItemTypeDefinition { Name = "Bush", LodFrom = 0, LodTo = -1, Provider = st, Proxies = new[] { br } } };
  ob.EnvironmentMappings = new[] { new MyProceduralEnvironmentMapping { Materials = new[] { "Grass" }, Biomes = new[] { 87 }, Items = new[] { new MyEnvironmentItemInfo { Type = "Bush", Subtype = MyStringHash.GetOrCompute("GrassFoliage"), Density = 0.1f } } } };
  var def = new MyProceduralEnvironmentDefinition(); def.Id = new MyDefinitionId(typeof(MyObjectBuilder_ProceduralWorldEnvironment), "TestPlanet");
  typeof(MyProceduralEnvironmentDefinition).GetField("m_ob", F).SetValue(def, ob);
  try { def.Prepare(); } catch (Exception e) { Console.WriteLine("FAIL Prepare threw: " + e); return 1; }
  var maps = def.MaterialEnvironmentMappings;
  Console.WriteLine("keys: " + maps.Count + "; item types: " + string.Join(",", def.ItemTypes.Keys));
  bool grass = maps.ContainsKey(new MyBiomeMaterial(87, 100)); Console.WriteLine((grass ? "PASS" : "FAIL") + " vanilla grass mapping kept"); if (!grass) fail++;
  string[] bands = bandItem;
  for (int b = 0; b < bands.Length; b++) foreach (byte biome in new byte[] { 0, 87, 255 }) {
    List<MyEnvironmentItemMapping> l; bool has = maps.TryGetValue(new MyBiomeMaterial(biome, (byte)(101 + b)), out l);
    string got = null;
    if (has) foreach (var mp in l) { if (!mp.Rule.Check(0.3f, 40f, 10f, 0.8f)) continue; var s = mp.Sampler(0); if (s == null) continue; for (float u = 0.01f; u < 1; u += 0.1f) { var it = s.Sample(u); if (it != null) { got = it.Subtype.String + "/" + it.Type.Name + " d" + it.Density; break; } } }
    bool ok = got != null && got.StartsWith(bands[b] + "/HS_Kelp");
    Console.WriteLine((ok ? "PASS" : "FAIL") + " band " + b + " biome " + biome + ": " + (got ?? "nothing")); if (!ok) fail++; }
  Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail; } }
