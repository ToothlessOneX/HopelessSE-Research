// Hopeless Battleship -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// LCD APP "Battleship Board". Any LCD panel. Name it with [Target] for the target grid (the right LCD of
// the table); every other board shows the lobby, the placement and MY FLEET. Touch: aim and left-click.
using System;
using System.Collections.Generic;
using Sandbox.Game.GameSystems.TextSurfaceScripts;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRageMath;

namespace HopelessBattleship
{
    [MyTextSurfaceScript("HopelessBattleshipBoard", "Battleship Board")]
    public class BoardScreen : MyTSSCommon, ITouchScreen
    {
        readonly TouchLatch m_latch = new TouchLatch();
        public TouchLatch Latch { get { return m_latch; } }
        readonly BoardClient m_c = new BoardClient();
        readonly List<MySprite> m_sprites = new List<MySprite>(400);
        int m_draw, m_noteRev, m_pressId = Id.None;

        public BoardScreen(Sandbox.ModAPI.Ingame.IMyTextSurface surface, VRage.Game.ModAPI.Ingame.IMyCubeBlock block, Vector2 size) : base(surface, block, size) { Touch.Live.Add(this); }
        public override void Dispose() { Touch.Live.Remove(this); base.Dispose(); }
        public override ScriptUpdate NeedsUpdate { get { return ScriptUpdate.Update10; } }
        public IMyCubeBlock CubeBlock { get { return Block as IMyCubeBlock; } }
        public bool TryAim(Vector3D from, Vector3D dir, out float x, out float y, out double t) { return Touch.FlatAim(CubeBlock, Surface.SurfaceSize, from, dir, out x, out y, out t); }

        public override void Run()
        {
            base.Run();
            m_draw++;
            try
            {
                var ses = BsSession.Instance;
                if (ses != null)
                {
                    m_c.S = ses.Local;
                    if (ses.LocalNoteRev != m_noteRev) { m_noteRev = ses.LocalNoteRev; m_c.Say(ses.LocalNote, m_draw); }
                }
                var tb = Block as Sandbox.ModAPI.Ingame.IMyTerminalBlock;
                m_c.TargetScreen = tb != null && tb.CustomName.IndexOf("[Target]", StringComparison.OrdinalIgnoreCase) >= 0;
                var vp = new RectangleF((Surface.TextureSize - Surface.SurfaceSize) / 2f, Surface.SurfaceSize);
                // first draw builds the tap areas, then the taps of the last 10 ticks are judged on them
                m_sprites.Clear(); m_c.Draw(vp, m_sprites, m_draw);
                foreach (var e in m_latch.Events)
                {
                    int id = e.X < 0 ? Id.None : BoardLayout.HitTest(m_c.V, e.X + vp.X, e.Y + vp.Y);
                    if (e.Press) { m_pressId = id; continue; }
                    if (id != Id.None && id == m_pressId)
                    {
                        var o = m_c.Tap(id, m_draw);
                        if (o.HasValue && ses != null) { ses.Send(o.Value.Cmd, o.Value.Arg); Credit.Log("tap " + id + " -> " + o.Value.Cmd + " " + o.Value.Arg); }
                    }
                    m_pressId = Id.None;
                }
                m_latch.Events.Clear();
                m_c.Hover(m_latch.Over ? BoardLayout.HitTest(m_c.V, m_latch.X + vp.X, m_latch.Y + vp.Y) : Id.None);
                m_sprites.Clear(); m_c.Draw(vp, m_sprites, m_draw);
                if (m_latch.Over)
                {
                    var c = new Vector2(m_latch.X, m_latch.Y) + vp.Position;
                    BoardLayout.Dot(m_sprites, c, 14, Color.White); BoardLayout.Dot(m_sprites, c, 7, BoardLayout.Bg);
                }
                using (var f = Surface.DrawFrame()) foreach (var sp in m_sprites) f.Add(sp);
            }
            catch (Exception e) { Credit.Log("board draw error: " + e.Message); }
        }
    }
}
