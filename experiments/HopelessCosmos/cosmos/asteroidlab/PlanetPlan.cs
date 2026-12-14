// PlanetPlan.cs (2026-11-07). HOPELESS COSMOS PLANET GENERATOR, STEP 1: PLATES, CONTINENTS, OCEANS AND SEAS. Game-free (VRageMath only).
// Overlord 2026-11-07: "we need to take land masses more into consideration in planet generation so we can have real bodies of water and real
// rivers and lakes already made in the generation" ... "And oceans and seas".
//
// THE GRID: an equal-angle cube sphere, N x N cells a face (N = 256: 368 m cells on a 60 km planet). Neighbours across face edges are found
// by direction, so the planet has no seams.
// PLATES (after Cortial, Peytavie, Galin & Guerin 2019, "Procedural Tectonic Planets", CGF 38(2); much simplified -- no simulation in time):
//   K plates (GAME CHOICE 12: Earth has 7 major plates and many minor ones, USGS "Understanding plate motions"), each a warped Voronoi region
//   of the sphere with its own rotation (an Euler pole and a rate: v = w x p).
//   CONTINENTAL CRUST on CONT_SHARE = 41 % of the surface (continental crust incl. its shelves and slopes: Cogley 1984, Rev. Geophys. 22).
//   BOUNDARIES: the relative motion across each boundary cell, split into closing (convergent), opening (divergent) and sliding (transform).
//     convergent, continent-continent: a broad high belt on both sides (Himalaya-Tibet type);
//     convergent, ocean under continent: a coastal range on the continent, a trench on the ocean side (Andes type);
//     convergent, ocean-ocean: an island arc and a trench;
//     divergent, ocean: a mid-ocean ridge (broad swell); divergent, continent: a rift valley.
//   Widths are Earth's widths times S = R / 6,371 km (the planet's scale), with a floor of 2 cells so a belt is never thinner than the grid.
// HEIGHTS: the plate field ranks every cell; the rank goes through EARTH'S HYPSOMETRIC CURVE (ETOPO5, NOAA NGDC 1988; the table Hopeless
//   Infinity's Terrain.java uses): the planet gets Earth's share of land (29.7 %), of shelf, of abyssal plain and of mountains. Then x VSCALE
//   (heights in metres, GAME CHOICE, measured below for 1, 0.5 and 0.25).
// OCEANS AND SEAS: water = ground under 0 m. The largest connected water is the world ocean. A SEA is a part of the ocean that is cut off from
//   the open ocean when every strait narrower than STRAIT_CELLS x 2 cells is closed (a morphological opening of the water mask). Water under 0 m
//   that does not touch the ocean is a CLOSED BASIN (a Caspian or Dead Sea): step 4 decides lake, salt lake or dry flat from its water budget.
using System; using System.Collections.Generic; using System.IO; using System.Linq; using VRageMath;

