using System;
using System.Collections.Generic;
using VRageMath;

namespace HopelessFlora
{
    /// <summary>
    /// *** THE PRIMITIVE: A TAPERED CAPSULE, NOT AN ELLIPSOID. ***
    ///
    /// Hopeless Caverns builds its flora from `RequestVoxelOperationElipsoid` fills, one ellipsoid
    /// per lump, which is why a trunk made that way reads as a stack of balls. A plant is made of
    /// TAPERED TUBES. A stroke is the whole vocabulary; `VoxelWriter` rasterises it at 1 m.
    /// </summary>
    public struct Stroke
    {
        public Vector3D A, B;
        public float RA, RB;
        public byte Material;
        public byte Part;          // 0 trunk, 1 branch, 2 twig, 3 leaf
    }

    public static class Part
    {
        public const byte Trunk = 0, Branch = 1, Twig = 2, Leaf = 3;
        public static string Name(byte p)
        { return p == Trunk ? "trunk" : p == Branch ? "branch" : p == Twig ? "twig" : "leaf"; }
    }

    /// <summary>
    /// *** AN OAK, AND WHY IT IS NOT A CONE OF BRANCHES. ***
    ///
    /// Owner, 2026-10-10, with a photograph of a mature open-grown oak: *"an oak tree should be
    /// simple enough"*. The silhouette is. The CHARACTER is not, and the first version of this
    /// file had none of it -- it put branches in regular WHORLS, which is a conifer trait, gave
    /// each one two strokes and no subdivision, and hung blobs on the tips.
    ///
    /// What actually makes an oak read as an oak, from the reference and from the measurements:
    ///
    ///   * DECURRENT, NOT EXCURRENT. The bole does not taper to a point; it DIVIDES into several
    ///     heavy leaders that carry on up through the crown. A single tapering spike is a fir.
    ///   * HEAVY, NEARLY HORIZONTAL LOWER LIMBS, standing off the trunk at a wide angle and
    ///     sweeping up only near their ends. The angle narrows with height, so the crown closes.
    ///   * IRREGULAR ALTERNATE BRANCHING on a spiral, never rings. Whorls are what gave the first
    ///     version its Christmas-tree look.
    ///   * ZIG-ZAG. An oak limb changes direction AT each node instead of sweeping in an arc.
    ///     That is the gnarl, and it is the cheapest character in the whole model.
    ///   * A CLEAR BOLE for the lower third or so, then everything at once.
    ///   * FOLIAGE IN SEPARATE CLUMPS over the outer crown, with sky and branch visible between
    ///     them -- not a shell wrapped round the outside.
    ///   * A ROOT FLARE. The base is not a cylinder meeting the ground at a right angle.
    ///
    /// MEASURED, NOT CHOSEN (dimensions.com, Quercus): overall height **18.29-27.43 m**, crown
    /// spread **12.19-24.38 m**. An open-grown specimen like the reference sits at the broad end,
    /// so the default targets ~22 m tall and a spread near 0.9 of that. `TreeStats` in the offline
    /// harness measures what actually comes out, because a crown that ends up 4 m wide would
    /// otherwise only be discovered in game.
    ///
    /// *** RADII FOLLOW LEONARDO'S RULE, NOT A TASTE FACTOR. ***
    /// The pipe model: a parent's cross-sectional area equals the sum of its children's, so
    /// `r_parent^k = sum(r_child^k)`. Leonardo wrote k = 2; measured trees sit nearer 2.0-2.5, so
    /// it is a knob with a real default rather than a number I liked. This is what keeps a branch
    /// from being implausibly thin or fat for what it carries, at every order, for free.
    /// </summary>
    public static class TreeBuilder
    {
        // ---- size ------------------------------------------------------------------------
        /// <summary>
        /// CONSTRUCTION height, not finished height: the crown keeps rising above the leader, so
        /// the tree measures taller than this. Measured offline, the finished tree comes out
        /// about 1.4x this value, and 16 lands inside the real 18.29-27.43 m range.
        /// </summary>
        public static float HeightM        = 16f;
        public static float TrunkRadiusM   = 0.55f;   // ~1.1 m through the bole
        public static float FlareM         = 0.75f;   // root flare radius at the ground
        public static float ClearBole      = 0.36f;   // fraction of height with no major limb

