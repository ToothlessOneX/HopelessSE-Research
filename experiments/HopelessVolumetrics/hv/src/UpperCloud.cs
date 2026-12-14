// Cloud that is not attached to the ground.
//
// WHY THIS FILE EXISTS. About forty per cent of the Earth's cloud area is
// above the boundary layer and the model drew none of it. From ISCCP, as a
// percentage of the sky: altocumulus 9.3, altostratus 7.8, nimbostratus 2.1,
// cirrus 13.2, cirrostratus 5.8, deep convection 2.6. Against cumulus 12.5,
// stratocumulus 12.1 and stratus 1.9, which is all this model had.
//
// Cirrus alone is 13.2% of the sky at a mean optical depth of 0.39 - a veil
// that cuts the sun and shows as structure against blue, not a white cloud.
// A planet made only of boundary-layer decks is missing the layer that gives
// Earth's disc most of its texture.
//
// TWO THINGS HAD TO EXIST FIRST, and neither was a detail.
//
// 1. SATURATION OVER ICE. Ice holds vapour less tightly than water, so cold
//    air can be supersaturated with respect to ice while still unsaturated
//    with respect to liquid - at -55 C, 59% relative humidity is already
//    ice-saturated. With only the liquid curve in Thermo there was no way to
//    express that, so there was no high cloud: not because nothing drew it but
//    because nothing could form it.
//
// 2. A CLOUD DRIVEN FROM ABOVE. Radiation.cs supplies it. Lloyd et al. (2020)
//    measure NEGATIVE vertical-velocity skewness in an altocumulus, -0.20 to
//    -0.79, the reverse of surface-driven convection: the cloud top radiates,
//    cools, and the DOWNdrafts are the narrow strong part. An altocumulus
//    cannot be built out of a surface parcel at all.
//
// AND ONE SCALING, STATED PLAINLY. Synoptic.Lift returns metres of ascent -
// an ascent rate times the time the air spends in the system - and on a Space
// Engineers planet it comes out at about 25 m, because the planet is 377 km
// around and the air crosses a whole weather system in a quarter of an hour.
// 25 m of lifting closes a dew-point depression of 0.2 K. Nothing forms.
//
// Earth's weather systems lift air one to three kilometres because the air is
// in them for days. So the lift is scaled by the ratio of Earth's radius to
// this planet's, which is the same as giving the system an Earth-like
// residence time. That is a modelling choice and it is the only one here: the
// weather is Earth's weather, drawn on a small planet. Without it this model
// can have no cloud above the boundary layer on any Space Engineers planet,
// which is a statement about the planet and not about the atmosphere.
using System;

namespace HopelessVolumetrics
{
    /// <summary>A cloud layer with no connection to the surface.</summary>
    public struct UpperDeck
    {
        public double BaseM;          // m above the surface
        public double TopM;
        public double PeakCondensate; // kg/m^3, AT THE TOP for these decks
        public double EffRadiusM;
        public double OpticalDepth;
        public double WaterPath;      // kg/m^2
        public double TopTempC;
        public bool Glaciated;
        public double DepthM { get { return Math.Max(TopM - BaseM, 0.0); } }
        public bool Exists { get { return TopM > BaseM && OpticalDepth > 1e-4; } }
    }

    public static class UpperCloud
    {
        /// <summary>Relative humidity of the upper troposphere, 0..1.
        ///
        /// Separate from FreeTropRh because they are different air. The free
        /// troposphere just above the boundary layer has subsided and is dry;
        /// the upper troposphere in disturbed flow carries the moisture that
        /// makes cirrus, and cirrus is observed over about 37 to 43 per cent of
        /// the time (Mandija et al. 2024).</summary>
        public const double DefaultUpperRh = 0.55;

        /// <summary>Resolution of the lift sweep. 96x48 is the weather map's
        /// own grid.</summary>
        public const int LiftLonSamples = 96;
        public const int LiftLatSamples = 48;

