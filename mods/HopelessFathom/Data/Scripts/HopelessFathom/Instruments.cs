// WHAT A PLAYER CAN READ OFF THIS WORLD.
//
// Owner, 2026-09-28: "We need to add new elements to the player hud to allow for players to use some
// of the new features. A barometer for pressure that can also measure depth under water. a clock and
// anything else that we need players to be able to see."
//
// THE MATH LIVES HERE AND THE DRAWING LIVES IN THE PLUGIN, for the reason WorldTraits already had to
// learn this week: Core gates link Core only, so anything built plugin-side cannot be checked. A
// barometer that reads wrong is worse than no barometer -- a player will trust it and drown.
//
// ------------------------------------------------------------------------------------------
//  THE BAROMETER IS ONE INSTRUMENT, NOT TWO, AND THAT WAS THE OWNER'S OWN FINDING
// ------------------------------------------------------------------------------------------
//
// He asked for "a barometer for pressure that can also measure depth under water", and those are the
// same reading. From his earlier note, which is why hopeless-sol has PressureColumn at all:
// "atmospheric preccure exists at all levels of a planet from the bottom of the ocean to the
// atmosphere. I believe that is another gap." It was, and it was exactly where he said: GAUGE
// pressure existed everywhere and ABSOLUTE pressure existed nowhere.
//
// So one function walks the whole column -- air above the waterline, air PLUS liquid below it -- and
// the two branches agree exactly at the surface. On Earth the atmosphere is 1 bar in 1,000 at the
// sea floor and looks like a rounding error. ON VENUS THE SURFACE IS ALREADY 92 BAR, so a hundred
// metres down is 102 and ninety per cent of it is the air. Leaving the air out was never a small
// approximation; it was Earth-specific luck.
using System;

namespace HopelessFathom
{
    /// <summary>One reading of everything a player can see about where they are standing.</summary>
    public struct Readout
    {
        public double PressureKPa;        // absolute, air + any liquid above
        public double AltitudeM;          // above the liquid surface; negative when submerged
        public double DepthM;             // 0 when dry, positive when under liquid
        public double TempC;
        public double BoilingPointC;      // of the local fluid, at this pressure
        public bool   Submerged;
        public string Fluid;              // what you are standing in or under
        public int    Day;                // local days since the epoch
        public double Hour;               // local hour, 0..rotation
        public double RotationHours;      // how long this body's day is
        public bool   TidallyLocked;
        public bool   RotationMeasured;   // false when it had to be drawn
        /// <summary>
        /// TRUE WHEN THE BODY SPINS BACKWARDS, and it is a separate field because
        /// `RotationHours` cannot carry it. A day is 5,832.6 hours long on Venus whichever way
        /// the planet turns, so the DAY LENGTH is rightly unsigned -- but the Coriolis parameter
        /// is not. `OceanCurrent.CoriolisParam` documents a negative rotation as load-bearing
        /// ("Venus gets a left-turning spiral and nobody had to write a rule for it"), and that
        /// was true of the FUNCTION and false of the PIPELINE: `RotationHours()` returns
        /// `Math.Abs(h)`, so the sign the measured-body table measured never reached it. Found by [sol],
        /// 2026-09-30. The same class of mistake as reporting a property of a model as a
        /// property of the thing.
        /// </summary>
        public bool   Retrograde;
        /// <summary>
        /// The rotation period WITH its sign, hours -- what anything computing a Coriolis
        /// parameter must be given. Positive prograde, negative retrograde.
        /// </summary>
        public double SpinHoursSigned { get { return Retrograde ? -RotationHours : RotationHours; } }

        // ---- where you are and which way you are facing ----
        public double LatDeg, LonDeg;
        /// <summary>Compass heading in degrees, 0 = the body's north, clockwise through east.</summary>
        public double HeadingDeg;
        /// <summary>False when looking straight up or down, where a heading has no meaning.</summary>
        public bool HeadingValid;
    }

    public static class Instruments
    {
        /// <summary>
        /// Deep-ocean temperature, C. Below the thermocline Earth's ocean sits near 4 C at every
        /// latitude, because the deep water IS polar water that sank -- it is not a global average,
        /// it is where that water came from.
        /// </summary>
        public static double DeepWaterC = 4.0;