        // ---- architecture ----------------------------------------------------------------
        /// <summary>Pipe-model exponent. 2 is Leonardo's; measured trees run 2.0-2.5.</summary>
        public static float PipeExponent   = 2.2f;
        /// <summary>Share of the parent's cross-section the continuing leader keeps. Apical
        /// dominance: high up the trunk this is what makes a bole rather than a fork.</summary>
        /// MEASURED CONSEQUENCE, not taste: at 0.72 with two laterals each lateral is 0.42 of
        /// its parent, the radius falls below the minimum by the third order, and the tree came
        /// out with 65 strokes and NO leaves. An oak is decurrent -- the bole divides into
        /// CO-DOMINANT leaders -- so the leader keeping under half the cross-section is the
        /// correct architecture as well as the one that survives to a canopy.
        public static float Dominance      = 0.45f;
        /// <summary>Angle of a lateral off its parent at the BOTTOM of the crown, degrees.</summary>
        public static float BranchAngleLow = 72f;
        /// <summary>...and at the TOP. Narrowing with height is what closes the crown.</summary>
        public static float BranchAngleHigh= 34f;
        /// <summary>Direction change at each node, degrees. The gnarl.</summary>
        public static float ZigZagDeg      = 11f;
        /// <summary>Segments per internode run. More = smoother curve, more strokes.</summary>
        public static int   SegmentsPerRun = 3;
        /// <summary>How much shorter each order is than its parent.</summary>
        public static float LengthFalloff  = 0.72f;
        /// <summary>Stop when a branch is thinner than this.</summary>
        /// <summary>
        /// *** CORRECTED 2026-10-10. THE OLD COMMENT HERE WAS WRONG AND IT COST US THE SHAPE. ***
        /// It said "the voxel grid is the floor on detail, and it is 1 m", and concluded from that
        /// that fine detail was impossible. That merged two limits which are nowhere near each
        /// other, and the wrong one of the two was being quoted at every detail question:
        ///
        ///     relief DEPTH    3.80 mm   -- 8-bit content, interpolated at VOXEL_ISO_LEVEL
        ///     relief SPACING  about 3 m -- the 1 m lattice, the real constraint
        ///     solid THICKNESS about 1 m -- two surfaces cannot sit closer than one sample
        ///
        /// So a 3 cm twig cannot exist as a SOLID -- that is the thickness limit, and it is why
        /// `MinRadiusM` still exists and why foliage carries everything finer. But 2 cm of surface
        /// RELIEF is comfortable, with 5.3x headroom, and the grid was never what stopped it: our
        /// own content convention was, by 23x. See `VoxelWriter.Band`.
        ///
        /// 0.08 m keeps roughly four visible orders from a 0.55 m bole.
        /// </summary>
        public static float MinRadiusM     = 0.08f;
        public static int   MaxDepth       = 6;
        /// <summary>Laterals per node run, on a spiral.</summary>
        public static int   LateralsPerRun = 1;

        // ---- foliage ---------------------------------------------------------------------
        public static float LeafClusterM   = 2.2f;
        public static int   LeafBlobs      = 7;
        /// <summary>Depth at which foliage starts appearing. Keeps leaves off the big limbs.</summary>
        /// <summary>Depth below which a tip is too close to the trunk to be canopy. 1 keeps
        /// foliage off the bole and off the first heavy limbs, which is where the reference
        /// photograph has none either.</summary>
        public static int   LeafFromDepth  = 1;

        public static string WoodMaterial  = "Stone";
        public static string LeafMaterial  = "Woods_grass";

        /// <summary>Guard: a runaway recursion must not try to write a million strokes.</summary>
        public static int MaxStrokes = 6000;

        const double Deg = Math.PI / 180.0;
        /// <summary>The golden angle. Real alternate phyllotaxis, and it never lines up.</summary>
        const double GoldenAngle = 2.39996323;

        static float Hash(int seed, int a, int b)
        {
            unchecked
            {
                int h = seed * 374761393 + a * 668265263 + b * 2147483647;
                h = (h ^ (h >> 13)) * 1274126177;
                h ^= h >> 16;
                return (h & 0x7FFFFF) / (float)0x7FFFFF;
            }
        }

        /// <summary>Rotate `v` away from `axis` by `ang`, around `about`.</summary>
        static Vector3D Bend(Vector3D v, Vector3D about, double ang)
        {
            about = Vector3D.Normalize(about);
            double c = Math.Cos(ang), s = Math.Sin(ang);
            return v * c + Vector3D.Cross(about, v) * s + about * (Vector3D.Dot(about, v) * (1 - c));
        }

        static Vector3D AnyPerp(Vector3D v)
        {
            Vector3D p = Vector3D.CalculatePerpendicularVector(v);
            return p.LengthSquared() > 1e-12 ? Vector3D.Normalize(p) : new Vector3D(1, 0, 0);
        }

