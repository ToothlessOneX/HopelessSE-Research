// FishPatchCheck: loads the game's VRage.Render11, applies HopelessBiosphere's real patches, and checks the fish prefix sits on
// MyShaderCompiler.Compile(5) with parameter names Harmony accepts, and that Compile(11) was found. (saved test)
using System; using System.Linq; using System.Reflection; using HarmonyLib;
class FishPatchCheck { static int Main() {
  int fail = 0; var r11 = Assembly.LoadFrom("/home/claude/gamebin/VRage.Render11.dll"); var asm = typeof(HopelessBiosphere.Plugin).Assembly;
  try { new Harmony("seabed.fish").PatchAll(asm); } catch (Exception e) { Console.WriteLine("FAIL PatchAll: " + e.Message); return 1; }
  { var fs0 = asm.GetType("HopelessBiosphere.FishShader"); Console.WriteLine("note after PatchAll: " + fs0.GetField("Note", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null)); foreach (var m in Harmony.GetAllPatchedMethods()) Console.WriteLine("  patched " + m.DeclaringType + "." + m.Name); }
  var comp = AccessTools.TypeByName("VRageRender.MyShaderCompiler");   // the copy Harmony patched (LoadFrom may give a second load context)
  var c5 = comp.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).First(x => x.Name == "Compile" && x.GetParameters().Length == 5 && x.GetParameters()[0].ParameterType == typeof(string) && x.ReturnType == typeof(byte[]));
  Console.WriteLine("Compile(5): " + string.Join(", ", c5.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name)));
  var info = Harmony.GetPatchInfo(c5); bool on = info != null && info.Prefixes.Any(p => p.PatchMethod.DeclaringType.FullName.Contains("FishShader"));
  Console.WriteLine((on ? "PASS" : "FAIL") + " fish prefix on MyShaderCompiler.Compile(5)"); if (!on) fail++;
  var fs = asm.GetType("HopelessBiosphere.FishShader"); var F = BindingFlags.Static | BindingFlags.NonPublic;
  var c11 = (MethodInfo)fs.GetField("_compile11", F).GetValue(null);
  Console.WriteLine((c11 != null ? "PASS" : "FAIL") + " Compile(11) found: " + (c11 == null ? "-" : string.Join(", ", c11.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name)))); if (c11 == null) fail++;
  Console.WriteLine("table rows " + ((System.Collections.IList)fs.GetField("Table", F).GetValue(null)).Count + "; note: " + fs.GetField("Note", F).GetValue(null));
  Console.WriteLine(fail == 0 ? "FISH PATCH PASS" : "FISH PATCH FAIL"); return fail; } }
