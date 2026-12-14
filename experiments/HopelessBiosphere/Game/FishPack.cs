// FishPack (2026-11-01): the fish models and textures (~1800 files, 157 MB) arrive as ONE file, Mod\HS_Fish.pack (tools/fish_pack.py,
// format HSPACK1), in .partNN pieces that PartAssembler joins first. Each entry is written to Mod\<path> only when that file is missing
// or different (size + FNV-1a 64), read back and checked; when every entry checks, the pack is deleted (the files are then checked at
// every start by AssetCheck, like all our models). A bad entry keeps the pack and is named in the log.
// What else this changes: nothing; with no pack present it does nothing.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace HopelessBiosphere
{
    static class FishPack
    {
        internal static int Wrote, Kept, Bad;
        internal static void Run(string folder)
        {
            string mod = Path.Combine(folder, "Mod"), pack = Path.Combine(mod, "HS_Fish.pack");
            if (!File.Exists(pack)) return;
            try
            {
                using (var fsr = File.OpenRead(pack))
                {
                    string magic = Line(fsr); if (magic != "HSPACK1") { Plugin.Log("fish pack: NOT A PACK (" + magic + ")"); return; }
                    int n = int.Parse(Line(fsr)); var ents = new List<string[]>();
                    for (int i = 0; i < n; i++) ents.Add(Line(fsr).Split(' '));
                    Line(fsr);
                    foreach (var e in ents)
                    {
                        string rel = e[0]; long size = long.Parse(e[1]); string fnv = e[2]; int zlen = int.Parse(e[3]);
                        var z = new byte[zlen]; int o = 0; while (o < zlen) { int r = fsr.Read(z, o, zlen - o); if (r <= 0) throw new EndOfStreamException(rel); o += r; }
                        string path = Path.Combine(mod, rel.Replace('/', Path.DirectorySeparatorChar));
                        if (File.Exists(path) && new FileInfo(path).Length == size && Fnv(File.ReadAllBytes(path)) == fnv) { Kept++; continue; }
                        var b = new byte[size];
                        try { using (var ds = new DeflateStream(new MemoryStream(z), CompressionMode.Decompress)) { int p = 0; while (p < size) { int r = ds.Read(b, p, (int)(size - p)); if (r <= 0) break; p += r; } } }
                        catch (Exception ex) { Bad++; Plugin.Log("fish pack: BAD ENTRY " + rel + " (" + ex.GetType().Name + ")"); continue; }   // one damaged entry must not stop the rest
                        if (Fnv(b) != fnv) { Bad++; Plugin.Log("fish pack: BAD ENTRY " + rel); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, b);
                        if (Fnv(File.ReadAllBytes(path)) != fnv) { Bad++; Plugin.Log("fish pack: WRITE CHECK FAILED " + rel); continue; }
                        Wrote++;
                    }
                }
                Plugin.Log("fish pack: " + Wrote + " written, " + Kept + " already in place, " + Bad + " bad");
                if (Bad == 0) { File.Delete(pack); Plugin.Log("fish pack: all entries checked, pack removed"); }
            }
            catch (Exception ex) { Plugin.Log("fish pack: FAILED " + ex.GetType().Name + ": " + ex.Message); }
        }
        static string Line(Stream s)
        {
            var sb = new StringBuilder(); int c;
            while ((c = s.ReadByte()) >= 0 && c != '\n') sb.Append((char)c);
            return sb.ToString();
        }
        static string Fnv(byte[] b) { ulong h = 14695981039346656037UL; foreach (var x in b) { h ^= x; h *= 1099511628211UL; } return h.ToString("x16"); }
    }
}
