// 2026-11-06 EACH BODY IN ITS OWN LIQUID, AS HOPELESS WATERS DOES IT. Owner: "This needs to work on every planet in the base solar
// system that can support water just like the plug-in".
//
// MEASURED from the plugin's manifests (2026-11-06, Fathom's WaterManifest reader): EarthLike sea salt water + 2301 water lakes; Alien
// 3002 water lakes + 35 bloom lakes; Mars 37249 water lakes; Pertam 36034 water lakes; Titan a METHANE sea + 6022 water and 48
// methane lakes; Europa, Moon, Triton none. The plugin swims each body in its own density (Water/PlanetWater.cs Rho):
//   salt sea 1025 kg/m^3; water 1000; liquid methane 447 (NIST WebBook, 94 K, Titan's surface); bloom 1020 (20-35 psu at 25 C).
// Fathom maps them onto its own fluid table: the salt sea is Fathom's sea_water (1027 kg/m^3 at 277 K, 0.2% from the plugin's 1025),
// lakes fresh_water (1000), methane methane_titan (447, the plugin's number), the bloom bloom_water (1020, the plugin's number).
// No manifest (a planet the plugin has no file for): sea water, as Fathom always had.
using VRageMath;

namespace HopelessFathom
{
    public static class WaterLiquids
    {
        public const byte WaterKind = 0, MethaneKind = 1, BloomKind = 2;   // the manifest's liquid kinds (Waters Liquids)
        public static long Asks, MethaneAnswers, BloomAnswers;

        /// <summary>The liquid at a world point: the manifest body's (sea or lake) or, without one, sea water.</summary>
        public static Liquid At(Vector3D world)
        {
            Asks++;
            byte kind; bool salt;
            if (!KindAt(world, out kind, out salt)) return Liquid.Water;
            if (kind == MethaneKind) { MethaneAnswers++; return Liquid.Methane; }
            if (kind == BloomKind) { BloomAnswers++; return Liquid.Bloom; }
            return salt ? Liquid.Water : Liquid.Fresh;
        }

        /// <summary>The manifest's liquid kind at a world point and whether it is the salt sea; false without a manifest body there.</summary>
        public static bool KindAt(Vector3D world, out byte kind, out bool salt)
        {
            kind = WaterKind; salt = false;
            bool sea; int lake;
            if (!Lakes.ManifestBodyAt(world - PlanetWater.Centre, out sea, out lake)) return false;
            var m = Lakes.Manifest;
            if (sea) { kind = m.SeaKind; salt = m.SeaSalt != 0 && m.SeaKind == WaterKind; }
            else if (m.LakeKind != null && lake >= 0 && lake < m.LakeKind.Length) kind = m.LakeKind[lake];
            return true;
        }

        /// <summary>The liquid's freezing point, C (Waters Liquids / IceModel: salt sea -1.92, fresh 0, methane -182.48, bloom -1.5).</summary>
        public static double FreezeC(byte kind, bool salt)
        {
            if (kind == MethaneKind) return -182.48;
            if (kind == BloomKind) return -1.5;
            return salt ? -1.92 : 0.0;
        }

        public static string Report()
        {
            return "liquids: asks " + Asks + ", methane " + MethaneAnswers + ", bloom " + BloomAnswers;
        }
    }
}