        /// <summary>THE WHOLE UPPER STACK FOR A PLANET, in one place.
        ///
        /// THIS USED TO LIVE IN plugin/Layers.cs AND NOWHERE ELSE, which meant
        /// the harness never had it. tools/Emit.cs emits the defines the
        /// offline renderer compiles with, and it could not reach a method
        /// sitting next to Keen's API - so every frame the harness has ever
        /// rendered came back with HV_MID_BASE and HV_HIGH_BASE at zero and
        /// drew the LOW DECK ALONE.
        ///
        /// That is how the disc whiteness came to be measured, and reported,
        /// against a whole-Earth reference with every cloud type in it: a sky
        /// missing two of its three decks compared with one that had all of
        /// them. The same class of fault as the stale spliced file - the
        /// harness quietly diverging from what ships - and the same remedy:
        /// one source of truth that both read.
        ///
        /// Nothing in here touches the game's API, so there was never a reason
        /// for it to be over there.</summary>
        public static void ForPlanet(Sounding airmass, double planetRadiusM,
                                      double upperRh, out UpperDeck mid,
                                      out UpperDeck high, out double peakLiftM)
        {
            var syn = Synoptic.Earthlike();
            double pk = syn.PeakFrontogenesis(planetRadiusM, airmass.SurfaceTemp);
            double pa = syn.PeakAdvection(planetRadiusM, airmass.SurfaceTemp);
            double raw = 0.0;
            for (int j = 0; j < LiftLatSamples; j++)
            {
                double lat = 90.0 - 180.0 * (j + 0.5) / LiftLatSamples;
                for (int i = 0; i < LiftLonSamples; i++)
                {
                    double v = syn.Lift(lat,
                        2.0 * Math.PI * (i + 0.5) / LiftLonSamples,
                        planetRadiusM, airmass.SurfaceTemp, pk, pa);
                    if (v > raw) raw = v;
                }
            }
            peakLiftM = EarthEquivalentLift(raw, planetRadiusM);
            mid = MidLevel(airmass, peakLiftM);
            high = Cirrus(airmass, peakLiftM, upperRh);
        }

        /// <summary>Earth's mean radius, m. Used for one thing only: scaling
        /// the residence time of a weather system, so a 60 km planet's fronts
        /// lift air the way Earth's do.</summary>
        public const double EarthRadius = 6371000.0;

        /// <summary>Metres of ascent a weather system does, with an Earth-like
        /// residence time. See the file header for why this scaling is here and
        /// what it costs.</summary>
        public static double EarthEquivalentLift(double liftM, double planetRadiusM)
        {
            if (planetRadiusM <= 0.0) return liftM;
            return liftM * (EarthRadius / planetRadiusM);
        }

        /// <summary>How the ascent is distributed with height: a half sine over
        /// the troposphere, peaking in the middle of it.
        ///
        /// NOT a shaping function picked to make the answer come out. Vertical
        /// motion has to VANISH AT THE GROUND, because the ground is a
        /// streamline and air cannot flow through it, and it has to vanish at
        /// the tropopause, because the stratosphere above is too stable to lift
        /// into. Between two zeroes with one maximum, the gravest mode is a
        /// half sine, and the observed synoptic omega field does peak near the
        /// middle of the troposphere.
        ///
        /// THIS IS WHAT MAKES A DECK ELEVATED. With the lift applied uniformly
        /// at every height, 2,650 m of it saturated the air immediately above
        /// the boundary-layer inversion and the model produced a 50 m cloud at
        /// 1,550 m with a top temperature of +14 C. That is not an
        /// altocumulus; it is a correct answer to a different question - a
        /// warm front making low layer cloud. An elevated deck with clear air
        /// beneath it requires the lifting aloft to EXCEED the lifting below,
        /// and the only reason it does is that the ground is in the way.</summary>
        public static double LiftAt(double peakLiftM, double z, double tropopauseM)
        {
            if (tropopauseM <= 0.0) return peakLiftM;
            double f = z / tropopauseM;
            if (f <= 0.0 || f >= 1.0) return 0.0;
            return peakLiftM * Math.Sin(Math.PI * f);
        }

