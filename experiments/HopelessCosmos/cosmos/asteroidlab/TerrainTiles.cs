// TerrainTiles.cs (2026-11-07). HOPELESS COSMOS: the planet's ground below the 368 m plan, made by the processes (TerrainRefine.Solve) on
// tiles over the whole land, once, when the planet is made -- so every read of the ground, at any time and any LOD, sees the same ground.
//
//   lattice   on each cube face, the plan's own cells: a tile is T x T plan cells (12: ~4.4 km), its grid S x S fine cells a plan cell (12:
//             ~31 m); it holds its square plus a band B (2 plan cells) round it, and is computed with a margin PADC (4 plan cells) more --
//             the fixed edges of the computation never show
//   joins     inside the band, a point takes both tiles, weighted smoothly (smoothstep) across the band; near a cube face's edge, both faces'
//             tiles (each face's tiles run on past its edge), weighted across the band the same way -- no seam
//   per tile  the start: the plan's height (bicubic) + fractal relief to TOP_L x ruggedness; base levels held: the margin's edge, the sea,
//             the plan's rivers (each channel point's fine cell at its bank) and lakes (at their level); TerrainRefine.Solve; the broad level
//             pulled back to the plan's (KEEP_SIGMA) away from the rivers, which keep their own
//   sea       2026-11-09: the sea floor's processes (TerrainRefine.SeaDiffuse: river sediment spread by marine diffusion) run on every tile with
//             ground over -5 wave bases (300 m); a deeper tile keeps the start (the diffusivity there is under 2 % of the shelf's)
// Overlord, 2026-11-07: "We should probably finish planet generation ... mountains that formed as pyramids instead of real detailed faces";
// "process-true" heights chosen; "you can do all of this in code".
using System; using System.Collections.Generic; using System.Threading.Tasks; using VRageMath;

sealed class TerrainTiles
{
    public const int T = 12, S = 12, B = 2, PADC = 4, CORE = (T + 2 * B) * S;
    readonly CosmosPlanet P; readonly int N, NT; readonly int Seed;
    // 2026-11-08 PACKED: a tile is CORE x CORE heights as 16-bit steps over its own range (lo, step = (hi - lo) / 65535: a 2 km range -> 3 cm,
    // below the 1 m voxel), so the whole planet's ~1300 land tiles hold ~95 MB in memory, not 190; the disk cache is the same packed data deflated
    sealed class Packed { public float Lo, Step; public ushort[] H; public byte[] M; }   // M (v9): the fine octaves' weight, 0 on held river ground .. 255
    readonly Packed[] _tiles;                         // [face * NT * NT + tj * NT + ti] (null: the sea's start)
    public long CacheBytes; static Packed Pack(float[] a, byte[] m) { float lo = float.MaxValue, hi = float.MinValue; foreach (var v in a) { if (v < lo) lo = v; if (v > hi) hi = v; } var p = new Packed { Lo = lo, Step = Math.Max(1e-4f, (hi - lo) / 65535f), H = new ushort[a.Length] }; for (int i = 0; i < a.Length; i++) p.H[i] = (ushort)Math.Round((a[i] - lo) / p.Step); p.M = m; return p; }
    public int FromCacheCount, Locked; public bool Imported; public List<int> Rebuilt = new List<int>();
    public int Land, Sea, Skipped; public long BuildMs; public double CellM; public bool FromCache;
    /// <summary>Tests only (AsteroidLab COSMOS_FINE_FOCUS = "x,y,z,metres"): compute just the tiles within that distance of a direction.</summary>
    public static Vector3D Focus = Vector3D.Zero; public static double FocusM;
    /// <summary>2026-11-08: the plugin's tile cache folder (the plugin sets it: HopelessCosmos\tiles); COSMOS_TILECACHE overrides it.</summary>
    public static string CacheDir; public static Action<string> Progress;
    public string Note;

