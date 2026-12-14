// PlanetBody.cs (2026-11-07). AsteroidLab part 2: a Hopeless Cosmos test planet, run through the GAME'S OWN voxel storage, outside the game.
// Overlord 2026-11-07: "start creating some planetary bodies in asteroidlab modifying asteroidlab as we go".
//
// THE BODY (our own shape, no heightmap): a sphere of radius R, its surface moved by 3-D fractal noise sampled AT THE POINT ITSELF (so the
// ground can fold over itself: overhangs and arches), minus PLANNED CAVES: a list of tunnels (capsules) made before any voxel is read,
// each starting at a known surface mouth. A spatial hash (256 m cells) gives each voxel only the tunnels near it.
// The SURFACE ANSWER (what the game's Shape would be asked: the ground height in a direction) comes from the same shape: the outermost
// point along the ray where the shape turns solid.
//
// WHAT IT MEASURES:
//   1. storage: the game's MyOctreeStorage over our provider; size and tree height
//   2. time per 32^3 read at every LOD (the game's ReadRange calling our provider) -- for comparison: Caverns 1.14.0 in game,
//      LOD 2: 115 ms carve + 150 ms paint per block
//   3. surface agreement: N random directions; the game's LOD-0 voxels 2 m above our surface answer must be air, 2 m below rock --
//      except at planned cave mouths, which the plan names (counted apart)
//   4. caves: every planned mouth read back from the game's voxels: open?
//   5. pictures, rendered from the game's own reads: a 512 m vertical cut through a cave mouth (LOD 0) and the whole planet's
//      equator (a far LOD). Written as PPM, turned to PNG by the runner script.
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Reflection;
using VRage.Voxels; using VRageMath;

class Tunnel { public Vector3D A, B; public double Ra, Rb; public bool Mouth; }

/// <summary>The test body. All lengths in metres, positions in storage-local metres.</summary>
class BodyShape
{
    public double R, Amp; public Vector3D C; public int Octaves = 6; public double BaseWave = 9000;   // largest feature 9 km
    public readonly List<Tunnel> Tunnels = new List<Tunnel>();
    readonly Dictionary<long, List<Tunnel>> _grid = new Dictionary<long, List<Tunnel>>();
    const double Cell = 256;
    readonly Noise3 _n;
    public BodyShape(double r, double amp, Vector3D c, int seed) { R = r; Amp = amp; C = c; _n = new Noise3(seed); }

    /// <summary>Fractal noise at the point itself, -1..1 (sum of octaves, each half the wave and half the height).</summary>
    public double Fbm(Vector3D p, int maxOct)
    {
        double s = 0, a = 1, w = BaseWave, norm = 0;
        for (int o = 0; o < maxOct; o++) { s += a * _n.At(p.X / w + o * 17.1, p.Y / w + o * 31.7, p.Z / w + o * 7.3); norm += a; a *= 0.5; w *= 0.5; }
        return s / norm;
    }

    /// <summary>Ground without caves: positive = rock. 'detail' = the smallest wave worth adding at this voxel size.</summary>
    public double Ground(Vector3D p, double voxel)
    {
        int oct = Octaves; double w = BaseWave; int k = 0; while (k < Octaves && w >= voxel) { w *= 0.5; k++; } oct = Math.Max(1, k);   // no waves smaller than a voxel
        double d = (p - C).Length();
        return R + Amp * Fbm(p, oct) - d;
    }

    public double CaveSdf(Vector3D p)       // > 0 outside every tunnel
    {
        List<Tunnel> list; if (!_grid.TryGetValue(Key(p), out list)) return 1e9;
        double best = 1e9;
        foreach (var t in list)
        {
            var ab = t.B - t.A; double h = MathHelper.Clamp(Vector3D.Dot(p - t.A, ab) / ab.LengthSquared(), 0, 1);
            double dd = (p - (t.A + ab * h)).Length() - (t.Ra + (t.Rb - t.Ra) * h);
            if (dd < best) best = dd;
        }
        return best;
    }

    public double Density(Vector3D p, double voxel) { return Math.Min(Ground(p, voxel), CaveSdf(p)); }

