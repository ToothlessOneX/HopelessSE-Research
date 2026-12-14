// THE GROUND AROUND A SCREEN -- ProceduralSystems v2's ReliefLayer, for v3.
//
// v2's Galaxy/ReliefLayer.cs, ported: one chart per screen, built from the
// planet's own GetClosestSurfacePointGlobal and kept until the block has moved
// a third of the chart's half-width or is on another planet -- "terrain does not
// move", so a chart a minute old is as correct as one built this frame. The
// chart is centred on the ground under the block, not on the block.
//
// WHAT v3 CHANGES:
//   * North is up. v2 took an arbitrary perpendicular for its axes, so the
//     chart's orientation was whatever it was. Here east = pole x up, the
//     planet's own pole (planets are spawned unrotated, so its Up is +Y), and
//     the chart says N at the top.
//   * AUTO shows this chart by itself when the block is near the ground
//     (chosen 2026-09-21): within GroundAltitude of the surface under it.
//
// COST (v2's measurement, unchanged): 48 x 48 = 2,304 surface probes per
// rebuild, one cubemap lookup each; nothing per frame but emitting segments.
using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using VRageMath;
using HopelessGalaxies.Core;

namespace HopelessGalaxies.Map
{
    public sealed class MapGround
    {
        /// <summary>Auto shows the ground chart within this many metres of the ground.</summary>
        public const double GroundAltitude = 3000;
        public const double MinHalfWidth = 250, MaxHalfWidth = 16000;

        public Relief.Grid Grid;
        public List<Relief.Segment> Segments = new List<Relief.Segment>();
        public int Levels;
        public string Body = "";
        public double HalfWidth = 750.0;          // v2's default: 1.5 km across
        public int Samples = Relief.DefaultSamples;

        long m_planet;
        Vector3D m_builtAt, m_centre, m_east, m_north;
        double m_builtHalf;
        bool m_have;

        public bool Ready { get { return m_have && Grid != null; } }
        public double RebuildDistance { get { return HalfWidth / 3.0; } }

        public void Clear() { m_have = false; m_planet = 0; Grid = null; Segments.Clear(); Levels = 0; }

        /// <summary>The planet whose ground is under <paramref name="at"/>, and how high above it that is. Null when none.</summary>
        public static MyPlanet PlanetUnder(Vector3D at, out double altitude)
        {
            altitude = double.MaxValue;
            MyPlanet p = MyGamePruningStructure.GetClosestPlanet(at);
            if (p == null) return null;
            Vector3D c = p.PositionComp.GetPosition();
            Vector3D q = at;
            Vector3D s = p.GetClosestSurfacePointGlobal(ref q);
            double r = Vector3D.Distance(at, c), g = Vector3D.Distance(s, c);
            if (r > p.MaximumRadius * 1.6) return null;             // v2: above that the chart is meaningless
            altitude = r - g;
            return p;
        }

        public bool NeedsRebuild(long planetId, Vector3D at)
        {
            if (!m_have || Grid == null) return true;
            if (planetId != m_planet) return true;
            if (Math.Abs(m_builtHalf - HalfWidth) > 1e-6) return true;
            return Vector3D.Distance(at, m_builtAt) > RebuildDistance;
        }

        public bool Build(MyPlanet planet, Vector3D at)
        {
            if (planet == null) return false;
            Vector3D pc = planet.PositionComp.GetPosition();
            MyPlanet p = planet;
            Func<Vector3D, Vector3D> surface = v => p.GetClosestSurfacePointGlobal(ref v);

            Vector3D ground = surface(at);
            Vector3D up = ground - pc;
            if (up.LengthSquared() < 1.0) return false;
            up = Vector3D.Normalize(up);
            Vector3D pole = planet.PositionComp.WorldMatrixRef.Up;
            Vector3D east = Vector3D.Cross(pole, up);
            if (east.LengthSquared() < 1e-6) east = Vector3D.CalculatePerpendicularVector(up);   // standing on a pole
            east = Vector3D.Normalize(east);
            Vector3D north = Vector3D.Normalize(Vector3D.Cross(up, east));

            double lift = planet.MaximumRadius > 0 ? planet.MaximumRadius * 0.5 : HalfWidth * 4.0;   // v2: probe from well above
            var g = Relief.Sample(HalfWidth, Samples, (u, v) =>
            {
                Vector3D above = ground + east * u + north * v + up * lift;
                return Vector3D.Distance(surface(above), pc);
            });
            if (g == null) return false;

            int used;
            Segments = Relief.ContourWithinBudget(g, Relief.DefaultLevels, Relief.SegmentBudget, out used);
            Grid = g; Levels = used;
            m_centre = ground; m_east = east; m_north = north;
            m_planet = planet.EntityId; m_builtAt = at; m_builtHalf = HalfWidth; m_have = true;
            Body = NameOf(pc);
            return true;
        }

        /// <summary>Where a point sits on the chart, 0..1 both ways (y north). False when off it.</summary>
        public bool Locate(Vector3D at, out float cx, out float cy)
        {
            cx = 0.5f; cy = 0.5f;
            if (Grid == null || Grid.HalfWidth <= 0.0) return false;
            Vector3D d = at - m_centre;
            double u = Vector3D.Dot(d, m_east) / (2.0 * Grid.HalfWidth) + 0.5;
            double v = Vector3D.Dot(d, m_north) / (2.0 * Grid.HalfWidth) + 0.5;
            cx = (float)u; cy = (float)v;
            return u >= 0.0 && u <= 1.0 && v >= 0.0 && v <= 1.0;
        }

        public string Legend() { return Ready ? Relief.Legend(Grid, Segments.Count, Levels) : "no chart"; }

        static string NameOf(Vector3D centre)
        {
            var bodies = MapHost.Bodies;
            if (bodies == null) return "";
            // The nearest catalogue body whose own radius contains this centre;
            // no claim about how the spawner offsets a planet's origin is needed.
            int best = -1; double bestD = double.MaxValue;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                double dx = b.X - centre.X, dy = b.Y - centre.Y, dz = b.Z - centre.Z;
                double d = dx * dx + dy * dy + dz * dz;
                if (d < bestD && d < b.Radius * b.Radius) { bestD = d; best = i; }
            }
            return best >= 0 ? bodies[best].Name ?? "" : "";
        }
    }
}
