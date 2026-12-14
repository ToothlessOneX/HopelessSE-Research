// GroundBricks.cs (2026-11-10, the Overlord's lists: 18:28 item 3, 18:32 items 6, 7, 10). Game-free.
//
// SDF BRICKS where the height field fails (caves, overhangs, tunnels, edits): 8 x 8 x 8 samples (Step m apart; neighbours share their
// face samples) of the TRUE distance to the ground (> 0 air), kept as 16-bit FIXED POINT (1/2048 m, +-16 m) and read with an INTEGER
// trilinear, so every machine that builds the same brick reads the same numbers (multiplayer: no float drift between clients).
//   BUILD (JUMP FLOODING, the GPU algorithm, run here on the CPU): the ground's sign (GroundSdf.At: the generator, the caves, the edit list)
//   on the brick grid plus an apron of Apron samples; seeds = the surface points where the sign changes along a grid edge (linear, sub-voxel);
//   JFA passes k = N/2 .. 1, then one more pass of 1 (JFA+1). The distance to the nearest seed is exact for a point whose nearest seed is no
//   farther than the apron's edge from it; any other point keeps the open-terrain lower bound (GroundSdf.SafeDistance), so the brick never
//   says "farther" than the ground is.
//   USE: d(p) = the brick where one covers p, else the height bound. The brick is baked from the whole function (cuts, fills, caves), so
//   inside its box it REPLACES the height bound; min(dHeight, dVoxel) is the case of a solid added (fill, overhang): the brick already holds it.
// DOUBLE BUFFERED: a brick is rebuilt into a NEW array (a worker; the GPU later) while readers keep the old one; the swap is one reference
//   store, so a reader sees the old brick or the new one, never half of one. An edit marks the bricks it touches dirty; Rebuild drains the list.
// THE BVH over the bricks' boxes is REFIT on change (only the boxes on the path to the root), never rebuilt, and a query STARTS FROM A HINT
//   (the leaf the same body's last query ended in, temporal coherence): it climbs only until a node holds the whole query box.
// A trilinear brick is not exactly 1-Lipschitz, so sweeps keep GroundSdf.StepScale (CcdCheck BRICKS measures the tunnel rate with bricks).
using System; using System.Collections.Generic; using System.Threading; using VRageMath;

sealed class GroundBricks
{
    public const int B = 8; public const double Unit = 1.0 / 2048; public readonly double Step; public readonly int Apron;
    sealed class Brick { public Vector3D Min; public short[] D; public int Version; }
    readonly GroundSdf G; readonly object _lk = new object();
    readonly Dictionary<long, Brick> _map = new Dictionary<long, Brick>();
    readonly Dictionary<long, Vector3I> _dirty = new Dictionary<long, Vector3I>();
    public static bool Lipschitz = Environment.GetEnvironmentVariable("BRICKS_RAW") != "1";   // BRICKS_RAW=1: the plain read (the before)
    public Action<short[]> BeforeSwap;   // the check's witness: every array that will be swapped in, seen before any reader can
    public long TicksEmpty, TicksSample, TicksJfa, TicksFinish;   // the bake's parts (Stopwatch ticks): where a GPU would help
    public long Empty, FeatureCapped, Builds, Reads, HintHits, HintClimbs, RootWalks, ExactSamples, BoundSamples; public double BuildMs;
    public GroundBricks(GroundSdf g, double step = 0.25, int apron = 4) { G = g; Step = step; Apron = apron; }
    public double Span { get { return Step * (B - 1); } }
    static long Key(long x, long y, long z) { return (x & 0x1FFFFF) | ((y & 0x1FFFFF) << 21) | ((z & 0x1FFFFF) << 42); }
    void Cell(Vector3D p, out long x, out long y, out long z) { double s = Span; x = (long)Math.Floor(p.X / s); y = (long)Math.Floor(p.Y / s); z = (long)Math.Floor(p.Z / s); }

