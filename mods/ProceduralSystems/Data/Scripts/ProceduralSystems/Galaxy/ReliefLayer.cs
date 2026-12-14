using System;
using System.Collections.Generic;
using VRageMath;

namespace ProceduralSystems.Galaxy
{
    /// <summary>
    /// Holds one relief chart and decides when it has to be redrawn.
    ///
    /// The chart costs a few thousand surface probes to build and nothing to
    /// keep, so the only question that matters is when to throw it away. Every
    /// frame would be absurd; never would leave a player looking at ground they
    /// left ten kilometres behind.
    ///
    /// Rebuild when the block has moved far enough that the chart no longer
    /// describes where it is -- a third of the chart's half-width, so the marker
    /// never wanders near the edge -- or when the planet changes.
    ///
    /// TERRAIN DOES NOT MOVE, which is what makes caching safe at all. Digging
    /// changes voxels; it does not change the heightmap this samples. A chart
    /// that is a minute old is as correct as one built this frame.
    /// </summary>
    public class ReliefLayer
    {
        public ReliefData.Grid Grid;
        public List<ReliefData.Segment> Segments = new List<ReliefData.Segment>();
        public int Levels;
        public double BandMetres;

        long _planetId = 0;
        Vector3D _builtAt;
        bool _have;

        /// <summary>Half-width of the chart in metres. 1.5 km across at the default.</summary>
        public double HalfWidth = 750.0;

        /// <summary>Grid resolution. Probes cost N squared, so this is the dial that matters.</summary>
        public int Samples = ReliefData.DefaultSamples;

        public bool Ready { get { return _have && Grid != null; } }

        /// <summary>How far the block may move before the chart is rebuilt.</summary>
        public double RebuildDistance { get { return HalfWidth / 3.0; } }

        public void Clear()
        {
            _have = false;
            _planetId = 0;
            Grid = null;
            Segments.Clear();
            Levels = 0;
            BandMetres = 0.0;
        }

        /// <summary>
        /// True when the chart would have to be rebuilt for this position.
        /// Separated from Build so a caller can decide whether it can afford it
        /// this frame.
        /// </summary>
        public bool NeedsRebuild(long planetId, Vector3D at)
        {
            if (!_have || Grid == null) return true;
            if (planetId != _planetId) return true;
            return Vector3D.Distance(at, _builtAt) > RebuildDistance;
        }

        /// <summary>
        /// Build the chart around <paramref name="at"/>. surface is the planet's
        /// own GetClosestSurfacePointGlobal, injected so this is testable.
        /// </summary>
        public bool Build(long planetId, Vector3D planetCentre, double planetRadius,
                          Vector3D at, Func<Vector3D, Vector3D> surface)
        {
            if (surface == null) return false;

            // The chart is centred on the ground under the block, not on the
            // block: a panel 200 m up would otherwise put its own marker in the
            // middle of a chart of the sky.
            Vector3D ground;
            try { ground = surface(at); }
            catch { return false; }

            ReliefData.Grid g = ReliefData.Sample(planetCentre, planetRadius, ground,
                                                  HalfWidth, Samples, surface);
            if (g == null) return false;

            int used;
            var segs = ReliefData.ContourWithinBudget(g, ReliefData.DefaultLevels,
                                                      ReliefData.SegmentBudget, out used);

            Grid = g;
            Segments = segs;
            Levels = used;
            BandMetres = ReliefData.BandMetres(g, used);
            _planetId = planetId;
            _builtAt = at;
            _have = true;
            return true;
        }

        /// <summary>
        /// Where the block sits within the chart, 0..1 on both axes. Outside
        /// that range means the chart is stale and the caller should rebuild.
        /// </summary>
        public bool Locate(Vector3D at, out float cx, out float cy)
        {
            cx = 0.5f; cy = 0.5f;
            if (Grid == null || Grid.HalfWidth <= 0.0) return false;
            Vector3D d = at - Grid.Centre;
            double u = Vector3D.Dot(d, Grid.East) / (2.0 * Grid.HalfWidth) + 0.5;
            double v = Vector3D.Dot(d, Grid.North) / (2.0 * Grid.HalfWidth) + 0.5;
            cx = (float)u; cy = (float)v;
            return u >= 0.0 && u <= 1.0 && v >= 0.0 && v <= 1.0;
        }

        /// <summary>The legend line. Says what the chart covers and what a band is worth.</summary>
        public string Legend()
        {
            if (!Ready) return "no chart";
            if (Segments.Count == 0)
                return (HalfWidth * 2.0 / 1000.0).ToString("0.#") + " km across, ground is flat";
            return (HalfWidth * 2.0 / 1000.0).ToString("0.#") + " km across, "
                 + BandMetres.ToString("0") + " m per contour, "
                 + Grid.Relief.ToString("0") + " m total relief";
        }
    }
}
