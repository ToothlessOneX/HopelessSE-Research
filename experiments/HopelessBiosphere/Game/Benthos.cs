// Benthos (v0.24.0, 2026-11-02): visible bottom animals near the camera, counted from the food web (Core/BenthosPlan).
// Owner 2026-11-01: "your list of things on the seafloor is still small"; "I wont be happy untill our seabed looks freal".
// - Every 0.5 s: the 1 m squares within the largest show radius of the camera's foot point are visited nearest first; on each square
//   each kind of the cell's template draws its count (fixed by the square, so animals stay put); a non-zero count places one clump model
//   (1, 2, 4 or 8 animals) at a fixed spot and turn in the square, on the ground, if the ground kind fits (rock / soft / any).
// - Limits: benthos.visible objects, 2 ms a pass (GAME CHOICE, as fish); objects past their show radius + 3 m are removed.
// - Static entities: no update, no physics, not saved, not synced.
// - Probes: every outcome is counted under benthos.* ; /seabed probe benthos.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using HopelessBiosphere.Core;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using VRage.Game.Entity;
using VRageMath;

namespace HopelessBiosphere
{
    /// <summary>v0.27.2: everything Benthos asks of the game (owner 2026-11-02: "you need to build another tool to be able to measure this
    /// yourself outside the game"). The game uses GameBenthosHost; the tick simulator (Tests/BenthosSim.cs) gives its own: Keen's real
    /// EarthLike shape, a measured spawn-cost model. The placement code itself is the same.</summary>
    interface IBenthosHost
    {
        bool Camera(out Vector3D pos);
        bool Planet(Vector3D pos, out long id, out Vector3D centre, out double radius, out WaterView view, out string why);
        Vector3D Closest(Vector3D global);                       // the ground point under a point (the game's GetClosestSurfacePointGlobal)
        EcoCell Cell { get; } string WhyNone { get; } EcoWeb Web { get; } int MaxVisible { get; } bool Eco { get; }
        bool ModelExists(string path); object Spawn(string path, MatrixD world); bool Alive(object h); void Close(object h);
    }

    sealed class GameBenthosHost : IBenthosHost
    {
        MyPlanet _p;
        public bool Camera(out Vector3D pos) { var cam = MySector.MainCamera; pos = cam != null ? cam.Position : Vector3D.Zero; return cam != null; }
        public bool Planet(Vector3D pos, out long id, out Vector3D centre, out double radius, out WaterView view, out string why)
        {
            id = 0; centre = Vector3D.Zero; radius = 0; view = null; why = null; _p = MyGamePruningStructure.GetClosestPlanet(pos);
            if (_p == null) { why = "no_planet"; return false; }
            id = _p.EntityId; centre = _p.PositionComp.GetPosition(); radius = _p.AverageRadius;
            foreach (var x in WaterLink.Views) if (x.Provider == _p.Provider.Material) view = x;
            if (view == null) { why = "no_view"; return false; }
            return true;
        }
        public Vector3D Closest(Vector3D g) => _p.GetClosestSurfacePointGlobal(g);
        public EcoCell Cell => FishWorld.Here; public string WhyNone => FishWorld.WhyNone; public EcoWeb Web => FishWorld.Web;
        public int MaxVisible => Plugin.Settings.BenthosVisible; public bool Eco => Plugin.Settings.FishEco;
        public bool ModelExists(string path) => File.Exists(path);
        public object Spawn(string path, MatrixD world)
        {
            var e = new MyEntity(); e.Init(null, path, null, null, null);
            e.Save = false; e.SyncFlag = false; e.Flags &= ~VRage.ModAPI.EntityFlags.Sync; e.WorldMatrix = world; MyEntities.Add(e); return e;
        }
        public bool Alive(object h) { var e = h as MyEntity; return e != null && !e.Closed; }
        public void Close(object h) { var e = h as MyEntity; if (e != null && !e.Closed) e.Close(); }
    }

