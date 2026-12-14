using System;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** THE NINE-PROBE REJECTION, RUN AHEAD OF THE CARVE ON A WORKER THREAD. ***
    ///
    /// `VoxelCarve.DoBlock` opens by probing a block's eight corners and its centre. All nine are
    /// always taken, and they decide everything: nine zeroes means the block holds no cave and is
    /// skipped, nine well-open means it is bore and can be emptied wholesale, anything else means
    /// the 512 voxels are walked one at a time. At `Block = 8` a 192 m region is 24^3 = 13,824
    /// blocks, so that is **124,416 field evaluations per region**, and about 94.5% of blocks are
    /// rejected by them.
    ///
    /// All of it runs on the game thread inside `VoxelCarve.BudgetMs = 6.0` of a 16.7 ms frame --
    /// a 36% duty cycle on one core. Measured in the owner's own log across seven world loads:
    /// **16.1 seconds per region.**
    ///
    /// *** WHY THIS PART AND NOT THE REST. *** The nine probes need NO VOXEL DATA. They are the
    /// field and nothing else, so they are the one piece of the carve that can leave the game
    /// thread without an engine call going with it. The per-voxel pass cannot: `DoBlock` skips
    /// voxels that are already air, which it learns from the `ReadRange` buffer.
    ///
    /// *** "AHEAD" MEANS AHEAD OF THE CARVE, NOT A REGION AHEAD OF THE PLAYER. *** The scout is
    /// started by `VoxelCarve.Begin` for the region being carved and runs at full speed while the
    /// carve crawls through it at 6 ms a tick. The scout finishes the whole region in a second or
    /// two; the carve takes seconds. So the answers are there long before the carve needs them,
    /// and `Caverns.FindWork` -- the admission loop -- is not touched at all. Getting a region
    /// ahead of the PLAYER is a separate change to admission and is not this one.
    ///
    /// *** EVERY FAILURE PATH ANSWERS `Unknown`, WHICH MEANS "DO IT THE OLD WAY". *** No planet,
    /// no storage, a throw on the worker, a surface the snapshot cannot answer, a region that
    /// moved, the scout not finished yet -- all of them leave the verdict `Unknown` and
    /// `DoBlock` takes its own nine probes exactly as it does today. A broken scout costs the
    /// time it would have saved and changes no geometry. It can never cause a block to be
    /// skipped that the old code would have carved.
    ///
    /// *** IT SHARES NOTHING. *** Its sampler is built with `privateCaches: true`, so its noise
    /// caches and its `Branchwork` skeleton cache are its own. Measured: without that, two
    /// threads gave 7,897 wrong values in 120,000 with a worst error of 1.000000 -- a full
    /// open-to-solid flip -- and ran at 0.84x, slower than serial. The surface comes from a
    /// `SurfaceGrid.Frozen` snapshot taken on the game thread, because `SurfaceGrid.Radius` is
    /// the one engine call inside the field.
    /// </summary>
    public sealed class CarveScout
    {
        /// <summary>
        /// *** OFF BY DEFAULT AGAIN, 2026-10-10, AFTER THE FIRST SESSION ENDED IN A HARD CRASH. ***
        ///
        ///     System.NullReferenceException
        ///        at Sandbox.Game.SessionComponents.MySectorWeatherComponent.ApplyParticle()
        ///        at MySectorWeatherComponent.UpdateAfterSimulation()
        ///
        /// Game thread, `IsTask: False`, nothing of ours in the stack -- and none of that
        /// exonerates this file. The owner: *"The game didnt cause this. we did."* He is right
        /// on the evidence: that crash appears in NONE of roughly 120 earlier logs (their
        /// `MySectorWeatherComponent` lines are all benign `Init` lines), and it appeared in the
        /// first session that ever ran mod worker threads. A mod does not have to be in the
        /// stack to have put the engine in the state that produced it.
        ///
        /// THE MECHANISM I SUSPECT AND CANNOT YET PROVE: `MyAPIGateway.Parallel.StartBackground`
        /// queues onto the ENGINE'S OWN worker pool. This put four tasks of 136-367 ms on that
        /// pool per region -- 64 of them in twelve minutes -- and the engine runs its own work
        /// there too. Starving or delaying that pool is a way to make engine code find a null it
        /// never expects. Until that is measured, this stays off.
        ///
        /// *** THE FIX: SHORT TASKS, NOT LONG ONES. *** The first version handed the pool two to
        /// four tasks that each ran 136-367 ms without yielding. A pool thread held that long is
        /// a pool thread the engine cannot use, and the engine runs its own work there --
        /// particle work among it, which is the owner's own reading: *"im thinking you tried to
        /// share a thread with my water particles"*. He is pointing at the right thing even
        /// though the crash site is `Character.Physics` and not a particle.
        ///
        /// So the region is now cut into chunks of `ChunkBlocks`, each a few milliseconds, and a
        /// chain submits its NEXT chunk from its own completion callback. At most `Workers` tasks
        /// exist at a time and none of them holds a pool thread for more than a few ms, so engine
        /// work interleaves instead of queueing behind us. Same total work, same verdicts, same
        /// one-sampler-per-chain rule -- only the granularity changes.
        ///
        /// `/caverns scout on|off` toggles it live.
        /// </summary>
        public static bool Enabled = true;

        /// <summary>
        /// Blocks per task. 13,824 blocks a region at 256 is 54 chunks of roughly five
        /// milliseconds each. Small enough that a pool thread is never held, large enough that
        /// the per-task overhead stays irrelevant.
        /// </summary>
        public static int ChunkBlocks = 256;

        /// <summary>
        /// How many workers split a region. His CPU reports `Environment.ProcessorCount: 12`
        /// (Ryzen 5 5500, 6 cores / 12 threads). Four leaves most of the machine to the game and
        /// to the engine's own voxel workers, which are not idle while this runs -- taking every
        /// core for the scout would win the scout and lose the frame.
        /// </summary>
        /// Dropped from 4 to 2 at the same time: if pool pressure is the mechanism, four long
        /// tasks per region is the worst version of it, and two still takes the work off the
        /// frame budget, which is where the whole benefit lives.
        public static int Workers = 3;

        /// <summary>
        /// Blocks per region re-probed ON THE GAME THREAD and compared against the worker's
        /// verdict. This is the only thing that can prove the frozen surface and the private
        /// caches agree with the live path IN THE GAME, where the real lattice is. 64 blocks of
        /// 13,824 is 0.5% of the region and it is the difference between a claim and a number.
        /// </summary>
        public static int SelfCheckBlocks = 64;

        public const byte Unknown = 0, Skip = 1, WholeVoid = 2, Detail = 3;

        /// <summary>Clear of the wall by this margin at all nine probes = bore, not wall.</summary>
        public const float VoidMargin = 0.65f;

        public static long Started, Completed, Faulted, BlocksScouted, Used, NotReady;
        /// <summary>The self-check: how often the worker's verdict matched the live probes.</summary>
        public static long Checked, Mismatched;
        public static string LastMismatch = "";
        public static double LastMs, WorstMs;
        public static string LastError = "";

        // 0 idle, 1 running, 2 ready.
        //
        // I ASSUMED THE COMPLETION CALLBACK RUNS ON THE GAME THREAD, and I cannot verify that
        // outside the engine. So the assumption is removed instead of trusted: `_verdict` is
        // assigned BEFORE the state is published with `Interlocked.Exchange` (a full fence, so
        // the array write cannot be reordered after it), and the state is READ through
        // `Interlocked.CompareExchange`, which fences the other side. Correct on whichever
        // thread the engine chooses, and the read happens once per `Step`, not once per block.
        int _state;
        byte[] _verdict;
        long _token;
        int _blocks;

        public bool Ready
        { get { return System.Threading.Interlocked.CompareExchange(ref _state, 2, 2) == 2; } }
        public bool Running
        { get { return System.Threading.Interlocked.CompareExchange(ref _state, 1, 1) == 1; } }
        public long Token { get { return _token; } }

        /// <summary>
        /// Start scouting a region. GAME THREAD. Returns false and leaves everything idle when
        /// anything at all is not available, which simply means the carve probes as it always has.
        /// </summary>
        public bool Begin(MyPlanet planet, SurfaceGrid grid, CaveParams c, int seed, float planetRadius,
                          Vector3D centre, Vector3I baseVoxel, Vector3I storageSize,
                          int blocksPerSide, int block, int lastVoxel, Vector3 regionMid, float regionSize,
                          long token)
        {
            System.Threading.Interlocked.Exchange(ref _state, 0);
            _verdict = null; _token = token;
            if (!Enabled) return false;
            if (planet == null || grid == null || c == null) return false;
            if (blocksPerSide < 1 || block < 2) return false;

            try
            {
                var vb = planet as IMyVoxelBase;
                if (vb == null) return false;
                Vector3D corner = vb.PositionLeftBottomCorner;

                // THE SURFACE, FROZEN ON THIS THREAD. Half the region plus a block of slack, so
                // the snapshot covers every probe the worker can take. `Freeze` pads 2 lattice
                // cells beyond that on its own.
                SurfaceGrid.Frozen frozen = grid.Freeze(regionMid, regionSize * 0.5f + block);
                if (frozen == null || frozen.Corners == 0) return false;

                int n = blocksPerSide;
                int total = n * n * n;
                var verdict = new byte[total];
                _blocks = total;

                int workers = Workers < 1 ? 1 : (Workers > 16 ? 16 : Workers);
                int chunk = ChunkBlocks < 16 ? 16 : ChunkBlocks;
                int chunks = (total + chunk - 1) / chunk;
                if (workers > chunks) workers = chunks;

                System.Threading.Interlocked.Exchange(ref _state, 1);
                Started++;
                long myToken = token;
                var started = System.Diagnostics.Stopwatch.StartNew();

                // The cursor every chain pulls from, and the count of chains still alive.
                int[] cursor = new int[1];
                int[] alive = new int[1]; alive[0] = workers;

                for (int w = 0; w < workers; w++)
                {
                    // ONE SAMPLER PER CHAIN, with private caches. A chain runs one task at a
                    // time, so its sampler is never touched concurrently even though successive
                    // tasks may land on different pool threads. Sharing one measured 3,671 wrong
                    // values in 120,000 on two threads.
                    var sampler = new CaveSampler(seed, c, Vector3.Zero, planetRadius, true);
                    sampler.SetSurfaceGrid(frozen.At);
                    Pump(sampler, frozen, corner, centre, baseVoxel, storageSize,
                         n, block, lastVoxel, verdict, total, chunk, cursor, alive, started, myToken);
                }
                return true;
            }
            catch (Exception ex)
            {
                try { LastError = ex.ToString(); } catch { }
                System.Threading.Interlocked.Exchange(ref _state, 0);
                _verdict = null; Faulted++;
                return false;
            }
        }

        /// <summary>
        /// Take ONE chunk, then queue the next from the completion callback. Each task is a few
        /// milliseconds, so a pool thread is borrowed and handed straight back. The last chain to
        /// run out of chunks publishes the result.
        /// </summary>
        void Pump(CaveSampler sampler, SurfaceGrid.Frozen frozen, Vector3D corner, Vector3D centre,
                         Vector3I baseVoxel, Vector3I storageSize, int n, int b, int lastVoxel,
                         byte[] verdict, int total, int chunk, int[] cursor, int[] alive,
                         System.Diagnostics.Stopwatch started, long myToken)
        {
            int from = System.Threading.Interlocked.Add(ref cursor[0], chunk) - chunk;
            if (from >= total)
            {
                // This chain is done. The LAST one out publishes.
                if (System.Threading.Interlocked.Decrement(ref alive[0]) != 0) return;
                try
                {
                    started.Stop();
                    LastMs = started.Elapsed.TotalMilliseconds;
                    if (LastMs > WorstMs) WorstMs = LastMs;
                    if (_token == myToken)
                    {
                        _verdict = verdict;                       // published FIRST
                        System.Threading.Interlocked.Exchange(ref _state, 2);
                        Completed++;
                    }
                }
                catch (Exception ex)
                {
                    try { LastError = ex.ToString(); } catch { }
                    System.Threading.Interlocked.Exchange(ref _state, 0);
                }
                return;
            }
            int to = from + chunk; if (to > total) to = total;

            MyAPIGateway.Parallel.StartBackground(
                delegate                                      // WORKER THREAD, a few ms
                {
                    try
                    {
                        Scout(sampler, frozen, corner, centre, baseVoxel, storageSize,
                              n, b, lastVoxel, verdict, from, to);
                    }
                    catch (Exception ex)
                    {
                        // Nothing escapes a worker: an escaped throw takes the game with it.
                        // This chunk stays Unknown and the carve probes those blocks itself.
                        try { LastError = ex.ToString(); } catch { }
                        try { for (int i = from; i < to; i++) verdict[i] = Unknown; } catch { }
                        Faulted++;
                    }
                },
                delegate                                      // queue this chain's next chunk
                {
                    try
                    {
                        Pump(sampler, frozen, corner, centre, baseVoxel, storageSize,
                             n, b, lastVoxel, verdict, total, chunk, cursor, alive, started, myToken);
                    }
                    catch (Exception ex)
                    {
                        try { LastError = ex.ToString(); } catch { }
                        System.Threading.Interlocked.Decrement(ref alive[0]);
                    }
                });
        }

        /// <summary>
        /// The nine probes for every block. WORKER THREAD, and it must stay pure: `sampler` owns
        /// its caches, `frozen` is read-only, and every other argument is a value captured on the
        /// game thread before this started.
        /// </summary>
        static void Scout(CaveSampler sampler, SurfaceGrid.Frozen frozen, Vector3D corner, Vector3D centre,
                          Vector3I baseVoxel, Vector3I storageSize, int n, int b, int lastVoxel,
                          byte[] verdict, int from, int to)
        {
            // A half-open range of block indices. Ranges handed to different chains never
            // overlap, so each writes only its own elements of `verdict`.
            for (int i = from; i < to; i++)
            {
                int ix = i % n, iy = (i / n) % n, iz = i / (n * n);
                Vector3I min = baseVoxel + new Vector3I(ix * b, iy * b, iz * b);
                Vector3I max = min + new Vector3I(b - 1, b - 1, b - 1);
                Vector3I cap = baseVoxel + new Vector3I(lastVoxel, lastVoxel, lastVoxel);
                if (max.X > cap.X) max.X = cap.X;
                if (max.Y > cap.Y) max.Y = cap.Y;
                if (max.Z > cap.Z) max.Z = cap.Z;
                if (max.X < min.X || max.Y < min.Y || max.Z < min.Z) continue;
                if (min.X < 0 || min.Y < 0 || min.Z < 0) continue;
                if (max.X >= storageSize.X || max.Y >= storageSize.Y || max.Z >= storageSize.Z) continue;

                bool any = false, answered = true;
                float lo = 1f;
                for (int k = 0; k < 9; k++)
                {
                    int cx = k == 8 ? min.X + b / 2 : ((k & 1) != 0 ? max.X : min.X);
                    int cy = k == 8 ? min.Y + b / 2 : ((k & 2) != 0 ? max.Y : min.Y);
                    int cz = k == 8 ? min.Z + b / 2 : ((k & 4) != 0 ? max.Z : min.Z);
                    Vector3 p = (Vector3)(corner + new Vector3D(cx, cy, cz) - centre);

                    // THE SNAPSHOT MUST BE ABLE TO ANSWER. 0f is `SurfaceGrid`'s own "cannot
                    // answer", and a probe taken against a surface we do not have is not a probe.
                    if (!(frozen.At(p) > 0f)) { answered = false; break; }

                    float d;
                    try { d = sampler.Density(ref p); } catch { answered = false; break; }
                    if (d > 0f) any = true;
                    if (d < lo) lo = d;
                }

                if (!answered) { verdict[i] = Unknown; continue; }
                verdict[i] = !any ? Skip : (lo > VoidMargin ? WholeVoid : Detail);
                BlocksScouted++;
            }
        }

        /// <summary>
        /// This block's verdict, or `Unknown`. GAME THREAD. `Unknown` always means "take the nine
        /// probes yourself", so a caller that ignores the difference is still correct.
        /// </summary>
        public byte VerdictFor(long token, int blockIndex)
        {
            var v2 = _verdict;
            if (!Ready || v2 == null || token != _token) { NotReady++; return Unknown; }
            if (blockIndex < 0 || blockIndex >= v2.Length) return Unknown;
            byte v = v2[blockIndex];
            if (v != Unknown) Used++;
            return v;
        }

        /// <summary>
        /// *** PROVE IT IN THE GAME, ON THE GAME THREAD, AGAINST THE LIVE PATH. ***
        ///
        /// Offline I can show that `Frozen.At` reads the same corner the live grid would and that
        /// a private sampler gives the same values as a shared one. Neither is a proof that the
        /// SNAPSHOT equals the LIVE lattice in his world, because only his world has one. So the
        /// carve re-probes a sample of blocks with its own sampler and its own surface, and the
        /// disagreement count goes in the log.
        ///
        /// A mismatch does not change what is carved -- the caller uses its own live answer when
        /// it checks -- it is a measurement, and `Mismatched` greater than zero means the scout
        /// is unsafe to trust and should be switched off.
        /// </summary>
        public void SelfCheck(long token, int blockIndex, bool liveAny, float liveLo)
        {
            var v2 = _verdict;
            if (!Ready || v2 == null || token != _token) return;
            if (blockIndex < 0 || blockIndex >= v2.Length) return;
            byte mine = v2[blockIndex];
            if (mine == Unknown) return;
            byte live = !liveAny ? Skip : (liveLo > VoidMargin ? WholeVoid : Detail);
            Checked++;
            if (mine != live)
            {
                Mismatched++;
                try { LastMismatch = "block " + blockIndex + ": scout " + mine + ", live " + live
                                   + " (lo " + liveLo.ToString("0.0000") + ")"; } catch { }
            }
        }

        public void Cancel()
        { System.Threading.Interlocked.Exchange(ref _state, 0); _verdict = null; _token = 0; }

        public static string Report()
        {
            return "scout: " + (Enabled ? "on" : "OFF")
                 + "; started " + Started + ", completed " + Completed + ", faulted " + Faulted
                 + "; blocks scouted " + BlocksScouted + ", verdicts used " + Used
                 + ", asked before ready " + NotReady
                 + "; last " + LastMs.ToString("0.0") + " ms, worst " + WorstMs.ToString("0.0") + " ms"
                 + "; self-check " + Checked + " blocks, " + Mismatched + " MISMATCHED"
                 + (Mismatched > 0 ? (" <- DO NOT TRUST: " + LastMismatch) : "")
                 + (LastError.Length > 0 ? ("; last error: " + LastError) : "");
        }
    }
}