    /// <summary>The surface answer: outermost radius along dir where the ground (no caves) is solid. Steps 1 m inside the noise band.</summary>
    public double SurfaceRadius(Vector3D dir)
    {
        for (double r = R + Amp + 2; r > R - Amp - 2; r -= 1.0) if (Ground(C + dir * r, 1) > 0) return r;
        return R - Amp;
    }

    /// <summary>Plans n cave systems: each a chain of 4-8 tunnels from a surface mouth down to 40-400 m deep.</summary>
    public void PlanCaves(int n, int seed)
    {
        var rnd = new Random(seed);
        for (int i = 0; i < n; i++)
        {
            var dir = RandomDir(rnd); double sr = SurfaceRadius(dir);
            var a = C + dir * (sr + 4);                               // the mouth starts just above the ground
            double r0 = 6 + rnd.NextDouble() * 6;
            var heading = Vector3D.Normalize(-dir + RandomDir(rnd) * 0.6);
            int segs = 4 + rnd.Next(5);
            for (int s = 0; s < segs; s++)
            {
                double len = 60 + rnd.NextDouble() * 140;
                var b = a + heading * len; double r1 = 5 + rnd.NextDouble() * (s == segs - 1 ? 30 : 12);   // the last one a hall
                var t = new Tunnel { A = a, B = b, Ra = r0, Rb = r1, Mouth = s == 0 };
                Tunnels.Add(t); Index(t);
                a = b; r0 = r1;
                heading = Vector3D.Normalize(heading + RandomDir(rnd) * 0.5 - dir * 0.15);
            }
        }
    }

    void Index(Tunnel t)
    {
        double pad = Math.Max(t.Ra, t.Rb) + 2;
        var mn = Vector3D.Min(t.A, t.B) - pad; var mx = Vector3D.Max(t.A, t.B) + pad;
        for (long x = (long)Math.Floor(mn.X / Cell); x <= (long)Math.Floor(mx.X / Cell); x++)
        for (long y = (long)Math.Floor(mn.Y / Cell); y <= (long)Math.Floor(mx.Y / Cell); y++)
        for (long z = (long)Math.Floor(mn.Z / Cell); z <= (long)Math.Floor(mx.Z / Cell); z++)
        {
            long k = (x & 0x1FFFFF) << 42 | (y & 0x1FFFFF) << 21 | (z & 0x1FFFFF);
            List<Tunnel> l; if (!_grid.TryGetValue(k, out l)) _grid[k] = l = new List<Tunnel>(); l.Add(t);
        }
    }
    static long Key(Vector3D p) { long x = (long)Math.Floor(p.X / Cell), y = (long)Math.Floor(p.Y / Cell), z = (long)Math.Floor(p.Z / Cell); return (x & 0x1FFFFF) << 42 | (y & 0x1FFFFF) << 21 | (z & 0x1FFFFF); }
    public static Vector3D RandomDir(Random r) { return CosmosRand.Dir(r); }
}

