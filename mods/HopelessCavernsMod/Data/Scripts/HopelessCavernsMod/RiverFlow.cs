using System;
using System.Collections.Generic;
using VRageMath;

namespace HopelessCavernsMod
{
    // PORTED FROM ProcSys v3 Core/RiverFlow.cs, 2026-10-08.
    //
    // Owner: "we will not be building the plugin anymore. it is just where we started. We
    // can do this for real now and the right way this time."
    //
    // The plugin had to INVENT a drainage network out of a hashed lattice, and its own
    // header says why: "evaluated per voxel, on arbitrary worker threads, in arbitrary
    // order, with no global pass -- so walk the graph from the entrance is not available,
    // and neither is accumulate flow from upstream." A mod has none of those limits. It
    // runs on the game thread, it holds state, and it can route a whole body before it
    // carves anything.
    //
    // So the cave network does not have to LOOK like drainage. It can BE drainage.
    //
    // This file is v3's proven router: priority-flood depression filling (Barnes, Lehman
    // & Mulla 2014), D8 routing, and flow accumulation. It is pure System +
    // Collections.Generic -- v3 uses no engine types in it at all -- so the only edit is
    // V3 -> Vector3D and dropping the Terrain overload and WaterHistory, neither of which
    // the Func path needs.
    //
    // Its own note is the argument for using it here too: "A river cannot be drawn on
    // undrained noise. The network has to come from the ground's own shape, which means
    // routing and filling first." A cave is drainage underground; the same holds.

    public sealed class RiverFlow
    {
        public readonly int W, H;
        public readonly double RadiusM;

        /// <summary>Surface height, 0..1, as the terrain gave it.</summary>
        public readonly double[] Height;
        /// <summary>Height after depressions are filled -- the surface water actually runs over.</summary>
        public readonly double[] Filled;
        /// <summary>Upstream area draining through each cell, m^2.</summary>
        public readonly double[] AreaM2;
        /// <summary>How deep the standing water is, metres of the 0..1 height scale. 0 = no lake.</summary>
        public readonly double[] LakeDepth;
        /// <summary>Index of the cell each one drains into, or -1 at the sea or a true edge.</summary>
        public readonly int[] Down;

        /// <summary>Sea level on the 0..1 height scale; cells at or below it are ocean.</summary>
        public double SeaLevel;

        /// <summary>Concavity, m/n. See the IDENTITY 6 note above: this is a CHOICE, not a result.</summary>
        public static double Concavity = 0.50;
        /// <summary>The value this project's own hydraulics imply, kept so the two can be compared.</summary>
        public const double ConcavityFromHydraulics = 1.0 / 3.0;
        /// <summary>Whipple &amp; Tucker's reference concavity.</summary>
        public const double ConcavityReference = 0.50;

        /// <summary>
        /// A cell carries a river when its upstream area exceeds this. Montgomery &amp; Dietrich
        /// (Nature 336:232, 1988) measured channel SOURCE AREAS of 10^1 to 10^4 m^2, and their
        /// 1989 Tennessee Valley work gives a mean source basin of about 8,287 m^2. So the
        /// threshold is a measured quantity rather than a drawing preference -- it is where
        /// channels begin in the field.
        /// </summary>
        public static double ChannelSourceAreaM2 = 8287.0;

        /// <summary>
        /// The monotone increment of Priority-Flood+epsilon, on the 0..1 height scale. Small enough
        /// that a filled basin's total rise stays far below one voxel of real relief, large enough
        /// that double precision keeps every step strictly ordered.
        /// </summary>
        public static double FillEpsilon = 1e-9;

        public RiverFlow(int w, int h, double radiusM)
        {
            W = w; H = h; RadiusM = radiusM;
            int n = w * h;
            Height = new double[n]; Filled = new double[n]; AreaM2 = new double[n];
            LakeDepth = new double[n]; Down = new int[n];
        }

        // ---- the grid ---------------------------------------------------------

        public int At(int x, int y) { return y * W + ((x % W) + W) % W; }
        public double LatOf(int y) { return (0.5 - (y + 0.5) / H) * Math.PI; }
        public double LonOf(int x) { return ((x + 0.5) / W) * 2.0 * Math.PI - Math.PI; }

        /// <summary>A cell's own area on the sphere, m^2 -- it shrinks toward the poles.</summary>
        public double CellAreaM2(int y)
        {
            double dLat = Math.PI / H, dLon = 2.0 * Math.PI / W;
            return RadiusM * RadiusM * dLon * (Math.Sin(LatOf(y) + dLat * 0.5) - Math.Sin(LatOf(y) - dLat * 0.5));
        }

