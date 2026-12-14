// ManifestDump: reads a Hopeless Water manifest with Water's own Manifest.cs (compiled in, unchanged) and writes, for every
// texel of one heightmap face, the water level there (sea or lake, m from the centre; NaN = dry) and whether it is salt sea.
// usage: mono ManifestDump.exe <file.hydro> <face index 0..5> <res> <out prefix>
using System; using System.IO; using VRageMath; using HopelessWorlds;
class ManifestDump { static void Main(string[] a) {
  Manifest m; using (var s = File.OpenRead(a[0])) m = Manifest.Read(s);
  int face = int.Parse(a[1]), n = int.Parse(a[2]);
  Console.WriteLine("planet " + m.Planet + " v" + m.Version + "  R " + m.R + "  MinRadius " + m.MinRadius + "  SeaRadius " + m.SeaRadius + "  lakes " + m.Lakes.Length + "  sea salt " + m.SeaSalt + " kind " + m.SeaKind);
  var lv = new float[n * n]; var salt = new byte[n * n]; var tc = new float[n * n];
  for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) {
    Vector3D d = Dir(face, (x + 0.5) / n * 2 - 1, (y + 0.5) / n * 2 - 1); d.Normalize();
    double level = double.NaN; byte sk = 0;
    if (!double.IsNaN(m.SeaRadius) && m.Ocean(d)) { level = m.SeaRadius; sk = (byte)(m.SeaSalt != 0 ? 2 : 1); }
    else { int L = m.LakeAt(d); if (L >= 0 && L < m.Lakes.Length) { level = m.Lakes[L].Level; sk = 3; } }
    double mean = double.NaN, day; if (!double.IsNaN(level) && m.ClimateAt(d, level - m.R, out mean, out day)) { } else mean = double.NaN;
    lv[y * n + x] = (float)level; salt[y * n + x] = sk; tc[y * n + x] = (float)mean; }
  var t = new byte[tc.Length * 4]; Buffer.BlockCopy(tc, 0, t, 0, t.Length); File.WriteAllBytes(a[3] + "_temp.bin", t);
  var b = new byte[lv.Length * 4]; Buffer.BlockCopy(lv, 0, b, 0, b.Length); File.WriteAllBytes(a[3] + "_level.bin", b); File.WriteAllBytes(a[3] + "_kind.bin", salt); }
  // SE cube face directions (MyCubemapHelpers order: front, back, left, right, up, down); checked against the heightmap in the preview
  static Vector3D Dir(int f, double u, double v) {
    switch (f) { case 0: return new Vector3D(-u, -v, -1);  // front (-Z): measured, 97.4 % of sea texels under the level (u not mirrored: 63 %)
      case 1: return new Vector3D(-u, -v, 1); case 2: return new Vector3D(-1, -v, -u); case 3: return new Vector3D(1, -v, u);
      case 4: return new Vector3D(u, 1, v); default: return new Vector3D(u, -1, -v); } } }
