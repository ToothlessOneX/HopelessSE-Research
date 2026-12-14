using System;
using Sandbox.Game.Entities;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** THE LOCAL GROUND, AT A RESOLUTION THAT CAN PLACE GEOMETRY. ***
    ///
    /// MEASURED FAULT, 2026-10-08. The hydrology is solved on `RiverFlow`'s grid, which at
    /// 512x256 on a 60 km body has cells about **740 m across**. `WaterTable` and
    /// `Lithology.TryHorizon` therefore work from a surface radius that is a 740 m AVERAGE -- and
    /// that is fine for them, because a water table genuinely is a smooth, subdued replica of the
    /// topography. It is not fine for the thing that consumes them: a conduit is a metre-scale
    /// object, and within one flow cell the real surface swings far below its own average.
    ///
    /// Measured consequence, with no clamp: **63% of conduit segments sat above the true ground**,
    /// median depth **-17 m**. The same network measured against the coarse flow cell reported
    /// only 0.3% -- so the coarse statistic was the flattering one and the error was invisible
    /// behind it. (A first reading of this blamed conduits climbing into hills, which the owner
    /// correctly rejected: rising into high ground is legitimate behaviour and not what was
    /// happening.)
    ///
    /// *** WHY A CLAMP HERE IS PHYSICS AND NOT A FUDGE. ***
    /// Where the real ground dips below the regional water table, water EMERGES -- that is a
    /// spring or a seep, and `WaterTable` already counts them. So a conduit meeting the surface is
    /// a real feature; 63% of a network doing it is a resolution error. Clamping the conduit to
    /// the LOCAL ground keeps the first and removes the second.
    ///
    /// *** WHY AN ABSTRACT CLASS AND NOT A DELEGATE. *** `System.Func` is not in the Mod API's
    /// allowed namespace list, and the whitelist matches namespaces EXACTLY. Our own abstract
    /// type costs nothing and cannot be refused.
    /// </summary>
    public abstract class SurfaceProbe
    {
        /// <summary>Surface radius along a unit direction from the planet centre, metres.</summary>
        public abstract float RadiusAt(ref Vector3 dirUnit);
    }

    /// <summary>
    /// The game's own surface, through the 64 m cached lattice `SurfaceGrid` already maintains --
    /// an order of magnitude finer than the flow grid, LOD-stable, and fixed in storage space so
    /// two requests covering the same point get the same answer.
    /// </summary>
    public sealed class GridSurfaceProbe : SurfaceProbe
    {
        private readonly SurfaceGrid _grid;

        private readonly float _probeR;
        public GridSurfaceProbe(SurfaceGrid grid, float probeRadiusM) { _grid = grid; _probeR = probeRadiusM; }

        public override float RadiusAt(ref Vector3 dirUnit)
        {
            // `SurfaceGrid.Radius` takes a planet-relative POSITION and answers for its
            // direction, so a point far out along the ray is the way to ask about a direction.
            return _grid == null ? 0f : _grid.Radius(dirUnit * _probeR);
        }
    }

    /// <summary>
    /// A planet-backed probe for use before a `SurfaceGrid` exists -- one query per call, so it is
    /// for the one-off geology build and not for per-voxel work.
    /// </summary>
    public sealed class PlanetSurfaceProbe : SurfaceProbe
    {
        private readonly MyPlanet _planet;
        private readonly Vector3D _centre;
        private readonly double _maxR;

        public PlanetSurfaceProbe(MyPlanet planet)
        {
            _planet = planet;
            _centre = planet.PositionComp.GetPosition();
            _maxR = planet.MaximumRadius;
        }

        public override float RadiusAt(ref Vector3 dirUnit)
        {
            var d = new Vector3D(dirUnit.X, dirUnit.Y, dirUnit.Z);
            var s = _planet.GetClosestSurfacePointGlobal(_centre + d * _maxR);
            return (float)(s - _centre).Length();
        }
    }
}
