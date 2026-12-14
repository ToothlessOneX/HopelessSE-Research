using System;
using System.Collections.Generic;
using System.Globalization;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// What the map is: everything about the system map EXCEPT drawing it.
    ///
    /// Projection, zoom, panning, selection, hit testing and the text of the
    /// info panel all live here, and none of it names a Space Engineers UI
    /// type. That is the same split as RichHudApi / RichHudMenu, for the same
    /// reason: the offline regression can compile and exercise this file with
    /// no game present, so the arithmetic that decides WHERE a planet appears
    /// is testable, while the part that turns an answer into sprites stays
    /// thin enough to read at a glance.
    ///
    /// HOW THE PROJECTION WORKS
    ///
    /// SystemGenerator places every body at
    ///
    ///     x = r * cos(theta) * cos(inclination)
    ///     y = r * sin(inclination)
    ///     z = r * sin(theta) * cos(inclination)
    ///
    /// so the ecliptic is the XZ plane and Y is nothing but the body's tilt
    /// out of it. A top-down view is therefore not an approximation of this
    /// system, it is the system: dropping Y loses only the inclination, which
    /// this map reports separately as a signed offset rather than pretending
    /// it does not exist.
    ///
    /// Orbits are circles about THE CENTRE OF THE SYSTEM THE BODY BELONGS TO
    /// -- not the world origin, not the star (which sits on an inner orbit of
    /// its own in most systems), and NOT one shared centre for the whole
    /// layout. That last one is the distinction this file got wrong until
    /// SystemCount arrived: with several systems in a world, drawing every
    /// orbit about SystemLayout.Centre put a planet three systems away on a
    /// twenty-thousand-kilometre circle centred on somebody else's star, and
    /// drew its belts around that star too. The bodies were in the right
    /// places and every ring between them was fiction.
    ///
    /// So a ring carries its own centre. Belts already knew theirs --
    /// BeltSpec.Centre has always been "the origin for a belt, the planet for
    /// a ring" -- and the map was throwing it away.
    ///
    /// Seen from above they are true circles, which is what makes them cheap
    /// to draw: two filled circles, the inner one in the background colour,
    /// produces a ring without needing a hollow-circle sprite the game does
    /// not ship. The renderer draws each at its own centre now, and the
    /// outermost-first sort is what keeps that safe: a ring big enough to
    /// contain another is always drawn, and punched, before the ring inside
    /// it, so no punch-out ever erases a ring that is already down.
    /// </summary>
    public enum MapKind
    {
        Star,
        Planet,
        Moon,
        /// <summary>A black hole or similar. Drawn, but never as a destination.</summary>
        Exotic,

        /// <summary>
        /// A captured asteroid: an irregular moon, or half of a binary pair.
        ///
        /// ITS OWN KIND RATHER THAN Moon, because the difference is the thing
        /// a player needs from the map. These have no gravity and no
        /// atmosphere; approaching one expecting a moon and finding neither is
        /// the kind of surprise a map exists to prevent. Index is the position
        /// in SystemLayout.Asteroids, NOT in Planets -- see MapBody.Index.
        /// </summary>
        Rock,
        /// <summary>Wherever the screen itself is. The live part of a live map.</summary>
        Viewer,

        /// <summary>
        /// The player this screen belongs to.
        ///
        /// Separate from Viewer on purpose. On a station LCD the block marks
        /// the station and this marks you, and they are different places the
        /// moment you undock. On a ship they sit on top of each other, which
        /// is correct and costs nothing.
        /// </summary>
        Self,

        /// <summary>
        /// A body this mod did not place: Real Solar Systems, a hand-built
        /// save, anything from the editor, a gas giant.
        ///
        /// Its own kind rather than Planet, because almost everything the map
        /// offers for one of our worlds is meaningless for these. There is no
        /// index into our layout, no survey line, no ore table and no orbit we
        /// know anything about. Drawing one as an ordinary planet would put a
        /// destination on the screen that /procsys info cannot answer for.
        /// </summary>
        Foreign,

        /// <summary>Somebody else in your faction.</summary>
        Crew
    }

    /// <summary>
    /// One concentric band about the system centre: a planet's orbit drawn as
    /// a hairline, or an asteroid belt drawn as the annulus it actually is.
    ///
    /// Radii are WORLD METRES. Converting to pixels is the renderer's job,
    /// because only the renderer knows how thin a line is still visible.
    /// </summary>
    public struct MapRing
    {
        public double OuterRadius;
        public double InnerRadius;
        public bool IsBelt;

        /// <summary>Index into SystemLayout.Belts, or -1 for a plain orbit.</summary>
        public int BeltIndex;

        /// <summary>
        /// WORLD centre this ring is drawn about, in the ecliptic. Not a
        /// screen position: only the renderer knows the pan and the zoom.
        ///
        /// In a single-system world this is the layout centre for every ring
        /// and the map draws exactly what it always did. It earns its keep the
        /// moment SystemCount goes above one.
        /// </summary>
        public double CentreX;
        public double CentreZ;
    }

    /// <summary>One drawn body, already in surface pixels.</summary>
    public class MapBody
    {
        public MapKind Kind;

        /// <summary>
        /// Index into SystemLayout.Planets. -1 for the star and for the
        /// viewer, neither of which is a member of that list.
        /// </summary>
        public int Index;

        /// <summary>
        /// Index into the foreign-body list this frame was built from, or -1.
        ///
        /// Deliberately NOT folded into Index. Index means "a place in our
        /// layout", and a body somebody else placed has no place there. Every
        /// caller that looks a planet up by Index -- the info panel, the cycle,
        /// the pin -- would be quietly indexing the wrong list if these shared
        /// a field, and it would look like a labelling bug rather than a
        /// lookup one.
        /// </summary>
        public int ForeignIndex = -1;

        public string Label;

        /// <summary>Centre, in surface pixels.</summary>
        public float X;
        public float Y;

        /// <summary>Drawn radius in pixels -- never the true scale. See Build.</summary>
        public float Radius;

        public Color Colour;

        /// <summary>
        /// Signed metres above (+) or below (-) the ecliptic. Reported rather
        /// than drawn, because a top-down map has nowhere honest to put it.
        /// </summary>
        public double PlaneOffset;

        public bool Selected;
    }

    public class SystemMapView
    {
        // ------------------------------------------------------------------
        //  View state
        // ------------------------------------------------------------------

        /// <summary>
        /// The zoom, expressed the way the projection actually uses it. Bigger
        /// means more system per pixel, i.e. further out.
        /// </summary>
        public double MetresPerPixel = 1.0;

        /// <summary>World-space point sitting at the middle of the screen.</summary>
        public double PanX;
        public double PanZ;

        private int _selected = -1;
        private int _selectedForeign = -1;
        private int _selectedRock = -1;

        /// <summary>
        /// Index into SystemLayout.Planets, or -1 for nothing selected.
        ///
        /// A property rather than a field because the two selections are
        /// mutually exclusive and there are four places that set this one.
        /// Enforcing it here means none of them has to remember: selecting one
        /// of our worlds cannot leave a foreign body still marked as picked in
        /// the info panel.
        /// </summary>
        public int Selected
        {
            get { return _selected; }
            set
            {
                _selected = value;
                if (value >= 0) { _selectedForeign = -1; _selectedRock = -1; }
            }
        }

        /// <summary>
        /// Index into the foreign-body list passed to Build, or -1.
        ///
        /// Setting it clears Selected, for the same reason and in the same
        /// direction as above.
        /// </summary>
        public int SelectedForeign
        {
            get { return _selectedForeign; }
            set
            {
                _selectedForeign = value;
                if (value >= 0) { _selected = -1; _selectedRock = -1; }
            }
        }

        /// <summary>
        /// Index into SystemLayout.Asteroids, or -1.
        ///
        /// A THIRD SELECTION AND NOT A REUSE OF Selected, for the reason
        /// MapBody.Index already warns about: Selected is a position in
        /// Planets. A rock stored there would be read back as a planet index,
        /// and the info panel would confidently describe whichever world
        /// happened to sit at that position -- a real body, plausibly named,
        /// completely the wrong one.
        /// </summary>
        public int SelectedRock
        {
            get { return _selectedRock; }
            set
            {
                _selectedRock = value;
                if (value >= 0) { _selected = -1; _selectedForeign = -1; }
            }
        }

        /// <summary>True when the info panel has something to show.</summary>
        public bool HasSelection
        {
            get { return _selected >= 0 || _selectedForeign >= 0 || _selectedRock >= 0; }
        }

        /// <summary>
        /// Zoom limits, in metres per pixel. The close limit is one metre per
        /// pixel because a planet is tens of kilometres across and there is
        /// nothing to see past that; the far limit is set by Fit and then
        /// loosened a little so a player can always pull back far enough to
        /// find themselves again.
        /// </summary>
        public double MinMetresPerPixel = 1.0;
        public double MaxMetresPerPixel = double.MaxValue;

        /// <summary>
        /// Smallest a body may be drawn, in pixels.
        ///
        /// At a zoom that fits a whole system on a 512-pixel LCD, one pixel is
        /// tens of kilometres: EVERY planet is smaller than a pixel and the map
        /// would be an empty screen with a star on it. So bodies are drawn at a
        /// legible minimum rather than to scale, which is what every real
        /// system map does, and the info panel carries the true diameter for
        /// anyone who wants the number.
        /// </summary>
        public float MinBodyPixels = 3.0f;
        public float MinMoonPixels = 2.0f;

        // ------------------------------------------------------------------
        //  Projection
        // ------------------------------------------------------------------

        private float _halfW;
        private float _halfH;

        /// <summary>Screen X of a world point. Call Build first, or after any resize.</summary>
        public float ScreenX(double worldX)
        {
            return _halfW + (float)((worldX - PanX) / MetresPerPixel);
        }

        /// <summary>
        /// Screen Y of a world Z.
        ///
        /// World +Z maps to screen DOWN. That is a choice, not an accident:
        /// it makes the map agree with the way the game's own GPS list and the
        /// F11 debug view read, so a player comparing the two is not silently
        /// mirrored.
        /// </summary>
        public float ScreenY(double worldZ)
        {
            return _halfH + (float)((worldZ - PanZ) / MetresPerPixel);
        }

        /// <summary>Pixels per world metre. Handy for radii.</summary>
        public double PixelsPerMetre { get { return 1.0 / MetresPerPixel; } }

        // ------------------------------------------------------------------
        //  Framing
        // ------------------------------------------------------------------

        /// <summary>
        /// Frame the whole system: everything visible, with a small margin.
        ///
        /// Sized from the OUTERMOST thing in the layout rather than from the
        /// outermost planet, because a belt beyond the last planet is common
        /// and a map that cuts it off looks broken.
        /// </summary>
        public void Fit(SystemLayout layout, float width, float height)
        {
            _halfW = width * 0.5f;
            _halfH = height * 0.5f;

            // PAN TO THE MIDDLE OF THE SYSTEMS, not to the first one's star.
            //
            // The framing is still a RADIUS about a pan point, exactly as it
            // always was -- only the pan point changed, from "the layout
            // centre" to "the middle of the system centres".
            //
            // Those are THE SAME POINT for a single system, which is the
            // property that matters: one system frames precisely as it always
            // did, star in the middle with its orbits concentric about it.
            //
            // Framing on the bounding box of the BODIES was tried first and is
            // wrong for the common case: a single system is a snapshot of
            // planets at scattered angles, so the box of them is lopsided and
            // pushes the star off centre. Nobody wants that to fix a problem
            // they do not have.
            Vector3D pan = SystemsMidpoint(layout);
            PanX = pan.X;
            PanZ = pan.Z;

            double extent = FarthestExtent(layout, pan);
            if (extent <= 0.0) extent = 1000.0;   // an empty layout still needs a scale

            // 0.9 leaves a margin so the outermost orbit is not flush with the
            // bezel, and so a label at the edge has somewhere to sit.
            double half = Math.Min(width, height) * 0.5 * 0.9;
            if (half < 1.0) half = 1.0;

            MetresPerPixel = extent / half;
            if (MetresPerPixel < MinMetresPerPixel) MetresPerPixel = MinMetresPerPixel;

            // Allow pulling back to four times the whole system, no further.
            MaxMetresPerPixel = MetresPerPixel * 4.0;
        }

        /// <summary>
        /// Distance from the system centre to the outermost feature: planet,
        /// moon, belt edge or star.
        /// </summary>
        public static double FarthestExtent(SystemLayout layout)
        {
            return FarthestExtent(layout, layout != null ? layout.CentreVector : Vector3D.Zero);
        }

        /// <summary>
        /// The same measurement about an arbitrary point.
        ///
        /// Fit needs this because it no longer pans to the layout centre on a
        /// multi-system world: measuring the reach from one point and then
        /// framing on another gives a zoom that is wrong in both directions at
        /// once, too tight on one side and too loose on the other.
        /// </summary>
        public static double FarthestExtent(SystemLayout layout, Vector3D c)
        {
            if (layout == null) return 0.0;
            double far = 0.0;

            if (layout.Planets != null)
            {
                for (int i = 0; i < layout.Planets.Count; i++)
                {
                    PlanetSpec p = layout.Planets[i];
                    if (p == null) continue;
                    Vector3D v = p.GetCenter() - c;
                    double d = Math.Sqrt(v.X * v.X + v.Z * v.Z) + p.Size * 0.5;
                    if (d > far) far = d;
                }
            }

            if (layout.Belts != null)
            {
                for (int i = 0; i < layout.Belts.Count; i++)
                {
                    BeltSpec b = layout.Belts[i];
                    if (b == null || b.IsRing) continue;   // rings ride with their planet
                    if (b.OuterRadius > far) far = b.OuterRadius;
                }
            }

            // EVERY star. In a multi-system world the far ones sit at the
            // centres of the other systems, and a Fit that ignored them would
            // frame the first system and push the rest off the glass.
            if (layout.Stars != null)
            {
                for (int i = 0; i < layout.Stars.Count; i++)
                {
                    StarSpec s = layout.Stars[i];
                    if (s == null) continue;
                    Vector3D v = s.GetCenter() - c;
                    double d = Math.Sqrt(v.X * v.X + v.Z * v.Z) + s.Radius;
                    if (d > far) far = d;
                }
            }
            else if (layout.Star != null)
            {
                Vector3D v = layout.Star.GetCenter() - c;
                double d = Math.Sqrt(v.X * v.X + v.Z * v.Z) + layout.Star.Radius;
                if (d > far) far = d;
            }

            return far;
        }

        /// <summary>
        /// The middle of the system centres, in the ecliptic.
        ///
        /// One system returns that system's centre unchanged, so nothing about
        /// the single-system framing moves. Several returns the middle of the
        /// box they occupy, which is what stops the far ones crowding an edge.
        ///
        /// The midpoint of the BOX, not the mean of the centres: an average is
        /// dragged toward wherever the systems happen to be densest, so four
        /// clustered systems and one distant one would still frame on the
        /// cluster and push the fifth off the glass.
        /// </summary>
        private static Vector3D SystemsMidpoint(SystemLayout layout)
        {
            if (layout == null) return Vector3D.Zero;

            int n = layout.SystemCount;
            if (n <= 1) return layout.CentreVector;

            double minX = double.MaxValue, maxX = double.MinValue;
            double minZ = double.MaxValue, maxZ = double.MinValue;

            for (int i = 0; i < n; i++)
            {
                Vector3D c = layout.CentreOf(i);
                if (c.X < minX) minX = c.X;
                if (c.X > maxX) maxX = c.X;
                if (c.Z < minZ) minZ = c.Z;
                if (c.Z > maxZ) maxZ = c.Z;
            }

            return new Vector3D((minX + maxX) * 0.5, layout.CentreVector.Y, (minZ + maxZ) * 0.5);
        }

        /// <summary>
        /// Zoom about a fixed point on the screen -- the cursor if there is
        /// one, the middle otherwise.
        ///
        /// Zooming about the screen centre instead is the classic mistake: the
        /// thing the player is looking at slides away as they zoom towards it,
        /// and on a touch screen that feels broken rather than merely awkward.
        /// </summary>
        public void ZoomAt(double factor, float anchorX, float anchorY)
        {
            if (factor <= 0.0) return;

            // World point currently under the anchor.
            double wx = PanX + (anchorX - _halfW) * MetresPerPixel;
            double wz = PanZ + (anchorY - _halfH) * MetresPerPixel;

            double next = MetresPerPixel * factor;
            if (next < MinMetresPerPixel) next = MinMetresPerPixel;
            if (next > MaxMetresPerPixel) next = MaxMetresPerPixel;
            MetresPerPixel = next;

            // Put it back under the anchor.
            PanX = wx - (anchorX - _halfW) * MetresPerPixel;
            PanZ = wz - (anchorY - _halfH) * MetresPerPixel;
        }

        /// <summary>Drag the map by a screen-space delta.</summary>
        public void PanByPixels(float dx, float dy)
        {
            PanX -= dx * MetresPerPixel;
            PanZ -= dy * MetresPerPixel;
        }

        /// <summary>Centre the view on one body without changing the zoom.</summary>
        public void CentreOn(SystemLayout layout, int planetIndex)
        {
            if (layout == null || layout.Planets == null) return;
            if (planetIndex < 0 || planetIndex >= layout.Planets.Count) return;

            PlanetSpec p = layout.Planets[planetIndex];
            if (p == null) return;

            Vector3D c = p.GetCenter();
            PanX = c.X;
            PanZ = c.Z;
        }

        // ------------------------------------------------------------------
        //  Building a frame
        // ------------------------------------------------------------------

        /// <summary>
        /// Turn a layout into rings and bodies in surface pixels.
        ///
        /// RINGS COME BACK SORTED OUTERMOST FIRST, and that ordering is load
        /// bearing. The renderer draws each band as a filled circle in the band
        /// colour followed by a slightly smaller filled circle in the BACKGROUND
        /// colour; painting them outermost first leaves concentric rings, while
        /// any other order paints over the ones already drawn. It is a cheap
        /// trick -- two sprites a band instead of a hundred -- but it only works
        /// in that order, so the order is produced here rather than left to the
        /// caller to remember.
        ///
        /// <paramref name="viewer"/> is where the screen itself is, and is what
        /// makes this a live map rather than a picture. Null is accepted: on a
        /// dedicated server or before the local grid is known there is simply no
        /// viewer marker.
        /// </summary>
        public void Build(SystemLayout layout, Vector3D? viewer,
                          float width, float height,
                          List<MapRing> rings, List<MapBody> bodies)
        {
            Build(layout, viewer, null, width, height, rings, bodies);
        }

        /// <summary>
        /// As above, plus the people. <paramref name="crew"/> may be null or
        /// empty, which is the ordinary single-player case.
        /// </summary>
        public void Build(SystemLayout layout, Vector3D? viewer, List<FleetMember> crew,
                          float width, float height,
                          List<MapRing> rings, List<MapBody> bodies)
        {
            Build(layout, viewer, crew, null, width, height, rings, bodies);
        }

        /// <summary>
        /// As above, plus bodies this mod did not place.
        ///
        /// <paramref name="others"/> is passed IN rather than looked up here on
        /// purpose. Everything in this file is framework-free -- it takes data
        /// and returns pixels, which is why it can be tested offline without
        /// the game. Enumerating entities inside it would end that, and the
        /// caller is better placed to decide how often the world is worth
        /// re-scanning anyway.
        ///
        /// THEY ARE NOT FRAMED. Fit sizes the view from our layout alone, and
        /// that is not an oversight. Real Solar Systems keeps its real planets
        /// millions of kilometres apart, so a fit that included them would zoom
        /// out until our entire system was one pixel -- the map would technically
        /// show everything and be readable about nothing. Foreign bodies are
        /// drawn where they fall in the view we already have, and the ones that
        /// fall a long way outside it are dropped here rather than handed to the
        /// renderer as sprites and labels nobody will ever see.
        /// </summary>
        public void Build(SystemLayout layout, Vector3D? viewer, List<FleetMember> crew,
                          List<ForeignBodySpec> others,
                          float width, float height,
                          List<MapRing> rings, List<MapBody> bodies)
        {
            if (rings != null) rings.Clear();
            if (bodies != null) bodies.Clear();

            _halfW = width * 0.5f;
            _halfH = height * 0.5f;

            if (layout == null) return;

            Vector3D centre = layout.CentreVector;

            // -- bands ------------------------------------------------------
            if (rings != null)
            {
                if (layout.Planets != null)
                {
                    for (int i = 0; i < layout.Planets.Count; i++)
                    {
                        PlanetSpec p = layout.Planets[i];
                        if (p == null || p.IsMoon) continue;   // moons ride with their parent

                        // ITS OWN SYSTEM'S CENTRE, not the layout's. Measured
                        // from the wrong one, a planet in the third system
                        // produces a ring the size of the gap between systems,
                        // centred on the first system's star and passing
                        // through everything in between.
                        Vector3D sc = layout.CentreOf(p.SystemIndex);

                        Vector3D v = p.GetCenter() - sc;
                        double r = Math.Sqrt(v.X * v.X + v.Z * v.Z);
                        if (r <= 0.0) continue;

                        rings.Add(new MapRing
                        {
                            OuterRadius = r,
                            InnerRadius = r,
                            IsBelt = false,
                            BeltIndex = -1,
                            CentreX = sc.X,
                            CentreZ = sc.Z
                        });
                    }
                }

                if (layout.Belts != null)
                {
                    for (int i = 0; i < layout.Belts.Count; i++)
                    {
                        BeltSpec b = layout.Belts[i];
                        if (b == null || b.IsRing) continue;

                        // BeltSpec.Centre has always carried this and the map
                        // has always ignored it, which was harmless only while
                        // every belt in a world shared one centre.
                        Vector3D bc = b.Centre.ToVector3D();

                        rings.Add(new MapRing
                        {
                            OuterRadius = b.OuterRadius,
                            InnerRadius = b.InnerRadius,
                            IsBelt = true,
                            BeltIndex = i,
                            CentreX = bc.X,
                            CentreZ = bc.Z
                        });
                    }
                }

                rings.Sort(CompareRingsOutermostFirst);
            }

            if (bodies == null) return;

            // -- stars ------------------------------------------------------
            //
            // One per system. Index stays -1 for all of them: it is the
            // PLANET index and a star is not a planet, which is exactly why
            // the star has always carried -1 and why HitBody skips them.
            var stars = layout.Stars;
            if (stars == null || stars.Count == 0)
            {
                stars = new List<StarSpec>();
                if (layout.Star != null) stars.Add(layout.Star);
            }

            for (int si = 0; si < stars.Count; si++)
            {
                StarSpec star = stars[si];
                if (star == null) continue;

                Vector3D sc = star.GetCenter();
                string label = star.Name;
                if (string.IsNullOrEmpty(label))
                    label = stars.Count > 1 ? "Star " + (si + 1) : "Star";

                bodies.Add(new MapBody
                {
                    Kind = MapKind.Star,
                    Index = -1,
                    Label = label,
                    X = ScreenX(sc.X),
                    Y = ScreenY(sc.Z),
                    Radius = PixelRadius(star.Radius, 4.0f),
                    Colour = star.GetGpsColor(),
                    PlaneOffset = sc.Y - centre.Y,
                    Selected = false
                });
            }

            // -- bodies -----------------------------------------------------
            if (layout.Planets != null)
            {
                for (int i = 0; i < layout.Planets.Count; i++)
                {
                    PlanetSpec p = layout.Planets[i];
                    if (p == null) continue;

                    Vector3D pc = p.GetCenter();

                    MapKind kind = p.IsExotic ? MapKind.Exotic
                                 : p.IsMoon ? MapKind.Moon
                                            : MapKind.Planet;

                    bodies.Add(new MapBody
                    {
                        Kind = kind,
                        Index = i,
                        Label = p.Name,
                        X = ScreenX(pc.X),
                        Y = ScreenY(pc.Z),
                        // Size is a DIAMETER. Halving it is not a detail: get
                        // this wrong and every body is drawn twice the size it
                        // should be, which looks plausible and is wrong.
                        Radius = PixelRadius(p.Size * 0.5f,
                                             kind == MapKind.Moon ? MinMoonPixels : MinBodyPixels),
                        Colour = p.GetColor(),
                        PlaneOffset = pc.Y - centre.Y,
                        Selected = (i == Selected)
                    });
                }
            }

            // -- captured asteroids ------------------------------------------
            //
            // After the planets and before the foreign bodies, so a rock is
            // never drawn over one of our own worlds and never hides one
            // somebody else placed.
            //
            // INDEX IS INTO Asteroids, and MapKind.Rock is what says so. Every
            // caller that looks a body up by Index -- the info panel, the
            // cycle, the pin -- keys off Kind, so a rock cannot be read as a
            // planet index and quietly return the wrong world.
            if (layout.Asteroids != null)
            {
                for (int i = 0; i < layout.Asteroids.Count; i++)
                {
                    AsteroidSpec a = layout.Asteroids[i];
                    if (a == null || !a.Spawned) continue;

                    Vector3D ac = a.GetCenter();

                    bodies.Add(new MapBody
                    {
                        Kind = MapKind.Rock,
                        Index = i,
                        Label = a.Name,
                        X = ScreenX(ac.X),
                        Y = ScreenY(ac.Z),
                        // Radius, not diameter: AsteroidSpec stores the radius
                        // because that is what CreateProceduralVoxelMap takes.
                        // The planets above halve their Size for the same
                        // reason in reverse, and mixing the two up is how a
                        // rock ends up drawn the size of a moon.
                        Radius = PixelRadius(a.Radius, MinMoonPixels),
                        Colour = RockColour,
                        PlaneOffset = ac.Y - centre.Y,
                        Selected = false
                    });
                }
            }

            // -- bodies somebody else placed --------------------------------
            //
            // After ours and before the people, so one of these can never be
            // drawn over a world this mod is actually responsible for, and the
            // markers for the crew and the block still land on top of
            // everything.
            if (others != null)
            {
                for (int i = 0; i < others.Count; i++)
                {
                    ForeignBodySpec fb = others[i];
                    if (fb == null) continue;

                    Vector3D fc = fb.Position.ToVector3D();
                    float fx = ScreenX(fc.X);
                    float fy = ScreenY(fc.Z);

                    // One screen of margin in each direction: enough that a body
                    // just off the edge still contributes its disc when it is
                    // half on, and little enough that a Real Solar Systems world
                    // a hundred screens away costs nothing.
                    if (fx < -width || fx > width * 2f) continue;
                    if (fy < -height || fy > height * 2f) continue;

                    bodies.Add(new MapBody
                    {
                        Kind = MapKind.Foreign,
                        Index = -1,
                        ForeignIndex = i,
                        Label = fb.Name,
                        X = fx,
                        Y = fy,
                        // NOT halved. PlanetSpec.Size just above is a diameter;
                        // ForeignBodySpec.Radius is a radius, read from
                        // MyPlanet.MaximumRadius. Halving it here would draw
                        // every foreign world at half size, which looks fine
                        // and is wrong.
                        Radius = PixelRadius(fb.Radius, MinBodyPixels),
                        Colour = ForeignColour,
                        PlaneOffset = fc.Y - centre.Y,
                        Selected = (i == SelectedForeign)
                    });
                }
            }

            // -- the crew ---------------------------------------------------
            //
            // Added BEFORE the viewer so the block's own marker is drawn last
            // and stays visible when somebody is standing next to it.
            if (crew != null)
            {
                for (int i = 0; i < crew.Count; i++)
                {
                    FleetMember m = crew[i];
                    if (m == null) continue;

                    Vector3D mp = m.Position.ToVector3D();
                    bodies.Add(new MapBody
                    {
                        Kind = m.IsSelf ? MapKind.Self : MapKind.Crew,
                        Index = -1,
                        Label = m.Name,
                        X = ScreenX(mp.X),
                        Y = ScreenY(mp.Z),
                        Radius = m.IsSelf ? 4f : 3f,
                        Colour = m.IsSelf ? Color.White : new Color(150, 200, 255),
                        PlaneOffset = mp.Y - centre.Y,
                        Selected = false
                    });
                }
            }

            // -- the viewer -------------------------------------------------
            if (viewer.HasValue)
            {
                Vector3D v = viewer.Value;
                bodies.Add(new MapBody
                {
                    Kind = MapKind.Viewer,
                    Index = -1,
                    Label = "You",
                    X = ScreenX(v.X),
                    Y = ScreenY(v.Z),
                    Radius = 4.0f,
                    Colour = Color.White,
                    PlaneOffset = v.Y - centre.Y,
                    Selected = false
                });
            }
        }

        /// <summary>
        /// The one colour on the map that does not come from a GPS marker.
        ///
        /// A foreign body has no marker of ours to borrow a colour from, and
        /// giving it one of our palette entries would be a lie about where it
        /// came from. A desaturated slate reads as "present, not ours" beside
        /// the coloured worlds without disappearing into the ground.
        /// </summary>
        public static readonly Color ForeignColour = new Color(150, 158, 172);

        /// <summary>
        /// Captured asteroids. Warmer than the foreign grey and duller than any
        /// world, so a rock reads as rock at a glance without competing with
        /// the planets for attention.
        /// </summary>
        public static readonly Color RockColour = new Color(198, 186, 160);

        private static int CompareRingsOutermostFirst(MapRing a, MapRing b)
        {
            return b.OuterRadius.CompareTo(a.OuterRadius);
        }

        private float PixelRadius(double worldRadius, float floorPixels)
        {
            double px = worldRadius / MetresPerPixel;
            return px < floorPixels ? floorPixels : (float)px;
        }

        // ------------------------------------------------------------------
        //  Hit testing
        // ------------------------------------------------------------------

        /// <summary>
        /// Which body is under a point, or -1.
        ///
        /// Two rules that matter more than they look:
        ///
        /// The tap target is grown to a minimum radius, because a moon drawn
        /// two pixels across is a two pixel target and nobody hits it on a
        /// screen they are standing in front of.
        ///
        /// The NEAREST centre wins rather than the first hit, so a moon sitting
        /// on top of its parent can still be selected instead of being
        /// permanently shadowed by the bigger disc behind it.
        /// </summary>
        public static int HitTest(List<MapBody> bodies, float px, float py, float minTargetPixels)
        {
            MapBody hit = HitBody(bodies, px, py, minTargetPixels, false);
            return hit == null ? -1 : hit.Index;
        }

        /// <summary>
        /// As above, but hands back the body rather than a layout index, so a
        /// caller can tell one of our worlds from one somebody else placed.
        ///
        /// <paramref name="includeForeign"/> is false for the old behaviour
        /// exactly: with it off, a foreign body is not a target at all and a tap
        /// landing on one falls through to whatever of ours is behind it.
        /// </summary>
        public static MapBody HitBody(List<MapBody> bodies, float px, float py,
                                      float minTargetPixels, bool includeForeign)
        {
            if (bodies == null) return null;

            MapBody best = null;
            float bestDistSq = float.MaxValue;

            for (int i = 0; i < bodies.Count; i++)
            {
                MapBody b = bodies[i];
                if (b == null) continue;

                // Star, viewer and crew are not selectable.
                bool selectable = b.Index >= 0 ||
                                  (includeForeign && b.Kind == MapKind.Foreign);
                if (!selectable) continue;

                float target = b.Radius < minTargetPixels ? minTargetPixels : b.Radius;
                float dx = px - b.X;
                float dy = py - b.Y;
                float distSq = dx * dx + dy * dy;

                if (distSq <= target * target && distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    best = b;
                }
            }

            return best;
        }

        // ------------------------------------------------------------------
        //  The info panel
        // ------------------------------------------------------------------

        /// <summary>
        /// What the panel says about the selected body.
        ///
        /// Text rather than a structure on purpose: this is the one place the
        /// map has to be honest about units, and keeping the formatting here
        /// means the renderer cannot quietly print metres where kilometres
        /// were meant.
        /// </summary>
        /// <summary>
        /// The info panel for a captured asteroid.
        ///
        /// SEPARATE FROM InfoText BECAUSE ALMOST NOTHING IT PRINTS APPLIES.
        /// A rock has no generator, no atmosphere, no gravity, no ore table and
        /// no survey line. Threading it through the planet panel would mean
        /// six emptiness checks and a reader left wondering whether the blanks
        /// are missing data or the answer.
        ///
        /// The one line that matters most is the gravity one, and it is stated
        /// rather than omitted: somebody reading this is deciding whether to
        /// land on it.
        /// </summary>
        public static string RockInfoText(SystemLayout layout, int index, Vector3D? viewer)
        {
            if (layout == null || layout.Asteroids == null) return null;
            if (index < 0 || index >= layout.Asteroids.Count) return null;

            AsteroidSpec a = layout.Asteroids[index];
            if (a == null) return null;

            var sb = new System.Text.StringBuilder();
            sb.Append(a.Name).Append('\n');

            sb.Append(a.IsMoon        ? "Captured moon"
                    : a.OrbitsAsteroid ? "Binary companion"
                                       : "Binary asteroid").Append('\n');

            sb.Append("Across    ").Append(Km(a.Radius * 2.0)).Append('\n');
            sb.Append("Gravity   none -- it is a rock\n");

            Vector3D ac = a.GetCenter();

            if (a.IsMoon && layout.Planets != null)
            {
                int pi = a.ParentPlanetIndex;
                if (pi >= 0 && pi < layout.Planets.Count && layout.Planets[pi] != null)
                {
                    PlanetSpec parent = layout.Planets[pi];
                    sb.Append("Orbits    ").Append(parent.Name).Append('\n');
                    sb.Append("Altitude  ")
                      .Append(Km(Flat(ac - parent.GetCenter()) - parent.Size * 0.5))
                      .Append('\n');
                }
            }
            else if (a.OrbitsAsteroid)
            {
                int ai = a.ParentAsteroidIndex;
                if (ai >= 0 && ai < layout.Asteroids.Count && layout.Asteroids[ai] != null)
                    sb.Append("Orbits    ").Append(layout.Asteroids[ai].Name).Append('\n');
            }
            else
            {
                sb.Append("Orbit     ")
                  .Append(Km(Flat(ac - layout.CentreOf(a.SystemIndex))))
                  .Append('\n');
            }

            if (layout.SystemCount > 1)
                sb.Append("System    ").Append(a.SystemIndex + 1)
                  .Append(" of ").Append(layout.SystemCount).Append('\n');

            if (viewer.HasValue)
            {
                double range = Vector3D.Distance(viewer.Value, ac) - a.Radius;
                if (range < 0.0) range = 0.0;
                sb.Append("Range     ").Append(Km(range)).Append('\n');
            }

            return sb.ToString();
        }

        public static string InfoText(SystemLayout layout, int index, Vector3D? viewer)
        {
            if (layout == null || layout.Planets == null) return "";
            if (index < 0 || index >= layout.Planets.Count) return "";

            PlanetSpec p = layout.Planets[index];
            if (p == null) return "";

            var sb = new System.Text.StringBuilder();
            sb.Append(p.Name).Append('\n');

            if (p.IsExotic)
                sb.Append("HAZARD -- do not approach\n");

            sb.Append(p.IsMoon ? "Moon" : "Planet");
            if (!string.IsNullOrEmpty(p.Generator))
                sb.Append(" / ").Append(p.Generator);
            sb.Append('\n');

            sb.Append("Diameter  ").Append(Km(p.Size)).Append('\n');

            Vector3D pc = p.GetCenter();

            // Measured from THIS BODY'S system, not from the layout. On a
            // multi-system world the layout centre is another star entirely,
            // and reporting the distance to it as an "orbit" is not a rounding
            // error -- it is the distance between two systems printed in the
            // field a player uses to judge a burn.
            Vector3D psc = layout.CentreOf(p.SystemIndex);

            sb.Append("Orbit     ").Append(Km(Flat(pc - psc))).Append('\n');

            // Which one, when there is more than one. Without this the map
            // shows three clusters and gives no way to tell which star a world
            // belongs to.
            if (layout.SystemCount > 1)
                sb.Append("System    ").Append(p.SystemIndex + 1)
                  .Append(" of ").Append(layout.SystemCount).Append('\n');

            double tilt = pc.Y - psc.Y;
            if (Math.Abs(tilt) >= 1000.0)
                sb.Append("Off plane ")
                  .Append(tilt >= 0 ? "+" : "-")
                  .Append(Km(Math.Abs(tilt)))
                  .Append('\n');

            if (p.IsMoon && p.ParentIndex >= 0 && p.ParentIndex < layout.Planets.Count)
            {
                PlanetSpec parent = layout.Planets[p.ParentIndex];
                if (parent != null) sb.Append("Orbits    ").Append(parent.Name).Append('\n');
            }

            if (viewer.HasValue)
            {
                double range = Vector3D.Distance(viewer.Value, pc) - p.Size * 0.5;
                if (range < 0.0) range = 0.0;
                sb.Append("Range     ").Append(Km(range)).Append('\n');
            }

            if (!p.Spawned)
                sb.Append("Not yet generated\n");

            return sb.ToString();
        }

        /// <summary>
        /// What the panel says about a body this mod did not place.
        ///
        /// SHORTER THAN THE ONE ABOVE, AND HONESTLY SO. For one of our worlds
        /// the mod knows the archetype, the ore table, the parent it orbits and
        /// whether it has spawned yet. For one of these it knows a name, a
        /// position, a radius, and whichever generator subtype the game would
        /// admit to. Everything else -- a survey line, an ore list, an orbit --
        /// would have to be invented, and an invented ore list on an LCD is
        /// worse than a blank one: somebody flies there.
        ///
        /// So the panel says what it is, where it is, how far away, and who it
        /// came from, and stops.
        /// </summary>
        public static string ForeignInfoText(SystemLayout layout, ForeignBodySpec fb,
                                             Vector3D? viewer)
        {
            if (fb == null) return "";

            var sb = new System.Text.StringBuilder();
            sb.Append(string.IsNullOrEmpty(fb.Name) ? "Unnamed body" : fb.Name).Append('\n');

            sb.Append(fb.IsGasGiant ? "Gas giant" : "Planet").Append(" / not ours\n");

            if (!string.IsNullOrEmpty(fb.Generator))
                sb.Append(fb.Generator).Append('\n');

            // Radius, not diameter, is what the scan records. Printed as a
            // diameter so it can be compared with every other body on the map.
            if (fb.Radius > 0.0)
                sb.Append("Diameter  ").Append(Km(fb.Radius * 2.0)).Append('\n');

            Vector3D fc = fb.Position.ToVector3D();

            if (layout != null)
            {
                Vector3D centre = layout.CentreVector;
                sb.Append("Distance  ").Append(Km(Flat(fc - centre))).Append('\n');

                double tilt = fc.Y - centre.Y;
                if (Math.Abs(tilt) >= 1000.0)
                    sb.Append("Off plane ")
                      .Append(tilt >= 0 ? "+" : "-")
                      .Append(Km(Math.Abs(tilt)))
                      .Append('\n');
            }

            if (viewer.HasValue)
            {
                double range = Vector3D.Distance(viewer.Value, fc) - fb.Radius;
                if (range < 0.0) range = 0.0;
                sb.Append("Range     ").Append(Km(range)).Append('\n');
            }

            sb.Append("\nPlaced by another mod\nor by hand. This mod\n" +
                      "generated around it.\n");

            return sb.ToString();
        }

        /// <summary>Distance in the ecliptic only -- the orbit radius.</summary>
        private static double Flat(Vector3D v)
        {
            return Math.Sqrt(v.X * v.X + v.Z * v.Z);
        }

        /// <summary>
        /// Metres in, a readable distance out.
        ///
        /// Space Engineers distances span metres to hundreds of millions of
        /// metres, and printing either end in the other's units is unreadable,
        /// so the unit is chosen from the magnitude rather than fixed.
        /// </summary>
        public static string Km(double metres)
        {
            if (metres < 1000.0)
                return metres.ToString("0", CultureInfo.InvariantCulture) + " m";

            double km = metres / 1000.0;
            if (km < 10.0)   return km.ToString("0.00", CultureInfo.InvariantCulture) + " km";
            if (km < 1000.0) return km.ToString("0", CultureInfo.InvariantCulture) + " km";

            double mm = km / 1000.0;
            return mm.ToString("0.0", CultureInfo.InvariantCulture) + " Mm";
        }
    }
}
