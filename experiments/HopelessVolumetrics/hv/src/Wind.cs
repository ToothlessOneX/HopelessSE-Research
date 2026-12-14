// The wind the cloud field rides on.
//
// Clouds do not sit still. They are advected by the wind, and the wind is not
// the same at every height - it turns and strengthens as friction with the
// ground loses its grip. That turning is why a cloud deck shears, why the
// layers of a sky slide past each other at different rates, and why a cumulus
// leans downwind as it grows.
using System;

namespace HopelessVolumetrics
{
    /// <summary>A horizontal wind: metres per second, and a bearing in radians
    /// measured from the +X axis toward +Z.</summary>
    public struct Wind
    {
        public double Speed;
        public double Direction;

        public double X { get { return Speed * Math.Cos(Direction); } }
        public double Z { get { return Speed * Math.Sin(Direction); } }

        public static Wind FromComponents(double x, double z)
        {
            return new Wind { Speed = Math.Sqrt(x * x + z * z), Direction = Math.Atan2(z, x) };
        }
    }

    /// <summary>A wind profile through the boundary layer and above it.</summary>
    public struct WindProfile
    {
        /// <summary>Wind above the friction layer, where pressure and Coriolis balance.</summary>
        public double GeostrophicSpeed;
        public double GeostrophicDirection;

        /// <summary>Depth over which surface friction still matters, metres.
        /// Around a kilometre over land, less over water.</summary>
        public double EkmanDepth;

        /// <summary>How far the surface wind is turned across the isobars toward
        /// low pressure. The Ekman solution caps this at 45 degrees; over rough
        /// land it runs 20-35, over sea nearer 10-20.</summary>
        public double SurfaceVeer;

        /// <summary>Peak wind at the tropopause, m/s - the jet.
        ///
        /// THE WIND DOES NOT STOP CHANGING AT THE TOP OF THE FRICTION LAYER,
        /// and this profile used to say it did. Above the Ekman layer it
        /// returned the geostrophic speed at every height from 1 km to the
        /// tropopause, so cirrus at 10 km rode the same wind as the top of a
        /// cumulus deck. Cirrus is the fastest cloud in the sky.
        ///
        /// The jet IS the vertically integrated thermal wind: the horizontal
        /// temperature gradient tilts the pressure surfaces, the geostrophic
        /// wind grows with height in proportion, and what it has grown to by
        /// the tropopause is the jet. So the shear needs no new quantity - it
        /// is the jet speed this planet already has, over the height it is
        /// reached at:
        ///
        ///     dU/dz = (jet - geostrophic) / tropopause height
        ///
        /// Synoptic.Earthlike puts the jet at 30 m/s, which over 11 km against
        /// a 9 m/s boundary-layer wind is 1.9 m/s per km - the same order as
        /// the thermal wind relation gives for a 45 K pole-to-equator gradient,
        /// and arrived at without needing a planetary rotation rate, which this
        /// model does not have.
        ///
        /// Direction is left alone above the friction layer. In a zonally
        /// symmetric mean state the thermal wind and the geostrophic wind are
        /// both westerly, so they are aligned, and turning one without the
        /// other would be inventing a baroclinic structure this model has no
        /// handle on.</summary>
        public double JetSpeed;

        /// <summary>Height the jet is reached at, m. The tropopause.</summary>
        public double TropopauseM;

        public static WindProfile Default(double speed, double directionRad)
        {
            return new WindProfile
            {
                GeostrophicSpeed = speed,
                GeostrophicDirection = directionRad,
                EkmanDepth = 1000.0,
                SurfaceVeer = 30.0 * Math.PI / 180.0,
                JetSpeed = Synoptic.Earthlike().JetSpeed,
                TropopauseM = 11000.0
            };
        }

        /// <summary>Wind shear above the friction layer, per second (m/s per m).
        /// Zero when no jet is set, which keeps an uninitialised profile
        /// behaving exactly as it did before this existed.</summary>
        public double ThermalShear
        {
            get
            {
                if (JetSpeed <= 0.0 || TropopauseM <= 0.0) return 0.0;
                return (JetSpeed - GeostrophicSpeed) / TropopauseM;
            }
        }

        /// <summary>Wind at a height. The deviation from the geostrophic wind -
        /// both the backing and the slowing - decays exponentially with height,
        /// which is the Ekman spiral.</summary>
        public Wind At(double heightM)
        {
            double z = Math.Max(heightM, 0.0);
            double k = Math.Exp(-z / Math.Max(EkmanDepth, 1.0));
            // Direction: turned by SurfaceVeer at the ground, straightening aloft.
            double dir = GeostrophicDirection - SurfaceVeer * k;
            // Speed: friction holds the surface wind back; the classic Ekman
            // surface speed is cos(veer) of geostrophic.
            double frac = 1.0 - (1.0 - Math.Cos(SurfaceVeer)) * k;
            double speed = GeostrophicSpeed * frac;
            // And then it keeps growing, up to the jet. Capped at the
            // tropopause: the jet is a MAXIMUM, not a trend to extrapolate.
            speed += ThermalShear * Math.Min(z, Math.Max(TropopauseM, 0.0));
            return new Wind { Speed = speed, Direction = dir };
        }

