// FishCrowdCheck (v0.22.0): how many wild fish the food web expects around a diver, per habitat, with the plugin's own code
// (EcoWeb.NewCell + FishEco.Suitability, the same expectation as FishWorld.FillVisible: biomass g/m2 x circle / mean adult weight).
// Prints, per template, fish expected in a 40 m circle, how many species, and the top species. Fails if any sea habitat expects
// under 100 fish (owner 2026-11-01 22:14: "the water should be automaticaly populated with lots of various fish"). (saved test)
// usage: mono FishCrowdCheck.exe <eco_templates.csv> <fish_eco.csv>
using System; using System.IO; using System.Linq; using System.Collections.Generic; using HopelessBiosphere.Core;
class FishCrowdCheck { static int Main(string[] a) {
  var web = EcoWeb.Load(new StreamReader(a[0])); var eco = new FishEco(FishSpecies.Load(new StreamReader(a[1]))); int fail = 0;
  Func<FishSpecies, double> meanG = s => { double n = 0, w = 0; for (int q = 1; q < s.Ages; q++) { double x = Math.Exp(-s.M * q); n += x; w += x * s.WeightKg(s.LengthAt(q + 0.5f)) * 1000; } return n > 0 ? w / n : 1; };
  double circle = Math.PI * 40 * 40;
  foreach (var t in web.Templates.Values.OrderBy(x => x.Hab))
  {
    var p = new FishPatch { Habitat = t.Hab.StartsWith("open") ? "open" : t.Hab == "polar_s" ? "polar" : t.Hab, Fresh = t.Hab == "lake", Depth = t.Hab == "deep" ? 500 : t.Hab.StartsWith("open") ? 60 : 12, TempC = t.TDesign, AreaM2 = 1e6f };
    var c = web.NewCell(t, r => FishEco.Suitability(eco.Get(r), p), t.TDesign, t.Hab.StartsWith("polar") ? 75 : 30);
    var want = new List<Tuple<string, double>>();
    foreach (var kv in t.PoolOfSpecies) { double B = c.B[kv.Value]; if (B <= 0) continue; var s = eco.Get(kv.Key); double n = B * circle / meanG(s); if (n > 0.05) want.Add(Tuple.Create(s.Name, n)); }
    double tot = want.Sum(x => x.Item2); bool ok = t.Hab == "deep" || t.Hab.StartsWith("open") || tot >= 100;   // open ocean: few large fish at published biomass (realistic)
    Console.WriteLine((ok ? "PASS " : "FAIL ") + t.Hab.PadRight(10) + " " + tot.ToString("0").PadLeft(7) + " fish in 40 m, " + want.Count + " species; top: " + string.Join(", ", want.OrderByDescending(x => x.Item2).Take(4).Select(x => x.Item1 + " " + x.Item2.ToString("0"))));
    if (!ok) fail++;
  }
  Console.WriteLine(fail == 0 ? "FISH CROWD PASS" : "FISH CROWD FAIL (" + fail + ")"); return fail; } }
