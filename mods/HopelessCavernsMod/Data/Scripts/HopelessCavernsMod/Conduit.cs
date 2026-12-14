using System;
using System.Collections.Generic;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** THE CONDUIT NETWORK: WHERE PASSAGES ACTUALLY GO. ***
    ///
    /// This replaces `Branchwork`'s lattice -- a node per coarse cell, jittered by noise, linked
    /// to a parent in the next cell up -- as the thing that decides passage POSITION. Noise can
    /// make a tree; it cannot make a tree that starts at a sink, ends at a spring, stays inside
    /// soluble rock, follows a bedding parting, and bends at a joint angle. Every one of those is
    /// why a cave map looks like a cave map.
    ///
    /// *** WHY THIS IS NOT A* OVER A SAMPLED GRAPH. ***
    ///
    /// Paris et al. 2021 route conduits with A* over 30k Poisson samples at 40 neighbours each,
    /// and validate against 34 real caves. That is the right method when all you have is a
    /// terrain. We have more: `RiverFlow` plus `Landscape` already give an ERODED drainage network
    /// whose statistics are measured correct -- beta 0.441 against a real 0.40-0.46, Hack h 0.592
    /// against 0.52-0.60, and beta + h = 1.033 against the identity 1. A karst conduit IS that
    /// network, underground: *"Sinkhole-recharged caves are branching, with tributaries joining
    /// downstream as higher-order passages. Dendritic patterns resemble surface stream tributary
    /// systems."* Re-solving the routing with A* would throw away a network we have already proven
    /// and replace it with one we would have to prove again.
    ///
    /// Taking the drainage also gets two things free that A* has to be coaxed into:
    ///   - **tributaries JOIN and never cross.** Paris et al. note their own mazes come out with
    ///     *"slightly high average vertex degree"* because *"real networks rarely have high-degree
    ///     crossing points."* A flow tree cannot cross itself.
    ///   - it is O(n) and needs no heap, so it fits in a per-tick slice budget.
    ///
    /// *** WHAT IS ADDED ON TOP OF THE FLOW TREE. ***
    ///
    /// 1. **The vadose descent.** From the sink, water goes down, not along: *"flow is mostly
    ///    vertical in the vadose zone and mostly sub-horizontal along conduits in the phreatic
    ///    zone."* So each sink drops to the water table first, as a shaft.
    /// 2. **The horizon.** Below that, the conduit runs on an INCEPTION HORIZON -- a bedding
    ///    parting inside a soluble formation, from `Lithology.TryHorizon`. This is what makes a
    ///    cave a stacked level instead of a 3-D tangle, and it is why passages are level for a
    ///    REASON rather than because `BranchHorizons` says so.
    /// 3. **Joint control.** Each leg's direction is snapped to a joint-plane intersection by
    ///    `FractureSet.SnapToJoints`, so the plan view is a run of straight legs meeting at the
    ///    measured dihedral angle (90 deg orthogonal, 45 deg conjugate) instead of a wiggle.
    /// 4. **Size from discharge.** Palmer: enlargement rate is proportional to **Q/L**, and
    ///    turbulent head loss scales as **D^-5** and **Q^2**. For a conduit at capacity under a
    ///    fixed gradient, `Q^2 ~ D^5`, so **D ~ Q^(2/5)** -- the exponent is derived from Palmer's
    ///    own scaling, not chosen. Only the scale is ours, and it is set by the gauge the owner
    ///    needs: a passage a small ship can fly through.
    /// 5. **Cross-section by zone.** Above the table a vadose canyon -- taller than wide, because
    ///    a free-surface stream incises downward. Below it a phreatic tube -- circular, because a
    ///    full pipe dissolves on all sides. Palmer's distinction, and the reason a keyhole exists
    ///    at all is a table that fell between the two.
    /// </summary>
    public sealed class Conduit
    {
        /// <summary>
        /// Palmer: head loss ~ D^-5 and ~ Q^2, so at capacity Q^2 ~ D^5 and D ~ Q^(2/5).
        /// DERIVED. Do not replace this with a fitted exponent.
        /// </summary>
        public const float DischargeRadiusExponent = 0.4f;

        /// <summary>
        /// Radius, metres, at the reference discharge. Real conduits are 0.5-4.0 m (Paris et al.),
        /// and the owner's requirement is explicit: *"We will have to exagerate size in some
        /// places for small ships to fly through."* The gauge is SE's own block sizes -- 2.5 m on
        /// foot, 6 m for a 5x5 small grid, 10 m for 9x9, 16 m for a 5x5 large grid, 26 m halls --
        /// and the plugin's approved look measured a median clearance of 8.2-10.3 m. So the median
        /// conduit radius is set to put clearance in that band, which is 4-5 m.
        /// </summary>
        /// *** EXAGGERATED FOR VEHICLES, ON PURPOSE. ***
        ///
        /// Owner, 2026-10-11: *"I want conduits style, but exagerated so i can drive and fly
        /// through it, but with the detail we had in branchwork"* -- and earlier, *"In my tune
        /// every thing is exaggerated."*
        ///
        /// MEASURED at 4.5: mean passage radius 1.7 m and 65% of segments under 1.5 m. The
        /// median TRUNK was fine; the distribution was not, because 91% of segments are blind
        /// LEADS carrying 5% of the parent discharge, and at Q^0.4 that is 0.30x the trunk
        /// radius. So the planet was 2,723 km of crawlway.
        ///
        /// 18 m puts the median trunk at ship scale and drags the leads up with it: 0.30 x 18
        /// is about 5.4 m, which is a corridor you can drive. The vadose `HoverW` of 2.2 then
        /// makes a typical canyon roughly 18 m wide and 40 m tall -- flyable.
        ///
        /// This is a LOOK decision, not a physical one. Palmer's D ~ Q^(2/5) still sets the
        /// SHAPE of the distribution; this only sets where it sits.
        public static float RadiusAtRefM = 18f;

        /// <summary>The discharge `RadiusAtRefM` corresponds to, m^3/s. Set from the body's own median.</summary>
        public static double RefDischargeM3s = 1.0;

        /// <summary>Smallest passage the network will route, metres. Below this nobody can get
        /// in, so a smaller number is detail nobody sees.</summary>
        public static float MinPassageRadiusM = 3f;

        /// <summary>Largest, metres. A hall you can fly through.</summary>
        public static float MaxPassageRadiusM = 60f;

        /// <summary>Runoff for the discharge estimate, mm/yr. The weak link, and said so.</summary>
        public static double RunoffMmYr = 400.0;

        /// <summary>Vadose canyons are taller than wide. Phreatic tubes are round.</summary>
        public static float VadoseHeightOverWidth = 2.2f;

        /// <summary>
        /// How much wider the opening is than the shaft below it. A swallet is a funnel worked at
        /// from above by the stream that made the cave, so it is wider than what it feeds -- and
        /// that flare is what makes an entrance visible from the surface.
        /// </summary>
        public static float MouthFlare = 2.2f;

        /// <summary>
        /// *** METRES A MOUTH IS DRIVEN ABOVE THE LOCAL SURFACE, AT MINIMUM. ***
        ///
        /// MEASURED 2026-10-11, first run of the conduit carver on a new save: 198 of 1,088
        /// mouths (18%) never reached the surface, worst 64 m short, and the owner walked to
        /// his first cave mouth and found a BUMP on the grass.
        ///
        /// The breach used to be `shaftRad` alone -- `RadiusFor(q) * 0.55` -- and the measured
        /// mean passage radius on his world is 1.7 m, so most mouths were being driven about a
        /// METRE above a surface that is sampled from a 64 m lattice. Real ground moves several
        /// metres inside one of those cells, so the margin sat inside the probe's own error bar
        /// and the shaft got hollowed out under a lid.
        ///
        /// Carving air is free -- the note at the breach says so -- so this costs nothing and
        /// is the whole difference between an opening and a dome.
        /// </summary>
        /// *** SIZED FROM THE MEASUREMENT, WHICH I HAD AND DID NOT USE. ***
        /// The probe said "198 BURIED, worst is 64 m short" and I set this to 6 m. Six metres
        /// cannot cover a 64 m miss; the number was on the screen and I sized the fix for the
        /// cause I preferred (lattice interpolation, a few metres) instead of for the data.
        ///
        /// 25 m, and the reason it is safe to be generous: extending the mouth ellipsoid
        /// UPWARD only removes rock where rock exists. Where the ground is lower than the
        /// probe thought, the extra length is in air and costs nothing -- the note at the
        /// breach says exactly that. Where the ground is HIGHER, the extra length is the
        /// difference between an opening and a dome. There is no symmetric risk here, which
        /// is why the margin should never have been tight.
        ///
        /// Branchwork's mouths never had this problem because they are not placed once from a
        /// sample: the field's `Mouths` term is evaluated per voxel at carve time against the
        /// live surface grid, so it cannot miss the ground. A routed mouth is placed once, so
        /// it has to carry enough margin to absorb whatever the sample got wrong.
        public static float MouthBreachM = 25f;

        /// <summary>Open entrances from mouth country, not only from hydrology. Required on any
        /// planet without a real river system -- which is every base-game planet.</summary>
        public static bool MouthCountryEntrances = true;

        /// <summary>How close to the surface a passage must run before mouth country will open
        /// it. Branchwork opened wherever the field reached the ground; a routed passage needs a
        /// reach because it is a line, not a field.</summary>
        public static float MouthCountryReachM = 120f;

        /// <summary>Minimum spacing between country mouths, so one chamber is not riddled.</summary>
        public static float MouthCountrySpacingM = 250f;

        /// <summary>Entrances opened by mouth country rather than by a sink or overflow.</summary>
        public int CountryMouths;

        /// <summary>
        /// The shortest throat an entrance may have, metres below the surface.
        ///
        /// A mouth is NOT a by-product of having room for a vadose shaft. The shaft was gated on
        /// `top - bottom > 4f`, and at 270 of 742 sinks the water table sits within a few metres
        /// of the ground, so those caves got no shaft and therefore no entrance whatsoever --
        /// 472 mouths for 742 routed sinks. The throat is now unconditional and this is its
        /// floor. Where the table is that high the throat ends under water, which is correct:
        /// that is a cenote, and Fathom already fills it through the shared table.
        /// </summary>
        public static float MinThroatM = 12f;

        /// <summary>
        /// How far a dry spring's throat may reach to rejoin the passage it once drained.
        ///
        /// A dry overflow spring is the cave's OTHER entrance and `/caverns find` advertises it
        /// in the same breath as the sinks ("from N sinks + M dry springs"), but it had no hole
        /// at all -- walk to one and the hillside was solid, every time, by construction.
        /// My first attempt put the test inside `RouteOne`, which can never fire it:
        /// `KarstNetwork` clears `Overflow` the moment a real feeder resurges at a spring, so an
        /// overflow spring is by definition one that NO sink points at. It needs its own pass,
        /// which is below. 522 mouths for 522 sinks was the measurement that showed the branch
        /// was dead rather than merely rare.
        ///
        /// Capped so the throat reads as a daylight hole rather than a mine adit; an overflow
        /// outlet further than this from any passage is counted, not invented.
        /// </summary>
        public static float OverflowReachM = 140f;

        /// <summary>
        /// How far from a dry spring's grid cell to look for the passage it once drained.
        ///
        /// One flow cell at GridW 512 on a 60 km body is ~740 m across, so the hydrology can
        /// only say WHICH CELL an abandoned outlet is in -- not where in it. Searching 140 m
        /// around the cell's own direction found a passage for 16 of 213 springs; the other 197
        /// were real outlets whose conduit simply lay elsewhere in the same cell.
        /// </summary>
        public static float OverflowSearchM = 1600f;

        /// <summary>
        /// Deepest a dry spring's throat may be. Beyond this it is not a daylight hole, it is a
        /// mine shaft, and the outlet is counted as unreached rather than invented.
        /// </summary>
        public static float OverflowThroatMaxM = 60f;

        /// <summary>Fine surface probes spent per dry spring. The coarse flow grid ranks first.</summary>
        public static int OverflowFineProbes = 5;

        /// <summary>Metres of conduit per leg. Shorter gives finer joint control and more legs.</summary>
        public static float LegM = 120f;

        /// <summary>
        /// *** THERE IS NO COVER CONSTANT, AND THERE WAS ONE FOR AN HOUR. ***
        /// A `MinCoverM = 8f` was added here after 63% of segments measured above the true
        /// surface. That was a scalar patch over a field error: the table was computed from a
        /// 740 m cell average and then used to place metre-scale geometry. `WaterTable` now
        /// evaluates as a SUBDUED REPLICA of the caller's own ground, so it sits below that
        /// ground by construction and there is nothing left to clamp. Owner: *"stop paying so
        /// much attention to constants when the terrain we are working with is the oposite of a
        /// constant."*
        /// </summary>
        public static float UnusedCoverConstantRemoved = 0f;

        /// <summary>
        /// *** TRIBUTARIES, AND WHY THE FIRST VERSION HAD NONE. ***
        ///
        /// Routing only from SINKS gave 742 systems averaging **2.1 km** of passage with an
        /// average branch length of **2161 m**, against Mystery Cave's 21 km and Paris et al.'s
        /// measured 8-331 m. Both numbers are the same fault: a sink exists once per ~4.7 km2 of
        /// karst, so a route ran 2 km before meeting another and the network had almost no
        /// junctions.
        ///
        /// A real conduit does not only take point recharge from cave-sized swallets. Palmer's
        /// 3.5 km2 is the smallest catchment that makes an ENTERABLE CAVE SYSTEM -- it is not the
        /// smallest catchment that makes a conduit. Every minor stream above the channel-source
        /// threshold sinks too and joins as a tributary, and that is what produces the Hortonian
        /// cascade a branchwork is made of.
        ///
        /// The threshold is `RiverFlow.ChannelSourceAreaM2` -- Montgomery and Dietrich's MEASURED
        /// source area for where a channel begins, already in the codebase and already sourced.
        /// Nothing new is invented here; a number we already had is used for the question it
        /// actually answers.
        /// </summary>
        public static int TributaryDepth = 3;

        /// <summary>
        /// *** BLIND LEADS, AND WHY THEIR NUMBER IS NOT A NUMBER. ***
        ///
        /// With sinks and tributaries alone, average branch length measured **970 m** against
        /// Paris et al.'s 8-331 m across 34 real caves, and passage per system 8.7 km against
        /// Mystery Cave's 21 km. Both say the same thing: too few junctions. A real cave is a
        /// trunk hung with innumerable short side passages, alcoves and blind leads -- a joint
        /// that dissolved a few metres and stopped. Paris et al. add exactly this and say so:
        /// *"new points are scattered ... either as interior nodes (which produce mazes) or dead
        /// ends (which produce branchworks)"*, with the count user-set.
        ///
        /// Ours is NOT user-set, because a lead is a dissolved joint and we know where the joints
        /// are. `FractureSet.SpacingM` gives the real median spacing from bed thickness (Ji's
        /// `s = a t/(b+t)`), so a passage crosses a joint every `s` metres and the only question
        /// is what fraction of those crossings opened enough to enter. THAT is the one scale, and
        /// it is solved against the branch-length target rather than chosen.
        /// </summary>
        /// SOLVED 2026-10-08 against Paris et al.'s 8-331 m, at Damping 0.90:
        ///   0.00 -> branch avg 970 m   11,666 segments   *** out of range ***
        ///   0.03 -> **111 m**          72,780
        ///   0.06 -> 65 m              133,991
        ///   0.12 -> 41 m              256,523
        ///   0.25 -> 28 m              521,275
        /// Everything from 0.03 up satisfies the target; 0.03 is taken as the smallest that does,
        /// which also keeps the per-planet segment count lowest for the per-voxel query. So about
        /// one joint crossing in 33 opened enough to enter.
        public static float LeadFractionOfJoints = 0.03f;

        /// <summary>A lead is a tight thing: this fraction of its parent's radius.</summary>
        public static float LeadRadiusFraction = 0.45f;

        /// <summary>A lead's length in joint spacings. Short, because it stopped.</summary>
        public static float LeadLengthInSpacings = 9f;

        /// <summary>
        /// *** CAVE LIGHT, AND WHY IT IS NOT AN EXPONENTIAL. ***
        ///
        /// Light at a cave mouth is outdoor daylight: bright overcast is of order 1,000-10,000 lux
        /// and a mouth sees sky, so 10,000 is taken as the entrance value.
        ///
        /// Down a passage the dominant term is GEOMETRIC, not absorptive: the mouth subtends a
        /// solid angle that shrinks as the square of distance, so `lux ~ lux0 * (r/(r+d))^2`.
        /// An exponential wall-bounce term was tried and is too aggressive -- with limestone
        /// albedo near 0.4 it puts a large passage at 400 m down to 1.7e-4 lux, while the measured
        /// case (IJS 47(1): a 1.2 km Mexican cave) has **roughly a third of the cave above 0.01
        /// lux**, i.e. light to about 400 m. The inverse-square term alone gives ~13 lux there for
        /// a 15 m passage, which is inside the survey's moss band -- so geometry, not absorption,
        /// is what the measurement supports.
        ///
        /// What actually kills the light is LINE OF SIGHT, and this network has it for free:
        /// every leg is snapped to a joint, so a conduit turns through the measured dihedral angle
        /// (90 deg orthogonal, 45 deg conjugate), and each turn cuts what gets past. That is why
        /// a cave goes dark in tens of metres when it bends and stays twilit for hundreds when it
        /// runs straight.
        ///
        /// Zones come from the BCRA cave-life survey: flowering plants stop near 24 lux, mosses
        /// peak near 10, liverworts run 10 down to 5, and the deep zone's algae grow only on
        /// surfaces facing the entrance.
        /// </summary>
        public static float EntranceLux = 10000f;

        /// <summary>Fraction of light surviving a right-angle bend.</summary>
        public static float BendSurvival = 0.35f;

        /// <summary>
        /// *** ABSORPTION LENGTH IN PASSAGE RADII -- SOLVED, NOT PICKED. ***
        ///
        /// Inverse-square alone is too generous in the far field: it keeps a passage nominally
        /// above 0.01 lux out to **4.4 km**, and measured, 50.7% of our passage length came out
        /// lit when the IJS outlier -- a cave actually TITLED "almost no dark zone" -- has only
        /// about a third above 0.01 lux. Real caves go truly black because light is absorbed in
        /// repeated diffuse reflection off the walls, not just spread.
        ///
        /// So the far field needs `exp(-d / (A * r))`, and `A` is solved against that same IJS
        /// anchor instead of chosen. Its cave reaches ~0.01 lux at about 400 m in a LARGE passage;
        /// taking r = 15 m:
        ///
        ///     geo^2 = (15/415)^2 = 1.307e-3
        ///     need  lux/lux0 = 0.01/10000 = 1e-6
        ///     exp term = 1e-6 / 1.307e-3 = 7.65e-4   ->   d/(A r) = 7.17
        ///     A = 400 / (7.17 * 15) = 3.7
        ///
        /// i.e. light falls by 1/e every ~3.7 passage radii -- a few bounces, which is what diffuse
        /// reflection off rock gives. An earlier attempt used a bounce every 2 r at albedo 0.4,
        /// which is A ~ 2.2, and that put the same large passage at 1.7e-4 lux at 400 m -- too
        /// dark for the anchor. That is why this is solved and not assumed.
        ///
        /// The consequence is the textbook zonation, and it falls out rather than being imposed:
        /// a 4 m passage is dark by about **110 m**, a 15 m one stays twilit to **400 m**. Big
        /// caves are light far in; ordinary ones are not.
        /// </summary>
        public static float AbsorptionRadii = 3.7f;

        /// <summary>Illuminance, lux, from path distance, local passage radius and bend loss.</summary>
        public static float LuxAt(float pathM, float radiusM, float atten)
        {
            if (pathM < 0f) pathM = 0f;
            float r = Math.Max(0.5f, radiusM);
            float geo = r / (r + pathM);
            float absorb = (float)Math.Exp(-pathM / (AbsorptionRadii * r));
            return EntranceLux * geo * geo * absorb * Math.Max(0f, atten);
        }

        /// <summary>What a cell already on the network knows: its flow, and its light.</summary>
        private struct Junction
        {
            public double Q;
            public float PathM;
            public float Atten;
        }

        public struct Seg
        {
            public Vector3 A, B;          // planet-relative, metres
            public float RadA, RadB;      // half-width, metres
            public float HoverW;          // height over width: 1 = tube, >1 = canyon
            public bool Phreatic;
            public float DischargeM3s;
            /// <summary>A blind lead off a trunk, not a through route. 84% of segments are these.</summary>
            public bool IsLead;

            /// <summary>
            /// The MOUTH: the one segment that breaches the surface. Carved FIRST, because a cave
            /// you cannot get into is not a cave.
            /// </summary>
            public bool IsMouth;

            /// <summary>
            /// *** WHAT THE PAINT AND THE FLORA NEED, AND IT COMES FREE. ***
            ///
            /// The network is a TREE ROOTED AT ENTRANCES, so every segment already knows how far
            /// it is from daylight and which way daylight is. `CaveBiome` was asking
            /// `CaveWall.MouthCountry` -- a noise patch -- whether the crust was open above, and
            /// `CaveFlora.Pick` has taken a `toExit` argument since it was written and has never
            /// once been given a real value, so the deep-zone algae (which grow ONLY on surfaces
            /// facing the way out) could not be placed at all.
            /// </summary>
            public float PathFromEntranceM;
            /// <summary>The same at the B end, so light can fall off ALONG a segment. Without it
            /// the mouth -- one segment from above ground to 80 m down with path 0 -- was
            /// uniformly lit at EntranceLux and grew ferns at its foot.</summary>
            public float PathAtBM;   // distance back to daylight ALONG the conduit
            public float Atten;               // light lost at the bends on the way, 0..1
            public Vector3 ToExit;            // unit, back along the conduit toward daylight
        }

        private int _seed;
        private Vector3 _lastDir;
        private bool _joined;
        private Junction _joinedAt;
        private bool _asTributary;
        public readonly List<Seg> Segs = new List<Seg>();

        /// <summary>
        /// Length of each BRANCH, metres -- one route from a sink to wherever it merges or
        /// resurges. Paris et al.'s 34-cave dataset puts average branch length at 8-331 m, so
        /// this is an acceptance measurement and not a diagnostic.
        /// </summary>
        public readonly List<float> BranchLengths = new List<float>();
        public int Branchworks, Mazes, SinksRouted, LegsSnapped, DeadAtSinkCount, Tributaries, Leads, Mouths;
        public int OverflowMouths, OverflowUnreached;
        /// <summary>Horizon corrections that are now carved instead of teleported.</summary>
        public int ReseatsCarved;
        /// <summary>Why an outlet was refused, so the cap can be judged rather than guessed.</summary>
        public int OverflowNoCandidate, OverflowTooDeep;
        public readonly List<float> OverflowBestCover = new List<float>();

        /// <summary>
        /// Build the network. `heightToMetres` is the caller's unit for `RiverFlow.Height`; it is
        /// an argument because assuming it is what made every spring land on its own sink.
        /// </summary>
        public void Build(RiverFlow flow, KarstNetwork karst, Lithology lith, WaterTable table,
                          FractureSet frac, SurfaceProbe surf,
                          double meanSurfaceR, double heightToMetres, int seed)
        {
            _seed = seed;
            Segs.Clear(); BranchLengths.Clear();
            Branchworks = Mazes = SinksRouted = LegsSnapped = DeadAtSinkCount = Tributaries = Leads = Mouths = 0;
            OverflowMouths = OverflowUnreached = 0;
            CountryMouths = 0;
            ReseatsCarved = 0;
            OverflowNoCandidate = OverflowTooDeep = 0;
            OverflowBestCover.Clear();
            if (flow == null || karst == null || lith == null || table == null || frac == null
                || surf == null) return;

            // Reference discharge: the median over the sinks, so RadiusAtRefM lands on the median
            // conduit rather than on an arbitrary absolute figure.
            var qs = new List<double>();
            for (int i = 0; i < karst.Sinks.Count; i++)
                qs.Add(karst.Sinks[i].AreaM2 * (RunoffMmYr * 0.001) / 31557600.0);
            if (qs.Count > 0) { qs.Sort(); RefDischargeM3s = Math.Max(1e-9, qs[qs.Count / 2]); }

            // Cells already carrying a conduit, so tributaries MERGE instead of each drawing its
            // own parallel passage down the same valley. This is what makes it a branchwork.
            //
            // It also carries the LIGHT STATE at that cell, because a tributary is not an
            // entrance. MEASURED: treating every tributary inlet as a fresh entrance put **34.5%
            // of all passage length at or above 100 lux** and left only 14% wholly dark, when a
            // real cave is overwhelmingly dark -- even the IJS outlier titled "almost no dark
            // zone" has about two thirds below 0.01 lux. The reason is physical: a minor stream
            // sink is a choked fissure. Water gets in; light does not. So a tributary's light
            // arrives DOWN the trunk and UP into it, which makes it darker than what it joins.
            var onNetwork = new Dictionary<int, Junction>();

            for (int s = 0; s < karst.Sinks.Count; s++)
            {
                var sk = karst.Sinks[s];
                int spr = sk.Spring;
                if (spr < 0 || spr >= karst.Springs.Count) continue;
                double q = sk.AreaM2 * (RunoffMmYr * 0.001) / 31557600.0;

                RouteOne(flow, karst, lith, table, frac, surf, meanSurfaceR, heightToMetres,
                         sk, karst.Springs[spr], q, onNetwork);
                SinksRouted++;
            }

            // ---- TRIBUTARIES: the Hortonian cascade a branchwork is made of ----
            // Walk out from every cell already on the network, up its inflow neighbours, taking
            // any that carry a real channel (Montgomery and Dietrich's measured source area) and
            // sit on soluble rock. Each becomes a short tributary conduit that JOINS -- which is
            // what creates junctions, shortens branches, and raises passage per system.
            for (int level = 0; level < TributaryDepth; level++)
            {
                var frontier = new List<int>(onNetwork.Keys);
                for (int k = 0; k < frontier.Count; k++)
                {
                    int c = frontier[k];
                    int cy = c / flow.W, cx = c % flow.W;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = cy + dy; if (ny < 0 || ny >= flow.H) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int j = flow.At(cx + dx, ny);
                            if (flow.Down[j] != c) continue;              // does not drain here
                            if (onNetwork.ContainsKey(j)) continue;       // already carried
                            if (flow.AreaM2[j] < RiverFlow.ChannelSourceAreaM2) continue;

                            var dj = flow.DirOf(j % flow.W, j / flow.W);
                            var uj = new Vector3((float)dj.X, (float)dj.Y, (float)dj.Z);
                            float sR = surf.RadiusAt(ref uj);
                            if (!lith.IsSoluble(sR - 10f, ref uj)) continue;

                            double qj = flow.AreaM2[j] * (RunoffMmYr * 0.001) / 31557600.0;
                            var fake = new KarstNetwork.Sink();
                            fake.Dir = dj; fake.AreaM2 = flow.AreaM2[j]; fake.SurfaceR = sR;
                            fake.Cell = j; fake.Spring = -1;
                            _asTributary = true;
                            RouteOne(flow, karst, lith, table, frac, surf, meanSurfaceR, heightToMetres,
                                     fake, default(KarstNetwork.Spring), qj, onNetwork);
                            _asTributary = false;
                            Tributaries++;
                        }
                    }
                }
            }

            // ---- THE CAVE'S OTHER ENTRANCE: every dry overflow spring gets a daylight hole ----
            // Last, so it can aim at a finished trunk, and after the tributaries so it never
            // rejoins a passage that is about to be re-rooted.
            AddOverflowMouths(karst, surf, flow, meanSurfaceR, heightToMetres);

            // ---- AND THE ENTRANCES THAT DO NOT NEED A RIVER ----
            AddMouthCountryEntrances(surf);
        }

        /// <summary>
        /// *** BRANCHWORK'S ENTRANCE MODEL, APPLIED TO THE NETWORK. ***
        ///
        /// Owner, 2026-10-11: *"this planet has no sinks as it was not built with rivers"* --
        /// and before that, *"you know how to make this work because it was proven within
        /// branchwork and you keep fighting me by being lazy."*
        ///
        /// Both are the same fact. Every entrance the router makes comes from HYDROLOGY: a
        /// sink with a catchment, or a dry overflow spring. On a base-game planet there is no
        /// river system, so `RiverFlow` synthesises a flow grid over terrain that has none --
        /// which is why the same run reports 686 of 687 springs UNREACHED and 91% of segments
        /// as blind leads. The hydrology found almost nothing to connect, so there were 1,089
        /// entrances on a whole planet, a mean spacing of 6.4 km, and the owner walked a long
        /// way between holes.
        ///
        /// Branchwork never had this problem and never needed a river. `Mouths` is a FRACTION
        /// OF THE SURFACE -- his tune is 0.28 -- tested per point against a large-scale noise
        /// field by `MouthCountry`. Wherever a passage met the ground inside that 28%, the cave
        /// opened. That is the proven mechanism and it is used here verbatim, through
        /// `CaveSampler.MouthCountryAt`, so the two cannot drift apart.
        ///
        /// The breach reuses the sink shaft's own geometry -- flare, `MouthBreachM` above the
        /// ground, `IsMouth` set -- so an entrance made this way is the same object the rest of
        /// the mod already understands, including `/caverns find` and the light model.
        /// </summary>
        private void AddMouthCountryEntrances(SurfaceProbe surf)
        {
            if (surf == null || !MouthCountryEntrances) return;
            var c = Caverns.Params;
            if (c == null || c.Mouths <= 0f) return;

            int had = Segs.Count;
            var taken = new List<Vector3>();

            for (int i = 0; i < had; i++)
            {
                var sg = Segs[i];
                if (sg.IsMouth) continue;                    // already an entrance

                // The shallower end is the one worth opening.
                Vector3 p = sg.A.LengthSquared() >= sg.B.LengthSquared() ? sg.A : sg.B;
                float r = p.Length();
                if (r < 1f) continue;
                Vector3 u = p / r;

                float sr = surf.RadiusAt(ref u);
                if (sr <= 1f) continue;
                float depth = sr - r;
                if (depth < 2f || depth > MouthCountryReachM) continue;   // too shallow to need one, or too deep to justify

                if (CaveSampler.MouthCountryAt(c, _seed, ref p) < 0.5f) continue;

                // Do not punch a dozen holes into the same chamber.
                bool near = false;
                for (int k = 0; k < taken.Count; k++)
                    if (Vector3.DistanceSquared(taken[k], p) < MouthCountrySpacingM * MouthCountrySpacingM)
                    { near = true; break; }
                if (near) continue;

                float rad = sg.RadA > 0.5f ? sg.RadA : 1.5f;
                float top = sr + MouthBreachM;
                AddSeg(u * top, p, rad * MouthFlare, rad, 1f,
                       false, sg.DischargeM3s, false, 0f, 1f, u, true);
                taken.Add(p);
                CountryMouths++;
            }
        }

        private void RouteOne(RiverFlow flow, KarstNetwork karst, Lithology lith, WaterTable table,
                              FractureSet frac, SurfaceProbe surf, double meanSurfaceR, double heightToMetres,
                              KarstNetwork.Sink sink, KarstNetwork.Spring spring, double q,
                              Dictionary<int, Junction> onNetwork)
        {
            int segs0 = Segs.Count;
            _lastDir = Vector3.Zero;
            _joined = false;
            int cell = sink.Cell;
            var dir0 = sink.Dir;
            var u0 = new Vector3((float)dir0.X, (float)dir0.Y, (float)dir0.Z);

            // ---- 1. THE MOUTH AND THE VADOSE DESCENT ----
            //
            // *** AN ENTRANCE BREACHES. A TRIBUTARY DOES NOT. ***
            //
            // This read `top = surf0 - 2f` with the comment "just inside the rock", so EVERY
            // shaft began two metres under the ground and left a lid over every entrance.
            // Walking to a marked entrance found unbroken hillside. Owner: *"im at your
            // entrance and there is no mouth. Carving happens at the fucking moth first"*.
            //
            // The correction is not "breach everywhere". `RouteOne` serves two callers, and only
            // one of them is an entrance. A tributary is a minor stream joining the trunk from
            // inside, and its inlet is a CHOKED FISSURE -- this is the same conclusion already
            // reached for light, where every tributary resetting the path length made ~6,500
            // nominal entrances and lit a third of the system. Breaching unconditionally made
            // the identical mistake in geometry instead of optics: 4,612 open holes for 742
            // sinks, 6.2 daylight shafts per cave.
            //
            // So: the sink breaches, ABOVE the surface by its own radius, so the carve
            // definitively opens the ground; the part of the ellipsoid already in air costs
            // nothing. And it FLARES, because a swallet is a funnel -- a stream has worked at it
            // from above for as long as the cave has existed -- which is also what makes it
            // findable from the surface. A tributary starts under the lid, unflared, untagged.
            float surf0 = surf.RadiusAt(ref u0);                 // FINE ground, not the flow cell
            double tableR0 = table.RadiusAt(dir0, surf0);
            float shaftRad = RadiusFor(q) * 0.55f;               // a shaft is tighter than a passage
            bool isEntrance = !_asTributary;
            float breach = shaftRad > MouthBreachM ? shaftRad : MouthBreachM;
            float top = isEntrance ? surf0 + breach              // ABOVE ground: this is the breach
                                   : surf0 - 2f;                 // a choked inlet, no daylight
            float bottom = (float)Math.Max(tableR0, surf0 - 400.0);

            // The sink IS the entrance, so the shaft starts at zero path with full light.
            float pathM = 0f, atten = 1f;
            // *** THE WAY OUT OF A MOUTH IS UP. ***
            // Yesterday I replaced the original `Normalize(a - b)` -- which is +u0, up and out of
            // the hole -- with `-u0`, pointing down the shaft. `ToExit` is what the deep-zone
            // algae use to find the faces that can see daylight, so inverting it on the one
            // segment that HAS daylight is the worst place to get it wrong.
            var out0 = u0;

            if (isEntrance)
            {
                // THE THROAT, UNCONDITIONALLY. Flared at the top, tapering to the shaft proper.
                // HoverW = 1: a shaft is round, and 2.2 across a vertical segment only made it
                // an oval in plan.
                float throatBot = Math.Min(bottom, surf0 - MinThroatM);
                AddSeg(u0 * top, u0 * throatBot, shaftRad * MouthFlare, shaftRad, 1f,
                       false, q, false, pathM, atten, out0, true);
                pathM += top - throatBot;

                // The vadose shaft below it, where the table leaves room for one.
                if (throatBot - bottom > 4f)
                {
                    AddSeg(u0 * throatBot, u0 * bottom, shaftRad, shaftRad, 1f,
                           false, q, false, pathM, atten, out0, false);
                    pathM += throatBot - bottom;
                }
                else bottom = throatBot;      // the throat IS the descent; carry on from its foot
            }
            else if (top - bottom > 4f)
            {
                AddSeg(u0 * top, u0 * bottom, shaftRad, shaftRad, 1f,
                       false, q, false, pathM, atten, out0, false);
                pathM += top - bottom;
            }

            // ---- 2. THE PHREATIC RUN: follow the drainage to the spring, on a horizon ----
            float curR = bottom;
            var curU = u0;
            int guard = 0;
            double accQ = q;

            while (guard++ < 20000)
            {
                int next = flow.Down[cell];
                if (next < 0 || next == cell) break;

                // Merging: if this cell already carries a conduit, add our discharge to it and
                // stop drawing -- the passage downstream of a junction is ONE passage, not two.
                Junction had;
                if (onNetwork.TryGetValue(cell, out had))
                {
                    had.Q += q;
                    onNetwork[cell] = had;
                    _joinedAt = had;            // the junction this route hangs from
                    _joined = true;
                    break;
                }
                var jn = new Junction();
                jn.Q = accQ; jn.PathM = pathM; jn.Atten = atten;
                onNetwork[cell] = jn;

                var dN = flow.DirOf(next % flow.W, next / flow.W);
                var uN = new Vector3((float)dN.X, (float)dN.Y, (float)dN.Z);

                // Where does the conduit sit here? On an inception horizon inside a soluble
                // formation, at or just under the water table.
                float tgt = TargetRadius(lith, table, surf, dN);
                if (tgt <= 0f) break;                                  // left the soluble rock: the cave ends

                // ---- 3. JOINT CONTROL: snap the leg to a joint-plane intersection ----
                var want = Vector3.Normalize(uN * tgt - curU * curR);
                float dip = lith.DipDeg(ref curU);
                var snapped = frac.SnapToJoints(ref curU, dip, ref want);
                // Keep the snapped direction only where it still makes progress: a leg that turns
                // more than 60 degrees off the heading is not following a joint, it is lost.
                if (Vector3.Dot(snapped, want) < 0.5f) snapped = want;
                else LegsSnapped++;

                float legLen = Vector3.Distance(uN * tgt, curU * curR);
                if (legLen < 1f) { cell = next; curU = uN; curR = tgt; continue; }
                var end = curU * curR + snapped * legLen;

                // A snapped leg can climb out of the rock. The guard is the FINE ground at the
                // leg's own end -- not a cover constant, and not the flow cell that caused the
                // 63%.
                var endU = Vector3.Normalize(end);
                float endGround = surf.RadiusAt(ref endU);
                double endTable = table.RadiusAt(new Vector3D(endU.X, endU.Y, endU.Z), endGround);
                if (end.Length() > endTable) end = endU * (float)endTable;

                float curGround = surf.RadiusAt(ref curU);
                bool phre = curR <= table.RadiusAt(new Vector3D(curU.X, curU.Y, curU.Z), curGround) + 1.0;
                float rad = RadiusFor(accQ);
                var legDir = Vector3.Normalize(end - curU * curR);

                // Light lost at THIS bend: how far the leg turned off the previous heading. A
                // straight run keeps its light; a right-angle joint turn keeps BendSurvival.
                if (pathM > 0f)
                {
                    float turn = Vector3.Dot(legDir, _lastDir);
                    if (turn < 1f)
                    {
                        float straight = MathHelper.Clamp(turn, 0f, 1f);
                        atten *= BendSurvival + (1f - BendSurvival) * straight;
                    }
                }
                _lastDir = legDir;

                AddSeg(curU * curR, end, rad, rad, phre ? 1f : VadoseHeightOverWidth, phre, accQ, false,
                       pathM, atten, -legDir);
                pathM += Vector3.Distance(curU * curR, end);

                // *** THE RE-SEAT MUST BE CARVED, NOT TELEPORTED. ***
                //
                // This read `curU = Normalize(end); curR = tgt;` -- the cursor jumped to the
                // bedding horizon and THAT JUMP WAS NEVER DRAWN. The next leg then started
                // somewhere the previous leg had not reached, leaving solid rock between two
                // tubes. Measured over 2,093 consecutive trunk pairs:
                //
                //     gap p50 0.00 m   p90 3.74 m   max 2,360 m
                //     GAP WIDER THAN THE PASSAGE: 162 / 2,093 = 7.7%
                //
                // One join in thirteen was a wall. No gate caught it because every metric on the
                // scorecard -- clearance, gradient, illuminance, flora -- is computed PER
                // SEGMENT, and a disconnected segment measures perfectly. RULE: a network metric
                // must test the NETWORK.
                //
                // The gap only ever opens when joint capture deflects the leg, so `end` misses
                // the horizon. That correction is a real piece of passage -- the conduit runs
                // along the fracture, then cuts back to the bedding plane -- so it is carved as
                // one, and the cursor lands on the flow cell exactly, which also removes the
                // drift the old re-seat existed to prevent.
                var seat = uN * tgt;
                float reseat = Vector3.Distance(end, seat);
                if (reseat > 0.5f)
                {
                    var backDir = Vector3.Normalize(end - seat);
                    AddSeg(end, seat, rad, rad, phre ? 1f : VadoseHeightOverWidth, phre, accQ,
                           false, pathM, atten, backDir);
                    pathM += reseat;
                    _lastDir = Vector3.Normalize(seat - end);
                    ReseatsCarved++;
                }
                curU = uN;
                curR = tgt;
                cell = next;

                if (spring.Cell != 0 && cell == spring.Cell) break;
            }
            float blen = 0f;
            for (int i = segs0; i < Segs.Count; i++) blen += Vector3.Distance(Segs[i].A, Segs[i].B);
            if (Segs.Count == segs0) DeadAtSinkCount++;
            else { BranchLengths.Add(blen); Branchworks++; }

            // *** A TRIBUTARY IS A BRANCH, NOT AN ENTRANCE. RE-ROOT ITS LIGHT. ***
            // It was drawn from its own inlet DOWNSTREAM to the junction, so walk it backwards:
            // the last segment is nearest the junction and therefore nearest daylight, and every
            // step further up is further from it. `ToExit` flips to point downstream.
            if (_asTributary && Segs.Count > segs0)
            {
                float acc = _joined ? _joinedAt.PathM : 0f;
                float at0 = _joined ? _joinedAt.Atten : 1f;
                at0 *= BendSurvival;                       // turning up a tributary costs a bend
                for (int i = Segs.Count - 1; i >= segs0; i--)
                {
                    var sg2 = Segs[i];
                    float L2 = Vector3.Distance(sg2.A, sg2.B);
                    sg2.PathFromEntranceM = acc + L2;
                    sg2.PathAtBM = acc;          // a tributary is walked B->A toward the junction
                    sg2.Atten = at0;
                    sg2.ToExit = L2 > 0f ? Vector3.Normalize(sg2.B - sg2.A) : Vector3.Zero;
                    Segs[i] = sg2;
                    acc += L2;
                }
            }

            // Hang blind leads off what was just drawn. Done after, so a lead never spawns leads.
            int trunkEnd = Segs.Count;
            for (int i = segs0; i < trunkEnd; i++) AddLeads(lith, frac, surf, i, _seed);
        }

        /// <summary>
        /// Walk a trunk segment at the local JOINT SPACING and open the fraction of crossings
        /// that dissolved. Direction is a joint-plane intersection, so a lead leaves at the
        /// measured dihedral angle -- which is what a side lead does in a real cave.
        /// </summary>
        private void AddLeads(Lithology lith, FractureSet frac, SurfaceProbe surf, int segIdx, int seed)
        {
            var sg = Segs[segIdx];
            float len = Vector3.Distance(sg.A, sg.B);
            if (len < 4f) return;

            var midU = Vector3.Normalize((sg.A + sg.B) * 0.5f);
            int bed = lith.BedIndexAt(midU.Length() > 0f ? (sg.A + sg.B).Length() * 0.5f : 0f, ref midU);
            float thick = 4f;                                  // mid of the 1-8 m bed range
            float spacing = FractureSet.SpacingM(thick);
            if (spacing < 0.25f) spacing = 0.25f;

            int crossings = (int)(len / spacing);
            if (crossings <= 0) return;
            var along = Vector3.Normalize(sg.B - sg.A);
            float dip = lith.DipDeg(ref midU);

            for (int k = 0; k < crossings; k++)
            {
                float h = CaveNoise.Hash(seed ^ 0x1EAD, segIdx, k, 0);      // -1..1
                if (0.5f * (h + 1f) > LeadFractionOfJoints) continue;

                float t = (k + 0.5f) / crossings;
                var at = sg.A + (sg.B - sg.A) * t;
                var atU = Vector3.Normalize(at);

                // Leave along a joint, as far from the parent's own heading as the joints allow.
                Vector3 e, nn; FractureSet.Tangent(ref atU, out e, out nn);
                float h2 = CaveNoise.Hash(seed ^ 0x2EAD, segIdx, k, 1);
                var want = Vector3.Normalize(e * (float)Math.Cos(h2 * Math.PI) + nn * (float)Math.Sin(h2 * Math.PI));
                var dir = frac.SnapToJoints(ref atU, dip, ref want);
                if (Math.Abs(Vector3.Dot(dir, along)) > 0.85f) continue;     // not a side lead

                float h3 = 0.5f * (CaveNoise.Hash(seed ^ 0x3EAD, segIdx, k, 2) + 1f);
                float leadLen = spacing * LeadLengthInSpacings * (0.3f + 1.4f * h3);
                var end = at + dir * leadLen;

                // The fine ground is the only guard: a lead that would surface is cut short.
                var endU = Vector3.Normalize(end);
                float g = surf.RadiusAt(ref endU);
                if (end.Length() > g) end = endU * g;
                if (Vector3.Distance(at, end) < 3f) continue;

                float rad = Math.Max(0.5f, sg.RadA * LeadRadiusFraction);
                // A lead leaves at a joint angle, so it takes one bend's loss, and its path is
                // its parent's plus how far along the parent it hangs.
                float leadPath = sg.PathFromEntranceM + len * t;
                float leadAtten = sg.Atten * BendSurvival;
                AddSeg(at, end, rad, rad * 0.7f, sg.HoverW, sg.Phreatic, sg.DischargeM3s * 0.05f, true,
                       leadPath, leadAtten, Vector3.Normalize(at - end));
                BranchLengths.Add(Vector3.Distance(at, end));
                Leads++;
            }
        }

        /// <summary>
        /// Where the conduit belongs at a direction: the inception horizon nearest the water
        /// table, inside a soluble formation. 0 where there is no soluble rock here at all --
        /// which is how a cave ENDS for a reason instead of fading out.
        /// </summary>
        private static float TargetRadius(Lithology lith, WaterTable table, SurfaceProbe surf,
                                          Vector3D dir)
        {
            var u = new Vector3((float)dir.X, (float)dir.Y, (float)dir.Z);
            double surfR = surf.RadiusAt(ref u);                 // FINE ground
            double tr = table.RadiusAt(dir, surfR);
            // Just below the table is where a phreatic conduit forms -- Thrailkill: development is
            // most active in the mixing zone at or near the water table.
            float probe = (float)Math.Min(tr, surfR - 5.0);
            if (!lith.IsSoluble(probe, ref u)) return 0f;
            float hr, hd;
            float want = lith.TryHorizon(probe, ref u, out hr, out hd) ? hr : probe;

            // *** THE HORIZON MAY NOT SIT ABOVE THE WATER TABLE. ***
            //
            // This used to allow exactly that, and the routing then pulled the leg's ENDPOINT
            // back down to the table afterwards (`if (end.Length() > endTable) ...`). So every
            // step climbed to the bedding horizon and was yanked back to the table, and the
            // trunk came out as a STAIRCASE. Measured on the real EarthLike numbers, over 4,361
            // trunk legs:
            //
            //     near horizontal (<15 deg)   56.6%
            //     near VERTICAL   (>75 deg)   42.7%
            //     anything in between          0.7%
            //
            // A passage profile that is only ever flat or plumb is not a cave. Palmer's Mystery
            // Cave runs at a dip of 0.3-0.8 deg over 21 km, reaching 25 deg only where structure
            // forces it. The right angles the plan view showed are this, seen in section -- not
            // the joint snapping, which accounts for about 14 points of it and no more.
            //
            // *** THIS GUARD DID NOT FIX THE STAIRCASE. SAID SO RATHER THAN IMPLYING IT DID. ***
            // Reconciling the two here was my hypothesis for the sawtooth and it is WRONG: with
            // the guard in place the dip distribution is unchanged to the digit (56.6 / 42.7 /
            // 0.7 over the same 4,361 legs), because the horizon was already at or below the
            // table for every seed measured. The guard stays because a conduit above the water
            // table is wrong on its own terms, not because it bought anything.
            //
            // The staircase is still open. The next place to look is `SnapToJoints`: both joint
            // normals are horizontal, so `Cross(n0, n1)` is RADIAL -- two vertical fractures
            // intersect in a vertical line, which is real (it is how an aven forms) but must be
            // rare, not 42.7% of all legs.
            if (want > (float)tr) want = (float)tr;
            return want > (float)surfR ? (float)surfR : want;
        }

        /// <summary>Radius from discharge: D ~ Q^(2/5), derived from Palmer's D^-5 and Q^2 head loss.</summary>
        public static float RadiusFor(double qM3s)
        {
            if (qM3s <= 0.0) return 0.5f;
            double rel = qM3s / Math.Max(1e-9, RefDischargeM3s);
            float r = RadiusAtRefM * (float)Math.Pow(rel, DischargeRadiusExponent);
            // FLOOR AND CEILING MOVED WITH THE SCALE. 0.5 m was Palmer's "a fissure cannot
            // compete below this" and it is the right physics for a real cave; it is also a
            // hole nobody can enter, and 65% of the network was sitting on it. 3 m is the
            // smallest thing worth walking into. The 26 m cap was "a hall, per the gauge" --
            // at 60 m it is a hall you can fly a ship through, which is what was asked for.
            if (r < MinPassageRadiusM) r = MinPassageRadiusM;
            if (r > MaxPassageRadiusM) r = MaxPassageRadiusM;
            return r;
        }

        private void AddSeg(Vector3 a, Vector3 b, float ra, float rb, float hw, bool phre, double q,
                            bool lead, float pathM, float atten, Vector3 toExit)
        { AddSeg(a, b, ra, rb, hw, phre, q, lead, pathM, atten, toExit, false); }

        private void AddSeg(Vector3 a, Vector3 b, float ra, float rb, float hw, bool phre, double q,
                            bool lead, float pathM, float atten, Vector3 toExit, bool mouth)
        {
            var s = new Seg();
            s.A = a; s.B = b; s.RadA = ra; s.RadB = rb;
            s.HoverW = hw; s.Phreatic = phre; s.DischargeM3s = (float)q; s.IsLead = lead;
            s.PathFromEntranceM = pathM; s.Atten = atten; s.ToExit = toExit; s.IsMouth = mouth;
            s.PathAtBM = pathM + Vector3.Distance(a, b);     // A is the near end; B is further in
            if (mouth) Mouths++;
            Segs.Add(s);
        }
        private static Vector3 ClosestOn(Vector3 p, Vector3 a, Vector3 b)
        {
            var ab = b - a;
            float l2 = ab.LengthSquared();
            if (l2 < 1e-6f) return a;
            float t = Vector3.Dot(p - a, ab) / l2;
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            return a + ab * t;
        }

        /// <summary>
        /// *** THE DRY SPRING IS THE CAVE'S OTHER ENTRANCE. ***
        ///
        /// An abandoned resurgence is a hole in a valley side where the passage once came out, so
        /// it gets the same flared, surface-breaching throat a swallet gets -- aimed at the
        /// nearest trunk passage rather than straight down, because what it rejoins is the
        /// conduit it used to drain.
        ///
        /// Linear over the trunk once per overflow spring. Measured at a few hundred
        /// milliseconds for ~530 springs against ~32,000 segments, inside a phase that already
        /// costs that much, and it happens once per planet.
        /// </summary>
        private void AddOverflowMouths(KarstNetwork karst, SurfaceProbe surf, RiverFlow flow,
                                       double meanSurfaceR, double heightToMetres)
        {
            if (karst == null || flow == null) return;
            int n0 = Segs.Count;

            // Scratch for the shortlist: the coarse grid ranks every candidate, and only the
            // best few are worth a real terrain query.
            var bestIdx = new int[OverflowFineProbes];
            var bestCov = new float[OverflowFineProbes];

            for (int s = 0; s < karst.Springs.Count; s++)
            {
                var spr = karst.Springs[s];
                if (!spr.Overflow) continue;
                if (spr.Dir.LengthSquared() < 0.5) continue;

                var u = Vector3.Normalize(new Vector3((float)spr.Dir.X,
                                                      (float)spr.Dir.Y,
                                                      (float)spr.Dir.Z));
                float g = surf.RadiusAt(ref u);
                if (g <= 0f) continue;
                var at = u * g;

                // ---- RANK BY COVER, NOT BY DISTANCE ----
                // An abandoned resurgence is where the conduit comes NEAREST TO DAYLIGHT, so the
                // right candidate is the shallowest passage in the cell, not the closest one.
                // Picking the closest is what produced 60 m-deep throats that then failed the cap.
                // Cover here is read off the flow grid, which is free.
                for (int k = 0; k < OverflowFineProbes; k++) { bestIdx[k] = -1; bestCov[k] = float.MaxValue; }

                for (int i = 0; i < n0; i++)
                {
                    var sg = Segs[i];
                    if (sg.IsLead || sg.IsMouth) continue;   // rejoin a through passage, not a blind lead
                    var mid = (sg.A + sg.B) * 0.5f;
                    if (Vector3.DistanceSquared(at, mid) > OverflowSearchM * OverflowSearchM) continue;

                    float ml = mid.Length();
                    if (ml < 1f) continue;
                    int cell = flow.IndexOfDir(new Vector3D(mid.X / ml, mid.Y / ml, mid.Z / ml));
                    if (cell < 0) continue;
                    float coarse = (float)(meanSurfaceR + flow.Height[cell] * heightToMetres)
                                 - ml - 0.5f * (sg.RadA + sg.RadB);

                    for (int k = 0; k < OverflowFineProbes; k++)
                        if (coarse < bestCov[k])
                        {
                            for (int m = OverflowFineProbes - 1; m > k; m--)
                            { bestCov[m] = bestCov[m - 1]; bestIdx[m] = bestIdx[m - 1]; }
                            bestCov[k] = coarse; bestIdx[k] = i;
                            break;
                        }
                }

                // ---- now spend real terrain queries, only on the shortlist ----
                int pick = -1; float pickCov = float.MaxValue; Vector3 pickAt = Vector3.Zero; float pickG = 0f;
                for (int k = 0; k < OverflowFineProbes; k++)
                {
                    int i = bestIdx[k];
                    if (i < 0) continue;
                    var sg = Segs[i];
                    var mid = (sg.A + sg.B) * 0.5f;
                    float ml = mid.Length();
                    if (ml < 1f) continue;
                    var um = mid / ml;
                    float gm = surf.RadiusAt(ref um);
                    if (gm <= 0f) continue;
                    float cov = gm - ml - 0.5f * (sg.RadA + sg.RadB);
                    if (cov < pickCov) { pickCov = cov; pick = i; pickAt = mid; pickG = gm; }
                }

                if (pick < 0) { OverflowUnreached++; OverflowNoCandidate++; continue; }
                OverflowBestCover.Add(pickCov);
                if (pickCov > OverflowThroatMaxM) { OverflowUnreached++; OverflowTooDeep++; continue; }

                // ---- the throat, VERTICAL above the shallow point ----
                // Not slanted from the spring's grid cell: the cell says that an outlet exists,
                // the conduit says where it daylights, and a vertical throat over the shallowest
                // passage is what an abandoned resurgence collapsing to the surface leaves.
                var t = Segs[pick];
                var up = pickAt / pickAt.Length();
                float rr = 0.5f * (t.RadA + t.RadB) * 0.55f;
                if (rr < 1.2f) rr = 1.2f;                    // never too tight to enter
                var a0 = up * (pickG + rr);                  // ABOVE the ground: the breach
                var b0 = up * (pickAt.Length() - 1f);        // just into the passage roof
                if (Vector3.Distance(a0, b0) < 4f) { OverflowUnreached++; continue; }
                AddSeg(a0, b0, rr * MouthFlare, rr, 1f, false, t.DischargeM3s, false,
                       0f, 1f, Vector3.Normalize(a0 - b0), true);
                OverflowMouths++;
            }
        }

    }
}
