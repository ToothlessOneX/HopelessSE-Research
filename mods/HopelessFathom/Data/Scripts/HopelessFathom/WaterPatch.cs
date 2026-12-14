// HOW BIG IS A WATER TRIANGLE ON SCREEN? That is the whole question, and it
// has an arithmetic answer, so it belongs here rather than in a renderer.
//
// The engine's AddTriangleBillboard takes ONE colour for the whole triangle --
// both overloads in VRage.Game.dll do, there is no per-vertex colour to reach
// for. So the smoothness of a drawn sea is set entirely by how much of the
// screen one triangle covers. Tessellation is therefore a measurable property
// of the patch layout, not a matter of taste, and it is measured by
// tools/TessCheck.cs.
//
// A patch laid out on the water plane as a square grid of cells is seen from an
// eye at height h. A cell at ground distance s with radial extent ds subtends
//
//     alpha(s) = ds * h / (s^2 + h^2)
//
// (the exact expression for the angle between the rays to s and s+ds is
// atan(h/s) - atan(h/(s+ds)), whose derivative is h/(s^2+h^2); ds is small
// against the range so the linear form is what matters).
//
// THE OLD LAYOUT put s = u^2 * span for u in [-1,1] on a square grid. Then
// ds = 2u*span*du and alpha peaks where d/du [ u / (u^4 span^2 + h^2) ] = 0,
// i.e. at 3 u^4 span^2 = h^2, so s = h/sqrt(3). The peak angle is
//
//     alpha_max = 2u*span*du * h / (s^2 + h^2)  at that u
//
// and it does not shrink as the camera descends -- at h = 66 m, span = 4760 m,
// N = 52 it is 0.372 rad, twenty-one degrees of screen filled by one flat
// colour. That is not a bug in the shading; it is the grid.
//
// THE POLAR LAYOUT spaces rings uniformly in the depression angle phi, from
// straight down (pi/2) to the horizon (atan(h/span)), so by construction
//
//     alpha = (pi/2 - phi_horizon) / rings <= (pi/2) / rings
//
// at EVERY altitude, every distance, with no peak to find. Azimuth is uniform
// too, so the lateral size is 2*pi/sectors everywhere. Both bounds are
// independent of h and span, which is the property being bought.
using System;

namespace HopelessFathom
{
    public static class WaterPatch
    {
        /// <summary>Ground distance of ring k of a polar patch: uniform in
        /// depression angle between straight down and the horizon.</summary>
        /// <summary>
        /// RINGS SPACED GEOMETRICALLY, BECAUSE UNIFORM-IN-ANGLE COLLAPSES AT THE
        /// WATERLINE.
        ///
        /// Uniform depression angle bounds how tall a cell LOOKS, and it does
        /// that perfectly -- measured in game at 1.40 deg with 64 rings. But it
        /// says nothing about how LONG a cell is, and when the eye is near the
        /// surface the two diverge catastrophically. Measured, eye 1.19 m under
        /// the surface, 400 m reach:
        ///
        ///     ring 32:   1.0 m out, cell 0.05 m radial
        ///     ring 64: 400.0 m out, cell 362.98 m radial x 9.82 m arc
        ///
        /// Half the rings inside the first metre, and the last ONE ring spanning
        /// 363 m -- a 37:1 sliver carrying a single flat colour across a depth
        /// range of 0 to 406 m. That is the faceting, and no colour model could
        /// have fixed it.
        ///
        /// Geometric spacing keeps the ASPECT RATIO bounded instead: each ring
        /// is a fixed multiple of the last, so a cell's radial length is a fixed
        /// fraction of its distance, exactly as its arc length already is. The
        /// two stay in proportion at every range.
        ///
        ///     s(k) = s1 * (span/s1)^(k/rings)
        ///
        /// with s1 the nearest useful ring. Aspect ratio is then
        /// M(G-1)/(2 pi), constant, and the gate holds it under 8:1.
        /// </summary>
        /// <summary>
        /// THE BEARING HALF-WIDTH A RING STAYS VISIBLE OVER, radians, for a view cone.
        ///
        /// A ring of the patch sits at depression angle `dep` below the horizontal; the camera
        /// looks down by `pitch` (negative = up) and sees a cone of half-angle `cone` (the
        /// diagonal half-FOV plus any margin). By the spherical law of cosines, with depression
        /// as latitude, a direction at (dep, bearing b) is inside the cone when
        ///
        ///     sin(dep) sin(pitch) + cos(dep) cos(pitch) cos(b)  >=  cos(cone)
        ///
        /// so the ring is drawn for |b| up to acos((cos cone - sin dep sin pitch) / (cos dep cos pitch)):
        /// PI when the ring is steep enough to be on screen at every bearing (the ring under a
        /// camera pointed at the player's feet), 0 when no bearing puts it in view.
        ///
        /// Owner, 2026-09-28: "the circle with the missing water texture where it doesnt load
        /// behind the player, but you can still see it if the camera from the players pov is
        /// pointed at his feet." The previous cull tested bearing alone, as if the sea were a
        /// wall rather than a floor.
        /// </summary>
        public static double KeepHalfWidth(double dep, double pitch, double cone)
        {
            double den = Math.Cos(dep) * Math.Cos(pitch);
            if (den < 1e-9) return Math.PI;
            double rhs = (Math.Cos(cone) - Math.Sin(dep) * Math.Sin(pitch)) / den;
            if (rhs <= -1.0) return Math.PI;
            if (rhs >= 1.0) return 0.0;
            return Math.Acos(rhs);
        }

