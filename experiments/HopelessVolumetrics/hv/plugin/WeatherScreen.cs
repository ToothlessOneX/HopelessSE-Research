// THE WEATHER APP, AS A SCREEN SCRIPT.
//
// Any LCD, text panel or cockpit screen offers "Hopeless Weather" in its
// Content > Script list, the same way God's Eye View and the Hopeless System
// Map do. There is no Custom Data tag to type and no programmable block: the
// player picks it out of the game's own list.
//
// WHAT IT IS AND IS NOT. This file is the THIN half. It measures the surface,
// reads the block's own script colours, asks WeatherFace for a list of
// rectangles and pieces of text, and turns each one into a MySprite. Every
// decision about what the screen says is in src/, where it is built and
// measured with no game assemblies at all (37 checks in test/Face.cs, every
// one of them proved change-sensitive by breaking the code it measures).
//
// HOW IT GETS INTO THE LIST, read out of Sandbox.Game rather than assumed:
// MyTextSurfaceScriptFactory.LoadScripts registers from four places - its own
// assembly, the session's mod assemblies, MyPlugins.GameAssembly and
// MyPlugins.UserAssemblies - and RegisterFromAssembly takes any type that
// implements IMyTextSurfaceScript, is not MyTextSurfaceScriptBase itself, and
// carries [MyTextSurfaceScript]. A Pulsar plugin is loaded by Pulsar rather
// than by MyPlugins, so it is in none of those four; ScriptRegister.cs adds
// this assembly to the factory itself, after the game has filled it.
//
// THE DISPLAY NAME goes through MyStringId.GetOrCompute and is then read back
// with MyTexts.Get, which falls back to the id's own text when there is no
// localisation entry (VRage.MyTexts.Get, IL_003a). So "Hopeless Weather"
// appears as "Hopeless Weather" and not as a blank row.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Sandbox.Game.GameSystems.TextSurfaceScripts;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRageMath;
// TWO INTERFACES SHARE EACH OF THESE NAMES, and the pair a text surface script
// is constructed with is the Ingame pair. Aliased so the difference is on the
// page rather than in a confusing compile error.
using IngameSurface = Sandbox.ModAPI.Ingame.IMyTextSurface;
using IngameCubeBlock = VRage.Game.ModAPI.Ingame.IMyCubeBlock;

namespace HopelessVolumetrics.Plugin
{
    [MyTextSurfaceScript(WeatherScreen.Id, WeatherScreen.DisplayName)]
    public class WeatherScreen : MyTSSCommon
    {
        public const string Id = "HopelessWeather";
        public const string DisplayName = "Hopeless Weather";

        static readonly List<WeatherScreen> s_live = new List<WeatherScreen>();
        internal static int LiveCount { get { return s_live.Count; } }
        internal static long Draws;
        internal static double LastDrawMs;
        internal static int LastSprites;
        internal static string LastNote = "no screen has drawn yet";

        /// <summary>Forget every screen. Called when the plugin unloads, so a
        /// stale list cannot outlive the world it belongs to.</summary>
        internal static void ForgetAll() { s_live.Clear(); }

        readonly StringBuilder m_sb = new StringBuilder();
        ScreenOptions m_options = new ScreenOptions();
        string m_lastData;
        float m_charW = 19f, m_lineH = 30f;
        bool m_hasCircle, m_hasTriangle;
        int m_runs;
        bool m_loggedFirst, m_loggedError;

        public WeatherScreen(IngameSurface surface, IngameCubeBlock block,
                             Vector2 size)
            : base(surface, block, size)
        {
            // MEASURE the font rather than assuming it. A cockpit screen and a
            // wide LCD do not agree about either number, and every layout in
            // src/ is fitted against these two.
            try
            {
                m_sb.Clear().Append("0000000000");
                Vector2 v = surface.MeasureStringInPixels(m_sb, "Monospace", 1f);
                if (v.X > 1f) { m_charW = v.X / 10f; m_lineH = Math.Max(8f, v.Y); }
            }
            catch (Exception) { }

            // ASK the surface which sprites it really has. In a vanilla install
            // the answer is the eleven MyLCDTextureDefinition subtypes and no
            // circle among them, so the layouts never depend on one - but if a
            // mod in the world has added one, the discs come out rounder.
            try
            {
                var have = new List<string>();
                surface.GetSprites(have);
                m_hasCircle = have.Contains("Circle");
                m_hasTriangle = have.Contains("Triangle");
            }
            catch (Exception) { }

            s_live.Add(this);
        }

        /// <summary>Every hundred ticks, about one and two thirds seconds.
        ///
        /// Update10 would be six redraws a second of a forecast that changes
        /// on a fifteen second timer, which is five and a half wasted draws a
        /// second on every screen in a cockpit.</summary>
        public override ScriptUpdate NeedsUpdate
        {
            get { return ScriptUpdate.Update100; }
        }

        public override void Dispose()
        {
            s_live.Remove(this);
            base.Dispose();
        }

