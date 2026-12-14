using System;

namespace ProceduralSystems
{
    /// <summary>
    /// The one place a screen looks to find out what the system is.
    ///
    /// WHY THIS EXISTS AT ALL
    ///
    /// A text surface script is constructed by the game, per surface, whenever
    /// somebody points an LCD at it. It has no route back to the session
    /// component, it can be built before the session has generated anything,
    /// and on a client it can be built before the server has sent the layout
    /// down. Handing it a reference to Session would give it all three problems
    /// at once.
    ///
    /// So Session PUSHES here instead, and the screens PULL. A screen that
    /// starts early sees null and says so on the glass; the moment the layout
    /// arrives every screen picks it up on its next draw without being told.
    ///
    /// THREADING
    ///
    /// Both sides run on the main thread -- session updates and surface script
    /// draws are game-loop work, not background work -- so a plain field is
    /// correct here and a lock would be cargo. Version exists so a screen can
    /// notice a reseed cheaply, by comparing an int rather than walking the
    /// layout looking for differences.
    /// </summary>
    public static class SystemMapData
    {
        private static SystemLayout _layout;
        private static int _version;

        /// <summary>
        /// The layout this machine knows about, or null when there is not one
        /// yet. Null is a NORMAL state, not an error: a client that has just
        /// joined has not been sent the system yet.
        /// </summary>
        public static SystemLayout Layout { get { return _layout; } }

        /// <summary>
        /// Bumped on every publish. A screen that caches derived work keeps the
        /// version it built from and rebuilds when the two differ, which is the
        /// whole of its cache-invalidation logic.
        /// </summary>
        public static int Version { get { return _version; } }

        private static ValidatedConfig _config;

        /// <summary>
        /// The settings this world was generated with, or null.
        ///
        /// NULL ON A CLIENT, ALWAYS, and that is not a gap to be filled in
        /// later. The config is server-only by design -- clients never read or
        /// write it -- so a client genuinely does not know what MinPlanets is
        /// set to on the server it joined. Anything reading this has to say
        /// so rather than print a default and be quietly wrong for everybody
        /// whose operator changed one.
        /// </summary>
        public static ValidatedConfig Config { get { return _config; } }

        /// <summary>Server only, at load and after a reseed re-reads the file.</summary>
        public static void PublishConfig(ValidatedConfig config)
        {
            _config = config;
        }

        /// <summary>
        /// Told whenever the layout changes, for a screen that is BUILT once
        /// rather than drawn each time it is opened.
        ///
        /// The LCD map and the mission-screen manual both read Version when
        /// they draw, so they cannot go stale. The Rich HUD manual is different:
        /// its pages are handed to another mod's terminal at registration and
        /// then live there. Without this it would still be quoting the planet
        /// count of a system that was reseeded away an hour ago, and looking
        /// authoritative while doing it.
        ///
        /// An Action rather than a call, so the core keeps knowing nothing
        /// about Rich HUD -- the same inversion as ManualHook. Null unless the
        /// integration folder has set it, which it only does once Rich HUD
        /// Master has registered.
        /// </summary>
        public static Action LayoutChanged;

        private static void Announce()
        {
            Action handler = LayoutChanged;
            if (handler == null) return;

            // A screen that throws must not take the layout publish down with
            // it: everything else in the world depends on this having happened.
            try { handler(); }
            catch (Exception ex) { Log.Error("A layout-change listener threw", ex); }
        }

        /// <summary>Server or client, whenever the known layout changes.</summary>
        public static void Publish(SystemLayout layout)
        {
            _layout = layout;
            unchecked { _version++; }
            Announce();
        }

        /// <summary>
        /// Session unload. Screens outlive nothing, but a stale layout left in
        /// a static across a world change would be shown on the next world's
        /// LCDs before its own layout arrived -- briefly, and wrongly.
        /// </summary>
        public static void Clear()
        {
            _layout = null;
            _config = null;
            unchecked { _version++; }
            Announce();
        }
    }
}
