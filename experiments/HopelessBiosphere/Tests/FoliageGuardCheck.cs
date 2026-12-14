// FoliageGuardCheck: loads the game's VRage.Render11, applies the plugin's real patches, then calls the game's own MyFoliageStream.AddPart
// 40 times on one stream (the game holds 32): before the guard the 33rd call threw IndexOutOfRangeException (owner crash 2026-11-01 13:20).
// Expect no exception, 32 parts kept, 8 skipped. (saved test)
using System; using System.Linq; using System.Reflection; using HarmonyLib;
class FoliageGuardCheck { static int Main() {
  int fail = 0; Assembly.LoadFrom("/home/claude/gamebin/VRage.Render11.dll");
  try { new Harmony("seabed.guard").PatchAll(typeof(HopelessBiosphere.Plugin).Assembly); } catch (Exception e) { Console.WriteLine("note PatchAll: " + e.Message); }
  var t = AccessTools.TypeByName("VRageRender.MyFoliageStream"); var info = Harmony.GetPatchInfo(AccessTools.Method(t, "AddPart"));
  bool on = info != null && info.Prefixes.Any(p => p.PatchMethod.DeclaringType.Name == "FoliagePartsGuard"); Console.WriteLine((on ? "PASS" : "FAIL") + " guard prefix on MyFoliageStream.AddPart"); if (!on) fail++;
  var s = Activator.CreateInstance(t, true); var add = AccessTools.Method(t, "AddPart");
  try { for (int i = 0; i < 40; i++) add.Invoke(s, new object[] { 7, 3, i * 3 }); Console.WriteLine("PASS 40 calls, no exception"); }
  catch (TargetInvocationException e) { Console.WriteLine("FAIL " + e.InnerException.GetType().Name); fail++; }
  int n = (int)AccessTools.Field(t, "NumParts").GetValue(s); long sk = (long)typeof(HopelessBiosphere.Plugin).Assembly.GetType("HopelessBiosphere.FoliagePartsGuard").GetField("Skipped", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
  Console.WriteLine((n == 32 && sk == 8 ? "PASS" : "FAIL") + " parts kept " + n + ", skipped " + sk); if (!(n == 32 && sk == 8)) fail++;
  Console.WriteLine(fail == 0 ? "FOLIAGE GUARD PASS" : "FOLIAGE GUARD FAIL"); return fail; } }