        /// <summary>Wind at a POINT and a height, m/s as (east, north).
        ///
        /// THIS IS THE ONE THAT MAKES A CLOUD FIELD DEFORM. At(height) varies
        /// with height and not with position, so a field advected by it slides
        /// as a rigid sheet at every level - it leans and pulls apart
        /// vertically and that is all. Real advection also stretches a field
        /// along horizontal shear and gathers it where the flow converges, and
        /// neither can happen while every point gets the same wind.
        ///
        /// The structure is the thermal wind picture with the top end made
        /// position-dependent:
        ///
        ///   at the ground   the boundary-layer geostrophic wind, backed and
        ///                   slowed by friction - the Ekman spiral;
        ///   at the tropopause   the LOCAL jet, from Synoptic: a Gaussian
        ///                   profile about a meandering axis, so it is faster
        ///                   in the jet core, slower on the flanks, and turns
        ///                   north and south with the meander;
        ///   in between      linear in height, which is what a constant
        ///                   thermal shear means.
        ///
        /// A field advected by this stretches where the jet accelerates into a
        /// trough and gathers where it decelerates out of one. That is the
        /// mechanism fronts are made of.
        ///
        /// AND THE BOTTOM END IS LOCAL TOO NOW, which it was not. The
        /// boundary-layer wind used to be GeostrophicSpeed in
        /// GeostrophicDirection - one speed and one direction for the whole
        /// planet - so at 10 m, where the blend weight z/tropopause is 0.0009,
        /// the surface wind was constant to within 34 millimetres a second
        /// everywhere. Everything that reads the surface wind was reading that
        /// constant: the weather bridge, Hydro's swell, Water's wave spectrum.
        ///
        /// It now comes from Synoptic.SurfaceWind - the three circulation
        /// belts, riding the jet's own meander - with GeostrophicDirection
        /// surviving as the fallback direction where the belts are calm, so a
        /// profile that sets it still means something. The Ekman backing and
        /// slowing then apply to THAT, which is what the Ekman spiral means:
        /// the boundary layer is the LOCAL geostrophic wind, backed and slowed.
        ///
        /// GeostrophicSpeed no longer sets the surface speed, because the
        /// surface belts are the bottom of the same circulation as the jet and
        /// are scaled from it. It still sets the thermal shear, which is what
        /// it was always for.</summary>
        public void AtPoint(Synoptic syn, double latDeg, double lonRad,
                            double heightM, out double east, out double north)
        {
            double z = Math.Max(heightM, 0.0);
            // The local surface-belt wind, scaled by this profile's own
            // geostrophic speed.
            double su, sv;
            syn.SurfaceWind(latDeg, lonRad, out su, out sv);
            double sm = Math.Sqrt(su * su + sv * sv);
            // At a calm latitude the direction is undefined, so fall back to
            // the profile's own rather than to whatever atan2(0,0) gives.
            double gdir = sm > 1e-6 ? Math.Atan2(sv, su) : GeostrophicDirection;

            // The Ekman backing and slowing, at this height.
            //
            // THE SIGN, AND THE HEMISPHERE, which were both wrong and could
            // not be seen until the boundary-layer wind had an isobar to be
            // turned across. Friction slows the wind, so the Coriolis force
            // that was balancing the pressure gradient weakens, the gradient
            // wins, and the air crosses the isobars TOWARD LOW PRESSURE. In the
            // northern hemisphere geostrophic flow keeps the low on its left,
            // so that is a turn to the left - anticlockwise, and dir is
            // measured anticlockwise from east, so it is dir PLUS the veer. It
            // read dir minus, which turned the surface wind toward HIGH
            // pressure, and it had no hemisphere factor at all, so the southern
            // hemisphere got the same turn as the northern instead of the
            // mirror of it.
            //
            // With it right, both hemispheres' trades blow equatorward as well
            // as easterly - from the northeast above the equator and the
            // southeast below it - so they CONVERGE on the equator. That
            // convergence is the intertropical convergence zone, and it is now
            // in the wind field rather than being something that had to be
            // added to it.
            double hemi = Synoptic.Hemisphere(latDeg);
            double k = Math.Exp(-z / Math.Max(EkmanDepth, 1.0));
            double dir = gdir + hemi * SurfaceVeer * k;
            double spd = sm * (1.0 - (1.0 - Math.Cos(SurfaceVeer)) * k);
            double be = spd * Math.Cos(dir), bn = spd * Math.Sin(dir);

            double ju, jv;
            syn.Wind(latDeg, lonRad, out ju, out jv);

            double f = TropopauseM > 0.0 ? Math.Min(z / TropopauseM, 1.0) : 0.0;
            east = be + (ju - be) * f;
            north = bn + (jv - bn) * f;
        }

