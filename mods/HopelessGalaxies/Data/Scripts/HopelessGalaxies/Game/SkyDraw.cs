// THE GALAXY IN THE SKY, DRAWN. Core/SkyStars.cs decides what is visible; this puts it on screen.
//
// Every frame on a machine with a screen: one point billboard per visible star, the centre glow and the arm haze,
// each placed DrawDistanceM out from the camera in its true direction and sized to its angular radius, so it
// looks infinitely far away. Planets in the world hide what is behind them (spheres refreshed every 2 s). Inside
// an atmosphere everything fades with the air density, because the game gives mods no sun direction to know
// day from night (measured 2026-10-22). The list is recomputed every 10 frames; directions barely move.
//
// A multiplayer client has no galaxy settings yet, so it has only home and draws nothing (stage G5).
using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;
using VRageRender;
using HopelessGalaxies.Core;

namespace HopelessGalaxies
{
    public static class SkyDraw
    {
        public const double DrawDistanceM = 15000.0;
        static readonly MyStringId Dot = MyStringId.GetOrCompute("WhiteDot");
        static List<SkyPoint> s_points = new List<SkyPoint>();
        static readonly List<Sphere> s_spheres = new List<Sphere>();
        static readonly List<MyPlanet> s_planets = new List<MyPlanet>();
        static int s_frame;
        public static bool Enabled = true;

        public static void Forget() { s_points.Clear(); s_spheres.Clear(); s_planets.Clear(); s_frame = 0; Enabled = true; }

        public static void Draw()
        {
            if (!Enabled || MyAPIGateway.Session == null || MyAPIGateway.Session.Camera == null) return;
            var stars = Galaxy.Stars;
            if (stars == null || stars.Count < 2) return;
            var eye = MyAPIGateway.Session.Camera.WorldMatrix.Translation;
            s_frame++;
            if (s_frame % 120 == 1)
            {
                s_spheres.Clear(); s_planets.Clear();
                var set = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(set, e => e is MyPlanet);
                foreach (var e in set)
                {
                    var p = (MyPlanet)e;
                    s_planets.Add(p);
                    var c = p.PositionComp.GetPosition();
                    s_spheres.Add(new Sphere(new GV(c.X, c.Y, c.Z), p.MinimumRadius));
                }
            }
            if (s_frame % 10 == 1)
            {
                double air = 0;
                foreach (var p in s_planets) if (p != null && !p.MarkedForClose && p.HasAtmosphere) air = Math.Max(air, p.GetAirDensity(eye));
                double fade = Math.Pow(Math.Max(0.0, 1.0 - air), 3);
                int own = Gates.SystemAt(eye);
                if (own < 0 && eye.Length() < (Galaxy.Config != null ? Galaxy.Config.HomeExtentKm * 1500.0 : 0)) own = 0;
                s_points = SkyStars.Compute(new GV(eye.X, eye.Y, eye.Z), stars, own, s_spheres, fade,
                                            Galaxy.Config != null, new GV(Galaxy.CentreX, Galaxy.CentreY, Galaxy.CentreZ));
            }
            foreach (var q in s_points)
            {
                var pos = eye + new Vector3D(q.Dir.X, q.Dir.Y, q.Dir.Z) * DrawDistanceM;
                var col = new Vector4(q.R * q.A, q.G * q.A, q.B * q.A, q.A);
                MyTransparentGeometry.AddPointBillboard(Dot, col, pos, (float)(q.Radius * DrawDistanceM), 0f, -1, MyBillboard.BlendTypeEnum.AdditiveBottom);
            }
        }
    }
}
