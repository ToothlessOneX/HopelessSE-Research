// WHETHER A BODY HAS CLOUDS AT ALL.
//
// David: "clouds seem to be applying themselves to every body including moons.
// not every body has clouds in real life. you need to fix that. this is also
// causing unneccisary gpu memory usage".
//
// He is right twice over. A cloud is condensed volatile suspended in a gas, so
// a body with no gas cannot have one - the Moon, Mercury, Ceres, every airless
// rock - and drawing a volumetric raymarch over such a body is not merely
// wrong, it is a per-body cost in draw calls, pixel shading and bound textures
// for something that should not be there.
//
// WHAT THIS DOES NOT DO IS PICK A THRESHOLD. The question "does this body have
// clouds" is one the model already answers: build the airmass at that body's
// surface pressure and ask whether any condensate forms. If the profile comes
// back with no depth and no optical depth, there is no cloud to draw, and a
// renderer drawing one is drawing something the simulation says is not there.
//
// MEASURED, sweeping the atmosphere's density against the Earth value:
//
//     density   surface P    deck depth   optical depth   cloud?
//      0.000       0.0 hPa        -             -         no atmosphere
//      0.005       5.1            150 m        0.00       none
//      0.020      20.3              0 m        0.00       none
//      0.050      50.7              0 m        0.00       none
//      0.100     101.3           6080 m       70.96       YES
//      0.500     506.6            820 m       41.20       YES
//      1.000    1013.3            780 m       51.85       YES
//
// So the boundary falls between a twentieth and a tenth of Earth's density,
// and it is the physics that puts it there rather than this file.
//
// WHERE THIS IS OUT OF ITS DEPTH, stated plainly: the profile is built from a
// model validated against Earth-like pressures, and below about a tenth of an
// atmosphere its answers wobble - 150 m of deck at 0.005 and none at all at
// 0.02 is not a trend, it is noise at the edge of what it knows. That does not
// matter for the decision being made here, because every one of those answers
// is "no usable cloud", which is the right call for a near-vacuum however
// imprecisely it is reached. It would matter if anyone tried to read a deck
// depth off it down there.

using System;

namespace HopelessVolumetrics
{
    public static class CloudPresence
    {
        /// <summary>Below this optical depth it cannot be seen: a layer at
        /// 0.05 transmits 95 per cent of the light through it, which is
        /// indistinguishable from clear sky and costs a full raymarch to
        /// draw.</summary>
        public const double MinOpticalDepth = 0.05;

        /// <summary>Does a body with this atmosphere and this airmass have
        /// clouds? `why` always says what decided it, because this switches a
        /// visible feature off and a silent switch is a bug report.</summary>
        public static bool HasClouds(double surfacePressureHpa,
                                     double surfaceTempC, double dewPointC,
                                     bool maritime, out string why)
        {
            if (!(surfacePressureHpa > 0.0))
            {
                why = "no atmosphere: a body with no gas cannot hold a cloud";
                return false;
            }
            if (dewPointC > surfaceTempC) dewPointC = surfaceTempC;

            var s = Sounding.Standard(surfaceTempC, dewPointC);
            s.SurfacePressure = surfacePressureHpa;

            CloudProfile p;
            try { p = CloudProfile.FromSounding(s, maritime); }
            catch (Exception)
            {
                why = "the airmass would not solve at "
                    + surfacePressureHpa.ToString("F1") + " hPa";
                return false;
            }

            // ONE TEST, AND IT IS "CAN IT BE SEEN". A depth floor was here
            // too and it was dead: no density produces a deck under ten metres
            // that is also optically thick enough to see, so the optical depth
            // caught every case first. It would also have been WRONG where it
            // did fire - a five metre deck at optical depth one is a thin
            // cloud, not an absent one - so the redundant guard was removed
            // rather than given a test.
            double depth = p.TopM - p.BaseM;
            double tau = depth > 0.0 ? p.VerticalOpticalDepth() : 0.0;
            if (tau < MinOpticalDepth)
            {
                why = depth <= 0.0
                    ? "nothing condenses at "
                      + surfacePressureHpa.ToString("F1") + " hPa"
                    : "what condenses is invisible: optical depth "
                      + tau.ToString("F3") + " over "
                      + depth.ToString("F0") + " m";
                return false;
            }
            why = "a " + depth.ToString("F0") + " m deck at optical depth "
                + tau.ToString("F1") + ", from " + surfacePressureHpa.ToString("F0")
                + " hPa";
            return true;
        }

        /// <summary>The surface pressure a body has, given the game's
        /// atmosphere density multiplier - 1.0 being Earth's.</summary>
        public static double PressureFromDensity(double density)
        {
            return Const.P0 * Math.Max(density, 0.0);
        }
    }
}
