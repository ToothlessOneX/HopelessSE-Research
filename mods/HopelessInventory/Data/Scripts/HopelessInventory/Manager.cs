// Hopeless Inventory -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// THE MANAGER BLOCK. One manager per construct does the work (the working one with the lowest entity id);
// the others show STANDBY. Every 100 frames it scans the construct; the server then runs one stage:
//   0 reactor fuel, ice, ammo; 1 sorting, gravel, docked-ship unload; 2 refineries, bottles;
//   3 assembler quotas (+ projector build lists), docked-ship restock, disassembly (each stage every 400 frames, about 6.7 s).
// Every move uses the game's own conveyor check (TransferItemTo checkConnection = true, measured in
// MyInventory.TransferItemsFrom: it calls CanTransferTo), so nothing moves where a conveyor could not take it.
// Screens are drawn on every machine from its own scan. Probes: the block's detail panel, the screen footer,
// and log lines "[HopelessInventory] ...".
using System;
using System.Collections.Generic;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using VRage;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRageMath;
using IngameInv = VRage.Game.ModAPI.Ingame.IMyInventory;

namespace HopelessInventory
{
    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_UpgradeModule), false, "HopelessInventoryManager_Large", "HopelessInventoryManager_Small")]
    public class InventoryManager : MyGameLogicComponent
    {
        public IMyTerminalBlock Block;
        public Config Cfg = new Config();
        public readonly View V = new View();
        int m_cycle; bool m_ready; int m_errors; string m_lastErr = "";
        public bool Active;
        // touch (client) and the server's ledger page (multiplayer clients)
        public readonly TouchLatch Latch = new TouchLatch(); public readonly TouchUi Ui = new TouchUi();
        readonly List<TouchCmd> m_cmds = new List<TouchCmd>();
        string m_remoteLedger; long m_remoteAt; public static int LedgerPackets;
        public void RemoteLedger(string wire) { m_remoteLedger = wire; m_remoteAt = DateTime.UtcNow.Ticks; LedgerPackets++; }
        public Ledger L = new Ledger();
        public int LedgerBad; public string LedgerFile { get { return "ledger_" + Block.EntityId + ".txt"; } }
        /// The game clock in seconds: GameDateTime = start date + ElapsedGameTime, which the world save keeps (measured).
        public static double Now { get { return MyAPIGateway.Session.GameDateTime.Ticks / 1e7; } }
        public static int TotalMoves, TotalOrders, TotalBlocked, Reorders, ReorderFails;

        // the scan, rebuilt every cycle
        enum Kind { Cargo, Source, Refinery, Reactor, Generator, Tank, Weapon, Eject, ShipCargo, ShipSource, Disasm, Locker, Character, Pickup }
        class Inv { public IMyInventory I; public IMyTerminalBlock B; public Kind K; public Box Box; public Ship S; }
        /// A ship docked to the base by connector (not part of the base's own grids).
        class Ship { public long Key; public string Name = "", Dock = ""; public string LoadText; public bool NoUnload; public readonly List<Sandbox.ModAPI.Ingame.IMyProjector> Proj = new List<Sandbox.ModAPI.Ingame.IMyProjector>(); public readonly Dictionary<string, double> Have = new Dictionary<string, double>(); public int Boxes; }
        readonly List<Ship> m_ships = new List<Ship>();
        readonly Dictionary<long, string> m_shipNote = new Dictionary<long, string>();   // server: last unload / restock result per ship
        readonly List<IMyShipConnector> m_conns = new List<IMyShipConnector>();
        readonly List<IMyAssembler> m_dis = new List<IMyAssembler>();
        readonly Dictionary<string, double> m_disq = new Dictionary<string, double>();    // items in disassembly queues
        readonly List<Sandbox.ModAPI.Ingame.IMyProjector> m_proj = new List<Sandbox.ModAPI.Ingame.IMyProjector>();
        Dictionary<string, double> m_build = new Dictionary<string, double>();             // components the projectors still need
        int m_buildBlocks, m_buildProj; List<KeyValuePair<string, double>> m_keep = new List<KeyValuePair<string, double>>();
        string m_disNote = ""; public static int TotalUnloads, TotalLoads, TotalDisassembled;
        static readonly List<IMyCubeGrid> s_base = new List<IMyCubeGrid>(), s_ship = new List<IMyCubeGrid>();
        // v0.6
        readonly List<IMyBatteryBlock> m_bat = new List<IMyBatteryBlock>();
        readonly List<IMyGasTank> m_gasTanks = new List<IMyGasTank>();
        readonly List<IMyProductionBlock> m_prod = new List<IMyProductionBlock>();
        readonly Dictionary<string, double> m_obs = new Dictionary<string, double>();
        readonly List<long> m_paused = new List<long>(); bool m_pauseLoaded; string m_powerNote = "";
        public readonly List<IMyTerminalBlock> Disconnected = new List<IMyTerminalBlock>(); int m_networkBlocks, m_networks;
        Bill m_bill; public static int LockerGives, Balances, PowerPauses;
        // v0.7
        readonly List<IMyGasGenerator> m_gens = new List<IMyGasGenerator>();
        public readonly List<IMyRadioAntenna> m_ants = new List<IMyRadioAntenna>();
        public readonly List<IMyLaserAntenna> m_lasers = new List<IMyLaserAntenna>();
        readonly List<IMyTerminalBlock> m_life = new List<IMyTerminalBlock>();
        readonly OffList m_iceOff = new OffList("icesaver"); string m_iceNote = "";
        readonly Dictionary<long, Throughput> m_tp = new Dictionary<long, Throughput>();
        readonly List<KeyValuePair<VRage.Game.Entity.MyInventoryBase, Action<VRage.Game.Entity.MyPhysicalInventoryItem, MyFixedPoint>>> m_subs = new List<KeyValuePair<VRage.Game.Entity.MyInventoryBase, Action<VRage.Game.Entity.MyPhysicalInventoryItem, MyFixedPoint>>>();
        readonly HashSet<string> m_hudShown = new HashSet<string>(); long m_reportSlot = -1;
        public string QuotaPick, NewQuota;               // terminal: the selected quota row, the add-quota text
        public static int Requests, IceSaves, Trashed, HudShown, Reports;
        public string PowerFile { get { return "power_" + Block.EntityId + ".txt"; } }
        readonly List<Inv> m_inv = new List<Inv>();
        readonly List<IMyAssembler> m_asm = new List<IMyAssembler>();
        readonly List<IMyRefinery> m_ref = new List<IMyRefinery>();
        readonly List<IMyReactor> m_rea = new List<IMyReactor>();
        readonly List<IMyTerminalBlock> m_screens = new List<IMyTerminalBlock>();
        readonly List<Sandbox.ModAPI.Ingame.IMyLightingBlock> m_alertLights = new List<Sandbox.ModAPI.Ingame.IMyLightingBlock>();
        readonly List<SpaceEngineers.Game.ModAPI.Ingame.IMySoundBlock> m_alertSounds = new List<SpaceEngineers.Game.ModAPI.Ingame.IMySoundBlock>();
        readonly List<string> m_needs = new List<string>();
        string m_alertKey = ""; public static int AlertsRaised;
        readonly Dictionary<string, double> m_stock = new Dictionary<string, double>();
        readonly Dictionary<string, double> m_queued = new Dictionary<string, double>();
        public readonly List<IMyCubeGrid> Grids = new List<IMyCubeGrid>();
        static readonly List<IMySlimBlock> s_slims = new List<IMySlimBlock>();
        static readonly List<VRage.Game.ModAPI.Ingame.MyInventoryItem> s_items = new List<VRage.Game.ModAPI.Ingame.MyInventoryItem>();
        /// The items of inv into s_items (non-allocating); keys in the same order as the game's item index.
        static List<VRage.Game.ModAPI.Ingame.MyInventoryItem> ItemsOf(IMyInventory inv) { s_items.Clear(); ((IngameInv)inv).GetItems(s_items, null); return s_items; }
        static string KeyOf(VRage.Game.ModAPI.Ingame.MyInventoryItem it) { return Items.Key(it.Type.TypeId, it.Type.SubtypeId); }

        public override void Init(MyObjectBuilder_EntityBase ob)
        {
            NeedsUpdate |= MyEntityUpdateEnum.BEFORE_NEXT_FRAME;
        }

        public override void UpdateOnceBeforeFrame()
        {
            Block = Entity as IMyTerminalBlock;
            if (Block == null || Block.CubeGrid == null || Block.CubeGrid.Physics == null) return;   // projection
            Session.Register(this);
            Terminal.Create();
            if (Session.IsServer) LoadLedger();
            Block.AppendingCustomInfo += Info;
            m_ready = true;
            NeedsUpdate |= MyEntityUpdateEnum.EACH_100TH_FRAME;
            Credit.Log("manager " + Id + " on '" + Block.CubeGrid.DisplayName + "' ready (" + (Session.IsServer ? "server" : "client") + ")");
        }

        public override void Close()
        {
            Session.Unregister(this);
            foreach (var kv in m_subs) try { kv.Key.ContentsAdded -= kv.Value; } catch { }
            m_subs.Clear();
            if (Block != null) Block.AppendingCustomInfo -= Info;
        }

        void LoadLedger()
        {
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInWorldStorage(LedgerFile, typeof(InventoryManager))) { Credit.Log("manager " + Id + ": new ledger"); return; }
                using (var r = MyAPIGateway.Utilities.ReadFileInWorldStorage(LedgerFile, typeof(InventoryManager))) L = Ledger.Load(r.ReadToEnd(), out LedgerBad);
                Credit.Log("manager " + Id + ": ledger loaded, " + L.Events.Count + " events, " + L.In.Count + "/" + L.Out.Count + " item totals" + (LedgerBad > 0 ? ", " + LedgerBad + " bad line(s) skipped" : ""));
            }
            catch (Exception e) { Credit.Log("manager " + Id + ": ledger load failed: " + e.Message); }
        }

        public void SaveLedger()
        {
            if (!Session.IsServer || Block == null) return;
            try
            {
                string t = L.Save();
                using (var w = MyAPIGateway.Utilities.WriteFileInWorldStorage(LedgerFile, typeof(InventoryManager))) w.Write(t);
                Credit.Log("manager " + Id + ": ledger saved, " + L.Events.Count + " events, " + t.Length + " chars");
            }
            catch (Exception e) { Credit.Log("manager " + Id + ": ledger save failed: " + e.Message); }
        }

        public string Id { get { return Block != null ? Block.CustomName + " [" + Block.EntityId + "]" : "?"; } }

        public override void UpdateBeforeSimulation100()
        {
            if (!m_ready) return;
            try { Cycle(); }
            catch (Exception e)
            {
                m_errors++; m_lastErr = e.Message;
                if (m_errors < 5 || m_errors % 60 == 0) Credit.Log("manager " + Id + " error " + m_errors + ": " + e);
            }
        }

        void Cycle()
        {
            m_cycle++;
            bool found;
            Cfg = Config.Parse(Block.CustomData, out found);
            if (!found && Session.IsServer)
            {
                string old = (Block.CustomData ?? "").Trim();
                Block.CustomData = (old.Length > 0 ? old + "\n\n" : "") + Config.Defaults().Write();
                Credit.Log("manager " + Id + ": wrote the default settings into Custom Data");
                Cfg = Config.Parse(Block.CustomData, out found);
            }
            long t0 = DateTime.UtcNow.Ticks;
            Scan();
            m_obs.Clear(); foreach (var kv in m_stock) m_obs[kv.Key] = kv.Value;
            if (Cfg.Gas) foreach (var t in m_gasTanks) { string k = GasKey(t); if (k == null) continue; double a; m_obs.TryGetValue(k, out a); m_obs[k] = a + t.Capacity * t.FilledRatio; }
            L.Observe(Now, m_obs);
            if (m_cycle % 30 == 2) ConveyorCheck();
            if (m_cycle % 4 == 3 || m_cycle < 3) BuildList();
            m_keep = Plan.UrgentFirst(Cfg.BuildList ? Plan.Merge(Cfg.Quota, m_build) : Cfg.Quota, Cfg.Urgent);
            Active = Session.ActiveFor(this) == this;
            V.Cycle = m_cycle; V.State = !Block.IsWorking ? "OFF" : Active ? "ACTIVE" : "STANDBY";
            V.Note = V.State == "STANDBY" ? "another manager runs this ship" : V.State == "OFF" ? "manager off or not working" : "";
            if (Session.IsServer && Active && Block.IsWorking)
            {
                V.Moves = 0; V.Orders = 0; V.Blocked = 0;
                switch (m_cycle % 4)
                {
                    case 0: PowerGuard(); IceSaver(); if (Cfg.Reactors) Reactors(); if (Cfg.Ice) Ice(); if (Cfg.Ammo) Ammo(); break;
                    case 1: if (Cfg.Sort) Sort(); if (Cfg.Balance) Balance(); if (Cfg.Gravel) Gravel(); if (Cfg.Trash) Trash(); if (Cfg.Unload) Unload(); break;
                    case 2: if (Cfg.Refineries) Refineries(); if (Cfg.Bottles) Bottles(); if (Cfg.Locker) Lockers(); break;
                    case 3: if (Cfg.Quotas) Quotas(); if (Cfg.Restock) Restock(); if (Cfg.Disassemble) Disassemble(); break;
                }
            }
            if (Cfg.Stats) TrackProduction();
            FillView();
            if (Session.IsServer && Active) ApplyAlerts();
            HudAndReport();
            double ms = (DateTime.UtcNow.Ticks - t0) / 10000.0;
            if (m_cycle % 60 == 1) Credit.Log("manager " + Id + " " + V.State + ": " + Grids.Count + " grid(s), " + m_inv.Count + " inventories, " + m_asm.Count + " assemblers, "
                + m_ref.Count + " refineries, " + m_rea.Count + " reactors, " + m_screens.Count + " [Inventory] screens, " + m_ships.Count + " docked ship(s), " + m_proj.Count + " projector(s) (" + m_buildBlocks + " blocks left), " + m_dis.Count + " disassembler(s); cycle " + ms.ToString("0.00") + " ms; totals: moved "
                + TotalMoves + ", queued " + TotalOrders + ", blocked " + TotalBlocked + ", reorders " + Reorders + "/" + ReorderFails + " failed, unloads " + TotalUnloads + ", loads " + TotalLoads + ", disassembled " + TotalDisassembled);
            if (Cfg.Screens && !MyAPIGateway.Utilities.IsDedicated) Screens.Draw(this, m_screens, (m_cycle / 5) % Layout.Pages, Cfg.Touch ? Ui : null);
            Block.RefreshCustomInfo();
        }

        // ------------------------------------------------------------ touch (client)
        /// The aim ray against our laptop's screen quad. x, y in surface pixels.
        public bool TryAim(Vector3D from, Vector3D dir, double extra, out float x, out float y, out double t)
        {
            x = y = 0; t = 0;
            var b = Block; if (!m_ready || b == null || b.Closed || b.CubeGrid == null || !Cfg.Touch || !Cfg.Screens) return false;
            double reach = Cfg.TouchReach + extra, half = b.CubeGrid.GridSize * 0.5, r = reach + half * 1.8;
            MatrixD wm = b.WorldMatrix;
            if (Vector3D.DistanceSquared(from, wm.Translation) > r * r) return false;
            MatrixD inv = MatrixD.Invert(wm); double u, v;
            if (!ScreenQuad.Ray(Vector3D.Transform(from, inv), Vector3D.TransformNormal(dir, inv), half, reach, out u, out v, out t)) return false;
            var own = b as Sandbox.ModAPI.Ingame.IMyTextSurfaceProvider; if (own == null || own.SurfaceCount == 0) return false;
            var surf = own.GetSurface(0).SurfaceSize;
            x = (float)(u * surf.X); y = (float)(v * surf.Y);
            return true;
        }

        /// Redraw of the own screen while aimed at (6 a second): replay the clicks, send quota changes, draw.
        public void TouchFrame()
        {
            var own = Block as Sandbox.ModAPI.Ingame.IMyTextSurfaceProvider; if (own == null || own.SurfaceCount == 0) return;
            var sf = own.GetSurface(0);
            m_cmds.Clear();
            Latch.Drain(Ui, (sf.TextureSize - sf.SurfaceSize) / 2f, m_cmds);
            foreach (var c in m_cmds)
            {
                if (Session.IsServer) { var p = MyAPIGateway.Session.Player; InvTouch.ServerEdit(p != null ? p.IdentityId : 0, Block.EntityId, c.Key, c.Sign, Session.All); }
                else Session.Send(Session.MsgQuota, Block.EntityId, c.Key + "\n" + c.Sign);
                Ui.Say(Items.QuotaName(c.Key) + (c.Sign > 0 ? " +" : " -") + QuotaEdit.Step(QuotaNow(c.Key)) + " (sent)");
            }
            Screens.DrawOwn(this, (m_cycle / 5) % Layout.Pages, Ui);
        }
        double QuotaNow(string key) { foreach (var q in Cfg.Quota) if (q.Key == key) return q.Value; return 0; }

        // ------------------------------------------------------------ scan
        void Scan()
        {
            m_inv.Clear(); m_asm.Clear(); m_ref.Clear(); m_rea.Clear(); m_screens.Clear(); m_alertLights.Clear(); m_alertSounds.Clear(); m_stock.Clear(); m_queued.Clear(); Grids.Clear();
            m_ships.Clear(); m_conns.Clear(); m_dis.Clear(); m_disq.Clear(); m_proj.Clear(); m_bat.Clear(); m_gasTanks.Clear(); m_prod.Clear();
            m_gens.Clear(); m_ants.Clear(); m_lasers.Clear(); m_life.Clear();
            MyAPIGateway.GridGroups.GetGroup(Block.CubeGrid, Cfg.DockedShips ? GridLinkTypeEnum.Physical : GridLinkTypeEnum.Mechanical, Grids);
            int id = 0;
            foreach (var g in Grids)
            {
                s_slims.Clear(); g.GetBlocks(s_slims, b => b.FatBlock is IMyTerminalBlock);
                foreach (var sl in s_slims)
                {
                    var tb = (IMyTerminalBlock)sl.FatBlock;
                    if (!Friendly(tb)) continue;
                    string name = tb.CustomName ?? "";
                    if (tb != Block && Items.Has(name, Items.ScreenTag) && tb is IMyTextSurfaceProvider) m_screens.Add(tb);
                    var pj = tb as Sandbox.ModAPI.Ingame.IMyProjector;
                    if (pj != null && pj.IsFunctional && pj.Enabled && pj.IsProjecting && !Items.Has(name, Items.NoAutoTag)) m_proj.Add(pj);
                    var cn = tb as IMyShipConnector; if (cn != null && cn.IsConnected) m_conns.Add(cn);
                    var bt = tb as IMyBatteryBlock; if (bt != null && bt.IsFunctional) m_bat.Add(bt);
                    var gt = tb as IMyGasTank; if (gt != null && gt.IsFunctional) m_gasTanks.Add(gt);
                    var gg = tb as IMyGasGenerator; if (gg != null && gg.IsFunctional && !Items.Has(name, Items.NoAutoTag)) m_gens.Add(gg);
                    var ra = tb as IMyRadioAntenna; if (ra != null && ra.IsWorking && ra.EnableBroadcasting) m_ants.Add(ra);
                    var la = tb as IMyLaserAntenna; if (la != null && la.IsWorking && la.Other != null) m_lasers.Add(la);
                    if (tb is SpaceEngineers.Game.ModAPI.IMyMedicalRoom || tb.BlockDefinition.TypeIdString == "MyObjectBuilder_SurvivalKit") m_life.Add(tb);
                    var pb = tb as IMyProductionBlock; if (pb != null && pb.IsFunctional && !Items.Has(name, Items.NoAutoTag) && (pb is IMyRefinery || pb is IMyAssembler)) m_prod.Add(pb);
                    if (Items.Has(name, Items.AlertTag))
                    {
                        var lt = tb as Sandbox.ModAPI.Ingame.IMyLightingBlock; if (lt != null) m_alertLights.Add(lt);
                        var sd = tb as SpaceEngineers.Game.ModAPI.Ingame.IMySoundBlock; if (sd != null) m_alertSounds.Add(sd);
                    }
                    if (!tb.HasInventory) continue;
                    for (int i = 0; i < tb.InventoryCount; i++) Count(tb.GetInventory(i), m_stock);
                    bool locked = Items.Has(name, Items.LockTag);
                    var asm = tb as IMyAssembler;
                    if (asm != null && Items.Has(name, Items.DisassembleTag))
                    {
                        // a disassembler: its queue is not production; its input (where the parts come back as ingots) is emptied by sorting
                        if (asm.IsFunctional && asm.Enabled) m_dis.Add(asm);
                        if (asm.Mode == Sandbox.ModAPI.Ingame.MyAssemblerMode.Disassembly) CountQueue(asm, m_disq); else CountQueue(asm, m_queued);
                        Add(ref id, tb, tb.GetInventory(1), Kind.Disasm, false);
                        if (!locked) Add(ref id, tb, tb.GetInventory(0), Kind.Source, false);
                        continue;
                    }
                    if (asm != null)
                    {
                        if (asm.IsFunctional && asm.Enabled && !Items.Has(name, Items.NoAutoTag) && asm.Mode == Sandbox.ModAPI.Ingame.MyAssemblerMode.Assembly) m_asm.Add(asm);
                        CountQueue(asm, asm.Mode == Sandbox.ModAPI.Ingame.MyAssemblerMode.Disassembly ? m_disq : m_queued);
                        if (!locked && asm.Mode == Sandbox.ModAPI.Ingame.MyAssemblerMode.Assembly) Add(ref id, tb, tb.GetInventory(1), Kind.Source, false);
                        continue;
                    }
                    var rf = tb as IMyRefinery;
                    if (rf != null)
                    {
                        if (rf.IsFunctional && rf.Enabled && !Items.Has(name, Items.NoAutoTag)) { m_ref.Add(rf); Add(ref id, tb, tb.GetInventory(0), Kind.Refinery, false); }
                        if (!locked) Add(ref id, tb, tb.GetInventory(1), Kind.Source, false);
                        continue;
                    }
                    var re = tb as IMyReactor;
                    if (re != null) { if (re.IsFunctional && !Items.Has(name, Items.NoAutoTag)) { m_rea.Add(re); Add(ref id, tb, tb.GetInventory(0), Kind.Reactor, false); } continue; }
                    if (tb is IMyCargoContainer && Items.Has(name, Items.LockerTag)) { Add(ref id, tb, tb.GetInventory(0), Kind.Locker, locked); continue; }
                    if (tb is IMyCargoContainer && Items.Has(name, Items.PickupTag)) { Add(ref id, tb, tb.GetInventory(0), Kind.Pickup, locked); continue; }
                    if (tb is IMyCargoContainer) { Add(ref id, tb, tb.GetInventory(0), Kind.Cargo, locked); continue; }
                    bool noAuto = Items.Has(name, Items.NoAutoTag) || locked || !tb.IsFunctional;
                    if (tb is Sandbox.ModAPI.Ingame.IMyGasGenerator) { if (!noAuto) Add(ref id, tb, tb.GetInventory(0), Kind.Generator, false); continue; }
                    if (tb is Sandbox.ModAPI.Ingame.IMyGasTank) { if (!noAuto) Add(ref id, tb, tb.GetInventory(0), Kind.Tank, false); continue; }
                    if (tb is Sandbox.ModAPI.Ingame.IMyUserControllableGun) { if (!noAuto) Add(ref id, tb, tb.GetInventory(0), Kind.Weapon, false); continue; }
                    if (tb is IMyShipConnector && Items.Has(name, Items.EjectTag)) { Add(ref id, tb, tb.GetInventory(0), Kind.Eject, false); continue; }
                    if (!locked && (tb is IMyShipConnector || tb is IMyShipDrill || tb is IMyShipGrinder)) Add(ref id, tb, tb.GetInventory(0), Kind.Source, false);
                }
            }
            s_slims.Clear();
            if (Cfg.Unload || Cfg.Restock) ScanShips(ref id);
        }

        /// Ships docked by connector to the base (grids the base scan does not already hold), each with its own grids.
        void ScanShips(ref int id)
        {
            foreach (var c in m_conns)
            {
                var oc = c.OtherConnector; if (oc == null || oc.CubeGrid == null || Grids.Contains(oc.CubeGrid)) continue;
                if (!Friendly(oc)) continue;
                s_ship.Clear(); MyAPIGateway.GridGroups.GetGroup(oc.CubeGrid, GridLinkTypeEnum.Mechanical, s_ship);
                long key = long.MaxValue; foreach (var g in s_ship) key = Math.Min(key, g.EntityId);
                bool seen = false; foreach (var sh in m_ships) if (sh.Key == key) { seen = true; if (Items.Has(c.CustomName ?? "", Items.NoUnloadTag) || Items.Has(oc.CustomName ?? "", Items.NoUnloadTag)) sh.NoUnload = true; }
                if (seen) continue;
                var ship = new Ship { Key = key, Dock = c.CustomName ?? "", Name = oc.CubeGrid.DisplayName ?? "ship", NoUnload = Items.Has(c.CustomName ?? "", Items.NoUnloadTag) || Items.Has(oc.CustomName ?? "", Items.NoUnloadTag) };
                m_ships.Add(ship);
                foreach (var g in s_ship)
                {
                    s_slims.Clear(); g.GetBlocks(s_slims, b => b.FatBlock is IMyTerminalBlock);
                    foreach (var sl in s_slims)
                    {
                        var tb = (IMyTerminalBlock)sl.FatBlock;
                        if (!Friendly(tb)) continue;
                        if (ship.LoadText == null && LoadList.Has(tb.CustomData)) ship.LoadText = tb.CustomData;
                        var sp = tb as Sandbox.ModAPI.Ingame.IMyProjector; if (sp != null && sp.IsFunctional && sp.Enabled && sp.IsProjecting) ship.Proj.Add(sp);
                        if (!tb.HasInventory) continue;
                        for (int i = 0; i < tb.InventoryCount; i++) Count(tb.GetInventory(i), ship.Have);
                        string name = tb.CustomName ?? ""; bool locked = Items.Has(name, Items.LockTag);
                        Inv iv = null;
                        if (tb is IMyCargoContainer) iv = Add(ref id, tb, tb.GetInventory(0), Kind.ShipCargo, locked);
                        else if (!locked && (tb is IMyShipConnector || tb is IMyShipDrill || tb is IMyShipGrinder)) iv = Add(ref id, tb, tb.GetInventory(0), Kind.ShipSource, false);
                        if (iv != null) { iv.S = ship; ship.Boxes++; }
                    }
                }
                s_slims.Clear();
            }
        }

        bool Friendly(IMyTerminalBlock tb)
        {
            if (tb.OwnerId == 0) return true;
            var rel = tb.GetUserRelationToOwner(Block.OwnerId);
            return rel == MyRelationsBetweenPlayerAndBlock.Owner || rel == MyRelationsBetweenPlayerAndBlock.FactionShare || rel == MyRelationsBetweenPlayerAndBlock.NoOwnership;
        }

        Inv Add(ref int id, IMyTerminalBlock b, IMyInventory inv, Kind k, bool locked)
        {
            if (inv == null) return null;
            var box = new Box { Id = id++, Name = b.CustomName ?? "", Locked = locked, Source = k == Kind.Cargo || k == Kind.Source };
            if (k == Kind.Cargo) box.Tags.AddRange(Items.TagsOf(box.Name));
            var ii = (IngameInv)inv;
            box.Free = Math.Max(0, (double)ii.MaxVolume - (double)ii.CurrentVolume); box.Cap = (double)ii.MaxVolume;
            Count(inv, box.Items);
            var iv = new Inv { I = inv, B = b, K = k, Box = box }; m_inv.Add(iv); return iv;
        }

        static void Count(IMyInventory inv, Dictionary<string, double> into)
        {
            if (inv == null) return;
            foreach (var it in ItemsOf(inv))
            {
                string k = KeyOf(it);
                double a; into.TryGetValue(k, out a); into[k] = a + (double)it.Amount;
            }
        }

        static void CountQueue(IMyAssembler a, Dictionary<string, double> into)
        {
            foreach (var q in a.GetQueue())
            {
                var bp = q.Blueprint as MyBlueprintDefinitionBase; if (bp == null || bp.Results == null) continue;
                foreach (var r in bp.Results)
                {
                    string k = Items.Key(r.Id.TypeId.ToString(), r.Id.SubtypeName);
                    double v; into.TryGetValue(k, out v); into[k] = v + (double)q.Amount * (double)r.Amount;
                }
            }
        }

        List<Box> Boxes(Func<Inv, bool> f) { var l = new List<Box>(); foreach (var i in m_inv) if (f(i)) l.Add(i.Box); return l; }

        // ------------------------------------------------------------ item facts (game definitions, cached)
        static readonly Dictionary<string, double> s_vol = new Dictionary<string, double>();
        static readonly Dictionary<string, MyBlueprintDefinitionBase> s_bp = new Dictionary<string, MyBlueprintDefinitionBase>();
        static readonly Dictionary<string, MyBlueprintDefinitionBase> s_ingotBp = new Dictionary<string, MyBlueprintDefinitionBase>();

        public static bool DefId(string key, out MyDefinitionId id) { return MyDefinitionId.TryParse("MyObjectBuilder_" + key, out id); }

        public static double Vol(string key)
        {
            double v; if (s_vol.TryGetValue(key, out v)) return v;
            v = 0.001; MyDefinitionId id; MyPhysicalItemDefinition d;
            if (DefId(key, out id) && MyDefinitionManager.Static.TryGetPhysicalItemDefinition(id, out d)) v = d.Volume;
            s_vol[key] = v; return v;
        }
        static bool Whole(string key) { var c = Items.CatOf(key); return c != Cat.Ore && c != Cat.Ice && c != Cat.Ingot && c != Cat.Gravel; }

        static MyBlueprintDefinitionBase Bp(string key)
        {
            MyBlueprintDefinitionBase bp; if (s_bp.TryGetValue(key, out bp)) return bp;
            MyDefinitionId id; bp = null;
            if (DefId(key, out id)) MyDefinitionManager.Static.TryGetBlueprintDefinitionByResultId(id, out bp);
            s_bp[key] = bp; return bp;
        }
        static MyBlueprintDefinitionBase IngotBp(string ore)
        {
            MyBlueprintDefinitionBase bp; if (s_ingotBp.TryGetValue(ore, out bp)) return bp;
            MyDefinitionId id; bp = null;
            if (DefId(ore, out id)) MyDefinitionManager.Static.TryGetIngotBlueprintDefinition(id, out bp);
            s_ingotBp[ore] = bp; return bp;
        }
        static string IngotOf(string ore)
        {
            var bp = IngotBp(ore);
            if (bp == null || bp.Results == null || bp.Results.Length == 0) return null;
            return Items.Key(bp.Results[0].Id.TypeId.ToString(), bp.Results[0].Id.SubtypeName);
        }

        // ------------------------------------------------------------ move items (conveyor check on)
        bool Do(Move m, bool conveyor = true)
        {
            var src = m_inv[m.From].I; var dst = m_inv[m.To].I;
            double left = m.Amount; bool any = false;
            for (int guard = 0; guard < 8 && left > 1e-6; guard++)
            {
                var items = ItemsOf(src); int idx = -1;
                for (int i = 0; i < items.Count; i++) if (KeyOf(items[i]) == m.Key) { idx = i; break; }
                if (idx < 0) break;
                double amt = Math.Min(left, (double)items[idx].Amount);
                if (Whole(m.Key)) amt = Math.Floor(amt);
                if (amt <= 0) break;
                if (!src.TransferItemTo(dst, idx, null, true, (MyFixedPoint)amt, conveyor)) { V.Blocked++; TotalBlocked++; break; }
                any = true; left -= amt;
            }
            if (any) { V.Moves++; TotalMoves++; }
            return any;
        }

        int Run(List<Move> moves, string what, char kind, bool conveyor = true)
        {
            int ok = 0; double t = Now;
            foreach (var m in moves) if (Do(m, conveyor)) { ok++; L.Add(t, kind, m.Key, m.Amount, m_inv[m.From].Box.Name, m_inv[m.To].Box.Name); }
            if (moves.Count > 0) Credit.Log("manager " + Id + " " + what + ": " + ok + " of " + moves.Count + " move(s) done" + (V.Blocked > 0 ? ", " + V.Blocked + " blocked by conveyors" : "")
                + " (first: " + Describe(moves[0]) + ")");
            return ok;
        }
        string Describe(Move m) { return m.Amount.ToString("0.##") + " " + Items.SubOf(m.Key) + " '" + m_inv[m.From].Box.Name + "' -> '" + m_inv[m.To].Box.Name + "'"; }

        // ------------------------------------------------------------ stages
        void Sort()
        {
            var boxes = Boxes(i => i.K == Kind.Cargo || i.K == Kind.Source);
            Run(Plan.Sort(boxes, Vol, Whole, 30), "sort", 'S');
        }

        void Reactors()
        {
            if (m_rea.Count == 0) return;
            var reactors = Boxes(i => i.K == Kind.Reactor);
            var cargo = Boxes(i => i.K == Kind.Cargo);
            string fuel = FuelKey(m_rea[0]);
            if (fuel == null) return;
            var target = new double[reactors.Count]; int n = 0;
            foreach (var i in m_inv) if (i.K == Kind.Reactor) target[n++] = i.B.CubeGrid.GridSizeEnum == MyCubeSize.Large ? Cfg.FuelLarge : Cfg.FuelSmall;
            Run(Plan.Fuel(fuel, reactors, target, cargo, 20), "reactor fuel", 'F');
        }

        static readonly List<VRage.Game.ModAPI.Ingame.MyItemType> s_types = new List<VRage.Game.ModAPI.Ingame.MyItemType>();
        static string FuelKey(IMyReactor r)
        {
            s_types.Clear(); ((IngameInv)r.GetInventory(0)).GetAcceptedItems(s_types, null);
            return s_types.Count > 0 ? Items.Key(s_types[0].TypeId, s_types[0].SubtypeId) : null;
        }

        void Refineries()
        {
            if (m_ref.Count == 0) return;
            var ore = new Dictionary<string, double>();
            foreach (var i in m_inv) if (i.K == Kind.Cargo && !i.Box.Locked) foreach (var kv in i.Box.Items) if (Items.TypeOf(kv.Key) == "Ore") { double a; ore.TryGetValue(kv.Key, out a); ore[kv.Key] = a + kv.Value; }
            var order = Plan.OreOrder(Cfg.OrePriority, ore, m_stock, IngotOf);
            var refs = new List<Box>(); var refInv = new List<Inv>();
            foreach (var i in m_inv) if (i.K == Kind.Refinery)
                {
                    var ii = (IngameInv)i.I;
                    i.Box.Free = Math.Max(0, (double)ii.MaxVolume * Cfg.RefineryFill / 100.0 - (double)ii.CurrentVolume);
                    refs.Add(i.Box); refInv.Add(i);
                }
            var cargo = Boxes(i => i.K == Kind.Cargo);
            Func<int, string, bool> can = (boxId, o) =>
            {
                var bp = IngotBp(o); if (bp == null) return false;
                var rf = m_inv[boxId].B as IMyRefinery; return rf != null && rf.CanUseBlueprint(bp);
            };
            Run(Plan.Refine(order, refs, cargo, can, Vol, 20), "refineries", 'R');
            // the refinery works its input from slot 0 (measured: MyRefinery.RebuildQueue walks the input in order)
            foreach (var i in refInv)
            {
                var items = ItemsOf(i.I); if (items.Count < 2) continue;
                string first = null;
                foreach (var o in order) if (can(i.Box.Id, o)) { first = o; break; }
                if (first == null) continue;
                int idx = -1;
                for (int k = 0; k < items.Count; k++) if (KeyOf(items[k]) == first) { idx = k; break; }
                if (idx <= 0) continue;
                bool ok = i.I.TransferItemTo(i.I, idx, 0, true, null, false);
                if (ok) Reorders++; else ReorderFails++;
                if (Reorders + ReorderFails <= 5) Credit.Log("manager " + Id + " refinery '" + i.Box.Name + "': " + Items.SubOf(first) + " moved to the front of the input: " + (ok ? "ok" : "FAILED"));
            }
        }

        void Quotas()
        {
            if (m_asm.Count == 0 || m_keep.Count == 0) return;
            m_needs.Clear();
            var orders = Plan.QueueWithMaterials(m_keep, m_stock, m_queued, m_asm.Count, (a, key) => { var bp = Bp(key); return bp != null && m_asm[a].CanUseBlueprint(bp); }, Cfg.QueueBatch, PerUnit, m_needs);
            if (m_needs.Count > 0 && m_cycle % 60 == 3) Credit.Log("manager " + Id + " quotas waiting for ingots: " + string.Join("; ", m_needs));
            int n = 0;
            foreach (var o in orders)
            {
                var bp = Bp(o.Key); double per = 1;
                foreach (var r in bp.Results) if (Items.Key(r.Id.TypeId.ToString(), r.Id.SubtypeName) == o.Key) per = Math.Max(1e-6, (double)r.Amount);
                double runs = Math.Ceiling(o.Amount / per);
                // urgent quotas go to the front of the queue (IMyProductionBlock.InsertQueueItem index 0)
                if (Cfg.Urgent.Contains(o.Key)) m_asm[o.Assembler].InsertQueueItem(0, bp, (MyFixedPoint)runs); else m_asm[o.Assembler].AddQueueItem(bp, (MyFixedPoint)runs);
                L.Add(Now, 'Q', o.Key, runs * per, "", m_asm[o.Assembler].CustomName);
                n++; V.Orders++; TotalOrders++;
            }
            if (n > 0) Credit.Log("manager " + Id + " quotas: " + n + " order(s) queued (first: " + orders[0].Amount + " " + Items.SubOf(orders[0].Key) + " on '" + m_asm[orders[0].Assembler].CustomName + "')");
        }

        /// Ingots one item uses: blueprint prerequisites / result amount / assembler efficiency (world setting). Cached.
        static readonly Dictionary<string, List<KeyValuePair<string, double>>> s_per = new Dictionary<string, List<KeyValuePair<string, double>>>();
        static List<KeyValuePair<string, double>> PerUnit(string key)
        {
            List<KeyValuePair<string, double>> l; if (s_per.TryGetValue(key, out l)) return l;
            var bp = Bp(key); l = null;
            if (bp != null && bp.Results != null && bp.Prerequisites != null)
            {
                double per = 0; foreach (var r in bp.Results) if (Items.Key(r.Id.TypeId.ToString(), r.Id.SubtypeName) == key) per = (double)r.Amount;
                double eff = Math.Max(0.01, MyAPIGateway.Session.AssemblerEfficiencyMultiplier);
                if (per > 0)
                {
                    l = new List<KeyValuePair<string, double>>();
                    foreach (var p in bp.Prerequisites) l.Add(new KeyValuePair<string, double>(Items.Key(p.Id.TypeId.ToString(), p.Id.SubtypeName), (double)p.Amount / per / eff));
                }
            }
            s_per[key] = l; return l;
        }

        static string FirstAccepted(IMyInventory inv, Func<string, bool> want)
        {
            s_types.Clear(); ((IngameInv)inv).GetAcceptedItems(s_types, null);
            foreach (var t in s_types) { string k = Items.Key(t.TypeId, t.SubtypeId); if (want(k)) return k; }
            return null;
        }

        /// Keep each inventory of 'kind' filled with its item up to fill % of its volume (shared out when short).
        void Supply(Kind kind, double fillPct, Func<Inv, string> keyFor, string what, char ev)
        {
            var groups = new Dictionary<string, List<Inv>>();
            foreach (var i in m_inv) if (i.K == kind) { string k = keyFor(i); if (k == null) continue; List<Inv> g; if (!groups.TryGetValue(k, out g)) groups[k] = g = new List<Inv>(); g.Add(i); }
            var cargo = Boxes(i => i.K == Kind.Cargo);
            foreach (var kv in groups)
            {
                var boxes = new List<Box>(); var target = new double[kv.Value.Count];
                for (int n = 0; n < kv.Value.Count; n++)
                {
                    var i = kv.Value[n]; boxes.Add(i.Box);
                    double cap = (double)((IngameInv)i.I).MaxVolume * fillPct / 100.0 / Math.Max(Vol(kv.Key), 1e-9);
                    target[n] = Whole(kv.Key) ? Math.Floor(cap) : cap;
                }
                Run(Plan.Fuel(kv.Key, boxes, target, cargo, 20), what + " (" + Items.Display(kv.Key) + ")", ev);
            }
        }

        void Ice() { Supply(Kind.Generator, Cfg.IceFill, i => FirstAccepted(i.I, k => k == "Ore/Ice"), "ice", 'I'); }

        /// Each gun gets the ammo it takes that the ship has most of.
        void Ammo()
        {
            Supply(Kind.Weapon, Cfg.AmmoFill, i =>
            {
                s_types.Clear(); ((IngameInv)i.I).GetAcceptedItems(s_types, null);
                string best = null; double most = 0;
                foreach (var t in s_types)
                {
                    string k = Items.Key(t.TypeId, t.SubtypeId); double c = 0;
                    foreach (var b in m_inv) if (b.K == Kind.Cargo && !b.Box.Locked) { double a; if (b.Box.Items.TryGetValue(k, out a)) c += a; }
                    double inside; i.Box.Items.TryGetValue(k, out inside);
                    if (c + inside > most) { most = c + inside; best = k; }
                }
                return best;
            }, "ammo", 'A');
        }

        /// Gravel: sorting already sends it to [Gravel] (else [Ingot]). Cargo above GravelEject %: into connectors named [Eject], throw out on.
        void Gravel()
        {
            if (V.CargoMax <= 0 || 100.0 * V.CargoUsed / V.CargoMax < Cfg.GravelEjectAt) return;
            var ej = new List<Inv>(); foreach (var i in m_inv) if (i.K == Kind.Eject) ej.Add(i);
            if (ej.Count == 0) return;
            const string G = "Ingot/Stone"; int moves = 0; double t = Now;
            foreach (var src in m_inv)
            {
                if (src.K != Kind.Cargo && src.K != Kind.Source || src.Box.Locked) continue;
                double a; if (!src.Box.Items.TryGetValue(G, out a) || a <= 0) continue;
                foreach (var e in ej)
                {
                    double room = e.Box.Free / Math.Max(Vol(G), 1e-9); if (room < 1) continue;
                    var m = new Move { From = src.Box.Id, To = e.Box.Id, Key = G, Amount = Math.Min(a, room) };
                    if (Do(m)) { moves++; L.Add(t, 'G', G, m.Amount, src.Box.Name, e.Box.Name); e.Box.Free -= m.Amount * Vol(G); var c = e.B as IMyShipConnector; if (c != null && !c.ThrowOut) c.ThrowOut = true; }
                    break;
                }
                if (moves >= 10) break;
            }
            if (moves > 0) Credit.Log("manager " + Id + " gravel: " + moves + " load(s) to [Eject] connectors, cargo " + (100.0 * V.CargoUsed / V.CargoMax).ToString("0") + "%");
        }

        /// Bottles below full go to a generator or tank that takes them (they refill there); full ones come back to [Bottle] / [Tool].
        void Bottles()
        {
            int moves = 0; double t = Now;
            var fillers = new List<Inv>(); foreach (var i in m_inv) if (i.K == Kind.Tank || i.K == Kind.Generator && ((IMyFunctionalBlock)i.B).Enabled) fillers.Add(i);
            if (fillers.Count == 0) return;
            foreach (var src in m_inv)
            {
                if (src.K != Kind.Cargo && src.K != Kind.Source || src.Box.Locked) continue;
                var items = src.I.GetItems();
                for (int idx = items.Count - 1; idx >= 0 && moves < 10; idx--)
                {
                    var gc = items[idx].Content as Sandbox.Common.ObjectBuilders.Definitions.MyObjectBuilder_GasContainerObject;
                    if (gc == null || !Plan.NeedsRefill(gc.GasLevel)) continue;
                    var type = new VRage.Game.ModAPI.Ingame.MyItemType(items[idx].Content.TypeId.ToString(), items[idx].Content.SubtypeName);
                    foreach (var f in fillers)
                    {
                        var fi = (IngameInv)f.I;
                        if (!fi.CanItemsBeAdded(1, type)) continue;
                        if (src.I.TransferItemTo(f.I, idx, null, false, 1, true))
                        {
                            moves++; L.Add(t, 'B', Items.Key(type.TypeId, type.SubtypeId), 1, src.Box.Name, f.Box.Name); V.Moves++; TotalMoves++;
                            // measured: MyGasGenerator / MyGasTank refill bottles only while their auto-refill is on
                            var gg = f.B as Sandbox.ModAPI.Ingame.IMyGasGenerator; if (gg != null && !gg.AutoRefill) { gg.AutoRefill = true; Credit.Log("manager " + Id + ": auto-refill switched on for '" + f.Box.Name + "' (needed to refill bottles)"); }
                            var tk = f.B as Sandbox.ModAPI.Ingame.IMyGasTank; if (tk != null && !tk.AutoRefillBottles) { tk.AutoRefillBottles = true; Credit.Log("manager " + Id + ": auto-refill switched on for '" + f.Box.Name + "' (needed to refill bottles)"); }
                            break;
                        }
                    }
                }
            }
            var homes = new List<Inv>(); foreach (var i in m_inv) if (i.K == Kind.Cargo && !i.Box.Locked && (i.Box.Tags.Contains(Cat.Bottle) || i.Box.Tags.Contains(Cat.Tool))) homes.Add(i);
            homes.Sort((a, b) => (b.Box.Tags.Contains(Cat.Bottle) ? 1 : 0).CompareTo(a.Box.Tags.Contains(Cat.Bottle) ? 1 : 0));
            foreach (var f in fillers)
            {
                var items = f.I.GetItems();
                for (int idx = items.Count - 1; idx >= 0 && moves < 20; idx--)
                {
                    var gc = items[idx].Content as Sandbox.Common.ObjectBuilders.Definitions.MyObjectBuilder_GasContainerObject;
                    if (gc == null || Plan.NeedsRefill(gc.GasLevel)) continue;
                    var key = Items.Key(items[idx].Content.TypeId.ToString(), items[idx].Content.SubtypeName);
                    foreach (var h in homes)
                        if (f.I.TransferItemTo(h.I, idx, null, false, 1, true)) { moves++; L.Add(t, 'B', key, 1, f.Box.Name, h.Box.Name); V.Moves++; TotalMoves++; break; }
                }
            }
            if (moves > 0) Credit.Log("manager " + Id + " bottles: " + moves + " move(s)");
        }


        // ------------------------------------------------------------ v0.4: docked ships, build lists, disassembly
        List<Box> ShipBoxes(Ship s, bool sourcesToo) { var l = new List<Box>(); foreach (var i in m_inv) if (i.S == s && (i.K == Kind.ShipCargo || sourcesToo && i.K == Kind.ShipSource)) l.Add(i.Box); return l; }

        /// Ore, ice and gravel come off docked ships into base cargo (not what the ship's own [Load] list asks for).
        void Unload()
        {
            var bases = Boxes(i => i.K == Kind.Cargo);
            foreach (var sh in m_ships)
            {
                if (sh.NoUnload) continue;
                var keep = new HashSet<string>(); foreach (var q in LoadList.Parse(sh.LoadText, null)) keep.Add(q.Key);
                Func<string, bool> take = k => { var c = Items.CatOf(k); return (c == Cat.Ore || c == Cat.Ice || c == Cat.Gravel) && !keep.Contains(k); };
                var mv = Plan.Unload(ShipBoxes(sh, true), bases, take, Vol, Whole, 20);
                if (mv.Count == 0) continue;
                int ok = Run(mv, "unload '" + sh.Name + "'", 'U'); TotalUnloads += ok;
                double kg = 0; foreach (var m in mv) kg += m.Amount;
                m_shipNote[sh.Key] = ok < mv.Count && ok == 0 ? "!unload blocked (conveyors or base cargo full)" : "unloaded " + Layout.Kg(kg);
            }
        }

        /// A docked ship with a [Load] list in any block's Custom Data is topped up from base cargo.
        void Restock()
        {
            var baseCargo = Boxes(i => i.K == Kind.Cargo);
            foreach (var sh in m_ships)
            {
                var probs = new List<string>(); var load = LoadList.Parse(sh.LoadText, probs);
                // welder feed: the parts the ship's own projectors still need are added to its list (the larger amount wins)
                Dictionary<string, double> feed = null;
                if (Cfg.WelderFeed && sh.Proj.Count > 0) { feed = new Dictionary<string, double>(); int nb; Parts(sh.Proj, feed, out nb); load = Plan.Merge(load, feed); }
                // ship profile: the base docking connector "Dock [Miner]" -> [Profile:Miner] in the manager's Custom Data
                var prof = Profiles.For(sh.Dock, Block.CustomData);
                if (prof.Count > 0) { var pd = new Dictionary<string, double>(); foreach (var q in prof) pd[q.Key] = q.Value; load = Plan.Merge(load, pd); }
                if (load.Count == 0) continue;
                var shortOut = new Dictionary<string, double>();
                var mv = Plan.Restock(load, sh.Have, baseCargo, ShipBoxes(sh, false), Vol, Whole, 20, shortOut);
                int ok = mv.Count > 0 ? Run(mv, "restock '" + sh.Name + "'", 'L') : 0; TotalLoads += ok;
                string n;
                if (shortOut.Count > 0) { var e = shortOut.GetEnumerator(); e.MoveNext(); n = "!load list short: " + Items.Display(e.Current.Key) + " " + (Whole(e.Current.Key) ? Layout.Count(e.Current.Value) : Layout.Kg(e.Current.Value)) + (shortOut.Count > 1 ? " (+" + (shortOut.Count - 1) + ")" : ""); }
                else n = ok > 0 ? "loaded " + ok + " item type(s)" + (feed != null ? " (welder feed)" : "") : (feed != null ? "welder feed: parts on board" : "load list full");
                if (probs.Count > 0) n = "!load list problem: " + probs[0];
                string old; m_shipNote.TryGetValue(sh.Key, out old);
                if (old == null || !old.StartsWith("unloaded") || n.StartsWith("!") || ok > 0) m_shipNote[sh.Key] = n;
            }
        }

        /// Parts the working projectors still need (every block left x its components). Every machine works it out for the screens.
        void BuildList()
        {
            var b = new Dictionary<string, double>(); int blocks = 0;
            if (Cfg.BuildList) Parts(m_proj, b, out blocks);
            if (blocks != m_buildBlocks && m_cycle % 4 == 3) Credit.Log("manager " + Id + " build list: " + blocks + " block(s) left on " + m_proj.Count + " projector(s), " + b.Count + " part type(s)");
            m_build = b; m_buildBlocks = blocks; m_buildProj = m_proj.Count;
            // blueprint planner: what the build list still costs in parts, ingots and ore to mine
            m_bill = b.Count > 0 ? Bill.Of(b, m_stock, PerUnit, OreForIngot) : null;
        }

        /// Parts that projectors still need: every block left x its components.
        void Parts(List<Sandbox.ModAPI.Ingame.IMyProjector> projectors, Dictionary<string, double> b, out int blocks)
        {
            blocks = 0;
            foreach (var p in projectors)
            {
                Dictionary<MyDefinitionBase, int> left = null;
                try { left = p.RemainingBlocksPerType; } catch (Exception e) { Credit.Log("manager " + Id + ": projector '" + p.CustomName + "' build list failed: " + e.Message); }
                if (left == null) continue;
                foreach (var kv in left) { AddParts(b, kv.Key as MyCubeBlockDefinition, kv.Value); blocks += kv.Value; }
                // measured (MyProjectorBase.UpdateStats): blocks with no FatBlock (armor) are only counted in RemainingArmorBlocks,
                // not per type, so they are found here: every projected slim-only block the projector does not report AlreadyBuilt
                var mp = p as Sandbox.ModAPI.IMyProjector;
                if (p.RemainingArmorBlocks > 0 && mp != null && mp.ProjectedGrid != null)
                {
                    s_slims.Clear(); mp.ProjectedGrid.GetBlocks(s_slims, x => x.FatBlock == null);
                    int n = 0;
                    foreach (var sl in s_slims)
                    {
                        if (++n > 20000) break;
                        if (mp.CanBuild(sl, false) == BuildCheckResult.AlreadyBuilt) continue;
                        AddParts(b, sl.BlockDefinition as MyCubeBlockDefinition, 1); blocks++;
                    }
                    s_slims.Clear();
                }
            }
        }

        /// Ore for one kg of an ingot. Measured (MyRefinery.ChangeRequirementsToResults): result = blueprint result x
        /// MaterialEfficiency x the "Effectiveness" upgrade value; the best refinery on the base is used. Same-name ore first.
        static Dictionary<string, KeyValuePair<string, double>> s_ore;
        bool OreForIngot(string ingot, out string ore, out double ratio)
        {
            ore = null; ratio = 0;
            if (s_ore == null)
            {
                s_ore = new Dictionary<string, KeyValuePair<string, double>>();
                foreach (var d in MyDefinitionManager.Static.GetBlueprintDefinitions())
                {
                    if (d.Prerequisites == null || d.Results == null || d.Prerequisites.Length != 1 || d.Results.Length == 0) continue;
                    var pre = d.Prerequisites[0]; if (pre.Id.TypeId.ToString() != "MyObjectBuilder_Ore") continue;
                    foreach (var r in d.Results)
                    {
                        if (r.Id.TypeId.ToString() != "MyObjectBuilder_Ingot" || (double)r.Amount <= 0) continue;
                        string ik = Items.Key(r.Id.TypeId.ToString(), r.Id.SubtypeName), ok = Items.Key(pre.Id.TypeId.ToString(), pre.Id.SubtypeName);
                        KeyValuePair<string, double> old; bool same = pre.Id.SubtypeName == r.Id.SubtypeName;
                        if (s_ore.TryGetValue(ik, out old) && !(same && Items.SubOf(old.Key) != r.Id.SubtypeName)) continue;
                        s_ore[ik] = new KeyValuePair<string, double>(ok, (double)pre.Amount / (double)r.Amount);
                    }
                }
                Credit.Log("blueprint planner: " + s_ore.Count + " ingot(s) with a refinery recipe");
            }
            KeyValuePair<string, double> e; if (!s_ore.TryGetValue(ingot, out e)) return false;
            double best = 0;
            foreach (var rf in m_ref)
            {
                var rd = rf.SlimBlock.BlockDefinition as MyRefineryDefinition; if (rd == null) continue;
                float eff; if (!rf.UpgradeValues.TryGetValue("Effectiveness", out eff)) eff = 1;
                best = Math.Max(best, rd.MaterialEfficiency * eff);
            }
            if (best <= 0) best = 1;
            ore = e.Key; ratio = e.Value / best; return true;
        }

        static string GasKey(IMyGasTank t)
        {
            var d = t.SlimBlock.BlockDefinition as MyGasTankDefinition; return d == null ? null : "Gas/" + d.StoredGasId.SubtypeName;
        }

        /// Terminal: quota rows again right after an edit (stock and queue from the last scan).
        public void RefreshQuotaRows()
        {
            m_keep = Plan.UrgentFirst(Cfg.BuildList ? Plan.Merge(Cfg.Quota, m_build) : Cfg.Quota, Cfg.Urgent);
            V.Quotas.Clear();
            foreach (var q in m_keep) { double h, qd; m_stock.TryGetValue(q.Key, out h); m_queued.TryGetValue(q.Key, out qd); V.Quotas.Add(new View.Row { Name = Items.SubOf(q.Key), Key = q.Key, Have = h, Target = q.Value, Queued = qd }); }
        }

        // ------------------------------------------------------------ v0.7 stages
        /// O2/H2 generators off when every gas with tanks is at IceSaverHigh %; on again below IceSaverLow %. Only ours.
        void IceSaver()
        {
            if (!m_iceOff.Loaded) m_iceOff.Load(Block.EntityId);
            var fills = new List<double>(); var cap = new Dictionary<string, double>(); var have = new Dictionary<string, double>();
            foreach (var t in m_gasTanks) { string k = GasKey(t); if (k == null || !t.IsWorking) continue; double a; cap.TryGetValue(k, out a); cap[k] = a + t.Capacity; have.TryGetValue(k, out a); have[k] = a + t.Capacity * t.FilledRatio; }
            foreach (var kv in cap) if (kv.Value > 0) fills.Add(100 * have[kv.Key] / kv.Value);
            bool off = Cfg.IceSaver && m_gens.Count > 0 && Plan.IceOff(m_iceOff.Ids.Count > 0, fills, Cfg.IceSaverLow, Cfg.IceSaverHigh);
            if (off && m_iceOff.Ids.Count == 0)
            {
                foreach (var g in m_gens) if (g.Enabled) { g.Enabled = false; m_iceOff.Ids.Add(g.EntityId); }
                if (m_iceOff.Ids.Count > 0) { IceSaves++; m_iceOff.Save(Block.EntityId); Credit.Log("manager " + Id + " ice saver: tanks full (" + string.Join(", ", fills.ConvertAll(f => f.ToString("0") + "%")) + "): " + m_iceOff.Ids.Count + " generator(s) off"); }
            }
            else if (!off && m_iceOff.Ids.Count > 0) { int n = m_iceOff.SwitchOn(); m_iceOff.Save(Block.EntityId); Credit.Log("manager " + Id + " ice saver: " + n + " generator(s) on again"); }
            m_iceNote = m_iceOff.Ids.Count > 0 ? "ice saver: " + m_iceOff.Ids.Count + " generator(s) off, tanks full" : "";
        }

        /// Items on the [Trash] list go out through connectors named [Eject] (throw-out on), whatever the cargo fill.
        void Trash()
        {
            if (Cfg.TrashList.Count == 0) return;
            var ej = new List<Inv>(); foreach (var i in m_inv) if (i.K == Kind.Eject) ej.Add(i);
            if (ej.Count == 0) return;
            int moves = 0; double t = Now;
            foreach (var src in m_inv)
            {
                if (src.K != Kind.Cargo && src.K != Kind.Source || src.Box.Locked) continue;
                foreach (var key in Cfg.TrashList)
                {
                    double a; if (!src.Box.Items.TryGetValue(key, out a) || a <= 0) continue;
                    foreach (var e in ej)
                    {
                        double fit = e.Box.Free / Math.Max(Vol(key), 1e-9); if (Whole(key)) fit = Math.Floor(fit); if (fit <= 0) continue;
                        var m = new Move { From = src.Box.Id, To = e.Box.Id, Key = key, Amount = Math.Min(a, fit) };
                        if (Do(m)) { moves++; Trashed++; L.Add(t, 'T', key, m.Amount, src.Box.Name, e.Box.Name); e.Box.Free -= m.Amount * Vol(key); var c = e.B as IMyShipConnector; if (c != null && !c.ThrowOut) c.ThrowOut = true; }
                        break;
                    }
                    if (moves >= 10) break;
                }
            }
            if (moves > 0) Credit.Log("manager " + Id + " trash: " + moves + " load(s) to [Eject] connectors");
        }

        /// Busy / waiting samples every cycle; what each block made comes from its output inventory's ContentsAdded event
        /// (measured: MyRefinery and MyAssembler add their results to the OutputInventory; nothing else moves items in).
        void TrackProduction()
        {
            double t = Now;
            foreach (var p in m_prod)
            {
                Throughput tp;
                if (!m_tp.TryGetValue(p.EntityId, out tp))
                {
                    m_tp[p.EntityId] = tp = new Throughput();
                    var outInv = p.GetInventory(1) as VRage.Game.Entity.MyInventoryBase;
                    if (outInv != null)
                    {
                        var tpl = tp;
                        Action<VRage.Game.Entity.MyPhysicalInventoryItem, MyFixedPoint> h = (item, amt) =>
                        {
                            try { var c = item.Content; if (c != null && (double)amt > 0) tpl.Made(Now, Items.Key(c.TypeId.ToString(), c.SubtypeName), (double)amt); } catch { }
                        };
                        outInv.ContentsAdded += h; m_subs.Add(new KeyValuePair<VRage.Game.Entity.MyInventoryBase, Action<VRage.Game.Entity.MyPhysicalInventoryItem, MyFixedPoint>>(outInv, h));
                    }
                }
                tp.Sample(t, p.IsProducing, p.Enabled && p.IsFunctional && !p.IsProducing && !p.IsQueueEmpty);
            }
        }

        /// "/hinv get 50 steel" (server). Returns the answer for the player.
        public string ServeRequest(IMyPlayer p, double amount, string term)
        {
            var ch = p.Character; if (ch == null) return "no character";
            var pos = ch.WorldMatrix.Translation;
            var avail = new Dictionary<string, double>();
            foreach (var i in m_inv) if ((i.K == Kind.Cargo || i.K == Kind.Source) && !i.Box.Locked) foreach (var kv in i.Box.Items) { double a; avail.TryGetValue(kv.Key, out a); avail[kv.Key] = a + kv.Value; }
            string key = Request.Match(term, avail);
            if (key == null) return "no '" + term + "' in unlocked cargo";
            if (Whole(key)) amount = Math.Floor(amount);
            amount = Math.Min(amount, avail[key]); if (amount <= 0) return "none to send";
            Inv dest = null; bool toPlayer = false; double best = double.MaxValue;
            foreach (var i in m_inv)
            {
                if (i.K == Kind.Locker && Cfg.Locker)
                {
                    double reach = Cfg.LockerReach + i.B.CubeGrid.GridSize * 0.5;
                    if (Vector3D.DistanceSquared(pos, i.B.WorldMatrix.Translation) <= reach * reach && i.B.HasPlayerAccess(p.IdentityId)) { dest = i; toPlayer = true; best = 0; break; }
                }
            }
            if (dest == null)
                foreach (var i in m_inv) if (i.K == Kind.Pickup && !i.Box.Locked && i.B.HasPlayerAccess(p.IdentityId)) { double d = Vector3D.Distance(pos, i.B.WorldMatrix.Translation); if (d < best) { best = d; dest = i; } }
            if (dest == null) return "no box named [Pickup] (or [Locker] within reach) on " + Block.CubeGrid.DisplayName;
            double have; dest.Box.Items.TryGetValue(key, out have);
            var mv = Plan.Restock(new List<KeyValuePair<string, double>> { new KeyValuePair<string, double>(key, have + amount) }, dest.Box.Items, Boxes(i => (i.K == Kind.Cargo || i.K == Kind.Source) && !i.Box.Locked), new List<Box> { dest.Box }, Vol, Whole, 20, null);
            if (mv.Count == 0) return "no room in '" + dest.Box.Name + "'";
            int ok = Run(mv, "request " + p.DisplayName, 'K'); double sent = 0; foreach (var m in mv) sent += m.Amount;
            Requests++;
            if (toPlayer)
            {
                var ci = ch.GetInventory(0) as IMyInventory;
                if (ci != null)
                {
                    int id = m_inv.Count; var iv = Add(ref id, dest.B, ci, Kind.Character, false); iv.Box.Name = p.DisplayName; iv.B = null;
                    dest.Box.Items[key] = have + sent;
                    var give = Plan.Restock(new List<KeyValuePair<string, double>> { new KeyValuePair<string, double>(key, sent) }, new Dictionary<string, double>(), new List<Box> { dest.Box }, new List<Box> { iv.Box }, Vol, Whole, 10, null);
                    Run(give, "request -> " + p.DisplayName, 'K', false);
                    return "sent " + (Whole(key) ? Layout.Count(sent) : Layout.Kg(sent)) + " " + Items.Display(key) + " to your inventory";
                }
            }
            return (ok > 0 ? "sent " : "could not move ") + (Whole(key) ? Layout.Count(sent) : Layout.Kg(sent)) + " " + Items.Display(key) + " to '" + dest.Box.Name + "' (" + best.ToString("0") + " m)";
        }

        /// Medical rooms and survival kits: working (power) and gas in the tanks. Text for the PLAN page; problems go to alerts.
        string LifeSupport(List<string> problems)
        {
            if (!Cfg.LifeSupport || m_life.Count == 0) return null;
            int med = 0, kit = 0; var down = new List<string>();
            foreach (var b in m_life) { if (b is SpaceEngineers.Game.ModAPI.IMyMedicalRoom) med++; else kit++; if (!b.IsWorking) down.Add(b.CustomName); }
            // oxygen reaches them through the conveyors from tanks or working generators
            string o2 = "", h2 = ""; bool noO2 = true;
            foreach (var g in m_gens) if (g.IsWorking) noO2 = false;
            foreach (var g in V.Gas) { double f = g.Target > 0 ? g.Have / g.Target : 0; if (g.Key == "Gas/Oxygen") { o2 = "oxygen " + Layout.Pct(f); if (g.Have > 0) noO2 = false; } if (g.Key == "Gas/Hydrogen") h2 = "hydrogen " + Layout.Pct(f); }
            if (!Cfg.Gas) noO2 = false;
            if (down.Count > 0) problems.Add("LIFE SUPPORT: " + down[0] + " not working");
            if (noO2) problems.Add("LIFE SUPPORT: no oxygen in tanks");
            string what = (med > 0 ? med + " med room" + (med == 1 ? "" : "s") : "") + (med > 0 && kit > 0 ? ", " : "") + (kit > 0 ? kit + " survival kit" + (kit == 1 ? "" : "s") : "");
            return (down.Count > 0 || noO2 ? "!" : "") + what + ": " + (down.Count == 0 ? "working" : down.Count + " not working (" + down[0] + ")") + "; " + (noO2 ? "NO OXYGEN" : o2.Replace("oxygen", "O2")) + (h2.Length > 0 ? ", " + h2.Replace("hydrogen", "H2") : "");
        }

        /// Other bases with a working manager that this one can reach by antenna: two-way radio range (each side's largest
        /// broadcasting antenna radius covers the distance) or a connected laser antenna. Relays are not followed.
        void FillBases()
        {
            V.Bases.Clear(); if (!Cfg.Bases) return;
            double myR = 0; foreach (var a in m_ants) myR = Math.Max(myR, a.Radius);
            var here = Block.WorldMatrix.Translation;
            foreach (var o in Session.All)
            {
                if (o == this || o.Block == null || o.Block.Closed || !o.Active || Grids.Contains(o.Block.CubeGrid)) continue;
                var rel = o.Block.GetUserRelationToOwner(Block.OwnerId);
                if (rel != MyRelationsBetweenPlayerAndBlock.Owner && rel != MyRelationsBetweenPlayerAndBlock.FactionShare) continue;
                double d = Vector3D.Distance(here, o.Block.WorldMatrix.Translation), oR = 0; foreach (var a in o.m_ants) oR = Math.Max(oR, a.Radius);
                bool laser = false; foreach (var la in m_lasers) if (la.Other != null && o.Grids.Contains(la.Other.CubeGrid)) laser = true;
                if (!laser && !(d <= myR && d <= oR)) continue;
                var v = o.V;
                V.Bases.Add(new View.Row { Name = v.Ship, Have = v.CargoMax > 0 ? v.CargoUsed / v.CargoMax : 0, Target = d,
                    Text = "ore " + Layout.Kg(v.CatAmount[(int)Cat.Ore]) + ", ingots " + Layout.Kg(v.CatAmount[(int)Cat.Ingot]) + ", parts " + Layout.Count(v.CatAmount[(int)Cat.Component]) + (v.FuelLasts.Length > 0 ? ", U " + v.FuelLasts : "") + (laser ? " (laser)" : ""),
                    Key = v.Alerts.Count > 0 ? v.Alerts[0] : "" });
            }
            V.Bases.Sort((a, b) => a.Target.CompareTo(b.Target));
        }

        /// STATS page rows: busy %, waiting %, made per hour (refineries: ingots and the ore they came from).
        void FillStats()
        {
            V.Stats.Clear(); if (!Cfg.Stats) return; double now = Now;
            foreach (var p in m_prod)
            {
                Throughput tp; if (!m_tp.TryGetValue(p.EntityId, out tp)) continue;
                var ph = new Dictionary<string, double>(); string made;
                if (!tp.PerHour(now, ph)) made = "measuring";
                else if (ph.Count == 0) made = "made nothing";
                else
                {
                    var l = new List<KeyValuePair<string, double>>(ph); l.Sort((a, b) => b.Value.CompareTo(a.Value));
                    var parts = new List<string>(); double ore = 0; string ok; double r;
                    for (int i = 0; i < l.Count && i < 2; i++) parts.Add((Whole(l[i].Key) ? Layout.Count(l[i].Value) : Layout.Kg(l[i].Value)) + " " + Items.Display(l[i].Key));
                    if (p is IMyRefinery) foreach (var kv in l) if (OreForIngot(kv.Key, out ok, out r)) ore += kv.Value * r;
                    made = string.Join(", ", parts) + "/h" + (ore > 0 ? " (ore " + Layout.Kg(ore) + "/h)" : "");
                }
                V.Stats.Add(new View.Row { Name = p.CustomName, Have = tp.BusyPct, Target = tp.WaitPct, Text = made, Key = p is IMyRefinery ? "R" : "A" });
            }
            V.Stats.Sort((a, b) => b.Target.CompareTo(a.Target));
        }

        /// This machine's player: new alerts on the HUD and in chat; the shift report every ReportMinutes. Active manager only.
        void HudAndReport()
        {
            if (MyAPIGateway.Utilities.IsDedicated || !Active) return;
            var me = MyAPIGateway.Session.Player; if (me == null || me.Character == null || !Block.HasPlayerAccess(me.IdentityId)) return;
            if (Cfg.HudAlertRange > 0 && Vector3D.Distance(me.Character.WorldMatrix.Translation, Block.WorldMatrix.Translation) > Cfg.HudAlertRange) return;
            if (Cfg.HudAlerts)
            {
                foreach (var a in V.Alerts)
                    if (m_hudShown.Add(a))
                    {
                        HudShown++;
                        MyAPIGateway.Utilities.ShowNotification(V.Ship + ": " + a, 6000, "Red");
                        MyAPIGateway.Utilities.ShowMessage("Inventory", V.Ship + " ALERT: " + a);
                    }
                m_hudShown.RemoveWhere(x => !V.Alerts.Contains(x));
            }
            if (Cfg.Report && Cfg.ReportMinutes > 0)
            {
                long slot = (long)Math.Floor(Now / (Cfg.ReportMinutes * 60));
                if (m_reportSlot >= 0 && slot != m_reportSlot) PrintReport();
                m_reportSlot = slot;
            }
        }
        public void PrintReport()
        {
            Reports++;
            foreach (var l in L.Report(V.Ship, k => { double h; m_obs.TryGetValue(k, out h); return h; })) MyAPIGateway.Utilities.ShowMessage("Report", l);
        }

        // ------------------------------------------------------------ v0.6 stages
        /// Boxes with the same tag kept equally full.
        void Balance()
        {
            var mv = Plan.Balance(Boxes(i => i.K == Kind.Cargo), Vol, Whole, 15, 0.05);
            if (mv.Count > 0) Balances += Run(mv, "balance", 'S');
        }

        /// Battery charge low: refineries and assemblers off (not [NoAuto]); on again at PowerResume %. Only ours are switched on.
        void PowerGuard()
        {
            if (!m_pauseLoaded) LoadPaused();
            double cur = 0, max = 0; foreach (var b in m_bat) { cur += b.CurrentStoredPower; max += b.MaxStoredPower; }
            if (max <= 0) { m_powerNote = ""; if (m_paused.Count > 0) Resume("no working batteries"); return; }
            double pct = 100 * cur / max;
            bool want = Cfg.PowerGuard && Plan.PowerPause(m_paused.Count > 0, pct, Cfg.PowerLow, Cfg.PowerResume);
            if (want && m_paused.Count == 0)
            {
                foreach (var p in m_prod) if (p.Enabled && !Items.Has(p.CustomName ?? "", Items.DisassembleTag)) { p.Enabled = false; m_paused.Add(p.EntityId); }
                if (m_paused.Count > 0) { PowerPauses++; SavePaused(); Credit.Log("manager " + Id + " POWER GUARD: batteries " + pct.ToString("0") + "% < " + Cfg.PowerLow + "%: " + m_paused.Count + " refineries/assemblers switched off"); }
            }
            else if (!want && m_paused.Count > 0) Resume("batteries " + pct.ToString("0") + "%");
            m_powerNote = m_paused.Count > 0 ? "!POWER  batteries " + pct.ToString("0") + "%: " + m_paused.Count + " blocks off until " + Cfg.PowerResume + "%"
                : "POWER  batteries " + pct.ToString("0") + "% (" + m_bat.Count + "), production on";
        }
        void Resume(string why)
        {
            int n = 0;
            foreach (var id in m_paused) { var f = MyAPIGateway.Entities.GetEntityById(id) as IMyFunctionalBlock; if (f != null && !f.Closed && !f.Enabled) { f.Enabled = true; n++; } }
            Credit.Log("manager " + Id + " power guard: " + why + ": " + n + " of " + m_paused.Count + " blocks switched on again");
            m_paused.Clear(); SavePaused();
        }
        /// The list of blocks we switched off is kept in world storage, so a save while paused does not leave them off for good.
        void LoadPaused()
        {
            m_pauseLoaded = true;
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInWorldStorage(PowerFile, typeof(InventoryManager))) return;
                using (var r = MyAPIGateway.Utilities.ReadFileInWorldStorage(PowerFile, typeof(InventoryManager)))
                    foreach (var l in r.ReadToEnd().Split('\n')) { long id; if (long.TryParse(l.Trim(), out id)) m_paused.Add(id); }
                if (m_paused.Count > 0) Credit.Log("manager " + Id + " power guard: " + m_paused.Count + " paused blocks loaded");
            }
            catch (Exception e) { Credit.Log("manager " + Id + " power list load failed: " + e.Message); }
        }
        void SavePaused()
        {
            try { using (var w = MyAPIGateway.Utilities.WriteFileInWorldStorage(PowerFile, typeof(InventoryManager))) w.Write(string.Join("\n", m_paused)); }
            catch (Exception e) { Credit.Log("manager " + Id + " power list save failed: " + e.Message); }
        }

        /// [Locker] boxes are kept stocked from cargo; a player near one gets their list into their own inventory.
        static readonly List<IMyPlayer> s_players = new List<IMyPlayer>();
        void Lockers()
        {
            var lockers = new List<Inv>(); foreach (var i in m_inv) if (i.K == Kind.Locker && !i.Box.Locked) lockers.Add(i);
            if (lockers.Count == 0) return;
            s_players.Clear(); MyAPIGateway.Players.GetPlayers(s_players);
            var names = new List<string>(); foreach (var p in s_players) names.Add(p.DisplayName);
            var cargo = Boxes(i => i.K == Kind.Cargo);
            foreach (var lk in lockers)
            {
                string cd = lk.B.CustomData;
                var stock = LoadList.LockerStock(cd, names); if (stock.Count == 0) continue;
                var mv = Plan.Restock(stock, lk.Box.Items, cargo, new List<Box> { lk.Box }, Vol, Whole, 10, null);
                if (mv.Count > 0) Run(mv, "locker '" + lk.Box.Name + "' stock", 'K');
                foreach (var p in s_players)
                {
                    var ch = p.Character; if (ch == null || ch.IsDead) continue;
                    double reach = Cfg.LockerReach + lk.B.CubeGrid.GridSize * 0.5;
                    if (Vector3D.DistanceSquared(ch.WorldMatrix.Translation, lk.B.WorldMatrix.Translation) > reach * reach) continue;
                    if (!lk.B.HasPlayerAccess(p.IdentityId)) continue;
                    var ci = ch.GetInventory(0) as IMyInventory; if (ci == null) continue;
                    int id = m_inv.Count; var iv = Add(ref id, lk.B, ci, Kind.Character, false); iv.Box.Name = p.DisplayName; iv.B = null;
                    var list = LoadList.Locker(cd, p.DisplayName, null);
                    var give = Plan.Restock(list, iv.Box.Items, new List<Box> { lk.Box }, new List<Box> { iv.Box }, Vol, Whole, 10, null);
                    if (give.Count > 0) { int ok = Run(give, "locker '" + lk.Box.Name + "' -> " + p.DisplayName, 'K', false); LockerGives += ok; }
                }
            }
        }

        /// Which blocks with an inventory are not on the main conveyor network (game's own reachability test, per block).
        void ConveyorCheck()
        {
            var reps = new List<IMyInventory>(); var groups = new List<List<IMyTerminalBlock>>(); var seen = new HashSet<long>();
            var order = new List<Inv>(); foreach (var i in m_inv) if (i.K == Kind.Cargo) order.Add(i);
            foreach (var i in m_inv) if (i.K != Kind.Cargo && i.K != Kind.ShipCargo && i.K != Kind.ShipSource && i.K != Kind.Character && i.B != null) order.Add(i);
            int calls = 0;
            foreach (var i in order)
            {
                if (!seen.Add(i.B.EntityId) || seen.Count > 300) continue;
                int g = -1;
                for (int k = 0; k < reps.Count && g < 0; k++) { calls++; if (((IngameInv)reps[k]).IsConnectedTo(i.I)) g = k; }
                if (g < 0) { reps.Add(i.I); groups.Add(new List<IMyTerminalBlock>()); g = groups.Count - 1; }
                groups[g].Add(i.B);
            }
            Disconnected.Clear(); int main = -1;
            for (int k = 0; k < groups.Count; k++) if (main < 0 || groups[k].Count > groups[main].Count) main = k;
            for (int k = 0; k < groups.Count; k++) if (k != main) Disconnected.AddRange(groups[k]);
            m_networks = groups.Count; m_networkBlocks = main >= 0 ? groups[main].Count : 0;
            if (Disconnected.Count > 0 && m_cycle % 120 == 2) Credit.Log("manager " + Id + " conveyors: " + Disconnected.Count + " block(s) not on the main network (" + groups.Count + " networks, " + calls + " checks): " + Names(Disconnected, 5));
        }
        static string Names(List<IMyTerminalBlock> l, int n) { var o = new List<string>(); for (int i = 0; i < l.Count && i < n; i++) o.Add(l[i].CustomName); return string.Join(", ", o) + (l.Count > n ? " (+" + (l.Count - n) + ")" : ""); }

        /// "/hinv export": the ledger as CSV in this world's storage folder.
        public string Export()
        {
            string f = "ledger_" + Block.EntityId + ".csv";
            using (var w = MyAPIGateway.Utilities.WriteFileInWorldStorage(f, typeof(InventoryManager))) w.Write(L.Csv(k => { double h; m_obs.TryGetValue(k, out h); return h; }));
            return f;
        }

        /// Blocks that hold an item matching the text (for the find highlight).
        public List<IMyTerminalBlock> FindBlocks(string term)
        {
            var o = new List<IMyTerminalBlock>(); term = term.ToLowerInvariant();
            foreach (var i in m_inv)
            {
                if (i.B == null || o.Contains(i.B)) continue;
                foreach (var kv in i.Box.Items) if (Items.Display(kv.Key).ToLowerInvariant().Contains(term) || kv.Key.ToLowerInvariant().Contains(term)) { o.Add(i.B); break; }
            }
            return o;
        }

        static void AddParts(Dictionary<string, double> b, MyCubeBlockDefinition cb, int count)
        {
            if (cb == null || cb.Components == null) return;
            foreach (var c in cb.Components)
            {
                if (c.Definition == null) continue;
                string k = Items.Key(c.Definition.Id.TypeId.ToString(), c.Definition.Id.SubtypeName);
                double a; b.TryGetValue(k, out a); b[k] = a + (double)c.Count * count;
            }
        }

        /// Items above their [Max] (never below the stock-level target) go into the [Disassemble] assembler and are queued there.
        void Disassemble()
        {
            m_disNote = "";
            if (Cfg.Max.Count == 0 || m_dis.Count == 0) return;
            var d = m_dis[0];
            if (d.Mode != Sandbox.ModAPI.Ingame.MyAssemblerMode.Disassembly)
            {
                if (!d.IsQueueEmpty) { m_disNote = "!DISASSEMBLY waits: '" + d.CustomName + "' still has a queue"; return; }
                // measured: set_Mode -> RequestDisassembleEnabled (a request; the change lands later), and the switch swaps
                // the queue aside (SwapQueue), so the assembly queue must be empty first or it would wait unseen
                d.Mode = Sandbox.ModAPI.Ingame.MyAssemblerMode.Disassembly;
                Credit.Log("manager " + Id + ": '" + d.CustomName + "' set to disassembly mode");
                m_disNote = "DISASSEMBLY  switching '" + d.CustomName + "' to disassembly"; return;
            }
            Inv dout = null; foreach (var i in m_inv) if (i.B == d && i.K == Kind.Disasm) dout = i;
            if (dout == null) return;
            var surplus = Plan.Surplus(Plan.SafeMax(Cfg.Max, m_keep), m_stock, m_disq);
            int n = 0; double t = Now;
            foreach (var kv in surplus)
            {
                if (n >= 5) break;
                var bp = Bp(kv.Key); if (bp == null || !d.CanUseBlueprint(bp)) continue;
                double per = 1; foreach (var r in bp.Results) if (Items.Key(r.Id.TypeId.ToString(), r.Id.SubtypeName) == kv.Key) per = Math.Max(1e-6, (double)r.Amount);
                double want = Math.Floor(kv.Value / per) * per; if (want < per) continue;
                double before = Have(dout.I, kv.Key);
                foreach (var src in m_inv)
                {
                    if (src.K != Kind.Cargo || src.Box.Locked) continue;
                    double a; if (!src.Box.Items.TryGetValue(kv.Key, out a) || a <= 0) continue;
                    double moved = Have(dout.I, kv.Key) - before; if (moved >= want) break;
                    double fit = Math.Floor(dout.Box.Free / Math.Max(Vol(kv.Key), 1e-9)); if (fit < 1) break;
                    var m = new Move { From = src.Box.Id, To = dout.Box.Id, Key = kv.Key, Amount = Math.Min(Math.Min(a, want - moved), fit) };
                    if (Do(m)) dout.Box.Free -= m.Amount * Vol(kv.Key);
                }
                double got = Have(dout.I, kv.Key) - before;
                double runs = Math.Floor(got / per);
                if (runs < 1) continue;
                d.AddQueueItem(bp, (MyFixedPoint)runs);
                L.Add(t, 'D', kv.Key, runs * per, "cargo", d.CustomName); n++; TotalDisassembled += (int)(runs * per);
                Credit.Log("manager " + Id + " disassembly: " + (runs * per) + " " + Items.Display(kv.Key) + " (surplus " + kv.Value + ") queued on '" + d.CustomName + "'");
            }
            double qd = 0; foreach (var kv in m_disq) qd += kv.Value;
            m_disNote = "DISASSEMBLY  " + (surplus.Count == 0 ? "nothing above [Max]" : surplus.Count + " item type(s) above [Max]") + (qd > 0 ? ", " + Layout.Count(qd) + " in queue" : "");
        }

        static double Have(IMyInventory inv, string key) { double h = 0; foreach (var it in ItemsOf(inv)) if (KeyOf(it) == key) h += (double)it.Amount; return h; }

        /// Alerts: lights named [Alert] on (red, blinking) while any alert is up; sound blocks named [Alert] play when a new one starts.
        void ApplyAlerts()
        {
            string key = Cfg.Alerts && V.Alerts.Count > 0 ? string.Join("|", V.Alerts) : "";
            bool on = key.Length > 0;
            foreach (var l in m_alertLights)
            {
                if (l.Enabled != on) l.Enabled = on;
                if (on) { if (l.Color != Color.Red) l.Color = Color.Red; if (l.BlinkIntervalSeconds != 1f) { l.BlinkIntervalSeconds = 1f; l.BlinkLength = 50f; } }
            }
            if (on && key != m_alertKey && (m_alertKey.Length == 0 || !m_alertKey.Contains(V.Alerts[0])))
            {
                AlertsRaised++;
                foreach (var sd in m_alertSounds) { try { sd.Play(); } catch { } }
                Credit.Log("manager " + Id + " ALERT: " + string.Join("; ", V.Alerts) + " (" + m_alertLights.Count + " light(s), " + m_alertSounds.Count + " sound block(s))");
            }
            if (!on && m_alertKey.Length > 0) Credit.Log("manager " + Id + " alerts cleared");
            m_alertKey = key;
        }

        /// "/hinv find <text>": every inventory that holds an item whose name contains the text.
        public List<string> Find(string term)
        {
            var o = new List<string>(); term = term.ToLowerInvariant();
            foreach (var i in m_inv)
                foreach (var kv in i.Box.Items)
                    if (Items.Display(kv.Key).ToLowerInvariant().Contains(term) || kv.Key.ToLowerInvariant().Contains(term))
                        o.Add(Items.Display(kv.Key) + ": " + (Whole(kv.Key) ? Layout.Count(kv.Value) : Layout.Kg(kv.Value)) + " in '" + i.Box.Name + "'");
            return o;
        }

        // ------------------------------------------------------------ view (screens, detail panel)
        void FillView()
        {
            V.Ship = Block.CubeGrid.DisplayName;
            V.CargoUsed = 0; V.CargoMax = 0;
            for (int i = 0; i < V.CatAmount.Length; i++) { V.CatAmount[i] = 0; V.CatHasBox[i] = false; }
            foreach (var i in m_inv) if (i.K == Kind.Cargo)
                {
                    var ii = (IngameInv)i.I; V.CargoUsed += (double)ii.CurrentVolume; V.CargoMax += (double)ii.MaxVolume;
                    foreach (var t in i.Box.Tags) V.CatHasBox[(int)t] = true;
                }
            foreach (var kv in m_stock) V.CatAmount[(int)Items.CatOf(kv.Key)] += kv.Value;
            V.Quotas.Clear();
            foreach (var q in m_keep)
            {
                double h, qd; m_stock.TryGetValue(q.Key, out h); m_queued.TryGetValue(q.Key, out qd);
                V.Quotas.Add(new View.Row { Name = Items.SubOf(q.Key), Key = q.Key, Have = h, Target = q.Value, Queued = qd });
            }
            V.Refineries.Clear();
            foreach (var i in m_inv) if (i.K == Kind.Refinery)
                {
                    var items = ItemsOf(i.I); var ii = (IngameInv)i.I;
                    V.Refineries.Add(new View.Row { Name = i.Box.Name, Text = items.Count > 0 ? items[0].Type.SubtypeId : "", Have = (double)ii.MaxVolume > 0 ? 100.0 * (double)ii.CurrentVolume / (double)ii.MaxVolume : 0 });
                }
            V.Reactors.Clear();
            foreach (var i in m_inv) if (i.K == Kind.Reactor)
                {
                    double h = 0; foreach (var kv in i.Box.Items) h += kv.Value;
                    V.Reactors.Add(new View.Row { Name = i.Box.Name, Have = h, Target = i.B.CubeGrid.GridSizeEnum == MyCubeSize.Large ? Cfg.FuelLarge : Cfg.FuelSmall });
                }
            // ledger page
            V.Ledger.Clear(); V.Events.Clear(); V.LedgerHours = L.WindowHours; V.LedgerServer = Session.IsServer;
            foreach (var k in L.Busiest(8))
            {
                double i, o, h; L.Rate(k, out i, out o); m_obs.TryGetValue(k, out h);
                V.Ledger.Add(new View.Row { Name = Items.Display(k), Have = h, Target = i, Queued = o, Text = Layout.Hours(Ledger.Lasts(h, i, o)) });
            }
            double now = Now;
            for (int e = L.Events.Count - 1; e >= 0 && V.Events.Count < 8; e--) V.Events.Add(Layout.Ago(now - L.Events[e].T) + "  " + L.Events[e].Text());
            V.FuelLasts = "";
            if (m_rea.Count > 0)
            {
                string fk = FuelKey(m_rea[0]); double fi, fo, fh = 0;
                if (fk != null) { m_stock.TryGetValue(fk, out fh); V.FuelLasts = L.Rate(fk, out fi, out fo) ? Layout.Hours(Ledger.Lasts(fh, fi, fo)) : "measuring"; }
            }
            // multiplayer client: the server's ledger page replaces this machine's own, while it is fresh (60 s)
            if (!Session.IsServer && m_remoteLedger != null && DateTime.UtcNow.Ticks - m_remoteAt < 60 * TimeSpan.TicksPerSecond) V.ApplyLedgerWire(m_remoteLedger);
            if (Session.IsServer && Active && m_cycle % 5 == 0) Session.SendLedger(Block.EntityId, V.LedgerWire());
            V.Assemblers = m_asm.Count; V.AssemblersBusy = 0; foreach (var a in m_asm) if (!a.IsQueueEmpty) V.AssemblersBusy++;
            // missing ingots: every machine works it out (the server also uses it to hold orders back)
            V.Needs.Clear();
            if (Cfg.Quotas && m_asm.Count > 0) { var nd = new List<string>(); Plan.QueueWithMaterials(m_keep, m_stock, m_queued, m_asm.Count, (a, key) => { var bp = Bp(key); return bp != null && m_asm[a].CanUseBlueprint(bp); }, Cfg.QueueBatch, PerUnit, nd); V.Needs.AddRange(nd); }
            // PRODUCTION page extras: build list, disassembly, docked ships
            V.Extra.Clear();
            if (Cfg.BuildList && m_proj.Count > 0) V.Extra.Add("BUILD LIST  " + m_buildBlocks + " blocks left, " + m_proj.Count + " projector" + (m_proj.Count == 1 ? "" : "s") + ", " + m_build.Count + " part types");
            if (m_disNote.Length > 0) V.Extra.Add(m_disNote);
            foreach (var sh in m_ships)
            {
                string n; m_shipNote.TryGetValue(sh.Key, out n);
                V.Extra.Add((n != null && n.StartsWith("!") ? "!" : "") + "DOCKED " + Layout.Trim(sh.Name, 16) + "  " + (n != null ? n.TrimStart('!') : sh.Boxes + " box(es)" + (sh.LoadText != null ? ", [Load] list" : "") + (sh.NoUnload ? ", [NoUnload]" : "")));
            }
            // PLAN page: gas rows, then the text (View.FillPlan, PURE)
            V.Gas.Clear();
            if (Cfg.Gas)
            {
                var cap = new Dictionary<string, double>(); var have = new Dictionary<string, double>();
                foreach (var t in m_gasTanks) { string k = GasKey(t); if (k == null) continue; double a; cap.TryGetValue(k, out a); cap[k] = a + t.Capacity; have.TryGetValue(k, out a); have[k] = a + t.Capacity * t.FilledRatio; }
                foreach (var kv in cap)
                {
                    double gi, go; string lasts = L.Rate(kv.Key, out gi, out go) ? Layout.Hours(Ledger.Lasts(have[kv.Key], gi, go)) : "measuring";
                    V.Gas.Add(new View.Row { Name = Items.SubOf(kv.Key).ToUpperInvariant(), Key = kv.Key, Have = have[kv.Key], Target = kv.Value, Text = lasts });
                }
            }
            double bc = 0, bm = 0; foreach (var b in m_bat) { bc += b.CurrentStoredPower; bm += b.MaxStoredPower; }
            var cut = new List<string>(); foreach (var b in Disconnected) cut.Add(b.CustomName);
            var lifeProblems = new List<string>(); string life = LifeSupport(lifeProblems);
            V.FillPlan(m_bill, m_buildBlocks, m_proj.Count, Cfg.Gas, bm > 0 ? 100 * bc / bm : -1, m_bat.Count, m_paused.Count, Cfg.PowerGuard, Cfg.PowerLow, Cfg.PowerResume, m_networks, m_networkBlocks, cut, life, m_iceNote);
            FillBases(); FillStats();
            // GRAPH page: uranium, gas, then the busiest items (stock a minute apart, the last hour)
            var gk = new List<string>(); if (m_rea.Count > 0) { string fk = FuelKey(m_rea[0]); if (fk != null) gk.Add(fk); }
            foreach (var g in V.Gas) gk.Add(g.Key);
            V.FillGraphs(L, gk, Whole);
            V.GraphPick = m_cycle / 5 / Layout.Pages;
            // alerts
            V.Alerts.Clear();
            if (Cfg.Alerts)
            {
                if (V.CargoMax > 0 && 100.0 * V.CargoUsed / V.CargoMax >= Cfg.CargoAlert) V.Alerts.Add("CARGO " + Layout.Pct(V.CargoUsed / V.CargoMax) + " FULL");
                double fh;
                if (V.FuelLasts.EndsWith("h") && double.TryParse(V.FuelLasts.TrimEnd('h'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out fh) && fh < Cfg.FuelAlertHours) V.Alerts.Add("URANIUM LASTS " + V.FuelLasts);
                foreach (var r in V.Reactors) if (r.Have <= 0) { V.Alerts.Add("REACTOR EMPTY: " + r.Name); break; }
                foreach (var g in V.Gas) if (g.Target > 0 && 100 * g.Have / g.Target < Cfg.GasAlert) V.Alerts.Add(g.Name + " " + Layout.Pct(g.Have / g.Target));
                if (m_paused.Count > 0) V.Alerts.Add("POWER LOW: production off");
                if (Disconnected.Count > 0) V.Alerts.Add("CONVEYORS: " + Disconnected.Count + " block(s) cut off");
                V.Alerts.AddRange(lifeProblems);
                if (V.Needs.Count > 0) V.Alerts.Add("QUOTA WAITING: " + V.Needs[0] + (V.Needs.Count > 1 ? " (+" + (V.Needs.Count - 1) + ")" : ""));
            }
        }

        void Info(IMyTerminalBlock b, System.Text.StringBuilder sb)
        {
            sb.Append(Credit.Banner()).Append('\n');
            sb.Append("State: ").Append(V.State).Append(V.Note.Length > 0 ? " (" + V.Note + ")" : "").Append('\n');
            sb.Append("Ship: ").Append(Grids.Count).Append(" grid(s), ").Append(m_inv.Count).Append(" inventories\n");
            sb.Append("Assemblers ").Append(m_asm.Count).Append(", refineries ").Append(m_ref.Count).Append(", reactors ").Append(m_rea.Count).Append(", [Inventory] screens ").Append(m_screens.Count).Append('\n');
            sb.Append("Last cycle: moved ").Append(V.Moves).Append(", queued ").Append(V.Orders).Append(", blocked ").Append(V.Blocked).Append('\n');
            sb.Append("Features: ").Append(Cfg.Sort ? "sort " : "").Append(Cfg.Quotas ? "quotas " : "").Append(Cfg.Refineries ? "refineries " : "").Append(Cfg.Reactors ? "reactors " : "").Append(Cfg.Ice ? "ice " : "").Append(Cfg.Ammo ? "ammo " : "").Append(Cfg.Bottles ? "bottles " : "").Append(Cfg.Gravel ? "gravel " : "").Append(Cfg.Alerts ? "alerts " : "").Append(Cfg.Unload ? "unload " : "").Append(Cfg.Restock ? "restock " : "").Append(Cfg.BuildList ? "buildlist " : "").Append(Cfg.Disassemble ? "disassemble " : "").Append(Cfg.Locker ? "locker " : "").Append(Cfg.WelderFeed ? "welderfeed " : "").Append(Cfg.PowerGuard ? "powerguard " : "").Append(Cfg.Balance ? "balance " : "").Append(Cfg.Gas ? "gas " : "").Append(Cfg.Screens ? "screens" : "").Append('\n');
            sb.Append("Docked ships: ").Append(m_ships.Count).Append(", projectors: ").Append(m_proj.Count).Append(" (").Append(m_buildBlocks).Append(" blocks left), disassemblers: ").Append(m_dis.Count).Append('\n');
            foreach (var e in V.Extra) sb.Append("  ").Append(e.TrimStart('!')).Append('\n');
            sb.Append("Ledger: ").Append(L.Events.Count).Append(" events, ").Append(L.In.Count + L.Out.Count).Append(" item totals, rates over ").Append((L.WindowHours * 60).ToString("0")).Append(" min").Append(Session.IsServer ? "" : " (this machine only)").Append('\n');
            if (Cfg.Problems.Count > 0) sb.Append("Custom Data problems: ").Append(string.Join("; ", Cfg.Problems)).Append('\n');
            if (m_errors > 0) sb.Append("Errors: ").Append(m_errors).Append(" (last: ").Append(m_lastErr).Append(")\n");
            if (V.Alerts.Count > 0) sb.Append("ALERTS: ").Append(string.Join("; ", V.Alerts)).Append('\n');
            sb.Append("Tags: [Ore] [Ice] [Ingot] [Component] [Tool] [Ammo] [Bottle] [Misc] [Gravel] on cargo; [Lock] = never touched; [NoAuto] on assemblers, refineries, reactors, generators, tanks, guns; [Inventory] on screens; [Alert] on lights and sound blocks; [Eject] on connectors; [NoUnload] on a docking connector; [Disassemble] on one assembler; [NoAuto] on a projector = not in the build list; [Locker] on a cargo box.\n");
            foreach (var p in V.Plan) if (p != "#GAS") sb.Append(p.StartsWith("#") ? "" : "  ").Append(p.TrimStart('#', '!')).Append('\n');
        }
    }

    /// Blocks the mod switched off (power guard, ice saver): kept in world storage so a save while off does not leave
    /// them off for good. Only these are switched on again.
    class OffList
    {
        readonly string m_name; public readonly List<long> Ids = new List<long>(); public bool Loaded;
        public OffList(string name) { m_name = name; }
        string File(long id) { return m_name + "_" + id + ".txt"; }
        public void Load(long owner)
        {
            Loaded = true;
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInWorldStorage(File(owner), typeof(InventoryManager))) return;
                using (var r = MyAPIGateway.Utilities.ReadFileInWorldStorage(File(owner), typeof(InventoryManager)))
                    foreach (var l in r.ReadToEnd().Split('\n')) { long x; if (long.TryParse(l.Trim(), out x)) Ids.Add(x); }
            }
            catch (Exception e) { Credit.Log(m_name + " list load failed: " + e.Message); }
        }
        public void Save(long owner)
        {
            try { using (var w = MyAPIGateway.Utilities.WriteFileInWorldStorage(File(owner), typeof(InventoryManager))) w.Write(string.Join("\n", Ids)); }
            catch (Exception e) { Credit.Log(m_name + " list save failed: " + e.Message); }
        }
        public int SwitchOn()
        {
            int n = 0; foreach (var id in Ids) { var f = MyAPIGateway.Entities.GetEntityById(id) as IMyFunctionalBlock; if (f != null && !f.Closed && !f.Enabled) { f.Enabled = true; n++; } }
            Ids.Clear(); return n;
        }
    }
}
