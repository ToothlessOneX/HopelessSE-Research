// OreLayout (v0.40.0, owner 2026-11-02: ores "spread out through each local biome without making the game much harder"; "Keep some
// mixed spots"): our ore map for a planet replaces Keen's in memory when the planet's material provider is made, before any voxel is
// generated. Nothing is done per sample: the game reads its own ore map as always; only the map's bytes are ours.
// - The map: tools/ore_layout.py (Keen's deposits, the same number of each ore with his shapes and depth bands, each moved inside its own
//   block to its geology; ice deposits unchanged; mixed Ni-Co-Mg spots) packed by tools/ore_pack.py into Mod\Ore\<planet>.hbore.
// - Measured in the game's IL (2026-11-02): MyPlanetMaterialProvider..ctor(generatorDef, planetShape, MyCubemap[] maps) keeps maps[2] as
//   m_oreMap; GetMaterialForPosition reads it first (ore before surface). A MyCubemap's faces (MyWrappedCubemap order 0 front, 1 back,
//   2 left, 3 right, 4 top, 5 bottom) are MyCubemapData<byte>: Data (a native byte*), m_realResolution = resolution + 2, pixel (x, y) at
//   (y + 1) * real + (x + 1); a 1-pixel border copied from the neighbour faces by MyWrappedCubemap.PrepareSides.
// - Safety: our map is written only when every face of the game's map hashes to Keen's map we built from (a game update or a modded planet
//   keeps its own ores, logged). Already ours (the maps are cached per planet type): nothing to do.
// What else this changes: only where ore lies (and so the ore detector's finds); surface materials, Water and the seabed are not touched.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using HarmonyLib;
using Sandbox.Definitions;

namespace HopelessBiosphere
{
    [HarmonyPatch]
    static unsafe class OreLayout
    {
        internal static string Note = "no planet yet";
        static readonly Dictionary<string, byte[][]> _cache = new Dictionary<string, byte[][]>();
        static readonly HashSet<object> _done = new HashSet<object>();

        static MethodBase TargetMethod()
        {
            var t = typeof(Sandbox.Engine.Voxels.Planet.MyPlanetMaterialProvider);
            foreach (var c in t.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                if (c.GetParameters().Length == 3 && c.GetParameters()[2].ParameterType.IsArray) return c;
            return null;
        }

        static void Postfix(object __instance, MyPlanetGeneratorDefinition generatorDef)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew(); string name = generatorDef != null ? generatorDef.Id.SubtypeName : "?";
            try
            {
                var ore = AccessTools.Field(__instance.GetType(), "m_oreMap").GetValue(__instance);
                if (ore == null) { Say(name, "no ore map"); return; }
                lock (_done) if (_done.Contains(ore)) { Probe.Count("ore.layout.cached_map"); return; }
                string file = Path.Combine(Plugin.Folder, "Mod", "Ore", name + ".hbore");
                if (!File.Exists(file)) { Say(name, "Keen's ores kept (no ore layout of ours for this planet)"); Probe.Count("ore.layout.no_file"); return; }
                ulong[] hk, ho; int res; byte[][] ours = Read(file, out res, out hk, out ho);
                var faces = (Array)ore.GetType().GetProperty("Faces").GetValue(ore, null);
                if (faces.Length != 6) { Say(name, "Keen's ores kept (" + faces.Length + " faces)"); return; }
                int real = 0; var ptr = new byte*[6]; int state = 0;   // 0 Keen's, 1 ours already, -1 neither
                for (int f = 0; f < 6; f++)
                {
                    var face = faces.GetValue(f); var ft = face.GetType();
                    int r = (int)ft.GetProperty("Resolution").GetValue(face, null); real = (int)AccessTools.Field(ft, "m_realResolution").GetValue(face);
                    if (r != res || real != res + 2) { Say(name, "Keen's ores kept (map " + r + " px, ours " + res + ")"); Probe.Count("ore.layout.size_differs"); return; }
                    ptr[f] = (byte*)Pointer.Unbox(AccessTools.Field(ft, "Data").GetValue(face));
                    ulong h = Hash(ptr[f], res, real); int s = h == hk[f] ? 0 : h == ho[f] ? 1 : -1;
                    if (f == 0) state = s; else if (s != state) state = -1;
                    if (state < 0) { Say(name, "Keen's ores kept (face " + f + " is neither Keen's map nor ours: game update or modded planet)"); Probe.Count("ore.layout.map_differs"); return; }
                }
                if (state == 1) { lock (_done) _done.Add(ore); Say(name, "already ours (" + sw.Elapsed.TotalMilliseconds.ToString("0") + " ms)"); return; }
                int changed = 0;
                for (int f = 0; f < 6; f++)
                {
                    byte* p = ptr[f]; byte[] src = ours[f];
                    for (int y = 0; y < res; y++) { byte* row = p + (y + 1) * real + 1; int o = y * res; for (int x = 0; x < res; x++) { byte v = src[o + x]; if (row[x] != v) { row[x] = v; changed++; } } }
                }
                var prep = AccessTools.Method(ore.GetType(), "PrepareSides");   // the borders from the neighbour faces, as the game does at load
                if (prep != null) prep.Invoke(ore, null); else Probe.Count("ore.layout.no_prepare_sides");
                for (int f = 0; f < 6; f++) if (Hash(ptr[f], res, real) != ho[f]) { Say(name, "WRITE CHECK FAILED on face " + f); Probe.Count("ore.layout.write_check_failed"); return; }
                lock (_done) _done.Add(ore);
                Probe.Count("ore.layout.applied"); Probe.Set("ore.layout.changed_px." + name, changed.ToString());
                Say(name, "our ore layout applied: " + changed + " map pixels changed, read back equal to the file, in " + sw.Elapsed.TotalMilliseconds.ToString("0") + " ms");
            }
            catch (Exception e) { Probe.Error("ore.layout", e); Say(name, "Keen's ores kept (error: " + e.Message + ")"); }
        }

