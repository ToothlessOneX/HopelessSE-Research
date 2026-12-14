// `Claim` LIFTED OUT OF THE PLUGIN'S Patches.cs, WHICH IS A HARMONY FILE.
//
// Config.cs needs this type; Patches.cs needs HarmonyLib. It is v3's own 7-field
// record of what a body was generated from, and it has no business being tied to
// the patch class that happened to share a file with it. Carried across verbatim
// so the plugin and the mod cannot drift on it; nothing else from Patches.cs is
// used by the map, and Harmony never enters this mod.
using HopelessGalaxies.Core;

namespace HopelessGalaxies.Map
{
    public class Claim
    {
        public ulong Seed;
        public int Resolution;            // 0 = derive from radius
        public int EffectiveResolution;
        public int MaxLevel;
        public double OrbitAu;      // where the body sits
        public double Luminosity;   // how bright its star is
        public Climate Climate;     // computed at claim time, never chosen
    }
}
