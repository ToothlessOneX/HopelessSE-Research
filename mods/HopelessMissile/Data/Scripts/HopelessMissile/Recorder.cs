// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// FLIGHT RECORDER (server). 2 samples a second: time, position, velocity, phase, target position and
// distance, stored hydrogen and battery energy, armed. At the end of the flight (any end, also when the
// missile is destroyed) it writes one CSV to the world's storage folder and logs a report that sets the
// pre-launch range estimate against what was measured. Open the CSV with FlightReplay.html.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Sandbox.ModAPI;
using VRageMath;

namespace HopelessMissile
{
    public class FlightRecorder
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        readonly StringBuilder m_csv = new StringBuilder(64 * 1024);
        readonly string m_id, m_name;
        readonly RangeIn m_in; readonly RangeOut m_est;
        Vector3D m_launch, m_prev; bool m_havePrev;
        double m_path, m_h2Start = -1, m_elStart = -1, m_h2, m_el, m_t, m_maxSpeed, m_minDist = double.MaxValue;
        int m_rows; bool m_done;
        public const int MaxRows = 5000;
        public static int Written;
        public double MinDist { get { return m_minDist; } }
        readonly List<Vector3D> m_pts = new List<Vector3D>();
        Vector3D? m_lastTarget;

        /// Top-down track for the "Missile Track" app: "name|result|x,y;x,y;...|tx,ty" in metres from the launch
        /// point. Down = gravity at the end (or, in space, the plane of launch, end and target).
        public string Track2D(string name, string result, Vector3D grav)
        {
            var b = new StringBuilder();
            b.Append(name.Replace('|', '/')).Append('|').Append(result.Replace('|', '/')).Append('|');
            if (m_pts.Count == 0) return b.ToString() + "|";
            Vector3D o = m_launch, end = m_pts[m_pts.Count - 1];
            Vector3D up = grav.LengthSquared() > 0.01 ? Vector3D.Normalize(-grav) : Vector3D.Zero;
            Vector3D ax = end - o; if (ax.LengthSquared() < 1) ax = Vector3D.Forward;
            if (up == Vector3D.Zero)
            {
                Vector3D side = m_lastTarget.HasValue ? m_lastTarget.Value - o : Vector3D.CalculatePerpendicularVector(ax);
                up = Vector3D.Cross(ax, side); if (up.LengthSquared() < 1e-6) up = Vector3D.CalculatePerpendicularVector(ax);
                up.Normalize();
            }
            Vector3D x = ax - up * Vector3D.Dot(ax, up); if (x.LengthSquared() < 1e-6) x = Vector3D.CalculatePerpendicularVector(up); x.Normalize();
            Vector3D y = Vector3D.Cross(up, x);
            int step = Math.Max(1, m_pts.Count / 60);
            for (int i = 0; i < m_pts.Count; i += step)
            {
                var d = m_pts[i] - o;
                b.Append(Vector3D.Dot(d, x).ToString("0", Inv)).Append(',').Append(Vector3D.Dot(d, y).ToString("0", Inv)).Append(';');
            }
            var de = end - o; b.Append(Vector3D.Dot(de, x).ToString("0", Inv)).Append(',').Append(Vector3D.Dot(de, y).ToString("0", Inv));
            b.Append('|');
            if (m_lastTarget.HasValue) { var dt = m_lastTarget.Value - o; b.Append(Vector3D.Dot(dt, x).ToString("0", Inv)).Append(',').Append(Vector3D.Dot(dt, y).ToString("0", Inv)); }
            return b.ToString();
        }
        /// Hydrogen used in percent of the start, -1 when it carried none.
        public double H2UsedPct { get { return m_h2Start > 0 ? 100 * (m_h2Start - m_h2) / m_h2Start : -1; } }

        public FlightRecorder(string id, string name, Vector3D launch, RangeIn rin, RangeOut est)
        {
            m_id = id; m_name = name; m_launch = launch; m_in = rin; m_est = est;
            m_csv.Append("# HopelessMissile flight ").Append(id).Append(" '").Append(name.Replace("\n", " ")).Append("' ").Append(Credit.Version).Append('\n');
            m_csv.Append("# estimate: ").Append(rin.ToString()).Append(" -> ").Append(RangeEstimate.Short(est)).Append('\n');
            m_csv.Append("t,x,y,z,vx,vy,vz,speed,phase,tx,ty,tz,dist,h2_L,power_MWh,armed\n");
        }

