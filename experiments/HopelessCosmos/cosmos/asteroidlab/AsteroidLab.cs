// AsteroidLab.cs (2026-11-07). Saved tool. OUTSIDE-THE-GAME analysis of how big a Space Engineers asteroid can be.
// Overlord 2026-11-07: "create a tool then. I dont like us doing random in game probes when we can make tools to do outside analysis."
//
// It runs the GAME'S OWN managed code (the installed Sandbox.Game.dll, VRage.Game.dll, VRage.Math.dll) under Mono, with no game:
//   1 STORAGE   new MyOctreeStorage(provider, size) for each size; the game's tree height (m_treeHeight).
//   2 KEYS      MyCellCoord.PackId64 / SetUnpack round trip at the deepest tree level the size needs (4-bit LOD field).
//   3 EDIT      WriteRange an air cube near the surface, read it back (LOD 0) and read an untouched spot; read every LOD.
//               Time, managed memory, saved size (MyStorageBase.Save).
//   4 CLUSTERS  MyClusterTree (the game's physics cluster logic): add the asteroid (static, as voxel maps are) and ships
//               beside it; then the same asteroid as a dynamic object. Logs clusters made and any exception.
//   5 PHYSICS   the HkUniformGridShape the game would ask Havok for (MyVoxelPhysicsBody.CreateRigidBodies: Size >> 3 cells,
//               8 m); the native side (Havok.dll) cannot run here -- facts from the Ghidra read are printed with it.
// The asteroid is our own test shape (a sphere, radius 0.45 x size) so no game definitions are needed; the storage, keys,
// edits and clusters are the game's code.
// usage: mono AsteroidLab.exe <game Bin64 dir> [sizes in km, e.g. 16,64,128,256,512,1024,2048]
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Reflection;
using VRage.Voxels; using VRageMath; using VRageMath.Spatial;

class SphereProvider : IMyStorageDataProvider
{
    public double R; public Vector3D C;
    public int SerializedSize { get { return 0; } }
    public void WriteTo(Stream s) { }
    public void ReadFrom(int v, Stream s, int size, ref bool old) { }
    public void ReadRange(MyStorageData target, MyStorageDataTypeFlags dataType, ref Vector3I writeOffset, int lod, ref Vector3I min, ref Vector3I max)
    {
        double scale = 1 << lod;
        for (int z = min.Z; z <= max.Z; z++) for (int y = min.Y; y <= max.Y; y++) for (int x = min.X; x <= max.X; x++)
        {
            var p = new Vector3D((x + 0.5) * scale, (y + 0.5) * scale, (z + 0.5) * scale);
            double d = (p - C).Length();
            double f = MathHelper.Clamp(0.5 + (R - d) / scale, 0, 1);
            var q = new Vector3I(x, y, z) - min + writeOffset;
            int li = target.ComputeLinear(ref q);
            if ((dataType & MyStorageDataTypeFlags.Content) != 0) target.Content(li, (byte)(f * 255));
            if ((dataType & MyStorageDataTypeFlags.Material) != 0) target.Material(li, 1);
        }
    }
    public void ReadRange(ref MyVoxelDataRequest req, bool detectOnly)
    {
        if (detectOnly) return;
        var off = req.Offset; var mn = req.MinInLod; var mx = req.MaxInLod;
        ReadRange(req.Target, req.RequestedData, ref off, req.Lod, ref mn, ref mx);
    }
    public void DebugDraw(ref MatrixD m) { }
    public void ReindexMaterials(Dictionary<byte, byte> map) { }
    public ContainmentType Intersect(BoundingBoxI box, int lod) { return ContainmentType.Intersects; }
    public bool Intersect(ref LineD line, out double a, out double b) { a = 0; b = 0; return false; }
    public void Close() { }
    public void PostProcess(VrVoxelMesh mesh, MyStorageDataTypeFlags t) { }
}

