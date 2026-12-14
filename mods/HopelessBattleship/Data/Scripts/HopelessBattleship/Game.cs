// Hopeless Battleship -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// GAME RULES. PURE: no game API here, so the offline tests run the same code as the server.
// Classic rules: 10 x 10 grid per side, 5 ships (5, 4, 3, 3, 2), ships do not overlap and stay inside
// the grid, one shot per turn, the side that sinks every enemy ship wins.
using System;
using System.Collections.Generic;
using System.Text;

namespace HopelessBattleship
{
    public enum ShotMode { Marker = 0, Missile = 1 }
    public enum Cell : byte { Unknown = 0, Miss = 1, Hit = 2, Sunk = 3 }
    public enum Phase { Lobby = 0, Placement = 1, Battle = 2, Over = 3 }
    public enum Result { Invalid = 0, Miss = 1, Hit = 2, Sunk = 3, Won = 4 }

    public struct ShipType { public string Name; public int Len; public string Prefab; }

    public class Ship
    {
        public int Type, X, Y; public bool Down;        // bow at (X, Y); Down = along +Y, else along +X
        public int Len { get { return Fleet.Types[Type].Len; } }
        public int CellX(int i) { return Down ? X : X + i; }
        public int CellY(int i) { return Down ? Y + i : Y; }
        public bool Covers(int x, int y) { for (int i = 0; i < Len; i++) if (CellX(i) == x && CellY(i) == y) return true; return false; }
    }

    public class Fleet
    {
        public const int N = 10;
        public static readonly ShipType[] Types =
        {
            new ShipType { Name = "CARRIER", Len = 5, Prefab = "HB_Carrier" },
            new ShipType { Name = "BATTLESHIP", Len = 4, Prefab = "HB_Battleship" },
            new ShipType { Name = "CRUISER", Len = 3, Prefab = "HB_Cruiser" },
            new ShipType { Name = "SUBMARINE", Len = 3, Prefab = "HB_Submarine" },
            new ShipType { Name = "DESTROYER", Len = 2, Prefab = "HB_Destroyer" },
        };

        public readonly Ship[] Ships = new Ship[Types.Length];    // null = not placed yet
        public readonly Cell[,] Shots = new Cell[N, N];          // enemy shots at this fleet
        public int ShotCount;

        public bool AllPlaced { get { foreach (var s in Ships) if (s == null) return false; return true; } }

        public static bool Inside(int x, int y) { return x >= 0 && y >= 0 && x < N && y < N; }

        /// Can ship type t stand with its bow at (x, y)? Its own old place does not count.
        public bool Fits(int t, int x, int y, bool down)
        {
            int len = Types[t].Len;
            for (int i = 0; i < len; i++)
            {
                int cx = down ? x : x + i, cy = down ? y + i : y;
                if (!Inside(cx, cy)) return false;
                for (int k = 0; k < Ships.Length; k++) if (k != t && Ships[k] != null && Ships[k].Covers(cx, cy)) return false;
            }
            return true;
        }

        public bool Place(int t, int x, int y, bool down)
        {
            if (!Fits(t, x, y, down)) return false;
            Ships[t] = new Ship { Type = t, X = x, Y = y, Down = down };
            return true;
        }

        public void Clear() { for (int i = 0; i < Ships.Length; i++) Ships[i] = null; }

        /// Random legal fleet (largest ship first; retries are cheap on a 10 x 10 grid).
        public void Random(Random r)
        {
            for (int attempt = 0; attempt < 200; attempt++)
            {
                Clear(); bool ok = true;
                for (int t = 0; t < Types.Length && ok; t++)
                {
                    ok = false;
                    for (int k = 0; k < 200 && !ok; k++) ok = Place(t, r.Next(N), r.Next(N), r.Next(2) == 0);
                }
                if (ok) return;
            }
        }

        public int ShipAt(int x, int y) { for (int i = 0; i < Ships.Length; i++) if (Ships[i] != null && Ships[i].Covers(x, y)) return i; return -1; }

        public bool IsSunk(int t)
        {
            var s = Ships[t]; if (s == null) return false;
            for (int i = 0; i < s.Len; i++) if (Shots[s.CellX(i), s.CellY(i)] == Cell.Unknown || Shots[s.CellX(i), s.CellY(i)] == Cell.Miss) return false;
            return true;
        }

        public int Afloat { get { int n = 0; for (int i = 0; i < Ships.Length; i++) if (Ships[i] != null && !IsSunk(i)) n++; return n; } }

