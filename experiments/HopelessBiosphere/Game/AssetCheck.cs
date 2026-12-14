using System; using System.IO;
namespace HopelessBiosphere
{
    /// <summary>Probe 6 (2026-10-31): the models and their textures are no longer packed in the DLL (it reached 28.8 MB, past what the
    /// install copy can move). They are installed beside it in our folder's Mod\Models and Mod\Textures\Kelp. The DLL carries the list
    /// (Mod\assets.txt: path, size, FNV-1a 64 of the bytes) and checks every file at start, so a missing or old file is in the log.</summary>
    static class AssetCheck
    {
        internal static int Ok, Bad;
        internal static void Run(string folder)
        {
            string list = Path.Combine(folder, "Mod", "assets.txt");
            if (!File.Exists(list)) { Plugin.Log("assets: list missing (" + list + ")"); return; }
            foreach (var raw in File.ReadAllLines(list))
            {
                var p = raw.Trim().Split(' '); if (p.Length < 3 || p[0].StartsWith("#")) continue;
                string path = Path.Combine(folder, "Mod", p[0].Replace('/', Path.DirectorySeparatorChar)); long size = long.Parse(p[1]);
                if (!File.Exists(path)) { Bad++; Plugin.Log("assets: MISSING " + p[0]); continue; }
                var b = File.ReadAllBytes(path);
                if (b.Length != size || Fnv(b) != p[2]) { Bad++; Plugin.Log("assets: WRONG VERSION " + p[0] + " (" + b.Length + " bytes, " + Fnv(b) + "; want " + size + ", " + p[2] + ")"); continue; }
                Ok++;
            }
            Plugin.Log("assets: " + Ok + " ok, " + Bad + " missing or wrong (models and textures in " + Path.Combine(folder, "Mod") + ")");
        }
        static string Fnv(byte[] b) { ulong h = 14695981039346656037UL; foreach (var x in b) { h ^= x; h *= 1099511628211UL; } return h.ToString("x16"); }
    }
}
