// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessMissile
{
    /// TV guidance, client side. When the local player looks through a camera on a flying missile:
    ///   hold right mouse = steer with the mouse; release = hold that heading;
    ///   left click = lock what is under the crosshair; middle click = back to autonomous guidance.
    /// The camera view itself is vanilla's (entered with the block's own "View" action), so it fixes nothing
    /// in the game and exits with the normal key.
    public static class OperatorClient
    {
        public const int Presence = 0, Steer = 1, LockEntity = 2, LockPoint = 3, Auto = 4;
        const double Sens = 0.05;            // rad/s of turn per mouse unit per frame
        const double MaxRate = 3.0;

        static IMyHudNotification s_note;
        static double s_mx, s_my; static int s_n;
        static string s_mode = "WATCH";
        static long s_lastCamGrid;

        static MissileController ControllerOn(IMyCubeGrid g)
        {
            if (MissileSession.Instance == null || g == null) return null;
            foreach (var c in MissileSession.Instance.Controllers.Values)
                if (c.Block != null && !c.Block.Closed && c.Block.CubeGrid == g && c.FlyingAnySide) return c;
            return null;
        }

        /// Camera on the missile: one facing the controller's front first, else any working camera on its grid.
        public static IMyCameraBlock CameraOf(MissileController c)
        {
            var list = new List<IMySlimBlock>();
            c.Block.CubeGrid.GetBlocks(list, b => b.FatBlock is IMyCameraBlock && b.FatBlock.IsFunctional);
            IMyCameraBlock any = null;
            foreach (var b in list)
            {
                var cam = (IMyCameraBlock)b.FatBlock;
                if (cam.Orientation.Forward == c.Block.Orientation.Forward) return cam;
                if (any == null) any = cam;
            }
            return any;
        }

        static MissileController s_pendingView; static int s_pendingUntil;

        /// Touch "LAUNCH + TV": switch to the missile's camera as soon as it flies (10 s at most).
        public static void ViewWhenFlying(MissileController c) { s_pendingView = c; s_pendingUntil = -1; }

        /// Switch the view to this missile's camera now. False when it has no working camera.
        public static bool View(MissileController c)
        {
            var cam = CameraOf(c);
            if (cam == null) return false;
            var view = cam.GetActionWithName("View");
            if (view == null) return false;
            view.Apply(cam);
            Credit.Log("operator: View on camera '" + cam.CustomName + "' of " + c.LogId);
            return true;
        }

        public static void Update(int tick)
        {
            if (MyAPIGateway.Session == null || MyAPIGateway.Session.Player == null || !Config.Tv) return;
            if (s_pendingView != null)
            {
                if (s_pendingUntil < 0) s_pendingUntil = tick + 600;
                var pc = s_pendingView;
                if (pc.Block == null || pc.Block.Closed || tick > s_pendingUntil) { s_pendingView = null; if (tick > s_pendingUntil) Credit.Log("operator: TV view skipped, " + pc.LogId + " did not fly in 10 s"); }
                else if (pc.FlyingAnySide) { s_pendingView = null; if (!View(pc)) MyAPIGateway.Utilities.ShowNotification("This missile has no working camera", 2000, "Red"); }
            }
            var cam = MyAPIGateway.Session.CameraController as IMyCameraBlock;
            var c = cam != null ? ControllerOn(cam.CubeGrid) : null;
            if (c == null)
            {
                if (s_lastCamGrid != 0) { s_lastCamGrid = 0; if (s_note != null) s_note.Hide(); }
                return;
            }
            if (s_lastCamGrid != cam.CubeGrid.EntityId) { s_lastCamGrid = cam.CubeGrid.EntityId; s_mode = "WATCH"; Credit.Log("operator: viewing " + c.LogId + " through '" + cam.CustomName + "'"); }
            if (MyAPIGateway.Gui.IsCursorVisible || MyAPIGateway.Gui.ChatEntryVisible) return;
            var inp = MyAPIGateway.Input;
            var wm = cam.WorldMatrix;

            if (inp.IsRightMousePressed())
            {
                s_mx += inp.GetMouseXForGamePlay(); s_my += inp.GetMouseYForGamePlay(); s_n++;
                if (s_n >= 3)                                                   // 20 Hz to the server
                {
                    // mouse right -> turn right (negative about Up); mouse up (negative Y) -> nose up (positive about Right)
                    Vector3D omega = (-wm.Up * (s_mx / s_n) - wm.Right * (s_my / s_n)) * Sens;
                    if (omega.Length() > MaxRate) omega = omega / omega.Length() * MaxRate;
                    MissileSession.Instance.SendOperator(c, Steer, omega, 0);
                    s_mx = s_my = 0; s_n = 0; s_mode = "STEER";
                }
            }
            else
            {
                if (s_mode == "STEER") s_mode = "HOLD";
                s_mx = s_my = 0; s_n = 0;
                if (inp.IsNewLeftMousePressed()) LockUnderCrosshair(c, cam);
                else if (inp.IsNewMiddleMousePressed()) { MissileSession.Instance.SendOperator(c, Auto, Vector3D.Zero, 0); s_mode = "AUTO"; }
                else if (tick % 30 == 0) MissileSession.Instance.SendOperator(c, Presence, Vector3D.Zero, 0);
            }

            if (tick % 10 == 0)
            {
                var h = c.Hud;
                string txt = "TV GUIDANCE  " + s_mode + "   " + (h.Target.Length > 0 ? h.Target : "no target") + (h.Dist >= 0 ? "  " + h.Dist.ToString("0") + " m" : "")
                           + (h.Armed ? "  ARMED" : "  SAFE") + "     hold RMB steer | LMB lock | MMB auto";
                if (s_note == null) s_note = MyAPIGateway.Utilities.CreateNotification(txt, 400, h.Armed ? "Red" : "White");
                s_note.Text = txt; s_note.Font = h.Armed ? "Red" : "White"; s_note.AliveTime = 400; s_note.Show();
            }
        }

        static void LockUnderCrosshair(MissileController c, IMyCameraBlock cam)
        {
            var wm = cam.WorldMatrix;
            double r = c.Block.CubeGrid.WorldVolume.Radius + 2;
            var from = wm.Translation + wm.Forward * r; var to = wm.Translation + wm.Forward * 15000;
            IHitInfo hit;
            if (!MyAPIGateway.Physics.CastLongRay(from, to, out hit, false) || hit == null)
            { MyAPIGateway.Utilities.ShowNotification("Nothing under the crosshair (15 km)", 1500, "Red"); return; }
            var e = hit.HitEntity != null ? hit.HitEntity.GetTopMostParent() : null;
            if (e is IMyCubeGrid || e is IMyCharacter)
            {
                MissileSession.Instance.SendOperator(c, LockEntity, hit.Position, e.EntityId);
                MyAPIGateway.Utilities.ShowNotification("LOCKED: " + e.DisplayName, 2000, "Green"); s_mode = "LOCK";
            }
            else
            {
                MissileSession.Instance.SendOperator(c, LockPoint, hit.Position, 0);
                MyAPIGateway.Utilities.ShowNotification("LOCKED: point " + Vector3D.Distance(from, hit.Position).ToString("0") + " m", 2000, "Green"); s_mode = "LOCK";
            }
        }

        /// Toolbar action / chat command: switch the view to the next own flying missile that has a camera.
        public static void CycleCamera()
        {
            if (MissileSession.Instance == null || MyAPIGateway.Session.Player == null) return;
            long me = MyAPIGateway.Session.Player.IdentityId;
            var list = new List<MissileController>();
            foreach (var c in MissileSession.Instance.Controllers.Values)
                if (c.Block != null && !c.Block.Closed && c.FlyingAnySide && c.Block.HasPlayerAccess(me)) list.Add(c);
            list.Sort((a, b) => a.Block.EntityId.CompareTo(b.Block.EntityId));
            if (list.Count == 0) { MyAPIGateway.Utilities.ShowNotification("No missile in flight near you", 2000, "Red"); return; }
            var cur = MyAPIGateway.Session.CameraController as IMyCameraBlock;
            int start = 0;
            if (cur != null) for (int i = 0; i < list.Count; i++) if (list[i].Block.CubeGrid == cur.CubeGrid) start = i + 1;
            for (int k = 0; k < list.Count; k++)
            {
                var c = list[(start + k) % list.Count];
                var cam = CameraOf(c);
                if (cam == null) continue;
                var view = cam.GetActionWithName("View");
                if (view == null) continue;
                view.Apply(cam);
                MyAPIGateway.Utilities.ShowNotification("Missile camera " + ((start + k) % list.Count + 1) + "/" + list.Count + ": " + c.Block.CustomName, 2000, "White");
                Credit.Log("operator: View on camera '" + cam.CustomName + "' of " + c.LogId);
                return;
            }
            MyAPIGateway.Utilities.ShowNotification("Your missiles in flight have no camera", 2000, "Red");
        }
    }
}
