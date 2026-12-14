// GodsEyeWorldData - what the adapter reads from the game for the HUD, and
// the ground point under a screen pixel. PURE.
using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    /// <summary>A GPS marker from the player's list.</summary>
    public struct Waypoint
    {
        public string Name;
        public V3 Position;
        public Rgba Color;
    }

    /// <summary>A grid's numbers, read every few seconds for the target only.</summary>
    public class GridDetail
    {
        public int Blocks, Damaged;
        public double MassKg, PowerMW, PowerMaxMW, ThrustN, CargoFill;
        public bool Own;
    }

    /// <summary>A saved camera spot: where it looked and from how far.</summary>
    public struct Mark
    {
        public bool Set;
        public V3 Focus;
        public double Distance;
    }

    public static class Ground
    {
        /// <summary>
        /// The ground point under a screen pixel: the ray from the camera meets a
        /// sphere through the camera's focus point around the planet centre (the
        /// local ground, near the focus), or the plane through the focus at right
        /// angles to 'up' in space. The adapter can snap it to the real surface.
        /// </summary>
        public static bool Pick(OrbitCamera cam, float sx, float sy, ViewPlan plan, PlanetFacts planet, out V3 hit)
        {
            hit = new V3(0, 0, 0);
            V3 o = cam.Position, d = cam.Ray(sx, sy);
            if (planet.Valid && plan.OnPlanet)
            {
                V3 c = planet.Center;
                double r = (plan.Focus - c).Length();
                V3 oc = o - c;
                double b = V3.Dot(oc, d), cc = V3.Dot(oc, oc) - r * r;
                double disc = b * b - cc;
                if (disc < 0) return false;
                double t = -b - Math.Sqrt(disc);
                if (t < 0) t = -b + Math.Sqrt(disc);
                if (t < 0) return false;
                hit = o + d * t;
                return true;
            }
            double den = V3.Dot(d, plan.Up);
            if (Math.Abs(den) < 1e-9) return false;
            double tp = V3.Dot(plan.Focus - o, plan.Up) / den;
            if (tp < 0) return false;
            hit = o + d * tp;
            return true;
        }
    }
}
