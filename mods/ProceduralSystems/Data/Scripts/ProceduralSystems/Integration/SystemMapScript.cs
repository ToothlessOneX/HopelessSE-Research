using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Game.GameSystems.TextSurfaceScripts;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRageMath;
using ProceduralSystems.Galaxy;
using IngameTextSurface = Sandbox.ModAPI.Ingame.IMyTextSurface;
using IMyCubeBlock = VRage.Game.ModAPI.IMyCubeBlock;

namespace ProceduralSystems
{
    /// <summary>
    /// The system map, on an LCD.
    ///
    /// WHAT THIS IS
    ///
    /// A custom text surface script: it appears in an LCD's Content dropdown
    /// beside Energy, Artificial Horizon and the rest, and the game constructs
    /// one per surface that selects it. It is not a programmable block script
    /// and needs no programmable block.
    ///
    /// NO DEPENDENCIES, AS EVERYWHERE ELSE IN THIS MOD
    ///
    /// Sandbox.Game.GameSystems.TextSurfaceScripts is whitelisted for mods at
    /// namespace level -- verified by reading AllowSandboxNamespaces out of
    /// SpaceEngineers.Game.dll rather than by assuming it -- so this draws for
    /// everyone with the mod installed and nothing else.
    ///
    /// Touch is an UPGRADE, not a requirement. With the TouchScreenAPI mod
    /// present you can drag, zoom and tap a planet. Without it the map still
    /// draws, and the block's Custom Data aims it instead. See MapOptions for
    /// why that floor exists at all.
    ///
    /// WHY THE ARITHMETIC IS NOT IN THIS FILE
    ///
    /// Projection, zoom, hit testing and the info text live in SystemMapView,
    /// which names no game type and is therefore covered by the offline
    /// regression. This file is the part that cannot be tested without the
    /// game, so it is kept thin enough to be read instead.
    /// </summary>
    [MyTextSurfaceScript("ProcSys_SystemMap", "Procedural Systems Map")]
    public class SystemMapScript : MyTSSCommon
    {
        // ------------------------------------------------------------------
        //  Sprites
        //
        //  Data can be a registered sprite id OR a raw texture path. Both of
        //  the ids below are used by the game's own surface scripts, and the
        //  texture path is a file that ships with the game
        //  (Content/Textures/Sprites/Circle.dds) -- checked on disk rather
        //  than remembered, because a wrong sprite name draws nothing at all
        //  and gives no error to explain why.
        // ------------------------------------------------------------------

        private const string SpriteSquare = "SquareSimple";

        /// <summary>
        /// The filled disc every body and every orbit band is drawn from.
        ///
        /// FOUND THE HARD WAY. This was a raw texture path,
        /// "Textures\\Sprites\\Circle.dds", chosen because the file is on disk
        /// and because TouchScreenAPI draws its cursor from a raw path. It
        /// renders NOTHING on an LCD: an unregistered sprite draws no pixels
        /// and raises no error, so the map came up with its labels in place and
        /// not one planet, orbit or belt under them. A screenshot was the only
        /// thing that could have caught it.
        ///
        /// So it is no longer a guess. The surface is asked what it actually
        /// has and the first match wins, with a square as the last resort --
        /// square planets look wrong, invisible planets look broken.
        /// </summary>
        private static readonly string[] CircleCandidates = { "Circle", "SquareSimple" };

        private string _circle = "SquareSimple";
        private static bool _loggedSprites;

        /// <summary>
        /// Whether this screen has already reported a draw failure.
        ///
        /// Per INSTANCE rather than static, unlike _loggedSprites above: the
        /// sprite list is a property of the game and is worth saying once for
        /// the session, but a draw failure can be specific to one block's
        /// Custom Data, so silencing every other screen after the first would
        /// hide a fault the player could otherwise localise.
        /// </summary>
        private bool _loggedDrawError;

        /// <summary>
        /// How thin an orbit line is, in pixels.
        ///
        /// Orbits are drawn as a filled disc with a slightly smaller disc in
        /// the background colour on top of it, outermost band first. That is
        /// why SystemMapView returns them sorted, and it is what lets a ring be
        /// a hairline at any radius -- the game ships no hollow-circle sprite
        /// whose stroke stays thin when you scale it up.
        /// </summary>
        private const float OrbitLinePixels = 1.5f;

        private const float HeaderHeight = 22f;
        private const float PanelWidth = 0.34f;      // fraction of the surface
        private const float TapSlopPixels = 6f;      // drag under this is a tap
        private const float MinTapTarget = 9f;

        private readonly SystemMapView _view = new SystemMapView();
        private readonly List<MapRing> _rings = new List<MapRing>();
        private readonly List<MapBody> _bodies = new List<MapBody>();
        private readonly StringBuilder _sb = new StringBuilder();
        private readonly StringBuilder _measure = new StringBuilder();

        /// <summary>
        /// One name waiting to be drawn.
        ///
        /// Queued rather than drawn on sight so that the labels can see each
        /// other. In a real system the star sits on an inner orbit with two or
        /// three worlds around it, and everything close to the middle wrote its
        /// name through everything else -- "Primary" and the player's own name
        /// came out as one unreadable smear.
        /// </summary>
        private struct Label
        {
            public string Text;
            public float X;
            public float Y;
            public Color Colour;
            public int Rank;     // 0 wins ties: selected, then people, then worlds
            public float Size;
        }

        private readonly List<Label> _labels = new List<Label>();
        private readonly List<Vector2> _taken = new List<Vector2>();
        private readonly List<float> _takenHalf = new List<float>();

        private readonly IMyCubeBlock _cube;
        private readonly IngameTextSurface _panel;

        private int _knownVersion = int.MinValue;
        private bool _framed;

        // Custom Data, re-read on a timer rather than every frame.
        private MapOptions _options = new MapOptions();

