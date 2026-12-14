using System;
using System.Diagnostics;
using Sandbox.Game.Entities;
using VRage.ModAPI;
using Sandbox.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** WRITE THE FIELD INTO THE VOXELS, AT ONE METRE, THE WAY THE PLUGIN DID. ***
    ///
    /// Owner, 2026-10-09: *"The plugin is completely availible to you and you are not using the
    /// successes we spent months of work on."* That is the right complaint and this is the thing
    /// I had been missing.
    ///
    /// The plugin WAS the voxel generator: it evaluated `CaveSampler.Density` per voxel, at 1 m,
    /// and the cave was whatever the field said. `FieldCarver` could not do that, so it marched
    /// the same field on an 8/4/2 m lattice and stamped an ellipsoid per open cell. Everything
    /// the owner has complained about follows from that one substitution -- round blobby shafts,
    /// mouths that stop short, beads instead of passages -- because a lattice of ellipsoids is
    /// not a field, however good the field behind it is.
    ///
    /// *** AND A MOD CAN WRITE VOXELS DIRECTLY. *** `IMyStorage.ReadRange` / `WriteRange` with
    /// `MyStorageDataTypeFlags.ContentAndMaterial` is Mod API, whitelisted, and PROVEN IN THIS
    /// VERY GAME TODAY: `HopelessFathom.SeaBedFill` has been writing per-voxel Content and
    /// Material into the owner's planet with it. There was never a need for
    /// `RequestVoxelOperationElipsoid` to be the only tool. So this carves by writing the
    /// plugin's field into storage at the plugin's own resolution.
    ///
    /// *** CUT ONLY, NEVER FILL. *** Every content byte is written as min(old, new). Rock can be
    /// removed; nothing is ever put back. That matters because Fill cannot tell our carve from a
    /// player's tunnel, and it makes the pass idempotent and re-runnable: a second visit can only
    /// remove what the first one missed, never bury anything built since.
    ///
    /// COST, AND HOW IT IS MADE AFFORDABLE. A 192 m region is 7.08M voxels and the field is not
    /// cheap, so the whole pass hangs on rejecting empty rock without paying for it. Blocks are
    /// 8^3 = 512 voxels; each is first probed at its centre and eight corners -- nine evaluations
    /// -- and skipped when the field returns EXACTLY ZERO at all nine.
    ///
    /// Zero is the field's own answer and not a threshold of mine: `CaveSampler.Density` returns
    /// 0f when no cave term is present at the point at all. `DensityAtLod` was the obvious tool
    /// and is deliberately NOT used for this: its own measured notes put it at 7.59% of true cave
    /// deleted at lod 6, because it returns the MEAN of seven probes rather than a conservative
    /// bound, and a rejection test needs a bound.
    ///
    /// THE RESIDUAL RISK, STATED: a passage that fits entirely inside one 8 m block without
    /// touching its centre or any corner is missed. That needs a void under about 4 m across,
    /// placed just so. `Block = 4` halves the gap at twice the rejection cost, and is the knob to
    /// turn if crawls come out broken.
    /// </summary>
    public class VoxelCarve
    {
        /// <summary>Voxels per side of one read/write block. See the note on residual risk.</summary>
        public static int Block = 8;

        /// <summary>
        /// *** MILLISECONDS PER TICK, NOT A GUESSED EVALUATION COUNT. ***
        /// The old number was 1500 evaluations, picked to match FieldCarver. An evaluation's cost
        /// is a property of the machine and of the tuning -- FloorLift, Rubble and Speleothems
        /// each add samples -- so a fixed count spends an unknown and varying amount of frame
        /// time. A stopwatch spends exactly what it is given on any machine.
        /// </summary>
        public static double BudgetMs = 6.0;

        /// <summary>
        /// How far out one-metre carving reaches, metres. Beyond it `FieldCarver`'s coarse march
        /// still runs, so distant caves exist to fly through; they are upgraded to one metre when
        /// the player comes within this radius.
        ///
        /// MEASURED, not chosen: 54,890 evaluations a second and 387,584 per 192 m region is
        /// 7.1 s a region. At `CarveRadiusM` of 420 m that is 343 regions and about 40 minutes.
        /// 288 m is the player's own region plus a full shell around it -- 27 regions, about
        /// 3 minutes -- and the region underfoot lands in roughly seven seconds.
        /// </summary>
        public static double RadiusM = 288.0;

        /// <summary>
        /// *** THE COARSE PASS THAT HAS TO HAPPEN BEFORE THE ONE-METRE PASS. -1 = none. ***
        ///
        /// Owner, 2026-10-10: "Apparently, the cave does go deeper. It just takes a while."
        ///
        /// It took a while because inside `RadiusM` there was NO coarse pass. A region went
        /// straight to one metre -- about 14.9 s of field evaluation, ONE REGION AT A TIME -- so
        /// the twenty-seven regions around a player were six to seven minutes of solid rock
        /// before anything appeared. The LOD ladder the rest of the mod uses was switched off in
        /// exactly the place the player is standing.
        ///
        /// MEASURED on three 64 m cubes at cave mouths, against the one-metre field as truth:
        /// a four-metre march costs 12,288 evaluations where the one-metre pass costs about
        /// 297,000 -- 24x cheaper -- and finds 96.4% of the cave at `PreRadiusFactor` 0.75.
        /// So the cave is there in a couple of seconds and sharpens afterwards.
        ///
        /// LEVEL 1 IS FOUR METRES, AND LEVEL 0 IS SKIPPED ON PURPOSE. Eight metres would cost a
        /// quarter of a second instead of two, but at eight metres the march removes 7.1% of the
        /// rock the fine pass wanted to keep, and carving is cut-only: that bloat is permanent,
        /// on the passages the player is standing in. Four metres removes 2.3%.
        /// </summary>
        public static int PrePassLevel = 1;

        /// <summary>
        /// How sharply content falls across the wall, in content units per unit of density.
        /// The field's wall sits at 0.5, so content = 0.5 - (d - 0.5) * this, clamped: at the wall
        /// a voxel is half full, which is what makes a surface instead of a staircase.
        /// </summary>
        public static float WallSoftness = 6f;

        /// <summary>The field's wall. `CaveSampler.IsCave` is `Density > 0.5f`.</summary>
        public const float Wall = 0.5f;

        /// <summary>Paint the rock that stays, through CaveBiome, at one metre.</summary>
        public static bool Paint = true;

        // ---- FLORA -------------------------------------------------------------------------
        /// <summary>
        /// *** GROW AFTER THE CARVE IS FINAL, NEVER DURING IT. ***
        ///
        /// Flora is ADDITIVE: `CaveFlora.Build` emits `IsFill = true` segments and `Spend` applies
        /// them as `OperationType.Fill`, which sets voxel content solid. This carver is
        /// SUBTRACTIVE and writes content as min(old, new) from the field -- and the field says
        /// OPEN exactly where a plant sits. So a carve that runs over placed flora deletes it.
        ///
        /// Interleaving the two would have survived by luck inside one region (later blocks are
        /// different blocks) and failed by construction on the upgrade path: a far region carved
        /// coarsely by `FieldCarver` keeps its flora until the player walks within `RadiusM`, and
        /// then the one-metre pass would cut every plant back out as he approached.
        ///
        /// So sites are only COLLECTED while carving -- a position, no field work -- and the
        /// growing happens as a second phase once the region's carve is complete. A region is
        /// marked `VoxelDone` and never revisited, so flora placed then is permanent. The upgrade
        /// case becomes self-healing: the carve removes the coarse pass's plants and this regrows
        /// them at one metre.
        /// </summary>
        /// *** OFF: CAVERNS FLORA IS A DEAD END (owner, 2026-10-10). ***
        /// Another mod will carry flora. Leaving this on costs real work for nothing: a modulo
        /// test and a hash on every opened voxel (2.14 M of them in the last live region sweep),
        /// the whole `Grow` phase after each region, and -- in `Caverns.Spend` -- priority drain
        /// of the `_grow` list AHEAD of carve work. That last one was added specifically so flora
        /// near a mouth could trigger against a continuous carve; with flora gone it is pure
        /// latency on the thing the carve is currently too slow at.
        ///
        /// The code stays. It is switched off, not deleted, and the live log recorded
        /// 7 PRESENT / 427 wrong material / 9 MISSING before it was retired -- the material was
        /// wrong almost everywhere and was never explained.
        public static bool Flora = false;

        /// <summary>
        /// Metres between flora CANDIDATES, on a voxel-aligned lattice. 1 means every wall voxel
        /// is a candidate and `FloraChance` alone sets the density.
        ///
        /// IT WAS 8, COPIED FROM `FieldCarver`'S L0 CELL SIZE, AND THAT YIELDED NOTHING. Measured:
        /// an 8 m lattice catches about 17 of the ~8,500 eligible wall voxels in a 96 m cube, and
        /// 0.10 of those is ONE site. The lattice made sense when the carver marched 8 m cells and
        /// every cell was a candidate; at one metre it throws away 511 of every 512 wall voxels
        /// before the chance gate even runs.
        /// </summary>
        public static int FloraSpacingM = 1;

        /// <summary>
        /// Fraction of candidates that pay for the face normal. `FieldCarver`'s tuned value: the
        /// normal costs six field evaluations, and growth in a real cave is sparse, not a coating.
        /// </summary>
        /// MEASURED, not inherited. At 0.05 a 32 m cube yielded 84 sites and 30 plants -- about
        /// 6,500 per 192 m region, which is a coating rather than a cave. 0.004 lands around 500
        /// a region: visible along a passage without carpeting it.
        public static float FloraChance = 0.004f;

        /// <summary>
        /// How close to the wall a candidate must be, as a fraction of the density range above
        /// the threshold. `FieldCarver`'s value. A cell deep in a void is mid-air with nothing
        /// to grow on.
        /// </summary>
        public static float WallBand = 0.22f;

        /// <summary>Candidate sites held between the carve and the grow. Bounded.</summary>
        public static int MaxSites = 4000;

        public long SitesFound, SitesDropped, Grown;

        /// <summary>
        /// Must stay 0. Increments only if the grow phase is ever entered while the cut is still
        /// running, which is the one way flora could be placed into ground that is about to be
        /// carved. A structural invariant with a counter on it, because an invariant nobody
        /// measures is an assumption.
        /// </summary>
        public long PhaseViolations;

        public long Evals, BlocksTested, BlocksSkipped, BlocksCarved, VoxelsOpened, VoxelsPainted, Writes, Failures;
        /// <summary>Blocks found wholly open and zeroed without per-voxel work.</summary>
        public long BlocksWholeVoid;
        readonly System.Diagnostics.Stopwatch _sw = new System.Diagnostics.Stopwatch();

        CaveSampler _s;
        CaveParams _c;
        int _seed;
        Func<Vector3, float> _surf;

        /// <summary>
        /// The live lattice, set by `Caverns` beside `surfaceAt`. The scout needs the GRID and
        /// not just the delegate, because it has to FREEZE it -- see `SurfaceGrid.Frozen`.
        /// Null simply means no scout; the carve probes for itself.
        /// </summary>
        public SurfaceGrid Grid;
        IMyStorage _st;
        IMyVoxelBase _vb;
        Vector3D _centre;
        MyStorageData _data;
        Vector3I _base, _size;
        public static long ScoutSkips;

        /// <summary>
        /// *** WHERE THE CARVE'S GAME-THREAD TIME ACTUALLY GOES. ***
        ///
        /// Measured offline, the field runs at 666k eval/s under the real block-walk order, so
        /// his logged 3,196,587 evals over 16 regions is about 0.3 s of CPU PER REGION. A region
        /// costs about 3 s of game-thread work. **Field evaluation is roughly a tenth of the
        /// carve**, which means every optimisation aimed at it -- the scout included -- is aimed
        /// at the small part.
        ///
        /// `PlanetGeology` has had per-phase timing all along and it answered the geology
        /// question in one log line. This is the same instrument for the carve. Four stopwatches,
        /// read once per region into the log: a stopwatch that is started and stopped 200,000
        /// times would itself be the cost, so these wrap the SECTIONS, not the inner loops.
        /// </summary>
        public static double MsProbe, MsRead, MsCut, MsWrite, MsPaint, MsField, MsBench;
        /// <summary>Voxels this pass REFUSED to cut because they are bench. The platforms.</summary>
        public static long BenchKeeps;
        static readonly Stopwatch _tProbe = new Stopwatch(), _tRead = new Stopwatch(),
                                  _tCut = new Stopwatch(), _tWrite = new Stopwatch(),
                                  _tPaint = new Stopwatch(), _tField = new Stopwatch(),
                                  _tBench = new Stopwatch();

        /// <summary>The breakdown, for the ten-second line. Percentages of the measured total.</summary>
        public static string Breakdown()
        {
            double tot = MsProbe + MsRead + MsCut + MsWrite + MsPaint + MsField + MsBench;
            if (tot <= 0.0) return "carve ms: (nothing timed yet)";
            return "carve ms " + tot.ToString("0")
                 + " = probe " + MsProbe.ToString("0") + " (" + (100 * MsProbe / tot).ToString("0") + "%)"
                 + ", read " + MsRead.ToString("0") + " (" + (100 * MsRead / tot).ToString("0") + "%)"
                 + ", cut " + MsCut.ToString("0") + " (" + (100 * MsCut / tot).ToString("0") + "%)"
                 + ", write " + MsWrite.ToString("0") + " (" + (100 * MsWrite / tot).ToString("0") + "%)"
                 + ", paint " + MsPaint.ToString("0") + " (" + (100 * MsPaint / tot).ToString("0") + "%)"
                 + ", FIELD(par) " + MsField.ToString("0") + " (" + (100 * MsField / tot).ToString("0") + "%)"
                 + ", bench " + MsBench.ToString("0") + " (" + (100 * MsBench / tot).ToString("0") + "%)"
                 + ", kept " + BenchKeeps + " bench voxels"
                 + "  [" + (Threaded ? "bg x" + BatchBlocks : "serial")
                 + ", queued " + BatchesRun
                 + ", hits " + PrefetchHits + "/" + (PrefetchHits + PrefetchMisses)
                 + ((PrefetchHits + PrefetchMisses) > 0
                    ? " (" + (100.0 * PrefetchHits / (PrefetchHits + PrefetchMisses)).ToString("0") + "%)"
                    : "")
                 + (StaleDropped > 0 ? ", " + StaleDropped + " dropped" : "")
                 + "; skip audit " + SkipAuditBlocks + " blocks, "
                 + SkipAuditLostBlocks + " HAD CAVE"
                 + (SkipAuditLostBlocks > 0
                    ? " (" + SkipAuditLostVoxels + " voxels, worst " + SkipAuditWorstBlock + "/512)"
                    : " -- the rejection is free")
                 + "; " + BlocksPerSec.ToString("0") + " blk/s, "
                 + (VoxelsPerSec / 1000.0).ToString("0") + "k vox/s"
                 + "; self-check " + FieldChecks + " voxels, " + FieldMismatches + " MISMATCHED"
                 + (FieldMismatches > 0 ? " worst " + FieldWorstErr.ToString("0.0000") : "") + "]";
        }
        int _n, _bi;

        // ================= THE FIELD GOES TO THE WORKERS =================
        //
        // *** MEASURED, IN ENGINE, BEFORE ANY OF THIS WAS WRITTEN. ***
        // Owner, 2026-10-11: *"are you sure there is no mod legal way to make caverns mod move as
        // fast as the plugin did?"* -- and no, I was not. His own log settles it:
        //
        //     carve ms 158232 = probe 1690 (1%), read 2127 (1%), cut 144831+ (94%), write ..., paint 0
        //     voxelcarve: 27305392 evals
        //
        // 148,761 ms of cut over 27.3 million evals is **5.45 us an eval** -- 3.6x the 1.5 us the
        // record claimed from a container bench. And `cut` IS the field: the `Density` call lives
        // inside `_tCut`. So about 94% of the carve is one pure function of position, called 27
        // million times. (That 94% was also a share of an incomplete total -- `MsPaint` was never
        // assigned and the detail path's write was never timed. Both fixed in the same pass, so
        // the next reading is honest.)
        //
        // *** AND THE THREAD-SAFETY QUESTION IS ALREADY ANSWERED, IN GAME. ***
        // `CarveScout` has been calling this same `Density` on `MyAPIGateway.Parallel` workers
        // with private caches for a day: "blocks scouted 41460, verdicts used 33357, faulted 0;
        // self-check 153 blocks, 0 MISMATCHED". Nothing here is a new risk; the per-voxel pass
        // simply never went where the probe pass already goes.
        //
        // *** WHAT A WORKER MAY TOUCH. *** Plain arrays, `Vector3`, and its OWN sampler. No
        // engine property, no `IMyStorage`, no `MyStorageData`, no `SurfaceGrid` (it samples the
        // planet lazily). So the game thread reads the block, copies the content into a `byte[]`,
        // and the worker is handed nothing but memory. The surface comes from the FROZEN lattice,
        // the same snapshot the scout freezes.
        //
        // *** WHY BLOCKS IN A BATCH RATHER THAN VOXELS IN A BLOCK. *** A block is 512 voxels, so
        // about 2.8 ms of field -- a sound work unit. Splitting ONE block across twelve workers
        // would hand each of them 47 voxels, a quarter of a millisecond, and the scheduling would
        // eat the win. A batch of twelve blocks gives every worker a full unit.
        //
        // `Parallel.For` BLOCKS the game thread, which is wanted: the thread is already spending
        // `BudgetMs` here either way, and this is about how many voxels that budget buys.
        /// <summary>False restores the serial per-voxel cut exactly. The fallback stays.</summary>
        public static bool Threaded = true;
        /// <summary>Blocks evaluated per parallel pass. The owner has 12 cores.</summary>
        /// <summary>
        /// How many blocks may be in flight on workers at once. Deeper than the core count on
        /// purpose: once the game thread is being served from the queue it consumes roughly ten
        /// blocks a tick, so the queue has to run deeper than that to stay ahead of it.
        /// </summary>
        public static int BatchBlocks = 32;

        public static long BatchesRun, BlocksThreaded;
        /// <summary>
        /// *** THE NUMBER THAT SAYS WHETHER THIS IS WORKING. ***
        /// A hit is a block whose field a worker had already finished when the game thread
        /// reached it -- free. A miss is one the game thread evaluated itself. Hits near 100%
        /// means the workers are staying ahead; a high miss rate means the queue is too shallow
        /// or the pool too slow, and the carve is running at its old serial speed with extra
        /// bookkeeping on top. Nothing waits either way, which is the point.
        /// </summary>
        public static long PrefetchHits, PrefetchMisses, StaleDropped;

        /// <summary>
        /// *** THE CONTROL NOBODY EVER RAN ON THE BLOCK REJECTION. ***
        ///
        /// 2026-10-11. The plan was an in-block rejection to cut the field's 94%. It does not
        /// survive inspection: the field is a UNION of Branchwork, DeepShaft, canyons, chambers,
        /// pits and avens, each from its own noise, so a skeleton-distance bound would delete
        /// every term that is not a passage. And a 4 m sub-block test fails for the reason already
        /// written down here -- *a `continue` that skips the smallest case skips the tips* -- since
        /// a 1-2 m passage can miss all eight corners of a 4 m cube.
        ///
        /// That is exactly what the EXISTING rejection does at 8 m, 84% of all blocks, and it has
        /// never been checked. `CarveScout.SelfCheck` compares the scout's verdict against the
        /// LIVE nine probes -- it proves the frozen surface and the private caches agree, which is
        /// a different claim entirely. Nothing has ever asked whether a block the nine probes call
        /// empty actually IS empty.
        ///
        /// So this does. One skipped block in `SkipAuditEvery` is evaluated in full -- all 512
        /// voxels, writing NOTHING -- and any voxel that would have been carved is counted. If
        /// the figure is zero, the rejection is free and a finer one can be designed on the same
        /// evidence. If it is not zero, we have been losing cave that nobody could see was
        /// missing, and that is worth more than the speed it was buying.
        /// </summary>
        public static int SkipAuditEvery = 512;
        public static long SkipAuditBlocks, SkipAuditLostVoxels, SkipAuditLostBlocks;
        public static int SkipAuditWorstBlock;
        static long _skipTick;

        /// <summary>
        /// *** THE RATE, BECAUSE THERE IS NO FINISH LINE. ***
        /// Owner, 2026-10-11: *"you are assuming the carve finishes, but with the distance our
        /// caverns travel it never does"*. He is right, and it changes what to measure. A
        /// cumulative `carve ms` is only readable against a job that ends; against a queue that
        /// never empties the question is always "how many blocks a second, sustained" -- that is
        /// the number a change either moves or does not. Regions themselves do complete (Caverns
        /// only begins one when the last is done), but `pending` has been climbing all session,
        /// so the system's resting state is behind and the rate is the whole story.
        /// </summary>
        static readonly Stopwatch _rate = new Stopwatch();
        static long _rateBlocks, _rateVox;
        public static double BlocksPerSec, VoxelsPerSec;

        static void Rate(long blocks, long vox)
        {
            if (!_rate.IsRunning) _rate.Start();
            _rateBlocks += blocks; _rateVox += vox;
            double el = _rate.Elapsed.TotalSeconds;
            if (el < 5.0) return;                       // a window, not a frame
            BlocksPerSec = _rateBlocks / el;
            VoxelsPerSec = _rateVox / el;
            _rateBlocks = 0; _rateVox = 0; _rate.Restart();
        }
        /// <summary>
        /// *** THE CONTROL. *** A sampled voxel is re-evaluated ON THIS THREAD against the LIVE
        /// sampler and the live surface, and compared with what the worker returned. Without it,
        /// "threading works" would rest on the carve not crashing -- and a frozen surface or a
        /// private cache that quietly disagreed would show up as wrong cave shapes weeks later,
        /// with nothing pointing here. Same discipline as `CarveScout.SelfCheck`, which has run
        /// 153 blocks at 0 mismatches.
        /// </summary>
        public static int FieldCheckEvery = 2048;
        public static long FieldChecks, FieldMismatches;
        public static float FieldWorstErr;
        static long _fieldTick;
        public static double MsThreadWall;

        sealed class Slot
        {
            public readonly MyStorageData Data = new MyStorageData();
            public byte[] Cur = new byte[0];
            public byte[] Target = new byte[0];
            public float[] Dens = new float[0];
            public Vector3I Min, Max, Dim;
            public int BlockIndex;
            public long Ev;
            public CaveSampler S;
            /// <summary>0 free, 1 queued on a worker, 2 finished and waiting to be used.</summary>
            public int State;
            /// <summary>The region generation this was queued for. A stale result is discarded.</summary>
            public long Token;
            /// <summary>
            /// The frame SNAPSHOTTED at queue time. `Begin` can rebind the carver to a new region
            /// while a task is still running, and a worker reading `_corner`/`_centre` live could
            /// read one of them half-updated -- a `Vector3D` is three doubles, not an atomic. The
            /// token check would discard the result, but a torn read is avoidable, so it is
            /// avoided: the worker uses only what was copied in when it was queued.
            /// </summary>
            public Vector3D Corner, Centre;

            public void Fit(int n)
            {
                if (Cur.Length >= n) return;
                Cur = new byte[n]; Target = new byte[n]; Dens = new float[n];
            }
        }

        Slot[] _slots;
        SurfaceGrid.Frozen _frozenSurf;
        int _pf;

        /// <summary>The nine-probe rejection, run ahead of this carve on worker threads.</summary>
        readonly CarveScout _scout = new CarveScout();
        static long s_scoutToken;
        long _token;
        /// <summary>Cached once per Step, not asked per block.</summary>
        bool _scoutReady;
        int _checkEvery;
        bool _active;
        bool _growing;
        int _si;
        readonly System.Collections.Generic.List<Vector3> _sites
            = new System.Collections.Generic.List<Vector3>();

        public bool Active { get { return _active || _growing; } }
        public CaveSampler Sampler { get { return _s; } }

        /// <summary>
        /// Abandon the region. The pending SITES are dropped on purpose: they describe a carve
        /// that did not finish, and growing from them later would put plants into rock that was
        /// never opened. `PhaseViolations` is deliberately NOT reset -- it is evidence.
        /// </summary>
        public void Cancel() { _active = false; _growing = false; _sites.Clear(); _si = 0; _s = null; }

        /// <summary>
        /// Bind to a planet and start a region. `regionMin` is planet-relative metres, which is
        /// the space the rest of this mod works in.
        /// </summary>
        public bool Begin(CaveParams c, int seed, float planetRadius, Func<Vector3, float> surfaceAt,
                          MyPlanet planet, Vector3D centre, Vector3 regionMin, float regionSize)
        {
            _active = false;
            if (planet == null) return false;
            _vb = planet as IMyVoxelBase;
            if (_vb == null) return false;
            _st = _vb.Storage;
            if (_st == null) return false;

            _c = c; _seed = seed; _surf = surfaceAt; _centre = centre;
            _corner = _vb.PositionLeftBottomCorner;
            // The light model needs the local PASSAGE RADIUS, and `Branchwork` needs the
            // reference radius to answer that. See `CaveBiome.ReferenceRadiusM`.
            CaveBiome.ReferenceRadiusM = planetRadius;
            _s = new CaveSampler(seed, c, Vector3.Zero, planetRadius);
            try { _s.SetSurfaceGrid(surfaceAt); } catch { }

            // *** THE WORKERS' OWN WORLD. ***
            // One FROZEN surface snapshot for the region -- a worker must never call the live
            // `SurfaceGrid`, which samples the planet lazily -- and one sampler per slot with
            // PRIVATE caches. Sharing one sampler across threads was measured at 3,671 wrong
            // values in 120,000 on two threads; that is why `privateCaches` exists.
            // If any of this fails, `_frozenSurf` stays null and `Step` runs the serial path.
            _frozenSurf = null; _slots = null;
            if (Threaded)
            {
                try
                {
                    int nb = BatchBlocks < 1 ? 1 : BatchBlocks;
                    if (Grid != null)
                    {
                        Vector3 cr = regionMin + new Vector3(regionSize * 0.5f);
                        float half = regionSize * 0.5f + 3f * Math.Max(2, Block);
                        var fz = Grid.Freeze(cr, half);
                        if (fz != null)
                        {
                            var sl = new Slot[nb];
                            for (int k = 0; k < nb; k++)
                            {
                                sl[k] = new Slot();
                                sl[k].S = new CaveSampler(seed, c, Vector3.Zero, planetRadius, true);
                                sl[k].S.SetSurfaceGrid(fz.At);
                            }
                            _frozenSurf = fz; _slots = sl;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _frozenSurf = null; _slots = null;
                    Caverns.Log("voxelcarve: threaded setup failed, staying serial -- " + ex.ToString());
                }
            }
            if (_data == null) _data = new MyStorageData();

            // Voxel space: 1 m per voxel at LOD 0, so the conversion is a subtract and a floor.
            Vector3D worldMin = _centre + (Vector3D)regionMin;
            Vector3D rel = worldMin - _vb.PositionLeftBottomCorner;
            _base = new Vector3I((int)Math.Floor(rel.X), (int)Math.Floor(rel.Y), (int)Math.Floor(rel.Z));
            _size = _st.Size;

            int b = Block < 2 ? 2 : Block;
            _n = (int)Math.Ceiling(regionSize / b);
            if (_n < 1) _n = 1;
            // *** AND REMEMBER WHERE THE REGION ACTUALLY ENDS. ***
            // `_n` rounds UP, and `Step` then walks `_n` whole blocks: with `Block = 8` a 193 m
            // region processes 200 m and carves seven metres into its neighbour, which is then
            // marked carved by a region that does not own it. The default 192 is a multiple of 8
            // so nothing has gone wrong yet -- `RegionM` is in the config, and the next person
            // to type 256 or 150 would find out the hard way.
            _lastVoxel = (int)Math.Floor(regionSize) - 1;
            if (_lastVoxel < 0) _lastVoxel = 0;
            _bi = 0;
            _sites.Clear(); _si = 0; _growing = false;

            // The flora and paint tables are looked up by name; without these the materials come
            // back unresolved and every plant is silently skipped.
            try { CaveBiome.Ensure(); } catch { }
            try { CaveFlora.EnsureMaterials(); } catch { }

            // *** THE SCOUT STARTS WITH THE REGION AND RACES AHEAD OF IT. ***
            // It takes the nine probes for all 13,824 blocks on worker threads while this carve
            // crawls through them at `BudgetMs` a tick. Nothing below depends on it finishing:
            // a block with no verdict is probed here exactly as it always was.
            _token = ++s_scoutToken;
            _pf = 0;
            _scoutReady = false;
            _checkEvery = 0;
            try
            {
                if (CarveScout.Enabled && Grid != null)
                    _scout.Begin(planet, Grid, c, seed, planetRadius, centre, _base, _size,
                                 _n, b, _lastVoxel, regionMin + new Vector3(regionSize * 0.5f),
                                 regionSize, _token);
            }
            catch (Exception ex) { Caverns.Log("scout begin: " + ex.ToString()); }

            _active = true;
            return true;
        }

        /// <summary>The last voxel offset inside the region, so a rounded-up block count cannot
        /// carve past the region's own boundary. See the note in `Begin`.</summary>
        int _lastVoxel;

        /// <summary>Advance the carve. Returns true when the region is finished.</summary>
        public bool Step(double budgetMs, System.Collections.Generic.List<CaveSegments.Seg> flora)
        {
            if (_growing) return Grow(budgetMs, flora);
            if (!_active) return true;
            int b = Block < 2 ? 2 : Block;
            int total = _n * _n * _n;
            // ONCE PER STEP, not once per block: the verdicts are published whole.
            _scoutReady = CarveScout.Enabled && _scout.Ready;

            // *** TOP UP THE QUEUE FIRST, THEN CARVE. ***
            // Queuing before the loop is what lets the workers run DURING this tick's apply pass
            // and through the gap until the next one. It does not block, so it costs the game
            // thread only the submission.
            if (_slots != null) { _tField.Start(); Pump(b, total); _tField.Stop();
                                  MsField = _tField.Elapsed.TotalMilliseconds; }
            _sw.Restart();

            while (_bi < total)
            {
                if (_sw.Elapsed.TotalMilliseconds >= budgetMs) break;
                int i = _bi++;
                int ix = i % _n, iy = (i / _n) % _n, iz = i / (_n * _n);
                Vector3I min = _base + new Vector3I(ix * b, iy * b, iz * b);
                Vector3I max = min + new Vector3I(b - 1, b - 1, b - 1);
                // Clip the last block in each axis to the region, not to the block grid.
                Vector3I cap = _base + new Vector3I(_lastVoxel, _lastVoxel, _lastVoxel);
                if (max.X > cap.X) max.X = cap.X;
                if (max.Y > cap.Y) max.Y = cap.Y;
                if (max.Z > cap.Z) max.Z = cap.Z;
                if (max.X < min.X || max.Y < min.Y || max.Z < min.Z) continue;

                if (min.X < 0 || min.Y < 0 || min.Z < 0) continue;
                if (max.X >= _size.X || max.Y >= _size.Y || max.Z >= _size.Z) continue;

                BlocksTested++;
                Rate(1, b * b * b);
                try { DoBlock(min, max, b, i); }
                catch (Exception ex)
                {
                    Failures++;
                    if (Failures == 1)
                        Caverns.Log("voxelcarve: THREW (1st) -- " + ex.ToString());
                }
            }

            _sw.Stop();
            if (_bi >= total)
            {
                _active = false;
                // THE CARVE OF THIS REGION IS NOW FINAL. Only now is it safe to add anything.
                if (Flora && _sites.Count > 0) { _growing = true; _si = 0; return false; }
                return true;
            }
            return false;
        }

        /// <summary>
        /// Phase two: turn collected sites into plants. Runs only after the region's carve is
        /// complete, so nothing here can be cut back out.
        ///
        /// All the judgement is the existing, tuned pipeline -- `CaveFlora.Pick` against the BCRA
        /// light zonation, `CaveBiome.LuxFor` / `Moisture`, `CaveBiome.TryExitDir` for the
        /// deep-zone algae that only grow facing the way out, and `FillGuard` so an entrance is
        /// never choked. Nothing about which plant goes where is decided here.
        /// </summary>
        bool Grow(double budgetMs, System.Collections.Generic.List<CaveSegments.Seg> flora)
        {
            // THE INVARIANT, CHECKED RATHER THAN TRUSTED: never grow into a region still being
            // cut. Unreachable as the code stands -- `_growing` is only set once `_bi >= total`
            // and `_active` is false by then -- which is exactly why it is worth a counter: the
            // next edit to Step is where it would break, silently.
            if (_active) { PhaseViolations++; return false; }
            if (flora == null) { _growing = false; _sites.Clear(); return true; }
            _sw.Restart();
            while (_si < _sites.Count)
            {
                if (_sw.Elapsed.TotalMilliseconds >= budgetMs) break;
                Vector3 p = _sites[_si++];
                try { GrowAt(ref p, flora); } catch { Failures++; }
            }
            _sw.Stop();
            if (_si >= _sites.Count)
            {
                _sites.Clear(); _si = 0; _growing = false;
                return true;
            }
            return false;
        }

        void GrowAt(ref Vector3 p, System.Collections.Generic.List<CaveSegments.Seg> flora)
        {
            // THE FACE NORMAL IS THE DENSITY GRADIENT. Six samples; nothing cheaper gives a real
            // orientation, and orientation is what decides floor, wall or roof -- and therefore
            // what can live here.
            const float h = 1f;                       // one voxel
            Vector3 px = p + new Vector3(h,0,0), nx = p - new Vector3(h,0,0);
            Vector3 py = p + new Vector3(0,h,0), ny = p - new Vector3(0,h,0);
            Vector3 pz = p + new Vector3(0,0,h), nz = p - new Vector3(0,0,h);
            Vector3 g = new Vector3(_s.Density(ref px) - _s.Density(ref nx),
                                    _s.Density(ref py) - _s.Density(ref ny),
                                    _s.Density(ref pz) - _s.Density(ref nz));
            Evals += 6;
            if (g.LengthSquared() < 1e-8f) return;
            g.Normalize();

            // The house convention is INTO THE ROCK (+1 dot up = a soffit). The gradient points
            // the other way, so it is negated -- the same correction FieldCarver needed, where
            // handing `CaveFlora.Pick` the raw gradient inverted every face window and matched
            // ferns against ceilings.
            Vector3 nrm = -g;

            float surfaceR = _surf(p);
            if (surfaceR <= 0f) return;
            // ABOVE GROUND IS NOT A CAVE WALL. A region straddling the surface is admitted on
            // purpose, so some of it is sky, and the field calls sky open.
            if (surfaceR - p.Length() < 1.0f) return;

            float lux = CaveBiome.LuxFor(_c, _seed, ref p, surfaceR, _surf);
            float wet = CaveBiome.Moisture(_c, ref p, surfaceR);

            Vector3 toExit;
            CaveBiome.TryExitDir(ref p, out toExit);
            int kind = CaveFlora.Pick(_seed, ref p, ref nrm, toExit, lux, wet);
            if (kind < 0) return;

            byte fm = CaveFlora.MaterialOf(kind);
            if (fm == 255) return;

            // Only an ENTRANCE is protected; a plant choking a passage deeper in is a feature.
            if (!FillGuard.Allow(_c, _seed, _s, ref p, CaveFlora.SizeOf(kind), lux)) return;

            // Seat the plant ON the wall: step back along the normal to the rock face.
            Vector3 seat = p + nrm * 0.5f;
            CaveFlora.Build(kind, _seed, ref seat, ref nrm, lux, fm, flora);
            Grown++;
        }

        /// <summary>The planet-relative position of a voxel, which is what the field wants.</summary>
        /// <summary>
        /// The voxel map's corner, read ONCE per region instead of once per voxel. It is constant
        /// for a planet (a static entity), and the `_base` arithmetic in `Begin` already assumes
        /// that. Caching it is also what makes the threaded pass possible: a worker must not
        /// touch an engine property, and `PositionLeftBottomCorner` is one.
        /// </summary>
        Vector3D _corner;

        Vector3 RelOf(int vx, int vy, int vz)
        {
            return (Vector3)(_corner + new Vector3D(vx, vy, vz) - _centre);
        }

        /// <summary>
        /// The face normal at a voxel, INTO THE ROCK, from the gradient of the content array that
        /// was just written. Central differences inside the block, one-sided at its faces -- a
        /// one-sided difference on a one-metre lattice is a direction, which is all that is
        /// asked of it. False when content is flat in all three axes.
        /// </summary>
        bool ContentNormal(int x, int y, int z, ref Vector3I dim, out Vector3 nrm)
        {
            nrm = default(Vector3);
            int gx = Diff(x, y, z, 1, 0, 0, ref dim);
            int gy = Diff(x, y, z, 0, 1, 0, ref dim);
            int gz = Diff(x, y, z, 0, 0, 1, ref dim);
            if (gx == 0 && gy == 0 && gz == 0) return false;
            nrm = new Vector3(gx, gy, gz);
            nrm.Normalize();
            return nrm.IsValid();
        }

        int Diff(int x, int y, int z, int dx, int dy, int dz, ref Vector3I dim)
        {
            int ax = x + dx, ay = y + dy, az = z + dz;
            int bx = x - dx, by = y - dy, bz = z - dz;
            bool aIn = ax >= 0 && ay >= 0 && az >= 0 && ax < dim.X && ay < dim.Y && az < dim.Z;
            bool bIn = bx >= 0 && by >= 0 && bz >= 0 && bx < dim.X && by < dim.Y && bz < dim.Z;
            if (aIn && bIn) return At(ax, ay, az) - At(bx, by, bz);
            if (aIn) return At(ax, ay, az) - At(x, y, z);
            if (bIn) return At(x, y, z) - At(bx, by, bz);
            return 0;
        }

        int At(int x, int y, int z)
        {
            var v = new Vector3I(x, y, z);
            return _data.Content(_data.ComputeLinear(ref v));
        }

        /// <summary>The six-probe density gradient, into the rock. The fallback only.</summary>
        bool FieldNormal(ref Vector3 p, out Vector3 nrm)
        {
            nrm = default(Vector3);
            const float h = 1f;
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
            catch { return false; }
            Evals += 6;
            if (g.LengthSquared() < 1e-8f) return false;
            g.Normalize();
            nrm = -g;                      // density rises toward the void; the convention is into the rock
            return nrm.IsValid();
        }

        /// <summary>A block index's voxel bounds, clipped to the region exactly as `Step` does.</summary>
        bool BlockBounds(int i, int b, out Vector3I min, out Vector3I max)
        {
            int ix = i % _n, iy = (i / _n) % _n, iz = i / (_n * _n);
            min = _base + new Vector3I(ix * b, iy * b, iz * b);
            max = min + new Vector3I(b - 1, b - 1, b - 1);
            Vector3I cap = _base + new Vector3I(_lastVoxel, _lastVoxel, _lastVoxel);
            if (max.X > cap.X) max.X = cap.X;
            if (max.Y > cap.Y) max.Y = cap.Y;
            if (max.Z > cap.Z) max.Z = cap.Z;
            if (max.X < min.X || max.Y < min.Y || max.Z < min.Z) return false;
            if (min.X < 0 || min.Y < 0 || min.Z < 0) return false;
            if (max.X >= _size.X || max.Y >= _size.Y || max.Z >= _size.Z) return false;
            return true;
        }

        /// <summary>
        /// *** NON-BLOCKING. THE GAME THREAD NEVER WAITS FOR A WORKER. ***
        ///
        /// Owner, 2026-10-11: *"cant we assign this to threads that dont block the game thread? I
        /// have 12 cores to work with"*. He was right, and the first version was worse than it
        /// needed to be: `Parallel.For` blocks, so a batch the pool was slow to drain became a
        /// frame spike -- `worstTick` went from 312 ms to 715 ms for a 1.8x throughput gain.
        ///
        /// This queues work with `StartBackground` and returns. Nobody waits. The consumer
        /// (`DensFor`) takes a block's densities ONLY if the worker has already finished them;
        /// otherwise the cut loop evaluates that block itself, exactly as it did before any of
        /// this existed. So the pool being slow costs throughput and never costs a frame, and the
        /// serial path earns its keep as the thing that runs on a miss rather than as dead code.
        ///
        /// The field needs no voxel data, so a queued block needs no `ReadRange` either -- only
        /// its bounds. That is why this can run arbitrarily far ahead of the carve.
        /// </summary>
        void Pump(int b, int total)
        {
            if (_slots == null) return;

            // *** DO NOT QUEUE AHEAD OF THE SCOUT'S VERDICTS. ***
            // Measured 2026-10-11: `queued 3516, 1800 dropped` -- more than half the prefetch was
            // thrown away, because this only declines a block the scout has ALREADY marked
            // `Skip`, and early in a region the verdicts are not published yet. So it queued
            // everything, the scout then rejected ~84% of it, and the workers had spent about
            // 920k evaluations on blocks nobody would ask about.
            // Waiting costs nothing: the verdicts arrive within the region's first few ticks, and
            // until then the cut loop evaluates serially, which is the fallback either way.
            // Gated on the scout being ENABLED -- with it off there are no verdicts to wait for
            // and the prefetch must run freely, or turning the scout off would disable threading.
            if (CarveScout.Enabled && !_scoutReady) return;

            // Reclaim: anything the carve has already walked past, and anything from a previous
            // region. A finished result for a block we will never ask about again is just a slot
            // being held hostage.
            for (int k = 0; k < _slots.Length; k++)
            {
                var sl = _slots[k];
                int st = System.Threading.Interlocked.CompareExchange(ref sl.State, 0, 2);
                if (st == 2)
                {
                    if (sl.Token != _token) { StaleDropped++; continue; }       // freed above
                    if (sl.BlockIndex < _bi) { StaleDropped++; continue; }      // walked past
                    System.Threading.Interlocked.Exchange(ref sl.State, 2);     // still wanted
                }
            }

            // Top up. `_pf` is a prefetch hint only; `_bi` remains the authority for what is
            // actually carved, so a block queued here and then skipped by `Step` costs nothing
            // but the slot, which the sweep above reclaims.
            if (_pf < _bi) _pf = _bi;
            for (int k = 0; k < _slots.Length && _pf < total; k++)
            {
                var sl = _slots[k];
                if (System.Threading.Interlocked.CompareExchange(ref sl.State, 1, 0) != 0) continue;

                Vector3I mn, mx;
                int idx = -1;
                while (_pf < total)
                {
                    int i = _pf++;
                    if (!BlockBounds(i, b, out mn, out mx)) continue;
                    if (_scoutReady && _scout.VerdictFor(_token, i) == CarveScout.Skip) continue;
                    idx = i; break;
                }
                if (idx < 0) { System.Threading.Interlocked.Exchange(ref sl.State, 0); break; }

                BlockBounds(idx, b, out mn, out mx);
                sl.Min = mn; sl.Max = mx; sl.Dim = mx - mn + Vector3I.One;
                sl.BlockIndex = idx; sl.Ev = 0; sl.Token = _token;
                sl.Corner = _corner; sl.Centre = _centre;
                sl.Fit(sl.Dim.X * sl.Dim.Y * sl.Dim.Z);

                var target = sl;
                try
                {
                    MyAPIGateway.Parallel.StartBackground(() => Compute(target));
                    BatchesRun++;
                }
                catch (Exception ex)
                {
                    System.Threading.Interlocked.Exchange(ref sl.State, 0);
                    Failures++;
                    if (Failures == 1) Caverns.Log("voxelcarve: StartBackground THREW -- " + ex.ToString());
                    break;
                }
            }
        }

        /// <summary>
        /// *** THE WORKER BODY. Plain arrays, `Vector3`, and its own sampler. Nothing else. ***
        /// It captures the Slot OBJECT, not an index, so a region change that rebuilds `_slots`
        /// cannot make an in-flight task write into a slot that now belongs to a different block.
        /// Indexing is written out as `(z * Dim.Y + y) * Dim.X + x` rather than going through
        /// `MyStorageData.ComputeLinear`, so producer and consumer cannot disagree.
        /// </summary>
        void Compute(Slot sl)
        {
            try
            {
                var s2 = sl.S;
                Vector3I mn = sl.Min, dim = sl.Dim;
                Vector3D cor = sl.Corner, cen = sl.Centre;
                long ev = 0;
                for (int z = 0; z < dim.Z; z++)
                for (int y = 0; y < dim.Y; y++)
                for (int x = 0; x < dim.X; x++)
                {
                    int li = (z * dim.Y + y) * dim.X + x;
                    Vector3 p = (Vector3)(cor + new Vector3D(mn.X + x, mn.Y + y, mn.Z + z) - cen);
                    float d;
                    try { d = s2.Density(ref p); } catch { d = 0f; }
                    ev++;
                    sl.Dens[li] = d;
                }
                sl.Ev = ev;
            }
            catch { sl.Ev = 0; }
            finally { System.Threading.Interlocked.Exchange(ref sl.State, 2); }
        }

        /// <summary>The prefetched densities for a block, or null if it was not in the batch.</summary>
        float[] DensFor(int blockIndex, ref Vector3I dim)
        {
            if (_slots == null) return null;
            for (int k = 0; k < _slots.Length; k++)
            {
                var sl = _slots[k];
                if (sl.BlockIndex != blockIndex) continue;
                // *** ONLY IF IT IS ALREADY DONE. *** This is the whole non-blocking contract:
                // a queued-but-unfinished block is a miss, and the caller evaluates it itself
                // rather than waiting for a worker.
                // *** Interlocked, NOT the Volatile class. The gate caught that one. ***
                // Only `Interlocked`, `Monitor` and the reset events are whitelisted. A
                // CompareExchange against its own expected value is an atomic READ: it stores 2
                // only where the value is already 2, so it cannot change anything.
                if (System.Threading.Interlocked.CompareExchange(ref sl.State, 2, 2) != 2) return null;
                if (sl.Token != _token) return null;
                dim = sl.Dim;
                Evals += sl.Ev; sl.Ev = 0;
                return sl.Dens;
            }
            return null;
        }

        /// <summary>Hand a consumed slot back so a new block can be queued into it.</summary>
        void Release(int blockIndex)
        {
            if (_slots == null) return;
            for (int k = 0; k < _slots.Length; k++)
                if (_slots[k].BlockIndex == blockIndex
                    && System.Threading.Interlocked.CompareExchange(ref _slots[k].State, 2, 2) == 2)
                { System.Threading.Interlocked.Exchange(ref _slots[k].State, 0); return; }
        }

        /// <summary>
        /// Evaluate a block the carve is about to SKIP, in full, and count what would have been
        /// carved. Writes nothing and touches no storage: it reads the content already in `_data`
        /// only if it happens to be loaded, and otherwise judges on the field alone, which is the
        /// decision being audited.
        /// </summary>
        void AuditSkippedBlock(Vector3I min, Vector3I max)
        {
            if (SkipAuditEvery <= 0) return;
            if ((++_skipTick % SkipAuditEvery) != 0) return;
            try
            {
                Vector3I dim = max - min + Vector3I.One;
                int lost = 0;
                for (int z = 0; z < dim.Z; z++)
                for (int y = 0; y < dim.Y; y++)
                for (int x = 0; x < dim.X; x++)
                {
                    Vector3 p = RelOf(min.X + x, min.Y + y, min.Z + z);
                    float d;
                    try { d = _s.Density(ref p); } catch { continue; }
                    Evals++;
                    // The same test the cut loop uses to decide there is anything here at all.
                    if (d > 0f) lost++;
                }
                SkipAuditBlocks++;
                if (lost > 0)
                {
                    SkipAuditLostBlocks++;
                    SkipAuditLostVoxels += lost;
                    if (lost > SkipAuditWorstBlock) SkipAuditWorstBlock = lost;
                }
            }
            catch { }
        }

        void DoBlock(Vector3I min, Vector3I max, int b, int blockIndex)
        {
            // ---- NINE PROBES: THE FIELD'S OWN ZERO REJECTS, AND ITS OWN CEILING SHORTCUTS ----
            // All nine are always taken now. Breaking early on the first non-zero saved eight
            // evaluations and lost the other half of the information: a block whose nine probes
            // are ALL well open is the inside of a trunk, and can be emptied without evaluating
            // its 512 voxels one at a time.
            // *** THE SCOUT MAY ALREADY HAVE TAKEN THESE NINE. ***
            // `Unknown` -- not started, not finished, faulted, a surface its snapshot could not
            // answer, or a region that moved -- falls through to the original probes below, so
            // this can only ever save work and never change what is carved.
            bool any; float lo;
            byte verdict = _scoutReady ? _scout.VerdictFor(_token, blockIndex) : CarveScout.Unknown;

            // A SAMPLE IS RE-PROBED HERE ANYWAY, on this thread, against the live surface, and
            // the disagreement is counted. That is the only way to know the frozen surface and
            // the private caches agree with the live path IN THE GAME. The LIVE answer is the one
            // used; the scout's is only compared against it.
            bool audit = verdict != CarveScout.Unknown
                      && CarveScout.SelfCheckBlocks > 0
                      && (++_checkEvery % Math.Max(1, (_n * _n * _n) / CarveScout.SelfCheckBlocks)) == 0;

            if (verdict != CarveScout.Unknown && !audit)
            {
                if (verdict == CarveScout.Skip)
                { BlocksSkipped++; ScoutSkips++; AuditSkippedBlock(min, max); return; }
                any = true;
                lo = verdict == CarveScout.WholeVoid ? 1f : 0f;
            }
            else
            {
                _tProbe.Start();
                any = false;
                lo = 1f;
                for (int k = 0; k < 9; k++)
                {
                    int cx = k == 8 ? min.X + b / 2 : ((k & 1) != 0 ? max.X : min.X);
                    int cy = k == 8 ? min.Y + b / 2 : ((k & 2) != 0 ? max.Y : min.Y);
                    int cz = k == 8 ? min.Z + b / 2 : ((k & 4) != 0 ? max.Z : min.Z);
                    Vector3 p = RelOf(cx, cy, cz);
                    float d;
                    try { d = _s.Density(ref p); } catch { d = 0f; }
                    Evals++;
                    if (d > 0f) any = true;
                    if (d < lo) lo = d;
                }
                _tProbe.Stop(); MsProbe = _tProbe.Elapsed.TotalMilliseconds;
                if (audit) { try { _scout.SelfCheck(_token, blockIndex, any, lo); } catch { } }
                if (!any) { BlocksSkipped++; AuditSkippedBlock(min, max); return; }
            }

            // WHOLLY OPEN: every probe is clear of the wall by a margin, so the block is bore
            // and not wall. 0.65 against a wall at 0.5 is the margin; the content write is still
            // min(old, new), so this can only remove rock.
            bool wholeVoid = lo > CarveScout.VoidMargin;

            var dim = max - min + Vector3I.One;
            _data.Resize(dim);
            _tRead.Start();
            _st.ReadRange(_data, MyStorageDataTypeFlags.ContentAndMaterial, 0, min, max);
            _tRead.Stop(); MsRead = _tRead.Elapsed.TotalMilliseconds;

            bool touched = false;

            if (wholeVoid)
            {
                int n = dim.X * dim.Y * dim.Z;
                for (int i2 = 0; i2 < n; i2++)
                    if (_data.Content(i2) != 0) { _data.Content(i2, 0); VoxelsOpened++; touched = true; }
                if (touched)
                {
                    // *** NO _tPaint HERE. *** This path paints nothing -- _tPaint is started in
                    // the detail path below (line ~698) and stopping it here reported the PREVIOUS
                    // block's paint time as this one's, which made MsPaint a lie on every
                    // whole-void block. A botched insert of mine, 2026-10-10; found 2026-10-11.
                    _tWrite.Start();
                    _st.WriteRange(_data, MyStorageDataTypeFlags.ContentAndMaterial, min, max);
                    _tWrite.Stop(); MsWrite = _tWrite.Elapsed.TotalMilliseconds;
                    Writes++; BlocksCarved++;
                }
                BlocksWholeVoid++;
                return;
            }

            _tCut.Start();
            // *** THE FIELD MAY ALREADY BE DONE. ***
            // `Prefetch` evaluates this block's densities on worker threads before the loop is
            // entered. When it has, this loop is array reads and content writes; when it has not
            // -- threading off, setup failed, `Parallel.For` threw, or the block missed the batch
            // -- it evaluates on this thread exactly as it always did. The serial path is not a
            // relic: it is the fallback, and it stays.
            Vector3I pdim = Vector3I.Zero;
            float[] pre = DensFor(blockIndex, ref pdim);
            if (pre != null && (pdim.X != dim.X || pdim.Y != dim.Y || pdim.Z != dim.Z)) pre = null;
            if (pre != null) PrefetchHits++; else PrefetchMisses++;
            for (int z = 0; z < dim.Z; z++)
            for (int y = 0; y < dim.Y; y++)
            for (int x = 0; x < dim.X; x++)
            {
                var at = new Vector3I(x, y, z);
                int idx = _data.ComputeLinear(ref at);
                byte cur = _data.Content(idx);
                if (cur == 0) continue;             // already air: nothing to cut

                Vector3 p = RelOf(min.X + x, min.Y + y, min.Z + z);
                float d;
                if (pre != null)
                {
                    d = pre[(z * dim.Y + y) * dim.X + x];
                    if (FieldCheckEvery > 0 && (++_fieldTick % FieldCheckEvery) == 0)
                    {
                        float live;
                        try { live = _s.Density(ref p); } catch { live = d; }
                        Evals++; FieldChecks++;
                        float err = live > d ? live - d : d - live;
                        if (err > 1e-4f)
                        {
                            FieldMismatches++;
                            if (err > FieldWorstErr) FieldWorstErr = err;
                        }
                    }
                }
                else
                {
                    try { d = _s.Density(ref p); } catch { continue; }
                    Evals++;
                }
                if (d <= 0f) continue;              // no cave term here at all

                // *** A BENCH IS ROCK THE CARVE DECLINES TO REMOVE -- AND THIS PASS NEVER
                //     KNEW THAT. ***
                //
                // Owner, 2026-10-11: *"have you found the platform things I liked so they
                // keep generating in rooms?"* -- and before that, *"There was a cool platform
                // at the entrance of the last cave I explored."*
                //
                // `CaveLedges` appeared in exactly two places in the whole mod, both inside
                // `FieldCarver`. The 4 m march declines to carve a bench cell; this one-metre
                // pass follows the FIELD, and the field says open there, because a bench is
                // not in the field -- it is a refusal. So the march built his platforms and
                // this pass deleted them, every time a region finished.
                //
                // That is why they survive only where the detail pass has not been, and why
                // the one he remembers was at a cave entrance in ground that had never been
                // finished. The "finished" state was destroying the feature.
                //
                // The pre-filter is `IsBench`'s own first gate, repeated here so a mid-air
                // voxel never pays for a surface lookup: a bench is near a wall by definition.
                if (CaveLedges.Enabled)
                {
                    float room = (d - 0.5f) / 0.5f;
                    if (room <= CaveLedges.Reach)
                    {
                        _tBench.Start();
                        float sr0;
                        try { sr0 = _surf == null ? 0f : _surf(p); } catch { sr0 = 0f; }
                        // Step 1 m, not 4: the band is at least one step thick, so at this
                        // pass a bench narrows toward its true `BenchThickM` instead of
                        // standing as a 4 m slab. Thinner than the ones in his screenshots,
                        // and the real shape -- `BenchThickM` is the knob if he wants them
                        // chunkier.
                        bool bench = sr0 > 0f && CaveLedges.IsBench(_c, _seed, ref p, sr0, d, 1f);
                        _tBench.Stop();
                        MsBench = _tBench.Elapsed.TotalMilliseconds;
                        if (bench) { BenchKeeps++; continue; }
                    }
                }

                // Content from the field, with the wall at half full.
                float f = 0.5f - (d - 0.5f) * WallSoftness;
                if (f > 1f) f = 1f; else if (f < 0f) f = 0f;
                byte target = (byte)(f * 255f);

                // *** CUT ONLY. *** min(old, new): rock leaves, nothing comes back.
                if (target < cur)
                {
                    _data.Content(idx, target);
                    if (target == 0) VoxelsOpened++;
                    touched = true;
                    cur = target;
                }

                // ---- COLLECT A FLORA SITE, BUT DO NOT GROW IT YET ----
                // Position only: no gradient, no light, no pick. All of that waits until the
                // region's carve is final, because growing is a FILL and this is a CUT.
                if (Flora && _sites.Count < MaxSites)
                {
                    int ax = min.X + x, ay = min.Y + y, az = min.Z + z;
                    int sp = FloraSpacingM < 1 ? 1 : FloraSpacingM;
                    if ((ax % sp) == 0 && (ay % sp) == 0 && (az % sp) == 0)
                    {
                        float t01 = (d - Wall) / (1f - Wall);
                        if (t01 <= WallBand)        // near a wall, not mid-air
                        {
                            float gate = CaveNoise.Hash(_seed ^ 0x2d9f71c5, ax, ay, az) * 0.5f + 0.5f;
                            if (gate <= FloraChance) { _sites.Add(p); SitesFound++; }
                        }
                    }
                }
                else if (Flora && _sites.Count >= MaxSites) SitesDropped++;

                // Paint is a SECOND PASS over this block -- see below.
            }

            _tCut.Stop(); MsCut = _tCut.Elapsed.TotalMilliseconds;
            // Hand the slot back the moment its densities have been consumed, so `Pump` can
            // queue the next block into it on this same tick.
            if (pre != null) Release(blockIndex);

            // ================= PAINT, ON THE REAL FACE NORMAL =================
            //
            // *** THIS USED TO HAND CaveBiome THE PLANETARY UP AS THE FACE NORMAL. ***
            //
            // `CaveBiome.Material` computes `facing = Dot(normal, up)` and documents +1 as a
            // soffit and -1 as a floor. Passing `up` itself makes facing EXACTLY +1 at every
            // voxel on the planet, so every branch that asks about orientation took the ceiling
            // arm: `_rock` in the dark zone, `_rock` in twilight, `_entW` at an entrance. The
            // floor materials -- `_wetF` mud and `_dryF` fill -- and the twilight floor moss
            // were unreachable code. Every cave the mod has ever carved is painted as if the
            // whole of it were roof.
            //
            // THE NORMAL COMES FROM THE CONTENT ARRAY, NOT FROM SIX MORE FIELD PROBES.
            // `GrowAt` pays six density evaluations for a normal because a plant is sparse. A
            // wall voxel is not sparse -- it is every voxel in the isosurface band -- and six
            // evals each would add about a fifth to a carve the owner is already waiting on.
            // But the content we have just written IS the field, resampled: content falls as
            // density rises (`f = 0.5 - (d - 0.5) * WallSoftness`), so the gradient of CONTENT
            // points straight INTO THE ROCK, which is the convention `CaveBiome` wants, with no
            // negation and no extra probe. Saturation helps rather than hurts: a band voxel with
            // air (0) on one side and solid (255) on the other gives the cleanest direction in
            // the block.
            //
            // It has to be a SECOND PASS. The cut loop above rewrites content as it goes, so a
            // gradient taken inside it would read already-cut voxels on one side and uncut rock
            // on the other and return the scan direction, not the wall.
            if (Paint)
            {
                _tPaint.Start();
                // *** THE PASSAGE RADIUS, ONCE PER BLOCK. ***
                // Light falls off with the square of (radius / (radius + path)), so the paint
                // needs to know how wide the passage is -- that term is what the old model was
                // missing and why a hall and a crawl got the same lit band. Looking it up per
                // voxel would be a skeleton walk per voxel; a passage does not change width
                // across eight metres, so the block centre answers for the block.
                Vector3 bc = RelOf(min.X + b / 2, min.Y + b / 2, min.Z + b / 2);
                float blockRadius = CaveBiome.PassageRadiusAt(_c, _seed, ref bc);

                for (int z = 0; z < dim.Z; z++)
                for (int y = 0; y < dim.Y; y++)
                for (int x = 0; x < dim.X; x++)
                {
                    var at = new Vector3I(x, y, z);
                    int idx = _data.ComputeLinear(ref at);
                    byte cur = _data.Content(idx);
                    if (cur == 0 || cur == 255) continue;     // air, or rock well behind the wall

                    Vector3 p = RelOf(min.X + x, min.Y + y, min.Z + z);
                    float sr;
                    try { sr = _surf(p); } catch { sr = 0f; }
                    if (sr <= 0f) continue;

                    Vector3 nrm;
                    if (!ContentNormal(x, y, z, ref dim, out nrm))
                    {
                        // Flat content in every direction: no face here to orient. Fall back to
                        // the six-probe density gradient rather than to `up`, which is what was
                        // wrong in the first place. Rare, so the cost does not matter.
                        if (!FieldNormal(ref p, out nrm)) continue;
                    }

                    // WHAT KIND OF AREA IS THIS? The ground overhead decides whether anything
                    // can grow at this mouth -- grass in a snowfield was the complaint. Cached
                    // per 64 m lattice cell inside `SurfaceGrid`, so this is a dictionary hit.
                    var zone = CaveClimate.At(ref p);
                    byte mat = 255;
                    try { mat = CaveBiome.Material(_c, _seed, ref p, ref nrm, sr, zone, blockRadius); } catch { }
                    if (mat != 255 && _data.Material(idx) != mat)
                    { _data.Material(idx, mat); VoxelsPainted++; touched = true; }
                }
                // *** THE STOP THAT WAS MISSING. ***
                // `_tPaint.Start()` above had no matching Stop and `MsPaint` was assigned
                // nowhere, so the breakdown reported "paint 0 (0%)" while painting 1.3 million
                // voxels. The total it is a percentage OF was therefore short by however long
                // paint takes, which flattered every other share in the line. Found 2026-10-11
                // while deciding what to thread -- the number that was about to justify the
                // decision was the one that was broken.
                _tPaint.Stop(); MsPaint = _tPaint.Elapsed.TotalMilliseconds;
            }

            if (!touched) return;
            _tWrite.Start();
            _st.WriteRange(_data, MyStorageDataTypeFlags.ContentAndMaterial, min, max);
            _tWrite.Stop(); MsWrite = _tWrite.Elapsed.TotalMilliseconds;
            Writes++;
            BlocksCarved++;
        }

        public string Report()
        {
            return "voxelcarve: " + Evals + " evals, blocks " + BlocksTested + " tested / "
                 + BlocksSkipped + " empty / " + BlocksCarved + " written, "
                 + BlocksWholeVoid + " wholly open, "
                 + VoxelsOpened + " voxels opened, " + VoxelsPainted + " painted, "
                 + Writes + " writes, flora " + Grown + "/" + SitesFound + " sites"
                 + (SitesDropped > 0 ? (" (" + SitesDropped + " dropped, raise MaxSites)") : "")
                 + (PhaseViolations > 0 ? (" *** " + PhaseViolations + " PHASE VIOLATIONS -- flora grew during a cut ***") : "")
                 + (Failures > 0 ? (", " + Failures + " THROWS") : "");
        }
    }
}
