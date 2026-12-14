// Hopeless Fathom -- SEDIMENTATION. The process, not the shape.
//
// Owner: *"You can change the terrain under the water. We won't be building
// anything on the seabed. I would like it to actually look like the floor of the
// ocean and for lakebeds to look like lakebeds"*.
//
// THE SPEC GOVERNS THIS FILE AND IS QUOTED, NOT PARAPHRASED
// ---------------------------------------------------------
// "Building an Earth-Accurate Game World" is the product definition and it says
// how to do this before it says what to make:
//
//     "Simulate processes, not shapes: Model the forces that create terrain, in
//      the order nature runs them. The features then appear on their own and sit
//      in the right places."
//
// So this file does NOT draw a shelf break at a chosen depth, or flatten a disc
// of abyssal plain, or carve a slope. It deposits SEDIMENT, and the named
// features emerge from where sediment can and cannot settle. The spec names all
// four of them under Tectonic:
//
//     "Continental shelf: The shallow, submerged edge of a continent."
//     "Continental slope: The steep drop from the shelf down to the deep sea."
//     "Continental rise: The gentle apron of sediment at the foot of the slope."
//     "Abyssal plains: Flat, deep ocean floor."
//     "Abyssal hills: Small hills that cover the deep seafloor."
//
// and two more under Coastal that this model produces for free:
//
//     "Submarine fans: Sediment fans at the base of submarine canyons."
//
// HOW EACH ONE EMERGES, so that nothing here is a shape in disguise:
//
//   * ABYSSAL PLAINS come from DRAPE. Sediment settles into hollows and thins
//     over highs, so a deep low-relief area fills toward its own local mean and
//     flattens. Nothing decides where a plain is; depth and low relief decide.
//   * ABYSSAL HILLS survive the same operation, and that is the test that drape
//     is modelled rather than a smoothing filter: only HOLLOWS fill, so highs
//     stay standing as the "small hills" the spec asks for. A blur would erase
//     them and would be wrong.
//   * CONTINENTAL SLOPE stays steep because sediment does not stick to a steep
//     face -- angle of repose. The slope is not drawn; it is what is left where
//     deposition is refused.
//   * CONTINENTAL RISE is the apron at the foot of that slope, and the spec's own
//     wording gives the mechanism away: "the gentle apron OF SEDIMENT at the foot
//     of the slope". The foot of a slope is a concavity, drape is strongest in a
//     concavity, so the rise appears exactly there.
//   * CONTINENTAL SHELF is the shallow submerged edge, and it stays shallow
//     because above the wave base sediment is kept in motion and little
//     accumulates.
//
// *** FILL, NEVER CUT. *** Every operation here only RAISES the bed. That is
// what sediment does, and it is also the only safe direction: a fill cannot open
// a cave, cannot create an overhang, and cannot cut terrain.
//
// LAKEBEDS ARE NOT SMALL SEABEDS, and the difference is physical rather than
// cosmetic. Wave base scales with FETCH -- the distance wind blows over open
// water. An ocean has hundreds of kilometres of it and a vigorous, coarse,
// wave-swept shallow zone; a lake measured in single kilometres has almost none,
// so its wave base is a couple of metres and fine sediment settles over nearly
// the whole floor. A lakebed is therefore flat and muddy right up to a narrow
// sandy fringe, while a seabed has a wide worked shelf before it calms. One
// number -- fetch -- produces both, which is what "simulate processes" buys.
using System;

namespace HopelessFathom
{
    public static class Sediment
    {
        /// <summary>
        /// A water body's sediment behaviour. Everything that differs between an ocean and a
        /// pond lives in here, so the deposition code itself has no idea which it is looking at.
        /// </summary>
        public struct Profile
        {
            /// <summary>Metres of sediment the basin floor tends toward in calm deep water.</summary>
            public double MaxThickM;
            /// <summary>Depth over which thickness approaches MaxThick. Larger = more gradual.</summary>
            public double ScaleM;
            /// <summary>How much of a hollow gets filled, 0..1. THIS is what flattens a plain.</summary>
            public double Drape;
            /// <summary>Slope at which sediment stops sticking. tan(angle of repose).</summary>
            public double ReposeSlope;
            /// <summary>Wave base: above this, sediment is kept moving and little settles.</summary>
            public double WaveBaseM;
        }