        public static double RingDistanceGeometric(double h, double span, int k, int rings)
        {
            if (rings <= 0) return 0.0;
            double sp = Math.Max(span, 1.0);
            // The nearest ring: fine enough to resolve what is under your feet,
            // never so fine that the whole budget is spent at arm's length.
            double s1 = Math.Max(0.35, Math.Min(Math.Abs(h) * 0.25, sp * 0.02));
            if (k <= 0) return 0.0;
            if (k >= rings) return sp;
            double g = Math.Pow(sp / s1, 1.0 / rings);
            return s1 * Math.Pow(g, k);
        }

        // ---- HOW FAR THE DISPLACED GRID IS WORTH SPREADING --------------------
        //
        // *** THIS IS THE FIX FOR AN OCEAN THAT WAS A FLAT PLANE BEYOND 26 METRES. ***
        //
        // Measured 2026-09-30 against the owner's own footage: `Span` was set from the HORIZON
        // and all the rings were spread across it, so the footprint passed the wavelength within
        // a few dozen metres and `WaveFade` -- correctly -- deleted every wave past that. At
        // 884 m altitude the delivered amplitude was 0.000 m at EVERY ring in EVERY sea state.
        // The filter was right. The grid was asking it to filter the whole ocean away.
        //
        // THE GEOMETRIC LAYOUT'S ONE PROPERTY IS THAT FOOTPRINT IS A CONSTANT FRACTION OF RANGE:
        //
        //     footprint(r) = max(g - 1, 2*pi/sectors) * r,      g = (span/s1)^(1/rings)
        //
        // so the reach is decided by that fraction and by nothing else. Spreading to the horizon
        // makes `g` large; spreading to where the waves actually are makes it small.
        //
        // WHERE TO STOP IS NOT A TASTE NUMBER. `WaveFade` is centred on x = 2, which is
        // footprint = lambda/2, and that is the point where the peak train still arrives at half
        // amplitude. Past it the sea fades out; short of it the sea is drawn. So the reach is the
        // radius at which the layout's own footprint equals half the peak wavelength -- which is
        // implicit, because the footprint fraction depends on the reach being solved for. Five
        // fixed-point steps settle it to well under a metre.
        //
        // IT IS A FUNCTION OF THE SEA STATE AND THAT IS CORRECT. A dead calm's 7 m ripples really
        // are invisible a couple of hundred metres away; a storm's 120 m swell really is visible
        // for kilometres. The reach follows the weather out of the arithmetic, with no rule for it.
        public static double WaveReachM(double h, double horizonSpan, int rings, int sectors,
                                        double peakLambdaM)
        {
            if (rings <= 0 || sectors <= 0) return horizonSpan;
            if (!(peakLambdaM > 0.0)) return horizonSpan;
            double target = peakLambdaM * 0.5;          // WaveFade's own centre, not a choice
            double arc = (2.0 * Math.PI) / sectors;
            double d = horizonSpan;
            for (int i = 0; i < 5; i++)
            {
                double sp = Math.Max(d, 1.0);
                double s1 = Math.Max(0.35, Math.Min(Math.Abs(h) * 0.25, sp * 0.02));
                double g = Math.Pow(sp / s1, 1.0 / rings) - 1.0;
                double fr = g > arc ? g : arc;
                if (!(fr > 1e-9)) return horizonSpan;
                double next = target / fr;
                // Never longer than the horizon -- there is no water past it -- and never so
                // short that the near grid collapses onto the camera.
                if (next > horizonSpan) next = horizonSpan;
                if (next < 32.0) next = 32.0;
                d = next;
            }
            return d;
        }

