// People (v0.67.0, 2026-11-04): THE CITY'S RESIDENTS IN THE GAME. Owner, 2026-11-04: "the npcs stay as gpu renders untill the player is
// in interactible distance and then they switch to a physical body. we will be using GOAP for their action planning".
//   1. GROUND (game thread, a time budget a frame): the walk graph needs the ground of every open cell of the city's box; the cells the
//      city plan did not ask are asked here (MyPlanet.GetClosestSurfacePointGlobal), at most GroundMsPerFrame a frame.
//   2. SIMULATION (a worker thread): Nav.Build, then Residents (GOAP, Core/People) stepped to the city's clock 20 times a second; after
//      each step every resident's pose (Core/People/Poses.cs) goes to a snapshot (three buffers: the game thread reads one while the
//      worker writes another).
//   3. DRAWN (game thread): one render entity per (tile of TileCells^3 cells, clip) with the game's instance buffer, exactly as the
//      animal crowd (Game/Crowd.cs; FishShader's VAT branch: VAT codes 28-51, tools/people_export.py). fp16 instance offsets stay
//      within a tile (<= 26 m: 0.016 m steps).
//   4. BODIES (game thread): within PromoteM of the player, at most BodyMax, a resident becomes our own entity with the same model,
//      VAT and phase (Crowd's swap: no pose jump), and a kinematic capsule while standing or walking; back to drawn beyond DemoteM.
// THE CLOCK: the residents' hour is the sun's hour at the city (MySector.DirectionToSunNormalized: noon = the sun highest; the sun's
// own rotation axis is measured from its motion). It is the game's day/night, not a clock of ours (owner 2026-11-02: one clock). k =
// simulated seconds per real second = 24 h / the sun's day. GAME CHOICE: a walk near the player (NearRealM) is seen at the real
// 1.36 m/s (it takes k times its share of the city's day); far away it keeps the city's clock (seen k times faster: the cadence is
// raised to the shader's limit, 2^3).
// PROBES: people.* (state, residents, ground asks, nav, clock, k, step ms, snapshot age, groups, instances, bodies, acts, faults).
// /bio people | stop.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HopelessBiosphere.People;
using HopelessBiosphere.Settlement;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using VRage.Game.Entity;
using VRage;
using VRageMath;
using VRageMath.PackedVector;
using VRageRender;
using VRageRender.Messages;

namespace HopelessBiosphere
{
    static class PeopleLayer
    {
        internal const double PromoteM = 12, DemoteM = 16; internal const int BodyMax = 8;   // the animals' values (Crowd), GAME CHOICE
        internal const double NearRealM = 150;   // GAME CHOICE: walks within this of the player are seen at the real walking speed
        internal const int TileCells = 10;       // 25 m tiles
        const double GroundMsPerFrame = 2.0, StepHz = 20, C = CityGen.Cell;
        enum State { Off, Ground, Building, Running, Fault }
        static State _state = State.Off; static string _fault = "", _note = "no city";
        static CityGen _city; static MyPlanet _planet; static Vector3D _o, _r, _u, _b, _base;   // _o: centre of grid cell (0,0,0)
        static Dictionary<long, double> _ground; static List<long> _todo; static int _todoI, _asked; static int _seed;
        static Thread _worker; static volatile bool _stop;
        static double _gx(int x, int z) { double h; return _ground.TryGetValue(((long)x << 32) ^ (uint)z, out h) ? h : double.NaN; }

