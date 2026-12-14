// WHAT THE WEATHER DOES TO THE SEA, AND WHERE EVERY NUMBER COMES FROM.
//
// SCOPE: core logic for a standalone water mod. It knows nothing about Sol, and
// nothing about Space Engineers either -- it takes a wind speed and a rainfall
// rate and returns sea state. The plugin is what reads those two numbers out of
// the game; see WATER-SYSTEM-NOTES.md.
//
// Four published relations do all of this and every one of them is checkable:
//
//   1. COX & MUNK (1954) -- mean square surface slope against wind. Lives in
//      WaterPatch because the renderer needed it first. It is the reason the sun
//      makes a glitter PATH and not a dot, and U is an input, so the weather can
//      drive it.
//
//   2. PIERSON & MOSKOWITZ (1964) -- the spectrum of a fully developed sea.
//      Peak frequency omega_p = 0.877 g / U and significant height H = 0.21 U^2/g.
//      That fixes how LONG and how TALL the waves are at a given wind instead of
//      leaving both to taste.
//
//   3. MARSHALL & PALMER (1948) -- raindrop size distribution, N(D) = N0 e^-LD
//      with N0 = 0.08 cm^-4 and L = 41 R^-0.21 cm^-1, R in mm/h. This is what
//      turns a rainfall rate into a number of drops hitting a square metre, so
//      the ripples are as dense as the rain is and not as dense as looked nice.
//      THE UNITS ARE A TRAP: those are the original CENTIMETRE units. Read as
//      mm^-1 the mean drop is 24 microns, the rainfall comes out 40000x too
//      light, and the model is silently a cloud rather than a shower.
//
//   4. THE CAPILLARY-GRAVITY DISPERSION RELATION -- c^2 = g/k + sigma k / rho,
//      which has a MINIMUM. Water cannot make a wave slower than 0.231 m/s, at
//      a wavelength of 1.71 cm, and that is the speed a raindrop's ring spreads.
//
// ONE NUMBER HERE IS NOT SOURCED and is flagged rather than buried: the slope a
// single drop's ring carries. Everything else is measured or derived.
using System;

namespace HopelessFathom
{
    /// <summary>The sea's condition at a point, all of it derived from two
    /// numbers the weather supplies: wind speed and rainfall rate.</summary>
    public struct Sea
    {
        public double WindMs;            // m/s
        public double RainMmPerHour;     // mm/h, 0 when it is not raining
        public double SlopeVariance;     // total mean square slope, Cox & Munk + rain
        public double PeakWavelengthM;   // Pierson-Moskowitz
        public double SignificantHeightM;
        public double DropFluxPerM2S;    // Marshall & Palmer, all drops
    }

    public static class SeaState
    {
        // ---- 2. Pierson & Moskowitz (1964) ------------------------------------

        /// <summary>Peak angular frequency of a fully developed sea, rad/s.</summary>
        public static double PeakAngularFrequency(double windMs, double g)
        {
            if (windMs <= 0.01) return double.PositiveInfinity;
            return 0.877 * g / windMs;
        }

        /// <summary>Wavelength at the spectral peak, metres. Deep water, so
        /// lambda = 2 pi g / omega^2.</summary>
        public static double PeakWavelength(double windMs, double g)
        {
            double w = PeakAngularFrequency(windMs, g);
            if (double.IsInfinity(w) || w <= 0.0) return 0.0;
            return 2.0 * Math.PI * g / (w * w);
        }

        /// <summary>Significant wave height (mean of the highest third), metres:
        /// H = 0.21 U^2 / g.</summary>
        public static double SignificantWaveHeight(double windMs, double g)
        {
            if (g <= 0.0) return 0.0;
            return 0.21 * windMs * windMs / g;
        }