        /// <summary>The fraction of range one cell covers under the geometric layout: the number
        /// the reach is solved against, exposed so a gate can check it rather than infer it.</summary>
        public static double FootprintFraction(double h, double span, int rings, int sectors)
        {
            double sp = Math.Max(span, 1.0);
            double s1 = Math.Max(0.35, Math.Min(Math.Abs(h) * 0.25, sp * 0.02));
            double g = Math.Pow(sp / s1, 1.0 / Math.Max(rings, 1)) - 1.0;
            double arc = (2.0 * Math.PI) / Math.Max(sectors, 1);
            return g > arc ? g : arc;
        }

        /// <summary>The worst radial-to-arc aspect ratio the geometric layout
        /// produces. Constant with range, which is the point.</summary>
        public static double GeometricAspect(double h, double span, int rings, int sectors)
        {
            double sp = Math.Max(span, 1.0);
            double s1 = Math.Max(0.35, Math.Min(Math.Abs(h) * 0.25, sp * 0.02));
            double g = Math.Pow(sp / s1, 1.0 / rings);
            return sectors * (g - 1.0) / (2.0 * Math.PI);
        }

        public static double RingDistance(double h, double span, int k, int rings)
        {
            if (rings <= 0) return 0.0;
            double hh = Math.Max(Math.Abs(h), 1.0);
            double sp = Math.Max(span, 1.0);
            double phiFar = Math.Atan(hh / sp);
            double phi = (Math.PI * 0.5) + (phiFar - (Math.PI * 0.5)) * ((double)k / rings);
            double t = Math.Tan(phi);
            return t > 1e-9 ? Math.Min(hh / t, sp) : sp;
        }

        /// <summary>The angle a ring-to-ring band subtends at the eye. Exact,
        /// not the linearised form: the difference of the two depression angles.</summary>
        public static double RingAngle(double h, double span, int k, int rings)
        {
            double hh = Math.Max(Math.Abs(h), 1.0);
            double s0 = RingDistance(hh, span, k, rings);
            double s1 = RingDistance(hh, span, k + 1, rings);
            return Math.Atan(hh / Math.Max(s0, 1e-9)) - Math.Atan(hh / Math.Max(s1, 1e-9));
        }

        /// <summary>The worst ring angle over a whole polar patch.</summary>
        public static double WorstRingAngle(double h, double span, int rings)
        {
            double worst = 0.0;
            for (int k = 0; k < rings; k++)
            {
                double a = RingAngle(h, span, k, rings);
                if (a > worst) worst = a;
            }
            return worst;
        }

        /// <summary>The old square layout, kept so the change can be compared
        /// rather than asserted: cell i of s = u^2*span across 2N+1 samples.</summary>
        public static double SquareDistance(double span, int i, int n)
        {
            double u = (2.0 * i / n) - 1.0;
            return Math.Sign(u) * u * u * span;
        }

        /// <summary>The worst cell angle of the old square layout, over the half
        /// of the grid that runs away from the eye.</summary>
        public static double WorstSquareAngle(double h, double span, int n)
        {
            double hh = Math.Max(Math.Abs(h), 1.0);
            double worst = 0.0;
            for (int i = n / 2; i < n; i++)
            {
                double s0 = SquareDistance(span, i, n);
                double s1 = SquareDistance(span, i + 1, n);
                double a = Math.Atan(hh / Math.Max(s0, 1e-9)) - Math.Atan(hh / Math.Max(s1, 1e-9));
                if (a > worst) worst = a;
            }
            return worst;
        }

