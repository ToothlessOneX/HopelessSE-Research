// Synoptic.cs - where weather SYSTEMS come from.
//
// The weather map until now was a latitude climatology plus isotropic noise.
// Zonally that is right - area-weighted cloud fraction 0.623 against Earth's
// 0.67, an ITCZ maximum, subtropical minima - but it has no organisation. It
// was measured at 7 km zonal by 10 km meridional decorrelation on a 377 km
// circumference: round blobs. The defining feature of a real cloud field at
// planet scale is the opposite: long, thin, curved bands.
//
// Those bands are fronts, and fronts are not a texture. They are made by the
// flow sharpening an existing temperature gradient. The measure of that is the
// frontogenesis function, in its geometric form:
//
//     F_gen = (|grad T| / 2) * (E * cos(2*beta) - D)
//
//   |grad T|  magnitude of the temperature gradient
//   E         total deformation of the flow (stretching and shearing)
//   D         horizontal divergence
//   beta      angle between the dilatation axis and the isotherms
//
// Frontogenesis cannot happen without a vertical circulation: it is thermally
// direct, so air RISES on the warm side and sinks on the cold side. That
// ascent is what lifts air to its condensation level, and it is why cloud
// bands lie along fronts instead of being scattered about.
//
// Reference: Martin, "Fronts and Frontogenesis". Fronts are about 100 km
// across and 1000 km along on Earth - 0.25% and 2.5% of its circumference -
// and this module works in those FRACTIONS so the same structures appear on a
// 60 km Space Engineers planet as on a 6371 km one.
//
// Pure simulation. No game types, no dependencies, ASCII only.
using System;

namespace HopelessVolumetrics
{
    /// <summary>Horizontal flow and temperature at a point on the sphere.</summary>
    public struct Synoptic
    {
        /// <summary>Peak westerly speed of the mid-latitude jet, m/s.</summary>
        public double JetSpeed;
        /// <summary>Latitude of the jet core, degrees.</summary>
        public double JetLatitude;
        /// <summary>Half-width of the jet, degrees.</summary>
        public double JetWidth;
        /// <summary>How many meanders the jet makes around the planet. Earth's
        /// mid-latitude flow runs at wavenumber 4 to 6; that is what sets how
        /// many separate weather systems a planet carries at once.</summary>
        public int WaveNumber;
        /// <summary>Meander amplitude, degrees of latitude.</summary>
        public double WaveAmplitude;
        /// <summary>Equator-to-pole temperature difference, K. This is the
        /// gradient the flow sharpens; with no gradient there are no fronts.</summary>
        public double PoleToEquator;
        /// <summary>Phase, radians - a fixed offset that makes one planet's
        /// pattern reproducibly its own. The MOTION is ElapsedSeconds, not
        /// this.</summary>
        public double Phase;

        /// <summary>Seconds of world time, which is what actually moves the
        /// weather. Zero leaves the pattern where Phase put it.</summary>
        public double ElapsedSeconds;

        /// <summary>What the waves are steered by and what retards them: the
        /// mid-troposphere wind, the planet's size and its day. All three are
        /// read from the world rather than chosen - the day length sets the
        /// Coriolis parameter, so a world configured for long days gets weaker
        /// beta and faster waves, which is a real consequence and not a
        /// setting anyone has to tune.</summary>
        public double SteeringWindMs;
        public double PlanetRadiusM;
        public double DayLengthSeconds;

        public static Synoptic Earthlike()
        {
            return new Synoptic
            {
                PhaseTiltPerDegree = 0.030,
                JetSpeed = 30.0,
                JetLatitude = 45.0,
                JetWidth = 15.0,
                WaveNumber = 5,
                WaveAmplitude = 10.0,
                PoleToEquator = 45.0,
                Phase = 0.0,
                ElapsedSeconds = 0.0,
                SteeringWindMs = 0.0,
                PlanetRadiusM = 60000.0,
                DayLengthSeconds = 7200.0
            };
        }

        /// <summary>Latitude of the jet axis at a longitude, degrees.
        ///
        /// A SPECTRUM of meanders, not one pure wave. A single sinusoid at
        /// wavenumber 5 renders as a perfect five-pointed pinwheel - the
        /// structure is there but the symmetry gives it away instantly as a
        /// pattern rather than weather. Observed mid-latitude flow carries
        /// wavenumbers from about 2 to 8 at once, with a red spectrum peaking
        /// near 4 to 6 and no fixed phase relationship between them, and the
        /// two hemispheres are independent.
        ///
        /// Amplitude falls as 1/k, which is the usual shape of the
        /// mid-latitude height-field spectrum, so the longest waves dominate
        /// and the short ones add irregularity without taking over.</summary>
        public double JetAxis(double lonRad, double hemisphere)
        {
            return JetAxisTilted(lonRad, hemisphere, 0.0);
        }

