using System;
using System.Collections.Generic;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** WHERE WATER GOES UNDERGROUND, AND WHERE IT COMES BACK OUT. ***
    ///
    /// This is the piece that makes a cave a cave rather than a shape: a system that STARTS
    /// somewhere for a reason and ENDS somewhere for a reason.
    ///
    /// *** WHAT THE FIRST VERSION OF THIS FILE GOT WRONG, KEPT HERE SO IT IS NOT REPEATED. ***
    ///
    /// Its header said "A sink is not placed; it is where a routed stream meets soluble rock" and
    /// then its body read `soluble[i] = CaveWall.MouthCountry(...) > 0.5f` -- the very noise patch
    /// it claimed to be replacing. Three defects followed, and all three were the same mistake in
    /// different clothes: a number used without checking what it was answerable to.
    ///
    ///   1. SOLUBILITY FROM NOISE. Fixed by asking `Lithology`, which puts carbonate on a
    ///      submerged tropical shelf and measures 12.0% outcrop against the real ~12% karst share.
    ///
    ///   2. `MinSinkAreaM2 = 250000.0`. Palmer's real cave catchments are **3.5 km2**
    ///      (Onesquethaw), **>=35 km2** (Blue Spring) and **~65 km2** (Brush Creek, peak discharge
    ///      ~30 m3/s). 0.25 km2 is 14x below the smallest of them -- AND it was below the area of
    ///      ONE CELL of the routing grid (~1.6e6 m2 at 256x128 on a 60 km body), so it could never
    ///      reject anything. Measured result: **3825 sinks on one planet** -- a colander. A
    ///      threshold smaller than one sample of the thing it filters is not a threshold. Now it
    ///      is Palmer's 3.5 km2 with a floor of several cells, and the grid reports when it is too
    ///      coarse to resolve that instead of quietly returning a wrong answer.
    ///
    ///   3. HEIGHT UNITS ASSUMED. The spring walk read
    ///      `(startH - Filled[i]) * planetRadiusM`, i.e. it assumed RiverFlow's height unit was a
    ///      fraction of the planet radius. RiverFlow stores whatever the caller's `heightAt`
    ///      returned -- its units are the CALLER's. With a 0..1 relief field that made every drop
    ///      read as tens of kilometres, so the first step always passed the water-table test and
    ///      every spring landed on top of its own sink. That is why the first run reported
    ///      **springs == sinks exactly**: not a coincidence, a unit error. The scale is now an
    ///      argument, and an un-set scale is a thrown argument rather than a silent guess.
    ///
    /// Built on RiverFlow's routed surface: `AreaM2` is real upstream drainage area and `Down` is
    /// the actual flow graph, both from a priority-flood fill over the body's own shape.
    ///
    /// *** WHAT IS DELIBERATELY NOT INHERITED FROM THE CODE THAT WAS PORTED. ***
    ///
    /// RiverFlow's channel threshold is Montgomery and Dietrich's measured source area for
    /// SURFACE streams. That is the right number for "is there a stream here" and the wrong one
    /// for "does that stream sink", which is a question about rock: a trickle on limestone sinks
    /// and a river on granite does not. So routed flow decides WHICH streams matter and
    /// `Lithology` decides WHETHER they go under. Its `Concavity = 0.50` is flagged in its own
    /// comment as "a CHOICE, not a result", so it is not treated as a measurement here either.
    ///
    /// *** AND NOT CARVEKIT'S PATTERN EITHER. ***
    /// Carvekit's fields are named real places -- Uluru, Grand Canyon, Bryce. That is
    /// landform-as-replica, and the governing spec asks for the opposite: "Simulate processes,
    /// not shapes. The features then appear on their own and sit in the right places."
    /// </summary>
    public sealed class KarstNetwork
    {
        /// <summary>A place where surface drainage goes underground: a ponor or swallet.</summary>
        public struct Sink
        {
            public Vector3D Dir;        // unit direction from the planet centre
            public double   AreaM2;     // upstream catchment feeding it
            public double   SurfaceR;   // local surface radius here, metres
            public int      Cell;       // routing-grid index
            public int      Spring;     // index into Springs, or -1
        }

        /// <summary>A resurgence: where the system discharges, at or near the water table.</summary>
        public struct Spring
        {
            public Vector3D Dir;
            public double   AreaM2;     // catchment it drains, summed over every sink that feeds it
            public double   SurfaceR;
            public int      Cell;
            public int      Feeders;    // how many sinks resurge here
            public bool     Overflow;   // true = a higher outlet, dry in perpetual summer
        }

        public readonly List<Sink>   Sinks   = new List<Sink>();
        public readonly List<Spring> Springs = new List<Spring>();

        /// <summary>Set when the routing grid is too coarse for Palmer's smallest real catchment.</summary>
        public bool GridTooCoarse;

        /// <summary>
        /// Set when `heightToMetres` was not stated. This is a FLAG and not a throw for two
        /// reasons: `System.ArgumentOutOfRangeException` is DENIED by the Mod API whitelist (the
        /// gate caught the first attempt), and a throw out of a generation pass takes the whole
        /// session component with it. A build that cannot trust its units reports so and produces
        /// nothing, which leaves the caller's existing caves alone.
        /// </summary>
        public bool BadUnits;
        public double EffectiveMinCatchmentM2;

        /// <summary>
        /// Palmer's smallest measured cave catchment: Onesquethaw Cave, **3.5 km2**. Blue Spring
        /// is >=35 km2 and Brush Creek ~65 km2. A stream with less than this behind it is a
        /// stream, not a cave system.
        /// </summary>
        public static double PalmerMinCatchmentM2 = 3.5e6;

        /// <summary>
        /// A catchment has to contain cells to BE a catchment. Below this many, the grid cannot
        /// tell a catchment from a single cell and the area threshold stops filtering -- which is
        /// exactly how the first version produced 3825 sinks.
        /// </summary>
        public static int MinCatchmentCells = 4;

        /// <summary>
        /// Find the sinks and their resurgences.
        ///
        /// `heightToMetres` converts RiverFlow's height unit into metres. There is no default:
        /// assuming one is what broke the first version.
        /// </summary>
        public void Build(RiverFlow flow, Lithology lith, double meanSurfaceR, double heightToMetres,
                          double waterTableM)
        {
            Sinks.Clear(); Springs.Clear();
            GridTooCoarse = false;
            BadUnits = false;
            if (flow == null || lith == null) return;
            if (heightToMetres <= 0.0) { BadUnits = true; return; }

            int n = flow.W * flow.H;

            // The threshold, derived: Palmer's smallest real catchment, but never below what the
            // grid can actually resolve.
            double cellArea = flow.CellAreaM2(flow.H / 2);
            double minArea = PalmerMinCatchmentM2;
            double floorArea = MinCatchmentCells * cellArea;
            if (floorArea > minArea) { minArea = floorArea; GridTooCoarse = true; }
            EffectiveMinCatchmentM2 = minArea;

            // Surface radius and solubility per cell, once.
            var surfR = new double[n];
            var soluble = new bool[n];
            for (int y = 0; y < flow.H; y++)
                for (int x = 0; x < flow.W; x++)
                {
                    int i = flow.At(x, y);
                    var d = flow.DirOf(x, y);
                    double sr = meanSurfaceR + flow.Height[i] * heightToMetres;
                    surfR[i] = sr;
                    var u = new Vector3((float)d.X, (float)d.Y, (float)d.Z);
                    // Two metres in, so this is the rock the stream bed is cut into rather than
                    // the air above it.
                    soluble[i] = lith.IsSoluble((float)(sr - 2.0), ref u);
                }

            // ---- SINKS: the upstream edge of soluble ground that carries real flow ----
            for (int y = 0; y < flow.H; y++)
                for (int x = 0; x < flow.W; x++)
                {
                    int i = flow.At(x, y);
                    if (!soluble[i]) continue;
                    if (flow.AreaM2[i] < minArea) continue;
                    if (flow.Height[i] <= flow.SeaLevel) continue;      // already at the sea
                    if (flow.LakeDepth[i] > 0.0) continue;              // under a lake: not an entrance

                    // If a cell draining INTO this one is also soluble and carries flow, the
                    // water already went under up there and this is more of the same conduit,
                    // not a separate entrance.
                    bool edge = true;
                    for (int dy = -1; dy <= 1 && edge; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int yy = y + dy; if (yy < 0 || yy >= flow.H) continue;
                            int j = flow.At(x + dx, yy);
                            if (flow.Down[j] != i) continue;
                            if (soluble[j] && flow.AreaM2[j] >= minArea) { edge = false; break; }
                        }
                    if (!edge) continue;

                    var dir = flow.DirOf(x, y);
                    var sk = new Sink();
                    sk.Dir = dir; sk.AreaM2 = flow.AreaM2[i]; sk.SurfaceR = surfR[i];
                    sk.Cell = i; sk.Spring = -1;
                    Sinks.Add(sk);
                }

            // ---- SPRINGS: BASE LEVEL, not "N metres below the sink" ----
            //
            // *** THE CIRCULARITY THIS REPLACES, AND THE MEASUREMENT THAT EXPOSED IT. ***
            //
            // The previous rule walked the surface downstream until the drop exceeded the
            // water-table depth and called that a spring. That is a GUESS at a discharge point,
            // not a derivation of one -- and `WaterTable` is then built FROM those springs, so the
            // two were circular. The measurement was unambiguous: at 2 m/km the table came out a
            // median **56 m below the ground at its own spring cells**, and the spring population
            // split **13 underflow against 445 overflow** -- inverted, since real karst is mostly
            // perennial underflow springs with a few overflow springs above them. Springs defined
            // the table and the table then declared 97% of the springs wrong.
            //
            // The physical rule is BASE LEVEL. The source: *"Underflow springs usually sit near
            // the elevation of a nearby base-level stream, where hydraulic heads are lowest"*, and
            // base level is *"the lowest point to which water can drain."* So a basin's spring is
            // the LOWEST point its water can reach along the drainage network -- not a fixed drop
            // below the sink. Anchored there, every spring IS a local base level, the table meets
            // the ground at it by construction, and the circularity is gone.
            //
            // The higher outlet the old rule used to find is not discarded: it is an OVERFLOW
            // spring, *"slightly higher... seasonal or intermittent, most active during peak
            // flows"*. In perpetual summer it carries no water, so it is flagged `Overflow` and
            // kept as a DRY ENTRANCE -- a resurgence mouth at the foot of a hill, which is how
            // most real caves are actually entered.
            //
            // Several sinks can and do resurge at ONE spring -- that is a karst drainage basin --
            // so springs are merged by cell and their catchments summed.
            var byCell = new Dictionary<int, int>();
            for (int s = 0; s < Sinks.Count; s++)
            {
                var sk = Sinks[s];
                int i = sk.Cell;
                double startH = flow.Height[i];

                // Walk the whole downstream path to the sea or a lake, remembering (a) the LOWEST
                // cell reached -- that is base level and the real spring -- and (b) the first cell
                // a full water-table depth below the sink, which is the overflow outlet.
                int lowest = i, overflow = -1, guard = 0;
                int cur = i;
                while (cur >= 0 && guard++ < 100000)
                {
                    if (flow.Height[cur] < flow.Height[lowest]) lowest = cur;
                    if (overflow < 0 && (startH - flow.Height[cur]) * heightToMetres >= waterTableM)
                        overflow = cur;
                    if (flow.Height[cur] <= flow.SeaLevel) break;      // the sea is base level
                    if (flow.LakeDepth[cur] > 0.0) break;              // a lake is a local base level
                    int nx = flow.Down[cur];
                    if (nx < 0 || nx == cur) break;
                    cur = nx;
                }

                int si = AddOrMerge(flow, surfR, byCell, lowest, sk.AreaM2, false);
                sk.Spring = si; Sinks[s] = sk;

                // The higher outlet, where it is a different cell: a dry overflow entrance.
                if (overflow >= 0 && overflow != lowest)
                    AddOrMerge(flow, surfR, byCell, overflow, 0.0, true);
            }
        }

        /// <summary>Merge a spring at a cell, summing catchment. Overflow never overrides underflow.</summary>
        private int AddOrMerge(RiverFlow flow, double[] surfR, Dictionary<int, int> byCell,
                               int cell, double areaM2, bool overflow)
        {
            int si;
            if (!byCell.TryGetValue(cell, out si))
            {
                int px = cell % flow.W, py = cell / flow.W;
                var sp = new Spring();
                sp.Dir = flow.DirOf(px, py); sp.AreaM2 = 0.0; sp.SurfaceR = surfR[cell];
                sp.Cell = cell; sp.Feeders = 0; sp.Overflow = overflow;
                si = Springs.Count; Springs.Add(sp); byCell[cell] = si;
            }
            var spr = Springs[si];
            spr.AreaM2 += areaM2;
            if (!overflow) { spr.Feeders++; spr.Overflow = false; }   // a real feeder wins
            Springs[si] = spr;
            return si;
        }

        /// <summary>Springs that actually carry water in perpetual summer.</summary>
        public int UnderflowCount
        {
            get { int n = 0; for (int i = 0; i < Springs.Count; i++) if (!Springs[i].Overflow) n++; return n; }
        }

        /// <summary>
        /// The direction of the nearest sink to a point, within `withinRad` radians of arc.
        /// This is what `CaveFlora` needs for its line-of-sight test: deep-zone algae grows only
        /// on surfaces facing the way out, and the way out is a sink.
        /// </summary>
        public bool NearestSinkDir(Vector3D fromDir, double withinRad, out Vector3D sinkDir)
        {
            sinkDir = default(Vector3D);
            double best = Math.Cos(withinRad), bestDot = -2.0;
            int bi = -1;
            for (int i = 0; i < Sinks.Count; i++)
            {
                double dot = Sinks[i].Dir.X * fromDir.X + Sinks[i].Dir.Y * fromDir.Y + Sinks[i].Dir.Z * fromDir.Z;
                if (dot < best) continue;
                if (dot > bestDot) { bestDot = dot; bi = i; }
            }
            if (bi < 0) return false;
            sinkDir = Sinks[bi].Dir;
            return true;
        }
    }
}