        // ---------------------------------------------------------------- start / stop (game thread)
        /// <summary>Called by Station when a city's grids have all spawned. ground: the heights the plan asked (m above base, along up).</summary>
        internal static void Start(CityGen city, MyPlanet planet, Vector3D basePos, Vector3D origin, Vector3D right, Vector3D up, Vector3D back, Dictionary<long, double> ground, int seed)
        {
            Stop("a new city");
            if (!Plugin.Settings.CrowdOn) { _note = "crowd.on = 0: no people"; return; }
            _city = city; _planet = planet; _base = basePos; _o = origin; _r = right; _u = up; _b = back; _ground = new Dictionary<long, double>(ground); _seed = seed;
            _todo = new List<long>();
            var foot = new HashSet<long>();   // the buildings' footprints (InFoot with no margin), once: not box cells x buildings
            foreach (var b in city.Buildings) for (int x = b.X0 - 1; x <= b.X1 + 1; x++) for (int z = b.Z0 - 1; z <= b.Z1 + 1; z++) if (b.InFoot(x, z, 0)) foot.Add(((long)x << 32) ^ (uint)z);
            for (int x = city.X0; x <= city.X1; x++) for (int z = city.Z0; z <= city.Z1; z++)
            {
                long k = ((long)x << 32) ^ (uint)z; if (_ground.ContainsKey(k) || foot.Contains(k)) continue; _todo.Add(k);
            }
            _todoI = 0; _asked = 0; _state = State.Ground; _note = "asking the ground of " + _todo.Count + " cells";
            Probe.Set("people.state", _note); Plugin.Log("people: city " + seed + " (" + city.Population + " residents): " + _note);
        }

        internal static string Stop(string why)
        {
            _stop = true; var w = _worker; if (w != null) { try { w.Join(2000); } catch { } }
            _worker = null; _stop = false;
            foreach (var g in _groups.Values) RemoveRender(g); _groups.Clear();
            foreach (var kv in _bodies) { try { kv.Value.E.Close(); } catch { } } _bodies.Clear();
            bool was = _state != State.Off; _state = State.Off; _city = null; _snap = _held = null; for (int i = 0; i < 3; i++) _bufs[i] = null;
            _note = "no city (" + why + ")"; Probe.Set("people.state", _note);
            return was ? "people stopped (" + why + ")" : "no people running";
        }

        internal static string Status()
        {
            var s = _snap; return "people: " + _state + " - " + _note + (s != null ? "; clock day " + (int)(s.Clock / 24) + " " + Hm(s.Clock % 24) + ", k " + _k.ToString("F1") + ", " + _bodies.Count + " bodies, " + _groups.Count + " drawn groups" : "") + (_fault.Length > 0 ? "; FAULT " + _fault : "");
        }
        static string Hm(double h) { int m = (int)Math.Round(h * 60) % 1440; return (m / 60).ToString("00") + ":" + (m % 60).ToString("00"); }

        internal static void Init()
        {
            Probe.Gauge("people.status", Status);
        }

        // ---------------------------------------------------------------- per frame (game thread)
        internal static void Tick(double dt)
        {
            if (_state == State.Off || _state == State.Fault) return;
            if (MySession.Static == null || !MySession.Static.Ready) { Stop("session ended"); return; }
            var sw = Stopwatch.StartNew();
            try
            {
                SunClock(dt);
                if (_state == State.Ground) { GroundStep(); return; }
                if (_state == State.Building) return;
                var ch = MySession.Static.LocalCharacter; Vector3D me = ch != null ? ch.PositionComp.GetPosition() : MySector.MainCamera != null ? MySector.MainCamera.Position : Vector3D.Zero;
                var rel = me - _o; _meX = rel.Dot(_r); _meY = rel.Dot(_u); _meZ = rel.Dot(_b);
                Draw(me);
            }
            catch (Exception e) { Fault("tick", e); }
            Probe.Time("people.frame_ms", sw.Elapsed.TotalMilliseconds);
        }

        static void Fault(string where, Exception e) { _fault = where + ": " + e.GetType().Name + ": " + e.Message; _state = State.Fault; Probe.Error("people." + where, e); Plugin.Log("people: FAULT " + _fault + " -- people stopped"); }