class PlanGrid
{
    public readonly int N, Count; public readonly double R; public readonly Vector3D[] Dir; public readonly double[] Area; public readonly int[] Nb;   // 8 neighbours
    static readonly Vector3D[] FN = { Vector3D.Right, Vector3D.Left, Vector3D.Up, Vector3D.Down, Vector3D.Backward, Vector3D.Forward };   // +X -X +Y -Y +Z -Z
    static readonly Vector3D[] FU = { Vector3D.Backward, Vector3D.Forward, Vector3D.Right, Vector3D.Right, Vector3D.Left, Vector3D.Right };
    static readonly Vector3D[] FV = { Vector3D.Up, Vector3D.Up, Vector3D.Backward, Vector3D.Forward, Vector3D.Up, Vector3D.Up };
    public PlanGrid(int n, double r)
    {
        N = n; R = r; Count = 6 * n * n; Dir = new Vector3D[Count]; Area = new double[Count]; Nb = new int[Count * 8];
        for (int f = 0; f < 6; f++) for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) Dir[(f * n + j) * n + i] = At(f, (i + 0.5) / n * 2 - 1, (j + 0.5) / n * 2 - 1);
        double cell = Math.PI / 2 / n;                                                  // angular size of a cell (equal-angle)
        for (int c = 0; c < Count; c++)
        {
            var d = Dir[c]; var e = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); var nn = Vector3D.Cross(d, e);
            int k = 0;
            for (int b = -1; b <= 1; b++) for (int a = -1; a <= 1; a++) { if (a == 0 && b == 0) continue; Nb[c * 8 + k++] = CellOf(Vector3D.Normalize(d + (e * a + nn * b) * cell)); }
            int f = c / (n * n), rest = c % (n * n), jj = rest / n, ii = rest % n;     // area: the cell's corners, as a spherical quad (two triangles)
            var p00 = At(f, ii * 2.0 / n - 1, jj * 2.0 / n - 1); var p10 = At(f, (ii + 1) * 2.0 / n - 1, jj * 2.0 / n - 1); var p01 = At(f, ii * 2.0 / n - 1, (jj + 1) * 2.0 / n - 1); var p11 = At(f, (ii + 1) * 2.0 / n - 1, (jj + 1) * 2.0 / n - 1);
            Area[c] = (Tri(p00, p10, p11) + Tri(p00, p11, p01)) * r * r;
        }
    }
    static double Tri(Vector3D a, Vector3D b, Vector3D c) { double t = Vector3D.Dot(a, Vector3D.Cross(b, c)), u = 1 + Vector3D.Dot(a, b) + Vector3D.Dot(b, c) + Vector3D.Dot(c, a); return 2 * Math.Atan2(Math.Abs(t), u); }   // Van Oosterom & Strackee 1983
    /// <summary>2026-11-08 (Overlord's log 19:19 and 19:22): the voxel at the planet's centre has no direction (0/0 = NaN), and a NaN
    /// direction gave index int.MinValue -- IndexOutOfRange in the mesher and in voxel ice's write. Any direction without a length reads as up
    /// (the centre is 60 km under the ground; what the plan says there is never seen).</summary>
    static Vector3D Safe(Vector3D d) { double l = d.X * d.X + d.Y * d.Y + d.Z * d.Z; return l > 0 && !double.IsNaN(l) && !double.IsInfinity(l) ? d : Vector3D.Up; }
    public static Vector3D At(int f, double u, double v) { return Vector3D.Normalize(FN[f] + FU[f] * Math.Tan(u * Math.PI / 4) + FV[f] * Math.Tan(v * Math.PI / 4)); }
    /// <summary>Bilinear read of a cell field at a direction (inside the face; at a face's outer half-cell it holds the edge cell).</summary>
    public double Sample(float[] v, Vector3D d) { return Seamless(v, d, false); }
    /// <summary>Bicubic (Catmull-Rom over 4 x 4 cell centres) read of a cell field: smooth across cells -- the bilinear read made the
    /// plan's mountains straight-faced pyramids (2026-11-07).</summary>
    public double SampleCubic(float[] v, Vector3D d) { return Seamless(v, d, true); }

    // 2026-11-10 ACROSS THE CUBE'S SEAMS (Prof seed 3: a 7.3 m vertical step in open land where the ground crossed from one cube face to the
    // next -- each face read only its own cells and held its edge cell past it, so the two faces' values met with a jump). Within SEAM_CELLS
    // of a seam the next face is read too and the two are blended, half and half on the seam itself, so the field is continuous there.
    public static double SEAM_CELLS = 1.5;
    public static bool SeamOld = Environment.GetEnvironmentVariable("COSMOS_SEAMOLD") == "1";   // A/B only
    double Seamless(float[] v, Vector3D d, bool cubic)
    {
        d = Safe(d); double ax = Math.Abs(d.X), ay = Math.Abs(d.Y), az = Math.Abs(d.Z);
        int f = ax >= ay && ax >= az ? (d.X > 0 ? 0 : 1) : ay >= az ? (d.Y > 0 ? 2 : 3) : (d.Z > 0 ? 4 : 5);
        double v1 = OnFace(v, d, f, cubic); if (SeamOld) return v1;
        // the second largest axis: the face across the nearest seam
        double m1 = Math.Max(ax, Math.Max(ay, az)); int ax1 = ax == m1 ? 0 : ay == m1 ? 1 : 2;
        double c0 = ax1 == 0 ? -1 : ax, c1 = ax1 == 1 ? -1 : ay, c2 = ax1 == 2 ? -1 : az; int ax2 = c0 >= c1 && c0 >= c2 ? 0 : c1 >= c2 ? 1 : 2; double m2 = Math.Max(c0, Math.Max(c1, c2));
        double gap = Math.Atan2(m1, m2) - Math.PI / 4;   // the angle from d to the seam plane (|x1| = |x2|), radians
        double band = SEAM_CELLS * (Math.PI / 2) / N; if (gap >= band) return v1;
        int f2 = ax2 == 0 ? (d.X > 0 ? 0 : 1) : ax2 == 1 ? (d.Y > 0 ? 2 : 3) : (d.Z > 0 ? 4 : 5);
        double v2 = OnFace(v, d, f2, cubic), k = Math.Max(0, gap) / band, w2 = 0.5 * (1 - k * k * (3 - 2 * k));
        return v1 * (1 - w2) + v2 * w2;
    }
    double OnFace(float[] v, Vector3D d, int f, bool cubic)
    {
        double m = Vector3D.Dot(d, FN[f]); if (m <= 1e-6) m = 1e-6;
        double u = Math.Atan(Vector3D.Dot(d, FU[f]) / m) * 4 / Math.PI, w = Math.Atan(Vector3D.Dot(d, FV[f]) / m) * 4 / Math.PI;
        double x = MathHelper.Clamp((u + 1) / 2 * N - 0.5, 0, N - 1), y = MathHelper.Clamp((w + 1) / 2 * N - 0.5, 0, N - 1);
        int b = f * N * N;
        if (!cubic)
        {
            int i0 = Math.Min(N - 2, (int)x), j0 = Math.Min(N - 2, (int)y); double tx = x - i0, ty = y - j0;
            return (v[b + j0 * N + i0] * (1 - tx) + v[b + j0 * N + i0 + 1] * tx) * (1 - ty) + (v[b + (j0 + 1) * N + i0] * (1 - tx) + v[b + (j0 + 1) * N + i0 + 1] * tx) * ty;
        }
        int i1 = Math.Min(N - 2, (int)x), j1 = Math.Min(N - 2, (int)y); double tx2 = x - i1, ty2 = y - j1; double r = 0;
        for (int jj = -1; jj <= 2; jj++)
        {
            int j = Math.Max(0, Math.Min(N - 1, j1 + jj)); double row = 0;
            for (int ii = -1; ii <= 2; ii++) { int i = Math.Max(0, Math.Min(N - 1, i1 + ii)); row += v[b + j * N + i] * CR(ii, tx2); }
            r += row * CR(jj, ty2);
        }
        return r;
    }
    static double CR(int k, double t)   // Catmull-Rom weights for the samples at -1, 0, 1, 2
    {
        double t2 = t * t, t3 = t2 * t;
        switch (k) { case -1: return 0.5 * (-t3 + 2 * t2 - t); case 0: return 0.5 * (3 * t3 - 5 * t2 + 2); case 1: return 0.5 * (-3 * t3 + 4 * t2 + t); default: return 0.5 * (t3 - t2); }
    }
    public int CellOf(Vector3D d)
    {
        d = Safe(d); double ax = Math.Abs(d.X), ay = Math.Abs(d.Y), az = Math.Abs(d.Z); int f = ax >= ay && ax >= az ? (d.X > 0 ? 0 : 1) : ay >= az ? (d.Y > 0 ? 2 : 3) : (d.Z > 0 ? 4 : 5);
        double m = Vector3D.Dot(d, FN[f]); double u = Math.Atan(Vector3D.Dot(d, FU[f]) / m) * 4 / Math.PI, v = Math.Atan(Vector3D.Dot(d, FV[f]) / m) * 4 / Math.PI;
        int i = Math.Min(N - 1, Math.Max(0, (int)((u + 1) / 2 * N))), j = Math.Min(N - 1, Math.Max(0, (int)((v + 1) / 2 * N)));
        return (f * N + j) * N + i;
    }
}