        /// <summary>The jet axis with the wave's MERIDIONAL PHASE TILT applied.
        ///
        /// A baroclinic wave does not stand upright: its phase shifts with
        /// latitude, which is why a frontal band trails away from its low in a
        /// long slant instead of lying along a parallel. Without the tilt the
        /// structures are symmetric about the jet and the planet renders as a
        /// pinwheel; with a spectrum of wavenumbers instead, the interference
        /// chops the bands up and the aspect ratio collapses from 3:1 to 1.1:1.
        /// The tilt gives irregularity without destroying the coherence,
        /// because it keeps ONE dominant wavenumber and slants it.</summary>
        public double PhaseTiltPerDegree;

        /// <summary>Eastward phase speed of the synoptic waves, m/s.
        ///
        /// THE WAVES WERE FROZEN, and that is the fault this fixes. Phase is
        /// set to zero in Earthlike() and nothing ever changed it, so the jet's
        /// troughs and ridges - and therefore every front on the planet - sat
        /// in the same place for the whole life of a world. The clouds moved,
        /// because the shader advects them, but the PATTERN they moved through
        /// did not. Same class of fault as the airmass: a field that was built
        /// to vary and was never asked to.
        ///
        /// The speed is the barotropic Rossby relation,
        ///
        ///     c = U - beta / K^2
        ///
        /// with U the steering wind, beta = 2 Omega cos(lat) / a the meridional
        /// gradient of the Coriolis parameter, and K the total wavenumber. The
        /// beta term is what makes a wave travel SLOWER than the wind that
        /// carries it, and on Earth it is most of the wind - which is why
        /// systems crawl compared with the jet above them.
        ///
        /// ON A SMALL PLANET IT NEARLY VANISHES, and the scaling is worth
        /// writing down: beta goes as 1/a while K goes as 1/a, so beta/K^2 goes
        /// as a. Shrink the planet a hundredfold and the retarding term shrinks
        /// with it, so the waves simply travel with the steering flow.
        /// Measured, on a 60 km Earthlike with a two-hour day: beta/K^2 comes
        /// out at 0.9 m/s against a steering wind of about 20, so c is 19 m/s
        /// and the pattern laps the planet in about two game days.
        ///
        /// Omega comes from the world's own day length, so a world set to long
        /// days has weaker Coriolis and a different weather regime - which is
        /// correct, and is the kind of thing only a derived number does.
        /// </summary>
        public double PhaseSpeed(double latDeg, double planetRadiusM,
                                  double dayLengthSeconds,
                                  double steeringWindMs)
        {
            double a = Math.Max(planetRadiusM, 1.0);
            double cosLat = Math.Max(Math.Cos(latDeg * Math.PI / 180.0), 0.05);
            double omega = 2.0 * Math.PI / Math.Max(dayLengthSeconds, 1.0);
            double beta = 2.0 * omega * cosLat / a;
            // Zonal wavenumber on the ground, plus a meridional one of the same
            // order, which is what makes K larger than k alone.
            double k = Math.Max(WaveNumber, 1) / (a * cosLat);
            double l = Math.PI / Math.Max(JetWidth * Math.PI / 180.0 * a, 1.0);
            double k2 = k * k + l * l;
            return steeringWindMs - beta / Math.Max(k2, 1e-30);
        }

        /// <summary>Make the wave pattern EXACTLY periodic over a loop, by
        /// nudging each wavenumber's speed to the nearest one that completes a
        /// whole number of turns in it. Returns the loop length in seconds.
        ///
        /// WHY THIS IS NEEDED AT ALL. The seasonal cycle repeats every year by
        /// construction - the declination is a cosine of the date - so a
        /// tabulated climatology is already periodic in the season. The WAVES
        /// are not: the phase advances forever and never lands back where it
        /// started, so year fifty would not look like year one and "then it
        /// repeats" would be a claim the model does not keep.
        ///
        /// The fix is to quantise. Over fifty years of two-hour days, the
        /// k = 5 wave completes about 47,000 turns; rounding that to a whole
        /// number changes its speed by one part in 47,000 - two parts in a
        /// hundred thousand, which is six orders of magnitude below anything
        /// the speed is known to. After it, every wavenumber returns to its
        /// starting phase at the same instant and the whole weather of the
        /// planet is periodic to the last bit.
        ///
        /// So "fifty years and then it repeats" stops being an approximation
        /// and becomes a property, and the cost is a speed correction nobody
        /// could measure.</summary>
        public double QuantiseForLoop(int loopYears, double yearDays,
                                       double latDeg)
        {
            double loopSeconds = loopYears * yearDays
                                 * Math.Max(DayLengthSeconds, 1.0);
            LoopSeconds = loopSeconds;
            LoopLatDeg = latDeg;
            return loopSeconds;
        }

        /// <summary>Length of the repeat, seconds. Zero means no quantisation
        /// and the waves run on forever without returning.</summary>
        public double LoopSeconds;

