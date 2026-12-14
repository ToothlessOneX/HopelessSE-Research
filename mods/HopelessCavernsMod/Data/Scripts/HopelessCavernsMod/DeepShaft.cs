using System;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// A HOLE ALL THE WAY THROUGH THE PLANET, GUARANTEED BY GEOMETRY.
    ///
    /// WHY THIS CANNOT BE NOISE, WHICH IS THE WHOLE REASON THE CLASS EXISTS.
    ///
    /// Every other passage in this plugin is a threshold on a noise field. Over 122 km
    /// the probability that such a field never once pinches shut is indistinguishable
    /// from zero, and the failure mode is the worst kind: invisible until a player is
    /// sixty kilometres in, past the point of no return, with no way to tell a dead end
    /// from a narrow squeeze. A traverse that USUALLY connects is worse than no traverse.
    ///
    /// So connectivity is not sampled, hoped for or measured -- it is a property of the
    /// shape. The centreline is a straight chord through the storage centre. Every point
    /// on it is by construction at distance zero from the axis, and distance zero is
    /// inside the bore, so every point on it is open. There is no seed, no parameter and
    /// no position at which that can fail, and test/Through.cs asserts it end to end
    /// rather than trusting this paragraph.
    ///
    /// The same argument is what lets the walls be noisy: the guarantee lives in the
    /// centreline, not in the surface. Decoration outside the bore cannot close a bore
    /// it never touches.
    ///
    /// EXEMPT FROM THE DEPTH CULL, DELIBERATELY. Carve stops at DepthMetres because
    /// ordinary caves hug the surface. This is the one thing that is supposed to ignore
    /// that, so Carve asks Near() before culling -- a dot product and a length, no noise,
    /// no allocation -- and a block nowhere near the axis costs one extra distance test.
    ///
    /// EXEMPT FROM THE SEAL AND THE TAPER TOO. Both of those close a passage that
    /// approaches a boundary: the seal keeps noise worms from tearing the crust, the
    /// taper buries the cull shell. Applying either to the traverse would seal the very
    /// mouths the feature is about. The shaft is added AFTER both, and takes the max.
    /// That is not a loophole in the tear rule -- a ragged hole where a worm grazed the
    /// surface and a deliberate circular shaft are different things, and only the first
    /// one is what the seal was built to prevent.
    /// </summary>
    /// NAMED DeepShaft AND NOT Traverse, for one boring and sufficient reason:
    /// HarmonyLib already exports a public `Traverse` class, and Plugin.cs has
    /// `using HarmonyLib`. `Traverse.Near(...)` there bound to Harmony's and failed to
    /// compile -- which was the lucky outcome. A collision that resolves to the wrong
    /// type and still compiles is the one that costs a day.
    public static class DeepShaft
    {
        /// <summary>A fresh salt in the sampler's family, so the axis is independent of
        /// every other feature's noise on the same seed.</summary>
        public const int SAxis = 0x6d5a4b3c;

        /// <summary>
        /// The unit direction of shaft i, from the seed alone.
        ///
        /// UNIFORM ON THE SPHERE, not uniform in two angles. Picking latitude and
        /// longitude uniformly crowds the poles, so on a planet with two or three
        /// shafts they would visibly favour the axis of a coordinate system the player
        /// cannot see. z is uniform on [-1,1] and the angle uniform on the circle,
        /// which is the standard correction and costs one sqrt.
        /// </summary>
        public static Vector3 Axis(int seed, int i)
        {
            float z = CaveNoise.Hash(seed ^ SAxis, i, 0, 0);                  // already [-1,1]
            float t = CaveNoise.Hash(seed ^ SAxis, 0, i, 0) * (float)Math.PI; // [-pi,pi]
            float s = 1f - z * z;
            s = s > 0f ? (float)Math.Sqrt(s) : 0f;
            var v = new Vector3(s * (float)Math.Cos(t), s * (float)Math.Sin(t), z);
            float len = v.Length();
            if (len < 1e-6f) return Vector3.UnitY;      // a hash can land on a pole; do not divide by it
            return v / len;
        }

        public static bool On(CaveParams c)
        {
            return c != null && c.Traverses > 0 && c.TraverseBore > 0f;
        }

        /// <summary>Distance from a point to the nearest shaft axis, in metres.
        /// rel is the position relative to the storage centre.</summary>
        // THE AXES, COMPUTED ONCE PER THREAD INSTEAD OF ONCE PER QUESTION.
        //
        // Axis() is two hashes, a cos, a sin and a sqrt. That is nothing -- until you
        // notice DistanceToAxis calls it per shaft per call, Density calls DistanceToAxis
        // once and Clearance calls it again, and the carve asks Density 35,937 times per
        // block. It measured at 429 ns per voxel for a voxel whose answer is the constant
        // 1, which is most of why the mesher could not keep up with a ship.
        //
        // The axis depends on the seed and the index and nothing else, so it is the same
        // value every time and memoising it changes no rock. Per thread, because the
        // carve runs on voxel workers and a shared cache would need a lock to protect
        // something cheaper than the lock.
        static Vector3[] _axes;
        static int _axesSeed;
        static int _axesCount;

        static Vector3[] Axes(int seed, int n)
        {
            Vector3[] a = _axes;
            if (a != null && _axesSeed == seed && _axesCount == n) return a;
            a = new Vector3[n];
            for (int i = 0; i < n; i++) a[i] = Axis(seed, i);
            _axes = a; _axesSeed = seed; _axesCount = n;
            return a;
        }

        /// <summary>
        /// The SQUARED distance to the nearest axis, which is what every caller actually
        /// needs. Every test here is "is this closer than X", and comparing squares
        /// answers that without the sqrt -- one square root per voxel, on a method the
        /// carve calls 35,937 times per block, in every world whether it has a shaft or
        /// not. Only the wall ramp needs a real distance, and that is a thin shell.
        /// </summary>
        public static float DistanceToAxisSq(CaveParams c, ref Vector3 rel, int seed)
        {
            float best = float.MaxValue;
            int n = c.Traverses;
            Vector3[] axes = Axes(seed, n);
            for (int i = 0; i < n; i++)
            {
                Vector3 u = axes[i];
                float along = rel.X * u.X + rel.Y * u.Y + rel.Z * u.Z;
                float px = rel.X - u.X * along, py = rel.Y - u.Y * along, pz = rel.Z - u.Z * along;
                float d2 = px * px + py * py + pz * pz;
                if (d2 < best) best = d2;
            }
            return best;
        }

        public static float DistanceToAxis(CaveParams c, ref Vector3 rel, int seed)
        {
            float d2 = DistanceToAxisSq(c, ref rel, seed);
            return d2 == float.MaxValue ? float.MaxValue : (float)Math.Sqrt(d2);
        }

        /// <summary>
        /// Openness from the shaft alone: 1 inside the bore, ramping to 0 across the
        /// wall, 0 beyond. Same convention as CaveSampler -- 0 rock, 1 open, the mesher's
        /// wall at 0.5 -- so callers can simply take the max.
        /// </summary>
        public static float Density(CaveParams c, ref Vector3 rel, int seed)
        {
            if (!On(c)) return 0f;
            // SQUARED FIRST, AND THE TWO COMMON ANSWERS COME OUT OF IT. Almost every
            // voxel in a world is either well inside the bore or well outside the wall;
            // only the ramp between them needs a real distance, and that is a shell a
            // few metres thick around one cylinder.
            float d2 = DistanceToAxisSq(c, ref rel, seed);
            float bore = c.TraverseBore;
            if (d2 <= bore * bore) return 1f;
            float wall = c.TraverseWall;
            if (wall <= 0f) return 0f;
            float outer = bore + wall;
            if (d2 >= outer * outer) return 0f;
            float d = (float)Math.Sqrt(d2);
            return 1f - (d - bore) / wall;
        }

        /// <summary>
        /// Could a shaft reach within `margin` of this point? The cull test, and the
        /// reason it is separate from Density: Carve asks this for every voxel it was
        /// about to skip, so it must not evaluate noise, allocate, or branch on anything
        /// the caller has not already computed.
        /// </summary>
        public static bool Near(CaveParams c, ref Vector3 rel, int seed, float margin)
        {
            if (!On(c)) return false;
            float reach = c.TraverseBore + c.TraverseWall + margin;
            return DistanceToAxisSq(c, ref rel, seed) < reach * reach;
        }

        /// <summary>
        /// THE SLEEVE OF ORDINARY CAVE AROUND THE SHAFT, AND WHY IT IS NOT OPTIONAL.
        ///
        /// A guaranteed bore through 122 km of rock is a guaranteed bore through 122 km
        /// of rock: a smooth pipe, twenty minutes each way, with nothing to see. The
        /// guarantee was the hard part and it is worth nothing on its own -- what makes
        /// the journey a journey is that things open off it.
        ///
        /// All the machinery for that already exists and is already deep-capable: the
        /// tubes, chambers, avens, strata and pockets are functions of position with no
        /// depth term, and the bench says a block at 40 km costs what a block at 30 m
        /// costs. The ONLY reason there is nothing down there is the DepthMetres cull.
        ///
        /// So inside the halo the cull does not apply and the full field generates, at
        /// every depth, exactly as it does at the surface. The taper is lifted here too:
        /// it exists to bury the cull shell, and inside the halo there is no shell to
        /// bury. The shaft stops being a pipe and becomes a thoroughfare with side
        /// passages -- and because the halo is a cylinder, the cost is bounded by where a
        /// player actually is, which on this journey is precisely inside it.
        /// </summary>
        public static bool InHalo(CaveParams c, ref Vector3 rel, int seed)
        {
            if (!On(c) || c.TraverseHalo <= 0f) return false;
            return DistanceToAxisSq(c, ref rel, seed) < c.TraverseHalo * c.TraverseHalo;
        }

        /// <summary>
        /// THE BLOCK-LEVEL TEST, AND THE REASON IT HAS TO EXIST SEPARATELY.
        ///
        /// The per-voxel exemption in Carve was not enough, and the way that failed is
        /// worth keeping: the postfix rejects a whole 33^3 block before Carve is ever
        /// called, with
        ///
        ///     bool inBand = depth + halfDiag > 0f && depth - halfDiag &lt; DepthMetres;
        ///     if (!inBand) return;
        ///
        /// so below the band the exemption was unreachable code. Every offline test
        /// passed -- they all call the FIELD, and the field was right -- and the shaft
        /// still stopped dead at the band floor in game, because nothing ever asked the
        /// field about that rock. A screenshot found it in one look.
        ///
        /// halfDiag is half the block's diagonal, so this is "could any voxel in this
        /// block be within reach of an axis": the conservative test, which may admit a
        /// block that turns out to hold nothing. That is the right direction to be wrong
        /// in. Admitting a block costs one wasted carve; rejecting one puts a plug in the
        /// middle of a 122 km hole.
        /// </summary>
        /// <summary>
        /// How much open air is between this point and the nearest rock, when the point
        /// is inside the bore. Negative outside it.
        ///
        /// The mesher's wall sits at density 0.5 and the wall term ramps 1 to 0 across
        /// TraverseWall, so the open radius is Bore + Wall/2. Inside the bore everything
        /// is air by construction -- the shaft takes the max, so no sleeve cave and no
        /// noise can put rock there -- and the tube is continuous along the axis, so the
        /// nearest solid thing is always the bore wall. That makes the clearance exact
        /// rather than a guess, which is what lets the decoration passes trust it.
        /// </summary>
        public static float Clearance(CaveParams c, ref Vector3 rel, int seed)
        {
            if (!On(c)) return -1f;
            return (c.TraverseBore + c.TraverseWall * 0.5f) - DistanceToAxis(c, ref rel, seed);
        }

        public static bool BlockReaches(CaveParams c, ref Vector3 rel, int seed, float halfDiag)
        {
            if (!On(c)) return false;
            float reach = c.TraverseHalo;
            float bore = c.TraverseBore + c.TraverseWall;
            if (bore > reach) reach = bore;
            reach += halfDiag;
            return DistanceToAxisSq(c, ref rel, seed) <= reach * reach;
        }
    }
}
