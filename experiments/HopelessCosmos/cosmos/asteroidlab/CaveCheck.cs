// CaveCheck.cs (2026-11-09): the Cosmos planet's caves (CosmosCaves.cs) measured from the real code, against published cave numbers.
// usage: AsteroidLab.exe x --caves <seed> [out dir]
// Overlord 2026-11-09: "the caves are also coming out very short dont contain rooms ... small caves are ok for some of them, but I would like
// there to be a chance for some of them to be massive and allow for a small grid ship to be flown through with rooms sometimes big enough to
// build a large battleship inside".
// Reports: per cave system (tree) its passage length and its largest passage; the passage size spread; rooms (chambers); the rivers that
// cross onto the karst (where the world's big river caves are: Skocjan/Reka, Son Doong, Deer Cave); then the checks:
//   C1 lengths: the systems' lengths follow a power-law tail, D from the median to p90 within 0.7-1.6 (Slovenia D ~1.07)
//   C2 small caves stay: the median system is under 2 km
//   C3 ship-sized: at least one system has a connected route from a mouth with clear width and height >= SHIP_M all the way to a room
//   C4 rooms: rooms exist, none larger than the largest measured (Miao Room 824 x 336 x 177 m; La Verna 199 m high; showcaves.com table)
//   C5 roofs: every room and big passage keeps rock over it (roof >= its span x ROOF_PER_SPAN)
//   C6 the game's voxels: a sample of room centres reads open (content < 128) from the real voxel code
using System; using System.Collections.Generic; using System.IO; using System.Linq; using VRageMath;

