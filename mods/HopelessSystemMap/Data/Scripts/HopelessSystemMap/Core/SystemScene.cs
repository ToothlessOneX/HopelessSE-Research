// THE SYSTEM MAP'S LOOK, AS A LIST OF SHAPES.
//
// Forked from ProcSys v3's MapScene (the owner's bar, 2026-09-21: a finished-looking star map, "I was
// expecting a more finished looking map"). Kept: space with a faint drifting starfield, planets as lit
// spheres, labels that never overlap, a panel for the system, a panel for the selection, a button bar
// and a cursor. Changed for a standard world: no star and no galaxy (the sun is a marker at the map's
// edge in the direction it really lies, and every body is lit from that side), no orbit rings (moons
// are tethered to their planet), and depth stalks to the system's mid-plane.
//
// ARITHMETIC ON SHAPES ONLY: no game type. SystemMapScript.cs turns each Prim into one MySprite.
using System;
using System.Collections.Generic;

namespace HopelessSystemMap.Core
{
    public enum PrimKind { Rect, Disc, Half, Ring, Tri, Text }

    /// <summary>One sprite. Rect = SquareSimple, Disc = Circle, Half = SemiCircle (filled half UP before
    /// rotation), Ring = CircleHollow, Tri = Triangle (apex up). Rot: radians clockwise. Text: X/Y is the
    /// anchor, Align 0/1/2 = left/centre/right.</summary>
    public struct Prim
    {
        public PrimKind Kind;
        public float X, Y, W, H, Rot;
        public int Rgb;
        public byte A;
        public string Text;
        public float Scale;
        public int Align;
    }

    public sealed class MapFacts
    {
        public int Fg = 0xB3EDFF, Bg = 0x000F1A;
        public string WorldName = "";
        public int SelKind = -1, Sel = -1;                 // -1 none; else (int)MapKind and body index
        public string PanelText;                           // the selection panel, or null
        public int LabelLevel = 2;
        public float CharW = 7f, LineH = 12f;
        public bool TouchReady;
        public string ScaleText = "";
        public uint Seed = 1;                              // the starfield's; per screen
        public bool CursorOn;
        public float CursorX, CursorY;
        public int HoverKind = -1, Hover = -1;
        public bool SunKnown;
    }

    public static class SystemScene
    {
        public const float TextScale = 0.4f;
        public const int ButtonSize = 26, ButtonStep = 30, ButtonMargin = 6, ButtonBottom = 30;
        public const string AllButton = "\u0002all";
        public static readonly string[] Buttons = { "+", "-", "<", ">", AllButton };
        public const int SunRgb = 0xFFD27A;

        static readonly string[] Hints = {
            "+ - zoom   < > turn   all: whole system   tap: select, again: zoom in",
            "+ - zoom   < > turn   all: whole system",
            "zoom / turn / all" };

        public static void ButtonBox(int i, float h, out float x, out float y) { x = ButtonMargin + i * ButtonStep; y = h - ButtonBottom; }

