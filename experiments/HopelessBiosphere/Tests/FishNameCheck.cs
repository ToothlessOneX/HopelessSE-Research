// FishNameCheck: the names an owner types after /seabed fish must find a species (FishTest.Find over the embedded fish_waves.csv).
// v0.16.0 matched Latin names only, so "/seabed fish shark" failed in game. (saved test)
using System; using System.Reflection;
class FishNameCheck { static int Main() {
  var t = typeof(HopelessBiosphere.Plugin).Assembly.GetType("HopelessBiosphere.FishTest"); var m = t.GetMethod("Find", BindingFlags.Static | BindingFlags.NonPublic);
  int fail = 0;
  foreach (var q in new[] { "shark", "eel", "pike", "cod", "tuna", "plaice", "seahorse", "clownfish", "great white shark", "Esox lucius", "mola", "moray", "flounder", "salmon", "trout", "grouper", "lanternfish" })
  { var a = new object[] { q, null }; var r = (string[])m.Invoke(null, a);
    Console.WriteLine((r != null ? "PASS " : "FAIL ") + q + " -> " + (r == null ? (string)a[1] : r[1] + " / " + (r.Length > 10 ? r[10] : "") + (string)a[1])); if (r == null) fail++; }
  { var a = new object[] { "zzzz", null }; var r = (string[])m.Invoke(null, a); Console.WriteLine((r == null ? "PASS" : "FAIL") + " nonsense finds nothing"); if (r != null) fail++; }
  Console.WriteLine(fail == 0 ? "FISH NAME PASS" : "FISH NAME FAIL (" + fail + ")"); return fail; } }
