using System;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace ProceduralSystemsV3
{
    internal static class PlanetSpawner
    {
        public static bool Spawn(BodySpec body, out string error)
        {
            error = null;
            if (body == null) { error = "body record is null"; return false; }
            try
            {
                // SpawnPlanet's position is the minimum corner of the octree
                // storage cube. Align the actual planet centre with our layout.
                double needed = body.DiameterMetres * (1.0 + body.HillMax);
                double storageSize = 64.0;
                for (int i = 0; i < 40 && storageSize < needed; i++) storageSize *= 2.0;
                if (storageSize < needed || double.IsInfinity(storageSize))
                {
                    error = "planet storage size is out of range";
                    return false;
                }

                double half = storageSize * 0.5;
                var minCorner = new Vector3D(body.X - half, body.Y - half, body.Z - half);
                IMyVoxelBase created = MyAPIGateway.Session.VoxelMaps.SpawnPlanet(
                    body.GeneratorSubtype, body.DiameterMetres, body.VoxelSeed, minCorner);
                if (created == null)
                {
                    error = "SpawnPlanet returned null for generator '" + body.GeneratorSubtype + "'";
                    return false;
                }

                if (!string.IsNullOrWhiteSpace(body.Name)) created.Name = body.Name;
                body.EntityId = created.EntityId;
                body.Spawned = true;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }
    }
}