    static class Benthos
    {
        internal static IBenthosHost Host = new GameBenthosHost();
        internal static string FolderOverride; internal static string Folder => FolderOverride ?? Plugin.Folder;
        internal static Func<string, Stream> Data = n => typeof(Benthos).Assembly.GetManifestResourceStream(n);
        internal static double SpawnMsTotal; internal static long Spawns;   // probe: game-thread time spent creating entities (calibrates the simulator's model)
        sealed class Obj { public object E; public long Row, Col; public int Kind, N; public Vector3D P; public double R; }
        static List<BenthosKind> _kinds; static string _loadNote = "not loaded";
        static readonly Dictionary<string, List<int>> _byTemplate = new Dictionary<string, List<int>>();
        static readonly Dictionary<long, Obj> _shown = new Dictionary<long, Obj>();
        static readonly HashSet<long> _empty = new HashSet<long>();      // squares x kind checked and left empty (ground kind, no model): not asked again
        static double _t, _wait = PassEvery; static long _planet;   // _wait: 0.1 s while a pass ran out of time (filling), else 0.5 s
        internal static int Shown => _shown.Count; internal static int Animals; internal static string Note = "not started"; internal static double LastPassMs;
        const double PassEvery = 0.5, Margin = 3;
        // v0.27.2, measured with Tests/BenthosSim (real code, Keen's EarthLike): the 2 ms budget was checked only once a square, so a square
        // with many kinds ran to 4-6 ms (13 ms once); and one 2 ms pass every 0.1 s could not fill the area in 10 s when an entity costs
        // 0.3 ms or more. Now: the budget is checked before every object, 1.5 ms a pass, and while filling a pass runs every 2nd frame.
        // TEST switches (the simulator's BEFORE run; never in the settings file): OldBudget = per square, 2 ms, 0.1 s between passes.
        internal static bool OldBudget, NoAccept;   // NoAccept: test switch, v0.27.2 shares (no ground acceptance)
        static readonly Dictionary<int, int[]> _accept = new Dictionary<int, int[]>();   // kind -> {placed, tried}: squares with animals the ground let it use
        static void Tried(int k, bool ok) { int[] a; if (!_accept.TryGetValue(k, out a)) _accept[k] = a = new int[2]; a[1]++; if (ok) a[0]++; if (a[1] > 4000) { a[0] /= 2; a[1] /= 2; } }
        static double BudgetMs => OldBudget ? 2 : 1.5; static double FillWait => OldBudget ? 0.1 : 1.0 / 30;

        static long Key(long row, long col, int kind) => (row * 0x1F3D5B79L) ^ (col * 0x2545F491L) ^ ((long)kind << 56);

        static bool Load()
        {
            if (_kinds != null) return _kinds.Count > 0;
            var problems = new List<string>(); _kinds = new List<BenthosKind>();
            try
            {
                var s = Data("HS/Data/benthos.csv");
                if (s == null) { _loadNote = "Data/benthos.csv missing from the DLL"; Probe.Count("benthos.load.missing"); return false; }
                using (var r = new StreamReader(s)) _kinds = BenthosPlan.Load(r, Host.Web, problems);
            }
            catch (Exception e) { Probe.Error("benthos.load", e); _loadNote = "load failed: " + e.Message; return false; }
            foreach (var p in problems) { Plugin.Log("benthos: " + p); Probe.Count("benthos.load.problem"); }
            for (int i = 0; i < _kinds.Count; i++) { List<int> l; if (!_byTemplate.TryGetValue(_kinds[i].Template, out l)) _byTemplate[_kinds[i].Template] = l = new List<int>(); l.Add(i); }
            _loadNote = _kinds.Count + " kinds in " + _byTemplate.Count + " templates" + (problems.Count > 0 ? ", " + problems.Count + " lines not used (see log)" : "");
            Plugin.Log("benthos: " + _loadNote); Probe.Set("benthos.load", _loadNote);
            return _kinds.Count > 0;
        }