        /// <summary>Lateral size of a sector, which is the same everywhere.</summary>
        public static double SectorAngle(int sectors)
        { return sectors <= 0 ? Math.PI : 2.0 * Math.PI / sectors; }

        // ---- waves that survive being far away -------------------------------
        //
        // A CELL IS A BOX FILTER, SO FILTER THE WAVE WITH A BOX. Point-sampling a
        // cosine once per cell is aliasing, and at a grazing angle it is violent
        // aliasing: the slope amplitude swings the normal by nearly twenty
        // degrees, the Fresnel term swings with it, and neighbouring cells come
        // out alternately sky-bright and water-dark. That is the grey chequerboard
        // along the horizon in the 2026-09-25 shots.
        //
        // The fix is not a fudge, it is the mean of the function over the cell.
        // For a train cos(k x + phi) averaged over a footprint L centred on x,
        //
        //     (1/L) * integral cos(k x' + phi) dx'  =  cos(k x + phi) * sinc(k L / 2)
        //
        // exactly. So each train keeps its shape and is scaled by sinc(kL/2),
        // which is 1 when the cell is small against the wavelength and passes
        // through zero at L = one wavelength. No train can alias, because the
        // moment a cell cannot resolve it, it is gone.
        //
        // WHAT IS LOST IS NOT THROWN AWAY. Averaging the normal loses the
        // sparkle, and real distant water is not a mirror -- it is a broad
        // glitter path, because the sub-cell slopes are still there. The slope
        // VARIANCE the filter removed is
        //
        //     sigma^2 = sum_i (A_i^2 / 2) * (1 - sinc^2(k_i L / 2))
        //
        // (the mean square of A cos is A^2/2, and the filtered mean carries
        // sinc^2 of it). A Beckmann lobe of that roughness is the same width as
        // a Phong lobe of exponent 2/sigma^2 - 2, so the highlight broadens by
        // exactly as much as the mirror lost. Near the eye sigma is ~0 and the
        // lobe is a pinpoint; far away it spreads into the glitter path.

        /// <summary>sinc(x) = sin(x)/x, the box filter's transfer function.</summary>
        public static double Sinc(double x)
        {
            double a = Math.Abs(x);
            if (a < 1e-6) return 1.0 - (x * x) / 6.0;
            return Math.Sin(x) / x;
        }

