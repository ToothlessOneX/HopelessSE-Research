// Hopeless Battleship -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// SERVER LOGIC AND WIRE STATE. PURE: the session only moves bytes; every rule is here and tested offline.
// A player sends a command (one letter + text); the host changes the match and every player gets a
// personal view: their own fleet in full, the enemy only as shots and sunk ships.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HopelessBattleship
{
    public static class Cmd
    {
        public const char Join = 'J', Computer = 'C', Mode = 'M', Start = 'S', Place = 'P', Random = 'R', Clear = 'X', Ready = 'Y', Fire = 'F', NewGame = 'N', Hello = 'H', Guard = 'G';
    }

    /// What one player's screens need. PURE.
    public class ViewState
    {
        public Phase Phase; public ShotMode Mode; public int MySide = -1, Turn, Winner = -1, Level = -1;   // Level -1 = no computer
        public bool MyTurn, MissilesAvailable; public bool[] Ready = new bool[2];
        public string[] Names = { "", "" };
        public Fleet Mine = new Fleet(), Enemy = new Fleet();
        public string Event = "", Note = "";
        public int Afloat0, Afloat1;
        public long Rev;
        public long[] Grids = new long[10];

        static string Esc(string s) { return (s ?? "").Replace('\n', ' ').Replace('~', '-'); }

        public string Serialize()
        {
            var b = new StringBuilder();
            b.Append((int)Phase).Append('~').Append((int)Mode).Append('~').Append(MySide).Append('~').Append(Turn).Append('~').Append(Winner).Append('~').Append(Level).Append('~')
             .Append(MyTurn ? 1 : 0).Append('~').Append(MissilesAvailable ? 1 : 0).Append('~').Append(Ready[0] ? 1 : 0).Append(Ready[1] ? 1 : 0).Append('~')
             .Append(Esc(Names[0])).Append('~').Append(Esc(Names[1])).Append('~').Append(Mine.Serialize()).Append('~').Append(Enemy.Serialize()).Append('~')
             .Append(Esc(Event)).Append('~').Append(Esc(Note)).Append('~').Append(Afloat0).Append('~').Append(Afloat1).Append('~').Append(Rev).Append('~');
            for (int i = 0; i < 10; i++) b.Append(i > 0 ? "," : "").Append(Grids[i].ToString(CultureInfo.InvariantCulture));
            return b.ToString();
        }

        public static ViewState Parse(string s)
        {
            var v = new ViewState(); if (string.IsNullOrEmpty(s)) return v;
            var f = s.Split('~'); if (f.Length < 18) return v;
            int i;
            int.TryParse(f[0], out i); v.Phase = (Phase)i; int.TryParse(f[1], out i); v.Mode = (ShotMode)i;
            int.TryParse(f[2], out v.MySide); int.TryParse(f[3], out v.Turn); int.TryParse(f[4], out v.Winner); int.TryParse(f[5], out v.Level);
            v.MyTurn = f[6] == "1"; v.MissilesAvailable = f[7] == "1"; v.Ready[0] = f[8].Length > 0 && f[8][0] == '1'; v.Ready[1] = f[8].Length > 1 && f[8][1] == '1';
            v.Names[0] = f[9]; v.Names[1] = f[10]; v.Mine = Fleet.Parse(f[11]); v.Enemy = Fleet.Parse(f[12]); v.Event = f[13]; v.Note = f[14];
            int.TryParse(f[15], out v.Afloat0); int.TryParse(f[16], out v.Afloat1); long.TryParse(f[17], out v.Rev);
            if (f.Length > 18) { var g = f[18].Split(','); for (int gi = 0; gi < 10 && gi < g.Length; gi++) long.TryParse(g[gi], NumberStyles.Integer, CultureInfo.InvariantCulture, out v.Grids[gi]); }
            return v;
        }
    }

    public class Host
    {
        public Match M = new Match();
        public int Level = -1;                         // computer level when it plays RED, -1 none
        public bool MissilesAvailable;                 // HopelessMissile loaded (v0.4 uses it)
        public long Rev;                               // goes up on every change; clients redraw on it
        public readonly Dictionary<long, string> Names = new Dictionary<long, string>();
        public double ComputerAt = -1;                 // when the computer fires next (seconds)
        public const double ComputerDelay = 2.0;
        Ai m_ai; int m_seed;
        public readonly List<string> Log = new List<string>();
        // ---- the play area (Arena.cs): grids the session spawned, shots it still has to show
        public readonly long[] FleetGrids = new long[10];          // side * 5 + type, 0 = none
        public readonly List<long> Markers = new List<long>();
        public bool FleetSpawned, PendingClear;
        public readonly List<ShotEvent> Events = new List<ShotEvent>();
        void Shot(int shooter, int x, int y, Result r)
        {
            int sunk = -1;
            if (r == Result.Sunk || r == Result.Won) { var f = M.Fleets[Match.Other(shooter)]; sunk = f.ShipAt(x, y); }
            Events.Add(new ShotEvent { Side = Match.Other(shooter), X = x, Y = y, R = r, SunkType = sunk });
        }
        void NewMatchArena() { PendingClear = true; FleetSpawned = false; Events.Clear(); }

        public Host(int seed) { m_seed = seed; }

        void Changed(string log) { Rev++; if (log != null) Log.Add(log); }

        public string SideNames(int s)
        {
            if (s == 1 && Level >= 0) return "COMPUTER (" + LevelName(Level) + ")";
            var b = new StringBuilder();
            foreach (var id in M.Teams[s]) { if (b.Length > 0) b.Append(", "); string n; b.Append(Names.TryGetValue(id, out n) ? n : "?"); }
            return b.ToString();
        }
        public static string LevelName(int l) { return l == 0 ? "EASY" : l == 1 ? "NORMAL" : "HARD"; }

        public bool CanStart(out string why)
        {
            why = null;
            if (M.Phase != Phase.Lobby && M.Phase != Phase.Over) { why = "a match is running"; return false; }
            if (M.Teams[0].Count == 0) { why = "BLUE needs a player"; return false; }
            if (Level < 0 && M.Teams[1].Count == 0) { why = "RED needs a player, or turn the computer on"; return false; }
            return true;
        }

        /// One command from a player. Returns a short note for that player (refusals), or null.
        public string Apply(long id, string name, char cmd, string arg, double now)
        {
            if (!string.IsNullOrEmpty(name)) Names[id] = name;
            int side = M.SideOf(id);
            int a, x, y, t;
            switch (cmd)
            {
                case Cmd.Join:
                    if (M.Phase == Phase.Placement || M.Phase == Phase.Battle) return "Sides are locked during a match";
                    if (!int.TryParse(arg, out a) || a < -1 || a > 1) return null;
                    if (a == 1 && Level >= 0) return "The computer plays RED";
                    M.Teams[0].Remove(id); M.Teams[1].Remove(id);
                    if (a >= 0) M.Teams[a].Add(id);
                    Changed(name + (a < 0 ? " left the sides" : " joined " + (a == 0 ? "BLUE" : "RED")));
                    return null;
                case Cmd.Computer:
                    if (M.Phase == Phase.Placement || M.Phase == Phase.Battle) return "Not during a match";
                    Level = Level >= 2 ? -1 : Level + 1;
                    if (Level >= 0) M.Teams[1].Clear();
                    Changed("computer " + (Level < 0 ? "off" : LevelName(Level)));
                    return null;
                case Cmd.Mode:
                    if (M.Phase == Phase.Placement || M.Phase == Phase.Battle) return "Not during a match";
                    if (!MissilesAvailable) return "MISSILES need the Hopeless Missile mod (from v0.4)";
                    M.Mode = M.Mode == ShotMode.Marker ? ShotMode.Missile : ShotMode.Marker; Changed("shots: " + M.Mode);
                    return null;
                case Cmd.Start:
                    {
                        string why; if (!CanStart(out why)) return why;
                        var teams0 = new List<long>(M.Teams[0]); var teams1 = new List<long>(M.Teams[1]); var mode = M.Mode;
                        M = new Match { Mode = mode, Computer = Level >= 0, Phase = Phase.Placement };
                        M.Teams[0].AddRange(teams0); M.Teams[1].AddRange(teams1);
                        NewMatchArena();
                        if (Level >= 0) { m_ai = new Ai(m_seed++, Level); M.Fleets[1].Random(new Random(m_seed++)); M.SetReady(1); }
                        M.LastEvent = "PLACE YOUR SHIPS";
                        Changed("match started: BLUE " + SideNames(0) + " vs RED " + SideNames(1));
                        return null;
                    }
                case Cmd.Place:
                    {
                        if (M.Phase != Phase.Placement || side < 0 || M.Ready[side]) return null;
                        var p = (arg ?? "").Split(','); int d;
                        if (p.Length != 4 || !int.TryParse(p[0], out t) || !int.TryParse(p[1], out x) || !int.TryParse(p[2], out y) || !int.TryParse(p[3], out d) || t < 0 || t >= Fleet.Types.Length) return null;
                        if (!M.Fleets[side].Place(t, x, y, d == 1)) return Fleet.Types[t].Name + " does not fit at " + Fleet.CellName(x, y);
                        Changed(null); return null;
                    }
                case Cmd.Random:
                    if (M.Phase != Phase.Placement || side < 0 || M.Ready[side]) return null;
                    M.Fleets[side].Random(new Random(m_seed++)); Changed(null); return null;
                case Cmd.Clear:
                    if (M.Phase != Phase.Placement || side < 0 || M.Ready[side]) return null;
                    M.Fleets[side].Clear(); Changed(null); return null;
                case Cmd.Ready:
                    {
                        if (M.Phase != Phase.Placement || side < 0) return null;
                        if (!M.Fleets[side].AllPlaced) return "Place all 5 ships first";
                        M.SetReady(side);
                        if (M.Phase == Phase.Battle && M.Computer && M.Turn == 1) ComputerAt = now + ComputerDelay;
                        Changed((side == 0 ? "BLUE" : "RED") + " ready" + (M.Phase == Phase.Battle ? " - battle starts" : ""));
                        return null;
                    }
                case Cmd.Fire:
                    {
                        if (!M.MayShoot(id)) return M.Phase == Phase.Battle ? "Not your turn" : null;
                        var p = (arg ?? "").Split(',');
                        if (p.Length != 2 || !int.TryParse(p[0], out x) || !int.TryParse(p[1], out y)) return null;
                        var r = M.Fire(side, x, y);
                        if (r == Result.Invalid) return Fleet.CellName(x, y) + " was already shot";
                        Shot(side, x, y, r);
                        if (M.Phase == Phase.Battle && M.Computer && M.Turn == 1) ComputerAt = now + ComputerDelay;
                        Changed(name + ": " + M.LastEvent);
                        return null;
                    }
                case Cmd.NewGame:
                    {
                        if (M.Phase == Phase.Battle || M.Phase == Phase.Placement) { if (side < 0) return "Only a player in the match can stop it"; }
                        var t0 = new List<long>(M.Teams[0]); var t1 = new List<long>(M.Teams[1]); var mode = M.Mode;
                        M = new Match { Mode = mode }; M.Teams[0].AddRange(t0); M.Teams[1].AddRange(t1);
                        M.LastEvent = "LOBBY: pick sides, then START";
                        ComputerAt = -1; NewMatchArena();
                        Changed(name + " opened a new lobby");
                        if (arg == "start") return Apply(id, name, Cmd.Start, "", now);     // PLAY AGAIN: same sides, straight to placement
                        return null;
                    }
            }
            return null;
        }

        /// Server tick: the computer fires when its time comes. True if something changed.
        public bool Tick(double now)
        {
            if (M.Phase != Phase.Battle || !M.Computer || M.Turn != 1 || ComputerAt < 0 || now < ComputerAt) return false;
            ComputerAt = -1;
            int x, y; m_ai.Pick(M.Fleets[0], out x, out y);
            if (x < 0) return false;
            var res = M.Fire(1, x, y);
            Shot(1, x, y, res);
            Changed("computer: " + M.LastEvent);
            return true;
        }

        public ViewState ViewFor(long id)
        {
            int side = M.SideOf(id);
            var v = new ViewState
            {
                Phase = M.Phase, Mode = M.Mode, MySide = side, Turn = M.Turn, Winner = M.Winner, Level = Level, MissilesAvailable = MissilesAvailable,
                MyTurn = M.MayShoot(id), Event = M.LastEvent, Rev = Rev, Afloat0 = M.Fleets[0].Afloat, Afloat1 = M.Fleets[1].Afloat,
            };
            v.Ready[0] = M.Ready[0]; v.Ready[1] = M.Ready[1];
            v.Names[0] = SideNames(0); v.Names[1] = SideNames(1);
            if (side >= 0) { v.Mine = M.Fleets[side]; v.Enemy = Fleet.Parse(M.Fleets[Match.Other(side)].PublicView()); }
            else if (M.Phase == Phase.Over) { v.Mine = M.Fleets[0]; v.Enemy = M.Fleets[1]; }        // after the end everyone may see all
            else { v.Mine = Fleet.Parse(M.Fleets[0].PublicView()); v.Enemy = Fleet.Parse(M.Fleets[1].PublicView()); }
            if (M.Phase == Phase.Over && side >= 0) v.Enemy = M.Fleets[Match.Other(side)];             // reveal at the end
            v.Grids = (long[])FleetGrids.Clone();
            return v;
        }

        // ---- save: one text file in world storage
        public string Save()
        {
            var b = new StringBuilder();
            b.Append("v1\n").Append((int)M.Phase).Append('\n').Append((int)M.Mode).Append('\n').Append(Level).Append('\n').Append(M.Turn).Append('\n').Append(M.Winner).Append('\n')
             .Append(M.Ready[0] ? 1 : 0).Append(M.Ready[1] ? 1 : 0).Append('\n').Append(M.Shooter[0]).Append(',').Append(M.Shooter[1]).Append('\n');
            for (int s = 0; s < 2; s++) { foreach (var id in M.Teams[s]) b.Append(id.ToString(CultureInfo.InvariantCulture)).Append(','); b.Append('\n'); }
            b.Append(M.Fleets[0].Serialize()).Append('\n').Append(M.Fleets[1].Serialize()).Append('\n').Append(M.LastEvent.Replace('\n', ' ')).Append('\n');
            foreach (var kv in Names) b.Append(kv.Key.ToString(CultureInfo.InvariantCulture)).Append('=').Append(kv.Value.Replace('\n', ' ')).Append('\n');
            b.Append("G:"); foreach (var id in FleetGrids) b.Append(id.ToString(CultureInfo.InvariantCulture)).Append(','); b.Append(FleetSpawned ? "1" : "0").Append('\n');
            b.Append("K:"); foreach (var id in Markers) b.Append(id.ToString(CultureInfo.InvariantCulture)).Append(','); b.Append('\n');
            return b.ToString();
        }

        public bool Load(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            var l = text.Split('\n'); if (l.Length < 14 || l[0] != "v1") return false;
            var m = new Match(); int i;
            int.TryParse(l[1], out i); m.Phase = (Phase)i; int.TryParse(l[2], out i); m.Mode = (ShotMode)i; int.TryParse(l[3], out Level);
            int.TryParse(l[4], out m.Turn); int.TryParse(l[5], out m.Winner);
            m.Ready[0] = l[6].Length > 0 && l[6][0] == '1'; m.Ready[1] = l[6].Length > 1 && l[6][1] == '1';
            var sh = l[7].Split(','); if (sh.Length == 2) { int.TryParse(sh[0], out m.Shooter[0]); int.TryParse(sh[1], out m.Shooter[1]); }
            for (int s = 0; s < 2; s++) foreach (var p in l[8 + s].Split(',')) { long id; if (long.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out id)) m.Teams[s].Add(id); }
            var f0 = Fleet.Parse(l[10]); var f1 = Fleet.Parse(l[11]);
            for (int k = 0; k < Fleet.Types.Length; k++) { m.Fleets[0].Ships[k] = f0.Ships[k]; m.Fleets[1].Ships[k] = f1.Ships[k]; }
            for (int y = 0; y < Fleet.N; y++) for (int x = 0; x < Fleet.N; x++) { m.Fleets[0].Shots[x, y] = f0.Shots[x, y]; m.Fleets[1].Shots[x, y] = f1.Shots[x, y]; }
            m.Fleets[0].ShotCount = f0.ShotCount; m.Fleets[1].ShotCount = f1.ShotCount;
            m.LastEvent = l[12]; m.Computer = Level >= 0;
            for (int k = 13; k < l.Length; k++)
            {
                if (l[k].StartsWith("G:")) { var p = l[k].Substring(2).Split(','); for (int gi = 0; gi < 10 && gi < p.Length; gi++) long.TryParse(p[gi], NumberStyles.Integer, CultureInfo.InvariantCulture, out FleetGrids[gi]); FleetSpawned = p.Length > 10 && p[10] == "1"; continue; }
                if (l[k].StartsWith("K:")) { foreach (var p in l[k].Substring(2).Split(',')) { long mk; if (long.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out mk)) Markers.Add(mk); } continue; }
            }
            for (int k = 13; k < l.Length; k++) { if (l[k].StartsWith("G:") || l[k].StartsWith("K:")) continue; int e = l[k].IndexOf('='); long id; if (e > 0 && long.TryParse(l[k].Substring(0, e), NumberStyles.Integer, CultureInfo.InvariantCulture, out id)) Names[id] = l[k].Substring(e + 1); }
            M = m;
            if (Level >= 0) m_ai = new Ai(m_seed++, Level);
            if (M.Phase == Phase.Battle && M.Computer && M.Turn == 1) ComputerAt = 0;
            Rev++;
            return true;
        }
    }
}
