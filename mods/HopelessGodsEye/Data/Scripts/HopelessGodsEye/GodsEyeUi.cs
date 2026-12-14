// GodsEyeUi - what touching the screen does. PURE.
//
// The adapter turns the player's aim and mouse into a TouchInput once a game
// tick (60 a second), with every press and release latched, so a short click
// between two screen redraws is never lost. This file decides what the input
// means:
//   click a button        PREV / NEXT / AUTO / ZOOM / a vision mode / a filter
//   click a contact       lock the camera on it (in the list or on the lens)
//   drag across the lens  turn the camera around its target
//   mouse wheel on lens   zoom
// The HUD lists its clickable regions every frame; a click is tested against
// the regions of the frame the player was looking at.

using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public enum UiAction { None = 0, Prev, Next, Auto, ZoomIn, ZoomOut, Mode, Pick, Filter, Palette, Calibrate, View, ZoomTo, Follow, PanMode, Cinema, Pause, Measure, MarkSave, MarkGo, Search, Key, Box, Layout, Inset, Show, Replay, ReplaySeek, Route, RouteUndo, RouteClear, RouteGps, RouteFly, Sky, Survey, SysFit, SysLayer, SysGps, SysFly, SysClear, HoloView }

    public struct UiRegion
    {
        public float X0, Y0, X1, Y1;
        public UiAction Action;
        public int Arg;
        public long Id;
        public bool Contains(float x, float y) { return x >= X0 && x <= X1 && y >= Y0 && y <= Y1; }
    }

    /// <summary>One tick's touch reading, in surface pixels.</summary>
    public struct TouchInput
    {
        /// <summary>The player's aim is on this screen.</summary>
        public bool Over;
        public float X, Y;
        /// <summary>The button is held now.</summary>
        public bool Down;
        /// <summary>Latched since the last reading: went down / came up at least once.</summary>
        public bool Pressed, Released;
        /// <summary>Wheel notches since the last reading, positive away from the player.</summary>
        public int Wheel;
    }

    public enum Filter { All = 0, Ships = 1, Stations = 2, People = 3 }

    /// <summary>How the camera follows its target.</summary>
    public enum FollowMode { Orbit = 0, Chase = 1, Fixed = 2 }

    public class UiState
    {
        // ---- what the player chose (in memory, per screen) ----
        public long PinnedId;
        public bool AutoCycle = true;
        public int StepRequest;
        public double ZoomMul = 1;
        /// <summary>The smallest ZoomMul allowed now (the system map sets it so one zoom reaches from the whole system to a ship).</summary>
        public double ZoomFloor = ZoomMin;
        /// <summary>System map: requests for the scene, and the layers switched off on the screen (bit 1 history, 2 ore, 4 owners, 8 encounters).</summary>
        public bool SysFitRequest, SysGpsRequest, SysFlyRequest, SysClearRequest;
        public int SysLayersOff;
        /// <summary>The holo's view chosen on the screen: whole system (else Custom Data's HoloView).</summary>
        public bool HasHoloSystem, HoloSystem;
        public double YawOffsetRad;
        public bool HasMode;
        public Style Mode;
        public bool HasPalette;
        public bool Ironbow = true;
        /// <summary>A camera angle chosen with TOP / OBL / LOW (overrides Tilt=).</summary>
        public bool HasTilt;
        public double TiltDeg = 55;
        /// <summary>A click in the open view that touched no button: the scene
        /// locks the nearest contact to it on its next draw.</summary>
        public bool PickPending;
        /// <summary>Vertical drag on the view pitches the camera, degrees added to the tilt.</summary>
        public double TiltOffsetDeg;
        /// <summary>Follow mode: ORBIT circles, CHASE sits behind the target, FIXED holds still.</summary>
        public FollowMode Follow = FollowMode.Orbit;
        /// <summary>The player picked a follow mode on the screen (else Custom Data's Follow=).</summary>
        public bool HasFollow;
        /// <summary>Layout, inset view and relation filter chosen on the screen (else Custom Data's).</summary>
        public bool HasLayout, HasInset, HasShow;
        public EyeLayout Layout = EyeLayout.Pip;
        public InsetView Inset = InsetView.Auto;
        public ShowFilter Show = ShowFilter.All;
        /// <summary>BOX: the next drag on the view draws a box, and the view zooms to it.</summary>
        public bool BoxZoom;
        /// <summary>The box being dragged now (screen pixels), for the HUD.</summary>
        public bool BoxDragging;
        public float BoxX0, BoxY0, BoxX1, BoxY1;
        /// <summary>A finished box waiting for the scene.</summary>
        public bool BoxPending;
        /// <summary>REPLAY: the view shows the world ReplayBack seconds ago (ghost marks).</summary>
        public bool Replay;
        public double ReplayBack = 60;
        /// <summary>ROUTE: clicks in the view add points; GPS and FLY send them (adapter).</summary>
        public bool Routing;
        public readonly List<V3> Route = new List<V3>();
        public bool RoutePending;
        public float RouteX, RouteY;
        public bool RouteGpsRequest, RouteFlyRequest;
        public const int MaxRoute = 20;
        /// <summary>SKY: a camera at the screen looking up; the bodies are named.</summary>
        public bool SkyView;
        /// <summary>SURVEY: the view is swept for ore; found ore stays marked.</summary>
        public bool Surveying;
        /// <summary>Last key pressed, for the screen's status line.</summary>
        public int Keys;
        /// <summary>PAN: drags move the camera's point instead of turning it.
        /// PanRight/PanFwd are metres along the view's right and forward.</summary>
        public bool DragPans;
        public double PanRight, PanFwd;
        /// <summary>A zoom preset waiting for the planner (metres from the target).</summary>
        public double ZoomToM;
        /// <summary>Cinematic: letterbox, no panels, cuts every 12 s, slow orbit. Any touch ends it.</summary>
        public bool Cinema;
        /// <summary>Live picture paused (the HUD keeps running).</summary>
        public bool Paused;
        /// <summary>Metres per pixel at the target in the last frame, for panning.</summary>
        public double MetresPerPixel = 1;
        /// <summary>MEASURE: the next two clicks in the view mark two ground points.</summary>
        public bool Measuring;
        public int MeasureCount;
        public V3 MeasureA, MeasureB;
        /// <summary>A click in the view waiting for the scene to find its ground point.</summary>
        public bool MeasurePending;
        public float MeasureX, MeasureY;
        /// <summary>The ground under the cursor this frame (scene), for the readout and the ore.</summary>
        public bool HasCursorGround;
        public V3 CursorGround;
        /// <summary>Saved camera spots; MARK fills the next slot, B1..B3 go there.</summary>
        public readonly Mark[] Marks = new Mark[3];
        public int NextMark;
        public bool MarksChanged;
        /// <summary>Looking at a saved spot instead of a contact.</summary>
        public bool HasAnchor;
        public V3 Anchor;
        /// <summary>The scene's current focus and distance, for MARK.</summary>
        public V3 CurrentFocus;
        public double CurrentDistance;
        /// <summary>SEARCH: an on-screen keyboard; the contact list shows names containing the text.</summary>
        public bool SearchOpen;
        public string Search = "";
        /// <summary>World seconds, set by the scene each frame (double clicks, click rings).</summary>
        public double Now;
        public double LastClickAt = -10;
        public float LastClickX, LastClickY;
        long _lastPickId; double _lastPickAt = -10;
        public bool IsDown { get { return _down; } }
        public const double DoubleClickSec = 0.8, DoubleClickZoom = 0.35;

        /// <summary>A lock on the same contact twice within DoubleClickSec zooms onto it.</summary>
        public void NotePick(long id)
        {
            if (id == _lastPickId && Now - _lastPickAt < DoubleClickSec) { ZoomMul = DoubleClickZoom; LastEvent = "zoom onto contact"; _lastPickAt = -10; return; }
            _lastPickId = id; _lastPickAt = Now;
        }
        public float PickX, PickY;
        public Filter Filter = Filter.All;

        // ---- touch calibration: -1 off, else the marker (0..2) to touch next ----
        public int CalibrationStep = -1;
        /// <summary>Where the three calibration markers are drawn, as (u, v) of the surface.</summary>
        public static readonly double[] CalU = { 0.12, 0.88, 0.12 }, CalV = { 0.12, 0.12, 0.88 };
        /// <summary>True when this screen's touch geometry came from calibration.</summary>
        public bool Calibrated;

        // ---- where the cursor is ----
        public bool Hover;
        public float HX, HY;
        public UiRegion HoverRegion;

        /// <summary>Regions drawn last frame; the HUD refills this every frame.</summary>
        public readonly List<UiRegion> Regions = new List<UiRegion>();
        /// <summary>The last thing a touch did, for the log and the screen.</summary>
        public string LastEvent = "";
        public int Clicks, Drags;

        public const float DragStartPx = 8f;
        public const double ZoomStep = 1.25, ZoomMin = 0.05, ZoomMax = 5000;

        bool _down, _dragging, _downOnLens;
        float _downX, _downY, _lastX, _lastY;
        UiRegion _downRegion;
        bool _downHasRegion;

        /// <summary>Apply one reading. 'lens' is where the lens was last drawn.</summary>
        public void Handle(TouchInput t, Lens lens, float radiansPerPixel)
        {
            Hover = t.Over;
            HX = t.X; HY = t.Y;
            HoverRegion = new UiRegion();
            if (t.Over)
            {
                UiRegion r;
                if (Hit(t.X, t.Y, out r)) HoverRegion = r;
            }

            bool onLens = t.Over && EyeScene.InLens(lens, t.X, t.Y, 0);

            // Cinematic mode: the first touch only brings the controls back.
            if (Cinema && t.Pressed && t.Over) { Cinema = false; LastEvent = "cinematic off"; _down = false; return; }

            if (t.Pressed && t.Over)
            {
                _down = true; _dragging = false;
                _downX = t.X; _downY = t.Y; _lastX = t.X; _lastY = t.Y;
                _downOnLens = onLens;
                _downHasRegion = Hit(t.X, t.Y, out _downRegion);
                // While placing points, a name tag under the click does not take it.
                if (_downHasRegion && _downRegion.Action == UiAction.Pick && (Measuring || Routing) && onLens) _downHasRegion = false;
            }

            // Any press on the lens - even on a name tag - becomes a drag once it
            // moves; it only counts as a click if it stays put.
            if (_down && t.Over && _downOnLens)
            {
                float dx = t.X - _downX, dy = t.Y - _downY;
                if (!_dragging && dx * dx + dy * dy > DragStartPx * DragStartPx) { _dragging = true; Drags++; }
                if (_dragging && BoxZoom)
                {
                    BoxDragging = true;
                    BoxX0 = Math.Min(_downX, t.X); BoxX1 = Math.Max(_downX, t.X);
                    BoxY0 = Math.Min(_downY, t.Y); BoxY1 = Math.Max(_downY, t.Y);
                    LastEvent = "box";
                }
                else if (_dragging)
                {
                    float mx = t.X - _lastX, my = t.Y - _lastY;
                    if (DragPans)
                    {
                        PanRight -= mx * MetresPerPixel;
                        PanFwd += my * MetresPerPixel;
                        LastEvent = "pan";
                    }
                    else
                    {
                        YawOffsetRad -= mx * radiansPerPixel;
                        TiltOffsetDeg = Math.Max(-60, Math.Min(60, TiltOffsetDeg + my * radiansPerPixel * 180 / Math.PI));
                        LastEvent = "orbit";
                    }
                }
                _lastX = t.X; _lastY = t.Y;
            }

            if (t.Released && _down)
            {
                if (_dragging && BoxDragging)
                {
                    BoxDragging = false;
                    if (BoxX1 - BoxX0 > DragStartPx && BoxY1 - BoxY0 > DragStartPx) BoxPending = true;
                }
                if (!_dragging && t.Over) { LastClickAt = Now; LastClickX = t.X; LastClickY = t.Y; }
                if (!_dragging && t.Over && !_downHasRegion && _downOnLens && onLens)
                {
                    if (Measuring) { MeasurePending = true; MeasureX = t.X; MeasureY = t.Y; }
                    else if (Routing) { RoutePending = true; RouteX = t.X; RouteY = t.Y; }
                    else { PickPending = true; PickX = t.X; PickY = t.Y; }
                }
                if (!_dragging && t.Over && _downHasRegion)
                {
                    UiRegion up;
                    if (Hit(t.X, t.Y, out up) && up.Action == _downRegion.Action && up.Arg == _downRegion.Arg && up.Id == _downRegion.Id)
                        Apply(up);
                }
                _down = false; _dragging = false;
            }
            if (!t.Over && !t.Down) { _down = false; _dragging = false; BoxDragging = false; }

            if (t.Wheel != 0 && onLens)
            {
                ZoomMul *= Math.Pow(1 / ZoomStep, t.Wheel);
                ZoomMul = Math.Max(Math.Min(ZoomMin, ZoomFloor), Math.Min(ZoomMax, ZoomMul));
                LastEvent = "zoom " + ZoomMul.ToString("0.00");
            }
        }

        bool Hit(float x, float y, out UiRegion found)
        {
            // Last added wins: things drawn on top were added later.
            for (int i = Regions.Count - 1; i >= 0; i--)
                if (Regions[i].Contains(x, y)) { found = Regions[i]; return true; }
            found = new UiRegion();
            return false;
        }

        public void Apply(UiRegion r)
        {
            Clicks++;
            switch (r.Action)
            {
                case UiAction.Prev: StepRequest = -1; AutoCycle = false; ClearPan(); LastEvent = "prev"; break;
                case UiAction.Next: StepRequest = 1; AutoCycle = false; ClearPan(); LastEvent = "next"; break;
                case UiAction.Auto:
                    AutoCycle = !AutoCycle; HasAnchor = false;
                    if (AutoCycle) PinnedId = 0;
                    LastEvent = AutoCycle ? "auto on" : "hold";
                    break;
                case UiAction.ZoomIn: ZoomMul = Math.Max(Math.Min(ZoomMin, ZoomFloor), ZoomMul / ZoomStep); LastEvent = "zoom in"; break;
                case UiAction.ZoomOut: ZoomMul = Math.Min(ZoomMax, ZoomMul * ZoomStep); LastEvent = "zoom out"; break;
                case UiAction.Mode: HasMode = true; Mode = (Style)r.Arg; LastEvent = "mode " + EyeSettings.ModeName(Mode); break;
                case UiAction.Palette: HasPalette = true; Ironbow = r.Arg == 1; LastEvent = Ironbow ? "ironbow" : "white-hot"; break;
                case UiAction.Pick: PinnedId = r.Id; AutoCycle = false; HasAnchor = false; ClearPan(); LastEvent = "lock " + r.Id; NotePick(r.Id); break;
                case UiAction.ZoomTo: ZoomToM = r.Arg; LastEvent = "zoom " + r.Arg + " m"; break;
                case UiAction.Follow: Follow = (FollowMode)r.Arg; HasFollow = true; TiltOffsetDeg = 0; LastEvent = Follow.ToString().ToLowerInvariant(); break;
                case UiAction.PanMode: DragPans = !DragPans; if (!DragPans) ClearPan(); LastEvent = DragPans ? "drag pans" : "drag turns"; break;
                case UiAction.Cinema: Cinema = true; AutoCycle = true; PinnedId = 0; ClearPan(); LastEvent = "cinematic"; break;
                case UiAction.Pause: Paused = !Paused; LastEvent = Paused ? "picture paused" : "picture live"; break;
                case UiAction.Measure: Measuring = !Measuring; MeasureCount = 0; LastEvent = Measuring ? "measure: click two points" : "measure off"; break;
                case UiAction.MarkSave:
                    Marks[NextMark] = new Mark { Set = true, Focus = CurrentFocus, Distance = CurrentDistance };
                    LastEvent = "saved b" + (NextMark + 1); NextMark = (NextMark + 1) % Marks.Length; MarksChanged = true; break;
                case UiAction.MarkGo:
                    if (r.Arg >= 0 && r.Arg < Marks.Length && Marks[r.Arg].Set)
                    {
                        HasAnchor = true; Anchor = Marks[r.Arg].Focus; ZoomToM = Marks[r.Arg].Distance; AutoCycle = false; PinnedId = 0; ClearPan();
                        LastEvent = "go b" + (r.Arg + 1);
                    }
                    else LastEvent = "b" + (r.Arg + 1) + " is empty";
                    break;
                case UiAction.Search: SearchOpen = !SearchOpen; LastEvent = SearchOpen ? "search" : "search closed"; break;
                case UiAction.Key:
                    if (r.Arg == 8) { if (Search.Length > 0) Search = Search.Substring(0, Search.Length - 1); }
                    else if (r.Arg == 27) { Search = ""; }
                    else if (r.Arg == 13) { SearchOpen = false; }
                    else if (Search.Length < 16) Search += (char)r.Arg;
                    LastEvent = "search " + Search.ToLowerInvariant();
                    break;
                case UiAction.Filter: Filter = (Filter)r.Arg; LastEvent = "filter " + Filter; break;
                case UiAction.Replay: Replay = !Replay; LastEvent = Replay ? "replay: " + ReplayBack.ToString("0") + " s ago" : "replay off, live"; break;
                case UiAction.ReplaySeek: Replay = true; ReplayBack = Math.Max(0, r.Arg); LastEvent = "replay " + r.Arg + " s ago"; break;
                case UiAction.Route: Routing = !Routing; if (Routing) { Measuring = false; } LastEvent = Routing ? "route: click points" : "route off"; break;
                case UiAction.RouteUndo: if (Route.Count > 0) Route.RemoveAt(Route.Count - 1); LastEvent = "route " + Route.Count + " points"; break;
                case UiAction.RouteClear: Route.Clear(); LastEvent = "route cleared"; break;
                case UiAction.RouteGps: if (Route.Count > 0) { RouteGpsRequest = true; LastEvent = "route to gps"; } else LastEvent = "route is empty"; break;
                case UiAction.RouteFly: if (Route.Count > 0) { RouteFlyRequest = true; LastEvent = "route to autopilot"; } else LastEvent = "route is empty"; break;
                case UiAction.Survey: Surveying = !Surveying; LastEvent = Surveying ? "survey: sweeping for ore" : "survey off"; break;
                case UiAction.Sky: SkyView = !SkyView; LastEvent = SkyView ? "sky view" : "ground view"; break;
                case UiAction.Box: BoxZoom = !BoxZoom; BoxDragging = false; LastEvent = BoxZoom ? "box zoom: drag a box" : "box zoom off"; break;
                case UiAction.Layout: HasLayout = true; Layout = (EyeLayout)r.Arg; LastEvent = "layout " + EyeSettings.LayoutName(Layout); break;
                case UiAction.Inset: HasInset = true; Inset = (InsetView)r.Arg; LastEvent = "inset " + EyeSettings.InsetName(Inset); break;
                case UiAction.Show: HasShow = true; Show = (ShowFilter)r.Arg; LastEvent = "show " + EyeSettings.ShowName(Show); break;
                case UiAction.Calibrate: CalibrationStep = 0; LastEvent = "calibrate"; break;
                case UiAction.SysFit: SysFitRequest = true; break;
                case UiAction.SysLayer: SysLayersOff ^= r.Arg; LastEvent = "layer " + ((SysLayersOff & r.Arg) != 0 ? "off" : "on"); break;
                case UiAction.SysGps: SysGpsRequest = true; LastEvent = "route to gps"; break;
                case UiAction.SysFly: SysFlyRequest = true; LastEvent = "route to autopilot"; break;
                case UiAction.SysClear: SysClearRequest = true; break;
                case UiAction.HoloView: HasHoloSystem = true; HoloSystem = r.Arg == 1; LastEvent = HoloSystem ? "holo: system" : "holo: ship"; break;
                case UiAction.View: HasTilt = true; TiltDeg = r.Arg; LastEvent = r.Arg >= 85 ? "top view" : r.Arg <= 30 ? "low view" : "oblique view"; break;
            }
        }

        /// <summary>Whether a contact passes the list filter. Your own ship always does.</summary>
        public void ClearPan() { PanRight = 0; PanFwd = 0; }

        public bool Passes(Contact c)
        {
            if (c.Rel == Relation.Self) return true;
            if (Search.Length > 0 && (c.Name ?? "").IndexOf(Search, StringComparison.OrdinalIgnoreCase) < 0) return false;
            switch (Filter)
            {
                case Filter.Ships: return c.Kind == ContactKind.Ship;
                case Filter.Stations: return c.Kind == ContactKind.Station;
                case Filter.People: return c.Kind == ContactKind.Character;
            }
            return true;
        }

        public void AddRegion(float x0, float y0, float x1, float y1, UiAction a, int arg, long id)
        {
            Regions.Add(new UiRegion { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, Action = a, Arg = arg, Id = id });
        }

        public bool IsHovering(UiAction a, int arg, long id)
        {
            return Hover && HoverRegion.Action == a && HoverRegion.Arg == arg && HoverRegion.Id == id;
        }
    }
}

