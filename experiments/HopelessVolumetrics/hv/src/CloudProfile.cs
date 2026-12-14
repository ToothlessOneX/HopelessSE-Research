// The bridge between the simulation and anything that wants to draw it.
//
// The parcel ascent is an integration - too much to run per pixel. But its
// RESULT is a smooth curve: liquid water climbing almost linearly above the
// cloud base, bent over by entrainment, ending where buoyancy ends. That curve
// is describable in a handful of numbers, and a renderer can evaluate it
// directly.
//
// This is the whole point of building the physics first. The renderer is handed
// water content and droplet size; it has no opinion about what a cloud looks
// like, and no tuning constant of its own.
using System;
using System.Collections.Generic;

namespace HopelessVolumetrics
{
    public struct CloudProfile
    {
        public double BaseM;         // cloud base above the surface, m (the LCL)
        public double TopM;          // where liquid water runs out, m
        public double LwcSlope;      // kg/m^3 per metre, the adiabatic condensation rate
        public double EntrainFrac;   // 0..1, how much dry air gets mixed in
        public double EntrainScaleM; // m, the depth over which that mixing bites
        public double Cumuliform;    // 0..1, how much of the cloud is above the lid
        public double DropletNumber; // droplets per m^3 - the aerosol, not a size
        public double FreezingM;     // height of the 0 C level above the surface, m
        public double Cape;          // J/kg, carried through for severe weather
        public double RadiusM;       // the plume radius this profile came from, m
        public double PeakW;         // m/s, the strongest updraft in it

        /// <summary>How much warmer the air above the lid is, K - carried
        /// from the sounding this profile came from.
        ///
        /// It is here because the RENDERER needs it and only the profile
        /// crosses that boundary: a cell's overshoot above the deck is its
        /// kinetic energy spent against this deficit (CloudTop.OvershootM),
        /// and without it every mature cloud in the sky stops at the same
        /// altitude.</summary>
        public double InversionStrengthK;

        /// <summary>Cloud droplet number concentration, droplets per m^3.
        ///
        /// This is the honest input, and it replaced a typed effective radius.
        /// Air does not come with a droplet SIZE; it comes with a population of
        /// condensation nuclei, and the size follows from how much water has
        /// condensed onto them. Maritime air is clean - of order 100 per cm^3 -
        /// so its droplets grow large. Continental air carries several hundred
        /// per cm^3, so the same water is divided into smaller, more numerous,
        /// more reflective droplets. That is the Twomey effect, and with the
        /// radius derived it emerges instead of being asserted.</summary>
        public const double MaritimeDroplets = 1.0e8;      // 100 per cm^3
        public const double ContinentalDroplets = 6.0e8;   // 600 per cm^3

        /// <summary>Effective radius at which droplets start falling out as rain.
        ///
        /// Geerts' cloud physics notes put the "rainout" layer where the
        /// effective radius stabilises at about 20-25 microns: collision and
        /// coalescence become efficient there, and further condensate leaves as
        /// precipitation rather than accumulating. This is what stops liquid
        /// water growing without limit, and without it a 6 km cloud reached
        /// 11 g/m^3 and an optical depth of 2,566 - against an observed
        /// cumulonimbus range of 1-3 g/m^3.</summary>
        public const double RainoutRadius = 22.5e-6;

        /// <summary>Effective radius of cloud ice, m. Ice crystals are far larger
        /// than droplets - 20 to 60 microns is the usual span - so the same mass
        /// of water substance is much less opaque once it glaciates. This is why
        /// a thunderstorm anvil is thin and fibrous rather than a solid wall.</summary>
        public const double IceRadius = 30e-6;

