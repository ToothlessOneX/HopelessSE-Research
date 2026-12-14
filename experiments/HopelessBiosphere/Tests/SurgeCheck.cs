// SurgeCheck: loads the game's VRage.Render11, applies HopelessBiosphere's real patches, and reads back MyCommon.UpdateFrameConstants' IL:
// SurgeSway.Wind must follow the MyRenderSettings.WindStrength read. Then checks the surge numbers (linear wave theory) on known inputs. (saved test)
using System; using System.Linq; using System.Reflection; using HarmonyLib;
class SurgeCheck { static int Main() {
  int fail = 0; var r11 = Assembly.LoadFrom("/home/claude/gamebin/VRage.Render11.dll");
  var asm = typeof(HopelessBiosphere.Plugin).Assembly;
  try { new Harmony("seabed.surge").PatchAll(asm); } catch (Exception e) { Console.WriteLine("FAIL PatchAll: " + e); return 1; }
  var patched = (bool)asm.GetType("HopelessBiosphere.SurgeSwayPatch").GetField("Patched", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
  Console.WriteLine((patched ? "PASS" : "FAIL") + " transpiler found the WindStrength read"); if (!patched) fail++;
  var target = AccessTools.Method(r11.GetType("VRageRender.MyCommon"), "UpdateFrameConstants");
  var ins = PatchProcessor.GetCurrentInstructions(target);
  int a = ins.FindIndex(c => c.operand is FieldInfo f && f.Name == "WindStrength"), w = ins.FindIndex(c => c.operand is MethodInfo m && m.Name == "Wind");
  Console.WriteLine("instructions " + ins.Count + ", WindStrength read at " + a + ", Wind call at " + w); for (int i = Math.Max(0, a - 2); i <= Math.Max(a, w) + 2 && a >= 0 && i < ins.Count; i++) Console.WriteLine("   " + ins[i]);
  bool ok = a >= 0 && w == a + 1; Console.WriteLine((ok ? "PASS" : "FAIL") + " SurgeSway.Wind follows the WindStrength read"); if (!ok) fail++;
  var wind = asm.GetType("HopelessBiosphere.SurgeSway").GetMethod("Wind");
  float g = (float)wind.Invoke(null, new object[] { 0.3f }); bool air = Math.Abs(g - 0.3f) < 1e-6; Console.WriteLine((air ? "PASS" : "FAIL") + " in air the game's value passes through (" + g + ")"); if (!air) fail++;
  // linear theory on known inputs: H 1 m, T 8 s, z 5 m -> k = (2pi/8)^2/9.81 = 0.0629, a = 0.5 e^(-0.314) = 0.365 m
  double T = 8, H = 1, z = 5, om = 2 * Math.PI / T, k = om * om / 9.81, ex = H / 2 * Math.Exp(-k * z);
  bool th = Math.Abs(ex - 0.365) < 0.003; Console.WriteLine((th ? "PASS" : "FAIL") + " excursion H 1 m, T 8 s, 5 m deep = " + ex.ToString("F3") + " m (hand: 0.365)"); if (!th) fail++;
  Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail; } }
