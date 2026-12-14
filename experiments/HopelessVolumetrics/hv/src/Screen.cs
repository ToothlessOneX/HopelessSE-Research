// A SCREEN, AS A LIST OF SHAPES, WITH NO GAME TYPE ANYWHERE IN IT.
//
// Everything the weather app draws is built here, in this file and the two
// beside it, as a list of Patch: a rectangle, a piece of text, or one of the
// three shape sprites, in pixels, with a packed colour. The plugin turns each
// Patch into one MySprite and nothing else. That split is deliberate and it is
// the same one HopelessSystemMap and HopelessGodsEye use:
//
//   - the layout can be TESTED. test/Face.cs builds every page at five real
//     screen sizes and measures that nothing lands outside its box, that no
//     text is wider than the column it was given, and that the charts map
//     numbers to pixels the way they claim to. A screen that draws its
//     five-day strip off the right-hand edge is as wrong as a model that
//     rains when it should not, and it should be caught the same way.
//   - the layout can be SEEN, by rasterising the same list to a picture
//     outside the game (tools/face/render.py). Every preview in the notes is
//     the real list, not a mock-up.
//
// WHY RECTANGLES AND TEXT AND ALMOST NOTHING ELSE. A text surface script can
// draw any sprite the game has a texture definition for, and
// IMyTextSurface.GetSprites returns exactly the MyLCDTextureDefinition
// subtypes - which in a vanilla install is eleven names: Offline, Online,
// Arrow, Cross, Danger, No Entry, Construction, White screen, Grid and the two
// wide variants (Content/Data/LCDTextures.sbc, read 2026-10-25). Circle,
// CircleHollow, SquareHollow, Triangle and SemiCircle exist as .dds files in
// Content/Textures/Sprites but are NOT in any definition, so a script asking
// for them by name is asking for something GetSprites will never list.
// "SquareSimple" is the one shape name Keen's own screen scripts draw
// (four uses in Sandbox.Game.dll), so it is the one shape this app is built
// out of, plus text.
//
// Shapes other than Rect and Text are therefore OPTIONAL: the layout asks for
// a circle, and the plugin gives it a circle if the surface really lists one
// and a composed rosette of rotated squares if it does not. Nothing in a
// layout depends on a sprite that may not exist.
using System;
using System.Collections.Generic;

namespace HopelessVolumetrics
{
    /// <summary>What a Patch is. Rect and Text always work; the rest are
    /// requests the renderer may compose instead.</summary>
    public enum Shape { Rect, Text, Circle, Triangle, Ring }

    public enum Align { Left, Center, Right }

    /// <summary>One sprite. Position is the CENTRE for shapes, and the
    /// alignment point for text, which is what MySprite does.</summary>
    public struct Patch
    {
        public Shape Shape;
        public float X, Y, W, H;
        public float Rotation;      // radians, shapes only
        public int Rgb;             // 0xRRGGBB
        public int Alpha;           // 0..255
        public string Text;
        public float Scale;         // text only
        public Align Align;

        public float Left { get { return Shape == Shape.Text ? X : X - W * 0.5f; } }
        public float Right { get { return Shape == Shape.Text ? X + W : X + W * 0.5f; } }
        public float Top { get { return Shape == Shape.Text ? Y : Y - H * 0.5f; } }
        public float Bottom { get { return Shape == Shape.Text ? Y + H : Y + H * 0.5f; } }
    }

    /// <summary>A rectangle in screen pixels. Boxes are cut from boxes, which
    /// is the whole of the layout engine - there is no flow, no wrapping and
    /// nothing that can push a later element somewhere unexpected.</summary>
    public struct Box
    {
        public float X, Y, W, H;

        public Box(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }

        public float Right { get { return X + W; } }
        public float Bottom { get { return Y + H; } }
        public float Cx { get { return X + W * 0.5f; } }
        public float Cy { get { return Y + H * 0.5f; } }

        public Box Inset(float d)
        {
            return new Box(X + d, Y + d, Math.Max(0f, W - 2f * d),
                           Math.Max(0f, H - 2f * d));
        }

        public Box Inset(float left, float top, float right, float bottom)
        {
            return new Box(X + left, Y + top, Math.Max(0f, W - left - right),
                           Math.Max(0f, H - top - bottom));
        }