        /// <summary>Droplet number concentration in mid-level cloud, per m^3.
        ///
        /// Lloyd et al. (2020) measure about 30 per cm^3, constant through the
        /// cloud. That is a THIRD of this model's clean maritime boundary-layer
        /// value and a twentieth of its continental one, and the reason is
        /// simply height: the aerosol that makes cloud droplets is lifted from
        /// the surface, and five kilometres up there is very little of it. So
        /// mid-level cloud divides its water among far fewer, far larger
        /// droplets than a deck near the ground.</summary>
        public const double MidLevelDroplets = 3.0e7;

        /// <summary>Ice crystal number concentration, per m^3.
        ///
        /// Lloyd et al. (2020) measure 0.5 to 5 per LITRE in mid-level cloud,
        /// with ice nucleating particle estimates near 0.6 to 1.0 per litre.
        /// Two per litre is the middle. Note the scale: a hundred million
        /// droplets per cubic metre in a warm cloud against a couple of
        /// thousand crystals in a cold one - five orders of magnitude - which
        /// is the whole reason ice falls out and water does not.</summary>
        public const double IceCrystals = 2.0e3;

        /// <summary>Ice crystal number in cirrus, per m^3. Cirrus forms by
        /// homogeneous freezing of solution droplets at temperatures far below
        /// anything that nucleates ice heterogeneously, so it makes very many
        /// more, very much smaller crystals than mid-level cloud does. The
        /// observed range spans tens to hundreds per litre.</summary>
        public const double CirrusCrystals = 1.0e5;

        /// <summary>Suspended liquid water ceiling in mid-level cloud, kg/m^3 -
        /// an OBSERVATIONAL BOUND, and it is what sets the deck's DEPTH.
        ///
        /// A mid-level cloud sits between about -12 and -31 C, so it is
        /// mixed-phase: ice crystals are present throughout it, they grow at
        /// the expense of the droplets, and they fall out as the virga Carey et
        /// al. (2008) measured extending 870 m below the base. That removal is
        /// what stops the liquid accumulating, and it is the same mechanism as
        /// the rainout ceiling in a warm cloud with a different crystal habit.
        ///
        /// Measured: Lloyd et al. (2020) found peak liquid water content near
        /// 0.1 g/m3 at cloud top, "mostly sub-adiabatic, with the largest
        /// values close to adiabatic". Carey et al. found fully glaciated
        /// layers below 0.02 g/m3.
        ///
        /// It is a bound and not a derivation - deriving it needs crystal
        /// growth and sedimentation, which this model does not have. But what
        /// it BUYS is derived: the depth of the deck is then the depth over
        /// which adiabatic condensation reaches this ceiling, which comes out
        /// near 380 m against an observed mean of 350 m and a range of 80 to
        /// 1000. Before this the depth was a typed 1,000 m cap doing all the
        /// work, which also put the peak condensate at 0.27 g/m3 - nearly three
        /// times what is measured - because the two are the same number seen
        /// from two sides.</summary>
        public const double MidLevelMaxLwc = 1.0e-4;

        /// <summary>Suspended ice ceiling in cirrus, kg/m^3 - another
        /// observational bound, and for the same reason: the crystals grow and
        /// fall, which is what gives cirrus its fall streaks.
        ///
        /// Measured: Mandija et al. (2024) use 1e-6 kg/m3 as the threshold
        /// separating in-situ from liquid-origin cirrus, with the distribution
        /// peaking lower still. Independently, their mean optical depth of 0.39
        /// through a 1.6 km layer at a 30 micron effective radius implies
        /// 2.6e-3 g/m3. 3e-3 g/m3 is the top of that.
        ///
        /// Without it the model condensed the whole ice supersaturation at once
        /// and kept all of it suspended: 0.28 g/m3, a hundred times the
        /// observation, and an optical depth of 18 where cirrus is measured at
        /// 0.39. An optical depth of 18 is not a veil, it is a wall.</summary>
        public const double CirrusMaxIwc = 3.0e-6;