namespace HopelessGodsEye
{
    /// <summary>
    /// Between two redraws (a sixth of a second) the game ticks ten times, and
    /// a quick click can go down and up inside that gap. The adapter reads the
    /// mouse EVERY tick into this latch; the screen drains it on its next
    /// redraw, replaying each press and release in order at the exact point
    /// where it happened, then the latest aim. So no click is lost and none
    /// lands where the cursor drifted to afterwards. PURE.
    /// </summary>
    public class TouchLatch
    {
        struct Ev { public bool Press, Over; public float X, Y; public EyeKey Key; }
        readonly List<Ev> _ev = new List<Ev>();
        public bool Over, Down;
        public float X, Y;
        int _wheel;
        /// <summary>Counts for the log.</summary>
        public int Presses, Releases, Dropped;
        public const int MaxEvents = 32;

        /// <summary>This tick's aim. Off the screen, x and y are ignored.</summary>
        public void Move(bool over, float x, float y, bool down) { Over = over; if (over) { X = x; Y = y; } Down = down; }
        /// <summary>The button went down with the aim on the screen.</summary>
        public void Press(float x, float y) { Add(true, true, x, y); Presses++; }
        /// <summary>The button came up, on or off the screen.</summary>
        public void Release(bool over, float x, float y) { Add(false, over, x, y); Releases++; }
        public void Wheel(int notches) { _wheel += notches; }
        /// <summary>A shortcut key went down with the aim on the screen.</summary>
        public void Key(EyeKey k)
        {
            if (k == EyeKey.None) return;
            if (_ev.Count >= MaxEvents) { Dropped++; return; }
            _ev.Add(new Ev { Key = k });
            KeyPresses++;
        }
        public int KeyPresses;
        public bool Pending { get { return _ev.Count > 0 || _wheel != 0; } }