        public static void Build(Vector3D baseAt, Vector3D up, int seed,
                                 byte wood, byte leaf, List<Stroke> outp)
        {
            up = Vector3D.Normalize(up);

            // ---- ROOT FLARE: the base is not a cylinder meeting the ground at a right angle ----
            Vector3D e1 = AnyPerp(up), e2 = Vector3D.Cross(up, e1);
            int flares = 5;
            for (int i = 0; i < flares; i++)
            {
                double a = i * (6.2831853 / flares) + Hash(seed, 900, i) * 0.6;
                Vector3D outDir = e1 * Math.Cos(a) + e2 * Math.Sin(a);
                Vector3D foot = baseAt + outDir * (FlareM * (0.8 + 0.4 * Hash(seed, 901, i))) - up * 0.6;
                outp.Add(new Stroke { A = baseAt + up * 1.2, B = foot,
                                      RA = TrunkRadiusM * 0.95f, RB = TrunkRadiusM * 0.40f,
                                      Material = wood, Part = Part.Trunk });
            }

            // ---- THE BOLE: clear of limbs, then the crown begins ----
            double boleLen = HeightM * ClearBole;
            Vector3D dir = up;
            Vector3D at = baseAt;
            float r = TrunkRadiusM;
            int runs = Math.Max(2, SegmentsPerRun);
            for (int i = 0; i < runs; i++)
            {
                double f0 = i / (double)runs, f1 = (i + 1) / (double)runs;
                // a bole leans a little; it is not a plumb line
                dir = Vector3D.Normalize(Bend(dir, AnyPerp(dir), (Hash(seed, 1, i) - 0.5) * 4 * Deg));
                Vector3D nxt = at + dir * (boleLen / runs);
                float r0 = TrunkRadiusM * (float)(1.0 - 0.12 * f0);
                float r1 = TrunkRadiusM * (float)(1.0 - 0.12 * f1);
                outp.Add(new Stroke { A = at, B = nxt, RA = r0, RB = r1,
                                      Material = wood, Part = Part.Trunk });
                at = nxt; r = r1;
            }

            // ---- THE CROWN: recursive, decurrent ----
            Grow(at, dir, r, HeightM - boleLen, 0, seed, wood, leaf, outp);
        }

        /// <summary>
        /// One order of growth: a zig-zagging run, laterals off its nodes, then the leader
        /// continues. Depth-first, bounded by radius, depth and the stroke cap.
        /// </summary>
        static void Grow(Vector3D at, Vector3D dir, float r, double len, int depth,
                         int seed, byte wood, byte leaf, List<Stroke> outp)
        {
            if (outp.Count >= MaxStrokes) return;
            // *** A TIP IS WHERE FOLIAGE GOES. ***
            // Leaves used to be emitted only at `depth >= LeafFromDepth`, reached only if the
            // recursion got that deep -- and measured, it did not: the branch fell below
            // MinRadiusM at depth 3 and returned before emitting anything, so the tree had ZERO
            // leaves. A canopy lives at the ENDS of the branch system, so that is where it is
            // put: every terminating call drops a clump before it returns.
            if (depth > MaxDepth || r < MinRadiusM || len < 0.4)
            {
                if (depth >= LeafFromDepth) Foliage(at, dir, depth, seed, leaf, outp);
                return;
            }

            byte part = depth == 0 ? Part.Trunk : (r > MinRadiusM * 3f ? Part.Branch : Part.Twig);
            int runs = Math.Max(2, SegmentsPerRun);
            double segLen = len / runs;

            // how high in the crown are we? drives the branch angle, which is the oak signature
            for (int i = 0; i < runs; i++)
            {
                if (outp.Count >= MaxStrokes) return;

                // *** ZIG-ZAG: change direction AT the node, not along a smooth arc ***
                Vector3D about = AnyPerp(dir);
                double spinAbout = Hash(seed, depth * 31 + i, 5) * 6.2831853;
                about = Vector3D.Normalize(Bend(about, dir, spinAbout));
                double kink = (Hash(seed, depth * 37 + i, 9) - 0.5) * 2.0 * ZigZagDeg * Deg;
                dir = Vector3D.Normalize(Bend(dir, about, kink));

                float r0 = r * (float)(1.0 - 0.18 * (i / (double)runs));
                float r1 = r * (float)(1.0 - 0.18 * ((i + 1) / (double)runs));
                Vector3D nxt = at + dir * segLen;
                outp.Add(new Stroke { A = at, B = nxt, RA = r0, RB = r1,
                                      Material = wood, Part = part });
                at = nxt;

                // ---- LATERALS off this node ----
                int nl = Math.Max(0, LateralsPerRun);
                for (int l = 0; l < nl; l++)
                {
                    if (outp.Count >= MaxStrokes) return;

                    // *** LEONARDO'S RULE. ***
                    // r_parent^k = r_leader^k + sum(r_lateral^k). The leader keeps `Dominance`
                    // of the area; the laterals share the rest. Nothing here is a taste factor.
                    double k = Math.Max(1.5, PipeExponent);
                    double areaP = Math.Pow(r1, k);
                    double areaL = areaP * (1.0 - Dominance) / nl;
                    float rl = (float)Math.Pow(areaL, 1.0 / k);

                    // angle narrows with depth: heavy low limbs stand off wide, high ones rise
                    double tHigh = Math.Min(1.0, depth / (double)Math.Max(1, MaxDepth - 1));
                    double ang = (BranchAngleLow + (BranchAngleHigh - BranchAngleLow) * tHigh) * Deg;
                    ang *= 0.85 + 0.3 * Hash(seed, depth * 41 + i, l);

                    // *** SPIRAL, NOT A WHORL: the golden angle never repeats. ***
                    double az = (i * nl + l) * GoldenAngle + Hash(seed, depth * 43 + i, l + 3) * 0.7;
                    Vector3D about2 = Vector3D.Normalize(Bend(AnyPerp(dir), dir, az));
                    Vector3D ldir = Vector3D.Normalize(Bend(dir, about2, ang));

                    // *** A TWIG TOO THIN TO BE WOOD IS FOLIAGE, NOT NOTHING. ***
                    // This was `if (rl < MinRadiusM) continue;` -- and those skipped laterals are
                    // precisely the TIPS of the branch system, so the terminal-foliage guard at
                    // the top of Grow was never reached and the tree came out with ZERO leaves.
                    // Below the voxel floor a twig cannot be drawn as wood; what is actually
                    // there, visually, is a clump of leaves. So put one there.
                    if (rl < MinRadiusM)
                    {
                        if (depth >= LeafFromDepth)
                            Foliage(at + ldir * (LeafClusterM * 0.4), ldir, depth, seed + l, leaf, outp);
                        continue;
                    }

                    Grow(at, ldir, rl, len * LengthFalloff, depth + 1, seed + l * 7 + i, wood, leaf, outp);
                }

                // the leader keeps its share and carries on -- this is what makes it decurrent
                double areaLeader = Math.Pow(r1, Math.Max(1.5, PipeExponent)) * Dominance;
                r = (float)Math.Pow(areaLeader, 1.0 / Math.Max(1.5, PipeExponent));
            }

        }

