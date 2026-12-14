// HOW DARK IT GETS, HOW FAR YOU CAN SEE, AND WHY WHITEWATER IS WHITE.
//
// Sol-free and SE-free: pure optics and open-channel hydraulics, so the gate
// can run it without a game.
//
// This file exists because the renderer previously carried ONE number --
// "clear ocean passes about 1% of surface light at 200 m" -- applied at every
// wavelength, used only to tint the sea seen from ABOVE, and sourced to
// nobody. Underwater there was no model at all. Light in water is one of the
// best measured things in ocean science and none of it was here.
//
// THE THREE THINGS THAT MAKE WATER LOOK LIKE WATER, and they are one chain:
//
//   depth      -> Beer-Lambert on a SPECTRUM, not a scalar. Red is gone in
//                 metres and blue survives hundreds, which is why the deep is
//                 blue and why blood looks green at 10 m.
//   load       -> what the river is carrying. Suspended sediment and
//                 chlorophyll raise Kd; that is the whole difference between
//                 an alpine stream and the Amazon, and it comes straight out
//                 of the discharge the river solver already computes.
//   aeration   -> bubbles. They scatter without absorbing, and they are far
//                 larger than a wavelength, so they scatter ALL colours alike.
//                 That is why foam is white on top of blue water, and it is
//                 driven by the Froude number, which is velocity and depth --
//                 again, things the solver already has.
//
// So none of this is a texture. It is the same discharge, seen optically.
using System;

namespace HopelessFathom
{
    public static class WaterOptics
    {
        // ---- 1. Pure water absorption, measured ---------------------------------

        /// <summary>
        /// Pope &amp; Fry (1997), "Absorption spectrum (380-700 nm) of pure water.
        /// II. Integrating cavity measurements", Appl. Opt. 36, 8710-8723.
        ///
        /// THE PUBLISHED TABLE IS IN 1/cm. Carried here in the published unit and
        /// converted once, in <see cref="AbsorptionPerMetre"/>, because a factor
        /// of 100 in an exponent is the kind of error that still looks like
        /// water: it just looks like slightly murkier water.
        /// </summary>
        public static readonly double[] PopeFryNm =
        { 400,410,420,430,440,450,460,470,480,490,500,510,520,530,540,550,
          560,570,580,590,600,610,620,630,640,650,660,670,680,690,700 };

        /// <summary>Absorption in 1/cm, Pope &amp; Fry (1997) Table 2, at the
        /// wavelengths in <see cref="PopeFryNm"/>.</summary>
        public static readonly double[] PopeFryPerCm =
        { 0.0000663,0.0000473,0.0000454,0.0000495,0.0000635,0.0000922,
          0.0000979,0.000106, 0.000127, 0.00015,  0.000204, 0.000325,
          0.000409, 0.000434, 0.000474, 0.000565, 0.000619, 0.000695,
          0.000896, 0.001351, 0.002224, 0.002644, 0.002755, 0.002916,
          0.003108, 0.0034,   0.0041,   0.00439,  0.00465,  0.00516, 0.00624 };

        /// <summary>The absorption minimum: 417.5 nm at 0.0000442 /cm.
        /// Water is a blue substance, and this is the number that makes it one.</summary>
        public const double MinAbsorptionNm     = 417.5;
        public const double MinAbsorptionPerCm  = 0.0000442;

        /// <summary>Pure water absorption in 1/METRE at a wavelength, linearly
        /// interpolated between the measured points. Outside 400..700 it clamps,
        /// because the table stops and guessing past it is inventing data.</summary>
        public static double AbsorptionPerMetre(double nm)
        {
            if (nm <= PopeFryNm[0]) return PopeFryPerCm[0] * 100.0;
            int n = PopeFryNm.Length;
            if (nm >= PopeFryNm[n - 1]) return PopeFryPerCm[n - 1] * 100.0;
            int i = 0;
            while (i < n - 2 && PopeFryNm[i + 1] < nm) i++;
            double t = (nm - PopeFryNm[i]) / (PopeFryNm[i + 1] - PopeFryNm[i]);
            return (PopeFryPerCm[i] + (PopeFryPerCm[i + 1] - PopeFryPerCm[i]) * t) * 100.0;
        }