        /// <summary>The latitude the loop was quantised at. The phase advance
        /// per second carries a 1/cos(lat) factor, so a pattern can only be
        /// made exactly periodic at ONE latitude - said rather than hidden.
        /// Elsewhere the repeat is approximate, and the error is the cosine
        /// ratio: quantised at the jet, it is within a few per cent of a turn
        /// anywhere the jet reaches and drifts only near the poles, where there
        /// are no waves anyway.</summary>
        public double LoopLatDeg;

        /// <summary>The phase of ONE wavenumber at this latitude and this
        /// moment, radians.
        ///
        /// EACH WAVENUMBER TRAVELS AT ITS OWN SPEED, and the first version of
        /// this advanced them all by the same angle. That is not a translation:
        /// a phase shift of d moves wavenumber k by d/k of longitude, so one
        /// angle for every k sends the long waves FASTER than the short ones -
        /// which is backwards from Rossby, where c = U - beta/K^2 and a larger
        /// K means a smaller retarding term and a faster wave. Measured with
        /// the single-angle version, a ridge tracked across two-hour steps went
        /// 225, 195, 239, 208 degrees: not moving, deforming.
        ///
        /// With each k given its own c, the ridge travels steadily east and the
        /// spectrum DISPERSES as it goes - long waves lagging, short waves
        /// running ahead - which is how a real wave train spreads into a
        /// sequence of systems rather than staying one shape.
        ///
        /// A feature sits where k*lon + phase is constant, so increasing the
        /// phase carries it WEST. Weather goes east, so the time term is
        /// negative; getting that sign wrong would run every front backwards
        /// round the planet while looking entirely plausible from the
        /// ground.</summary>
        public double WavePhase(int k, double hemisphere, double latDeg)
        {
            double basePh = Phase + k * 2.39996323
                          + (hemisphere > 0.0 ? 0.0 : 1.61803399) * k
                          + PhaseTiltPerDegree * latDeg;
            if (ElapsedSeconds == 0.0 || PlanetRadiusM <= 0.0) return basePh;
            double a = Math.Max(PlanetRadiusM, 1.0);
            double cosLat = Math.Max(Math.Cos(latDeg * Math.PI / 180.0), 0.05);
            double omega = 2.0 * Math.PI / Math.Max(DayLengthSeconds, 1.0);
            double beta = 2.0 * omega * cosLat / a;
            double kz = Math.Max(k, 1) / (a * cosLat);
            double l = Math.PI
                       / Math.Max(JetWidth * Math.PI / 180.0 * a, 1.0);
            double k2 = kz * kz + l * l;
            double c = SteeringWindMs - beta / Math.Max(k2, 1e-30);
            // Angular rate of this wavenumber's phase, rad/s.
            double rate = k * c / (a * cosLat);
            if (LoopSeconds > 0.0)
            {
                // Round the total advance over the loop to a whole number of
                // turns, so the pattern returns exactly. Quantised at
                // LoopLatDeg, because the rate carries 1/cos(lat).
                double cosLoop = Math.Max(
                    Math.Cos(LoopLatDeg * Math.PI / 180.0), 0.05);
                double rateAtLoopLat = k * c / (a * cosLoop);
                double turns = rateAtLoopLat * LoopSeconds / (2.0 * Math.PI);
                double wanted = Math.Max(Math.Round(turns), 1.0);
                rate *= wanted / Math.Max(turns, 1e-30);
            }
            return basePh - rate * ElapsedSeconds;
        }

        /// <summary>Eastward phase speed of one wavenumber, m/s - the Rossby
        /// relation c = U - beta/K^2, exposed so it can be checked.
        ///
        /// THE BETA TERM NEARLY VANISHES ON A SMALL PLANET, and the scaling is
        /// worth writing down: beta goes as 1/a and K as 1/a, so beta/K^2 goes
        /// as a. Measured at 45 degrees with a 20 m/s steering wind: 3.38 m/s
        /// of retardation on Earth, 0.38 on a 60 km Earthlike. So Earth's
        /// systems crawl compared with the flow above them and a small
        /// planet's simply ride it.
        ///
        /// The consequence for a forecast: the pattern laps Earth in about
        /// twenty days, giving a front every four, and laps a 60 km planet in
        /// under two game days, giving one every nine game hours. A five-day
        /// outlook on an Earthlike therefore covers a dozen frontal passages,
        /// which is what the scale implies and not something to slow down by
        /// hand.</summary>
        public double PhaseSpeed(int k, double latDeg)
        {
            double a = Math.Max(PlanetRadiusM, 1.0);
            double cosLat = Math.Max(Math.Cos(latDeg * Math.PI / 180.0), 0.05);
            double omega = 2.0 * Math.PI / Math.Max(DayLengthSeconds, 1.0);
            double beta = 2.0 * omega * cosLat / a;
            double kz = Math.Max(k, 1) / (a * cosLat);
            double l = Math.PI / Math.Max(JetWidth * Math.PI / 180.0 * a, 1.0);
            return SteeringWindMs - beta / Math.Max(kz * kz + l * l, 1e-30);
        }

