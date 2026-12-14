// FishLedgerCheck (v0.19.0): the fish ledger, measured off the game with the plugin's own code and real SQLite (Core/Sqlite maps
// "winsqlite3" to libsqlite3.so.0 through HopelessBiosphere.dll.config here; in the game it is Windows' winsqlite3.dll).
//  1 cells written and read back equal (float32: relative error under 1e-6)
//  2 a failed write leaves the ledger as it was (rollback)
//  3 catch-up steps (3 days) against 1-day steps over 10 years, per habitat (the far-cell error)
//  4 a lag over 20 years skips whole years: the calendar keeps its day of the year
//  5 migration keeps the number of fish and moves them toward equal fill
//  6 (retired in v0.20)
//  7 timing: read and write of one cell, size of the file
// usage: mono FishLedgerCheck.exe <fish_eco.csv> <work dir>   (saved test)
using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Reflection; using HopelessBiosphere.Core;
class FishLedgerCheck {
  static int fail; static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) fail++; }
  static int Main(string[] a) {
    var sp = FishSpecies.Load(new StreamReader(a[0])); string dir = a[1]; Directory.CreateDirectory(dir);
    Console.WriteLine("SQLite " + Sqlite.Version());
    Func<string, float, float, bool, FishPatch> P = (h, d, t, fr) => new FishPatch { Habitat = h, Depth = d, TempC = t, Fresh = fr, AreaM2 = 250000 };
    // 1 round trip
    string f1 = Path.Combine(dir, "t1.db"); foreach (var x in new[] { "", "-wal", "-shm" }) if (File.Exists(f1 + x)) File.Delete(f1 + x);
    var eco = new FishEco(sp); var cells = new Dictionary<CellKey, FishPatch> { { new CellKey(123456789012345L, -40, 17), P("kelp", 15, 12, false) }, { new CellKey(5, 2, -3), P("lake", 6, 14, true) } };
    foreach (var p in cells.Values) eco.Seed(p); for (int d = 0; d < 400; d++) eco.Tick(cells.Values.ToList(), 1.0);
    using (var L = new FishLedger(f1)) L.Write(cells, eco.SimDays);
    double worst = 0; bool same = true;
    using (var L = new FishLedger(f1))
    {
      var e2 = new FishEco(sp); same &= L.SimDays == eco.SimDays && L.Count() == 2;
      foreach (var kv in cells) { var q = L.Read(e2, kv.Key); same &= q != null && q.Day == kv.Value.Day && q.BgKg == kv.Value.BgKg && q.Pop.Count == kv.Value.Pop.Count && q.Habitat == kv.Value.Habitat;
        foreach (var s in kv.Value.Pop) for (int i = 0; i < s.Value.Length; i++) worst = Math.Max(worst, Math.Abs(q.Pop[s.Key][i] - s.Value[i]) / Math.Max(1e-3, Math.Abs(s.Value[i]))); }
      same &= L.Read(e2, new CellKey(9, 9, 9)) == null;
    }
    Check(same && worst < 1e-6, "1 round trip: 2 cells, day, forage, habitat equal; worst relative error " + worst.ToString("0.0e0") + "; unknown cell reads null");
    // 2 rollback
    using (var L = new FishLedger(f1))
    {
      var bad = new FishPatch { Habitat = "kelp", AreaM2 = 1, Pop = null };
      bool threw = false; try { L.Write(new[] { new KeyValuePair<CellKey, FishPatch>(new CellKey(1, 1, 1), P("reef", 10, 27, false)), new KeyValuePair<CellKey, FishPatch>(new CellKey(1, 1, 2), bad) }, 999); } catch { threw = true; }
      Check(threw && L.Count() == 2 && L.SimDays == eco.SimDays, "2 failed write rolled back: " + L.Count() + " cells, sim day " + L.SimDays.ToString("0"));
    }
    // 3 catch-up step size
    var habs = new[] { P("reef", 10, 27, false), P("kelp", 15, 12, false), P("seagrass", 4, 18, false), P("open", 40, 18, false), P("deep", 500, 5, false), P("polar", 100, 0, false), P("lake", 6, 14, true) };
    double worstStep = 0; var tw = System.Diagnostics.Stopwatch.StartNew(); int steps5 = 0;
    foreach (var h in habs)
    {
      var eA = new FishEco(sp); var eB = new FishEco(sp); if (a.Length > 2) eB.CatchStep = double.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture); var pA = P(h.Habitat, h.Depth, h.TempC, h.Fresh); var pB = P(h.Habitat, h.Depth, h.TempC, h.Fresh); eA.Seed(pA); eB.Seed(pB);
      for (int d = 0; d < 3650; d++) eA.Advance(pA, 1.0);
      tw.Restart(); steps5 += eB.CatchUp(pB, 3650); double ms = tw.Elapsed.TotalMilliseconds;
      double tA = pA.Pop.Sum(kv => eA.BiomassKg(kv.Key, kv.Value)), tB = pB.Pop.Sum(kv => eB.BiomassKg(kv.Key, kv.Value));
      // per trophic band
      double bandWorst = 0; for (int band = 0; band < 4; band++) {
        Func<FishEco, FishPatch, double> B = (e, p) => p.Pop.Where(kv => { var t = e.Get(kv.Key).Trophic; int b = t < 3 ? 0 : t < 3.5 ? 1 : t < 4.2 ? 2 : 3; return b == band; }).Sum(kv => e.BiomassKg(kv.Key, kv.Value));
        double x = B(eA, pA), y = B(eB, pB); if (x > tA * 0.02) bandWorst = Math.Max(bandWorst, Math.Abs(y / x - 1)); }
      int aliveA = pA.Pop.Count(kv => eA.BiomassKg(kv.Key, kv.Value) > 1e-3), aliveB = pB.Pop.Count(kv => eB.BiomassKg(kv.Key, kv.Value) > 1e-3);
      Console.WriteLine(string.Format("   {0,-9} 10 y: 1-day {1:0} kg, catch-up {2:0} kg ({3:+0.0;-0.0} %); worst trophic band {4:0.0} %; species alive {5} vs {6}; catch-up {7:0} ms",
        h.Habitat, tA, tB, (tB / tA - 1) * 100, bandWorst * 100, aliveA, aliveB, ms));
      worstStep = Math.Max(worstStep, bandWorst);
    }
    Check(worstStep < 0.05, "3 catch-up steps of " + new FishEco(sp).CatchStep + " days: worst trophic band differs " + (worstStep * 100).ToString("0.0") + " % from 1-day steps after 10 years (limit 5 %)");
    // 4 long lag
    { var e = new FishEco(sp); var p = P("kelp", 15, 12, false); e.Seed(p); e.Advance(p, 100.25); double to = 100.25 + 365 * 57 + 3; e.Skipped = 0;
      var t = System.Diagnostics.Stopwatch.StartNew(); int n = e.CatchUp(p, to);
      Check(Math.Abs(p.Day - to) < 1e-6 && e.Skipped == 37 * 365 && n <= 20 * 122 + 2, "4 57-year lag: skipped " + e.Skipped / 365 + " whole years, ran " + n + " steps in " + t.ElapsedMilliseconds + " ms, now day " + p.Day.ToString("0.00") + " (wanted " + to.ToString("0.00") + ")"); }
    // 5 migration
    { var e = new FishEco(sp); var x = P("kelp", 15, 12, false); var y = P("kelp", 15, 12, false); e.Seed(x); e.Seed(y);
      int row = x.Pop.Keys.First(); for (int i = 1; i < y.Pop[row].Length; i++) y.Pop[row][i] *= 0.2;
      double before = x.Pop[row].Skip(1).Sum() + y.Pop[row].Skip(1).Sum(), gap0 = x.Pop[row][1] - y.Pop[row][1];
      for (int d = 0; d < 70; d++) e.Migrate(x, y, 1.0);
      double after = x.Pop[row].Skip(1).Sum() + y.Pop[row].Skip(1).Sum(), gap1 = x.Pop[row][1] - y.Pop[row][1];
      Check(Math.Abs(after - before) < 1e-9 * before && gap1 > 0 && gap1 < gap0 * 0.6, "5 migration: fish kept (" + before.ToString("0") + " -> " + after.ToString("0") + "), age-1 gap " + gap0.ToString("0") + " -> " + gap1.ToString("0") + " after 70 days"); }
    // 6 (v0.19 FishWorld.Pass) retired in v0.20: FishWorld now runs Core/EcoWeb; Tests/EcoWebCheck tests its pass and store
    // 7 timing on a big ledger: 3000 kelp/reef cells
    {
      string f7 = Path.Combine(dir, "t7.db"); foreach (var x in new[] { "", "-wal", "-shm" }) if (File.Exists(f7 + x)) File.Delete(f7 + x);
      var e = new FishEco(sp); var a1 = P("reef", 10, 27, false); var a2 = P("kelp", 15, 12, false); e.Seed(a1); e.Seed(a2);
      using (var L = new FishLedger(f7))
      {
        var t = System.Diagnostics.Stopwatch.StartNew();
        L.Write(Enumerable.Range(0, 3000).Select(i => new KeyValuePair<CellKey, FishPatch>(new CellKey(1, i % 60, i / 60), i % 2 == 0 ? a1 : a2)), 0); double wAll = t.Elapsed.TotalMilliseconds;
        t.Restart(); for (int i = 0; i < 100; i++) L.Read(e, new CellKey(1, (i * 7) % 60, (i * 13) % 50)); double r1 = t.Elapsed.TotalMilliseconds / 100;
        t.Restart(); for (int i = 0; i < 100; i++) L.Write(new[] { new KeyValuePair<CellKey, FishPatch>(new CellKey(1, i % 60, 3), a1) }, 0); double w1 = t.Elapsed.TotalMilliseconds / 100;
        t.Restart(); var old = L.Oldest(1e9, 16); double q = t.Elapsed.TotalMilliseconds;
        L.Dispose();
        double mb = new FileInfo(f7).Length / 1e6;
        Console.WriteLine(string.Format("   3000 cells (reef {0} + kelp {1} species): first write {2:0} ms; read one cell {3:0.00} ms (includes Seed); write one cell {4:0.00} ms; oldest-16 query {5:0.00} ms; file {6:0.0} MB ({7:0.0} kB a cell)",
          a1.Pop.Count, a2.Pop.Count, wAll, r1, w1, q, mb, mb * 1000 / 3000));
        Check(r1 < 20 && w1 < 50, "7 timing within the worker budget");
      }
    }
    Console.WriteLine(fail == 0 ? "FISH LEDGER PASS" : "FISH LEDGER FAIL (" + fail + ")"); return fail;
  }
}
