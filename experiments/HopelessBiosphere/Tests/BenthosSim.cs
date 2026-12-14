// BenthosSim (v0.27.2, 2026-11-02): the tick simulator for the bottom animals, off the game (owner 2026-11-02: "i think you need to build
// another tool to be able to measure this yourself outside the game"). Method: D:\Claude\Tools\TickSim (se-tick-simulator skill).
// - The code under test is the REAL Game/Benthos.cs (Tick, Place, the same PlanAt and SeabedSwap.Kind) behind IBenthosHost. Nothing copied.
// - Ground: Keen's own EarthLike shape (KeenShape.cs: his heightmaps + material_detail_4, the game's MyPlanetShapeProvider code), at
//   ~/planets/EarthLike. The closest ground point is taken along the radius (the game's GetClosestSurfacePointGlobal searches; MODEL).
// - Water: Hopeless Water's EarthLike sea level 61039.7 m (SwapDepthCheck); the whole planet below it counts as sea (no ocean mask: MODEL).
// - Food web: the plugin's own EcoWeb templates at their published biomass (a new cell, as the game makes one).
// - Entity creation cannot run off the game: MODEL, a busy wait of SPAWN_MS per object (default sweep 0.05 / 0.3 / 1.0 ms) so the code's
//   own 2 ms budget sees it. The game measures the real value (probe time.benthos_spawn, v0.27.2) to calibrate this model.
// - A diver: 10 s still at 2 m over the bottom (the fill), then 50 s swimming 1 m/s; Tick at 60 Hz, game-thread time per tick timed.
// - Checks on what the code placed: every object under water, on the ground (within 5 cm), on its own ground kind (rock/soft),
//   animals per kind against the food web's expectation inside the show radius.
// usage: mono BenthosSim.exe <eco_templates.csv> <benthos.csv> <out dir> [template ...]        env SPAWN_MS=0.3 SECONDS=60
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Reflection;
using HopelessBiosphere; using HopelessBiosphere.Core; using VRageMath;

sealed class SimHost : IBenthosHost
{
    public Func<Vector3D, double> R0; public Vector3D C = Vector3D.Zero; public double Rad = 60000; public object View; public Vector3D Cam;
    public EcoCell CellV; public EcoWeb WebV; public double SpawnMs; public long Queries, Spawned, Closed; public double QueryMs;
    public bool Camera(out Vector3D pos) { pos = Cam; return true; }
    public bool Planet(Vector3D pos, out long id, out Vector3D centre, out double radius, out WaterView view, out string why)
    { id = 1; centre = C; radius = Rad; view = (WaterView)View; why = null; return true; }
    public Vector3D Closest(Vector3D g) { Queries++; var d = Vector3D.Normalize(g - C); return C + d * R0(d); }
    public EcoCell Cell => CellV; public string WhyNone => "sim"; public EcoWeb Web => WebV; public int MaxVisible => 600; public bool Eco => true;
    public bool ModelExists(string p) => true;
    public object Spawn(string p, MatrixD m) { var sw = Stopwatch.StartNew(); while (sw.Elapsed.TotalMilliseconds < SpawnMs) { } Spawned++; return m; }   // MODEL: entity creation
    public bool Alive(object h) => true; public void Close(object h) { Closed++; }
}