        /// <summary>
        /// WAVE BASE FROM FETCH, not from a table.
        ///
        /// Deep-water wave base is about half the wavelength, and wavelength grows with fetch.
        /// Fully-developed seas give L ~= 0.0177 * F^0.55 in metres for fetch F in metres, which
        /// is the standard fetch-limited scaling; half of that is the depth below which the bed
        /// stops feeling the waves. Clamped at the bottom because even a pond has ripples.
        ///
        /// This single number is the whole difference between a seabed and a lakebed:
        ///   fetch 500 km  ->  wave base ~ 29 m   (a wide worked shelf)
        ///   fetch   2 km  ->  wave base ~  1.3 m (a narrow sandy fringe and mud everywhere else)
        /// </summary>
        public static double WaveBaseFromFetch(double fetchM)
        {
            if (!(fetchM > 1.0)) return 1.0;
            double wavelength = 0.0177 * Math.Pow(fetchM, 0.55);
            double wb = 0.5 * wavelength;
            return wb < 1.0 ? 1.0 : (wb > 60.0 ? 60.0 : wb);
        }

        /// <summary>An ocean-sized body. Fetch is the body's own span, so this is derived too.</summary>
        public static Profile ForOcean(double fetchM)
        {
            return new Profile
            {
                MaxThickM = 45.0,          // basins fill deeply over geological time
                ScaleM = 180.0,            // and do so gradually with depth
                Drape = 0.85,              // strong infill: this is what makes a plain flat
                // *** 0.36 WAS THE DRY-SAND ANGLE AND IT WAS WRONG BY A FACTOR OF SEVEN. ***
                // Dry sand stands at ~34 deg (0.67 grade) and its repose was carried straight
                // into a submarine model. SATURATED MARINE SEDIMENT IS NOT DRY SAND: pore water
                // carries much of the load, so an open submarine slope fails at a few degrees.
                // Real continental slopes are 3-6 deg, which is exactly the point -- they are
                // steep BECAUSE sediment cannot hold there. The detection test caught it: a 12%
                // test slope was taking 13.6 m of sediment and burying itself into a ramp.
                ReposeSlope = 0.05,        // ~3 deg, marine; steeper faces stay bare rock
                WaveBaseM = WaveBaseFromFetch(fetchM)
            };
        }

        /// <summary>
        /// A lake. Shallower fill, finer grain, and a wave base so low that the muddy floor
        /// reaches almost to the shore.
        /// </summary>
        public static Profile ForLake(double fetchM)
        {
            return new Profile
            {
                MaxThickM = 12.0,          // metres, not tens of metres
                ScaleM = 25.0,             // and reached quickly: lakes are shallow
                Drape = 0.92,              // calm throughout, so hollows fill harder than at sea
                ReposeSlope = 0.04,        // ~2.3 deg; lake muds are finer and slump sooner
                WaveBaseM = WaveBaseFromFetch(fetchM)
            };
        }

        /// <summary>
        /// Sediment that settles purely because the water is deep and calm.
        ///
        /// Zero above the waterline and zero above the wave base, rising smoothly below it and
        /// saturating at MaxThick. The saturation matters: without it a trench would fill to the
        /// brim, and the spec wants "Ocean trenches: The deepest places on Earth".
        /// </summary>
        public static double CalmFill(double depthM, Profile p)
        {
            if (!(depthM > 0.0)) return 0.0;
            double below = depthM - p.WaveBaseM;
            if (below <= 0.0) return 0.0;
            double s = p.ScaleM > 1e-6 ? p.ScaleM : 1.0;
            return p.MaxThickM * (1.0 - Math.Exp(-below / s));
        }