        void Add(bool press, bool over, float x, float y)
        {
            if (_ev.Count >= MaxEvents) { Dropped++; return; }
            _ev.Add(new Ev { Press = press, Over = over, X = x, Y = y });
        }

        /// <summary>Feed everything since the last drain into the UI, oldest first.</summary>
        public void Drain(UiState ui, Lens lens, float radiansPerPixel)
        {
            for (int i = 0; i < _ev.Count; i++)
            {
                var e = _ev[i];
                if (e.Key != EyeKey.None)
                {
                    UiRegion r;
                    if (Shortcuts.For(e.Key, out r)) { ui.Apply(r); ui.Keys++; ui.LastEvent = "key " + ui.LastEvent; }
                    continue;
                }
                ui.Handle(new TouchInput { Over = e.Over, X = e.X, Y = e.Y, Down = e.Press, Pressed = e.Press, Released = !e.Press }, lens, radiansPerPixel);
            }
            _ev.Clear();
            ui.Handle(new TouchInput { Over = Over, X = X, Y = Y, Down = Down, Wheel = _wheel }, lens, radiansPerPixel);
            _wheel = 0;
        }

        /// <summary>Drop anything queued (calibration took the click, or touch was turned off).</summary>
        public void Clear() { _ev.Clear(); _wheel = 0; }

