// CosmosVoxels.cs (2026-11-07). HOPELESS COSMOS: a generated planet's VOXELS -- what the game's storage gets when it asks for a box of them.
// The same file is compiled into AsteroidLab (read through the game's own MyOctreeStorage offline) and the plugin (the game's planet storage
// asks it in game). Content = the ground's distance estimate over the voxel size; material = Hopeless Biosphere's choice (PlanetMaterials).
using System; using System.Collections.Generic; using System.IO; using VRage.Voxels; using VRageMath;

sealed class CosmosVoxels
{
    public CosmosPlanet P; public PlanetMaterials M; public Vector3D C;   // C: the planet's centre in storage-local metres
    public byte Stone = 1; public byte[] Remap;
    /// <summary>2026-11-09: the planet's ore (CosmosOre: Keen's rule on our layout); null: none. MatDepth: how deep materials are asked -- the
    /// 110 m layers, or the deepest ore band + 1 m (EarthLike 121 m), so the "all rock" shortcut never skips ore.</summary>
    public CosmosOre Ore; public double MatDepth = 110; public static long OreVoxels;
    public void SetOre(CosmosOre o) { Ore = o; MatDepth = o == null ? 110 : Math.Max(110, o.MaxEnd + 1); }                             // Remap: our material index -> the game's (null: as is)
    public double MaxUp, MaxDown;                                            // the highest and lowest ground over R (plan + detail margin)
    public long Voxels, Reads, MatCalls, Cols; public double ReadMs, ColMs, MatMs;   // ColMs/MatMs: the phases (StreamSim; the plugin logs them too)

    public CosmosVoxels(CosmosPlanet p, PlanetMaterials m, Vector3D centre)
    {
        P = p; M = m; C = centre; double hi = -1e9, lo = 1e9;
        foreach (var v in p.H) { if (v > hi) hi = v; if (v < lo) lo = v; }
        if (p.Fine != null) { double tlo, thi; p.Fine.Range(out tlo, out thi); if (thi > hi) hi = thi; if (tlo < lo && tlo > -1e8) lo = tlo; }   // 2026-11-08: the tiles' own range (uplift raises them over the plan)
        MaxUp = hi + 160; MaxDown = lo - 160;                               // detail sums to < 150 m (600 x sqrt(512/200000) x 2.4)
    }

    public void MakeBounds() { Bounds = new CosmosBounds(P, CosmosBounds.FINE_M, CosmosBounds.FINE_VOX, CosmosBounds.FINE_SLACK); BoundsCoarse = new CosmosBounds(P, CosmosBounds.COARSE_M, CosmosBounds.COARSE_VOX, CosmosBounds.COARSE_SLACK); }
    /// <summary>2026-11-07 (StreamSim): a box (storage-local metres, its voxel size) is all AIR (0), all ROCK (1: content 255, Stone -- deeper
    /// than the material layers and away from every cave) or needs reading (2). First the shell round the whole planet, then the ground's
    /// own bounds under the box (CosmosBounds). Off: Bounds = null (StreamSim's BEFORE). materials false (a content-only ask: the mesher's
    /// first read, Intersect): rock needs only to be under the ground, not under the material layers (110 m) -- the mesher stops at a full
    /// box and never asks its materials (ClipSim 2026-11-07: 955 of 1,764 cells read voxel by voxel were all rock or all air).</summary>
    public CosmosBounds Bounds, BoundsCoarse; public long ByShell, ByBounds, ToRead;
    public int Classify(BoundingBoxD box, double scale, bool materials = true)
    {
        var q = Vector3D.Clamp(C, box.Min, box.Max); double dMin = (q - C).Length();
        var f = new Vector3D(Math.Abs(box.Min.X - C.X) > Math.Abs(box.Max.X - C.X) ? box.Min.X : box.Max.X, Math.Abs(box.Min.Y - C.Y) > Math.Abs(box.Max.Y - C.Y) ? box.Min.Y : box.Max.Y, Math.Abs(box.Min.Z - C.Z) > Math.Abs(box.Max.Z - C.Z) ? box.Min.Z : box.Max.Z); double dMax = (f - C).Length();
        if (dMin > P.R + MaxUp + scale) { System.Threading.Interlocked.Increment(ref ByShell); return 0; }
        if (dMax < P.R + MaxDown - scale) { System.Threading.Interlocked.Increment(ref ByShell); return 1; }
        double lo, hi;
        var bnd = (box.Max - box.Min).AbsMax() > 2048 ? (BoundsCoarse ?? Bounds) : Bounds;   // big boxes: the coarse grid (few blocks)
        if (bnd != null && bnd.Range(new BoundingBoxD(box.Min - C, box.Max - C), out lo, out hi))
        {
            if (dMin > P.R + hi + scale) { System.Threading.Interlocked.Increment(ref ByBounds); return 0; }
            if (dMax < P.R + lo - (materials ? MatDepth : 0) - scale && (P.Caves == null || !P.Caves.Near(new BoundingBoxD(box.Min - C, box.Max - C)))
                && !(materials && Ore != null && Ore.DeepMax > 0 && dMax > P.R + lo - Ore.DeepMax - scale && Ore.DeepUnder(new BoundingBoxD(box.Min - C, box.Max - C)))) { System.Threading.Interlocked.Increment(ref ByBounds); return 1; }
        }
        System.Threading.Interlocked.Increment(ref ToRead); return 2;
    }

