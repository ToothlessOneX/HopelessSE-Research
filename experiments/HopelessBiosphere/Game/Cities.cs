// Cities (v0.68.0, 2026-11-04): CITIES THAT PLACE THEMSELVES, like Minecraft's villages. Owner, 2026-11-04: "work this into auto placement
// for earthlike in areas where it would make sense like when we place cities in Minecraft. Make them vary in size and unique seeds for
// each". Where, how many, how big: Core/Settlement/CitySites.cs (US places per land area, Zipf sizes, Kummu freshwater bands).
// HOW (game thread, a time budget a frame; plans on a worker):
//   1. LOOK: every 2 s, the CitySites cells round the player (3 x 3 on the player's cube face) that the ledger does not know are queued.
//   2. CHOOSE: per cell, the flat plan (worker) gives the footprint; each of the 24 candidates is measured on the real ground (at most
//      EvalMsPerFrame a frame): permanent ice (no biome) out; an 8 x 8 sample of the footprint: dry (no sea, no lake), ground range;
//      fresh water: the nearest lake ring (0.5-14 km, 8 directions). CitySites.Pick takes one, or the cell has no city.
//   3. SPAWN: within SpawnM of a site, if no other grid stands there: the ground of the plan's box is asked (budget), the plan made on
//      the worker, and Station spawns it one grid a frame, owned by nobody (GAME CHOICE: a found town, not the player's).
//   4. RESIDENTS: within PeopleM of a spawned city its plan is made again (same seed, same ground: the same city) and Game/People.cs
//      runs its people; beyond PeopleOffM they stop.
// THE LEDGER: HopelessBiosphere_cities.txt in the world folder (written when it changes, never while the game saves): each known cell,
// its state (site / none / blocked / spawned), seed, size, frame and grids. A city is built once; a cell is judged once.
// Limits: cells of the player's cube face only (as Game/Wild.cs); a lake test needs Hopeless Water (without it: freshwater unknown,
// the flattest dry candidate is taken). Probes: cities.*. /bio cities | gps.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HopelessBiosphere.Core;
using HopelessBiosphere.Settlement;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game.Entity;
using VRageMath;

namespace HopelessBiosphere
{
    static class CityLayer
    {
        internal const double SpawnM = 4000, PeopleM = 2500, PeopleOffM = 4000;   // GAME CHOICE: built before it is close; people within walking range
        const double EvalMsPerFrame = 2.0, GroundMsPerFrame = 2.0, C = CityGen.Cell;
        static readonly double[] RingKm = { 0.5, 1, 2, 3, 5, 7, 10, 14 };
        internal sealed class Rec
        {
            public string Key, State = "site", Why = ""; public int Face, U, V, Seed, Size; public double Heading, WaterKm = double.NaN, RangeM = double.NaN;
            public Vector3D Dir; public List<long> Grids = new List<long>(); public Vector3D Base, Right, Up, Back;
        }
        static readonly Dictionary<string, Rec> _recs = new Dictionary<string, Rec>(); static string _world; static bool _dirty; static long _worldId;
        static MyPlanet _planet; static int _tick; static string _note = "not started";

        // the one job in hand (one cell measured, or one city's ground asked, at a time)
        sealed class Job
        {
            public string Kind; public Rec R; public CitySites.Site S; public Task<CityGen> Flat, Real; public int I, A, B; public CitySites.Eval[] Ev;
            public double LenM, DepM, MidX, MidZ, Lo, Hi; public bool Wet; public Vector3D Centre, Look, Right, Back, Up, Base;
            public List<long> Todo; public Dictionary<long, double> Ground; public int TodoI;
        }
        static Job _job; static readonly Queue<string> _wanted = new Queue<string>();
        static CityGen _peoplePlan; static string _peopleKey; static Dictionary<long, double> _peopleGround;

        internal static void Init() { Probe.Gauge("cities.status", Status); }

