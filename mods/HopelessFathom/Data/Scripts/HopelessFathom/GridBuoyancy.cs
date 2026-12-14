using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessFathom
{
    /// <summary>Applies server-authoritative buoyancy to dynamic grids intersecting Fathom water.</summary>
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public class GridBuoyancy : MySessionComponentBase
    {
        static readonly HashSet<IMyEntity> s_entities = new HashSet<IMyEntity>();
        static readonly List<IMyCubeGrid> s_grids = new List<IMyCubeGrid>();
        static int s_ticks;

        public static int RefreshTicks = 120;
        // The water approximation is based on a grid's AABB, so cap it near neutral buoyancy.
        // A higher cap lets a fully submerged grid accelerate upward and repeatedly leave the sea.
        public static double MaxForceWeight = 1.05;
        public static double VerticalDampingRatio = 1.0;
        public static double MaxVerticalDampingRate = 8.0;
        public static double AngularDampingPerSecond = 1.5;
        public static int Scanned, WetGrids, Applied, Errors;
        public static double LastForceN, LastSubmerged, LastDampingN, LastVerticalSpeed;
        public static string LastWhy = "not run yet";

        public override void UpdateBeforeSimulation()
        {
            WetGrids = 0;
            if (!ServerOwnsPhysics()) { LastWhy = "waiting for server authority"; return; }
            if (Water.Draw != Water.Source.Own) { LastWhy = "another water mod owns the sea"; return; }
            if (PlanetWater.BoundPlanet == null) { LastWhy = "no water body bound"; return; }

            int interval = RefreshTicks < 1 ? 1 : RefreshTicks;
            if ((s_ticks++ % interval) == 0) RefreshGrids();
            LastWhy = "no dynamic grids intersecting water";

            for (int i = s_grids.Count - 1; i >= 0; i--)
            {
                IMyCubeGrid grid = s_grids[i];
                try
                {
                    if (grid == null || grid.Closed || grid.MarkedForClose)
                    { s_grids.RemoveAt(i); continue; }
                    if (grid.IsStatic) continue;
                    Apply(grid);
                }
                catch (Exception e)
                {
                    Errors++;
                    if (Errors <= 3) FathomLog.Line("grid buoyancy: " + e.ToString(), true);
                }
            }
        }

        static bool ServerOwnsPhysics()
        {
            try { return MyAPIGateway.Multiplayer == null || MyAPIGateway.Multiplayer.IsServer; }
            catch { return false; }
        }

        static void RefreshGrids()
        {
            s_grids.Clear(); s_entities.Clear(); Scanned = 0;
            MyAPIGateway.Entities.GetEntities(s_entities, null);
            foreach (IMyEntity entity in s_entities)
            {
                IMyCubeGrid grid = entity as IMyCubeGrid;
                if (grid == null) continue;
                s_grids.Add(grid); Scanned++;
            }
        }

        static void Apply(IMyCubeGrid grid)
        {
            var physics = grid.Physics;
            if (physics == null) return;

            BoundingBoxD box = grid.PositionComp.WorldAABB;
            Vector3D half = box.HalfExtents;
            if (half.X <= 0.0 || half.Y <= 0.0 || half.Z <= 0.0) return;

            Vector3D centre = box.Center;
            Vector3D planetCentre = PlanetWater.Centre;
            Vector3D radial = centre - planetCentre;
            double radius = radial.Length();
            if (radius < 1.0) return;
            Vector3D up = radial / radius;

            double waterRadius = PlanetWater.SeaRadius;
            double basinRadius = Lakes.LevelForPhysics(radial);
            if (!double.IsNaN(basinRadius) && basinRadius > 0.0) waterRadius = basinRadius;
            if (!(waterRadius > 0.0)) return;

            double groundRadius = PlanetWater.GroundRadius(centre);
            if (groundRadius >= waterRadius) return;

            // AABB support along local up approximates the grid's submerged cross-section without
            // sampling every cube. Cap total force so long, sparse grids cannot launch violently.
            double halfHeight = Math.Abs(up.X) * half.X
                              + Math.Abs(up.Y) * half.Y
                              + Math.Abs(up.Z) * half.Z;
            if (halfHeight < 0.05) return;
            double bottomRadius = radius - halfHeight;
            double topRadius = radius + halfHeight;
            if (bottomRadius >= waterRadius) return;

            double submerged = MathHelper.Clamp((waterRadius - bottomRadius) / (2.0 * halfHeight), 0.0, 1.0);
            if (submerged <= 0.0) return;

            double sx = half.X * 2.0, sy = half.Y * 2.0, sz = half.Z * 2.0;
            double displacedVolume = sx * sy * sz * submerged;
            double gravity = PlanetWater.GravityAt(centre);
            double mass = physics.Mass;
            if (!(gravity > 0.0) || !(mass > 0.0) || !(displacedVolume > 0.0)) return;

            double density = WaterPhysics.DensityOf(WaterLiquids.At(centre));   // 2026-11-06: this body's own liquid
            double maxForce = mass * gravity * Math.Max(0.0, MaxForceWeight);
            double buoyancyN = density * displacedVolume * gravity;
            if (buoyancyN > maxForce) buoyancyN = maxForce;

            // Linear waterline restoring stiffness is rho * g * waterplane area. Use its
            // critical-damping rate so a grid settles after crossing the surface instead of
            // feeding its upward speed back into another bounce. Only radial speed is damped;
            // horizontal motion remains available for sailing and drift.
            double verticalSpeed = Vector3D.Dot(physics.LinearVelocity, up);
            double waterplaneArea = (sx * sy * sz) / (2.0 * halfHeight);
            double restoringRate = Math.Sqrt(Math.Max(0.0, density * gravity * waterplaneArea / mass));
            double dampingRate = 2.0 * Math.Max(0.0, VerticalDampingRatio) * restoringRate;
            dampingRate = Math.Min(dampingRate, Math.Max(0.0, MaxVerticalDampingRate));
            double dampingN = mass * dampingRate * verticalSpeed * submerged;
            double forceN = MathHelper.Clamp(buoyancyN - dampingN, 0.0, maxForce);

            physics.AddForce(VRage.Game.Components.MyPhysicsForceType.APPLY_WORLD_FORCE,
                             (Vector3)(up * forceN), null, null);

            // Water also resists tumbling. Attenuate angular speed only while submerged, leaving
            // the grid's linear velocity and airborne rotation untouched.
            double dt = VRage.Game.MyEngineConstants.PHYSICS_STEP_SIZE_IN_SECONDS;
            double angularRate = Math.Max(0.0, AngularDampingPerSecond) * submerged;
            if (dt > 0.0 && angularRate > 0.0)
            {
                Vector3 angular = physics.AngularVelocity;
                float attenuation = (float)Math.Exp(-angularRate * dt);
                if (attenuation < 0.999999f)
                    physics.SetSpeeds((Vector3)physics.LinearVelocity, angular * attenuation);
            }

            WetGrids++;
            Applied++;
            LastForceN = forceN;
            LastDampingN = dampingN;
            LastVerticalSpeed = verticalSpeed;
            LastSubmerged = submerged;
            LastWhy = "damped buoyancy applied";
        }

        public static string Report()
        {
            return "grid buoyancy: " + LastWhy + "; scanned " + Scanned + ", wet " + WetGrids
                 + ", forces " + Applied + "; last " + LastForceN.ToString("0") + " N at "
                 + (LastSubmerged * 100.0).ToString("0") + "% submerged; vertical "
                 + LastVerticalSpeed.ToString("0.00") + " m/s, damping "
                 + LastDampingN.ToString("0") + " N; errors " + Errors;
        }

        protected override void UnloadData()
        {
            s_grids.Clear(); s_entities.Clear();
        }
    }
}