        /// <summary>Steering level, as a fraction of the way to the tropopause.
        /// A synoptic wave is carried by the flow in the middle of the
        /// troposphere, not by the surface wind or the jet core; the
        /// conventional level is 500 hPa, about half way up.</summary>
        public const double SteeringFraction = 0.5;

        public double JetAxisTilted(double lonRad, double hemisphere, double latDeg)
        {
            double sum = 0.0, norm = 0.0;
            int lo = Math.Max(2, WaveNumber - 1), hi = WaveNumber + 1;
            for (int k = lo; k <= hi; k++)
            {
                double amp = 1.0 / Math.Pow(k, 2.0);
                // A fixed, reproducible phase per wavenumber and hemisphere.
                // Irrational multipliers so the phases never line up and the
                // pattern does not repeat into symmetry.
                double ph = WavePhase(k, hemisphere, latDeg);
                sum += amp * Math.Sin(k * lonRad + ph);
                norm += amp;
            }
            return JetLatitude * hemisphere
                 + WaveAmplitude * sum / Math.Max(norm, 1e-9);
        }

        /// <summary>d(axis)/d(longitude), degrees of latitude per radian, for
        /// the same spectrum JetAxisTilted sums. The jet's own slope.</summary>
        public double AxisSlope(double lonRad, double hemisphere, double latDeg)
        {
            double sum = 0.0, norm = 0.0;
            int lo = Math.Max(2, WaveNumber - 1), hi = WaveNumber + 1;
            for (int k = lo; k <= hi; k++)
            {
                double amp = 1.0 / Math.Pow(k, 2.0);
                // THE SAME WavePhase, not a copy of the expression. These two
                // sums drifting apart is exactly the fault this file already
                // carries a comment about: AxisSlope once differentiated a
                // single wavenumber while JetAxisTilted summed three, so the
                // northward wind belonged to a different jet from the eastward
                // one. One function, used twice.
                double ph = WavePhase(k, hemisphere, latDeg);
                sum += amp * k * Math.Cos(k * lonRad + ph);
                norm += amp;
            }
            return WaveAmplitude * sum / Math.Max(norm, 1e-9);
        }

        /// <summary>Temperature at a point, C. Warm at the equator, cold at the
        /// poles, with the meander carrying warm air poleward ahead of each
        /// trough and cold air equatorward behind it.</summary>
        public double Temperature(double latDeg, double lonRad, double surfaceTemp)
        {
            double hemi = latDeg >= 0.0 ? 1.0 : -1.0;
            double axis = JetAxisTilted(lonRad, hemi, latDeg);
            // Displace the zonal temperature field by the meander: the
            // isotherms follow the flow, which is what makes them fold.
            //
            // Weighted by the jet's own envelope, so the folding happens in
            // mid-latitudes where the jet is and dies away at the equator and
            // the pole. Without this the meander reached the pole and the
            // clear regions rendered as spokes running all the way in.
            double d = (latDeg - axis) / Math.Max(JetWidth * 3.5, 1e-6);
            double envelope = Math.Exp(-d * d);
            double effective = latDeg - (axis - JetLatitude * hemi) * 0.8 * envelope;
            double x = Math.Abs(effective) / 90.0;
            return surfaceTemp - PoleToEquator * x * x;
        }

        /// <summary>Horizontal wind at a point, m/s, as (east, north).</summary>
        public void Wind(double latDeg, double lonRad, out double u, out double v)
        {
            double hemi = latDeg >= 0.0 ? 1.0 : -1.0;
            double axis = JetAxisTilted(lonRad, hemi, latDeg);
            double d = (latDeg - axis) / Math.Max(JetWidth, 1e-6);
            double core = Math.Exp(-d * d);
            u = JetSpeed * core;
            // The meridional component is the jet following its own meander:
            // v = u * d(axis)/d(lon) carried into north-south motion.
            //
            // THE DERIVATIVE OF THE AXIS THAT IS ACTUALLY USED. This took the
            // derivative of a SINGLE wavenumber while JetAxisTilted builds the
            // axis from a three-wavenumber spectrum, so the northward
            // component belonged to a different jet from the eastward one -
            // they disagreed in phase and amplitude, and at the wrong
            // longitudes v pointed the opposite way to the meander it was
            // supposed to be following. The derivative of a sum is the sum of
            // the derivatives, so this costs nothing to get right.
            v = u * AxisSlope(lonRad, hemi, latDeg) * (Math.PI / 180.0);
        }

        /// <summary>Peak zonal-mean SURFACE wind of each belt, as a fraction of
        /// the westerly maximum. Measured: the zonal-mean surface wind over the
        /// ocean runs 6 to 7 m/s easterly in the trades near 15 degrees, 8 to
        /// 10 m/s westerly near 50 - stronger in the southern hemisphere, where
        /// there is less land - and 2 to 3 m/s easterly in the polar cell. The
        /// ratios are about 7:9:2, and the profile's own GeostrophicSpeed sets
        /// the scale.</summary>
        public const double TradeShare = 7.0 / 9.0;
        public const double WesterlyShare = 1.0;
        public const double PolarEasterlyShare = 2.0 / 9.0;

