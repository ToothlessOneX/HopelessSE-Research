// HOPELESS SUN -- THE PHYSICS, game-free (test/SunCheck runs it offline).
//
// Overlord, 2026-10-25: "could we use our current knowledge to create a plugin to make the sun look more realistic in game?" -- then, for the
// first version: sunset colour, a real disc, physical glare, eclipses, and "an image of a more realistic sun instead of the version keen
// provides".
//
// What the game does (read out of its IL and shaders, 2026-10-25):
//   - the disc is a hard step in the deferred directional-light pass (Lighting/LightDir.hlsl -> EnvAmbient.hlsli GetSunColor: step at
//     SunDiscInnerDot = 0.9992, a disc 4.6 degrees across, nine times the real sun), never dimmed or reddened by the air;
//   - the planet's atmosphere (Transparent/Atmosphere) is ADDED over the sky; its light rays are extinguished, but the sun itself is not;
//   - the world's light is one directional light, its colour lerped toward the planet's SunColorLinear by the air's density at the camera:
//     the same colour at noon and at sunset.
// What this does instead:
//   1. THE AIR ON THE SUN. The transmittance from the camera toward the sun through the planet's atmosphere -- the renderer's own model,
//      number for number (MyAtmosphereRenderer.FillAtmosphereConstants and AtmosphereCommon.hlsli): every planet scaled to an Earth of
//      6.36e6 m, Rayleigh betas (5.8e-6, 1.35e-5, 3.31e-5) / RayleighScattering, Mie 2e-5 / MieColorScattering (x 0.9 in the
//      extinction), scale heights 8000 x RayleighHeight (toward RayleighHeightSpace above the transition) and 1200 x MieHeight, heights
//      over the ground divided by the atmosphere's scale factor. So the sun reddens and dims exactly as much as the game's own sky says
//      the air between is thick.
//   2. THE LIGHT. The game's light colour x T(sun) / T(zenith): at noon (the sun overhead) the world is lit exactly as the game tuned it;
//      as the sun sinks the light reddens and dims by the extra air, and behind the horizon it is gone.
//   3. THE DISC. 0.533 degrees across (the Sun from 1 au), limb-darkened per colour channel (quadratic law), its colour the Sun's own
//      (a 5772 K blackbody through the CIE 1931 observer to linear sRGB), extinguished per pixel by the same air.
//   4. ECLIPSES. Every body's sphere against the disc, sampled over the disc and weighted by the limb darkening: the share of the sun's
//      light still reaching the camera (a moon in front, the horizon cutting the disc at sunset). The world's light follows it.
//   5. GLARE. The eye's own point-spread function (Spencer, Shirley, Zimmerman & Greenberg 1995, "Physically-based glare effects for
//      digital images", SIGGRAPH: the photopic PSF) with the ciliary corona's radial streaks and the lenticular halo, scaled by the light
//      that actually arrives (shader: the visible share of the disc, read from the depth).
using System;
using System.Collections.Generic;
using VRageMath;

namespace HopelessCosmos
{
    /// <summary>One planet's atmosphere in the renderer's units (an Earth of 6.36e6 m).</summary>
    internal sealed class Atmo
    {
        internal const double EarthR = 6.36e6;
        internal static readonly Vector3D BetaR0 = new Vector3D(5.8e-6, 1.35e-5, 3.31e-5);
        internal const double BetaM0 = 2e-5, HR0 = 8000, HM0 = 1200;

        internal Vector3D Centre;           // world
        internal double PlanetR, AtmoR;     // world: MyPlanet.AverageRadius, MyPlanet.AtmosphereRadius
        internal string Name;
        // the settings (MyAtmosphereSettings)
        internal Vector3D RayleighScattering = Vector3D.One, MieColorScattering = Vector3D.One;
        internal double RayleighHeight = 1, RayleighHeightSpace = 1, RayleighTransitionModifier = 1, MieHeight = 1;
        internal double SeaLevelModifier = 1, AtmosphereTopModifier = 1, MieG = 0.76;

        // derived (Prepare)
        internal double PSF, ASF, RG, RA, HR, HM;
        internal Vector3D BR, BM;