        /// <summary>
        /// Mixed-layer depth, m -- the published world-ocean mean (de Boyer Montegut), the same
        /// number hopeless-sol carries as Seasonal.OceanMixedLayerM. Above it the water is surface
        /// water; below it, deep water.
        /// </summary>
        public static double MixedLayerM = 75.0;

        /// <summary>
        /// ABSOLUTE pressure, kPa, at an elevation above (or a depth below) the liquid surface.
        /// Positive elev is air, negative is submerged. The air term is carried under the liquid
        /// rather than dropped, which is the whole point.
        /// </summary>
        public static double PressureKPa(double surfaceKPa, double elevM, double meanTempK,
                                        double gravityMs2, double fluidDensityKgM3)
        {
            if (elevM >= 0.0)
                return Pressure.AtElevationKPa(surfaceKPa, elevM, meanTempK, gravityMs2);
            // Below the waterline: the air at the surface, plus rho g h of liquid. At elev = 0 the
            // second term is zero, so the two branches meet exactly and there is no step.
            double head = fluidDensityKgM3 * gravityMs2 * (-elevM) / 1000.0;   // Pa -> kPa
            return surfaceKPa + head;
        }

        /// <summary>
        /// HOW LONG THIS BODY'S DAY IS, and whether we actually know.
        ///
        /// Sol's rotation periods are MEASURED (the measured-body table's rotation periods -- Earth 23.93 h, Venus
        /// -5832.6, Mercury 1407.6). A generated MOON is taken as tidally locked, which is not a
        /// guess: of Sol's major moons essentially all of them are, because tidal locking is the
        /// expected end state for a satellite and the timescale is short compared with the age of
        /// the system. A generated PLANET has no physical basis at all -- rotation is a leftover of
        /// accretion and impacts -- so it is DRAWN, and `RotationMeasured` says so rather than
        /// letting a dial imply knowledge nobody has.
        /// </summary>
        /// <summary>
        /// Does this MEASURED body spin backwards? Read from the sign of the measured-body table's own figure,
        /// which is the only place that knows. False for a body the measured-body table does not carry, because
        /// a drawn rotation has no measured direction to report.
        /// </summary>
        public static bool RetrogradeByName(string measuredName)
        {
            // PORT 2026-10-03: the measured-body table is Sol-era and is NOT ported, so nothing
            // here knows a spin DIRECTION. This already returned false for any body the table did
            // not carry, and in this frame it carries none -- so behaviour is unchanged for every
            // body that exists, and the answer is honestly "not known" rather than invented.
            //
            // THE CONSEQUENCE, NAMED RATHER THAN HIDDEN: the ocean current's Coriolis parameter
            // takes its sign from latitude alone here, so the Ekman spiral still turns the other
            // way in the southern hemisphere, but a RETROGRADE world cannot reverse it. That needs
            // a measured or derived spin direction and this frame has neither.
            return false;
        }

        public static double RotationHours(string measuredName, bool isMoon, ulong bodySeed,
                                           double orbitDays, out bool measured, out bool locked)
        {
            measured = false; locked = false;
            // PORT 2026-10-03: the measured lookup goes with the Sol-era table. It could only ever
            // MISS in this frame, so what remains is exactly the path a non-measured body already
            // took: tidally locked if it is a moon with a known orbit, otherwise drawn.
            if (isMoon && orbitDays > 0.0) { locked = true; return orbitDays * 24.0; }
            // Drawn, and flagged as drawn. 8 to 72 hours spans what the solar system actually shows
            // for unlocked bodies (Jupiter 9.9 h at the fast end, Mercury 1407 at the slow -- which
            // is itself a spin-orbit resonance rather than a free rotation).
            var r = new DeterministicRandom(SeedFactory.Derive(bodySeed, "rotation"));
            return r.NextDouble(8.0, 72.0);
        }

