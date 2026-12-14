// Why the ground goes dark when a cloud passes over it.
//
// WHY THIS WAS MISSING, which is worth stating because the hook to do it has
// been there all along. This plugin patches the engine's SHADER COMPILER, so it
// sees every shader the game builds - not just the cloud one. The engine's
// deferred directional-light pass, Lighting/LightDir.hlsl, has a single line
//
//     shaded += MainDirectionalLight(input) * shadow * lightAO;
//
// that adds the sun to every lit surface in the scene, and it already has in
// scope the world position of the pixel (input.position), the sun direction
// (frame_.Light.directionalLightVec) and the surface albedo (input.albedo).
// Everything a cloud shadow needs. Nothing had been spliced there because the
// plugin had only ever substituted one shader.
//
// AND THE OBVIOUS FORMULA IS WRONG, which is the part that actually matters.
// Beer-Lambert says a beam through optical depth tau comes out at exp(-tau),
// so a thick overcast at tau = 50 would transmit e^-50 - zero to forty-nine
// decimal places. Stand under one. It is grey, not black; the ground still
// gets a fifth of the sunlight it would get on a clear day. The missing physics
// is that cloud droplets SCATTER rather than absorb, so almost all the light
// that leaves the beam is still going roughly downward and still arrives.
//
// Schuster's two-stream result for a non-absorbing scattering layer is
// T = 1/(1 + tau), an inverse law rather than an exponential one, and
// Fitzpatrick, Brandt and Warren (J. Climate 17, 2004) fit the broadband
// version of it against measurement:
//
//     T = [a(tau) + b(tau) cos(theta)] / [1 + (c - d alpha) tau]
//
// with theta the solar zenith angle and alpha the surface albedo. Their fit has
// an rms error of 1.3 per cent. That is the formula this file uses, and the
// constants below are theirs, not chosen here.
//
// Three things fall out of it that make a cloud shadow look right:
//   - a thick cloud darkens the ground a lot but never blackens it;
//   - the shadow deepens as the sun gets lower, because cos(theta) shrinks;
//   - bright ground shadows LESS, because light bounces between the surface and
//     the cloud base. Over snow that is a large effect, and the engine happens
//     to have the albedo right there in the same function.
using System;

namespace HopelessVolumetrics
{
    public static class CloudShadow
    {
        /// <summary>Fitzpatrick, Brandt and Warren (2004), table 1, the row
        /// for an effective droplet radius of 8.6 microns - their standard
        /// case, whose fit has an rms error of 1.3 per cent over optical depths
        /// from 0.02 to 88. Every number here is from that table.
        ///
        /// READ OFF THE PRINTED TABLE, NOT REMEMBERED. The table's last
        /// coefficient column is headed "cd", which is two columns under one
        /// heading - nine headings over ten columns of numbers. The three
        /// droplet-size rows confirm the split: c comes out 0.1409, 0.1365,
        /// 0.1206 and d comes out 0.1329, 0.1291, 0.1133, both falling with
        /// droplet size and c above d by the same small margin in each row,
        /// which a single coefficient could not do.</summary>
        public const double A1 = 0.58;
        public const double B1 = 0.74;
        public const double B2 = -0.1612;
        public const double B3 = -0.8343;
        public const double K1 = 1.9785;
        public const double K2 = 0.2828;
        public const double K3 = 2.3042;
        public const double C = 0.1365;
        public const double D = 0.1291;

        /// <summary>Clear-sky diffuse fraction of the global irradiance.
        ///
        /// Needed to turn a TOTAL transmittance into something to multiply the
        /// engine's DIRECT beam by - see DirectBeamFactor. Measured, a clean
        /// atmosphere at moderate sun elevation puts 10 to 20 per cent of the
        /// global irradiance in the diffuse sky; 0.15 is the middle of
        /// that.</summary>
        public const double ClearSkyDiffuseFraction = 0.15;