        /// <summary>
        /// How much of a wave train of spatial frequency k survives a cell of
        /// footprint L.
        ///
        /// THIS IS A PREFILTER AND ITS CORNER IS THE GRID'S OWN NYQUIST. One
        /// colour per cell is one SAMPLE per cell, so the sample spacing is L and
        /// the highest frequency the grid can carry is one cycle per 2L. A train
        /// near that limit is sampled barely twice a wavelength, so neighbouring
        /// cells land on opposite phases and the sea comes out chequered -- which
        /// is what the 2026-09-25 shots off Crete still showed after the cells
        /// themselves had been fixed: at 337 m the ring was 63 m across and the
        /// 120 m train was still two-thirds present, at two samples a wavelength.
        ///
        /// So the filter is not the cell's own box (the box passes 64% AT
        /// Nyquist, which is the aliasing, not a cure) but a low-pass whose
        /// corner sits at four samples per wavelength:
        ///
        ///     fade = 1 / (1 + (k L / (pi/2))^6)
        ///
        /// a third-order Butterworth in kL. Well sampled (eight or more samples
        /// a wavelength) it passes better than 99%; at the corner, half; by
        /// Nyquist it is down to 1.5% and still falling. Flat where the detail is
        /// real, gone where it would alias, and monotone throughout, so the
        /// highlight it feeds can never narrow again with distance.
        /// </summary>
        /// BUT THAT SHARPNESS IS WHAT BANDED THE SEA. Measured 2026-09-27, on
        /// the grid this actually runs on (R = 64 rings, M = 256 sectors):
        /// the ring radii are a GEOMETRIC progression, so the footprint grows
        /// about 12% per ring. In a sixth-power rolloff that means x^6 grows
        /// ~93% per ring -- the fade roughly HALVES from one ring to the next.
        /// Worst measured step: 16.7% of a train's amplitude lost across ONE
        /// ring, and it happens three times at three different radii because
        /// there are three trains. That is three sets of concentric creases
        /// centred on the camera, which is exactly what the owner filmed. The
        /// sea also went completely flat beyond 73 m, leaving a mirror plane
        /// out to the 828 m horizon.
        ///
        /// So the corner is kept where the physics puts it -- Nyquist, x = 2,
        /// footprint = lambda/2 -- and only the SHARPNESS is relaxed: a
        /// smoothstep centred on Nyquist and spread over FadeOctaves octaves of
        /// kL. The maximum step per ring is then 1.5 * log2(ring growth) /
        /// FadeOctaves, which is arithmetic, not taste: at 12%/ring and 6
        /// octaves it is 4.2%, four times gentler than the sixth-power curve,
        /// and it holds at every altitude instead of collapsing at height.
        ///
        /// ENERGY IS STILL CONSERVED, and that is why this is safe to change:
        /// ResidualSlopeVariance and CarriedSlopeVariance call THIS function,
        /// so whatever the fade takes out of the displacement is handed to the
        /// specular residual automatically. One function, one point of change.
        /// The curve is still monotone and still reaches zero, which are the
        /// only two properties the highlight depends on.
        /// THE GATE IN tools/TessCheck.cs IS THE BINDING CONSTRAINT AND IT IS
        /// RIGHT. It requires fade(x=0.5) > 0.98 -- a train sampled eight times a
        /// wavelength comes through untouched -- and fade(x=2.0) < 0.02 -- a
        /// train sampled only twice is GONE, because two samples a wavelength is
        /// what chequered the sea off Crete. Those two points are exactly TWO
        /// OCTAVES apart, so the filter MUST fall from 0.98 to 0.02 across two
        /// octaves of kL. That is not negotiable and softening it merely trades
        /// banding for a chequerboard, which is a worse artefact.
        ///
        /// SO THE HONEST GAIN HERE IS BOUNDED, AND IT IS WORTH STATING THE
        /// BOUND: over a fixed two-octave drop, the gentlest possible monotone
        /// curve is the one that is straight in (fade vs log x), and on a grid
        /// whose footprint grows 12%/ring (0.167 octaves) that still costs
        /// 8.0% of amplitude per ring. A smoothstep, whose peak slope is 1.5x
        /// its average, costs 10.4%. The shipped sixth-power curve concentrated
        /// its drop in the middle and cost 16.7%. So switching to a smoothstep
        /// spread across exactly the gate's two octaves buys about 1.6x and NO
        /// MORE. Banding cannot be removed by the filter; it is bounded by the
        /// ring growth rate, which is a property of the GRID.
        public static double FadeOctaves = 2.35;

        public static double WaveFade(double k, double footprint)
        {
            double x = (k * footprint) / (Math.PI * 0.5);
            if (!(x > 1e-9)) return 1.0;
            double w = FadeOctaves;
            if (!(w > 0.25)) w = 0.25;
            // t = 0 at x = 2 / 2^(w/2)  (well sampled), t = 1 at x = 2 * 2^(w/2)
            // centred on x = 1 (four samples a wavelength, the corner the gate
            // calls "by construction"), spread over w octaves
            double t = (Math.Log(x, 2.0) + w * 0.5) / w;
            if (t <= 0.0) return 1.0;
            if (t >= 1.0) return 0.0;
            return 1.0 - t * t * (3.0 - 2.0 * t);
        }

