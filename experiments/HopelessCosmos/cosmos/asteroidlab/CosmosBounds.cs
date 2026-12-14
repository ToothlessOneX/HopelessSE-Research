// CosmosBounds.cs (2026-11-07). HOPELESS COSMOS: the ground's lowest and highest points under any box -- so the game is told at once that a
// box is all air or all rock, and neither reads nor meshes it. Game-free (the plugin and AsteroidLab).
// Why: StreamSim (2026-11-07) -- the only test was a shell round the whole planet (the plan's lowest and highest +-160 m, 2-3 km thick), so
// every box near the ground was read voxel by voxel: on the ground 3,400 boxes, 26 s on one thread, 86 % of it asking the ground's height
// for air and rock boxes. Keen's own planets answer this from a min/max pyramid over their height maps (MyHeightmapFace); this is ours.
//   cells    each cube face (equal-angle) cut into CELL_M cells; a cell's min and max = the ground (Surface at CELL_M, smooth) at its corners and
//            centre, widened by SLACK -- what the ground does between the samples (finer relief, river cuts, lifts). SLACK is MEASURED
//            (StreamSim --bounds: dense samples against the cell's bound), not reasoned.
//   blocks   BLOCK x BLOCK cells, built when first asked (thread-safe), with their own min/max for big boxes
using System; using System.Threading; using VRageMath;

sealed class CosmosBounds
{
    // two grids (CosmosVoxels picks by the box's size): FINE 32 m cells sampled at the 1 m voxel -- slack MEASURED max 5.4 m (--boundslack
    // 2026-11-07, 2000 land cells x 300 points, reads at 1/4/32/128 m voxels) -> 12 m; COARSE 128 m cells sampled at 128 m -- max 12.2 m -> 25 m.
    // (One 32 m grid for every box built 1,455 blocks in 16 s for the big far boxes: StreamSim.)
    public readonly double CELL_M, SAMPLE_VOX, SLACK; public const int BLOCK = 32;
    public static double FINE_M = 32, FINE_VOX = 1, FINE_SLACK = 12, COARSE_M = 128, COARSE_VOX = 128, COARSE_SLACK = 25;
    //   // m. MEASURED 2026-11-07 (--boundslack, 3000 land cells x 400 points x voxels 1/4/32 m): past the samples median 0.0, p99 1.8, p99.9 14.1, max 21.2 m; ~2x the max (GAME CHOICE); StreamSim reads the shortcut boxes back (SS_CHECK)
    readonly CosmosPlanet P; readonly int NC, NB;                      // cells and blocks a face edge
    readonly float[][] _min, _max; readonly float[] _bmin, _bmax; readonly int[] _state;
    readonly float[][] _slope; readonly float[] _bslope;   // 2026-11-10 the steepest sampled slope of each cell and block (|grad h|, m/m)
    public static double SLOPE_FACTOR = 2.5;   // between the samples the ground can be steeper; MEASURED by CcdCheck: needed 1.82 (seed 1), 2.11 (seed 2), 1.76 (seed 1, tiles) -> 2.5; first measured on seed 1 (3.0 gave 54 % step efficiency and 32 grazing cap hits of 133; 2.0: 0 tunnels, 6 cap hits at cap 128)
    public long Built, BuildTicks;

    public CosmosBounds(CosmosPlanet p, double cellM, double sampleVox, double slack)
    {
        P = p; CELL_M = cellM; SAMPLE_VOX = sampleVox; SLACK = slack; NC = (int)Math.Ceiling(Math.PI / 2 * p.R / CELL_M); NB = (NC + BLOCK - 1) / BLOCK; NC = NB * BLOCK;
        _slope = new float[6 * NB * NB][]; _bslope = new float[6 * NB * NB];
        _min = new float[6 * NB * NB][]; _max = new float[6 * NB * NB][]; _bmin = new float[6 * NB * NB]; _bmax = new float[6 * NB * NB]; _state = new int[6 * NB * NB];
    }

