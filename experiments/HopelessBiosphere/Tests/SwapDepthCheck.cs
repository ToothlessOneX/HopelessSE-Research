// SwapDepthCheck: the real Swap with the game's SampledHeight convention (metres over the shape radius, measured from
// MyPlanetShapeProvider IL 2026-10-31). EarthLike numbers: shape radius 60000, Water's sea at 61039.7 m. (saved test)
using System; using System.Reflection; using HopelessBiosphere; using HopelessBiosphere.Core; using VRageMath;
class SwapDepthCheck { static int Main() {
  var F = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance; int fail = 0;
  var asm = typeof(Plugin).Assembly;
  asm.GetType("HopelessBiosphere.Plugin").GetField("Plan", F).SetValue(null, new SeabedPlan((SeabedSettings)asm.GetType("HopelessBiosphere.Plugin").GetField("Settings", F).GetValue(null)));
  var tv = asm.GetType("HopelessBiosphere.WaterView"); var v = Activator.CreateInstance(tv, true);
  Func<Vector3D, bool> ocean = d => true; Func<Vector3D, int> lake = d => -1;
  tv.GetField("Ocean").SetValue(v, ocean); tv.GetField("LakeAt").SetValue(v, lake);
  tv.GetField("Sea").SetValue(v, 61039.7); tv.GetField("SeaKind").SetValue(v, WaterKind.SaltSea); tv.GetField("ShapeRadius").SetValue(v, 60000f);
  tv.GetField("LakeLevel").SetValue(v, new double[0]); tv.GetField("Name").SetValue(v, "test");
  var mats = new object[30]; string[] names = { null, "Seagrass", "KelpLow", "Sand", "LakeBed", "Canopy04", "KelpPark", "Beach", "Shingle", "MarshHigh", "MarshLow", "IceShore", "CoralReef", "DeepOoze", "CoralMid", "CoralDeep",
    "Canopy06", "Canopy08", "Canopy10", "Canopy12", "Canopy14", "Canopy16", "Canopy18", "Canopy20", "Canopy22", "Canopy24", "Canopy26", "Canopy28", "SubtidalRock", "LakeRock" };
  for (int i = 1; i < 30; i++) mats[i] = names[i];
  var nm = (string[])asm.GetType("HopelessBiosphere.SeabedSwap").GetField("Names", F).GetValue(null); var by = (long[])asm.GetType("HopelessBiosphere.SeabedSwap").GetField("ByKind", F).GetValue(null);
  { bool ok = nm.Length == 30 && by.Length == nm.Length; Console.WriteLine((ok ? "PASS" : "FAIL") + " material names " + nm.Length + ", counters " + by.Length); if (!ok) fail++; } tv.GetField("Mat").SetValue(v, mats);
  var arr = Array.CreateInstance(tv, 1); arr.SetValue(v, 0);
  asm.GetType("HopelessBiosphere.WaterLink").GetField("Views", F).SetValue(null, arr);
  var swap = asm.GetType("HopelessBiosphere.SeabedSwap").GetMethod("Swap", F);
  object vanilla = "vanilla";
  Func<float, float, object> run = (h, c) => swap.Invoke(null, new object[] { vanilla, null, new Vector3(0, 1, 0), h, c });
  // (SampledHeight, cos slope, expected)   v0.21: rock under water is SubtidalRock (was vanilla); above the water stays vanilla
  var cases = new object[,] { { 789.7f, 0.999f, "DeepOoze" }, { 845f, 0.999f, "Sand" }, { 789.7f, 0.8f, "SubtidalRock" }, { 1039.9f, 0.9999f, "MarshLow" }, { 1040.3f, 0.9999f, "MarshHigh" }, { 1041f, 0.9999f, "Beach" }, { 1039.9f, 0.999f, "Beach" }, { 1037f, 0.8f, "KelpLow" }, { 1035f, 0.8f, "Canopy04" }, { 1033f, 0.8f, "Canopy06" }, { 1025f, 0.8f, "Canopy14" }, { 1010f, 0.8f, "Canopy28" }, { 1009.5f, 0.8f, "KelpPark" }, { 1005f, 0.8f, "KelpPark" }, { 1030f, 0.999f, "Seagrass" }, { 990f, 0.999f, "Sand" }, { 1041f, 0.999f, "Beach" }, { 1041f, 0.97f, "Shingle" }, { 1041f, 0.8f, "vanilla" }, { 1043.5f, 0.999f, "vanilla" }, { 1039.4f, 0.999f, "Beach" }, { 980f, 0.8f, "SubtidalRock" } };
  for (int i = 0; i < cases.GetLength(0); i++) {
    var got = run((float)cases[i, 0], (float)cases[i, 1]); bool ok = (string)got == (string)cases[i, 2];
    Console.WriteLine((ok ? "PASS" : "FAIL") + " height " + cases[i, 0] + " (depth " + (61039.7 - 60000 - (float)cases[i, 0]).ToString("F1") + " m), cos " + cases[i, 1] + " -> " + got + " (want " + cases[i, 2] + ")"); if (!ok) fail++; }
  // outside the ocean mask but beside it (Manifest.OceanNear): only the shore strip is ours
  Func<Vector3D, bool> no = d => false, yes = d => true; tv.GetField("Ocean").SetValue(v, no); tv.GetField("OceanNear").SetValue(v, yes);
  var near = new object[,] { { 1041f, 0.999f, "Beach" }, { 1040.3f, 0.9999f, "MarshHigh" }, { 1036f, 0.999f, "vanilla" }, { 1044f, 0.999f, "vanilla" } };
  for (int i = 0; i < near.GetLength(0); i++) { var got = run((float)near[i, 0], (float)near[i, 1]); bool ok = (string)got == (string)near[i, 2];
    Console.WriteLine((ok ? "PASS" : "FAIL") + " beside the mask, height " + near[i, 0] + " -> " + got + " (want " + near[i, 2] + ")"); if (!ok) fail++; }
  // ice shore: the same water, now freezing every winter (Climate: annual mean -5 C)
  tv.GetField("Ocean").SetValue(v, yes); var tcf = asm.GetType("HopelessBiosphere.ClimateFn");
  var cold = Delegate.CreateDelegate(tcf, typeof(SwapDepthCheck).GetMethod("Cold", F)); tv.GetField("Climate").SetValue(v, cold);
  var ice = new object[,] { { 1041f, 0.999f, "IceShore" }, { 1039.9f, 0.9999f, "IceShore" }, { 1038.2f, 0.999f, "IceShore" }, { 1036f, 0.999f, "Seagrass" }, { 1041f, 0.8f, "vanilla" }, { 1035f, 0.8f, "SubtidalRock" } };
  for (int i = 0; i < ice.GetLength(0); i++) { var got = run((float)ice[i, 0], (float)ice[i, 1]); bool ok = (string)got != "IceShore";   // v0.38.0: no ice shore any more (ice is Hopeless Water's)
    Console.WriteLine((ok ? "PASS" : "FAIL") + " frozen water, height " + ice[i, 0] + " (depth " + (61039.7 - 60000 - (float)ice[i, 0]).ToString("F1") + " m), cos " + ice[i, 1] + " -> " + got + " (want: not IceShore)"); if (!ok) fail++; }
  // coral reef: warm water (annual mean 27 C): reef rock slopes 0.5-30 m become coral; soft bottom stays seagrass/sand; kelp is too warm
  var warm = Delegate.CreateDelegate(tcf, typeof(SwapDepthCheck).GetMethod("Warm", F)); tv.GetField("Climate").SetValue(v, warm);
  // v0.34.0 zones = NOAA NCRMP depth bins (crest < 6 m, slope 6-18 m, deep 18-30 m): 17.7 m mid, 18.7 m and 24.7 m deep (24.7 was mid with 25 m)
  var cor = new object[,] { { 1035f, 0.8f, "CoralReef" }, { 1032f, 0.8f, "CoralMid" }, { 1022f, 0.8f, "CoralMid" }, { 1021f, 0.8f, "CoralDeep" }, { 1015f, 0.8f, "CoralDeep" }, { 1012f, 0.8f, "CoralDeep" }, { 1005f, 0.8f, "SubtidalRock" }, { 1030f, 0.999f, "Seagrass" }, { 1041f, 0.999f, "Beach" } };
  for (int i = 0; i < cor.GetLength(0); i++) { var got = run((float)cor[i, 0], (float)cor[i, 1]); bool ok = (string)got == (string)cor[i, 2];
    Console.WriteLine((ok ? "PASS" : "FAIL") + " warm water, height " + cor[i, 0] + " (depth " + (61039.7 - 60000 - (float)cor[i, 0]).ToString("F1") + " m), cos " + cor[i, 1] + " -> " + got + " (want " + cor[i, 2] + ")"); if (!ok) fail++; }
  tv.GetField("Climate").SetValue(v, null); tv.GetField("Ocean").SetValue(v, no);
  tv.GetField("OceanNear").SetValue(v, no);
  { var got = run(1041f, 0.999f); bool ok = (string)got == "vanilla"; Console.WriteLine((ok ? "PASS" : "FAIL") + " far from the mask, height 1041 -> " + got + " (want vanilla)"); if (!ok) fail++; }
  Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail; }
  static bool Cold(Vector3D d, double surfM, out double mean, out double day) { mean = -5; day = 5; return true; }
  static bool Warm(Vector3D d, double surfM, out double mean, out double day) { mean = 27; day = 3; return true; } }
