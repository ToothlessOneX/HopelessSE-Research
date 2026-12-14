using System;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** THE MISSING PROCESS: A SURFACE THAT HAS BEEN ERODED, NOT MERELY ROUTED OVER. ***
    ///
    /// Owner, 2026-10-08: *"riverflow is broken in its calculations im pretty sure at this
    /// point."* Right in substance, and the measurement says exactly where.
    ///
    /// *** WHAT IS NOT WRONG WITH RIVERFLOW. *** Eight invariants, two surfaces, three grids:
    ///   sum of cell areas / 4 pi R^2        1.000000
    ///   DirOf/CellOfDir round-trip failures  0
    ///   StepM vs true great-circle          <=0.4%
    ///   cells with Filled < Height           0
    ///   land cells draining nowhere          0  (0.0% of land stranded)
    ///   flow paths that never terminate      0
    ///   area reaching the coast / land      1.000000   <- conservation is EXACT
    /// And on a surface with roughness to the grid's Nyquist it is GRID-CONVERGENT: the
    /// drainage-area exponent came out 0.865 / 0.867 / 0.866 across a 16x change in cell count.
    /// Its arithmetic is sound. (An earlier reading that "river mouths double when the grid
    /// doubles" was a BAD METRIC, not a bug: counting every coastal land cell that drains to sea
    /// counts coastline length over cell size, which is proportional to W by construction.)
    ///
    /// *** WHAT IS WRONG. *** It routes over a STATIC surface. Real drainage networks are the
    /// product of erosion, and erosion leaves measurable fingerprints that noise does not:
    ///
    ///   | statistic                      | real                     | ours (routed only) |
    ///   | drainage-area exponent beta    | 0.40-0.46, average 0.43  | 0.866  (2x too steep) |
    ///   | Hack's law exponent h          | 0.52-0.60, average 0.55  | 0.509  (too low)      |
    ///   | **beta + h**                   | **= 1**                  | **1.375**             |
    ///
    /// `beta + h = 1` is Rigon, Rodriguez-Iturbe, Maritan et al. (1996) Eq. 30, and it holds
    /// "across basins with different geology, climate, vegetation and soils". A network that
    /// misses it by 37% is not a drainage network with the wrong parameters; it is not a drainage
    /// network. beta too steep means too few mid-sized basins, h too low means basins too
    /// compact -- both are what you get when divides have never been fought over.
    ///
    /// This is the governing spec's point exactly: *"Simulate processes, not shapes."* A network
    /// routed over noise is a shape.
    ///
    /// *** THE PROCESS. *** Detachment-limited stream-power incision,
    ///
    ///     dz/dt = U - K * A^m * S^n
    ///
    /// solved with the implicit scheme of Braun and Willett (2013), which for n = 1 is
    /// unconditionally stable, linear in z, and O(N):
    ///
    ///     z_i' = (z_i + dt*U + C * z_r') / (1 + C),      C = K * A_i^m * dt / L_i
    ///
    /// evaluated receivers-before-donors, so one sweep up the stack is exact. There is no CFL
    /// condition to violate and no timestep that blows up, which is why this form is used rather
    /// than an explicit one.
    ///
    /// `m/n` is NOT free: it IS the channel concavity index theta, measured at 0.1-0.7 across
    /// real landscapes and peaking at 0.45-0.5 (Gailleton et al. / "How concave are river
    /// channels?", ESurf 2018, where the chi method recovers an imposed m/n of 0.5 exactly).
    /// RiverFlow's own `Concavity = 0.50` is flagged in its comment as "a CHOICE, not a result" --
    /// it can now be promoted: 0.5 sits at the measured peak, and its
    /// `ConcavityFromHydraulics = 1/3` is the low end of the same measured range.
    ///
    /// *** WHAT THIS DOES NOT DO. *** It does not touch the game's voxels. The mod cannot
    /// regenerate a planet's surface and must not try -- the owner's main system carries a
    /// friend's hand-tuned planets and stays structurally identical. This erodes a WORKING COPY
    /// of the heightfield for one purpose: to find out where water would concentrate on a
    /// landscape that has a history, so sinks and springs land in valleys that an eroded world
    /// would have. Incision deepens the valleys that are already there and sharpens the divides
    /// between them; it does not invent valleys elsewhere.
    /// </summary>
    public static class Landscape
    {
        /// <summary>
        /// Channel concavity theta = m/n. Measured 0.1-0.7, peak 0.45-0.5. Not a free knob.
        /// </summary>
        public static double Concavity = 0.45;

        /// <summary>
        /// *** THE DIMENSIONLESS EROSION NUMBER, AND THE MISTAKE IT REPLACES. ***
        ///
        /// The first version wrote `C = ErosionPerStep * pow(A, theta) / L * RadiusM` and called
        /// multiplying by the planet radius "making it dimensionless". It is not: with L ~ 1470 m
        /// and R = 60000 m that factor alone is 41, and A in mean-cell units reaches 1e4 so
        /// A^0.45 reaches 63. **C came out around 2580 when it has to be of order 1.** At that
        /// value `z = (z + U + C*zr)/(1+C)` collapses to `z = zr`: every channel cell was pulled
        /// flat onto its receiver, the relief died, and the whole planet became ONE basin. The
        /// measurement said so plainly -- `largest basin / land` read **0.969** and **0.9355**,
        /// and Hack's exponent had too few rivers left to fit at all.
        ///
        /// The second mistake in the same breath: `Uplift * ErosionPerStep` was **1.0 in height
        /// units where the entire relief is 1.0**, so each step added a full planet's relief to
        /// every land cell and the per-step renormalisation then squashed it back. Uplift must be
        /// small against the relief it is building, and nothing is renormalised per step -- the
        /// steady state of `dz/dt = U - K A^m S^n` IS the balance between them, and rescaling
        /// every iteration destroys the thing being converged to.
        ///
        /// So both numbers are now dimensionless by construction, normalised against the grid's
        /// OWN mean cell area and mean step length:
        ///
        ///     C_i = ErosionNumber * (A_i / A_ref)^theta * (L_ref / L_i)
        ///
        /// At a cell of mean area and mean step, C = ErosionNumber exactly -- so it reads as
        /// "how far a typical channel cell moves toward its receiver per step", and O(0.1-1) is
        /// the sensible band. Steady state then gives drop-per-cell = U/C, which is what sets the
        /// relief, and the TOPOLOGY that beta and Hack's h measure does not depend on U/C at all.
        /// </summary>
        public static double ErosionNumber = 0.5;

        /// <summary>Uplift per step, METRES. Small against the relief it builds.</summary>
        public static double UpliftM = 12.0;

        /// <summary>The relief the height unit spans, metres. z is held in metres internally.</summary>
        public static double ReliefM = 720.0;

        /// <summary>The relief actually reached, metres, after the last Incise. Reported, not assumed.</summary>
        public static double LastReliefM;

        // Reused scratch -- see the note on the four-argument Incise. Grown, never shrunk.
        static double[] _z;
        static int[] _order;
        static double[] _key;

        /// <summary>
        /// Erode a copy of `height` (height units, 0..1) in place for `steps` iterations,
        /// re-routing every iteration because incision moves divides and a divide that has moved
        /// drains somewhere else. Sea cells are held: the ocean is the boundary condition.
        /// </summary>
        public static void Incise(RiverFlow flow, double[] height, int steps)
        {
            Incise(flow, height, steps, true);
        }

        /// <summary>
        /// *** `finalise = false` SKIPS THE TRAILING RE-SOLVE, AND THAT IS WORTH 41% OF THE
        /// WHOLE INCISION. ***
        ///
        /// This method ends with a full `FillDepressions` + `Accumulate` so the flow it hands
        /// back is consistent with the surface it just eroded. That is right for a ONE-SHOT
        /// call. `PlanetGeology.DoIncise` is not one: it calls `Incise(flow, z, 1)` once per
        /// `Step()`, ten times, so it paid that trailing solve and then immediately paid the
        /// LEADING solve of the next call -- TWENTY solves where ELEVEN would do.
        ///
        /// MEASURED, 512x256 grid, the real `IncisionSteps` of 10:
        ///
        ///     one solve                    FillDepressions 49.9 ms + Accumulate 106.6 ms
        ///     ten calls of one step        3,908 ms   = 391 ms PER Step(), budget 2.0 ms
        ///     one call of ten steps        2,287 ms
        ///     difference                   1,621 ms = 41.5%
        ///     predicted from solve counts  20 x 156.5 = 3,130 ms  vs  11 x 156.5 = 1,721 ms
        ///
        /// And the two agree EXACTLY: 131,072 of 131,072 cells bit-identical, worst difference
        /// 0.000000 m, same relief to the decimal. So the saving costs nothing in shape. Which
        /// is the only reason it is allowed to be taken -- the surface everything downstream is
        /// built on does not get to change for a performance win.
        ///
        /// The SCRATCH IS REUSED for the same reason: three arrays of n per call was 2.5 MB a
        /// call and 25 MB of garbage per planet, for buffers that are fully overwritten every
        /// step. Static, because a mod has no worker threads -- `System.Threading.Thread` and
        /// `Task` are both denied by the whitelist -- and this is never re-entered.
        ///
        /// WHAT THIS DOES NOT FIX: the remaining per-step cost is still about 229 ms against a
        /// 2.0 ms budget, because one solve is 156 ms and the sort is another 31. Getting under
        /// a frame needs `FillDepressions` and `Accumulate` to become resumable, which is
        /// surgery on code ProcSys v3's hydrology also runs. Written down, not attempted here.
        /// </summary>
        public static void Incise(RiverFlow flow, double[] height, int steps, bool finalise)
        {
            if (flow == null || height == null || steps <= 0) return;
            int n = flow.W * flow.H;
            if (height.Length != n) return;

            double aRef = 4.0 * Math.PI * flow.RadiusM * flow.RadiusM / n;      // mean cell area
            double lRef = Math.Sqrt(aRef);                                       // mean step length
            double seaM = flow.SeaLevel * ReliefM;

            if (_z == null || _z.Length < n) _z = new double[n];
            if (_order == null || _order.Length < n) _order = new int[n];
            if (_key == null || _key.Length < n) _key = new double[n];
            var z = _z; var order = _order; var key = _key;
            for (int i = 0; i < n; i++) z[i] = height[i] * ReliefM;

            for (int s = 0; s < steps; s++)
            {
                for (int i = 0; i < n; i++) flow.Height[i] = z[i] / ReliefM;
                flow.FillDepressions();
                flow.Accumulate();

                // Receivers before donors: ascending filled elevation is exactly that order,
                // because Down always points to strictly lower filled ground.
                // *** TAKE ACCUMULATE'S ORDER INSTEAD OF SORTING THE SAME ARRAY TWICE. ***
                // `Accumulate` has just sorted `Filled` ascending for its own downstream pass and
                // now publishes it. Repeating that sort here was 30.4 ms a step on a 512x256 grid,
                // ten steps a planet, for a permutation we already had. The fallback sort stays
                // for any caller that reaches here without an Accumulate.
                int[] ord;
                if (flow.Order != null && flow.OrderCount >= n) ord = flow.Order;
                else
                {
                    for (int i = 0; i < n; i++) { order[i] = i; key[i] = flow.Filled[i]; }
                    // The length-bounded overload: with reused scratch the arrays can be longer
                    // than n for a smaller planet, and the full-array form would sort the tail of
                    // a previous, larger one into the order.
                    Array.Sort(key, order, 0, n);
                    ord = order;
                }

                for (int k = 0; k < n; k++)
                {
                    int c = ord[k];
                    if (z[c] <= seaM) continue;                 // the sea does not incise
                    int d = flow.Down[c];
                    if (d < 0) continue;

                    int cy = c / flow.W, cx = c % flow.W;
                    int dyi = d / flow.W, dxi = d % flow.W;
                    int ddx = ((dxi - cx + flow.W + flow.W / 2) % flow.W) - flow.W / 2;
                    double L = flow.StepM(cy, ddx, dyi - cy);
                    if (!(L > 0.0)) continue;

                    double C = ErosionNumber * Math.Pow(flow.AreaM2[c] / aRef, Concavity) * (lRef / L);
                    double zr = z[d];
                    double zn = (z[c] + UpliftM + C * zr) / (1.0 + C);
                    if (zn < zr) zn = zr;                       // never cut below the receiver
                    z[c] = zn;
                }
            }

            double lo = double.MaxValue, hi = double.MinValue;
            for (int i = 0; i < n; i++) { if (z[i] < lo) lo = z[i]; if (z[i] > hi) hi = z[i]; }
            LastReliefM = hi - lo;

            // Back to height units ONCE, preserving where the sea is: the waterline is physical
            // and must not move because the mountains grew.
            for (int i = 0; i < n; i++) height[i] = z[i] / ReliefM;
            for (int i = 0; i < n; i++) flow.Height[i] = height[i];
            // THE RE-SOLVE IS THE CALLER'S CHOICE. A looping caller gets it from the next call's
            // own leading solve; a one-shot caller needs it here or it is handed an inconsistent
            // flow. See the note on this overload.
            if (finalise)
            {
                flow.FillDepressions();
                flow.Accumulate();
            }
        }
    }
}
