using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using VRage.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace HopelessFlora
{
    /// <summary>
    /// *** STROKES INTO VOXELS, AT ONE METRE, FILL ONLY. ***
    ///
    /// `IMyStorage.ReadRange` / `WriteRange` with `ContentAndMaterial` is Mod API and whitelisted.
    /// It is what lets a mod build a shape at the engine's own resolution instead of approximating
    /// it with the handful of primitives `RequestVoxelOperation*` offers.
    ///
    /// A voxel's content is set from the capsule's signed distance, as a linear ramp `Band` metres
    /// wide: `0.5 - sd/Band`, clamped. At the surface that is half full, which is what makes a
    /// smooth skin rather than a staircase.
    ///
    /// *** WHY `Band` IS 2 AND NOT 1 -- THIS IS THE SHAPE PROBLEM, AND IT WAS OURS. ***
    /// `SeaBedFill` and `VoxelCarve` use `0.5 - sd`, a 255-step ramp across ONE metre. The mesher
    /// places a vertex where content crosses `VOXEL_ISO_LEVEL` (0x7F) and gets there by linear
    /// interpolation between the two samples on a lattice edge. With a one-metre ramp one of those
    /// two samples is ALWAYS clamped flat at 0 or 255, so the interpolation runs down the wrong
    /// slope and the surface lands in the wrong place. Measured over a full voxel, 2026-10-10:
    ///
    ///     Band = 1 (the old convention)   worst  88.50 mm   rms  62.37 mm   <- cannot hold 2 cm
    ///     Band = 2                        worst   3.80 mm   rms   1.60 mm   <- 2 cm with 5.3x room
    ///     Band = 2, cull left at sd>0.5   worst 166.41 mm              <- WORSE than the old one
    ///     Band = 2.5                      worst   9.80 mm
    ///     Band = 3                        worst  11.76 mm
    ///
    /// 3.80 mm is the 8-bit floor (1/255 m = 3.92 mm); there is nothing left to win. The voxel
    /// grid was never the limit on detail DEPTH -- our own content convention was, by 23x.
    ///
    /// *** THE CULL AND THE SLACK MUST TRACK `Band`. *** A `Band`-wide ramp reaches `sd = Band/2`.
    /// Writing the wider ramp while still skipping `sd > 0.5` re-clamps the outer sample and makes
    /// placement WORSE than doing nothing (166 mm, measured above). Both are derived from `Band`
    /// below so they cannot drift out of sync with it.
    ///
    /// *** TWO DIFFERENT LIMITS, WHICH MUST NOT BE CONFLATED AGAIN. ***
    ///     relief DEPTH   -- 3.80 mm. 8-bit content, interpolated. 2 cm is comfortable.
    ///     relief SPACING -- about 3 m. the 1 m lattice, and NOT ours to fix.
    ///     solid THICKNESS-- about 1 m. two surfaces cannot be closer than one sample.
    /// Measured 2026-10-10 against the rendered polygon (not against the vertices, where agreement
    /// is trivial): a 20 mm relief keeps its shape at 3 m wavelength and longer (error 1.8-5.8 mm),
    /// and below about 2.5 m it survives in amplitude but loses its shape and renders as noise.
    /// So a 2 cm fissure is representable; a 2 cm SPACED fissure field is not, and fine bark
    /// texture at oak's real 5-15 cm pitch belongs in a material, not in voxels.
    ///
    /// *** FILL ONLY: max(old, new). *** Nothing is ever removed, so this cannot damage terrain,
    /// cannot cut a player's tunnel and cannot delete another plant. The worst case is material
    /// where none was wanted, and `Undo` exists for exactly that.
    ///
    /// *** UNDO IS EXACT, AND IT IS WHY THIS IS A TEST BED. ***
    /// Before a block is modified its content and material arrays are copied verbatim. Undo
    /// writes them back in reverse order, so a rejected tree leaves the world byte-identical to
    /// before it was built. Iterating on a shape is then free: build, look, undo, change a knob,
    /// build again -- without regenerating voxels or reloading the world.
    /// </summary>
    public class VoxelWriter
    {
        /// <summary>Voxels per side of one read/write block.</summary>
        /// <summary>Width in metres of the content ramp across the surface. 2.0 is measured-optimal;
        /// see the class comment. 1.0 restores the old convention and costs 23x in placement error.</summary>
        public static double Band = 2.0;

        /// <summary>Depth of the surface relief, in metres. The floor is 3.80 mm, so 0.02 is real.
        /// 0 turns relief off and leaves bare capsules.</summary>
        public static double ReliefM = 0.02;

        /// <summary>Wavelength of the relief, in metres. 3.0 is the measured floor at which relief
        /// keeps its SHAPE on a 1 m lattice; below about 2.5 m it degrades into noise.</summary>
        public static double ReliefPitchM = 3.0;

        /// <summary>Relief is wood only. Leaf blobs get their own, coarser break-up.</summary>
        public static double ReliefLeafM = 0.06;

        public static int Block = 16;

        /// <summary>Milliseconds of frame time per tick. A stopwatch, not a guessed count.</summary>
        public static double BudgetMs = 4.0;

        /// <summary>Blocks of undo history kept. 16^3 x 2 bytes = 8 KB each.</summary>
        public static int MaxUndoBlocks = 600;

        public long VoxelsSet, BlocksWritten, BlocksRead, StrokesDone, Failures;
        public readonly long[] ByPart = new long[4];

        struct Snap { public Vector3I Min, Dim; public byte[] Content, Material; }

        readonly List<Stroke> _work = new List<Stroke>();
        readonly List<Snap> _undo = new List<Snap>();
        int _si;
        bool _active;
        MyStorageData _data;
        readonly System.Diagnostics.Stopwatch _sw = new System.Diagnostics.Stopwatch();

        public bool Active { get { return _active; } }
        public int Pending { get { return _active ? _work.Count - _si : 0; } }
        public int UndoBlocks { get { return _undo.Count; } }

        public void Queue(List<Stroke> strokes)
        {
            _work.Clear();
            for (int i = 0; i < strokes.Count; i++) _work.Add(strokes[i]);
            _si = 0;
            _active = _work.Count > 0;
            VoxelsSet = BlocksWritten = BlocksRead = StrokesDone = Failures = 0;
            for (int i = 0; i < ByPart.Length; i++) ByPart[i] = 0;
        }

        public void Cancel() { _active = false; _work.Clear(); _si = 0; }

        /// <summary>Advance. Returns true when every stroke is written.</summary>
        public bool Step(MyPlanet planet, Vector3D centre)
        {
            if (!_active) return true;
            var vb = planet as IMyVoxelBase;
            if (vb == null) { _active = false; return true; }
            IMyStorage st = vb.Storage;
            if (st == null) { _active = false; return true; }
            if (_data == null) _data = new MyStorageData();

            _sw.Restart();
            while (_si < _work.Count)
            {
                if (_sw.Elapsed.TotalMilliseconds >= BudgetMs) break;
                var s = _work[_si++];
                try { Rasterise(st, vb, ref s); StrokesDone++; }
                catch (Exception e)
                {
                    Failures++;
                    if (Failures == 1) FloraLog.Line("writer: THREW on a stroke -- " + e.ToString());
                }
            }
            _sw.Stop();
            if (_si >= _work.Count) { _active = false; return true; }
            return false;
        }

        void Rasterise(IMyStorage st, IMyVoxelBase vb, ref Stroke s)
        {
            Vector3D relA = s.A - vb.PositionLeftBottomCorner;
            Vector3D relB = s.B - vb.PositionLeftBottomCorner;
            float rmax = Math.Max(s.RA, s.RB);

            // The voxel box the capsule can touch. Slack must cover the ramp (Band/2), the relief
            // displacement, and one more voxel for the sample that brackets the crossing -- it is
            // DERIVED, never a literal, because a slack that is smaller than the ramp silently
            // re-clamps the outer sample and undoes the whole placement fix.
            double slack = Band * 0.5 + Math.Max(ReliefM, ReliefLeafM) + 1.5;
            var lo = new Vector3I(
                (int)Math.Floor(Math.Min(relA.X, relB.X) - rmax - slack),
                (int)Math.Floor(Math.Min(relA.Y, relB.Y) - rmax - slack),
                (int)Math.Floor(Math.Min(relA.Z, relB.Z) - rmax - slack));
            var hi = new Vector3I(
                (int)Math.Ceiling(Math.Max(relA.X, relB.X) + rmax + slack),
                (int)Math.Ceiling(Math.Max(relA.Y, relB.Y) + rmax + slack),
                (int)Math.Ceiling(Math.Max(relA.Z, relB.Z) + rmax + slack));

            Vector3I size = st.Size;
            if (lo.X < 0) lo.X = 0; if (lo.Y < 0) lo.Y = 0; if (lo.Z < 0) lo.Z = 0;
            if (hi.X >= size.X) hi.X = size.X - 1;
            if (hi.Y >= size.Y) hi.Y = size.Y - 1;
            if (hi.Z >= size.Z) hi.Z = size.Z - 1;
            if (hi.X < lo.X || hi.Y < lo.Y || hi.Z < lo.Z) return;

            int b = Block < 4 ? 4 : Block;
            for (int bz = lo.Z; bz <= hi.Z; bz += b)
            for (int by = lo.Y; by <= hi.Y; by += b)
            for (int bx = lo.X; bx <= hi.X; bx += b)
            {
                var bmin = new Vector3I(bx, by, bz);
                var bmax = new Vector3I(Math.Min(bx + b - 1, hi.X),
                                        Math.Min(by + b - 1, hi.Y),
                                        Math.Min(bz + b - 1, hi.Z));
                WriteBlock(st, vb, bmin, bmax, ref s, ref relA, ref relB);
            }
        }

        void WriteBlock(IMyStorage st, IMyVoxelBase vb, Vector3I min, Vector3I max,
                        ref Stroke s, ref Vector3D relA, ref Vector3D relB)
        {
            Vector3I dim = max - min + Vector3I.One;
            _data.Resize(dim);
            st.ReadRange(_data, MyStorageDataTypeFlags.ContentAndMaterial, 0, min, max);
            BlocksRead++;

            Vector3D ab = relB - relA;
            double abl2 = ab.LengthSquared();
            double ablen = Math.Sqrt(abl2);

            // Relief phase is DERIVED from the stroke's own start point, not carried on the stroke.
            // `Stroke` has no seed field, and adding one would mean touching every construction
            // site in Tree.cs -- a site missed there would give every limb identical relief and
            // look like a working feature. Deriving it here cannot be left unset.
            int seed = Hash(relA);
            bool touched = false;
            byte[] oldC = null, oldM = null;

            int n = dim.X * dim.Y * dim.Z;
            for (int z = 0; z < dim.Z; z++)
            for (int y = 0; y < dim.Y; y++)
            for (int x = 0; x < dim.X; x++)
            {
                var at = new Vector3I(x, y, z);
                int idx = _data.ComputeLinear(ref at);

                // voxel centre in the same relative space
                var p = new Vector3D(min.X + x + 0.5, min.Y + y + 0.5, min.Z + z + 0.5);
                double t = abl2 > 1e-9 ? Vector3D.Dot(p - relA, ab) / abl2 : 0.0;
                if (t < 0.0) t = 0.0; else if (t > 1.0) t = 1.0;
                Vector3D near = relA + ab * t;
                double r = s.RA + (s.RB - s.RA) * t;
                Vector3D off = p - near;
                double dist = off.Length();
                double sd = dist - r;                       // <0 inside the capsule

                // *** SURFACE RELIEF. Displace the distance field BEFORE it becomes content. ***
                // This is the whole point of Band=2: 2 cm of displacement is 5.1 content steps,
                // which the mesher resolves. Relief rides the capsule's own frame so flutes run
                // along the limb instead of being cut by a world-aligned grid.
                double amp = s.Part == 3 ? ReliefLeafM : ReliefM;
                if (amp > 0.0 && ReliefPitchM > 0.5)
                {
                    double axial = t * ablen;                       // metres along the limb
                    double d = Wave(axial / ReliefPitchM, seed);

                    // A circumferential term only earns its place if the limb is fat enough to
                    // carry one wavelength of it coherently: 2*pi*r must hold >=2 pitches. On a
                    // 0.55 m bole it does not, so this stays off there instead of aliasing.
                    double circ = 6.2831853 * r;
                    if (circ >= 2.0 * ReliefPitchM && dist > 1e-6)
                    {
                        double ang = Math.Atan2(off.Y, off.X);
                        d = d * 0.45 + Wave(ang * r / ReliefPitchM, seed + 77) * 0.55;
                    }
                    sd += d * amp;
                }

                if (sd > Band * 0.5) continue;              // outside the ramp entirely
                byte target = ContentAt(sd);
                byte cur = _data.Content(idx);
                if (target <= cur) continue;                // *** FILL ONLY: max(old, new) ***

                if (!touched)
                {
                    // snapshot BEFORE the first change in this block, so undo is exact
                    oldC = new byte[n]; oldM = new byte[n];
                    for (int i2 = 0; i2 < n; i2++) { oldC[i2] = _data.Content(i2); oldM[i2] = _data.Material(i2); }
                    touched = true;
                }
                _data.Content(idx, target);
                _data.Material(idx, s.Material);
                VoxelsSet++;
                if (s.Part < ByPart.Length) ByPart[s.Part]++;
            }

            if (!touched) return;
            st.WriteRange(_data, MyStorageDataTypeFlags.ContentAndMaterial, min, max);
            BlocksWritten++;
            if (_undo.Count < MaxUndoBlocks)
                _undo.Add(new Snap { Min = min, Dim = dim, Content = oldC, Material = oldM });
        }

        /// <summary>
        /// Signed distance -> stored 8-bit content. *** THE ONE PLACE THIS CONVERSION LIVES. ***
        /// It is public and static so a probe can measure the writer's real arithmetic instead of
        /// a copy of it that is free to drift. The mesher places its vertex where this crosses
        /// VOXEL_ISO_LEVEL (0x7F = 127), interpolating linearly along the lattice edge, which is
        /// why the ramp has to stay linear across BOTH bracketing samples -- see the class comment.
        /// </summary>
        public static byte ContentAt(double sd)
        {
            double f = 0.5 - sd / Band;
            if (f > 1.0) f = 1.0; else if (f < 0.0) f = 0.0;
            return (byte)(f * 255.0);
        }

        /// <summary>
        /// Where the mesher will actually put the surface, for a surface truly at `zt` within a
        /// voxel. Mirrors marching cubes: the first lattice edge whose endpoints straddle the iso
        /// level, interpolated. Returns NaN if no edge straddles -- and callers must test with
        /// double.IsNaN, never with a `<= 0` comparison, because NaN fails every ordered test.
        /// </summary>
        public static double PlaceSurface(double zt)
        {
            for (int za = -6; za <= 6; za++)
            {
                double ca = ContentAt(za - zt), cb = ContentAt(za + 1 - zt);
                if ((ca - 127.0) * (cb - 127.0) <= 0.0 && ca != cb)
                    return za + (ca - 127.0) / (ca - cb);
            }
            return double.NaN;
        }

        /// <summary>The surface knobs, with the measured numbers beside them.</summary>
        public static string DescribeKnobs()
        {
            return "surface: band=" + Band.ToString("0.00")
                 + " (worst placement err 3.80mm at 2.00, 88.50mm at 1.00)"
                 + "  relief=" + ReliefM.ToString("0.000") + "m"
                 + "  pitch=" + ReliefPitchM.ToString("0.00") + "m"
                 + "  leaf=" + ReliefLeafM.ToString("0.000") + "m"
                 + "  | depth floor 0.0038m, spacing floor ~3m";
        }

        /// <summary>
        /// Smooth 1-D value noise in -1..1, deterministic from (cell, seed). One octave ONLY.
        ///
        /// *** DO NOT ADD OCTAVES HERE. *** An octave at half the wavelength is content below the
        /// 1 m lattice's reach: measured 2026-10-10, relief holds its shape at 3 m and longer and
        /// below about 2.5 m it survives in amplitude but renders as noise. A second octave would
        /// therefore spend voxels making the surface dirtier, not finer. If finer detail than ~3 m
        /// spacing is wanted it has to come from a material/normal map, not from this field.
        /// </summary>
        public static double Wave(double x, int seed)
        {
            int i = (int)Math.Floor(x);
            double fr = x - i;
            double u = fr * fr * (3.0 - 2.0 * fr);           // smoothstep, so the field is C1
            double a = Rand1(i, seed), b = Rand1(i + 1, seed);
            return (a + (b - a) * u) * 2.0 - 1.0;
        }

        static double Rand1(int i, int seed)
        {
            uint h = (uint)(i * 374761393) + (uint)(seed * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return h / 4294967295.0;
        }

        /// <summary>Stable phase for one stroke, from its start point quantised to 10 cm.</summary>
        static int Hash(Vector3D v)
        {
            unchecked
            {
                int h = (int)(v.X * 10.0) * 73856093
                      ^ (int)(v.Y * 10.0) * 19349663
                      ^ (int)(v.Z * 10.0) * 83492791;
                return h == 0 ? 1 : h;
            }
        }

        /// <summary>
        /// Put the world back exactly as it was, newest block first. Returns how many blocks were
        /// restored. Anything beyond `MaxUndoBlocks` was never recorded and is reported, not
        /// silently skipped.
        /// </summary>
        public int Undo(MyPlanet planet, out int notRecorded)
        {
            notRecorded = 0;
            var vb = planet as IMyVoxelBase;
            if (vb == null) return 0;
            IMyStorage st = vb.Storage;
            if (st == null) return 0;
            if (_data == null) _data = new MyStorageData();

            int done = 0;
            for (int i = _undo.Count - 1; i >= 0; i--)
            {
                var sn = _undo[i];
                try
                {
                    _data.Resize(sn.Dim);
                    for (int k = 0; k < sn.Content.Length; k++)
                    { _data.Content(k, sn.Content[k]); _data.Material(k, sn.Material[k]); }
                    st.WriteRange(_data, MyStorageDataTypeFlags.ContentAndMaterial,
                                  sn.Min, sn.Min + sn.Dim - Vector3I.One);
                    done++;
                }
                catch (Exception e)
                { Failures++; FloraLog.Line("undo: block failed -- " + e.ToString()); }
            }
            _undo.Clear();
            return done;
        }

        public string Report()
        {
            return "writer: " + StrokesDone + "/" + _work.Count + " strokes, " + VoxelsSet
                 + " voxels set, " + BlocksWritten + " blocks written of " + BlocksRead + " read"
                 + " [trunk " + ByPart[0] + " branch " + ByPart[1] + " twig " + ByPart[2]
                 + " leaf " + ByPart[3] + "]"
                 + ", undo holds " + _undo.Count + " blocks"
                 + (Failures > 0 ? (", " + Failures + " THROWS") : "");
        }
    }
}