        /// <summary>
        /// The contour chart, when Relief=on. Built at most once per rebuild
        /// distance and kept: terrain does not move, so a chart a minute old is
        /// as correct as one built this frame.
        /// </summary>
        private readonly ReliefLayer _relief = new ReliefLayer();
        private string _reliefWhy = "";
        private string _lastCustomData;
        private int _optionTicks;

        // Auto-cycle through bodies when nothing else is driving the panel.
        private int _cycleTicks;
        private int _cycleIndex;

        /// <summary>
        /// Entity id of the foreign body in the info panel, or 0.
        ///
        /// An id rather than a list position, because the list is rebuilt from
        /// the world every ten seconds and a body appearing or being deleted
        /// shifts everything after it. Holding the position would silently move
        /// the panel to a different planet.
        /// </summary>
        private long _pinnedForeignId;

        /// <summary>
        /// The foreign list the CURRENT contents of _bodies were built from.
        ///
        /// Held rather than re-fetched because a tap is answered against the
        /// frame the player was looking at, which is the previous one. Reading
        /// a fresher list here could resolve a tap against a body that was not
        /// on the screen when it was tapped.
        /// </summary>
        private List<ForeignBodySpec> _others;

        // Touch drag tracking.
        private bool _dragging;
        private Vector2 _pressAt;
        private Vector2 _lastCursor;
        private float _dragDistance;

        public SystemMapScript(IngameTextSurface surface, IMyCubeBlock block, Vector2 size)
            : base(surface, block, size)
        {
            _cube = block;
            _panel = surface;

            // The game keeps a script's own background colour separate from the
            // block's text background. Painting the whole surface ourselves is
            // the only way the two-disc ring trick can work, so take the
            // script colour and own the whole rectangle.
            // Four and three, not three and two. At fit-all zoom every body is
            // far below a pixel, so these ARE the sizes almost every map draws
            // at, and two pixels of dark blue on a dark ground is invisible.
            _view.MinBodyPixels = 4f;
            _view.MinMoonPixels = 3f;

            PickSprites();
        }

        /// <summary>
        /// Ask the surface what sprites it has rather than assuming.
        ///
        /// Logged once per session, in full, because the cost of being wrong
        /// here is a blank screen with no error anywhere -- and because the
        /// next person to wonder what an LCD can draw should be able to read
        /// the answer instead of guessing at it as I did.
        /// </summary>
        private void PickSprites()
        {
            try
            {
                var available = new List<string>();
                _panel.GetSprites(available);

                for (int i = 0; i < CircleCandidates.Length; i++)
                {
                    if (!available.Contains(CircleCandidates[i])) continue;
                    _circle = CircleCandidates[i];
                    break;
                }

                if (!_loggedSprites)
                {
                    _loggedSprites = true;
                    Log.Info("System map: drawing bodies with '" + _circle + "'. The surface offers " +
                             available.Count + " sprite(s).");
                    if (_circle == "SquareSimple")
                        Log.Error("System map: no circular sprite was available, so bodies and " +
                                  "orbits are drawn as squares. Please report this with your " +
                                  "game version.");
                }
            }
            catch (Exception ex)
            {
                Log.Error("System map could not list the surface's sprites; falling back to " +
                          "squares.", ex);
                _circle = "SquareSimple";
            }
        }

        /// <summary>
        /// Six frames a second. Fast enough that dragging feels attached to
        /// your hand, slow enough that a station wall of these costs nothing.
        /// </summary>
        public override ScriptUpdate NeedsUpdate { get { return ScriptUpdate.Update10; } }

        public override void Dispose()
        {
            TouchGate.Release(_cube, _panel);
            base.Dispose();
        }

        public override void Run()
        {
            try
            {
                base.Run();
                Draw();
            }
            catch (Exception ex)
            {
                // A surface script that throws is torn down by the game and the
                // LCD goes blank with nothing said. Log it and put the reason on
                // the glass instead.
                //
                // ONCE PER SCREEN, NOT ONCE PER FRAME. Run() is called six times
                // a second, and a fault that throws once throws every time -- so
                // the obvious version of this handler writes six log lines a
                // second, per screen, for as long as the world is open. That
                // buries the line that says what actually broke under a
                // megabyte of copies of itself, in the same log file a
                // subscriber would be asked to send in.
                //
                // The flag is per instance, so a station with four map screens
                // reports four times and then stops, which is the right amount:
                // enough to see it is not one bad block, not enough to flood.
                if (!_loggedDrawError)
                {
                    _loggedDrawError = true;
                    Log.Error("System map draw failed. Further failures on this " +
                              "screen will not be logged.", ex);
                }

                try { Message("Map error -- see Space Engineers log"); } catch { }
            }
        }

        // ------------------------------------------------------------------
        //  Drawing
        // ------------------------------------------------------------------

