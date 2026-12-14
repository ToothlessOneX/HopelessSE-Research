// ProbeCheck (v0.22.0): the probe module counts, keeps states, records faults and timings, and reports them grouped; the food-web
// step finds a bad value (NaN) and puts it back, counted. Uses the plugin's own code (reflection: the probes are internal). (saved test)
// usage: mono ProbeCheck.exe <eco_templates.csv>
using System; using System.IO; using System.Linq; using System.Reflection; using System.Collections.Generic; using HopelessBiosphere.Core;
class ProbeCheck { static int Main(string[] a) {
  int fail = 0; Action<bool, string> Check = (ok, w) => { Console.WriteLine((ok ? "PASS " : "FAIL ") + w); if (!ok) fail++; };
  var P = typeof(HopelessBiosphere.Plugin).Assembly.GetType("HopelessBiosphere.Probe"); var F = BindingFlags.Static | BindingFlags.NonPublic;
  Action<string, long> Count = (k, n) => P.GetMethod("Count", F).Invoke(null, new object[] { k, n });
  P.GetMethod("Set", F).Invoke(null, new object[] { "fish_world.here", "kelp cell 1,2" });
  Count("fish_world.fill.groups", 3); Count("fish_world.fill.groups", 2); Count("swap.test", 1);
  P.GetMethod("Error", F).Invoke(null, new object[] { "fish_world.tick", new InvalidOperationException("test fault") });
  P.GetMethod("Time", F).Invoke(null, new object[] { "time.fish_move", 0.25 }); P.GetMethod("Time", F).Invoke(null, new object[] { "time.fish_move", 0.75 });
  P.GetMethod("Gauge", F).Invoke(null, new object[] { "eco.test", (Func<string>)(() => "42") });
  P.GetMethod("Gauge", F).Invoke(null, new object[] { "eco.broken", (Func<string>)(() => { throw new Exception("boom"); }) });
  var all = (List<string>)P.GetMethod("Lines", F).Invoke(null, new object[] { null, false });
  foreach (var l in all) Console.WriteLine("   " + l);
  string fw = all.FirstOrDefault(l => l.StartsWith("[fish_world]")) ?? "";
  Check(fw.Contains("fish_world.fill.groups 5") && fw.Contains("fish_world.here = kelp cell 1,2"), "counters add up (3 + 2 = 5) and states are kept, grouped under [fish_world]");
  Check(all.Any(l => l.Contains("error.fish_world.tick 1")), "a fault is counted");
  Check(all.Any(l => l.Contains("time.fish_move: 2 runs, mean 0.500 ms, max 0.750 ms")), "timings: count, mean, max");
  Check(all.Any(l => l.Contains("eco.test = 42")) && all.Any(l => l.Contains("eco.broken = (gauge failed: boom)")), "gauges are read when reporting; a failing gauge is reported, not thrown");
  var sw = (List<string>)P.GetMethod("Lines", F).Invoke(null, new object[] { "swap", false });
  Check(sw.Count == 1 && sw[0].StartsWith("[swap]"), "a prefix filter shows one part only (/seabed probe swap)");
  // the food-web step repairs a bad value
  var web = EcoWeb.Load(new StreamReader(a[0])); var t = web.Templates["kelp"]; var c = web.NewCell(t, r => 1f, t.TDesign, 30);
  int kk = Enumerable.Range(0, t.N).First(i => c.B[i] > 0); c.B[kk] = float.NaN;
  long r0 = EcoWeb.Repairs, s0 = EcoWeb.Steps; web.Step(c, 1);
  bool finite = c.B.All(x => !float.IsNaN(x) && !float.IsInfinity(x) && x >= 0);
  Console.WriteLine("   steps " + s0 + " -> " + EcoWeb.Steps + ", repairs " + r0 + " -> " + EcoWeb.Repairs + ", finite " + finite);
  Check(EcoWeb.Steps == s0 + 1 && EcoWeb.Repairs > r0 && finite, "a NaN biomass is found and repaired in the step (" + (EcoWeb.Repairs - r0) + " values repaired, all " + t.N + " pools finite)");
  web.Step(c, 1); Check(c.B.All(x => !float.IsNaN(x) && x >= 0), "the next step from the repaired cell is clean");
  Console.WriteLine(fail == 0 ? "PROBE PASS" : "PROBE FAIL (" + fail + ")"); return fail; } }
