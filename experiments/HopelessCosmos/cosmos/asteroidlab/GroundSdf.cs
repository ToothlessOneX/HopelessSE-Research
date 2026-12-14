// GroundSdf.cs (2026-11-10, the cm ground, step 2). Game-free (the plugin and AsteroidLab).
// Overlord: "Combining this with SDF should help" / OpenVDB-style, edits from the drill (EditLog.cs).
//
// THE GROUND AS ONE FUNCTION: g(p) > 0 in rock, < 0 in air (metres, the reads' sign: CosmosVoxels' content = 0.5 + g / voxel).
//   generator   g0 = R + h(dir, voxel) - |p| (the same CosmosPlanet.Surface the voxel reads use; voxel = the detail wanted, down to cm),
//               the caves cut in (min with CosmosCaves.Sdf) where one is near.
//   edits       in the order they were made: a CUT removes rock, g = min(g, s(p)); a FILL adds it, g = max(g, -s(p)); s = the shape's signed
//               distance (> 0 outside). A crater is a cut by its sphere. REVERT gives the generator back inside the shape:
//               g = (s(p) < 0) ? g0 : g. PAINT changes no shape.
//   speed       a bounding volume hierarchy over the edits' boxes: a point is tested only against the edits whose box holds it.
// Exact at any resolution: an edit is its analytic shape, not voxels.
using System; using System.Collections.Generic; using VRageMath;

sealed class GroundSdf
{
    public enum Op : byte { Cut = 1, Fill = 2, Revert = 3, Paint = 4, Crater = 5 }
    public enum Kind : byte { Sphere = 1, Capsule = 2, Box = 3, Other = 9 }
    internal struct Edit
    {
        public long Seq; public Op Op; public Kind Kind; public Vector3D A, B; public double R; public MatrixD M;   // as EditLog records them (planet metres)
        internal MatrixD Inv; internal BoundingBoxD Box;
    }

    public readonly CosmosPlanet P; readonly List<Edit> _edits = new List<Edit>(); Node _root; bool _dirty; readonly object _lk = new object();
    public long Evals, EditTests;
    public GroundSdf(CosmosPlanet p, CosmosBounds bounds = null) { P = p; B = bounds; }
    public readonly CosmosBounds B;   // the min/max (and slope) pyramid over the height: the BVH of the open terrain

    // ---- 2026-11-10 THE COLLISION QUERIES (the Overlord's list: CCD that cannot step through the ground)
    // 1 SAFE DISTANCE: the radial height difference g = R + h - |p| overstates the true distance on a slope; the true distance is at least
    //   g / sqrt(1 + s^2), s the steepest slope (|grad h|) within |g| of p, taken from the pyramid (its cells' sampled slopes x SLOPE_FACTOR,
    //   measured). The caves and the edits are exact distances (Lipschitz 1) and are combined after it (min / max), so the bound holds.
    public GroundBricks Bricks;   // 2026-11-10: the SDF bricks (caves, overhangs, edits): where one covers p its true distance replaces the bound
    public static long BrickSteps;
    public double SafeDistance(Vector3D p, double voxel)
    {
        double open = SafeDistanceOpen(p, voxel);
        if (Bricks != null)
        {   // two lower bounds of the same distance: the larger one is still a lower bound (CcdCheck BRICKS TUNNEL: the brick alone, read
            // safely, took 65 iterations a sweep against 24 for the height bound; the larger of the two is never worse than either)
            double db = -Bricks.At(p); if (double.IsNaN(db)) return open; System.Threading.Interlocked.Increment(ref BrickSteps);
            if ((db > 0) != (open > 0)) return 0; return db > 0 ? Math.Max(db, open) : Math.Min(db, open);
        }
        return open;
    }
    public static long SafeCalls;
    internal double SafeDistanceOpen(Vector3D p, double voxel)
    {
        System.Threading.Interlocked.Increment(ref SafeCalls);
        double len = p.Length(); if (len < 1) return 1e9; double w; int k;
        double g = P.R + P.Surface(p / len, voxel, out w, out k) - len, r = Math.Abs(g) + voxel, s = 10;   // s: no pyramid -> a steep default
        if (B != null) { double lo, hi, sl; if (B.Range(new BoundingBoxD(p - new Vector3D(r), p + new Vector3D(r)), out lo, out hi, out sl)) s = sl; }
        double d = g / Math.Sqrt(1 + s * s);
        if (P.Caves != null && d > -voxel && P.Caves.Near(new BoundingBoxD(p - new Vector3D(Math.Abs(d) + voxel), p + new Vector3D(Math.Abs(d) + voxel)))) { double cs = P.Caves.Sdf(p); if (cs < d) d = cs; }
        // the edits within reach of this step too, not only those whose box holds p (CcdCheck TUNNEL: a thin wall's box beside the path was
        // missed and the sweep stepped through it -- 18 tunnels in 455 shots)
        var hits = Hits(p, Math.Abs(d)); if (hits == null) return d;
        double d0 = d;
        foreach (var i in hits) { var e = _arr[i]; double sd = ShapeSd(ref e, p); switch (e.Op) { case Op.Cut: case Op.Crater: d = Math.Min(d, sd); break; case Op.Fill: d = Math.Max(d, -sd); break; case Op.Revert: if (sd < 0) d = d0; break; } }
        return d;
    }