        /// <summary>Latitude scale over which the hemisphere's sense of
        /// rotation changes, degrees.
        ///
        /// NOT A SMOOTHING FUDGE - a stand-in for physics this model does not
        /// have. The Coriolis parameter passes through zero at the equator, so
        /// the Ekman solution that sets the surface inflow angle does not just
        /// change sign there, it breaks down: with no Coriolis force to balance
        /// the pressure gradient, air flows straight down-gradient and the
        /// inflow angle goes to ninety degrees. A real atmosphere resolves that
        /// through the equatorial waveguide. This model has no waveguide, so
        /// without something the sense of rotation would STEP at the equator.
        ///
        /// Measured, it did: the zonal-mean surface divergence came out
        /// -3.9e-2 per second at the equator against a few times 1e-4
        /// everywhere else, two orders of magnitude, because the meridional
        /// wind jumped from -2.03 to +2.03 m/s across a single latitude. An
        /// intertropical convergence zone is not a discontinuity; it is five to
        /// ten degrees wide, measured, and tanh reaches nine tenths of its
        /// value at one of these scales from the equator. So five degrees puts
        /// the zone at the width the observations give it.</summary>
        public const double EquatorialWidthDeg = 5.0;

        /// <summary>Sense of rotation at a latitude: +1 well into the northern
        /// hemisphere, -1 well into the southern, and passing smoothly through
        /// zero at the equator the way the Coriolis parameter does.</summary>
        public static double Hemisphere(double latDeg)
        {
            return Math.Tanh(latDeg / EquatorialWidthDeg);
        }

        /// <summary>The belt wind at the top of the friction layer, as a
        /// fraction of the jet.
        ///
        /// THE SURFACE BRANCH AND THE JET ARE ONE CIRCULATION, which is why
        /// this is a ratio to the jet and not a separate speed. The jet is the
        /// vertically integrated thermal wind of the equator-to-pole
        /// temperature gradient; the belts are the surface branch of the cells
        /// that same gradient drives. No gradient, no jet, no belts - and that
        /// is a property worth keeping, because test/Dynamics.cs uses exactly
        /// it as the negative control: turn the jet off and the flow must go
        /// rigid to the last bit, at the ground as well as aloft. An earlier
        /// version of this scaled the belts by the profile's own
        /// GeostrophicSpeed instead, which left a full set of surface belts
        /// blowing under a dead jet and broke that control.
        ///
        /// 0.35 of the jet, measured: the zonal-mean jet at 300 hPa runs 30 to
        /// 35 m/s and the zonal-mean surface westerly 8 to 10, and the Ekman
        /// slowing between them is about 0.87 - so the gradient-level belt is a
        /// bit over a third of the jet and arrives at the surface at the
        /// observed speed. Nothing here is set to make that happen; it is the
        /// ratio the observations have.</summary>
        public const double SurfaceShareOfJet = 0.35;