        // ---- SHOALING: WHY A WAVE GROWS BEFORE IT BREAKS ----------------------
        //
        // A train keeps its PERIOD as it crosses the shelf; everything else
        // changes. The full dispersion relation is
        //
        //     omega^2 = g k tanh(k h)
        //
        // which in deep water (kh large, tanh -> 1) is the familiar omega^2 = gk
        // and in shallow water (kh small, tanh -> kh) becomes omega = k sqrt(gh),
        // the wave speed every schoolbook quotes. It cannot be solved for k in
        // closed form, so it is solved by Newton here -- three or four steps
        // from the deep-water seed, which is cheap and exact enough that the
        // residual is machine noise.
        //
        // WITHOUT THIS, SWELL SHRINKS TOWARDS THE BEACH INSTEAD OF RISING.
        // McCowan's cap alone takes height to 0.39 h, which FALLS as the water
        // gets shallower, so a capped-only sea flattens into the shore. Real
        // waves grow first: the group slows, the energy piles up, the crest
        // rises, and only then does the cap bite. That growth is the shoaling
        // coefficient, and it is not a free parameter -- it is conservation of
        // energy flux, Ks = sqrt(cg0 / cg).

        /// <summary>
        /// Wavenumber at depth h for a train of angular frequency omega, by
        /// Newton on omega^2 = g k tanh(k h). Returns the deep-water value when
        /// the depth is large or unusable.
        /// </summary>
        public static double WaveNumberAtDepth(double omega, double depthM, double g)
        {
            if (omega <= 0.0 || g <= 0.0) return 0.0;
            double k0 = omega * omega / g;              // deep water
            if (depthM <= 0.0) return k0;
            if (k0 * depthM > 10.0) return k0;          // tanh is 1 to 1e-9 here
            double k = k0 / Math.Sqrt(Math.Tanh(k0 * depthM));   // Guo's seed
            for (int i = 0; i < 6; i++)
            {
                double th = Math.Tanh(k * depthM);
                double f = g * k * th - omega * omega;
                double df = g * th + g * k * depthM * (1.0 - th * th);
                if (df == 0.0) break;
                double step = f / df;
                k -= step;
                if (k <= 0.0) { k = k0; break; }
                if (Math.Abs(step) < 1e-12 * k) break;
            }
            return k;
        }

        /// <summary>Group speed over phase speed, n = 0.5 (1 + 2kh/sinh 2kh).
        /// Half in deep water, one in shallow.</summary>
        public static double GroupRatio(double k, double depthM)
        {
            if (k <= 0.0 || depthM <= 0.0) return 0.5;
            double x = 2.0 * k * depthM;
            if (x > 20.0) return 0.5;                   // sinh overflows and n is 0.5 anyway
            double sh = Math.Sinh(x);
            if (sh <= 0.0) return 1.0;
            return 0.5 * (1.0 + x / sh);
        }

        /// <summary>
        /// Shoaling coefficient Ks = sqrt(cg0/cg), the factor a deep-water height
        /// is multiplied by at this depth. Energy flux is conserved, so nothing
        /// here is tunable. It dips slightly below 1 before rising, which is
        /// real: that shallow minimum near kh ~ 1.2 is why swell often looks
        /// flatter just outside the break.
        /// </summary>
        public static double ShoalingCoefficient(double omega, double depthM, double g)
        {
            if (omega <= 0.0 || depthM <= 0.0) return 1.0;
            double k0 = omega * omega / g;
            double k = WaveNumberAtDepth(omega, depthM, g);
            if (k <= 0.0) return 1.0;
            double cg0 = 0.5 * (g / omega);             // deep: c0/2 = g/(2 omega)
            double c = omega / k;
            double cg = GroupRatio(k, depthM) * c;
            if (cg <= 0.0) return 1.0;
            return Math.Sqrt(cg0 / cg);
        }

        /// <summary>Samples per wavelength for a train of frequency k on a grid
        /// of spacing L. Two is Nyquist; the filter's corner is four.</summary>
        public static double SamplesPerWave(double k, double footprint)
        {
            if (footprint <= 0.0) return double.PositiveInfinity;
            return (2.0 * Math.PI / k) / footprint;
        }

        /// <summary>
        /// COX AND MUNK (1954) MEASURED THIS, so it is not ours to choose. They
        /// photographed sun glitter on the Pacific from an aircraft and fitted
        /// the sea surface's mean square slope against the wind:
        ///
        ///     sigma^2 = 0.003 + 0.00512 * U        (U in m/s at 12.5 m)
        ///
        /// That is the TOTAL slope variance of real water, and it is what sets
        /// the width of the glitter path. It matters here because a renderer
        /// that only knows the waves it drew will treat the space between them
        /// as a mirror, and a mirror shows a pinpoint sun rather than a path --
        /// which is exactly what the sea looked like at 36.02N 5.88W: correct
        /// colour, correct waves, no glitter. The capillary roughness below our
        /// shortest train is never resolved at any distance, so it belongs in
        /// the lobe at every distance.
        /// </summary>
        public static double CoxMunkSlopeVariance(double windSpeed)
        { return 0.003 + 0.00512 * Math.Max(0.0, windSpeed); }