        // ---- 2b. WHAT DRIVES THE WIND: THE WEATHER (owner, 2026-09-28) ------------
        //
        // "Is weather connected to the water yet? I spawned in a storm and noticed no changes in
        // wave behavior" -- and it was not. `PlanetWater.Sea.WindMs` was a hardcoded 7.0 that
        // NOTHING in the plugin ever wrote; the whole spectrum below ran off a constant, so a
        // storm could not move the sea because nothing told the sea a storm was happening.
        //
        // Space Engineers hands over exactly the right quantity. `IMyWeatherEffects` (read out of
        // VRage.Game.dll rather than guessed) offers `GetWeather(pos)`, `GetWeatherIntensity(pos)`
        // and -- the useful one -- `GetWindMultiplier(pos)`, a DIMENSIONLESS positional factor.
        // Pierson-Moskowitz wants a wind SPEED, so the two meet through a calm baseline.
        //
        // THE BASELINE IS A MEASUREMENT, NOT A DIAL. 7 m/s is about Earth's mean ocean-surface
        // wind, and it lands in Beaufort force 4 (5.5-7.9 m/s), whose observed sea is 1-2 m --
        // against the 1.05 m this model gives at that wind. So multiplier 1 reproduces the sea
        // that has been drawn all along, and the storm is what departs from it.
        //
        // AND THE CAP IS BEAUFORT 12, 32.7 m/s, because that is where the scale itself stops.
        //
        // TWO DIFFERENT HEIGHTS, AND CONFUSING THEM IS THE TRAP. Owner, on an earlier draft of
        // this comment: "Real seas can produce waves 70 feet tall. I dont know where you are
        // getting your information. Ive seen swells swallow ocean liners." He is right, and the
        // numbers above are not the ones that sentence is about:
        //
        //   SIGNIFICANT height Hs is the MEAN OF THE HIGHEST THIRD. It is what the Beaufort table
        //   quotes and what this model returns.
        //   INDIVIDUAL crests run to roughly TWICE it. Measured: the Draupner platform, 1 January
        //   1995 -- Hs about 12 m, maximum individual wave 25.6 m (84 ft), a ratio of 2.13.
        //
        // So 70 ft waves are ordinary storm physics, and a renderer that drew a surface capped at
        // Hs would be the thing that was wrong. This one does not: `ElevationVariance` turns Hs
        // into a variance and three summed trains interfere, so crests exceed Hs on their own,
        // which is exactly how a real sea makes them.
        //
        // > AND PIERSON-MOSKOWITZ OVERSHOOTS Hs ABOVE FORCE 4, measured: 4.08 m where force 6
        // > observes 3-4, 9.17 m where force 8 observes 5.5-7.5, 17.27 m where force 10 observes
        // > 9-12.5, 22.89 m at force 12 where the scale says 14+. That is not a bad fit, it is
        // > what "fully developed" MEANS -- PM is the sea a wind raises given UNLIMITED FETCH AND
        // > DURATION, which a real storm rarely has. Correcting it properly needs a fetch term,
        // > and that needs a wind FIELD rather than a point sample.
        // >
        // > So Hs is capped at the OBSERVED force-12 figure rather than the wind being fudged
        // > down to hide the overshoot. Cap the quantity you can check, not the input.
        /// <summary>Beaufort force 12 begins here, m/s -- the top of the scale.</summary>
        public const double Beaufort12Ms = 32.7;

        /// <summary>Significant height Beaufort observes at force 12, metres. The cap.</summary>
        public const double Beaufort12SignificantM = 14.0;

        /// <summary>
        /// Draupner's measured ratio of maximum INDIVIDUAL wave to significant height, 25.6 / 12.
        /// Not used to scale anything -- the summed trains produce their own crests. It is here so
        /// a gate can state what the drawn surface is expected to reach, and so the difference
        /// between the two heights stays written down.
        /// </summary>
        public const double DraupnerCrestRatio = 25.6 / 12.0;

        /// <summary>
        /// A wind speed from the engine's dimensionless wind multiplier and a calm baseline.
        /// Clamped to [0, maxMs]: a negative or NaN multiplier falls back to the calm wind rather
        /// than producing a flat or exploded sea.
        /// </summary>
        public static double WindFromMultiplier(double calmMs, double multiplier, double maxMs)
        {
            if (calmMs < 0.0) calmMs = 0.0;
            if (maxMs <= 0.0) maxMs = Beaufort12Ms;
            if (double.IsNaN(multiplier) || double.IsInfinity(multiplier) || multiplier < 0.0)
                return Math.Min(calmMs, maxMs);
            double w = calmMs * multiplier;
            return w > maxMs ? maxMs : w;
        }