        static void GroundStep()
        {
            var sw = Stopwatch.StartNew();
            while (_todoI < _todo.Count && sw.Elapsed.TotalMilliseconds < GroundMsPerFrame)
            {
                long k = _todo[_todoI++]; int x = (int)(k >> 32), z = (int)(k & 0xffffffff);
                var at = _base + _r * (x * C) + _b * (z * C) + _u * 400; var s = _planet.GetClosestSurfacePointGlobal(ref at);
                _ground[k] = (s - _base).Dot(_u); _asked++;
            }
            Probe.Set("people.ground", _asked + " of " + _todo.Count + " cells asked");
            if (_todoI < _todo.Count) return;
            _state = State.Building; _note = "building the walk graph and the residents"; Probe.Set("people.state", _note);
            var city = _city; double up0 = city.OriginUpM; var ground = new Dictionary<long, double>(_ground);
            Func<int, int, double> gM = (x, z) => { double h; return ground.TryGetValue(((long)x << 32) ^ (uint)z, out h) ? h : up0 - CityGen.ClearanceM - C / 2; };
            _stop = false;
            _worker = new Thread(() => Work(city, gM)) { IsBackground = true, Name = "HopelessBiosphere people", Priority = ThreadPriority.BelowNormal };
            _worker.Start();
        }

        // ---------------------------------------------------------------- the sun's hour at the city (game thread)
        static Vector3D _sunPrev; static double _sunPrevT, _now; static Vector3D _axis; static bool _haveAxis;
        static double _days, _lastHour = double.NaN; static double _k = 1; static double _clockTarget = double.NaN, _staticHour = double.NaN;
        static void SunClock(double dt)
        {
            _now += dt; var s = (Vector3D)MySector.DirectionToSunNormalized; var up = _u;
            if (_sunPrevT == 0) { _sunPrev = s; _sunPrevT = _now; }
            else if (_now - _sunPrevT >= 2.0)
            {
                double ang = Math.Acos(Math.Max(-1, Math.Min(1, _sunPrev.Dot(s))));
                if (ang > 1e-5)
                {
                    var ax = Vector3D.Normalize(Vector3D.Cross(_sunPrev, s)); _axis = _haveAxis ? Vector3D.Normalize(_axis * 0.8 + ax * 0.2) : ax; _haveAxis = true;
                    double w = ang / (_now - _sunPrevT); _k = Math.Max(1, w / (2 * Math.PI / 86400));
                }
                else if (!_haveAxis) _k = 1;
                _sunPrev = s; _sunPrevT = _now;
            }
            double hour;
            if (_haveAxis)
            {
                var up2 = up - _axis * up.Dot(_axis); var s2 = s - _axis * s.Dot(_axis);
                if (up2.LengthSquared() < 1e-6 || s2.LengthSquared() < 1e-6) hour = 12; else
                {
                    up2.Normalize(); s2.Normalize(); double H = Math.Atan2(Vector3D.Cross(up2, s2).Dot(_axis), up2.Dot(s2));
                    hour = ((12 + H * 24 / (2 * Math.PI)) % 24 + 24) % 24;
                }
            }
            else
            {   // the sun does not move (sun rotation off): noon if it is up, midnight if not, then the real clock
                if (double.IsNaN(_staticHour)) _staticHour = s.Dot(up) > 0 ? 12 : 0;
                _staticHour = (_staticHour + dt / 3600) % 24; hour = _staticHour;
            }
            if (!double.IsNaN(_lastHour) && _lastHour > 20 && hour < 4) _days++;
            _lastHour = hour; _clockTarget = _days * 24 + hour;
            Probe.Set("people.clock", "day " + _days + " " + Hm(hour) + " (" + (_haveAxis ? "the sun's hour" : "sun not moving: real clock") + "), k " + _k.ToString("F1") + " (24 h of the city in " + (24 / _k).ToString("F2") + " real h)");
        }

