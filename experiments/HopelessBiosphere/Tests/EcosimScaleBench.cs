// EcosimScaleBench (2026-11-01): COST PROBE ONLY (not the model). Measures what an Ecosim-style biomass-pool model costs per cell and per
// planet, so the design can pick cell size and step from measured numbers. Per cell: NPZD base (nutrient, phytoplankton, zooplankton,
// detritus; 4 pools) + G consumer groups (fish species present in the cell, plus invertebrate groups), each eating L prey links with
// the foraging-arena rate (Walters et al. 1997): Q = a v Bi Bj / (2v + a Bj), Euler daily step, and diffusion of all consumer pools to the
// 4 neighbouring cells (Ecospace style, rate D/L^2). Values are placeholders sized like real models; the arithmetic per link is real.
// usage: mono EcosimScaleBench.exe <cells> <groups per cell> <links per group> <threads>   (saved tool)
using System; using System.Diagnostics; using System.Threading.Tasks;
class EcosimScaleBench { static void Main(string[] a) {
  int C = int.Parse(a[0]), G = int.Parse(a[1]), L = int.Parse(a[2]), T = int.Parse(a[3]); int S = G + 4; int W = (int)Math.Sqrt(C);
  var B = new float[C * S]; var dB = new float[C * S]; var rnd = new Random(1);
  for (int i = 0; i < B.Length; i++) B[i] = 1f + (float)rnd.NextDouble();
  var prey = new int[G * L]; var av = new float[G * L * 2]; for (int i = 0; i < prey.Length; i++) { prey[i] = rnd.Next(S); av[2 * i] = 0.01f; av[2 * i + 1] = 2f; }
  var ge = new float[G]; var m0 = new float[G]; for (int g = 0; g < G; g++) { ge[g] = 0.15f; m0[g] = 0.0005f; }
  Action<int> cellStep = c => {
    int o = c * S; float n = B[o], p = B[o + 1], z = B[o + 2], d = B[o + 3];
    float up = 1.0f * p * n / (0.5f + n) * 0.8f, graze = 0.4f * z * p / (1f + p);
    dB[o] = -up + 0.05f * d; dB[o + 1] = up - graze - 0.05f * p; dB[o + 2] = 0.3f * graze - 0.05f * z; dB[o + 3] = 0.7f * graze + 0.05f * p + 0.05f * z - 0.05f * d;
    for (int g = 0; g < G; g++) dB[o + 4 + g] = -m0[g] * B[o + 4 + g];
    for (int g = 0; g < G; g++) { float Bi = B[o + 4 + g]; float gain = 0;
      for (int l = 0; l < L; l++) { int k = g * L + l; int j = prey[k]; float Bj = B[o + j], aa = av[2 * k], v = av[2 * k + 1];
        float q = aa * v * Bi * Bj / (2 * v + aa * Bj); gain += q; dB[o + j] -= q; }
      dB[o + 4 + g] += ge[g] * gain; }
    // diffusion to 4 neighbours (consumers only)
    int x = c % W, y = c / W; float Dm = 0.01f;
    for (int g = 4; g < S; g++) { float self = B[o + g], f = 0;
      if (x > 0) f += B[o - S + g] - self; if (x < W - 1 && c + 1 < C) f += B[o + S + g] - self; if (y > 0) f += B[o - W * S + g] - self; if (c + W < C) f += B[o + W * S + g] - self;
      dB[o + g] += Dm * f; } };
  Action day = () => {
    if (T <= 1) for (int c = 0; c < C; c++) cellStep(c); else Parallel.For(0, T, t => { for (int c = t; c < C; c += T) cellStep(c); });
    for (int i = 0; i < B.Length; i++) { B[i] = Math.Max(0f, B[i] + dB[i]); } };
  day(); var sw = Stopwatch.StartNew(); int days = 10; for (int k = 0; k < days; k++) day(); double ms = sw.Elapsed.TotalMilliseconds / days;
  Console.WriteLine(string.Format("{0} cells x ({1} groups + 4 NPZD) x {2} links, {3} thread(s): {4:0} ms per sim day ({5:0.000} ms per cell-day); memory {6:0} MB (float32)",
    C, G, L, T, ms, ms / C, B.Length * 8.0 / 1e6)); } }