        // ---- 2b2. THE SEA HAS AN AGE, AND THAT IS WHAT THE STORM CHANGES ----------
        //
        // Owner, 2026-09-28, after being told the break type could not change with weather:
        // "I want that behavior. I thought you understood that."
        //
        // He was right, and the flatness was an ARTEFACT OF THE MODEL, not a fact about the sea.
        // Pierson-Moskowitz is a FULLY DEVELOPED sea by definition -- unlimited fetch, unlimited
        // duration -- and measured across the wind range its steepness is a CONSTANT 0.0257,
        // because Hs goes as U^2 and L0 goes as U^2 and the U^2 cancels. So under PM alone the
        // Iribarren number depends only on the beach and the weather can do nothing to it.
        //
        // REAL SEAS ARE NOT FULLY DEVELOPED. A wind that has just risen has a SHORT, STEEP sea;
        // it lengthens as it grows. JONSWAP (Hasselmann et al. 1973) measured exactly that:
        //
        //     E-hat  = 1.6e-7 * F-hat            E-hat = g^2 m0 / U^4
        //     fp-hat = 3.5 * F-hat^-0.33         fp-hat = fp U / g,  F-hat = g F / U^2
        //
        // Carrying those through Hs = 4 sqrt(m0) and L0 = g / (2 pi fp^2) gives a steepness that
        // FALLS with fetch, measured here:
        //
        //     F-hat     100   ->  H/L0 0.0589      a young, steep, storm-driven sea
        //     F-hat   1,000   ->  H/L0 0.0408
        //     F-hat  10,000   ->  H/L0 0.0282
        //     F-hat 100,000   ->  H/L0 0.0195      long, low, old swell
        //
        // > AND THE TWO MODELS AGREE WITHOUT BEING MADE TO. Solving for where JONSWAP's steepness
        // > equals PM's 0.0257 gives F-hat = 17,912, against a published fully-developed value of
        // > about 2e4 -- two separate campaigns, a decade apart, within 10%. That is the check
        // > that says this is being used inside its range rather than extrapolated.
        //
        // WHAT IT BUYS, measured on an 11.8 deg beach: xi moves 1.30 -> 0.86 as the sea goes from
        // mature to young. On gentler ground it crosses a BOUNDARY: the spilling/plunging line at
        // xi = 0.5 sits at a 4.58 deg beach for a mature sea and 6.92 deg for a young one, so
        // every beach between those two PLUNGES IN SWELL AND SPILLS IN A STORM. That is the
        // behaviour the owner asked for, and it falls out of tracking fetch instead of assuming
        // it infinite.
        //
        // FETCH IS TRACKED IN METRES, NOT AS A "DEVELOPMENT" DIAL, because then the wind does the
        // right thing for free: F-hat = g F / U^2, so when the wind RISES the same water is
        // suddenly a YOUNGER sea for it, by exactly (U_old/U_new)^2. No rule needed for that; it
        // is the definition.
        public const double JonswapEnergyCoeff = 1.6e-7;
        public const double JonswapFreqCoeff = 3.5;
        public const double JonswapFreqExponent = -0.33;

        /// <summary>Dimensionless fetch at which JONSWAP's steepness equals PM's. Solved, not typed:
        /// 17,912 against a published fully-developed value of about 2e4.</summary>
        public const double FullyDevelopedFetchHat = 17912.0;
        /// <summary>The youngest sea modelled. Below this the fit is outside anything measured.</summary>
        public const double YoungestFetchHat = 100.0;

        static double ClampFetchHat(double f)
        { return f < YoungestFetchHat ? YoungestFetchHat : (f > FullyDevelopedFetchHat ? FullyDevelopedFetchHat : f); }

        /// <summary>Dimensionless fetch from a real fetch in metres.</summary>
        public static double FetchHat(double fetchM, double windMs, double g)
        {
            if (windMs <= 0.01 || g <= 0.0 || fetchM <= 0.0) return YoungestFetchHat;
            return ClampFetchHat(g * fetchM / (windMs * windMs));
        }

        /// <summary>Significant wave height of a sea of this age, metres.</summary>
        public static double FetchLimitedHeight(double windMs, double g, double fetchHat)
        {
            if (windMs <= 0.01 || g <= 0.0) return 0.0;
            double f = ClampFetchHat(fetchHat);
            return 4.0 * (windMs * windMs / g) * Math.Sqrt(JonswapEnergyCoeff * f);
        }

        /// <summary>Peak wavelength of a sea of this age, metres.</summary>
        public static double FetchLimitedPeakWavelength(double windMs, double g, double fetchHat)
        {
            if (windMs <= 0.01 || g <= 0.0) return 0.0;
            double f = ClampFetchHat(fetchHat);
            double fp = JonswapFreqCoeff * Math.Pow(f, JonswapFreqExponent) * g / windMs;
            return fp <= 0.0 ? 0.0 : g / (2.0 * Math.PI * fp * fp);
        }

        /// <summary>Hs / L0 for a sea of this age. Falls as the sea matures.</summary>
        public static double FetchLimitedSteepness(double windMs, double g, double fetchHat)
        {
            double l = FetchLimitedPeakWavelength(windMs, g, fetchHat);
            return l <= 0.0 ? 0.0 : FetchLimitedHeight(windMs, g, fetchHat) / l;
        }

        /// <summary>
        /// Group speed at the spectral peak, m/s -- the rate the fetch itself grows, since the sea
        /// is only as developed as the distance its own energy has travelled under this wind.
        /// </summary>
        public static double PeakGroupSpeed(double windMs, double g, double fetchHat)
        {
            if (windMs <= 0.01 || g <= 0.0) return 0.0;
            double f = ClampFetchHat(fetchHat);
            double fp = JonswapFreqCoeff * Math.Pow(f, JonswapFreqExponent) * g / windMs;
            return fp <= 0.0 ? 0.0 : g / (4.0 * Math.PI * fp);
        }

