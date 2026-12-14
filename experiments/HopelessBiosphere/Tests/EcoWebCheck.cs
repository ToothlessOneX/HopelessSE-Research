// EcoWebCheck (v0.20): the food-web engine (Core/EcoWeb) on every published template, off the game. (saved test)
//  1 steady base: with seasons and temperature off, every group stays at its published biomass (the balance and the equations agree)
//  2 50 years with seasons on (cell at the template's design temperature, latitude 30, polar 75): no NaN; no group runs away (> 20x base);
//    how many groups fall below 1 % of base (reported)
//  3 the web matters (reef): no herbivorous fish -> turf algae up; no grazers at all -> algae up more; no algae -> herbivores down;
//    no fish-eaters -> their prey up
//  4 step size: 1-day steps against 0.05-day steps over 1 year
//  5 cost per cell-day per template, single thread
// usage: mono EcoWebCheck.exe <eco_templates.csv> <fish_eco.csv>
using System; using System.IO; using System.Linq; using System.Collections.Generic; using HopelessBiosphere.Core;
class EcoWebCheck {
  static int fail; static void Check(bool ok, string w) { Console.WriteLine((ok ? "PASS " : "FAIL ") + w); if (!ok) fail++; }
  static int Main(string[] a) {
    var web = EcoWeb.Load(new StreamReader(a[0])); var sp = FishSpecies.Load(new StreamReader(a[1])); var eco = new FishEco(sp);
    foreach (var t in web.Templates.Values) Console.WriteLine(string.Format("   {0,-9} {1,-32} {2,3} pools, {3,5} links; rebalanced {4}{5}", t.Hab, t.Name, t.N, t.LPred.Length, t.Rebalanced, t.Notes.Count > 0 ? ": " + string.Join("; ", t.Notes.Take(3)) : ""));
    Func<EcoTemplate, EcoCell> Base = t => web.NewCell(t, r => 1f, t.TDesign, t.Hab.StartsWith("polar") ? 75 : 30);
    // 1
    double worst = 0; string worstAt = "";
    foreach (var t in web.Templates.Values) { var c = Base(t); var b0 = c.B.ToArray();
      for (int d = 0; d < 365; d++) web.Step(c, 1, false);
      for (int i = 0; i < t.N; i++) if (b0[i] > 1e-9) { double e = Math.Abs(c.B[i] / b0[i] - 1); if (e > worst) { worst = e; worstAt = t.Hab + " " + t.PoolName[i]; } } }
    Check(worst < 0.01, "1 base is steady: after 1 year without seasons the largest change of any group is " + (worst * 100).ToString("0.000") + " % (" + worstAt + ")");
    // 2
    foreach (var t in web.Templates.Values) { var c = Base(t); var b0 = c.B.ToArray(); bool nan = false; double hi = 0; int low = 0; var lowN = new List<string>(); var mean = new double[t.N];
      for (int d = 0; d < 365 * 50; d++) { web.Step(c, 1, true); if (d >= 365 * 49) for (int i = 0; i < t.N; i++) mean[i] += c.B[i] / 365.0; }   // the last year's mean (seasons)
      for (int i = 0; i < t.N; i++) { if (float.IsNaN(c.B[i])) nan = true; if (b0[i] > 1e-9) { double f = mean[i] / b0[i]; hi = Math.Max(hi, f); if (f < 0.01) { low++; lowN.Add(t.PoolName[i]); } } }
      Check(!nan && hi < 20, string.Format("2 {0,-9} 50 years with seasons (mean of year 50): highest group {1:0.00}x base, {2} groups under 1 % of base{3}; nutrients {4:0.00}x", t.Hab, hi, low, low > 0 ? " (" + string.Join(", ", lowN.Take(5)) + ")" : "", c.Nut / t.N0)); }
    // 3 reef knockouts, 10 years with seasons
    var reef = web.Templates["reef"]; Func<string, int[]> pools = pat => Enumerable.Range(0, reef.N).Where(i => reef.Slot[i] >= 0 && reef.PoolName[reef.SlotPools[reef.Slot[i]][0]].StartsWith(pat) || reef.PoolName[i].StartsWith(pat)).ToArray();
    Func<int[], int[], double[]> Run = (kill, watch) => { var c = Base(reef); foreach (int i in kill) { c.B[i] = 0; c.W[i] = 0; } for (int d = 0; d < 3650; d++) web.Step(c, 1, true); return watch.Select(i => (double)c.B[i]).ToArray(); };
    var turf = pools("Turf algae").Concat(pools("Macroalgae")).ToArray(); var herb = pools("Herbivores"); var urch = pools("Urchins"); var pisc = pools("Piscivores").Concat(pools("Sharks and jacks")).ToArray();
    Func<double[], double> S = v => v.Sum();
    var nAll = turf.Concat(herb).Concat(pisc).ToArray(); var normal = Run(new int[0], nAll);
    double turf0 = S(normal.Take(turf.Length).ToArray()), herb0 = S(normal.Skip(turf.Length).Take(herb.Length).ToArray());
    double turfNoHerb = S(Run(herb, turf)), turfNoGraz = S(Run(herb.Concat(urch).ToArray(), turf)), herbNoAlgae = S(Run(turf, herb));
    var prey = pools("Herbivores").Concat(pools("MIF")).Concat(pools("Detritivores")).ToArray(); double prey0 = S(Run(new int[0], prey)), preyNoPisc = S(Run(pisc, prey));
    Console.WriteLine(string.Format("   reef 10 y: algae {0:0.0} g/m2 | no herbivorous fish {1:0.0} | no fish or urchin grazers {2:0.0} | herbivores {3:0.00} g/m2, no algae {4:0.00} | fish-eaters' prey {5:0.0}, no fish-eaters {6:0.0}", turf0, turfNoHerb, turfNoGraz, herb0, herbNoAlgae, prey0, preyNoPisc));
    Check(turfNoHerb > turf0 && turfNoGraz > turfNoHerb && herbNoAlgae < herb0 * 0.5 && preyNoPisc > prey0, "3 the reef web reacts: grazers hold algae down, herbivores need algae, fish-eaters hold their prey down");
    // 4 step size
    double wstep = 0; foreach (var t in web.Templates.Values) { var c1 = Base(t); var c2 = Base(t); for (int d = 0; d < 365; d++) web.Step(c1, 1, true); for (int d = 0; d < 7300; d++) web.Step(c2, 0.05, true);
      for (int i = 0; i < t.N; i++) if (c2.B[i] > t.Bt[i] * c2.W[i] * 0.01) wstep = Math.Max(wstep, Math.Abs(c1.B[i] / c2.B[i] - 1)); }
    Check(wstep < 0.05, "4 1-day steps against 0.05-day steps over 1 year: worst group differs " + (wstep * 100).ToString("0.0") + " % (limit 5 %)");
    // 5 cost
    foreach (var t in web.Templates.Values) { var cs = Enumerable.Range(0, 200).Select(_ => Base(t)).ToList(); foreach (var c in cs) web.Step(c, 1, true);
      var sw = System.Diagnostics.Stopwatch.StartNew(); for (int r = 0; r < 20; r++) foreach (var c in cs) web.Step(c, 1, true);
      Console.WriteLine(string.Format("   cost {0,-9} {1:0.0000} ms per cell-day", t.Hab, sw.Elapsed.TotalMilliseconds / 4000)); }
    // 6 store round trip through real SQLite (Core/EcoStore)
    { string f = Path.Combine(a.Length > 2 ? a[2] : "/tmp", "eco_store_test.db"); foreach (var x in new[] { "", "-wal", "-shm" }) if (File.Exists(f + x)) File.Delete(f + x);
      var cells = web.Templates.Values.Select((t, k) => { var c = Base(t); c.Planet = 77; c.J = k; c.I = 3; c.Hab = t.Hab; for (int d = 0; d < 40; d++) web.Step(c, 1, true); return c; }).ToList();
      using (var st = new EcoStore(f)) st.Write(cells, 123.5);
      int dropped; List<EcoCell> back; double sd; using (var st = new EcoStore(f)) { back = st.ReadAll(web, out dropped); sd = st.SimDays; }
      bool same = back.Count == cells.Count && dropped == 0 && sd == 123.5;
      foreach (var c in cells) { var b = back.First(x => x.J == c.J); same &= b.T == c.T && b.Day == c.Day && b.Nut == c.Nut && b.B.SequenceEqual(c.B) && b.W.SequenceEqual(c.W) && b.Hab == c.Hab; }
      Check(same, "6 store round trip: " + back.Count + " cells, every pool, weight, nutrient pool, day and the sim day equal"); }
    // 7 the plugin's real worker pass (FishWorld.Pass) on 16,000 cells (about the water of a 60 km planet at 1 km cells): days it keeps up
    { var W = typeof(HopelessBiosphere.Plugin).Assembly.GetType("HopelessBiosphere.FishWorld"); var F = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
      W.GetField("Web", F).SetValue(null, web); W.GetField("Eco", F).SetValue(null, eco); var pass = W.GetMethod("Pass", F);
      var ts = web.Templates.Values.ToArray(); var cells = Enumerable.Range(0, 16000).Select(k => { var c = Base(ts[k % ts.Length]); c.Day = 0; c.Planet = 1; c.J = k / 200; c.I = k % 200; return c; }).ToArray();
      double now = 0; var sw = System.Diagnostics.Stopwatch.StartNew(); int passes = 0; double maxPass = 0;
      // the default speed x4380: 1 sim day per 19.7 s; a pass a second -> 0.0507 days a pass.
      // 2026-11-02 test maintenance (measured: 2400 passes, lag every 200): the lag is a sawtooth, 0.5 -> 1.6 days, period ~1400 passes,
      // no drift; its first peak (1.60 d) comes at pass 150. So 300 passes (5 min of play) with the PEAK lag checked every 10 passes is a
      // stronger check than the old end value after 600 passes (1.42 d, half the time).
      double behind = 0;
      for (int k = 0; k < 300; k++) { now += 4380 / 86400.0; var t0 = sw.Elapsed.TotalMilliseconds; pass.Invoke(null, new object[] { cells, now }); maxPass = Math.Max(maxPass, sw.Elapsed.TotalMilliseconds - t0); passes++;
        if (passes % 10 == 0) { double b = 0; foreach (var c in cells) b = Math.Max(b, now - c.Day); behind = Math.Max(behind, b); } }
      Console.WriteLine(string.Format("   pass on 16000 cells: {0} passes (5 min of play at x4380 = {1:0.0} sim days), mean {2:0.0} ms, worst {3:0.0} ms; furthest cell at most {4:0.00} days behind", passes, now, sw.Elapsed.TotalMilliseconds / passes, maxPass, behind));
      Check(behind < 2, "7 the real worker pass keeps 16,000 cells within 2 days of the world clock"); }
    Console.WriteLine(fail == 0 ? "ECO WEB PASS" : "ECO WEB FAIL (" + fail + ")"); return fail; } }
