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
        Idle, Ready, Riding, LaunchDetected, Clearance, TrackingDelay, Acquisition,
        Cruise, Terminal, Operator, ClusterDeploy, TargetLost, Complete, Failed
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
            bool had = LoadSettings();
            if (!had && MissileSession.IsServer)
            {
                string set, from;
                if (Rearm.TryRestore(this, out set, out from)) { S = Settings.Parse(set); Credit.Log("controller " + Block.EntityId + ": rearm - settings taken from '" + from + "' that stood here"); }
            }
            SaveSettings();   // creates the storage component now, never during a save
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
            if (m_rec != null) { string sum = m_rec.Finish("controller destroyed or removed in flight, phase " + Phase); Score(m_rec, m_rec.MinDist <= S.FuseDist + 2); Publish(m_rec, sum, "destroyed"); m_rec = null; }
        }

        /// Called by the game WHILE it enumerates the block's components for a save. Adding a component
        /// here throws "Collection was modified" and fails the save (seen in the 21:17 autosave), so the
        /// storage is created in UpdateOnceBeforeFrame and written on every change instead.
        public override bool IsSerialized()
        {
            return base.IsSerialized();
        }

        string Id { get { return "[" + Block.EntityId + "]"; } }

        // --------------- settings ---------------

        /// True when the block had saved settings.
        bool LoadSettings()
        {
            string s;
            if (Block.Storage != null && Block.Storage.TryGetValue(MissileSession.StorageGuid, out s)) { S = Settings.Parse(s); return true; }
            S = new Settings();
            return false;
        }

        void SaveSettings()
        {
            if (Block.Storage == null) Block.Storage = new MyModStorageComponent();   // never call from IsSerialized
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

        public void ClientStatus(string s)
        {
            Hud = HudData.Parse(s);
            m_clientStatus = Hud.ToText();
            SetStatusLight(Hud);
            Block.RefreshCustomInfo();
        }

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
        public HudData Hud = new HudData();
        int m_checkTick = -1;
        string m_warning = "";
        double m_closing;

        /// Pre-launch checklist, counted on the controller's grid (and tags in its construct). Every 3 s.
        void CountChecklist()
        {
            var g = Block.CubeGrid;
            int thr = 0, gyro = 0, war = 0; double fwd = 0, other = 0;
            int fdir = (int)Block.Orientation.Forward;
            int cam = 0;
            var nm = NestMap.For(g, false);
            var part = nm.G.Part(Block.EntityId);
            s_tmp.Clear(); g.GetBlocks(s_tmp, x => x.FatBlock != null && x.FatBlock.IsFunctional && (x.FatBlock is IMyThrust || x.FatBlock is IMyGyro || x.FatBlock is IMyWarhead || x.FatBlock is IMyCameraBlock));
            foreach (var x in s_tmp)
            {
                if (!(x.FatBlock is IMyGyro) && !nm.InPart(part, x)) continue;      // another missile's blocks or the host's
                var t = x.FatBlock as IMyThrust;
                if (t != null) { thr++; if ((int)Base6Directions.GetOppositeDirection(t.Orientation.Forward) == fdir) fwd += t.MaxEffectiveThrust; else other += t.MaxEffectiveThrust; continue; }
                if (x.FatBlock is IMyCameraBlock) { if (x.FatBlock.Orientation.Forward == Block.Orientation.Forward) cam++; continue; }
                if (x.FatBlock is IMyGyro) gyro++; else war++;
            }
            s_tmp.Clear();
            int lt = 0, ct = 0;
            var grids = new List<IMyCubeGrid>(); MyAPIGateway.GridGroups.GetGroup(g, GridLinkTypeEnum.Physical, grids);
            foreach (var gg in grids)
            {
                gg.GetBlocks(s_tmp, x => x.FatBlock is IMyTerminalBlock);
                foreach (var x in s_tmp) { var n = ((IMyTerminalBlock)x.FatBlock).CustomName; if (n.Contains("[Launch]")) lt++; }
                s_tmp.Clear();
            }
            ct = nm.G.ClusterLinks(Block.EntityId).Count;
            Hud.Riders = nm.G.Riders(Block.EntityId, nm.Controllers);
            try { m_rin = RangeGather.Gather(this, nm, part, m_tanks, m_bats); m_rout = RangeEstimate.Estimate(m_rin); Hud.RangeText = RangeEstimate.Short(m_rout); Hud.RangeOk = m_rout.Range > 0; }
            catch (Exception e) { Hud.RangeText = "?"; Credit.Log(Id + " range estimate failed: " + e.Message); }
            Hud.Parent = m_parent != null && m_parent.Block != null ? m_parent.Block.CustomName : "";
            Hud.Thr = thr; Hud.Gyro = gyro; Hud.War = war; Hud.FwdKN = (float)(fwd / 1000); Hud.OtherKN = (float)(other / 1000); Hud.LaunchTags = lt; Hud.ClusterTags = ct; Hud.Cam = cam;
            m_warning = fwd <= 0 && other > 0 ? "No thrust toward the screen face (nose)" : m_nestWarning;
        }

        void UpdateStatus(bool force)
        {
            var h = Hud;
            h.State = Phase.ToString(); h.Mode = S.Mode == TargetMode.GpsNeighbourhood ? "GPS" : "HOST";
            h.Flying = InFlight; h.Ready = m_ready; h.Armed = m_armed; h.Terminal = m_terminal && InFlight; h.Auto = S.AutoLaunch;
            h.Cluster = S.ClusterOn && (InFlight ? m_clusterLinks.Count > 0 : h.ClusterTags > 0);
            h.Clear = S.ClearDelay; h.Track = S.TrackDelay; h.ArmDelay = S.ArmDelay; h.ArmDist = S.ArmDist; h.Fuse = S.FuseDist;
            h.NavN = S.NavN; h.TermN = S["TermNav"]; h.TermRange = S.TermRange;
            if (InFlight)
            {
                h.T = (float)FlightTime; h.Dist = (float)m_dist; h.Vel = (float)MissileSpeed; h.Closing = (float)m_closing;
                var te = TargetEntity;
                h.Target = te != null ? te.DisplayName : (m_source != null ? m_source.Describe() : "");
                h.Capture = m_launchCapture; h.Released = m_clusterReleased; h.ReleaseLimit = m_clusterLimit;
                h.HostDist = m_host != null && EntitySource.Alive(m_host) ? (float)DistToEntity(m_host) : -1;
                h.HostGrid = m_host != null ? m_host.EntityId : 0;
            }
            else
            {
                if (++m_checkTick % 18 == 0 || force) { CountChecklist(); if (Phase != Phase.Complete && Phase != Phase.Failed) Rearm.Remember(this); }       // 6 Hz caller -> every 3 s
                h.T = 0; h.Dist = -1; h.HostGrid = 0;
            }
            var probs = S.Problems(); var bl = new StringBuilder();
            foreach (var p in probs) if (!p.StartsWith("Note:")) { if (bl.Length > 0) bl.Append(" | "); bl.Append(p); }
            h.Problems = bl.ToString(); h.Warning = m_warning;
            m_tick10++;
            h.Notice = m_tick10 < m_noticeUntil ? m_notice : "";
            StatusText = h.ToText();
            SetStatusLight(h);
            if (++m_statusTick % 3 == 0 || force)
            {
                var wire = h.Serialize();
                if (wire != m_lastSent || m_statusTick % 90 == 0)    // ~15 s resend for late joiners
                {
                    m_lastSent = wire;
                    if (MissileSession.Instance != null) MissileSession.Instance.SendStatus(this, wire);
                    Block.RefreshCustomInfo();
                }
            }
        }

        Color m_lightLast = Color.Transparent;
        /// Front status light (material HM_Status): green ready, amber not ready / launching, cyan cruise,
        /// red armed or terminal, grey finished.
        void SetStatusLight(HudData h)
        {
            Color c; float e = 1f;
            if (!Block.IsFunctional) { c = Color.Black; e = 0; }
            else if (h.Flying) c = h.Armed || h.Terminal ? Color.Red : (h.State == "Cruise" ? new Color(60, 200, 255) : new Color(255, 170, 0));
            else if (h.State == "Ready") c = Color.Lime;
            else if (h.State == "Riding") c = new Color(200, 80, 255);
            else if (h.State == "Complete" || h.State == "Failed") { c = new Color(60, 60, 60); e = 0.2f; }
            else c = new Color(255, 170, 0);
            if (c == m_lightLast) return;
            m_lightLast = c;
            Block.SetEmissiveParts("HM_Status", c, e);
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
            long t0 = Perf.Start();
            try { Update10Inner(); } finally { Perf.Stop(Perf.Update10, t0); }
        }

        void Update10Inner()
        {
            try
            {
                if (!MissileSession.IsServer) return;
                if (InFlight) { FlightSlow(); UpdateStatus(false); return; }
                if (Phase == Phase.Complete || Phase == Phase.Failed) { UpdateStatus(false); return; }

                var probs = S.Problems();
                bool ready = Block.IsWorking && !S.Blocking(probs);
                if (ready != m_ready) { m_ready = ready; m_snapshot.Clear(); }
                if (ready) UpdateRiding(); else m_parent = null;
                // maintenance self-test, spread over time by the block id
                if (Config.AutoTestMinutes > 0 && ++m_autoTest % (Config.AutoTestMinutes * 360) == (int)(Math.Abs(Block.EntityId) % 360)) RunSelfTest(false);
                SetPhase(!ready ? Phase.Idle : m_parent != null ? Phase.Riding : Phase.Ready, ready ? (m_parent != null ? "rides on " + m_parent.Id : null) : (Block.IsWorking ? "invalid settings" : "block off or damaged"));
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

        // --------------- nesting ---------------
        MissileController m_parent;          // the controller this one rides on (null = free)
        string m_nestWarning = "";
        bool m_releasedByParent;
        int m_rideCheck = -1, m_rideGroup;

        // --------------- notices, fire log ---------------
        string m_notice = "", m_shooter; int m_noticeUntil; string m_firedBy; long m_firedById, m_shooterId;

        /// Server limit: missiles in flight per owner (server settings).
        bool UnderLimit()
        {
            if (Config.MaxInFlightPerOwner <= 0 || MissileSession.Instance == null) return true;
            int n = 0;
            foreach (var o in MissileSession.Instance.Controllers.Values) if (o != this && o.InFlight && o.Block != null && o.Block.OwnerId == Block.OwnerId) n++;
            if (n < Config.MaxInFlightPerOwner) return true;
            Credit.Log(Id + " launch refused: " + n + " missile(s) of this owner in flight, server limit " + Config.MaxInFlightPerOwner);
            Notice("LIMIT: " + n + " in flight (server max " + Config.MaxInFlightPerOwner + ")");
            return false;
        }

        /// Stats: a hit is a detonation within fuse range of the target.
        /// Board: last flight line and its top-down track for the launch ship's screens.
        void Publish(FlightRecorder rec, string sum, string how)
        {
            if (m_host == null) return;
            Board.Put(Board.Event, m_host.EntityId, "LAST " + Block.CustomName + (S.Training ? " (training)" : "") + ": " + sum, false);
            try { Board.Put(Board.Track, m_host.EntityId, rec.Track2D(Block.CustomName, how, m_lastGrav), false); } catch (Exception e) { Credit.Log(Id + " track failed: " + e.Message); }
        }

        void Score(FlightRecorder rec, bool detonated)
        {
            try { Stats.Add(m_shooter + (S.Training ? " (training)" : ""), FactionTag(m_shooterId), detonated && rec.MinDist <= S.FuseDist + 2, rec.MinDist < double.MaxValue ? rec.MinDist : -1, rec.H2UsedPct); } catch (Exception e) { Credit.Log(Id + " stats failed: " + e.Message); }
        }
        int m_tick10;
        public void Notice(string text) { m_notice = text; m_noticeUntil = m_tick10 + 120; UpdateStatus(true); }   // 20 s at 6 Hz
        static string PlayerName(long identity)
        {
            var l = new List<IMyPlayer>(); MyAPIGateway.Players.GetPlayers(l, p => p.IdentityId == identity);
            return l.Count > 0 ? l[0].DisplayName : "identity " + identity;
        }

        public void ServerSelfTest() { RunSelfTest(true); }

        /// Manual (TEST) or maintenance (every AutoTestMinutes while waiting on the pad).
        void RunSelfTest(bool manual)
        {
            if (InFlight) return;
            int bad, total; var det = new List<string>();
            string r = SelfTest.Run(this, out bad, out total, det);
            string fault = bad > 0 ? "TEST FAIL: " + (det.Count > 0 ? det[0] : bad + " bad") : "";
            if (manual || fault != Hud.Fault) Credit.Log(Id + (manual ? " " : " maintenance ") + r);
            Hud.Fault = fault;
            if (manual || bad > 0) Notice(r);
        }

        int m_autoTest = -1;

        static string FactionTag(long identity)
        {
            try { var f = MyAPIGateway.Session.Factions.TryGetPlayerFaction(identity); return f != null ? f.Tag : ""; } catch { return ""; }
        }

        // --------------- range estimate and flight recorder ---------------
        readonly List<IMyGasTank> m_tanks = new List<IMyGasTank>();
        readonly List<IMyBatteryBlock> m_bats = new List<IMyBatteryBlock>();
        RangeIn m_rin; RangeOut m_rout;
        FlightRecorder m_rec;
        int m_recCall, m_thrStart, m_gyrStart;
        Vector3D m_lastGrav;

        /// Sticky: once riding, stay riding while the parent is still in the construct. Else ask the tree.
        void UpdateRiding()
        {
            var grids = new List<IMyCubeGrid>();
            MyAPIGateway.GridGroups.GetGroup(Block.CubeGrid, GridLinkTypeEnum.Physical, grids);
            if (m_parent != null && m_parent.Block != null && !m_parent.Block.Closed && grids.Contains(m_parent.Block.CubeGrid)) return;
            if (m_parent != null && m_parent.InFlight) return;   // parent just left: DetectLaunch handles it
            // every 3 s, and at once when the construct changes
            if (++m_rideCheck % 18 != 0 && grids.Count == m_rideGroup) return;
            m_rideGroup = grids.Count;
            var nm = NestMap.For(Block.CubeGrid, false);
            if (!nm.Controllers.Contains(Block.EntityId)) nm = NestMap.For(Block.CubeGrid, true);   // built before this block existed
            bool viaCluster;
            long pid = nm.G.ParentController(Block.EntityId, out viaCluster);
            var p = pid != 0 ? nm.ControllerById(pid) : null;
            if (p != m_parent)
            {
                m_parent = p;
                Credit.Log(Id + (p != null ? " RIDING on " + p.Id + (viaCluster ? " behind its [Cluster] link" : " with NO [Cluster] link between (it can never release this missile)") : " free (no parent controller)"));
            }
            m_nestWarning = p != null && !viaCluster ? "Rides on '" + p.Block.CustomName + "' with no [Cluster] link" : "";
        }

        void DetectLaunch()
        {
            var grid = Block.CubeGrid;
            HookSplit(grid);
            m_now.Clear();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Physical, m_now);

            if (m_snapshot.Count == 0) { TakeSnapshot(grid); return; }

            if (m_parent != null)
            {
                var pb = m_parent.Block;
                bool here = pb != null && !pb.Closed && m_now.Contains(pb.CubeGrid);
                if (here)
                {
                    // still riding: separations (the parent leaving the host) are not ours
                    if (m_now.Count != m_snapshot.Count || grid.EntityId != m_snapCtrlGrid) TakeSnapshot(grid);
                    m_splitA = m_splitB = null; m_manualPending = false;
                    return;
                }
                var parent = m_parent; m_parent = null; m_nestWarning = "";
                if (pb != null && !pb.Closed && parent.InFlight)
                {
                    bool thrust = Count<IMyThrust>(grid) > 0, gyro = Count<IMyGyro>(grid) > 0;
                    if (!thrust || !gyro) { Credit.Log(Id + " released by " + parent.Id + " but cannot fly (thrust=" + thrust + " gyro=" + gyro + ")"); TakeSnapshot(grid); return; }
                    if (!Config.Nesting) { Credit.Log(Id + " released by " + parent.Id + " but nesting is off on this server: NOT launched"); TakeSnapshot(grid); return; }
                    if (!UnderLimit()) { TakeSnapshot(grid); return; }
                    m_releasedByParent = true;
                    BeginFlight(pb.CubeGrid, "released by parent " + parent.Id);
                    return;
                }
                Credit.Log(Id + " separated from parent " + parent.Id + " while the parent was not flying: NOT launched");
                TakeSnapshot(grid); m_splitA = m_splitB = null;
                return;
            }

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
            if (!UnderLimit()) { TakeSnapshot(grid); m_manualPending = false; return; }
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
        public void ServerLaunchCommand(long requester = 0)
        {
            if (InFlight) return;
            if (!m_ready) { Credit.Log(Id + " launch refused: not ready (" + Phase + ")"); Notice("LAUNCH REFUSED: not ready"); return; }
            if (m_parent != null) { Credit.Log(Id + " launch refused: riding on " + m_parent.Id + " (launch the parent; it releases this missile)"); Notice("LAUNCH REFUSED: riding, launch the parent"); return; }
            string who = requester != 0 ? PlayerName(requester) : "script";
            string deny;
            if (!FriendlyGuard.MayFire(this, requester, out deny)) { Credit.Log(Id + " launch refused for " + who + ": " + deny); Notice("LAUNCH REFUSED for " + who + ": " + deny); return; }
            if (!UnderLimit()) return;
            if (m_snapshot.Count == 0) TakeSnapshot(Block.CubeGrid);
            // stage 2: read the host target while still attached (merged host and missile are one grid)
            m_preCapture = null; m_preHow = null;
            if (S.UseHostTarget)
            {
                var part = new HashSet<IMySlimBlock>(MissilePart());
                m_preCapture = HostCapture.Capture(Block.CubeGrid, this, b => part.Contains(b), out m_preHow);
                Credit.Log(Id + " pre-release capture: " + (m_preCapture != null ? m_preHow + " -> " + m_preCapture.DisplayName + " [" + m_preCapture.EntityId + "]" : "nothing"));
            }
            if (S.FriendlyGuard || Config.ForceGuard)
            {
                Vector3D? tp = null; Vector3D gp; string gn;
                if (EntitySource.Alive(m_preCapture)) tp = m_preCapture.WorldAABB.Center;
                else if (S.Mode == TargetMode.GpsNeighbourhood && Settings.TryParseGps(S.Gps, out gp, out gn)) tp = gp;
                string block = FriendlyGuard.Check(this, tp);
                if (block != null) { m_preCapture = null; Credit.Log(Id + " launch refused by the friendly-fire guard: " + block); Notice("GUARD: " + block); return; }
            }
            m_firedBy = who; m_firedById = requester;
            Credit.Log(Id + " FIRE by " + who);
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
                if (fb == null || IsClusterLink(fb)) continue;      // never drop the payload on the pad
                if (Release(fb)) n++;
            }
            return n;
        }

        /// A [Cluster] block, or a merge block joined to one: that link belongs to the payload release.
        static bool IsClusterLink(IMyTerminalBlock b)
        {
            if (b.CustomName.Contains("[Cluster]")) return true;
            var m = b as SpaceEngineers.Game.ModAPI.IMyShipMergeBlock;
            return m != null && m.Other != null && m.Other.CustomName.Contains("[Cluster]");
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
        // 0.12.1 launch-ship safety (Safety.cs)
        readonly HashSet<long> m_launchGrids = new HashSet<long>();
        static readonly List<IMyCubeGrid> s_lg = new List<IMyCubeGrid>();
        bool m_avoiding;
        public static int AvoidCount, RefusedTargets, RefusedDetonations, SafeDisarms;

        /// Is this grid part of the launch ship (its construct at launch, or now)? Never a target.
        public bool IsLaunchShip(IMyEntity e)
        {
            var g = (e != null ? e.GetTopMostParent() : null) as IMyCubeGrid;
            if (g == null) return false;
            if (m_launchGrids.Contains(g.EntityId)) return true;
            if (m_host != null && !m_host.MarkedForClose)
            {
                s_lg.Clear(); MyAPIGateway.GridGroups.GetGroup(m_host, GridLinkTypeEnum.Mechanical, s_lg);
                bool hit = s_lg.Contains(g); s_lg.Clear();
                if (hit) return true;
            }
            return false;
        }

        /// Null if e may be a target; else why not. The missile itself and the launch ship are refused (0.12.2: own and
        /// faction grids are targets again; FRIENDLY GUARD only checks the launch).
        public string RefuseTarget(IMyEntity e)
        {
            if (e == null) return null;
            var top = e.GetTopMostParent();
            string why = null;
            if (top == Block.CubeGrid) why = "that is this missile";
            else if (IsLaunchShip(top)) why = "'" + top.DisplayName + "' is the launch ship";
            else
            {
                // 0.12.8: enemies only (0.12.2 had let own and faction grids be targets). Training mode keeps
                // any target: its warheads never arm, and training against your own drones needs it.
                string rel;
                if (!S.Training && !IsEnemy(top, out rel)) { why = "'" + top.DisplayName + "' is not an enemy (" + rel + ")"; RefusedFriendly++; }
            }
            if (why != null) RefusedTargets++;
            return why;
        }

        public static int RefusedFriendly;
        static readonly List<IMyPlayer> s_players = new List<IMyPlayer>();

        /// Is this grid or person an enemy of the controller's owner? Same test as the area search:
        /// the game's relation between the controller's owner and the target's owner.
        public bool IsEnemy(IMyEntity top, out string rel)
        {
            long owner = 0;
            var g = top as IMyCubeGrid;
            var ch = top as IMyCharacter;
            if (g != null)
            {
                if (g.BigOwners == null || g.BigOwners.Count == 0) { rel = "unowned"; return false; }
                owner = g.BigOwners[0];
            }
            else if (ch != null)
            {
                s_players.Clear();
                try { MyAPIGateway.Players.GetPlayers(s_players); } catch { }
                foreach (var pl in s_players) if (pl != null && pl.Character == ch) { owner = pl.IdentityId; break; }
                s_players.Clear();
                if (owner == 0) { rel = "person with no player"; return false; }
            }
            else { rel = "not a grid or a person"; return false; }
            var r = Block.GetUserRelationToOwner(owner);
            rel = r == MyRelationsBetweenPlayerAndBlock.Owner || r == MyRelationsBetweenPlayerAndBlock.FactionShare ? "own or faction"
                : r == MyRelationsBetweenPlayerAndBlock.Friends ? "friendly" : r == MyRelationsBetweenPlayerAndBlock.Enemies ? "enemy" : "neutral";
            return r == MyRelationsBetweenPlayerAndBlock.Enemies;
        }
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
        bool m_terminal;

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
            m_manualPending = false; m_parent = null; m_nestWarning = "";
            m_host = host;
            m_launchGrids.Clear();
            if (host != null) { s_lg.Clear(); MyAPIGateway.GridGroups.GetGroup(host, GridLinkTypeEnum.Mechanical, s_lg); foreach (var g in s_lg) m_launchGrids.Add(g.EntityId); s_lg.Clear(); }
            Credit.Log(Id + " launch ship: " + (host != null ? "'" + host.DisplayName + "', " + m_launchGrids.Count + " grid(s) in its mechanical construct" : "none"));
            m_avoiding = false;
            m_tick = 0; m_armed = false; m_dist = -1; m_minDist = double.MaxValue; m_lostSince = -1; m_acqSince = -1; m_gpsFallback = false; m_selfSearch = false; m_haveAim = false; m_terminal = false; m_opMode = 0;
            m_source = null;
            UnhookSplit();
            LaunchPos = Block.CubeGrid.Physics != null ? Block.CubeGrid.Physics.CenterOfMassWorld : Block.GetPosition();
            MissilePos = LaunchPos;
            SetPhase(Phase.LaunchDetected, why);
            CaptureAtLaunch();
            Collect();
            m_rec = new FlightRecorder(Id, Block.CustomName, LaunchPos, m_rin, m_rout); m_recCall = 0;
            Credit.Log(Id + " range estimate at launch: " + m_rin + " -> " + RangeEstimate.Short(m_rout));
            CountWorking(out m_thrStart, out m_gyrStart); Hud.Damage = "";
            if (host != null)
            {
                Board.Put(Board.Event, host.EntityId, "LAUNCH " + Block.CustomName + (m_firedBy != null ? " by " + m_firedBy : " (separation)") + "  " + DateTime.Now.ToString("HH:mm"), false);
                Fx.Cue(host, Fx.LaunchTag, MissileSession.Tick);
                Fx.Sound("HM_Launch", Block.GetPosition(), false);
            }
            m_shooter = m_firedBy ?? PlayerName(Block.OwnerId); m_shooterId = m_firedById != 0 ? m_firedById : Block.OwnerId; m_firedBy = null; m_firedById = 0;
            ClusterSetup();
            NeedsUpdate |= MyEntityUpdateEnum.EACH_FRAME;
        }

        /// Stage 2: the target is read ONCE, here, and kept even if the host locks something else later.
        /// A tracked entity with this missile's subsystem aim.
        public EntitySource Track(IMyEntity e)
        {
            var src = new EntitySource(e) { Subsystem = (int)S.Aim };
            src.Near = () => MissilePos;
            return src;
        }

        void CaptureAtLaunch()
        {
            m_captured = null;
            m_launchCapture = "";
            if (HandoffEntity != 0)
            {
                var e = MyAPIGateway.Entities.GetEntityById(HandoffEntity);
                string no = RefuseTarget(e);
                if (no != null) { Credit.Log(Id + " PB handoff entity REFUSED: " + no); Notice("TARGET REFUSED: " + no); }
                else if (EntitySource.Alive(e)) { m_captured = Track(e); m_launchCapture = "PB handoff entity " + e.DisplayName; }
            }
            bool ownGps = m_releasedByParent && S.Mode == TargetMode.GpsNeighbourhood;
            if (ownGps) Credit.Log(Id + " released by parent in GPS mode: flies to its own GPS area, parent target not taken");
            if (m_captured == null && S.UseHostTarget && !ownGps)
            {
                IMyEntity t = m_preCapture; string how = m_preHow;
                if (!EntitySource.Alive(t) && m_host != null)
                {
                    var own = Block.CubeGrid;
                    t = HostCapture.Capture(m_host, this, b => b.CubeGrid == own, out how);
                }
                string no = RefuseTarget(t);
                if (no != null) { Credit.Log(Id + " capture REFUSED (" + how + "): " + no); Notice("TARGET REFUSED: " + no); t = null; }
                if (EntitySource.Alive(t)) { m_captured = Track(t); m_launchCapture = how + ": " + t.DisplayName; }
            }
            if (m_captured == null && HandoffPos != Vector3D.Zero)
            { m_captured = new PointSource(HandoffPos, "PB handoff"); m_launchCapture = "PB handoff position"; }
            m_preCapture = null; m_preHow = null;
            if (m_captured == null) m_launchCapture = ownGps ? "own GPS (released by parent)" : "no target captured (" + HostCapture.LastDetail + ")";
            Credit.Log(Id + " capture at launch: " + m_launchCapture);
            m_releasedByParent = false;
        }
        ITargetSource m_captured;

        void Collect()
        {
            var g = Block.CubeGrid;
            m_thr.Clear(); m_thrDir.Clear(); m_thrLast.Clear(); m_gyros.Clear(); m_gyroLast.Clear(); m_warheads.Clear();
            for (int i = 0; i < 6; i++) m_cap[i] = 0;
            var nm = NestMap.For(g, true);
            var part = nm.G.Part(Block.EntityId);
            int skipped = 0;
            try { m_rin = RangeGather.Gather(this, nm, part, m_tanks, m_bats); m_rout = RangeEstimate.Estimate(m_rin); } catch (Exception e) { Credit.Log(Id + " range gather failed: " + e.Message); }
            s_tmp.Clear(); g.GetBlocks(s_tmp, b => b.FatBlock != null);
            foreach (var s in s_tmp)
            {
                // thrusters and warheads of a nested missile (or of anything not ours) are left alone;
                // gyros on the same grid turn the same body, so they all help
                if ((s.FatBlock is IMyThrust || s.FatBlock is IMyWarhead) && !nm.InPart(part, s)) { skipped++; continue; }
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
            if (skipped > 0) Credit.Log(Id + " collect: " + m_thr.Count + " thruster(s), " + m_warheads.Count + " warhead(s) of its own; " + skipped + " thruster/warhead block(s) left to nested missiles");
            // the missile flies toward the controller's front (screen) face
            int want = (int)Block.Orientation.Forward;                    // grid-frame direction of the block's Forward
            if (m_cap[want] > 0) m_mainDir = want;
            else
            {
                m_mainDir = 0;
                for (int i = 1; i < 6; i++) if (m_cap[i] > m_cap[m_mainDir]) m_mainDir = i;
                m_warning = "No thrust toward the screen face; flying along " + (Base6Directions.Direction)m_mainDir;
                Credit.Log(Id + " WARNING: no thrusters push toward the controller's front; flying along the strongest thrust (" + (Base6Directions.Direction)m_mainDir + ") instead. Turn the controller so its screen faces the nose.");
            }
            Credit.Log(Id + " actuators: " + m_thr.Count + " thrusters, " + m_gyros.Count + " gyros, " + m_warheads.Count + " warheads; main axis " + (Base6Directions.Direction)m_mainDir + " " + (m_cap[m_mainDir] / 1000).ToString("0.0") + " kN");
        }

        public override void UpdateBeforeSimulation()
        {
            if (!InFlight) return;
            long t0 = Perf.Start();
            try { FlightFast(); }
            catch (Exception e) { Credit.Log(Id + " flight error: " + e); End(Phase.Failed, "exception"); }
            Perf.Stop(Perf.Flight, t0);
        }

        /// 60 Hz entry; the work runs at 30 Hz.
        void FlightFast()
        {
            m_tick++;
            if ((m_tick & 1) != 0) return;
            const double dt = 2.0 / 60.0;
            var grid = Block.CubeGrid;
            if (grid.Physics == null || !Block.IsFunctional) { End(Phase.Failed, "controller lost"); return; }
            if (m_recollect) { m_recollect = false; Collect(); CountWorking(out m_thrStart, out m_gyrStart); }   // a release takes blocks away on purpose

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

            // safety: back inside the safe distance of the launch ship -> warheads off until clear again
            if (m_armed && m_host != null && EntitySource.Alive(m_host) && DistToEntity(m_host) < S.ArmDist)
            {
                foreach (var w in m_warheads) if (!w.Closed && w.IsArmed) w.IsArmed = false;
                m_armed = false; SafeDisarms++;
                Credit.Log(Id + " SAFETY: back within " + S.ArmDist.ToString("0") + " m of the launch ship; warheads DISARMED (they re-arm when clear)");
            }

            // TV guidance: an operator looking through the missile's camera steers, or the missile holds the heading they gave
            if (m_opMode != 0)
            {
                if (m_opMode == 1 && m_tick > m_opUntil) { m_opMode = 2; m_opHoldSince = m_tick; Credit.Log(Id + " operator: holding heading"); }
                if (m_opMode == 2 && m_tick - m_opHoldSince > 600)
                {
                    m_opMode = 0; m_source = m_opPrevSource; m_minDist = double.MaxValue;
                    Credit.Log(Id + " operator gone 10 s: autonomous guidance resumes");
                    SetPhase(Phase.Cruise, "operator timeout");
                }
                else
                {
                    SetPhase(Phase.Operator, null);
                    m_aWorld = axis * k.MaxAccel;                                   // full thrust along the nose
                    if (m_armed && ImpactAhead(k, dt)) { Detonate("operator: impact ahead"); return; }
                    Actuate(axis, m_aWorld, mass, 0, m_opMode == 1 ? m_opOmega : Vector3D.Zero);
                    if (m_tick % 60 == 0) Credit.Log(Id + " tel t=" + t.ToString("0.0") + " ph=Operator mode=" + (m_opMode == 1 ? "steer" : "hold") + " v=" + MissileSpeed.ToString("0.0") + " omega=" + m_opOmega.Length().ToString("0.00"));
                    return;
                }
            }

            if (m_source == null)
            {
                SetPhase(Phase.Acquisition, null);
                m_source = Acquire();
                if (m_source == null) { Lost(k, axis, mass, S.Mode == TargetMode.HostTarget ? "HOST mode: nothing captured (" + (S.UseHostTarget ? HostCapture.LastDetail : "CAPTURE HOST is off") + ")" : "no target and no GPS point"); return; }
                Credit.Log(Id + " acquisition: " + m_source.Describe());
            }

            AimPoint aim;
            if (!m_source.Update(dt, out aim))
            {
                // target invalid or destroyed: re-acquire around where it was, then the GPS fallback rules
                Credit.Log(Id + " target " + m_source.Describe() + " lost");
                m_source = m_haveAim ? (ITargetSource)new AreaSearch(this, m_lastAim.Pos + m_lastAim.Vel * 1.0, "last known position", S.Radius, S.Prio, S.Fall, S.SearchTime) : null;
                m_lostSince = t; m_minDist = double.MaxValue; m_terminal = false;   // new source starts in cruise
                SetPhase(Phase.TargetLost, "re-acquiring near last known position");
                if (m_source == null) { Lost(k, axis, mass, "no last known position"); return; }
                m_source.Update(dt, out aim);
            }
            m_lastAim = aim; m_haveAim = true;

            var area = m_source as AreaSearch;
            if (area != null && area.State == AreaSearch.St.SelfDestruct) { if (m_armed) Detonate("search fallback: self-destruct"); else End(Phase.Failed, "search fallback: self-destruct, but unarmed"); return; }
            if (area != null && area.State == AreaSearch.St.Disarm) { End(Phase.Complete, "search fallback: disarm"); return; }

            double tgo, closing;
            bool terminal = m_dist >= 0 && m_dist <= S.TermRange && m_source.FuseActive;   // last tick's distance; never on a waypoint
            if (terminal != m_terminal) { m_terminal = terminal; Credit.Log(Id + (terminal ? " terminal guidance: N=" + S["TermNav"] : " cruise guidance: N=" + S.NavN) + " at " + m_dist.ToString("0") + " m"); }
            double navN = terminal ? S["TermNav"] : S.NavN;
            AimPoint steer = aim;
            bool avoid = false; Vector3D wp;
            if (m_host != null && EntitySource.Alive(m_host))
            {
                if (LaunchSafety.PathBlocked(m_host.WorldMatrix, m_host.LocalAABB, k.Pos, aim.Pos, out wp)) { avoid = true; steer = new AimPoint { Pos = wp, Vel = m_host.Physics != null ? (Vector3D)m_host.Physics.LinearVelocity : Vector3D.Zero }; }
            }
            if (avoid != m_avoiding)
            {
                m_avoiding = avoid; if (avoid) AvoidCount++;
                Credit.Log(Id + (avoid ? " SAFETY: the way to the target passes the launch ship '" + m_host.DisplayName + "'; steering around it" : " SAFETY: clear of the launch ship, back on the target") + " at t=" + t.ToString("0.0"));
            }
            m_aWorld = m_law.Command(ref k, ref steer, navN, out tgo, out closing);
            m_closing = closing;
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
                    if (S.Training && !m_source.IsPoint) { End(Phase.Complete, "training hit: " + (passed ? "closest approach " + m_minDist.ToString("0.0") : "within " + dist.ToString("0.0")) + " m"); return; }
                    if (m_source.IsPoint && passed) { End(Phase.Complete, "reached point unarmed"); return; }
                }
            }

            double spin = ClusterStep(k, aim, dt);
            if (!InFlight) return;
            Actuate(axis, m_aWorld, mass, spin);
            if (m_tick % 60 == 0)
                Credit.Log(Id + " tel t=" + t.ToString("0.0") + " ph=" + Phase + " d=" + dist.ToString("0") + " vc=" + closing.ToString("0.0") + " v=" + MissileSpeed.ToString("0.0")
                    + " tgo=" + tgo.ToString("0.0") + " aErr=" + MathHelper.ToDegrees(AngleBetween(axis, m_aWorld)).ToString("0") + "deg A=" + k.MaxAccel.ToString("0.0") + " g=" + k.Grav.Length().ToString("0.00")
                    + " N=" + navN.ToString("0.#") + " spin=" + spin.ToString("0.0") + " src=" + m_source.Describe());
        }

        /// 6 Hz flight duties: arming, timeouts, submunition pick-up.
        void RecordSample()
        {
            if (m_rec == null) return;
            double h2, el; RangeGather.Stores(m_tanks, m_bats, out h2, out el);
            Vector3D v = Block.CubeGrid.Physics != null ? (Vector3D)Block.CubeGrid.Physics.LinearVelocity : Vector3D.Zero;
            m_rec.Sample(FlightTime, MissilePos, v, Phase.ToString(), m_haveAim ? (Vector3D?)m_lastAim.Pos : null, m_dist, h2, el, m_armed);
        }

        void CountWorking(out int thr, out int gyr)
        {
            thr = 0; gyr = 0;
            foreach (var t in m_thr) if (!t.Closed && t.IsFunctional) thr++;
            foreach (var g in m_gyros) if (!g.Closed && g.IsFunctional) gyr++;
        }

        void FlightSlow()
        {
            if (++m_recCall % 3 == 1) RecordSample();          // 6 Hz caller -> 2 Hz
            m_lastGrav = Gravity;
            if (m_recCall % 6 == 0)
            {
                int thr, gyr; CountWorking(out thr, out gyr);
                string dmg = thr < m_thrStart || gyr < m_gyrStart ? "DAMAGE THR " + thr + "/" + m_thrStart + " GYRO " + gyr + "/" + m_gyrStart : "";
                if (dmg != Hud.Damage) { if (dmg.Length > 0) Credit.Log(Id + " " + dmg + " at t=" + FlightTime.ToString("0.0")); Hud.Damage = dmg; }
            }
            double t = FlightTime;
            if (t > S.MaxFlight) { if (m_armed) Detonate("max flight time"); else End(Phase.Failed, "max flight time, unarmed"); return; }

            if (S.Training) { foreach (var w in m_warheads) if (!w.Closed && w.IsArmed) w.IsArmed = false; }   // training: never armed
            else if (!m_armed)
            {
                double hostDist = m_host != null && EntitySource.Alive(m_host) ? DistToEntity(m_host) : double.MaxValue;
                if (t >= S.ArmDelay && hostDist >= S.ArmDist && !m_avoiding)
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

        public enum AcqPlan { Captured, LateHost, GpsSearch, CapturedOrNone, SelfSearch }
        /// Decision table, PURE.
        /// 0.12.3 made HOST mode never search the GPS area. That broke targeting for every HOST-mode missile whose
        /// ship gave no target at launch but had a GPS point set (0.12.2 and before searched that area, and found
        /// the enemy). 0.12.5: the ship is asked again for LateWaitSec first (the 0.12.3 late capture); if it still
        /// gives nothing and a GPS point is set, the missile searches the GPS area as 0.12.2 did.
        public const double LateWaitSec = 2.0;
        public static AcqPlan Plan(TargetMode mode, bool captured, bool gpsValid, double waitedSec)
        {
            if (mode == TargetMode.HostTarget)
            {
                if (captured) return AcqPlan.Captured;
                if (waitedSec < LateWaitSec) return AcqPlan.LateHost;
                // 0.12.6: no target given and no GPS point: the missile finds a target itself.
                return gpsValid ? AcqPlan.GpsSearch : AcqPlan.SelfSearch;
            }
            return gpsValid ? AcqPlan.GpsSearch : AcqPlan.CapturedOrNone;
        }
        /// The cluster deploys at the GPS point when its reference is GPS and the missile flies to the GPS area
        /// (GPS mode, or the HOST-mode fallback). PURE.
        public static bool ClusterUsesGps(DeployRef r, TargetMode mode, bool gpsValid, bool gpsFallback) { return r == DeployRef.GpsPoint && gpsValid && (mode == TargetMode.GpsNeighbourhood || gpsFallback); }
        double m_acqSince = -1; bool m_gpsFallback, m_selfSearch; public static int GpsFallbacks, SelfSearches;

        /// One acquisition strategy per mode, all feeding the same guidance law.
        ITargetSource Acquire()
        {
            Vector3D p; string n;
            bool gps = Settings.TryParseGps(S.Gps, out p, out n);
            if (S.Mode == TargetMode.HostTarget)
            {
                if (m_acqSince < 0) m_acqSince = FlightTime;
                var plan = Plan(S.Mode, m_captured != null, gps, FlightTime - m_acqSince);
                if (plan == AcqPlan.Captured) return m_captured;
                if (plan == AcqPlan.GpsSearch)
                {
                    m_gpsFallback = true; GpsFallbacks++;
                    Credit.Log(Id + " HOST mode: the ship gave no target in " + LateWaitSec.ToString("0") + " s (" + (S.UseHostTarget ? HostCapture.LastDetail : "CAPTURE HOST is off") + "); searching the GPS area '" + n + "' instead");
                    Notice("NO SHIP TARGET: searching GPS area");
                    return new AreaSearch(this, p, n, S.Radius, S.Prio, S.Fall, S.SearchTime);
                }
                if (plan == AcqPlan.SelfSearch)
                {
                    // Search the launch area: a sphere of the search radius round the point the missile was launched from.
                    var lt = LateHostCapture(); if (lt != null) return lt;
                    Vector3D c = LaunchPos;
                    m_selfSearch = true; SelfSearches++;
                    Credit.Log(Id + " HOST mode: no target given and no GPS point (" + (S.UseHostTarget ? HostCapture.LastDetail : "CAPTURE HOST is off") + "); searching the launch area: enemies within " + S.Radius.ToString("0") + " m of the launch point, " + S.Prio + ", then disarm if none in " + S.SearchTime.ToString("0") + " s");
                    Notice("NO TARGET GIVEN: searching launch area");
                    // Never strike or detonate at an empty point it chose itself: nothing found -> disarm.
                    return new AreaSearch(this, c, "launch area", S.Radius, S.Prio, Fallback.SearchThenDisarm, S.SearchTime);
                }
                return LateHostCapture();
            }
            // GPS neighbourhood: a captured target inside the search sphere wins; the GPS point itself is never a lock
            var ce = m_captured as EntitySource;
            if (ce != null && gps && Vector3D.Distance(ce.Entity.WorldAABB.Center, p) <= S.Radius) { Credit.Log(Id + " GPS mode: captured host target is inside the area"); return ce; }
            if (gps) return new AreaSearch(this, p, n, S.Radius, S.Prio, S.Fall, S.SearchTime);
            return m_captured;
        }

        /// 0.12.3: nothing captured at launch (HOST mode). The host's turrets / AI block / lock often find the
        /// target a moment later, so ask the host again at 2 Hz while the missile waits (the Lost window).
        int m_lateTick = -1000; public static int LateCaptures;
        ITargetSource LateHostCapture()
        {
            if (!S.UseHostTarget || m_host == null || !EntitySource.Alive(m_host) || m_tick - m_lateTick < 30) return null;
            m_lateTick = m_tick;
            var own = Block.CubeGrid; string how;
            var t = HostCapture.Capture(m_host, this, b => b.CubeGrid == own, out how);
            if (!EntitySource.Alive(t)) return null;
            string no = RefuseTarget(t);
            if (no != null) { Credit.Log(Id + " late capture REFUSED (" + how + "): " + no); return null; }
            LateCaptures++;
            m_captured = Track(t); m_launchCapture = how + " (late, t=" + FlightTime.ToString("0.0") + "): " + t.DisplayName;
            Credit.Log(Id + " late capture at t=" + FlightTime.ToString("0.0") + " s: " + how + " -> " + t.DisplayName + " [" + t.EntityId + "]");
            if (Phase == Phase.TargetLost) SetPhase(Phase.Cruise, "late capture");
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
            if (!S.ClusterOn || !Config.Cluster) return;
            var grids = new List<IMyCubeGrid>();
            MyAPIGateway.GridGroups.GetGroup(Block.CubeGrid, GridLinkTypeEnum.Physical, grids);
            // only our own [Cluster] links: a nested missile releases its own payload itself
            var nm = NestMap.For(Block.CubeGrid, true);
            foreach (int i in nm.G.ClusterLinks(Block.EntityId))
            {
                var tb = nm.Blocks[i].FatBlock as IMyTerminalBlock;
                if (tb != null) m_clusterLinks.Add(tb);
            }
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
            if (Settings.TryParseGps(S.Gps, out gp, out gn) && ClusterUsesGps(S.DepRef, S.Mode, true, m_gpsFallback)) { refPos = gp; refVel = Vector3D.Zero; refName = "GPS " + gn; }
            Vector3D r = refPos - k.Pos; double d = r.Length();
            double vc = d > 1e-3 ? -Vector3D.Dot(refVel - k.Vel, r / d) : 0;
            double tgoRef = vc > 1 ? d / vc : double.MaxValue;
            double rate = S.SpinRadPerSec * (S.SpinCcw ? -1 : 1);   // setting in rpm, roll in rad/s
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
        void Actuate(Vector3D axis, Vector3D aWorld, double mass, double spin, Vector3D? omegaOverride = null)
        {
            var grid = Block.CubeGrid;
            // attitude: desired angular velocity = P on the angle error, about axis x desired (or the operator's turn rate)
            Vector3D omega = Vector3D.Zero;
            double aLen = aWorld.Length();
            if (omegaOverride.HasValue) omega = omegaOverride.Value - axis * Vector3D.Dot(omegaOverride.Value, axis);
            else if (aLen > 1e-3)
            {
                Vector3D d = aWorld / aLen;
                Vector3D c = Vector3D.Cross(axis, d);
                double s = c.Length();
                double ang = Math.Atan2(s, Vector3D.Dot(axis, d));
                if (s > 1e-6) omega = c / s * Math.Min(ang * 6.0, 6.0);
                else if (ang > 3) omega = grid.WorldMatrix.Up * 3.0;   // exactly backwards: pick any axis
            }
            if (spin != 0) omega += axis * spin;
            else omega += axis * RollToUp(axis);                              // keep the controller's top away from gravity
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

        // ---------------- TV guidance (server) ----------------
        int m_opMode;                    // 0 none, 1 steering, 2 holding heading
        Vector3D m_opOmega; int m_opUntil, m_opHoldSince; ITargetSource m_opPrevSource;

        /// The missile flies (true on the server from its own state, on clients from the last status line).
        public bool FlyingAnySide { get { return MissileSession.IsServer ? InFlight : Hud.Flying; } }

        /// Mid-course retarget (launcher app NEW TGT): take the launch ship's current target now, with the
        /// same order as at launch (player lock, turret controller, AI block, turrets).
        public void ServerRetarget()
        {
            if (!InFlight) { Credit.Log(Id + " retarget ignored: not in flight"); return; }
            if (!Config.NewTarget) { Credit.Log(Id + " retarget refused: off on this server"); Notice("NEW TGT is off on this server"); return; }
            if (m_host == null || !EntitySource.Alive(m_host)) { Credit.Log(Id + " retarget refused: the launch ship is gone"); return; }
            var own = Block.CubeGrid; string how;
            var t = HostCapture.Capture(m_host, this, b => b.CubeGrid == own, out how);
            if (!EntitySource.Alive(t)) { Credit.Log(Id + " retarget: the launch ship '" + m_host.DisplayName + "' has no target now; target kept"); return; }
            string no = RefuseTarget(t);
            if (no != null) { Credit.Log(Id + " retarget REFUSED: " + no + "; target kept"); Notice("NEW TGT refused: " + no); return; }
            var cur = TargetEntity;
            if (cur != null && cur.EntityId == t.EntityId) { Credit.Log(Id + " retarget: same target " + t.DisplayName); return; }
            m_source = Track(t); m_opMode = 0; m_minDist = double.MaxValue; m_terminal = false; m_lostSince = -1;
            Credit.Log(Id + " RETARGET (" + how + ") -> " + t.DisplayName + " [" + t.EntityId + "]");
            SetPhase(Phase.Cruise, "retarget");
        }

        public void OperatorCommand(int kind, Vector3D v, long id)
        {
            if (!InFlight || FlightTime < S.ClearDelay) return;            // never steer before the missile is clear of the host
            if (!Config.Tv) return;                                        // server setting
            switch (kind)
            {
                case OperatorClient.Presence: if (m_opMode == 2) m_opHoldSince = m_tick; break;
                case OperatorClient.Steer:
                    if (m_opMode == 0) { m_opPrevSource = m_source; Credit.Log(Id + " operator: steering"); }
                    m_opMode = 1; m_opOmega = v.Length() > 3 ? v / v.Length() * 3 : v; m_opUntil = m_tick + 15; break;
                case OperatorClient.LockEntity:
                    var e = MyAPIGateway.Entities.GetEntityById(id);
                    if (!EntitySource.Alive(e)) { Credit.Log(Id + " operator lock refused: entity " + id + " not valid"); break; }
                    { string no = RefuseTarget(e); if (no != null) { Credit.Log(Id + " operator lock REFUSED: " + no); break; } }
                    m_source = Track(e); m_opMode = 0; m_minDist = double.MaxValue; m_terminal = false;
                    Credit.Log(Id + " operator LOCK " + e.DisplayName + " [" + id + "]"); SetPhase(Phase.Cruise, "operator lock"); break;
                case OperatorClient.LockPoint:
                    m_source = new PointSource(v, "operator point"); m_opMode = 0; m_minDist = double.MaxValue; m_terminal = false;
                    Credit.Log(Id + " operator LOCK point " + v); SetPhase(Phase.Cruise, "operator lock point"); break;
                case OperatorClient.Auto:
                    if (m_opMode != 0) { m_source = m_opPrevSource; m_opMode = 0; m_minDist = double.MaxValue; Credit.Log(Id + " operator: back to autonomous guidance"); SetPhase(Phase.Cruise, "operator auto"); }
                    break;
            }
        }

        /// Impact fuse while steered: a short ray along the velocity, starting outside the missile.
        bool ImpactAhead(Kinematics k, double dt)
        {
            double sp = k.Vel.Length(); if (sp < 1) return false;
            Vector3D dir = k.Vel / sp; double r = Block.CubeGrid.WorldVolume.Radius;
            IHitInfo hit;
            if (!MyAPIGateway.Physics.CastRay(k.Pos + dir * (r + 0.5), k.Pos + dir * (r + S.FuseDist + sp * dt * 3), out hit) || hit == null) return false;
            var e = hit.HitEntity != null ? hit.HitEntity.GetTopMostParent() : null;
            return e != null && e != Block.CubeGrid;
        }

        /// Roll rate that turns the controller's Up toward "away from gravity" around the thrust axis.
        /// In space (no gravity) the roll is held still. Skipped when the block's Up lies along the axis.
        double RollToUp(Vector3D axis)
        {
            Vector3D g = Gravity;
            if (g.LengthSquared() < 0.25) return 0;
            Vector3D cur = Block.WorldMatrix.Up; cur -= axis * Vector3D.Dot(cur, axis);
            Vector3D want = -g; want -= axis * Vector3D.Dot(want, axis);
            if (cur.LengthSquared() < 0.09 || want.LengthSquared() < 1e-4) return 0;
            cur.Normalize(); want.Normalize();
            double ang = Math.Atan2(Vector3D.Dot(axis, Vector3D.Cross(cur, want)), Vector3D.Dot(cur, want));
            return MathHelper.Clamp(ang * 2.0, -1.5, 1.5);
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
            double hd = m_host != null && EntitySource.Alive(m_host) ? DistToEntity(m_host) : double.MaxValue;
            if (hd < S.ArmDist)
            {
                foreach (var w in m_warheads) if (!w.Closed && w.IsArmed) w.IsArmed = false;
                m_armed = false; RefusedDetonations++;
                Credit.Log(Id + " SAFETY: detonation REFUSED (" + why + "): " + hd.ToString("0") + " m from the launch ship, inside the " + S.ArmDist.ToString("0") + " m safe distance; warheads disarmed");
                if (why == "max flight time") End(Phase.Failed, "max flight time near the launch ship, not detonated");
                return;
            }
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
            if (m_rec != null) { RecordSample(); string sum = m_rec.Finish(p + ": " + why); Score(m_rec, why.StartsWith("detonated") || why.StartsWith("training hit")); Publish(m_rec, sum, why); m_rec = null; }
            SetPhase(p, why + (m_dist >= 0 ? ", last distance " + m_dist.ToString("0.0") + " m" : ""));
        }

        /// Reset a finished controller (terminal button), so a reloaded missile can be used again.
        public void Reset()
        {
            if (InFlight) return;
            Phase = Phase.Idle; m_snapshot.Clear(); m_ready = false; m_parent = null; m_nestWarning = ""; m_releasedByParent = false;
            Credit.Log(Id + " reset");
            UpdateStatus(true);
        }
    }
}
