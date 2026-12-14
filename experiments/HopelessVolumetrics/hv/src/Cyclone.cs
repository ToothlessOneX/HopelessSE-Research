// A tropical cyclone, as a heat engine.
//
// WHY THIS ONE HAS A CLOSED FORM when nothing else in severe weather does. A
// hurricane is a Carnot cycle, and Emanuel showed you can get its maximum wind
// out of thermodynamics alone without simulating it. Air spirals inward along
// the sea surface taking up heat at the sea's temperature, rises in the
// eyewall, flows out at the tropopause and radiates that heat away at the cold
// outflow temperature. The work the cycle does against surface friction IS the
// wind, so:
//
//     V^2 = (Ck/Cd) * (Ts - To)/To * (k0* - k)
//
// the Carnot efficiency times the thermodynamic disequilibrium between the sea
// and the air above it, times the ratio of how well the surface gives up heat
// to how hard it drags. Nothing about the storm's size, structure or history
// appears. That is the whole point: it is a BOUND, set by the ocean and the
// tropopause, and real storms reach 80 to 90 per cent of it at best.
//
// EVERY INPUT ALREADY EXISTED IN THIS MODEL, which is why this is the piece
// worth building next rather than a new direction:
//
//     sea surface temperature   Sounding.SurfaceTemp
//     outflow temperature       Sounding.TropopauseTemp
//     air enthalpy              Thermo, from the surface dew point
//     vertical shear            WindProfile.BulkShear - which only became a
//                               real number when the thermal wind was added
//     latitude                  Synoptic
//     mid-level humidity        Humidity.Equilibrium
//
// THE GATES ARE AS IMPORTANT AS THE FORMULA, and they are observational and
// sharp. A cyclone needs a sea at 26.5 C or warmer over a mixed layer at least
// 50 m deep; it cannot exist within about 5 degrees of the equator because
// there is no Coriolis force to turn the inflow; and it is torn apart by more
// than about 10 m/s of shear between 850 and 250 hPa. Those three are why the
// Earth has cyclone basins rather than cyclones everywhere.
using System;

namespace HopelessVolumetrics
{
    public struct Cyclone
    {
        public double PotentialIntensity;   // m/s, the thermodynamic bound
        public double CarnotEfficiency;     // (Ts - To)/To
        public double Disequilibrium;       // k0* - k, J/kg
        public double ShearMs;              // 850-250 hPa bulk shear
        public double LatitudeDeg;
        public bool SeaWarmEnough;
        public bool FarEnoughFromEquator;
        public bool ShearLowEnough;
        public bool Possible;               // all three gates
        public double CentralPressureHpa;
        public int SaffirSimpson;           // 0 = below hurricane force

        public double Deficit { get { return Const.P0 - CentralPressureHpa; } }
    }

    public static class Cyclones
    {
        /// <summary>Ratio of the surface exchange coefficients for enthalpy and
        /// for momentum.
        ///
        /// Both are about 1e-3, so the ratio is near 1, and that is what the
        /// derivation's own worked example uses. Later work suggests about 0.5.
        /// It enters as a square root, so the whole span 0.5 to 1 is a factor
        /// 1.41 in the wind - which is the largest single uncertainty in this
        /// calculation and is said rather than hidden.</summary>
        public const double ExchangeRatio = 1.0;
        public const double ExchangeRatioLow = 0.5;

        /// <summary>Observed thresholds for a cyclone to exist at all.</summary>
        public const double MinSeaTempC = 26.5;
        public const double MinWarmLayerM = 50.0;
        public const double MinLatitudeDeg = 5.0;
        public const double MaxShearMs = 10.0;

        /// <summary>Saffir-Simpson, in m/s. Below 33 is a tropical storm.</summary>
        public static readonly double[] CategoryWind =
            { 33.0, 43.0, 50.0, 58.0, 70.0 };

        /// <summary>Observed strongest storms, for the bound to be checked
        /// against: Patricia (2015) reached 95 m/s, Tip (1979) 85 m/s at
        /// 870 hPa - the lowest sea-level pressure ever measured.</summary>
        public const double ObservedStrongestMs = 95.0;
        public const double ObservedLowestPressureHpa = 870.0;

        /// <summary>Real storms reach this fraction of their potential
        /// intensity at best; most fall well short.</summary>
        public const double TypicalFractionOfPotential = 0.85;