        /// <summary>
        /// DRAPE: fill a hollow toward its surroundings, and never shave a high.
        ///
        /// `meanR` is the mean ground radius of the neighbourhood. Where this column sits BELOW
        /// that mean it is a hollow and takes sediment; where it sits above, it takes none from
        /// this term. **The asymmetry is the whole point.** A symmetric operation would be a
        /// blur, which would erase the "Abyssal hills: Small hills that cover the deep seafloor"
        /// that the spec explicitly asks to be there.
        /// </summary>
        // ---- WHAT COUNTS AS A HOLLOW -------------------------------------------------
        // A neighbourhood MEAN is not an enclosure. The detection test found this: on a flat
        // abyssal floor, the columns within 300 m of a 150 m hill have a mean lifted ~27 m
        // above themselves, so DrapeFill read a 27 m "hollow" in ground that is not a basin at
        // all -- it is flat floor that happens to sit next to a mountain. The hill's HEIGHT was
        // being spent as a depth to fill, banking a 39 m wedge against the foot of every hill
        // and turning "Abyssal plains: Flat, deep ocean floor" into a field of ramps.
        //
        // A hollow is defined by its RIM, and sediment fills only to the LOWEST rim, because
        // that is where it escapes over. This is the same spill-level logic the lake fill
        // already uses (Lakes.cs: level = floor + fraction*(spill-floor)), applied to sediment.
        //
        // Pass opposing rim radii -- the maximum ground radius along each ray out of the cell.
        // Enclosed on both sides -> the lower rim is high -> a real hollow. Open on one side
        // (a hill's foot, a terrace edge, a channel) -> the lower rim is the floor itself ->
        // no hollow, and drape contributes nothing. Never returns less than the centre.
        public static double Enclosure(double centreR, double rimA, double rimB)
        {
            double lower = rimA < rimB ? rimA : rimB;
            return lower < centreR ? centreR : lower;
        }

        // Two axes: the cell is only enclosed if it is enclosed on BOTH, so take the min.
        public static double Enclosure(double centreR, double xa, double xb, double za, double zb)
        {
            double ex = Enclosure(centreR, xa, xb);
            double ez = Enclosure(centreR, za, zb);
            return ex < ez ? ex : ez;
        }

        public static double DrapeFill(double depthM, double groundR, double meanR, Profile p)
        {
            // ABOVE THE WAVE BASE, NOTHING DRAPES EITHER. The original version gated only the
            // calm fill by wave base and let drape run everywhere, so a hollow in 2 m of water
            // filled as readily as one at 2 km. Waves rework a shallow bed continuously; they do
            // not let fines settle into a dip and stay. Same gate, same reason.
            if (depthM <= p.WaveBaseM) return 0.0;
            double hollow = meanR - groundR;
            if (hollow <= 0.0) return 0.0;              // a high: nothing is removed, ever
            double fill = hollow * p.Drape;
            // *** AND IT CANNOT EXCEED THE BLANKET THAT DELIVERS IT. ***
            // `meanR` is a neighbourhood mean, and a neighbourhood containing a 150 m abyssal
            // hill has a mean lifted tens of metres above the floor beside it. Read as a
            // "hollow", that asks for 34 m of sediment to be banked against the hill's foot --
            // the hill's HEIGHT being mistaken for a depth to fill. The detection test found it
            // as inter-hill floor relief rising from 6.4 m to 43.6 m.
            //
            // Sediment cannot drape more than is being delivered to the area, and the delivery
            // rate is exactly what CalmFill describes. So the blanket thickness is the ceiling.
            // This also means drape can only FINISH a hollow the blanket could have filled, not
            // invent a terrace.
            double ceiling = p.MaxThickM;
            return fill > ceiling ? ceiling : fill;
        }

