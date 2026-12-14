// A GALAXY IS A LIST OF ADDRESSES, NOT A LIST OF PLANETS.
//
// 1000 bodies as data is about 100 KB. 1000 bodies as MyPlanet entities is
// 48 GB of heightmap and impossible. The catalogue is the whole universe; the
// streamer decides which few of them exist as entities right now.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public struct Body
    {
        public ulong  Seed;
        public int    System, Index;
        public double X, Y, Z;          // metres, world space
        public double Radius;           // metres
        public double Gravity;          // g at the surface, from Radius
        public double OrbitAu;
        public double Luminosity;       // of its star
        public int    StarClass;        // 0..5 = M K G F A B
        /// <summary>Body index of the planet this moon orbits, or -1 for a planet.</summary>
        public int    Parent;
        public bool   IsMoon;
        public string Name;
        /// <summary>
        /// The definition subtype of an AUTHORED world standing in this slot, or
        /// null for a procedural body. Everything downstream reads this: the
        /// streamer spawns from it instead of a synthesized definition, the
        /// heightmap claim stands down so the author's own maps are used, and the
        /// prebake does not waste a thread generating terrain nobody will read.
        /// </summary>
        public string Graft;
    }

    public struct Star
    {
        public int    Index;
        public double X, Y, Z;
        public int    Class;        // 0..5 = M K G F A B
        public double Luminosity;
    }

    public static class Catalogue
    {
        /// <summary>Where a note goes. The plugin points this at the game log; the tools print.</summary>
        public static Action<string> Note;
        static void MyLogLine(string m) { if (Note != null) Note(m); }

        /// <summary>
        /// Surface gravity for a body of this radius, fitted to Keen's OWN two
        /// anchors: EarthLike 60 km -> 1.00 g, Moon 9.5 km -> 0.25 g. Linear in
        /// radius gives the Moon 0.16 g and a small body almost nothing.
        ///
        /// IT LIVES HERE so there is exactly one of it. The definition used the
        /// 0.74 fit while the climate was handed a linear estimate, so a world's
        /// weather was computed for a gravity its own surface did not have.
        /// </summary>
        /// <summary>
        /// THE NAME A BODY'S GENERATOR DEFINITION GETS, as an int.
        ///
        /// "ProcSys3_" + this is the subtype the plugin synthesizes at spawn and
        /// the subtype the .sbc generator writes, and the two MUST agree
        /// character for character or a client looks up a definition the server
        /// never made. It lives in Core precisely so there is one of it: the
        /// plugin's Config.SeedKey now calls this, and tools/Sbc.cs calls this,
        /// rather than each keeping a copy of a one-line rule that would be very
        /// easy to change in one place only.
        /// </summary>
        public static int SeedKey(ulong s) { return (int)(s & 0x7FFFFFFF); }

        public static double GravityFor(double radiusMetres)
        {
            return Math.Max(0.05, Math.Min(1.45, Math.Pow(radiusMetres / 60000.0, 0.74)));
        }

        /// <summary>Smallest body we will generate.</summary>
        public static double MinRadius = 3500;    // 7 km across

        // Spectral colours, normalised so the brightest channel is 1.
        public static readonly double[][] StarRgb = {
            new double[]{1.00,0.62,0.44},   // M  red dwarf
            new double[]{1.00,0.78,0.56},   // K  orange
            new double[]{1.00,0.95,0.85},   // G  sun-like
            new double[]{0.97,0.98,1.00},   // F  white
            new double[]{0.84,0.88,1.00},   // A  blue-white
            new double[]{0.70,0.79,1.00}    // B  blue
        };

        // Real stellar abundance, not a flat roll. M dwarfs dominate heavily;
        // the earlier 42/18/20/11/7/2 split was far too generous to bright stars.
        static readonly double[] StarCum = { 0.760, 0.880, 0.956, 0.986, 0.9986, 1.0 };
        static readonly double[] StarLum = { 0.04,  0.35,  1.0,   2.6,   20.0,   150.0 };
        public static readonly string[] StarName = { "M", "K", "G", "F", "A", "B" };

        // ------------------------------------------------------------------
        //  HOW BIG A ROCKY WORLD IS, in the shape the sky actually has
        // ------------------------------------------------------------------
        //
        // Kepler's small-planet census has a definite shape: occurrence rises
        // from ~0.6 Earth radii, peaks around 1.2-1.4, and falls through the
        // RADIUS VALLEY at 1.7-1.9 -- the gap between super-Earths that kept a
        // rocky surface and sub-Neptunes that kept an atmosphere. The bins below
        // reproduce that shape and nothing else: the absolute occurrence rates
        // are NOT used, because this galaxy is not sampling the real one, and
        // the sub-Neptune half of the distribution is dropped entirely because
        // Space Engineers has no gas worlds to build them out of.
        //
        // AND THEN IT IS COMPRESSED, ON PURPOSE. One Earth radius is 6,371 km.
        // The game's own EarthLike is 60 km. Nothing here pretends otherwise: a
        // draw in Earth radii is mapped through a fractional power so the whole
        // 0.6-2.3 range lands between roughly 25 and 57 km of radius -- big, as
        // asked, but not so big the clipmap spends the session catching up. The
        // ORDERING and the RELATIVE frequencies survive the compression; the
        // absolute scale does not, and cannot.
        static readonly double[] RockCum = { 0.10, 0.32, 0.60, 0.80, 0.90, 0.965, 1.00 };
        static readonly double[] RockRad = { 0.60, 0.90, 1.20, 1.50, 1.75, 2.00,  2.30 };

        /// <summary>
        /// THE BIGGEST PLANET, as a RADIUS in metres -- AND THE ENGINE SETS THIS,
        /// NOT TASTE.
        ///
        /// Space Engineers packs a voxel clipmap cell into a 64-bit id, and the
        /// LOD field in that id is FOUR BITS:
        ///
        ///     MyCellCoord.BITS_LOD = 4,  MASK_LOD = 15
        ///     MyVoxelConstants.GEOMETRY_CELL_SIZE_IN_VOXELS_BITS = 3
        ///
        /// A storage of 2^N voxels needs lods 0..N-3, so N may not exceed 18.
        /// MyPlanetStorageProvider.Init sizes the storage with
        ///
        ///     FindBestOctreeSize(2 * radius * (1 + HillParams.Max))
        ///
        /// which rounds up to the next power of two. With our hill ceiling of
        /// 0.12 that gives
        ///
        ///     2 * R * 1.12 <= 262,144   ->   R <= 117 km
        ///
        /// and one metre past it the storage doubles to 2^19, the top lod
        /// becomes 16, and 16 masked into four bits is ZERO. The clipmap would
        /// then be asking for the wrong cells at the wrong detail, quietly.
        ///
        /// 117 km of radius is 234 km across -- still nearly twice Keen's
        /// largest, which is 120 km across. Bigger than this is not a matter of
        /// patience or memory; it needs a different game.
        ///
        /// The config line `sizes &lt;maxPlanetKm&gt; [maxMoonKm]` overrides it, in
        /// RADIUS kilometres, for anyone who wants to find out first-hand.
        /// </summary>
        public static double MaxPlanetRadius = 117000;

        /// <summary>
        /// The largest radius the clipmap can index, for a given hill ceiling.
        /// Derived rather than remembered, so a change to HillParams cannot
        /// silently push the catalogue over the wall.
        /// </summary>
        public static double EngineMaxRadius(double hillMax)
        {
            return 262144.0 / (2.0 * (1.0 + hillMax));
        }

        /// <summary>Largest moon we will generate. Moons are small by census, not by fiat.</summary>
        public static double MaxMoonRadius = 14000;

        /// <summary>
        /// v3's NATIVE moon band, as a fraction of the parent's radius. These two values were
        /// hard-coded inline in `Build` as `0.04 + 0.23 * u * u`; they are named here so a frame
        /// can carry a different band without the number being in two places. The legacy value
        /// is reproduced exactly, so `FromStatics` behaviour is unchanged.
        ///
        /// Luna is 0.27 of Earth and is among the largest moons in the solar system relative to
        /// its parent, which is where the top of this band comes from. v2 chose differently
        /// (0.28..0.45) and v2's choice governs a v2-derived frame -- see `CatalogueFrame`.
        /// </summary>
        public static double MoonMinFraction = 0.04;
        /// <summary>High end of the native moon band. See <see cref="MoonMinFraction"/>.</summary>
        public static double MoonMaxFraction = 0.27;

        /// <summary>
        /// Moons per parent on the legacy statics path. One, because that is what the old
        /// slot-based rule effectively produced. See `CatalogueFrame.FromStatics`.
        /// </summary>
        public static int MaxMoonsPerPlanetNative = 1;

        /// <summary>
        /// THE FROST LINE, in units of sqrt(L) AU -- the same units the orbit ladder uses.
        ///
        /// Sol's snow line sits near 2.7 AU while its habitable zone sits near 1.0, and that
        /// one boundary is what splits the solar system's moons 3 against 453: Mercury, Venus,
        /// Earth and Mars are inside it, Jupiter, Saturn, Uranus and Neptune are beyond it.
        /// Keyed off luminosity rather than an orbit INDEX, so a dim star's frost line moves in
        /// and a bright one's moves out, which is the physical behaviour. v2 carries a
        /// `FrostLineIndex` for its own generator ladder; an index is not transferable to a
        /// ladder with a different number of rungs, so the distance is used here instead.
        /// </summary>
        public static double FrostLineAu = 2.7;

        /// <summary>
        /// How hard the census is stretched onto the playable band.
        ///
        /// At 0.60 the whole 0.45-2.3 Earth-radii range collapsed into a 2.7x
        /// spread, which made every planet roughly the same size -- fine when the
        /// ceiling was 56 km, useless at 250, where the point is that a giant
        /// looks like a giant beside a small rocky world. 1.41 turns the same
        /// census into a 10.9x spread. The ORDER and the relative frequencies are
        /// untouched; only the spacing between them changes.
        /// </summary>
        public static double SizeExponent = 1.41;

        /// <summary>
        /// HOW HARD THE DRAW LEANS TOWARD BIG WORLDS.
        ///
        /// 1.0 is the census: mostly small rocks, a few large ones, which is what
        /// a real population of planets looks like. Above 1.0 the same census is
        /// re-weighted toward its top end -- 2.0 roughly doubles how often a draw
        /// lands in the largest bins, 4.0 makes big worlds the common case.
        ///
        /// It bends the DRAW, not the census: the shape of the size ladder, the
        /// gravity fit and the engine ceiling are all untouched, so no setting
        /// here can produce a body the clipmap cannot index. That ceiling is
        /// about 117 km of radius and it is not a policy -- see MaxPlanetRadius.
        /// </summary>
        public static double SizeBias = 1.0;

        /// <summary>
        /// Sized FROM THE FRAME, not from statics. See CatalogueFrame: the sizing rules used to
        /// be mutable public statics, so one generator's config assignment reframed every body
        /// any other generator had made.
        /// </summary>
        static double RockRadius(CatalogueFrame f, double u)
        {
            // Re-weight the uniform draw before it meets the census. u^(1/bias)
            // is monotone and stays inside [0,1], so the ladder, the ordering and
            // the determinism are all preserved -- the same seed still gives the
            // same world, just drawn from a heavier top end.
            if (f.SizeBias > 0 && f.SizeBias != 1.0) u = Math.Pow(u, 1.0 / f.SizeBias);
            int i = 0;
            while (i < RockCum.Length - 1 && u > RockCum[i]) i++;
            // Interpolate inside the bin so the result is continuous rather than
            // seven discrete sizes, which would read as a menu.
            double lo = i == 0 ? 0.0 : RockCum[i - 1];
            double t = (u - lo) / Math.Max(1e-9, RockCum[i] - lo);
            double rLo = i == 0 ? 0.45 : RockRad[i - 1];
            double earths = rLo + (RockRad[i] - rLo) * t;
            double top = Math.Pow(RockRad[RockRad.Length - 1], f.SizeExponent);
            return f.MaxPlanetRadius * Math.Pow(earths, f.SizeExponent) / top;
        }

        // ------------------------------------------------------------------
        //  WHERE THE ORBITS GO, and why the old ladder froze everything
        // ------------------------------------------------------------------
        //
        // The first version computed an AU number from the orbit's METRES alone:
        //
        //     au = 0.25 + (r / innerOrbit - 1) * 0.55
        //
        // so every system, whatever its star, handed Climate the same four
        // numbers: 0.25, 0.39, 0.56, 0.77 AU. Three quarters of stars are M
        // dwarfs at 0.04 solar luminosities, and 0.04 / 0.25^2 is 0.64 Earths of
        // sunlight at the INNERMOST orbit, falling to 0.07 at the outermost. The
        // whole galaxy came out frozen -- 69% of bodies, measured, with no ocean
        // or temperate world anywhere in 32.
        //
        // The fix is the one piece of real physics that matters here: a star's
        // habitable zone scales as the SQUARE ROOT of its luminosity, because
        // equilibrium temperature goes as (L / d^2)^(1/4). Kopparapu's
        // conservative band is 0.95 to 1.37 sqrt(L) AU. So the ladder is built in
        // units of sqrt(L) and starts just inside it. A dim star gets a tight
        // system whose inner worlds are warm; a bright star gets a wide one. The
        // orbit INDEX now means the same thing everywhere, which is what makes a
        // galaxy legible.
        //
        // GEOMETRY IS NOT DISTANCE. The metres are taken from the RATIOS of that
        // ladder, not from the AU values, and then fitted into the space a system
        // is allowed. If real distances were used, an M dwarf's system would be
        // 80 km across and a B star's would swallow its neighbours. Ratios keep
        // every system the same physical size and the climate honest. Section 1
        // of the orbital-mechanics brief calls using real distances here the
        // single easiest way to get all of this wrong.
        public static double InnerHzFraction = 0.62;   // first orbit, in sqrt(L) AU

        /// <summary>Fraction of the gap to a neighbouring system a system may use.</summary>
        public static double SystemFootprint = 0.40;

        /// <summary>
        /// Clear space required between two bodies' SURFACES, in metres.
        ///
        /// Not a nicety. The ladder is squeezed to fit a system's allowance, so
        /// raising the body count or tightening the spacing puts more spheres in
        /// the same room -- and at 27 systems x 8 bodies at 1200 km spacing the
        /// survey found SIX PAIRS INTERSECTING, which in game is a planet inside
        /// a planet and two heightmaps fighting over the same voxels.
        ///
        /// The fix walks the body around its own orbit rather than moving it, so
        /// the orbit radius, the AU and therefore the whole climate are
        /// untouched by the collision test. Where it goes changes; what it is
        /// does not.
        /// </summary>
        public static double MinSurfaceGap = 30000;

        /// <summary>The inner orbit the rung packing was designed and surveyed at, metres.</summary>
        public const double DesignInnerOrbit = 400000;

        static int PickStar(double u)
        {
            for (int i = 0; i < StarCum.Length; i++) if (u <= StarCum[i]) return i;
            return 0;
        }

        /// <param name="spacing">metres between neighbouring systems</param>
        /// <summary>
        /// LEGACY ENTRY POINT. Snapshots the statics into a frame and calls the real Build, so
        /// every existing caller keeps the exact numbers it had and nothing changes until a
        /// caller deliberately passes its own frame. This is what makes "two seed generators" an
        /// addition rather than a migration.
        /// </summary>
        public static List<Body> Build(ulong galaxySeed, int systems, int bodiesPerSystem,
                                       double spacing, double innerOrbitMetres,
                                       double orbitStep, out List<Star> stars)
        {
            return Build(CatalogueFrame.FromStatics("statics", spacing), galaxySeed, systems,
                         bodiesPerSystem, spacing, innerOrbitMetres, orbitStep, out stars);
        }

        /// <param name="f">this generator's own framing rules; see CatalogueFrame</param>
        /// <param name="spacing">metres between neighbouring systems</param>
        public static List<Body> Build(CatalogueFrame f,
                                       ulong galaxySeed, int systems, int bodiesPerSystem,
                                       double spacing, double innerOrbitMetres,
                                       double orbitStep, out List<Star> stars,
                                       SystemShape[] shapes = null)
        {
            if (f == null) throw new ArgumentNullException("f",
                "a generator must state its frame; there is no global one any more");
            MyLogLine("catalogue: " + f.ToString());
            var list = new List<Body>(systems * bodiesPerSystem);
            stars = new List<Star>(systems);

            // Systems on a cube lattice so travel is predictable and no two
            // gravity wells can ever intersect.
            int side = (int)Math.Ceiling(Math.Pow(systems, 1.0 / 3.0));
            int made = 0;

            for (int sx = 0; sx < side && made < systems; sx++)
            for (int sy = 0; sy < side && made < systems; sy++)
            for (int sz = 0; sz < side && made < systems; sz++)
            {
                int si = made++;
                ulong sseed = SeedFactory.Derive(galaxySeed, "system", si);
                var sr = new DeterministicRandom(sseed);

                int cls = PickStar(sr.NextDouble());
                double lum = StarLum[cls] * (0.75 + sr.NextDouble() * 0.5);

                double ox = (sx - (side - 1) * 0.5) * spacing;
                double oy = (sy - (side - 1) * 0.5) * spacing;
                double oz = (sz - (side - 1) * 0.5) * spacing;

                // Jitter so the lattice does not read as a grid from orbit.
                ox += sr.NextDouble(-0.18, 0.18) * spacing;
                oy += sr.NextDouble(-0.18, 0.18) * spacing;
                oz += sr.NextDouble(-0.18, 0.18) * spacing;

                // HOPELESS GALAXIES: with shapes, every system is built at the origin and GalaxyShape places it
                // on the spiral afterwards (it must know every system's reach first). See GalaxyPlan.
                SystemShape shape = default(SystemShape);
                bool shaped = shapes != null && si < shapes.Length;
                if (shaped) { shape = shapes[si]; ox = 0; oy = 0; oz = 0; }

                var st = new Star();
                st.Index = si; st.X = ox; st.Y = oy; st.Z = oz;
                st.Class = cls; st.Luminosity = lum;
                stars.Add(st);

                int n = Math.Max(1, bodiesPerSystem);
                if (shaped) n = Math.Max(1, Math.Min(32, (int)Math.Round(bodiesPerSystem * shape.CountMul)));
                double ang0 = sr.NextDouble(0, Math.PI * 2);
                double ang = ang0;

                // The ladder, in AU, anchored to this star's habitable zone.
                double hz = Math.Sqrt(Math.Max(1e-4, lum));
                var au = new double[n];
                au[0] = f.InnerHzFraction * hz * sr.NextDouble(0.88, 1.14);
                for (int k = 1; k < n; k++) au[k] = au[k - 1] * orbitStep * sr.NextDouble(0.94, 1.08);

                // ---- and now the SAME ladder as metres, which is a different
                //      problem entirely.
                //
                // The first version multiplied the AU ratios by a fixed inner
                // orbit and then squeezed the result to fit the system's
                // allowance. That is geometrically hopeless once the density
                // goes up: eight bodies at step 1.40 span 10.5x, so fitting them
                // inside 800 km means the innermost orbit lands at 44 km and
                // planets 56 km across end up inside one another. The survey
                // found twenty intersecting pairs at 125 systems x 8.
                //
                // So the metres are PACKED instead of scaled: each orbit is the
                // last one plus both bodies' radii plus clear space, with the
                // gap growing gently outward. That is the "gap growth" form the
                // orbital-mechanics brief recommends over pure geometric
                // spacing, and it makes collisions impossible BY CONSTRUCTION
                // rather than by a retry loop -- the inner system stays tight,
                // the outer system spreads, and nothing can overlap however many
                // bodies are asked for.
                //
                // The AU ladder above is untouched by any of this. Where a body
                // sits in metres and how much sunlight it gets are now two
                // separate facts, which is the only way a galaxy can be both
                // physically sensible and small enough to fly across.
                var radii = new double[n];
                var rung = new double[n];

                // THE SPREAD (owner, 2026-09-21: "we need to spread planets out
                // further from stars and the solar systems need to be farther away
                // from eachother ... much further"; "spacing should always be the
                // same with or without real stars"). The whole ladder is scaled by
                // the inner orbit against the 400 km it was designed at, so every
                // gap grows in proportion and the packing that makes collisions
                // impossible keeps its shape. Scaling up only ever adds room. At
                // 400 km this is exactly 1.0 and the catalogue is bit-identical to
                // what it was (tools/Stars.cs holds that). The AU ladder -- and so
                // every climate -- does not read it.
                double spread = innerOrbitMetres / DesignInnerOrbit;

                // THE ONE THAT GETS THE BEST CHANCE OF BEING A GARDEN.
                //
                // The ladder already puts an orbit near 1.0 sqrt(L) AU -- the
                // middle of the habitable zone. Whether the body there can hold
                // an ocean is then down to its gravity, and the size draw is
                // free to hand that orbit a 5 km moon. So the HZ orbit is given
                // a planet rather than a moon, and its size is drawn from the
                // upper half of the rocky distribution.
                //
                // THIS IS A WEIGHT, NOT A RULE, and deliberately so: the
                // orbital-mechanics brief is explicit that a breathable world
                // outside the habitable zone is a perfectly good story and that
                // the band should be weighted rather than enforced. A big world
                // in the HZ can still come out arid if its water never arrived,
                // and a world elsewhere can still come out green.
                // Bodies already placed in THIS system, for the separation test.
                // ALLOCATED LATER, once the moon count is known -- these must hold planets
                // AND moons, and sizing them to `n` is what would turn an extra moon into an
                // index crash.
                double[] px = null, py = null, pz = null, pr = null; int placed = 0;

                int hzIndex = 0;
                double bestGap = double.MaxValue;
                for (int k = 0; k < n; k++)
                {
                    double gap = Math.Abs(au[k] / hz - 1.0);
                    if (gap < bestGap) { bestGap = gap; hzIndex = k; }
                }

                // *** EVERY ONE OF THE n SLOTS IS A PLANET. MOONS ARE EXTRA. ***
                //
                // This is the structural fix, and it is the whole reason the exterior could not
                // look like Sol. A moon used to occupy one of `bodiesPerSystem` slots --
                // `moonFlag[b] = pre.NextDouble() < 0.45` -- so a moon was a planet that did
                // not happen, and the TOTAL number of moons in a system could never exceed the
                // number of bodies asked for. Eight slots gave about four planets and four
                // moons, for ever, whatever the sizes or the star said.
                //
                // Sol does not work that way and neither does v2. Sol has 8 planets and 456
                // moons; v2's `AddMoons` (SystemGenerator.cs:1749) runs over the planets it has
                // already placed and HANGS moons off them, rolling one Bernoulli trial per slot
                // so the distribution tapers. That is the shape reproduced here, so the two
                // generators now agree about what a moon IS and differ only in abundance.
                //
                // Owner, 2026-10-05: "There are many more moons than there are planets."
                var pUm = new double[n];
                for (int b = 0; b < n; b++)
                {
                    var pre = new DeterministicRandom(SeedFactory.Derive(sseed, "body", b));
                    bool fav = (b == hzIndex);
                    pre.NextDouble();                       // the old moon coin, burnt to keep
                                                            // the favoured-world draw in the
                                                            // same place in the stream
                    double uu = pre.NextDouble();
                    if (fav) uu = 0.45 + uu * 0.55;
                    pUm[b] = uu;
                }

                for (int b = 0; b < n; b++)
                    radii[b] = Math.Max(f.MinRadius, RockRadius(f, pUm[b]));
                if (shaped) SystemShapes.ApplyArchitecture(shape.Architecture, radii, n, f.MinRadius, f.MaxPlanetRadius);

                // ---- HOW MANY MOONS DOES EACH PLANET HOLD ----
                //
                // Two inputs, because Sol says two things. Jupiter and Saturn are the biggest
                // and hold the most, so SIZE matters; but Venus is larger than Mars and holds
                // none while Mars holds two, so size is not enough. What separates the two
                // groups cleanly is the frost line: the four worlds inside it hold 3 moons
                // between them, the four beyond it hold 453.
                double frostAu = FrostLineAu * hz;
                var moonCount = new int[n];
                int totalMoons = 0;
                for (int b = 0; b < n; b++)
                {
                    if (f.MaxMoonsPerPlanet <= 0) continue;
                    if (radii[b] < f.MoonParentMinRadius) continue;   // v2's own parent gate

                    double span = f.MaxPlanetRadius - f.MoonParentMinRadius;
                    double t = span > 1.0 ? (radii[b] - f.MoonParentMinRadius) / span : 1.0;
                    if (t < 0.0) t = 0.0; else if (t > 1.0) t = 1.0;

                    // *** POSITION SETS THE LEVEL; SIZE ONLY MODULATES IT. ***
                    //
                    // The first version of this multiplied everything by `t`, the parent's size
                    // within the planet band, and it produced FEWER moons than the broken code
                    // it replaced -- 47 parents out of 512 held one. The measurement says why:
                    // with v2's planet range (60-120 km across) and `SizeExponent 1.41`, 421 of
                    // 512 exterior planets land in the bottom 5 km of the radius band. `t` is
                    // therefore ~0 for 82% of them, so a size-led rule gives almost everything
                    // no moons. THE EXTERIOR HAS NO GAS GIANTS -- the whole size range is 2x,
                    // where Sol's is more than 10x -- so the thing that drives Sol's moon
                    // census does not exist here to drive it.
                    //
                    // Sol says position is the stronger signal anyway: Venus is larger than
                    // Mars and holds no moons, while Mars holds two, and the clean split is the
                    // frost line (3 moons inside it, 453 beyond). Neptune, the SMALLEST giant,
                    // still holds 16. So the frost line sets the base rate and size shifts it
                    // within a factor of three, rather than gating it to zero.
                    bool outer = au[b] >= frostAu;
                    double baseChance = f.MoonAbundance * (outer ? 1.0 : f.MoonInnerFraction);
                    double chance = baseChance * (0.35 + 0.65 * t);
                    if (shaped) chance *= shape.MoonMul;          // v2's archetype moon multiplier
                    if (chance < 0.02) chance = 0.02; else if (chance > 0.95) chance = 0.95;

                    // A SEPARATE STREAM, derived from the parent. Reusing the body stream would
                    // make a planet's moon count depend on how many slots came before it, and a
                    // later change to `bodiesPerSystem` would then silently reshuffle every
                    // system's moons.
                    var mr = new DeterministicRandom(SeedFactory.Derive(sseed, "mooncount", b));
                    int c = 0;
                    for (int slot = 0; slot < f.MaxMoonsPerPlanet; slot++)
                        if (mr.NextDouble() < chance) c++;
                    moonCount[b] = c;
                    totalMoons += c;
                }

                // ---- WIDEN EVERY PER-BODY ARRAY TO HOLD THE MOONS ----
                //
                // Planets keep indices 0..n-1 so nothing downstream that reasons about a rung
                // has to change. Moons take n..total-1 and carry their parent's slot.
                int total = n + totalMoons;
                var moonFlag = new bool[total];
                var parentOf = new int[total];
                var uOf      = new double[total];
                {
                    var r2 = new double[total]; Array.Copy(radii, r2, n); radii = r2;
                    var a2 = new double[total]; Array.Copy(au,    a2, n); au    = a2;
                    var g2 = new double[total]; Array.Copy(rung,  g2, n); rung  = g2;
                }
                for (int b = 0; b < n; b++) { moonFlag[b] = false; parentOf[b] = -1; uOf[b] = pUm[b]; }

                px = new double[total]; py = new double[total];
                pz = new double[total]; pr = new double[total];
                int dropped = 0;

                int next = n;
                for (int b = 0; b < n; b++)
                {
                    for (int m = 0; m < moonCount[b]; m++)
                    {
                        var mr = new DeterministicRandom(
                            SeedFactory.Derive(sseed, "moon", b * 64 + m));
                        moonFlag[next] = true;
                        parentOf[next] = b;
                        uOf[next]      = mr.NextDouble();
                        au[next]       = au[b];             // a moon is where its planet is
                        next++;
                    }
                }

                for (int b = 0; b < total; b++)
                {
                    if (!moonFlag[b]) continue;
                    double pr0 = radii[parentOf[b]];

                    // A MOON IS SMALL BECAUSE MOONS ARE SMALL, and small RELATIVE
                    // TO WHAT IT ORBITS. Luna is 0.27 Earth radii and is one of the
                    // largest in the solar system for its parent; most are a few
                    // per cent. Drawn against the parent rather than against a flat
                    // ceiling, so a 12 km rock can no longer be handed a moon the
                    // same size as itself -- which is what an independent draw did,
                    // and it read as a binary planet rather than a moon.
                    // THE BAND COMES FROM THE FRAME, NOT FROM THIS LINE. It used to be a
                    // hard-coded `0.04 + 0.23 * u * u`, which is v3's own census and is still
                    // what a statics-built frame gets. v2 states its own band in config
                    // (MoonMinSizeRatio 0.28, MoonMaxSizeRatio 0.45, applied to the parent's
                    // DIAMETER at SystemGenerator.cs:1809 -- scale-free, so the same figures
                    // govern the radius), and a v2-derived frame must use v2's, or the interior
                    // and the exterior disagree about what a moon looks like. The two bands do
                    // not even overlap: 4..27% against 28..45%.
                    //
                    // The u-squared curve is kept rather than v2's uniform draw, because it is
                    // what makes `FromStatics` bit-identical to the old inline expression. That
                    // is MEASURED, not assumed: `0.27 - 0.04` is the same double as the literal
                    // `0.23` (same 64 bits), so across 10,001 values of u the largest divergence
                    // at v3's 117 km ceiling is exactly 0 m. The curve biases within the band; it
                    // does not change the band.
                    double span = f.MoonMaxFraction - f.MoonMinFraction;
                    double frac = f.MoonMinFraction + span * uOf[b] * uOf[b];
                    double r0 = pr0 * frac;
                    if (r0 > f.MaxMoonRadius) r0 = f.MaxMoonRadius;

                    // *** `MinMoonRadius`, NOT `MinRadius`. ***
                    //
                    // This comparison, and the demotion test under it, are the whole reason the
                    // 64-system exterior contained 512 planets and ZERO moons. `MinRadius` on a
                    // v2-derived frame is half of v2's MinPlanetSizeKm -- 30,000 m -- so the
                    // guard asked `pr0 * 0.34 < 30000`, i.e. `pr0 < 88,235`, while the largest
                    // planet a v2 frame can make is 60,000. Every body failed it, so every moon
                    // in the galaxy was turned into a planet. The smallest PLANET and the
                    // smallest MOON are different quantities and v2 supplies both.
                    if (r0 < f.MinMoonRadius)
                    {
                        // If the smallest moon we will generate would still be a third of its
                        // parent, this was never a moon.
                        //
                        // IT CANNOT BE PROMOTED TO A PLANET ANY MORE. It used to be handed a
                        // rung of its own, which was only available because it had occupied a
                        // planet slot from the start. A moon is now an EXTRA body with no rung
                        // and no orbit of its own, so promoting it would put a planet at its
                        // parent's distance with no clear space reserved for it. It is dropped
                        // instead, and counted, so a frame that drops many is visible rather
                        // than quietly thin.
                        if (pr0 * 0.34 < f.MinMoonRadius)
                        {
                            moonFlag[b] = false; parentOf[b] = -1;
                            radii[b] = 0.0;
                            dropped++;
                            continue;
                        }
                        r0 = f.MinMoonRadius;
                    }
                    radii[b] = r0;
                }

                // Then the rungs, packed so no two bodies can ever touch.
                double gapGrow = 1.0;
                rung[0] = innerOrbitMetres;
                for (int b = 1; b < n; b++)
                {
                    double need = radii[b - 1] + radii[b] + f.MinSurfaceGap;
                    gapGrow *= 1.16;                        // the gentle growth form
                    rung[b] = rung[b - 1] + need * gapGrow * spread * (shaped ? shape.GapMul : 1.0);
                }
                double capM = spacing * f.SystemFootprint;
                if (rung[n - 1] > capM && si == 0)
                    MyLogLine("system spans " + (rung[n - 1] / 1000).ToString("0")
                            + " km, which is past the " + (capM / 1000).ToString("0")
                            + " km a " + (spacing / 1000).ToString("0")
                            + " km spacing allows -- raise the spacing or drop a body");

                // MOONS GO ROUND PLANETS, WHICH IS WHY THIS IS TWO PASSES.
                //
                // "Moon" used to mean nothing but a smaller radius and an m in
                // the name: the body still got its own rung on the star ladder
                // and its own orbit angle, so a system read as six independent
                // dwarf planets and a 7 km moon could sit a million kilometres
                // from anything. Pass 0 places the planets on their rungs; pass
                // 1 hangs each moon off the planet whose rung it is nearest.
                //
                // Two consequences worth stating. A moon now takes its PARENT'S
                // orbital distance, so it gets the parent's insolation and
                // therefore the parent's climate -- which is what being in the
                // same place as something means. And a moon no longer consumes a
                // rung, so the planets are spaced more generously than before;
                // the ladder is still computed from every body's radius, which
                // only ever errs toward more room.
                var slotOf = new int[total];
                for (int k = 0; k < total; k++) slotOf[k] = -1;

                // LOCAL BODY INDEX -> ITS POSITION IN THE GALAXY-WIDE LIST.
                //
                // parentOf holds a SYSTEM-LOCAL index, 0..n-1, because that is
                // what the placement works in. Body.Parent is read by everything
                // else as an index into the catalogue, which is every system's
                // bodies end to end. Storing the local one put S1's moon in orbit
                // around S0's planet as far as any consumer was concerned -- and
                // it looked correct in system 0, where the two happen to be the
                // same number, which is exactly why it survived a read-through.
                //
                // It cannot be si*n + b either: the two passes append planets
                // first and moons second, so a body's position in the list is not
                // its local index. Recorded as each body is added instead, and
                // pass 0 always fills a parent's entry before pass 1 reads it.
                var globalOf = new int[total];
                for (int k = 0; k < total; k++) globalOf[k] = -1;

                for (int pass = 0; pass < 2; pass++)
                for (int b = 0; b < total; b++)
                {
                    if (moonFlag[b] != (pass == 1)) continue;
                    if (b >= n && !moonFlag[b]) continue;   // a dropped moon is no body at all
                    ulong bseed = SeedFactory.Derive(sseed, "body", b);
                    var br = new DeterministicRandom(bseed);
                    bool favoured = (b == hzIndex);

                    // Small moons are BACK. Hopeless Caverns 1.6.3 scales every
                    // metre value by body radius, so a 3.5 km moon gets 3.5 km
                    // caves instead of 60 km ones. The earlier 14 km floor was me
                    // constraining the wrong plugin: a through-cave on a moon is
                    // intended, it just has to be moon-sized.
                    // MOONS ARE SMALL BECAUSE MOONS ARE SMALL. Luna is 0.27
                    // Earth radii and is one of the largest in the solar system
                    // relative to its parent; most are a few per cent. The square
                    // biases the draw hard toward the floor, so a moon reads as a
                    // moon and not as a planet that happens to be nearby.
                    // Drawn identically above, from the same stream, so the two
                    // passes cannot disagree.
                    bool moon = moonFlag[b];
                    double u = br.NextDouble();
                    if (favoured) u = 0.45 + u * 0.55;
                    double radius = radii[b];

                    double r = rung[b];

                    // WHICH PLANET THIS MOON BELONGS TO: the one whose rung is
                    // closest to the rung this moon would have had. That keeps
                    // the assignment deterministic and keeps a moon drawn for
                    // the outer system out in the outer system.
                    int parent = moon ? parentOf[b] : -1;
                    if (parent >= 0 && slotOf[parent] < 0) parent = -1;   // should not happen: planets go first

                    double cx = ox, cy = oy, cz = oz;
                    if (parent >= 0)
                    {
                        int sp = slotOf[parent];
                        cx = px[sp]; cy = py[sp]; cz = pz[sp];
                        // Far enough out to clear the parent with the same
                        // margin every other pair gets, and then two to five
                        // parent-radii beyond it so it reads as a moon rather
                        // than a docked asteroid.
                        double floorR = pr[sp] + radius + f.MinSurfaceGap;
                        double wantR  = pr[sp] * (2.5 + 2.5 * br.NextDouble());
                        r = Math.Max(floorR * 1.25, wantR);
                    }
                    // THE GOLDEN ANGLE, because a random walk round the circle
                    // clumps. Adding 1.6-2.9 radians each time left pairs a few
                    // degrees apart often enough that four pairs of PLANETS were
                    // intersecting at 27 systems x 8 bodies. 2.39996 rad is the
                    // angle that never repeats and never clumps -- the same
                    // reason a sunflower uses it -- so eight bodies on one
                    // squeezed ladder come out as evenly spread as they can be
                    // before the separation test is even asked.
                    ang = ang0 + b * 2.39996322973 + br.NextDouble(-0.13, 0.13);
                    double tilt = br.NextDouble(-0.12, 0.12) * (shaped ? shape.InclMul : 1.0);

                    // WALK IT ROUND UNTIL IT IS CLEAR. The orbit radius never
                    // changes, so neither does the climate -- only where on the
                    // circle the body sits, and how far out of the plane.
                    double bx = 0, by = 0, bz = 0;
                    bool clear = false;
                    for (int attempt = 0; attempt < 160 && !clear; attempt++)
                    {
                        bx = cx + Math.Cos(ang) * r;
                        by = cy + tilt * r;
                        bz = cz + Math.Sin(ang) * r;
                        clear = true;
                        for (int k = 0; k < placed; k++)
                        {
                            double dx = bx - px[k], dy = by - py[k], dz = bz - pz[k];
                            double gap = Math.Sqrt(dx * dx + dy * dy + dz * dz) - radius - pr[k];
                            if (gap < f.MinSurfaceGap) { clear = false; break; }
                        }
                        if (!clear)
                        {
                            ang += 0.11;                                   // round the orbit
                            if ((attempt & 31) == 31) tilt += tilt >= 0 ? 0.05 : -0.05;
                        }
                    }
                    if (!clear)
                        MyLogLine("could not clear " + f.MinSurfaceGap / 1000 + " km around S" + si
                                + " body " + b + " -- the system is too crowded for "
                                + total + " bodies (" + n + " planets + " + (total - n)
                                + " moons) at this spacing");

                    px[placed] = bx; py[placed] = by; pz[placed] = bz; pr[placed] = radius;
                    slotOf[b] = placed; placed++;

                    var body = new Body();
                    body.Seed = bseed;
                    body.System = si; body.Index = b;
                    body.X = bx;
                    body.Y = by;
                    body.Z = bz;
                    body.Radius = radius;
                    body.Gravity = GravityFor(radius);
                    // A moon is where its planet is, so it gets the planet's
                    // distance from the star and therefore the planet's climate.
                    body.OrbitAu = parent >= 0 ? au[parent] : au[b];
                    body.Parent  = parent >= 0 ? globalOf[parent] : -1;
                    body.Luminosity = lum;
                    body.StarClass = cls;
                    body.IsMoon = moon;
                    body.Name = "S" + si + "-" + (moon ? "m" : "p") + b;
                    globalOf[b] = list.Count;
                    list.Add(body);
                }

                if (si == 0)
                    MyLogLine("system 0: " + n + " planets, " + (total - n - dropped)
                            + " moons" + (dropped > 0 ? " (" + dropped + " dropped as too "
                            + "large a fraction of their parent)" : "")
                            + ", frost line " + frostAu.ToString("0.##") + " AU");
            }
            return list;
        }
    }
}
