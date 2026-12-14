// What happens when something flies through a cloud.
//
// A cloud is condensed water held in air that is exactly saturated. Anything
// that drags drier air into it breaks that balance and the droplets evaporate -
// which is why an aircraft leaves a CLEAR path through cloud, a distrail, the
// visual opposite of a contrail. Two mechanisms are documented:
//
//   - warming and mixing: the wake entrains subsaturated air, the droplets
//     evaporate to restore saturation, and the gap closes again as the cloud
//     mixes back;
//   - glaciation: in supercooled cloud, the turbulence and the exhaust nuclei
//     freeze droplets, the ice grows at the expense of the remaining liquid and
//     falls out. That hole does not simply close - the water has left.
//
// So this is not a decal stamped on the cloud. It is water leaving a volume,
// and how much leaves depends on how dry the surrounding air is.
using System;

namespace HopelessVolumetrics
{
    /// <summary>The track of something that passed through cloud.</summary>
    public struct Wake
    {
        public double X, Y, Z;        // where it happened
        public double Time;           // when, seconds
        public double CoreRadius;     // m, the disturbed core at the moment of passage
        public double Strength;       // 0..1, how much air it stirred in

        /// <summary>Turbulence spreads and weakens. The disturbed radius grows
        /// roughly as the square root of time, as turbulent diffusion does.</summary>
        public double RadiusAt(double now)
        {
            double age = Math.Max(now - Time, 0.0);
            return CoreRadius * Math.Sqrt(1.0 + age / 8.0);
        }

        /// <summary>How much mixing is still going on. Decays as the wake spreads
        /// out and the cloud closes back over it.</summary>
        public double MixingAt(double now, double closeSeconds)
        {
            double age = Math.Max(now - Time, 0.0);
            if (age >= closeSeconds) return 0.0;
            return Strength * Math.Exp(-age / (closeSeconds * 0.35));
        }
    }

    public static class Disturbance
    {
        /// <summary>Supercooled cloud, below freezing but still liquid, loses its
        /// water for good once it is seeded: the ice grows and falls out. A hole
        /// punched there stays open far longer than one in warm cloud.</summary>
        public const double WarmCloseSeconds = 25.0;
        public const double SupercooledCloseSeconds = 300.0;

        public static double CloseTimeFor(double tempC)
        {
            return tempC < 0.0 ? SupercooledCloseSeconds : WarmCloseSeconds;
        }

        /// <summary>How much liquid water a parcel of cloud loses when a fraction
        /// of subsaturated environmental air is mixed into it.
        ///
        /// Mixing f of air carrying a saturation deficit d (kg of vapour short of
        /// saturation, per kg of air) evaporates rho*f*d of liquid - or all of it,
        /// if there is less water there than the deficit can take.</summary>
        public static double Evaporated(double lwcKgPerM3, double airDensity,
                                        double mixFraction, double saturationDeficit)
        {
            if (lwcKgPerM3 <= 0.0 || mixFraction <= 0.0 || saturationDeficit <= 0.0) return 0.0;
            double canTake = airDensity * mixFraction * saturationDeficit;
            return Math.Min(lwcKgPerM3, canTake);
        }

        /// <summary>Saturation deficit of the air outside the cloud, kg/kg.
        /// Saturated surroundings cannot evaporate anything - which is why a hole
        /// punched in cloud sitting in moist air closes almost at once.</summary>
        public static double SaturationDeficit(double tempC, double pressureHpa, double envRh)
        {
            double ws = Thermo.SaturationMixingRatio(tempC, pressureHpa);
            double w = Thermo.MixingRatio(pressureHpa,
                        Thermo.SaturationVapourPressure(tempC) * Math.Min(Math.Max(envRh, 0.0), 1.0));
            return Math.Max(ws - w, 0.0);
        }

        /// <summary>Liquid water remaining at a point, given everything that has
        /// recently been through it. Distance falls off as a Gaussian across the
        /// wake, because that is how a turbulent wake mixes.</summary>
        public static double RemainingLwc(double lwcKgPerM3, double tempC, double pressureHpa,
                                          double envRh, double airDensity,
                                          Wake[] wakes, int count,
                                          double px, double py, double pz, double now)
        {
            if (lwcKgPerM3 <= 0.0 || wakes == null) return lwcKgPerM3;
            double deficit = SaturationDeficit(tempC, pressureHpa, envRh);
            if (deficit <= 0.0) return lwcKgPerM3;
            double close = CloseTimeFor(tempC);

            double lwc = lwcKgPerM3;
            for (int i = 0; i < count && i < wakes.Length; i++)
            {
                double mixing = wakes[i].MixingAt(now, close);
                if (mixing <= 0.0) continue;
                double r = wakes[i].RadiusAt(now);
                double dx = px - wakes[i].X, dy = py - wakes[i].Y, dz = pz - wakes[i].Z;
                double d2 = dx * dx + dy * dy + dz * dz;
                double fall = Math.Exp(-d2 / (2.0 * r * r));
                if (fall < 1e-3) continue;
                lwc -= Evaporated(lwc, airDensity, mixing * fall, deficit);
                if (lwc <= 0.0) return 0.0;
            }
            return lwc;
        }
    }
}