class BodyProvider : IMyStorageDataProvider
{
    public BodyShape S; public long Voxels, Calls; public PlanetMaterials M; public byte Stone = 1;
    public int SerializedSize { get { return 0; } }
    public void WriteTo(Stream s) { }
    public void ReadFrom(int v, Stream s, int size, ref bool old) { }
    public void ReadRange(MyStorageData target, MyStorageDataTypeFlags dataType, ref Vector3I writeOffset, int lod, ref Vector3I min, ref Vector3I max)
    {
        System.Threading.Interlocked.Increment(ref Calls);
        double scale = 1 << lod;
        for (int z = min.Z; z <= max.Z; z++) for (int y = min.Y; y <= max.Y; y++) for (int x = min.X; x <= max.X; x++)
        {
            var p = new Vector3D((x + 0.5) * scale, (y + 0.5) * scale, (z + 0.5) * scale);
            var q = new Vector3I(x, y, z) - min + writeOffset; int li = target.ComputeLinear(ref q);
            double dc = (p - S.C).Length();
            double f;
            if (dc > S.R + S.Amp + scale) f = 0; else if (dc < S.R - S.Amp - scale && S.CaveSdf(p) > scale) f = 1;   // far outside / deep inside: no noise needed
            else f = MathHelper.Clamp(0.5 + S.Density(p, scale) / scale, 0, 1);
            if ((dataType & MyStorageDataTypeFlags.Content) != 0) target.Content(li, (byte)(f * 255));
            if ((dataType & MyStorageDataTypeFlags.Material) != 0) target.Material(li, f <= 0 || M == null ? Stone : MaterialAt(p, scale));
            Voxels++;
        }
    }
    /// <summary>The ground material at p (Biosphere's choice over the game's EarthLike rules). Depth under the ground = the ground value (the
    /// shape's distance estimate: the radial part has slope 1); the normal = the ground's gradient (central differences, h = the voxel size,
    /// at least 2 m). Deeper than 110 m (EarthLike's deepest layer stack is 105 m): the game's subsurface stone without asking.</summary>
    public byte MaterialAt(Vector3D p, double scale)
    {
        double g = S.Ground(p, scale); if (g > 110) return Stone;
        double h = Math.Max(2, scale);
        var grad = new Vector3D(S.Ground(p + new Vector3D(h, 0, 0), scale) - S.Ground(p - new Vector3D(h, 0, 0), scale),
                                S.Ground(p + new Vector3D(0, h, 0), scale) - S.Ground(p - new Vector3D(0, h, 0), scale),
                                S.Ground(p + new Vector3D(0, 0, h), scale) - S.Ground(p - new Vector3D(0, 0, h), scale));
        var n = grad.LengthSquared() > 0 ? -Vector3D.Normalize(grad) : Vector3D.Up;
        var local = p - S.C; double dc = local.Length(); var up = local / dc;
        return M.At(local, dc + Math.Max(0, g), Math.Max(0, g), up, n);
    }
    public void ReadRange(ref MyVoxelDataRequest req, bool detectOnly) { if (detectOnly) return; var off = req.Offset; var mn = req.MinInLod; var mx = req.MaxInLod; ReadRange(req.Target, req.RequestedData, ref off, req.Lod, ref mn, ref mx); }
    public void DebugDraw(ref MatrixD m) { }
    public void ReindexMaterials(Dictionary<byte, byte> map) { }
    public ContainmentType Intersect(BoundingBoxI box, int lod) { return ContainmentType.Intersects; }
    public bool Intersect(ref LineD line, out double a, out double b) { a = 0; b = 0; return false; }
    public void Close() { }
    public void PostProcess(VrVoxelMesh mesh, MyStorageDataTypeFlags t) { }
}