        private void Draw()
        {
            SystemLayout layout = SystemMapData.Layout;

            if (layout == null || layout.Planets == null || layout.Planets.Count == 0)
            {
                Message(layout == null
                    ? "Waiting for the system..."
                    : "No bodies in this system");
                return;
            }

            ReadOptions(layout);

            float w = m_size.X;
            float h = m_size.Y;

            // A reseed replaces the layout wholesale. Re-frame rather than
            // keeping a zoom and a pan that pointed at a system which no longer
            // exists -- the old numbers are not wrong, they are about something
            // else.
            if (!_framed || _knownVersion != SystemMapData.Version)
            {
                _knownVersion = SystemMapData.Version;
                _framed = true;
                ApplyFraming(layout, w, h);
            }

            TouchGate.Reading touch = TouchGate.Read(_cube, _panel);
            HandleTouch(touch, layout, w, h);

            Vector3D? viewer = ViewerPosition();

            // Your own marker always; the rest of the faction only when this
            // block has been told to show them. FleetData already contains
            // nothing but your own faction -- the server filtered it before it
            // was ever sent -- so this is a display choice, not a privacy one.
            List<FleetMember> crew = Crew();

            // Planets this mod did not place. Shared and throttled: see
            // ForeignBodyWatch, which is why this is cheap enough to ask for on
            // every frame of every screen.
            List<ForeignBodySpec> others = _options.ShowOthers
                ? ForeignBodyWatch.Poll(layout, SystemMapData.Version, PlaySeconds())
                : null;

            // Re-anchor a foreign selection by entity id, because its position
            // in the list moves whenever a body is added or removed. Doing it
            // before Build means the body is marked selected in the same frame
            // the panel describes it.
            if (_pinnedForeignId != 0)
            {
                if (_view.Selected >= 0)
                {
                    // Something has picked one of our worlds since the last
                    // frame: a touch, the Body pin, or the cycle. That wins.
                    _pinnedForeignId = 0;
                }
                else
                {
                    int at = ForeignBodyWatch.IndexOf(others, _pinnedForeignId);
                    if (at < 0) _pinnedForeignId = 0;   // deleted, or hidden
                    _view.SelectedForeign = at;
                }
            }

            _view.Build(layout, viewer, crew, others, w, h, _rings, _bodies);
            _others = others;

            // The block's own colours, forced into something an instrument can
            // be read on.
            //
            // An LCD's default background is a bright cyan. Everything here is
            // drawn on it: hairline orbits, three-pixel moons, and the inner
            // disc of every ring band, which has to be the SAME colour as the
            // ground or the trick leaves filled circles instead of rings. On
            // cyan the whole map washed out to an unreadable field.
            //
            // Ground keeps the player's hue and forces the value dark; Ink
            // lifts a too-dark foreground until it reads against it. Set the
            // block's script colours and the map still follows them -- it just
            // will not let them make it illegible.
            Color bg = Ground(BackgroundColor);
            Color fg = Ink(ForegroundColor);

            float mapWidth = _view.HasSelection ? w * (1f - PanelWidth) : w;

            using (MySpriteDrawFrame frame = m_surface.DrawFrame())
            {
                // The whole surface in the background colour. Every ring's
                // inner disc is painted in this same colour, so it has to
                // actually be there -- a transparent background would leave
                // the discs showing through as filled circles.
                //
                // Painted Density times. On a TRANSPARENT LCD every sprite is
                // composited over the block behind it, so one pass leaves the
                // block showing through the map -- mounted on a battery, its
                // charge segments sit in the middle of the system. Each extra
                // pass blends again and pushes the block further back. Density
                // is 1 by default, which is what an opaque panel has always
                // drawn.
                for (int d = 0; d < _options.Density; d++)
                    frame.Add(new MySprite(SpriteType.TEXTURE, SpriteSquare,
                        new Vector2(w * 0.5f, h * 0.5f), new Vector2(w, h), bg));

                // Relief replaces the system entirely rather than overlaying
                // it: they are two different charts at two scales, and drawn
                // together neither is readable.
                bool drewRelief = false;
                if (_options.Relief) drewRelief = DrawRelief(frame, w, h, fg, bg);

                if (!drewRelief)
                {
                    DrawBands(frame, layout, bg, fg);
                    DrawBodies(frame, fg, bg, mapWidth);
                    DrawLabels(frame, mapWidth);
                }
                DrawHeader(frame, layout, w, fg, bg);

                if (_view.HasSelection)
                    DrawPanel(frame, layout, viewer, w, h, fg, bg);

                if (touch.Available)
                    DrawZoomButtons(frame, mapWidth, h, fg, bg);
            }
        }

        /// <summary>
        /// THE GROUND, AS CONTOURS.
        ///
        /// Returns false when there is nothing to chart -- not on a planet, the
        /// planet is not one whose surface we can read, or the chart has not been
        /// built yet. The caller then draws the system map instead, so the panel
        /// is never blank and the header says why.
        ///
        /// One sprite per contour segment, capped by ReliefData.SegmentBudget.
        /// </summary>
        private bool DrawRelief(MySpriteDrawFrame frame, float w, float h, Color fg, Color bg)
        {
            MyPlanet planet = null;
            Vector3D at = Vector3D.Zero;
            try
            {
                var blk = m_block as VRage.ModAPI.IMyEntity;
                if (blk == null) { _reliefWhy = "no block"; return false; }
                at = blk.GetPosition();
                planet = MyGamePruningStructure.GetClosestPlanet(at);
            }
            catch { _reliefWhy = "position unavailable"; return false; }

            if (planet == null) { _reliefWhy = "not near a planet"; return false; }

            Vector3D pc;
            double pr;
            try
            {
                pc = planet.PositionComp.GetPosition();
                pr = planet.MaximumRadius > 0 ? planet.MaximumRadius : 0.0;
            }
            catch { _reliefWhy = "planet unreadable"; return false; }
            if (pr <= 0.0) { _reliefWhy = "planet unreadable"; return false; }

            // Above the atmosphere the chart is meaningless and the probes are
            // wasted: say so rather than drawing ground nobody is standing on.
            if (Vector3D.Distance(at, pc) > pr * 1.6)
            {
                _reliefWhy = "too far above the surface";
                return false;
            }

            if (_relief.NeedsRebuild(planet.EntityId, at))
            {
                MyPlanet p = planet;
                if (!_relief.Build(planet.EntityId, pc, pr, at,
                                   q => p.GetClosestSurfacePointGlobal(ref q)))
                { _reliefWhy = "could not read the ground"; return false; }
            }
            if (!_relief.Ready) { _reliefWhy = "no chart"; return false; }

            // Square, centred, with a margin for the header.
            float top = h * 0.14f;
            float side = Math.Min(w, h - top) * 0.94f;
            float ox = (w - side) * 0.5f;
            float oy = top + (h - top - side) * 0.5f;

            Color line = new Color((byte)(fg.R * 0.80f), (byte)(fg.G * 0.80f), (byte)(fg.B * 0.80f));

            var segs = _relief.Segments;
            for (int i = 0; i < segs.Count; i++)
            {
                var sg = segs[i];
                float x0 = ox + sg.X0 * side, y0 = oy + (1f - sg.Y0) * side;
                float x1 = ox + sg.X1 * side, y1 = oy + (1f - sg.Y1) * side;
                float dx = x1 - x0, dy = y1 - y0;
                float len = (float)Math.Sqrt(dx * dx + dy * dy);
                if (len < 0.5f) continue;

                // Higher bands drawn brighter, so the chart reads as terrain
                // rather than as a contour puzzle.
                float t = _relief.Levels <= 1 ? 1f : 0.55f + 0.45f * (sg.Level / (float)(_relief.Levels - 1));
                Color c = new Color((byte)(line.R * t), (byte)(line.G * t), (byte)(line.B * t));

                frame.Add(new MySprite(SpriteType.TEXTURE, SpriteSquare,
                    new Vector2((x0 + x1) * 0.5f, (y0 + y1) * 0.5f),
                    new Vector2(len + 1f, 1.6f), c, null, TextAlignment.CENTER,
                    (float)Math.Atan2(dy, dx)));
            }

            // Where the block is.
            float cx, cy;
            _relief.Locate(at, out cx, out cy);
            Vector2 me = new Vector2(ox + cx * side, oy + (1f - cy) * side);
            frame.Add(new MySprite(SpriteType.TEXTURE, _circle, me, new Vector2(7f, 7f), bg));
            frame.Add(new MySprite(SpriteType.TEXTURE, _circle, me, new Vector2(4f, 4f), fg));

            var legend = MySprite.CreateText(_relief.Legend(), "Monospace", fg, 0.4f,
                                             TextAlignment.CENTER);
            legend.Position = new Vector2(w * 0.5f, h - 22f);
            frame.Add(legend);

            _reliefWhy = "";
            return true;
        }

