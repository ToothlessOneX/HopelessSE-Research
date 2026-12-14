// WHERE LIQUID ACTUALLY SITS ON A WORLD.
//
// Water Mod gives a planet ONE spherical surface at one radius. For an ocean
// that is not a compromise, it is correct: a sea surface is an equipotential,
// and an equipotential is a sphere to first order. Earth's oceans really are
// "one set height around the planet".
//
// What a single sphere cannot do is a LAKE. The Caspian sits 28 m below sea
// level in a basin that never reaches the sea; Titicaca sits 3812 m above it;
// Titan's Kraken Mare is methane in a polar depression. Raise the sphere to
// reach a mountain lake and you drown the continents; leave it at sea level and
// every inland water on every world is simply missing.
//
// THE INSIGHT THAT MAKES THIS TRACTABLE: A LAKE'S LEVEL IS NOT A SETTING.
// A depression fills until it overflows, and then stops. Its surface sits at
// its SPILL POINT -- the lowest elevation on the rim around it, the pass the
// water would escape through. That is a fact about the terrain, computable from
// the heightmap alone. Nobody has to place a lake or choose its height: fill
// every depression to its own spill point and the lakes that should exist
// appear, at the levels they should have, including on worlds nobody has
// surveyed.
//
// THE ALGORITHM is the priority-flood of Barnes, Lehman and Mulla (2014),
// which is the standard tool in terrain hydrology. Walk outward from the
// world's outlets in order of increasing elevation, always taking the lowest
// frontier cell first. When that walk reaches a cell lower than the level it
// arrived at, that cell is under water, and the arriving level IS the spill
// point -- because the frontier is processed in elevation order, the first
// route to reach a basin is necessarily the lowest one over its rim.
//
// One pass therefore produces: the ocean, every lake, every lake's own level,
// and the depth at every point. O(n log n), no iteration, no tuning.
//
// Nothing here knows what the liquid IS. Water, methane and lava behave the
// same under gravity, and the ProcSys v3 plugin defines all three (its Plugin/Water.cs:
// ProcSys_Water, ProcSys_Methane, ProcSys_Volcanic). The caller says which.
using System;
using System.Collections.Generic;

namespace HopelessFathom
{
    public static class Hydro
    {
        /// <summary>A cell's liquid level and what kind of body of liquid it belongs to.</summary>
        public struct Cell
        {
            /// <summary>Surface elevation of the liquid here; equals terrain when dry.</summary>
            public double Level;
            /// <summary>Which body of liquid: 0 dry, 1 the ocean, 2+ a numbered lake.</summary>
            public int Body;
            public bool Wet { get { return Body != 0; } }
        }

        struct Node : IComparable<Node>
        {
            public double Level; public int Index; public long Seq;
            public int CompareTo(Node o)
            {
                if (Level != o.Level) return Level.CompareTo(o.Level);
                return Seq.CompareTo(o.Seq);      // ties broken by insertion: deterministic
            }
        }

        /// <summary>
        /// A binary heap. Written out rather than taken from the framework
        /// because SortedSet and PriorityQueue are not on the .NET the game
        /// runs, and a Mono-only collection is a TypeLoadException the first
        /// time this method is jitted -- this codebase learned that one the hard way.
        /// </summary>
        sealed class Heap
        {
            readonly List<Node> a = new List<Node>();
            public int Count { get { return a.Count; } }
            public void Push(Node n)
            {
                a.Add(n);
                int i = a.Count - 1;
                while (i > 0)
                {
                    int p = (i - 1) >> 1;
                    if (a[p].CompareTo(a[i]) <= 0) break;
                    var t = a[p]; a[p] = a[i]; a[i] = t; i = p;
                }
            }
            public Node Pop()
            {
                var top = a[0];
                a[0] = a[a.Count - 1];
                a.RemoveAt(a.Count - 1);
                int i = 0, n = a.Count;
                while (true)
                {
                    int l = 2 * i + 1, r = l + 1, s = i;
                    if (l < n && a[l].CompareTo(a[s]) < 0) s = l;
                    if (r < n && a[r].CompareTo(a[s]) < 0) s = r;
                    if (s == i) break;
                    var t = a[s]; a[s] = a[i]; a[i] = t; i = s;
                }
                return top;
            }
        }

