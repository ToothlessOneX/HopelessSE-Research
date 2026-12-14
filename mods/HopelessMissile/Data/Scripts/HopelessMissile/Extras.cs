// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// 0.9.0 additions: self-test, presets, friendly-fire guard, fire permission, sound/light cues,
// rearm parts check, and the "board" (last fire / flight report / parts, shown on the launcher app).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessMissile
{
    public enum FireAccess { BlockAccess = 0, OwnerOnly = 1, FactionOnly = 2 }

    // ---------------------------------------------------------------- self-test (server)
    public static class SelfTest
    {
        /// Static check of the missile's own blocks. Nothing moves, nothing arms.
        public static string Run(MissileController c, out int bad, out int total, List<string> details)
        {
            bad = 0; total = 0; details.Clear();
            var nm = NestMap.For(c.Block.CubeGrid, true);
            var part = nm.G.Part(c.Block.EntityId);
            int h2Tanks = 0; bool h2Thr = false;
            for (int k = 0; k < nm.Blocks.Count; k++)
            {
                int r = nm.G.Region[k]; if (r < 0 || !part.Contains(r)) continue;
                var fb = nm.Blocks[k].FatBlock as IMyTerminalBlock; if (fb == null) continue;
                string why = null;
                var func = fb as IMyFunctionalBlock;
                if (fb is IMyThrust || fb is IMyGyro || fb is IMyWarhead || fb is IMyCameraBlock || fb is IMyGasTank || fb is IMyBatteryBlock)
                {
                    total++;
                    if (!fb.IsFunctional) why = "damaged";
                    else if (func != null && !func.Enabled) why = "turned off";
                    else if (fb is IMyThrust && ((IMyThrust)fb).MaxEffectiveThrust <= 0) why = "no thrust here (wrong environment)";
                    else if (fb is IMyWarhead && ((IMyWarhead)fb).IsArmed) why = "ARMED ON THE PAD";
                    else if (fb is IMyGasTank)
                    {
                        var t = (IMyGasTank)fb;
                        if (RangeGather.HoldsH2(t)) { h2Tanks++; if (t.Stockpile) why = "stockpile on (will not feed)"; else if (t.FilledRatio < 0.05) why = "empty"; }
                    }
                    else if (fb is IMyBatteryBlock)
                    {
                        var b = (IMyBatteryBlock)fb;
                        if (b.ChargeMode == Sandbox.ModAPI.Ingame.ChargeMode.Recharge) why = "recharge only (will not feed)";
                        else if (b.MaxStoredPower > 0 && b.CurrentStoredPower / b.MaxStoredPower < 0.05) why = "charge below 5%";
                    }
                    if (fb is IMyThrust)
                    {
                        var d = MyDefinitionManager.Static.GetCubeBlockDefinition(fb.BlockDefinition) as MyThrustDefinition;
                        if (d != null && d.FuelConverter != null && d.FuelConverter.FuelId.SubtypeName == "Hydrogen") h2Thr = true;
                    }
                }
                if (why != null) { bad++; details.Add("'" + fb.CustomName + "' " + why); }
            }
            if (h2Thr && h2Tanks == 0) { bad++; details.Add("hydrogen thrusters but no hydrogen tank on the missile"); }
            if (!c.Block.IsWorking) { bad++; details.Add("controller not working"); }
            if (bad == 0) return "SELF-TEST OK: " + total + " blocks";
            return "SELF-TEST " + bad + " BAD: " + string.Join("; ", details);
        }
    }

    // ---------------------------------------------------------------- presets (each player, local storage)
    public static class Presets
    {
        public const int Slots = 4;
        const string File = "presets.txt";
        static string[] s_slots;

        static void Load()
        {
            if (s_slots != null) return;
            s_slots = new string[Slots];
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInLocalStorage(File, typeof(Presets))) return;
                using (var r = MyAPIGateway.Utilities.ReadFileInLocalStorage(File, typeof(Presets)))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        int tab = line.IndexOf('\t'); int i;
                        if (tab > 0 && int.TryParse(line.Substring(0, tab), out i) && i >= 0 && i < Slots) s_slots[i] = line.Substring(tab + 1);
                    }
                }
            }
            catch (Exception e) { Credit.Log("presets: could not read: " + e.Message); }
        }

        public static string Get(int i) { Load(); return i >= 0 && i < Slots ? s_slots[i] : null; }

        public static void Set(int i, string settings)
        {
            Load(); if (i < 0 || i >= Slots) return;
            s_slots[i] = settings.Replace("\n", " ");
            try
            {
                using (var w = MyAPIGateway.Utilities.WriteFileInLocalStorage(File, typeof(Presets)))
                {
                    w.WriteLine("# Hopeless Missile presets: slot, then the controller settings");
                    for (int k = 0; k < Slots; k++) if (s_slots[k] != null) w.WriteLine(k + "\t" + s_slots[k]);
                }
            }
            catch (Exception e) { Credit.Log("presets: could not write: " + e.Message); }
        }

        /// Short name for a preset, from its settings. PURE.
        public static string Describe(string settings)
        {
            if (string.IsNullOrEmpty(settings)) return "empty";
            var s = Settings.Parse(settings);
            var sb = new StringBuilder();
            sb.Append(s.Mode == TargetMode.GpsNeighbourhood ? "GPS " + (s.Radius >= 1000 ? (s.Radius / 1000).ToString("0.#") + "km" : s.Radius.ToString("0") + "m") : "HOST");
            sb.Append(" N").Append(s.NavN.ToString("0.#")).Append('/').Append(s["TermNav"].ToString("0.#"));
            sb.Append(" F").Append(s.FuseDist.ToString("0"));
            if (s.Aim != AimAt.Center) sb.Append(' ').Append(TouchUi.AimName(s.Aim));
            if (!s.AutoLaunch) sb.Append(" MAN");
            return sb.ToString();
        }
    }

    // ---------------------------------------------------------------- friendly-fire guard (server)
    public static class FriendlyGuard
    {
        static readonly List<IHitInfo> s_hits = new List<IHitInfo>();

        static bool Friendly(MissileController c, IMyEntity e, out string name)
        {
            name = e.DisplayName;
            var g = e as IMyCubeGrid;
            if (g != null)
            {
                foreach (var o in g.BigOwners)
                {
                    var rel = c.Block.GetUserRelationToOwner(o);
                    if (rel == VRage.Game.MyRelationsBetweenPlayerAndBlock.Owner || rel == VRage.Game.MyRelationsBetweenPlayerAndBlock.FactionShare || rel == VRage.Game.MyRelationsBetweenPlayerAndBlock.Friends) return true;
                }
                return false;
            }
            var ch = e as IMyCharacter;
            if (ch != null)
            {
                var p = MyAPIGateway.Players.GetPlayerControllingEntity(ch);
                if (p == null) return false;
                name = "player " + p.DisplayName;
                var rel = c.Block.GetUserRelationToOwner(p.IdentityId);
                return rel == VRage.Game.MyRelationsBetweenPlayerAndBlock.Owner || rel == VRage.Game.MyRelationsBetweenPlayerAndBlock.FactionShare || rel == VRage.Game.MyRelationsBetweenPlayerAndBlock.Friends;
            }
            return false;
        }

        /// Null when the way out is clear; else why the launch is refused. Checks the first 400 m along the
        /// missile's nose and the straight line to its target (up to 3 km). The launch construct itself is
        /// not checked (it is the launcher).
        public static string Check(MissileController c, Vector3D? target)
        {
            var own = new List<IMyCubeGrid>();
            MyAPIGateway.GridGroups.GetGroup(c.Block.CubeGrid, GridLinkTypeEnum.Physical, own);
            Vector3D from = c.Block.GetPosition();
            double r = 0; foreach (var g in own) r = Math.Max(r, g.WorldVolume.Radius + Vector3D.Distance(g.WorldVolume.Center, from));
            var lines = new List<Vector3D>();
            lines.Add(c.Block.WorldMatrix.Forward);
            if (target.HasValue && Vector3D.DistanceSquared(target.Value, from) > 1) lines.Add(Vector3D.Normalize(target.Value - from));
            for (int i = 0; i < lines.Count; i++)
            {
                double len = i == 0 ? 400 : Math.Min(3000, Vector3D.Distance(from, target.Value));
                s_hits.Clear();
                MyAPIGateway.Physics.CastRay(from, from + lines[i] * (r + len), s_hits);
                foreach (var h in s_hits)
                {
                    var e = h.HitEntity != null ? h.HitEntity.GetTopMostParent() : null;
                    if (e == null || own.Contains(e as IMyCubeGrid)) continue;
                    string name;
                    if (Friendly(c, e, out name)) return "friendly " + name + " " + Vector3D.Distance(from, h.Position).ToString("0") + " m " + (i == 0 ? "ahead of the nose" : "on the line to the target");
                }
            }
            return null;
        }

        /// Fire permission. requester 0 = a script or the game (always allowed).
        public static bool MayFire(MissileController c, long requester, out string why)
        {
            why = null;
            if (requester == 0) return true;
            var rel = c.Block.GetUserRelationToOwner(requester);
            switch (c.S.Access)
            {
                case FireAccess.OwnerOnly:
                    if (requester == c.Block.OwnerId) return true;
                    why = "owner only"; return false;
                case FireAccess.FactionOnly:
                    if (rel == VRage.Game.MyRelationsBetweenPlayerAndBlock.Owner || rel == VRage.Game.MyRelationsBetweenPlayerAndBlock.FactionShare) return true;
                    why = "faction only"; return false;
                default:
                    if (c.Block.HasPlayerAccess(requester)) return true;
                    why = "no access"; return false;
            }
        }
    }

    // ---------------------------------------------------------------- sound and light cues
    public static class Fx
    {
        public const string LaunchTag = "[Launch FX]", ReadyTag = "[Ready FX]", ConfirmTag = "[Confirm FX]";
        class Blink { public IMyLightingBlock L; public float Interval, Length, Offset; public int Until; }
        static readonly List<Blink> s_blinks = new List<Blink>();
        static readonly List<IMyCubeGrid> s_g = new List<IMyCubeGrid>();
        static readonly List<IMySlimBlock> s_b = new List<IMySlimBlock>();
        public static int Plays, Flashes;

        static void Each(IMyCubeGrid grid, string tag, Action<IMyTerminalBlock> act)
        {
            if (grid == null) return;
            s_g.Clear(); MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Physical, s_g);
            foreach (var g in s_g)
            {
                s_b.Clear();
                g.GetBlocks(s_b, x => x.FatBlock is IMyTerminalBlock && ((IMyTerminalBlock)x.FatBlock).CustomName.Contains(tag));
                foreach (var x in s_b) act((IMyTerminalBlock)x.FatBlock);
            }
            s_b.Clear();
        }

        /// Server: sound blocks play their selected sound, lights blink for 3 s.
        /// Our own sounds (Data/Audio_HopelessMissile.sbc): HM_Confirm, HM_Launch, HM_Ready.
        /// Server: everyone near the position hears it. Local: only this machine.
        public static void Sound(string name, Vector3D at, bool local)
        {
            if (!Config.Sounds) return;
            try
            {
                if (local) Sandbox.Game.MyVisualScriptLogicProvider.PlaySingleSoundAtPositionLocal(name, at);
                else Sandbox.Game.MyVisualScriptLogicProvider.PlaySingleSoundAtPosition(name, at);
            }
            catch (Exception e) { Credit.Log("sound " + name + " failed: " + e.Message); }
        }

        public static void Cue(IMyCubeGrid grid, string tag, int tick)
        {
            Each(grid, tag, b =>
            {
                var snd = b as SpaceEngineers.Game.ModAPI.IMySoundBlock;
                if (snd != null && snd.IsWorking) { snd.Play(); Plays++; return; }
                var l = b as IMyLightingBlock;
                if (l != null && l.IsWorking)
                {
                    foreach (var k in s_blinks) if (k.L == l) { k.Until = tick + 180; return; }
                    s_blinks.Add(new Blink { L = l, Interval = l.BlinkIntervalSeconds, Length = l.BlinkLength, Offset = l.BlinkOffset, Until = tick + 180 });
                    l.BlinkIntervalSeconds = 0.4f; l.BlinkLength = 50f; l.BlinkOffset = 0f; Flashes++;
                }
            });
        }

        /// Client: the confirm beep, heard by the player who tapped.
        public static void LocalBeep(IMyCubeGrid grid, Vector3D at)
        {
            Sound("HM_Confirm", at, true);
            Each(grid, ConfirmTag, b => { var snd = b as SpaceEngineers.Game.ModAPI.IMySoundBlock; if (snd != null && snd.IsWorking) snd.Play(); });
        }

        /// Server: put the lights back as they were.
        public static void Tick(int tick)
        {
            for (int i = s_blinks.Count - 1; i >= 0; i--)
            {
                var k = s_blinks[i];
                if (tick < k.Until && !k.L.Closed) continue;
                if (!k.L.Closed) { k.L.BlinkIntervalSeconds = k.Interval; k.L.BlinkLength = k.Length; k.L.BlinkOffset = k.Offset; }
                s_blinks.RemoveAt(i);
            }
        }

        public static void Clear() { s_blinks.Clear(); }
    }

    // ---------------------------------------------------------------- board: last event and parts per construct
    public static class Board
    {
        public const int Event = 0, Parts = 1, Track = 2;
        class Note { public string Text; public DateTime At, Local; }
        public struct Entry { public string Text; public DateTime Local; }
        public const int HistoryMax = 10;
        static readonly Dictionary<long, List<Note>> s_hist = new Dictionary<long, List<Note>>();
        static readonly Dictionary<long, Note>[] s_notes = { new Dictionary<long, Note>(), new Dictionary<long, Note>(), new Dictionary<long, Note>() };

        public static void Clear() { foreach (var n in s_notes) n.Clear(); s_hist.Clear(); }

        /// Any machine: store. The server also sends it to everyone.
        public static void Put(int kind, long gridId, string text, bool fromNetwork)
        {
            if (gridId == 0) return;
            var note = new Note { Text = text, At = DateTime.UtcNow, Local = DateTime.Now };
            s_notes[kind][gridId] = note;
            if (kind == Track)
            {
                List<Note> h; if (!s_hist.TryGetValue(gridId, out h)) { h = new List<Note>(); s_hist[gridId] = h; }
                h.Add(note); if (h.Count > HistoryMax) h.RemoveAt(0);
            }
            if (!fromNetwork && MissileSession.Instance != null) MissileSession.Instance.SendBoard(kind, gridId, text);
        }

        /// Flight tracks of the grids in the set, newest first, at most HistoryMax. Since this machine joined.
        public static void History(ICollection<long> grids, List<Entry> o)
        {
            o.Clear(); var all = new List<Note>();
            foreach (var id in grids) { List<Note> h; if (s_hist.TryGetValue(id, out h)) all.AddRange(h); }
            all.Sort((a, b) => b.At.CompareTo(a.At));
            for (int i = 0; i < all.Count && i < HistoryMax; i++) o.Add(new Entry { Text = all[i].Text, Local = all[i].Local });
        }

        /// Newest note for any grid in the set.
        public static string Get(int kind, ICollection<long> grids)
        {
            Note best = null;
            foreach (var id in grids) { Note n; if (s_notes[kind].TryGetValue(id, out n) && (best == null || n.At > best.At)) best = n; }
            return best != null ? best.Text : null;
        }
    }

    // ---------------------------------------------------------------- rearm parts check (server)
    public static class PartsCheck
    {
        static readonly List<VRage.Game.ModAPI.Ingame.MyInventoryItem> s_items = new List<VRage.Game.ModAPI.Ingame.MyInventoryItem>();
        static readonly List<IMySlimBlock> s_tmp = new List<IMySlimBlock>();

        static void AddComps(Dictionary<string, double> d, MyCubeBlockDefinition def, int n)
        {
            if (def == null) return;
            foreach (var comp in def.Components) { string k = comp.Definition.Id.SubtypeName; double v; d.TryGetValue(k, out v); d[k] = v + (double)comp.Count * n; }
        }

        /// Components in every inventory of the construct.
        public static Dictionary<string, double> Have(List<IMyCubeGrid> group)
        {
            var have = new Dictionary<string, double>();
            foreach (var g in group)
            {
                s_tmp.Clear(); g.GetBlocks(s_tmp, x => x.FatBlock != null && ((IMyEntity)x.FatBlock).HasInventory);
                foreach (var x in s_tmp)
                {
                    var ent = (IMyEntity)x.FatBlock;
                    for (int i = 0; i < ent.InventoryCount; i++)
                    {
                        s_items.Clear(); ent.GetInventory(i).GetItems(s_items);
                        foreach (var it in s_items)
                        {
                            if (it.Type.TypeId != "MyObjectBuilder_Component") continue;
                            double v; have.TryGetValue(it.Type.SubtypeId, out v); have[it.Type.SubtypeId] = v + (double)it.Amount;
                        }
                    }
                }
            }
            s_tmp.Clear();
            return have;
        }

        /// How many whole missiles the cargo can build after the current one. PURE.
        public static int Stock(Dictionary<string, double> perMissile, Dictionary<string, double> left)
        {
            int n = int.MaxValue;
            foreach (var kv in perMissile) { if (kv.Value <= 0) continue; double h; left.TryGetValue(kv.Key, out h); n = Math.Min(n, (int)Math.Floor(Math.Max(0, h) / kv.Value)); }
            return n == int.MaxValue ? 0 : n;
        }

        /// The [Rearm] projections: what the current build still needs, and how many more missiles the
        /// cargo holds parts for. alertBelow: warn when fewer than this many.
        public static string Run(List<IMyProjector> proj, List<IMyCubeGrid> group, int alertBelow, out int stock)
        {
            stock = 0;
            var need = new Dictionary<string, double>();
            var per = new Dictionary<string, double>();
            int blocks = 0;
            foreach (var p in proj)
            {
                if (p.Closed || !p.IsProjecting) continue;
                foreach (var kv in p.RemainingBlocksPerType) { var d = kv.Key as MyCubeBlockDefinition; if (d == null) continue; blocks += kv.Value; AddComps(need, d, kv.Value); }
                var pg = p.ProjectedGrid;
                if (pg != null) { s_tmp.Clear(); pg.GetBlocks(s_tmp); foreach (var b in s_tmp) AddComps(per, b.BlockDefinition as MyCubeBlockDefinition, 1); s_tmp.Clear(); }
            }
            var have = Have(group);
            // what is left in the cargo after the current build
            var left = new Dictionary<string, double>(have);
            var shortList = new List<string>();
            foreach (var kv in need)
            {
                double h; have.TryGetValue(kv.Key, out h);
                if (h < kv.Value) shortList.Add(((int)Math.Ceiling(kv.Value - h)) + " " + kv.Key);
                left[kv.Key] = h - kv.Value;
            }
            stock = per.Count > 0 ? Stock(per, left) : 0;
            string more = per.Count > 0 ? (stock < alertBelow ? "LOW: cargo for " + stock + " more" : "cargo for " + stock + " more") : "";
            if (shortList.Count > 0) { shortList.Sort(); return "SHORT: " + string.Join(", ", shortList) + (more.Length > 0 ? " | " + more : ""); }
            if (blocks == 0) return "REARM COMPLETE" + (more.Length > 0 ? " | " + more : "");
            return "PARTS OK for " + blocks + " block(s)" + (more.Length > 0 ? " | " + more : "");
        }
    }
}