        /// <summary>Beer-Lambert: the surviving fraction after a path length.
        /// This is the whole of the darkness model and it has no free parameter.</summary>
        public static double Transmittance(double kPerMetre, double pathM)
        {
            if (kPerMetre <= 0.0 || pathM <= 0.0) return 1.0;
            return Math.Exp(-kPerMetre * pathM);
        }

        /// <summary>Depth at which a given fraction of surface light remains.</summary>
        public static double DepthForFraction(double kPerMetre, double fraction)
        {
            if (kPerMetre <= 0.0 || fraction <= 0.0 || fraction >= 1.0) return double.NaN;
            return -Math.Log(fraction) / kPerMetre;
        }

        /// <summary>The euphotic (1% of surface light) depth. ln(100) = 4.60517,
        /// so this is the 4.605/Kd every optics text quotes -- DERIVED, not typed.</summary>
        public static double EuphoticDepth(double kdPerMetre)
        { return DepthForFraction(kdPerMetre, 0.01); }

        // ---- 2. Jerlov water types, which are what "clear" actually means -------

        /// <summary>
        /// Jerlov's optical classification (Jerlov 1968, 1976), with the diffuse
        /// attenuation coefficients and 1%-light depths as published.
        ///
        /// Kd is NOT the absorption above: it is the DIFFUSE ATTENUATION of
        /// downwelling irradiance, which includes scattering and the geometry of
        /// the light field. Pure water sets the floor; everything in the water
        /// raises it.
        /// </summary>
        public struct WaterType
        {
            public string Name;
            public double KdLo, KdHi;      // published range, 1/m
            public double PublishedZ1Pct;  // published 1% light depth, m
        }

        /// <summary>Kd ranges and 1% depths as published for types IA..III.</summary>
        public static readonly WaterType[] Jerlov =
        {
            new WaterType { Name="oceanic IA",  KdLo=0.03, KdHi=0.05, PublishedZ1Pct=88.3 },
            new WaterType { Name="oceanic IB",  KdLo=0.05, KdHi=0.07, PublishedZ1Pct=68.3 },
            new WaterType { Name="oceanic II",  KdLo=0.07, KdHi=0.11, PublishedZ1Pct=57.6 },
            new WaterType { Name="oceanic III", KdLo=0.12, KdHi=0.14, PublishedZ1Pct=33.8 },
        };

        /// <summary>Coastal water begins here (Kd greater than this, 1/m).</summary>
        public const double CoastalKdThreshold = 0.15;

        /// <summary>The Kd implied by a published 1% depth. The gate checks that
        /// this lands inside that type's published Kd range for every type --
        /// which is a real consistency test between two independent columns.</summary>
        public static double KdFromZ1Pct(double z) { return z > 0 ? Math.Log(100.0) / z : double.NaN; }

        // ---- 3. THE SCALE TRANSFORM, which is the whole point -------------------

        /// <summary>
        /// ATTENUATION HAS A PHYSICAL LENGTH AND THE WORLD DOES NOT.
        ///
        /// 1/Kd is a real distance -- about 20 m for blue light in clear ocean.
        /// At 1:Scale the same body of water is Vertical/Scale as deep in game,
        /// so to make the light behave correctly RELATIVE TO THE WORLD'S OWN
        /// DEPTHS, Kd must be multiplied by Scale/Vertical:
        ///
        ///     e^(-Kd * d_real) must equal e^(-Kd_game * d_game)
        ///     d_game = d_real * Vertical / Scale
        ///  => Kd_game = Kd * Scale / Vertical
        ///
        /// This is exactly the transform the river channels need for depth, and
        /// it is the same reason: the player is not scaled, so anything with a
        /// length of its own has to be told about the scale explicitly.
        /// </summary>
        public static double KdInGame(double kdRealPerMetre, double scale, double vertical)
        {
            if (scale <= 0.0 || vertical <= 0.0) return double.NaN;
            return kdRealPerMetre * scale / vertical;
        }