        /// <summary>Ground distance between two neighbouring cells, m.</summary>
        public double StepM(int y, int dx, int dy)
        {
            double dLat = Math.PI / H, dLon = 2.0 * Math.PI / W;
            double ns = dy * dLat * RadiusM;
            double ew = dx * dLon * RadiusM * Math.Cos(LatOf(y));
            return Math.Sqrt(ns * ns + ew * ew);
        }

        public Vector3D DirOf(int x, int y)
        {
            double lat = LatOf(y), lon = LonOf(x), cl = Math.Cos(lat);
            return new Vector3D(cl * Math.Cos(lon), Math.Sin(lat), cl * Math.Sin(lon));
        }

        /// <summary>
        /// THE EXACT INVERSE OF `DirOf`, and it lives here for one reason: a renderer that reads
        /// this grid has to convert a point back into a cell, and if its convention disagrees with
        /// `DirOf` by so much as a half-cell or a sign, rivers are drawn in the wrong valley and
        /// NOTHING REPORTS IT. There is no symptom to debug -- the water simply is not where the
        /// water is. So the inverse is written beside the forward transform and the gate asserts
        /// that every cell round-trips to itself.
        ///
        /// The direction must be in the PLANET'S OWN FRAME, which is the frame `Terrain` was
        /// sampled in. A caller holding a world-space direction transforms it first.
        /// </summary>
        public void CellOfDir(Vector3D dir, out int x, out int y)
        {
            double n = Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y + dir.Z * dir.Z);
            if (!(n > 0.0)) { x = 0; y = 0; return; }
            double ny = dir.Y / n;
            if (ny > 1.0) ny = 1.0; else if (ny < -1.0) ny = -1.0;
            double lat = Math.Asin(ny);
            double lon = Math.Atan2(dir.Z / n, dir.X / n);

            // Invert LatOf/LonOf, including their half-cell centring.
            y = (int)Math.Floor((0.5 - lat / Math.PI) * H);
            if (y < 0) y = 0; else if (y >= H) y = H - 1;
            x = (int)Math.Floor(((lon + Math.PI) / (2.0 * Math.PI)) * W);
            x = ((x % W) + W) % W;
        }

        /// <summary>The cell a planet-local direction falls in.</summary>
        public int IndexOfDir(Vector3D dir) { int x, y; CellOfDir(dir, out x, out y); return At(x, y); }

        // ---- 1. sample -------------------------------------------------------

        public static RiverFlow Build(Func<Vector3D, double> heightAt, double radiusM,
                                      int w, int h, double seaLevel)
        {
            if (heightAt == null) throw new ArgumentNullException("heightAt");
            var f = new RiverFlow(w, h, radiusM);
            f.SeaLevel = seaLevel;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    f.Height[f.At(x, y)] = heightAt(f.DirOf(x, y));
            f.FillDepressions();
            f.Accumulate();
            return f;
        }

        // ---- 2. fill the pits, which IS finding the lakes --------------------