        public void Sample(double t, Vector3D p, Vector3D v, string phase, Vector3D? target, double dist, double h2, double el, bool armed)
        {
            if (m_done) return;
            if (m_h2Start < 0) { m_h2Start = h2; m_elStart = el; }
            m_h2 = h2; m_el = el; m_t = t;
            if (m_havePrev) m_path += Vector3D.Distance(m_prev, p);
            m_prev = p; m_havePrev = true;
            double sp = v.Length(); if (sp > m_maxSpeed) m_maxSpeed = sp;
            if (dist >= 0 && dist < m_minDist) m_minDist = dist;
            if (m_pts.Count < MaxRows) m_pts.Add(p);
            if (target.HasValue) m_lastTarget = target;
            if (m_rows >= MaxRows) return;
            m_rows++;
            Append(t, 2); Append(p.X, 1); Append(p.Y, 1); Append(p.Z, 1); Append(v.X, 2); Append(v.Y, 2); Append(v.Z, 2); Append(sp, 2);
            m_csv.Append(phase).Append(',');
            if (target.HasValue) { Append(target.Value.X, 1); Append(target.Value.Y, 1); Append(target.Value.Z, 1); } else m_csv.Append(",,,");
            Append(dist, 1); Append(h2, 1); Append(el, 5);
            m_csv.Append(armed ? '1' : '0').Append('\n');
        }

        void Append(double v, int dec) { m_csv.Append(v.ToString(dec == 1 ? "0.0" : dec == 2 ? "0.00" : "0.#####", Inv)).Append(','); }

        /// Write the file and the report. Safe to call twice.
        public string Finish(string how)
        {
            if (m_done) return null;
            m_done = true;
            double straight = m_havePrev ? Vector3D.Distance(m_launch, m_prev) : 0;
            double h2Used = m_h2Start >= 0 ? m_h2Start - m_h2 : 0, elUsed = m_elStart >= 0 ? m_elStart - m_el : 0;
            var r = new StringBuilder();
            r.Append(m_id).Append(" FLIGHT REPORT (").Append(how).Append("): ").Append(m_t.ToString("0.0")).Append(" s, path ").Append(m_path.ToString("0")).Append(" m, launch-to-end ").Append(straight.ToString("0"))
             .Append(" m, top speed ").Append(m_maxSpeed.ToString("0.0")).Append(" m/s");
            if (m_minDist < double.MaxValue) r.Append(", closest to target ").Append(m_minDist.ToString("0.0")).Append(" m");
            r.Append(" | H2 used ").Append(h2Used.ToString("0")).Append(" L");
            if (m_t > 0 && h2Used > 0) r.Append(" (").Append((h2Used / m_t).ToString("0.##")).Append(" L/s mean; full-thrust sink ").Append(m_in.H2Rate.ToString("0.##")).Append(" L/s)");
            r.Append(", power used ").Append(elUsed.ToString("0.#####")).Append(" MWh");
            r.Append(" | estimate was ").Append(RangeEstimate.Short(m_est)).Append(" over ").Append(m_in.MaxFlight.ToString("0")).Append(" s");
            if (m_t > 1) r.Append(", measured path rate ").Append((m_path / m_t).ToString("0")).Append(" m/s vs estimate ").Append((m_est.Range / Math.Max(1, m_in.MaxFlight)).ToString("0")).Append(" m/s");
            Credit.Log(r.ToString());
            m_csv.Append("# report: ").Append(r.ToString().Replace("\n", " ")).Append('\n');
            try
            {
                string file = "flight_" + m_id.Trim('[', ']') + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", Inv) + ".csv";
                using (var w = MyAPIGateway.Utilities.WriteFileInWorldStorage(file, typeof(MissileSession))) w.Write(m_csv.ToString());
                Written++;
                Credit.Log(m_id + " flight log written: " + file + " (" + m_rows + " samples, world Storage folder of this mod)");
            }
            catch (Exception e) { Credit.Log(m_id + " flight log NOT written: " + e.Message); }
            // short line for the launcher app
            var sh = new StringBuilder();
            sh.Append(m_t.ToString("0")).Append(" s, ").Append(m_path >= 1000 ? (m_path / 1000).ToString("0.0") + " km" : m_path.ToString("0") + " m");
            if (m_minDist < double.MaxValue) sh.Append(", closest ").Append(m_minDist.ToString("0.0")).Append(" m");
            if (m_h2Start > 0) sh.Append(", H2 ").Append((100 * h2Used / m_h2Start).ToString("0")).Append("%");
            return sh.ToString();
        }
    }
}
