// THE MOD'S ONE CLOCK.
//
// LoadData      the Water Mod handshake (one-shot, so it must be here), the credit line, the settings (server)
// BeforeStart   touch, terminal controls, the planet definitions, the first build
// every frame   the galaxy (rebuild check, charting, spawning on the server), the map's discovery and touch
// UnloadData    save discoveries, drop everything
//
// A dedicated server draws no screens, so it skips the map's per-player work but still builds and spawns.
// Chat: "/hg" prints what the galaxy is doing; "/hg gate ..." reads gate addresses (Game/Gates.cs).
using System;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRageMath;
using HopelessGalaxies.Map;

namespace HopelessGalaxies
{
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class GalaxySession : MySessionComponentBase
    {
        bool m_server, m_screens, m_started, m_failed;

        public override void LoadData()
        {
            Log.Info(Credit.Line);
            m_server = MyAPIGateway.Session == null || MyAPIGateway.Session.IsServer || MyAPIGateway.Multiplayer == null || !MyAPIGateway.Multiplayer.MultiplayerActive;
            m_screens = !(MyAPIGateway.Utilities != null && MyAPIGateway.Utilities.IsDedicated);
            WaterLink.Register();       // the screens read the sea; the server also makes it (Game/SeaMaker.cs) and tests gate sites against it
            Galaxy.IsServer = m_server;
            if (m_server)
            {
                bool created;
                Galaxy.Config = GalaxyConfig.LoadOrCreate(out created);
                Galaxy.LoadStore();
                SeaMaker.Load();
                Log.Info("settings: " + (created ? "written to " : "read from ") + GalaxyConfig.FileName
                         + " -- seed " + Galaxy.Config.Seed + ", " + Galaxy.Config.Systems + " systems"
                         + (Galaxy.Config.Enabled ? "" : ", GENERATION OFF"));
            }
            else Log.Info("settings: this machine is a multiplayer client; the generated systems are drawn only on the server for now");
        }

        public override void BeforeStart()
        {
            try
            {
                Planets.Refresh();
                Log.Info("planets: " + Planets.Count + " planet types loaded");
                if (Galaxy.Config != null)
                    foreach (var s in Galaxy.Config.Pools().All())
                        if (!Planets.Exists(s)) Log.Warn("planets: '" + s + "' is named in " + GalaxyConfig.FileName + " but is not loaded; it will be skipped");
                if (m_screens)
                {
                    try { MapTouch.Load(); } catch (Exception e) { Log.Error("touch could not start", e); }
                    try { MapControls.Ensure(); } catch (Exception e) { Log.Error("terminal controls could not start", e); }
                }
                MyAPIGateway.Utilities.MessageEntered += OnChat;
                GateApi.Broadcast();
                m_started = true;
            }
            catch (Exception e) { m_failed = true; Log.Error("start failed; the mod is idle for this session", e); }
        }

        public override void UpdateAfterSimulation()
        {
            if (!m_started || m_failed) return;
            try
            {
                Galaxy.Tick();
                if (m_screens)
                {
                    var me = MyAPIGateway.Session != null ? MyAPIGateway.Session.Player : null;
                    Vector3D at = Vector3D.Zero; bool have = false;
                    if (me != null && me.Character != null) { at = me.GetPosition(); have = true; }
                    var cam = MyAPIGateway.Session != null ? MyAPIGateway.Session.Camera : null;
                    if (!have && cam != null) { at = cam.Position; have = true; }
                    MapHost.Tick(have, at);
                    MapScript.FrameTick();
                }
            }
            catch (Exception e) { m_failed = true; Log.Error("update failed; the mod has stopped for this session", e); }
        }

        public override void Draw()
        {
            if (!m_started || m_failed || !m_screens) return;
            try { SkyDraw.Draw(); }
            catch (Exception e) { SkyDraw.Enabled = false; Log.Error("sky: drawing the galaxy failed; the sky stars are off for this session", e); }
        }

        public override void SaveData()
        {
            if (m_server) { Galaxy.SaveStore(); SeaMaker.Save(); }
        }

        void OnChat(string text, ref bool send)
        {
            if (text == null || !text.StartsWith("/hg", StringComparison.OrdinalIgnoreCase)) return;
            send = false;
            string rest = text.Substring(3).Trim();
            if (rest.StartsWith("gate", StringComparison.OrdinalIgnoreCase))
            {
                var me = MyAPIGateway.Session != null ? MyAPIGateway.Session.Player : null;
                Vector3D at = me != null ? me.GetPosition() : Vector3D.Zero;
                MyAPIGateway.Utilities.ShowMessage(Credit.Prefix, Gates.Answer(rest.Substring(4), at));
                return;
            }
            var cfg = Galaxy.Config;
            string msg = Galaxy.LastReport ?? "not built yet";
            msg += "\nspawned " + Spawner.Spawned + ", declined " + Spawner.Declined + ", failed " + Spawner.Failed
                 + ", queued " + Spawner.Queued + ", systems reached " + Spawner.SystemsArrived
                 + "\nrocks made " + Spawner.RocksMade + ", queued " + Spawner.RocksQueued;
            if (cfg != null) msg += "\nseed " + cfg.Seed + ", home extent " + cfg.HomeExtentKm.ToString("N0") + " km, " + Galaxy.FrozenSystems + " system(s) frozen";
            if (Galaxy.StoreRefused != null) msg += "\nSTORED GALAXY REFUSED: " + Galaxy.StoreRefused + " -- generation is off";
            if (MapHost.Stars != null) msg += "\nmap: " + MapHost.Found.SystemCount + " of " + MapHost.Stars.Count + " systems discovered";
            MyAPIGateway.Utilities.ShowMessage(Credit.Prefix, msg);
        }

        protected override void UnloadData()
        {
            try { MyAPIGateway.Utilities.MessageEntered -= OnChat; } catch (Exception) { }
            try { MapControls.Unhook(); } catch (Exception) { }
            try { MapTouch.Unload(); } catch (Exception) { }
            try { WaterLink.Unload(); } catch (Exception) { }
            try { MapScript.ForgetAll(); } catch (Exception) { }
            try { MapHost.Forget(); } catch (Exception) { }
            try { GraftGlobes.Forget(); MapGlobes.Forget(); } catch (Exception) { }
            try { GateDial.All.Clear(); GateControls.Forget(); SkyDraw.Forget(); } catch (Exception) { }
            Galaxy.Forget(); Galaxy.Config = null;
            Log.Close();
        }
    }
}