        /// <summary>Observed ceiling on suspended liquid water, kg/m^3.
        ///
        /// Said plainly: this is an OBSERVATIONAL BOUND, not a derivation, and
        /// it is the one number in this file that is not reasoned from a
        /// mechanism. Geerts' cloud physics notes give cumulonimbus liquid water
        /// content as 1-3 g/m^3 while growing and 1.0-1.5 while dissipating, and
        /// nothing in cloud is observed to carry much more.
        ///
        /// The coalescence cap above handles clean maritime air correctly - it
        /// bites at 3.6 g/m^3, just past the observed range. It does NOT bite
        /// for polluted continental air, where several hundred nuclei per cm^3
        /// keep the droplets small: the derivation puts the cap at 21.5 g/m^3,
        /// six times anything measured. The reason is real physics this model
        /// does not have - above the freezing level water is removed by riming
        /// onto graupel and hail, which does not care how small the droplets
        /// are. Until that exists, this bound stands in for it, and is labelled
        /// as what it is rather than buried in a tuning constant.</summary>
        public const double ObservedMaxLwc = 3.5e-3;

        /// <summary>Ratio of effective to volume-mean radius for a cloud droplet
        /// distribution. Measured values cluster near 1.1 for the modestly broad
        /// spectra found in warm cloud.</summary>
        public const double EffectiveToVolumeRadius = 1.1;

        /// <summary>Effective radius from the water actually present, m.
        ///
        /// LWC = N * (4/3) pi rho_w r_v^3 with N fixed by the aerosol, so
        /// r_v = (3 LWC / (4 pi rho_w N))^(1/3) and r_e is a little larger.
        /// Above the freezing level the condensate is ice and the size is set by
        /// crystal habit rather than by this relation.</summary>
        public double EffRadiusAt(double heightM)
        {
            if (heightM >= FreezingM && FreezingM > 0.0) return IceRadius;
            double lwc = LwcAt(heightM);
            if (lwc <= 0.0 || DropletNumber <= 0.0) return 0.0;
            double rv = Math.Pow(3.0 * lwc
                / (4.0 * Math.PI * Const.RhoWater * DropletNumber), 1.0 / 3.0);
            return rv * EffectiveToVolumeRadius;
        }

        /// <summary>The liquid water content at which this air's droplets reach
        /// the rainout radius. Above it, water leaves as rain.</summary>
        public double RainoutLwc
        {
            get
            {
                double rv = RainoutRadius / EffectiveToVolumeRadius;
                return DropletNumber * (4.0 / 3.0) * Math.PI
                       * Const.RhoWater * rv * rv * rv;
            }
        }

        /// <summary>Representative droplet radius for this cloud, m - what the
        /// renderer gets when it wants one number. Taken at mid-cloud.</summary>
        public double EffRadiusM
        {
            get { return EffRadiusAt((BaseM + TopM) * 0.5); }
        }

        /// <summary>Liquid water content at a height above the surface, kg/m^3.
        /// Zero outside the cloud, which is what makes a flat base a flat base.</summary>
        public double LwcAt(double heightM)
        {
            if (heightM <= BaseM || heightM >= TopM) return 0.0;
            double d = heightM - BaseM;
            double adiabatic = LwcSlope * d;
            double mixed = 1.0 - EntrainFrac * (1.0 - Math.Exp(-d / Math.Max(EntrainScaleM, 1.0)));
            double lwc = Math.Max(adiabatic * Math.Max(mixed, 0.0), 0.0);
            // PRECIPITATION. Once the droplets are big enough to collide and
            // coalesce, extra condensate falls out instead of piling up, so the
            // water content levels off. Deep cloud is wet, not unboundedly wet.
            double cap = Math.Min(RainoutLwc, ObservedMaxLwc);
            // Above the freezing level the condensate glaciates, and ice does
            // not stay suspended the way water does. Same ceiling the plume
            // integration uses, so the compact form cannot disagree with it.
            if (FreezingM > 0.0 && heightM > FreezingM)
            {
                double frozen = Math.Min((heightM - FreezingM) / 3000.0, 1.0);
                cap = cap * (1.0 - frozen) + Plume.GlaciatedMaxCondensate * frozen;
            }
            if (cap > 0.0 && lwc > cap) lwc = cap;
            return lwc;
        }