        /// <summary>The renderer's constants for a camera at world point cam (MyAtmosphereRenderer.CreateAtmosphere + FillAtmosphereConstants).</summary>
        internal void Prepare(Vector3D cam)
        {
            PSF = PlanetR / EarthR;
            ASF = (AtmoR - PlanetR) / (0.5 * PlanetR);
            RG = EarthR * 1.01 * SeaLevelModifier;
            RA = EarthR * AtmoR / PlanetR * AtmosphereTopModifier;
            double d = (Centre - cam).Length();
            double thr = AtmoR * AtmosphereTopModifier * RayleighTransitionModifier;   // (scaled radius x PSF) = world
            double t = d <= thr ? 0 : d > 2 * thr ? 1 : (d - thr) / thr;
            HR = HR0 * (RayleighHeight + (RayleighHeightSpace - RayleighHeight) * t);
            HM = HM0 * MieHeight;
            BR = new Vector3D(BetaR0.X / Safe(RayleighScattering.X), BetaR0.Y / Safe(RayleighScattering.Y), BetaR0.Z / Safe(RayleighScattering.Z));
            BM = new Vector3D(BetaM0 / Safe(MieColorScattering.X), BetaM0 / Safe(MieColorScattering.Y), BetaM0 / Safe(MieColorScattering.Z));
        }
        static double Safe(double x) { return Math.Abs(x) < 1e-9 ? 1e-9 : x; }

        /// <summary>The camera is inside the atmosphere's top.</summary>
        internal bool Inside(Vector3D cam) { return (cam - Centre).LengthSquared() < AtmoR * AtmoR * AtmosphereTopModifier * AtmosphereTopModifier; }

        /// <summary>Optical depth (Rayleigh, Mie) from world point cam along unit direction dir to the atmosphere's top, in the renderer's
        /// scaled metres; hitGround: the ray meets the ground sphere first (the optical depth is then up to there).</summary>
        internal Vector2D OpticalDepth(Vector3D cam, Vector3D dir, int steps, out bool hitGround)
        {
            hitGround = false;
            Vector3D c = (Centre - cam) / PSF;                         // the camera at the origin of the scaled space
            double t0, t1;
            if (!Ray(c, dir, RA, out t0, out t1) || t1 <= 0) return Vector2D.Zero;
            double s0 = Math.Max(0, t0), s1 = t1;
            // the ground does not stop the ray here: the renderer's own light rays ignore it (its transmittance table runs to the top of
            // the air, heights under RadiusGround count as 0 -- and RadiusGround is 1 % over the planet's mean radius, so a camera on
            // the ground is "under" it). Where the planet hides the sun is Visible's business (its sphere against the disc).
            double g0, g1;
            hitGround = Ray(c, dir, RG, out g0, out g1) && g0 > 0;
            if (s1 <= s0) return Vector2D.Zero;
            // exponential atmosphere: sample densely where the air is thick (near the tangent point / the camera): split in two halves
            // around the closest approach to the centre, uniform within each (trapezoid)
            double tc = Math.Max(s0, Math.Min(s1, Vector3D.Dot(c, dir)));
            return Segment(c, dir, s0, tc, steps / 2) + Segment(c, dir, tc, s1, steps - steps / 2);
        }

        Vector2D Segment(Vector3D c, Vector3D dir, double a, double b, int n)
        {
            if (b <= a || n <= 0) return Vector2D.Zero;
            // graded steps (finer near the closest approach, which is a or b): u^2 spacing from the dense end
            double sx = 0, sy = 0;
            double prevS = a; Vector2D prevD = Density(c, dir * a);
            bool denseAtA = (dir * a - c).Length() <= (dir * b - c).Length();
            for (int i = 1; i <= n; i++)
            {
                double u = (double)i / n;
                double s = denseAtA ? a + (b - a) * u * u : b - (b - a) * (1 - u) * (1 - u);
                var d = Density(c, dir * s);
                double ds = s - prevS;
                sx += 0.5 * (d.X + prevD.X) * ds; sy += 0.5 * (d.Y + prevD.Y) * ds;
                prevS = s; prevD = d;
            }
            return new Vector2D(sx, sy);
        }