        // THE CUT IS TAKEN BEFORE THE REMAINDER IS WRITTEN, and that order is
        // the whole reason these four methods are written out longhand.
        //
        // Every caller says `Box top = rest.CutTop(h, out rest)`, so the
        // RECEIVER and the OUT PARAMETER are the same variable. A struct
        // instance method takes its receiver by reference, so assigning the
        // out parameter overwrites this very Box mid-call - and a return
        // statement that then reads X, Y, W or H reads the REMAINDER's fields
        // instead of the original's. Written the other way round, the first
        // page built came out with its clock drawn where its hour chart should
        // have been and its five-day strip on top of it (2026-10-25). Capture
        // first, assign second. test/Face.cs proves it with a cut whose
        // receiver and out parameter are the same variable.

        /// <summary>The top h pixels, and what is left below them.</summary>
        public Box CutTop(float h, out Box rest)
        {
            h = Math.Min(h, H);
            Box cut = new Box(X, Y, W, h);
            rest = new Box(X, Y + h, W, H - h);
            return cut;
        }

        public Box CutBottom(float h, out Box rest)
        {
            h = Math.Min(h, H);
            Box cut = new Box(X, Y + H - h, W, h);
            rest = new Box(X, Y, W, H - h);
            return cut;
        }

        public Box CutLeft(float w, out Box rest)
        {
            w = Math.Min(w, W);
            Box cut = new Box(X, Y, w, H);
            rest = new Box(X + w, Y, W - w, H);
            return cut;
        }

        public Box CutRight(float w, out Box rest)
        {
            w = Math.Min(w, W);
            Box cut = new Box(X + W - w, Y, w, H);
            rest = new Box(X, Y, W - w, H);
            return cut;
        }

        /// <summary>Column i of n, with gap pixels between columns.</summary>
        public Box Column(int i, int n, float gap)
        {
            if (n < 1) n = 1;
            float cw = (W - gap * (n - 1)) / n;
            return new Box(X + i * (cw + gap), Y, cw, H);
        }

        public Box Row(int i, int n, float gap)
        {
            if (n < 1) n = 1;
            float rh = (H - gap * (n - 1)) / n;
            return new Box(X, Y + i * (rh + gap), W, rh);
        }

        public bool Holds(Patch p, float slack)
        {
            return p.Left >= X - slack && p.Right <= Right + slack
                && p.Top >= Y - slack && p.Bottom <= Bottom + slack;
        }
    }

    /// <summary>The block's own script colours, turned into something a dense
    /// instrument can be read on.
    ///
    /// Ground and Foreground are HopelessSystemMap's (Core/MapInk.cs), which are
    /// ProcSys v2's, kept to the same numbers on purpose. The reason they exist
    /// is worth repeating because it cost a video to find out: Keen's default
    /// script background is a saturated blue and an LCD LIGHTS IT UP, so a
    /// whole screen drawn in it washes out to an unreadable field. Ground keeps
    /// the player's hue and forces the value dark; Ink lifts a too-dark
    /// foreground until it reads against it.</summary>
    public static class Hue
    {
        public static int Ground(int r, int g, int b)
        {
            int max = Math.Max(r, Math.Max(g, b));
            if (max < 4) return Pack(6, 9, 13);
            double k = 26.0 / max;
            return Pack(C(r * k), C(g * k), C(b * k));
        }

        public static int Foreground(int r, int g, int b)
        {
            int max = Math.Max(r, Math.Max(g, b));
            if (max >= 150) return Pack(r, g, b);
            if (max < 4) return Pack(200, 214, 228);
            double k = 200.0 / max;
            return Pack(C(r * k), C(g * k), C(b * k));
        }

        public static int Pack(int r, int g, int b)
        {
            return (Clamp(r) << 16) | (Clamp(g) << 8) | Clamp(b);
        }

        public static int R(int rgb) { return (rgb >> 16) & 255; }
        public static int G(int rgb) { return (rgb >> 8) & 255; }
        public static int B(int rgb) { return rgb & 255; }

        /// <summary>Mix, 0 gives a and 1 gives b.</summary>
        public static int Mix(int a, int b, double t)
        {
            if (t <= 0.0) return a;
            if (t >= 1.0) return b;
            return Pack((int)(R(a) + (R(b) - R(a)) * t),
                        (int)(G(a) + (G(b) - G(a)) * t),
                        (int)(B(a) + (B(b) - B(a)) * t));
        }