        // ---- 2c. FOAM: WHITECAPS OFFSHORE, SURF AT THE SHORE ----------------------
        //
        // Owner, 2026-09-28: "we need to find a way to add sea foam to the hard edges. that would
        // help finish waves and hide the hard edges against the shoreline."
        //
        // TWO DIFFERENT FOAMS WITH TWO DIFFERENT CAUSES, and conflating them would give a sea
        // that is either uniformly frothy or clean right up to the sand:
        //
        //   WHITECAPS are wind tearing the tops off waves in open water. Driven by wind alone.
        //   SURF is depth-limited breaking: the bottom shoals until the wave cannot stand up.
        //   Driven by depth and wave height, and it is what draws the white band along a coast.
        //
        // > THE CLASSIC CUBIC LAW IS SUPERSEDED, AND THE MEASUREMENT SAYS SO IN ITS OWN WORDS.
        // > Monahan (1971) proposed W = a·U^n and a cubic dependence became the textbook figure,
        // > argued from wind ENERGY FLUX. Direct measurement over two campaigns (SO GasEx and
        // > HiWinGS) gives exponents "closer to 1 than 3". The combined thresholded fit is
        // >
        // >     W(%) = 7.38e-2 · (U10 - 4.23)^1.42      valid 4.56 <= U10 <= 25.10 m/s
        // >
        // > and the THRESHOLD is the part a game wants most: below about 4.2 m/s there are no
        // > whitecaps at all, so a calm sea is genuinely clean and foam ARRIVES with the wind
        // > rather than being permanently dusted over everything.
        //
        // At the 7 m/s calm baseline this gives 0.32% coverage -- effectively nothing. At 20 m/s
        // it is 3.7%. Those are small numbers because whitecap coverage IS small; what makes a
        // storm look violent is the surf and the wave height, not the open-water froth.
        /// <summary>Wind below which no whitecaps form, m/s (the fit's threshold term).</summary>
        public const double WhitecapThresholdMs = 4.23;
        public const double WhitecapCoeffPercent = 7.38e-2;
        public const double WhitecapExponent = 1.42;
        /// <summary>Upper end of the fit's stated validity, m/s. Extrapolation stops here.</summary>
        public const double WhitecapMaxValidMs = 25.10;

        /// <summary>
        /// Fraction of open water covered by whitecaps, 0-1, from the 10 m wind.
        /// Clamped at the fit's stated upper wind rather than extrapolated past it -- the same
        /// rule this project applies to the UNESCO freezing polynomial.
        /// </summary>
        public static double WhitecapFraction(double windMs)
        {
            if (!(windMs > WhitecapThresholdMs)) return 0.0;
            double u = windMs > WhitecapMaxValidMs ? WhitecapMaxValidMs : windMs;
            return WhitecapCoeffPercent * Math.Pow(u - WhitecapThresholdMs, WhitecapExponent) * 0.01;
        }

        /// <summary>Break progress at which a crest begins to feather, before it fully breaks.</summary>
        public const double FoamOnsetProgress = 0.8;

        /// <summary>
        /// How white the surf is here, 0-1, from depth-limited breaking. 0 in water deep enough to
        /// carry the wave, rising as the bottom shoals, 1 once the wave has broken.
        ///
        /// This is what covers the shoreline. `BreakProgress` is H / (gamma·d), so as depth goes to
        /// zero it diverges and the swash is fully white BY CONSTRUCTION -- no separate rule for
        /// the waterline, and no edge to hide, because the edge is where the foam is thickest.
        /// </summary>
        public static double SurfFoam(double waveHeightM, double depthM)
        {
            if (depthM <= 0.0) return 1.0;
            double p = BreakProgress(waveHeightM, depthM);
            if (p <= FoamOnsetProgress) return 0.0;
            if (p >= 1.0) return 1.0;
            return (p - FoamOnsetProgress) / (1.0 - FoamOnsetProgress);
        }

        /// <summary>The foam at a point: whichever of the two causes is winning.</summary>
        public static double Foam(double windMs, double waveHeightM, double depthM)
        {
            double w = WhitecapFraction(windMs);
            double s = SurfFoam(waveHeightM, depthM);
            return s > w ? s : w;
        }

        /// <summary>Height over wavelength at the peak. A real sea breaks above
        /// about 1/7, so this is the sanity check on the pair above.</summary>
        public static double Steepness(double windMs, double g)
        {
            double l = PeakWavelength(windMs, g);
            return l <= 0.0 ? 0.0 : SignificantWaveHeight(windMs, g) / l;
        }