        Vector2D Density(Vector3D c, Vector3D p)
        {
            double h = Math.Max(0, ((p - c).Length() - RG) / ASF);
            return new Vector2D(Math.Exp(-h / HR), Math.Exp(-h / HM));
        }

        /// <summary>Transmittance (per channel) for an optical depth: exp(-(BR tau_R + 0.9 BM tau_M)), as AtmosphereCommon.hlsli.</summary>
        internal Vector3D Transmit(Vector2D tau)
        {
            return new Vector3D(Math.Exp(-(BR.X * tau.X + 0.9 * BM.X * tau.Y)), Math.Exp(-(BR.Y * tau.X + 0.9 * BM.Y * tau.Y)), Math.Exp(-(BR.Z * tau.X + 0.9 * BM.Z * tau.Y)));
        }

        /// <summary>Ray (origin 0, unit dir) against the sphere (centre c, radius r): the two distances.</summary>
        internal static bool Ray(Vector3D c, Vector3D dir, double r, out double t0, out double t1)
        {
            double b = Vector3D.Dot(c, dir), q = c.LengthSquared() - r * r, disc = b * b - q;
            if (disc < 0) { t0 = t1 = -1; return false; }
            double s = Math.Sqrt(disc);
            t0 = b - s; t1 = b + s;
            return true;
        }
    }

    /// <summary>A body that can stand in front of the sun.</summary>
    internal struct Occluder { internal Vector3D Centre; internal double Radius; internal string Name; }

    internal static class SunPhysics
    {
        /// <summary>The Sun's angular radius from 1 au (959.6 arcsec), rad.</summary>
        /// <summary>The sun's angular RADIUS seen from the camera (rad). Hopeless Sun had the real Sun from 1 au (959.63"); Hopeless Cosmos
        /// sets it every frame from the physical sun: asin(sun radius / distance) (Sky.At, Cosmos.Apply).</summary>
        internal static double AngularRadius = 959.63 / 3600.0 * Math.PI / 180.0;
        internal const int Steps = 256;                   // optical depth steps on the CPU (the shader uses 24)

        // ------------------------------------------------------------------ the Sun's colour
        static Vector3D _sunRgb = new Vector3D(double.NaN);
        /// <summary>A 5772 K blackbody (the Sun's effective temperature, IAU 2015 B3) seen by the CIE 1931 2-degree observer (the
        /// multi-lobe fit of Wyman, Sloan & Shirley 2013, JCGT 2(2)), in linear sRGB (IEC 61966-2-1 matrix), luminance Y = 1.</summary>
        internal static Vector3D SunRgb { get { if (double.IsNaN(_sunRgb.X)) _sunRgb = BlackbodyRgb(5772); return _sunRgb; } }

        internal static Vector3D BlackbodyRgb(double T)
        {
            double X = 0, Y = 0, Z = 0;
            for (double l = 360; l <= 830; l += 1)
            {
                double b = Planck(l * 1e-9, T);
                X += b * Xbar(l); Y += b * Ybar(l); Z += b * Zbar(l);
            }
            X /= Y; Z /= Y; Y = 1;
            double r = 3.2404542 * X - 1.5371385 * Y - 0.4985314 * Z;
            double g = -0.9692660 * X + 1.8760108 * Y + 0.0415560 * Z;
            double bb = 0.0556434 * X - 0.2040259 * Y + 1.0572252 * Z;
            return new Vector3D(r, g, bb);
        }
        static double Planck(double lam, double T) { const double h = 6.62607015e-34, c = 2.99792458e8, k = 1.380649e-23; return 2 * h * c * c / Math.Pow(lam, 5) / (Math.Exp(h * c / (lam * k * T)) - 1); }
        static double G(double x, double mu, double s1, double s2) { double t = (x - mu) / (x < mu ? s1 : s2); return Math.Exp(-0.5 * t * t); }
        internal static double Xbar(double l) { return 1.056 * G(l, 599.8, 37.9, 31.0) + 0.362 * G(l, 442.0, 16.0, 26.7) - 0.065 * G(l, 501.1, 20.4, 26.2); }
        internal static double Ybar(double l) { return 0.821 * G(l, 568.8, 46.9, 40.5) + 0.286 * G(l, 530.9, 16.3, 31.1); }
        internal static double Zbar(double l) { return 1.217 * G(l, 437.0, 11.8, 36.0) + 0.681 * G(l, 459.0, 26.0, 13.8); }

