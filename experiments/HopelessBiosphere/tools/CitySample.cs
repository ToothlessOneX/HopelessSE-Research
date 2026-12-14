// CitySample (v0.68.0, saved tool): the auto cities of the first cells of a world (Core/Settlement/CitySites.cs: Zipf size, own seed),
// each planned by CityGen on the test hilly ground and written as station_preview JSON (out_dir/city_<n>.json).
// usage: mono CitySample.exe <world number> <cells> <out dir>
using System; using System.IO; using System.Linq; using System.Text; using HopelessBiosphere.Settlement;
class CitySample { static void Main(string[] a) {
  long world = long.Parse(a[0]); int cells = int.Parse(a[1]); Directory.CreateDirectory(a[2]); var I = System.Globalization.CultureInfo.InvariantCulture;
  Func<int,int,double> g=(x,z)=>2.0*Math.Sin(x*0.13)+1.5*Math.Cos(z*0.21+x*0.04)+6.0*Math.Sin(x*0.02)+4.0*Math.Cos(z*0.025);
  for (int i = 0; i < cells; i++) {
    var s = CitySites.For(0, i % 3, i / 3, world); var c = CityGen.Make(s.Seed, s.Size, g);
    var sb = new StringBuilder("{\"report\":\"cell 0:" + s.U + ":" + s.V + " - " + s.Size + " buildings, seed " + s.Seed + ", population " + c.Population + ", freshwater band " + new[]{"<3 km","3-10 km",">10 km"}[s.Band] + "\",\"origin_up\":" + c.OriginUpM.ToString("R", I) + ",\"ground\":[");
    bool first = true; for (int x = c.X0 - 4; x <= c.X1 + 4; x++) for (int z = c.Z0 - 4; z <= c.Z1 + 4; z++) { sb.Append(first ? "" : ",").Append("[" + x + "," + z + "," + g(x, z).ToString("R", I) + "]"); first = false; }
    sb.Append("],\"blocks\":["); first = true;
    foreach (var p in c.Blocks) { int mx = p.Cells.Min(q => q[0]), my = p.Cells.Min(q => q[1]), mz = p.Cells.Min(q => q[2]); sb.Append(first ? "" : ",").Append("{\"s\":\"" + p.Subtype + "\",\"r\":\"" + p.Role + "\",\"x\":" + mx + ",\"y\":" + my + ",\"z\":" + mz + ",\"sx\":" + (p.Cells.Max(q => q[0]) - mx + 1) + ",\"sy\":" + (p.Cells.Max(q => q[1]) - my + 1) + ",\"sz\":" + (p.Cells.Max(q => q[2]) - mz + 1) + ",\"f\":\"" + p.Fwd + "\"}"); first = false; }
    File.WriteAllText(Path.Combine(a[2], "city_" + i + ".json"), sb.Append("]}").ToString());
    Console.WriteLine(i + ": " + s.Size + " buildings, seed " + s.Seed + ", population " + c.Population + ", band " + s.Band + ", missing " + c.Missing.Count);
  } } }