        /// A shot at this fleet. sunkType = the ship sunk by this shot, else -1.
        public Result Fire(int x, int y, out int sunkType)
        {
            sunkType = -1;
            if (!Inside(x, y) || Shots[x, y] != Cell.Unknown) return Result.Invalid;
            ShotCount++;
            int t = ShipAt(x, y);
            if (t < 0) { Shots[x, y] = Cell.Miss; return Result.Miss; }
            Shots[x, y] = Cell.Hit;
            if (!IsSunk(t)) return Result.Hit;
            var s = Ships[t];
            for (int i = 0; i < s.Len; i++) Shots[s.CellX(i), s.CellY(i)] = Cell.Sunk;
            sunkType = t;
            return Afloat == 0 ? Result.Won : Result.Sunk;
        }

        // ---- save / network: "t,x,y,d;..." then "|" then 100 shot digits
        public string Serialize()
        {
            var b = new StringBuilder();
            for (int i = 0; i < Ships.Length; i++)
            {
                if (i > 0) b.Append(';');
                var s = Ships[i]; if (s != null) b.Append(i).Append(',').Append(s.X).Append(',').Append(s.Y).Append(',').Append(s.Down ? 1 : 0);
            }
            b.Append('|');
            for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) b.Append((char)('0' + (int)Shots[x, y]));
            b.Append('|').Append(ShotCount);
            return b.ToString();
        }

        public static Fleet Parse(string s)
        {
            var f = new Fleet(); if (string.IsNullOrEmpty(s)) return f;
            var p = s.Split('|');
            foreach (var e in p[0].Split(';'))
            {
                var q = e.Split(','); int t, x, y, d;
                if (q.Length == 4 && int.TryParse(q[0], out t) && int.TryParse(q[1], out x) && int.TryParse(q[2], out y) && int.TryParse(q[3], out d) && t >= 0 && t < Types.Length)
                    f.Ships[t] = new Ship { Type = t, X = x, Y = y, Down = d == 1 };
            }
            if (p.Length > 1 && p[1].Length == N * N) for (int i = 0; i < N * N; i++) f.Shots[i % N, i / N] = (Cell)Math.Max(0, Math.Min(3, p[1][i] - '0'));
            if (p.Length > 2) int.TryParse(p[2], out f.ShotCount);
            return f;
        }

