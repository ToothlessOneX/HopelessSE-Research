// THE GALAXY MAP'S LOOK, AS A LIST OF SHAPES.
//
// Owner, 2026-09-21, after seeing the first map in game: "I was expecting a
// more finished looking map", with a screenshot of a Starfield star map as the
// bar. What that screenshot has, and what this file draws:
//
//   * space, not a coloured sheet: a near-black ground (MapInk.Ground) with a
//     faint field of stars behind everything, drifting slightly as the view
//     turns;
//   * a star that glows, in its class colour;
//   * planets as lit spheres -- the half facing away from the star in shadow,
//     a soft highlight toward it -- and the ones you have not set foot on as
//     dark silhouettes with a rim;
//   * thin, faint orbits (polylines: the hollow-circle sprite's ring is 3% of
//     its size, 12 px thick on a big orbit, and v2's disc-minus-disc trick
//     paints the ground over the starfield);
//   * a system panel top left -- designation, star, a strip of the system's
//     bodies in orbit order with moons as dots, and a survey bar;
//   * tags, a selection ring, a marker for you, a mark on bodies with a trade
//     post, and a button bar that says what the buttons do.
//
// Everything here is ARITHMETIC ON SHAPES: no game type. Plugin/MapScript.cs
// turns each Prim into one MySprite, one for one, and tools/MapPreview.cs +
// tools/mappreview.py draw the same list with the game's own sprite textures,
// so the look can be seen and checked before anyone loads a world.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public enum PrimKind { Rect, Disc, Half, Ring, Tri, Text, Image }

    /// <summary>
    /// One sprite. Rect = SquareSimple, Disc = Circle, Half = SemiCircle (the
    /// TOP half of a disc of size W x H, flat edge through the centre -- read off
    /// Semi_Circle.dds), Ring = CircleHollow, Tri = Triangle (apex up),
    /// Image = a generated texture named in Text (a body's own face).
    /// Rot is radians, clockwise on screen, about the centre. For Text, X/Y is
    /// the anchor (top-left, top-centre or top-right by Align 0/1/2).
    /// </summary>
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

    /// <summary>What the scene needs to know that GalaxyView does not.</summary>
    public sealed class MapFacts
    {
        public int Fg = 0xB3EDFF, Bg = 0x000F1A;          // after MapInk
        public Func<int, bool> VisitedBody = b => false;
        public Func<int, bool> KnownSystem = s => false;
        public Func<int, int> PostsOn = b => 0;
        public int Explored, StarsTotal;
        public int Focus = -1;                             // the system the view is about (-1: galaxy)
        public int Current = -1;                           // the system you are in
        public int SelKind = -1, Sel = -1;                 // -1 none; else (int)MapKind and index
        public string PanelText;                           // the selection panel, or null
        public int LabelLevel = 2;
        public float CharW = 7f, LineH = 12f;              // at TextScale, measured by the surface
        public bool TouchReady;
        public string[] Buttons = { "+", "-", "<", ">", MapScene.GalaxyButton };
        public string ScaleText = "";
        public uint Seed = 1;                              // the starfield's; per screen
        public double RingMetres;                          // galaxy range rings (the lattice spacing); 0 none
        public Func<int, string> LabelOf = i => null;      // body label (short)
        public Func<int, int> BodyRgb = b => 0xCCCCCC;     // the colour GalaxyView gives the same body
        public Func<int, string> IconOf = b => null;       // a visited body's own face (generated texture), or null
        public bool CursorOn;                              // TouchScreenAPI says the player is aiming at this screen
        public float CursorX, CursorY;                     // where, in surface pixels
        public int HoverKind = -1, Hover = -1;             // what is under the cursor (as SelKind/Sel)
    }

    public static class MapScene
    {
        public const float TextScale = 0.4f;
        public const float PanelFrac = 0.36f;
        public const int ButtonSize = 26, ButtonStep = 30, ButtonMargin = 6, ButtonBottom = 30;
        public const int PostRgb = 0xFFB03C;

        /// <summary>
        /// The galaxy button's label: drawn as a small spiral galaxy, not a
        /// letter. It was "G" -- and G is the build menu's key, so the owner read
        /// it as a keybind (2026-09-21). Nothing on the map reads the keyboard;
        /// every control is the left mouse button through TouchScreenAPI.
        /// </summary>
        public const string GalaxyButton = "\u0002galaxy";

        // Each hint: text, then the galaxy icon, then text. The first that fits is drawn.
        static readonly string[][] Hints = {
            new[] { "+ - zoom   < > turn   ", " galaxy   tap: select, again: open" },
            new[] { "+ - zoom   < > turn   ", " galaxy" },
            new[] { "zoom / turn / ", " galaxy" } };

        /// <summary>Where button i is: the same box MapScript hit-tests.</summary>
        public static void ButtonBox(int i, float h, out float x, out float y)
        {
            x = ButtonMargin + i * ButtonStep; y = h - ButtonBottom;
        }

        // ------------------------------------------------------------------ build

        public static List<Prim> Build(GalaxyView v, MapFacts f, float w, float h, float mapW)
        {
            var o = new List<Prim>(700);
            int fg = f.Fg, bg = f.Bg;
            o.Add(Rect(w * 0.5f, h * 0.5f, w, h, 0, bg, 255));
            Starfield(o, f, w, h, v.Yaw);

            // orbits, behind everything that sits on them
            foreach (var ob in v.Orbits)
                Ellipse(o, ob.X, ob.Y, ob.Rx, ob.Ry, fg, (byte)(ob.Moon ? 60 : 95), 1.2f, mapW, h);

            // galaxy scale: range rings round the system you are in
            if (f.Focus < 0 && f.Current >= 0) RangeRings(o, v, f, mapW, h);

            // where each system's star is, for lighting its bodies
            var starAt = new Dictionary<int, float[]>();
            foreach (var it in v.Items) if (it.Kind == MapKind.Star) starAt[it.Index] = new[] { it.X, it.Y };

            var want = new List<KeyValuePair<MapItem, string>>(); var rank = new List<int>();
            foreach (var it in v.Items)
            {
                if (it.X < -16 || it.X > mapW + 16) continue;
                bool sel = f.Sel >= 0 && it.Index == f.Sel && (it.Kind == MapKind.Star) == (f.SelKind == (int)MapKind.Star) && it.Kind != MapKind.Player;
                switch (it.Kind)
                {
                    case MapKind.Star: StarShape(o, v, it, f, sel); break;
                    case MapKind.Planet:
                    case MapKind.Moon:
                    {
                        float[] s;
                        int sys = v.Bodies != null && it.Index < v.Bodies.Count ? v.Bodies[it.Index].System : -1;
                        starAt.TryGetValue(sys, out s);
                        BodyShape(o, it, f, s, sel, f.VisitedBody(it.Index), f.PostsOn(it.Index) > 0);
                        break;
                    }
                    case MapKind.Player: PlayerShape(o, it, fg); continue;
                }
                bool hover = !sel && f.Hover >= 0 && it.Index == f.Hover && (it.Kind == MapKind.Star) == (f.HoverKind == (int)MapKind.Star);
                if (hover) o.Add(Ring(it.X, it.Y, it.R * (it.Kind == MapKind.Star && it.R >= 8f ? 2.6f : 2f) + 12f, f.Fg, 130));
                string text; int r;
                LabelFor(v, it, f, sel || hover, out text, out r);
                if (text != null) { want.Add(new KeyValuePair<MapItem, string>(it, text)); rank.Add(r); }
            }

            int max = f.LabelLevel == 0 ? 2 : f.LabelLevel == 1 ? 12 : f.LabelLevel == 2 ? 25 : 45;
            var placed = GalaxyView.PlaceLabels(want, rank, f.CharW, f.LineH, mapW, h - (f.TouchReady ? ButtonBottom + 4 : 0), max);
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

            float panelRight = 0f;
            if (f.Focus >= 0 && v.Stars != null && f.Focus < v.Stars.Count) panelRight = SystemPanel(o, v, f, mapW, h);
            TopRight(o, f, mapW, panelRight);
            if (f.PanelText != null) SidePanel(o, f, w, h, mapW);
            BottomBar(o, f, h, mapW);
            if (f.CursorOn) Cursor(o, f.CursorX, f.CursorY, f.Fg, f.Bg);
            return o;
        }

        // ------------------------------------------------------------------ space

        /// <summary>
        /// A fixed scatter of dim points, one per 2600 square pixels, from the
        /// screen's own seed so it does not shimmer. It slides a little with the
        /// view's yaw, which is what makes turning the map read as turning.
        /// </summary>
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

        /// <summary>An axis-aligned ellipse as a closed polyline, segments about 9 px long.</summary>
        public static void Ellipse(List<Prim> o, float cx, float cy, float rx, float ry, int rgb, byte a, float thick, float w, float h)
        {
            if (rx < 1 || ry < 0.2f) return;
            if (cx + rx < 0 || cx - rx > w || cy + ry < 0 || cy - ry > h) return;
            int n = (int)(2 * Math.PI * Math.Max(rx, ry) / 9.0);
            if (n < 24) n = 24; if (n > 120) n = 120;
            float px = cx + rx, py = cy;
            for (int i = 1; i <= n; i++)
            {
                double t = i * 2 * Math.PI / n;
                float x = cx + (float)(rx * Math.Cos(t)), y = cy + (float)(ry * Math.Sin(t));
                if (!((px < 0 && x < 0) || (px > w && x > w) || (py < 0 && y < 0) || (py > h && y > h)))
                    o.Add(Line(px, py, x, y, thick, rgb, a));
                px = x; py = y;
            }
        }

        /// <summary>
        /// Distance rings on the galactic plane round the system you are in, one
        /// per lattice spacing (the nearest neighbours sit on the first), so the
        /// galaxy view has depth and a sense of how far "next door" is.
        /// </summary>
        static void RangeRings(List<Prim> o, GalaxyView v, MapFacts f, float w, float h)
        {
            MapItem cur = default(MapItem); bool have = false;
            foreach (var it in v.Items) if (it.Kind == MapKind.Star && it.Index == f.Current) { cur = it; have = true; }
            if (!have || f.RingMetres <= 0) return;
            double sp = Math.Sin(v.Pitch);
            for (int k = 1; k <= 3; k++)
            {
                float rx = (float)(f.RingMetres * k / v.Mpp), ry = (float)(rx * sp);
                if (rx < 20) continue;
                Ellipse(o, cur.X, cur.Y, rx, ry, f.Fg, 70, 1f, w, h);
                if (cur.X + rx + 4 < w - 40)
                    o.Add(Text(cur.X + rx + 3, cur.Y - 6, (f.RingMetres * k / 1e6).ToString("0") + "k km", Blend(f.Bg, f.Fg, 0.45f), 255, 0.3f, 0));
            }
        }

        // ------------------------------------------------------------------ things

        static void StarShape(List<Prim> o, GalaxyView v, MapItem it, MapFacts f, bool sel)
        {
            int c = it.Rgb;
            float r = it.R;
            bool detail = r >= 8f;
            if (!it.Known)
            {
                o.Add(Disc(it.X, it.Y, r * 3.4f, c, 26));
                o.Add(Disc(it.X, it.Y, r * 1.9f, Blend(c, f.Bg, 0.3f), 235));
            }
            else if (detail)
            {
                // corona: widening, fading discs in the star's colour
                o.Add(Disc(it.X, it.Y, r * 7.0f, c, 16));
                o.Add(Disc(it.X, it.Y, r * 5.0f, c, 30));
                o.Add(Disc(it.X, it.Y, r * 3.6f, c, 55));
                o.Add(Disc(it.X, it.Y, r * 2.7f, c, 110));
                o.Add(Disc(it.X, it.Y, r * 2.0f, Blend(c, 0xFFFFFF, 0.35f), 255));
                o.Add(Disc(it.X, it.Y, r * 1.35f, Blend(c, 0xFFFFFF, 0.75f), 255));
            }
            else
            {
                o.Add(Disc(it.X, it.Y, r * 5.5f, c, 20));
                o.Add(Disc(it.X, it.Y, r * 3.2f, c, 60));
                o.Add(Disc(it.X, it.Y, r * 2.2f, Blend(c, 0xFFFFFF, 0.45f), 255));
            }
            if (it.Current)
            {
                float d = (detail ? r * 2.6f : r * 2f) + 10f;
                o.Add(Ring(it.X, it.Y, d, f.Fg, 150));
            }
            if (sel)
            {
                float d = (detail ? r * 2.6f : r * 2f) + 16f;
                o.Add(Ring(it.X, it.Y, d, f.Fg, 235));
            }
        }

        static void BodyShape(List<Prim> o, MapItem it, MapFacts f, float[] star, bool sel, bool visited, bool post)
        {
            float d = it.R * 2;
            if (visited)
            {
                string icon = f.IconOf(it.Index);
                if (icon != null) o.Add(new Prim { Kind = PrimKind.Image, X = it.X, Y = it.Y, W = d, H = d, Rgb = 0xFFFFFF, A = 255, Text = icon });
                else o.Add(Disc(it.X, it.Y, d, it.Rgb, 255));
                if (star != null)
                {
                    // Night side: the half facing away from the star. SemiCircle's
                    // filled half points UP (0,-1); rotating by t clockwise points it
                    // at (sin t, -cos t), so t = atan2(ax, -ay) points it at "away".
                    float ax = it.X - star[0], ay = it.Y - star[1];
                    float len = (float)Math.Sqrt(ax * ax + ay * ay);
                    if (len > 0.5f)
                    {
                        float rot = (float)Math.Atan2(ax, -ay);
                        o.Add(new Prim { Kind = PrimKind.Half, X = it.X, Y = it.Y, W = d, H = d, Rot = rot, Rgb = 0x000000, A = 150 });
                        float hx = -ax / len, hy = -ay / len;
                        o.Add(Disc(it.X + hx * it.R * 0.32f, it.Y + hy * it.R * 0.32f, d * 0.5f, 0xFFFFFF, 45));
                    }
                }
            }
            else
            {
                o.Add(Disc(it.X, it.Y, d + 2f, Blend(f.Bg, f.Fg, 0.38f), 255));
                o.Add(Disc(it.X, it.Y, d, Blend(f.Bg, it.Rgb, 0.16f), 255));
            }
            if (post)
            {
                float px = it.X + it.R * 0.75f + 4f, py = it.Y - it.R * 0.75f - 4f;
                o.Add(Rect(px, py, 6.5f, 6.5f, (float)(Math.PI / 4), f.Bg, 255));
                o.Add(Rect(px, py, 4.5f, 4.5f, (float)(Math.PI / 4), PostRgb, 255));
            }
            if (sel) o.Add(Ring(it.X, it.Y, d + 10f, f.Fg, 235));
        }

        static void PlayerShape(List<Prim> o, MapItem it, int fg)
        {
            o.Add(Disc(it.X, it.Y, 4f, fg, 255));
            o.Add(new Prim { Kind = PrimKind.Tri, X = it.X, Y = it.Y - 9f, W = 9f, H = 8f, Rot = (float)Math.PI, Rgb = fg, A = 255 });
        }

        static void LabelFor(GalaxyView v, MapItem it, MapFacts f, bool sel, out string text, out int rank)
        {
            text = null; rank = 9;
            if (it.Kind == MapKind.Star)
            {
                if (!it.Known && !sel && !it.Current) return;
                var st = v.Stars[it.Index];
                text = "S" + it.Index + " " + Catalogue.StarName[st.Class] + (it.Known ? "" : " ?");
                rank = sel ? 0 : it.Current ? 1 : 4;
            }
            else if (it.Kind == MapKind.Planet || it.Kind == MapKind.Moon)
            {
                text = f.LabelOf(it.Index);
                rank = sel ? 0 : it.Kind == MapKind.Planet ? 2 : 5;
            }
            if (text != null && sel) text = "\u0001" + text.ToUpperInvariant();
        }

        // ------------------------------------------------------------------ panels

        /// <summary>
        /// Top left, over the map: the system you are looking at. Designation and
        /// star; its bodies in orbit order as a strip (moons as dots above their
        /// planet), lit if visited; how much of it you have walked on.
        /// </summary>
        /// <returns>The panel's right edge, so nothing at the top right is drawn over it.</returns>
        static float SystemPanel(List<Prim> o, GalaxyView v, MapFacts f, float w, float h)
        {
            int s = f.Focus;
            var st = v.Stars[s];
            float pw = Math.Min(236f, w * 0.5f), ph = 104f, x0 = 8f, y0 = 8f;
            bool known = v.Bodies != null && f.KnownSystem(s);
            o.Add(Rect(x0 + pw * 0.5f, y0 + ph * 0.5f, pw, ph, 0, f.Bg, 205));
            o.Add(Rect(x0 + pw * 0.5f, y0 + 0.75f, pw, 1.5f, 0, f.Fg, 220));
            o.Add(Text(x0 + 6, y0 + 5, "SYSTEM", Blend(f.Bg, f.Fg, 0.6f), 255, 0.32f, 0));
            o.Add(Text(x0 + 6, y0 + 16, "S" + s, f.Fg, 255, 0.62f, 0));
            o.Add(Text(x0 + pw - 6, y0 + 5, "STAR", Blend(f.Bg, f.Fg, 0.6f), 255, 0.32f, 2));
            o.Add(Text(x0 + pw - 6, y0 + 16, Catalogue.StarName[st.Class] + "  " + st.Luminosity.ToString("0.00") + " L",
                       Lift(BodyKind.StarRgb(st.Class), f.Bg, f.Fg), 255, 0.42f, 2));

            // the strip
            var planets = new List<int>(); var moons = new Dictionary<int, List<int>>();
            int visited = 0, total = 0;
            if (known)
                foreach (int b in v.BodiesOf(s))
                {
                    total++; if (f.VisitedBody(b)) visited++;
                    var bd = v.Bodies[b];
                    if (!bd.IsMoon) planets.Add(b);
                    else { List<int> l; if (!moons.TryGetValue(bd.Parent, out l)) moons[bd.Parent] = l = new List<int>(); l.Add(b); }
                }
            planets.Sort((a, b) => v.Bodies[a].OrbitAu.CompareTo(v.Bodies[b].OrbitAu));
            float sy = y0 + 58f, left = x0 + 18f, right = x0 + pw - 12f;
            o.Add(Rect((left + right) * 0.5f, sy, right - left, 1f, 0, Blend(f.Bg, f.Fg, 0.3f), 255));
            o.Add(Disc(left - 8f, sy, 9f, BodyKind.StarRgb(st.Class), 255));
            float step = planets.Count > 0 ? (right - left - 8f) / Math.Max(1, planets.Count) : 0;
            for (int i = 0; i < planets.Count; i++)
            {
                int b = planets[i];
                float cx = left + 8f + step * (i + 0.5f);
                float d = 2 * (3.5f + 3.5f * Clamp01((float)((v.Bodies[b].Radius / 1000.0 - 30.0) / 90.0)));
                bool vis = f.VisitedBody(b);
                if (vis) o.Add(Disc(cx, sy, d, f.BodyRgb(b), 255));
                else { o.Add(Disc(cx, sy, d + 2, Blend(f.Bg, f.Fg, 0.38f), 255)); o.Add(Disc(cx, sy, d, f.Bg, 255)); }
                if (f.PostsOn(b) > 0) o.Add(Rect(cx, sy + d * 0.5f + 5f, 4f, 4f, (float)(Math.PI / 4), PostRgb, 255));
                List<int> ms;
                if (moons.TryGetValue(b, out ms))
                    for (int k = 0; k < ms.Count; k++)
                        o.Add(Disc(cx - (ms.Count - 1) * 2.5f + k * 5f, sy - d * 0.5f - 6f, 3.2f,
                                   f.VisitedBody(ms[k]) ? Lift(f.BodyRgb(ms[k]), f.Bg, f.Fg) : Blend(f.Bg, f.Fg, 0.4f), 255));
                if (f.SelKind != (int)MapKind.Star && (f.Sel == b || (ms != null && ms.Contains(f.Sel))))
                    o.Add(new Prim { Kind = PrimKind.Tri, X = cx, Y = sy + d * 0.5f + 11f, W = 6f, H = 5f, Rgb = f.Fg, A = 255 });
            }
            if (!known || total == 0)
                o.Add(Text(x0 + 6, sy - 6, "unexplored", Blend(f.Bg, f.Fg, 0.6f), 255, 0.38f, 0));

            // survey
            float pct = total == 0 ? 0f : visited / (float)total;
            o.Add(Text(x0 + 6, y0 + 76, "SURVEY", Blend(f.Bg, f.Fg, 0.6f), 255, 0.32f, 0));
            o.Add(Text(x0 + pw - 6, y0 + 76, ((int)Math.Round(pct * 100)) + "%", f.Fg, 255, 0.36f, 2));
            float bx0 = x0 + 6, bw = pw - 12, by = y0 + 94;
            o.Add(Rect(bx0 + bw * 0.5f, by, bw, 3f, 0, Blend(f.Bg, f.Fg, 0.22f), 255));
            if (pct > 0) o.Add(Rect(bx0 + bw * pct * 0.5f, by, bw * pct, 3f, 0, f.Fg, 255));
            return x0 + pw;
        }


        /// <summary>
        /// Top right of the map: how much of the galaxy is explored, and a scale
        /// bar. Each is drawn only where it clears the system panel -- on a
        /// narrow map (a selection open) the owner's video showed "EXPLORED"
        /// printed over the panel's "STAR".
        /// </summary>
        static void TopRight(List<Prim> o, MapFacts f, float mapW, float panelRight)
        {
            float x = mapW - 8f, cw = f.CharW / TextScale;
            string ex = "EXPLORED " + f.Explored + "/" + f.StarsTotal;
            if (x - ex.Length * cw * 0.34f > panelRight + 8f)
                o.Add(Text(x, 8f, ex, Blend(f.Bg, f.Fg, 0.75f), 255, 0.34f, 2));
            if (!string.IsNullOrEmpty(f.ScaleText) && x - Math.Max(60f, f.ScaleText.Length * cw * 0.3f) > panelRight + 8f)
            {
                o.Add(Rect(x - 30f, 28f, 60f, 1.2f, 0, Blend(f.Bg, f.Fg, 0.6f), 255));
                o.Add(Rect(x - 60f, 28f, 1.2f, 5f, 0, Blend(f.Bg, f.Fg, 0.6f), 255));
                o.Add(Rect(x, 28f, 1.2f, 5f, 0, Blend(f.Bg, f.Fg, 0.6f), 255));
                o.Add(Text(x, 31f, f.ScaleText, Blend(f.Bg, f.Fg, 0.6f), 255, 0.3f, 2));
            }
        }

        /// <summary>
        /// The selection's details, right of the map. Every line is wrapped to
        /// the panel's width (the owner's video showed "1,780 km to surface" and
        /// "gravity 1.32 g" running off the glass), the title included.
        /// </summary>
        static void SidePanel(List<Prim> o, MapFacts f, float w, float h, float mapW)
        {
            float pw = w - mapW;
            o.Add(Rect(mapW + pw * 0.5f, h * 0.5f, pw, h, 0, f.Bg, 225));
            o.Add(Rect(mapW + 0.75f, h * 0.5f, 1.5f, h, 0, f.Fg, 200));
            float cw = f.CharW / TextScale;                         // advance at scale 1
            var lines = f.PanelText.Split(new[] { '\n' });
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

        /// <summary>Break a line at spaces into pieces of at most cols characters.</summary>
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
            for (int i = 0; i < f.Buttons.Length; i++)
            {
                float x, y; ButtonBox(i, h, out x, out y);
                float cx = x + ButtonSize * 0.5f, cy = y + ButtonSize * 0.5f;
                bool over = f.CursorOn && f.CursorX >= x && f.CursorX <= x + ButtonSize && f.CursorY >= y && f.CursorY <= y + ButtonSize;
                o.Add(Rect(cx, cy, ButtonSize, ButtonSize, 0, over ? f.Fg : Blend(f.Bg, f.Fg, 0.45f), 255));
                o.Add(Rect(cx, cy, ButtonSize - 2, ButtonSize - 2, 0, over ? Blend(f.Bg, f.Fg, 0.25f) : f.Bg, 235));
                if (f.Buttons[i] == GalaxyButton) GalaxyIcon(o, cx, cy, ButtonSize - 6, f.Fg);
                else o.Add(Text(cx, cy - 9f, f.Buttons[i], f.Fg, 255, 0.6f, 1));
            }
            float hx, hy; ButtonBox(f.Buttons.Length, h, out hx, out hy);
            // the longest hint that fits beside the buttons
            float cw = f.CharW * 0.3f / TextScale, icon = 14f;
            foreach (var hint in Hints)
            {
                float a = hint[0].Length * cw, b = hint[1].Length * cw;
                if (hx + 4f + a + icon + b > mapW - 4f) continue;
                int dim = Blend(f.Bg, f.Fg, 0.55f);
                o.Add(Text(hx + 4f, hy + 7f, hint[0], dim, 255, 0.3f, 0));
                GalaxyIcon(o, hx + 4f + a + icon * 0.5f, hy + 13f, icon, dim);
                o.Add(Text(hx + 4f + a + icon, hy + 7f, hint[1], dim, 255, 0.3f, 0));
                break;
            }
        }

        /// <summary>
        /// Where the player is pointing. TouchScreenAPI reports the cursor but
        /// draws nothing -- the screen's script has to (owner, 2026-09-21: "I do
        /// not see a cursor on the screen ... makes it hard to click on
        /// anything"). A crosshair with a dark outline, so it reads on the star,
        /// the ground and a lit planet alike; drawn last, over everything.
        /// </summary>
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

        /// <summary>
        /// A small spiral galaxy in size x size: a bright core and two trailing
        /// arms of dots on a logarithmic spiral, squashed to look tilted.
        /// </summary>
        public static void GalaxyIcon(List<Prim> o, float cx, float cy, float size, int rgb)
        {
            float r = size * 0.5f;
            o.Add(Disc(cx, cy, r * 1.25f, rgb, 50));
            for (int arm = 0; arm < 2; arm++)
                for (int k = 0; k < 7; k++)
                {
                    double t = k / 6.0;                                   // 0 at the core, 1 at the tip
                    double ang = arm * Math.PI + t * 2.6;
                    double rad = r * (0.18 + 0.80 * t);
                    float x = cx + (float)(rad * Math.Cos(ang)), y = cy + (float)(rad * Math.Sin(ang) * 0.62);
                    o.Add(Disc(x, y, Math.Max(1.4f, size * (0.13f - 0.07f * (float)t)), rgb, (byte)(255 - 150 * t)));
                }
            o.Add(Disc(cx, cy, r * 0.42f, rgb, 255));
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
            float dx = x1 - x0, dy = y1 - y0;
            float len = (float)Math.Sqrt(dx * dx + dy * dy);
            return new Prim { Kind = PrimKind.Rect, X = (x0 + x1) * 0.5f, Y = (y0 + y1) * 0.5f, W = len + 0.6f, H = thick,
                              Rot = (float)Math.Atan2(dy, dx), Rgb = rgb, A = a };
        }

        public static int Blend(int a, int b, float t)
        {
            int ar = (a >> 16) & 255, ag = (a >> 8) & 255, ab = a & 255;
            int br = (b >> 16) & 255, bg = (b >> 8) & 255, bb = b & 255;
            return ((int)(ar + (br - ar) * t) << 16) | ((int)(ag + (bg - ag) * t) << 8) | (int)(ab + (bb - ab) * t);
        }

        /// <summary>A colour made readable as text on the ground: at least as bright as 70% of the ink.</summary>
        public static int Lift(int rgb, int bg, int fg)
        {
            int m = Math.Max((rgb >> 16) & 255, Math.Max((rgb >> 8) & 255, rgb & 255));
            if (m >= 170) return rgb;
            return m < 8 ? Blend(bg, fg, 0.7f) : Blend(rgb, 0xFFFFFF, 0.35f);
        }

        static float Clamp01(float t) { return t < 0 ? 0 : t > 1 ? 1 : t; }
    }
}
