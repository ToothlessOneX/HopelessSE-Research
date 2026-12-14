// Prof.cs (2026-11-10): STEPS IN THE GROUND -- the generator must be continuous (a vertical step is a wall the collision bound and Hydro both
// trip on). usage: AsteroidLab.exe x --prof <seed> [lines]: random 20 m lines on land, 1 cm samples; every 1 cm change over 0.2 m is a step;
// prints the count and traces the worst one (CosmosPlanet.Trace: what each river segment does there).
using System; using VRageMath;
static class Prof { public static int Run(int seed, int lines) {
  if (Environment.GetEnvironmentVariable("PROF_TILES") != "1") Environment.SetEnvironmentVariable("COSMOS_NOFINE", "1"); else Environment.SetEnvironmentVariable("COSMOS_FINE_TEST", "1"); /* PROF_TILES=1: the game's path (the fine tiles; COSMOS_TILECACHE) */ var P = CosmosPlanet.Make(120, seed); var rnd = new Random(seed * 31 + 5); double w; int k;
  int steps = 0, n = 0; double worst = 0; Vector3D wa = Vector3D.Zero, wb = Vector3D.Zero; var near = new int[3];
  for (int i = 0; i < lines; i++) {
    var d = new Vector3D(rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1); d.Normalize(); double h0 = P.Surface(d, 1, out w, out k); if (h0 < 1) { i--; continue; }
    var f1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); double prev = double.NaN; Vector3D pd = d; n++;
    for (double x = -10; x <= 10; x += 0.01) { var q = Vector3D.Normalize(d + f1 * x / P.R); double h = P.Surface(q, 1, out w, out k); if (!double.IsNaN(prev) && Math.Abs(h - prev) > 0.2) { steps++; if (Math.Abs(h - prev) > worst) { worst = Math.Abs(h - prev); wa = pd; wb = q; } } prev = h; pd = q; } }
  Console.WriteLine("STEPS seed " + seed + (P.Fine != null ? " (fine tiles: " + P.Fine.Note.Split(';')[0] + ")" : " (no tiles)") + ": " + steps + " steps over 0.2 m in 1 cm along " + n + " lines of 20 m on land (" + (n * 20 / 1000.0).ToString("0.0") + " km); worst " + worst.ToString("0.00") + " m");
  if (worst > 0) foreach (var dd in new[] { wa, wb }) { CosmosPlanet.Trace = new System.Text.StringBuilder(); double hq = P.Surface(dd, 1, out w, out k); Console.WriteLine("TRACE plan " + P.G.Sample(P.H, dd).ToString("0.000") + " cell " + P.G.CellOf(dd) + " h " + hq.ToString("0.000") + " kind " + k + " raw " + P.Raw(dd, 1).ToString("0.000") + ":" + CosmosPlanet.Trace.ToString().Substring(0, Math.Min(900, CosmosPlanet.Trace.Length))); CosmosPlanet.Trace = null; }
  return 0; } }