        /// <summary>Dew-point depression at a height in the environment, K -
        /// how far the air there is from saturation.</summary>
        public static double Depression(Sounding s, double z, out double tC,
                                        out double pHpa)
        {
            tC = s.EnvTempAt(z);
            pHpa = Thermo.PressureAtHeight(Const.P0, 0.5 * (s.SurfaceTemp + tC), z);
            double q = s.EnvMixingRatioAt(z, pHpa);
            double e = pHpa * q / (Const.Eps + q);
            double td = Thermo.DewPointFromVapourPressure(e);
            return tC - td;
        }

        /// <summary>Height at which the environment reaches a temperature, m.
        /// Monotonic above the inversion, so a bisection finds it.</summary>
        public static double HeightOfTemperature(Sounding s, double targetC,
                                                 double maxM = 20000.0)
        {
            double lo = 0.0, hi = maxM;
            if (s.EnvTempAt(hi) > targetC) return double.NaN;   // never that cold
            if (s.EnvTempAt(lo) < targetC) return 0.0;
            for (int i = 0; i < 60; i++)
            {
                double m = 0.5 * (lo + hi);
                if (s.EnvTempAt(m) > targetC) lo = m; else hi = m;
            }
            return 0.5 * (lo + hi);
        }

        /// <summary>THE MID-LEVEL DECK: altocumulus and altostratus.
        ///
        /// Base: the lowest level above the boundary-layer inversion where the
        /// lifting closes the dew-point depression. Espy's rule gives the
        /// distance as 125 m per kelvin of depression, which is already in
        /// Thermo and is the same relation that puts a cumulus base where it
        /// is. The depression shrinks with height in air of fixed relative
        /// humidity, because the saturation curve steepens faster than the
        /// temperature falls, so there is a lowest level that saturates and the
        /// cloud has a flat base - which is what an altocumulus has.
        ///
        /// Top: where the liquid glaciates. Below about -30 C the condensate is
        /// ice and it falls out, so the LIQUID layer ends there and what
        /// continues above is the ice layer and the virga beneath it. This is
        /// not fitted to the observed cloud-top heights; it is the glaciation
        /// temperature Lloyd et al. infer, and the HEIGHT that comes out is a
        /// prediction of the lapse rate. Carey et al. (2008) measured liquid
        /// tops at 4,600 to 6,300 m and -12 to -26 C; Lloyd's case was 5,400 to
        /// 5,800 m at -27 to -31 C.
        ///
        /// Condensate: adiabatic from the base, so it PEAKS AT THE TOP, which
        /// is what Carey measured in nine of twelve profiles and what Lloyd
        /// measured at 0.1 g/m3. That is the opposite of where a renderer would
        /// put it if it were drawing a cloud rather than deriving one, and it is
        /// why these decks look like a lid lit from above rather than a mass
        /// lit from the side.</summary>
        public static UpperDeck MidLevel(Sounding s, double liftM,
                                         double maxDepthM = 1000.0)
        {
            var d = new UpperDeck();
            double zTop = HeightOfTemperature(s, Plume.GlaciationTemp);
            if (double.IsNaN(zTop) || zTop <= 0.0) return d;
            double zTrop = HeightOfTemperature(s, s.TropopauseTemp + 0.5);
            if (double.IsNaN(zTrop) || zTrop <= 0.0) zTrop = 11000.0;

            double zStart = Math.Max(s.InversionHeight + s.InversionThickness, 500.0);
            if (zStart >= zTop) return d;

            // THE LEVEL THAT IS MOST SATURATED, not the lowest one that is.
            //
            // Taking the lowest saturating level was wrong and it took a
            // measurement to see it. The depression in air of fixed relative
            // humidity barely changes with height, while the lift rises up the
            // omega profile, so the lowest crossing lands wherever the lift
            // first becomes just sufficient - 2,725 m, at -3.8 C, in a 75 m
            // layer. That is the BASE OF A DEEP FRONTAL CLOUD, not an
            // altocumulus, and the observed liquid tops are 4,600 to 6,300 m at
            // -12 to -31 C.
            //
            // The level that matters is where the lifting most exceeds what
            // saturation needs, because that is where the condensate
            // accumulates and where the deck actually sits. It comes out in the
            // middle of the troposphere, which is where the omega profile
            // peaks, which is where altocumulus is observed.
            const double step = 25.0;
            double zPeak = double.NaN, best = 0.0;
            for (double z = zStart; z < zTop; z += step)
            {
                double tC, p;
                double depr = Depression(s, z, out tC, out p);
                double excess = LiftAt(liftM, z, zTrop)
                              - Thermo.LiftingCondensationLevel(tC, tC - depr);
                if (excess > best) { best = excess; zPeak = z; }
            }
            if (double.IsNaN(zPeak)) return d;

            // The liquid layer's top is that level, or the glaciation level if
            // that is lower - above it there is no liquid at all.
            zTop = Math.Min(zPeak, zTop);

            // THE DEPTH IS THE DEPTH THAT REACHES THE CEILING. Adiabatic
            // condensation accumulates upward; ice growth and fallout cap what
            // can stay suspended; so the liquid layer is as deep as it takes to
            // reach that cap, found by walking DOWN from the top until the
            // condensate between there and the top reaches it.
            double tTop0 = s.EnvTempAt(zTop);
            double pTop0 = Thermo.PressureAtHeight(Const.P0,
                               0.5 * (s.SurfaceTemp + tTop0), zTop);
            double qTop = Thermo.SaturationMixingRatio(tTop0, pTop0);
            double rhoTop = Thermo.AirDensity(tTop0, pTop0,
                                Thermo.SaturationVapourPressure(tTop0));
            double zLiquidBase = zTop;
            for (double z = zTop - step; z > zStart; z -= step)
            {
                double tz = s.EnvTempAt(z);
                double pz = Thermo.PressureAtHeight(Const.P0,
                                0.5 * (s.SurfaceTemp + tz), z);
                double cond = Math.Max(Thermo.SaturationMixingRatio(tz, pz) - qTop, 0.0);
                zLiquidBase = z;
                if (cond * rhoTop >= MidLevelMaxLwc) break;
            }
            if (zTop - zLiquidBase > maxDepthM) zLiquidBase = zTop - maxDepthM;
            if (zTop - zLiquidBase < step) return d;

            double tT, pT, rho;
            d.BaseM = zLiquidBase;
            d.TopM = zTop;
            d.TopTempC = s.EnvTempAt(zTop);

            // Condensate at the top, from the real rate: how fast the
            // saturation mixing ratio falls as the layer rises.
            double tB = s.EnvTempAt(d.BaseM);
            double pB = Thermo.PressureAtHeight(Const.P0, 0.5 * (s.SurfaceTemp + tB), d.BaseM);
            tT = s.EnvTempAt(zTop);
            pT = Thermo.PressureAtHeight(Const.P0, 0.5 * (s.SurfaceTemp + tT), zTop);
            double condensed = Math.Max(
                Thermo.SaturationMixingRatio(tB, pB)
                - Thermo.SaturationMixingRatio(tT, pT), 0.0);
            rho = Thermo.AirDensity(tT, pT, Thermo.SaturationVapourPressure(tT));
            d.PeakCondensate = Math.Min(condensed * rho, MidLevelMaxLwc);

            // Droplet radius from the water present and the aerosol aloft, the
            // same derivation the boundary-layer deck uses - which is why a
            // mid-level cloud comes out with LARGER droplets than a
            // stratocumulus despite carrying far less water.
            double rv = Math.Pow(3.0 * d.PeakCondensate
                / (4.0 * Math.PI * Const.RhoWater * MidLevelDroplets), 1.0 / 3.0);
            d.EffRadiusM = rv * CloudProfile.EffectiveToVolumeRadius;
            d.Glaciated = false;

            // Optical depth through a layer whose condensate rises linearly to
            // the peak: the mean is half the peak.
            double meanLwc = 0.5 * d.PeakCondensate;
            d.WaterPath = meanLwc * d.DepthM;
            d.OpticalDepth = d.EffRadiusM > 0.0
                ? Thermo.ExtinctionCoefficient(meanLwc, d.EffRadiusM) * d.DepthM : 0.0;
            return d;
        }