        /// <summary>Scale towards black, for a dimmer version of the same
        /// colour. Used instead of alpha wherever the thing behind is the
        /// background anyway, because an LCD's additive blend makes a
        /// half-alpha white over a dark ground look nothing like a grey.
        /// </summary>
        public static int Dim(int rgb, double k)
        {
            return Pack((int)(R(rgb) * k), (int)(G(rgb) * k), (int)(B(rgb) * k));
        }

        /// <summary>Relative luminance, 0..1, by Rec. 709.</summary>
        public static double Luma(int rgb)
        {
            return (0.2126 * R(rgb) + 0.7152 * G(rgb) + 0.0722 * B(rgb)) / 255.0;
        }

        /// <summary>The WCAG contrast ratio between two colours, 1..21. Used by
        /// the tests: every piece of text this app draws has to clear 3.0
        /// against the ground it lands on, which is the large-text threshold
        /// and about where an LCD across a hangar stops being guesswork.
        /// (Simple luminance, not the gamma-expanded form: an LCD is additive
        /// and already lighter than sRGB assumes, so the gamma step would
        /// flatter the result rather than test it.)</summary>
        public static double Contrast(int a, int b)
        {
            double la = Luma(a) + 0.05, lb = Luma(b) + 0.05;
            return la > lb ? la / lb : lb / la;
        }

        static int C(double v) { return v < 0 ? 0 : (v > 255 ? 255 : (int)v); }
        static int Clamp(int v) { return v < 0 ? 0 : (v > 255 ? 255 : v); }
    }

    /// <summary>Where patches are collected, and the font metrics they are laid
    /// out against. CharW and LineH are MEASURED on the real surface
    /// (MeasureStringInPixels) rather than assumed, because a cockpit screen
    /// and a wide LCD do not agree about them.</summary>
    public sealed class Canvas
    {
        public readonly List<Patch> Items = new List<Patch>();

        /// <summary>The visible surface, in pixels.</summary>
        public float W, H;

        /// <summary>One monospace character at scale 1.</summary>
        public float CharW = 19f, LineH = 30f;

        public int Fg = 0xC8D6E4;
        public int Bg = 0x06090D;

        /// <summary>True when the renderer said the surface really lists a
        /// circle sprite. Layouts never test this; it is for the renderer.
        /// </summary>
        public bool HasCircle, HasTriangle;

        public Canvas(float w, float h) { W = w; H = h; }

        public Box Full { get { return new Box(0f, 0f, W, H); } }

        public float TextWidth(string s, float scale)
        {
            return (s == null ? 0 : s.Length) * CharW * scale;
        }

        public float TextHeight(float scale) { return LineH * scale; }

        /// <summary>The largest scale at which s fits in w pixels, never above
        /// max. Returns 0 when even the smallest legible scale will not fit,
        /// which a caller must handle by shortening the string rather than by
        /// drawing it anyway.</summary>
        public float FitScale(string s, float w, float max, float min)
        {
            if (string.IsNullOrEmpty(s)) return max;
            float want = w / (s.Length * CharW);
            if (want >= max) return max;
            return want >= min ? want : 0f;
        }

        /// <summary>The same, but capped by the box's HEIGHT as well.
        ///
        /// Width alone is not enough and the first build proved it: a clock
        /// given a wide, shallow band fitted "14:00" across 256 pixels at scale
        /// 2.7, which is eighty pixels tall in a fifty-pixel band, and it
        /// printed straight through the date line underneath. Anything laid
        /// out in a box uses this; FitScale is for the few places that are
        /// genuinely width-bound.</summary>
        public float FitBox(string s, Box b, float max, float min, float fill)
        {
            float byH = b.H * fill / Math.Max(0.01f, LineH);
            float m = Math.Min(max, byH);
            if (m < min) m = min;
            float got = FitScale(s, b.W, m, min);
            return got > 0f ? got : min;
        }

        public void Rect(Box b, int rgb) { Rect(b.X, b.Y, b.W, b.H, rgb, 255); }

        public void Rect(Box b, int rgb, int alpha)
        {
            Rect(b.X, b.Y, b.W, b.H, rgb, alpha);
        }

        public void Rect(float x, float y, float w, float h, int rgb, int alpha)
        {
            if (w <= 0f || h <= 0f) return;
            var p = new Patch();
            p.Shape = Shape.Rect;
            p.X = x + w * 0.5f; p.Y = y + h * 0.5f;
            p.W = w; p.H = h;
            p.Rgb = rgb; p.Alpha = alpha;
            Items.Add(p);
        }