    public TerrainTiles(CosmosPlanet p, int seed)
    {
        P = p; N = p.G.N; NT = (N + T - 1) / T; Seed = seed; _tiles = new Packed[6 * NT * NT];
        CellM = p.R * Math.PI / 2 / N / S;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var todo = new List<int>();
        for (int f = 0; f < 6; f++) for (int tj = 0; tj < NT; tj++) for (int ti = 0; ti < NT; ti++)
        {
            // land in it (its band included)?
            bool land = false;
            for (int y = tj * T - B; y < tj * T + T + B && !land; y++) for (int x = ti * T - B; x < ti * T + T + B && !land; x++)
                if (P.PlanHeight(Dir(f, x + 0.5, y + 0.5)) > (TerrainRefine.SEA_ON ? -5 * TerrainRefine.SEA_WAVEBASE : -20)) land = true;   // 2026-11-09: the shelf too (the sea floor's processes: under 5 wave bases the diffusivity is under 2 %)
            if (land && Focus != Vector3D.Zero && Vector3D.Dot(Dir(f, ti * T + T / 2.0, tj * T + T / 2.0), Focus) < Math.Cos(FocusM / P.R)) { Skipped++; continue; }   // a test's focus: only the tiles near it
            if (land) todo.Add(f * NT * NT + tj * NT + ti); else Sea++;
        }
        Land = todo.Count;
        // 2026-11-08 THE CACHE, ONE FILE A TILE (the Overlord: control, localized edits). COSMOS_TILECACHE (or CacheDir)/tiles-<seed>-v<VERSION>/
        // t<id>.bin: a header with the tile's own key (every process parameter, the plan's fingerprint and the control values of the plan cells
        // that tile reads), then its packed heights and mask, deflated. A tile is rebuilt only when its own key changed -- a rule that changes
        // one region rebuilds the tiles over it, nothing else.
        // rebuilt.txt: the ids rebuilt by the last build (the edge check reads it). The old one-file cache of
        // the same key is split into tile files once.
        string cache = Focus != Vector3D.Zero ? null : Environment.GetEnvironmentVariable("COSMOS_TILECACHE") ?? CacheDir, key = Key();
        string dir = cache != null ? System.IO.Path.Combine(cache, "tiles-" + Seed + "-v" + VERSION) : null;
        var locked = new HashSet<int>(); var tileKey = new Dictionary<int, string>();
        foreach (int id in todo) tileKey[id] = key + ":" + P.Control.Hash(CellsOf(id / (NT * NT), id % NT, (id / NT) % NT)).ToString("x");
        if (dir != null)
        {
            System.IO.Directory.CreateDirectory(dir);
            string old = System.IO.Path.Combine(cache, "tiles-" + key + ".bin");
            if (System.IO.File.Exists(old) && !System.IO.File.Exists(System.IO.Path.Combine(dir, "t" + todo[0] + ".bin")))
            {
                using (var fs = System.IO.File.OpenRead(old)) using (var z = new System.IO.Compression.DeflateStream(fs, System.IO.Compression.CompressionMode.Decompress)) using (var r = new System.IO.BinaryReader(z))
                {
                    int cnt = r.ReadInt32();
                    for (int k = 0; k < cnt; k++) { int id = r.ReadInt32(); var pk = new Packed { Lo = r.ReadSingle(), Step = r.ReadSingle(), H = new ushort[CORE * CORE] }; var b = r.ReadBytes(pk.H.Length * 2); Buffer.BlockCopy(b, 0, pk.H, 0, b.Length); pk.M = r.ReadBytes(CORE * CORE); if (tileKey.ContainsKey(id) && tileKey[id].EndsWith(":0")) WriteTile(dir, id, key + ":0", pk); }
                }
                Imported = true;
            }
        }
        var rebuild = new List<int>();
        foreach (int id in todo)
        {
            Packed pk = dir != null ? ReadTile(dir, id, tileKey[id], locked.Contains(id)) : null;
            if (pk != null) { _tiles[id] = pk; FromCacheCount++; } else rebuild.Add(id);
        }
        {
            int done = 0; long lastMs = 0;
            Parallel.ForEach(rebuild, id =>
            {
                byte[] mk; var hh = Compute(id / (NT * NT), id % NT, (id / NT) % NT, out mk); _tiles[id] = Pack(hh, mk);
                if (dir != null) WriteTile(dir, id, tileKey[id], _tiles[id]);
                int dn = System.Threading.Interlocked.Increment(ref done); long ms = sw.ElapsedMilliseconds;
                if (Progress != null && ms - System.Threading.Interlocked.Read(ref lastMs) > 15000) { System.Threading.Interlocked.Exchange(ref lastMs, ms); Progress("fine terrain tiles: " + dn + " of " + rebuild.Count + " in " + (ms / 1000) + " s"); }
            });
            if (dir != null) System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, "rebuilt.txt"), rebuild.ConvertAll(v => v.ToString()));
        }
        Rebuilt = rebuild; Locked = locked.Count; bool loaded = rebuild.Count == 0;
        if (dir != null) foreach (int id in todo) { var fi = new System.IO.FileInfo(System.IO.Path.Combine(dir, "t" + id + ".bin")); if (fi.Exists) CacheBytes += fi.Length; }
        FromCache = loaded;
        BuildMs = sw.ElapsedMilliseconds;
        Note = (FromCache ? "(from the cache) " : "(" + FromCacheCount + " from the cache, " + Rebuilt.Count + " rebuilt" + (Imported ? ", old cache split into tile files" : "") + ") ") + (Skipped > 0 ? "(focus: " + Skipped + " land tiles skipped) " : "") + Land + " land tiles of " + (T * P.R * Math.PI / 2 / N / 1000).ToString("0.0") + " km at " + CellM.ToString("0") + " m (" + Sea + " sea tiles kept), built in " + BuildMs + " ms" + (CacheBytes > 0 ? "; cache " + (CacheBytes / 1048576.0).ToString("0.0") + " MB" : "") + "; processes: ice " + TerrainRefine.IceCells + " cell-steps, cliffs cut " + TerrainRefine.CliffCells + ", beach cells " + TerrainRefine.BeachCells + ", desert cells " + TerrainRefine.DuneCells + " (" + TerrainRefine.DuneMoves + " sand moves)";
    }

    static Noise3 _strength; static int _strengthSeed = int.MinValue;
    static Noise3 StrengthNoise(int seed) { lock (typeof(TerrainTiles)) { if (_strengthSeed != seed) { _strength = new Noise3(seed * 31 + 977); _strengthSeed = seed; } return _strength; } }
    static void WriteTile(string dir, int id, string key, Packed pk)
    {
        string f = System.IO.Path.Combine(dir, "t" + id + ".bin"), tmp = f + "." + System.Threading.Thread.CurrentThread.ManagedThreadId + ".part";   // whole, then renamed
        using (var fs = System.IO.File.Create(tmp)) using (var z = new System.IO.Compression.DeflateStream(fs, System.IO.Compression.CompressionLevel.Optimal)) using (var w = new System.IO.BinaryWriter(z))
        { w.Write(key); w.Write(pk.Lo); w.Write(pk.Step); var b = new byte[pk.H.Length * 2]; Buffer.BlockCopy(pk.H, 0, b, 0, b.Length); w.Write(b); w.Write(pk.M); }
        if (System.IO.File.Exists(f)) System.IO.File.Delete(f); System.IO.File.Move(tmp, f);
    }
    static Packed ReadTile(string dir, int id, string key, bool locked)
    {
        string f = System.IO.Path.Combine(dir, "t" + id + ".bin"); if (!System.IO.File.Exists(f)) return null;
        try
        {
            using (var fs = System.IO.File.OpenRead(f)) using (var z = new System.IO.Compression.DeflateStream(fs, System.IO.Compression.CompressionMode.Decompress)) using (var r = new System.IO.BinaryReader(z))
            {
                string k = r.ReadString(); if (k != key && !locked) return null;
                var pk = new Packed { Lo = r.ReadSingle(), Step = r.ReadSingle(), H = new ushort[CORE * CORE] }; var b = r.ReadBytes(pk.H.Length * 2); if (b.Length != pk.H.Length * 2) return null;
                Buffer.BlockCopy(b, 0, pk.H, 0, b.Length); pk.M = r.ReadBytes(CORE * CORE); if (pk.M.Length != CORE * CORE) return null; return pk;
            }
        }
        catch (Exception) { return null; }   // a broken file is rebuilt
    }
    /// <summary>The plan cells a tile's computation reads (its grid with the margin, every half cell, and their neighbours: the bilinear reads).</summary>
    IEnumerable<int> CellsOf(int f, int ti, int tj)
    {
        var set = new HashSet<int>(); double x0 = ti * T - B - PADC, y0 = tj * T - B - PADC, w = T + 2 * B + 2 * PADC;
        for (double y = 0; y <= w; y += 0.5) for (double x = 0; x <= w; x += 0.5) { int c = P.G.CellOf(Dir(f, x0 + x, y0 + y)); if (set.Add(c)) for (int k = 0; k < 8; k++) set.Add(P.G.Nb[c * 8 + k]); }
        return set;
    }
    /// <summary>The cache key: the tile and process parameters and a fingerprint of the plan's heights.</summary>
    string Key()
    {
        double fp = 0; for (int c = 0; c < P.H.Length; c += 97) fp = fp * 1.0000001 + P.H[c] * ((c % 13) + 1);
        string k = string.Join("_", new object[] { Seed, N, T, S, B, PADC, TerrainRefine.K, TerrainRefine.Kd, TerrainRefine.Years, TerrainRefine.Dt, TerrainRefine.TOP_L, TerrainRefine.KEEP_SIGMA, TerrainRefine.ENVELOPE, TerrainRefine.ENV_REACH, ROUNDS, TerrainRefine.SC, TerrainRefine.A_CHANNEL, FLOOR_ZONE, MASK_RAMP, TerrainRefine.G_DEP, FLOOR_HOLD, PULLBACK, (TerrainRefine.GLACIERS ? "GL" + TerrainRefine.GL_WIDTH + "_" + TerrainRefine.GL_KG + "_" + TerrainRefine.GL_BETA + "_" + TerrainRefine.GL_COOL + "_" + TerrainRefine.GL_UMAX + "_" + TerrainRefine.GLACIAL_EVERY : "nogl") + (TerrainRefine.COAST ? "CO" + TerrainRefine.CO_WSTAR + "_" + TerrainRefine.CO_FETCH : "noco") + (TerrainRefine.DUNES ? "DU" + TerrainRefine.DU_ARID + "_" + TerrainRefine.DU_SAND0 + "_" + TerrainRefine.DU_PASSES : "nodu"), (TerrainRefine.SEA_ON ? "SEA" + TerrainRefine.SEA_D0 + "_" + TerrainRefine.SEA_WAVEBASE + "_" + TerrainRefine.SEA_TIDE : "nosea"), TerrainRefine.SC_LS + (TerrainRefine.SLIDES ? "LS" + TerrainRefine.LS_PHI + "_" + TerrainRefine.LS_C + "_" + TerrainRefine.LS_T + "_" + TerrainRefine.LS_SIGMA + "_" + TerrainRefine.DF_E + "_" + TerrainRefine.DF_S : ""), fp.ToString("R"), VERSION });
        unchecked { long hsh = 1469598103934665603; foreach (char ch in k) hsh = (hsh ^ ch) * 1099511628211; return Seed + "-" + hsh.ToString("x"); }
    }
    public const int VERSION = 14;   // 14: the plan sampled seamlessly across the cube faces (PlanetPlan.Seamless, 2026-11-10); 13: coast exposure (fetch); 12: coast width feedback, cliff limit, glacier width, aridity (2026-11-09); 11: glaciers, coasts, dunes (2026-11-09); 10: the sea floor's processes, deposition on (2026-11-09); 8: packed 16-bit tiles, deflated cache; 9: river valley floors held, the fine-octave mask (2026-11-08 rebuild)
    public const double FLOOR_ZONE = 20, MASK_RAMP = 2;
    public static bool PULLBACK = Environment.GetEnvironmentVariable("COSMOS_PULLBACK") == "1";   // OFF (2026-11-08): the plan's uplift against the landslides and debris flows holds the broad level now (mean height +20 m vs the plan's ground at peak 0); tests: 1 = the old broad balance   // tests: 0 = no broad balance (the plan's uplift field holds the relief instead)
    public static bool FLOOR_HOLD = Environment.GetEnvironmentVariable("COSMOS_FLOOR_HOLD") != "0";   // tests: 0 = the valley floor is not held (deposition makes it)   // cells: how far past a valley floor the Sc rule is checked; the mask's ramp past the floor
    public static int ROUNDS = int.Parse(Environment.GetEnvironmentVariable("COSMOS_ROUNDS") ?? "6");   // bump when Compute changes

    /// <summary>The direction at plan-cell coordinates (x, y) on face f (x, y may run past the face: the cube's projection goes on).</summary>
    Vector3D Dir(int f, double x, double y) { return PlanGrid.At(f, x * 2.0 / N - 1, y * 2.0 / N - 1); }

    float[] Compute(int f, int ti, int tj, out byte[] mask)
    {
        int n = CORE + 2 * PADC * S; double x0 = ti * T - B - PADC, y0 = tj * T - B - PADC;   // plan-cell coords of the grid's corner
        var c0 = Dir(f, x0 + n / 2.0 / S, y0 + n / 2.0 / S);
        double cell = Vector3D.Distance(Dir(f, x0 + n / 2.0 / S, y0 + n / 2.0 / S), Dir(f, x0 + n / 2.0 / S + 1.0 / S, y0 + n / 2.0 / S)) * P.R;
        var h = new double[n * n]; var plan = new double[n * n]; var fix = new bool[n * n]; var river = new bool[n * n]; var rV = new double[n * n];
        for (int j = 0; j < n; j++) for (int i = 0; i < n; i++)
        {
            var d = Dir(f, x0 + (i + 0.5) / S, y0 + (j + 0.5) / S); int c = i + n * j;
            plan[c] = P.PlanHeight(d); h[c] = plan[c] + P.FractalRelief(d, cell, Seed, TerrainRefine.TOP_L) * P.Ruggedness(d);
            if (i == 0 || j == 0 || i == n - 1 || j == n - 1 || plan[c] <= 0) fix[c] = true;
            // a lake: the ground under its level is the lake's floor, held where it is (a base level for the streams round it). 2026-11-07
            // (WaterScene): raised TO the level it made a plateau the shape of the plan's 368 m cell -- the lake's own shape is the ground's
            int pc = P.G.CellOf(d);
            for (int k = -1; k < 8; k++) { int m = k < 0 ? pc : P.G.Nb[pc * 8 + k]; if (P.Kind[m] == 2 && h[c] < P.Fill[m]) { fix[c] = true; break; } }
        }
        // the plan's rivers: each channel point's cell held at its bank (the tributaries grade to it)
        double half = n * cell / 2 * 1.42;
        foreach (var rp in P.RiverPoints(c0, half, cell / 2))
        {
            double gx, gy; if (!ToFace(f, rp.Dir, out gx, out gy)) continue;
            int i = (int)Math.Floor((gx - x0) * S), j = (int)Math.Floor((gy - y0) * S); if (i < 1 || j < 1 || i >= n - 1 || j >= n - 1) continue;
            int c = i + n * j; if (river[c] && h[c] <= rp.Level + 1) continue;   // two points in one cell: the lower holds it
            h[c] = rp.Level + 1; fix[c] = true; river[c] = true; rV[c] = rp.Floor;
        }
        // 2026-11-08 REBUILD: THE VALLEY FLOOR is a base level too. A gentle river (slope under 0.02) has a floodplain (Montgomery & Buffington
        // 1997): the cells within its Floor (V + the meander belt) of the channel line are held at the bank top, rising FLOOR_SLOPE away from
        // the channel (its water runs back to the channel); steep confined rivers have no floor (Floor = W: the channel cell only). The
        // hillslopes then erode down to the floor -- the valley walls are the processes', not CosmosPlanet.Surface's old cap and lift shapes.
        // Nearest channel cell by a chamfer (3 passes, 8 neighbours), carrying its level and its floor width.
        var rd = new double[n * n]; var rl = new double[n * n];
        for (int c = 0; c < n * n; c++) { rd[c] = river[c] ? 0 : double.PositiveInfinity; rl[c] = river[c] ? h[c] : 0; if (!river[c]) rV[c] = 0; }
        {
            int[] of8 = { -1, -n, -n - 1, -n + 1 }; double[] cd8 = { cell, cell, cell * Math.Sqrt(2), cell * Math.Sqrt(2) };
            for (int pass = 0; pass < 3; pass++)
            {
                for (int j = 1; j < n - 1; j++) for (int i = 1; i < n - 1; i++) { int c = i + n * j; for (int q = 0; q < 4; q++) { int m = c + of8[q]; if (rd[m] + cd8[q] < rd[c]) { rd[c] = rd[m] + cd8[q]; rl[c] = rl[m]; rV[c] = rV[m]; } } }
                for (int j = n - 2; j > 0; j--) for (int i = n - 2; i > 0; i--) { int c = i + n * j; for (int q = 0; q < 4; q++) { int m = c - of8[q]; if (rd[m] + cd8[q] < rd[c]) { rd[c] = rd[m] + cd8[q]; rl[c] = rl[m]; rV[c] = rV[m]; } } }
            }
        }
        for (int c = 0; c < n * n; c++)
        {
            if (!FLOOR_HOLD || fix[c] || double.IsInfinity(rd[c]) || rd[c] > rV[c]) continue;
            h[c] = rl[c] + CosmosPlanet.FLOOR_SLOPE * rd[c]; fix[c] = true;
        }
        // 2026-11-07 (v4) BROAD BALANCE. The plan's own 368 m cells cut its valleys along the grid (WaterScene, peak 0: parallel diagonal
        // stripes; Rho8 drainage in the plan did not remove them -- the plan is too coarse to say where valleys under ~1 km run). So the tile
        // keeps only the plan's BROAD shape (blurred over KEEP_SIGMA) and its rivers, and makes its own valleys: ROUNDS times, the processes for
        // Years / ROUNDS, then the broad level pulled back to the plan's. The pull-back is the uplift that balances the erosion at the broad
        // scale -- a steady state, as the plan's uplift run left the range (Whipple & Tucker 1999: relief at steady state is set by the
        // uplift against the erosion). Uplift laid on the tile itself raised 5 km at the fixed edges (v3).
        // land only: the sea's depths and the held cells never enter the broad averages (normalised convolution) -- a coast is not dragged
        // under the sea, a held river not pulled into a ring (v4 first try: rings round river cells, steps at the coast)
        var w = new double[n * n]; for (int c = 0; c < n * n; c++) w[c] = fix[c] ? 0 : 1;
        var wb = TerrainRefine.Blur(w, n, TerrainRefine.KEEP_SIGMA / cell);
        var pw = new double[n * n]; for (int c = 0; c < n * n; c++) pw[c] = plan[c] * w[c];
        var target = TerrainRefine.Blur(pw, n, TerrainRefine.KEEP_SIGMA / cell); for (int c = 0; c < n * n; c++) target[c] = wb[c] > 1e-3 ? target[c] / wb[c] : plan[c];
        // the target never stands higher over a held base level (river, lake, coast) than the threshold slope allows -- the plan's bicubic
        // heights stand 50 m over its own rivers (WS_PROBE 2026-11-07: a river at 4 m in ground at 60 m), and pulled to them the tile kept
        // the river in a one-cell slot. Hillslopes do not stand steeper than ~0.58 over their valleys (Montgomery & Brandon 2002)
        // v7: near the plan's RIVERS only, the target stands no steeper than ENVELOPE over the river, fading out by ENV_REACH (one plan cell).
        // The plan's bicubic ground stands up to 50 m over its own rivers (a valley one 368 m cell wide cannot be held by the interpolation:
        // WS_PROBE 2026-11-07), and pulled back to it the tile left the river in a one-cell slot. v6's envelope from EVERY held cell (coast,
        // lakes, rivers) without a reach made walls at the tiles' edges: base levels outside a tile's grid reached in. The reach (368 m) is well
        // inside the margin (PADC: 1.5 km), so each tile sees every river that shapes its core -- the same ground on both sides of a join.
        if (TerrainRefine.ENVELOPE > 0)
        {
            var env = new double[n * n]; var dist = new double[n * n];
            for (int c = 0; c < n * n; c++) { env[c] = river[c] ? h[c] : double.PositiveInfinity; dist[c] = river[c] ? 0 : double.PositiveInfinity; }
            double sx = TerrainRefine.ENVELOPE * cell, sd = sx * Math.Sqrt(2), dx1 = cell, dd = cell * Math.Sqrt(2);
            int[] off = { -1, -n, -n - 1, -n + 1 }; double[] ce = { sx, sx, sd, sd }, cd = { dx1, dx1, dd, dd };
            for (int pass = 0; pass < 3; pass++)
            {
                for (int j = 1; j < n - 1; j++) for (int i = 1; i < n - 1; i++) { int c = i + n * j; for (int q = 0; q < 4; q++) { int m = c + off[q]; if (env[m] + ce[q] < env[c]) env[c] = env[m] + ce[q]; if (dist[m] + cd[q] < dist[c]) dist[c] = dist[m] + cd[q]; } }
                for (int j = n - 2; j > 0; j--) for (int i = n - 2; i > 0; i--) { int c = i + n * j; for (int q = 0; q < 4; q++) { int m = c - off[q]; if (env[m] + ce[q] < env[c]) env[c] = env[m] + ce[q]; if (dist[m] + cd[q] < dist[c]) dist[c] = dist[m] + cd[q]; } }
            }
            for (int c = 0; c < n * n; c++)
            {
                if (fix[c] || double.IsInfinity(dist[c])) continue; double k = Math.Min(1, dist[c] / TerrainRefine.ENV_REACH), wgt = 1 - k * k * (3 - 2 * k);
                if (env[c] < target[c]) target[c] += (env[c] - target[c]) * wgt;
            }
        }
        if (PULLBACK) for (int c = 0; c < n * n; c++) if (!fix[c]) h[c] += target[c] - plan[c];
        // 2026-11-08 CONTROL: the per-cell settings (CosmosControl), only when the tile's cells are not all at the defaults (then the old path, exactly)
        // 2026-11-09 the sea floor's cells (TerrainRefine.SeaDiffuse): under the plan's sea and under the sea level, not the grid's edge, not a river
        var seaM = new bool[n * n];
        for (int j = 1; j < n - 1; j++) for (int i = 1; i < n - 1; i++) { int c = i + n * j; seaM[c] = plan[c] <= 0 && h[c] <= 0 && !river[c]; }
        double[] up = null, kmc = null, kdm = null;
        if (P.Control.Hash(CellsOf(f, ti, tj)) != 0)
        {
            up = new double[n * n]; kmc = new double[n * n]; kdm = new double[n * n];
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) { var d = Dir(f, x0 + (i + 0.5) / S, y0 + (j + 0.5) / S); int c = i + n * j; up[c] = P.Control.UAt(d); kmc[c] = P.Control.KAt(d); kdm[c] = P.Control.KdAt(d); }
        }
        // 2026-11-09 the climate the glaciers and the dunes need, per cell (TerrainRefine.GLACIERS / DUNES): the warmest month at sea level and the
        // rain, from the climate step; and the wind's grid direction at the tile's centre (PlanClimate.Wind: the three-cell surface winds)
        {
            var ws = new double[n * n]; var ry = new double[n * n]; var py = new double[n * n];
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) { var d = Dir(f, x0 + (i + 0.5) / S, y0 + (j + 0.5) / S); int c = i + n * j;
                ws[c] = P.G.Sample(P.Climate.WarmC, d) + PlanClimate.LAPSE * Math.Max(0, plan[c]); ry[c] = P.G.Sample(P.Climate.RainM, d); py[c] = P.G.Sample(P.Climate.PetM, d); }
            TerrainRefine.WarmSea = ws; TerrainRefine.RainY = ry; TerrainRefine.PetY = py;
            var wnd = PlanClimate.Wind(c0); var ex = Dir(f, x0 + n / 2.0 / S + 1.0 / S, y0 + n / 2.0 / S) - Dir(f, x0 + n / 2.0 / S, y0 + n / 2.0 / S); var ey = Dir(f, x0 + n / 2.0 / S, y0 + n / 2.0 / S + 1.0 / S) - Dir(f, x0 + n / 2.0 / S, y0 + n / 2.0 / S);
            double wx = Vector3D.Dot(wnd, Vector3D.Normalize(ex)), wy = Vector3D.Dot(wnd, Vector3D.Normalize(ey));
            TerrainRefine.WindDi = Math.Abs(wx) > 0.38 ? Math.Sign(wx) : 0; TerrainRefine.WindDj = Math.Abs(wy) > 0.38 ? Math.Sign(wy) : 0;   // the nearest of the 8 grid directions
        }
        double yrs = TerrainRefine.Years; TerrainRefine.YearsLocal = yrs / ROUNDS;
        TerrainRefine.SlideSeed = ((long)Seed * 7919 + f) * 1000003 + tj * NT + ti; TerrainRefine.SlideCount = 0; TerrainRefine.SlidePhi = null;
        if (TerrainRefine.SLIDES && TerrainRefine.LS_SIGMA > 0)
        {   // rock mass strength: lognormal, fractal from ~1.5 km down to ~50 m, in planet coordinates (both tiles of a join see the same rock)
            var ph = new double[n * n]; var nz = StrengthNoise(Seed);
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++)
            {
                var d = Dir(f, x0 + (i + 0.5) / S, y0 + (j + 0.5) / S) * (P.R / 1500.0); double v = 0, a = 1, norm = 0, fq = 1;
                for (int oc = 0; oc < 5; oc++) { v += a * nz.At(d.X * fq + oc * 7.1, d.Y * fq - oc * 3.3, d.Z * fq + oc * 5.9); norm += a; a *= 0.6; fq *= 2.03; }
                ph[i + n * j] = Math.Exp(TerrainRefine.LS_SIGMA * 2.2 * v / norm);   // Perlin fbm has sd ~0.45 of its range: x2.2 -> sd ~ LS_SIGMA in log
            }
            TerrainRefine.SlidePhi = ph;
        }
        for (int r = 0; r < ROUNDS; r++)
        {
            TerrainRefine.Solve(h, fix, n, cell, up, kmc, kdm, seaM);
            if (!PULLBACK) continue;
            var diff = new double[n * n]; for (int c = 0; c < n * n; c++) diff[c] = fix[c] ? 0 : target[c] - h[c];
            var corr = TerrainRefine.Blur(diff, n, TerrainRefine.KEEP_SIGMA / cell);
            for (int c = 0; c < n * n; c++) { if (fix[c] || wb[c] <= 1e-3) continue; h[c] += corr[c] / wb[c]; }
        }
        TerrainRefine.YearsLocal = 0;
        TerrainRefine.Finish(h, fix, seaM, n, cell, TerrainRefine.SlideSeed);   // 2026-11-09 the coasts and the dunes, on the landscape the run made
        TerrainRefine.WarmSea = null; TerrainRefine.RainY = null; TerrainRefine.PetY = null;
        if (Environment.GetEnvironmentVariable("COSMOS_TILEDBG") != null)
        {
            double worst = 0; int wc = -1, wq = -1;
            for (int j = 1; j < n - 1; j++) for (int i = 1; i < n - 1; i++) { int c = i + n * j; foreach (int q in new[] { c + 1, c + n }) { double g = Math.Abs(h[c] - h[q]) / cell; if (g > worst) { worst = g; wc = c; wq = q; } } }
            if (worst > 2) Console.WriteLine("TILEDBG tile " + f + "/" + ti + "/" + tj + " worst gradient " + worst.ToString("0.0") + " at " + (wc % n) + "," + (wc / n) + " (n " + n + ") fixed " + fix[wc] + "/" + fix[wq] + " h " + h[wc].ToString("0") + "/" + h[wq].ToString("0") + " slides " + TerrainRefine.SlideCount);
        }
        // 2026-11-08 REBUILD: the broad balance (corr above) moves the free cells by a smooth field that does not see the held floor, and can
        // leave ground beside it lower than any hillslope stands (a wall down from the floor's edge). Within FLOOR_ZONE cells of a floor: no
        // ground lower than the floor's edge less Sc x the distance (the landslide rule, Roering et al. 1999, from the held side) -- only
        // cells under that are raised; nothing else moves
        for (int c = 0; c < n * n; c++)
        {
            if (fix[c] || plan[c] <= 0 || double.IsInfinity(rd[c])) continue; double past = rd[c] - rV[c]; if (past <= 0 || past > FLOOR_ZONE * cell) continue;
            double low = rl[c] + CosmosPlanet.FLOOR_SLOPE * rV[c] - TerrainRefine.SC * past; if (h[c] < low) h[c] = low;
        }
        mask = new byte[CORE * CORE];
        var o = new float[CORE * CORE];
        for (int j = 0; j < CORE; j++) for (int i = 0; i < CORE; i++)
        {
            int c = (i + PADC * S) + n * (j + PADC * S);
            o[i + CORE * j] = (float)h[c];
            double km = double.IsInfinity(rd[c]) ? 1 : Math.Max(0, Math.Min(1, (rd[c] - Math.Max(rV[c], cell / 2)) / (MASK_RAMP * cell)));
            mask[i + CORE * j] = (byte)Math.Round(255 * km * km * (3 - 2 * km));
        }
        return o;
    }

    static int i0(int c, int n) { return c % n; } static int j0(int c, int n) { return c / n; }
    /// <summary>A direction's plan-cell coordinates on face f (false: the direction is on the far side of that face's plane).</summary>
    static readonly Vector3D[] FN = { Vector3D.Right, Vector3D.Left, Vector3D.Up, Vector3D.Down, Vector3D.Backward, Vector3D.Forward };
    static readonly Vector3D[] FU = { Vector3D.Backward, Vector3D.Forward, Vector3D.Right, Vector3D.Right, Vector3D.Left, Vector3D.Right };
    static readonly Vector3D[] FV = { Vector3D.Up, Vector3D.Up, Vector3D.Backward, Vector3D.Forward, Vector3D.Up, Vector3D.Up };
    bool ToFace(int f, Vector3D d, out double x, out double y)
    {
        double m = Vector3D.Dot(d, FN[f]); x = y = 0; if (m <= 0.2) return false;
        double u = Math.Atan(Vector3D.Dot(d, FU[f]) / m) * 4 / Math.PI, v = Math.Atan(Vector3D.Dot(d, FV[f]) / m) * 4 / Math.PI;
        x = (u + 1) / 2 * N; y = (v + 1) / 2 * N; return true;
    }

    /// <summary>The ground's height at a direction (m over R), from the tiles; where no tile covers it, start's. mask (v9): the fine octaves'
    /// weight there, 0 on a held channel and valley floor .. 1 (1 where no tile is), blended across the joins as the height is.</summary>
    public double Height(Vector3D d, Func<Vector3D, double> start) { double m; return Height(d, start, out m); }
    public double Height(Vector3D d, Func<Vector3D, double> start, out double mask)
    {
        double ax = Math.Abs(d.X), ay = Math.Abs(d.Y), az = Math.Abs(d.Z); int f = ax >= ay && ax >= az ? (d.X > 0 ? 0 : 1) : ay >= az ? (d.Y > 0 ? 2 : 3) : (d.Z > 0 ? 4 : 5);
        double x, y; ToFace(f, d, out x, out y);
        double v = OnFace(f, x, y, d, start, out mask);
        // near a face edge: the neighbouring face's tiles too, weighted across the band
        double edge = Math.Min(Math.Min(x, N - x), Math.Min(y, N - y));
        if (edge < B)
        {
            double wSelf = 0.5 + 0.5 * Smooth(edge / B), sum = v * wSelf, msum = mask * wSelf, wsum = wSelf;
            for (int g = 0; g < 6; g++)
            {
                if (g == f || g == (f ^ 1)) continue; double gx, gy; if (!ToFace(g, d, out gx, out gy)) continue;
                double ge = Math.Min(Math.Min(gx, N - gx), Math.Min(gy, N - gy)); if (ge > 0 || ge < -B) continue;   // just past g's edge: g's band
                double w = (0.5 - 0.5 * Smooth(-ge / B)); if (w <= 0) continue;
                double gm; sum += OnFace(g, gx, gy, d, start, out gm) * w; msum += gm * w; wsum += w;
            }
            v = sum / wsum; mask = msum / wsum;
        }
        return v;
    }
    static double Smooth(double t) { t = Math.Max(0, Math.Min(1, t)); return t * t * (3 - 2 * t); }

    double OnFace(int f, double x, double y, Vector3D d, Func<Vector3D, double> start, out double mask)
    {
        int ti = (int)Math.Floor(x / T), tj = (int)Math.Floor(y / T); double lx = x - ti * T, ly = y - tj * T;
        // 1-D weights over the band: the tile itself and the neighbour across the nearer edge
        int ni = lx < B ? ti - 1 : lx > T - B ? ti + 1 : ti, nj = ly < B ? tj - 1 : ly > T - B ? tj + 1 : tj;
        double wi = ni == ti ? 0 : 0.5 - 0.5 * Smooth(ni < ti ? lx / B : (T - lx) / B), wj = nj == tj ? 0 : 0.5 - 0.5 * Smooth(nj < tj ? ly / B : (T - ly) / B);
        double ma, mb; double a = Sample(f, ti, tj, x, y, d, start, out ma), r = a, rm = ma;
        if (wi > 0) { r = r * (1 - wi) + Sample(f, ni, tj, x, y, d, start, out mb) * wi; rm = rm * (1 - wi) + mb * wi; }
        if (wj > 0)
        {
            double m2; double b2 = Sample(f, ti, nj, x, y, d, start, out m2); if (wi > 0) { b2 = b2 * (1 - wi) + Sample(f, ni, nj, x, y, d, start, out mb) * wi; m2 = m2 * (1 - wi) + mb * wi; }
            r = r * (1 - wj) + b2 * wj; rm = rm * (1 - wj) + m2 * wj;
        }
        mask = rm; return r;
    }

    double Sample(int f, int ti, int tj, double x, double y, Vector3D d, Func<Vector3D, double> start, out double mask)
    {
        mask = 1;
        if (ti < -1 || tj < -1 || ti > NT || tj > NT) return start(d);
        var pk = ti >= 0 && tj >= 0 && ti < NT && tj < NT ? _tiles[f * NT * NT + tj * NT + ti] : null;
        if (pk == null) return start(d); var t = pk.H; double lo = pk.Lo, st = pk.Step;
        double gx = (x - (ti * T - B)) * S - 0.5, gy = (y - (tj * T - B)) * S - 0.5;
        if (gx < 0 || gy < 0 || gx > CORE - 1 || gy > CORE - 1) return start(d);
        int i0 = Math.Min(CORE - 2, (int)gx), j0 = Math.Min(CORE - 2, (int)gy); double fx = gx - i0, fy = gy - j0;
        if (pk.M != null) { var m = pk.M; mask = ((m[i0 + CORE * j0] * (1 - fx) + m[i0 + 1 + CORE * j0] * fx) * (1 - fy) + (m[i0 + CORE * (j0 + 1)] * (1 - fx) + m[i0 + 1 + CORE * (j0 + 1)] * fx) * fy) / 255.0; }
        return lo + st * ((t[i0 + CORE * j0] * (1 - fx) + t[i0 + 1 + CORE * j0] * fx) * (1 - fy) + (t[i0 + CORE * (j0 + 1)] * (1 - fx) + t[i0 + 1 + CORE * (j0 + 1)] * fx) * fy);
    }
    /// <summary>The edge check (2026-11-08): 1 inside a tile rebuilt by this build, 2 in the join band round one (B plan cells: its ground blends
    /// with the rebuilt tile's), 0 untouched (its ground must not change).</summary>
    public int Edited(Vector3D d)
    {
        if (Rebuilt.Count == 0) return 0; if (_rebuiltSet == null) _rebuiltSet = new HashSet<int>(Rebuilt);
        int best = 0;
        for (int f = 0; f < 6; f++)
        {
            double x, y; if (!ToFace(f, d, out x, out y)) continue; if (x < -B || y < -B || x > N + B || y > N + B) continue;
            int ti = (int)Math.Floor(x / T), tj = (int)Math.Floor(y / T);
            for (int dj = -1; dj <= 1; dj++) for (int di = -1; di <= 1; di++)
            {
                int a = ti + di, b = tj + dj; if (a < 0 || b < 0 || a >= NT || b >= NT || !_rebuiltSet.Contains(f * NT * NT + b * NT + a)) continue;
                double ex = Math.Max(a * T - x, x - (a + 1) * T), ey = Math.Max(b * T - y, y - (b + 1) * T), e = Math.Max(ex, ey);   // plan cells outside that tile's square
                if (e <= 0) return 1; if (e <= B) best = 2;
            }
        }
        return best;
    }
    HashSet<int> _rebuiltSet;
    /// <summary>2026-11-08: the highest and lowest tile ground (m over R), from the packed tiles (CosmosVoxels' shell: with uplift the tiles
    /// stand over the plan -- 2,994 m over a plan of 1,645 at peak 0 -- and a shell from the plan alone would cut the summits off).</summary>
    public void Range(out double lo, out double hi)
    {
        lo = double.MaxValue; hi = double.MinValue;
        foreach (var pk in _tiles) { if (pk == null) continue; if (pk.Lo < lo) lo = pk.Lo; double top = pk.Lo + pk.Step * 65535.0; if (top > hi) hi = top; }
    }
    /// <summary>The fine-octave mask alone (the scan's zones: 0 on a held floor, under 1 on its ramp, 1 away from the rivers).</summary>
    public double Mask(Vector3D d) { double m; Height(d, x => 0, out m); return m; }
}
