// BenthosLoad (v0.24.0): what Game/Benthos.cs would show around one camera, per food-web template, with the plugin's own plan code
// (BenthosPlan: squares, counts, clump rounding, show radius) and the built models' triangle counts (benthos/*_info.json). Ground kind
// (rock/soft) is not known off the game: every square counts as fitting (upper bound). (saved test)
// usage: mono BenthosLoad.exe <eco_templates.csv> <benthos.csv> <tris.csv: model,n,tris,lodtris>
using System; using System.IO; using System.Linq; using System.Collections.Generic; using HopelessBiosphere.Core;
class BenthosLoad { static int Main(string[] a) {
  var web = EcoWeb.Load(new StreamReader(a[0])); var kinds = BenthosPlan.Load(new StreamReader(a[1]), web, new List<string>());
  var tris = File.ReadAllLines(a[2]).Select(l => l.Split(',')).ToDictionary(f => f[0] + "_" + f[1], f => new[] { int.Parse(f[2]), int.Parse(f[3]) });
  foreach (var g in kinds.Select((k, i) => new { k, i }).GroupBy(x => x.k.Template))
  {
    var t = web.Templates[g.Key]; int objs = 0, animals = 0; long tri = 0;
    foreach (var x in g)
    {
      double b = t.Bt[x.k.Pool], show = BenthosPlan.ShowRadius(x.k.SizeM); int ring = (int)Math.Ceiling(show); int o = 0, n = 0;
      for (int dr = -ring; dr <= ring; dr++) for (int dc = -ring; dc <= ring; dc++)
      {
        double d = Math.Sqrt(dr * dr + dc * dc); if (d > show) continue; long row = 1000 + dr, col = 5000 + dc;
        int c = BenthosPlan.Count(row, col, x.i, b, x.k.MassG), cl = BenthosPlan.Clump(c, BenthosPlan.U(BenthosPlan.Hash(row, col, x.i + 9000), 60));
        if (cl == 0) continue; o++; n += cl; tri += tris[x.k.Model + "_" + cl][d < 0.4 * show ? 0 : 1];
      }
      Console.WriteLine("  " + g.Key + " " + x.k.Species + ": " + b.ToString("0.###") + " g/m2, show " + show.ToString("0.0") + " m -> " + o + " objects, " + n + " animals");
      objs += o; animals += n;
    }
    Console.WriteLine(g.Key + ": " + objs + " objects, " + animals + " animals, " + tri + " triangles drawn (LOD1 past 40 % of the show radius)");
  }
  return 0;
} }