        // ---------------------------------------------------------------- the worker
        sealed class Snap { public double Clock, T; public int N; public Pose[] P; public int[] Id; public int Version; public int[] Acts = new int[10]; }
        static readonly Snap[] _bufs = new Snap[3]; static Snap _snap, _held; static readonly object _lk = new object(); static int _version;
        static double _meX = double.NaN, _meY, _meZ;
        static void Work(CityGen city, Func<int, int, double> gM)
        {
            try
            {
                var sw = Stopwatch.StartNew(); var nav = Nav.Build(city, gM); double navMs = sw.Elapsed.TotalMilliseconds;
                var res = new Residents(city, nav, _seed); double resMs = sw.Elapsed.TotalMilliseconds - navMs;
                double up0 = city.OriginUpM; Func<int, int, double> gUp = (x, z) => gM(x, z) - up0;
                Plugin.Log("people: walk graph " + nav.Node.Count + " cells (" + nav.Parts + " parts) in " + navMs.ToString("F0") + " ms; " + res.People.Count + " residents in " + resMs.ToString("F0") + " ms" + (res.Failure.Length > 0 ? "; " + res.Failure : ""));
                Probe.Set("people.nav", nav.Node.Count + " cells, " + nav.Parts + " parts, " + navMs.ToString("F0") + " ms");
                while (double.IsNaN(_clockTarget) && !_stop) Thread.Sleep(50);
                res.Clock = _clockTarget; _note = res.People.Count + " residents"; _state = State.Running; Probe.Set("people.state", "running: " + _note);
                var real = Stopwatch.StartNew(); var step = new Stopwatch();
                while (!_stop)
                {
                    Thread.Sleep((int)(1000 / StepHz));
                    double t = real.Elapsed.TotalSeconds, k = _k;
                    double target = _clockTarget, dh = target - res.Clock;
                    if (dh < -1 || dh > 6) { res.Clock = target; dh = 0; Probe.Count("people.clock_jumps"); }   // a sun reset or a long pause: no catch-up
                    // near the player: the walk at its real speed (1 / k of the city's seconds)
                    double mx = _meX, my = _meY, mz = _meZ;
                    foreach (var p in res.People)
                    {
                        double near = double.IsNaN(mx) ? 1e9 : Math.Sqrt(Sq(p.Pos[0] * C - mx) + Sq(p.Pos[1] * C - my) + Sq(p.Pos[2] * C - mz));
                        p.WalkRate = near < NearRealM ? 1.0 / k : 1.0;
                    }
                    step.Restart();
                    while (dh > 1e-9) { double d = Math.Min(dh, 1.0 / 60); res.Step(d); dh -= d; }
                    double stepMs = step.Elapsed.TotalMilliseconds;
                    // the snapshot: a buffer neither shown nor held by the game thread
                    Snap sn; lock (_lk) { sn = _bufs.FirstOrDefault(b => b != null && b != _snap && b != _held); if (sn == null) { for (int i = 0; i < 3; i++) if (_bufs[i] == null) { sn = _bufs[i] = new Snap(); break; } } }
                    if (sn == null) continue;
                    int n = res.People.Count; if (sn.P == null || sn.P.Length != n) { sn.P = new Pose[n]; sn.Id = new int[n]; }
                    Array.Clear(sn.Acts, 0, sn.Acts.Length);
                    for (int i = 0; i < n; i++) { var p = res.People[i]; sn.P[i] = Poses.Of(res, p, gUp); sn.Id[i] = p.Id; sn.Acts[(int)p.Doing]++; }
                    sn.N = n; sn.Clock = res.Clock; sn.T = t; sn.Version = ++_version;
                    lock (_lk) _snap = sn;
                    Probe.Time("people.step_ms", stepMs);
                    if (res.Failure.Length > 0) Probe.Set("people.failure", res.Failure);
                }
            }
            catch (Exception e) { Fault("worker", e); }
        }
        static double Sq(double v) { return v * v; }