    /// <summary>2026-11-07 (overlord: "adapt hopeless biospheres plant placement to work with our current planet without the heightmap"): what
    /// the game's environment asks of a planet for one plant spot (MyPlanetStorageProvider.ComputeCombinedMaterialAndSurface, ILDump: the
    /// surface point, its slope as the normal's Z -- MyEnvironmentRule.Check compares Normal.Z with the rule's slope range -- the ground
    /// material, the "biome" byte, the rule height), answered from THIS planet's ground and Biosphere's own choices instead of Keen's maps.
    /// d: unit direction from the centre. The material is ours (M's index; the plugin remaps it to the game's).</summary>
    public struct Spot { public Vector3D Up, Normal; public double Height, CosSlope, HeightNorm; public byte Mat; public int Biome; public bool Wet; }
    public const double SPOT_STEP = 2;   // m: the slope's half-span (two of Hydro's columns; the trees' footprint)
    public Spot SpotAt(Vector3D d)
    {
        double w; int k; double h = P.Surface(d, 1, out w, out k);
        var e = Vector3D.CalculatePerpendicularVector(d); e.Normalize(); var n = Vector3D.Cross(d, e); double st = SPOT_STEP / P.R, w2; int k2;
        double he = P.Surface(Vector3D.Normalize(d + e * st), 1, out w2, out k2), hw = P.Surface(Vector3D.Normalize(d - e * st), 1, out w2, out k2);
        double hn = P.Surface(Vector3D.Normalize(d + n * st), 1, out w2, out k2), hs = P.Surface(Vector3D.Normalize(d - n * st), 1, out w2, out k2);
        double sx = (he - hw) / (2 * SPOT_STEP), sy = (hn - hs) / (2 * SPOT_STEP); var nrm = Vector3D.Normalize(d - e * sx - n * sy);
        var o = new Spot { Up = d, Height = h, CosSlope = Vector3D.Dot(nrm, d) };
        o.Normal = new Vector3D(Vector3D.Dot(nrm, e), Vector3D.Dot(nrm, n), o.CosSlope);   // the game's frame: Z along the up (only Z is read by the rules)
        double lake = k == 2 || k == 4 ? w : double.NaN; o.Wet = k == 1 || (!double.IsNaN(lake) && lake > h) || h < 0;
        o.Mat = M != null ? M.At(d * (P.R + h), P.R + h, 0, d, nrm, lake) : Stone;
        o.Biome = M != null && !o.Wet ? M.Biome(d, P.R + h) : -1;
        o.HeightNorm = M != null ? M.HeightNorm(P.R + h) : 0;
        return o;
    }

    public double SurfaceAt(Vector3D local, double voxel, out double water, out int kind) { var d = local - C; d.Normalize(); return P.Surface(d, voxel, out water, out kind); }

    // A box's voxels share ground columns: a radial line through a 32^3 box crosses ~32 voxels. The ground is asked once per column -- the
    // direction rounded to the voxel size on the sphere of radius R (a sideways error under half a voxel) -- and kept for the box (2026-11-07:
    // asked per voxel, a 32^3 read took 80-125 ms).
    struct Col { public double H, W; public int K; }
    [ThreadStatic] static Dictionary<long, Col> _cols;
    Col Column(Vector3D d, double scale, double voxel)
    {
        var q = d * (P.R / scale); long x = (long)Math.Round(q.X), y = (long)Math.Round(q.Y), z = (long)Math.Round(q.Z);
        long key = ((x & 0x1FFFFF) << 42) | ((y & 0x1FFFFF) << 21) | (z & 0x1FFFFF); Col c;
        if (_cols.TryGetValue(key, out c)) return c;
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp(); var dq = Vector3D.Normalize(new Vector3D(x, y, z)); double w; int k; c.H = P.Surface(dq, voxel, out w, out k); c.W = w; c.K = k; _cols[key] = c;
        System.Threading.Interlocked.Increment(ref Cols); AddMs(ref ColMs, t0); return c;
    }