        /// <summary>A drag of one lens width turns the camera half a turn.</summary>
        public static float RadiansPerPixel(Lens lens) { return (float)(Math.PI / Math.Max(100.0, lens.R * 2.0)); }
    }

    /// <summary>
    /// A flat screen in space: P(u, v) = O + U*u + V*v, with u and v from 0 to 1
    /// across and down the drawn surface. PURE. The adapter keeps one per
    /// screen model, in the block's own frame, so it follows the block.
    /// </summary>
    public struct ScreenRect
    {
        public V3 O, U, V;
        public bool Valid;

        /// <summary>
        /// Solve the rectangle from three points the player touched on the real
        /// screen and the (u, v) where each marker was drawn. Any three points
        /// not on one line will do; the markers sit near three corners.
        /// </summary>
        public static ScreenRect FromThree(V3 pA, double uA, double vA, V3 pB, double uB, double vB, V3 pC, double uC, double vC)
        {
            var r = new ScreenRect();
            double du1 = uB - uA, dv1 = vB - vA, du2 = uC - uA, dv2 = vC - vA;
            double det = du1 * dv2 - dv1 * du2;
            if (Math.Abs(det) < 1e-9) return r;
            V3 d1 = pB - pA, d2 = pC - pA;
            r.U = (d1 * dv2 - d2 * dv1) * (1 / det);
            r.V = (d2 * du1 - d1 * du2) * (1 / det);
            r.O = pA - r.U * uA - r.V * vA;
            r.Valid = r.U.LengthSq() > 1e-10 && r.V.LengthSq() > 1e-10 && V3.Cross(r.U, r.V).LengthSq() > 1e-12;
            return r;
        }

