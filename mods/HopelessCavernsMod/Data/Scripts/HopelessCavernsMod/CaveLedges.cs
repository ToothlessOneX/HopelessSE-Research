using System;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** LEDGES AND BENCHES -- LEFT, NOT BUILT. ***
    ///
    /// Owner, 2026-10-08: "caves need to be scaled at points and the jetpack will handle that so
    /// we dont need every meter to be walkable. rock ledges are common place in caves."
    ///
    /// Both halves change what the carver should do.
    ///
    /// *** WALKABILITY WAS MY CONSTRAINT, NOT A REAL ONE. ***
    /// I had been capping floors and refusing deposits to keep 2.5 m of headroom everywhere,
    /// reasoning from the gauge's on-foot target. But the player has a jetpack: vertical scale
    /// is traversable, and a passage you have to fly up is a feature rather than a defect.
    /// Caves in reality are mostly NOT walkable -- you climb, squeeze, and traverse ledges.
    /// Enforcing a walking clearance was flattening exactly the vertical variety that makes a
    /// system feel explored rather than toured.
    ///
    /// *** AND A LEDGE IS A THING YOU DO NOT CARVE. ***
    /// This is the part that makes it cheap. A bench is not deposited -- there is no fill, no
    /// extra shape, no cost at all. It is rock that the carve DECLINES to remove. One test in
    /// the march, and the geology does the rest.
    ///
    /// Two real sources, and both are structural rather than decorative:
    ///
    ///   ABANDONED LEVELS. When base level drops, a phreatic tube is left high and dry and the
    ///   stream cuts a vadose canyon into its floor. What survives on each side is the old
    ///   tube's floor: a BENCH running the length of the passage at a constant height. Successive
    ///   drops leave successive benches, which is why real systems have distinct LEVELS. This is
    ///   the keyhole profile -- a round tube with a slot cut below it -- and it is the single
    ///   most recognisable thing in a stream cave.
    ///
    ///   BEDDING LEDGES. Hard beds stand proud and soft beds recede. The field's Strata term
    ///   already does this as a wall displacement; what it cannot do at a 2-4 m march step is
    ///   resolve a shelf, because the bedding period is 7 m. So the benches here are placed on
    ///   the SAME strata horizons, which keeps the two agreeing instead of competing.
    ///
    /// Benches are at CONSTANT RADIUS, so they are level -- that is what makes them read as old
    /// water surfaces rather than as noise. A sloping ledge looks like a mistake; a level one
    /// looks like evidence.
    /// </summary>
    public static class CaveLedges
    {
        /// <summary>Leave benches at all.</summary>
        public static bool Enabled = true;

        /// <summary>
        /// How many abandoned levels above the current water table. Real systems commonly show
        /// three to five distinct levels from successive base-level falls.
        /// </summary>
        public static int Levels = 4;

        /// <summary>
        /// Metres between successive abandoned levels. Each is a pause in base-level fall, so
        /// the spacing is the same order as the bedding and the horizon spacing rather than a
        /// free parameter.
        /// </summary>
        public static float LevelSpacingM = 85f;

        /// <summary>Vertical thickness of a bench, metres.</summary>
        public static float BenchThickM = 1.6f;

        /// <summary>
        /// How far into the passage a bench may reach, as a fraction of the distance from wall
        /// to axis. 1.0 would floor the passage; this leaves the middle open so the slot below
        /// stays connected, which is the keyhole rather than two stacked tubes.
        /// </summary>
        public static float Reach = 0.55f;

        public static long Left;

        /// <summary>
        /// True if this point is bench rock -- the carve should skip it and leave it standing.
        ///
        /// `density` is the field's own value at the point: near 0.5 at the wall, 1 in the
        /// middle of the void. A bench only exists NEAR A WALL, because it is the remnant of a
        /// floor that the walls supported; out in the middle of the passage there is nothing to
        /// hold it up and nothing was ever there.
        /// </summary>
        public static bool IsBench(CaveParams c, int seed, ref Vector3 rel, float surfaceR,
                                   float density, float stepM)
        {
            if (!Enabled || Levels <= 0) return false;

            float r = rel.Length();
            if (r < 1f) return false;
            float depth = surfaceR - r;
            if (depth < 0f) return false;

            // Only near a wall. `Reach` is expressed against the field's own openness, so it
            // scales with the passage automatically -- a bench in a hall is wider than a bench
            // in a crawl, which is what a remnant floor does.
            float room = (density - 0.5f) / 0.5f;
            if (room > Reach) return false;

            // The levels: the current water table and a stack of abandoned ones above it.
            // Constant RADIUS, so each bench is level over its whole length.
            float table = c.WaterTable > 0f ? c.WaterTable : 200f;
            for (int i = 0; i < Levels; i++)
            {
                float levelDepth = table - i * LevelSpacingM;
                if (levelDepth < 5f) break;

                // Tie the bench to the nearest bedding horizon, so the shelf sits ON a bed
                // rather than cutting across one. Same StrataPeriod the wall shaping uses.
                float period = c.StrataPeriod > 0.5f ? c.StrataPeriod : 7f;
                float snapped = (float)Math.Round(levelDepth / period) * period;

                // *** THE BAND MUST BE RESOLVABLE AT THE STEP BEING MARCHED. ***
                //
                // A bench is a real 1.6 m feature and the march step is 4 m, so cells stepped
                // straight over it: measured 0, 2, 1, 0 benches per region -- the feature simply
                // did not exist. A test narrower than the sampling cannot fire, and that is a
                // property of the sampling rather than of the geology.
                //
                // So the band is at least one step thick. At a coarse LOD a bench is a thick
                // shelf; at a finer one it narrows toward its true thickness. That direction is
                // the safe one -- refinement REMOVES the excess rock, which keeps every pass
                // monotone exactly as the under-carve rule requires, and the bench sharpens
                // while the player stands there like everything else does.
                float band = Math.Max(BenchThickM, stepM) * 0.5f;
                if (Math.Abs(depth - snapped) <= band)
                {
                    // A bench is not continuous -- real ones are cut away in places by later
                    // flow and collapse. A slow hash along the passage breaks them up so they
                    // read as remnants rather than as shelves someone installed.
                    float gap = CaveNoise.Noise3(seed ^ 0x51d0ac3b,
                                    rel.X / 26f, rel.Y / 26f, rel.Z / 26f);
                    if (gap < -0.35f) return false;          // this stretch was removed
                    Left++;
                    return true;
                }
            }
            return false;
        }
    }
}
