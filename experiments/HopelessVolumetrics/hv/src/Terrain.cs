// THE GROUND, AS THE WEATHER SEES IT.
//
// One small interface, so that everything above it - the orographic rain, the
// temperature of high ground, the rain shadow - can be built and tested with
// no game and no planet, and so that the expensive half can be swapped for a
// cached table without anything above noticing.
//
// WHAT COUNTS AS EXPENSIVE, because it is worth being precise about: reading
// the engine's shape provider is expensive and is done once per planet, into
// HeightField, which is written to disk. Reading THAT is four array lookups
// and is not expensive at all. So the caching that matters happens once, at
// the boundary with the game, and nothing above this line needs a cache.
using System;

namespace HopelessVolumetrics
{
    public interface ITerrain
    {
        /// <summary>False until the table is built. Everything above must
        /// behave as though the planet were a smooth sphere until it is -
        /// which is exactly what this model did before, so there is no new
        /// failure mode, only a better answer once it arrives.</summary>
        bool Ready { get; }

        /// <summary>Height above the planet's average radius, metres.
        /// </summary>
        double HeightAt(double latDeg, double lonRad);

        /// <summary>Rise over run, east and north.</summary>
        void Slope(double latDeg, double lonRad, double stepM,
                   out double dhdEast, out double dhdNorth);

        /// <summary>The highest ground within reach, metres - what the wind
        /// has to get over.</summary>
        double BarrierM(double latDeg, double lonRad, double reachM);

        /// <summary>Height at a point a given distance away in a given
        /// direction from here, for walking a trajectory.</summary>
        double HeightAlong(double latDeg, double lonRad,
                           double headingRad, double distanceM);
    }

    /// <summary>A terrain backed by a sampled HeightField. The only thing in
    /// this file that knows about the cube, and the only place latitude and
    /// longitude become a direction.</summary>
    public sealed class FieldTerrain : ITerrain
    {
        public HeightField Field;

        public FieldTerrain(HeightField f) { Field = f; }

        public bool Ready
        {
            get { return Field != null && Field.Complete; }
        }

        /// <summary>Latitude and longitude to a unit direction, in the SAME
        /// frame the rest of the plugin uses: the engine's y axis is the
        /// planet's north, so sin(lat) is y and the longitude is measured in
        /// the x-z plane from +x towards +z. Weather.Tick takes the latitude
        /// out of a position with exactly this convention, and a different one
        /// here would put every mountain somewhere else.</summary>
        public static void Direction(double latDeg, double lonRad,
                                     out double x, out double y, out double z)
        {
            double lat = latDeg * Math.PI / 180.0;
            double c = Math.Cos(lat);
            x = c * Math.Cos(lonRad);
            y = Math.Sin(lat);
            z = c * Math.Sin(lonRad);
        }

        /// <summary>And the local east and north at that point.</summary>
        public static void Basis(double x, double y, double z,
            out double ex, out double ey, out double ez,
            out double nx, out double ny, out double nz)
        {
            // east = up x worldY, north = east x up - the same construction
            // the weather director uses to turn the model's wind into a world
            // vector.
            ex = -z; ey = 0.0; ez = x;
            double le = Math.Sqrt(ex * ex + ez * ez);
            if (le < 1e-12) { ex = 1.0; ey = 0.0; ez = 0.0; le = 1.0; }
            ex /= le; ey /= le; ez /= le;
            nx = ey * z - ez * y;
            ny = ez * x - ex * z;
            nz = ex * y - ey * x;
            double ln = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (ln < 1e-12) { nx = 0.0; ny = 1.0; nz = 0.0; ln = 1.0; }
            nx /= ln; ny /= ln; nz /= ln;
        }

        public double HeightAt(double latDeg, double lonRad)
        {
            if (Field == null) return 0.0;
            double x, y, z;
            Direction(latDeg, lonRad, out x, out y, out z);
            return Field.HeightAt(x, y, z);
        }

        public void Slope(double latDeg, double lonRad, double stepM,
                          out double dhdEast, out double dhdNorth)
        {
            dhdEast = 0.0; dhdNorth = 0.0;
            if (Field == null) return;
            double x, y, z, ex, ey, ez, nx, ny, nz;
            Direction(latDeg, lonRad, out x, out y, out z);
            Basis(x, y, z, out ex, out ey, out ez, out nx, out ny, out nz);
            Field.Slope(x, y, z, ex, ey, ez, nx, ny, nz, stepM,
                        out dhdEast, out dhdNorth);
        }

        public double BarrierM(double latDeg, double lonRad, double reachM)
        {
            if (Field == null) return 0.0;
            double x, y, z, ex, ey, ez, nx, ny, nz;
            Direction(latDeg, lonRad, out x, out y, out z);
            Basis(x, y, z, out ex, out ey, out ez, out nx, out ny, out nz);
            return Field.BarrierHeightM(x, y, z, ex, ey, ez, nx, ny, nz,
                                        reachM);
        }

        public double HeightAlong(double latDeg, double lonRad,
                                  double headingRad, double distanceM)
        {
            if (Field == null) return 0.0;
            double x, y, z, ex, ey, ez, nx, ny, nz;
            Direction(latDeg, lonRad, out x, out y, out z);
            Basis(x, y, z, out ex, out ey, out ez, out nx, out ny, out nz);
            double a = distanceM / Math.Max(Field.RadiusM, 1.0);
            double c = Math.Cos(headingRad) * a, s = Math.Sin(headingRad) * a;
            return Field.HeightAt(x + ex * c + nx * s,
                                  y + ey * c + ny * s,
                                  z + ez * c + nz * s);
        }
    }

    /// <summary>A planet with no hills on it. What the model used before, kept
    /// so that a world whose table has not finished building behaves exactly
    /// as it used to rather than oddly.</summary>
    public sealed class FlatTerrain : ITerrain
    {
        public bool Ready { get { return true; } }
        public double HeightAt(double latDeg, double lonRad) { return 0.0; }
        public void Slope(double latDeg, double lonRad, double stepM,
                          out double dhdEast, out double dhdNorth)
        { dhdEast = 0.0; dhdNorth = 0.0; }
        public double BarrierM(double latDeg, double lonRad, double reachM)
        { return 0.0; }
        public double HeightAlong(double latDeg, double lonRad,
                                  double headingRad, double distanceM)
        { return 0.0; }
    }
}
