// Offline harness: runs the REAL Shaders.Splice over the REAL files the game
// will hand it, and writes the results out for a shader compiler to check.
using System;
using System.IO;

namespace HopelessVolumetrics.Plugin
{
    internal static class SpliceHarness
    {
        static int Main(string[] args)
        {
            int fail = 0;
            for (int i = 0; i + 1 < args.Length; i += 2)
            {
                var inPath = args[i];
                var outPath = args[i + 1];
                var src = File.ReadAllText(inPath);
                string err;
                var res = Shaders.Splice(src, out err);
                if (res == null)
                {
                    Console.WriteLine("FAIL  " + Path.GetFileName(inPath) + ": " + err);
                    fail++;
                    continue;
                }
                File.WriteAllText(outPath, res);
                Console.WriteLine(string.Format(
                    "OK    {0,-34} {1,8} -> {2,8} chars   ps={3}  alphamask4={4}  marker={5}",
                    Path.GetFileName(inPath), src.Length, res.Length,
                    Count(res, "void __pixel_shader("),
                    res.Contains("Texture2D<float4> AlphamaskTexture : register(t1);"),
                    res.Contains(Shaders.Marker)));
            }
            return fail;
        }

        static int Count(string hay, string needle)
        {
            int n = 0, i = 0;
            while ((i = hay.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }
    }
}
