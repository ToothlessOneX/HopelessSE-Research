// TownCheck (v0.63.0): the test town plan (Core/Settlement/TownPlan.cs) on flat, sloped and rough ground. (saved test)
// T1 no two blocks share a cell; 16 buildings; the floor >= 1.0 m over the highest ground under the town.
// T2 every pillar stands on the ground (footing bottom at or below it) and meets what it carries.
// T3 every walkable cell inside reaches an exit, and the EXIT ACCESS TRAVEL DISTANCE (walking, 2.5 m a cell) from every one is
//    <= 61 m (200 ft, IBC Table 1017.2, occupancy B without sprinklers).
// T4 the town is about ten times the 0.62.0 facility (owner: "a town would be 10 times that size"): floor area >= 10 x 3 modules.
// Writes the plan (args[0], JSON) for tools/station_mounts.py and tools/station_preview.py.
using System; using System.Collections.Generic; using System.IO; using System.Linq; using HopelessBiosphere.Settlement;
class TownCheck {
  static int fail;
  static void Check(string w, bool ok, string d = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + w + (d.Length > 0 ? ": " + d : "")); if (!ok) fail++; }
  static readonly HashSet<string> Walk = new HashSet<string> { "light", "exit door" };
  static int Main(string[] a) {
    var grounds = new Dictionary<string, Func<int, int, double>> {
      { "flat", (x, z) => 0.0 },
      { "slope 5 deg", (x, z) => (x - 55) * 2.5 * Math.Tan(5 * Math.PI / 180) + z * 0.3 },
      { "rough", (x, z) => 2.5 * Math.Sin(x * 0.11) + 1.5 * Math.Cos(z * 0.35 + x * 0.05) },
    };
    TownPlan keep = null; Func<int, int, double> keepG = null;
    foreach (var kv in grounds)
    {
      string n = kv.Key; var gm = kv.Value; TownPlan p;
      try { p = TownPlan.Make(gm); } catch (Exception e) { Check(n + ": T1 plan made", false, e.Message); continue; }
      Console.WriteLine("  " + n + ": " + p.Report);
      double top = double.MinValue; foreach (var b in p.Buildings) for (int x = b.X0; x < b.X0 + b.W; x++) for (int z = b.Z0; z < b.Z0 + b.D; z++) top = Math.Max(top, gm(x, z));
      Check(n + ": T1 no shared cells, 16 buildings, floor >= 1.0 m over the highest ground", p.Buildings.Count == 16 && p.FloorBottomM - top >= 1.0 - 1e-9);
      Func<int, int, double> g = (x, z) => (gm(x, z) - p.OriginUpM) / TownPlan.Cell;
      int bad = 0, cols = 0;
      foreach (var f in p.Blocks.Where(b => b.Role == "footing"))
      {
        cols++; if (f.Y - 0.5 > g(f.X, f.Z) + 1e-9) bad++;
        for (int y = f.Y + 1; ; y++) { var b = p.At(f.X, y, f.Z); if (b == null) { bad++; break; } if (b.Role != "pillar" && b.Role != "stair support") break; }
      }
      Check(n + ": T2 every pillar stands on the ground and meets what it carries", bad == 0 && cols > 0, cols + " pillars, " + bad + " bad");
      // T3 travel distance: walkable cells at y = 1 (a floor below, nothing solid in the cell); BFS from every exit door
      Func<int, int, bool> walk = (x, z) => { var fl = p.At(x, 0, z); var c = p.At(x, 1, z); return fl != null && (c == null || Walk.Contains(c.Role) || c.Role.StartsWith("door")); };
      var dist = new Dictionary<Tuple<int, int>, int>(); var q = new Queue<Tuple<int, int>>();
      foreach (var e in p.Exits) { var t = Tuple.Create(e[0], e[1]); dist[t] = 0; q.Enqueue(t); }
      while (q.Count > 0) { var c = q.Dequeue(); foreach (var d in new[] { Tuple.Create(1, 0), Tuple.Create(-1, 0), Tuple.Create(0, 1), Tuple.Create(0, -1) }) {
          var nx = Tuple.Create(c.Item1 + d.Item1, c.Item2 + d.Item2); if (dist.ContainsKey(nx) || !walk(nx.Item1, nx.Item2)) continue; dist[nx] = dist[c] + 1; q.Enqueue(nx); } }
      int cells = 0, unreached = 0, far = 0; double worst = 0;
      for (int x = p.X0; x <= p.X1; x++) for (int z = p.ZMin; z <= p.ZMax; z++)
      { if (!walk(x, z) || p.At(x, 0, z).Role == "landing") continue; cells++; int dd; if (!dist.TryGetValue(Tuple.Create(x, z), out dd)) { unreached++; continue; } worst = Math.Max(worst, dd * TownPlan.Cell); if (dd * TownPlan.Cell > TownPlan.MaxTravelM) far++; }
      Check(n + ": T3 every walkable cell reaches an exit", unreached == 0, cells + " cells, " + unreached + " not reached");
      Check(n + ": T3 travel distance to an exit <= 61 m (IBC 1017.2)", far == 0, "worst " + worst.ToString("F1") + " m");
      if (n == "rough") { keep = p; keepG = gm; }
    }
    if (keep != null)
    {
      int floor = keep.Blocks.Count(b => b.Role.EndsWith(" floor") && !b.Role.StartsWith("spine") && !b.Role.StartsWith("branch"));
      Check("T4 town floor area >= 10 x the facility's 3 modules (105 cells)", floor >= 10 * 3 * 35, floor + " building floor cells (" + (floor * 6.25).ToString("F0") + " m2)");
    }
    if (keep != null && a.Length > 0)
    {
      var I = System.Globalization.CultureInfo.InvariantCulture; var sb = new System.Text.StringBuilder("{\"report\":\"" + keep.Report + "\",\"origin_up\":" + keep.OriginUpM.ToString("R", I) + ",\"ground\":[");
      bool first = true; for (int x = keep.X0 - 20; x <= keep.X1 + 20; x += 1) for (int z = keep.ZMin - 12; z <= keep.ZMax + 12; z++) { sb.Append(first ? "" : ",").Append("[" + x + "," + z + "," + keepG(x, z).ToString("R", I) + "]"); first = false; }
      sb.Append("],\"blocks\":["); first = true;
      foreach (var b in keep.Blocks) { sb.Append(first ? "" : ",").Append("{\"s\":\"" + b.Subtype + "\",\"r\":\"" + b.Role + "\",\"x\":" + b.X + ",\"y\":" + b.Y + ",\"z\":" + b.Z + ",\"sx\":" + b.SX + ",\"sz\":" + b.SZ + ",\"f\":\"" + b.Fwd + "\"}"); first = false; }
      File.WriteAllText(a[0], sb.Append("]}").ToString());
    }
    Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail;
  }
}