        /// <summary>
        /// Orbits and belts, outermost first. See OrbitLinePixels.
        /// </summary>
        private void DrawBands(MySpriteDrawFrame frame, SystemLayout layout, Color bg, Color fg)
        {

            // FAINT. The orbit is context; the planet is the subject.
            //
            // In the first screenshots the rings came out brighter than the
            // worlds sitting on them, so the map read as a set of concentric
            // circles with some text near it. A hairline only has to be
            // followable, not legible on its own.
            Color orbit = Dim(fg, 0.20f);
            Color belt = Dim(fg, 0.38f);

            for (int i = 0; i < _rings.Count; i++)
            {
                MapRing r = _rings[i];

                float outerPx = (float)(r.OuterRadius * _view.PixelsPerMetre);
                if (outerPx < 3f) continue;                 // smaller than the line itself

                float innerPx = r.IsBelt
                    ? (float)(r.InnerRadius * _view.PixelsPerMetre)
                    : outerPx - OrbitLinePixels;

                if (innerPx > outerPx - 1f) innerPx = outerPx - 1f;
                if (innerPx < 0f) innerPx = 0f;

                // EACH RING AT ITS OWN CENTRE. This used to be one point for
                // the whole map, which is correct exactly while a world holds
                // one system. With several, every orbit in the second and
                // third systems was drawn as an enormous circle about the
                // first system's star.
                //
                // The outermost-first sort SystemMapView applies is what makes
                // the two-disc trick still safe across centres: any ring large
                // enough to contain another is drawn, and has its background
                // disc punched, before the ring inside it. Reorder that sort
                // and rings start erasing each other.
                var pos = new Vector2(_view.ScreenX(r.CentreX),
                                      _view.ScreenY(r.CentreZ));

                frame.Add(new MySprite(SpriteType.TEXTURE, _circle, pos,
                    new Vector2(outerPx * 2f, outerPx * 2f), r.IsBelt ? belt : orbit));

                if (innerPx > 0.5f)
                    frame.Add(new MySprite(SpriteType.TEXTURE, _circle, pos,
                        new Vector2(innerPx * 2f, innerPx * 2f), bg));
            }
        }