        /// <summary>Extinction per metre at a height. No tuning: this is
        /// 3*LWC/(2*rho_w*r_eff), the same relation that gives cloud optical
        /// depth from liquid water path.</summary>
        public double ExtinctionAt(double heightM)
        {
            return Thermo.ExtinctionCoefficient(LwcAt(heightM), EffRadiusAt(heightM));
        }

        /// <summary>Optical depth straight up through the whole cloud.</summary>
        public double VerticalOpticalDepth(int steps = 200)
        {
            if (TopM <= BaseM) return 0.0;
            double dz = (TopM - BaseM) / steps, tau = 0.0;
            for (int i = 0; i < steps; i++)
                tau += ExtinctionAt(BaseM + dz * (i + 0.5)) * dz;
            return tau;
        }

        /// <summary>Build the compact profile by actually raising an ENTRAINING
        /// PLUME and reading what came out.
        ///
        /// This used to raise a sealed parcel, and that is what made every cloud
        /// in the model a tower. A sealed parcel mixes dry air into its liquid
        /// water but never into its temperature, so it keeps the undilute moist
        /// adiabat's buoyancy and nothing can stop it. Plume.cs has the measured
        /// consequences; the short version is that a 15 C / 13 C marine airmass
        /// produced a 6,650 m deck carrying 18.3 kg/m2 of water, against an
        /// observed 320 m and 40-150 g/m2.
        ///
        /// The radius is the one new input, and it is the honest one: a cloud's
        /// depth is set by how wide it is, because entrainment goes as 0.2/R.
        /// The default is the dominant size in Stull's measured distribution.</summary>
        public static CloudProfile FromSounding(Sounding s, bool maritime = false,
                                                double radiusM = Plume.TypicalRadius)
        {
            double dropletN = maritime ? MaritimeDroplets : ContinentalDroplets;
            const double step = 20.0;
            var pl = Plume.Rise(s, radiusM, 20000.0, step, dropletN);

            double baseM = Plume.Base(pl);
            if (double.IsNaN(baseM)) baseM = Parcel.CloudBase(s);
            double topM = Plume.Top(pl);
            if (topM < baseM) topM = baseM;

            // The slope is the adiabatic condensation rate, measured 200 m above
            // the base where entrainment has barely started. Reading it from the
            // plume rather than from a formula is what keeps this compact form
            // honest: WorstErrorAgainst scores it against the integration.
            double lwcProbe = 0.0, probe = baseM + 200.0;
            foreach (var l in pl)
                if (Math.Abs(l.Height - probe) <= step * 0.5 + 1e-9)
                { lwcProbe = l.Lwc; break; }
            double slope = lwcProbe > 0.0 ? lwcProbe / 200.0 : 0.0;
            if (slope <= 0.0)
            {
                // A deck thinner than the probe: take the peak instead.
                double peak = 0.0, peakZ = baseM;
                foreach (var l in pl) if (l.Lwc > peak) { peak = l.Lwc; peakZ = l.Height; }
                double d = Math.Max(peakZ - baseM, step);
                slope = peak / d;
            }

            // Entrainment, as the compact form needs it: how far BELOW the
            // straight adiabatic line the plume's own water ended up. Fitted,
            // not typed, and fitted to the integration this profile summarises.
            double depth = Math.Max(topM - baseM, step);
            // ALL THREE PARAMETERS ARE FITTED, not one.
            //
            // The compact form is lwc = slope*d*(1 - e*(1 - exp(-d/s))), which
            // has two free numbers, and this used to fix s at half the depth
            // and solve e from the top value alone. One parameter for a
            // two-parameter shape, and it was good enough only while the
            // plume's profile was nearly a straight line. Once the cumulus
            // layer stopped being saturated the profile became concave -
            // entrainment flattening it toward the top - and the worst-point
            // error against the integration went from 0.062 to 0.194 against a
            // contract of 0.15.
            //
            // So fit all three, by the measure the contract is written in: the
            // worst point, coarse sweep then one refinement. This runs once per
            // airmass, not per frame.
            //
            // The SLOPE is fitted too, within 25 per cent below and 35 above
            // the value measured 200 m off the base. That measurement was never
            // a derivation - it is the adiabatic rate read at one height, and
            // which height is a choice - and holding it fixed was what left the
            // fit stuck. Fitting it is what closed the gap: the shallow case
            // went 0.194 -> 0.153 on two parameters and -> 0.092 on three, and
            // the DEEP case, which had been carrying a note calling its 0.479
            // error large and known, came down to 0.158. Three times better
            // than before any of this.
            double entrain = 0.0, scale = Math.Max(depth * 0.5, step);
            {
                // Coarse sweep, then a refinement around the best point. The
                // coarse grid alone left the shallow case at 0.153 against a
                // contract of 0.15 - close enough to be worth one more pass
                // rather than widening the contract.
                double bestErr = double.MaxValue;
                double sLo = depth * 0.08, sHi = depth * 2.84;
                double eLo = 0.0, eHi = 1.0;
                double gLo = slope * 0.75, gHi = slope * 1.35, bestG = slope;
                // THE EXPONENTIAL DOES NOT DEPEND ON TWO OF THE THREE LOOPS,
                // and that is worth four and a half million operations a call.
                //
                // The fit is g2 * d2 * max(1 - e2 * (1 - exp(-d2/s2)), 0), and
                // the only expensive term in it is that exp - which is a
                // function of the LEVEL and of s2 alone. It was sitting inside
                // the e2 loop, 65 deep, inside the g2 loop, 13 deep, so every
                // one of them was computed 845 times over.
                //
                // Measured: 2 passes x 13 x 33 x 65 grid points over 81 plume
                // levels is 4,517,370 inner operations and 2.25 million calls
                // to Math.Exp. Hoisting it to a table of 33 x 81 leaves 2,673
                // per pass. The grid, the iteration order and the strictly
                // less-than comparison are all untouched, so the answer is the
                // same one - this is the same arithmetic, not done over again.
                //
                // It matters because this runs on the game thread: every
                // sample HopelessWater or HopelessHydro asks the weather
                // bridge for goes through FromSounding, and the game's log
                // caught four of them costing 11.6 ms in a single frame.
                int m = 0;
                for (int i = 0; i < pl.Count; i++)
                {
                    double dz = pl[i].Height - baseM;
                    if (dz <= 0.0 || pl[i].Height > topM) continue;
                    m++;
                }
                double[] dd = new double[m], yy = new double[m];
                {
                    int k = 0;
                    for (int i = 0; i < pl.Count; i++)
                    {
                        double dz = pl[i].Height - baseM;
                        if (dz <= 0.0 || pl[i].Height > topM) continue;
                        dd[k] = dz; yy[k] = pl[i].Lwc; k++;
                    }
                }
                double[] uTab = new double[33 * m];
                bool[] sOk = new bool[33];
                double[] sVal = new double[33];

                for (int pass = 0; pass < 2; pass++)
                {
                    double bs = scale, be = entrain, bg = bestG;
                    // One exp per (s2, level) for the whole pass.
                    for (int si = 0; si <= 32; si++)
                    {
                        double s2 = sLo + (sHi - sLo) * si / 32.0;
                        sVal[si] = s2;
                        sOk[si] = !(s2 < step);
                        if (!sOk[si]) continue;
                        int off = si * m;
                        for (int k = 0; k < m; k++)
                            uTab[off + k] = 1.0 - Math.Exp(-dd[k] / s2);
                    }
                    for (int gi = 0; gi <= 12; gi++)
                    {
                    double g2 = gLo + (gHi - gLo) * gi / 12.0;
                    for (int si = 0; si <= 32; si++)
                    {
                        double s2 = sVal[si];
                        if (!sOk[si]) continue;
                        int off = si * m;
                        for (int ei = 0; ei <= 64; ei++)
                        {
                            double e2 = eLo + (eHi - eLo) * ei / 64.0;
                            double worst = 0.0;
                            for (int k = 0; k < m; k++)
                            {
                                double mix = 1.0 - e2 * uTab[off + k];
                                double fit = g2 * dd[k] * Math.Max(mix, 0.0);
                                double err = fit - yy[k];
                                if (err < 0.0) err = -err;
                                if (err > worst) worst = err;
                            }
                            if (worst < bestErr)
                            { bestErr = worst; bs = s2; be = e2; bg = g2; }
                        }
                    }
                    }
                    scale = bs; entrain = be; bestG = bg;
                    double sw = (sHi - sLo) / 16.0, ew = (eHi - eLo) / 16.0;
                    sLo = Math.Max(scale - sw, step); sHi = scale + sw;
                    eLo = Math.Max(entrain - ew, 0.0);
                    eHi = Math.Min(entrain + ew, 1.0);
                    double gw = (gHi - gLo) / 6.0;
                    gLo = bestG - gw; gHi = bestG + gw;
                }
                slope = bestG;
            }

            double freezing = 0.0;
            foreach (var l in pl) if (l.Temp <= 0.0) { freezing = l.Height; break; }

            // CAPE from the plume's own buoyancy: the work the atmosphere did on
            // it, which is the definition.
            double cape = 0.0;
            foreach (var l in pl) if (l.Buoyancy > 0.0) cape += l.Buoyancy * step;

            // How much of the cloud is above the lid. A deck that stops at the
            // inversion is flat-topped stratiform; one that punches through it is
            // cumuliform, and the renderer domes it.
            double above = Math.Max(topM - Math.Max(s.InversionHeight, baseM), 0.0);
            double cumuliform = depth > 0.0 ? Math.Min(above / depth, 1.0) : 0.0;

            return new CloudProfile
            {
                BaseM = baseM,
                TopM = topM,
                LwcSlope = slope,
                EntrainFrac = entrain,
                EntrainScaleM = scale,
                Cumuliform = cumuliform,
                DropletNumber = dropletN,
                InversionStrengthK = s.InversionStrength,
                FreezingM = freezing,
                Cape = cape,
                RadiusM = radiusM,
                PeakW = Plume.PeakW(pl)
            };
        }