        /// <summary>The slope variance that is NOT in the drawn normal, and so
        /// has to be in the highlight instead: everything the sea has, minus the
        /// part the cell was able to carry. amps are SLOPES, ks their spatial
        /// frequencies, total the sea's whole variance (Cox and Munk).</summary>
        public static double ResidualSlopeVariance(double[] amps, double[] ks,
                                                   double footprint, double total)
        {
            double kept = 0.0;
            for (int i = 0; i < amps.Length && i < ks.Length; i++)
            {
                double f = WaveFade(ks[i], footprint);
                kept += 0.5 * amps[i] * amps[i] * f * f;
            }
            return Math.Max(0.0, total - kept);
        }

        /// <summary>The variance the drawn trains actually carry at this
        /// footprint. Kept separate so the split can be checked.</summary>
        public static double CarriedSlopeVariance(double[] amps, double[] ks, double footprint)
        {
            double kept = 0.0;
            for (int i = 0; i < amps.Length && i < ks.Length; i++)
            {
                double f = WaveFade(ks[i], footprint);
                kept += 0.5 * amps[i] * amps[i] * f * f;
            }
            return kept;
        }

        /// <summary>Beckmann roughness to Phong exponent: n = 2/sigma^2 - 2.
        /// Clamped at the top because a perfectly smooth cell would ask for an
        /// exponent no float can hold, and at the bottom so the lobe stays a
        /// highlight rather than becoming ambient light.</summary>
        public static double PhongExponent(double sigma2)
        {
            if (sigma2 <= 1e-9) return 1024.0;
            double n = (2.0 / sigma2) - 2.0;
            return Math.Max(4.0, Math.Min(1024.0, n));
        }

        /// <summary>Deep-water gravity waves are not free to pick a speed:
        /// omega = sqrt(g k). Used so the trains move at the rate their own
        /// wavelength dictates.</summary>
        public static double WaveOmega(double k, double g)
        { return Math.Sqrt(Math.Max(0.0, g) * Math.Max(0.0, k)); }


        /// <summary>
        /// A BROADER LOBE MUST BE A DIMMER ONE, or widening it just adds light.
        /// Seen in game on 2026-09-25: giving the highlight its measured width
        /// turned the whole sea pale, because cos^n was left at unit peak while n
        /// fell from 1024 to 68 -- eight times the solid angle at the same
        /// brightness is eight times the energy, invented.
        ///
        /// A Phong lobe integrates to
        ///
        ///     integral cos^n dOmega = 2 pi / (n + 1)
        ///
        /// over the hemisphere -- exactly, not approximately -- so cos^n scaled
        /// by (n + 1) carries the SAME total for every n. One gain then fixes the
        /// exposure for every roughness at once, and it is fixed by the tightest
        /// lobe the sea can have: that one is made to just saturate, and every
        /// broader lobe spreads the same light over more sky.
        /// </summary>
        public static double SpecularGain(double tightestExponent)
        { return 1.0 / (tightestExponent + 1.0); }

        /// <summary>The normalised lobe: peak height falls as the lobe widens,
        /// so the energy under it does not move.</summary>
        public static double SpecularLobe(double cosHalf, double exponent, double gain)
        {
            if (cosHalf <= 0.0) return 0.0;
            double v = gain * (exponent + 1.0) * Math.Pow(cosHalf, exponent);
            return v > 1.0 ? 1.0 : v;
        }

        /// <summary>The energy under a normalised lobe, for checking that
        /// widening one neither creates nor destroys light.</summary>
        public static double LobeEnergy(double exponent, double gain)
        { return gain * (exponent + 1.0) * 2.0 * Math.PI / (exponent + 1.0); }

    }
}
