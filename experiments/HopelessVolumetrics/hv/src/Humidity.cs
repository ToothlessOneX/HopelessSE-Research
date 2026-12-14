// The humidity of the free troposphere, and the convection that sets it.
//
// THESE ARE ONE PROBLEM, which is the thing the first attempt at this got
// wrong. Convection moistens the air it detrains into; the humidity of that
// air decides how far the next plume gets before dry-air entrainment kills it;
// where plumes stop is where they detrain. The chain closes on itself, so it
// has to be solved as a FIXED POINT rather than as two features bolted
// together.
//
// WHAT THE FIRST ATTEMPT MEASURED, which is why this one exists. Swept across
// plume widths from 100 m to 8 km on a tropical sounding with a single
// free-tropospheric humidity, this model's plume tops came out:
//
//     1-2 km   21 plumes          Johnson et al. (1999) measure tropical
//     2-3 km    3                 convection as TRIMODAL: shallow cumulus
//     3-12 km   0  <-- NOTHING    near 2 km under the trade inversion,
//     12-16 km  8                 CONGESTUS near 5 km with echo tops from
//                                 4.5 to 9.5 km, and cumulonimbus at 15-16.
//
// Bimodal where the atmosphere is trimodal. A melting-level stable layer was
// tried at every strength from 0 to 3 K and produced no congestus mode at all,
// because a plume that breaks the trade inversion arrives at the melting level
// doing 29 to 35 m/s and a stable layer a few hundred metres thick costs it
// nothing. What stops a congestus is DRY AIR, and dry air is what this file
// computes.
//
// THE MODEL. Romps' analytical expression for relative humidity in
// radiative-convective equilibrium:
//
//     RH = d / (d + s)
//
// both inverse lengths:
//
//   s - how fast subsidence DRIES the air, from Clausius-Clapeyron and
//       hydrostatic balance. Derived exactly, no free parameter.
//
//   d - how fast detrainment MOISTENS it. Taken here as the fractional
//       detrainment rate of the convective mass flux, -(1/M) dM/dz, which is
//       an inverse length with no free scale either.
//
// THE ONE ASSUMPTION, said plainly: Romps' d is the rate at which the
// ENVIRONMENT's air is replaced by saturated detrained air, and what is
// computed here is the fractional loss rate of the CONVECTIVE mass flux. They
// are the same number only because in radiative-convective equilibrium the
// environment subsides at the rate convection rises, so the two mass fluxes
// balance. That is the standard closure and it is why this needs no fitted
// strength - but it is an assumption, not an identity.
using System;
using System.Collections.Generic;

namespace HopelessVolumetrics
{
    public static class Humidity
    {
        /// <summary>How fast subsidence dries the air at a height, per metre.
        ///
        ///     s = -d(ln q_sat)/dz
        ///
        /// With q_sat = eps e_sat(T)/p, Clausius-Clapeyron for e_sat and
        /// hydrostatic balance for p, that is
        ///
        ///     s = L*Gamma/(Rv T^2) - g/(Rd T)
        ///
        /// The first term is the saturation curve steepening as the air cools
        /// on the way up, the second is the pressure falling, and they pull in
        /// opposite directions - which is why the drying is strongest where the
        /// lapse rate is steep and the air is cold, in the middle of the
        /// troposphere. That is the whole reason the humidity profile has a
        /// minimum there, and none of it is fitted.</summary>
        public static double DryingScale(double tC, double lapseRateKPerM)
        {
            double tK = tC + 273.15;
            if (tK <= 1.0) return 0.0;
            double cc = Const.Lv * lapseRateKPerM / (Const.Rv * tK * tK);
            double hydro = Const.G / (Const.Rd * tK);
            return Math.Max(cc - hydro, 1e-9);
        }

        /// <summary>Relative humidity air has with no convection moistening it
        /// at all - an OBSERVATIONAL FLOOR, labelled as one.
        ///
        /// RH = d/(d+s) goes to zero where nothing detrains, which is right for
        /// a model with no horizontal transport and wrong for the atmosphere:
        /// real air in a subsiding branch still receives moisture advected
        /// sideways from somewhere that did convect. The first attempt at this
        /// file had relative humidity of exactly 0.0% through a four-kilometre
        /// band where no plume happened to stop, which is not a dry layer, it
        /// is a vacuum. 5% is about the driest air measured in the free
        /// troposphere.</summary>
        public const double AdvectedFloor = 0.05;

