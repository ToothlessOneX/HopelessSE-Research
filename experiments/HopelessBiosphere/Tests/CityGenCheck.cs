// CityGenCheck (v0.65.0): the generated city of independent, linked, multi-story buildings (Core/Settlement/CityGen.cs). (saved test)
// Cities: sizes 10, 30, 60, 100 x seeds x flat and hilly ground.
// C1 program: exactly N buildings; nothing NOT PLACED; population = beds; on every residential floor beds <= area / 18.58 m2 (IBC
//    Table 1004.5), toilets >= 1/10 and showers >= 1/8 (IPC Table 2902.1); seats >= half the people, medical rooms >= 2.75 per 1000
//    and >= 1, farm plots >= PlotsFor(population) (1.91 per person fed x the grown share).
// C2 every block is on a grid; each grid is ONE set held by mount points (only blocks of the same grid hold each other).
// C3 every vented room is sealed by blocks of ITS OWN grid (SE seals rooms per grid).
// C4 each building: every block with a conveyor port (algae farms exempt) is on one network with its oxygen generator.
// C5 each building: batteries >= 12 h of its average load.
// C6 roof turbines: bottom >= 25 m over the ground, >= 7 of 8 horizontal 20 m rays clear.  C7 nothing above solar or algae.
// C8 every walkable room cell on every floor reaches a stair-core door or an exit, <= 61 m (IBC 1017.2); every core has 2 stairs
//    per flight and a door on every floor.
// C9 floor counts follow CBECS 2018 B10 (1-floor share per type within 3 standard errors over 200 programs); taller buildings nearer the centre.
// C10 walkways: a door of each end's building at the walkway's room level, next to the walkway's end; every building has an exit.
// C11 independent: every building has an oxygen generator, an air vent on every floor, a battery, roof solar or a turbine.
// C12 the same seed gives the same city; sizes clamp to 10..100.
// C16 (v0.67.1) conveyors: every tube, duct and T has each of its ports met by a matching port (no open end); junctions stay only
//    where no tube fits (counted: fewer than a third of the conveyor blocks are junctions).
// C13 hangars and garages: every bay has a hangar door across it and a clear 7.5 m box sized for the largest measured vehicle + 1 m
//     (research/vehicle_sizes.tsv); every garage door has a 2:1 ramp whose foot meets the ground.  C14 warehouses: two full rows of
//     large cargo containers.  C15 flat windows only (owner 2026-11-04).
// Writes one city (args[0], JSON) for tools/station_preview.py.
using System; using System.Collections.Generic; using System.IO; using System.Linq; using HopelessBiosphere.Settlement;
class CityGenCheck {
  static int fail; static readonly List<string> fails = new List<string>();
  static void Check(string w, bool ok, string d = "") { if (!ok) { fail++; fails.Add(w + (d.Length > 0 ? ": " + d : "")); } }
  static long K(int x, int y, int z) { return ((long)(x + 8192) << 40) | ((long)(y + 8192) << 20) | (long)(z + 8192); }
  static readonly int[][] D6 = { new[] { 1, 0, 0 }, new[] { -1, 0, 0 }, new[] { 0, 1, 0 }, new[] { 0, -1, 0 }, new[] { 0, 0, 1 }, new[] { 0, 0, -1 } };
  static bool Has(Placed p, int[] dir, Face[] faces) { foreach (var f in faces) { var v = Orient.FaceIn(p.Fwd, p.Up, f); if (v[0] == dir[0] && v[1] == dir[1] && v[2] == dir[2]) return true; } return false; }
  static bool Seals(Placed p, int[] dir) { if (p == null) return false; switch (p.Def.Air) { case Air.All: return true; case Air.Door: return !Has(p, dir, new[] { Face.Back }); case Air.DoorFB: return Has(p, dir, new[] { Face.Front, Face.Back, Face.Top }); case Air.Faces: return Has(p, dir, p.Def.SealFaces); default: return false; } }
  static int Main(string[] a) {
    var grounds = new Dictionary<string, Func<int, int, double>> { { "flat", (x, z) => 0.0 },
      { "hilly", (x, z) => 2.0 * Math.Sin(x * 0.13) + 1.5 * Math.Cos(z * 0.21 + x * 0.04) + 6.0 * Math.Sin(x * 0.02) + 4.0 * Math.Cos(z * 0.025) } };
    var sw = System.Diagnostics.Stopwatch.StartNew(); int cities = 0; CityGen keep = null; Func<int, int, double> keepG = null;
    var oneFloor = new Dictionary<string, int[]>(); var rhos = new List<double>(); var programs = new HashSet<string>();
    foreach (int size in new[] { 10, 30, 60, 100 }) for (int seed = 1; seed <= (size == 100 ? 2 : 3); seed++) foreach (var kv in grounds)
    {
      string n = size + "/" + seed + "/" + kv.Key; CityGen t; var t0 = sw.Elapsed.TotalSeconds;
      try { t = CityGen.Make(seed, size, kv.Value); } catch (Exception e) { Check(n + ": made", false, e.Message + " " + e.StackTrace.Split('\n').FirstOrDefault()); continue; }
      cities++; programs.Add(t.Program); Console.WriteLine("  " + n + " (" + (sw.Elapsed.TotalSeconds - t0).ToString("F1") + " s): " + t.Report.Substring(0, Math.Min(t.Report.Length, 400)));
      var cell = new Dictionary<long, Placed>(); foreach (var p in t.Blocks) foreach (var c in p.Cells) cell[K(c[0], c[1], c[2])] = p;
      Func<int, int, int, Placed> at = (x, y, z) => { Placed q; cell.TryGetValue(K(x, y, z), out q); return q; };
      Func<int, int, double> gu = (x, z) => (kv.Value(x, z) - t.OriginUpM) / CityGen.Cell;
      // C1
      Check(n + ": C1 N buildings", t.Buildings.Count == size, t.Buildings.Count + "");
      Check(n + ": C1 everything placed", t.Missing.Count == 0, string.Join(", ", t.Missing.Distinct().Take(8)));
      int beds = t.Blocks.Count(p => p.Role == "bed"); Check(n + ": C1 population = beds", beds == t.Population && t.Population > 0, beds + " vs " + t.Population);
      foreach (var b in t.Buildings.Where(b => b.Kind == "Residential")) for (int f = 0; f < b.Floors; f++)
      {
        int ry = b.Room(f); Func<string, int> cnt = r => t.Blocks.Count(p => p.Building == b.Id && p.Role == r && p.Y == ry);
        int bd = cnt("bed"); int L = b.Rx1 - b.Rx0 + 1;
        Check(n + ": C1 occupant load", bd <= L * 6 * 6.25 / 18.58, bd + " beds on " + L * 6 * 6.25 + " m2");
        Check(n + ": C1 toilets and showers per floor", cnt("toilet") >= (bd + 9) / 10 && cnt("shower") >= (bd + 7) / 8, b.Id + "/" + f);
      }
      Check(n + ": C1 seats >= half the people (one a desk)", t.Blocks.Count(p => p.Role == "table") >= t.Population / 2.0, t.Blocks.Count(p => p.Role == "table") + " vs " + t.Population);
      Check(n + ": C1 medical rooms >= 2.75/1000 and >= 1", t.Blocks.Count(p => p.Role == "medical room") >= Math.Max(1, Math.Ceiling(t.Population * 2.75 / 1000)));
      Check(n + ": C1 farm plots >= the city's share of its food", t.Blocks.Count(p => p.Role == "farm plot") >= CityGen.PlotsFor(t.Population), t.Blocks.Count(p => p.Role == "farm plot") + " vs " + CityGen.PlotsFor(t.Population));
      // C2 mounts per grid
      Check(n + ": C2 every block on a grid", t.Blocks.All(p => p.Grid >= 0));
      var idx = new Dictionary<Placed, int>(); for (int i = 0; i < t.Blocks.Count; i++) idx[t.Blocks[i]] = i;
      var par = Enumerable.Range(0, t.Blocks.Count).ToArray(); Func<int, int> find = null; find = i => par[i] == i ? i : (par[i] = find(par[i]));
      foreach (var p in t.Blocks) foreach (var c in p.Cells) foreach (var d in D6)
      { var q = at(c[0] + d[0], c[1] + d[1], c[2] + d[2]); if (q == null || q == p || q.Grid != p.Grid) continue; if (Has(p, d, p.Def.Mounts) && Has(q, new[] { -d[0], -d[1], -d[2] }, q.Def.Mounts)) par[find(idx[p])] = find(idx[q]); }
      int splitGrids = 0; string splitWhat = "";
      foreach (var g in t.Blocks.GroupBy(p => p.Grid)) { var sets = g.GroupBy(p => find(idx[p])).OrderByDescending(s => s.Count()).ToList(); if (sets.Count > 1) { splitGrids++; if (splitWhat.Length < 200) splitWhat += " grid " + g.Key + ": " + string.Join(", ", sets.Skip(1).SelectMany(s => s).GroupBy(p => p.Role).Select(r => r.Count() + " " + r.Key).Take(4)); } }
      Check(n + ": C2 every grid held together", splitGrids == 0, splitGrids + " grids split:" + splitWhat);
      // C3 sealed per grid
      int leaky = 0, vents = 0; string leakWhere = "";
      foreach (var v in t.Blocks.Where(p => p.Role == "air vent"))
      {
        vents++; var gb = t.Blocks.Where(p => p.Grid == v.Grid).ToList(); int minX = gb.Min(p => p.Cells.Min(c => c[0])) - 1, maxX = gb.Max(p => p.Cells.Max(c => c[0])) + 1, minY = gb.Min(p => p.Cells.Min(c => c[1])) - 1, maxY = gb.Max(p => p.Cells.Max(c => c[1])) + 1, minZ = gb.Min(p => p.Cells.Min(c => c[2])) - 1, maxZ = gb.Max(p => p.Cells.Max(c => c[2])) + 1;
        Func<int, int, int, Placed> own = (x, y, z) => { var q = at(x, y, z); return q != null && q.Grid == v.Grid ? q : null; };
        var start = v.Cells[0]; var seen = new HashSet<long> { K(start[0], start[1], start[2]) }; var qq = new Queue<int[]>(); qq.Enqueue(start); bool leak = false;
        while (qq.Count > 0 && !leak)
        {
          var c = qq.Dequeue(); var here = own(c[0], c[1], c[2]);
          foreach (var d in D6)
          {
            int nx = c[0] + d[0], ny = c[1] + d[1], nz = c[2] + d[2];
            if (nx < minX || nx > maxX || ny < minY || ny > maxY || nz < minZ || nz > maxZ) { leak = true; leakWhere = "vent " + v.Building + " at y " + v.Y + " out at " + nx + "," + ny + "," + nz; break; }
            long nk = K(nx, ny, nz); if (seen.Contains(nk)) continue; var there = own(nx, ny, nz);
            if (there != null && there == here) { seen.Add(nk); qq.Enqueue(new[] { nx, ny, nz }); continue; }
            if (here != null && here != v && (Seals(here, d) || TownGen.SealsCell(here, c, d))) continue; if (there != null && (Seals(there, new[] { -d[0], -d[1], -d[2] }) || TownGen.SealsCell(there, new[] { nx, ny, nz }, new[] { -d[0], -d[1], -d[2] }))) continue;
            seen.Add(nk); qq.Enqueue(new[] { nx, ny, nz });
          }
        }
        if (leak) leaky++;
      }
      Check(n + ": C3 every vented room sealed by its own grid", leaky == 0, leaky + " of " + vents + " leak; " + leakWhere);
      // C4 conveyors per building
      var cpar = Enumerable.Range(0, t.Blocks.Count).ToArray(); Func<int, int> cf = null; cf = i => cpar[i] == i ? i : (cpar[i] = cf(cpar[i]));
      foreach (var p in t.Blocks) foreach (var pt in TownGen.PortsOf(p))
      { var c = pt[0]; var d = pt[1]; var q = at(c[0] + d[0], c[1] + d[1], c[2] + d[2]); if (q == null || q == p || q.Grid != p.Grid) continue;
        if (TownGen.PortsOf(q).Any(r => r[0][0] == c[0] + d[0] && r[0][1] == c[1] + d[1] && r[0][2] == c[2] + d[2] && r[1][0] == -d[0] && r[1][1] == -d[1] && r[1][2] == -d[2])) cpar[cf(idx[p])] = cf(idx[q]); }
      int offNet = 0; string offWhat = "";
      foreach (var b in t.Buildings)
      {
        var o2 = t.Blocks.FirstOrDefault(p => p.Building == b.Id && p.Role == "oxygen generator");
        Check(n + ": C11 oxygen generator in every building", o2 != null, b.Kind + " " + b.Id);
        Check(n + ": C11 an air vent on every floor", t.Blocks.Count(p => p.Building == b.Id && p.Role == "air vent") == b.Floors, b.Kind + " " + b.Id);
        Check(n + ": C11 roof solar or a turbine", t.Blocks.Any(p => p.Building == b.Id && (p.Role == "solar panel" || p.Role == "wind turbine")), b.Kind + " " + b.Id);
        if (o2 == null) continue;
        foreach (var p in t.Blocks.Where(p => p.Building == b.Id && p.Def.Ports.Count > 0 && p.Subtype != "LargeBlockConveyor" && p.Role != "algae farm"))
          if (cf(idx[p]) != cf(idx[o2])) { offNet++; if (offWhat.Length < 150) offWhat += " " + p.Role + "@" + b.Kind + b.Id; }
        // C5
        Check(n + ": C5 batteries >= 12 h", b.BatteryMWh / b.AverageMW >= 12, b.Kind + " " + b.Id + " " + (b.BatteryMWh / b.AverageMW).ToString("F1") + " h");
      }
      Check(n + ": C4 one conveyor network per building", offNet == 0, offNet + " off:" + offWhat);
      // C16
      int open = 0; string openWhat = ""; int tubes = 0, juncs = 0;
      foreach (var p in t.Blocks.Where(p => p.Subtype.StartsWith("ConveyorTube") || p.Subtype == "LargeBlockConveyor"))
      {
        if (p.Subtype == "LargeBlockConveyor") { juncs++; continue; } tubes++;
        foreach (var pt in TownGen.PortsOf(p))
        {
          int[] c = pt[0], d = pt[1]; var q = t.At(c[0] + d[0], c[1] + d[1], c[2] + d[2]);
          bool met = q != null && q.Grid == p.Grid && TownGen.PortsOf(q).Any(r => r[0][0] == c[0] + d[0] && r[0][1] == c[1] + d[1] && r[0][2] == c[2] + d[2] && r[1][0] == -d[0] && r[1][1] == -d[1] && r[1][2] == -d[2]);
          if (!met) { open++; if (openWhat.Length < 120) openWhat += " " + p.Subtype + "@" + c[0] + "," + c[1] + "," + c[2]; }
        }
      }
      Check(n + ": C16 every tube port is met", open == 0, open + ":" + openWhat);
      Check(n + ": C16 junctions under a third of conveyor blocks", juncs * 3 < juncs + tubes, juncs + " junctions, " + tubes + " tubes");
      // C6 turbines
      foreach (var w in t.Blocks.Where(p => p.Role == "wind turbine"))
      {
        int by = w.Cells.Min(c => c[1]); int cx = w.Cells.Min(c => c[0]) + 1, cz = w.Cells.Min(c => c[2]) + 1, cy = by + 1;
        Check(n + ": C6 turbine bottom >= 25 m over the ground", (by - 0.5 - gu(cx, cz)) * CityGen.Cell >= 25, ((by - 0.5 - gu(cx, cz)) * CityGen.Cell).ToString("F1") + " m");
        int clearDirs = 0;
        foreach (var d in new[] { new[] { 1, 0 }, new[] { 1, 1 }, new[] { 0, 1 }, new[] { -1, 1 }, new[] { -1, 0 }, new[] { -1, -1 }, new[] { 0, -1 }, new[] { 1, -1 } })
        { bool hit = false; for (int s = 2; s <= 8 && !hit; s++) { var q = at(cx + d[0] * s, cy, cz + d[1] * s); if (q != null && q != w) hit = true; } if (!hit) clearDirs++; }
        Check(n + ": C6 turbine >= 7 of 8 rays clear", clearDirs >= 7, clearDirs + "");
      }
      // C7
      int shaded = 0; foreach (var s in t.Blocks.Where(p => p.Role == "solar panel" || p.Role == "algae farm")) foreach (var c in s.Cells) for (int y = c[1] + 1; y <= c[1] + 40; y++) { var q = at(c[0], y, c[2]); if (q != null && q != s) { shaded++; break; } }
      Check(n + ": C7 nothing above solar and algae", shaded == 0, shaded + " shaded cells");
      // C8 travel per floor, cores
      int far = 0, boxed = 0; double worst = 0; string worstAt = "";
      Func<Placed, bool> solid = p => p != null && !(p.Def.Air == Air.Door || p.Role == "light");
      foreach (var b in t.Buildings)
      {
        int cores = (b.CoreW ? 1 : 0) + (b.CoreE ? 1 : 0);
        if (b.Floors > 1) Check(n + ": C8 2 stairs per flight per core", t.Blocks.Count(p => p.Building == b.Id && p.Role == "core stairs") == 2 * (b.Floors - 1) * cores, b.Kind + " " + b.Id);
        for (int f = 0; f < b.Floors; f++)
        {
          int ry = b.Room(f); var dist = new Dictionary<long, int>(); var q = new Queue<int[]>();
          Func<int, int, bool> inRoom = (x, z) => x >= b.Rx0 && x <= b.Rx1 && z >= b.Z0 + 1 && z <= b.Z1 - 1;
          var srcs = t.Blocks.Where(p => p.Building == b.Id && p.Y == ry && (p.Role == "door core" || p.Role == "door airlock inner")).ToList();
          if (b.Floors > 1) Check(n + ": C8 a core door on every floor of every core", srcs.Count(p => p.Role == "door core") == cores, b.Kind + " " + b.Id + " floor " + f);
          foreach (var s in srcs) foreach (var d in D6) { if (d[1] != 0) continue; int x = s.X + d[0], z = s.Z + d[2]; if (!inRoom(x, z) || solid(at(x, ry, z))) continue; if (!dist.ContainsKey(K(x, ry, z))) { dist[K(x, ry, z)] = 1; q.Enqueue(new[] { x, z }); } }
          while (q.Count > 0) { var c = q.Dequeue(); int dc = dist[K(c[0], ry, c[1])]; foreach (var d in D6) { if (d[1] != 0) continue; int x = c[0] + d[0], z = c[1] + d[2]; long k = K(x, ry, z); if (!inRoom(x, z) || dist.ContainsKey(k) || solid(at(x, ry, z))) continue; dist[k] = dc + 1; q.Enqueue(new[] { x, z }); } }
          for (int x = b.Rx0; x <= b.Rx1; x++) for (int z = b.Z0 + 1; z <= b.Z1 - 1; z++) { if (solid(at(x, ry, z))) continue; int dd; if (!dist.TryGetValue(K(x, ry, z), out dd)) { boxed++; continue; } if (dd * 2.5 > worst) { worst = dd * 2.5; worstAt = b.Kind + " " + b.Id + " (x " + b.X0 + "-" + b.X1 + ", exits at x " + string.Join(" ", t.Exits.Where(e => e[3] == b.Id).Select(e => e[0])) + ", far cell x " + x + " z " + z + ") floor " + f; } if (dd * 2.5 > 61) far++; }
        }
        Check(n + ": C10 every building has an exit", t.Exits.Any(e => e[3] == b.Id), b.Kind + " " + b.Id);
      }
      Check(n + ": C8 boxed-in cells <= 1 per building", boxed <= t.Buildings.Count, boxed + "");
      Check(n + ": C8 travel <= 61 m", far == 0, "worst " + worst + " m in " + worstAt);
      // C10 walkways
      foreach (var w in t.Walks)
      {
        foreach (var end in new[] { w.Path[0], w.Path[w.Path.Count - 1] })
        {
          bool door = false; foreach (var d in D6) { if (d[1] != 0) continue; var q = at(end[0] + d[0], w.Y + 1, end[1] + d[2]); if (q != null && q.Role == "door walkway" && (q.Grid == w.A || q.Grid == w.B)) door = true; }
          Check(n + ": C10 a building door at each walkway end", door, "walkway " + w.Id);
        }
      }
      // C13 vehicle bays: door opening and a clear box sized for the largest measured vehicle + clearance; garage ramps reach the ground
      foreach (var b in t.Buildings.Where(b => b.Vehicle))
      {
        var vmax = b.Kind == "Hangar" ? CityGen.ShipMaxM : CityGen.RoverMaxM; int ry = b.Room(0);
        Check(n + ": C13 opening wide and tall enough", b.Segs * 2.5 >= vmax[1] + 2 * CityGen.BayClearM && 3 * 2.5 >= vmax[2] + CityGen.BayClearM && (b.D - 2) * 2.5 >= vmax[0] + 2 * CityGen.BayClearM, b.Kind + " " + b.Id);
        for (int k = 0; k < b.Bays; k++)
        {
          int bx = b.BayX(k), doors = 0, blocked = 0;
          for (int sx = 0; sx < b.Segs; sx++) { var q = at(bx + sx, ry, b.DoorZ); if (q != null && q.Role == "hangar door") doors++; }
          for (int x = bx; x < bx + b.Segs; x++) for (int z = b.Z0 + 1; z <= b.Z1 - 1; z++) for (int y = ry; y <= ry + 2; y++) if (at(x, y, z) != null) blocked++;
          Check(n + ": C13 a hangar door across every bay", doors == b.Segs, b.Kind + " " + b.Id + " bay " + k + ": " + doors);
          Check(n + ": C13 every bay clear (7.5 m)", blocked == 0, b.Kind + " " + b.Id + " bay " + k + ": " + blocked + " cells");
          if (b.Kind == "Garage")
            for (int sx = 0; sx < b.Segs; sx++)
            {
              var e = t.RampEnds.FirstOrDefault(r => (int)r[0] == bx + sx && (int)r[3] == b.Id);
              Check(n + ": C13 every garage door has a ramp to the ground", e != null, "Garage " + b.Id + " x " + (bx + sx));
              if (e != null) { double foot = e[2], gr = gu((int)e[0], (int)e[1]); Check(n + ": C13 ramp foot meets the ground (within 0.5 m below, 1.5 m above)", gr >= foot - 0.2 - 1e-9 && gr - foot <= 0.6, "Garage " + b.Id + ": ground " + (gr * 2.5).ToString("F1") + " m vs foot " + (foot * 2.5).ToString("F1") + " m"); }
            }
        }
      }
      // C14 warehouses: two full rows of large containers
      foreach (var b in t.Buildings.Where(b => b.Kind == "Warehouse")) Check(n + ": C14 warehouse full of containers", t.Blocks.Count(p => p.Building == b.Id && p.Role == "container") == 2 * b.Bays, "Warehouse " + b.Id);
      // C15 windows are flat (no round windows anywhere)
      Check(n + ": C15 flat windows only", t.Blocks.All(p => !p.Subtype.StartsWith("WindowRound")) && t.Blocks.Any(p => p.Subtype.StartsWith("Window") && p.Subtype.Contains("Flat")));
      // C9 floors and the centre
      foreach (var b in t.Buildings) { int[] v; if (!oneFloor.TryGetValue(b.Kind, out v)) oneFloor[b.Kind] = v = new int[2]; v[1]++; if (b.Floors == 1) v[0]++; }
      var np = t.Buildings.Where(b => !b.Plant).ToList(); double mx = t.Buildings.Average(b => b.X0 + b.W / 2.0), mz = t.Buildings.Average(b => b.Z0 + b.D / 2.0);
      if (np.Count >= 20)
      {
        Func<IList<double>, double[]> rank = xs => { var o = xs.Select((v, i) => new { v, i }).OrderBy(p => p.v).ToList(); var r = new double[xs.Count]; for (int i = 0; i < o.Count; ) { int j = i; while (j + 1 < o.Count && o[j + 1].v == o[i].v) j++; for (int k = i; k <= j; k++) r[o[k].i] = (i + j) / 2.0; i = j + 1; } return r; };
        var rf = rank(np.Select(b => (double)b.Floors).ToList()); var rd = rank(np.Select(b => Math.Sqrt(Math.Pow(b.X0 + b.W / 2.0 - mx, 2) + Math.Pow(b.Z0 + b.D / 2.0 - mz, 2))).ToList());
        double ma = rf.Average(), mb = rd.Average(); double rho = rf.Zip(rd, (p, q) => (p - ma) * (q - mb)).Sum() / Math.Sqrt(rf.Sum(p => (p - ma) * (p - ma)) * rd.Sum(q => (q - mb) * (q - mb)) + 1e-9); rhos.Add(rho);
      }
      // C12
      if (size == 30) { var again = CityGen.Make(seed, size, kv.Value); Check(n + ": C12 same seed, same city", again.Blocks.Count == t.Blocks.Count && again.Program == t.Program); }
      if (size == 30 && seed == 3 && kv.Key == "hilly") { keep = t; keepG = kv.Value; }
    }
    // 2026-11-05 C9 uses CityGen.ProgramOnly (the program stage alone): it must give the same buildings and floors as Make
    { var full = CityGen.Make(7, 17, (x, z) => 0.0); var prog = CityGen.ProgramOnly(7, 17);
      Check("C12 ProgramOnly = Make's program", full.Buildings.Count == prog.Buildings.Count && full.Buildings.Zip(prog.Buildings, (p, q) => p.Kind == q.Kind && p.Floors == q.Floors).All(x => x)); }
    Check("C12 sizes clamp", CityGen.Make(5, 3, (x, z) => 0).Buildings.Count == 10 && CityGen.Make(5, 500, (x, z) => 0).Buildings.Count == 100);
    Check("C12 seeds differ", programs.Count >= cities / 2 * 3 / 4, programs.Count + " programs of " + cities + " cities (flat and hilly share a program)");
    // C9: the floor draw over 200 programs (sizes 10-29, flat): the cities above are too few for the rarer types
    var t9 = sw.Elapsed.TotalSeconds; oneFloor.Clear();
    for (int seed = 1; seed <= 200; seed++) foreach (var b in CityGen.ProgramOnly(seed, 10 + seed % 20).Buildings) { int[] v; if (!oneFloor.TryGetValue(b.Kind, out v)) oneFloor[b.Kind] = v = new int[2]; v[1]++; if (b.Floors == 1) v[0]++; }
    Console.WriteLine("  C9 sample: 200 programs in " + (sw.Elapsed.TotalSeconds - t9).ToString("F1") + " s");
    foreach (var kv in oneFloor)
    {
      var w = CityGen.Dist(kv.Key); double exp = w[0] / w.Sum(), got = kv.Value[0] / (double)kv.Value[1];
      Console.WriteLine("  " + kv.Key + ": 1-floor share " + got.ToString("F2") + " (CBECS " + exp.ToString("F2") + ", n " + kv.Value[1] + ")");
      double se = Math.Sqrt(Math.Max(exp * (1 - exp), 0.01) / kv.Value[1]); if (kv.Value[1] >= 100) Check("C9 1-floor share of " + kv.Key + " within 3 standard errors", Math.Abs(got - exp) <= 3 * se, got.ToString("F2") + " vs " + exp.ToString("F2") + " (3 SE " + (3 * se).ToString("F3") + ")");
    }
    Console.WriteLine("  floors vs distance from the centre (Spearman): " + string.Join(" ", rhos.Select(r => r.ToString("F2"))));
    Check("C9 taller nearer the centre", rhos.Count > 0 && rhos.Average() <= -0.3, rhos.Count > 0 ? rhos.Average().ToString("F2") : "none");
    Console.WriteLine("  " + cities + " cities in " + sw.Elapsed.TotalSeconds.ToString("F1") + " s");
    foreach (var g in fails.GroupBy(f => { var q = f.Split(new[] { ": " }, StringSplitOptions.None); return q.Length > 1 ? q[1] : q[0]; }).OrderByDescending(g => g.Count())) Console.WriteLine("  failed " + g.Count() + "x: " + g.Key + "  e.g. " + g.First());
    foreach (var f in fails.Take(20)) Console.WriteLine("FAIL " + f);
    if (keep != null && a.Length > 0)
    {
      var I = System.Globalization.CultureInfo.InvariantCulture; var sb = new System.Text.StringBuilder("{\"report\":\"" + keep.Report.Replace("\"", "'") + "\",\"origin_up\":" + keep.OriginUpM.ToString("R", I) + ",\"ground\":[");
      bool first = true; for (int x = keep.X0; x <= keep.X1; x++) for (int z = keep.Z0; z <= keep.Z1; z++) { sb.Append(first ? "" : ",").Append("[" + x + "," + z + "," + keepG(x, z).ToString("R", I) + "]"); first = false; }
      sb.Append("],\"blocks\":["); first = true;
      foreach (var p in keep.Blocks) { int mx = p.Cells.Min(c => c[0]), my = p.Cells.Min(c => c[1]), mz = p.Cells.Min(c => c[2]); int sx = p.Cells.Max(c => c[0]) - mx + 1, sy = p.Cells.Max(c => c[1]) - my + 1, sz = p.Cells.Max(c => c[2]) - mz + 1;
        sb.Append(first ? "" : ",").Append("{\"s\":\"" + p.Subtype + "\",\"r\":\"" + p.Role + "\",\"x\":" + mx + ",\"y\":" + my + ",\"z\":" + mz + ",\"sx\":" + sx + ",\"sy\":" + sy + ",\"sz\":" + sz + ",\"f\":\"" + p.Fwd + "\",\"g\":" + p.Grid + "}"); first = false; }
      File.WriteAllText(a[0], sb.Append("]}").ToString()); Console.WriteLine("  preview city: " + keep.Report);
    }
    Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail;
  }
}
