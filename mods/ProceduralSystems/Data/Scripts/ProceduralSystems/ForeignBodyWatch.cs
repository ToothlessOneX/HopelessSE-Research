using System;
using System.Collections.Generic;

namespace ProceduralSystems
{
    /// <summary>
    /// THE SHARED, THROTTLED ANSWER TO "WHAT ELSE IS OUT THERE".
    ///
    /// WHY THE MAP CANNOT JUST READ THE LAYOUT
    ///
    /// SystemLayout.ForeignBodies is a decision, not an observation. It is
    /// written ONCE, at first generation, and deliberately never revised: it
    /// records what was in the world when the generator laid the system out,
    /// which is what makes a body's displacement explainable years later. Two
    /// consequences follow, and both of them are wrong things for a screen to
    /// draw:
    ///
    ///   * A planet that arrived AFTER generation is not in it. That is the
    ///     ordinary case for Real Solar Systems, which builds its bodies during
    ///     load in whatever order the game happens to start the mods in.
    ///   * A planet that has since been deleted is still in it.
    ///
    /// An LCD is an instrument. It has to show what is there now, so it asks.
    ///
    /// WHY THE ASKING LIVES HERE AND NOT IN THE SCREEN
    ///
    /// Because a station can have four map screens and a ship can have a dozen,
    /// and every one of them draws six times a second. Enumerating every entity
    /// in the world per screen per frame is the kind of cost that does not show
    /// up in testing and does show up in a subscriber's report about a stutter.
    /// One scan, cached, shared by every screen on the machine.
    ///
    /// THE CLOCK IS PASSED IN. Nothing in this file names a game type, so the
    /// throttle -- the part that would silently rot into either a stutter or a
    /// map that never updates -- can be tested offline against a fake clock.
    /// The screens hand it the session's play time.
    ///
    /// ORDER IS FORCED. The scan enumerates a HashSet, whose order is not
    /// stable between calls. Left alone, body 3 could be body 5 on the next
    /// scan, and anything the player had selected would appear to jump to a
    /// different world on its own. Sorting by entity id costs nothing and makes
    /// the position of a body in this list mean something between scans.
    /// </summary>
    public static class ForeignBodyWatch
    {
        /// <summary>
        /// How often the world is re-examined.
        ///
        /// Ten seconds because planets appearing is a LOAD-TIME event, not a
        /// gameplay one: Real Solar Systems creates its bodies while the world
        /// starts, and after that the answer changes when somebody adds a mod
        /// or deletes a planet in the editor. Ten seconds is invisible to a
        /// player and roughly a thousandth of the work of scanning per frame.
        /// </summary>
        public const double IntervalSeconds = 10.0;

        private static readonly List<ForeignBodySpec> Empty = new List<ForeignBodySpec>();

        private static List<ForeignBodySpec> _cached = Empty;
        private static double _lastScan;
        private static bool _everScanned;
        private static int _knownVersion = int.MinValue;

        /// <summary>
        /// How many scans have actually run. For tests, and for anyone
        /// wondering whether the throttle is doing its job.
        /// </summary>
        public static int ScanCount { get; private set; }

        /// <summary>
        /// The foreign bodies as of the last scan, scanning first if the cache
        /// is stale.
        ///
        /// NEVER NULL, and never to be mutated by a caller: every screen on the
        /// machine is handed this same list.
        ///
        /// <paramref name="layoutVersion"/> forces a scan when it changes.
        /// A reseed replaces the layout wholesale, so which planets count as
        /// ours changes with it, and a cache built against the old layout would
        /// report our own new worlds as somebody else's until the timer came
        /// round.
        /// </summary>
        public static List<ForeignBodySpec> Poll(SystemLayout layout, int layoutVersion,
                                                 double nowSeconds)
        {
            bool due = !_everScanned
                    || layoutVersion != _knownVersion
                    || nowSeconds - _lastScan >= IntervalSeconds
                    // Play time runs backwards when a world is left and another
                    // loaded. Without this the cache from the previous world
                    // would be held until its clock was caught up with.
                    || nowSeconds < _lastScan;

            if (!due) return _cached;

            _everScanned = true;
            _lastScan = nowSeconds;
            _knownVersion = layoutVersion;
            ScanCount++;

            List<ForeignBodySpec> found = ExistingWorlds.Scan(layout, null, false);
            if (found == null) found = new List<ForeignBodySpec>();
            found.Sort(CompareByEntityId);

            _cached = found;
            return _cached;
        }

        private static int CompareByEntityId(ForeignBodySpec a, ForeignBodySpec b)
        {
            if (a == null) return b == null ? 0 : 1;
            if (b == null) return -1;
            return a.EntityId.CompareTo(b.EntityId);
        }

        /// <summary>
        /// Where a body with this entity id sits in the current list, or -1.
        ///
        /// Selection is held by ID rather than by position for the reason the
        /// sort above only half solves: a body arriving or being deleted shifts
        /// every index after it. Anchoring on the id means a planet the player
        /// picked stays picked, and one that has been deleted deselects rather
        /// than handing the panel its neighbour.
        /// </summary>
        public static int IndexOf(List<ForeignBodySpec> bodies, long entityId)
        {
            if (bodies == null || entityId == 0) return -1;
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i] != null && bodies[i].EntityId == entityId) return i;
            return -1;
        }

        /// <summary>
        /// Session unload. A cache surviving into the next world would have that
        /// world's screens drawing the last one's planets for up to ten seconds.
        /// </summary>
        public static void Clear()
        {
            _cached = Empty;
            _everScanned = false;
            _lastScan = 0.0;
            _knownVersion = int.MinValue;
            ScanCount = 0;
        }
    }
}