        /// <summary>A rectangle about its own centre, turned. For arrows, hands
        /// and the segments of a polyline.</summary>
        public void Spun(float cx, float cy, float w, float h, float rot,
                         int rgb, int alpha)
        {
            if (w <= 0f || h <= 0f) return;
            var p = new Patch();
            p.Shape = Shape.Rect;
            p.X = cx; p.Y = cy; p.W = w; p.H = h;
            p.Rotation = rot; p.Rgb = rgb; p.Alpha = alpha;
            Items.Add(p);
        }

        public void Shaped(Shape s, float cx, float cy, float w, float h,
                           float rot, int rgb, int alpha)
        {
            var p = new Patch();
            p.Shape = s;
            p.X = cx; p.Y = cy; p.W = w; p.H = h;
            p.Rotation = rot; p.Rgb = rgb; p.Alpha = alpha;
            Items.Add(p);
        }

        /// <summary>A line from a to b, as one turned rectangle. Thickness is
        /// in pixels and is honest: a 1 px line on a 2048 texture seen from
        /// across a room is invisible, so nothing here asks for one.</summary>
        public void Line(float x0, float y0, float x1, float y1, float thick,
                         int rgb, int alpha)
        {
            float dx = x1 - x0, dy = y1 - y0;
            float len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 0.01f) return;
            Spun((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, len, thick,
                 (float)Math.Atan2(dy, dx), rgb, alpha);
        }

        /// <summary>Text. x is the alignment point: the left edge, the centre
        /// or the right edge. W is filled in with the measured width so the
        /// tests can see where it actually ends.</summary>
        public void Text(string s, float x, float y, float scale, int rgb,
                         Align align, int alpha)
        {
            if (string.IsNullOrEmpty(s)) return;
            var p = new Patch();
            p.Shape = Shape.Text;
            p.Text = s;
            p.Scale = scale;
            p.Align = align;
            p.W = TextWidth(s, scale);
            p.H = TextHeight(scale);
            p.X = align == Align.Left ? x
                : align == Align.Center ? x - p.W * 0.5f : x - p.W;
            p.Y = y;
            p.Rgb = rgb; p.Alpha = alpha;
            Items.Add(p);
        }

        public void Text(string s, float x, float y, float scale, int rgb,
                         Align align)
        {
            Text(s, x, y, scale, rgb, align, 255);
        }

        /// <summary>One line of text inside a box, vertically centred, clipped
        /// to the characters that fit rather than overflowing.</summary>
        public void Label(Box b, string s, float scale, int rgb, Align align)
        {
            if (string.IsNullOrEmpty(s)) return;
            // A hair of tolerance, because a string fitted to exactly the
            // box's width lost its last character to floating-point rounding
            // ("cloud 8/8" came out "cloud 8/") on the first build.
            int fits = (int)(b.W / Math.Max(0.01f, CharW * scale) + 0.002f);
            if (fits < 1) return;
            if (s.Length > fits) s = s.Substring(0, fits);
            float y = b.Y + (b.H - TextHeight(scale)) * 0.5f;
            float x = align == Align.Left ? b.X
                    : align == Align.Center ? b.Cx : b.Right;
            Text(s, x, y, scale, rgb, align);
        }

        /// <summary>A hairline rule across a box, at its vertical centre.
        /// </summary>
        public void Rule(Box b, float thick, int rgb, int alpha)
        {
            Rect(b.X, b.Cy - thick * 0.5f, b.W, thick, rgb, alpha);
        }

        /// <summary>A hollow rectangle, drawn as four fills, because
        /// SquareHollow is not a sprite any surface lists.</summary>
        public void Frame(Box b, float thick, int rgb, int alpha)
        {
            Rect(b.X, b.Y, b.W, thick, rgb, alpha);
            Rect(b.X, b.Bottom - thick, b.W, thick, rgb, alpha);
            Rect(b.X, b.Y + thick, thick, b.H - 2f * thick, rgb, alpha);
            Rect(b.Right - thick, b.Y + thick, thick, b.H - 2f * thick,
                 rgb, alpha);
        }

        /// <summary>A dotted rule, for a threshold line that must not be
        /// mistaken for data.</summary>
        public void Dotted(float x0, float x1, float y, float thick, float dash,
                           int rgb, int alpha)
        {
            for (float x = x0; x < x1; x += dash * 2f)
                Rect(x, y - thick * 0.5f, Math.Min(dash, x1 - x), thick,
                     rgb, alpha);
        }
    }
}