        internal static void Tick(double dt)
        {
            _t += dt; if (_t < _wait) return; _t = 0; _wait = PassEvery;
            Probe.Count("benthos.pass.runs");
            int max = Host.MaxVisible;
            if (max <= 0 || !Host.Eco) { Note = max <= 0 ? "off (benthos.visible = 0)" : "off (fish.eco = 0: no food web)"; Probe.Set("benthos.run", Note); Clear(); return; }
            if (!Load()) { Note = _loadNote; Probe.Set("benthos.run", Note); return; }
            var cell = Host.Cell; Vector3D pos; bool hasCam = Host.Camera(out pos);
            if (cell == null || !hasCam) { if (_shown.Count > 0) { Probe.Count("benthos.cleared.no_cell", _shown.Count); Clear(); } Note = "none: " + Host.WhyNone; Probe.Count("benthos.pass.no_cell"); return; }
            string tk = TemplateKey(cell.T);
            List<int> kinds; if (!_byTemplate.TryGetValue(tk, out kinds) || kinds.Count == 0) { Note = "no bottom animals listed for the " + tk + " web"; Probe.Count("benthos.pass.no_kinds." + tk); Probe.Set("benthos.run", Note); return; }
            long pid; Vector3D c; double R; WaterView view; string why;
            if (!Host.Planet(pos, out pid, out c, out R, out view, out why)) { Probe.Count("benthos.pass." + why); return; }
            if (pid != _planet) { Clear(); _empty.Clear(); _accept.Clear(); _planet = pid; Probe.Count("benthos.planet_changed"); }
            var sw = Stopwatch.StartNew();
            var dir = Vector3D.Normalize(pos - c);
            double lat = Math.Asin(Math.Max(-1, Math.Min(1, dir.Z))), lon = Math.Atan2(dir.Y, dir.X);
            long row0, col0, cols0; BenthosPlan.Square(lat, lon, R, out row0, out col0, out cols0);

            // 1) remove what is now too far
            foreach (var kv in _shown.ToList())
                if (kv.Value.E == null || !Host.Alive(kv.Value.E) || Vector3D.DistanceSquared(kv.Value.P, pos) > (kv.Value.R + Margin) * (kv.Value.R + Margin))
                { Close(kv.Value); _shown.Remove(kv.Key); Probe.Count("benthos.removed_far"); }
            if (_empty.Count > 200000) { _empty.Clear(); Probe.Count("benthos.empty_cache_reset"); }

            // 2) visit squares nearest first (rings of Chebyshev distance), place what the food web says lives there
            // v0.27.2: each kind's radius, cut to its share of the limit (BenthosPlan.ShareRadius); the OldBudget test switch keeps the full radius
            var radius = new Dictionary<int, double>();
            { var sh = kinds.Select(k => BenthosPlan.ShowRadius(_kinds[k].SizeM)).ToArray();
              var mn = kinds.Select(k => { var kd = _kinds[k]; return BenthosPlan.Mean(kd, cell.B[kd.Pool], cell.T.Bt[kd.Pool] * cell.W[kd.Pool]); }).ToArray();
              var acc = kinds.Select(k => { int[] a; return _accept.TryGetValue(k, out a) ? (a[0] + 1.0) / (a[1] + 2.0) : 1.0; }).ToArray();
              var rr = OldBudget ? sh : BenthosPlan.ShareRadii(sh, mn, max, NoAccept ? null : acc);
              for (int i = 0; i < kinds.Count; i++) { radius[kinds[i]] = rr[i]; if (rr[i] < sh[i] - 0.05) Probe.Set("benthos.radius." + _kinds[kinds[i]].Model, rr[i].ToString("0.0") + " m (show " + sh[i].ToString("0") + " m, cut to its share of " + max + ")"); } }
            double rMax = radius.Values.Max(); int ringMax = (int)Math.Ceiling(rMax / BenthosPlan.SquareM);
            int placed = 0, asked = 0; bool budget = false;
            for (int ring = 0; ring <= ringMax && !budget; ring++)
                for (int dr = -ring; dr <= ring && !budget; dr++)
                    for (int dc = -ring; dc <= ring; dc++)
                    {
                        if (Math.Max(Math.Abs(dr), Math.Abs(dc)) != ring) continue;
                        if (sw.Elapsed.TotalMilliseconds > BudgetMs) { budget = true; _wait = FillWait; Probe.Count("benthos.pass.budget_hit"); break; }   // more to place: next pass soon (GAME CHOICE)
                        long row = row0 + dr; double sLat, sLon; long cols; BenthosPlan.Centre(row, 0, R, out sLat, out sLon, out cols);
                        // the same longitude in this row (rows differ in column count)
                        long col = (long)Math.Floor(((lon % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI)) / (2 * Math.PI) * cols) + dc; col = ((col % cols) + cols) % cols;
                        foreach (int k in kinds)
                        {
                            var kd = _kinds[k]; double show = radius[k];
                            // v0.27.2 (found by Tests/BenthosSim): rings are square, so their corners reach 1.41 x the radius; objects placed there
                            // were removed again in the next pass (past radius + 3 m) and placed again: 1400-1800 extra spawns a minute. Now
                            // the round distance decides, the same distance the removal uses (test switch OldBudget: the square ring).
                            if ((OldBudget ? ring : Math.Sqrt((double)dr * dr + (double)dc * dc)) * BenthosPlan.SquareM > show + 1) continue;
                            long key = Key(row, col, k); if (_shown.ContainsKey(key) || _empty.Contains(key)) continue;
                            double b = cell.B[kd.Pool]; if (!(b > 0)) { Probe.Count("benthos.skip.no_biomass"); continue; }
                            asked++; int n = BenthosPlan.CountMean(row, col, k, BenthosPlan.Mean(kd, b, cell.T.Bt[kd.Pool] * cell.W[kd.Pool])); int clump = BenthosPlan.Clump(n, BenthosPlan.U(BenthosPlan.Hash(row, col, k + 9000), 60));
                            if (clump == 0) { _empty.Add(key); Probe.Count("benthos.square.none"); continue; }
                            if (_shown.Count >= max) { Probe.Count("benthos.at_limit"); budget = true; break; }
                            if (!OldBudget && sw.Elapsed.TotalMilliseconds > BudgetMs) { budget = true; _wait = FillWait; Probe.Count("benthos.pass.budget_hit"); break; }   // v0.27.2: before every object
                            if (Place(view, c, R, row, col, k, kd, clump, show, pos, key)) placed++;
                        }
                    }
            sw.Stop(); LastPassMs = sw.Elapsed.TotalMilliseconds;
            Animals = _shown.Values.Sum(o => o.N);
            Note = _shown.Count + " objects (" + Animals + " animals) of " + _shown.Values.Select(o => o.Kind).Distinct().Count() + " kinds, " + tk + " web; this pass asked " + asked + " squares, placed " + placed + " in " + LastPassMs.ToString("0.00") + " ms";
            Probe.Set("benthos.run", Note);
        }