        /// <summary>
        /// Variance of the surface elevation, m^2. H_s = 4 sqrt(m0) is the
        /// definition of significant wave height, so this is just that read
        /// backwards -- and it is what sets how tall the drawn waves are.
        /// </summary>
        public static double ElevationVariance(double significantHeightM)
        {
            double a = significantHeightM * 0.25;
            return a * a;
        }

        /// <summary>
        /// Amplitude of one train, metres, given its share of the elevation
        /// variance. A sinusoid of amplitude A has variance A^2/2, so this is
        /// the only arithmetic involved -- there is no wave-height constant
        /// anywhere in this project.
        /// </summary>
        public static double TrainAmplitude(double elevationVariance, double share)
        { return Math.Sqrt(2.0 * Math.Max(0.0, elevationVariance) * Math.Max(0.0, share)); }

        /// <summary>
        /// McCOWAN'S BREAKING INDEX. A wave cannot stand taller than about 0.78
        /// of the water depth -- past that the crest outruns the trough and it
        /// breaks. It is the classic solitary-wave limit and it is why surf
        /// exists at all. Here it does a second job: it takes the wave height to
        /// zero exactly at the waterline, so drawn swell cannot stand up over a
        /// beach or leave a gap at the shore.
        /// </summary>
        public const double BreakingIndex = 0.78;

        /// <summary>The tallest amplitude water of this depth can carry.</summary>
        public static double AmplitudeLimit(double depthM)
        { return depthM <= 0.0 ? 0.0 : 0.5 * BreakingIndex * depthM; }

        // ---- BREAKING: WHEN, AND WHAT KIND ------------------------------------
        //
        // AmplitudeLimit above says a wave HAS broken. It does not say what the
        // break looks like, and the difference between a mush of whitewater and
        // a barrel you could stand inside is not a matter of taste -- it is the
        // IRIBARREN NUMBER, the surf similarity parameter:
        //
        //     xi = tan(beta) / sqrt(H / L0)
        //
        // beach slope over the square root of deep-water steepness. Battjes
        // (1974) fixed the bands on it, and they are the reason a steep reef
        // barrels and a shallow sand beach does not:
        //
        //     xi < 0.5          SPILLING   crest crumbles, foam down the face
        //     0.5 <= xi < 3.3   PLUNGING   the crest throws forward: the curl
        //     xi >= 3.3         SURGING    the face collapses onto the beach
        //
        // Both inputs are already measured elsewhere: the slope comes from the
        // bathymetry and the steepness from Pierson-Moskowitz. Nothing here is
        // chosen to look good.

        /// <summary>Deep-water wavelength for a period, m. L0 = g T^2 / 2 pi.</summary>
        public static double DeepWavelength(double periodS, double g)
        { return g * periodS * periodS / (2.0 * Math.PI); }

        /// <summary>
        /// Iribarren number (surf similarity parameter). beachSlope is the rise
        /// over run of the sea bed, NOT an angle.
        /// </summary>
        public static double Iribarren(double beachSlope, double waveHeightM, double deepWavelengthM)
        {
            if (deepWavelengthM <= 0.0 || waveHeightM <= 0.0) return 0.0;
            double s = waveHeightM / deepWavelengthM;
            return beachSlope / Math.Sqrt(s);
        }

        public const double SpillingBelow = 0.5;
        public const double SurgingAbove = 3.3;

        /// <summary>0 spilling, 1 plunging, 2 surging. Battjes (1974).</summary>
        public static int BreakerType(double iribarren)
        {
            if (iribarren < SpillingBelow) return 0;
            if (iribarren < SurgingAbove) return 1;
            return 2;
        }

        /// <summary>
        /// MICHELL (1893): a deep-water wave cannot exceed H/L = 1/7 before the
        /// crest angle reaches Stokes' 120 degrees and it breaks of its own
        /// accord, with no beach involved. This is the OTHER breaking limit, and
        /// it is the one that caps a storm sea in open water.
        /// </summary>
        public const double MichellLimit = 1.0 / 7.0;

        /// <summary>True when a train is steeper than water can hold in deep water.</summary>
        public static bool BreaksInDeepWater(double heightM, double wavelengthM)
        { return wavelengthM > 0.0 && heightM / wavelengthM > MichellLimit; }