        internal static string Status()
        {
            var me = Me(); var near = _recs.Values.Where(r => r.State != "none").OrderBy(r => Dist(r, me)).Take(5).ToList();
            return "cities: " + _note + "; known cells " + _recs.Count + " (" + string.Join(", ", _recs.Values.GroupBy(r => r.State).Select(g => g.Key + " " + g.Count())) + ")"
                + (near.Count > 0 ? "; nearest: " + string.Join("; ", near.Select(r => r.State + " " + r.Size + " buildings, seed " + r.Seed + ", " + (Dist(r, me) / 1000).ToString("F1") + " km" + (double.IsNaN(r.WaterKm) ? "" : ", water " + r.WaterKm.ToString("F1") + " km"))) : "");
        }
        static Vector3D Me() { var ch = MySession.Static != null ? MySession.Static.LocalCharacter : null; return ch != null ? ch.PositionComp.GetPosition() : MySector.MainCamera != null ? MySector.MainCamera.Position : Vector3D.Zero; }
        static double Dist(Rec r, Vector3D me) { if (_planet == null) return double.MaxValue; var pc = _planet.PositionComp.GetPosition(); return (pc + r.Dir * (me - pc).Length() - me).Length(); }

        internal static string Gps()
        {
            int n = 0; if (_planet == null) return "no planet yet";
            foreach (var r in _recs.Values.Where(x => x.State == "site" || x.State == "spawned"))
            {
                var p = Crowd.GroundAt(_planet, _planet.PositionComp.GetPosition() + r.Dir * _planet.AverageRadius);
                try { MyAPIGateway.Session.GPS.AddLocalGps(MyAPIGateway.Session.GPS.Create("City " + r.Seed + " (" + r.Size + " buildings, " + r.State + ")", "Hopeless auto city", p, true, true)); n++; } catch (Exception e) { Probe.Error("cities.gps", e); }
            }
            return n + " city GPS markers added (sites not yet built are built when you come within " + (SpawnM / 1000) + " km)";
        }

        // ---------------------------------------------------------------- per frame
        internal static void Tick()
        {
            if (MySession.Static == null || !MySession.Static.Ready) { if (_world != null) { Save(); _recs.Clear(); _world = null; _job = null; _wanted.Clear(); _peoplePlan = null; _peopleKey = null; } return; }
            var sw = Stopwatch.StartNew();
            try
            {
                if (_world != MySession.Static.CurrentPath) Load();
                if (++_tick % 120 == 0) Look();
                Work();
                if (_tick % 60 == 0) { People(); if (_dirty) Save(); }
            }
            catch (Exception e) { Probe.Error("cities.tick", e); _job = null; _note = "fault: " + e.Message; }
            Probe.Time("cities.frame_ms", sw.Elapsed.TotalMilliseconds);
        }

        static void Look()
        {
            if (!Plugin.Settings.CitiesAuto) { _note = "off (cities.auto = 0)"; return; }
            var me = Me(); var planet = MyGamePruningStructure.GetClosestPlanet(me); if (planet == null) { _note = "no planet"; return; }
            if (planet != _planet) { _planet = planet; _wanted.Clear(); _job = null; _worldId = planet.EntityId; }
            var pc = planet.PositionComp.GetPosition(); var rel = me - pc; double R = rel.Length(); if (R > planet.MaximumRadius + 5000) { _note = "too high over the ground"; return; }
            var d = rel / R; var mine = WildCells.Of(d.X, d.Y, d.Z, planet.AverageRadius, CitySites.CellM);
            for (int du = -1; du <= 1; du++) for (int dv = -1; dv <= 1; dv++)
            {
                string key = mine.Face + ":" + (mine.U + du) + ":" + (mine.V + dv);
                if (_recs.ContainsKey(key) || _wanted.Contains(key) || (_job != null && _job.R != null && _job.R.Key == key)) continue; _wanted.Enqueue(key);
            }
            // a site near enough: build it (one at a time; Station spawns one city at a time)
            if (_job == null && !Station.CityBusy)
            {
                var near = _recs.Values.Where(r => r.State == "site" && Dist(r, me) < SpawnM).OrderBy(r => Dist(r, me)).FirstOrDefault();
                if (near != null) StartBuild(near, true);
            }
            _note = _job != null ? _job.Kind + " " + (_job.R != null ? _job.R.Key : _job.S != null ? _job.S.Key : "") : _wanted.Count > 0 ? _wanted.Count + " cells to judge" : "idle";
            Probe.Set("cities.state", _note);
        }

