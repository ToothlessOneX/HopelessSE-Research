// FishWorldCheck: the plugin's own FishWorld loads the ecosystem table from its embedded resource (298 species), maps every seabed kind
// to a habitat as documented, and a patch seeded through the real FishEco holds fish. (saved test)
using System; using System.Reflection; using HopelessBiosphere.Core;
class FishWorldCheck { static int Main() {
  int fail = 0; var t = typeof(HopelessBiosphere.Plugin).Assembly.GetType("HopelessBiosphere.FishWorld"); var F = BindingFlags.Static | BindingFlags.NonPublic;
  t.GetMethod("Load", F).Invoke(null, null); var eco = (FishEco)t.GetField("Eco", F).GetValue(null);
  Console.WriteLine((eco.Species.Count == 298 ? "PASS" : "FAIL") + " embedded table: " + eco.Species.Count + " species"); if (eco.Species.Count != 298) fail++;
  var hab = t.GetMethod("Habitat", F);
  Func<SeabedKind, float, float, bool, string> H = (k, d, c, s) => (string)hab.Invoke(null, new object[] { k, d, c, s });
  var cases = new (SeabedKind k, float d, float c, bool s, string want)[] { (SeabedKind.CoralReef, 10, 27, true, "reef"), (SeabedKind.Kelp, 15, 12, true, "kelp"), (SeabedKind.Seagrass, 4, 18, true, "seagrass"),
    (SeabedKind.Sand, 8, 18, true, "seagrass"), (SeabedKind.DeepOoze, 400, 5, true, "deep"), (SeabedKind.None, 300, 8, true, "deep"), (SeabedKind.None, 60, 18, true, "open"),
    (SeabedKind.IceShore, 5, 1, true, "polar"), (SeabedKind.Sand, 20, 1, true, "polar"), (SeabedKind.LakeBed, 6, 14, false, "lake") };
  foreach (var c in cases) { var got = H(c.k, c.d, c.c, c.s); bool ok = got == c.want; Console.WriteLine((ok ? "PASS " : "FAIL ") + c.k + " " + c.d + " m " + c.c + " C -> " + got); if (!ok) fail++; }
  var p = new FishPatch { Habitat = "kelp", Depth = 15, TempC = 12, AreaM2 = 250000 }; eco.Seed(p);
  Console.WriteLine((p.Pop.Count > 10 ? "PASS" : "FAIL") + " a kelp patch seeds " + p.Pop.Count + " species"); if (p.Pop.Count <= 10) fail++;
  Console.WriteLine(fail == 0 ? "FISH WORLD PASS" : "FISH WORLD FAIL"); return fail; } }