        static void Say(string planet, string what) { Note = planet + ": " + what; Probe.Set("ore.layout." + planet, what); Plugin.Log("ore layout: " + Note); }

        /// <summary>HoreHash of a face (tools/ore_pack.py): sum of (b + 1) * ((i * 0x9E3779B1) mod 2^32), i = y * res + x, mod 2^64.</summary>
        internal static ulong Hash(byte* p, int res, int real)
        {
            ulong h = 0; uint i = 0;
            for (int y = 0; y < res; y++) { byte* row = p + (y + 1) * real + 1; for (int x = 0; x < res; x++, i++) h += (ulong)(row[x] + 1) * (uint)(i * 0x9E3779B1u); }
            return h;
        }
        /// <summary>The bordered-face hash on a managed copy of a face buffer (for the tests: the same code path as the game's native face).</summary>
        internal static ulong HashBordered(byte[] buf, int res, int real) { fixed (byte* p = buf) return Hash(p, res, real); }
        internal static ulong Hash(byte[] b, int res) { fixed (byte* p = b) { ulong h = 0; uint i = 0; for (int k = 0; k < res * res; k++, i++) h += (ulong)(p[k] + 1) * (uint)(i * 0x9E3779B1u); return h; } }

        /// <summary>Reads a .hbore file (tools/ore_pack.py); faces cached per file.</summary>
        internal static byte[][] Read(string file, out int res, out ulong[] keen, out ulong[] ours)
        {
            using (var s = File.OpenRead(file)) using (var r = new BinaryReader(s))
            {
                var magic = new string(r.ReadChars(6)); if (magic != "HBORE1") throw new InvalidDataException("not an ore layout file: " + file);
                res = r.ReadInt32(); keen = new ulong[6]; ours = new ulong[6];
                for (int i = 0; i < 6; i++) keen[i] = r.ReadUInt64(); for (int i = 0; i < 6; i++) ours[i] = r.ReadUInt64();
                byte[][] faces;
                lock (_cache) if (_cache.TryGetValue(file, out faces)) return faces;
                faces = new byte[6][];
                using (var z = new GZipStream(s, CompressionMode.Decompress))
                    for (int f = 0; f < 6; f++) { faces[f] = new byte[res * res]; int o = 0; while (o < faces[f].Length) { int n = z.Read(faces[f], o, faces[f].Length - o); if (n <= 0) throw new EndOfStreamException(file); o += n; } }
                for (int f = 0; f < 6; f++) if (Hash(faces[f], res) != ours[f]) throw new InvalidDataException("ore layout file damaged (face " + f + ")");
                lock (_cache) _cache[file] = faces;
                return faces;
            }
        }
    }
}