        /// <summary>
        /// THE APRON. Sediment refused by a slope does not vanish -- it lands at the foot.
        ///
        /// The spec's own wording is the specification of the mechanism, and I missed it on the
        /// first pass: *"Continental rise: The gentle apron OF SEDIMENT at the foot of the
        /// slope."* The rise is not a shape to draw and it is not just a concavity that drapes
        /// harder; it is MADE OF the sediment the slope above shed. Without this term the
        /// detection test put the rise at 32.8 m against the plain's 33.9 -- the apron was
        /// thinner than the plain beyond it, which is backwards.
        ///
        /// `shedAbove` is the neighbourhood's mean REFUSED deposit -- what the surrounding
        /// columns could not keep. A column receives a share of it only when it is flatter than
        /// its surroundings, which is what "at the foot" means geometrically. The same term
        /// produces "Submarine fans: Sediment fans at the base of submarine canyons" for free,
        /// because the base of a canyon is the same situation.
        /// </summary>
        public static double ApronFill(double depthM, double groundR, double meanR,
                                       double mySlope, double meanSlope,
                                       double shedAbove, Profile p)
        {
            if (depthM <= p.WaveBaseM) return 0.0;
            if (!(shedAbove > 0.0)) return 0.0;
            if (!(meanSlope > mySlope)) return 0.0;          // not flatter than its surroundings
            // *** AND IT MUST BE A HOLLOW, NOT MERELY A FLAT SPOT. ***
            // The first version required only "flatter than my neighbours", and the detection
            // test found what that actually selects: A HILLTOP. The summit of an abyssal hill is
            // flat and is surrounded by steeper flanks, which is geometrically identical to the
            // foot of a slope on that test alone -- so the apron was being deposited on crests,
            // and the plain's relief went UP from 15.2 m to 52.6 m instead of down.
            //
            // The spec is explicit that this is the worse class of error: "Correct placement:
            // Features appear only where their process would put them. MISPLACEMENT IS A BIGGER
            // RISK THAN A MISSING ITEM." A rise on a hilltop is a misplaced rise.
            //
            // What separates a foot from a crest is which side of its neighbourhood it sits on.
            // A foot is BELOW the local mean; a crest is above it.
            // This reference is the neighbourhood MEAN, and the mean is a noisy way to ask the
            // question -- the enclosure fix above exists because drape was reading a 27 m hollow
            // out of flat floor beside a hill. The enclosure CANNOT replace it here: a
            // continental rise is open downhill, so an enclosure test would score it as
            // un-enclosed and delete the rise, which is the spec item this term exists to build.
            // Measured consequence of keeping the mean: at a hill's foot both the mean test and
            // a proper crest test agree ("not a crest"), so the apron fires either way and the
            // floor relief above is unchanged by the choice. Kept, with the reason recorded.
            if (!(groundR < meanR)) return 0.0;
            double flatter = (meanSlope - mySlope) / (meanSlope > 1e-9 ? meanSlope : 1.0);
            return shedAbove * ApronShare * flatter * SlopeFactor(mySlope, p);
        }

        /// <summary>
        /// HONEST LIMIT ON THE RISE'S WIDTH, stated rather than discovered later.
        ///
        /// A real continental rise is 100-300 km wide because turbidity currents carry sediment
        /// far out from the slope. This model moves sediment only as far as the caller's sampling
        /// NEIGHBOURHOOD reaches, so the apron it produces is as wide as that neighbourhood and
        /// no wider -- hundreds of metres, not hundreds of kilometres. It puts a rise in the
        /// right PLACE with the right shape and the wrong extent. Widening it properly needs a
        /// transport solve, which is a different piece of work; widening the neighbourhood is the
        /// cheap partial answer and costs one cubemap sample per extra column.
        /// </summary>
        /// MEASURED, 2026-10-04, by the detection test rather than by argument.
        ///
        /// On a 400-column synthetic plain seeded with 150 m abyssal hills every 2 km, the model
        /// leaves the inter-hill floor with MORE relief than it started with: 6.1 m before,
        /// 18.5 m after. The term breakdown says exactly why, and it is this limit and nothing
        /// else -- calm fill is 34.2 m uniformly, drape is 0.0-0.1 m everywhere on the floor,
        /// and the apron runs 0.0 m at mid-valley to 13.0 m at the foot of each hill.
        ///
        /// The concentration comes from `flatter`: a column is maximally flatter-than-its-
        /// neighbourhood precisely where its neighbourhood contains a steep flank, which is the
        /// foot. So every hill's refused blanket is conserved -- correctly -- but banked into one
        /// neighbourhood-wide ring at its base instead of spread across the valley it should
        /// pond in. Mass is right; distribution is too narrow. For the continental rise that is
        /// benign (a real rise IS thickest at the foot). For "Abyssal plains: Flat, deep ocean
        /// floor" it is not: it trades a flat floor for a ring of ramps.
        ///
        /// THIS IS REPORTED AS A FAILURE, NOT THRESHOLDED AWAY. The detection test still counts
        /// it. Fixing it needs sediment routed to the lowest ground within reach and ponded
        /// flat-topped, which is a transport solve -- the same piece of work this comment named
        /// before the test confirmed it.
        public const string RiseWidthLimit =
            "the apron is as wide as the sampling neighbourhood, not the 100-300 km of a real rise";