        // ------------------------------------------------------------------ limb darkening
        // Quadratic law I(mu)/I(1) = 1 - u1 (1 - mu) - u2 (1 - mu)^2, a G dwarf's coefficients (u1 0.70, u2 0.18 at 400 nm; 0.30, 0.30 at
        // 800 nm: A&A 2016, 593, A16, Table 2), linear in wavelength between: the blue limb darker than the red, as the Sun's is.
        // The channels' wavelengths: linear sRGB's primaries' dominant wavelengths (R 611, G 549, B 465 nm). The NASA image (if shipped) is
        // the continuum at 617.3 nm (SDO/HMI): its profile is divided out and each channel's put in.
        internal static readonly double[] ChannelNm = { 611, 549, 465 };
        internal const double ImageNm = 617.3;
        internal static void LdCoefficients(double nm, out double u1, out double u2)
        {
            double f = Math.Max(0, Math.Min(1, (nm - 400) / 400));
            u1 = 0.70 + (0.30 - 0.70) * f; u2 = 0.18 + (0.30 - 0.18) * f;
        }
        internal static double Ld(double nm, double mu) { double u1, u2; LdCoefficients(nm, out u1, out u2); double x = 1 - mu; return 1 - u1 * x - u2 * x * x; }
        /// <summary>The disc's mean over its centre (the flux of a disc of unit centre brightness, over pi): 1 - u1/3 - u2/6.</summary>
        internal static double LdMean(double nm) { double u1, u2; LdCoefficients(nm, out u1, out u2); return 1 - u1 / 3 - u2 / 6; }

        // ------------------------------------------------------------------ the disc against the bodies
        static double[] _sx, _sy, _sw;
        /// <summary>Points over the unit disc (a Fibonacci spiral, equal area) and their weights (limb darkening at 549 nm, summing to 1).</summary>
        internal static void DiscSamples(out double[] x, out double[] y, out double[] w)
        {
            if (_sx == null)
            {
                const int n = 512; double golden = Math.PI * (3 - Math.Sqrt(5)), sum = 0;
                _sx = new double[n]; _sy = new double[n]; _sw = new double[n];
                for (int i = 0; i < n; i++)
                {
                    double r = Math.Sqrt((i + 0.5) / n), a = i * golden;
                    _sx[i] = r * Math.Cos(a); _sy[i] = r * Math.Sin(a);
                    _sw[i] = Ld(549, Math.Sqrt(Math.Max(0, 1 - r * r))); sum += _sw[i];
                }
                for (int i = 0; i < n; i++) _sw[i] /= sum;
            }
            x = _sx; y = _sy; w = _sw;
        }

        /// <summary>The share of the sun's light (limb-darkened) that reaches world point cam past the bodies, and the mean direction of
        /// the part that does (the sun's centre when nothing covers it). A body whose sphere holds the camera counts as its horizon
        /// (a sphere through the camera).</summary>
        internal static double Visible(Vector3D cam, Vector3D sun, double alpha, IList<Occluder> bodies, out Vector3D litDir)
        {
            litDir = sun;
            if (bodies == null || bodies.Count == 0) return 1;
            Vector3D e1 = Vector3D.CalculatePerpendicularVector(sun); e1.Normalize(); var e2 = Vector3D.Cross(sun, e1);
            // the bodies that can touch the disc
            var near = new List<KeyValuePair<Vector3D, double>>();
            foreach (var b in bodies)
            {
                var rel = b.Centre - cam; double d = rel.Length();
                if (d < 1e-3) continue;
                double r = Math.Min(b.Radius, d * 0.999999);              // the camera inside: its horizon
                double ang = Math.Asin(Math.Min(1, r / d));
                var dir = rel / d;
                double sep = Math.Acos(Math.Max(-1, Math.Min(1, Vector3D.Dot(dir, sun))));
                if (sep >= ang + alpha) continue;
                near.Add(new KeyValuePair<Vector3D, double>(dir, Math.Cos(ang)));
            }
            if (near.Count == 0) return 1;
            double[] x, y, w; DiscSamples(out x, out y, out w);
            double vis = 0, ta = Math.Tan(alpha); Vector3D acc = Vector3D.Zero;
            for (int i = 0; i < x.Length; i++)
            {
                var p = sun + e1 * (x[i] * ta) + e2 * (y[i] * ta); p.Normalize();
                bool hid = false;
                foreach (var kv in near) if (Vector3D.Dot(p, kv.Key) > kv.Value) { hid = true; break; }
                if (hid) continue;
                vis += w[i]; acc += p * w[i];
            }
            if (vis > 0) { litDir = acc / vis; litDir.Normalize(); }
            return vis;
        }