        /// What the enemy may see: shots only, ships hidden except sunk ones.
        public string PublicView()
        {
            var v = new Fleet();
            for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) v.Shots[x, y] = Shots[x, y];
            for (int i = 0; i < Ships.Length; i++) if (IsSunk(i)) v.Ships[i] = Ships[i];
            v.ShotCount = ShotCount;
            return v.Serialize();
        }

        public static string ColName(int x) { return ((char)('A' + x)).ToString(); }
        public static string CellName(int x, int y) { return ColName(x) + (y + 1); }
    }

    /// COMPUTER PLAYER. Hunt on a checkerboard (every ship covers a black square), then target: after a
    /// hit, try the neighbours; after two hits in a line, follow the line both ways. Sees only the shot
    /// grid, never the ships.
    public class Ai
    {
        readonly Random m_r;
        public int Level;              // 0 easy: random cells; 1 normal: hunt/target; 2 hard: + probability map
        public Ai(int seed, int level) { m_r = new Random(seed); Level = level; }

        public void Pick(Fleet enemy, out int px, out int py)
        {
            var sh = enemy.Shots; int n = Fleet.N;
            px = py = -1;
            if (Level >= 1)
            {
                // target mode: open hits (hit, not sunk)
                var hits = new List<int>();
                for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) if (sh[x, y] == Cell.Hit) hits.Add(y * n + x);
                if (hits.Count > 0)
                {
                    var cand = new List<int>();
                    // lines of 2+ hits: extend the ends
                    foreach (var h in hits)
                    {
                        int x = h % n, y = h / n;
                        foreach (var d in Dirs)
                        {
                            if (!(Fleet.Inside(x + d[0], y + d[1]) && sh[x + d[0], y + d[1]] == Cell.Hit)) continue;
                            int ex = x, ey = y; while (Fleet.Inside(ex - d[0], ey - d[1]) && sh[ex - d[0], ey - d[1]] == Cell.Hit) { ex -= d[0]; ey -= d[1]; }
                            if (Fleet.Inside(ex - d[0], ey - d[1]) && sh[ex - d[0], ey - d[1]] == Cell.Unknown) cand.Add((ey - d[1]) * n + ex - d[0]);
                        }
                    }
                    if (cand.Count == 0)
                        foreach (var h in hits) { int x = h % n, y = h / n; foreach (var d in Dirs) if (Fleet.Inside(x + d[0], y + d[1]) && sh[x + d[0], y + d[1]] == Cell.Unknown) cand.Add((y + d[1]) * n + x + d[0]); }
                    if (cand.Count > 0) { int c = cand[m_r.Next(cand.Count)]; px = c % n; py = c / n; return; }
                }
            }
            var free = new List<int>();
            if (Level >= 2)
            {
                // probability map: count every legal place of every ship still afloat over unknown cells
                var score = new int[n * n]; int best = 0;
                for (int t = 0; t < Fleet.Types.Length; t++)
                {
                    if (enemy.IsSunk(t)) continue;
                    int len = Fleet.Types[t].Len;
                    for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) for (int d = 0; d < 2; d++)
                    {
                        bool ok = true;
                        for (int i = 0; i < len && ok; i++) { int cx = d == 1 ? x : x + i, cy = d == 1 ? y + i : y; ok = Fleet.Inside(cx, cy) && sh[cx, cy] == Cell.Unknown; }
                        if (!ok) continue;
                        for (int i = 0; i < len; i++) { int cx = d == 1 ? x : x + i, cy = d == 1 ? y + i : y; score[cy * n + cx]++; }
                    }
                }
                for (int i = 0; i < n * n; i++) if (score[i] > best) best = score[i];
                for (int i = 0; i < n * n; i++) if (best > 0 && score[i] == best) free.Add(i);
            }
            if (free.Count == 0)
                for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                    if (sh[x, y] == Cell.Unknown && (Level == 0 || (x + y) % 2 == 0)) free.Add(y * n + x);
            if (free.Count == 0) for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) if (sh[x, y] == Cell.Unknown) free.Add(y * n + x);
            if (free.Count == 0) return;
            int f = free[m_r.Next(free.Count)]; px = f % n; py = f / n;
        }

        static readonly int[][] Dirs = { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } };
    }

    /// One match. Sides 0 and 1; a side is one player or a team. Turns pass to the other side after each
    /// shot (classic rules); inside a team the shooter rotates.
    public class Match
    {
        public Phase Phase = Phase.Lobby;
        public ShotMode Mode = ShotMode.Marker;
        public readonly Fleet[] Fleets = { new Fleet(), new Fleet() };
        public readonly List<long>[] Teams = { new List<long>(), new List<long>() };   // identity ids; empty side 1 + Computer = vs computer
        public bool Computer;
        public int Turn, Winner = -1;
        public readonly int[] Shooter = new int[2];      // index into the team list
        public readonly bool[] Ready = new bool[2];
        public string LastEvent = "";

        public static int Other(int side) { return 1 - side; }

        public int SideOf(long id) { for (int s = 0; s < 2; s++) if (Teams[s].Contains(id)) return s; return -1; }

        /// Who may tap the target board now: the current shooter of the side to move (any member if the
        /// shooter left).
        public bool MayShoot(long id)
        {
            if (Phase != Phase.Battle) return false;
            var t = Teams[Turn];
            if (Computer && Turn == 1) return false;
            if (t.Count == 0) return false;
            return t[Shooter[Turn] % t.Count] == id;
        }

        public void SetReady(int side)
        {
            if (Phase != Phase.Placement || !Fleets[side].AllPlaced) return;
            Ready[side] = true;
            if (Ready[0] && Ready[1]) { Phase = Phase.Battle; Turn = 0; LastEvent = "BATTLE STARTS - " + SideName(0) + " FIRES FIRST"; }
        }

        public string SideName(int s) { return Computer && s == 1 ? "COMPUTER" : s == 0 ? "BLUE" : "RED"; }

        /// Side `side` fires at (x, y) on the enemy grid.
        public Result Fire(int side, int x, int y)
        {
            if (Phase != Phase.Battle || side != Turn) return Result.Invalid;
            int sunk;
            var r = Fleets[Other(side)].Fire(x, y, out sunk);
            if (r == Result.Invalid) return r;
            string at = Fleet.CellName(x, y);
            switch (r)
            {
                case Result.Miss: LastEvent = SideName(side) + " " + at + ": MISS"; break;
                case Result.Hit: LastEvent = SideName(side) + " " + at + ": HIT"; break;
                case Result.Sunk: LastEvent = SideName(side) + " " + at + ": SUNK " + Fleet.Types[sunk].Name; break;
                case Result.Won: LastEvent = SideName(side) + " " + at + ": SUNK " + Fleet.Types[sunk].Name + " - " + SideName(side) + " WINS"; break;
            }
            if (r == Result.Won) { Phase = Phase.Over; Winner = side; return r; }
            Shooter[side]++;
            Turn = Other(side);
            return r;
        }
    }
}
