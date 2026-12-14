// WHAT BEING IN A LIQUID DOES TO A THING, DERIVED RATHER THAN COPIED.
//
// The temptation here was to take Water Mod's numbers. That would have been
// faster and it would have been worse, for a reason that has nothing to do with
// anyone's licence: a borrowed constant cannot be checked. Archimedes, Stokes
// and the hydrostatic column can be, against ships and submarines that exist.
// Every figure in this file is either a measured property of a real fluid or a
// textbook relation, and the [water] gate tests them against real vessels --
// a steel hull's draft, a diver's neutral point, a submarine's crush depth.
//
// THE ONE PLACE WE DELIBERATELY DIFFER FROM EVERY OTHER IMPLEMENTATION is
// already in Hydro: wetness is "between the ground and the surface", never
// "under the surface". That is what keeps a carved cave dry, and it changes
// this file too -- DEPTH IS MEASURED FROM THE SURFACE DOWN TO THE POINT, BUT
// ONLY WHERE THERE IS WATER ABOVE IT. A chamber 300 m under the sea bed is not
// at 300 m of pressure; it is at none, because there is rock over it, not water.
using System;

namespace HopelessFathom
{
    /// <summary>Liquids we actually place, with their real properties.</summary>
    public enum Liquid { None, Water, Fresh, Methane, Lava, Bloom }

    public static class WaterPhysics
    {
        // ---- the fluids come from data/fluids.tsv, never from here ------------
        //
        // These four names are the ones the rest of the plugin asks for; the
        // NUMBERS behind them live in the table, with their temperature, their
        // source and their confidence. Liquid.Lava resolves to basalt, because
        // that is what stands in every lava lake on Earth -- rhyolite is in the
        // table too and is ten million times more viscous, which is exactly why
        // one "lava" constant would have been wrong.
        public static Fluid For(Liquid l)
        {
            switch (l)
            {
                case Liquid.Water:   return FluidData.Find("sea_water");
                case Liquid.Fresh:   return FluidData.Find("fresh_water");
                case Liquid.Methane: return FluidData.Find("methane_titan");   // 2026-11-06: the plugin's 447 kg/m^3 (was titan_lake 600)
                case Liquid.Bloom:   return FluidData.Find("bloom_water");
                case Liquid.Lava:    return FluidData.Find("basalt_lava");
                default:             return FluidData.Find("");
            }
        }

        public static double DensityOf(Liquid l) { return For(l).DensityKgM3; }
        public static double ViscosityOf(Liquid l) { return For(l).ViscosityPaS; }
        public static double DensityOf(string key) { return FluidData.Find(key).DensityKgM3; }
        public static double ViscosityOf(string key) { return FluidData.Find(key).ViscosityPaS; }

        // ---- depth -------------------------------------------------------------

        /// <summary>
        /// Depth of liquid above a point, metres, and zero where the point is not
        /// wet. The ground test is the whole difference from a sphere model: a
        /// point below the terrain surface has rock above it, not water.
        /// </summary>
        public static double DepthAt(double groundRadius, double waterRadius, double pointRadius)
        {
            if (!Hydro.IsWet(groundRadius, waterRadius, pointRadius)) return 0.0;
            return waterRadius - pointRadius;
        }

        /// <summary>
        /// Gauge pressure at depth, pascals: rho * g * h. No atmosphere added --
        /// this is the pressure DUE TO THE LIQUID, which is what crushes things.
        /// </summary>
        public static double Pressure(Liquid l, double depthM, double gravityMs2)
        {
            if (depthM <= 0.0) return 0.0;
            return DensityOf(l) * gravityMs2 * depthM;
        }

        /// <summary>Depth at which the liquid reaches a given pressure. The inverse.</summary>
        public static double DepthForPressure(Liquid l, double pascals, double gravityMs2)
        {
            double d = DensityOf(l) * gravityMs2;
            return d <= 0.0 ? double.NaN : pascals / d;
        }

        // ---- buoyancy ----------------------------------------------------------

        /// <summary>
        /// Archimedes: the upward force equals the weight of fluid displaced.
        /// F = rho * V_submerged * g, newtons, positive upward.
        /// </summary>
        public static double Pressure(string key, double depthM, double gravityMs2)
        {
            if (depthM <= 0.0) return 0.0;
            return DensityOf(key) * gravityMs2 * depthM;
        }

