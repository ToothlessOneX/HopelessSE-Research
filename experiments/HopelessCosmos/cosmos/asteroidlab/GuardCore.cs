// GuardCore.cs (2026-11-10): THE CCD GUARD'S DECISIONS, game-free, so the Lab runs the same code the plugin runs (CcdCheck GUARD; the plugin's
// CcdGuard feeds it the game's bodies). See the plugin's CcdGuard.cs for the list it implements (the Overlord's lists of 18:28 and 18:32).
using System; using System.Collections.Generic; using VRageMath;

sealed class GuardCore
{
    public const double Dt = 1.0 / 60, SleepSpeed = 0.1, WakeSpeed = 0.2; public const int SleepSteps = 60, MaxSub = 8, MaxKept = 4, KeptAge = 30;
    public struct Kept { public Vector3D P, N; public int Age; }
    /// <summary>One body's state between steps.</summary>
    public sealed class State
    {
        public double RMin; public int Slow; public bool Asleep; public readonly List<Kept> Contacts = new List<Kept>();
        public double LastClear = double.NaN, MovedSince, ClearAtPrev = double.NaN, Spin; public bool Predicted, WasFast; public Vector3D Prev; public Vector3D From, Dir, HitP, HitN; public double Toi, L; public object Hint;
    }
    public long BeforeTicks, AfterTicks, AfterSkipped, SkippedPyramid; public long Checked, Fast, Swept, SkippedCoherent, KeptTests, PredictedHits, Substeps, Tunnels, Repaired; public double SumIters, SumToi, MaxPen, LastToi = double.NaN; public long IterN;

