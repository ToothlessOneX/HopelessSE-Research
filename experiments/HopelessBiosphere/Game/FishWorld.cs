// FishWorld (2026-11-01; v0.20 the whole food web): the ecosystem of every planet with water, in the game.
// Owner (2026-11-01 15:20): "the preditors have a food source but the herbivoris fish do not ... we will need all of it to be simulated ...
// anything that we can not render on screen needs to run in simulation outside of the game"; 17:22: "Every planet that has water gets life".
// - Model: Core/EcoWeb, a full Ecosim food web per cell from real published Ecopath models (Data/eco_templates.csv): producers,
//   nutrients, plankton, invertebrates, detritus, birds and mammals, and our 298 species in their fish groups.
// - Grid: every planet with Hopeless Water water is cut into cells of CellM (1 km, GAME CHOICE: measured cost and memory below) in rows of
//   equal area (latitude rows; each row has round(2 pi cos(lat) R / CellM) cells). A cell's habitat comes from our seabed plan at its centre
//   (coral -> reef, kelp -> kelp, seagrass/sand/beach/marsh -> seagrass, deep ooze or > 200 m -> deep, ice shore or under 3 C -> polar,
//   fresh water -> lake, other sea -> open), its water temperature from Water's climate. Open water picks its template by temperature
//   (North Sea under 13 C, Azores to 22 C, Lesser Antilles above; GAME CHOICE: midpoints between the models' own temperatures); polar picks
//   the Barents Sea in the north and the Antarctic Peninsula in the south.
// - Scan: the game thread samples the grid at most ScanMsPerFrame (2 ms) a frame until a planet is done (then "scanned" is saved).
// - Time: the SHARED season clock of Hopeless Water / Hydro (v0.38.1; was the world clock x fish.timeBoost). Every cell of every planet
//   runs on worker threads in 1-day steps; the cells furthest behind go first, at most PassMs (40 ms) a pass, a pass every second.
//   Fish of our species move between neighbouring cells (MigrateRate, GAME CHOICE).
// - What you see: up to fish.visible fish near the camera, drawn from the biomass of our species in the cell you are in.
// - Store: Core/EcoStore (SQLite via Windows' winsqlite3). v0.20.1: the working file is in the plugin's own folder
//   (%AppData%\SpaceEngineers\HopelessBiosphere\eco\<world>.db), open only while one read or write runs; after each write it is copied to the
//   world folder as HopelessBiosphere_eco.db (so the fish go with the world), never while the game is saving (MyAsyncSaving.InProgress), and a
//   save of ours follows every game save. v0.20.0 kept the file open in the world folder and the game's save failed ("Couldn't access file").
//   Every 5 minutes and when leaving the world. Without SQLite the cells live for the session only (the log says so).
// What else this changes: nothing outside fish. fish.eco off stops the model and removes the visible fish; /seabed fish still works.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using HopelessBiosphere.Core;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Planet;
using Sandbox.Game.GameSystems;
using Sandbox.Game.World;
using VRage.Game.Entity;
using VRageMath;

namespace HopelessBiosphere
{
    static class FishWorld
    {
        internal static FishEco Eco; internal static EcoWeb Web;
        const double CellM = 1000, ScanMsPerFrame = 2, PassMs = 40, MigrateRate = 0.01, SaveEverySec = 300;
        sealed class Grid { public MyPlanet P; public WaterView V; public long Id; public double R, Step; public int Rows; public int[] Cols; public int ScanJ, ScanI; public bool Done; public long Samples, Water; public double Ms; public string Name; }
        static readonly Dictionary<long, Grid> _grids = new Dictionary<long, Grid>();
        static readonly Dictionary<long, EcoCell> _cells = new Dictionary<long, EcoCell>();      // key: planet hash, row, column
        static EcoCell[] _list = new EcoCell[0];                                                 // copy for the workers (replaced, never changed)
        static readonly object _lock = new object(), _run = new object(); static int _busy;
        static double _lastShared = double.NaN;   // the shared clock's day at the last tick (v0.38.1)
        static double _passT, _saveT, _scanT; static EcoCell _here; static string _hereWhy = "not under water";
        internal static EcoCell Here => _here;   // v0.24.0: the cell under the camera, for Benthos
        internal static string WhyNone => _hereWhy == "" ? "none expected here" : _hereWhy;
        internal static int Ticks, Visible, OnDemand, Species; internal static double MoveMs, Expected; internal static double LastPassMs, LastPassDays; internal static long StepsDone; internal static string Note = "not started";
        sealed class Vis { public MyEntity E; public int Row, Pose; public float L, Scale; public Vector3D P, V; public double T; }
        static readonly List<Vis> _vis = new List<Vis>(); static readonly System.Random _rnd = new System.Random();
        static string _work, _worldDb; static bool _hasStore; static readonly HashSet<long> _scanned = new HashSet<long>();
        internal static string StoreNote = "no world"; static string _world; internal static double SaveMs; static bool _gameSaving; internal static int Copies, CopiesSkipped;