        /// <summary>Carnot efficiency of the cycle: the sea takes heat in at
        /// Ts and the outflow rejects it at To.
        ///
        /// WITH To IN THE DENOMINATOR, which is Emanuel's form and is not the
        /// same as the (Ts-To)/Ts a thermodynamics course writes for an engine.
        /// The difference is a factor of Ts/To, which for a 300 K sea and a
        /// 200 K outflow is 1.5 - not a rounding. It is To because the cycle's
        /// work is done against surface drag in the inflow, and the
        /// normalisation that falls out of the angular momentum budget is the
        /// cold reservoir, not the hot one.</summary>
        public static double Efficiency(double seaTempC, double outflowTempC)
        {
            double ts = seaTempC + 273.15, to = outflowTempC + 273.15;
            if (to <= 1.0 || ts <= to) return 0.0;
            return (ts - to) / to;
        }

        /// <summary>Thermodynamic disequilibrium between the sea and the air
        /// above it, J/kg:
        ///
        ///     k0* - k = cp (Ts - Ta) + L (q0* - qa)
        ///
        /// the enthalpy the air WOULD have if it were saturated at the sea's
        /// temperature, minus what it actually has. This is the fuel. Note that
        /// it is nearly all in the LATENT term: a 1 K air-sea temperature
        /// difference is 1,000 J/kg, while 20 per cent subsaturation at 27 C is
        /// about 11,000. A hurricane runs on evaporation, not on sensible
        /// heat.</summary>
        public static double Disequilibrium(double seaTempC, double airTempC,
                                             double dewPointC,
                                             double pressureHpa)
        {
            double qSat = Thermo.SaturationMixingRatio(seaTempC, pressureHpa);
            double qAir = Thermo.MixingRatio(pressureHpa,
                Thermo.SaturationVapourPressure(Math.Min(dewPointC, airTempC)));
            double sensible = Const.Cpd * (seaTempC - airTempC);
            double latent = Const.Lv * Math.Max(qSat - qAir, 0.0);
            return Math.Max(sensible, 0.0) + latent;
        }

        /// <summary>Maximum potential intensity, m/s.</summary>
        public static double PotentialIntensity(double seaTempC,
                                                 double outflowTempC,
                                                 double airTempC,
                                                 double dewPointC,
                                                 double pressureHpa = Const.P0,
                                                 double exchangeRatio
                                                     = ExchangeRatio)
        {
            double eff = Efficiency(seaTempC, outflowTempC);
            double dis = Disequilibrium(seaTempC, airTempC, dewPointC,
                                        pressureHpa);
            double v2 = exchangeRatio * eff * dis;
            return v2 > 0.0 ? Math.Sqrt(v2) : 0.0;
        }

        /// <summary>Central pressure from the maximum wind, hPa.
        ///
        /// CYCLOSTROPHIC BALANCE, integrated inward: in a vortex whose wind
        /// falls off as 1/r outside the radius of maximum wind, the pressure
        /// deficit from the far field to the eye is rho V^2. Checked against
        /// the record: Tip's 85 m/s gives 95 hPa of deficit against the 140
        /// actually measured, and Patricia's 95 m/s gives 119 against 138. So
        /// this UNDERSTATES the deficit by about a third in the strongest
        /// storms, because the real wind profile is steeper than 1/r inside the
        /// eyewall and the eye is warm-cored on top of that. Said rather than
        /// fitted away.</summary>
        public static double CentralPressure(double vMaxMs,
                                              double airTempC = 27.0,
                                              double farPressureHpa = Const.P0)
        {
            double tK = airTempC + 273.15;
            double rho = 100.0 * farPressureHpa / (Const.Rd * tK);
            double deficitPa = rho * vMaxMs * vMaxMs;
            return farPressureHpa - deficitPa / 100.0;
        }

        /// <summary>Saffir-Simpson category, 0 for below hurricane force.</summary>
        public static int Category(double vMaxMs)
        {
            int c = 0;
            for (int i = 0; i < CategoryWind.Length; i++)
                if (vMaxMs >= CategoryWind[i]) c = i + 1;
            return c;
        }