        /// <summary>A clump of foliage at a branch tip. Separate blobs with gaps between them --
        /// an oak canopy is masses you can see sky through, not a shell round the outside.</summary>
        static void Foliage(Vector3D at, Vector3D dir, int depth, int seed, byte leaf,
                            List<Stroke> outp)
        {
            int nb = Math.Max(0, LeafBlobs);
            for (int l = 0; l < nb; l++)
            {
                if (outp.Count >= MaxStrokes) return;
                Vector3D off = new Vector3D(Hash(seed, depth * 53, l) - 0.5,
                                            Hash(seed, depth * 59, l + 3) - 0.5,
                                            Hash(seed, depth * 61, l + 7) - 0.5);
                if (off.LengthSquared() < 1e-9) off = dir;
                Vector3D c = at + Vector3D.Normalize(off) * (LeafClusterM * 0.55 * Hash(seed, depth, l + 41))
                               + dir * (LeafClusterM * 0.25);
                float lr = LeafClusterM * (0.26f + 0.20f * Hash(seed, depth * 67, l));
                outp.Add(new Stroke { A = c, B = c + dir * 0.2, RA = lr, RB = lr * 0.85f,
                                      Material = leaf, Part = Part.Leaf });
            }
        }

        public static string Describe()
        {
            return "oak: h=" + HeightM.ToString("0.0") + "m r=" + TrunkRadiusM.ToString("0.00")
                 + " flare=" + FlareM.ToString("0.00") + " bole=" + ClearBole.ToString("0.00")
                 + " | pipe k=" + PipeExponent.ToString("0.0") + " dom=" + Dominance.ToString("0.00")
                 + " angle=" + BranchAngleLow.ToString("0") + ".." + BranchAngleHigh.ToString("0") + "deg"
                 + " zig=" + ZigZagDeg.ToString("0") + "deg depth=" + MaxDepth
                 + " lat=" + LateralsPerRun + " fall=" + LengthFalloff.ToString("0.00")
                 + " | leaves d>=" + LeafFromDepth + " x" + LeafBlobs + " @" + LeafClusterM.ToString("0.0") + "m"
                 + " | wood=" + WoodMaterial + " leaf=" + LeafMaterial;
        }
    }
}