        /// <summary>Observed relative humidity of THE TRADE-WIND REGIME, which
        /// is the airmass this file is tested on, from the RICO soundings as
        /// Davidson et al. report them:
        ///
        ///     2 km    56 to 89 percent, interquartile
        ///     4 km    13 to 61 percent, interquartile
        ///     >4 km   the distribution ridge below 15 percent
        ///     8 km    about 7 percent, median
        ///
        /// THESE REPLACE A WRONG TARGET, and the wrong target was mine. Every
        /// earlier round in this file measured itself against the tropical
        /// C-shape - 90 percent at the surface, 30 in the middle, 60 aloft -
        /// and concluded the model was about three times too dry. That C-shape
        /// is the TROPICAL MEAN, which includes the deep convective region. The
        /// sounding here is a trade-wind sounding: the subsiding branch, the
        /// air the ITCZ has already wrung out. In that regime the free
        /// troposphere really is single-digit to mid-teens humidity, and a
        /// model producing 16 to 22 percent at 10 to 12 km is not too dry, it
        /// is slightly too WET.
        ///
        /// Worth the paragraph because the wrong target drove three rounds of
        /// work on a shortfall that was partly not there, and because "the
        /// observed value" is not a property of the atmosphere, it is a
        /// property of the atmosphere AND the regime you sampled.</summary>
        public const double RicoRh2kmLow = 0.56;
        public const double RicoRh2kmHigh = 0.89;
        public const double RicoRh4kmLow = 0.13;
        public const double RicoRh4kmHigh = 0.61;
        public const double RicoRhUpperRidge = 0.15;
        public const double RicoRh8km = 0.07;

        /// <summary>The tropical MEAN C-shape, kept because the model should be
        /// able to reach it on an ITCZ sounding, and labelled so it is never
        /// again used to judge a trade-wind one.</summary>
        public const double MeanTropicalSurfaceRh = 0.90;
        public const double MeanTropicalMinimumRh = 0.30;
        public const double MeanTropicalUpperRh = 0.60;

        /// <summary>Plume widths to raise, logarithmically spaced.
        ///
        /// A CONTINUUM, and that is not a detail. The first attempt used the
        /// twenty-odd size classes of the cloud population and got a
        /// detrainment profile made of spikes with nothing between them - a
        /// comb, not a profile, and a humidity profile to match. Detrainment is
        /// smooth because cloud size is continuous, so the sweep has to be
        /// fine enough to say so.</summary>
        /// <summary>Depth over which detrainment is spread, metres. Swept.</summary>
        public static double SmoothM = 300.0;

        public const int WidthSamples = 96;
        public const double MinWidthM = 80.0;
        public const double MaxWidthM = 20000.0;

