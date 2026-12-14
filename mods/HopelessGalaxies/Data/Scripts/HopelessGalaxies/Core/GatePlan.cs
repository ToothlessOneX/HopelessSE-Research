// WHICH PLANETS CARRY A GATE, WHERE ON THEM, AND WHAT EACH ONE'S 7TH GLYPH IS.
//
// Owner, 2026-10-22: "random planets within every system [have] their own gate that spawns on the planet";
// home planets too; about half of them, at least one per system; no gate in orbit.
//
//   * A planet gets a gate with PlanetChance (0.5), a moon with MoonChance (0.25), rolled on the body's own
//     stream. A system whose rolls all miss gets one anyway: on its largest planet.
//   * The SYSTEM'S MAIN GATE (what its 6-glyph address reaches) is the gated body with the smallest key. Keys
//     are per body and stable -- a generated body's seed, a home planet's entity id -- so the main gate does
//     not change when the body LIST is ordered differently on another load.
//   * Each gate's 7TH GLYPH is drawn from the 30 glyphs not in the system's address, on the body's stream,
//     redrawn on a clash in key order. So "system + 7th" names one planet's gate. That leaves 30 glyphs, so a
//     system has at most 30 gates (the first 30 in key order); without the cap the draw would never end.
//   * THE SITE is a latitude/longitude drawn on the sphere and kept within MaxLatitudeDeg of the equator
//     (no gates on the ice caps). It is a FIRST CHOICE only: the game checks the real ground when the planet
//     exists (land, not under water, flat enough) and walks to a nearby spot if it must.
//
// Pure: same seed and bodies in, same gates out. Nothing here touches terrain; a gate is a grid set on the
// ground, never a carve into it (owner's standing rule on terrain).
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public struct GateSite
    {
        public int System;
        public int Body;              // index in the galaxy's body list
        public ulong Key;             // the body's stable key
        public byte Suffix;           // the 7th glyph
        public bool Main;             // reached by the 6-glyph system address
        public double LatDeg, LonDeg; // first choice of site
        public GateAddress Address;   // 7 glyphs
    }

    public sealed class GatePlanSettings
    {
        public double PlanetChance = 0.5;
        public double MoonChance = 0.25;
        public double MaxLatitudeDeg = 60.0;
    }

    public static class GatePlan
    {
        /// <summary>A body's stable key: its seed (an entity id for a home planet), else its name and index.</summary>
        public static ulong KeyOf(Body b)
        {
            if (b.Seed != 0) return b.Seed;
            return SeedFactory.Derive(0x6A7EUL, b.Name ?? "", b.Index);
        }

        /// <param name="keyOf">the stable key of body i (its seed for generated bodies, entity id at home)</param>
        public static List<GateSite> Build(ulong galaxySeed, IList<Body> bodies, GateNetwork net, Func<int, ulong> keyOf, GatePlanSettings s = null)
        {
            s = s ?? new GatePlanSettings();
            var bySystem = new SortedDictionary<int, List<int>>();
            for (int i = 0; i < bodies.Count; i++)
            {
                int sys = bodies[i].System;
                if (sys < 0 || net.Of(sys) == null || !(bodies[i].Radius > 0)) continue;
                List<int> l; if (!bySystem.TryGetValue(sys, out l)) bySystem[sys] = l = new List<int>();
                l.Add(i);
            }
            var outList = new List<GateSite>();
            foreach (var kv in bySystem)
            {
                var members = kv.Value;
                members.Sort((p, q) => keyOf(p).CompareTo(keyOf(q)));       // key order, not list order
                var chosen = new List<int>();
                foreach (int i in members)
                {
                    var r = new DeterministicRandom(SeedFactory.Derive(galaxySeed ^ keyOf(i), "gate-roll"));
                    double chance = bodies[i].IsMoon ? s.MoonChance : s.PlanetChance;
                    if (r.NextDouble() < chance) chosen.Add(i);
                }
                if (chosen.Count == 0)
                {
                    int best = -1;
                    foreach (int i in members)
                        if (!bodies[i].IsMoon && (best < 0 || bodies[i].Radius > bodies[best].Radius)) best = i;
                    if (best < 0) foreach (int i in members) if (best < 0 || bodies[i].Radius > bodies[best].Radius) best = i;
                    if (best >= 0) chosen.Add(best);
                }
                // 30 glyphs are left for 7th glyphs once the system's six are taken: never more gates than that
                int cap = GateGlyphs.Count - GateAddress.Length;
                if (chosen.Count > cap) chosen.RemoveRange(cap, chosen.Count - cap);
                var sysAddr = net.Of(kv.Key);
                var taken = new bool[GateGlyphs.Count];
                for (int g = 0; g < sysAddr.Count; g++) taken[sysAddr[g]] = true;
                for (int c = 0; c < chosen.Count; c++)
                {
                    int i = chosen[c];
                    var r = new DeterministicRandom(SeedFactory.Derive(galaxySeed ^ keyOf(i), "gate-site"));
                    int suffix;
                    do suffix = r.NextInt(0, GateGlyphs.Count); while (taken[suffix]);
                    taken[suffix] = true;
                    // uniform on the sphere, folded into the allowed band
                    double lat = Math.Asin(r.NextDouble(-1, 1)) * 180.0 / Math.PI;
                    double lim = s.MaxLatitudeDeg;
                    if (Math.Abs(lat) > lim) lat = Math.Sign(lat) * (lim * (Math.Abs(lat) - lim) / (90.0 - lim));
                    double lon = r.NextDouble(-180.0, 180.0);
                    var g7 = new byte[GateAddress.Length + 1];
                    for (int g = 0; g < GateAddress.Length; g++) g7[g] = (byte)sysAddr[g];
                    g7[GateAddress.Length] = (byte)suffix;
                    outList.Add(new GateSite { System = kv.Key, Body = i, Key = keyOf(i), Suffix = (byte)suffix, Main = c == 0,
                                               LatDeg = lat, LonDeg = lon, Address = new GateAddress(g7) });
                }
            }
            return outList;
        }

        /// <summary>
        /// Is 7th glyph g usable in a system with address `sys`, given the glyphs `taken` by its planet gates and
        /// other built gates? Never one of the system's six, never one already taken.
        /// </summary>
        public static bool SuffixFree(GateAddress sys, int g, ICollection<int> taken)
        {
            if (sys == null || g < 0 || g >= GateGlyphs.Count) return false;
            for (int i = 0; i < GateAddress.Length && i < sys.Count; i++) if (sys[i] == g) return false;
            return !taken.Contains(g);
        }

        /// <summary>The lowest usable 7th glyph, or -1 when all 30 are taken.</summary>
        public static int FreeSuffix(GateAddress sys, ICollection<int> taken)
        {
            for (int g = 0; g < GateGlyphs.Count; g++) if (SuffixFree(sys, g, taken)) return g;
            return -1;
        }

        /// <summary>The gate a dialled address reaches: 6 glyphs = the system's main gate, 7 = that gate exactly.</summary>
        public static int Find(List<GateSite> sites, GateNetwork net, GateAddress a)
        {
            int sys = net.SystemOf(a);
            if (sys < 0) return -1;
            for (int k = 0; k < sites.Count; k++)
            {
                if (sites[k].System != sys) continue;
                if (a.Count == GateAddress.Length ? sites[k].Main : sites[k].Suffix == a[GateAddress.Length]) return k;
            }
            return -1;
        }
    }
}
