using System;
using System.Collections.Generic;   // BeltSpec list in the v3 -> v4 migration
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// Lifecycle owner for the whole mod.
    ///
    /// The staging here is deliberate and is the fix for "crashes on world
    /// load/exit":
    ///
    ///   LoadData()   -- registration only. No entity, voxel, player, or GPS
    ///                   access. None of those subsystems are guaranteed to
    ///                   exist yet, and touching them here is the single most
    ///                   common cause of load-time NREs in session mods.
    ///
    ///   BeforeStart() -- world exists. Safe to read storage, generate, spawn.
    ///
    ///   UpdateBefore  -- deferred work that needs players to be present.
    ///                    Backs off once complete so we cost nothing at rest.
    ///
    ///   SaveData()    -- persist. Must tolerate being called when init failed.
    ///
    ///   UnloadData()  -- teardown. MUST NOT THROW. Ever. See the comment there.
    /// </summary>
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public class Session : MySessionComponentBase
    {
        // ---- Persistence keys ---------------------------------------------
        internal const string StorageKeyLayout = "ProcSys_Layout_v1";
        private const string StorageKeySeed = "ProcSys_Seed_v1";

        /// <summary>
        /// Wait this many ticks after start before touching players. Identities
        /// are populated asynchronously; hammering the API from tick 0 is how
        /// you end up with the "identity 0" GPS bug.
        /// </summary>
        private const int InitialDeferTicks = 120; // ~2 seconds at 60fps

        /// <summary>
        /// Retry cadence for GPS sync while players are still arriving, and
        /// the batch clock for belt and planet spawning. Config now sets both
        /// this and the batch sizes; the constants are the fallback for a
        /// session where config never loaded.
        /// </summary>
        private const int DefaultSyncIntervalTicks = 60;
        private int _syncIntervalTicks = DefaultSyncIntervalTicks;

        private SystemLayout _layoutStore;

        /// <summary>
        /// The system this machine knows about.
        ///
        /// A PROPERTY, not a field, and that is worth a paragraph.
        ///
        /// Five separate places assign it: a freshly generated system, a
        /// loaded save, a client receiving one from the server, a reseed, and
        /// unload clearing it. The LCD system map has to see every one of
        /// them, and a sixth assignment will be added one day by somebody who
        /// has never heard of the map. Publishing from the setter is the only
        /// arrangement where forgetting is not possible.
        ///
        /// This mod has already paid for the other arrangement once: reseed
        /// carried on using the config it was handed at world load because
        /// nothing forced it to re-read, and a comment claiming otherwise sat
        /// above it for weeks.
        /// </summary>
        private SystemLayout _layout
        {
            get { return _layoutStore; }
            set
            {
                _layoutStore = value;

                // Screens pull from here. Null is a normal state -- a client
                // that has not been sent the system yet -- and clearing on
                // unload stops the previous world's map appearing briefly on
                // the next world's LCDs.
                // NORMALISE HERE, for the same reason the publish is here.
                //
                // Star and Stars have to agree however the layout arrived: a
                // save written before Stars existed has only Star, a freshly
                // merged multi-system layout has only the list, and a client
                // gets whichever the server sent. Doing it in the one setter
                // every path already goes through means the sixth path -- the
                // one somebody adds later without reading this -- is normalised
                // too.
                if (value != null) value.NormaliseStars();

                if (value == null) SystemMapData.Clear();
                else SystemMapData.Publish(value);
            }
        }

        private GpsManager _gps;
        private PlanetSpawner _spawner;
        private Net _net;

        private ValidatedConfig _config;
        private PlayerJoinHandler _joinHandler;
        private CommandHandler _commands;
        /// <summary>First-spawn steering to the recommended start. Server only.</summary>
        private SpawnSteer _steer;

        /// <summary>True when this session read an existing layout off the disk rather than generating one.</summary>
        private bool _layoutWasLoaded;
        private StarIntegration _stars;
        private RealGasGiantsApi _gasGiants;
        private RealSolarSystemsApi _realSolarSystems;
        private WaterApi _water;
        private LavaHeat _lava;
        private bool _isServer;
        private bool _initFailed;
        private bool _startCompleted;
        private bool _layoutDirty;
        private bool _hasSavedSnapshot;
        private int _lastSavedLength;
        private uint _lastSavedChecksum;
        private readonly List<IMyPlayer> _syncPlayers = new List<IMyPlayer>();

        private int _tick;

        /// <summary>Asteroids created per sync interval while belts fill in.</summary>
        private const int DefaultBeltRocksPerBatch = 6;
        private int _beltRocksPerBatch = DefaultBeltRocksPerBatch;
        private bool _beltsDone;

        /// <summary>
        /// Captured asteroids created per sync interval. Small on purpose --
        /// see the call site.
        /// </summary>
        private const int AsteroidsPerBatch = 2;
        private bool _asteroidsDone;

        /// <summary>Set when planets are being built a few per tick rather than all at once.</summary>
        private bool _spreadSpawn;
        private int  _planetsPerBatch = 2;
        private bool _planetsDone;
        private int  _planetTarget;

        /// <summary>
        /// The build stamp, printed at load and by /procsys doctor.
        ///
        /// Bump it on every Workshop update. Its only job is to answer "is the
        /// server actually running what I published?", which nothing could
        /// answer before -- a dedicated server can serve a cached copy of a
        /// Workshop mod for weeks and look no different in the log.
        /// </summary>
        internal const string Build = "2026.12.07";

        // ===================================================================
        //  The game's economy -- on, so its trade stations get built
        // ===================================================================

        /// <summary>
        /// 2026-11-15 (Overlord). Subscribers reported no trade stations, on
        /// planets or anywhere. Cause: EnableEconomy defaults to false and the
        /// Empty World start leaves it so. The game still plans its stations
        /// (encounters are on) but never builds one while the economy is off.
        /// See ModConfig.EnableGameEconomy.
        ///
        /// MUST run in LoadData. Mod components load before the game's own
        /// (MySession.RegisterComponentsFromAssemblies registers mod scripts
        /// first), so this runs before MySessionComponentEconomy.Init, which
        /// is where the economy decides whether to make its store-items
        /// generator. Server only: the setting travels to clients with the world.
        ///
        /// Works on worlds already made, too: their stations are planned with
        /// no grid yet, and the game builds each one when a player comes near.
        /// </summary>
        private void EnsureGameEconomy()
        {
            try
            {
                var settings = MyAPIGateway.Session != null ? MyAPIGateway.Session.SessionSettings : null;
                if (settings == null)
                {
                    Log.Error("Economy check: no session settings to read. Nothing changed.", null);
                    return;
                }

                if (settings.EnableEconomy)
                {
                    Log.Info("Economy check: the world's economy is on. Trade stations will be built.");
                    return;
                }

                if (_config != null && !_config.EnableGameEconomy)
                {
                    Log.Info("Economy check: the world's economy is OFF and EnableGameEconomy=false, so it stays off. " +
                             "The game will plan trade stations but build none.");
                    return;
                }

                settings.EnableEconomy = true;
                Log.Info("Economy check: the world's economy was OFF (the Empty World default). Turned it ON so the game " +
                         "builds its trade stations. Set EnableGameEconomy=false in the config to keep it off.");
            }
            catch (Exception ex)
            {
                Log.Error("Economy check failed. The world's economy setting was not changed.", ex);
            }
        }

        /// <summary>
        /// Prevent Keen's MyStationGenerator.GenerateOutposts from crashing inside
        /// MyPlanetEnvironmentSessionComponent.ClearEnvironmentItemsBlocking when a
        /// planet definition declares AllowSurfaceEconomyStations=true with no
        /// EnvironmentDefinition (e.g. airless/modded planets without EnvironmentItems).
        /// </summary>
        private static void GuardSurfaceEconomyOutposts()
        {
            try
            {
                var dm = Sandbox.Definitions.MyDefinitionManager.Static;
                if (dm == null) return;
                var defs = dm.GetPlanetsGeneratorsDefinitions();
                if (defs == null) return;
                int guarded = 0;
                foreach (var def in defs)
                {
                    if (def != null && def.AllowSurfaceEconomyStations && def.EnvironmentDefinition == null)
                    {
                        def.AllowSurfaceEconomyStations = false;
                        guarded++;
                    }
                }
                if (guarded > 0)
                    Log.Info("Economy guard: disabled surface outposts on " + guarded +
                             " planet generator(s) without EnvironmentDefinition (prevents Keen ClearEnvironmentItemsBlocking NRE).");
            }
            catch (Exception ex)
            {
                Log.Error("Economy guard failed", ex);
            }
        }

        // ===================================================================
        //  LoadData -- registration only
        // ===================================================================
        public override void LoadData()
        {
            try
            {
                _isServer = MyAPIGateway.Multiplayer == null || MyAPIGateway.Multiplayer.IsServer;

                // THE FIRST LINE IN THE LOG, and the one that was missing.
                //
                // A dedicated server reported that multiple systems did not
                // work: the config said three, the world had one, and reseed
                // changed nothing. Every theory about it was unfalsifiable,
                // because nothing in the log said which EDITION was running,
                // which BUILD, or which config file was read. Both editions log
                // under the same [ProcSys] tag. A server can serve a stale
                // cached copy of a Workshop mod indefinitely and look identical
                // to a current one.
                //
                // One line settles all three, and it costs nothing.
                Log.Info("ProcSys " + ConfigIO.EditionName + " edition, build " + Build +
                         ", server=" + _isServer + ", reads " + ConfigIO.ConfigFileName);

                // ORE VARIANTS, AND IT HAS TO BE HERE.
                //
                // Not in BeforeStart, which is where everything else that
                // touches definitions lives. A saved planet resolves its
                // generator subtype by NAME during entity load, which happens
                // between LoadData and BeforeStart -- and on a joining client,
                // during the world download, in a loop that does not swallow a
                // missing definition but fails the whole session load. By
                // BeforeStart it is already too late on both paths.
                //
                // Runs on clients too, and unconditionally. The variant table
                // is a pure function of the shipped definitions, identical on
                // every machine, and a world that once used a variant must
                // still find it even if randomisation has since been turned
                // off. See OreVariants for the full argument.
                OreVariants.Register();

                // Config is server-only. Clients never read or write it.
                if (_isServer)
                {
                    _config = ConfigIO.Load();

                    // Published for the screens: the in-game manual quotes this
                    // world's real numbers rather than the defaults. On a client
                    // it stays null and the manual says the settings live on the
                    // server, which is the truth.
                    SystemMapData.PublishConfig(_config);

                    EnsureGameEconomy();
                }

                _gps = new GpsManager();
                _joinHandler = new PlayerJoinHandler(() => _layout, _gps);

                // Real Gas Giants. Registration only; like Real Stars, the
                // handshake completes on its own schedule. The spawner holds a
                // reference rather than a snapshot precisely because of that:
                // by the time it spawns, the API is usually connected even
                // though it was not when this line ran.
                //
                // A gas giant is a MyPlanet, so it is already avoided as an
                // ordinary planet without this. What this adds is its REACH --
                // rings and atmosphere extend well past the voxel body, and
                // MaximumRadius describes only the body.
                _gasGiants = new RealGasGiantsApi();
                _gasGiants.Load(0);

                // Real Solar Systems. Registration only, and for ONE question:
                // whether it has adopted our worlds, which /procsys doctor
                // reports. It publishes no way to register them -- see
                // RealSolarSystemsApi for why that is not an oversight on our
                // side.
                _realSolarSystems = new RealSolarSystemsApi();
                _realSolarSystems.Load(0);

                // Water Mod. REGISTERED HERE AND NOWHERE ELSE, and it is not
                // interchangeable with the two above.
                //
                // Real Stars and Real Gas Giants answer a request, so a late
                // handshake retried from the update loop works. Water Mod does
                // not: WaterAPIComponent.BeforeStart sends its method table
                // ONCE, on a channel with no request side and no rebroadcast. A
                // handler registered any later than LoadData hears nothing,
                // ever, and the only symptom is lava that does not burn.
                //
                // It is registered on clients too. The damage is server-side,
                // but /procsys doctor reports the connection and a client that
                // never registered would report "not detected" on a world where
                // Water Mod is plainly running.
                _water = new WaterApi();
                _water.Register();

                _lava = new LavaHeat();
                if (_config != null)
                    _lava.Configure(_config.LavaDamage, _config.LavaDamageMultiplier);

                _spawner = new PlanetSpawner(_config, _gasGiants);

                // Metadata for other mods' planets, so placement, GPS survey
                // lines and the ore commands work for them too.
                PlanetGeometry.RegisterCustomPlanets(
                    _config != null ? _config.CustomPlanets : null);
                OreInfo.RegisterCustomPlanets(
                    _config != null ? _config.CustomPlanets : null);
                // Real Stars. Registration only -- the handshake is retried
                // from the update loop, because there is no tick at which the
                // other mod is guaranteed to be listening yet.
                _stars = new StarIntegration();
                if (_config != null) _stars.Load(_config, _isServer);

                _net = new Net(() => _layout, OnLayoutReceived);
                _commands = new CommandHandler(
                    () => _layout,
                    DoReseed,
                    (layout) => { _gps.ForgetAll(); _gps.SyncAll(layout); },
                    _gps,
                    () => _config,
                    (identityId, theme, color) => _gps.SetThemeForIdentity(identityId, theme, color),
                    (seed) => {
                        MyAPIGateway.Utilities.SetVariable(StorageKeySeed, seed);
                        Log.Info("Seed stored: " + seed);
                    },
                    () => _stars,
                    () => _realSolarSystems,
                    () => _water,
                    () => _lava);
                _net.SetCommandHandler(_commands);

                // The join handler can now speak. Built before the command
                // handler, wired after it.
                _joinHandler.SetMessenger(_commands.SendTo);
                _joinHandler.SetRecommendStart(() => _config != null && _config.RecommendStart);
                _net.Register();
                _commands.Register();
                _joinHandler.Register();

                // Spawn steering listens to a game event that only the server
                // should act on; a client hearing it would move nothing that
                // replicates and would mark nothing that persists.
                if (_isServer)
                {
                    _steer = new SpawnSteer(() => _layout, () => _config, _commands.SendTo);
                    // Did this world exist before this session? Only then can it
                    // hold returning players, and only then does SpawnSteer take
                    // its "who was already here" snapshot. _layoutWasLoaded is
                    // set by LoadPersistedLayout above; a world generated a
                    // moment ago has nobody to protect and must not have its
                    // first player quietly excluded from steering.
                    _steer.SetExistingWorld(_layoutWasLoaded);
                    // Water Mod, when present, says whether a landing site is under
                    // its liquid; without it the search is flatness only.
                    SpawnSteer.LiquidDepth = (pl, p) => _water != null ? _water.Depth(p, pl) : null;
                    _steer.Register();
                }

                // Apply the default theme from config immediately so the GPS
                // manager knows what color scheme to use before any player connects.
                if (_isServer && _config != null)
                {
                    _gps.SetDefaultTheme(_config.DefaultGpsTheme, _config.MonochromeColor);
                    _gps.SetDefaultVisibility(_config.GpsVisibility);
                    _gps.OnPreferencesChanged = SaveGpsPreferences;
                    LoadGpsPreferences();

                    _syncIntervalTicks = _config.SyncIntervalTicks;
                    _beltRocksPerBatch = _config.BeltRocksPerBatch;
                    _spreadSpawn = _config.SpreadPlanetSpawn;
                    _planetsPerBatch = _config.PlanetsPerBatch;
                }

                Log.Info("LoadData complete (server=" + _isServer + ")");
            }
            catch (Exception ex)
            {
                // Mark and continue. A mod that throws out of LoadData can take
                // the whole session with it; better to run degraded and log.
                _initFailed = true;
                Log.Error("LoadData failed -- mod will run degraded", ex);
            }
        }

        // ===================================================================
        //  BeforeStart -- world is live
        // ===================================================================
        public override void BeforeStart()
        {
            if (_initFailed) return;

            try
            {
                // Definitions and the world's mod list exist by now and not a
                // tick earlier, which is why this cannot live in LoadData.
                ModCompat.Scan();
                GuardSurfaceEconomyOutposts();
                ResolveOptionalContent(_config);

                // AFTER the singularity has resolved, so a black hole is
                // excluded by identity rather than by guessing from gravity,
                // and so the re-registration inside Apply can put its metadata
                // back. Writes discovered subtypes into the pools before
                // generation reads them.
                PlanetDiscovery.Apply(_config);

                // AFTER Apply, because RegisterCustomPlanets clears the table
                // this writes into and Apply calls it. Publishes the LIVE ore
                // tables of every variant, so /procsys find and the manual
                // describe the world that is actually there rather than the
                // one the shipped table remembers.
                if (OreVariants.RegisteredCount > 0)
                {
                    int published = OreInfo.RegisterVariantTables(OreVariants.RegisteredNames);
                    Log.Debug("OreVariants: published " + published + " live ore table(s) to OreInfo.");
                }

                if (_isServer)
                {
                    _layout = LoadPersistedLayout();
                    _layoutWasLoaded = _layout != null;

                    // LoadPersistedLayout sets _initFailed when it REFUSES a
                    // layout it cannot migrate, and returns null to say so.
                    // Without re-testing it here, "null" was read as "no
                    // system yet", a fresh one was generated over the top, and
                    // SaveData then overwrote the unmigratable layout for
                    // good -- destroying exactly the save the refusal existed
                    // to protect.
                    if (_initFailed)
                    {
                        Log.Error("Not generating: the existing layout could not be " +
                                  "migrated and has been left untouched. Fix the mod " +
                                  "version or start a new world.");
                        return;
                    }

                    if (_layout == null)
                    {
                        int seed = ResolveSeed(_config);
                        _layout = SystemGenerator.Generate(seed, _config);
                        _layoutDirty = true;
                        Log.Info("Generated new system from seed " + seed +
                                 " (" + _layout.Planets.Count + " bodies)");

                        // PLANETS THAT WERE ALREADY HERE.
                        //
                        // Subscribers install this over worlds that already
                        // have planets -- Real Solar System setups, editor
                        // builds. The generator knows nothing about them, so
                        // without this a generated body can be placed inside
                        // one, and voxel bodies do not merge politely.
                        //
                        // Done HERE and only here: after generation, before
                        // anything is spawned, and only on the branch that
                        // creates a fresh layout. A loaded layout has already
                        // had this decision made and written into it, and
                        // re-deciding would let it drift as mods come and go.
                        //
                        // With no foreign planets present -- every ordinary
                        // world -- Resolve returns immediately and the layout
                        // is exactly what the seed produced.
                        List<ForeignBodySpec> foreignBodies;
                        bool foreignScanComplete = ExistingWorlds.TryScan(
                            _layout, _gasGiants, true, out foreignBodies);
                        _layout.ForeignBodies = foreignBodies;
                        if (foreignScanComplete && _layout.ForeignBodies.Count > 0)
                        {
                            int droppedBodies;
                            int movedBodies = ExistingWorlds.Resolve(
                                _layout, _config, out droppedBodies);
                            if (movedBodies > 0 || droppedBodies > 0)
                                Log.Info("Adjusted the new system around " +
                                         _layout.ForeignBodies.Count +
                                         " pre-existing planet(s): " + movedBodies +
                                         " moved, " + droppedBodies + " dropped.");
                        }

                        // ORE RANDOMISATION.
                        //
                        // HERE AND ONLY HERE: after generation, before anything
                        // is spawned, and only on the branch that creates a
                        // fresh layout. The chosen variant is written into
                        // PlanetSpec.Generator, which is persisted and sent to
                        // clients like any other generator name, and is never
                        // re-decided. Re-deciding on load would move ore under
                        // somebody's base every time they edited the config.
                        //
                        // The start is chosen BEFORE the assignment, on the
                        // untouched archetypes, and is then protected from
                        // Reassign. Choosing it afterwards would score a world
                        // on ore the randomiser had just taken away.
                        ApplyOreRandomization(_config);
                    }
                    else
                    {
                        Log.Info("Loaded persisted system, seed " + _layout.Seed +
                                 " (" + _layout.Planets.Count + " bodies)");
                    }

                    _planetTarget = 0;
                    foreach (var p in _layout.Planets)
                        if (p != null && !p.Spawned) _planetTarget++;

                    if (_spreadSpawn && _planetTarget > 0)
                    {
                        // Leave them to the update loop, a batch at a time. The
                        // world becomes playable straight away instead of after
                        // a 35-45 second freeze, and the player can watch the
                        // count climb instead of wondering whether it hung.
                        Log.Notify("Generating " + _planetTarget + " bodies -- they will " +
                                   "appear over the next minute.", 8000);
                        Log.Info("Spreading planet spawn across ticks (" +
                                 _planetsPerBatch + " per " + _syncIntervalTicks + " ticks)");
                    }
                    else
                    {
                        int created = _spawner.SpawnMissing(_layout);
                        if (created > 0) _layoutDirty = true;
                        _planetsDone = true;
                        if (created > 0 && _config != null && _config.ShowSpawnProgress)
                            Log.Notify("System ready: " + created + " bodies generated. " +
                                       "Type /procsys help.", 8000);
                    }
                }
                else
                {
                    // Client: ask and wait. Never generate.
                    _net.RequestLayout();
                }

                _startCompleted = true;
            }
            catch (Exception ex)
            {
                _initFailed = true;
                Log.Error("BeforeStart failed", ex);
            }
        }

        // ===================================================================
        //  Update -- deferred GPS work
        // ===================================================================
        /// <summary>
        /// The holo table, and nothing else. Draw runs on the render thread's schedule
        /// and must stay cheap and side-effect free: it reads the layout and emits
        /// billboards, and HoloTable.Draw swallows its own faults so a cosmetic overlay
        /// can never take the generator down with it.
        /// </summary>
        public override void Draw()
        {
            HoloTable.Draw(_layout);
        }

        public override void UpdateBeforeSimulation()
        {
            if (_net != null) _net.AdvanceTick();
            if (_initFailed || !_startCompleted) return;

            try
            {
                _tick++;

                // BEFORE the sync gate, on purpose. Everything below runs on
                // _syncIntervalTicks, which an operator can set as high as 600
                // -- ten seconds. Lava that burns you ten seconds after you
                // fell in is not lava. LavaHeat keeps its own cadence and
                // returns on its first line when there is nothing to do.
                if (_lava != null) _lava.Update(_layout, _water, _isServer);

                if (_tick < InitialDeferTicks) return;
                if (_tick % _syncIntervalTicks != 0) return;
                if (_layout == null) return; // client still waiting on server

                // Single GetPlayers() snapshot shared across join detection, GPS sync,
                // and faction position pushes on this sync tick.
                List<IMyPlayer> playersSnapshot = null;
                if (MyAPIGateway.Players != null)
                {
                    _syncPlayers.Clear();
                    try
                    {
                        MyAPIGateway.Players.GetPlayers(_syncPlayers);
                        playersSnapshot = _syncPlayers;
                    }
                    catch (Exception ex)
                    {
                        Log.Error("GetPlayers failed on sync tick", ex);
                        _syncPlayers.Clear();
                    }
                }

                // Detect newly joined players first so they get a full sync
                // rather than being skipped as already-synced. No whitelisted
                // player-join event exists, so this poll is the mechanism.
                if (_joinHandler != null) _joinHandler.CheckForNewPlayers(_layout, playersSnapshot);
                if (_steer != null)
                {
                    _steer.Update();
                    if (_steer.LayoutDirty) { _layoutDirty = true; _steer.LayoutDirty = false; }
                }

                // Planets first when spreading is on: a belt is decoration,
                // a planet is the thing the player is waiting for.
                if (_isServer && _spreadSpawn && !_planetsDone && _spawner != null)
                {
                    int made = _spawner.SpawnMissing(_layout, _planetsPerBatch);
                    if (made > 0) _layoutDirty = true;

                    int remaining = 0;
                    foreach (var p in _layout.Planets)
                        if (p != null && !p.Spawned) remaining++;

                    if (remaining == 0)
                    {
                        _planetsDone = true;
                        _gps.ForgetAll();

                        // Second push. The copy clients got when the system was
                        // generated had Spawned false on everything, because
                        // nothing had spawned yet.
                        if (_net != null) _net.BroadcastLayout();
                        if (_config != null && _config.ShowSpawnProgress)
                            Log.Notify("System ready: " + _planetTarget +
                                       " bodies generated. Type /procsys help.", 8000);
                    }
                    else if (made > 0 && _config != null && _config.ShowSpawnProgress)
                    {
                        Log.Notify("Generating system: " + (_planetTarget - remaining) +
                                   " / " + _planetTarget + " bodies", 2500);
                    }
                }

                // Belts spawn a few rocks per interval rather than all at once.
                // A whole belt in one frame is a visible stall on a busy world.
                if (_isServer && _spawner != null && _config != null && !_beltsDone)
                {
                    int made = _spawner.SpawnBeltBatch(_layout, _config, _beltRocksPerBatch);
                    if (made > 0)
                    {
                        _layoutDirty = true;
                    }
                    else
                    {
                        _beltsDone = true;
                        _gps.ForgetAll();   // belt markers appear once complete
                    }
                }

                // Captured asteroids, on the same drip. TWO PER INTERVAL, not
                // the belt budget: a belt rock is a few hundred metres and one
                // of these can be nineteen kilometres across, and while the
                // octree behind it is lazy, the mesh and physics for the part
                // near a player are not.
                if (_isServer && _spawner != null && _config != null && !_asteroidsDone)
                {
                    int made = _spawner.SpawnAsteroidBatch(_layout, _config, AsteroidsPerBatch);
                    if (made > 0)
                    {
                        _layoutDirty = true;
                    }
                    else
                    {
                        _asteroidsDone = true;
                        _gps.ForgetAll();   // their markers appear once complete
                    }
                }

                // Server only in practice: Load() is skipped on clients because
                // _config is null there, so this returns on its first line. The
                // call is left unconditional anyway -- the guard belongs inside
                // the component that owns the state, not at every call site.
                //
                // Backs off to a single boolean once the star exists and every
                // cycle has been pushed, so it costs nothing at rest.
                if (_stars != null && _stars.Update(_layout))
                    _layoutDirty = true;

                _gps.SyncAll(_layout, playersSnapshot);

                // Where everybody is. Server only, on the same interval as the
                // GPS sync, and only when somebody could be looking: this is
                // the one thing the mod sends repeatedly, so it is worth it
                // being small and worth it stopping when nobody is in a
                // faction. See Net.PushFleetPositions for what each player is
                // and is not told.
                if (_isServer && _net != null) _net.PushFleetPositions(playersSnapshot);
                _syncPlayers.Clear();
            }
            catch (Exception ex)
            {
                // A throwing update loop spams the log 60x/sec and tanks the
                // sim. Disable ourselves instead.
                _initFailed = true;
                Log.Error("UpdateBeforeSimulation failed -- disabling mod updates", ex);
            }
        }

        /// <summary>
        /// Turn "what is installed" into config the generator can read.
        ///
        /// SystemGenerator is a pure function of (seed, config) and that is
        /// worth protecting: it is what lets a layout be regenerated to verify
        /// a save, and what makes the generator testable outside the game. So
        /// runtime facts do not leak into it -- they are resolved here, once,
        /// and written into the config it is handed.
        ///
        /// The honest consequence, stated so nobody has to discover it: a seed
        /// can produce a Singularity system on a world where the black hole mod
        /// is installed and an ordinary one where it is not. The seed alone
        /// does not determine the system; the seed AND the mod set do. The
        /// alternative -- generating a body that cannot spawn -- is worse.
        /// </summary>
        private void ResolveOptionalContent(ValidatedConfig cfg)
        {
            if (cfg == null) return;

            // Say what optional content was found, even when finding it changes
            // nothing yet. Installing Rich HUD Master and getting complete
            // silence from the log is indistinguishable from the detection being
            // broken, and "it did nothing and said nothing" is a shape of bug
            // this project has already been bitten by twice.
            // Reporting only. The menu registers ITSELF, from its own session
            // component, so nothing in this file -- or in any file the offline
            // regression compiles -- has to name a Rich HUD type.
            WarnAboutGravityOverride(cfg);

            if (RichHudApi.MasterPresent)
                Log.Info("Rich HUD Master detected. A settings menu should appear in its terminal.");
            else
                Log.Debug("Rich HUD Master not detected at load. Chat commands only, as " +
                          "normal. If its menu appears anyway, it registered after this " +
                          "line and only the line is wrong.");

            cfg.SingularityAvailable = false;
            cfg.SingularitySubtypeResolved = null;

            if (!cfg.SingularityEnabled)
            {
                Log.Debug("Singularity systems disabled in config.");
                return;
            }

            string subtype = ModCompat.FirstPresentGenerator(cfg.SingularitySubtypes);

            // The definition scan is authoritative. The workshop id is only
            // consulted when the scan could not run, because a reuploaded copy
            // of a planet mod carries a different id and would read as absent.
            if (subtype == null && !ModCompat.PlanetScanAvailable &&
                cfg.SingularityWorkshopId != 0 &&
                ModCompat.HasWorkshopMod(cfg.SingularityWorkshopId) &&
                cfg.SingularitySubtypes != null && cfg.SingularitySubtypes.Length > 0)
            {
                subtype = cfg.SingularitySubtypes[0];
                Log.Info("Singularity: definition scan unavailable, falling back to the " +
                         "workshop id check and assuming subtype '" + subtype + "'.");
            }

            if (subtype == null)
            {
                Log.Info("Singularity: no black hole planet generator found (" +
                         ModCompat.Describe() + "). Singularity systems will not roll. " +
                         "Tried: " + string.Join(", ", cfg.SingularitySubtypes ?? new string[0]));

                // AND SAY WHAT IS ACTUALLY INSTALLED.
                //
                // "Tried: Terminus, Terminus (Black Hole), BlackHole" is a
                // useless thing to read on a server carrying Colossus and
                // Maelstrom. The names are right there in the definition list,
                // so name them and the fix becomes one line of config instead
                // of a guess.
                //
                // NOT ADOPTED AUTOMATICALLY. Which body sits at the centre of a
                // singularity system, with thousands of kilometres cleared
                // around it, is the operator's decision -- and this mod would be
                // choosing it off a substring match against another author's
                // naming. Naming the candidates is help; picking one silently
                // would be the mod deciding what a world contains.
                string[] candidates = ModCompat.GeneratorsMatching(
                    PlanetDiscovery.LooksLikeABlackHole);

                if (candidates != null && candidates.Length > 0)
                    Log.Info("Singularity: this world DOES carry " + candidates.Length +
                             " generator(s) whose name says black hole -- " +
                             string.Join(", ", candidates) + ". None is in SingularitySubtypes, " +
                             "so none is used, and none will be placed as an ordinary planet " +
                             "either. Put the one you want in SingularitySubtypes and reseed.");
                return;
            }

            // A subtype cannot be both the thing at the centre and an ordinary
            // world in the pools, and the collision is not obvious from the
            // config file.
            //
            // Two things go wrong at once. RegisterSingularity below writes
            // this subtype's survey line and hill-max into the same tables the
            // ordinary planets read, so EVERY body of that type in the system
            // would report EVENT HORIZON and be excluded from trait matching.
            // And the generator would meanwhile place copies of it on normal
            // orbits with none of the clearance the archetype exists to
            // guarantee.
            //
            // Fail closed: skip the archetype entirely rather than half-apply
            // it, and name the pool so the fix is one line. scan_planets.py
            // deliberately keeps black holes out of the pool block, so anyone
            // hitting this got here by pasting it in by hand.
            string clash = FindInPools(cfg, subtype);
            if (clash != null)
            {
                Log.Error("Singularity: '" + subtype + "' is also listed in " + clash +
                          ". A black hole cannot be a generator-pool planet as well -- " +
                          "it would be placed on ordinary orbits with no clearance, and " +
                          "every copy of it would inherit the event-horizon survey line. " +
                          "Singularity systems are DISABLED until it is removed from " +
                          clash + ".");
                return;
            }

            cfg.SingularitySubtypeResolved = subtype;
            cfg.SingularityAvailable = true;

            // THE BLACK HOLE'S GRAVITY IS NOT OURS TO SET, so read what it
            // really is rather than trusting a number in our config.
            //
            // The game builds a planet's gravity provider from its generator
            // definition at the moment the voxel is created. There is no
            // per-body override in the modding API, so nothing this mod writes
            // can change it. A player reported exactly this: he edited
            // SingularityGravityG, saved, quit and reseeded, and the gravity
            // stayed at 100000g. It was always going to.
            //
            // What the setting DID do was feed the clearance maths and the
            // survey line, so an edit moved the system and made /procsys info
            // report a gravity the black hole does not have -- while changing
            // nothing a player could feel. Reading the real value ends that,
            // and the config value survives only as the answer for a world
            // where the definition cannot be read.
            float realG, realFalloff;
            if (ModCompat.TryGetGravity(subtype, out realG, out realFalloff))
            {
                if (Math.Abs(realG - cfg.SingularityGravityG) > 0.5f)
                    Log.Info("Singularity: your config says SingularityGravityG=" +
                             cfg.SingularityGravityG.ToString("0.#") + " but '" + subtype +
                             "' declares " + realG.ToString("0.#") + "g in its own planet " +
                             "definition. THE DEFINITION WINS -- a planet's gravity belongs " +
                             "to the mod that defines it and cannot be changed from here. " +
                             "Using " + realG.ToString("0.#") + "g, so the clearance and " +
                             "/procsys info are right.");

                cfg.SingularityGravityG = realG;
                if (realFalloff > 0f) cfg.SingularityGravityFalloff = realFalloff;
                cfg.SingularityClearance = ModConfig.DeriveSingularityClearance(cfg);
            }
            else
            {
                Log.Info("Singularity: could not read '" + subtype + "' gravity from its " +
                         "definition. Falling back to the configured " +
                         cfg.SingularityGravityG.ToString("0.#") + "g for clearance and " +
                         "reporting only.");
            }

            // A GRAVITY MOD MAKES THE CLEARANCE A LIE, so check before using it.
            //
            // The whole Singularity archetype rests on one number: the distance
            // at which the pull drops to SingularitySafeGravityG, derived from
            // the falloff in the black hole's own definition. Terminus declares
            // 3.6, which puts 0.05g at 3,376km, and the layout keeps everything
            // outside that.
            //
            // Real Orbits replaces every planet's falloff with inverse square.
            // The definition still says 3.6 and the field no longer obeys it.
            // At the 3,376km we reserved, inverse square gives THIRTY-ONE g --
            // six hundred times the limit the clearance was chosen to respect.
            // A subscriber described being pulled off a moon by a black hole,
            // and that is this: the moon was exactly where the maths said was
            // safe, and the maths was answering the wrong question.
            //
            // It cannot be fixed by clearing further. Honest inverse-square
            // clearance is about 85,000km, and the outermost orbit these
            // systems reach is around 50,000km, so there is nowhere in a system
            // to put a planet that is outside the field. Nothing here can
            // change another mod's falloff either.
            //
            // So it fails closed, like the pool clash above: no singularity
            // systems while that combination is installed, said out loud with
            // the numbers, rather than a system that generates cleanly and
            // drags ships off moons.
            if (ModCompat.HasWorkshopMod(ModCompat.RealOrbitsWorkshopId))
            {
                double honest = ModConfig.DeriveSingularityClearance(
                    cfg, ModConfig.InverseSquareFalloff);
                double reach = cfg.MaxPlanets * cfg.MaxOrbitGap;

                if (honest > reach)
                {
                    double half = cfg.SingularitySize * 0.5;
                    double felt = cfg.SingularityClearance > 0.0
                        ? cfg.SingularityGravityG *
                          Math.Pow(half / cfg.SingularityClearance,
                                   ModConfig.InverseSquareFalloff)
                        : 0.0;

                    Log.Info("Singularity: DISABLED because Real Orbits is installed. It " +
                             "sets every planet's gravity falloff to inverse square, and '" +
                             subtype + "' is placed using the falloff its own definition " +
                             "declares (" + cfg.SingularityGravityFalloff.ToString("0.#") +
                             "), which reserves " +
                             (cfg.SingularityClearance / 1000.0).ToString("0,0") + "km. Under " +
                             "inverse square that distance is " + felt.ToString("0.#") +
                             "g, not " + cfg.SingularitySafeGravityG.ToString("0.###") +
                             "g. Being safe would need " + (honest / 1000.0).ToString("0,0") +
                             "km, and the outermost orbit here reaches about " +
                             (reach / 1000.0).ToString("0,0") + "km, so there is nowhere in a " +
                             "system to put a world outside the field. Everything else works " +
                             "normally; only singularity systems are held back. Remove Real " +
                             "Orbits, or raise SingularitySafeGravityG if you want the pull.");

                    cfg.SingularityAvailable = false;
                    cfg.SingularitySubtypeResolved = null;
                    return;
                }
            }

            // Teach the metadata tables about it so the GPS survey line, the
            // placement maths and /procsys info all say something true rather
            // than falling through to a default meant for ordinary worlds.
            PlanetGeometry.RegisterSingularity(subtype, cfg.SingularityHillMax,
                                               cfg.SingularityGravityG);

            Log.Info("Singularity: '" + subtype + "' available. Chance per seed " +
                     (cfg.SingularityChance * 100f).ToString("0.#") + "%, gravity " +
                     cfg.SingularityGravityG.ToString("0,0") + "g falloff " +
                     cfg.SingularityGravityFalloff.ToString("0.#") + ", clearance " +
                     (cfg.SingularityClearance / 1000.0).ToString("0,0") + "km.");
        }

        /// <summary>
        /// Say something when a gravity mod has moved the ground out from under
        /// the moon spacing.
        ///
        /// WHY THIS IS WORTH A LOG LINE
        ///
        /// A subscriber sent a screenshot of himself standing at forty degrees
        /// to a hillside on a moon, with the parent filling the sky, and asked
        /// why moons near gas giants had "weird gravity". Nothing was wrong
        /// with the moon or with where it was put. Real Orbits sets every
        /// planet's gravity falloff to 2, and moon orbits of 2.5 to 6 parent
        /// radii are tuned for Space Engineers' own 7, where the parent's pull
        /// at that distance is four thousandths of a g.
        ///
        /// There is no way for this mod to tell from the geometry that it has
        /// happened -- the falloff is changed at runtime inside another mod's
        /// component -- and no way to compensate without moving every moon in
        /// every seed for the majority who do not run it. What it CAN do is
        /// notice the combination and name the setting, which is the whole
        /// difference between a five-second fix and an evening of confusion.
        ///
        /// SILENT WHEN THE SETTING IS ALREADY HIGH ENOUGH. An operator who has
        /// dealt with this does not need telling twice.
        /// </summary>
        public static bool GravityOverrideAdvice(ValidatedConfig cfg, out string advice)
        {
            advice = null;
            if (cfg == null) return false;
            if (!ModCompat.HasWorkshopMod(ModCompat.RealOrbitsWorkshopId)) return false;
            if (cfg.MoonMinOrbitFactor >= ModConfig.MoonFactorSafeUnderInverseSquare) return false;

            advice = "Real Orbits is in this world. It sets every planet's gravity falloff " +
                     "to inverse square, and MoonMinOrbitFactor is " +
                     cfg.MoonMinOrbitFactor.ToString("0.#") + ", which is tuned for the " +
                     "game's own falloff of 7. Moons close to a large parent will have " +
                     "'down' tilted toward the parent -- up to about 40 degrees on the face " +
                     "nearest it. Raise MoonMinOrbitFactor to " +
                     ModConfig.MoonFactorSafeUnderInverseSquare.ToString("0.#") +
                     " (and MoonMaxOrbitFactor above it) and reseed. Nothing is broken; the " +
                     "spacing is simply built for different physics.";
            return true;
        }

        private static void WarnAboutGravityOverride(ValidatedConfig cfg)
        {
            string advice;
            if (GravityOverrideAdvice(cfg, out advice)) Log.Info(advice);
        }

        /// <summary>
        /// Name of the generator pool containing this subtype, or null.
        /// </summary>
        private static string FindInPools(ValidatedConfig cfg, string subtype)
        {
            if (PoolContains(cfg.InnerGenerators, subtype)) return "InnerGenerators";
            if (PoolContains(cfg.OuterGenerators, subtype)) return "OuterGenerators";
            if (PoolContains(cfg.MoonGenerators, subtype)) return "MoonGenerators";
            return null;
        }

        private static bool PoolContains(string[] pool, string subtype)
        {
            if (pool == null) return false;
            for (int i = 0; i < pool.Length; i++)
                if (string.Equals(pool[i], subtype, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private void OnLayoutReceived(SystemLayout layout)
        {
            _layout = layout;
            Log.Info("Received layout from server (" + layout.Planets.Count + " bodies)");
        }

        // ===================================================================
        //  Persistence
        // ===================================================================
        private SystemLayout LoadPersistedLayout()
        {
            try
            {
                string raw;
                if (!MyAPIGateway.Utilities.GetVariable(StorageKeyLayout, out raw))
                    return null;

                // Missing storage means a genuinely new world. Present but
                // empty or unreadable storage is different: generating here
                // would replace the saved system on the next save. Preserve
                // the original value and stop initialization instead.
                if (string.IsNullOrEmpty(raw))
                {
                    _initFailed = true;
                    Log.Error("Persisted layout storage exists but is empty. Refusing to generate " +
                              "over the existing world; the stored value has been left untouched.");
                    return null;
                }

                SystemLayout layout;
                if (LayoutCodec.IsPacked(raw))
                {
                    byte[] packed = Convert.FromBase64String(raw.Substring(LayoutCodec.Prefix.Length));
                    layout = LayoutCodec.DecodeBytes(packed);
                    if (layout != null && packed.Length >= 4)
                    {
                        _hasSavedSnapshot = true;
                        _lastSavedLength = packed.Length;
                        _lastSavedChecksum = LayoutCodec.ComputeFnv1a(packed, packed.Length - 4);
                    }
                }
                else
                {
                    layout = MyAPIGateway.Utilities.SerializeFromXML<SystemLayout>(raw);
                    // Legacy XML save: upgrade to packed binary on next SaveData().
                    _hasSavedSnapshot = false;
                }

                if (layout == null)
                {
                    _initFailed = true;
                    Log.Error("Persisted layout deserialised to null. Refusing to generate over " +
                              "the existing world; the stored value has been left untouched.");
                    return null;
                }

                if (layout.FormatVersion != SystemLayout.CurrentFormatVersion)
                {
                    if (!TryMigrate(layout))
                    {
                        // Do NOT silently regenerate -- that would move planets
                        // in an existing save. Refuse and let the player decide.
                        Log.Error("Persisted layout is format v" + layout.FormatVersion +
                                  " but this build expects v" + SystemLayout.CurrentFormatVersion +
                                  " and no migration path exists. Refusing to regenerate " +
                                  "over an existing system. Migrate manually or start a new world.");
                        _initFailed = true;
                        return null;
                    }

                    _layoutDirty = true;
                }

                return layout;
            }
            catch (Exception ex)
            {
                _initFailed = true;
                Log.Error("Failed to read persisted layout. Refusing to generate over the existing " +
                          "world; the stored value has been left untouched.", ex);
                return null;
            }
        }

        /// <summary>
        /// Upgrade an older layout in place. Returns false if the jump can't be
        /// made safely.
        ///
        /// The rule that governs every migration here: NEVER move an existing
        /// body. A player has bases on these planets. Adding new bodies is
        /// acceptable; relocating one is not, and neither is regenerating from
        /// the seed, because the generator has changed since that seed was
        /// first rolled.
        /// </summary>
        private bool TryMigrate(SystemLayout layout)
        {
            if (layout.FormatVersion == 1)
            {
                // v1 predates moons. Every body in a v1 layout orbits the
                // origin, and ParentRef defaults to 0, which already means
                // exactly that. So the migration is a version bump and an
                // explicit normalisation for clarity.
                //
                // Deliberately NOT retrofitting moons onto an existing system:
                // that would spawn new bodies into space a player may already
                // have built through.
                foreach (var spec in layout.Planets)
                {
                    if (spec != null) spec.SetParentIndex(-1);
                }

                layout.FormatVersion = 2;
                Log.Info("Migrated layout v1 -> v2 (" + layout.Planets.Count +
                         " bodies, no moons retrofitted)");
                // Fall through: a v1 save must also take the v2 -> v3 step.
            }

            if (layout.FormatVersion == 2)
            {
                // v3 originally added a star and per-planet day cycles for the
                // Real Stars integration. That integration was removed, so the
                // step is now a version bump only.
                //
                // The version was NOT rolled back to 2. A v3 layout may already
                // exist on disk, and TryMigrate refuses anything newer than it
                // expects rather than regenerating over a live system -- so
                // lowering the number would lock those saves out entirely.
                // Unknown elements from the removed fields are ignored on read.
                layout.FormatVersion = 3;
                Log.Info("Migrated layout v2 -> v3 (version bump only, " +
                         layout.Planets.Count + " bodies unchanged)");
                // Fall through to the v3 -> v4 step.
            }

            if (layout.FormatVersion == 3)
            {
                // v4 adds a system archetype and belts. Belts are NOT
                // retrofitted: they would drop hundreds of asteroids into space
                // an existing save has already been flown through and built in.
                // The archetype label is cosmetic, so an old system simply
                // reports Standard.
                if (string.IsNullOrEmpty(layout.Archetype)) layout.Archetype = "Standard";
                if (layout.Belts == null) layout.Belts = new List<BeltSpec>();

                layout.FormatVersion = 4;
                Log.Info("Migrated layout v3 -> v4 (archetype set to " + layout.Archetype +
                         ", no belts retrofitted, " + layout.Planets.Count +
                         " bodies unchanged)");
                // Fall through to the v4 -> v5 step.
            }

            if (layout.FormatVersion == 4)
            {
                // v5 adds the Real Stars star, per-planet day cycles, and
                // Singularity systems. NONE of it is retrofitted, and the
                // reasons differ enough to be worth writing down:
                //
                //   * A black hole cannot be added to a live system at all. It
                //     belongs at the origin with several thousand kilometres of
                //     clearance, and every planet in an existing save is
                //     already inside that.
                //
                //   * A star at the origin WOULD be harmless -- the origin is
                //     empty by construction. It is still not added, because
                //     Real Stars replaces the skybox sun: dropping a star into
                //     a running world moves where the light comes from, which
                //     re-lights every base and kills or revives solar arrays
                //     depending on which way they happen to face. That is a
                //     change to a world someone has built in, which is exactly
                //     what this migration path exists to refuse.
                //
                //   * Day cycles are left alone for the same reason at a
                //     smaller scale.
                //
                // Star stays null, which is what StarIntegration checks, so the
                // integration simply does nothing on a migrated world. A fresh
                // world or /procsys reseed gets all three.
                layout.Star = null;

                foreach (var spec in layout.Planets)
                {
                    if (spec == null) continue;
                    // Mark pre-existing bodies as already handled so the
                    // integration never pushes a cycle to a world that was
                    // generated without one.
                    spec.CycleApplied = true;
                }

                layout.FormatVersion = 5;
                Log.Info("Migrated layout v4 -> v5 (no star, no day cycles, no singularity " +
                         "retrofitted; " + layout.Planets.Count + " bodies unchanged). " +
                         "Reseed for a star.");
                // Fall through to the v5 -> v6 step.
            }

            if (layout.FormatVersion == 5)
            {
                // v6 adds SystemLayout.Centre, and exists because v5 could put
                // a star -- or a black hole -- on the world origin, which is
                // where the game spawns the player. A v5 world that already
                // generated a star has one sitting on top of the spawn point.
                //
                // Centre is left at zero, which is correct for every v5 layout:
                // v5 never offset a system, so its bodies really are arranged
                // around the origin. Nothing moves.
                //
                // The star is a different matter. If one was spawned by a v5
                // build it is AT the origin and it is lethal, and unlike every
                // other migration in this mod the conservative act is not to
                // leave it alone. It is dropped from the layout so the world
                // stops trying to own it; the entity itself has to go through
                // /procsys reseed, or be deleted with the admin tools.
                if (layout.Star != null)
                {
                    bool atOrigin = layout.Star.GetCenter().Length() < 1000.0;
                    if (atOrigin && layout.Star.Spawned)
                        Log.Error("MIGRATION: this world has a v5 star ON THE WORLD ORIGIN, " +
                                  "which is the player spawn point. It will burn anyone who " +
                                  "respawns. The layout no longer references it -- delete the " +
                                  "star with the admin tools, or /procsys reseed, to be rid " +
                                  "of the entity.");
                    if (atOrigin) layout.Star = null;
                }

                layout.FormatVersion = 6;
                Log.Info("Migrated layout v5 -> v6 (system centre set to the world origin, " +
                         layout.Planets.Count + " bodies unchanged)");
                return true;
            }

            return false;
        }

        /// <summary>
        /// Give each planet in the freshly generated layout its ore variant.
        ///
        /// Server-side, once, on a new layout only. Everything it decides ends
        /// up in PlanetSpec.Generator, which is already persisted and already
        /// replicated, so nothing new has to be saved or sent.
        ///
        /// Never throws. If any of this fails the layout simply keeps its base
        /// archetypes, which is exactly the world a subscriber with the setting
        /// Off would have had.
        /// </summary>
        private void ApplyOreRandomization(ValidatedConfig cfg)
        {
            try
            {
                if (cfg == null || _layout == null || _layout.Planets == null) return;

                string mode = cfg.OreRandomization;
                if (string.IsNullOrEmpty(mode) || mode == OreVariants.ModeOff) return;

                if (!OreVariants.HasRun || OreVariants.RegisteredCount == 0)
                {
                    Log.Info("OreRandomization is " + mode + " but no variant definitions were " +
                             "registered, so the system keeps its shipped ore tables.");
                    return;
                }

                // The start is picked on the UNTOUCHED archetypes, before
                // anything is reassigned, and then protected. Picking it
                // afterwards would rank a world on ore that had just been
                // taken off it.
                int startIndex = -1;
                try
                {
                    StartPicker.Pick best = StartPicker.Best(_layout);
                    if (best != null && best.Body != null)
                        startIndex = _layout.Planets.IndexOf(best.Body);
                }
                catch (Exception ex)
                {
                    // Not fatal. Without a start index Reassign treats every
                    // body alike, and the system-scope guarantee still runs.
                    Log.Error("OreRandomization: could not identify the starting planet; " +
                              "no body will be given special protection.", ex);
                }

                int assigned;
                int reverted = OreVariants.AssignVariants(
                    mode, _layout.Planets, startIndex, out assigned);

                Log.Info("OreRandomization " + mode + ": " + assigned + " of " +
                         _layout.Planets.Count + " bodies given their own ore table" +
                         (reverted > 0 ? ", " + reverted + " reverted to keep the system complete" : "") +
                         (startIndex >= 0 ? ", start protected" : "") + ".");
            }
            catch (Exception ex)
            {
                Log.Error("OreRandomization failed; the system keeps its shipped ore tables.", ex);
            }
        }

        private int ResolveSeed(ValidatedConfig config)
        {
            try
            {
                int configSeed = config != null ? config.Seed : 0;

                int stored;
                if (!MyAPIGateway.Utilities.GetVariable(StorageKeySeed, out stored)) stored = 0;

                int world = 0;
                var settings = MyAPIGateway.Session?.SessionSettings;
                if (settings != null) world = settings.ProceduralSeed;

                string source;
                int seed = ChooseSeed(configSeed, stored, world, MintSeed, out source);

                Log.Info("Seed " + seed + " (" + source + ")");

                // A minted seed is written back immediately. The layout carries
                // it too and is never regenerated, so this is belt and braces --
                // but it is also what /procsys seed reads, and what a reseed
                // with no argument would otherwise have to invent again.
                if (source == MintedSource && seed != stored)
                {
                    try { MyAPIGateway.Utilities.SetVariable(StorageKeySeed, seed); }
                    catch (Exception ex) { Log.Error("Could not store the new seed", ex); }
                }

                return seed;
            }
            catch (Exception ex)
            {
                Log.Error("Seed resolution failed, using fallback", ex);
                return FallbackSeed;
            }
        }

        /// <summary>
        /// The one place that decides which seed a new world is built from.
        ///
        /// WHY THIS IS A SEPARATE, PURE FUNCTION: because the version that
        /// lived inline was wrong for two years and nothing could see it.
        ///
        /// THE BUG IT FIXES. The last step used to be "or 1337". That constant
        /// was written as an unreachable safety net -- every world was assumed
        /// to carry a procedural seed of its own. It is not a safety net. It is
        /// the NORMAL PATH for most worlds:
        ///
        ///   Measured against the game's own files, THIRTEEN OF THE FIFTEEN
        ///   stock custom worlds ship ProceduralSeed = 0 -- Empty World, Star
        ///   System, Home System, Earth Planet, Alien Planet, Moon Base and the
        ///   rest. Only Lone Survivor and Red Ship carry one.
        ///
        /// So every player who started from one of those, left the config seed
        /// at its default and never ran /procsys seed, got seed 1337. The same
        /// seventeen worlds, the same names, in the same places, as everybody
        /// else -- from a mod whose first promise is that the system comes from
        /// their world. It was found in a load-order test log: "Config loaded:
        /// seed=0" three lines above "Generated new system from seed 1337",
        /// with ProceduralSeed = 0 in the session settings dump above both.
        ///
        /// Now the last step MAKES a seed and stores it, so a world with
        /// nothing to offer gets its own system instead of the shared one.
        ///
        /// <paramref name="mint"/> is passed in rather than called directly so
        /// the offline regression can prove the branches, and prove that the
        /// last one is not a constant.
        /// </summary>
        public static int ChooseSeed(int configSeed, int storedSeed, int worldSeed,
                                     Func<int> mint, out string source)
        {
            // The operator's own choice wins over everything: this is how a
            // system is locked to a known seed regardless of the save.
            if (configSeed != 0)
            {
                source = "from the config file";
                return configSeed;
            }

            // Then whatever this world already settled on, so a seed survives
            // reloads and /procsys seed.
            if (storedSeed != 0)
            {
                source = "stored in this world";
                return storedSeed;
            }

            // Then the world's own procedural seed, when it has one.
            if (worldSeed != 0)
            {
                source = "from the world's procedural seed";
                return worldSeed;
            }

            int minted = mint != null ? mint() : 0;

            // ZERO IS NOT A SEED anywhere in this mod -- every check above
            // reads it as "nothing set" -- so a minted zero would be minted
            // again on the next load and the world would never settle.
            if (minted == 0) minted = FallbackSeed;

            source = MintedSource;
            return minted;
        }

        /// <summary>
        /// A seed for a world that has none.
        ///
        /// Guid rather than a clock: two players starting Empty World in the
        /// same second must not get the same system, and that is exactly the
        /// failure this whole change is about.
        /// </summary>
        private static int MintSeed()
        {
            return Guid.NewGuid().GetHashCode();
        }

        internal const string MintedSource = "made for this world and stored";

        /// <summary>
        /// Used only when seed resolution THREW. Not a normal path any more --
        /// see ChooseSeed for what it used to be.
        /// </summary>
        private const int FallbackSeed = 1337;

        /// <summary>
        /// Destroy all existing planet entities, wipe the layout and persisted
        /// data, then generate and spawn a fresh system from the given seed.
        ///
        /// Deliberately synchronous and disruptive -- the command handler
        /// already showed the confirmation warning before calling this.
        /// </summary>
        // ===================================================================
        //  Per-player GPS preferences
        // ===================================================================

        private const string StorageKeyGpsPrefs = "ProcSys_GpsPrefs_v1";

        /// <summary>
        /// Remember each player's theme and marker visibility across reloads.
        ///
        /// These used to live only in memory, so /procsys theme lasted exactly
        /// as long as the session and every player was silently reset to the
        /// server default on the next load. A preference that does not survive
        /// a reload is not really a preference.
        ///
        /// Stored as one flat string rather than XML or protobuf: it is a
        /// handful of numbers per player, it has to survive being read by a
        /// build that does not know a future field, and a human debugging a
        /// save should be able to read it.
        ///
        ///     identity|theme|r,g,b|kinds ; identity|theme|r,g,b|kinds ...
        /// </summary>
        private void SaveGpsPreferences()
        {
            if (!_isServer || _gps == null) return;
            try
            {
                var sb = new System.Text.StringBuilder();
                foreach (long id in _gps.IdentitiesWithPreferences())
                {
                    GpsTheme theme; VRageMath.Color mono; MarkerKinds kinds;
                    if (!_gps.TryGetPreference(id, out theme, out mono, out kinds)) continue;
                    if (sb.Length > 0) sb.Append(';');
                    sb.Append(id).Append('|').Append((int)theme).Append('|')
                      .Append(mono.R).Append(',').Append(mono.G).Append(',').Append(mono.B)
                      .Append('|').Append((int)kinds);
                }
                MyAPIGateway.Utilities.SetVariable(StorageKeyGpsPrefs, sb.ToString());
            }
            catch (Exception ex) { Log.Error("Failed to save GPS preferences", ex); }
        }

        private void LoadGpsPreferences()
        {
            if (!_isServer || _gps == null) return;
            try
            {
                string blob;
                if (!MyAPIGateway.Utilities.GetVariable(StorageKeyGpsPrefs, out blob) ||
                    string.IsNullOrWhiteSpace(blob))
                    return;

                int restored = 0;
                foreach (string entry in blob.Split(';'))
                {
                    if (string.IsNullOrWhiteSpace(entry)) continue;
                    string[] f = entry.Split('|');
                    if (f.Length < 4) continue;

                    long id; int themeI, kindsI;
                    if (!long.TryParse(f[0], out id)) continue;
                    if (!int.TryParse(f[1], out themeI)) continue;
                    if (!int.TryParse(f[3], out kindsI)) continue;

                    string[] rgb = f[2].Split(',');
                    int r = 220, g = 220, b = 220;
                    if (rgb.Length == 3)
                    {
                        int.TryParse(rgb[0], out r);
                        int.TryParse(rgb[1], out g);
                        int.TryParse(rgb[2], out b);
                    }

                    _gps.RestorePreference(id, (GpsTheme)themeI,
                                           new VRageMath.Color(r, g, b), (MarkerKinds)kindsI);
                    restored++;
                }
                if (restored > 0) Log.Info("Restored GPS preferences for " + restored + " player(s)");
            }
            catch (Exception ex)
            {
                // A malformed blob must never stop the world loading. Worst
                // case everyone gets the server default, which is where they
                // would have been anyway.
                Log.Error("Failed to read GPS preferences -- using defaults", ex);
            }
        }

        /// <summary>
        /// Smallest positional sweep window, in metres.
        ///
        /// The window is normally the body's own diameter. PlanetSpec.Size IS A
        /// DIAMETER IN METRES -- SystemLayout says so on the line above the
        /// field -- and treating it as kilometres here would produce a window of
        /// 60,000 to 120,000 km against orbits 800 km apart. That would destroy
        /// the whole system and any neighbouring mod's planets with it.
        ///
        /// Five kilometres is the floor for a body whose recorded size is
        /// useless. At the widest, a 120 km body gives a 120 km window against a
        /// minimum 800 km orbit gap: 15%, comfortably short of the next orbit.
        /// </summary>
        private const double MinSweepWindow = 5000.0;

        /// <summary>
        /// The subtype Real Stars gives every star it spawns.
        ///
        /// Not a guess and not a convention that might change quietly: its
        /// API_SpawnStar is a single line, SpawnPlanet("RealStar", 19000f,
        /// MyRandom.Instance.Next(), position), so the name and the 19 km voxel
        /// size are both fixed by the call itself. PlanetGeometry.RealStarVoxelSize
        /// is the other half of the same fact.
        /// </summary>
        public const string StarGenerator = "RealStar";

        /// <summary>
        /// How far from a star's recorded position to look for it.
        ///
        /// 60 km, matching StarIntegration.StarSearchRadius, and deliberately
        /// NOT the star's radius: the body is 19 km across wherever the radius
        /// says the light reaches, and it does not move after it is spawned.
        /// </summary>
        private const double StarSweepWindow = 60000.0;

        /// <summary>
        /// Remove every star in the world that no StarSpec claims.
        ///
        /// A star is the one body in this mod that can be orphaned without
        /// leaving a trace anywhere: it carries no name of ours, the layout
        /// records its id as best-effort, and until this pass a reseed would
        /// refuse to sweep for it. So a world can accumulate them, and because
        /// they are placed on an inner orbit they accumulate IN THE SAME PLACE.
        ///
        /// Only bodies carrying Real Stars' own subtype are touched, and only
        /// ones no live StarSpec points at -- a star an admin placed by hand
        /// through Real Stars' tools looks exactly like one of ours, so this is
        /// called from the reseed path and from /procsys star clean, where the
        /// person asking has said what they want, and never on its own.
        /// </summary>
        private static int SweepStrayStars(SystemLayout layout)
        {
            try
            {
                var claimed = new HashSet<long>();
                if (layout != null)
                {
                    layout.NormaliseStars();
                    foreach (StarSpec s in layout.Stars)
                        if (s != null && s.EntityId != 0) claimed.Add(s.EntityId);
                    if (layout.Planets != null)
                        foreach (var p in layout.Planets)
                            if (p != null && p.EntityId != 0) claimed.Add(p.EntityId);
                }

                var entities = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(entities, e => e is Sandbox.Game.Entities.MyPlanet);

                var doomed = new List<Sandbox.Game.Entities.MyPlanet>();
                foreach (var entity in entities)
                {
                    var planet = entity as Sandbox.Game.Entities.MyPlanet;
                    if (planet == null || planet.Closed || planet.MarkedForClose) continue;
                    if (claimed.Contains(planet.EntityId)) continue;
                    if (!GeneratorMatches(planet, StarGenerator)) continue;
                    doomed.Add(planet);
                }

                int removed = 0;
                foreach (var planet in doomed)
                    if (ReleaseVoxel(planet, "stray star")) removed++;
                return removed;
            }
            catch (Exception ex)
            {
                Log.Error("Stray star sweep failed", ex);
                return 0;
            }
        }

        /// <summary>
        /// How many stars are in the world that no StarSpec claims. Read-only
        /// counterpart of SweepStrayStars, for /procsys star to report with.
        /// </summary>
        public static int CountStrayStars(SystemLayout layout)
        {
            try
            {
                var claimed = new HashSet<long>();
                if (layout != null)
                {
                    layout.NormaliseStars();
                    foreach (StarSpec s in layout.Stars)
                        if (s != null && s.EntityId != 0) claimed.Add(s.EntityId);
                }

                var entities = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(entities, e => e is Sandbox.Game.Entities.MyPlanet);

                int n = 0;
                foreach (var entity in entities)
                {
                    var planet = entity as Sandbox.Game.Entities.MyPlanet;
                    if (planet == null || planet.Closed || planet.MarkedForClose) continue;
                    if (claimed.Contains(planet.EntityId)) continue;
                    if (GeneratorMatches(planet, StarGenerator)) n++;
                }
                return n;
            }
            catch (Exception ex)
            {
                Log.Error("Stray star count failed", ex);
                return 0;
            }
        }

        /// <summary>
        /// /procsys star clean. Returns how many were removed.
        /// </summary>
        public static int CleanStrayStars(SystemLayout layout)
        {
            return SweepStrayStars(layout);
        }

        /// <summary>
        /// Take one voxel body out of the world FOR GOOD.
        ///
        /// RemoveEntity ALONE DOES NOT DO THIS. It takes the body out of the
        /// entity list; it does not release it. Close() is what actually ends
        /// it, and it was never being called -- which is a large part of why
        /// "reseed does not remove planets" was a real report rather than a
        /// misunderstanding.
        ///
        /// THE TYPE CHECK IS NOT DEFENSIVE PADDING. Reseed is irreversible and
        /// admin-gated, and it acts on EntityIds read out of a saved layout.
        /// A stale id, or one from a layout written by a different build, can
        /// resolve to whatever the engine has since given that number -- a
        /// player's grid, or a character. Without this test the command would
        /// delete it. Only voxel bodies are ever touched.
        /// </summary>
        private static bool ReleaseVoxel(IMyEntity entity, string what)
        {
            if (entity == null) return false;

            try
            {
                // Already going. Not an error, and not ours to do twice.
                if (entity.Closed || entity.MarkedForClose) return false;

                if (!(entity is Sandbox.Game.Entities.MyPlanet) && !(entity is IMyVoxelBase))
                {
                    Log.Error("Reseed refused to remove " + what + ": entity " +
                              entity.EntityId + " is a " + entity.GetType().Name +
                              ", not a voxel body. A stale id in the layout is the " +
                              "likely cause. Nothing was deleted.", null);
                    return false;
                }

                MyAPIGateway.Entities.RemoveEntity(entity);
                entity.Close();
                return true;
            }
            catch (Exception ex)
            {
                // Log and carry on: remove as many as possible.
                Log.Error("Failed to remove " + what, ex);
                return false;
            }
        }

        /// <summary>
        /// Find one body and end it, by id where there is one and by position
        /// where there is not.
        /// </summary>
        /// <summary>
        /// Is this planet the one our layout is talking about?
        ///
        /// THE POSITIONAL SWEEP USED TO SKIP THIS QUESTION, and that was the
        /// most dangerous line in the mod. It took the nearest MyPlanet inside
        /// the window and deleted it, with no test for who made it. On a world
        /// with one planet mod that is nearly always right. On a subscriber's
        /// world with eighty-one planet generators loaded it is a coin toss,
        /// and losing the toss means a reseed permanently deletes somebody
        /// else's planet, logged as a success.
        ///
        /// The spawn side already refuses to place a body on top of a planet
        /// this mod did not create -- see ExistingWorlds.BlockedAt. The destroy
        /// side had no matching guard. The asymmetry was the bug.
        ///
        /// AN UNNAMED GENERATOR MEANS NO SWEEP. Refusing leaves an orphan we
        /// cannot match, which is visible, recoverable and logged. Deleting a
        /// stranger's planet is none of those things.
        /// </summary>
        private static bool GeneratorMatches(Sandbox.Game.Entities.MyPlanet planet, string expected)
        {
            if (planet == null || string.IsNullOrEmpty(expected)) return false;
            try
            {
                var generator = planet.Generator;
                return generator != null &&
                       string.Equals(generator.Id.SubtypeName, expected, StringComparison.Ordinal);
            }
            catch (Exception)
            {
                // A planet that will not say what made it is not one we can
                // claim.
                return false;
            }
        }

        private static bool DestroyBody(long entityId, Vector3D centre, double window,
                                        string what, string expectedGenerator)
        {
            // ---- by id, when we have one -----------------------------------
            if (entityId != 0)
            {
                try
                {
                    IMyEntity entity;
                    if (MyAPIGateway.Entities.TryGetEntityById(entityId, out entity) && entity != null)
                    {
                        if (ReleaseVoxel(entity, what)) return true;
                    }
                }
                catch (Exception ex) { Log.Error("Lookup failed for " + what, ex); }

                // Fall through. An id that no longer resolves is exactly the
                // case the sweep exists for.
            }

            // ---- by position, when the id is missing or stale ---------------
            if (window <= 0.0) return false;

            if (string.IsNullOrEmpty(expectedGenerator))
            {
                Log.Info("Reseed: " + what + " could not be matched by id, and the layout " +
                         "does not record which generator made it, so the sweep is refused. " +
                         "Nothing was deleted. An unmatched body left in the world is the " +
                         "safe outcome; deleting whichever planet happens to be nearest is " +
                         "not, on a world with other planet mods in it.");
                return false;
            }

            try
            {
                var entities = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(entities, e => e is Sandbox.Game.Entities.MyPlanet);

                Sandbox.Game.Entities.MyPlanet best = null;
                double bestDistance = window;

                foreach (var entity in entities)
                {
                    var planet = entity as Sandbox.Game.Entities.MyPlanet;
                    if (planet == null || planet.Closed || planet.MarkedForClose) continue;

                    // Somebody else's world is not a candidate at any distance.
                    if (!GeneratorMatches(planet, expectedGenerator)) continue;

                    double d = Vector3D.Distance(planet.PositionComp.GetPosition(), centre);
                    if (d < bestDistance) { bestDistance = d; best = planet; }
                }

                if (best == null) return false;

                if (ReleaseVoxel(best, what + " (found by position)"))
                {
                    Log.Info("Reseed: " + what + " had no usable id and was matched by " +
                             "position, " + (bestDistance / 1000.0).ToString("0.0") +
                             " km from where the layout recorded it");
                    return true;
                }
            }
            catch (Exception ex) { Log.Error("Positional sweep failed for " + what, ex); }

            return false;
        }

        private void DoReseed(int newSeed)
        {
            if (!_isServer) return;

            // RE-READ THE CONFIG FROM DISK.
            //
            // Reseed means "build me a new system from my current settings", and
            // until now it did not honour that. _config was read once during
            // LoadData and never again, so anything changed since -- by hand in
            // the XML, or from the Rich HUD settings menu -- was silently
            // ignored and the reseed quietly used the values from world load.
            //
            // That is exactly what it looks like when it bites: raise
            // MaxPlanets, reseed, get the old planet count, and find nothing in
            // the log to explain why. Nothing errored. It just did not listen.
            //
            // Deliberately NOT re-applied here: the GPS defaults and the Real
            // Stars registration. Those are runtime state a player may have
            // changed with /procsys gps or /procsys theme, and wanting a new
            // system is not a reason to overwrite their display choices.
            ValidatedConfig reloaded = ConfigIO.Load();
            if (reloaded != null)
            {
                _config = reloaded;
                SystemMapData.PublishConfig(_config);

                // These are cached at load and drive spawning, so they have to
                // follow the config they were taken from. Leaving them stale
                // would pace the new system by the old settings.
                _syncIntervalTicks = _config.SyncIntervalTicks;
                _beltRocksPerBatch = _config.BeltRocksPerBatch;
                _spreadSpawn       = _config.SpreadPlanetSpawn;
                _planetsPerBatch   = _config.PlanetsPerBatch;

                Log.Info("Reseed: config re-read from disk. Using planets=" +
                         _config.MinPlanets + "-" + _config.MaxPlanets +
                         " size=" + (int)(_config.MinPlanetSize / 1000f) + "-" +
                         (int)(_config.MaxPlanetSize / 1000f) + "km.");
            }

            // The mod set can have changed since BeforeStart -- someone adding
            // the black hole mod and then reseeding is the obvious case, and it
            // is the whole reason reseed exists as a command. Re-resolve rather
            // than reusing what was true at load.
            ModCompat.Scan();
            ResolveOptionalContent(_config);

            // Re-discover too. Someone installing a planet mod and then
            // reseeding is the main way this feature gets used after the first
            // world, and Apply rebuilds the pools from the configured baseline
            // rather than appending to whatever the last run produced.
            PlanetDiscovery.Apply(_config);

            // The star is an entity like any other and has to go with the rest.
            // Leaving it would put the new system's star next to the old one.
            //
            // It goes through DestroyBody like everything else. It used to have
            // its own copy of this code, which meant it also had its own copy of
            // every bug in it -- and it is the ONE body whose EntityId
            // SystemLayout documents as best-effort, so it needed the positional
            // fallback more than anything else did.
            // EVERY star, one per system. A reseed that removed only the first
            // would leave the other systems' stars burning over a system that
            // no longer exists, with nothing in the new layout able to find
            // them again -- the same orphan the planet loop below exists to
            // prevent, and the star is the body whose id SystemLayout already
            // documents as best-effort.
            if (_layout != null)
            {
                _layout.NormaliseStars();

                int stars = 0;
                foreach (StarSpec s in _layout.Stars)
                {
                    if (s == null) continue;
                    if (DestroyBody(s.EntityId,
                                    s.HasCenter ? s.GetCenter() : s.Position.ToVector3D(),
                                    // The window is the star's VOXEL size, not its
                                    // radius. A star's radius is a visual and
                                    // gameplay figure up to 900 km; the thing in the
                                    // world is a 19 km body that has not moved since
                                    // we put it there, and a sweep window of 1,800 km
                                    // is a window wide enough to reach a star an
                                    // admin placed themselves.
                                    StarSweepWindow,
                                    // "RealStar", NOT NULL, AND THAT IS THE WHOLE
                                    // BUG.
                                    //
                                    // This used to pass null with a comment saying
                                    // the star belongs to Real Stars, so we cannot
                                    // name the generator that made it and must
                                    // therefore match by id or not at all. The
                                    // premise was wrong. Real Stars' API_SpawnStar
                                    // is one line -- SpawnPlanet("RealStar", 19000f,
                                    // ...) -- so every star it has ever made carries
                                    // that subtype, and it is in the generator list
                                    // this mod already prints at load.
                                    //
                                    // Refusing the positional sweep meant a star
                                    // whose id had gone stale survived the reseed
                                    // while the new layout spawned another one, and
                                    // reseeds are cheap. Stars are placed on an
                                    // inner orbit 1,000 to 7,000 km out, so the
                                    // second one lands within a few hundred km of
                                    // the first often enough -- and with visual radii
                                    // of several hundred km, two stars a few hundred
                                    // km apart are two stars inside each other.
                                    "star", StarGenerator))
                        stars++;
                }
                if (stars > 0) Log.Info("Removed " + stars + " star(s)");

                // Anything left carrying that subtype is a star this reseed did
                // not account for: from an older build, from a reseed that ran
                // before this sweep existed, or from a spawn the world never
                // saved. It is not ours to keep and nothing in the new layout
                // will ever refer to it again.
                int strays = SweepStrayStars(_layout);
                if (strays > 0)
                    Log.Info("Reseed: removed " + strays + " stray star(s) left over from " +
                             "before this reseed. They belonged to no system.");
            }

            // Destroy every body that belongs to our layout.
            if (_layout != null)
            {
                int removed = 0, orphaned = 0;
                foreach (var spec in _layout.Planets)
                {
                    if (spec == null || !spec.Spawned) continue;

                    // NO "spec.EntityId == 0" SKIP HERE, and that omission is
                    // the entire point.
                    //
                    // It used to skip them, and every one of those bodies
                    // survived the reseed with nothing left in the new layout
                    // that could ever find it again. That is every planet from a
                    // build before ids were recorded, every one whose Spawned
                    // flag was repaired by position rather than by id, and every
                    // one the save caught mid-spawn. Exactly the same bug had
                    // already been found and fixed once for belt rocks.
                    //
                    // DestroyBody falls back to a positional sweep when the id
                    // is missing or stale, so those bodies are found by where
                    // they are instead of by a number nobody wrote down.
                    // spec.Generator is what we ASKED the game to build here.
                    // A planet at this spot made by anything else is not ours,
                    // whatever the distance says.
                    if (DestroyBody(spec.EntityId, spec.GetCenter(),
                                    Math.Max(MinSweepWindow, spec.Size),
                                    spec.Name, spec.Generator))
                    {
                        removed++;
                    }
                    else if (spec.EntityId == 0)
                    {
                        orphaned++;
                    }
                }

                Log.Info("Reseed: removed " + removed + " body/bodies" +
                         (orphaned > 0
                            ? ", " + orphaned + " had no id and no body at their recorded position"
                            : ""));
            }

            // Belt and ring asteroids are entities too, and they were being
            // left behind: DoReseed removed the star and the planets, then
            // replaced _layout wholesale, taking every belt EntityId with it.
            // Up to a few hundred rocks stayed in the world on the old orbits
            // with nothing left that could ever find them again.
            if (_layout != null && _layout.Belts != null)
            {
                int rocks = 0;
                foreach (var belt in _layout.Belts)
                {
                    if (belt == null || belt.EntityIds == null) continue;
                    foreach (long id in belt.EntityIds)
                    {
                        if (id == 0) continue;
                        try
                        {
                            IMyEntity rock;
                            if (MyAPIGateway.Entities.TryGetEntityById(id, out rock) && rock != null)
                            {
                                if (ReleaseVoxel(rock, "belt rock " + id)) rocks++;
                            }
                        }
                        catch (Exception ex) { Log.Error("Failed to remove belt rock " + id, ex); }
                    }
                }
                if (rocks > 0) Log.Info("Removed " + rocks + " belt/ring asteroid(s)");
            }

            // Captured asteroids are entities too, and they leak the same way
            // the belt rocks used to: DoReseed replaces _layout wholesale, and
            // every EntityId in it goes with it. A nineteen-kilometre rock left
            // behind on an orbit nothing can find again is a worse version of
            // that bug than a belt pebble was.
            if (_layout != null && _layout.Asteroids != null)
            {
                int rocks = 0;
                foreach (var a in _layout.Asteroids)
                {
                    if (a == null || a.EntityId == 0) continue;
                    try
                    {
                        IMyEntity rock;
                        if (MyAPIGateway.Entities.TryGetEntityById(a.EntityId, out rock) && rock != null)
                        {
                            if (ReleaseVoxel(rock, "asteroid " + a.Name)) rocks++;
                        }
                    }
                    catch (Exception ex) { Log.Error("Failed to remove asteroid " + a.Name, ex); }
                }
                if (rocks > 0) Log.Info("Removed " + rocks + " captured asteroid(s)");
            }

            // Belt spawning latches off once a pass finds nothing left to do.
            // Without clearing it here the NEW system's belts never spawned
            // for the rest of the session.
            _beltsDone = false;
            _asteroidsDone = false;
            _planetsDone = false;
            _planetTarget = 0;

            // Clear persisted layout so reload doesn't resurrect old system.
            _hasSavedSnapshot = false;
            try
            {
                MyAPIGateway.Utilities.SetVariable(StorageKeyLayout, string.Empty);
                MyAPIGateway.Utilities.SetVariable(StorageKeySeed, newSeed);
            }
            catch (Exception ex) { Log.Error("Failed to clear storage during reseed", ex); }

            // Generate and spawn.
            _layout = SystemGenerator.Generate(newSeed, _config ?? new ModConfig().Validate());
            _layoutDirty = true;

            // Tell the clients, or their LCD maps keep drawing the system that
            // was just deleted. They asked for the layout once, at world load,
            // and nothing has volunteered another since. Sent again below when
            // spawning finishes, to correct the flags this copy cannot have.
            if (_net != null) _net.BroadcastLayout();
            Log.Info("Reseed: generated new system from seed " + newSeed +
                     " (" + _layout.Planets.Count + " bodies)");

            // SPAWN THE WAY FIRST GENERATION DOES, not all at once.
            //
            // This used to call SpawnMissing(_layout) unbudgeted, which puts the
            // whole 35-45 second single-frame stall back -- from inside a chat
            // command, on a live server, with players connected. The spreading
            // machinery already exists and BeforeStart already uses it; reseed
            // just was not going through it.
            //
            // _planetsDone and _planetTarget were cleared above, so the update
            // loop picks this up on its next pass exactly as it does on a fresh
            // world.
            _planetTarget = 0;
            foreach (var p in _layout.Planets)
                if (p != null && !p.Spawned) _planetTarget++;

            if (_spreadSpawn && _planetTarget > 0)
            {
                Log.Notify("Reseed: generating " + _planetTarget + " bodies -- they will " +
                           "appear over the next minute.", 8000);
                Log.Info("Reseed: spreading spawn of " + _planetTarget + " bodies across ticks");
            }
            else
            {
                int created = _spawner.SpawnMissing(_layout);
                _planetsDone = true;
                Log.Info("Reseed: spawned " + created + " bodies");
            }

            // GPS: tell manager to start over for all identities.
            if (_gps != null)
            {
                _gps.ForgetAll();
                _gps.SyncAll(_layout);
            }

            SaveData();
        }

        public override void SaveData()
        {
            // Guard hard: SaveData can fire after a failed init.
            if (_layout == null || !_isServer) return;

            try
            {
                byte[] packed = LayoutCodec.EncodeBytes(_layout);
                uint checksum = LayoutCodec.ComputeFnv1a(packed, packed.Length - 4);

                if (!_layoutDirty && _hasSavedSnapshot &&
                    packed.Length == _lastSavedLength && checksum == _lastSavedChecksum)
                {
                    return;
                }

                string encoded = LayoutCodec.Prefix + Convert.ToBase64String(packed);
                MyAPIGateway.Utilities.SetVariable(StorageKeyLayout, encoded);
                MyAPIGateway.Utilities.SetVariable(StorageKeySeed, _layout.Seed);

                _hasSavedSnapshot = true;
                _lastSavedLength = packed.Length;
                _lastSavedChecksum = checksum;
                _layoutDirty = false;
                Log.Debug("Layout persisted (" + packed.Length + " bytes packed)");
            }
            catch (Exception ex)
            {
                Log.Error("SaveData failed", ex);
            }
        }

        // ===================================================================
        //  UnloadData -- MUST NOT THROW
        // ===================================================================
        protected override void UnloadData()
        {
            // Read this before editing anything below.
            //
            // UnloadData runs inside MySession.UnloadDataComponents(), which
            // walks every session component in turn. If yours throws, the walk
            // ABORTS -- every component after you in the list never tears down,
            // MyDefinitionManager is left half-disposed, and the NEXT world
            // load dies in MyBlockVariantGroup.ResolveBlocks() with a
            // NullReferenceException that looks like it has nothing to do with
            // you. That is exactly the bug that Connector Alignment App
            // (3687605561) has, and it is why loading a second world in one
            // session was crashing.
            //
            // Therefore: every step below is independently try/caught, every
            // field is null-checked, and nothing is assumed to have been
            // initialised. UnloadData can be called even when LoadData threw.

            try
            {
                if (_joinHandler != null) _joinHandler.Unregister();
                if (_steer != null) _steer.Unregister();
            }
            catch (Exception ex)
            {
                Log.Error("PlayerJoinHandler teardown failed", ex);
            }

            try
            {
                if (_commands != null) _commands.Unregister();
            }
            catch (Exception ex)
            {
                Log.Error("CommandHandler teardown failed", ex);
            }

            try
            {
                if (_net != null) _net.Unregister();
            }
            catch (Exception ex)
            {
                Log.Error("Net teardown failed", ex);
            }

            try
            {
                if (_stars != null) _stars.Unload();
                if (_gasGiants != null) _gasGiants.Unload();
            }
            catch (Exception ex)
            {
                Log.Error("Real Stars teardown failed", ex);
            }

            try
            {
                if (_gps != null) _gps.Dispose();
            }
            catch (Exception ex)
            {
                Log.Error("GPS teardown failed", ex);
            }

            // THE STATICS GO FIRST, AND THAT ORDER IS THE POINT.
            //
            // These three outlive the session. _layout = null runs through the
            // property setter, which calls SystemMapData.Clear(); FleetData and
            // ForeignBodyWatch are static caches of their own. Anything left in
            // them is shown on the NEXT world's LCDs before that world's own
            // layout arrives.
            //
            // They used to sit at the bottom of the same try block as a call
            // into another mod's API. One throw from that call and all three
            // silently kept the old world's system. Nothing in the current code
            // can throw there, which is exactly the kind of safety that stops
            // being true when somebody adds a fourth teardown call above it.
            try
            {
                _layout = null;
                _hasSavedSnapshot = false;
                _syncPlayers.Clear();
                FleetData.Clear();
                ForeignBodyWatch.Clear();
            }
            catch
            {
            }

            try
            {
                if (_realSolarSystems != null) _realSolarSystems.Unload();
            }
            catch (Exception ex)
            {
                Log.Error("Real Solar Systems teardown failed", ex);
            }

            // Its own try. WaterApi.Unload unregisters a message handler, and a
            // handler still registered against a dead session is a reference
            // the next world inherits -- Water Mod broadcasts on that channel
            // in its BeforeStart, and the callback would run against cleared
            // state. The list clear below cannot be allowed to be skipped by a
            // throw from the unregister, or the reverse.
            try
            {
                if (_water != null) _water.Unload();
            }
            catch (Exception ex)
            {
                Log.Error("Water API teardown failed", ex);
            }

            try
            {
                if (_lava != null) _lava.Clear();
            }
            catch (Exception ex)
            {
                Log.Error("Lava heat teardown failed", ex);
            }

            try
            {
                _net = null;
                _joinHandler = null;
                _commands = null;
                _config = null;
                _gps = null;
                _spawner = null;
                _stars = null;
                _realSolarSystems = null;
                _gasGiants = null;
                _water = null;
                _lava = null;
            }
            catch
            {
            }

            try
            {
                Log.Info("UnloadData complete");
            }
            catch
            {
            }
        }
    }
}
