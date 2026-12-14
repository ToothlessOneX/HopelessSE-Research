// Hopeless Battleship -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// LCD LAYOUT. PURE. One app, "Battleship Board", three views:
//   PLACE   your grid; tap a ship in the list, tap a cell for its bow; ROTATE, RANDOM, CLEAR, READY.
//   FLEET   your ships and the enemy's shots at them.
//   TARGET  the enemy grid as you know it; on your turn tap a cell to fire.
// The table in the control room is two LCDs side by side: FLEET and TARGET.
using System;
using System.Collections.Generic;
using VRage.Game.GUI.TextPanel;
using VRageMath;

namespace HopelessBattleship
{
    public enum View { Place = 0, Fleet = 1, Target = 2 }

    public struct Tap { public RectangleF R; public int Id; public bool On; }

    /// Button ids. Cells: CellBase + y * 10 + x. Ships in the list: ShipBase + type.
    public static class Id
    {
        public const int None = -1, Rotate = 1, Random = 2, Clear = 3, Ready = 4, Mode = 5, JoinBlue = 10, JoinRed = 11, Leave = 12, Computer = 13, Start = 14, NewGame = 15, Stop = 16, CellBase = 100, ShipBase = 300;
    }

    public class BoardView
    {
        public View View;
        public Fleet Fleet = new Fleet();       // PLACE/FLEET: own fleet (all ships); TARGET: enemy public view
        public int Selected = 0; public bool Down;
        public int HoverX = -1, HoverY = -1;
        public string Title = "", Status = "", Event = "";
        public bool MyTurn, IsReady;
        public ShotMode Mode;
        public string Side = "BLUE";
        public List<Tap> Taps = new List<Tap>();
        public int Hover = Id.None;
    }

    public static class BoardLayout
    {
        public static readonly Color Bg = new Color(4, 14, 28), Panel = new Color(12, 30, 52), Line = new Color(40, 110, 200), Sea = new Color(10, 40, 72),
            SeaLine = new Color(30, 70, 110), Txt = new Color(200, 225, 255), Dim = new Color(100, 130, 170), Ok = new Color(60, 220, 110),
            Warn = new Color(255, 185, 40), Bad = new Color(255, 70, 60), Cyan = new Color(80, 200, 255), Hull = new Color(150, 165, 180), Red = new Color(220, 60, 60), Blue = new Color(70, 140, 255);