        /// <summary>
        /// Flood a heightmap. <paramref name="seaLevel"/> is the elevation the
        /// open ocean stands at; pass double.NegativeInfinity for a world with no
        /// sea, where only closed depressions hold liquid.
        ///
        /// <paramref name="wrapX"/> wraps the left and right edges, which a
        /// cylindrical lat/lon map needs and a single cube face does not. The
        /// top and bottom rows are always outlets: on a lat/lon map they are the
        /// poles, and on a cube face they are the seam to the next face, where
        /// the neighbouring face carries the flood on.
        /// </summary>
        public static Cell[] Flood(double[] height, int w, int h, double seaLevel, bool wrapX)
        {
            var outp = new Cell[w * h];
            var seen = new bool[w * h];
            var heap = new Heap();
            long seq = 0;

            // The outlets: every border cell, and every cell already at or below
            // sea level, which drains to the ocean by definition.
            for (int i = 0; i < w * h; i++)
            {
                int x = i % w, y = i / w;
                bool border = (y == 0 || y == h - 1) || (!wrapX && (x == 0 || x == w - 1));
                if (!border && height[i] > seaLevel) continue;
                seen[i] = true;
                double lvl = Math.Max(height[i], seaLevel);
                outp[i].Level = lvl;
                outp[i].Body = lvl > height[i] ? 1 : 0;      // 1 = the ocean
                heap.Push(new Node { Level = lvl, Index = i, Seq = seq++ });
            }

            int nextLake = 2;
            var lakeOf = new Dictionary<int, int>();          // spill-cell index -> lake number

            while (heap.Count > 0)
            {
                var n = heap.Pop();
                int cx = n.Index % w, cy = n.Index / w;

                for (int d = 0; d < 4; d++)
                {
                    int nx = cx + (d == 0 ? 1 : d == 1 ? -1 : 0);
                    int ny = cy + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (ny < 0 || ny >= h) continue;
                    if (wrapX) { if (nx < 0) nx = w - 1; else if (nx >= w) nx = 0; }
                    else if (nx < 0 || nx >= w) continue;

                    int j = ny * w + nx;
                    if (seen[j]) continue;
                    seen[j] = true;

                    if (height[j] < n.Level)
                    {
                        // THE SPILL POINT, FOUND. This cell is lower than the
                        // lowest route that reaches it, so liquid stands here and
                        // its surface is that route's elevation -- no deeper,
                        // because it would escape, and no shallower, because it
                        // would keep filling.
                        outp[j].Level = n.Level;
                        if (n.Level <= seaLevel && seaLevel != double.NegativeInfinity)
                            outp[j].Body = 1;                         // still the ocean
                        else
                        {
                            int lake;
                            if (!lakeOf.TryGetValue(n.Index, out lake))
                            {
                                lake = outp[n.Index].Body >= 2 ? outp[n.Index].Body : nextLake++;
                                lakeOf[n.Index] = lake;
                            }
                            outp[j].Body = lake;
                        }
                        heap.Push(new Node { Level = n.Level, Index = j, Seq = seq++ });
                        // Neighbours of a flooded cell inherit its lake, so one
                        // basin is one body of liquid rather than a cell each.
                        lakeOf[j] = outp[j].Body;
                    }
                    else
                    {
                        outp[j].Level = height[j];
                        outp[j].Body = 0;
                        heap.Push(new Node { Level = height[j], Index = j, Seq = seq++ });
                    }
                }
            }
            return outp;
        }