static class PlanetPlan
{
    // ETOPO5 hypsometry (NOAA NGDC 1988): cumulative share of Earth's surface below each height (m). Copied from Hopeless Infinity Terrain.java.
    static readonly double[] HYPSO_M =   { -9000, -7000, -6500, -6000, -5500, -5000, -4500, -4000, -3500, -3000, -2500, -2000, -1500, -1000, -500, 0, 500, 1000, 1500, 2000, 2500, 3000, 3500, 4000, 4500, 5000, 5500 };
    static readonly double[] HYPSO_CUM = { 0.000, 0.001, 0.001, 0.005, 0.045, 0.140, 0.258, 0.373, 0.470, 0.531, 0.567, 0.588, 0.605, 0.617, 0.631, 0.703, 0.861, 0.919, 0.950, 0.965, 0.976, 0.985, 0.991, 0.995, 0.996, 0.998, 1.000 };
    public const double EarthR = 6371e3, CONT_SHARE = 0.41;
    /// <summary>2026-11-07: the continents' ranked base is capped at the land's median height (ETOPO5 table above: half of Earth's land lies
    /// under ~500 m) -- what stands higher is made by uplift against erosion (PlanRivers), not by the ranking. Rock uplift at the strongest
    /// collision: 5 mm/yr (Himalaya 2-12 mm/yr, Burbank et al. 1996, Nature 379).</summary>
    public const double BASE_CAP = 500, UPLIFT_MAX = 5e-3;
    public const int PLATES = 12, STRAIT_CELLS = 3; public const double SEA_MIN = 0.001, ENCLOSED_SHARE = 0.75;
    static double Hypso(double q) { for (int i = 1; i < HYPSO_CUM.Length; i++) if (q <= HYPSO_CUM[i]) { double t = (q - HYPSO_CUM[i - 1]) / Math.Max(1e-9, HYPSO_CUM[i] - HYPSO_CUM[i - 1]); return HYPSO_M[i - 1] + t * (HYPSO_M[i] - HYPSO_M[i - 1]); } return HYPSO_M[HYPSO_M.Length - 1]; }
    static double Smooth(double a, double b, double x) { double t = MathHelper.Clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }

    public sealed class Result
    {
        public PlanGrid G; public int[] Plate; public float[] Cont, Elev, Uplift; public byte[] Bound;   // Bound: 0 none, 1 convergent, 2 divergent, 3 transform
        public int[] Water;   // -1 land, 0 world ocean, 1.. seas, 1000+ closed basins
        public List<string> Bodies = new List<string>(); public List<string> T = new List<string>();
    }