static class PlanetLab
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    public static int Run(double diamKm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var sg = Assembly.Load("Sandbox.Game");
        var octT = sg.GetType("Sandbox.Engine.Voxels.MyOctreeStorage");
        double R = diamKm * 500, amp = Math.Min(6000, R * 0.06);
        int size = 32; while (size < 2 * (R + amp)) size *= 2;                  // the game's FindBestOctreeSize rule
        var shape = new BodyShape(R, amp, new Vector3D(size / 2.0), 1234);
        var sw = Stopwatch.StartNew();
        shape.PlanCaves(400, 99);
        Console.WriteLine("PLANET " + diamKm + " km across: radius " + R + " m, relief +-" + amp + " m (3-D noise, " + shape.Octaves + " octaves, largest 9 km), storage " + size
            + "; planned caves: 400 systems, " + shape.Tunnels.Count + " tunnels, planned in " + sw.ElapsedMilliseconds + " ms");
        var prov = new BodyProvider { S = shape };
        var st = Activator.CreateInstance(octT, Any, null, new object[] { prov, new Vector3I(size) }, null);
        int h = (int)octT.GetField("m_treeHeight", Any).GetValue(st);
        var rd = octT.GetMethod("ReadRange", Any, null, new[] { typeof(MyStorageData), typeof(MyStorageDataTypeFlags), typeof(int), typeof(Vector3I), typeof(Vector3I) }, null);
        var flags = MyStorageDataTypeFlags.Content;
        Func<Vector3I, Vector3I, int, MyStorageData> Read = (mn, mx, lod) => { var d = new MyStorageData(flags); d.Resize(mn, mx); rd.Invoke(st, new object[] { d, flags, lod, mn, mx }); return d; };
        Console.WriteLine("  storage: the game's MyOctreeStorage, tree height " + h);

        // 2. time per 32^3 read at each LOD, at the surface (8 places each)
        var rnd = new Random(7);
        Console.WriteLine("  time per 32^3 read at the surface (the game's ReadRange -> our provider), ms:");
        for (int lod = 0; lod <= Math.Min(h + 4, 12); lod++)
        {
            double tot = 0; int n = 8;
            for (int i = 0; i < n; i++)
            {
                var dir = BodyShape.RandomDir(rnd); var p = shape.C + dir * shape.SurfaceRadius(dir);
                var c = new Vector3I((int)(p.X / (1 << lod)), (int)(p.Y / (1 << lod)), (int)(p.Z / (1 << lod))) - new Vector3I(16);
                var t = Stopwatch.StartNew(); Read(c, c + new Vector3I(31), lod); tot += t.Elapsed.TotalMilliseconds;
            }
            Console.WriteLine("    lod " + lod + " (" + (1 << lod) + " m voxels, block " + (32 << lod) + " m): " + (tot / n).ToString("0.0"));
        }

        // 3. surface agreement
        int agree = 0, atMouth = 0, wrong = 0; var wrongNotes = new List<string>();
        for (int i = 0; i < 300; i++)
        {
            var dir = BodyShape.RandomDir(rnd); double sr = shape.SurfaceRadius(dir);
            var above = shape.C + dir * (sr + 2); var below = shape.C + dir * (sr - 2);
            byte ca = Read(V(above), V(above), 0).Content(0), cb = Read(V(below), V(below), 0).Content(0);
            if (ca < 128 && cb >= 128) agree++;
            else if (shape.CaveSdf(below) < 0) atMouth++;
            else { wrong++; if (wrongNotes.Count < 3) wrongNotes.Add("above " + ca + " below " + cb + " at r " + sr.ToString("0")); }
        }
        Console.WriteLine("  surface answer vs the game's voxels (300 directions, 2 m above air / 2 m below rock): agree " + agree + ", at a planned cave " + atMouth + ", WRONG " + wrong + (wrong > 0 ? " (" + string.Join("; ", wrongNotes) + ")" : ""));

        // 4. planned mouths open?
        int open = 0, mouths = 0; Tunnel shown = null;
        foreach (var t in shape.Tunnels) if (t.Mouth)
        {
            mouths++; var dir = Vector3D.Normalize(t.A - shape.C); double sr = shape.SurfaceRadius(dir);
            var probe = shape.C + dir * (sr - 1.5);
            if (Read(V(probe), V(probe), 0).Content(0) < 128) { open++; if (shown == null) shown = t; }
        }
        Console.WriteLine("  planned cave mouths open in the game's voxels: " + open + " of " + mouths);

        // 5. pictures from the game's reads
        if (shown != null)
        {
            // the cut follows the cave's first tunnel (the plane holds 'up' and the tunnel's sideways heading), 1 m per pixel
            var up = Vector3D.Normalize(shown.A - shape.C); var run = shown.B - shown.A; run -= up * Vector3D.Dot(run, up);
            var side = run.LengthSquared() > 1 ? Vector3D.Normalize(run) : Vector3D.Normalize(Vector3D.Cross(up, Vector3D.Right));
            int W = 1024, H = 512; var img = new byte[W * H * 3];
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
            {
                var p = shown.A + side * (x - 200) + up * (60 - y);
                byte c = Read(V(p), V(p), 0).Content(0);
                int o = (y * W + x) * 3; if (c >= 128) { img[o] = 150; img[o + 1] = 130; img[o + 2] = 110; } else { img[o] = 30; img[o + 1] = 40; img[o + 2] = 60; }
            }
            Ppm(Path.Combine(outDir, "cut-cave-mouth-lod0.ppm"), W, H, img);
        }
        {
            int lod = 0; while ((size >> lod) > 512) lod++;
            int W = size >> lod; var img = new byte[W * W * 3]; int zc = (int)(shape.C.Z / (1 << lod));
            var d = Read(new Vector3I(0, 0, zc), new Vector3I(W - 1, W - 1, zc), lod);
            for (int y = 0; y < W; y++) for (int x = 0; x < W; x++)
            {
                var q = new Vector3I(x, W - 1 - y, 0); byte c = d.Content(d.ComputeLinear(ref q));
                int o = (y * W + x) * 3; img[o] = img[o + 1] = img[o + 2] = (byte)(20 + c * 0.6);
            }
            Ppm(Path.Combine(outDir, "equator-lod" + lod + ".ppm"), W, W, img);
            Console.WriteLine("  pictures (from the game's reads): cut-cave-mouth-lod0 (1024 x 512 m along the first cave), equator-lod" + lod + " (" + (1 << lod) + " m per pixel)");
        }
        Console.WriteLine("  provider: " + prov.Calls + " reads, " + prov.Voxels + " voxels made");
        GC.KeepAlive(st);
        return wrong;
    }

    /// <summary>--planet-mats: the test planet with Biosphere's ground materials. Writes the surface map (equirectangular), close patches read
    /// back from the game's own storage, and the material shares.</summary>
    public static int Materials(double diamKm, string outDir, string csv, string manifest, string defs)
    {
        Directory.CreateDirectory(outDir);
        var sg = Assembly.Load("Sandbox.Game");
        var octT = sg.GetType("Sandbox.Engine.Voxels.MyOctreeStorage");
        double R = diamKm * 500, amp = Math.Min(6000, R * 0.06);
        int size = 32; while (size < 2 * (R + amp)) size *= 2;
        var shape = new BodyShape(R, amp, new Vector3D(size / 2.0), 1234); shape.PlanCaves(400, 99);   // the same body as --planet
        var sw = Stopwatch.StartNew();
        var M = new PlanetMaterials(csv, manifest, defs, R, amp);
        Console.WriteLine("PLANET " + diamKm + " km, MATERIALS: " + (M.Ok ? "OK" : "FAILED") + " in " + sw.ElapsedMilliseconds + " ms. " + M.Note);
        if (!M.Ok) return 1;
        var prov = new BodyProvider { S = shape, M = M }; prov.Stone = M.Ix("Stone");
        var st = Activator.CreateInstance(octT, Any, null, new object[] { prov, new Vector3I(size) }, null);
        var rd = octT.GetMethod("ReadRange", Any, null, new[] { typeof(MyStorageData), typeof(MyStorageDataTypeFlags), typeof(int), typeof(Vector3I), typeof(Vector3I) }, null);
        var flags = MyStorageDataTypeFlags.ContentAndMaterial;
        Func<Vector3I, byte[]> Read1 = v => { var d = new MyStorageData(flags); d.Resize(v, v); rd.Invoke(st, new object[] { d, flags, 0, v, v }); return new[] { d.Content(0), d.Material(0) }; };

        // surface radius along a direction: 16 m steps down from the top of the relief, then 0.25 m (the outermost solid; overhangs count)
        Func<Vector3D, double> Surf = dir =>
        {
            double r = R + amp + 2; while (r > R - amp - 2 && shape.Ground(shape.C + dir * r, 1) <= 0) r -= 16;
            double lo = r, hi = r + 16; for (int i = 0; i < 7; i++) { double m = (lo + hi) / 2; if (shape.Ground(shape.C + dir * m, 1) > 0) lo = m; else hi = m; }
            return lo;
        };

        // 0. sea level: our relief is not EarthLike's, so Water's datum (+1040 m) drowned 97 % of the body (measured 2026-11-07). The sea is set
        //    where 70.8 % of the surface is under it: Earth's ocean share (NOAA, "How much water is in the ocean?", 361 of 510 million km2).
        //    GAME CHOICE until our bodies get their own water from Hopeless Waters. Area-true sample: uniform random directions.
        {
            var rs = new Random(3); var hs = new double[20000]; var sl = new double[20000];
            System.Threading.Tasks.Parallel.For(0, hs.Length, k => { Vector3D d; lock (rs) d = BodyShape.RandomDir(rs); double sr = Surf(d); hs[k] = sr - R;
                var p = shape.C + d * (sr - 0.5); double h = 2; var gr = new Vector3D(shape.Ground(p + new Vector3D(h, 0, 0), 1) - shape.Ground(p - new Vector3D(h, 0, 0), 1), shape.Ground(p + new Vector3D(0, h, 0), 1) - shape.Ground(p - new Vector3D(0, h, 0), 1), shape.Ground(p + new Vector3D(0, 0, h), 1) - shape.Ground(p - new Vector3D(0, 0, h), 1));
                sl[k] = MathHelper.ToDegrees(Math.Acos(MathHelper.Clamp(Vector3D.Dot(-Vector3D.Normalize(gr), d), -1, 1))); });
            Array.Sort(hs); Array.Sort(sl);
            M.SeaUp = hs[(int)(0.708 * hs.Length)];
            Console.WriteLine("  ground height over R (20,000 area-true samples): min " + hs[0].ToString("0") + ", median " + hs[hs.Length / 2].ToString("0") + ", max " + hs[hs.Length - 1].ToString("0")
                + " m; sea set to " + M.SeaUp.ToString("0") + " m (70.8 % under it). Slope: median " + sl[sl.Length / 2].ToString("0.0") + ", 75 % " + sl[sl.Length * 3 / 4].ToString("0.0") + ", 95 % " + sl[sl.Length * 95 / 100].ToString("0.0") + " deg");
        }

        // 1. the game's storage gives back what the material code chose (LOD 0, 0.5 m under the ground, 400 places)
        var rnd = new Random(11); int same = 0, diff = 0; var notes = new List<string>();
        for (int i = 0; i < 400; i++)
        {
            var dir = BodyShape.RandomDir(rnd); double sr = Surf(dir); var p = shape.C + dir * (sr - 0.5); var v = V(p);
            var got = Read1(v); if (got[0] < 128) { i--; continue; }      // not solid at that voxel (a cave or an edge): pick another place
            byte expect = prov.MaterialAt(new Vector3D(v.X + 0.5, v.Y + 0.5, v.Z + 0.5), 1);
            if (got[1] == expect) same++; else { diff++; if (notes.Count < 4) notes.Add(M.Names[got[1]] + " vs " + M.Names[expect]); }
        }
        Console.WriteLine("  the game's storage (MyOctreeStorage.ReadRange, LOD 0) vs the material code, 400 surface voxels: same " + same + ", DIFFERENT " + diff + (diff > 0 ? " (" + string.Join("; ", notes) + ")" : ""));

        // 2. the surface map: 1024 x 512, the material 0.5 m under the ground and the ground height
        int W = 1024, H = 512; var map = new byte[W * H]; var hgt = new float[W * H]; sw.Restart();
        System.Threading.Tasks.Parallel.For(0, H, j =>
        {
            double lat = (0.5 - (j + 0.5) / H) * Math.PI;
            for (int i = 0; i < W; i++)
            {
                double lon = (i + 0.5) / W * 2 * Math.PI - Math.PI;
                var dir = new Vector3D(Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat), -Math.Cos(lat) * Math.Cos(lon));   // Water's lat/lon
                double sr = Surf(dir); hgt[j * W + i] = (float)(sr - R);
                map[j * W + i] = prov.MaterialAt(shape.C + dir * (sr - 0.5), 1);
            }
        });
        Console.WriteLine("  surface map " + W + " x " + H + " (" + (2 * Math.PI * R / W).ToString("0") + " m a pixel at the equator) in " + sw.ElapsedMilliseconds + " ms");
        File.WriteAllBytes(Path.Combine(outDir, "map.bin"), map);
        var hb = new byte[hgt.Length * 4]; Buffer.BlockCopy(hgt, 0, hb, 0, hb.Length); File.WriteAllBytes(Path.Combine(outDir, "height.bin"), hb);
        var cnt = new long[256]; foreach (var b in map) cnt[b]++;
        var order = new List<int>(); for (int k = 0; k < 256; k++) if (cnt[k] > 0) order.Add(k); order.Sort((a, b) => cnt[b].CompareTo(cnt[a]));
        Console.WriteLine("  surface shares (map pixels, not area-weighted): " + string.Join(", ", order.ConvertAll(k => M.Names[k] + " " + (100.0 * cnt[k] / map.Length).ToString("0.0") + "%")));
        Console.WriteLine("  sea level " + M.SeaUp.ToString("0.0") + " m over R; " + (100.0 * Array.FindAll(hgt, x => x < M.SeaUp).Length / hgt.Length).ToString("0.0") + "% of map pixels under it");

        // 3. close patches, read back from the GAME'S STORAGE (LOD 0): 192 x 192 m at 1 m, one per wanted ground, top-down on the tangent plane
        string[] want = { "HS_SavannaLong", "HS_BorealFloor", "HS_DeciduousFloor", "HS_TropicalFloor", "HS_TundraShrub", "HS_DesertScrub", "HS_PrairieUpland", "HS_Beach", "HS_KelpReefMid", "HS_CoralReef", "Snow", "Stone" };
        int P = 192; var patches = new MemoryStream(); var pw = new BinaryWriter(patches); int made = 0;
        foreach (var name in want)
        {
            byte ix; if (!M.Names.Contains(name)) continue; ix = (byte)M.Names.IndexOf(name);
            int best = -1, bestN = 0;                                           // the map pixel with the most same-material neighbours (5 x 5)
            for (int j = 40; j < H - 40; j += 2) for (int i = 2; i < W - 2; i += 2)
            {
                if (map[j * W + i] != ix) continue; int n = 0;
                for (int dj = -2; dj <= 2; dj++) for (int di = -2; di <= 2; di++) if (map[(j + dj) * W + i + di] == ix) n++;
                if (n > bestN) { bestN = n; best = j * W + i; }
            }
            if (best < 0) continue;
            int bj = best / W, bi = best % W; double la = (0.5 - (bj + 0.5) / H) * Math.PI, lo = (bi + 0.5) / W * 2 * Math.PI - Math.PI;
            var up = new Vector3D(Math.Cos(la) * Math.Sin(lo), Math.Sin(la), -Math.Cos(la) * Math.Cos(lo));
            var east = Vector3D.Normalize(Vector3D.Cross(Vector3D.Up, up)); var north = Vector3D.Cross(up, east);
            var pm = new byte[P * P]; var ph = new float[P * P];
            for (int y = 0; y < P; y++) for (int x = 0; x < P; x++)
            {
                var dir = Vector3D.Normalize(up * R + east * (x - P / 2) + north * (P / 2 - y));
                double sr = Surf(dir); ph[y * P + x] = (float)(sr - R);
                // the top solid voxel: the voxel holding the surface can be part-filled (content < 128), so look 0.5, 1.5 and 2.5 m down; no
                // solid voxel in the top 3 m = a real opening (a planned cave mouth). (2026-11-07: reading only 0.5 m down left 3 % black specks)
                byte mat = 0; for (double dd = 0.5; dd < 3; dd += 1) { var got = Read1(V(shape.C + dir * (sr - dd))); if (got[0] >= 128) { mat = got[1]; break; } }
                pm[y * P + x] = mat;
            }
            pw.Write(name); pw.Write(MathHelper.ToDegrees(la)); pw.Write(MathHelper.ToDegrees(lo)); pw.Write(P); pw.Write(pm); foreach (var f in ph) pw.Write(f);
            made++;
        }
        File.WriteAllBytes(Path.Combine(outDir, "patches.bin"), patches.ToArray());
        File.WriteAllText(Path.Combine(outDir, "materials.txt"), string.Join("\n", M.Names));
        Console.WriteLine("  close patches (game storage reads, LOD 0): " + made + "; material code: " + M.Calls + " calls, Biosphere land swaps " + M.Swapped + ", sea floor " + M.Sea + ", the game's own kept " + M.GameKept);
        GC.KeepAlive(st);
        return diff;
    }

    static Vector3I V(Vector3D p) { return new Vector3I((int)Math.Floor(p.X), (int)Math.Floor(p.Y), (int)Math.Floor(p.Z)); }
    static void Ppm(string path, int w, int h, byte[] rgb)
    {
        using (var f = File.Create(path)) { var hd = System.Text.Encoding.ASCII.GetBytes("P6\n" + w + " " + h + "\n255\n"); f.Write(hd, 0, hd.Length); f.Write(rgb, 0, rgb.Length); }
    }
}
