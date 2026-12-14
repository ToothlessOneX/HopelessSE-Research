// IS SOMETHING ALREADY WHERE A PLANET WOULD GO?
//
// Asked before every spawn. A "yes" is not an error: the spot is declined and tried again later, never forced
// -- a hundred-kilometre voxel body spawned into another one is the failure this exists to prevent.
// Checked: every planet in the world (surface to surface, with the configured gap). Not checked yet: Real Gas
// Giants' bodies (stage 4 adds that client).
using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessGalaxies
{
    public static class Occupancy
    {
        /// <summary>A reason when the spot is taken, null when it is clear. Fails SAFE: an error answers "taken".</summary>
        public static string BlockedAt(Vector3D centre, double radius, double gap)
        {
            try
            {
                var ents = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(ents, e => e is MyPlanet);
                foreach (var e in ents)
                {
                    var p = e as MyPlanet;
                    if (p == null || p.MarkedForClose) continue;
                    double d = Vector3D.Distance(p.PositionComp.GetPosition(), centre);
                    double need = p.MaximumRadius + radius + gap;
                    if (d < need)
                        return "planet '" + (string.IsNullOrEmpty(p.StorageName) ? p.Name : p.StorageName) + "' is "
                             + ((d - p.MaximumRadius - radius) / 1000.0).ToString("N0") + " km surface to surface (need "
                             + (gap / 1000.0).ToString("N0") + " km)";
                }
                return null;
            }
            catch (Exception e) { Log.Error("occupancy check threw; declining the spot", e); return "check failed"; }
        }
    }
}
