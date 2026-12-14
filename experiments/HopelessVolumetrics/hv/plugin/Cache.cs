// WHERE THE EXPENSIVE THINGS ARE KEPT.
//
// Two things in this plugin cost real time to produce and are the same every
// time: the planet's heightfield, which is a few hundred thousand probes into
// the engine's shape provider, and the climatology, which is 6.6 ms a cell
// across 21,312 of them. Both are written here and read back on the next
// visit.
//
// ALL THE CARE IS IN Store, not here: a magic number, a format version, a
// kind, a key over everything the payload was built for, and a checksum. This
// file is the disk, and the disk's only job is not to leave half a file behind
// when the game is killed mid-write - which is why every write goes to a
// temporary beside the target and is then moved into place.
//
// A miss is never an error. It is a slower start.
using System;
using System.IO;

namespace HopelessVolumetrics.Plugin
{
    internal static class Cache
    {
        internal static long Reads, Writes, Misses;
        internal static string LastMiss;

        internal static string Folder
        {
            get { return Path.Combine(Log.Folder, "cache"); }
        }

        internal static string PathFor(string kind, long key)
        {
            // The kind goes in the name as well as in the header, so a folder
            // full of these can be read by a person.
            var safe = kind.Replace('.', '-');
            return Path.Combine(Folder, safe + "-" + key.ToString("X16")
                                + ".bin");
        }

        internal static bool TryRead(string kind, long key, out byte[] payload)
        {
            payload = null;
            string path = PathFor(kind, key);
            try
            {
                if (!File.Exists(path)) { Misses++; LastMiss = "no file"; return false; }
                var raw = File.ReadAllBytes(path);
                string why;
                if (!Store.Unwrap(raw, kind, key, out payload, out why))
                {
                    Misses++;
                    LastMiss = why;
                    Log.Line("cache rejected " + Path.GetFileName(path) + ": "
                             + why);
                    return false;
                }
                Reads++;
                return true;
            }
            catch (Exception e)
            {
                Misses++;
                LastMiss = e.Message;
                Log.Line("cache could not be read: " + e.Message);
                return false;
            }
        }

        internal static bool Write(string kind, long key, byte[] payload)
        {
            string path = PathFor(kind, key);
            try
            {
                Directory.CreateDirectory(Folder);
                var raw = Store.Wrap(kind, key, payload);
                var tmp = path + ".tmp";
                File.WriteAllBytes(tmp, raw);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                Writes++;
                Log.Line("cached " + Path.GetFileName(path) + ", "
                         + (raw.Length / 1024) + " KB");
                return true;
            }
            catch (Exception e)
            {
                Log.Line("cache could not be written: " + e.Message);
                return false;
            }
        }

        internal static string Status()
        {
            long bytes = 0; int files = 0;
            try
            {
                if (Directory.Exists(Folder))
                    foreach (var f in Directory.GetFiles(Folder, "*.bin"))
                    { files++; bytes += new FileInfo(f).Length; }
            }
            catch (Exception) { }
            return "cache: " + files + " file(s), " + (bytes / 1024) + " KB, "
                 + Reads + " read, " + Writes + " written, " + Misses
                 + " miss(es)"
                 + (LastMiss != null ? "; last miss: " + LastMiss : "");
        }
    }
}