    // 2 THE PYRAMID AS A BVH: a swept box above the highest ground under it is all air (skip), under the lowest all rock, else mixed.
    //   0 air, 1 rock, 2 mixed. Caves near or an edit touching the box: mixed (no shortcut).
    public int Classify(BoundingBoxD box)
    {
        if (B == null) return 2; double lo, hi; if (!B.Range(box, out lo, out hi)) return 2;
        double dMin, dMax; DistRange(box, out dMin, out dMax);
        bool special = (P.Caves != null && P.Caves.Near(box)) || Touches(box);
        if (dMin > P.R + hi) return special ? 2 : 0;
        if (dMax < P.R + lo) return special ? 2 : 1;
        return 2;
    }
    static void DistRange(BoundingBoxD b, out double dMin, out double dMax)
    {
        double cx = Math.Max(b.Min.X, Math.Min(0, b.Max.X)), cy = Math.Max(b.Min.Y, Math.Min(0, b.Max.Y)), cz = Math.Max(b.Min.Z, Math.Min(0, b.Max.Z));
        dMin = Math.Sqrt(cx * cx + cy * cy + cz * cz);
        double fx = Math.Max(Math.Abs(b.Min.X), Math.Abs(b.Max.X)), fy = Math.Max(Math.Abs(b.Min.Y), Math.Abs(b.Max.Y)), fz = Math.Max(Math.Abs(b.Min.Z), Math.Abs(b.Max.Z));
        dMax = Math.Sqrt(fx * fx + fy * fy + fz * fz);
    }
    bool Touches(BoundingBoxD box) { lock (_lk) { foreach (var e in _edits) if (e.Op != Op.Paint && e.Box.Intersects(box)) return true; } return false; }

