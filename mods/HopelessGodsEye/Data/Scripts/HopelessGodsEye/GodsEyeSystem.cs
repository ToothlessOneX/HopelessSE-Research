// GodsEyeSystem - the system map: every planet and moon, your ships, contacts,
// GPS points and Hopeless Encounters sites, from the whole system down to one
// ship in one smooth zoom; routes with time, hydrogen and dangers. PURE.
//
//   PLANE     Space Engineers puts planets anywhere in 3D. The map's "floor" is
//             the plane that fits the bodies best (least squares), so the
//             system lies flat and nothing is hidden edge-on.
//   EDGES     The gravity edge of each body is MEASURED, not assumed: the
//             adapter's real gravity (the game's own providers) is sampled
//             out from the body, and bisected to where it falls below
//             EdgeAccel (0.05 g).
//   ZOOM      One zoom from the whole system to 30 m. Touch a body, ship,
//             GPS point or cluster: the camera flies there (focus and
//             distance glide together, on a log scale, with a pull-out arc).
//   ROUTES    The touched thing is also the destination: distance, time at
//             your speed now and at the speed limit, hydrogen (thrust impulse
//             for speed up, slow down and holding against gravity on the
//             way, times litres per newton-second, which the adapter measures
//             in flight), where the route leaves and enters gravity, and what
//             lies near it (planets in the way, asteroids, hostiles seen
//             there, encounter sites). The points go to GPS or the autopilot.
//   HISTORY   Hostiles are written down every 30 s and kept 4 hours.
//   NAV       NavWatch notes gravity edges and asteroid fields crossed by your
//             ship, for the spoken alerts.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace HopelessGodsEye
{
    // ================================================================ encounters

    /// <summary>One Hopeless Encounters encounter, read from its saved state.</summary>
    public class EncounterMark
    {
        public long Id;
        public string Rule = "", Site = "", Prefab = "";
        public V3 Position;
        public double SpawnedAt;
        public readonly List<long> Grids = new List<long>();
    }

    /// <summary>
    /// Hopeless Encounters keeps its state as XML in the sandbox variable
    /// "HopelessEnc_State" (SchedulerState): &lt;Active&gt;&lt;Encounter&gt; with Id,
    /// RuleName, PrefabName, SpawnedAtSeconds, Position (X Y Z), SiteName and
    /// &lt;Grids&gt;&lt;Id&gt;. Read only; nothing is written back. A plain scan, not an
    /// XML library, so the core stays mod-safe; unknown or broken parts are skipped.
    /// </summary>
    public static class EncounterState
    {
        public const string Variable = "HopelessEnc_State";

        public static List<EncounterMark> Parse(string xml)
        {
            var list = new List<EncounterMark>();
            if (string.IsNullOrEmpty(xml)) return list;
            int a = xml.IndexOf("<Active>", StringComparison.Ordinal);
            if (a < 0) return list;
            int b = xml.IndexOf("</Active>", a, StringComparison.Ordinal);
            if (b < 0) b = xml.Length;
            int p = a;
            while (true)
            {
                int s = xml.IndexOf("<Encounter>", p, StringComparison.Ordinal);
                if (s < 0 || s >= b) break;
                int e = xml.IndexOf("</Encounter>", s, StringComparison.Ordinal);
                if (e < 0 || e > b) break;
                string body = xml.Substring(s, e - s);
                p = e + 12;
                var m = new EncounterMark();
                long id;
                if (!long.TryParse(Tag(body, "Id", 0), NumberStyles.Integer, CultureInfo.InvariantCulture, out id)) continue;
                m.Id = id;
                m.Rule = Clean(Tag(body, "RuleName", 0));
                m.Prefab = Clean(Tag(body, "PrefabName", 0));
                m.Site = Clean(Tag(body, "SiteName", 0));
                double t;
                if (double.TryParse(Tag(body, "SpawnedAtSeconds", 0), NumberStyles.Float, CultureInfo.InvariantCulture, out t)) m.SpawnedAt = t;
                string pos = Tag(body, "Position", 0);
                double x, y, z;
                if (!double.TryParse(Tag(pos, "X", 0), NumberStyles.Float, CultureInfo.InvariantCulture, out x) ||
                    !double.TryParse(Tag(pos, "Y", 0), NumberStyles.Float, CultureInfo.InvariantCulture, out y) ||
                    !double.TryParse(Tag(pos, "Z", 0), NumberStyles.Float, CultureInfo.InvariantCulture, out z)) continue;
                m.Position = new V3(x, y, z);
                if (!m.Position.IsFinite()) continue;
                string grids = Tag(body, "Grids", 0);
                int g = 0;
                while (true)
                {
                    int gs = grids.IndexOf("<Id>", g, StringComparison.Ordinal);
                    if (gs < 0) break;
                    int ge = grids.IndexOf("</Id>", gs, StringComparison.Ordinal);
                    if (ge < 0) break;
                    long gid;
                    if (long.TryParse(grids.Substring(gs + 4, ge - gs - 4), NumberStyles.Integer, CultureInfo.InvariantCulture, out gid)) m.Grids.Add(gid);
                    g = ge + 5;
                }
                list.Add(m);
                if (list.Count >= 400) break;
            }
            return list;
        }

        /// <summary>The text of the first &lt;name&gt; at depth one from 'from' (not inside a nested element of the same name).</summary>
        static string Tag(string s, string name, int from)
        {
            if (s == null) return "";
            string open = "<" + name + ">", close = "</" + name + ">";
            int a = s.IndexOf(open, from, StringComparison.Ordinal);
            if (a < 0) return "";
            int b = s.IndexOf(close, a, StringComparison.Ordinal);
            if (b < 0) return "";
            return s.Substring(a + open.Length, b - a - open.Length);
        }

        static string Clean(string s)
        {
            s = (s ?? "").Replace("&amp;", "&").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&apos;", "'");
            return EyeSettings.Clip(EyeSettings.Ascii(s).Trim(), 32);
        }
    }

    // ================================================================ history

    public struct Sighting { public double T; public V3 P; public long Id; public string Name; }

    /// <summary>Where hostiles were: one entry per hostile every Step seconds, kept KeepSec.</summary>
    public class Sightings
    {
        public const double Step = 30, KeepSec = 4 * 3600;
        public const int Max = 4000;
        public readonly List<Sighting> All = new List<Sighting>();
        double _last = double.NegativeInfinity;

        public void Update(EyeWorld w)
        {
            double now = w.SessionSeconds;
            if (now - _last < Step) return;
            _last = now;
            foreach (var c in w.Contacts)
            {
                if (c == null || c.Rel != Relation.Hostile || !c.Position.IsFinite()) continue;
                if (c.Kind != ContactKind.Ship && c.Kind != ContactKind.Station && c.Kind != ContactKind.Character) continue;
                All.Add(new Sighting { T = now, P = c.Position, Id = c.Id, Name = c.Name ?? "" });
            }
            int cut = 0;
            while (cut < All.Count && now - All[cut].T > KeepSec) cut++;
            if (All.Count - cut > Max) cut = All.Count - Max;
            if (cut > 0) All.RemoveRange(0, cut);
        }

        /// <summary>Sightings within 'radius' of a point in the last 'within' seconds.</summary>
        public int Near(V3 p, double radius, double now, double within, out double newestAgo)
        {
            int n = 0; newestAgo = double.PositiveInfinity;
            double r2 = radius * radius;
            foreach (var s in All)
            {
                if (now - s.T > within) continue;
                if ((s.P - p).LengthSq() > r2) continue;
                n++; newestAgo = Math.Min(newestAgo, now - s.T);
            }
            return n;
        }
    }

    // ================================================================ the map

    public class SystemBody
    {
        public Contact Body;
        /// <summary>Gravity edge radius from the centre, metres (measured); 0 when unknown.</summary>
        public double EdgeM;
        public bool EdgeKnown;
    }

    public enum SysMarkKind { None = 0, Body = 1, Contact = 2, Cluster = 3, Waypoint = 4, Encounter = 5, Bookmark = 6 }

    /// <summary>Something the map drew, where, for touch.</summary>
    public struct SysMarker
    {
        public SysMarkKind Kind;
        public float X, Y, R;
        public long Id;
        public V3 At;
        public string Name;
        /// <summary>Clusters: how many, and their world spread (metres).</summary>
        public int Count;
        public double Span;
    }

    public struct RouteDanger
    {
        /// <summary>leave, enter, impact, asteroid, hostile, history, encounter.</summary>
        public string Kind;
        public string Text;
        public V3 At;
        public double AlongM;
    }

    public class SystemRoute
    {
        public bool Valid;
        public string Dest = "";
        public V3 From, To;
        public double DistanceM;
        /// <summary>Seconds at your speed along the route now (-1: not closing), and at the speed limit.</summary>
        public double EtaNowSec = -1, EtaMaxSec = -1;
        public double SpeedLimit;
        public bool SpeedLimitKnown;
        /// <summary>Hydrogen for the trip, litres (-1: unknown or no hydrogen thrust), and in the tanks.</summary>
        public double H2NeedL = -1, H2HaveL = -1;
        public bool H2Measured;
        /// <summary>The screen is on a static base: the route is a bearing and a distance, no flight time, fuel or autopilot.</summary>
        public bool FromBase;
        /// <summary>The screen's ship is locked to another construct (connector or landing gear): its name.</summary>
        public string DockedTo = "";
        public readonly List<RouteDanger> Dangers = new List<RouteDanger>();
        /// <summary>Points for GPS or the autopilot, the destination last.</summary>
        public readonly List<V3> Points = new List<V3>();
    }

    public class SystemMap
    {
        /// <summary>Where a body's gravity ends: 0.05 g.</summary>
        public const double EdgeAccel = 0.05 * 9.81;
        public const double MinExtentM = 50000, GlideSec = 1.8, FloorM = 30;
        public readonly List<SystemBody> Bodies = new List<SystemBody>();
        readonly Dictionary<long, double> _edges = new Dictionary<long, double>();
        public V3 Normal = new V3(0, 1, 0), North = new V3(0, 0, -1), Center;
        public double ExtentM = MinExtentM;
        public int EdgeProbes;
        public readonly Sightings History = new Sightings();
        /// <summary>What the HUD drew last frame (touch tests these).</summary>
        public readonly List<SysMarker> Markers = new List<SysMarker>();
        public bool Updated { get; private set; }

        // ---- focus and destination ----
        public SysMarkKind FocusKind = SysMarkKind.None;     // None: the whole system
        public long FocusId;
        public V3 FocusAt;
        public string FocusName = "SYSTEM";
        V3 _fromFocus, _lastFocus;
        double _fromLogD, _lastLogD, _switchAt = -1e9;
        bool _haveLast;
        double _pendingDist = -1;
        public SystemRoute Route = new SystemRoute();
        public bool HasDest;
        public SysMarkKind DestKind;
        public long DestId;
        public V3 DestAt;
        public string DestName = "";
        /// <summary>Goes up each time a new destination is chosen (NavWatch speaks the route once per change).</summary>
        public int DestVersion;

        // ---- per frame -----------------------------------------------------

        public void Update(EyeWorld w)
        {
            Updated = true;
            Bodies.Clear();
            foreach (var c in w.Bodies)
            {
                if (c == null || c.Radius <= 0 || !c.Position.IsFinite()) continue;
                var b = new SystemBody { Body = c };
                double e;
                if (_edges.TryGetValue(c.Id, out e)) { b.EdgeM = e; b.EdgeKnown = e > 0; }
                Bodies.Add(b);
            }
            Bodies.Sort((x, y) => string.CompareOrdinal(x.Body.Name ?? "", y.Body.Name ?? ""));
            // One body's edge per frame: about 30 gravity samples.
            if (w.GravityAt != null)
                foreach (var b in Bodies)
                    if (!_edges.ContainsKey(b.Body.Id)) { double m = MeasureEdge(w.GravityAt, b.Body); _edges[b.Body.Id] = m; b.EdgeM = m; b.EdgeKnown = m > 0; break; }
            FitPlane(w);
            History.Update(w);
        }

        /// <summary>
        /// Out from the centre along the map's normal (away from other bodies in
        /// most systems), bisect the radius where gravity falls below EdgeAccel.
        /// Returns 0 when the gravity there is unknown or never falls that low
        /// inside the search span.
        /// </summary>
        public double MeasureEdge(Func<V3, V3> gravityAt, Contact body)
        {
            V3 dir = Normal.LengthSq() > 0.5 ? Normal : new V3(0, 1, 0);
            double lo = body.Radius, hi = Math.Max(body.Radius * 12, Math.Max(body.AtmosphereRadius, body.Radius) * 6);
            Func<double, double> g = r => { EdgeProbes++; V3 a = gravityAt(body.Position + dir * r); return a.IsFinite() ? a.Length() : 0; };
            if (g(lo * 1.001) < EdgeAccel) return 0;            // no gravity at the surface: not measurable
            if (g(hi) >= EdgeAccel) return 0;                   // still strong far out: span too short
            for (int i = 0; i < 28; i++)
            {
                double mid = (lo + hi) / 2;
                if (g(mid) >= EdgeAccel) lo = mid; else hi = mid;
                if (hi - lo < 50) break;
            }
            return (lo + hi) / 2;
        }

        /// <summary>The floor of the map: the least-squares plane of the bodies (with your ship); north is world -Z laid on it.</summary>
        void FitPlane(EyeWorld w)
        {
            var pts = new List<V3>();
            foreach (var b in Bodies) pts.Add(b.Body.Position);
            Contact self = null;
            foreach (var c in w.Contacts) if (c != null && c.Rel == Relation.Self && c.Kind != ContactKind.Character) { self = c; break; }
            V3 anchor = self != null ? self.Position : w.ScreenPosition;
            if (pts.Count == 0) { Center = anchor; ExtentM = MinExtentM; Normal = new V3(0, 1, 0); }
            else
            {
                V3 m = new V3(0, 0, 0);
                foreach (var p in pts) m = m + p;
                m = m * (1.0 / pts.Count);
                Center = m;
                double ext = 0;
                foreach (var b in Bodies) ext = Math.Max(ext, (b.Body.Position - m).Length() + Math.Max(b.EdgeM, b.Body.Radius * 1.5));
                ext = Math.Max(ext, (anchor - m).Length() * 1.1);
                ExtentM = Math.Max(MinExtentM, ext);
                Normal = pts.Count >= 3 ? PlaneNormal(pts, m) : new V3(0, 1, 0);
            }
            if (Normal.Y < 0) Normal = -Normal;
            V3 n = new V3(0, 0, -1);
            n = n - Normal * V3.Dot(n, Normal);
            if (n.LengthSq() < 1e-6) { n = new V3(1, 0, 0); n = n - Normal * V3.Dot(n, Normal); }
            North = n.Normalized();
        }

        /// <summary>The direction of least spread: the eigenvector of the covariance with the smallest eigenvalue (Jacobi rotations, exact for 3x3).</summary>
        public static V3 PlaneNormal(List<V3> pts, V3 mean)
        {
            var m = new double[3, 3];
            foreach (var p in pts)
            {
                V3 d = p - mean; double[] v = { d.X, d.Y, d.Z };
                for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) m[i, j] += v[i] * v[j];
            }
            var e = new double[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            for (int sweep = 0; sweep < 50; sweep++)
            {
                double off = Math.Abs(m[0, 1]) + Math.Abs(m[0, 2]) + Math.Abs(m[1, 2]);
                if (off < 1e-12 * (Math.Abs(m[0, 0]) + Math.Abs(m[1, 1]) + Math.Abs(m[2, 2]) + 1e-300)) break;
                for (int p = 0; p < 2; p++)
                    for (int q = p + 1; q < 3; q++)
                    {
                        if (Math.Abs(m[p, q]) < 1e-300) continue;
                        double theta = (m[q, q] - m[p, p]) / (2 * m[p, q]);
                        double t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                        if (theta == 0) t = 1;
                        double c = 1 / Math.Sqrt(t * t + 1), sn = t * c;
                        for (int k = 0; k < 3; k++)
                        {
                            double mkp = m[k, p], mkq = m[k, q];
                            m[k, p] = c * mkp - sn * mkq; m[k, q] = sn * mkp + c * mkq;
                        }
                        for (int k = 0; k < 3; k++)
                        {
                            double mpk = m[p, k], mqk = m[q, k];
                            m[p, k] = c * mpk - sn * mqk; m[q, k] = sn * mpk + c * mqk;
                        }
                        for (int k = 0; k < 3; k++)
                        {
                            double ekp = e[k, p], ekq = e[k, q];
                            e[k, p] = c * ekp - sn * ekq; e[k, q] = sn * ekp + c * ekq;
                        }
                    }
            }
            int best = 0;
            for (int i = 1; i < 3; i++) if (m[i, i] < m[best, best]) best = i;
            // Bodies on one line (two eigenvalues near zero): any normal fits; keep world up.
            double[] ev = { m[0, 0], m[1, 1], m[2, 2] };
            Array.Sort(ev);
            if (ev[2] <= 0 || ev[1] < ev[2] * 1e-9) return new V3(0, 1, 0);
            return new V3(e[0, best], e[1, best], e[2, best]).Normalized();
        }

        // ---- the camera ------------------------------------------------------

        /// <summary>Camera distance that shows the whole system.</summary>
        public double FitDistance { get { return ExtentM / Math.Tan(EyeScene.FovDeg / 2 * Math.PI / 180) * 1.08; } }

        public void Fit(UiState ui)
        {
            FocusKind = SysMarkKind.None; FocusId = 0; FocusName = "SYSTEM";
            _pendingDist = FitDistance;
            if (ui != null) ui.LastEvent = "whole system";
        }

        public ViewPlan Plan(EyeWorld w, EyeSettings s, UiState ui)
        {
            if (!Updated) Update(w);
            var plan = new ViewPlan();
            double now = w.SessionSeconds;
            double fit = FitDistance;
            if (ui != null)
            {
                ui.ZoomFloor = FloorM / fit;
                if (_pendingDist > 0) { ui.ZoomMul = Math.Max(ui.ZoomFloor, Math.Min(UiState.ZoomMax, _pendingDist / fit)); _pendingDist = -1; }
                if (ui.ZoomMul > 3) ui.ZoomMul = 3;
            }
            double dist = fit * (ui != null ? ui.ZoomMul : 1);

            // Focus: follow the thing (contacts move), or the system's centre.
            V3 focus = Center; Contact target = null;
            switch (FocusKind)
            {
                case SysMarkKind.Body:
                case SysMarkKind.Contact:
                    target = Find(w, FocusId);
                    if (target != null) focus = target.Position; else focus = FocusAt;
                    break;
                case SysMarkKind.Waypoint: case SysMarkKind.Encounter: case SysMarkKind.Cluster: case SysMarkKind.Bookmark:
                    focus = FocusAt; break;
            }
            dist = Math.Max(MinDistanceFor(target), dist);
            double logD = Math.Log(dist);
            double k = (now - _switchAt) / GlideSec;
            if (k >= 0 && k < 1 && _haveLast)
            {
                double e = k * k * (3 - 2 * k);
                double hop = (focus - _fromFocus).Length();
                focus = _fromFocus + (focus - _fromFocus) * e;
                double arc = Math.Log(1 + hop / Math.Max(1, Math.Min(Math.Exp(_fromLogD), dist))) * 0.5 * Math.Sin(Math.PI * k);
                logD = _fromLogD + (logD - _fromLogD) * e + arc;
            }
            _lastFocus = focus; _lastLogD = logD; _haveLast = true;
            plan.Focus = focus;
            plan.Distance = Math.Exp(logD);
            plan.Up = Normal; plan.North = North;
            plan.Target = target != null && target.Kind != ContactKind.Planet ? target : null;
            plan.TargetIndex = -1;
            plan.YawRad = (ui != null ? ui.YawOffsetRad : 0);
            plan.TiltDeg = Math.Max(5, Math.Min(90, s.TiltDeg + (ui != null ? ui.TiltOffsetDeg : 0)));
            var cands = new List<Contact>();
            foreach (var c in w.Contacts) if (c != null && (c.Kind == ContactKind.Ship || c.Kind == ContactKind.Station || c.Kind == ContactKind.Character)) cands.Add(c);
            plan.Candidates = cands;
            plan.CandidateCount = cands.Count;
            plan.CycleRangeM = double.MaxValue;
            return plan;
        }

        static double MinDistanceFor(Contact t)
        {
            if (t == null) return FloorM;
            if (t.Kind == ContactKind.Planet) return t.Radius * 1.25;
            return Math.Max(FloorM, t.Radius * 3);
        }

        static Contact Find(EyeWorld w, long id)
        {
            foreach (var c in w.Contacts) if (c != null && c.Id == id) return c;
            foreach (var c in w.Bodies) if (c != null && c.Id == id) return c;
            return null;
        }

        /// <summary>Start a glide from where the camera is now to the new focus and distance.</summary>
        void Glide(double now, double toDist)
        {
            if (_haveLast) { _fromFocus = _lastFocus; _fromLogD = _lastLogD; _switchAt = now; }
            _pendingDist = toDist;
        }

        // ---- touch -------------------------------------------------------------

        /// <summary>A touch on the map: the nearest marker within reach becomes the focus and the destination. False when nothing is there.</summary>
        public bool Pick(EyeWorld w, UiState ui, float x, float y, float reachPx)
        {
            int best = -1; float bd = float.MaxValue;
            for (int i = 0; i < Markers.Count; i++)
            {
                var m = Markers[i];
                float dx = m.X - x, dy = m.Y - y, d = (float)Math.Sqrt(dx * dx + dy * dy) - m.R;
                if (d > reachPx) continue;
                // Small things win over a big planet disc under them.
                float score = d + (m.Kind == SysMarkKind.Body ? reachPx * 0.5f : 0);
                if (score < bd) { bd = score; best = i; }
            }
            if (best < 0) return false;
            var mk = Markers[best];
            Select(w, ui, mk);
            return true;
        }

        public void Select(EyeWorld w, UiState ui, SysMarker mk)
        {
            double now = w.SessionSeconds;
            FocusKind = mk.Kind; FocusId = mk.Id; FocusAt = mk.At; FocusName = mk.Name ?? "";
            double to;
            var c = Find(w, mk.Id);
            switch (mk.Kind)
            {
                case SysMarkKind.Body:
                    double edge = 0;
                    foreach (var b in Bodies) if (b.Body.Id == mk.Id) edge = b.EdgeM;
                    to = c != null ? Math.Max(c.Radius * 3.2, edge * 1.3) : FitDistance * 0.2; break;
                case SysMarkKind.Cluster: to = Math.Max(150, mk.Span * 12); break;   // close enough that the cluster splits
                case SysMarkKind.Contact: to = c != null ? Math.Max(400, c.Radius * 12) : 2000; break;
                default: to = 6000; break;
            }
            Glide(now, to);
            if (mk.Kind != SysMarkKind.Cluster)
            {
                HasDest = true; DestKind = mk.Kind; DestId = mk.Id; DestAt = mk.At; DestName = mk.Name ?? "";
                DestVersion++;
            }
            if (ui != null) ui.LastEvent = (mk.Kind == SysMarkKind.Cluster ? "zoom to " + mk.Count + " contacts" : "route to " + EyeSettings.Clip(mk.Name ?? "", 18).ToLowerInvariant());
        }

        public void ClearDest(UiState ui) { HasDest = false; Route = new SystemRoute(); if (ui != null) ui.LastEvent = "route cleared"; }

        // ---- routes -------------------------------------------------------------

        public const int RouteSamples = 96;
        public const double NearRouteM = 5000, AsteroidMarginM = 2000, ClearanceFrac = 0.25;

        /// <summary>Plan from your ship to the destination (call each frame; cheap).</summary>
        public SystemRoute PlanRoute(EyeWorld w)
        {
            var r = new SystemRoute();
            Route = r;
            if (!HasDest) return r;
            Contact self = null;
            foreach (var c in w.Contacts) if (c != null && c.Rel == Relation.Self && c.Kind != ContactKind.Character) { self = c; break; }
            if (self == null) foreach (var c in w.Contacts) if (c != null && c.Rel == Relation.Self) { self = c; break; }
            V3 from = self != null ? self.Position : w.ScreenPosition;
            var dc = Find(w, DestId);
            V3 to = dc != null && DestKind != SysMarkKind.Waypoint && DestKind != SysMarkKind.Encounter && DestKind != SysMarkKind.Bookmark ? dc.Position : DestAt;
            r.Dest = DestName;
            r.From = from;
            r.FromBase = Intel.OnBase(w);
            r.DockedTo = w.Home == HomeKind.Ship ? w.DockedTo ?? "" : "";
            // A planet: arrive 2 km above its surface (or its atmosphere's middle), on the side facing you.
            if (DestKind == SysMarkKind.Body && dc != null)
            {
                V3 dir = (from - dc.Position).Normalized();
                if (dir.LengthSq() < 0.5) dir = Normal;
                double alt = dc.AtmosphereRadius > dc.Radius ? (dc.AtmosphereRadius - dc.Radius) * 0.5 : 2000;
                to = dc.Position + dir * (dc.Radius + Math.Max(2000, alt));
            }
            r.To = to;

            // Points: climb out of the well you are in (straight up to its edge), go
            // round any body in the way, then the destination.
            var pts = new List<V3> { from };
            SystemBody home = WellAt(from, w);
            if (home != null && home.EdgeKnown && (DestKind != SysMarkKind.Body || DestId != home.Body.Id))
            {
                V3 up = (from - home.Body.Position).Normalized();
                pts.Add(home.Body.Position + up * (home.EdgeM + 2000));
            }
            pts.Add(to);
            // Detour round bodies the straight legs pass through (once per leg is enough here).
            for (int i = 0; i + 1 < pts.Count && pts.Count < 12; i++)
            {
                V3 a = pts[i], b = pts[i + 1];
                foreach (var sb in Bodies)
                {
                    var bd = sb.Body;
                    if (DestKind == SysMarkKind.Body && bd.Id == DestId && i + 2 == pts.Count) continue;
                    double t; double miss = MissDistance(a, b, bd.Position, out t);
                    double keep = bd.Radius * (1 + ClearanceFrac);
                    if (t <= 0.02 || t >= 0.98 || miss >= keep) continue;
                    V3 closest = a + (b - a) * t;
                    V3 outDir = (closest - bd.Position);
                    if (outDir.LengthSq() < 1) outDir = V3.Cross(b - a, Normal);
                    V3 around = bd.Position + outDir.Normalized() * (bd.Radius * (1 + ClearanceFrac * 1.6));
                    pts.Insert(i + 1, around);
                    r.Dangers.Add(new RouteDanger { Kind = "impact", Text = "GOES ROUND " + Up(bd.Name), At = around });
                    break;
                }
            }
            for (int i = 1; i < pts.Count; i++) r.Points.Add(pts[i]);
            double len = 0;
            for (int i = 0; i + 1 < pts.Count; i++) len += (pts[i + 1] - pts[i]).Length();
            r.DistanceM = len;

            // Speeds.
            r.SpeedLimitKnown = w.MaxSpeed > 0;
            r.SpeedLimit = w.MaxSpeed > 0 ? w.MaxSpeed : 100;
            if (self != null && pts.Count > 1)
            {
                V3 dir0 = (pts[1] - pts[0]).Normalized();
                double along = V3.Dot(self.Velocity, dir0);
                r.EtaNowSec = along > 1 ? len / along : -1;
            }
            r.EtaMaxSec = len / r.SpeedLimit;
            if (r.FromBase) r.EtaNowSec = -1;

            // Walk the route: gravity (fuel and edges), and what is near it.
            double impulse = 0, mass = r.FromBase ? -1 : w.ShipMassKg;     // a base does not fly: no fuel plan
            string well = "";
            double walked = 0;
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                V3 a = pts[i], b = pts[i + 1];
                double seg = (b - a).Length();
                int n = Math.Max(2, (int)Math.Ceiling(RouteSamples * seg / Math.Max(1, len)));
                double ds = seg / n;
                for (int k = 0; k <= n; k++)
                {
                    if (i > 0 && k == 0) continue;
                    V3 p = a + (b - a) * (k / (double)n);
                    double along = walked + ds * k;
                    double g = 0;
                    if (w.GravityAt != null) { V3 gv = w.GravityAt(p); if (gv.IsFinite()) g = gv.Length(); }
                    if (k > 0 && mass > 0) impulse += mass * g * (ds / r.SpeedLimit);   // holding the line against gravity at the limit
                    var sbw = WellAt(p, w);
                    string now = sbw != null ? sbw.Body.Name ?? "" : (g >= EdgeAccel ? "GRAVITY" : "");
                    if (now != well)
                    {
                        if (well.Length > 0) r.Dangers.Add(new RouteDanger { Kind = "leave", Text = "LEAVE " + Up(well) + " GRAVITY", At = p, AlongM = along });
                        if (now.Length > 0 && along > 0) r.Dangers.Add(new RouteDanger { Kind = "enter", Text = "ENTER " + Up(now) + " GRAVITY", At = p, AlongM = along });
                        well = now;
                    }
                }
                walked += seg;
            }
            if (mass > 0) impulse += 2 * mass * r.SpeedLimit;                 // speed up and slow down
            r.H2Measured = w.H2Measured;
            if (w.H2LitresPerNs > 0 && mass > 0) r.H2NeedL = impulse * w.H2LitresPerNs;
            r.H2HaveL = r.FromBase ? -1 : w.H2StoredL;

            // Near the route.
            int rocks = 0; V3 rockAt = new V3(0, 0, 0); double rockAlong = 0;
            foreach (var c in w.Contacts)
            {
                if (c == null || c.Rel == Relation.Self) continue;
                double along; double d = RouteMiss(pts, c.Position, out along);
                if (c.Kind == ContactKind.Asteroid && d < c.Radius + AsteroidMarginM) { if (rocks == 0) { rockAt = c.Position; rockAlong = along; } rocks++; }
                else if (c.Rel == Relation.Hostile && (c.Kind == ContactKind.Ship || c.Kind == ContactKind.Station) && d < NearRouteM)
                    r.Dangers.Add(new RouteDanger { Kind = "hostile", Text = "HOSTILE " + Up(EyeSettings.Clip(EyeSettings.Ascii(c.Name), 16)), At = c.Position, AlongM = along });
            }
            if (rocks > 0) r.Dangers.Add(new RouteDanger { Kind = "asteroid", Text = rocks == 1 ? "ASTEROID NEAR ROUTE" : "ASTEROID FIELD (" + rocks + ")", At = rockAt, AlongM = rockAlong });
            // Hostiles seen near the route in the last hour, grouped per 20 km of route.
            var seenBins = new Dictionary<int, KeyValuePair<int, double>>();
            foreach (var sg in History.All)
            {
                if (w.SessionSeconds - sg.T > 3600) continue;
                double along; double d = RouteMiss(pts, sg.P, out along);
                if (d > NearRouteM) continue;
                int bin = (int)(along / 20000);
                KeyValuePair<int, double> kv;
                seenBins.TryGetValue(bin, out kv);
                seenBins[bin] = new KeyValuePair<int, double>(kv.Key + 1, kv.Key == 0 ? w.SessionSeconds - sg.T : Math.Min(kv.Value, w.SessionSeconds - sg.T));
            }
            foreach (var kv in seenBins)
                r.Dangers.Add(new RouteDanger { Kind = "history", Text = "HOSTILES SEEN " + (int)Math.Round(kv.Value.Value / 60) + " MIN AGO", At = PointAlong(pts, kv.Key * 20000.0 + 10000), AlongM = kv.Key * 20000.0 + 10000 });
            foreach (var e in w.Encounters)
            {
                double along; double d = RouteMiss(pts, e.Position, out along);
                if (d < NearRouteM) r.Dangers.Add(new RouteDanger { Kind = "encounter", Text = "ENCOUNTER " + Up(e.Site.Length > 0 ? e.Site : e.Rule), At = e.Position, AlongM = along });
            }
            r.Dangers.Sort((x, y) => x.AlongM.CompareTo(y.AlongM));
            r.Valid = true;
            return r;
        }

        static string Up(string s) { return EyeSettings.Ascii(s ?? "").ToUpperInvariant(); }

        /// <summary>The body whose gravity edge holds this point (the nearest centre wins), or null.</summary>
        public SystemBody WellAt(V3 p, EyeWorld w)
        {
            SystemBody best = null; double bd = double.MaxValue;
            foreach (var b in Bodies)
            {
                double d = (p - b.Body.Position).Length();
                double edge = b.EdgeKnown ? b.EdgeM : 0;
                if (d <= edge && d < bd) { bd = d; best = b; }
            }
            return best;
        }

        /// <summary>Distance from a point to segment a-b, and where along it (0..1).</summary>
        public static double MissDistance(V3 a, V3 b, V3 p, out double t)
        {
            V3 ab = b - a; double l2 = ab.LengthSq();
            t = l2 > 0 ? Math.Max(0, Math.Min(1, V3.Dot(p - a, ab) / l2)) : 0;
            return (a + ab * t - p).Length();
        }

        static double RouteMiss(List<V3> pts, V3 p, out double alongM)
        {
            double best = double.MaxValue, walked = 0; alongM = 0;
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                double t; double d = MissDistance(pts[i], pts[i + 1], p, out t);
                double seg = (pts[i + 1] - pts[i]).Length();
                if (d < best) { best = d; alongM = walked + seg * t; }
                walked += seg;
            }
            return best;
        }

        static V3 PointAlong(List<V3> pts, double along)
        {
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                double seg = (pts[i + 1] - pts[i]).Length();
                if (along <= seg) return pts[i] + (pts[i + 1] - pts[i]) * (seg > 0 ? along / seg : 0);
                along -= seg;
            }
            return pts[pts.Count - 1];
        }

        /// <summary>The body a point belongs to for grouping (inside its edge, else within 3 radii), or null for deep space.</summary>
        public Contact Home(V3 p)
        {
            Contact best = null; double bd = double.MaxValue;
            foreach (var b in Bodies)
            {
                double d = (p - b.Body.Position).Length();
                double reach = Math.Max(b.EdgeKnown ? b.EdgeM : 0, b.Body.Radius * 3);
                if (d <= reach && d < bd) { bd = d; best = b.Body; }
            }
            return best;
        }

        /// <summary>Ore found by surveys, per body: name -> (ore -> cells), most first.</summary>
        public List<KeyValuePair<string, List<KeyValuePair<string, int>>>> OreByBody(OreSurvey survey)
        {
            var d = new Dictionary<string, Dictionary<string, int>>();
            if (survey != null)
                foreach (var m in survey.Found)
                {
                    var h = Home(m.At);
                    string k = h != null ? h.Name ?? "?" : "DEEP SPACE";
                    Dictionary<string, int> per;
                    if (!d.TryGetValue(k, out per)) { per = new Dictionary<string, int>(); d[k] = per; }
                    int n; per.TryGetValue(m.Ore, out n); per[m.Ore] = n + 1;
                }
            var outL = new List<KeyValuePair<string, List<KeyValuePair<string, int>>>>();
            foreach (var kv in d)
            {
                var l = new List<KeyValuePair<string, int>>(kv.Value);
                l.Sort((a, b) => b.Value != a.Value ? b.Value.CompareTo(a.Value) : string.CompareOrdinal(a.Key, b.Key));
                outL.Add(new KeyValuePair<string, List<KeyValuePair<string, int>>>(kv.Key, l));
            }
            outL.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            return outL;
        }

        /// <summary>Holdings: stations and large grids by owner (faction tag, else relation), per body.</summary>
        public static bool IsHolding(Contact c)
        {
            if (c == null) return false;
            if (c.Kind == ContactKind.Station) return true;
            return c.Kind == ContactKind.Ship && c.LargeGrid && c.Radius >= 25;
        }

        public static string OwnerKey(Contact c)
        {
            if (c.FactionTag.Length > 0) return EyeSettings.Ascii(c.FactionTag).ToUpperInvariant();
            switch (c.Rel)
            {
                case Relation.Self: case Relation.Own: return "YOURS";
                case Relation.Friend: return "FRIENDLY";
                case Relation.Hostile: return "HOSTILE";
                case Relation.Neutral: return "NEUTRAL";
            }
            return "UNOWNED";
        }

        public List<KeyValuePair<string, List<KeyValuePair<string, int>>>> Holdings(EyeWorld w)
        {
            var d = new Dictionary<string, Dictionary<string, int>>();
            foreach (var c in w.Contacts)
            {
                if (!IsHolding(c)) continue;
                var h = Home(c.Position);
                string k = h != null ? h.Name ?? "?" : "DEEP SPACE";
                Dictionary<string, int> per;
                if (!d.TryGetValue(k, out per)) { per = new Dictionary<string, int>(); d[k] = per; }
                string o = OwnerKey(c);
                int n; per.TryGetValue(o, out n); per[o] = n + 1;
            }
            var outL = new List<KeyValuePair<string, List<KeyValuePair<string, int>>>>();
            foreach (var kv in d)
            {
                var l = new List<KeyValuePair<string, int>>(kv.Value);
                l.Sort((a, b) => b.Value != a.Value ? b.Value.CompareTo(a.Value) : string.CompareOrdinal(a.Key, b.Key));
                outL.Add(new KeyValuePair<string, List<KeyValuePair<string, int>>>(kv.Key, l));
            }
            outL.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            return outL;
        }

        public static string Duration(double sec)
        {
            if (sec < 0 || double.IsNaN(sec) || double.IsInfinity(sec)) return "--";
            if (sec < 90) return ((int)Math.Round(sec)) + " S";
            if (sec < 5400) return ((int)Math.Round(sec / 60)) + " MIN";
            return (sec / 3600).ToString("0.0", CultureInfo.InvariantCulture) + " H";
        }
    }

    // ================================================================ navigation watch

    public enum NavEventKind { LeaveGravity = 0, EnterGravity = 1, EnterField = 2, LeaveField = 3, RouteSet = 4 }

    public struct NavEvent
    {
        public NavEventKind Kind;
        public string Name;
        public double Seconds;
    }

    /// <summary>What your ship crossed since the last frame: gravity edges and asteroid fields (with hysteresis), and new routes.</summary>
    public class NavWatch
    {
        public const double FieldInM = 3000, FieldOutM = 4500;
        public readonly List<NavEvent> Events = new List<NavEvent>();
        long _well = long.MinValue; bool _inField, _first = true;
        int _routeSeen;

        public void Update(EyeWorld w, SystemMap map)
        {
            Events.Clear();
            Contact self = null;
            foreach (var c in w.Contacts) if (c != null && c.Rel == Relation.Self && c.Kind != ContactKind.Character) { self = c; break; }
            if (self == null) return;
            var b = map.WellAt(self.Position, w);
            long well = b != null ? b.Body.Id : 0;
            double near = double.MaxValue;
            foreach (var c in w.Contacts)
                if (c != null && c.Kind == ContactKind.Asteroid) near = Math.Min(near, (c.Position - self.Position).Length() - c.Radius);
            bool field = _inField ? near <= FieldOutM : near <= FieldInM;
            if (_first) { _first = false; _well = well; _inField = field; _routeSeen = map.DestVersion; return; }
            if (well != _well)
            {
                var old = Name(map, _well);
                if (_well != 0 && old.Length > 0) Events.Add(new NavEvent { Kind = NavEventKind.LeaveGravity, Name = old });
                if (well != 0) Events.Add(new NavEvent { Kind = NavEventKind.EnterGravity, Name = Name(map, well) });
                _well = well;
            }
            if (field != _inField) { Events.Add(new NavEvent { Kind = field ? NavEventKind.EnterField : NavEventKind.LeaveField }); _inField = field; }
            if (map.DestVersion != _routeSeen && map.Route.Valid)
            {
                _routeSeen = map.DestVersion;
                double eta = map.Route.EtaNowSec > 0 ? map.Route.EtaNowSec : map.Route.EtaMaxSec;
                Events.Add(new NavEvent { Kind = NavEventKind.RouteSet, Name = map.Route.Dest, Seconds = eta });
            }
        }

        static string Name(SystemMap map, long id)
        {
            foreach (var b in map.Bodies) if (b.Body.Id == id) return b.Body.Name ?? "";
            return "";
        }
    }
}