        public static void Build(BoardView v, RectangleF vp, List<MySprite> o)
        {
            float s = Math.Max(0.5f, Math.Min(vp.Width / 512f, vp.Height / 512f)), W = vp.Width, H = vp.Height;
            var p0 = vp.Position;
            v.Taps.Clear();
            Rect(o, p0, vp.Size, Bg);
            // header
            Color sideC = v.Side == "RED" ? Red : Blue;
            Rect(o, p0, new Vector2(W, 58 * s), Panel);
            Rect(o, p0, new Vector2(8 * s, 58 * s), sideC);
            Rect(o, p0 + new Vector2(0, 58 * s), new Vector2(W, 2 * s), Line);
            string title = v.View == View.Place ? "PLACE YOUR FLEET" : v.View == View.Fleet ? "MY FLEET" : "TARGET GRID";
            Text(o, title, p0 + new Vector2(18 * s, 6 * s), 0.74f * s, Txt, TextAlignment.LEFT);
            Text(o, v.Side + (v.Title.Length > 0 ? "  " + v.Title : ""), p0 + new Vector2(18 * s, 34 * s), 0.45f * s, sideC, TextAlignment.LEFT);
            // mode chip
            var mr = new RectangleF(p0 + new Vector2(W - 128 * s, 10 * s), new Vector2(118 * s, 38 * s));
            Rect(o, mr.Position, mr.Size, v.Mode == ShotMode.Missile ? new Color(70, 40, 10) : new Color(18, 44, 70));
            Text(o, v.Mode == ShotMode.Missile ? "MISSILES" : "MARKERS", mr.Center - new Vector2(0, 11 * s), 0.5f * s, v.Mode == ShotMode.Missile ? Warn : Cyan, TextAlignment.CENTER);

            // grid
            float cell = 34 * s, lab = 22 * s;
            var g0 = p0 + new Vector2(10 * s + lab, 70 * s + lab);
            for (int i = 0; i < Fleet.N; i++)
            {
                Text(o, Fleet.ColName(i), g0 + new Vector2(i * cell + cell / 2, -lab), 0.45f * s, Dim, TextAlignment.CENTER);
                Text(o, (i + 1).ToString(), g0 + new Vector2(-4 * s, i * cell + 8 * s), 0.45f * s, Dim, TextAlignment.RIGHT);
            }
            Rect(o, g0, new Vector2(cell * Fleet.N, cell * Fleet.N), Sea);
            for (int i = 0; i <= Fleet.N; i++)
            {
                Rect(o, g0 + new Vector2(i * cell, 0), new Vector2(1 * s, cell * Fleet.N), SeaLine);
                Rect(o, g0 + new Vector2(0, i * cell), new Vector2(cell * Fleet.N, 1 * s), SeaLine);
            }
            // ships (own fleet: all; target: sunk ones only, which the public view carries)
            for (int t = 0; t < v.Fleet.Ships.Length; t++)
            {
                var sh = v.Fleet.Ships[t]; if (sh == null) continue;
                bool sunk = v.Fleet.IsSunk(t);
                var a = g0 + new Vector2(sh.X * cell, sh.Y * cell);
                var size = sh.Down ? new Vector2(cell, cell * sh.Len) : new Vector2(cell * sh.Len, cell);
                Color hc = sunk ? new Color(90, 40, 40) : v.View == View.Place && !v.IsReady && t == v.Selected ? Cyan : Hull;
                Rect(o, a + new Vector2(4 * s, 4 * s), size - new Vector2(8 * s, 8 * s), hc);
                // bow mark
                Dot(o, a + new Vector2(cell / 2, cell / 2), 8 * s, sunk ? Bad : Bg);
            }
            // placement ghost under the hover
            if (v.View == View.Place && !v.IsReady && v.HoverX >= 0 && v.Selected >= 0 && v.Selected < Fleet.Types.Length)
            {
                bool fits = v.Fleet.Fits(v.Selected, v.HoverX, v.HoverY, v.Down);
                int len = Fleet.Types[v.Selected].Len;
                for (int i = 0; i < len; i++)
                {
                    int cx = v.Down ? v.HoverX : v.HoverX + i, cy = v.Down ? v.HoverY + i : v.HoverY;
                    if (!Fleet.Inside(cx, cy)) continue;
                    Rect(o, g0 + new Vector2(cx * cell + 2 * s, cy * cell + 2 * s), new Vector2(cell - 4 * s, cell - 4 * s), (fits ? Ok : Bad) * 0.55f);
                }
            }
            // shots
            for (int y = 0; y < Fleet.N; y++) for (int x = 0; x < Fleet.N; x++)
            {
                var c = g0 + new Vector2(x * cell + cell / 2, y * cell + cell / 2);
                switch (v.Fleet.Shots[x, y])
                {
                    case Cell.Miss: Dot(o, c, 10 * s, new Color(220, 235, 255)); break;
                    case Cell.Hit: Dot(o, c, 22 * s, Bad); Dot(o, c, 10 * s, Warn); break;
                    case Cell.Sunk: Cross(o, c, cell * 0.7f, 4 * s, Bad); break;
                }
            }
            // touch cells
            bool cellsOn = v.View == View.Place ? !v.IsReady : v.View == View.Target && v.MyTurn;
            if (cellsOn)
                for (int y = 0; y < Fleet.N; y++) for (int x = 0; x < Fleet.N; x++)
                {
                    bool on = v.View == View.Place || v.Fleet.Shots[x, y] == Cell.Unknown;
                    v.Taps.Add(new Tap { R = new RectangleF(g0 + new Vector2(x * cell, y * cell), new Vector2(cell, cell)), Id = Id.CellBase + y * Fleet.N + x, On = on });
                }
            if (v.View == View.Target && v.MyTurn && v.HoverX >= 0 && v.Fleet.Shots[v.HoverX, v.HoverY] == Cell.Unknown)
            {
                var c = g0 + new Vector2(v.HoverX * cell + cell / 2, v.HoverY * cell + cell / 2);
                Ring(o, c, cell * 0.8f, 3 * s, Warn);
            }

            // side panel
            float px = g0.X + cell * Fleet.N + 14 * s, pw = p0.X + W - 10 * s - px;
            float py = 70 * s + p0.Y;
            if (v.View == View.Place)
            {
                for (int t = 0; t < Fleet.Types.Length; t++)
                {
                    var r = new RectangleF(new Vector2(px, py), new Vector2(pw, 36 * s));
                    bool placed = v.Fleet.Ships[t] != null, sel = t == v.Selected && !v.IsReady;
                    Rect(o, r.Position, r.Size, sel ? new Color(30, 70, 110) : v.Hover == Id.ShipBase + t ? new Color(24, 52, 86) : Panel);
                    if (sel) Rect(o, r.Position, new Vector2(4 * s, r.Height), Cyan);
                    Text(o, Fleet.Types[t].Name, r.Position + new Vector2(10 * s, 2 * s), 0.4f * s, placed ? Ok : Txt, TextAlignment.LEFT);
                    for (int i = 0; i < Fleet.Types[t].Len; i++) Rect(o, r.Position + new Vector2(10 * s + i * 13 * s, 22 * s), new Vector2(11 * s, 8 * s), placed ? Ok : Hull);
                    if (!v.IsReady) v.Taps.Add(new Tap { R = r, Id = Id.ShipBase + t, On = true });
                    py += 40 * s;
                }
                py += 6 * s;
                Button(o, v, Id.Rotate, new RectangleF(new Vector2(px, py), new Vector2(pw, 34 * s)), v.Down ? "ROTATE  |" : "ROTATE  -", !v.IsReady, Txt, s); py += 38 * s;
                Button(o, v, Id.Random, new RectangleF(new Vector2(px, py), new Vector2(pw, 34 * s)), "RANDOM", !v.IsReady, Txt, s); py += 38 * s;
                Button(o, v, Id.Clear, new RectangleF(new Vector2(px, py), new Vector2(pw, 34 * s)), "CLEAR", !v.IsReady, Txt, s); py += 38 * s;
                Button(o, v, Id.Ready, new RectangleF(new Vector2(px, py), new Vector2(pw, 44 * s)), v.IsReady ? "WAITING" : "READY", v.Fleet.AllPlaced && !v.IsReady, Ok, s);
            }
            else
            {
                Text(o, v.View == View.Fleet ? "AFLOAT" : "ENEMY", new Vector2(px, py), 0.45f * s, Dim, TextAlignment.LEFT); py += 22 * s;
                for (int t = 0; t < Fleet.Types.Length; t++)
                {
                    bool sunk = v.View == View.Fleet ? v.Fleet.IsSunk(t) : v.Fleet.Ships[t] != null;   // target view: only sunk ships are known
                    Text(o, Fleet.Types[t].Name, new Vector2(px, py), 0.38f * s, sunk ? Bad : Txt, TextAlignment.LEFT);
                    for (int i = 0; i < Fleet.Types[t].Len; i++) Rect(o, new Vector2(px + i * 13 * s, py + 18 * s), new Vector2(11 * s, 7 * s), sunk ? Bad * 0.7f : Hull);
                    if (sunk) Rect(o, new Vector2(px, py + 6 * s), new Vector2(pw - 4 * s, 2 * s), Bad);
                    py += 34 * s;
                }
                py += 4 * s;
                Text(o, "SHOTS " + v.Fleet.ShotCount, new Vector2(px, py), 0.45f * s, Dim, TextAlignment.LEFT);
            }

            // footer: status and the last event
            float fy = p0.Y + H - 58 * s;
            Rect(o, new Vector2(p0.X, fy), new Vector2(W, 58 * s), Panel);
            Rect(o, new Vector2(p0.X, fy), new Vector2(W, 2 * s), Line);
            Color stc = v.View == View.Target && v.MyTurn ? Warn : Txt;
            Text(o, v.Status, new Vector2(p0.X + 14 * s, fy + 6 * s), 0.55f * s, stc, TextAlignment.LEFT);
            Text(o, v.Event, new Vector2(p0.X + 14 * s, fy + 32 * s), 0.42f * s, v.Event.Contains("SUNK") || v.Event.Contains("WINS") ? Bad : v.Event.Contains("HIT") ? Warn : Dim, TextAlignment.LEFT);
        }

