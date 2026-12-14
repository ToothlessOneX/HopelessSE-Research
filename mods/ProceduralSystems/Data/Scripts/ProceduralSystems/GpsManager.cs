using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// Owns every GPS marker this mod creates.
    ///
    /// The duplicate-marker bug that plagues system generators has three
    /// distinct causes, and all three have to be fixed together or the
    /// symptom persists:
    ///
    ///  1. TIMING. Markers get written during LoadData(), before any player
    ///     identity exists. AddGps against identityId 0 is silently dropped.
    ///     The mod "succeeds", the player sees nothing, and on the next load
    ///     it tries again -- so the count grows without ever being right.
    ///     Fixed here by never adding until we have a real identity, and by
    ///     retrying on a tick until one appears.
    ///
    ///  2. NO IDENTITY CHECK. Re-adding a marker that already exists creates a
    ///     second one; SE does not deduplicate for you. Fixed by reading the
    ///     player's existing list first and matching on our name prefix.
    ///
    ///  3. TEMPORARY MARKERS. IMyGps.DiscardAt defaults to a non-null value on
    ///     some construction paths, so markers evaporate after a while and the
    ///     retry logic re-adds them forever. Explicitly nulled here.
    ///
    /// Every marker we own is prefixed, so we can identify and clean up
    /// exactly our own markers and never touch a player's manual ones.
    /// </summary>
    public class GpsManager
    {
        public const string MarkerPrefix = "[SYS] ";

        /// <summary>Identities we have already fully synced, so we don't rescan every tick.</summary>
        private readonly HashSet<long> _syncedIdentities = new HashSet<long>();

        /// <summary>Per-identity theme override set by /procsys theme. Server only.</summary>
        private readonly Dictionary<long, GpsTheme> _themeOverrides = new Dictionary<long, GpsTheme>();
        private readonly Dictionary<long, Color>    _monoOverrides  = new Dictionary<long, Color>();

        /// <summary>
        /// Which marker categories each identity wants to see.
        ///
        /// A full system puts two dozen markers on the HUD permanently and
        /// there was no way to remove any of them -- not a filter, not a
        /// toggle, not even a way to turn the mod's markers off while keeping
        /// the mod. For a lot of people that is the difference between a
        /// navigation aid and a wall of text over the sky.
        /// </summary>
        private readonly Dictionary<long, MarkerKinds> _visibility =
            new Dictionary<long, MarkerKinds>();

        private MarkerKinds _defaultVisibility = MarkerKinds.All;

        /// <summary>Raised when a per-player preference changes, so it can be persisted.</summary>
        public Action OnPreferencesChanged;

        private GpsTheme _defaultTheme     = GpsTheme.Temperature;
        private Color    _defaultMonoColor = GpsThemeEngine.DefaultMonochromeColor;

        private readonly List<IMyPlayer> _playerBuffer = new List<IMyPlayer>();
        private bool _disposed;

        /// <summary>
        /// Apply the default theme from config. Called once after config is loaded.
        /// Forces a full resync so existing markers get recolored.
        /// </summary>
        public void SetDefaultTheme(GpsTheme theme, Color monoColor)
        {
            _defaultTheme     = theme;
            _defaultMonoColor = monoColor;
            _syncedIdentities.Clear(); // recolor everyone
            Log.Debug("Default GPS theme set to " + theme);
        }

        /// <summary>
        /// Override the theme for one identity (/procsys theme command).
        /// Clears their synced flag so markers are recolored on next tick.
        /// </summary>
        public void SetThemeForIdentity(long identityId, GpsTheme theme, Color monoColor)
        {
            _themeOverrides[identityId] = theme;
            _monoOverrides[identityId]  = monoColor;
            _syncedIdentities.Remove(identityId);
            if (OnPreferencesChanged != null) OnPreferencesChanged();
            Log.Debug("GPS theme for identity " + identityId + " set to " + theme);
        }

        /// <summary>
        /// Ensure every currently-connected player has exactly one marker per
        /// planet. Safe to call every tick; it no-ops for already-synced
        /// identities. Returns false if the GPS subsystem isn't ready yet, so
        /// the caller knows to try again.
        /// </summary>
        public bool SyncAll(SystemLayout layout, List<IMyPlayer> playersSnapshot = null)
        {
            if (_disposed || layout == null) return false;

            var gpsCollection = MyAPIGateway.Session?.GPS;
            if (gpsCollection == null) return false;

            bool ownBuffer = playersSnapshot == null;
            List<IMyPlayer> players = playersSnapshot;
            if (ownBuffer)
            {
                _playerBuffer.Clear();
                try
                {
                    MyAPIGateway.Players.GetPlayers(_playerBuffer);
                }
                catch (Exception ex)
                {
                    Log.Error("GetPlayers failed during GPS sync", ex);
                    return false;
                }
                players = _playerBuffer;
            }

            // On a CLIENT, only ever touch the local player's own list.
            //
            // GetPlayers returns everyone, and the server legitimately writes
            // markers for every identity. A client doing the same is writing
            // into other people's GPS lists, which is not its business and not
            // something the engine expects. This was unreachable while the
            // network protocol was broken -- clients never received a layout,
            // so this loop never ran with one -- and became live the moment
            // that was fixed.
            bool isServer = MyAPIGateway.Multiplayer == null
                            || MyAPIGateway.Multiplayer.IsServer;
            ulong localSteamId = 0;
            if (!isServer)
            {
                try { localSteamId = MyAPIGateway.Multiplayer.MyId; }
                catch { /* leave 0: nothing syncs, next tick tries again */ }
            }

            foreach (var player in players)
            {
                if (player == null) continue;

                // BOTS GET NOTHING, and this is the line that decides it.
                //
                // PlayerJoinHandler filters bots too, but it only decides WHEN
                // to sync. This loop is what actually writes, and it walks
                // every result GetPlayers returns -- so filtering there and not
                // here would have fixed the symptom in the log while leaving
                // the periodic sync free to do the same thing a moment later.
                //
                // From a subscriber's world running AiEnabled, Modular
                // Encounters, Bot Spawner and Planet Creature Spawner: twenty
                // nameless identities, twenty-two markers each, four hundred
                // and twenty GPS entries written into a save for nobody. Every
                // animal and NPC in that world was carrying a full set of
                // system markers.
                if (IsBot(player)) continue;

                if (!isServer && player.SteamUserId != localSteamId) continue;

                long identityId = player.IdentityId;

                // Identity 0 means the player object exists but the identity
                // has not been assigned yet. Skip -- we'll catch them next tick.
                if (identityId == 0) continue;
                if (_syncedIdentities.Contains(identityId)) continue;

                if (SyncIdentity(gpsCollection, identityId, layout, ThemeFor(identityId), MonoColorFor(identityId)))
                    _syncedIdentities.Add(identityId);
            }

            if (ownBuffer) _playerBuffer.Clear();
            return true;
        }

        /// <summary>
        /// Whether this identity belongs to something that can read a GPS list.
        ///
        /// Two tests, not one. IsBot is the honest question and is what the bot
        /// mods set. SteamUserId == 0 catches an identity attached to no Steam
        /// account whatever the spawning mod chose to flag.
        ///
        /// A throw counts as a bot. Bot mods tear identities down while the
        /// world runs, so the identities most likely to fail this read are
        /// exactly the ones that must not be served.
        /// </summary>
        internal static bool IsBot(IMyPlayer player)
        {
            try
            {
                return player.IsBot || player.SteamUserId == 0;
            }
            catch
            {
                return true;
            }
        }

        /// <summary>
        /// Reconcile one player's markers against the layout. Adds what's
        /// missing, removes our own stale ones, leaves everything else alone.
        /// </summary>
        private GpsTheme ThemeFor(long identityId)
        {
            GpsTheme t;
            return _themeOverrides.TryGetValue(identityId, out t) ? t : _defaultTheme;
        }

        private Color MonoColorFor(long identityId)
        {
            Color c;
            return _monoOverrides.TryGetValue(identityId, out c) ? c : _defaultMonoColor;
        }

        private static bool Shows(MarkerKinds kinds, MarkerKinds one)
        {
            return (kinds & one) != 0;
        }

        public MarkerKinds VisibilityFor(long identityId)
        {
            MarkerKinds k;
            return _visibility.TryGetValue(identityId, out k) ? k : _defaultVisibility;
        }

        public void SetDefaultVisibility(MarkerKinds kinds)
        {
            _defaultVisibility = kinds;
            _syncedIdentities.Clear();
        }

        /// <summary>
        /// Show or hide one category for one player.
        ///
        /// Hiding works by simply not listing those markers as "wanted": the
        /// sweep at the end of SyncIdentity already removes any marker of ours
        /// that nothing asked for. Nothing extra had to be built to delete
        /// them, which is why this is a small change rather than a large one.
        /// </summary>
        public void SetVisibility(long identityId, MarkerKinds kinds)
        {
            _visibility[identityId] = kinds;
            _syncedIdentities.Remove(identityId);
            if (OnPreferencesChanged != null) OnPreferencesChanged();
        }

        /// <summary>Every identity with a stored preference, for persistence.</summary>
        public IEnumerable<long> IdentitiesWithPreferences()
        {
            var ids = new HashSet<long>(_themeOverrides.Keys);
            foreach (long id in _visibility.Keys) ids.Add(id);
            return ids;
        }

        public bool TryGetPreference(long identityId, out GpsTheme theme,
                                     out Color mono, out MarkerKinds kinds)
        {
            bool any = _themeOverrides.ContainsKey(identityId) || _visibility.ContainsKey(identityId);
            theme = ThemeFor(identityId);
            mono = MonoColorFor(identityId);
            kinds = VisibilityFor(identityId);
            return any;
        }

        /// <summary>Restore a saved preference without re-triggering a save.</summary>
        public void RestorePreference(long identityId, GpsTheme theme, Color mono, MarkerKinds kinds)
        {
            _themeOverrides[identityId] = theme;
            _monoOverrides[identityId] = mono;
            _visibility[identityId] = kinds;
            _syncedIdentities.Remove(identityId);
        }

        private bool SyncIdentity(IMyGpsCollection gpsCollection, long identityId, SystemLayout layout, GpsTheme theme, Color monoColor)
        {
            try
            {
                List<IMyGps> existing = gpsCollection.GetGpsList(identityId);
                if (existing == null) return false;

                // Index our markers by name so lookups are O(1) and so we can
                // detect duplicates that a previous buggy run left behind.
                var ours = new Dictionary<string, List<IMyGps>>();
                foreach (var gps in existing)
                {
                    if (gps?.Name == null) continue;
                    if (!gps.Name.StartsWith(MarkerPrefix, StringComparison.Ordinal)) continue;

                    List<IMyGps> bucket;
                    if (!ours.TryGetValue(gps.Name, out bucket))
                    {
                        bucket = new List<IMyGps>();
                        ours[gps.Name] = bucket;
                    }
                    bucket.Add(gps);
                }

                var wanted = new HashSet<string>();

                // The star, if this world has one and it exists. Added before
                // the planets so it heads the marker list in the same order the
                // system reads outward.
                MarkerKinds kinds = VisibilityFor(identityId);

                // ONE MARKER PER STAR. A multi-system world has one star per
                // system, and a player who can see only the first has no way
                // to find the others -- they are the single most useful thing
                // to navigate toward in a system tens of thousands of
                // kilometres from anything else.
                //
                // Names are already unique per system: the generator dedupes
                // every body name across the world, so two stars cannot both
                // be "Primary" unless neither was named, and the fallback
                // below numbers those.
                if (Shows(kinds, MarkerKinds.Star))
                {
                    layout.NormaliseStars();

                    for (int si = 0; si < layout.Stars.Count; si++)
                    {
                        StarSpec star = layout.Stars[si];
                        if (star == null || !star.Spawned) continue;

                        string label = star.Name;
                        if (string.IsNullOrEmpty(label))
                            label = layout.Stars.Count > 1
                                ? "Primary " + (si + 1)
                                : "Primary";

                        string sname = MarkerPrefix + label + " (star)";
                        wanted.Add(sname);

                        List<IMyGps> sbucket;
                        if (ours.TryGetValue(sname, out sbucket) && sbucket.Count > 0)
                        {
                            for (int i = 1; i < sbucket.Count; i++)
                                SafeRemove(gpsCollection, identityId, sbucket[i]);
                        }
                        else
                        {
                            AddStarMarker(gpsCollection, identityId, sname, star);
                        }
                    }
                }

                // Belts and rings get a marker at their centre once complete.
                if (layout.Belts != null && Shows(kinds, MarkerKinds.Belts))
                {
                    foreach (var belt in layout.Belts)
                    {
                        if (belt == null || !belt.Spawned || belt.Name == null) continue;
                        string bname = MarkerPrefix + belt.Name;
                        wanted.Add(bname);
                        List<IMyGps> bbucket;
                        if (ours.TryGetValue(bname, out bbucket) && bbucket.Count > 0)
                        {
                            for (int i = 1; i < bbucket.Count; i++)
                                SafeRemove(gpsCollection, identityId, bbucket[i]);
                            continue;
                        }
                        AddBeltMarker(gpsCollection, identityId, bname, belt);
                    }
                }

                // Captured asteroids.
                //
                // NO NEW MarkerKinds FLAG, on purpose. Adding one would change
                // the value of MarkerKinds.All from 15 to 31, and that number
                // is stored per identity in the GPS preferences -- every player
                // who had ever set a visibility would silently be reading an
                // old bitfield against new meanings. A captured moon is a moon
                // and a binary is asteroid material, so the two flags that
                // already exist say the right thing.
                if (layout.Asteroids != null)
                {
                    foreach (var rock in layout.Asteroids)
                    {
                        if (rock == null || !rock.Spawned || rock.EntityId == 0) continue;
                        if (string.IsNullOrEmpty(rock.Name)) continue;

                        MarkerKinds need = rock.IsMoon ? MarkerKinds.Moons : MarkerKinds.Belts;
                        if (!Shows(kinds, need)) continue;

                        string rname = MarkerPrefix + rock.Name;
                        wanted.Add(rname);
                        List<IMyGps> rbucket;
                        if (ours.TryGetValue(rname, out rbucket) && rbucket.Count > 0)
                        {
                            for (int i = 1; i < rbucket.Count; i++)
                                SafeRemove(gpsCollection, identityId, rbucket[i]);
                            continue;
                        }
                        AddAsteroidMarker(gpsCollection, identityId, rname, rock);
                    }
                }

                foreach (var planet in layout.Planets)
                {
                    if (planet?.Name == null) continue;
                    if (!planet.Spawned) continue; // don't advertise what isn't there

                    // A black hole marker is a hazard warning, not decoration,
                    // and it stays whatever else is switched off. Somebody who
                    // hid their markers to clean up the HUD has not asked to
                    // stop being told where the thing that kills them is.
                    if (!planet.IsExotic)
                    {
                        if (planet.IsMoon && !Shows(kinds, MarkerKinds.Moons)) continue;
                        if (!planet.IsMoon && !Shows(kinds, MarkerKinds.Planets)) continue;
                    }

                    string markerName = MarkerPrefix + planet.Name;
                    wanted.Add(markerName);

                    List<IMyGps> bucket;
                    if (ours.TryGetValue(markerName, out bucket) && bucket.Count > 0)
                    {
                        // Already present. Purge any extras a previous run
                        // created -- this is the self-healing path for saves
                        // that already accumulated duplicates.
                        for (int i = 1; i < bucket.Count; i++)
                            SafeRemove(gpsCollection, identityId, bucket[i]);

                        // Then bring the survivor up to date rather than
                        // assuming a matching name means a correct marker.
                        UpdateMarker(gpsCollection, identityId, bucket[0], planet,
                                     layout, theme, monoColor);
                        continue;
                    }

                    AddMarker(gpsCollection, identityId, markerName, planet, layout, theme, monoColor);
                }

                // Remove our markers that no longer correspond to anything --
                // e.g. after a seed change. Scoped to MarkerPrefix, so a
                // player's own GPS entries are never touched.
                foreach (var kv in ours)
                {
                    if (wanted.Contains(kv.Key)) continue;
                    foreach (var stale in kv.Value)
                        SafeRemove(gpsCollection, identityId, stale);
                }

                return true;
            }
            catch (Exception ex)
            {
                Log.Error("GPS sync failed for identity " + identityId, ex);
                return false;
            }
        }

        /// <summary>
        /// Hazard colour for an exotic body. Deliberately outside every theme:
        /// the whole value of a marker that means "this will kill you" is that
        /// it does not blend into the ramp, and a player who has switched to
        /// the monochrome theme has asked for a readable map, not for the black
        /// hole to look like everything else.
        /// </summary>
        private static readonly Color ExoticColor = new Color(190, 60, 255);

        private Color GetPlanetColor(PlanetSpec planet, SystemLayout layout, GpsTheme theme, Color monoColor)
        {
            if (planet.IsExotic) return ExoticColor;

            // Determine orbit index among primaries only. Exotic bodies are
            // excluded: counting the black hole as the innermost "planet" would
            // shift the whole temperature ramp one step colder.
            int orbitIndex = 0;
            int totalPrimaries = 0;
            for (int i = 0; i < layout.Planets.Count; i++)
            {
                var p = layout.Planets[i];
                if (p == null || p.IsMoon || p.IsExotic) continue;
                if (p == planet) orbitIndex = totalPrimaries;
                totalPrimaries++;
            }
            return GpsThemeEngine.ColorForPlanet(theme, orbitIndex, totalPrimaries,
                                                  planet.Generator ?? "", monoColor);
        }

        /// <summary>The colour this body's marker should be, moons included.</summary>
        private Color MarkerColor(PlanetSpec planet, SystemLayout layout,
                                  GpsTheme theme, Color monoColor)
        {
            if (planet.IsMoon && planet.ParentIndex >= 0 &&
                planet.ParentIndex < layout.Planets.Count)
            {
                Color parentColor = GetPlanetColor(layout.Planets[planet.ParentIndex],
                                                   layout, theme, monoColor);
                return GpsThemeEngine.ColorForMoon(theme, parentColor);
            }
            return GetPlanetColor(planet, layout, theme, monoColor);
        }

        /// <summary>The description this body's marker should carry.</summary>
        private static string MarkerDescription(PlanetSpec planet)
        {
            string kind = planet.IsExotic ? "SINGULARITY"
                        : planet.IsMoon ? "Moon" : "Planet";
            string description =
                kind + " -- " + planet.Generator + ", " +
                (planet.Size / 1000f).ToString("0") + "km across" +
                PlanetGeometry.SurveyLine(planet.Generator);

            if (planet.IsExotic)
                description += ". Do not approach under thrust you cannot reverse.";
            return description;
        }

        /// <summary>
        /// Bring an existing marker up to date, and say whether anything moved.
        ///
        /// A marker used to be matched by NAME and then left completely alone,
        /// which quietly made two features inert. Switching theme cleared the
        /// synced set, the sync ran again, saw the name already present, and
        /// skipped it -- so /procsys theme reported success and changed
        /// nothing, for ever, because GPS entries persist in the save. The same
        /// silence hid a body whose measured centre arrived after its marker
        /// did, leaving the marker pointing at empty space.
        ///
        /// Only writes when a value actually differs: ModifyGps on every body
        /// every sync would churn each player's GPS list continuously.
        /// </summary>
        private bool UpdateMarker(IMyGpsCollection gpsCollection, long identityId, IMyGps gps,
                                  PlanetSpec planet, SystemLayout layout,
                                  GpsTheme theme, Color monoColor)
        {
            try
            {
                Vector3D coords = planet.GetCenter();
                string description = MarkerDescription(planet);
                Color color = MarkerColor(planet, layout, theme, monoColor);

                bool moved = Vector3D.DistanceSquared(gps.Coords, coords) > 1.0;
                Color was = gps.GPSColor;
                // Component-wise: the stub used for offline builds does not
                // define Color's equality operators, and R/G/B is what the
                // comparison means anyway.
                bool recoloured = was.R != color.R || was.G != color.G || was.B != color.B;
                bool relabelled = gps.Description != description;
                if (!moved && !recoloured && !relabelled) return false;

                gps.Coords = coords;
                gps.Description = description;
                gps.GPSColor = color;
                gpsCollection.ModifyGps(identityId, gps);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Failed updating GPS for " + planet.Name, ex);
                return false;
            }
        }

        private void AddMarker(IMyGpsCollection gpsCollection, long identityId, string name,
                               PlanetSpec planet, SystemLayout layout, GpsTheme theme, Color monoColor)
        {
            try
            {
                // Use the measured centre when we have one. Position is the
                // requested orbit point, which SpawnPlanet consumes as a min
                // corner -- marking that put every marker half a diameter off
                // to the side of its planet.
                Vector3D coords = planet.GetCenter();

                // A marker list that only says name and size is a phone book.
                // Adding gravity, air and surface ice turns it into something
                // you plan a route around.
                string kind = planet.IsExotic ? "SINGULARITY"
                            : planet.IsMoon ? "Moon" : "Planet";
                string description =
                    kind + " -- " + planet.Generator + ", " +
                    (planet.Size / 1000f).ToString("0") + "km across" +
                    PlanetGeometry.SurveyLine(planet.Generator);

                if (planet.IsExotic)
                    description += ". Do not approach under thrust you cannot reverse.";

                IMyGps gps = gpsCollection.Create(
                    name,
                    description,
                    coords,
                    true,      // showOnHud
                    false);    // temporary

                if (gps == null)
                {
                    Log.Error("GPS Create returned null for " + name);
                    return;
                }

                // Critical: without this the marker expires and the retry
                // path re-adds it on a loop.
                gps.DiscardAt = null;
                gps.GPSColor = MarkerColor(planet, layout, theme, monoColor);

                gpsCollection.AddGps(identityId, gps);
                Log.Debug("Added GPS " + name + " for identity " + identityId);
            }
            catch (Exception ex)
            {
                Log.Error("Failed adding GPS " + name, ex);
            }
        }

        /// <summary>
        /// Marker for the Real Stars star.
        ///
        /// Only ever added when Star.Spawned is true, which follows the same
        /// rule the planets do: never advertise something that is not there.
        /// On a world without Real Stars the star is never spawned, so this
        /// never runs and the marker list looks exactly as it did before.
        ///
        /// Coloured from the star's own colour rather than from the GPS theme.
        /// A star is not a destination to be ranked against the planets, and
        /// tinting it by orbit index would say something false about it.
        /// </summary>
        private void AddStarMarker(IMyGpsCollection gpsCollection, long identityId,
                                   string name, StarSpec star)
        {
            try
            {
                IMyGps gps = gpsCollection.Create(
                    name,
                    "Star -- class " + (star.SpectralClass ?? "?") + ", " +
                    (star.Radius / 1000f).ToString("0") + "km radius" +
                    (star.DamageRadius > 0f
                        ? ". Burns within " + (star.DamageRadius / 1000f).ToString("0") + "km."
                        : "."),
                    star.GetCenter(), true, false);

                if (gps == null)
                {
                    Log.Error("GPS Create returned null for " + name);
                    return;
                }

                gps.DiscardAt = null;
                gps.GPSColor = star.GetGpsColor();
                gpsCollection.AddGps(identityId, gps);
                Log.Debug("Added star GPS " + name + " for identity " + identityId);
            }
            catch (Exception ex)
            {
                Log.Error("Failed adding star GPS " + name, ex);
            }
        }

        private void AddBeltMarker(IMyGpsCollection gpsCollection, long identityId,
                                   string name, BeltSpec belt)
        {
            try
            {
                // Marker sits on the annulus rather than at its centre: the
                // centre of a belt is empty space, and of a ring is the planet.
                double mid = (belt.InnerRadius + belt.OuterRadius) * 0.5;
                var local = new Vector3D(mid, 0, 0);
                local = Vector3D.Transform(local, MatrixD.CreateRotationX(belt.Inclination));
                local = Vector3D.Transform(local, MatrixD.CreateRotationY(belt.PlaneYaw));
                Vector3D coords = belt.Centre.ToVector3D() + local;

                int ok = 0;
                if (belt.EntityIds != null)
                    foreach (long id in belt.EntityIds) if (id != 0) ok++;

                IMyGps gps = gpsCollection.Create(
                    name,
                    (belt.IsRing ? "Ring -- " : "Asteroid belt -- ") + ok + " asteroids, " +
                    ((belt.OuterRadius - belt.InnerRadius) / 1000.0).ToString("0") + "km wide",
                    coords, true, false);
                if (gps == null) return;
                gps.DiscardAt = null;
                gps.GPSColor = new Color(170, 165, 150);
                gpsCollection.AddGps(identityId, gps);
                Log.Debug("Added belt GPS " + name + " for identity " + identityId);
            }
            catch (Exception ex)
            {
                Log.Error("Failed adding belt GPS " + name, ex);
            }
        }

        private void AddAsteroidMarker(IMyGpsCollection gpsCollection, long identityId,
                                       string name, AsteroidSpec rock)
        {
            try
            {
                string what = rock.IsMoon        ? "Captured moon"
                            : rock.OrbitsAsteroid ? "Binary companion"
                                                  : "Binary asteroid";

                IMyGps gps = gpsCollection.Create(
                    name,
                    what + " -- " + (rock.Radius * 2f / 1000f).ToString("0.0") +
                    " km across, no gravity",
                    rock.GetCenter(), true, false);
                if (gps == null) return;
                gps.DiscardAt = null;

                // Warmer and lighter than the belt grey, because these are
                // individually worth flying to and a belt marker is a region.
                gps.GPSColor = new Color(198, 186, 160);
                gpsCollection.AddGps(identityId, gps);
                Log.Debug("Added asteroid GPS " + name + " for identity " + identityId);
            }
            catch (Exception ex)
            {
                Log.Error("Failed adding asteroid GPS " + name, ex);
            }
        }

        private void SafeRemove(IMyGpsCollection gpsCollection, long identityId, IMyGps gps)
        {
            try
            {
                if (gps != null) gpsCollection.RemoveGps(identityId, gps);
            }
            catch (Exception ex)
            {
                Log.Error("Failed removing stale GPS", ex);
            }
        }

        /// <summary>
        /// Forget a disconnected player so they get re-synced if they rejoin.
        /// </summary>
        public void ForgetIdentity(long identityId)
        {
            _syncedIdentities.Remove(identityId);
        }

        /// <summary>
        /// Forget all synced identities so every player gets a full resync.
        /// Called after a reseed so stale markers get replaced.
        /// </summary>
        public void ForgetAll()
        {
            _syncedIdentities.Clear();
        }

        /// <summary>
        /// Teardown. Note what this does NOT do: it does not remove markers
        /// from players. Markers are persistent world state; stripping them on
        /// unload would delete them every time the world closes. We only drop
        /// our in-memory tracking.
        /// </summary>
        public void Dispose()
        {
            _disposed = true;
            _syncedIdentities.Clear();
            _themeOverrides.Clear();
            _monoOverrides.Clear();
            _playerBuffer.Clear();
        }
    }
}