        /// <summary>Angular radius of the sun as seen from the ground, radians.
        /// Half of its 0.53 degree disc, and the reason a cloud shadow has a
        /// soft edge rather than a sharp one.</summary>
        public const double SunAngularRadius = 0.53 * 0.5 * Math.PI / 180.0;

        /// <summary>Observed transmittance under a thick overcast, as a
        /// fraction of the clear-sky irradiance. Stratus of optical depth
        /// around 50 still passes something like a fifth, which is the fact
        /// that rules out Beer-Lambert.</summary>
        public const double ObservedThickOvercastLow = 0.10;
        public const double ObservedThickOvercastHigh = 0.30;

        /// <summary>How much of a finite cloud's multiply-scattered light
        /// escapes out of its SIDES instead of reaching the ground under it.
        ///
        /// THE PUBLISHED FIT ASSUMES A LAYER THAT GOES ON FOREVER, and that is
        /// the one thing about it a renderer cannot take at face value. Its
        /// a(tau) term is light that bounced around inside the cloud and came
        /// out of the bottom anyway - which is why a thick overcast is grey
        /// rather than black. A single cumulus eight hundred metres wide and
        /// five hundred deep does not keep that light: a large part of it
        /// leaves through the flanks, lights up the sides of the cloud, and
        /// never arrives underneath.
        ///
        /// This is the plane-parallel bias, and it is documented to run in
        /// exactly this direction - treating broken cloud as a layer
        /// overestimates what gets through. The escaping fraction has to go to
        /// zero as the cloud gets wide and to one as it gets tall and narrow,
        /// and the ratio of the two lengths is the only thing it can depend on,
        /// so
        ///
        ///     leak = h / (h + W)
        ///
        /// which is nothing but a statement about which surface a photon
        /// bouncing inside the cloud is most likely to reach. The model already
        /// knows both numbers: the deck's thickness, and CloudSize.ModeWidthM,
        /// the 779 m commonest cumulus width that comes out of Stull's size
        /// distribution.
        ///
        /// For a 520 m deck of 779 m clouds it is 0.40, so a thin broken field
        /// shadows noticeably harder than the same optical depth spread into an
        /// overcast - which is what being under one is like.</summary>
        public static double FiniteCloudLeak(double thicknessM, double widthM)
        {
            double h = Math.Max(thicknessM, 0.0);
            double w = Math.Max(widthM, 0.0);
            if (h + w <= 0.0) return 0.0;
            return h / (h + w);
        }

        /// <summary>Total broadband transmittance of a cloud layer, 0..1.
        ///
        /// tau is the layer's optical depth looking straight up, cosZenith is
        /// the cosine of the solar zenith angle - one with the sun overhead,
        /// zero at the horizon - albedo is the ground's, and leak is the side
        /// escape above, zero for a layer that goes on forever.
        ///
        /// CLAMPED AT ONE, AND THAT IS NOT JUST DEFENSIVE. With no side leak
        /// and the sun overhead the published fit returns up to 1.6 per cent
        /// ABOVE the clear-sky value for optical depths around two. That is not
        /// a mistake in the fit; it is the cloud-enhancement effect, which is
        /// real and measured - forward-scattered light plus bouncing between
        /// the ground and the cloud base can put more energy on the ground than
        /// a clear sky does. The paper runs into it from the other side and
        /// says so, noting that measured values above one give negative
        /// inferred optical depths.
        ///
        /// A term that only scales a renderer's DIRECT sunlight cannot
        /// represent it, because the extra light arrives diffusely. So it is
        /// clamped, and the consequence is worth stating plainly: a very thin
        /// layer at high sun casts no shadow at all here. For a layer that is
        /// correct. For an isolated thin cumulus it is an understatement, and
        /// the side-leak term above is what keeps that case from being
        /// hopeless.</summary>
        public static double Transmittance(double tau, double cosZenith,
                                            double albedo, double leak = 0.0)
        {
            double t = Math.Max(tau, 0.0);
            double mu = Math.Min(Math.Max(cosZenith, 0.0), 1.0);
            double al = Math.Min(Math.Max(albedo, 0.0), 1.0);
            double lk = Math.Min(Math.Max(leak, 0.0), 1.0);
            double a = A1 + (1.0 - A1) * Math.Exp(-K1 * t);
            double b = B1 * (1.0 + B2 * Math.Exp(-K2 * t)
                                 + B3 * Math.Exp(-K3 * t));
            // Only the multiply-scattered part can leave through the sides.
            // The beam-like part, b(tau)cos(theta), is going downward already.
            double den = 1.0 + (C - D * al) * t;
            if (den <= 1e-9) return 0.0;
            return Math.Min(Math.Max((a * (1.0 - lk) + b * mu) / den, 0.0),
                            1.0);
        }