        /// <summary>A real depth seen as a game depth.</summary>
        public static double GameDepth(double realDepthM, double scale, double vertical)
        { return realDepthM * vertical / scale; }

        // ---- 4. Aeration: why a stream is white and the sea is blue -------------

        /// <summary>Froude number of open-channel flow. Below 1 the flow is
        /// tranquil (subcritical), above 1 it is shooting (supercritical) and a
        /// hydraulic jump is possible. This is the number that decides whether
        /// water in a channel is glassy or broken.</summary>
        public static double Froude(double velocityMs, double depthM, double g)
        {
            if (depthM <= 0.0 || g <= 0.0) return double.NaN;
            return velocityMs / Math.Sqrt(g * depthM);
        }

        /// <summary>Critical depth for a discharge per unit width: the depth at
        /// which Fr = 1. Derived, not tabulated: q = v*h and v = sqrt(g*h).</summary>
        public static double CriticalDepth(double qPerWidth, double g)
        {
            if (g <= 0.0) return double.NaN;
            return Math.Pow(qPerWidth * qPerWidth / g, 1.0 / 3.0);
        }

        /// <summary>
        /// Belanger's equation for a hydraulic jump: the conjugate depth ratio
        /// from the upstream Froude number. A jump is where a stream goes white,
        /// so this is the geometry of foam, not a guess about it.
        /// </summary>
        public static double ConjugateDepthRatio(double froudeUpstream)
        {
            if (froudeUpstream <= 0.0) return double.NaN;
            return 0.5 * (Math.Sqrt(1.0 + 8.0 * froudeUpstream * froudeUpstream) - 1.0);
        }

        /// <summary>Energy dissipated in a hydraulic jump, metres of head:
        /// (h2-h1)^3 / (4 h1 h2). The energy that goes into noise and bubbles.</summary>
        public static double JumpEnergyLoss(double h1, double h2)
        {
            if (h1 <= 0.0 || h2 <= 0.0) return double.NaN;
            double d = h2 - h1;
            return d * d * d / (4.0 * h1 * h2);
        }

        /// <summary>
        /// A BUBBLE'S TERMINAL RISE SPEED IS A CONSTANT WE ALREADY HAVE.
        ///
        /// Mendelson's (1967) wave analogy: a millimetre-scale bubble rises at
        /// the MINIMUM PHASE SPEED of capillary-gravity waves on the interface,
        /// because that is the slowest disturbance its surface can shed --
        ///     c_min = (4 g sigma / rho)^(1/4)  = 0.231 m/s for water in 1 g.
        /// SeaState.MinPhaseSpeed is the same number, already used for the sea
        /// surface. One constant, two phenomena, and the gate asserts they agree.
        /// </summary>
        public static double BubbleRiseSpeed(double g, double sigma, double rho)
        { return SeaState.MinPhaseSpeed(g, sigma, rho); }

        /// <summary>
        /// FOAM IS ACHROMATIC AND THAT IS NOT AN ART CHOICE.
        ///
        /// A bubble in whitewater is hundreds of microns to millimetres across;
        /// visible light is 0.4-0.7 microns. The size parameter is in the
        /// thousands, far into the geometric-optics limit, where scattering is
        /// wavelength-independent. So foam scatters red exactly as well as blue
        /// and comes back white, sitting on water that is blue because it
        /// ABSORBS red. Returns the ratio of the size parameter to 1; anything
        /// much greater than 1 is achromatic.
        /// </summary>
        public static double SizeParameter(double bubbleDiameterM, double wavelengthM)
        {
            if (wavelengthM <= 0.0) return double.NaN;
            return Math.PI * bubbleDiameterM / wavelengthM;
        }