        public static List<Prim> Build(SystemView v, MapFacts f, float w, float h, float mapW)
        {
            var o = new List<Prim>(600);
            int fg = f.Fg, bg = f.Bg;
            var model = v.Model;
            o.Add(Rect(w * 0.5f, h * 0.5f, w, h, 0, bg, 255));
            Starfield(o, f, mapW, h, v.Yaw);

            // stalks and tethers behind the bodies
            foreach (var ln in v.Lines)
            {
                if (ln.Stalk)
                {
                    o.Add(Line(ln.X0, ln.Y0, ln.X1, ln.Y1, 1f, fg, (byte)(ln.Below ? 45 : 70)));
                    o.Add(new Prim { Kind = PrimKind.Disc, X = ln.X1, Y = ln.Y1, W = 7f, H = 7f * (float)Math.Max(0.25, Math.Sin(v.Pitch)), Rgb = fg, A = 90 });
                }
                else o.Add(Line(ln.X0, ln.Y0, ln.X1, ln.Y1, 1f, fg, 55));
            }

            var want = new List<KeyValuePair<MapItem, string>>(); var rank = new List<int>();
            foreach (var it in v.Items)
            {
                if (it.Kind == MapKind.Player) { PlayerShape(o, it, fg); continue; }
                bool sel = f.Sel >= 0 && it.Index == f.Sel;
                BodyShape(o, it, f, v, sel);
                bool hover = !sel && f.Hover >= 0 && it.Index == f.Hover;
                if (hover) o.Add(Ring(it.X, it.Y, it.R * 2f + 12f, fg, 130));
                var B = model.Bodies[it.Index];
                string text = B.Label;
                if (sel || hover) text = "\u0001" + text.ToUpperInvariant();
                want.Add(new KeyValuePair<MapItem, string>(it, text));
                rank.Add(sel ? 0 : hover ? 1 : it.Kind == MapKind.Planet ? 2 : 5);
            }

            float panelRight = SystemPanel(o, v, f, mapW, h);
            var blocked = new List<float[]> { new[] { 0f, 0f, panelRight, 112f } };
            int max = f.LabelLevel == 0 ? 2 : f.LabelLevel == 1 ? 12 : f.LabelLevel == 2 ? 25 : 45;
            var placed = SystemView.PlaceLabels(want, rank, f.CharW, f.LineH, mapW, h - (f.TouchReady ? ButtonBottom + 4 : 0), max, blocked);
            foreach (var l in placed)
            {
                bool tag = l.Text.Length > 0 && l.Text[0] == '\u0001';
                string t = tag ? l.Text.Substring(1) : l.Text;
                if (tag)
                {
                    float tw = t.Length * f.CharW + 6;
                    o.Add(Rect(l.X + tw * 0.5f - 3, l.Y + f.LineH * 0.5f, tw, f.LineH + 2, 0, bg, 200));
                    o.Add(Rect(l.X - 3 + 0.75f, l.Y + f.LineH * 0.5f, 1.5f, f.LineH + 2, 0, fg, 230));
                    o.Add(Text(l.X + 1, l.Y, t, fg, 255, TextScale, 0));
                }
                else o.Add(Text(l.X, l.Y, t, Lift(l.Rgb, bg, fg), 210, TextScale, 0));
            }

            if (f.SunKnown) SunMarker(o, v, f, mapW, h, panelRight);
            TopRight(o, f, mapW, panelRight);
            if (model.Bodies.Count == 0) o.Add(Text(mapW * 0.5f, h * 0.5f - 8, "no planets in this world", Blend(bg, fg, 0.7f), 255, 0.5f, 1));
            if (f.PanelText != null) SidePanel(o, f, w, h, mapW);
            BottomBar(o, f, h, mapW);
            if (f.CursorOn) Cursor(o, f.CursorX, f.CursorY, fg, bg);
            return o;
        }

        // ------------------------------------------------------------------ space

        public static void Starfield(List<Prim> o, MapFacts f, float w, float h, double yaw)
        {
            int n = (int)(w * h / 2600f);
            uint s = f.Seed * 2654435761u + 12345u;
            float shift = (float)(yaw * w * 0.08);
            for (int i = 0; i < n; i++)
            {
                s = s * 1664525u + 1013904223u; float x = (s >> 8) / 16777216f * w;
                s = s * 1664525u + 1013904223u; float y = (s >> 8) / 16777216f * h;
                s = s * 1664525u + 1013904223u; float m = (s >> 8) / 16777216f;
                s = s * 1664525u + 1013904223u; float tint = (s >> 8) / 16777216f;
                x = ((x + shift * (0.4f + m)) % w + w) % w;
                int rgb = tint < 0.70f ? 0xD8E4FF : tint < 0.88f ? 0xFFFFFF : tint < 0.96f ? 0xFFE0B0 : 0xB0C8FF;
                float size = m > 0.95f ? 1.8f : m > 0.65f ? 1.3f : 1f;
                o.Add(Rect(x, y, size, size, 0, rgb, (byte)(20 + m * m * 110)));
            }
        }

        // ------------------------------------------------------------------ things

        static void BodyShape(List<Prim> o, MapItem it, MapFacts f, SystemView v, bool sel)
        {
            float d = it.R * 2;
            o.Add(Disc(it.X, it.Y, d, it.Rgb, 255));
            if (f.SunKnown && (v.SunX != 0 || v.SunY != 0))
            {
                // Night side: the half facing away from the sun. SemiCircle's filled half points UP (0,-1);
                // rotating by t clockwise points it at (sin t, -cos t), so t = atan2(ax, -ay) points it at
                // "away" = -sun.
                float ax = -v.SunX, ay = -v.SunY;
                o.Add(new Prim { Kind = PrimKind.Half, X = it.X, Y = it.Y, W = d, H = d, Rot = (float)Math.Atan2(ax, -ay), Rgb = 0x000000, A = 150 });
                o.Add(Disc(it.X + v.SunX * it.R * 0.32f, it.Y + v.SunY * it.R * 0.32f, d * 0.5f, 0xFFFFFF, 45));
            }
            else o.Add(Disc(it.X - it.R * 0.25f, it.Y - it.R * 0.25f, d * 0.45f, 0xFFFFFF, 35));
            if (sel) o.Add(Ring(it.X, it.Y, d + 10f, f.Fg, 235));
        }