    // equal-angle cube map: a direction to (face, u, v) in [-1, 1] and back
    static void ToFace(Vector3D d, out int f, out double u, out double v)
    {
        double ax = Math.Abs(d.X), ay = Math.Abs(d.Y), az = Math.Abs(d.Z); double a, b, m;
        if (ax >= ay && ax >= az) { f = d.X > 0 ? 0 : 1; m = ax; a = d.Y; b = d.Z; }
        else if (ay >= az) { f = d.Y > 0 ? 2 : 3; m = ay; a = d.X; b = d.Z; }
        else { f = d.Z > 0 ? 4 : 5; m = az; a = d.X; b = d.Y; }
        u = Math.Atan(a / m) * 4 / Math.PI; v = Math.Atan(b / m) * 4 / Math.PI;
    }
    static Vector3D FromFace(int f, double u, double v)
    {
        double a = Math.Tan(u * Math.PI / 4), b = Math.Tan(v * Math.PI / 4); Vector3D d;
        switch (f) { case 0: d = new Vector3D(1, a, b); break; case 1: d = new Vector3D(-1, a, b); break; case 2: d = new Vector3D(a, 1, b); break; case 3: d = new Vector3D(a, -1, b); break; case 4: d = new Vector3D(a, b, 1); break; default: d = new Vector3D(a, b, -1); break; }
        return Vector3D.Normalize(d);
    }

    // 2026-11-10 (Bench: a lod-0 read 28 ms, 17 ms of it building a block of these bounds on first touch -- under ONE lock for the whole
    // planet, so every mesher thread that wanted any unbuilt block waited for the one being built): a lock per block, and blocks are built
    // AHEAD of moving entities on a background thread (Prefetch), so a read finds them ready. The same numbers either way (Bench IDENTITY).
    object[] _locks;
    object LockOf(int id)
    {
        if (_locks == null) Interlocked.CompareExchange(ref _locks, new object[_state.Length], null);
        var l = Volatile.Read(ref _locks[id]); if (l != null) return l;
        Interlocked.CompareExchange(ref _locks[id], new object(), null); return _locks[id];
    }
    public static bool GlobalLock = Environment.GetEnvironmentVariable("COSMOS_BOUNDS_GLOBALLOCK") != null;   // A/B only: the old single lock
    public long BuiltAhead, BuiltOnRead;
    [ThreadStatic] static bool _ahead;
    void Build(int id)
    {
        if (Volatile.Read(ref _state[id]) == 2) return;
        lock (GlobalLock ? (_min.SyncRoot ?? this) : LockOf(id))
        {
            if (_state[id] == 2) return;
            if (_ahead) Interlocked.Increment(ref BuiltAhead); else Interlocked.Increment(ref BuiltOnRead);
            var t0 = DateTime.UtcNow.Ticks;
            int f = id / (NB * NB), bj = (id / NB) % NB, bi = id % NB; int S = BLOCK * 2 + 1;   // samples: corners and centres (half-cell steps)
            var h = new double[S * S]; double w; int k;
            for (int j = 0; j < S; j++) for (int i = 0; i < S; i++)
            {
                double u = (bi * BLOCK + i * 0.5) / NC * 2 - 1, v = (bj * BLOCK + j * 0.5) / NC * 2 - 1;
                h[i + S * j] = P.Surface(FromFace(f, u, v), SAMPLE_VOX, out w, out k);
            }
            var mn = new float[BLOCK * BLOCK]; var mx = new float[BLOCK * BLOCK]; float bmn = float.MaxValue, bmx = float.MinValue; var sl = new float[BLOCK * BLOCK];
            double half = CELL_M * 0.5 * (P.R + 0) / P.R;   // the samples' spacing on the ground (m)
            for (int cj = 0; cj < BLOCK; cj++) for (int ci = 0; ci < BLOCK; ci++)
            {
                double lo = double.MaxValue, hi = double.MinValue;
                for (int dj = 0; dj <= 2; dj++) for (int di = 0; di <= 2; di++) { double x = h[(ci * 2 + di) + S * (cj * 2 + dj)]; if (x < lo) lo = x; if (x > hi) hi = x; }
                mn[ci + BLOCK * cj] = (float)(lo - SLACK); mx[ci + BLOCK * cj] = (float)(hi + SLACK);
                // 2026-11-10 (the Overlord: the true distance on a slope is (h - y) / sqrt(1 + |grad h|^2), with the steepest slope of the area):
                // the cell's steepest sampled slope, times SLOPE_FACTOR for what lies between the samples (MEASURED: CcdCheck)
                double smax = 0;
                for (int dj = 0; dj <= 2; dj++) for (int di = 0; di <= 2; di++)
                {
                    double x = h[(ci * 2 + di) + S * (cj * 2 + dj)];
                    if (di < 2) smax = Math.Max(smax, Math.Abs(h[(ci * 2 + di + 1) + S * (cj * 2 + dj)] - x) / half);
                    if (dj < 2) smax = Math.Max(smax, Math.Abs(h[(ci * 2 + di) + S * (cj * 2 + dj + 1)] - x) / half);
                }
                sl[ci + BLOCK * cj] = (float)smax;
                bmn = Math.Min(bmn, mn[ci + BLOCK * cj]); bmx = Math.Max(bmx, mx[ci + BLOCK * cj]);
            }
            _slope[id] = sl; float bsl = 0; foreach (var x in sl) bsl = Math.Max(bsl, x); _bslope[id] = bsl;
            _min[id] = mn; _max[id] = mx; _bmin[id] = bmn; _bmax[id] = bmx; Built++; BuildTicks += DateTime.UtcNow.Ticks - t0;
            Volatile.Write(ref _state[id], 2);
        }
    }

