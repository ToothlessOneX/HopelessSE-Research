// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Game.EntityComponents;
using Sandbox.ModAPI;
using SpaceEngineers.Game.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRageMath;

namespace HopelessMissile
{
    public enum Phase
    {
        Idle, Ready, LaunchDetected, Clearance, TrackingDelay, Acquisition,
        Cruise, Terminal, ClusterDeploy, TargetLost, Complete, Failed
    }

    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_UpgradeModule), false,
        "HopelessMissileController_Large", "HopelessMissileController_Small")]
    public class MissileController : MyGameLogicComponent
    {
        public IMyUpgradeModule Block;
        public Settings S = new Settings();
        public Phase Phase = Phase.Idle;
        public string StatusText = "";
        string m_clientStatus = "";
        bool m_ready;

        // PB / host handoff inputs (server side, set via terminal properties)
        public long HandoffEntity;
        public Vector3D HandoffPos;

        // --------------- lifecycle ---------------

        public override void Init(MyObjectBuilder_EntityBase objectBuilder)
        {
            Block = (IMyUpgradeModule)Entity;
            NeedsUpdate |= MyEntityUpdateEnum.BEFORE_NEXT_FRAME;
        }

        public override void UpdateOnceBeforeFrame()
        {
            if (Block.CubeGrid == null || Block.CubeGrid.Physics == null) return;   // projection / preview
            LoadSettings();
            if (MissileSession.Instance != null) MissileSession.Instance.Controllers[Block.EntityId] = this;
            Terminal.Ensure();
            Block.AppendingCustomInfo += AppendInfo;
            NeedsUpdate |= MyEntityUpdateEnum.EACH_10TH_FRAME;
            Credit.Log("controller " + Block.EntityId + " '" + Block.CustomName + "' on grid '" + Block.CubeGrid.DisplayName + "' ready; settings " + S.Serialize());
        }

        public override void Close()
        {
            if (MissileSession.Instance != null) MissileSession.Instance.Controllers.Remove(Block.EntityId);
            if (Block != null) Block.AppendingCustomInfo -= AppendInfo;
            UnhookSplit();
            if (InFlight) Credit.Log(Id + " closed in flight, phase " + Phase + ", t=" + FlightTime.ToString("0.00"));
        }

        public override bool IsSerialized()
        {
            SaveSettings();
            return base.IsSerialized();
        }

        string Id { get { return "[" + Block.EntityId + "]"; } }

        // --------------- settings ---------------

        void LoadSettings()
        {
            string s;
            if (Block.Storage != null && Block.Storage.TryGetValue(MissileSession.StorageGuid, out s)) S = Settings.Parse(s);
            else S = new Settings();
        }

        void SaveSettings()
        {
            if (Block.Storage == null) Block.Storage = new MyModStorageComponent();
            Block.Storage.SetValue(MissileSession.StorageGuid, S.Serialize());
        }

        /// Apply settings. local=true means this machine's player made the change and it must be sent.
        public void ApplySettings(Settings s, bool local)
        {
            S = s;
            SaveSettings();
            if (local && MissileSession.Instance != null) MissileSession.Instance.SendSettings(this);
            Block.RefreshCustomInfo();
        }

        // --------------- status / UI ---------------

        public void ClientStatus(string s) { m_clientStatus = s; Block.RefreshCustomInfo(); }

        void AppendInfo(IMyTerminalBlock b, StringBuilder sb)
        {
            sb.AppendLine(Credit.Banner());
            string st = MissileSession.IsServer ? StatusText : m_clientStatus;
            if (string.IsNullOrEmpty(st)) st = "State: " + Phase;
            sb.AppendLine(st);
            var probs = S.Problems();
            if (probs.Count > 0)
            {
                sb.AppendLine(S.Blocking(probs) ? "INVALID SETTINGS:" : "Settings notes:");
                foreach (var p in probs) sb.AppendLine(" - " + p);
            }
        }

        int m_statusTick;
        string m_lastSent = "";
        void UpdateStatus(bool force)
        {
            var sb = new StringBuilder();
            sb.Append("State: ").Append(Phase);
            if (InFlight)
            {
                sb.Append("  t=").Append(FlightTime.ToString("0.0")).Append(" s\n");
                sb.Append("Target: ").Append(m_source != null ? m_source.Describe() : "none");
                if (m_dist >= 0) sb.Append("  ").Append(m_dist.ToString("0")).Append(" m");
                sb.Append("\nWarheads: ").Append(m_armed ? "ARMED" : "SAFE");
                if (m_launchCapture.Length > 0) sb.Append("\nLaunch: ").Append(m_launchCapture);
            }
            else
            {
                sb.Append(m_ready ? "  (ready for launch)" : "").Append('\n');
                sb.Append("Mode: ").Append(S.Mode).Append(S.AutoLaunch ? ", auto-launch on separation" : ", launch on command only");
            }
            StatusText = sb.ToString();
            if (++m_statusTick % 3 == 0 || force)
            {
                if (StatusText != m_lastSent)
                {
                    m_lastSent = StatusText;
                    if (MissileSession.Instance != null) MissileSession.Instance.SendStatus(this);
                    Block.RefreshCustomInfo();
                }
            }
        }

        void SetPhase(Phase p, string why)
        {
            if (p == Phase) return;
            Credit.Log(Id + " " + Phase + " -> " + p + " t=" + FlightTime.ToString("0.00") + (why != null ? " (" + why + ")" : ""));
            Phase = p;
            UpdateStatus(true);
        }

        // --------------- pre-launch: readiness and launch detection (server, 6 Hz) ---------------

        public bool InFlight { get { return Phase >= Phase.LaunchDetected && Phase <= Phase.TargetLost; } }

        public override void UpdateBeforeSimulation10()
        {
            try
            {
                if (!MissileSession.IsServer) return;
                if (InFlight) { FlightSlow(); UpdateStatus(false); return; }
                if (Phase == Phase.Complete || Phase == Phase.Failed) { UpdateStatus(false); return; }

                var probs = S.Problems();
                bool ready = Block.IsWorking && !S.Blocking(probs);
                if (ready != m_ready) { m_ready = ready; m_snapshot.Clear(); }
                SetPhase(ready ? Phase.Ready : Phase.Idle, ready ? null : (Block.IsWorking ? "invalid settings" : "block off or damaged"));
                if (ready) DetectLaunch();
                UpdateStatus(false);
            }
            catch (Exception e) { Credit.Log(Id + " error in update10: " + e); }
        }

        readonly List<IMyCubeGrid> m_snapshot = new List<IMyCubeGrid>();
        readonly List<IMyCubeGrid> m_now = new List<IMyCubeGrid>();
        long m_snapCtrlGrid;
        IMyCubeGrid m_hookedGrid;
        IMyCubeGrid m_splitA, m_splitB;
        bool m_manualPending;
        int m_manualTicks;

        void HookSplit(IMyCubeGrid g)
        {
            if (m_hookedGrid == g) return;
            UnhookSplit();
            m_hookedGrid = g;
            g.OnGridSplit += OnSplit;
        }
        void UnhookSplit()
        {
            if (m_hookedGrid != null) m_hookedGrid.OnGridSplit -= OnSplit;
            m_hookedGrid = null;
        }
        void OnSplit(IMyCubeGrid a, IMyCubeGrid b) { m_splitA = a; m_splitB = b; }

        void DetectLaunch()
        {
            var grid = Block.CubeGrid;
            HookSplit(grid);
            m_now.Clear();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Physical, m_now);

            if (m_snapshot.Count == 0) { TakeSnapshot(grid); return; }

            // what left the construct since the last look?
            var departed = new List<IMyCubeGrid>();
            foreach (var g in m_snapshot) if (!m_now.Contains(g) && EntitySource.Alive(g)) departed.Add(g);
            foreach (var g in new[] { m_splitA, m_splitB })
                if (g != null && !m_now.Contains(g) && !departed.Contains(g) && EntitySource.Alive(g)) departed.Add(g);
            m_splitA = m_splitB = null;

            if (m_manualPending && ++m_manualTicks > 12) { m_manualPending = false; Credit.Log(Id + " manual launch: no separation within 2 s"); }

            if (departed.Count == 0)
            {
                // a free-standing missile with a pending manual launch launches as it is
                if (m_manualPending && m_now.Count == 1 && m_releasedNothing) { BeginFlight(null, "manual launch, no host"); return; }
                if (m_now.Count != m_snapshot.Count || grid.EntityId != m_snapCtrlGrid) TakeSnapshot(grid);
                return;
            }

            IMyCubeGrid host = null; int hostBlocks = -1;
            foreach (var g in departed) { int n = BlockCount(g); if (n > hostBlocks) { hostBlocks = n; host = g; } }
            int missileBlocks = 0; foreach (var g in m_now) missileBlocks += BlockCount(g);

            bool hasThrust = Count<IMyThrust>(grid) > 0, hasGyro = Count<IMyGyro>(grid) > 0;
            string why = "separated from '" + host.DisplayName + "' (" + hostBlocks + " blocks), missile " + missileBlocks + " blocks";

            if (!m_manualPending)
            {
                if (!S.AutoLaunch) { Credit.Log(Id + " separation ignored (auto-launch off): " + why); TakeSnapshot(grid); return; }
                if (!hasThrust || !hasGyro || missileBlocks >= hostBlocks)
                {
                    Credit.Log(Id + " separation ignored by safety (thrust=" + hasThrust + " gyro=" + hasGyro + "): " + why);
                    TakeSnapshot(grid); return;
                }
            }
            else if (!hasThrust || !hasGyro)
            {
                Credit.Log(Id + " manual launch with thrust=" + hasThrust + " gyro=" + hasGyro + " -- flying anyway");
            }
            BeginFlight(host, (m_manualPending ? "manual: " : "auto: ") + why);
        }

        void TakeSnapshot(IMyCubeGrid grid)
        {
            m_snapshot.Clear();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Physical, m_snapshot);
            m_snapCtrlGrid = grid.EntityId;
            // capture the host's target continuously BEFORE launch is not wanted; we only remember the construct.
        }

        static readonly List<IMySlimBlock> s_tmp = new List<IMySlimBlock>();
        static int BlockCount(IMyCubeGrid g) { s_tmp.Clear(); g.GetBlocks(s_tmp); int n = s_tmp.Count; s_tmp.Clear(); return n; }
        static int Count<T>(IMyCubeGrid g) where T : class
        {
            s_tmp.Clear(); g.GetBlocks(s_tmp, b => b.FatBlock is T && b.FatBlock.IsFunctional);
            int n = s_tmp.Count; s_tmp.Clear(); return n;
        }

        // --------------- manual launch ---------------

        bool m_releasedNothing;
        IMyEntity m_preCapture; string m_preHow;

        /// Server: the Launch action. Capture the host target first, then release the link.
        public void ServerLaunchCommand()
        {
            if (InFlight) return;
            if (!m_ready) { Credit.Log(Id + " launch refused: not ready (" + Phase + ")"); return; }
            if (m_snapshot.Count == 0) TakeSnapshot(Block.CubeGrid);
            // stage 2: read the host target while still attached (merged host and missile are one grid)
            m_preCapture = null; m_preHow = null;
            if (S.UseHostTarget)
            {
                var part = new HashSet<IMySlimBlock>(MissilePart());
                m_preCapture = HostCapture.Capture(Block.CubeGrid, this, b => part.Contains(b), out m_preHow);
                Credit.Log(Id + " pre-release capture: " + (m_preCapture != null ? m_preHow + " -> " + m_preCapture.DisplayName + " [" + m_preCapture.EntityId + "]" : "nothing"));
            }
            m_manualPending = true; m_manualTicks = 0;
            int n = ReleaseLinks();
            m_releasedNothing = n == 0;
            Credit.Log(Id + " launch command: released " + n + " link(s)");
        }

        /// Releases the blocks that hold the missile. Blocks named with [Launch] win; without
        /// tags, the links on the controller's own grid are released.
        int ReleaseLinks()
        {
            var grids = new List<IMyCubeGrid>();
            MyAPIGateway.GridGroups.GetGroup(Block.CubeGrid, GridLinkTypeEnum.Physical, grids);
            var tagged = new List<IMyTerminalBlock>();
            foreach (var g in grids)
            {
                s_tmp.Clear(); g.GetBlocks(s_tmp, b => b.FatBlock is IMyTerminalBlock && ((IMyTerminalBlock)b.FatBlock).CustomName.Contains("[Launch]"));
                foreach (var b in s_tmp) tagged.Add((IMyTerminalBlock)b.FatBlock);
            }
            s_tmp.Clear();
            int n = 0;
            if (tagged.Count > 0) { foreach (var b in tagged) n += Release(b) ? 1 : 0; return n; }

            // no tags: links on the missile part of the controller's grid
            var part = MissilePart();
            foreach (var slim in part)
            {
                var fb = slim.FatBlock as IMyTerminalBlock;
                if (fb != null && Release(fb)) n++;
            }
            return n;
        }

        static bool Release(IMyTerminalBlock b)
        {
            var merge = b as IMyShipMergeBlock;
            if (merge != null) { if (!merge.IsConnected) return false; merge.Enabled = false; return true; }
            var con = b as IMyShipConnector;
            if (con != null) { if (con.Status != Sandbox.ModAPI.Ingame.MyShipConnectorStatus.Connected) return false; con.Disconnect(); return true; }
            var mech = b as IMyMechanicalConnectionBlock;
            if (mech != null) { if (!mech.IsAttached) return false; mech.Detach(); return true; }
            var top = b as IMyAttachableTopBlock;
            if (top != null) { if (top.Base == null) return false; top.Base.Detach(); return true; }
            return false;
        }

        /// Blocks reachable from the controller through neighbours, stopping at merge blocks
        /// (a merged host and missile are one grid; the merge pair is where they meet).
        List<IMySlimBlock> MissilePart()
        {
            var seen = new HashSet<IMySlimBlock>();
            var open = new Queue<IMySlimBlock>();
            var start = Block.SlimBlock;
            seen.Add(start); open.Enqueue(start);
            var nb = new List<IMySlimBlock>();
            while (open.Count > 0 && seen.Count < 5000)
            {
                var s = open.Dequeue();
                if (s != start && s.FatBlock is IMyShipMergeBlock) continue;   // include the merge block, do not cross it
                nb.Clear(); s.GetNeighbours(nb);
                foreach (var x in nb) if (seen.Add(x)) open.Enqueue(x);
            }
            return new List<IMySlimBlock>(seen);
        }

        // --------------- flight ---------------

        int m_tick;
        double FlightTime { get { return m_tick / 60.0; } }
        IMyCubeGrid m_host;
        ITargetSource m_source;
        readonly IGuidanceLaw m_law = new ApnGuidance();
        readonly List<IMyThrust> m_thr = new List<IMyThrust>();
        readonly List<int> m_thrDir = new List<int>();
        readonly List<float> m_thrLast = new List<float>();
        readonly List<IMyGyro> m_gyros = new List<IMyGyro>();
        readonly List<Vector3> m_gyroLast = new List<Vector3>();
        readonly List<IMyWarhead> m_warheads = new List<IMyWarhead>();
        readonly double[] m_cap = new double[6];
        int m_mainDir;
        bool m_armed;
        double m_dist = -1, m_minDist = double.MaxValue;
        string m_launchCapture = "";
        double m_lostSince = -1;
        AimPoint m_lastAim; bool m_haveAim;
        Vector3D m_aWorld;
        bool m_recollect;

        // read by AreaSearch and HostCapture
        public string LogId { get { return Id; } }
        public Vector3D MissilePos { get; private set; }
        public Vector3D Gravity { get; private set; }
        public Vector3D LaunchPos { get; private set; }
        public double MissileSpeed { get; private set; }
        public IMyEntity TargetEntity
        {
            get
            {
                var e = m_source as EntitySource; if (e != null) return e.Entity;
                var a = m_source as AreaSearch; return a != null ? a.Found : null;
            }
        }

        void BeginFlight(IMyCubeGrid host, string why)
        {
            m_manualPending = false;
            m_host = host;
            m_tick = 0; m_armed = false; m_dist = -1; m_minDist = double.MaxValue; m_lostSince = -1; m_haveAim = false;
            m_source = null;
            UnhookSplit();
            LaunchPos = Block.CubeGrid.Physics != null ? Block.CubeGrid.Physics.CenterOfMassWorld : Block.GetPosition();
            MissilePos = LaunchPos;
            SetPhase(Phase.LaunchDetected, why);
            CaptureAtLaunch();
            Collect();
            ClusterSetup();
            NeedsUpdate |= MyEntityUpdateEnum.EACH_FRAME;
        }

        /// Stage 2: the target is read ONCE, here, and kept even if the host locks something else later.
        void CaptureAtLaunch()
        {
            m_captured = null;
            m_launchCapture = "";
            if (HandoffEntity != 0)
            {
                var e = MyAPIGateway.Entities.GetEntityById(HandoffEntity);
                if (EntitySource.Alive(e)) { m_captured = new EntitySource(e); m_launchCapture = "PB handoff entity " + e.DisplayName; }
            }
            if (m_captured == null && S.UseHostTarget)
            {
                IMyEntity t = m_preCapture; string how = m_preHow;
                if (!EntitySource.Alive(t) && m_host != null)
                {
                    var own = Block.CubeGrid;
                    t = HostCapture.Capture(m_host, this, b => b.CubeGrid == own, out how);
                }
                if (EntitySource.Alive(t)) { m_captured = new EntitySource(t); m_launchCapture = how + ": " + t.DisplayName; }
            }
            if (m_captured == null && HandoffPos != Vector3D.Zero)
            { m_captured = new PointSource(HandoffPos, "PB handoff"); m_launchCapture = "PB handoff position"; }
            m_preCapture = null; m_preHow = null;
            if (m_captured == null) m_launchCapture = "no target captured";
            Credit.Log(Id + " capture at launch: " + m_launchCapture);
        }
        ITargetSource m_captured;

        void Collect()
        {
            var g = Block.CubeGrid;
            m_thr.Clear(); m_thrDir.Clear(); m_thrLast.Clear(); m_gyros.Clear(); m_gyroLast.Clear(); m_warheads.Clear();
            for (int i = 0; i < 6; i++) m_cap[i] = 0;
            s_tmp.Clear(); g.GetBlocks(s_tmp, b => b.FatBlock != null);
            foreach (var s in s_tmp)
            {
                var t = s.FatBlock as IMyThrust;
                if (t != null)
                {
                    int dir = (int)Base6Directions.GetOppositeDirection(t.Orientation.Forward);   // push direction, grid frame (IL: force = -ThrustForwardVector)
                    m_thr.Add(t); m_thrDir.Add(dir); m_thrLast.Add(-1);
                    if (t.IsFunctional) m_cap[dir] += Math.Max(t.MaxEffectiveThrust, 1);
                    continue;
                }
                var gy = s.FatBlock as IMyGyro; if (gy != null) { m_gyros.Add(gy); m_gyroLast.Add(new Vector3(float.NaN)); continue; }
                var w = s.FatBlock as IMyWarhead; if (w != null) { m_warheads.Add(w); if (!m_armed) w.IsArmed = false; continue; }
                var sc = s.FatBlock as IMyShipController; if (sc != null) { sc.DampenersOverride = false; continue; }
            }
            s_tmp.Clear();
            m_mainDir = 0;
            for (int i = 1; i < 6; i++) if (m_cap[i] > m_cap[m_mainDir]) m_mainDir = i;
            Credit.Log(Id + " actuators: " + m_thr.Count + " thrusters, " + m_gyros.Count + " gyros, " + m_warheads.Count + " warheads; main axis " + (Base6Directions.Direction)m_mainDir + " " + (m_cap[m_mainDir] / 1000).ToString("0.0") + " kN");
        }

        public override void UpdateBeforeSimulation()
        {
            if (!InFlight) return;
            try { FlightFast(); }
            catch (Exception e) { Credit.Log(Id + " flight error: " + e); End(Phase.Failed, "exception"); }
        }

        /// 60 Hz entry; the work runs at 30 Hz.
        void FlightFast()
        {
            m_tick++;
            if ((m_tick & 1) != 0) return;
            const double dt = 2.0 / 60.0;
            var grid = Block.CubeGrid;
            if (grid.Physics == null || !Block.IsFunctional) { End(Phase.Failed, "controller lost"); return; }
            if (m_recollect) { m_recollect = false; Collect(); }

            double t = FlightTime;
            double mass = Math.Max(grid.Physics.Mass, 1);
            var k = new Kinematics();
            k.Pos = grid.Physics.CenterOfMassWorld;
            k.Vel = grid.Physics.LinearVelocity;
            float interf;
            k.Grav = MyAPIGateway.Physics.CalculateNaturalGravityAt(k.Pos, out interf);
            k.MaxAccel = m_cap[m_mainDir] / mass;
            MissilePos = k.Pos; Gravity = k.Grav; MissileSpeed = k.Vel.Length();
            Vector3D axis = grid.WorldMatrix.GetDirectionVector((Base6Directions.Direction)m_mainDir);

            if (Phase == Phase.LaunchDetected) SetPhase(Phase.Clearance, null);

            if (t < S.ClearDelay || t < Math.Max(S.ClearDelay, S.TrackDelay))
            {
                if (t >= S.ClearDelay) SetPhase(Phase.TrackingDelay, null);
                m_aWorld = axis * k.MaxAccel;                      // straight out, no steering
                Actuate(axis, m_aWorld, mass, 0);
                return;
            }

            if (m_source == null)
            {
                SetPhase(Phase.Acquisition, null);
                m_source = Acquire();
                if (m_source == null) { Lost(k, axis, mass, "no target and no GPS point"); return; }
                Credit.Log(Id + " acquisition: " + m_source.Describe());
            }

            AimPoint aim;
            if (!m_source.Update(dt, out aim))
            {
                // target invalid or destroyed: re-acquire around where it was, then the GPS fallback rules
                Credit.Log(Id + " target " + m_source.Describe() + " lost");
                m_source = m_haveAim ? (ITargetSource)new AreaSearch(this, m_lastAim.Pos + m_lastAim.Vel * 1.0, "last known position", S.Radius, S.Prio, S.Fall, S.SearchTime) : null;
                m_lostSince = t; m_minDist = double.MaxValue;
                SetPhase(Phase.TargetLost, "re-acquiring near last known position");
                if (m_source == null) { Lost(k, axis, mass, "no last known position"); return; }
                m_source.Update(dt, out aim);
            }
            m_lastAim = aim; m_haveAim = true;

            var area = m_source as AreaSearch;
            if (area != null && area.State == AreaSearch.St.SelfDestruct) { if (m_armed) Detonate("search fallback: self-destruct"); else End(Phase.Failed, "search fallback: self-destruct, but unarmed"); return; }
            if (area != null && area.State == AreaSearch.St.Disarm) { End(Phase.Complete, "search fallback: disarm"); return; }

            double tgo, closing;
            m_aWorld = m_law.Command(ref k, ref aim, S.NavN, out tgo, out closing);
            double dist = DistTo(aim.Pos);
            m_dist = dist;
            if (Phase == Phase.TargetLost && area != null && area.Found != null) SetPhase(Phase.Cruise, "re-acquired " + area.Found.DisplayName);
            if (Phase != Phase.TargetLost && Phase != Phase.ClusterDeploy) SetPhase(dist <= S.TermRange ? Phase.Terminal : Phase.Cruise, null);

            // fuse: inside fuse distance, or past the closest approach while close; never on a waypoint
            if (!m_source.FuseActive) m_minDist = double.MaxValue;
            else
            {
                if (dist < m_minDist) m_minDist = dist;
                bool passed = m_minDist < S.FuseDist * 4 && dist > m_minDist + 1.0;
                if (dist <= S.FuseDist || passed)
                {
                    if (m_armed) { Detonate(passed ? "closest approach " + m_minDist.ToString("0.0") + " m" : "proximity " + dist.ToString("0.0") + " m"); return; }
                    if (m_source.IsPoint && passed) { End(Phase.Complete, "reached point unarmed"); return; }
                }
            }

            double spin = ClusterStep(k, aim, dt);
            if (!InFlight) return;
            Actuate(axis, m_aWorld, mass, spin);
            if (m_tick % 60 == 0)
                Credit.Log(Id + " tel t=" + t.ToString("0.0") + " ph=" + Phase + " d=" + dist.ToString("0") + " vc=" + closing.ToString("0.0") + " v=" + MissileSpeed.ToString("0.0")
                    + " tgo=" + tgo.ToString("0.0") + " aErr=" + MathHelper.ToDegrees(AngleBetween(axis, m_aWorld)).ToString("0") + "deg A=" + k.MaxAccel.ToString("0.0") + " g=" + k.Grav.Length().ToString("0.00")
                    + " spin=" + spin.ToString("0.0") + " src=" + m_source.Describe());
        }

        /// 6 Hz flight duties: arming, timeouts, submunition pick-up.
        void FlightSlow()
        {
            double t = FlightTime;
            if (t > S.MaxFlight) { if (m_armed) Detonate("max flight time"); else End(Phase.Failed, "max flight time, unarmed"); return; }

            if (!m_armed)
            {
                double hostDist = m_host != null && EntitySource.Alive(m_host) ? DistToEntity(m_host) : double.MaxValue;
                if (t >= S.ArmDelay && hostDist >= S.ArmDist)
                {
                    int n = 0;
                    foreach (var w in m_warheads) if (!w.Closed && w.IsFunctional) { w.IsArmed = true; n++; }
                    m_armed = true;
                    Credit.Log(Id + " ARMED " + n + " warhead(s) at t=" + t.ToString("0.00") + ", host distance " + (hostDist == double.MaxValue ? "n/a" : hostDist.ToString("0")));
                }
                else foreach (var w in m_warheads) if (!w.Closed && w.IsArmed) w.IsArmed = false;   // nobody arms it early
            }
            if (m_clusterReleased > 0) PickUpSubmunitions();
        }

        /// One acquisition strategy per mode, all feeding the same guidance law.
        ITargetSource Acquire()
        {
            Vector3D p; string n;
            bool gps = Settings.TryParseGps(S.Gps, out p, out n);
            if (S.Mode == TargetMode.HostTarget)
            {
                if (m_captured != null) return m_captured;
                if (gps) { Credit.Log(Id + " host mode: nothing captured, searching the GPS area instead"); return new AreaSearch(this, p, n, S.Radius, S.Prio, S.Fall, S.SearchTime); }
                return null;
            }
            // GPS neighbourhood: a captured target inside the search sphere wins; the GPS point itself is never a lock
            var ce = m_captured as EntitySource;
            if (ce != null && gps && Vector3D.Distance(ce.Entity.WorldAABB.Center, p) <= S.Radius) { Credit.Log(Id + " GPS mode: captured host target is inside the area"); return ce; }
            if (gps) return new AreaSearch(this, p, n, S.Radius, S.Prio, S.Fall, S.SearchTime);
            return m_captured;
        }

        void Lost(Kinematics k, Vector3D axis, double mass, string why)
        {
            if (Phase != Phase.TargetLost) { m_lostSince = FlightTime; SetPhase(Phase.TargetLost, why); }
            // keep flying straight; give up after 5 s
            Actuate(axis, axis * k.MaxAccel, mass, 0);
            if (FlightTime - m_lostSince > 5) End(Phase.Failed, why + " -- inert");
        }

        // --------------- stage 4: cluster ---------------

        readonly List<IMyTerminalBlock> m_clusterLinks = new List<IMyTerminalBlock>();
        int m_clusterReleased, m_clusterLimit;
        bool m_spinning, m_deploying, m_deployDone;
        double m_nextRelease, m_postAt = -1;
        readonly List<IMyCubeGrid> m_flightGroup = new List<IMyCubeGrid>();

        void ClusterSetup()
        {
            m_clusterLinks.Clear(); m_clusterReleased = 0; m_spinning = m_deploying = m_deployDone = false; m_postAt = -1;
            if (!S.ClusterOn) return;
            var grids = new List<IMyCubeGrid>();
            MyAPIGateway.GridGroups.GetGroup(Block.CubeGrid, GridLinkTypeEnum.Physical, grids);
            foreach (var g in grids)
            {
                s_tmp.Clear(); g.GetBlocks(s_tmp, b => b.FatBlock is IMyTerminalBlock && ((IMyTerminalBlock)b.FatBlock).CustomName.Contains("[Cluster]"));
                foreach (var b in s_tmp) m_clusterLinks.Add((IMyTerminalBlock)b.FatBlock);
            }
            s_tmp.Clear();
            int want = (int)S["SubCount"];
            m_clusterLimit = want <= 0 ? m_clusterLinks.Count : Math.Min(want, m_clusterLinks.Count);
            m_flightGroup.Clear(); m_flightGroup.AddRange(grids);
            if (m_clusterLinks.Count > 0) HookSplit(Block.CubeGrid);       // a merge release splits the grid; we must see that event
            Credit.Log(Id + " cluster: " + m_clusterLinks.Count + " [Cluster] link(s), will release " + m_clusterLimit + (m_clusterLinks.Count == 0 ? " (cluster inactive: no tagged blocks)" : ""));
        }

        /// Returns the roll rate to command. Deploy trigger is time-to-go to the selected reference.
        double ClusterStep(Kinematics k, AimPoint aim, double dt)
        {
            if (m_clusterLinks.Count == 0 || m_deployDone && m_postAt < 0) return 0;
            double t = FlightTime;
            if (m_deployDone)
            {
                if (t >= m_postAt)
                {
                    m_postAt = -1;
                    if (S.Post == PostDeploy.SelfDestruct) { if (m_armed) Detonate("cluster post-deploy self-destruct"); else End(Phase.Complete, "cluster post-deploy self-destruct, unarmed"); }
                    else if (S.Post == PostDeploy.Disarm) End(Phase.Complete, "cluster post-deploy disarm");
                }
                return 0;
            }
            Vector3D refPos = aim.Pos; Vector3D refVel = aim.Vel; string refName = "target";
            Vector3D gp; string gn;
            if (S.DepRef == DeployRef.GpsPoint && Settings.TryParseGps(S.Gps, out gp, out gn)) { refPos = gp; refVel = Vector3D.Zero; refName = "GPS " + gn; }
            Vector3D r = refPos - k.Pos; double d = r.Length();
            double vc = d > 1e-3 ? -Vector3D.Dot(refVel - k.Vel, r / d) : 0;
            double tgoRef = vc > 1 ? d / vc : double.MaxValue;
            double rate = S["SpinRate"] * (S.SpinCcw ? -1 : 1);
            if (!m_spinning && tgoRef <= S["SpinTgo"]) { m_spinning = true; SetPhase(Phase.ClusterDeploy, "spin-up, tgo " + tgoRef.ToString("0.0") + " s to " + refName); }
            if (!m_deploying && tgoRef <= S["DeployTgo"]) { m_deploying = true; m_nextRelease = t; Credit.Log(Id + " cluster deploy: tgo " + tgoRef.ToString("0.0") + " s, d " + d.ToString("0") + " m to " + refName + ", v " + k.Vel.Length().ToString("0")); }
            if (m_deploying && t >= m_nextRelease && m_clusterReleased < m_clusterLimit)
            {
                int batch = S.Sequential ? 1 : m_clusterLimit - m_clusterReleased;
                for (int i = 0; i < batch && m_clusterReleased < m_clusterLimit; i++)
                {
                    var b = m_clusterLinks[m_clusterReleased++];
                    bool ok = !b.Closed && Release(b);
                    Credit.Log(Id + " cluster release " + m_clusterReleased + "/" + m_clusterLimit + " '" + b.CustomName + "' " + (ok ? "ok" : "FAILED (not attached?)"));
                }
                m_nextRelease = t + S["Interval"];
                m_recollect = true;                                    // thrusters/gyros may have left with a submunition
                if (m_clusterReleased >= m_clusterLimit)
                {
                    m_deployDone = true; m_spinning = false;
                    m_postAt = t + (S.Post == PostDeploy.SelfDestruct ? 1.5 : 0.1);   // give submunitions room before a self-destruct
                    SetPhase(Phase.Cruise, "cluster deployed; post action " + S.Post);
                }
            }
            return m_spinning ? rate : 0;
        }

        /// New grids that left the missile after a release become submunitions. Those with their own
        /// Hopeless controller fly themselves (host capture reads our target from us); the rest are
        /// armed after the safety delay and fused by the session.
        void PickUpSubmunitions()
        {
            var now = new List<IMyCubeGrid>();
            MyAPIGateway.GridGroups.GetGroup(Block.CubeGrid, GridLinkTypeEnum.Physical, now);
            if (m_splitA != null && !m_flightGroup.Contains(m_splitA)) m_flightGroup.Add(m_splitA);
            if (m_splitB != null && !m_flightGroup.Contains(m_splitB)) m_flightGroup.Add(m_splitB);
            m_splitA = m_splitB = null;
            foreach (var g in m_flightGroup)
            {
                if (now.Contains(g) || !EntitySource.Alive(g)) continue;
                bool hasCtrl = false;
                s_tmp.Clear(); g.GetBlocks(s_tmp, b => b.FatBlock != null && b.FatBlock.GameLogic != null && b.FatBlock.GameLogic.GetAs<MissileController>() != null);
                hasCtrl = s_tmp.Count > 0; s_tmp.Clear();
                if (hasCtrl) Credit.Log(Id + " submunition '" + g.DisplayName + "' has its own controller; it flies itself");
                else if (MissileSession.Instance != null) MissileSession.Instance.AddSubmunition(g, TargetEntity, m_haveAim ? m_lastAim.Pos : MissilePos, S["SubSafety"], S.FuseDist, Id);
            }
            m_flightGroup.Clear(); m_flightGroup.AddRange(now);
            HookSplit(Block.CubeGrid);
        }

        double DistTo(Vector3D p)
        {
            var te = TargetEntity;
            if (te != null) return DistToEntity(te);
            return Vector3D.Distance(Block.CubeGrid.Physics.CenterOfMassWorld, p);
        }

        double DistToEntity(IMyEntity e)
        {
            // distance between the two bounding boxes' nearest points, measured from the missile's box
            var mb = Block.CubeGrid.WorldAABB;
            var tb = e.WorldAABB;
            if (mb.Intersects(tb)) return 0;
            return Math.Sqrt(Math.Max(0, DistSq(mb, tb)));
        }

        static double DistSq(BoundingBoxD a, BoundingBoxD b)
        {
            double d = 0;
            for (int i = 0; i < 3; i++)
            {
                double amin = a.Min.GetDim(i), amax = a.Max.GetDim(i), bmin = b.Min.GetDim(i), bmax = b.Max.GetDim(i);
                double gap = Math.Max(0, Math.Max(bmin - amax, amin - bmax));
                d += gap * gap;
            }
            return d;
        }

        static double AngleBetween(Vector3D a, Vector3D b)
        {
            double la = a.Length(), lb = b.Length();
            if (la < 1e-9 || lb < 1e-9) return 0;
            return Math.Acos(MathHelper.Clamp(Vector3D.Dot(a, b) / (la * lb), -1, 1));
        }

        /// Point the main thrust axis along aWorld and share the force over all six directions.
        void Actuate(Vector3D axis, Vector3D aWorld, double mass, double spin)
        {
            var grid = Block.CubeGrid;
            // attitude: desired angular velocity = P on the angle error, about axis x desired
            Vector3D omega = Vector3D.Zero;
            double aLen = aWorld.Length();
            if (aLen > 1e-3)
            {
                Vector3D d = aWorld / aLen;
                Vector3D c = Vector3D.Cross(axis, d);
                double s = c.Length();
                double ang = Math.Atan2(s, Vector3D.Dot(axis, d));
                if (s > 1e-6) omega = c / s * Math.Min(ang * 6.0, 6.0);
                else if (ang > 3) omega = grid.WorldMatrix.Up * 3.0;   // exactly backwards: pick any axis
            }
            omega += axis * spin;
            SetGyros(omega);

            // thrust: force needed along each push direction, as a fraction of that direction's capacity
            Vector3D F = aWorld * mass;
            var wm = grid.WorldMatrix;
            for (int i = 0; i < m_thr.Count; i++)
            {
                var t = m_thr[i];
                if (t.Closed) continue;
                int dir = m_thrDir[i];
                double cap = m_cap[dir];
                float pct = 0;
                if (cap > 0)
                {
                    double f = Vector3D.Dot(F, wm.GetDirectionVector((Base6Directions.Direction)dir));
                    pct = (float)MathHelper.Clamp(f / cap, 0, 1);
                }
                if (Math.Abs(pct - m_thrLast[i]) > 0.02f || (pct == 0 && m_thrLast[i] != 0))
                {
                    t.ThrustOverridePercentage = pct;
                    m_thrLast[i] = pct;
                }
            }
        }

        void SetGyros(Vector3D omegaWorld)
        {
            for (int i = 0; i < m_gyros.Count; i++)
            {
                var gy = m_gyros[i];
                if (gy.Closed) continue;
                var local = Vector3D.TransformNormal(omegaWorld, MatrixD.Transpose(gy.WorldMatrix));
                var v = new Vector3(-(float)local.X, -(float)local.Y, -(float)local.Z);   // pitch, yaw, roll
                var last = m_gyroLast[i];
                if (!gy.GyroOverride) gy.GyroOverride = true;
                if (float.IsNaN(last.X) || Vector3.DistanceSquared(v, last) > 0.0004f)
                {
                    gy.Pitch = v.X; gy.Yaw = v.Y; gy.Roll = v.Z;
                    m_gyroLast[i] = v;
                }
            }
        }

        void Detonate(string why)
        {
            int n = 0;
            foreach (var w in m_warheads) if (!w.Closed && w.IsFunctional) { w.IsArmed = true; w.Detonate(); n++; }
            End(Phase.Complete, "detonated " + n + " warhead(s): " + why);
        }

        void End(Phase p, string why)
        {
            foreach (var t in m_thr) if (!t.Closed) t.ThrustOverridePercentage = 0;
            foreach (var g in m_gyros) if (!g.Closed) g.GyroOverride = false;
            if (p == Phase.Failed) foreach (var w in m_warheads) if (!w.Closed) w.IsArmed = false;
            NeedsUpdate &= ~MyEntityUpdateEnum.EACH_FRAME;
            SetPhase(p, why + (m_dist >= 0 ? ", last distance " + m_dist.ToString("0.0") + " m" : ""));
        }

        /// Reset a finished controller (terminal button), so a reloaded missile can be used again.
        public void Reset()
        {
            if (InFlight) return;
            Phase = Phase.Idle; m_snapshot.Clear(); m_ready = false;
            Credit.Log(Id + " reset");
            UpdateStatus(true);
        }
    }
}
