// PatchCheck: applies HopelessBiosphere's real Harmony patches to the real game assembly (no game running) and checks they took,
// then reads the patched GetMaterialForPosition's IL back to see our Swap call right after GetLayeredMaterialForPosition (saved test).
using System; using System.Linq; using System.Reflection; using HarmonyLib; using Sandbox.Engine.Voxels.Planet;
class PatchCheck { static int Main() {
  int fail = 0;
  var asm = typeof(HopelessBiosphere.Plugin).Assembly;
  try { new Harmony("seabed.test").PatchAll(asm); } catch (Exception e) { Console.WriteLine("FAIL PatchAll: " + e); return 1; }
  var swapPatched = (bool)asm.GetType("HopelessBiosphere.SeabedSwap").GetField("Patched", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
  Console.WriteLine((swapPatched ? "PASS" : "FAIL") + " transpiler found the call and inserted Swap"); if (!swapPatched) fail++;
  foreach (var m in Harmony.GetAllPatchedMethods()) { var info = Harmony.GetPatchInfo(m);
    Console.WriteLine("PASS patched " + m.DeclaringType.Name + "." + m.Name + "  prefixes " + info.Prefixes.Count + " postfixes " + info.Postfixes.Count + " transpilers " + info.Transpilers.Count); }
  var target = AccessTools.Method(typeof(MyPlanetMaterialProvider), "GetMaterialForPosition", new[] { typeof(VRageMath.Vector3).MakeByRefType(), typeof(float), typeof(byte).MakeByRefType(), typeof(bool) });
  var instr = PatchProcessor.GetCurrentInstructions(target);
  int at = instr.FindIndex(c => c.operand is MethodInfo mi && mi.Name == "GetLayeredMaterialForPosition");
  int sw = instr.FindIndex(c => c.operand is MethodInfo mi && mi.Name == "Swap");
  Console.WriteLine("Layered call at " + at + ", Swap call at " + sw + "; between them:");
  for (int i = at; i <= sw + 1 && i >= 0; i++) Console.WriteLine("   " + instr[i]);
  bool ok = at >= 0 && sw == at + 9; Console.WriteLine((ok ? "PASS" : "FAIL") + " Swap follows the layered call with its 8 argument loads"); if (!ok) fail++;
  var envOk = (bool)asm.GetType("HopelessBiosphere.SeabedSwapEnv").GetField("Patched", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
  Console.WriteLine((envOk ? "PASS" : "FAIL") + " environment-path transpiler inserted SwapEnv"); if (!envOk) fail++;
  var t2 = AccessTools.Method(typeof(MyPlanetStorageProvider), "ComputeCombinedMaterialAndSurface");
  var ins2 = PatchProcessor.GetCurrentInstructions(t2);
  int a2 = ins2.FindIndex(c => c.operand is MethodInfo mi && mi.Name == "GetLayeredMaterialForPosition"), s2 = ins2.FindIndex(c => c.operand is MethodInfo mi && mi.Name == "SwapEnv");
  for (int i = a2; i <= s2 + 1 && i >= 0; i++) Console.WriteLine("   " + ins2[i]);
  bool ok2 = a2 >= 0 && s2 == a2 + 9; Console.WriteLine((ok2 ? "PASS" : "FAIL") + " SwapEnv follows the layered call in the environment path"); if (!ok2) fail++;
  Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail; } }
