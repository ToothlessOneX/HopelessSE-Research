// FoliagePartsGuard (2026-11-01, v0.18.1): owner's game crashed under the sea, 590 m deep near deep ooze (log 13:20:59):
//   IndexOutOfRangeException at VRageRender.MyFoliageStream.AddPart <- MyFoliageComponent.AddFoliageParts <- FillStreams
// Measured in the game's IL (VRage.Render11): each foliage material's stream in a voxel render cell holds at most MAX_FOLIAGE_PARTS = 32
// parts (MyFoliageStream..cctor; the parts go to the GPU as a fixed 32 x 16 byte block, FOLIAGE_PARTS_BYTES), and AddPart writes
// Parts[NumParts] with no check. A cell gets one part per material mix (triple) that contains the foliage material; our seabed puts many
// mixes into one cell (13 giant-kelp depth bands, seagrass, sand, rock), so a cell passed 32 and the render thread crashed.
// The guard: a Harmony prefix on AddPart skips a part when the stream is full (that mix shows no foliage in that one cell, the same as a
// material without foliage). Counted for the log. The 32 limit stays (the GPU block is fixed); only the crash goes.
// What else this changes: nothing below 32 parts (the game's own path runs unchanged).
using System;
using System.Reflection;
using HarmonyLib;

namespace HopelessBiosphere
{
    [HarmonyPatch]
    static class FoliagePartsGuard
    {
        internal static long Skipped; static FieldInfo _parts, _num; static bool _said;
        static bool Prepare()
        {
            var t = AccessTools.TypeByName("VRageRender.MyFoliageStream");
            _parts = t == null ? null : AccessTools.Field(t, "Parts"); _num = t == null ? null : AccessTools.Field(t, "NumParts");
            bool ok = t != null && _parts != null && _num != null && AccessTools.Method(t, "AddPart") != null;
            if (!ok) Plugin.Log("foliage guard: VRageRender.MyFoliageStream.AddPart/Parts/NumParts not found; no guard");
            return ok;
        }
        static MethodBase TargetMethod() { return AccessTools.Method(AccessTools.TypeByName("VRageRender.MyFoliageStream"), "AddPart"); }
        // Harmony hands the two fields straight in (no reflection per call; FillStreams calls this for every part of every cell it rebuilds)
        static bool Prefix(Array ___Parts, int ___NumParts)
        {
            if (___Parts == null || ___NumParts < ___Parts.Length) return true;
            Skipped++;
            if (!_said) { _said = true; Plugin.Log("foliage guard: a voxel cell passed the game's 32 foliage parts for one material; extra parts skipped (was a crash)"); }
            return false;
        }
    }
}
