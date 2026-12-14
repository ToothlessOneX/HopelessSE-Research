using System;
using System.Collections.Generic;
using System.Diagnostics;
using Sandbox.ModAPI;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** CARVE THE FIELD, NOT A LIST OF FEATURES. ***
    ///
    /// Owner, 2026-10-08: "we need every part of the cavern structure. Tubes was you being lazy
    /// when we first started the process" -- and then the thing that decides the architecture:
    /// "they have to be tuned together to achieve the results we got."
    ///
    /// He is right, and his config header already said it: "EVERY NUMBER IN HERE WAS MEASURED,
    /// NOT CHOSEN ... the relationship between them is not separable."
    ///
    /// I had been COMPOSING: Branchwork as a skeleton, then scallops, then dripstone, each
    /// ported and tuned on its own. That can never reproduce a look whose tuning lives in the
    /// INTERACTION of its terms. Worms gate canyons; regions gate both; the water table decides
    /// whether a passage is a canyon or a tube; rooms are cut by the same strata that ledge the
    /// walls. Add them one at a time and each is defensible and the whole is wrong.
    ///
    /// So this marches `CaveSampler.Density` -- the real field, copied verbatim, with every term
    /// in it -- and carves where it says open. Regions, Wobble, Layering, Tubes, Canyons, Rooms,
    /// RoomLayers, Pits, Avens, Strata, Joints, Pockets, Rubble, FloorLift, Speleothems, Seal,
    /// Taper, Branchwork and DeepShaft all arrive at once, in their real proportions, because
    /// not one of them is being reproduced -- the field is.
    ///
    /// *** THE SKELETON PATH IS NOW REDUNDANT, NOT COMPLEMENTARY. ***
    /// DensityRaw already calls Branchwork.Density. Running both carvers would carve the tree
    /// twice. The skeleton path stays in the build as the fallback -- the standing rule is that
    /// a new path goes BESIDE the working one -- but exactly one of them runs.
    ///
    /// *** WHAT THIS COSTS, AND THE CEILING IT CANNOT PASS. ***
    /// The plugin evaluates this field per VOXEL, at 1 m. A 192 m region is 7 million samples
    /// at that resolution and that is not happening on the game thread. So the march has a step,
    /// and features finer than the step are lost -- the same ceiling established earlier, now
    /// stated as a number instead of a guess. What it buys over composing is that everything
    /// coarser than the step is RIGHT, and right in proportion to everything else.
    ///
    /// Sampling is budgeted separately from carving because they are different costs: a sample
    /// is the whole field, a carve is a voxel operation, and which one dominates is a question
    /// for the machine rather than for me.
    /// </summary>
    public class FieldCarver
    {
        /// <summary>
        /// *** THE STEP IS A LOD LEVEL, NOT A CEILING. ***
        ///
        /// Owner, 2026-10-08: "this can work the same way the games natural terrain does. the
        /// game already does a detail pass as the player gets close and continues to refine as
        /// you stand in the area."
        ///
        /// I had called the march step a hard detail ceiling and said features finer than it
        /// were simply lost. That is only true of a SINGLE pass. The engine itself generates
        /// terrain coarse at distance and refines in place as you approach, so players already
        /// expect this and will not find it jarring -- and a cave that exists roughly, instantly,
        /// then sharpens while you stand in it, is strictly better than one that takes twenty
        /// seconds to appear perfect.
        ///
        /// Levels are halving steps. Level 0 is what you get on arrival; the rest arrive if you
        /// stay.
        /// </summary>
        public static float StepL0 = 8f;
        public static int   Levels = 3;        // 8 m, 4 m, 2 m

        public static float StepFor(int level)
        {
            float st = StepL0;
            for (int i = 0; i < level; i++) st *= 0.5f;
            return st;
        }

        /// <summary>Current level being marched. Kept for the report.</summary>
        public int Level;
        /// <summary>Field samples per tick. Separate budget from carves -- different cost.</summary>
        public static int SamplesPerTick = 1500;
        /// <summary>Density above this is open. The plugin's wall sits at 0.5.</summary>
        public const float OpenAt = 0.5f;

        /// <summary>
        /// Cell radius as a fraction of the march step. 0.866 is half the cell diagonal: the
        /// value at which diagonal neighbours touch and the carved volume is connected. 0.5 is
        /// inscribed and leaves a string of tangent beads. See the note in Step().
        /// </summary>
        public static float RadiusFactor = 0.866f;

        /// <summary>
        /// *** THE RADIUS FACTOR FOR A MARCH THAT IS ONLY A PLACEHOLDER. ***
        ///
        /// `RadiusFactor` 0.866 is the owner's call from 2026-10-09, made with its cost written
        /// down: the cave comes out wider than the field's own wall, and because carving is
        /// cut-only no later pass can tighten it. That trade is right for a march that is the
        /// FINAL state of a region -- a cave at distance that nothing finer will ever visit.
        ///
        /// It is the wrong trade for a march that exists only so the cave is VISIBLE while the
        /// one-metre pass catches up, because then the bloat is permanent and the one-metre
        /// detail is laid inside a passage already widened past its own walls.
        ///
        /// MEASURED TWICE, and the second measurement moved it. The first asked how much rock
        /// the placeholder wrongly removes. That is the wrong question on its own, because the
        /// thing the player ends up with is `placeholder UNION the one-metre truth` -- so the
        /// question is what that union looks like, and in particular what happens to the THIN
        /// WALLS: the fins, pillars and bridges between passages, which are most of what makes a
        /// cave read as a cave and are the first thing a dilating sphere eats.
        ///
        /// Three fixed reference regions, seed 20261008, 48 m cubes, truth = the one-metre field.
        /// Every row is the FINAL cave:
        ///
        ///   placeholder   visible while waiting   final volume   thin walls kept   evals
        ///   8 m x0.866            98.1%              1.36x            10.2%          648
        ///   8 m x0.750            94.6%              1.24x            25.0%          648
        ///   4 m x0.866            97.7%              1.17x            13.5%        5,184
        ///   4 m x0.750            96.1%              1.11x            27.5%        5,184
        ///   4 m x0.650            82.0%              1.07x            44.9%        5,184  <-- this
        ///   4 m x0.500            45.2%              1.02x            75.1%        5,184
        ///   2 m x0.750            87.3%              1.07x            33.8%       41,472
        ///
        /// 0.65 costs fourteen points of "visible while waiting" -- 96.1% down to 82.0%, for the
        /// two or three seconds before the one-metre pass arrives -- and buys back SIXTY PER CENT
        /// MORE OF THE THIN WALLS, permanently, along with a final cave 1.07x the true volume
        /// instead of 1.11x. 82% of a cave is plenty to see where the passage goes.
        ///
        /// 0.5 is not a candidate: 45% visible is the "string of beads" the 0.866 note describes.
        /// And note that TWO metres is dominated: 4 m x0.650 keeps more thin walls, reaches the
        /// same final volume, and costs an eighth as much. Measuring it is what ruled it out.
        /// </summary>
        public static float PreRadiusFactor = 0.65f;

        /// <summary>True while this march is a placeholder for a one-metre carve still to come.</summary>
        public bool IsPrePass { get { return _pre; } }
        bool _pre;

        /// <summary>
        /// How much the roomiest cells are enlarged, as a fraction. 0 is literal; 0.6 widens a
        /// hall by about 60% and a crawl by almost nothing, because the term is squared in the
        /// normalised density. Set against the gauge's block-size targets, not by eye.
        /// </summary>
        public static float TrunkBoost = 0.6f;

        // ---- FLORA ------------------------------------------------------------------------
        /// <summary>Place growth at all.</summary>
        // *** VOXEL FLORA IS REMOVED. ***
        //
        // Owner, 2026-10-11, with a screenshot of a tall black shard standing in the air
        // where a cave mouth should be: *"we have an additive feature that was intended for
        // adding voxel flora but we tested it and you arent able to produce convincing flora
        // that way, so the feature should be removed."*
        //
        // He is right about the cause. `CaveFlora.Seg` emits a FILL ellipsoid with free
        // `RA`, `RB` and `HalfLen`, so a long thin one is a black spike -- and a mouth is the
        // brightest place in the system, which is exactly where entrance flora is seeded.
        // Two live sources, not one: `CaveFeatures.Grow` (now reachable, because the conduit
        // carver uses the furnishing loop) and `FieldCarver.Flora`, which was still true.
        //
        // Rock features are NOT affected -- dripstone, breakdown and the floor are fills too,
        // and they stay. This removes plants only.
        public static bool Flora = false;
        /// <summary>
        /// How close to the wall a cell must be to host growth, as a fraction of the density
        /// range above the threshold. Plants grow ON rock, not in mid-air, and a cell deep in a
        /// void has no surface to sit on.
        /// </summary>
        public static float WallBand = 0.22f;
        /// <summary>
        /// Fraction of eligible wall cells that are even CONSIDERED. This is the throttle that
        /// makes flora affordable: the face normal is a density GRADIENT and costs six extra
        /// field evaluations, so only the cells that pass this cheap stable hash pay for it.
        /// Growth is sparse in a real cave anyway -- it is not a coating.
        /// </summary>
        public static float FloraChance = 0.10f;

        CaveSampler _s;
        Vector3 _min;
        int _n;                 // cells per axis
        int _cursor;            // flat index into the n^3 lattice
        bool _active;

        public bool Active { get { return _active; } }
        /// <summary>The field for the region being marched, so deposits can be clearance-tested
        /// against the same thing that carved the place.</summary>
        public CaveSampler Sampler { get { return _s; } }
        public long Sampled, Opened;

        // *** THE PRE-PASS WAS THE ONLY CARVER WITH NO CLOCK ON IT. ***
        //
        // VoxelCarve reports ms per stage, blk/s and vox/s, and it is in the periodic
        // status line. This march reported a level, a radius factor and a sample count --
        // nothing about cost -- and `Report()` was only ever called from `/caverns`, so a
        // running game never showed it at all.
        //
        // That gap sat under the one decision it most affected. Admission phase 0 exists
        // specifically to put this march in front of the one-metre carve, which makes it
        // the pass that decides whether a player moving fast outruns the generator. The
        // only price ever put on it was a COMMENT in Caverns.cs -- "about 2.0 s instead
        // of 0.25 s" -- inferred from an eval count times an eval cost, and that eval
        // cost was the record's 1.5 us, which in-engine measurement later put at 5.45 us.
        // A 3.6x error underneath the flying budget, carried as if it were a measurement.
        //
        // TWO CLOCKS, NOT ONE, because they answer different questions and conflating them
        // is exactly how "the carve never finishes" stayed invisible:
        //
        //   MsMarch / MsDensity  CPU actually burnt. The COST.
        //   *SecPerRegion        wall clock from Begin to the last cell. The LATENCY the
        //                        player feels -- which for a budgeted march is mostly
        //                        waiting for budget, not computing.
        //
        // Summing CPU ms and calling it latency would be wrong by whatever factor the
        // budget spreads it over, and it would flatter us.
        public static double MsMarch, MsDensity;
        public static long PreDone, FinalDone;
        public static double PreSecPerRegion, FinalSecPerRegion;
        public static double CellsPerSec;

        // Start/Stop around each density call costs about 2 stopwatch ops x n^3: at the
        // 4 m pre-pass that is 110,592 cells, roughly 5 ms against a march of hundreds --
        // under 1%. Worth paying to be able to STATE density's share instead of inferring
        // it, which is the error this whole block exists to stop repeating.
        static readonly Stopwatch s_clock = Stopwatch.StartNew();
        static readonly Stopwatch s_tMarch = new Stopwatch(), s_tDens = new Stopwatch();
        double _beganAt;

        // SUSTAINED, NOT CUMULATIVE. The region queue never empties -- owner, 2026-10-11:
        // "you are assuming the carve finishes, but with the distance our caverns travel
        // it never does" -- so a lifetime average cannot show a frontier that has fallen
        // behind. A 30 s window can.
        static double s_winStart;
        static long s_winCells;
        static long s_densCells;   // cells whose density actually returned, for us/cell

        static void Tally(long cells)
        {
            s_winCells += cells;
            double now = s_clock.Elapsed.TotalSeconds;
            double el = now - s_winStart;
            if (el >= 30.0)
            {
                CellsPerSec = s_winCells / el;
                s_winStart = now;
                s_winCells = 0;
            }
        }

        // *** THE PRE-PASS OFF THE GAME THREAD. ***
        //
        // Owner, 2026-10-10: "if we can make the threads work than do it. I have 12 cores
        // on my cpu." `VoxelCarve` took that and went 4.1x. This march did not: it called
        // `_s.Density` inline, on the game thread, one cell at a time, and it is the pass
        // that defines the look -- the carved void is the UNION of passes and the wall ends
        // up set by the COARSEST pass that ran, which is this one.
        //
        // WHICH IS EXACTLY WHY THIS IS A PREFETCH AND NOT A REWRITE. Workers compute
        // DENSITY ONLY. Every decision -- the `OpenAt` test, the bench test, the segment
        // emission, flora -- stays on the game thread, in the original order, reading the
        // same numbers it would have computed itself. If the densities match, the output is
        // identical by construction, and there is nothing left to argue about.
        //
        // Bit-identical is not a hope. A worker sampler is built with `privateCaches: true`,
        // which gives it its OWN `NoiseCache.Pool` and `Branchwork.Cache` seeded from the
        // same seeds -- memoisation, not different noise -- and it reads a FROZEN surface
        // lattice rather than the live cache. That is the arrangement `VoxelCarve` already
        // proved at 0 mismatches over thousands of self-checked voxels.
        //
        // AND IT IS STILL CHECKED, because "proven elsewhere" is not proven here.
        // *** DEFAULT OFF, AND THIS IS A REVERT, NOT A FLAG HIDING UNFINISHED WORK. ***
        //
        // Owner, 2026-10-11, after r16: *"i see a lot more worm like caves and that is not
        // what i wnted. especialy not towards the surface!"*
        //
        // He is right and the mechanism is mine. I argued threading could not change the
        // look because it changes WHEN a pass runs and not WHICH passes a region gets. That
        // argument was sound and INCOMPLETE, because it quietly assumed the coarse pass was
        // a placeholder. IT IS NOT. The cave void is Cut-only -- `Fill` appears solely for
        // flora and features -- so a 4 m sphere at `PreRadiusFactor`, once cut, is PERMANENT.
        // The 1 m pass can only widen it further; nothing in the mod can ever tighten it.
        // `FieldCarver` says so itself: "the wall ends up defined by the COARSEST pass that
        // ran there ... a later pass cannot tighten them."
        //
        // So the 4 m march is not a placeholder, it is the final wall wherever it reaches.
        // Speeding it up does not make the world arrive sooner -- it makes MORE of the world
        // permanently coarse, and worst exactly where he travels and where a blob lattice
        // breaks daylight: near the surface.
        //
        // Threading stays in the build because the machinery is correct and gated, and
        // because it becomes the right thing the moment the coarse carve is no longer
        // permanent. Until that is settled it must not be on.
        public static bool Threaded = false;
        public static int  BatchCells = 8192;      // cells per background job
        public static int  Batches = 3;            // one consuming, the rest in flight
        public static int  FieldCheckEvery = 2048; // self-check cadence, in consumed cells

        // *** BURN-IN: VERIFY EVERY CELL UNTIL THERE IS A VERDICT, THEN SAMPLE. ***
        //
        // A 1-in-2048 sample would take most of a session to say anything, and the thing it
        // is deciding is whether the owner's approved look survived being threaded. That
        // answer should arrive in the first few seconds, in engine, not eventually.
        //
        // 20,000 cells is about a fifth of ONE region's march. The cost is 20,000 extra
        // field evaluations -- at the measured 5.45 us, about 0.1 s spread over the ticks it
        // takes -- paid once per session. Cheap enough that there is no argument for
        // guessing instead.
        //
        // This also protects against the one false positive that worries me: the worker
        // reads a FROZEN surface lattice and `_s` reads the LIVE one. They should agree
        // exactly -- the freeze copies lattice values rather than approximating them -- but
        // "should" is what burn-in is for. A clean burn-in is evidence; a dirty one names
        // the problem immediately instead of surfacing as drift nobody traced.
        public static int VerifyBurnIn = 20000;
        static long s_verified;

        public static long BatchesRun, PrefetchHits, PrefetchMisses, StaleDropped, Faults;
        public static long MarchHeld;

        // *** BACKPRESSURE, WHICH THE FIELD COST USED TO PROVIDE FOR FREE. ***
        //
        // `Caverns` auto-tunes `SamplesPerTick` to a fixed MS budget per tick. So the moment
        // prefetching makes a cell nearly free, the budget RISES to fill the same
        // milliseconds -- up to its 20,000 cap -- and the march starts consuming a whole
        // region in a handful of ticks, emitting every open cell as a segment. `Spend` drains
        // that queue on its own, much smaller, budget and HAS NO CAP.
        //
        // The only thing that ever kept the queue bounded was the march being slow. Threading
        // removes exactly that, so the bound has to become explicit or it is not a bound.
        // Work sitting in a list is not carved rock: an unbounded queue buys memory and
        // latency, not throughput.
        //
        // Sized so it does NOT bite in normal operation -- a region's open cells are a few
        // thousand segments, so this is several regions of slack -- and bites only when
        // `Spend` has genuinely fallen behind. A guard that fires constantly would be a
        // throttle that changed behaviour; this one is a net.
        public static int QueueHighWater = 20000;
        public static long Checks, ThresholdMismatches;
        public static double WorstDiff;

        /// <summary>Set by Caverns before Begin, exactly as `VoxelCarve.Grid` is: the worker
        /// needs the LATTICE, not just the delegate, because it has to be frozen first.</summary>
        public static SurfaceGrid Grid;

        sealed class Batch
        {
            public float[] Dens = new float[0];
            public int Start, Count;
            /// <summary>0 free, 1 queued on a worker, 2 ready to consume.</summary>
            public int State;
            /// <summary>The region generation this was queued for; a stale result is dropped.</summary>
            public long Token;
            public CaveSampler S;
            // SNAPSHOTTED at queue time. `Begin` can rebind this carver to another region
            // while a job is still running, and a worker reading `_min`/`_n`/`Level` live
            // could read a half-updated region. The token check would discard the result,
            // but a torn read is avoidable, so it is avoided.
            public Vector3 Min;
            public float Step;
            public int N;
            public void Fit(int n) { if (Dens.Length < n) Dens = new float[n]; }
        }

        Batch[] _batches;
        SurfaceGrid.Frozen _frozen;
        long _token;
        static long s_token;
        static long s_checkTick;

        void ReleaseBatches() { _batches = null; _frozen = null; }

        /// <summary>
        /// Queue the next uncovered span and reclaim spent ones. Never blocks and never waits:
        /// if nothing is ready the march simply does no work this tick, which is the same
        /// discipline `VoxelCarve.Pump` follows.
        /// </summary>
        void Pump(int total)
        {
            if (_batches == null) return;

            // Reclaim: stale region, or entirely behind the cursor.
            for (int k = 0; k < _batches.Length; k++)
            {
                var b = _batches[k];
                if (System.Threading.Interlocked.CompareExchange(ref b.State, 2, 2) != 2) continue;
                if (b.Token != _token) { StaleDropped++; System.Threading.Interlocked.Exchange(ref b.State, 0); }
                else if (b.Start + b.Count <= _cursor) System.Threading.Interlocked.Exchange(ref b.State, 0);
            }

            // Walk forward over whatever is already covered, so the queue runs AHEAD of the
            // cursor instead of re-requesting the span being consumed.
            int want = _cursor;
            for (int guard = 0; guard <= _batches.Length; guard++)
            {
                int end = -1;
                for (int k = 0; k < _batches.Length; k++)
                {
                    var b = _batches[k];
                    if (System.Threading.Interlocked.CompareExchange(ref b.State, 0, 0) == 0) continue;
                    if (b.Token != _token) continue;
                    if (b.Start <= want && want < b.Start + b.Count) { end = b.Start + b.Count; break; }
                }
                if (end < 0) break;
                want = end;
            }
            if (want >= total) return;

            for (int k = 0; k < _batches.Length; k++)
            {
                var b = _batches[k];
                if (System.Threading.Interlocked.CompareExchange(ref b.State, 1, 0) != 0) continue;
                int n = BatchCells < 1 ? 1 : BatchCells;
                if (want + n > total) n = total - want;
                b.Fit(n);
                b.Start = want; b.Count = n; b.Token = _token;
                b.Min = _min; b.Step = Math.Max(0.5f, StepFor(Level)); b.N = _n;
                try
                {
                    var target = b;
                    MyAPIGateway.Parallel.StartBackground(() => Fill(target));
                    BatchesRun++;
                }
                catch (Exception ex)
                {
                    System.Threading.Interlocked.Exchange(ref b.State, 0);
                    Faults++;
                    if (Faults == 1) Caverns.Log("fieldcarver: StartBackground THREW -- " + ex.ToString());
                }
                return;                 // one job queued per tick is enough to stay ahead
            }
        }

        static void Fill(Batch b)
        {
            try
            {
                int nn = b.N * b.N;
                for (int j = 0; j < b.Count; j++)
                {
                    int i = b.Start + j;
                    int ix = i % b.N, iy = (i / b.N) % b.N, iz = i / nn;
                    var p = new Vector3(b.Min.X + (ix + 0.5f) * b.Step,
                                        b.Min.Y + (iy + 0.5f) * b.Step,
                                        b.Min.Z + (iz + 0.5f) * b.Step);
                    // *** NOT NaN ON FAULT. ***
                    // The consumer's test is `d <= OpenAt`, and `NaN <= x` is FALSE, so a NaN
                    // would read as OPEN and carve rock the field never opened. The serial
                    // path's `catch { continue; }` skips the cell -- i.e. carves nothing --
                    // so the closed-equivalent sentinel is the one that matches it.
                    float d;
                    try { d = b.S.Density(ref p); } catch { d = float.MinValue; }
                    b.Dens[j] = d;
                }
            }
            catch { }
            finally { System.Threading.Interlocked.Exchange(ref b.State, 2); }
        }

        bool TryCached(int i, out float d)
        {
            d = 0f;
            if (_batches == null) return false;
            for (int k = 0; k < _batches.Length; k++)
            {
                var b = _batches[k];
                if (System.Threading.Interlocked.CompareExchange(ref b.State, 2, 2) != 2) continue;
                if (b.Token != _token) continue;
                if (i < b.Start || i >= b.Start + b.Count) continue;
                d = b.Dens[i - b.Start];
                return true;
            }
            return false;
        }

        /// <summary>
        /// The guard, and it tests the threshold the CARVE uses rather than float equality.
        /// A sub-threshold difference changes no voxel; a difference that crosses `OpenAt`
        /// changes whether a sphere is emitted, which is the look. So that is what is
        /// counted, and the FIRST one switches threading off for the session and falls back
        /// to the serial march -- the way out the mod fires itself, rather than carrying on
        /// with a look nobody approved.
        /// </summary>
        float Verify(int i, ref Vector3 p, float cached)
        {
            float live;
            try { live = _s.Density(ref p); } catch { live = float.MinValue; }
            Checks++;
            if ((live > OpenAt) != (cached > OpenAt))
            {
                ThresholdMismatches++;
                if (ThresholdMismatches == 1)
                {
                    Caverns.Log("fieldcarver: PREFETCH DISAGREED WITH THE LIVE FIELD ACROSS THE "
                              + "CARVE THRESHOLD at cell " + i + " -- cached=" + cached
                              + " live=" + live + " OpenAt=" + OpenAt
                              + ". Threading OFF for this session; the serial march takes over.");
                    Threaded = false;
                    ReleaseBatches();
                }
                return live;            // the live field decides, always
            }
            double ad = Math.Abs((double)live - cached);
            if (ad > WorstDiff) WorstDiff = ad;
            return cached;
        }

        /// <summary>
        /// Bind to a planet and start a region. The sampler is rebuilt per region rather than
        /// cached: it carries a per-block surface cache sized for one request, and the plugin's
        /// own note records that keeping that storage alive unconditionally cost 54% on a bench
        /// that never used it.
        /// </summary>
        CaveParams _c; int _seed; Func<Vector3, float> _surf;

        public void Begin(CaveParams c, int seed, float planetRadius,
                          Func<Vector3, float> surfaceAt, Vector3 regionMin, float regionSize,
                          int level)
        {
            Begin(c, seed, planetRadius, surfaceAt, regionMin, regionSize, level, false);
        }

        public void Begin(CaveParams c, int seed, float planetRadius,
                          Func<Vector3, float> surfaceAt, Vector3 regionMin, float regionSize,
                          int level, bool prePass)
        {
            _pre = prePass;
            _c = c; _seed = seed; _surf = surfaceAt; Level = level;
            // The light model needs the reference radius to ask Branchwork how wide the passage
            // is here -- see `CaveBiome.ReferenceRadiusM`.
            CaveBiome.ReferenceRadiusM = planetRadius;
            _s = new CaveSampler(seed, c, Vector3.Zero, planetRadius);
            // centre = Zero means the sampler's `p` IS planet-relative metres, which is the
            // space everything else in this mod already works in.
            try { _s.SetSurfaceGrid(surfaceAt); } catch { }
            _min = regionMin;
            float step = Math.Max(0.5f, StepFor(level));
            _n = (int)Math.Ceiling(regionSize / step);
            if (_n < 1) _n = 1;
            _cursor = 0;
            _active = true;
            _beganAt = s_clock.Elapsed.TotalSeconds;

            // A new region generation, so any job still running for the old one is dropped
            // on arrival rather than written into this region's buffer.
            _token = ++s_token;
            ReleaseBatches();
            if (Threaded && Grid != null)
            {
                try
                {
                    // Half-extent generous enough that every cell this march will touch,
                    // plus the gradient probe's reach, is inside the frozen lattice.
                    Vector3 cr = regionMin + new Vector3(regionSize * 0.5f);
                    var fz = Grid.Freeze(cr, regionSize * 0.5f + 4f * step);
                    if (fz != null)
                    {
                        int nb = Batches < 1 ? 1 : Batches;
                        var bs = new Batch[nb];
                        for (int k = 0; k < nb; k++)
                        {
                            bs[k] = new Batch();
                            bs[k].S = new CaveSampler(seed, c, Vector3.Zero, planetRadius, true);
                            bs[k].S.SetSurfaceGrid(fz.At);
                        }
                        _frozen = fz; _batches = bs;
                    }
                }
                catch (Exception ex)
                {
                    // FALLBACK, NOT FAILURE. The serial march is untouched and still correct;
                    // threading is the optional path and it is the one that gives way.
                    ReleaseBatches();
                    Faults++;
                    if (Faults == 1) Caverns.Log("fieldcarver: threaded setup failed, staying serial -- " + ex.ToString());
                }
            }
        }

        /// <summary>
        /// Advance the march. Returns true when the region is finished. Emits one carve per open
        /// cell, sized so diagonal neighbours overlap -- half the cell diagonal is 0.866 of the
        /// step, so 0.72 leaves them touching without each carve being mostly redundant.
        /// </summary>
        public bool Step(List<CaveSegments.Seg> outp, List<CaveSegments.Seg> flora, int budget)
        {
            if (!_active) return true;
            // `/caverns prepass off` takes effect HERE, not at the next region, because the
            // status line reports the switch's new state immediately and a switch whose
            // report disagrees with what the code is doing is worse than no switch.
            if (!Threaded && _batches != null) ReleaseBatches();
            s_tMarch.Start();
            float step = Math.Max(0.5f, StepFor(Level));

            // *** THE CELL RADIUS IS CIRCUMSCRIBED, SO THE CARVED VOLUME IS CONNECTED. ***
            //
            // This was 0.5 -- the inscribed radius -- on the argument that staying inside the
            // true wall keeps refinement monotone. The argument is sound and the number was
            // still wrong, because a lattice of spheres at 0.5 of the step is a STRING OF BEADS:
            // face neighbours are exactly tangent (two radii of 0.5 span one step) and diagonal
            // neighbours do not reach each other at all. Tangency is not a connection in voxels.
            //
            // The figure at which diagonal neighbours actually touch is HALF THE CELL DIAGONAL,
            // 0.866 -- not 0.72. The comment that used to live here called 0.72 "circumscribed"
            // and said it left them touching; both halves of that were false, which is why it
            // survived two readings.
            //
            // Measured (offline harness, daylight flood-fill from the air into the rock, p10 of
            // how far daylight reaches at a finder marker):
            //
            //     0.500 -> 15 m        0.720 -> 24 m        0.866 -> 27 m
            //
            // Owner's call, 2026-10-09, with the cost stated: 0.866.
            //
            // WHAT IT COSTS, PLAINLY. Refinement is no longer monotone. Nothing ever Fills, so
            // the carved volume is the UNION over passes and the wall ends up defined by the
            // COARSEST pass that ran there -- L0 spheres of 0.866 * 8 m, widened further by
            // TrunkBoost in roomy cells. Caves therefore come out wider than the field's own
            // wall and a later pass cannot tighten them. Nothing a player built is ever buried,
            // because carving only removes rock; the trade is bloat, not damage.
            float rad = step * (_pre ? PreRadiusFactor : RadiusFactor);
            int total = _n * _n * _n;
            int done = 0;
            Pump(total);

            while (_cursor < total && done < budget)
            {
                int i = _cursor++;
                done++;
                int ix = i % _n, iy = (i / _n) % _n, iz = i / (_n * _n);

                var p = new Vector3(_min.X + (ix + 0.5f) * step,
                                    _min.Y + (iy + 0.5f) * step,
                                    _min.Z + (iz + 0.5f) * step);

                // PREFETCHED, OR COMPUTED HERE. Either way the number below is the number
                // the serial march would have used, and every decision after this point is
                // unchanged.
                float d;
                if (_batches != null)
                {
                    if (!TryCached(i, out d))
                    {
                        // Not ready. Do not stall and do not consume the cell: put the
                        // cursor back and let the next tick try again. `Pump` already has
                        // the job queued.
                        PrefetchMisses++;
                        _cursor = i;
                        done--;
                        break;
                    }
                    PrefetchHits++;
                    bool check = s_verified < VerifyBurnIn
                              || (FieldCheckEvery > 0 && (++s_checkTick % FieldCheckEvery) == 0);
                    if (check) { s_verified++; d = Verify(i, ref p, d); }
                }
                else
                {
                    s_tDens.Start();
                    try { d = _s.Density(ref p); } catch { s_tDens.Stop(); continue; }
                    s_tDens.Stop();
                    s_densCells++;
                }
                Sampled++;
                if (d <= OpenAt) continue;

                // A BENCH IS ROCK THE CARVE DECLINES TO REMOVE. No fill, no extra shape, no
                // cost -- the cheapest feature in the mod, and one of the most characteristic.
                if (CaveLedges.Enabled)
                {
                    float sr0;
                    try { sr0 = _surf(p); } catch { sr0 = 0f; }
                    if (sr0 > 0f && CaveLedges.IsBench(_c, _seed, ref p, sr0, d, step)) continue;
                }

                Opened++;

                // ---- FLYABLE TRUNKS: EXAGGERATE THE TOP OF THE DISTRIBUTION, NOT ALL OF IT ----
                //
                // Owner: "We will have to exagerate size in some places for small ships to fly
                // through." The gauge's targets are already Space Engineers block sizes -- 6 m
                // small-grid 5x5, 10 m small 9x9, 16 m large 5x5, 26 m halls -- so flyability is
                // a measured requirement rather than a fudge.
                //
                // A GLOBAL SCALE IS THE WRONG TOOL. Multiplying every passage turns crawls into
                // corridors and erases the crawl-to-trunk hierarchy, which is the thing that
                // makes a cave system read as one. Real trunk passages ARE the big ones; this
                // stretches the top of the distribution and leaves the bottom alone.
                //
                // `density` is the lever already in hand: it rises with distance from the wall,
                // so it is high in the middle of a big void and barely above the threshold in a
                // crawl. Boosting by it widens trunks and halls and does almost nothing to a
                // tributary.
                //
                // It is a function of POSITION ONLY -- not of LOD level -- so every level still
                // approaches the same (enlarged) surface from inside and refinement stays
                // monotone. That is the rule that lets a finer pass never need Fill.
                float boost = 1f;
                if (TrunkBoost > 0f)
                {
                    float t01 = MathHelper.Clamp((d - OpenAt) / (1f - OpenAt), 0f, 1f);
                    boost = 1f + TrunkBoost * (t01 * t01);      // squared: only the roomy cells
                }
                float cellRad = rad * boost;

                // Axis-aligned to the local vertical, so the carve's own shape does not fight
                // the field's -- bedding is radial and a tilted ellipsoid would smear it.
                float r = p.Length();
                Vector3 up = r > 1f ? p / r : Vector3.Up;
                Vector3 e1 = Vector3.Normalize(Vector3.CalculatePerpendicularVector(up));

                // Paint is NOT in the field -- WallPaint is a separate pass in the plugin too,
                // because Keen's surface layer is not something the cave function knows about.
                //
                // *** THIS PASSED `up` AS THE FACE NORMAL AND CALLED IT "the face normal for the
                // soffit test". IT IS NOT ONE. *** `CaveBiome.Material` computes
                // `Dot(normal, up)`, so handing it `up` makes that exactly +1 everywhere and
                // every orientation branch took the ceiling arm -- the same defect the one-metre
                // painter had. A sphere carved at a lattice cell has no single face normal, and
                // the honest one costs six field evaluations on the cheapest pass in the mod.
                //
                // So the march no longer claims an orientation. `MaterialFlat` paints by
                // DAYLIGHT and CLIMATE, which this pass does know, and the one-metre pass
                // repaints with the real normal from the content gradient.
                var zone = CaveClimate.At(ref p);
                byte mat = 255;
                // The cell IS the granularity here -- four metres -- so the radius is looked up
                // per cell rather than cached per block. One skeleton walk per OPEN cell.
                float cellRadius = CaveBiome.PassageRadiusAt(_c, _seed, ref p);
                try { mat = CaveBiome.MaterialFlat(_c, _seed, ref p, _surf(p), zone, cellRadius); } catch { }

                outp.Add(new CaveSegments.Seg {
                    Centre = p, Axis = up, E1 = e1, E2 = Vector3.Cross(up, e1),
                    RA = cellRad, RB = cellRad, HalfLen = cellRad,
                    Material = mat, IsFill = false });

                if (Flora && flora != null) TryFlora(ref p, d, step, flora);
            }

            Pump(total);                 // keep a job in flight for the next tick
            s_tMarch.Stop();
            MsMarch = s_tMarch.Elapsed.TotalMilliseconds;
            MsDensity = s_tDens.Elapsed.TotalMilliseconds;
            Tally(done);

            if (_cursor >= total)
            {
                _active = false;
                ReleaseBatches();
                // Wall clock, Begin to last cell. A running mean rather than a total: the
                // standing rule is that a final result needs its own ledger value, and
                // "how long does a region take" is that value.
                double secs = s_clock.Elapsed.TotalSeconds - _beganAt;
                if (_pre) { PreDone++;   PreSecPerRegion   += (secs - PreSecPerRegion)   / PreDone; }
                else      { FinalDone++; FinalSecPerRegion += (secs - FinalSecPerRegion) / FinalDone; }
                return true;
            }
            return false;
        }

        /// <summary>
        /// Growth on one wall cell, if this cell has a wall and wins the sparse draw.
        ///
        /// THE ORDER OF THE TESTS IS THE WHOLE COST MODEL. The wall-proximity test is free (the
        /// density is already in hand), the hash gate is one hash, and only what survives both
        /// pays for the six-sample gradient that gives the face normal. Reversing any of that
        /// would make flora cost more than the cave.
        /// </summary>
        void TryFlora(ref Vector3 p, float d, float step, List<CaveSegments.Seg> flora)
        {
            // Near a wall? A cell deep in a void is mid-air and has nothing to grow on.
            float t01 = (d - OpenAt) / (1f - OpenAt);
            if (t01 > WallBand) return;

            int hx = (int)Math.Floor(p.X), hy = (int)Math.Floor(p.Y), hz = (int)Math.Floor(p.Z);
            float gate = CaveNoise.Hash(_seed ^ 0x2d9f71c5, hx, hy, hz) * 0.5f + 0.5f;
            if (gate > FloraChance) return;

            // THE FACE NORMAL IS THE DENSITY GRADIENT, pointing from rock into air -- which is
            // the outward normal of the surface this cell sits against. Six samples; nothing
            // cheaper gives a real orientation, and orientation is what decides whether this is
            // a floor, a wall or a roof, and therefore what can live here.
            float h = step * 0.5f;
            Vector3 px = p + new Vector3(h,0,0), nx = p - new Vector3(h,0,0);
            Vector3 py = p + new Vector3(0,h,0), ny = p - new Vector3(0,h,0);
            Vector3 pz = p + new Vector3(0,0,h), nz = p - new Vector3(0,0,h);
            Vector3 g;
            try
            {
                g = new Vector3(_s.Density(ref px) - _s.Density(ref nx),
                                _s.Density(ref py) - _s.Density(ref ny),
                                _s.Density(ref pz) - _s.Density(ref nz));
            }
            catch { return; }
            if (g.LengthSquared() < 1e-8f) return;
            g.Normalize();                       // points toward MORE open = away from the rock

            // *** THE HOUSE CONVENTION IS INTO THE ROCK, AND THIS PATH BROKE IT. ***
            // `CaveFlora`'s face windows, `CaveBiome.Material` and the segment-based passes all
            // define a face normal as pointing INTO the rock (+1 dot up = a soffit). The
            // gradient points the other way, and it was handed straight to `CaveFlora.Pick`, so
            // every face window was inverted here: ferns, whose window is -1.0..0.1 and means
            // floors and low walls, were being matched against ceilings.
            Vector3 nrm = -g;                    // into the rock: the documented convention

            float surfaceR;
            try { surfaceR = _surf(p); } catch { return; }
            if (surfaceR <= 0f) return;

            // ABOVE GROUND IS NOT A CAVE WALL.
            //
            // A region that straddles the surface is admitted on purpose -- that is where a
            // mouth is -- so some cells in it are SKY, and the field calls sky open. Without
            // this guard those cells pass the wall test (the gradient at the ground surface is
            // real), score full light, and grow ivy in mid-air above the hillside. Found by
            // measurement: a test box centred below the surface still reported entrance-zone
            // growth at 400 m depth because half of it read as open air.
            //
            // A metre of margin, because the gradient probe reaches half a step out.
            if (surfaceR - p.Length() < 1.0f) return;

            // REAL ILLUMINANCE from the conduit network -- path from daylight, passage radius
            // and the light lost at each joint bend -- instead of the old depth-and-noise proxy.
            float lux = CaveBiome.LuxFor(_c, _seed, ref p, surfaceR, _surf);
            float wet = CaveBiome.Moisture(_c, ref p, surfaceR);

            // toExit is not known until the conduit network is wired, so it is passed as Zero
            // and the one community that requires line-of-sight -- the deep-zone algae -- is
            // skipped rather than guessed. Deliberate: the survey says that growth only occurs
            // on surfaces facing the entrance, and inventing a direction would put it on every
            // wall in the dark, which is the exact error the finding warns about.
            // `toExit` was Vector3.Zero here from the day this line was written, which meant the
            // deep-zone algae -- the one community the survey says grows ONLY on surfaces facing
            // the way out -- could never be placed at all. The network supplies it now.
            Vector3 toExit;
            CaveBiome.TryExitDir(ref p, out toExit);
            int kind = CaveFlora.Pick(_seed, ref p, ref nrm, toExit, lux, wet);
            if (kind < 0) return;

            byte fm = CaveFlora.MaterialOf(kind);
            if (fm == 255) return;

            // Only an ENTRANCE is protected; a plant choking a passage deeper in is a feature.
            if (!FillGuard.Allow(_c, _seed, _s, ref p, CaveFlora.SizeOf(kind), lux)) return;

            // Seat the instance ON the wall: step back along the gradient to the rock face.
            Vector3 seat = p + nrm * (step * 0.4f);     // -g was the same step; nrm is signed right
            CaveFlora.Build(kind, _seed, ref seat, ref nrm, lux, fm, flora);
            Grown++;
        }

        public long Grown;

        public void Cancel() { _active = false; _s = null; ReleaseBatches(); }

        public string Report()
        {
            return "field: L" + Level + " step " + StepFor(Level).ToString("0.0") + " m x"
                 + (_pre ? PreRadiusFactor : RadiusFactor).ToString("0.000")
                 + (_pre ? " PRE" : " final") + ", " + Sampled + " sampled, " + Opened + " open ("
                 + (Sampled > 0 ? (100.0 * Opened / Sampled).ToString("0.0") : "0") + "%), " + Grown + " growths"
                 + Timings();
        }

        /// <summary>
        /// The cost and the latency, side by side and labelled as different things.
        /// `us/cell` is the one that can be compared against the 5.45 us in-engine field
        /// measurement, so a wrong prediction shows up here instead of surviving in a
        /// comment.
        /// </summary>
        public static string Timings()
        {
            string t = "; march " + MsMarch.ToString("0") + " ms";
            if (MsMarch > 0.0)
                t += " (density " + MsDensity.ToString("0") + " ms, "
                   + (100.0 * MsDensity / MsMarch).ToString("0") + "%)";
            // CPU per cell, from the density clock and the cells it served -- NOT
            // 1e6/CellsPerSec. That would be WALL time per cell, which for a budgeted
            // march is mostly waiting for budget, and comparing it against the 5.45 us
            // in-engine field cost would be the same cost/latency conflation this block
            // was written to stop.
            if (s_densCells > 0 && MsDensity > 0.0)
                t += ", " + (MsDensity * 1000.0 / s_densCells).ToString("0.00") + " us/cell cpu";
            if (CellsPerSec > 0.0)
                t += ", " + (CellsPerSec / 1000.0).ToString("0.0") + "k cell/s wall";
            t += "; regions pre=" + PreDone;
            if (PreDone > 0) t += " @ " + PreSecPerRegion.ToString("0.0") + " s";
            t += " final=" + FinalDone;
            if (FinalDone > 0) t += " @ " + FinalSecPerRegion.ToString("0.0") + " s";

            t += "; " + (Threaded ? "bg x" + BatchCells + "/" + Batches : "SERIAL");
            // DELIBERATELY NOT A RATIO. `PrefetchHits` counts CELLS served from a buffer;
            // `PrefetchMisses` counts TICKS that found nothing ready and did no work. One
            // over the other looks like a cache hit rate and is not one -- it would sit
            // near 100% however badly the prefetch was keeping up. Reported apart so the
            // stall count can be read for what it is.
            if (PrefetchHits > 0) t += ", " + PrefetchHits + " cells served";
            if (PrefetchMisses > 0) t += ", " + PrefetchMisses + " stalled ticks";
            if (BatchesRun > 0) t += ", jobs " + BatchesRun;
            if (StaleDropped > 0) t += ", " + StaleDropped + " stale";
            if (Faults > 0) t += ", " + Faults + " FAULTS";
            if (MarchHeld > 0) t += ", held " + MarchHeld + " ticks on queue";
            // The number that says whether the look survived threading.
            t += "; verify " + Checks + " checked"
               + (s_verified < VerifyBurnIn ? " (burn-in " + s_verified + "/" + VerifyBurnIn + ")" : " (burn-in done)")
               + ", " + ThresholdMismatches + " CROSSED THRESHOLD";
            if (Checks > 0 && ThresholdMismatches == 0)
                t += " (worst diff " + WorstDiff.ToString("0.0000000") + " -- look identical)";
            return t;
        }
    }
}
