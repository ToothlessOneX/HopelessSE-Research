using System;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** THE WALL, WHICH IS WHERE THE LOOK ACTUALLY LIVES. ***
    ///
    /// The first build of this mod carved smooth tapered capsules along the Branchwork skeleton
    /// and I presented it as a faithful port. It was not. Caverns tried precisely that and threw
    /// it away at v1.7, and said so in its own source:
    ///
    ///     "The tree used to be added here as a finished density -- a tapered capsule with a
    ///      linear wall ramp -- AFTER every term that puts character into rock had already been
    ///      applied to the worm field and could no longer reach it... on a world where the tree
    ///      was most of the cave that is what you walked through: TUBES."
    ///
    /// I had that quote in my own vault record and built the capsule version anyway, because I
    /// read Branchwork.cs, saw the skeleton map onto capsules, and stopped reading. The skeleton
    /// is the LAYOUT. This file is the LOOK.
    ///
    /// `Detail` below is CaveField.Detail, ported term for term with its real seed constants:
    ///   Strata   bedding as a 1-D profile over the radius (beds are spherical shells), with a
    ///            slow lateral modulation, sharpened so hard beds stand proud and soft ones recede.
    ///   Joints   vertical fissures on a frame stretched 7x radially, cutting JointDepth deeper.
    ///   Pockets  two octaves of ridged noise -- solution pockets and scallops.
    ///
    /// *** EVERY TERM IS DIVIDED BY THE PASSAGE RADIUS, AND THAT IS THE WHOLE RELATIONSHIP. ***
    /// A bedding plane is the same thickness in a trunk as in a crawl, so it is a shelf in one
    /// and a step in the other. That single division is why ONE set of numbers works at every
    /// passage size, and it is why the detail cannot simply be bolted onto a fixed-radius tube.
    ///
    /// HOW A SHAPE-ONLY MOD USES IT. The plugin adds `Detail` to a wall coordinate `t` measured
    /// in units of the passage radius, so the wall sits where `t + d == 1`. A capsule's wall sits
    /// at its radius. The two are the same statement:
    ///
    ///     R_effective(P) = brad * (1 - Detail(P, brad))
    ///
    /// so carving a dense chain of short capsules whose radius is modulated by this function puts
    /// the wall where the plugin puts it, to the resolution of the capsule spacing. Joints every
    /// 6 m and pockets at 1.5-3 m are inside that resolution; what is lost is AZIMUTHAL variation,
    /// because one capsule is round. The wall varies along the passage, not around it.
    /// </summary>
    public static class CaveWall
    {
        // The plugin's seed constants, copied from CaveField.cs. NoiseCache.Rent(seed ^ S...)
        // is a cache over Noise3 with that seed, so Noise3 called directly is the same field.
        const int SStrata = 0x510e527f, SStrataLat = 0x1b05688c, SJoint = 0x1f83d9ac;
        const int SPock1  = 0x5be0cd1a, SPock2     = 0x6a09e668, SRough = 0x0bb67ae8;
        const int SMouth  = 0x2f6d1c4b;

        // The quantile table that turns "what fraction of the surface should be open" into a
        // noise threshold. Copied from CaveField; the numbers are a measured inverse CDF of the
        // mouth noise, so Mouths really is a fraction of surface area and not a dial.
        // FILLED ELEMENT BY ELEMENT, NOT WITH AN ARRAY INITIALIZER.
        //
        // `static readonly float[] x = { ... }` compiles to RuntimeHelpers.InitializeArray with a
        // System.RuntimeFieldHandle operand, and the whitelist gate flags that type as denied.
        // Whether the engine really refuses it is untested -- but this is going into a clean
        // test run, and finding out would cost a world load for nothing. Element assignment
        // emits plain stelem and cannot raise the question. (String arrays are unaffected: they
        // never use InitializeArray, which is why CavePaint's BandNames keeps its initializer.)
        static readonly float[] MouthQ = new float[15];
        static readonly float[] MouthT = new float[15];

        static CaveWall()
        {
            MouthQ[0]=0f;    MouthQ[1]=0.05f; MouthQ[2]=0.1f;  MouthQ[3]=0.15f; MouthQ[4]=0.2f;
            MouthQ[5]=0.3f;  MouthQ[6]=0.4f;  MouthQ[7]=0.5f;  MouthQ[8]=0.6f;  MouthQ[9]=0.7f;
            MouthQ[10]=0.8f; MouthQ[11]=0.85f;MouthQ[12]=0.9f; MouthQ[13]=0.95f;MouthQ[14]=1f;

            MouthT[0]=1.001f;  MouthT[1]=0.612f;  MouthT[2]=0.493f;  MouthT[3]=0.405f;
            MouthT[4]=0.332f;  MouthT[5]=0.209f;  MouthT[6]=0.102f;  MouthT[7]=0f;
            MouthT[8]=-0.100f; MouthT[9]=-0.208f; MouthT[10]=-0.331f;MouthT[11]=-0.404f;
            MouthT[12]=-0.491f;MouthT[13]=-0.612f;MouthT[14]=-1.001f;
        }

        public static float MouthThreshold(float fraction)
        {
            float q = MathHelper.Clamp(fraction, 0f, 1f);
            for (int i = 1; i < MouthQ.Length; i++)
                if (q <= MouthQ[i])
                {
                    float u = (q - MouthQ[i - 1]) / (MouthQ[i] - MouthQ[i - 1]);
                    return MouthT[i - 1] + u * (MouthT[i] - MouthT[i - 1]);
                }
            return -1.001f;
        }

        /// <summary>
        /// 1 where the surface is mouth country, 0 where the crust is sealed. A very slow noise
        /// -- five tube wavelengths, about 2.2 km at Scale 440 -- so mouths come in regions
        /// rather than being sprinkled evenly, which is what karst actually looks like.
        /// </summary>
        public static float MouthCountry(CaveParams c, int seed, ref Vector3 rel)
        {
            float s = c.Scale * 5f;
            float m = CaveNoise.Noise3(seed ^ SMouth,
                            rel.X / s + 23.1f, rel.Y / s - 14.7f, rel.Z / s + 8.3f);
            float th = MouthThreshold(c.Mouths);
            return SmoothStep(th - 0.08f, th + 0.08f, m);
        }

        /// <summary>
        /// *** THE SEAL: WHY MOST TRUNKS DO NOT BREACH, AND SOME DO. ***
        ///
        /// Returns a 0..1 scale on the carved radius. This is the piece that was missing when
        /// the mod had no entrances at all, and relaxing my region gate did not fix it, because
        /// the gate was never the reason: BranchTop puts the shallowest horizon 80 m down, so
        /// there were no shallow segments to carve either way. The entrance comes from the TOP
        /// LEVEL's surface run -- TryParent returns a point at R * 1.06, deliberately above the
        /// ground, because "overshooting is free and guessing the surface height is not".
        ///
        /// Left ungated that would punch a shaft through the crust under every trunk on the
        /// planet. The plugin's answer is the seal: inside the top Seal metres the density is
        /// multiplied by max(mouthCountry, depth/Seal), so outside mouth country a rising
        /// passage PINCHES OUT before it reaches daylight, and inside it breaks through
        /// unchanged. Mouths is the fraction of surface where that is allowed.
        ///
        /// A radius scale is the right analogue of a density scale here: the plugin's wall sits
        /// where density crosses 0.5, so scaling density toward 0 closes the passage, and
        /// scaling the radius toward 0 closes this one.
        /// </summary>
        public static float SealScale(CaveParams c, int seed, ref Vector3 rel, float surfaceR)
        {
            if (c.Mouths >= 1f || c.Seal <= 0f) return 1f;
            float depth = surfaceR - rel.Length();
            if (depth >= c.Seal) return 1f;          // below the seal: nothing changes
            if (depth < 0f) return 0f;               // above ground: nothing to carve anyway
            float open = MouthCountry(c, seed, ref rel);
            return Math.Max(open, MathHelper.Clamp(depth / c.Seal, 0f, 1f));
        }



        /// <summary>The strata seed, exposed so CavePaint bands the SAME beds this shapes.</summary>
        public static int StrataSeed(int seed) { return seed ^ SStrata; }

        static float SmoothStep(float e0, float e1, float v)
        {
            float t = MathHelper.Clamp((v - e0) / (e1 - e0), 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// CaveField.Frame: a coordinate frame flattened radially by `kr`, so a noise sampled in
        /// it is stretched into shells (kr &lt; 1) or towers (kr &gt; 1).
        /// </summary>
        static void Frame(ref Vector3 rel, float r, float planetR, float kr, float scale,
                          out float x, out float y, out float z)
        {
            float m = (planetR + kr * (r - planetR)) / r / scale;
            x = rel.X * m; y = rel.Y * m; z = rel.Z * m;
        }

        /// <summary>
        /// CaveField.Detail, verbatim in structure and constants. Positive = rock intrudes,
        /// negative = rock recedes, in UNITS OF THE PASSAGE RADIUS.
        /// </summary>
        public static float Detail(CaveParams c, int seed, ref Vector3 rel, float r,
                                   float planetR, float radiusM)
        {
            if (radiusM < 0.05f) radiusM = 0.05f;
            float d = 0f;

            if (c.Strata > 0f)
            {
                float sN  = CaveNoise.Noise3(seed ^ SStrata, r / c.StrataPeriod, 0.37f, 0.11f);
                float lat = CaveNoise.Noise3(seed ^ SStrataLat,
                                rel.X / 40f + 2.1f, rel.Y / 40f - 6.3f, rel.Z / 40f + 9.7f);
                float hard = SmoothStep(-0.15f, 0.15f, sN + 0.35f * lat);
                d += c.Strata * (hard - 0.5f) / radiusM;
            }

            if (c.Joints > 0f)
            {
                float jx, jy, jz;
                Frame(ref rel, r, planetR, 0.15f, 6f, out jx, out jy, out jz);
                float ridge = 1f - Math.Abs(CaveNoise.Noise3(seed ^ SJoint, jx + 3.3f, jy - 1.7f, jz + 8.9f));
                float cut = SmoothStep(0.78f, 0.95f, ridge) * c.Joints;
                d -= c.JointDepth * cut / radiusM;
            }

            if (c.Pockets > 0f)
            {
                float p1 = 1f - Math.Abs(CaveNoise.Noise3(seed ^ SPock1,
                                rel.X / 3f + 7.7f, rel.Y / 3f + 1.2f, rel.Z / 3f - 4.4f));
                float p2 = 1f - Math.Abs(CaveNoise.Noise3(seed ^ SPock2,
                                rel.X / 1.5f - 2.2f, rel.Y / 1.5f + 5.5f, rel.Z / 1.5f + 3.1f));
                float pk = 0.7f * p1 * p1 + 0.3f * p2 * p2 - 0.35f;
                d -= c.Pockets * pk / radiusM;
            }

            return d;
        }

        /// <summary>
        /// The pocket field on its own, 0..1, so the scallop placer can ask the plugin's own
        /// noise where a solution pocket is instead of inventing a pattern. Same two octaves and
        /// same constants as the Pockets branch of Detail; NOT divided by a radius here, because
        /// a scallop's size is set from the passage it sits in rather than from a wall shift.
        /// </summary>
        public static float PocketStrength(CaveParams c, int seed, ref Vector3 rel)
        {
            if (c.Pockets <= 0f) return 0f;
            float p1 = 1f - Math.Abs(CaveNoise.Noise3(seed ^ SPock1,
                            rel.X / 3f + 7.7f, rel.Y / 3f + 1.2f, rel.Z / 3f - 4.4f));
            float p2 = 1f - Math.Abs(CaveNoise.Noise3(seed ^ SPock2,
                            rel.X / 1.5f - 2.2f, rel.Y / 1.5f + 5.5f, rel.Z / 1.5f + 3.1f));
            float pk = 0.7f * p1 * p1 + 0.3f * p2 * p2 - 0.35f;
            return MathHelper.Clamp(pk, 0f, 1f);
        }

        /// <summary>Slow roughness on the wall coordinate, the plugin's `rough` term.</summary>
        public static float Rough(CaveParams c, int seed, ref Vector3 rel)
        {
            if (c.Rough <= 0f) return 0f;
            float s = c.Scale > 1f ? c.Scale / 6f : 60f;
            return c.Rough * 0.35f * CaveNoise.Noise3(seed ^ SRough,
                        rel.X / s + 1.7f, rel.Y / s - 3.1f, rel.Z / s + 6.2f);
        }

        /// <summary>
        /// *** THE CROSS-SECTION, WHICH IS WHERE "A CAPSULE IS ROUND" STOPPED BEING TRUE. ***
        ///
        /// I told the owner that azimuthal variation was out of reach for a mod -- that the wall
        /// could vary ALONG a passage but not AROUND it -- because CutOutShape only takes the
        /// engine's own round hands. He pointed at the drill, and the drill does not use a sphere.
        ///
        /// `MyVoxelBase.RequestVoxelOperationElipsoid(Vector3 radius, MatrixD transform, byte
        /// material, OperationType)` takes THREE INDEPENDENT RADII and an arbitrary orientation,
        /// as raw primitives, with no MyShape anywhere -- so it is callable from a mod, and what
        /// it carves is a triaxial ellipsoid, not a ball. That single API is the difference
        /// between a tube and a passage.
        ///
        /// So the wall is sampled on FOUR sides of the axis and the result is two things:
        ///   * a squashed cross-section -- rA across e1, rB across e2, so a passage can be a
        ///     wide low bedding crawl or a tall narrow joint fissure rather than a pipe;
        ///   * a lateral OFFSET -- when one side recedes and the other does not, the whole
        ///     section shifts that way, which is a one-sided scallop and the thing a round
        ///     shape can never make.
        ///
        /// Four samples, not sixteen: this runs per station per link per region, and four
        /// already distinguishes the two axes and both signs on each.
        /// </summary>
        public static void CrossSection(CaveParams c, int seed, ref Vector3 centre,
                                        ref Vector3 e1, ref Vector3 e2,
                                        float planetR, float brad,
                                        out float rA, out float rB, out Vector3 offset)
        {
            // *** THE WALL IS WHERE ROCK FIRST CLOSES, NOT THE AVERAGE OF TWO PROBES. ***
            //
            // The previous two attempts sampled once on each side and averaged. Both measured an
            // aspect ratio of about 1.05 -- round sections, the ellipsoid wasted. The reason is
            // that bedding has a 7 m period and a passage radius is 5-27 m, so the two probes sit
            // many beds apart, each lands on an arbitrary bed, and their mean converges to the
            // same local average in EVERY direction. Averaging is what destroyed the anisotropy,
            // not the frame.
            //
            // The plugin never averages. It asks, per voxel, whether that voxel is open -- so the
            // wall it produces is the FIRST radius at which rock closes, and a soft bed lets the
            // wall run out sideways while a hard bed stops it short above. That is precisely what
            // makes a bedding passage wide and low and a joint passage tall and narrow.
            //
            // So this marches outward along each of the four directions and stops at that first
            // closure, which is a direct reading of the plugin's own condition
            //     open  <=>  dist/brad + Detail <= 1
            // rather than a statistic over it.
            float wp1 = March(c, seed, ref centre, ref e1,  1f, planetR, brad);
            float wm1 = March(c, seed, ref centre, ref e1, -1f, planetR, brad);
            float wp2 = March(c, seed, ref centre, ref e2,  1f, planetR, brad);
            float wm2 = March(c, seed, ref centre, ref e2, -1f, planetR, brad);

            rA = (wp1 + wm1) * 0.5f;
            rB = (wp2 + wm2) * 0.5f;
            float lo = brad * 0.3f;
            if (rA < lo) rA = lo;
            if (rB < lo) rB = lo;

            // Rock closing nearer on one side than the other shifts the whole section that way.
            // This is the one-sided scallop a round shape cannot make.
            offset = e1 * ((wp1 - wm1) * 0.5f) + e2 * ((wp2 - wm2) * 0.5f);
        }

        /// <summary>
        /// Distance from the axis to the wall along `dir * sign`.
        ///
        /// Twelve steps over 0.3..1.6 of the passage radius. Twelve because joints are 6 m apart
        /// and pockets 1.5-3 m, so on a 4 m crawl the step is about 0.4 m and on a 27 m trunk
        /// about 2.9 m -- fine enough to catch a joint at either size, which is the point of
        /// every term being divided by the radius in the first place.
        /// </summary>
        static float March(CaveParams c, int seed, ref Vector3 centre, ref Vector3 dir, float sign,
                           float planetR, float brad)
        {
            const int Steps = 12;
            float t0 = brad * 0.3f, t1 = brad * 1.6f;
            float step = (t1 - t0) / Steps;
            float last = t0;
            for (int i = 0; i <= Steps; i++)
            {
                float t = t0 + step * i;
                Vector3 p = centre + dir * (sign * t);
                float d = Shift(c, seed, ref p, planetR, brad);
                if (t / brad + d >= 1f) return t;     // rock closed here
                last = t;
            }
            return last;                              // still open at 1.6x: take the cap
        }

        /// <summary>The bounded wall shift at a point, shared by RadiusAt and CrossSection.</summary>
        static float Shift(CaveParams c, int seed, ref Vector3 rel, float planetR, float brad)
        {
            float r = rel.Length();
            if (r < 1f) return 0f;
            float s = Rough(c, seed, ref rel) + Detail(c, seed, ref rel, r, planetR, brad);
            return MathHelper.Clamp(s, -c.MaxWallShift, c.MaxWallShift);
        }

        /// <summary>
        /// The carved radius at a point: the passage radius moved by the definition terms.
        ///
        /// CLAMPED, and the clamp is not cosmetic. `Detail` divides by the radius, so on the
        /// finest passages a 2 m joint cut is half the radius and two terms agreeing would invert
        /// the capsule. The plugin bounds this with `maxShift` for the tree specifically -- its
        /// note says "ONLY THE TREE ASKS FOR A LIMIT" -- which is exactly the case here, because
        /// everything this mod carves IS the tree.
        /// </summary>
        public static float RadiusAt(CaveParams c, int seed, ref Vector3 rel, float planetR, float brad)
        {
            float r = rel.Length();
            if (r < 1f) return brad;
            float shift = Rough(c, seed, ref rel) + Detail(c, seed, ref rel, r, planetR, brad);
            shift = MathHelper.Clamp(shift, -c.MaxWallShift, c.MaxWallShift);
            float rad = brad * (1f - shift);
            if (rad < brad * 0.35f) rad = brad * 0.35f;
            return rad;
        }
    }
}
