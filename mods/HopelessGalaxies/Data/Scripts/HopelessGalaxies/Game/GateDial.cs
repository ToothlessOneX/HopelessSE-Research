// HOPELESSGATE: THE DIAL BLOCK -- ITS RING, ITS ADDRESS, DIALLING, AND THE OPEN GATE (stages G2 and G3).
//
// A gate is a HopelessGate Dial plus a closed ring of HopelessGate Ring Segments on the same grid
// (Core/GateRing.cs finds the ring). Each dial has a 7-glyph address: its system's six (Core/GateAddress.cs)
// plus a 7th glyph of its own, kept in the block's mod storage so it survives saves. A planet gate's 7th glyph
// is reserved by the plan (Core/GatePlan.cs) and never handed to a built gate.
//
// DIALLING (server): each glyph locks in turn (GateLockSeconds each). A built gate's dial draws GatePowerMW the whole time
// (a planet gate powers itself: see SelfPowered)
// and gives up if the grid cannot supply it. After the last glyph the far system is made real (its planets
// spawned, Spawner.Prepare) BEFORE the gate opens, so the voxel loading happens during the dial and not on
// top of the traveller.
//
// OPEN: BOTH WAYS (owner, 2026-10-22). Each end watches its own front: anything that steps through it inside
// the opening (Core/GateTransit.cs) comes out of the other end's front. A grid goes with its whole physical
// group (connectors, rotors, landing gear -- MyCubeGrid.Teleport moves the group, read from its IL) and with
// any character standing inside it. SIZE DOES NOT MATTER (owner, 2026-10-22): a ship goes the moment any part of
// it touches the open surface, however big, and on a planet it is lifted until it clears the ground. The gate closes
// GateIdleCloseSeconds after the last crossing, after GateMaxOpenSeconds at most, or when power fails.
//
// PLANET GATES (Game/PlanetGates.cs) carry this same logic; their grid's name tells the dial which planned site
// it is, and it takes that site's 7th glyph. Dialling a planet gate that is not up yet spawns its system and
// raises it during the dial.
//
// LOOK AND SOUND: our own textures and sounds (gate/make_assets.py; Data/HopelessGate_TransparentMaterials.sbc and
// HopelessGate_Audio.sbc), timed by Core/GateLook.cs. The blocks still borrow base-game models.
//
// NOT YET: multiplayer clients do not see the dial's state or the open surface (stage G5).
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.EntityComponents;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;
using VRageRender;
using HopelessGalaxies.Core;

