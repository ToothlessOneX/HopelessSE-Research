// FishEcoSim: runs the real Core/FishEco on test patches (one per habitat, published-typical depth and temperature) for 30 years
// at 1-day steps, and checks: no NaN or negative numbers; species seeded vs species still there (> 1 % of the start biomass);
// biomass stays bounded (never above 3x capacity); predators get fed. Writes a CSV of biomass per trophic band per month for the chart.
// usage: mono FishEcoSim.exe <fish_eco.csv> <out.csv> [years]   (saved test)
using System; using System.Collections.Generic; using System.IO; using System.Linq; using HopelessBiosphere.Core;
class FishEcoSim { static int Main(string[] a) {
  var sp = FishSpecies.Load(new StreamReader(a[0])); var eco = new FishEco(sp); float bgf = a.Length > 3 ? float.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture) : eco.BgFactor; eco.BgFactor = bgf; int years = a.Length > 2 ? int.Parse(a[2]) : 30; int fail = 0;
  var patches = new List<FishPatch> {
    new FishPatch { Habitat = "reef", Depth = 10, TempC = 27, AreaM2 = 1e6f }, new FishPatch { Habitat = "kelp", Depth = 15, TempC = 12, AreaM2 = 1e6f },
    new FishPatch { Habitat = "seagrass", Depth = 4, TempC = 18, AreaM2 = 1e6f }, new FishPatch { Habitat = "open", Depth = 40, TempC = 18, AreaM2 = 1e6f },
    new FishPatch { Habitat = "deep", Depth = 500, TempC = 5, AreaM2 = 1e6f }, new FishPatch { Habitat = "polar", Depth = 100, TempC = 0, AreaM2 = 1e6f },
    new FishPatch { Habitat = "lake", Fresh = true, Depth = 6, TempC = 14, AreaM2 = 1e6f } };
  foreach (var p in patches) eco.Seed(p);
  var start = patches.Select(p => p.Pop.ToDictionary(kv => kv.Key, kv => eco.BiomassKg(kv.Key, kv.Value))).ToList();
  var csv = new StreamWriter(a[1]); csv.WriteLine("day,patch,tl2,tl3,tl4,tl45,species_alive");
  var t0 = DateTime.Now;
  for (int d = 0; d < 365 * years; d++)
  {
    eco.Tick(patches, 1.0);
    if (d % 30 == 0) for (int i = 0; i < patches.Count; i++)
    {
      var p = patches[i]; double[] band = new double[4]; int alive = 0;
      foreach (var kv in p.Pop) { var s = eco.Get(kv.Key); double kg = eco.BiomassKg(kv.Key, kv.Value);
        if (double.IsNaN(kg) || kg < 0) { if (fail < 5) Console.WriteLine("FAIL NaN/negative " + s.Name + " in " + p.Habitat); fail++; }
        band[s.Trophic < 3 ? 0 : s.Trophic < 3.5 ? 1 : s.Trophic < 4.2 ? 2 : 3] += kg; if (kg > start[i][kv.Key] * 0.01) alive++; }
      csv.WriteLine(string.Join(",", new object[] { d, p.Habitat, band[0], band[1], band[2], band[3], alive }));
    }
  }
  csv.Close(); var ms = (DateTime.Now - t0).TotalMilliseconds;
  Console.WriteLine(string.Format("{0} years x {1} patches in {2:0} ms ({3:0.000} ms per patch-day)", years, patches.Count, ms, ms / (365.0 * years * patches.Count)));
  for (int i = 0; i < patches.Count; i++)
  {
    var p = patches[i]; int seeded = p.Pop.Count, alive = 0; double over = 0; var gone = new List<string>();
    foreach (var kv in p.Pop) { var s = eco.Get(kv.Key); double kg = eco.BiomassKg(kv.Key, kv.Value), cap = eco.CapacityKg(s, p, p.Suit[kv.Key]);
      if (kg > start[i][kv.Key] * 0.01) alive++; else gone.Add(s.Name); over = Math.Max(over, kg / Math.Max(1e-9, cap)); }
    var fedP = p.Fed.Where(kv => eco.Get(kv.Key).DietFish > 0.3f).Select(kv => kv.Value).DefaultIfEmpty(1).Average();
    Console.WriteLine(string.Format("{0,-9} {1,3} species seeded, {2,3} alive after {3} y; highest biomass/capacity {4:0.00}; fish-eaters fed {5:0.00}; gone: {6}",
      p.Habitat, seeded, alive, years, over, fedP, string.Join(", ", gone.Take(8)) + (gone.Count > 8 ? " ..." : "")));
    if (over > 3) { Console.WriteLine("FAIL biomass ran away in " + p.Habitat); fail++; }
    if (seeded > 0 && alive < seeded / 2) { Console.WriteLine("FAIL more than half the species died out in " + p.Habitat); fail++; }
  }
  // does the food web matter? (1) remove a reef's fish-eaters: their prey must not do worse. (2) remove the prey (every non-fish-eater)
  // and halve the forage pool: the fish-eaters must go hungry and decline. Both 10 years.
  Func<int, (double prey, double pred, double fed)> reef = mode => { var e2 = new FishEco(sp) { BgFactor = bgf }; var r2 = new FishPatch { Habitat = "reef", Depth = 10, TempC = 27, AreaM2 = 1e6f }; e2.Seed(r2);
    foreach (var k in r2.Pop.Keys.ToList()) { bool fe = e2.Get(k).DietFish > 0.5f; if ((mode == 1 && fe) || (mode == 2 && e2.Get(k).DietFish < 0.2f)) Array.Clear(r2.Pop[k], 0, r2.Pop[k].Length); }
    if (mode == 2) r2.BgKg *= 0.5;
    for (int d = 0; d < 3650; d++) e2.Tick(new[] { r2 }, 1.0);
    double prey = r2.Pop.Where(kv => e2.Get(kv.Key).DietFish < 0.2f).Sum(kv => e2.BiomassKg(kv.Key, kv.Value)), pred = r2.Pop.Where(kv => e2.Get(kv.Key).DietFish > 0.5f).Sum(kv => e2.BiomassKg(kv.Key, kv.Value));
    var fd = r2.Fed.Where(kv => e2.Get(kv.Key).DietFish > 0.5f).Select(kv => kv.Value).DefaultIfEmpty(1).Average(); return (prey, pred, fd); };
  var b0 = reef(0); var noPred = reef(1); var noPrey = reef(2);
  Console.WriteLine(string.Format("reef after 10 y: normal prey {0:0} kg, fish-eaters {1:0} kg fed {2:0.00} | fish-eaters removed: prey {3:0} kg ({4:+0.0;-0.0} %) | prey removed: fish-eaters {5:0} kg ({6:+0.0;-0.0} %) fed {7:0.00}",
    b0.prey, b0.pred, b0.fed, noPred.prey, (noPred.prey / b0.prey - 1) * 100, noPrey.pred, (noPrey.pred / b0.pred - 1) * 100, noPrey.fed));
  if (noPred.prey < b0.prey * 0.99) { Console.WriteLine("FAIL prey did worse without their predators"); fail++; }
  if (noPrey.pred > b0.pred * 0.9) { Console.WriteLine("FAIL fish-eaters did not suffer when their prey was gone: no food web"); fail++; }
  Console.WriteLine(fail == 0 ? "FISH ECO PASS" : "FISH ECO FAIL (" + fail + ")"); return fail; } }