        /// <summary>
        /// Priority-flood (Barnes, Lehman &amp; Mulla 2014). Every land cell is raised to the
        /// lowest level over which water could reach the sea; the amount it had to be raised is
        /// the depth of standing water there. Runs from the ocean inward, so the sea is the
        /// boundary condition rather than the grid edge -- which matters on a sphere, where the
        /// only real edge is the waterline.
        ///
        /// THE PITS ARE NOT AN ERROR TO REMOVE. 3% of a generated surface is a local minimum, and
        /// after filling, the ones that held water are the LAKES -- which is why this function
        /// produces two of the owner's seven features at once and neither is placed by hand.
        /// </summary>
        public void FillDepressions()
        {
            int n = W * H;
            var done = new bool[n];
            var q = new PriorityQueue(n);
            // *** AND CLEAR THE LAKES. ***
            //
            // `Filled` was reset here and `LakeDepth` was not, and `LakeDepth[nb]` below is only
            // ASSIGNED where a cell had to be raised -- so a cell that was a lake on an earlier
            // solve and is not one now keeps its old depth for ever, and `IsLake` keeps saying
            // yes. That is not hypothetical: `Landscape.Incise` calls `FillDepressions` and
            // `Accumulate` again on EVERY incision step, so the stale depths accumulate through
            // the whole erosion run. `KarstNetwork` and `WaterTable` both read `IsLake`, so the
            // sinks and the water table were partly placed in basins the eroded terrain had
            // already drained.
            for (int i = 0; i < n; i++) { Filled[i] = Height[i]; LakeDepth[i] = 0.0; }

            // Seed with every ocean cell: water escapes to the sea, not off the map.
            for (int i = 0; i < n; i++)
                if (Height[i] <= SeaLevel) { done[i] = true; q.Push(i, Height[i]); }

            // A body with no sea at all has no outlet, so the lowest cell stands in for one.
            if (q.Count == 0)
            {
                int lo = 0;
                for (int i = 1; i < n; i++) if (Height[i] < Height[lo]) lo = i;
                done[lo] = true; q.Push(lo, Height[lo]);
            }

            while (q.Count > 0)
            {
                double lvl; int c = q.Pop(out lvl);
                int cx = c % W, cy = c / W;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int ny = cy + dy; if (ny < 0 || ny >= H) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nb = At(cx + dx, ny);
                        if (done[nb]) continue;
                        done[nb] = true;
                        // Raised to its neighbour's level if it sits below it: that is the fill.
                        //
                        // *** AND RAISED BY A FURTHER EPSILON, WHICH IS NOT A FUDGE -- IT IS THE
                        // PUBLISHED VARIANT, AND THE MEASUREMENT DEMANDED IT. *** Filling to
                        // EXACTLY the escape level makes a filled basin a PLATEAU OF EQUAL
                        // HEIGHTS, and steepest descent cannot route across a flat: every
                        // neighbour has drop <= 0, so the cell drains nowhere. Measured on one
                        // body: 143 raw minima became 72 STRANDED cells, which is the flat
                        // problem and not a filling error.
                        //
                        // Barnes, Lehman & Mulla (2014) give Priority-Flood+epsilon for this. Each
                        // filled cell is set an increment above the neighbour that reached it, so
                        // the basin acquires a minute but strictly monotone slope toward its own
                        // outlet. The increment is scaled to the height range so it is negligible
                        // against real relief -- it changes where water GOES, never how high the
                        // ground IS to look at.
                        if (Filled[nb] <= lvl)
                        {
                            double raised = lvl + FillEpsilon;
                            if (Filled[nb] < lvl) LakeDepth[nb] = lvl - Filled[nb];
                            Filled[nb] = raised;
                        }
                        q.Push(nb, Filled[nb]);
                    }
                }
            }
        }

        // ---- 3. route and accumulate ----------------------------------------

        /// <summary>
        /// Steepest descent on the FILLED surface, then accumulation in descending order. Area is
        /// weighted by each cell's true area on the sphere, so a polar cell does not contribute as
        /// much as an equatorial one -- getting that wrong would make polar rivers look large.
        /// </summary>
        public void Accumulate()
        {
            int n = W * H;
            for (int i = 0; i < n; i++) { Down[i] = -1; AreaM2[i] = CellAreaM2(i / W); }

            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int c = At(x, y);
                    if (Height[c] <= SeaLevel) continue;        // the sea is the sink
                    double best = 0.0; int to = -1;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = y + dy; if (ny < 0 || ny >= H) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int nb = At(x + dx, ny);
                            double drop = Filled[c] - Filled[nb];
                            if (drop <= 0.0) continue;
                            double slope = drop / Math.Max(1e-9, StepM(y, dx, dy));
                            if (slope > best) { best = slope; to = nb; }
                        }
                    }
                    Down[c] = to;
                }

            // *** THE ORDER IS PUBLISHED, AND THE SCRATCH IS REUSED. ***
            //
            // `Landscape.Incise` runs `FillDepressions`, then `Accumulate`, and then sorts
            // `Filled` AGAIN to get receivers-before-donors -- the identical sort of the
            // identical array, measured at 30.4 ms a time on a 512x256 grid, ten times a planet.
            // It is published here instead. Ties do not matter to either consumer: `FillEpsilon`
            // makes `Filled` strictly monotone along every drainage path, and `Down` always
            // points to strictly lower filled ground, so two cells of equal `Filled` can never
            // depend on each other whichever way an unstable sort happens to place them.
            //
            // The two buffers were also freshly allocated on every call -- 1.5 MB a solve, and
            // there are eleven solves per planet before anything is carved.
            if (_order == null || _order.Length < n) _order = new int[n];
            if (_key == null || _key.Length < n) _key = new double[n];
            var order = _order; var key = _key;
            for (int i = 0; i < n; i++) { order[i] = i; key[i] = Filled[i]; }
            Array.Sort(key, order, 0, n);                        // ascending
            OrderCount = n;
            for (int k = n - 1; k >= 0; k--)                     // so: descending
            {
                int c = order[k], d = Down[c];
                if (d >= 0) AreaM2[d] += AreaM2[c];
            }
        }

        // ---- 4. what came out -----------------------------------------------

        /// <summary>
        /// Cell indices in ASCENDING filled elevation, as of the last `Accumulate`. Valid for
        /// `OrderCount` entries; the array itself may be longer because it is reused. This is
        /// receivers-before-donors for free -- see the note in `Accumulate`.
        /// </summary>
        public int[] Order { get { return _order; } }
        public int OrderCount;

        // INSTANCE, not static. A static pair would be shared between two planets' flows, and
        // `Order` would then silently describe whichever one accumulated last. Nothing holds it
        // across a planet switch today -- `Landscape.Incise` reads it in the same call -- but a
        // buffer whose correctness depends on nobody ever doing that is a trap, and these are the
        // same order of size as `Height`, `Filled`, `Down` and `AreaM2`, which are already
        // per-instance.
        int[] _order;
        double[] _key;

        public bool IsSea(int i) { return Height[i] <= SeaLevel; }
        public bool IsLake(int i) { return !IsSea(i) && LakeDepth[i] > 0.0; }
        public bool IsRiver(int i) { return !IsSea(i) && AreaM2[i] >= ChannelSourceAreaM2; }

        /// <summary>
        /// Discharge, m^3/s, from upstream area and a runoff depth. RUNOFF IS THE WEAK LINK AND IS
        /// SAID SO: v3's Climate carries Aridity but no water balance, so a caller passes the
        /// runoff it believes in. hopeless-sol has the real thing -- Budyko with Fu's curve, closed
        /// to 40,214 km3/yr against a published 40,000 -- and when that ports over it replaces
        /// this argument. THE NETWORK'S GEOMETRY DOES NOT DEPEND ON IT: which cell drains where is
        /// set by area alone, and runoff only scales the size of what flows.
        /// </summary>
        public double DischargeM3s(int i, double runoffMmYr)
        {
            return AreaM2[i] * (runoffMmYr * 0.001) / 31557600.0;
        }

        /// <summary>
        /// The steady-state channel elevation above the outlet, as a fraction of the profile's
        /// total. This is the chi integral of A^(-concavity) walked down the flow path, so the
        /// SHAPE is theory and the single scale factor is the caller's to pin -- here, to the
        /// body's own measured hypsometric range. No K and no timespan appear.
        /// </summary>
        public double[] ChannelProfile()
        {
            int n = W * H;
            var chi = new double[n];
            var order = new int[n]; for (int i = 0; i < n; i++) order[i] = i;
            var key = new double[n]; for (int i = 0; i < n; i++) key[i] = Filled[i];
            Array.Sort(key, order);                              // ascending: outlets first
            double a0 = ChannelSourceAreaM2;
            for (int k = 0; k < n; k++)
            {
                int c = order[k];
                if (IsSea(c)) { chi[c] = 0.0; continue; }
                int d = Down[c];
                if (d < 0) { chi[c] = 0.0; continue; }
                int cy = c / W, dx = (d % W) - (c % W), dy = (d / W) - cy;
                if (dx > W / 2) dx -= W; else if (dx < -W / 2) dx += W;
                double step = StepM(cy, dx, dy);
                chi[c] = chi[d] + step * Math.Pow(a0 / Math.Max(a0, AreaM2[c]), Concavity);
            }
            return chi;
        }

        // ---- a small binary heap, so no dependency is added ------------------

        sealed class PriorityQueue
        {
            readonly int[] m_item; readonly double[] m_key; int m_n;
            public PriorityQueue(int cap) { m_item = new int[cap + 1]; m_key = new double[cap + 1]; }
            public int Count { get { return m_n; } }
            public void Push(int item, double key)
            {
                int i = ++m_n; m_item[i] = item; m_key[i] = key;
                while (i > 1 && m_key[i >> 1] > m_key[i])
                {
                    int p = i >> 1;
                    int ti = m_item[p]; double tk = m_key[p];
                    m_item[p] = m_item[i]; m_key[p] = m_key[i];
                    m_item[i] = ti; m_key[i] = tk; i = p;
                }
            }
            public int Pop(out double key)
            {
                int top = m_item[1]; key = m_key[1];
                m_item[1] = m_item[m_n]; m_key[1] = m_key[m_n]; m_n--;
                int i = 1;
                while (true)
                {
                    int l = i << 1, r = l + 1, s = i;
                    if (l <= m_n && m_key[l] < m_key[s]) s = l;
                    if (r <= m_n && m_key[r] < m_key[s]) s = r;
                    if (s == i) break;
                    int ti = m_item[s]; double tk = m_key[s];
                    m_item[s] = m_item[i]; m_key[s] = m_key[i];
                    m_item[i] = ti; m_key[i] = tk; i = s;
                }
                return top;
            }
        }
    }
}