static class BenthosSim
{
    const BindingFlags F = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static int Main(string[] a)
    {
        string dir = Environment.GetEnvironmentVariable("TICKSIM_PLANET") ?? "/home/claude/planets/EarthLike", outDir = a[2]; Directory.CreateDirectory(outDir);
        double seconds = double.Parse(Environment.GetEnvironmentVariable("SECONDS") ?? "60");
        Benthos.OldBudget = Environment.GetEnvironmentVariable("OLD_BUDGET") == "1"; Benthos.NoAccept = Environment.GetEnvironmentVariable("NO_ACCEPT") == "1";   // BEFORE run: the v0.27.1 budget (test switch)
        var spawnList = (Environment.GetEnvironmentVariable("SPAWN_MS") ?? "0.05,0.3,1.0").Split(',').Select(double.Parse).ToArray();
        var asm = typeof(Plugin).Assembly; int fail = 0;
        asm.GetType("HopelessBiosphere.Plugin").GetField("Plan", F).SetValue(null, new SeabedPlan((SeabedSettings)asm.GetType("HopelessBiosphere.Plugin").GetField("Settings", F).GetValue(null)));
        var web = EcoWeb.Load(new StreamReader(a[0])); var csv = File.ReadAllText(a[1]);
        // the planet: Keen's EarthLike (same numbers as Water's IceSim)
        var shape = KeenShape.Make(dir, 2048, 60000f, -0.01f, 0.12f, Path.Combine(dir, "detail4.u8"), 1024, 384f, 5f, 30f, 80f, 0f);
        var surf = KeenShape.Surface(shape, true);
        var tv = asm.GetType("HopelessBiosphere.WaterView"); var v = Activator.CreateInstance(tv, true);
        Func<Vector3D, bool> ocean = d => true; Func<Vector3D, int> lake = d => -1;
        tv.GetField("Ocean").SetValue(v, ocean); tv.GetField("LakeAt").SetValue(v, lake); tv.GetField("Sea").SetValue(v, 61039.7);
        tv.GetField("SeaKind").SetValue(v, WaterKind.SaltSea); tv.GetField("ShapeRadius").SetValue(v, 60000f); tv.GetField("LakeLevel").SetValue(v, new double[0]); tv.GetField("Name").SetValue(v, "EarthLike (sim)");
        var host = new SimHost { R0 = surf, View = v, WebV = web };
        Benthos.Host = host; Benthos.FolderOverride = "/sim"; Benthos.Data = n => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(csv));
        // places: under water 6-25 m deep, ground kind fitting the template (found with the plugin's own PlanAt)
        var rnd = new Random(7); var templates = a.Length > 3 ? a.Skip(3).ToArray() : new[] { "kelp", "seagrass", "reef", "open_cold", "polar", "polar_s" };
        var report = new List<string>(); var rows = new List<string> { "template,spawn_ms,seconds,ms,objects,animals,spawned" };
        foreach (var tk in templates)
        {
            // v0.34.0: a water-temperature MODEL so the plugin's own swap can make coral ground (it needs Hopeless Water's climate in game):
            // reef runs get 26 C everywhere (MODEL; corals need 20-30 C, Core/SeabedPlan.CoralMinC/MaxC), other runs no climate (as before)
            tv.GetField("Climate").SetValue(v, tk == "reef" ? (ClimateFn)((Vector3D cd, double cs, out double mean, out double day) => { mean = 26; day = 1; return true; }) : null);
            var t = web.Templates[tk]; bool wantRock = tk == "kelp" || tk == "reef" || tk == "polar_s" || Environment.GetEnvironmentVariable("ROCK") == "1";   // ROCK=1: test the rock kinds of any food web   // v0.30.0: polar_s animals are on rock (Anvers hard-bottom counts)
            Vector3D start = Vector3D.Zero, sdir = Vector3D.Zero; int tries = 0;
            for (; tries < 200000; tries++)
            {
                var d = Vector3D.Normalize(new Vector3D(rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1));
                Vector3D s; double g, lv; float cs; var k = Commands.PlanAt(host.Closest, host.C, host.Rad, (WaterView)v, d, out s, out g, out cs, out lv);
                if (double.IsNaN(lv) || lv - g < 6 || lv - g > 25) continue;
                bool rock = k == SeabedKind.Kelp || k == SeabedKind.SubtidalRock || k == SeabedKind.CoralReef || k == SeabedKind.Shingle;
                if (rock != wantRock) continue;
                if (tk == "reef" && k != SeabedKind.CoralReef && tries < 150000) continue;   // v0.34.0: the reef on coral ground (warm water) where there is any
                start = s; sdir = d; break;
            }
            if (sdir == Vector3D.Zero) { Console.WriteLine("SKIP " + tk + ": no fitting place found"); continue; }
            var heading = Vector3D.Normalize(Vector3D.Cross(sdir, Vector3D.CalculatePerpendicularVector(sdir)));
            foreach (var spawnMs in spawnList)
            {
                Benthos.Reset(); host.SpawnMs = spawnMs; host.Queries = 0; host.Spawned = 0; host.Closed = 0;
                host.CellV = web.NewCell(t, r => 1f, t.TDesign, 30);
                // warm-up outside the timing: shape caches, JIT (the simulator's own costs stay out)
                host.Cam = start + sdir * 2; for (int i = 0; i < 40; i++) Benthos.Tick(1.0 / 60); Benthos.Reset(); host.Spawned = 0; host.Queries = 0; host.Closed = 0;
                var ms = new List<double>(); long removedStill = 0; int n = (int)(seconds * 60); double fillAt = -1; int prevObjs = 0, still = 0; var pos = sdir;
                for (int i = 0; i < n; i++)
                {
                    double sec = i / 60.0;
                    if (sec >= 10) { pos = Vector3D.Normalize(pos + heading * (1.0 / 60) / host.Rad); heading = Vector3D.Normalize(heading - pos * Vector3D.Dot(heading, pos)); }
                    var gp = host.C + pos * surf(pos); host.Cam = gp + pos * 2;
                    var sw = Stopwatch.StartNew(); Benthos.Tick(1.0 / 60); sw.Stop(); ms.Add(sw.Elapsed.TotalMilliseconds);
                    if (i == 600) removedStill = host.Closed;
                    int objs = Benthos.Shown; if (sec < 10) { if (objs == prevObjs) still++; else still = 0; if (still >= 60 && fillAt < 0 && objs > 0) fillAt = sec - 1; prevObjs = objs; }
                    if (i % 6 == 0) rows.Add(string.Join(",", tk, spawnMs, sec.ToString("0.000"), ms[i].ToString("0.000"), objs, Benthos.Animals, host.Spawned));
                }
                var s = ms.OrderBy(x => x).ToArray(); Func<double, double> q = p => s[Math.Min(s.Length - 1, (int)(p * s.Length))];
                string line = string.Format("{0} spawn MODEL {1} ms: tick mean {2:0.000} ms, 99% {3:0.00}, 99.9% {4:0.00}, worst {5:0.00} ms; ticks over 2 ms: {6}, over 16.7 ms: {7}; filled (no change for 1 s) at {8}; objects {9}, animals {10}; spawned {11}, removed {12} ({15} of them while the diver was still); ground queries {13} ({14:0.0} a spawn)",
                    tk, spawnMs, ms.Average(), q(0.99), q(0.999), s.Last(), ms.Count(x => x > 2), ms.Count(x => x > 16.7), fillAt < 0 ? "not within 10 s" : fillAt.ToString("0.0") + " s", Benthos.Shown, Benthos.Animals, host.Spawned, host.Closed, host.Queries, host.Spawned > 0 ? host.Queries / (double)host.Spawned : 0, removedStill);
                Console.WriteLine(line); report.Add(line);
                if (spawnMs == spawnList[0]) fail += Checks(tk, host, surf, (WaterView)v, report, outDir);
            }
        }
        File.WriteAllLines(Path.Combine(outDir, "sim.txt"), report); File.WriteAllLines(Path.Combine(outDir, "sim.csv"), rows);
        Console.WriteLine(fail == 0 ? "BENTHOS SIM PASS" : fail + " CHECKS FAILED"); return fail;
    }

    // what the code placed, checked against the ground and the food web; positions written for the map (benthos_simmap.py)
    static int Checks(string tk, SimHost host, Func<Vector3D, double> surf, WaterView v, List<string> report, string outDir)
    {
        int fail = 0; var objs = Benthos.Shown3(); var kinds = Benthos.Kinds; Action<bool, string> Check = (ok, m) => { string l = (ok ? "PASS " : "FAIL ") + tk + ": " + m; Console.WriteLine(l); report.Add(l); if (!ok) fail++; };
        double worstGap = 0, maxAbove = 0; int dry = 0, wrong = 0, steps = 0;
        using (var w = new StreamWriter(Path.Combine(outDir, "objects_" + tk + ".csv")))
        {
            w.WriteLine("kind,model,animals,x,y,z,ground_gap_m,depth_m,ground_kind,ground_cos,gap_radial_m");   // x, y: metres east and north of the diver on the local ground plane, z: up
            var upv = Vector3D.Normalize(host.Cam - host.C); var ex = Vector3D.Normalize(Vector3D.Cross(new Vector3D(0, 0, 1), upv)); var ny = Vector3D.Cross(upv, ex);
            foreach (var o in objs)
            {
                var d = Vector3D.Normalize(o.Item3 - host.C); double gr = surf(d), r = (o.Item3 - host.C).Length(), gapR = r - gr;
                // v0.33.0: the gap measured square to the ground (along its normal from 4 surface points 0.4 m around), not along the radius:
                // on an 84 deg wall the code's 1 cm sink along the normal is ~10 cm along the radius (found: polar_s FAIL 9.6 cm on one object)
                var e1 = Vector3D.CalculatePerpendicularVector(d); var e2 = Vector3D.Cross(d, e1); var gp = host.C + d * gr;
                Func<Vector3D, double, Vector3D> sp = (sd, m) => { var q = Vector3D.Normalize(gp + sd * m - host.C); return host.C + q * surf(q); };
                var gn = Vector3D.Cross(sp(e1, 0.4) - sp(e1, -0.4), sp(e2, 0.4) - sp(e2, -0.4)); gn = gn.Length() > 1e-9 ? Vector3D.Normalize(gn) : d; if (Vector3D.Dot(gn, d) < 0) gn = -gn;
                double gap = gapR * Vector3D.Dot(gn, d);
                // the MODEL ground (KeenShape, heightmap faces) has steps: found 8.7 cm height change over 1 cm at the polar_s worst spot. Where
                // the model ground jumps more than 3 cm within 1 cm, the radial gap is meaningless: measured to the nearest ground point instead.
                double step = 0; foreach (var ax in new[] { e1, -e1, e2, -e2 }) step = Math.Max(step, Math.Abs(surf(Vector3D.Normalize(gp + ax * 0.01 - host.C)) - gr));
                if (step > 0.03)   // a step: the gap is the distance to the NEAREST model ground point (21 x 21 points 1 cm apart), as the game's search
                {
                    steps++; double best = double.MaxValue;
                    for (int a = -10; a <= 10; a++) for (int b = -10; b <= 10; b++)
                    { var q = Vector3D.Normalize(gp + e1 * (a * 0.01) + e2 * (b * 0.01) - host.C); best = Math.Min(best, (host.C + q * surf(q) - o.Item3).Length()); }
                    gap = Math.Sign(gapR) * best;
                }
                Vector3D s; double g, lv; float cs; var k = Commands.PlanAt(host.Closest, host.C, host.Rad, v, d, out s, out g, out cs, out lv);
                bool rock = k == SeabedKind.Kelp || k == SeabedKind.CoralReef || k == SeabedKind.SubtidalRock || k == SeabedKind.LakeRock || k == SeabedKind.Shingle || k == SeabedKind.IceShore;
                var kd = kinds[o.Item1]; if ((kd.Where == "rock" && !rock) || (kd.Where == "soft" && rock)) wrong++;
                if (double.IsNaN(lv) || r > lv) dry++; worstGap = Math.Max(worstGap, Math.Abs(gap)); maxAbove = Math.Max(maxAbove, gap);
                w.WriteLine(string.Join(",", o.Item1, kd.Model, o.Item2, Vector3D.Dot(o.Item3 - host.Cam, ex).ToString("0.00"), Vector3D.Dot(o.Item3 - host.Cam, ny).ToString("0.00"), Vector3D.Dot(o.Item3 - host.Cam, upv).ToString("0.00"), gap.ToString("0.000"), (lv - r).ToString("0.0"), k, Vector3D.Dot(gn, d).ToString("0.000"), gapR.ToString("0.000")));
            }
        }
        if (objs.Count > 0)   // v0.33.0 probe: at the object with the worst gap, is the model ground continuous? radial ground heights 1-20 cm around it
        {
            var wo = objs.OrderByDescending(o => { var dd = Vector3D.Normalize(o.Item3 - host.C); return Math.Abs((o.Item3 - host.C).Length() - surf(dd)); }).First();
            var dw = Vector3D.Normalize(wo.Item3 - host.C); var f1 = Vector3D.CalculatePerpendicularVector(dw); var f2 = Vector3D.Cross(dw, f1); double h0 = surf(dw);
            var sb = new System.Text.StringBuilder("   worst-gap spot: ground height change (cm) at 1, 5, 20 cm along 2 axes:");
            foreach (var ax in new[] { f1, f2 }) foreach (var m in new[] { 0.01, 0.05, 0.2 }) sb.Append(" " + ((surf(Vector3D.Normalize(host.C + dw * h0 + ax * m - host.C)) - h0) * 100).ToString("0.0"));
            Console.WriteLine(sb.ToString());
        }
        Check(objs.Count > 0, objs.Count + " objects placed by the real code");
        // scene for tools/render_benthos_scene.py: the ground around the diver (Keen's shape, 0.5 m grid, 50 x 50 m) with the plugin's ground
        // kind, and every object's world matrix as the real code set it, all in the diver's local frame (east, north, up)
        {
            var upv = Vector3D.Normalize(host.Cam - host.C); var ex = Vector3D.Normalize(Vector3D.Cross(new Vector3D(0, 0, 1), upv)); var ny = Vector3D.Cross(upv, ex);
            Func<Vector3D, string> L = q => Vector3D.Dot(q - host.Cam, ex).ToString("0.000") + "," + Vector3D.Dot(q - host.Cam, ny).ToString("0.000") + "," + Vector3D.Dot(q - host.Cam, upv).ToString("0.000");
            Func<Vector3D, string> D = q => Vector3D.Dot(q, ex).ToString("0.0000") + "," + Vector3D.Dot(q, ny).ToString("0.0000") + "," + Vector3D.Dot(q, upv).ToString("0.0000");
            using (var w = new StreamWriter(Path.Combine(outDir, "scene_" + tk + "_ground.csv")))
            {
                w.WriteLine("i,j,x,y,z,kind,depth_m"); int N = Environment.GetEnvironmentVariable("SCENE_M") == null ? 100 : (int)(double.Parse(Environment.GetEnvironmentVariable("SCENE_M")) / 0.5); double step = 0.5;   // SCENE_M=80: an 80 m square (room for whole reef patches)
                for (int j = 0; j <= N; j++) for (int i = 0; i <= N; i++)
                {
                    var q = host.Cam + ex * ((i - N / 2) * step) + ny * ((j - N / 2) * step); var d = Vector3D.Normalize(q - host.C);
                    Vector3D s; double g, lv; float cs; var k = Commands.PlanAt(host.Closest, host.C, host.Rad, v, d, out s, out g, out cs, out lv);
                    w.WriteLine(i + "," + j + "," + L(s) + "," + (int)k + "," + (double.IsNaN(lv) ? "nan" : (lv - g).ToString("0.00")));
                }
            }
            using (var w = new StreamWriter(Path.Combine(outDir, "scene_" + tk + "_objects.csv")))
            {
                w.WriteLine("model,n,px,py,pz,fx,fy,fz,ux,uy,uz");
                foreach (var o in Benthos.ShownHandles()) { var m = (MatrixD)o.Item3; w.WriteLine(kinds[o.Item1].Model + "," + o.Item2 + "," + L(m.Translation) + "," + D(m.Forward) + "," + D(m.Up)); }
            }
            using (var w = new StreamWriter(Path.Combine(outDir, "scene_" + tk + "_info.txt"))) w.WriteLine("sea_level_above_diver_m," + ((v.Sea - (host.Cam - host.C).Length())).ToString("0.00"));
        }
        Check(dry == 0, "every object under water (" + dry + " above the water)");
        Console.WriteLine("   " + steps + " of " + objs.Count + " objects on a step of the MODEL ground (> 3 cm in 1 cm): gap measured to the nearest ground point there");
        Check(worstGap < 0.05, "every object on the ground: worst gap " + (worstGap * 100).ToString("0.0") + " cm (the code sinks 1 cm; slope normal from 4 points 0.4 m around)");
        Check(wrong <= Math.Max(1, objs.Count / 100), "every object on its own ground kind (rock/soft): " + wrong + " of " + objs.Count + " differ when the kind is read again at the object (boundary: the slope from 4 points 6 m apart; allowed 1 %)");
        foreach (var g in objs.GroupBy(o => o.Item1))
        {
            var kd = kinds[g.Key]; report.Add("   " + tk + " " + kd.Species + ": " + g.Count() + " objects, " + g.Sum(o => o.Item2) + " animals");
        }
        return fail;
    }
}