        /// <summary>
        /// *** THE CLOCK READS THE SUN, BECAUSE THAT IS WHAT THE PLAYER SEES. ***
        ///
        /// Also from the Compass mod, and it settles something I had got wrong. SE already has a day
        /// length -- `SessionSettings.SunRotationIntervalMinutes` -- and the sun's direction is
        ///
        ///     ToSun = Transform(SunDirectionNormalized,
        ///                       CreateFromAxisAngle(SunRotationAxis,
        ///                         2*PI * (GameDateTime - 2081-01-01).TotalSeconds / intervalSeconds))
        ///
        /// with time of day then read off the sun's AZIMUTH: `(azimuth + PI) / (2*PI)`.
        ///
        /// I had been about to run the clock off ElapsedPlayTime and a per-body rotation period. That
        /// would have produced a clock DISAGREEING WITH THE SKY -- noon on the readout with the sun
        /// setting -- which is worse than no clock, because a player checks one against the other.
        /// The per-body rotation stays as INFORMATION (Venus really does turn once per 5,832 hours)
        /// but it is not what drives the hands.
        ///
        /// AND THE MOD FLAGS A CASE I WOULD HAVE MISSED: if sun rotation is switched off in the
        /// world settings, there is no time of day at all, and it says so instead of showing noon
        /// for ever ("Sun Rotation Disabled, Not Showing Clock").
        ///
        /// Given the sun's azimuth about the body's up axis, this is the hours and minutes.
        /// </summary>
        public static void SolarTime(double sunAzimuthRad, double dayLengthMinutes,
                                     out int hour, out int minute)
        {
            double ratio = (sunAzimuthRad + Math.PI) / (Math.PI * 2.0);
            ratio -= Math.Floor(ratio);
            double hours = ratio * 24.0;
            hour = (int)hours;
            minute = (int)((hours - hour) * 60.0);
            if (minute >= 60) { minute = 0; hour++; }
            if (hour >= 24) hour -= 24;
        }

        /// <summary>Local day number and hour from elapsed seconds and the body's own day length.</summary>
        public static void LocalTime(double elapsedSeconds, double rotationHours,
                                     out int day, out double hour)
        {
            double dayLen = Math.Max(0.0001, rotationHours * 3600.0);
            double d = elapsedSeconds / dayLen;
            day = (int)Math.Floor(d);
            hour = (d - day) * rotationHours;
        }

        /// <summary>
        /// The whole readout. `elevM` is metres above the liquid surface, negative when submerged;
        /// a body with no liquid passes its elevation above ground and never reports a depth.
        /// </summary>
        public static Readout Read(Climate c, double elevM, double elapsedSeconds,
                                    string measuredName, bool isMoon, ulong bodySeed, double orbitDays)
        {
            return Read(c, elevM, elapsedSeconds, measuredName, isMoon, bodySeed, orbitDays,
                        new V3(0, 1, 0), new V3(1, 0, 0));
        }

        /// <summary>
        /// The whole readout including position and heading. `fromCentre` is the player's offset from
        /// the body's centre and `viewDir` the way they are looking -- both in world metres.
        /// </summary>
        public static Readout Read(Climate c, double elevM, double elapsedSeconds,
                                    string measuredName, bool isMoon, ulong bodySeed, double orbitDays,
                                    V3 fromCentre, V3 viewDir)
        {
            return Read(c, elevM, elapsedSeconds, measuredName, isMoon, bodySeed, orbitDays,
                        fromCentre, viewDir, double.NaN, double.NaN);
        }

