// THE WHOLE GENERATED GALAXY AS ONE PURE FUNCTION -- so the offline harness checks exactly what ships.
//   1. every system's character and architecture (SystemShapes, with the appearance guarantee)
//   2. every system built AT THE ORIGIN (Catalogue), so its reach can be measured
//   3. the barred spiral placed from those reaches (GalaxyShape), the home system on an arm at 0.6 R
//   4. systems moved onto the spiral, numbered after the home system, pushed clear of it as a safety net
//   5. a planet definition for every body (GeneratorPick)
//   6. belts, rings and captured rocks (SystemFeatures)
// No engine types; the game supplies `exists`.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public sealed class PlanSettings
    {
        public ulong  Seed;
        public int    Systems = 64, BodiesPerSystem = 8;
        public double MinPlanetSizeKm = 60, MaxPlanetSizeKm = 120, MinMoonSizeKm = 19;
        public double MoonMinSizeRatio = 0.28, MoonMaxSizeRatio = 0.45, MoonParentMinSizeKm = 75;
        public int    MaxMoonsPerPlanet = CatalogueFrame.DefaultMaxMoonsPerPlanet;
        public double MinSurfaceGapKm = 30, InnerOrbitKm = 1000;
        public GeneratorPools Pools = new GeneratorPools();
        public FeatureSettings Features = new FeatureSettings();

        public CatalogueFrame Frame(double pitchM)
        {
            return CatalogueFrame.FromV2Config("exterior",
                MinPlanetSizeKm * 1000.0, MaxPlanetSizeKm * 1000.0,
                MinMoonSizeKm * 1000.0, MoonMinSizeRatio, MoonMaxSizeRatio,
                MoonParentMinSizeKm * 1000.0, MaxMoonsPerPlanet,
                MinSurfaceGapKm * 1000.0, pitchM);
        }
    }

    public sealed class PlanResult
    {
        public List<Body> Bodies;
        public List<Feature> Features;
        public SystemShape[] Shapes;
        public GalaxyLayout Layout;          // null when the spiral could not hold the systems (lattice fallback)
        public double CentreX, CentreY, CentreZ;
        public int Moved, Unbuildable;
    }

    public static class GalaxyPlan
    {
        /// <summary>
        /// `stars` must already hold the home system's star(s); generated stars are appended after them and the
        /// bodies' System indices point into the same list.
        /// </summary>
        public static PlanResult Build(PlanSettings s, double homeExtentM, List<Star> stars, Func<string, bool> exists)
        {
            var res = new PlanResult();
            double pitch = ExteriorPlacement.PitchFor(homeExtentM);
            res.Shapes = SystemShapes.Roll(s.Seed, s.Systems);
            List<Star> exStars;
            var outer = Catalogue.Build(s.Frame(pitch), s.Seed, s.Systems, s.BodiesPerSystem,
                                        pitch, s.InnerOrbitKm * 1000.0, 1.6, out exStars, res.Shapes);

            // reach of each system, star (at the origin) to outermost body surface
            var reach = new double[exStars.Count];
            foreach (var b in outer)
                reach[b.System] = Math.Max(reach[b.System], Math.Sqrt(b.X * b.X + b.Y * b.Y + b.Z * b.Z) + b.Radius);

            double gap = s.MinSurfaceGapKm * 1000.0;
            res.Layout = GalaxyShape.Place(s.Seed, reach, homeExtentM * ExteriorPlacement.ClearanceFactor, gap);
            double[] ox = new double[exStars.Count], oy = new double[exStars.Count], oz = new double[exStars.Count];
            if (res.Layout != null)
            {
                for (int i = 0; i < exStars.Count; i++) { ox[i] = res.Layout.X[i]; oy[i] = res.Layout.Y[i]; oz[i] = res.Layout.Z[i]; }
                res.CentreX = res.Layout.CentreX; res.CentreY = res.Layout.CentreY; res.CentreZ = res.Layout.CentreZ;
            }
            else
            {
                // FALLBACK, logged by the caller: a centred cube lattice at a pitch that cannot overlap.
                double maxR = 0; foreach (var r in reach) maxR = Math.Max(maxR, r);
                double p = Math.Max(pitch, 2 * maxR + gap);
                int side = (int)Math.Ceiling(Math.Pow(exStars.Count, 1.0 / 3.0));
                for (int i = 0; i < exStars.Count; i++)
                {
                    int sx = i / (side * side), sy = (i / side) % side, sz = i % side;
                    ox[i] = (sx - (side - 1) * 0.5) * p; oy[i] = (sy - (side - 1) * 0.5) * p; oz[i] = (sz - (side - 1) * 0.5) * p;
                }
            }

            int baseSystem = stars.Count;
            for (int i = 0; i < outer.Count; i++)
            {
                var b = outer[i]; int si = b.System;
                b.X += ox[si]; b.Y += oy[si]; b.Z += oz[si]; b.System = si + baseSystem;
                outer[i] = b;
            }
            for (int i = 0; i < exStars.Count; i++)
            {
                var st = exStars[i]; st.X = ox[i]; st.Y = oy[i]; st.Z = oz[i]; st.Index = i + baseSystem; stars.Add(st);
            }
            res.Moved = ExteriorPlacement.ClearAuthored(stars, outer, homeExtentM, baseSystem);

            for (int i = 0; i < outer.Count; i++)
            {
                var b = outer[i];
                b.Graft = GeneratorPick.For(b, s.Pools, exists);
                if (b.Graft == null) res.Unbuildable++;
                outer[i] = b;
            }
            res.Bodies = outer;
            res.Features = SystemFeatures.Build(s.Seed, stars, outer, res.Shapes, baseSystem, s.Features, gap, s.MaxPlanetSizeKm * 1000.0);
            return res;
        }
    }
}
