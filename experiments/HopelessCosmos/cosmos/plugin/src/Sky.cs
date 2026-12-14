// HOPELESS COSMOS -- THE SKY (game-free: test/SkyCheck runs it offline).
//
// Overlord, 2026-11-07: "I want the planets day and night cycle to be real, so the planets need to work as they do in real life, but
// everything needs scaled and distanced to make things appropriate for looks and gameplay." Agreed design (vault
// Inbox/hopeless-cosmos-2026-11-07.md): the bodies stay fixed in the world (the game's voxel physics is static); the MOTION LIVES IN
// THE SKY. ONE physical sun; near a planet the sun is placed in that planet's turning, tilted, orbiting frame; in deep space at its
// true place; between the two the direction slides over the edge of the gravity well.
//
// THE FRAME (planet-fixed coordinates; the spin axis is the planet's own local +Y, which is where the game puts a planet's poles):
//   orbit angle    theta = 2 pi t / Year + phase            (the sun's place along the planet's year)
//   spin angle     phi   = 2 pi t (1/Day - 1/Year)          (the ground's turn, so that noon to noon is exactly Day: the solar day)
//   sun, orbit frame  s0 = (-cos theta, 0, -sin theta)       (from the planet toward the sun, in the orbit plane)
//   tilt            s1 = RotX(+tilt) s0                       (the equator is tilted to the orbit by the obliquity)
//   turn            s  = RotY(-phi) s1                        (the ground turns under the sun)
//   world           s_world = TransformNormal(s, planet world matrix)
// Declination = asin(s1.Y) runs from -tilt to +tilt over the year: seasons; |latitude| > 90 - tilt gets polar day and night.
using System;
using System.Collections.Generic;
using VRageMath;

namespace HopelessCosmos
{
    /// <summary>One body's sky clock, in GAME seconds.</summary>
    public sealed class SkyBody
    {
        public string Name;
        public Vector3D Centre;              // world
        public MatrixD World = MatrixD.Identity;   // the body's orientation (its local +Y = spin axis)
        public double Radius;                // m, base surface
        public double GravityLimit;          // m from the centre: where its gravity ends (the game's own value when known)
        public double DaySeconds;            // solar day, game seconds
        public double YearSeconds;           // year, game seconds
        public double TiltDeg;               // obliquity
        public double Phase;                 // orbit angle at t = 0, rad
        public bool Retrograde;              // spins backwards (Venus, Uranus): tilt > 90 is given as 180 - tilt with the spin reversed
        public string Source = "";           // where the numbers come from

        /// <summary>Direction from the body toward the sun, in WORLD axes, at game time t (s).</summary>
        public Vector3D SunDirection(double t)
        {
            double theta = 2 * Math.PI * t / YearSeconds + Phase;
            // the orbit carries the sun the same way the ground turns, so the ground turns 1/Day - 1/Year (prograde) for a solar day of
            // exactly Day; spinning backwards it turns -(1/Day + 1/Year). (SkyCheck 2026-11-07 measured 1.898 h with + : fixed)
            double phi = 2 * Math.PI * t * (Retrograde ? -(1.0 / DaySeconds + 1.0 / YearSeconds) : (1.0 / DaySeconds - 1.0 / YearSeconds));
            var s0 = new Vector3D(-Math.Cos(theta), 0, -Math.Sin(theta));
            double e = MathHelper.ToRadians(TiltDeg), ce = Math.Cos(e), se = Math.Sin(e);
            var s1 = new Vector3D(s0.X, s0.Y * ce - s0.Z * se, s0.Y * se + s0.Z * ce);
            double cp = Math.Cos(-phi), sp = Math.Sin(-phi);
            var s = new Vector3D(s1.X * cp + s1.Z * sp, s1.Y, -s1.X * sp + s1.Z * cp);
            var w = Vector3D.TransformNormal(s, World);
            return Vector3D.Normalize(w);
        }

        /// <summary>The sun's declination in this body's sky at t (deg): + = north summer.</summary>
        public double Declination(double t)
        {
            double theta = 2 * Math.PI * t / YearSeconds + Phase;
            double e = MathHelper.ToRadians(TiltDeg);
            return MathHelper.ToDegrees(Math.Asin(Math.Sin(theta) * Math.Sin(e)));   // = s1.Y (SkyCheck caught the sign)
        }
    }