        // ---- THE OCEAN IS WHAT CONNECTS TO THE OCEAN --------------------------
        //
        // Owner, standing rule: "remember we read coastlines and flood. we do not create a
        // sphere. that would flood inland caverns and is unwanteed."
        //
        // `Flood` above does NOT satisfy that, and it took a measurement to see it. Its outlet
        // rule is `if (!border && height[i] > seaLevel) continue` -- so EVERY cell at or below sea
        // level is seeded as body 1. Measured 2026-09-28 on a 32x32 map, a crater with a floor at
        // 0.2 inside a rim at 0.8 with sea level 0.5 and no route anywhere: the centre comes back
        // **Body 1, THE OCEAN, 0.3 deep**. That is the sphere test with extra steps, and this
        // file's own header cites the Caspian -- 28 m below sea level, never reaching the sea --
        // as the case that motivated it. Flood finds lakes ABOVE sea level and nothing else.
        //
        // AND IT IS WRITTEN FOR A MAP, NOT A GLOBE. `y == 0 || y == h - 1` are seeded as border
        // outlets: on an equirectangular world map those rows are the POLES, so water drains off
        // the top and bottom of the planet. A globe has no border at all.
        //
        // So: the ocean is the connected component of below-sea-level cells that reaches a real
        // ocean seed, and nothing else is ocean. The seed is the LARGEST such component rather
        // than the deepest cell, because "the ocean" IS the largest connected body of water --
        // Earth's covers 71% of the surface as one piece -- and a trench inside a closed basin
        // would be the deepest cell while not being the ocean.
        //
        // TOPOLOGY IS THE SPHERE'S, not the rectangle's: x wraps, and every cell of the top row
        // is adjacent to the cell half a world away in the same row, which is what going over the
        // pole means. Without that, a polar sea is cut in two by the seam.
        //
        // WHAT THIS DELIBERATELY DOES NOT DO: fill a closed basin. A priority flood would fill
        // every depression to its spill point, which is what water would do if it flowed in for
        // ever -- and the crater above would fill to its 0.8 RIM, worse than the sphere. Whether
        // an endorheic basin holds a lake is a WATER BALANCE (the Caspian does, Death Valley does
        // not, and both are below sea level), so it needs precipitation against evaporation over
        // the catchment. v3 has the climate for it; this returns dry and the gap is recorded.
        /// <summary>
        /// The ocean: cells below <paramref name="seaLevel"/> that are connected, over the sphere,
        /// to the largest such body. Everything else -- including land, and including closed
        /// basins lying below sea level -- comes back Body 0, dry.
        /// </summary>
        /// <param name="height">Equirectangular, row-major, w by h, north row first.</param>
        public static Cell[] Ocean(double[] height, int w, int h, double seaLevel)
        {
            var outp = new Cell[w * h];
            if (height == null || w < 2 || h < 2) return outp;
            var comp = new int[w * h];                 // 0 = not below sea level / unvisited
            var stack = new int[w * h];
            var nb = new int[6];
            int best = 0; double bestArea = 0.0;
            int label = 0;

            for (int start = 0; start < w * h; start++)
            {
                if (comp[start] != 0 || height[start] > seaLevel) continue;
                label++;
                int sp = 0; stack[sp++] = start; comp[start] = label;
                double area = 0.0;
                while (sp > 0)
                {
                    int i = stack[--sp];
                    int y = i / w;
                    // Area on a sphere: an equirect cell's area goes as cos(latitude).
                    double lat = (0.5 - (y + 0.5) / (double)h) * Math.PI;
                    double ca = Math.Cos(lat); if (ca < 0.0) ca = 0.0;
                    area += ca;
                    int n = Neighbours(i, w, h, nb);
                    for (int k = 0; k < n; k++)
                    {
                        int j = nb[k];
                        if (comp[j] != 0 || height[j] > seaLevel) continue;
                        comp[j] = label; stack[sp++] = j;
                    }
                }
                if (area > bestArea) { bestArea = area; best = label; }
            }

            if (best == 0) return outp;               // nothing below sea level: a dry world
            for (int i = 0; i < w * h; i++)
                if (comp[i] == best) { outp[i].Body = 1; outp[i].Level = seaLevel; }
            return outp;
        }