        // ---------------------------------------------------------------- drawing (game thread)
        sealed class Group
        {
            public uint RenderId = uint.MaxValue, BufferId = uint.MaxValue; public int Clip, Cap; public Vector3D Centre; public MyInstanceData[][] Arr = new MyInstanceData[4][]; public int RingI;
            public readonly List<int> Members = new List<int>(); public bool Walkers; public bool Dirty = true;
        }
        static readonly Dictionary<long, Group> _groups = new Dictionary<long, Group>();
        sealed class Body { public MyEntity E; public int Clip; public bool Capsule; }
        static readonly Dictionary<int, Body> _bodies = new Dictionary<int, Body>();
        static int _shownVersion = -1; static int _saidBody;

        static float PhaseOf(int id) { uint h = (uint)id * 2654435761u; return (h >> 8) / 16777216f; }
        static float RateOf(Pose p, double k, bool near)
        {
            if (p.Clip != Poses.Walk) return 0f;
            double r = Math.Log(p.Speed / Poses.ClipWalkMs * (near ? 1 : k)) / Math.Log(2); return (float)Math.Max(-3, Math.Min(3, r));
        }

        static void Draw(Vector3D me)
        {
            Snap s; lock (_lk) { s = _snap; _held = s; }
            if (s == null) return;
            double k = _k; var up = (Vector3)_u;
            bool fresh = s.Version != _shownVersion;
            if (fresh)
            {
                _shownVersion = s.Version; _snapSeenAt = _now;
                foreach (var g in _groups.Values) { g.Members.Clear(); g.Walkers = false; }
                for (int i = 0; i < s.N; i++)
                {
                    var p = s.P[i]; int tx = (int)Math.Floor(p.X / (TileCells * C)), ty = (int)Math.Floor(p.Y / (TileCells * C)), tz = (int)Math.Floor(p.Z / (TileCells * C));
                    long key = (((long)(tx & 0xffff)) << 40) | (((long)(ty & 0xffff)) << 24) | (((long)(tz & 0xffff)) << 8) | p.Clip;
                    Group g; if (!_groups.TryGetValue(key, out g)) { g = new Group { Clip = p.Clip, Centre = W((tx + 0.5) * TileCells * C, (ty + 0.5) * TileCells * C, (tz + 0.5) * TileCells * C) }; _groups[key] = g; }
                    g.Members.Add(i); if (p.Moving) g.Walkers = true; g.Dirty = true;
                }
                int[] acts = s.Acts; Probe.Set("people.acts", string.Join(", ", Enum.GetNames(typeof(Act)).Select((nm, j) => nm.ToLowerInvariant() + " " + acts[j]).Where(x => !x.EndsWith(" 0"))));
                Probe.Set("people.snapshot", "clock day " + (int)(s.Clock / 24) + " " + Hm(s.Clock % 24) + ", " + s.N + " poses");
            }
            double age = Math.Min(0.15, _now - _snapSeenAt);
            int nb = _bodies.Count; long bv = _bodyVersion; Bodies(s, me, k, age); if (_bodyVersion != bv) foreach (var g in _groups.Values) g.Dirty = true;
            int inst = 0, sent = 0;
            foreach (var g in _groups.Values)
            {
                if (!g.Dirty && !g.Walkers) continue;
                if (g.Members.Count == 0) { if (g.RenderId != uint.MaxValue) { RemoveRender(g); } g.Dirty = false; continue; }
                Send(g, s, k, age, up); g.Dirty = false; sent++; inst += g.Members.Count;
            }
            Probe.Set("people.drawn", _groups.Count(g => g.Value.RenderId != uint.MaxValue) + " groups; " + sent + " sent this frame (" + inst + " instances)");
        }
        static double _snapSeenAt; static long _bodyVersion;

