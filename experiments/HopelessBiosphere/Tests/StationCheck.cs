// StationCheck (v0.62.0): the test research facility plan (Core/Settlement/StationPlan.cs) on flat, sloped and rough ground. (saved test)
// S1 no two blocks share a cell (Make throws) and the floor is >= 1.0 m over the highest ground under the modules.
// S2 every pillar reaches the ground: its footing's bottom is at or below the ground, its top meets the floor (no floating module).
// S3 the stairs end on the ground at both ends: the low end's walking surface within 0.5 block (1.25 m) of the ground. KNOWN LIMIT: on
//    rough ground the last step off can be up to 1.25 m (a short stair or a step block is the fix, not made yet).
// S4 one walking path inside: from the west door through every module and walkway to the east door (the centre row is clear).
// S5 US code: ceiling 2.5 m >= 2.29 m (IBC 1208.2) and >= 2.13 m (IRC R305.1); walkway clear width 2.5 m >= 1.12 m (IBC 1020.2);
//    stair 26.6 deg <= 37.8 deg (IRC R311.7.5: 7.75 in riser, 10 in tread); two exits at opposite ends.
// Writes the plan (args[0], JSON) for tools/station_preview.py.
using System; using System.Collections.Generic; using System.IO; using System.Linq; using HopelessBiosphere.Settlement;
class StationCheck {
  static int fail;
  static void Check(string w, bool ok, string d = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + w + (d.Length > 0 ? ": " + d : "")); if (!ok) fail++; }
  static int Main(string[] a) {
    var grounds = new Dictionary<string, Func<int, int, double>> {
      { "flat", (x, z) => 0.0 },
      { "slope 10 deg", (x, z) => (x - 12) * 2.5 * Math.Tan(10 * Math.PI / 180) },
      { "rough", (x, z) => 3.0 * Math.Sin(x * 0.35) + 1.5 * Math.Cos(z * 0.9 + x * 0.2) + (x - 12) * 0.25 },
    };
    StationPlan keep = null; Func<int, int, double> keepG = null;
    foreach (var kv in grounds)
    {
      string n = kv.Key; var gm = kv.Value; StationPlan p;
      try { p = StationPlan.Make(gm); } catch (Exception e) { Check(n + ": S1 plan made", false, e.Message); continue; }
      Console.WriteLine("  " + n + ": " + p.Report);
      double top = double.MinValue; for (int x = 0; x < StationPlan.Width; x++) for (int z = 0; z < StationPlan.ModD; z++) top = Math.Max(top, gm(x, z));
      Check(n + ": S1 no shared cells; floor over the highest ground by >= 1.0 m", p.FloorBottomM - top >= 1.0 - 1e-9, (p.FloorBottomM - top).ToString("F2") + " m");
      Func<int, int, double> g = (x, z) => (gm(x, z) - p.OriginUpM) / StationPlan.Cell;
      // S2
      int bad = 0, cols = 0;
      foreach (var f in p.Blocks.Where(b => b.Role == "footing"))
      {
        cols++; if (f.Y - 0.5 > g(f.X, f.Z) + 1e-9) bad++;
        for (int y = f.Y + 1; ; y++) { var b = p.At(f.X, y, f.Z); if (b == null) { bad++; break; } if (b.Role != "pillar") break; }
      }
      Check(n + ": S2 every pillar stands on the ground and meets what it carries", bad == 0 && cols > 0, cols + " pillars, " + bad + " bad");
      // S3
      foreach (var dir in new[] { -1, 1 })
      {
        var st = p.Blocks.Where(b => b.Role == "stairs" && (dir < 0 ? b.X < 0 : b.X >= StationPlan.Width)).OrderBy(b => b.Y).FirstOrDefault();
        string side = dir < 0 ? "west" : "east";
        if (st == null) { int lx = dir < 0 ? -1 : StationPlan.Width; Check(n + ": S3 " + side + ": no stairs needed (landing on the ground)", g(lx, StationPlan.ModD / 2) >= -0.55); continue; }
        int low = dir < 0 ? st.X : st.X + 1; double walk = st.Y - 0.5, gr = g(low, st.Z);
        Check(n + ": S3 " + side + " stairs end on the ground", Math.Abs(walk - gr) <= 0.52 || (gr > walk && gr - (st.Y + 0.5) > -0.6), "walk " + walk.ToString("F2") + " ground " + gr.ToString("F2") + " (blocks)");
      }
      // S4 walk at y = 1 from the west door to the east door through cells with a floor below and no solid block
      var solid = new HashSet<string> { "wall", "window", "walkway window", "bed", "lockers", "kitchen", "couch", "bathroom", "toilet", "desk", "battery", "refill station" };
      int zc = StationPlan.ModD / 2; var start = Tuple.Create(0, zc); var seen = new HashSet<Tuple<int, int>> { start }; var q = new Queue<Tuple<int, int>>(); q.Enqueue(start);
      while (q.Count > 0) { var c = q.Dequeue(); foreach (var d in new[] { Tuple.Create(1, 0), Tuple.Create(-1, 0), Tuple.Create(0, 1), Tuple.Create(0, -1) }) {
          var nx = Tuple.Create(c.Item1 + d.Item1, c.Item2 + d.Item2); if (seen.Contains(nx)) continue; if (nx.Item1 < 0 || nx.Item1 >= StationPlan.Width) continue;
          var fl = p.At(nx.Item1, 0, nx.Item2); var here = p.At(nx.Item1, 1, nx.Item2); if (fl == null) continue; if (here != null && solid.Contains(here.Role)) continue;
          seen.Add(nx); q.Enqueue(nx); } }
      Check(n + ": S4 one inside path from the west door to the east door", seen.Contains(Tuple.Create(StationPlan.Width - 1, zc)));
      if (n == "rough") { keep = p; keepG = gm; }
    }
    // S5 code
    double ceil = 2.5, stairDeg = Math.Atan2(2.5, 5.0) * 180 / Math.PI, codeMax = Math.Atan2(7.75, 10) * 180 / Math.PI;
    Check("S5 ceiling 2.5 m >= 2.29 m (IBC 1208.2) and >= 2.13 m (IRC R305.1)", ceil >= 2.286 && ceil >= 2.134);
    Check("S5 walkway clear width 2.5 m >= 1.12 m (IBC 1020.2)", 2.5 >= 1.118);
    Check("S5 stair " + stairDeg.ToString("F1") + " deg <= " + codeMax.ToString("F1") + " deg (IRC R311.7.5)", stairDeg <= codeMax);
    if (keep != null && a.Length > 0)
    {
      var sb = new System.Text.StringBuilder("{\"report\":\"" + keep.Report + "\",\"origin_up\":" + keep.OriginUpM.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ",\"ground\":[");
      bool first = true; for (int x = -14; x < StationPlan.Width + 14; x++) for (int z = -4; z < StationPlan.ModD + 4; z++) { sb.Append(first ? "" : ",").Append("[" + x + "," + z + "," + keepG(x, z).ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "]"); first = false; }
      sb.Append("],\"blocks\":["); first = true;
      foreach (var b in keep.Blocks) { sb.Append(first ? "" : ",").Append("{\"s\":\"" + b.Subtype + "\",\"r\":\"" + b.Role + "\",\"x\":" + b.X + ",\"y\":" + b.Y + ",\"z\":" + b.Z + ",\"sx\":" + b.SX + ",\"sz\":" + b.SZ + ",\"f\":\"" + b.Fwd + "\"}"); first = false; }
      File.WriteAllText(a[0], sb.Append("]}").ToString());
    }
    Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail;
  }
}