    /// <summary>The whole sky: the sun and the bodies. Answers "where is the sun from here".</summary>
    public sealed class Sky
    {
        public Vector3D SunPos;              // world, the physical sun's centre
        public double SunRadius;             // m
        public double SunIntensityRef = 50;  // the game's SunIntensity at RefDistance (Environment.sbc: 50)
        public double RefDistance;           // m: the Earth-like planet's distance, where the disc is the design size
        public double BlendWidth = 0.5;      // the slide runs from GravityLimit out by max(BlendWidth x GravityLimit, BlendMin)
        public double BlendMin = 60e3;       // m: a small moon's slide is not shorter than this (SkyCheck: 15 deg per km with 6 km)
        public SkyBody[] Bodies = new SkyBody[0];

        /// <summary>Result for one place.</summary>
        public struct Answer
        {
            public Vector3D ToSun;           // unit, world
            public double DiscDeg;           // the sun's angular diameter seen from here
            public double Intensity;         // the game's SunIntensity units
            public SkyBody Frame;            // the body whose frame wins here (null = deep space)
            public double Weight;            // 1 = fully that body's frame, 0 = true direction
            public double SunDistance;       // m, to the sun's centre (from the frame body's centre, or from here in deep space)
        }

        /// <summary>Weight of a body's frame at a place: 1 inside its gravity, 0 beyond GravityLimit x (1 + BlendWidth), smooth.</summary>
        public double FrameWeight(SkyBody b, Vector3D p)
        {
            double d = (p - b.Centre).Length(), a = b.GravityLimit, z = a + Math.Max(a * BlendWidth, BlendMin);
            if (d <= a) return 1; if (d >= z) return 0;
            double x = (d - a) / (z - a); return 1 - x * x * (3 - 2 * x);
        }

        public Answer At(Vector3D p, double t)
        {
            // Start from the sun's true direction, then slide toward each body's frame by its weight, the big wells first and the
            // small ones last (a moon inside a planet's reach wins near the moon). Where two wells' slides meet, the turn is
            // spread over both.
            var trueDir = SunPos - p; double trueDist = trueDir.Length(); trueDir /= trueDist;
            var ws = new System.Collections.Generic.List<KeyValuePair<double, SkyBody>>();
            foreach (var b in Bodies) { double w = FrameWeight(b, p); if (w > 0) ws.Add(new KeyValuePair<double, SkyBody>(w, b)); }
            ws.Sort((x, y) => y.Value.GravityLimit.CompareTo(x.Value.GravityLimit));
            var ans = new Answer { ToSun = trueDir, SunDistance = trueDist };
            foreach (var kv in ws)
            {
                var b = kv.Value; double w = kv.Key;
                ans.ToSun = Slerp(ans.ToSun, b.SunDirection(t), w);
                ans.SunDistance += ((SunPos - b.Centre).Length() - ans.SunDistance) * w;   // a planet's day sees the sun at the planet's distance
                if (w >= ans.Weight) { ans.Weight = w; ans.Frame = b; }
            }
            ans.DiscDeg = 2 * MathHelper.ToDegrees(Math.Asin(Math.Min(1.0, SunRadius / ans.SunDistance)));   // a sphere: asin, not atan (a flat disc)
            double r = RefDistance / ans.SunDistance; ans.Intensity = SunIntensityRef * r * r;          // inverse square
            return ans;
        }

        public static Vector3D Slerp(Vector3D a, Vector3D b, double w)
        {
            double c = MathHelper.Clamp(Vector3D.Dot(a, b), -1, 1);
            if (c > 0.9999995) return Vector3D.Normalize(a + (b - a) * w);
            double om = Math.Acos(c), so = Math.Sin(om);
            if (so < 1e-6)                                  // opposite: turn through any perpendicular
            {
                var perp = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(a));
                double ang = Math.PI * w; return Vector3D.Normalize(a * Math.Cos(ang) + perp * Math.Sin(ang));
            }
            return Vector3D.Normalize(a * (Math.Sin((1 - w) * om) / so) + b * (Math.Sin(w * om) / so));
        }
    }
}