    /// <summary>A sweep from 'from' along unit 'dir' for up to maxT m: the first t where the ground is hit (NaN: none). Steps by the safe
    /// distance (never past the surface), at least minStep; the last step is bisected to tol. Steps counts the work.</summary>
    public double Sweep(Vector3D from, Vector3D dir, double maxT, double voxel, double minStep, double tol, out int steps) { return Sweep(from, dir, maxT, voxel, minStep, tol, 0, false, out steps); }
    // PROBES (the Overlord, 2026-11-10: "log the time of impact, the number of iterations per CCD query, the penetration depth, and every tunnel
    // event"): every sweep counts its iterations and its time of impact; the caller reports penetration and tunnels (Tunnel()).
    public static long Queries, Iterations, HitsN, Tunnels; public static double LastToi = double.NaN, MaxPenetration, SumIterations;
    public static void Tunnel(string what) { System.Threading.Interlocked.Increment(ref Tunnels); TunnelNote = what; }
    public static string TunnelNote = "none";
    /// <summary>radius: the moving body's radius (the sweep stops when the ground comes within it). naive: step by the radial height difference
    /// (the old, unsafe step) -- the before/after test only.</summary>
    public double Sweep(Vector3D from, Vector3D dir, double maxT, double voxel, double minStep, double tol, double radius, bool naive, out int steps)
    {
        steps = 0; double t = 0, prevT = 0; System.Threading.Interlocked.Increment(ref Queries);
        while (t <= maxT)
        {
            var p = from + dir * t; double d = naive ? NaiveDistance(p, voxel) : SafeDistance(p, voxel); steps++;
            if (d >= -radius)
            {
                double a = prevT, b = t; while (b - a > tol) { double m = (a + b) / 2; if (At(from + dir * m, voxel) >= -radius) b = m; else a = m; steps++; }
                System.Threading.Interlocked.Add(ref Iterations, steps); System.Threading.Interlocked.Increment(ref HitsN); LastToi = b; return b;
            }
            prevT = t; t += Math.Max(-d - radius, minStep);
        }
        System.Threading.Interlocked.Add(ref Iterations, steps); return double.NaN;
    }
    double NaiveDistance(Vector3D p, double voxel) { return At(p, voxel); }   // the radial height difference (and edits), unscaled

    // ---- 2026-11-10 (the Overlord's second list) BODIES AS A FEW SPHERES AND CAPSULES, EXACT TIME OF IMPACT, A CAP, A STEP SCALE, RAYS
    /// <summary>One part of a body: a sphere (A == B) or a capsule A..B, radius R, in the body's frame (metres from its centre).</summary>
    public struct Prim { public Vector3D A, B; public double R; }
    public static double StepScale = 0.9;          // item 4: the step times this (MEASURED in CcdCheck: tunnels at 1.0 / 0.9 / 0.8)
    public static int MaxIter = 128;               // item 3 (CcdCheck: 64 -> 25 grazing caps of 133 sweeps, 128 -> 6): then the last safe t, and the event is logged
    public const double PullBack = 0.001;          // item 2: m short of the contact, so the next step starts outside
    public static long CapHits, ExactRefines; public static string CapNote = "none";

    /// <summary>The body's clearance at its centre c: min over the parts of (distance - radius). A capsule is sampled every s <= R along its
    /// axis and charged s/2 (any point between two samples is within s/2 of one), so it stays a safe bound. Item 1: d - r at each centre.</summary>
    public static bool SphereFirst = Environment.GetEnvironmentVariable("CCD_NOSPHERE") != "1";   // CCD_NOSPHERE=1: every part sampled (the before)
    public static long SphereShortcuts;
    public double Clearance(Prim[] body, Vector3D c, double voxel, bool exact)
    {
        // THE BODY'S BOUNDING SPHERE FIRST (task 117, the guard's cost): every point of the body is within Rb of c, so the safe distance at c
        // less Rb is a lower bound of the clearance. Far from the ground (more than one body size) that one sample is the answer; near it the
        // parts are sampled. (CcdCheck COST before: a ship's sweep 30 m up took 1191 us.)
        if (SphereFirst && !exact)
        {
            double rb = 0; foreach (var p in body) rb = Math.Max(rb, Math.Max(p.A.Length(), p.B.Length()) + p.R);
            double d0 = -SafeDistance(c, voxel) - rb; if (d0 > rb) { System.Threading.Interlocked.Increment(ref SphereShortcuts); return d0; }
        }
        double best = double.MaxValue;
        foreach (var pr in body)
        {
            var a = c + pr.A; var ab = pr.B - pr.A; double len = ab.Length();
            // samples every R along the axis for the bound; every 10 cm (at most R) for the "exact" refine -- a capsule sampled every R
            // missed a 20 cm wall between two samples and put its time of impact 17 cm late (CcdCheck BRICKS TUNNEL seed 3, a ship at 300 m/s).
            // Both charge s/2, so both stay lower bounds; the refine's time of impact is at most 5 cm early, never late.
            double sp = exact ? Math.Min(0.1, Math.Max(0.02, pr.R)) : Math.Max(0.05, pr.R);
            int n = len < 1e-9 ? 1 : (int)Math.Ceiling(len / sp) + 1; double s = n > 1 ? len / (n - 1) : 0;
            for (int i = 0; i < n; i++)
            {
                var p = n > 1 ? a + ab * (i / (double)(n - 1)) : a;
                double g = exact ? At(p, voxel) : SafeDistance(p, voxel);   // > 0 in rock
                double cl = -g - pr.R - s * 0.5;
                if (cl < best) best = cl;
            }
        }
        return best;   // < 0: touching
    }

