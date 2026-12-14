// StepCost: measured cost of one FishEco step (3 days) per cell, per habitat, with the plugin's real code. (saved tool)
using System; using System.IO; using System.Linq; using HopelessBiosphere.Core;
class StepCost { static void Main(string[] a) {
  var sp = FishSpecies.Load(new StreamReader(a[0]));
  var habs = new[] { ("reef",10f,27f,false), ("kelp",15f,12f,false), ("seagrass",4f,18f,false), ("open",40f,18f,false), ("deep",500f,5f,false), ("polar",100f,0f,false), ("lake",6f,14f,true) };
  foreach (var h in habs) { var e = new FishEco(sp); var ps = Enumerable.Range(0, 200).Select(i => new FishPatch { Habitat = h.Item1, Depth = h.Item2, TempC = h.Item3, Fresh = h.Item4, AreaM2 = 250000 }).ToList();
    foreach (var p in ps) e.Seed(p); foreach (var p in ps) e.Advance(p, 3);   // warm-up (JIT, caches)
    var sw = System.Diagnostics.Stopwatch.StartNew(); for (int r = 0; r < 10; r++) foreach (var p in ps) e.Advance(p, 3);
    Console.WriteLine(string.Format("{0,-9} {1,3} species: {2:0.000} ms per cell-step", h.Item1, ps[0].Pop.Count, sw.Elapsed.TotalMilliseconds / 2000)); } } }
