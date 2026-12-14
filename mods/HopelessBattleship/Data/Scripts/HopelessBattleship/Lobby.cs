// Hopeless Battleship -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// LOBBY AND RESULT VIEW. PURE. Shown on every board LCD before a match and after it ends:
// pick a side, turn the computer on (it plays RED), pick the shot type, START.
using System;
using System.Collections.Generic;
using VRage.Game.GUI.TextPanel;
using VRageMath;
using static HopelessBattleship.BoardLayout;

namespace HopelessBattleship
{
    public static class LobbyLayout
    {
        public static void Build(ViewState s, BoardView ui, string canStartWhy, RectangleF vp, List<MySprite> o)
        {
            float k = Math.Max(0.5f, Math.Min(vp.Width / 512f, vp.Height / 512f)), W = vp.Width, H = vp.Height;
            var p0 = vp.Position;
            ui.Taps.Clear();
            Rect(o, p0, vp.Size, Bg);
            Rect(o, p0, new Vector2(W, 58 * k), Panel);
            Rect(o, p0 + new Vector2(0, 58 * k), new Vector2(W, 2 * k), BoardLayout.Line);
            Text(o, "HOPELESS BATTLESHIP", p0 + new Vector2(W / 2, 6 * k), 0.78f * k, Txt, TextAlignment.CENTER);
            bool over = s.Phase == Phase.Over;
            Text(o, over ? "MATCH OVER" : "LOBBY", p0 + new Vector2(W / 2, 34 * k), 0.45f * k, Dim, TextAlignment.CENTER);

            float y = 72 * k + p0.Y;
            if (over)
            {
                string win = s.Winner == 0 ? "BLUE WINS" : s.Winner == 1 ? (s.Level >= 0 ? "COMPUTER WINS" : "RED WINS") : "NO RESULT";
                Color wc = s.Winner == 0 ? Blue : Red;
                Rect(o, new Vector2(p0.X + 10 * k, y), new Vector2(W - 20 * k, 64 * k), Panel);
                Rect(o, new Vector2(p0.X + 10 * k, y), new Vector2(6 * k, 64 * k), wc);
                Text(o, win, new Vector2(p0.X + W / 2, y + 8 * k), 0.9f * k, wc, TextAlignment.CENTER);
                bool youWon = s.MySide >= 0 && s.MySide == s.Winner;
                Text(o, s.MySide < 0 ? "" : youWon ? "YOU WIN" : "YOU LOSE", new Vector2(p0.X + W / 2, y + 40 * k), 0.5f * k, youWon ? Ok : Dim, TextAlignment.CENTER);
                y += 74 * k;
            }

            // two side columns
            float cw = (W - 30 * k) / 2;
            for (int side = 0; side < 2; side++)
            {
                float x = p0.X + 10 * k + side * (cw + 10 * k);
                Color sc = side == 0 ? Blue : Red;
                bool mine = s.MySide == side;
                Rect(o, new Vector2(x, y), new Vector2(cw, 150 * k), Panel);
                Rect(o, new Vector2(x, y), new Vector2(cw, 4 * k), sc);
                Text(o, side == 0 ? "BLUE" : "RED", new Vector2(x + 12 * k, y + 10 * k), 0.62f * k, sc, TextAlignment.LEFT);
                if (over) Text(o, (side == 0 ? s.Afloat0 : s.Afloat1) + " afloat", new Vector2(x + cw - 10 * k, y + 14 * k), 0.42f * k, Dim, TextAlignment.RIGHT);
                string names = s.Names[side].Length > 0 ? s.Names[side] : "(empty)";
                var lines = Wrap(names, 20);
                for (int i = 0; i < lines.Count && i < 3; i++) Text(o, lines[i], new Vector2(x + 12 * k, y + 42 * k + i * 22 * k), 0.45f * k, s.Names[side].Length > 0 ? Txt : Dim, TextAlignment.LEFT);
                bool computerSide = side == 1 && s.Level >= 0;
                var r = new RectangleF(new Vector2(x + 8 * k, y + 106 * k), new Vector2(cw - 16 * k, 36 * k));
                if (mine) Button(o, ui, Id.Leave, r, "LEAVE", true, Dim, k);
                else Button(o, ui, side == 0 ? Id.JoinBlue : Id.JoinRed, r, computerSide ? "COMPUTER" : "JOIN " + (side == 0 ? "BLUE" : "RED"), !computerSide, sc, k);
            }
            y += 160 * k;

            // computer and shot type
            var rc = new RectangleF(new Vector2(p0.X + 10 * k, y), new Vector2((W - 30 * k) / 2, 40 * k));
            Button(o, ui, Id.Computer, rc, s.Level < 0 ? "COMPUTER: OFF" : "COMPUTER: " + Host.LevelName(s.Level), true, s.Level < 0 ? Dim : Warn, k);
            var rm = new RectangleF(new Vector2(p0.X + 20 * k + (W - 30 * k) / 2, y), new Vector2((W - 30 * k) / 2, 40 * k));
            Button(o, ui, Id.Mode, rm, s.Mode == ShotMode.Missile ? "SHOTS: MISSILES" : "SHOTS: MARKERS", s.MissilesAvailable, s.Mode == ShotMode.Missile ? Warn : Cyan, k);
            y += 50 * k;

            var rs = new RectangleF(new Vector2(p0.X + 10 * k, y), new Vector2(W - 20 * k, 48 * k));
            Button(o, ui, Id.Start, rs, over ? "PLAY AGAIN" : "START", canStartWhy == null, Ok, k);

            // footer
            float fy = p0.Y + H - 58 * k;
            Rect(o, new Vector2(p0.X, fy), new Vector2(W, 58 * k), Panel);
            Rect(o, new Vector2(p0.X, fy), new Vector2(W, 2 * k), BoardLayout.Line);
            string status = canStartWhy == null ? "Ready to start" : "Waiting: " + canStartWhy;
            if (over && canStartWhy == null) status = "Tap PLAY AGAIN for a rematch";
            if (s.MySide < 0) status = "Tap JOIN to play. " + status;
            Text(o, status, new Vector2(p0.X + 14 * k, fy + 6 * k), 0.48f * k, canStartWhy == null ? Ok : Txt, TextAlignment.LEFT);
            Text(o, s.Note.Length > 0 ? s.Note : s.Event, new Vector2(p0.X + 14 * k, fy + 32 * k), 0.42f * k, s.Note.Length > 0 ? Warn : Dim, TextAlignment.LEFT);
        }

        /// Why START is off, or null. Same rule as Host.CanStart, from what the client sees.
        public static string Why(ViewState s)
        {
            if (s.Phase == Phase.Placement || s.Phase == Phase.Battle) return "a match is running";
            if (s.Names[0].Length == 0) return "BLUE needs a player";
            if (s.Level < 0 && s.Names[1].Length == 0) return "RED needs a player, or turn the computer on";
            return null;
        }

        static List<string> Wrap(string t, int n)
        {
            var o = new List<string>(); var cur = "";
            foreach (var w in t.Split(' '))
            {
                if (cur.Length + w.Length + 1 > n && cur.Length > 0) { o.Add(cur); cur = ""; }
                cur = cur.Length == 0 ? w : cur + " " + w;
            }
            if (cur.Length > 0) o.Add(cur);
            return o;
        }
    }
}
