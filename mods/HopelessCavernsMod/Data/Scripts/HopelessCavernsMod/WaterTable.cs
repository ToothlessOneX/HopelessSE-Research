using System;
using System.Collections.Generic;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** THE SECOND WATER SURFACE. THE ONE FATHOM CANNOT COMPUTE FOR ITSELF. ***
    ///
    /// Owner, 2026-10-08: *"the water mod will also need to be tuned at the same time ... because
    /// it needs to know what we are carving and adding in paralel and where"* and
    /// *"fathoms water model is flawed. it needed the cave work to complete."*
    ///
    /// Both are right, and the flaw is one line. `Hydro.IsWetOrFlooded` opens with
    ///
    ///     if (pointRadius &gt; waterRadius) return false;        // above the waterline: dry
    ///
    /// so a point is wet or dry against **one water radius per direction**. On land that radius is
    /// the lake or sea surface, which sits BELOW the terrain -- so every void inside a hill is
    /// unconditionally dry, and an underground lake cannot exist in that model at all. The patch
    /// in `Cavity.cs` fixed the opposite case (a void UNDER the sea read dry, and a swimming
    /// player fell and died), but it could only widen the existing test; it could not invent a
    /// level for water that the surface knows nothing about.
    ///
    /// A karst system needs TWO surfaces: the surface water level, and the WATER TABLE. Fathom's
    /// `Lakes.cs` already carries the right machinery for many bodies each at its own level -- it
    /// measures 134 separate basins at +180 m on EarthLike -- so what is missing is not machinery
    /// but a SOURCE of underground levels. That source is the cave network, which is why this file
    /// lives here and not there.
    ///
    /// *** WHAT ANCHORS IT, AND WHAT IS DERIVED RATHER THAN MEASURED. ***
    ///
    /// ANCHORED (sourced):
    ///   - *"Underflow springs usually sit near the elevation of a nearby base-level stream, where
    ///     hydraulic heads are lowest"* -- so the table's base level is the valley floor AT A
    ///     SPRING, and `KarstNetwork.Springs` already finds those. Overflow springs sit *slightly
    ///     higher*, seasonal, active at peak flow: that is the flood table, not this one.
    ///   - *"There may be any number of perched water tables at various levels, depending on how
    ///     conduits and caves are connected"*, with a shale bed as the aquitard. Perching is a
    ///     real, named phenomenon and it is a CONNECTIVITY property -- a cave-network property.
    ///     `Lithology` already knows where the insoluble beds are.
    ///   - The table's slope depends on matrix conductivity against conduit capacity. Qualitative
    ///     in the source, but it fixes the FORM: capacity flattens the table, matrix steepens it.
    ///   - Flow is mostly VERTICAL in the vadose zone and mostly SUB-HORIZONTAL along conduits in
    ///     the phreatic zone. That is the morphology rule the conduit router will read off this.
    ///   - Palmer: water level rises of **more than 100 m** are common in allogenic-fed caves.
    ///     That is the flood range, kept separate from the static table.
    ///
    /// DERIVED, WITH ITS ASSUMPTION IN THE OPEN:
    ///   No source on file gives a numeric karst water-table gradient -- two were checked and both
    ///   define the quantity without valuing it. So it is BOUNDED from Palmer's measurements
    ///   instead of invented: Mystery Cave holds **21 km of mapped passage at 20-40 m depth**.
    ///   Mapped passage is sinuous, so at 3x sinuosity that is ~7 km of straight-line extent
    ///   inside a ~20 m head band, giving order **1-3 m/km**. The sinuosity factor is the
    ///   assumption; the 21 km and the 20-40 m are measured. A karst table being this flat is also
    ///   what the qualitative statement predicts, since conduit capacity is what flattens it.
    ///
    /// *** WHAT THIS PUBLISHES, AND WHY IT IS ONE OBJECT AND NOT TWO. ***
    ///
    /// The conduit router needs the table to decide passage shape (vadose canyon above, phreatic
    /// tube below -- Palmer's distinction). Fathom needs the table to decide where water stands
    /// underground. Same surface, two consumers. Building it once in the mod that owns the rock is
    /// the only arrangement in which they cannot disagree.
    /// </summary>
    public sealed class WaterTable
    {
        /// <summary>
        /// How much of the local relief above the discharge point the table gives up, 0..1.
        /// 0 puts the table on the ground everywhere; 1 puts it flat at the spring's elevation.
        /// In karst it is HIGH -- conduit capacity bleeds head away, which is why a karst table is
        /// much flatter than a porous-medium one. This is the one scale, and it is SOLVED against
        /// the derived 1-3 m/km bound rather than asserted.
        /// </summary>
        /// SOLVED 2026-10-08 against the derived bound. Sweep, 13k segments, fine probe:
        ///   damp 0.50 -> gradient p50 9.71 m/km   depth p50 22 m
        ///   damp 0.70 -> 5.87                      27 m
        ///   damp 0.85 -> **2.95**                  32 m
        ///   damp 0.95 -> **0.99**                  35 m
        ///   damp 0.99 -> 0.20                      36 m
        /// The derived bound is order 1-3 m/km, so 0.85-0.95 satisfies it and 0.90 is its middle.
        /// Depth p50 then lands at 32-35 m against Palmer's Mystery Cave band of 20-40 m, which
        /// nothing here aimed at. Segments above the true ground fell from 63% to 2.66% and that
        /// residual is flat in damping -- it is the vadose shaft tops and joint-snapped legs
        /// reaching daylight, i.e. the entrances.
        public static double Damping = 0.90;

        /// <summary>The table gradient that came out, m/km, p50 and p90. Measured, not set.</summary>
        public double GradientP50MPerKm, GradientP90MPerKm;

        /// <summary>
        /// The table can rise to the ground but not through it: where it would, water emerges.
        /// Those cells are seeps and they are an OUTPUT, not an input -- a second population of
        /// springs that nothing placed.
        /// </summary>
        public static double MinCoverM = 0.0;

        /// <summary>
        /// *** PERPETUAL SUMMER. THE GAME HAS NO SEASONS, SO A STATE IS CHOSEN AND HELD. ***
        /// Owner, 2026-10-08: *"the game has no seasons so we will have to pick a state and keep
        /// it there for now. perpetual summer would be best."*
        ///
        /// That decides three things that were otherwise ambiguous, and it simplifies all of them:
        ///
        ///  1. THE TABLE IS THE LOW-FLOW TABLE. Palmer measures water-level rises of **more than
        ///     100 m** in allogenic-fed caves, but those are FLOOD response. With no seasons there
        ///     is no flood, so the figure is recorded here and deliberately not applied. It is
        ///     kept so it is not re-derived if seasons ever arrive.
        ///
        ///  2. OVERFLOW SPRINGS ARE DRY. The sourced distinction is that underflow springs sit at
        ///     base level and run perennially, while *"overflow spring outlets sit at slightly
        ///     higher elevations"* and are *"seasonal or intermittent, most active during peak
        ///     flows or floods"*. Summer is low flow, so an overflow spring carries no water.
        ///     It is still a cave ENTRANCE -- and a dry resurgence mouth at the foot of a hill is
        ///     how most real caves are actually entered, which gives the system entrances at the
        ///     BOTTOM as well as the sinks at the top.
        ///
        ///  3. THE EPIPHREATIC BAND IS CARVED BUT DRY. The zone between the low-flow table and the
        ///     flood table was dissolved by water over geological time, so the GEOMETRY is there;
        ///     in perpetual summer it holds no water. That is a real cave: a dry streamway you
        ///     walk along in summer. It costs nothing and it is more walkable than a sump.
        /// </summary>
        public static double FloodRiseM_NotAppliedNoSeasons = 100.0;

        /// <summary>A spring whose table sits within this of the ground is an underflow spring: wet.</summary>
        public static double UnderflowToleranceM = 5.0;

        private int _w, _h;
        private double[] _springGround; // THE regional field: each catchment's base-level ground, m
        private double[] _tableR;       // table at CELL resolution, for the audit only
        private double[] _perchR;
        private double[] _surfR;
        private bool[] _land;
        private RiverFlow _flow;

        /// <summary>
        /// *** WHY THE REGIONAL FIELD IS PUBLISHED AND THE TABLE IS NOT. ***
        ///
        /// `springGround` is a CATCHMENT property -- the ground elevation at the discharge point
        /// every cell drains to. It is smooth, regional, and perfectly happy at 740 m cells.
        /// `ground` is a LOCAL property and is not: that mismatch is what put 63% of the conduits
        /// above the surface. So the table is never stored at cell resolution for use; it is
        /// EVALUATED at the asker's own resolution:
        ///
        ///     table(p) = ground(p) - Damping * (ground(p) - springGround[cell(p)])
        ///
        /// Every consumer already knows its own ground radius -- the carve has `SurfaceGrid`, and
        /// Fathom computes `gr = GroundRadius(p)` on the very line that needs this -- so passing
        /// it in costs nothing and removes the resolution error instead of clamping it.
        /// </summary>
        public double[] RawSpringGround { get { return _springGround; } }

        public int SeepCount;          // cells where the table reached the ground on its own
        public int PerchCount;

        /// <summary>
        /// Solve the table. A multi-source sweep outward from every spring over the land grid,
        /// accumulating real arc distance, because head is gained with distance from the
        /// discharge point and the discharge points are the springs.
        /// </summary>
        public void Build(RiverFlow flow, KarstNetwork karst, Lithology lith,
                          double meanSurfaceR, double heightToMetres)
        {
            _flow = flow;
            _w = flow.W; _h = flow.H;
            int n = _w * _h;
            _tableR = new double[n]; _perchR = new double[n]; _springGround = new double[n];
            _surfR = new double[n]; _land = new bool[n];
            SeepCount = 0; PerchCount = 0;

            for (int i = 0; i < n; i++)
            {
                _surfR[i] = meanSurfaceR + flow.Height[i] * heightToMetres;
                _land[i] = !flow.IsSea(i);
                _tableR[i] = double.MaxValue;
            }

            // *** THE TABLE IS A SUBDUED REPLICA OF THE GROUND. ***
            //
            // Owner, 2026-10-08: *"You need to stop paying so much attention to constants when
            // the terrain we are working with is the oposite of a constant."* Exactly the fault.
            //
            // Three versions of this function tried to make a scalar carry a field. The first two
            // solved one global potential with a uniform gradient and a minimum over sources, so
            // the planet's lowest spring set the head everywhere in reach. The third swept head
            // along flow paths at a fixed `GradientMPerKm` -- better, but still a constant slope
            // laid over terrain that has no constant slope, and computed from `RiverFlow.Height`,
            // a **740 m cell average**. Measured against the TRUE surface, **63% of conduit
            // segments came out above the ground**, median depth -17 m; against the coarse cell
            // the same network read 0.3%, so the flattering statistic hid it. The reflex then was
            // to add `MinCoverM = 8f`, which is a scalar patch over a field error.
            //
            // The hydrogeology is not a gradient. An unconfined water table is a **subdued
            // replica of the topography**: it rises where the ground rises and falls where the
            // ground falls, damped, pinned at its discharge points. In karst it is MORE subdued
            // than in porous rock, because conduit capacity bleeds head away -- which is why
            // Mystery Cave holds 21 km of passage inside a 20-40 m depth band.
            //
            //     table(x) = ground(x) - damping * (ground(x) - springGround)
            //
            // with `damping` in 0..1. Two things follow for free and neither needs a constant:
            //   * the table is BELOW the ground wherever ground > springGround, by construction,
            //     so there is no clamp and nothing to tune;
            //   * the table's GRADIENT is now an outcome of the local relief rather than imposed,
            //     so a steep catchment gets a steep table and a flat one a flat table. The
            //     derived bound from Palmer (order 1-3 m/km) becomes something to MEASURE instead
            //     of something to assert.
            //
            // `ground` is read from a FINE probe, not the flow grid, because that resolution
            // mismatch is what produced the 63%.
            double seaR = meanSurfaceR + flow.SeaLevel * heightToMetres;

            // Each cell's own discharge point: walk down the flow path to the first wet spring,
            // and remember that spring's ground elevation. Downstream-first order makes this one
            // O(n) pass -- ascending filled elevation IS that order, because `Down` always points
            // to strictly lower filled ground.
            var springGround = _springGround;
            var isSource = new bool[n];
            for (int i = 0; i < n; i++) springGround[i] = double.MaxValue;

            for (int i = 0; i < n; i++)
                if (!_land[i]) { springGround[i] = seaR; isSource[i] = true; }

            if (karst != null)
                for (int s = 0; s < karst.Springs.Count; s++)
                {
                    // Only UNDERFLOW springs set head: an overflow spring is dry in perpetual
                    // summer, so pinning the table at its elevation would raise it to a level no
                    // water reaches.
                    if (karst.Springs[s].Overflow) continue;
                    int c = karst.Springs[s].Cell;
                    if (c < 0 || c >= n || !_land[c]) continue;
                    springGround[c] = _surfR[c];
                    isSource[c] = true;
                }

            var order = new int[n];
            var key = new double[n];
            for (int i = 0; i < n; i++) { order[i] = i; key[i] = flow.Filled[i]; }
            Array.Sort(key, order);

            for (int k = 0; k < n; k++)
            {
                int c = order[k];
                if (!_land[c] || isSource[c]) continue;
                int d = flow.Down[c];
                springGround[c] = (d >= 0 && springGround[d] != double.MaxValue)
                                ? springGround[d]
                                : _surfR[c];          // no outlet found: its own ground is base level
            }

            for (int i = 0; i < n; i++)
            {
                if (!_land[i]) { _tableR[i] = seaR; continue; }
                double g = _surfR[i];
                double b = springGround[i];
                if (b > g) b = g;                      // a discharge point above us is not ours
                _tableR[i] = g - Damping * (g - b);
            }

            // *** THE GRADIENT IS NOW AN OUTCOME. MEASURE IT. ***
            // Derived bound from Palmer: Mystery Cave holds 21 km of mapped passage inside a
            // 20-40 m depth band, so at 3x sinuosity that is ~7 km straight in ~20 m of head --
            // order 1-3 m/km. Nothing above imposes that; this reports whether it fell out.
            {
                var grads = new List<double>();
                for (int y = 1; y < _h - 1; y += 2)
                    for (int x = 0; x < _w; x += 2)
                    {
                        int c = flow.At(x, y);
                        if (!_land[c]) continue;
                        int e = flow.At(x + 1, y);
                        if (!_land[e]) continue;
                        double step = flow.StepM(y, 1, 0);
                        if (!(step > 0.0)) continue;
                        grads.Add(Math.Abs(_tableR[e] - _tableR[c]) / step * 1000.0);
                    }
                grads.Sort();
                if (grads.Count > 0)
                {
                    GradientP50MPerKm = grads[grads.Count / 2];
                    GradientP90MPerKm = grads[(int)(grads.Count * 0.9)];
                }
            }

            // Clip to the ground and count what emerges. A table that reaches the surface is a
            // seep, and that is a result rather than a placement.
            for (int i = 0; i < n; i++)
            {
                if (!_land[i]) continue;
                if (_tableR[i] == double.MaxValue) { _tableR[i] = seaR; continue; }
                double cap = _surfR[i] - MinCoverM;
                if (_tableR[i] >= cap) { _tableR[i] = cap; SeepCount++; }
            }

            // Perching: an insoluble bed between the regional table and the ground holds water
            // above the regional table. That is where an underground LAKE sits rather than merely
            // a saturated zone, and it is the thing Fathom needs a level for.
            if (lith != null)
                for (int i = 0; i < n; i++)
                {
                    if (!_land[i]) continue;
                    var d = flow.DirOf(i % _w, i / _w);
                    var u = new Vector3((float)d.X, (float)d.Y, (float)d.Z);
                    float baseR, topR;
                    // Look for a soluble formation ABOVE the regional table: its floor is a seal,
                    // so water entering it from above cannot get down to the regional table.
                    double probe = _tableR[i] + 20.0;
                    if (probe >= _surfR[i] - 2.0) continue;
                    if (!lith.TryFormation((float)probe, ref u, out baseR, out topR)) continue;
                    if (baseR <= _tableR[i] + 1.0) continue;      // same formation, not perched
                    _perchR[i] = baseR + 1.0;                      // standing on the seal
                    PerchCount++;
                }
        }

        /// <summary>
        /// The table at the CALLER'S OWN resolution. `groundRadiusM` is the local ground the
        /// caller already knows -- `SurfaceGrid` in the carve, `GroundRadius(p)` in Fathom.
        /// Below that ground by construction whenever the ground is above its own base level, so
        /// there is nothing to clamp.
        /// </summary>
        public double RadiusAt(Vector3D dir, double groundRadiusM)
        {
            if (_springGround == null || _flow == null) return 0.0;
            int i = _flow.IndexOfDir(dir);
            double b = _springGround[i];
            if (b > groundRadiusM) b = groundRadiusM;
            return groundRadiusM - Damping * (groundRadiusM - b);
        }

        /// <summary>
        /// Coarse form, for the audit and for anything that has no better ground than the flow
        /// grid's. NOT for placing geometry -- that is the mismatch this class exists to fix.
        /// </summary>
        public double RadiusAtCoarse(Vector3D dir)
        {
            if (_tableR == null || _flow == null) return 0.0;
            return _tableR[_flow.IndexOfDir(dir)];
        }

        /// <summary>The base-level ground this direction drains to, metres. The regional field.</summary>
        public double SpringGroundAt(Vector3D dir)
        {
            if (_springGround == null || _flow == null) return 0.0;
            return _springGround[_flow.IndexOfDir(dir)];
        }

        /// <summary>The perched table radius here, or 0 where there is none.</summary>
        public double PerchedRadiusAt(Vector3D dir)
        {
            if (_perchR == null || _flow == null) return 0.0;
            return _perchR[_flow.IndexOfDir(dir)];
        }

        /// <summary>
        /// Is a point below standing water? This is what Fathom's `IsWetOrFlooded` needs in place
        /// of a single surface water radius, for any point beneath the terrain.
        /// </summary>
        public bool IsPhreatic(Vector3D dir, double pointRadius, double groundRadiusM)
        {
            if (_springGround == null || _flow == null) return false;
            if (pointRadius <= RadiusAt(dir, groundRadiusM)) return true;
            double p = _perchR[_flow.IndexOfDir(dir)];
            return p > 0.0 && pointRadius <= p;
        }

        /// <summary>
        /// Is this spring an UNDERFLOW spring -- at base level, perennial, and therefore wet in
        /// perpetual summer -- or an OVERFLOW spring, perched above the low-flow table and so a
        /// dry entrance? `cell` is a `KarstNetwork.Spring.Cell`.
        /// </summary>
        public bool IsUnderflowSpring(int cell)
        {
            if (_tableR == null || cell < 0 || cell >= _w * _h || !_land[cell]) return false;
            return (_surfR[cell] - _tableR[cell]) <= UnderflowToleranceM;
        }

        /// <summary>Depth of the table below the local ground, metres. For the audit.</summary>
        public double DepthAt(int cell) { return _surfR[cell] - _tableR[cell]; }
        public bool IsLand(int cell) { return _land[cell]; }
        public double PerchR(int cell) { return _perchR[cell]; }
        public int Cells { get { return _w * _h; } }
        public int W { get { return _w; } }
        public int H { get { return _h; } }

        /// <summary>
        /// The raw table radii, metres, row-major W x H, north row first -- for publishing across
        /// a mod boundary. Arrays and primitives are the only payload a mod message can safely
        /// carry: our own structs live in OUR assembly and the receiving mod cannot see them.
        /// </summary>
        public double[] RawTableR { get { return _tableR; } }
        public double[] RawPerchR { get { return _perchR; } }

        /// <summary>
        /// A binary min-heap, written out rather than taken from the framework: SortedSet and
        /// PriorityQueue are not on the .NET the game runs, and a Mono-only collection throws a
        /// TypeLoadException the first time the method is jitted.
        /// </summary>
        private sealed class MinHeap
        {
            private int[] _item; private double[] _key; private int _n;
            public MinHeap(int cap) { _item = new int[cap + 1]; _key = new double[cap + 1]; }
            public int Count { get { return _n; } }
            public void Push(int item, double key)
            {
                if (_n + 1 >= _item.Length)
                {
                    var ni = new int[_item.Length * 2]; var nk = new double[_key.Length * 2];
                    Array.Copy(_item, ni, _item.Length); Array.Copy(_key, nk, _key.Length);
                    _item = ni; _key = nk;
                }
                int i = ++_n; _item[i] = item; _key[i] = key;
                while (i > 1 && _key[i >> 1] > _key[i])
                {
                    int p = i >> 1;
                    int ti = _item[p]; double tk = _key[p];
                    _item[p] = _item[i]; _key[p] = _key[i];
                    _item[i] = ti; _key[i] = tk;
                    i = p;
                }
            }
            public int Pop(out double key)
            {
                int top = _item[1]; key = _key[1];
                _item[1] = _item[_n]; _key[1] = _key[_n]; _n--;
                int i = 1;
                while (true)
                {
                    int l = i << 1, r = l + 1, m = i;
                    if (l <= _n && _key[l] < _key[m]) m = l;
                    if (r <= _n && _key[r] < _key[m]) m = r;
                    if (m == i) break;
                    int ti = _item[m]; double tk = _key[m];
                    _item[m] = _item[i]; _key[m] = _key[i];
                    _item[i] = ti; _key[i] = tk;
                    i = m;
                }
                return top;
            }
        }
    }
}
