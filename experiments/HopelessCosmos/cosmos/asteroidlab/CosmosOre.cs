// CosmosOre.cs (2026-11-09). HOPELESS COSMOS: THE ORE OF A COSMOS PLANET. Overlord 2026-11-09: "does the planet have ore? I havent seen any veins
// when randomly exploring caves". It had none: CosmosVoxels gave every voxel Stone or a surface material and never read an ore map (Biosphere's
// OreLayout replaces Keen's map in MyPlanetMaterialProvider, which a Cosmos planet does not use for its voxels).
//
// THE MAP: Biosphere's saved ore layout (tools/ore_layout.py, 2026-11-02), ported here so it runs for each planet seed on the planet's OWN
// terrain: Keen's EarthLike deposits (his stamps from the blue channel of Content/Data/PlanetDataFiles/EarthLike/<face>_mat.png), the SAME number
// of each ore per face, each moved inside its own block (the reach rule) to where its geology would put it (USGS Bulletin 1693, Cox & Singer
// 1986: gold veins/placers by mountains and their valleys, silver high and rugged, iron on flat uplands, nickel/cobalt/magnesium on mountain
// flanks and tropical laterite, silicon/uranium on low flat ground; the readings of the terrain are GAME CHOICE, as in ore_layout.py). Ice
// deposits stay where Keen put them. Mixed Ni-Co-Mg spots kept (Overlord 2026-11-02). Same numbers as the script (CENTRE 0.6, MIX 0.3, noise
// 0.15, wet 0.25); the terrain at 512 x 512 a face (the plan's own cells are ~km wide), the deposits on the game's 2048 x 2048.
// THE RULE (measured in Sandbox.Game IL, MyPlanetMaterialProvider.GetMaterialForPosition, 2026-11-09): the map value at the face texcoord
// (MyCubemapData.GetValue), then the first ore of that value with Start <= depth <= Start + Depth (depth below the surface, m); rare ores are
// left out near stations (not modelled: no station tree here). Start/Depth from the planet definition's OreMappings (EarthLike: 3..120 m).
// Faces and texcoords: Biosphere ForestPlan.Dir (measured with MyCubemapHelpers.CalculateSampleTexcoord): 0 front -Z, 1 back +Z, 2 left +X,
// 3 right -X, 4 up +Y, 5 down -Y.
using System; using System.Collections.Generic; using System.Linq; using System.Text.RegularExpressions; using VRageMath;

sealed class CosmosOre
{
    public const int Res = 2048, TR = 512;   // the deposit map, the terrain grid (a face)
    public const double CENTRE = 0.6, MIX_SHARE = 0.3, NOISE = 0.15, WET = 0.25;
    public byte[][] Map;                      // [face][y * Res + x] map value, 255 none
    public readonly List<int>[] Ores = new List<int>[256];      // value -> indices into OreList (Keen's order)
    public readonly List<Tuple<string, float, float>> OreList = new List<Tuple<string, float, float>>();   // (material, Start, Depth)
    public byte[] MatOf;                       // OreList index -> our material index (PlanetMaterials.Ix)
    public double MinStart = double.MaxValue, MaxEnd = 0;
    public readonly List<string> Report = new List<string>();
    // DEEP ORE (Overlord 2026-11-09: "you can do deeper than 110 meters ... ours are solid voxel bodies"). Under its Keen band a deposit goes on
    // down inside its own map footprint, as veins, to the depth of the deepest working mine of that ore (Wikipedia "List of deepest mines",
    // 2026-11: gold Mponeng 4,000 m, uranium Kloof 3,347 m, silver Laronde 3,260 m, nickel Creighton 2,390 m -- its cobalt is a by-product of
    // the same ore; iron LKAB Kiruna main level 1,365 m, Mining Weekly 2013-05-31). Silicon (sand), magnesium (magnesite pits) and ice keep
    // Keen's bands. VeinShare of the footprint's rock is ore (GAME CHOICE, set from the Lab's measure: OreCheck O5).
    public static readonly Dictionary<string, double> DeepMaxM = new Dictionary<string, double> { { "Gold", 4000 }, { "Uranium", 3347 }, { "Silver", 3260 }, { "Nickel", 2390 }, { "Cobalt", 2390 }, { "Iron", 1365 } };
    public static double VeinShare = 0.2, VeinScaleM = 24;
    public float[] DeepEnd = new float[256], BandEnd = new float[256];   // per map value: the deep body's bottom (m), 0 none; the end of its Keen bands
    public double DeepMax;                     // the deepest of all
    int[][] _sat;                              // per face: summed-area table of "a deep-ore value here"
    Noise3 _vein; double _veinT;
    public long BuildMs;