    /// <summary>Builds, on the caller's thread (a background worker), every block within radius metres (on the ground) of direction d.
    /// Returns how many it built.</summary>
    public int BuildAround(Vector3D d, double radius)
    {
        int f; double u, v; ToFace(Vector3D.Normalize(d), out f, out u, out v);
        double cells = radius / CELL_M; int ci = (int)Math.Floor((u + 1) / 2 * NC), cj = (int)Math.Floor((v + 1) / 2 * NC), r = (int)Math.Ceiling(cells);
        int b0 = Math.Max(0, (ci - r) / BLOCK), b1 = Math.Min(NB - 1, (ci + r) / BLOCK), c0 = Math.Max(0, (cj - r) / BLOCK), c1 = Math.Min(NB - 1, (cj + r) / BLOCK), n = 0;
        _ahead = true;
        try { for (int bj = c0; bj <= c1; bj++) for (int bi = b0; bi <= b1; bi++) { int id = f * NB * NB + bj * NB + bi; if (Volatile.Read(ref _state[id]) != 2) { Build(id); n++; } } }
        finally { _ahead = false; }
        return n;
    }

    /// <summary>Builds every block not built yet (a background thread; the coarse grid: 3,174 blocks for a 60 km planet).</summary>
    public int BuildAll() { int n = 0; _ahead = true; try { for (int id = 0; id < _state.Length; id++) if (Volatile.Read(ref _state[id]) != 2) { Build(id); n++; } } finally { _ahead = false; } return n; }

