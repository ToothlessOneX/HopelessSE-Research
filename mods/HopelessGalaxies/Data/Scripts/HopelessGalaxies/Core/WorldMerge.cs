// BODIES THE WORLD SUPPLIED, MERGED WITH BODIES WE SEEDED.
//
// WHY THIS EXISTS. The map is handed one flat `List<Body>` and everything downstream addresses a
// body by its INDEX in that list -- including the player's discovery record, which persists those
// indices to disk. When ProcSys v2 runs this map, the list has to hold three different kinds of
// body at once:
//
//   AUTHORED -- v2's hand-built main system. People have bases on these.
//   FOREIGN  -- planets another mod placed (Real Solar Systems, an editor build). v2's whole
//               compatibility layer exists for these.
//   SEEDED   -- the optional exterior galaxy, when the player switches it on.
//
// *** THE ORDERING IS A CORRECTNESS REQUIREMENT, NOT A STYLE CHOICE. ***
//
// Supplied bodies are emitted FIRST, at indices 0..n-1, and the seeded exterior is appended after
// them. So turning the exterior galaxy on or off CANNOT renumber the authored or foreign bodies.
//
// Get that backwards and the failure is silent and nasty: a player with "B7" in their discovery
// file toggles the exterior, every index shifts, and B7 now names a different world. The map
// would light up the wrong planet and nothing would error. `Discovery.FromLines` already refuses
// a record from a different galaxy line for exactly this reason -- it drops out-of-range entries
// rather than clamping them -- but it cannot catch a shift that stays IN range. Only stable
// ordering can.
//
// WHAT `Graft` MEANS HERE, AND WHAT IT MUST NOT MEAN.
//
// *** CORRECTED 2026-10-05. Owner: "the heightmap in the main system can not stand down" /
// *** "that goes against my promise." He is right and my first version of this comment was wrong.
//
// I had quoted v3's own description of `Graft` -- "the heightmap claim stands down so the author's
// own maps are used ... and the prebake does not waste a thread generating terrain nobody will
// read" -- and called that precisely what a v2 planet needs. It is not. That sentence describes
// the PLUGIN, where a graft was a Keen definition whose terrain v3 had no way to read. In the mod
// the situation is reversed, and measured:
//
//   * `MapGlobes.Make()` charts a body from `new Terrain(b.Seed, ...)` -- PURE SEED NOISE. So
//     `MapGlobes.For`'s early return on `Graft != null` is correct GIVEN that function: charting
//     a hand-built world from a seed would draw the wrong planet.
//   * But this tree's `Heightmaps.cs` is NOT v3's. Its header: "the planet's OWN heightmap, read
//     out of the live planet", via `MyPlanet.GetClosestSurfacePointLocal` -- "the same data the
//     terrain is built from, for a Keen planet and a modded one alike".
//   * `Globe.BuildFromHeightmap(ushort[][] faces, ...)` exists for exactly that input.
//   * **Nothing calls either of them.** Measured: zero references to `Heightmaps.Begin`,
//     `Heightmaps.Step`, `Heightmaps.BuildNow` or `Globe.BuildFromHeightmap` in the whole tree.
//     The live-planet path was built and never wired up.
//   * And `MapGround.cs` is a port of **v2's own `Galaxy/ReliefLayer.cs`**, which already builds
//     its chart from `GetClosestSurfacePointGlobal`. So v2's shipped map ALREADY shows real ground.
//
// So a map that refused to chart the main system would be a REGRESSION against what v2 ships
// today, which is the promise. The heightmap does not stand down.
//
// THEREFORE: `Graft != null` means "DO NOT INVENT THIS BODY'S TERRAIN FROM A SEED". It does not
// mean "do not draw it". A grafted body is charted from the live planet, which is better data
// than a seed, not worse. The routing fix lives in `GraftGlobes.cs`.
//
// RULE: when porting a tag between two codebases, re-derive what reads it in the TARGET. The
// same field name meant "no readable terrain exists" in one and "the real terrain is readable"
// in the other, and I carried the first meaning across on the strength of a comment.
//
// SO A SUPPLIED BODY WITH NO SUBTYPE IS REFUSED. Without one, `Graft` would be null, the body
// would read as procedural, and the map would chart someone's hand-built world from a seed. That
// is the modded-world bug in its purest form, so it fails loudly here instead.
//
// PLAIN VALUES IN, NO MOD OR GAME TYPES. This file is ProcSys3.Core. The mod-side adapter reads
// v2's `SystemLayout` and the live `MyPlanet` entities and fills `SuppliedBody`; Core never learns
// that either exists. Core having no references outward is why this code ported to a mod at all,
// and it is also what makes this file testable without the game.