    public static Result Build(double R, int N, int seed)
    {
        var tsw = System.Diagnostics.Stopwatch.StartNew(); var res = new Result(); var G = res.G = new PlanGrid(N, R); res.T.Add("grid " + tsw.ElapsedMilliseconds); int C = G.Count; var rnd = new Random(seed);
        var nz = new Noise3(seed * 7 + 1); var nz2 = new Noise3(seed * 7 + 2);
        double S = R / EarthR, cellM = Math.PI / 2 / N * R;
        // 1. plates: warped Voronoi, an Euler pole each
        var seeds = new Vector3D[PLATES]; var omega = new Vector3D[PLATES];
        for (int k = 0; k < PLATES; k++) { seeds[k] = CosmosRand.Dir(rnd); omega[k] = CosmosRand.Dir(rnd) * (0.5 + rnd.NextDouble()); }
        var plate = res.Plate = new int[C];
        System.Threading.Tasks.Parallel.For(0, C, c =>
        {
            var d = G.Dir[c]; var w = new Vector3D(nz.At(d.X * 2 + 5, d.Y * 2, d.Z * 2), nz.At(d.X * 2, d.Y * 2 + 9, d.Z * 2), nz.At(d.X * 2, d.Y * 2, d.Z * 2 + 13));
            var q = Vector3D.Normalize(d + w * 0.35); int best = 0; double bd = -2;
            for (int k = 0; k < PLATES; k++) { double t = Vector3D.Dot(q, seeds[k]); if (t > bd) { bd = t; best = k; } }
            plate[c] = best;
        });
        res.T.Add("2. contin" + " " + tsw.ElapsedMilliseconds);
        // 2. continental crust: a smooth field, cut at the share
        var cf = new double[C];
        System.Threading.Tasks.Parallel.For(0, C, c => { var d = G.Dir[c]; cf[c] = Fbm(nz2, d * 1.6, 5); });
        double cut = WeightedQuantile(cf, G.Area, 1 - CONT_SHARE);
        var cont = res.Cont = new float[C];
        for (int c = 0; c < C; c++) cont[c] = (float)Smooth(cut - 0.03, cut + 0.03, cf[c]);
        // 2b. oceanic crust enclosed by continent and smaller than 1 % of the surface becomes continental (2026-11-07: such patches ranked
        //     as ocean floor and left 30 km2 holes 2 km deep inside the continents; Earth's inland basins on oceanic-type crust, e.g. the
        //     South Caspian, are few and large)
        {
            var mk = new int[C]; var parts = new List<List<int>>();
            for (int c = 0; c < C; c++) if (cont[c] < 0.5 && mk[c] == 0) parts.Add(Flood(G, c, x => cont[x] < 0.5 && mk[x] == 0, mk, parts.Count + 1));
            double tot0 = G.Area.Sum(); var big = parts.OrderByDescending(p => p.Count).First();
            foreach (var pp in parts) if (pp != big && pp.Sum(x => G.Area[x]) < 0.01 * tot0) foreach (var c in pp) cont[c] = 1;
        }
        res.T.Add("3. bounda" + " " + tsw.ElapsedMilliseconds);
        // 3. boundaries: closing rate across each boundary cell (relative velocity along the line to the other plate)
        var bound = res.Bound = new byte[C]; var conv = new double[C]; var other = new int[C];
        for (int c = 0; c < C; c++)
        {
            other[c] = -1; double best = 0; int bo = -1;
            for (int k = 0; k < 8; k++) { int o = G.Nb[c * 8 + k]; if (plate[o] == plate[c]) continue; bo = o; break; }
            if (bo < 0) continue;
            var d = G.Dir[c]; var va = Vector3D.Cross(omega[plate[c]], d); var vb = Vector3D.Cross(omega[plate[bo]], d);
            var n = G.Dir[bo] - d; n -= d * Vector3D.Dot(n, d); n.Normalize();          // from this plate toward the other
            double close = Vector3D.Dot(va - vb, n), slide = (va - vb - n * close).Length();
            conv[c] = close; other[c] = bo;
            bound[c] = (byte)(Math.Abs(close) < 0.5 * slide ? 3 : close > 0 ? 1 : 2); best = close;
        }
        // 3b. smooth the closing rate ALONG each boundary (12 passes of the mean over boundary neighbours with the same plate pair): a cell's
        //     own value changes with the grid's angle to the boundary, and carried inland it drew ribs across the mountain belts (2026-11-07)
        var cMe = new double[C]; var cThem = new double[C];
        for (int c = 0; c < C; c++) if (bound[c] != 0) { cMe[c] = cont[c]; cThem[c] = cont[other[c]]; }
        for (int pass = 0; pass < 12; pass++)
        {
            var nc = (double[])conv.Clone(); var nm = (double[])cMe.Clone(); var nt = (double[])cThem.Clone();
            for (int c = 0; c < C; c++)
            {
                if (bound[c] == 0) continue; double sum = conv[c], sm = cMe[c], st = cThem[c]; int n = 1;
                for (int k = 0; k < 8; k++) { int o = G.Nb[c * 8 + k]; if (bound[o] != 0 && plate[o] == plate[c] && other[o] >= 0 && plate[other[o]] == plate[other[c]]) { sum += conv[o]; sm += cMe[o]; st += cThem[o]; n++; } }
                nc[c] = sum / n; nm[c] = sm / n; nt[c] = st / n;
            }
            conv = nc; cMe = nm; cThem = nt;
        }
        res.T.Add("4. distan" + " " + tsw.ElapsedMilliseconds);
        // 4. distance to the nearest boundary (Dijkstra over the grid), carrying that boundary cell
        var dist = new double[C]; var src = new int[C]; for (int c = 0; c < C; c++) { dist[c] = double.MaxValue; src[c] = -1; }
        var pq = new BinHeap(C);   // (2026-11-07: a SortedSet of tuples took ~11 s here)
        for (int c = 0; c < C; c++) if (bound[c] != 0) { dist[c] = 0; src[c] = c; pq.Push(0, c); }
        while (pq.Count > 0)
        {
            int c = pq.Pop();
            for (int k = 0; k < 8; k++)
            {
                int o = G.Nb[c * 8 + k]; double nd = dist[c] + R * Math.Acos(MathHelper.Clamp(Vector3D.Dot(G.Dir[c], G.Dir[o]), -1, 1));
                if (nd < dist[o] && plate[o] == plate[src[c]]) { dist[o] = nd; src[o] = src[c]; pq.Push(nd, o); }   // stale entries are popped later and do no harm
            }
        }
        res.T.Add("5. the pl" + " " + tsw.ElapsedMilliseconds);
        // 5. the plate field: crust + boundary landforms (Earth widths x S; heights relative, ranked later)
        Func<double, double> W = earthKm => Math.Max(2 * cellM, earthKm * 1000 * S);
        var field = new double[C]; var arc = new double[C]; var upl = new double[C];
        System.Threading.Tasks.Parallel.For(0, C, c =>
        {
            double f = cont[c];
            int b = src[c];
            if (b >= 0 && other[b] >= 0)
            {
                // CONTINUOUS in the boundary's facts (2026-11-07: picking one formula per boundary cell by 'is this side continental' and
                // 'convergent or transform' flipped from cell to cell and drew ribs across the belts): each landform is weighted by how
                // much the boundary closes or opens and how continental each side is.
                double x = dist[c], me = cMe[b], th = cThem[b], cl = Math.Max(0, conv[b]), op = Math.Max(0, -conv[b]);
                // 2026-11-07 PROCESS-TRUE MOUNTAINS (overlord's choice): the mountain-building terms are no longer heights to rank but ROCK UPLIFT
                // (the share of UPLIFT_MAX); PlanRivers runs it against erosion to steady state and the heights come out of that
                upl[c] = cl * (me * th * 0.9 * Math.Exp(-Sq(x / W(400)))                                    // continent-continent: broad high belt
                             + me * (1 - th) * 0.7 * Math.Exp(-Sq((x - W(150)) / W(150))));                 // ocean under continent: coastal range
                f += cl * (-(1 - me) * th * 0.35 * Math.Exp(-Sq(x / W(60)))                                 // the ocean side: a trench
                         + (1 - me) * (1 - th) * (0.35 * Math.Exp(-Sq((x - W(100)) / W(60))) - 0.3 * Math.Exp(-Sq(x / W(50)))));   // island arc + trench
                // the arc's volcanoes in METRES, added after the ranking (oceanic crust ranks only into ocean depths, so without this no arc ever
                // reached the surface: 0.0 % of the land was on oceanic crust, 2026-11-07). Arc summits stand 3-4 km over the sea floor
                // (e.g. the Lesser Antilles and the Aleutians rise from 3-4 km deep water): GAME CHOICE 4,500 m x closing rate, broken into
                // islands by noise
                arc[c] = (1 - me) * (1 - th) * Math.Min(1, cl) * 4500 * Math.Exp(-Sq((x - W(100)) / W(40))) * Smooth(-0.1, 0.4, nz2.At(G.Dir[c].X * 40, G.Dir[c].Y * 40, G.Dir[c].Z * 40));
                f += op * (-me * 0.12 * Math.Exp(-Sq(x / W(60))))                                        // continental rift (above the margins)
                   + Math.Min(1, op) * (1 - me) * 0.25 * Math.Exp(-x / W(800));                            // mid-ocean ridge: a broad swell
            }
            var d = G.Dir[c]; f += 0.08 * Fbm(nz, d * 6 + new Vector3D(3, 1, 7), 4);           // texture so equal crust is not one flat value
            field[c] = f;
        });
        // 5b. distance into the continent (hops x cell size from the crust's edge): the margins are the lowest continental ground, so the
        //     shelves hug the coasts (2026-11-07: without it, the ranking left shelf-deep patches all over the continents' insides)
        var din = new double[C]; var bq = new Queue<int>();
        for (int c = 0; c < C; c++) { din[c] = -1; if (cont[c] >= 0.5) for (int k = 0; k < 8; k++) if (cont[G.Nb[c * 8 + k]] < 0.5) { din[c] = 0; bq.Enqueue(c); break; } }
        while (bq.Count > 0) { int c = bq.Dequeue(); for (int k = 0; k < 8; k++) { int o = G.Nb[c * 8 + k]; if (cont[o] >= 0.5 && din[o] < 0) { din[o] = din[c] + cellM; bq.Enqueue(o); } } }
        for (int c = 0; c < C; c++) if (din[c] >= 0) field[c] += 0.5 * Smooth(0, W(400), din[c]);   // Earth: shelves ~80 km wide, the land rises inland over a few hundred km
        // 5c. smooth the field (4 passes of the 3 x 3 mean): the boundary distances step at the grid and the ranking turned the steps into ribs
        for (int pass = 0; pass < 4; pass++)
        {
            var nf = new double[C];
            System.Threading.Tasks.Parallel.For(0, C, c => { double sum = field[c]; for (int k = 0; k < 8; k++) sum += field[G.Nb[c * 8 + k]]; nf[c] = sum / 9; });
            field = nf;
        }
        res.T.Add("6. height" + " " + tsw.ElapsedMilliseconds);
        // 6. heights: rank -> Earth's hypsometry
        // two populations (2026-11-07: one ranking for all cells put rift floors at ocean depths, -2.5 and -3.8 km inland): oceanic crust takes
        // the curve's lower 59 %, continental crust (cont >= 0.5) its upper 41 %, each ranked by the field within its own kind
        var elev = res.Elev = new float[C]; double tot = G.Area.Sum();
        var oc = Enumerable.Range(0, C).Where(c => cont[c] < 0.5).ToArray(); var co = Enumerable.Range(0, C).Where(c => cont[c] >= 0.5).ToArray();
        double aOc = oc.Sum(c => G.Area[c]), aCo = co.Sum(c => G.Area[c]);
        foreach (var set in new[] { oc, co })
        {
            Array.Sort(set, (a, b) => field[a].CompareTo(field[b])); double q0 = set == oc ? 0 : aOc / tot, span = (set == oc ? aOc : aCo) / tot, acc = 0, sa = set == oc ? aOc : aCo;
            foreach (var c in set) { elev[c] = (float)Math.Min(BASE_CAP, Hypso(q0 + span * (acc + G.Area[c] / 2) / sa)); acc += G.Area[c]; }
        }
        // the uplift field: smoothed as the field is (the boundary distances step at the grid), as m/yr
        for (int pass = 0; pass < 4; pass++) { var nu = new double[C]; System.Threading.Tasks.Parallel.For(0, C, c => { double sum = upl[c]; for (int k = 0; k < 8; k++) sum += upl[G.Nb[c * 8 + k]]; nu[c] = sum / 9; }); upl = nu; }
        res.Uplift = new float[C]; for (int c = 0; c < C; c++) res.Uplift[c] = (float)(Math.Max(0, upl[c]) * UPLIFT_MAX);
        res.T.Add("7. water " + " " + tsw.ElapsedMilliseconds);
        // 7. water bodies
        for (int c = 0; c < C; c++) elev[c] += (float)arc[c];
        res.Water = Waters(G, elev, res.Bodies); res.T.Add("end " + tsw.ElapsedMilliseconds);
        return res;
    }

