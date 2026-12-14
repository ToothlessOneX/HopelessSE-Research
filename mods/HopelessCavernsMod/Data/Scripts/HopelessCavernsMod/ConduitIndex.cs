using System;
using System.Collections.Generic;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** THE NETWORK IS THE CARVE INSTRUCTION LIST. ***
    ///
    /// `FieldCarver` marches `CaveSampler.Density` on a lattice -- 8 m, then 4 m, then 2 m -- to
    /// find which cells are open, and then carves them. That is the right thing to do when the
    /// cave is defined as a FIELD: you have to go and look for it, and the cost is proportional to
    /// VOLUME. A 192 m region at 2 m is 96^3 = 884,736 samples.
    ///
    /// A conduit network is not a field. It is a list of capsules, and we already know exactly
    /// where every one of them is. So the carve stops searching and starts executing: cost becomes
    /// proportional to PASSAGE LENGTH, which is what it should have been all along. Nothing has to
    /// be sampled to discover geometry we generated.
    ///
    /// What this class does is the only spatial work left: bucket the segments by region so
    /// `Caverns` can ask "what passes through here" once per region instead of per voxel.
    ///
    /// *** THE PRIMITIVE, AND WHY IT IS AN ELLIPSOID AND NOT A CAPSULE YET. ***
    ///
    /// `IMyVoxelMaps.GetCapsuleVoxelHand()` returns an `IMyVoxelShapeCapsule` with settable `A`,
    /// `B` and `Radius` -- a conduit segment EXACTLY -- and `CutOutShape` takes it. That is the
    /// right primitive and it is almost certainly reachable: every type involved is in an allowed
    /// namespace. But it has **not been proven in game** (that is what
    /// `HopelessVoxelWaterProbe` is for), and `MyVoxelBase.RequestVoxelOperationElipsoid` HAS
    /// been. So the ellipsoid is the working path and the capsule sits beside it behind a switch,
    /// per the standing rule.
    ///
    /// An ellipsoid with radii `(r, r, halfLen)` along the segment is a prolate spheroid: right in
    /// the middle, pinched at the ends. Splitting a segment into chunks no longer than
    /// `ChunkOverRadius * r` keeps each spheroid close to cylindrical, and consecutive chunks
    /// overlap, so the pinch never shows.
    /// </summary>
    public sealed class ConduitIndex
    {
        /// <summary>Bucket size, metres. A multiple of `Caverns.RegionM` keeps lookups aligned.</summary>
        public static float BucketM = 192f;

        /// <summary>Reused by `OpsFor` so a per-region query allocates nothing.</summary>
        List<int> _idScratch;

        /// <summary>
        /// Longest ellipsoid chunk, in radii. 4 keeps the spheroid's waist within about 6% of its
        /// middle radius, which is below the 1 m voxel and so invisible.
        /// </summary>
        public static float ChunkOverRadius = 4f;

        /// <summary>Use the capsule voxel hand instead, once the probe has proven it in game.</summary>
        public static bool UseCapsuleHand = false;

        public struct Op
        {
            public Vector3 Centre;      // planet-relative, metres
            public Vector3 Radii;       // x,y across the passage; z along it
            public Vector3 Along;       // unit, the segment direction
            public bool Phreatic;
            public int SegIndex;
        }

        private readonly Dictionary<long, List<int>> _bucket = new Dictionary<long, List<int>>();
        private Conduit _net;
        public int Buckets { get { return _bucket.Count; } }
        public int SegCount { get { return _net == null ? 0 : _net.Segs.Count; } }

        private static long Key(int x, int y, int z)
        {
            // Through uint so negative coordinates cannot collide with positive ones -- the
            // sign-extension bug this project already paid for once.
            unchecked
            {
                ulong ux = (uint)x, uy = (uint)y, uz = (uint)z;
                return (long)((ux & 0x1FFFFF) | ((uy & 0x1FFFFF) << 21) | ((uz & 0x1FFFFF) << 42));
            }
        }

        private static void CellOf(Vector3 p, out int x, out int y, out int z)
        {
            x = (int)Math.Floor(p.X / BucketM);
            y = (int)Math.Floor(p.Y / BucketM);
            z = (int)Math.Floor(p.Z / BucketM);
        }

        /// <summary>
        /// Bucket every segment into each cell its swept volume touches. A segment is entered once
        /// per cell, so a region lookup never returns a duplicate.
        /// </summary>
        public void Build(Conduit net)
        {
            _bucket.Clear();
            _net = net;
            if (net == null) return;

            for (int i = 0; i < net.Segs.Count; i++)
            {
                var s = net.Segs[i];
                float pad = Math.Max(s.RadA, s.RadB) + 2f;
                var lo = Vector3.Min(s.A, s.B) - new Vector3(pad);
                var hi = Vector3.Max(s.A, s.B) + new Vector3(pad);
                int x0, y0, z0, x1, y1, z1;
                CellOf(lo, out x0, out y0, out z0);
                CellOf(hi, out x1, out y1, out z1);

                for (int z = z0; z <= z1; z++)
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    long k = Key(x, y, z);
                    List<int> list;
                    if (!_bucket.TryGetValue(k, out list)) { list = new List<int>(4); _bucket[k] = list; }
                    list.Add(i);
                }
            }
        }

        /// <summary>Segment indices whose swept volume touches this region. Null when none do.</summary>
        /// <summary>
        /// The single bucket at a point. Kept for callers that genuinely want one bucket.
        /// *** NOT FOR A REGION. *** See `IdsFor`.
        /// </summary>
        public List<int> At(Vector3 regionMin)
        {
            int x, y, z;
            CellOf(regionMin + new Vector3(BucketM * 0.5f), out x, out y, out z);
            List<int> list;
            return _bucket.TryGetValue(Key(x, y, z), out list) ? list : null;
        }

        /// <summary>
        /// *** EVERY BUCKET A REGION OVERLAPS, NOT THE ONE UNDER ITS CENTRE. ***
        ///
        /// `OpsFor` called `At(regionMin)`, which reads the ONE bucket containing
        /// `regionMin + BucketM/2`. That is the region's own bucket only while `RegionM` equals
        /// `BucketM` (both 192) AND the two grids are aligned -- which they are today, by
        /// coincidence of two independent constants. `RegionM` is in the world config: set it to
        /// 256 and the region spans up to eight buckets while the query still reads one, so most
        /// of the passages in it are simply not carved, with nothing in the log to say so.
        ///
        /// Insertion already registers a segment in every bucket its padded extent touches, so
        /// the index itself was always right. Only the read was narrow.
        /// </summary>
        public void IdsFor(Vector3 regionMin, float regionM, List<int> into)
        {
            into.Clear();
            if (_net == null) return;
            var lo = regionMin;
            var hi = regionMin + new Vector3(regionM);
            int x0, y0, z0, x1, y1, z1;
            CellOf(lo, out x0, out y0, out z0);
            CellOf(hi, out x1, out y1, out z1);
            for (int z = z0; z <= z1; z++)
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                List<int> list;
                if (!_bucket.TryGetValue(Key(x, y, z), out list)) continue;
                for (int n = 0; n < list.Count; n++)
                {
                    int id = list[n];
                    // A segment registered in two of this region's buckets must be emitted once.
                    bool seen = false;
                    for (int m = 0; m < into.Count; m++) if (into[m] == id) { seen = true; break; }
                    if (!seen) into.Add(id);
                }
            }
        }

        /// <summary>
        /// Every conduit segment within `radiusM` of a point. For `/caverns find`, which has to
        /// report where the passages actually ARE -- and after the network replaced the old
        /// skeleton path, asking `CaveSegments.Build` returned the noise lattice's answer, which
        /// is no longer where any cave is.
        /// </summary>
        public void Near(Vector3 p, float radiusM, List<int> into)
        {
            into.Clear();
            if (_net == null) return;
            int span = (int)Math.Ceiling(radiusM / BucketM) + 1;
            int cx, cy, cz;
            CellOf(p, out cx, out cy, out cz);

            for (int dz = -span; dz <= span; dz++)
            for (int dy = -span; dy <= span; dy++)
            for (int dx = -span; dx <= span; dx++)
            {
                List<int> ids;
                if (!_bucket.TryGetValue(Key(cx + dx, cy + dy, cz + dz), out ids)) continue;
                for (int n = 0; n < ids.Count; n++)
                {
                    int i = ids[n];
                    var sg = _net.Segs[i];

                    // *** DISTANCE TO THE PASSAGE, NOT TO ITS MIDPOINT. ***
                    // This tested `(mid - p)`, the segment's CENTRE. A trunk leg is about 825 m
                    // long at GridW 512, so a passage running directly under your feet whose
                    // midpoint happens to be 600 m away was never returned. `/caverns find`
                    // calls this with RegionM*3, so "find" could report nothing while standing
                    // on a cave -- and a walkability flood built on it put reachable passage at
                    // 12.4% when an independent spatial hash said 95.5%. That disagreement is
                    // what exposed it.
                    float surfDist = PointToSegment(p, sg.A, sg.B) - 0.5f * (sg.RadA + sg.RadB);
                    if (surfDist > radiusM) continue;
                    // A segment can be bucketed into several cells, so guard against duplicates.
                    bool dup = false;
                    for (int q = 0; q < into.Count; q++) if (into[q] == i) { dup = true; break; }
                    if (!dup) into.Add(i);
                }
            }
        }

        /// <summary>Read a segment by index, for a caller that has one from `Near`.</summary>
        public Conduit.Seg Seg(int i) { return _net.Segs[i]; }

        /// <summary>
        /// The conduit nearest a point, and how far outside it the point is. This is what the
        /// PAINT and the FLORA need: the nearest passage carries its own distance from daylight,
        /// its bend attenuation and the direction back out, so a wall's illuminance and its
        /// `toExit` come from the network rather than from a noise patch.
        /// Returns false where no conduit is bucketed near the point.
        /// </summary>
        public bool NearestSeg(Vector3 p, out Conduit.Seg seg, out float distM)
        { float t; return NearestSeg(p, out seg, out distM, out t); }

        /// <summary>
        /// As above, and `t` is how far along A-&gt;B the closest point lies, 0..1.
        ///
        /// Needed because light falls off ALONG a passage: a segment's stored path is the value
        /// at its A end, and the mouth is a single segment running from above ground to tens of
        /// metres down. Without `t` the whole of it reads the path of its lip.
        /// </summary>
        public bool NearestSeg(Vector3 p, out Conduit.Seg seg, out float distM, out float t)
        {
            seg = default(Conduit.Seg); distM = float.MaxValue; t = 0f;
            if (_net == null) return false;
            int cx, cy, cz;
            CellOf(p, out cx, out cy, out cz);
            bool found = false;

            for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                List<int> ids;
                if (!_bucket.TryGetValue(Key(cx + dx, cy + dy, cz + dz), out ids)) continue;
                for (int n = 0; n < ids.Count; n++)
                {
                    var s = _net.Segs[ids[n]];
                    float tt;
                    float d = PointToSegment(p, s.A, s.B, out tt) - 0.5f * (s.RadA + s.RadB);
                    if (d < distM) { distM = d; seg = s; found = true; t = tt; }
                }
            }
            return found;
        }

        private static float PointToSegment(Vector3 p, Vector3 a, Vector3 b)
        { float t; return PointToSegment(p, a, b, out t); }

        private static float PointToSegment(Vector3 p, Vector3 a, Vector3 b, out float t)
        {
            var ab = b - a;
            float len2 = ab.LengthSquared();
            if (len2 < 1e-6f) { t = 0f; return Vector3.Distance(p, a); }
            t = Vector3.Dot(p - a, ab) / len2;
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            return Vector3.Distance(p, a + ab * t);
        }

        /// <summary>
        /// Turn the segments touching a region into carve operations, clipped to the region so a
        /// neighbouring region does not re-carve the same rock.
        /// </summary>
        public void OpsFor(Vector3 regionMin, float regionM, List<Op> into)
        {
            into.Clear();
            if (_net == null) return;
            if (_idScratch == null) _idScratch = new List<int>(64);
            IdsFor(regionMin, regionM, _idScratch);
            var ids = _idScratch;
            if (ids.Count == 0) return;

            var rMin = regionMin;
            var rMax = regionMin + new Vector3(regionM);

            // *** MOUTHS FIRST. ***
            // Owner: *"Carving happens at the fucking moth first"*. Two passes over the same
            // ids, the breaching segments in pass 0 -- so the ops that open daylight are at the
            // head of the list the carve budget drains, and the entrance exists before the
            // passage behind it does rather than after.
            for (int pass = 0; pass < 2; pass++)
            for (int n = 0; n < ids.Count; n++)
            {
                int i = ids[n];
                var s = _net.Segs[i];
                if ((pass == 0) != s.IsMouth) continue;
                float len = Vector3.Distance(s.A, s.B);
                if (len < 0.5f) continue;
                var along = (s.B - s.A) / len;

                float r = 0.5f * (s.RadA + s.RadB);
                float chunk = Math.Max(2f, ChunkOverRadius * r);
                int n0 = (int)Math.Ceiling(len / chunk);
                if (n0 < 1) n0 = 1;
                float step = len / n0;

                for (int k = 0; k < n0; k++)
                {
                    float t0 = k * step, t1 = (k + 1) * step;
                    var c = s.A + along * (0.5f * (t0 + t1));
                    float rr = s.RadA + (s.RadB - s.RadA) * ((0.5f * (t0 + t1)) / len);

                    // Only emit where this chunk actually reaches into the region.
                    float pad = rr + step * 0.5f;
                    if (c.X + pad < rMin.X || c.X - pad > rMax.X) continue;
                    if (c.Y + pad < rMin.Y || c.Y - pad > rMax.Y) continue;
                    if (c.Z + pad < rMin.Z || c.Z - pad > rMax.Z) continue;

                    var op = new Op();
                    op.Centre = c;
                    // A vadose canyon is taller than wide; a phreatic tube is round. `HoverW` is
                    // the ratio, and "up" underground is the radial direction.
                    //
                    // But BOTH cross-axes here are horizontal when the segment itself is
                    // vertical, so applying the ratio to a shaft widened it in plan instead of
                    // making it tall -- a meaningless oval. Taper the ratio out as the segment
                    // steepens: full canyon when it runs level, round when it drops.
                    float level = 1f - Math.Abs(Vector3.Dot(along, Vector3.Normalize(c)));
                    float hw = 1f + (s.HoverW - 1f) * MathHelper.Clamp(level, 0f, 1f);
                    float wide = rr;
                    float tall = rr * hw;
                    op.Radii = new Vector3(wide, tall, step * 0.5f + rr);
                    op.Along = along;
                    op.Phreatic = s.Phreatic;
                    op.SegIndex = i;
                    into.Add(op);
                }
            }
        }
    }
}