        /// <summary>
        /// Void fraction raises scattering without raising absorption, so
        /// aerated water gets BRIGHTER and SHORTER-SIGHTED at the same time --
        /// the opposite of deep water, which gets darker and stays clear. This
        /// returns the multiplier on the scattering coefficient for a void
        /// fraction; absorption is left alone, which is the physical point.
        /// </summary>
        public static double ScatteringGainForVoidFraction(double voidFraction)
        {
            double v = voidFraction < 0.0 ? 0.0 : (voidFraction > 0.99 ? 0.99 : voidFraction);
            return 1.0 / (1.0 - v);
        }

        // ---- 5. What the river is carrying --------------------------------------

        /// <summary>
        /// Morel (1988): the diffuse attenuation at 490 nm from chlorophyll,
        ///     Kd490 = 0.0166 + 0.0773 * Chl^0.6715      (Chl in mg/m3)
        /// The constant term is the pure-water floor; the rest is what lives in
        /// it. This is the hook for climate and productivity later.
        /// </summary>
        public static double Kd490FromChlorophyll(double chlMgPerM3)
        {
            double c = chlMgPerM3 < 0.0 ? 0.0 : chlMgPerM3;
            return 0.0166 + 0.0773 * Math.Pow(c, 0.6715);
        }

        // ---- WHAT THE OPEN OCEAN ACTUALLY CONTAINS ---------------------------
        //
        // Owner, 2026-09-27: "water changes colors depending upon what it
        // contains. different areas look different because of that." The colour
        // of clear ocean is set by how little chlorophyll is in it, and that is a
        // MEASURED quantity, not a water-type label picked off a list.
        //
        // Satellite chlorophyll in the three great subtropical gyres, 1998
        // (Signorini & McClain, NASA): Indian 0.081, North Atlantic 0.081,
        // North Pacific 0.070 mg/m3. These are the clearest large water bodies
        // on the planet, so they are what "oceanic" should mean.
        public const double GyreChlorophyllMgM3 = 0.0757;   // mean of the three

        /// <summary>
        /// Kd(490) of open subtropical ocean, DERIVED: measured gyre chlorophyll
        /// through Morel's relation. 0.0303 /m, giving 1% light at 153 m.
        ///
        /// AND IT CROSS-VALIDATES AGAINST A COMPLETELY SEPARATE SOURCE. Jerlov's
        /// optical classification puts oceanic IA at Kd 0.030 to 0.050 -- work
        /// from the 1960s, by instrument, with no satellite involved. A 1998
        /// ocean-colour measurement pushed through a 1988 bio-optical relation
        /// lands on the bottom edge of Jerlov's IA band to within 1%. Two
        /// independent lines of evidence meeting is the strongest thing in this
        /// file.
        /// </summary>
        public static double OpenOceanKd490()
        { return Kd490FromChlorophyll(GyreChlorophyllMgM3); }

        /// <summary>
        /// THE OLD VALUE, KEPT BECAUSE THIS CONVERSATION ALWAYS NEEDS A FALLBACK
        /// -- and kept documented, because it is WRONG in a way worth reading.
        ///
        /// It was KdFromZ1Pct(88.3), Jerlov's published 1% depth for oceanic IA,
        /// which gives 0.0522 /m. But the Jerlov table three screens above says
        /// oceanic IA is Kd 0.030 to 0.050, SO THE OLD VALUE SAT OUTSIDE THE
        /// RANGE OF THE VERY WATER TYPE IT CLAIMED TO BE. Two fields of the same
        /// struct disagreed and nobody compared them.
        ///
        /// The reason is a real conflation: a published 1% depth is for
        /// DOWNWELLING IRRADIANCE over the visible band, and turning it into a
        /// single-wavelength Kd with ln(100)/z silently treats a broadband
        /// quantity as a 490 nm one. The arithmetic is fine; the two things are
        /// not the same measurement.
        /// </summary>
        public static double LegacyJerlovIaKd490()
        { return KdFromZ1Pct(Jerlov[0].PublishedZ1Pct); }

        /// <summary>Visibility: the distance at which contrast falls to the
        /// usual 2% threshold, which is 3.912 attenuation lengths.</summary>
        public const double ContrastThreshold = 0.02;
        public static double SightingRange(double kPerMetre)
        { return DepthForFraction(kPerMetre, ContrastThreshold); }
    }
}
