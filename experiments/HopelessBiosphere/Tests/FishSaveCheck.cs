// FishSaveCheck: the real FishEco saves its patches and loads them back unchanged (every age class of every species, sim day, forage
// pool), and the loaded world goes on ticking the same as the original. (saved test)
using System; using System.Collections.Generic; using System.IO; using System.Linq; using HopelessBiosphere.Core;
class FishSaveCheck { static int Main(string[] a) {
  int fail = 0; var sp = FishSpecies.Load(new StreamReader(a[0])); var e1 = new FishEco(sp);
  var ps = new Dictionary<long, FishPatch> { { 7, new FishPatch { Habitat = "kelp", Depth = 15, TempC = 12, AreaM2 = 250000 } }, { -3L << 40, new FishPatch { Habitat = "lake", Fresh = true, Depth = 6, TempC = 14, AreaM2 = 250000 } } };
  foreach (var p in ps.Values) e1.Seed(p); for (int d = 0; d < 400; d++) e1.Tick(ps.Values.ToList(), 1.0);
  var ms = new MemoryStream(); e1.Save(new BinaryWriter(ms), ps); Console.WriteLine("saved " + ms.Length + " bytes");
  var e2 = new FishEco(sp); ms.Position = 0; var back = e2.Load(new BinaryReader(ms));
  bool same = e2.SimDays == e1.SimDays && back.Count == ps.Count;
  foreach (var kv in ps) { var q = back[kv.Key]; same &= q.BgKg == kv.Value.BgKg && q.Pop.Count == kv.Value.Pop.Count;
    foreach (var s in kv.Value.Pop) same &= q.Pop[s.Key].SequenceEqual(s.Value); }
  Console.WriteLine((same ? "PASS" : "FAIL") + " loaded world equals the saved one"); if (!same) fail++;
  for (int d = 0; d < 100; d++) { e1.Tick(ps.Values.ToList(), 1.0); e2.Tick(back.Values.ToList(), 1.0); }
  double b1 = ps[7].Pop.Sum(kv => e1.BiomassKg(kv.Key, kv.Value)), b2 = back[7].Pop.Sum(kv => e2.BiomassKg(kv.Key, kv.Value));
  bool goOn = Math.Abs(b1 - b2) <= 1e-6 * Math.Max(1, b1); Console.WriteLine((goOn ? "PASS" : "FAIL") + " 100 more days: kelp " + b1.ToString("0.000") + " kg vs " + b2.ToString("0.000") + " kg"); if (!goOn) fail++;
  Console.WriteLine(fail == 0 ? "FISH SAVE PASS" : "FISH SAVE FAIL"); return fail; } }
