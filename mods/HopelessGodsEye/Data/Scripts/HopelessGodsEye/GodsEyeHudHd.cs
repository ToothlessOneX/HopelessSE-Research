// GodsEyeHudHd - the layout for high-resolution screens (2048 and up). PURE.
//
// A 512-pixel screen only has room for a lens and a few lines around it. An
// HD screen has room for the whole console, so it gets one:
//
//   +------------------------------------------------------------------+
//   | GOD'S EYE VIEW     ORBITAL SURVEY // FEED 1234 // FLIR   REC clock |
//   +-----------+------------------------------------+-----------------+
//   | SUBJECT   |                                    | CONTACTS        |
//   |  details  |              the lens              |  [ALL][SHIPS].. |
//   | CONTROLS  |   (compass ring, lock, name tags)  |  rows - touch   |
//   |  buttons  |                                    |  one to lock it |
//   | LOCATION  |                                    |                 |
//   +-----------+------------------------------------+-----------------+
//   | status          [NORMAL] [CRT] [NVG] [FLIR] [NOIR]   [IRONBOW]... |
//   +------------------------------------------------------------------+
//
// A square HD screen folds the contacts into the left column. Every button
// and row registers a touch region (UiState.AddRegion).

using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public partial class EyeHud
    {
        static readonly Rgba PanelSolid = new Rgba(6, 13, 17, 240), PanelGlass = new Rgba(4, 10, 14, 150);
        /// <summary>Panels let the live picture show through (feed mode).</summary>
        public bool Translucent;
        Rgba PanelBg { get { return Translucent ? PanelGlass : PanelSolid; } }
        static readonly Rgba Border = new Rgba(32, 78, 88);
        static readonly Rgba BtnBg = new Rgba(9, 22, 28);
        static readonly Rgba BtnHover = new Rgba(22, 62, 72);

        UiState _ui;
        float _pad;

        void PaintHd(List<EyeSprite> o, EyeWorld w, EyeSettings s, Viewport vp, Lens lens, OrbitCamera cam, ViewPlan plan, UiState ui)
        {
            _ui = ui;
            float lineH = vp.LineH > 1 ? vp.LineH : 30f;
            float px = vp.H / 80f;
            _small = px / lineH;
            _big = px * 2.2f / lineH;
            _cw = (vp.CharW > 0 ? vp.CharW : lineH * 0.6f) * _small;
            _lh = lineH * _small;
            _pad = px * 0.8f;

            Overlays(w, s, lens, cam, plan);
            ExtraOverlays(w, s, lens, cam, plan);
            WorldOverlays(w, s, lens, cam, plan);
            if (!Sky && !OnWall) Compass(lens, cam, plan);
            if (s.MiniMap && !_ui.Cinema) MiniMap(lens, plan, cam);
            CollisionBanner(w, lens, plan);
            _lockRect = null;
            if (plan.Target != null) Lock(w, s, lens, cam, plan);
            Tags(w, s, lens, cam, plan);
            if (_ui.Paused) T(lens.Cx, lens.Y0 > 0 ? lens.Y0 + _lh : lens.Cy - lens.R, "PICTURE PAUSED", Rec, Align.Center);
            if (_ui.Cinema)
            {
                // Letterbox and nothing else: the picture, the lock, the tags.
                float bar = vp.H * 0.11f;
                Draw.Rect(o, vp.X + vp.W / 2, vp.Y + bar / 2, vp.W, bar, 0, new Rgba(0, 0, 0));
                Draw.Rect(o, vp.X + vp.W / 2, vp.Y + vp.H - bar / 2, vp.W, bar, 0, new Rgba(0, 0, 0));
                string title = plan.Target != null ? EyeSettings.Clip(EyeSettings.Ascii(plan.Target.Name).ToUpperInvariant(), 30) : "";
                T(vp.X + vp.W / 2, vp.Y + vp.H - bar / 2 - _lh * 0.5f, title, Ink, Align.Center);
                T(vp.X + vp.W - _pad * 2, vp.Y + bar / 2 - _lh * 0.5f, "TOUCH TO EXIT", Faint, Align.Right);
                return;
            }
            if (!s.Hud) { Timeline(w, lens); RoutePanel(lens); SurveyLegend(lens); Tooltip(lens, cam, plan); ClickFeedback(); Cursor(lens); return; }

            float x0 = vp.X, x1 = vp.X + vp.W, y0 = vp.Y, y1 = vp.Y + vp.H;
            float topB = y0 + lens.TopH, dockT = y1 - lens.DockH;

            // ---- top bar ----
            Draw.Rect(o, vp.X + vp.W / 2, y0 + lens.TopH / 2, vp.W, lens.TopH, 0, PanelBg);
            Draw.Rect(o, vp.X + vp.W / 2, topB, vp.W, 2, 0, Border);
            Logo(x0 + _pad * 1.5f, y0 + (lens.TopH - _lh * 1.7f) / 2);
            // What the screen stands on leads the title: BASE ALPHA / SHIP KESTREL (DOCKED AT ...).
            string home = Intel.HomeLine(w, Math.Max(12, (int)(vp.W * 0.42f / Math.Max(1f, _cw)) - 22));
            T(vp.X + vp.W / 2, y0 + (lens.TopH - _lh) / 2,
              (home.Length > 0 ? home : "ORBITAL SURVEY") + " // FEED " + FeedNo(w) + " // " + EyeSettings.ModeName(s.Mode), Ink, Align.Center);
            string clock = w.Utc.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "Z";
            float cy = y0 + (lens.TopH - _lh) / 2;
            T(x1 - _pad * 1.5f, cy, clock, Rec, Align.Right);
            if (((int)w.SessionSeconds) % 2 == 0) Draw.Circle(o, x1 - _pad * 1.5f - _cw * (clock.Length + 1.3f), cy + _lh * 0.5f, _lh * 0.3f, Rec);

            // ---- left column ----
            float lx0 = x0 + _pad, lx1 = x0 + lens.LeftW - _pad;
            float ly = topB + _pad;
            float subjH = lens.Wide ? Math.Min(0.36f * (dockT - topB), _lh * 21f) : Math.Min(0.22f * (dockT - topB), _lh * 15f);
            Subject(w, plan, lx0, ly, lx1, ly + subjH);
            ly += subjH + _pad;
            float ctrlH = _lh * 1.7f + ControlRows * (_lh * 1.8f + _pad * 0.6f) + _pad * 0.6f;   // title + the rows of buttons
            Controls(lx0, ly, lx1, ly + ctrlH);
            ly += ctrlH + _pad;
            float locH = lens.Wide ? _lh * 13.2f : _lh * 11.2f;
            LocationPanel(w, s, cam, plan, lx0, ly, lx1, ly + locH);
            ly += locH + _pad;
            if (!lens.Wide && s.Contacts && dockT - _pad - ly > _lh * 6)
            {
                // Square screens: the contact list comes first; events only with room to spare.
                float room = dockT - _pad - ly;
                float split = room > _lh * 26 ? room - _lh * 9 : room;
                ContactsPanel(w, plan, lx0, ly, lx1, ly + split);
                if (split < dockT - _pad - ly) EventsPanel(w, lx0, ly + split + _pad, lx1, dockT - _pad);
            }

            // ---- right column (wide only): contacts above, events below ----
            if (lens.Wide && s.Contacts)
            {
                float rx0 = x1 - lens.RightW + _pad, ry0 = topB + _pad, ry1 = dockT - _pad;
                float split = (ry1 - ry0) * 0.62f;
                ContactsPanel(w, plan, rx0, ry0, x1 - _pad, ry0 + split);
                EventsPanel(w, rx0, ry0 + split + _pad, x1 - _pad, ry1);
            }

            // ---- dock ----
            Draw.Rect(o, vp.X + vp.W / 2, dockT + lens.DockH / 2, vp.W, lens.DockH, 0, PanelBg);
            Draw.Rect(o, vp.X + vp.W / 2, dockT, vp.W, 2, 0, Border);
            Dock(w, s, lens, x0, dockT, x1, y1);

            if (s.Problems.Count > 0)
                T(lens.Cx, lens.Cy + lens.R - _lh * 2, "CUSTOM DATA: " + s.Problems[0], Rec, Align.Center);
            Timeline(w, lens);
            RoutePanel(lens);
            SurveyLegend(lens);
            Keyboard(lens);
            Tooltip(lens, cam, plan);
            ClickFeedback();
            Cursor(lens);
        }

        // ---- panels ---------------------------------------------------

        void Panel(float x0, float y0, float x1, float y1, string title)
        {
            Draw.Rect(_o, (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, y1 - y0, 0, PanelBg);
            Draw.Rect(_o, (x0 + x1) / 2, y0, x1 - x0, 2, 0, Border);
            Draw.Rect(_o, (x0 + x1) / 2, y1, x1 - x0, 1.5f, 0, Faint);
            Draw.Rect(_o, x0, (y0 + y1) / 2, 1.5f, y1 - y0, 0, Faint);
            Draw.Rect(_o, x1, (y0 + y1) / 2, 1.5f, y1 - y0, 0, Faint);
            T(x0 + _pad, y0 + _pad * 0.6f, title, Dim, Align.Left);
        }

        void Subject(EyeWorld w, ViewPlan plan, float x0, float y0, float x1, float y1)
        {
            Panel(x0, y0, x1, y1, "SUBJECT");
            float x = x0 + _pad, y = y0 + _pad * 0.6f + _lh * 1.4f;
            var t = plan.Target;
            int cols = Math.Max(6, (int)((x1 - x0 - 2 * _pad) / (_cw * 1.6f)));
            if (t == null) { T(x, y, "NO CONTACT IN RANGE", Dim, Align.Left); return; }
            Rgba c = RelColor(t.Rel);
            Draw.Text(_o, x, y, EyeSettings.Clip(EyeSettings.Ascii(t.Name).ToUpperInvariant(), cols), _small * 1.6f, c, Align.Left);
            y += _lh * 1.9f;
            T(x, y, Kind(t) + " / " + RelName(t), Dim, Align.Left);
            y += _lh * 1.5f;
            float kx = x, vx = x + _cw * 13;
            double alt;
            string altS = GroundAltitude(w, plan, out alt) ? Metres(alt) : (w.Planet.Valid ? Metres(Math.Max(0, (t.Position - w.Planet.Center).Length() - w.Planet.Radius)) : "--");
            KV(kx, vx, ref y, "DISTANCE", t.Rel == Relation.Self ? "HERE" : Metres((t.Position - w.ScreenPosition).Length()));
            if (t.Kind == ContactKind.Station) KV(kx, vx, ref y, "MOTION", "STATIC");   // a static grid cannot move: no speed or heading
            else
            {
                KV(kx, vx, ref y, "SPEED", t.Velocity.Length().ToString("0.0") + " M/S");
                KV(kx, vx, ref y, "HEADING", Heading(t, plan).ToString("000") + Deg);
            }
            KV(kx, vx, ref y, "ALTITUDE", altS);
            if (t.Shape != null && y + _lh < y1) KV(kx, vx, ref y, "BLOCK CELLS", t.Shape.Cells.Count.ToString());
            if (t.Approach.Valid && y + _lh < y1)
            {
                KV(kx, vx, ref y, t.Approach.Closing >= 0 ? "CLOSING" : "OPENING", Math.Abs(t.Approach.Closing).ToString("0") + " M/S");
                if (t.Approach.Tcpa > 0 && y + _lh < y1) KV(kx, vx, ref y, "CPA", Metres(t.Approach.Dcpa) + " IN " + t.Approach.Tcpa.ToString("0") + "S");
            }
            var dt = t.Detail;
            if (dt != null && y + _lh < y1)
            {
                KV(kx, vx, ref y, "BLOCKS", dt.Blocks + (dt.Damaged > 0 ? "  " + dt.Damaged + " DAMAGED" : ""));
                if (y + _lh < y1) KV(kx, vx, ref y, "MASS", dt.MassKg >= 1e6 ? (dt.MassKg / 1e6).ToString("0.0") + " KT" : (dt.MassKg / 1000).ToString("0.0") + " T");
                if (dt.Own && y + _lh < y1) KV(kx, vx, ref y, "POWER", dt.PowerMW.ToString("0.0") + "/" + dt.PowerMaxMW.ToString("0.0") + " MW");
                if (dt.Own && t.Kind != ContactKind.Station && y + _lh < y1) KV(kx, vx, ref y, "THRUST", (dt.ThrustN / 1e6).ToString("0.0") + " MN");
                if (dt.Own && y + _lh < y1) KV(kx, vx, ref y, "CARGO", (dt.CargoFill * 100).ToString("0") + "% FULL");
            }
            var tr = Tracker != null ? Tracker.Get(t.Id) : null;
            if (tr != null && y + _lh < y1)
            {
                double ago = Math.Max(0, w.SessionSeconds - tr.FirstSeen);
                KV(kx, vx, ref y, "TRACKED", ago < 120 ? ago.ToString("0") + " S" : (ago / 60).ToString("0") + " MIN");
                if (t.Kind != ContactKind.Station && y + _lh < y1) KV(kx, vx, ref y, "TOP SPEED", tr.TopSpeed.ToString("0") + " M/S");
                V3 moved = t.Position - tr.FirstPos;
                if (moved.Length() > 20 && y + _lh < y1)
                {
                    V3 up = plan.Up, n = (plan.North - up * V3.Dot(plan.North, up)).Normalized(), e = V3.Cross(n, up).Normalized();
                    double brg = (Math.Atan2(-V3.Dot(moved, e), -V3.Dot(moved, n)) * 180 / Math.PI + 360) % 360;
                    KV(kx, vx, ref y, "CAME FROM", Metres(moved.Length()) + " " + Compass8(brg));
                }
            }
        }

        void KV(float kx, float vx, ref float y, string k, string v)
        {
            T(kx, y, k, Faint, Align.Left);
            T(vx, y, v, Ink, Align.Left);
            y += _lh * 1.25f;
        }

        public const int ControlRows = 10;

        void Controls(float x0, float y0, float x1, float y1)
        {
            Panel(x0, y0, x1, y1, "CONTROL");
            float top = y0 + _lh * 1.7f, h = _lh * 1.8f, gap = _pad * 0.6f;
            float w3 = (x1 - x0 - 2 * _pad - 2 * gap) / 3;
            float bx = x0 + _pad;
            Button(bx, top, bx + w3, top + h, "< PREV", UiAction.Prev, 0, 0, false);
            Button(bx + w3 + gap, top, bx + 2 * w3 + gap, top + h, _ui.AutoCycle ? "AUTO" : "HOLD", UiAction.Auto, 0, 0, _ui.AutoCycle);
            Button(bx + 2 * (w3 + gap), top, bx + 3 * w3 + 2 * gap, top + h, "NEXT >", UiAction.Next, 0, 0, false);
            float top2 = top + h + gap;
            float w2 = (x1 - x0 - 2 * _pad - gap) / 2;
            Button(bx, top2, bx + w2, top2 + h, "ZOOM -", UiAction.ZoomOut, 0, 0, false);
            Button(bx + w2 + gap, top2, bx + 2 * w2 + gap, top2 + h, "ZOOM +", UiAction.ZoomIn, 0, 0, false);
            float top3 = top2 + h + gap;
            double tilt = _ui.HasTilt ? _ui.TiltDeg : -1;
            float w4 = (x1 - x0 - 2 * _pad - 3 * gap) / 4;
            Button(bx, top3, bx + w4, top3 + h, "TOP", UiAction.View, 90, 0, tilt >= 85 && !_ui.SkyView);
            Button(bx + w4 + gap, top3, bx + 2 * w4 + gap, top3 + h, "OBL", UiAction.View, 55, 0, tilt > 30 && tilt < 85 && !_ui.SkyView);
            Button(bx + 2 * (w4 + gap), top3, bx + 3 * w4 + 2 * gap, top3 + h, "LOW", UiAction.View, 25, 0, tilt >= 0 && tilt <= 30 && !_ui.SkyView);
            if (Translucent) Button(bx + 3 * (w4 + gap), top3, bx + 4 * w4 + 3 * gap, top3 + h, "SKY", UiAction.Sky, 0, 0, _ui.SkyView);
            float top4 = top3 + h + gap;
            int[] zm = { 100, 1000, 10000, 200000 };
            string[] zl = { "100M", "1KM", "10KM", "ORBIT" };
            for (int i = 0; i < 4; i++) Button(bx + i * (w4 + gap), top4, bx + i * (w4 + gap) + w4, top4 + h, zl[i], UiAction.ZoomTo, zm[i], 0, false);
            float top5 = top4 + h + gap;
            string[] fl = { "ORBIT", "CHASE", "FIXED" };
            for (int i = 0; i < 3; i++) Button(bx + i * (w3 + gap), top5, bx + i * (w3 + gap) + w3, top5 + h, fl[i], UiAction.Follow, i, 0, (int)_ui.Follow == i);
            float top6 = top5 + h + gap;
            Button(bx, top6, bx + w3, top6 + h, "PAN", UiAction.PanMode, 0, 0, _ui.DragPans);
            Button(bx + w3 + gap, top6, bx + 2 * w3 + gap, top6 + h, "CINE", UiAction.Cinema, 0, 0, _ui.Cinema);
            Button(bx + 2 * (w3 + gap), top6, bx + 3 * w3 + 2 * gap, top6 + h, _ui.Paused ? "RESUME" : "PAUSE", UiAction.Pause, 0, 0, _ui.Paused);
            float top7 = top6 + h + gap;
            Button(bx, top7, bx + w3, top7 + h, _ui.Search.Length > 0 ? "FIND:" + EyeSettings.Clip(_ui.Search, 5) : "SEARCH", UiAction.Search, 0, 0, _ui.SearchOpen || _ui.Search.Length > 0);
            Button(bx + w3 + gap, top7, bx + 2 * w3 + gap, top7 + h, "MEASURE", UiAction.Measure, 0, 0, _ui.Measuring);
            Button(bx + 2 * (w3 + gap), top7, bx + 3 * w3 + 2 * gap, top7 + h, "MARK", UiAction.MarkSave, 0, 0, false);
            float top8 = top7 + h + gap;
            for (int i = 0; i < 3; i++)
                Button(bx + i * (w3 + gap), top8, bx + i * (w3 + gap) + w3, top8 + h, (_ui.Marks[i].Set ? "B" : "b") + (i + 1), UiAction.MarkGo, i, 0, _ui.HasAnchor && _ui.Marks[i].Set && (_ui.Marks[i].Focus - _ui.Anchor).LengthSq() < 1);
            float top9 = top8 + h + gap;
            Button(bx, top9, bx + w3, top9 + h, "BOX", UiAction.Box, 0, 0, _ui.BoxZoom);
            string[] ln = { "ONE", "PIP", "SPLIT" };
            // Layouts need the live picture (plugin); the drawn view (mod) has one picture only.
            if (Translucent) Button(bx + w3 + gap, top9, bx + 2 * w3 + gap, top9 + h, ln[(int)_ui.Layout], UiAction.Layout, (int)Insets.NextLayout(_ui.Layout), 0, _ui.Layout != EyeLayout.Single);
            Button(bx + 2 * (w3 + gap), top9, bx + 3 * w3 + 2 * gap, top9 + h, "SHOW:" + ShowShort(_ui.Show), UiAction.Show, (int)Insets.NextShow(_ui.Show), 0, _ui.Show != ShowFilter.All);
            float top10 = top9 + h + gap;
            Button(bx, top10, bx + w3, top10 + h, "REPLAY", UiAction.Replay, 0, 0, _ui.Replay);
            Button(bx + w3 + gap, top10, bx + 2 * w3 + gap, top10 + h, "ROUTE", UiAction.Route, 0, 0, _ui.Routing);
            Button(bx + 2 * (w3 + gap), top10, bx + 3 * w3 + 2 * gap, top10 + h, "SURVEY", UiAction.Survey, 0, 0, _ui.Surveying);
        }

        static string ShowShort(ShowFilter f)
        {
            switch (f) { case ShowFilter.Own: return "OWN"; case ShowFilter.Friendly: return "FRND"; case ShowFilter.Hostile: return "HOST"; case ShowFilter.Neutral: return "NEUT"; }
            return "ALL";
        }

        void LocationPanel(EyeWorld w, EyeSettings s, OrbitCamera cam, ViewPlan plan, float x0, float y0, float x1, float y1)
        {
            Panel(x0, y0, x1, y1, "LOCATION");
            float x = x0 + _pad, y = y0 + _lh * 1.7f;
            string l1, l2;
            Position(w, plan, out l1, out l2);
            T(x, y, l1, Ink, Align.Left); y += _lh * 1.2f;
            T(x, y, l2, Dim, Align.Left); y += _lh * 1.5f;
            double gsd = cam.MetresPerPixelAtTarget * Math.Max(1, w.CellPx);
            float vx = x + _cw * 13;
            KV(x, vx, ref y, "GSD", gsd.ToString("0.00") + " M");
            KV(x, vx, ref y, "RANGE", Metres(cam.Distance));
            string sun = "--";
            if (w.SunDirection.LengthSq() > 0.5)
                sun = (Math.Asin(Math.Max(-1, Math.Min(1, V3.Dot(w.SunDirection, plan.Up)))) * 180 / Math.PI).ToString("0.0") + Deg + " EL";
            KV(x, vx, ref y, "SUN", sun);
            if (w.GravityG >= 0 && y + _lh < y1) KV(x, vx, ref y, "GRAVITY", w.GravityG.ToString("0.00") + " G");
            if (y + _lh < y1) KV(x, vx, ref y, "WEATHER", string.IsNullOrEmpty(w.Weather) ? "CLEAR" : EyeSettings.Clip(EyeSettings.Ascii(w.Weather).ToUpperInvariant(), 12) + " " + (w.WeatherIntensity * 100).ToString("0") + "%");
            if (_ui != null && _ui.HasCursorGround && y + _lh < y1)
            {
                string c1, c2;
                PositionOf(w, plan, _ui.CursorGround, out c1, out c2);
                KV(x, vx, ref y, "CURSOR", Metres((_ui.CursorGround - plan.Focus).Length()) + " FROM VIEW");
                if (y + _lh < y1) { T(x, y, EyeSettings.Clip(c2, 30), Dim, Align.Left); y += _lh * 1.2f; }
                if (!string.IsNullOrEmpty(w.CursorOre) && y + _lh < y1) KV(x, vx, ref y, "GROUND", EyeSettings.Clip(EyeSettings.Ascii(w.CursorOre).ToUpperInvariant(), 14));
            }
        }

        void ContactsPanel(EyeWorld w, ViewPlan plan, float x0, float y0, float x1, float y1)
        {
            var list = plan.Candidates;
            int total = list != null ? list.Count : 0;
            Panel(x0, y0, x1, y1, "CONTACTS");

            // Filter tabs.
            float top = y0 + _lh * 1.6f, h = _lh * 1.5f, gap = _pad * 0.4f;
            string[] names = { "ALL", "SHIPS", "STATIONS", "PEOPLE" };
            float tw = (x1 - x0 - 2 * _pad - 3 * gap) / 4;
            for (int i = 0; i < 4; i++)
            {
                float bx = x0 + _pad + i * (tw + gap);
                Button(bx, top, bx + tw, top + h, names[i], UiAction.Filter, i, 0, (int)_ui.Filter == i);
            }

            float rowH = _lh * 1.45f;
            float yy = top + h + _pad;
            int fit = Math.Max(1, (int)((y1 - _pad - yy) / rowH));
            int shown = Math.Min(total, fit);
            T(x1 - _pad, y0 + _pad * 0.6f, shown + (total > shown || w.Capped ? "+" : "") + " IN " + Metres(plan.CycleRangeM), Dim, Align.Right);
            int cols = Math.Max(8, (int)((x1 - x0 - 2 * _pad) / _cw));
            for (int i = 0; i < shown; i++)
            {
                var c = list[i];
                bool cur = plan.Target != null && c.Id == plan.Target.Id;
                bool hover = _ui.IsHovering(UiAction.Pick, 0, c.Id);
                if (cur || hover)
                    Draw.Rect(_o, (x0 + x1) / 2, yy + rowH / 2, x1 - x0 - 4, rowH * 0.95f, 0, cur ? new Rgba(22, 58, 66, 235) : new Rgba(14, 36, 42, 235));
                Rgba col = RelColor(c.Rel);
                Draw.Rect(_o, x0 + _pad + _cw * 0.4f, yy + rowH / 2, _cw * 0.5f, rowH * 0.6f, 0, col);
                string dist = c.Rel == Relation.Self ? "HERE" : Metres(c.Distance);
                string kind = c.Kind == ContactKind.Station ? "STN" : c.Kind == ContactKind.Character ? "ENG" : (c.LargeGrid ? "LG" : "SG");
                int nameCols = Math.Max(4, cols - dist.Length - kind.Length - 5);
                if (_tags && c.FactionColor.A > 0) Draw.Rect(_o, x0 + _pad + _cw * 0.95f, yy + rowH / 2, _cw * 0.3f, rowH * 0.6f, 0, c.FactionColor);
                T(x0 + _pad + _cw * 1.4f, yy + (rowH - _lh) / 2, Named(c, nameCols), col, Align.Left);
                T(x1 - _pad - _cw * (dist.Length + 1.5f), yy + (rowH - _lh) / 2, kind, Faint, Align.Right);
                if (Tracker != null && c.Rel != Relation.Self && Tracker.IsNew(c.Id, w.SessionSeconds) && ((int)(w.SessionSeconds * 2)) % 2 == 0)
                    T(x1 - _pad - _cw * (dist.Length + kind.Length + 2.5f), yy + (rowH - _lh) / 2, "NEW", Rec, Align.Right);
                T(x1 - _pad, yy + (rowH - _lh) / 2, dist, Dim, Align.Right);
                _ui.AddRegion(x0, yy, x1, yy + rowH, UiAction.Pick, 0, c.Id);
                yy += rowH;
            }
        }

        void Dock(EyeWorld w, EyeSettings s, Lens lens, float x0, float y0, float x1, float y1)
        {
            float h = lens.DockH * 0.56f, top = y0 + (lens.DockH - h) / 2, gap = _pad * 0.7f;
            float bw = _cw * 9.5f;
            float calW = _cw * 6;
            // Mode buttons centred under the view, FLIR's palette pair to their right,
            // CAL at the far right: shrink the buttons if they would not all fit.
            float right = x1 - _pad * 1.5f - calW - gap;
            // Centred under the whole open view (a split view moves lens.Cx, not this).
            float dcx = x0 + lens.LeftW + (x1 - x0 - lens.LeftW - lens.RightW) / 2;
            Style[] modes = { Style.Normal, Style.Crt, Style.Nvg, Style.Flir, Style.Noir, Style.Sat };
            // Half the mode row, the palette pair and the gaps must fit right of centre.
            bw = Math.Max(_cw * 6f, Math.Min(bw, (right - dcx - (modes.Length + 1) * gap) / (modes.Length / 2f + 2.4f)));
            float total = modes.Length * bw + (modes.Length - 1) * gap;
            float bx = dcx - total / 2;
            for (int i = 0; i < modes.Length; i++)
            {
                Button(bx, top, bx + bw, top + h, EyeSettings.ModeName(modes[i]), UiAction.Mode, (int)modes[i], 0, s.Mode == modes[i]);
                bx += bw + gap;
            }
            if (s.Mode == Style.Flir)
            {
                float px0 = dcx + total / 2 + gap * 3;
                Button(px0, top, px0 + bw * 1.1f, top + h, "IRONBOW", UiAction.Palette, 1, 0, s.Ironbow);
                Button(px0 + bw * 1.1f + gap, top, Math.Min(px0 + bw * 2.4f + gap, right), top + h, "WHITE-HOT", UiAction.Palette, 0, 0, !s.Ironbow);
            }

            Button(x1 - _pad * 1.5f - calW, top, x1 - _pad * 1.5f, top + h, "CAL", UiAction.Calibrate, 0, 0, _ui.CalibrationStep >= 0);
            // Left of the dock, two lines: what the screen costs, and the last touch.
            float sy0 = y0 + lens.DockH / 2 - _lh * 1.1f;
            if (!string.IsNullOrEmpty(w.Status)) T(x0 + _pad * 1.5f, sy0, w.Status, Faint, Align.Left);
            if (!string.IsNullOrEmpty(_ui.LastEvent)) T(x0 + _pad * 1.5f, sy0 + _lh * 1.2f, "TOUCH: " + _ui.LastEvent.ToUpperInvariant(), Faint, Align.Left);
        }

        void Button(float x0, float y0, float x1, float y1, string label, UiAction a, int arg, long id, bool active)
        {
            bool hover = _ui.IsHovering(a, arg, id);
            Rgba fill = active ? new Rgba(96, 200, 210) : hover ? BtnHover : BtnBg;
            Draw.Rect(_o, (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, y1 - y0, 0, fill);
            Rgba edge = hover ? Ink : Border;
            Draw.Rect(_o, (x0 + x1) / 2, y0, x1 - x0, 1.5f, 0, edge);
            Draw.Rect(_o, (x0 + x1) / 2, y1, x1 - x0, 1.5f, 0, edge);
            Draw.Rect(_o, x0, (y0 + y1) / 2, 1.5f, y1 - y0, 0, edge);
            Draw.Rect(_o, x1, (y0 + y1) / 2, 1.5f, y1 - y0, 0, edge);
            T((x0 + x1) / 2, (y0 + y1 - _lh) / 2, label, active ? new Rgba(4, 16, 20) : Ink, Align.Center);
            _ui.AddRegion(x0, y0, x1, y1, a, arg, id);
        }

        /// <summary>Bearing ticks round the rim: every 10 degrees, long every 30,
        /// letters at the four quarters. Each is projected through the real
        /// camera, so under tilt they bunch the way the ground does.</summary>
        void Compass(Lens lens, OrbitCamera cam, ViewPlan plan)
        {
            V3 n = (plan.North - plan.Up * V3.Dot(plan.North, plan.Up)).Normalized();
            V3 e = V3.Cross(n, plan.Up).Normalized();
            string[] letters = { "N", "E", "S", "W" };
            for (int b = 0; b < 36; b++)
            {
                double a = b * Math.PI / 18;
                V3 dir = n * Math.Cos(a) + e * Math.Sin(a);
                float sx, sy; double d;
                if (!cam.Project(plan.Focus + dir * (cam.Distance * 0.5), out sx, out sy, out d)) continue;
                float dx = sx - lens.Cx, dy = sy - lens.Cy;
                float len = (float)Math.Sqrt(dx * dx + dy * dy);
                if (len < 1) continue;
                dx /= len; dy /= len;
                if (lens.Hole.Contains(lens.Cx + dx * (lens.R + 3), lens.Cy + dy * (lens.R + 3))) continue;
                float tick = b % 3 == 0 ? _lh * 0.9f : _lh * 0.45f;
                float r0 = lens.R + 3, r1 = lens.R + 3 + tick;
                Draw.Line(_o, lens.Cx + dx * r0, lens.Cy + dy * r0, lens.Cx + dx * r1, lens.Cy + dy * r1, b % 9 == 0 ? 2.5f : 1.5f, b % 3 == 0 ? Dim : Faint);
                if (b % 9 == 0)
                {
                    float rl = lens.R + 3 + _lh * 1.6f;
                    T(lens.Cx + dx * rl, lens.Cy + dy * rl - _lh / 2, letters[b / 9], b == 0 ? Rec : Ink, Align.Center);
                }
            }
        }

        static string Compass8(double deg)
        {
            string[] n = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
            return n[(int)Math.Round(deg / 45.0) % 8];
        }

        void Cursor(Lens lens)
        {
            if (_ui == null || !_ui.Hover) return;
            float r = _lh * 0.9f;
            bool onTarget = _ui.HoverRegion.Action != UiAction.None;
            Rgba c = onTarget ? new Rgba(255, 255, 255) : Ink;
            Draw.Ring(_o, _ui.HX, _ui.HY, r, c);
            if (onTarget) Draw.Ring(_o, _ui.HX, _ui.HY, r * 0.8f, c);
            Draw.Line(_o, _ui.HX - r * 1.6f, _ui.HY, _ui.HX - r * 0.5f, _ui.HY, 2f, c);
            Draw.Line(_o, _ui.HX + r * 0.5f, _ui.HY, _ui.HX + r * 1.6f, _ui.HY, 2f, c);
            Draw.Line(_o, _ui.HX, _ui.HY - r * 1.6f, _ui.HX, _ui.HY - r * 0.5f, 2f, c);
            Draw.Line(_o, _ui.HX, _ui.HY + r * 0.5f, _ui.HX, _ui.HY + r * 1.6f, 2f, c);
        }
    }
}
