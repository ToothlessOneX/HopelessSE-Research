// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// TOUCH ON THE CONTROLLER SCREEN, WITHOUT ANOTHER MOD (same method as Hopeless God's Eye).
//
//   missed clicks    the aim is read EVERY game tick and each press and release is queued with the
//                    pixel where it happened; the screen replays the queue on its next redraw
//   cursor offset    the screen rectangle is the real LCD quad of our own model (measured in the .mwm),
//                    so no calibration is needed
//   range and angle  ray-plane test, no angle limit; reach is "Touch reach" (default 10 m) from the head
//   clicks fire      while the aim is on the screen the tool/weapon buttons, toolbar wheel and zoom are
//   tools            switched off for that player (server call), and on again when the aim leaves
//
// A screen hidden behind another block cannot be touched (ray occlusion test), so welding a block that
// covers the screen never blocks the welder.
using System;
using System.Collections.Generic;
using Sandbox.Game;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace HopelessMissile
{
    // ======================= PURE (no game state; also run offline for the preview test) =======================

    public enum Cmd { Launch, LaunchTv, Reset, Mode, Auto, Num, Toggle, TvView, RowLaunch, RowTv, RowRetarget, SelfTest, PresetLoad, PresetSave, Sort, CopyBay }
    public struct Command { public Cmd Kind; public int Row; public int Sign; }

    public struct Hit { public RectangleF R; public int Id; public bool Enabled; public string Why; }

    /// Button ids, settings rows and their steps.
    public static class Btn
    {
        public const int None = -1, Mode = 1, Auto = 2, Page = 3, Launch = 4, Cancel = 5, Go = 6, GoTv = 7, Reset = 8, Tv = 9, Test = 10, Sort = 11;
        public const int PresetLoad = 700, PresetSave = 710;   // + slot
        public const int CopyBay = 720;
        public const int PresetPage = 6;
        public const int NumBase = 100, ToggleBase = 200;     // NumBase + row*2 + (0 minus, 1 plus); ToggleBase + row
        public const int RowFire = 300, RowTv = 400, Prev = 501, Next = 502, RowNew = 600;   // launcher app: RowFire/RowTv/RowNew + row
        public const int Pages = 7, RowsPerPage = 4;
        public static readonly string[] RowKey = { "ClearDelay", "TrackDelay", "ArmDelay", "ArmDist", "FuseDist", "TermRange", "NavN", "TermNav", "MaxFlight", "Radius", "#Host", "#Cluster", "#Aim", "TouchRange", "#Guard", "#Access", "#Theme", "#Training", "#CopyBay" };
        public static readonly string[] RowName = { "CLEARANCE", "TRACK DELAY", "ARM DELAY", "ARM SAFE DIST", "PROX FUSE", "TERMINAL RANGE", "NAV N CRUISE", "NAV N TERMINAL", "MAX FLIGHT", "GPS RADIUS", "CAPTURE HOST", "CLUSTER", "AIM AT", "TOUCH REACH", "FRIENDLY GUARD", "WHO MAY FIRE", "SCREEN THEME", "TRAINING MODE", "COPY TO BAY" };
        public static readonly float[] Step = { 0.5f, 0.5f, 0.5f, 10f, 1f, 100f, 0.5f, 0.5f, 10f, 250f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 0f };
        public static bool Repeats(int id) { return id >= NumBase && id < ToggleBase; }
        public static bool IsLauncher(int id) { return id >= RowFire && id < Prev + 10; }
    }

    /// Screen UI state and click logic. Fires on release inside the pressed button; +/- fire on press
    /// and repeat while held.
    public class TouchUi
    {
        public int Page, Hover = Btn.None, Pressed = Btn.None, Held, Draw;
        public bool Over;
        public float X, Y;
        public int ConfirmUntil = -1, ToastUntil = -1, ConfirmId = -1;
        public string Toast = "";
        public string[] PresetNames = new string[4];   // set by the screen app before each frame
        public readonly List<Hit> Hits = new List<Hit>();       // as drawn on the last frame
        public int Clicks, Presses;

        public bool Confirming { get { return Draw <= ConfirmUntil; } }
        public bool ConfirmingRow(int row) { return Confirming && ConfirmId == Btn.RowFire + row; }
        public bool ConfirmingLaunch { get { return Confirming && ConfirmId == Btn.Launch; } }
        public void Say(string t, int draws = 12) { Toast = t; ToastUntil = Draw + draws; }

        public int HitAt(float x, float y, out Hit hit)
        {
            for (int i = Hits.Count - 1; i >= 0; i--)
                if (Hits[i].R.Contains(new Vector2(x, y))) { hit = Hits[i]; return hit.Id; }
            hit = new Hit { Id = Btn.None };
            return Btn.None;
        }

        public void Handle(bool over, float x, float y, bool press, bool release, List<Command> cmds)
        {
            Over = over; if (over) { X = x; Y = y; }
            Hit h;
            Hover = over ? HitAt(x, y, out h) : Btn.None;
            if (press)
            {
                Presses++;
                Pressed = Hover; Held = 0;
                if (Pressed != Btn.None && Btn.Repeats(Pressed)) Fire(Pressed, cmds);
            }
            else if (release)
            {
                if (Pressed != Btn.None && Hover == Pressed && !Btn.Repeats(Pressed)) Fire(Pressed, cmds);
                Pressed = Btn.None; Held = 0;
            }
        }

        /// Once per redraw, after the queued events: hold-to-repeat for +/-.
        public void Frame(bool down, List<Command> cmds)
        {
            if (!down && Pressed != Btn.None && !Over) Pressed = Btn.None;
            if (down && Pressed != Btn.None && Btn.Repeats(Pressed) && Hover == Pressed)
            {
                if (++Held >= 4) Fire(Pressed, cmds);          // repeats after 0.5 s, then 6 a second
            }
            else Held = 0;
        }

        void Fire(int id, List<Command> cmds)
        {
            Hit h; HitAt(X, Y, out h);
            if (h.Id == id && !h.Enabled) { if (!string.IsNullOrEmpty(h.Why)) Say(h.Why); return; }
            Clicks++;
            switch (id)
            {
                case Btn.Page: Page = (Page + 1) % Btn.Pages; break;
                case Btn.Launch: ConfirmUntil = Draw + 30; ConfirmId = Btn.Launch; break;          // 5 s to confirm
                case Btn.Test: cmds.Add(new Command { Kind = Cmd.SelfTest }); Say("SELF-TEST running..."); break;
                case Btn.Sort: cmds.Add(new Command { Kind = Cmd.Sort }); break;
                case Btn.Cancel: ConfirmUntil = -1; ConfirmId = -1; Say("Launch cancelled"); break;
                case Btn.Go: if (ConfirmingLaunch) cmds.Add(new Command { Kind = Cmd.Launch }); ConfirmUntil = -1; ConfirmId = -1; break;
                case Btn.GoTv: if (ConfirmingLaunch) cmds.Add(new Command { Kind = Cmd.LaunchTv }); ConfirmUntil = -1; ConfirmId = -1; break;
                case Btn.Reset: cmds.Add(new Command { Kind = Cmd.Reset }); break;
                case Btn.Mode: cmds.Add(new Command { Kind = Cmd.Mode }); break;
                case Btn.Auto: cmds.Add(new Command { Kind = Cmd.Auto }); break;
                case Btn.Tv: cmds.Add(new Command { Kind = Cmd.TvView }); break;
                case Btn.Prev: if (Page > 0) Page--; break;
                case Btn.Next: Page++; break;
                default:
                    if (id >= Btn.PresetLoad && id < Btn.PresetLoad + 10) { cmds.Add(new Command { Kind = Cmd.PresetLoad, Row = id - Btn.PresetLoad }); break; }
                    if (id >= Btn.PresetSave && id < Btn.PresetSave + 10)
                    {
                        // overwrite needs a second tap within 5 s
                        if (Confirming && ConfirmId == id) { cmds.Add(new Command { Kind = Cmd.PresetSave, Row = id - Btn.PresetSave }); ConfirmUntil = -1; ConfirmId = -1; }
                        else { ConfirmUntil = Draw + 30; ConfirmId = id; Say("Tap SAVE again to store P" + (id - Btn.PresetSave + 1)); }
                        break;
                    }
                    if (id == Btn.CopyBay)
                    {
                        // copies to every missile of the bay: needs a second tap within 5 s
                        if (Confirming && ConfirmId == id) { cmds.Add(new Command { Kind = Cmd.CopyBay }); ConfirmUntil = -1; ConfirmId = -1; }
                        else { ConfirmUntil = Draw + 30; ConfirmId = id; Say("Tap COPY again: settings to the whole bay"); }
                        break;
                    }
                    if (id >= Btn.RowNew && id < Btn.RowNew + 100) { cmds.Add(new Command { Kind = Cmd.RowRetarget, Row = id - Btn.RowNew }); break; }
                    if (id >= Btn.RowTv && id < Btn.Prev) { cmds.Add(new Command { Kind = Cmd.RowTv, Row = id - Btn.RowTv }); break; }
                    if (id >= Btn.RowFire && id < Btn.RowTv)
                    {
                        // first tap arms this row for 5 s, a second tap on the same button fires it
                        if (Confirming && ConfirmId == id) { cmds.Add(new Command { Kind = Cmd.RowLaunch, Row = id - Btn.RowFire }); ConfirmUntil = -1; ConfirmId = -1; }
                        else { ConfirmUntil = Draw + 30; ConfirmId = id; }
                        break;
                    }
                    if (id >= Btn.ToggleBase) cmds.Add(new Command { Kind = Cmd.Toggle, Row = id - Btn.ToggleBase });
                    else if (id >= Btn.NumBase) cmds.Add(new Command { Kind = Cmd.Num, Row = (id - Btn.NumBase) / 2, Sign = (id - Btn.NumBase) % 2 == 0 ? -1 : 1 });
                    break;
            }
        }

        public static string ThemeName(int t) { return t == 1 ? "AMBER" : t == 2 ? "GREEN" : t == 3 ? "NIGHT" : "BLUE"; }
        public static string AccessName(FireAccess a) { return a == FireAccess.OwnerOnly ? "OWNER" : a == FireAccess.FactionOnly ? "FACTION" : "ACCESS"; }
        public static string AimName(AimAt a) { return a == AimAt.Weapons ? "WEAPONS" : a == AimAt.Propulsion ? "PROPULSION" : a == AimAt.Power ? "POWER" : "CENTRE"; }

        /// COPY TO BAY: the source's settings for another missile, which keeps its own GPS point and its
        /// owner's WHO MAY FIRE choice. PURE.
        public static Settings BayCopy(Settings src, Settings dst)
        {
            var n = Settings.Parse(src.Serialize());
            n.Gps = dst.Gps; n.Access = dst.Access;
            return n;
        }

        /// Apply a settings command to a copy of the settings. PURE.
        public static string Edit(Settings s, Command c)
        {
            switch (c.Kind)
            {
                case Cmd.Mode: s.Mode = s.Mode == TargetMode.HostTarget ? TargetMode.GpsNeighbourhood : TargetMode.HostTarget; return "Mode: " + (s.Mode == TargetMode.HostTarget ? "HOST" : "GPS");
                case Cmd.Auto: s.AutoLaunch = !s.AutoLaunch; return "Auto-launch " + (s.AutoLaunch ? "ON" : "OFF");
                case Cmd.Toggle:
                    if (Btn.RowKey[c.Row] == "#Host") { s.UseHostTarget = !s.UseHostTarget; return "Capture host " + (s.UseHostTarget ? "ON" : "OFF"); }
                    if (Btn.RowKey[c.Row] == "#Aim") { s.Aim = (AimAt)(((int)s.Aim + 1) % 4); return "Aim at " + AimName(s.Aim); }
                    if (Btn.RowKey[c.Row] == "#Guard") { s.FriendlyGuard = !s.FriendlyGuard; return "Friendly guard " + (s.FriendlyGuard ? "ON" : "OFF"); }
                    if (Btn.RowKey[c.Row] == "#Theme") { s.Theme = (s.Theme + 1) % 4; return "Theme: " + ThemeName(s.Theme); }
                    if (Btn.RowKey[c.Row] == "#Training") { s.Training = !s.Training; return s.Training ? "TRAINING ON: warheads never arm" : "Training off"; }
                    if (Btn.RowKey[c.Row] == "#Access") { s.Access = (FireAccess)(((int)s.Access + 1) % 3); return "Who may fire: " + AccessName(s.Access); }
                    s.ClusterOn = !s.ClusterOn; return "Cluster " + (s.ClusterOn ? "ON" : "OFF");
                case Cmd.Num:
                    string k = Btn.RowKey[c.Row];
                    s[k] = (float)Math.Round((s[k] + c.Sign * Btn.Step[c.Row]) / Btn.Step[c.Row]) * Btn.Step[c.Row];
                    return null;
            }
            return null;
        }
    }

    /// Between two redraws the game ticks ten times; a quick click fits in that gap. Every tick goes in
    /// here; the screen drains it in order on the next redraw. PURE.
    public class TouchLatch
    {
        struct Ev { public bool Press, Over; public float X, Y; }
        readonly List<Ev> m_ev = new List<Ev>();
        public bool Over, Down;
        public float X, Y;
        public int Dropped;

        public void Move(bool over, float x, float y, bool down) { Over = over; if (over) { X = x; Y = y; } Down = down; }
        public void Press(float x, float y) { Add(true, true, x, y); }
        public void Release(bool over, float x, float y) { Add(false, over, x, y); }
        void Add(bool press, bool over, float x, float y) { if (m_ev.Count >= 32) { Dropped++; return; } m_ev.Add(new Ev { Press = press, Over = over, X = x, Y = y }); }

        /// offset = where the surface starts in the layout's coordinates (the viewport position).
        public void Drain(TouchUi ui, Vector2 offset, List<Command> cmds)
        {
            ui.Draw++;
            for (int i = 0; i < m_ev.Count; i++)
            {
                var e = m_ev[i];
                ui.Handle(e.Over, e.X + offset.X, e.Y + offset.Y, e.Press, !e.Press, cmds);
            }
            m_ev.Clear();
            ui.Handle(Over, X + offset.X, Y + offset.Y, false, false, cmds);
            ui.Frame(Down, cmds);
        }

        public void Clear() { m_ev.Clear(); }
    }

    /// The LCD quad of our model in the block's own frame, in units of half the block size (measured from
    /// the shipped .mwm: large x -0.387..0.312, y 0.038..0.612, z -1.2075; small = the same * 0.2).
    /// u runs left to right and v top to bottom as the viewer sees it; local X runs the other way.
    public static class ScreenQuad
    {
        public const double X0 = 0.31, UW = 0.56, Y0 = 0.49, VH = 0.46, Z = -0.966;

        /// Ray (block-local, metres) to (u, v). False when it misses, is behind, parallel or out of reach.
        public static bool Ray(Vector3D from, Vector3D dir, double half, double maxDist, out double u, out double v, out double t)
        {
            u = v = t = 0;
            if (dir.Z < 1e-6) return false;                 // must look at the front (-Z) face from outside
            t = (Z * half - from.Z) / dir.Z;
            if (t < 0 || t > maxDist) return false;
            var p = from + dir * t;
            u = (X0 * half - p.X) / (UW * half);
            v = (Y0 * half - p.Y) / (VH * half);
            return u >= 0 && u <= 1 && v >= 0 && v <= 1;
        }
    }

    /// The flat-panel fallback (from Hopeless God's Eye): the face of the block's box that the ray enters,
    /// inset 6% and fitted to the surface's aspect, screen-up along the box axis nearest the block's up.
    /// Right for plain flat LCD panels. PURE.
    public static class FaceRect
    {
        public static bool Ray(Vector3D boxMin, Vector3D boxMax, Vector3D from, Vector3D dir, double aspect, double maxDist, out double u, out double v, out double t)
        {
            u = v = t = 0;
            double tmin = double.NegativeInfinity, tmax = double.PositiveInfinity; int axis = -1, side = 0;
            for (int k = 0; k < 3; k++)
            {
                double o = k == 0 ? from.X : k == 1 ? from.Y : from.Z, d = k == 0 ? dir.X : k == 1 ? dir.Y : dir.Z;
                double lo = k == 0 ? boxMin.X : k == 1 ? boxMin.Y : boxMin.Z, hi = k == 0 ? boxMax.X : k == 1 ? boxMax.Y : boxMax.Z;
                if (Math.Abs(d) < 1e-12) { if (o < lo || o > hi) return false; continue; }
                double t1 = (lo - o) / d, t2 = (hi - o) / d; int s1 = -1;
                if (t1 > t2) { double tt = t1; t1 = t2; t2 = tt; s1 = 1; }
                if (t1 > tmin) { tmin = t1; axis = k; side = s1; }
                if (t2 < tmax) tmax = t2;
            }
            if (axis < 0 || tmin > tmax || tmin < 0 || tmin > maxDist) return false;
            Vector3D c = (boxMin + boxMax) * 0.5, half = (boxMax - boxMin) * 0.5;
            Vector3D nrm = Axis(axis) * side;
            Vector3D fc = c + nrm * Comp(half, axis);
            int a1 = (axis + 1) % 3, a2 = (axis + 2) % 3;
            int upAxis = a1 == 1 || a2 == 1 ? 1 : (Math.Abs(Comp(half, a1)) >= Math.Abs(Comp(half, a2)) ? a1 : a2);   // block up (Y) when it lies in the face
            int rightAxis = upAxis == a1 ? a2 : a1;
            Vector3D upV = Axis(upAxis), rightV = Vector3D.Cross(upV, nrm);
            double w = Comp(half, rightAxis) * 2 * 0.94, h = Comp(half, upAxis) * 2 * 0.94;
            if (aspect > 0) { if (w / h > aspect) w = h * aspect; else h = w / aspect; }
            Vector3D U = Vector3D.Normalize(rightV) * w, V = -upV * h, O = fc - U * 0.5 - V * 0.5;
            t = tmin;
            Vector3D p = from + dir * t - O;
            u = Vector3D.Dot(p, U) / U.LengthSquared(); v = Vector3D.Dot(p, V) / V.LengthSquared();
            return u >= 0 && u <= 1 && v >= 0 && v <= 1;
        }
        static Vector3D Axis(int k) { return k == 0 ? Vector3D.UnitX : k == 1 ? Vector3D.UnitY : Vector3D.UnitZ; }
        static double Comp(Vector3D v, int k) { return k == 0 ? v.X : k == 1 ? v.Y : v.Z; }
    }

    // ======================= GAME SIDE =======================

    /// A screen app that takes touch.
    public interface ITouchScreen
    {
        TouchLatch Latch { get; }
        IMyCubeBlock CubeBlock { get; }
        string LogId { get; }
        bool TryAim(Vector3D from, Vector3D dir, double extra, out float x, out float y, out double t);
    }

    public static class TouchScreens { public static readonly List<ITouchScreen> Live = new List<ITouchScreen>(); }

    public static class MissileTouch
    {
        static readonly MyStringId[] Guarded =
        {
            MyControlsSpace.PRIMARY_TOOL_ACTION, MyControlsSpace.SECONDARY_TOOL_ACTION,
            MyControlsSpace.TOOLBAR_NEXT_ITEM, MyControlsSpace.TOOLBAR_PREV_ITEM,
            MyControlsSpace.CAMERA_ZOOM_IN, MyControlsSpace.CAMERA_ZOOM_OUT,
        };

        static ITouchScreen s_aimed;
        static bool s_downOnScreen, s_blocked;
        static int s_lastSend, s_probe = -1, s_probeTicks;
        static readonly List<IHitInfo> s_hits = new List<IHitInfo>();
        static readonly Dictionary<long, int> s_server = new Dictionary<long, int>();
        static readonly List<long> s_expired = new List<long>();
        public static int AimTicks, Presses, Clicks, Occluded, Stops, Requests;
        public static string Path = "none yet";
        static bool s_firstLogged;

        public static void Unload()
        {
            s_aimed = null; s_downOnScreen = false; s_blocked = false; s_probe = -1;
            s_server.Clear();
        }

        // ---------------- client: every tick ----------------
        public static void ClientTick(int tick)
        {
            var session = MyAPIGateway.Session;
            var input = MyAPIGateway.Input;
            var player = session != null ? session.Player : null;
            var cam = session != null ? session.Camera : null;
            if (input == null || player == null || cam == null || TouchScreens.Live.Count == 0 || !Config.Touch) { Leave(tick); return; }

            // Only from the player's own eyes or a seat: never through a camera block or spectator.
            var cc = session.CameraController;
            bool ownView = cc is IMyCharacter || cc is Sandbox.ModAPI.IMyShipController;
            bool busy = false;
            try { busy = MyAPIGateway.Gui.IsCursorVisible || MyAPIGateway.Gui.ChatEntryVisible; } catch { }

            ITouchScreen best = null; float bx = 0, by = 0; double bt = double.MaxValue;
            if (ownView && !busy)
            {
                MatrixD cm = cam.WorldMatrix;
                Vector3D from = cm.Translation, dir = cm.Forward;
                double extra = 0;
                var ch = player.Character;
                if (ch != null) extra = Math.Min(10, Math.Max(0, Vector3D.Distance(from, ch.WorldMatrix.Translation + ch.WorldMatrix.Up * 1.6) - 0.3));
                var live = TouchScreens.Live;
                for (int i = 0; i < live.Count; i++)
                {
                    float x, y; double t;
                    if (live[i].TryAim(from, dir, extra, out x, out y, out t) && t < bt)
                    {
                        if (!Visible(live[i], from, dir, t, ch)) { Occluded++; continue; }
                        best = live[i]; bt = t; bx = x; by = y;
                    }
                }
            }

            bool down = input.IsLeftMousePressed();
            bool pressed = input.IsNewLeftMousePressed();
            bool released = input.IsNewLeftMouseReleased();

            if (s_aimed != null && s_aimed != best)
            {
                s_aimed.Latch.Move(false, 0, 0, false);
                if (s_downOnScreen) s_aimed.Latch.Release(false, 0, 0);
                s_downOnScreen = false;
            }
            s_aimed = best;

            if (best != null)
            {
                AimTicks++;
                if (!s_firstLogged) { s_firstLogged = true; Credit.Log("touch: first aim on " + best.LogId + " at " + bx.ToString("0") + "," + by.ToString("0") + " px, " + bt.ToString("0.00") + " m"); }
                best.Latch.Move(true, bx, by, down);
                if (pressed) { best.Latch.Press(bx, by); s_downOnScreen = true; Presses++; }
                if (released && s_downOnScreen) { best.Latch.Release(true, bx, by); s_downOnScreen = false; Clicks++; }
            }
            else if (released) s_downOnScreen = false;

            Guard(best != null, tick, down || input.IsRightMousePressed());
        }

        /// Nothing between the eye and the screen except our own block (and the player's own body).
        static bool Visible(ITouchScreen s, Vector3D from, Vector3D dir, double t, IMyCharacter me)
        {
            var blk = s.CubeBlock;
            s_hits.Clear();
            try { MyAPIGateway.Physics.CastRay(from, from + dir * t, s_hits); } catch { return true; }
            for (int i = 0; i < s_hits.Count; i++)
            {
                var e = s_hits[i].HitEntity;
                if (e == null) continue;
                var top = e.GetTopMostParent();
                if (me != null && (e == me || top == me)) continue;
                if (top != blk.CubeGrid) return false;
                // on our grid: the hit cell must be one of our block's cells
                var cell = blk.CubeGrid.WorldToGridInteger(s_hits[i].Position + dir * 0.02);
                return cell.X >= blk.Min.X && cell.X <= blk.Max.X && cell.Y >= blk.Min.Y && cell.Y <= blk.Max.Y && cell.Z >= blk.Min.Z && cell.Z <= blk.Max.Z;
            }
            return true;
        }

        static void Leave(int tick)
        {
            if (s_aimed != null) { s_aimed.Latch.Move(false, 0, 0, false); if (s_downOnScreen) s_aimed.Latch.Release(false, 0, 0); }
            s_aimed = null; s_downOnScreen = false;
            Guard(false, tick, false);
        }

        static void Guard(bool want, int tick, bool buttonHeld)
        {
            if (want != s_blocked || (want && tick - s_lastSend > 120))
            {
                s_blocked = want; s_lastSend = tick;
                Request(want);
                if (want) s_probeTicks = 0;
            }
            if (!s_blocked) return;
            if (buttonHeld && s_probe < 0 && ++s_probeTicks > 20)
            {
                bool reached = !MyAPIGateway.Input.IsGameControlPressed(MyControlsSpace.PRIMARY_TOOL_ACTION)
                            && !MyAPIGateway.Input.IsGameControlPressed(MyControlsSpace.SECONDARY_TOOL_ACTION);
                s_probe = reached ? 1 : 0;
                Credit.Log("touch: tool switch-off " + (reached ? "confirmed on this machine (" : "did NOT reach this machine, stopping shots each tick (") + Path + ")");
            }
            if (buttonHeld && s_probe != 1) StopShooting();
        }

        static void StopShooting()
        {
            try
            {
                var ce = MyAPIGateway.Session.ControlledObject as Sandbox.Game.Entities.IMyControllableEntity;
                if (ce == null) return;
                ce.EndShoot(MyShootActionEnum.PrimaryAction);
                ce.EndShoot(MyShootActionEnum.SecondaryAction);
                Stops++;
            }
            catch { }
        }

        static void Request(bool block)
        {
            Requests++;
            try
            {
                if (MissileSession.IsServer)
                {
                    var p = MyAPIGateway.Session.Player;
                    if (p != null) ServerApply(p.IdentityId, block, MissileSession.Tick);
                    if (Path == "none yet") Path = "server call";
                }
                else
                {
                    MissileSession.Instance.SendGuard(block);
                    if (Path == "none yet") Path = "asked the server";
                }
            }
            catch (Exception e) { Credit.Log("touch: tool switch-off request failed: " + e.Message); }
        }

        // ---------------- server ----------------
        public static void ServerRequest(ulong sender, bool block)
        {
            long id = MyAPIGateway.Players.TryGetIdentityId(sender);
            if (id == 0) return;
            ServerApply(id, block, MissileSession.Tick);
        }

        /// A keep-alive applies again too, so another mod that switched the tools back on is overruled.
        static void ServerApply(long identity, bool block, int tick)
        {
            bool had = s_server.ContainsKey(identity);
            if (block) s_server[identity] = tick; else s_server.Remove(identity);
            if (!block && !had) return;
            for (int i = 0; i < Guarded.Length; i++)
                MyVisualScriptLogicProvider.SetPlayerInputBlacklistState(Guarded[i].String, identity, !block);
        }

        /// A client that stops talking gets its controls back after five seconds.
        public static void ServerTick(int tick)
        {
            if (s_server.Count == 0) return;
            s_expired.Clear();
            foreach (var kv in s_server) if (tick - kv.Value > 300) s_expired.Add(kv.Key);
            for (int i = 0; i < s_expired.Count; i++) ServerApply(s_expired[i], false, tick);
        }

        public static string Stats()
        {
            return "touch: aim " + AimTicks + " ticks, " + Presses + " presses, " + Clicks + " clicks, occluded " + Occluded + ", tool requests " + Requests + " (" + Path + "), shot stops " + Stops;
        }
    }
}