        static void Work()
        {
            if (_job == null)
            {
                if (_wanted.Count == 0 || _planet == null) return;
                var key = _wanted.Dequeue(); var f = key.Split(':'); var site = CitySites.For(int.Parse(f[0]), int.Parse(f[1]), int.Parse(f[2]), _worldId);
                var rec = new Rec { Key = key, Face = site.Face, U = site.U, V = site.V, Seed = site.Seed, Size = site.Size, Heading = site.Heading };
                _job = new Job { Kind = "judging", R = rec, S = site, Ev = new CitySites.Eval[CitySites.Candidates] };
                int sd = site.Seed, sz = site.Size; _job.Flat = Task.Run(() => CityGen.Make(sd, sz, (x, z) => 0.0));
                return;
            }
            var j = _job; var sw = Stopwatch.StartNew();
            if (j.Kind == "judging") Judge(j, sw);
            else if (j.Kind == "asking ground" || j.Kind == "asking ground for people") AskGround(j, sw);
        }

        // ---------------------------------------------------------------- 2. judging a cell
        static void Judge(Job j, Stopwatch sw)
        {
            if (!j.Flat.IsCompleted) return;
            if (j.Flat.IsFaulted) { Probe.Error("cities.flat_plan", j.Flat.Exception); Finish(j.R, "none", "plan failed"); _job = null; return; }
            if (j.LenM == 0) { var fl = j.Flat.Result; j.LenM = (fl.X1 - fl.X0) * C; j.DepM = (fl.Z1 - fl.Z0) * C; j.MidX = (fl.X0 + fl.X1) / 2.0; j.MidZ = (fl.Z0 + fl.Z1) / 2.0; j.A = -1; }
            var planet = _planet; var pc = planet.PositionComp.GetPosition(); double R = planet.AverageRadius; var v = View(planet);
            while (j.I < CitySites.Candidates && sw.Elapsed.TotalMilliseconds < EvalMsPerFrame)
            {
                if (j.A < 0)
                {   // a new candidate: centre, frame, biome
                    double dx, dy, dz; WildCells.Dir(j.S.Face, j.S.CandU[j.I], j.S.CandV[j.I], R, out dx, out dy, out dz);
                    j.Up = new Vector3D(dx, dy, dz); j.Centre = Crowd.GroundAt(planet, pc + j.Up * R); Frame(j.Up, j.S.Heading, out j.Look, out j.Right, out j.Back);
                    j.Lo = double.MaxValue; j.Hi = double.MinValue; j.Wet = false; j.A = 0; j.B = 0;
                    if (v != null && v.Land != null)
                    {
                        var l = v.Land; double gr = (j.Centre - pc).Length(), surfM = (gr - l.Shift) / l.K - l.R;
                        int b = LandCover.BiomeAt(l.G, j.Centre.X - pc.X, j.Centre.Y - pc.Y, j.Centre.Z - pc.Z, surfM);
                        if (b < 0 || b >= 10) { j.Ev[j.I] = new CitySites.Eval { Ok = false, Why = "ice" }; Next(j); continue; }
                    }
                }
                if (j.A < 8)
                {   // the footprint, one row of 8 at a time
                    for (int b = 0; b < 8 && !j.Wet; b++)
                    {
                        var s2 = Crowd.GroundAt(planet, j.Centre + j.Right * ((j.A / 7.0 - 0.5) * j.LenM) + j.Back * ((b / 7.0 - 0.5) * j.DepM) + j.Up * 300);
                        if (Crowd.IsUnderWater(planet, s2)) j.Wet = true; double h = (s2 - pc).Length(); j.Lo = Math.Min(j.Lo, h); j.Hi = Math.Max(j.Hi, h);
                    }
                    j.A++; if (j.Wet) { j.Ev[j.I] = new CitySites.Eval { Ok = false, Why = "water" }; Next(j); } continue;
                }
                // fresh water: the nearest ring (km) with a lake cell in any of 8 directions
                double wk = double.NaN;
                if (v != null && v.LakeAt != null && v.LakeLevel != null)
                {
                    wk = 15; for (int ri = 0; ri < RingKm.Length && wk > 14; ri++) for (int k = 0; k < 8; k++)
                    {
                        double a = k * Math.PI / 4; var p = Crowd.GroundAt(planet, j.Centre + (j.Look * Math.Cos(a) + j.Right * Math.Sin(a)) * (RingKm[ri] * 1000) + j.Up * 300);
                        if (Lake(v, planet, p)) { wk = RingKm[ri]; break; }
                    }
                }
                else wk = CitySites.BandOf(0) == j.S.Band ? 0 : j.S.Band == 1 ? 5 : 12;   // no Water: the site's own band (freshwater unknown)
                j.Ev[j.I] = new CitySites.Eval { Ok = true, WaterKm = wk, RangeM = j.Hi - j.Lo }; Next(j);
            }
            Probe.Time("cities.judge_ms", sw.Elapsed.TotalMilliseconds);
            if (j.I < CitySites.Candidates) return;
            int pick = CitySites.Pick(j.S, j.Ev); var r = j.R;
            if (pick < 0)
            {
                string why = string.Join(", ", j.Ev.GroupBy(e => e.Ok ? (e.RangeM > CitySites.MaxRangeM ? "steep" : "ok") : e.Why ?? "?").Select(g => g.Key + " " + g.Count()));
                Finish(r, "none", why);
            }
            else
            {
                double dx, dy, dz; WildCells.Dir(j.S.Face, j.S.CandU[pick], j.S.CandV[pick], R, out dx, out dy, out dz);
                r.Dir = new Vector3D(dx, dy, dz); r.WaterKm = j.Ev[pick].WaterKm; r.RangeM = j.Ev[pick].RangeM; Finish(r, "site", "candidate " + pick);
            }
            _job = null;
        }
        static void Next(Job j) { j.I++; j.A = -1; }
        static void Finish(Rec r, string state, string why)
        {
            r.State = state; r.Why = why; _recs[r.Key] = r; _dirty = true; Probe.Count("cities.judged." + state);
            Plugin.Log("cities: cell " + r.Key + " -> " + state + " (" + why + ")" + (state == "site" ? ": " + r.Size + " buildings, seed " + r.Seed + ", fresh water " + r.WaterKm.ToString("F1") + " km, ground range " + r.RangeM.ToString("F1") + " m" : ""));
        }
        static bool Lake(WaterView v, MyPlanet planet, Vector3D p)
        {
            var rel = p - planet.PositionComp.GetPosition(); double gr = rel.Length(); int L = v.LakeAt(rel / gr);
            return L >= 0 && L < v.LakeLevel.Length && gr < v.LakeLevel[L];
        }
        static WaterView View(MyPlanet p) { foreach (var x in WaterLink.Views) if (x.Provider == p.Provider.Material) return x; return null; }
        /// <summary>The city's axes on the ground at 'up': look = a fixed tangent turned by the heading (the same each session).</summary>
        static void Frame(Vector3D up, double heading, out Vector3D look, out Vector3D right, out Vector3D back)
        {
            var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(up)); var e2 = Vector3D.Cross(up, e1);
            look = Vector3D.Normalize(e1 * Math.Cos(heading) + e2 * Math.Sin(heading)); right = Vector3D.Cross(look, up); back = -look;
        }

