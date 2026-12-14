// Hopeless Battleship -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// TOUCH on flat LCD panels: aim and left-click. Ported from Hopeless Missile (measured there): the aim ray
// is cut against the panel box; only from the player's own eyes or a seat; nothing may stand between the
// eye and the panel; while the player aims at a board, tools and weapons do not fire (server switches the
// tool controls off for that player, keep-alive every 2 s, expires after 5 s).
using System;
using System.Collections.Generic;
using Sandbox.Game;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace HopelessBattleship
{
    /// Box face of a flat panel -> u, v in 0..1 over the face (as God's Eye / Hopeless Missile). PURE.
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
            int upAxis = a1 == 1 || a2 == 1 ? 1 : (Math.Abs(Comp(half, a1)) >= Math.Abs(Comp(half, a2)) ? a1 : a2);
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

    /// Between two redraws the game ticks ten times; a quick click fits in that gap. PURE.
    public class TouchLatch
    {
        public struct Ev { public bool Press; public float X, Y; }
        public readonly List<Ev> Events = new List<Ev>();
        public bool Over; public float X, Y;
        public int Dropped;
        public void Move(bool over, float x, float y) { Over = over; if (over) { X = x; Y = y; } }
        public void Add(bool press, float x, float y) { if (Events.Count >= 32) { Dropped++; return; } Events.Add(new Ev { Press = press, X = x, Y = y }); }
    }

    public interface ITouchScreen
    {
        TouchLatch Latch { get; }
        IMyCubeBlock CubeBlock { get; }
        bool TryAim(Vector3D from, Vector3D dir, out float x, out float y, out double t);
    }

    public static class Touch
    {
        public const double Reach = 10;
        public static readonly List<ITouchScreen> Live = new List<ITouchScreen>();
        static readonly MyStringId[] Guarded =
        {
            MyControlsSpace.PRIMARY_TOOL_ACTION, MyControlsSpace.SECONDARY_TOOL_ACTION,
            MyControlsSpace.TOOLBAR_NEXT_ITEM, MyControlsSpace.TOOLBAR_PREV_ITEM,
            MyControlsSpace.CAMERA_ZOOM_IN, MyControlsSpace.CAMERA_ZOOM_OUT,
        };
        static ITouchScreen s_aimed;
        static bool s_down, s_blocked;
        static int s_lastSend;
        static readonly List<IHitInfo> s_hits = new List<IHitInfo>();
        static readonly Dictionary<long, int> s_server = new Dictionary<long, int>();
        static readonly List<long> s_expired = new List<long>();
        public static int AimTicks, Clicks, Occluded;

        public static void Unload() { Live.Clear(); s_aimed = null; s_server.Clear(); }

        /// Flat LCD panel aim (box face, fitted to the surface aspect).
        public static bool FlatAim(IMyCubeBlock b, Vector2 surf, Vector3D from, Vector3D dir, out float x, out float y, out double t)
        {
            x = y = 0; t = 0;
            if (b == null || b.Closed || !(b is IMyTextPanel)) return false;
            var ent = (IMyEntity)b;
            double r = Reach + ent.LocalAABB.HalfExtents.Length();
            if (Vector3D.DistanceSquared(from, ent.WorldMatrix.Translation) > r * r) return false;
            MatrixD inv = MatrixD.Invert(ent.WorldMatrix);
            var bb = ent.LocalAABB; double u, v;
            if (!FaceRect.Ray(bb.Min, bb.Max, Vector3D.Transform(from, inv), Vector3D.TransformNormal(dir, inv), surf.X / Math.Max(1f, surf.Y), Reach, out u, out v, out t)) return false;
            x = (float)(u * surf.X); y = (float)(v * surf.Y);
            return true;
        }

        public static void ClientTick(int tick)
        {
            var session = MyAPIGateway.Session; var input = MyAPIGateway.Input;
            var player = session != null ? session.Player : null; var cam = session != null ? session.Camera : null;
            if (input == null || player == null || cam == null || Live.Count == 0) { Leave(tick); return; }
            var cc = session.CameraController;
            bool ownView = cc is IMyCharacter || cc is Sandbox.ModAPI.IMyShipController;
            bool busy = false; try { busy = MyAPIGateway.Gui.IsCursorVisible || MyAPIGateway.Gui.ChatEntryVisible; } catch { }
            ITouchScreen best = null; float bx = 0, by = 0; double bt = double.MaxValue;
            if (ownView && !busy)
            {
                MatrixD cm = cam.WorldMatrix; Vector3D from = cm.Translation, dir = cm.Forward;
                foreach (var s in Live)
                {
                    float x, y; double t;
                    if (s.TryAim(from, dir, out x, out y, out t) && t < bt)
                    {
                        if (!Visible(s, from, dir, t, player.Character)) { Occluded++; continue; }
                        best = s; bt = t; bx = x; by = y;
                    }
                }
            }
            if (s_aimed != null && s_aimed != best) { s_aimed.Latch.Move(false, 0, 0); if (s_down) s_aimed.Latch.Add(false, -1, -1); s_down = false; }
            s_aimed = best;
            bool pressed = input.IsNewLeftMousePressed(), released = input.IsNewLeftMouseReleased();
            if (best != null)
            {
                AimTicks++;
                best.Latch.Move(true, bx, by);
                if (pressed) { best.Latch.Add(true, bx, by); s_down = true; }
                if (released && s_down) { best.Latch.Add(false, bx, by); s_down = false; Clicks++; }
            }
            else if (released) s_down = false;
            Guard(best != null, tick);
        }

        static bool Visible(ITouchScreen s, Vector3D from, Vector3D dir, double t, IMyCharacter me)
        {
            var blk = s.CubeBlock; s_hits.Clear();
            try { MyAPIGateway.Physics.CastRay(from, from + dir * t, s_hits); } catch { return true; }
            foreach (var h in s_hits)
            {
                var e = h.HitEntity; if (e == null) continue;
                var top = e.GetTopMostParent();
                if (me != null && (e == me || top == me)) continue;
                if (top != blk.CubeGrid) return false;
                var cell = blk.CubeGrid.WorldToGridInteger(h.Position + dir * 0.02);
                return cell.X >= blk.Min.X && cell.X <= blk.Max.X && cell.Y >= blk.Min.Y && cell.Y <= blk.Max.Y && cell.Z >= blk.Min.Z && cell.Z <= blk.Max.Z;
            }
            return true;
        }

        static void Leave(int tick) { if (s_aimed != null) s_aimed.Latch.Move(false, 0, 0); s_aimed = null; s_down = false; Guard(false, tick); }

        static void Guard(bool want, int tick)
        {
            if (want == s_blocked && !(want && tick - s_lastSend > 120)) return;
            s_blocked = want; s_lastSend = tick;
            if (BsSession.Instance != null) BsSession.Instance.RequestGuard(want);
        }

        // ---- server
        public static void ServerApply(long identity, bool block, int tick)
        {
            bool had = s_server.ContainsKey(identity);
            if (block) s_server[identity] = tick; else s_server.Remove(identity);
            if (!block && !had) return;
            foreach (var g in Guarded) MyVisualScriptLogicProvider.SetPlayerInputBlacklistState(g.String, identity, !block);
        }

        public static void ServerTick(int tick)
        {
            s_expired.Clear();
            foreach (var kv in s_server) if (tick - kv.Value > 300) s_expired.Add(kv.Key);
            foreach (var id in s_expired) ServerApply(id, false, tick);
        }
    }
}
