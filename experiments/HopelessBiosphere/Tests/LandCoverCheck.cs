// LandCoverCheck (v0.41.0): the land biomes and their ground, with the plugin's own Core/LandCover.cs and Core/WhittakerTable.cs and
// Hopeless Water's own manifest reader (src/worlds/Manifest.cs), all compiled in unchanged, on Water's real v6 manifest of EarthLike.
// usage: mono LandCoverCheck.exe <Data/landcover.csv> <manifest .hhyd> <VoxelMaterials_planetary.sbc> <PlanetGeneratorDefinitions.sbc> [<preview prefix>]
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Text.RegularExpressions;
using HopelessBiosphere.Core; using HopelessWorlds; using VRageMath;

class LandCoverCheck
{
    static int fails;
    static void Check(string name, bool ok, string detail) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + "  " + detail); if (!ok) fails++; }

    static int Main(string[] a)
    {
        var err = LandCover.Load(File.ReadAllText(a[0]));
        Check("L1 landcover.csv loads: a mix for each of the 10 land biomes", err == null && LandCover.Mixes.All(m => m != null), err ?? (LandCover.Materials.Length + " materials: " + string.Join(", ", LandCover.Materials)));

        var ours = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(a[0])), "HopelessBiosphere_VoxelMaterials.template.sbc");   // our own ground materials
        var vox = File.ReadAllText(a[2]) + (File.Exists(ours) ? File.ReadAllText(ours) : ""); var have = new HashSet<string>(Regex.Matches(vox, @"<SubtypeId>([^<]+)</SubtypeId>").Cast<Match>().Select(m => m.Groups[1].Value));
        var missing = LandCover.Materials.Where(m => !have.Contains(m)).ToList();
        var ice = LandCover.Materials.Where(m => Regex.IsMatch(vox, "<SubtypeId>" + Regex.Escape(m) + "</SubtypeId>.*?<MinedOre>Ice</MinedOre>.*?</VoxelMaterial", RegexOptions.Singleline) && Regex.Match(vox, "<SubtypeId>" + Regex.Escape(m) + "</SubtypeId>(.*?)</VoxelMaterial", RegexOptions.Singleline).Groups[1].Value.Contains("<MinedOre>Ice")).ToList();
        var noFallback = LandCover.Materials.Where(m => m.StartsWith("HS_") && (!LandCover.Fallback.ContainsKey(m) || !Regex.IsMatch(File.ReadAllText(a[2]), "<SubtypeId>" + Regex.Escape(LandCover.Fallback[m]) + "</SubtypeId>"))).ToList();
        Check("L2 every ground material is one of the game's planet materials or ours (with a game fallback), and none is ice (ice is Water's)", missing.Count == 0 && ice.Count == 0 && noFallback.Count == 0,
            "missing: " + string.Join(", ", missing) + "; ice: " + string.Join(", ", ice) + "; ours without a game fallback: " + string.Join(", ", noFallback) + "; ours: " + string.Join(", ", LandCover.Materials.Where(m => m.StartsWith("HS_"))));

        // the EarthLike rules: which materials carry trees (the game's environment items go by material)
        var gen = File.ReadAllText(a[3]); int i0 = gen.IndexOf("<SubtypeId>EarthLike</SubtypeId>"); var earth = gen.Substring(i0, gen.IndexOf("</Definition>", i0) - i0);
        var env = earth.Substring(earth.IndexOf("<EnvironmentItems>"));
        var treeMats = new HashSet<string>();
        foreach (Match it in Regex.Matches(env, @"<Item>(.*?)</Item>\s*(?=<Item>|</EnvironmentItems>)", RegexOptions.Singleline))
            if (it.Groups[1].Value.Contains("MyObjectBuilder_Trees")) foreach (Match m in Regex.Matches(it.Groups[1].Value, "<Material>([^<]+)</Material>")) treeMats.Add(m.Groups[1].Value);
        var treeless = new[] { LandCover.Tundra, LandCover.Grassland, LandCover.Desert, LandCover.ColdDesert };
        // v0.44.0: our own tree grounds (Game/LandItems.cs gives them our trees; Keen's rules never name them)
        treeMats.Add("HS_BorealFloor"); treeMats.Add("HS_BorealMeadow"); treeMats.Add("HS_SavannaLong"); treeMats.Add("HS_DeciduousFloor"); treeMats.Add("HS_DeciduousHerb"); treeMats.Add("HS_TropicalFloor"); treeMats.Add("HS_TropicalHerb"); treeMats.Add("HS_TemperateFloor"); treeMats.Add("HS_TemperateHerb"); treeMats.Add("HS_ChaparralFloor"); treeMats.Add("HS_ChaparralGrass");
        var bad = treeless.SelectMany(b => LandCover.Mixes[b].Slot.Select(s => LandCover.Names[b] + ":" + LandCover.Materials[s])).Where(x => treeMats.Contains(x.Split(':')[1])).ToList();
        var forests = new[] { LandCover.Boreal, LandCover.Deciduous, LandCover.TemperateRain, LandCover.TropicalRain };
        var forestShare = forests.Select(b => { var m = LandCover.Mixes[b]; double p = 0, s = 0; for (int i = 0; i < m.Slot.Length; i++) { if (treeMats.Contains(LandCover.Materials[m.Slot[i]])) s += m.Upto[i] - p; p = m.Upto[i]; } return s; }).ToArray();
        Check("L3 trees follow the ground: tundra, grassland and deserts use only tree-free materials; forests are mostly tree ground", bad.Count == 0 && forestShare.All(s => s >= 0.7),
            "tree materials (EarthLike's rules + ours): " + string.Join(", ", treeMats.OrderBy(x => x)) + "; in tree-free mixes: " + (bad.Count == 0 ? "none" : string.Join(", ", bad)) + "; forest mixes' tree ground " + string.Join(" / ", forestShare.Select(s => (100 * s).ToString("0") + " %")));

        Manifest mf; using (var s = File.OpenRead(a[1])) mf = Manifest.Read(s);
        var g = new ClimateGrid { W = mf.ClimW, H = mf.ClimH, Lapse = mf.Lapse, Mean = mf.ClimMean, Elev = mf.ClimElev, Rain = mf.ClimPrecip, Warm = mf.ClimWarm };
        Check("L4 Water's manifest has the v6 climate (CLIM + PREC)", g.Ok && Math.Abs(mf.Datum - (mf.SeaRadius - mf.R)) < 2, "grid " + g.W + " x " + g.H + ", datum " + mf.Datum.ToString("0.0") + " m, sea " + (mf.SeaRadius - mf.R).ToString("0.0") + " m over R");

        // L5: at cell centres the bilinear read equals Water's own nearest-cell lookup (ClimateAt / WaterAt)
        double worst = 0; var rnd = new Random(5);
        for (int k = 0; k < 2000; k++)
        {
            int ci = rnd.Next(g.W), cj = rnd.Next(g.H); double lat = (0.5 - (cj + 0.5) / g.H) * Math.PI, lon = (ci + 0.5) / g.W * 2 * Math.PI - Math.PI;
            var d = new Vector3D(Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat), -Math.Cos(lat) * Math.Cos(lon)); double h = g.Elev[cj * g.W + ci] + 100;
            double m1, w1, r1, m2, day, r2, p2, w2; g.At(d.X, d.Y, d.Z, h, out m1, out w1, out r1); mf.ClimateAt(d, h, out m2, out day); mf.WaterAt(d, out r2, out p2, out w2);
            worst = Math.Max(worst, Math.Max(Math.Abs(m1 - m2), Math.Abs(r1 - r2) * 10));
        }
        Check("L5 the plugin's climate read equals Water's own at cell centres (same temperature with height, same rain)", worst < 0.01, "worst difference " + worst.ToString("0.0000") + " (C, or 0.1 m/yr)");

        // L6: the biome of every land cell (not sea, not lake), with the edge noise, at the cell's own height
        var count = new long[11]; long land = 0; int W = 1024, H = 512; var map = new byte[W * H];
        for (int j = 0; j < H; j++) for (int i = 0; i < W; i++)
        {
            double lat = (0.5 - (j + 0.5) / H) * Math.PI, lon = (i + 0.5) / W * 2 * Math.PI - Math.PI;
            var d = new Vector3D(Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat), -Math.Cos(lat) * Math.Cos(lon));
            if (mf.Ocean(d) || mf.LakeAt(d) >= 0) { map[j * W + i] = 255; continue; }
            double mean, day; mf.ClimateAt(d, 0, out mean, out day);
            int ci = Math.Min(g.W - 1, (int)((lon + Math.PI) / (2 * Math.PI) * g.W)), cj = Math.Min(g.H - 1, (int)((0.5 - lat / Math.PI) * g.H)); double h = g.Elev[cj * g.W + ci];
            double r = mf.R + h; int b = LandCover.BiomeAt(g, d.X * r, d.Y * r, d.Z * r, h);
            double w = Math.Cos(lat); count[b] += 1; land++; map[j * W + i] = (byte)b;
        }
        var names = LandCover.Names.Concat(new[] { "frost (game's)" }).ToArray();
        string shares = string.Join(", ", Enumerable.Range(0, 11).Select(b => names[b] + " " + (100.0 * count[b] / land).ToString("0.0") + " %"));
        var wanted = new[] { LandCover.TropicalRain, LandCover.Deciduous, LandCover.Boreal, LandCover.Savanna, LandCover.Shrubland };
        Check("L6 the owner's biomes exist on EarthLike's land: tropical rain forest, deciduous forest, boreal forest, savanna, chaparral (map pixels, not area)", wanted.All(b => count[b] > 0), shares);

        // L7: each mix's materials cover their shares (200,000 points per mix, spread over 20 km)
        double worstShare = 0; string ws = "";
        for (int b = 0; b < LandCover.Count; b++)
        {
            var m = LandCover.Mixes[b]; var got = new long[LandCover.Materials.Length]; var rr = new Random(b);
            for (int k = 0; k < 200000; k++) got[LandCover.Pick(b, rr.NextDouble() * 20000, rr.NextDouble() * 20000, 60000 + rr.NextDouble() * 50)]++;
            double prev = 0; for (int i = 0; i < m.Slot.Length; i++) { double want = m.Upto[i] - prev, have2 = got[m.Slot[i]] / 200000.0; prev = m.Upto[i]; if (Math.Abs(have2 - want) > worstShare) { worstShare = Math.Abs(have2 - want); ws = LandCover.Names[b] + " " + LandCover.Materials[m.Slot[i]] + " " + (100 * have2).ToString("0.0") + " % (wanted " + (100 * want).ToString("0") + " %)"; } }
        }
        Check("L7 each material covers its share of its biome's ground (within 3 points)", worstShare < 0.03, "worst: " + ws);

        // L8: speed on the voxel worker path (biome + pick per sample)
        var sw = Stopwatch.StartNew(); long acc = 0; int N = 2000000; var r3 = new Random(9);
        for (int k = 0; k < N; k++) { double x = r3.NextDouble() * 2 - 1, y = r3.NextDouble() * 2 - 1, z = -0.5; double l = Math.Sqrt(x * x + y * y + z * z) / 61000; int b = LandCover.BiomeAt(g, x / l, y / l, z / l, 300); if (b < LandCover.Count) acc += LandCover.Pick(b, x / l, y / l, z / l); }
        double ns = sw.Elapsed.TotalMilliseconds * 1e6 / N;
        Check("L8 one dry voxel sample costs under 1 microsecond (biome + ground pick)", ns < 1000, ns.ToString("0") + " ns a sample here (2 cores, mono)" + (acc < 0 ? "" : ""));

        if (a.Length > 4)
        {
            File.WriteAllBytes(a[4] + "_biomes.u8", map);
            // a 512 m x 512 m patch of ground (1 m a pixel) in the middle of each biome found on the map: the slot index per pixel
            using (var w = new BinaryWriter(File.Create(a[4] + "_ground.bin")))
            {
                for (int b = 0; b < LandCover.Count; b++)
                {
                    int at = Array.FindIndex(map, v => v == b); w.Write(b); w.Write(at);
                    double lat = at < 0 ? 0 : (0.5 - (at / W + 0.5) / H) * Math.PI, lon = at < 0 ? 0 : (at % W + 0.5) / W * 2 * Math.PI - Math.PI;
                    var d = new Vector3D(Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat), -Math.Cos(lat) * Math.Cos(lon)); var e1 = Vector3D.Normalize(Vector3D.Cross(d, Vector3D.Up)); if (double.IsNaN(e1.X)) e1 = Vector3D.Right; var e2 = Vector3D.Cross(e1, d);
                    var c = d * mf.R;
                    for (int y = 0; y < 512; y++) for (int x = 0; x < 512; x++) { var p = c + e1 * (x - 256) + e2 * (y - 256); w.Write((byte)LandCover.Pick(b, p.X, p.Y, p.Z)); }
                }
            }
            File.WriteAllText(a[4] + "_materials.txt", string.Join("\n", LandCover.Materials));
        }
        Console.WriteLine(fails == 0 ? "LAND COVER CHECK PASS" : "LAND COVER CHECK FAIL (" + fails + ")");
        return fails;
    }
}