    static readonly object _lk = new object(); static void AddMs(ref double acc, long t0) { double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; lock (_lk) acc += ms; }
    // 2026-11-08 THE READ CACHE (the Overlord sees terrain arrive late; the game read 199,183 cells in a 111 s flight, 4x what the clipmap
    // replay asks): the planet's data never changes -- player edits live in the game's own storage, not in this provider -- so a read of the
    // same LOD and range gives the same bytes every time. The last CACHE_MB of reads are kept (FIFO); a hit copies them into the game's buffer
    // (~0.3 ms instead of ~13). A content+material entry also answers a content-only or material-only read. Uniform reads keep one byte each.
    // Same bytes as a fresh read (Bench IDENTITY, CACHE on and off). Hits, misses and size are logged (Cache* counters).
    public static int CacheMB = int.Parse(Environment.GetEnvironmentVariable("COSMOS_READCACHE_MB") ?? "64");
    sealed class Hit { public byte[] C, M; public byte C1, M1; public bool HasC, HasM, UniC, UniM; public int Bytes; }
    static readonly Dictionary<long, Hit> _cache = new Dictionary<long, Hit>(); static readonly Queue<long> _cacheOrder = new Queue<long>(); static long _cacheBytes;
    public static long CacheHits, CacheMisses; public static long CacheBytesNow { get { return _cacheBytes; } }
    static long CacheKey(int lod, Vector3I min, Vector3I max) { unchecked { long h = 1469598103934665603; foreach (int v in new[] { lod, min.X, min.Y, min.Z, max.X, max.Y, max.Z }) h = (h ^ v) * 1099511628211; return h; } }
    /// <summary>2026-11-10 THE GAME'S ConsiderContent (MyPlanetMaterialProvider.ReadMaterialRange, decompiled): when the request carries
    /// MyVoxelRequestFlags.ConsiderContent, a sample with no content gets NO material (255). The game's mesher reads the materials that way
    /// (MyDualContouringMesher.Calculate: the material read is ConsiderContent) and then picks each vertex's material from its cell's corners --
    /// our read gave the air samples Stone, so the mesher drew Stone at ~70 % of the near ground (Lab, the game's own mesher on our voxels:
    /// Stone 69.5 % of the vertices; with this, 0 %, the surface materials instead). Applied to the target after the read, from its content.</summary>
    /// <summary>2026-11-10 THE GAME'S DEPTH UNIT (MyPlanetMaterialProvider.GetMaterialForPosition, decompiled): a layer's Depth is counted in
    /// VOXELS OF THE LOD BEING READ (SurfaceDepth / lodSize), so a far, coarse read keeps the surface layer as many voxels thick as a near one.
    /// Ours counted metres: a coarse read's samples fell under the top layer. COSMOS_MATDEPTH_M=1: metres (the before).</summary>
    public static bool KeenDepth = Environment.GetEnvironmentVariable("COSMOS_MATDEPTH_M") != "1";
    public static int ConsiderContent(MyStorageData target, Vector3I writeOffset, Vector3I min, Vector3I max)
    {
        int n = 0;
        for (int z = min.Z; z <= max.Z; z++) for (int y = min.Y; y <= max.Y; y++) for (int x = min.X; x <= max.X; x++)
        { var q = new Vector3I(x, y, z) - min + writeOffset; int li = target.ComputeLinear(ref q); if (target.Content(li) == 0 && target.Material(li) != 255) { target.Material(li, 255); n++; } }
        return n;
    }
    public void Read(MyStorageData target, MyStorageDataTypeFlags dataType, Vector3I writeOffset, int lod, Vector3I min, Vector3I max)
    {
        bool wc = (dataType & MyStorageDataTypeFlags.Content) != 0, wm = (dataType & MyStorageDataTypeFlags.Material) != 0;
        long ck = CacheKey(lod, min, max); Hit hit = null;
        if (CacheMB > 0) lock (_cache) { if (_cache.TryGetValue(ck, out hit) && ((wc && !hit.HasC) || (wm && !hit.HasM))) hit = null; }
        if (hit != null)
        {
            int i = 0;
            for (int z = min.Z; z <= max.Z; z++) for (int y = min.Y; y <= max.Y; y++) for (int x = min.X; x <= max.X; x++, i++)
            {
                var q = new Vector3I(x, y, z) - min + writeOffset; int li = target.ComputeLinear(ref q);
                if (wc) target.Content(li, hit.UniC ? hit.C1 : hit.C[i]);
                if (wm) target.Material(li, hit.UniM ? hit.M1 : hit.M[i]);
            }
            System.Threading.Interlocked.Increment(ref CacheHits); return;
        }
        if (CacheMB > 0) System.Threading.Interlocked.Increment(ref CacheMisses);
        ReadFresh(target, dataType, writeOffset, lod, min, max);
        if (CacheMB <= 0) return;
        // keep it
        var size = max - min + Vector3I.One; int n = size.X * size.Y * size.Z; var e = new Hit { HasC = wc, HasM = wm };
        if (wc) e.C = new byte[n]; if (wm) e.M = new byte[n];
        { int i = 0; for (int z = min.Z; z <= max.Z; z++) for (int y = min.Y; y <= max.Y; y++) for (int x = min.X; x <= max.X; x++, i++) { var q = new Vector3I(x, y, z) - min + writeOffset; int li = target.ComputeLinear(ref q); if (wc) e.C[i] = target.Content(li); if (wm) e.M[i] = target.Material(li); } }
        if (wc) { e.UniC = true; for (int i = 1; i < n; i++) if (e.C[i] != e.C[0]) { e.UniC = false; break; } if (e.UniC) { e.C1 = e.C[0]; e.C = null; } }
        if (wm) { e.UniM = true; for (int i = 1; i < n; i++) if (e.M[i] != e.M[0]) { e.UniM = false; break; } if (e.UniM) { e.M1 = e.M[0]; e.M = null; } }
        e.Bytes = 64 + (e.C != null ? n : 0) + (e.M != null ? n : 0);
        lock (_cache)
        {
            Hit old; if (_cache.TryGetValue(ck, out old)) { if ((old.HasC && !e.HasC) || (old.HasM && !e.HasM)) { if (!e.HasC) { e.HasC = true; e.C = old.C; e.C1 = old.C1; e.UniC = old.UniC; } if (!e.HasM) { e.HasM = true; e.M = old.M; e.M1 = old.M1; e.UniM = old.UniM; } } _cacheBytes -= old.Bytes; }
            else _cacheOrder.Enqueue(ck);
            e.Bytes = 64 + (e.C != null ? e.C.Length : 0) + (e.M != null ? e.M.Length : 0);
            _cache[ck] = e; _cacheBytes += e.Bytes;
            while (_cacheBytes > (long)CacheMB << 20 && _cacheOrder.Count > 0) { var k0 = _cacheOrder.Dequeue(); Hit h0; if (_cache.TryGetValue(k0, out h0)) { _cacheBytes -= h0.Bytes; _cache.Remove(k0); } }
        }
    }
    void ReadFresh(MyStorageData target, MyStorageDataTypeFlags dataType, Vector3I writeOffset, int lod, Vector3I min, Vector3I max)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (_cols == null) _cols = new Dictionary<long, Col>(4096); _cols.Clear();
        double scale = 1 << lod; bool wantC = (dataType & MyStorageDataTypeFlags.Content) != 0, wantM = (dataType & MyStorageDataTypeFlags.Material) != 0;
        double colStep = Math.Max(1, scale);
        if (!OldColumns) ReadGrid(target, wantC, wantM, writeOffset, scale, colStep, min, max); else ReadOld(target, wantC, wantM, writeOffset, scale, colStep, min, max);
        Reads++; ReadMs += sw.Elapsed.TotalMilliseconds;
        // 2026-11-08 PROBE: how often the game reads the SAME cell again (same LOD and range) -- the game read 4x the cells the clipmap
        // replay does for one flight; if most are repeats, a cache of recent reads is the cure. Counted, not cached (yet).
        long rk = unchecked(((long)lod << 58) ^ ((long)min.X * 73856093L) ^ ((long)min.Y * 19349663L) ^ ((long)min.Z * 83492791L) ^ ((long)max.X << 20) ^ ((long)dataType << 54));
        lock (_seen) { if (_seen.Contains(rk)) Repeats++; else { if (_seen.Count > 400000) _seen.Clear(); _seen.Add(rk); } }
    }
    static readonly HashSet<long> _seen = new HashSet<long>(); public static long Repeats;
    void ReadOld(MyStorageData target, bool wantC, bool wantM, Vector3I writeOffset, double scale, double colStep, Vector3I min, Vector3I max)
    {
        if (_cols == null) _cols = new Dictionary<long, Col>(4096); _cols.Clear();
        for (int z = min.Z; z <= max.Z; z++) for (int y = min.Y; y <= max.Y; y++) for (int x = min.X; x <= max.X; x++)
        {
            var p = new Vector3D((x + SampleAt) * scale, (y + SampleAt) * scale, (z + SampleAt) * scale);
            var q = new Vector3I(x, y, z) - min + writeOffset; int li = target.ComputeLinear(ref q);
            var local = p - C; double dist = local.Length(); byte content, mat = Stone; double oreD = -1;
            if (dist > P.R + MaxUp + scale) content = 0;
            else if (dist < P.R + MaxDown - scale) content = 255;
            else
            {
                var d = dist > 0 ? local / dist : Vector3D.Up; var col = Column(d, colStep, scale); double h = col.H;   // 2026-11-08: the voxel at the centre has no direction (NaN broke the reads)
                double gGround = P.R + h - dist, g = gGround; oreD = gGround;                      // > 0 under the ground
                if (g > -scale && P.Caves != null) { double cs = P.Caves.Sdf(local); if (cs < g) g = cs; }   // the planned caves (2026-11-07); the walls keep the ground's layers (gGround)
                content = (byte)(MathHelper.Clamp(0.5 + g / scale, 0, 1) * 255);
                if (wantM && content > 0 && gGround < MatDepth && M != null)
                {
                    // the ground's normal from its slope: the columns one step east and north
                    double st = colStep / P.R; var e = Vector3D.CalculatePerpendicularVector(d); e.Normalize(); var n = Vector3D.Cross(d, e);
                    double he = Column(Vector3D.Normalize(d + e * st), colStep, scale).H, hn = Column(Vector3D.Normalize(d + n * st), colStep, scale).H;
                    double sx = (he - h) / colStep, sy = (hn - h) / colStep; var nrm = Vector3D.Normalize(d - e * sx - n * sy);
                    double lake = col.K == 2 || col.K == 4 ? col.W : double.NaN;
                    var tm = System.Diagnostics.Stopwatch.GetTimestamp(); mat = M.At(local, P.R + h, Math.Max(0, gGround) / (KeenDepth ? scale : 1), d, nrm, lake); MatCalls++; AddMs(ref MatMs, tm);
                }
            }
            if (wantM && Ore != null && content > 0) { double gd = oreD; if (gd >= Ore.MinStart && gd <= Math.Max(Ore.MaxEnd, Ore.DeepMax)) { byte o = Ore.At(local / Math.Max(1e-9, local.Length()), gd, local); if (o != 0) { mat = o; System.Threading.Interlocked.Increment(ref OreVoxels); } } }
            if (wantC) target.Content(li, content);
            if (wantM) target.Material(li, Remap != null ? Remap[mat] : mat);
            Voxels++;
        }
    }

    /// <summary>Test switch (StreamSim's BEFORE): the ground asked per voxel direction (rounded), with two more asks per voxel for its normal.</summary>
    public static bool OldColumns = Environment.GetEnvironmentVariable("COSMOS_OLDCOLS") != null, OldMaterials = Environment.GetEnvironmentVariable("COSMOS_OLDMATS") != null;
    public long MatCols;

    // 2026-11-07 (StreamSim: 86 % of a read was asking the ground, ~4,500 asks a 34^3 box -- the 3D rounding of the directions and the normal's
    // two extra asks a voxel). The ground is asked ONCE on a regular grid over the box's footprint (the plane touching the sphere at the box's
    // centre direction, spacing = the voxel), and each voxel takes its height bilinearly from the four nodes round it, its slope (the normal)
    // from the same cell. ~1,300 asks a box. The height at a voxel differs from a direct ask by the ground's own curvature within one voxel.
    struct Node { public float H, W; public byte K, Ok; public PlanetMaterials.Column Col; }
    public static bool EagerColumns = Environment.GetEnvironmentVariable("COSMOS_EAGERCOLS") != null;   // 2026-11-08 A/B only: OFF -- measured slower (Bench: columns 5.5 -> 9.6 ms a read, the per-voxel loop unchanged)
    [ThreadStatic] static Node[] _grid; [ThreadStatic] static double _gLod; [ThreadStatic] static Vector3I _gMin, _gMax; [ThreadStatic] static CosmosPlanet _gP; public static long GridReused;
    public static bool SharedLattice = Environment.GetEnvironmentVariable("COSMOS_LATTICE") != "0"; public static int LatRegion = 256, LatKeep = 24; public static long LatHits, LatMade;
    struct LatNode { public float H, W; public byte K; }
    sealed class Lattice { public readonly System.Collections.Concurrent.ConcurrentDictionary<long, LatNode> N = new System.Collections.Concurrent.ConcurrentDictionary<long, LatNode>(); public long Used; }
    readonly System.Collections.Concurrent.ConcurrentDictionary<long, Lattice> _lats = new System.Collections.Concurrent.ConcurrentDictionary<long, Lattice>(); long _latClock;
    Lattice LatticeFor(Vector3I ak, double scale)
    {
        long key = ((long)(ak.X & 0xFFFF) << 32) | ((long)(ak.Y & 0xFFFF) << 16) | (long)(ak.Z & 0xFFFF) | ((long)scale << 48);   // exact: no two regions share a key
        Lattice l; if (!_lats.TryGetValue(key, out l)) { l = _lats.GetOrAdd(key, _ => new Lattice()); System.Threading.Interlocked.Increment(ref LatMade);
            if (_lats.Count > LatKeep) { long oldK = 0, oldU = long.MaxValue; foreach (var kv in _lats) if (kv.Value.Used < oldU && kv.Key != key) { oldU = kv.Value.Used; oldK = kv.Key; } Lattice gone; _lats.TryRemove(oldK, out gone); } }
        l.Used = System.Threading.Interlocked.Increment(ref _latClock); return l;
    }
    void ReadGrid(MyStorageData target, bool wantC, bool wantM, Vector3I writeOffset, double scale, double colStep, Vector3I min, Vector3I max)
    {
        var bmin = new Vector3D(min) * scale - C; var bmax = new Vector3D(max + Vector3I.One) * scale - C;
        var mid = (bmin + bmax) * 0.5; var dc = mid.LengthSquared() > 0 ? Vector3D.Normalize(mid) : Vector3D.Up;
        // 2026-11-10 THE SHARED LATTICE (the Overlord: "collide at 1000 m/s and the ground is still there"; ClipSim LATENCY: a physics cell
        // read 1.5 ms, nearly all of it asking the ground ~170 times, and the cells above, below and beside it asking the same columns
        // again). The grid's frame is the centre of a region of LatRegion voxels, not of the box: every box in that region asks the ground at
        // the SAME nodes, and each node is asked once and kept (Lattice). Neighbouring cells now also take the very same heights at their
        // shared faces. COSMOS_LATTICE=0: the frame of the box itself (the old way).
        Lattice lat = null;
        if (SharedLattice && mid.LengthSquared() > 1)
        {
            double A = LatRegion * scale; var ak = new Vector3I((int)Math.Floor(mid.X / A), (int)Math.Floor(mid.Y / A), (int)Math.Floor(mid.Z / A));
            var ac = (new Vector3D(ak) + 0.5) * A; if (ac.LengthSquared() > 1) { dc = Vector3D.Normalize(ac); lat = LatticeFor(ak, scale); }
        }
        var e = Vector3D.CalculatePerpendicularVector(dc); e.Normalize(); var nn = Vector3D.Cross(dc, e);
        // the footprint on the tangent plane (gnomonic, at R): the 8 corners
        double x0 = 1e18, x1 = -1e18, y0 = 1e18, y1 = -1e18;
        for (int c = 0; c < 8; c++)
        {
            var q = new Vector3D((c & 1) != 0 ? bmax.X : bmin.X, (c & 2) != 0 ? bmax.Y : bmin.Y, (c & 4) != 0 ? bmax.Z : bmin.Z); double dz = Vector3D.Dot(q, dc);
            if (dz <= 1) { x0 = -1e18; break; }
            double gx = P.R * Vector3D.Dot(q, e) / dz, gy = P.R * Vector3D.Dot(q, nn) / dz; x0 = Math.Min(x0, gx); x1 = Math.Max(x1, gx); y0 = Math.Min(y0, gy); y1 = Math.Max(y1, gy);
        }
        int i0 = (int)Math.Floor(x0 / colStep) - 1, j0 = (int)Math.Floor(y0 / colStep) - 1, ni = (int)Math.Ceiling(x1 / colStep) + 2 - i0, nj = (int)Math.Ceiling(y1 / colStep) + 2 - j0;
        if (x0 < -1e17 || (long)ni * nj > 1 << 22) { bool was = OldColumns; OldColumnsLocal = true; ReadOld(target, wantC, wantM, writeOffset, scale, colStep, min, max); OldColumnsLocal = was; return; }   // a box round the centre: the old way
        // the game's mesher reads a cell twice -- its content, then (a mixed cell) its materials over the same range (MyDualContouringMesher.
        // Calculate, ILDump 2026-11-07) -- on the same thread: the second read keeps the first one's ground (ClipSim: half the asks)
        bool same = _grid != null && _gLod == scale && _gMin == min && _gMax == max && _gP == P;
        if (!same) { if (_grid == null || _grid.Length < ni * nj) _grid = new Node[Math.Max(ni * nj, 4096)]; Array.Clear(_grid, 0, ni * nj); _gLod = scale; _gMin = min; _gMax = max; _gP = P; } else System.Threading.Interlocked.Increment(ref GridReused);
        Func<int, int, Node> at = (i, j) =>
        {
            int ix = i + nj * 0 + ni * j; var nd = _grid[ix]; if (nd.Ok != 0) return nd;
            long lk = lat != null ? ((long)(i + i0) << 32) ^ (uint)(j + j0) : 0; LatNode ln;
            if (lat != null && lat.N.TryGetValue(lk, out ln)) { nd.H = ln.H; nd.W = ln.W; nd.K = ln.K; nd.Ok = 1; _grid[ix] = nd; System.Threading.Interlocked.Increment(ref LatHits); return nd; }
            var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var d = Vector3D.Normalize(dc + e * ((i + i0) * colStep / P.R) + nn * ((j + j0) * colStep / P.R)); double w; int k;
            nd.H = (float)P.Surface(d, scale, out w, out k); nd.W = (float)w; nd.K = (byte)k; nd.Ok = 1; _grid[ix] = nd;
            if (lat != null) lat.N.TryAdd(lk, new LatNode { H = nd.H, W = nd.W, K = nd.K });
            System.Threading.Interlocked.Increment(ref Cols); AddMs(ref ColMs, t0); return nd;
        };
        // 2026-11-07 (ClipSim with the game's numbers: a mixed cell costs ~15 ms, the native mesher 0.8 ms): the ground's own bounds under THIS
        // box -- a voxel over the highest ground (+ a voxel) is air, one under the lowest (- a voxel, - the 110 m material layers when the
        // materials are wanted, and no cave near the box) is rock, without asking the ground for its column. Exact: the content of such a
        // voxel is 0 / 255 either way (g beyond half a voxel). The caves are asked only when one is near the box.
        long tH0 = System.Diagnostics.Stopwatch.GetTimestamp();
        double bLo = double.NegativeInfinity, bHi = double.PositiveInfinity; bool cavesNear = P.Caves != null && P.Caves.Near(new BoundingBoxD(bmin, bmax));
        { var bnd = (bmax - bmin).AbsMax() > 2048 ? (BoundsCoarse ?? Bounds) : Bounds; double l0, h0; if (bnd != null && bnd.Range(new BoundingBoxD(bmin, bmax), out l0, out h0)) { bLo = l0; bHi = h0; } }
        double airOver = P.R + bHi + scale, rockUnder = cavesNear ? double.NegativeInfinity : P.R + bLo - scale - (wantM ? MatDepth : 0);
        // 2026-11-09 deep ore: the material reads go down to the deep veins where a deep deposit's footprint lies under this box
        bool deepOre = wantM && Ore != null && Ore.DeepMax > 0 && Ore.DeepUnder(new BoundingBoxD(bmin - C, bmax - C));
        if (deepOre) rockUnder = Math.Min(rockUnder, P.R + bLo - scale - Ore.DeepMax);
        AddMs(ref HeadMs, tH0);
        // 2026-11-08 (Bench: a 32^3 read 13 ms, ~5 ms of it the per-voxel loop: the box's bounds carry 12 m of slack, so in a cell on the
        // ground nearly every voxel was projected onto the columns): the columns are made first, all of them (a mixed cell uses nearly all),
        // and their OWN highest and lowest ground then bound the voxels exactly -- a voxel over the highest column (+ a voxel) is air, one under
        // the lowest (- a voxel, - the material layers when wanted; no cave near) is rock, with no projection. Exact: the bilinear ground at any
        // voxel lies between the lowest and highest of its 4 columns. Same voxels as before (Bench IDENTITY).
        if (EagerColumns)
        {
            double hMin = double.PositiveInfinity, hMax = double.NegativeInfinity;
            for (int j = 0; j < nj; j++) for (int i = 0; i < ni; i++) { var nd = at(i, j); if (nd.H < hMin) hMin = nd.H; if (nd.H > hMax) hMax = nd.H; }
            airOver = Math.Min(airOver, P.R + hMax + scale);
            if (!cavesNear) rockUnder = Math.Max(rockUnder, P.R + hMin - scale - (wantM ? (deepOre ? Ore.DeepMax : MatDepth) : 0));
        }
        // 2026-11-10 THE BRICK HIERARCHY WITH THE DISTANCE BOUND (Overlord: "Bounding Volume Hierarchy ... combining this with SDF should
        // help"; Bench before: a lod-0 read 21 ms, 14.5 ms of it the per-voxel work). The box is cut into bricks of Brick^3 voxels; each brick's
        // voxel centres lie between dMin and dMax from the planet's centre, and the ground under it (the bilinear columns its voxels can
        // sample) between hMin and hMax. The ground's signed distance is bounded by those: a brick with dMin > R + hMax + a voxel is all air
        // (content 0, the voxel's material untouched: Stone), one with dMax < R + hMin - a voxel - the material and ore depths (no cave near)
        // is all rock (255, Stone, no ore). Exact: the same bytes as the per-voxel rule (Bench IDENTITY), only the work is skipped.
        int bs = Brick, nbx = (max.X - min.X) / bs + 1, nby = (max.Y - min.Y) / bs + 1, nbz = (max.Z - min.Z) / bs + 1; byte[] bstate = null;
        long tB0 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!BricksOff)
        {
            bstate = new byte[nbx * nby * nbz];
            double depthNeed = wantM ? Math.Max(MatDepth, Ore != null ? Math.Max(Ore.MaxEnd, Ore.DeepMax) : 0) : 0;
            for (int bz = 0; bz < nbz; bz++) for (int by = 0; by < nby; by++) for (int bx = 0; bx < nbx; bx++)
            {
                int bx0 = min.X + bx * bs, by0 = min.Y + by * bs, bz0 = min.Z + bz * bs, bx1 = Math.Min(max.X, bx0 + bs - 1), by1 = Math.Min(max.Y, by0 + bs - 1), bz1 = Math.Min(max.Z, bz0 + bs - 1);
                var lo = new Vector3D((bx0 + SampleAt) * scale, (by0 + SampleAt) * scale, (bz0 + SampleAt) * scale) - C; var hi = new Vector3D((bx1 + SampleAt) * scale, (by1 + SampleAt) * scale, (bz1 + SampleAt) * scale) - C;
                double cx = Math.Max(lo.X, Math.Min(0, hi.X)), cy = Math.Max(lo.Y, Math.Min(0, hi.Y)), cz = Math.Max(lo.Z, Math.Min(0, hi.Z));
                double dMin = Math.Sqrt(cx * cx + cy * cy + cz * cz);
                double fxM = Math.Max(Math.Abs(lo.X), Math.Abs(hi.X)), fyM = Math.Max(Math.Abs(lo.Y), Math.Abs(hi.Y)), fzM = Math.Max(Math.Abs(lo.Z), Math.Abs(hi.Z));
                double dMax = Math.Sqrt(fxM * fxM + fyM * fyM + fzM * fzM);
                int k = bx + nbx * (by + nby * bz);
                if (dMin > P.R + MaxUp + scale || dMin > airOver) { bstate[k] = 1; System.Threading.Interlocked.Increment(ref BricksAir); continue; }
                if (dMax < P.R + MaxDown - scale || dMax < rockUnder) { bstate[k] = 2; System.Threading.Interlocked.Increment(ref BricksRock); continue; }
                // the columns its voxels can sample: the gnomonic footprint of the 8 corners (a linear-fractional map: its extremes are at the
                // corners), one column of margin each way
                double fx0 = 1e18, fx1 = -1e18, fy0 = 1e18, fy1 = -1e18; bool okp = true;
                for (int c = 0; c < 8 && okp; c++)
                {
                    var qv = new Vector3D((c & 1) != 0 ? hi.X : lo.X, (c & 2) != 0 ? hi.Y : lo.Y, (c & 4) != 0 ? hi.Z : lo.Z); double dz = Vector3D.Dot(qv, dc);
                    if (dz <= 1) { okp = false; break; }
                    double fx = (P.R * Vector3D.Dot(qv, e) / dz) / colStep - i0, fy = (P.R * Vector3D.Dot(qv, nn) / dz) / colStep - j0;
                    fx0 = Math.Min(fx0, fx); fx1 = Math.Max(fx1, fx); fy0 = Math.Min(fy0, fy); fy1 = Math.Max(fy1, fy);
                }
                if (!okp) continue;
                int ia = Math.Max(0, Math.Min(ni - 2, (int)Math.Floor(fx0)) - 1), ib = Math.Min(ni - 1, Math.Max(0, Math.Min(ni - 2, (int)Math.Floor(fx1))) + 2);
                int ja = Math.Max(0, Math.Min(nj - 2, (int)Math.Floor(fy0)) - 1), jb = Math.Min(nj - 1, Math.Max(0, Math.Min(nj - 2, (int)Math.Floor(fy1))) + 2);
                double hMin = double.PositiveInfinity, hMax = double.NegativeInfinity;
                for (int j = ja; j <= jb; j++) for (int i = ia; i <= ib; i++) { var nd = at(i, j); if (nd.H < hMin) hMin = nd.H; if (nd.H > hMax) hMax = nd.H; }
                if (dMin > P.R + hMax + scale) { bstate[k] = 1; System.Threading.Interlocked.Increment(ref BricksAir); continue; }
                if (!cavesNear && dMax < P.R + hMin - scale - depthNeed) { bstate[k] = 2; System.Threading.Interlocked.Increment(ref BricksRock); continue; }
                System.Threading.Interlocked.Increment(ref BricksMixed);
            }
        }
        AddMs(ref BrickMs, tB0); long tL0 = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int z = min.Z; z <= max.Z; z++) for (int y = min.Y; y <= max.Y; y++) for (int x = min.X; x <= max.X; x++)
        {
            var q = new Vector3I(x, y, z) - min + writeOffset; int li = target.ComputeLinear(ref q);
            byte content, mat = Stone; double oreD = -1;
            int bst = bstate == null ? 0 : bstate[(x - min.X) / bs + nbx * ((y - min.Y) / bs + nby * ((z - min.Z) / bs))];
            if (bst != 0)
            {
                content = bst == 1 ? (byte)0 : (byte)255;
                if (wantC) target.Content(li, content);
                if (wantM) target.Material(li, Remap != null ? Remap[mat] : mat);
                Voxels++; continue;
            }
            var local = new Vector3D((x + SampleAt) * scale, (y + SampleAt) * scale, (z + SampleAt) * scale) - C;
            double dist = local.Length();
            if (dist > P.R + MaxUp + scale || dist > airOver) content = 0;
            else if (dist < P.R + MaxDown - scale || dist < rockUnder) content = 255;
            else
            {
                double dz = Vector3D.Dot(local, dc), fx = (P.R * Vector3D.Dot(local, e) / dz) / colStep - i0, fy = (P.R * Vector3D.Dot(local, nn) / dz) / colStep - j0;
                int ci = Math.Max(0, Math.Min(ni - 2, (int)Math.Floor(fx))), cj = Math.Max(0, Math.Min(nj - 2, (int)Math.Floor(fy))); double tx = fx - ci, ty = fy - cj;
                var a00 = at(ci, cj); var a10 = at(ci + 1, cj); var a01 = at(ci, cj + 1); var a11 = at(ci + 1, cj + 1);
                double h = (a00.H * (1 - tx) + a10.H * tx) * (1 - ty) + (a01.H * (1 - tx) + a11.H * tx) * ty;
                double gGround = P.R + h - dist, g = gGround; oreD = gGround;
                if (g > -scale && cavesNear) { double cs = P.Caves.Sdf(local); if (cs < g) g = cs; }
                content = (byte)(MathHelper.Clamp(0.5 + g / scale, 0, 1) * 255);
                if (wantM && content > 0 && gGround < MatDepth && M != null && !OldMaterials)
                {
                    // 2026-11-07 (game log: 200 M material asks = 80 s): the nearest node's material column, made once (its own height, its slope
                    // from the nodes round it); a voxel takes the material at its depth from it
                    int ni0 = tx < 0.5 ? ci : ci + 1, nj0 = ty < 0.5 ? cj : cj + 1; int nx = ni0 + ni * nj0;
                    var col = _grid[nx].Col;
                    if (col == null)
                    {
                        var nd = at(ni0, nj0); var ax = at(Math.Max(0, ni0 - 1), nj0); var bx = at(Math.Min(ni - 1, ni0 + 1), nj0); var ay = at(ni0, Math.Max(0, nj0 - 1)); var by = at(ni0, Math.Min(nj - 1, nj0 + 1));
                        var dn = Vector3D.Normalize(dc + e * ((ni0 + i0) * colStep / P.R) + nn * ((nj0 + j0) * colStep / P.R));
                        double gx = (bx.H - ax.H) / (colStep * Math.Max(1, Math.Min(ni - 1, ni0 + 1) - Math.Max(0, ni0 - 1))), gy = (by.H - ay.H) / (colStep * Math.Max(1, Math.Min(nj - 1, nj0 + 1) - Math.Max(0, nj0 - 1)));
                        var nrm0 = Vector3D.Normalize(dn - e * gx - nn * gy); double lk = nd.K == 2 || nd.K == 4 ? nd.W : double.NaN;
                        var tm0 = System.Diagnostics.Stopwatch.GetTimestamp(); col = M.Stack(P.R + nd.H, dn, nrm0, lk); _grid[nx].Col = col; AddMs(ref MatMs, tm0); System.Threading.Interlocked.Increment(ref MatCols);
                    }
                    mat = col.At(Math.Max(0, gGround) / (KeenDepth ? scale : 1)); MatCalls++;
                }
                else if (wantM && content > 0 && gGround < MatDepth && M != null)
                {
                    var d = local / dist;
                    double sx = ((a10.H - a00.H) * (1 - ty) + (a11.H - a01.H) * ty) / colStep, sy = ((a01.H - a00.H) * (1 - tx) + (a11.H - a10.H) * tx) / colStep;
                    var nrm = Vector3D.Normalize(d - e * sx - nn * sy);
                    var near = tx < 0.5 ? (ty < 0.5 ? a00 : a01) : (ty < 0.5 ? a10 : a11);   // water and kind: the nearest node's
                    double lake = near.K == 2 || near.K == 4 ? near.W : double.NaN;
                    var tm = System.Diagnostics.Stopwatch.GetTimestamp(); mat = M.At(local, P.R + h, Math.Max(0, gGround) / (KeenDepth ? scale : 1), d, nrm, lake); MatCalls++; AddMs(ref MatMs, tm);
                }
            }
            if (wantM && Ore != null && content > 0) { double gd = oreD; if (gd >= Ore.MinStart && gd <= Math.Max(Ore.MaxEnd, Ore.DeepMax)) { byte o = Ore.At(local / Math.Max(1e-9, local.Length()), gd, local); if (o != 0) { mat = o; System.Threading.Interlocked.Increment(ref OreVoxels); } } }
            if (wantC) target.Content(li, content);
            if (wantM) target.Material(li, Remap != null ? Remap[mat] : mat);
            Voxels++;
        }
        AddMs(ref LoopMs, tL0);
    }
    [ThreadStatic] static bool OldColumnsLocal;
    public static double BrickMs, LoopMs, HeadMs;
    // 2026-11-10 WHERE A VOXEL'S SAMPLE IS (measured): the game samples voxel x of a LOD at x * lodSize (MyPlanetShapeProvider.ReadContentRange:
    // minInLod * lodVoxelSize, decompiled) and its native mesher puts the surface at the sample index (Lab tool nmesh: VRage.Native.dll's own
    // IsoMesher under wine, a plane at 10.3 -> vertices at 10.375). We sampled at (x + 0.5) * lodSize, so the ground the player SEES stood
    // half a voxel off our function on every axis (EditCheck with the game's convention: median 0.40 m, max 0.96 m at 1 m; 4 m per axis at
    // LOD 3) -- Hydro's bed (from the planet's shape) and the Lab (which draws the function) then disagreed with the drawn ground.
    public static double SampleAt = Environment.GetEnvironmentVariable("COSMOS_HALFVOXEL") == "1" ? 0.5 : 0.0;   // A/B only: the old half-voxel samples
    public static int Brick = 8; public static bool BricksOff = Environment.GetEnvironmentVariable("COSMOS_NOBRICKS") != null;   // the switch: the Bench A/B only
    public static long BricksAir, BricksRock, BricksMixed;
}