    /// <summary>Sweeps a body (translation only, over one step) from c0 by 'move'. Returns the fraction of the move it can make (1: free).
    /// Conservative advancement by the safe clearance x StepScale; on contact the time of impact is made exact by secant / bisection between the
    /// last safe t and the first touching t, then pulled back PullBack m. At MaxIter iterations it stops at the last safe t and logs it.</summary>
    public double SweepBody(Prim[] body, Vector3D c0, Vector3D move, double voxel, out int iters, out double toiExact)
    {
        iters = 0; toiExact = double.NaN; double L = move.Length(); if (L < 1e-9) return 1; var dir = move / L;
        System.Threading.Interlocked.Increment(ref Queries);
        double t = 0, safeT = 0, minStep = Math.Max(1e-4, 0.05 * MinRadius(body));
        while (true)
        {
            if (++iters > MaxIter) { System.Threading.Interlocked.Increment(ref CapHits); CapNote = "a sweep of " + L.ToString("0.00") + " m stopped at " + safeT.ToString("0.000") + " m after " + MaxIter + " iterations"; break; }
            double cl = Clearance(body, c0 + dir * t, voxel, false);
            if (cl <= 0)
            {
                if (!FineAdvance)
                {   // the first rule (CCD_OLDREFINE=1): secant / bisection on the dense clearance of the function
                    double a = safeT, b = t, fa = Clearance(body, c0 + dir * a, voxel, true), fb = Clearance(body, c0 + dir * b, voxel, true);
                    if (fb > 0) { safeT = t; t += minStep; if (t > L) { System.Threading.Interlocked.Add(ref Iterations, iters); return 1; } continue; }
                    System.Threading.Interlocked.Increment(ref ExactRefines);
                    for (int k = 0; k < 40 && b - a > 1e-4 && iters < MaxIter; k++, iters++)
                    {
                        double m = fa - fb > 1e-12 ? a + (b - a) * fa / (fa - fb) : (a + b) / 2; if (m <= a || m >= b) m = (a + b) / 2;
                        double fm = Clearance(body, c0 + dir * m, voxel, true); if (fm > 0) { a = m; fa = fm; } else { b = m; fb = fm; }
                    }
                    toiExact = b; LastToi = b; System.Threading.Interlocked.Increment(ref HitsN); System.Threading.Interlocked.Add(ref Iterations, iters);
                    return Math.Max(0, a - PullBack) / L;
                }
                // THE FINE PHASE (task 117): the coarse bound (parts sampled every R, charged R/2) touched. From the last safe t, advance on the
                // FINE bound -- the parts sampled every 10 cm, charged 5 cm, each sample's safe distance -- which is still a lower bound and is
                // zero where the body meets the surface, so plain conservative advancement converges on the contact without a secant on the
                // function. Only the samples that can be the nearest are re-read (FOCUS: those within Focus m of the nearest; all of them again
                // after the body has gone Focus / 2). (The first rule refined with 40 secant steps of the whole dense body and stepped 1 cm at a
                // time through grazing: CcdCheck GUARD, 1.5 ms a body-step.)
                System.Threading.Interlocked.Increment(ref ExactRefines);
                var smp = FineSamples(body); var val = new double[smp.Count]; double tf = safeT, sinceFull = double.MaxValue; var keep = new List<int>();
                while (true)
                {
                    if (++iters > MaxIter) { System.Threading.Interlocked.Increment(ref CapHits); CapNote = "a fine sweep of " + L.ToString("0.00") + " m stopped at " + tf.ToString("0.000") + " m after " + MaxIter + " iterations"; break; }
                    var cc = c0 + dir * tf; double best = double.MaxValue;
                    if (sinceFull > Focus / 2)
                    {
                        keep.Clear(); for (int q = 0; q < smp.Count; q++) { val[q] = -SafeDistance(cc + smp[q].Off, voxel) - smp[q].Charge; best = Math.Min(best, val[q]); }
                        for (int q = 0; q < smp.Count; q++) if (val[q] <= best + Focus) keep.Add(q);
                        sinceFull = 0;
                    }
                    else foreach (int q in keep) { val[q] = -SafeDistance(cc + smp[q].Off, voxel) - smp[q].Charge; best = Math.Min(best, val[q]); }
                    if (best <= FineTol)
                    {
                        toiExact = tf; LastToi = tf; System.Threading.Interlocked.Increment(ref HitsN); System.Threading.Interlocked.Add(ref Iterations, iters);
                        return Math.Max(0, tf - PullBack) / L;
                    }
                    double stepF = Math.Max(best * StepScale, 1e-4); tf += stepF; sinceFull += stepF;
                    if (tf >= L) { System.Threading.Interlocked.Add(ref Iterations, iters); return 1; }   // the coarse bound was pessimistic: no contact this step
                }
                System.Threading.Interlocked.Add(ref Iterations, iters); return tf / L;
            }
            safeT = t; if (t >= L) break;
            t = Math.Min(L, t + Math.Max(cl * StepScale, minStep));
        }
        System.Threading.Interlocked.Add(ref Iterations, iters); return safeT / L;
    }
    public static bool FineAdvance = Environment.GetEnvironmentVariable("CCD_OLDREFINE") != "1";
    public const double Focus = 0.5, FineTol = 0.002;   // m: the samples kept near the contact; the clearance that counts as contact
    public struct Sample { public Vector3D Off; public double Charge; }
    /// <summary>The body's fine samples: each part every 10 cm (at most R) along its axis; Charge = its radius + half the spacing.</summary>
    static List<Sample> FineSamples(Prim[] body)
    {
        var l = new List<Sample>();
        foreach (var pr in body)
        {
            var ab = pr.B - pr.A; double len = ab.Length(), sp = Math.Min(0.1, Math.Max(0.02, pr.R));
            int n = len < 1e-9 ? 1 : (int)Math.Ceiling(len / sp) + 1; double s = n > 1 ? len / (n - 1) : 0;
            for (int i = 0; i < n; i++) l.Add(new Sample { Off = n > 1 ? pr.A + ab * (i / (double)(n - 1)) : pr.A, Charge = pr.R + s * 0.5 });
        }
        return l;
    }
    static double MinRadius(Prim[] body) { double r = double.MaxValue; foreach (var p in body) r = Math.Min(r, p.R); return r; }