        // ---------------------------------------------------------------- 3. building a site (and 4. its plan again for the people)
        static void StartBuild(Rec r, bool spawn)
        {
            var planet = _planet; var pc = planet.PositionComp.GetPosition(); var up = r.Dir;
            var j = new Job { Kind = spawn ? "asking ground" : "asking ground for people", R = r };
            if (spawn)
            {   // nothing of anyone else's may stand there
                var centre = Crowd.GroundAt(planet, pc + up * planet.AverageRadius); var sph = new BoundingSphereD(centre, 400);
                foreach (var e in MyEntities.GetTopMostEntitiesInSphere(ref sph))
                    if (e is MyCubeGrid && !r.Grids.Contains(e.EntityId)) { Finish(r, "blocked", "a grid stands there: " + ((MyCubeGrid)e).DisplayName); return; }
            }
            int sd = r.Seed, sz = r.Size; j.Flat = Task.Run(() => CityGen.Make(sd, sz, (x, z) => 0.0)); _job = j;
        }

        static void AskGround(Job j, Stopwatch sw)
        {
            var r = j.R; var planet = _planet; var pc = planet.PositionComp.GetPosition();
            if (j.Todo == null)
            {
                if (!j.Flat.IsCompleted) return; if (j.Flat.IsFaulted) { Probe.Error("cities.flat_plan", j.Flat.Exception); _job = null; return; }
                var fl = j.Flat.Result; double midX = (fl.X0 + fl.X1) / 2.0, midZ = (fl.Z0 + fl.Z1) / 2.0;
                Vector3D look, right, back; Frame(r.Dir, r.Heading, out look, out right, out back);
                var centre = Crowd.GroundAt(planet, pc + r.Dir * planet.AverageRadius);
                j.Right = right; j.Back = back; j.Up = r.Dir; j.Base = Crowd.GroundAt(planet, centre - right * (midX * C) - back * (midZ * C) + r.Dir * 300);
                j.Todo = new List<long>(); j.Ground = new Dictionary<long, double>();
                for (int x = fl.X0 - 8; x <= fl.X1 + 8; x++) for (int z = fl.Z0 - 8; z <= fl.Z1 + 8; z++) j.Todo.Add(((long)x << 32) ^ (uint)z);
            }
            if (j.Real == null)
            {
                while (j.TodoI < j.Todo.Count && sw.Elapsed.TotalMilliseconds < GroundMsPerFrame)
                {
                    long k = j.Todo[j.TodoI++]; int x = (int)(k >> 32), z = (int)(k & 0xffffffff);
                    var at = j.Base + j.Right * (x * C) + j.Back * (z * C) + j.Up * 400; var s2 = planet.GetClosestSurfacePointGlobal(ref at); j.Ground[k] = (s2 - j.Base).Dot(j.Up);
                }
                Probe.Set("cities.ground", j.TodoI + " of " + j.Todo.Count + " cells asked for city " + r.Seed);
                if (j.TodoI < j.Todo.Count) return;
                var g = j.Ground; int sd = r.Seed, sz = r.Size; int miss = 0;
                Func<int, int, double> gf = (x, z) => { double h; if (g.TryGetValue(((long)x << 32) ^ (uint)z, out h)) return h; System.Threading.Interlocked.Increment(ref miss); return 0; };
                j.Real = Task.Run(() => { var c = CityGen.Make(sd, sz, gf); if (miss > 0) Probe.Count("cities.ground_misses", miss); return c; });
                return;
            }
            if (!j.Real.IsCompleted) return;
            _job = null;
            if (j.Real.IsFaulted) { Probe.Error("cities.plan", j.Real.Exception); Finish(r, "none", "plan failed: " + j.Real.Exception.InnerException?.Message); return; }
            var plan = j.Real.Result;
            if (j.Kind == "asking ground for people") { _peoplePlan = plan; _peopleGround = j.Ground; StartPeople(r); return; }
            if (plan.Missing.Count > 0) Plugin.Log("cities: city " + r.Seed + " placed with " + plan.Missing.Count + " items missing: " + string.Join(", ", plan.Missing.Distinct().Take(6)));
            var job = new Station.CityJob { Plan = plan, Planet = planet, Base = j.Base, Right = j.Right, Up = j.Up, Back = j.Back, Ground = j.Ground, Seed = r.Seed, Owner = 0, Name = "Hopeless City " + r.Seed };
            r.Base = j.Base; r.Right = j.Right; r.Up = j.Up; r.Back = j.Back;
            job.Done = done =>
            {
                r.Grids.AddRange(done.Grids); Finish(r, "spawned", done.Made + " of " + done.Total + " grids");
                _peoplePlan = done.Plan; _peopleGround = done.Ground; _peopleKey = null;   // the plan in hand: the residents need no second plan
            };
            Station.QueueCity(job);
            Plugin.Log("cities: building city " + r.Seed + " (" + plan.Buildings.Count + " buildings, population " + plan.Population + ") in cell " + r.Key + ": " + plan.Report);
            Probe.Count("cities.built");
        }