    /// <summary>The ground's bounds (m over R) under the directions of a box (centre-relative metres). False: the box is too wide to say
    /// (over a quarter of the planet, or over a cube face's edge) -- ask the voxels.</summary>
    public bool Range(BoundingBoxD box, out double lo, out double hi) { double s; return Range(box, out lo, out hi, out s); }
    /// <summary>As Range, and the steepest slope under the box (times SLOPE_FACTOR): the Lipschitz bound of the height there.</summary>
    public bool Range(BoundingBoxD box, out double lo, out double hi, out double slope)
    {
        lo = double.MaxValue; hi = double.MinValue; slope = 0;
        // the box's directions: its 8 corners give the face range (a box under a quarter of R wide bulges less than its own size)
        int f0 = -1; double u0 = 9, u1 = -9, v0 = 9, v1 = -9;
        for (int c = 0; c < 8; c++)
        {
            var q = new Vector3D((c & 1) != 0 ? box.Max.X : box.Min.X, (c & 2) != 0 ? box.Max.Y : box.Min.Y, (c & 4) != 0 ? box.Max.Z : box.Min.Z);
            if (q.LengthSquared() < 1) return false; int f; double u, v; ToFace(Vector3D.Normalize(q), out f, out u, out v);
            if (f0 < 0) f0 = f; else if (f != f0) return false;
            u0 = Math.Min(u0, u); u1 = Math.Max(u1, u); v0 = Math.Min(v0, v); v1 = Math.Max(v1, v);
        }
        if ((box.Max - box.Min).Length() > P.R / 4) return false;
        // the box's faces bulge out of the corners' span by at most its size against R; one cell more each way covers it
        int i0 = Math.Max(0, (int)Math.Floor((u0 + 1) / 2 * NC) - 1), i1 = Math.Min(NC - 1, (int)Math.Floor((u1 + 1) / 2 * NC) + 1);
        int j0 = Math.Max(0, (int)Math.Floor((v0 + 1) / 2 * NC) - 1), j1 = Math.Min(NC - 1, (int)Math.Floor((v1 + 1) / 2 * NC) + 1);
        for (int bj = j0 / BLOCK; bj <= j1 / BLOCK; bj++) for (int bi = i0 / BLOCK; bi <= i1 / BLOCK; bi++)
        {
            int id = f0 * NB * NB + bj * NB + bi; Build(id);
            int ci0 = Math.Max(i0, bi * BLOCK), ci1 = Math.Min(i1, bi * BLOCK + BLOCK - 1), cj0 = Math.Max(j0, bj * BLOCK), cj1 = Math.Min(j1, bj * BLOCK + BLOCK - 1);
            if (ci0 == bi * BLOCK && cj0 == bj * BLOCK && ci1 == bi * BLOCK + BLOCK - 1 && cj1 == bj * BLOCK + BLOCK - 1) { lo = Math.Min(lo, _bmin[id]); hi = Math.Max(hi, _bmax[id]); slope = Math.Max(slope, _bslope[id] * SLOPE_FACTOR); continue; }
            var mn = _min[id]; var mx = _max[id]; var sl = _slope[id];
            for (int cj = cj0; cj <= cj1; cj++) for (int ci = ci0; ci <= ci1; ci++) { int c = (ci - bi * BLOCK) + BLOCK * (cj - bj * BLOCK); if (mn[c] < lo) lo = mn[c]; if (mx[c] > hi) hi = mx[c]; if (sl[c] * SLOPE_FACTOR > slope) slope = sl[c] * SLOPE_FACTOR; }
        }
        return true;
    }

    /// <summary>For the slack measurement: a random cell's own bound (without SLACK) and a direction inside it.</summary>
    public void CellOf(Vector3D d, out double lo, out double hi)
    {
        int f; double u, v; ToFace(d, out f, out u, out v); int ci = Math.Min(NC - 1, (int)Math.Floor((u + 1) / 2 * NC)), cj = Math.Min(NC - 1, (int)Math.Floor((v + 1) / 2 * NC));
        int id = f * NB * NB + (cj / BLOCK) * NB + ci / BLOCK; Build(id); int c = (ci % BLOCK) + BLOCK * (cj % BLOCK); lo = _min[id][c] + SLACK; hi = _max[id][c] - SLACK;
    }
}