        /// <summary>Where a ray meets the screen, as (u, v), and how far along it.
        /// False when it misses, runs parallel, points away, or is out of reach.</summary>
        public bool Ray(V3 from, V3 dir, double maxDist, out double u, out double v, out double t)
        {
            u = v = t = 0;
            if (!Valid) return false;
            V3 n = V3.Cross(U, V);
            double denom = V3.Dot(dir, n);
            if (Math.Abs(denom) < 1e-12) return false;
            t = V3.Dot(O - from, n) / denom;
            if (t < 0 || t > maxDist) return false;
            V3 d = from + dir * t - O;
            double uu = V3.Dot(U, U), uv = V3.Dot(U, V), vv = V3.Dot(V, V);
            double du = V3.Dot(d, U), dv = V3.Dot(d, V);
            double det = uu * vv - uv * uv;
            if (Math.Abs(det) < 1e-18) return false;
            u = (du * vv - dv * uv) / det;
            v = (dv * uu - du * uv) / det;
            return u >= 0 && u <= 1 && v >= 0 && v <= 1;
        }

        /// <summary>
        /// The fallback for a screen nobody has calibrated: the face of the
        /// block's box that the ray enters, inset 6% and fitted to the
        /// surface's aspect ratio, with screen-up along the box axis nearest
        /// 'up'. Right for plain flat LCDs, roughly right for most others -
        /// calibration makes any screen exact.
        /// </summary>
        public static ScreenRect FaceRect(V3 boxMin, V3 boxMax, V3 from, V3 dir, V3 up, double aspect)
        {
            var r = new ScreenRect();
            // Slab test: which face does the ray enter through?
            double tmin = double.NegativeInfinity, tmax = double.PositiveInfinity;
            int axis = -1; int side = 0;
            double[] o = { from.X, from.Y, from.Z }, d = { dir.X, dir.Y, dir.Z };
            double[] lo = { boxMin.X, boxMin.Y, boxMin.Z }, hi = { boxMax.X, boxMax.Y, boxMax.Z };
            for (int k = 0; k < 3; k++)
            {
                if (Math.Abs(d[k]) < 1e-12) { if (o[k] < lo[k] || o[k] > hi[k]) return r; continue; }
                double t1 = (lo[k] - o[k]) / d[k], t2 = (hi[k] - o[k]) / d[k];
                int s1 = -1;
                if (t1 > t2) { double tt = t1; t1 = t2; t2 = tt; s1 = 1; }
                if (t1 > tmin) { tmin = t1; axis = k; side = s1; }
                if (t2 < tmax) tmax = t2;
            }
            if (axis < 0 || tmin > tmax || tmax < 0) return r;

            V3 center = (boxMin + boxMax) * 0.5;
            V3 half = (boxMax - boxMin) * 0.5;
            V3 nrm = Axis(axis) * side;
            V3 faceCenter = center + nrm * Comp(half, axis);
            // Screen-up: the other box axis closest to 'up'.
            int a1 = (axis + 1) % 3, a2 = (axis + 2) % 3;
            int upAxis = Math.Abs(Comp(up, a1)) >= Math.Abs(Comp(up, a2)) ? a1 : a2;
            int rightAxis = upAxis == a1 ? a2 : a1;
            V3 upV = Axis(upAxis) * (Comp(up, upAxis) >= 0 ? 1 : -1);
            V3 rightV = V3.Cross(upV, nrm);                // right-handed: looking at the face
            double w = Comp(half, rightAxis) * 2 * 0.94, h = Comp(half, upAxis) * 2 * 0.94;
            if (aspect > 0)
            {
                if (w / h > aspect) w = h * aspect; else h = w / aspect;
            }
            r.U = rightV.Normalized() * w;
            r.V = -upV * h;
            r.O = faceCenter - r.U * 0.5 - r.V * 0.5;
            r.Valid = true;
            return r;
        }

        static V3 Axis(int k) { return k == 0 ? new V3(1, 0, 0) : k == 1 ? new V3(0, 1, 0) : new V3(0, 0, 1); }
        static double Comp(V3 v, int k) { return k == 0 ? v.X : k == 1 ? v.Y : v.Z; }
    }
}