        public static void Button(List<MySprite> o, BoardView v, int id, RectangleF r, string label, bool on, Color c, float s)
        {
            bool hover = v.Hover == id && on;
            Rect(o, r.Position, r.Size, !on ? new Color(10, 20, 34) : hover ? new Color(38, 74, 122) : new Color(22, 42, 72));
            Rect(o, r.Position, new Vector2(r.Width, 3 * s), on ? c : Dim * 0.5f);
            Text(o, label, r.Center - new Vector2(0, 11 * s), 0.5f * s, on ? c : Dim * 0.7f, TextAlignment.CENTER);
            v.Taps.Add(new Tap { R = r, Id = id, On = on });
        }

        /// Which tap is under (x, y)? PURE.
        public static int HitTest(BoardView v, float x, float y)
        {
            for (int i = v.Taps.Count - 1; i >= 0; i--) if (v.Taps[i].On && v.Taps[i].R.Contains(x, y)) return v.Taps[i].Id;
            return Id.None;
        }

        public static void Rect(List<MySprite> o, Vector2 tl, Vector2 size, Color c) { o.Add(new MySprite(SpriteType.TEXTURE, "SquareSimple", tl + size / 2, size, c, null, TextAlignment.CENTER, 0f)); }
        public static void Dot(List<MySprite> o, Vector2 p, float d, Color c) { o.Add(new MySprite(SpriteType.TEXTURE, "Circle", p, new Vector2(d, d), c, null, TextAlignment.CENTER, 0f)); }
        public static void Ring(List<MySprite> o, Vector2 p, float d, float w, Color c) { o.Add(new MySprite(SpriteType.TEXTURE, "CircleHollow", p, new Vector2(d, d), c, null, TextAlignment.CENTER, 0f)); }
        public static void Cross(List<MySprite> o, Vector2 p, float len, float w, Color c)
        {
            o.Add(new MySprite(SpriteType.TEXTURE, "SquareSimple", p, new Vector2(len, w), c, null, TextAlignment.CENTER, (float)(Math.PI / 4)));
            o.Add(new MySprite(SpriteType.TEXTURE, "SquareSimple", p, new Vector2(len, w), c, null, TextAlignment.CENTER, (float)(-Math.PI / 4)));
        }
        public static void Text(List<MySprite> o, string t, Vector2 pos, float scale, Color c, TextAlignment a) { var sp = MySprite.CreateText(t, "White", c, scale, a); sp.Position = pos; o.Add(sp); }
    }
}