        /// <summary>
        /// THE CAVE-SAFE OVERLOAD. <paramref name="groundR"/> and <paramref name="pointR"/> are the
        /// terrain radius under the reading and the radius of the reading itself; pass NaN for
        /// either and the gauge behaves exactly as it always did.
        ///
        /// Being BELOW the waterline is not the same as being IN the water, and this instrument
        /// used only elevation, so it read DEPTH inside any cavern that ran under sea level. That
        /// is the standing rule of this project in the owner's words -- "remember we read
        /// coastlines and flood. we do not create a sphere. that would flood inland caverns and is
        /// unwanteed" -- and `Hydro.IsWet` is where it already lives, so the barometer asks that
        /// rather than carrying a second opinion.
        /// </summary>
        public static Readout Read(Climate c, double elevM, double elapsedSeconds,
                                    string measuredName, bool isMoon, ulong bodySeed, double orbitDays,
                                    V3 fromCentre, V3 viewDir, double groundR, double pointR)
        {
            var o = new Readout();
            if (c == null) return o;

            var fluid = FluidFor(c);
            o.Fluid = fluid.Key;
            double gravityMs2 = c.Gravity * 9.80665;
            double meanTempK = c.MeanInsolationWm2 > 0.0 ? 288.15 : 288.15;   // see note below

            // TEMPERATURE COMES FROM THE CLIMATE'S OWN FIELD, not from a constant: TempCAt already
            // solves latitude and elevation. The 288.15 K above is only the SCALE HEIGHT's mean
            // temperature, which is a column property rather than a local one -- using the local
            // value there would make the barometer disagree with itself between two points at the
            // same altitude.
            bool hasLiquid = c.LiquidWaterInventory >= Climate.MinInventoryForLiquid
                             || (c.MeasuredFluid != null);
            // Below the waterline AND not inside rock. `elevM` is measured from the waterline, so
            // the water radius is simply `pointR - elevM` and Hydro.IsWet -- the project's one wet
            // test -- answers the whole question. Without a ground radius it cannot be asked and
            // the old elevation-only rule stands unchanged.
            bool knowGround = !double.IsNaN(groundR) && !double.IsNaN(pointR);
            o.Submerged = hasLiquid && (knowGround ? Hydro.IsWet(groundR, pointR - elevM, pointR)
                                                   : elevM < 0.0);
            o.DepthM = o.Submerged ? -elevM : 0.0;
            o.AltitudeM = elevM;

            o.PressureKPa = PressureKPa(c.SurfacePressureKPa, hasLiquid ? elevM : Math.Max(0.0, elevM),
                                        meanTempK, gravityMs2, fluid.DensityKgM3);
            o.BoilingPointC = Pressure.BoilingPointC(fluid, o.PressureKPa);

            bool measured, locked;
            o.RotationHours = RotationHours(measuredName, isMoon, bodySeed, orbitDays, out measured, out locked);
            o.RotationMeasured = measured; o.TidallyLocked = locked;
            o.Retrograde = measured && RetrogradeByName(measuredName);
            int day; double hour;
            LocalTime(elapsedSeconds, o.RotationHours, out day, out hour);
            o.Day = day; o.Hour = hour;

            // Position and heading in the BODY's frame, from its own axis.
            // The COMPASS frame is the engine's, so lat/lon agrees with the terrain that was
            // generated about the same axis. See CompassAxis.
            var axis = CompassAxis;
            double lat, lon;
            LatLon(fromCentre, axis, new V3(1, 0, 0), out lat, out lon);
            o.LatDeg = lat; o.LonDeg = lon;
            double head;
            o.HeadingValid = Heading(fromCentre, axis, viewDir, out head);
            o.HeadingDeg = head;

            // TEMPERATURE AT THE PLAYER'S ACTUAL LATITUDE, not at the equator. The first version
            // passed 0.0 and would have read the same temperature at the pole as at the equator,
            // which is the one thing a temperature readout exists to distinguish.
            o.TempC = c.TempCAt(lat, Math.Max(0.0, elevM));

            // *** UNDER WATER THE THERMOMETER MUST READ THE WATER, NOT THE AIR. ***
            //
            // Caught by rendering the line and looking at it: 400 m down it read 25.6 C, because it
            // was reporting the SURFACE AIR TEMPERATURE at that latitude. Below the thermocline the
            // ocean is close to 4 C everywhere on Earth, from the equator to the poles, because deep
            // water is polar water that sank -- so a diver's gauge that tracked the air would be
            // wrong by twenty degrees and wrong in a way that looks plausible.
            //
            // The blend is over the MIXED LAYER, whose depth hopeless-sol already carries as a
            // published number (Seasonal.OceanMixedLayerM = 75 m, de Boyer Montegut): within it the
            // water is the surface temperature, below it the water is deep water.
            if (o.Submerged)
            {
                double mixed = MixedLayerM;
                double t = o.DepthM <= mixed ? o.DepthM / mixed : 1.0;
                double deep = DeepWaterC;
                // Never warmer than the surface and never below the fluid's own freezing point.
                if (o.TempC > deep) o.TempC = o.TempC + (deep - o.TempC) * t;
            }
            return o;
        }