    /// <summary>Item 5: a bullet or debris -- one ray (a sphere trace of its radius along the velocity) instead of a body sweep.</summary>
    public double Ray(Vector3D from, Vector3D move, double radius, double voxel, out int iters, out double toiExact)
    { return SweepBody(new[] { new Prim { R = Math.Max(radius, 1e-3) } }, from, move, voxel, out iters, out toiExact); }

    // 4 SMOOTH NORMALS: central differences of the ground function itself (its noise is smooth), not a bilinear grid's gradient (which
    //   jumps at every cell edge). Points out of the rock.
    public Vector3D Normal(Vector3D p, double voxel, double eps)
    {
        var n = new Vector3D(At(p - new Vector3D(eps, 0, 0), voxel) - At(p + new Vector3D(eps, 0, 0), voxel),
                             At(p - new Vector3D(0, eps, 0), voxel) - At(p + new Vector3D(0, eps, 0), voxel),
                             At(p - new Vector3D(0, 0, eps), voxel) - At(p + new Vector3D(0, 0, eps), voxel));
        double l = n.Length(); return l > 1e-12 ? n / l : Vector3D.Normalize(p);
    }

    public int Count { get { lock (_lk) return _edits.Count; } }
    /// <summary>The boxes of the edits that change the shape (the SDF bricks to build).</summary>
    public List<BoundingBoxD> EditBoxes() { var l = new List<BoundingBoxD>(); lock (_lk) foreach (var e in _edits) if (e.Op != Op.Paint) l.Add(e.Box); return l; }