    /// <summary>Before the physics step. c: the body centre (planet metres), v: its velocity, w2: |angular velocity|^2, g: gravity there.
    /// Returns true when a contact is predicted within this step (State.Toi along State.Dir from State.From).</summary>
    public bool Before(GroundSdf G, GroundBricks K, State t, GroundSdf.Prim[] body, Vector3D c, Vector3D v, double w2, Vector3D g)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try { return BeforeCore(G, K, t, body, c, v, w2, g); } finally { BeforeTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0; }
    }
    bool BeforeCore(GroundSdf G, GroundBricks K, State t, GroundSdf.Prim[] body, Vector3D c, Vector3D v, double w2, Vector3D g)
    {
        Checked++; t.ClearAtPrev = double.NaN; double sp = v.Length(); t.Predicted = false; t.WasFast = false;
        // item 8 (18:32): sleep
        if (t.Asleep) { if (sp > WakeSpeed) { t.Asleep = false; t.Slow = 0; } else return false; }
        else if (sp < SleepSpeed && w2 < 0.01) { if (++t.Slow >= SleepSteps) { t.Asleep = true; t.Contacts.Clear(); t.LastClear = double.NaN; return false; } } else t.Slow = 0;
        double L = sp * Dt; t.MovedSince += L;
        // the most any point of the body moves this step by turning: |w| x its farthest point from the centre x dt (the sweep below is a
        // translation; the turn is charged to the fast test and the margins instead)
        t.Spin = Math.Sqrt(w2) * Extent(body) * Dt;
        if (L + t.Spin <= t.RMin) return false; Fast++; t.WasFast = true; t.Prev = c;   // item 5 (18:28): CCD only when speed x dt > the smallest radius
        // item 6 (18:28) kept contacts; item 7 (18:32) temporal coherence
        for (int i = t.Contacts.Count - 1; i >= 0; i--) { var k = t.Contacts[i]; if (++k.Age > KeptAge) { t.Contacts.RemoveAt(i); continue; } t.Contacts[i] = k; }
        double margin = L + 0.05 + 0.5 * g.Length() * Dt * Dt + t.Spin;
        if (t.Contacts.Count == 0 && !double.IsNaN(t.LastClear) && t.LastClear - t.MovedSince > margin) { t.ClearAtPrev = t.LastClear - t.MovedSince + L; SkippedCoherent++; return false; }
        if (t.Contacts.Count > 0)
        {   // warm start: the kept points' own clearance along their normals first -- a body still closing on a kept contact is swept at once
            KeptTests++; bool closing = false; foreach (var k in t.Contacts) if (Vector3D.Dot(v, k.N) < 0 && -G.SafeDistance(k.P, 1) < L + t.RMin) closing = true;
            if (!closing) { double kc0 = G.Clearance(body, c, 1, false); t.LastClear = kc0; t.ClearAtPrev = kc0; t.MovedSince = 0; if (kc0 > 2 * L) { SkippedCoherent++; return false; } }
        }
        else { double kc = G.Clearance(body, c, 1, false); t.LastClear = kc; t.ClearAtPrev = kc; t.MovedSince = 0; if (kc > margin) { SkippedCoherent++; return false; } }
        // THE PYRAMID AS A BVH (18:28 item 2): the box the body sweeps through this step, grown by its size, all above the highest ground under
        // it (and no cave or edit in it) -> nothing to hit; no sweep
        { var sb = new BoundingBoxD(Vector3D.Min(c, c + v * Dt), Vector3D.Max(c, c + v * Dt)); sb.Inflate(Extent(body) + t.Spin + 0.05); if (G.Classify(sb) == 0) { SkippedPyramid++; return false; } }
        // the region's bricks, from the last leaf (temporal coherence)
        if (K != null) { var pb = new BoundingBoxD(Vector3D.Min(c, c + v * Dt), Vector3D.Max(c, c + v * Dt)); pb.Inflate(t.RMin + 2); K.Near(pb, ref t.Hint); }
        // item 9 (18:32): sub-steps with gravity
        // the path bends under gravity by at most g dt^2 / 8 off its chord; cut it into n parts so each part's bend stays under 1 % of the
        // smallest radius (n = sqrt(bend / tolerance)). (A first rule cut it by length, L / 4r: the parts were straight lines anyway and each
        // cost a sweep -- CcdCheck GUARD: 2.3 sub-steps a sweep, 3 ms a fast body-step.)
        double bend = g.Length() * Dt * Dt / 8, tolB = 0.01 * t.RMin;
        int n = Math.Min(MaxSub, Math.Max(1, (int)Math.Ceiling(Math.Sqrt(bend / Math.Max(1e-9, tolB))))); double h = Dt / n; Substeps += n; Swept++;
        var p = c; var vv = v; double done = 0;
        for (int s = 0; s < n; s++)
        {
            vv += g * h; var move = vv * h; int it; double toi;
            double f = G.SweepBody(body, p, move, 1, out it, out toi); SumIters += it; IterN++;
            if (f < 1)
            {
                double hitAt = done + f * move.Length(); t.Predicted = true; t.From = c; t.Dir = Vector3D.Normalize(v); t.Toi = hitAt; t.L = L; PredictedHits++; SumToi += hitAt; LastToi = hitAt;
                t.HitP = p + move * f; t.HitN = G.Normal(t.HitP, 1, 0.05); Keep(t, t.HitP, t.HitN); return true;
            }
            p += move; done += move.Length();
        }
        return false;
    }
    static double Extent(GroundSdf.Prim[] body) { double e = 0; foreach (var p in body) e = Math.Max(e, Math.Max(p.A.Length(), p.B.Length()) + p.R); return e; }
    static void Keep(State t, Vector3D p, Vector3D n)
    {
        for (int i = 0; i < t.Contacts.Count; i++) if ((t.Contacts[i].P - p).LengthSquared() < 0.25) { t.Contacts[i] = new Kept { P = p, N = n }; return; }
        if (t.Contacts.Count >= MaxKept) t.Contacts.RemoveAt(0); t.Contacts.Add(new Kept { P = p, N = n });
    }

    /// <summary>The body's CENTRE went through rock between c0 and c1: a body touching the ground keeps its centre at least its radius out, so
    /// a centre path that meets rock is a tunnel (not a slide or a bounce). Exact: the safe sweep with radius 0, confirmed on the function.</summary>
    public static bool CentreThrough(GroundSdf G, Vector3D c0, Vector3D c1, out double at)
    {
        at = double.NaN; var m = c1 - c0; double len = m.Length(); if (len < 1e-4) return G.At(c1, 1) > 0.005;
        int st; double t = G.Sweep(c0, m / len, len, 1, 0.01, 0.002, 0, false, out st); if (double.IsNaN(t)) return false;
        for (double u = t; u <= Math.Min(len, t + 0.05); u += 0.005) if (G.At(c0 + m / len * u, 1) > 0.005) { at = u; return true; }
        return false;
    }

    /// <summary>After the step, for a body that was fast: a TUNNEL when its centre went through rock on the way from where it was to where it
    /// is (or it ends deeper than its radius). Then where to put it back (shift, planet metres: the last clear point of the path, its radius
    /// short of the rock) and its new velocity: the normal part reflected by restitution x 0.2, the tangent part slowed by friction (Coulomb).
    /// (A first rule called it a tunnel when the body went past its predicted contact: a body sliding on after a contact is not one --
    /// CcdCheck GUARD, 3173 false events in 113 flights.)</summary>
    public bool After(GroundSdf G, State t, GroundSdf.Prim[] body, Vector3D c, Vector3D v, Func<Vector3D, double[]> material, out Vector3D shift, out Vector3D newV, out string note)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try { return AfterCore(G, t, body, c, v, material, out shift, out newV, out note); } finally { AfterTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0; }
    }
    bool AfterCore(GroundSdf G, State t, GroundSdf.Prim[] body, Vector3D c, Vector3D v, Func<Vector3D, double[]> material, out Vector3D shift, out Vector3D newV, out string note)
    {
        shift = Vector3D.Zero; newV = v; note = null; if (!t.WasFast) return false;
        // NOTHING TO CHECK when the body moved less than its clearance at the start of the step (a lower bound): no part of it can have
        // reached the ground on any path that short (cost: the check below is a sweep and a dense clearance)
        if (!double.IsNaN(t.ClearAtPrev) && (c - t.Prev).Length() + t.Spin < t.ClearAtPrev) { AfterSkipped++; return false; }
        double cl = G.Clearance(body, c, 1, false); if (cl < 0) { cl = G.Clearance(body, c, 1, true); if (cl < 0) MaxPen = Math.Max(MaxPen, -cl); }   // the exact one only where the bound says touching
        double at; bool through = CentreThrough(G, t.Prev, c, out at), deep = cl < -t.RMin;
        if (!through && !deep) return false;
        Tunnels++; GroundSdf.Tunnel("guard");
        var m = c - t.Prev; double len = m.Length(); var dir = len > 1e-9 ? m / len : Vector3D.Zero;
        double backT = through ? Math.Max(0, at - t.RMin - 0.01) : (t.Predicted ? Math.Max(0, Math.Min(len, t.Toi) - 0.01) : 0);
        var back = t.Prev + dir * backT; shift = back - c; var nrm = G.Normal(t.Prev + dir * (through ? at : backT), 1, 0.05);
        var hitP = t.Prev + dir * (through ? at : backT); var fr = material(hitP); double friction = fr[0], restitution = fr[1];   // item 7: the material where it hit, asked only now
        double e2 = MathHelper.Clamp(restitution, 0, 1) * 0.2, mu = Math.Max(0, friction);
        double vn = Vector3D.Dot(v, nrm); var vt = v - nrm * vn; double vn2 = vn < 0 ? -vn * e2 : vn, vtl = vt.Length();
        double slow = vtl > 1e-6 ? Math.Max(0, 1 - mu * (1 + e2) * Math.Abs(Math.Min(0, vn)) / vtl) : 0;
        newV = nrm * vn2 + vt * slow; Repaired++;
        note = (through ? "the centre went through rock " + at.ToString("0.00") + " m along a " + len.ToString("0.00") + " m step" : "ended " + (-cl).ToString("0.00") + " m deep") + (t.Predicted ? " (contact predicted " + t.Toi.ToString("0.00") + " m along)" : " (NO contact predicted)") + "; put back " + shift.Length().ToString("0.00") + " m; friction " + friction.ToString("0.00") + ", restitution " + restitution.ToString("0.00") + (fr.Length > 2 ? " (" + fr[2] + ")" : "");
        return true;
    }
}