    /// <summary>The OreMappings of a planet definition (the &lt;Definition&gt; whose SubtypeId is planet) in the file's order.</summary>
    public void ReadMappings(string defs, string planet)
    {
        int i = defs.IndexOf("<SubtypeId>" + planet + "</SubtypeId>"); int j = defs.IndexOf("</Definition>", i);
        string e = defs.Substring(i, j - i); int k = e.IndexOf("<OreMappings>"); string om = e.Substring(k, e.IndexOf("</OreMappings>", k) - k);
        foreach (Match m in Regex.Matches(om, "<Ore Value=\"(\\d+)\" Type=\"([^\"]+)\" Start=\"([\\d.]+)\" Depth=\"([\\d.]+)\""))
        {
            int v = int.Parse(m.Groups[1].Value); float s = float.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture), d = float.Parse(m.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture);
            (Ores[v] ?? (Ores[v] = new List<int>())).Add(OreList.Count); OreList.Add(Tuple.Create(m.Groups[2].Value, s, d));
            MinStart = Math.Min(MinStart, s); MaxEnd = Math.Max(MaxEnd, s + d);
        }
    }
    static string OreOf(string type) { int u = type.IndexOf('_'); return u > 0 ? type.Substring(0, u) : type; }

    /// <summary>Face and texcoord (0..1) of a unit direction: the inverse of ForestPlan.Dir.</summary>
    public static void FaceOf(Vector3D d, out int f, out double tx, out double ty)
    {
        double ax = Math.Abs(d.X), ay = Math.Abs(d.Y), az = Math.Abs(d.Z), u, v;
        if (az >= ax && az >= ay) { if (d.Z < 0) { f = 0; u = -d.X / az; v = -d.Y / az; } else { f = 1; u = d.X / az; v = -d.Y / az; } }
        else if (ax >= ay) { if (d.X > 0) { f = 2; u = -d.Z / ax; v = -d.Y / ax; } else { f = 3; u = d.Z / ax; v = -d.Y / ax; } }
        else { if (d.Y > 0) { f = 4; u = -d.X / ay; v = -d.Z / ay; } else { f = 5; u = d.X / ay; v = -d.Z / ay; } }
        tx = (u + 1) * 0.5; ty = (v + 1) * 0.5;
    }
    public static Vector3D DirOf(int f, double u, double v)
    {
        double x, y, z;
        switch (f) { case 0: x = -u; y = -v; z = -1; break; case 1: x = u; y = -v; z = 1; break; case 2: x = 1; y = -v; z = -u; break; case 3: x = -1; y = -v; z = u; break; case 4: x = -u; y = 1; z = -v; break; default: x = u; y = -1; z = -v; break; }
        return Vector3D.Normalize(new Vector3D(x, y, z));
    }

    /// <summary>The map value at a direction (255: none).</summary>
    public byte ValueAt(Vector3D d) { int f; double tx, ty; FaceOf(d, out f, out tx, out ty); int x = Math.Min(Res - 1, (int)(tx * Res)), y = Math.Min(Res - 1, (int)(ty * Res)); return Map[f][y * Res + x]; }
    /// <summary>The ore material (our index) at a direction and depth below the ground (m), 0 none: Keen's rule, then the deep veins.
    /// local: the voxel's position from the planet's centre (m), for the vein pattern.</summary>
    public byte At(Vector3D d, double depth) { return At(d, depth, d * 60000); }
    public byte At(Vector3D d, double depth, Vector3D local)
    {
        if (depth < MinStart || depth > Math.Max(MaxEnd, DeepMax)) return 0;
        byte v = ValueAt(d); var l = Ores[v]; if (l == null) return 0;
        foreach (int k in l) { var o = OreList[k]; if (depth >= o.Item2 && depth <= o.Item2 + o.Item3) return MatOf != null ? MatOf[k] : (byte)(k + 1); }
        if (depth > BandEnd[v] && depth <= DeepEnd[v] && Vein(local)) { int k = l[0]; return MatOf != null ? MatOf[k] : (byte)(k + 1); }
        return 0;
    }
    /// <summary>The vein pattern: thin sheets where |noise| is small (two octaves of Perlin's noise at VeinScaleM), VeinShare of the rock.</summary>
    public bool Vein(Vector3D p)
    {
        if (_vein == null) return false;
        double x = p.X / VeinScaleM, y = p.Y / VeinScaleM, z = p.Z / VeinScaleM;
        double n = _vein.At(x, y, z) + 0.5 * _vein.At(x * 2.03 + 17.1, y * 2.03 - 5.3, z * 2.03 + 9.7);
        return Math.Abs(n) < _veinT;
    }
    /// <summary>After the map is made or loaded: each value's deep bottom, the vein threshold (measured to give VeinShare), the footprint tables.</summary>
    public void PrepareDeep(int seed)
    {
        DeepMax = 0;
        for (int v = 0; v < 256; v++) { DeepEnd[v] = 0; BandEnd[v] = 0; if (Ores[v] == null) continue; foreach (int k in Ores[v]) BandEnd[v] = Math.Max(BandEnd[v], OreList[k].Item2 + OreList[k].Item3); double m; if (DeepMaxM.TryGetValue(OreOf(OreList[Ores[v][0]].Item1), out m)) { DeepEnd[v] = (float)m; DeepMax = Math.Max(DeepMax, m); } }
        _vein = new Noise3(seed * 31 + 4099); var rnd = new Random(seed); var a = new double[20000];
        for (int i = 0; i < a.Length; i++) { double x = rnd.NextDouble() * 1000, y = rnd.NextDouble() * 1000, z = rnd.NextDouble() * 1000; a[i] = Math.Abs(_vein.At(x, y, z) + 0.5 * _vein.At(x * 2.03 + 17.1, y * 2.03 - 5.3, z * 2.03 + 9.7)); }
        Array.Sort(a); _veinT = a[(int)(VeinShare * (a.Length - 1))];
        _sat = new int[6][];
        for (int f = 0; f < 6; f++)
        {
            var t = new int[(Res + 1) * (Res + 1)]; var M = Map[f];
            for (int y = 0; y < Res; y++) { int row = 0; for (int x = 0; x < Res; x++) { row += DeepEnd[M[y * Res + x]] > 0 ? 1 : 0; t[(y + 1) * (Res + 1) + x + 1] = t[y * (Res + 1) + x + 1] + row; } }
            _sat[f] = t;
        }
    }
    /// <summary>True when some deep-ore footprint lies under the directions of a box (box: planet-centred metres). Conservative: a box over a
    /// face edge, or with a corner at the centre, is "maybe".</summary>
    public bool DeepUnder(BoundingBoxD box)
    {
        if (_sat == null || DeepMax <= 0) return false;
        int f0 = -1; int x0 = Res, x1 = -1, y0 = Res, y1 = -1;
        for (int c = 0; c < 8; c++)
        {
            var p = new Vector3D((c & 1) != 0 ? box.Max.X : box.Min.X, (c & 2) != 0 ? box.Max.Y : box.Min.Y, (c & 4) != 0 ? box.Max.Z : box.Min.Z);
            double L = p.Length(); if (L < 1) return true; int f; double tx, ty; FaceOf(p / L, out f, out tx, out ty);
            if (f0 >= 0 && f != f0) return true; f0 = f;
            int X = (int)(tx * Res), Y = (int)(ty * Res); x0 = Math.Min(x0, X); x1 = Math.Max(x1, X); y0 = Math.Min(y0, Y); y1 = Math.Max(y1, Y);
        }
        x0 = Math.Max(0, x0 - 1); y0 = Math.Max(0, y0 - 1); x1 = Math.Min(Res - 1, x1 + 1); y1 = Math.Min(Res - 1, y1 + 1);
        var t = _sat[f0]; int W = Res + 1;
        return t[(y1 + 1) * W + x1 + 1] - t[y0 * W + x1 + 1] - t[(y1 + 1) * W + x0] + t[y0 * W + x0] > 0;
    }

    // ---------------------------------------------------------------- the layout (ore_layout.py, ported)
    /// <summary>keen: the blue channel of Keen's 6 faces (Res x Res, face order as above); height(d): metres above the sea at a direction.</summary>
    public void Build(byte[][] keen, Func<Vector3D, double> height, double R, int seed)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew(); var rng = new Random(seed * 7907 + 20261102);
        var v2o = new string[256]; for (int v = 0; v < 256; v++) if (Ores[v] != null) v2o[v] = OreOf(OreList[Ores[v][0]].Item1);
        var ores = v2o.Where(o => o != null).Distinct().OrderBy(o => o, StringComparer.Ordinal).ToList();
        var keep = new HashSet<string> { "Ice" };
        Map = new byte[6][]; double umMin = 1e9; int noFree = 0;
        for (int f = 0; f < 6; f++)
        {
            // the terrain on the coarse grid, then the scores per ore (each upsampled by nearest to the deposit map)
            var S = Scores(f, height, R, rng, ores);
            var B = keen[f]; var nb = new byte[Res * Res]; for (int i = 0; i < nb.Length; i++) nb[i] = 255;
            var taken = new bool[Res * Res];
            for (int i = 0; i < nb.Length; i++) { var o = v2o[B[i]]; if (o != null && keep.Contains(o)) { nb[i] = B[i]; taken[i] = true; } }
            var nickel = new List<double[]>();   // Y, X, h, w, ultramafic score
            foreach (var o in new[] { "Nickel" }.Concat(ores.Where(x => x != "Nickel")))
            {
                if (keep.Contains(o) || !ores.Contains(o)) continue;
                var stamps = Stamps(B, v2o, o); int n = stamps.Count; if (n == 0) continue;
                int ny = Math.Max(1, (int)Math.Floor(Math.Sqrt(n))), nx = (int)Math.Ceiling(n / (double)ny);
                int[] ey = Lin(ny), ex = Lin(nx); var order = Perm(n, rng); var cand = new List<Tuple<double, int, int, Stamp>>(); int mixed = 0;
                var so = S[o];
                for (int bi = 0; bi < ny; bi++) for (int bj = 0; bj < nx; bj++)
                {
                    int y0 = ey[bi], y1 = ey[bi + 1], x0 = ex[bj], x1 = ex[bj + 1]; var st = stamps[order[(bi * nx + bj) % order.Length]]; int sh = st.H, sw2 = st.W;
                    double cy = (y1 - y0) * (1 - CENTRE) / 2, cx = (x1 - x0) * (1 - CENTRE) / 2;
                    y0 = (int)(y0 + cy); y1 = (int)(y1 - cy); x0 = (int)(x0 + cx); x1 = (int)(x1 - cx);
                    int sy1 = Math.Max(y0 + 1, y1 - sh + 1), sx1 = Math.Max(x0 + 1, x1 - sw2 + 1);
                    if (sy1 <= y0 || sx1 <= x0) continue;
                    if ((o == "Cobalt" || o == "Magnesium") && nickel.Count > 0)
                    {   // the mixed spot: the most ultramafic nickel spot in this block's window takes this ore beside it
                        double[] best = null;
                        foreach (var q in nickel) if (y0 <= q[0] && q[0] < y1 && x0 <= q[1] && q[1] < x1 && q[4] >= umMin && (best == null || q[4] > best[4])) best = q;
                        if (best != null)
                        {
                            int NY = (int)best[0], NX = (int)best[1], nh = (int)best[2], nw = (int)best[3]; bool done = false;
                            foreach (var dd in new[] { new[] { 0, nw }, new[] { nh, 0 }, new[] { 0, -sw2 }, new[] { -sh, 0 }, new[] { nh, nw }, new[] { -sh, -sw2 }, new[] { nh, -sw2 }, new[] { -sh, nw } })
                            {
                                int Y = NY + dd[0], X = NX + dd[1]; if (Y < 0 || X < 0 || Y + sh > Res || X + sw2 > Res) continue;
                                if (!Overlaps(taken, st, Y, X)) { cand.Add(Tuple.Create(best[4], Y, X, st)); mixed++; done = true; break; }
                            }
                            if (done) continue;
                        }
                    }
                    // the best free site in the block's middle part: up to 400 tries, best score first
                    int wW = sx1 - x0, wH = sy1 - y0; var sc = new double[wW * wH];
                    for (int yy = 0; yy < wH; yy++) for (int xx = 0; xx < wW; xx++) sc[yy * wW + xx] = so[(y0 + yy) * Res + x0 + xx];
                    bool ok = false; int bY = 0, bX = 0; double bS = 0;
                    for (int t = 0; t < Math.Min(sc.Length, 400); t++)
                    {
                        int bi2 = 0; double bv = double.NegativeInfinity; for (int q = 0; q < sc.Length; q++) if (sc[q] > bv) { bv = sc[q]; bi2 = q; }
                        if (bv < -0.5) break;
                        int Y = y0 + bi2 / wW, X = x0 + bi2 % wW; if (!Overlaps(taken, st, Y, X)) { ok = true; bY = Y; bX = X; bS = bv; break; }
                        sc[bi2] = -1;
                    }
                    if (!ok) { noFree++; continue; }
                    cand.Add(Tuple.Create(bS, bY, bX, st));
                }
                int drop = cand.Count - n;
                if (drop > 0)
                {   // exactly Keen's number: one drop in each of `drop` equal runs of the block list, the poorest geology in its run
                    var dropset = new HashSet<int>(); int L = cand.Count;
                    for (int r = 0; r < drop; r++) { int a = (int)((long)r * L / drop), b = (int)((long)(r + 1) * L / drop); if (b <= a) continue; int w = a; for (int i = a; i < b; i++) if (cand[i].Item1 < cand[w].Item1) w = i; dropset.Add(w); }
                    cand = cand.Where((c, i) => !dropset.Contains(i)).ToList();
                }
                int placed = 0; var U = S["Cobalt"];
                foreach (var c in cand)
                {
                    var st = c.Item4; int Y = c.Item2, X = c.Item3; if (Overlaps(taken, st, Y, X)) continue;
                    for (int yy = 0; yy < st.H; yy++) for (int xx = 0; xx < st.W; xx++) { byte v = st.V[yy * st.W + xx]; if (v == 0) continue; int p = (Y + yy) * Res + X + xx; nb[p] = v; taken[p] = true; }
                    placed++; if (o == "Nickel") nickel.Add(new double[] { Y, X, st.H, st.W, U[Y * Res + X] });
                }
                if (o == "Nickel" && nickel.Count > 0) { var us = nickel.Select(q => q[4]).OrderBy(x => x).ToList(); umMin = us[Math.Max(0, Math.Min(us.Count - 1, (int)Math.Floor(us.Count * (1 - MIX_SHARE))))]; }
                Report.Add(string.Format("face {0} {1,-9} Keen deposits {2,5}  ours {3,5}{4}", f, o, n, placed, mixed > 0 ? "; " + mixed + " beside an ultramafic nickel spot" : ""));
            }
            Map[f] = nb;
        }
        Report.Add("blocks with no free site: " + noFree); BuildMs = sw.ElapsedMilliseconds;
    }

    sealed class Stamp { public int H, W; public byte[] V; }
    static bool Overlaps(bool[] taken, Stamp st, int Y, int X)
    {
        for (int yy = 0; yy < st.H; yy++) for (int xx = 0; xx < st.W; xx++) if (st.V[yy * st.W + xx] != 0 && taken[(Y + yy) * Res + X + xx]) return true;
        return false;
    }
    static int[] Lin(int n) { var a = new int[n + 1]; for (int i = 0; i <= n; i++) a[i] = (int)(i * (double)Res / n); return a; }
    static int[] Perm(int n, Random r) { var a = Enumerable.Range(0, n).ToArray(); for (int i = n - 1; i > 0; i--) { int j = r.Next(i + 1); int t = a[i]; a[i] = a[j]; a[j] = t; } return a; }

    /// <summary>Keen's deposits of one ore: 8-connected groups of its map values, each cut to its bounding box (values in place, 0 outside).</summary>
    static List<Stamp> Stamps(byte[] B, string[] v2o, string ore)
    {
        var lab = new int[Res * Res]; var list = new List<Stamp>(); var stack = new Stack<int>(); int id = 0;
        for (int s = 0; s < B.Length; s++)
        {
            if (lab[s] != 0 || v2o[B[s]] != ore) continue;
            id++; int y0 = int.MaxValue, y1 = -1, x0 = int.MaxValue, x1 = -1; var px = new List<int>(); stack.Push(s); lab[s] = id;
            while (stack.Count > 0)
            {
                int p = stack.Pop(); px.Add(p); int py = p / Res, pxx = p % Res; y0 = Math.Min(y0, py); y1 = Math.Max(y1, py); x0 = Math.Min(x0, pxx); x1 = Math.Max(x1, pxx);
                for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                {
                    int ny = py + dy, nx = pxx + dx; if (ny < 0 || nx < 0 || ny >= Res || nx >= Res) continue; int q = ny * Res + nx;
                    if (lab[q] == 0 && v2o[B[q]] == ore) { lab[q] = id; stack.Push(q); }
                }
            }
            var st = new Stamp { H = y1 - y0 + 1, W = x1 - x0 + 1 }; st.V = new byte[st.H * st.W];
            foreach (int p in px) st.V[(p / Res - y0) * st.W + p % Res - x0] = B[p];
            list.Add(st);
        }
        return list;
    }

    // ---------------------------------------------------------------- the geology scores (ore_layout.py terrain() and scores())
    static double N01(double x, double lo, double hi) { return Math.Max(0, Math.Min(1, (x - lo) / (hi - lo))); }
    Dictionary<string, float[]> Scores(int f, Func<Vector3D, double> height, double R, Random rng, List<string> ores)
    {
        int n = TR; var m = new double[n * n]; var lat = new double[n * n];
        System.Threading.Tasks.Parallel.For(0, n, y => { for (int x = 0; x < n; x++) { var d = DirOf(f, (x + 0.5) / n * 2 - 1, (y + 0.5) / n * 2 - 1); m[y * n + x] = height(d); lat[y * n + x] = Math.Asin(Math.Max(-1, Math.Min(1, d.Y))) * 180 / Math.PI; } });
        double PX = (Math.PI / 2) * R / n;       // metres a terrain cell at the face's middle
        int k = Math.Max(3, (int)Math.Round(1000 / PX) | 1), k2 = Math.Max(5, (int)Math.Round(41 * (Math.PI / 2) * R / Res / PX) | 1);   // ~1 km window; near_mount ~41 map pixels
        var slope = new double[n * n];
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
        {
            int xa = Math.Max(0, x - 1), xb = Math.Min(n - 1, x + 1), ya = Math.Max(0, y - 1), yb = Math.Min(n - 1, y + 1);
            double gx = (m[y * n + xb] - m[y * n + xa]) / ((xb - xa) * PX), gy = (m[yb * n + x] - m[ya * n + x]) / ((yb - ya) * PX);
            slope[y * n + x] = Math.Atan(Math.Sqrt(gx * gx + gy * gy)) * 180 / Math.PI;
        }
        double[] mx = Filter(m, n, k, Math.Max), mn = Filter(m, n, k, Math.Min); var mean = Mean(m, n, k);
        var mount = new double[n * n]; var vfl = new double[n * n]; var flatup = new double[n * n]; var lowflat = new double[n * n]; var land = new double[n * n];
        for (int i = 0; i < n * n; i++)
        {
            double relief = mx[i] - mn[i], valley = mean[i] - m[i], s = slope[i];
            mount[i] = N01(relief, 150, 900) * N01(s, 8, 30);
            flatup[i] = N01(m[i], 300, 2500) * (1 - N01(s, 3, 12)) * (1 - N01(relief, 100, 500));
            lowflat[i] = (1 - N01(m[i], 50, 600)) * (1 - N01(s, 2, 8));
            vfl[i] = N01(valley, 5, 60) * (1 - N01(s, 3, 10)); land[i] = m[i] > 0 ? 1 : 0;
        }
        var nearMount = Filter(mount, n, k2, Math.Max);
        var S = new Dictionary<string, double[]>();
        Func<Func<int, double>, double[]> mk = g => { var a = new double[n * n]; for (int i = 0; i < n * n; i++) a[i] = g(i); return a; };
        S["Gold"] = mk(i => Math.Max(mount[i], vfl[i] * nearMount[i]));
        S["Silver"] = mk(i => N01(m[i], 800, 3500) * N01(mx[i] - mn[i], 200, 1000));
        S["Iron"] = flatup;
        S["Nickel"] = mk(i => Math.Max(0.8 * mount[i] * N01(m[i], 200, 2500), (Math.Abs(lat[i]) < 30 ? 1 : 0) * (1 - N01(slope[i], 3, 12)) * N01(m[i], 50, 1500)));
        S["Cobalt"] = mk(i => 0.8 * mount[i] * N01(m[i], 200, 2500));
        S["Magnesium"] = mk(i => Math.Max(0.8 * mount[i] * N01(m[i], 200, 2500), vfl[i] * lowflat[i]));
        S["Silicon"] = mk(i => Math.Max(lowflat[i], vfl[i]));
        S["Platinum"] = mk(i => Math.Max(0.8 * mount[i] * N01(m[i], 200, 2500), vfl[i] * nearMount[i]));
        S["Uranium"] = mk(i => Math.Max(lowflat[i], vfl[i]) * (1 - N01(slope[i], 2, 8)));
        // up to the deposit map (nearest), with the noise per map pixel and the wet weight
        var o = new Dictionary<string, float[]>(); int sc = Res / n;
        foreach (var ore in ores.Concat(new[] { "Cobalt" }).Distinct())
        {
            double[] s; if (!S.TryGetValue(ore, out s)) s = new double[n * n];
            var a = new float[Res * Res];
            for (int y = 0; y < Res; y++) for (int x = 0; x < Res; x++) { int c = (y / sc) * n + x / sc; double W = land[c] + (1 - land[c]) * WET; a[y * Res + x] = (float)((s[c] + NOISE * rng.NextDouble()) * W); }
            o[ore] = a;
        }
        return o;
    }
    static double[] Filter(double[] a, int n, int k, Func<double, double, double> op)
    {   // separable max/min filter, window k (odd), edges clamped (scipy's mode 'reflect' differs only at the border)
        int r = k / 2; var t = new double[n * n]; var o = new double[n * n];
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { double v = a[y * n + x]; for (int d = -r; d <= r; d++) { int xx = Math.Max(0, Math.Min(n - 1, x + d)); v = op(v, a[y * n + xx]); } t[y * n + x] = v; }
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { double v = t[y * n + x]; for (int d = -r; d <= r; d++) { int yy = Math.Max(0, Math.Min(n - 1, y + d)); v = op(v, t[yy * n + x]); } o[y * n + x] = v; }
        return o;
    }
    static double[] Mean(double[] a, int n, int k)
    {
        int r = k / 2; var t = new double[n * n]; var o = new double[n * n];
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { double v = 0; for (int d = -r; d <= r; d++) v += a[y * n + Math.Max(0, Math.Min(n - 1, x + d))]; t[y * n + x] = v / k; }
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { double v = 0; for (int d = -r; d <= r; d++) v += t[Math.Max(0, Math.Min(n - 1, y + d)) * n + x]; o[y * n + x] = v / k; }
        return o;
    }

    // ---------------------------------------------------------------- cache (one file a planet seed)
    public void Save(string path)
    {
        using (var fs = System.IO.File.Create(path)) using (var gz = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionLevel.Optimal))
        { var w = new System.IO.BinaryWriter(gz); w.Write(0x4F534348); w.Write(1); w.Write(Res); for (int f = 0; f < 6; f++) w.Write(Map[f]); }
    }
    public bool Load(string path)
    {
        try
        {
            using (var fs = System.IO.File.OpenRead(path)) using (var gz = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionMode.Decompress))
            {
                var r = new System.IO.BinaryReader(gz); if (r.ReadInt32() != 0x4F534348 || r.ReadInt32() != 1 || r.ReadInt32() != Res) return false;
                Map = new byte[6][]; for (int f = 0; f < 6; f++) { Map[f] = r.ReadBytes(Res * Res); if (Map[f].Length != Res * Res) return false; }
                return true;
            }
        }
        catch (Exception) { return false; }
    }

    /// <summary>The blue channel of a PNG (Keen's _mat.png), Res x Res. System.Drawing (the game ships it; mono: libgdiplus).</summary>
    public static unsafe byte[] Blue(string png)
    {
        using (var bmp = new System.Drawing.Bitmap(png))
        {
            if (bmp.Width != Res || bmp.Height != Res) throw new Exception(png + ": " + bmp.Width + " x " + bmp.Height + ", not " + Res);
            var bd = bmp.LockBits(new System.Drawing.Rectangle(0, 0, Res, Res), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var o = new byte[Res * Res];
            try { for (int y = 0; y < Res; y++) { byte* row = (byte*)bd.Scan0 + y * bd.Stride; for (int x = 0; x < Res; x++) o[y * Res + x] = row[x * 4]; } }   // BGRA: blue first
            finally { bmp.UnlockBits(bd); }
            return o;
        }
    }
    /// <summary>Lab tools: COSMOS_ORE=&lt;a cached map&gt; gives a reader the planet's ore (null when unset).</summary>
    public static CosmosOre FromEnv(string defs, PlanetMaterials M, int seed)
    {
        var f = Environment.GetEnvironmentVariable("COSMOS_ORE"); if (string.IsNullOrEmpty(f)) return null;
        var o = new CosmosOre(); o.ReadMappings(defs, "EarthLike"); if (!o.Load(f)) throw new Exception("COSMOS_ORE: cannot read " + f);
        o.PrepareDeep(seed); o.MatOf = o.OreList.Select(t => M.Ix(t.Item1)).ToArray(); return o;
    }
    public static readonly string[] FaceNames = { "front", "back", "left", "right", "up", "down" };
}