        public static double EquilibriumSubmergedFraction(string key, double massKg, double volumeM3)
        {
            double rho = DensityOf(key);
            if (double.IsNaN(rho) || rho <= 0.0 || volumeM3 <= 0.0) return double.NaN;
            double f = (massKg / volumeM3) / rho;
            return f >= 1.0 ? 1.0 : f;
        }

        public static double Buoyancy(Liquid l, double submergedVolumeM3, double gravityMs2)
        {
            if (submergedVolumeM3 <= 0.0) return 0.0;
            return DensityOf(l) * submergedVolumeM3 * gravityMs2;
        }

        /// <summary>
        /// Net vertical force on a body, newtons. Positive floats, negative sinks.
        /// Nothing here is tuned: mass and volume are the object's own.
        /// </summary>
        public static double NetVertical(Liquid l, double massKg, double volumeM3,
                                         double submergedFraction, double gravityMs2)
        {
            double sub = volumeM3 * Clamp01(submergedFraction);
            return Buoyancy(l, sub, gravityMs2) - massKg * gravityMs2;
        }

        /// <summary>
        /// How deep a floating body sits: the submerged fraction at equilibrium,
        /// which is simply the density ratio. A hull of mean density 700 kg/m^3
        /// floats with 68% of its volume under sea water, whatever its shape.
        /// Returns 1 when it sinks.
        /// </summary>
        public static double EquilibriumSubmergedFraction(Liquid l, double massKg, double volumeM3)
        {
            double rho = DensityOf(l);
            if (rho <= 0.0 || volumeM3 <= 0.0) return 0.0;
            double f = (massKg / volumeM3) / rho;
            return f >= 1.0 ? 1.0 : f;
        }

        // ---- drag ---------------------------------------------------------------

        /// <summary>
        /// Quadratic drag, newtons, opposing motion: F = 0.5 * rho * v^2 * Cd * A.
        /// This dominates at any speed a ship or a character moves; the linear
        /// (Stokes) term below only matters for very small or very slow things.
        /// </summary>
        public static double Drag(Liquid l, double speedMs, double dragCoefficient,
                                  double frontalAreaM2)
        {
            if (speedMs <= 0.0 || frontalAreaM2 <= 0.0) return 0.0;
            return 0.5 * DensityOf(l) * speedMs * speedMs * dragCoefficient * frontalAreaM2;
        }

        /// <summary>Stokes drag on a sphere, newtons: 6*pi*mu*r*v. Low Reynolds only.</summary>
        public static double StokesDrag(Liquid l, double speedMs, double radiusM)
        {
            return 6.0 * Math.PI * ViscosityOf(l) * radiusM * speedMs;
        }

        /// <summary>
        /// Reynolds number, which decides WHICH drag law applies rather than
        /// leaving it to taste. Below about 1 Stokes holds; above about 1000 the
        /// quadratic form does.
        /// </summary>
        public static double Reynolds(Liquid l, double speedMs, double lengthM)
        {
            double mu = ViscosityOf(l);
            return mu <= 0.0 ? double.NaN : DensityOf(l) * speedMs * lengthM / mu;
        }

        /// <summary>
        /// Terminal speed of a sinking body, m/s: where drag balances net weight.
        /// v = sqrt(2 * |F_net| / (rho * Cd * A)).
        /// </summary>
        public static double TerminalSpeed(Liquid l, double massKg, double volumeM3,
                                           double dragCoefficient, double frontalAreaM2,
                                           double gravityMs2)
        {
            double net = -NetVertical(l, massKg, volumeM3, 1.0, gravityMs2);   // downward
            if (net <= 0.0) return 0.0;                                        // it floats
            double d = DensityOf(l) * dragCoefficient * frontalAreaM2;
            return d <= 0.0 ? double.NaN : Math.Sqrt(2.0 * net / d);
        }

        // ---- the scaled world ----------------------------------------------------