        /// <summary>Everything the convective population hands to the
        /// environment at each level: the mass flux passing through, the mass
        /// DETRAINED out of it, the liquid water that detrained mass carries,
        /// the condensate shed as rain, and that rain as a physical rate.
        ///
        /// DETRAINMENT IS MASS CONSERVATION, not plumes stopping, and getting
        /// that wrong twice is the history of this method.
        ///
        /// The first version took the divergence of the total flux,
        /// -(1/M) dM/dz, which is wrong because a surviving updraft
        /// ACCELERATES - from about 11 m/s at cloud base to 30 aloft - so the
        /// total rises with height even while plumes are ending. Measured, the
        /// flux went 2.27e7 at 3.3 km to 3.97e7 at 6.1 km, the divergence was
        /// negative, and d clamped to exactly zero through all 50 levels of the
        /// middle troposphere.
        ///
        /// The second version measured the flux each plume LOSES as it
        /// decelerates, per plume rather than in the total. That produced the
        /// trimodal structure and it is still in here - but it was only half
        /// the term, and the half it left out is larger. A plume in this model
        /// has a FIXED RADIUS and entrains at eps = 0.2/R. Mass conservation
        /// for a column of fixed area then says
        ///
        ///     dM/dz = (eps - delta) M        so     delta = eps - dlnM/dz
        ///
        /// and delta is not the rate at which plumes END. It is the rate at
        /// which a living plume SHEDS SIDEWAYS, everywhere along its length,
        /// because it is taking air in through its sides at eps while its area
        /// stays the same. The deceleration term is the special case where
        /// dlnM/dz goes negative; the lateral term is there the whole way up.
        /// Including it roughly doubles d through the middle troposphere -
        /// 0.023 to 0.044 per km at 4 km, 0.010 to 0.035 at 5 km - and it
        /// costs no new parameter, because eps was already measured by how deep
        /// the clouds get.</summary>
        public static void Fluxes(Sounding s, double topM, int bins,
                                  bool maritime, out double[] total,
                                  out double[] detrained,
                                  out double[] detrainedLiquid,
                                  out double[] evaporated,
                                  out double[] shed, out double surfaceRain)
        {
            total = new double[bins];
            detrained = new double[bins];
            detrainedLiquid = new double[bins];
            evaporated = new double[bins];
            shed = new double[bins];
            surfaceRain = 0.0;
            double dz = topM / bins;
            double dropletN = maritime ? CloudProfile.MaritimeDroplets
                                       : CloudProfile.ContinentalDroplets;
            var prior = new double[bins];
            for (int i = 0; i < bins; i++)
                prior[i] = s.RhProfile != null && s.RhProfile.Length == bins
                    ? s.RhProfile[i] : AdvectedFloor;
            var mine = new double[bins];
            var mineRate = new double[bins];
            double lo = Math.Log(MinWidthM), hi = Math.Log(MaxWidthM);
            for (int k = 0; k < WidthSamples; k++)
            {
                double w0 = Math.Exp(lo + (hi - lo) * k / WidthSamples);
                double w1 = Math.Exp(lo + (hi - lo) * (k + 1) / WidthSamples);
                double w = 0.5 * (w0 + w1);
                double count = CloudSize.Density(w) * (w1 - w0);
                if (count <= 0.0) continue;
                double area = count * w * w;
                double eps = Plume.EntrainmentRate(w * 0.5);

                var pl = Plume.Rise(s, w * 0.5, topM, 20.0, dropletN);
                Array.Clear(mine, 0, bins);
                Array.Clear(mineRate, 0, bins);
                double prevF = -1.0, prevZ = 0.0;
                bool rains = false;
                foreach (var lev in pl)
                {
                    int i = (int)(lev.Height / dz);
                    if (i < 0 || i >= bins) continue;
                    // Mass flux, with the DENSITY in it. The flux is rho a w
                    // and rho halves across the troposphere, so leaving it out
                    // would hide a real detrainment of 0.09 per km - a quarter
                    // of what the whole term needs to be.
                    double rho = Density(lev);
                    double f = area * rho * Math.Max(lev.W, 0.0);
                    total[i] += f;

                    // Rain, PER UNIT PLUME AREA. rho w is kg of air per square
                    // metre per second and Rain is kg of water shed per kg of
                    // that air, so the product is kg of water per square metre
                    // per second - which is a millimetre of depth per second
                    // exactly, water being 1000 kg per cubic metre and a
                    // millimetre a thousandth of one.
                    if (lev.Rain > 0.0)
                    {
                        double pr = rho * Math.Max(lev.W, 0.0) * lev.Rain;
                        mine[i] += pr;
                        mineRate[i] += 3600.0 * pr;
                        rains = true;
                    }

                    if (prevF > 0.0)
                    {
                        double h = lev.Height - prevZ;
                        double dlnM = h > 0.0
                            ? Math.Log(Math.Max(f, 1e-300) / prevF) / h : 0.0;
                        double delta = Math.Max(eps - dlnM, 0.0);
                        // A STEP CANNOT DETRAIN MORE THAN PASSES THROUGH IT,
                        // and without this cap it does. On the plume's last
                        // step the velocity goes to zero, so dlnM/dz goes to
                        // minus infinity and delta with it; the mass detrained,
                        // prevF * ln(prevF/f), diverges logarithmically. The
                        // whole population dies in one 300 m band just above
                        // the trade inversion, so the divergence piled up
                        // there and gave d = 1.37 per km against a drying scale
                        // of 0.30 - a near-saturated layer at 2 km, which then
                        // removed the dilution that gives plumes intermediate
                        // tops and cost the congestus mode. A numerical
                        // artefact that reads as a physical result, which is
                        // the dangerous kind.
                        double mass = Math.Min(delta * h, 1.0) * prevF;
                        detrained[i] += mass;
                        detrainedLiquid[i] += mass * lev.Ql;
                    }
                    prevF = f; prevZ = lev.Height;
                }

                // EACH PLUME FALLS ITS OWN RAIN SHAFT, and that is not an
                // optimisation of the obvious thing, it is the difference
                // between rain reaching the ground and no rain ever reaching
                // the ground.
                //
                // Merging the whole population into one shaft merges its drop
                // sizes too, and Marshall-Palmer makes drop size a function of
                // rain rate: a deep tower raining at 160 mm/h makes 1.4 mm
                // drops that survive the fall, while a shallow cumulus
                // drizzling at a fraction of a mm/h makes 0.2 mm drops that do
                // not get a kilometre. Averaged together, the drizzle dragged
                // the mean radius down until 99.8 percent of ALL the
                // precipitation evaporated and 0.2 percent reached the surface,
                // which would be an atmosphere in which it never rains.
                if (rains)
                {
                    double mySurface;
                    var ev = Rain.Evaporate(s, mine, mineRate, prior, dz,
                                            out mySurface);
                    for (int i = 0; i < bins; i++)
                    {
                        evaporated[i] += area * ev[i];
                        shed[i] += area * mine[i];
                    }
                    surfaceRain += area * mySurface;
                }
            }
        }

