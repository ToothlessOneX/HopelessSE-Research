// GodsEyeScene - the view through the lens. PURE.
//
//   1. black screen and the lens circle
//   2. inside the lens: the ground (ray-cast terrain raster), or a globe, or
//      stars - whatever the camera is pointed at
//   3. asteroids, then ships and stations drawn from their real blocks,
//      depth-sorted and hidden behind hills, then engineers
//   4. bezel, the target lock and name tags (GodsEyeHud.cs draws those and
//      the readouts around the lens)

using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public struct Lens
    {
        public float Cx, Cy, R;
        public bool Wide;
        /// <summary>High-resolution console layout (both sides 900 px or more).</summary>
        public bool Hd;
        public float TopH, DockH, LeftW, RightW;
        /// <summary>Feed mode: the live picture fills the screen and the open
        /// view is the whole area between the panels, not a circle.</summary>
        public bool Full;
        public float X0, Y0, X1, Y1;
        /// <summary>A hole in the open view (the inset picture): not part of the lens.</summary>
        public Box Hole;
    }

    public class EyeScene
    {
        public readonly EyePlanner Planner = new EyePlanner();
        public readonly EyeHud Hud = new EyeHud();
        public readonly UiState Ui = new UiState();
        public readonly Tracker Tracks = new Tracker();
        /// <summary>Ten minutes of where everything was, for REPLAY.</summary>
        public readonly Recorder Recorder = new Recorder();
        public readonly OreSurvey Survey = new OreSurvey();
        public readonly AlarmLogic Alarm = new AlarmLogic();
        /// <summary>Spoken alerts: the adapter takes lines from Voice.Queue.</summary>
        public readonly VoiceLogic Voice = new VoiceLogic();
        /// <summary>The system map (Role=system, and the holo's system view); always updated, for routes and the spoken nav lines.</summary>
        public readonly SystemMap System = new SystemMap();
        public readonly NavWatch Nav = new NavWatch();
        /// <summary>The alarm's edge this frame: +1 raised, -1 cleared, 0 none (the adapter switches blocks).</summary>
        public int AlarmEdge { get; private set; }
        /// <summary>Wall: the leader's latest shot (adapter sets it on the other tiles).</summary>
        public bool HasWallShot;
        public WallShot WallShot;
        /// <summary>Wall leader: the shot this frame, for the adapter to publish.</summary>
        public WallShot LeaderShot { get; private set; }
        public readonly List<EyeEvent> Events = new List<EyeEvent>();
        public const int MaxEvents = 60;
        readonly HashSet<long> _warned = new HashSet<long>();
        long _lastTargetId;
        public EyeScene() { Hud.Tracker = Tracks; Hud.Events = Events; Hud.Recorder = Recorder; Hud.Survey = Survey; }

        public void Log(double time, string text, Relation rel)
        {
            Events.Add(new EyeEvent { Time = time, Text = text, Rel = rel });
            if (Events.Count > MaxEvents) Events.RemoveAt(0);
        }

        /// <summary>Arrivals, departures, new collision warnings and lock changes go to the log.</summary>
        void NoteEvents(EyeWorld w, ViewPlan plan)
        {
            double now = w.SessionSeconds;
            foreach (var id in Tracks.Arrived)
            {
                var t = Tracks.Get(id);
                if (t != null && t.Rel != Relation.Self) Log(now, "IN   " + EyeSettings.Ascii(t.Name).ToUpperInvariant(), t.Rel);
            }
            Tracks.Arrived.Clear();
            foreach (var t in Tracks.Departed) if (t.Rel != Relation.Self) Log(now, "OUT  " + EyeSettings.Ascii(t.Name).ToUpperInvariant(), t.Rel);
            Tracks.Departed.Clear();
            if (plan.Candidates != null)
            {
                var self = Intel.SelfOf(plan.Candidates);
                double sr = self != null ? self.Radius : 0;
                foreach (var c in plan.Candidates)
                {
                    bool hit = Intel.Collision(c, sr);
                    if (hit && _warned.Add(c.Id)) Log(now, "WARN " + EyeSettings.Ascii(c.Name).ToUpperInvariant() + " CPA " + EyeHud.Metres(c.Approach.Dcpa), Relation.Hostile);
                    if (!hit) _warned.Remove(c.Id);
                }
            }
            long tid = plan.Target != null ? plan.Target.Id : 0;
            if (tid != 0 && tid != _lastTargetId) Log(now, "LOCK " + EyeSettings.Ascii(plan.Target.Name).ToUpperInvariant(), plan.Target.Rel);
            _lastTargetId = tid;
        }

        /// <summary>The player's choices on the screen win over Custom Data.</summary>
        public void ApplyUi(EyeSettings s)
        {
            if (Ui.HasMode) s.Mode = Ui.Mode;
            if (Ui.HasPalette) s.Ironbow = Ui.Ironbow;
            if (Ui.HasTilt) s.TiltDeg = Ui.TiltDeg;
            if (Ui.HasLayout) s.Layout = Ui.Layout; else Ui.Layout = s.Layout;
            if (Ui.HasInset) s.Inset = Ui.Inset; else Ui.Inset = s.Inset;
            if (Ui.HasShow) s.Show = Ui.Show; else Ui.Show = s.Show;
            if (!Ui.HasFollow) Ui.Follow = s.Follow;
        }

        /// <summary>The plan's tilt (all choices applied); Custom Data's for an old plan.</summary>
        public static double PlanTilt(ViewPlan plan, EyeSettings s) { return plan.TiltDeg > 0 ? plan.TiltDeg : s.TiltDeg; }

        /// <summary>Pixels within which a click in the view locks the nearest contact.</summary>
        public const float PickRadiusPx = 60f;

        /// <summary>Plan this frame with the player's touch choices applied.</summary>
        /// <summary>The system map is on: Role=system, or a holo showing the system.</summary>
        public bool SystemView(EyeSettings s) { return s.Role == ScreenRole.System || (s.Role == ScreenRole.Holo && HoloSystem(s)); }
        public bool HoloSystem(EyeSettings s) { return Ui.HasHoloSystem ? Ui.HoloSystem : s.HoloSystem; }

        public ViewPlan Plan(EyeWorld w, EyeSettings s)
        {
            ApplyUi(s);
            if (SystemView(s))
            {
                var sp = System.Plan(w, s, Ui);
                if (s.Role == ScreenRole.Holo)
                {
                    // The system hologram turns slowly, seen from low, like the ship hologram.
                    sp.YawRad += w.SessionSeconds * EyeHud.HoloTurnDegPerSec * 0.5 * Math.PI / 180;
                    sp.TiltDeg = Math.Max(5, Math.Min(90, EyeHud.HoloTilt + Ui.TiltOffsetDeg));
                }
                return sp;
            }
            var plan = Planner.Plan(w, s, Ui);
            // REPLAY: the camera goes where the target was.
            if (Ui.Replay && plan.Target != null)
            {
                V3 p;
                if (Recorder.At(Recorder.Get(plan.Target.Id), w.SessionSeconds - Ui.ReplayBack, out p)) plan.Focus = p;
            }
            return plan;
        }

        /// <summary>A wall tile's camera: the leader's view, this screen's piece of it.</summary>
        OrbitCamera WallCamera(ViewPlan plan, EyeWorld w, EyeSettings s, Viewport vp)
        {
            WallShot shot;
            if (s.Wall.Leader)
            {
                shot = Wall.Shot(CameraFor(plan, w, s, 0, 0, 1), s.Mode, s.Ironbow, plan.Target != null ? plan.Target.Id : 0, w.SessionSeconds);
                LeaderShot = shot;
            }
            else if (HasWallShot) shot = WallShot;
            else return CameraFor(plan, w, s, vp.X + vp.W / 2, vp.Y + vp.H / 2, vp.H / 2);
            var c = Wall.Tile(shot, s.Wall, vp.W, vp.H, FovDeg);
            c.Cx += vp.X; c.Cy += vp.Y;
            return c;
        }

        /// <summary>Sky view on: by the SKY button or Role=sky, live picture only.</summary>
        public bool SkyOn(EyeSettings s) { return FeedMode && (Ui.SkyView || s.Role == ScreenRole.Sky); }

        /// <summary>The camera for a plan: the orbit, or the sky camera at the screen.
        /// The adapter's per-frame camera comes from here too, so both agree.</summary>
        public OrbitCamera CameraFor(ViewPlan plan, EyeWorld w, EyeSettings s, float cx, float cy, float halfH)
        {
            if (SkyOn(s))
            {
                V3 up = Insets.LocalUp(w, w.ScreenPosition, null, plan.Up);
                double yaw = (w.SessionSeconds * SkyView.TurnDegPerSec + (Seed % 360)) * Math.PI / 180 + Ui.YawOffsetRad;
                return SkyView.Make(w.ScreenPosition, up, plan.North, yaw, FovDeg, cx, cy, halfH);
            }
            return OrbitCamera.Make(plan.Focus, plan.Up, plan.North, plan.YawRad, PlanTilt(plan, s), plan.Distance, FovDeg, cx, cy, halfH);
        }
        public uint Seed { get { return Planner.Seed; } set { Planner.Seed = value; } }

        public int LastRasterSprites { get; private set; }
        public int LastShapeCells { get; private set; }
        public int LastSprites { get; private set; }
        public OrbitCamera LastCamera { get; private set; }
        public Lens LastLens { get; private set; }

        public const double FovDeg = 40;

        // ---- feed mode (the plugin) ----
        /// <summary>The picture is a live 3D render of the game (the plugin
        /// draws it); the scene draws only the HUD on top. The HUD camera then
        /// spans the full screen height with FovDeg, as the render camera does.</summary>
        public bool FeedMode;
        /// <summary>Sprite name of this screen's live picture.</summary>
        public string Feed;
        /// <summary>The picture has been drawn at least once.</summary>
        public bool FeedLive;
        /// <summary>The second picture (inset or right half): sprite name, and drawn at least once.</summary>
        public string Feed2;
        public bool Feed2Live;
        /// <summary>Where the main picture went last frame, and the second picture's plan and camera.</summary>
        public Box MainRect { get; private set; }
        public InsetPlan LastInset { get; private set; }
        public OrbitCamera InsetCamera { get; private set; }
        public const int MaxShapeCells = 1800;

        // ---- automatic resolution ----
        double _autoCell;
        /// <summary>The cell size used last frame, pixels.</summary>
        public float CurrentCell { get; private set; }
        public const float MinCell = 2f, MaxCell = 24f;

        /// <summary>Raster cell size: fixed from settings, or the automatic one.</summary>
        float CellFor(EyeSettings s, Lens lens)
        {
            float c;
            if (s.CellPx > 0) c = s.CellPx;
            else
            {
                if (_autoCell <= 0) _autoCell = Math.Max(MinCell, Math.Min(MaxCell, lens.R * 2 / 150));
                c = (float)_autoCell;
            }
            CurrentCell = c;
            return c;
        }

        /// <summary>
        /// The adapter measures each frame (core work plus sprite hand-off) and
        /// reports it here. Over budget, cells grow 15%; well under, they
        /// shrink 8%. The gap between the two bands stops it hunting.
        /// </summary>
        public void ReportFrameMs(double ms, EyeSettings s)
        {
            if (s.CellPx > 0 || ms <= 0 || _autoCell <= 0) return;
            if (ms > s.BudgetMs * 1.15) _autoCell = Math.Min(MaxCell, _autoCell * 1.15);
            else if (ms < s.BudgetMs * 0.7) _autoCell = Math.Max(MinCell, _autoCell / 1.08);
        }

        /// <summary>Height samples per side for a lens of this size: about one
        /// sample per 12 pixels, 49..129, always 8k+1.</summary>
        public static int FieldSamplesFor(Lens lens)
        {
            int n = (int)(lens.R * 2 / 12);
            n = Math.Max(49, Math.Min(129, n));
            return ((n - 1 + 7) / 8) * 8 + 1;
        }

        List<EyeSprite> _out;
        double[] _depth;
        int _cols, _rows;
        float _x0, _y0, _cell;

        public static Lens Layout(Viewport vp)
        {
            var l = new Lens();
            l.Wide = vp.W >= vp.H * 1.45f;
            if (vp.W >= 900 && vp.H >= 900)
            {
                // Console: top bar, dock, a left column, and on wide screens a
                // right column for contacts. The lens takes the middle.
                l.Hd = true;
                l.TopH = vp.H * 0.06f;
                l.DockH = vp.H * 0.085f;
                l.LeftW = vp.W * (l.Wide ? 0.21f : 0.27f);
                l.RightW = l.Wide ? vp.W * 0.23f : 0;
                float cw = vp.W - l.LeftW - l.RightW, ch = vp.H - l.TopH - l.DockH;
                l.R = Math.Min(cw, ch) / 2 * 0.90f;
                l.Cx = vp.X + l.LeftW + cw / 2;
                l.Cy = vp.Y + l.TopH + ch / 2;
                return l;
            }
            if (l.Wide)
            {
                l.R = vp.H * 0.46f;
                l.Cx = vp.X + vp.W * 0.43f;
            }
            else
            {
                l.R = Math.Min(vp.W, vp.H) * 0.41f;
                l.Cx = vp.X + vp.W / 2;
            }
            l.Cy = vp.Y + vp.H / 2;
            return l;
        }

        public List<EyeSprite> Render(EyeWorld w, EyeSettings s, Viewport vp, ViewPlan plan)
        {
            _out = new List<EyeSprite>(2048);
            Draw.Rect(_out, vp.X + vp.W / 2, vp.Y + vp.H / 2, vp.W, vp.H, 0, new Rgba(2, 4, 6));
            if (vp.W < 48 || vp.H < 48) { LastSprites = _out.Count; return _out; }

            // The player's mode choice on the screen wins over Custom Data.
            ApplyUi(s);
            Ui.Regions.Clear();
            Lens lens = Layout(vp);
            if (FeedMode) lens = FullView(lens, vp);
            // No panels (Hud=off, and wall tiles): the open view is the whole screen.
            if (FeedMode && !s.Hud) { lens.X0 = vp.X; lens.X1 = vp.X + vp.W; lens.Y0 = vp.Y; lens.Y1 = vp.Y + vp.H; lens.Cx = vp.X + vp.W / 2; lens.Cy = vp.Y + vp.H / 2; }
            Hud.WallTile = s.Wall.On && !s.Wall.Leader;
            Hud.OnWall = s.Wall.On;
            if (FeedMode && s.Wall.Leader && !s.Contacts) lens.X1 = vp.X + vp.W;
            Box mainBox = new Box(vp.X, vp.Y, vp.X + vp.W, vp.Y + vp.H), second = new Box();
            if (FeedMode)
            {
                EyeLayout lay = s.FeedOff || Ui.Cinema || s.Role == ScreenRole.Intel || s.Role == ScreenRole.Table || SkyOn(s) || SystemView(s) ? EyeLayout.Single : s.Layout;
                Insets.Rects(lay, lens, vp, vp.H / 100f, out mainBox, out second);
                lens = Insets.MainLens(lens, mainBox, lay);
                if (lay == EyeLayout.Pip) lens.Hole = second;
            }
            LastLens = lens;
            MainRect = mainBox;
            bool sysView = SystemView(s);
            if (sysView)
            {
                // The map uses the whole screen; its panels float over the picture.
                lens.Full = true; lens.X0 = vp.X; lens.X1 = vp.X + vp.W; lens.Y0 = vp.Y; lens.Y1 = vp.Y + vp.H;
                lens.Cx = vp.X + vp.W / 2; lens.Cy = vp.Y + vp.H / 2; lens.Hole = new Box();
                mainBox = new Box(vp.X, vp.Y, vp.X + vp.W, vp.Y + vp.H); second = new Box();
                LastLens = lens; MainRect = mainBox;
            }
            var cam = sysView ? OrbitCamera.Make(plan.Focus, plan.Up, plan.North, plan.YawRad, PlanTilt(plan, s), plan.Distance, FovDeg, mainBox.Cx, mainBox.Cy, mainBox.H / 2)
                : FeedMode
                ? (s.Wall.On ? WallCamera(plan, w, s, vp) : CameraFor(plan, w, s, mainBox.Cx, mainBox.Cy, mainBox.H / 2))
                : OrbitCamera.Make(plan.Focus, plan.Up, plan.North, plan.YawRad, PlanTilt(plan, s),
                                   plan.Distance, FovDeg, lens.Cx, lens.Cy, lens.R);
            LastCamera = cam;
            Ui.MetresPerPixel = cam.MetresPerPixelAtTarget;
            Hud.Translucent = FeedMode;
            Ui.Now = w.SessionSeconds;
            Ui.CurrentFocus = plan.Focus; Ui.CurrentDistance = plan.Distance;
            Hud.Waypoints = s.Waypoints ? w.Waypoints : null;
            if (!sysView) GroundTools(w, cam, plan);
            Tracks.Update(w);
            Recorder.KeepSec = s.ReplaySec;
            Recorder.Update(w);
            System.Update(w);
            Hud.Sky = SkyOn(s);
            NoteEvents(w, plan);
            if (sysView) SystemTouch(w);
            else
            {
                ResolvePick(cam, lens, plan);
                ResolveBox(w, cam, lens, plan);
                ResolveRoute(w, s, cam, plan);
                if (Ui.Surveying) Survey.Step(cam, lens, plan, w);
            }
            if (System.HasDest) System.PlanRoute(w);
            Nav.Update(w, System);
            AlarmEdge = Alarm.Update(plan, s, w.SessionSeconds);
            Voice.Update(plan, s, w.SessionSeconds);
            foreach (var ev in Nav.Events) Voice.Nav(ev, s, w.SessionSeconds);
            if (AlarmEdge > 0) { Log(w.SessionSeconds, "ALARM " + Alarm.Reason.ToUpperInvariant(), Relation.Hostile); }
            if (AlarmEdge < 0) Log(w.SessionSeconds, "ALARM CLEAR", Relation.Own);
            if (second.On)
            {
                var ins = Insets.Plan(plan, w, s.Inset, w.SessionSeconds);
                ins.Rect = second;
                LastInset = ins;
                InsetCamera = OrbitCamera.Make(ins.Focus, ins.Up, ins.North, ins.YawRad, ins.TiltDeg, ins.Distance, FovDeg, second.Cx, second.Cy, second.H / 2);
            }
            else LastInset = new InsetPlan();

            if (sysView)
            {
                bool holo = s.Role == ScreenRole.Holo;
                LastRasterSprites = 0; LastShapeCells = 0;
                if (holo) { _out.Clear(); Draw.Rect(_out, vp.X + vp.W / 2, vp.Y + vp.H / 2, vp.W, vp.H, 0, new Rgba(0, 0, 0)); }
                else if (FeedMode && !s.FeedOff) FeedPicture(vp, s, mainBox);
                Hud.Translucent = FeedMode && FeedLive && !holo;
                Hud.SystemScreen(_out, w, s, vp, lens, cam, plan, Ui, System, Survey, FeedMode && FeedLive && !s.FeedOff && !holo, holo);
                if (Ui.CalibrationStep >= 0) CalibrationOverlay(vp);
                LastSprites = _out.Count;
                return _out;
            }

            if (s.Role == ScreenRole.Holo)
            {
                _out.Clear();
                Draw.Rect(_out, vp.X + vp.W / 2, vp.Y + vp.H / 2, vp.W, vp.H, 0, new Rgba(0, 0, 0));
                LastRasterSprites = 0; LastShapeCells = 0;
                Hud.Holo(_out, w, s, vp, plan, Ui);
                LastSprites = _out.Count;
                return _out;
            }

            if (s.Role == ScreenRole.Table)
            {
                // The Console block's table top: a top-down legend under the 3D sand table.
                _out.Clear();
                Draw.Rect(_out, vp.X + vp.W / 2, vp.Y + vp.H / 2, vp.W, vp.H, 0, new Rgba(0, 0, 0));
                LastRasterSprites = 0; LastShapeCells = 0;
                Hud.Table(_out, w, s, vp, plan, Ui);
                if (Ui.CalibrationStep >= 0) CalibrationOverlay(vp);
                LastSprites = _out.Count;
                return _out;
            }

            if (s.Role == ScreenRole.Intel)
            {
                // A contact board: no picture, no lens, the whole screen for intel.
                LastRasterSprites = 0; LastShapeCells = 0;
                Hud.Board(_out, w, s, vp, plan, Ui);
                if (Ui.CalibrationStep >= 0) CalibrationOverlay(vp);
                LastSprites = _out.Count;
                return _out;
            }

            if (FeedMode)
            {
                FeedPicture(vp, s, mainBox);
                if (LastInset.On) InsetPicture(s, LastInset);
                w.CellPx = 0;
                Hud.Paint(_out, w, s, vp, lens, cam, plan, Ui);
                if (LastInset.On) InsetFrame(LastInset, vp);
                if (Ui.BoxDragging) BoxOutline();
                if (Ui.CalibrationStep >= 0) CalibrationOverlay(vp);
                LastSprites = _out.Count;
                return _out;
            }

            int before = _out.Count;
            bool ground = plan.OnPlanet && w.Terrain != null;
            if (ground) Raster(w, s, cam, lens, plan);
            else
            {
                _depth = null;
                SpaceRaster(w, s, cam, lens);
                Stars(w, s, cam, lens);
            }
            LastRasterSprites = _out.Count - before;

            Asteroids(w, s, cam, lens);
            Objects(w, s, cam, lens, plan);

            // Bezel: a thin ring hides the stepped edge of the raster.
            Draw.Ring(_out, lens.Cx, lens.Cy, lens.R + 1, new Rgba(30, 70, 80));
            Draw.Ring(_out, lens.Cx, lens.Cy, lens.R + 3, new Rgba(12, 28, 34));

            w.CellPx = CurrentCell;
            Hud.Paint(_out, w, s, vp, lens, cam, plan, Ui);
            if (Ui.CalibrationStep >= 0) CalibrationOverlay(vp);
            LastSprites = _out.Count;
            return _out;
        }

        /// <summary>System map touch: a click picks the marker under it (last frame's markers, the frame the player saw), and the panel buttons' requests.</summary>
        void SystemTouch(EyeWorld w)
        {
            if (Ui.SysFitRequest) { Ui.SysFitRequest = false; System.Fit(Ui); }
            if (Ui.SysClearRequest) { Ui.SysClearRequest = false; System.ClearDest(Ui); }
            if (Ui.PickPending)
            {
                Ui.PickPending = false;
                if (!System.Pick(w, Ui, Ui.PickX, Ui.PickY, PickRadiusPx * 0.6f)) Ui.LastEvent = "nothing there";
            }
            if (Ui.SysGpsRequest || Ui.SysFlyRequest)
            {
                // The route's points go out the way ROUTE's do (the adapter makes GPS or flies them).
                var r = System.HasDest ? System.PlanRoute(w) : null;
                if (r == null || r.Points.Count == 0) Ui.LastEvent = "no route: touch a destination";
                else
                {
                    Ui.Route.Clear();
                    for (int i = 0; i < r.Points.Count && i < UiState.MaxRoute; i++) Ui.Route.Add(r.Points[i]);
                    if (Ui.SysGpsRequest) Ui.RouteGpsRequest = true;
                    if (Ui.SysFlyRequest) Ui.RouteFlyRequest = true;
                }
                Ui.SysGpsRequest = false; Ui.SysFlyRequest = false;
            }
            BaseCannotFly(w, Ui);
        }

        public static int BaseFlyRefused;

        /// <summary>A static base cannot fly: an autopilot request becomes GPS markers.</summary>
        public static void BaseCannotFly(EyeWorld w, UiState ui)
        {
            if (ui == null || !ui.RouteFlyRequest || !Intel.OnBase(w)) return;
            ui.RouteFlyRequest = false;
            ui.RouteGpsRequest = true;
            ui.LastEvent = "static base cannot fly: route sent as GPS";
            BaseFlyRefused++;
        }

        /// <summary>The ground under the cursor (readout, ore) and under measure clicks.</summary>
        void GroundTools(EyeWorld w, OrbitCamera cam, ViewPlan plan)
        {
            V3 g = new V3(0, 0, 0);
            Ui.HasCursorGround = Ui.Hover && Ground.Pick(cam, Ui.HX, Ui.HY, plan, w.Planet, out g);
            if (Ui.HasCursorGround) Ui.CursorGround = w.GroundSnap != null ? w.GroundSnap(g) : g;
            if (!Ui.MeasurePending) return;
            Ui.MeasurePending = false;
            if (!Ground.Pick(cam, Ui.MeasureX, Ui.MeasureY, plan, w.Planet, out g)) { Ui.LastEvent = "no ground there"; return; }
            if (w.GroundSnap != null) g = w.GroundSnap(g);
            if (Ui.MeasureCount != 1) { Ui.MeasureA = g; Ui.MeasureCount = 1; Ui.LastEvent = "measure: second point"; }
            else { Ui.MeasureB = g; Ui.MeasureCount = 2; Ui.LastEvent = "measured " + EyeHud.Metres((Ui.MeasureB - Ui.MeasureA).Length()).ToLowerInvariant(); }
        }

        /// <summary>BOX: zoom so the dragged box fills the view, centred on its middle.</summary>
        void ResolveBox(EyeWorld w, OrbitCamera cam, Lens lens, ViewPlan plan)
        {
            if (!Ui.BoxPending) return;
            Ui.BoxPending = false;
            Ui.BoxZoom = false;
            float vw = lens.Full ? lens.X1 - lens.X0 : lens.R * 2, vh = lens.Full ? lens.Y1 - lens.Y0 : lens.R * 2;
            double frac = Math.Max((Ui.BoxX1 - Ui.BoxX0) / Math.Max(1f, vw), (Ui.BoxY1 - Ui.BoxY0) / Math.Max(1f, vh));
            frac = Math.Max(0.02, Math.Min(1, frac));
            V3 g;
            if (!Ground.Pick(cam, (Ui.BoxX0 + Ui.BoxX1) / 2, (Ui.BoxY0 + Ui.BoxY1) / 2, plan, w.Planet, out g)) { Ui.LastEvent = "no ground in the box"; return; }
            if (w.GroundSnap != null) g = w.GroundSnap(g);
            Ui.HasAnchor = true; Ui.Anchor = g; Ui.AutoCycle = false; Ui.PinnedId = 0; Ui.ClearPan();
            Ui.ZoomToM = Math.Max(10, plan.Distance * frac);
            Ui.LastEvent = "box zoom x" + (1 / frac).ToString("0.0");
        }

        /// <summary>ROUTE: a click becomes a point RouteAlt over the ground under it.</summary>
        void ResolveRoute(EyeWorld w, EyeSettings s, OrbitCamera cam, ViewPlan plan)
        {
            if (!Ui.RoutePending) return;
            Ui.RoutePending = false;
            V3 g;
            if (!Ground.Pick(cam, Ui.RouteX, Ui.RouteY, plan, w.Planet, out g)) { Ui.LastEvent = "no ground there"; return; }
            if (w.GroundSnap != null) g = w.GroundSnap(g);
            if (Ui.Route.Count >= UiState.MaxRoute) { Ui.LastEvent = "route full (" + UiState.MaxRoute + ")"; return; }
            V3 up = Insets.LocalUp(w, g, null, plan.Up);
            Ui.Route.Add(g + up * s.RouteAltM);
            Ui.LastEvent = "route point " + Ui.Route.Count;
        }

        void BoxOutline()
        {
            float x0 = Ui.BoxX0, y0 = Ui.BoxY0, x1 = Ui.BoxX1, y1 = Ui.BoxY1;
            var c = new Rgba(255, 220, 90);
            Draw.Rect(_out, (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, y1 - y0, 0, new Rgba(255, 220, 90, 30));
            Draw.Line(_out, x0, y0, x1, y0, 2f, c); Draw.Line(_out, x0, y1, x1, y1, 2f, c);
            Draw.Line(_out, x0, y0, x0, y1, 2f, c); Draw.Line(_out, x1, y0, x1, y1, 2f, c);
        }

        /// <summary>A click in the view: lock the contact drawn nearest to it.</summary>
        void ResolvePick(OrbitCamera cam, Lens lens, ViewPlan plan)
        {
            if (!Ui.PickPending) return;
            Ui.PickPending = false;
            if (plan.Candidates == null) return;
            Contact best = null; float bestD = PickRadiusPx * PickRadiusPx;
            for (int i = 0; i < plan.Candidates.Count; i++)
            {
                var c = plan.Candidates[i];
                float sx, sy; double d;
                if (!cam.Project(c.Position, out sx, out sy, out d)) continue;
                float dx = sx - Ui.PickX, dy = sy - Ui.PickY, dd = dx * dx + dy * dy;
                if (dd < bestD) { bestD = dd; best = c; }
            }
            if (best == null) { Ui.LastEvent = "no contact there"; return; }
            Ui.PinnedId = best.Id; Ui.AutoCycle = false;
            Ui.NotePick(best.Id);
            Ui.LastEvent = "lock " + EyeSettings.Clip(EyeSettings.Ascii(best.Name), 18).ToLowerInvariant();
        }

        /// <summary>Feed mode: the open view is everything between the panels.</summary>
        public static Lens FullView(Lens l, Viewport vp)
        {
            l.Full = true;
            l.X0 = vp.X + l.LeftW; l.X1 = vp.X + vp.W - l.RightW;
            l.Y0 = vp.Y + l.TopH; l.Y1 = vp.Y + vp.H - l.DockH;
            if (!l.Hd) { l.X0 = vp.X; l.X1 = vp.X + vp.W; l.Y0 = vp.Y; l.Y1 = vp.Y + vp.H; }
            return l;
        }

        /// <summary>The live picture under everything, or a plain message
        /// until its first frame arrives.</summary>
        void FeedPicture(Viewport vp, EyeSettings s, Box b)
        {
            _depth = null;
            LastRasterSprites = 0; LastShapeCells = 0;
            if (FeedLive && !string.IsNullOrEmpty(Feed))
            {
                _out.Add(new EyeSprite { Shape = SpriteShape.Texture, Text = Feed, X = b.Cx, Y = b.Cy,
                                         W = b.W, H = b.H, Color = new Rgba(255, 255, 255) });
                LastRasterSprites = 1;
                if (s.ScanlinesFor(s.Mode)) Scanlines(b);
                return;
            }
            float lineH = vp.LineH > 1 ? vp.LineH : 30f;
            float sc = Math.Max(10f, Math.Min(vp.W, vp.H) / 45f) / lineH;
            Draw.Text(_out, b.Cx, b.Cy - lineH * sc, s.FeedOff ? "LIVE PICTURE OFF (FEED=OFF)" : "ACQUIRING FEED", sc, new Rgba(120, 230, 235), Align.Center);
        }

        /// <summary>The scanline texture stretched over a picture: one sprite.</summary>
        void Scanlines(Box b)
        {
            _out.Add(new EyeSprite { Shape = SpriteShape.Texture, Text = EyeScan.Texture, X = b.Cx, Y = b.Cy, W = b.W, H = b.H, Color = new Rgba(255, 255, 255) });
        }

        /// <summary>The second picture, or a dark box until it arrives.</summary>
        void InsetPicture(EyeSettings s, InsetPlan ins)
        {
            Box b = ins.Rect;
            if (Feed2Live && !string.IsNullOrEmpty(Feed2))
            {
                _out.Add(new EyeSprite { Shape = SpriteShape.Texture, Text = Feed2, X = b.Cx, Y = b.Cy, W = b.W, H = b.H, Color = new Rgba(255, 255, 255) });
                if (s.ScanlinesFor(s.Mode)) Scanlines(b);
            }
            else Draw.Rect(_out, b.Cx, b.Cy, b.W, b.H, 0, new Rgba(4, 10, 14, 235));
        }

        /// <summary>Frame, label and touch region of the second picture, over the HUD's overlays.</summary>
        void InsetFrame(InsetPlan ins, Viewport vp)
        {
            Box b = ins.Rect;
            float lineH = vp.LineH > 1 ? vp.LineH : 30f;
            float px = vp.H / 80f, sc = px / lineH, lh = lineH * sc;
            var edge = new Rgba(120, 230, 235);
            bool hover = Ui.IsHovering(UiAction.Inset, (int)Insets.NextView(Ui.Inset), 0);
            float th = hover ? 3f : 2f;
            Draw.Line(_out, b.X0, b.Y0, b.X1, b.Y0, th, edge); Draw.Line(_out, b.X0, b.Y1, b.X1, b.Y1, th, edge);
            Draw.Line(_out, b.X0, b.Y0, b.X0, b.Y1, th, edge); Draw.Line(_out, b.X1, b.Y0, b.X1, b.Y1, th, edge);
            string label = ins.Label + (Ui.Inset == InsetView.Auto ? " (AUTO)" : "");
            float tw = label.Length * (vp.CharW > 0 ? vp.CharW : lineH * 0.6f) * sc + px;
            Draw.Rect(_out, b.X0 + tw / 2 + 2, b.Y0 + lh * 0.75f, tw, lh * 1.4f, 0, new Rgba(4, 10, 14, 200));
            Draw.Text(_out, b.X0 + px * 0.5f, b.Y0 + lh * 0.15f, label, sc, edge, Align.Left);
            if (!Feed2Live) Draw.Text(_out, b.Cx, b.Cy - lh / 2, "ACQUIRING", sc, new Rgba(70, 130, 140), Align.Center);
            // The subject's mark, projected through the inset's own camera.
            if (ins.View == InsetView.Overview)
            {
                float sx, sy; double d;
                if (InsetCamera.Project(ins.Focus, out sx, out sy, out d) && b.Contains(sx, sy))
                {
                    Draw.Line(_out, sx - lh, sy, sx - lh * 0.35f, sy, 2f, edge); Draw.Line(_out, sx + lh * 0.35f, sy, sx + lh, sy, 2f, edge);
                    Draw.Line(_out, sx, sy - lh, sx, sy - lh * 0.35f, 2f, edge); Draw.Line(_out, sx, sy + lh * 0.35f, sx, sy + lh, 2f, edge);
                }
            }
            Ui.AddRegion(b.X0, b.Y0, b.X1, b.Y1, UiAction.Inset, (int)Insets.NextView(Ui.Inset), 0);
        }

        /// <summary>
        /// Touch calibration: the screen dims and shows one cross at a time,
        /// near three corners. The player aims at the cross and clicks; the
        /// adapter takes the exact point on the screen's surface where the aim
        /// hit the model, and after three it knows the screen's rectangle.
        /// </summary>
        void CalibrationOverlay(Viewport vp)
        {
            int k = Math.Max(0, Math.Min(2, Ui.CalibrationStep));
            Draw.Rect(_out, vp.X + vp.W / 2, vp.Y + vp.H / 2, vp.W, vp.H, 0, new Rgba(0, 0, 0, 190));
            float x = vp.X + (float)(UiState.CalU[k] * vp.W), y = vp.Y + (float)(UiState.CalV[k] * vp.H);
            float r = Math.Min(vp.W, vp.H) * 0.035f;
            Rgba c = new Rgba(255, 220, 90);
            Draw.Ring(_out, x, y, r, c);
            Draw.Ring(_out, x, y, r * 0.55f, c);
            Draw.Line(_out, x - r * 2, y, x + r * 2, y, 2.5f, c);
            Draw.Line(_out, x, y - r * 2, x, y + r * 2, 2.5f, c);
            float lineH = vp.LineH > 1 ? vp.LineH : 30f;
            float sc = Math.Max(10f, Math.Min(vp.W, vp.H) / 40f) / lineH;
            Draw.Text(_out, vp.X + vp.W / 2, vp.Y + vp.H * 0.45f, "TOUCH CALIBRATION " + (k + 1) + "/3", sc * 1.4f, c, Align.Center);
            Draw.Text(_out, vp.X + vp.W / 2, vp.Y + vp.H * 0.45f + lineH * sc * 1.8f, "AIM AT THE CROSS AND CLICK", sc, new Rgba(220, 220, 220), Align.Center);
        }

        // ==============================================================
        //  The ground
        // ==============================================================

        /// <summary>
        /// One ray per raster cell: from the camera through the cell, onto
        /// the height field. The ray first meets the field's mean plane, then
        /// is corrected three times against the real height there - cheap,
        /// and exact enough because the camera always looks down steeply.
        /// Cells that come out the same colour are merged along the row.
        /// </summary>
        void Raster(EyeWorld w, EyeSettings s, OrbitCamera cam, Lens lens, ViewPlan plan)
        {
            var f = w.Terrain;
            float cell = CellFor(s, lens);
            _cell = cell;
            _x0 = lens.Cx - lens.R; _y0 = lens.Cy - lens.R;
            _cols = (int)Math.Ceiling(2 * lens.R / cell);
            _rows = _cols;
            _depth = new double[_cols * _rows];

            V3 sun = w.SunDirection;
            bool haveSun = sun.LengthSq() > 0.5;
            double sunEl = haveSun ? V3.Dot(sun, f.Up) : 0.5;
            double day = haveSun ? EyeStyle.Clamp01(0.25 + sunEl * 3) : 1.0;
            bool airless = w.Planet.AtmosphereRadius <= w.Planet.Radius;
            Rgba haze = airless ? new Rgba(10, 10, 12) : Rgba.Lerp(new Rgba(20, 26, 40), new Rgba(150, 172, 196), day);
            // NORMAL, CRT and NOIR see by daylight; NVG and FLIR see in the dark.
            double dayMul = (s.Mode == Style.Nvg || s.Mode == Style.Flir) ? 0.9 : 0.15 + 0.85 * day;
            // With the sun down there is still sky light; the intensifier and
            // the thermal camera show relief by it, so hills do not vanish at night.
            V3 light = haveSun && sunEl > 0.05 ? sun : (f.Up * 0.8 + f.East * 0.45 + f.North * 0.4).Normalized();
            V3 camRel = cam.Position - f.Center;
            double camH = V3.Dot(camRel, f.Up);
            uint salt = Seed ^ 0x9E3779B9u;

            for (int r = 0; r < _rows; r++)
            {
                float cy = _y0 + (r + 0.5f) * cell;
                float dy = cy - lens.Cy;
                if (Math.Abs(dy) >= lens.R) continue;
                float half = (float)Math.Sqrt(lens.R * lens.R - dy * dy);
                float left = lens.Cx - half, right = lens.Cx + half;
                int c0 = Math.Max(0, (int)((left - _x0) / cell));
                int c1 = Math.Min(_cols - 1, (int)((right - _x0) / cell));

                Rgba runColor = new Rgba(0, 0, 0);
                float runStart = 0;
                bool inRun = false;

                for (int c = c0; c <= c1; c++)
                {
                    float cx = _x0 + (c + 0.5f) * cell;
                    V3 ray = cam.Ray(cx, cy);
                    double down = V3.Dot(ray, f.Up);
                    Rgba normal; double heat; double t = 1e12;

                    if (down > -0.01)
                    {
                        normal = haze; heat = 0.02;               // above the horizon
                    }
                    else
                    {
                        double x, y;
                        t = Hit(f, camRel, camH, ray, down, out x, out y);
                        Mat m = f.MatAt(x, y);
                        if (m == Mat.Unknown) m = w.Planet.Ground;
                        V3 n = f.Normal(x, y);
                        double lit = Math.Max(0, V3.Dot(n, light));
                        double shade = 0.22 + 0.78 * lit;
                        double grain = EyeStyle.Hash((long)Math.Floor(x / (f.Cell * 2)), (long)Math.Floor(y / (f.Cell * 2)), salt);
                        Rgba baseC = EyeStyle.Ground(m);
                        // Steep ground shows bare rock, whatever the material.
                        double steep = 1 - V3.Dot(n, f.Up);
                        if (steep > 0.25 && m != Mat.Snow && m != Mat.Ice) baseC = Rgba.Lerp(baseC, EyeStyle.Ground(Mat.Rock), (steep - 0.25) * 2);
                        normal = baseC.Scaled(shade * (0.95 + 0.10 * grain) * dayMul);
                        double fog = EyeStyle.Clamp01((t / cam.Distance - 1.2) * 0.35);
                        if (!f.Inside(x, y)) fog = Math.Max(fog, 0.75);
                        normal = Rgba.Lerp(normal, haze, fog);
                        heat = EyeStyle.GroundHeat(m, lit * day) * (1 - fog * 0.7);
                    }
                    _depth[r * _cols + c] = t;

                    // Optics: modes with a tube darken toward the rim.
                    double rr = Math.Sqrt((cx - lens.Cx) * (cx - lens.Cx) + dy * dy) / lens.R;
                    double vig = s.Mode == Style.Normal ? 1 - 0.15 * rr * rr * rr : 1 - 0.55 * rr * rr * rr;
                    double g2 = EyeStyle.Hash(c, r, salt + (uint)(w.SessionSeconds * 4));
                    Rgba col = EyeStyle.Shade(s.Mode, s.Ironbow, normal.Scaled(vig), heat * vig, r, g2);

                    float xa = Math.Max(left, _x0 + c * cell);
                    if (!inRun) { runColor = col; runStart = xa; inRun = true; }
                    else if (!col.SameAs(runColor))
                    {
                        Emit(runStart, xa, cy, cell, runColor);
                        runColor = col; runStart = xa;
                    }
                }
                if (inRun) Emit(runStart, right, cy, cell, runColor);
            }
        }

        /// <summary>
        /// Where a ray first meets the ground. It enters the height band at
        /// the highest sample and leaves it at the lowest; the ground is
        /// first crossed somewhere between. March across that span in steps,
        /// then bisect the step where the ray went under. A ridge between the
        /// camera and the target is found this way - refining toward the
        /// point under the target would look straight through it.
        /// </summary>
        static double Hit(HeightField f, V3 camRel, double camH, V3 ray, double down, out double x, out double y)
        {
            double hi = f.MaxH > f.MinH ? f.MaxH : 0, lo = f.MaxH > f.MinH ? f.MinH : 0;
            double t0 = Math.Max(0, (hi + 0.5 - camH) / down), t1 = (lo - 0.5 - camH) / down;
            if (t1 < t0) t1 = t0;
            const int steps = 14;
            double prev = t0, tHit = t1;
            for (int k = 1; k <= steps; k++)
            {
                double t = t0 + (t1 - t0) * k / steps;
                if (Above(f, camRel, camH, ray, t) <= 0)
                {
                    double a = prev, b = t;
                    for (int it = 0; it < 5; it++)
                    {
                        double m = (a + b) / 2;
                        if (Above(f, camRel, camH, ray, m) > 0) a = m; else b = m;
                    }
                    tHit = b;
                    break;
                }
                prev = t;
            }
            V3 p = camRel + ray * tHit;
            x = V3.Dot(p, f.East); y = V3.Dot(p, f.North);
            return tHit;
        }

        /// <summary>Height of the ray above the ground at distance t.</summary>
        static double Above(HeightField f, V3 camRel, double camH, V3 ray, double t)
        {
            V3 p = camRel + ray * t;
            return camH + V3.Dot(ray, f.Up) * t - f.Height(V3.Dot(p, f.East), V3.Dot(p, f.North));
        }

        void Emit(float x0, float x1, float cy, float cell, Rgba c)
        {
            float w = x1 - x0;
            if (w <= 0.1f) return;
            // A hair of overlap so no seam shows between runs or rows.
            Draw.Rect(_out, x0 + w / 2, cy, w + 0.6f, cell + 0.6f, 0, c);
        }

        /// <summary>Depth of the ground at a screen point, or infinity off the raster.</summary>
        double GroundDepth(float sx, float sy)
        {
            if (_depth == null) return double.PositiveInfinity;
            int c = (int)((sx - _x0) / _cell), r = (int)((sy - _y0) / _cell);
            if (c < 0 || r < 0 || c >= _cols || r >= _rows) return double.PositiveInfinity;
            double d = _depth[r * _cols + c];
            return d <= 0 ? double.PositiveInfinity : d;
        }

        // ==============================================================
        //  Space
        // ==============================================================

        void Stars(EyeWorld w, EyeSettings s, OrbitCamera cam, Lens lens)
        {
            for (int i = 0; i < 160; i++)
            {
                double a = EyeStyle.Hash(i, 1, Seed), b = EyeStyle.Hash(i, 2, Seed), m = EyeStyle.Hash(i, 3, Seed);
                double z = a * 2 - 1, ang = b * 2 * Math.PI, rr = Math.Sqrt(1 - z * z);
                V3 dir = new V3(rr * Math.Cos(ang), z, rr * Math.Sin(ang));
                float sx, sy; double depth;
                if (!cam.Project(cam.Position + dir * 1e7, out sx, out sy, out depth)) continue;
                if (!InLens(lens, sx, sy, 2)) continue;
                if (!double.IsPositiveInfinity(GroundDepth(sx, sy))) continue;     // behind a planet
                int v = (int)(90 + 165 * m * m);
                Rgba col = EyeStyle.Shade(s.Mode, s.Ironbow, new Rgba(v, v, v), 0.15 + 0.5 * m, (int)sy, 0.5);
                float size = m > 0.85 ? 2.4f : 1.5f;
                Draw.Rect(_out, sx, sy, size, size, 0, col);
            }
        }

        /// <summary>
        /// Planets seen from space, ray-traced per raster cell like the ground:
        /// each cell's ray is tested against every planet sphere, the nearest
        /// hit is lit by the sun, and a ray that only grazes the atmosphere
        /// glows. Being a raster, it is clipped to the lens exactly - a disc
        /// sprite larger than the lens could not be. Depth is kept, so ships
        /// behind a planet are hidden.
        /// </summary>
        void SpaceRaster(EyeWorld w, EyeSettings s, OrbitCamera cam, Lens lens)
        {
            var planets = new List<Contact>();
            for (int i = 0; i < w.Contacts.Count; i++)
                if (w.Contacts[i] != null && w.Contacts[i].Kind == ContactKind.Planet && w.Contacts[i].Radius > 0) planets.Add(w.Contacts[i]);

            float cell = CellFor(s, lens);
            _cell = cell;
            _x0 = lens.Cx - lens.R; _y0 = lens.Cy - lens.R;
            _cols = (int)Math.Ceiling(2 * lens.R / cell);
            _rows = _cols;
            _depth = new double[_cols * _rows];
            if (planets.Count == 0) return;

            V3 sun = w.SunDirection;
            bool haveSun = sun.LengthSq() > 0.5;
            Rgba space = new Rgba(2, 4, 6);

            for (int r = 0; r < _rows; r++)
            {
                float cy = _y0 + (r + 0.5f) * cell;
                float dy = cy - lens.Cy;
                if (Math.Abs(dy) >= lens.R) continue;
                float half = (float)Math.Sqrt(lens.R * lens.R - dy * dy);
                float left = lens.Cx - half, right = lens.Cx + half;
                int c0 = Math.Max(0, (int)((left - _x0) / cell));
                int c1 = Math.Min(_cols - 1, (int)((right - _x0) / cell));
                Rgba runColor = space; float runStart = left; bool inRun = false;

                for (int c = c0; c <= c1; c++)
                {
                    float cx = _x0 + (c + 0.5f) * cell;
                    V3 ray = cam.Ray(cx, cy);
                    double bestT = double.PositiveInfinity, glow = 0;
                    Contact hit = null;
                    for (int k = 0; k < planets.Count; k++)
                    {
                        var p = planets[k];
                        V3 oc = cam.Position - p.Position;
                        double b = V3.Dot(oc, ray);
                        double closest2 = oc.LengthSq() - b * b;        // squared miss distance
                        if (-b < 0) continue;                           // behind the camera
                        double rr = p.Radius * p.Radius;
                        if (closest2 <= rr)
                        {
                            double t = -b - Math.Sqrt(rr - closest2);
                            if (t > 0 && t < bestT) { bestT = t; hit = p; }
                        }
                        else if (p.AtmosphereRadius > p.Radius && closest2 < p.AtmosphereRadius * p.AtmosphereRadius)
                        {
                            double miss = Math.Sqrt(closest2);
                            glow = Math.Max(glow, 1 - (miss - p.Radius) / (p.AtmosphereRadius - p.Radius));
                        }
                    }

                    Rgba normal; double heat;
                    if (hit != null)
                    {
                        V3 pt = cam.Position + ray * bestT;
                        V3 n = (pt - hit.Position).Normalized();
                        double lit = haveSun ? Math.Max(0, V3.Dot(n, sun)) : 0.6;
                        double grain = EyeStyle.Hash((long)(pt.X / 2000), (long)(pt.Z / 2000), Seed);
                        Rgba baseC = EyeStyle.Ground(hit.PlanetMat);
                        normal = baseC.Scaled((0.06 + 0.94 * lit) * (0.92 + 0.16 * grain));
                        // The limb: a thin haze where the surface turns away.
                        double rim = 1 - Math.Abs(V3.Dot(n, ray));
                        if (hit.AtmosphereRadius > hit.Radius) normal = Rgba.Lerp(normal, new Rgba(120, 160, 210), rim * rim * 0.5 * (0.3 + lit));
                        heat = 0.12 + 0.3 * lit;
                        _depth[r * _cols + c] = bestT;
                    }
                    else
                    {
                        normal = Rgba.Lerp(space, new Rgba(60, 100, 160), glow * glow * 0.7);
                        heat = 0.02 + glow * 0.05;
                    }
                    Rgba col = EyeStyle.Shade(s.Mode, s.Ironbow, normal, heat, r, 0.5);
                    float xa = Math.Max(left, _x0 + c * cell);
                    if (!inRun) { runColor = col; runStart = xa; inRun = true; }
                    else if (!col.SameAs(runColor)) { Emit(runStart, xa, cy, cell, runColor); runColor = col; runStart = xa; }
                }
                if (inRun) Emit(runStart, right, cy, cell, runColor);
            }
        }

        void Asteroids(EyeWorld w, EyeSettings s, OrbitCamera cam, Lens lens)
        {
            for (int i = 0; i < w.Contacts.Count; i++)
            {
                var a = w.Contacts[i];
                if (a == null || a.Kind != ContactKind.Asteroid) continue;
                float sx, sy; double depth;
                if (!cam.Project(a.Position, out sx, out sy, out depth)) continue;
                float r = (float)(cam.F * a.Radius / depth);
                if (r < 1 || r > lens.R * 3 || !InLens(lens, sx, sy, r)) continue;
                Rgba rock = EyeStyle.Ground(Mat.Rock);
                Draw.Circle(_out, sx, sy, r, EyeStyle.Shade(s.Mode, s.Ironbow, rock.Scaled(0.35), 0.25, (int)sy, 0.5));
                Draw.Circle(_out, sx - r * 0.15f, sy - r * 0.15f, r * 0.75f, EyeStyle.Shade(s.Mode, s.Ironbow, rock.Scaled(0.7), 0.32, (int)sy, 0.5));
            }
        }

        // ==============================================================
        //  Ships, stations, engineers
        // ==============================================================

        struct Cell3
        {
            public float X, Y, Size;
            public double Depth;
            public Rgba Color;
        }

        void Objects(EyeWorld w, EyeSettings s, OrbitCamera cam, Lens lens, ViewPlan plan)
        {
            var grids = new List<Contact>();
            for (int i = 0; i < w.Contacts.Count; i++)
            {
                var c = w.Contacts[i];
                if (c == null) continue;
                if (c.Kind != ContactKind.Ship && c.Kind != ContactKind.Station && c.Kind != ContactKind.Character) continue;
                c.Distance = (c.Position - cam.Position).Length();
                if (c.Distance > cam.Distance * 12) continue;
                grids.Add(c);
            }
            grids.Sort((a, b) => a.Distance.CompareTo(b.Distance));

            var cells = new List<Cell3>(1024);
            V3 sun = w.SunDirection.LengthSq() > 0.5 ? w.SunDirection : plan.Up;
            int budget = MaxShapeCells;

            for (int g = 0; g < grids.Count; g++)
            {
                var c = grids[g];
                bool moving = c.Velocity.Length() > 1;

                if (c.Kind == ContactKind.Character)
                {
                    float sx, sy; double depth;
                    if (!cam.Project(c.Position, out sx, out sy, out depth) || !InLens(lens, sx, sy, 0)) continue;
                    if (depth > GroundDepth(sx, sy) + 3 + depth * 0.02) continue;
                    float h = Math.Max(3f, (float)(cam.F * 1.8 / depth));
                    Rgba suit = EyeStyle.Shade(s.Mode, s.Ironbow, new Rgba(220, 220, 225), 0.92, (int)sy, 0.5);
                    cells.Add(new Cell3 { X = sx, Y = sy - h * 0.25f, Size = h * 0.5f, Depth = depth, Color = suit });
                    cells.Add(new Cell3 { X = sx, Y = sy - h * 0.72f, Size = h * 0.32f, Depth = depth - 0.1, Color = suit });
                    continue;
                }

                var shape = c.Shape;
                bool drawn = false;
                if (shape != null && shape.Cells.Count > 0 && budget > 0)
                {
                    float sx0, sy0; double d0;
                    if (cam.Project(c.Position, out sx0, out sy0, out d0))
                    {
                        float cellPx = (float)(cam.F * shape.CellM / d0);
                        if (cellPx >= 1.2f)
                        {
                            V3 R = c.Right, U = c.Up, B = -c.Forward;
                            double lightTop = 0.75 + 0.25 * Math.Max(0, V3.Dot(U, sun));
                            int step = shape.Cells.Count > budget ? (shape.Cells.Count + budget - 1) / budget : 1;
                            for (int k = 0; k < shape.Cells.Count; k += step)
                            {
                                var sc = shape.Cells[k];
                                V3 p = c.ShapeOrigin + R * (sc.X * shape.CellM) + U * (sc.Y * shape.CellM) + B * (sc.Z * shape.CellM);
                                float sx, sy; double depth;
                                if (!cam.Project(p, out sx, out sy, out depth)) continue;
                                if (!InLens(lens, sx, sy, 0)) continue;
                                if (depth > GroundDepth(sx, sy) + Math.Max(shape.CellM * 1.5, 2 + depth * 0.02)) continue;
                                Rgba normal; double heat;
                                EyeStyle.Block(sc.Kind, moving, out normal, out heat);
                                // Higher cells catch more light: a cheap way to read volume.
                                double lift = 0.85 + 0.15 * EyeStyle.Clamp01(0.5 + sc.Y * 0.05);
                                normal = normal.Scaled(lightTop * lift);
                                cells.Add(new Cell3
                                {
                                    X = sx, Y = sy, Size = (float)(cam.F * shape.CellM / depth) * 1.06f, Depth = depth,
                                    Color = EyeStyle.Shade(s.Mode, s.Ironbow, normal, heat, (int)sy, 0.5)
                                });
                                budget--;
                            }
                            drawn = true;
                        }
                    }
                }

                if (!drawn)
                {
                    // Too small to show blocks, or no shape yet: a marker.
                    float sx, sy; double depth;
                    if (!cam.Project(c.Position, out sx, out sy, out depth) || !InLens(lens, sx, sy, 0)) continue;
                    if (depth > GroundDepth(sx, sy) + c.Radius) continue;
                    float size = Math.Max(4f, (float)(cam.F * c.Radius * 2 / depth));
                    Rgba normal; double heat;
                    EyeStyle.Block(moving ? CellKind.Thrust : CellKind.Armor, moving, out normal, out heat);
                    cells.Add(new Cell3 { X = sx, Y = sy, Size = Math.Min(size, 14f), Depth = depth,
                                          Color = EyeStyle.Shade(s.Mode, s.Ironbow, normal, heat, (int)sy, 0.5) });
                }
            }

            // Painter's order: far first.
            cells.Sort((a, b) => b.Depth.CompareTo(a.Depth));
            for (int i = 0; i < cells.Count; i++)
                Draw.Rect(_out, cells[i].X, cells[i].Y, cells[i].Size, cells[i].Size, 0, cells[i].Color);
            LastShapeCells = cells.Count;
        }

        public static bool InLens(Lens l, float x, float y, float margin)
        {
            if (l.Hole.Contains(x, y)) return false;
            if (l.Full) return x >= l.X0 + margin && x <= l.X1 - margin && y >= l.Y0 + margin && y <= l.Y1 - margin;
            float dx = x - l.Cx, dy = y - l.Cy;
            float r = l.R - margin;
            return r > 0 && dx * dx + dy * dy <= r * r;
        }
    }

    /// <summary>Sprite helpers shared by the scene and the HUD.</summary>
    public static class Draw
    {
        public static void Rect(List<EyeSprite> o, float x, float y, float w, float h, float rot, Rgba c)
        {
            o.Add(new EyeSprite { Shape = SpriteShape.Rect, X = x, Y = y, W = w, H = h, Rotation = rot, Color = c });
        }
        public static void Circle(List<EyeSprite> o, float x, float y, float r, Rgba c)
        {
            o.Add(new EyeSprite { Shape = SpriteShape.Circle, X = x, Y = y, W = r * 2, H = r * 2, Color = c });
        }
        public static void Ring(List<EyeSprite> o, float x, float y, float r, Rgba c)
        {
            o.Add(new EyeSprite { Shape = SpriteShape.Ring, X = x, Y = y, W = r * 2, H = r * 2, Color = c });
        }
        public static void Text(List<EyeSprite> o, float x, float y, string text, float scale, Rgba c, Align a)
        {
            o.Add(new EyeSprite { Shape = SpriteShape.Text, X = x, Y = y, Text = text ?? "", Scale = scale, Color = c, Align = a });
        }
        /// <summary>A triangle pointing up at rotation 0 (radians, clockwise).</summary>
        public static void Triangle(List<EyeSprite> o, float x, float y, float w, float h, float rot, Rgba c)
        {
            o.Add(new EyeSprite { Shape = SpriteShape.Triangle, X = x, Y = y, W = w, H = h, Rotation = rot, Color = c });
        }
        public static void Line(List<EyeSprite> o, float x0, float y0, float x1, float y1, float thick, Rgba c)
        {
            float dx = x1 - x0, dy = y1 - y0;
            float len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 0.5f) return;
            Rect(o, (x0 + x1) / 2, (y0 + y1) / 2, thick, len, (float)Math.Atan2(dx, -dy), c);
        }
    }
}