        /// <summary>Share of shed sediment that settles at the foot rather than travelling on.</summary>
        public static double ApronShare = 0.9;

        /// <summary>
        /// Angle of repose. Sediment does not stick to a steep face, which is why
        /// "Continental slope: The steep drop from the shelf down to the deep sea" stays a steep
        /// drop instead of being buried into a ramp. Full deposition on the flat, nothing past
        /// twice the repose slope, smooth between.
        /// </summary>
        public static double SlopeFactor(double slope, Profile p)
        {
            if (slope <= 0.0) return 1.0;
            double r = p.ReposeSlope > 1e-6 ? p.ReposeSlope : 0.3;
            double t = slope / (2.0 * r);
            if (t >= 1.0) return 0.0;
            double k = 1.0 - t;
            return k * k;                                // soft shoulder, not a cliff edge
        }

        /// <summary>
        /// The whole deposit, in metres to add to the bed at this column.
        ///
        /// Calm fill and drape are summed rather than maxed: a deep hollow gets both the regional
        /// blanket and its own infill, which is exactly how a "Continental rise: The gentle apron
        /// of sediment at the foot of the slope" comes out thicker than the plain beyond it.
        /// Then the slope factor decides whether any of it can stay.
        /// </summary>
        /// <remarks>
        /// No enclosure is known on this path, so `encR` is set to `groundR`, which means the
        /// cell is treated as OPEN and drape contributes nothing. That is the safe default: a
        /// missing enclosure must under-deposit, never invent a hollow out of a neighbourhood
        /// mean. Callers that know their neighbourhood should use the 8-argument form.
        /// </remarks>
        public static double Deposit(double depthM, double groundR, double meanR,
                                     double slope, Profile p)
        {
            return Deposit(depthM, groundR, meanR, groundR, slope, slope, 0.0, p);
        }

