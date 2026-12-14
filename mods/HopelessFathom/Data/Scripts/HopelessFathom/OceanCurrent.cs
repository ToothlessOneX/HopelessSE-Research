using System;

namespace HopelessFathom
{
    /// <summary>
    /// WHY AN OCEAN DOES NOT FEEL LIKE AN OCEAN: IT HAS NO DEPTH TO IT.
    ///
    /// Owner, 2026-09-30: *"buoyancy alone and a large body such as an ocean or
    /// sea isn't enough to make it feel like it's an ocean or sea -- currents have
    /// layers at different depths in real life."*
    ///
    /// He is right, and the layering is not a stylistic choice -- it is the
    /// **Ekman spiral**, and it is one of the tidiest results in physical
    /// oceanography. Wind drags the surface; the Coriolis force turns that water
    /// **45 degrees** from the wind (right in the northern hemisphere, left in the
    /// southern); each layer below drags the next and is turned again; so the
    /// current **rotates and weakens with depth**. The net transport of the whole
    /// layer ends up **90 degrees** to the wind.
    ///
    ///     u(z) = V0 * exp(z/d) * cos(45deg + z/d)
    ///     v(z) = V0 * exp(z/d) * sin(45deg + z/d)        z negative downward
    ///
    /// **AT THE BOTTOM OF THE LAYER THE WATER IS RUNNING BACKWARDS.** At
    /// `z = -pi*d` the direction has turned through 180 degrees and the speed is
    /// `e^-pi` = **4.3%** of the surface. A diver going down feels the current
    /// swing round and die, and that is not a decision anybody made -- it is what
    /// the equation says. This is the whole of what he asked for and it costs two
    /// lines.
    ///
    /// **AND IT IS PER PLANET, NOT EARTH'S.** The Coriolis parameter is
    /// `f = 2*Omega*sin(lat)`, and `Instruments.RotationHours` already carries
    /// every body's own rotation -- real for Sol's, derived for the rest. So a
    /// slowly turning world has a DEEP, barely-spiralling layer and a fast one has
    /// a shallow tight spiral, out of the same equation. **Venus rotates
    /// backwards** (`RotationHours = -5832.6`), so its spiral turns the other way
    /// with no special case at all: the sign carries it.
    ///
    /// WHAT THIS IS NOT. It is wind-driven surface circulation. Below the Ekman
    /// layer the ocean is geostrophic and below that thermohaline, and those are
    /// slower, different, and not modelled here. `DeepDriftMs` reports the one
    /// number that matters for how it FEELS -- that the deep is not still -- and
    /// says plainly that it is a floor rather than a circulation.
    /// </summary>
    public static class OceanCurrent
    {
        /// <summary>Beside the working path, switchable, per the standing rule.</summary>
        public static bool Enabled = true;

        /// <summary>
        /// Vertical eddy viscosity, m^2/s. THE ONE NUMBER HERE THAT IS A CHOICE,
        /// and it is labelled as one: it is a turbulence parameter, not a constant
        /// of nature, and published values span orders of magnitude. 1e-2 is taken
        /// because it puts the Ekman depth at mid-latitudes near the **45 m** the
        /// textbook worked example gives and inside the **~100 m** the same
        /// literature quotes for how far the spiral penetrates. The gate asserts
        /// that band rather than asserting the viscosity.
        /// </summary>
        public static double EddyViscosity = 1.0e-2;

        public const double RhoWater = 1000.0;
        public const double RhoAir = 1.225;

        /// <summary>Drag coefficient for wind stress over water. 1.3e-3 is the
        /// standard neutral value at 10 m for moderate winds.</summary>
        public static double WindDragCd = 1.3e-3;

        /// <summary>
        /// The Coriolis parameter, 1/s: **f = 2 * Omega * sin(latitude)**.
        ///
        /// SIGNED, AND BOTH SIGNS MATTER. Negative south of the equator, which is
        /// what turns the spiral the other way; and negative for a RETROGRADE
        /// world, because `RotationHours` is negative for one. Venus gets a
        /// left-turning spiral in its northern hemisphere and nobody had to write
        /// a rule for it.
        /// </summary>
        public static double CoriolisParam(double latDeg, double rotationHours)
        {
            if (!(Math.Abs(rotationHours) > 0.0)) return 0.0;
            double omega = 2.0 * Math.PI / (rotationHours * 3600.0);
            return 2.0 * omega * Math.Sin(latDeg * Math.PI / 180.0);
        }

        /// <summary>
        /// The e-folding scale of the spiral, metres: `d = sqrt(2*Av/|f|)`.
        /// The Ekman DEPTH, where the flow has reversed, is `pi*d`.
        /// </summary>
        public static double EkmanScaleM(double f)
        {
            double af = Math.Abs(f);
            if (!(af > 0.0)) return double.MaxValue;
            return Math.Sqrt(2.0 * EddyViscosity / af);
        }

        /// <summary>
        /// The depth at which the current runs opposite to the surface, metres.
        ///
        /// **IT GOES TO INFINITY AT THE EQUATOR AND THAT IS NOT A BUG.** `f` is
        /// zero there, the Coriolis force vanishes, and the Ekman balance simply
        /// does not hold: near the equator wind drives water straight downwind
        /// instead of spiralling. Returning MaxValue says "this relation does not
        /// apply here" rather than silently clamping to a number, and
        /// `SpiralApplies` is the test a caller should ask first.
        /// </summary>
        public static double EkmanDepthM(double f)
        {
            double d = EkmanScaleM(f);
            // ONE SPELLING OF "NO ANSWER", NOT TWO. pi * MaxValue is Infinity, so
            // without this the scale says MaxValue and the depth says Infinity for
            // the same equator -- two sentinels for one condition, in adjacent
            // methods, which is precisely the shape of thing this record keeps
            // catching a week after it was written.
            return d == double.MaxValue ? double.MaxValue : Math.PI * d;
        }