        /// <summary>
        /// The bodies, in the order Build produced them.
        ///
        /// <paramref name="bg"/> is the GROUND THE MAP ACTUALLY PAINTED, which
        /// is Ground(BackgroundColor) and not the block's own background. Every
        /// hollow shape here is a disc with a smaller disc cut out of it in the
        /// ground colour, exactly as the orbit bands are drawn, so it has to be
        /// the same colour the ground was painted in or the cut-out shows as a
        /// disc of the block's raw colour.
        /// </summary>
        private void DrawBodies(MySpriteDrawFrame frame, Color fg, Color bg, float mapWidth)
        {
            _labels.Clear();
            _taken.Clear();
            _takenHalf.Clear();

            for (int i = 0; i < _bodies.Count; i++)
            {
                MapBody b = _bodies[i];
                if (b == null) continue;

                // Anything under the info panel is not drawn. Clipping by hand
                // because a draw frame has no scissor rectangle.
                if (b.X > mapWidth + b.Radius) continue;
                if (b.Y < HeaderHeight - b.Radius) continue;

                var pos = new Vector2(b.X, b.Y);

                if (b.Kind == MapKind.Self || b.Kind == MapKind.Crew)
                {
                    bool self = b.Kind == MapKind.Self;
                    Color c2 = self ? Color.White : b.Colour;
                    float arm = self ? 9f : 7f;

                    // A diagonal cross, so a person never reads as a body and
                    // never as the block. Three marker shapes, three meanings.
                    frame.Add(new MySprite(SpriteType.TEXTURE, SpriteSquare, pos,
                        new Vector2(arm, 1.5f), c2, null, TextAlignment.CENTER, 0.785f));
                    frame.Add(new MySprite(SpriteType.TEXTURE, SpriteSquare, pos,
                        new Vector2(arm, 1.5f), c2, null, TextAlignment.CENTER, -0.785f));

                    if (!string.IsNullOrEmpty(b.Label))
                    {
                        // People outrank worlds: a planet's name is on the GPS
                        // list, a crewmate's position is only here.
                        _labels.Add(new Label
                        {
                            Text = b.Label,
                            X = b.X,
                            Y = b.Y + 6f,
                            Colour = self ? fg : Dim(c2, 0.9f),
                            Rank = self ? 0 : 1,
                            Size = 99f
                        });
                    }
                    continue;
                }

                if (b.Kind == MapKind.Viewer)
                {
                    // A cross rather than a disc: it must never be mistaken for
                    // a body, and it has to stay findable when it sits on one.
                    frame.Add(new MySprite(SpriteType.TEXTURE, SpriteSquare, pos,
                        new Vector2(11f, 1.5f), Color.White));
                    frame.Add(new MySprite(SpriteType.TEXTURE, SpriteSquare, pos,
                        new Vector2(1.5f, 11f), Color.White));
                    continue;
                }

                if (b.Selected)
                {
                    float halo = b.Radius + 5f;
                    frame.Add(new MySprite(SpriteType.TEXTURE, _circle, pos,
                        new Vector2(halo * 2f, halo * 2f), Dim(fg, 0.55f)));
                    frame.Add(new MySprite(SpriteType.TEXTURE, _circle, pos,
                        new Vector2((halo - 1.5f) * 2f, (halo - 1.5f) * 2f), bg));
                }

                // A body's colour comes from its GPS marker, and a marker
                // themed dark navy or deep red disappears entirely against the
                // instrument ground. Ink lifts it just enough to survive
                // without throwing away which colour it was.
                Color c = b.Kind == MapKind.Exotic ? new Color(20, 20, 24) : Ink(b.Colour);

                frame.Add(new MySprite(SpriteType.TEXTURE, _circle, pos,
                    new Vector2(b.Radius * 2f, b.Radius * 2f), c));

                if (b.Kind == MapKind.Foreign && b.Radius >= 4f)
                {
                    // HOLLOW, not filled. Colour alone is not enough to say
                    // "this one is not ours" on a screen whose palette the
                    // player chose and whose worlds are already every colour
                    // their GPS markers are. An outline reads differently at a
                    // glance and survives being small, and it is two sprites --
                    // the same trick the orbit bands use.
                    frame.Add(new MySprite(SpriteType.TEXTURE, _circle, pos,
                        new Vector2((b.Radius - 1.5f) * 2f, (b.Radius - 1.5f) * 2f), bg));
                }

                if (b.Kind == MapKind.Exotic)
                {
                    // A black hole drawn in black on a dark screen is nothing at
                    // all. Give it an edge so it reads as an object.
                    frame.Add(new MySprite(SpriteType.TEXTURE, _circle, pos,
                        new Vector2((b.Radius + 2f) * 2f, (b.Radius + 2f) * 2f),
                        new Color(180, 60, 200)));
                    frame.Add(new MySprite(SpriteType.TEXTURE, _circle, pos,
                        new Vector2(b.Radius * 2f, b.Radius * 2f), c));
                }

                // Labels are NOT drawn here. See DrawLabels: they have to be
                // able to see each other to avoid piling up.
                if ((b.Kind == MapKind.Planet || b.Kind == MapKind.Star ||
                     b.Kind == MapKind.Foreign || b.Selected)
                    && b.Radius >= 3f && !string.IsNullOrEmpty(b.Label))
                {
                    // The star's name goes ABOVE it, everything else below. In
                    // most systems the star sits on an inner orbit with a
                    // planet or two close by, and every label hanging the same
                    // way puts its name through theirs.
                    _labels.Add(new Label
                    {
                        Text = b.Label,
                        X = b.X,
                        Y = b.Kind == MapKind.Star ? b.Y - b.Radius - 16f : b.Y + b.Radius + 2f,
                        // A foreign name is dimmer and RANKS LAST, so when two
                        // labels want the same spot the world this mod can
                        // actually tell you about keeps its name and the other
                        // one is dropped.
                        Colour = b.Selected ? fg
                               : Dim(fg, b.Kind == MapKind.Foreign ? 0.55f : 0.75f),
                        Rank = b.Selected ? 0
                             : (b.Kind == MapKind.Star ? 1
                             : (b.Kind == MapKind.Foreign ? 3 : 2)),
                        Size = b.Radius
                    });
                }
            }
        }

        /// <summary>
        /// Names, after everything else, and only where one fits.
        ///
        /// Sorted so the label that matters most claims its spot first: the
        /// selected body, then people, then worlds by drawn size. Anything
        /// landing on top of a name already placed is dropped rather than
        /// written through it -- an unreadable smear tells you less than one
        /// clear name and a gap.
        /// </summary>
        private void DrawLabels(MySpriteDrawFrame frame, float mapWidth)
        {
            _labels.Sort(CompareLabels);

            for (int i = 0; i < _labels.Count; i++)
            {
                Label l = _labels[i];

                // Width matters. A fixed exclusion box let "hopelessassassin1993"
                // sit beside a short planet name and still write through it --
                // twenty monospace characters are far wider than the 34 pixels
                // the first version reserved.
                float half = 0.5f * l.Text.Length * 5.2f + 6f;

                // CENTRED text runs half its width each way, so the edge test
                // has to use that width too. Testing the anchor alone let
                // "Ledrammo" and "Shibruix" start inside the map and finish
                // underneath the info panel, arriving as "Ledram" and
                // "Shibrui" -- a name cut in half is worse than no name,
                // because it looks like the body is called that.
                if (l.X + half > mapWidth - 2f || l.X - half < 2f) continue;
                if (l.Y < HeaderHeight || l.Y > m_size.Y - 6f) continue;

                bool clash = false;
                for (int t = 0; t < _taken.Count; t++)
                {
                    // Fifteen, not eleven. Monospace at 0.4 is about thirteen
                    // pixels tall, so an eleven-pixel band let two lines sit
                    // close enough to touch -- which is how "Primary" and the
                    // player's own name were still landing on each other.
                    if (Math.Abs(_taken[t].Y - l.Y) >= 15f) continue;
                    if (Math.Abs(_taken[t].X - l.X) < half + _takenHalf[t]) { clash = true; break; }
                }
                if (clash) continue;

                _taken.Add(new Vector2(l.X, l.Y));
                _takenHalf.Add(half);

                var sprite = MySprite.CreateText(l.Text, "Monospace", l.Colour, 0.4f,
                                                 TextAlignment.CENTER);
                sprite.Position = new Vector2(l.X, l.Y);
                frame.Add(sprite);
            }
        }