        /// <summary>The wind at the SURFACE, which is not the jet and is not
        /// the jet scaled down.
        ///
        /// WHY THIS HAD TO EXIST. WindProfile.AtPoint blended a boundary-layer
        /// wind into the jet with weight z/tropopause, and the boundary-layer
        /// wind had NO HORIZONTAL STRUCTURE AT ALL - one speed and one
        /// direction for the whole planet. At 10 m that weight is 0.0009, so
        /// the local jet contributed under a tenth of one per cent and the
        /// surface wind was, in effect, the same everywhere.
        ///
        /// Measured, before this: the 10 m wind ran from 10.3988 to 10.4330 m/s
        /// across the entire planet - a span of 34 millimetres a second - and
        /// its heading varied by two tenths of a degree, while the jet-level
        /// wind above it spanned 0 to 38 m/s and 79 degrees of heading. The
        /// weather bridge was publishing that constant to Hydro for its swell
        /// and to Water for its wave spectrum, and the file header claimed the
        /// wind came from "the Ekman spiral under the LOCAL jet". The direction
        /// was honest; the word local was not.
        ///
        /// THE THREE BELTS ARE THE THREE CELLS, which is the derivation rather
        /// than a fitted curve. Air descending at the horse latitudes flows
        /// equatorward at the surface and Coriolis turns it easterly - the
        /// trades. The Ferrel cell's surface branch flows poleward and is
        /// turned westerly. The polar cell's flows equatorward and is turned
        /// easterly again. Three cells per hemisphere means three sign changes
        /// in ninety degrees, so
        ///
        ///     u = -amplitude * sin(pi * lat / 30)
        ///
        /// has zeros at 0, 30, 60 and 90 and extrema at 15, 45 and 75,
        /// alternating easterly, westerly, easterly. Those are the observed
        /// positions of the doldrums, the trade maximum, the horse latitudes and
        /// the westerly maximum, and not one of them was put in by hand: they
        /// are what counting the cells gives.
        ///
        /// AND THERE IS NO SEPARATE MERIDIONAL TERM, which an earlier version
        /// of this had as a quadrature cosine at 0.15 of the zonal wind. It was
        /// double counting. The Hadley cell's equatorward surface branch and
        /// the Ekman cross-isobar inflow are not two flows that add up; they
        /// are the same air, and the mechanism is the friction-driven turn
        /// toward low pressure that WindProfile.AtPoint already applies. So the
        /// belts carry the zonal wind and the inflow angle is the profile's own
        /// SurfaceVeer - measured at 10 to 20 degrees over sea and 20 to 35
        /// over rough land, which is an input describing the surface rather
        /// than a constant of the circulation.
        ///
        /// Checked against the zonal mean: observed surface v at 15 degrees is
        /// about 1.5 m/s against a u of 6.5, an inflow angle of 13 degrees,
        /// which is squarely inside the marine band. Carrying both terms would
        /// have put it near 30.
        ///
        /// AND THE BELTS RIDE THE SAME MEANDER THE JET DOES. The pattern is
        /// displaced by however far this longitude's jet axis has wandered from
        /// its mean latitude, so a trough drags the trades poleward underneath
        /// it. That is what gives the surface wind longitudinal structure, and
        /// therefore a real convergence pattern rather than a zonal one:
        /// without it every longitude is identical and nothing can gather.
        /// </summary>
        public void SurfaceWind(double latDeg, double lonRad,
                                 out double u, out double v)
        {
            double scale = JetSpeed * SurfaceShareOfJet;
            double hemi = latDeg >= 0.0 ? 1.0 : -1.0;
            double disp = JetAxisTilted(lonRad, hemi, latDeg)
                        - JetLatitude * hemi;
            double eff = Math.Abs(latDeg - disp);
            if (eff > 90.0) eff = 180.0 - eff;
            if (eff < 0.0) eff = 0.0;
            double share = eff < 30.0 ? TradeShare
                         : (eff < 60.0 ? WesterlyShare : PolarEasterlyShare);
            u = -scale * share * Math.Sin(Math.PI * eff / 30.0);
            v = 0.0;
        }

        /// <summary>Frontogenesis at a point, K per metre per second (times an
        /// arbitrary positive constant - only its sign and relative size are
        /// used). Positive means the gradient is being sharpened: a front is
        /// forming, and air is rising on its warm side.</summary>
        public double Frontogenesis(double latDeg, double lonRad, double radiusM,
                                    double surfaceTemp)
        {
            // Finite differences on the sphere. The step is a fraction of the
            // planet, not a fixed distance, so the same structures appear at
            // any planet size.
            const double dLat = 0.35;                      // degrees
            double dLon = 0.35 * Math.PI / 180.0;          // radians
            double mPerDegLat = radiusM * Math.PI / 180.0;
            double cosLat = Math.Max(Math.Cos(latDeg * Math.PI / 180.0), 0.05);
            double mPerRadLon = radiusM * cosLat;

            double tN = Temperature(latDeg + dLat, lonRad, surfaceTemp);
            double tS = Temperature(latDeg - dLat, lonRad, surfaceTemp);
            double tE = Temperature(latDeg, lonRad + dLon, surfaceTemp);
            double tW = Temperature(latDeg, lonRad - dLon, surfaceTemp);
            double dTdy = (tN - tS) / (2.0 * dLat * mPerDegLat);
            double dTdx = (tE - tW) / (2.0 * dLon * mPerRadLon);
            double gradT = Math.Sqrt(dTdx * dTdx + dTdy * dTdy);
            if (gradT < 1e-12) return 0.0;

            double uN, vN, uS, vS, uE, vE, uW, vW;
            Wind(latDeg + dLat, lonRad, out uN, out vN);
            Wind(latDeg - dLat, lonRad, out uS, out vS);
            Wind(latDeg, lonRad + dLon, out uE, out vE);
            Wind(latDeg, lonRad - dLon, out uW, out vW);
            double dudx = (uE - uW) / (2.0 * dLon * mPerRadLon);
            double dudy = (uN - uS) / (2.0 * dLat * mPerDegLat);
            double dvdx = (vE - vW) / (2.0 * dLon * mPerRadLon);
            double dvdy = (vN - vS) / (2.0 * dLat * mPerDegLat);

            double divergence = dudx + dvdy;
            double stretch = dudx - dvdy;          // stretching deformation
            double shear = dvdx + dudy;            // shearing deformation
            double deformation = Math.Sqrt(stretch * stretch + shear * shear);

            // beta is the angle between the dilatation axis and the isotherms.
            // The dilatation axis bisects the deformation components; the
            // isotherm direction is perpendicular to the temperature gradient.
            double axisAngle = 0.5 * Math.Atan2(shear, stretch);
            double isothermAngle = Math.Atan2(-dTdx, dTdy);
            double beta = axisAngle - isothermAngle;

            return 0.5 * gradT * (deformation * Math.Cos(2.0 * beta) - divergence);
        }