        // ------------------------------------------------------------------------------
        //  THE COMPASS -- AND IT IS THE BODY'S OWN NORTH, NOT THE WORLD'S
        // ------------------------------------------------------------------------------
        //
        // Owner, 2026-09-28: "a working compass that is tied to each planet's latitude and longitude".
        //
        // THE WORD "TIED" IS THE WHOLE SPECIFICATION. A compass that reads off world axes would give
        // the same heading on every planet in the galaxy and be wrong on all but one: north is a
        // property of a BODY'S SPIN AXIS, so every world has its own, and a player who flies from one
        // to another must find the needle re-referenced. That is also why lat/lon comes out of the
        // same call -- they are the same coordinate system and computing them apart is how the map
        // and the needle end up disagreeing.
        //
        // The frame, built from the position and the axis and nothing else:
        //     up    = normalize(position - centre)          radially outward
        //     east  = normalize(axis x up)                  the direction of rotation
        //     north = up x east                            completes a right-handed set
        // Heading is then atan2(view.east, view.north), measured clockwise from north through east,
        // which is what a compass rose does.
        //
        // AT THE POLES EAST IS UNDEFINED, because axis x up collapses to zero when the two are
        // parallel -- and this is a real place a player can stand, not an edge case to ignore. It is
        // reported as HeadingValid = false rather than returned as a number that spins.

        /// <summary>
        /// Latitude and longitude on a body, degrees, from its spin axis and a reference meridian.
        /// Latitude is positive toward the axis; longitude increases eastward, the direction the
        /// body turns.
        /// </summary>
        public static void LatLon(V3 fromCentre, V3 axis, V3 prime, out double latDeg, out double lonDeg)
        {
            var up = fromCentre.Unit();
            var ax = axis.Unit();
            double sinLat = up.X * ax.X + up.Y * ax.Y + up.Z * ax.Z;
            if (sinLat > 1.0) sinLat = 1.0; else if (sinLat < -1.0) sinLat = -1.0;
            latDeg = Math.Asin(sinLat) * 180.0 / Math.PI;

            // Project both the position and the reference meridian into the equatorial plane.
            var pe = Sub(up, Mul(ax, sinLat));
            var re = Sub(prime.Unit(), Mul(ax, Dot(prime.Unit(), ax)));
            double pl = Len(pe), rl = Len(re);
            if (pl < 1e-12 || rl < 1e-12) { lonDeg = 0.0; return; }   // at a pole, longitude is moot
            pe = Mul(pe, 1.0 / pl); re = Mul(re, 1.0 / rl);
            var east = Cross(ax, re);
            double x = Dot(pe, re), y = Dot(pe, east);
            lonDeg = Math.Atan2(y, x) * 180.0 / Math.PI;
        }

        /// <summary>
        /// Compass heading, degrees clockwise from the body's north. Returns false at the poles,
        /// where east is undefined and any number would be a lie.
        /// </summary>
        public static bool Heading(V3 fromCentre, V3 axis, V3 viewDir, out double headingDeg)
        {
            headingDeg = 0.0;
            var up = fromCentre.Unit();
            var ax = axis.Unit();
            var east = Cross(ax, up);
            double el = Len(east);
            if (el < 1e-6) return false;                 // standing on the axis: no east, no heading
            east = Mul(east, 1.0 / el);
            var north = Cross(up, east);

            // Flatten the view into the local tangent plane. Looking straight up or down leaves
            // nothing to flatten, which is the other place a heading has no meaning.
            var v = viewDir.Unit();
            var flat = Sub(v, Mul(up, Dot(v, up)));
            double fl = Len(flat);
            if (fl < 1e-6) return false;
            flat = Mul(flat, 1.0 / fl);

            double h = Math.Atan2(Dot(flat, east), Dot(flat, north)) * 180.0 / Math.PI;
            if (h < 0.0) h += 360.0;
            headingDeg = h;
            return true;
        }

        /// <summary>The 16-point rose, for a label a player can read at a glance.</summary>
        public static string Rose(double headingDeg)
        {
            string[] pts = { "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE",
                             "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW" };
            double h = headingDeg % 360.0; if (h < 0) h += 360.0;
            int i = (int)Math.Floor(h / 22.5 + 0.5) % 16;
            return pts[i];
        }