        // ---------------------------------------------------------------- 4. residents of the nearest built city
        static void People()
        {
            if (_planet == null) return; var me = Me();
            var near = _recs.Values.Where(r => r.State == "spawned").OrderBy(r => Dist(r, me)).FirstOrDefault();
            if (_peopleKey != null && (near == null || near.Key != _peopleKey || Dist(near, me) > PeopleOffM)) { PeopleLayer.Stop("left city " + _peopleKey); _peopleKey = null; }
            if (near == null || Dist(near, me) > PeopleM || _peopleKey == near.Key || _job != null || Station.CityBusy) return;
            if (_peoplePlan != null && _peoplePlan.Seed == near.Seed && _peopleGround != null) StartPeople(near);
            else StartBuild(near, false);
        }
        static void StartPeople(Rec r)
        {
            var o = r.Base + r.Up * _peoplePlan.OriginUpM;
            PeopleLayer.Start(_peoplePlan, _planet, r.Base, o, r.Right, r.Up, r.Back, _peopleGround, r.Seed); _peopleKey = r.Key; Probe.Count("cities.people_started");
        }

        // ---------------------------------------------------------------- the ledger (world folder)
        static string File_() { return Path.Combine(MySession.Static.CurrentPath, "HopelessBiosphere_cities.txt"); }
        static void Load()
        {
            _recs.Clear(); _world = MySession.Static.CurrentPath; _job = null; _wanted.Clear(); _dirty = false; _peoplePlan = null; _peopleKey = null;
            try
            {
                var f = File_(); if (!File.Exists(f)) { Plugin.Log("cities: no ledger in this world yet (" + f + ")"); return; }
                var I = CultureInfo.InvariantCulture;
                foreach (var line in File.ReadAllLines(f))
                {
                    if (line.StartsWith("#") || line.Trim().Length == 0) continue; var c = line.Split('\t'); if (c.Length < 14) continue;
                    Func<string, Vector3D> v3 = t => { var q = t.Split(','); return q.Length == 3 ? new Vector3D(double.Parse(q[0], I), double.Parse(q[1], I), double.Parse(q[2], I)) : Vector3D.Zero; };
                    var r = new Rec { Key = c[0], State = c[1], Seed = int.Parse(c[2]), Size = int.Parse(c[3]), Heading = double.Parse(c[4], I), Dir = v3(c[5]), WaterKm = double.Parse(c[6], I), RangeM = double.Parse(c[7], I), Why = c[8],
                        Grids = c[9].Length == 0 ? new List<long>() : c[9].Split(',').Select(long.Parse).ToList(), Base = v3(c[10]), Right = v3(c[11]), Up = v3(c[12]), Back = v3(c[13]) };
                    var k = r.Key.Split(':'); r.Face = int.Parse(k[0]); r.U = int.Parse(k[1]); r.V = int.Parse(k[2]); _recs[r.Key] = r;
                }
                Plugin.Log("cities: ledger read, " + _recs.Count + " cells (" + string.Join(", ", _recs.Values.GroupBy(r => r.State).Select(g => g.Key + " " + g.Count())) + ")");
            }
            catch (Exception e) { Probe.Error("cities.load", e); Plugin.Log("cities: ledger unreadable: " + e.Message); }
        }
        static void Save()
        {
            if (_world == null || !_dirty) return;
            try { if (Sandbox.Game.Screens.Helpers.MyAsyncSaving.InProgress) return; } catch { }
            try
            {
                var I = CultureInfo.InvariantCulture; Func<Vector3D, string> v3 = v => v.X.ToString("R", I) + "," + v.Y.ToString("R", I) + "," + v.Z.ToString("R", I);
                var lines = new List<string> { "# HopelessBiosphere auto cities (Game/Cities.cs): key state seed size heading dir waterKm rangeM why grids base right up back" };
                foreach (var r in _recs.Values) lines.Add(string.Join("\t", r.Key, r.State, r.Seed, r.Size, r.Heading.ToString("R", I), v3(r.Dir), r.WaterKm.ToString("R", I), r.RangeM.ToString("R", I), r.Why.Replace("\t", " "), string.Join(",", r.Grids), v3(r.Base), v3(r.Right), v3(r.Up), v3(r.Back)));
                var f = Path.Combine(_world, "HopelessBiosphere_cities.txt"); File.WriteAllLines(f + ".tmp", lines); if (File.Exists(f)) File.Delete(f); File.Move(f + ".tmp", f); _dirty = false; Probe.Count("cities.ledger_writes");
            }
            catch (Exception e) { Probe.Error("cities.save", e); }
        }
    }
}