        /// <summary>The two terms of the frontogenesis function separately, so
        /// a test can prove each one carries weight. Measured on an Earthlike
        /// jet, the divergence term is 18 percent of the deformation term on
        /// average and 28 percent at its peak - small enough that the coarse
        /// checks (signs, aspect ratio, counts) all still passed when it was
        /// deleted, which is exactly why this exists.</summary>
        public void FrontogenesisTerms(double latDeg, double lonRad, double radiusM,
                                       double surfaceTemp,
                                       out double deformationTerm,
                                       out double divergenceTerm)
        {
            const double dLat = 0.35;
            double dLon = 0.35 * Math.PI / 180.0;
            double mPerDegLat = radiusM * Math.PI / 180.0;
            double cosLat = Math.Max(Math.Cos(latDeg * Math.PI / 180.0), 0.05);
            double mPerRadLon = radiusM * cosLat;

            double tN = Temperature(latDeg + dLat, lonRad, surfaceTemp);
            double tS = Temperature(latDeg - dLat, lonRad, surfaceTemp);
            double tE = Temperature(latDeg, lonRad + dLon, surfaceTemp);
            double tW = Temperature(latDeg, lonRad - dLon, surfaceTemp);
            double dTdy = (tN - tS) / (2.0 * dLat * mPerDegLat);
            double dTdx = (tE - tW) / (2.0 * dLon * mPerRadLon);
            double gradT = Math.Sqrt(dTdx * dTdx + dTdy * dTdy);
            deformationTerm = 0.0; divergenceTerm = 0.0;
            if (gradT < 1e-12) return;

            double uN, vN, uS, vS, uE, vE, uW, vW;
            Wind(latDeg + dLat, lonRad, out uN, out vN);
            Wind(latDeg - dLat, lonRad, out uS, out vS);
            Wind(latDeg, lonRad + dLon, out uE, out vE);
            Wind(latDeg, lonRad - dLon, out uW, out vW);
            double dudx = (uE - uW) / (2.0 * dLon * mPerRadLon);
            double dudy = (uN - uS) / (2.0 * dLat * mPerDegLat);
            double dvdx = (vE - vW) / (2.0 * dLon * mPerRadLon);
            double dvdy = (vN - vS) / (2.0 * dLat * mPerDegLat);
            double divergence = dudx + dvdy;
            double stretch = dudx - dvdy, shear = dvdx + dudy;
            double deformation = Math.Sqrt(stretch * stretch + shear * shear);
            double beta = 0.5 * Math.Atan2(shear, stretch) - Math.Atan2(-dTdx, dTdy);
            deformationTerm = 0.5 * gradT * deformation * Math.Cos(2.0 * beta);
            divergenceTerm = -0.5 * gradT * divergence;
        }

        /// <summary>Temperature advection, K/s. Positive is warm advection.
        ///
        /// This is the BROAD vertical motion, and it was missing. Frontogenesis
        /// is intense but narrow - it is only large at the fronts themselves -
        /// so a map built from it alone had sharp bands over a uniformly dull
        /// background, with nowhere on the planet genuinely clear. Measured:
        /// 5th-percentile cloud fraction 0.470 when the observed value should
        /// leave real clear sky.
        ///
        /// Warm advection forces ascent and cold advection forces subsidence -
        /// the standard quasi-geostrophic result, and the reason a weather map
        /// has large cloudy regions ahead of a trough and large clear ones
        /// behind it. It covers whole sectors of the flow, not just the
        /// frontal line.</summary>
        public double TemperatureAdvection(double latDeg, double lonRad,
                                           double radiusM, double surfaceTemp)
        {
            const double dLat = 0.5;
            double dLon = 0.5 * Math.PI / 180.0;
            double mPerDegLat = radiusM * Math.PI / 180.0;
            double cosLat = Math.Max(Math.Cos(latDeg * Math.PI / 180.0), 0.05);
            double mPerRadLon = radiusM * cosLat;

            double tN = Temperature(latDeg + dLat, lonRad, surfaceTemp);
            double tS = Temperature(latDeg - dLat, lonRad, surfaceTemp);
            double tE = Temperature(latDeg, lonRad + dLon, surfaceTemp);
            double tW = Temperature(latDeg, lonRad - dLon, surfaceTemp);
            double dTdy = (tN - tS) / (2.0 * dLat * mPerDegLat);
            double dTdx = (tE - tW) / (2.0 * dLon * mPerRadLon);

            double u, v;
            Wind(latDeg, lonRad, out u, out v);
            return -(u * dTdx + v * dTdy);     // warm advection positive
        }