        static Vector3D W(double x, double y, double z) { return _o + _r * x + _u * y + _b * z; }
        static Vector3D PosOf(Pose p, double age, double k, bool near) { double v = p.Moving ? p.Speed * (near ? 1 : k) * age : 0; return W(p.X + p.Fx * v, p.Y, p.Z + p.Fz * v); }
        static bool Near(Pose p) { double mx = _meX; return !double.IsNaN(mx) && Math.Sqrt(Sq(p.X - mx) + Sq(p.Y - _meY) + Sq(p.Z - _meZ)) < NearRealM; }
        static Vector3 Fwd(Pose p) { return (Vector3)(_r * p.Fx + _b * p.Fz); }

        static void Send(Group g, Snap s, double k, double age, Vector3 up)
        {
            int n = g.Members.Count;
            if (n > g.Cap)
            {   // grow (the render side keeps its count): a new entity and buffer
                RemoveRender(g); int cap = 8; while (cap < n) cap *= 2; g.Cap = cap; for (int i = 0; i < 4; i++) g.Arr[i] = new MyInstanceData[cap];
            }
            var arr = g.Arr[g.RingI]; g.RingI = (g.RingI + 1) % 4; var box = BoundingBox.CreateInvalid();
            for (int j = 0; j < g.Cap; j++)
            {
                if (j >= n) { arr[j] = new MyInstanceData(new Matrix()); continue; }
                int i = g.Members[j]; var p = s.P[i]; bool near = Near(p);
                var local = (Vector3)(PosOf(p, age, k, near) - g.Centre);
                var m = _bodies.ContainsKey(s.Id[i]) ? new Matrix() : Matrix.CreateWorld(local, Fwd(p), up);
                arr[j] = new MyInstanceData(m); arr[j].ColorMaskHSV = new HalfVector4(PhaseOf(s.Id[i]), RateOf(p, k, near), 0, 0); box.Include(local);
            }
            box.Inflate(2.5f);
            if (g.RenderId == uint.MaxValue)
            {
                string model = Crowd.Kind.ModelOf(Poses.ClipName[g.Clip]);
                g.RenderId = MyRenderProxy.CreateRenderEntity("HS people " + Poses.ClipName[g.Clip], model, MatrixD.CreateTranslation(g.Centre),
                    VRageRender.Import.MyMeshDrawTechnique.MESH, RenderFlags.CastShadows | RenderFlags.Visible | RenderFlags.ForceOldPipeline, CullingOptions.Default,
                    Color.White, Vector3.Zero, 0f, 100000f, 0, 1f, true, false);
                g.BufferId = MyRenderProxy.CreateRenderInstanceBuffer("HS people IB", MyRenderInstanceBufferType.Generic, uint.MaxValue);
                MyRenderProxy.UpdateRenderInstanceBufferRange(g.BufferId, arr, 0, false);
                MyRenderProxy.SetInstanceBuffer(g.RenderId, g.BufferId, 0, g.Cap, box, null);
                Probe.Count("people.render_entities_made");
            }
            else MyRenderProxy.UpdateRenderInstanceBufferRange(g.BufferId, arr, 0, false);
            MyRenderProxy.UpdateRenderObject(g.RenderId, MatrixD.CreateTranslation(g.Centre), box, -1, null);
        }

        static void RemoveRender(Group g)
        {
            try
            {
                if (g.RenderId != uint.MaxValue) MyRenderProxy.RemoveRenderObject(g.RenderId, MyRenderProxy.ObjectType.Entity, false);
                if (g.BufferId != uint.MaxValue) MyRenderProxy.RemoveRenderObject(g.BufferId, MyRenderProxy.ObjectType.InstanceBuffer, false);
            }
            catch (Exception e) { Probe.Error("people.remove", e); }
            g.RenderId = uint.MaxValue; g.BufferId = uint.MaxValue; g.Cap = 0;
        }

