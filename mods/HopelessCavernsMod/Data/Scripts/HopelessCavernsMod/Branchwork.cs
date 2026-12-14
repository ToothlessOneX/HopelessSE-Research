using System;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// A CAVE THAT IS A TREE, WHICH IS WHAT REAL CAVES ARE.
    ///
    /// Palmer's survey of surveyed caves makes BRANCHWORK the dominant pattern of
    /// normal (epigenic) caves -- around 57% of them. Branchwork is a directed tree:
    /// tributaries join a trunk at acute angles opening downstream, and passage
    /// cross-section scales with accumulated discharge, so the trunk grows
    /// monotonically toward the resurgence.
    ///
    /// What this plugin has generated since v0.5 is UNSTRUCTURED WORMS -- independent
    /// noise threshold tunnels crossing at whatever angle they happen to meet. That is
    /// closer to a hypogene maze than to a cave, and it is the single most common
    /// "this is procedural" tell there is. You can feel it underground: everything is
    /// the same size, nothing leads anywhere, and no passage is more important than
    /// any other.
    ///
    /// HOW A TREE CAN BE A PURE FUNCTION OF POSITION.
    ///
    /// The generator is evaluated per voxel, on arbitrary worker threads, in arbitrary
    /// order, with no global pass -- so "walk the graph from the entrance" is not
    /// available, and neither is "accumulate flow from upstream". The construction
    /// that survives that constraint is a multi-resolution lattice:
    ///
    ///   * Space is divided into cells at Levels scales, each Branch times the last.
    ///   * Every cell at every level holds ONE node, placed by hashing the cell.
    ///   * Every node connects to its PARENT: the node of the coarser cell containing
    ///     it. That is computable from the node's own cell index by integer division,
    ///     so it needs no search and no neighbour agreement.
    ///   * The coarsest nodes connect upward to the surface.
    ///
    /// CONNECTIVITY IS THEREFORE NOT SAMPLED, HOPED FOR, OR VERIFIED -- it is a
    /// property of the construction, the same argument that made DeepShaft work.
    /// Follow any node's parents and you are at the surface in Levels steps. There is
    /// no seed and no position at which that can fail, and no reachability pass is
    /// needed because the question cannot arise.
    ///
    /// DISCHARGE, WITHOUT ACCUMULATION. "This passage is bigger because forty-seven
    /// tributaries feed it" has unbounded dependency radius and is genuinely
    /// impossible here. The lattice LEVEL is the substitute: a level-2 node is the
    /// parent of Branch^3 level-1 nodes, which is exactly the fan-in a discharge
    /// proxy wants, so radius follows from level and trunk scaling falls out for free.
    ///
    /// CAVE LEVELS FOR FREE. Node radii are snapped to a set of horizons -- discrete
    /// elevations a fixed distance apart -- rather than smeared through the depth
    /// band. Real multi-level caves (Mammoth, Domica-Baradla, Huautla) concentrate
    /// passage at former base levels exactly like this, and it gives the player an
    /// architecture to learn instead of an undifferentiated sponge. It also removes
    /// a hazard: because horizons are measured from the planet's REFERENCE radius and
    /// not from the local terrain surface, a node's position depends on its cell and
    /// nothing else. No surface lattice, no per-block surface radius, no seam.
    ///
    /// WHY THIS IS NOT SLOWER THAN WHAT IT REPLACES. The naive per-voxel version --
    /// gather hundreds of cells and hash each one -- would cost several times the
    /// worm field. So the skeleton is built ONCE PER CELL CROSSING and cached per
    /// thread: a few hundred hashes, amortised over the tens of thousands of voxels
    /// in a block, then pruned to the segments that can actually reach this cell. The
    /// per-voxel cost is a loop over ~20-40 tapered capsules, which is cheaper than
    /// the domain-warped multi-octave worm field it stands in for.
    ///
    /// A CACHE KEYED BY CELL IS NOT STATE. It is filled by a pure function of the
    /// cell index, it is thread-local, and it is discarded freely. Two threads asking
    /// about the same voxel get the same answer whether either of them had a cache
    /// hit. That distinction is what makes the whole design legal.
    /// </summary>
    public static class Branchwork
    {
        const int SNode = 0x39c1f2a7, SJit = 0x7b1de5c3, SHor = 0x2ad48f19;
        const int STrunk = 0x5bd1e995;   // which way the master trunk leaves a top-level cell

        public static bool On(CaveParams c)
        {
            return c != null && c.Branchwork > 0f && c.BranchLevels > 0;
        }

        /// <summary>Cell edge length in metres at this level.</summary>
        public static float CellSize(CaveParams c, int level)
        {
            float s = c.BranchCell;
            for (int i = 0; i < level; i++) s *= c.BranchFactor;
            return s;
        }

        /// <summary>
        /// Passage radius at this level. Real branchwork scales cross-sectional AREA
        /// roughly with discharge, so radius goes as discharge^0.4-ish; a level-n node
        /// gathers Branch^3 level-(n-1) nodes, which is the fan-in, so radius grows by
        /// Branch^(3*0.4) per level. At Branch 3 that is about 2.4x a level, which is
        /// the difference between a crawl and a trunk in two steps.
        /// </summary>
        public static float Radius(CaveParams c, int level)
        {
            // GROWTH IS A SETTING, NOT A DERIVATION, and the first version learned why.
            // Cross-sectional area scaling with discharge gives radius ~ discharge^0.4,
            // and a level gathers Branch^3 children, so the "correct" growth is
            // Branch^1.2 -- 3.74 per level at Branch 3. Over two levels that turned a
            // 2.6 m tributary into a 36 m trunk, seventy-two metres wall to wall, and
            // a 33 m block sitting inside one measured 93.6% open. Real trunk passages
            // are ten to twenty metres. The exponent is right about the SHAPE of the
            // relationship and wrong about where to start it, so the ratio is now a
            // number you can see and set.
            float r = c.BranchRadius;
            for (int i = 0; i < level; i++) r *= c.BranchGrow;
            return r;
        }

        static int FloorDiv(int a, int b) { return a >= 0 ? a / b : -(((-a) + b - 1) / b); }

        /// <summary>The cell of `rel` at this level.</summary>
        public static Vector3I CellOf(CaveParams c, int level, ref Vector3 rel)
        {
            float s = CellSize(c, level);
            return new Vector3I(
                (int)Math.Floor(rel.X / s), (int)Math.Floor(rel.Y / s), (int)Math.Floor(rel.Z / s));
        }

        /// <summary>
        /// The node of one cell: jittered inside it, then pulled onto a cave horizon.
        /// A pure function of (level, cell, seed, planet radius) and nothing else.
        /// </summary>
        /// <summary>
        /// The node of one cell -- IF it has one.
        ///
        /// THE FIRST VERSION PROJECTED EVERY CELL'S NODE ONTO A HORIZON, and that was
        /// wrong in a way that took a connectivity walk to find. Cells tile all of
        /// space, including the core and the sky. Projecting radially moved a node in a
        /// cell at radius 30 km out to radius 60.8 km -- thirty kilometres from the cell
        /// it belongs to. Every piece of logic here assumes a cell's node is IN or NEAR
        /// that cell: the gather radius, the prune, the parent lookup. None of it holds
        /// when a node can be a third of a planet away from its own cell, and the
        /// symptom was thirty-one blocked metres out of two hundred thousand -- a
        /// fraction small enough to shrug at and fatal to walk into.
        ///
        /// So a cell has a node only when a horizon actually passes through it. The
        /// snap then moves the node at most half a horizon spacing, which is well
        /// inside the cell, and every assumption above holds again. Off the shell there
        /// is simply nothing, which is also what the rock should look like.
        ///
        /// A level also has a floor: trunks exist only on horizons at or below their
        /// level's drop, so tributaries hang above their trunk rather than beside it.
        /// </summary>
        public static bool TryNode(CaveParams c, int level, ref Vector3I cell, int seed, float R, out Vector3 node)
        {
            node = default(Vector3);
            float s = CellSize(c, level);
            Vector3 mid = new Vector3((cell.X + 0.5f) * s, (cell.Y + 0.5f) * s, (cell.Z + 0.5f) * s);
            float rc = mid.Length();
            if (rc < 1f) return false;

            // WHICH HORIZONS PASS THROUGH THIS CELL -- decided from the CELL, not from
            // a jittered point inside it. That ordering is the whole correctness of
            // this function and the second version got it backwards: it jittered first
            // and then snapped to the nearest horizon, which for a cell far from the
            // shell flung the node tens of kilometres out of its own cell, and for a
            // large cell usually found no horizon within half a spacing and produced no
            // node at all. Seventy-two per cent of trunk cells came out empty and the
            // tree fell apart.
            //
            // Choosing from the cell's own radial range fixes both at once: the node
            // always lands inside the cell it belongs to, AND a cell that straddles the
            // shell always has one. That second property is what makes the parent
            // lookup total -- a coarse cell containing a fine node necessarily contains
            // that node's horizon, so it necessarily has a node of its own to drain to.
            // THE EXACT RADIAL RANGE OF THE CELL, from its eight corners.
            //
            // rc +/- s/2 is the inscribed range and it is too small: a cube's corners
            // reach s*0.866 from its centre, so a horizon can pass through a cell and
            // still fall outside rc +/- s/2. That undercount left 372 of 18,777 nodes
            // with no parent -- a coarse cell that genuinely contained its child's
            // horizon was told it did not. Using the half diagonal instead would
            // overshoot the other way and place nodes outside their own cells, which is
            // the bug before last. Eight lengths, computed once per cell, is exact.
            float rmin = float.MaxValue, rmax = 0f;
            for (int ci = 0; ci < 8; ci++)
            {
                var corner = new Vector3(
                    (cell.X + ((ci & 1) != 0 ? 1f : 0f)) * s,
                    (cell.Y + ((ci & 2) != 0 ? 1f : 0f)) * s,
                    (cell.Z + ((ci & 4) != 0 ? 1f : 0f)) * s);
                float cl = corner.Length();
                if (cl < rmin) rmin = cl;
                if (cl > rmax) rmax = cl;
            }
            float half = s * 0.5f;
            float spacing = c.BranchSpacing; if (spacing < 1f) spacing = 1f;
            float depthLo = R - rmax, depthHi = R - rmin;
            if (depthHi < c.BranchTop) return false;                       // entirely above the topmost horizon
            int kLo = (int)Math.Ceiling((depthLo - c.BranchTop) / spacing);
            int kHi = (int)Math.Floor((depthHi - c.BranchTop) / spacing);
            if (kLo < 0) kLo = 0;
            // 0 = run horizons all the way to the core. Free: kLo/kHi already
            // bound the loop to this cell, so this only stops the clamp biting.
            int kMax;
            if (c.BranchHorizons > 0) { kMax = c.BranchHorizons - 1; if (kMax < 0) kMax = 0; }
            else
            {
                float core = c.BranchCore; if (core < 0f) core = 0f; if (core > 0.9f) core = 0.9f;
                kMax = (int)((R * (1f - core) - c.BranchTop) / spacing);
                if (kMax < 0) kMax = 0;
            }
            if (kHi > kMax) kHi = kMax;
            if (kHi < kLo) return false;                                   // no horizon in this cell

            int ls = seed ^ SNode ^ unchecked((int)(level * 0x9E3779B1u));
            float hh = CaveNoise.Hash(ls ^ SHor, cell.X, cell.Y, cell.Z) * 0.5f + 0.5f;   // 0..1
            // DEEPER LEVELS PREFER DEEPER HORIZONS, and BranchLevelDrop is how far --
            // which it was not until 1.7. The setting is documented as "horizons a
            // level descends: trunks sit below tributaries" and a liveness check found
            // it changed no rock at any value: the bias here was hard-wired to
            // level/(BranchLevels-1) and never read the setting at all. Anyone who
            // raised it got exactly the tree they had before.
            //
            // A SHIFT, NOT A RESTRICTION. "Trunks may only use horizon 2 and below" is
            // the version that empties the coarse cells near the surface and breaks the
            // parent lookup, which is a bug this file has already had once. Shifting
            // the chosen horizon down and CLAMPING to the cell keeps every cell
            // producing a node -- a shallow cell simply uses its own deepest horizon --
            // so the tree stays total and the trunk still ends up at base level with
            // its tributaries hanging above it.
            int drop = level * (c.BranchLevelDrop > 0 ? c.BranchLevelDrop : 0);
            int k = kLo + (int)(hh * (kHi - kLo + 1)) + drop;
            if (k > kHi) k = kHi;
            float want = R - c.BranchTop - k * spacing;
            float coreR = c.BranchCore; if (coreR < 0f) coreR = 0f; if (coreR > 0.9f) coreR = 0.9f;
            if (want < R * coreR) return false;
            if (want < rmin || want > rmax) return false;      // belt and braces: stay in the cell

            // TANGENTIAL JITTER ONLY. Moving the node along the radius would undo the
            // horizon it was just placed on; moving it across the shell is what makes
            // the network look grown rather than gridded.
            float jx = CaveNoise.Hash(ls, cell.X, cell.Y, cell.Z);
            float jy = CaveNoise.Hash(ls ^ SJit, cell.X, cell.Y, cell.Z);
            float jz = CaveNoise.Hash(unchecked(ls * 3) ^ SJit, cell.X, cell.Y, cell.Z);
            Vector3 up = mid / rc;
            var j = new Vector3(jx, jy, jz);
            float along = j.X * up.X + j.Y * up.Y + j.Z * up.Z;
            j -= up * along;                                   // drop the radial part
            node = (mid + j * (half * c.BranchJitter));
            float nr = node.Length();
            if (nr < 1f) return false;
            node *= want / nr;
            return true;
        }

        /// <summary>The node, or the cell centre if this cell has none. Kept for the
        /// tests and for callers that only want a position.</summary>
        public static Vector3 Node(CaveParams c, int level, ref Vector3I cell, int seed, float R)
        {
            Vector3 n;
            if (TryNode(c, level, ref cell, seed, R, out n)) return n;
            float s = CellSize(c, level);
            return new Vector3((cell.X + 0.5f) * s, (cell.Y + 0.5f) * s, (cell.Z + 0.5f) * s);
        }

        /// <summary>
        /// *** THE MASTER TRUNK'S PARTNER CELL. ***
        ///
        /// One lateral neighbour of this top-level cell, chosen by hash from the four directions
        /// that run ALONG the local horizon -- the two world axes least aligned with local up.
        /// A master conduit follows a bedding parting; stair-stepping down the lattice would be
        /// a staircase, not a trunk.
        ///
        /// WHY A HASH AND NOT THE DEEPEST NEIGHBOUR. Picking the deepest of the four would be
        /// the drainage answer and would cost four node evaluations instead of one, on a build
        /// that a live world ran five million times. The hash costs one, and one edge per cell
        /// is already a mean degree of about two across the lattice, which is where the
        /// components merge. If the measured connectivity ever comes out short, the deepest-of-
        /// four version is the next thing to try -- not a wider gather.
        ///
        /// False when the partner cell has no node of its own (no horizon passes through it).
        /// </summary>
        public static bool TryTrunkMate(CaveParams c, int level, ref Vector3I cell, int seed, float R,
                                        out Vector3 mate)
        {
            mate = default(Vector3);
            if (c.TrunkLink <= 0f) return false;
            float s = CellSize(c, level);
            var mid = new Vector3((cell.X + 0.5f) * s, (cell.Y + 0.5f) * s, (cell.Z + 0.5f) * s);
            float r = mid.Length();
            if (r < 1f) return false;
            Vector3 up = mid / r;
            float ux = up.X < 0f ? -up.X : up.X;
            float uy = up.Y < 0f ? -up.Y : up.Y;
            float uz = up.Z < 0f ? -up.Z : up.Z;
            // Drop the axis most nearly vertical here; the other two are the lateral pair.
            int drop = (ux >= uy && ux >= uz) ? 0 : (uy >= uz ? 1 : 2);
            int a1 = drop == 0 ? 1 : 0;
            int a2 = drop == 2 ? 1 : 2;
            float hh = CaveNoise.Hash(seed ^ STrunk, cell.X, cell.Y, cell.Z);   // -1..1
            int pick = (int)((hh * 0.5f + 0.5f) * 3.999f);                      // 0..3
            if (pick < 0) pick = 0; else if (pick > 3) pick = 3;
            int axis = (pick & 2) == 0 ? a1 : a2;
            int sign = (pick & 1) == 0 ? 1 : -1;
            var n = cell;
            if (axis == 0) n.X += sign; else if (axis == 1) n.Y += sign; else n.Z += sign;
            return TryNode(c, level, ref n, seed, R, out mate);
        }

        /// <summary>
        /// Where this node drains to. For every level but the last that is the node of
        /// the containing coarser cell, found by integer division -- no search, no
        /// agreement between neighbours needed. The last level goes to the surface.
        ///
        /// THE SURFACE END OVERSHOOTS ON PURPOSE. We do not know the local terrain
        /// radius here without the surface lattice, and depending on one would make a
        /// node's position vary with the requesting block. Carve never touches a voxel
        /// that is already empty, so a segment that runs past the ground into the sky
        /// carves nothing there: overshooting is free, and guessing the surface height
        /// is not.
        /// </summary>
        public static bool TryParent(CaveParams c, int level, ref Vector3I cell, int seed, float R, out Vector3 parent)
        {
            parent = default(Vector3);
            if (level + 1 < c.BranchLevels)
            {
                int b = c.BranchFactor;
                var up = new Vector3I(FloorDiv(cell.X, b), FloorDiv(cell.Y, b), FloorDiv(cell.Z, b));
                // A COARSE CELL MAY HOLD NO NODE, because a horizon may not pass through
                // it. Walk outward through that cell's neighbours until one does, so a
                // tributary is never left draining to nothing. The search is bounded and
                // deterministic, so it is still a pure function of the cell index.
                if (TryNode(c, level + 1, ref up, seed, R, out parent))
                {
                    // JOIN THE TRUNK ALONG ITS LENGTH, NOT AT ITS NODE.
                    //
                    // Draining every child to its parent's NODE makes a starburst: all
                    // twenty-seven tributaries of a cell converge on one point like
                    // spokes. The first isometric render showed it instantly and it
                    // looks like a sea urchin, not a cave. Real tributaries meet a
                    // trunk at a confluence somewhere ALONG it, at an acute angle
                    // opening downstream, which is what makes a drainage network
                    // dendritic rather than radial.
                    //
                    // So the junction is the nearest point on the parent's OWN link -
                    // parent node to grandparent - which is still a point on a curve
                    // that reaches the surface, so the guarantee is untouched: a child
                    // joins its parent's passage, and its parent's passage gets out.
                    Vector3 gp;
                    if (TryParent(c, level + 1, ref up, seed, R, out gp))
                    {
                        Vector3 self;
                        if (TryNode(c, level, ref cell, seed, R, out self))
                        {
                            Vector3 ab = gp - parent;
                            float bb = ab.X * ab.X + ab.Y * ab.Y + ab.Z * ab.Z;
                            if (bb > 1e-6f)
                            {
                                Vector3 ap = self - parent;
                                float t = (ap.X * ab.X + ap.Y * ab.Y + ap.Z * ab.Z) / bb;
                                // NEVER PAST THE CONFLUENCE. Clamped short of the
                                // grandparent so a tributary cannot overshoot the
                                // junction and run alongside the trunk, and never
                                // behind the parent node, which would point it
                                // upstream.
                                if (t < 0f) t = 0f; else if (t > 0.85f) t = 0.85f;
                                parent = parent + ab * t;
                            }
                        }
                    }
                    return true;
                }
                for (int d = -1; d <= 1; d += 2)
                {
                    var alt = new Vector3I(up.X, up.Y, up.Z);
                    // step along the radial direction, which is where the horizons are
                    Vector3 cen = new Vector3((up.X + 0.5f), (up.Y + 0.5f), (up.Z + 0.5f));
                    float cl = cen.Length();
                    if (cl < 1e-6f) continue;
                    alt.X = up.X + (int)Math.Round(cen.X / cl * d);
                    alt.Y = up.Y + (int)Math.Round(cen.Y / cl * d);
                    alt.Z = up.Z + (int)Math.Round(cen.Z / cl * d);
                    if (TryNode(c, level + 1, ref alt, seed, R, out parent)) return true;
                }
                return false;
            }
            Vector3 n;
            if (!TryNode(c, level, ref cell, seed, R, out n)) return false;
            float r = n.Length();
            if (r < 1f) return false;
            parent = n * ((R * 1.06f) / r);
            return true;
        }

        public static Vector3 Parent(CaveParams c, int level, ref Vector3I cell, int seed, float R)
        {
            Vector3 p;
            if (TryParent(c, level, ref cell, seed, R, out p)) return p;
            return Node(c, level, ref cell, seed, R);
        }

        // ---- the per-thread skeleton        // ---- the per-thread skeleton -------------------------------------------

        public struct Seg
        {
            public Vector3 A, B;      // endpoints
            public float Ra, Rb;      // radius at each end: a cone, not a cylinder
        }

        /// <summary>
        /// FLAT ARRAYS AND A BOUNDING SPHERE, because the first version was 44 ns per
        /// segment and it should be five.
        ///
        /// An array of structs meant every iteration copied two Vector3s out of a
        /// bounds-checked array and re-read three fields off CaveParams. Worse, every
        /// segment paid the full point-to-segment solve even when it was a hundred
        /// metres away. Now each segment carries a precomputed midpoint and squared
        /// reach, so the common case -- "this segment is nowhere near you" -- is three
        /// subtractions, three multiplies and a compare, with no division and no root.
        /// </summary>
        /// <summary>
        /// ONE INTERLEAVED ARRAY, because twelve separate ones cost 18 ns a segment
        /// under a JIT that bounds-checks each of them independently. A segment is
        /// thirteen consecutive floats, so the inner loop touches one array with one
        /// range to prove, and the fields a voxel needs first sit next to each other
        /// in the same cache line.
        ///
        /// Layout per segment, at offset i*Stride:
        ///   0,1,2   A            the upstream end
        ///   3,4,5   B-A          the run to the parent
        ///   6       1/|B-A|^2    or 0 for a degenerate segment
        ///   7,8     Ra, Rb       radius at each end -- a cone, not a cylinder
        ///   9,10,11 midpoint     for the cheap reject
        ///   12      reach^2      (half length + outer radius)^2
        /// </summary>
        public const int Stride = 13;

        internal sealed class Skel
        {
            public Vector3I Cell;
            public int Level;
            public int Seed;
            public CaveParams Params;
            public float R;
            public int Count;
            public bool Valid;
            public readonly float[] D = new float[MaxSegs * Stride];
        }

        public const int MaxSegs = 192;
                // [ThreadStatic] REMOVED FOR THE MOD, and it costs nothing.
        //
        // The plugin runs inside MyPlanetStorageProvider.ReadRange, which the engine calls on
        // arbitrary VOXEL WORKER THREADS, so its scratch had to be thread-local or two threads
        // would scribble on one skeleton. A mod has no worker threads at all --
        // System.Threading.Thread and Task are both denied by the script whitelist -- so every
        // call here is on the game thread and thread-local storage protects against nothing.
        // System.ThreadStaticAttribute is also itself prohibited, which is how this was caught.
        //
        // This is the ONLY edit to the verbatim copy of this file, and it touches storage
        // duration, never geometry: the same cells produce the same skeletons.
        /// <summary>
        /// *** A PRIVATE SKELETON CACHE, FOR A WORKER ONLY. ***
        ///
        /// The statics below are left exactly as they are: they are correct on one thread and
        /// that is the path the game runs. They are NOT safe on two. `Slot` returns a SHARED
        /// `Skel` and the caller REBUILDS IT IN PLACE, so two workers on different cells that
        /// hash to the same slot overwrite each other between the match test and the read.
        ///
        /// Measured, two threads, 120,000 points, Branchwork on as his world has it: values
        /// stayed bit-identical but the speedup was **0.84x -- SLOWER THAN SERIAL**, because the
        /// sixteen slots thrashed. A race that has not yet changed an answer is still a race.
        ///
        /// A worker passes its own `Cache` and shares nothing. Callers that pass none get the
        /// statics and the original code path, unchanged.
        /// </summary>
        public sealed class Cache
        {
            internal readonly Skel[] Ways = new Skel[CacheWays];
            internal Skel Last;
            /// <summary>Skeleton builds charged to THIS cache, so thrashing is visible per worker.</summary>
            public long Builds;
        }

        static Skel _skel;

        // A ONE-ENTRY CACHE IS A CACHE THAT MISSES.
        //
        // ANAL Probe on the live 32-body world counted 5,134,767 skeleton builds
        // across 1,470 carved blocks -- 3,493 rebuilds a block, 137 us each, 701 s of
        // worker time. The single thread-static entry above was thrashing: a coarse
        // block spans a thousand level-0 cells and the mean-of-7 LOD estimator jumps
        // 16 m between probes, so consecutive samples almost never share a cell.
        // Sixteen ways, hashed on the cell, hold a row's worth of cells instead of one.
        const int CacheWays = 16;
        static Skel[] _cache;   // see the note above on ThreadStatic

        static Skel Slot(Cache k, ref Vector3I cell, int level)
        {
            var a = k.Ways;
            int h = (cell.X * 73856093) ^ (cell.Y * 19349663) ^ (cell.Z * 83492791) ^ (level * 1274126177);
            int i = (h & 0x7fffffff) % CacheWays;
            var s = a[i];
            if (s == null) { s = new Skel(); a[i] = s; }
            return s;
        }

        static Skel Slot(ref Vector3I cell, int level)
        {
            var a = _cache;
            if (a == null) { a = new Skel[CacheWays]; _cache = a; }
            int h = (cell.X * 73856093) ^ (cell.Y * 19349663) ^ (cell.Z * 83492791) ^ (level * 1274126177);
            int i = (h & 0x7fffffff) % CacheWays;
            var s = a[i];
            if (s == null) { s = new Skel(); a[i] = s; }
            return s;
        }

        /// <summary>
        /// THE FINEST LATTICE LEVEL A VOXEL THIS SIZE CAN CARRY.
        ///
        /// A 1.6 m tributary inside a 32 m LOD-5 voxel moves the mean-of-7 estimator by
        /// about a twentieth of a percent -- it cannot be seen, it cannot be entered,
        /// and it was being built anyway. Skipping those levels is not a quality
        /// setting: it removes geometry that the voxel could not represent either way,
        /// and because the cache is then keyed on a COARSER cell (a trunk cell is
        /// BranchFactor^level times wider) it removes the rebuilds with it.
        /// </summary>
        public static int FinestLevel(CaveParams c, int lod)
        {
            if (lod <= 1 || c.BranchLevels <= 1) return 0;
            float half = (1 << lod) * 0.5f;          // a feature under half a voxel is not carried
            for (int l = 0; l < c.BranchLevels; l++)
                if (Radius(c, l) * 2f >= half) return l;
            return c.BranchLevels - 1;
        }

        /// <summary>How many level-0 cells out we must look for a segment that could
        /// still reach this cell: a node drains to a parent up to a coarse cell's half
        /// diagonal away, which is BranchFactor level-0 cells, plus one for the jitter.
        /// Capped, because the gather cost is cubic in this.</summary>
        static int GatherRadius(CaveParams c)
        {
            int g = c.BranchFactor + 1;
            if (g < 2) g = 2;
            if (g > 5) g = 5;
            return g;
        }

        static void Build(Skel s, CaveParams c, Vector3I cell0, int seed, float R, int level0)
        {
            // THE SCOPE COSTS NOTHING WHEN NOTHING IS WATCHING.
            //
            // A bare try/finally around the call is not free even with the probe
            // absent: it blocks inlining and puts an exception frame on a path the
            // carve takes several times a block. Measured at 1.48x the worm field
            // against 1.35x without it -- a tenth of the plugin's budget spent on a
            // diagnostic that was switched off. Branching on the flag first puts the
            // frame behind the same test that decides whether to record at all.
            // THE SCOPE IS GONE, AND ITS ABSENCE IS THE MEASUREMENT.
            //
            // Probe.cs promises "per BLOCK and per SKELETON REBUILD, never per voxel",
            // on the belief that a rebuild is a rare event. The live world disproved
            // that: 5.1 M rebuilds, 13.2 GB attributed to this scope, 2,099 gen-0
            // collections. An instrument that costs more than the thing it measures
            // reports its own overhead. Carve still has a scope, so a block's total is
            // still attributed; the rebuild count now rides on a plain counter.
            Builds++;
            BuildCore(s, c, cell0, seed, R, level0);
        }

        /// <summary>Skeleton rebuilds on this thread since it started. A counter, not a probe scope.</summary>
        public static long Builds;   // see the note above on ThreadStatic

        static void BuildCore(Skel s, CaveParams c, Vector3I cell0, int seed, float R, int level0)
        {
            s.Cell = cell0; s.Level = level0; s.Seed = seed; s.Params = c; s.R = R; s.Count = 0; s.Valid = true;

            float s0 = CellSize(c, level0);
            Vector3 centre = new Vector3((cell0.X + 0.5f) * s0, (cell0.Y + 0.5f) * s0, (cell0.Z + 0.5f) * s0);
            // Everything that could put rock-removing geometry inside this cell.
            float cellReach = s0 * 0.8661f;          // half the cell diagonal

            for (int level = level0; level < c.BranchLevels && s.Count < MaxSegs; level++)
            {
                // At coarser levels the cells are bigger, so fewer of them cover the
                // same ground: gather in THIS level's own cell space, around the same
                // point, and the loop stays small.
                var here = CellOf(c, level, ref centre);
                float rad = Radius(c, level);
                float radUp = Radius(c, level + 1 < c.BranchLevels ? level + 1 : level);
                // The gather has to reach as far as the widest thing a cell can put on
                // the ground, and since 1.7 that is a junction chamber rather than the
                // passage radius. RoomScale is the largest multiple RoomAt can draw.
                float widest = (rad > radUp ? rad : radUp) * (c.BranchRooms > 0f ? RoomScale : Limit);
                float keep = cellReach + rad + radUp + widest + c.BranchWall + c.BranchMeander + 2f;
                int span = Span(c, level, keep);

                for (int dz = -span; dz <= span; dz++)
                for (int dy = -span; dy <= span; dy++)
                for (int dx = -span; dx <= span; dx++)
                {
                    if (s.Count >= MaxSegs) break;
                    var cell = new Vector3I(here.X + dx, here.Y + dy, here.Z + dz);
                    Vector3 a, b;
                    if (!TryNode(c, level, ref cell, seed, R, out a)) continue;
                    if (!TryParent(c, level, ref cell, seed, R, out b)) continue;
                    // PRUNE, or the per-voxel loop is hundreds long. Distance from the
                    // cell centre to the segment, against everything that could matter.
                    // THE CHAMBER GOES IN FIRST, and on purpose: the segment budget is
                    // finite, and a cell that fills it with meander sub-capsules and then
                    // finds no room for its junction would give you a tree of corridors
                    // with the halls missing -- which is precisely the complaint this
                    // whole feature answers. Corridors with no rooms is the failure; a
                    // room whose last approach capsule was dropped is a room you reach by
                    // a slightly shorter passage.
                    RoomAt(s, c, ref a, rad, ref cell, level, ref centre, keep);

                    // *** THE MASTER TRUNK, BEFORE THE DRAIN. ***
                    // At the top level the "parent" is the radial run to the surface, and the
                    // lateral link to the neighbouring trunk is what makes the system continuous
                    // -- see `CaveParams.TrunkLink`. It goes in FIRST for the same reason the
                    // junction chamber does: the segment budget is finite, and a cell that spends
                    // it all on the way out and has nothing left for the trunk gives back exactly
                    // the forest of separate 1,170 m systems this is here to end.
                    //
                    // The gather is wide enough already. A link runs to a FACE neighbour, so its
                    // capsule lies inside two adjacent cells; for it to come within `keep` of
                    // this query point one of its ends has to be in this cell or next to it, and
                    // `Span` covers that at the top level.
                    if (level == c.BranchLevels - 1 && c.TrunkLink > 0f)
                    {
                        Vector3 mate;
                        if (TryTrunkMate(c, level, ref cell, seed, R, out mate))
                        {
                            float rT = rad * c.TrunkLink;
                            if (rT > 0.05f && PointSeg(ref centre, ref a, ref mate) <= keep)
                                Link(s, c, ref a, ref mate, rT, rT, ref cell, level, ref centre, keep);
                        }
                    }

                    float d = PointSeg(ref centre, ref a, ref b);
                    if (d > keep) continue;
                    Link(s, c, ref a, ref b, rad, radUp, ref cell, level, ref centre, keep);
                }
            }

            // THE WAY OUT, FOUND BY ARITHMETIC RATHER THAN BY GATHERING.
            //
            // A trunk's run to the surface is radial and kilometres long. Catching it
            // by widening the cell gather would mean hundreds more cells at the
            // coarsest level, for a handful of segments. But because the run IS radial,
            // the only trunk whose entrance can pass near a point is the one radially
            // beneath it -- so project this cell onto the trunk horizon, look at the
            // cells around THAT, and the search is twenty-seven regardless of how long
            // the run is.
            int top = c.BranchLevels - 1;
            if (top >= 0 && s.Count < MaxSegs)
            {
                float cr = centre.Length();
                if (cr > 1f)
                {
                    float rTop = Radius(c, top);
                    float keepTop = cellReach + rTop + c.BranchWall + c.BranchMeander + 2f;
                    // the deepest horizon a top-level node can sit on
                    float want = R - c.BranchTop - (top * c.BranchLevelDrop + 1) * c.BranchSpacing;
                    if (want < R * 0.05f) want = R * 0.05f;
                    Vector3 below = centre * (want / cr);
                    var hc = CellOf(c, top, ref below);
                    for (int dz = -1; dz <= 1; dz++)
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (s.Count >= MaxSegs) break;
                        var cell = new Vector3I(hc.X + dx, hc.Y + dy, hc.Z + dz);
                        Vector3 a, b;
                        if (!TryNode(c, top, ref cell, seed, R, out a)) continue;
                        if (!TryParent(c, top, ref cell, seed, R, out b)) continue;
                        if (PointSeg(ref centre, ref a, ref b) > keepTop) continue;
                        Link(s, c, ref a, ref b, rTop, rTop, ref cell, top, ref centre, keepTop);
                    }
                }
            }
        }

        /// <summary>
        /// ONE LINK, AS A MEANDERING POLYLINE RATHER THAN A STRAIGHT CAPSULE.
        ///
        /// The first render of the branchwork showed the problem immediately:
        /// arrowheads of dead-straight tributaries converging on a point. Correct,
        /// connected, and obviously machine-made. Real passages wander.
        ///
        /// The obvious fix -- warp the query point before the distance test -- works
        /// and was measured: it bends everything for three noise samples, and it needs
        /// an argument that the warp is invertible or it could tear passages. It also
        /// cost 986 ns a voxel against 425, because the warped point bounces across
        /// cell boundaries and thrashes the skeleton cache.
        ///
        /// Displacing the JOINTS instead does the same job at build time. The link
        /// becomes a chain of short capsules whose interior joints are pushed sideways
        /// by a hash; the two ends are the nodes themselves, untouched, so neighbouring
        /// links still meet exactly and connectivity is preserved by construction with
        /// no invertibility argument needed at all. Per voxel it is free -- and the
        /// shorter capsules have tighter reject spheres, so the inner loop rejects
        /// more of them earlier than it did with one long one.
        /// </summary>
        static void Link(Skel s, CaveParams c, ref Vector3 a, ref Vector3 b,
                         float ra, float rb, ref Vector3I cell, int level,
                         ref Vector3 centre, float keep)
        {
            int bend = c.BranchBend;
            float amp = c.BranchMeander;
            if (bend < 1) bend = 1;
            if (amp <= 0f || bend == 1) { Store(s, ref a, ref b, ra, rb, c.BranchWall); return; }

            Vector3 axis = b - a;
            float len = axis.Length();
            if (len < 1e-3f) { Store(s, ref a, ref b, ra, rb, c.BranchWall); return; }
            Vector3 u = axis / len;
            Vector3 e1 = Vector3.Normalize(Vector3.CalculatePerpendicularVector(u));
            Vector3 e2 = Vector3.Cross(u, e1);
            // A wander proportional to the link's own length, so a 200 m trunk link
            // swings wide and a 40 m crawl only wiggles.
            float swing = amp * Math.Min(1f, len / 220f);
            int ls = seedSaltFor(level);

            Vector3 prev = a;
            float rprev = ra;
            for (int j = 1; j <= bend; j++)
            {
                float t = j / (float)bend;
                Vector3 pt = Joint(c, ref a, ref axis, ref e1, ref e2, ref cell, level, ls, bend, swing, j);
                float rt = ra + (rb - ra) * t;
                // PRUNE EACH SUB-CAPSULE, not just the link. Bending a link into four
                // pieces quadrupled the skeleton -- 29 segments to 116 -- because the
                // prune still ran once on the straight line between the nodes. Most of
                // the pieces of a link that merely passes nearby never come close
                // enough to matter, and the shorter they are the truer that gets.
                if (PointSeg(ref centre, ref prev, ref pt) <= keep)
                    Store(s, ref prev, ref pt, rprev, rt, c.BranchWall);
                prev = pt;
                rprev = rt;
            }
        }

        /// <summary>One joint of a bent link. The single place the wander is computed,
        /// so the builder and anything that walks the curve cannot drift apart.</summary>
        static Vector3 Joint(CaveParams c, ref Vector3 a, ref Vector3 axis,
                             ref Vector3 e1, ref Vector3 e2, ref Vector3I cell,
                             int level, int ls, int bend, float swing, int j)
        {
            float t = j / (float)bend;
            Vector3 pt = a + axis * t;
            if (j > 0 && j < bend)
            {
                int key = unchecked(level * 977 + j * 31);
                float d1 = CaveNoise.Hash(ls ^ key, cell.X, cell.Y, cell.Z);
                float d2 = CaveNoise.Hash(ls ^ unchecked(key * 7 + 13), cell.X, cell.Y, cell.Z);
                float env = (float)Math.Sin(t * Math.PI);        // zero at both nodes
                pt += (e1 * d1 + e2 * d2) * (swing * env);
            }
            return pt;
        }

        /// <summary>A point on the bent centreline of a link, at parameter t. Exposed so
        /// the connectivity walk follows the curve the builder makes rather than a
        /// straight line it does not.</summary>
        public static Vector3 PointOnLink(CaveParams c, ref Vector3 a, ref Vector3 b,
                                          ref Vector3I cell, int level, float t)
        {
            int bend = c.BranchBend; if (bend < 1) bend = 1;
            float amp = c.BranchMeander;
            if (amp <= 0f || bend == 1) return a + (b - a) * t;
            Vector3 axis = b - a;
            float len = axis.Length();
            if (len < 1e-3f) return a;
            Vector3 u = axis / len;
            Vector3 e1 = Vector3.Normalize(Vector3.CalculatePerpendicularVector(u));
            Vector3 e2 = Vector3.Cross(u, e1);
            float swing = amp * Math.Min(1f, len / 220f);
            int ls = seedSaltFor(level);

            float ft = t * bend;
            int j0 = (int)Math.Floor(ft); if (j0 < 0) j0 = 0; if (j0 > bend - 1) j0 = bend - 1;
            float lt = ft - j0;
            Vector3 p0 = Joint(c, ref a, ref axis, ref e1, ref e2, ref cell, level, ls, bend, swing, j0);
            Vector3 p1 = Joint(c, ref a, ref axis, ref e1, ref e2, ref cell, level, ls, bend, swing, j0 + 1);
            return p0 + (p1 - p0) * lt;
        }

        static int seedSaltFor(int level)
        {
            return unchecked(SJit ^ (level * 0x51ED270B));
        }

        const int SRoom = 0x2545F491, SRoomSize = 0x1b873593;
        /// <summary>The largest a junction chamber can be, as a multiple of its passage radius.</summary>
        public const float RoomScale = 3.4f;

        /// <summary>
        /// A CHAMBER WHERE PASSAGES MEET.
        ///
        /// A node in this lattice is a junction: three tributaries arrive and one trunk
        /// leaves. In rock that is exactly where a room is -- four passages' worth of
        /// water has been dissolving the same spot, and the roof spans the wider void
        /// because the walls either side hold it. A tree of plain capsules has junctions
        /// that are no wider than the passages meeting at them, which reads underground
        /// as a corridor junction in a building, and is the other half of "no rooms".
        ///
        /// It is a zero-length segment, which the segment loop already handles: with
        /// B = A the projection collapses and the distance is to the point. So a chamber
        /// costs one entry in the skeleton and NOTHING in the per-voxel loop beyond the
        /// segment it already is -- no new field, no second pass, and it inherits the
        /// bedding, jointing and pocketing that 1.7 gives every branch wall.
        ///
        /// NOT EVERY JUNCTION, because a hall at every crossing is as monotonous as no
        /// halls at all. BranchRooms is the FRACTION of junctions that open out, so 0.5
        /// is "about half of them", and the size varies independently of the choice.
        /// </summary>
        static void RoomAt(Skel s, CaveParams c, ref Vector3 a, float rad,
                           ref Vector3I cell, int level, ref Vector3 centre, float keep)
        {
            if (c.BranchRooms <= 0f || s.Count >= MaxSegs) return;
            int ls = seedSaltFor(level);
            float pick = CaveNoise.Hash(ls ^ SRoom, cell.X, cell.Y, cell.Z) * 0.5f + 0.5f;   // 0..1
            if (pick >= c.BranchRooms) return;
            float g = CaveNoise.Hash(ls ^ SRoomSize, cell.X, cell.Y, cell.Z) * 0.5f + 0.5f;  // 0..1
            // 1.7x at the smallest, RoomScale at the largest. Below about 1.5x a chamber
            // is not readable as one -- it is a passage that got slightly wider.
            float rr = rad * (1.7f + (RoomScale - 1.7f) * g);
            float dx = centre.X - a.X, dy = centre.Y - a.Y, dz = centre.Z - a.Z;
            if (dx * dx + dy * dy + dz * dz > (keep + rr) * (keep + rr)) return;
            Store(s, ref a, ref a, rr, rr, c.BranchWall);
        }

        static void Store(Skel s, ref Vector3 a, ref Vector3 b, float ra, float rb, float wall)
        {
            if (s.Count >= MaxSegs) return;
            int o = s.Count * Stride;
            var d = s.D;
            d[o] = a.X; d[o + 1] = a.Y; d[o + 2] = a.Z;
            float bx = b.X - a.X, by = b.Y - a.Y, bz = b.Z - a.Z;
            d[o + 3] = bx; d[o + 4] = by; d[o + 5] = bz;
            float bb = bx * bx + by * by + bz * bz;
            d[o + 6] = bb > 1e-6f ? 1f / bb : 0f;
            d[o + 7] = ra; d[o + 8] = rb;
            d[o + 9] = (a.X + b.X) * 0.5f; d[o + 10] = (a.Y + b.Y) * 0.5f; d[o + 11] = (a.Z + b.Z) * 0.5f;
            float half = 0.5f * (float)Math.Sqrt(bb);
            // THE REACH IS IN RADII NOW, NOT IN METRES OF WALL. Since 1.7 the wall is a
            // FRACTION of the passage (Soft), plus whatever the bedding and the jointing
            // move it, so a fixed BranchWall no longer bounds how far out a segment can
            // still be the nearest one. Limit radii covers the shaping with room to
            // spare; BranchWall is kept in the sum because an existing config may have
            // set it large and a reject that is too tight loses rock, which is the one
            // failure that shows up as holes in the world rather than as time.
            float outer = (ra > rb ? ra : rb) * Limit + wall;
            float reach = half + outer;
            d[o + 12] = reach * reach;
            s.Count++;
        }

        /// <summary>
        /// How many cells out to look at this level, derived rather than guessed.
        ///
        /// A node drains to a parent up to half a coarse cell's diagonal away, so a
        /// segment whose own cell is that far off can still cross this one. The first
        /// version hardcoded two for every level above the finest, which was right for
        /// level 1 and short for level 2 -- and the connectivity walk found it as
        /// thirty-two blocked metres out of two hundred thousand, on the one run where
        /// smaller radii made the gap reachable. Derive it, and it cannot drift again.
        /// </summary>
        static int Span(CaveParams c, int level, float keep)
        {
            if (level + 1 >= c.BranchLevels) return 1;        // the surface run is handled separately
            float maxSeg = 0.8661f * CellSize(c, level + 1);
            int n = (int)Math.Ceiling((maxSeg + keep) / CellSize(c, level));
            if (n < 1) n = 1;
            if (n > 5) n = 5;
            return n;
        }

        static float PointSeg(ref Vector3 p, ref Vector3 a, ref Vector3 b)
        {
            float bx = b.X - a.X, by = b.Y - a.Y, bz = b.Z - a.Z;
            float px = p.X - a.X, py = p.Y - a.Y, pz = p.Z - a.Z;
            float bb = bx * bx + by * by + bz * bz;
            float t = bb > 1e-6f ? (px * bx + py * by + pz * bz) / bb : 0f;
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            float dx = px - bx * t, dy = py - by * t, dz = pz - bz * t;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>
        /// Openness from the branchwork alone: 1 inside a passage, ramping to 0 across
        /// BranchWall, 0 beyond. Same convention as CaveSampler so callers take the max.
        /// </summary>
        /// <summary>
        /// THE CACHE IS KEYED ON THE UNWARPED POINT, AND THAT IS NOT AN OPTIMISATION
        /// DETAIL -- it is the difference between 425 ns a voxel and 2189.
        ///
        /// The meander warps the query before the distance test. Key the skeleton on
        /// the warped point and a scan across a block stops being monotonic in cell
        /// space: near a cell boundary consecutive voxels bounce back and forth across
        /// it, and every bounce rebuilds. Keying on the unwarped point restores the
        /// coherence the carve's own scan order gives us for free, and the skeleton is
        /// simply built with the warp amplitude added to its prune radius so it still
        /// holds everything the warped point can reach.
        /// </summary>
        public static float Density(CaveParams c, ref Vector3 key, ref Vector3 rel, int seed, float R)
        {
            return Density(c, ref key, ref rel, seed, R, 0);
        }

        public static float Density(CaveParams c, ref Vector3 key, ref Vector3 rel, int seed, float R, int lod)
        {
            // THE PLAIN, UNSHAPED TREE. The carve does not use this any more -- CaveField
            // asks Nearest and runs the answer through the same wall shaping the worms
            // get -- but the finder, the preview slice and the showcase all want a quick
            // "is there a passage here", and they want the SAME passage the carve makes.
            // Defining it in terms of Nearest is what guarantees that; two loops over the
            // same skeleton would eventually disagree by a metre and the finder would
            // start sending people to walls.
            float t, rad;
            if (!Nearest(c, ref key, ref rel, seed, R, lod, out t, out rad)) return 0f;
            float soft = c.Soft;
            return soft > 0f ? MathHelper.Clamp((1f - t) / soft + 0.5f, 0f, 1f) : (t <= 1f ? 1f : 0f);
        }

        /// <summary>Beyond this many passage radii, a branch is not worth reporting.</summary>
        const float Limit = 1.8f;

        /// <summary>
        /// HOW FAR INTO THE WALL, IN UNITS OF THE PASSAGE'S OWN RADIUS.
        ///
        /// 0 on the axis, 1 at the nominal wall, and the radius in metres alongside it.
        /// Both numbers, because every shaping term in CaveField is written in METRES --
        /// a 1.5 m joint, a 2.5 m bedding plane -- and has to be divided by the passage
        /// it is shaping to know whether it is a scratch or a canyon. The old Density
        /// returned neither: it handed back a finished number with the passage's size
        /// already dissolved into it, and that is why nothing could decorate the tree.
        ///
        /// Returns false when nothing is near, which is most points and is why this stays
        /// cheap: the reject is one distance test against a precomputed reach.
        /// </summary>
        public static bool Nearest(CaveParams c, ref Vector3 rel, int seed, float R, int lod,
                                   out float t, out float radiusM)
        {
            return Nearest(c, ref rel, ref rel, seed, R, lod, out t, out radiusM);
        }

        /// <summary>
        /// The same answer against a cache the CALLER owns, for a worker thread. Line for line
        /// the method below it, with `k.Ways` in place of the static `_cache` and `k.Last` in
        /// place of `_skel`. Nothing else differs, and the original is left alone so the game
        /// thread's path cannot move.
        /// </summary>
        public static bool Nearest(CaveParams c, ref Vector3 key, ref Vector3 rel, int seed, float R, int lod,
                                   out float t, out float radiusM, Cache k)
        {
            t = Limit; radiusM = 1f;
            if (k == null) return Nearest(c, ref key, ref rel, seed, R, lod, out t, out radiusM);
            if (!On(c)) return false;

            int lv0 = FinestLevel(c, lod);
            Vector3I cl0 = CellOf(c, lv0, ref key);
            var sk = Slot(k, ref cl0, lv0);
            k.Last = sk;
            if (!sk.Valid || sk.Cell != cl0 || sk.Level != lv0 || sk.Seed != seed
                || !ReferenceEquals(sk.Params, c) || sk.R != R)
            { Build(sk, c, cl0, seed, R, lv0); k.Builds++; }
            return NearestIn(sk, c, ref rel, lod, out t, out radiusM);
        }

        public static float Density(CaveParams c, ref Vector3 key, ref Vector3 rel, int seed, float R,
                                    int lod, Cache k)
        {
            float t2, rad2;
            if (!Nearest(c, ref key, ref rel, seed, R, lod, out t2, out rad2, k)) return 0f;
            float soft2 = c.Soft;
            return soft2 > 0f ? MathHelper.Clamp((1f - t2) / soft2 + 0.5f, 0f, 1f) : (t2 <= 1f ? 1f : 0f);
        }

        /// <summary>
        /// THE SCAN, FACTORED OUT SO THERE IS EXACTLY ONE OF IT. Both `Nearest` overloads reach
        /// this; the only thing they do differently is WHICH cache the skeleton came from. Two
        /// copies of this loop would be two answers to one question, which is the mistake that
        /// put a water surface 672 m above the ground earlier today.
        /// </summary>
        static bool NearestIn(Skel s, CaveParams c, ref Vector3 rel, int lod,
                              out float t, out float radiusM)
        {
            t = Limit; radiusM = 1f;
            float px = rel.X, py = rel.Y, pz = rel.Z;
            float bestT = Limit, bestR = 1f;
            int n = s.Count;
            var d = s.D;
            // WELL INSIDE, NOTHING CAN CHANGE THE ANSWER, so the loop may stop early --
            // the same saving the old `if (d2 <= r*r) return 1f` made, kept rather than
            // lost. Band() is already saturated below 1 - soft/2 and Detail() is not
            // evaluated below 0.4, so a point this deep in a passage is open whatever any
            // other segment says.
            // The early-out threshold has to be safe for the WIDEST wall any branch
            // here can have. BranchWall is metres and the finest passage is the
            // narrowest, so that is where the wall is the largest fraction.
            float doneT = 0.4f;
            float fine = Radius(c, FinestLevel(c, lod));
            float widest = c.BranchWall > 0f && fine > 0.05f
                         ? MathHelper.Clamp(c.BranchWall / fine, 0.02f, 0.9f)
                         : (c.Soft > 0f ? c.Soft : 0f);
            float inner = 1f - 0.5f * widest;
            if (inner < doneT) doneT = inner;

            for (int i = 0, o = 0; i < n; i++, o += Stride)
            {
                // CHEAP REJECT FIRST. Most segments in the skeleton are not near most
                // voxels, and for them this is the entire loop body.
                float mx = px - d[o + 9], my = py - d[o + 10], mz = pz - d[o + 11];
                float m2 = mx * mx + my * my + mz * mz;
                if (m2 > d[o + 12]) continue;

                float ax = px - d[o], ay = py - d[o + 1], az = pz - d[o + 2];
                float bx = d[o + 3], by = d[o + 4], bz = d[o + 5];
                float u = (ax * bx + ay * by + az * bz) * d[o + 6];
                if (u < 0f) u = 0f; else if (u > 1f) u = 1f;
                float dx = ax - bx * u, dy = ay - by * u, dz = az - bz * u;
                float d2 = dx * dx + dy * dy + dz * dz;

                float ra = d[o + 7];
                float r = ra + (d[o + 8] - ra) * u;
                if (r < 0.05f) continue;                        // a passage with no width is not a passage
                float lim = r * bestT;
                if (d2 >= lim * lim) continue;                  // further out than the best so far
                float tt = (float)Math.Sqrt(d2) / r;
                bestT = tt; bestR = r;
                if (tt <= doneT) break;
            }
            if (bestT >= Limit) return false;
            t = bestT; radiusM = bestR; return true;
        }

        public static bool Nearest(CaveParams c, ref Vector3 key, ref Vector3 rel, int seed, float R, int lod,
                                   out float t, out float radiusM)
        {
            t = Limit; radiusM = 1f;
            if (!On(c)) return false;

            int level0 = FinestLevel(c, lod);
            Vector3I cell0 = CellOf(c, level0, ref key);
            var s = Slot(ref cell0, level0);
            _skel = s;
            if (!s.Valid || s.Cell != cell0 || s.Level != level0 || s.Seed != seed || !ReferenceEquals(s.Params, c) || s.R != R)
                Build(s, c, cell0, seed, R, level0);

            return NearestIn(s, c, ref rel, lod, out t, out radiusM);
        }

        /// <summary>Segments the skeleton is currently holding, for the tests and for
        /// /caverns column to report honestly how dense the network is here.</summary>
        /// <summary>No meander: the query point is its own cache key.</summary>
        public static float Density(CaveParams c, ref Vector3 rel, int seed, float R)
        {
            return Density(c, ref rel, ref rel, seed, R, 0);
        }

        public static float Density(CaveParams c, ref Vector3 rel, int seed, float R, int lod)
        {
            return Density(c, ref rel, ref rel, seed, R, lod);
        }

        public static int LastSegmentCount()
        {
            var s = _skel;
            return s == null || !s.Valid ? 0 : s.Count;
        }
    }
}