        static void PlayerShape(List<Prim> o, MapItem it, int fg)
        {
            o.Add(Disc(it.X, it.Y, 4f, fg, 255));
            o.Add(new Prim { Kind = PrimKind.Tri, X = it.X, Y = it.Y - 9f, W = 9f, H = 8f, Rot = (float)Math.PI, Rgb = fg, A = 255 });
        }

        /// <summary>
        /// The sun, which in Space Engineers is a direction, not a place: a small glowing disc on the map's edge
        /// where a line from the centre toward the sun leaves the glass, and the word SUN beside it.
        /// </summary>
        static void SunMarker(List<Prim> o, SystemView v, MapFacts f, float mapW, float h, float panelRight)
        {
            if (v.SunX == 0 && v.SunY == 0) return;
            float cx = mapW * 0.5f, cy = h * 0.5f, inset = 14f;
            float tx = v.SunX > 0 ? (mapW - inset - cx) / v.SunX : v.SunX < 0 ? (inset - cx) / v.SunX : float.MaxValue;
            float bottom = h - (f.TouchReady ? ButtonBottom + 10 : inset);
            float ty = v.SunY > 0 ? (bottom - cy) / v.SunY : v.SunY < 0 ? (inset - cy) / v.SunY : float.MaxValue;
            float t = Math.Min(tx, ty);
            float x = cx + v.SunX * t, y = cy + v.SunY * t;
            if (x < panelRight + 6 && y < 116) y = 116;                    // keep clear of the system panel
            o.Add(Disc(x, y, 22f, SunRgb, 30));
            o.Add(Disc(x, y, 13f, SunRgb, 90));
            o.Add(Disc(x, y, 8f, Blend(SunRgb, 0xFFFFFF, 0.5f), 255));
            bool right = x < mapW * 0.5f;
            o.Add(Text(right ? x + 12 : x - 12, y - 6, "SUN", Lift(SunRgb, f.Bg, f.Fg), 230, 0.34f, right ? 0 : 2));
        }

        // ------------------------------------------------------------------ panels

        /// <summary>Top left: the world, its planets in order from the origin as a strip with moons as dots, and a count.</summary>
        static float SystemPanel(List<Prim> o, SystemView v, MapFacts f, float w, float h)
        {
            var m = v.Model;
            float pw = Math.Min(236f, w * 0.5f), ph = 92f, x0 = 8f, y0 = 8f;
            o.Add(Rect(x0 + pw * 0.5f, y0 + ph * 0.5f, pw, ph, 0, f.Bg, 205));
            o.Add(Rect(x0 + pw * 0.5f, y0 + 0.75f, pw, 1.5f, 0, f.Fg, 220));
            o.Add(Text(x0 + 6, y0 + 5, "SYSTEM", Blend(f.Bg, f.Fg, 0.6f), 255, 0.32f, 0));
            string name = string.IsNullOrEmpty(f.WorldName) ? "this world" : f.WorldName;
            int cols = Math.Max(6, (int)((pw - 12) / (f.CharW / TextScale * 0.5f)));
            if (name.Length > cols) name = name.Substring(0, cols - 1) + "~";
            o.Add(Text(x0 + 6, y0 + 16, name, f.Fg, 255, 0.5f, 0));

            float sy = y0 + 54f, left = x0 + 12f, right = x0 + pw - 12f;
            o.Add(Rect((left + right) * 0.5f, sy, right - left, 1f, 0, Blend(f.Bg, f.Fg, 0.3f), 255));
            int np = m.Planets.Count, nm = m.Bodies.Count - np;
            float step = np > 0 ? (right - left) / np : 0;
            for (int i = 0; i < np; i++)
            {
                var B = m.Bodies[m.Planets[i]];
                float cx = left + step * (i + 0.5f);
                float d = 2 * (3.5f + 3.5f * Clamp01((float)((B.Radius / 1000.0 - 30.0) / 90.0)));
                o.Add(Disc(cx, sy, d, B.Rgb, 255));
                for (int k = 0; k < B.Moons.Count; k++)
                    o.Add(Disc(cx - (B.Moons.Count - 1) * 2.5f + k * 5f, sy - d * 0.5f - 6f, 3.2f, Lift(m.Bodies[B.Moons[k]].Rgb, f.Bg, f.Fg), 255));
                if (f.Sel == B.Index || B.Moons.Contains(f.Sel))
                    o.Add(new Prim { Kind = PrimKind.Tri, X = cx, Y = sy + d * 0.5f + 7f, W = 6f, H = 5f, Rgb = f.Fg, A = 255 });
            }
            o.Add(Text(x0 + 6, y0 + 72, np + (np == 1 ? " planet, " : " planets, ") + nm + (nm == 1 ? " moon" : " moons"),
                       Blend(f.Bg, f.Fg, 0.75f), 255, 0.34f, 0));
            return x0 + pw;
        }