        /// <summary>
        /// The four neighbours of a cell on a SPHERE laid out equirectangularly. x wraps at the
        /// date line; at the top and bottom rows the "up" (or "down") neighbour is the cell half a
        /// world away in the same row, which is the cell you reach by walking over the pole.
        /// Returns how many were written.
        /// </summary>
        public static int Neighbours(int i, int w, int h, int[] into)
        {
            int x = i % w, y = i / w, n = 0;
            into[n++] = y * w + (x + 1) % w;
            into[n++] = y * w + (x + w - 1) % w;
            if (y > 0) into[n++] = (y - 1) * w + x; else into[n++] = (x + w / 2) % w;
            if (y < h - 1) into[n++] = (y + 1) * w + x; else into[n++] = (h - 1) * w + (x + w / 2) % w;
            return n;
        }

        /// <summary>Depth of liquid at a cell; zero when dry.</summary>
        public static double Depth(Cell c, double terrain)
        {
            return c.Wet ? c.Level - terrain : 0.0;
        }

        /// <summary>What fraction of the surface this flood covers.</summary>
        public static double Coverage(Cell[] cells)
        {
            int wet = 0;
            for (int i = 0; i < cells.Length; i++) if (cells[i].Wet) wet++;
            return (double)wet / cells.Length;
        }

        /// <summary>
        /// THE SEA LEVEL THAT PRODUCES A GIVEN COVERAGE.
        ///
        /// Earth's ocean covers 71% of the surface (USGS, NASA). That is the
        /// number we know; the elevation that produces it is not something to
        /// choose but something to solve for. Binary search on the heightmap's
        /// own distribution, which is exact to the resolution of the map and
        /// needs no flood pass per step.
        /// </summary>
        public static double SeaLevelForCoverage(double[] height, double coverage)
        {
            return SeaLevelForCoverage(height, coverage, null);
        }

        /// <summary>
        /// The same, with a PER-CELL AREA WEIGHT -- and on any lat/lon grid you
        /// need one.
        ///
        /// The unweighted form assumes every cell covers the same ground. A cube
        /// face is close enough to that; an equirectangular grid is not, and not
        /// by a little: at 2048x1024 a row at 85 degrees covers a twelfth of the
        /// ground a row at the equator does, yet contributes the same 2048 cells.
        /// Antarctica and the Arctic then dominate the distribution.
        ///
        /// Measured on Earth's own topography: unweighted, the 71% coverage
        /// solves to +105.7 m instead of about 0, which floods the Caspian, the
        /// Dead Sea, Lake Eyre and the Qattara Depression into one ocean and
        /// destroys the very thing a flood is for. Weighting by cos(lat) fixes it.
        ///
        /// Pass null for an already-equal-area grid.
        /// </summary>
        public static double SeaLevelForCoverage(double[] height, double coverage, double[] weight)
        {
            if (weight == null)
            {
                var a = (double[])height.Clone();
                Array.Sort(a);
                if (coverage <= 0) return a[0] - 1.0;
                if (coverage >= 1) return a[a.Length - 1];
                int k = (int)Math.Round(coverage * (a.Length - 1));
                if (k < 0) k = 0; else if (k >= a.Length) k = a.Length - 1;
                return a[k];
            }

            int n = height.Length;
            var idx = new int[n];
            for (int i = 0; i < n; i++) idx[i] = i;
            var keys = (double[])height.Clone();
            Array.Sort(keys, idx);

            double total = 0.0;
            for (int i = 0; i < n; i++) total += weight[i];
            if (total <= 0.0) return keys[0];
            if (coverage <= 0) return keys[0] - 1.0;
            if (coverage >= 1) return keys[n - 1];

            double want = coverage * total, run = 0.0;
            for (int i = 0; i < n; i++)
            {
                run += weight[idx[i]];
                if (run >= want) return keys[i];
            }
            return keys[n - 1];
        }

