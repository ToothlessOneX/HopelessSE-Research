// GodsEyeHudSystem - the system map screen (Role=system) and the system
// hologram (Role=holo, HoloView=system). PURE.
//
// Over the live picture (plugin) the real planets are rendered; the map adds
// what the eye cannot see at system scale: bodies too small to see, gravity
// edges, names, ships, contacts, GPS points, sites, sightings and the route.
// Without the picture (the mod, or Feed=off) the bodies are drawn as lit
// discs on a dark floor with range rings.

using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public partial class EyeHud
    {
        public int LastSysBodies, LastSysMarks, LastSysClusters, LastSysSightings;
        static readonly Rgba HoloInk = new Rgba(90, 230, 255);
        static readonly Rgba EncColor = new Rgba(235, 110, 255);
        static readonly Rgba EdgeColor = new Rgba(90, 200, 255);
        bool _holo;
        public const int MaxSysSightings = 1500;

        Rgba Hc(Rgba c) { return _holo ? new Rgba((int)(HoloInk.R * (0.4 + 0.6 * c.Luma())), (int)(HoloInk.G * (0.4 + 0.6 * c.Luma())), HoloInk.B, c.A) : c; }

        /// <summary>The whole system map screen.</summary>
        public void SystemScreen(List<EyeSprite> o, EyeWorld w, EyeSettings s, Viewport vp, Lens lens, OrbitCamera cam, ViewPlan plan, UiState ui,
                                 SystemMap map, OreSurvey survey, bool pictureLive, bool holo)
        {
            _o = o; _vp = vp; _ui = ui; _holo = holo;
            _tags = s.FactionTags;
            float lineH = vp.LineH > 1 ? vp.LineH : 30f;
            float px = Math.Max(9f, Math.Min(vp.W, vp.H) / (lens.Hd ? 62f : 40f));
            _small = px / lineH; _cw = (vp.CharW > 0 ? vp.CharW : lineH * 0.6f) * _small; _lh = lineH * _small; _pad = px * 0.8f;
            map.Markers.Clear();
            LastSysBodies = LastSysMarks = LastSysClusters = LastSysSightings = 0;
            int off = ui != null ? ui.SysLayersOff : 0;
            bool hist = s.MapHistory && (off & 1) == 0, ore = s.MapOre && (off & 2) == 0, owners = s.MapOwners && (off & 4) == 0, enc = s.MapEncounters && (off & 8) == 0;

            if (!pictureLive || holo) RangeRings(cam, plan, map, lens);
            if (hist) SightingDots(w, cam, map, lens);
            var oreBy = ore ? map.OreByBody(survey) : null;
            Bodies(w, cam, map, lens, pictureLive && !holo, oreBy);
            if (enc) EncounterMarks(w, cam, map, lens);
            if (s.Waypoints) WaypointMarks(w, cam, map, lens);
            BookmarkMarks(cam, map, lens);
            if (map.HasDest && map.Route.Valid) RouteLine(cam, map, lens);
            ContactMarks(w, cam, map, lens, owners, enc);

            if (holo)
            {
                // Hologram: a caption and the SHIP / SYSTEM switch only.
                float cx = vp.X + vp.W / 2;
                T(cx, vp.Y + vp.H * 0.92f - _lh * 1.3f, "SYSTEM / " + Up(map.FocusName), HoloInk, Align.Center);
                T(cx, vp.Y + vp.H * 0.92f, map.Bodies.Count + " BODIES  " + Metres(plan.Distance) + " OUT", HoloInk.WithAlpha(200), Align.Center);
                if (ui != null)
                {
                    float bw = _cw * 9, bh = _lh * 1.6f;
                    Button(vp.X + _pad, vp.Y + vp.H - bh - _pad, vp.X + _pad + bw, vp.Y + vp.H - _pad, "SHIP", UiAction.HoloView, 0, 0, false);
                    Button(vp.X + vp.W - _pad - bw, vp.Y + vp.H - bh - _pad, vp.X + vp.W - _pad, vp.Y + vp.H - _pad, "FIT", UiAction.SysFit, 0, 0, false);
                    Cursor(lens);
                }
                return;
            }

            TopBar(w, s, vp, cam, map, hist, ore, owners, enc);
            if (map.HasDest) RoutePanelSys(vp, map, w);
            if (lens.Hd && (owners || ore)) LedgerPanel(w, vp, map, owners ? map.Holdings(w) : null, oreBy);
            if (s.Problems.Count > 0) T(vp.X + vp.W / 2, vp.Y + vp.H - _lh * 2, "CUSTOM DATA: " + s.Problems[0], Rec, Align.Center);
            if (ui != null && ui.LastEvent.Length > 0) T(vp.X + _pad, vp.Y + vp.H - _lh * 1.5f, ui.LastEvent.ToUpperInvariant(), Dim, Align.Left);
            Cursor(lens);
        }

        static string Up(string s) { return EyeSettings.Ascii(s ?? "").ToUpperInvariant(); }

        // ---- the floor -----------------------------------------------------

        /// <summary>Rings on the map's plane round the focus, at 1-2-5 steps that suit the zoom, labelled.</summary>
        void RangeRings(OrbitCamera cam, ViewPlan plan, SystemMap map, Lens lens)
        {
            V3 n = map.North, e = V3.Cross(map.North, map.Normal).Normalized();
            V3 c = plan.Focus - map.Normal * V3.Dot(plan.Focus - map.Center, map.Normal);   // the focus laid on the plane
            double baseR = Nice(plan.Distance * 0.3);
            for (int ring = 1; ring <= 4; ring++)
            {
                double r = baseR * ring;
                float lx = 0, ly = 0; bool have = false, first = true;
                float fx = 0, fy = 0;
                for (int k = 0; k <= 72; k++)
                {
                    double a = k * Math.PI * 2 / 72;
                    V3 p = c + n * (Math.Cos(a) * r) + e * (Math.Sin(a) * r);
                    float sx, sy; double d;
                    if (!cam.Project(p, out sx, out sy, out d)) { have = false; continue; }
                    if (have && EyeScene.InLens(lens, sx, sy, 0) && EyeScene.InLens(lens, lx, ly, 0)) Draw.Line(_o, lx, ly, sx, sy, 1.2f, Hc(Faint));
                    if (first) { fx = sx; fy = sy; first = false; }
                    lx = sx; ly = sy; have = true;
                }
                if (!first && EyeScene.InLens(lens, fx, fy, _lh)) T(fx + _pad * 0.4f, fy - _lh * 1.1f, Metres(r), Hc(Faint), Align.Left);
            }
        }

        static double Nice(double v)
        {
            if (v <= 0) return 1;
            double p = Math.Pow(10, Math.Floor(Math.Log10(v)));
            double m = v / p;
            return (m < 1.5 ? 1 : m < 3.5 ? 2 : m < 7.5 ? 5 : 10) * p;
        }

        // ---- bodies --------------------------------------------------------

        void Bodies(EyeWorld w, OrbitCamera cam, SystemMap map, Lens lens, bool overPicture, List<KeyValuePair<string, List<KeyValuePair<string, int>>>> oreBy)
        {
            V3 sun = w.SunDirection.LengthSq() > 0.5 ? w.SunDirection : new V3(0, 0, 0);
            foreach (var sb in map.Bodies)
            {
                var b = sb.Body;
                float sx, sy; double d;
                if (!cam.Project(b.Position, out sx, out sy, out d)) continue;
                float r = (float)(cam.F * b.Radius / d);
                if (sx + r < lens.X0 - 50 || sx - r > lens.X1 + 50 || sy + r < lens.Y0 - 50 || sy - r > lens.Y1 + 50) continue;
                LastSysBodies++;
                // Height over the floor: a thin drop line to the plane.
                V3 foot = b.Position - map.Normal * V3.Dot(b.Position - map.Center, map.Normal);
                float fx, fy; double fd;
                if (cam.Project(foot, out fx, out fy, out fd) && Math.Abs(fy - sy) > r + 4) { Draw.Line(_o, sx, sy + (fy > sy ? r : -r), fx, fy, 1f, Hc(Faint)); Draw.Circle(_o, fx, fy, 2.5f, Hc(Faint)); }
                // Gravity edge and atmosphere: spheres, so their outlines are circles.
                if (sb.EdgeKnown) { float er = (float)(cam.F * sb.EdgeM / d); if (er > r + 3 && er < 6000) Draw.Ring(_o, sx, sy, er, Hc(EdgeColor.WithAlpha(110))); }
                if (b.AtmosphereRadius > b.Radius) { float ar = (float)(cam.F * b.AtmosphereRadius / d); if (ar > r + 2 && ar < 6000) Draw.Ring(_o, sx, sy, ar, Hc(new Rgba(120, 170, 220, 70))); }
                float shown = Math.Max(r, 5f);
                if (!overPicture || r < 6)
                {
                    if (r < 4000)
                    {
                        Rgba g = EyeStyle.Ground(b.PlanetMat == Mat.Unknown ? Mat.Rock : b.PlanetMat);
                        Draw.Circle(_o, sx, sy, shown, Hc(g.Scaled(0.30)));
                        // The lit side toward the sun, by its direction across the screen.
                        float ox = 0, oy = 0;
                        if (sun.LengthSq() > 0.5) { ox = (float)V3.Dot(sun, cam.Right); oy = -(float)V3.Dot(sun, cam.Up); }
                        float lit = shown * 0.82f;
                        Draw.Circle(_o, sx + ox * (shown - lit), sy + oy * (shown - lit), lit, Hc(g.Scaled(0.85)));
                    }
                }
                else Draw.Ring(_o, sx, sy, shown + 2, Hc(Ink.WithAlpha(90)));
                bool focus = map.FocusKind == SysMarkKind.Body && map.FocusId == b.Id;
                bool dest = map.HasDest && map.DestKind == SysMarkKind.Body && map.DestId == b.Id;
                if (focus || dest) Draw.Ring(_o, sx, sy, shown + 6, Hc(dest ? new Rgba(255, 220, 90) : Ink));
                // Name, and below it the ore found there.
                float ly = sy + Math.Min(shown, 260) + _pad * 0.5f;
                if (EyeScene.InLens(lens, sx, ly, 0)) T(sx, ly, Up(b.Name), Hc(Ink), Align.Center);
                if (oreBy != null)
                    foreach (var kv in oreBy)
                        if (kv.Key == b.Name && kv.Value.Count > 0)
                        {
                            float ox = sx - (Math.Min(3, kv.Value.Count) * _cw * 10) / 2;
                            for (int i = 0; i < kv.Value.Count && i < 3; i++)
                            {
                                Rgba oc = OreSurvey.ColorOf(kv.Value[i].Key);
                                Draw.Rect(_o, ox + _lh * 0.25f, ly + _lh * 1.65f, _lh * 0.4f, _lh * 0.4f, (float)(Math.PI / 4), Hc(oc));
                                T(ox + _lh * 0.6f, ly + _lh * 1.15f, EyeSettings.Clip(Up(kv.Value[i].Key), 8), Hc(oc), Align.Left);
                                ox += _cw * 10;
                            }
                        }
                map.Markers.Add(new SysMarker { Kind = SysMarkKind.Body, X = sx, Y = sy, R = Math.Min(shown, 400), Id = b.Id, At = b.Position, Name = b.Name });
            }
        }

        // ---- sightings, sites, GPS ------------------------------------------

        void SightingDots(EyeWorld w, OrbitCamera cam, SystemMap map, Lens lens)
        {
            var all = map.History.All;
            int step = all.Count > MaxSysSightings ? (all.Count + MaxSysSightings - 1) / MaxSysSightings : 1;
            for (int i = all.Count - 1; i >= 0; i -= step)
            {
                var sg = all[i];
                float sx, sy; double d;
                if (!cam.Project(sg.P, out sx, out sy, out d) || !EyeScene.InLens(lens, sx, sy, 0)) continue;
                double age = Math.Max(0, w.SessionSeconds - sg.T) / Sightings.KeepSec;
                int a = (int)(40 + 180 * (1 - Math.Min(1, age)));
                Draw.Rect(_o, sx, sy, 4, 4, (float)(Math.PI / 4), Hc(Rec.WithAlpha(a)));
                LastSysSightings++;
            }
        }

        void EncounterMarks(EyeWorld w, OrbitCamera cam, SystemMap map, Lens lens)
        {
            foreach (var e in w.Encounters)
            {
                float sx, sy; double d;
                if (!cam.Project(e.Position, out sx, out sy, out d) || !EyeScene.InLens(lens, sx, sy, 0)) continue;
                float r = _lh * 0.55f;
                Draw.Ring(_o, sx, sy, r, Hc(EncColor));
                Draw.Ring(_o, sx, sy, r * 0.6f, Hc(EncColor.WithAlpha(150)));
                T(sx + r + _pad * 0.3f, sy - _lh * 0.5f, "E " + EyeSettings.Clip(Up(e.Site.Length > 0 ? e.Site : e.Rule), 18), Hc(EncColor), Align.Left);
                map.Markers.Add(new SysMarker { Kind = SysMarkKind.Encounter, X = sx, Y = sy, R = r, Id = e.Id, At = e.Position, Name = e.Site.Length > 0 ? e.Site : e.Rule });
                LastSysMarks++;
            }
        }

        void WaypointMarks(EyeWorld w, OrbitCamera cam, SystemMap map, Lens lens)
        {
            for (int i = 0; i < w.Waypoints.Count; i++)
            {
                var g = w.Waypoints[i];
                float sx, sy; double d;
                if (!cam.Project(g.Position, out sx, out sy, out d) || !EyeScene.InLens(lens, sx, sy, 0)) continue;
                float r = _lh * 0.45f;
                Rgba c = g.Color.A == 0 ? Ink : g.Color.WithAlpha(255);
                Draw.Rect(_o, sx, sy, r * 1.4f, r * 1.4f, (float)(Math.PI / 4), Hc(c.WithAlpha(90)));
                Draw.Rect(_o, sx, sy, r * 0.6f, r * 0.6f, (float)(Math.PI / 4), Hc(c));
                T(sx + r + _pad * 0.3f, sy - _lh * 0.5f, EyeSettings.Clip(Up(g.Name), 16), Hc(c), Align.Left);
                map.Markers.Add(new SysMarker { Kind = SysMarkKind.Waypoint, X = sx, Y = sy, R = r, Id = -1000 - i, At = g.Position, Name = g.Name });
                LastSysMarks++;
            }
        }

        void BookmarkMarks(OrbitCamera cam, SystemMap map, Lens lens)
        {
            if (_ui == null) return;
            for (int i = 0; i < _ui.Marks.Length; i++)
            {
                if (!_ui.Marks[i].Set) continue;
                float sx, sy; double d;
                if (!cam.Project(_ui.Marks[i].Focus, out sx, out sy, out d) || !EyeScene.InLens(lens, sx, sy, 0)) continue;
                float r = _lh * 0.4f;
                Draw.Rect(_o, sx, sy, r * 1.6f, r * 1.6f, 0, Hc(new Rgba(255, 220, 90, 70)));
                T(sx, sy - _lh * 0.5f, "B" + (i + 1), Hc(new Rgba(255, 220, 90)), Align.Center);
                map.Markers.Add(new SysMarker { Kind = SysMarkKind.Bookmark, X = sx, Y = sy, R = r, Id = -2000 - i, At = _ui.Marks[i].Focus, Name = "B" + (i + 1) });
            }
        }

        // ---- ships, stations, engineers (clustered) ----------------------------

        class Clu { public float X, Y; public int N; public Contact First; public Relation Worst; public V3 Sum; public readonly List<V3> P = new List<V3>(); }

        static int Rank(Relation r)
        {
            switch (r) { case Relation.Hostile: return 5; case Relation.Self: return 4; case Relation.Own: return 3; case Relation.Friend: return 2; case Relation.Neutral: return 1; }
            return 0;
        }

        void ContactMarks(EyeWorld w, OrbitCamera cam, SystemMap map, Lens lens, bool owners, bool enc)
        {
            var encGrids = new HashSet<long>();
            if (enc) foreach (var e in w.Encounters) foreach (var g in e.Grids) encGrids.Add(g);
            var list = new List<Contact>();
            foreach (var c in w.Contacts)
            {
                if (c == null || !c.Position.IsFinite()) continue;
                if (c.Kind != ContactKind.Ship && c.Kind != ContactKind.Station && c.Kind != ContactKind.Character) continue;
                if (c.Kind == ContactKind.Character && cam.Distance > 60000) continue;    // engineers only when zoomed in
                list.Add(c);
            }
            // Self and hostiles first so they head their clusters.
            list.Sort((a, b) => Rank(b.Rel).CompareTo(Rank(a.Rel)));
            var clus = new List<Clu>();
            float join = _lh * 1.3f;
            foreach (var c in list)
            {
                float sx, sy; double d;
                if (!cam.Project(c.Position, out sx, out sy, out d) || !EyeScene.InLens(lens, sx, sy, 0)) continue;
                Clu hit = null;
                foreach (var k in clus) { float dx = k.X - sx, dy = k.Y - sy; if (dx * dx + dy * dy < join * join) { hit = k; break; } }
                if (hit == null) { hit = new Clu { X = sx, Y = sy, First = c, Worst = c.Rel }; clus.Add(hit); }
                hit.N++; hit.Sum = hit.Sum + c.Position; hit.P.Add(c.Position);
                if (Rank(c.Rel) > Rank(hit.Worst)) hit.Worst = c.Rel;
            }
            foreach (var k in clus)
            {
                Rgba col = Hc(RelColor(k.Worst));
                if (k.N == 1)
                {
                    var c = k.First;
                    float r = _lh * 0.42f;
                    if (owners && SystemMap.IsHolding(c))
                    {
                        Rgba fc = c.FactionColor.A > 0 ? c.FactionColor : col;
                        Draw.Rect(_o, k.X, k.Y, r * 2.6f, r * 2.6f, 0, Hc(fc.WithAlpha(70)));
                    }
                    if (c.Kind == ContactKind.Station) Draw.Rect(_o, k.X, k.Y, r * 1.5f, r * 1.5f, 0, col);
                    else if (c.Kind == ContactKind.Character) Draw.Circle(_o, k.X, k.Y, r * 0.5f, col);
                    else Draw.Triangle(_o, k.X, k.Y, r * 1.6f, r * 1.8f, HeadingOnScreen(c, cam), col);
                    bool dest = map.HasDest && map.DestKind == SysMarkKind.Contact && map.DestId == c.Id;
                    if (dest) Draw.Ring(_o, k.X, k.Y, r * 2.2f, Hc(new Rgba(255, 220, 90)));
                    if (c.Rel == Relation.Self || c.Rel == Relation.Hostile || c.Rel == Relation.Own || dest || cam.Distance < 200000)
                        T(k.X + r * 1.6f, k.Y - _lh * 0.5f, Named(c, 18) + (encGrids.Contains(c.Id) ? "  E" : ""), col, Align.Left);
                    else if (encGrids.Contains(c.Id)) T(k.X + r * 1.6f, k.Y - _lh * 0.5f, "E", Hc(EncColor), Align.Left);
                    map.Markers.Add(new SysMarker { Kind = SysMarkKind.Contact, X = k.X, Y = k.Y, R = r, Id = c.Id, At = c.Position, Name = c.Name });
                    LastSysMarks++;
                }
                else
                {
                    float r = _lh * 0.75f;
                    Draw.Circle(_o, k.X, k.Y, r, Hc(new Rgba(4, 10, 14, 220)));
                    Draw.Ring(_o, k.X, k.Y, r, col);
                    T(k.X, k.Y - _lh * 0.5f, k.N.ToString(), col, Align.Center);
                    V3 mid = k.Sum * (1.0 / k.N); double span = 0;
                    foreach (var p in k.P) span = Math.Max(span, (p - mid).Length());
                    map.Markers.Add(new SysMarker { Kind = SysMarkKind.Cluster, X = k.X, Y = k.Y, R = r, Id = 0, At = mid, Name = k.N + " CONTACTS", Count = k.N, Span = span });
                    LastSysClusters++;
                }
            }
        }

        static float HeadingOnScreen(Contact c, OrbitCamera cam)
        {
            V3 f = c.Velocity.Length() > 2 ? c.Velocity : c.Forward;
            if (f.LengthSq() < 1e-6) return 0;
            double x = V3.Dot(f, cam.Right), y = V3.Dot(f, cam.Up);
            return (float)Math.Atan2(x, y);
        }

        // ---- the route ----------------------------------------------------------

        void RouteLine(OrbitCamera cam, SystemMap map, Lens lens)
        {
            var r = map.Route;
            var pts = new List<V3> { r.From };
            pts.AddRange(r.Points);
            Rgba c = Hc(new Rgba(255, 220, 90));
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                // Sub-steps, so a long leg bends right under perspective and clips at the view.
                float lx = 0, ly = 0; bool have = false;
                for (int k = 0; k <= 24; k++)
                {
                    V3 p = pts[i] + (pts[i + 1] - pts[i]) * (k / 24.0);
                    float sx, sy; double d;
                    if (!cam.Project(p, out sx, out sy, out d)) { have = false; continue; }
                    bool inL = EyeScene.InLens(lens, sx, sy, 0);
                    if (have && inL && (k % 2 == 1)) Draw.Line(_o, lx, ly, sx, sy, 2.4f, c);   // dashed
                    lx = sx; ly = sy; have = inL;
                }
            }
            for (int i = 0; i < r.Points.Count; i++)
            {
                float sx, sy; double d;
                if (cam.Project(r.Points[i], out sx, out sy, out d) && EyeScene.InLens(lens, sx, sy, 0)) Draw.Ring(_o, sx, sy, _lh * 0.35f, c);
            }
            for (int i = 0; i < r.Dangers.Count && i < 12; i++)
            {
                var dg = r.Dangers[i];
                float sx, sy; double d;
                if (!cam.Project(dg.At, out sx, out sy, out d) || !EyeScene.InLens(lens, sx, sy, 0)) continue;
                Rgba dc = Hc(DangerColor(dg.Kind));
                Draw.Triangle(_o, sx, sy, _lh * 0.9f, _lh * 0.8f, 0, dc);
                T(sx, sy - _lh * 1.6f, (i + 1).ToString(), dc, Align.Center);
            }
        }

        static Rgba DangerColor(string kind)
        {
            switch (kind)
            {
                case "hostile": case "history": return new Rgba(255, 85, 70);
                case "asteroid": case "impact": return new Rgba(255, 190, 60);
                case "encounter": return EncColor;
            }
            return EdgeColor;
        }

        // ---- panels ---------------------------------------------------------------

        void TopBar(EyeWorld w, EyeSettings s, Viewport vp, OrbitCamera cam, SystemMap map, bool hist, bool ore, bool owners, bool enc)
        {
            float h = _lh * 2.2f, y0 = vp.Y, y1 = vp.Y + h;
            Draw.Rect(_o, vp.X + vp.W / 2, (y0 + y1) / 2, vp.W, h, 0, PanelBg);
            Draw.Rect(_o, vp.X + vp.W / 2, y1, vp.W, 1.5f, 0, Border);
            if (_ui != null) _ui.AddRegion(vp.X, y0, vp.X + vp.W, y1, UiAction.None, 0, 0);
            float x = vp.X + _pad, ty = (y0 + y1 - _lh) / 2;
            T(x, ty, "SYSTEM MAP", Ink, Align.Left);
            x += _cw * 12;
            T(x, ty, "> " + EyeSettings.Clip(Up(map.FocusName), 16), map.FocusKind == SysMarkKind.None ? Dim : new Rgba(255, 255, 255), Align.Left);
            x += _cw * 20;
            // Scale: what a fifth of the view spans at the focus.
            double span = cam.MetresPerPixelAtTarget * vp.W * 0.2;
            Draw.Rect(_o, x + _cw * 3, y1 - _lh * 0.5f, _cw * 6, 2, 0, Dim);
            T(x, ty, Metres(span) + "/5", Dim, Align.Left);
            x += _cw * 11;
            if (_ui == null) return;
            float bh = h - _pad * 0.8f, by0 = y0 + _pad * 0.4f, by1 = by0 + bh, g = _pad * 0.4f;
            string[] lab = { "FIT", "-", "+", "HIST", "ORE", "OWN", "ENC" };
            float[] wd = { 5, 3, 3, 6, 5, 5, 5 };
            float total = 0; foreach (var f in wd) total += f * _cw + g;
            float bx = Math.Max(x, vp.X + vp.W - _pad - total);
            for (int i = 0; i < lab.Length; i++)
            {
                float bw = wd[i] * _cw;
                switch (i)
                {
                    case 0: Button(bx, by0, bx + bw, by1, lab[i], UiAction.SysFit, 0, 0, map.FocusKind == SysMarkKind.None); break;
                    case 1: Button(bx, by0, bx + bw, by1, lab[i], UiAction.ZoomOut, 0, 0, false); break;
                    case 2: Button(bx, by0, bx + bw, by1, lab[i], UiAction.ZoomIn, 0, 0, false); break;
                    case 3: if (s.MapHistory) Button(bx, by0, bx + bw, by1, lab[i], UiAction.SysLayer, 1, 0, hist); break;
                    case 4: if (s.MapOre) Button(bx, by0, bx + bw, by1, lab[i], UiAction.SysLayer, 2, 0, ore); break;
                    case 5: if (s.MapOwners) Button(bx, by0, bx + bw, by1, lab[i], UiAction.SysLayer, 4, 0, owners); break;
                    case 6: if (s.MapEncounters) Button(bx, by0, bx + bw, by1, lab[i], UiAction.SysLayer, 8, 0, enc); break;
                }
                bx += bw + g;
            }
        }

        void RoutePanelSys(Viewport vp, SystemMap map, EyeWorld w)
        {
            var r = map.Route;
            float pw = Math.Min(vp.W * 0.36f, _cw * 40), x1 = vp.X + vp.W - _pad, x0 = x1 - pw;
            float y0 = vp.Y + _lh * 2.2f + _pad;
            int rows = 7 + Math.Min(10, r.Dangers.Count);
            float y1 = Math.Min(vp.Y + vp.H - _pad - _lh * 2, y0 + _lh * 1.7f + rows * _lh * 1.2f + _lh * 2.4f);
            Panel(x0, y0, x1, y1, "ROUTE");
            if (_ui != null) _ui.AddRegion(x0, y0, x1, y1, UiAction.None, 0, 0);
            float x = x0 + _pad, vx = x0 + _cw * 11, y = y0 + _lh * 1.7f;
            Rgba gold = new Rgba(255, 220, 90);
            T(x, y, EyeSettings.Clip(Up(r.Dest), 26), gold, Align.Left); y += _lh * 1.3f;
            if (!r.Valid) { T(x, y, "NO ROUTE", Dim, Align.Left); return; }
            KVs(x, vx, ref y, "DISTANCE", Metres(r.DistanceM));
            if (r.FromBase)
            {
                // A static base does not fly: distance and dangers only; GPS still works.
                KVs(x, vx, ref y, "FROM", "BASE (STATIC)");
                KVs(x, vx, ref y, "TIME MAX", "SHIP @" + r.SpeedLimit.ToString("0") + (r.SpeedLimitKnown ? "" : "?") + " " + SystemMap.Duration(r.EtaMaxSec));
            }
            else
            {
                KVs(x, vx, ref y, "TIME NOW", r.DockedTo.Length > 0 ? "DOCKED" : r.EtaNowSec > 0 ? SystemMap.Duration(r.EtaNowSec) : "NOT CLOSING");
                KVs(x, vx, ref y, "TIME MAX", SystemMap.Duration(r.EtaMaxSec) + " @" + r.SpeedLimit.ToString("0") + (r.SpeedLimitKnown ? "" : "?"));
            }
            string h2;
            if (r.FromBase) h2 = "BASE: NO FUEL PLAN";
            else if (r.H2NeedL < 0) h2 = w.H2LitresPerNs < 0 ? "NO H2 THRUST" : "NO MASS DATA";
            else h2 = Litres(r.H2NeedL) + (r.H2HaveL >= 0 ? " / " + Litres(r.H2HaveL) : "") + (r.H2Measured ? "" : " EST");
            Rgba hc = r.H2NeedL >= 0 && r.H2HaveL >= 0 && r.H2NeedL > r.H2HaveL ? Rec : Ink;
            T(x, y, "HYDROGEN", Dim, Align.Left); T(vx, y, h2, hc, Align.Left); y += _lh * 1.2f;
            KVs(x, vx, ref y, "LEGS", r.Points.Count.ToString());
            y += _lh * 0.3f;
            for (int i = 0; i < r.Dangers.Count && i < 10 && y < y1 - _lh * 3.4f; i++)
            {
                var d = r.Dangers[i];
                Rgba dc = DangerColor(d.Kind);
                T(x, y, (i + 1) + " " + EyeSettings.Clip(d.Text, 28), dc, Align.Left);
                T(x1 - _pad, y, Metres(d.AlongM), Dim, Align.Right);
                y += _lh * 1.2f;
            }
            if (r.Dangers.Count == 0) { T(x, y, "NOTHING NEAR THE ROUTE", Dim, Align.Left); }
            if (_ui == null) return;
            float bh = _lh * 1.7f, by1 = y1 - _pad * 0.6f, by0 = by1 - bh, g = _pad * 0.5f, bw = (pw - 2 * _pad - 2 * g) / 3;
            Button(x, by0, x + bw, by1, "GPS", UiAction.SysGps, 0, 0, false);
            if (!r.FromBase) Button(x + bw + g, by0, x + 2 * bw + g, by1, "FLY", UiAction.SysFly, 0, 0, false);
            Button(x + 2 * (bw + g), by0, x + 3 * bw + 2 * g, by1, "CLEAR", UiAction.SysClear, 0, 0, false);
        }

        static string Litres(double l) { return l >= 1e6 ? (l / 1e6).ToString("0.0") + "ML" : l >= 1000 ? (l / 1000).ToString("0.0") + "KL" : l.ToString("0") + "L"; }

        void KVs(float x, float vx, ref float y, string k, string v)
        {
            T(x, y, k, Dim, Align.Left); T(vx, y, v, Ink, Align.Left); y += _lh * 1.2f;
        }

        /// <summary>Left column (HD): holdings by owner and ore found, per body.</summary>
        void LedgerPanel(EyeWorld w, Viewport vp, SystemMap map, List<KeyValuePair<string, List<KeyValuePair<string, int>>>> holdings, List<KeyValuePair<string, List<KeyValuePair<string, int>>>> oreBy)
        {
            float x0 = vp.X + _pad, x1 = x0 + Math.Min(vp.W * 0.24f, _cw * 26), y0 = vp.Y + _lh * 2.2f + _pad, y1 = vp.Y + vp.H - _lh * 2.4f;
            Panel(x0, y0, x1, y1, "HOLDINGS / ORE");
            if (_ui != null) _ui.AddRegion(x0, y0, x1, y1, UiAction.None, 0, 0);
            float x = x0 + _pad, y = y0 + _lh * 1.7f;
            var names = new List<string>();
            if (holdings != null) foreach (var kv in holdings) if (!names.Contains(kv.Key)) names.Add(kv.Key);
            if (oreBy != null) foreach (var kv in oreBy) if (!names.Contains(kv.Key)) names.Add(kv.Key);
            names.Sort(string.CompareOrdinal);
            if (names.Count == 0) { T(x, y, "NOTHING HELD OR SURVEYED", Dim, Align.Left); return; }
            foreach (var n in names)
            {
                if (y > y1 - _lh * 2) break;
                T(x, y, EyeSettings.Clip(Up(n), 20), Ink, Align.Left); y += _lh * 1.15f;
                if (holdings != null)
                    foreach (var kv in holdings)
                        if (kv.Key == n)
                            for (int i = 0; i < kv.Value.Count && i < 4 && y < y1 - _lh; i++) { T(x + _cw, y, EyeSettings.Clip(kv.Value[i].Key, 10), Dim, Align.Left); T(x1 - _pad, y, kv.Value[i].Value + " HELD", Dim, Align.Right); y += _lh * 1.1f; }
                if (oreBy != null)
                    foreach (var kv in oreBy)
                        if (kv.Key == n)
                            for (int i = 0; i < kv.Value.Count && i < 4 && y < y1 - _lh; i++) { Rgba oc = OreSurvey.ColorOf(kv.Value[i].Key); T(x + _cw, y, EyeSettings.Clip(Up(kv.Value[i].Key), 10), oc, Align.Left); T(x1 - _pad, y, kv.Value[i].Value + " CELLS", Dim, Align.Right); y += _lh * 1.1f; }
                y += _lh * 0.3f;
            }
        }
    }
}
