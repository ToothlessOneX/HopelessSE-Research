using System;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** WHY CAVE MAPS ARE ANGULAR. ***
    ///
    /// `CaveField.Detail`'s `Joints` term is isotropic ridged noise: it cuts fissures of the same
    /// character in every direction, so it can roughen a wall but it cannot decide which way a
    /// passage goes. Real joints are a small number of PLANAR SETS, a conduit follows them, and
    /// that is why a cave map is a set of straight runs meeting at fixed angles rather than a
    /// wiggle. Placement by direction is the thing noise cannot do.
    ///
    /// *** THE MEASURED GEOMETRY. *** Two independent sources, agreeing.
    ///
    /// ETH structural geology (Burg), on joint systems:
    ///   - sets in a system intersect at CONSTANT dihedral angles
    ///   - **orthogonal** when the dihedral angle is nearly **90 deg**
    ///   - **conjugate** when it is **30-60 deg**; a Coulomb envelope with an internal friction
    ///     angle of 30 deg gives 2theta = 135 deg, so the dihedral angle is **omega = 45 deg**
    ///   - hybrid (extensional shear) conjugates reach **60 deg**; compressional shear exceeds it
    ///   - the **acute bisector of a conjugate pair is parallel to sigma-1**
    ///   - joints in sedimentary rock are **perpendicular to layer boundaries**, and
    ///     bedding-contained joints **terminate at the tops and bottoms of beds** (stratabound)
    ///   - spacing D is linear in bed thickness T only for beds thinner than about **1.5 m**;
    ///     above that the data fit a curve with positive slope and **negative second derivative**
    ///   - master joints repeat at **several cm to tens of m**
    ///
    /// Ji et al. 2022, 16 localities, gives that curve its form:
    ///
    ///     s = a * t / (b + t)        a = max median spacing, b = thickness where s = a/2
    ///     measured a ~= 0.98 b (R^2 = 0.88); a 0.22-7.5 m, b 0.53-6.9 m
    ///
    /// which is positive-sloped with a negative second derivative everywhere and linear in the
    /// thin-bed limit -- exactly what ETH describes. So the spacing law is not a choice: two
    /// sources independently require this shape, and Ji fixes its one parameter.
    ///
    /// *** WHAT FOLLOWS FOR THE CAVE PATTERN. *** Palmer's measured mix is 57% branchwork, 17%
    /// network maze, 14% single passage, 5% ramiform/spongework, 3% anastomotic. Paris et al.
    /// reproduce a **rectilinear maze with 3 axis-aligned fracture directions** and a looping maze
    /// with 8 -- i.e. an orthogonal system makes a rectilinear maze. So which system a region
    /// carries is part of what decides its cave pattern, and both systems have to exist.
    ///
    /// *** THE ONE DECLARED INPUT. *** sigma-1's azimuth is a tectonic product and tectonics is
    /// not simulated here, so it is an INPUT: a smoothly varying field, named as such, exactly as
    /// `Lithology`'s shelf and dip fields are. It is constrained by its outcome -- the orientation
    /// entropy of the resulting network, which Paris et al. measure at **0.8-1.0** across 34 real
    /// caves and which this must land inside.
    /// </summary>
    public sealed class FractureSet
    {
        /// <summary>"Nearly 90 deg" -- ETH. An orthogonal system: a systematic set and a cross set.</summary>
        public const float OrthogonalDihedralDeg = 90f;

        /// <summary>Coulomb envelope, internal friction 30 deg -> 2theta 135 deg -> omega 45 deg.</summary>
        public const float ConjugateDihedralDeg = 45f;

        /// <summary>Hybrid extensional-shear conjugates reach this. Beyond it is compressional shear.</summary>
        public const float HybridMaxDihedralDeg = 60f;

        /// <summary>Ji: a ~= 0.98 b across 16 localities, R^2 = 0.88. So one scale, not two.</summary>
        public const float SpacingAsymptoteOverHalfThickness = 0.98f;

        /// <summary>
        /// Ji's `b`, metres: the bed thickness at which spacing reaches half its maximum.
        /// Measured range 0.53-6.9 m; the middle of that is taken, and `a` follows from it.
        /// </summary>
        public static float SpacingHalfThicknessM = 3.0f;

        /// <summary>Fraction of regions carrying a CONJUGATE system rather than an orthogonal one.</summary>
        public static float ConjugateFraction = 0.35f;

        /// <summary>
        /// How far off the water's own direction a fracture may lie and still capture the
        /// conduit. 0 means capture ALWAYS, which is what this did.
        /// </summary>
        public static float JointCaptureMaxDeg = 0f;

        /// <summary>How strongly a conduit is steered by the joints, 0..1. The one tuning weight.</summary>
        public static float JointWeight = 0.75f;

        /// <summary>And by bedding, which is what makes a cave level rather than a 3-D tangle.</summary>
        public static float BeddingWeight = 0.55f;

        private NoiseCache _azimuth, _system;
        private float _planetR;

        public void Build(int seed, float planetRadiusM)
        {
            _planetR = planetRadiusM;
            _azimuth = NoiseCache.Rent(seed ^ 0x3A2E1177);
            _system  = NoiseCache.Rent(seed ^ 0x3A2E2288);
        }

        /// <summary>
        /// Median joint spacing for a bed of this thickness, metres. Ji's Michaelis-Menten form,
        /// with `a` tied to `b` by the measured 0.98 so there is only one scale to set.
        /// </summary>
        public static float SpacingM(float bedThickM)
        {
            float b = SpacingHalfThicknessM;
            float a = SpacingAsymptoteOverHalfThickness * b;
            if (bedThickM <= 0f) return a;
            return a * bedThickM / (b + bedThickM);
        }

        /// <summary>
        /// sigma-1's azimuth here, radians in the local tangent plane. DECLARED INPUT -- see the
        /// class header. Varies over tens of km, which is the scale a stress province does.
        /// </summary>
        public float StressAzimuth(ref Vector3 dirUnit)
        {
            const float WaveM = 60000f;         // a stress province
            float s = _planetR / WaveM;
            float v = _azimuth.Sample(dirUnit.X * s + 4.2f, dirUnit.Y * s - 7.1f, dirUnit.Z * s + 1.9f);
            return v * (float)Math.PI;          // -PI..PI
        }

        /// <summary>True where this region carries a conjugate system rather than an orthogonal one.</summary>
        public bool IsConjugate(ref Vector3 dirUnit)
        {
            const float WaveM = 90000f;
            float s = _planetR / WaveM;
            float v = _system.Sample(dirUnit.X * s - 2.6f, dirUnit.Y * s + 5.4f, dirUnit.Z * s - 8.8f);
            // Thresholded so the conjugate share comes out at ConjugateFraction: value noise is
            // symmetric about 0, so the threshold is the quantile directly.
            return v < (ConjugateFraction * 2f - 1f);
        }

        /// <summary>
        /// A local tangent basis at a direction: `east` and `north` spanning the plane the joints
        /// strike in. Degenerate at the poles, where any perpendicular pair will do.
        /// </summary>
        public static void Tangent(ref Vector3 dirUnit, out Vector3 east, out Vector3 north)
        {
            var up = new Vector3(0f, 1f, 0f);
            east = Vector3.Cross(up, dirUnit);
            if (east.LengthSquared() < 1e-8f) east = Vector3.Cross(new Vector3(1f, 0f, 0f), dirUnit);
            east = Vector3.Normalize(east);
            north = Vector3.Normalize(Vector3.Cross(dirUnit, east));
        }

        /// <summary>
        /// *** A CROSS-SECTION FRAME THAT KNOWS WHICH WAY IS UP. ***
        ///
        /// `Tangent` is correct for what it was written for -- any perpendicular pair spanning
        /// the plane a joint strikes in -- and it picks its reference from GLOBAL Y. That is
        /// fine for a basis and fatal for a cross-section: the conduit carve uses the second
        /// vector as the TALL axis of a vadose canyon, and with a global-Y reference "tall"
        /// means "towards the global north pole", not "away from the planet". At the equator in
        /// the XZ plane global Y happens to be up, which is exactly why this looked right.
        ///
        /// `wide` is horizontal across the passage; `tall` is as near to local up as a vector
        /// perpendicular to the passage can be. Degenerate only for a passage running straight
        /// up or down, where any pair will do and the distinction is meaningless anyway.
        /// </summary>
        public static void CrossSection(ref Vector3 along, ref Vector3 upUnit,
                                        out Vector3 wide, out Vector3 tall)
        {
            Vector3 a = along;
            if (a.LengthSquared() < 1e-12f) a = new Vector3(1f, 0f, 0f); else a = Vector3.Normalize(a);
            wide = Vector3.Cross(upUnit, a);
            if (wide.LengthSquared() < 1e-8f)
            {
                // The passage is vertical: up is parallel to it, so there is no "sideways"
                // defined by up. Fall back to any perpendicular pair.
                Tangent(ref a, out wide, out tall);
                return;
            }
            wide = Vector3.Normalize(wide);
            tall = Vector3.Normalize(Vector3.Cross(a, wide));
            // Point `tall` the same way as up rather than against it, so a taller-than-wide
            // section is taller in the direction a person would call taller.
            if (Vector3.Dot(tall, upUnit) < 0f) tall = -tall;
        }

        /// <summary>
        /// The three set NORMALS here: two steep sets and the bedding-parallel set.
        ///
        /// Joints are *perpendicular to layer boundaries* (ETH), so a steep set's normal lies IN
        /// the bedding plane -- which is the tangent plane tilted by the local dip. With dip at a
        /// median of about 2 deg the steep sets are near-vertical, as they are in flat-lying
        /// limestone.
        /// </summary>
        public void Normals(ref Vector3 dirUnit, float dipDeg,
                            out Vector3 n0, out Vector3 n1, out Vector3 nBed)
        {
            Vector3 east, north;
            Tangent(ref dirUnit, out east, out north);

            float az = StressAzimuth(ref dirUnit);
            float dihedral = IsConjugate(ref dirUnit) ? ConjugateDihedralDeg : OrthogonalDihedralDeg;
            float half = dihedral * 0.5f * (float)(Math.PI / 180.0);

            // The acute bisector of a conjugate pair is parallel to sigma-1 (ETH), so the two set
            // normals sit half the dihedral angle either side of it. For the orthogonal case that
            // same construction gives the systematic and cross sets at 90 deg.
            float a0 = az - half, a1 = az + half;
            n0 = Vector3.Normalize(east * (float)Math.Cos(a0) + north * (float)Math.Sin(a0));
            n1 = Vector3.Normalize(east * (float)Math.Cos(a1) + north * (float)Math.Sin(a1));

            // Bedding: the radial direction tilted by the dip, down the dip azimuth.
            float tan = (float)Math.Tan(dipDeg * Math.PI / 180.0);
            var dipDir = east * (float)Math.Cos(az + 1.5707963f) + north * (float)Math.Sin(az + 1.5707963f);
            nBed = Vector3.Normalize(dirUnit + dipDir * tan);
        }

        /// <summary>
        /// *** THE COST OF TRAVELLING IN A DIRECTION. ***
        ///
        /// `sum_k w_k (1 - (n_k . travel)^2)`, which is 0 when the travel direction lies IN a
        /// fracture plane (perpendicular to its normal) and w_k when it is normal to it. So a
        /// conduit is cheap along a joint and expensive across one, and it bends at the fixed
        /// dihedral angle rather than wandering. Returns 0..1-ish; the caller scales it.
        ///
        /// The bedding term is what makes a cave LEVEL. Without it the same two steep sets give a
        /// vertical lattice, and real caves are stacked horizontal levels joined by shafts.
        /// </summary>
        public float DirectionCost(ref Vector3 dirUnit, float dipDeg, ref Vector3 travelUnit)
        {
            Vector3 n0, n1, nBed;
            Normals(ref dirUnit, dipDeg, out n0, out n1, out nBed);

            float d0 = Vector3.Dot(n0, travelUnit);
            float d1 = Vector3.Dot(n1, travelUnit);
            float db = Vector3.Dot(nBed, travelUnit);

            float c = JointWeight * (1f - d0 * d0)
                    + JointWeight * (1f - d1 * d1)
                    + BeddingWeight * (1f - db * db);
            float wsum = 2f * JointWeight + BeddingWeight;
            return wsum > 0f ? c / wsum : 0f;
        }

        /// <summary>
        /// The cheapest travel direction near a desired heading: the joint-plane intersection the
        /// heading is closest to. This is what turns a straight line between two points into a
        /// run of joint-controlled legs, and it is why the plan view comes out angular.
        /// </summary>
        public Vector3 SnapToJoints(ref Vector3 dirUnit, float dipDeg, ref Vector3 wantUnit)
        {
            Vector3 n0, n1, nBed;
            Normals(ref dirUnit, dipDeg, out n0, out n1, out nBed);

            // The candidate directions are the pairwise intersections of the three planes, both
            // signs -- six in all. A conduit following two planes at once follows their line.
            // bestDot started at -2, so ANY candidate beat it and the snap was unconditional.
            float bestDot = JointCaptureMaxDeg > 0f
                ? (float)Math.Cos(JointCaptureMaxDeg * Math.PI / 180.0) : -2f;
            Vector3 best = wantUnit;
            Consider(Vector3.Cross(n0, nBed), ref wantUnit, ref best, ref bestDot);
            Consider(Vector3.Cross(n1, nBed), ref wantUnit, ref best, ref bestDot);
            Consider(Vector3.Cross(n0, n1),   ref wantUnit, ref best, ref bestDot);
            return best;
        }

        private static void Consider(Vector3 axis, ref Vector3 want, ref Vector3 best, ref float bestDot)
        {
            if (axis.LengthSquared() < 1e-10f) return;
            axis = Vector3.Normalize(axis);
            float d = Vector3.Dot(axis, want);
            if (d < 0f) { axis = -axis; d = -d; }
            if (d > bestDot) { bestDot = d; best = axis; }
        }
    }
}
