// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
using System;
using System.Collections.Generic;
using Sandbox.Game.GameSystems.TextSurfaceScripts;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRageMath;

namespace HopelessMissile
{
    /// "Missile Controller" screen app. Default script of the controller's front screen. It can be picked on
    /// other LCDs too, but shows data and takes touch only on a block that carries a Missile Controller.
    [MyTextSurfaceScript("HopelessMissileStatus", "Missile Controller")]
    public class MissileScreen : MyTSSCommon, ITouchScreen
    {
        readonly TouchLatch m_latch = new TouchLatch();
        public TouchLatch Latch { get { return m_latch; } }
        public readonly TouchUi Ui = new TouchUi();
        readonly List<MySprite> m_sprites = new List<MySprite>(96);
        readonly List<Command> m_cmds = new List<Command>();
        int m_tick;
        bool m_wasConfirming;
        static bool s_logged;

        public MissileScreen(Sandbox.ModAPI.Ingame.IMyTextSurface surface, VRage.Game.ModAPI.Ingame.IMyCubeBlock block, Vector2 size)
            : base(surface, block, size)
        {
            TouchScreens.Live.Add(this);
            if (!s_logged) { s_logged = true; Credit.Log("screen app running on " + (block != null ? block.EntityId.ToString() : "?") + ", surface " + surface.SurfaceSize + " of " + surface.TextureSize); }
        }

        public override void Dispose() { TouchScreens.Live.Remove(this); base.Dispose(); }

        public override ScriptUpdate NeedsUpdate { get { return ScriptUpdate.Update10; } }

        public IMyCubeBlock CubeBlock { get { return Block as IMyCubeBlock; } }
        public string LogId { get { var b = CubeBlock; return b != null ? "[" + b.EntityId + "]" : "[?]"; } }

        MissileController Controller
        {
            get { var b = CubeBlock; return b != null && !b.Closed && b.GameLogic != null ? b.GameLogic.GetAs<MissileController>() : null; }
        }

        /// Where the aim meets this screen, in surface pixels. Only our own block's screen is touchable.
        public bool TryAim(Vector3D from, Vector3D dir, double extra, out float x, out float y, out double t)
        {
            x = y = 0; t = 0;
            var b = CubeBlock;
            if (b == null || b.Closed || b.CubeGrid == null || Controller == null) return false;
            var c = Controller;
            double reach = (c.S.Num.Length > Settings.TouchIndex ? c.S.Num[Settings.TouchIndex] : 10) + extra;
            MatrixD wm = b.WorldMatrix;
            double half = b.CubeGrid.GridSize * 0.5;
            double r = reach + half * 1.8;
            if (Vector3D.DistanceSquared(from, wm.Translation) > r * r) return false;
            MatrixD inv = MatrixD.Invert(wm);
            double u, v;
            if (!ScreenQuad.Ray(Vector3D.Transform(from, inv), Vector3D.TransformNormal(dir, inv), half, reach, out u, out v, out t)) return false;
            Vector2 surf = Surface.SurfaceSize;
            x = (float)(u * surf.X);
            y = (float)(v * surf.Y);
            return true;
        }

        public override void Run()
        {
            long t0 = Perf.Start();
            try { RunInner(); } finally { Perf.Stop(Perf.Screens, t0); }
        }

        void RunInner()
        {
            base.Run();
            m_tick++;
            var c = Controller;
            var h = c != null ? c.Hud : new HudData { State = "Idle", Problems = "No Missile Controller on this block" };
            var vp = new RectangleF((Surface.TextureSize - Surface.SurfaceSize) / 2f, Surface.SurfaceSize);

            m_cmds.Clear();
            Latch.Drain(Ui, vp.Position, m_cmds);
            if (c != null) for (int i = 0; i < m_cmds.Count; i++) Execute(c, m_cmds[i]);
            // confirm beep ([Confirm FX] sound blocks), heard here
            bool conf = Ui.ConfirmingLaunch;
            if (conf && !m_wasConfirming && CubeBlock != null) try { Fx.LocalBeep(CubeBlock.CubeGrid, CubeBlock.GetPosition()); } catch { }
            m_wasConfirming = conf;
            if (Ui.Page == Btn.PresetPage && m_tick % 6 == 1) for (int i = 0; i < Presets.Slots; i++) { var ps = Presets.Get(i); Ui.PresetNames[i] = ps != null ? Presets.Describe(ps) : null; }

            m_sprites.Clear();
            HudLayout.Build(h, c != null ? c.S : null, c != null ? Ui : null, vp, m_tick, m_sprites);
            using (var f = Surface.DrawFrame())
                foreach (var sp in m_sprites) f.Add(sp);
        }