        // ------------------------------------------------------------------ the air on the sun
        // MEASURED (test/SunCheck): the game's own atmosphere, integrated exactly as its shader does, gives the setting sun only 5.2 air
        // masses on EarthLike (its air is 7 % of the planet's radius deep, the real one 0.13 %) and leaves it yellow-white at the horizon:
        // Mie, which the game makes redder than blue, takes as much red as Rayleigh takes blue. The real setting sun is red because it
        // looks through about 38 air masses. So the SLANT is the real air's and the AMOUNT is the game's:
        //   T(lambda) = exp(-tau_Earth(lambda) x k(lambda) x p x m(elevation))
        //   - tau_Earth: the real zenith optical depth at sea level: Rayleigh 0.0088 lambda^-4.05 (lambda in um; Hansen & Travis 1974's
        //     fit), aerosol 0.1 (lambda / 0.55)^-1.3 (a clear continental day, Angstrom), ozone's Chappuis band (300 DU: 0.040 at 611 nm,
        //     0.027 at 549, 0.005 at 465);
        //   - k: how much more or less air THIS planet has than EarthLike, per channel, from the game's own model (the zenith optical
        //     depth at its sea level, its settings over EarthLike's settings, the same geometry): Mars' and Titan's skies stay theirs;
        //   - p: how much of it is still over the camera (the game's zenith optical depth at the camera's height over at its sea level);
        //   - m: the relative air mass at the sun's elevation (Kasten & Young 1989, Appl. Opt. 28:4735), 38 at the horizon.
        // Seen from outside every atmosphere (a station), the game's model is integrated along the ray instead.
        internal static double EarthTau(double nm)
        {
            double um = nm / 1000.0;
            double ray = 0.0088 * Math.Pow(um, -4.05), aer = 0.1 * Math.Pow(um / 0.55, -1.3);
            double oz = nm >= 600 ? 0.040 : nm >= 520 ? 0.027 + (nm - 520) / 80 * 0.013 : nm >= 465 ? 0.005 + (nm - 465) / 55 * 0.022 : 0.005;
            return ray + aer + oz;
        }
        internal static double AirMass(double elevDeg)
        {
            double z = 90 - Math.Max(0, elevDeg);
            return 1 / (Math.Cos(z * Math.PI / 180) + 0.50572 * Math.Pow(96.07995 - z, -1.6364));
        }
        /// <summary>EarthLike's atmosphere settings (PlanetGeneratorDefinitions.sbc): the reference k is measured against.</summary>
        internal static void EarthLikeSettings(Atmo a)
        {
            a.RayleighScattering = new Vector3D(100, 84, 63); a.MieColorScattering = new Vector3D(44, 62, 150);
            a.RayleighHeight = 36; a.RayleighHeightSpace = 15; a.RayleighTransitionModifier = 0.4; a.MieHeight = 200;
            a.SeaLevelModifier = 1.0; a.AtmosphereTopModifier = 1.1;
        }

        /// <summary>The game's zenith optical depth (per channel: BR tau_R + 0.9 BM tau_M) of atmosphere a at world point p.</summary>
        internal static Vector3D GameZenith(Atmo a, Vector3D p)
        {
            a.Prepare(p);
            var up = p - a.Centre; up.Normalize();
            bool g; var tau = a.OpticalDepth(p, up, Steps, out g);
            return new Vector3D(a.BR.X * tau.X + 0.9 * a.BM.X * tau.Y, a.BR.Y * tau.X + 0.9 * a.BM.Y * tau.Y, a.BR.Z * tau.X + 0.9 * a.BM.Z * tau.Y);
        }

