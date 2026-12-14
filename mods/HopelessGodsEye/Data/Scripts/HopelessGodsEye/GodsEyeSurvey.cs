// GodsEyeSurvey - ore survey, alarms, the hologram. PURE.
//
//   SURVEY  the view is swept a few points a frame: each screen point's ground
//           is probed for ore (adapter: the voxel material under the ground,
//           at several depths). Found ore stays as coloured marks, kept per
//           20 m cell, with a legend of counts.
//   ALARM   on when a collision is coming or a hostile is within AlarmRange;
//           the adapter switches the named blocks on the rising and falling edges.
//   HOLO    Role=holo: the target's real blocks as a turning hologram, for a
//           transparent LCD on a table; damage in red.

using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    // ================================================================ survey
    public struct OreMark { public V3 At; public string Ore; }

    public class OreSurvey
    {
        public const int GX = 32, GY = 18, MaxCells = 6000;
        public double CellM = 20;
        public int PerFrame = 24;
        readonly Dictionary<long, int> _seen = new Dictionary<long, int>();
        public readonly List<OreMark> Found = new List<OreMark>();
        readonly Queue<long> _order = new Queue<long>();
        int _scan;
        public int Probes, Hits;

        public void Clear() { _seen.Clear(); Found.Clear(); _order.Clear(); _scan = 0; }
        public int Cells { get { return _seen.Count; } }

        long Key(V3 p)
        {
            long x = (long)Math.Floor(p.X / CellM), y = (long)Math.Floor(p.Y / CellM), z = (long)Math.Floor(p.Z / CellM);
            unchecked { return (x * 73856093L) ^ (y * 19349663L) ^ (z * 83492791L); }
        }

        /// <summary>Probe the next few screen points of the sweep.</summary>
        public void Step(OrbitCamera cam, Lens lens, ViewPlan plan, EyeWorld w)
        {
            if (w.OreAt == null) return;
            float x0 = lens.Full ? lens.X0 : lens.Cx - lens.R, x1 = lens.Full ? lens.X1 : lens.Cx + lens.R;
            float y0 = lens.Full ? lens.Y0 : lens.Cy - lens.R, y1 = lens.Full ? lens.Y1 : lens.Cy + lens.R;
            for (int k = 0; k < PerFrame; k++)
            {
                // A stride through the grid so a sweep spreads over the whole view at once.
                int i = (_scan * 7 + 3) % (GX * GY); _scan++;
                float sx = x0 + (i % GX + 0.5f) * (x1 - x0) / GX, sy = y0 + (i / GX + 0.5f) * (y1 - y0) / GY;
                if (!EyeScene.InLens(lens, sx, sy, 0)) continue;
                V3 g;
                if (!Ground.Pick(cam, sx, sy, plan, w.Planet, out g)) continue;
                if (w.GroundSnap != null) g = w.GroundSnap(g);
                long key = Key(g);
                if (_seen.ContainsKey(key)) continue;
                string ore = w.OreAt(g) ?? "";
                Probes++;
                _seen[key] = ore.Length > 0 ? Found.Count : -1;
                _order.Enqueue(key);
                if (ore.Length > 0) { Found.Add(new OreMark { At = g, Ore = ore }); Hits++; }
                while (_seen.Count > MaxCells && _order.Count > 0) _seen.Remove(_order.Dequeue());
            }
            if (Found.Count > MaxCells) Found.RemoveRange(0, Found.Count - MaxCells);
        }

        /// <summary>Counts per ore, most first.</summary>
        public List<KeyValuePair<string, int>> Legend()
        {
            var d = new Dictionary<string, int>();
            foreach (var m in Found) { int n; d.TryGetValue(m.Ore, out n); d[m.Ore] = n + 1; }
            var l = new List<KeyValuePair<string, int>>(d);
            l.Sort((a, b) => b.Value != a.Value ? b.Value.CompareTo(a.Value) : string.CompareOrdinal(a.Key, b.Key));
            return l;
        }

        /// <summary>A fixed colour per ore name.</summary>
        public static Rgba ColorOf(string ore)
        {
            switch ((ore ?? "").ToLowerInvariant())
            {
                case "iron": return new Rgba(190, 120, 90);
                case "nickel": return new Rgba(120, 200, 120);
                case "cobalt": return new Rgba(80, 130, 255);
                case "magnesium": return new Rgba(240, 240, 240);
                case "silicon": return new Rgba(200, 180, 140);
                case "silver": return new Rgba(190, 200, 215);
                case "gold": return new Rgba(255, 200, 40);
                case "uranium": return new Rgba(120, 255, 60);
                case "platinum": return new Rgba(170, 220, 255);
                case "ice": return new Rgba(100, 230, 255);
            }
            uint h = 2166136261u;
            foreach (char c in ore ?? "") h = (h ^ c) * 16777619u;
            return new Rgba(100 + (int)(h % 156), 100 + (int)((h >> 8) % 156), 100 + (int)((h >> 16) % 156));
        }
    }

    // ================================================================ alarm
    public class AlarmLogic
    {
        public bool Active { get; private set; }
        public string Reason = "";
        public int Raised, Cleared;
        /// <summary>Seconds the alarm stays on after its cause clears (no flicker).</summary>
        public const double HoldSec = 5;
        double _clearAt = -1;

        /// <summary>Returns +1 on the rising edge, -1 on the falling edge, 0 otherwise.</summary>
        public int Update(ViewPlan plan, EyeSettings s, double now)
        {
            string why = "";
            if (plan.Candidates != null && (s.AlarmOn & 3) != 0)
            {
                var self = Intel.SelfOf(plan.Candidates);
                double sr = self != null ? self.Radius : 0;
                foreach (var c in plan.Candidates)
                {
                    if ((s.AlarmOn & 1) != 0 && Intel.Collision(c, sr)) { why = "collision " + EyeSettings.Clip(EyeSettings.Ascii(c.Name), 16); break; }
                    if ((s.AlarmOn & 2) != 0 && c.Rel == Relation.Hostile && c.Distance <= s.AlarmRangeM) { why = "hostile " + EyeSettings.Clip(EyeSettings.Ascii(c.Name), 16); break; }
                }
            }
            if (why.Length > 0)
            {
                Reason = why; _clearAt = -1;
                if (!Active) { Active = true; Raised++; return 1; }
                return 0;
            }
            if (!Active) return 0;
            if (_clearAt < 0) _clearAt = now + HoldSec;
            if (now >= _clearAt) { Active = false; Cleared++; Reason = ""; _clearAt = -1; return -1; }
            return 0;
        }
    }
}
