// ForestMapCheck (v0.42.0): the tree map from the land biomes, made with the plugin's own Core (ForestPlan, LandCover, WhittakerTable)
// and Hopeless Water's own Manifest.cs, on EarthLike's real heightmap and Keen's real tree map (green channel), the same texel loop as
// Game/ForestMap.cs. The cube face directions are checked against the game's own MyCubemapHelpers (Sandbox.Game.dll, by reflection).
// usage: mono ForestMapCheck.exe <landcover.csv> <manifest .hhyd> <dir with 0..5.u16> <dir with Keen's <face>_green.raw> <Sandbox.Game.dll> [<out prefix>]
using System; using System.IO; using System.Linq; using System.Reflection;
using HopelessBiosphere.Core; using HopelessWorlds; using VRageMath;

class ForestMapCheck
{
    static int fails;
    static void Check(string n, bool ok, string d) { Console.WriteLine((ok ? "PASS " : "FAIL ") + n + "  " + d); if (!ok) fails++; }
    static readonly string[] FACES = { "front", "back", "left", "right", "up", "down" };

    static int Main(string[] a)
    {
        LandCover.Load(File.ReadAllText(a[0]));
        // F1 the face directions equal the game's
        var t = Assembly.LoadFrom(a[4]).GetType("Sandbox.Engine.Voxels.Planet.MyCubemapHelpers");
        var m = t.GetMethod("CalculateSampleTexcoord", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        var r = new Random(3); int wrongFace = 0; double worst = 0;
        for (int f = 0; f < 6; f++) for (int k = 0; k < 2000; k++)
        {
            double u = r.NextDouble() * 1.98 - 0.99, v = r.NextDouble() * 1.98 - 0.99, x, y, z; ForestPlan.Dir(f, u, v, out x, out y, out z);
            var o = new object[] { new Vector3((float)x, (float)y, (float)z), 0, Vector2.Zero }; m.Invoke(null, o);
            if ((int)o[1] != f) { wrongFace++; continue; }
            var tc = (Vector2)o[2]; worst = Math.Max(worst, Math.Max(Math.Abs(tc.X - (u + 1) / 2), Math.Abs(tc.Y - (v + 1) / 2)));
        }
        Check("F1 the texel directions are the game's own (MyCubemapHelpers.CalculateSampleTexcoord, 12,000 points)", wrongFace == 0 && worst < 1e-4, "wrong face " + wrongFace + ", worst texcoord error " + worst.ToString("0.000000"));

        Manifest mf; using (var s = File.OpenRead(a[1])) mf = Manifest.Read(s);
        var g = new ClimateGrid { W = mf.ClimW, H = mf.ClimH, Lapse = mf.Lapse, Mean = mf.ClimMean, Elev = mf.ClimElev, Rain = mf.ClimPrecip, Warm = mf.ClimWarm };
        double R = 60000, minHill = -0.01 * R, ratio = (0.12 + 0.01) * R;   // EarthLike: radius 60 km, HillParams -0.01..0.12 (the game's m_minHillHeight, m_heightRatio)
        const int res = 2048; var bio = new long[12, 256]; long water = 0, waterKept = 0, changedTo = 0, newForest = 0, goneForest = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew(); var outs = new byte[6][]; var keens = new byte[6][]; var wets = new byte[6][];
        for (int f = 0; f < 6; f++)
        {
            var hb = File.ReadAllBytes(Path.Combine(a[2], f + ".u16")); var h = new ushort[res * res]; Buffer.BlockCopy(hb, 0, h, 0, hb.Length);
            var keen = File.ReadAllBytes(Path.Combine(a[3], FACES[f] + "_green.raw")); var o = new byte[res * res]; keens[f] = keen; var wm = new byte[res * res]; wets[f] = wm;
            for (int y = 0; y < res; y++) for (int x = 0; x < res; x++)
            {
                byte kv = keen[y * res + x], val = kv; int b = 11;
                if (ForestPlan.IsForestValue(kv))
                {
                    double dx, dy, dz; ForestPlan.Dir(f, (x + 0.5) / res * 2 - 1, (y + 0.5) / res * 2 - 1, out dx, out dy, out dz); var d = new Vector3D(dx, dy, dz);
                    bool wet = mf.Ocean(d) || mf.LakeAt(d) >= 0; if (wet) wm[y * res + x] = 1;
                    if (!wet)
                    {
                        double ground = R + minHill + h[y * res + x] * (1.0 / 65535) * ratio, surfM = ground - mf.R;
                        b = LandCover.BiomeAt(g, dx * ground, dy * ground, dz * ground, surfM);
                        val = ForestPlan.Value(b);
                    }
                    else { water++; if (val == kv) waterKept++; }
                }
                o[y * res + x] = val; bio[b, val]++;
                if (val != kv) changedTo++;
                bool kf = kv >= 113 && kv != 87, nf = val >= 113;
                if (nf && !kf) newForest++; if (kf && !nf) goneForest++;
            }
            outs[f] = o;
        }
        double ms = sw.Elapsed.TotalMilliseconds;
        Func<int, string> row = b => { long n = 0; for (int v = 0; v < 256; v++) n += bio[b, v]; return n == 0 ? "none" : string.Format("{0} texels: dense {1:0}%, forest {2:0}%, edge {3:0}%, none {4:0}%", n, 100.0 * bio[b, 198] / n, 100.0 * bio[b, 141] / n, 100.0 * bio[b, 113] / n, 100.0 * bio[b, 85] / n); };
        var names = LandCover.Names.Concat(new[] { "frost", "water/other" }).ToArray();
        for (int b = 0; b <= 11; b++) Console.WriteLine("   " + names[b].PadRight(15) + row(b));
        bool rules = Enumerable.Range(0, LandCover.Count + 1).All(b => { long n = 0; for (int v = 0; v < 256; v++) n += bio[b, v]; return n == 0 || bio[b, ForestPlan.Value(b)] == n; });
        Check("F2 every land texel of a biome gets that biome's tree density (rain forests dense, boreal/deciduous forest, savanna/chaparral edge, the rest and perpetual frost none)", rules, "");
        Check("F3 forests move with the climate: texels that gain trees and texels that lose them", newForest > 0 && goneForest > 0, newForest + " gain trees, " + goneForest + " lose them, " + changedTo + " texels changed in all");
        Check("F4 under water Keen's value is kept", water == waterKept, water + " water texels, " + waterKept + " kept");
        Check("F5 the whole planet's map is made in under 60 s on one core here (the game uses a worker thread per face)", ms < 60000, (ms / 1000).ToString("0.0") + " s");
        if (a.Length > 5) for (int f = 0; f < 6; f++) { File.WriteAllBytes(a[5] + "_" + FACES[f] + "_ours.raw", outs[f]); File.WriteAllBytes(a[5] + "_" + FACES[f] + "_water.raw", wets[f]); }
        Console.WriteLine(fails == 0 ? "FOREST MAP CHECK PASS" : "FOREST MAP CHECK FAIL (" + fails + ")");
        return fails;
    }
}