        /// <summary>Everything, for one place on one planet.
        ///
        /// The shear comes from WindProfile, which only became able to answer
        /// this when the thermal wind was added: before that the 850-250 hPa
        /// shear was the Ekman spiral's few m/s and no cyclone could ever have
        /// been sheared apart.</summary>
        public static Cyclone Assess(Sounding s, WindProfile wind,
                                      Synoptic syn, double latDeg,
                                      double lonRad,
                                      double warmLayerDepthM = 100.0,
                                      double exchangeRatio = ExchangeRatio)
        {
            var c = new Cyclone();
            c.LatitudeDeg = latDeg;
            c.CarnotEfficiency = Efficiency(s.SurfaceTemp, s.TropopauseTemp);
            c.Disequilibrium = Disequilibrium(s.SurfaceTemp, s.SurfaceTemp,
                                              s.SurfaceDewPoint,
                                              s.SurfacePressure);
            c.PotentialIntensity = PotentialIntensity(
                s.SurfaceTemp, s.TropopauseTemp, s.SurfaceTemp,
                s.SurfaceDewPoint, s.SurfacePressure, exchangeRatio);

            // 850 to 250 hPa, which is about 1.5 to 10.4 km on a standard
            // atmosphere - the layer the operational threshold is quoted over.
            double z850 = 1500.0, z250 = 10400.0;
            double e1, n1, e2, n2;
            wind.AtPoint(syn, latDeg, lonRad, z850, out e1, out n1);
            wind.AtPoint(syn, latDeg, lonRad, z250, out e2, out n2);
            c.ShearMs = Math.Sqrt((e2 - e1) * (e2 - e1) + (n2 - n1) * (n2 - n1));

            c.SeaWarmEnough = s.SurfaceTemp >= MinSeaTempC
                           && warmLayerDepthM >= MinWarmLayerM;
            c.FarEnoughFromEquator = Math.Abs(latDeg) >= MinLatitudeDeg;
            c.ShearLowEnough = c.ShearMs <= MaxShearMs;
            c.Possible = c.SeaWarmEnough && c.FarEnoughFromEquator
                      && c.ShearLowEnough && c.PotentialIntensity > 0.0;

            double v = c.Possible
                ? c.PotentialIntensity * TypicalFractionOfPotential : 0.0;
            c.CentralPressureHpa = c.Possible
                ? CentralPressure(v, s.SurfaceTemp, s.SurfacePressure)
                : s.SurfacePressure;
            c.SaffirSimpson = Category(v);
            return c;
        }

        /// <summary>The same, but with the SEA TEMPERATURE TAKEN FROM THE
        /// PLANET rather than handed in - and that closes the last gate.
        ///
        /// Assessed with a fixed 29 C sea at every latitude, this model says a
        /// cyclone is possible at 55 degrees: the jet is centred at 45 with a
        /// 15 degree half-width, so by 55 the shear has fallen back under the
        /// limit. Which is true of the shear and absurd as a conclusion,
        /// because there is no 26.5 C water at 55 degrees.
        ///
        /// Synoptic.Temperature already knows that - it carries the
        /// equator-to-pole gradient, 45 K on this planet, and the meander that
        /// folds the isotherms. Taking the sea temperature from it instead of
        /// from the caller makes the cyclone belt EMERGE from two fields that
        /// were built for other reasons: the jet sets the poleward edge by
        /// shear and the temperature gradient sets it by fuel, and they do not
        /// have to agree for the answer to be right.</summary>
        public static Cyclone AssessAt(Synoptic syn, WindProfile wind,
                                        double latDeg, double lonRad,
                                        double equatorSeaTempC,
                                        double relativeHumidity = 0.80,
                                        double warmLayerDepthM = 100.0,
                                        double outflowTempC = -70.0,
                                        double exchangeRatio = ExchangeRatio)
        {
            double sst = syn.Temperature(latDeg, lonRad, equatorSeaTempC);
            double dew = Thermo.DewPoint(sst, relativeHumidity);
            var s = Sounding.Airmass(sst, dew, 0.0065, 1000.0, 3.0,
                                     Parcel.OrdinaryTrigger,
                                     Parcel.TradeInversionThickness,
                                     outflowTempC, Const.P0,
                                     relativeHumidity);
            return Assess(s, wind, syn, latDeg, lonRad, warmLayerDepthM,
                          exchangeRatio);
        }
    }
}