        /// <summary>Horizontal DIVERGENCE of the wind at a point, per second.
        ///
        /// This is the number that says whether a cloud field can gather. A
        /// velocity field with zero divergence everywhere carries a pattern
        /// around without ever concentrating it; where the divergence is
        /// negative the flow is converging and whatever it carries piles up,
        /// and where it is positive the pattern is pulled apart. Fronts are
        /// convergence lines. With one wind vector for the whole planet this
        /// is identically zero, which is exactly why a field advected by it
        /// could only slide.</summary>
        public double Divergence(Synoptic syn, double latDeg, double lonRad,
                                  double heightM, double planetRadiusM)
        {
            double dLat = 0.05, dLon = 0.05 * Math.PI / 180.0;
            double eE, nE, eW, nW, eN, nN, eS, nS;
            AtPoint(syn, latDeg, lonRad + dLon, heightM, out eE, out nE);
            AtPoint(syn, latDeg, lonRad - dLon, heightM, out eW, out nW);
            AtPoint(syn, latDeg + dLat, lonRad, heightM, out eN, out nN);
            AtPoint(syn, latDeg - dLat, lonRad, heightM, out eS, out nS);
            double cosLat = Math.Cos(latDeg * Math.PI / 180.0);
            double dx = 2.0 * dLon * planetRadiusM * Math.Max(cosLat, 1e-6);
            double dy = 2.0 * dLat * (Math.PI / 180.0) * planetRadiusM;
            return (eE - eW) / dx + (nN - nS) / dy;
        }

        /// <summary>Total deformation rate at a point, per second: the strain
        /// the flow puts on anything it carries.
        ///
        ///     stretching = du/dx - dv/dy
        ///     shearing   = dv/dx + du/dy
        ///
        /// and this returns their magnitude. Non-zero means a round blob
        /// carried by this flow does not stay round - it is drawn out along
        /// one axis and squeezed along the other, which is how a cloud field
        /// gets the long thin curved bands a real one has.</summary>
        public double Deformation(Synoptic syn, double latDeg, double lonRad,
                                   double heightM, double planetRadiusM)
        {
            double dLat = 0.05, dLon = 0.05 * Math.PI / 180.0;
            double eE, nE, eW, nW, eN, nN, eS, nS;
            AtPoint(syn, latDeg, lonRad + dLon, heightM, out eE, out nE);
            AtPoint(syn, latDeg, lonRad - dLon, heightM, out eW, out nW);
            AtPoint(syn, latDeg + dLat, lonRad, heightM, out eN, out nN);
            AtPoint(syn, latDeg - dLat, lonRad, heightM, out eS, out nS);
            double cosLat = Math.Cos(latDeg * Math.PI / 180.0);
            double dx = 2.0 * dLon * planetRadiusM * Math.Max(cosLat, 1e-6);
            double dy = 2.0 * dLat * (Math.PI / 180.0) * planetRadiusM;
            double stretch = (eE - eW) / dx - (nN - nS) / dy;
            double shear = (nE - nW) / dx + (eN - eS) / dy;
            return Math.Sqrt(stretch * stretch + shear * shear);
        }

        /// <summary>Speed of that wind, m/s.</summary>
        public double SpeedAtPoint(Synoptic syn, double latDeg, double lonRad,
                                    double heightM)
        {
            double e, n;
            AtPoint(syn, latDeg, lonRad, heightM, out e, out n);
            return Math.Sqrt(e * e + n * n);
        }

        /// <summary>Bulk shear between two heights, m/s. This is the number the
        /// severe-weather thresholds are quoted against: 35-40 knots of 0-6 km
        /// shear is what separates a supercell from a passing shower.</summary>
        public double BulkShear(double z0, double z1)
        {
            Wind a = At(z0), b = At(z1);
            double dx = b.X - a.X, dz = b.Z - a.Z;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>How far a parcel at this height has been carried after a time.
        /// This is what makes the sky move.</summary>
        public void Advect(double heightM, double seconds, out double dx, out double dz)
        {
            Wind w = At(heightM);
            dx = w.X * seconds;
            dz = w.Z * seconds;
        }
    }
}
