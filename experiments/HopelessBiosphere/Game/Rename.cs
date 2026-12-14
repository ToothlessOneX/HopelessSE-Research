// Rename (v0.39.0, owner 2026-11-02: "HopelessBiosphere is fine"): the plugin was HopelessSeabed. Nothing has to be done by hand:
// - On the first start the old folder %AppData%\SpaceEngineers\HopelessSeabed (settings, the food-web work files, the installed models and
//   textures, logs) is MOVED into %AppData%\SpaceEngineers\HopelessBiosphere: every entry the new folder does not have yet is moved (same
//   drive: a rename, no copy). What is left in the old folder (an entry the new one already had) stays there and is listed in the log.
// - Files with the old name are renamed: HopelessSeabed.cfg -> HopelessBiosphere.cfg (and the cfg backups); the old generated material file
//   and the old Mod\Data\HopelessSeabed_Kelp.sbc are deleted (the new names are written by Unpack; two definition files would load the same
//   definitions twice).
// - Each world's food-web copy HopelessSeabed_eco.db (+ -wal, -shm) is renamed when the world loads (OldWorldFile).
using System;
using System.Collections.Generic;
using System.IO;
namespace HopelessBiosphere
{
    static class Rename
    {
        internal const string OldName = "HopelessSeabed";
        /// <summary>Moves the old folder's entries into the new folder. Returns a line for the log. Never throws.</summary>
        internal static string MoveOldFolder(string folder)
        {
            try
            {
                string old = Path.Combine(Path.GetDirectoryName(folder), OldName);
                if (!Directory.Exists(old)) return "no old " + OldName + " folder (nothing to move)";
                Directory.CreateDirectory(folder); int moved = 0; var left = new List<string>();
                foreach (var e in Directory.GetFileSystemEntries(old))
                {
                    string name = Path.GetFileName(e), to = Path.Combine(folder, NewFileName(name));
                    if (File.Exists(to) || Directory.Exists(to)) { left.Add(name); continue; }
                    if (Directory.Exists(e)) Directory.Move(e, to); else File.Move(e, to);
                    moved++;
                }
                foreach (var f in new[] { Path.Combine(folder, "Data", OldName + "_VoxelMaterials.sbc"), Path.Combine(folder, "Data", OldName + "_VoxelMaterials.template.sbc"), Path.Combine(folder, "Mod", "Data", OldName + "_Kelp.sbc"), Path.Combine(folder, OldName + ".log"), Path.Combine(folder, OldName + ".previous.log"), Path.Combine(folder, OldName + ".probe.txt") })
                    if (File.Exists(f)) File.Delete(f);
                if (left.Count == 0) try { Directory.Delete(old); } catch { }
                return "moved " + moved + " entries from " + old + (left.Count > 0 ? "; left there (the new folder had them): " + string.Join(", ", left.ToArray()) : "; old folder removed");
            }
            catch (Exception e) { return "could not move the old folder: " + e.Message; }
        }
        static string NewFileName(string name) { return name.StartsWith(OldName + ".cfg") ? "HopelessBiosphere" + name.Substring(OldName.Length) : name; }

        /// <summary>The world's food-web copy: renames HopelessSeabed_eco.db (+ -wal, -shm) to the new name when only the old one is there.</summary>
        internal static void OldWorldFile(string world, string newFile)
        {
            try
            {
                string old = Path.Combine(world, OldName + "_eco.db");
                if (File.Exists(newFile) || !File.Exists(old)) return;
                foreach (var x in new[] { "", "-wal", "-shm" }) if (File.Exists(old + x)) File.Move(old + x, newFile + x);
                Plugin.Log("rename: world food-web copy " + old + " -> " + newFile); Probe.Count("rename.world_file");
            }
            catch (Exception e) { Probe.Error("rename.world_file", e); }
        }
    }
}