    static int[] Waters(PlanGrid G, float[] elev, List<string> notes)
    {
        int C = G.Count; var lab = new int[C]; for (int c = 0; c < C; c++) lab[c] = elev[c] < 0 ? -2 : -1;   // -2: water, unlabelled
        var comps = new List<Comp>();
        for (int c = 0; c < C; c++) if (lab[c] == -2) { var cells = Flood(G, c, x => lab[x] == -2, lab, 10000 + comps.Count); comps.Add(new Comp { id = 10000 + comps.Count, area = cells.Sum(x => G.Area[x]), cells = cells }); }
        var ocean = comps.OrderByDescending(x => x.area).First();
        // SEAS by enclosure (2026-11-07: closing straits narrower than 2 x 3 cells found no seas on three seeds -- the coasts here have no
        // narrow straits). An ocean cell is ENCLOSED when land stops at least ENCLOSED_SHARE of 24 rays cast round it within REACH (GAME
        // CHOICE: 3/4 of the rays, reach 4 % of the circumference = 15 km here); a sea is a connected run of enclosed ocean cells of at least
        // SEA_MIN of the surface (Earth's marginal seas -- Mediterranean, Caribbean, Japan Sea -- are bounded by land on most sides).
        var inO = new bool[C]; foreach (var c in ocean.cells) inO[c] = true;
        var enc = new bool[C]; double reach = 0.04 * 2 * Math.PI * G.R, step = Math.PI / 2 / G.N * G.R;
        // speed (2026-11-07: the rays cost 18 s on 270,000 ocean cells): a cell farther than half the reach from all land cannot have 3/4 of
        // its rays stopped, so only cells within reach/2 (breadth-first hops from the land) are cast
        var hop = new int[C]; for (int c = 0; c < C; c++) hop[c] = elev[c] >= 0 ? 0 : int.MaxValue; var hq = new Queue<int>(); for (int c = 0; c < C; c++) if (hop[c] == 0) hq.Enqueue(c);
        int maxHop = (int)(reach / 2 / step) + 1;
        while (hq.Count > 0) { int c = hq.Dequeue(); if (hop[c] >= maxHop) continue; for (int k = 0; k < 8; k++) { int o = G.Nb[c * 8 + k]; if (hop[o] == int.MaxValue) { hop[o] = hop[c] + 1; hq.Enqueue(o); } } }
        System.Threading.Tasks.Parallel.For(0, C, c =>
        {
            if (!inO[c] || hop[c] > maxHop) return; var d = G.Dir[c]; var e = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); var n2 = Vector3D.Cross(d, e); int hit = 0, miss = 0, need = (int)Math.Ceiling(ENCLOSED_SHARE * 24);
            for (int k = 0; k < 24 && hit < need && miss <= 24 - need; k++)   // stops as soon as the answer is known (speed, 2026-11-07)
            {
                double a = k * Math.PI * 2 / 24; var t = e * Math.Cos(a) + n2 * Math.Sin(a); bool hh = false;
                for (double r = step; r <= reach; r += 2 * step) { var p = Vector3D.Normalize(d * Math.Cos(r / G.R) + t * Math.Sin(r / G.R)); if (elev[G.CellOf(p)] >= 0) { hh = true; break; } }   // 2 cells a step
                if (hh) hit++; else miss++;
            }
            enc[c] = hit >= need;
        });
        var w = new int[C]; for (int c = 0; c < C; c++) w[c] = inO[c] ? 0 : -1;
        var tmp = new int[C]; int sid = 0; double total = G.Area.Sum();
        foreach (var c0 in Enumerable.Range(0, C)) if (enc[c0] && tmp[c0] == 0) { var part = Flood(G, c0, x => enc[x] && tmp[x] == 0, tmp, 1); sid++; foreach (var c in part) w[c] = sid; }
        var seaArea = new double[sid + 1]; for (int c = 0; c < C; c++) if (w[c] >= 0) seaArea[w[c]] += G.Area[c];
        // a part smaller than SEA_MIN of the surface is a bay of the ocean, not a sea (GAME CHOICE 0.1 %: Earth's smallest named marginal seas,
        // e.g. the Sea of Marmara 11,350 km2, are ~0.002 % of Earth; at 0.1 % a sea here is ~45 km2 or more ... see the run's list)
        var keep = new int[sid + 1]; int kept = 0; for (int s = 1; s <= sid; s++) keep[s] = seaArea[s] >= SEA_MIN * total ? ++kept : 0;
        for (int c = 0; c < C; c++) if (w[c] > 0) w[c] = keep[w[c]];
        var sa = new double[kept + 1]; for (int c = 0; c < C; c++) if (w[c] >= 0) sa[w[c]] += G.Area[c]; seaArea = sa; sid = kept;
        notes.Add("world ocean " + (100 * seaArea[0] / total).ToString("0.0") + "% of the surface");
        for (int s = 1; s <= sid; s++) notes.Add("sea " + s + ": " + (seaArea[s] / 1e6).ToString("0") + " km2 (" + (100 * seaArea[s] / total).ToString("0.00") + "%)");
        int bid = 1000; int small = 0; double smallA = 0;
        foreach (var cp in comps.Where(x => x.id != ocean.id).OrderByDescending(x => x.area))
        {
            foreach (var c in cp.cells) w[c] = bid;
            if (cp.cells.Count >= 4) notes.Add("closed basin " + (bid - 999) + ": " + (cp.area / 1e6).ToString("0.0") + " km2, deepest " + cp.cells.Min(x => elev[x]).ToString("0") + " m");
            else { small++; smallA += cp.area; }
            bid++;
        }
        notes.Add("closed basins of 1-3 cells (pits; step 3's Priority-Flood fills or drains them): " + small + ", " + (smallA / 1e6).ToString("0.0") + " km2 in all");
        return w;
    }

    sealed class Comp { public int id; public double area; public List<int> cells; }
    static List<int> Flood(PlanGrid G, int start, Func<int, bool> ok, int[] mark, int id)
    {
        var list = new List<int>(); var st = new Stack<int>(); st.Push(start); mark[start] = id;
        while (st.Count > 0) { int c = st.Pop(); list.Add(c); for (int k = 0; k < 8; k++) { int o = G.Nb[c * 8 + k]; if (ok(o)) { mark[o] = id; st.Push(o); } } }
        return list;
    }
    static double Sq(double x) { return x * x; }
    static double Fbm(Noise3 n, Vector3D p, int oct) { double s = 0, a = 1, norm = 0, f = 1; for (int o = 0; o < oct; o++) { s += a * n.At(p.X * f + o * 17.3, p.Y * f - o * 9.1, p.Z * f + o * 5.7); norm += a; a *= 0.5; f *= 2.03; } return s / norm; }
    static double WeightedQuantile(double[] v, double[] w, double q)
    {
        var idx = Enumerable.Range(0, v.Length).ToArray(); Array.Sort(idx, (a, b) => v[a].CompareTo(v[b]));
        double tot = w.Sum(), acc = 0; foreach (var i in idx) { acc += w[i]; if (acc >= q * tot) return v[i]; } return v[idx[idx.Length - 1]];
    }

    // ---------------- the run: measures and maps ----------------
    const int W0 = 1024, H0 = 512;
    public static int Run(double diamKm, string outDir, int seed)
    {
        Directory.CreateDirectory(outDir); var sw = System.Diagnostics.Stopwatch.StartNew();
        double R = diamKm * 500; int N = 256;
        var r = Build(R, N, seed); var G = r.G; int C = G.Count; double tot = G.Area.Sum();
        Console.WriteLine("PLAN " + diamKm + " km, seed " + seed + ": grid " + N + " x " + N + " x 6 = " + C + " cells (" + (Math.PI / 2 / N * R).ToString("0") + " m), " + PLATES + " plates, built in " + sw.ElapsedMilliseconds + " ms");
        Console.WriteLine("  stage times (ms at the start of each): " + string.Join(", ", r.T));
        Console.WriteLine("  area check: cells sum to " + (tot / (4 * Math.PI * R * R)).ToString("0.00000") + " of 4 pi R^2");
        double contA = 0, landA = 0; for (int c = 0; c < C; c++) { contA += r.Cont[c] * G.Area[c]; if (r.Elev[c] >= 0) landA += G.Area[c]; }
        Console.WriteLine("  continental crust " + (100 * contA / tot).ToString("0.0") + "% (target 41, Cogley 1984); land " + (100 * landA / tot).ToString("0.0") + "% (ETOPO5 29.7)");
        double[] bl = new double[4]; for (int c = 0; c < C; c++) bl[r.Bound[c]] += 1;
        Console.WriteLine("  boundary cells: convergent " + bl[1] + ", divergent " + bl[2] + ", transform " + bl[3]);
        // hypsometry back out of the map vs the table
        var probe = new[] { -6000.0, -4000, -2000, -500, 0, 500, 1000, 2000, 3000, 4000 };
        Console.WriteLine("  hypsometry (share of the area below): " + string.Join(", ", probe.Select(h => h + " m " + (100 * Enumerable.Range(0, C).Where(c => r.Elev[c] < h).Sum(c => G.Area[c]) / tot).ToString("0.0") + "%")));
        // land against the crust: how much land is NOT on continental crust (should be little: islands and arcs)
        double landOffCont = 0; for (int c = 0; c < C; c++) if (r.Elev[c] >= 0 && r.Cont[c] < 0.5) landOffCont += G.Area[c];
        Console.WriteLine("  land on oceanic crust (islands, arcs): " + (100 * landOffCont / landA).ToString("0.0") + "% of the land");
        // slopes at this grid (368 m) for three vertical scales: share of the LAND steeper than 5, 15, 30 deg
        foreach (double V in new[] { 1.0, 0.5, 0.25 })
        {
            double a5 = 0, a15 = 0, a30 = 0, mx = 0;
            for (int c = 0; c < C; c++)
            {
                if (r.Elev[c] < 0) continue; double s = 0;
                for (int k = 0; k < 8; k++) { int o = G.Nb[c * 8 + k]; double dx = R * Math.Acos(MathHelper.Clamp(Vector3D.Dot(G.Dir[c], G.Dir[o]), -1, 1)); s = Math.Max(s, Math.Abs(r.Elev[o] - r.Elev[c]) * V / Math.Max(1, dx)); }
                double deg = MathHelper.ToDegrees(Math.Atan(s)); mx = Math.Max(mx, deg);
                if (deg > 5) a5 += G.Area[c]; if (deg > 15) a15 += G.Area[c]; if (deg > 30) a30 += G.Area[c];
            }
            Console.WriteLine("  VSCALE " + V + ": highest " + (r.Elev.Max() * V).ToString("0") + " m, deepest " + (r.Elev.Min() * V).ToString("0") + " m; land steeper than 5/15/30 deg: "
                + (100 * a5 / landA).ToString("0.0") + "% / " + (100 * a15 / landA).ToString("0.0") + "% / " + (100 * a30 / landA).ToString("0.0") + "% (steepest " + mx.ToString("0") + ")");
        }
        foreach (var b in r.Bodies) Console.WriteLine("  " + b);
        // STEP 2: climate
        var sw2 = System.Diagnostics.Stopwatch.StartNew(); var cl = PlanClimate.Build(r);
        double lr = 0, lro = 0, la = 0; var bio = new double[11]; var bioCell = new byte[C];
        for (int c = 0; c < C; c++)
        {
            if (r.Elev[c] < 0) { bioCell[c] = 255; continue; }
            la += G.Area[c]; lr += cl.RainM[c] * G.Area[c]; lro += cl.RunoffM[c] * G.Area[c];
            int b = HopelessBiosphere.Core.LandCover.Biome(cl.MeanC[c], cl.WarmC[c], cl.RainM[c]); bio[b] += G.Area[c]; bioCell[c] = (byte)b;
        }
        Console.WriteLine("CLIMATE (step 2) in " + sw2.ElapsedMilliseconds + " ms: land mean rain " + (lr / la).ToString("0.00") + " m/yr (Earth's land ~0.8, Trenberth 2007); land mean runoff " + (lro / la).ToString("0.00")
            + " m/yr (Earth ~0.3, Oki & Kanae 2006); all rivers together " + (lro / (365.25 * 86400)).ToString("0") + " m3/s");
        string[] bn = { "tundra", "boreal", "deciduous", "temperate rain", "tropical rain", "savanna", "desert", "grassland", "shrubland", "cold desert", "frost" };
        Console.WriteLine("  biomes on land (Biosphere's Whittaker table): " + string.Join(", ", Enumerable.Range(0, 11).Where(b => bio[b] > 0).OrderByDescending(b => bio[b]).Select(b => bn[b] + " " + (100 * bio[b] / la).ToString("0.0") + "%")));
        // STEP 3: erosion, drainage, lakes, rivers
        var sw3 = System.Diagnostics.Stopwatch.StartNew();
        double kt = PlanClimate.EnvD("COSMOS_KT", 0.1); int iters = (int)PlanClimate.EnvD("COSMOS_ITERS", 20);
        var rv = PlanRivers.Build(r, cl, kt, iters);
        double lakeA = 0, dryA = 0, landA2 = 0; for (int c = 0; c < C; c++) { if (rv.Kind[c] == 2) lakeA += G.Area[c]; if (rv.Kind[c] == 3) dryA += G.Area[c]; if (r.Elev[c] >= 0 || rv.Kind[c] >= 2) landA2 += G.Area[c]; }
        int mouths = rv.Segs.Count(c => rv.Kind[rv.Down[c]] == 1), intoLake = rv.Segs.Count(c => rv.Kind[rv.Down[c]] == 2 || rv.Kind[rv.Down[c]] == 3);
        int so = rv.Segs.Count == 0 ? 0 : rv.Segs.Max(c => rv.Strahler[c]); var nOrd = new int[so + 2];
        foreach (var c in rv.Segs) { int d = rv.Down[c]; if (d < 0 || rv.Kind[d] != 4 || rv.Strahler[d] != rv.Strahler[c]) nOrd[rv.Strahler[c]]++; }   // streams of each order = their last cells
        var rb = Enumerable.Range(1, Math.Max(0, so - 1)).Where(o => nOrd[o + 1] > 0).Select(o => (double)nOrd[o] / nOrd[o + 1]).ToArray();
        Console.WriteLine("RIVERS (step 3) in " + sw3.ElapsedMilliseconds + " ms: erosion K.T " + kt + " in " + iters + " steps: land cut by up to " + rv.ErodedMaxM.ToString("0") + " m, mean " + rv.ErodedMeanM.ToString("0.0") + " m");
        Console.WriteLine("  lakes " + rv.Lakes + " (" + (100 * lakeA / landA2).ToString("0.00") + "% of the land; Earth 3.7 %, Verpoorter 2014), dry basins " + rv.Dry + " (" + (100 * dryA / landA2).ToString("0.00") + "%)");
        Console.WriteLine("  river cells (width >= " + PlanRivers.WIDTH_MIN + " m, Q >= " + PlanRivers.QMin.ToString("0.000") + " m3/s): " + rv.Segs.Count + "; mouths at the sea " + mouths + ", into lakes/basins " + intoLake
            + "; largest Q " + (rv.Segs.Count > 0 ? rv.Segs.Max(c => rv.Q[c]).ToString("0.0") : "0") + " m3/s (width " + (rv.Segs.Count > 0 ? PlanRivers.Width(rv.Segs.Max(c => rv.Q[c])).ToString("0") : "0") + " m)");
        Console.WriteLine("  widths: 2-5 m " + rv.Segs.Count(c => PlanRivers.Width(rv.Q[c]) < 5) + ", 5-15 m " + rv.Segs.Count(c => PlanRivers.Width(rv.Q[c]) >= 5 && PlanRivers.Width(rv.Q[c]) < 15) + ", 15-40 m " + rv.Segs.Count(c => PlanRivers.Width(rv.Q[c]) >= 15 && PlanRivers.Width(rv.Q[c]) < 40) + ", 40 m+ " + rv.Segs.Count(c => PlanRivers.Width(rv.Q[c]) >= 40));
        Console.WriteLine("  Strahler orders 1.." + so + ", streams per order " + string.Join("/", Enumerable.Range(1, so).Select(o => nOrd[o])) + "; bifurcation ratios " + string.Join(", ", rb.Select(x => x.ToString("0.0"))) + " (Horton/Strahler: 3-5); Hack's exponent " + rv.HackExponent(G).ToString("0.00") + " (Hack 1957: ~0.6)");
        {
            var segf = new List<byte>(); var bw = new System.IO.BinaryWriter(new System.IO.MemoryStream());
            foreach (var c in rv.Segs) { var a = G.Dir[c]; var b = G.Dir[rv.Down[c]]; bw.Write((float)a.X); bw.Write((float)a.Y); bw.Write((float)a.Z); bw.Write((float)b.X); bw.Write((float)b.Y); bw.Write((float)b.Z); bw.Write(rv.Q[c]); bw.Write((byte)rv.Strahler[c]); }
            File.WriteAllBytes(Path.Combine(outDir, "rivers.bin"), ((System.IO.MemoryStream)bw.BaseStream).ToArray());
            var eroded = new float[C]; for (int c = 0; c < C; c++) eroded[c] = (float)rv.H[c];
            var em2 = new float[W0 * H0]; var km = new byte[W0 * H0];
            for (int j = 0; j < H0; j++) for (int i = 0; i < W0; i++) { double lat = (0.5 - (j + 0.5) / H0) * Math.PI, lon = (i + 0.5) / W0 * 2 * Math.PI - Math.PI; var dd = new Vector3D(Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat), -Math.Cos(lat) * Math.Cos(lon)); em2[j * W0 + i] = (float)G.Sample(eroded, dd); km[j * W0 + i] = rv.Kind[G.CellOf(dd)]; }
            Bin(Path.Combine(outDir, "elev_eroded.bin"), em2); File.WriteAllBytes(Path.Combine(outDir, "kind.bin"), km);
        }
        // maps: equirectangular 1024 x 512 of elevation (W0/H0 above are the same size), plate, boundary, water id
        int W = 1024, H = 512; var em = new float[W * H]; var pm = new byte[W * H]; var bm = new byte[W * H]; var wm = new short[W * H];
        for (int j = 0; j < H; j++) for (int i = 0; i < W; i++)
        {
            double lat = (0.5 - (j + 0.5) / H) * Math.PI, lon = (i + 0.5) / W * 2 * Math.PI - Math.PI;
            var dd = new Vector3D(Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat), -Math.Cos(lat) * Math.Cos(lon)); int c = G.CellOf(dd);
            em[j * W + i] = (float)G.Sample(r.Elev, dd); pm[j * W + i] = (byte)r.Plate[c]; bm[j * W + i] = r.Bound[c]; wm[j * W + i] = (short)r.Water[c];
        }
        var tm = new float[W * H]; var rm = new float[W * H]; var ro = new float[W * H]; var bm2 = new byte[W * H];
        for (int j = 0; j < H; j++) for (int i = 0; i < W; i++)
        {
            double lat = (0.5 - (j + 0.5) / H) * Math.PI, lon = (i + 0.5) / W * 2 * Math.PI - Math.PI; var dd = new Vector3D(Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat), -Math.Cos(lat) * Math.Cos(lon));
            int c = G.CellOf(dd); tm[j * W + i] = cl.MeanC[c]; rm[j * W + i] = cl.RainM[c]; ro[j * W + i] = cl.RunoffM[c]; bm2[j * W + i] = bioCell[c];
        }
        Bin(Path.Combine(outDir, "temp.bin"), tm); Bin(Path.Combine(outDir, "rain.bin"), rm); Bin(Path.Combine(outDir, "runoff.bin"), ro); File.WriteAllBytes(Path.Combine(outDir, "biome.bin"), bm2);
        Bin(Path.Combine(outDir, "elev.bin"), em); File.WriteAllBytes(Path.Combine(outDir, "plate.bin"), pm); File.WriteAllBytes(Path.Combine(outDir, "bound.bin"), bm);
        var wb = new byte[wm.Length * 2]; Buffer.BlockCopy(wm, 0, wb, 0, wb.Length); File.WriteAllBytes(Path.Combine(outDir, "water.bin"), wb);
        Console.WriteLine("  maps written (1024 x 512): elev, plate, bound, water; total " + sw.ElapsedMilliseconds + " ms");
        return 0;
    }
    static void Bin(string p, float[] a) { var b = new byte[a.Length * 4]; Buffer.BlockCopy(a, 0, b, 0, b.Length); File.WriteAllBytes(p, b); }
}