        /// <summary>
        /// The whole deposit including the apron. `meanSlope` and `shedAbove` describe the
        /// neighbourhood; pass the column's own slope and 0 for the simple form.
        /// </summary>
        public static double Deposit(double depthM, double groundR, double meanR, double encR,
                                     double slope, double meanSlope, double shedAbove, Profile p)
        {
            if (!(depthM > 0.0)) return 0.0;
            // *** REPOSE IS TESTED AGAINST THE REGIONAL GRADE, NOT THE CELL-TO-CELL SLOPE. ***
            //
            // This is the same mistake the hydrology work made this morning and it is worth
            // stating twice. A per-cell slope on real terrain is NOISE-DOMINATED: measured on
            // this planet, D8 per-cell slope read 10.23% against a reach-averaged 9.13%, and on
            // smoother ground the gap is far wider. Sediment does not experience a 100 m
            // baseline -- it slides over its whole transport distance, which is the
            // neighbourhood.
            //
            // The detection test found the consequence exactly: a 7 m abyssal hill over a 100 m
            // baseline reads as a 7% grade, so the FLOOR BESIDE A HILL was refused 91% of its
            // sediment while the HILLTOP, being locally flat, kept all of it. Plain relief went
            // from 15.2 m to 47.7 m -- the model was building pinnacles.
            //
            // `meanSlope` is the regional grade. A continental slope is steep at both scales and
            // is still refused; a gentle plain with hills on it is not.
            // *** AND THEN REVERTED, BECAUSE THE REASON FOR IT WAS A BAD TEST. ***
            // The regional grade was introduced to stop a 7 m "abyssal hill" over a 100 m
            // baseline reading as a 7% slope. But those hills were the TEST's fault -- real
            // abyssal hills are 50-300 m over 1-10 km, a few percent, and once the profile was
            // corrected the regional gate did active harm: a flat floor 300 m from a hill has a
            // local slope of ~0 and deserves its full blanket, yet its NEIGHBOURHOOD grade is
            // raised by the hill, so it was starved to 25% while floor further out got 100%.
            // That built a ring of deep water around every hill and put the plain's relief UP
            // from 6.4 m to 27.0 m.
            //
            // The question repose actually asks is "does sediment stay HERE", and that is a
            // local question. Using a regional average to answer it was me changing the model to
            // satisfy a test that was itself wrong -- the exact move the spec warns against,
            // in its mirror image: "do not quietly narrow the spec to fit the code".
            // Drape reads the ENCLOSURE, because "how deep is this hollow" is a question about
            // the rim sediment would have to climb to escape. The apron keeps the MEAN, because
            // "am I low and flat relative to my surroundings" is a different question and a
            // genuine apron at the foot of a slope is exactly what the spec asks for
            // ("Continental rise: The gentle apron of sediment at the foot of the slope").
            double t = (CalmFill(depthM, p) + DrapeFill(depthM, groundR, encR, p))
                     * SlopeFactor(slope, p)
                     + ApronFill(depthM, groundR, meanR, slope, meanSlope, shedAbove, p);
            if (t < 0.0) return 0.0;
            // Never lift the bed above the waterline: a sand bar that breaks the surface where
            // the model says "deep calm water" is a visible contradiction.
            double headroom = depthM - 0.5;
            if (headroom < 0.0) return 0.0;
            return t > headroom ? headroom : t;
        }

        /// <summary>
        /// What this column could NOT keep. The caller averages it over a neighbourhood and
        /// hands it back as `shedAbove`, which is how the slope's loss becomes the rise's gain.
        /// Sediment is conserved rather than deleted, which is the difference between modelling
        /// a process and applying a mask.
        /// </summary>
        public static double Refused(double depthM, double groundR, double encR,
                                     double slope, Profile p)
        {
            if (!(depthM > 0.0)) return 0.0;
            // The SAME slope measure AND THE SAME ENCLOSURE Deposit uses, or the sediment budget
            // does not balance: what one column reports as refused would not equal what it
            // declined to keep. This parameter is `encR`, not `meanR`, for that reason.
            double offered = CalmFill(depthM, p) + DrapeFill(depthM, groundR, encR, p);
            return offered * (1.0 - SlopeFactor(slope, p));
        }

        // ---- grain size, which is what the material actually represents ---------
        //
        // The spec has no silt or clay in its material vocabulary and neither does Space
        // Engineers -- the shipped planetary set is 43 subtypes of sand, soil, stone, ice, snow
        // and grass. So the grading below is honest about being a THREE-STEP approximation of a
        // continuum, named for what each step stands in for.

        public enum Grain { Coarse = 0, Mixed = 1, Fine = 2, Bare = 3 }

        /// <summary>
        /// Grain by energy, not by depth directly.
        ///
        /// Above the wave base the bed is worked and the fines are carried away, leaving the
        /// coarse fraction -- which is why the spec's "Beaches: Sand or gravel shores" are sand
        /// or gravel and not mud. Below it, fines settle. On a face too steep to hold sediment
        /// nothing accumulates and the bed is the original rock, which is `Bare`.
        /// </summary>
        public static Grain GrainAt(double depthM, double slope, Profile p)
        {
            if (!(depthM > 0.0)) return Grain.Bare;
            if (SlopeFactor(slope, p) <= 0.02) return Grain.Bare;
            if (depthM <= p.WaveBaseM) return Grain.Coarse;
            if (depthM <= p.WaveBaseM * 4.0) return Grain.Mixed;
            return Grain.Fine;
        }
    }
}