        public override void Run()
        {
            try
            {
                base.Run();     // this is what fills m_foregroundColor
                Draw();
            }
            catch (Exception e)
            {
                // ONE LINE PER SCREEN, EVER. A screen that throws every tick
                // would otherwise write six lines a second into the log for
                // the rest of the session.
                if (!m_loggedError)
                {
                    m_loggedError = true;
                    Log.Ex("WeatherScreen.Draw", e);
                }
                try
                {
                    using (var f = m_surface.DrawFrame())
                        f.Add(MySprite.CreateText(
                            "Hopeless Weather: error, see the game log",
                            "Monospace", m_foregroundColor, 0.5f,
                            TextAlignment.LEFT));
                }
                catch (Exception) { }
            }
        }

        void Draw()
        {
            m_runs++;
            if (m_runs % 3 == 1 || m_lastData == null) ReadOptions();

            long t0 = Stopwatch.GetTimestamp();
            Vector2 surf = m_surface.SurfaceSize;
            Vector2 tex = m_surface.TextureSize;
            // The drawable texture is usually larger than the visible surface,
            // and the visible part is centred in it. Every layout works in
            // surface pixels and this offset is the only place that is
            // undone.
            Vector2 off = (tex - surf) * 0.5f;

            var canvas = new Canvas(surf.X, surf.Y);
            canvas.CharW = m_charW;
            canvas.LineH = m_lineH;
            canvas.HasCircle = m_hasCircle;
            canvas.HasTriangle = m_hasTriangle;
            canvas.Fg = Hue.Foreground(m_foregroundColor.R, m_foregroundColor.G,
                                        m_foregroundColor.B);
            canvas.Bg = Hue.Ground(m_backgroundColor.R, m_backgroundColor.G,
                                    m_backgroundColor.B);

            WeatherFace.Build(canvas, Weather.Frame(), m_options);

            var items = canvas.Items;
            using (var frame = m_surface.DrawFrame())
                for (int i = 0; i < items.Count; i++)
                    frame.Add(ToSprite(items[i], off));

            Draws++;
            LastSprites = items.Count;
            LastDrawMs = (Stopwatch.GetTimestamp() - t0) * 1000.0
                       / Stopwatch.Frequency;
            Perf.Stop(Perf.Screen, t0);
            if (!m_loggedFirst)
            {
                m_loggedFirst = true;
                LastNote = string.Format(
                    "surface {0:0}x{1:0}, font {2:0.0}x{3:0.0} px, page {4}, "
                    + "{5} sprites in {6:0.00} ms",
                    surf.X, surf.Y, m_charW, m_lineH,
                    WeatherFace.Choose(surf.X, surf.Y, m_options),
                    items.Count, LastDrawMs);
                Log.Line("weather screen: " + LastNote);
            }
        }

        void ReadOptions()
        {
            string data = "";
            try
            {
                var tb = m_block as Sandbox.ModAPI.Ingame.IMyTerminalBlock;
                if (tb != null) data = tb.CustomData ?? "";
            }
            catch (Exception) { }
            if (data == m_lastData) return;
            m_lastData = data;
            m_options = ScreenOptions.Parse(data);
            if (m_options.Problems.Count > 0)
                Log.Line("weather screen Custom Data: "
                         + string.Join("; ", m_options.Problems.ToArray()));
        }

        /// <summary>One patch, one MySprite.
        ///
        /// COLOURS ARE PREMULTIPLIED BY ALPHA, which is what Keen's own screen
        /// scripts do and what the System Map measured. A straight Color with
        /// an alpha byte comes out far brighter than intended on a panel.
        ///
        /// A circle or a triangle is only ever asked for when the surface said
        /// it has one; SkyIcon composes both out of turned squares otherwise,
        /// so this never names a sprite the game would fail to find.</summary>
        MySprite ToSprite(Patch p, Vector2 off)
        {
            var col = new Color(Hue.R(p.Rgb), Hue.G(p.Rgb), Hue.B(p.Rgb));
            if (p.Alpha < 255) col = col * (p.Alpha / 255f);

            if (p.Shape == Shape.Text)
            {
                var align = p.Align == Align.Center ? TextAlignment.CENTER
                          : p.Align == Align.Right ? TextAlignment.RIGHT
                          : TextAlignment.LEFT;
                // The layout stores X as the LEFT edge whatever the alignment,
                // so the anchor the game wants is put back here.
                float ax = p.Align == Align.Center ? p.X + p.W * 0.5f
                         : p.Align == Align.Right ? p.X + p.W : p.X;
                var t = MySprite.CreateText(p.Text ?? "", "Monospace", col,
                                            p.Scale, align);
                t.Position = off + new Vector2(ax, p.Y);
                return t;
            }

            string texture = p.Shape == Shape.Circle && m_hasCircle ? "Circle"
                           : p.Shape == Shape.Triangle && m_hasTriangle
                               ? "Triangle" : "SquareSimple";
            return new MySprite(SpriteType.TEXTURE, texture,
                                off + new Vector2(p.X, p.Y),
                                new Vector2(p.W, p.H), col, null,
                                TextAlignment.CENTER, p.Rotation);
        }
    }
}
