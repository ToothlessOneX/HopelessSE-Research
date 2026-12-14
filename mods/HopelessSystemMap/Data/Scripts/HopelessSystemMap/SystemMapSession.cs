// THE MOD'S ONE CLOCK.
//
// A session component, so nothing outside the Mod API is needed: the game finds the map's screen script in
// this mod's assembly by itself (a mod needs no registration patch -- v3's plugin did), and this component
// does the rest from the game thread:
//
//   every frame      where the local player is; each map screen reads its touch (TouchScreenAPI's
//                    JustPressed/JustReleased last one frame, and a screen script runs only six times a
//                    second, so reading touch only then lost clicks -- v3's measured reason); one budgeted
//                    step of planet charting
//   every 5 seconds  the world's planets, so one spawned, deleted or moved shows up by itself
//   every second     the sun's direction
//
// A dedicated server has no screens to draw, so it does none of this.
using System;
using Sandbox.ModAPI;
using VRage.Game.Components;

namespace HopelessSystemMap
{
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class SystemMapSession : MySessionComponentBase
    {
        public const string Version = "1.0.0";
        int m_tick;
        bool m_active, m_started, m_failed;

        public override void LoadData()
        {
            m_active = !(MyAPIGateway.Utilities != null && MyAPIGateway.Utilities.IsDedicated);
            if (!m_active) return;
            Credit.Announce();
            WaterLink.Register();                              // the Water Mod's handshake is one-shot: LoadData
        }

        public override void BeforeStart()
        {
            if (!m_active) return;
            try { MapTouch.Load(); } catch (Exception e) { SystemMapHost.Log("touch could not start: " + e.Message); }
            try { MapControls.Ensure(); } catch (Exception e) { SystemMapHost.Log("terminal controls could not start: " + e.Message); }
            SystemMapHost.Scan();
            m_started = true;
        }

        public override void UpdateAfterSimulation()
        {
            if (!m_active || !m_started || m_failed) return;
            try
            {
                m_tick++;
                if (m_tick % 300 == 0) SystemMapHost.Scan();
                SystemMapHost.Tick(m_tick);
                Charts.Tick();
                SystemMapScript.FrameTick();
            }
            catch (Exception e)
            {
                m_failed = true;
                SystemMapHost.Log("the map's update failed and has stopped for this session: " + e);
            }
        }

        protected override void UnloadData()
        {
            try { MapControls.Unhook(); } catch { }
            try { MapTouch.Unload(); } catch { }
            try { WaterLink.Unload(); } catch { }
            SystemMapScript.ForgetAll();
            Charts.Forget();
            SystemMapHost.Forget();
        }
    }
}