        /// <summary>Largest error between this compact form and the PLUME
        /// integration it summarises, as a fraction of the peak. If this is big
        /// the shortcut is lying, and the test suite asserts a bound on it.</summary>
        public double WorstErrorAgainstPlume(List<PlumeLevel> plume)
        {
            double worst = 0.0, peak = 0.0;
            foreach (var l in plume) if (l.Lwc > peak) peak = l.Lwc;
            if (peak <= 0.0) return 0.0;
            foreach (var l in plume)
            {
                if (l.Height <= BaseM || l.Height >= TopM) continue;
                double e = Math.Abs(LwcAt(l.Height) - l.Lwc) / peak;
                if (e > worst) worst = e;
            }
            return worst;
        }

        /// <summary>Largest error between this compact form and the full parcel
        /// integration, as a fraction. If this is big the shortcut is lying.</summary>
        public double WorstErrorAgainst(List<Level> prof)
        {
            double worst = 0.0, peak = 0.0;
            foreach (var l in prof) if (l.Lwc > peak) peak = l.Lwc;
            if (peak <= 0.0) return 0.0;
            foreach (var l in prof)
            {
                if (l.Height <= BaseM || l.Height >= TopM) continue;
                double e = Math.Abs(LwcAt(l.Height) - l.Lwc) / peak;
                if (e > worst) worst = e;
            }
            return worst;
        }
    }
}