class Handler : MyClusterTree.IMyActivationHandler
{
    public bool Static; public int Activations;
    public void Activate(object u, ulong id) { Activations++; }
    public void Deactivate(object u) { }
    public void ActivateBatch(object u, ulong id) { Activations++; }
    public void DeactivateBatch(object u) { }
    public void FinishAddBatch() { }
    public void FinishRemoveBatch(object u) { }
    public bool IsStaticForCluster { get { return Static; } }
}

static class AsteroidLab
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    /// <summary>--waterscene MOVED (2026-11-08) into the one renderer: Hopeless Lab, projects/suite (lab render cosmos ... MAP=1). The old
    /// scene/ folder is retired (its layers, Hydro run and cross-section are core/CosmosWater.cs; its CPU 3D view is the GPU renderer).</summary>
    static int WaterSceneRun(string[] a)
    {
        Console.WriteLine("--waterscene moved to the suite: lab render cosmos <out.png> HW_SEED=" + a[2] + " HW_TARGET=" + a[3] + " HW_CELL=<m> HW_N=<cells> HW_HYDRO=<s> MAP=1 (projects/suite/lab)");
        return 2;
    }
    static int Main(string[] a)
    {
        string bin = a[0];
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var p = Path.Combine(bin, new AssemblyName(e.Name).Name + ".dll"); return File.Exists(p) ? Assembly.LoadFrom(p) : null; };
        if (a.Length > 6 && a[1] == "--refine")   // <bin> --refine <seed> <peak k> <cells> <cell m> <out prefix>: TerrainRefine on one tile, before/after heights
        {
            var P = CosmosPlanet.Make(120, int.Parse(a[2])); int k = int.Parse(a[3]);
            var order = Enumerable.Range(0, P.G.Count).OrderByDescending(i => P.H[i]).ToList(); var seen = new List<Vector3D>(); int pick = order[0];
            foreach (int i in order) { if (seen.Any(v => Vector3D.Dot(v, P.G.Dir[i]) > Math.Cos(20000 / P.R))) continue; seen.Add(P.G.Dir[i]); if (seen.Count > k) { pick = i; break; } }
            {   // the plan's slopes over the whole land (each cell against its steepest neighbour, 368 m apart)
                var sl = new List<double>(); double cellM = 2 * Math.PI * P.R / (4 * P.G.N);
                for (int c = 0; c < P.G.Count; c++) { if (P.H[c] <= 0) continue; double best = 0; for (int q = 0; q < 8; q++) { int m = P.G.Nb[c * 8 + q]; double dm = Math.Acos(Math.Min(1, Vector3D.Dot(P.G.Dir[c], P.G.Dir[m]))) * P.R; if (dm > 1) best = Math.Max(best, Math.Abs(P.H[c] - P.H[m]) / dm); } sl.Add(best); }
                sl.Sort(); Func<double, double> q2 = f => sl[(int)(f * (sl.Count - 1))];
                Console.WriteLine("plan slopes on land (" + sl.Count + " cells, ~" + cellM.ToString("0") + " m): median " + q2(0.5).ToString("0.00") + ", p90 " + q2(0.9).ToString("0.00") + ", p99 " + q2(0.99).ToString("0.00") + ", max " + q2(1).ToString("0.00") + "; over the critical slope 1.25 (51 deg): " + (100.0 * sl.Count(x => x > 1.25) / sl.Count).ToString("0.0") + " %, over 0.6 (31 deg): " + (100.0 * sl.Count(x => x > 0.6) / sl.Count).ToString("0.0") + " %");
            }
            var t = TerrainRefine.Refine(P, P.G.Dir[pick], int.Parse(a[4]), double.Parse(a[5]), 1); Console.WriteLine("refine: " + t.Note);
            using (var w = new BinaryWriter(File.Create(a[6] + ".bin"))) { w.Write(t.N); w.Write(t.Cell); foreach (var arr in new[] { t.Plan, t.Before, t.After }) foreach (var v in arr) w.Write(v); }
            return 0;
        }
        if (a.Length > 6 && a[1] == "--waterscene") return WaterSceneRun(a);   // <bin> --waterscene <seed> <target> <size m> <pixels> <out.png> [sim s] [vertical x] [elevation deg]
        if (a.Length > 3 && a[1] == "--rivercheck") return RiverCheck.Run(int.Parse(a[2]), int.Parse(a[3]));   // <bin> --rivercheck <seed> <regions>
        if (a.Length > 4 && a[1] == "--ore") return OreCheck.Run(int.Parse(a[2]), a[3], a[4], a.Length > 5 ? a[5] : null);   // <bin> --ore <seed> <Keen EarthLike _mat.png dir> <PlanetGeneratorDefinitions.sbc> [out dir] (OreCheck.cs)
        if (a.Length > 2 && a[1] == "--caves") return CaveCheck.Run(int.Parse(a[2]), a.Length > 3 ? a[3] : null);   // <bin> --caves <seed> [out dir] (CaveCheck.cs)
        if (a.Length > 2 && a[1] == "--scan") return GroundScan.Run(int.Parse(a[2]), a.Length > 3 ? double.Parse(a[3]) : 64, a.Length > 4 ? a[4] : null);   // <bin> --scan <seed> [spacing m] [out dir]: the detection scan (GroundScan.cs)
        if (a.Length > 3 && a[1] == "--probe")   // <bin> --probe <seed> <x,y,z> [half m] [step m]: the ground along a line through a point -- Surface, Raw (tiles), kind, water, and the segments there (2026-11-08)
        {
            var P = CosmosPlanet.Make(120, int.Parse(a[2])); var q = a[3].Split(',').Select(double.Parse).ToArray(); var d0 = Vector3D.Normalize(new Vector3D(q[0], q[1], q[2]));
            double half = a.Length > 4 ? double.Parse(a[4]) : 60, step = a.Length > 5 ? double.Parse(a[5]) : 2; var t1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d0)); var t2 = Vector3D.Cross(d0, t1);
            Console.WriteLine("PROBE " + P.Explain(d0)); { CosmosPlanet.Trace = new System.Text.StringBuilder(); double w0; int k0; double g0 = P.Surface(d0, 1, out w0, out k0); Console.WriteLine("TRACE ground " + g0.ToString("0.0") + ":" + CosmosPlanet.Trace); CosmosPlanet.Trace = null; }
            foreach (var ax in new[] { t1, t2 })
            {
                var sb = new System.Text.StringBuilder("line:");
                for (double s0 = -half; s0 <= half; s0 += step) { var d = Vector3D.Normalize(d0 + ax * (s0 / P.R)); double w; int k; double gS = P.Surface(d, 1, out w, out k); sb.Append(" " + s0.ToString("0") + ":" + gS.ToString("0.0") + "/" + P.Raw(d, 1).ToString("0.0") + (k != 0 ? "k" + k : "")); }
                Console.WriteLine(sb);
            }
            return 0;
        }
        if (a.Length > 3 && a[1] == "--boundslack") return BoundsSlack.Run(int.Parse(a[2]), int.Parse(a[3]));
        if (a.Length > 3 && a[1] == "--icebergs") return IcebergMap.Run(int.Parse(a[2]), a[3]);
        if (a.Length > 5 && a[1] == "--stackcheck") return StackCheck.Run(int.Parse(a[2]), a[3], a[4], int.Parse(a[5]));
        if (a.Length > 7 && a[1] == "--plants") return PlantCheck.Run(int.Parse(a[2]), a[3], a[4], a[5], double.Parse(a[6]), int.Parse(a[7]));
        if (a.Length > 2 && a[1] == "--clipsim")   // 2026-11-08: inputs found by default (Biosphere's landcover, the game's definitions), checked before use
        {
            string lc = a.Length > 3 ? a[3] : System.IO.Path.Combine("..", "..", "biosphere", "Data", "landcover.csv");
            string df = a.Length > 4 ? a[4] : System.IO.Path.Combine(Environment.GetEnvironmentVariable("LAB_GAME_DATA") ?? "/mnt/user-data/uploads/Data", "PlanetGeneratorDefinitions.sbc");
            string ot = a.Length > 5 ? a[5] : "clipsim.txt";
            if (!System.IO.File.Exists(lc)) { Console.WriteLine("clipsim: landcover.csv not found: " + lc); return 2; }
            if (!System.IO.File.Exists(df) || !System.IO.File.ReadAllText(df).Contains("<SubtypeId>EarthLike</SubtypeId>")) { Console.WriteLine("clipsim: the definitions file must be the game's PlanetGeneratorDefinitions.sbc (with EarthLike): " + df + (System.IO.File.Exists(df) ? " has no EarthLike" : " not found")); return 2; }
            return ClipSim.Run(int.Parse(a[2]), lc, df, ot);
        }
        if (a.Length > 5 && a[1] == "--streamsim") return StreamSim.Run(int.Parse(a[2]), a[3], a[4], a[5]);
        if (a.Length > 5 && a[1] == "--readat") return Bench.ReadAt(int.Parse(a[2]), double.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture), double.Parse(a[4], System.Globalization.CultureInfo.InvariantCulture), double.Parse(a[5], System.Globalization.CultureInfo.InvariantCulture));   // 2026-11-08 the cells round a point: air, rock, mixed
        if (a.Length > 2 && a[1] == "--lodstep") return Bench.LodStep(int.Parse(a[2]));   // 2026-11-08 the ground jump at each detail level change
        if (a.Length > 2 && a[1] == "--prof") return Prof.Run(int.Parse(a[2]), a.Length > 3 ? int.Parse(a[3]) : 400);
        if (a.Length > 2 && a[1] == "--ccdcheck") return CcdCheck.Run(int.Parse(a[2]));
        if (a.Length > 2 && a[1] == "--meshcheck") return MeshCheck.Run(int.Parse(a[2]));   // 2026-11-10 the collision mesh adapter (surface nets on the ground function)   // 2026-11-10 the ground's collision queries vs brute force
        if (a.Length > 2 && a[1] == "--editcheck") return EditCheck.Run(int.Parse(a[2]), a.Length > 3 ? a[3] : null, a.Length > 4 ? a[4] : null);   // 2026-11-10 the cm ground: GroundSdf vs the game's 1 m cut
        if (a.Length > 2 && a[1] == "--bench") return Bench.Run(int.Parse(a[2]), a.Length > 3 && !char.IsDigit(a[3][0]) ? a[3] : null, a.Length > 4 ? a[4] : null);   // 2026-11-08: time-budgeted, inputs found by default
        if (a.Length > 6 && a[1] == "--cosmos") return CosmosLab.Run(double.Parse(a[2]), a[3], int.Parse(a[4]), a[5], a[6]);   // <bin> --cosmos <km> <out> <seed> <landcover.csv> <PlanetGeneratorDefinitions.sbc>
        if (a.Length > 3 && a[1] == "--plan") return PlanetPlan.Run(double.Parse(a[2]), a[3], a.Length > 4 ? int.Parse(a[4]) : 1);   // <bin> --plan <km> <out> [seed]
        if (a.Length > 6 && a[1] == "--planet-mats") return PlanetLab.Materials(double.Parse(a[2]), a[3], a[4], a[5], a[6]);   // <bin> --planet-mats <km> <out> <landcover.csv> <manifest .hhyd> <PlanetGeneratorDefinitions.sbc>
        if (a.Length > 2 && a[1] == "--planet") return PlanetLab.Run(double.Parse(a[2]), a.Length > 3 ? a[3] : "out");   // mono AsteroidLab.exe <bin> --planet <diameter km> [out dir]
        var km = (a.Length > 1 ? a[1] : "16,32,64,128,256,512,1024,2048").Split(',').Select(double.Parse).ToArray();
        return Run(km);
    }

    static int Run(double[] km)
    {
        var sg = Assembly.Load("Sandbox.Game");
        var octT = sg.GetType("Sandbox.Engine.Voxels.MyOctreeStorage");
        var heightF = octT.GetField("m_treeHeight", Any);
        var cellT = typeof(MyCellCoord);
        Console.WriteLine("AsteroidLab -- the game's own storage and cluster code, outside the game");
        Console.WriteLine("MyCellCoord: LOD bits " + cellT.GetField("BITS_LOD", Any).GetValue(null) + ", 64-bit axis bits " + cellT.GetField("BITS_X_64", Any).GetValue(null)
            + "; MyClusterTree.MaximumClusterSize " + typeof(MyClusterTree).GetField("MaximumClusterSize", Any).GetValue(null) + " m, IdealClusterSize " + typeof(MyClusterTree).GetField("IdealClusterSize", Any).GetValue(null));
        int fails = 0;
        foreach (var k in km)
        {
            int want = (int)Math.Min(int.MaxValue, k * 1000);
            Console.WriteLine();
            Console.WriteLine("=== asteroid " + k + " km (asked " + want + " voxels a side)");
            try { fails += Storage(octT, heightF, want); } catch (Exception e) { Console.WriteLine("  STORAGE EXCEPTION " + Inner(e)); fails++; }
            try { Clusters(k * 1000); } catch (Exception e) { Console.WriteLine("  CLUSTER EXCEPTION " + Inner(e)); }
            int size = NextPow2(want);
            long cells = size >> 3;
            Console.WriteLine("  physics (asteroid path): one static HkUniformGridShape, " + cells + "^3 cells of 8 m (" + (cells * (double)cells * cells).ToString("0.###E+0")
                + " cells); Havok ctor 0x180402780 stores the counts only (no per-cell array), floats (count - 0.9) exact below 2^24: " + (cells < (1 << 24) ? "yes" : "NO"));
            GC.Collect();
        }
        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ASTEROIDLAB: no storage failures" : "ASTEROIDLAB: " + fails + " storage failure(s) -- see the lines marked FAIL");
        return 0;
    }

    static int Storage(Type octT, FieldInfo heightF, int want)
    {
        int fails = 0;
        var prov = new SphereProvider();
        long mem0 = GC.GetTotalMemory(true); var sw = Stopwatch.StartNew();
        var st = Activator.CreateInstance(octT, Any, null, new object[] { prov, new Vector3I(want) }, null);
        var sizeP = octT.GetProperty("Size", Any); var size = (Vector3I)sizeP.GetValue(st);
        prov.C = new Vector3D(size.X / 2.0); prov.R = 0.45 * size.X;
        int h = (int)heightF.GetValue(st);
        Console.WriteLine("  storage: Size " + size.X + " (" + (size.X / 1000.0).ToString("0.###") + " km), tree height " + h + ", made in " + sw.ElapsedMilliseconds + " ms");

        // KEYS: the deepest node level and the far corner, packed and unpacked by the game
        int firstBad = -1;
        // node keys exist for tree levels 0..h only (the 4 levels inside a 16-voxel leaf are stored in the leaf, not keyed)
        for (int lod = 0; lod <= h; lod++)
        {
            int maxC = Math.Max(0, (size.X >> 4 >> Math.Min(lod, 30)) - 1);
            var c = new MyCellCoord(lod, new Vector3I(maxC, maxC, maxC));
            ulong id = c.PackId64(); var back = new MyCellCoord(); back.SetUnpack(id);
            if (back.Lod != c.Lod || back.CoordInLod != c.CoordInLod) { firstBad = lod; break; }
        }
        Console.WriteLine("  keys: tree levels 0.." + h + (firstBad < 0 ? " pack and unpack exactly (64-bit MyCellCoord keys)" : "; FAIL level " + firstBad + " does not survive PackId64 (4-bit LOD field holds 0..15) -> node keys collide"));
        if (firstBad >= 0) fails++;

        // EDIT: an air cube 8 m a side, 16 m inside the surface on +X, and an untouched spot 64 m away
        var flags = MyStorageDataTypeFlags.Content;
        int sx = (int)(prov.C.X + prov.R) - 24, cy = (int)prov.C.Y, cz = (int)prov.C.Z;
        var mn = new Vector3I(sx, cy, cz); var mx = mn + new Vector3I(7);
        var data = new MyStorageData(flags); data.Resize(mn, mx);
        sw.Restart();
        var wr = octT.GetMethod("WriteRange", Any, null, new[] { typeof(MyStorageData), typeof(MyStorageDataTypeFlags), typeof(Vector3I), typeof(Vector3I), typeof(bool), typeof(bool) }, null);
        wr.Invoke(st, new object[] { data, flags, mn, mx, true, false });
        long wms = sw.ElapsedMilliseconds;
        var rd = octT.GetMethod("ReadRange", Any, null, new[] { typeof(MyStorageData), typeof(MyStorageDataTypeFlags), typeof(int), typeof(Vector3I), typeof(Vector3I) }, null);
        var back2 = new MyStorageData(flags); back2.Resize(mn, mx);
        rd.Invoke(st, new object[] { back2, flags, 0, mn, mx });
        int air = 0; for (int i = 0; i < 512; i++) if (back2.Content(i) == 0) air++;
        var mn2 = mn - new Vector3I(64, 0, 0); var mx2 = mn2 + new Vector3I(7);
        var other = new MyStorageData(flags); other.Resize(mn2, mx2);
        rd.Invoke(st, new object[] { other, flags, 0, mn2, mx2 });
        int rock = 0; for (int i = 0; i < 512; i++) if (other.Content(i) == 255) rock++;
        bool editOk = air == 512 && rock == 512;
        Console.WriteLine("  edit: wrote 512 air voxels near the surface in " + wms + " ms; read back air " + air + "/512, untouched rock 64 m away " + rock + "/512 -> " + (editOk ? "ok" : "FAIL"));
        if (!editOk) fails++;

        // CORNER: the deepest level's node (coord 0,0,0) and the lowest nodes at the storage corner share a key if the LOD
        // field overflows. Write rock at the corner (the sphere leaves it air), then read the corner and a far untouched corner.
        {
            var cmn = new Vector3I(16); var cmx = cmn + new Vector3I(7);
            var rockD = new MyStorageData(flags); rockD.Resize(cmn, cmx); for (int i = 0; i < 512; i++) rockD.Content(i, 255);
            string note;
            try
            {
                wr.Invoke(st, new object[] { rockD, flags, cmn, cmx, true, false });
                var cb = new MyStorageData(flags); cb.Resize(cmn, cmx); rd.Invoke(st, new object[] { cb, flags, 0, cmn, cmx });
                int r = 0; for (int i = 0; i < 512; i++) if (cb.Content(i) == 255) r++;
                var far = new Vector3I(size.X - 24); var fb = new MyStorageData(flags); fb.Resize(far, far + new Vector3I(7)); rd.Invoke(st, new object[] { fb, flags, 0, far, far + new Vector3I(7) });
                int fa = 0; for (int i = 0; i < 512; i++) if (fb.Content(i) == 0) fa++;
                var air2 = new MyStorageData(flags); air2.Resize(mn, mx); rd.Invoke(st, new object[] { air2, flags, 0, mn, mx });
                int a2 = 0; for (int i = 0; i < 512; i++) if (air2.Content(i) == 0) a2++;
                bool ok = r == 512 && fa == 512 && a2 == 512;
                note = "rock read back " + r + "/512, far corner still air " + fa + "/512, first edit still air " + a2 + "/512 -> " + (ok ? "ok" : "FAIL");
                if (!ok) fails++;
            }
            catch (Exception e) { note = "FAIL " + Inner(e); fails++; }
            Console.WriteLine("  corner edit (key overflow check): " + note);
        }

        // every LOD: the cube's place read at each level (a 2^3 block)
        var lodNotes = new List<string>(); bool lodOk = true;
        for (int lod = 0; lod <= h + 4; lod++)
        {
            var lmin = mn >> lod; var lmax = lmin + new Vector3I(1);
            var d = new MyStorageData(flags); d.Resize(lmin, lmax);
            try { rd.Invoke(st, new object[] { d, flags, lod, lmin, lmax }); }
            catch (Exception e) { lodOk = false; lodNotes.Add("lod " + lod + " " + Inner(e)); break; }
        }
        Console.WriteLine("  lods: read at levels 0.." + (h + 4) + (lodOk ? " without error" : "; FAIL " + string.Join("; ", lodNotes)));
        if (!lodOk) fails++;

        // saved size and memory
        try
        {
            // the game saves a storage with its provider's type id; register our test shape under an unused id
            var attr = new MyStorageDataProviderAttribute(9999) { ProviderType = typeof(SphereProvider) };
            var byType = (System.Collections.IDictionary)octT.GetField("m_attributesByType", Any).GetValue(null);
            var byId = (System.Collections.IDictionary)octT.GetField("m_attributesById", Any).GetValue(null);
            if (!byType.Contains(typeof(SphereProvider))) { byType[typeof(SphereProvider)] = attr; byId[9999] = attr; }
            var save = octT.GetMethod("Save", Any, null, new[] { typeof(byte[]).MakeByRefType() }, null);
            var args = new object[] { null }; sw.Restart(); save.Invoke(st, args);
            Console.WriteLine("  save: " + ((byte[])args[0]).Length + " bytes (edited asteroid: what a join or a save carries) in " + sw.ElapsedMilliseconds + " ms");
        }
        catch (Exception e) { Console.WriteLine("  save: not measured (" + Inner(e) + ")"); }
        Console.WriteLine("  managed memory for this storage: " + ((GC.GetTotalMemory(true) - mem0) / 1024) + " KB");
        GC.KeepAlive(st);
        return fails;
    }

    static void Clusters(double sizeM)
    {
        foreach (bool asStatic in new[] { true, false })
        {
            var tree = new MyClusterTree(null, false);
            int made = 0; var sizes = new List<string>();
            tree.OnClusterCreated = (id, box) => { made++; sizes.Add((box.Size.X / 1000).ToString("0.#") + " km"); return new object(); };
            var ast = new Handler { Static = asStatic };
            var h = sizeM / 2; var box1 = new BoundingBoxD(new Vector3D(-h), new Vector3D(h));
            string res;
            try
            {
                tree.AddObject(box1, ast, null, "asteroid", 1, false);
                var ship1 = new Handler(); tree.AddObject(new BoundingBoxD(new Vector3D(h * 0.9, 0, 0) - 50, new Vector3D(h * 0.9, 0, 0) + 50), ship1, null, "ship near +X", 2, false);
                var ship2 = new Handler(); tree.AddObject(new BoundingBoxD(new Vector3D(-h * 0.9, 0, 0) - 50, new Vector3D(-h * 0.9, 0, 0) + 50), ship2, null, "ship near -X", 3, false);
                var data = (System.Collections.IDictionary)typeof(MyClusterTree).GetField("m_objectsData", Any).GetValue(tree);
                var tags = new Dictionary<ulong, string>(); foreach (System.Collections.DictionaryEntry de in data) tags[(ulong)de.Key] = (string)de.Value.GetType().GetField("Tag", Any).GetValue(de.Value);
                foreach (var cl in tree.GetClusters())
                    Console.WriteLine("    cluster " + cl.ClusterId + ": " + (cl.AABB.Size.X / 1000).ToString("0.#") + " km box at " + (cl.AABB.Center.X / 1000).ToString("0.#") + " km; holds: "
                        + string.Join(", ", cl.Objects.Select(o => tags.ContainsKey(o) ? tags[o] : "#" + o)));
                res = "clusters made " + made + " (" + string.Join(", ", sizes) + "); asteroid handed to clusters " + ast.Activations + " time(s), ships " + ship1.Activations + "/" + ship2.Activations;
            }
            catch (Exception e) { res = "EXCEPTION " + Inner(e) + " (clusters made " + made + ")"; }
            Console.WriteLine("  clusters, asteroid as " + (asStatic ? "STATIC (voxel maps are)" : "DYNAMIC (a moving body)") + ": " + res);
        }
    }

    static string Inner(Exception e) { while (e.InnerException != null) e = e.InnerException; return e.GetType().Name + ": " + e.Message.Split('\n')[0]; }
    static int NextPow2(int v) { int p = 1; while (p < v && p < (1 << 30)) p <<= 1; return p; }
}