        static readonly Dictionary<EcoTemplate, string> _tkey = new Dictionary<EcoTemplate, string>();
        static string TemplateKey(EcoTemplate t)
        {
            string k; if (_tkey.TryGetValue(t, out k)) return k;
            k = Host.Web.Templates.Where(kv => kv.Value == t).Select(kv => kv.Key).FirstOrDefault() ?? "?"; _tkey[t] = k; return k;
        }

        static readonly Dictionary<string, bool> _modelOk = new Dictionary<string, bool>();
        static bool Place(WaterView view, Vector3D c, double R, long row, long col, int k, BenthosKind kd, int clump, double show, Vector3D cam, long key)
        {
            string model = Path.Combine(Folder, "Mod", "Models", "HS_Benthos_" + kd.Model + "_" + clump + ".mwm");
            bool ok; if (!_modelOk.TryGetValue(model, out ok)) { _modelOk[model] = ok = Host.ModelExists(model); if (!ok) { Plugin.Log("benthos: model missing " + Path.GetFileName(model) + " (" + kd.Species + ")"); Probe.Set("benthos.missing_model", Path.GetFileName(model)); } }
            if (!ok) { _empty.Add(key); Probe.Count("benthos.skip.model_missing"); return false; }
            ulong h = BenthosPlan.Hash(row, col, k + 7000);
            double lat, lon; long cols; BenthosPlan.Centre(row, col, R, out lat, out lon, out cols);
            // a fixed spot inside the square
            lat += (BenthosPlan.U(h, 50) - 0.5) * BenthosPlan.SquareM / R; lon += (BenthosPlan.U(h, 51) - 0.5) * 2 * Math.PI / cols;
            var dir = new Vector3D(Math.Cos(lat) * Math.Cos(lon), Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat));
            Vector3D surf; double ground, level; float cos;
            var kind = Commands.PlanAt(Host.Closest, c, R, view, dir, out surf, out ground, out cos, out level);
            if (double.IsNaN(level) || ground > level - 0.2) { _empty.Add(key); Tried(k, false); Probe.Count("benthos.skip.dry"); return false; }
            if (Vector3D.DistanceSquared(surf, cam) > (show + Margin) * (show + Margin)) { Probe.Count("benthos.skip.far_3d"); return false; }   // not cached: may come in range
            bool rock = kind == SeabedKind.Kelp || kind == SeabedKind.CoralReef || kind == SeabedKind.SubtidalRock || kind == SeabedKind.LakeRock || kind == SeabedKind.Shingle || kind == SeabedKind.IceShore;
            if (kd.Where == "rock" && !rock) { _empty.Add(key); Tried(k, false); Probe.Count("benthos.skip.wants_rock"); return false; }
            if (kd.Where == "soft" && rock) { _empty.Add(key); Tried(k, false); Probe.Count("benthos.skip.wants_soft"); return false; }
            // v0.27.1: stand on the ground's own slope (a gorgonian on a rock wall grows out of the wall, not straight up through it): the
            // ground normal from 4 surface points 0.4 m around the spot (GAME CHOICE: animal-sized footprint); on a probe fault: straight up
            var up = dir;
            try
            {
                var e1 = Vector3D.CalculatePerpendicularVector(dir); var e2 = Vector3D.Cross(dir, e1);
                Func<Vector3D, double, Vector3D> g = (sd, m) => Host.Closest(surf + sd * m + dir * 2);
                var nrm = Vector3D.Cross(g(e1, 0.4) - g(e1, -0.4), g(e2, 0.4) - g(e2, -0.4)); double nl = nrm.Length();
                if (nl > 1e-6) { nrm /= nl; if (Vector3D.Dot(nrm, dir) < 0) nrm = -nrm; up = nrm; Probe.Count(Vector3D.Dot(nrm, dir) < 0.7 ? "benthos.slope.steep" : "benthos.slope.flat"); }
                else Probe.Count("benthos.slope.no_normal");
            }
            catch (Exception ex) { Probe.Error("benthos.slope", ex); }
            surf -= up * 0.01;                                                   // 1 cm into the ground: no gap under the animal on a slope
            var fwd = Vector3D.Normalize(Vector3D.Cross(up, Vector3D.CalculatePerpendicularVector(up)));
            double yaw = BenthosPlan.U(h, 52) * 2 * Math.PI; fwd = Vector3D.Transform(fwd, Quaternion.CreateFromAxisAngle((Vector3)up, (float)yaw));
            object e; var st = Stopwatch.StartNew();
            try { e = Host.Spawn(model, MatrixD.CreateWorld(surf, fwd, up)); }
            catch (Exception ex) { Probe.Error("benthos.entity_init " + Path.GetFileName(model), ex); _empty.Add(key); return false; }
            st.Stop(); SpawnMsTotal += st.Elapsed.TotalMilliseconds; Spawns++; Probe.Time("time.benthos_spawn", st.Elapsed.TotalMilliseconds);   // measured in game: calibrates BenthosSim
            Tried(k, true);
            _shown[key] = new Obj { E = e, Row = row, Col = col, Kind = k, N = clump, P = surf, R = show };
            Probe.Count("benthos.placed." + kd.Template + "." + kd.Model);
            return true;
        }

        static void Close(Obj o) { try { if (o.E != null) Host.Close(o.E); } catch (Exception e) { Probe.Error("benthos.close", e); } }
        internal static void Clear() { foreach (var o in _shown.Values) Close(o); _shown.Clear(); Animals = 0; }
        internal static IEnumerable<MyEntity> Entities() => _shown.Values.Select(o => o.E as MyEntity).Where(e => e != null && !e.Closed).ToList();
        /// <summary>The simulator's view: (kind index, animals, position) of every object shown; full reset between runs.</summary>
        internal static List<Tuple<int, int, object>> ShownHandles() => _shown.Values.Select(o => Tuple.Create(o.Kind, o.N, o.E)).ToList();   // the simulator's matrices
        internal static List<Tuple<int, int, Vector3D>> Shown3() => _shown.Values.Select(o => Tuple.Create(o.Kind, o.N, o.P)).ToList();
        internal static List<BenthosKind> Kinds => _kinds;
        internal static void Reset() { Clear(); _empty.Clear(); _accept.Clear(); _modelOk.Clear(); _tkey.Clear(); _planet = 0; _t = 0; _wait = PassEvery; SpawnMsTotal = 0; LastPassMs = 0; Spawns = 0; }
    }
}
