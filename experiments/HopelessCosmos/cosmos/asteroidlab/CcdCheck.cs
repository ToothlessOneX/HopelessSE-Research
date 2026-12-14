// CcdCheck.cs (2026-11-10). usage: AsteroidLab.exe x --ccdcheck <seed>
// The ground's collision queries (GroundSdf) against brute force, on the planet's STEEPEST ground:
//   DISTANCE  the radial height difference g vs the true distance (the nearest surface point, brute force over a 0.2 m grid): how often g
//             overstates it (a sweep stepping by g could pass through), and the slope factor the safe bound needs (MEASURED, sets
//             CosmosBounds.SLOPE_FACTOR); then the safe distance with that factor: violations must be 0.
//   SWEEP     rays from 50 m up at random angles: the sweep's hit vs a 1 cm march's first crossing (pass-throughs must be 0), and its steps.
//   NORMALS   along 10 m of ground in 1 cm steps: the largest turn between neighbouring normals, smooth (central differences of the
//             function) vs a bilinear grid of 1 m columns (as the voxel reads build the ground).
using System; using System.Collections.Generic; using System.Diagnostics; using VRageMath;
static class CcdCheck
{
    public static int Run(int seed)
    {
        if (Environment.GetEnvironmentVariable("CCD_TILES") == "1") Environment.SetEnvironmentVariable("COSMOS_FINE_TEST", "1"); else Environment.SetEnvironmentVariable("COSMOS_NOFINE", "1");   // CCD_TILES=1: the game's path (fine tiles, COSMOS_TILECACHE)
        var P = CosmosPlanet.Make(120, seed); var B = new CosmosBounds(P, CosmosBounds.FINE_M, CosmosBounds.FINE_VOX, CosmosBounds.FINE_SLACK);
        var G = new GroundSdf(P, B); var rnd = new Random(seed * 31 + 5); double w; int k;
        Func<Vector3D, double> H = d => P.Surface(d, 1, out w, out k);
        // the steepest land: slope at 1 m from finite differences
        var cand = new List<KeyValuePair<double, Vector3D>>();
        for (int i = 0; i < 20000; i++)
        {
            var d = new Vector3D(rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1); d.Normalize(); double h0 = P.Surface(d, 1, out w, out k); if (k != 0 || h0 < 1) continue;
            var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); var e2 = Vector3D.Cross(d, e1);
            double gx = (H(Vector3D.Normalize(d + e1 / P.R)) - H(Vector3D.Normalize(d - e1 / P.R))) / 2, gy = (H(Vector3D.Normalize(d + e2 / P.R)) - H(Vector3D.Normalize(d - e2 / P.R))) / 2;
            cand.Add(new KeyValuePair<double, Vector3D>(Math.Sqrt(gx * gx + gy * gy), d));
        }
        cand.Sort((a, b) => b.Key.CompareTo(a.Key));
        Console.WriteLine("CCDCHECK seed " + seed + ": " + cand.Count + " land points; steepest slopes " + cand[0].Key.ToString("0.00") + " / " + cand[cand.Count / 100].Key.ToString("0.00") + " (top 1 %) / " + cand[cand.Count / 2].Key.ToString("0.00") + " (median) m/m");
        if (Environment.GetEnvironmentVariable("CCD_ONLY") == "bricks") return Bricks(P, B, G, cand, H) != 0 ? 1 : 0;   // the bricks and the guard alone
        // DISTANCE
        int over = 0, n = 0; double needF = 0, worstOver = 0; var pts = new List<Vector3D>(); var trueD = new List<double>();
        for (int i = 0; i < 160; i++)
        {
            var d = cand[i % 80].Value; var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); var e2 = Vector3D.Cross(d, e1);
            var dd = Vector3D.Normalize(d + (e1 * (rnd.NextDouble() - 0.5) + e2 * (rnd.NextDouble() - 0.5)) * 4 / P.R);
            double hh = H(dd), up = 0.2 + rnd.NextDouble() * 4.8; var p = dd * (P.R + hh + up);
            double g = P.R + hh - p.Length();   // < 0: air
            double r = Math.Abs(g) + 0.5, best = 1e9;
            for (double a = -r; a <= r; a += 0.2) for (double b = -r; b <= r; b += 0.2)
            {
                var q = Vector3D.Normalize(dd + (e1 * a + e2 * b) / P.R); var s = q * (P.R + H(q)); double l = (s - p).Length(); if (l < best) best = l;
            }
            n++; pts.Add(p); trueD.Add(best);
            if (-g > best + 1e-3) { over++; worstOver = Math.Max(worstOver, -g / best); }
            // the factor the bound needs here: |g| / sqrt(1 + (f s)^2) <= true  ->  f >= sqrt((g / true)^2 - 1) / s
            double lo, hi2, sl; B.Range(new BoundingBoxD(p - new Vector3D(r), p + new Vector3D(r)), out lo, out hi2, out sl); double s0 = sl / CosmosBounds.SLOPE_FACTOR;
            double ratio = -g / Math.Max(1e-6, best); if (ratio > 1 && s0 > 1e-9) needF = Math.Max(needF, Math.Sqrt(ratio * ratio - 1) / s0);
        }
        Console.WriteLine("DISTANCE " + n + " points 0.2-5 m over the steepest ground: the radial difference OVERSTATES the true distance at " + over + " (up to " + worstOver.ToString("0.00") + "x); the slope factor the bound needs: " + needF.ToString("0.00") + " (set " + CosmosBounds.SLOPE_FACTOR + ")");
        int viol = 0; double eff = 0;
        for (int i = 0; i < pts.Count; i++) { double sd = -G.SafeDistance(pts[i], 1); if (sd > trueD[i] + 1e-3) viol++; eff += sd / Math.Max(1e-6, trueD[i]); }
        Console.WriteLine((viol == 0 ? "PASS" : "FAIL") + "  SAFE the safe distance never exceeds the true one: " + viol + " of " + pts.Count + " over; it gives " + (100 * eff / pts.Count).ToString("0") + " % of the true distance on average (the step's efficiency)");
        // SWEEP
        int pass = 0, rays = 0, hits = 0; long stepsAll = 0; double worstErr = 0;
        for (int i = 0; i < 200; i++)
        {
            var d = cand[i % 80].Value; double h0 = H(d); var from = d * (P.R + h0 + 50);
            var dir = -d + Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)) * (rnd.NextDouble() * 2 - 1) * 1.5; dir.Normalize();
            int st; double t = G.Sweep(from, dir, 200, 1, 0.02, 0.005, out st); stepsAll += st; rays++;
            double tf = double.NaN; for (double u = 0; u <= 200; u += 0.01) if (G.At(from + dir * u, 1) >= 0) { tf = u; break; }
            if (double.IsNaN(tf)) continue; hits++;
            if (double.IsNaN(t) || t > tf + 0.02) { pass++; continue; }
            worstErr = Math.Max(worstErr, Math.Abs(t - tf));
        }
        Console.WriteLine((pass == 0 ? "PASS" : "FAIL") + "  SWEEP " + rays + " rays at the steepest ground, " + hits + " hit: passed through " + pass + "; worst |hit - 1 cm march| " + worstErr.ToString("0.000") + " m; " + (stepsAll / (double)rays).ToString("0") + " steps a ray (a 1 cm march: up to 20000)");
        // NORMALS
        var d0 = cand[0].Value; var f1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d0)); var f2 = Vector3D.Cross(d0, f1);
        Func<double, double, double> col = (a, b) => H(Vector3D.Normalize(d0 + (f1 * a + f2 * b) / P.R));
        double maxSmooth = 0, maxBil = 0; Vector3D prevS = Vector3D.Zero, prevB = Vector3D.Zero;
        for (double x = -5; x <= 5; x += 0.01)
        {
            double y = 0.37; var dir = Vector3D.Normalize(d0 + (f1 * x + f2 * y) / P.R); var p = dir * (P.R + H(dir));
            var ns = G.Normal(p, 1, 0.05);
            double i0 = Math.Floor(x), j0 = Math.Floor(y), tx = x - i0, ty = y - j0;   // bilinear over 1 m columns: its gradient
            double h00 = col(i0, j0), h10 = col(i0 + 1, j0), h01 = col(i0, j0 + 1), h11 = col(i0 + 1, j0 + 1);
            double sx = (h10 - h00) * (1 - ty) + (h11 - h01) * ty, sy = (h01 - h00) * (1 - tx) + (h11 - h10) * tx;
            var nb = Vector3D.Normalize(dir - f1 * sx - f2 * sy);
            if (prevS != Vector3D.Zero) { maxSmooth = Math.Max(maxSmooth, Math.Acos(MathHelper.Clamp(Vector3D.Dot(ns, prevS), -1, 1))); maxBil = Math.Max(maxBil, Math.Acos(MathHelper.Clamp(Vector3D.Dot(nb, prevB), -1, 1))); }
            prevS = ns; prevB = nb;
        }
        Console.WriteLine("NORMALS along 10 m of the steepest ground in 1 cm steps: the largest turn between neighbours -- smooth " + MathHelper.ToDegrees(maxSmooth).ToString("0.00") + " deg, bilinear 1 m grid " + MathHelper.ToDegrees(maxBil).ToString("0.00") + " deg");
        // TUNNEL (the Overlord: "an offline test that fires fast projectiles at thin walls and slopes. Measure the tunnel rate before and after"):
        // projectiles (radius 0.25 m) at 50-1000 m/s, one physics step 1/60 s, at (a) the steepest slopes, grazing, and (b) THIN WALLS: fill
        // edits 0.1-0.5 m thick standing on open ground. Truth: a 1 cm march along the step finds the first contact (rock within the radius).
        //   DISCRETE  the body tested only at the step's end (no CCD): a tunnel = the truth hits in the step but the end is not in contact
        //   NAIVE     a sweep stepping by the radial height difference (before the slope correction)
        //   SAFE      the sweep stepping by the safe distance (after)
        // A tunnel for a sweep = it found no hit, or found it later than the truth (past the surface). Penetration = how deep the body sits
        // at the hit the method reports.
        {
            var Gw = new GroundSdf(P, B); double rad = 0.25, dt = 1.0 / 60; var walls = new List<Vector3D>();
            for (int i = 0; i < 40; i++)
            {   // thin walls on open, gentle ground (a box edit: 4 m wide, 3 m tall, 0.1-0.5 m thick)
                var d = cand[cand.Count / 2 + i * 7].Value; double hh = H(d); var wcen = d * (P.R + hh + 1.4); var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); var e2 = Vector3D.Cross(d, e1);
                double th = 0.1 + 0.1 * (i % 5); var m = MatrixD.Identity; m.Right = e1; m.Up = d; m.Backward = e2; m.Translation = wcen;
                Gw.Add(new GroundSdf.Edit { Seq = i + 1, Op = GroundSdf.Op.Fill, Kind = GroundSdf.Kind.Box, A = new Vector3D(-th / 2, -1.6, -2), B = new Vector3D(th / 2, 1.6, 2), M = m });
                walls.Add(wcen); walls.Add(e1);
            }
            var counts = new Dictionary<string, int[]>();   // [shots, hits, tunnels discrete, naive, safe]
            long itSafe = 0, itNaive = 0; double penSafe = 0, penNaive = 0; int nSafe = 0, nNaive = 0;
            foreach (string target in new[] { "slope", "wall" })
                foreach (double v in new[] { 50.0, 200, 500, 1000 })
                {
                    var key = target + " " + v + " m/s"; var cnt = new int[5]; counts[key] = cnt;
                    for (int i = 0; i < 60; i++)
                    {
                        Vector3D from, dir;
                        if (target == "slope") { var d = cand[i % 80].Value; double hh = H(d); var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); dir = Vector3D.Normalize(-d * (0.15 + 0.5 * rnd.NextDouble()) + e1 * (rnd.NextDouble() * 2 - 1) + Vector3D.Cross(d, e1) * (rnd.NextDouble() * 2 - 1)); from = d * (P.R + hh) - dir * (v * dt * (0.2 + 0.6 * rnd.NextDouble())) + d * rad * 1.5; }
                        else { int wi = i % 40; var wc = walls[2 * wi]; var e1 = walls[2 * wi + 1]; dir = Vector3D.Normalize(e1 + Vector3D.Normalize(wc) * (rnd.NextDouble() * 0.2 - 0.1)); from = wc - dir * (v * dt * (0.2 + 0.6 * rnd.NextDouble())); }
                        var Gq = target == "wall" ? Gw : G; double L = v * dt; if (Gq.At(from, 1) >= -rad) { i--; continue; }   // a shot starts clear of the ground
                        cnt[0]++;
                        double tf = double.NaN; for (double u = 0; u <= L; u += 0.01) if (Gq.At(from + dir * u, 1) >= -rad) { tf = u; break; }
                        if (double.IsNaN(tf)) continue; cnt[1]++;
                        if (Gq.At(from + dir * L, 1) < -rad) cnt[2]++;   // discrete: the end is clear although the path hit
                        int st; double tn = Gq.Sweep(from, dir, L, 1, 0.01, 0.002, rad, true, out st); itNaive += st;
                        if (double.IsNaN(tn) || tn > tf + 0.02) cnt[3]++; else { penNaive = Math.Max(penNaive, Gq.At(from + dir * tn, 1) + rad); nNaive++; }
                        double ts = Gq.Sweep(from, dir, L, 1, 0.01, 0.002, rad, false, out st); itSafe += st;
                        if (double.IsNaN(ts) || ts > tf + 0.02) { cnt[4]++; GroundSdf.Tunnel(key); } else { penSafe = Math.Max(penSafe, Gq.At(from + dir * ts, 1) + rad); nSafe++; }
                    }
                }
            Console.WriteLine("TUNNEL projectiles r 0.25 m, one step of 1/60 s; tunnels of the shots that hit (DISCRETE no CCD / NAIVE radial step / SAFE slope-corrected sweep):");
            int totS = 0, totH = 0;
            foreach (var kv in counts) { var cc = kv.Value; totH += cc[1]; totS += cc[4]; Console.WriteLine("  " + kv.Key.PadRight(16) + " " + cc[1] + "/" + cc[0] + " hit: " + cc[2] + " / " + cc[3] + " / " + cc[4]); }
            Console.WriteLine((totS == 0 ? "PASS" : "FAIL") + "  TUNNEL the safe sweep: " + totS + " tunnels in " + totH + " hitting shots; iterations a query naive " + (itNaive / (double)Math.Max(1, nNaive + 1)).ToString("0") + ", safe " + (itSafe / (double)Math.Max(1, nSafe)).ToString("0")
                              + "; deepest penetration at the reported hit naive " + penNaive.ToString("0.000") + " m, safe " + penSafe.ToString("0.000") + " m; probe counters: queries " + GroundSdf.Queries + ", hits " + GroundSdf.HitsN + ", tunnels " + GroundSdf.Tunnels + " (last: " + GroundSdf.TunnelNote + "), last time of impact " + GroundSdf.LastToi.ToString("0.000") + " m along");
            if (totS > 0) return 1;
        }
        // BODIES (the Overlord's 18:32 list, items 1-5): a ship of 3 capsules and a bullet (a ray, r 0.05 m), swept for one 1/60 s step at the
        // steepest slopes and thin walls, at StepScale 1.0 / 0.9 / 0.8. Truth: the body's exact clearance marched every 1 cm (capsules every
        // 5 cm along their axis). A tunnel: the sweep says free (or stops past the truth's contact by > 2 cm). Penetration: the body's exact
        // clearance where the sweep leaves it (must not be < 0). Iterations, exact refinements and cap hits are the probes.
        {
            var ship = new[] { new GroundSdf.Prim { A = new Vector3D(0, 0, -3), B = new Vector3D(0, 0, 3), R = 1.2 }, new GroundSdf.Prim { A = new Vector3D(-3, 0, 0.5), B = new Vector3D(3, 0, 0.5), R = 0.4 }, new GroundSdf.Prim { A = new Vector3D(0, 1.2, 2), B = new Vector3D(0, 1.2, 2), R = 0.6 } };
            Func<GroundSdf.Prim[], GroundSdf, Vector3D, double> exactCl = (body, g, cc0) => { double best = 1e9; foreach (var pr in body) { var ab = pr.B - pr.A; int nn = Math.Max(1, (int)Math.Ceiling(ab.Length() / 0.05)) + 1; for (int i = 0; i < nn; i++) { var q = cc0 + pr.A + ab * (i / (double)Math.Max(1, nn - 1)); best = Math.Min(best, -g.At(q, 1) - pr.R); } } return best; };
            var Gw2 = new GroundSdf(P, B);
            for (int i = 0; i < 40; i++)
            {
                var d = cand[cand.Count / 2 + i * 7].Value; double hh = H(d); var wcen = d * (P.R + hh + 3); var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); var e2 = Vector3D.Cross(d, e1);
                double th = 0.1 + 0.1 * (i % 5); var m = MatrixD.Identity; m.Right = e1; m.Up = d; m.Backward = e2; m.Translation = wcen;
                Gw2.Add(new GroundSdf.Edit { Seq = i + 1, Op = GroundSdf.Op.Fill, Kind = GroundSdf.Kind.Box, A = new Vector3D(-th / 2, -3.5, -6), B = new Vector3D(th / 2, 3.5, 6), M = m });
            }
            foreach (var cfg in new[] { "1.0 3 64", "0.9 3 64", "0.8 3 64", "0.9 2.5 64", "0.9 2.5 128" })
            {
                var cp = cfg.Split(' '); double scale = double.Parse(cp[0], System.Globalization.CultureInfo.InvariantCulture); GroundSdf.StepScale = scale; CosmosBounds.SLOPE_FACTOR = double.Parse(cp[1], System.Globalization.CultureInfo.InvariantCulture); GroundSdf.MaxIter = int.Parse(cp[2]); long it0 = GroundSdf.Iterations, cap0 = GroundSdf.CapHits, ref0 = GroundSdf.ExactRefines;
                int shots = 0, hitsT = 0, tunnels = 0, inside = 0; double worstPen = 0; long iters = 0; var swT = Stopwatch.StartNew(); var rr = new Random(77);
                foreach (string what in new[] { "ship", "bullet" })
                    foreach (double v in what == "ship" ? new[] { 50.0, 150, 300 } : new[] { 300.0, 900 })
                        for (int i = 0; i < 40; i++)
                        {
                            bool wall = i % 2 == 1; var g = wall ? Gw2 : G; var body = what == "ship" ? ship : new[] { new GroundSdf.Prim { R = 0.05 } };
                            Vector3D from, dir; double L = v / 60;
                            if (!wall) { var d = cand[(i * 3) % 80].Value; double hh = H(d); var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); dir = Vector3D.Normalize(-d * (0.2 + 0.5 * rr.NextDouble()) + e1 * (rr.NextDouble() * 2 - 1)); from = d * (P.R + hh + 4) - dir * L * (0.2 + 0.6 * rr.NextDouble()); }
                            else { int wi = (i / 2) % 40; var d = cand[cand.Count / 2 + wi * 7].Value; double hh = H(d); var wc = d * (P.R + hh + 3); var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); dir = e1; from = wc - dir * L * (0.2 + 0.6 * rr.NextDouble()); }
                            if (exactCl(body, g, from) <= 0) continue; shots++;
                            double tf = double.NaN; for (double u = 0; u <= L; u += 0.01) if (exactCl(body, g, from + dir * u) <= 0) { tf = u; break; }
                            int it; double toi; double f = what == "ship" ? g.SweepBody(body, from, dir * L, 1, out it, out toi) : g.Ray(from, dir * L, 0.05, 1, out it, out toi); iters += it;
                            double end = f * L; double pen = exactCl(body, g, from + dir * end); if (pen < 0) { inside++; worstPen = Math.Max(worstPen, -pen); }
                            if (double.IsNaN(tf)) continue; hitsT++;
                            if (f >= 1 || end > tf + 0.02) { tunnels++; GroundSdf.Tunnel(what + " " + v + " m/s " + (wall ? "wall" : "slope") + " scale " + scale); }
                        }
                Console.WriteLine((tunnels == 0 && inside == 0 ? "PASS" : "FAIL") + "  BODIES step scale " + scale.ToString("0.0") + ", slope factor " + CosmosBounds.SLOPE_FACTOR + ", cap " + GroundSdf.MaxIter + ": " + shots + " sweeps (" + hitsT + " hit): tunnels " + tunnels + ", left inside the ground " + inside + " (deepest " + worstPen.ToString("0.0000") + " m); iterations a sweep " + (iters / (double)Math.Max(1, shots)).ToString("0.0") + ", exact refinements " + (GroundSdf.ExactRefines - ref0) + ", cap hits " + (GroundSdf.CapHits - cap0) + "; " + (swT.Elapsed.TotalMilliseconds * 1000 / Math.Max(1, shots)).ToString("0") + " us a sweep (with the 1 cm truth)");
            }
            GroundSdf.StepScale = 0.9; CosmosBounds.SLOPE_FACTOR = 2.5; GroundSdf.MaxIter = 128;
            // cost: a ship sweep vs a bullet ray, no truth march
            var cdir = cand[0].Value; double ch = H(cdir); var cfrom = cdir * (P.R + ch + 30); int itc; double tc;
            var sw1 = Stopwatch.StartNew(); int n1 = 0; while (sw1.ElapsedMilliseconds < 400) { G.SweepBody(ship, cfrom, -cdir * 5, 1, out itc, out tc); n1++; }
            var sw2 = Stopwatch.StartNew(); int n2 = 0; while (sw2.ElapsedMilliseconds < 400) { G.Ray(cfrom, -cdir * 5, 0.05, 1, out itc, out tc); n2++; }
            Console.WriteLine("COST a ship sweep (3 capsules) " + (sw1.Elapsed.TotalMilliseconds * 1000 / n1).ToString("0") + " us, a bullet ray " + (sw2.Elapsed.TotalMilliseconds * 1000 / n2).ToString("0") + " us (5 m step, 30 m up)");
        }
        if (Bricks(P, B, G, cand, H) != 0) return 1;
        // COST
        var sw = Stopwatch.StartNew(); int c = 0; while (sw.ElapsedMilliseconds < 500) { G.SafeDistance(pts[c % pts.Count], 1); c++; }
        Console.WriteLine("COST safe distance " + (sw.Elapsed.TotalMilliseconds * 1000 / c).ToString("0.0") + " us (with the pyramid's blocks built)");
        return viol == 0 && pass == 0 ? 0 : 1;
    }

    // BRICKS (the Overlord: 18:28 item 3 voxel SDF where the height field fails; 18:32 item 6 double-buffered rebuild + BVH refit, item 7
    // temporal coherence, item 10 quantized for multiplayer). Ground with the height field's failures made on purpose: OVERHANGS (a fill slab
    // standing out from a slope on a thin post), TUNNELS (capsule cuts through hills) and THIN WALLS. Bricks are marked dirty from the edits'
    // boxes and built by jump flooding.
    //   ACCURACY  brick distance vs the true distance (a 4 cm sign grid searched around the point): never more than the truth beyond the grid's
    //             own error, and how much closer to the truth than the height bound
    //   TUNNEL    the same projectiles and ship as above, through these places, sweeping with and without the bricks: tunnels, left inside,
    //             iterations a sweep (the bricks' true distance takes longer steps than the slope bound)
    //   SWAP      a worker rebuilds the bricks over and over (an edit toggled) while a reader reads: every brick the reader sees is a whole
    //             old or new one (its hash is one of the two), never a mix
    //   SAME      two separate builds of the same bricks: identical bytes; reads at 20000 points: identical bits
    //   BVH       body paths query the bricks near them with the last leaf as the start vs from the root: the same bricks, nodes visited
    static int Bricks(CosmosPlanet P, CosmosBounds Bd, GroundSdf G0, List<KeyValuePair<double, Vector3D>> cand, Func<Vector3D, double> H)
    {
        var rnd = new Random(4242); int fail = 0;
        Func<GroundSdf> make = () =>
        {
            var g = new GroundSdf(P, Bd); long seq = 1;
            for (int i = 0; i < 24; i++)
            {
                var d = cand[(i * 5) % 80].Value; double hh = H(d); var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); var e2 = Vector3D.Cross(d, e1);
                var m = MatrixD.Identity; m.Right = e1; m.Up = d; m.Backward = e2;
                if (i % 3 == 0) { m.Translation = d * (P.R + hh + 2.5); g.Add(new GroundSdf.Edit { Seq = seq++, Op = GroundSdf.Op.Fill, Kind = GroundSdf.Kind.Box, A = new Vector3D(-3, -0.2, -3), B = new Vector3D(3, 0.2, 3), M = m });           // an overhang slab
                                  g.Add(new GroundSdf.Edit { Seq = seq++, Op = GroundSdf.Op.Fill, Kind = GroundSdf.Kind.Capsule, A = d * (P.R + hh - 1), B = d * (P.R + hh + 2.4), R = 0.25 }); }   // on a thin post
                else if (i % 3 == 1) g.Add(new GroundSdf.Edit { Seq = seq++, Op = GroundSdf.Op.Cut, Kind = GroundSdf.Kind.Capsule, A = d * (P.R + hh - 2) - e1 * 8, B = d * (P.R + hh - 2) + e1 * 8, R = 1.5 });   // a tunnel
                else { m.Translation = d * (P.R + hh + 1.4); g.Add(new GroundSdf.Edit { Seq = seq++, Op = GroundSdf.Op.Fill, Kind = GroundSdf.Kind.Box, A = new Vector3D(-0.1, -1.6, -3), B = new Vector3D(0.1, 1.6, 3), M = m }); }   // a thin wall
            }
            return g;
        };
        Func<GroundSdf, GroundBricks> build = g =>
        {
            var bk = new GroundBricks(g); foreach (var bx in g.EditBoxes()) { var b2 = bx; b2.Inflate(1); bk.MarkDirty(b2); }   // the bricks the edits touch
            bk.Rebuild(); return bk;
        };
        var G = make(); var sw = Stopwatch.StartNew(); var K = build(G); double bakeMs = sw.Elapsed.TotalMilliseconds;
        Console.WriteLine("BRICKS " + K.Count + " bricks of " + GroundBricks.B + "^3 at " + K.Step + " m (" + K.Span.ToString("0.00") + " m a side), 16-bit 1/2048 m; jump flooding + apron " + K.Apron + ": " + (bakeMs / Math.Max(1, K.Builds + K.Empty)).ToString("0.0") + " ms a marked brick (CPU), " + K.Empty + " marked held no surface (not kept); samples exact " + K.ExactSamples + ", lower bound " + K.BoundSamples + ", capped by an exact feature " + K.FeatureCapped + "; the bake's time: empty test " + (K.TicksEmpty * 1000.0 / Stopwatch.Frequency).ToString("0") + " ms, samples of the function " + (K.TicksSample * 1000.0 / Stopwatch.Frequency).ToString("0") + " ms, seeds + jump flooding " + (K.TicksJfa * 1000.0 / Stopwatch.Frequency).ToString("0") + " ms, finish (bounds, feature caps) " + (K.TicksFinish * 1000.0 / Stopwatch.Frequency).ToString("0") + " ms");
        // GPU (the kernels' C# mirror against the CPU's flood, by the plugin's self-check rule: the same crossing within 1 mm at >= 99 %)
        {
            int bricks = 0, pts = 0, same = 0, worstBrick = 100; var rg = new Random(77);
            GroundBricks.GpuFloodFn = GroundBricks.MirrorFlood; GroundBricks.GpuNeedCheck = () => true;
            GroundBricks.GpuCheck = (gs, gh, cs, ch, o, N, st, ap) => { int n, s0; GroundBricks.Agree(gs, gh, cs, ch, o, N, st, ap, out n, out s0); lock (rg) { bricks++; pts += n; same += s0; if (n > 0) worstBrick = Math.Min(worstBrick, 100 * s0 / n); } };
            var Kg = new GroundBricks(G); for (int i = 0; i < 6; i++) { var d = cand[(i * 5) % 80].Value; double hh = H(d); var c = d * (P.R + hh); Kg.MarkDirty(new BoundingBoxD(c - new Vector3D(2), c + new Vector3D(2))); }
            Kg.Rebuild(); GroundBricks.GpuFloodFn = null; GroundBricks.GpuNeedCheck = null; GroundBricks.GpuCheck = null;
            bool ok = bricks > 0 && same >= 0.99 * pts; if (!ok) fail++;
            Console.WriteLine((ok ? "PASS" : "FAIL") + "  BRICKS GPU the compute kernels' mirror (float, the HLSL's order) against the CPU's flood: " + bricks + " bricks, the same distance to the nearest crossing (1 mm) at the inner points: " + same + " of " + pts + " points (" + (100.0 * same / Math.Max(1, pts)).ToString("0.00") + " %; worst brick " + worstBrick + " %); within 1 cm " + GroundBricks.AgreeCm + ", the largest difference " + (GroundBricks.AgreeWorst * 100).ToString("0.00") + " cm");
        }
        // ACCURACY
        {
            int n = 0, over = 0; double worstOver = 0, errB = 0, errH = 0; const double gs = 0.04;
            while (n < 120)
            {
                var d = cand[(rnd.Next(24) * 5) % 80].Value; double hh = H(d); var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); var e2 = Vector3D.Cross(d, e1);
                var p = d * (P.R + hh) + e1 * (rnd.NextDouble() * 16 - 8) + e2 * (rnd.NextDouble() * 6 - 3) + d * (rnd.NextDouble() * 5 - 2.5);
                double db = K.At(p); if (double.IsNaN(db) || Math.Abs(db) > 0.7 || Math.Abs(db) < 0.05) continue;
                // truth: the nearest sign change on a gs grid within 0.8 m (cell centres between opposite signs)
                double best = 1e9; int R = (int)(0.8 / gs); bool sp = G.At(p, 1) < 0;
                var sgn = new bool[2 * R + 1, 2 * R + 1, 2 * R + 1];
                for (int z = -R; z <= R; z++) for (int y = -R; y <= R; y++) for (int x = -R; x <= R; x++) sgn[x + R, y + R, z + R] = G.At(p + new Vector3D(x, y, z) * gs, 1) < 0;
                for (int z = -R; z < R; z++) for (int y = -R; y < R; y++) for (int x = -R; x < R; x++)
                {
                    bool s = sgn[x + R, y + R, z + R]; if (s == sgn[x + 1 + R, y + R, z + R] && s == sgn[x + R, y + 1 + R, z + R] && s == sgn[x + R, y + R, z + 1 + R]) continue;
                    double l = (new Vector3D(x + 0.5, y + 0.5, z + 0.5) * gs).Length(); if (l < best) best = l;
                }
                if (best > 0.8) continue; n++;
                double tol = gs * 0.87 + 0.005;   // the grid's own error (half a cell diagonal) + 5 mm
                if (Math.Abs(db) > best + tol) { over++; worstOver = Math.Max(worstOver, Math.Abs(db) - best); }
                errB += Math.Abs(Math.Abs(db) - best); errH += Math.Abs(Math.Abs(G.SafeDistanceOpen(p, 1)) - best);
                if ((db > 0) != sp && Math.Abs(db) > tol) over++;
            }
            bool ok = over == 0; if (!ok) fail++;
            Console.WriteLine((ok ? "PASS" : "FAIL") + "  BRICKS ACCURACY " + n + " points 5-70 cm from overhangs, tunnels, thin walls: over the true distance (beyond the 4 cm grid's error) " + over + " (worst " + worstOver.ToString("0.000") + " m); mean |error| bricks " + (errB / n).ToString("0.000") + " m, height bound " + (errH / n).ToString("0.000") + " m");
        }
        // TUNNEL with and without bricks
        {
            var ship = new[] { new GroundSdf.Prim { A = new Vector3D(0, 0, -3), B = new Vector3D(0, 0, 3), R = 1.2 }, new GroundSdf.Prim { A = new Vector3D(-3, 0, 0.5), B = new Vector3D(3, 0, 0.5), R = 0.4 }, new GroundSdf.Prim { A = new Vector3D(0, 1.2, 2), B = new Vector3D(0, 1.2, 2), R = 0.6 } };
            var bullet = new[] { new GroundSdf.Prim { R = 0.05 } }; var proj = new[] { new GroundSdf.Prim { R = 0.25 } };
            Func<GroundSdf.Prim[], Vector3D, double> exactCl = (body, cc0) => { double best = 1e9; foreach (var pr in body) { var ab = pr.B - pr.A; int nn = Math.Max(1, (int)Math.Ceiling(ab.Length() / 0.05)) + 1; for (int i = 0; i < nn; i++) { var q = cc0 + pr.A + ab * (i / (double)Math.Max(1, nn - 1)); best = Math.Min(best, -G.At(q, 1) - pr.R); } } return best; };
            foreach (bool useB in new[] { false, true })
            {
                G.Bricks = useB ? K : null; var rr = new Random(91); int shots = 0, hitsT = 0, tunnels = 0, inside = 0; long iters = 0; double worstPen = 0; long bs0 = GroundSdf.BrickSteps; var swT = Stopwatch.StartNew(); double sweepMs = 0;
                foreach (string what in new[] { "projectile", "bullet", "ship" })
                    foreach (double v in what == "ship" ? new[] { 50.0, 150, 300 } : new[] { 200.0, 600, 1000 })
                        for (int i = 0; i < 40; i++)
                        {
                            var body = what == "ship" ? ship : what == "bullet" ? bullet : proj; int site = (i % 24); var d = cand[(site * 5) % 80].Value; double hh = H(d);
                            var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); var e2 = Vector3D.Cross(d, e1); double L = v / 60;
                            var aim = d * (P.R + hh + (site % 3 == 0 ? 2.5 : site % 3 == 1 ? -2 : 1.4)) + e2 * (rr.NextDouble() * 2 - 1);
                            var dir = Vector3D.Normalize((site % 3 == 1 ? e1 : site % 3 == 0 ? Vector3D.Normalize(e1 + e2 * 0.3) - d * 0.2 : e1) + e2 * (rr.NextDouble() * 0.2 - 0.1));
                            var from = aim - dir * L * (0.3 + 0.5 * rr.NextDouble());
                            if (exactCl(body, from) <= 0) continue; shots++;
                            double tf = double.NaN; for (double u = 0; u <= L; u += 0.01) if (exactCl(body, from + dir * u) <= 0) { tf = u; break; }
                            int it; double toi; var s1 = Stopwatch.StartNew(); double f = G.SweepBody(body, from, dir * L, 1, out it, out toi); sweepMs += s1.Elapsed.TotalMilliseconds; iters += it;
                            double end = f * L, pen = exactCl(body, from + dir * end); if (pen < 0) { inside++; worstPen = Math.Max(worstPen, -pen); }
                            if (double.IsNaN(tf)) continue; hitsT++;
                            if (f >= 1 || end > tf + 0.02) { tunnels++; GroundSdf.Tunnel(what + " " + v + " m/s site " + site + (useB ? " bricks" : " bound") + ": f " + f.ToString("0.0000") + " (" + end.ToString("0.000") + " m) vs truth " + tf.ToString("0.000") + " m of " + L.ToString("0.00") + ", iterations " + it + ", clearance at its end " + pen.ToString("0.000") + ", start clearance " + exactCl(body, from).ToString("0.000")); }
                            else if (pen < 0) GroundSdf.Tunnel("INSIDE " + what + " " + v + " m/s site " + site + ": f " + f.ToString("0.0000") + " truth " + tf.ToString("0.000") + " iterations " + it + " clearance " + pen.ToString("0.000"));
                        }
                bool ok = tunnels == 0 && inside == 0; if (!ok) fail++;
                Console.WriteLine((ok ? "PASS" : "FAIL") + "  BRICKS TUNNEL " + (useB ? "WITH bricks   " : "without bricks") + ": " + shots + " sweeps (" + hitsT + " hit) through overhangs / tunnels / thin walls: tunnels " + tunnels + ", left inside " + inside + " (deepest " + worstPen.ToString("0.0000") + " m); iterations a sweep " + (iters / (double)Math.Max(1, shots)).ToString("0.0") + "; " + (sweepMs * 1000 / Math.Max(1, shots)).ToString("0") + " us a sweep; brick steps " + (GroundSdf.BrickSteps - bs0) + (ok ? "" : "; last: " + GroundSdf.TunnelNote));
            }
            G.Bricks = null;
        }
        // SWAP (double buffer)
        {
            var d = cand[0].Value; double hh = H(d); var c = d * (P.R + hh); var Gs = new GroundSdf(P, Bd); var Ks = new GroundBricks(Gs);
            var box = new BoundingBoxD(c - new Vector3D(3), c + new Vector3D(3)); Ks.MarkDirty(box); Ks.Rebuild(); var hashes = new HashSet<ulong>(); hashes.Add(Hash(Ks.Raw(c)));
            Gs.Add(new GroundSdf.Edit { Seq = 1, Op = GroundSdf.Op.Cut, Kind = GroundSdf.Kind.Sphere, A = c, R = 1.5 }); Ks.MarkDirty(box); Ks.Rebuild(); hashes.Add(Hash(Ks.Raw(c)));
            // the worker toggles between the two states (a revert of the cut gives the first back); the reader checks every brick it sees
            var Gs2 = new GroundSdf(P, Bd); var Ks2 = new GroundBricks(Gs2); var built = new System.Collections.Concurrent.ConcurrentDictionary<ulong, bool>();
            Ks2.BeforeSwap = arr => built[Hash(arr)] = true; Ks2.MarkDirty(box); Ks2.Rebuild();
            bool stop = false; int swaps = 0; long reads = 0, torn = 0;
            var worker = new System.Threading.Thread(() => { long seq = 1; while (!stop) { Gs2.Add(new GroundSdf.Edit { Seq = seq, Op = (seq & 1) == 1 ? GroundSdf.Op.Cut : GroundSdf.Op.Revert, Kind = GroundSdf.Kind.Sphere, A = c, R = 1.5 }); seq++; Ks2.MarkDirty(box); Ks2.Rebuild(); swaps++; } });
            worker.Start(); var swr = Stopwatch.StartNew();
            while ((swaps < 6 && swr.ElapsedMilliseconds < 30000) || swr.ElapsedMilliseconds < 3000) { var r = Ks2.Raw(c); ulong h0 = Hash(r); reads++; if (r != null && !built.ContainsKey(h0)) torn++; double v = Ks2.At(c); }
            stop = true; worker.Join();
            bool ok = torn == 0 && swaps > 2; if (!ok) fail++;
            Console.WriteLine((ok ? "PASS" : "FAIL") + "  BRICKS SWAP a worker rebuilt " + swaps + " times (an edit toggled, " + Ks2.Count + " bricks) while a reader read " + reads + " times: bricks that were not a whole array its worker finished (hash seen before the swap) " + torn);
        }
        // SAME (determinism)
        {
            var K2 = build(make()); int diffB = 0, diffR = 0, n = 0;
            for (int i = 0; i < 24; i++) { var d = cand[(i * 5) % 80].Value; double hh = H(d); var c = d * (P.R + hh); var a = K.Raw(c); var b = K2.Raw(c); if (a == null || b == null || Hash(a) != Hash(b)) diffB++; }
            for (int i = 0; i < 20000; i++)
            {
                var d = cand[(rnd.Next(24) * 5) % 80].Value; double hh = H(d); var p = d * (P.R + hh) + new Vector3D(rnd.NextDouble() * 16 - 8, rnd.NextDouble() * 16 - 8, rnd.NextDouble() * 16 - 8);
                double a = K.At(p), b = K2.At(p); if (double.IsNaN(a) && double.IsNaN(b)) continue; n++; if (BitConverter.DoubleToInt64Bits(a) != BitConverter.DoubleToInt64Bits(b)) diffR++;
            }
            bool ok = diffB == 0 && diffR == 0; if (!ok) fail++;
            Console.WriteLine((ok ? "PASS" : "FAIL") + "  BRICKS SAME two separate builds: bricks with different bytes " + diffB + " of 24 sites; reads with different bits " + diffR + " of " + n);
        }
        // BVH from the last leaf vs from the root
        {
            int bad = 0, q = 0; long v0 = K.Visits; long h0 = K.HintHits, rw0 = K.RootWalks;
            long visHint = 0, visRoot = 0;
            for (int path = 0; path < 24; path++)
            {
                var d = cand[(path * 5) % 80].Value; double hh = H(d); var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); object hint = null;
                for (int s = 0; s < 120; s++)
                {
                    var p = d * (P.R + hh + 1) + e1 * (-9 + s * 0.15); var qb = new BoundingBoxD(p - new Vector3D(1.5), p + new Vector3D(1.5));
                    long a0 = K.Visits; var r1 = K.Near(qb, ref hint); visHint += K.Visits - a0;
                    a0 = K.Visits; var r2 = K.NearFromRoot(qb); visRoot += K.Visits - a0; q++;
                    r1.Sort(); r2.Sort(); if (r1.Count != r2.Count) bad++; else for (int i = 0; i < r1.Count; i++) if (r1[i] != r2[i]) { bad++; break; }
                }
            }
            bool ok = bad == 0; if (!ok) fail++;
            Console.WriteLine((ok ? "PASS" : "FAIL") + "  BRICKS BVH " + q + " queries along 24 body paths: different from the root's answer " + bad + "; nodes visited from the last leaf " + (visHint / (double)q).ToString("0.0") + " vs from the root " + (visRoot / (double)q).ToString("0.0") + " a query; answered from the kept fat box " + (K.HintHits - h0) + ", tree walks " + (K.RootWalks - rw0) + "; refits " + K.Refits + " (inserts " + K.Inserts + ")");
        }
        // REFIT after an edit: only the dirty bricks rebuild; the tree keeps its shape
        {
            var d = cand[cand.Count / 2].Value; double hh = H(d); var c = d * (P.R + hh); long b0 = K.Builds, r0 = K.Refits; int before = K.Count;   // open ground, no edit near
            G.Add(new GroundSdf.Edit { Seq = 999, Op = GroundSdf.Op.Cut, Kind = GroundSdf.Kind.Sphere, A = c, R = 1.0 }); int marked = K.MarkDirty(new BoundingBoxD(c - new Vector3D(1.5), c + new Vector3D(1.5)));
            var sw2 = Stopwatch.StartNew(); K.Rebuild(); double ms = sw2.Elapsed.TotalMilliseconds;
            double inHole = K.At(c); bool ok = inHole > 1 - 2 * 0.2166 && inHole <= 1.01;   // at a cell centre: the corners say up to a half diagonal less (the bowl is concave there), and the safe read takes a half diagonal more if (!ok) fail++;
            Console.WriteLine((ok ? "PASS" : "FAIL") + "  BRICKS EDIT a 1 m cut: " + marked + " bricks marked, " + (K.Builds - b0) + " rebuilt in " + ms.ToString("0") + " ms (of " + before + "), " + (K.Refits - r0) + " node refits; distance at the hole's centre " + inHole.ToString("0.000") + " m (1.000 true; a lower bound must be at most 1.000 and is allowed 2 x 0.217 m short at a cell centre)");
        }
        // GUARD (the plugin's own decisions, GuardCore): bodies flown for 2 s at 60 Hz with a stand-in for the game's physics that only looks at
        // the end of each step (it pushes a body out along the normal when it ends inside the ground, else nothing: what a step without TOI
        // does). WITHOUT the guard vs WITH it (before: sleep, fast test, kept contacts, coherence, sub-steps, sweep; after: tunnel event and the
        // put-back). Result: bodies that ended THROUGH a thin wall or BURIED (centre deeper than its radius), tunnel events, sweeps saved.
        {
            G.Bricks = K; var proj = new[] { new GroundSdf.Prim { R = 0.25 } };
            var ship = new[] { new GroundSdf.Prim { A = new Vector3D(0, 0, -3), B = new Vector3D(0, 0, 3), R = 1.2 } };
            foreach (bool guard in new[] { false, true })
            {
                var core = new GuardCore(); long sc0 = GroundSdf.SafeCalls; var rr = new Random(5150); int bodies = 0, through = 0, buried = 0; long steps = 0; var swG = new Stopwatch(); long tun0 = core.Tunnels;
                foreach (string what in new[] { "projectile", "ship" })
                    foreach (double v0 in new[] { 100.0, 400, 1000 })
                        for (int i = 0; i < 24; i++)
                        {
                            var body = what == "ship" ? ship : proj; double rad = body[0].R; int site = i; var d = cand[(site * 5) % 80].Value; double hh = H(d);
                            var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); var e2 = Vector3D.Cross(d, e1);
                            bool wallSite = site % 3 == 2; var wc = d * (P.R + hh + 1.4);
                            Vector3D dir = wallSite ? Vector3D.Normalize(e1 + e2 * (rr.NextDouble() * 0.2 - 0.1)) : Vector3D.Normalize(-d * (0.3 + 0.6 * rr.NextDouble()) + e1 * (rr.NextDouble() * 2 - 1));
                            var c = (wallSite ? wc : d * (P.R + hh + 1)) - dir * (v0 * GuardCore.Dt * (2 + 3 * rr.NextDouble()));
                            if (G.Clearance(body, c, 1, true) <= 0) continue; bodies++;
                            var v = dir * v0; var st = new GuardCore.State { RMin = rad }; var gacc = -Vector3D.Normalize(c) * 9.81; bool wentThrough = false;
                            for (int s = 0; s < 120; s++)
                            {
                                steps++;
                                if (guard) { swG.Start(); core.Before(G, K, st, body, c, v, 0, gacc); swG.Stop(); }
                                v += gacc * GuardCore.Dt; var c1 = c + v * GuardCore.Dt;
                                double cl = G.Clearance(body, c1, 1, true);
                                if (cl < 0) { var n = G.Normal(c1, 1, 0.05); c1 += n * -cl; double vn = Vector3D.Dot(v, n); if (vn < 0) v -= n * vn; }   // the step-end-only physics
                                if (guard) { Vector3D shift, nv; string note; swG.Start(); if (core.After(G, st, body, c1, v, q => new[] { 0.8, 0.2 }, out shift, out nv, out note)) { c1 += shift; v = nv; } swG.Stop(); }
                                double atx; if (GuardCore.CentreThrough(G, c, c1, out atx)) wentThrough = true;   // the truth, the same for both runs: the centre crossed rock
                                c = c1;
                            }
                            if (wentThrough) through++;
                            if (-G.At(c, 1) < -rad) buried++;
                        }
                bool ok = !guard || (through == 0 && buried == 0); if (!ok) fail++;
                Console.WriteLine((guard ? (ok ? "PASS" : "FAIL") : "    ") + "  GUARD " + (guard ? "WITH the guard   " : "WITHOUT the guard") + ": " + bodies + " bodies x 2 s at 60 Hz (projectiles r 0.25 m and ships, 100 / 400 / 1000 m/s, slopes, overhangs, tunnels, thin walls): bodies whose centre went through rock " + through + ", buried " + buried
                    + (guard ? "; tunnel events " + (core.Tunnels - tun0) + " (put back " + core.Repaired + "); checks " + core.Checked + ", fast " + core.Fast + ", swept " + core.Swept + " (" + core.Substeps + " sub-steps), skipped by coherence " + core.SkippedCoherent + ", kept-contact tests " + core.KeptTests + ", predicted hits " + core.PredictedHits + ", iterations a query " + (core.SumIters / Math.Max(1, core.IterN)).ToString("0.0") + ", deepest after a step " + core.MaxPen.ToString("0.000") + " m (the stand-in physics' own push-out); " + (swG.Elapsed.TotalMilliseconds * 1000 / steps).ToString("0") + " us a body-step (before " + (core.BeforeTicks * 1e6 / Stopwatch.Frequency / steps).ToString("0") + ", after " + (core.AfterTicks * 1e6 / Stopwatch.Frequency / steps).ToString("0") + "; after-checks skipped " + core.AfterSkipped + ", sweeps skipped by the pyramid " + core.SkippedPyramid + ", safe-distance calls " + (GroundSdf.SafeCalls - sc0) + "); per FAST body-step " + ((core.BeforeTicks + core.AfterTicks) * 1e6 / Stopwatch.Frequency / Math.Max(1, core.Fast)).ToString("0") + " us" : ""));
            }
            // SLEEP: a body at rest on the ground stops being checked after 1 s; one push wakes it
            {
                var core = new GuardCore(); var st = new GuardCore.State { RMin = 0.25 }; var d = cand[cand.Count / 2].Value; var c = d * (P.R + H(d) + 0.3); int awake = 0;
                for (int s = 0; s < 120; s++) { long sw0 = core.Swept + core.SkippedCoherent; core.Before(G, K, st, proj, c, Vector3D.Zero, 0, -d * 9.81); if (!st.Asleep) awake++; }
                bool slept = st.Asleep; core.Before(G, K, st, proj, c, d * -30, 0, -d * 9.81); bool woke = !st.Asleep;
                bool ok = slept && woke && awake <= GuardCore.SleepSteps; if (!ok) fail++;
                Console.WriteLine((ok ? "PASS" : "FAIL") + "  GUARD SLEEP a body at rest: asleep after " + awake + " steps (" + GuardCore.SleepSteps + " set), woken by a 30 m/s push: " + woke);
            }
            G.Bricks = null;
        }
        return fail;
    }
    static ulong Hash(short[] a) { if (a == null) return 0; ulong h = 1469598103934665603UL; foreach (var s in a) { h ^= (ushort)s; h *= 1099511628211UL; } return h; }
}
