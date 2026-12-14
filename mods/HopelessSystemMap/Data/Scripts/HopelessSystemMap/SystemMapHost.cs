// WHAT EVERY MAP SCREEN SHARES: THE SYSTEM AS THE SAVE HAS IT, WHERE YOU ARE, AND WHERE THE SUN IS.
//
// Each screen running the map has its own camera (SystemMapScript.cs); they all draw the same model, so it
// lives here, once, filled by SystemMapSession from the game thread.
//
// THE PLANETS ARE READ, NOT GENERATED. Every few seconds the session walks the world's entities for
// planets (MyAPIGateway.Entities.GetEntities -> MyPlanet) and hands their numbers to Core/SystemModel,
// which says nothing changed unless a planet appeared, vanished or moved. So a base-game world, a modded
// one and a planet spawned mid-session all just appear -- the whole point of a standalone map: it needs no
// other mod to tell it what exists.
using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;
using HopelessSystemMap.Core;

namespace HopelessSystemMap
{
    public static class SystemMapHost
    {
        public static readonly SystemModel Model = new SystemModel();
        public static bool HavePlayer { get; private set; }
        public static Vector3D Player { get; private set; }
        public static bool HaveSun { get; private set; }
        public static Vector3D Sun { get; private set; }            // unit, from the world TOWARD the sun
        public static string WorldName { get; private set; }

        static readonly Dictionary<long, MyPlanet> s_planets = new Dictionary<long, MyPlanet>();
        static readonly HashSet<IMyEntity> s_ents = new HashSet<IMyEntity>();
        static readonly List<Sample> s_samples = new List<Sample>();
        static bool s_moaned;

        public static void Forget()
        {
            s_planets.Clear(); s_ents.Clear(); s_samples.Clear();
            Model.Update(new List<Sample>());
            HavePlayer = false; HaveSun = false; WorldName = null;
        }

        /// <summary>The live planet behind body i, or null.</summary>
        public static MyPlanet PlanetOf(int i)
        {
            if (i < 0 || i >= Model.Bodies.Count) return null;
            MyPlanet p;
            return s_planets.TryGetValue(Model.Bodies[i].S.Id, out p) && p != null && !p.MarkedForClose ? p : null;
        }

        /// <summary>Walk the world for planets; true when the model changed.</summary>
        public static bool Scan()
        {
            try
            {
                var ses = MyAPIGateway.Session;
                WorldName = ses != null ? ses.Name : null;
                s_ents.Clear(); s_samples.Clear(); s_planets.Clear();
                MyAPIGateway.Entities.GetEntities(s_ents, e => e is MyPlanet);
                foreach (var e in s_ents)
                {
                    var p = e as MyPlanet;
                    if (p == null || p.MarkedForClose) continue;
                    s_planets[p.EntityId] = p;
                    s_samples.Add(Read(p));
                }
                bool changed = Model.Update(s_samples);
                if (changed) Log("system: " + Model.Planets.Count + " planet(s), " + (Model.Bodies.Count - Model.Planets.Count) + " moon(s)");
                return changed;
            }
            catch (Exception e)
            {
                if (!s_moaned) { s_moaned = true; Log("reading the world's planets failed (logged once): " + e); }
                return false;
            }
        }

        static Sample Read(MyPlanet p)
        {
            var c = p.PositionComp.GetPosition();
            var s = new Sample
            {
                Id = p.EntityId, Name = p.StorageName, X = c.X, Y = c.Y, Z = c.Z,
                Radius = p.AverageRadius, MinRadius = p.MinimumRadius, MaxRadius = p.MaximumRadius,
                HasAtmosphere = p.HasAtmosphere, AtmosphereRadius = p.HasAtmosphere ? p.AtmosphereRadius : 0
            };
            // The generator carries the rest. Each read is guarded alone: a modded generator missing one field
            // costs that field, not the planet.
            var g = p.Generator;
            if (g != null)
            {
                try { s.Subtype = g.Id.SubtypeName; } catch { }
                try { s.SurfaceGravity = g.SurfaceGravity; } catch { }
                try { s.AirDensity = g.Atmosphere.Density; s.Oxygen = g.Atmosphere.OxygenDensity; } catch { }
                try { s.SurfaceMaterial = g.DefaultSurfaceMaterial != null ? g.DefaultSurfaceMaterial.Material : null; } catch { }
            }
            return s;
        }

        /// <summary>Every frame: where the local player is. Every second: where the sun is.</summary>
        public static void Tick(int tick)
        {
            try
            {
                var pl = MyAPIGateway.Session != null ? MyAPIGateway.Session.Player : null;
                HavePlayer = pl != null;
                if (HavePlayer) Player = pl.GetPosition();
            }
            catch { HavePlayer = false; }
            if (tick % 60 == 0)
            {
                try
                {
                    Vector3 d = Sandbox.Game.MyVisualScriptLogicProvider.GetSunDirection();
                    HaveSun = d.LengthSquared() > 0.5f;
                    if (HaveSun) Sun = Vector3D.Normalize(new Vector3D(d.X, d.Y, d.Z));
                }
                catch { HaveSun = false; }
            }
        }

        public static void Log(string m) { MyLog.Default.WriteLineAndConsole("[" + Credit.Prefix + "] " + m); }
    }
}