#if !COSMOS_PLUGIN
/// <summary>AsteroidLab's storage provider over CosmosVoxels (offline only: the plugin uses the game's own planet provider and patches it).</summary>
sealed class CosmosProvider : IMyStorageDataProvider
{
    public CosmosVoxels V;
    public int SerializedSize { get { return 0; } }
    public void WriteTo(Stream s) { }
    public void ReadFrom(int v, Stream s, int size, ref bool old) { }
    public void ReadRange(MyStorageData target, MyStorageDataTypeFlags dataType, ref Vector3I writeOffset, int lod, ref Vector3I min, ref Vector3I max)
    {
        if (Classifying)
        {
            // the plain overload too (the game's storage uses it for some reads): as the plugin's planet provider, which turns it into a request
            double scale = 1 << lod; int cls = V.Classify(new BoundingBoxD(new Vector3D(min) * scale, new Vector3D(max + 1) * scale), scale, (dataType & MyStorageDataTypeFlags.Material) != 0); PlainCalls++;
            if (cls != 2) { if ((dataType & MyStorageDataTypeFlags.Content) != 0) target.BlockFill(MyStorageDataTypeEnum.Content, writeOffset, max - min + writeOffset, (byte)(cls == 0 ? 0 : 255)); if ((dataType & MyStorageDataTypeFlags.Material) != 0) target.BlockFill(MyStorageDataTypeEnum.Material, writeOffset, max - min + writeOffset, (byte)(cls == 0 ? 255 : V.Stone)); return; }
        }
        V.Read(target, dataType, writeOffset, lod, min, max);
    }
    public static long PlainCalls;
    /// <summary>Classifying: as the plugin's ReadRangePrefix / IntersectBoxPrefix (ClipSim) -- air and rock boxes answered with flags, not read.</summary>
    public bool Classifying;
    public void ReadRange(ref MyVoxelDataRequest req, bool detectOnly)
    {
        if (!Classifying) { if (detectOnly) return; V.Read(req.Target, req.RequestedData, req.Offset, req.Lod, req.MinInLod, req.MaxInLod); return; }
        double scale = 1 << req.Lod; var box = new BoundingBoxD(new Vector3D(req.MinInLod) * scale, new Vector3D(req.MaxInLod + 1) * scale); int cls = V.Classify(box, scale, (req.RequestedData & MyStorageDataTypeFlags.Material) != 0);
        var flags = req.RequestFlags & ~(MyVoxelRequestFlags.EmptyData | MyVoxelRequestFlags.FullContent | MyVoxelRequestFlags.ContentChecked | MyVoxelRequestFlags.ContentCheckedDeep);
        bool check = (req.RequestFlags & MyVoxelRequestFlags.ContentChecked) != 0; bool wantC = (req.RequestedData & MyStorageDataTypeFlags.Content) != 0, wantM = (req.RequestedData & MyStorageDataTypeFlags.Material) != 0;
        if (cls == 0) { req.Flags = flags | MyVoxelRequestFlags.EmptyData | (check ? MyVoxelRequestFlags.ContentChecked | MyVoxelRequestFlags.ContentCheckedDeep : 0); if (!detectOnly) { if (wantC) req.Target.BlockFill(MyStorageDataTypeEnum.Content, req.Offset, req.MaxInLod - req.MinInLod + req.Offset, 0); if (wantM) req.Target.BlockFill(MyStorageDataTypeEnum.Material, req.Offset, req.MaxInLod - req.MinInLod + req.Offset, 255); } }
        else if (cls == 1) { req.Flags = flags | MyVoxelRequestFlags.FullContent | (check ? MyVoxelRequestFlags.ContentChecked | MyVoxelRequestFlags.ContentCheckedDeep : 0); if (!detectOnly) { if (wantC) req.Target.BlockFill(MyStorageDataTypeEnum.Content, req.Offset, req.MaxInLod - req.MinInLod + req.Offset, 255); if (wantM) req.Target.BlockFill(MyStorageDataTypeEnum.Material, req.Offset, req.MaxInLod - req.MinInLod + req.Offset, V.Stone); } }
        else { req.Flags = flags; if (!detectOnly) V.Read(req.Target, req.RequestedData, req.Offset, req.Lod, req.MinInLod, req.MaxInLod); }
    }
    public void DebugDraw(ref MatrixD m) { }
    public void ReindexMaterials(Dictionary<byte, byte> map) { }
    public ContainmentType Intersect(BoundingBoxI box, int lod) { if (!Classifying) return ContainmentType.Intersects; int c = V.Classify(new BoundingBoxD(new Vector3D(box.Min), new Vector3D(box.Max)), 1, false); return c == 0 ? ContainmentType.Disjoint : c == 1 ? ContainmentType.Contains : ContainmentType.Intersects; }
    public bool Intersect(ref LineD line, out double a, out double b) { a = 0; b = 0; return false; }
    public void Close() { }
    public void PostProcess(VrVoxelMesh mesh, MyStorageDataTypeFlags t) { }
}
#endif
