using System; using System.IO; using System.Reflection;
namespace HopelessBiosphere
{
    /// <summary>Writes the material template and foliage textures carried inside the DLL to our folder (only when missing or different).</summary>
    static class Unpack
    {
        internal static void All(string folder)
        {
            var asm = typeof(Unpack).Assembly; int wrote = 0, kept = 0;
            foreach (var name in asm.GetManifestResourceNames())
            {
                if (!name.StartsWith("HS/")) continue;
                string rel = name.Substring(3).Replace('/', Path.DirectorySeparatorChar), path = Path.Combine(folder, rel);
                byte[] want; using (var s = asm.GetManifestResourceStream(name)) { want = new byte[s.Length]; int o = 0; while (o < want.Length) o += s.Read(want, o, want.Length - o); }
                if (File.Exists(path) && new FileInfo(path).Length == want.Length && Same(File.ReadAllBytes(path), want)) { kept++; continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, want); wrote++;
            }
            Plugin.Log("data unpacked: " + wrote + " written, " + kept + " already in place");
        }
        static bool Same(byte[] a, byte[] b) { if (a.Length != b.Length) return false; for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false; return true; }
    }
}
