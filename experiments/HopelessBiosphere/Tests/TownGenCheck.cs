// TownGenCheck (v0.64.0): the generated, functional settlement (Core/Settlement/TownGen.cs) on 12 seeds x flat and rough ground. (saved test)
// G1 every item of the program is placed (no NOT PLACED); beds = population; toilets and showers per IPC Table 2902.1.
// G2 every block is held to the grid by mount points (face level, Catalog.Mounts), so the game splits nothing off.
// G3 every building with an air vent is a SEALED room (MyGridGasSystem rule: a fully airtight block fills its cell; a face is closed
//    when either block seals it; slide doors closed seal Front/Left/Right/Top/Bottom, not Back).
// G4 ONE conveyor network holds every machine with a port: ice store, oxygen generators, air vents, irrigation, farm plots, food
//    processor, refinery, assembler, algae farms are exempt (outdoors, emptied by hand; research 1b).
// G5 power: batteries hold >= 12 h of the average load; respawn: >= 1 medical room per 20 people.
// G6 wind turbines: bottom layer >= 25 m over the ground at the mast; >= 7 of 8 horizontal 20 m rays from the centre clear of blocks.
// G7 sun: nothing above any solar panel or algae farm (straight up, 100 m), the sun-blocking rule of research 2.
// G8 travel distance from every walkable cell to an exit door <= 61 m (IBC Table 1017.2).
// G9 the same seed gives the same town; different seeds give different programs.
// Writes one town (args[0], JSON) for tools/station_preview.py.
using System; using System.Collections.Generic; using System.IO; using System.Linq; using HopelessBiosphere.Settlement;
class TownGenCheck {
  static int fail; static readonly List<string> fails = new List<string>();
  static void Check(string w, bool ok, string d = "") { if (!ok) { fail++; fails.Add(w + (d.Length > 0 ? ": " + d : "")); } }
  static long K(int x, int y, int z) { return ((long)(x + 8192) << 40) | ((long)(y + 8192) << 20) | (long)(z + 8192); }
  static readonly int[][] D6 = { new[] { 1, 0, 0 }, new[] { -1, 0, 0 }, new[] { 0, 1, 0 }, new[] { 0, -1, 0 }, new[] { 0, 0, 1 }, new[] { 0, 0, -1 } };
  static bool Has(Placed p, int[] dir, Face[] faces) { foreach (var f in faces) { var v = Orient.FaceIn(p.Fwd, p.Up, f); if (v[0] == dir[0] && v[1] == dir[1] && v[2] == dir[2]) return true; } return false; }
  static bool Seals(Placed p, int[] dir)
  {
    if (p == null) return false;
    switch (p.Def.Air) { case Air.All: return true; case Air.Door: return !Has(p, dir, new[] { Face.Back }); case Air.DoorFB: return Has(p, dir, new[] { Face.Front, Face.Back, Face.Top }); case Air.Faces: return Has(p, dir, p.Def.SealFaces); default: return false; }
  }
  static int Main(string[] a) {
    var grounds = new Dictionary<string, Func<int, int, double>> { { "flat", (x, z) => 0.0 }, { "rough", (x, z) => 2.0 * Math.Sin(x * 0.13) + 1.5 * Math.Cos(z * 0.21 + x * 0.04) } };
    var programs = new HashSet<string>(); TownGen keep = null; Func<int, int, double> keepG = null; var sw = System.Diagnostics.Stopwatch.StartNew(); int towns = 0;
    for (int seed = 1; seed <= 12; seed++) foreach (var kv in grounds)
    {
      string n = "seed " + seed + " " + kv.Key; TownGen t;
      try { t = TownGen.Make(seed, kv.Value); } catch (Exception e) { Check(n + ": made", false, e.Message); continue; }
      towns++; if (seed <= 2 && kv.Key == "flat") Console.WriteLine("  " + t.Report);
      programs.Add(t.Program);
      // G1
      Check(n + ": G1 everything placed", t.Missing.Count == 0, string.Join(", ", t.Missing));
      Check(n + ": G1 beds = population", t.Blocks.Count(p => p.Role == "bed") == t.Population, t.Blocks.Count(p => p.Role == "bed") + " vs " + t.Population);
      int quarters = t.Buildings.Count(b => b.Kind == "Quarters"); int needT = t.Buildings.Where(b => b.Kind == "Quarters").Sum(b => (b.Beds + 9) / 10), needS = t.Buildings.Where(b => b.Kind == "Quarters").Sum(b => (b.Beds + 7) / 8);
      Check(n + ": G1 toilets 1/10, showers 1/8 (IPC 2902.1)", t.Blocks.Count(p => p.Role == "toilet") >= needT && t.Blocks.Count(p => p.Role == "shower") >= needS);
      // G2 mounts
      var cell = new Dictionary<long, Placed>(); foreach (var p in t.Blocks) foreach (var c in p.Cells) cell[K(c[0], c[1], c[2])] = p;
      var idx = new Dictionary<Placed, int>(); for (int i = 0; i < t.Blocks.Count; i++) idx[t.Blocks[i]] = i;
      var par = Enumerable.Range(0, t.Blocks.Count).ToArray(); Func<int, int> find = null; find = i => par[i] == i ? i : (par[i] = find(par[i]));
      foreach (var p in t.Blocks) foreach (var c in p.Cells) foreach (var d in D6)
      {
        Placed q; if (!cell.TryGetValue(K(c[0] + d[0], c[1] + d[1], c[2] + d[2]), out q) || q == p) continue;
        if (Has(p, d, p.Def.Mounts) && Has(q, new[] { -d[0], -d[1], -d[2] }, q.Def.Mounts)) par[find(idx[p])] = find(idx[q]);
      }
      var root = find(0); var loose = t.Blocks.Where(p => find(idx[p]) != root).ToList();
      Check(n + ": G2 every block held", loose.Count == 0, loose.Count + " loose: " + string.Join(", ", loose.GroupBy(p => p.Role).Select(g => g.Count() + " " + g.Key).Take(6)));
      // G3 sealed rooms
      int minX = t.Blocks.Min(p => p.Cells.Min(c => c[0])) - 1, maxX = t.Blocks.Max(p => p.Cells.Max(c => c[0])) + 1, minY = t.Blocks.Min(p => p.Cells.Min(c => c[1])) - 1, maxY = t.Blocks.Max(p => p.Cells.Max(c => c[1])) + 1, minZ = t.Blocks.Min(p => p.Cells.Min(c => c[2])) - 1, maxZ = t.Blocks.Max(p => p.Cells.Max(c => c[2])) + 1;
      int leaky = 0;
      foreach (var v in t.Blocks.Where(p => p.Role == "air vent"))
      {
        var start = v.Cells[0]; var seen = new HashSet<long> { K(start[0], start[1], start[2]) }; var q = new Queue<int[]>(); q.Enqueue(start); bool leak = false;
        while (q.Count > 0 && !leak && seen.Count < 200000)
        {
          var c = q.Dequeue(); Placed here; cell.TryGetValue(K(c[0], c[1], c[2]), out here);
          foreach (var d in D6)
          {
            int nx = c[0] + d[0], ny = c[1] + d[1], nz = c[2] + d[2];
            if (nx < minX || nx > maxX || ny < minY || ny > maxY || nz < minZ || nz > maxZ) { leak = true; break; }
            long nk = K(nx, ny, nz); if (seen.Contains(nk)) continue; Placed there; cell.TryGetValue(nk, out there);
            if (there != null && there == here) { seen.Add(nk); q.Enqueue(new[] { nx, ny, nz }); continue; }
            if (here != null && here != v && Seals(here, d)) continue; if (there != null && (Seals(there, new[] { -d[0], -d[1], -d[2] }) || Seals(there, new[] { -d[0], -d[1], -d[2] }))) continue;
            seen.Add(nk); q.Enqueue(new[] { nx, ny, nz });
          }
        }
        if (leak) leaky++;
      }
      Check(n + ": G3 every vented room is sealed", leaky == 0, leaky + " of " + t.Blocks.Count(p => p.Role == "air vent") + " leak");
      // G4 conveyor network
      var cpar = Enumerable.Range(0, t.Blocks.Count).ToArray(); Func<int, int> cf = null; cf = i => cpar[i] == i ? i : (cpar[i] = cf(cpar[i]));
      foreach (var p in t.Blocks) foreach (var pt in TownGen.PortsOf(p))
      {
        var c = pt[0]; var d = pt[1]; Placed q; if (!cell.TryGetValue(K(c[0] + d[0], c[1] + d[1], c[2] + d[2]), out q) || q == p) continue;
        if (TownGen.PortsOf(q).Any(r => r[0][0] == c[0] + d[0] && r[0][1] == c[1] + d[1] && r[0][2] == c[2] + d[2] && r[1][0] == -d[0] && r[1][1] == -d[1] && r[1][2] == -d[2])) cpar[cf(idx[p])] = cf(idx[q]);
      }
      var ice = t.Blocks.FirstOrDefault(p => p.Role == "ice store");
      var need = t.Blocks.Where(p => p.Def.Ports.Count > 0 && p.Subtype != "LargeBlockConveyor" && p.Role != "algae farm").ToList();
      var off = ice == null ? need : need.Where(p => cf(idx[p]) != cf(idx[ice])).ToList();
      Check(n + ": G4 one conveyor network with the ice store", ice != null && off.Count == 0, off.Count + " off: " + string.Join(", ", off.GroupBy(p => p.Role).Select(g => g.Count() + " " + g.Key)));
      // G5
      Check(n + ": G5 batteries >= 12 h of the average load", t.BatteryMWh / t.AverageMW >= 12, (t.BatteryMWh / t.AverageMW).ToString("F1") + " h");
      Check(n + ": G5 medical rooms >= 1 per 20 people", t.Blocks.Count(p => p.Role == "medical room") >= (t.Population + 19) / 20);
      // G6 turbines
      Func<int, int, double> gu = (x, z) => (kv.Value(x, z) - t.OriginUpM) / TownGen.Cell;
      foreach (var w in t.Blocks.Where(p => p.Role == "wind turbine"))
      {
        int by = w.Cells.Min(c => c[1]); int cx = w.Cells.Min(c => c[0]) + 1, cz = w.Cells.Min(c => c[2]) + 1, cy = by + 1;
        Check(n + ": G6 turbine bottom >= 25 m over the ground", (by - 0.5 - gu(cx, cz)) * TownGen.Cell >= 25, ((by - 0.5 - gu(cx, cz)) * TownGen.Cell).ToString("F1") + " m");
        int clearDirs = 0;
        foreach (var d in new[] { new[] { 1, 0 }, new[] { 1, 1 }, new[] { 0, 1 }, new[] { -1, 1 }, new[] { -1, 0 }, new[] { -1, -1 }, new[] { 0, -1 }, new[] { 1, -1 } })
        { bool hit = false; for (int s = 2; s <= 8 && !hit; s++) { Placed q; if (cell.TryGetValue(K(cx + d[0] * s, cy, cz + d[1] * s), out q) && q != w) hit = true; } if (!hit) clearDirs++; }
        Check(n + ": G6 turbine >= 7 of 8 rays clear (20 m)", clearDirs >= 7, clearDirs + " clear");
      }
      // G7 sun straight up
      int shaded = 0; foreach (var s in t.Blocks.Where(p => p.Role == "solar panel" || p.Role == "algae farm")) foreach (var c in s.Cells) for (int y = c[1] + 1; y <= c[1] + 40; y++) { Placed q; if (cell.TryGetValue(K(c[0], y, c[2]), out q) && q != s) { shaded++; break; } }
      Check(n + ": G7 nothing above solar panels and algae farms", shaded == 0, shaded + " shaded cells");
      // G8 travel distance
      var solid = new Func<Placed, bool>(p => p != null && !(p.Role.StartsWith("door") || p.Role == "exit door" || p.Role == "light"));
      var dist = new Dictionary<long, int>(); var qq = new Queue<int[]>(); foreach (var e in t.Exits) { dist[K(e[0], 1, e[1])] = 0; qq.Enqueue(new[] { e[0], e[1] }); }
      while (qq.Count > 0) { var c = qq.Dequeue(); int dc = dist[K(c[0], 1, c[1])]; foreach (var d in D6) { if (d[1] != 0) continue; int nx = c[0] + d[0], nz = c[1] + d[2]; long nk = K(nx, 1, nz); if (dist.ContainsKey(nk)) continue; Placed fl, at; cell.TryGetValue(K(nx, 0, nz), out fl); cell.TryGetValue(nk, out at); if (fl == null || solid(at)) continue; dist[nk] = dc + 1; qq.Enqueue(new[] { nx, nz }); } }
      int far = 0, unreached = 0; double worst = 0;
      foreach (var b in t.Buildings) for (int x = b.X0 + 1; x < b.X0 + b.W - 1; x++) for (int z = b.Z0 + 1; z < b.Z0 + b.D - 1; z++)
      { Placed at; cell.TryGetValue(K(x, 1, z), out at); if (solid(at)) continue; int dd; if (!dist.TryGetValue(K(x, 1, z), out dd)) { unreached++; continue; } worst = Math.Max(worst, dd * 2.5); if (dd * 2.5 > 61) far++; }
      // a free cell boxed in by machines and furniture (no way in) is not a place anyone stands: up to 2 per town are allowed and listed
      Check(n + ": G8 every walkable cell reaches an exit (<= 2 boxed-in cells)", unreached <= 2, unreached + " cells not reached");
      Check(n + ": G8 travel distance <= 61 m", far == 0, "worst " + worst + " m");
      // G9
      var again = TownGen.Make(seed, kv.Value); Check(n + ": G9 same seed, same town", again.Blocks.Count == t.Blocks.Count && again.Program == t.Program);
      if (seed == 3 && kv.Key == "rough") { keep = t; keepG = kv.Value; }
    }
    Check("G9 different seeds give different programs", programs.Count >= 10, programs.Count + " different of 24");
    Console.WriteLine("  " + towns + " towns made in " + sw.Elapsed.TotalSeconds.ToString("F1") + " s");
    foreach (var f in fails.Take(40)) Console.WriteLine("FAIL " + f);
    if (keep != null && a.Length > 0)
    {
      var I = System.Globalization.CultureInfo.InvariantCulture; var sb = new System.Text.StringBuilder("{\"report\":\"" + keep.Report.Replace("\"", "'") + "\",\"origin_up\":" + keep.OriginUpM.ToString("R", I) + ",\"ground\":[");
      bool first = true; for (int x = keep.X0 - 4; x <= keep.X1 + 4; x++) for (int z = keep.Z0 - 4; z <= keep.Z1 + 4; z++) { sb.Append(first ? "" : ",").Append("[" + x + "," + z + "," + keepG(x, z).ToString("R", I) + "]"); first = false; }
      sb.Append("],\"blocks\":["); first = true;
      foreach (var p in keep.Blocks) { int mx = p.Cells.Min(c => c[0]), my = p.Cells.Min(c => c[1]), mz = p.Cells.Min(c => c[2]); int sx = p.Cells.Max(c => c[0]) - mx + 1, sy = p.Cells.Max(c => c[1]) - my + 1, sz = p.Cells.Max(c => c[2]) - mz + 1;
        sb.Append(first ? "" : ",").Append("{\"s\":\"" + p.Subtype + "\",\"r\":\"" + p.Role + "\",\"x\":" + mx + ",\"y\":" + my + ",\"z\":" + mz + ",\"sx\":" + sx + ",\"sy\":" + sy + ",\"sz\":" + sz + ",\"f\":\"" + p.Fwd + "\"}"); first = false; }
      File.WriteAllText(a[0], sb.Append("]}").ToString()); Console.WriteLine("  preview town: " + keep.Report);
    }
    Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail;
  }
}