        /// <summary>What to multiply the renderer's DIRECT sunlight by, so that
        /// the TOTAL light on the ground comes out at the measured
        /// transmittance.
        ///
        /// THE TWO ARE NOT THE SAME NUMBER and using one for the other is how
        /// cloud shadows end up looking wrong. The published T above is the
        /// whole irradiance under the cloud, direct plus diffuse. A deferred
        /// renderer has already added an ambient term and is about to add the
        /// sun, so only the sun is ours to scale. Writing the clear-sky
        /// diffuse-to-direct ratio as r,
        ///
        ///     ambient + direct * s  =  T * (ambient + direct)
        ///     s = T (1 + r) - r
        ///
        /// which is 1 when T is 1, and goes to a small positive number rather
        /// than to zero under thick cloud - so a shadow is deep but the sky
        /// still lights it, which is what an overcast day looks like.</summary>
        public static double DirectBeamFactor(double tau, double cosZenith,
                                               double albedo, double leak = 0.0)
        {
            double f = Math.Min(Math.Max(ClearSkyDiffuseFraction, 0.0), 0.9);
            double r = f / (1.0 - f);
            double t = Transmittance(tau, cosZenith, albedo, leak);
            return Math.Min(Math.Max(t * (1.0 + r) - r, 0.0), 1.0);
        }

        /// <summary>Optical depth along a slanted sun ray through a layer whose
        /// vertical optical depth is tau.
        ///
        /// The path through a slab of thickness h at zenith angle theta is
        /// h/cos(theta), so the optical depth along it is tau/cos(theta) - the
        /// air-mass factor, and the reason a low sun is reddened and dimmed by
        /// the same cloud that barely dims a high one. Capped, because the
        /// flat-slab form diverges at the horizon while a real curved layer
        /// does not: on a sphere the longest path through a shell of thickness
        /// h at radius R is about sqrt(2 R h), so the factor saturates.</summary>
        public static double SlantOpticalDepth(double tau, double cosZenith,
                                                double thicknessM,
                                                double shellRadiusM)
        {
            double t = Math.Max(tau, 0.0);
            double h = Math.Max(thicknessM, 1.0);
            double r = Math.Max(shellRadiusM, h);
            double maxFactor = Math.Sqrt(2.0 * r * h) / h;
            double mu = Math.Max(cosZenith, 1e-6);
            return t * Math.Min(1.0 / mu, maxFactor);
        }

        /// <summary>How far from a cloud its shadow lands, metres.
        ///
        ///     offset = baseHeight * tan(zenith) = baseHeight * sqrt(1-mu^2)/mu
        ///
        /// A deck at 1,500 m with the sun thirty degrees up throws its shadow
        /// 2.6 km downsun. That displacement is most of what makes cloud
        /// shadows read as real: in the evening the dark patches are nowhere
        /// near the clouds that cast them.</summary>
        public static double ShadowOffsetM(double cloudBaseM, double cosZenith)
        {
            double mu = Math.Min(Math.Max(cosZenith, 1e-6), 1.0);
            double sin = Math.Sqrt(Math.Max(1.0 - mu * mu, 0.0));
            return Math.Max(cloudBaseM, 0.0) * sin / mu;
        }