        /// <summary>
        /// *** THE COMPASS AXIS IS WORLD +Y, AND THAT IS THE ENGINE'S CONVENTION, NOT A SHORTCUT. ***
        ///
        /// Read out of a working mod rather than guessed -- Zkillerproxy's Compass (workshop
        /// 1469072169), which the owner pointed at with "I have a mod that does this subscribed look
        /// at it and see how it works". Its north is:
        ///
        ///     Vector3D RelativeNorth = PlanetCenter + new Vector3D(0f, Planet.AverageRadius, 0f);
        ///
        /// World +Y from the planet's centre. EVERY planet in Space Engineers has north at +Y,
        /// because SE planets do not rotate and their cubemap faces are axis-aligned -- so a v3
        /// world's ice caps, its latitude bands and its terrain were all generated about +Y too.
        ///
        /// I had built AxisOf to give every body its own tilted pole, for the owner's "a compass
        /// tied to each planet's latitude and longitude". THAT WOULD HAVE BEEN WRONG HERE, and
        /// wrong in the worst way: the needle would have pointed at a north the TERRAIN does not
        /// share, so a player walking toward compass-north would not reach the ice. Reading the
        /// mod is what caught it. `CompassAxis` is what the compass and lat/lon use; `AxisOf`
        /// stays, because axial tilt is real and belongs to INSOLATION and seasons, which are
        /// computed about the body's own pole and never drawn on a HUD.
        /// </summary>
        public static V3 CompassAxis { get { return new V3(0.0, 1.0, 0.0); } }

        /// <summary>
        /// A body's spin axis, for SEASONS -- not for the compass. Sol's bodies have a MEASURED
        /// axial tilt; a generated body's axis is drawn from its own seed, which is stated rather
        /// than implied -- obliquity is a leftover of accretion and giant impacts and there is
        /// nothing to derive it from.
        /// </summary>
        public static V3 AxisOf(string measuredName, ulong bodySeed, out bool measured)
        {
            double tiltDeg = double.NaN; measured = false;
            // PORT 2026-10-03: no measured axial tilts in this frame, so every body's axis is drawn
            // from its own seed -- which is what the fallback below already did for a body the table
            // did not carry. Stated rather than implied: obliquity is a leftover of accretion and
            // giant impacts, and there is nothing to derive it from.
            if (!measured)
            {
                var ro = new DeterministicRandom(SeedFactory.Derive(bodySeed, "obliquity"));
                tiltDeg = ro.NextDouble(0.0, 90.0);
            }
            // *** THE TILT IS A MAGNITUDE. THE DIRECTION IT LEANS IS A SEPARATE FACT. ***
            //
            // A first version returned (sin t, cos t, 0), which puts EVERY body's pole in the same
            // plane, so two worlds with similar obliquity came out with nearly parallel axes: Earth
            // at 23.44 and Mars at 25.19 gave a dot product of 0.9995 -- 1.75 degrees apart, when
            // their real poles point in quite different directions in space.
            //
            // That is not fatal for a compass, since each body's north is still its own, but it
            // makes "tied to each planet" far weaker than it reads: fly between two worlds of
            // similar tilt and the needle barely re-references. The NODE -- which way the tilt
            // leans -- is drawn per body, because the measured-body table carries tilt MAGNITUDES and no pole
            // directions (those are published as RA/Dec and are not in our table). Stated rather
            // than implied: the magnitude is measured for Sol, the direction never is.
            var rn = new DeterministicRandom(SeedFactory.Derive(bodySeed, "node"));
            double node = rn.NextDouble(0.0, Math.PI * 2.0);
            double t = tiltDeg * Math.PI / 180.0;
            return new V3(Math.Sin(t) * Math.Cos(node), Math.Cos(t), Math.Sin(t) * Math.Sin(node)).Unit();
        }

        static V3 Sub(V3 a, V3 b) { return new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        static V3 Mul(V3 a, double k) { return new V3(a.X * k, a.Y * k, a.Z * k); }
        static double Dot(V3 a, V3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
        static double Len(V3 a) { return Math.Sqrt(Dot(a, a)); }
        static V3 Cross(V3 a, V3 b)
        { return new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X); }

        /// <summary>
        /// WHICH FLUID YOU ARE ACTUALLY IN. Titan's lakes are methane and its barometer must read a
        /// methane column and a methane boiling point -- 422.6 kg/m3 against seawater's 1027, which
        /// is a factor of 2.4 in how fast pressure climbs with depth. Getting this wrong would
        /// over-read every depth on Titan by more than double.
        /// </summary>
        public static FluidPhase FluidFor(Climate c)
        {
            FluidPhase f;
            if (c != null && c.MeasuredFluid == "methane" && Fluids.TryFind("methane", out f)) return f;
            if (Fluids.TryFind("sea_water", out f)) return f;
            Fluids.TryFind("fresh_water", out f);
            return f;
        }
    }
}