        /// <summary>
        /// cos(lat) weights for an equirectangular grid, row-major, north at row 0.
        /// This is the correction the weighted solver needs and nothing else.
        /// </summary>
        public static double[] EquirectWeights(int w, int h)
        {
            var wt = new double[w * h];
            for (int j = 0; j < h; j++)
            {
                double lat = (0.5 - (j + 0.5) / h) * Math.PI;
                double c = Math.Cos(lat);
                if (c < 0.0) c = 0.0;
                for (int i = 0; i < w; i++) wt[j * w + i] = c;
            }
            return wt;
        }

        /// <summary>Area-weighted wet fraction, for the same reason.</summary>
        public static double Coverage(Cell[] cells, double[] weight)
        {
            if (weight == null) return Coverage(cells);
            double wet = 0.0, all = 0.0;
            for (int i = 0; i < cells.Length; i++)
            {
                all += weight[i];
                if (cells[i].Wet) wet += weight[i];
            }
            return all > 0.0 ? wet / all : 0.0;
        }

        // ---- WHY WATER MOD FLOODS CAVES, AND WHY THIS DOES NOT ----------------
        //
        // Water Mod asks ONE question of a point: is it inside the water sphere?
        //
        //     wet  <=>  |p| <= waterRadius
        //
        // Everything below the surface is therefore wet, all the way to the
        // planet's centre. Dig a cave under a coastline and it floods; dig one
        // under a continent and it floods too, because the rock above it is
        // irrelevant to a radius test. Deep passages mean that on a world
        // with a sea every cave system it makes is drowned, which is both wrong
        // and the single most unrealistic thing about water in this game.
        //
        // THE CORRECT QUESTION IS NOT "IS IT DEEP" BUT "IS IT BETWEEN THE GROUND
        // AND THE WATER". Water rests ON the ground. A point is wet when it lies
        // ABOVE the surface and BELOW the water surface:
        //
        //     wet  <=>  groundRadius <= |p| <= waterRadius
        //
        // A cave is under the ground, so |p| < groundRadius and it is dry -- by
        // construction, with no cave-awareness needed anywhere. And a cave that
        // BREACHES the surface below the waterline still floods, because at that
        // direction the breach IS the ground and it lies under the water. That
        // is a cenote, and the Yucatan is full of them, so getting it for free is
        // the right outcome rather than a lucky one.
        //
        // The one thing this does not model is a sealed chamber that fills
        // through porous rock over geological time. Neither does any game.

        /// <summary>
        /// Is a point wet? <paramref name="groundRadius"/> and
        /// <paramref name="waterRadius"/> are the terrain and liquid surfaces in
        /// the same direction as the point, measured from the body's centre.
        /// </summary>
        public static bool IsWet(double groundRadius, double waterRadius, double pointRadius)
        {
            return pointRadius >= groundRadius && pointRadius <= waterRadius;
        }

        /// <summary>
        /// *** THE SAME QUESTION, BUT ABLE TO TELL ROCK FROM VOID. ***
        ///
        /// `IsWet` above calls `pointRadius >= groundRadius` "the cave guarantee", and for SOLID
        /// rock it is right: a point under the terrain surface has rock above it, not water. For
        /// a CAVERN it is wrong, and radii cannot distinguish the two -- both are "below the
        /// surface". The cost was reported from the game: an underwater cavern read dry, so a
        /// swimming player lost his buoyancy the moment he entered one, fell, and died in
        /// survival.
        ///
        /// So the rule splits in two:
        ///   * ABOVE the terrain surface and below the waterline -> wet, as before. No voxel read.
        ///   * BELOW the terrain surface -> wet ONLY where the voxel is open space.
        ///
        /// `openSpace` is the caller's voxel answer (see Cavity). It is consulted only on the
        /// second branch, so the common case -- swimming in open sea -- costs exactly what it
        /// cost before, and a flooded cavern is the only thing that pays for a storage read.
        /// </summary>
        public static bool IsWetOrFlooded(double groundRadius, double waterRadius,
                                          double pointRadius, bool openSpace)
        {
            return IsWetOrFlooded(groundRadius, waterRadius, pointRadius, openSpace, SurfaceSlackM);
        }