        /// <summary>Density of the air inside a plume level, kg/m^3, from the
        /// vapour actually present rather than the saturation value.</summary>
        public static double Density(PlumeLevel l)
        {
            double e = l.Pressure * l.Qv / (Const.Eps + l.Qv);
            return Thermo.AirDensity(l.Temp, l.Pressure, e);
        }

        /// <summary>Fractional detrainment rate, per metre: the flux
        /// terminating in each metre of a level, over the flux passing through
        /// it. An inverse length, with no fitted scale.</summary>
        public static double[] DetrainRate(double[] total, double[] detrained,
                                           double dz, double smoothM)
        {
            int n = total.Length;
            var d = new double[n];
            int half = Math.Max((int)(smoothM / dz / 2.0), 1);
            for (int i = 0; i < n; i++)
            {
                double td = 0.0, tt = 0.0;
                for (int j = i - half; j <= i + half; j++)
                    if (j >= 0 && j < n) { td += detrained[j]; tt += total[j]; }
                d[i] = tt > 1e-12 ? (td / tt) / dz : 0.0;
            }
            return d;
        }

        /// <summary>Mass-weighted mean of a quantity carried by the detrained
        /// air, over the same window DetrainRate smooths across.</summary>
        public static double[] Carried(double[] detrained, double[] carried,
                                        double dz, double smoothM)
        {
            int n = detrained.Length;
            var q = new double[n];
            int half = Math.Max((int)(smoothM / dz / 2.0), 1);
            for (int i = 0; i < n; i++)
            {
                double mq = 0.0, mm = 0.0;
                for (int j = i - half; j <= i + half; j++)
                    if (j >= 0 && j < n) { mq += carried[j]; mm += detrained[j]; }
                q[i] = mm > 1e-30 ? mq / mm : 0.0;
            }
            return q;
        }