namespace HopelessGalaxies
{
    public enum GateState { Idle, Dialling, Open }

    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_TextPanel), false, "HopelessGate_Dial")]
    public class GateDial : MyGameLogicComponent
    {
        public const string Subtype = "HopelessGate_Dial";
        public const string RingSubtype = "HopelessGate_RingSegment";
        /// <summary>Registered in Data/HopelessGate_Storage.sbc; without that the value is not saved.</summary>
        static readonly Guid StoreKey = new Guid("6a7e0001-0c1d-4e5b-8f3a-2d9c1b7e4a10");
        static readonly MyDefinitionId Electricity = MyResourceDistributorComponent.ElectricityId;

        /// <summary>Every working dial in the world, by entity id.</summary>
        public static readonly Dictionary<long, GateDial> All = new Dictionary<long, GateDial>();

        public IMyTextPanel Panel { get; private set; }
        MyResourceSinkComponent m_sink;
        IMyCubeGrid m_grid;
        bool m_live;

        public RingFit Ring { get; private set; }
        public string RingWhy { get; private set; }
        bool m_ringDirty = true;
        public GateFrame Frame;

        public int System = -1, Suffix = -1;
        public bool PlanetGate;          // set by the planet-gate spawner (stage G4); its suffix comes from the plan
        public GateAddress Address
        {
            get
            {
                var net = Gates.Net;
                if (net == null || System < 0 || Suffix < 0 || net.Of(System) == null) return null;
                var a = net.Of(System); var g = new byte[GateAddress.Length + 1];
                for (int i = 0; i < GateAddress.Length; i++) g[i] = (byte)a[i];
                g[GateAddress.Length] = (byte)Suffix;
                return new GateAddress(g);
            }
        }

        public GateState State { get; private set; }
        public GateDial Peer { get; private set; }
        public bool Outgoing { get; private set; }
        public string Status = "idle";
        GateAddress m_dialling; GateDial m_target; int m_targetSite = -1;
        int m_locked, m_tick, m_phaseTick;
        double m_openedAt, m_lastCross;
        readonly Dictionary<long, Vector3D> m_prev = new Dictionary<long, Vector3D>();
        readonly Dictionary<long, int> m_cool = new Dictionary<long, int>();
        readonly List<IMyEntity> m_near = new List<IMyEntity>();
        readonly HashSet<long> m_seen = new HashSet<long>();

        static double Now { get { return MyAPIGateway.Session != null ? MyAPIGateway.Session.ElapsedPlayTime.TotalSeconds : 0.0; } }
        static GalaxyConfig Cfg { get { return Galaxy.Config; } }

        // ------------------------------------------------------------------ life

        public override void Init(MyObjectBuilder_EntityBase objectBuilder)
        {
            Panel = Entity as IMyTextPanel;
            NeedsUpdate |= MyEntityUpdateEnum.BEFORE_NEXT_FRAME;
        }

        public override void UpdateOnceBeforeFrame()
        {
            try
            {
                if (Panel == null || Panel.CubeGrid == null || Panel.CubeGrid.Physics == null) return;   // a projection or a ghost
                m_grid = Panel.CubeGrid;
                m_sink = Entity.Components.Get<MyResourceSinkComponent>();
                if (m_sink != null) { m_sink.SetRequiredInputFuncByType(Electricity, PowerNeeded); m_sink.Update(); }
                m_grid.OnBlockAdded += OnBlockChanged; m_grid.OnBlockRemoved += OnBlockChanged;
                Panel.AppendingCustomInfo += AppendInfo;
                All[Entity.EntityId] = this;
                ReadStore();
                GateControls.Ensure();
                m_live = true;
                NeedsUpdate |= MyEntityUpdateEnum.EACH_FRAME;
            }
            catch (Exception e) { Log.Error("gate: a dial could not start", e); }
        }

        public override void Close()
        {
            try
            {
                if (State != GateState.Idle) Shut("the dial was removed");
                Hum(false);
                All.Remove(Entity.EntityId);
                if (m_grid != null) { m_grid.OnBlockAdded -= OnBlockChanged; m_grid.OnBlockRemoved -= OnBlockChanged; }
                if (Panel != null) Panel.AppendingCustomInfo -= AppendInfo;
            }
            catch (Exception) { }
        }

        void OnBlockChanged(IMySlimBlock b) { m_ringDirty = true; }

        /// <summary>
        /// A PLANET GATE POWERS ITSELF (owner, 2026-10-22: "how am i supposed to power the gate. batteries and reactors
        /// wont stick to it" -- a planet gate's grid is not editable, so nothing can be built on it; he chose "Planet gates
        /// power themselves"). It asks for no power at all, so the game counts its dial as powered (a sink whose required
        /// input is 0 is powered: MyResourceSinkComponent.SetInputFromDistributor, read from the IL), and dialling
        /// from it is free. A gate a player builds still draws GatePowerMW from its own grid.
        /// </summary>
        bool SelfPowered { get { ulong k; return m_grid != null && PlanetGates.TryKey(m_grid, out k); } }
        bool m_selfPoweredSeen;

        float PowerNeeded()
        {
            if (SelfPowered) return 0f;
            var cfg = Cfg;
            return State != GateState.Idle && Outgoing || State == GateState.Dialling ? (cfg != null ? cfg.GatePowerMW : 30f) : 0.0002f;
        }

        bool Powered
        {
            get
            {
                if (m_sink == null || Cfg == null || Cfg.GatePowerMW <= 0 || SelfPowered) return true;
                return Panel.IsWorking && m_sink.IsPoweredByType(Electricity) && m_sink.SuppliedRatioByType(Electricity) > 0.99f;
            }
        }

        // ------------------------------------------------------------------ the 7th glyph, kept in the block

        void ReadStore()
        {
            string v;
            if (Entity.Storage != null && Entity.Storage.TryGetValue(StoreKey, out v) && v != null)
            {
                var p = v.Split(':');
                int s, g;
                if (p.Length >= 2 && int.TryParse(p[0], out s) && int.TryParse(p[1], out g)) { System = s; Suffix = g; }
                if (p.Length >= 3) PlanetGate = p[2] == "planet";
            }
        }

        void WriteStore()
        {
            if (Entity.Storage == null) Entity.Storage = new MyModStorageComponent();
            Entity.Storage[StoreKey] = System + ":" + Suffix + (PlanetGate ? ":planet" : "");
        }

        /// <summary>Server: give this gate its address, keeping the stored one while it is still valid here.</summary>
        void EnsureAddress()
        {
            var net = Gates.Net;
            if (net == null || !Galaxy.IsServer) return;
            int here = Gates.SystemAt(Panel.GetPosition());
            if (here < 0) here = Gates.NearestSystem(Panel.GetPosition());
            if (here < 0) return;
            ulong key;
            if (PlanetGates.TryKey(m_grid, out key) && Gates.Sites != null)
            {
                foreach (var site in Gates.Sites)
                    if (site.Key == key)
                    {
                        if (!PlanetGate || System != site.System || Suffix != site.Suffix) { PlanetGate = true; System = site.System; Suffix = site.Suffix; Log.Info("gate: the planet gate " + Address + " is up"); }
                        return;
                    }
            }
            if (PlanetGate) { PlanetGate = false; System = -1; Suffix = -1; }   // a planet gate whose site is gone becomes a plain gate
            bool keep = System == here && Suffix >= 0 && Gates.SuffixFree(here, Suffix, this);
            if (keep) return;
            int old = System, oldS = Suffix;
            int s = Gates.FreeSuffix(here, this);
            if (s < 0) { Status = "no free glyph left in " + Gates.SystemName(here) + " (30 gates at most per system)"; return; }
            System = here; Suffix = s; WriteStore();
            Log.Info("gate: dial " + Entity.EntityId + " has address " + Address + " in " + Gates.SystemName(here)
                     + (old >= 0 ? " (was system " + old + " glyph " + oldS + ")" : ""));
        }

        // ------------------------------------------------------------------ the ring

        void RefreshRing()
        {
            m_ringDirty = false;
            var blocks = new List<IMySlimBlock>();
            m_grid.GetBlocks(blocks, b => b.BlockDefinition != null && b.BlockDefinition.Id.SubtypeName == RingSubtype && b.IsFullIntegrity);
            var cells = new List<Cell>(blocks.Count);
            foreach (var b in blocks) cells.Add(new Cell(b.Position.X, b.Position.Y, b.Position.Z));
            var me = Panel.Position;
            string why;
            Ring = GateRing.Find(cells, new Cell(me.X, me.Y, me.Z), out why);
            RingWhy = why;
            if (Ring != null) UpdateFrame();
            m_lampCells = Ring != null ? GateRing.LampCells(Ring, 7) : null;
        }

        /// <summary>The ring's frame in the world, from the grid's matrix (the grid may be moving).</summary>
        void UpdateFrame()
        {
            if (Ring == null) return;
            double cx, cy, cz; Ring.Centre(out cx, out cy, out cz);
            float gs = m_grid.GridSize;
            var wm = m_grid.WorldMatrix;
            var centre = Vector3D.Transform(new Vector3D(cx, cy, cz) * gs, wm);
            Vector3D n = Ring.Axis == 0 ? wm.Right : Ring.Axis == 1 ? wm.Up : wm.Backward;
            if (Vector3D.Dot(Panel.GetPosition() - centre, n) < 0) n = -n;       // the front faces the dial
            Vector3D a1 = Ring.Axis == 0 ? wm.Up : Ring.Axis == 1 ? wm.Backward : wm.Right;
            Vector3D a2 = Ring.Axis == 0 ? wm.Backward : Ring.Axis == 1 ? wm.Right : wm.Up;
            float interference;
            var g = MyAPIGateway.Physics.CalculateNaturalGravityAt(centre, out interference);
            Vector3D up = a1;
            if (g.LengthSquared() > 0.01) { var down = Vector3D.Normalize(g); up = Math.Abs(Vector3D.Dot(a1, down)) >= Math.Abs(Vector3D.Dot(a2, down)) ? a1 : a2; if (Vector3D.Dot(up, down) > 0) up = -up; }
            Frame = GateFrame.Make(ToGV(centre), ToGV(n), ToGV(up), Ring.Aperture * gs);
        }

        public static GV ToGV(Vector3D v) { return new GV(v.X, v.Y, v.Z); }
        public static Vector3D ToV(GV v) { return new Vector3D(v.X, v.Y, v.Z); }

        // ------------------------------------------------------------------ requests (server)

        public string RequestDial(string text)
        {
            if (!Galaxy.IsServer) return "Dialling from a multiplayer client comes in a later stage.";
            if (State != GateState.Idle) return "The gate is busy (" + State.ToString().ToLowerInvariant() + ").";
            if (Ring == null) return "No ring: " + (RingWhy ?? "build a closed ring of HopelessGate Ring Segments on this grid") + ".";
            if (Address == null) return "This gate has no address yet; the galaxy is still being built.";
            string why;
            var a = GateAddress.Parse(text, out why);
            if (a == null) return "Not an address: " + why + ".";
            GateDial target; int site;
            why = Gates.Resolve(a, out target, out site);
            if (target == null && site < 0) return why;
            if (target == this) return "That is this gate's own address.";
            if (target != null && target.Ring == null) return "The gate at " + target.Address + " has no complete ring.";
            if (target != null && target.State != GateState.Idle) return "The gate at " + target.Address + " is busy.";
            m_dialling = a; m_target = target; m_targetSite = target == null ? site : -1; m_locked = 0; m_phaseTick = 0; Outgoing = true;
            if (m_targetSite >= 0) PlanetGates.Hurry(Gates.Sites[m_targetSite].Key);
            SetState(GateState.Dialling);
            Status = "dialling " + a;
            Log.Info("gate: " + Address + " dialling " + a + " -> " + (target != null ? target.Address.ToString() : Gates.Sites[site].Address + " (to be raised on " + Gates.BodyName(Gates.Sites[site].Body) + ")"));
            return "Dialling " + a + ".";
        }

        public string RequestClose()
        {
            if (!Galaxy.IsServer) return "Closing from a multiplayer client comes in a later stage.";
            if (State == GateState.Idle) return "The gate is not open.";
            Shut("closed by hand");
            return "Closed.";
        }

        void SetState(GateState s)
        {
            State = s;
            if (m_sink != null) m_sink.Update();
            Panel.RefreshCustomInfo();
        }

        void Shut(string why)
        {
            var p = Peer;
            Peer = null; m_target = null; m_targetSite = -1; m_dialling = null; m_prev.Clear(); m_cool.Clear(); m_wildUntil = -1;
            bool wasOpen = State == GateState.Open;
            SetState(GateState.Idle); Outgoing = false; Status = "idle (" + why + ")";
            if (wasOpen) OnClosed();
            if (p != null && p.Peer == this) { p.Peer = null; p.m_prev.Clear(); p.m_cool.Clear(); p.SetState(GateState.Idle); p.Outgoing = false; p.Status = "idle (" + why + ")"; if (wasOpen) p.OnClosed(); }
            Log.Info("gate: " + Address + " closed: " + why);
        }

        // ------------------------------------------------------------------ every frame

        public override void UpdateAfterSimulation()
        {
            if (!m_live) return;
            try
            {
                m_tick++;
                // the grid's name (which makes it a planet gate) is set just after the grid is made: once it is there,
                // ask the game to re-read the power this dial needs (none), so its screen lights without a power source
                if (!m_selfPoweredSeen && m_tick % 30 == 0 && SelfPowered) { m_selfPoweredSeen = true; if (m_sink != null) m_sink.Update(); Panel.RefreshCustomInfo(); }
                if (m_ringDirty || m_tick % 300 == 0) RefreshRing();
                if (Galaxy.IsServer)
                {
                    if (m_tick % 120 == 0 || (Address == null && m_tick % 30 == 0)) EnsureAddress();
                    if (State == GateState.Dialling) TickDial();
                    else if (State == GateState.Open) TickOpen();
                }
                if (Drawing && Ring != null) DrawSurface();
                else if (Ring != null && Visual) DrawLamps(0);
                if (m_tick % 15 == 0) GateScreen.Draw(this);
            }
            catch (Exception e)
            {
                Log.Error("gate: dial " + Entity.EntityId + " update threw; the gate is shut", e);
                try { if (State != GateState.Idle) Shut("an error"); } catch (Exception) { }
            }
        }

        public int Locked { get { return m_locked; } }
        public GateAddress Dialling { get { return m_dialling; } }

        void TickDial()
        {
            m_phaseTick++;
            var cfg = Cfg;
            if (m_target == null && m_targetSite >= 0)
            {
                // the far gate is still to be raised: its planets first, then the gate itself
                var sites = Gates.Sites;
                if (sites == null || m_targetSite >= sites.Count) { Shut("the galaxy changed while dialling"); return; }
                var site = sites[m_targetSite];
                string bad = PlanetGates.Failed(site.Key);
                if (bad != null) { Shut("the far gate could not stand: " + bad); return; }
                var d = Gates.DialFor(site);
                if (d != null && d.Ring != null) m_target = d;
                else if (!Spawner.Prepare(site.System)) Status = "the far side is forming (planets spawning)";
                else Status = "raising the far gate on " + Gates.BodyName(site.Body);
            }
            if (m_target == null && m_targetSite >= 0)
            {
                if (m_phaseTick > 30 && !Powered) { Shut("not enough power: the dial needs " + (cfg != null ? cfg.GatePowerMW : 30f).ToString("0.#") + " MW"); return; }
                if (m_phaseTick > 60 * 600) { Shut("the far gate did not come up within 10 minutes"); return; }
                int per0 = (int)Math.Round((cfg != null ? cfg.GateLockSeconds : 1.0) * 60.0);
                if (m_locked < m_dialling.Count && m_phaseTick % per0 == 0) { m_locked++; Sound("HopelessGate_Lock"); }
                return;
            }
            if (m_target == null || !All.ContainsKey(m_target.Entity.EntityId) || m_target.State != GateState.Idle) { Shut("the far gate went away"); return; }
            if (m_phaseTick > 30 && !Powered) { Shut("not enough power: the dial needs " + (cfg != null ? cfg.GatePowerMW : 30f).ToString("0.#") + " MW"); return; }
            if (Ring == null) { Shut("the ring broke"); return; }
            int per = (int)Math.Round((cfg != null ? cfg.GateLockSeconds : 1.0) * 60.0);
            if (m_locked < m_dialling.Count)
            {
                if (m_phaseTick % per == 0) { m_locked++; Status = "locking " + m_locked + " of " + m_dialling.Count; Sound("HopelessGate_Lock"); }
                return;
            }
            if (!Spawner.Prepare(m_target.System)) { Status = "the far side is forming (planets spawning)"; return; }
            // open both ends
            Peer = m_target; m_target.Peer = this; m_target.Outgoing = false;
            m_openedAt = m_lastCross = Now; m_target.m_openedAt = m_target.m_lastCross = m_openedAt;
            m_target.UpdateFrame(); UpdateFrame();
            SetState(GateState.Open); m_target.SetState(GateState.Open); OnOpened(); m_target.OnOpened();
            Status = "open to " + Peer.Address; m_target.Status = "open from " + Address;
            Log.Info("gate: " + Address + " OPEN to " + Peer.Address);
        }

        double m_wildUntil = -1;

        /// <summary>
        /// Server: open this gate with NO far end for `seconds` -- traffic from another mod (Game/GateApi.cs) uses it
        /// for ships arriving or leaving "from elsewhere". Nothing is moved through a one-ended gate; whoever opened
        /// it deals with what flies in. Refused while the gate is busy.
        /// </summary>
        public string OpenAlone(double seconds)
        {
            if (!Galaxy.IsServer) return "only the server can open a gate";
            if (Ring == null) return "the gate has no complete ring";
            if (State != GateState.Idle) return "the gate is busy";
            m_wildUntil = Now + Math.Max(1.0, Math.Min(120.0, seconds));
            m_openedAt = m_lastCross = Now; Outgoing = false;
            UpdateFrame();
            SetState(GateState.Open); OnOpened();
            Status = "open (traffic)";
            return null;
        }

        /// <summary>Show a crossing at this gate (used when another mod moves a ship out of it).</summary>
        public void ShowCrossing() { m_lastCross = Now; OnCrossed(); }

        void TickOpen()
        {
            var cfg = Cfg;
            if (m_wildUntil >= 0)
            {
                if (Now >= m_wildUntil || Ring == null) { m_wildUntil = -1; Shut(Ring == null ? "a ring broke" : "traffic passed"); }
                else UpdateFrame();
                return;
            }
            if (Peer == null || Peer.Peer != this || !All.ContainsKey(Peer.Entity.EntityId)) { Shut("the far gate went away"); return; }
            if (Ring == null || Peer.Ring == null) { Shut("a ring broke"); return; }
            double now = Now;
            if (Outgoing)
            {
                if (now - m_lastCross > (cfg != null ? cfg.GateIdleCloseSeconds : 20.0)) { Shut("nothing crossed for " + (cfg != null ? cfg.GateIdleCloseSeconds : 20.0).ToString("0") + " s"); return; }
                if (now - m_openedAt > (cfg != null ? cfg.GateMaxOpenSeconds : 120.0)) { Shut("open for the longest allowed"); return; }
                if (!Powered) { Shut("lost power"); return; }
            }
            UpdateFrame();
            Watch(now);
        }

        /// <summary>Everything near the front: did it step through the opening this frame?</summary>
        void Watch(double now)
        {
            var sphere = new BoundingSphereD(ToV(Frame.C), Frame.Aperture + 600.0);     // a big ship touches while its centre is far off
            m_near.Clear(); m_seen.Clear();
            m_near.AddRange(MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere));
            foreach (var e in m_near)
            {
                if (e == null || e.MarkedForClose) continue;
                var grid = e as IMyCubeGrid; var ch = e as IMyCharacter;
                Vector3D pos;
                if (grid != null)
                {
                    if (grid.Physics == null || grid.IsStatic || grid.IsSameConstructAs(m_grid) || grid.GetGridGroup(GridLinkTypeEnum.Physical) == m_grid.GetGridGroup(GridLinkTypeEnum.Physical)) continue;
                    pos = grid.Physics.CenterOfMassWorld;
                }
                else if (ch != null) { if (ch.IsDead || ch.Physics == null) continue; pos = ch.WorldAABB.Center; }
                else continue;
                long id = e.EntityId; m_seen.Add(id);
                int cool; if (m_cool.TryGetValue(id, out cool) && cool > m_tick) { m_prev[id] = pos; continue; }
                Vector3D prev;
                bool had = m_prev.TryGetValue(id, out prev);
                m_prev[id] = pos;
                if (!had) continue;
                if (grid != null)
                {
                    // SIZE DOES NOT MATTER: the whole group goes the moment any of its boxes touches the open surface,
                    // coming from the front (its centre still in front and closing on the plane)
                    if (!(Frame.Front(ToGV(pos)) > 0 && Frame.Front(ToGV(pos)) < Frame.Front(ToGV(prev)))) continue;
                    if (!GroupTouches(grid)) continue;
                    SendGrid(grid, pos, now);
                }
                else
                {
                    // a character goes when any part of it touches the surface, coming from the front (its centre is a
                    // metre up, which on a planet gate's pad is outside the clear circle, so the step test alone misses it)
                    bool moving = Frame.Front(ToGV(pos)) > 0 && Frame.Front(ToGV(pos)) < Frame.Front(ToGV(prev));
                    var bb = ch.WorldAABB; var cs = new GV[8]; int ci = 0;
                    foreach (var c in bb.GetCorners()) cs[ci++] = ToGV(c);
                    if ((moving && GateTransit.Touches(Frame, cs)) || GateTransit.Crossed(Frame, ToGV(prev), ToGV(pos))) SendCharacter(ch, pos, now);
                }
            }
            if (m_tick % 60 == 0)
            {
                var gone = new List<long>();
                foreach (var k in m_prev.Keys) if (!m_seen.Contains(k)) gone.Add(k);
                foreach (var k in gone) { m_prev.Remove(k); m_cool.Remove(k); }
            }
        }

        static GV[] Box(IMyCubeGrid g)
        {
            var wm = g.WorldMatrix; var outA = new GV[8]; int i = 0;
            foreach (var c in g.LocalAABB.GetCorners()) outA[i++] = ToGV(Vector3D.Transform((Vector3D)c, wm));
            return outA;
        }

        bool GroupTouches(IMyCubeGrid grid)
        {
            foreach (var g in grid.GetGridGroup(GridLinkTypeEnum.Physical).GetGrids(new List<IMyCubeGrid>()))
                if (GateTransit.Touches(Frame, Box(g))) return true;
            return false;
        }

        void SendGrid(IMyCubeGrid grid, Vector3D refPos, double now)
        {
            var group = grid.GetGridGroup(GridLinkTypeEnum.Physical).GetGrids(new List<IMyCubeGrid>());
            var corners = new List<GV>();
            foreach (var g in group) corners.AddRange(Box(g));
            var far = Peer.Frame;
            double refFront = Frame.Front(ToGV(refPos)), ahead = 0;
            foreach (var c in corners) ahead = Math.Max(ahead, Frame.Front(c) - refFront);
            double outDist = 8.0 + ahead;
            var refOut = ToV(GateTransit.Point(Frame, far, ToGV(refPos), outDist));
            // on a planet, lift the whole ship until its lowest corner is clear of the ground (a 300 m ship coming out of
            // a 30 m gate would otherwise stand half in the hill)
            var planet = MyGamePruningStructure.GetClosestPlanet(refOut);
            if (planet != null)
            {
                var pc = planet.PositionComp.GetPosition();
                var ph = new double[corners.Count]; var gh = new double[corners.Count];
                for (int i = 0; i < corners.Count; i++)
                {
                    var c = refOut + ToV(GateTransit.Direction(Frame, far, corners[i] - ToGV(refPos)));
                    ph[i] = (c - pc).Length();
                    var probe = c; var ground = planet.GetClosestSurfacePointGlobal(ref probe);
                    gh[i] = (ground - pc).Length();
                }
                double lift = GateTransit.Lift(ph, gh, 5.0);
                if (lift > 0) refOut += Vector3D.Normalize(refOut - pc) * lift;
            }
            // the far side must be clear
            double radius = 0; foreach (var c in corners) radius = Math.Max(radius, (ToV(c) - refPos).Length());
            var free = MyAPIGateway.Entities.FindFreePlace(refOut, (float)Math.Max(2.5, radius), 20, 5, 1f);
            if (free == null || (free.Value - refOut).Length() > Math.Max(300.0, radius * 3))
            {
                foreach (var g in group) if (g.Physics != null) { var v = g.Physics.LinearVelocity; var f = ToV(Frame.F); g.Physics.LinearVelocity = v - 2.0 * Vector3D.Dot(v, f) * f; }
                Tell(group, "The far side of the gate is blocked.");
                m_cool[grid.EntityId] = m_tick + 60;
                return;
            }
            refOut = free.Value;
            // characters standing inside the ship go with it
            var riders = new List<IMyCharacter>();
            var all = new List<IMyEntity>();
            var big = new BoundingSphereD(refPos, radius + 5);
            all.AddRange(MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref big));
            foreach (var e in all)
            {
                var ch = e as IMyCharacter; if (ch == null || ch.IsDead) continue;
                foreach (var g in group) if (g.WorldAABB.Contains(ch.WorldAABB.Center) != ContainmentType.Disjoint) { riders.Add(ch); break; }
            }
            // velocities first: Teleport keeps them in WORLD axes, and they must turn with the gate
            var lin = new Dictionary<long, Vector3D>(); var ang = new Dictionary<long, Vector3D>();
            foreach (var g in group) if (g.Physics != null) { lin[g.EntityId] = g.Physics.LinearVelocity; ang[g.EntityId] = g.Physics.AngularVelocity; }
            var wmG = grid.WorldMatrix;
            var m = MapMatrix(wmG, refPos, refOut, far);
            var riderTo = new List<MatrixD>();
            foreach (var r in riders) riderTo.Add(MapMatrix(r.WorldMatrix, refPos, refOut, far));
            grid.Teleport(m);
            foreach (var g in group)
                if (g.Physics != null)
                {
                    Vector3D v;
                    if (lin.TryGetValue(g.EntityId, out v)) g.Physics.LinearVelocity = ToV(GateTransit.Direction(Frame, far, ToGV(v)));
                    if (ang.TryGetValue(g.EntityId, out v)) g.Physics.AngularVelocity = ToV(GateTransit.Direction(Frame, far, ToGV(v)));
                }
            for (int i = 0; i < riders.Count; i++) MoveCharacter(riders[i], riderTo[i], riders[i].Physics != null ? (Vector3D)riders[i].Physics.LinearVelocity : Vector3D.Zero, far);
            foreach (var g in group) Arrived(g.EntityId, ToV(far.C) + ToV(far.F) * outDist, now);
            Log.Info("gate: " + group.Count + " grid(s) '" + grid.CustomName + "' crossed " + Address + " -> " + Peer.Address + (riders.Count > 0 ? " with " + riders.Count + " aboard" : ""));
        }

        void SendCharacter(IMyCharacter ch, Vector3D pos, double now)
        {
            if (ch.Parent != null) return;                       // seated: it goes with its grid
            var far = Peer.Frame;
            var outPos = ToV(GateTransit.Point(Frame, far, ToGV(pos), 3.0));
            var m = MapMatrix(ch.WorldMatrix, pos, outPos, far);
            MoveCharacter(ch, m, ch.Physics != null ? (Vector3D)ch.Physics.LinearVelocity : Vector3D.Zero, far);
            Arrived(ch.EntityId, outPos, now);
            Log.Info("gate: a character crossed " + Address + " -> " + Peer.Address);
        }

        void MoveCharacter(IMyCharacter ch, MatrixD to, Vector3D vel, GateFrame far)
        {
            ch.Teleport(to);
            var player = MyAPIGateway.Players.GetPlayerControllingEntity(ch);
            if (player != null && MyAPIGateway.Multiplayer != null && MyAPIGateway.Multiplayer.MultiplayerActive && player != MyAPIGateway.Session.Player)
                MyVisualScriptLogicProvider.SetPlayersPosition(player.IdentityId, to.Translation);
            if (ch.Physics != null) ch.Physics.LinearVelocity = ToV(GateTransit.Direction(Frame, far, ToGV(vel)));
        }

        /// <summary>A world matrix carried through: its reference point goes to refOut, its axes turn with the gate.</summary>
        MatrixD MapMatrix(MatrixD w, Vector3D refPos, Vector3D refOut, GateFrame far)
        {
            var pos = refOut + ToV(GateTransit.Direction(Frame, far, ToGV(w.Translation - refPos)));
            var fwd = ToV(GateTransit.Direction(Frame, far, ToGV(w.Forward)));
            var up = ToV(GateTransit.Direction(Frame, far, ToGV(w.Up)));
            return MatrixD.CreateWorld(pos, fwd, up);
        }

        void Arrived(long id, Vector3D at, double now)
        {
            m_lastCross = now; Peer.m_lastCross = now; OnCrossed(); Peer.OnCrossed();
            Peer.m_prev[id] = at; Peer.m_cool[id] = Peer.m_tick + 90;     // never straight back through
            m_prev.Remove(id); m_cool[id] = m_tick + 90;
        }

        static void Tell(List<IMyCubeGrid> group, string text)
        {
            foreach (var g in group)
            {
                var p = MyAPIGateway.Players.GetPlayerControllingEntity(g);
                if (p != null) MyVisualScriptLogicProvider.ShowNotification(text, 4000, "Red", p.IdentityId);
            }
            Log.Info("gate: " + text);
        }

        // ------------------------------------------------------------------ the look and the sound (our own; Core/GateLook.cs)

        static readonly MyStringId[] Mat = { MyStringId.GetOrCompute("HopelessGate_Surface"), MyStringId.GetOrCompute("HopelessGate_Ripple"),
                                             MyStringId.GetOrCompute("HopelessGate_Form0"), MyStringId.GetOrCompute("HopelessGate_Form1"), MyStringId.GetOrCompute("HopelessGate_Form2"),
                                             MyStringId.GetOrCompute("HopelessGate_Form3"), MyStringId.GetOrCompute("HopelessGate_Form4") };
        static readonly MyStringId Lamp = MyStringId.GetOrCompute("HopelessGate_Glow");
        double m_openedAtV = -1, m_closedAtV = -1, m_crossAtV = -1;
        MyEntity3DSoundEmitter m_fx, m_hum;

        bool Visual { get { return MyAPIGateway.Utilities != null && !MyAPIGateway.Utilities.IsDedicated; } }

        void Sound(string id)
        {
            if (!Visual) return;
            try { if (m_fx == null) m_fx = new MyEntity3DSoundEmitter((VRage.Game.Entity.MyEntity)Entity); m_fx.PlaySound(new MySoundPair(id)); }
            catch (Exception e) { Log.Error("gate: sound " + id + " failed", e); }
        }

        void Hum(bool on)
        {
            if (!Visual) return;
            try
            {
                if (on) { if (m_hum == null) m_hum = new MyEntity3DSoundEmitter((VRage.Game.Entity.MyEntity)Entity); m_hum.PlaySound(new MySoundPair("HopelessGate_Hum")); }
                else if (m_hum != null) m_hum.StopSound(true);
            }
            catch (Exception e) { Log.Error("gate: hum failed", e); }
        }

        /// <summary>Both ends: the moment this gate opened, closed or was crossed -- for the look and the sound.</summary>
        void OnOpened() { m_openedAtV = Now; m_closedAtV = -1; m_crossAtV = -1; Sound("HopelessGate_Open"); Hum(true); }
        void OnClosed() { if (m_openedAtV >= 0) m_closedAtV = Now; Hum(false); Sound("HopelessGate_Close"); }
        void OnCrossed() { m_crossAtV = Now; Sound("HopelessGate_Cross"); }

        bool Drawing { get { return State != GateState.Idle || (m_closedAtV >= 0 && Now - m_closedAtV < GateLook.CloseS); } }

        void DrawSurface()
        {
            if (!Visual) return;
            var c = ToV(Frame.C); var r = ToV(Frame.R); var u = ToV(Frame.U); var f = ToV(Frame.F);
            float a = (float)Frame.Aperture;
            double t = Now;
            var layers = GateLook.Layers(State == GateState.Open || m_closedAtV >= 0 ? t - m_openedAtV : -1,
                                         m_closedAtV >= 0 ? t - m_closedAtV : -1, m_crossAtV >= 0 ? t - m_crossAtV : -1, t);
            int n = 0;
            foreach (var L in layers)
            {
                double cs = Math.Cos(L.Turn), sn = Math.Sin(L.Turn);
                var rr = r * cs + u * sn; var uu = u * cs - r * sn;
                var col = new Vector4((float)L.Alpha);                       // premultiplied: colour and alpha scale together
                // drawn on both faces, a hair apart, so the surface is seen from behind as well
                foreach (double side in new[] { 1.0, -1.0 })
                    MyTransparentGeometry.AddBillboardOriented(Mat[L.Material], col, c + f * (side * (0.05 + 0.02 * n)), side > 0 ? rr : -rr, uu, (float)(a * L.Scale),
                                                               L.Material == 1 ? MyBillboard.BlendTypeEnum.AdditiveBottom : MyBillboard.BlendTypeEnum.Standard);
                n++;
            }
            // seven lamp slots set into the ring's own segments (Core/GateRing.LampCells); lit as glyphs lock
            int lit = State == GateState.Open ? 7 : (State == GateState.Dialling && Outgoing ? m_locked : State == GateState.Dialling ? 7 : 0);
            DrawLamps(lit);
        }

        List<Cell> m_lampCells;

        void DrawLamps(int lit)
        {
            if (Ring == null || m_lampCells == null || m_grid == null) return;
            var c = ToV(Frame.C); var f = ToV(Frame.F);
            float gs = m_grid.GridSize;
            var wm = m_grid.WorldMatrix;
            for (int k = 0; k < m_lampCells.Count; k++)
            {
                var cell = m_lampCells[k];
                var at = Vector3D.Transform(new Vector3D(cell.X, cell.Y, cell.Z) * gs, wm);
                var radial = at - c; radial -= Vector3D.Dot(radial, f) * f;
                if (radial.LengthSquared() < 1e-6) continue;
                radial.Normalize();
                var tangent = Vector3D.Cross(f, radial);
                var col = k < lit ? new Vector4(1f, 1f, 1f, 1f) : new Vector4(0.14f, 0.12f, 0.10f, 0.6f);   // the texture carries its own colours
                foreach (double side in new[] { 1.0, -1.0 })
                    MyTransparentGeometry.AddBillboardOriented(Lamp, col, at + f * (side * (gs * 0.5 + 0.04)), side > 0 ? tangent : -tangent, radial, gs * 0.46f, MyBillboard.BlendTypeEnum.AdditiveBottom);
            }
        }

        // ------------------------------------------------------------------ terminal text

        void AppendInfo(IMyTerminalBlock b, StringBuilder sb)
        {
            sb.Append("HopelessGate\n");
            var a = Address;
            sb.Append("This gate: ").Append(a != null ? a.ToString() : "(no address yet)");
            if (System >= 0) sb.Append(" in ").Append(Gates.SystemName(System));
            sb.Append('\n');
            sb.Append("Ring: ").Append(Ring != null ? ((Ring.Aperture * m_grid.GridSize * 2).ToString("0") + " m opening, " + Ring.Segments + " segments") : (RingWhy ?? "none")).Append('\n');
            sb.Append("State: ").Append(Status).Append('\n');
            var cfg = Cfg;
            if (SelfPowered) sb.Append("Power: none needed -- a planet gate powers itself\n");
            else sb.Append("Power: ").Append((cfg != null ? cfg.GatePowerMW : 30f).ToString("0.#")).Append(" MW while dialling and open\n");
        }
    }
}