        /// <summary>
        /// Latitude below which the spiral is not the right model. Within a few
        /// degrees of the equator the layer is deeper than any ocean and the
        /// rotation is meaningless; there the current is simply downwind.
        /// </summary>
        public static double EquatorialBandDeg = 5.0;

        public static bool SpiralApplies(double latDeg)
        { return Math.Abs(latDeg) > EquatorialBandDeg; }

        /// <summary>Wind stress on the surface, Pa: `tau = rho_air * Cd * U^2`.</summary>
        public static double WindStressPa(double windMs)
        {
            if (!(windMs > 0.0)) return 0.0;
            return RhoAir * WindDragCd * windMs * windMs;
        }

        /// <summary>
        /// The surface current, m/s: `V0 = tau / (rho * sqrt(Av * |f|))`.
        ///
        /// DERIVED FROM THE STRESS RATHER THAN TAKEN FROM THE RULE OF THUMB, and
        /// then checked against it: the familiar figure is that a wind-driven
        /// surface current runs at a **few per cent of the wind**, and the gate
        /// reports what this actually gives so the two can be compared instead of
        /// one being assumed.
        /// </summary>
        public static double SurfaceMs(double windMs, double f)
        {
            double af = Math.Abs(f);
            if (!(af > 0.0) || !(windMs > 0.0)) return 0.0;
            double tau = WindStressPa(windMs);
            return tau / (RhoWater * Math.Sqrt(EddyViscosity * af));
        }

        /// <summary>
        /// Speed at a depth, m/s. `depthM` is positive downward.
        /// Magnitude falls as `exp(-depth/d)`.
        /// </summary>
        public static double SpeedAtM(double surfaceMs, double depthM, double f)
        {
            if (!(surfaceMs > 0.0) || depthM < 0.0) return surfaceMs > 0.0 ? surfaceMs : 0.0;
            double d = EkmanScaleM(f);
            if (d == double.MaxValue) return surfaceMs;           // no spiral: downwind, undiminished
            return surfaceMs * Math.Exp(-depthM / d);
        }

        /// <summary>
        /// How far the current at this depth is turned from the WIND, in degrees.
        ///
        /// 45 degrees at the surface, then a further radian per e-folding depth.
        /// Positive is clockwise (to the right of the wind), which is the northern
        /// hemisphere on a prograde world; the sign of `f` flips it.
        /// </summary>
        public static double BearingOffsetDeg(double depthM, double f)
        {
            if (!(Math.Abs(f) > 0.0)) return 0.0;                 // equatorial: straight downwind
            double d = EkmanScaleM(f);
            if (d == double.MaxValue) return 0.0;
            double turn = 45.0 + (depthM / d) * (180.0 / Math.PI);
            return f >= 0.0 ? turn : -turn;
        }

        /// <summary>
        /// The whole layer's net transport is 90 degrees from the wind -- right in
        /// the northern hemisphere, left in the southern. This is the result the
        /// upwelling along a coast comes from, and it is worth having separately
        /// because it is what a CURRENT SYSTEM is built out of, as opposed to what
        /// a swimmer feels at one depth.
        /// </summary>
        public static double TransportBearingDeg(double f)
        { return f >= 0.0 ? 90.0 : -90.0; }

        /// <summary>
        /// Below the wind-driven layer the ocean still moves, and this is the floor
        /// rather than a circulation: a slow drift so that deep water is never
        /// dead. **NOT A MODEL OF THE DEEP OCEAN** -- geostrophic and thermohaline
        /// flow are a separate piece of work and are not pretended at here.
        /// </summary>
        public static double DeepDriftMs = 0.02;

        /// <summary>
        /// The current a body at this depth is carried by: speed, and bearing
        /// measured from the wind direction.
        ///
        /// THE THREE LAYERS A SWIMMER MEETS, in one call:
        ///   - within the Ekman layer: turning and weakening with depth
        ///   - at its base: running opposite the surface at ~4% of it
        ///   - below: the deep drift floor, which does not turn with the wind
        /// </summary>
        public static void Sample(double windMs, double latDeg, double rotationHours,
                                  double depthM, out double speedMs, out double bearingFromWindDeg)
        {
            speedMs = 0.0; bearingFromWindDeg = 0.0;
            if (!Enabled) return;
            double f = CoriolisParam(latDeg, rotationHours);

            if (!SpiralApplies(latDeg))
            {
                // Near the equator the Coriolis force is too weak to turn anything:
                // the water goes where the wind pushes it. Stated, not clamped.
                speedMs = SurfaceMs(windMs, CoriolisParam(EquatorialBandDeg, rotationHours));
                speedMs = SpeedAtM(speedMs, depthM, CoriolisParam(EquatorialBandDeg, rotationHours));
                bearingFromWindDeg = 0.0;
                if (speedMs < DeepDriftMs) speedMs = DeepDriftMs;
                return;
            }

            double v0 = SurfaceMs(windMs, f);
            speedMs = SpeedAtM(v0, depthM, f);
            bearingFromWindDeg = BearingOffsetDeg(depthM, f);
            if (speedMs < DeepDriftMs) speedMs = DeepDriftMs;     // the deep is never still
        }
    }
}