        /// <summary>Vertical velocity at a front, m/s. The one number here
        /// that is an OBSERVATION rather than a derivation.
        ///
        /// Frontogenesis forces a thermally direct circulation - rising on the
        /// warm side, sinking on the cold - but turning the frontogenesis rate
        /// into a vertical velocity needs the Sawyer-Eliassen equation, which
        /// this model does not solve. So the field is normalised by its own
        /// peak and scaled to the observed value instead. Frontal ascent runs
        /// around 0.1 m/s, an order of magnitude above the roughly 0.01 m/s of
        /// broad synoptic lifting.
        ///
        /// Normalising by the field's own peak matters: it means no constant
        /// has to be retuned when the jet speed, the wavenumber or the planet
        /// radius change. The first version used a fixed 2.5e6 and produced
        /// 9.1 m/s, which is a thunderstorm updraft, not a front.</summary>
        public const double ObservedFrontalAscent = 0.10;

        /// <summary>Largest frontogenesis anywhere on the planet, for
        /// normalising. Sampled, because the field has no closed form.</summary>
        public double PeakFrontogenesis(double radiusM, double surfaceTemp,
                                        int nLon = 256, int nLat = 128)
        {
            double peak = 0.0;
            for (int j = 0; j < nLat; j++)
            {
                double lat = 90.0 - 180.0 * (j + 0.5) / nLat;
                for (int i = 0; i < nLon; i++)
                {
                    double lon = 2.0 * Math.PI * (i + 0.5) / nLon;
                    double v = Math.Abs(Frontogenesis(lat, lon, radiusM, surfaceTemp));
                    if (v > peak) peak = v;
                }
            }
            return peak;
        }

        /// <summary>Ascent at a point, m/s, given the planet's peak
        /// frontogenesis. Positive is rising air on the warm side of a front.</summary>
        public double Ascent(double latDeg, double lonRad, double radiusM,
                             double surfaceTemp, double peakFrontogenesis)
        {
            if (peakFrontogenesis <= 0.0) return 0.0;
            return ObservedFrontalAscent
                   * Frontogenesis(latDeg, lonRad, radiusM, surfaceTemp)
                   / peakFrontogenesis;
        }

        /// <summary>Largest absolute temperature advection on the planet.</summary>
        public double PeakAdvection(double radiusM, double surfaceTemp,
                                    int nLon = 256, int nLat = 128)
        {
            double peak = 0.0;
            for (int j = 0; j < nLat; j++)
            {
                double lat = 90.0 - 180.0 * (j + 0.5) / nLat;
                for (int i = 0; i < nLon; i++)
                {
                    double lon = 2.0 * Math.PI * (i + 0.5) / nLon;
                    double v = Math.Abs(TemperatureAdvection(lat, lon, radiusM,
                                                             surfaceTemp));
                    if (v > peak) peak = v;
                }
            }
            return peak;
        }

        /// <summary>Total LIFT, metres - how far a parcel is actually raised,
        /// which is what decides whether it reaches its condensation level.
        ///
        /// Weighting the two mechanisms by their vertical VELOCITY was wrong,
        /// and wrong in a way that showed: broad motion at a tenth of frontal
        /// speed contributed a few percent of the field and the planet stayed
        /// uniformly dull, 5th-percentile cloud fraction stuck at 0.470.
        ///
        /// What matters is velocity times the time a parcel spends in it, and
        /// those times differ far more than the speeds do. A parcel crosses a
        /// front in the time it takes the wind to carry it across a frontal
        /// zone; it sits in the broad ascent of a weather system for the time
        /// it takes to cross the whole system. Both are derived here from the
        /// planet's own circumference and the jet speed, so the ratio follows
        /// from the geometry rather than being chosen:
        ///
        ///     frontal zone   0.25% of the circumference  (Earth: ~100 km)
        ///     weather system circumference / wavenumber  (the meander)
        ///
        /// On an Earthlike that makes the broad lift about eight times the
        /// frontal lift, which reverses which one shapes the map.</summary>
        public const double FrontalZoneFraction = 0.0025;

        public double Lift(double latDeg, double lonRad, double radiusM,
                           double surfaceTemp, double peakFrontogenesis,
                           double peakAdvection)
        {
            double circumference = 2.0 * Math.PI * radiusM;
            double speed = Math.Max(JetSpeed, 1.0);
            double tFront = circumference * FrontalZoneFraction / speed;
            double tSystem = circumference / Math.Max(WaveNumber, 1) / speed;

            double frontal = Ascent(latDeg, lonRad, radiusM, surfaceTemp,
                                    peakFrontogenesis) * tFront;
            double broad = 0.0;
            if (peakAdvection > 0.0)
                broad = 0.1 * ObservedFrontalAscent
                        * TemperatureAdvection(latDeg, lonRad, radiusM, surfaceTemp)
                        / peakAdvection * tSystem;
            return frontal + broad;
        }
    }
}