        /// <summary>
        /// *** THE GROUND RADIUS IS AN APPROXIMATION, AND THIS IS ITS ERROR BAR. ***
        ///
        /// Owner, 2026-10-04: "Landing on the ground, while underwater is a persistent bug it
        /// causes the water to de spawn above you ... Touching the ground, cause the hud to stop
        /// reading depth and displayed an elevation number instead."
        ///
        /// Both symptoms are ONE cause, and his third sentence is the diagnosis: touching the
        /// ground makes depth read 0. `groundRadius` comes from the planet's CUBEMAP
        /// (`GetClosestSurfacePoint*`), which is the generator's smooth surface -- not where the
        /// voxels actually are. The two disagree by metres: voxel detail, LOD rounding, and now
        /// the seabed sediment fill all move the real floor off the cubemap's idea of it.
        ///
        /// So `pointRadius >= groundRadius` is a comparison against a number with an error bar,
        /// and AT CONTACT the error bar is the whole answer. Wherever the real floor sits BELOW
        /// the cubemap surface, standing on it puts the player under `groundRadius` and the test
        /// flips to dry -- the sea above him stops being drawn and the gauge switches to ALT.
        /// Landing is exactly when a player is at the lowest point he can reach, which is why
        /// this reproduced every time and never on the way down.
        ///
        /// PROVISIONAL VALUE, AND IT IS MEASURED IN GAME. 2.0 m covers the cubemap-to-voxel
        /// disagreement plus the character's own origin-to-feet offset. `Buoyancy` now logs the
        /// observed `groundRadius - pointRadius` whenever the player is on the bottom underwater,
        /// so this constant gets replaced by a measurement instead of staying a guess. It is
        /// stated as provisional rather than presented as derived.
        ///
        /// It can only ever ADD water, and only BELOW the waterline, so it cannot dry anything
        /// out and cannot flood anything above the sea.
        /// </summary>
        public static double SurfaceSlackM = 2.0;

        public static bool IsWetOrFlooded(double groundRadius, double waterRadius,
                                          double pointRadius, bool openSpace, double slackM)
        {
            if (pointRadius > waterRadius) return false;        // above the waterline: dry either way
            if (slackM < 0.0) slackM = 0.0;
            // At or above the surface WITHIN ITS ERROR BAR, and under the water: wet. This is the
            // old fast path widened by the one quantity it was missing, and it needs no voxel read.
            if (pointRadius >= groundRadius - slackM) return true;
            return openSpace;                                   // deeper in: only if it is void
        }

        /// <summary>
        /// What Water Mod does, kept here only so the gate can show the
        /// difference rather than describe it.
        /// </summary>
        public static bool IsWetBySphere(double waterRadius, double pointRadius)
        {
            return pointRadius <= waterRadius;
        }

        /// <summary>How many separate bodies of liquid, and how big each is.</summary>
        public static Dictionary<int, int> Bodies(Cell[] cells)
        {
            var d = new Dictionary<int, int>();
            for (int i = 0; i < cells.Length; i++)
            {
                if (!cells[i].Wet) continue;
                int b = cells[i].Body, n;
                d.TryGetValue(b, out n);
                d[b] = n + 1;
            }
            return d;
        }
    }
}
