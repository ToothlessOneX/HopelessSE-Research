// AssetCheckTest: the real AssetCheck on a copy of the Mod folder: all ok, then one file removed and one changed. (saved test)
using System; using System.IO; using System.Reflection;
class T { static int Main(string[] a) {
  var F = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public; var t = typeof(HopelessBiosphere.Plugin).Assembly.GetType("HopelessBiosphere.AssetCheck");
  Func<int[]> run = () => { t.GetField("Ok", F).SetValue(null, 0); t.GetField("Bad", F).SetValue(null, 0); t.GetMethod("Run", F).Invoke(null, new object[] { a[0] }); return new[] { (int)t.GetField("Ok", F).GetValue(null), (int)t.GetField("Bad", F).GetValue(null) }; };
  var r1 = run(); Console.WriteLine((r1[1] == 0 && r1[0] > 0 ? "PASS" : "FAIL") + " complete folder: " + r1[0] + " ok, " + r1[1] + " bad");
  File.Delete(Path.Combine(a[0], "Mod", "Models", "HS_Boulders.mwm")); File.AppendAllText(Path.Combine(a[0], "Mod", "Models", "HS_KelpLowCanopy.mwm"), "x");
  var r2 = run(); Console.WriteLine((r2[1] == 2 ? "PASS" : "FAIL") + " one missing + one changed: " + r2[0] + " ok, " + r2[1] + " bad");
  return r1[1] == 0 && r2[1] == 2 ? 0 : 1; } }