        /// <summary>This frame's zenith optical depth over the camera per channel (tau_Earth k p) for atmosphere a, and its up.</summary>
        internal static Vector3D ZenithTau(Atmo a, Vector3D cam, out Vector3D up)
        {
            up = cam - a.Centre; double r = up.Length(); up /= r;
            var sea = a.Centre + up * a.PlanetR * a.SeaLevelModifier;
            Vector3D here = GameZenith(a, cam), there = GameZenith(a, sea);
            var refA = new Atmo { Centre = a.Centre, PlanetR = a.PlanetR, AtmoR = a.AtmoR }; EarthLikeSettings(refA);
            var earth = GameZenith(refA, sea);
            var t = new Vector3D();
            for (int c = 0; c < 3; c++)
            {
                double k = earth.GetDim(c) > 1e-12 ? there.GetDim(c) / earth.GetDim(c) : 1;
                double p = there.GetDim(c) > 1e-12 ? Math.Min(1, here.GetDim(c) / there.GetDim(c)) : 0;
                t.SetDim(c, EarthTau(ChannelNm[c]) * k * p);
            }
            a.Prepare(cam);
            return t;
        }

        /// <summary>Transmittance per channel toward direction dir for a camera under zenith optical depth tau with local up.</summary>
        internal static Vector3D Slant(Vector3D tau, Vector3D up, Vector3D dir)
        {
            double el = Math.Asin(Math.Max(-1, Math.Min(1, Vector3D.Dot(up, dir)))) * 180 / Math.PI, m = AirMass(el);
            return new Vector3D(Math.Exp(-tau.X * m), Math.Exp(-tau.Y * m), Math.Exp(-tau.Z * m));
        }

        // ------------------------------------------------------------------ the light
        /// <summary>The air between the camera and the sun, for this frame: the atmosphere the camera is in (its zenith optical depth and
        /// up, for the shader too), or none.</summary>
        internal sealed class Air { internal Atmo In; internal Vector3D Tau, Up; }

        /// <summary>What the sun's light is multiplied by at world point cam: the share of the disc not behind a body, times the air on
        /// the way, over the air straight up (the game's tuned noon: the sun overhead lights the world as the game made it). Also the
        /// transmittance itself, the air used, and the lit part's mean direction.</summary>
        internal static Vector3D LightFactor(Vector3D cam, Vector3D sun, IList<Atmo> atmos, IList<Occluder> bodies, out double visible, out Vector3D T, out Vector3D Tz, out Air air)
        {
            Vector3D lit;
            visible = Visible(cam, sun, AngularRadius, bodies, out lit);
            T = Vector3D.One; Tz = Vector3D.One; air = new Air();
            if (atmos != null)
                foreach (var a in atmos)
                {
                    if (a.Inside(cam) && air.In == null)
                    {
                        Vector3D up; var tau = ZenithTau(a, cam, out up);
                        air.In = a; air.Tau = tau; air.Up = up;
                        T *= Slant(tau, up, lit);
                        Tz *= Slant(tau, up, up);              // the same air-mass formula overhead (Kasten & Young give 0.9997 there, not 1)
                    }
                    else
                    {
                        a.Prepare(cam);
                        bool g; T *= a.Transmit(a.OpticalDepth(cam, lit, Steps, out g));
                    }
                }
            if (visible <= 0) return Vector3D.Zero;
            return new Vector3D(visible * T.X / Tz.X, visible * T.Y / Tz.Y, visible * T.Z / Tz.Z);
        }

        // ------------------------------------------------------------------ the glare (Spencer et al. 1995, photopic)
        // P(theta) = 0.384 f0 + 0.478 f1 + 0.138 f2, theta in degrees; f0 is the core (the disc itself, drawn as the disc), f1 and f2 the
        // scattered light round it. Per square degree of the field, of the light arriving.
        internal static double SpencerF1(double deg) { double t = deg + 0.02; return 20.91 / (t * t * t); }
        internal static double SpencerF2(double deg) { double t = deg + 0.02; return 72.37 / (t * t); }
        internal static double SpencerHalo(double deg) { return 0.478 * SpencerF1(deg) + 0.138 * SpencerF2(deg); }
    }
}