        private static int CompareLabels(Label a, Label b)
        {
            if (a.Rank != b.Rank) return a.Rank.CompareTo(b.Rank);
            return b.Size.CompareTo(a.Size);
        }

        private void DrawHeader(MySpriteDrawFrame frame, SystemLayout layout,
                                float w, Color fg, Color bg)
        {
            frame.Add(new MySprite(SpriteType.TEXTURE, SpriteSquare,
                new Vector2(w * 0.5f, HeaderHeight * 0.5f),
                new Vector2(w, HeaderHeight), Dim(fg, 0.16f)));

            _sb.Clear();
            _sb.Append("SEED ").Append(layout.Seed);
            if (!string.IsNullOrEmpty(layout.Archetype))
                _sb.Append("   ").Append(layout.Archetype.ToUpperInvariant());

            var left = MySprite.CreateText(_sb.ToString(), "Monospace", fg, 0.5f, TextAlignment.LEFT);
            left.Position = new Vector2(6f, 3f);
            frame.Add(left);

            var right = MySprite.CreateText(Scale(), "Monospace", Dim(fg, 0.7f), 0.45f,
                                            TextAlignment.RIGHT);
            right.Position = new Vector2(w - 6f, 4f);
            frame.Add(right);
        }

        /// <summary>The bar in the corner: how much sky one screen covers.</summary>
        private string Scale()
        {
            return SystemMapView.Km(_view.MetresPerPixel * m_size.X) + " across";
        }

        private void DrawPanel(MySpriteDrawFrame frame, SystemLayout layout, Vector3D? viewer,
                               float w, float h, Color fg, Color bg)
        {
            float pw = w * PanelWidth;
            float px = w - pw;

            frame.Add(new MySprite(SpriteType.TEXTURE, SpriteSquare,
                new Vector2(px + pw * 0.5f, HeaderHeight + (h - HeaderHeight) * 0.5f),
                new Vector2(pw, h - HeaderHeight), Dim(fg, 0.10f)));

            frame.Add(new MySprite(SpriteType.TEXTURE, SpriteSquare,
                new Vector2(px, HeaderHeight + (h - HeaderHeight) * 0.5f),
                new Vector2(1.5f, h - HeaderHeight), Dim(fg, 0.45f)));

            // One of our worlds, one of our rocks, or one somebody else
            // placed. All three are mutually exclusive by construction -- see
            // SystemMapView.Selected, SelectedRock and SelectedForeign, which
            // clear each other on assignment.
            ForeignBodySpec foreign = null;
            if (_view.SelectedForeign >= 0 && _others != null &&
                _view.SelectedForeign < _others.Count)
                foreign = _others[_view.SelectedForeign];

            string info =
                  foreign != null            ? SystemMapView.ForeignInfoText(layout, foreign, viewer)
                : _view.SelectedRock >= 0    ? SystemMapView.RockInfoText(layout, _view.SelectedRock, viewer)
                                             : SystemMapView.InfoText(layout, _view.Selected, viewer);

            // Trim every line to the panel: MySprite does not wrap, and the
            // glass simply ends.
            float room = pw - 12f;
            _sb.Clear();
            string[] lines = info.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) _sb.Append('\n');
                _sb.Append(Fit(lines[i], room, 0.42f));
            }

            var text = MySprite.CreateText(_sb.ToString(), "Monospace", fg, 0.42f, TextAlignment.LEFT);
            text.Position = new Vector2(px + 6f, HeaderHeight + 5f);
            frame.Add(text);

            // Ores last, and only if there is room. This is the reason a lot of
            // people will put the map up in the first place.
            //
            // Nothing here for a foreign body: this mod does not know what
            // another mod's world yields, and an ore list on an LCD is acted on.
            if (foreign != null) return;
            if (_view.Selected < 0 || _view.Selected >= layout.Planets.Count) return;