        static void Load()
        {
            if (Eco != null) return;
            using (var r = new StreamReader(typeof(FishWorld).Assembly.GetManifestResourceStream("HS/Data/fish_eco.csv"))) Eco = new FishEco(FishSpecies.Load(r));
            using (var r = new StreamReader(typeof(FishWorld).Assembly.GetManifestResourceStream("HS/Data/eco_templates.csv"))) Web = EcoWeb.Load(r);
            Plugin.Log("fish world: " + Eco.Species.Count + " species; food-web templates: " + string.Join(", ", Web.Templates.Values.Select(t => t.Hab + " (" + t.Name + ", " + t.N + " pools, " + t.LPred.Length + " links" + (t.Rebalanced > 0 ? ", " + t.Rebalanced + " groups fed from outside" : "") + ")")));
        }
        static long Key(long planet, int j, int i) => (planet * 1000003L) ^ ((long)j << 32) ^ (uint)i;

        internal static void Tick(double dt)
        {
            if (!Plugin.Settings.FishEco) { Probe.Set("fish_world.run", "off (fish.eco = 0)"); if (_vis.Count > 0) ClearVisible(); return; }
            try
            {
                Load(); _passT += dt; _saveT += dt; _scanT += dt;
                string world = MySession.Static != null ? MySession.Static.CurrentPath : null;
                if (world != _world) SwitchWorld(world);
                if (_world == null) { Probe.Set("fish_world.run", "no world loaded"); return; }
                Probe.Set("fish_world.run", "running in " + Path.GetFileName(_world.TrimEnd('\\', '/')));
                using (new ProbeTimer("time.fish_scan")) Scan();
                // v0.38.1 (owner 2026-11-02: "we only need one weather system for all the plugins and one clock"): the fish follow the SHARED
                // season clock of Hopeless Water / Hydro (HopelessWorlds.Net.WorldSeconds / IceSeason.DaySeconds: a year in 96 h of play, the
                // server's clock in multiplayer). We add the days that clock moved since the last tick, so a save made with the old clock
                // (fish.timeBoost) goes on from where it was. No shared clock (Water missing or changed): the fish wait (probe says so).
                double shared = WaterLink.SharedDays();
                if (double.IsNaN(shared)) { Probe.Count("fish_world.clock.no_shared_clock"); Probe.Set("fish_world.clock", "waiting: no shared season clock (Hopeless Water)"); }
                else
                {
                    if (double.IsNaN(Web.SimDays) || Web.SimDays < 0) Web.SimDays = 0;
                    if (!double.IsNaN(_lastShared) && shared > _lastShared && shared - _lastShared < 30) Web.SimDays += shared - _lastShared;
                    else if (!double.IsNaN(_lastShared) && shared != _lastShared) Probe.Count("fish_world.clock.jump_ignored");
                    _lastShared = shared; Probe.Set("fish_world.clock", "shared season clock: day " + shared.ToString("0.00") + "; fish day " + Web.SimDays.ToString("0.00"));
                }
                // a save of ours follows every game save (so the world folder's copy matches it), and one every SaveEverySec
                bool saving = GameSaving(); if (_gameSaving && !saving) _saveT = SaveEverySec; _gameSaving = saving;
                if (_saveT >= SaveEverySec && saving) Probe.Count("fish_world.save.waits_for_game_save");
                if (_saveT >= SaveEverySec && !saving && _busy == 0) { _saveT = 0; Interlocked.Exchange(ref _busy, 1); ThreadPool.QueueUserWorkItem(_ => { try { lock (_run) SaveNow(false); } catch (Exception e) { Probe.Error("fish_world.save", e); } finally { Interlocked.Exchange(ref _busy, 0); } }); }
                else if (_passT >= 1.0 && _busy != 0) Probe.Count("fish_world.pass.skipped_busy");
                else if (_passT >= 1.0 && Interlocked.CompareExchange(ref _busy, 1, 0) == 0)
                {
                    _passT = 0; var list = _list; double now = Web.SimDays;
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        try { lock (_run) Pass(list, now); Ticks++; Probe.Count("fish_world.pass.runs"); }
                        catch (Exception e) { Note = "model error: " + e.Message; Probe.Error("fish_world.pass", e); }
                        finally { LastPassMs = sw.Elapsed.TotalMilliseconds; Probe.Time("time.fish_pass_worker", LastPassMs); Interlocked.Exchange(ref _busy, 0); }
                    });
                }
                // v0.23.1: every 0.5 s (was 2 s), with a 2 ms fill budget: the same fish, spread over frames
                if (_scanT >= 0.5) { _scanT = 0; using (new ProbeTimer("time.fish_find_and_fill")) FindCell(); }
                using (new ProbeTimer("time.fish_move")) MoveVisible(dt);
            }
            catch (Exception e) { Note = "error: " + e.Message; Probe.Error("fish_world.tick", e); }   // v0.22.0: was silent
        }

        // ---- the worker pass: the cells furthest behind the world clock take 1-day steps, within the time budget; neighbours mix
        static void Pass(EcoCell[] list, double now)
        {
            if (list.Length == 0) { Probe.Count("fish_world.pass.no_cells"); return; }
            var sw = System.Diagnostics.Stopwatch.StartNew(); double behind = 0;
            // two workers when there is much to do (the game's ThreadPool; each cell is only touched by one worker)
            var order = list.Where(c => c.Day <= now - 1).OrderBy(c => c.Day).ToArray();
            int threads = order.Length > 2000 ? 2 : 1; long steps = 0;
            Action<int> work = w =>
            {
                for (int k = w; k < order.Length; k += threads)
                {
                    if (sw.Elapsed.TotalMilliseconds > PassMs) break;
                    var c = order[k]; int n = 0;
                    while (c.Day <= now - 1 && n++ < 30 && sw.Elapsed.TotalMilliseconds < PassMs) { Web.Step(c, 1); Interlocked.Increment(ref steps); }
                }
            };
            if (threads == 1) work(0); else { var t2 = new Thread(() => work(1)) { IsBackground = true }; t2.Start(); work(0); t2.Join(); }
            // migration: each cell with its east and north neighbours, scaled by the days that passed since the last pass (both at about the same day)
            if (sw.Elapsed.TotalMilliseconds > PassMs) Probe.Count("fish_world.pass.budget_used_up");
            long mig = 0;
            foreach (var c in order.Take(4000))
            {
                EcoCell e;
                foreach (var nk in Neighbours(c)) if (TryGet(nk, out e) && Math.Abs(e.Day - c.Day) < 2) { EcoWeb.Migrate(c, e, 1, MigrateRate); mig++; }
            }
            foreach (var c in list) behind = Math.Max(behind, now - c.Day);
            StepsDone += steps; LastPassDays = behind;
            Probe.Count("fish_world.pass.cell_days", steps); Probe.Count("fish_world.pass.migrations", mig); Probe.Count("fish_world.pass.cells_behind", order.Length);
        }
        static bool TryGet(long k, out EcoCell c) { lock (_lock) return _cells.TryGetValue(k, out c); }
        static IEnumerable<long> Neighbours(EcoCell c)
        {
            Grid g; lock (_lock) _grids.TryGetValue(c.Planet, out g); if (g == null) yield break;
            int n = g.Cols[c.J]; yield return Key(c.Planet, c.J, (c.I + 1) % n);
            if (c.J + 1 < g.Rows) { int n2 = g.Cols[c.J + 1]; yield return Key(c.Planet, c.J + 1, (int)Math.Round((c.I + 0.5) * n2 / n - 0.5) % n2); }
        }

        // ---- the grid scan (game thread, ScanMsPerFrame a frame): every planet with water, rows of equal area
        static void Scan()
        {
            var views = WaterLink.Views; if (views.Length == 0) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var planet in MyPlanets.Static != null ? MyPlanets.GetPlanets() : new List<MyPlanet>())
            {
                if (planet == null || planet.Closed) continue;
                Grid g; long id = planet.EntityId;
                if (!_grids.TryGetValue(id, out g))
                {
                    WaterView v = null; foreach (var x in views) if (x.Provider == planet.Provider.Material) v = x; if (v == null) continue;
                    double R = planet.AverageRadius, step = CellM / R; int rows = (int)Math.Ceiling(Math.PI / step);
                    var cols = new int[rows]; for (int j = 0; j < rows; j++) { double lat = -Math.PI / 2 + (j + 0.5) * Math.PI / rows; cols[j] = Math.Max(1, (int)Math.Round(2 * Math.PI * Math.Cos(lat) / step)); }
                    g = new Grid { P = planet, V = v, Id = id, R = R, Step = step, Rows = rows, Cols = cols, Name = v.Name ?? planet.Name };
                    lock (_lock) g.Done = _scanned.Contains(id);
                    lock (_lock) _grids[id] = g;
                    Plugin.Log("fish world: planet " + g.Name + ": grid " + rows + " rows, " + cols.Sum() + " cells of " + CellM + " m" + (g.Done ? " (scanned before)" : ", scanning"));
                }
                if (g.Done) continue;
                var added = new List<EcoCell>();
                while (!g.Done && sw.Elapsed.TotalMilliseconds < ScanMsPerFrame)
                {
                    int j = g.ScanJ, i = g.ScanI;
                    long k = Key(id, j, i); bool have; lock (_lock) have = _cells.ContainsKey(k);
                    if (!have)
                    {
                        double lat = -Math.PI / 2 + (j + 0.5) * Math.PI / g.Rows, lon = (i + 0.5) * 2 * Math.PI / g.Cols[j];
                        var dir = new Vector3D(Math.Cos(lat) * Math.Cos(lon), Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat));
                        var t0 = sw.Elapsed.TotalMilliseconds; var cell = MakeCell(g, dir, j, i, lat); g.Ms += sw.Elapsed.TotalMilliseconds - t0; g.Samples++;
                        if (cell != null) { added.Add(cell); g.Water++; } else Probe.Count("fish_world.scan.dry_or_no_template");
                        Probe.Count("fish_world.scan.samples");
                    }
                    if (++g.ScanI >= g.Cols[j]) { g.ScanI = 0; if (++g.ScanJ >= g.Rows) g.Done = true; }
                }
                if (added.Count > 0) lock (_lock) { foreach (var c in added) _cells[Key(c.Planet, c.J, c.I)] = c; _list = _cells.Values.ToArray(); }
                if (g.Done)
                {
                    Plugin.Log("fish world: planet " + g.Name + " scanned: " + g.Samples + " samples, " + g.Water + " water cells, " + (g.Samples > 0 ? (g.Ms * 1000 / g.Samples).ToString("0") : "0") + " us a sample on the game thread");
                    lock (_lock) _scanned.Add(id);   // written with the next save
                }
                if (sw.Elapsed.TotalMilliseconds >= ScanMsPerFrame) break;
            }
        }

        static EcoCell MakeCell(Grid g, Vector3D dir, int j, int i, double lat)
        {
            var planet = g.P; var v = g.V; var c = planet.PositionComp.GetPosition();
            var surf = planet.GetClosestSurfacePointGlobal(c + dir * g.R); double ground = (surf - c).Length(); double level;
            var kind = SeabedSwap.Kind(v, dir, ground, 1f, out level);                  // slope not needed for the habitat (1 surface sample)
            if (double.IsNaN(level) || level <= ground + 0.5) return null;
            double mean = 15, day; bool sea = !double.IsNaN(v.Sea) && v.Ocean(dir); double surfM = sea ? v.SeaSurfM : double.NaN;
            if (double.IsNaN(surfM)) { int L = v.LakeAt(dir); if (L >= 0 && v.LakeSurfM != null && L < v.LakeSurfM.Length) surfM = v.LakeSurfM[L]; }
            if (v.Climate != null && !double.IsNaN(surfM)) v.Climate(dir, surfM, out mean, out day);
            float depth = (float)(level - ground); bool salt = sea && (v.SeaKind == WaterKind.SaltSea || v.SeaKind == WaterKind.Other);
            string hab = Habitat(kind, depth, (float)mean, salt); float latDeg = (float)(lat * 180 / Math.PI);
            string tn = hab == "open" ? (mean < 13 ? "open_cold" : mean < 22 ? "open_warm" : "open_trop") : hab == "polar" ? (latDeg >= 0 ? "polar" : "polar_s") : hab;
            EcoTemplate t; if (!Web.Templates.TryGetValue(tn, out t)) return null;
            var patch = new FishPatch { Habitat = hab, Fresh = !salt, Depth = depth, TempC = (float)mean, AreaM2 = (float)(CellM * CellM) };
            var cell = Web.NewCell(t, row => FishEco.Suitability(Eco.Get(row), patch), (float)mean, latDeg);
            cell.Planet = g.Id; cell.J = j; cell.I = i; cell.Depth = depth; cell.Fresh = !salt; cell.Hab = hab;
            return cell;
        }

        // ---- store
        static bool GameSaving() { try { return Sandbox.Game.Screens.Helpers.MyAsyncSaving.InProgress; } catch { return false; } }
        static void SwitchWorld(string world)
        {
            lock (_run)
            {
                if (_world != null) SaveNow(true);
                _hasStore = false; ClearVisible(); Benthos.Clear(); lock (_lock) { _cells.Clear(); _grids.Clear(); _list = new EcoCell[0]; _scanned.Clear(); } _here = null; Web.SimDays = 0; _lastShared = double.NaN; _world = world;
                if (world == null) { StoreNote = "no world"; return; }
                try
                {
                    _worldDb = Path.Combine(world, "HopelessBiosphere_eco.db"); Rename.OldWorldFile(world, _worldDb);
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceEngineers", "HopelessBiosphere", "eco"); Directory.CreateDirectory(dir);
                    string name = new string(Path.GetFileName(world.TrimEnd('\\', '/')).Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
                    _work = Path.Combine(dir, name + "_" + ((uint)world.ToLowerInvariant().GetHashCode()).ToString("x8") + ".db");
                    // the world's copy is the truth when the world loads (v0.20.0 left WAL files beside it: take them along, SQLite folds them in)
                    foreach (var x in new[] { "", "-wal", "-shm", "-journal" }) if (File.Exists(_work + x)) File.Delete(_work + x);
                    bool had = File.Exists(_worldDb);
                    if (had) foreach (var x in new[] { "", "-wal", "-shm" }) if (File.Exists(_worldDb + x)) File.Copy(_worldDb + x, _work + x, true);
                    int dropped; List<EcoCell> cells; double sd; Dictionary<string, string> meta;
                    using (var st = new EcoStore(_work)) { cells = st.ReadAll(Web, out dropped); sd = st.SimDays; meta = st.AllMeta(); StoreNote = "SQLite " + st.SqliteVersion; }
                    foreach (var x in new[] { "-wal", "-shm" }) if (File.Exists(_worldDb + x)) { try { File.Delete(_worldDb + x); Plugin.Log("fish world: removed the old " + Path.GetFileName(_worldDb + x) + " (v0.20.0)"); } catch { } }
                    if (!double.IsNaN(sd)) Web.SimDays = sd;
                    lock (_lock) { foreach (var c in cells) _cells[Key(c.Planet, c.J, c.I)] = c; _list = _cells.Values.ToArray(); foreach (var kv in meta) { long id; if (kv.Key.StartsWith("scanned:") && kv.Value == "1" && long.TryParse(kv.Key.Substring(8), out id)) _scanned.Add(id); } }
                    _hasStore = true;
                    StoreNote += ", " + cells.Count + " cells loaded" + (had ? " from the world" : " (new)") + (dropped > 0 ? ", " + dropped + " dropped (template changed)" : "");
                    Plugin.Log("fish world: food-web store: work file " + _work + ", world copy " + _worldDb + ": " + StoreNote + "; fish year " + (Web.SimDays / 365).ToString("0.0"));
                }
                catch (Exception e) { _hasStore = false; StoreNote = "no store (" + e.GetType().Name + ": " + e.Message + "); cells live for this session only"; Probe.Error("fish_world.store_open", e); }
            }
        }
        static void SaveNow(bool leaving)   // under _run
        {
            if (!_hasStore) { Probe.Count("fish_world.save.no_store"); return; }
            try
            {
                Probe.Count("fish_world.save.runs"); var sw = System.Diagnostics.Stopwatch.StartNew(); var list = _list; long[] scanned; lock (_lock) scanned = _scanned.ToArray();
                using (var st = new EcoStore(_work)) { st.Write(list, Web.SimDays); foreach (var id in scanned) st.SetMeta("scanned:" + id, "1"); }
                SaveMs = sw.Elapsed.TotalMilliseconds;
                // copy to the world folder, never while the game saves (it checks every file there first)
                string copy;
                if (GameSaving()) { CopiesSkipped++; copy = "world copy waits (the game is saving)"; }
                else
                {
                    string tmp = _worldDb + ".new"; File.Copy(_work, tmp, true);
                    if (GameSaving()) { File.Delete(tmp); CopiesSkipped++; copy = "world copy waits (the game began saving)"; }
                    else { if (File.Exists(_worldDb)) File.Delete(_worldDb); File.Move(tmp, _worldDb); Copies++; copy = "copied to the world folder in " + (sw.Elapsed.TotalMilliseconds - SaveMs).ToString("0") + " ms"; }
                }
                Plugin.Log("fish world: saved " + list.Length + " cells in " + SaveMs.ToString("0") + " ms, " + copy + "; fish year " + (Web.SimDays / 365).ToString("0.00") + "; last pass " + LastPassMs.ToString("0.0") + " ms, furthest cell " + LastPassDays.ToString("0.0") + " days behind" + (leaving ? "; leaving the world" : ""));
            }
            catch (Exception e) { Probe.Error("fish_world.save", e); }
        }

        // ---- the cell under the camera (game thread, every 2 s), and the fish shown from its biomass
        static void FindCell()
        {
            Probe.Count("fish_world.find.runs");
            var cam = MySector.MainCamera; if (cam == null) { Why("no camera"); return; }
            var pos = cam.Position; var planet = MyGamePruningStructure.GetClosestPlanet(pos); if (planet == null) { _here = null; Why("no planet"); return; }
            Grid g; lock (_lock) _grids.TryGetValue(planet.EntityId, out g); if (g == null) { _here = null; Why("no water grid on this planet"); return; }
            var c = planet.PositionComp.GetPosition(); var dir = Vector3D.Normalize(pos - c);
            Vector3D surf; double ground, level; float cos;
            Commands.PlanAt(planet, g.V, dir, out surf, out ground, out cos, out level);
            double camR = (pos - c).Length();
            if (double.IsNaN(level)) { _here = null; Why("camera not over any water"); return; }
            if (camR > level) { _here = null; Why("camera above the water surface (" + (camR - level).ToString("0.0") + " m up)"); if (_vis.Count > 0) { Probe.Count("fish_world.shown.cleared_left_water", _vis.Count); ClearVisible(); } return; }
            if (camR < ground - 2) { _here = null; Why("camera under the ground"); return; }
            double lat = Math.Asin(Math.Max(-1, Math.Min(1, dir.Z))), lon = Math.Atan2(dir.Y, dir.X); if (lon < 0) lon += 2 * Math.PI;
            int j = Math.Max(0, Math.Min(g.Rows - 1, (int)Math.Floor((lat + Math.PI / 2) / Math.PI * g.Rows))); int i = (int)Math.Floor(lon / (2 * Math.PI) * g.Cols[j]) % g.Cols[j];
            EcoCell cell; if (!TryGet(Key(g.Id, j, i), out cell))
            {
                // v0.22.0 (owner 2026-11-01 22:14: "the water should be automaticaly populated with lots of various fish"): a 1 km cell got
                // a food web only if its CENTRE was under water, so coasts (kelp, seagrass, beaches: the richest water) had none. The camera
                // is under water here, so make the cell from this point and keep it (it is simulated and saved like any other).
                cell = MakeCell(g, dir, j, i, lat);
                if (cell == null) { _here = null; Why("no food web could be made here (no habitat template)"); return; }
                lock (_lock) { _cells[Key(g.Id, j, i)] = cell; _list = _cells.Values.ToArray(); }
                OnDemand++; Plugin.Log("fish world: cell " + j + "," + i + " on " + g.Name + " made where you are (its centre is dry): " + cell.Hab + " (" + cell.T.Name + "), " + cell.Depth.ToString("0") + " m");
            }
            _here = cell; _hereWhy = ""; Probe.Count("fish_world.find.in_cell");
            Probe.Set("fish_world.here", g.Name + " cell " + j + "," + i + ": " + cell.Hab + " (" + cell.T.Name + "), " + cell.Depth.ToString("0") + " m, " + cell.TempC.ToString("0.0") + " C; you are " + (level - camR).ToString("0") + " m down");
            FillVisible(cell, pos, planet, c, ground, level);
        }

        static void Why(string w) { _hereWhy = w; Probe.Count("fish_world.find.none." + new string(w.Split('(')[0].Trim().Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray())); Probe.Set("fish_world.here", "no cell: " + w); }

        internal static string Habitat(SeabedKind k, float depth, float tempC, bool salt)
        {
            if (!salt) return "lake";
            if (k == SeabedKind.IceShore || tempC < 3f) return "polar";
            if (k == SeabedKind.DeepOoze || depth > 200f) return "deep";
            if (k == SeabedKind.CoralReef) return "reef";
            if (k == SeabedKind.Kelp || k == SeabedKind.SubtidalRock) return "kelp";   // rocky reef: the kelp/rocky-reef web (deep rock is "deep" above)
            if (k == SeabedKind.Seagrass || k == SeabedKind.Sand || k == SeabedKind.Beach || k == SeabedKind.Shingle || k == SeabedKind.SaltMarsh) return "seagrass";
            return "open";
        }

        // mean weight (g) of a fish of one year and older: stable age structure e^(-M a) with von Bertalanffy weight
        static readonly Dictionary<int, double> _meanW = new Dictionary<int, double>();
        static double MeanAdultG(FishSpecies s)
        {
            double v; if (_meanW.TryGetValue(s.Row, out v)) return v; double n = 0, w = 0;
            for (int a = 1; a < s.Ages; a++) { double na = Math.Exp(-s.M * a); n += na; w += na * s.WeightKg(s.LengthAt(a + 0.5f)) * 1000; }
            return _meanW[s.Row] = n > 0 ? w / n : 1;
        }

        static void FillVisible(EcoCell p, Vector3D cam, MyPlanet planet, Vector3D c, double ground, double level)
        {
            var up = Vector3D.Normalize(cam - c);
            Probe.Count("fish_world.fill.runs");
            foreach (var f in _vis.ToList()) if (f.E == null || f.E.Closed || Vector3D.DistanceSquared(f.P, cam) > ShowR * ShowR) { Close(f); _vis.Remove(f); Probe.Count("fish_world.shown.removed_far_or_closed"); }
            int max = Plugin.Settings.FishVisible; if (_vis.Count >= max) { Visible = _vis.Count; Probe.Count("fish_world.fill.at_limit"); return; }
            // expected fish (one year and older) of each of our species in a 40 m circle: biomass (g/m2) x area / mean weight
            var want = new List<KeyValuePair<int, double>>(); double circle = Math.PI * 40 * 40;
            foreach (var kv in p.T.PoolOfSpecies)
            {
                double B = p.B[kv.Value]; if (B <= 0) continue; var s = Eco.Get(kv.Key);
                double n = B * circle / MeanAdultG(s); if (n > 0.05) want.Add(new KeyValuePair<int, double>(kv.Key, n));
            }
            double total = want.Sum(w => w.Value); Expected = total; if (total <= 0) { Visible = _vis.Count; Probe.Count("fish_world.fill.none_expected"); Probe.Set("fish_world.fill", "this cell's food web has none of our species above 0.05 fish in 40 m"); return; }
            Probe.Set("fish_world.fill", want.Count + " of our species expected here, " + total.ToString("0") + " fish in 40 m");
            int tries = 0; var fb = System.Diagnostics.Stopwatch.StartNew();
            while (_vis.Count < max && _vis.Count < total && tries++ < 60)   // v0.22.0: 60 groups per 2 s (was 8), never more than the web expects
            {
                if (fb.Elapsed.TotalMilliseconds > FillBudgetMs) { Probe.Count("fish_world.fill.budget_stop"); break; }   // v0.23.1: probe found 10-30 ms frames from model loads
                double pick = _rnd.NextDouble() * total; int row = want[0].Key; foreach (var w in want) { pick -= w.Value; if (pick <= 0) { row = w.Key; break; } }
                var s = Eco.Get(row); string model = Path.Combine(Plugin.Folder, "Mod", "Models", string.Format("HS_Fish_{0:000}.mwm", row)); if (!File.Exists(model)) { Probe.Count("fish_world.fill.skip.model_missing"); Probe.Set("fish_world.missing_model", Path.GetFileName(model) + " (" + s.Name + ")"); continue; }
                int group = s.Schooling ? 5 + _rnd.Next(8) : 1; float Lmodel = FishTest.LengthM(row);
                // the age shown: drawn from the stable age structure e^(-M a) from one year up; its length from von Bertalanffy (the model is
                // built at the species' common length and scaled; 0.3x..2.5x, GAME CHOICE limits)
                double tot = 0; for (int q = 1; q < s.Ages; q++) tot += Math.Exp(-s.M * q);
                double pk = _rnd.NextDouble() * tot; int age = 1; for (int q = 1; q < s.Ages; q++) { pk -= Math.Exp(-s.M * q); if (pk <= 0) { age = q; break; } }
                float L = s.LengthAt(age + 0.5f) / 100f; float scale = Math.Max(0.3f, Math.Min(2.5f, L / Math.Max(0.01f, Lmodel)));
                var side = Vector3D.CalculatePerpendicularVector(up); var ang = _rnd.NextDouble() * Math.PI * 2;
                // distance by size (v0.19.1): 6-20 m put a 2.8 cm bristlemouth at 1 pixel (owner 14:56: "says there is a fish 10 meters away when
                // there is no fish"). Now 15-60 body lengths, within 0.6-6 m and 1.5-20 m (GAME CHOICE: a fish stays several pixels long, as
                // a diver sees small fish only close). Fish of 33 cm and up keep 6-20 m.
                double dMin = Math.Max(0.6, Math.Min(6, 15 * L)), dMax = Math.Max(1.5, Math.Min(ShowR - 5, 100 * L));   // v0.22.0: big fish out to 35 m (was 20)
                var centre = cam + (Math.Cos(ang) * side + Math.Sin(ang) * Vector3D.Cross(up, side)) * (dMin + _rnd.NextDouble() * (dMax - dMin));
                double camH = (cam - c).Length(); double hMin = ground + 1 + L, hMax = level - 0.5 - L; if (hMax <= hMin) { Probe.Count("fish_world.fill.skip.water_too_shallow_for_size"); continue; }
                centre = c + Vector3D.Normalize(centre - c) * Math.Max(hMin, Math.Min(hMax, camH + (_rnd.NextDouble() - 0.5) * Math.Min(20, 2 * dMax)));   // v0.22.0: spread up to +-10 m (was +-3)
                var heading = Vector3D.Normalize(Vector3D.Cross(up, side) * Math.Cos(ang + 1) + side * Math.Sin(ang + 1));
                Probe.Count("fish_world.fill.groups");
                for (int i = 0; i < group && _vis.Count < max; i++)
                {
                    var e = new MyEntity();
                    try { e.Init(null, model, null, null, null); }
                    catch (Exception ex) { Probe.Error("fish_world.fill.entity_init " + Path.GetFileName(model), ex); break; }
                    e.Save = false; e.SyncFlag = false; e.Flags &= ~VRage.ModAPI.EntityFlags.Sync;
                    Probe.Count("fish_world.fill.fish_added");
                    var f = new Vis { E = e, Row = row, Pose = FishTest.Pose(row), L = L, Scale = scale, P = centre + new Vector3D(_rnd.NextDouble() - 0.5, _rnd.NextDouble() - 0.5, _rnd.NextDouble() - 0.5) * L * 4, V = heading * L };
                    MyEntities.Add(e); e.Render.EnableColorMaskHsv = true; e.Render.ColorMaskHsv = new Vector3((float)_rnd.NextDouble(), (float)((_rnd.NextDouble() - 0.5) * 0.3), 0);
                    _vis.Add(f);
                }
            }
            Visible = _vis.Count; Species = _vis.Select(v => v.Row).Distinct().Count();
        }
        const double FillBudgetMs = 2;   // GAME CHOICE: most game-thread time a fill may take in one frame (v0.23.1)
        const double ShowR = 40;   // GAME CHOICE: wild fish are placed and kept within 40 m of the camera (the expectation circle)

        static void MoveVisible(double dt)
        {
            if (_vis.Count == 0) return;
            var mt = System.Diagnostics.Stopwatch.StartNew(); try { MoveAll(dt); } finally { MoveMs = MoveMs * 0.98 + mt.Elapsed.TotalMilliseconds * 0.02; }
        }
        static void MoveAll(double dt)
        {
            var cam = MySector.MainCamera; if (cam == null) return;
            var planet = MyGamePruningStructure.GetClosestPlanet(cam.Position); if (planet == null) return;
            var c = planet.PositionComp.GetPosition();
            foreach (var f in _vis)
            {
                if (f.E == null || f.E.Closed) { Probe.Count("fish_world.move.closed_entity"); continue; }
                var up = Vector3D.Normalize(f.P - c); f.T += dt;
                // wander: a slow turn now and then, then hold depth near where the fish started (no floor test per frame: cheap)
                if (f.T > 3 + _rnd.NextDouble() * 4) { f.T = 0; var turn = Vector3D.Cross(up, f.V); f.V = Vector3D.Normalize(f.V + turn * (_rnd.NextDouble() - 0.5) * 0.8) * f.L; }
                f.V -= up * Vector3D.Dot(f.V, up) * 0.5 * dt;                       // swim level
                f.P += f.V * dt;
                var fwd = Vector3D.Normalize(f.V);
                if (Math.Abs(Vector3D.Dot(fwd, up)) > 0.98) continue;
                int pose = f.Pose; Vector3D mf = fwd, mu = up;
                if (pose == 1) mu = Vector3D.Cross(up, fwd); else if (pose == -1) mu = Vector3D.Cross(fwd, up); else if (pose == 2) { mf = up; mu = -fwd; }
                f.E.WorldMatrix = MatrixD.CreateScale(f.Scale) * MatrixD.CreateWorld(f.P, mf, mu);
            }
        }

        /// <summary>Species and length of a shown wild fish (for /seabed fish find).</summary>
        internal static string Label(MyEntity e)
        {
            var f = _vis.FirstOrDefault(v => v.E == e); if (f == null || Eco == null) return null;
            var s = Eco.Get(f.Row); string cn = FishTest.CommonName(f.Row);
            return s.Name + (string.IsNullOrEmpty(cn) ? "" : " (" + cn + ")") + ", " + (f.L * 100).ToString("0.0") + " cm long";
        }
        internal static IEnumerable<MyEntity> Entities() { return _vis.Where(f => f.E != null && !f.E.Closed).Select(f => f.E).ToList(); }
        static void Close(Vis f) { try { if (f.E != null && !f.E.Closed) f.E.Close(); } catch { } }
        internal static void ClearVisible() { foreach (var f in _vis) Close(f); _vis.Clear(); Visible = 0; }


        /// <summary>Probe gauge: the whole fish world in one line.</summary>
        internal static string State()
        {
            int cells, grids, done; string scan; lock (_lock) { cells = _cells.Count; grids = _grids.Count; done = _grids.Values.Count(g => g.Done); scan = string.Join(", ", _grids.Values.Where(g => !g.Done).Select(g => g.Name + " " + (100.0 * g.ScanJ / Math.Max(1, g.Rows)).ToString("0") + " %")); }
            double target = MySession.Static != null ? MySession.Static.ElapsedGameTime.TotalSeconds * Plugin.Settings.FishTimeBoost / 86400.0 : double.NaN;
            return "world " + (_world == null ? "none" : Path.GetFileName(_world.TrimEnd('\\', '/'))) + "; store " + StoreNote + "; " + cells + " cells on " + grids + " planet grids (" + done + " scanned" + (scan.Length > 0 ? "; scanning " + scan : "") + "); "
                + "clock " + (Web == null ? "-" : (Web.SimDays / 365).ToString("0.000") + " fish years") + " (game target " + (target / 365).ToString("0.000") + "); passes " + Ticks + ", last " + LastPassMs.ToString("0.0") + " ms, furthest cell " + LastPassDays.ToString("0.0") + " days behind; "
                + "saves to the world folder " + Copies + " (" + CopiesSkipped + " waited); note: " + Note;
        }

        /// <summary>/seabed fish eco: the cell you are in, the grid, the store.</summary>
        internal static string Report()
        {
            if (!Plugin.Settings.FishEco) return "fish ecosystem is off (fish.eco)";
            Load(); int cells; string grids; lock (_lock) { cells = _cells.Count; grids = string.Join(", ", _grids.Values.Select(g => g.Name + (g.Done ? " " : " scanning " + (100.0 * g.ScanJ / g.Rows).ToString("0") + " % ") + "(" + g.Water + " new water cells)")); }
            string tail = "; year " + (Web.SimDays / 365).ToString("0.00") + " (x" + Plugin.Settings.FishTimeBoost + "); " + cells + " cells on " + grids + "; worker pass " + LastPassMs.ToString("0.0") + " ms, furthest cell " + LastPassDays.ToString("0.0") + " days behind; store: " + StoreNote + "; saved " + Copies + " times to the world folder (" + CopiesSkipped + " waited for a game save)";
            var p = _here; if (p == null) return "fish world: " + _hereWhy + tail;
            var t = p.T; Func<int, bool> prod = i => t.Kind[i] == 1;
            double pr = Enumerable.Range(0, t.N).Where(prod).Sum(i => (double)p.B[i]), pr0 = Enumerable.Range(0, t.N).Where(prod).Sum(i => t.Bt[i] * p.W[i]);
            var top = t.PoolOfSpecies.Select(kv => new { n = Eco.Get(kv.Key).Name, b = (double)p.B[kv.Value] }).Where(x => x.b > 0).OrderByDescending(x => x.b).Take(5).ToList();
            return "fish world: cell " + p.J + "," + p.I + ": " + p.Hab + " (" + t.Name + "), " + p.Depth.ToString("0") + " m, " + p.TempC.ToString("0.0") + " C; plants and algae " + pr.ToString("0") + " g/m2 (" + (pr / Math.Max(1e-9, pr0) * 100).ToString("0") + " % of base), nutrients " + (p.Nut / t.N0 * 100).ToString("0") + " %; our fish: " + string.Join(", ", top.Select(x => x.n + " " + x.b.ToString("0.00") + " g/m2")) + "; " + Visible + " shown" + tail;
        }
    }
}