        /// <summary>
        /// Pressure at a SCALED depth. A world at 1:scale with vertical
        /// exaggeration V puts real depth D at D/scale*V game metres, so a given
        /// GAME depth is a much larger REAL depth. Using game metres directly
        /// would make a scaled ocean harmless.
        ///
        /// The scale is an ARGUMENT, not a reference to SolScale. This file is
        /// core logic for a standalone water mod and must not know what solar
        /// system it is in; see WATER-SYSTEM-NOTES.md.
        /// </summary>
        public static double PressureAtGameDepth(Liquid l, double gameDepthM,
                                                 double gravityMs2, double scale, double vertical)
        {
            if (vertical <= 0 || scale <= 0) return double.NaN;
            return Pressure(l, gameDepthM * scale / vertical, gravityMs2);
        }

        // ---- what a hot or cold fluid does to you ------------------------------
        //
        // NO DAMAGE CONSTANT APPEARS IN THIS FILE. The fluid's temperature is in
        // fluids.tsv, the object's heat capacity and failure point are in
        // materials-thermal.tsv, and what happens between them is Stefan-Boltzmann
        // and a heat balance. That is the whole model.
        //
        // RADIATION IS THE PART THAT NEEDS NO FUDGE FACTOR. Convection into a melt
        // needs a heat transfer coefficient nobody can pin down for lava, but a
        // surface at temperature T radiates sigma*T^4 exactly, and for basalt at
        // 1473 K that alone is already lethal. The floor of the model is exact and
        // only the part above it is estimated.

        /// <summary>Stefan-Boltzmann constant, W m^-2 K^-4 (CODATA).</summary>
        public const double Sigma = 5.670374419e-8;

        /// <summary>Solar constant at 1 AU, W/m^2 -- for comparison, not for physics.</summary>
        public const double SolarConstant = 1361.0;

        /// <summary>
        /// Radiant flux leaving a fluid's surface, W/m^2. Basaltic lava at 1200 C
        /// comes out near 267 kW/m^2, which is about 196 suns.
        /// </summary>
        public static double Radiance(Fluid f)
        {
            return double.IsNaN(f.TempK) ? double.NaN : Sigma * f.TempK * f.TempK * f.TempK * f.TempK;
        }

        /// <summary>
        /// Net radiant power absorbed by an object facing the fluid, watts.
        /// NEGATIVE when the fluid is colder than the object, which is how liquid
        /// methane at 92 K and nitrogen at 77 K come out of the same equation as
        /// lava rather than needing a second one.
        /// </summary>
        public static double NetRadiantWatts(Fluid f, ThermalMaterial m,
                                             double objectTempK, double areaM2)
        {
            if (double.IsNaN(f.TempK) || double.IsNaN(m.Absorptivity)) return double.NaN;
            double t4 = f.TempK * f.TempK * f.TempK * f.TempK;
            double o4 = objectTempK * objectTempK * objectTempK * objectTempK;
            return m.Absorptivity * Sigma * (t4 - o4) * areaM2;
        }

        /// <summary>
        /// Seconds to drive a mass from one temperature to another at a given
        /// absorbed power. Infinite where the power is zero or the wrong sign: a
        /// thing cannot be heated past the temperature of what is heating it.
        /// </summary>
        public static double SecondsToReach(ThermalMaterial m, double massKg,
                                            double fromK, double toK, double watts)
        {
            if (double.IsNaN(m.SpecificHeatJkgK) || massKg <= 0) return double.NaN;
            double dQ = massKg * m.SpecificHeatJkgK * (toK - fromK);
            if (dQ <= 0.0) return 0.0;
            if (watts <= 0.0) return double.PositiveInfinity;
            return dQ / watts;
        }

        /// <summary>
        /// CAN THIS FLUID EVEN DO THAT? An immersed object asymptotes to the
        /// fluid's temperature and cannot pass it, so a fluid below a material's
        /// melting point will never melt it however long you wait. Basaltic lava
        /// at 1473 K cannot melt steel, which goes at 1700 K -- it destroys a
        /// structure by taking its strength at 873 K instead.
        /// </summary>
        public static bool CanMelt(Fluid f, ThermalMaterial m)
        {
            return !double.IsNaN(f.TempK) && !double.IsNaN(m.MeltK) && f.TempK >= m.MeltK;
        }

        public static bool CanDestroy(Fluid f, ThermalMaterial m)
        {
            return !double.IsNaN(f.TempK) && !double.IsNaN(m.FailureK) && f.TempK >= m.FailureK;
        }

        static double Clamp01(double v) { return v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v); }
    }
}