using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    /// <summary>
    /// One body the world already contains, described in plain numbers.
    /// Filled by the mod-side adapter from v2's layout or from a live planet entity.
    /// </summary>
    public struct SuppliedBody
    {
        /// <summary>Shown on the map. Falls back to the subtype if empty.</summary>
        public string Name;

        /// <summary>
        /// The planet generator subtype that actually defines this world. REQUIRED -- it becomes
        /// `Body.Graft`, which is what stops the seed from charting it.
        /// </summary>
        public string Subtype;

        /// <summary>Metres, world space -- the body's centre.</summary>
        public double X, Y, Z;

        /// <summary>
        /// RADIUS in metres. Note that ProcSys v2 talks in DIAMETER (`Size`), so an adapter
        /// reading a v2 `PlanetSpec` must halve it. The unit is in this field's name on purpose.
        /// </summary>
        public double RadiusM;

        /// <summary>Which system it belongs to. 0 is the authored main system by convention.</summary>
        public int System;

        public bool IsMoon;

        /// <summary>Index WITHIN the supplied list of the planet this moon orbits, or -1.</summary>
        public int ParentSupplied;

        /// <summary>Orbit radius in AU, for the panels. 0 if unknown.</summary>
        public double OrbitAu;

        /// <summary>Its star's luminosity, for the climate readout. 0 if unknown.</summary>
        public double Luminosity;

        /// <summary>Its star's class, 0..5 = M K G F A B.</summary>
        public int StarClass;

        /// <summary>Stable per-body seed, for anything that wants one. 0 is fine.</summary>
        public ulong Seed;
    }

    public static class WorldMerge
    {
        /// <summary>
        /// Build the map's body list: supplied bodies first, seeded exterior appended.
        /// </summary>
        /// <param name="supplied">authored and foreign bodies; may be null or empty</param>
        /// <param name="exterior">seeded bodies from Catalogue.Build, or null when the exterior is off</param>
        /// <param name="preKnown">
        /// OUT: the indices to hand to `Discovery.MarkPreKnownBody`. Every supplied body, because
        /// the world is showing it to the player whether or not they have been there.
        /// </param>
        public static List<Body> Merge(IList<SuppliedBody> supplied,
                                       IList<Body> exterior,
                                       out List<int> preKnown)
        {
            int ns = supplied == null ? 0 : supplied.Count;
            int ne = exterior == null ? 0 : exterior.Count;

            var list = new List<Body>(ns + ne);
            preKnown = new List<int>(ns);

            // ---- supplied first, so their indices never move ----
            for (int i = 0; i < ns; i++)
            {
                var s = supplied[i];

                if (string.IsNullOrEmpty(s.Subtype))
                    throw new ArgumentException(
                        "supplied body " + i + " (" + (s.Name ?? "unnamed") + ") has no Subtype, so"
                        + " its Graft would be null and the map would chart a hand-built world from"
                        + " a seed. The adapter must supply the generator subtype.");

                if (!(s.RadiusM > 0.0))
                    throw new ArgumentException(
                        "supplied body " + i + " (" + (s.Name ?? "unnamed") + ") has radius "
                        + s.RadiusM.ToString("0.###") + ". Remember v2 stores DIAMETER in `Size`;"
                        + " an adapter must halve it.");

                var b = new Body();
                b.Seed       = s.Seed;
                b.System     = s.System;
                b.Index      = i;
                b.X          = s.X; b.Y = s.Y; b.Z = s.Z;
                b.Radius     = s.RadiusM;
                b.Gravity    = Catalogue.GravityFor(s.RadiusM);
                b.OrbitAu    = s.OrbitAu;
                b.Luminosity = s.Luminosity;
                b.StarClass  = s.StarClass;
                b.IsMoon     = s.IsMoon;
                b.Name       = string.IsNullOrEmpty(s.Name) ? s.Subtype : s.Name;

                // A moon's parent is given relative to the supplied list, and the supplied list
                // starts at 0 here, so it carries straight over. Out-of-range is dropped to -1
                // rather than trusted: a bad parent index would walk off the list downstream.
                b.Parent = (s.ParentSupplied >= 0 && s.ParentSupplied < ns) ? s.ParentSupplied : -1;

                // THE TAG. Non-null means "not ours to chart".
                b.Graft = s.Subtype;

                list.Add(b);
                preKnown.Add(i);
            }

            // ---- then the seeded exterior, shifted past them ----
            for (int j = 0; j < ne; j++)
            {
                var e = exterior[j];
                int at = ns + j;
                e.Index = at;
                // The exterior's parent indices are relative to its own list.
                if (e.Parent >= 0) e.Parent = e.Parent + ns;
                list.Add(e);
            }

            return list;
        }

        /// <summary>
        /// Mark every supplied body as known-because-the-world-says-so.
        ///
        /// Separate from Merge so the caller can see both steps, and because this one touches the
        /// player's record object while Merge is pure. Nothing here is persisted -- see the note
        /// in Discovery about derived state.
        /// </summary>
        public static int MarkSupplied(Discovery found, IList<Body> merged, IList<int> preKnown)
        {
            if (found == null || merged == null || preKnown == null) return 0;
            int n = 0;
            for (int i = 0; i < preKnown.Count; i++)
            {
                int at = preKnown[i];
                if (at < 0 || at >= merged.Count) continue;
                if (found.MarkPreKnownBody(at, merged[at].System)) n++;
            }
            return n;
        }

        /// <summary>One line for the log, so a session says what it merged.</summary>
        public static string Report(IList<SuppliedBody> supplied, IList<Body> exterior)
        {
            int ns = supplied == null ? 0 : supplied.Count;
            int ne = exterior == null ? 0 : exterior.Count;
            return "world merge: " + ns + " supplied (authored or foreign, grafted, pre-known) + "
                 + ne + " seeded exterior = " + (ns + ne) + " bodies"
                 + (ne == 0 ? "  [exterior galaxy OFF]" : "");
        }
    }
}