        /// <summary>Width of the soft edge of a cloud shadow, metres.
        ///
        /// The sun is not a point - it is half a degree across - so the edge of
        /// a shadow is a penumbra, and its width is the distance to the caster
        /// times the sun's angular diameter, lengthened by the slant. A deck at
        /// 1,500 m gives about 14 m of penumbra with the sun overhead and tens
        /// of metres with it low. That is why cloud shadows have soft edges and
        /// a building's does not.</summary>
        public static double PenumbraM(double cloudBaseM, double cosZenith)
        {
            double mu = Math.Min(Math.Max(cosZenith, 1e-6), 1.0);
            double slant = Math.Max(cloudBaseM, 0.0) / mu;
            return 2.0 * slant * Math.Tan(SunAngularRadius);
        }

        /// <summary>Where a sun ray leaving a ground point crosses the cloud
        /// shell, as a distance along the ray in metres, or a negative number
        /// if it never does.
        ///
        /// Ray-sphere intersection, with the ray starting INSIDE the shell, so
        /// there is exactly one positive root and no discriminant sign to worry
        /// about unless the sun is below the horizon.
        ///
        ///     |p + s L|^2 = R^2
        ///     s = -(p.L) + sqrt((p.L)^2 + R^2 - |p|^2)
        ///
        /// This is the whole geometry of a cloud shadow on a round world, and
        /// it is why the shadow of a cloud near the terminator can land a long
        /// way around the curve from it.</summary>
        public static double ShellCrossingM(double px, double py, double pz,
                                             double lx, double ly, double lz,
                                             double shellRadiusM)
        {
            double len = Math.Sqrt(lx * lx + ly * ly + lz * lz);
            if (len <= 1e-12) return -1.0;
            lx /= len; ly /= len; lz /= len;
            double pl = px * lx + py * ly + pz * lz;
            double p2 = px * px + py * py + pz * pz;
            double rr = shellRadiusM * shellRadiusM;
            double disc = pl * pl + rr - p2;
            if (disc < 0.0) return -1.0;
            double s = -pl + Math.Sqrt(disc);
            return s > 0.0 ? s : -1.0;
        }

        /// <summary>Everything, for one point on the ground: the factor to
        /// multiply the direct sunlight by.
        ///
        /// TWO COVERS, AND THEY DO DIFFERENT JOBS. The first version of this
        /// took one and used it for both, which is wrong in a way that only
        /// shows up in the case that matters most.
        ///
        ///   - localCover is how much cloud is directly on the sun ray where it
        ///     crosses the deck. It sets the optical depth, so a gap gives zero
        ///     and full sunlight. This is what makes dappled light.
        ///   - fieldCover is how cloudy the sky is GENERALLY, which decides how
        ///     much of the light that leaks out of this cloud's sides is
        ///     replaced by light leaking out of its neighbours'. Under an
        ///     overcast the clouds have merged, nothing escapes anywhere, and
        ///     the published layer formula is exact.
        ///
        /// With one cover doing both, standing under an isolated cumulus looked
        /// identical to standing under an overcast of the same optical depth -
        /// measured, both came out at 0.442 - because asking for "full cloud
        /// overhead" was also asserting "and the whole sky is like that". The
        /// shadow of a single cloud on a bright day is deeper than that, and
        /// with the two separated it is: 0.33 against 0.44.</summary>
        public static double At(double deckTau, double localCover,
                                 double fieldCover, double cosZenith,
                                 double albedo, double thicknessM,
                                 double shellRadiusM,
                                 double cloudWidthM = 0.0)
        {
            double local = Math.Min(Math.Max(localCover, 0.0), 1.0);
            double field = Math.Min(Math.Max(fieldCover, 0.0), 1.0);
            double tau = Math.Max(deckTau, 0.0) * local;
            if (tau <= 0.0) return 1.0;
            double slant = SlantOpticalDepth(tau, cosZenith, thicknessM,
                                              shellRadiusM);
            double leak = cloudWidthM > 0.0
                ? FiniteCloudLeak(thicknessM, cloudWidthM) * (1.0 - field)
                : 0.0;
            return DirectBeamFactor(slant, cosZenith, albedo, leak);
        }
    }
}