static class CaveCheck
{
    public static int Run(int seed, string outDir)
    {
        int fails = 0; Action<bool, string> ok = (c, s) => { Console.WriteLine((c ? "ok   " : "FAIL ") + s); if (!c) fails++; };
        var sw = System.Diagnostics.Stopwatch.StartNew(); var P = CosmosPlanet.Make(120, seed); var cv = P.Caves;
        Console.WriteLine("planet seed " + seed + " made in " + sw.ElapsedMilliseconds + " ms, R " + P.R + "; caves planned in " + (P.TCaves - P.TRivers) + " ms");
        var lines = new List<string>();
        Action<string> say = s => { Console.WriteLine(s); lines.Add(s); };
        // per tree
        var byTree = cv.List.Where(q => q.Tree >= 0).GroupBy(q => q.Tree).Select(g => new { T = g.Key, Km = g.Sum(q => (q.B - q.A).Length()) / 1000, MaxR = g.Max(q => Math.Max(q.Ra, q.Rb)), N = g.Count(), River = g.Any(q => q.River) }).OrderByDescending(t => t.Km).ToList();
        var km = byTree.Select(t => t.Km).OrderBy(x => x).ToList();
        Func<List<double>, double, double> pct = (l, p) => l.Count == 0 ? 0 : l[Math.Min(l.Count - 1, (int)(p * l.Count))];
        say("SYSTEMS " + byTree.Count + ": length km p10 " + pct(km, 0.1).ToString("0.00") + ", median " + pct(km, 0.5).ToString("0.00") + ", p90 " + pct(km, 0.9).ToString("0.00") + ", longest " + (km.Count > 0 ? km.Last() : 0).ToString("0.00") + "; total " + cv.PassageKm.ToString("0.0") + " km");
        say("  longest 10: " + string.Join(", ", byTree.Take(10).Select(t => t.Km.ToString("0.0") + " km (max r " + t.MaxR.ToString("0") + " m" + (t.River ? ", river" : "") + ")")));
        // size spread: passage width (tube 2.5 r) by length
        var widths = cv.List.Where(q => q.K == CosmosCaves.Kind.Tube || q.K == CosmosCaves.Kind.Lava || q.K == CosmosCaves.Kind.River).Select(q => new { W = 2.5 * 0.5 * (q.Ra + q.Rb), L = (q.B - q.A).Length() }).ToList();
        double totL = widths.Sum(w => w.L);
        foreach (var lim in new[] { 5, 10, 20, 40, 80, 150 }) say("  passage length with width >= " + lim + " m: " + (widths.Where(w => w.W >= lim).Sum(w => w.L) / 1000).ToString("0.0") + " km (" + (100 * widths.Where(w => w.W >= lim).Sum(w => w.L) / Math.Max(1, totL)).ToString("0.0") + "%)");
        // rivers onto karst
        say("RIVERS onto karst (allogenic sinks): " + cv.RiverSinks + "; river-cave passages " + cv.List.Count(q => q.K == CosmosCaves.Kind.River) + ", " + (cv.List.Where(q => q.K == CosmosCaves.Kind.River).Sum(q => (q.B - q.A).Length()) / 1000).ToString("0.0") + " km; mean discharge there " + string.Join(", ", cv.RiverSinkQ.OrderByDescending(x => x).Take(8).Select(x => x.ToString("0.0") + " m3/s")));
        // rooms
        say("ROOMS " + cv.Rooms.Count + ": " + string.Join("; ", cv.Rooms.OrderByDescending(r => r.L * r.W * r.H).Take(10).Select(r => r.L.ToString("0") + " x " + r.W.ToString("0") + " x " + r.H.ToString("0") + " m (roof " + r.Roof.ToString("0") + " m)")));
        // C1, C2
        // C1: the tail of the system lengths as a power law N(> L) ~ L^-D, D from the median to the 90th percentile (Slovenia's caves: D ~1.07,
        // "Fractal Analysis of the Distribution of Cave Lengths in Slovenia", Acta Carsologica); GAME CHOICE tolerance 0.7-1.6
        double Dm = km.Count < 10 ? 0 : Math.Log(0.5 / 0.1) / Math.Log(pct(km, 0.9) / pct(km, 0.5));
        ok(Dm >= 0.7 && Dm <= 1.6, "C1 lengths: power-law tail D = " + Dm.ToString("0.00") + " (Slovenia ~1.07; 0.7-1.6)");
        ok(pct(km, 0.5) < 2, "C2 small caves stay: median system " + pct(km, 0.5).ToString("0.00") + " km (< 2)");
        // C3 ship route: from any mouth passage, through passages with clear width and height >= SHIP_M, to a room
        // the clear size, measured, of every passage that could be big enough (nominal width >= 0.8 x SHIP_M); shafts by their diameter
        Func<CosmosCaves.Passage, double> nominal = q => q.K == CosmosCaves.Kind.River || q.K == CosmosCaves.Kind.Room ? 2 * Math.Max(q.Ra, q.Rb) : q.K == CosmosCaves.Kind.Shaft || q.K == CosmosCaves.Kind.Skylight ? 2 * Math.Min(q.Ra, q.Rb) : 2.5 * Math.Max(q.Ra, q.Rb);
        var clear = new Dictionary<CosmosCaves.Passage, double>();
        foreach (var q in cv.List) if (q.K != CosmosCaves.Kind.Room && nominal(q) >= 0.8 * CosmosCaves.SHIP_M) clear[q] = q.K == CosmosCaves.Kind.Shaft || q.K == CosmosCaves.Kind.Skylight ? 2 * Math.Min(q.Ra, q.Rb) - 0.7 : Clear(P, cv, q);
        var big = clear.Where(kv => kv.Value >= CosmosCaves.SHIP_M).Select(kv => kv.Key).ToList();
        foreach (var kind in new[] { CosmosCaves.Kind.River, CosmosCaves.Kind.Tube })
        {
            var cl = clear.Where(kv => kv.Key.K == kind).Select(kv => kv.Value).OrderBy(x => x).ToList();
            say("  measured clear size, " + kind + " passages nominally >= " + (0.8 * CosmosCaves.SHIP_M) + " m wide (" + cl.Count + "): median " + pct(cl, 0.5).ToString("0") + ", p90 " + pct(cl, 0.9).ToString("0") + ", max " + (cl.Count > 0 ? cl.Last() : 0).ToString("0") + " m");
        }
        // ROUTE: a graph of passage ends (2 m buckets), every passage an edge with its clear size (measured above; smaller ones 0.44 x nominal,
        // the tube's measured ratio); the widest path (the biggest smallest clear) from any end whose passage reaches the open sky (its top over
        // the ground there) to each end; a room's route is the best of the ends inside its floor
        Func<Vector3D, long> key = v => (((long)Math.Floor(v.X / 2) & 0x1FFFFF) << 42) | (((long)Math.Floor(v.Y / 2) & 0x1FFFFF) << 21) | ((long)Math.Floor(v.Z / 2) & 0x1FFFFF);
        Func<Vector3D, double> gnd = v => { double w; int k; return P.Surface(Vector3D.Normalize(v), 1, out w, out k); };
        var adj = new Dictionary<long, List<KeyValuePair<long, double>>>(); var pos = new Dictionary<long, Vector3D>(); var best = new Dictionary<long, double>();
        int entrances = 0;
        foreach (var q in cv.List)
        {
            if (q.K == CosmosCaves.Kind.Room) continue; double cq; if (!clear.TryGetValue(q, out cq)) cq = 0.44 * nominal(q);
            long ka = key(q.A), kb = key(q.B); pos[ka] = q.A; pos[kb] = q.B;
            List<KeyValuePair<long, double>> l; if (!adj.TryGetValue(ka, out l)) adj[ka] = l = new List<KeyValuePair<long, double>>(); l.Add(new KeyValuePair<long, double>(kb, cq));
            if (!adj.TryGetValue(kb, out l)) adj[kb] = l = new List<KeyValuePair<long, double>>(); l.Add(new KeyValuePair<long, double>(ka, cq));
            double top = q.K == CosmosCaves.Kind.River ? q.H : q.K == CosmosCaves.Kind.Shaft || q.K == CosmosCaves.Kind.Skylight ? 3 : 0.85 * Math.Max(q.Ra, q.Rb);
            foreach (var e in new[] { q.A, q.B }) if (e.Length() + top > P.R + gnd(e)) { long k = key(e); double o; if (!best.TryGetValue(k, out o) || o < cq) { best[k] = cq; entrances++; } }
        }
        var heap = new SortedSet<Tuple<double, long>>(); foreach (var kv in best) heap.Add(Tuple.Create(-kv.Value, kv.Key));
        while (heap.Count > 0)
        {
            var top = heap.Min; heap.Remove(top); double w0 = -top.Item1; List<KeyValuePair<long, double>> l; if (!adj.TryGetValue(top.Item2, out l)) continue;
            foreach (var e in l) { double w1 = Math.Min(w0, e.Value), o; if (!best.TryGetValue(e.Key, out o) || w1 > o) { if (best.ContainsKey(e.Key)) heap.Remove(Tuple.Create(-o, e.Key)); best[e.Key] = w1; heap.Add(Tuple.Create(-w1, e.Key)); } }
        }
        int routes = 0;
        foreach (var r in cv.Rooms)
        {
            var fl = r.C - r.Up * (0.5 * r.H); double w = 0; foreach (var kv in best) if (Vector3D.Distance(pos[kv.Key], fl) < 0.5 * r.W && kv.Value > w) w = kv.Value;
            r.RouteM = w; r.Route = w >= CosmosCaves.SHIP_M; if (r.Route) routes++;
        }
        say("SHIP (" + CosmosCaves.SHIP_M + " m clear): " + big.Count + " passages, " + (big.Sum(q => (q.B - q.A).Length()) / 1000).ToString("0.0") + " km; open entrances " + entrances + "; rooms reached " + routes + "; each room's widest way in: " + string.Join(", ", cv.Rooms.OrderByDescending(r => r.W).Take(12).Select(r => r.W.ToString("0") + " m wide room: " + r.RouteM.ToString("0") + " m")));
        if (Environment.GetEnvironmentVariable("CAVE_DEBUG") != null)
        {
            var rm = cv.Rooms.OrderByDescending(r => r.W).First(); Console.WriteLine("DEBUG room " + rm.W.ToString("0") + " wide, tree " + rm.Tree);
            foreach (var q in cv.List.Where(q => q.Tree == rm.Tree).Take(60)) { double cq; clear.TryGetValue(q, out cq); Console.WriteLine("  " + q.K + " r " + q.Ra.ToString("0.0") + ".." + q.Rb.ToString("0.0") + " h " + q.H.ToString("0") + " len " + (q.B - q.A).Length().ToString("0") + " clear " + cq.ToString("0.0") + " wet " + q.Wet.ToString("0.00") + (q.Mouth ? " MOUTH" : "") + " A " + (q.A.Length() - P.R).ToString("0") + " gndA " + gnd(q.A).ToString("0") + " B " + (q.B.Length() - P.R).ToString("0") + " gndB " + gnd(q.B).ToString("0")); }
        }
        // GPS lines (the planet's centre: COSMOS_CENTRE=x,y,z, default the plugin's auto spawn -600000,0,0): every room a ship reaches, and the 5 largest
        var cc = (Environment.GetEnvironmentVariable("COSMOS_CENTRE") ?? "-600000,0,0").Split(',').Select(double.Parse).ToArray(); var ctr = new Vector3D(cc[0], cc[1], cc[2]); var ic = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var r in cv.Rooms.Where(r => r.Route).Concat(cv.Rooms.OrderByDescending(r => r.L * r.W * r.H).Take(5)).Distinct())
        { var w = ctr + r.C; say("  GPS:Cave " + r.L.ToString("0") + "x" + r.W.ToString("0") + "x" + r.H.ToString("0") + (r.Route ? " ship" : "") + ":" + w.X.ToString("0.0", ic) + ":" + w.Y.ToString("0.0", ic) + ":" + w.Z.ToString("0.0", ic) + ":  (way in " + r.RouteM.ToString("0") + " m, rock over it " + r.Roof.ToString("0") + " m)"); }
        int battle = cv.Rooms.Count(r => r.L >= 500 && r.W >= 300 && r.H >= 80);
        say("  rooms >= 500 x 300 x 80 m (a large-grid battleship): " + battle);
        ok(routes > 0, "C3 a small-grid ship can fly in from a mouth to a room (" + routes + " rooms)");
        // C4, C5
        bool tooBig = cv.Rooms.Any(r => r.L > 824 + 1 || r.W > 429 + 1 || r.H > 199 + 1);
        ok(cv.Rooms.Count > 0 && !tooBig, "C4 rooms: " + cv.Rooms.Count + ", none past the largest measured (824 x 429 x 199 m)");
        int thin = cv.Rooms.Count(r => r.Roof < Math.Max(CosmosCaves.ROOF_MIN, CosmosCaves.ROOF_PER_SPAN * r.W) - 1);
        ok(thin == 0, "C5 roofs: rooms with less rock over them than span x " + CosmosCaves.ROOF_PER_SPAN + ": " + thin);
        // C6 open in the voxels
        int open = 0, n = 0;
        string landcover = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "biosphere", "Data", "landcover.csv"), defs = Path.Combine(Environment.GetEnvironmentVariable("LAB_GAME_DATA") ?? "/mnt/user-data/uploads/Data", "PlanetGeneratorDefinitions.sbc");
        if (File.Exists(landcover) && File.Exists(defs))
        {
            var M = new PlanetMaterials(File.ReadAllText(landcover), P.ClimateGrid(), File.ReadAllText(defs), P.R, 0, 0, PlanetMaterials.EarthLikeSeaUp);
            double hi = -1e9; foreach (var v in P.H) hi = Math.Max(hi, v); int size = 32; while (size < 2 * (P.R + hi + 200)) size *= 2;
            var V = new CosmosVoxels(P, M, new Vector3D(size / 2.0)); V.Stone = M.Ix("Stone"); V.MakeBounds(); Vx = V;
            var fl = VRage.Voxels.MyStorageDataTypeFlags.Content;
            foreach (var r in cv.Rooms.Take(40))
            {
                n++; var pp = V.C + r.C; var vi = new Vector3I((int)Math.Floor(pp.X), (int)Math.Floor(pp.Y), (int)Math.Floor(pp.Z));
                var d = new VRage.Voxels.MyStorageData(fl); d.Resize(vi, vi); V.Read(d, fl, Vector3I.Zero, 0, vi, vi); if (d.Content(0) < 128) open++;
            }
        }
        else Console.WriteLine("C6 inputs missing (landcover " + File.Exists(landcover) + ", defs " + File.Exists(defs) + ")");
        ok(n == 0 || open == n, "C6 room centres open in the game's voxels: " + open + " of " + n);
        if (outDir != null) { Directory.CreateDirectory(outDir); File.WriteAllLines(Path.Combine(outDir, "cave_report.txt"), lines); }
        // DUMP (CAVE_DUMP=<n>): the n-th largest room reached by the ship (or the largest), read from the REAL voxel code at 1 m in a box
        // turned to the room (x along its long axis, y across, z up), for the Lab's cave renderer (sources/berg/iceberg_cave_render.py)
        var dumpN = Environment.GetEnvironmentVariable("CAVE_DUMP");
        if (dumpN != null && outDir != null && Vx != null)
        {
            var pick = cv.Rooms.OrderByDescending(r => (r.Route ? 1e9 : 0) + r.L * r.W * r.H).Skip(int.Parse(dumpN)).First();
            Dump(P, cv, Vx, pick, Path.Combine(outDir, "room" + dumpN));
        }
        Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAIL"); return fails == 0 ? 0 : 1;
    }
    static CosmosVoxels Vx;
    static void Dump(CosmosPlanet P, CosmosCaves cv, CosmosVoxels V, CosmosCaves.Room r, string path)
    {
        var up = r.Up; var ax = r.Ax; var side = Vector3D.Normalize(Vector3D.Cross(up, ax));
        var floor = r.C - up * (0.5 * r.H); double mx = 0.5 * r.L + 60, my = 0.5 * r.W + 60, z0 = -24, z1 = r.H + 36;
        int nx = (int)(2 * mx), ny = (int)(2 * my), nz = (int)(z1 - z0); var content = new byte[(long)nx * ny * nz]; var mat = new byte[content.Length];
        var fl = VRage.Voxels.MyStorageDataTypeFlags.ContentAndMaterial; var blocks = new Dictionary<long, VRage.Voxels.MyStorageData>();
        Func<int, int, int, VRage.Voxels.MyStorageData> blk = (bx, by, bz) =>
        {
            long k = ((long)(bx & 0x1FFFFF) << 42) | ((long)(by & 0x1FFFFF) << 21) | (long)(bz & 0x1FFFFF); VRage.Voxels.MyStorageData d;
            if (blocks.TryGetValue(k, out d)) return d;
            var mn = new Vector3I(bx * 32, by * 32, bz * 32); var mxi = mn + 31; d = new VRage.Voxels.MyStorageData(fl); d.Resize(mn, mxi); V.Read(d, fl, Vector3I.Zero, 0, mn, mxi); blocks[k] = d; return d;
        };
        Func<int, int, int, int> cAt = (x, y, z) => { var d = blk(x >> 5, y >> 5, z >> 5); var q = new Vector3I(x & 31, y & 31, z & 31); return d.Content(d.ComputeLinear(ref q)); };
        Func<int, int, int, int> mAt = (x, y, z) => { var d = blk(x >> 5, y >> 5, z >> 5); var q = new Vector3I(x & 31, y & 31, z & 31); return d.Material(d.ComputeLinear(ref q)); };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int k = 0; k < nz; k++) for (int j = 0; j < ny; j++) for (int i = 0; i < nx; i++)
        {
            // the voxel's centre in the turned box -> storage voxel coordinates (centres at +0.5): trilinear on content, as the mesher interpolates
            var w = V.C + floor + ax * (i + 0.5 - mx) + side * (j + 0.5 - my) + up * (k + 0.5 + z0) - new Vector3D(0.5);
            int x0 = (int)Math.Floor(w.X), y0 = (int)Math.Floor(w.Y), zz0 = (int)Math.Floor(w.Z); double fx = w.X - x0, fy = w.Y - y0, fz = w.Z - zz0, c = 0;
            for (int dz = 0; dz < 2; dz++) for (int dy = 0; dy < 2; dy++) for (int dx = 0; dx < 2; dx++) c += cAt(x0 + dx, y0 + dy, zz0 + dz) * (dx == 1 ? fx : 1 - fx) * (dy == 1 ? fy : 1 - fy) * (dz == 1 ? fz : 1 - fz);
            long li = ((long)k * ny + j) * nx + i; content[li] = (byte)Math.Round(c); mat[li] = (byte)mAt((int)Math.Round(w.X), (int)Math.Round(w.Y), (int)Math.Round(w.Z));
            if (blocks.Count > 6000) blocks.Clear();
        }
        File.WriteAllBytes(path + ".raw", content); File.WriteAllBytes(path + ".raw.mat", mat);
        File.WriteAllText(path + ".raw.txt", nx + " " + ny + " " + nz + " " + (-1000) + "\n");
        File.WriteAllText(path + ".raw.matnames", string.Join(",", V.M.Names.Select(n => n.StartsWith("(") ? "Stone" : n)));
        File.WriteAllText(path + ".json", "{\"L\":" + r.L.ToString("0") + ",\"W\":" + r.W.ToString("0") + ",\"H\":" + r.H.ToString("0") + ",\"roof\":" + r.Roof.ToString("0") + ",\"route\":" + r.RouteM.ToString("0") + ",\"depth\":" + (P.R + P.H[P.G.CellOf(Vector3D.Normalize(r.C))] - r.C.Length()).ToString("0") + ",\"nx\":" + nx + ",\"ny\":" + ny + ",\"nz\":" + nz + ",\"floorz\":" + (-z0) + "}");
        Console.WriteLine("DUMP " + path + ".raw: " + nx + " x " + ny + " x " + nz + " (room " + r.L.ToString("0") + " x " + r.W.ToString("0") + " x " + r.H.ToString("0") + " m) in " + sw.ElapsedMilliseconds + " ms");
    }
    /// <summary>MEASURED clear size of a passage: the biggest square (side s, bottom 0.5 m over the floor, centred across the passage) that is all
    /// open -- inside a cave (CosmosCaves.Sdf, the code the voxels use) or over the ground -- at a quarter, the middle and three quarters of it.</summary>
    public static double Clear(CosmosPlanet P, CosmosCaves cv, CosmosCaves.Passage q)
    {
        Func<Vector3D, bool> open = x => { if (cv.Sdf(x) < 0) return true; double w; int k; var d = Vector3D.Normalize(x); return x.Length() > P.R + P.Surface(d, 1, out w, out k); };
        double best = double.MaxValue; var ax = q.B - q.A; if (ax.LengthSquared() < 1e-6) return 0;
        foreach (double t in new[] { 0.25, 0.5, 0.75 })
        {
            var m = q.A + ax * t; var up = Vector3D.Normalize(m); var side = Vector3D.Cross(ax, up); if (side.LengthSquared() < 1e-9) return 0; side.Normalize();
            double r = q.Ra + (q.Rb - q.Ra) * t, hh = q.H > 0 ? q.H : 1.7 * r;
            // the floor: down from a third of the way up until rock
            double base0 = q.K == CosmosCaves.Kind.River || q.K == CosmosCaves.Kind.Room ? 0 : -0.55 * 0.85 * r; var f = m + up * (base0 + 0.3 * hh);
            if (!open(f)) { best = 0; break; }
            int n = 0; while (open(f - up * 0.5) && n++ < 4000) f -= up * 0.5;
            // the square may sit anywhere in the section (a ship flies over the floor's rubble and stalagmites, and to one side): bottoms 0.5 m to
            // 12 m over the floor, centres up to a third of the width to either side; 7 x 7 points over its face
            Func<double, double, double, bool> at = (s2, z0, x0) => { for (int j = 0; j <= 6; j++) for (int k = 0; k <= 6; k++) if (!open(f + up * (z0 + j * s2 / 6) + side * (x0 + k * s2 / 6 - s2 / 2))) return false; return true; };
            Func<double, bool> fits = s2 => { foreach (double z0 in new[] { 0.5, 2, 4, 7, 12 }) foreach (double x0 in new[] { 0.0, -r / 3, r / 3 }) if (at(s2, z0, x0)) return true; return false; };
            double lo = 0, hi = 450; for (int it = 0; it < 14; it++) { double mid = 0.5 * (lo + hi); if (fits(mid)) lo = mid; else hi = mid; }
            best = Math.Min(best, lo);
        }
        return best == double.MaxValue ? 0 : best;
    }
}