    /// <summary>Marks every brick a box touches dirty (an edit's box, a cave near the surface). Rebuild builds them.</summary>
    public int MarkDirty(BoundingBoxD box)
    {
        long x0, y0, z0, x1, y1, z1; Cell(box.Min, out x0, out y0, out z0); Cell(box.Max, out x1, out y1, out z1); int n = 0;
        lock (_lk) for (long z = z0; z <= z1; z++) for (long y = y0; y <= y1; y++) for (long x = x0; x <= x1; x++) { _dirty[Key(x, y, z)] = new Vector3I((int)x, (int)y, (int)z); n++; }
        return n;
    }
    public int DirtyCount { get { lock (_lk) return _dirty.Count; } }

    /// <summary>Builds every dirty brick into a NEW array, then swaps each in. Safe to run on a worker while readers read. Returns how many.</summary>
    public int Rebuild()
    {
        List<KeyValuePair<long, Vector3I>> todo; lock (_lk) { todo = new List<KeyValuePair<long, Vector3I>>(_dirty); _dirty.Clear(); }
        // neighbours one after another, so the lattice cache stays small and warm
        todo.Sort((a, b) => a.Value.Z != b.Value.Z ? a.Value.Z.CompareTo(b.Value.Z) : a.Value.Y != b.Value.Y ? a.Value.Y.CompareTo(b.Value.Y) : a.Value.X.CompareTo(b.Value.X));
        _lat = LatticeCache ? new Dictionary<long, double>() : null;
        try { return RebuildCore(todo); } finally { _lat = null; }
    }
    int RebuildCore(List<KeyValuePair<long, Vector3I>> todo)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var kv in todo)
        {
            var mn = new Vector3D(kv.Value.X, kv.Value.Y, kv.Value.Z) * Span; var d = Bake(mn);
            Brick old; lock (_lk) _map.TryGetValue(kv.Key, out old);
            if (d == null) { if (old != null) { lock (_lk) _map.Remove(kv.Key); RemoveLeaf(kv.Key); } Interlocked.Increment(ref Empty); continue; }   // no surface in it: the height bound serves
            var hook = BeforeSwap; if (hook != null) hook(d);
            var nb = new Brick { Min = mn, D = d, Version = old != null ? old.Version + 1 : 1 };
            lock (_lk) _map[kv.Key] = nb;   // THE SWAP: one reference; readers holding 'old' finish on it
            Interlocked.Increment(ref Builds); Refit(kv.Key, nb);
        }
        BuildMs += sw.Elapsed.TotalMilliseconds;
        return todo.Count;
    }

    /// <summary>Jump flooding over the brick plus its apron; returns the quantized distances (> 0 air).</summary>
    short[] Bake(Vector3D mn)
    {
        long q0 = System.Diagnostics.Stopwatch.GetTimestamp();
        // EMPTY TEST first (most bricks a box touches hold no surface): the signs at the brick's own samples and the nearest exact feature
        {
            bool any = false, first = true, s0 = false; for (int z = 0; z < B && !any; z++) for (int y = 0; y < B && !any; y++) for (int x = 0; x < B && !any; x++) { bool s = Lat(mn, x, y, z) > 0; if (first) { s0 = s; first = false; } else if (s != s0) any = true; }
            double half = Span * 0.8661; if (!any && G.FeatureDistance(mn + new Vector3D(Span / 2), half + Step) > half + Step * 0.5) { Interlocked.Add(ref TicksEmpty, System.Diagnostics.Stopwatch.GetTimestamp() - q0); return null; }
        }
        long q1 = System.Diagnostics.Stopwatch.GetTimestamp(); Interlocked.Add(ref TicksEmpty, q1 - q0);
        int N = B + 2 * Apron; var o = mn - new Vector3D(Apron * Step); var g = new double[N * N * N];
        for (int z = 0; z < N; z++) for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) g[x + N * (y + N * z)] = -Lat(o, x, y, z);   // > 0 air
        long q2 = System.Diagnostics.Stopwatch.GetTimestamp(); Interlocked.Add(ref TicksSample, q2 - q1);
        Vector3D[] seed; bool[] has;
        if (UseJfa)
        {
            // the GPU when the plugin has one (GpuFlood: the same seeds and floods, run as two compute kernels); its first bricks are
            // flooded on the CPU too and compared (the self-check); the CPU floods whenever the GPU does not answer
            if (GpuFloodFn != null && GpuFloodFn(g, N, o, Step, out seed, out has))
            {
                Interlocked.Increment(ref GpuBricks);
                if (GpuNeedCheck != null && GpuNeedCheck()) { Vector3D[] cs; bool[] ch; JumpFlood(o, N, g, out cs, out ch); GpuCheck?.Invoke(seed, has, cs, ch, o, N, Step, Apron); }
            }
            else JumpFlood(o, N, g, out seed, out has);
        }
        else
        {   // THE EXACT NEAREST CROSSING, by rings (BRICKS_RING=1; measured SLOWER than the flood on the CPU, 36 s against 11 s: kept as the exact reference). Every crossing is kept at
            // the lower grid point of its edge (within one step of it); an inner sample searches the grid points ring by ring and stops once the
            // best found is no farther than the next ring can be ((r - 1) steps). Only the 512 inner samples are searched; the jump flooding
            // floods all N^3 padded points five times. Exact, not the flood's approximation.
            var cr = new List<Vector3D>[N * N * N];
            for (int z = 0; z < N; z++) for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
            {
                int ii = x + N * (y + N * z); double ga = g[ii]; var pi = o + new Vector3D(x, y, z) * Step;
                for (int a = 0; a < 3; a++)
                {
                    int xx = x + (a == 0 ? 1 : 0), yy = y + (a == 1 ? 1 : 0), zz = z + (a == 2 ? 1 : 0); if (xx >= N || yy >= N || zz >= N) continue;
                    double gb = g[xx + N * (yy + N * zz)]; if ((ga > 0) == (gb > 0)) continue;
                    double t = ga / (ga - gb); (cr[ii] ?? (cr[ii] = new List<Vector3D>(3))).Add(pi + new Vector3D(a == 0 ? 1 : 0, a == 1 ? 1 : 0, a == 2 ? 1 : 0) * (Step * t));
                }
            }
            seed = new Vector3D[N * N * N]; has = new bool[N * N * N];
            for (int z = Apron; z < Apron + B; z++) for (int y = Apron; y < Apron + B; y++) for (int x = Apron; x < Apron + B; x++)
            {
                int ii = x + N * (y + N * z); var p = o + new Vector3D(x, y, z) * Step; double best = double.MaxValue; Vector3D bp = Vector3D.Zero;
                for (int r = 0; r < N; r++)
                {
                    for (int dz = -r; dz <= r; dz++) for (int dy = -r; dy <= r; dy++) for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Max(Math.Abs(dy), Math.Abs(dz))) != r) continue;
                        int qx = x + dx, qy = y + dy, qz = z + dz; if (qx < 0 || qy < 0 || qz < 0 || qx >= N || qy >= N || qz >= N) continue;
                        var l = cr[qx + N * (qy + N * qz)]; if (l == null) continue;
                        foreach (var c in l) { double dd = (c - p).LengthSquared(); if (dd < best) { best = dd; bp = c; } }
                    }
                    double reach = r * Step; if (best <= reach * reach) break;   // ring r + 1 holds nothing nearer than r steps
                }
                if (best < double.MaxValue) { seed[ii] = bp; has[ii] = true; }
            }
        }
        long q3 = System.Diagnostics.Stopwatch.GetTimestamp(); Interlocked.Add(ref TicksJfa, q3 - q2);
        var res = new short[B * B * B]; var lo = o; var hi = o + new Vector3D((N - 1) * Step);
        for (int z = 0; z < B; z++) for (int y = 0; y < B; y++) for (int x = 0; x < B; x++)
        {
            int i = (x + Apron) + N * ((y + Apron) + N * (z + Apron)); var p = o + new Vector3D(x + Apron, y + Apron, z + Apron) * Step;
            double edge = Math.Min(Math.Min(Math.Min(p.X - lo.X, hi.X - p.X), Math.Min(p.Y - lo.Y, hi.Y - p.Y)), Math.Min(p.Z - lo.Z, hi.Z - p.Z));
            double dist, sg = g[i] > 0 ? 1 : -1;
            if (has[i] && (seed[i] - p).Length() <= edge) { dist = sg * (seed[i] - p).Length(); Interlocked.Increment(ref ExactSamples); }
            else
            {   // no seed within the apron's edge: every surface point inside the padded box is at least 'edge' away (the nearest seed is
                // farther), every one outside it too; the height bound is a lower bound as well -> the larger of the two lower bounds
                double sd = -G.SafeDistanceOpen(p, 1); dist = sg * Math.Max(edge, (sd > 0) == (sg > 0) ? Math.Abs(sd) : 0); Interlocked.Increment(ref BoundSamples);
            }
            // a feature thinner than the spacing (a 20 cm wall between samples) has no sign change to seed it: the exact edit / cave distance caps it
            double fd = G.FeatureDistance(p, Math.Abs(dist) + Step); if (fd < Math.Abs(dist)) { dist = sg * fd; Interlocked.Increment(ref FeatureCapped); }
            res[x + B * (y + B * z)] = Q(dist);
        }
        Interlocked.Add(ref TicksFinish, System.Diagnostics.Stopwatch.GetTimestamp() - q3);
        return res;
    }
    /// <summary>The jump flooding (Rong & Tan 2006; JFA, then one more pass of 1): the GPU's algorithm, the default (measured faster than the exact rings).</summary>
    void JumpFlood(Vector3D o, int N, double[] g, out Vector3D[] seed, out bool[] has)
    {
        // seeds: the zero crossings along the grid's edges, each given to both ends' cells
        seed = new Vector3D[N * N * N]; has = new bool[N * N * N]; var sd0 = seed; var hs0 = has;
        Action<int, Vector3D, Vector3D> offer = (i, at, p) => { double dd = (at - p).LengthSquared(); if (!hs0[i] || dd < (sd0[i] - p).LengthSquared()) { sd0[i] = at; hs0[i] = true; } };
        for (int z = 0; z < N; z++) for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
        {
            int i = x + N * (y + N * z); var pi = o + new Vector3D(x, y, z) * Step;
            for (int a = 0; a < 3; a++)
            {
                int xx = x + (a == 0 ? 1 : 0), yy = y + (a == 1 ? 1 : 0), zz = z + (a == 2 ? 1 : 0); if (xx >= N || yy >= N || zz >= N) continue;
                int j = xx + N * (yy + N * zz); double ga = g[i], gb = g[j]; if ((ga > 0) == (gb > 0)) continue;
                double t = ga / (ga - gb); var pj = o + new Vector3D(xx, yy, zz) * Step; var at = pi + (pj - pi) * t;
                offer(i, at, pi); offer(j, at, pj);
            }
        }
        // JFA, then JFA+1
        var ks = new List<int>(); for (int k = N / 2; k >= 1; k /= 2) ks.Add(k); ks.Add(1);
        var ns = new Vector3D[seed.Length]; var nh = new bool[has.Length];
        foreach (int k in ks)
        {
            Array.Copy(seed, ns, seed.Length); Array.Copy(has, nh, has.Length);   // ping-pong buffers, made once (no copy of the arrays' storage each pass)
            for (int z = 0; z < N; z++) for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
            {
                int i = x + N * (y + N * z); var p = o + new Vector3D(x, y, z) * Step; double best = nh[i] ? (ns[i] - p).LengthSquared() : double.MaxValue;
                for (int dz = -k; dz <= k; dz += k) for (int dy = -k; dy <= k; dy += k) for (int dx = -k; dx <= k; dx += k)
                {
                    int qx = x + dx, qy = y + dy, qz = z + dz; if (qx < 0 || qy < 0 || qz < 0 || qx >= N || qy >= N || qz >= N) continue;
                    int j = qx + N * (qy + N * qz); if (!has[j]) continue; double dd = (seed[j] - p).LengthSquared();
                    if (dd < best) { best = dd; ns[i] = seed[j]; nh[i] = true; }
                }
            }
            var ts = seed; seed = ns; ns = ts; var th = has; has = nh; nh = th;
        }
    }
    public delegate bool FloodFn(double[] g, int N, Vector3D o, double step, out Vector3D[] seed, out bool[] has);
    public static FloodFn GpuFloodFn; public static Func<bool> GpuNeedCheck; public delegate void CheckFn(Vector3D[] gpuSeed, bool[] gpuHas, Vector3D[] cpuSeed, bool[] cpuHas, Vector3D o, int N, double step, int apron);
    public static CheckFn GpuCheck; public static long GpuBricks;
    /// <summary>The GPU's two kernels (GpuFlood.Source: F_Seed, F_Flood) written again in C# with the same float arithmetic and order -- the
    /// Lab has no GPU; CcdCheck BRICKS GPU checks this mirror against the CPU's flood with the plugin's own self-check rule.</summary>
    public static bool MirrorFlood(double[] gd, int N, Vector3D o, double step, out Vector3D[] seed, out bool[] has)
    {
        int n3 = N * N * N; var G = new float[n3]; for (int i = 0; i < n3; i++) G[i] = (float)gd[i];
        var A = new float[n3 * 4]; var Bf = new float[n3 * 4];
        Func<int, int, int, bool> inside = (x, y, z) => x >= 0 && y >= 0 && z >= 0 && x < N && y < N && z < N;
        for (int i = 0; i < n3; i++)
        {
            int cx = i % N, cy = (i / N) % N, cz = i / (N * N); float ga = G[i], best = 1e30f; float bx = 0, by = 0, bz = 0, found = 0;
            for (int a = 0; a < 3; a++) for (int sgn = -1; sgn <= 1; sgn += 2)
            {
                int qx = cx + (a == 0 ? sgn : 0), qy = cy + (a == 1 ? sgn : 0), qz = cz + (a == 2 ? sgn : 0); if (!inside(qx, qy, qz)) continue;
                float gb = G[qx + N * (qy + N * qz)]; if ((ga > 0) == (gb > 0)) continue;
                float t = ga / (ga - gb); float px = cx, py = cy, pz = cz; if (a == 0) px += sgn * t; else if (a == 1) py += sgn * t; else pz += sgn * t;
                if (t < best) { best = t; bx = px; by = py; bz = pz; found = 1; }
            }
            A[4 * i] = bx; A[4 * i + 1] = by; A[4 * i + 2] = bz; A[4 * i + 3] = found;
        }
        var jumps = new List<int>(); for (int k = N / 2; k >= 1; k /= 2) jumps.Add(k); jumps.Add(1);
        foreach (int k in jumps)
        {
            for (int i = 0; i < n3; i++)
            {
                int cx = i % N, cy = (i / N) % N, cz = i / (N * N); float rx = A[4 * i], ry = A[4 * i + 1], rz = A[4 * i + 2], rw = A[4 * i + 3];
                float best = rw > 0.5f ? (rx - cx) * (rx - cx) + (ry - cy) * (ry - cy) + (rz - cz) * (rz - cz) : 1e30f;
                for (int dz = -k; dz <= k; dz += k) for (int dy = -k; dy <= k; dy += k) for (int dx = -k; dx <= k; dx += k)
                {
                    int qx = cx + dx, qy = cy + dy, qz = cz + dz; if (!inside(qx, qy, qz)) continue; int j = qx + N * (qy + N * qz);
                    if (A[4 * j + 3] < 0.5f) continue; float ex = A[4 * j] - cx, ey = A[4 * j + 1] - cy, ez = A[4 * j + 2] - cz; float d2 = ex * ex + ey * ey + ez * ez;
                    if (d2 < best) { best = d2; rx = A[4 * j]; ry = A[4 * j + 1]; rz = A[4 * j + 2]; rw = A[4 * j + 3]; }
                }
                Bf[4 * i] = rx; Bf[4 * i + 1] = ry; Bf[4 * i + 2] = rz; Bf[4 * i + 3] = rw;
            }
            var tmp = A; A = Bf; Bf = tmp;
        }
        seed = new Vector3D[n3]; has = new bool[n3];
        for (int i = 0; i < n3; i++) if (A[4 * i + 3] > 0.5f) { has[i] = true; seed[i] = o + new Vector3D(A[4 * i], A[4 * i + 1], A[4 * i + 2]) * step; }
        return true;
    }
    /// <summary>The self-check's rule: at the brick's inner points (the only ones the bake uses), the distance to the GPU's nearest crossing
    /// and to the CPU's agree within 1 mm. (Comparing which crossing was chosen failed on ties: 97.7 % the same crossing. Both are floods, approximate: measured in the Lab, the
    /// float kernels against the double CPU flood, 99.5 % within 1 mm, 99.8 % within 1 cm, at most 6.5 cm; the plugin pools its first bricks and
    /// asks 99 % within 1 cm.)</summary>
    public static void Agree(Vector3D[] gs, bool[] gh, Vector3D[] cs, bool[] ch, Vector3D o, int N, double step, int apron, out int n, out int same, double tol = 1e-3)
    {
        n = 0; same = 0;
        for (int z = apron; z < N - apron; z++) for (int y = apron; y < N - apron; y++) for (int x = apron; x < N - apron; x++)
        {
            int i = x + N * (y + N * z); if (!ch[i] && !gh[i]) continue; n++; var p = o + new Vector3D(x, y, z) * step;
            double diff = ch[i] == gh[i] ? Math.Abs((gs[i] - p).Length() - (cs[i] - p).Length()) : double.PositiveInfinity;
            if (diff < tol) same++; if (diff > AgreeWorst) AgreeWorst = diff; if (diff < 0.01) AgreeCm++;
        }
    }
    public static double AgreeWorst; public static long AgreeCm;
    public static bool UseJfa = Environment.GetEnvironmentVariable("BRICKS_RING") != "1";   // measured, CcdCheck BRICKS seed 1: the flood 11.3 s, the exact rings 36.1 s for the same bricks
    // THE LATTICE CACHE (measured: CcdCheck BRICKS, the bake's time was 68 % samples of the function, 15 % the empty test, 12 % the jump
    // flooding): every brick's samples lie on one lattice (Step m from the origin; a brick is 7 steps), and a padded brick shares most of
    // its samples with its neighbours. One Rebuild keeps each lattice point's value once (LatticeCache false: every brick samples alone).
    public static bool LatticeCache = Environment.GetEnvironmentVariable("BRICKS_NOLATTICE") != "1";
    [ThreadStatic] static Dictionary<long, double> _lat;
    public long LatHits, LatMisses;
    double Lat(Vector3D origin, int x, int y, int z)
    {
        var p = origin + new Vector3D(x, y, z) * Step;
        if (!LatticeCache || _lat == null) return G.At(p, 1);
        long lx = (long)Math.Round(p.X / Step), ly = (long)Math.Round(p.Y / Step), lz = (long)Math.Round(p.Z / Step);
        long key = (lx & 0x1FFFFF) | ((ly & 0x1FFFFF) << 21) | ((lz & 0x1FFFFF) << 42);
        double v; if (_lat.TryGetValue(key, out v)) { LatHits++; return v; }
        v = G.At(new Vector3D(lx, ly, lz) * Step, 1); _lat[key] = v; LatMisses++; return v;
    }
    static short Q(double d) { return (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, Math.Round(d / Unit))); }

    /// <summary>The brick distance at p (> 0 air), or NaN where no brick covers p. Integer trilinear: the same bits on every machine.</summary>
    public double At(Vector3D p)
    {
        long x, y, z; Cell(p, out x, out y, out z); Brick b; lock (_lk) _map.TryGetValue(Key(x, y, z), out b); if (b == null) return double.NaN;
        Interlocked.Increment(ref Reads); return Read(b, p);
    }
    double Read(Brick b, Vector3D p)
    {
        var q = (p - b.Min) / Step; int ix = Math.Min(B - 2, Math.Max(0, (int)Math.Floor(q.X))), iy = Math.Min(B - 2, Math.Max(0, (int)Math.Floor(q.Y))), iz = Math.Min(B - 2, Math.Max(0, (int)Math.Floor(q.Z)));
        long fx = (long)Math.Round(MathHelper.Clamp(q.X - ix, 0, 1) * 65536), fy = (long)Math.Round(MathHelper.Clamp(q.Y - iy, 0, 1) * 65536), fz = (long)Math.Round(MathHelper.Clamp(q.Z - iz, 0, 1) * 65536);
        var D = b.D; int i = ix + B * (iy + B * iz);
        long c00 = D[i] * (65536 - fx) + D[i + 1] * fx, c10 = D[i + B] * (65536 - fx) + D[i + B + 1] * fx;
        long c01 = D[i + B * B] * (65536 - fx) + D[i + B * B + 1] * fx, c11 = D[i + B * B + B] * (65536 - fx) + D[i + B * B + B + 1] * fx;
        long c0 = (c00 >> 8) * (65536 - fy) + (c10 >> 8) * fy, c1 = (c01 >> 8) * (65536 - fy) + (c11 >> 8) * fy;
        long v = (c0 >> 16) * (65536 - fz) + (c1 >> 16) * fz;   // D x 2^24
        // A TRILINEAR READ CAN SAY MORE THAN THE TRUTH (CcdCheck BRICKS ACCURACY, first build: 22 of 120 points over, by up to 10 cm): each corner
        // value is at most the truth at p plus the corner's distance from p (1-Lipschitz), so the weighted read is at most the truth plus
        // sum w_i |p - c_i|. That sum is taken off: the read is a lower bound (up to 0.22 m short at a cell's centre); the hit itself is
        // refined on the exact function, so only the step length pays for it.
        double tx = fx / 65536.0, ty = fy / 65536.0, tz = fz / 65536.0, corr = 0;
        for (int c = 0; c < 8; c++) { double ax = (c & 1) != 0 ? 1 - tx : tx, ay = (c & 2) != 0 ? 1 - ty : ty, az = (c & 4) != 0 ? 1 - tz : tz; corr += ((c & 1) != 0 ? tx : 1 - tx) * ((c & 2) != 0 ? ty : 1 - ty) * ((c & 4) != 0 ? tz : 1 - tz) * Math.Sqrt(ax * ax + ay * ay + az * az); }
        double val = v / 16777216.0 * Unit; if (!Lipschitz) return val;
        double m = Math.Abs(val) - corr * Step; return m <= 0 ? 0 : Math.Sign(val) * m;   // the magnitude shrinks; 0 = touching
    }
    /// <summary>The raw quantized samples of the brick at p (null: none) -- the multiplayer identity check hashes these.</summary>
    public short[] Raw(Vector3D p) { long x, y, z; Cell(p, out x, out y, out z); Brick b; lock (_lk) _map.TryGetValue(Key(x, y, z), out b); return b != null ? b.D : null; }

    /// <summary>The ground distance (> 0 air): the brick where one covers p, else the open-terrain height bound.</summary>
    public double Distance(Vector3D p, double voxel)
    {
        double db = At(p); return double.IsNaN(db) ? -G.SafeDistanceOpen(p, voxel) : db;
    }

    // ---- the BVH over the bricks (a binary tree of boxes; leaves are bricks), refit on change, queried from a hint
    sealed class Node { public BoundingBoxD Box; public Node L, R, Up; public long Key; }
    Node _root; readonly Dictionary<long, Node> _leaf = new Dictionary<long, Node>();
    public long Refits, Inserts, Visits;
    void Refit(long k, Brick b)
    {
        var box = new BoundingBoxD(b.Min, b.Min + new Vector3D(Span));
        lock (_lk)
        {
            Node n; if (!_leaf.TryGetValue(k, out n))
            {   // insert beside the leaf whose box grows least (walk down by the smaller growth)
                n = new Node { Box = box, Key = k }; _leaf[k] = n; Inserts++; _version++;
                if (_root == null) { _root = n; return; }
                var s = _root;
                while (s.L != null) { var gl = s.L.Box; gl.Include(box); var gr = s.R.Box; gr.Include(box); s = gl.Volume - s.L.Box.Volume <= gr.Volume - s.R.Box.Volume ? s.L : s.R; }
                var parent = new Node { Box = s.Box, L = s, R = n, Up = s.Up }; parent.Box.Include(box);
                if (s.Up == null) _root = parent; else if (s.Up.L == s) s.Up.L = parent; else s.Up.R = parent;
                s.Up = parent; n.Up = parent;
            }
            else { if (n.Box.Equals(box)) return; n.Box = box; }
            for (var u = n.Up; u != null; u = u.Up) { var bb = u.L.Box; bb.Include(u.R.Box); Refits++; if (bb.Equals(u.Box) && u != n.Up) break; u.Box = bb; }   // REFIT: the path only
        }
    }
    /// <summary>TEMPORAL COHERENCE (18:32 item 7): the body's last query was made with a FAT box (the query grown by Fat m) and its answer kept
    /// with the tree's version; while the tree is unchanged and the fat box still holds the new query, the answer is the kept list filtered
    /// by the new box -- no tree walk. (A first try climbed from the last leaf until a node held the query; BVH boxes overlap, so bricks outside
    /// that node were missed: CcdCheck BVH, 1144 of 2880 answers wrong.)</summary>
    public const double Fat = 1.0;
    sealed class Cache { public BoundingBoxD FatBox; public List<long> Keys; public long Version; }
    long _version;
    public List<long> Near(BoundingBoxD q, ref object hint)
    {
        var res = new List<long>(); lock (_lk)
        {
            var ch = hint as Cache;
            if (ch != null && ch.Version == _version && ch.FatBox.Contains(q) == ContainmentType.Contains)
            {
                HintHits++; foreach (var k in ch.Keys) { Node l; if (_leaf.TryGetValue(k, out l)) { Visits++; if (l.Box.Intersects(q)) res.Add(k); } }
                return res;
            }
            RootWalks++; var fat = q; fat.Inflate(Fat); var all = Walk(fat);
            foreach (var k in all) if (_leaf[k].Box.Intersects(q)) res.Add(k);
            hint = new Cache { FatBox = fat, Keys = all, Version = _version };
        }
        return res;
    }
    List<long> Walk(BoundingBoxD q)
    {
        var res = new List<long>(); if (_root == null) return res; var st = new Stack<Node>(); st.Push(_root);
        while (st.Count > 0) { var n = st.Pop(); Visits++; if (!n.Box.Intersects(q)) continue; if (n.L == null) res.Add(n.Key); else { st.Push(n.L); st.Push(n.R); } }
        return res;
    }
    /// <summary>The same query from the root (the check's oracle).</summary>
    public List<long> NearFromRoot(BoundingBoxD q) { lock (_lk) return Walk(q); }
    /// <summary>A brick gone (it holds no surface any more): its leaf leaves the tree, the sibling takes the parent's place, the path is refit.</summary>
    void RemoveLeaf(long k)
    {
        lock (_lk)
        {
            Node n; if (!_leaf.TryGetValue(k, out n)) return; _leaf.Remove(k); _version++;
            var p = n.Up; if (p == null) { _root = null; return; }
            var sib = p.L == n ? p.R : p.L; var gp = p.Up; sib.Up = gp;
            if (gp == null) { _root = sib; return; } if (gp.L == p) gp.L = sib; else gp.R = sib;
            for (var u = gp; u != null; u = u.Up) { var bb = u.L.Box; bb.Include(u.R.Box); Refits++; u.Box = bb; }
        }
    }
    public int Count { get { lock (_lk) return _map.Count; } }
}