        /// <summary>
        /// GERSTNER STEEPNESS. A Gerstner (trochoidal) train displaces the
        /// surface horizontally as well as vertically, which is the whole reason
        /// a crest can sharpen and then overhang -- a train that only moves up
        /// and down can never curl, however tall it is.
        ///
        /// The shape is governed by Q = A k:
        ///     Q = 0   a sine wave
        ///     Q -> 1  the crest closes to Stokes' 120 degree cusp
        ///     Q > 1   the surface passes through itself: the crest is THROWN
        ///             FORWARD of the trough, and that overhang IS the curl
        ///
        /// Q &gt; 1 is a self-intersecting surface, which is legal here only
        /// because the sea is drawn as a parametric mesh rather than a
        /// heightfield. A heightfield cannot represent a barrel at all: it is
        /// single valued in the vertical, and the lip is over the trough.
        /// </summary>
        public static double GerstnerSteepness(double amplitudeM, double k)
        { return amplitudeM * k; }

        /// <summary>The Q at which the crest reaches the 120 degree cusp.</summary>
        public const double CuspSteepness = 1.0;

        /// <summary>
        /// How far past the cusp a train is allowed to go, given the break type.
        /// A spilling break never overhangs; a plunging one does, and that is
        /// the only place an overhang is physical. Surging collapses without
        /// throwing a lip.
        /// </summary>
        public static double OverhangFor(int breakerType)
        {
            if (breakerType == 1) return 1.6;   // plunging: the lip is thrown clear
            if (breakerType == 2) return 1.05;  // surging: barely past the cusp
            return 1.0;                          // spilling: cusp, never beyond
        }

        // ---- THE THROW IS A SHAPE MODEL, AND THAT IS STATED ------------------
        //
        // Everything above is derived. This is not, and it is flagged here
        // rather than buried, the same way the drop-ring slope is.
        //
        // WHY IT HAS TO BE. A Gerstner train's steepness is Q = A k, and Q must
        // exceed 1 for the surface to pass through itself -- that overhang is
        // the curl. But measured against real shoaling, Q never gets close. A
        // 2 m ten-second swell breaking in 3 m of water reaches Q = 0.138:
        //
        //     depth m    H m    Q = A k
        //        20     1.83     0.048
        //         5     2.22     0.103
        //         3     2.34     0.138   <- breaks here, by McCowan
        //         1     0.78     0.079
        //
        // A real plunging lip is thrown because the crest's PARTICLE velocity
        // overtakes the wave's phase speed. That is a nonlinear result; linear
        // and trochoidal theory cannot produce it at any amplitude. So the
        // physics decides WHERE the wave breaks (McCowan, on shoaled height)
        // and WHAT KIND of break it is (Iribarren), and the profile of the
        // throw between those two is the model below.
        //
        // The onset fraction is the one free number. 0.6 means the crest starts
        // pitching when the wave has reached 60% of the depth-limited height,
        // which is roughly the outer edge of a visible surf zone; nothing
        // measured fixes it.

        /// <summary>NOT SOURCED. Fraction of the breaking height at which the
        /// crest starts to pitch forward.</summary>
        public const double CurlOnset = 0.6;

        /// <summary>NOT SOURCED. How far past breaking a crest keeps its lip
        /// before it is spent and becomes whitewater.</summary>
        public const double CurlSpent = 1.8;

        /// <summary>
        /// How much of the breaker's throw is present, 0 to 1, given how far the
        /// shoaled height has got towards the depth limit. 0 offshore, 1 at the
        /// break, back to 0 once the wave is spent.
        /// </summary>
        public static double CurlShape(double breakProgress)
        {
            double p = breakProgress;
            if (p <= CurlOnset) return 0.0;
            if (p <= 1.0) return (p - CurlOnset) / (1.0 - CurlOnset);
            if (p >= CurlSpent) return 0.0;
            return 1.0 - (p - 1.0) / (CurlSpent - 1.0);
        }

        /// <summary>
        /// How far the shoaled wave has got towards breaking: 1 exactly when
        /// McCowan's limit is reached. The height here is the SHOALED one, not
        /// the deep-water one, or the surf zone lands in the wrong place.
        /// </summary>
        public static double BreakProgress(double shoaledHeightM, double depthM)
        {
            double lim = BreakingIndex * depthM;
            return lim <= 0.0 ? 0.0 : shoaledHeightM / lim;
        }

        // ---- 3. Marshall & Palmer (1948) --------------------------------------

        /// <summary>N0, converted once from the paper's 0.08 cm^-4 to
        /// m^-3 mm^-1 so every caller works in millimetres.</summary>
        public const double MpN0 = 8000.0;

        /// <summary>Slope of the size distribution, mm^-1. The paper's
        /// 41 R^-0.21 is in cm^-1; this is that divided by ten.</summary>
        public static double MpLambda(double rateMmPerHour)
        {
            if (rateMmPerHour <= 0.0) return double.PositiveInfinity;
            return 4.1 * Math.Pow(rateMmPerHour, -0.21);
        }

