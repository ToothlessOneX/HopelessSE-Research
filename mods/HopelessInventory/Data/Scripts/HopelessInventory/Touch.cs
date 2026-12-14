// Hopeless Inventory -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// TOUCH ON THE MANAGER'S OWN SCREEN, WITHOUT ANOTHER MOD (the Hopeless Missile touch system, cut down).
//
//   missed clicks    the aim is read EVERY game tick and each press and release is queued with the pixel
//                    where it happened; the screen replays the queue on its next redraw (6 a second while aimed)
//   cursor offset    the screen rectangle is the real LCD quad of our own laptop model (measured from the model
//                    data; the .mwm read-back differs by at most 0.0006 m), so no calibration is needed
//   clicks fire      while the aim is on the screen the tool buttons, toolbar wheel and zoom are switched off
//                    for that player (server call), and on again when the aim leaves or after 5 s of silence
//   occlusion        a screen behind another block cannot be touched
//
// What touch does: page tabs (INV / QUOTA / PROD / LEDGER / PLAN / GRAPH / AUTO), - / + on each QUOTAS row, < > on GRAPH. A quota change
// is a request to the server, which checks terminal access and writes the [Quotas] line in Custom Data.
using System;
using System.Collections.Generic;
using Sandbox.Game;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace HopelessInventory
{
    // ======================= PURE =======================

    public struct Hit { public RectangleF R; public int Id; public string Key; }
    public struct TouchCmd { public string Key; public int Sign; }

    public static class Btn
    {
        public const int None = -1, Tab = 1, Auto = 9, Minus = 20, Plus = 21, GraphPrev = 30, GraphNext = 31;    // Tab + page
        public static bool Repeats(int id) { return id == Minus || id == Plus; }
    }

    /// Touch state of one screen. Page -1 = pages rotate. Tabs fire on release inside the button; - / + fire on
    /// press and repeat while held (after 0.5 s, 6 a second).
    public class TouchUi
    {
        public int Graph;
        public int Page = -1, Hover = Btn.None, Pressed = Btn.None, Held, Draw, Clicks, Presses;
        public string HoverKey, PressedKey, Toast = ""; public int ToastUntil = -1;
        public bool Over; public float X, Y;
        public readonly List<Hit> Hits = new List<Hit>();
        public void Say(string t) { Toast = t; ToastUntil = Draw + 12; }
        public bool ShowToast { get { return Draw <= ToastUntil && Toast.Length > 0; } }

        public int HitAt(float x, float y, out Hit hit)
        {
            for (int i = Hits.Count - 1; i >= 0; i--) if (Hits[i].R.Contains(new Vector2(x, y))) { hit = Hits[i]; return hit.Id; }
            hit = new Hit { Id = Btn.None }; return Btn.None;
        }

        public void Handle(bool over, float x, float y, bool press, bool release, List<TouchCmd> cmds)
        {
            Over = over; if (over) { X = x; Y = y; }
            Hit h = new Hit { Id = Btn.None }; if (over) HitAt(x, y, out h); Hover = h.Id; HoverKey = Hover != Btn.None ? h.Key : null;
            if (press)
            {
                Presses++; Pressed = Hover; PressedKey = HoverKey; Held = 0;
                if (Pressed != Btn.None && Btn.Repeats(Pressed)) Fire(Pressed, PressedKey, cmds);
            }
            else if (release)
            {
                if (Pressed != Btn.None && Hover == Pressed && HoverKey == PressedKey && !Btn.Repeats(Pressed)) Fire(Pressed, PressedKey, cmds);
                Pressed = Btn.None; PressedKey = null; Held = 0;
            }
        }

        /// Once per redraw, after the queued events: hold-to-repeat for - / +.
        public void Frame(bool down, List<TouchCmd> cmds)
        {
            if (!down && Pressed != Btn.None && !Over) { Pressed = Btn.None; PressedKey = null; }
            if (down && Pressed != Btn.None && Btn.Repeats(Pressed) && Hover == Pressed && HoverKey == PressedKey) { if (++Held >= 4) Fire(Pressed, PressedKey, cmds); }
            else Held = 0;
        }

        void Fire(int id, string key, List<TouchCmd> cmds)
        {
            Clicks++;
            if (id == Btn.Auto) { Page = -1; Say("Pages rotate"); }
            else if (id >= Btn.Tab && id < Btn.Tab + Layout.Pages) Page = id - Btn.Tab;
            else if (id == Btn.GraphPrev) Graph--;
            else if (id == Btn.GraphNext) Graph++;
            else if ((id == Btn.Minus || id == Btn.Plus) && key != null) cmds.Add(new TouchCmd { Key = key, Sign = id == Btn.Plus ? 1 : -1 });
        }
    }

    /// Between two redraws the game ticks several times; a quick click fits in that gap. PURE.
    public class TouchLatch
    {
        struct Ev { public bool Press, Over; public float X, Y; }
        readonly List<Ev> m_ev = new List<Ev>();
        public bool Over, Down; public float X, Y; public int Dropped;
        public void Move(bool over, float x, float y, bool down) { Over = over; if (over) { X = x; Y = y; } Down = down; }
        public void Press(float x, float y) { Add(true, true, x, y); }
        public void Release(bool over, float x, float y) { Add(false, over, x, y); }
        void Add(bool press, bool over, float x, float y) { if (m_ev.Count >= 32) { Dropped++; return; } m_ev.Add(new Ev { Press = press, Over = over, X = x, Y = y }); }
        public void Drain(TouchUi ui, Vector2 offset, List<TouchCmd> cmds)
        {
            ui.Draw++;
            for (int i = 0; i < m_ev.Count; i++) { var e = m_ev[i]; ui.Handle(e.Over, e.X + offset.X, e.Y + offset.Y, e.Press, !e.Press, cmds); }
            m_ev.Clear();
            ui.Handle(Over, X + offset.X, Y + offset.Y, false, false, cmds);
            ui.Frame(Down, cmds);
        }
    }

    /// The LCD quad of the laptop model in the block's own frame, in half-block units (measured: model data
    /// out/mesh.txt, part CockpitScreen_01; UV (0,0) = the viewer's top-left). The lid leans back 15 degrees.
    public static class ScreenQuad
    {
        public static readonly Vector3D TL = new Vector3D(0.8, 0.435883, 0.762144), TR = new Vector3D(-0.8, 0.435883, 0.762144), BL = new Vector3D(0.8, -0.530043, 0.503325);

        /// Ray (block-local, metres) to (u, v) over the visible surface. False when it misses, hits the back,
        /// is parallel or is out of reach.
        public static bool Ray(Vector3D from, Vector3D dir, double half, double maxDist, out double u, out double v, out double t)
        {
            u = v = t = 0;
            Vector3D o = TL * half, U = (TR - TL) * half, V = (BL - TL) * half;
            Vector3D n = Vector3D.Cross(V, U);                    // out of the screen face, towards the viewer (model normal 0, 0.26, -0.97)
            double dn = Vector3D.Dot(dir, n);
            if (dn > -1e-9) return false;                         // from behind, or parallel
            t = Vector3D.Dot(o - from, n) / dn;
            if (t < 0 || t > maxDist) return false;
            Vector3D p = from + dir * t - o;
            u = Vector3D.Dot(p, U) / U.LengthSquared(); v = Vector3D.Dot(p, V) / V.LengthSquared();
            return u >= 0 && u <= 1 && v >= 0 && v <= 1;
        }
    }

    // ======================= GAME SIDE (client) =======================

    public static class InvTouch
    {
        static readonly MyStringId[] Guarded =
        {
            MyControlsSpace.PRIMARY_TOOL_ACTION, MyControlsSpace.SECONDARY_TOOL_ACTION,
            MyControlsSpace.TOOLBAR_NEXT_ITEM, MyControlsSpace.TOOLBAR_PREV_ITEM,
            MyControlsSpace.CAMERA_ZOOM_IN, MyControlsSpace.CAMERA_ZOOM_OUT,
        };
        static InventoryManager s_aimed;
        static bool s_downOnScreen, s_blocked;
        static int s_lastSend;
        static readonly List<IHitInfo> s_hits = new List<IHitInfo>();
        static readonly Dictionary<long, int> s_server = new Dictionary<long, int>();
        static readonly List<long> s_expired = new List<long>();
        public static int AimTicks, Presses, Clicks, Occluded, Requests, Edits, EditsRefused;
        static bool s_firstLogged;
        public static InventoryManager Aimed { get { return s_aimed; } }

        public static void Unload() { s_aimed = null; s_downOnScreen = false; s_blocked = false; s_server.Clear(); }

        public static void ClientTick(int tick, List<InventoryManager> all)
        {
            var session = MyAPIGateway.Session; var input = MyAPIGateway.Input;
            var player = session != null ? session.Player : null; var cam = session != null ? session.Camera : null;
            if (input == null || player == null || cam == null || all.Count == 0) { Leave(tick); return; }
            var cc = session.CameraController;
            bool ownView = cc is IMyCharacter || cc is Sandbox.ModAPI.IMyShipController;     // never through a camera or spectator
            bool busy = false;
            try { busy = MyAPIGateway.Gui.IsCursorVisible || MyAPIGateway.Gui.ChatEntryVisible; } catch { }

            InventoryManager best = null; float bx = 0, by = 0; double bt = double.MaxValue;
            if (ownView && !busy)
            {
                MatrixD cm = cam.WorldMatrix; Vector3D from = cm.Translation, dir = cm.Forward;
                var ch = player.Character;
                double extra = ch != null ? Math.Min(10, Math.Max(0, Vector3D.Distance(from, ch.WorldMatrix.Translation + ch.WorldMatrix.Up * 1.6) - 0.3)) : 0;
                foreach (var m in all)
                {
                    float x, y; double t;
                    if (m.TryAim(from, dir, extra, out x, out y, out t) && t < bt)
                    {
                        if (!Visible(m.Block, from, dir, t, ch)) { Occluded++; continue; }
                        best = m; bt = t; bx = x; by = y;
                    }
                }
            }
            bool down = input.IsLeftMousePressed(), pressed = input.IsNewLeftMousePressed(), released = input.IsNewLeftMouseReleased();
            if (s_aimed != null && s_aimed != best)
            {
                s_aimed.Latch.Move(false, 0, 0, false);
                if (s_downOnScreen) s_aimed.Latch.Release(false, 0, 0);
                s_downOnScreen = false;
                s_aimed.TouchFrame();                  // one last redraw without the hover
            }
            s_aimed = best;
            if (best != null)
            {
                AimTicks++;
                if (!s_firstLogged) { s_firstLogged = true; Credit.Log("touch: first aim on " + best.Id + " at " + bx.ToString("0") + "," + by.ToString("0") + " px, " + bt.ToString("0.00") + " m"); }
                best.Latch.Move(true, bx, by, down);
                if (pressed) { best.Latch.Press(bx, by); s_downOnScreen = true; Presses++; }
                if (released && s_downOnScreen) { best.Latch.Release(true, bx, by); s_downOnScreen = false; Clicks++; }
                if (tick % 10 == 0) best.TouchFrame();
            }
            else if (released) s_downOnScreen = false;
            Guard(best != null, tick);
        }

        static bool Visible(IMyTerminalBlock blk, Vector3D from, Vector3D dir, double t, IMyCharacter me)
        {
            s_hits.Clear();
            try { MyAPIGateway.Physics.CastRay(from, from + dir * t, s_hits); } catch { return true; }
            for (int i = 0; i < s_hits.Count; i++)
            {
                var e = s_hits[i].HitEntity; if (e == null) continue;
                var top = e.GetTopMostParent();
                if (me != null && (e == me || top == me)) continue;
                if (top != blk.CubeGrid) return false;
                var cell = blk.CubeGrid.WorldToGridInteger(s_hits[i].Position + dir * 0.02);
                return cell.X >= blk.Min.X && cell.X <= blk.Max.X && cell.Y >= blk.Min.Y && cell.Y <= blk.Max.Y && cell.Z >= blk.Min.Z && cell.Z <= blk.Max.Z;
            }
            return true;
        }

        static void Leave(int tick)
        {
            if (s_aimed != null) { s_aimed.Latch.Move(false, 0, 0, false); if (s_downOnScreen) s_aimed.Latch.Release(false, 0, 0); }
            s_aimed = null; s_downOnScreen = false;
            Guard(false, tick);
        }

        static void Guard(bool want, int tick)
        {
            if (want == s_blocked && !(want && tick - s_lastSend > 120)) return;
            s_blocked = want; s_lastSend = tick; Requests++;
            try
            {
                if (Session.IsServer) { var p = MyAPIGateway.Session.Player; if (p != null) ServerGuard(p.IdentityId, want, tick); }
                else Session.Send(Session.MsgGuard, 0, want ? "1" : "0");
            }
            catch (Exception e) { Credit.Log("touch: tool switch-off request failed: " + e.Message); }
        }

        // ---------------- server ----------------
        /// A keep-alive applies again, so another mod that switched the tools back on is overruled.
        public static void ServerGuard(long identity, bool block, int tick)
        {
            bool had = s_server.ContainsKey(identity);
            if (block) s_server[identity] = tick; else s_server.Remove(identity);
            if (!block && !had) return;
            for (int i = 0; i < Guarded.Length; i++) MyVisualScriptLogicProvider.SetPlayerInputBlacklistState(Guarded[i].String, identity, !block);
        }

        /// A client that stops talking gets its controls back after five seconds.
        public static void ServerTick(int tick)
        {
            if (s_server.Count == 0) return;
            s_expired.Clear();
            foreach (var kv in s_server) if (tick - kv.Value > 300) s_expired.Add(kv.Key);
            foreach (var id in s_expired) ServerGuard(id, false, tick);
        }

        /// Server: a quota click. Terminal access is checked here, not on the client.
        public static void ServerEdit(long identity, long managerId, string key, int sign, List<InventoryManager> all)
        {
            foreach (var m in all)
            {
                if (m.Block == null || m.Block.EntityId != managerId) continue;
                if (!m.Block.HasPlayerAccess(identity)) { EditsRefused++; Credit.Log("touch: quota edit refused (no terminal access) on " + m.Id + " for identity " + identity); return; }
                double nv; m.Block.CustomData = QuotaEdit.Apply(m.Block.CustomData, key, sign, out nv);
                Edits++;
                if (Edits <= 5 || Edits % 50 == 0) Credit.Log("touch: quota " + Items.QuotaName(key) + " = " + nv + " on " + m.Id + " (edit " + Edits + ")");
                return;
            }
        }

        public static string Stats() { return "touch: aim " + AimTicks + " ticks, " + Presses + " presses, " + Clicks + " clicks, occluded " + Occluded + ", tool requests " + Requests + ", quota edits " + Edits + " (" + EditsRefused + " refused)"; }
    }
}