        // ---------------------------------------------------------------- bodies (game thread)
        static readonly List<KeyValuePair<double, int>> _near = new List<KeyValuePair<double, int>>();
        static void Bodies(Snap s, Vector3D me, double k, double age)
        {
            _near.Clear(); var up = (Vector3)_u;
            for (int i = 0; i < s.N; i++)
            {
                var p = s.P[i]; double d = (PosOf(p, age, k, true) - me).Length();
                if (d < (_bodies.ContainsKey(s.Id[i]) ? DemoteM : PromoteM)) _near.Add(new KeyValuePair<double, int>(d, i));
            }
            _near.Sort((a, b) => a.Key.CompareTo(b.Key));
            var keep = new HashSet<int>();
            for (int j = 0; j < _near.Count && j < BodyMax; j++)
            {
                int i = _near[j].Value, id = s.Id[i]; var p = s.P[i]; keep.Add(id); Body b;
                if (_bodies.TryGetValue(id, out b) && b.Clip != p.Clip) { Close(id, "clip change"); b = null; }
                if (b == null && !_bodies.ContainsKey(id)) { b = Make(p, id, _near[j].Key); if (b == null) continue; _bodies[id] = b; }
                b = _bodies[id];
                b.E.WorldMatrix = MatrixD.CreateWorld(PosOf(p, age, k, Near(p)), Fwd(p), up);
                b.E.Render.ColorMaskHsv = new Vector3(PhaseOf(id), RateOf(p, k, Near(p)), 0);
            }
            foreach (var id in _bodies.Keys.Where(x => !keep.Contains(x)).ToList()) Close(id, "far");
            Probe.Set("people.bodies", _bodies.Count + " of at most " + BodyMax + " (within " + PromoteM + " m, back beyond " + DemoteM + " m)");
        }

        static Body Make(Pose p, int id, double dist)
        {
            try
            {
                var e = new MyEntity(); e.Init(null, Crowd.Kind.ModelOf(Poses.ClipName[p.Clip]), null, null, null); e.Save = false; e.SyncFlag = false; e.Flags &= ~VRage.ModAPI.EntityFlags.Sync;
                e.WorldMatrix = MatrixD.CreateWorld(W(p.X, p.Y, p.Z), Fwd(p), (Vector3)_u); MyEntities.Add(e);
                e.Render.EnableColorMaskHsv = true;
                bool cap = p.Clip == Poses.Walk || p.Clip == Poses.Idle || p.Clip == Poses.Crouch;   // seated and lying people are on their furniture
                if (cap)
                {
#pragma warning disable 618
                    // a standing adult: 0.3 m radius (shoulder half-width), 0.3-1.5 m axis = 1.8 m tall (GAME CHOICE from the model's 1.78 m head)
                    Sandbox.Engine.Physics.MyPhysicsHelper.InitCapsulePhysics(e, VRage.Utils.MyStringHash.GetOrCompute("Wood"), new Vector3(0, 0.3f, 0), new Vector3(0, 1.5f, 0), 0.3f, 80f,
                        0f, 0f, (ushort)Sandbox.Engine.Physics.MyPhysics.CollisionLayers.DefaultCollisionLayer, VRage.Game.Components.RigidBodyFlag.RBF_KINEMATIC);
#pragma warning restore 618
                    if (e.Physics != null) e.Physics.Enabled = true; else Probe.Count("people.body_no_physics");
                }
                Probe.Count("people.promotions"); _bodyVersion++;
                if (_saidBody++ < 3) Plugin.Log("people: resident " + id + " at " + dist.ToString("F1") + " m became a body (" + Poses.ClipName[p.Clip] + ", phase " + PhaseOf(id).ToString("F3") + ", capsule " + (cap ? (e.Physics != null ? "on" : "MISSING") : "none: seated or lying") + ")");
                return new Body { E = e, Clip = p.Clip, Capsule = cap };
            }
            catch (Exception ex) { Probe.Error("people.promote", ex); return null; }
        }
        static void Close(int id, string why) { Body b; if (!_bodies.TryGetValue(id, out b)) return; try { b.E.Close(); } catch (Exception e) { Probe.Error("people.demote", e); } _bodies.Remove(id); _bodyVersion++; Probe.Count("people.demotions." + why.Split(' ')[0]); }
    }
}