        /// <summary>One pass: the humidity profile implied by a sounding.
        ///
        /// TWO REGIMES, because the atmosphere has two and only one of them is
        /// Romps' problem.
        ///
        /// BELOW THE INVERSION the air is a well-mixed boundary layer. Its
        /// water does not come from detrainment at all, it comes from the
        /// surface, and the model already knows it exactly: a well-mixed layer
        /// holds a constant MIXING RATIO, so the relative humidity is that
        /// mixing ratio over saturation at each height, rising to 100 percent
        /// at the condensation level by construction. Running a
        /// radiative-convective-equilibrium formula down there was a category
        /// error, and it produced the single worst number in this file - 14
        /// percent at the surface, where the sounding's own dew point says 75.
        /// It also made the comparison with the observed C-shape meaningless,
        /// since the 90 percent that shape starts from belongs to a wetter
        /// sounding than the one being tested.
        ///
        /// ABOVE IT the air is subsiding and Romps applies, with three sources
        /// against one sink:
        ///
        ///     RH = [ d (1 + ql/qsat) + r ] / (d + s)
        ///
        ///   d          detrained mass, saturated
        ///   d ql/qsat  the LIQUID that mass carries, which evaporates into the
        ///              environment. Worth 1.3 to 1.5 times in the middle
        ///              troposphere - measured, and measured because it was the
        ///              leading hypothesis for the whole shortfall and turned
        ///              out to be a third of it.
        ///   r          rain evaporating on the way down, Rain.cs
        ///   s          subsidence drying, Clausius-Clapeyron against
        ///              hydrostatic balance
        ///
        /// The rain term sits in the numerator only. Detrainment is a MIXING
        /// process - it relaxes the environment toward the detrained value, so
        /// it appears on both sides - whereas evaporating rain is a source that
        /// does not care what is already there. Putting r in the denominator
        /// too would cap the moistening at saturation by arithmetic instead of
        /// by physics, and the physics is better: the evaporation rate carries a
        /// factor (1 - RH), so the rain simply stops evaporating.</summary>
        public static double[] Once(Sounding s, double topM, int bins,
                                    bool maritime = true)
        {
            double dz = topM / bins;
            // The rain evaporates into the humidity of the PREVIOUS pass,
            // which is what makes this one iteration of a fixed point rather
            // than an implicit solve. It converges because the coupling is
            // negative: a dry layer evaporates more of its rain, which makes it
            // less dry.
            double[] tot, det, detQl, evap, shed; double surface;
            Fluxes(s, topM, bins, maritime, out tot, out det, out detQl,
                   out evap, out shed, out surface);
            var d = DetrainRate(tot, det, dz, SmoothM);
            var ql = Carried(det, detQl, dz, SmoothM);

            double zi = Math.Max(s.InversionHeight, 0.0);
            double qMixed = s.SurfaceMixingRatio;
            var rh = new double[bins];
            for (int i = 0; i < bins; i++)
            {
                double z = (i + 0.5) * dz;
                double tC = s.EnvTempAt(z);
                double p = Thermo.PressureAtHeight(s.SurfacePressure, tC, z);
                double qs = Thermo.SaturationMixingRatio(tC, p);

                if (z <= zi)
                {
                    rh[i] = qs > 0.0 ? Math.Min(qMixed / qs, 1.0) : 1.0;
                    continue;
                }

                double lapse = (s.EnvTempAt(Math.Max(z - 50.0, 0.0))
                                - s.EnvTempAt(z + 50.0)) / 100.0;
                double sc = DryingScale(tC, Math.Max(lapse, 1e-5));
                double enh = qs > 0.0 ? 1.0 + ql[i] / qs : 1.0;
                double r = tot[i] > 0.0 && qs > 0.0
                    ? (evap[i] / dz) / (tot[i] * qs) : 0.0;
                double num = d[i] * enh + r;
                double den = d[i] + sc;
                double v = den > 0.0 ? num / den : 0.0;
                rh[i] = Math.Min(AdvectedFloor + (1.0 - AdvectedFloor) * v, 1.0);
            }
            return rh;
        }

        /// <summary>THE FIXED POINT. Iterate until the humidity profile stops
        /// changing.
        ///
        /// Under-relaxed, because the coupling is a positive feedback in one
        /// direction - a drier middle kills more plumes, which detrain less,
        /// which dries it further - and an unrelaxed iteration on a positive
        /// feedback oscillates or runs away. Half a step at a time is the
        /// ordinary remedy and it costs only iterations.</summary>
        public static double[] Equilibrium(ref Sounding s, double topM = 18000.0,
                                           int bins = 180, bool maritime = true,
                                           double relax = 0.5, int maxIter = 40,
                                           double tol = 0.004)
        {
            double dz = topM / bins;
            var rh = new double[bins];
            for (int i = 0; i < bins; i++)
                rh[i] = s.FreeTropRh > 0.0 ? s.FreeTropRh : 0.30;
            s.RhProfile = rh;
            s.RhStepM = dz;

            for (int it = 0; it < maxIter; it++)
            {
                var next = Once(s, topM, bins, maritime);
                double worst = 0.0;
                for (int i = 0; i < bins; i++)
                {
                    double blended = rh[i] + relax * (next[i] - rh[i]);
                    worst = Math.Max(worst, Math.Abs(blended - rh[i]));
                    rh[i] = blended;
                }
                s.RhProfile = rh;
                if (worst < tol) break;
            }
            return rh;
        }
    }
}