        void Execute(MissileController c, Command cmd)
        {
            try
            {
                var p = MyAPIGateway.Session != null ? MyAPIGateway.Session.Player : null;
                if (p == null || !c.Block.HasPlayerAccess(p.IdentityId)) { Ui.Say("NO ACCESS"); return; }
                var ses = MissileSession.Instance; if (ses == null) return;
                switch (cmd.Kind)
                {
                    case Cmd.Launch: ses.RequestLaunch(c); Ui.Say("LAUNCH SENT"); Credit.Log("touch: launch " + c.LogId); break;
                    case Cmd.LaunchTv: ses.RequestLaunch(c); OperatorClient.ViewWhenFlying(c); Ui.Say("LAUNCH SENT - TV VIEW"); Credit.Log("touch: launch + TV " + c.LogId); break;
                    case Cmd.Reset: ses.RequestReset(c); Ui.Say("RESET SENT"); break;
                    case Cmd.TvView: if (!OperatorClient.View(c)) Ui.Say("No working camera on this missile"); break;
                    case Cmd.SelfTest: ses.RequestSelfTest(c); break;
                    case Cmd.PresetSave: Presets.Set(cmd.Row, c.S.Serialize()); Ui.PresetNames[cmd.Row] = Presets.Describe(c.S.Serialize()); Ui.Say("Saved P" + (cmd.Row + 1) + ": " + Ui.PresetNames[cmd.Row]); break;
                    case Cmd.CopyBay:
                        {
                            string cn, bay; LaunchRow.SplitName(c.Block.CustomName, out cn, out bay);
                            var grp = new List<IMyCubeGrid>(); MyAPIGateway.GridGroups.GetGroup(c.Block.CubeGrid, GridLinkTypeEnum.Physical, grp);
                            int n = 0, skip = 0;
                            foreach (var o in ses.Controllers.Values)
                            {
                                if (o == c || o.Block == null || o.Block.Closed || !grp.Contains(o.Block.CubeGrid)) continue;
                                string on, ob; LaunchRow.SplitName(o.Block.CustomName, out on, out ob); if (ob != bay) continue;
                                if (o.FlyingAnySide || !o.Block.HasPlayerAccess(p.IdentityId)) { skip++; continue; }
                                o.ApplySettings(TouchUi.BayCopy(c.S, o.S), true); n++;
                            }
                            Ui.Say("Copied to " + n + " missile(s) in " + (bay.Length > 0 ? bay : "untagged bay") + (skip > 0 ? ", " + skip + " skipped" : ""), 10);
                            Credit.Log("touch: copy to bay '" + bay + "' from " + c.LogId + ": " + n + " copied, " + skip + " skipped");
                            break;
                        }
                    case Cmd.PresetLoad:
                        {
                            if (c.FlyingAnySide) { Ui.Say("In flight - settings locked"); return; }
                            var ps = Presets.Get(cmd.Row);
                            if (ps == null) { Ui.Say("P" + (cmd.Row + 1) + " is empty"); return; }
                            c.ApplySettings(Settings.Parse(ps), true);
                            Ui.Say("Loaded P" + (cmd.Row + 1) + ": " + Presets.Describe(ps));
                            Credit.Log("touch: preset P" + (cmd.Row + 1) + " loaded on " + c.LogId);
                            break;
                        }
                    default:
                        if (c.FlyingAnySide) { Ui.Say("In flight - settings locked"); return; }
                        var s = Settings.Parse(c.S.Serialize());
                        string msg = TouchUi.Edit(s, cmd);
                        c.ApplySettings(s, true);
                        if (msg != null) Ui.Say(msg, 8);
                        break;
                }
            }
            catch (Exception e) { Credit.Log("touch: command " + cmd.Kind + " failed: " + e.Message); }
        }
    }
}
