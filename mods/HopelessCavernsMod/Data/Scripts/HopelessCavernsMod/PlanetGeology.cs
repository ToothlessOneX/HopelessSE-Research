using System;
using System.Diagnostics;
using Sandbox.Game.Entities;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** ONE PLANET'S GEOLOGY AND HYDROLOGY, BUILT A SLICE AT A TIME. ***
    ///
    /// Everything the process-driven carve needs, in the order the governing spec fixes --
    /// *"Simulate processes, not shapes"*, tectonics -> climate -> hydrology -> 3D detail:
    ///
    ///   `Lithology`     where the soluble beds are, from a submerged tropical shelf
    ///   `RiverFlow`     the routed surface drainage, conservation exact
    ///   `Landscape`     stream-power incision, so the network is ERODED and not merely routed
    ///   `KarstNetwork`  sinks at the upstream edge of karst, springs at base level
    ///   `WaterTable`    head rising along each basin's own flow path from its own spring
    ///
    /// *** WHY THIS IS A STATE MACHINE AND NOT A CONSTRUCTOR. ***
    ///
    /// The surface has to be sampled `W * H` times through `MyPlanet.GetClosestSurfacePointGlobal`,
    /// and the incision re-solves the drainage once per iteration. Done in one call that is a
    /// multi-second freeze the first time a player nears a planet. Threads are not an option --
    /// `System.Threading` is DENIED to mods -- so the work is cut into slices and one slice runs
    /// per tick, under a measured budget. `System.Diagnostics.Stopwatch` IS allowed, so the budget
    /// is self-measured rather than guessed, exactly as `Caverns` already does for carving.
    ///
    /// *** UNITS ARE STATED, NOT ASSUMED. ***
    /// `RiverFlow`'s height unit is whatever the caller's sampler returns. This one returns
    /// **metres above the planet's minimum radius**, so `heightToMetres` is exactly 1.0 and the
    /// unit error that made every spring land on its own sink cannot recur.
    /// </summary>
    public sealed class PlanetGeology
    {
        /// <summary>
        /// Routing grid.
        ///
        /// *** THIS WAS 256, AND `KarstNetwork.GridTooCoarse` HAS BEEN REPORTING TRUE EVER SINCE. ***
        ///
        /// A gate that reports a failure which nothing acts on is not a gate. Measured on the
        /// real EarthLike numbers (HillParams -0.01/0.12 -> MinimumRadius 59,400,
        /// MaximumRadius 67,200):
        ///
        ///       W     cell      min catchment   gate               sinks   passage
        ///     256   1.38 km2        10.88 km2   GRID TOO COARSE      194   28 m/km2
        ///     512   0.345 km2        3.50 km2   clean                521   67 m/km2
        ///
        /// At 256 the cell is so large that four of them already exceed Palmer's 3.5 km2 minimum
        /// catchment, so the GRID was setting the smallest possible cave rather than the
        /// hydrology -- and the mod shipped 2.8x fewer caves than the process calls for.
        ///
        /// It also makes the measurements true of the shipped thing for the first time: beta
        /// 0.441, Hack h 0.592, catchment p50 4.9 km2 and the rest of the scorecard were ALL
        /// taken at 512x256. Shipping 256x128 meant none of them described what was running.
        ///
        /// Cost is 4x the surface sampling and 4x the incision, which is why the heavy phases
        /// below are now sliced against the budget instead of running whole.
        /// </summary>
        public static int GridW = 512;

        /// <summary>Incision: measured best fit at 0.15 / 10 steps -- beta 0.441, Hack h 0.592, sum 1.033.</summary>
        public static double ErosionNumber = 0.15;
        public static int IncisionSteps = 10;

        /// <summary>Milliseconds of main thread this is allowed per tick.</summary>
        public static double BudgetMs = 2.0;

        public enum Phase { Sample, Fill, Incise, DatumProbe, DatumSolve, Karst, Table, Fractures, Conduits, Index, Ready, Failed }

        public Phase State { get { return _phase; } }
        public bool Ready { get { return _phase == Phase.Ready; } }
        public long PlanetId { get { return _planetId; } }

        public Lithology Lith { get { return _lith; } }
        public RiverFlow Flow { get { return _flow; } }
        public KarstNetwork Karst { get { return _karst; } }
        public WaterTable Table { get { return _table; } }
        public FractureSet Fractures { get { return _frac; } }
        public Conduit Conduits { get { return _cond; } }
        public ConduitIndex Index { get { return _idx; } }
        public double MeanSurfaceR { get { return _minR; } }
        public string LastError;

        private Phase _phase = Phase.Sample;
        private MyPlanet _planet;
        private long _planetId;
        private int _seed;
        private double _minR, _maxR, _radius;

        private Lithology _lith;
        private RiverFlow _flow;
        private KarstNetwork _karst;
        private WaterTable _table;
        private FractureSet _frac;
        private Conduit _cond;
        private ConduitIndex _idx;
        private SurfaceProbe _probe;

        private int _row;              // sampling cursor (rows done, for Describe)
        private int _cell;             // sampling cursor (cells done)
        private int _inciseDone;
        private double[] _z;
        private readonly Stopwatch _sw = new Stopwatch();

        /// <summary>Milliseconds actually spent in each phase, and the worst single tick.</summary>
        private readonly double[] _phaseMs = new double[12];
        private readonly double[] _worstMs = new double[12];
        public int Ticks;

        public PlanetGeology(MyPlanet planet, int seed)
        {
            _planet = planet;
            _seed = seed;
            _planetId = planet.EntityId;
            _radius = planet.MaximumRadius;
            _minR = planet.MinimumRadius;
            _maxR = planet.MaximumRadius;
            int h = Math.Max(2, GridW / 2);
            _flow = new RiverFlow(GridW, h, _radius);
            // No sea: a planet's waterline belongs to Fathom, and for caves the lowest cell
            // standing in as the outlet is both simpler and safer than guessing a sea level.
            _flow.SeaLevel = double.NegativeInfinity;
        }

        /// <summary>Advance by at most `BudgetMs` of work. Returns true when Ready.</summary>
        public bool Step()
        {
            if (_phase == Phase.Ready || _phase == Phase.Failed) return _phase == Phase.Ready;
            var was = _phase;
            _sw.Restart();
            try
            {
                switch (_phase)
                {
                    case Phase.Sample: DoSample(); break;
                    case Phase.Fill:   DoFill();   break;
                    case Phase.Incise: DoIncise(); break;
                    case Phase.DatumProbe: DoDatumProbe(); break;
                    case Phase.DatumSolve: DoDatumSolve(); break;
                    case Phase.Karst:  DoKarst();  break;
                    case Phase.Table:     DoTable();     break;
                    case Phase.Fractures: DoFractures(); break;
                    case Phase.Conduits:  DoConduits();  break;
                    case Phase.Index:     DoIndex();     break;
                }
            }
            catch (Exception e)
            {
                LastError = e.ToString();
                _phase = Phase.Failed;
            }
            _sw.Stop();
            Ticks++;
            int pi = (int)was;
            if (pi >= 0 && pi < _phaseMs.Length)
            {
                double ms = _sw.Elapsed.TotalMilliseconds;
                _phaseMs[pi] += ms;
                if (ms > _worstMs[pi]) _worstMs[pi] = ms;
            }
            return _phase == Phase.Ready;
        }

        private bool OutOfTime { get { return _sw.Elapsed.TotalMilliseconds >= BudgetMs; } }

        /// <summary>
        /// Surface radius per cell, in METRES ABOVE MINIMUM RADIUS. Rows at a time.
        /// </summary>
        private void DoSample()
        {
            var centre = _planet.PositionComp.GetPosition();
            // The cursor is a CELL index, not a row: at GridW 512 one row is 512 terrain
            // queries, which on its own overruns a 2 ms budget. Checked every 64 cells so the
            // check itself costs nothing measurable.
            int n = _flow.W * _flow.H;
            while (_cell < n)
            {
                int x = _cell % _flow.W, y = _cell / _flow.W;
                var d = _flow.DirOf(x, y);
                var probe = centre + d * _maxR;
                Vector3D sp = _planet.GetClosestSurfacePointGlobal(probe);
                _flow.Height[_flow.At(x, y)] = (sp - centre).Length() - _minR;
                _cell++;
                if ((_cell & 63) == 0 && OutOfTime) return;
            }
            _row = _flow.H;
            _phase = Phase.Fill;
        }

        private void DoFill()
        {
            _flow.FillDepressions();
            _flow.Accumulate();
            _z = new double[_flow.W * _flow.H];
            for (int i = 0; i < _z.Length; i++) _z[i] = _flow.Height[i];
            _phase = IncisionSteps > 0 ? Phase.Incise : Phase.DatumProbe;
        }

        /// <summary>
        /// One incision iteration per call. `Landscape.ReliefM` is 1.0 because height is already
        /// in metres here, so its internal metre conversion is the identity.
        /// </summary>
        private void DoIncise()
        {
            Landscape.ErosionNumber = ErosionNumber;
            Landscape.ReliefM = 1.0;
            // *** ONLY THE LAST STEP RE-SOLVES THE FLOW. ***
            // `Incise` ends with a full FillDepressions + Accumulate so its caller gets a
            // consistent flow. Calling it ten times with `steps = 1` therefore paid that solve
            // ten times AND the leading solve of the next call ten times: twenty solves, where
            // eleven do the same job. Measured at 3,908 ms against 2,287 ms, with the resulting
            // surface bit-identical on all 131,072 cells. The last step still finalises, because
            // Karst, the water table and the conduits all read the flow straight after this.
            bool last = _inciseDone + 1 >= IncisionSteps;
            Landscape.Incise(_flow, _z, 1, last);
            _inciseDone++;
            if (last) _phase = Phase.DatumProbe;
        }

        /// <summary>
        /// *** THE SHELF DATUM IS SOLVED PER PLANET, NOT SHIPPED. ***
        ///
        /// It was measured at **-0.10** against a smooth analytic test surface and **-0.25**
        /// against an eroded fractal one -- a 60% move caused by nothing but the surface changing,
        /// because karst outcrop is lithology INTERSECTED WITH TOPOGRAPHY. A real planet's surface
        /// is neither of those, so shipping either number would be shipping an answer to someone
        /// else's question.
        ///
        /// So it is bisected here against the one thing that is actually fixed: karst covers about
        /// **12%** of the continental surface. 24 directions-squared of sampling and 18 halvings
        /// is a few tens of thousands of solubility evaluations, once per planet.
        /// </summary>
        public static float KarstOutcropTarget = 0.12f;
        public static int DatumSolveSamples = 2048;

        private Vector3[] _dDirs;
        private float[] _dSurf;
        private int _dRow;
        private float _dLo = -1f, _dHi = 1f;
        private int _dIter;

        /// <summary>
        /// The expensive half of the datum solve: 2048 real surface radii. Sliced, because at
        /// GridW 512 this sits right after 131,072 surface samples and a whole-planet freeze is
        /// exactly what the state machine exists to prevent.
        /// </summary>
        private void DoDatumProbe()
        {
            if (_dDirs == null)
            {
                _dDirs = new Vector3[DatumSolveSamples];
                _dSurf = new float[DatumSolveSamples];
                double ga = Math.PI * (3.0 - Math.Sqrt(5.0));
                for (int i = 0; i < DatumSolveSamples; i++)
                {
                    double z = 1.0 - 2.0 * (i + 0.5) / DatumSolveSamples;
                    double rr = Math.Sqrt(Math.Max(0.0, 1.0 - z * z));
                    double th = ga * i;
                    _dDirs[i] = new Vector3((float)(rr * Math.Cos(th)), (float)(rr * Math.Sin(th)), (float)z);
                }
                // *** THE SAME SURFACE THE CARVE USES, OR THE MOUTH IS AIMED AT A GROUND THAT
            //     IS NOT THERE. ***
            //
            // MEASURED 2026-10-11, first run of the conduit carver on a new save:
            // 198 of 1,088 mouths (18%) never reached the surface, worst 64 m short, and the
            // owner found a BUMP on the grass where his first cave mouth should have been.
            //
            // The cause is two surfaces. The mouth is placed from `_probe`, and the carve
            // decides where rock is from `SurfaceGrid`. `PlanetSurfaceProbe` answers with
            // `GetClosestSurfacePointGlobal` -- the CLOSEST surface point to a point far out
            // in space, which on broken ground is not the point along that ray at all, and it
            // is measured against a different surface than the one that gets cut. Where the
            // two disagree the shaft is hollowed out UNDER a lid and the player finds a dome.
            //
            // `GridSurfaceProbe` has existed the whole time, and this file's own notes call it
            // "an order of magnitude finer than the flow grid, LOD-stable" -- it just was never
            // handed to the router. Use it whenever Caverns has a grid; fall back only when
            // geology builds before one exists.
            _probe = Surface != null ? Surface : (SurfaceProbe)new PlanetSurfaceProbe(_planet);
            }
            while (_dRow < DatumSolveSamples)
            {
                _dSurf[_dRow] = _probe.RadiusAt(ref _dDirs[_dRow]);
                _dRow++;
                if ((_dRow & 63) == 0 && OutOfTime) return;
            }
            _phase = Phase.DatumSolve;
        }

        /// <summary>One bisection halving per tick. Outcrop falls monotonically as the datum
        /// rises, so bisection is valid and each step is independent.</summary>
        private void DoDatumSolve()
        {
            float relief = (float)(_maxR - _minR);
            while (_dIter < 18)
            {
                float mid = 0.5f * (_dLo + _dHi);
                var probe = new Lithology();
                probe.Build(_seed, (float)_radius, (float)_minR, 3000f, relief + 500f,
                            Lithology.DefaultPaleoSeaRange, mid);
                int sol = 0;
                for (int i = 0; i < DatumSolveSamples; i++)
                    if (probe.IsSoluble(_dSurf[i] - 2f, ref _dDirs[i])) sol++;
                SolvedOutcrop = (float)sol / DatumSolveSamples;
                if (SolvedOutcrop > KarstOutcropTarget) _dLo = mid; else _dHi = mid;
                _dIter++;
                if (OutOfTime) return;
            }
            SolvedShelfDatum = 0.5f * (_dLo + _dHi);
            _dDirs = null; _dSurf = null;        // 2048 floats + vectors, not needed again

            // *** AND THE KARST COLUMN IS NOT BUILT UNLESS SOMETHING WANTS IT EITHER. ***
            //
            // Owner, 2026-10-11: *"we need a switch on anything that can be cut when fathom isnt
            // in the save."* Same shape as the conduit deferral below, and the same reasoning
            // with measured numbers: `Karst 146/146` and `Table 248/248` ms -- two single-tick
            // hitches on first approach to every planet.
            //
            // Who actually reads them: `_table` is consumed by Fathom's cave water table and by
            // the conduit route. `_karst` and `_lith` feed `_table`, the conduit route, and the
            // status line. With the conduit carver off AND Fathom absent from the save, all three
            // are built for nobody.
            //
            // NOT SKIPPED, DEFERRED -- `BuildKarstNow()`. `/caverns lithology` and a late
            // water-table request both reach for it, so skipping outright would orphan them the
            // way replacing a generator has orphaned a consumer three times in this mod.
            if (!Caverns.UseConduits && !Caverns.WantWaterTable)
            { _deferredKarst = true; _phase = Phase.Ready; return; }
            _phase = Phase.Karst;
        }

        private bool _deferredKarst;

        /// <summary>True once the soluble column, the karst network and the table exist.</summary>
        /// <summary>
        /// The surface the CARVE uses, injected by `Caverns` so the router and the carver
        /// agree about where the ground is. Null until a `SurfaceGrid` exists, in which case
        /// the planet-backed probe is used instead.
        /// </summary>
        public SurfaceProbe Surface;

        public bool KarstBuilt { get { return _karst != null && _table != null; } }

        /// <summary>
        /// Build the karst column, network, table and fractures now, on the calling tick. Costs
        /// about 400 ms measured, so it is only ever called from somewhere that has just been
        /// asked for one of them by name.
        /// </summary>
        public string BuildKarstNow()
        {
            if (KarstBuilt) return "karst: already built";
            if (_phase != Phase.Ready) return "karst: geology is still at " + _phase;
            try
            {
                _phase = Phase.Karst;
                DoKarst();          // -> Phase.Table
                DoTable();          // -> Phase.Fractures
                _frac = new FractureSet();
                _frac.Build(_seed, (float)_radius);
                _deferredKarst = false;
                return "karst: built on demand -- sinks " + _karst.Sinks.Count
                     + ", springs " + _karst.Springs.Count + ", seeps " + _table.SeepCount;
            }
            catch (Exception e) { return "karst: on-demand build FAILED -- " + e.ToString(); }
            finally { _phase = Phase.Ready; }
        }

        public float SolvedShelfDatum;
        public float SolvedOutcrop;

        private void DoKarst()
        {
            // The column has to cover every radius anything will ask about: the deepest cave
            // below the lowest ground, up to the highest ground.
            float relief = (float)(_maxR - _minR);
            _lith = new Lithology();
            _lith.Build(_seed, (float)_radius, (float)_minR, 3000f, relief + 500f,
                        Lithology.DefaultPaleoSeaRange, SolvedShelfDatum);

            _karst = new KarstNetwork();
            // heightToMetres is exactly 1.0: DoSample stored metres.
            _karst.Build(_flow, _lith, _minR, 1.0, Caverns.Params.WaterTable > 0f
                                                   ? Caverns.Params.WaterTable : 120.0);
            _phase = Phase.Table;
        }

        private void DoTable()
        {
            _table = new WaterTable();
            _table.Build(_flow, _karst, _lith, _minR, 1.0);
            _phase = Phase.Fractures;
        }

        private void DoFractures()
        {
            _frac = new FractureSet();
            _frac.Build(_seed, (float)_radius);

            // *** THE CONDUIT NETWORK IS NOT BUILT UNLESS SOMETHING WANTS IT. ***
            //
            // `Step()` runs under BudgetMs = 2.0 and every other phase respects it. `DoConduits`
            // did the whole route in ONE call, with a comment estimating "a few hundred ms". It
            // was measured in the offline harness on 2026-10-10: **951 ms**, plus 89 ms for the
            // index. That is 57 frames in a single tick, on first approach to every planet --
            // and `UseConduitNetwork` defaults to FALSE, so it was being paid for a carver that
            // does not run.
            //
            // NOT SKIPPED, DEFERRED. Skipping would orphan two consumers that read the network
            // even when branchwork is carving: `/caverns find` gets its entrance direction from
            // `Conduits.Segs` mouths, and its dry-spring count from `OverflowMouths`. So the
            // phase moves to a build-on-demand call. The cost lands on `/caverns find` -- a
            // command that already announces "this runs over several seconds" -- or on
            // `/caverns conduit`, where the owner has just asked for the network by name.
            if (Caverns.UseConduits) { _phase = Phase.Conduits; return; }
            CaveBiome.Conduits = null;       // branchwork lights itself; see the note in DoIndex
            CaveSampler.Conduits = null;
            _phase = Phase.Ready;
        }

        /// <summary>True once the conduit route and its index exist.</summary>
        public bool ConduitsBuilt { get { return _cond != null && _idx != null; } }

        /// <summary>
        /// Route the network NOW, on the calling tick, and say what it cost. For the two callers
        /// that genuinely need it: the conduit carver being switched on, and the mouth finder.
        /// Returns a line for the log -- never throws, because neither caller can usefully fail.
        /// </summary>
        public string BuildConduitsNow()
        {
            if (ConduitsBuilt) return "conduits: already built";
            if (_phase != Phase.Ready && _phase != Phase.Conduits && _phase != Phase.Index)
                return "conduits: geology is only at " + _phase + " -- not yet";

            // *** THE KARST COLUMN FIRST, BECAUSE I DEFERRED IT AND THEN FORGOT WHO NEEDED IT. ***
            //
            // Earlier today I made the karst column build lazily -- `_deferredKarst` -- so a
            // world with conduits off does not pay for a routing nobody asked for. That was
            // right, and it left this path broken: `DoConduits` hands `_karst`, `_table` and
            // `_frac` straight to `Conduit.Build`, and with the column deferred all three are
            // NULL. So the very command that asks for the network -- `/caverns conduit` --
            // would have routed it against nothing, on the first try, for a feature that had
            // been dormant for weeks and would have looked broken rather than un-built.
            //
            // `Phase.Ready` was the trap: deferring sets Ready precisely so load can finish,
            // which made every reader of `Ready` wrong about what was actually in memory.
            // Readiness of the PHASE is not readiness of the DATA.
            string pre = null;
            if (!KarstBuilt)
            {
                pre = BuildKarstNow();
                if (!KarstBuilt) return "conduits: karst column would not build -- " + pre;
            }

            var sw = Stopwatch.StartNew();
            try
            {
                DoConduits();
                double tc = sw.Elapsed.TotalMilliseconds;
                DoIndex();
                sw.Stop();
                return (pre != null ? pre + " ;; " : "")
                     + "conduits: routed on demand in " + tc.ToString("0") + " ms + index "
                     + (sw.Elapsed.TotalMilliseconds - tc).ToString("0") + " ms, "
                     + (_cond != null ? _cond.Segs.Count : 0) + " segs, "
                     + (_cond != null ? _cond.Mouths : 0) + " mouths"
                     + (_cond != null && _cond.CountryMouths > 0
                        ? " (" + _cond.CountryMouths + " from mouth country)" : "");
            }
            catch (Exception e)
            {
                _cond = null; _idx = null;
                return "conduits: on-demand build FAILED -- " + e.ToString();
            }
            finally { _phase = Phase.Ready; }
        }

        /// <summary>
        /// Route the network. This is the one heavy step that cannot be sliced finely, because a
        /// route has to run from its sink to its spring in one pass to merge correctly. It is
        /// O(n) and measured at a few hundred ms offline for 742 sinks plus 5,730 tributaries, so
        /// it takes one tick rather than being spread -- a single hitch on first approach, logged.
        /// </summary>
        private void DoConduits()
        {
            // The FINE ground, not the flow grid: a 740 m cell average put 63% of the conduits
            // above the true surface when this was measured.
            // *** THE SAME SURFACE THE CARVE USES, OR THE MOUTH IS AIMED AT A GROUND THAT
            //     IS NOT THERE. ***
            //
            // MEASURED 2026-10-11, first run of the conduit carver on a new save:
            // 198 of 1,088 mouths (18%) never reached the surface, worst 64 m short, and the
            // owner found a BUMP on the grass where his first cave mouth should have been.
            //
            // The cause is two surfaces. The mouth is placed from `_probe`, and the carve
            // decides where rock is from `SurfaceGrid`. `PlanetSurfaceProbe` answers with
            // `GetClosestSurfacePointGlobal` -- the CLOSEST surface point to a point far out
            // in space, which on broken ground is not the point along that ray at all, and it
            // is measured against a different surface than the one that gets cut. Where the
            // two disagree the shaft is hollowed out UNDER a lid and the player finds a dome.
            //
            // `GridSurfaceProbe` has existed the whole time, and this file's own notes call it
            // "an order of magnitude finer than the flow grid, LOD-stable" -- it just was never
            // handed to the router. Use it whenever Caverns has a grid; fall back only when
            // geology builds before one exists.
            _probe = Surface != null ? Surface : (SurfaceProbe)new PlanetSurfaceProbe(_planet);
            _cond = new Conduit();
            _cond.Build(_flow, _karst, _lith, _table, _frac, _probe, _minR, 1.0, _seed);
            _phase = Phase.Index;
        }

        private void DoIndex()
        {
            _idx = new ConduitIndex();
            _idx.Build(_cond);
            // The paint and the flora read light, bend loss and the way out from here.
            // ONLY when the conduit network is the thing being carved. `CaveBiome.LuxFor`
            // measures illuminance along THESE passages; if branchwork is carving, pointing the
            // light model at conduits nobody dug would light caves that are not there and leave
            // the real ones unlit. Null makes LuxFor fall back to the plugin's own light model.
            CaveBiome.Conduits = Caverns.UseConduits ? _idx : null;
            // The FIELD needs it too, not just the light model: the routed network is the
            // skeleton the carve shapes, so every voxel asks it.
            CaveSampler.Conduits = Caverns.UseConduits ? _idx : null;
            _phase = Phase.Ready;
        }

        public string Describe()
        {
            if (_phase == Phase.Failed) return "geology FAILED: " + (LastError ?? "?");
            if (_phase != Phase.Ready)
                return "geology " + _phase + " (tick " + Ticks + ") " + (_phase == Phase.Sample
                        ? " " + _cell + "/" + (_flow.W * _flow.H)
                        : _phase == Phase.Incise ? " " + _inciseDone + "/" + IncisionSteps : "");
            // *** NULL-SAFE: the karst column may be DEFERRED, not missing. ***
            // Reading `_karst.Sinks` here would throw on a world where nothing asked for it, and
            // a status line that throws is worse than one that says "not built".
            if (!KarstBuilt)
                return "geology ready: grid " + _flow.W + "x" + _flow.H
                     + ", shelf datum " + SolvedShelfDatum.ToString("0.00") + " (solved)"
                     + ", karst column DEFERRED (nothing has asked: conduits off"
                     + (Caverns.FathomPresent ? "" : ", Fathom not in the save")
                     + ") -- /caverns karst builds it"
                     + ", conduits " + (_cond == null ? 0 : _cond.Segs.Count)
                     + " | " + Timing();
            return "geology ready: grid " + _flow.W + "x" + _flow.H
                 + ", sinks " + _karst.Sinks.Count
                 + ", springs " + _karst.Springs.Count + " (" + _karst.UnderflowCount + " wet)"
                 + ", seeps " + _table.SeepCount
                 + ", shelf datum " + SolvedShelfDatum.ToString("0.00") + " (solved)"
                 + ", table grad " + _table.GradientP50MPerKm.ToString("0.0") + " m/km"
                 + ", conduits " + (_cond == null ? 0 : _cond.Segs.Count)
                 + " (" + (_cond == null ? 0 : _cond.Leads) + " leads, "
                 + (_cond == null ? 0 : _cond.Tributaries) + " tribs)"
                 + ", mouths " + (_cond == null ? 0 : _cond.Mouths)
                 + " (+" + (_cond == null ? 0 : _cond.OverflowMouths) + " dry springs, "
                 + (_cond == null ? 0 : _cond.OverflowUnreached) + " unreached)"
                 + ", min catchment " + (_karst.EffectiveMinCatchmentM2 / 1e6).ToString("0.00") + " km2"
                 + (_karst.GridTooCoarse ? " [GRID TOO COARSE]" : "")
                 + " | " + Timing();
        }

        /// <summary>Measured cost per phase: total ms, and the worst single tick in it.</summary>
        public string Timing()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("ticks ").Append(Ticks).Append(", ms/worst:");
            for (int i = 0; i < _phaseMs.Length; i++)
            {
                if (_phaseMs[i] <= 0.0) continue;
                sb.Append(' ').Append(((Phase)i).ToString())
                  .Append(' ').Append(_phaseMs[i].ToString("0"))
                  .Append('/').Append(_worstMs[i].ToString("0"));
            }
            return sb.ToString();
        }
    }
}