    public void Add(Edit e)
    {
        if (e.Op == Op.Paint) return;   // no shape change
        if (e.Kind == Kind.Box) { e.Inv = MatrixD.Invert(e.M); var lb = new BoundingBoxD(e.A, e.B); e.Box = lb.TransformFast(e.M); }
        else if (e.Kind == Kind.Sphere) e.Box = new BoundingBoxD(e.A - new Vector3D(e.R), e.A + new Vector3D(e.R));
        else if (e.Kind == Kind.Capsule) { var bx = new BoundingBoxD(Vector3D.Min(e.A, e.B), Vector3D.Max(e.A, e.B)); bx.Inflate(e.R); e.Box = bx; }
        else e.Box = new BoundingBoxD(Vector3D.Min(e.A, e.B), Vector3D.Max(e.A, e.B));
        lock (_lk) { _edits.Add(e); _dirty = true; }
    }

    /// <summary>The shape's signed distance (> 0 outside), metres.</summary>
    public static double ShapeSd(ref Edit e, Vector3D p)
    {
        switch (e.Kind)
        {
            case Kind.Sphere: return (p - e.A).Length() - e.R;
            case Kind.Capsule:
            {
                var ab = e.B - e.A; double t = ab.LengthSquared() > 1e-12 ? MathHelper.Clamp(Vector3D.Dot(p - e.A, ab) / ab.LengthSquared(), 0, 1) : 0;
                return (p - (e.A + ab * t)).Length() - e.R;
            }
            case Kind.Box:
            {   // the box in its own frame (exact for a rigid transform)
                var q = Vector3D.Transform(p, e.Inv); var c = (e.A + e.B) * 0.5; var hsz = (e.B - e.A) * 0.5;
                var d = Vector3D.Abs(q - c) - hsz; var o = Vector3D.Max(d, Vector3D.Zero);
                return o.Length() + Math.Min(Math.Max(d.X, Math.Max(d.Y, d.Z)), 0);
            }
            default:
            {   // kept as its box only (EditLog: an ellipsoid or ramp)
                var c = (e.A + e.B) * 0.5; var hsz = (e.B - e.A) * 0.5; var d = Vector3D.Abs(p - c) - hsz; var o = Vector3D.Max(d, Vector3D.Zero);
                return o.Length() + Math.Min(Math.Max(d.X, Math.Max(d.Y, d.Z)), 0);
            }
        }
    }

    /// <summary>The generator alone at p (planet metres from the centre), detail to 'voxel' m.</summary>
    public double Generator(Vector3D p, double voxel)
    {
        double len = p.Length(); if (len < 1) return 1e9; double w; int k;
        double g = P.R + P.Surface(p / len, voxel, out w, out k) - len;
        if (P.Caves != null && g > -voxel && P.Caves.Near(new BoundingBoxD(p - new Vector3D(voxel), p + new Vector3D(voxel)))) { double cs = P.Caves.Sdf(p); if (cs < g) g = cs; }
        return g;
    }

    /// <summary>The ground at p with every edit applied in order.</summary>
    public double At(Vector3D p, double voxel)
    {
        System.Threading.Interlocked.Increment(ref Evals);
        double g0 = Generator(p, voxel); var hits = Hits(p); if (hits == null) return g0;
        double g = g0;
        foreach (var i in hits)
        {
            var e = _arr[i]; double s = ShapeSd(ref e, p); System.Threading.Interlocked.Increment(ref EditTests);
            switch (e.Op) { case Op.Cut: case Op.Crater: g = Math.Min(g, s); break; case Op.Fill: g = Math.Max(g, -s); break; case Op.Revert: if (s < 0) g = g0; break; }
        }
        return g;
    }

