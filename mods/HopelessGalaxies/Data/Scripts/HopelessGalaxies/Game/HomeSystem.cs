// THE WORLD'S OWN PLANETS ARE THE HOME SYSTEM.
//
// HopelessGalaxies does not author a home system (owner, 2026-10-22: standalone, a pure planet generator).
// Whatever planets the world already has -- the base game's Star System, a scenario, another mod's -- are
// read live and become system 0, the system every generated one is placed around. They are known from the
// start and never charted from a seed; the map draws them from their real heightmaps.
//
// OUR OWN SPAWNED PLANETS ARE NOT HOME PLANETS. Every planet this mod spawns carries the entity name
// "HopelessGalaxies:<key>" (written at spawn, saved with the world), and is handed back to the generated
// body it belongs to instead of being counted here. Without that, each arrival would grow the home system,
// the map would show every outer planet twice, and the next build would space the galaxy from a home
// system that now reached into it.
//
// MOONS ARE INFERRED (the base game does not record them), with the rule Hopeless System Map ships and
// documents: B is a moon of A when A's radius is at least 1.5 x B's and B is within 6 of A's radii; the
// nearest qualifying parent wins; no moons of moons. Base-game moons sit 2.5-3 parent radii out; planets
// are more than thirty radii apart.
using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.ModAPI;
using VRageMath;
using HopelessGalaxies.Core;

namespace HopelessGalaxies
{
    public static class HomeSystem
    {
        public const string SpawnTag = "HopelessGalaxies:";

        public sealed class Reading
        {
            public readonly List<SuppliedBody> Bodies = new List<SuppliedBody>();
            public readonly List<MyPlanet> PlanetAt = new List<MyPlanet>();             // parallel to Bodies
            public readonly Dictionary<int, MyPlanet> Spawned = new Dictionary<int, MyPlanet>();   // seed key -> our planet
            public Vector3D Centre;
            public int AllPlanets;
        }

        /// <summary>Every live planet. Game thread.</summary>
        public static Reading Read()
        {
            var r = new Reading();
            var ents = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(ents, e => e is MyPlanet);
            var list = new List<MyPlanet>();
            foreach (var e in ents)
            {
                var p = e as MyPlanet;
                if (p == null || p.MarkedForClose) continue;
                r.AllPlanets++;
                int key;
                if (TryOurKey(p, out key)) { r.Spawned[key] = p; continue; }
                list.Add(p);
            }
            // Stable order, so body indices -- and therefore discovery records -- do not shuffle between loads.
            list.Sort((a, b) => a.EntityId.CompareTo(b.EntityId));

            Vector3D sum = Vector3D.Zero;
            foreach (var p in list)
            {
                var s = new SuppliedBody();
                string subtype = null;
                try { subtype = p.Generator != null ? p.Generator.Id.SubtypeName : null; } catch (Exception) { }
                if (string.IsNullOrEmpty(subtype)) subtype = "planet";
                s.Subtype = subtype;
                s.Name = string.IsNullOrEmpty(p.StorageName) ? subtype : p.StorageName;
                Vector3D c = p.PositionComp.GetPosition();
                s.X = c.X; s.Y = c.Y; s.Z = c.Z;
                s.RadiusM = p.AverageRadius;
                if (!(s.RadiusM > 0.0)) continue;
                s.System = 0; s.IsMoon = false; s.ParentSupplied = -1;
                s.Seed = unchecked((ulong)p.EntityId);
                r.Bodies.Add(s); r.PlanetAt.Add(p);
                sum += c;
            }
            r.Centre = r.Bodies.Count > 0 ? sum / r.Bodies.Count : Vector3D.Zero;
            HomeMoons.Infer(r.Bodies);
            return r;
        }

        public static bool TryOurKey(MyPlanet p, out int key)
        {
            key = 0;
            string n = p.Name;
            if (string.IsNullOrEmpty(n) || !n.StartsWith(SpawnTag, StringComparison.Ordinal)) return false;
            return int.TryParse(n.Substring(SpawnTag.Length), out key);
        }

    }
}