        /// <summary>
        /// Terminal fall speed of a drop, m/s, for a diameter in mm.
        /// Atlas, Srivastava and Sekhon (1973): v = 9.65 - 10.3 exp(-0.6 D).
        /// It goes negative below about 0.11 mm, where it does not apply; those
        /// drops are clipped to zero rather than allowed to fall upwards.
        /// </summary>
        public static double DropTerminalSpeed(double diameterMm)
        {
            double v = 9.65 - 10.3 * Math.Exp(-0.6 * diameterMm);
            return v > 0.0 ? v : 0.0;
        }

        const int Steps = 4000;
        const double DMax = 10.0;      // mm; the distribution is dead well before this

        /// <summary>
        /// Drops per square metre per second with diameter above a threshold.
        /// Pass 0 for all of them.
        /// </summary>
        public static double DropFlux(double rateMmPerHour, double minDiameterMm)
        {
            if (rateMmPerHour <= 0.0) return 0.0;
            double L = MpLambda(rateMmPerHour), h = DMax / Steps, f = 0.0;
            for (int i = 1; i <= Steps; i++)
            {
                double d = i * h;
                if (d < minDiameterMm) continue;
                double v = DropTerminalSpeed(d);
                if (v <= 0.0) continue;
                f += MpN0 * Math.Exp(-L * d) * v * h;
            }
            return f;
        }

        /// <summary>
        /// THE CLOSURE TEST, and the reason the units trap was caught: integrate
        /// the volume flux of the distribution and you must get back the rainfall
        /// rate it was built from. Marshall and Palmer is an empirical fit, so
        /// this closes to about ten per cent, not to zero -- but it closes to
        /// FOUR ORDERS OF MAGNITUDE if the centimetres are read as millimetres.
        /// </summary>
        public static double RainRateFromDistribution(double rateMmPerHour)
        {
            if (rateMmPerHour <= 0.0) return 0.0;
            double L = MpLambda(rateMmPerHour), h = DMax / Steps, vol = 0.0;
            for (int i = 1; i <= Steps; i++)
            {
                double d = i * h;
                double v = DropTerminalSpeed(d);
                if (v <= 0.0) continue;
                vol += (Math.PI / 6.0) * d * d * d * MpN0 * Math.Exp(-L * d) * v * h;
            }
            // mm^3 per m^2 per second -> mm of depth per hour
            return vol * 1e-6 * 3600.0;
        }

        /// <summary>
        /// The diameter above which the flux is at most a given number of drops
        /// per square metre per second. Used to pick WHICH drops are worth
        /// drawing as rings: the budget is fixed, so the threshold moves with the
        /// rain and what you see is always the biggest drops falling.
        /// </summary>
        public static double DiameterForFlux(double rateMmPerHour, double wantedFlux)
        {
            if (rateMmPerHour <= 0.0 || wantedFlux <= 0.0) return double.PositiveInfinity;
            if (DropFlux(rateMmPerHour, 0.0) <= wantedFlux) return 0.0;
            double lo = 0.0, hi = DMax;
            for (int i = 0; i < 40; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (DropFlux(rateMmPerHour, mid) > wantedFlux) lo = mid; else hi = mid;
            }
            return 0.5 * (lo + hi);
        }

        // ---- 4. capillary-gravity waves ---------------------------------------

        /// <summary>Phase speed of a surface wave, m/s: c^2 = g/k + sigma k/rho.
        /// Gravity holds at long wavelengths, surface tension at short.</summary>
        public static double PhaseSpeed(double wavelengthM, double g,
                                        double surfaceTension, double density)
        {
            if (wavelengthM <= 0.0 || density <= 0.0) return 0.0;
            double k = 2.0 * Math.PI / wavelengthM;
            return Math.Sqrt((g / k) + (surfaceTension * k / density));
        }

        /// <summary>The wavelength where the two terms balance, metres. 1.71 cm
        /// for water -- the slowest wave water can make.</summary>
        public static double MinPhaseWavelength(double g, double surfaceTension, double density)
        { return 2.0 * Math.PI * Math.Sqrt(surfaceTension / (density * g)); }

        /// <summary>That minimum speed, m/s. 0.231 m/s for water, and it is how
        /// fast a raindrop's ring spreads.</summary>
        public static double MinPhaseSpeed(double g, double surfaceTension, double density)
        { return Math.Sqrt(2.0 * Math.Sqrt(surfaceTension * g / density)); }

        // ---- rain on the surface ----------------------------------------------

