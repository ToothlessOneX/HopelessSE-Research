// WHAT THIS PLAYER HAS FOUND.
//
// The map shows all 125 stars from the start -- a star is visible across the
// galaxy -- but a system's planets, moons and types are unknown until someone
// has been there. That is the No Man's Sky rule, chosen 2026-09-21.
//
// PER PLAYER, PER WORLD. Each client keeps its own record in its own storage
// folder, so it needs no server and works the same in single player and
// multiplayer. A shared crew map would need the server to hold this; it can be
// added on top without changing the format.
//
// THE RECORD IS TEXT, one entry a line -- "S12" a system, "B345" a body (a
// catalogue index) -- so it can be read, merged or edited by hand, and a line
// this version does not understand is skipped rather than fatal.
//
// ---------------------------------------------------------------------------
//  PRE-KNOWN BODIES: THE THING THAT MAKES THIS WORK ON A MODDED WORLD
// ---------------------------------------------------------------------------
//
// Owner, 2026-10-05, on extending ProcSys v2 rather than replacing it:
//
//   "v3 also doesnt except modded worlds in the same way as v2. that will need to be figured
//    out. we can not break the functionality that made v2 sucessful."
//   "v3 was more about discovery than v2 ever was, but ... I still want that to carry over, but
//    just not the main star system."
//
// This class as written knows exactly one reason a body can be known: THE PLAYER WENT THERE.
// That is correct for a galaxy this code generated, and wrong for every world v2 actually ships
// into, because two other kinds of body exist there:
//
//   AUTHORED -- the hand-built main solar system. People already have bases on those planets.
//   Telling them Earth is "unexplored -- go there to see what orbits it" would be absurd.
//
//   FOREIGN -- planets another mod placed. Real Solar Systems, an editor build, anything.
//   v2's whole compatibility layer exists for these (ExistingWorlds, ForeignBodyWatch,
//   ModCompat). They are on screen, the player can fly to them, and the catalogue did not make
//   them.
//
// So "known" has two independent sources now, and the split matters:
//
//   m_systems / m_bodies           what the PLAYER found. Earned, and PERSISTED.
//   m_knownSystems / m_knownBodies known because the world says so. DERIVED, and NEVER
//                                  PERSISTED -- recomputed from the world on every load.
//
// *** WHY DERIVED STATE MUST NOT BE WRITTEN INTO THE PLAYER'S RECORD. ***
// The lazy version of this is to call AddBody() for every authored and foreign body at load.
// It would look identical for one session and then rot: the entries go into the save file, and
// if the player later REMOVES the other planet mod, their record still asserts they discovered
// bodies that no longer exist. Worse, the indices are catalogue indices -- a different mod set
// means a different catalogue, and those stale numbers would light up the wrong stars, which is
// the exact failure FromLines already guards against for a record from another galaxy line.
//
// RULE: a fact derived from the current world is not a fact about the player. Keep them in
// separate sets and persist only the earned one.
//
// EVERY EXISTING CONSUMER IS ALREADY THE RIGHT SHAPE, which is why this is a small change:
// MapScript gates the galaxy view, the body panels, the globe tap and the "unexplored" message
// on HasSystem/HasBody, so answering those for pre-known bodies is the whole integration.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public sealed class Discovery
    {
        /// <summary>Found by the player. Earned, and persisted.</summary>
        readonly HashSet<int> m_systems = new HashSet<int>();
        readonly HashSet<int> m_bodies = new HashSet<int>();

        /// <summary>
        /// Known because the world contains it -- authored or placed by another mod. Derived from
        /// the world, never persisted, recomputed on every load. See the header.
        /// </summary>
        readonly HashSet<int> m_knownSystems = new HashSet<int>();
        readonly HashSet<int> m_knownBodies = new HashSet<int>();

        /// <summary>Bumped on every change, so a screen can tell it has something new to draw.</summary>
        public int Version { get; private set; }
        public bool Dirty { get; set; }

        /// <summary>Systems the PLAYER found. Meaning deliberately unchanged -- it feeds the
        /// "n of m systems discovered" readout, and a world handing you its own planets is not
        /// an achievement.</summary>
        public int SystemCount { get { return m_systems.Count; } }
        public int BodyCount { get { return m_bodies.Count; } }

        public int PreKnownSystemCount { get { return m_knownSystems.Count; } }
        public int PreKnownBodyCount { get { return m_knownBodies.Count; } }

        /// <summary>Everything the map may draw: found plus pre-known.</summary>
        public int VisibleSystemCount
        {
            get
            {
                int n = m_systems.Count;
                foreach (int s in m_knownSystems) if (!m_systems.Contains(s)) n++;
                return n;
            }
        }

        /// <summary>
        /// THE UNION, and the reason this change is small: every gate in the map already asks
        /// through here. An authored or foreign body answers yes without the player having gone.
        /// </summary>
        public bool HasSystem(int s) { return m_systems.Contains(s) || m_knownSystems.Contains(s); }
        public bool HasBody(int b) { return m_bodies.Contains(b) || m_knownBodies.Contains(b); }

        /// <summary>
        /// Known, but not by going there. Lets a panel say "charted by its author" instead of
        /// "visited" -- the map already distinguishes an authored world's ground from a seeded
        /// one, and this is the same distinction for the record.
        /// </summary>
        public bool IsPreKnownBody(int b) { return m_knownBodies.Contains(b) && !m_bodies.Contains(b); }
        public bool IsPreKnownSystem(int s) { return m_knownSystems.Contains(s) && !m_systems.Contains(s); }

        /// <summary>Did the PLAYER go there, as opposed to being handed it.</summary>
        public bool WasVisitedBody(int b) { return m_bodies.Contains(b); }

        /// <summary>
        /// Mark a body the world already contains -- authored, or placed by another mod.
        /// Idempotent, and never dirties the save, because this is not the player's record.
        /// </summary>
        public bool MarkPreKnownBody(int b, int system)
        {
            bool changed = false;
            if (b >= 0 && m_knownBodies.Add(b)) changed = true;
            if (system >= 0 && m_knownSystems.Add(system)) changed = true;
            if (changed) Version++;          // the screen must redraw; Dirty stays as it was
            return changed;
        }

        /// <summary>A system whose contents the world supplies, with no body named yet.</summary>
        public bool MarkPreKnownSystem(int s)
        {
            if (s < 0 || !m_knownSystems.Add(s)) return false;
            Version++;
            return true;
        }

        /// <summary>
        /// Drop every derived entry, before recomputing them from the world. Does NOT touch what
        /// the player found, and does NOT set Dirty -- nothing persisted has changed.
        /// </summary>
        public void ClearPreKnown()
        {
            if (m_knownSystems.Count == 0 && m_knownBodies.Count == 0) return;
            m_knownSystems.Clear(); m_knownBodies.Clear();
            Version++;
        }

        /// <summary>Record a system. True if it was new.</summary>
        public bool AddSystem(int s)
        {
            if (s < 0 || !m_systems.Add(s)) return false;
            Version++; Dirty = true; return true;
        }

        /// <summary>Record a body -- and its system, which you cannot reach a body without.</summary>
        public bool AddBody(int b, int system)
        {
            bool changed = false;
            if (b >= 0 && m_bodies.Add(b)) changed = true;
            if (system >= 0 && m_systems.Add(system)) changed = true;
            if (changed) { Version++; Dirty = true; }
            return changed;
        }

        /// <summary>
        /// Every system the player may pick from a list: found plus pre-known. The authored main
        /// system has to appear here or it cannot be navigated to from the map.
        /// </summary>
        public IEnumerable<int> Systems
        {
            get
            {
                foreach (int s in m_systems) yield return s;
                foreach (int s in m_knownSystems) if (!m_systems.Contains(s)) yield return s;
            }
        }

        /// <summary>Only what the player earned. For a statistic that should mean that.</summary>
        public IEnumerable<int> VisitedSystems { get { return m_systems; } }

        /// <summary>
        /// Forget what the player found. Pre-known entries are NOT cleared here: they describe the
        /// world, not the player, and MapHost calls this on session start before the world has
        /// been read. Use ClearPreKnown for those.
        /// </summary>
        public void Clear() { m_systems.Clear(); m_bodies.Clear(); Version++; Dirty = true; }

        /// <summary>
        /// Lines to write. Sorted, so the file diffs cleanly.
        ///
        /// ONLY WHAT THE PLAYER FOUND. Pre-known entries are deliberately absent -- see the
        /// header. Writing them would put another mod's body indices into this player's permanent
        /// record, where they would outlive the mod that justified them.
        /// </summary>
        public string[] ToLines()
        {
            var s = new List<int>(m_systems); s.Sort();
            var b = new List<int>(m_bodies); b.Sort();
            var lines = new List<string>(s.Count + b.Count + 1);
            lines.Add("# HopelessGalaxies discoveries: S = star system, B = body (catalogue index)");
            foreach (int i in s) lines.Add("S" + i);
            foreach (int i in b) lines.Add("B" + i);
            return lines.ToArray();
        }

        /// <summary>
        /// Read lines back. Entries outside the galaxy are dropped, not clamped:
        /// a record from a different galaxy line must not light up the wrong stars.
        /// Returns how many lines were skipped.
        /// </summary>
        public int FromLines(IEnumerable<string> lines, int systems, int bodies)
        {
            // Pre-known entries are NOT cleared: they come from the world, and the caller may
            // have established them already. Only the player's own record is replaced.
            m_systems.Clear(); m_bodies.Clear();
            int skipped = 0;
            if (lines != null)
                foreach (var raw in lines)
                {
                    string t = raw == null ? "" : raw.Trim();
                    if (t.Length == 0 || t[0] == '#') continue;
                    int n;
                    if (t.Length > 1 && (t[0] == 'S' || t[0] == 's') && int.TryParse(t.Substring(1), out n) && n >= 0 && n < systems)
                        m_systems.Add(n);
                    else if (t.Length > 1 && (t[0] == 'B' || t[0] == 'b') && int.TryParse(t.Substring(1), out n) && n >= 0 && n < bodies)
                        m_bodies.Add(n);
                    else skipped++;
                }
            Version++; Dirty = false;
            return skipped;
        }
    }
}