    // ---- the BVH (median split on the longest axis, leaves of up to 4 edits); rebuilt when edits were added
    sealed class Node { public BoundingBoxD Box; public Node L, R; public int[] Items; }
    Edit[] _arr = new Edit[0];
    List<int> Hits(Vector3D p) { return Hits(p, 0); }
    /// <summary>The edits whose box comes within r of p, in the order they were made.</summary>
    List<int> Hits(Vector3D p, double r)
    {
        Node root;
        lock (_lk) { if (_dirty) { _arr = _edits.ToArray(); var idx = new int[_arr.Length]; for (int i = 0; i < idx.Length; i++) idx[i] = i; _root = idx.Length > 0 ? Build(idx, 0, idx.Length) : null; _dirty = false; } root = _root; }
        if (root == null) return null; List<int> hits = null; var st = new Stack<Node>(); st.Push(root);
        while (st.Count > 0)
        {
            var n = st.Pop(); if (Far(n.Box, p, r)) continue;
            if (n.Items != null) { foreach (var i in n.Items) if (!Far(_arr[i].Box, p, r)) (hits ?? (hits = new List<int>())).Add(i); }
            else { st.Push(n.L); st.Push(n.R); }
        }
        if (hits != null && hits.Count > 1) hits.Sort((a, b) => _arr[a].Seq.CompareTo(_arr[b].Seq));   // the order they were made
        return hits;
    }
    /// <summary>The distance from p to the nearest EXACT feature surface within r: the edits' shapes (|their signed distance|) and the caves'.
    /// Never more than the true distance to that feature (a shape surface that is not ground any more only makes it smaller). r: none near.
    /// The SDF bricks take min(jump-flooded distance, this): a feature thinner than the bricks' sample spacing is never missed.</summary>
    internal double FeatureDistance(Vector3D p, double r)
    {
        double d = r; var hits = Hits(p, r);
        if (hits != null) foreach (var i in hits) { var e = _arr[i]; d = Math.Min(d, Math.Abs(ShapeSd(ref e, p))); }
        if (P.Caves != null && P.Caves.Near(new BoundingBoxD(p - new Vector3D(r), p + new Vector3D(r)))) d = Math.Min(d, Math.Abs(P.Caves.Sdf(p)));
        return d;
    }
    static bool Far(BoundingBoxD b, Vector3D p, double r) { var q = Vector3D.Clamp(p, b.Min, b.Max); return (q - p).LengthSquared() > r * r; }
    Node Build(int[] idx, int lo, int hi)
    {
        var n = new Node { Box = BoundingBoxD.CreateInvalid() }; for (int i = lo; i < hi; i++) n.Box.Include(_arr[idx[i]].Box);
        if (hi - lo <= 4) { n.Items = new int[hi - lo]; Array.Copy(idx, lo, n.Items, 0, hi - lo); return n; }
        var sz = n.Box.Size; int ax = sz.X >= sz.Y && sz.X >= sz.Z ? 0 : sz.Y >= sz.Z ? 1 : 2;
        Func<int, double> key = i => { var c = _arr[i].Box.Center; return ax == 0 ? c.X : ax == 1 ? c.Y : c.Z; };
        Array.Sort(idx, lo, hi - lo, Comparer<int>.Create((a, b) => key(a).CompareTo(key(b))));
        int mid = (lo + hi) / 2; n.L = Build(idx, lo, mid); n.R = Build(idx, mid, hi); return n;
    }

    /// <summary>The ground's top along the radial line through dir, between lo and hi m over R (bisection to 'tol' m); NaN if none.</summary>
    public double TopAlong(Vector3D dir, double lo, double hi, double voxel, double tol = 0.005)
    {
        dir.Normalize(); double step = Math.Max(voxel, 0.25), a = hi, ga = At(dir * (P.R + a), voxel);
        if (ga > 0) return double.NaN;   // rock at the top: none in range
        for (double b = hi - step; b >= lo - 1e-9; b -= step)
        {
            double gb = At(dir * (P.R + b), voxel);
            if (gb > 0) { double x0 = b, x1 = a; while (x1 - x0 > tol) { double m = (x0 + x1) / 2; if (At(dir * (P.R + m), voxel) > 0) x0 = m; else x1 = m; } return (x0 + x1) / 2; }
            a = b;
        }
        return double.NaN;
    }
}