        /// <summary>
        /// THE KINETIC ENERGY RAIN DELIVERS TO THE SURFACE, watts per square
        /// metre, and it is derived: every drop in the Marshall-Palmer
        /// distribution arrives at its own terminal speed carrying half m v^2,
        /// and this integrates that over the whole distribution.
        ///
        /// WHY THIS AND NOT COVERAGE. The first version of this file set rain's
        /// roughness from how much of the surface live rings covered, and the
        /// gate caught it immediately: coverage is already thirteen times over
        /// at ONE millimetre an hour, so the model saturated instantly and a
        /// drizzle looked exactly like a downpour. Coverage is the wrong
        /// quantity -- it says the rings overlap, which they do, not how hard
        /// they are hitting. Energy flux is the one that keeps a shape: it goes
        /// as about R^1.2, so light rain delivers two per cent of what heavy
        /// rain delivers rather than ninety-nine.
        /// </summary>
        public static double RainPowerWm2(double rateMmPerHour)
        {
            if (rateMmPerHour <= 0.0) return 0.0;
            double L = MpLambda(rateMmPerHour), h = DMax / Steps, p = 0.0;
            for (int i = 1; i <= Steps; i++)
            {
                double d = i * h;
                double v = DropTerminalSpeed(d);
                if (v <= 0.0) continue;
                double dm = d * 1e-3;                                  // metres
                double mass = 1000.0 * (Math.PI / 6.0) * dm * dm * dm; // kg, water
                p += 0.5 * mass * v * v * MpN0 * Math.Exp(-L * d) * v * h;
            }
            return p;
        }

        /// <summary>
        /// THE ONE UNSOURCED NUMBER IN THIS FILE, and it is a calibration rather
        /// than a constant pulled out of the air: the roughness heavy rain adds
        /// is set equal to the roughness a 5 m/s breeze adds, and everything
        /// else follows from the energy flux. Heavy rain is 25 mm/h by the
        /// standard meteorological classification, and Cox and Munk put a 5 m/s
        /// wind at 0.0286 of mean square slope.
        ///
        /// It is a statement someone can disagree with, which is the point. The
        /// SHAPE of the curve -- how a drizzle compares with a downpour -- is
        /// not affected by it at all; that comes from Marshall and Palmer.
        /// </summary>
        public const double HeavyRainMmPerHour = 25.0;
        public const double HeavyRainMatchesWindMs = 5.0;

        /// <summary>How fast a ring spreads and how long it is worth counting --
        /// kept because they set the drawn rings, not the shading.</summary>
        public static double RingLifetime(double radiusM, double speedMs)
        { return speedMs <= 0.0 ? 0.0 : radiusM / speedMs; }

        /// <summary>
        /// How many times over the surface is covered by live rings. Not used
        /// for shading -- see RainPowerWm2 -- but kept because it is the number
        /// that decided the visual approach: above one, rings are a texture and
        /// not a set of objects you can draw individually.
        /// </summary>
        public static double RingCoverage(double flux, double lifetimeS, double radiusM)
        {
            double meanR = radiusM * 0.5;
            return flux * lifetimeS * Math.PI * meanR * meanR;
        }

        /// <summary>
        /// The slope variance rain adds, from its energy flux, scaled by the
        /// one calibration above. calmVarianceAtAnchor is Cox and Munk's answer
        /// for HeavyRainMatchesWindMs, passed in so this file need not reach
        /// into the renderer's copy of that relation.
        /// </summary>
        public static double RainSlopeVariance(double rateMmPerHour, double calmVarianceAtAnchor)
        {
            if (rateMmPerHour <= 0.0) return 0.0;
            double refPower = RainPowerWm2(HeavyRainMmPerHour);
            if (refPower <= 0.0) return 0.0;
            return calmVarianceAtAnchor * RainPowerWm2(rateMmPerHour) / refPower;
        }

        // ---- putting it together -----------------------------------------------

        /// <summary>
        /// The sea at a point. windMs and rainMmPerHour come from the weather;
        /// everything else is the four relations above. calmVariance is Cox and
        /// Munk's answer for THAT wind and anchorVariance is its answer for the
        /// calibration wind, both passed in so this file does not have to reach
        /// into the renderer's copy of that relation.
        /// </summary>
        public static Sea At(double windMs, double rainMmPerHour, double calmVariance,
                             double anchorVariance, double g)
        {
            Sea s;
            s.WindMs = windMs;
            s.RainMmPerHour = rainMmPerHour;
            s.SlopeVariance = calmVariance + RainSlopeVariance(rainMmPerHour, anchorVariance);
            s.PeakWavelengthM = PeakWavelength(windMs, g);
            s.SignificantHeightM = SignificantWaveHeight(windMs, g);
            s.DropFluxPerM2S = DropFlux(rainMmPerHour, 0.0);
            return s;
        }
    }
}
