// GodsEyeTrack - what each contact has done lately. PURE.
//
// One track per contact id: where it has been (a point every TrailStep
// seconds when it has moved), when it was first seen, when last seen. The HUD
// draws the trail behind each contact, a velocity vector ahead of it (dead
// reckoning: where it will be in VectorSec at its present velocity), and a NEW
// tag for contacts that turned up after the screen started watching.
using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public class Track
    {
        public readonly List<V3> Points = new List<V3>();
        public readonly List<double> Times = new List<double>();
        public double FirstSeen, LastSeen, LastPoint;
        public string Name = "";
        public Relation Rel;
        public V3 FirstPos;
        public double TopSpeed;
    }

    public class Tracker
    {
        public const double TrailStep = 1.0;      // seconds between trail points
        public const int MaxPoints = 40;          // trail length: 40 s at the step
        public const double MinMove = 2.0;        // metres before a new point is kept
        public const double Forget = 30.0;        // a contact unseen this long is dropped
        public const double NewFor = 12.0;        // seconds a NEW tag shows
        public const double Settle = 5.0;         // contacts seen in the first seconds are not NEW

        readonly Dictionary<long, Track> _tracks = new Dictionary<long, Track>();
        readonly List<long> _drop = new List<long>();
        double _started = double.NaN;

        public int Count { get { return _tracks.Count; } }
        /// <summary>Since the caller last cleared them: ids that turned up, tracks that were dropped.</summary>
        public readonly List<long> Arrived = new List<long>();
        public readonly List<Track> Departed = new List<Track>();

        /// <summary>Speed along the trail between point i-1 and i, m/s.</summary>
        public static double SegmentSpeed(Track t, int i)
        {
            if (i <= 0 || i >= t.Points.Count) return 0;
            double dt = t.Times[i] - t.Times[i - 1];
            return dt > 1e-6 ? (t.Points[i] - t.Points[i - 1]).Length() / dt : 0;
        }

        public void Update(EyeWorld w)
        {
            double now = w.SessionSeconds;
            if (double.IsNaN(_started)) _started = now;
            for (int i = 0; i < w.Contacts.Count; i++)
            {
                var c = w.Contacts[i];
                if (c == null || c.Kind == ContactKind.Planet || c.Kind == ContactKind.Asteroid || !c.Position.IsFinite()) continue;
                Track t;
                if (!_tracks.TryGetValue(c.Id, out t))
                {
                    t = new Track { FirstSeen = now, LastPoint = double.NegativeInfinity, FirstPos = c.Position };
                    _tracks[c.Id] = t;
                    if (now - _started >= Settle) Arrived.Add(c.Id);
                }
                t.LastSeen = now;
                t.Name = c.Name ?? ""; t.Rel = c.Rel;
                double sp = c.Velocity.Length();
                if (sp > t.TopSpeed) t.TopSpeed = sp;
                if (now - t.LastPoint >= TrailStep)
                {
                    var pts = t.Points;
                    if (pts.Count == 0 || (pts[pts.Count - 1] - c.Position).Length() >= MinMove)
                    {
                        pts.Add(c.Position); t.Times.Add(now);
                        if (pts.Count > MaxPoints) { pts.RemoveAt(0); t.Times.RemoveAt(0); }
                    }
                    t.LastPoint = now;
                }
            }
            _drop.Clear();
            foreach (var kv in _tracks) if (now - kv.Value.LastSeen > Forget) _drop.Add(kv.Key);
            for (int i = 0; i < _drop.Count; i++) { Departed.Add(_tracks[_drop[i]]); _tracks.Remove(_drop[i]); }
        }

        public Track Get(long id) { Track t; return _tracks.TryGetValue(id, out t) ? t : null; }

        /// <summary>Turned up after the screen had settled, within the last NewFor seconds.</summary>
        public bool IsNew(long id, double now)
        {
            Track t;
            if (!_tracks.TryGetValue(id, out t)) return false;
            return t.FirstSeen - _started >= Settle && now - t.FirstSeen < NewFor;
        }

        /// <summary>Dead reckoning: where a contact will be after 'seconds' at its present velocity.</summary>
        public static V3 Ahead(Contact c, double seconds) { return c.Position + c.Velocity * seconds; }
    }
}
