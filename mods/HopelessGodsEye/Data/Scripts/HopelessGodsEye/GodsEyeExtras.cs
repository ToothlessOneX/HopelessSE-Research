// GodsEyeExtras - replay, ballistic paths, the sky camera, the frame-rate
// governor. PURE.
//
//   REPLAY    every contact's position once a second for ReplaySec (10 min),
//             so the screen can show where everything was: ghost marks and
//             the camera on the target's old position, scrubbed on a timeline
//   PATHS     where an airborne contact goes if nothing pushes it: integrated
//             through the game's own gravity field (adapter), to the ground
//   SKY       a camera at the screen looking up; the HUD names the bodies
//   GOVERNOR  the main view's frame rate held at a target by giving the live
//             pictures fewer frames, then dropping second pictures, then size

using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    // ================================================================ replay
    public class Recording
    {
        public string Name = "";
        public Relation Rel;
        public ContactKind Kind;
        public readonly List<double> T = new List<double>();
        public readonly List<V3> P = new List<V3>();
    }

    public class Recorder
    {
        public const double Step = 1.0;
        public double KeepSec = 600;
        readonly Dictionary<long, Recording> _r = new Dictionary<long, Recording>();
        readonly List<long> _drop = new List<long>();
        double _last = double.NegativeInfinity, _first = double.NaN;
        public int Count { get { return _r.Count; } }
        public double Oldest { get { return double.IsNaN(_first) ? 0 : _first; } }
        public IEnumerable<KeyValuePair<long, Recording>> All { get { return _r; } }

        public void Update(EyeWorld w)
        {
            double now = w.SessionSeconds;
            if (now - _last < Step) return;
            _last = now;
            if (double.IsNaN(_first)) _first = now;
            for (int i = 0; i < w.Contacts.Count; i++)
            {
                var c = w.Contacts[i];
                if (c == null || c.Kind == ContactKind.Planet || c.Kind == ContactKind.Asteroid || !c.Position.IsFinite()) continue;
                Recording r;
                if (!_r.TryGetValue(c.Id, out r)) { r = new Recording(); _r[c.Id] = r; }
                r.Name = c.Name ?? ""; r.Rel = c.Rel; r.Kind = c.Kind;
                r.T.Add(now); r.P.Add(c.Position);
            }
            double cut = now - KeepSec;
            _first = Math.Max(_first, cut);
            _drop.Clear();
            foreach (var kv in _r)
            {
                var r = kv.Value;
                int k = 0;
                while (k < r.T.Count && r.T[k] < cut) k++;
                if (k > 0) { r.T.RemoveRange(0, k); r.P.RemoveRange(0, k); }
                if (r.T.Count == 0) _drop.Add(kv.Key);
            }
            for (int i = 0; i < _drop.Count; i++) _r.Remove(_drop[i]);
        }

        public Recording Get(long id) { Recording r; return _r.TryGetValue(id, out r) ? r : null; }

        /// <summary>Where a contact was at time t (linear between samples). False if it was not seen then.</summary>
        public static bool At(Recording r, double t, out V3 p)
        {
            p = new V3(0, 0, 0);
            if (r == null || r.T.Count == 0 || t < r.T[0] - Step || t > r.T[r.T.Count - 1] + Step) return false;
            if (t <= r.T[0]) { p = r.P[0]; return true; }
            for (int i = 1; i < r.T.Count; i++)
                if (r.T[i] >= t)
                {
                    double gap = r.T[i] - r.T[i - 1];
                    if (gap > Step * 5) { p = t - r.T[i - 1] < r.T[i] - t ? r.P[i - 1] : r.P[i]; return true; }
                    double k = gap > 1e-9 ? (t - r.T[i - 1]) / gap : 0;
                    p = r.P[i - 1] + (r.P[i] - r.P[i - 1]) * k;
                    return true;
                }
            p = r.P[r.P.Count - 1];
            return true;
        }
    }

    // ================================================================ paths
    public struct BallisticPath
    {
        public List<V3> Points;
        public bool Impact;
        public double ImpactSec;
        public V3 ImpactAt;
    }

    public static class Ballistic
    {
        /// <summary>
        /// Integrate an unpowered flight through a gravity field (semi-implicit
        /// Euler, dt fixed). Stops at 'seconds', or when the point drops under
        /// 'groundHeight' of the ground (groundAt returns the surface point
        /// below a position, or null when unknown: then the planet's radius is used).
        /// </summary>
        public static BallisticPath Fly(V3 p, V3 v, Func<V3, V3> gravity, PlanetFacts planet, Func<V3, V3> groundAt, double seconds, double dt)
        {
            var path = new BallisticPath { Points = new List<V3>() };
            path.Points.Add(p);
            if (gravity == null || dt <= 0) return path;
            int steps = (int)Math.Ceiling(seconds / dt);
            for (int i = 1; i <= steps; i++)
            {
                v = v + gravity(p) * dt;
                p = p + v * dt;
                path.Points.Add(p);
                if (planet.Valid && Below(p, planet, groundAt))
                {
                    path.Impact = true; path.ImpactSec = i * dt; path.ImpactAt = p;
                    break;
                }
            }
            return path;
        }

        static bool Below(V3 p, PlanetFacts planet, Func<V3, V3> groundAt)
        {
            double r = (p - planet.Center).Length();
            double ground = planet.Radius;
            if (groundAt != null)
            {
                V3 g = groundAt(p);
                ground = (g - planet.Center).Length();
            }
            return r <= ground;
        }

        /// <summary>Worth drawing: moving, off the ground, and in real gravity.</summary>
        public static bool Worth(Contact c, Func<V3, V3> gravity)
        {
            if (gravity == null || c.Kind == ContactKind.Planet || c.Kind == ContactKind.Asteroid || c.Kind == ContactKind.Station) return false;
            if (c.Altitude >= 0 && c.Altitude < 5) return false;
            return gravity(c.Position).Length() > 0.5;
        }
    }

    // ================================================================ sky
    public static class SkyView
    {
        public const double EyeHeightM = 3, PitchDeg = 50, TurnDegPerSec = 2;

        /// <summary>A camera at the screen looking up into the sky, turning slowly.
        /// Built as an orbit camera round a point above: the same type, so the
        /// HUD and the renderer treat it like any other view.</summary>
        public static OrbitCamera Make(V3 screen, V3 up, V3 north, double yawRad, double fovDeg, float cx, float cy, float halfH)
        {
            // Place the orbit's target far up and out along the view; the camera
            // then sits at the screen. tilt t below the horizon from the target
            // means the camera looks UP at angle t: we want PitchDeg.
            double d = 1000;
            double pitch = PitchDeg * Math.PI / 180;
            V3 n = (north - up * V3.Dot(north, up)).Normalized();
            V3 e = V3.Cross(n, up).Normalized();
            V3 h = n * Math.Cos(yawRad) + e * Math.Sin(yawRad);
            V3 eye = screen + up * EyeHeightM;
            V3 target = eye + h * (d * Math.Cos(pitch)) + up * (d * Math.Sin(pitch));
            var c = OrbitCamera.Make(target, up, north, yawRad, 5, d, fovDeg, cx, cy, halfH);
            // Re-aim: the orbit camera only looks down; set it at the eye looking at the target.
            c.Position = eye;
            c.Look = (target - eye).Normalized();
            V3 right = V3.Cross(c.Look, up);
            c.Right = right.Normalized();
            c.Up = V3.Cross(c.Right, c.Look).Normalized();
            c.Distance = d;
            return c;
        }
    }

    // ================================================================ governor
    /// <summary>
    /// Holds the main view near TargetFps. Level 0: the live pictures as tuned.
    /// 1: fewer feed frames (the rate floor rises). 2: second pictures (PIP,
    /// split) stop. 3: pictures drawn smaller. Steps down after 2 s under the
    /// target, back up after 5 s comfortably over it, so it does not hunt.
    /// </summary>
    public class FpsGovernor
    {
        public double TargetFps = 45;
        public bool Enabled = true;
        public int Level { get; private set; }
        public int Changes { get; private set; }
        double _below = -1, _above = -1;
        public const double DownAfter = 2, UpAfter = 5, UpMargin = 1.12;

        public void Update(double mainMs, double now)
        {
            if (!Enabled || mainMs <= 0) { if (Level != 0) { Level = 0; Changes++; } return; }
            double fps = 1000.0 / mainMs;
            if (fps < TargetFps * 0.97)
            {
                _above = -1;
                if (_below < 0) _below = now;
                if (now - _below >= DownAfter && Level < 3) { Level++; Changes++; _below = now; }
            }
            else if (fps > TargetFps * UpMargin)
            {
                _below = -1;
                if (_above < 0) _above = now;
                if (now - _above >= UpAfter && Level > 0) { Level--; Changes++; _above = now; }
            }
            else { _below = -1; _above = -1; }
        }

        /// <summary>The lowest feed rate (one frame in N) allowed at this level.</summary>
        public int MinRatio(int normal) { return Level >= 1 ? Math.Max(normal, 10) : normal; }
        public bool SecondPictures { get { return Level < 2; } }
        public double ScaleCap { get { return Level >= 3 ? 0.35 : 1.0; } }
    }
}