            PlanetSpec p = layout.Planets[_view.Selected];
            if (p != null && !p.IsExotic && !string.IsNullOrEmpty(p.Generator))
            {
                string ores = OreInfo.Summary(p.Generator);
                if (!string.IsNullOrEmpty(ores))
                {
                    var ob = new StringBuilder("ORES");
                    string[] oreLines = ores.Split('\n');
                    for (int i = 0; i < oreLines.Length; i++)
                        ob.Append('\n').Append(Fit(oreLines[i], pw - 12f, 0.38f));

                    var ot = MySprite.CreateText(ob.ToString(), "Monospace",
                                                 Dim(fg, 0.8f), 0.38f, TextAlignment.LEFT);
                    ot.Position = new Vector2(px + 6f, HeaderHeight + 5f + 130f);
                    frame.Add(ot);
                }
            }
        }

        private void DrawZoomButtons(MySpriteDrawFrame frame, float mapWidth, float h,
                                     Color fg, Color bg)
        {
            Vector2 plus = ZoomButtonCentre(mapWidth, h, true);
            Vector2 minus = ZoomButtonCentre(mapWidth, h, false);

            DrawButton(frame, plus, "+", fg, bg);
            DrawButton(frame, minus, "-", fg, bg);
        }

        private const float ButtonSize = 26f;

        private static Vector2 ZoomButtonCentre(float mapWidth, float h, bool zoomIn)
        {
            float x = mapWidth - ButtonSize * 0.5f - 6f;
            float y = h - ButtonSize * 0.5f - 6f;
            if (zoomIn) y -= ButtonSize + 5f;
            return new Vector2(x, y);
        }

        private static void DrawButton(MySpriteDrawFrame frame, Vector2 c, string glyph,
                                       Color fg, Color bg)
        {
            frame.Add(new MySprite(SpriteType.TEXTURE, SpriteSquare, c,
                new Vector2(ButtonSize, ButtonSize), Dim(fg, 0.30f)));
            frame.Add(new MySprite(SpriteType.TEXTURE, SpriteSquare, c,
                new Vector2(ButtonSize - 3f, ButtonSize - 3f), bg));

            var t = MySprite.CreateText(glyph, "Monospace", fg, 0.7f, TextAlignment.CENTER);
            t.Position = new Vector2(c.X, c.Y - ButtonSize * 0.42f);
            frame.Add(t);
        }

        private void Message(string text)
        {
            using (MySpriteDrawFrame frame = m_surface.DrawFrame())
            {
                frame.Add(new MySprite(SpriteType.TEXTURE, SpriteSquare,
                    new Vector2(m_size.X * 0.5f, m_size.Y * 0.5f), m_size, BackgroundColor));

                var t = MySprite.CreateText(text, "Monospace", ForegroundColor, 0.6f,
                                            TextAlignment.CENTER);
                t.Position = new Vector2(m_size.X * 0.5f, m_size.Y * 0.5f - 14f);
                frame.Add(t);
            }
        }

        // ------------------------------------------------------------------
        //  Input and options
        // ------------------------------------------------------------------

        private void ApplyFraming(SystemLayout layout, float w, float h)
        {
            _view.Fit(layout, w, h);

            if (_options.Zoom > 0.0)
            {
                _view.MetresPerPixel = _options.Zoom;
                if (_view.MetresPerPixel > _view.MaxMetresPerPixel)
                    _view.MaxMetresPerPixel = _view.MetresPerPixel;
            }

            int pin = _options.ResolvePin(layout);
            if (pin >= 0)
            {
                _view.Selected = pin;
                _view.CentreOn(layout, pin);
            }
        }

        /// <summary>
        /// Custom Data, about twice a second rather than six times.
        ///
        /// Reading a string property every frame on every screen in a station
        /// is the kind of cost that only shows up on somebody else's machine.
        /// </summary>
        private void ReadOptions(SystemLayout layout)
        {
            if (++_optionTicks < 3) { AdvanceCycle(layout); return; }
            _optionTicks = 0;

            var term = _cube as Sandbox.ModAPI.IMyTerminalBlock;
            string data = term != null ? term.CustomData : null;

            if (!string.Equals(data, _lastCustomData, StringComparison.Ordinal))
            {
                _lastCustomData = data;
                _options = MapOptions.Parse(data);

                if (_options.Zoom > 0.0)
                {
                    _view.MetresPerPixel = _options.Zoom;
                    if (_view.MetresPerPixel > _view.MaxMetresPerPixel)
                        _view.MaxMetresPerPixel = _view.MetresPerPixel;
                }

                int pin = _options.ResolvePin(layout);
                if (pin >= 0)
                {
                    _view.Selected = pin;
                    _view.CentreOn(layout, pin);
                }
            }

            AdvanceCycle(layout);
        }

        /// <summary>
        /// Step the info panel along when nothing else is driving it.
        ///
        /// Suppressed by a pin and by touch, because a panel that changes under
        /// somebody who just selected a planet is not a feature.
        /// </summary>
        private void AdvanceCycle(SystemLayout layout)
        {
            if (!_options.Cycle) return;
            if (_options.ResolvePin(layout) >= 0) return;
            if (TouchGate.RecentlyTouched(_cube, _panel)) return;
            if (layout.Planets.Count == 0) return;

            if (++_cycleTicks < 24) return;   // roughly four seconds at Update10
            _cycleTicks = 0;

            _cycleIndex++;
            if (_cycleIndex >= layout.Planets.Count) _cycleIndex = 0;
            _view.Selected = _cycleIndex;
        }

        private void HandleTouch(TouchGate.Reading touch, SystemLayout layout, float w, float h)
        {
            if (!touch.Available) return;

            Vector2 cursor = touch.Cursor;

            if (touch.JustPressed)
            {
                _dragging = true;
                _pressAt = cursor;
                _lastCursor = cursor;
                _dragDistance = 0f;
                return;
            }

            if (touch.Pressed && _dragging)
            {
                Vector2 d = cursor - _lastCursor;
                _lastCursor = cursor;
                _dragDistance += Math.Abs(d.X) + Math.Abs(d.Y);
                if (_dragDistance > TapSlopPixels)
                    _view.PanByPixels(d.X, d.Y);
                return;
            }

            if (touch.JustReleased && _dragging)
            {
                _dragging = false;
                if (_dragDistance > TapSlopPixels) return;   // that was a drag

                float mapWidth = _view.HasSelection ? w * (1f - PanelWidth) : w;

                // Buttons first: they sit on top of the map, so the map must
                // not also answer a tap that landed on one.
                if (InButton(_pressAt, ZoomButtonCentre(mapWidth, h, true)))
                {
                    _view.ZoomAt(0.5, mapWidth * 0.5f, h * 0.5f);
                    return;
                }
                if (InButton(_pressAt, ZoomButtonCentre(mapWidth, h, false)))
                {
                    _view.ZoomAt(2.0, mapWidth * 0.5f, h * 0.5f);
                    return;
                }

                MapBody hit = SystemMapView.HitBody(_bodies, _pressAt.X, _pressAt.Y,
                                                    MinTapTarget, _options.ShowOthers);

                if (hit == null)
                {
                    // Empty space deselects, whichever kind was selected.
                    _view.Selected = -1;
                    _view.SelectedForeign = -1;
                    _view.SelectedRock = -1;
                    _pinnedForeignId = 0;
                }
                else if (hit.Kind == MapKind.Foreign)
                {
                    _view.SelectedForeign = hit.ForeignIndex;
                    _pinnedForeignId = ForeignIdAt(hit.ForeignIndex);
                }
                else if (hit.Kind == MapKind.Rock)
                {
                    // ITS OWN BRANCH, and not because it is tidier. Index on a
                    // rock is a position in SystemLayout.Asteroids; falling
                    // through to the line below would store it as Selected,
                    // which is read back as a position in Planets. The panel
                    // would then describe a real world, plausibly named, and
                    // entirely the wrong body.
                    _view.SelectedRock = hit.Index;
                    _pinnedForeignId = 0;
                }
                else
                {
                    _view.Selected = hit.Index;
                    _cycleIndex = hit.Index;
                    _pinnedForeignId = 0;
                }
            }
        }

        /// <summary>Entity id of the foreign body at a position in the drawn list, or 0.</summary>
        private long ForeignIdAt(int index)
        {
            if (_others == null || index < 0 || index >= _others.Count) return 0;
            ForeignBodySpec fb = _others[index];
            return fb == null ? 0 : fb.EntityId;
        }

        /// <summary>
        /// Seconds since this world started, for the scan throttle.
        ///
        /// Play time rather than wall clock: it stops while the game is paused,
        /// which is exactly the behaviour a "re-examine the world every ten
        /// seconds" rule wants. Zero on failure, which costs a single scan and
        /// no further ones -- a map that is one scan stale beats a screen that
        /// throws.
        /// </summary>
        private static double PlaySeconds()
        {
            try
            {
                return MyAPIGateway.Session != null
                    ? MyAPIGateway.Session.ElapsedPlayTime.TotalSeconds
                    : 0.0;
            }
            catch
            {
                return 0.0;
            }
        }

        private static bool InButton(Vector2 p, Vector2 centre)
        {
            return Math.Abs(p.X - centre.X) <= ButtonSize * 0.5f &&
                   Math.Abs(p.Y - centre.Y) <= ButtonSize * 0.5f;
        }

        /// <summary>
        /// Who to draw besides the block.
        ///
        /// Returns a filtered copy rather than mutating what the network
        /// handed us: FleetData is shared by every screen on this machine, and
        /// one block set to hide the faction must not hide them on the next
        /// block along.
        /// </summary>
        private List<FleetMember> Crew()
        {
            List<FleetMember> all = FleetData.Members;
            if (all == null || all.Count == 0) return null;

            if (_options.ShowFaction) return all;

            List<FleetMember> justMe = null;
            for (int i = 0; i < all.Count; i++)
            {
                FleetMember m = all[i];
                if (m == null || !m.IsSelf) continue;
                if (justMe == null) justMe = new List<FleetMember>(1);
                justMe.Add(m);
            }
            return justMe;
        }

        /// <summary>
        /// Where this screen is, which is what makes the map live.
        ///
        /// The block's own position, not the player's: a map on a station wall
        /// should mark the station, and a map in a ship should move with the
        /// ship. Both fall out of using the block.
        /// </summary>
        private Vector3D? ViewerPosition()
        {
            try
            {
                if (_cube == null || _cube.CubeGrid == null) return null;
                return _cube.GetPosition();
            }
            catch
            {
                return null;
            }
        }

        private static Color Dim(Color c, float f)
        {
            return new Color((int)(c.R * f), (int)(c.G * f), (int)(c.B * f));
        }

        private static int Clamp255(double v)
        {
            return v < 0 ? 0 : (v > 255 ? 255 : (int)v);
        }

        /// <summary>The block's background hue, at instrument brightness.</summary>
        private static Color Ground(Color c)
        {
            int max = Math.Max(c.R, Math.Max(c.G, c.B));
            if (max < 4) return new Color(6, 9, 13);

            double k = 26.0 / max;
            return new Color(Clamp255(c.R * k), Clamp255(c.G * k), Clamp255(c.B * k));
        }

        /// <summary>The block's foreground, lifted until it reads on that ground.</summary>
        private static Color Ink(Color c)
        {
            int max = Math.Max(c.R, Math.Max(c.G, c.B));
            if (max >= 150) return c;
            if (max < 4) return new Color(200, 214, 228);

            double k = 200.0 / max;
            return new Color(Clamp255(c.R * k), Clamp255(c.G * k), Clamp255(c.B * k));
        }

        /// <summary>
        /// Text trimmed to fit, with an ellipsis.
        ///
        /// The info panel has a hard right edge and MySprite does not wrap, so
        /// an ore list ran straight off the glass -- "Iron 10m, Nickel 9m, Si".
        /// MeasureStringInPixels is the surface's own measurement, so this is
        /// exact rather than a guess at character widths.
        /// </summary>
        private string Fit(string text, float maxPixels, float scale)
        {
            if (string.IsNullOrEmpty(text)) return text;

            try
            {
                _measure.Clear();
                _measure.Append(text);
                if (_panel.MeasureStringInPixels(_measure, "Monospace", scale).X <= maxPixels)
                    return text;

                for (int len = text.Length - 1; len > 1; len--)
                {
                    _measure.Clear();
                    _measure.Append(text, 0, len).Append('.');
                    if (_panel.MeasureStringInPixels(_measure, "Monospace", scale).X <= maxPixels)
                        return text.Substring(0, len) + ".";
                }
            }
            catch
            {
                // Measurement is a nicety; never lose the panel over it.
            }

            return text;
        }
    }
}
