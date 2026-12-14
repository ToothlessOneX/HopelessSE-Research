// PlantCheck.cs (2026-11-07). HOPELESS COSMOS: the plant spots of a generated planet, as the game's environment will ask them (0.4.2:
// MyPlanetStorageProvider.ComputeCombinedMaterialAndSurface answered by CosmosVoxels.SpotAt -- this same code). Per spot: Biosphere's
// material, its land biome and so the tree-density byte the mappings read, the slope (Normal.Z) and the rule height. Times the call.
// The byte here comes from Keen's four steps by biome (Biosphere's ForestPlan without its "own biome" switches: in game the loaded
// Biosphere answers; LABELLED). Writes a picture: the tree-density byte over the ground, steep spots (over 50 deg, Keen's tree limit) grey.
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using VRageMath;
static class PlantCheck
{
    public static int Run(int seed, string landcover, string defs, string outPng, double sizeM, int px)
    {
        var P = CosmosPlanet.Make(120, seed);
        var M = new PlanetMaterials(File.ReadAllText(landcover), P.ClimateGrid(), File.ReadAllText(defs), P.R, 0, 0, PlanetMaterials.EarthLikeSeaUp);
        var V = new CosmosVoxels(P, M, Vector3D.Zero); V.Stone = M.Ix("Stone");
        // the centre: the land point with the most forest biome round it among 400 random land points
        var rnd = new Random(11); Vector3D best = Vector3D.Up; int bestScore = -1;
        for (int i = 0; i < 400; i++) { var d = BodyShape.RandomDir(rnd); if (P.PlanHeight(d) < 50) continue; var sp = V.SpotAt(d); int v = sp.Biome < 0 ? 0 : Byte(sp.Biome); if (v > bestScore) { bestScore = v; best = d; } }
        var e = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(best)); var n = Vector3D.Cross(best, e);
        var img = new byte[px * px * 3]; var count = new Dictionary<string, int>(); int steep = 0, wet = 0; var sw = Stopwatch.StartNew();
        for (int y = 0; y < px; y++) for (int x = 0; x < px; x++)
        {
            var d = Vector3D.Normalize(best + e * (((x + 0.5) / px - 0.5) * sizeM / P.R) + n * ((0.5 - (y + 0.5) / px) * sizeM / P.R));
            var sp = V.SpotAt(d); byte v = sp.Wet || sp.Biome < 0 ? (byte)85 : Byte(sp.Biome); string mat = M.Names[sp.Mat];
            int c; count.TryGetValue(mat, out c); count[mat] = c + 1; bool st = sp.CosSlope < Math.Cos(MathHelper.ToRadians(50));
            byte r, g, b;
            if (sp.Wet) { r = 40; g = 80; b = 170; wet++; }
            else if (st) { r = g = b = 120; steep++; }
            else if (v == 198) { r = 10; g = 90; b = 20; } else if (v == 141) { r = 30; g = 140; b = 40; } else if (v == 113) { r = 150; g = 170; b = 60; } else { r = 210; g = 200; b = 150; }
            int o = (y * px + x) * 3; img[o] = r; img[o + 1] = g; img[o + 2] = b;
        }
        double us = sw.Elapsed.TotalMilliseconds * 1000 / (px * px);
        File.WriteAllBytes(outPng + ".rgb", img);
        Console.WriteLine("PLANTCHECK seed " + seed + ": " + sizeM + " m square at (" + best.X.ToString("0.000") + ", " + best.Y.ToString("0.000") + ", " + best.Z.ToString("0.000") + "), " + px + " x " + px + " spots; SpotAt " + us.ToString("0.0") + " us each (5 ground asks); wet " + wet + ", steeper than 50 deg " + steep);
        var top = new List<KeyValuePair<string, int>>(count); top.Sort((a, b2) => b2.Value.CompareTo(a.Value));
        Console.WriteLine("  materials: " + string.Join(", ", top.ConvertAll(k => k.Key + " " + (100.0 * k.Value / (px * px)).ToString("0.0") + "%").GetRange(0, Math.Min(10, top.Count))));
        return 0;
    }
    // Keen's four steps by biome (ForestPlan.Value with nothing owned) -- LABELLED: the game asks the loaded Biosphere
    static byte Byte(int bi) { return bi == HopelessBiosphere.Core.LandCover.TropicalRain || bi == HopelessBiosphere.Core.LandCover.TemperateRain ? (byte)198 : bi == HopelessBiosphere.Core.LandCover.Boreal || bi == HopelessBiosphere.Core.LandCover.Deciduous ? (byte)141 : bi == HopelessBiosphere.Core.LandCover.Savanna || bi == HopelessBiosphere.Core.LandCover.Shrubland ? (byte)113 : (byte)85; }
}
// --stackcheck: PlanetMaterials.Stack(...).At(depth) against At(...) for the same point, normal, lake and depth -- must be identical
static class StackCheck
{
    public static int Run(int seed, string landcover, string defs, int n)
    {
        var P = CosmosPlanet.Make(120, seed); var M = new PlanetMaterials(File.ReadAllText(landcover), P.ClimateGrid(), File.ReadAllText(defs), P.R, 0, 0, PlanetMaterials.EarthLikeSeaUp);
        var rnd = new Random(5); long same = 0, diff = 0; var depths = new[] { 0.0, 0.5, 1.9, 2.0, 3, 5, 10, 20, 40, 60, 100, 109 };
        for (int i = 0; i < n; i++)
        {
            var d = BodyShape.RandomDir(rnd); double w; int k; double h = P.Surface(d, 1, out w, out k);
            var t = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); var nrm = Vector3D.Normalize(d + t * (rnd.NextDouble() * 1.5));
            double lake = k == 2 || k == 4 ? w : double.NaN; var col = M.Stack(P.R + h, d, nrm, lake);
            foreach (var dp in depths) { byte a = M.At(d * (P.R + h), P.R + h, dp, d, nrm, lake), b = col.At(dp); if (a == b) same++; else { diff++; if (diff <= 5) Console.WriteLine("  DIFF depth " + dp + ": At " + M.Names[a] + " Stack " + M.Names[b]); } }
        }
        Console.WriteLine("STACKCHECK " + n + " points x " + depths.Length + " depths: same " + same + ", DIFFERENT " + diff); return 0;
    }
}
