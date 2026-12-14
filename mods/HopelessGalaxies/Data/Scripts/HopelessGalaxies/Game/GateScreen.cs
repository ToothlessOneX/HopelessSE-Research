// THE DIAL'S OWN SCREEN: this gate's address in glyphs, the address being dialled with its locked glyphs lit,
// and the state in words. Drawn with sprites straight onto the panel (content type SCRIPT, no script), every
// quarter second. Glyphs are drawn from Core/GateGlyphs.cs: lines are rotated squares, stars are circles.
using System;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRageMath;
using HopelessGalaxies.Core;

namespace HopelessGalaxies
{
    public static class GateScreen
    {
        static readonly Color Bg = new Color(10, 14, 24), Ink = new Color(140, 200, 255), Lit = new Color(255, 190, 90), Dim = new Color(70, 80, 100);

        public static void Draw(GateDial d)
        {
            if (MyAPIGateway.Utilities == null || MyAPIGateway.Utilities.IsDedicated) return;
            var s = d.Panel as IMyTextSurface;
            if (s == null || !d.Panel.IsFunctional) return;
            if (s.ContentType != ContentType.SCRIPT) s.ContentType = ContentType.SCRIPT;
            if (!string.IsNullOrEmpty(s.Script)) s.Script = "";
            var size = s.SurfaceSize;
            var off = (s.TextureSize - size) * 0.5f;
            float w = size.X, h = size.Y;
            using (var f = s.DrawFrame())
            {
                f.Add(new MySprite(SpriteType.TEXTURE, "SquareSimple", off + size * 0.5f, size, Bg));
                Text(f, "HOPELESSGATE", off + new Vector2(w * 0.5f, h * 0.04f), 0.9f * w / 512f, Ink);
                var a = d.Address;
                Text(f, a != null ? "THIS GATE  " + Gates.SystemName(d.System).ToUpperInvariant() : "NO ADDRESS YET", off + new Vector2(w * 0.5f, h * 0.15f), 0.6f * w / 512f, Dim);
                if (a != null) Row(f, a, a.Count, off + new Vector2(0, h * 0.30f), w, Ink, Ink);
                if (d.State != GateState.Idle && d.Dialling != null)
                {
                    Text(f, "DIALLING", off + new Vector2(w * 0.5f, h * 0.45f), 0.6f * w / 512f, Dim);
                    Row(f, d.Dialling, d.State == GateState.Open ? d.Dialling.Count : d.Locked, off + new Vector2(0, h * 0.60f), w, Lit, Dim);
                }
                else if (d.State == GateState.Open && d.Peer != null && d.Peer.Address != null)
                {
                    Text(f, "INCOMING", off + new Vector2(w * 0.5f, h * 0.45f), 0.6f * w / 512f, Dim);
                    Row(f, d.Peer.Address, d.Peer.Address.Count, off + new Vector2(0, h * 0.60f), w, Lit, Dim);
                }
                string st = d.Ring == null ? "NO RING: " + (d.RingWhy ?? "") : d.Status;
                Text(f, Wrap(st.ToUpperInvariant(), 34), off + new Vector2(w * 0.5f, h * 0.76f), 0.55f * w / 512f, d.State == GateState.Open ? Lit : Ink);
            }
        }

        static void Text(MySpriteDrawFrame f, string t, Vector2 at, float scale, Color c)
        {
            var sp = MySprite.CreateText(t, "Monospace", c, scale, TextAlignment.CENTER);
            sp.Position = at; f.Add(sp);
        }

        static string Wrap(string t, int cols)
        {
            if (t.Length <= cols) return t;
            int cut = t.LastIndexOf(' ', cols); if (cut < 8) cut = cols;
            return t.Substring(0, cut) + "\n" + Wrap(t.Substring(cut).TrimStart(), cols);
        }

        /// <summary>An address as a row of glyphs across the screen; the first `lit` in `on`, the rest in `off`.</summary>
        static void Row(MySpriteDrawFrame f, GateAddress a, int lit, Vector2 at, float w, Color on, Color off)
        {
            int n = a.Count; float cell = w / (n + 1);
            for (int i = 0; i < n; i++)
                Glyph(f, a[i], at + new Vector2(cell * (i + 1), cell * 0.5f), cell * 0.8f, i < lit ? on : off);
        }

        /// <summary>One glyph, centred, `size` across.</summary>
        public static void Glyph(MySpriteDrawFrame f, int g, Vector2 centre, float size, Color c)
        {
            float r = size * 0.36f, line = Math.Max(1.5f, size * 0.06f);
            var e = GateGlyphs.Edges(g);
            for (int k = 0; k < e.Length; k += 2)
            {
                double x0, y0, x1, y1;
                GateGlyphs.Point(e[k], out x0, out y0); GateGlyphs.Point(e[k + 1], out x1, out y1);
                var p0 = centre + new Vector2((float)x0, (float)y0) * r; var p1 = centre + new Vector2((float)x1, (float)y1) * r;
                var mid = (p0 + p1) * 0.5f; float len = (p1 - p0).Length();
                f.Add(new MySprite(SpriteType.TEXTURE, "SquareSimple", mid, new Vector2(len, line), c, null, TextAlignment.CENTER, (float)Math.Atan2(p1.Y - p0.Y, p1.X - p0.X)));
            }
            foreach (var dpt in GateGlyphs.Dots(g))
            {
                double x, y; GateGlyphs.Point(dpt, out x, out y);
                float ds = size * (dpt == 0 ? 0.17f : 0.13f);
                f.Add(new MySprite(SpriteType.TEXTURE, "Circle", centre + new Vector2((float)x, (float)y) * r, new Vector2(ds, ds), c));
            }
        }
    }
}