        static void TopRight(List<Prim> o, MapFacts f, float mapW, float panelRight)
        {
            float x = mapW - 8f, cw = f.CharW / TextScale;
            if (string.IsNullOrEmpty(f.ScaleText) || x - Math.Max(60f, f.ScaleText.Length * cw * 0.3f) <= panelRight + 8f) return;
            int c = Blend(f.Bg, f.Fg, 0.6f);
            o.Add(Rect(x - 30f, 12f, 60f, 1.2f, 0, c, 255));
            o.Add(Rect(x - 60f, 12f, 1.2f, 5f, 0, c, 255));
            o.Add(Rect(x, 12f, 1.2f, 5f, 0, c, 255));
            o.Add(Text(x, 15f, f.ScaleText, c, 255, 0.3f, 2));
        }

        static void SidePanel(List<Prim> o, MapFacts f, float w, float h, float mapW)
        {
            float pw = w - mapW;
            o.Add(Rect(mapW + pw * 0.5f, h * 0.5f, pw, h, 0, f.Bg, 225));
            o.Add(Rect(mapW + 0.75f, h * 0.5f, 1.5f, h, 0, f.Fg, 200));
            float cw = f.CharW / TextScale;
            var lines = f.PanelText.Split('\n');
            float y = 8f;
            for (int i = 0; i < lines.Length; i++)
            {
                bool title = i == 0;
                float scale = title ? 0.46f : TextScale;
                int cols = Math.Max(6, (int)((pw - 16f) / (cw * scale)));
                foreach (var part in Wrap(title ? lines[i].ToUpperInvariant() : lines[i], cols))
                {
                    if (y > h - f.LineH) break;
                    o.Add(Text(mapW + 8f, y, part, title ? f.Fg : Blend(f.Bg, f.Fg, 0.8f), 255, scale, 0));
                    y += title ? f.LineH * 1.5f : f.LineH;
                }
                if (title) { o.Add(Rect(mapW + pw * 0.5f, y - 3f, pw - 16f, 1f, 0, Blend(f.Bg, f.Fg, 0.35f), 255)); y += 2f; }
            }
        }

        public static List<string> Wrap(string line, int cols)
        {
            var o = new List<string>();
            string l = line ?? "";
            while (l.Length > cols)
            {
                int cut = l.LastIndexOf(' ', cols);
                if (cut <= 0) cut = cols;
                o.Add(l.Substring(0, cut));
                l = l.Substring(cut).TrimStart();
            }
            o.Add(l);
            return o;
        }

        static void BottomBar(List<Prim> o, MapFacts f, float h, float mapW)
        {
            if (!f.TouchReady)
            {
                o.Add(Text(8f, h - 16f, "View= in Custom Data  |  touch: TouchScreenAPI mod", Blend(f.Bg, f.Fg, 0.45f), 255, 0.3f, 0));
                return;
            }
            for (int i = 0; i < Buttons.Length; i++)
            {
                float x, y; ButtonBox(i, h, out x, out y);
                float cx = x + ButtonSize * 0.5f, cy = y + ButtonSize * 0.5f;
                bool over = f.CursorOn && f.CursorX >= x && f.CursorX <= x + ButtonSize && f.CursorY >= y && f.CursorY <= y + ButtonSize;
                o.Add(Rect(cx, cy, ButtonSize, ButtonSize, 0, over ? f.Fg : Blend(f.Bg, f.Fg, 0.45f), 255));
                o.Add(Rect(cx, cy, ButtonSize - 2, ButtonSize - 2, 0, over ? Blend(f.Bg, f.Fg, 0.25f) : f.Bg, 235));
                if (Buttons[i] == AllButton) AllIcon(o, cx, cy, ButtonSize - 8, f.Fg);
                else o.Add(Text(cx, cy - 9f, Buttons[i], f.Fg, 255, 0.6f, 1));
            }
            float hx, hy; ButtonBox(Buttons.Length, h, out hx, out hy);
            float cw = f.CharW * 0.3f / TextScale;
            foreach (var hint in Hints)
            {
                if (hx + 4f + hint.Length * cw > mapW - 4f) continue;
                o.Add(Text(hx + 4f, hy + 7f, hint, Blend(f.Bg, f.Fg, 0.55f), 255, 0.3f, 0));
                break;
            }
        }

