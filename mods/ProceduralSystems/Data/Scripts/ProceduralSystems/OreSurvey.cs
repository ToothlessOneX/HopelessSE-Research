using System;
using System.Collections.Generic;
using Sandbox.Definitions;
using VRage.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// WHAT IS ACTUALLY IN THE GROUND HERE.
    ///
    /// /procsys ores tells you what an ARCHETYPE declares. That was the whole
    /// answer until OreVariants shipped, and OreVariants is what made it stop
    /// being one: a subscriber asked for randomised ore so that there would be
    /// "a reason to explore and survey the different planets", and randomising
    /// the mapping takes the old certainty away without giving anything back.
    /// Knowing Glacial usually has uranium is no longer knowing THIS Glacial
    /// has it.
    ///
    /// This is the half that was missing. It reads the real voxels under your
    /// feet and reports what is there -- but only where you have actually been,
    /// so it is a surveying tool and not a map that hands the planet over.
    ///
    /// ONE BATCHED READ, NOT A LOOP OF POINT QUERIES
    ///
    /// MyPlanet.GetMaterialAt looks like the obvious call and is a trap: its IL
    /// does a 1x1x1 ReadRange per call, so a survey of a few hundred thousand
    /// points pays all of that setup a few hundred thousand times. IMyStorage
    /// has a batched ReadRange that fills a whole block in one go, and it takes
    /// an lodIndex -- at lod 2 one sample covers 4 m, which turns a survey that
    /// would be millions of voxels into tens of thousands. Ore veins are far
    /// bigger than 4 m, so nothing that matters is missed.
    ///
    /// This reads. It never writes to voxels, and it never generates terrain.
    /// </summary>
    public static class OreSurvey
    {
        /// <summary>Half-width of the surveyed box, metres. 192 m across.</summary>
        public const double DefaultHalfWidth = 96.0;

        /// <summary>How far below the local surface to look.</summary>
        public const double DefaultDepth = 96.0;

        /// <summary>4 m per sample. Veins are much larger than this.</summary>
        public const int DefaultLod = 2;

        /// <summary>
        /// Hard ceiling on samples in one survey. The lod is raised until the
        /// box fits rather than reading a block whose size nobody chose.
        /// </summary>
        public const int MaxSamples = 300000;

        /// <summary>Content at or above this is rock; below it is air.</summary>
        public const byte Solid = 127;

        public struct Find
        {
            public string Ore;
            public int Samples;
            public double Shallowest;   // metres below the local surface
            public double Deepest;
        }

        public class Result
        {
            public List<Find> Finds = new List<Find>();
            public int Sampled;
            public int Lod;
            public double HalfWidth;
            public double Depth;
            public string Why = "";
            public bool Ok { get { return string.IsNullOrEmpty(Why); } }
        }

        /// <summary>Material index to the ore it yields, or null/empty for plain rock.</summary>
        public static Func<byte, string> OreOf = DefaultOreOf;

        public static string DefaultOreOf(byte material)
        {
            try
            {
                var def = MyDefinitionManager.Static.GetVoxelMaterialDefinition(material);
                return def == null ? null : def.MinedOre;
            }
            catch { return null; }
        }

        /// <summary>
        /// Survey the ground around <paramref name="centre"/>.
        ///
        /// surfaceRadius is the local surface distance from the planet centre,
        /// so depths come back as metres below the ground rather than as radii.
        /// </summary>
        public static Result Survey(IMyVoxelBase voxels, Vector3D planetCentre, Vector3D centre,
                                    double surfaceRadius, double halfWidth, double depth, int lod)
        {
            var r = new Result { HalfWidth = halfWidth, Depth = depth, Lod = lod };

            if (voxels == null) { r.Why = "no voxel map"; return r; }
            IMyStorage storage = null;
            try { storage = voxels.Storage; } catch { }
            if (storage == null) { r.Why = "no storage"; return r; }
            if (halfWidth <= 0 || depth <= 0) { r.Why = "nothing to survey"; return r; }

            Vector3D up = centre - planetCentre;
            if (up.LengthSquared() < 1.0) { r.Why = "at the planet centre"; return r; }
            up = Vector3D.Normalize(up);
            Vector3D east = Vector3D.Normalize(SpawnSteer.Perpendicular(up));
            Vector3D north = Vector3D.Normalize(Vector3D.Cross(up, east));

            // The oriented survey box, as an axis-aligned world box: the storage
            // is axis-aligned, so the read has to be too, and the corners are
            // what makes the conversion honest rather than a guess at padding.
            Vector3D corner;
            Vector3I storageSize;
            try { corner = voxels.PositionLeftBottomCorner; storageSize = storage.Size; }
            catch { r.Why = "storage unreadable"; return r; }

            Vector3D lo = Vector3D.PositiveInfinity, hi = Vector3D.NegativeInfinity;
            for (int i = 0; i < 8; i++)
            {
                double u = ((i & 1) == 0 ? -1 : 1) * halfWidth;
                double v = ((i & 2) == 0 ? -1 : 1) * halfWidth;
                double t = ((i & 4) == 0 ? -depth : 8.0);     // 8 m of headroom above ground
                Vector3D p = centre + east * u + north * v + up * t;
                lo = Vector3D.Min(lo, p);
                hi = Vector3D.Max(hi, p);
            }

            // Raise the lod until the block fits the budget. Better a coarser
            // survey than a read whose size nobody chose.
            if (lod < 0) lod = 0;
            Vector3I min = Vector3I.Zero, max = Vector3I.Zero;
            long count = 0;
            for (; lod <= 8; lod++)
            {
                min = ToLod(lo - corner, lod);
                max = ToLod(hi - corner, lod);
                Vector3I limit = new Vector3I(Math.Max(0, (storageSize.X >> lod) - 1),
                                              Math.Max(0, (storageSize.Y >> lod) - 1),
                                              Math.Max(0, (storageSize.Z >> lod) - 1));
                min = Vector3I.Clamp(min, Vector3I.Zero, limit);
                max = Vector3I.Clamp(max, Vector3I.Zero, limit);
                if (max.X < min.X || max.Y < min.Y || max.Z < min.Z) { r.Why = "outside this planet's storage"; return r; }

                count = (long)(max.X - min.X + 1) * (max.Y - min.Y + 1) * (max.Z - min.Z + 1);
                if (count <= MaxSamples) break;
            }
            if (count > MaxSamples) { r.Why = "survey too large"; return r; }
            r.Lod = lod;

            var data = new MyStorageData();
            data.Resize(min, max);
            try { storage.ReadRange(data, MyStorageDataTypeFlags.ContentAndMaterial, lod, min, max); }
            catch (Exception ex) { Log.Error("ore survey: ReadRange threw", ex); r.Why = "the ground could not be read"; return r; }

            double voxelSize = 1 << lod;
            double half = voxelSize * 0.5;

            var tally = new Dictionary<string, Find>(StringComparer.OrdinalIgnoreCase);
            Vector3I p3;
            for (p3.Z = min.Z; p3.Z <= max.Z; p3.Z++)
            for (p3.Y = min.Y; p3.Y <= max.Y; p3.Y++)
            for (p3.X = min.X; p3.X <= max.X; p3.X++)
            {
                Vector3I local = p3 - min;
                int idx = data.ComputeLinear(ref local);
                if (data.Content(idx) < Solid) continue;          // air, or the iso ramp

                r.Sampled++;

                string ore = null;
                var of = OreOf;
                if (of != null) { try { ore = of(data.Material(idx)); } catch { ore = null; } }
                if (string.IsNullOrEmpty(ore)) continue;          // plain rock yields nothing

                // Where this sample actually is, so the depth is real.
                Vector3D w = corner + new Vector3D(p3.X * voxelSize + half,
                                                   p3.Y * voxelSize + half,
                                                   p3.Z * voxelSize + half);
                double below = surfaceRadius - Vector3D.Distance(w, planetCentre);

                Find f;
                if (tally.TryGetValue(ore, out f))
                {
                    f.Samples++;
                    if (below < f.Shallowest) f.Shallowest = below;
                    if (below > f.Deepest) f.Deepest = below;
                }
                else
                {
                    f = new Find { Ore = ore, Samples = 1, Shallowest = below, Deepest = below };
                }
                tally[ore] = f;
            }

            foreach (var kv in tally) r.Finds.Add(kv.Value);
            r.Finds.Sort((a, b) => b.Samples.CompareTo(a.Samples));
            return r;
        }

        static Vector3I ToLod(Vector3D offsetFromCorner, int lod)
        {
            return new Vector3I((int)Math.Floor(offsetFromCorner.X) >> lod,
                                (int)Math.Floor(offsetFromCorner.Y) >> lod,
                                (int)Math.Floor(offsetFromCorner.Z) >> lod);
        }

        /// <summary>
        /// The player-facing lines. Says what was searched as well as what was
        /// found, because "nothing here" only means something if you know how
        /// far the survey reached.
        /// </summary>
        public static List<string> Describe(Result r)
        {
            var outp = new List<string>();
            if (r == null) { outp.Add("no survey"); return outp; }
            if (!r.Ok) { outp.Add("Survey failed: " + r.Why); return outp; }

            double across = r.HalfWidth * 2.0;
            outp.Add("Surveyed " + across.ToString("0") + " m across and " + r.Depth.ToString("0") +
                     " m down, at " + (1 << r.Lod) + " m resolution: " + r.Sampled.ToString("N0") + " samples of rock.");

            if (r.Finds.Count == 0)
            {
                outp.Add("No ore in this patch. That is a fact about HERE, not about the planet -- " +
                         "move a few hundred metres and survey again.");
                return outp;
            }

            for (int i = 0; i < r.Finds.Count; i++)
            {
                Find f = r.Finds[i];
                double vol = f.Samples * Math.Pow(1 << r.Lod, 3.0);
                outp.Add("  " + f.Ore + ": about " + vol.ToString("N0") + " m3, from " +
                         Math.Max(0.0, f.Shallowest).ToString("0") + " m to " +
                         Math.Max(0.0, f.Deepest).ToString("0") + " m down");
            }
            return outp;
        }
    }
}
