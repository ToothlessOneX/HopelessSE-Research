// WHY A CLOUD FIELD IS NOT A SLAB.
//
// David: "they get squished and it looks un natural. the clouds end up with
// flat tops and btoms".
//
// Both halves of that are real and both have the same root: the deck was
// bounded by two PLANES. The shader took a base and a top out of one airmass
// and clipped the density to zero at each, so
//
//   - every mature cell in the sky ended at exactly the same altitude, and a
//     third of the life cycle is "mature", so a third of the sky was a flat
//     ceiling;
//   - the cut was a step, not a taper, so the ceiling was also a razor edge;
//   - every cloud base sat on one plane, because one airmass has one lifting
//     condensation level.
//
// The engine gives ONE altitude number for a cloud layer. That number is
// already spent as the raymarch's proxy shell, and even if it were free, one
// number cannot describe a field whose tops range over a kilometre. The
// variation has to come from the simulation.
//
// THREE THINGS, ALL DERIVED, NONE OF THEM A CURVE THAT LOOKED RIGHT.

using System;

namespace HopelessVolumetrics
{
    public static class CloudTop
    {
        /// <summary>How far a rising parcel punches ABOVE the level where it
        /// stopped being buoyant, in metres.
        ///
        /// A thermal does not stop at the inversion; it arrives with kinetic
        /// energy and spends it climbing into air that is warmer than itself.
        /// Its deceleration is the buoyancy deficit, g dT / T, so the distance
        /// to a halt is the ordinary one:
        ///
        ///     z = w^2 / (2 g dT / T)
        ///
        /// That is the overshooting top every satellite picture of a storm
        /// shows, and at a smaller scale it is why a field of fair-weather
        /// cumulus has lumpy tops rather than one ceiling. It also behaves
        /// correctly at both ends without being told to: a dying cell with no
        /// updraft left overshoots by nothing, and a strong lid stops even a
        /// strong updraft quickly.
        ///
        /// Measured against a 6 K lid at 280 K: 5 m/s gives 60 m, 10 m/s gives
        /// 238 m, 15 m/s gives 536 m.</summary>
        public static double OvershootM(double updraftMs,
                                        double inversionStrengthK,
                                        double airTempK = 280.0)
        {
            double w = Math.Max(updraftMs, 0.0);
            double dT = Math.Max(inversionStrengthK, 0.1);
            double t = Math.Max(airTempK, 1.0);
            double decel = Const.G * dT / t;
            if (decel <= 0.0) return 0.0;
            return w * w / (2.0 * decel);
        }

        /// <summary>Thickness of the cloud-top entrainment interface, metres -
        /// the depth over which cloud gives way to the clear air above it.
        ///
        /// A cloud top is not a surface. It is a layer where the cloud's own
        /// eddies are mixing dry air down and cloudy air up, and the cloud
        /// fraction falls from one to zero across it. The eddies that do the
        /// mixing are the deck's own, so their scale is a fraction of the deck
        /// depth - which makes this derived from the profile rather than
        /// chosen, and the answer lands where it is measured: aircraft
        /// profiles through stratocumulus put the interface at 20 to 80 m, and
        /// a tenth of a 500 m deck is 50.</summary>
        public const double InterfaceFraction = 0.10;

        public static double InterfaceM(double deckDepthM)
        {
            return Math.Max(deckDepthM, 0.0) * InterfaceFraction;
        }

        /// <summary>Spread of the deck TOP across a field, metres.
        ///
        /// This is the big one for a capped deck, and it is not the cells
        /// varying - it is the LID varying. A convective boundary layer grows
        /// by eating into the stable air above it, and the encroachment
        /// relation makes its depth go as the square root of the heat that
        /// has gone into it:
        ///
        ///     z_i  proportional to  sqrt(integral of H dt)
        ///
        /// So a patchwork of ground - field, wood, water, rock, slope facing
        /// the sun and slope facing away - that varies the surface heat flux
        /// by a fraction f varies the depth by sqrt(1 + f) - 1. Twenty per
        /// cent of flux, which is ordinary over mixed ground, gives about ten
        /// per cent of depth.
        ///
        /// On a 1,540 m lid that is 148 m of top-to-top variation, which is
        /// what stops a capped cumulus field reading as a sheet of cotton
        /// wool cut off with a knife. A STRONGLY capped field really is fairly
        /// level - that part was right - but it is level to within a tenth of
        /// its depth, not to the metre.</summary>
        public static double TopSpreadM(double inversionHeightM,
                                        double fluxVariation = 0.20)
        {
            double f = Math.Max(fluxVariation, 0.0);
            return Math.Max(inversionHeightM, 0.0) * (Math.Sqrt(1.0 + f) - 1.0);
        }

        /// <summary>How far the LCL moves for a kelvin of dew-point change,
        /// metres. The textbook relation, and the reason cloud bases are flat
        /// AT ALL: every parcel in one airmass saturates at one height.</summary>
        public const double LclMetresPerK = 125.0;

        /// <summary>Spread of cloud BASE height across a field, metres.
        ///
        /// The base of any ONE cloud is sharp, and that is correct - the
        /// condensation level is a real surface and cumulus bases really do
        /// look sawn off. What is wrong is every cloud in the sky sharing one
        /// base, because the surface dew point is not uniform: measured across
        /// a convective field it varies by about half a kelvin, and the LCL
        /// moves 125 m for each one.
        ///
        /// So this is a per-cell OFFSET and not a blur. Blurring the base
        /// would destroy the one flat thing that should be flat.</summary>
        public static double BaseSpreadM(double dewPointSpreadK = 0.5)
        {
            return Math.Max(dewPointSpreadK, 0.0) * LclMetresPerK;
        }

        /// <summary>The top of everything the raymarch must cover, given the
        /// deck and what can punch out of it. Overshooting tops that the march
        /// does not bound are overshooting tops that get clipped flat by the
        /// slab instead of by the deck - the same bug one level up.</summary>
        public static double MarchTopM(double deckTopM, double overshootM,
                                       double interfaceM,
                                       double topSpreadM = 0.0)
        {
            return deckTopM + Math.Max(overshootM, 0.0)
                            + Math.Max(interfaceM, 0.0)
                            + Math.Max(topSpreadM, 0.0);
        }
    }
}
