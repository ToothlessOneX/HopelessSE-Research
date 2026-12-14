// GIVING THIS MOD'S OWN PLANETS A SEA, THROUGH JAKARIA'S WATER MOD (owner, 2026-10-22, option "A").
//
// Server only. Every planet this mod spawns (and every one of ours already standing when the world loads) is
// queued once. For each: Core/SeaPlan decides how much of its surface should be sea (none for airless, scorched,
// frozen worlds and for moons); if any, its real ground is measured in SeaPlan.SampleCount evenly spread
// directions, a few per tick, and Water Mod is asked to create water whose surface is the radius that floods
// that fraction (WaterLink.MakeSea). The result is logged in metres from the planet's centre.
//
// ONCE PER PLANET, EVER. The keys of planets already decided are kept in the world's storage
// (HopelessGalaxies-water.txt). A player who removes a sea with Water Mod's own commands keeps it removed; a world
// that gains Water Mod later gets seas on its next load for the planets never decided. A planet that already has
// water (from another mod's WaterConfig.xml, or by hand) is left exactly as it is.
//
// GATES WAIT FOR THE SEA. A planet gate is placed on dry ground (Core/GateBuild.FindSite asks the sea's radius),
// so PlanetGates does not raise a gate on a planet whose sea is still being decided (Pending).
//
// Without Water Mod, or with one that cannot create water for other mods, nothing is queued, nothing waits, and
// nothing is written: planets spawn dry exactly as before.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRageMath;
using HopelessGalaxies.Core;

namespace HopelessGalaxies
{
    public static class SeaMaker
    {
        public const string File = "HopelessGalaxies-water.txt";
        const int SamplesPerTick = 32;

        sealed class Job { public int Key; public MyPlanet Planet; public string Name, Graft; public double Coverage; public List<double> Radii = new List<double>(); }

        static readonly List<Job> s_jobs = new List<Job>();
        static readonly HashSet<int> s_done = new HashSet<int>();
        static readonly HashSet<long> s_pendingPlanets = new HashSet<long>();
        static bool s_dirty;
        static int s_tick;

        public static void Forget() { s_jobs.Clear(); s_done.Clear(); s_pendingPlanets.Clear(); s_dirty = false; s_tick = 0; }

        /// <summary>Is this planet's sea still being decided? (Gates wait for it.)</summary>
        public static bool Pending(MyPlanet p) { return p != null && s_pendingPlanets.Contains(p.EntityId); }

        /// <summary>One of our planets exists: queue it unless it was decided before. Server.</summary>
        public static void Offer(Body b, MyPlanet planet)
        {
            if (!Galaxy.IsServer || planet == null || !WaterLink.CanCreate) return;
            int key = Catalogue.SeedKey(b.Seed);
            if (s_done.Contains(key) || s_pendingPlanets.Contains(planet.EntityId)) return;
            double cov = SeaPlan.Coverage(b, GeneratorPick.KindOf(b));
            if (cov <= 0) { Decide(key); return; }                       // a dry world: decided, nothing to wait for
            if (WaterLink.HasWater(planet)) { Decide(key); Log.Info("water: " + b.Name + " already has water (another mod's config or by hand); left as it is"); return; }
            s_jobs.Add(new Job { Key = key, Planet = planet, Name = b.Name, Graft = b.Graft, Coverage = cov });
            s_pendingPlanets.Add(planet.EntityId);
        }

        static void Decide(int key) { if (s_done.Add(key)) s_dirty = true; }

        public static void Tick()
        {
            if (!Galaxy.IsServer || s_jobs.Count == 0) return;
            if (++s_tick % 2 != 0) return;
            var j = s_jobs[0];
            try
            {
                if (j.Planet == null || j.Planet.MarkedForClose) { Finish(j); return; }
                var centre = j.Planet.PositionComp.GetPosition();
                double probe = j.Planet.MaximumRadius + 1000.0;
                for (int n = 0; n < SamplesPerTick && j.Radii.Count < SeaPlan.SampleCount; n++)
                {
                    double x, y, z; SeaPlan.Direction(j.Radii.Count, SeaPlan.SampleCount, out x, out y, out z);
                    var from = centre + new Vector3D(x, y, z) * probe;
                    var hit = j.Planet.GetClosestSurfacePointGlobal(ref from);
                    j.Radii.Add((hit - centre).Length());
                }
                if (j.Radii.Count < SeaPlan.SampleCount) return;

                double sea = SeaPlan.RadiusFor(j.Radii, j.Coverage);
                Finish(j);
                if (double.IsNaN(sea)) { Log.Warn("water: " + j.Name + " could not be measured; left dry"); return; }
                double lo = double.MaxValue, hi = 0; foreach (var r in j.Radii) { lo = Math.Min(lo, r); hi = Math.Max(hi, r); }
                string why;
                if (WaterLink.MakeSea(j.Planet, sea, out why))
                    Log.Info("water: " + j.Name + " (" + j.Graft + ") has a sea " + (sea / 1000.0).ToString("N3") + " km from its centre, "
                             + (sea - lo).ToString("N0") + " m above its lowest ground and " + (hi - sea).ToString("N0") + " m below its highest; "
                             + (SeaPlan.Covered(j.Radii, sea) * 100).ToString("0") + "% of the surface under water (aimed at " + (j.Coverage * 100).ToString("0") + "%)");
                else Log.Warn("water: " + j.Name + " got no sea: " + why);
            }
            catch (Exception e) { Finish(j); Log.Error("water: making the sea for " + j.Name + " failed; left dry", e); }
        }

        static void Finish(Job j)
        {
            s_jobs.Remove(j);
            if (j.Planet != null) s_pendingPlanets.Remove(j.Planet.EntityId);
            Decide(j.Key);
        }

        public static void Load()
        {
            s_done.Clear();
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInWorldStorage(File, typeof(SeaMaker))) return;
                string text;
                using (var r = MyAPIGateway.Utilities.ReadFileInWorldStorage(File, typeof(SeaMaker))) text = r.ReadToEnd();
                foreach (var line in text.Split('\n'))
                {
                    int k; var t = line.Trim();
                    if (t.Length > 0 && !t.StartsWith("#") && int.TryParse(t, out k)) s_done.Add(k);
                }
                Log.Info("water: " + s_done.Count + " planet(s) already decided in this world");
            }
            catch (Exception e) { Log.Error("water: reading " + File + " failed; planets already decided may be asked again (Water Mod leaves a planet with water alone)", e); }
        }

        public static void Save()
        {
            if (!s_dirty) return;
            try
            {
                var sb = new StringBuilder("# HopelessGalaxies: planets whose sea has been decided (one key per line). Not edited by hand.\n");
                foreach (var k in s_done) sb.Append(k).Append('\n');
                using (var w = MyAPIGateway.Utilities.WriteFileInWorldStorage(File, typeof(SeaMaker))) { w.Write(sb.ToString()); w.Flush(); }
                s_dirty = false;
            }
            catch (Exception e) { Log.Error("water: writing " + File + " failed", e); }
        }
    }
}