        /// <summary>The "whole system" button's face: three bodies of falling size, so it reads as "everything".</summary>
        public static void AllIcon(List<Prim> o, float cx, float cy, float size, int rgb)
        {
            o.Add(Disc(cx - size * 0.24f, cy + size * 0.08f, size * 0.46f, rgb, 255));
            o.Add(Disc(cx + size * 0.24f, cy - size * 0.18f, size * 0.30f, rgb, 220));
            o.Add(Disc(cx + size * 0.30f, cy + size * 0.26f, size * 0.18f, rgb, 190));
        }

        /// <summary>A crosshair with a dark outline, drawn last (TouchScreenAPI reports the cursor but draws nothing).</summary>
        public static void Cursor(List<Prim> o, float x, float y, int fg, int bg)
        {
            const float gap = 3f, len = 7f;
            for (int pass = 0; pass < 2; pass++)
            {
                int c = pass == 0 ? bg : 0xFFFFFF;
                float t = pass == 0 ? 3.4f : 1.4f, e = pass == 0 ? 1f : 0f;
                o.Add(Rect(x - gap - len * 0.5f, y, len + e * 2, t, 0, c, 255));
                o.Add(Rect(x + gap + len * 0.5f, y, len + e * 2, t, 0, c, 255));
                o.Add(Rect(x, y - gap - len * 0.5f, t, len + e * 2, 0, c, 255));
                o.Add(Rect(x, y + gap + len * 0.5f, t, len + e * 2, 0, c, 255));
            }
            o.Add(Disc(x, y, 3.2f, bg, 255));
            o.Add(Disc(x, y, 1.8f, fg, 255));
        }

        // ------------------------------------------------------------------ helpers

        public static Prim Rect(float x, float y, float w, float h, float rot, int rgb, byte a)
        { return new Prim { Kind = PrimKind.Rect, X = x, Y = y, W = w, H = h, Rot = rot, Rgb = rgb, A = a }; }
        public static Prim Disc(float x, float y, float d, int rgb, byte a)
        { return new Prim { Kind = PrimKind.Disc, X = x, Y = y, W = d, H = d, Rgb = rgb, A = a }; }
        public static Prim Ring(float x, float y, float d, int rgb, byte a)
        { return new Prim { Kind = PrimKind.Ring, X = x, Y = y, W = d, H = d, Rgb = rgb, A = a }; }
        public static Prim Text(float x, float y, string t, int rgb, byte a, float scale, int align)
        { return new Prim { Kind = PrimKind.Text, X = x, Y = y, Text = t, Rgb = rgb, A = a, Scale = scale, Align = align }; }
        public static Prim Line(float x0, float y0, float x1, float y1, float thick, int rgb, byte a)
        {
            float dx = x1 - x0, dy = y1 - y0, len = (float)Math.Sqrt(dx * dx + dy * dy);
            return new Prim { Kind = PrimKind.Rect, X = (x0 + x1) * 0.5f, Y = (y0 + y1) * 0.5f, W = len + 0.6f, H = thick, Rot = (float)Math.Atan2(dy, dx), Rgb = rgb, A = a };
        }

        public static int Blend(int a, int b, float t)
        {
            int ar = (a >> 16) & 255, ag = (a >> 8) & 255, ab = a & 255, br = (b >> 16) & 255, bg = (b >> 8) & 255, bb = b & 255;
            return ((int)(ar + (br - ar) * t) << 16) | ((int)(ag + (bg - ag) * t) << 8) | (int)(ab + (bb - ab) * t);
        }

        public static int Lift(int rgb, int bg, int fg)
        {
            int m = Math.Max((rgb >> 16) & 255, Math.Max((rgb >> 8) & 255, rgb & 255));
            if (m >= 170) return rgb;
            return m < 8 ? Blend(bg, fg, 0.7f) : Blend(rgb, 0xFFFFFF, 0.35f);
        }

        static float Clamp01(float t) { return t < 0 ? 0 : t > 1 ? 1 : t; }
    }
}
