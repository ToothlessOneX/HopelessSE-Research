// ClipSim.cs (2026-11-07). HOPELESS COSMOS: voxel streaming off the game with the GAME'S OWN CLIPMAP (overlord: "if the tick sim is missing
// that then you need to add it. You should be able to read that in tick sim as well").
//   REAL GAME CODE: VRage.Voxels.Clipmap.MyVoxelClipmap.ApplySettings (the planet settings the game uses: PlanetSettings[VoxelQuality]),
//   MyVoxelClipmapRing.Update (which cells each LOD wants as the player moves) and ApproximateCellConstitution (the storage's Intersect ->
//   our Classify); MyVoxelClipmap.GetCellBounds (the range the mesh job reads); the game's MyOctreeStorage over our provider; the mesh job's
//   reads as MyDualContouringMesher.Calculate does them (content first; stop on EmptyData/FullContent or a uniform box; then materials).
//   REAL PLUGIN CODE: CosmosVoxels.Read / Classify, CosmosBounds.
//   NOT RUNNABLE HERE (native, Windows): the iso-mesher itself (VRage.Native IsoMesher.Calculate/CalculateMaterials). MODELLED from the
//   game: the plugin's 0.4.1 probe logs the mesher's own time per meshed cell ("mesher: ... native ms each"); ClipSim reads it from the
//   newest game log given (CLIP_LOG), else says NOT MEASURED and leaves it out.
//   Hooks for the game objects that need an entity (Harmony, offline): MyVoxelMesherComponent.Storage -> our storage.
using System; using System.Collections; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Reflection;
using VRage.Voxels; using VRageMath;
static class ClipSim
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    public static object Storage; static int ReadUniform;
    static bool StoragePrefix(ref object __result) { __result = Storage; return false; }

    public static int Run(int seed, string landcover, string defs, string outTxt)
    {
        var o = new StringWriter(); Action<string> say = s => { Console.WriteLine(s); o.WriteLine(s); };
        bool tiles = Environment.GetEnvironmentVariable("CLIP_TILES") == "1" || CosmosPlanet.FineInPlugin; if (!tiles) Environment.SetEnvironmentVariable("COSMOS_NOFINE", "1");   // 2026-11-08: the planet as the plugin makes it (fine tiles off there); CLIP_TILES=1 with them
        say("PLANET as the plugin makes it: fine tiles " + (tiles ? "ON" : "off"));
        var P = CosmosPlanet.Make(120, seed);
        var M = new PlanetMaterials(File.ReadAllText(landcover), P.ClimateGrid(), File.ReadAllText(defs), P.R, 0, 0, PlanetMaterials.EarthLikeSeaUp);
        double hi = -1e9; foreach (var v in P.H) hi = Math.Max(hi, v); int size = 32; while (size < 2 * (P.R + hi + 200)) size *= 2;
        var V = new CosmosVoxels(P, M, new Vector3D(size / 2.0)); V.Stone = M.Ix("Stone"); if (Environment.GetEnvironmentVariable("SS_BEFORE") == null) V.MakeBounds();
        var sg = Assembly.Load("Sandbox.Game"); var vg = Assembly.Load("VRage.Game");
        var octT = sg.GetType("Sandbox.Engine.Voxels.MyOctreeStorage");
        Storage = Activator.CreateInstance(octT, Any, null, new object[] { new CosmosProvider { V = V, Classifying = true }, new Vector3I(size) }, null);
        // Harmony: the mesher component's storage (it asks its entity, which we have not got)
        var hType = Type.GetType("HarmonyLib.Harmony, 0Harmony"); var harmony = Activator.CreateInstance(hType, "clipsim");
        var mcT = vg.GetType("VRage.Entities.Components.MyVoxelMesherComponent");
        var hm = Type.GetType("HarmonyLib.HarmonyMethod, 0Harmony"); var pre = Activator.CreateInstance(hm, typeof(ClipSim).GetMethod("StoragePrefix", Any));
        var patch = hType.GetMethods().First(m => m.Name == "Patch"); var pa = new object[patch.GetParameters().Length]; pa[0] = mcT.GetProperty("Storage", Any).GetGetMethod(true); pa[1] = pre; patch.Invoke(harmony, pa);
        var mesher = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(mcT);
        // the game's clipmap, its planet settings for VoxelQuality 2 (David's config: "VoxelQuality: 2")
        int quality = int.Parse(Environment.GetEnvironmentVariable("CLIP_QUALITY") ?? "2");
        var setT = vg.GetType("VRage.Voxels.Clipmap.MyVoxelClipmapSettings"); var presT = vg.GetType("VRage.Voxels.Clipmap.MyVoxelClipmapSettingsPresets");
        var settings = ((Array)presT.GetField("PlanetSettings").GetValue(null)).GetValue(quality);
        var cmT = vg.GetType("VRage.Voxels.Clipmap.MyVoxelClipmap"); var cm = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(cmT);
        cmT.GetField("m_settings", Any).SetValue(cm, settings); cmT.GetField("m_voxelSize", Any).SetValue(cm, new Vector3I(size));
        cmT.GetField("<Mesher>k__BackingField", Any).SetValue(cm, mesher);
        cmT.GetMethod("ApplySettings", Any).Invoke(cm, new object[] { false });
        var rings = (Array)cmT.GetField("Rings", Any).GetValue(cm); var ranges = (int[])cmT.GetField("Ranges", Any).GetValue(cm); int cellSize = (int)cmT.GetField("CellSize", Any).GetValue(cm);
        var ringT = vg.GetType("VRage.Voxels.Clipmap.MyVoxelClipmapRing"); var rUpdate = ringT.GetMethod("Update", Any); var fAdd = ringT.GetField("m_cellsAdd", Any); var fRem = ringT.GetField("m_cellsRemove", Any); var fCells = ringT.GetField("m_cells", Any);
        var cdT = ringT.GetNestedType("CellData", Any); var getBounds = cmT.GetMethod("GetCellBounds", Any); var coordT = typeof(MyCellCoord);
        say("CLIPSIM seed " + seed + ", R " + P.R + " m, storage " + size + " m; THE GAME'S CLIPMAP: PlanetSettings[" + quality + "] cell " + cellSize + " voxels, " + rings.Length + " LODs, ranges [" + string.Join(",", ranges.Take(rings.Length)) + "]; reads: the game's MyOctreeStorage over the plugin's Classify + Read" + (V.Bounds == null ? " (BEFORE: no bounds)" : ""));
        // the storage reads as the mesher does them
        var rdFlags = octT.GetMethods(Any).FirstOrDefault(m => m.Name == "ReadRange" && m.GetParameters().Length == 6);
        Func<int, Vector3I, Vector3I, string> MeshRead = (lod, min, max) =>
        {
            var data = new MyStorageData(MyStorageDataTypeFlags.ContentAndMaterial); data.Resize(min, max);
            var fl = MyVoxelRequestFlags.ContentChecked;   // as the mesher: ContentChecked (1)
            var args = new object[] { data, MyStorageDataTypeFlags.Content, lod, min, max, fl }; rdFlags.Invoke(Storage, args); fl = (MyVoxelRequestFlags)args[5];
            if ((fl & MyVoxelRequestFlags.EmptyData) != 0) return "empty"; if ((fl & MyVoxelRequestFlags.FullContent) != 0) return "full";
            var con = data.ComputeContentConstitution(); if (con != MyVoxelContentConstitution.Mixed) { ReadUniform++;
                if (ReadUniform <= 8) { double sc = 1 << lod; var bx = new BoundingBoxD(new Vector3D(min) * sc - V.C, new Vector3D(max + 1) * sc - V.C); double blo = double.NaN, bhi = double.NaN; bool ok = V.Bounds != null && V.Bounds.Range(bx, out blo, out bhi);
                  var q = Vector3D.Clamp(Vector3D.Zero, bx.Min, bx.Max); double dmn = q.Length() - P.R; var c = (bx.Min + bx.Max) * 0.5; double dmx = 0; for (int cc = 0; cc < 8; cc++) { var qq = new Vector3D((cc & 1) != 0 ? bx.Max.X : bx.Min.X, (cc & 2) != 0 ? bx.Max.Y : bx.Min.Y, (cc & 4) != 0 ? bx.Max.Z : bx.Min.Z); dmx = Math.Max(dmx, qq.Length() - P.R); }
                  Console.WriteLine("  UNIFORM " + con + " lod " + lod + " box " + (max - min + Vector3I.One) + ": over R " + dmn.ToString("0") + " .. " + dmx.ToString("0") + " m; bounds " + (ok ? blo.ToString("0") + " .. " + bhi.ToString("0") : "NONE (too wide / face edge)")); }
                return con == MyVoxelContentConstitution.Empty ? "empty" : "full"; }
            var a2 = new object[] { data, MyStorageDataTypeFlags.Material, lod, min, max, (MyVoxelRequestFlags)0 }; rdFlags.Invoke(Storage, a2);
            return "mesh";
        };
        // the mesher's native time per meshed cell: the game's log (the 0.4.1 probe), when given
        double nativeMs = double.NaN; string logNote = "NOT MEASURED (no game log with the 0.4.1 mesher probe: set CLIP_LOG)";
        var lf = Environment.GetEnvironmentVariable("CLIP_LOG");
        if (lf != null && File.Exists(lf)) foreach (var line in File.ReadLines(lf)) { var mm = System.Text.RegularExpressions.Regex.Match(line, @"mesher: (\d+) cells, .*?native ([\d.]+) ms each"); if (mm.Success) { nativeMs = double.Parse(mm.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture); logNote = "from the game log: " + mm.Value; } }
        say("MESHER (native, not runnable here): " + logNote);
        if (lf != null && File.Exists(lf)) { string last = null; foreach (var line in File.ReadLines(lf)) { var mm = System.Text.RegularExpressions.Regex.Match(line, @"shape asks \d+ \([^)]*\)"); if (mm.Success) last = mm.Value; } say("SHAPE ASKS in the game (the 0.4.1 probe): " + (last ?? "not in the log")); }
        // the player: on the ground, then flying
        var rnd = new Random(3); Vector3D start; while (true) { var d = BodyShape.RandomDir(rnd); if (P.PlanHeight(d) > 200) { start = d; break; } }
        double w; int k; double g0 = P.Surface(start, 1, out w, out k); var fwd = Vector3D.Normalize(Vector3D.Cross(start, Vector3D.Up));
        int totalCells = 0, meshCells = 0, emptyC = 0, fullC = 0; double readMs = 0;
        Func<Vector3D, int[]> Step = (pos) =>
        {
            var rel = new Vector3L((long)pos.X, (long)pos.Y, (long)pos.Z); int asked = 0, meshed = 0; var sw = Stopwatch.StartNew(); double rd = 0;
            for (int l = 0; l < rings.Length; l++)
            {
                var ring = rings.GetValue(l); rUpdate.Invoke(ring, new object[] { rel });
                var add = ((IEnumerable)fAdd.GetValue(ring)).Cast<Vector3I>().ToList(); var rem = ((IEnumerable)fRem.GetValue(ring)).Cast<Vector3I>().ToList();
                var cells = (IDictionary)fCells.GetValue(ring);
                foreach (var c in add)
                {
                    // the mesh job: GetCellBounds(cell, true), then the mesher's reads
                    var coord = new MyCellCoord(l, c); var b = (BoundingBoxI)getBounds.Invoke(cm, new object[] { coord, true });
                    var t = Stopwatch.StartNew(); var r = MeshRead(l, b.Min, b.Max); rd += t.Elapsed.TotalMilliseconds; asked++;
                    if (r == "mesh") meshed++; else if (r == "empty") emptyC++; else fullC++;
                    cells[c] = Activator.CreateInstance(cdT, true);
                }
                foreach (var c in rem) cells.Remove(c);
                fAdd.FieldType.GetMethod("Clear").Invoke(fAdd.GetValue(ring), null); fRem.FieldType.GetMethod("Clear").Invoke(fRem.GetValue(ring), null);
            }
            totalCells += asked; meshCells += meshed; readMs += rd; return new[] { asked, meshed, (int)rd };
        };
        var p0 = V.C + start * (P.R + g0 + 2); var r0 = Step(p0);
        say("ARRIVING on the ground (" + g0.ToString("0") + " m): the game's clipmap asks " + r0[0] + " cells, " + r0[1] + " to mesh; reads " + r0[2] + " ms on one thread" + (double.IsNaN(nativeMs) ? "" : "; native mesher " + (r0[1] * nativeMs).ToString("0") + " ms (from the log)"));
        int secs = Environment.GetEnvironmentVariable("CLIP_LAT") == "1" ? 0 : int.Parse(Environment.GetEnvironmentVariable("CLIP_SECS") ?? "30"); double sum = 0, worst = 0; int sumMesh = 0;
        for (int t = 1; t <= secs; t++)
        {
            var d = Vector3D.Normalize(start + fwd * (100.0 * t / P.R)); double gg = P.Surface(d, 1, out w, out k);
            int[] acc = { 0, 0, 0 };
            for (int s = 0; s < 10; s++) { var dd = Vector3D.Normalize(start + fwd * (100.0 * (t - 1 + (s + 1) / 10.0) / P.R)); var r = Step(V.C + dd * (P.R + Math.Max(0, gg) + 300)); acc[0] += r[0]; acc[1] += r[1]; acc[2] += r[2]; }
            sum += acc[2]; worst = Math.Max(worst, acc[2]); sumMesh += acc[1];
            if (t <= 2 || t == secs) say("  flight second " + t + ": " + acc[0] + " cells asked, " + acc[1] + " to mesh, reads " + acc[2] + " ms");
        }
        say("FLIGHT 100 m/s at 300 m (" + secs + " s, the clipmap updated 10 times a second): reads " + (sum / secs).ToString("0") + " ms a second on one thread (worst " + worst.ToString("0") + "), " + (sumMesh / (double)secs).ToString("0") + " cells meshed a second" + (double.IsNaN(nativeMs) ? "; native mesher NOT MEASURED" : "; native mesher " + (sumMesh / (double)secs * nativeMs).ToString("0") + " ms a second (from the log)"));
        // ---- PHYSICS (2026-11-07, overlord: "go"; the game log: half the reads were not the clipmap's). The game's voxel physics, as its IL says
        // (MyVoxelPhysicsBody, ILDump): every 1/6 s (UpdateAfterSimulation10; PhysicsUpdatesPerSecond 6) for each nearby body, the prediction box
        // = its world box inflated by 8 m (or to 8 m at least), inflated by |v| / 6 / 2 and moved by v (GetPrediction, ComputePredictionOffset =
        // the linear velocity); the LOD0 geometry cells (8 voxels) it touches that are missing are made (UseLod1VoxelPhysics false); each by
        // MyVoxelMesherComponent.CalculateMesh(lod 0, cell x 8 .. cell x 8 + 9, Content|Material, flags 5) -- the same dual-contouring mesher.
        // MODEL: the player's character only (1 x 1.9 x 1 m), on foot and in a low flight; no grids, no other players.
        var phys = new HashSet<Vector3I>(); int physCells = 0, physMesh = 0; double physMs = 0;
        Func<Vector3D, Vector3D, int[]> Physics = (pos, vel) =>
        {
            var bb = new BoundingBoxD(pos - new Vector3D(0.5, 0.95, 0.5), pos + new Vector3D(0.5, 0.95, 0.5));
            if ((bb.Max - bb.Min).Max() > 8) bb.Inflate(8); else bb.InflateToMinimum(new Vector3D(8));
            bb.Inflate(vel.Length() / 6.0 / 2); bb.Translate(vel);
            var c0 = new Vector3I((int)Math.Floor(bb.Min.X) >> 3, (int)Math.Floor(bb.Min.Y) >> 3, (int)Math.Floor(bb.Min.Z) >> 3); var c1 = new Vector3I((int)Math.Floor(bb.Max.X) >> 3, (int)Math.Floor(bb.Max.Y) >> 3, (int)Math.Floor(bb.Max.Z) >> 3);
            int n = 0, m = 0; double ms = 0;
            for (int z = c0.Z; z <= c1.Z; z++) for (int y = c0.Y; y <= c1.Y; y++) for (int x = c0.X; x <= c1.X; x++)
            {
                var c = new Vector3I(x, y, z); if (!phys.Add(c)) continue;
                var t = Stopwatch.StartNew(); var r = MeshRead(0, c * 8, c * 8 + 9); ms += t.Elapsed.TotalMilliseconds; n++; if (r == "mesh") m++;
            }
            physCells += n; physMesh += m; physMs += ms; return new[] { n, m, (int)Math.Round(ms) };
        };
        foreach (var sc in new[] { new { Name = "ON FOOT 5 m/s", V = 5.0, Up = 1.0, Secs = 60 }, new { Name = "LOW FLIGHT 20 m/s at 10 m", V = 20.0, Up = 10.0, Secs = 30 }, new { Name = "LOW FLIGHT 50 m/s at 3 m", V = 50.0, Up = 3.0, Secs = 20 }, new { Name = "LOW FLIGHT 100 m/s at 10 m", V = 100.0, Up = 10.0, Secs = 20 } })   // 2026-11-10 the Overlord: 100 m/s close to the ground
        {
            if (Environment.GetEnvironmentVariable("CLIP_LAT") == "1") break;   // the latency runs only
            phys.Clear(); double tot = 0, totClip = 0; int cells = 0, meshes = 0; var side = Vector3D.Normalize(Vector3D.Cross(start, fwd));
            for (int t = 0; t < sc.Secs * 6; t++)
            {
                var dd = Vector3D.Normalize(start + side * (2000.0 / P.R) + fwd * (sc.V * t / 6.0 / P.R)); double gg = P.Surface(dd, 1, out w, out k);
                var pos = V.C + dd * (P.R + Math.Max(0, gg) + sc.Up); var vel = fwd * sc.V;
                var r = Physics(pos, vel); tot += r[2]; cells += r[0]; meshes += r[1];
                if (t % 6 == 0) { var rc = Step(pos); totClip += rc[2]; }
            }
            say(sc.Name + " (" + sc.Secs + " s, MODEL: the character only): physics cells " + cells + " (" + meshes + " to mesh), physics reads " + (tot / sc.Secs).ToString("0") + " ms a second on one thread; the clipmap's reads " + (totClip / sc.Secs).ToString("0") + " ms a second" + (double.IsNaN(nativeMs) ? "" : "; native mesher " + ((meshes / (double)sc.Secs) * nativeMs).ToString("0") + " ms a second (from the log)"));
        }
        // ---- LATENCY (2026-11-10, the Overlord: "collide at 1000 m/s and the ground is still there. That is our goal"). A 60 Hz timeline:
        // the game's physics prefetch (above, every 1/6 s, 1 s ahead) puts its new cells on a pool of CLIP_WORKERS worker threads (MODEL:
        // first free worker, FIFO); a cell's job takes the MEASURED time of its read here (+ the native mesher from the log, when given).
        // A cell is NEEDED when it comes within CLIP_NEED m (default 12: the ground under a body 10 m up) of the body. Needed and not asked
        // yet = the game builds it on the spot (a stall of the game thread, measured read time); asked but not ready = late (the body is
        // there and the shape is not). CLIP_AHEAD=s: our read-ahead, the same cells s seconds ahead of the body read first into the cache.
        {
            int W = int.Parse(Environment.GetEnvironmentVariable("CLIP_WORKERS") ?? "4"); double need = double.Parse(Environment.GetEnvironmentVariable("CLIP_NEED") ?? "12", System.Globalization.CultureInfo.InvariantCulture);
            double ahead = double.Parse(Environment.GetEnvironmentVariable("CLIP_AHEAD") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
            double ours = double.Parse(Environment.GetEnvironmentVariable("CLIP_OURS") ?? "0", System.Globalization.CultureInfo.InvariantCulture); int OW = int.Parse(Environment.GetEnvironmentVariable("CLIP_OURW") ?? "0");   // 0: the game's own pool (the plugin starts the game's job)
            bool gameSec = Environment.GetEnvironmentVariable("CLIP_NOSECTOR") != "1";   // 1: every sector body sees the body at once (the old model)
            var side = Vector3D.Normalize(Vector3D.Cross(start, fwd));
            foreach (double sp in new[] { 100.0, 500.0, 1000.0 })
            {
                phys.Clear(); var ready = new Dictionary<Vector3I, double>(); var seen = new HashSet<Vector3I>(); var free = new double[W]; double extra = double.IsNaN(nativeMs) ? 0 : nativeMs;
                int asked = 0, needed = 0, late = 0, stalls = 0, meshedN = 0, noBody = 0, oursN = 0; double lateSum = 0, lateMax = 0, stallMs = 0, workMs = 0, oursMs = 0, meshMsL = 0, uniMsL = 0; int costN = 0; int lsecs = 10;
                var secCount = new Dictionary<Vector3I, int>(); var secNear = new Dictionary<Vector3I, bool>(); var secMade = new Dictionary<Vector3I, double>(); var rndS = new Random(7); var ofree = OW > 0 ? new double[OW] : free; int OWn = OW > 0 ? OW : W;
                Func<double, Vector3D> At = tt => { var dd = Vector3D.Normalize(start + side * (4000.0 / P.R) + fwd * (sp * tt / P.R)); double gg = P.Surface(dd, 1, out w, out k); return V.C + dd * (P.R + Math.Max(0, gg) + 10); };
                Func<Vector3I, double> Cost = c => { costN++; var t0 = Stopwatch.StartNew(); var r = MeshRead(0, c * 8, c * 8 + 9); double ms = t0.Elapsed.TotalMilliseconds; if (r == "mesh") { meshedN++; meshMsL += ms; ms += extra; } else uniMsL += ms; return ms; };
                for (int f = 0; f < lsecs * 60; f++)
                {
                    double t = f / 60.0; var pos = At(t); var vel = (At(t + 1 / 60.0) - pos) * 60;
                    if (ahead > 0 && f % 10 == 0) { var pa2 = At(t + ahead); var bb2 = new BoundingBoxD(pa2 - new Vector3D(need), pa2 + new Vector3D(need)); var a0 = Vector3I.Floor(bb2.Min / 8); var a1 = Vector3I.Floor(bb2.Max / 8);
                        for (int z = a0.Z; z <= a1.Z; z++) for (int y = a0.Y; y <= a1.Y; y++) for (int x = a0.X; x <= a1.X; x++) MeshRead(0, new Vector3I(x, y, z) * 8, new Vector3I(x, y, z) * 8 + 9); }   // our threads: the cache warmed (not timed: off the game's workers)
                    if (f % 10 == 0)
                    {   // the planet (UpdateAfterSimulation10): a sector body (1024 m) is made where the controlled entity's box + 32 m reaches (MyPlanet.UpdatePlanetPhysics)
                        var sb = new BoundingBoxD(pos - new Vector3D(33), pos + new Vector3D(33)); var s0 = Vector3I.Floor(sb.Min / 1024); var s1 = Vector3I.Floor(sb.Max / 1024);
                        for (int z = s0.Z; z <= s1.Z; z++) for (int y = s0.Y; y <= s1.Y; y++) for (int x = s0.X; x <= s1.X; x++) { var s = new Vector3I(x, y, z); if (!secCount.ContainsKey(s)) { secCount[s] = rndS.Next(10); secNear[s] = false; secMade[s] = t; } }
                        // the game's prefetch box (as Physics above)
                        var bb = new BoundingBoxD(pos - new Vector3D(0.5, 0.95, 0.5), pos + new Vector3D(0.5, 0.95, 0.5)); bb.InflateToMinimum(new Vector3D(8)); bb.Inflate(vel.Length() / 6.0 / 2); bb.Translate(vel);
                        foreach (var s in secCount.Keys.ToList())
                        {   // each sector body (MyVoxelPhysicsBody.UpdateAfterSimulation10): its nearby list is made again every 11th time, from its box x 1.5 (phantomExtend)
                            if (gameSec && --secCount[s] < 0) { secCount[s] = 10; var sbox = new BoundingBoxD(new Vector3D(s * 1024) - new Vector3D(256), new Vector3D(s * 1024) + new Vector3D(1280)); secNear[s] = sbox.Contains(pos) != ContainmentType.Disjoint; }
                            if (gameSec && !secNear[s]) continue;
                            var cb = bb.Intersect(new BoundingBoxD(new Vector3D(s * 1024), new Vector3D(s * 1024 + new Vector3I(1024)) - new Vector3D(0.001))); if (cb.Min.X > cb.Max.X || cb.Min.Y > cb.Max.Y || cb.Min.Z > cb.Max.Z) continue;
                            var c0 = Vector3I.Floor(cb.Min / 8); var c1 = Vector3I.Floor(cb.Max / 8);
                            for (int z = c0.Z; z <= c1.Z; z++) for (int y = c0.Y; y <= c1.Y; y++) for (int x = c0.X; x <= c1.X; x++)
                            {
                                var c = new Vector3I(x, y, z); if (!phys.Add(c)) continue; asked++;
                                int wi = 0; for (int i = 1; i < W; i++) if (free[i] < free[wi]) wi = i;
                                double ms = Cost(c); workMs += ms; double st = Math.Max(t, free[wi]); free[wi] = st + ms / 1000; ready[c] = free[wi];
                            }
                        }
                        if (ours > 0)
                        {   // OUR prefetch: the ground band along the path, ours seconds ahead, on our own workers; handed to the sector body as the game hands its own (OnTaskComplete)
                            for (double tt = t; tt <= t + ours; tt += 4.0 / sp)
                            {
                                var pp = At(tt); var ob = new BoundingBoxD(pp - new Vector3D(need), pp + new Vector3D(need)); var o0 = Vector3I.Floor(ob.Min / 8); var o1 = Vector3I.Floor(ob.Max / 8);
                                for (int z = o0.Z; z <= o1.Z; z++) for (int y = o0.Y; y <= o1.Y; y++) for (int x = o0.X; x <= o1.X; x++)
                                {
                                    var c = new Vector3I(x, y, z); var cs = new Vector3I(c.X >> 7, c.Y >> 7, c.Z >> 7); if (!secCount.ContainsKey(cs)) { secCount[cs] = rndS.Next(10); secNear[cs] = false; secMade[cs] = t; } if (!phys.Add(c)) continue; oursN++;
                                    int wi = 0; for (int i = 1; i < OWn; i++) if (ofree[i] < ofree[wi]) wi = i;
                                    double ms = Cost(c); oursMs += ms; double st = Math.Max(t, ofree[wi]); ofree[wi] = st + ms / 1000; ready[c] = ofree[wi];
                                }
                            }
                        }
                    }
                    var nb = new BoundingBoxD(pos - new Vector3D(need), pos + new Vector3D(need)); var n0 = Vector3I.Floor(nb.Min / 8); var n1 = Vector3I.Floor(nb.Max / 8);
                    for (int z = n0.Z; z <= n1.Z; z++) for (int y = n0.Y; y <= n1.Y; y++) for (int x = n0.X; x <= n1.X; x++)
                    {
                        var c = new Vector3I(x, y, z); if (!seen.Add(c)) continue; needed++; double rt; if (!secCount.ContainsKey(new Vector3I(c.X >> 7, c.Y >> 7, c.Z >> 7))) noBody++;
                        if (!ready.TryGetValue(c, out rt)) { stalls++; double ms = Cost(c); stallMs += ms; phys.Add(c); ready[c] = t; }
                        else if (rt > t) { late++; lateSum += rt - t; lateMax = Math.Max(lateMax, rt - t); }
                    }
                }
                double backlog = 0; foreach (var fw in free) backlog = Math.Max(backlog, fw - lsecs);
                say("LATENCY " + sp.ToString("0") + " m/s at 10 m (" + lsecs + " s, " + W + " workers MODEL" + (ahead > 0 ? ", our read-ahead " + ahead + " s" : "") + (extra > 0 ? ", + native mesher " + extra.ToString("0.00") + " ms a meshed cell (log)" : ", reads only: native mesher NOT MEASURED") + "): reads a mixed cell " + (meshedN > 0 ? (meshMsL / meshedN).ToString("0.00") : "-") + " ms, a uniform one " + (costN > meshedN ? (uniMsL / (costN - meshedN)).ToString("0.000") : "-") + " ms; prefetch asked " + asked + " cells (" + meshedN + " meshed), work " + (workMs / lsecs).ToString("0") + " ms a second (" + (workMs / lsecs / 10 / W).ToString("0") + " % of the workers); NEEDED " + needed + ": late " + late + " (" + (late > 0 ? (lateSum / late * 1000).ToString("0") : "0") + " ms mean, " + (lateMax * 1000).ToString("0") + " ms worst), built on the spot " + stalls + " (" + stallMs.ToString("0") + " ms of game-thread stall, one thread), with no sector body yet " + noBody + (ours > 0 ? "; OURS " + oursN + " cells, " + (oursMs / lsecs).ToString("0") + " ms a second on " + (OW > 0 ? OW + " own workers" : "the game's pool") : "") + (gameSec ? "" : " [sector refresh NOT modelled]") + "; worker backlog at the end " + (backlog * 1000).ToString("0") + " ms");
            }
        }
        // ---- REPLAY (0.4.4 path probe): the real flight from the game, through the game's clipmap and physics; per minute, ours against the game's
        var pf = Environment.GetEnvironmentVariable("CLIP_PATH");
        if (pf != null && File.Exists(pf))
        {
            var rows = new List<double[]>(); foreach (var line in File.ReadLines(pf)) { if (line.StartsWith("#")) continue; var q = line.Split(' '); if (q.Length < 10) continue; rows.Add(q.Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray()); }
            phys.Clear(); foreach (var ring in rings) { ((IDictionary)fCells.GetValue(ring)).Clear(); }
            say("REPLAY " + Path.GetFileName(pf) + ": " + rows.Count + " samples (" + (rows.Count > 0 ? ((rows[rows.Count - 1][0] - rows[0][0]) / 60).ToString("0.0") : "0") + " min of play)");
            int mCells = 0, mMesh = 0; double mMs = 0; int i0r = 0; double tMin = rows.Count > 0 ? rows[0][0] : 0; int done0 = totalCells, mesh0 = meshCells; double rd0 = readMs;
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i]; var pos = V.C + new Vector3D(r[1], r[2], r[3]); var vel = new Vector3D(r[4], r[5], r[6]);
                var a = Step(pos); var b = Physics(pos, vel); mCells += a[0] + b[0]; mMesh += a[1] + b[1]; mMs += a[2] + b[2];
                if (r[0] - tMin >= 60 || i == rows.Count - 1)
                {
                    var gr = rows[i0r]; double alt = (new Vector3D(r[1], r[2], r[3])).Length() - P.R, sp = vel.Length();
                    say("  minute to t=" + r[0].ToString("0") + " s (" + (alt).ToString("0") + " m from R, " + sp.ToString("0") + " m/s): GAME mesher cells " + (r[7] - gr[7]).ToString("0") + ", meshed " + (r[8] - gr[8]).ToString("0") + ", reads " + (r[9] - gr[9]).ToString("0") + " | SIM cells " + mCells + ", meshed " + mMesh + ", reads " + mMs.ToString("0") + " ms on one thread" + (double.IsNaN(nativeMs) ? "" : " + native " + (mMesh * nativeMs).ToString("0") + " ms"));
                    mCells = 0; mMesh = 0; mMs = 0; tMin = r[0]; i0r = i;
                }
            }
        }
        say("ALL: cells " + totalCells + " (empty " + emptyC + ", full " + fullC + ", meshed " + meshCells + "; read voxel by voxel and found uniform " + ReadUniform + "); classify shell/bounds/read " + V.ByShell + "/" + V.ByBounds + "/" + V.ToRead + "; ground asks " + V.Cols + " (" + V.ColMs.ToString("0") + " ms; grids kept for the material read " + CosmosVoxels.GridReused + "), materials " + V.MatCalls + " (" + V.MatMs.ToString("0") + " ms)");
        say("READ CACHE (" + CosmosVoxels.CacheMB + " MB): hits " + CosmosVoxels.CacheHits + ", misses " + CosmosVoxels.CacheMisses + " (" + (100.0 * CosmosVoxels.CacheHits / Math.Max(1, CosmosVoxels.CacheHits + CosmosVoxels.CacheMisses)).ToString("0") + " % answered from it), kept " + (CosmosVoxels.CacheBytesNow / 1048576.0).ToString("0.0") + " MB; repeats seen " + CosmosVoxels.Repeats);
        File.WriteAllText(outTxt, o.ToString()); return 0;
    }
}
