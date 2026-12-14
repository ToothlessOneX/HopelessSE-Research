using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;

namespace ProceduralSystems
{
    /// <summary>
    /// Handles GPS sync for newly joined players.
    ///
    /// IMyPlayerCollection.PlayerJoined does not exist in the SE ModAPI --
    /// the event lives on internal types in Sandbox.Engine.Multiplayer which
    /// are not whitelisted. There is also no whitelisted delegate-based
    /// player-join event available to session mods.
    ///
    /// Instead we poll each tick for identities not yet in the synced set.
    /// With a 60-tick sync interval this means new players get markers within
    /// ~1 second of joining, which is imperceptible in practice. The overhead
    /// is one GetPlayers() call per interval, same as the existing GPS sync.
    ///
    /// The class exists as a named component so the join-detection logic is
    /// isolated and can be swapped out if Keen exposes a proper event later.
    /// Lifecycle: Register() / Unregister() are kept for API symmetry; they
    /// are no-ops here since there is no event to hook.
    /// </summary>
    public class PlayerJoinHandler
    {
        private readonly Func<SystemLayout> _getLayout;
        private readonly GpsManager _gps;
        /// <summary>
        /// Whether to name a recommended start in the welcome. Read at the
        /// moment of greeting, so a config edit and reload takes effect for
        /// the next player to join without anything else being touched.
        /// </summary>
        private Func<bool> _recommendStart = () => true;
        private readonly HashSet<long> _knownIdentities = new HashSet<long>();
        private readonly List<IMyPlayer> _buffer = new List<IMyPlayer>();
        private Action<ulong, string> _say;
        private bool _disposed;

        public PlayerJoinHandler(Func<SystemLayout> getLayout, GpsManager gps)
        {
            _getLayout = getLayout;
            _gps = gps;
        }

        /// <summary>
        /// How to speak to one player. Set after construction because the
        /// command handler that owns the reply path is built later in
        /// LoadData, and this component is built before it.
        /// </summary>
        public void SetMessenger(Action<ulong, string> say)
        {
            _say = say;
        }

        /// <summary>Gate for the recommended-start line; null means always.</summary>
        public void SetRecommendStart(Func<bool> recommendStart)
        {
            _recommendStart = recommendStart ?? (() => true);
        }

        /// <summary>No-op: kept for API symmetry with other lifecycle components.</summary>
        public void Register()
        {
            Log.Debug("PlayerJoinHandler ready (tick-based, no event hook available)");
        }

        /// <summary>No-op: kept for API symmetry.</summary>
        public void Unregister()
        {
            _disposed = true;
            _knownIdentities.Clear();
            _buffer.Clear();
        }

        /// <summary>
        /// Call once per sync interval from Session.UpdateBeforeSimulation.
        /// Detects identities not yet seen and triggers an immediate GPS sync.
        /// </summary>
        public void CheckForNewPlayers(SystemLayout layout, List<IMyPlayer> playersSnapshot = null)
        {
            if (_disposed || layout == null || _gps == null) return;

            bool ownBuffer = playersSnapshot == null;
            List<IMyPlayer> players = playersSnapshot;
            try
            {
                if (ownBuffer)
                {
                    _buffer.Clear();
                    MyAPIGateway.Players.GetPlayers(_buffer);
                    players = _buffer;
                }

                bool anyNew = false;
                foreach (var player in players)
                {
                    if (player == null || player.IdentityId == 0) continue;

                    // BOTS ARE NOT PLAYERS, and GetPlayers does not agree.
                    //
                    // Found in a subscriber's log from a long-played world:
                    // twenty identities appeared five at a time with blank
                    // names, and each was handed the full set of twenty-two
                    // system GPS markers. Four hundred and twenty markers were
                    // written for nobody. The world runs AiEnabled, Modular
                    // Encounters, Bot Spawner and Planet Creature Spawner, and
                    // every animal and NPC those mods create gets an identity
                    // that GetPlayers returns.
                    //
                    // It never showed up here because a world without bot mods
                    // never produces a second identity to get it wrong with.
                    //
                    // Welcome() already refused to greet them, on SteamUserId,
                    // so the bots were silently collecting markers while the
                    // chat greeting stayed correct -- which is why nothing
                    // looked wrong.
                    //
                    // _knownIdentities also grew without limit as bots spawned
                    // and died across a session. Filtering here fixes both.
                    if (IsBot(player)) continue;

                    if (_knownIdentities.Add(player.IdentityId))
                    {
                        // New identity -- forget so GpsManager does a full sync.
                        _gps.ForgetIdentity(player.IdentityId);
                        anyNew = true;
                        Log.Debug("New player detected: " + player.DisplayName +
                                  " (id=" + player.IdentityId + ")");
                        Welcome(player, layout);
                    }
                }

                if (anyNew) _gps.SyncAll(layout, players);
            }
            catch (Exception ex)
            {
                Log.Error("PlayerJoinHandler.CheckForNewPlayers threw", ex);
            }
            finally
            {
                if (ownBuffer) _buffer.Clear();
            }
        }