        /// <summary>Observed cirrus geometry, for comparison only - nothing
        /// below is fitted to it. Mandija et al. (2024), a three-year lidar
        /// record: mean mid-cloud height 10.8 km, mean geometrical thickness
        /// about 1.6 km, mean mid-cloud temperature -54.9 C, mean optical depth
        /// 0.39.</summary>
        public const double ObservedCirrusThicknessM = 1600.0;
        public const double ObservedCirrusOpticalDepth = 0.39;
        public const double ObservedCirrusMidTempC = -54.9;

        /// <summary>THE HIGH DECK: cirrus.
        ///
        /// Forms where the air is supersaturated with respect to ICE, which is
        /// a different and much easier condition than saturation over water -
        /// see Thermo.SaturationVapourPressureIce. The lifting raises the
        /// humidity; the ice curve decides whether that is enough.
        ///
        /// Condensate is the vapour in excess of ice saturation, and it is
        /// tiny: thousandths of a gram per cubic metre against grams in a
        /// boundary-layer deck. Spread over a kilometre and a half and divided
        /// among crystals tens of microns across, that is an optical depth of
        /// a few tenths. Which is the point. Cirrus is a veil.</summary>
        public static UpperDeck Cirrus(Sounding s, double liftM, double upperRh)
        {
            var d = new UpperDeck();
            // Between the glaciation level and the tropopause, where the
            // environment stops cooling.
            double zGlac = HeightOfTemperature(s, Plume.GlaciationTemp);
            double zTrop = HeightOfTemperature(s, s.TropopauseTemp + 0.5);
            if (double.IsNaN(zGlac) || double.IsNaN(zTrop) || zTrop <= zGlac) return d;

            // Walk down from the tropopause: the coldest air is the most
            // easily ice-supersaturated, so cirrus forms at the top of the
            // troposphere and that is where it is observed.
            const double step = 50.0;
            double zTop = double.NaN;
            for (double z = zTrop; z > zGlac; z -= step)
            {
                double tC = s.EnvTempAt(z);
                double p = Thermo.PressureAtHeight(Const.P0,
                                                   0.5 * (s.SurfaceTemp + tC), z);
                // Lifting by L cools the layer on the dry adiabat and raises
                // its humidity. The parcel arriving at z started at z - L.
                double lz = LiftAt(liftM, z, zTrop);
                double tFrom = s.EnvTempAt(Math.Max(z - lz, 0.0));
                double pFrom = Thermo.PressureAtHeight(Const.P0,
                                   0.5 * (s.SurfaceTemp + tFrom), Math.Max(z - lz, 0.0));
                double q = upperRh * Thermo.SaturationMixingRatio(tFrom, pFrom);
                double qiSat = Thermo.SaturationMixingRatioIce(tC, p);
                if (qiSat > 0.0 && q > qiSat) { zTop = z; break; }
            }
            if (double.IsNaN(zTop)) return d;

            // Thickness: down to where the air is no longer ice-supersaturated.
            double zBase = zTop;
            for (double z = zTop; z > zGlac; z -= step)
            {
                double tC = s.EnvTempAt(z);
                double p = Thermo.PressureAtHeight(Const.P0,
                                                   0.5 * (s.SurfaceTemp + tC), z);
                double lz = LiftAt(liftM, z, zTrop);
                double tFrom = s.EnvTempAt(Math.Max(z - lz, 0.0));
                double pFrom = Thermo.PressureAtHeight(Const.P0,
                                   0.5 * (s.SurfaceTemp + tFrom), Math.Max(z - lz, 0.0));
                double q = upperRh * Thermo.SaturationMixingRatio(tFrom, pFrom);
                double qiSat = Thermo.SaturationMixingRatioIce(tC, p);
                if (qiSat <= 0.0 || q <= qiSat) break;
                zBase = z;
            }
            if (zTop <= zBase) return d;

            d.BaseM = zBase;
            d.TopM = zTop;
            d.TopTempC = s.EnvTempAt(zTop);
            d.Glaciated = true;

            // Condensate: the excess over ice saturation, at mid-cloud.
            double zMid = 0.5 * (zBase + zTop);
            double tMid = s.EnvTempAt(zMid);
            double pMid = Thermo.PressureAtHeight(Const.P0,
                              0.5 * (s.SurfaceTemp + tMid), zMid);
            double lMid = LiftAt(liftM, zMid, zTrop);
            double tFromMid = s.EnvTempAt(Math.Max(zMid - lMid, 0.0));
            double pFromMid = Thermo.PressureAtHeight(Const.P0,
                                  0.5 * (s.SurfaceTemp + tFromMid),
                                  Math.Max(zMid - lMid, 0.0));
            double qMid = upperRh * Thermo.SaturationMixingRatio(tFromMid, pFromMid);
            double excess = Math.Max(qMid - Thermo.SaturationMixingRatioIce(tMid, pMid), 0.0);
            double rhoMid = Thermo.AirDensity(tMid, pMid,
                                Thermo.SaturationVapourPressureIce(tMid));
            // Capped: the crystals grow and fall, so only a small part of what
            // condensed stays up. See CirrusMaxIwc.
            d.PeakCondensate = Math.Min(excess * rhoMid, CirrusMaxIwc);

            // THICKNESS IS NOT DERIVED, and that is said rather than hidden.
            // The ice-supersaturated layer this model finds is 3,950 m deep,
            // because the upper-tropospheric humidity it carries is a single
            // number applied uniformly, so once the lifting makes the air
            // ice-supersaturated it is ice-supersaturated all the way to the
            // tropopause. Real upper-tropospheric humidity has vertical
            // structure and the supersaturated layers in it are thin: Mandija
            // et al. measure a mean geometrical thickness of about 1.6 km.
            //
            // So the deck is clipped to the observed thickness, measured from
            // the top down, and the number is theirs. Fixing this properly
            // needs a humidity profile aloft rather than a constant, which is
            // the same gap that gives this model no ITCZ.
            if (d.TopM - d.BaseM > ObservedCirrusThicknessM)
                d.BaseM = d.TopM - ObservedCirrusThicknessM;

            // Crystal radius from the ice present and the crystal count, with
            // the density of ice rather than of water.
            double rv = Math.Pow(3.0 * d.PeakCondensate
                / (4.0 * Math.PI * Thermo.RhoIce * CirrusCrystals), 1.0 / 3.0);
            d.EffRadiusM = rv * CloudProfile.EffectiveToVolumeRadius;

            d.WaterPath = d.PeakCondensate * d.DepthM;
            d.OpticalDepth = d.EffRadiusM > 0.0
                ? 3.0 * d.WaterPath / (2.0 * Thermo.RhoIce * d.EffRadiusM) : 0.0;
            return d;
        }
    }
}