        /// <summary>
        /// Defers to GpsManager, deliberately.
        ///
        /// Both classes walk GetPlayers and both must agree about what a bot
        /// is. Two copies of that test would be two things to keep in step,
        /// and the cost of them disagreeing is markers written for identities
        /// one of them thinks are people.
        /// </summary>
        private static bool IsBot(IMyPlayer player)
        {
            return GpsManager.IsBot(player);
        }

        /// <summary>
        /// Say hello, once, to a player who has just appeared.
        ///
        /// Until this existed the mod never spoke first. Somebody could
        /// subscribe, load a world, watch two dozen planets and a full set of
        /// GPS markers appear, and have no way at all of discovering that
        /// fourteen chat commands existed -- the entire command surface was
        /// documented in a text file inside the mod folder, which is a place
        /// nobody looks. A generated system that you cannot ask questions
        /// about is a much smaller mod than this one actually is.
        ///
        /// TWO LINES, and no more. This fires while the player is arriving in
        /// a world, which is the worst possible moment to be shown a wall of
        /// text, and a mod that spams chat on join is a mod that gets
        /// uninstalled. It says what was made and where to find out more, and
        /// then it stops.
        /// </summary>
        private void Welcome(IMyPlayer player, SystemLayout layout)
        {
            if (_say == null || player == null || layout == null) return;
            if (player.SteamUserId == 0) return;

            // SERVER ONLY. The reply path sends over the network to anyone who
            // is not the local player, so a client running this would try to
            // greet everybody else on the server. Harmless while the protocol
            // was broken; not harmless now that it works.
            try
            {
                if (MyAPIGateway.Multiplayer != null && !MyAPIGateway.Multiplayer.IsServer)
                    return;
            }
            catch { return; }

            try
            {
                int moons = 0, exotic = 0;
                foreach (var p in layout.Planets)
                {
                    if (p == null) continue;
                    if (p.IsExotic) exotic++;
                    else if (p.IsMoon) moons++;
                }
                int primaries = layout.Planets.Count - moons - exotic;

                string what = primaries + " planets";
                if (moons > 0) what += ", " + moons + " moons";
                if (layout.Belts != null && layout.Belts.Count > 0)
                    what += ", " + layout.Belts.Count + " belt" +
                            (layout.Belts.Count == 1 ? "" : "s");
                if (layout.Star != null) what += ", a star";
                if (exotic > 0) what += ", and something at the centre you should not fly into";

                _say(player.SteamUserId,
                     "ProceduralSystems: this system is " + what + ", generated from seed " +
                     layout.Seed + ".");
                _say(player.SteamUserId,
                     "Type /procsys help for commands -- map, nearest, find <ore>, travel, water.");

                // Third line, only when asked for: where to start and why. Its
                // own try so a scoring fault cannot cost the two lines above.
                try
                {
                    if (_recommendStart())
                    {
                        string start = StartPicker.WelcomeLine(layout);
                        if (start != null) _say(player.SteamUserId, start);
                    }
                }
                catch (Exception ex) { Log.Error("Recommended-start line failed", ex); }
            }
            catch (Exception ex)
            {
                // A greeting is never worth an exception escaping into the
                // join path.
                Log.Error("Welcome message failed", ex);
            }
        }
    }
}
