using System;
using System.Collections.Generic;
using System.Text;
using VRage.Game;
using VRage.Game.Components;
using VRageMath;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  EncounterDirector - the server-side executor.
    //
    //  Runs ONLY where IsServer is true. Gathers a world snapshot through
    //  GameBridge, hands it to the pure Scheduler, and carries out whatever
    //  the Scheduler asks for.
    //
    //  This file is the seam: it is allowed to know about both layers, but
    //  it contains no game API calls of its own - everything goes through
    //  GameBridge. That keeps the update-risk surface at exactly one file.
    // ==================================================================

    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public class EncounterDirector : MySessionComponentBase
    {
        private const string ConfigFile = "HopelessEncounters.xml";
        private const string ConfigKey = "HopelessEnc_Config";   // legacy, migrated then removed
        private const string StateKey = "HopelessEnc_State";
        private const int TicksPerSecond = 60;

        /// <summary>
        /// How long an adopted store may be unreadable before it is struck
        /// off. Long, on purpose: forgetting one costs a shop its whole
        /// history, and being wrong about it costs nothing but a record.
        /// </summary>
        private const double ForeignStationGraceSeconds = 1800.0;

        public static EncounterDirector Instance;

        /// <summary>Why nothing is happening. Read with /hope diag.
        /// Public so the relay can print it without the director having to
        /// know how it is formatted.</summary>
        public readonly SpawnDiary Diary = new SpawnDiary();

        private EncounterConfig _config;

        /// <summary>
        /// The live config, for callers that only need to READ it - the Rich
        /// HUD terminal decides which pages to offer from it. Null until the
        /// config has loaded, and null on any machine that is not the
        /// server, which is exactly when a caller should fall back to
        /// defaults rather than assume.
        /// </summary>
        public EncounterConfig Config { get { return _config; } }
        private SchedulerState _state;
        private DeterministicRandom _rng;

        private bool _active;
        private int _frameCounter;
        private int _framesPerTick = 30 * TicksPerSecond;
        private int _framesPerEconomyTick = 60 * TicksPerSecond;
        private int _fleetFrameCounter;
        private int _panelFrameCounter;
        private int _framesPerCruiseTick = 2 * TicksPerSecond;
        private int _economyFrameCounter;
        private double _lastSaveSeconds;

        // ---- lifecycle -----------------------------------------------

        public override void LoadData()
        {
            if (!GameBridge.IsServer) return;
            Instance = this;
        }

        public override void BeforeStart()
        {
            // Rich HUD is a CLIENT-side enhancement and is offered before
            // the server gate below, deliberately. Everything else in this
            // method is simulation and belongs to the server; this is the
            // one thing that has to happen on a machine with a screen, and
            // putting it after the return would mean it never ran for
            // anybody joining a dedicated server - which is most players.
            //
            // Returns quietly when Rich HUD is not installed, which is the
            // common case and not a failure.
            try { GameBridge.RichHudAttach(); }
            catch { /* never let an optional dependency stop the mod */ }

            if (!GameBridge.IsServer) return;

            // ==========================================================
            //  NOTHING IN HERE MAY TAKE THE GAME DOWN WITH IT.
            //
            //  An exception escaping a session component's BeforeStart is
            //  not a mod that failed - it is a game that crashed, with a
            //  dialog that names the mod and tells the player nothing
            //  useful. Most of the work below was already wrapped section
            //  by section, but the first block - the content scan, the
            //  config and the saved state - was not, and those are exactly
            //  the three that touch a file somebody else may have edited.
            //
            //  So the whole start-up runs inside one catch. If it fails the
            //  director simply never becomes active: no encounters, no
            //  economy, no crime, and a loud line in the log saying so. The
            //  world loads, the player keeps their save, and there is
            //  something to paste into a bug report.
            //
            //  Added after crash reports arrived against a build whose
            //  cause was not yet known, on the principle that the mod
            //  should fail by switching itself off.
            // ==========================================================
            try
            {
                StartServerSide();
            }
            catch (Exception e)
            {
                _active = false;
                GameBridge.Log(LogLevel.Error,
                    "THE DIRECTOR FAILED TO START and has switched itself off: " +
                    e.GetType().Name + ": " + e.Message);
                GameBridge.Log(LogLevel.Error,
                    "  The world is fine and your save is intact - this mod simply is not " +
                    "running. Please report this line, with the one above it.");
                if (e.StackTrace != null)
                    GameBridge.Log(LogLevel.Error, "  at " + e.StackTrace);
            }
        }

        /// <summary>
        /// Everything BeforeStart used to do inline. Split out so the whole
        /// of it can be wrapped in one place - see the comment above.
        /// </summary>
        private void StartServerSide()
        {
            // Definitions only exist once the session is up, so the content
            // scan belongs here and never in LoadData.
            GameBridge.ScanContent();

            LoadConfig();
            LoadState();
            RestoreSpawnedCharacters();

            _rng = new DeterministicRandom(_config.Seed);
            if (_state.RandomState != 0) _rng.Restore(_state.RandomState);

            _framesPerTick = (int)(_config.TickIntervalSeconds * TicksPerSecond);
            if (_framesPerTick < TicksPerSecond) _framesPerTick = TicksPerSecond;

            _framesPerEconomyTick = (int)(_config.EconomyTickSeconds * TicksPerSecond);
            if (_framesPerEconomyTick < TicksPerSecond) _framesPerEconomyTick = TicksPerSecond;

            // Floored at 30 frames, not 60: this one is allowed to run
            // faster than once a second, because it is the only thing
            // holding the traffic up.
            _framesPerCruiseTick = (int)(_config.CruiseIntervalSeconds * TicksPerSecond);
            if (_framesPerCruiseTick < 30) _framesPerCruiseTick = 30;

            // Which flight model this world runs. Decided ONCE, here,
            // from what is actually in the save - not from a setting a
            // player has to remember to change when they subscribe to
            // something. See AeroFlightTick.
            try { ResolveFlightModel(); }
            catch (Exception e)
            {
                _aeroActive = false;
                GameBridge.Log(LogLevel.Warn,
                    "Could not resolve the flight model: " + e.Message +
                    " Falling back to the ordinary one.");
            }

            _framesPerDriveTick = (int)(_config.GroundDriveIntervalSeconds * TicksPerSecond);
            if (_framesPerDriveTick < 30) _framesPerDriveTick = 30;

            _framesPerStaffTick = (int)(_config.PersonnelTickSeconds * TicksPerSecond);
            if (_framesPerStaffTick < 30) _framesPerStaffTick = 30;

            // Content packs, before anything is scheduled: an imported
            // rule has to exist before the first tick can pick it.
            try { RunMesImport(); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Error, "Content pack import threw: " + e.Message);
            }

            // Factions before wars: a war needs both sides to exist, and
            // half of them are ours to make.
            try { EnsureFactions(); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "Faction setup failed: " + e.Message);
            }

            GameBridge.CruiseIntervalSeconds = _config.CruiseIntervalSeconds;
            GameBridge.TradeUsesShip = _config.TradeUsesShipInventory;
            GameBridge.TradeReachMetres = _config.TradeReachMetres;

            DeclareFactionWars();

            if (_config.Crime.Enabled)
            {
                try
                {
                    if (!GameBridge.WatchForTheft(OnTheftReport))
                        GameBridge.Log(LogLevel.Warn,
                            "Could not hook the damage system. Grinding will not be noticed; " +
                            "emptied holds still will.");
                    RefreshWatchlist();
                }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Warn, "Crime setup failed: " + e.Message);
                }
            }

            try { RefreshSiteGates(); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "First occupancy survey failed: " + e.Message);
            }

            try { RefreshReach(); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "First reach survey failed: " + e.Message);
            }

            _active = true;
            GameBridge.Log(LogLevel.Info, string.Format(
                "Director online. {0} rule(s), {1} active encounter(s), tick every {2:F0}s.",
                _config.Rules.Count, _state.Active.Count, _config.TickIntervalSeconds));
        }

        protected override void UnloadData()
        {
            if (_active) SaveState();

            // Hand the other mod's delegates back. Leaving a registered
            // handler behind on unload is how two mods keep a dead
            // session alive in each other's tables.
            try { GameBridge.AeroDetach(); }
            catch { }

            Instance = null;
            _active = false;
        }

        public override void SaveData()
        {
            if (_active) SaveState();
        }

        public override void UpdateBeforeSimulation()
        {
            // The Rich HUD terminal is client-side and runs BEFORE the
            // _active gate, for the same reason RichHudAttach does: on a
            // machine that joined a dedicated server the director is not
            // active at all, and that is precisely where most players will
            // be looking at the menu. Silent and cheap without Rich HUD.
            try { HudTerminal.Tick(GameBridge.ElapsedSeconds); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "Rich HUD tick threw: " + e.Message);
            }

            if (!_active) return;

            // ACCUMULATE PLAY TIME for the grace period.
            //
            // Counted in ticks rather than from a stored timestamp because
            // the elapsed clock restarts every session: a world played for
            // twenty minutes an evening would never leave a grace period
            // measured from a session start, and one loaded once for two
            // hours would leave it instantly on the next load. Neither
            // matches what a player means by "the first half hour".
            //
            // Only while active, so a paused or client-side session does
            // not burn somebody's grace period for them.
            if (_state != null) _state.PlayedSeconds += 1.0 / 60.0;

            // THE SAME RULE AS BeforeStart, on every frame.
            //
            // Individual sections below carry their own catches, which is
            // right - a fleet tick that throws should not stop the economy.
            // This is the backstop for everything they do not cover: the
            // gates between them, the counters, and any path added later by
            // somebody who forgets. A tick that throws every frame would
            // otherwise be a crash sixty times a second.
            //
            // It disables itself after a run of failures rather than
            // logging forever. A mod spamming the log at 60 Hz is its own
            // kind of crash.
            try
            {
                Tick();
                _tickFailures = 0;
            }
            catch (Exception e)
            {
                _tickFailures++;
                if (_tickFailures <= 3)
                {
                    GameBridge.Log(LogLevel.Error, string.Format(
                        "The director's tick threw ({0} of {1}): {2}: {3}",
                        _tickFailures, MaxTickFailures, e.GetType().Name, e.Message));
                    if (e.StackTrace != null)
                        GameBridge.Log(LogLevel.Error, "  at " + e.StackTrace);
                }

                if (_tickFailures >= MaxTickFailures)
                {
                    _active = false;
                    GameBridge.Log(LogLevel.Error,
                        "THE DIRECTOR HAS SWITCHED ITSELF OFF after " + MaxTickFailures +
                        " failed ticks. The world keeps running without it. Please report " +
                        "the first error above.");
                }
            }
        }

        private int _tickFailures;

        /// <summary>How many consecutive failed ticks before the director
        /// stops trying. Enough to ride out a transient, few enough that a
        /// permanently broken build stops shouting.</summary>
        private const int MaxTickFailures = 20;

        /// <summary>The body of the per-frame update, so the whole of it can
        /// be wrapped in one place.</summary>
        private void Tick()
        {

            // The economy runs on its own clock. It is rate-based, so the
            // interval only changes how often prices visibly move.
            if (++_economyFrameCounter >= _framesPerEconomyTick)
            {
                _economyFrameCounter = 0;
                try { EconomyTick(); }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Error, "Economy tick threw: " + e.Message);
                }

                // Player shops share the economy's clock rather than getting
                // one of their own. They change when their owner changes
                // them, which is rare, and their stock is physical - read
                // off the crates - so there is nothing to simulate between
                // ticks, only something to publish.
                try { ShopTick(); }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Error, "Shop tick threw: " + e.Message);
                }
            }

            if (++_occupancyFrameCounter >= OccupancyPollFrames)
            {
                _occupancyFrameCounter = 0;
                try { RefreshSiteGates(); }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Error, "Occupancy survey threw: " + e.Message);
                }

                // Same cadence, same entity walk's worth of cost, and
                // RefreshReach throttles itself to RescanSeconds on top.
                try { RefreshReach(); }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Error, "Reach survey threw: " + e.Message);
                }
            }

            // Fleet command runs on the CRUISE clock, not a slower one:
            // these are ships a player is steering by hand, and a two-second
            // lag between pressing Move and the ship turning is the
            // difference between a command and a suggestion.
            if (_config.Fleet != null && _config.Fleet.Enabled &&
                ++_fleetFrameCounter >= FleetPollFrames)
            {
                _fleetFrameCounter = 0;
                try { FleetTick(); }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Error, "Fleet tick threw: " + e.Message);
                }
            }

            // The block readouts. A whole second of latency on a market
            // board is nothing - nobody is steering it - so this runs on
            // its own slow clock rather than the cruise one, and the redraw
            // interval is a config number because every redraw is a command.
            if (_config.Panels != null && _config.Panels.Enabled &&
                ++_panelFrameCounter >= PanelPollFrames)
            {
                _panelFrameCounter = 0;
                try { PanelTick(); }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Error, "Panel tick threw: " + e.Message);
                }
            }

            if (_config.Crime.Enabled && ++_crimeFrameCounter >= CrimePollFrames)
            {
                _crimeFrameCounter = 0;
                try
                {
                    PollForTheft();
                    RefreshJobs();
                    CheckBounties();
                    CheckMembership();
                }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Error, "Crime poll threw: " + e.Message);
                }
            }

            // THE AERODYNAMIC FLIGHT MODEL, and the only thing in this
            // mod that runs every single frame.
            //
            // It exists because a force lasts one physics frame while the
            // cruise tick below runs every two seconds. Flying with
            // forces - which is what lets Aerodynamic Physics actually
            // apply to this mod's traffic - therefore cannot live on the
            // cruise tick. See Aero.cs.
            //
            // It is OFF unless that mod is in this save. AeroActive is
            // resolved once, at BeforeStart, from what the world actually
            // contains; when it is false this is a single bool test per
            // frame and nothing else happens.
            if (_aeroActive)
            {
                try { AeroFlightTick(); }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Error, "Aero flight tick threw: " + e.Message);
                    _aeroActive = false;
                    GameBridge.Log(LogLevel.Warn, "Aerodynamic flight model switched OFF " +
                                                  "for this session; traffic reverts to the " +
                                                  "ordinary model.");
                }
            }

            // Airborne encounters are held up by this and nothing else. It
            // runs on its own short clock rather than the scheduler's - the
            // scheduler ticks every thirty seconds, and a freighter left
            // unattended for thirty seconds is a crater.
            if (++_cruiseFrameCounter >= _framesPerCruiseTick)
            {
                _cruiseFrameCounter = 0;
                try { CruiseTick(); }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Error, "Cruise tick threw: " + e.Message);
                }
            }

            // Ground vehicles steer on their own, slower clock. A rover
            // that misses an update coasts; a flyer that misses one falls.
            if (++_driveFrameCounter >= _framesPerDriveTick)
            {
                _driveFrameCounter = 0;
                try { DriveTick(); }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Error, "Drive tick threw: " + e.Message);
                }
            }

            // People walk on the slowest clock of the three. Nobody dies
            // of a missed footstep, and this is the tick most likely to be
            // doing nothing useful - see StaffTick.
            if (++_staffFrameCounter >= _framesPerStaffTick)
            {
                _staffFrameCounter = 0;
                try { StaffTick(); }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Error, "Staff tick threw: " + e.Message);
                }
            }

            if (++_requestFrameCounter >= RequestPollFrames)
            {
                _requestFrameCounter = 0;
                try { PollTransactionRequests(); }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Error, "Request poll threw: " + e.Message);
                }
            }

            if (++_rewardFrameCounter >= (int)(_config.Currency.RewardIntervalSeconds * TicksPerSecond))
            {
                _rewardFrameCounter = 0;
                try { RewardTick(); }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Error, "Reward tick threw: " + e.Message);
                }
            }

            if (++_frameCounter < _framesPerTick) return;
            _frameCounter = 0;

            try { RunTick(); }
            catch (Exception e)
            {
                // A scheduler bug must not take the session down. Log and keep ticking.
                GameBridge.Log(LogLevel.Error, "Tick threw: " + e.Message);
            }
        }

        /// <summary>
        /// Put the configured faction pairs at war.
        ///
        /// Without this, two fleets from different factions spawn nose to
        /// nose and do nothing: SE turrets fire on relations, and NPC
        /// factions are neutral to each other by default. A pair whose tags
        /// are not both present is skipped and said out loud - a war needs
        /// two sides, and half a war is worth knowing about.
        /// </summary>
        private void DeclareFactionWars()
        {
            if (_config.FactionWars == null || _config.FactionWars.Count == 0) return;

            int declared = 0, skipped = 0;

            for (int i = 0; i < _config.FactionWars.Count; i++)
            {
                var w = _config.FactionWars[i];
                if (w == null) continue;

                string a = GameBridge.ResolveFactionTag(w.TagA);
                string b = GameBridge.ResolveFactionTag(w.TagB);

                if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) ||
                    !GameBridge.DeclareWar(a, b))
                {
                    skipped++;
                    if (_config.VerboseLogging)
                        GameBridge.Log(LogLevel.Debug, string.Format(
                            "No war between '{0}' and '{1}': one side is not in this world.",
                            w.TagA, w.TagB));
                    continue;
                }

                declared++;
                GameBridge.Log(LogLevel.Info, "War declared: " + a + " vs " + b + ".");
            }

            if (skipped > 0)
            {
                GameBridge.Log(LogLevel.Info, string.Format(
                    "{0} faction war(s) active, {1} skipped for a missing side.", declared, skipped));
            }
        }

        // ==============================================================
        //  Economy
        // ==============================================================

        /// <summary>Grid ids of a live encounter, or null when it is gone.</summary>
        private List<long> GridsOf(long encounterId)
        {
            for (int i = 0; i < _state.Active.Count; i++)
            {
                var e = _state.Active[i];
                if (e != null && e.Id == encounterId) return e.GridEntityIds;
            }
            return null;
        }

        /// <summary>
        /// Record a freshly spawned station so it can be stocked, and stock it
        /// immediately rather than making the player wait for the first tick.
        /// </summary>
        private void RegisterStation(ActiveEncounter enc, string ruleName)
        {
            var rule = _config.FindRule(ruleName);
            if (rule == null || !rule.IsStation) return;

            var profile = Economy.FindProfile(_config.EconomyProfiles, rule.EconomyProfile);
            if (profile == null)
            {
                GameBridge.Log(LogLevel.Warn, "Station '" + ruleName +
                    "' has no usable economy profile; it will trade nothing.");
                return;
            }

            // A store block is a SIGN now, not a shop.
            //
            // This used to refuse to register a storeless station, which was
            // right when purchases went through MyStoreBlock and wrong the
            // moment stock became virtual. Trading is /hope buy within
            // TradeRangeMetres, the stock lives in the profile, and delivery
            // goes into the buyer's own inventory - none of which touches the
            // grid. Refusing here only meant most of the good station prefabs
            // in the game, which have no store block, could never be used.
            bool storeFront = GameBridge.HasStore(enc.GridEntityIds);

            var record = new StationRecord
            {
                EncounterId = enc.Id,
                RuleName = ruleName,
                ProfileName = profile.Name,
                Position = enc.Position,
                LastTickSeconds = GameBridge.ElapsedSeconds,
                FirstStockedSeconds = GameBridge.ElapsedSeconds,
                HasStoreFront = storeFront,
                Faction = rule.Faction ?? "",
                IsSyndicate = IsSyndicateTag(rule.Faction),
                SiteName = enc.SiteName ?? ""
            };

            Economy.Reconcile(profile, record);
            PriceRegion(record, profile);
            _state.Stations.Add(record);

            StockStation(record, profile, enc.GridEntityIds, 0.0);

            GameBridge.Log(LogLevel.Info, string.Format(
                "Station #{0} '{1}' open for business: profile '{2}', {3} line(s){4}.",
                enc.Id, ruleName, profile.Name, record.Lines.Count,
                storeFront ? "" : ", command-only (no store block to hang a sign on)"));
        }

        /// <summary>
        /// One pass over one station: observe what is left, restock by elapsed
        /// time, reprice, write back.
        /// </summary>
        private void StockStation(StationRecord record, EconomyProfile profile,
                                  List<long> grids, double elapsedSeconds)
        {
            double now = GameBridge.ElapsedSeconds;

            // A faction at war cannot resupply its posts at the usual rate,
            // because the routes between them are being shot at. Prices
            // already move; without this they moved for a shortage that
            // never actually happened, which is a war you can read about on
            // a price tag and never see on a shelf.
            if (_config.Crime.Enabled && IsAtWar(record.Faction))
                elapsedSeconds *= _config.Crime.WarRestockMultiplier;

            // Stock is OURS now, not a pile of items in a store block.
            //
            // That single change removes every problem this station code
            // ever had: no 6250-litre shelf to overflow, no conveyor to be
            // disconnected, no unloaded grid to misread as an empty shop,
            // and nothing for the game's own economy to reach into. The
            // warehouse is a number, and goods only become real at the
            // moment a player buys them.
            for (int i = 0; i < profile.Lines.Count; i++)
            {
                var line = profile.Lines[i];
                if (line == null || string.IsNullOrEmpty(line.Item)) continue;

                var state = record.Find(line.Item, line.Side);
                if (state == null) continue;

                // First sight fills the shelf; after that it is trade that
                // moves it, recorded at the moment of sale rather than
                // guessed at from a block.
                if (state.PricePerUnit <= 0 && state.Amount == 0 && state.Traded == 0)
                {
                    state.Amount = line.TargetAmount;
                    state.PricePerUnit = Economy.PriceFor(line, state.Amount, state.PriceMultiplier);
                    continue;
                }

                Economy.Restock(line, state, elapsedSeconds);
            }

            record.LastTickSeconds = now;
            record.StockScale = 1.0;

            // The store block is a shop FRONT: a sign, a catalogue, and
            // nothing purchasable with credits.
            if (grids != null) PublishCatalogue(record, profile, grids);
        }

        /// <summary>
        /// Put the price list somewhere a player standing at the station can
        /// read it - the store block's detail panel and every screen on the
        /// grid - and say plainly how to actually buy.
        /// </summary>
        /// <summary>
        /// Keep every open player shop's own store block current: mirror in
        /// whatever the owner listed through the vanilla store UI, then
        /// publish the counter back onto the block.
        ///
        /// The mirroring is the half worth explaining. Listing something
        /// used to mean typing "/hope list Ingot/Cobalt 250" - which
        /// requires knowing that cobalt ingots are called Ingot/Cobalt, a
        /// thing the game never shows you anywhere. The store block already
        /// has an item picker and a price field, built for exactly this, so
        /// the owner uses that and the mod reads what they chose. The chat
        /// commands still work and still win: a listing typed by hand is
        /// left alone, because somebody who typed it meant it.
        /// </summary>
        private void ShopTick()
        {
            var led = _state == null ? null : _state.Ledger;
            if (led == null || led.Shops.Count == 0) return;

            string ticker = _config.Currency.Ticker;

            for (int i = 0; i < led.Shops.Count; i++)
            {
                var shop = led.Shops[i];
                if (shop == null || !shop.Open) continue;

                MirrorStoreOffers(shop);
                PublishShopCounter(shop, ticker);
            }
        }

        /// <summary>
        /// Read the owner's vanilla store offers and turn them into listings.
        ///
        /// Anything already listed is untouched, whether it was typed or
        /// mirrored earlier - the price on our books stays the price on our
        /// books, so an owner who tuned a price with /hope list does not
        /// have it silently reverted by a stale offer on the block.
        /// </summary>
        private void MirrorStoreOffers(PlayerShop shop)
        {
            var offers = GameBridge.ReadStoreOffers(shop.GridEntityId);
            if (offers == null || offers.Count == 0) return;

            int added = 0;
            for (int i = 0; i < offers.Count; i++)
            {
                var o = offers[i];
                if (o == null || string.IsNullOrEmpty(o.Item)) continue;
                if (o.PricePerUnit <= 0) continue;

                bool selling = o.Side == ShopSide.Offer;
                if (shop.Find(o.Item, selling) != null) continue;

                Ledger.SetListing(shop, o.Item, selling, o.PricePerUnit,
                                  selling ? 0 : Math.Max(1, o.Quantity));
                added++;
            }

            if (added > 0)
            {
                GameBridge.Log(LogLevel.Info, string.Format(
                    "Shop '{0}' picked up {1} listing(s) from its store block. Set them in the " +
                    "block's own store screen; /hope list still overrides.", shop.Name, added));
                SaveState();
            }
        }

        private void PublishShopCounter(PlayerShop shop, string ticker)
        {
            var panel = new ShopPanelData
            {
                Kind = ShopKind.PlayerShop,
                Ticker = ticker,
                ShopName = shop.Name,
                Title = shop.Name
            };

            var sb = new StringBuilder();
            sb.AppendLine(shop.Name + "  -  a player shop");
            sb.AppendLine("Trading in " + _config.Currency.Name + " (" + ticker + ").");
            sb.AppendLine();

            for (int i = 0; i < shop.Listings.Count; i++)
            {
                var l = shop.Listings[i];
                if (l == null || string.IsNullOrEmpty(l.Item)) continue;

                // Stock is PHYSICAL here, unlike a station. What is for sale
                // is what is in the crates, so it is read rather than
                // remembered - a shelf that claims goods somebody already
                // hauled away is worse than an empty one.
                int qty = l.Selling
                    ? Math.Max(0, GameBridge.GetGridStock(shop.GridEntityId, l.Item))
                    : l.Wanted;

                panel.Entries.Add(new ShopPanelEntry(
                    l.Selling ? ShopSide.Offer : ShopSide.Order,
                    l.Item, l.Item, l.Price, qty));

                sb.AppendLine(string.Format("  {0} {1,-26} {2,6}  {3,10}",
                    l.Selling ? "sells" : "buys ", l.Item, qty,
                    Ledger.Format(Ledger.PriceToSparks(l.Price), ticker)));
            }

            sb.AppendLine();
            sb.AppendLine("Use the HOPECOIN section in this block's terminal.");
            sb.Append(ShopPanel.Render(panel));

            // A player shop is a player's grid, so nothing here may be
            // destructive: modOwned is false, which means the block keeps
            // its name and its own offers, and CustomData is merged.
            GameBridge.WriteStoreFront(new List<long> { shop.GridEntityId },
                                       shop.Name, sb.ToString(), false);
        }

        private void PublishCatalogue(StationRecord record, EconomyProfile profile, List<long> grids)
        {
            string ticker = _config.Currency.Ticker;

            var sb = new StringBuilder();
            sb.AppendLine(record.Label + "  -  " + profile.Name);
            sb.AppendLine("Trading in " + _config.Currency.Name + " (" + ticker + ").");
            sb.AppendLine("Space Engineers credits are not accepted here.");
            sb.AppendLine();
            sb.AppendLine("SELLING                          stock      price");

            for (int i = 0; i < record.Lines.Count; i++)
            {
                var l = record.Lines[i];
                if (l == null || l.Side != StoreSide.Offer) continue;
                sb.AppendLine(string.Format("  {0,-28} {1,7}  {2,10}",
                    l.Item, l.Amount, Ledger.Format(Ledger.PriceToSparks(l.PricePerUnit), ticker)));
            }

            bool anyOrder = false;
            for (int i = 0; i < record.Lines.Count; i++)
            {
                var l = record.Lines[i];
                if (l == null || l.Side != StoreSide.Order) continue;

                if (!anyOrder)
                {
                    sb.AppendLine();
                    sb.AppendLine("BUYING FROM YOU                  wanted     price");
                    anyOrder = true;
                }
                sb.AppendLine(string.Format("  {0,-28} {1,7}  {2,10}",
                    l.Item, l.Amount, Ledger.Format(Ledger.PriceToSparks(l.PricePerUnit), ticker)));
            }

            sb.AppendLine();
            sb.AppendLine("Or use the HOPECOIN section in this block's terminal.");
            sb.AppendLine("/hope buy <item> <qty>     /hope sell <item> <qty>");
            sb.AppendLine("/hope balance              /hope market");

            // The machine-readable half, for the terminal counter. It rides
            // in the same section as the text above, so a client already has
            // the prices the moment it has the block - no request, no
            // response, nothing to wait for when the panel opens.
            var panel = new ShopPanelData
            {
                Kind = ShopKind.Station,
                Ticker = ticker,
                Title = record.Label
            };
            for (int i = 0; i < record.Lines.Count; i++)
            {
                var l = record.Lines[i];
                if (l == null) continue;

                panel.Entries.Add(new ShopPanelEntry(
                    l.Side == StoreSide.Order ? ShopSide.Order : ShopSide.Offer,
                    l.Item, l.Item, l.PricePerUnit, l.Amount));
            }
            sb.AppendLine();
            sb.Append(ShopPanel.Render(panel));

            // IsForeign is the whole safety question here: a station the mod
            // spawned is furniture we may rewrite, and anything adopted from
            // the world is somebody else's block that we may only add to.
            GameBridge.WriteStoreFront(grids, record.Label + " [" + ticker + "]",
                                       sb.ToString(), !record.IsForeign);
        }

        private void EconomyTick()
        {
            // The whole economy in one gate. Somebody who does not want a
            // mod currency in their save switches this off and keeps the
            // encounters, the crime system and the factions.
            if (_config != null && !_config.EconomyEnabled) return;

            if (_config.EconomyProfiles.Count == 0) return;

            double now = GameBridge.ElapsedSeconds;
            int stocked = 0, dropped = 0;

            // ---- stations that exist but are not on the books ----
            EnsureStationsRegistered();

            // ---- this mod's own stations ----
            for (int i = _state.Stations.Count - 1; i >= 0; i--)
            {
                var record = _state.Stations[i];
                if (record == null) { _state.Stations.RemoveAt(i); continue; }

                List<long> grids;
                if (record.IsForeign)
                {
                    grids = new List<long> { record.GridEntityId };

                    // An unloaded grid and a destroyed one look identical
                    // from here, and treating the first as the second means
                    // an adopted shop loses everything the moment a player
                    // flies out of range - then comes back as a stranger
                    // with fresh prices and no trade history.
                    //
                    // So absence has to persist before it counts. Anything
                    // shorter than the grace window is assumed to be the
                    // game streaming, not a station going away.
                    if (!GameBridge.HasStore(grids))
                    {
                        if (record.MissingSinceSeconds <= 0.0)
                            record.MissingSinceSeconds = now;

                        if (now - record.MissingSinceSeconds < ForeignStationGraceSeconds) continue;

                        _state.Stations.RemoveAt(i);
                        dropped++;
                        GameBridge.Log(LogLevel.Info, "Forgot adopted grid " + record.GridEntityId +
                            " - unreadable for " + (ForeignStationGraceSeconds / 60.0).ToString("F0") +
                            " minutes.");
                        continue;
                    }

                    record.MissingSinceSeconds = 0.0;
                }
                else
                {
                    grids = GridsOf(record.EncounterId);
                    if (grids == null)
                    {
                        // The encounter is gone - destroyed or cleared. A
                        // station record that outlives its station would keep
                        // restocking a shop nobody can reach.
                        _state.Stations.RemoveAt(i);
                        dropped++;
                        continue;
                    }
                }

                var profile = Economy.FindProfile(_config.EconomyProfiles, record.ProfileName);
                if (profile == null) continue;

                Economy.Reconcile(profile, record);
                PriceRegion(record, profile);

                double elapsed = double.IsNegativeInfinity(record.LastTickSeconds)
                    ? 0.0 : Math.Max(0.0, now - record.LastTickSeconds);

                StockStation(record, profile, grids, elapsed);
                stocked++;
            }

            // ---- everything else with a store block ----
            if (_config.StockAllStores)
                AdoptForeignStores(now);

            if (_config.VerboseLogging && (stocked > 0 || dropped > 0))
            {
                GameBridge.Log(LogLevel.Debug, string.Format(
                    "Economy: {0} station(s) restocked, {1} dropped.", stocked, dropped));
            }
        }

        /// <summary>
        /// Open any station that is standing in the world without a record.
        ///
        /// Registration normally happens once, in the spawn callback. This is
        /// the recovery path for the cases where it did not: a world saved by
        /// a build whose callback never called RegisterStation, or a station
        /// whose record was dropped because its grid briefly went missing.
        ///
        /// Idempotent by construction - a station with a record is skipped -
        /// so it is safe to run on every economy tick.
        /// </summary>
        private void EnsureStationsRegistered()
        {
            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || enc.GridEntityIds.Count == 0) continue;

                var rule = _config.FindRule(enc.RuleName);
                if (rule == null || !rule.IsStation) continue;

                // An earlier build could adopt this mod's own station as if it
                // were a stranger's, under the default profile and the name
                // "(adopted)". Release it before registering it properly.
                bool onBooks = false;
                for (int j = _state.Stations.Count - 1; j >= 0; j--)
                {
                    var r = _state.Stations[j];
                    if (r == null) continue;

                    if (r.IsForeign)
                    {
                        if (!enc.GridEntityIds.Contains(r.GridEntityId)) continue;
                        _state.Stations.RemoveAt(j);
                        GameBridge.Log(LogLevel.Info, "Released grid " + r.GridEntityId +
                            " from the adopted list - it belongs to station rule '" +
                            enc.RuleName + "'.");
                        continue;
                    }

                    if (r.EncounterId == enc.Id) onBooks = true;
                }
                if (onBooks || enc.StationOpenFailed) continue;

                int before = _state.Stations.Count;
                RegisterStation(enc, enc.RuleName);

                // RegisterStation says why it declined. Remember that it did,
                // so the recovery pass does not repeat the complaint every
                // sixty seconds for the rest of the session.
                if (_state.Stations.Count == before) enc.StationOpenFailed = true;
            }
        }

        /// <summary>
        /// Find store blocks this mod did not place and put them on the books.
        ///
        /// This is the deliberate land-grab: it competes with the game's own
        /// restocker on vanilla economy stations. StockAllStores turns it off.
        /// </summary>
        private void AdoptForeignStores(double now)
        {
            var profile = Economy.FindProfile(_config.EconomyProfiles, _config.DefaultStoreProfile);
            if (profile == null) return;

            var known = new List<long>();
            for (int i = 0; i < _state.Stations.Count; i++)
            {
                var r = _state.Stations[i];
                if (r == null) continue;
                if (r.IsForeign) { known.Add(r.GridEntityId); continue; }

                var grids = GridsOf(r.EncounterId);
                if (grids != null) known.AddRange(grids);
            }

            // Anything a STATION RULE placed is ours whether or not it made it
            // onto the books. Without this, a station that failed to register
            // gets adopted a minute later under DefaultStoreProfile - it looks
            // like it worked, and it is trading the wrong goods at the wrong
            // prices under the name "(adopted)".
            for (int i = 0; i < _state.Active.Count; i++)
            {
                var e = _state.Active[i];
                if (e == null) continue;

                var r = _config.FindRule(e.RuleName);
                if (r == null || !r.IsStation) continue;

                known.AddRange(e.GridEntityIds);
            }

            var found = GameBridge.FindForeignStoreGrids(_config.StoreScanRadius, known);

            bool leaveMesAlone = _config.Mes == null || _config.Mes.LeaveMesStationsAlone;
            int leftAlone = 0;

            for (int i = 0; i < found.Count; i++)
            {
                // ANOTHER SPAWNER'S STATION IS NOT OURS TO TAKE OVER.
                //
                // This adoption is a deliberate land-grab - it is how the
                // vanilla economy's stations get folded into one market -
                // and an MES station looked exactly like a vanilla one to
                // it. So a world running both mods had this one quietly
                // restocking MES's shops with this mod's goods, at this
                // mod's prices, under the name "(adopted)".
                //
                // MES tells us which grids are its own through its API. It
                // is the only way to know, and it is why the API is worth
                // talking to at all.
                if (!MesLink.MayAdoptStore(leaveMesAlone, GameBridge.IsMesGrid(found[i])))
                {
                    leftAlone++;
                    continue;
                }

                var record = new StationRecord
                {
                    EncounterId = 0L,
                    GridEntityId = found[i],
                    RuleName = "(adopted)",
                    ProfileName = profile.Name,
                    LastTickSeconds = now,
                    FirstStockedSeconds = now
                };

                Economy.Reconcile(profile, record);
                PriceRegion(record, profile);
                _state.Stations.Add(record);

                StockStation(record, profile, new List<long> { found[i] }, 0.0);

                GameBridge.Log(LogLevel.Info,
                    "Adopted a store block on grid " + found[i] + " using profile '" +
                    profile.Name + "'.");
            }

            if (leftAlone > 0 && _config.VerboseLogging)
                GameBridge.Log(LogLevel.Debug, leftAlone + " store block(s) left alone " +
                                               "because MES spawned them.");
        }

        /// <summary>
        /// Send a cargo run to an actual destination.
        ///
        /// Needs somewhere to go, so it does nothing until the world has a
        /// station on record. Falls back silently to the drift velocity the
        /// spawn already carries, which is the pre-economy behaviour.
        /// </summary>
        private void StartCargoRun(ActiveEncounter enc, string ruleName)
        {
            var rule = _config.FindRule(ruleName);
            if (rule == null || !rule.IsCargoRun) return;

            // Reach-scaled: once the network has spread out, a hauler that
            // still only looks 20km finds nothing and drifts forever.
            double searchRange = Scheduler.CargoSearchRange(_config, _state, rule);

            StationRecord best = null;
            double bestDistSq = searchRange * searchRange;

            for (int i = 0; i < _state.Stations.Count; i++)
            {
                var r = _state.Stations[i];
                if (r == null || r.IsForeign) continue;

                double d2 = Vector3D.DistanceSquared(r.Position, enc.Position);
                if (d2 < 2500.0) continue;              // already there
                if (d2 > bestDistSq) continue;

                bestDistSq = d2;
                best = r;
            }

            if (best == null)
            {
                // Not verbose-gated any more. A convoy that quietly drifts
                // instead of running its route looks identical to a working
                // one until you follow it for ten minutes.
                GameBridge.Log(LogLevel.Info, "Cargo run '" + ruleName +
                    "' has no station within " + searchRange.ToString("F0") +
                    "m to head for; drifting instead.");
                return;
            }

            // An AIRBORNE run is steered by pointing its cruise heading,
            // not by SetCourse.
            //
            // SetCourse aims a grid's linear velocity at the destination,
            // and the cruise keeper overwrites linear velocity every couple
            // of seconds - so calling it here would look like it worked, do
            // nothing, and the hauler would fly its original random heading
            // for the rest of its life. Turning the cruise instead means the
            // altitude hold keeps working the whole way, which a straight
            // aim at a station 12km across a mountain range would not.
            if (enc.IsAirborne)
            {
                Vector3D toward = best.Position - enc.Position;
                if (toward.LengthSquared() > 1.0)
                {
                    enc.CruiseHeading = Vector3D.Normalize(toward);
                    enc.CruiseSpeed = rule.CargoRunSpeed;
                    FlyEncounter(enc);

                    GameBridge.Log(LogLevel.Info, string.Format(
                        "Cargo run #{0} '{1}' bound for '{2}', {3:F0}m, flying at {4:F0}m over " +
                        "the terrain. It holds a heading rather than steering, so it will pass " +
                        "over the station rather than stopping at it.",
                        enc.Id, ruleName, best.RuleName, Math.Sqrt(bestDistSq),
                        enc.CruiseAltitude));
                }
                return;
            }

            var how = GameBridge.SetCourse(enc.GridEntityIds, best.Position,
                                           rule.CargoRunSpeed, best.RuleName);

            if (how == CourseResult.Autopilot)
            {
                GameBridge.Log(LogLevel.Info, string.Format(
                    "Cargo run #{0} '{1}' bound for '{2}', {3:F0}m, under autopilot.",
                    enc.Id, ruleName, best.RuleName, Math.Sqrt(bestDistSq)));
            }
            else if (how == CourseResult.Aimed)
            {
                // Worth distinguishing in the log. An aimed run travels the
                // right way but does not steer or stop, so "it flew past the
                // station" is expected behaviour rather than a bug report.
                GameBridge.Log(LogLevel.Info, string.Format(
                    "Cargo run #{0} '{1}' bound for '{2}', {3:F0}m, aimed - prefab '{4}' has no " +
                    "remote control, so it holds a straight course and will not stop on arrival.",
                    enc.Id, ruleName, best.RuleName, Math.Sqrt(bestDistSq), enc.PrefabName));
            }
            else
            {
                GameBridge.Log(LogLevel.Warn, "Cargo run '" + ruleName + "' prefab '" +
                    enc.PrefabName + "' could not be given a course at all - no remote control " +
                    "and no physics to aim. Run /hope ships to find a prefab that can fly.");
            }
        }

        /// <summary>True if this profile sells the item, as opposed to buying it.</summary>
        private static bool ProfileOffers(EconomyProfile profile, string item)
        {
            for (int i = 0; i < profile.Lines.Count; i++)
            {
                var l = profile.Lines[i];
                if (l == null || l.Side != StoreSide.Offer) continue;
                if (string.Equals(l.Item, item, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>Which configured wars actually took, for /hope factions.</summary>
        public string DescribeWars()
        {
            if (_config.FactionWars == null || _config.FactionWars.Count == 0)
                return "No FactionWars configured - NPC factions ignore each other.";

            var sb = new StringBuilder();
            sb.AppendLine("Configured wars:");

            for (int i = 0; i < _config.FactionWars.Count; i++)
            {
                var w = _config.FactionWars[i];
                if (w == null) continue;

                string a = GameBridge.ResolveFactionTag(w.TagA);
                string b = GameBridge.ResolveFactionTag(w.TagB);
                bool live = !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b);

                sb.AppendLine(string.Format("  {0} vs {1}  {2}", w.TagA, w.TagB,
                    live ? "ACTIVE (" + a + " vs " + b + ")" : "inactive - a side is missing here"));
            }
            return sb.ToString();
        }

        /// <summary>Economy report for /hope economy.</summary>
        public string DescribeEconomy()
        {
            if (_state.Stations.Count == 0)
                return "No stations on the books. Spawn one: /hope spawn TradeOutpost";

            var sb = new StringBuilder();
            sb.AppendLine(_state.Stations.Count + " station(s) stocked, profiles: " +
                          _config.EconomyProfiles.Count);

            for (int i = 0; i < _state.Stations.Count; i++)
            {
                var r = _state.Stations[i];
                if (r == null) continue;

                sb.AppendLine(string.Format("  {0} [{1}] {2} line(s){3}",
                    r.IsForeign ? "(adopted) grid " + r.GridEntityId : "#" + r.EncounterId + " " + r.RuleName,
                    r.ProfileName, r.Lines.Count,
                    r.StockScale < 1.0
                        ? string.Format("  shelves at {0:P0} - no room for more", r.StockScale)
                        : ""));

                var grids = r.IsForeign ? new List<long> { r.GridEntityId } : GridsOf(r.EncounterId);

                int shown = 0;
                for (int j = 0; j < r.Lines.Count && shown < 6; j++)
                {
                    var l = r.Lines[j];
                    if (l == null) continue;

                    // For a SELL line, show what is really in the cargo next
                    // to what the board says. When those two disagree the
                    // sale fails with "not enough amount of the item", and
                    // this is the line that tells you so.
                    string held = "";
                    if (l.Side == StoreSide.Offer && grids != null)
                    {
                        int stock = GameBridge.ReadGridStock(grids, l.Item);
                        if (stock >= 0 && stock != l.Amount)
                            held = "  (cargo " + stock + ")";
                        else if (stock < 0)
                            held = "  (cargo unreadable)";
                    }

                    sb.AppendLine(string.Format("     {0} {1}  x{2}  @{3}cr  traded {4}{5}",
                        l.Side == StoreSide.Offer ? "SELL" : "BUY ",
                        l.Item, l.Amount, l.PricePerUnit, l.Traded, held));
                    shown++;
                }
                if (r.Lines.Count > shown)
                    sb.AppendLine("     ... and " + (r.Lines.Count - shown) + " more");
            }

            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// Why a shop is or is not selling: what it physically holds, where,
        /// and whether the conveyor can reach it. For /hope stock.
        /// </summary>
        public string DescribeStock()
        {
            if (_state.Stations.Count == 0)
                return "No stations on the books. Spawn one: /hope spawn TradeOutpost";

            var cfg = _config.Currency;
            var sb = new StringBuilder();
            sb.AppendLine("Stock is the mod's own, not items in a store block - there is no");
            sb.AppendLine("shelf to overflow and no conveyor to disconnect. Goods become real");
            sb.AppendLine("at the moment somebody buys them.");

            for (int i = 0; i < _state.Stations.Count; i++)
            {
                var r = _state.Stations[i];
                if (r == null) continue;

                sb.AppendLine(string.Format("  {0} [{1}]",
                    r.IsForeign ? "(adopted) grid " + r.GridEntityId
                                : "#" + r.EncounterId + " " + r.RuleName, r.ProfileName));

                for (int j = 0; j < r.Lines.Count; j++)
                {
                    var l = r.Lines[j];
                    if (l == null) continue;
                    sb.AppendLine(string.Format("     {0} {1,-26} {2,7}  {3,10}  traded {4}",
                        l.Side == StoreSide.Offer ? "SELL" : "BUY ", l.Item, l.Amount,
                        Ledger.Format(Ledger.PriceToSparks(l.PricePerUnit), cfg.Ticker), l.Traded));
                }
            }
            return sb.ToString().TrimEnd();
        }

        // ==============================================================
        //  Currency
        // ==============================================================

        private int _rewardFrameCounter;

        /// <summary>
        /// One mining interval: measure every rig, pay the reward across
        /// them by share of power, and forget the ones that have gone dark
        /// for good.
        /// </summary>
        private void RewardTick()
        {
            var led = _state.Ledger;
            var cfg = _config.Currency;
            double now = GameBridge.ElapsedSeconds;

            for (int i = led.Rigs.Count - 1; i >= 0; i--)
            {
                var rig = led.Rigs[i];
                if (rig == null) { led.Rigs.RemoveAt(i); continue; }

                double mw = GameBridge.GetGridPowerMW(rig.GridEntityId);

                // -1 is "could not read", which is NOT "idle". An unloaded
                // rig earns nothing this interval and loses nothing either.
                if (mw < 0.0) { rig.PowerMW = 0.0; continue; }

                rig.PowerMW = mw;

                if (mw < cfg.MinRigPowerMW)
                {
                    if (rig.DarkSinceSeconds <= 0.0) rig.DarkSinceSeconds = now;

                    if (cfg.RigDarkGraceSeconds > 0.0 &&
                        now - rig.DarkSinceSeconds > cfg.RigDarkGraceSeconds)
                    {
                        GameBridge.Log(LogLevel.Info, string.Format(
                            "Rig '{0}' has been dark for {1:F0} minutes; deregistered.",
                            rig.Name, cfg.RigDarkGraceSeconds / 60.0));
                        led.Rigs.RemoveAt(i);
                    }
                    continue;
                }

                rig.DarkSinceSeconds = 0.0;
            }

            try { PublishSnapshots(); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "Snapshot publish failed: " + e.Message);
            }

            long paid = Ledger.PayRewards(led, cfg, now);
            if (paid > 0 && _config.VerboseLogging)
            {
                GameBridge.Log(LogLevel.Debug, string.Format(
                    "Mined {0} across {1:F2} MW at height {2}.",
                    Ledger.Format(paid, cfg.Ticker), Ledger.NetworkPower(led, cfg), led.Height));
            }
        }

        /// <summary>
        /// The tag a block's name must carry to receive the snapshot.
        /// Deliberately short and typeable: a player renames one block.
        /// </summary>
        private const string SnapshotTag = "[HOPE]";

        /// <summary>
        /// Where a script posts requests. A DIFFERENT tag from the snapshot
        /// on purpose: the mod overwrites the snapshot block every interval,
        /// and a request written into it would be erased mid-sentence.
        /// </summary>
        private const string RequestTag = "[HOPE-TX]";

        /// <summary>How often requests are collected. A shop that takes a
        /// mining interval to answer is not a shop.</summary>
        private const int RequestPollFrames = 60;

        private int _requestFrameCounter;

        /// <summary>
        /// Carry out what a programmable block has asked for.
        ///
        /// Format, one line:   REQ|nonce|verb|arg|arg
        /// Reply, one line:    ACK|nonce|ok|message   or   ACK|nonce|no|message
        ///
        /// The nonce is the script's, echoed back untouched, so it can tell
        /// its own answer from a stale one. The request is cleared once
        /// answered - an unacknowledged REQ left lying about would be
        /// carried out again on the next poll, and a shop that charges you
        /// twice for looking away is worse than no shop.
        /// </summary>
        private void PollTransactionRequests()
        {
            var players = GameBridge.GetPlayers(false);
            if (players.Count == 0) return;

            var grids = new List<long>();
            for (int i = 0; i < players.Count; i++)
                GameBridge.CollectPlayerGrids(players[i].IdentityId, grids,
                                              _config.Currency.TradeRangeMetres);

            if (grids.Count == 0) return;

            var requests = GameBridge.ReadTaggedRequests(grids, RequestTag);
            for (int i = 0; i < requests.Count; i++)
                HandleRequest(requests[i], players);
        }

        private void HandleRequest(GameBridge.BlockRequest req, List<PlayerInfo> players)
        {
            string nonce = "0";
            try
            {
                // Only the REQ line matters; a script is free to keep notes
                // above and below it.
                string line = null;
                var lines = req.Text.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("REQ|", StringComparison.Ordinal)) { line = t; break; }
                }
                if (line == null) return;

                var parts = line.Split('|');
                if (parts.Length < 3) { Reply(req, nonce, false, "malformed request"); return; }

                nonce = parts[1];
                string verb = parts[2].Trim().ToLowerInvariant();

                // WHOSE money. The block's owner, and nothing the script
                // says can change that.
                PlayerInfo caller = default(PlayerInfo);
                bool known = false;
                for (int i = 0; i < players.Count; i++)
                {
                    if (players[i].IdentityId != req.OwnerIdentityId) continue;
                    caller = players[i];
                    known = true;
                    break;
                }

                if (!known)
                {
                    Reply(req, nonce, false, "the owner of this block is not online");
                    return;
                }

                string arg1 = parts.Length > 3 ? parts[3].Trim() : "";
                string arg2 = parts.Length > 4 ? parts[4].Trim() : "";

                int qty;
                switch (verb)
                {
                    case "buy":
                        if (!int.TryParse(arg2, out qty)) qty = 1;
                        Reply(req, nonce, true, Buy(caller, arg1, qty));
                        break;

                    case "sell":
                        if (!int.TryParse(arg2, out qty)) qty = 1;
                        Reply(req, nonce, true, Sell(caller, arg1, qty));
                        break;

                    case "shopbuy":
                        if (!int.TryParse(arg2, out qty)) qty = 1;
                        Reply(req, nonce, true, ShopBuy(caller, null, arg1, qty));
                        break;

                    case "shopsell":
                        if (!int.TryParse(arg2, out qty)) qty = 1;
                        Reply(req, nonce, true, ShopSell(caller, null, arg1, qty));
                        break;

                    case "send":
                        double coins;
                        if (!double.TryParse(arg2, out coins))
                        {
                            Reply(req, nonce, false, "'" + arg2 + "' is not an amount");
                            break;
                        }
                        Reply(req, nonce, true, SendCurrency(caller, arg1, coins));
                        break;

                    case "ping":
                        Reply(req, nonce, true, "ready");
                        break;

                    default:
                        Reply(req, nonce, false, "unknown verb '" + verb + "'");
                        break;
                }
            }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "Request handling threw: " + e.Message);
                Reply(req, nonce, false, "the server refused that");
            }
        }

        private void Reply(GameBridge.BlockRequest req, string nonce, bool ok, string message)
        {
            GameBridge.WriteBlockData(req.BlockEntityId,
                "ACK|" + nonce + "|" + (ok ? "ok" : "no") + "|" +
                (message ?? "").Replace('\n', ' ').Replace('|', '/'));
        }



        /// <summary>
        /// Publish each player's books into blocks they own, so a
        /// programmable block can read them.
        ///
        /// The format is dull on purpose - one key=value per line, no
        /// nesting, no escaping - because the thing parsing it is a PB
        /// script with a 50,000-instruction budget and no serializer.
        /// Amounts are in SPARKS so the script never has to parse a
        /// decimal; it divides by sparksPerCoin when it wants to show one.
        /// </summary>
        private void PublishSnapshots()
        {
            var cfg = _config.Currency;
            var led = _state.Ledger;

            // Which grids belong to whom. A player's rigs are the obvious
            // place; the grid they are flying right now is the useful one.
            var byOwner = new Dictionary<long, List<long>>();

            for (int i = 0; i < led.Rigs.Count; i++)
            {
                var r = led.Rigs[i];
                if (r == null) continue;

                List<long> grids;
                if (!byOwner.TryGetValue(r.OwnerIdentityId, out grids))
                {
                    grids = new List<long>();
                    byOwner[r.OwnerIdentityId] = grids;
                }
                if (!grids.Contains(r.GridEntityId)) grids.Add(r.GridEntityId);
            }

            var players = GameBridge.GetPlayers(false);
            for (int i = 0; i < players.Count; i++)
            {
                long id = players[i].IdentityId;
                if (id == 0L) continue;

                long here = GameBridge.GetControlledGrid(id);
                if (here != 0L)
                {
                    List<long> grids;
                    if (!byOwner.TryGetValue(id, out grids))
                    {
                        grids = new List<long>();
                        byOwner[id] = grids;
                    }
                    if (!grids.Contains(here)) grids.Add(here);
                }
            }

            foreach (var pair in byOwner)
            {
                string text = BuildSnapshot(pair.Key, cfg, led);
                GameBridge.PublishToTaggedBlocks(pair.Value, SnapshotTag, text);
            }
        }

        private string BuildSnapshot(long identityId, CurrencySettings cfg, LedgerState led)
        {
            var sb = new StringBuilder();

            sb.AppendLine("HOPE 1");
            sb.AppendLine("ticker=" + cfg.Ticker);
            sb.AppendLine("name=" + cfg.Name);
            sb.AppendLine("sparksPerCoin=" + Ledger.SparksPerCoin);
            sb.AppendLine("balance=" + Ledger.BalanceOf(led, identityId));
            sb.AppendLine("issued=" + led.MintedSparks);
            sb.AppendLine("cap=" + Ledger.CoinsToSparks(cfg.MaxSupplyCoins));
            sb.AppendLine("height=" + led.Height);
            sb.AppendLine("reward=" + Ledger.RewardAt(cfg, led.Height));
            sb.AppendLine("intervalSec=" + cfg.RewardIntervalSeconds.ToString("F0"));
            sb.AppendLine("netmw=" + Ledger.NetworkPower(led, cfg).ToString("F3"));
            sb.AppendLine("minrigmw=" + cfg.MinRigPowerMW.ToString("F3"));
            sb.AppendLine("fee=" + cfg.TransactionFee.ToString("F4"));
            sb.AppendLine("traderange=" + cfg.TradeRangeMetres.ToString("F0"));

            if (cfg.HalvingInterval > 0)
                sb.AppendLine("halvingIn=" + (cfg.HalvingInterval - (led.Height % cfg.HalvingInterval)));

            string problem;
            sb.AppendLine("chain=" + (Ledger.Verify(led, out problem) < 0 ? "ok" : "BROKEN"));

            // rig=name|mw|earnedSparks
            for (int i = 0; i < led.Rigs.Count; i++)
            {
                var r = led.Rigs[i];
                if (r == null || r.OwnerIdentityId != identityId) continue;

                sb.AppendLine("rig=" + Clean(r.Name) + "|" + r.PowerMW.ToString("F3") +
                              "|" + r.EarnedSparks);
            }

            // The nearest station's price list, so the script can value a
            // hold without the player copying numbers by hand.
            List<long> grids;
            var station = StationInRangeOf(identityId, out grids);
            if (station != null)
            {
                sb.AppendLine("station=" + Clean(station.Label));
                for (int i = 0; i < station.Lines.Count; i++)
                {
                    var l = station.Lines[i];
                    if (l == null) continue;

                    sb.AppendLine("price=" + Clean(l.Item) + "|" +
                                  (l.Side == StoreSide.Offer ? "sell" : "buy") + "|" +
                                  Ledger.PriceToSparks(l.PricePerUnit) + "|" + l.Amount);
                }
            }

            // shop=name|item|side|sparks|stock - player shops in range, so
            // a terminal can trade with them as easily as with an NPC.
            for (int i = 0; i < led.Shops.Count; i++)
            {
                var sh = led.Shops[i];
                if (sh == null || !sh.Open) continue;

                Vector3D spos;
                string sname;
                if (!GameBridge.TryGetGridInfo(sh.GridEntityId, out spos, out sname)) continue;

                Vector3D at;
                if (!GameBridge.TryGetPlayerPosition(identityId, out at)) break;
                if (Vector3D.Distance(spos, at) > cfg.TradeRangeMetres) continue;

                for (int j = 0; j < sh.Listings.Count; j++)
                {
                    var l = sh.Listings[j];
                    if (l == null) continue;

                    int qty = l.Selling ? GameBridge.GetGridStock(sh.GridEntityId, l.Item) : l.Wanted;
                    if (qty < 0) continue;

                    sb.AppendLine("shop=" + Clean(sh.Name) + "|" + Clean(l.Item) + "|" +
                                  (l.Selling ? "sell" : "buy") + "|" +
                                  Ledger.PriceToSparks(l.Price) + "|" + qty);
                }
            }

            // tx=index|kind|sparks|memo - most recent last, a handful only.
            int from = led.Entries.Count - 12;
            if (from < 0) from = 0;
            for (int i = from; i < led.Entries.Count; i++)
            {
                var e = led.Entries[i];
                if (e == null) continue;
                if (e.From != identityId && e.To != identityId) continue;

                sb.AppendLine("tx=" + e.Index + "|" + e.Kind + "|" + e.Amount + "|" + Clean(e.Memo));
            }

            return sb.ToString();
        }

        /// <summary>Strip the two characters the format uses as separators.</summary>
        private static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace('|', '/').Replace('\n', ' ').Replace('\r', ' ');
        }

        /// <summary>The station a player is close enough to trade with.</summary>
        private StationRecord StationInRangeOf(long identityId, out List<long> grids)
        {
            grids = null;

            Vector3D at;
            if (!GameBridge.TryGetPlayerPosition(identityId, out at)) return null;

            double best = _config.Currency.TradeRangeMetres * _config.Currency.TradeRangeMetres;
            StationRecord found = null;

            for (int i = 0; i < _state.Stations.Count; i++)
            {
                var r = _state.Stations[i];
                if (r == null) continue;

                double d = Vector3D.DistanceSquared(r.Position, at);
                if (d > best) continue;

                best = d;
                found = r;
            }

            if (found != null)
                grids = found.IsForeign ? new List<long> { found.GridEntityId }
                                        : GridsOf(found.EncounterId);
            return found;
        }

        /// <summary>
        /// Buy from the nearest station. Charges only for what the player
        /// could actually carry, which is why the goods are handed over
        /// BEFORE the money moves.
        /// </summary>

        /// <summary>
        /// Refuse a trade at a station whose counter is unattended, with a
        /// message that says WHO is missing rather than a bare no.
        ///
        /// Returns null when trading may proceed, which is the overwhelming
        /// majority of the time: a foreign store, a rule that asks for no
        /// staff, a live shopkeeper, or the grace period.
        /// </summary>
        private string CounterClosed(StationRecord station)
        {
            if (station == null || station.EncounterId == 0L) return null;
            if (!_config.PersonnelStaffedTrading) return null;
            if (_state == null || _state.Active == null) return null;

            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || enc.Id != station.EncounterId) continue;
                if (StationIsStaffed(enc)) return null;

                return "Nobody is behind the counter at '" + station.Label +
                       "'. Whoever ran it is not there any more; another will " +
                       "be along. (/hope staff)";
            }
            return null;
        }

        public string Buy(PlayerInfo caller, string item, int qty)
        {
            if (!_active) return "Director is not running.";
            if (qty <= 0) return "Buy how many?";

            var cfg = _config.Currency;
            var led = _state.Ledger;
            double now = GameBridge.ElapsedSeconds;

            List<long> grids;
            var station = StationInRangeOf(caller.IdentityId, out grids);
            if (station == null)
                return "No station within " + cfg.TradeRangeMetres.ToString("F0") +
                       "m. /hope market shows where they are.";

            string shut = CounterClosed(station);
            if (shut != null) return shut;

            var profile = Economy.FindProfile(_config.EconomyProfiles, station.ProfileName);
            if (profile == null) return "That station has no price list.";

            var state = station.Find(item, StoreSide.Offer);
            if (state == null) return "'" + station.Label + "' does not sell " + item + ".";
            if (state.Amount <= 0) return "Out of stock.";

            if (qty > state.Amount) qty = state.Amount;

            var wallet = Ledger.WalletFor(led, cfg, caller.IdentityId, caller.DisplayName, now);
            if (wallet == null) return "No wallet.";

            // What you pay depends on who you are to them, and on whether
            // their routes are being shot at.
            long unit = (long)(Ledger.PriceToSparks(state.PricePerUnit) *
                               StationPriceFactor(caller.IdentityId, station, true));
            if (unit < 1L) unit = 1L;

            long affordable = unit > 0 ? wallet.Balance / unit : qty;
            if (affordable <= 0)
                return "You cannot afford one at " + Ledger.Format(unit, cfg.Ticker) +
                       ". You have " + Ledger.Format(wallet.Balance, cfg.Ticker) + ".";
            if (qty > affordable) qty = (int)Math.Min(affordable, int.MaxValue);

            // Hand over the goods FIRST. Whatever fits is what gets paid
            // for - charging for a full crate and delivering half of it is
            // the one failure a shop must never have.
            int delivered = GameBridge.GiveToTrade(caller.IdentityId, item, qty);
            if (delivered <= 0)
                return "No room in " + GameBridge.DescribeTradeReach(caller.IdentityId) +
                       ". Bring a ship with space, or free some up.";

            long cost = unit * delivered;
            long fee = (long)(cost * cfg.TransactionFee);

            wallet.Balance -= cost;
            Ledger.Append(led, LedgerKind.Purchase, caller.IdentityId, 0L, cost, now,
                          delivered + "x " + item + " at " + station.Label);

            if (fee > 0) Ledger.Burn(led, caller.IdentityId, fee, now, "trade fee");

            state.Amount -= delivered;
            state.Traded += delivered;

            var line = FindLine(profile, item, StoreSide.Offer);
            if (line != null) state.PricePerUnit = Economy.PriceFor(line, state.Amount, state.PriceMultiplier);

            if (grids != null) PublishCatalogue(station, profile, grids);
            SaveState();

            return string.Format("Bought {0}x {1} for {2}{3}. {4} left in stock. Balance {5}.",
                delivered, item, Ledger.Format(cost, cfg.Ticker),
                fee > 0 ? " (+" + Ledger.Format(fee, cfg.Ticker) + " fee)" : "",
                state.Amount, Ledger.Format(wallet.Balance, cfg.Ticker));
        }

        // ---- standing orders -----------------------------------------

        /// <summary>
        /// Set, change or clear the level a player wants kept of a good.
        ///
        /// The id is checked against the CATALOGUE and not against whatever
        /// happens to be on the shelf in front of them, because an order is
        /// a standing instruction: naming something the station you are
        /// stood at does not stock is not a mistake, it is the normal case.
        /// A typo, on the other hand, would sit in the save forever quietly
        /// never matching anything.
        /// </summary>
        public string KeepOrder(PlayerInfo caller, string item, int keep)
        {
            if (!_active) return "Director is not running.";
            if (string.IsNullOrEmpty(item)) return "Keep what?";

            string resolved = ResolveTradeId(item);
            if (resolved == null)
                return "Nothing tradeable called '" + item + "'. Ids look like " +
                       "Ingot/Iron - /hope shelf lists them.";

            string refused = Ledger.SetOrder(_state.Ledger, caller.IdentityId, resolved, keep);
            if (refused != null) return refused;

            SaveState();

            if (keep <= 0) return "No longer keeping " + resolved + " in stock.";

            int held = GameBridge.CountTradeItems(caller.IdentityId, resolved);
            int shortBy = keep > held ? keep - held : 0;

            return string.Format("Keeping {0}x {1}. You have {2}{3}",
                keep, resolved, held,
                shortBy > 0 ? " - short by " + shortBy + ". /hope restock at a station that sells it."
                            : ", so nothing to do.");
        }

        /// <summary>
        /// The standing orders, what is held against each, and whether the
        /// station in range can fill the gap.
        ///
        /// NOT called DescribeOrders. This mod already has orders - the ones
        /// a fleet takes - and /hope order sits one letter away from this in
        /// the command list. Two unrelated meanings of the same word, next
        /// to each other, is a trap for the player and for the next person
        /// reading this file.
        /// </summary>
        public string DescribeKeeping(PlayerInfo caller)
        {
            if (!_active) return "Director is not running.";

            var orders = Ledger.OrdersFor(_state.Ledger, caller.IdentityId);
            if (orders.Count == 0)
                return "No standing orders. /hope keep Ingot/Iron 500 sets one.";

            List<long> grids;
            var station = StationInRangeOf(caller.IdentityId, out grids);

            var sb = new StringBuilder();
            sb.AppendLine("Keeping " + orders.Count + " good(s) in stock" +
                          (station == null ? ", no station in range."
                                           : ", at " + station.Label + "."));

            int width = Panels.DefaultWidth - 2;
            string section = null;
            int short_ = 0;

            for (int i = 0; i < orders.Count; i++)
            {
                var o = orders[i];
                int held = GameBridge.CountTradeItems(caller.IdentityId, o.Item);
                int gap = Ledger.Shortfall(o, held);
                if (gap > 0) short_++;

                string cat = Panels.CategoryOf(o.Item);
                if (!string.Equals(cat, section, StringComparison.Ordinal))
                {
                    section = cat;
                    sb.AppendLine();
                    sb.AppendLine("  " + Panels.CategoryHeading(cat));
                    sb.AppendLine("  " + Panels.Rule(width));
                }

                int slash = o.Item.IndexOf('/');
                string name = slash >= 0 && slash + 1 < o.Item.Length
                            ? o.Item.Substring(slash + 1) : o.Item;

                // Held against kept is exactly what a bar is for: the reader
                // wants "am I short", not two numbers to subtract.
                sb.AppendLine("  " + Panels.BarRow(name,
                    string.Format("{0}/{1}", held, o.Keep),
                    o.Keep > 0 ? held / (double)o.Keep : 0.0, width));
            }

            sb.AppendLine();
            sb.AppendLine(short_ == 0
                ? "Nothing short."
                : short_ + " short. /hope restock buys what is on the shelf here.");

            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// Fill every shortfall the station in range can fill.
        ///
        /// This buys through Buy() one good at a time rather than reaching
        /// into the wallet itself. Buy() is where standing changes the price,
        /// where the fee is taken, where the shelf is decremented and where
        /// the ledger entry is written; a restock that did its own arithmetic
        /// would be a second, unaudited till. Slower, and right.
        /// </summary>
        public string Restock(PlayerInfo caller)
        {
            if (!_active) return "Director is not running.";

            var cfg = _config.Currency;
            var orders = Ledger.OrdersFor(_state.Ledger, caller.IdentityId);
            if (orders.Count == 0)
                return "No standing orders. /hope keep Ingot/Iron 500 sets one.";

            List<long> grids;
            var station = StationInRangeOf(caller.IdentityId, out grids);
            if (station == null)
                return "No station within " + cfg.TradeRangeMetres.ToString("F0") +
                       "m. /hope market shows where they are.";

            string shut = CounterClosed(station);
            if (shut != null) return shut;

            var sb = new StringBuilder();
            int filled = 0, skipped = 0;

            for (int i = 0; i < orders.Count; i++)
            {
                var o = orders[i];

                int held = GameBridge.CountTradeItems(caller.IdentityId, o.Item);
                int gap = Ledger.Shortfall(o, held);
                if (gap <= 0) continue;

                var line = station.Find(o.Item, StoreSide.Offer);
                if (line == null || line.Amount <= 0) { skipped++; continue; }

                // Buy() clamps to stock, to the wallet and to the room in
                // the hold, and says so when it cannot. Its answer is the
                // honest report for this line.
                sb.AppendLine("  " + Buy(caller, o.Item, gap));
                filled++;
            }

            if (filled == 0)
                return skipped > 0
                    ? "Nothing here fills your orders - " + skipped +
                      " good(s) short, none of them on this shelf."
                    : "Nothing short. /hope orders shows the levels.";

            return "Restocking at " + station.Label + ":\n" + sb.ToString().TrimEnd() +
                   (skipped > 0 ? "\n" + skipped + " more not sold here." : "");
        }

        /// <summary>
        /// The catalogue id matching what a player typed, or null.
        ///
        /// Exact first, then a unique case-insensitive suffix match, so
        /// "SteelPlate" finds Component/SteelPlate but an ambiguous fragment
        /// is refused rather than guessed - guessing here would buy the
        /// wrong thing with real money.
        /// </summary>
        private string ResolveTradeId(string typed)
        {
            if (string.IsNullOrEmpty(typed)) return null;

            // Every id this world can trade: what the mod ships, plus
            // whatever the profiles picked up from other mods on load. The
            // second half is why this is not just Catalogue.Find - a Better
            // Stone ore is tradeable here and is in no shipped array.
            var all = new List<string>();

            for (int i = 0; i < Catalogue.All.Length; i++)
                all.Add(Catalogue.All[i].Item);

            for (int p = 0; p < _config.EconomyProfiles.Count; p++)
            {
                var prof = _config.EconomyProfiles[p];
                if (prof == null) continue;

                for (int l = 0; l < prof.Lines.Count; l++)
                {
                    var line = prof.Lines[l];
                    if (line == null || string.IsNullOrEmpty(line.Item)) continue;
                    if (!all.Contains(line.Item)) all.Add(line.Item);
                }
            }

            for (int i = 0; i < all.Count; i++)
                if (string.Equals(all[i], typed, StringComparison.OrdinalIgnoreCase))
                    return all[i];

            string only = null;
            for (int i = 0; i < all.Count; i++)
            {
                int slash = all[i].IndexOf('/');
                string sub = slash >= 0 && slash + 1 < all[i].Length
                           ? all[i].Substring(slash + 1) : all[i];

                if (!string.Equals(sub, typed, StringComparison.OrdinalIgnoreCase)) continue;
                if (only != null) return null;      // ambiguous - refuse, do not guess
                only = all[i];
            }
            return only;
        }

        /// <summary>Sell to the nearest station, paid for what it actually took.</summary>
        public string Sell(PlayerInfo caller, string item, int qty)
        {
            if (!_active) return "Director is not running.";
            if (qty <= 0) return "Sell how many?";

            var cfg = _config.Currency;
            var led = _state.Ledger;
            double now = GameBridge.ElapsedSeconds;

            List<long> grids;
            var station = StationInRangeOf(caller.IdentityId, out grids);
            if (station == null)
                return "No station within " + cfg.TradeRangeMetres.ToString("F0") + "m.";

            string shut = CounterClosed(station);
            if (shut != null) return shut;

            var profile = Economy.FindProfile(_config.EconomyProfiles, station.ProfileName);
            if (profile == null) return "That station has no price list.";

            int standing;
            if (!WillTrade(caller.IdentityId, station.Faction, out standing))
                return station.Faction + " will not deal with you. Standing " + standing +
                       ". Work it off, or find somebody less particular.";

            var state = station.Find(item, StoreSide.Order);
            if (state == null) return "'" + station.Label + "' is not buying " + item + ".";
            if (state.Amount <= 0) return "They have all they need.";

            if (qty > state.Amount) qty = state.Amount;

            int have = GameBridge.CountTradeItems(caller.IdentityId, item);
            if (have <= 0)
                return "No " + item + " in " +
                       GameBridge.DescribeTradeReach(caller.IdentityId) +
                       ". Sit in the ship carrying it, then try again.";
            if (qty > have) qty = have;

            // ---- how much of this is hot ----
            //
            // Contraband is a DEBT, not a tagged object. Space Engineers
            // items are fungible - stolen iron is physically identical to
            // mined iron - so the mod tracks "you owe Deeprock 400 iron"
            // and refuses the next 400 you try to pass. That never
            // confiscates anything you legitimately mined, which a tagging
            // scheme could not honestly promise.
            var crime = _config.Crime;
            Crime.Cool(_state.Crime, crime, now);

            int hot = crime.Enabled ? Crime.HotAmount(_state.Crime, caller.IdentityId, item) : 0;
            int clean = have - hot;
            if (clean < 0) clean = 0;

            string refused = "";
            int hotSold = 0;

            if (hot > 0 && !station.IsSyndicate)
            {
                // A legitimate buyer runs the numbers and finds they were
                // filed off something reported missing.
                if (qty > clean)
                {
                    int wanted = qty;
                    qty = clean;

                    string owed = Crime.WorstVictim(_state.Crime, caller.IdentityId, item);
                    string blame = string.IsNullOrEmpty(owed) ? station.Faction : owed;

                    int cost = Crime.Record(_state.Crime, crime, caller.IdentityId,
                                            caller.DisplayName, OffenceKind.Smuggling, blame,
                                            (wanted - clean) + "x " + item + " at " + station.Label,
                                            now, WitnessesAt(station.Position));

                    if (cost != 0) ApplyReputation(caller.IdentityId, blame, cost,
                                                   "passing stolen goods");

                    refused = " They refused " + (wanted - clean) + " of it; the numbers came " +
                              "back to " + (string.IsNullOrEmpty(owed) ? "somebody else" : owed) + ".";

                    if (qty <= 0)
                        return "They will not touch it." + refused +
                               " Try somewhere that does not ask.";
                }
            }
            else if (hot > 0 && station.IsSyndicate)
            {
                hotSold = Math.Min(qty, hot);
            }

            int taken = GameBridge.TakeFromTrade(caller.IdentityId, item, qty);
            if (taken <= 0) return "Could not take the goods.";

            if (hotSold > taken) hotSold = taken;

            long unit = (long)(Ledger.PriceToSparks(state.PricePerUnit) *
                               StationPriceFactor(caller.IdentityId, station, false));
            if (unit < 1L) unit = 1L;

            // The fence's haircut applies only to the hot portion. Honest
            // goods sold at a syndicate depot fetch the syndicate's own
            // (already poor) price and nothing worse than that.
            long gross = unit * (taken - hotSold) +
                         (long)(unit * hotSold * crime.FenceRate);

            long fee = (long)(gross * cfg.TransactionFee);
            long net = gross - fee;

            var wallet = Ledger.WalletFor(led, cfg, caller.IdentityId, caller.DisplayName, now);
            wallet.Balance += net;

            Ledger.Append(led, LedgerKind.Sale, 0L, caller.IdentityId, net, now,
                          taken + "x " + item + " to " + station.Label);
            if (fee > 0) Ledger.Append(led, LedgerKind.Fee, 0L, 0L, fee, now, "trade fee");

            string fenced = "";
            if (hotSold > 0)
            {
                string owed = Crime.WorstVictim(_state.Crime, caller.IdentityId, item);
                Crime.ClearContraband(_state.Crime, caller.IdentityId, item, hotSold);

                int cost = Crime.Record(_state.Crime, crime, caller.IdentityId, caller.DisplayName,
                                        OffenceKind.Fencing, station.Faction,
                                        hotSold + "x " + item + " fenced", now,
                                        WitnessesAt(station.Position));

                if (cost != 0)
                {
                    // Fencing is not a crime against one shipping line. It
                    // is a crime against the idea of shipping, so every
                    // lawful faction hears about it - and the syndicate
                    // thinks the better of you for it.
                    ApplyLawfulReputation(caller.IdentityId, -crime.FencingReputation,
                                          "dealing with " + station.Faction);
                    ApplyReputation(caller.IdentityId, station.Faction,
                                    crime.SyndicateGain, "good business");
                }

                fenced = string.Format(" {0} of it was hot{1}; they paid {2:P0} on that part.",
                    hotSold, string.IsNullOrEmpty(owed) ? "" : " (" + owed + ")", crime.FenceRate);
            }

            state.Amount -= taken;
            state.Traded += taken;

            var line = FindLine(profile, item, StoreSide.Order);
            if (line != null) state.PricePerUnit = Economy.PriceFor(line, state.Amount, state.PriceMultiplier);

            // ---- was this a delivery? ----
            string jobDone = DeliverJob(caller, station, item, taken, now);

            if (grids != null) PublishCatalogue(station, profile, grids);
            SaveState();

            return string.Format("Sold {0}x {1} for {2}{3}. Balance {4}.{5}{6}{7}",
                taken, item, Ledger.Format(net, cfg.Ticker),
                fee > 0 ? " after " + Ledger.Format(fee, cfg.Ticker) + " fee" : "",
                Ledger.Format(wallet.Balance, cfg.Ticker), refused, fenced, jobDone);
        }

        private static StoreLine FindLine(EconomyProfile profile, string item, StoreSide side)
        {
            for (int i = 0; i < profile.Lines.Count; i++)
            {
                var l = profile.Lines[i];
                if (l == null || l.Side != side) continue;
                if (string.Equals(l.Item, item, StringComparison.OrdinalIgnoreCase)) return l;
            }
            return null;
        }

        // ==============================================================
        //  Player shops
        //
        //  Somebody's own crates, their own prices, their own wallet on the
        //  other end. The mod is only the till.
        // ==============================================================

        private PlayerShop ShopInRangeOf(long identityId, string nameFilter)
        {
            var led = _state.Ledger;

            Vector3D at;
            if (!GameBridge.TryGetPlayerPosition(identityId, out at)) return null;

            double best = _config.Currency.TradeRangeMetres * _config.Currency.TradeRangeMetres;
            PlayerShop found = null;

            for (int i = 0; i < led.Shops.Count; i++)
            {
                var sh = led.Shops[i];
                if (sh == null || !sh.Open) continue;

                if (!string.IsNullOrEmpty(nameFilter) &&
                    sh.Name.IndexOf(nameFilter, StringComparison.OrdinalIgnoreCase) < 0) continue;

                Vector3D pos;
                string gname;
                if (!GameBridge.TryGetGridInfo(sh.GridEntityId, out pos, out gname)) continue;

                double d = Vector3D.DistanceSquared(pos, at);
                if (d > best) continue;

                best = d;
                found = sh;
            }
            return found;
        }

        public string OpenShop(PlayerInfo caller)
        {
            double now = GameBridge.ElapsedSeconds;

            long gridId;
            string gridName;
            if (!GameBridge.TryGetGridUnderPlayer(caller.IdentityId, out gridId, out gridName) &&
                !GameBridge.TryGetNearestOwnedGrid(caller.IdentityId, 200.0, out gridId, out gridName))
                return "No grid of yours nearby. Sit in it, or stand within 200m.";

            string error;
            if (!Ledger.RegisterShop(_state.Ledger, gridId, caller.IdentityId, gridName, now, out error))
                return "Cannot open a shop here: " + error;

            Ledger.WalletFor(_state.Ledger, _config.Currency, caller.IdentityId, caller.DisplayName, now);
            SaveState();

            return "'" + gridName + "' is open for business. Now list something:\n" +
                   "  /hope list Ingot/Iron 2.5      sell at 2.5 " + _config.Currency.Ticker + " each\n" +
                   "  /hope want Ore/Iron 0.4 5000   buy up to 5000 at 0.4 each";
        }

        public string CloseShop(PlayerInfo caller)
        {
            long gridId;
            string gridName;
            if (!GameBridge.TryGetGridUnderPlayer(caller.IdentityId, out gridId, out gridName) &&
                !GameBridge.TryGetNearestOwnedGrid(caller.IdentityId, 200.0, out gridId, out gridName))
                return "No grid of yours nearby.";

            if (!Ledger.RemoveShop(_state.Ledger, gridId, caller.IdentityId))
                return "That is not one of your shops.";

            SaveState();
            return "'" + gridName + "' is closed. Its stock is untouched - it was always yours.";
        }

        /// <summary>Owner's grid, as a shop, or null with a reason.</summary>
        private PlayerShop MyShopHere(PlayerInfo caller, out string error)
        {
            error = null;

            long gridId;
            string gridName;
            if (!GameBridge.TryGetGridUnderPlayer(caller.IdentityId, out gridId, out gridName) &&
                !GameBridge.TryGetNearestOwnedGrid(caller.IdentityId, 200.0, out gridId, out gridName))
            {
                error = "No grid of yours nearby.";
                return null;
            }

            var shop = _state.Ledger.FindShop(gridId);
            if (shop == null) { error = "This grid is not a shop. /hope shop opens one."; return null; }
            if (shop.OwnerIdentityId != caller.IdentityId) { error = "That is not your shop."; return null; }

            return shop;
        }

        public string ListForSale(PlayerInfo caller, string item, double coins, bool selling, int wanted)
        {
            string error;
            var shop = MyShopHere(caller, out error);
            if (shop == null) return error;

            if (coins <= 0.0) return "A price of nothing is not a price.";

            int price = (int)Math.Round(coins * 100.0);
            if (price < 1) price = 1;

            var listing = Ledger.SetListing(shop, item, selling, price, selling ? -1 : wanted);
            if (listing == null) return "Could not list that.";

            SaveState();

            string ticker = _config.Currency.Ticker;
            if (selling)
            {
                int stock = GameBridge.GetGridStock(shop.GridEntityId, item);
                return string.Format("Selling {0} at {1} each. {2}",
                    item, Ledger.Format(Ledger.PriceToSparks(price), ticker),
                    stock < 0 ? "Cannot see your crates from here."
                              : stock + " in your crates right now.");
            }

            return string.Format("Buying {0} at {1} each, up to {2}.",
                item, Ledger.Format(Ledger.PriceToSparks(price), ticker), listing.Wanted);
        }

        public string Unlist(PlayerInfo caller, string item)
        {
            string error;
            var shop = MyShopHere(caller, out error);
            if (shop == null) return error;

            bool a = Ledger.RemoveListing(shop, item, true);
            bool b = Ledger.RemoveListing(shop, item, false);
            if (!a && !b) return item + " was not listed.";

            SaveState();
            return item + " delisted.";
        }

        /// <summary>Buy from a player's shop. Their crates, their wallet.</summary>
        public string ShopBuy(PlayerInfo caller, string shopName, string item, int qty)
        {
            if (qty <= 0) return "Buy how many?";

            var cfg = _config.Currency;
            var led = _state.Ledger;
            double now = GameBridge.ElapsedSeconds;

            var shop = ShopInRangeOf(caller.IdentityId, shopName);
            if (shop == null)
                return "No open shop within " + cfg.TradeRangeMetres.ToString("F0") + "m.";

            var listing = shop.Find(item, true);
            if (listing == null) return "'" + shop.Name + "' does not sell " + item + ".";

            int stock = GameBridge.GetGridStock(shop.GridEntityId, item);
            if (stock < 0) return "That shop cannot be reached right now.";
            if (stock <= 0) return "'" + shop.Name + "' has none left.";
            if (qty > stock) qty = stock;

            var buyer = Ledger.WalletFor(led, cfg, caller.IdentityId, caller.DisplayName, now);
            long unit = Ledger.PriceToSparks(listing.Price);

            long affordable = unit > 0 ? buyer.Balance / unit : qty;
            if (affordable <= 0)
                return "You cannot afford one at " + Ledger.Format(unit, cfg.Ticker) + ".";
            if (qty > affordable) qty = (int)Math.Min(affordable, int.MaxValue);

            // Move the goods before the money, and only charge for what
            // actually made it. Two inventories can each refuse.
            int taken = GameBridge.TakeFromGrid(shop.GridEntityId, item, qty);
            if (taken <= 0) return "Could not take the goods from their crates.";

            int delivered = GameBridge.GiveToTrade(caller.IdentityId, item, taken);
            if (delivered < taken)
            {
                // Put back whatever would not fit. A shop that eats the
                // difference is a shop nobody uses twice.
                GameBridge.GiveToGrid(shop.GridEntityId, item, taken - delivered);
            }
            if (delivered <= 0) return "No room in your inventory.";

            long gross = unit * delivered;
            long fee = (long)(gross * cfg.TransactionFee);
            long net = gross - fee;

            var seller = Ledger.WalletFor(led, cfg, shop.OwnerIdentityId, "", now);
            buyer.Balance -= gross;
            seller.Balance += net;

            Ledger.Append(led, LedgerKind.Purchase, caller.IdentityId, shop.OwnerIdentityId, net, now,
                          delivered + "x " + item + " from " + shop.Name);
            if (fee > 0) Ledger.Append(led, LedgerKind.Fee, caller.IdentityId, 0L, fee, now, "trade fee");

            shop.TurnoverSparks += gross;
            SaveState();

            return string.Format("Bought {0}x {1} from '{2}' for {3}. Balance {4}.",
                delivered, item, shop.Name, Ledger.Format(gross, cfg.Ticker),
                Ledger.Format(buyer.Balance, cfg.Ticker));
        }

        /// <summary>Sell into a player's shop, out of their owner's wallet.</summary>
        public string ShopSell(PlayerInfo caller, string shopName, string item, int qty)
        {
            if (qty <= 0) return "Sell how many?";

            var cfg = _config.Currency;
            var led = _state.Ledger;
            double now = GameBridge.ElapsedSeconds;

            var shop = ShopInRangeOf(caller.IdentityId, shopName);
            if (shop == null)
                return "No open shop within " + cfg.TradeRangeMetres.ToString("F0") + "m.";

            var listing = shop.Find(item, false);
            if (listing == null) return "'" + shop.Name + "' is not buying " + item + ".";
            if (listing.Wanted <= 0) return "'" + shop.Name + "' has all it wants.";

            if (qty > listing.Wanted) qty = listing.Wanted;

            int have = GameBridge.CountTradeItems(caller.IdentityId, item);
            if (have <= 0)
                return "No " + item + " in " +
                       GameBridge.DescribeTradeReach(caller.IdentityId) + ".";
            if (qty > have) qty = have;

            long unit = Ledger.PriceToSparks(listing.Price);
            var owner = Ledger.WalletFor(led, cfg, shop.OwnerIdentityId, "", now);

            // The shopkeeper has to be able to pay. A shop writing cheques
            // it cannot cash is worse than one that is simply shut.
            long affordable = unit > 0 ? owner.Balance / unit : qty;
            if (affordable <= 0)
                return "'" + shop.Name + "' cannot afford to buy right now.";
            if (qty > affordable) qty = (int)Math.Min(affordable, int.MaxValue);

            int taken = GameBridge.TakeFromTrade(caller.IdentityId, item, qty);
            if (taken <= 0) return "Could not take the goods.";

            int stored = GameBridge.GiveToGrid(shop.GridEntityId, item, taken);
            if (stored < taken)
            {
                // Their crates are full. Give the remainder straight back.
                GameBridge.GiveToTrade(caller.IdentityId, item, taken - stored);
            }
            if (stored <= 0) return "'" + shop.Name + "' has no room for them.";

            long gross = unit * stored;
            long fee = (long)(gross * cfg.TransactionFee);
            long net = gross - fee;

            var seller = Ledger.WalletFor(led, cfg, caller.IdentityId, caller.DisplayName, now);
            owner.Balance -= gross;
            seller.Balance += net;

            Ledger.Append(led, LedgerKind.Sale, shop.OwnerIdentityId, caller.IdentityId, net, now,
                          stored + "x " + item + " to " + shop.Name);
            if (fee > 0) Ledger.Append(led, LedgerKind.Fee, shop.OwnerIdentityId, 0L, fee, now, "trade fee");

            listing.Wanted -= stored;
            shop.TurnoverSparks += gross;
            SaveState();

            return string.Format("Sold {0}x {1} to '{2}' for {3}. Balance {4}.",
                stored, item, shop.Name, Ledger.Format(net, cfg.Ticker),
                Ledger.Format(seller.Balance, cfg.Ticker));
        }

        public string DescribeShops(PlayerInfo caller)
        {
            var cfg = _config.Currency;
            var led = _state.Ledger;

            if (led.Shops.Count == 0)
                return "No player shops yet. Stand on a grid you own and run /hope shop.";

            Vector3D at;
            bool located = GameBridge.TryGetPlayerPosition(caller.IdentityId, out at);

            var sb = new StringBuilder();
            sb.AppendLine(led.Shops.Count + " player shop(s). Trade range " +
                          cfg.TradeRangeMetres.ToString("F0") + "m.");

            for (int i = 0; i < led.Shops.Count; i++)
            {
                var sh = led.Shops[i];
                if (sh == null) continue;

                Vector3D pos;
                string gname;
                bool live = GameBridge.TryGetGridInfo(sh.GridEntityId, out pos, out gname);
                double dist = live && located ? Vector3D.Distance(pos, at) : -1.0;

                sb.AppendLine(string.Format("  {0}{1}{2}",
                    sh.Name,
                    sh.Open ? "" : "  [shut]",
                    dist < 0.0 ? (live ? "" : "  [not loaded]")
                               : "  " + dist.ToString("N0") + "m" +
                                 (dist <= cfg.TradeRangeMetres ? "  IN RANGE" : "")));

                bool mine = sh.OwnerIdentityId == caller.IdentityId;

                for (int j = 0; j < sh.Listings.Count; j++)
                {
                    var l = sh.Listings[j];
                    if (l == null) continue;

                    string qty;
                    if (l.Selling)
                    {
                        int stock = GameBridge.GetGridStock(sh.GridEntityId, l.Item);
                        qty = stock < 0 ? "?" : stock.ToString();
                    }
                    else qty = l.Wanted.ToString();

                    sb.AppendLine(string.Format("     {0} {1,-24} {2,7}  {3}",
                        l.Selling ? "SELL" : "BUY ", l.Item, qty,
                        Ledger.Format(Ledger.PriceToSparks(l.Price), cfg.Ticker)));
                }

                if (mine && sh.TurnoverSparks > 0)
                    sb.AppendLine("     turnover " + Ledger.Format(sh.TurnoverSparks, cfg.Ticker));
            }

            // A list of counters is not the same as knowing which one to
            // fly to. This is the one line that turns the directory into a
            // reason to leave the base.
            sb.AppendLine();
            sb.AppendLine("/hope deals pairs these against the stations and says which run pays.");
            return sb.ToString().TrimEnd();
        }

        // ---- currency reports ----------------------------------------

        public string DescribeWallet(PlayerInfo caller)
        {
            var cfg = _config.Currency;
            var w = Ledger.WalletFor(_state.Ledger, cfg, caller.IdentityId, caller.DisplayName,
                                     GameBridge.ElapsedSeconds);

            var sb = new StringBuilder();
            sb.AppendLine(cfg.Name + " balance: " + Ledger.Format(w.Balance, cfg.Ticker));

            long mine = 0L;
            int rigs = 0;
            for (int i = 0; i < _state.Ledger.Rigs.Count; i++)
            {
                var r = _state.Ledger.Rigs[i];
                if (r == null || r.OwnerIdentityId != caller.IdentityId) continue;
                mine += r.EarnedSparks;
                rigs++;
            }
            if (rigs > 0)
                sb.AppendLine(rigs + " rig(s), " + Ledger.Format(mine, cfg.Ticker) + " mined all told.");

            return sb.ToString().TrimEnd();
        }

        public string DescribeSupply()
        {
            var cfg = _config.Currency;
            var led = _state.Ledger;

            var sb = new StringBuilder();
            sb.AppendLine(cfg.Name + " (" + cfg.Ticker + ")");
            // A capped supply is the one number in this economy that is
            // MEANT to be read as a fraction - the whole point of a cap is
            // how much of it is gone - so it gets the bar rather than a pair
            // of figures the reader has to divide in their head.
            long capSparks = Ledger.CoinsToSparks(cfg.MaxSupplyCoins);

            sb.AppendLine("  " + Panels.BarRow("issued",
                Ledger.Format(led.MintedSparks, cfg.Ticker) + " of " +
                cfg.MaxSupplyCoins.ToString("N0"),
                capSparks > 0L ? led.MintedSparks / (double)capSparks : 0.0,
                Panels.DefaultWidth - 2));

            sb.AppendLine("  height     " + led.Height + ", reward now " +
                          Ledger.Format(Ledger.RewardAt(cfg, led.Height), cfg.Ticker));

            if (cfg.HalvingInterval > 0)
            {
                long done = led.Height % cfg.HalvingInterval;
                long next = cfg.HalvingInterval - done;

                sb.AppendLine("  " + Panels.BarRow("halving",
                    next + " left, " +
                    (next * cfg.RewardIntervalSeconds / 3600.0).ToString("F1") + "h",
                    done / (double)cfg.HalvingInterval,
                    Panels.DefaultWidth - 2));
            }

            sb.AppendLine("  network    " + Ledger.NetworkPower(led, cfg).ToString("F2") +
                          " MW across " + led.Rigs.Count + " rig(s)");
            sb.AppendLine("  wallets    " + led.Wallets.Count);
            sb.AppendLine("  ledger     " + led.TotalEntries + " entries, " +
                          led.Entries.Count + " kept");

            string problem;
            long bad = Ledger.Verify(led, out problem);
            sb.AppendLine(bad < 0 ? "  chain      verified" : "  chain      BROKEN: " + problem);

            return sb.ToString().TrimEnd();
        }

        public string DescribeRigs(PlayerInfo caller, bool all)
        {
            var cfg = _config.Currency;
            var led = _state.Ledger;

            if (led.Rigs.Count == 0)
                return "No rigs registered. Sit in a ship you own and run /hope rig.";

            var sb = new StringBuilder();
            sb.AppendLine("Network: " + Ledger.NetworkPower(led, cfg).ToString("F2") + " MW, reward " +
                          Ledger.Format(Ledger.RewardAt(cfg, led.Height), cfg.Ticker) + " every " +
                          (cfg.RewardIntervalSeconds / 60.0).ToString("F0") + " min.");

            double total = Ledger.NetworkPower(led, cfg);

            for (int i = 0; i < led.Rigs.Count; i++)
            {
                var r = led.Rigs[i];
                if (r == null) continue;
                if (!all && r.OwnerIdentityId != caller.IdentityId) continue;

                bool live = r.PowerMW >= cfg.MinRigPowerMW;
                double share = live && total > 0.0 ? r.PowerMW / total : 0.0;

                sb.AppendLine(string.Format("  {0,-24} {1,6:F2} MW  {2,5:P0}  earned {3}{4}",
                    string.IsNullOrEmpty(r.Name) ? ("grid " + r.GridEntityId) : r.Name,
                    r.PowerMW, share, Ledger.Format(r.EarnedSparks, cfg.Ticker),
                    live ? "" : "  [dark]"));
            }
            return sb.ToString().TrimEnd();
        }

        public string DescribeLedger(int count)
        {
            var cfg = _config.Currency;
            var led = _state.Ledger;

            if (led.Entries.Count == 0) return "The ledger is empty.";
            if (count < 1) count = 10;
            if (count > 40) count = 40;

            var sb = new StringBuilder();
            string problem;
            long bad = Ledger.Verify(led, out problem);
            sb.AppendLine(bad < 0
                ? "Chain verified, " + led.TotalEntries + " entries all told."
                : "CHAIN BROKEN: " + problem);

            int from = led.Entries.Count - count;
            if (from < 0) from = 0;

            for (int i = from; i < led.Entries.Count; i++)
            {
                var e = led.Entries[i];
                if (e == null) continue;
                sb.AppendLine(string.Format("  #{0} {1,-8} {2,12}  {3}  [{4}]",
                    e.Index, e.Kind, Ledger.Format(e.Amount, cfg.Ticker),
                    e.Memo, e.Hash.Substring(0, 8)));
            }
            return sb.ToString().TrimEnd();
        }

        public string RegisterRig(PlayerInfo caller)
        {
            var led = _state.Ledger;
            double now = GameBridge.ElapsedSeconds;

            long gridId;
            string gridName;
            if (!GameBridge.TryGetGridUnderPlayer(caller.IdentityId, out gridId, out gridName) &&
                !GameBridge.TryGetNearestOwnedGrid(caller.IdentityId, 200.0, out gridId, out gridName))
                return "No grid of yours nearby. Sit in the cockpit, or stand within 200m of it.";

            string error;
            if (!Ledger.RegisterRig(led, gridId, caller.IdentityId, gridName, now, out error))
                return "Cannot register: " + error;

            double mw = GameBridge.GetGridPowerMW(gridId);
            Ledger.WalletFor(led, _config.Currency, caller.IdentityId, caller.DisplayName, now);
            SaveState();

            return string.Format("'{0}' is now a mining rig, drawing {1:F2} MW. " +
                                 "It earns while it is powered and stops when it is not.",
                                 gridName, mw < 0.0 ? 0.0 : mw);
        }

        public string DeregisterRig(PlayerInfo caller)
        {
            long gridId;
            string gridName;
            if (!GameBridge.TryGetGridUnderPlayer(caller.IdentityId, out gridId, out gridName) &&
                !GameBridge.TryGetNearestOwnedGrid(caller.IdentityId, 200.0, out gridId, out gridName))
                return "No grid of yours nearby.";

            if (!Ledger.RemoveRig(_state.Ledger, gridId, caller.IdentityId))
                return "That is not one of your rigs.";

            SaveState();
            return "'" + gridName + "' is no longer a rig.";
        }

        // ==============================================================
        //  FLEET COMMAND
        //
        //  The impure half. Every decision is in Fleet.cs and has a harness
        //  on it; what is here is resolving grids, charging wallets, moving
        //  hulls and drawing markers.
        //
        //  ONE KEEPER, THREE KINDS OF SHIP. A charter, a grid you built and
        //  a ship you rented from another player all steer through the same
        //  path below, because the only thing that differs between them is
        //  how you got it - see the note at the top of Fleet.cs.
        // ==============================================================

        /// <summary>Four times a second. These are ships somebody is steering
        /// by hand, and a lag between pressing Move and the ship turning is
        /// the difference between a command and a suggestion.</summary>
        private const int FleetPollFrames = TicksPerSecond / 4;

        // ==============================================================
        //  THE BLOCK READOUTS
        //
        //  Once a second the director considers redrawing; the config
        //  decides how often a given panel actually is. The sweep for
        //  blocks is far rarer than that, because it walks every grid's
        //  terminal system and blocks get renamed by hand, not by the
        //  second - the same discipline the fleet console already uses.
        // ==============================================================
        private const int PanelPollFrames = TicksPerSecond;

        private List<PanelBlock> _panels;
        private double _panelsFoundAt = double.NegativeInfinity;
        private double _panelsDrawnAt = double.NegativeInfinity;
        private bool _panelCapReported;

        private void PanelTick()
        {
            var cfg = _config.Panels;
            if (cfg == null || !cfg.Enabled) return;

            double now = GameBridge.ElapsedSeconds;

            if (_panels == null || now - _panelsFoundAt >= cfg.RescanSeconds)
            {
                _panels = GameBridge.FindHopePanels();
                _panelsFoundAt = now;
            }

            if (_panels == null || _panels.Count == 0) return;
            if (now - _panelsDrawnAt < cfg.RefreshSeconds) return;
            _panelsDrawnAt = now;

            // THE CAP SAYS SO, ONCE. A limit that silently stops drawing
            // some blocks is a limit nobody can diagnose from in the game -
            // the panels just sit there stale and look broken.
            int limit = _panels.Count;
            if (limit > cfg.MaxPanels)
            {
                limit = cfg.MaxPanels;
                if (!_panelCapReported)
                {
                    _panelCapReported = true;
                    GameBridge.Log(LogLevel.Warn, string.Format(
                        "This world has {0} panels and MaxPanels is {1}; the rest are not " +
                        "being drawn. Raise Panels/MaxPanels or use fewer blocks.",
                        _panels.Count, cfg.MaxPanels));
                }
            }

            // The contract board's list is shared by every board, because
            // the terminal control is registered once for the block TYPE.
            // Rebuilt here so a board opened at any moment is current.
            GameBridge.BoardJobs = BoardJobRows();

            for (int i = 0; i < limit; i++) DrawPanel(_panels[i]);
        }

        private void DrawPanel(PanelBlock panel)
        {
            try
            {
                // THE SETTINGS PANEL DRAWS BEFORE THE OWNER CHECK, and it is
                // the only one that may. Every other panel answers a
                // question about somebody - your standing, your contracts,
                // your rigs - so it needs a somebody to answer for. World
                // settings belong to the world; an unowned block bolted to
                // a wall can show them without impersonating anyone.
                //
                // It also cannot be a permission hole, because the face is
                // read-only. Changing any of it means pressing a terminal
                // button, and every one of those submits a command through
                // Commands.Execute, which is where the gate lives.
                if (panel.Kind == PanelKind.Settings)
                {
                    DrawSettingsPanel(panel);
                    return;
                }

                // THE SHOPFRONT, also before the owner check, and for a
                // reason of its own: a sign is not asking a question on
                // anybody's behalf. It is telling whoever flies past what
                // this grid sells, which is a fact about the GRID. An
                // unowned block bolted to a shop still describes the shop.
                if (panel.Kind == PanelKind.Sign)
                {
                    DrawSign(panel);
                    return;
                }

                // The record screen. Unlike the settings face this one IS
                // about a person - it is what the mod said to THEM - so it
                // needs an owner, and falls through to the owner check
                // below if it has not got one.
                if (panel.Kind == PanelKind.NoticeBoard && panel.OwnerIdentityId != 0L)
                {
                    GameBridge.WritePanel(panel.EntityId,
                        NoticeLog.Render(NoticesFor(panel.OwnerIdentityId),
                                         GameBridge.ElapsedSeconds,
                                         Panels.DefaultLines));
                    return;
                }

                // WHOSE READOUT IS IT? The block owner's. A panel is not a
                // person and has no standing, no wallet and no rap sheet of
                // its own, so every question it asks has to be asked on
                // somebody's behalf - and the only somebody a block has is
                // whoever owns it.
                if (panel.OwnerIdentityId == 0L)
                {
                    GameBridge.WritePanel(panel.EntityId, Panels.Unowned());
                    return;
                }

                ulong steam;
                if (!GameBridge.TryGetSteamId(panel.OwnerIdentityId, out steam) || steam == 0UL)
                {
                    GameBridge.WritePanel(panel.EntityId, Panels.Unowned());
                    return;
                }

                string command, title;

                switch (panel.Kind)
                {
                    case PanelKind.JobBoard:
                        command = Panels.JobReadCommand();
                        title = "CONTRACTS";
                        break;

                    case PanelKind.RigPanel:
                        command = Panels.RigReadCommand();
                        title = "MINING RIG";
                        break;

                    default:
                        var spec = Panels.Parse(panel.Name);
                        if (spec == null)
                        {
                            GameBridge.WritePanel(panel.EntityId, Panels.Refusal(null));
                            return;
                        }

                        // THE GATE. Everything above this line is about
                        // which block; this is the line that decides whether
                        // a string off a block name may be executed at all.
                        if (!Panels.IsReadable(spec.Verb))
                        {
                            GameBridge.WritePanel(panel.EntityId, Panels.Refusal(spec));
                            return;
                        }

                        command = spec.CommandLine;
                        title = spec.Title;
                        break;
                }

                string body = Commands.Execute(steam, command);
                GameBridge.WritePanel(panel.EntityId,
                    Panels.Render(title, body ?? "", Panels.DefaultWidth, Panels.DefaultLines));
            }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "Drawing panel " + panel.EntityId +
                                              " threw: " + e.Message);
            }
        }

        /// <summary>
        /// The settings panel's face: what the world is currently set to.
        ///
        /// READ STRAIGHT OFF THE LIVE CONFIG every draw, never off a cached
        /// copy. The whole value of this block is that somebody can look at
        /// it and know; a face showing what the settings were a minute ago
        /// is worse than no face, because it would be believed.
        ///
        /// The layout itself is in Panels, where the harness can render
        /// every combination of it without a world.
        /// </summary>
        private void DrawSettingsPanel(PanelBlock panel)
        {
            if (_config == null)
            {
                // Not "unowned" - the block is fine, the mod has not
                // finished loading. Saying so is what stops somebody
                // renaming a working block to fix a problem it does
                // not have.
                GameBridge.WritePanel(panel.EntityId, Panels.Render(
                    "SETTINGS", "Still loading.", Panels.DefaultWidth, Panels.DefaultLines));
                return;
            }

            int hunters = _config.Crime != null ? _config.Crime.MaxHunters : 0;

            GameBridge.WritePanel(panel.EntityId, Panels.SettingsFace(
                _config.HostilesEnabled,
                _config.Difficulty,
                _config.GraceMinutes,
                hunters,
                _config.Notices,
                _config.EconomyEnabled,
                _config.AirborneTraffic,
                Panels.DefaultWidth));
        }

        /// <summary>
        /// The contract board's rows.
        ///
        /// THE NUMBER IS THE JOB'S OWN ID, not its position in the list.
        /// /hope take takes an Id and /hope jobs prints an Id, so a board
        /// numbering its rows 1, 2, 3 would send people to claim whatever
        /// contract happened to hold that id - a wrong job, silently, and
        /// only sometimes. The board is a second face on the same list and
        /// has to speak the same language.
        ///
        /// OFFERED ONLY. The terminal control is registered once for the
        /// block TYPE, so this list is shared by every board in the world
        /// and by everyone looking at one. Unclaimed work is public and
        /// safe to show anybody; a contract somebody is already carrying is
        /// theirs, and belongs in their /hope jobs, not on a shared board.
        /// </summary>
        private List<Panels.JobRow> BoardJobRows()
        {
            var rows = new List<Panels.JobRow>();
            try
            {
                if (_state == null || _state.Crime == null) return rows;
                var jobs = _state.Crime.Jobs;
                if (jobs == null) return rows;

                for (int i = 0; i < jobs.Count; i++)
                {
                    var j = jobs[i];
                    if (j == null || j.State != JobState.Offered) continue;

                    string what = j.Kind == JobKind.Raid
                        ? "destroy " + j.TargetRule
                        : j.Amount + "x " + j.Item;

                    string where = j.Kind == JobKind.Raid ? "" : " to " + j.Destination;

                    rows.Add(new Panels.JobRow((int)j.Id,
                        j.Faction + ": " + what + where + " - " +
                        Ledger.Format(j.RewardSparks, _config.Currency.Ticker)));
                }
            }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "BoardJobRows threw: " + e.Message);
            }
            return rows;
        }

        private void FleetTick()
        {
            var cfg = _config.Fleet;
            var all = _state.Contracts;
            if (cfg == null || all == null || all.Count == 0) return;

            double now = GameBridge.ElapsedSeconds;
            bool dirty = false;

            for (int i = all.Count - 1; i >= 0; i--)
            {
                var c = all[i];
                if (c == null) { all.RemoveAt(i); dirty = true; continue; }

                // A grid that has been blown up, ground down or otherwise
                // left the world takes its contract with it. Refunding here
                // would be wrong: the ship did the work, it just did not
                // survive it.
                if (!GameBridge.GridExists(c.GridEntityId))
                {
                    Tell(c.Hirer, FleetLabel(c) + " is gone.", Talk.Fleet);
                    EndContract(c, "destroyed");
                    all.RemoveAt(i); dirty = true; continue;
                }

                if (Fleet.Expired(c, now))
                {
                    Tell(c.Hirer, FleetLabel(c) + " is out of contract and going back to work.", Talk.Fleet);
                    EndContract(c, "expired");
                    all.RemoveAt(i); dirty = true; continue;
                }

                // Somebody climbed in. Command ends rather than fighting
                // them for the stick - see GridIsPiloted.
                if (GameBridge.GridIsPiloted(c.GridEntityId))
                {
                    Tell(c.Hirer, FleetLabel(c) + " has a pilot aboard. Command released.", Talk.Fleet);
                    EndContract(c, "boarded");
                    all.RemoveAt(i); dirty = true; continue;
                }

                Vector3D where; string name;
                if (!GameBridge.TryGetGridInfo(c.GridEntityId, out where, out name)) continue;
                if (string.IsNullOrEmpty(c.Label)) c.Label = name;

                var sense = new FleetSense();
                sense.Position = where;
                sense.Now = now;
                sense.BaseSpeed = FleetBaseSpeed(c);
                Vector3D hirerAt;
                sense.HirerKnown = GameBridge.TryGetPlayerPosition(c.Hirer, out hirerAt);
                sense.HirerPosition = hirerAt;

                var steer = Fleet.Steer(cfg, c, sense);
                if (steer.JustArrived)
                {
                    c.Arrived = true;
                    dirty = true;
                    Tell(c.Hirer, FleetLabel(c) + " has arrived.", Talk.Fleet);
                }

                ApplyFleetSteer(c, steer, sense);
                DrawFleetMarker(c, where, steer, now);
            }

            if (dirty) SaveState();

            // The consoles, on a slower clock than the steering. A screen
            // that redraws four times a second is a screen nobody can read,
            // and every redraw is a CustomData write that replicates.
            if (++_consoleCounter >= ConsoleEveryNTicks)
            {
                _consoleCounter = 0;
                try { PublishFleetConsoles(); PublishTacticalPlots(); }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Warn, "Fleet console publish threw: " + e.Message);
                }
            }
        }

        private int _consoleCounter;
        private List<long> _consoles;
        private double _consolesFoundAt = double.NegativeInfinity;

        /// <summary>How often to go looking for newly built consoles. The
        /// search is an entity walk; the redraw is not.</summary>
        private const double ConsoleRescanSeconds = 30.0;

        /// <summary>Roughly once a second, at the fleet tick's cadence.</summary>
        private const int ConsoleEveryNTicks = 4;

        /// <summary>
        /// Draw every fleet console in the world.
        ///
        /// A console shows the fleet of whoever OWNS the block, not of
        /// whoever is looking at it. That is the only answer that works
        /// server-side: the server draws one screen per panel, and it has to
        /// pick a player. Owning the block you built is the least surprising
        /// rule, and a second player who wants their own board builds their
        /// own - which costs one LCD.
        /// </summary>
        private void PublishFleetConsoles()
        {
            // FINDING the consoles walks every grid in the world; DRAWING
            // them does not. Those are wildly different costs and must not
            // share a clock: players build an LCD once and then look at it
            // for an hour, so the search is rare and the redraw is not.
            double now = GameBridge.ElapsedSeconds;
            if (_consoles == null || now - _consolesFoundAt >= ConsoleRescanSeconds)
            {
                _consoles = GameBridge.FindFleetConsoles();
                _consolesFoundAt = now;
            }

            var consoles = _consoles;
            if (consoles == null || consoles.Count == 0) return;

            for (int i = 0; i < consoles.Count; i++)
            {
                long blockId = consoles[i];
                long owner = GameBridge.BlockOwner(blockId);
                if (owner == 0L) continue;      // gone, or nobody owns it

                Vector3D at; string name;
                bool located = GameBridge.TryGetGridInfo(blockId, out at, out name);

                var d = FleetView(owner, GameBridge.PlayerName(owner), at, located);
                GameBridge.WriteFleetConsole(blockId,
                                             FleetPanel.Render(d, FleetPanel.DefaultWidth),
                                             FleetPanel.RenderMachine(d));
            }
        }

        /// <summary>
        /// Move the hull.
        ///
        /// A commanded ship is flown the same way every other airborne
        /// encounter is - by heading and speed through the cruise keeper -
        /// because that is the only thing in this mod that actually holds a
        /// grid up. Aiming its velocity at the destination instead would be
        /// overwritten by the very next keeper pass. See Fleet.Steer.
        /// </summary>
        private void ApplyFleetSteer(FleetContract c, FleetSteer steer, FleetSense sense)
        {
            if (!steer.Steer) return;

            var enc = c.EncounterId != 0L ? FindEncounter(c.EncounterId) : null;
            if (enc != null)
            {
                // A chartered encounter keeps its own row, so the ordinary
                // keeper flies it and command only changes what it is aimed
                // at. One steering path, not two.
                if (steer.Heading.LengthSquared() > 0.0001) enc.CruiseHeading = steer.Heading;
                if (enc.BaseSpeed <= 0.0) enc.BaseSpeed = enc.CruiseSpeed;
                enc.CruiseSpeed = enc.BaseSpeed * steer.SpeedFraction;
                return;
            }

            // An owned or rented grid has no encounter row, so it is flown
            // directly. Altitude is held where it already is: a fleet order
            // is a course, not a licence to change how high somebody's ship
            // flies.
            double speed = sense.BaseSpeed * steer.SpeedFraction;
            Vector3D heading = steer.Heading.LengthSquared() > 0.0001
                ? steer.Heading
                : Vector3D.Zero;

            double altitude;
            if (!GameBridge.TryGetGroundClearance(c.GridEntityId, out altitude) || altitude <= 0.0)
                altitude = 0.0;

            GameBridge.HoldCruise(c.GridEntityId, heading, speed, altitude,
                                  _config.CruiseClimbRate);
        }

        /// <summary>
        /// How fast to fly a commanded ship.
        ///
        /// A CHARTERED encounter keeps the speed it was built with - it is
        /// our ship, tuned against its own rule, and a trade convoy should
        /// not start moving like a fighter because somebody hired it.
        ///
        /// AN OWNED OR RENTED GRID IS SOMEBODY ELSE'S SHIP, and the number
        /// here is ASSIGNED to its LinearVelocity. This line used to read
        ///
        ///     return _config.Fleet != null ? 60.0 : 60.0;
        ///
        /// which is a conditional with one answer: a hardcoded 60 m/s
        /// applied to a player's own ship, in a world that may allow four
        /// times that. A subscriber running a speed mod reported this mod
        /// as breaking it, and the report was correct.
        ///
        /// So the world is asked. The decision itself is in Fleet, where a
        /// harness can check every branch of it without a game.
        /// </summary>
        private double FleetBaseSpeed(FleetContract c)
        {
            var enc = c.EncounterId != 0L ? FindEncounter(c.EncounterId) : null;
            if (enc != null && enc.BaseSpeed > 0.0) return enc.BaseSpeed;
            if (enc != null && enc.CruiseSpeed > 0.0) return enc.CruiseSpeed;

            return Fleet.CruiseSpeedFor(_config != null ? _config.Fleet : null,
                                        WorldCruiseCap(c));
        }

        /// <summary>
        /// The world's cap for the grid being flown, cached for a minute.
        ///
        /// CACHED BECAUSE THE KEEPER RUNS OVER EVERY CONTRACT, and reading
        /// a definition per ship per tick is work for a number that only
        /// changes when somebody edits their mod list. Short enough that a
        /// world which does change it is picked up without a reload.
        ///
        /// PER GRID SIZE, because small and large grids have separate caps
        /// and most speed mods set them differently.
        /// </summary>
        private double WorldCruiseCap(FleetContract c)
        {
            double now = GameBridge.ElapsedSeconds;
            bool large = c == null || GameBridge.GridIsLarge(c.GridEntityId);

            if (now - _speedCapAt >= SpeedCapRefreshSeconds)
            {
                _speedCapAt = now;
                _speedCapLarge = GameBridge.WorldMaxSpeed(true);
                _speedCapSmall = GameBridge.WorldMaxSpeed(false);
            }
            return large ? _speedCapLarge : _speedCapSmall;
        }

        private double _speedCapAt = -1000.0;
        private double _speedCapLarge;
        private double _speedCapSmall;
        private const double SpeedCapRefreshSeconds = 60.0;

        /// <summary>
        /// One marker per commanded ship, on the commander's list only.
        ///
        /// Per-identity is what makes this multiplayer-safe with no client
        /// mod: the game replicates a GPS to its owner and nobody else has
        /// another commander's fleet cluttering their HUD.
        /// </summary>
        private void DrawFleetMarker(FleetContract c, Vector3D where, FleetSteer steer, double now)
        {
            GameBridge.SetFleetMarker(c.Hirer, "s" + c.GridEntityId,
                                      Fleet.MarkerName(c, now) + " - " + steer.Doing,
                                      where, true);

            // And where it is going, so an order has somewhere to point at.
            bool wantsMark = c.Order == FleetOrder.Move || c.Order == FleetOrder.Patrol;
            GameBridge.SetFleetMarker(c.Hirer, "d" + c.GridEntityId,
                                      Fleet.OrderName(c.Order) + " - " + FleetLabel(c),
                                      c.Destination, wantsMark && !c.Arrived);
        }

        /// <summary>
        /// Give a ship back.
        ///
        /// THE WEAPONS COME BACK ON, and that line is the whole reason
        /// this comment is long. Hold fire sets Enabled=false on every gun
        /// on the grid and its subgrids; Enabled is stored with the BLOCK,
        /// so it outlives the contract, the save and the reload. This
        /// method used to clear two markers and return.
        ///
        /// The result was a ship disarmed for good, by the most ordinary
        /// sequence there is: hold fire to slip past something, then climb
        /// in to fly it yourself - and the pilot guard ends the contract
        /// the moment you sit down. No message, nothing connecting cause
        /// to effect, and turrets that stay off forever.
        ///
        /// That was worse than the bug it replaced. Hold fire doing
        /// nothing was an unkept promise; hold fire that cannot be undone
        /// gets somebody killed in their own ship.
        /// </summary>
        private void EndContract(FleetContract c, string why)
        {
            if (c == null) return;
            GameBridge.SetFleetMarker(c.Hirer, "s" + c.GridEntityId, "", Vector3D.Zero, false);
            GameBridge.SetFleetMarker(c.Hirer, "d" + c.GridEntityId, "", Vector3D.Zero, false);

            if (Fleet.NeedsWeaponRelease(c.Stance) && c.GridEntityId != 0L)
            {
                bool standDown;
                int back = GameBridge.ApplyStance(c.GridEntityId,
                                                  Fleet.ReleasePolicy(), out standDown);

                // SAID OUT LOUD, because a player who set hold fire needs
                // to know it is over. Silence here is how they end up
                // assuming they are still quiet when they are not.
                if (back > 0)
                    Tell(c.Hirer, FleetLabel(c) + ": hold fire is over, " + back +
                                  " weapon" + (back == 1 ? "" : "s") + " switched back on.", Talk.Fleet);
            }

            var enc = c.EncounterId != 0L ? FindEncounter(c.EncounterId) : null;
            if (enc != null && enc.BaseSpeed > 0.0) enc.CruiseSpeed = enc.BaseSpeed;
        }

        private string FleetLabel(FleetContract c)
        {
            if (c == null) return "A ship";
            if (!string.IsNullOrEmpty(c.Label)) return c.Label;
            return "Ship #" + c.GridEntityId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private void Tell(long identityId, string message, Talk subject)
        {
            Tell(identityId, message, Notice.Important, 5000, subject);
        }

        /// <summary>A message with its own on-screen duration. Important
        /// by default: these are the greeting, the invitation and the
        /// warning, and a player who has not muted the mod wants them.</summary>
        private void Tell(long identityId, string message, int durationMs, Talk subject)
        {
            Tell(identityId, message, Notice.Important, durationMs, subject);
        }

        /// <summary>
        /// The one place this mod is allowed to interrupt somebody.
        ///
        /// Every notification routes through here so the volume control
        /// has a single point to work at. It used to be several scattered
        /// GameBridge.NotifyPlayer calls with no gate at all, which is how
        /// the mod ended up talking constantly with no way to stop it.
        /// </summary>
        private void Tell(long identityId, string message, Notice importance, int durationMs)
        {
            Tell(identityId, message, importance, durationMs, Talk.Fleet);
        }

        /// <summary>
        /// The one place this mod interrupts anybody, now with a subject
        /// attached and a record kept.
        ///
        /// THE RECORD IS WRITTEN BEFORE THE GATE. That ordering is the
        /// whole point: a player may silence every subject and lose
        /// nothing, because a [hope log] screen still holds what would
        /// have been said. It is also how we find out what the mod is
        /// actually saying to somebody, which through four wrong
        /// theories about a spam report we had no way to do.
        /// </summary>
        private void Tell(long identityId, string message, Notice importance,
                          int durationMs, Talk subject)
        {
            if (identityId == 0L || string.IsNullOrEmpty(message)) return;

            // The plan is decided in NoticeLog.Plan, not here, so the
            // rule "record even when silenced" is somewhere a harness can
            // fail on. Written inline, it was swapped once and nothing
            // caught it.
            var plan = NoticeLog.Plan(MayTell(identityId, importance, subject));

            if (plan.Record) Remember(identityId, subject, message, plan.Show);
            if (!plan.Show) return;

            try { GameBridge.NotifyPlayer(identityId, message, durationMs); }
            catch (Exception) { }
        }

        /// <summary>The per-player record, in memory only. See
        /// NoticeLog for why it is not saved.</summary>
        private readonly Dictionary<long, List<NoticeEntry>> _noticeLog =
            new Dictionary<long, List<NoticeEntry>>();

        private void Remember(long identityId, Talk subject, string message, bool delivered)
        {
            try
            {
                List<NoticeEntry> log;
                if (!_noticeLog.TryGetValue(identityId, out log))
                {
                    log = new List<NoticeEntry>();
                    _noticeLog[identityId] = log;
                }
                NoticeLog.Add(log, GameBridge.ElapsedSeconds, subject, message, delivered);
            }
            catch (Exception) { }
        }

        /// <summary>One player's record, never null.</summary>
        public List<NoticeEntry> NoticesFor(long identityId)
        {
            List<NoticeEntry> log;
            if (_noticeLog.TryGetValue(identityId, out log) && log != null) return log;
            return new List<NoticeEntry>();
        }

        /// <summary>Is this player willing to hear this kind of message?</summary>
        public bool MayTell(long identityId, Notice importance)
        {
            return MayTell(identityId, importance, Talk.Fleet);
        }

        /// <summary>Is this player willing to hear this subject?</summary>
        public bool MayTell(long identityId, Notice importance, Talk subject)
        {
            NoticeLevel level;
            if (_config == null || !Notices.TryParse(_config.Notices, out level))
                level = NoticeLevel.Important;

            bool muted = _state != null && _state.MutedIdentities != null &&
                         _state.MutedIdentities.Contains(identityId);

            // The per-subject switches sit INSIDE the mute, not beside
            // it: /hope quiet still means everything, and switching one
            // subject off never turns another back on.
            if (!muted && Talkback.IsOff(TalkMask(identityId), subject))
                return false;

            return Notices.Allows(level, muted, importance);
        }

        /// <summary>The world volume as a word, for the readout.</summary>
        public string NoticeLevelName()
        {
            NoticeLevel level;
            if (_config == null || !Notices.TryParse(_config.Notices, out level))
                level = NoticeLevel.Important;
            return level.ToString().ToLowerInvariant();
        }

        /// <summary>The subjects this player has switched off.</summary>
        public int TalkMask(long identityId)
        {
            if (_state == null || _state.TalkPrefs == null) return 0;
            for (int i = 0; i < _state.TalkPrefs.Count; i++)
            {
                var pref = _state.TalkPrefs[i];
                if (pref != null && pref.IdentityId == identityId) return pref.OffMask;
            }
            return 0;
        }

        /// <summary>Switch one subject off or back on for one player.</summary>
        public void SetTalk(long identityId, Talk subject, bool off)
        {
            if (_state == null || identityId == 0L) return;
            if (_state.TalkPrefs == null) _state.TalkPrefs = new List<TalkPref>();

            for (int i = 0; i < _state.TalkPrefs.Count; i++)
            {
                var pref = _state.TalkPrefs[i];
                if (pref == null || pref.IdentityId != identityId) continue;
                pref.OffMask = Talkback.With(pref.OffMask, subject, off);
                SaveState();
                return;
            }

            _state.TalkPrefs.Add(new TalkPref
            {
                IdentityId = identityId,
                OffMask = Talkback.With(0, subject, off)
            });
            SaveState();
        }

        /// <summary>Mute or unmute one player. Returns the new state.</summary>
        public bool SetMuted(long identityId, bool muted)
        {
            if (_state == null) return false;
            if (_state.MutedIdentities == null) _state.MutedIdentities = new List<long>();

            bool already = _state.MutedIdentities.Contains(identityId);
            if (muted && !already) _state.MutedIdentities.Add(identityId);
            else if (!muted && already) _state.MutedIdentities.Remove(identityId);

            SaveState();
            return muted;
        }

        /// <summary>Is this player muted?</summary>
        public bool IsMuted(long identityId)
        {
            return _state != null && _state.MutedIdentities != null &&
                   _state.MutedIdentities.Contains(identityId);
        }

        /// <summary>The row for an encounter, or null when the scheduler has
        /// forgotten it - which is a real case, and why a contract keys on
        /// the GRID rather than on the row.</summary>
        // =============================================================
        //  HE'S JOBS ON THE GAME'S CONTRACT BLOCKS
        //
        //  A job already lives on /hope jobs and on a board LCD. Both are
        //  places a player has to be told about; the contract block on a
        //  station is where they look anyway. So the SAME job is mirrored
        //  there, and Crime stays the authority - a contract is a shop
        //  window, never a second copy of the work.
        //
        //  The one invariant that matters: the game is offered a reward of
        //  ZERO credits, and HE pays the job's Sparks on delivery exactly
        //  where it already did. See JobContracts for the measurement that
        //  forces this, and CrimeTest for the assertion that keeps it.
        // =============================================================
        private bool _contractsHooked;

        /// <summary>
        /// Put every postable job on its station's contract block, and take
        /// down the ones that are no longer on offer. Cheap: it only looks
        /// at jobs whose state actually calls for a change.
        /// </summary>
        private void SyncJobContracts(double now)
        {
            if (_state == null || _state.Crime == null) return;
            if (!GameBridge.ContractSystemReady()) return;

            string ticker = _config != null && _config.Currency != null
                          ? _config.Currency.Ticker : "SPK";

            var jobs = _state.Crime.Jobs;
            for (int i = 0; i < jobs.Count; i++)
            {
                var job = jobs[i];
                if (job == null) continue;

                if (JobContracts.ShouldWithdraw(job, now))
                {
                    GameBridge.WithdrawJobContract(job.ContractId);
                    job.ContractId = 0L;
                    continue;
                }

                if (!JobContracts.ShouldPost(job, now)) continue;

                // The station that wants the goods. Origin and destination
                // are the same station for every seed this mod makes, so
                // there is no second place this could be posted.
                var enc = FindEncounter(job.DestinationId);
                if (enc == null || enc.GridEntityIds.Count == 0) continue;

                long blockId = 0L;
                for (int g = 0; g < enc.GridEntityIds.Count && blockId == 0L; g++)
                    blockId = GameBridge.FindContractBlockOnGrid(enc.GridEntityIds[g]);

                // No contract block on that hull is ordinary, not a fault -
                // plenty of prefabs do not have one. The job stays on
                // /hope jobs and the board, which is where it was already.
                if (blockId == 0L) continue;

                long contractId = GameBridge.PostJobContract(
                    "HopelessJob", blockId,
                    JobContracts.NameFor(job),
                    JobContracts.DescriptionFor(job, ticker),
                    JobContracts.DurationSeconds(job, now),
                    job.RewardReputation, 0);

                if (contractId != 0L) job.ContractId = contractId;
            }
        }

        /// <summary>
        /// A player pressed Accept on a station's contract block. Claim the
        /// job through the same call /hope take uses, so there is one path
        /// to being the holder of a job and not two.
        /// </summary>
        private void OnContractAccepted(long contractId, long identityId)
        {
            if (_state == null || _state.Crime == null) return;

            var job = JobContracts.FindByContract(_state.Crime, contractId);
            if (job == null) return;   // somebody else's contract, not ours

            string no = Crime.Take(_state.Crime, job.Id, identityId);
            if (no != null)
            {
                // The block let them accept something Crime will not give
                // them. Say so rather than leaving them holding a contract
                // for work they do not have.
                GameBridge.Log(LogLevel.Info,
                    "A contract accept for job #" + job.Id + " was refused: " + no);
                Tell(identityId, no, Talk.Contracts);
                GameBridge.FailJobContract(contractId);
                job.ContractId = 0L;
                return;
            }

            Tell(identityId, string.Format(
                "Job #{0} is yours. {1}", job.Id,
                JobContracts.DescriptionFor(job, _config != null && _config.Currency != null
                                                 ? _config.Currency.Ticker : "SPK")),
                Talk.Contracts);
        }

        /// <summary>
        /// A player abandoned or failed one at the block. The job goes back
        /// on offer - it was never theirs to destroy.
        /// </summary>
        private void OnContractDropped(long contractId, long identityId, bool isAbandon)
        {
            if (_state == null || _state.Crime == null) return;

            var job = JobContracts.FindByContract(_state.Crime, contractId);
            if (job == null) return;

            if (job.State == JobState.Taken && job.HolderId == identityId)
            {
                job.State = JobState.Offered;
                job.HolderId = 0L;
            }
            job.ContractId = 0L;
        }

        /// <summary>
        /// Tell the game a contract is done, if this job had one. Called
        /// where HE already completes a job, so the money and the standing
        /// keep coming from the one place that was always paying them.
        /// </summary>
        private void CloseJobContract(Job job)
        {
            if (job == null || job.ContractId == 0L) return;
            GameBridge.FinishJobContract(job.ContractId);
            job.ContractId = 0L;
        }

        private ActiveEncounter FindEncounter(long encounterId)
        {
            if (_state == null || _state.Active == null || encounterId == 0L) return null;
            for (int i = 0; i < _state.Active.Count; i++)
            {
                var e = _state.Active[i];
                if (e != null && e.Id == encounterId) return e;
            }
            return null;
        }

        // ---- what a player can actually do ---------------------------

        /// <summary>Take command of a grid you own. No fee, no clock.</summary>
        public string CommandOwnedGrid(PlayerInfo caller)
        {
            var cfg = _config.Fleet;
            if (cfg == null || !cfg.Enabled) return "Fleet command is switched off in this world.";

            long gridId; string gridName;
            if (!GameBridge.TryGetGridUnderPlayer(caller.IdentityId, out gridId, out gridName))
                return "Stand on or in the grid you want to command.";

            var existing = Fleet.FindByGrid(_state.Contracts, gridId);
            if (existing != null)
                return existing.Hirer == caller.IdentityId
                    ? gridName + " is already under your command."
                    : gridName + " is under somebody else's command.";

            string why;
            bool owned = GameBridge.GridOwnedBy(gridId, caller.IdentityId);
            bool piloted = GameBridge.GridIsPiloted(gridId);
            int held = Fleet.CountOf(_state.Contracts, caller.IdentityId, FleetSource.Owned);
            if (!Fleet.CanCommandOwned(cfg, owned, piloted, held, out why))
                return "No: " + why + ".";

            var c = new FleetContract
            {
                Source = FleetSource.Owned,
                GridEntityId = gridId,
                Label = gridName,
                Hirer = caller.IdentityId,
                HirerName = caller.DisplayName,
                Owner = caller.IdentityId,
                OwnerName = caller.DisplayName,
                StartedAt = GameBridge.ElapsedSeconds,
                ExpiresAt = double.MaxValue,
                Order = FleetOrder.Hold,
                Stance = FleetStance.Defensive
            };
            _state.Contracts.Add(c);
            SaveState();

            return gridName + " is under your command. /hope order " +
                   gridId.ToString(Inv) + " move <waypoint>, or use a fleet console.";
        }

        /// <summary>
        /// Charter an encounter from its faction, or hire another player's
        /// listed ship. One command, because from the player's side it is
        /// one act - "get me that ship for a while" - and which of the two
        /// it is depends on who owns it, not on which word they typed.
        /// </summary>
        public string HireShip(PlayerInfo caller, long targetId, int minutes)
        {
            var cfg = _config.Fleet;
            if (cfg == null || !cfg.Enabled) return "Fleet command is switched off in this world.";

            minutes = Fleet.ClampMinutes(cfg, minutes);
            double now = GameBridge.ElapsedSeconds;

            var offer = Fleet.FindOffer(_state.Offers, targetId);
            if (offer != null) return HireMercenary(caller, offer, minutes, now);

            return CharterEncounter(caller, targetId, minutes, now);
        }

        private string HireMercenary(PlayerInfo caller, FleetOffer offer, int minutes, double now)
        {
            var cfg = _config.Fleet;
            var led = _state.Ledger;

            if (Fleet.FindByGrid(_state.Contracts, offer.GridEntityId) != null)
                return offer.Label + " is already out on hire.";
            if (GameBridge.GridIsPiloted(offer.GridEntityId))
                return offer.Label + " has somebody in the cockpit.";

            long balance = Ledger.BalanceOf(led, caller.IdentityId);
            int held = Fleet.CountOf(_state.Contracts, caller.IdentityId, FleetSource.Mercenary);

            string why;
            if (!Fleet.CanHireMercenary(cfg, offer, caller.IdentityId, held, balance, minutes, out why))
                return "No: " + why + ".";

            long fee = Fleet.QuoteMercenary(offer, minutes);
            Ledger.WalletFor(led, _config.Currency, caller.IdentityId, caller.DisplayName, now);
            Ledger.WalletFor(led, _config.Currency, offer.Owner, offer.OwnerName, now);

            string error;
            long moved = Ledger.Transfer(led, _config.Currency, caller.IdentityId, offer.Owner,
                                         fee, now, "hire of " + offer.Label, out error);
            if (moved <= 0L) return "Payment failed: " + error;

            var c = new FleetContract
            {
                Source = FleetSource.Mercenary,
                GridEntityId = offer.GridEntityId,
                Label = offer.Label,
                Hirer = caller.IdentityId,
                HirerName = caller.DisplayName,
                Owner = offer.Owner,
                OwnerName = offer.OwnerName,
                RatePerMinute = offer.RatePerMinute,
                FeePaid = moved,
                StartedAt = now,
                ExpiresAt = now + minutes * 60.0,
                Order = FleetOrder.Hold,
                Stance = FleetStance.Defensive
            };
            _state.Contracts.Add(c);
            SaveState();

            Tell(offer.Owner, caller.DisplayName + " hired " + offer.Label + " for " +
                              minutes.ToString(Inv) + " minutes. " +
                              Ledger.Format(moved, _config.Currency.Ticker) + " paid.", Talk.Fleet);

            return "Hired " + offer.Label + " from " + offer.OwnerName + " for " +
                   minutes.ToString(Inv) + " minutes. " +
                   Ledger.Format(moved, _config.Currency.Ticker) + " paid.";
        }

        private string CharterEncounter(PlayerInfo caller, long encounterId, int minutes, double now)
        {
            var cfg = _config.Fleet;
            var enc = FindEncounter(encounterId);
            if (enc == null)
                return "No encounter #" + encounterId.ToString(Inv) +
                       ", and no ship listed for hire with that id. /hope ships";

            if (Fleet.Find(_state.Contracts, encounterId) != null)
                return "#" + encounterId.ToString(Inv) + " is already under contract.";

            long gridId = enc.GridEntityIds != null && enc.GridEntityIds.Count > 0
                ? enc.GridEntityIds[0] : 0L;
            if (gridId == 0L || !GameBridge.GridExists(gridId))
                return "#" + encounterId.ToString(Inv) + " has nothing left to charter.";

            string faction = GameBridge.GetGridFactionTag(gridId);
            if (string.IsNullOrEmpty(faction))
                return "Nobody owns #" + encounterId.ToString(Inv) + ", so nobody can hire it out.";

            // The game's own reputation, not this mod's delta: what matters
            // is whether they actually like you, however you got there.
            int standing = GameBridge.GetReputation(caller.IdentityId, faction);

            // "At war" here is the reputation floor the behaviour profiles
            // already use for hostility, rather than a separate list - a
            // faction that shoots you on sight is not going to take a
            // charter, and there should not be two answers to that.
            bool atWar = standing <= HostileReputation;
            int held = Fleet.CountOf(_state.Contracts, caller.IdentityId, FleetSource.Charter);

            string why;
            if (!Fleet.CanHire(cfg, standing, held, atWar, out why))
                return faction + " will not take the job: " + why + ".";

            // The SAME multiplier that moves the price of ore at their
            // stations. One discount table, not two.
            double multiplier = Crime.PriceFactor(_config.Crime, standing, true);
            long fee = Fleet.Quote(cfg, minutes, multiplier);

            var led = _state.Ledger;
            Ledger.WalletFor(led, _config.Currency, caller.IdentityId, caller.DisplayName, now);
            if (Ledger.BalanceOf(led, caller.IdentityId) < fee)
                return "That charter is " + Ledger.Format(fee, _config.Currency.Ticker) +
                       " and you have " +
                       Ledger.Format(Ledger.BalanceOf(led, caller.IdentityId),
                                     _config.Currency.Ticker) + ".";

            // Burned rather than transferred: the payee is a fiction, and a
            // wallet for a faction that does not exist would be a lie in the
            // ledger. The chain records the burn with its reason.
            long burned = Ledger.Burn(led, caller.IdentityId, fee, now,
                                      "charter of #" + encounterId.ToString(Inv) +
                                      " from " + faction);
            if (burned <= 0L) return "Payment failed.";

            Vector3D where; string name;
            GameBridge.TryGetGridInfo(gridId, out where, out name);

            var c = new FleetContract
            {
                Source = FleetSource.Charter,
                EncounterId = encounterId,
                GridEntityId = gridId,
                Label = string.IsNullOrEmpty(name) ? enc.RuleName : name,
                Hirer = caller.IdentityId,
                HirerName = caller.DisplayName,
                Faction = faction,
                FeePaid = burned,
                StartedAt = now,
                ExpiresAt = now + minutes * 60.0,
                Order = FleetOrder.Hold,
                Stance = FleetStance.Defensive
            };
            _state.Contracts.Add(c);
            SaveState();

            return faction + " takes the job. " + c.Label + " is yours for " +
                   minutes.ToString(Inv) + " minutes, " +
                   Ledger.Format(burned, _config.Currency.Ticker) + ".";
        }

        /// <summary>
        /// Give an order to a ship, or to a whole squadron.
        ///
        /// One entry point for both, because from the player's side they are
        /// the same act and only the word differs.
        /// </summary>
        public string OrderTarget(PlayerInfo caller, string target, string orderWord,
                                  string waypoint)
        {
            var ids = Command.Targets(_state.Squadrons, caller.IdentityId, target);
            if (ids.Count == 0)
                return "No ship or squadron called '" + target + "'.";
            if (ids.Count == 1)
                return OrderShip(caller, ids[0], orderWord, waypoint);

            var sb = new StringBuilder();
            int done = 0;
            for (int i = 0; i < ids.Count; i++)
            {
                string line = OrderShip(caller, ids[i], orderWord, waypoint);
                if (line.EndsWith(".", StringComparison.Ordinal) &&
                    line.IndexOf("No:", StringComparison.Ordinal) < 0 &&
                    line.IndexOf("not ", StringComparison.Ordinal) < 0) done++;
                sb.Append("\n  ").Append(line);
            }
            return done + " of " + ids.Count + " ordered." + sb;
        }

        /// <summary>Give one ship an order.</summary>
        public string OrderShip(PlayerInfo caller, long gridId, string orderWord, string waypoint)
        {
            var c = Fleet.FindByGrid(_state.Contracts, gridId);
            if (c == null) return "You do not command anything with id " + gridId.ToString(Inv) + ".";
            if (!Fleet.MayOrder(c, caller.IdentityId))
                return c.Source == FleetSource.Mercenary && c.Owner == caller.IdentityId
                    ? FleetLabel(c) + " is out on hire to " + c.HirerName +
                      ". /hope recall " + gridId.ToString(Inv) + " to end it."
                    : "That is not yours to order.";

            FleetOrder order; string error;
            if (!Fleet.ParseOrder(orderWord, out order, out error)) return error;

            // CAN THE ORDER GET THERE. A ship out of reach keeps whatever it
            // was last told - it was told, and it has no reason to forget -
            // but it will not take a new order. Dropping command at the edge
            // of the envelope would make every long-range order a countdown
            // to the fleet wandering home.
            var link = LinkTo(caller, c);
            if (!link.Reaches)
                return FleetLabel(c) + " is out of reach: " + link.Why;

            if (order == FleetOrder.Move || order == FleetOrder.Patrol)
            {
                if (string.IsNullOrEmpty(waypoint))
                    return Fleet.OrderName(order) + " needs a waypoint. "
                         + "Name one off your own GPS list.";

                Vector3D at;
                if (!GameBridge.TryGetPlayerGps(caller.IdentityId, waypoint, out at))
                    return "No waypoint of yours matches '" + waypoint +
                           "'. Add a GPS where you want it to go.";
                c.Destination = at;
                c.Arrived = false;
            }

            c.Order = order;
            c.OrderedAt = GameBridge.ElapsedSeconds;
            SaveState();

            return FleetLabel(c) + ": " + Fleet.OrderName(order) +
                   (string.IsNullOrEmpty(waypoint) ? "" : " to " + waypoint) + ".";
        }

        public string StanceShip(PlayerInfo caller, long gridId, string stanceWord)
        {
            var c = Fleet.FindByGrid(_state.Contracts, gridId);
            if (c == null) return "You do not command anything with id " + gridId.ToString(Inv) + ".";
            if (!Fleet.MayOrder(c, caller.IdentityId)) return "That is not yours to order.";

            FleetStance stance; string error;
            if (!Fleet.ParseStance(stanceWord, out stance, out error)) return error;

            c.Stance = stance;
            SaveState();

            // AND NOW ACTUALLY DO IT. Until v0.49.0 this method stored the
            // value, saved, and returned a sentence - and nothing anywhere
            // read it again. A ship set to hold fire kept shooting, while
            // the manual and the workshop page both said it would not.
            //
            // The reply now reports how many weapons moved, because "is
            // now hold fire" on a ship that did not stop is precisely the
            // failure that went unnoticed for four releases.
            bool standDown;
            int weapons = GameBridge.ApplyStance(c.GridEntityId,
                                                 Fleet.PolicyFor(stance), out standDown);

            return FleetLabel(c) + " is now " + Fleet.StanceName(stance) + ". " +
                   Fleet.StanceReport(stance, weapons, standDown);
        }

        /// <summary>
        /// Put every commanded ship's weapons back where its stance says
        /// they should be.
        ///
        /// WHY THIS RUNS AGAIN AND AGAIN rather than only on the order.
        /// A stance is stored with the world and a turret's Enabled flag
        /// is stored with the block, and the two drift apart for ordinary
        /// reasons: the world reloads, a turret is built after the order
        /// was given, somebody flips the block by hand in the terminal,
        /// a subgrid is welded on. A stance that only held until the next
        /// reload would be worse than none, because a player who checked
        /// once would trust it.
        ///
        /// CHEAP BECAUSE IT IS RARE. Once a minute, over the contracts
        /// this mod is already keeping, and it stops entirely when a
        /// weapon framework is installed.
        /// </summary>
        private void StanceTick(double now)
        {
            if (_state == null || _state.Contracts == null) return;
            if (now - _stanceAppliedAt < StanceReapplySeconds) return;
            _stanceAppliedAt = now;

            if (!Fleet.MayDriveWeapons(GameBridge.WeaponControl,
                                       GameBridge.WeaponFrameworkInstalled)) return;

            for (int i = 0; i < _state.Contracts.Count; i++)
            {
                var c = _state.Contracts[i];
                if (c == null || c.GridEntityId == 0L) continue;
                bool standDown;
                GameBridge.ApplyStance(c.GridEntityId, Fleet.PolicyFor(c.Stance), out standDown);
                if (standDown) return;
            }
        }

        /// <summary>
        /// Hand the weapon settings to the bridge.
        ///
        /// ONE PLACE, called from every path that loads or reloads the
        /// config. Written inline at all three sites first, which is how
        /// it collided with itself at compile time - three copies of four
        /// lines is three chances to update two of them.
        /// </summary>
        private void PushWeaponSettings()
        {
            if (_config == null) return;
            GameBridge.WeaponFrameworkModIds = _config.WeaponFrameworkModIds;

            Fleet.WeaponControl control;
            if (!Fleet.TryParseControl(_config.WeaponControl, out control))
            {
                // Named, not swallowed. A typo here decides whether the
                // mod touches weapons at all, and silence would leave a
                // server owner believing a setting they never got.
                GameBridge.Log(LogLevel.Warn, "WeaponControl '" +
                    (_config.WeaponControl ?? "") + "' is not one of auto, always or " +
                    "never. Using auto.");
            }
            GameBridge.WeaponControl = control;
        }

        private double _stanceAppliedAt;

        /// <summary>How often stance is re-applied. A minute is far below
        /// the rate anything here changes and far above the rate at which
        /// walking every commanded grid would cost anything.</summary>
        private const double StanceReapplySeconds = 60.0;

        /// <summary>Give a ship back. No refund: you had the use of it.</summary>
        public string ReleaseShip(PlayerInfo caller, long gridId)
        {
            var c = Fleet.FindByGrid(_state.Contracts, gridId);
            if (c == null) return "You do not command anything with id " + gridId.ToString(Inv) + ".";
            if (!Fleet.MayOrder(c, caller.IdentityId)) return "That is not yours to release.";

            EndContract(c, "released");
            _state.Contracts.Remove(c);
            SaveState();
            return FleetLabel(c) + " released.";
        }

        /// <summary>
        /// An owner taking their ship back off a hirer, with the unused
        /// minutes refunded exactly.
        /// </summary>
        public string RecallShip(PlayerInfo caller, long gridId)
        {
            var c = Fleet.FindByGrid(_state.Contracts, gridId);
            if (c == null) return "Nothing of yours with id " + gridId.ToString(Inv) + " is on hire.";
            if (!Fleet.MayRecall(c, caller.IdentityId))
                return "That is not yours to recall.";

            double now = GameBridge.ElapsedSeconds;
            long owed = Fleet.Refund(c, now);
            string note = "";
            if (owed > 0L)
            {
                string error;
                long moved = Ledger.Transfer(_state.Ledger, _config.Currency,
                                             c.Owner, c.Hirer, owed, now,
                                             "recall refund for " + FleetLabel(c), out error);
                note = moved > 0L
                    ? " " + Ledger.Format(moved, _config.Currency.Ticker) + " refunded."
                    : " Refund failed: " + error;
            }

            Tell(c.Hirer, FleetLabel(c) + " was recalled by its owner." + note, Talk.Fleet);
            EndContract(c, "recalled");
            _state.Contracts.Remove(c);
            SaveState();
            return FleetLabel(c) + " recalled." + note;
        }

        /// <summary>List a grid you own on the mercenary board.</summary>
        public string OfferShip(PlayerInfo caller, long ratePerMinute)
        {
            var cfg = _config.Fleet;
            if (cfg == null || !cfg.Enabled || !cfg.AllowMercenaries)
                return "The mercenary board is switched off in this world.";
            if (ratePerMinute <= 0L) return "Set a rate above zero.";

            long gridId; string gridName;
            if (!GameBridge.TryGetGridUnderPlayer(caller.IdentityId, out gridId, out gridName))
                return "Stand on or in the grid you want to list.";
            if (!GameBridge.GridOwnedBy(gridId, caller.IdentityId))
                return "That grid is not yours to hire out.";
            if (Fleet.FindByGrid(_state.Contracts, gridId) != null)
                return gridName + " is under command already. Release it first.";

            var existing = Fleet.FindOffer(_state.Offers, gridId);
            if (existing != null)
            {
                existing.RatePerMinute = ratePerMinute;
                existing.Label = gridName;
                SaveState();
                return gridName + " is now listed at " + ratePerMinute.ToString(Inv) + "/min.";
            }

            _state.Offers.Add(new FleetOffer
            {
                GridEntityId = gridId,
                Owner = caller.IdentityId,
                OwnerName = caller.DisplayName,
                Label = gridName,
                RatePerMinute = ratePerMinute,
                ListedAt = GameBridge.ElapsedSeconds
            });
            SaveState();
            return gridName + " listed for hire at " + ratePerMinute.ToString(Inv) + "/min.";
        }

        public string WithdrawOffer(PlayerInfo caller, long gridId)
        {
            var offer = Fleet.FindOffer(_state.Offers, gridId);
            if (offer == null) return "Nothing listed with id " + gridId.ToString(Inv) + ".";
            if (offer.Owner != caller.IdentityId) return "That listing is not yours.";

            _state.Offers.Remove(offer);
            SaveState();
            return offer.Label + " taken off the board. Any live hire runs to term.";
        }

        // ---- the command ship -----------------------------------------

        /// <summary>
        /// This player's flagship: the grid carrying their fleet console.
        ///
        /// Derived rather than declared, deliberately. A player who builds a
        /// console on a ship has already said which ship is the bridge, and
        /// a second thing to register would be a second thing to forget.
        /// </summary>
        private FlagshipState FlagshipFor(long identityId)
        {
            var f = new FlagshipState();
            if (identityId == 0L) return f;

            double now = GameBridge.ElapsedSeconds;
            if (_consoles == null || now - _consolesFoundAt >= ConsoleRescanSeconds)
            {
                _consoles = GameBridge.FindFleetConsoles();
                _consolesFoundAt = now;
            }
            if (_consoles == null) return f;

            double best = -1.0;
            for (int i = 0; i < _consoles.Count; i++)
            {
                long blockId = _consoles[i];
                if (GameBridge.BlockOwner(blockId) != identityId) continue;

                Vector3D at; string name;
                if (!GameBridge.TryGetGridInfo(blockId, out at, out name)) continue;

                double antenna; bool laser; long laserTarget;
                GameBridge.ReadFlagship(blockId, out antenna, out laser, out laserTarget);

                // The best bridge they own, so somebody with a shuttle and a
                // carrier commands from the carrier without being asked.
                double worth = laser ? double.MaxValue : antenna;
                if (worth <= best) continue;

                best = worth;
                f.GridEntityId = blockId;
                f.Label = string.IsNullOrEmpty(name) ? "flagship" : name;
                f.Position = at;
                f.AntennaMetres = antenna;
                f.LaserUp = laser;
                f.LaserTarget = laserTarget;
                f.Present = true;
            }
            return f;
        }

        /// <summary>Whether an order can get to this ship, and why not.</summary>
        private CommandLink LinkTo(PlayerInfo caller, FleetContract c)
        {
            var cfg = _config.Fleet != null ? _config.Fleet.Command : null;
            if (cfg == null) cfg = new CommandSettings();

            Vector3D shipAt; string name;
            if (!GameBridge.TryGetGridInfo(c.GridEntityId, out shipAt, out name))
            {
                var lost = new CommandLink();
                lost.Why = "cannot be found";
                return lost;
            }

            Vector3D playerAt;
            bool known = GameBridge.TryGetPlayerPosition(caller.IdentityId, out playerAt);
            return Command.Reach(cfg, FlagshipFor(caller.IdentityId),
                                 playerAt, known, shipAt, c.GridEntityId);
        }

        /// <summary>Name a squadron, or add to one.</summary>
        public string EnlistSquadron(PlayerInfo caller, string name, string[] ships)
        {
            var cfg = _config.Fleet != null ? _config.Fleet.Command : new CommandSettings();
            if (string.IsNullOrEmpty(name)) return "Name the squadron.";
            if (ships == null || ships.Length == 0)
            {
                var squad = Command.FindSquadron(_state.Squadrons, caller.IdentityId, name);
                if (squad == null) return "No squadron called '" + name + "'.";
                return DescribeSquadron(squad);
            }

            int added = 0;
            var refused = new StringBuilder();
            for (int i = 0; i < ships.Length; i++)
            {
                long id;
                if (!long.TryParse(ships[i], out id)) continue;

                var c = Fleet.FindByGrid(_state.Contracts, id);
                if (c == null || !Fleet.MayOrder(c, caller.IdentityId))
                {
                    refused.Append(" ").Append(ships[i]).Append(" (not yours)");
                    continue;
                }

                string error;
                if (Command.Enlist(cfg, _state.Squadrons, caller.IdentityId, name, id, out error))
                    added++;
                else
                    refused.Append(" ").Append(ships[i]).Append(" (").Append(error).Append(")");
            }

            SaveState();
            var squadNow = Command.FindSquadron(_state.Squadrons, caller.IdentityId, name);
            string head = added + " added to " + name + ".";
            if (refused.Length > 0) head += " Refused:" + refused;
            return squadNow == null ? head : head + "\n" + DescribeSquadron(squadNow);
        }

        public string DisbandSquadron(PlayerInfo caller, string name)
        {
            var squad = Command.FindSquadron(_state.Squadrons, caller.IdentityId, name);
            if (squad == null) return "No squadron called '" + name + "'.";
            _state.Squadrons.Remove(squad);
            SaveState();
            return squad.Name + " disbanded. The ships keep their orders.";
        }

        private string DescribeSquadron(Squadron squad)
        {
            var sb = new StringBuilder();
            sb.Append(squad.Name).Append(": ").Append(squad.Members.Count).Append(" ship(s)");
            for (int i = 0; i < squad.Members.Count; i++)
            {
                var c = Fleet.FindByGrid(_state.Contracts, squad.Members[i]);
                sb.Append("\n  ").Append(c != null ? FleetLabel(c)
                                                   : "#" + squad.Members[i].ToString(Inv));
            }
            return sb.ToString();
        }

        /// <summary>Put the caller on the bridge: the detached command view.</summary>
        public string EnterBridge(PlayerInfo caller)
        {
            var flag = FlagshipFor(caller.IdentityId);
            Vector3D at;
            if (flag.Present) at = flag.Position;
            else if (!GameBridge.TryGetPlayerPosition(caller.IdentityId, out at))
                return "Cannot find you.";

            // Up and back, so the first thing the view shows is the fleet
            // rather than the inside of the hull it started in.
            Vector3D up = GameBridge.LocalUp(at);
            if (!GameBridge.EnterCommandView(at + up * 250.0))
                return "The command view is not available in this world.";

            return flag.Present
                ? "On the bridge of " + flag.Label + ". /hope bridge off to come back."
                : "Command view. You have no flagship, so your reach is voice range.";
        }

        public string LeaveBridge(PlayerInfo caller)
        {
            return GameBridge.LeaveCommandView() ? "Back in your body." : "Could not switch back.";
        }

        /// <summary>Draw every tactical plot in the world.</summary>
        private void PublishTacticalPlots()
        {
            double now = GameBridge.ElapsedSeconds;
            if (_plots == null || now - _plotsFoundAt >= ConsoleRescanSeconds)
            {
                _plots = GameBridge.FindTacticalPlots();
                _plotsFoundAt = now;
            }
            if (_plots == null || _plots.Count == 0) return;

            var cfg = _config.Fleet != null ? _config.Fleet.Command : new CommandSettings();

            for (int i = 0; i < _plots.Count; i++)
            {
                long blockId = _plots[i];
                long owner = GameBridge.BlockOwner(blockId);
                if (owner == 0L) continue;

                Vector2 size;
                if (!GameBridge.TacticalSurface(blockId, out size)) continue;

                Vector3D centre; string blockName;
                if (!GameBridge.TryGetGridInfo(blockId, out centre, out blockName)) continue;

                var flag = FlagshipFor(owner);
                Vector3D up = GameBridge.LocalUp(centre);

                // North is the flagship's own forward where there is one, so
                // the plot turns with the ship rather than with the planet.
                Vector3D forward = Vector3D.Forward;
                Vector3D playerAt;
                bool playerKnown = GameBridge.TryGetPlayerPosition(owner, out playerAt);

                var mine = Fleet.HeldBy(_state.Contracts, owner);
                var marks = new List<PlotMark>();

                // Furthest thing first, so the plot is scaled to contain it.
                double furthest = cfg.DirectMetres;
                var positions = new List<Vector3D>();
                var labels = new List<string>();
                var reach = new List<bool>();
                var dests = new List<Vector3D>();

                for (int s = 0; s < mine.Count; s++)
                {
                    var c = mine[s];
                    Vector3D shipAt; string shipName;
                    if (!GameBridge.TryGetGridInfo(c.GridEntityId, out shipAt, out shipName))
                        continue;

                    var link = Command.Reach(cfg, flag, playerAt, playerKnown,
                                             shipAt, c.GridEntityId);
                    positions.Add(shipAt);
                    labels.Add(FleetLabel(c));
                    reach.Add(link.Reaches);
                    dests.Add(c.Order == FleetOrder.Move || c.Order == FleetOrder.Patrol
                              ? c.Destination : Vector3D.Zero);

                    double d = Vector3D.Distance(centre, shipAt);
                    if (d > furthest) furthest = d;
                }

                double scale = Command.ScaleFor(furthest, size);

                for (int s = 0; s < positions.Count; s++)
                {
                    Vector2 at; bool edge;
                    if (!Command.Project(centre, up, forward, positions[s], scale, size,
                                         out at, out edge)) continue;

                    marks.Add(new PlotMark
                    {
                        Kind = reach[s] ? PlotKind.Ship : PlotKind.Unreachable,
                        At = at,
                        Label = labels[s],
                        Range = Vector3D.Distance(centre, positions[s]),
                        Edge = edge
                    });

                    if (dests[s] != Vector3D.Zero)
                    {
                        Vector2 dAt; bool dEdge;
                        if (Command.Project(centre, up, forward, dests[s], scale, size,
                                            out dAt, out dEdge))
                            marks.Add(new PlotMark
                            {
                                Kind = PlotKind.Destination, At = dAt, From = at, Edge = dEdge
                            });
                    }
                }

                if (playerKnown)
                {
                    Vector2 at; bool edge;
                    if (Command.Project(centre, up, forward, playerAt, scale, size,
                                        out at, out edge))
                        marks.Add(new PlotMark { Kind = PlotKind.Player, At = at, Edge = edge });
                }

                marks.Add(new PlotMark { Kind = PlotKind.Flagship, At = size * 0.5f });

                double envelope = flag.Present && flag.AntennaMetres > 0.0
                    ? Math.Min(flag.AntennaMetres, cfg.MaxFlagshipMetres)
                    : cfg.DirectMetres;

                string title = mine.Count.ToString(Inv) + " CONTACT" +
                               (mine.Count == 1 ? "" : "S") + "   " +
                               (flag.Present
                                    ? (flag.LaserUp ? "LASER" : Command.Metres(envelope))
                                    : "NO FLAGSHIP");
                string footer = "ring " + Command.Metres(scale * 64.0) +
                                "   scale " + Command.Metres(scale) + "/px";

                GameBridge.DrawTactical(blockId, marks, Command.Rings(scale, size, envelope),
                                        scale, title, footer);
            }
        }

        private List<long> _plots;
        private double _plotsFoundAt = double.NegativeInfinity;

        /// <summary>The whole console, as text, for chat and for the LCD.</summary>
        public FleetPanelData FleetView(long identityId, string displayName, Vector3D from,
                                        bool haveFrom)
        {
            var d = new FleetPanelData();
            d.Viewer = displayName ?? "";
            d.ViewerIdentity = identityId;
            d.Ticker = _config.Currency != null ? _config.Currency.Ticker : "HC";
            d.Balance = Ledger.BalanceOf(_state.Ledger, identityId);

            double now = GameBridge.ElapsedSeconds;
            var mine = Fleet.HeldBy(_state.Contracts, identityId);
            for (int i = 0; i < mine.Count; i++)
            {
                var c = mine[i];
                Vector3D where; string name;
                bool located = GameBridge.TryGetGridInfo(c.GridEntityId, out where, out name);

                var sense = new FleetSense();
                sense.Position = where;
                sense.Now = now;
                sense.BaseSpeed = FleetBaseSpeed(c);
                Vector3D hirerAt;
                sense.HirerKnown = GameBridge.TryGetPlayerPosition(c.Hirer, out hirerAt);
                sense.HirerPosition = hirerAt;

                d.Fleet.Add(new FleetPanelRow
                {
                    GridEntityId = c.GridEntityId,
                    Label = FleetLabel(c),
                    Source = c.Source,
                    Order = c.Order,
                    Stance = c.Stance,
                    Doing = Fleet.Steer(_config.Fleet, c, sense).Doing,
                    SecondsLeft = Fleet.SecondsLeft(c, now),
                    Distance = haveFrom && located ? Vector3D.Distance(from, where) : -1.0
                });
            }

            for (int i = 0; i < _state.Offers.Count; i++)
            {
                var o = _state.Offers[i];
                if (o == null || o.Owner == identityId) continue;
                if (Fleet.FindByGrid(_state.Contracts, o.GridEntityId) != null) continue;

                Vector3D where; string name;
                bool located = GameBridge.TryGetGridInfo(o.GridEntityId, out where, out name);
                d.Market.Add(new FleetOfferRow
                {
                    GridEntityId = o.GridEntityId,
                    Label = o.Label,
                    OwnerName = o.OwnerName,
                    RatePerMinute = o.RatePerMinute,
                    Distance = haveFrom && located ? Vector3D.Distance(from, where) : -1.0
                });
            }

            d.Waypoints = GameBridge.ListPlayerGps(identityId);
            return d;
        }

        public string DescribeFleet(PlayerInfo caller)
        {
            Vector3D at;
            bool located = GameBridge.TryGetPlayerPosition(caller.IdentityId, out at);
            var d = FleetView(caller.IdentityId, caller.DisplayName, at, located);
            return FleetPanel.Render(d, FleetPanel.DefaultWidth);
        }

        /// <summary>Reputation at or below which a faction is taken to be
        /// hostile. Space Engineers runs -1500 to +1500 and treats -500 as
        /// the enemy line.</summary>
        private const int HostileReputation = -500;

        private static readonly System.Globalization.CultureInfo Inv =
            System.Globalization.CultureInfo.InvariantCulture;

        public string SendCurrency(PlayerInfo caller, string toName, double coins)
        {
            var cfg = _config.Currency;
            var led = _state.Ledger;
            double now = GameBridge.ElapsedSeconds;

            if (coins <= 0.0) return "Send how much?";

            long target = 0L;
            string targetName = null;
            var players = GameBridge.GetPlayers(false);
            for (int i = 0; i < players.Count; i++)
            {
                if (players[i].DisplayName == null) continue;
                if (players[i].DisplayName.IndexOf(toName, StringComparison.OrdinalIgnoreCase) < 0) continue;
                target = players[i].IdentityId;
                targetName = players[i].DisplayName;
                break;
            }

            // Not online? Try the wallet list - somebody who has played here
            // can still be paid.
            if (target == 0L)
            {
                for (int i = 0; i < led.Wallets.Count; i++)
                {
                    var w = led.Wallets[i];
                    if (w == null || string.IsNullOrEmpty(w.Name)) continue;
                    if (w.Name.IndexOf(toName, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    target = w.IdentityId;
                    targetName = w.Name;
                    break;
                }
            }

            if (target == 0L) return "No player or wallet matching '" + toName + "'.";

            Ledger.WalletFor(led, cfg, caller.IdentityId, caller.DisplayName, now);

            string error;
            long moved = Ledger.Transfer(led, cfg, caller.IdentityId, target,
                                         Ledger.CoinsToSparks(coins), now,
                                         "to " + targetName, out error);
            if (moved <= 0L) return "Transfer failed: " + error;

            SaveState();
            return "Sent " + Ledger.Format(moved, cfg.Ticker) + " to " + targetName +
                   ". Balance " + Ledger.Format(Ledger.BalanceOf(led, caller.IdentityId), cfg.Ticker) + ".";
        }

        public string DescribeMarket(PlayerInfo caller)
        {
            var cfg = _config.Currency;
            if (_state.Stations.Count == 0)
                return "No stations trading yet. /hope spawn TradeOutpost";

            Vector3D at;
            bool located = GameBridge.TryGetPlayerPosition(caller.IdentityId, out at);

            var sb = new StringBuilder();
            sb.AppendLine(_state.Stations.Count + " station(s). Trade range " +
                          cfg.TradeRangeMetres.ToString("F0") + "m.");

            for (int i = 0; i < _state.Stations.Count; i++)
            {
                var r = _state.Stations[i];
                if (r == null) continue;

                double dist = located ? Vector3D.Distance(r.Position, at) : -1.0;
                sb.AppendLine(string.Format("  {0} [{1}]{2}",
                    r.IsForeign ? "(adopted)" : r.RuleName, r.ProfileName,
                    dist < 0.0 ? "" : "  " + dist.ToString("N0") + "m" +
                        (dist <= cfg.TradeRangeMetres ? "  IN RANGE" : "")));

                int shown = 0;
                for (int j = 0; j < r.Lines.Count && shown < 6; j++)
                {
                    var l = r.Lines[j];
                    if (l == null) continue;
                    // Say WHERE it is cheap, in words. A price on its own
                    // is only a bargain next to a price somewhere else, and
                    // nobody is holding two screens side by side. This mod
                    // has shipped a mechanic nobody could see before.
                    string how = Regional.Describe(l.PriceMultiplier);

                    sb.AppendLine(string.Format("     {0} {1,-26} {2,6}  {3}{4}",
                        l.Side == StoreSide.Offer ? "SELL" : "BUY ", l.Item, l.Amount,
                        Ledger.Format(Ledger.PriceToSparks(l.PricePerUnit), cfg.Ticker),
                        how.Length == 0 ? "" : "  - " + how));
                    shown++;
                }
                if (r.Lines.Count > shown)
                    sb.AppendLine("     ... and " + (r.Lines.Count - shown) +
                                  " more. /hope shelf " + r.RuleName + " for the rest.");
            }

            // ---- player houses on the network ----
            //
            // A franchise is the one thing a private shop cannot arrange
            // for itself: being findable by somebody who does not already
            // know it is there. Listing them here is what the fee buys, and
            // without this the fee bought a stored string.
            int houses = 0;
            for (int i = 0; i < _state.Ledger.Shops.Count; i++)
            {
                var sh = _state.Ledger.Shops[i];
                if (sh == null || string.IsNullOrEmpty(sh.Faction)) continue;

                Vector3D spos; string sname;
                if (!GameBridge.TryGetGridInfo(sh.GridEntityId, out spos, out sname)) continue;

                if (houses == 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("Franchised houses:");
                }
                houses++;

                double d = located ? Vector3D.Distance(spos, at) : -1.0;
                sb.AppendLine(string.Format("  {0} [{1}]{2}{3}",
                    sh.Name, sh.Faction,
                    sh.Open ? "" : "  CLOSED",
                    d < 0.0 ? "" : "  " + d.ToString("N0") + "m" +
                        (d <= cfg.TradeRangeMetres ? "  IN RANGE" : "")));

                int listed = 0;
                for (int j = 0; j < sh.Listings.Count && listed < 4; j++)
                {
                    var l = sh.Listings[j];
                    if (l == null) continue;

                    // A selling listing's stock is whatever is in the
                    // crates, which only the grid can answer; a buying one
                    // carries how many more it still wants.
                    sb.AppendLine(string.Format("     {0} {1,-26} {2,6}  {3}",
                        l.Selling ? "SELL" : "BUY ", l.Item,
                        l.Selling ? "" : l.Wanted.ToString(),
                        Ledger.Format(Ledger.PriceToSparks(l.Price), cfg.Ticker)));
                    listed++;
                }
            }

            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// One station's whole board. Needed once profiles carried the full
        /// catalogue: /hope market showing six of a hundred and thirty lines
        /// is a table of contents, not a price list.
        /// </summary>
        public string DescribeShelfOf(PlayerInfo caller, string ruleName, string filter)
        {
            var cfg = _config.Currency;
            StationRecord found = null;

            for (int i = 0; i < _state.Stations.Count; i++)
            {
                var r = _state.Stations[i];
                if (r == null) continue;
                if (!string.Equals(r.RuleName, ruleName, StringComparison.OrdinalIgnoreCase)) continue;
                found = r;
                break;
            }

            if (found == null)
            {
                // Fall back to whatever they are standing at, which is what
                // somebody typing this at a counter almost always means.
                List<long> grids;
                found = StationInRangeOf(caller.IdentityId, out grids);
            }
            if (found == null) return "No station called '" + ruleName + "', and none in range.";

            var sb = new StringBuilder();
            sb.AppendLine(found.RuleName + " [" + found.ProfileName + "]" +
                          (string.IsNullOrEmpty(found.Faction) ? "" : "  " + found.Faction));

            int rep = GameBridge.GetReputation(caller.IdentityId, found.Faction);
            var rank = Crime.RankFor(_config.Crime, rep);
            if (rank != null)
                sb.AppendLine("You are " + rank.Name + " here (" + rep + "). Buy x" +
                              StationPriceFactor(caller.IdentityId, found, true).ToString("F2") +
                              ", sell x" +
                              StationPriceFactor(caller.IdentityId, found, false).ToString("F2") +
                              (IsAtWar(found.Faction) ? "  AT WAR" : ""));

            // ---- the shelf, in sections ----
            //
            // A hundred and thirty lines in one run is a wall of text. Cut
            // into ORES / INGOTS / COMPONENTS / AMMUNITION / TOOLS, each with
            // a hairline under it and the prices against the right edge, the
            // same list is something a player can find a thing in. The
            // sections come from the item ids themselves - see
            // Panels.CategoryOf - so nothing here has to be kept in step with
            // the catalogue.
            var wanted = new List<StoreLineState>();
            for (int j = 0; j < found.Lines.Count; j++)
            {
                var l = found.Lines[j];
                if (l == null || l.Amount <= 0) continue;
                if (!string.IsNullOrEmpty(filter) &&
                    l.Item.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                wanted.Add(l);
            }

            wanted.Sort(delegate(StoreLineState a, StoreLineState b)
            {
                string ca = Panels.CategoryOf(a.Item), cb = Panels.CategoryOf(b.Item);
                int oa = Panels.CategoryOrder(ca), ob = Panels.CategoryOrder(cb);
                if (oa != ob) return oa.CompareTo(ob);

                int byName = string.Compare(ca, cb, StringComparison.OrdinalIgnoreCase);
                if (byName != 0) return byName;

                return string.Compare(a.Item, b.Item, StringComparison.OrdinalIgnoreCase);
            });

            int shown = 0;
            string section = null;
            int width = Panels.DefaultWidth - 2;

            for (int j = 0; j < wanted.Count; j++)
            {
                var l = wanted[j];

                if (shown >= 40)
                {
                    sb.AppendLine("  ... more. Narrow it: /hope shelf " + found.RuleName + " Ore");
                    break;
                }

                string cat = Panels.CategoryOf(l.Item);
                if (!string.Equals(cat, section, StringComparison.Ordinal))
                {
                    section = cat;
                    sb.AppendLine();
                    sb.AppendLine("  " + Panels.CategoryHeading(cat));
                    sb.AppendLine("  " + Panels.Rule(width));
                }

                // The subtype alone inside a section - repeating "Component/"
                // on thirty-three consecutive rows under a heading that
                // already says COMPONENTS is thirty-three wasted columns.
                int slash = l.Item.IndexOf('/');
                string name = slash >= 0 && slash + 1 < l.Item.Length
                            ? l.Item.Substring(slash + 1) : l.Item;

                sb.AppendLine("  " + Panels.Row(
                    (l.Side == StoreSide.Offer ? "SELL " : "BUY  ") + name,
                    string.Format("{0,6}  {1}", l.Amount,
                        Ledger.Format(Ledger.PriceToSparks(l.PricePerUnit), cfg.Ticker)),
                    width));
                shown++;
            }

            if (shown == 0) sb.AppendLine("  nothing in stock matching that.");
            return sb.ToString().TrimEnd();
        }

        // ---- the tick ------------------------------------------------

        // ---- waiting for the world to finish being made ----------------

        /// <summary>Planet count at the previous settle check, -1 before the first.</summary>
        private int _lastPlanetCount = -1;

        /// <summary>How many consecutive checks have agreed.</summary>
        private int _stableSurveys;

        /// <summary>True once the world has stopped growing planets.</summary>
        private bool _worldSettled;

        /// <summary>
        /// Whether it is safe to start placing things.
        ///
        /// Two conditions, and both matter for a different reason.
        ///
        /// The DELAY is a floor the author sets. It is deterministic: if you
        /// know your generator takes ninety seconds, say so and the question
        /// is closed.
        ///
        /// The SETTLE check is the part that does not need to be told. It
        /// watches the planet count and waits for it to stop changing, which
        /// catches a generator that is slower than expected - and, on a
        /// world that was already finished before this mod loaded, agrees
        /// immediately and costs nothing.
        ///
        /// This matters more than it looks. Stations are sited against the
        /// planet survey and then stay where they were put, so a survey
        /// taken while a generator is still working does not produce a
        /// slightly wrong world. It produces a permanently wrong one.
        /// </summary>
        private bool WorldReady(double now)
        {
            if (_worldSettled) return true;

            if (now < _config.StartupDelaySeconds) return false;

            int count = GameBridge.GetPlanets().Count;

            // A single survey agrees with itself, so the first observation
            // counts as one. Starting the tally at zero meant SettleSurveys=1
            // still demanded two readings, which is not what it says.
            if (count == _lastPlanetCount) _stableSurveys++;
            else { _stableSurveys = 1; _lastPlanetCount = count; }

            if (_stableSurveys < _config.SettleSurveys) return false;

            _worldSettled = true;
            GameBridge.Log(LogLevel.Info, string.Format(
                "World settled after {0:F0}s: {1} planet(s), stable across {2} survey(s). " +
                "Spawning begins.", now, count, _config.SettleSurveys));
            return true;
        }

        /// <summary>Where the startup hold has got to, for /hope status.</summary>
        public string DescribeReadiness()
        {
            if (_worldSettled) return "";

            double now = GameBridge.ElapsedSeconds;
            if (now < _config.StartupDelaySeconds)
                return string.Format("HOLDING: {0:F0}s of {1:F0}s startup delay. Nothing spawns yet.",
                    now, _config.StartupDelaySeconds);

            return string.Format("HOLDING: waiting for the planet count to settle " +
                "({0} seen, stable {1} of {2}).",
                _lastPlanetCount, _stableSurveys, _config.SettleSurveys);
        }

        private void RunTick()
        {
            double now = GameBridge.ElapsedSeconds;

            // Nothing is placed until the world has stopped being made.
            if (!WorldReady(now)) return;

            // Re-staff anything that has lost its people.
            //
            // This runs on the ordinary tick rather than only at spawn
            // because bots do NOT survive a reload - they are runtime
            // entities - so without it every station in a reloaded world
            // would stand empty for the rest of the save. It is also what
            // replaces staff a player has shot.
            try { ApplyMesBlacklistOnce(now); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "Applying the MES blacklist threw: " + e.Message);
            }

            try { ShareStationsWithMes(now); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "Sharing stations with MES threw: " + e.Message);
            }

            try { ShieldEncountersFromMes(now); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "Asking MES to spare our grids threw: " + e.Message);
            }

            try { SelfTestOnce(now); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "The load self-test threw: " + e.Message);
            }

            try { StanceTick(now); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "Re-applying fleet stance threw: " + e.Message);
            }

            try { GreetPlayers(); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "GreetPlayers threw: " + e.Message);
            }

            try { SweepTurretPolicyOnce(); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "The turret sweep threw: " + e.Message);
            }

            try { RestaffEncounters(); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "Restaffing threw: " + e.Message);
            }

            var input = new TickInput
            {
                NowSeconds = now,
                Players = GameBridge.GetPlayers(false),
                VanishedEncounterIds = FindVanished()
            };

            // Standing, but only if some rule actually gates on it.
            //
            // Reading every player's reputation with every faction on every
            // tick, in order to compare it against a range that spans the
            // whole scale, is work done to reach a foregone conclusion. Most
            // worlds have no gated rule at all and pay nothing for this.
            input.Standing = CollectStanding(input.Players);

            var result = Scheduler.Tick(_config, _state, input, _rng);

            if (_config.VerboseLogging)
            {
                for (int i = 0; i < result.Notes.Count; i++)
                    GameBridge.Log(LogLevel.Debug, result.Notes[i]);
            }

            for (int i = 0; i < result.Despawns.Count; i++)
                ExecuteDespawn(result.Despawns[i]);

            for (int i = 0; i < result.Spawns.Count; i++)
                ExecuteSpawn(result.Spawns[i], now);

            _state.RandomState = _rng.State;

            // Client-hosted sessions get force-closed constantly; do not rely
            // on SaveData() alone to persist state.
            if (now - _lastSaveSeconds > 120.0)
            {
                SaveState();
                _lastSaveSeconds = now;
            }
        }

        /// <summary>Encounter ids whose grids have all stopped existing.</summary>
        private List<long> FindVanished()
        {
            var gone = new List<long>();
            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || enc.GridEntityIds == null) continue;

                bool anyAlive = false;
                for (int g = 0; g < enc.GridEntityIds.Count; g++)
                {
                    if (GameBridge.GridExists(enc.GridEntityIds[g])) { anyAlive = true; break; }
                }
                if (!anyAlive) gone.Add(enc.Id);
            }
            return gone;
        }

        // ---- executing orders ----------------------------------------

        // ---- where anybody actually lives -----------------------------

        /// <summary>Planet entity id -> when it was first seen occupied.</summary>
        private readonly Dictionary<long, double> _settling = new Dictionary<long, double>();

        /// <summary>Planets that have been lived on long enough to build near.</summary>
        private readonly List<long> _settled = new List<long>();

        private int _occupancyFrameCounter;

        /// <summary>
        /// Occupancy changes slowly and costs an entity scan, so it is
        /// surveyed every two minutes rather than every tick.
        /// </summary>
        private const int OccupancyPollFrames = 120 * TicksPerSecond;

        /// <summary>
        /// Work out which planets people live on, and lean the world toward
        /// what they are actually doing.
        ///
        /// Two rules come out of this:
        ///
        ///   A station is only built on a planet somebody has SETTLED - a
        ///   grid of theirs, standing there, for a few minutes. Flying past
        ///   is not moving in, and founding a trade post for a player who
        ///   was passing leaves a permanent building nobody asked for.
        ///
        ///   A world where nobody has landed is an ASTEROID world, and it
        ///   should be built as one. Holding half the content in reserve
        ///   for a planet nobody has visited makes space emptier for the
        ///   people who chose space.
        /// </summary>
        private void RefreshSiteGates()
        {
            double now = GameBridge.ElapsedSeconds;

            var occupied = GameBridge.GetOccupiedPlanets(_config.PlanetOccupancyMinBlocks);

            // Forget planets nobody is on any more, so abandoning a world
            // eventually stops it growing new stations.
            var stale = new List<long>();
            foreach (var pair in _settling)
                if (!occupied.Contains(pair.Key)) stale.Add(pair.Key);
            for (int i = 0; i < stale.Count; i++) _settling.Remove(stale[i]);

            for (int i = 0; i < occupied.Count; i++)
                if (!_settling.ContainsKey(occupied[i])) _settling[occupied[i]] = now;

            int wasSettled = _settled.Count;
            _settled.Clear();

            foreach (var pair in _settling)
                if (now - pair.Value >= _config.PlanetOccupancyDelaySeconds) _settled.Add(pair.Key);

            bool anySettled = _settled.Count > 0;

            for (int i = 0; i < _config.Rules.Count; i++)
            {
                var r = _config.Rules[i];
                if (r == null) continue;

                bool planetary = r.Environment == Environment.Planet;

                // Only STATIONS are gated. Wrecks and patrols on a planet
                // are things a passing player should still run into; it is
                // permanent infrastructure that needs a reason to exist.
                r.SiteAvailable = !(planetary && r.IsStation) || anySettled;

                // And lean toward space while nobody has landed.
                r.WeightBias = (!anySettled && r.Environment == Environment.Space)
                    ? _config.SpaceFocusBias : 1f;
            }

            if (_settled.Count != wasSettled)
            {
                if (anySettled)
                {
                    var names = new StringBuilder();
                    for (int i = 0; i < _settled.Count; i++)
                    {
                        PlanetInfo info;
                        if (!GameBridge.TryGetPlanetById(_settled[i], out info)) continue;
                        if (names.Length > 0) names.Append(", ");
                        names.Append(info.Name);
                    }
                    GameBridge.Log(LogLevel.Info, "Settled planet(s): " + names +
                        ". Planetary stations are open for business.");
                }
                else
                {
                    GameBridge.Log(LogLevel.Info,
                        "No settled planets. Holding planetary stations and leaning toward space " +
                        "at " + _config.SpaceFocusBias.ToString("F1") + "x.");
                }
            }
        }

        // ==============================================================
        //  Law
        //
        //  Shooting a freighter is not a crime here. Ships get shot at.
        //  TAKING is the crime - grinding a hull you do not own, or
        //  emptying its holds - and it is committed against somebody who
        //  will remember it. Selling what you took is a second crime, and
        //  it stacks with the first.
        // ==============================================================

        /// <summary>Grid entity id -> last manifest we saw aboard it.</summary>
        private readonly Dictionary<long, Dictionary<string, int>> _manifests =
            new Dictionary<long, Dictionary<string, int>>();

        /// <summary>Grids worth watching: this mod's own, owned by somebody.</summary>
        private readonly List<long> _watched = new List<long>();

        private int _crimeFrameCounter;

        /// <summary>
        /// Holds are compared every few seconds. Often enough that a player
        /// emptying one is caught in the act; rarely enough that the walk
        /// over every watched grid's blocks is not a per-tick cost.
        /// </summary>
        private const int CrimePollFrames = 5 * TicksPerSecond;

        /// <summary>Metres from an emptied hold within which a player is presumed responsible.</summary>
        private const double TheftAttributionRange = 150.0;

        // ==============================================================
        //  Airborne cruise
        //
        //  Planetary traffic is flown by this mod and by nothing else. No
        //  vanilla cargo prefab carries a remote control, so there is no
        //  autopilot to hand a waypoint to; what there is instead is
        //  gravity, which will pull anything unattended out of the sky in
        //  about fifteen seconds.
        //
        //  So the deal is simple and worth stating plainly: an airborne
        //  encounter stays up only for as long as this keeps re-applying its
        //  velocity. Stop, and it comes down. That is not a leak to be
        //  papered over - it is the correct behaviour. A grid the mod has
        //  forgotten SHOULD fall, because the alternative is aircraft
        //  hanging in the sky of a save nothing is managing any more.
        // ==============================================================

        private int _cruiseFrameCounter;

        /// <summary>
        /// Fly one encounter for one update. Returns how many of its grids
        /// are still flyable, and stands the encounter down when none are.
        /// </summary>
        // ==============================================================
        //  Thinking
        //
        //  The step between "what is happening" and "what the keepers do
        //  about it". Shared by flyers, rovers and people, because a
        //  freighter running from a gunship and a shopkeeper backing away
        //  from an armed stranger are the same decision at different
        //  scales - see Behaviour.cs, which holds the reasoning.
        //
        //  This half is the impure half: it senses, it looks up heat and
        //  standing, it writes the result onto the grid. The decision
        //  itself happens in a pure file that a harness runs a hundred and
        //  thirty times on every build.
        // ==============================================================

        /// <summary>
        /// Reconsider what an encounter is doing. Returns the state it
        /// settled on, and adjusts the encounter's heading and speed.
        /// </summary>
        private BehaviourState Think(ActiveEncounter enc, EncounterRule rule)
        {
            if (enc == null || rule == null || enc.GridEntityIds == null ||
                enc.GridEntityIds.Count == 0)
                return HopelessEncounters.Bridge.BehaviourState.Idle;

            var profile = Behaviour.For(RoleOf(rule));
            double now = GameBridge.ElapsedSeconds;

            var sense = new BehaviourSense
            {
                StateAge = enc.BehaviourSince > 0.0 ? Math.Max(0.0, now - enc.BehaviourSince) : 0.0,
                Roll = _rng.NextDouble()
            };

            int blocksNow;
            if (!GameBridge.SenseAround(enc.GridEntityIds[0], rule.Faction,
                                        profile.AlertRange, enc.BlocksAtSpawn,
                                        enc.BlocksLastSeen, sense, out blocksNow))
                return Behaviour.Parse(enc.BehaviourState);

            enc.BlocksLastSeen = blocksNow;
            if (enc.BlocksAtSpawn <= 0) enc.BlocksAtSpawn = blocksNow;

            // Heat is looked up here rather than inside the sensing call
            // because it lives in the crime model, which is pure and knows
            // nothing about grids.
            if (sense.PlayerIdentity != 0L && _config.Crime.Enabled)
            {
                sense.PlayerHeat = Crime.Heat(_state.Crime, _config.Crime,
                                              sense.PlayerIdentity, now);
            }

            // Home is the nearest station of this encounter's own faction,
            // which is what makes "run home" mean anything.
            GridInfo self;
            if (GameBridge.TryGetGrid(enc.GridEntityIds[0], out self))
            {
                Vector3D home;
                if (TryFindHome(rule.Faction, self.Position, out home))
                {
                    Vector3D delta = home - self.Position;
                    sense.HomeRange = delta.Length();
                    sense.HasHome = sense.HomeRange > 0.01;
                    if (sense.HasHome) sense.ToHome = delta / sense.HomeRange;
                }
            }

            var was = Behaviour.Parse(enc.BehaviourState);
            var decision = Behaviour.Decide(profile, was, sense);

            if (decision.State != was)
            {
                enc.BehaviourState = Behaviour.Tag(decision.State);
                enc.BehaviourSince = now;

                if (_config.VerboseLogging)
                    GameBridge.Log(LogLevel.Debug, string.Format(
                        "#{0} '{1}' {2} -> {3}: {4}",
                        enc.Id, enc.RuleName, was, decision.State, decision.Reason));

                // Write it onto the grid as well, so it survives a restart
                // and /hope whois can answer for a hull the list forgot.
                StampBehaviour(enc, decision);
            }

            // Speed is a FRACTION of what the rule rolled, so a fleeing
            // hauler is faster than a cruising one without either number
            // being invented here.
            if (enc.BaseSpeed <= 0.0) enc.BaseSpeed = enc.CruiseSpeed;
            if (enc.BaseSpeed > 0.0)
                enc.CruiseSpeed = enc.BaseSpeed * Math.Max(0.0, decision.SpeedFraction);

            if (decision.Steer)
            {
                // A zero heading means "pick a new one" - the machine asks
                // for a change without pretending to know the terrain.
                enc.CruiseHeading = decision.Heading.LengthSquared() > 0.0001
                    ? Vector3D.Normalize(decision.Heading)
                    : RandomUnitVector();
            }

            return decision.State;
        }

        /// <summary>
        /// Which behaviour profile a rule uses. Read off the rule's own
        /// Role when it has one, and otherwise derived from what the rule
        /// already says about itself - so 75 shipped rules did not each
        /// need a new field filled in by hand.
        /// </summary>
        private static string RoleOf(EncounterRule rule)
        {
            if (rule == null) return "civilian";
            if (!string.IsNullOrEmpty(rule.BehaviourRole)) return rule.BehaviourRole;

            string n = rule.Name ?? "";

            if (Has(n, "Warden") || Has(n, "Patrol")) return "warden";
            if (Has(n, "Enforcer") || Has(n, "Hunter") || Has(n, "Interceptor")) return "enforcer";
            if (Has(n, "Escort") || Has(n, "Wingman") || Has(n, "Guard")) return "escort";
            if (Has(n, "Raider") || Has(n, "Pirate") || Has(n, "Boss")) return "raider";
            if (Has(n, "Smuggler") || Has(n, "BlackMarket")) return "smuggler";
            if (Has(n, "Survey") || Has(n, "Prospect")) return "surveyor";
            if (Has(n, "Mining") || Has(n, "Ore") || Has(n, "Miner")) return "miner";
            if (Has(n, "Convoy")) return "convoy";
            if (Has(n, "Crawler")) return "crawler";
            if (Has(n, "Runner")) return "runner";
            if (Has(n, "Hauler") || Has(n, "Freight") || Has(n, "Transport") ||
                Has(n, "Cargo")) return "hauler";
            if (Has(n, "Trade") || Has(n, "Merchant")) return "trader";

            return rule.IsGroundVehicle ? "convoy" : "hauler";
        }

        private static bool Has(string haystack, string needle)
        {
            return haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>The nearest station of a faction, as somewhere to run to.</summary>
        private bool TryFindHome(string factionTag, Vector3D from, out Vector3D home)
        {
            home = Vector3D.Zero;
            if (_state == null || _state.Stations == null || string.IsNullOrEmpty(factionTag))
                return false;

            double best = double.MaxValue;
            bool found = false;

            for (int i = 0; i < _state.Stations.Count; i++)
            {
                var st = _state.Stations[i];
                if (st == null) continue;
                if (!string.Equals(st.Faction, factionTag, StringComparison.OrdinalIgnoreCase))
                    continue;

                long grid = st.IsForeign ? st.GridEntityId : FirstGridOf(st.EncounterId);
                if (grid == 0L) continue;

                GridInfo gi;
                if (!GameBridge.TryGetGrid(grid, out gi)) continue;

                double d = Vector3D.DistanceSquared(gi.Position, from);
                if (d >= best) continue;

                best = d;
                home = gi.Position;
                found = true;
            }
            return found;
        }

        private long FirstGridOf(long encounterId)
        {
            var grids = GridsOf(encounterId);
            return grids != null && grids.Count > 0 ? grids[0] : 0L;
        }

        /// <summary>Write the current behaviour into the grid's own orders.</summary>
        private void StampBehaviour(ActiveEncounter enc, BehaviourDecision decision)
        {
            try
            {
                if (enc.GridEntityIds == null || enc.GridEntityIds.Count == 0) return;

                var anchor = GameBridge.FindControlAnchor(enc.GridEntityIds[0]);
                if (!anchor.Found || anchor.BlockEntityId == 0L) return;

                string customData;
                if (!GameBridge.ReadAnchorData(anchor.BlockEntityId, out customData)) return;

                var orders = GridBrain.Read(customData);
                orders.State = Behaviour.Tag(decision.State);
                orders.StateSince = enc.BehaviourSince;

                GameBridge.WriteAnchorData(anchor.BlockEntityId,
                                           GridBrain.Write(customData, orders));
            }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "StampBehaviour failed: " + e.Message);
            }
        }

        private int FlyEncounter(ActiveEncounter enc)
        {
            if (enc == null || !enc.IsAirborne || enc.GridEntityIds == null) return 0;

            // Reconsider, THEN fly. The keeper's job is holding a heading
            // and an altitude; deciding what that heading should be is a
            // separate question and it is asked here, once, before the
            // grids are moved. A hauler that decided to run does so on this
            // update rather than the next one.
            var rule = _config.FindRule(enc.RuleName);

            // WHOSE AIRCRAFT IS THIS. With MES installed, a hull that came
            // from an imported rule - or one adopted on a previous load,
            // before the gate above stood adoption down - is MES's to fly.
            // Writing velocity to it puts two pilots on one grid, and the
            // visible result is an aircraft that fights itself.
            //
            // Asked every tick rather than latched at spawn, because MES
            // can be added to a world that already has this mod's
            // encounters in the air.
            if (rule != null && !MesLink.PrefabIsOursToFly(
                    _mesFrameworkPresent, rule.Imported, enc.PrefabName, rule.Prefabs))
            {
                // Not ours to fly any more. If its own pilots were switched
                // off while it was, switch them back on: something should
                // be flying it, and the alternative is that nothing is.
                ReleaseOnboardPilots(enc);
                return 0;
            }

            // ONE PILOT. The hull's own AI Flight (Move) blocks and
            // remote-control autopilots are held off while this mod flies
            // it - see Flight.IsAutopilotBlockType for the fight they were
            // having with the altitude hold.
            SilenceOnboardPilots(enc);

            if (rule != null && _config.BehaviourEnabled)
            {
                try { Think(enc, rule); }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Warn, "Think threw for #" + enc.Id + ": " + e.Message);
                }
            }

            // WHICH MODEL FLIES THIS ONE.
            //
            // Under Aerodynamic Physics the per-frame force loop owns the
            // grid and this tick must NOT write velocity - a single write
            // every two seconds would erase two seconds of accumulated
            // drag, lift and wind, which is the entire bug this support
            // exists to fix. So the slow tick only navigates, and the
            // check below is purely "is it still there".
            //
            // AeroFailures is how an encounter comes BACK. If the force
            // model cannot hold this particular hull - too heavy, too
            // draggy, a shape nobody anticipated - it is stood down to
            // the ordinary model rather than left sinking.
            if (_aeroActive && enc.AeroFailures < Aero.GiveUpAfter)
            {
                int alive = 0;
                for (int g = 0; g < enc.GridEntityIds.Count; g++)
                {
                    GridInfo probe;
                    if (GameBridge.TryGetGrid(enc.GridEntityIds[g], out probe)) alive++;
                }

                MeasureAeroFlight(enc);
                return alive;
            }

            int flying = 0;
            for (int g = 0; g < enc.GridEntityIds.Count; g++)
            {
                if (GameBridge.HoldCruise(enc.GridEntityIds[g], enc.CruiseHeading,
                                          enc.CruiseSpeed, enc.CruiseAltitude,
                                          _config.CruiseClimbRate))
                    flying++;
            }

            // Nothing left to fly. Could be destroyed, could be claimed by a
            // player converting it to a station, could have climbed out of
            // the gravity well. All three mean the same thing: this is not
            // the mod's aircraft any more, so stop trying to fly it every
            // couple of seconds for the rest of its lifetime.
            if (flying == 0)
            {
                enc.CruiseAltitude = 0.0;
                enc.CruiseSpeed = 0.0;

                if (_config.VerboseLogging)
                    GameBridge.Log(LogLevel.Debug, string.Format(
                        "Encounter #{0} '{1}' is no longer flyable - stood down from cruise.",
                        enc.Id, enc.RuleName));
            }

            return flying;
        }

        /// <summary>
        /// Hold a flown hull's own pilots off. Found on the first call and
        /// re-asserted on every one after, because a hull's own event
        /// controllers and timers can switch them back on. Logged once per
        /// encounter, the first time anything had to be switched off.
        /// </summary>
        private void SilenceOnboardPilots(ActiveEncounter enc)
        {
            if (enc == null || !_config.SilenceOnboardAutopilots) return;

            if (enc.AutopilotBlockIds == null)
            {
                enc.AutopilotBlockIds = new List<long>();
                if (enc.GridEntityIds != null)
                    for (int g = 0; g < enc.GridEntityIds.Count; g++)
                        enc.AutopilotBlockIds.AddRange(
                            GameBridge.FindAutopilotBlocks(enc.GridEntityIds[g]));
            }

            if (enc.AutopilotBlockIds.Count == 0) return;

            int switched = GameBridge.HoldAutopilotsOff(enc.AutopilotBlockIds);
            if (switched > 0 && !enc.AutopilotsSilenced)
            {
                GameBridge.Log(LogLevel.Info, string.Format(
                    "Encounter #{0} '{1}' ({2}): switched off {3} onboard pilot block(s). " +
                    "This mod flies it; its own AI would chase targets and fight the altitude hold.",
                    enc.Id, enc.RuleName, enc.PrefabName, switched));
            }
            if (switched > 0) _pilotsSilenced += switched;
            enc.AutopilotsSilenced = true;
        }

        /// <summary>Give a hull this mod has stopped flying its own pilots back.</summary>
        private void ReleaseOnboardPilots(ActiveEncounter enc)
        {
            if (enc == null || !enc.AutopilotsSilenced || enc.AutopilotBlockIds == null) return;

            int released = GameBridge.ReleaseAutopilots(enc.AutopilotBlockIds);
            enc.AutopilotsSilenced = false;

            if (released > 0)
                GameBridge.Log(LogLevel.Info, string.Format(
                    "Encounter #{0} '{1}': no longer flown by this mod, so {2} onboard " +
                    "pilot block(s) switched back on.", enc.Id, enc.RuleName, released));
        }

        /// <summary>Onboard pilot blocks switched off since load, for /hope traffic.</summary>
        private int _pilotsSilenced;
        public int PilotsSilenced { get { return _pilotsSilenced; } }

        // ==============================================================
        //  THE AERODYNAMIC FLIGHT MODEL
        //
        //  A SEPARATE model, switched on only when Aerodynamic Physics
        //  (workshop 571920453) is in this save, and switched off
        //  entirely when it is not. The two never run at once on the same
        //  grid, because they contradict each other: one writes velocity,
        //  the other adds forces, and a write erases every force since the
        //  last one.
        //
        //  Which is which:
        //
        //    ORDINARY   HoldCruise writes LinearVelocity every ~2s. Cheap,
        //               exact, and it flattens anything the physics engine
        //               was doing. Correct when nothing else is modelling
        //               the air.
        //
        //    AERO       PushCruise adds a force every FRAME. Drag, lift and
        //               wind all survive it, so this mod's freighters get
        //               pushed about by the same weather as the player's
        //               ship - which is the whole reason to bother.
        //
        //  The cost of the fast loop is one AddForce per airborne grid per
        //  frame, and there are single digits of those. It is gated on a
        //  bool that is false on every world without the other mod.
        // ==============================================================

        private bool _aeroActive;
        private AeroSettings _aero = new AeroSettings();
        private int _aeroStoodDown;

        /// <summary>What the flight model is doing, for /hope traffic.</summary>
        public bool AeroActive { get { return _aeroActive; } }
        public AeroSettings AeroSettingsInUse { get { return _aero; } }
        public int AeroStoodDown { get { return _aeroStoodDown; } }

        /// <summary>
        /// Decide, once, which flight model this world runs. Called from
        /// BeforeStart, after the content scan.
        /// </summary>
        private void ResolveFlightModel()
        {
            _aero = GameBridge.ReadAeroSettings();

            if (!_config.AeroPhysicsSupport)
            {
                _aeroActive = false;
                if (_aero.Present)
                    GameBridge.Log(LogLevel.Info,
                        "Aerodynamic Physics is installed, but AeroPhysicsSupport is off. " +
                        "Traffic will fly the ordinary way and will not feel drag or wind.");
                return;
            }

            _aeroActive = _aero.Present;

            if (!_aeroActive)
            {
                GameBridge.Log(LogLevel.Info,
                    "Aerodynamic Physics not present. Ordinary flight model.");
                return;
            }

            // Ask it for its API. Wind is the part that needs the
            // handshake; the force model works without it, in still air.
            GameBridge.AeroAttach();

            double ceiling = Aero.SafeCruiseCeiling(_aero);
            GameBridge.Log(LogLevel.Info, string.Format(
                "Aerodynamic Physics detected ({0}). Airborne traffic switches to the " +
                "force-based flight model, so drag, lift and wind apply to it. " +
                "Reentry heating starts at {1:F0} m/s in this world; the fastest rule " +
                "here cruises at {2:F0} m/s.",
                GameBridge.AeroStatus, ceiling, FastestAirborneSpeed()));
        }

        /// <summary>
        /// Drop hulls that cannot believably fill this rule's role.
        ///
        /// RETROACTIVE and self-correcting by construction: it runs on
        /// every load against whatever the world currently offers. Install
        /// a pack with armed rovers and the warden patrols quietly stop
        /// drawing the rescue rover, because something better now exists.
        /// Remove the pack and the fallback comes back rather than the rule
        /// going silent.
        ///
        /// It can never empty a rule. An unmeetable need is dropped and
        /// said out loud, because a warden in the wrong vehicle beats no
        /// warden at all.
        /// </summary>
        private void FitRoleToHulls(EncounterRule rule)
        {
            if (rule == null || rule.Prefabs == null || rule.Prefabs.Count < 2) return;

            var needs = RoleKit.NeedsFor(rule.Name, rule.SpawnStatic);
            if (needs.Count == 0) return;

            // What each candidate actually has. A prefab the game cannot
            // describe is given the benefit of the doubt rather than being
            // dropped on a failed lookup.
            var hulls = new List<HullKit>();
            for (int i = 0; i < rule.Prefabs.Count; i++)
            {
                var choice = rule.Prefabs[i];
                GameBridge.PrefabFacts facts;

                if (choice == null || string.IsNullOrEmpty(choice.Name) ||
                    !GameBridge.TryGetPrefabFacts(choice.Name, out facts))
                {
                    hulls.Add(new HullKit
                    {
                        HasWeapons = true, HasCargo = true,
                        HasSeat = true, CanMove = true
                    });
                    continue;
                }

                hulls.Add(new HullKit
                {
                    HasWeapons = facts.HasWeapons,
                    HasCargo = facts.HasCargo,
                    HasSeat = facts.HasSeat,
                    CanMove = facts.CanNavigate || !facts.IsStatic
                });
            }

            var keep = RoleKit.Keep(needs, hulls);

            // NOTHING FITS. The rule goes quiet rather than fielding
            // something that makes no sense - a warden with no weapons
            // chasing you has no purpose, and a freighter with no cargo
            // space is not carrying anything to rob.
            if (keep.Count == 0)
            {
                int missing = RoleKit.FirstUnmeetable(needs, hulls);
                rule.RoleUnfit = missing >= 0 && missing < needs.Count
                    ? Describe(new List<RoleNeed> { needs[missing] })
                    : Describe(needs);
                return;
            }

            if (keep.Count >= rule.Prefabs.Count) return;      // nothing to do

            var dropped = new List<string>();
            var kept = new List<PrefabChoice>();

            for (int i = 0; i < rule.Prefabs.Count; i++)
            {
                if (keep.Contains(i)) kept.Add(rule.Prefabs[i]);
                else dropped.Add(rule.Prefabs[i].Name);
            }

            rule.Prefabs = kept;
            _roleRefits += dropped.Count;

            GameBridge.Log(LogLevel.Info, string.Format(
                "Rule '{0}' needs {1}, and {2} of its hulls do not have it: {3}. " +
                "Dropped for this world; {4} suitable hull(s) remain.",
                rule.Name, Describe(needs), dropped.Count,
                string.Join(", ", dropped.ToArray()), kept.Count));
        }

        private static string Describe(List<RoleNeed> needs)
        {
            var words = new List<string>();
            for (int i = 0; i < needs.Count; i++)
            {
                switch (needs[i])
                {
                    case RoleNeed.Weapons: words.Add("weapons"); break;
                    case RoleNeed.Cargo: words.Add("cargo space"); break;
                    case RoleNeed.Seat: words.Add("a seat"); break;
                    case RoleNeed.Mobility: words.Add("a way to move"); break;
                }
            }
            return words.Count == 0 ? "nothing" : string.Join(" and ", words.ToArray());
        }

        /// <summary>Hulls dropped for not suiting their role, for /hope status.</summary>
        private int _roleRefits;

        /// <summary>The first tag out of a comma list, trimmed and upper case.</summary>
        private static string FirstTag(string factionList)
        {
            if (string.IsNullOrEmpty(factionList)) return "";
            string[] parts = factionList.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim().ToUpperInvariant();
                if (t.Length > 0) return t;
            }
            return "";
        }

        /// <summary>
        /// Every player's standing with every faction any rule gates on.
        ///
        /// Null when nothing gates on standing, which is the common case and
        /// which the scheduler reads as "no standing gate applies".
        /// </summary>
        private Dictionary<long, Dictionary<string, int>> CollectStanding(List<PlayerInfo> players)
        {
            if (players == null || players.Count == 0) return null;
            if (_config == null || _config.Rules == null) return null;

            // Which factions anybody actually cares about.
            var wanted = new List<string>();
            for (int i = 0; i < _config.Rules.Count; i++)
            {
                var rule = _config.Rules[i];
                if (rule == null || !rule.Enabled || !rule.HasStandingGate) continue;
                if (string.IsNullOrEmpty(rule.Faction)) continue;

                // A rule may name several tags; the gate applies to each.
                string[] tags = rule.Faction.Split(',');
                for (int t = 0; t < tags.Length; t++)
                {
                    string tag = tags[t].Trim();
                    if (tag.Length > 0 && !wanted.Contains(tag)) wanted.Add(tag);
                }
            }

            if (wanted.Count == 0) return null;

            var all = new Dictionary<long, Dictionary<string, int>>();
            for (int p = 0; p < players.Count; p++)
            {
                long id = players[p].IdentityId;
                if (id == 0L || all.ContainsKey(id)) continue;

                var mine = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int f = 0; f < wanted.Count; f++)
                    mine[wanted[f]] = GameBridge.GetReputation(id, wanted[f]);

                all[id] = mine;
            }

            return all;
        }

        /// <summary>
        /// Fuel, arm, power and own a freshly spawned encounter.
        ///
        /// Wrecks get nothing, deliberately: a derelict full of uranium is
        /// not salvage, it is a vending machine. What each rule gets is
        /// decided by Provision.cs and overridable per rule.
        /// </summary>
        /// <summary>
        /// The same pass over encounters that were already in the world
        /// when this build was loaded, run once.
        ///
        /// Without it the fix would only reach ships spawned from now on,
        /// and a save with patrols already in the sky would keep being
        /// shot at by them until each one expired. Done on a tick rather
        /// than at load because grids are not reliably there yet when the
        /// session starts.
        /// </summary>
        private void SweepTurretPolicyOnce()
        {
            if (_turretSweepDone) return;
            if (_state == null || _state.Active == null) return;
            _turretSweepDone = true;

            if (_config.NpcTargetNeutrals) return;

            int before = _turretsCalmed;
            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null) continue;
                SettleTurretPolicy(enc, _config.FindRule(enc.RuleName));
            }

            if (_turretsCalmed > before)
                GameBridge.Log(LogLevel.Info, string.Format(
                    "Turret sweep of encounters already in this world: {0} turret(s) taken off " +
                    "firing at neutrals.", _turretsCalmed - before));
        }

        private bool _turretSweepDone;

        /// <summary>
        /// Stop a spawned ship shooting people it has no quarrel with.
        ///
        /// Several of the game's own prefabs ship with TargetNeutrals TRUE
        /// on their turrets, which is right for Keen - it spawns them as
        /// hostiles - and wrong here, where the same hull belongs to a
        /// faction a player can trade with. Reported as "NPCs are
        /// attacking players at 0 rep", and they were.
        ///
        /// Pirates are exempt. SPRT is hostile to everything in the game's
        /// own faction data, and a pirate that holds fire until you have
        /// earned a bad name is not a pirate.
        /// </summary>
        private void SettleTurretPolicy(ActiveEncounter enc, EncounterRule rule)
        {
            if (enc == null || rule == null || enc.GridEntityIds == null) return;
            if (_config.NpcTargetNeutrals) return;
            if (Behaviour.FactionAttacksNeutrals(rule.Faction)) return;

            int changed = 0;
            for (int i = 0; i < enc.GridEntityIds.Count; i++)
                changed += GameBridge.SetTurretNeutralTargeting(enc.GridEntityIds[i], false);

            if (changed <= 0) return;

            _turretsCalmed += changed;
            GameBridge.Log(LogLevel.Info, string.Format(
                "Encounter #{0} '{1}' ({2}): {3} turret(s) were set to fire on neutrals by the " +
                "prefab; they now fire on enemies only. Set NpcTargetNeutrals true to leave " +
                "them as the prefab has them.",
                enc.Id, enc.RuleName, enc.PrefabName, changed));
        }

        /// <summary>Turrets taken off neutral-fire since load, for /hope status.</summary>
        private int _turretsCalmed;
        public int TurretsCalmed { get { return _turretsCalmed; } }

        private void CommissionEncounter(ActiveEncounter enc, EncounterRule rule,
                                         long ownerIdentityId)
        {
            if (enc == null || rule == null) return;
            if (_config == null || !_config.ProvisionSpawns) return;
            if (enc.GridEntityIds == null || enc.GridEntityIds.Count == 0) return;

            var level = rule.ResolveProvision();
            if (level == ProvisionLevel.None) return;

            var plan = Provision.PlanFor(level);
            string first = "";

            for (int i = 0; i < enc.GridEntityIds.Count; i++)
            {
                string did = GameBridge.ProvisionGrid(enc.GridEntityIds[i], plan,
                                                      ownerIdentityId);
                if (first.Length == 0) first = did;
            }

            if (first.Length > 0 && _config.VerboseLogging)
                GameBridge.Log(LogLevel.Debug, string.Format(
                    "Encounter #{0} commissioned ({1}): {2}", enc.Id, level, first));

            _provisioned++;
        }

        /// <summary>Encounters this session that were given fuel and ammunition.</summary>
        private int _provisioned;

        /// <summary>The quickest any rule in this config will fly.</summary>
        private double FastestAirborneSpeed()
        {
            double fastest = 0.0;
            if (_config == null || _config.Rules == null) return 0.0;

            for (int i = 0; i < _config.Rules.Count; i++)
            {
                var r = _config.Rules[i];
                if (r == null || !r.IsAirborne) continue;
                if (r.DriftSpeedMax > fastest) fastest = r.DriftSpeedMax;
            }
            return fastest;
        }

        /// <summary>
        /// One frame of flight for everything airborne.
        ///
        /// Deliberately does no thinking at all - no rule lookups, no
        /// behaviour, no ground queries. Everything expensive already
        /// happened on the two-second tick and left its answer in the
        /// encounter. This loop reads three numbers and pushes.
        /// </summary>
        private void AeroFlightTick()
        {
            if (_state == null || _state.Active == null) return;

            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || !enc.IsAirborne) continue;
                if (enc.GridEntityIds == null || enc.GridEntityIds.Count == 0) continue;

                // Stood down: this hull could not be flown with forces, so
                // the ordinary model has it back.
                if (enc.AeroFailures >= Aero.GiveUpAfter) continue;

                Vector3D want = AeroTargetFor(enc);
                if (want == Vector3D.Zero) continue;

                double best = -1.0;
                for (int g = 0; g < enc.GridEntityIds.Count; g++)
                {
                    double speed = GameBridge.PushCruise(
                        enc.GridEntityIds[g], want,
                        _config.AeroGain, _config.AeroMaxAcceleration);

                    if (speed > best) best = speed;
                }

                enc.AeroSpeed = best;
            }
        }

        /// <summary>
        /// The velocity an encounter is trying to hold, wind included.
        ///
        /// Wind is read at most once per encounter per frame, and only
        /// when the other mod actually handed over its wind function -
        /// otherwise this is pure arithmetic on numbers already in hand.
        /// </summary>
        private Vector3D AeroTargetFor(ActiveEncounter enc)
        {
            Vector3D wind = Vector3D.Zero;
            if (GameBridge.AeroWindLive && _config.AeroFollowWind)
                wind = GameBridge.AeroWindAt(enc.Position);

            return Aero.TargetVelocity(enc.CruiseHeading, enc.CruiseSpeed,
                                       wind, _config.AeroWindCarry,
                                       enc.AeroUp, enc.AeroVerticalRate);
        }

        /// <summary>
        /// Is the force model actually flying this thing?
        ///
        /// Called from the slow tick, because this mod cannot test itself
        /// in a running world and a flight model that silently fails is a
        /// sky full of freighters sinking into hillsides. It is the same
        /// discipline the personnel walker uses: hold the target, count
        /// the failures, and after enough of them stop claiming it works.
        /// </summary>
        private void MeasureAeroFlight(ActiveEncounter enc)
        {
            if (enc == null) return;

            double altitude = -1.0;
            if (enc.GridEntityIds != null && enc.GridEntityIds.Count > 0)
            {
                double clearance;
                if (GameBridge.TryGetGroundClearance(enc.GridEntityIds[0], out clearance))
                    altitude = clearance;
            }

            // The altitude term for the fast loop, decided here because
            // this is where the raycast already is. Without it the force
            // model has no opinion about height at all: it follows a
            // velocity, so it holds whatever altitude it drifted to and
            // never returns to the one it was given.
            enc.AeroUp = Vector3D.Zero;
            enc.AeroVerticalRate = 0.0;

            Vector3D gravity = GameBridge.GetNaturalGravity(enc.Position);
            if (gravity.IsValid() && gravity.LengthSquared() > 0.0001)
            {
                enc.AeroUp = -Vector3D.Normalize(gravity);
                if (altitude >= 0.0)
                    enc.AeroVerticalRate = Flight.VerticalRate(
                        enc.CruiseAltitude, altitude, _config.CruiseClimbRate);
            }

            bool holding = Aero.Holding(enc.CruiseSpeed, enc.AeroSpeed,
                                        altitude, enc.CruiseAltitude);

            enc.AeroFailures = Aero.Fold(enc.AeroFailures, holding);

            if (enc.AeroFailures != Aero.GiveUpAfter) return;

            _aeroStoodDown++;
            GameBridge.Log(LogLevel.Warn, string.Format(
                "Encounter #{0} '{1}' would not fly on forces - holding {2:F0} m/s of " +
                "{3:F0} at {4:F0}m. Stood down to the ordinary flight model. It will " +
                "keep flying; it just stops feeling the weather.",
                enc.Id, enc.RuleName, enc.AeroSpeed < 0.0 ? 0.0 : enc.AeroSpeed,
                enc.CruiseSpeed, altitude));
        }

        /// <summary>
        /// Fly everything airborne. Cheap by construction: the list is the
        /// active encounters, of which there are at most a couple of dozen,
        /// and all but the flying ones are rejected on a bool.
        /// </summary>
        private void CruiseTick()
        {
            if (_state == null || _state.Active == null) return;

            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || !enc.IsAirborne) continue;
                FlyEncounter(enc);
            }
        }

        /// <summary>How many live encounters this mod is currently flying.</summary>
        private int AirborneCount()
        {
            if (_state == null || _state.Active == null) return 0;

            int n = 0;
            for (int i = 0; i < _state.Active.Count; i++)
                if (_state.Active[i] != null && _state.Active[i].IsAirborne) n++;
            return n;
        }

        // ==============================================================
        //  Ground vehicles
        //
        //  The rover half of the same problem the aircraft had, solved
        //  the other way round.
        //
        //  A flyer needs its velocity supplied because nothing else holds
        //  it up. A rover is already held up by the ground, so the mod
        //  works its THROTTLE and STEERING and lets physics do the rest.
        //  The vehicle then climbs what it can climb, slips on what is
        //  slippery, and gets stuck on what would stick a real one - all
        //  of which is free, and better than anything worth simulating.
        //
        //  The consequence, stated as plainly as the flying one: stop the
        //  mod and a rover coasts to a halt and stays where it is. That is
        //  a far softer failure than an aircraft falling, which is why
        //  this tick can afford to be slower.
        // ==============================================================

        private int _driveFrameCounter;
        private int _framesPerDriveTick = 3 * TicksPerSecond;

        private int _staffFrameCounter;
        private int _framesPerStaffTick = 4 * TicksPerSecond;

        /// <summary>
        /// Drive one encounter for one update. Returns how many of its
        /// grids are still driveable, and stands the encounter down when
        /// none are.
        /// </summary>
        private int DriveEncounter(ActiveEncounter enc)
        {
            if (enc == null || !enc.IsDriving || enc.GridEntityIds == null) return 0;

            // Same reconsideration a flyer gets, and for the same reason: a
            // convoy that has noticed a gunship should turn on this update.
            var driveRule = _config.FindRule(enc.RuleName);
            if (driveRule != null && _config.BehaviourEnabled)
            {
                try { Think(enc, driveRule); }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Warn, "Think threw for #" + enc.Id + ": " + e.Message);
                }
            }

            // Stuck check, before the drive rather than after: if it has
            // not moved since last time, the heading it is holding is into
            // something. Turning is cheaper than any pathfinding worth the
            // name, and a convoy that occasionally takes a new line reads
            // as a convoy rather than as a bug.
            GridInfo gi;
            bool haveGrid = GameBridge.TryGetGrid(enc.GridEntityIds[0], out gi);

            if (haveGrid && enc.HasDrivePosition)
            {
                double moved = Vector3D.Distance(gi.Position, enc.LastDrivePosition);
                if (moved < _config.GroundStuckMetres)
                {
                    enc.GroundHeading = TurnedAside(enc.GroundHeading, gi.Position);

                    if (_config.VerboseLogging)
                        GameBridge.Log(LogLevel.Debug, string.Format(
                            "Encounter #{0} '{1}' moved {2:F1}m and is stuck - new heading.",
                            enc.Id, enc.RuleName, moved));
                }
            }

            if (haveGrid)
            {
                enc.LastDrivePosition = gi.Position;
                enc.HasDrivePosition = true;
            }

            int driving = 0;
            double bestAlong = 0.0;
            bool measured = false;

            for (int g = 0; g < enc.GridEntityIds.Count; g++)
            {
                double along;
                if (!GameBridge.DriveGround(enc.GridEntityIds[g], enc.GroundHeading,
                                            enc.GroundSpeed, enc.DriveDirection, out along))
                    continue;

                driving++;

                // The LEAD driving grid is the one that decides direction.
                // A five-piece rover has one body and four wheel subgrids,
                // and taking the best reading across all of them would let
                // a spinning wheel vote on which way the vehicle went.
                if (!measured) { bestAlong = along; measured = true; }
            }

            // Which way does this thing actually drive? Measured, because
            // it cannot be read off the blocks - see Provision.cs. A rover
            // going backwards down its own route for two ticks running has
            // its sign flipped and then drives correctly for good.
            if (measured)
            {
                int before = enc.DriveDirection;
                int wrong = enc.DriveWrongTicks;

                enc.DriveDirection = Provision.ResolveDirection(
                    enc.DriveDirection, bestAlong, enc.GroundSpeed, ref wrong);
                enc.DriveWrongTicks = wrong;

                if (enc.DriveDirection != before && before != 0)
                {
                    _driveFlipped++;
                    GameBridge.Log(LogLevel.Info, string.Format(
                        "Encounter #{0} '{1}' was driving backwards down its own heading " +
                        "({2:F0} m/s the wrong way). Its propulsion sign is flipped; it " +
                        "will drive nose-first from here.",
                        enc.Id, enc.RuleName, Math.Abs(bestAlong)));
                }
            }

            // Nothing left to drive: destroyed, claimed by a player as a
            // station, or every wheel gone. Stand it down rather than
            // retrying it every few seconds for the rest of its lifetime.
            if (driving == 0)
            {
                for (int g = 0; g < enc.GridEntityIds.Count; g++)
                    GameBridge.ParkGround(enc.GridEntityIds[g]);

                enc.GroundSpeed = 0.0;

                if (_config.VerboseLogging)
                    GameBridge.Log(LogLevel.Debug, string.Format(
                        "Encounter #{0} '{1}' is no longer driveable - parked.",
                        enc.Id, enc.RuleName));
            }

            return driving;
        }

        /// <summary>
        /// A heading rotated off the current one, for when the old one is
        /// into a rock. Deterministic, so a stuck convoy behaves the same
        /// way on a reload of the same save.
        /// </summary>
        private Vector3D TurnedAside(Vector3D heading, Vector3D at)
        {
            Vector3D up = GameBridge.GetNaturalGravity(at);
            up = up.LengthSquared() > 0.0001 ? -Vector3D.Normalize(up) : Vector3D.Up;

            Vector3D flat = Vector3D.Reject(heading, up);
            if (flat.LengthSquared() < 0.0001) return RandomUnitVector();
            flat = Vector3D.Normalize(flat);

            // 50 to 130 degrees, either way. Enough to clear an obstacle,
            // not so much that it simply drives back the way it came.
            double angle = _rng.Range(0.87, 2.27) * (_rng.NextDouble() < 0.5 ? -1.0 : 1.0);
            return Vector3D.Normalize(Vector3D.Transform(flat,
                MatrixD.CreateFromAxisAngle(up, angle)));
        }

        /// <summary>Drive everything that drives.</summary>
        private void DriveTick()
        {
            if (_state == null || _state.Active == null) return;

            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || !enc.IsDriving) continue;
                DriveEncounter(enc);
            }
        }

        /// <summary>How many live encounters this mod is currently driving.</summary>
        private int DrivingCount()
        {
            if (_state == null || _state.Active == null) return 0;

            int n = 0;
            for (int i = 0; i < _state.Active.Count; i++)
                if (_state.Active[i] != null && _state.Active[i].IsDriving) n++;
            return n;
        }

        // ==============================================================
        //  Orders written on the grid
        //
        //  Everything above this comment keeps its state in one list, and
        //  that list has one failure mode: the grid outlives the row. A
        //  rollback, a copy-paste, an admin clearing storage, a hull cut
        //  in half - and a mod-made ship is left in the world with
        //  nothing steering it and nothing to ever clean it up.
        //
        //  So each spawn also writes its orders onto the grid itself, in
        //  the CustomData of whichever block suits best. The list is
        //  still authoritative; this is the copy that survives losing it.
        //
        //  GridBrain does the text; GameBridge finds the block. Both are
        //  careful about the same thing - CustomData belongs to the
        //  player, and our section is merged into it rather than over it.
        // ==============================================================

        /// <summary>
        /// Write an encounter's orders onto its own grids.
        ///
        /// Best effort by design. A grid with no terminal block cannot be
        /// stamped, and that is not worth failing a spawn over - it just
        /// means that particular hull is not recoverable if the row is
        /// lost, which is exactly where things stood before this existed.
        /// </summary>
        private void StampOrders(ActiveEncounter enc, EncounterRule rule)
        {
            if (enc == null || enc.GridEntityIds == null) return;

            var orders = new BrainOrders
            {
                Rule = enc.RuleName ?? "",
                Faction = rule != null ? (rule.Faction ?? "") : "",
                Encounter = enc.Id,
                Altitude = enc.CruiseAltitude,
                Stamp = HopelessEncountersRelay.ModVersion
            };

            if (enc.IsAirborne)
            {
                orders.Role = GridBrain.RoleCruise;
                orders.Speed = enc.CruiseSpeed;
                orders.Heading = enc.CruiseHeading;
            }
            else if (enc.IsDriving)
            {
                orders.Role = GridBrain.RoleDrive;
                orders.Speed = enc.GroundSpeed;
                orders.Heading = enc.GroundHeading;
            }
            else
            {
                orders.Role = rule != null && rule.IsStation
                            ? GridBrain.RoleStation
                            : GridBrain.RolePark;
            }

            int stamped = 0;
            for (int i = 0; i < enc.GridEntityIds.Count; i++)
            {
                var anchor = GameBridge.FindControlAnchor(enc.GridEntityIds[i]);
                if (!anchor.Found) continue;

                string merged = GridBrain.Write(anchor.CustomData, orders);
                if (GameBridge.WriteAnchorData(anchor.BlockEntityId, merged)) stamped++;
            }

            if (stamped < enc.GridEntityIds.Count)
                GameBridge.Log(LogLevel.Debug, string.Format(
                    "Encounter #{0}: stamped {1} of {2} grid(s); the rest carry no terminal block.",
                    enc.Id, stamped, enc.GridEntityIds.Count));
        }

        /// <summary>
        /// Read back whatever orders a grid is carrying. Used by /hope whois
        /// and by the orphan sweep. Returns orders with Any=false for a grid
        /// this mod never touched, which includes every player-built ship.
        /// </summary>
        public BrainOrders ReadOrders(long gridEntityId)
        {
            var anchor = GameBridge.FindControlAnchor(gridEntityId);
            if (!anchor.Found) return new BrainOrders();
            return GridBrain.Read(anchor.CustomData);
        }

        /// <summary>
        /// Find grids near a position that carry this mod's marker and have
        /// no row in the active list: orphans.
        ///
        /// This only REPORTS. Deciding what to do with an orphan - re-adopt
        /// it, or clean it up - is a bigger question than a sweep should
        /// answer on its own, and doing it silently is how a mod ends up
        /// deleting something a player had grown attached to.
        /// </summary>
        public List<ControlAnchor> FindOrphans(Vector3D near, double radiusMetres, int limit)
        {
            var orphans = new List<ControlAnchor>();

            var marked = GameBridge.FindMarkedGrids(near, radiusMetres, GridBrain.Begin, limit * 4);
            if (marked.Count == 0) return orphans;

            var known = new HashSet<long>();
            if (_state != null && _state.Active != null)
            {
                for (int i = 0; i < _state.Active.Count; i++)
                {
                    var e = _state.Active[i];
                    if (e == null || e.GridEntityIds == null) continue;
                    for (int g = 0; g < e.GridEntityIds.Count; g++) known.Add(e.GridEntityIds[g]);
                }
            }

            for (int i = 0; i < marked.Count && orphans.Count < limit; i++)
            {
                if (known.Contains(marked[i].GridEntityId)) continue;
                orphans.Add(marked[i]);
            }

            return orphans;
        }

        /// <summary>How far /hope whois looks, in metres.</summary>
        private const double WhoisRadiusMetres = 500.0;

        /// <summary>
        /// Who is working where, what they are doing, and - the part this
        /// command exists for - whether the walking half of the feature is
        /// actually functioning in this world.
        /// </summary>
        public string DescribeStaff(PlayerInfo caller)
        {
            var sb = new StringBuilder();

            if (_state == null || _state.Active == null)
                return "Director is not running.";

            int sites = 0, people = 0, spawned = 0, abandoned = 0, walking = 0;
            int armed = 0, fighting = 0;
            var body = new StringBuilder();

            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || enc.Crew == null || enc.Crew.Count == 0) continue;

                sites++;
                double range = Vector3D.Distance(enc.Position, caller.Position);

                body.AppendLine("  #" + enc.Id + " " + SiteLabel(enc) +
                                "   " + (range / 1000.0).ToString("F1") + " km" +
                                (StationIsStaffed(enc) ? "" : "   [COUNTER UNATTENDED]"));

                var lines = Personnel.Describe(enc.Crew);
                for (int l = 0; l < lines.Count; l++) body.AppendLine(lines[l]);

                for (int c = 0; c < enc.Crew.Count; c++)
                {
                    var p = enc.Crew[c];
                    if (p == null) continue;
                    people++;
                    if (p.AgentId != 0L) spawned++;
                    if (p.WalkAbandoned) abandoned++;
                    else if (p.AgentId != 0L) walking++;

                    var pb = Behaviour.ForPersonnel(p.Role);
                    if (pb != null && NpcGun.IsArmed(pb.Name)) armed++;
                    if (p.State == BehaviourState.Engage) fighting++;

                    // Anybody not simply getting on with their job is
                    // worth a line. "Working" is the boring majority and
                    // printing it for everyone would bury the one person
                    // who is currently shooting at somebody.
                    if (p.AgentId != 0L && p.State != BehaviourState.Work &&
                        p.Doing.Length > 0)
                        body.AppendLine("      " + p.Name + ": " +
                                        Behaviour.Tag(p.State).ToLowerInvariant() +
                                        " - " + p.Doing);
                }
            }

            sb.AppendLine("STAFF");
            sb.AppendLine("");

            if (sites == 0)
            {
                sb.AppendLine("Nowhere in this world is staffed yet. Personnel appear at");
                sb.AppendLine("encounters whose rule asks for them - stations mostly. If the");
                sb.AppendLine("world is young, there is nothing wrong here.");
                return sb.ToString().TrimEnd();
            }

            sb.AppendLine(sites + " staffed site(s), " + people + " on the books, " +
                          spawned + " standing up, " + armed + " of them armed.");
            sb.AppendLine("");

            // HIRING, because the bug that filled worlds with engineers
            // was invisible in this report while it was happening.
            int hired = 0;
            for (int i = 0; i < _state.Active.Count; i++)
                if (_state.Active[i] != null) hired += _state.Active[i].CrewHired;

            sb.AppendLine(hired + " hired here since this world began; the limit is " +
                          (_config.PersonnelHireBudgetPerCrew > 0
                               ? _config.PersonnelHireBudgetPerCrew + "x each site's crew"
                               : "off (PersonnelHireBudgetPerCrew 0)") + ".");
            if (_crewSentHome > 0)
                sb.AppendLine(_crewSentHome + " surplus crew sent home since load - a world " +
                              "that ran an earlier build is being cleared as sites are serviced.");
            sb.AppendLine("");
            sb.Append(body.ToString());
            sb.AppendLine("");

            // The honest section. This mod cannot know before it runs
            // whether Keen's bot behaviour will let it steer anybody, so
            // this is where the answer is REPORTED rather than assumed.
            sb.AppendLine("WALKING");
            if (!_config.PersonnelWalk)
            {
                sb.AppendLine("  Switched off (PersonnelWalk). Everybody stands at the post");
                sb.AppendLine("  they spawned at, and still changes task on schedule.");
            }
            else if (spawned == 0)
            {
                sb.AppendLine("  Nobody is spawned yet, so there is nothing to report.");
            }
            else if (abandoned == 0)
            {
                sb.AppendLine("  " + walking + " being walked, none abandoned. Either it is");
                sb.AppendLine("  working, or nobody has had far enough to go to prove it.");
            }
            else
            {
                sb.AppendLine("  " + abandoned + " of " + spawned + " gave up walking.");
                sb.AppendLine("");
                sb.AppendLine("  That means the game's own bot behaviour is overriding the");
                sb.AppendLine("  movement this mod asks for - a known possibility, not a");
                sb.AppendLine("  fault in your world. They keep their roles, their names and");
                sb.AppendLine("  their jobs; they just do them standing still. Set");
                sb.AppendLine("  PersonnelWalk to false to stop trying.");
            }

            sb.AppendLine("");
            sb.AppendLine("ARMED");
            if (!_config.NpcCombatEnabled)
            {
                sb.AppendLine("  Switched off (NpcCombatEnabled). Guards and soldiers keep");
                sb.AppendLine("  their roles and their posts and will not draw a weapon.");
            }
            else if (armed == 0)
            {
                sb.AppendLine("  Nobody standing here carries a gun. Guards, soldiers,");
                sb.AppendLine("  mercenaries, pilots and dealers do; everybody else does not.");
            }
            else
            {
                sb.AppendLine("  " + armed + " armed, " + fighting + " currently in a fight, " +
                              _roundsFired + " round(s) fired since load.");
                sb.AppendLine("");
                sb.AppendLine("  Weapons are drawn when somebody decides they are IN a fight,");
                sb.AppendLine("  not at spawn, and put away again afterwards. Ammunition comes");
                sb.AppendLine("  out of their own inventory, so it runs out and a body can be");
                sb.AppendLine("  looted for what is left.");
            }

            sb.AppendLine("");
            sb.AppendLine("Bots do not survive a reload. Everybody here is restaffed on");
            sb.AppendLine("world load, into the same roles, under the same names. Nobody");
            sb.AppendLine("comes back still holding a weapon.");

            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// What the people around you are saying.
        ///
        /// This is the grammar's actual job. Staff have had names, roles and
        /// a witness weight since v0.27.0 and have said nothing at all -
        /// which is fine right up until you notice that the most detailed
        /// part of the world is also the most silent part of it.
        ///
        /// Rumours are drawn against the SPEAKER's own id, not against the
        /// clock, so the same person says the same thing while you are
        /// standing there. A line that reshuffled every time you asked
        /// would read as a slot machine rather than as a person.
        /// </summary>
        public string DescribeWord(PlayerInfo caller)
        {
            var sb = new StringBuilder();
            sb.AppendLine("WORD GOING ROUND");
            sb.AppendLine("");

            if (_config == null || !_config.SiteNames)
            {
                sb.AppendLine("Names and rumours are switched off (SiteNames).");
                return sb.ToString().TrimEnd();
            }

            var grammar = SiteGrammar();
            if (grammar == null || !grammar.Has("rumour"))
            {
                sb.AppendLine("This world's Grammar section defines no 'rumour' rule,");
                sb.AppendLine("so nobody has anything to say. Add one to the config.");
                return sb.ToString().TrimEnd();
            }

            if (_state == null || _state.Active == null) return sb.ToString().TrimEnd();

            const double EarshotMetres = 2000.0;
            int heard = 0;

            for (int i = 0; i < _state.Active.Count && heard < 6; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || enc.Crew == null || enc.Crew.Count == 0) continue;

                double range = Vector3D.Distance(enc.Position, caller.Position);
                if (range > EarshotMetres) continue;

                for (int c = 0; c < enc.Crew.Count && heard < 6; c++)
                {
                    var person = enc.Crew[c];
                    if (person == null || person.AgentId == 0L) continue;

                    // Somebody in a firefight is not making conversation.
                    if (person.State == BehaviourState.Engage ||
                        person.State == BehaviourState.Flee ||
                        person.State == BehaviourState.Hide) continue;

                    string line = grammar.Flatten(
                        "rumour", new DeterministicRandom(RumourSeed(person, enc)));

                    if (string.IsNullOrEmpty(line) || line.IndexOf('#') >= 0 ||
                        line.IndexOf("((", StringComparison.Ordinal) >= 0) continue;

                    if (heard == 0)
                    {
                        sb.AppendLine("At " + SiteLabel(enc) + ", " +
                                      (range / 1000.0).ToString("F1") + " km:");
                        sb.AppendLine("");
                    }

                    sb.AppendLine("  " + person.Name + ": \"" + line + "\"");
                    heard++;
                }
            }

            if (heard == 0)
            {
                sb.AppendLine("Nobody within " + (EarshotMetres / 1000.0).ToString("F0") +
                              " km. Rumours come from staffed sites - stations,");
                sb.AppendLine("mostly - and the people at them have to be alive and calm.");
                return sb.ToString().TrimEnd();
            }

            sb.AppendLine("");
            sb.AppendLine("None of it is true, and none of it is checked. It is what");
            sb.AppendLine("people say. The Grammar section of the config is where it");
            sb.AppendLine("comes from, and it is yours to rewrite.");

            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// A rumour seed tied to the SPEAKER, so one person keeps one line
        /// rather than drawing a new one every time you ask them.
        /// </summary>
        private static int RumourSeed(PersonRecord person, ActiveEncounter enc)
        {
            // FNV-1a over the name rather than string.GetHashCode().
            //
            // GetHashCode is stable within a process and explicitly NOT
            // stable between them - .NET randomises the seed per process on
            // some runtimes. Using it here would mean every person in the
            // world silently changed what they were saying on restart,
            // which is precisely the determinism this mod keeps promising
            // and would have quietly stopped delivering.
            unchecked
            {
                uint h = 2166136261u;
                string name = person == null ? "" : (person.Name ?? "");
                for (int i = 0; i < name.Length; i++)
                {
                    h ^= name[i];
                    h *= 16777619u;
                }
                return (int)h ^ (int)(enc.Id * 2246822519L) ^ 0x0FF1CE;
            }
        }

        /// <summary>
        /// The mod-made grids near a player, what each one believes it is,
        /// and - the useful part - whether this mod still agrees.
        /// </summary>
        public string DescribeOrders(PlayerInfo caller)
        {
            var sb = new StringBuilder();
            sb.AppendLine("GRIDS CARRYING ORDERS, within " +
                          WhoisRadiusMetres.ToString("F0") + " m");
            sb.AppendLine("");

            var marked = GameBridge.FindMarkedGrids(caller.Position, WhoisRadiusMetres,
                                                    GridBrain.Begin, 12);
            if (marked.Count == 0)
            {
                sb.AppendLine("Nothing near you was spawned by this mod, or nothing near");
                sb.AppendLine("you has a block to write on. Player-built ships never carry");
                sb.AppendLine("orders and are never touched.");
                return sb.ToString().TrimEnd();
            }

            var known = new HashSet<long>();
            if (_state != null && _state.Active != null)
            {
                for (int i = 0; i < _state.Active.Count; i++)
                {
                    var e = _state.Active[i];
                    if (e == null || e.GridEntityIds == null) continue;
                    for (int g = 0; g < e.GridEntityIds.Count; g++) known.Add(e.GridEntityIds[g]);
                }
            }

            int orphans = 0;
            for (int i = 0; i < marked.Count; i++)
            {
                var a = marked[i];
                var orders = GridBrain.Read(a.CustomData);
                bool tracked = known.Contains(a.GridEntityId);
                if (!tracked) orphans++;

                GridInfo gi;
                string name = GameBridge.TryGetGrid(a.GridEntityId, out gi) ? gi.Name : "?";

                sb.AppendLine((tracked ? "  [tracked] " : "  [ORPHAN]  ") + name);
                sb.AppendLine("      rule    " + (orders.Rule.Length == 0 ? "-" : orders.Rule) +
                              "   role " + (orders.Role.Length == 0 ? "-" : orders.Role) +
                              "   faction " + (orders.Faction.Length == 0 ? "unowned" : orders.Faction));
                sb.AppendLine("      written on its " + DescribeAnchor(a.Kind) +
                              " '" + a.BlockName + "', v" +
                              (orders.Stamp.Length == 0 ? "?" : orders.Stamp));
            }

            sb.AppendLine("");
            if (orphans == 0)
            {
                sb.AppendLine("Every one of them is still tracked. Nothing to do.");
            }
            else
            {
                sb.AppendLine(orphans + " grid(s) carry orders this mod has no record of.");
                sb.AppendLine("That means the row was lost - a rollback, a copy-paste, or a");
                sb.AppendLine("hull cut in half - while the grid survived. They are inert:");
                sb.AppendLine("nothing is steering them and nothing will clean them up.");
                sb.AppendLine("Nothing here deletes them, because a grid a player has grown");
                sb.AppendLine("attached to is not this mod's to remove.");
            }

            return sb.ToString().TrimEnd();
        }

        private static string DescribeAnchor(AnchorKind kind)
        {
            switch (kind)
            {
                case AnchorKind.RemoteControl: return "remote control";
                case AnchorKind.ShipController: return "seat";
                default: return "block";
            }
        }

        // ==============================================================
        //  Personnel
        //
        //  Walking NPCs at this mod's stations. Vanilla gives two humanoid
        //  agents and a basic behaviour tree, so they cannot be given a
        //  faction, cannot trade and do not survive a reload.
        //
        //  They are not only decoration, though. They are WITNESSES: an
        //  offence committed where somebody is standing costs more
        //  standing than the same offence committed alone. That is the
        //  whole reason they are worth spawning rather than painting on.
        // ==============================================================

        /// <summary>The shipped default pair, when a rule names no agents.</summary>
        private static readonly string[] DefaultAgents = { "Astronaut", "Female_Astronaut" };

        /// <summary>Logged once, not once per spawn.</summary>
        private bool _agentFallbackLogged;
        private bool _agentWarningLogged;

        /// <summary>
        /// Staff an encounter. Called at spawn and again after a reload,
        /// because bots do not persist and the alternative is a world whose
        /// stations empty out permanently the first time somebody restarts.
        /// </summary>
        /// <summary>
        /// The seed a crew is planned from.
        ///
        /// Derived from the encounter's own Id and nothing else, which is
        /// the whole trick: bots do not survive a reload, so a station is
        /// restaffed every time the world loads, and without a stable seed
        /// the player's local shop would have a brand new workforce after
        /// every restart. Same encounter, same people, for as long as it
        /// stands.
        /// </summary>
        private static int CrewSeed(ActiveEncounter enc)
        {
            unchecked { return (int)(enc.Id * 2654435761L) ^ 0x5EED; }
        }

        /// <summary>
        /// A different seed from the crew's, or a station's name and its
        /// storekeeper would be drawn from the same stream and correlate -
        /// every "Iron Depot" staffed by the same person. Nobody would ever
        /// prove it was a bug, and it would look wrong forever.
        /// </summary>
        private static int NameSeed(ActiveEncounter enc)
        {
            unchecked { return (int)(enc.Id * 40503L) ^ 0x1A2B3C; }
        }

        /// <summary>
        /// What to call a place.
        ///
        /// Only STATIONS get names, and that is a judgement rather than a
        /// limitation: a name is a thing a player says out loud to somebody
        /// else, and a freighter that will be gone in six minutes has
        /// nothing to say about. Naming everything that spawns would make
        /// the names worthless by making them ordinary.
        /// </summary>
        private string NameSite(ActiveEncounter enc, EncounterRule rule)
        {
            if (enc == null || rule == null) return "";
            if (_config == null || !_config.SiteNames) return "";
            if (!rule.SpawnStatic && !rule.IsStation) return "";

            var grammar = SiteGrammar();
            if (grammar == null) return "";

            // The faction picks the register. A warden picket and a
            // syndicate back room should not sound like the same business,
            // and the whole reason for a grammar rather than a name list is
            // that this costs one lookup instead of four tables.
            string symbol = "stationName";
            string tag = (rule.Faction ?? "").ToUpperInvariant();

            if (IsSyndicateTag(rule.Faction)) symbol = "syndicateName";
            else if (tag.IndexOf("WDN", StringComparison.Ordinal) >= 0) symbol = "wardenName";
            else if (tag.IndexOf("MGD", StringComparison.Ordinal) >= 0) symbol = "minerName";

            string name = grammar.Flatten(symbol, new DeterministicRandom(NameSeed(enc)));

            // A grammar somebody has edited into a broken state must not
            // put ((brokenSymbol)) on a player's screen. Sanitize already
            // warned about it on load; here we simply decline to use it.
            if (string.IsNullOrEmpty(name) ||
                name.IndexOf('#') >= 0 ||
                name.IndexOf("((", StringComparison.Ordinal) >= 0) return "";

            return name.Length > 48 ? name.Substring(0, 48) : name;
        }

        /// <summary>
        /// The grammar, built once and kept. Rebuilding it per station
        /// would re-parse the whole rule set every time anything spawned.
        /// </summary>
        private Grammar SiteGrammar()
        {
            if (_siteGrammar != null) return _siteGrammar;
            if (_config == null || _config.Grammar == null || _config.Grammar.Count == 0)
                return null;

            _siteGrammar = new Grammar(_config.Grammar);
            return _siteGrammar;
        }

        private Grammar _siteGrammar;

        /// <summary>
        /// What a place is called, or what its rule is called when it has
        /// no name. Every caller that prints a site goes through here, so
        /// there is exactly one fallback rather than one per command.
        /// </summary>
        public static string SiteLabel(ActiveEncounter enc)
        {
            if (enc == null) return "";
            return string.IsNullOrEmpty(enc.SiteName)
                ? enc.RuleName
                : enc.SiteName + " (" + enc.RuleName + ")";
        }

        /// <summary>Plan this encounter's crew if it does not have one yet.</summary>
        private void EnsureCrew(ActiveEncounter enc, EncounterRule rule)
        {
            if (enc.Crew == null) enc.Crew = new List<PersonRecord>();
            if (enc.Crew.Count >= rule.Personnel) return;

            // NULL, not DefaultAgents. A rule that names no agents must fall
            // through to the ROLE's own agent family - a guard needs the
            // guard tree and a pilot needs the one that knows how to sit
            // down. Handing every role the same two vanilla astronauts here
            // would quietly undo the whole point of shipping our own.
            var agents = rule.PersonnelAgents != null && rule.PersonnelAgents.Count > 0
                ? rule.PersonnelAgents.ToArray() : null;

            bool pirate = string.Equals(rule.Faction, "SPRT", StringComparison.OrdinalIgnoreCase);
            enc.Crew = Personnel.Plan(rule.Faction, rule.IsStation, pirate,
                                      rule.Personnel, agents,
                                      new DeterministicRandom(CrewSeed(enc)),
                                      GameBridge.ElapsedSeconds);
        }

        /// <summary>
        /// Send home any crew at this site beyond the ones its rule asks
        /// for, and forget crew that are gone.
        ///
        /// Only characters on THIS encounter's own books are touched, and
        /// GameBridge refuses anything without a spawn receipt, so the
        /// worst a mistake here can do is remove this mod's own NPCs.
        /// Dead ones are left where they are - a body is scenery, and
        /// deleting corpses in front of the player who made them is worse
        /// than leaving them.
        /// </summary>
        private void PruneSurplusCrew(ActiveEncounter enc, EncounterRule rule)
        {
            if (enc == null || rule == null || enc.PersonnelIds == null) return;
            if (enc.PersonnelIds.Count == 0) return;

            int wanted = rule.Personnel > 0 ? rule.Personnel : 0;
            int kept = 0, sentHome = 0;

            for (int i = enc.PersonnelIds.Count - 1; i >= 0; i--)
            {
                long id = enc.PersonnelIds[i];

                CharacterInfo info;
                if (!GameBridge.TryGetCharacter(id, out info))
                {
                    // Gone: the receipt is all that is left of them.
                    GameBridge.ForgetSpawnedCharacter(id);
                    enc.PersonnelIds.RemoveAt(i);
                    continue;
                }

                if (!info.IsLiveStaff) continue;            // a body; leave it

                // Somebody on the crew list is doing a job. Everybody else
                // is surplus, whatever they are standing on.
                bool onTheBooks = false;
                for (int c = 0; enc.Crew != null && c < enc.Crew.Count; c++)
                    if (enc.Crew[c] != null && enc.Crew[c].AgentId == id) { onTheBooks = true; break; }

                if (onTheBooks && kept < wanted) { kept++; continue; }
                if (!onTheBooks && kept < wanted && wanted > 0 && enc.CrewHired <= wanted)
                {
                    // A hull staffed before this build recorded nothing
                    // against the crew; keep the first few rather than
                    // clearing a site that was fine.
                    kept++;
                    continue;
                }

                if (!GameBridge.RemoveStaffCharacter(id)) continue;
                enc.PersonnelIds.RemoveAt(i);
                sentHome++;
            }

            if (sentHome > 0)
            {
                _crewSentHome += sentHome;
                GameBridge.Log(LogLevel.Info, string.Format(
                    "Encounter #{0} '{1}': {2} surplus crew removed, {3} kept. They were hired " +
                    "by an earlier build that could not tell its own staff from players.",
                    enc.Id, enc.RuleName, sentHome, kept));
            }
        }

        /// <summary>Surplus crew removed since load, for /hope staff.</summary>
        private int _crewSentHome;
        public int CrewSentHome { get { return _crewSentHome; } }

        private void StaffEncounter(ActiveEncounter enc, EncounterRule rule)
        {
            if (enc == null || rule == null || rule.Personnel <= 0) return;
            if (!_config.PersonnelEnabled) return;
            if (enc.GridEntityIds == null || enc.GridEntityIds.Count == 0) return;
            if (enc.PersonnelIds == null) enc.PersonnelIds = new List<long>();

            EnsureCrew(enc, rule);

            GridInfo gi;
            if (!GameBridge.TryGetGrid(enc.GridEntityIds[0], out gi)) return;

            // CLEAR UP FIRST. A world that ran an earlier build can hold
            // hundreds of surplus crew at one site - see
            // CharacterInfo.IsLiveStaff for how they got there - and they
            // are all on this site's own books, so they can be sent home
            // rather than left for the player to shoot.
            PruneSurplusCrew(enc, rule);

            double now = GameBridge.ElapsedSeconds;
            int livePresent = GameBridge.CountLiveStaff(enc.PersonnelIds, enc.Position,
                                                        _config.PersonnelSiteRadius);
            int budget = _config.PersonnelHireBudgetPerCrew > 0
                ? rule.Personnel * _config.PersonnelHireBudgetPerCrew : 0;

            Vector3D up = GameBridge.GetNaturalGravity(gi.Position);
            up = up.LengthSquared() > 0.0001 ? -Vector3D.Normalize(up) : Vector3D.Up;

            Vector3D forward = RandomUnitVector();
            forward = Vector3D.Reject(forward, up);
            forward = forward.LengthSquared() < 0.0001
                ? Vector3D.Forward : Vector3D.Normalize(forward);

            int placed = 0;

            for (int i = 0; i < enc.Crew.Count; i++)
            {
                var person = enc.Crew[i];
                if (person == null) continue;

                // Still on their feet: leave them be.
                CharacterInfo info;
                if (person.AgentId != 0L &&
                    GameBridge.TryGetCharacter(person.AgentId, out info) &&
                    info.IsLiveStaff)
                    continue;

                // ASK BEFORE HIRING. The post is empty as far as this
                // person's own record goes, which is exactly the state
                // that used to hire somebody new every thirty seconds
                // forever.
                var call = Personnel.Decide(livePresent, rule.Personnel,
                                            person.LastHireSeconds > 0.0
                                                ? now - person.LastHireSeconds
                                                : double.MaxValue,
                                            _config.PersonnelHireCooldownSeconds,
                                            enc.CrewHired, budget);

                if (call != StaffCall.Hire)
                {
                    if (call == StaffCall.BudgetSpent && !enc.CrewBudgetTold)
                    {
                        enc.CrewBudgetTold = true;
                        GameBridge.Log(LogLevel.Warn, string.Format(
                            "Encounter #{0} '{1}' has hired {2} crew and none of them stayed. " +
                            "Hiring here has stopped rather than filling the world with people. " +
                            "See /hope staff; this is a bug worth reporting.",
                            enc.Id, enc.RuleName, enc.CrewHired));
                    }
                    continue;
                }

                person.LastHireSeconds = now;

                // Fall down the role's preference list. Our own agents come
                // first because they run our behaviour trees; the vanilla
                // astronaut is last, so a world where our definitions did
                // not load still gets staffed rather than standing empty.
                string agent = person.Agent;
                if (!GameBridge.AgentSpawnable(agent))
                {
                    agent = null;
                    var family = Personnel.AgentsFor(person.Role);
                    for (int a = 0; a < family.Length; a++)
                    {
                        if (!GameBridge.AgentSpawnable(family[a])) continue;
                        agent = family[a];
                        break;
                    }

                    if (agent == null)
                    {
                        if (!_agentWarningLogged)
                        {
                            _agentWarningLogged = true;
                            GameBridge.Log(LogLevel.Error,
                                "NO PERSONNEL CAN SPAWN in this world. The only bot call a " +
                                "mod is allowed to make (SpawnBot) resolves AnimalBot " +
                                "definitions only, so humanoid agents - this mod's and the " +
                                "vanilla Astronaut alike - cannot be created. Nobody will " +
                                "appear at any station until that is worked around. " +
                                "Everything else in the mod is unaffected.");
                        }
                        continue;
                    }

                    if (!_agentFallbackLogged && agent.IndexOf("Hopeless",
                            StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        _agentFallbackLogged = true;
                        GameBridge.Log(LogLevel.Warn,
                            "Falling back to the vanilla astronaut: this mod's own bot " +
                            "definitions did not load. Staff will run vanilla behaviour, " +
                            "will not walk to posts, and CANNOT BE KILLED - the vanilla " +
                            "astronaut is invulnerable, so staffed trading has no teeth.");
                    }

                    person.Agent = agent;
                }

                // Spawn them AT THEIR POST rather than scattered at random.
                // Somebody who appears where their job is looks like they
                // work there even before anything walks anywhere - which
                // matters, because walking is the part that might not work.
                Vector3D post = enc.Position + Personnel.PostOffset(person, forward, up) + up * 2.0;
                Vector3D facing = Vector3D.Normalize(Vector3D.Reject(enc.Position - post, up));
                if (facing.LengthSquared() < 0.0001) facing = forward;

                long id = GameBridge.SpawnPersonnel(person.Agent, post, facing, up, person.Name);
                if (id == 0L) continue;

                person.AgentId = id;
                person.StalledTicks = 0;
                person.WalkAbandoned = false;

                if (!enc.PersonnelIds.Contains(id)) enc.PersonnelIds.Add(id);
                placed++;
                enc.CrewHired++;
                livePresent++;

                // A pilot belongs in the chair, where there is one free.
                if (person.Role == PersonnelRole.Pilot && _config.PersonnelSeatPilots)
                {
                    for (int g = 0; g < enc.GridEntityIds.Count; g++)
                        if (GameBridge.SeatPilot(enc.GridEntityIds[g], id)) break;
                }
            }

            if (placed > 0)
                GameBridge.Log(LogLevel.Info, string.Format(
                    "Encounter #{0} '{1}' staffed: {2} arrived, {3} on the books.",
                    enc.Id, enc.RuleName, placed, enc.Crew.Count));
        }

        // ==============================================================
        //  The staff keeper
        //
        //  Moves people between the posts their role says they should be
        //  working, and rolls them on to the next task when a shift ends.
        //
        //  THE PART THAT MIGHT NOT WORK, stated here rather than buried.
        //  Vanilla bots run Keen's behaviour tree, which feeds the same
        //  movement input this does, every frame, from inside the game
        //  loop. This keeper feeds it every few seconds from outside. It
        //  is entirely possible the tree simply wins and nobody moves.
        //
        //  So the keeper MEASURES. It records the distance to the post on
        //  each tick and compares it with the last one. A person who has
        //  not got closer for PersonnelStallTicks consecutive ticks is
        //  abandoned - the mod stops pushing them, halts them cleanly, and
        //  marks them. /hope staff then says how many were abandoned and
        //  what that means. The task cycle carries on regardless, so even
        //  in the worst case people still change what they are DOING; they
        //  just do it where they are standing.
        // ==============================================================

        private void StaffTick()
        {
            if (_state == null || _state.Active == null) return;
            if (!_config.PersonnelEnabled) return;

            double now = GameBridge.ElapsedSeconds;

            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || enc.Crew == null || enc.Crew.Count == 0) continue;

                if (now - enc.LastStaffTickSeconds < _config.PersonnelTickSeconds) continue;
                enc.LastStaffTickSeconds = now;

                GridInfo gi;
                if (!GameBridge.TryGetGrid(
                        enc.GridEntityIds != null && enc.GridEntityIds.Count > 0
                            ? enc.GridEntityIds[0] : 0L, out gi))
                    continue;

                Vector3D up = GameBridge.GetNaturalGravity(gi.Position);
                up = up.LengthSquared() > 0.0001 ? -Vector3D.Normalize(up) : Vector3D.Up;
                Vector3D forward = Vector3D.Reject(Vector3D.Forward, up);
                if (forward.LengthSquared() < 0.0001) forward = Vector3D.Right;
                forward = Vector3D.Normalize(forward);

                var rule = _config.FindRule(enc.RuleName);
                string factionTag = rule != null ? (rule.Faction ?? "") : "";

                for (int c = 0; c < enc.Crew.Count; c++)
                {
                    var person = enc.Crew[c];
                    if (person == null || person.AgentId == 0L) continue;

                    CharacterInfo info;
                    if (!GameBridge.TryGetCharacter(person.AgentId, out info) || !info.IsLiveStaff)
                    {
                        // Dead or gone. Forget the body; the restaff pass
                        // will hire a replacement into the same role.
                        person.AgentId = 0L;
                        person.Gun = null;
                        continue;
                    }

                    // A shift ends whether or not anybody managed to walk
                    // anywhere, so the world keeps changing even if the
                    // movement half of this feature turns out to be inert.
                    //
                    // Pay for the shift BEFORE planning the next one. Adopt
                    // overwrites LastAction, so after NextTask there is
                    // nothing left to pay for.
                    if (now >= person.TaskEndsAtSeconds)
                    {
                        SettleWork(enc, person);
                        NextTask(enc, person, now);
                    }

                    Vector3D post = enc.Position + Personnel.PostOffset(person, forward, up);
                    ThinkPerson(person, factionTag, info.Position, post, now);
                }
            }
        }

        // ==============================================================
        //  WHAT TO DO NEXT
        //
        //  Until v0.39.0 this was TaskIndex = (TaskIndex + 1) % Length -
        //  a round-robin, and the thing Goap.cs was written to replace.
        //  It is convincing for about ten minutes, because it is the same
        //  ten minutes every time and nothing a player does changes it.
        //
        //  Now the person looks at the site and plans. Nobody wrote "if
        //  the shelf is low then go and fetch stock": fetching is simply
        //  the only action whose effects reach the goal of serving, so a
        //  storekeeper with an empty shelf produces a four-step supply run
        //  and one with a full shelf walks two paces to the counter.
        //
        //  It FALLS BACK. A planner that finds nothing, or a world with
        //  PersonnelPlanning off, drops through to the old cycle. That is
        //  not defensive padding - it is what makes the feature safe to
        //  ship, because the failure mode of a search is "no plan" and the
        //  failure mode of a person with no plan must not be paralysis.
        // ==============================================================

        // Whether the planner ever actually reached a person, said once.
        //
        // No load-time probe can answer this: at load there is no crew, so
        // staff.planning can only prove the SEARCH runs, not that anything
        // adopts what it finds. The gap showed when the question was put
        // plainly - "does GOAP work in game or is it a lie?" - and the
        // honest answer was that the planner was proven and its delivery
        // was not.
        //
        // One line each, the first time each path is taken. Not chat, not
        // per tick: two lines in a session, in the log, where a question
        // about a build gets settled without anybody photographing a
        // screen and typing it back.
        private bool _saidPlannerRan;
        private bool _saidPlannerFellBack;

        /// <summary>
        /// Pay a finished shift into the station it happened at.
        ///
        /// THE RETURN LEG. Station stock has driven the planner since the
        /// planner existed: read the shelf, and an empty one turns into a
        /// supply run without anybody writing a rule for it. What never
        /// existed was the other direction. StockShelf set the planner's own
        /// stock key and wrote nothing anywhere, so the shelf refilled on its
        /// timer whether or not a single person had touched it, and a keeper
        /// could spend an hour at the counter while the shop restocked
        /// exactly as fast as one standing empty.
        ///
        /// WHICH ACTIONS PAY IS DERIVED, not listed. An action moves goods
        /// if its own effects raise the stock key - which is what StockShelf
        /// and HaulOre already declare to the planner, and what anything of
        /// that kind will declare, because that is how it says what it is
        /// for. A list here would be a second place to forget.
        ///
        /// OFFER LINES ONLY. Stocking a shelf fills what the place sells. It
        /// does not deepen the pockets of what it buys.
        ///
        /// Silent and harmless at a site with no station record - a derelict
        /// with a crew is not a shop, and its miner's shift buys nothing.
        /// </summary>
        private void SettleWork(ActiveEncounter enc, PersonRecord person)
        {
            if (enc == null || person == null) return;
            if (person.WorkSettled) return;
            person.WorkSettled = true;

            if (_config == null || _config.PersonnelRestockShare <= 0.0) return;
            if (string.IsNullOrEmpty(person.LastAction)) return;

            double seconds = Personnel.RestockSecondsOf(
                Personnel.FamilyOf(person.Role), person.LastAction,
                _config.PersonnelRestockShare);
            if (seconds <= 0.0) return;

            var record = StationForEncounter(enc.Id);
            if (record == null) return;

            var profile = Economy.FindProfile(_config.EconomyProfiles, record.ProfileName);
            if (profile == null || profile.Lines == null) return;

            int moved = 0;
            for (int i = 0; i < profile.Lines.Count; i++)
            {
                var line = profile.Lines[i];
                if (line == null || string.IsNullOrEmpty(line.Item)) continue;
                if (line.Side != StoreSide.Offer) continue;

                var state = record.Find(line.Item, line.Side);
                if (state == null) continue;

                int before = state.Amount;
                Economy.Restock(line, state, seconds);
                if (state.Amount != before) moved++;
            }

            if (moved > 0 && _config.VerboseLogging)
                GameBridge.Log(LogLevel.Debug, string.Format(
                    "{0} finished '{1}' and restocked {2} line(s) at '{3}'.",
                    person.Name, person.LastAction, moved, record.Label));
        }

        private void NextTask(ActiveEncounter enc, PersonRecord person, double now)
        {
            if (_config != null && _config.PersonnelPlanning)
            {
                var action = Personnel.PlanNext(person, SiteState(enc, person));
                if (action != null)
                {
                    Personnel.Adopt(person, action, now, _rng);
                    SendAnimation(person, person.PlannedAnimation);

                    if (!_saidPlannerRan)
                    {
                        _saidPlannerRan = true;
                        GameBridge.Log(LogLevel.Info, string.Format(
                            "The planner is driving the crew: '{0}' ({1}) took " +
                            "'{2}' - {3}. Said once per session; /hope staff " +
                            "shows what everyone is on.",
                            person.Name, Personnel.FamilyOf(person.Role),
                            action.Name, person.PlannedLabel));
                    }
                    return;
                }

                if (!_saidPlannerFellBack)
                {
                    _saidPlannerFellBack = true;
                    GameBridge.Log(LogLevel.Warn, string.Format(
                        "The planner found nothing for '{0}' ({1}) and that " +
                        "person dropped to the old task cycle. Said once per " +
                        "session. If this is the only planner line in the log, " +
                        "nobody is being planned for.",
                        person.Name, Personnel.FamilyOf(person.Role)));
                }
            }

            // No plan, or planning switched off. The old cycle, unchanged -
            // except that a held clip has to be RELEASED on the way out.
            // Without that a shopkeeper whose plan ran out keeps working an
            // empty counter for the rest of the save.
            person.PlannedLabel = "";
            person.PlannedAnimation = null;
            SendAnimation(person, null);
            Personnel.Advance(person, now, _rng);
        }

        /// <summary>
        /// Move a person to the animation they should be playing.
        ///
        /// The latch is the whole reason this is not one line. This keeper
        /// runs every few seconds, and re-triggering a looping state
        /// RESTARTS it - a walk cycle would never get past its first frame.
        /// And leaving a clip is not the reverse of starting one: a layered
        /// clip holds its pose until told to stop, while a body clip finds
        /// its own way back. Animation.Next knows which is which.
        /// </summary>
        private void SendAnimation(PersonRecord person, string wanted)
        {
            if (person == null || person.AgentId == 0L) return;

            // Both layers are decided together - see Animation.Plan. They
            // are still SENT separately, because they are separate state
            // machines. What they must not do is DECIDE separately, or the
            // planner's next task quietly lowers a rifle somebody is firing.
            var plan = Animation.Plan(person.PlayingAnimation, person.PlayingWeapon,
                                      wanted, person.WeaponInCombat);
            ApplyAnimation(person, plan.Body, false);
            ApplyAnimation(person, plan.Weapon, true);
        }

        private void ApplyAnimation(PersonRecord person, AnimDecision decision, bool weapon)
        {
            switch (decision.Action)
            {
                case AnimAction.Play:
                case AnimAction.Stop:
                    GameBridge.PlayCharacterAnimation(person.AgentId, decision.Trigger);
                    break;

                case AnimAction.Clear:
                    break;                      // the clip has already ended

                default:
                    return;                     // None: leave the latch alone
            }

            if (weapon) person.PlayingWeapon = decision.Latch;
            else person.PlayingAnimation = decision.Latch;
        }

        /// <summary>
        /// What is true at a site, in the terms the planner reads.
        ///
        /// Deliberately small. Every key here is something a PLAYER can
        /// change - empty the shelves, turn up, turn up armed, hurt
        /// somebody - because a planner reacting only to state the player
        /// cannot touch is an expensive way to shuffle labels.
        /// </summary>
        private WorldState SiteState(ActiveEncounter enc, PersonRecord person)
        {
            var w = new WorldState();
            if (enc == null) return w;

            // Stock, 0-100, as the fullest line on the shelf. A station
            // whose best-stocked item is nearly gone is a station that
            // needs restocking whatever else it still has.
            int stock = 0;
            var station = StationForEncounter(enc.Id);
            if (station != null && station.Lines != null)
            {
                int best = 0, cap = 0;
                for (int i = 0; i < station.Lines.Count; i++)
                {
                    var line = station.Lines[i];
                    if (line == null || line.Side != StoreSide.Offer) continue;
                    if (line.Amount > best) best = line.Amount;
                    cap += line.Amount;
                }
                stock = best > 0 ? 100 : 0;
                if (cap == 0) stock = 0;
            }
            else
            {
                // Not a trading site. Its people are not short of anything,
                // so the shelf reads full rather than empty - otherwise
                // every guard on a derelict plans a supply run.
                stock = 100;
            }
            w.Set(Personnel.KeyStock, stock);

            // Who is about, and whether anybody should be worried.
            double nearest = double.MaxValue;
            bool armed = false;
            int heat = 0;

            long who;
            if (GameBridge.SenseSite(enc.Position, 300.0, out who, out nearest, out armed)
                && who != 0L && _config.Crime.Enabled)
            {
                heat = Crime.Heat(_state.Crime, _config.Crime, who,
                                  GameBridge.ElapsedSeconds);
            }

            w.SetFlag(Personnel.KeyPlayerHere, nearest < 120.0);
            w.SetFlag(Personnel.KeyThreat,
                      armed || heat >= _config.Crime.HuntThreshold);

            // Somebody on the payroll is hurt. This is what makes a medic
            // stop doing rounds and go and treat them, and it is real
            // state rather than a die roll.
            bool hurt = false;
            if (enc.Crew != null)
            {
                for (int i = 0; i < enc.Crew.Count; i++)
                {
                    var other = enc.Crew[i];
                    if (other == null || other.AgentId == 0L) continue;
                    if (other.LastHealth < 0.75) { hurt = true; break; }
                }
            }
            w.SetFlag(Personnel.KeyHurt, hurt);

            // Where they are starting from, so a plan that begins with a
            // walk only appears when a walk is actually needed.
            w.SetFlag(Personnel.KeyAtPost,
                      person != null && person.LastDistanceToPost > 0.0 &&
                      person.LastDistanceToPost <= _config.PersonnelArriveMetres);

            // WHAT THIS PERSON HAS ALREADY DONE.
            //
            // Everything above is OBSERVED, and observation is where this
            // method stops. The six keys the planner's own actions set -
            // carrying, served, checked, tended, secure, safe - are not
            // things the director can see, and for a long time nothing
            // supplied them at all. False on every replan meant no goal was
            // ever satisfied, which meant the cheapest plan for the cheapest
            // goal won every tick, forever.
            //
            // Memory goes in LAST on purpose, and refuses to touch anything
            // in Personnel.ObservedKeys, so the order here cannot be read as
            // a precedence bug: what the world says always wins.
            if (person != null)
                Personnel.RememberLastAction(w, Personnel.FamilyOf(person.Role),
                                             person.LastAction, person.LastActionDoneAt,
                                             GameBridge.ElapsedSeconds,
                                             _config.PersonnelMemorySeconds);

            return w;
        }

        /// <summary>
        /// Give every line at this station its regional price, once.
        ///
        /// WHERE THE IMPURE HALF STOPS. Deciding what a region IS needs the
        /// game - it is the nearest planet, or a cube of empty space when
        /// there is no planet near. Deciding what a region DOES is a hash
        /// and some arithmetic, and that lives in Economy.Regional where a
        /// harness can reach it.
        ///
        /// Computed once per line and then stored. It never changes, it is
        /// read on every price query, and the number a player reads off a
        /// screen has to be the number the till charges - storing it makes
        /// those the same by construction.
        /// </summary>
        private void PriceRegion(StationRecord record, EconomyProfile profile)
        {
            if (record == null || profile == null || profile.Lines == null) return;
            if (_state == null) return;

            double spread = _config != null ? _config.RegionalPriceSpread : 0.0;

            // Drawn once, then kept. See SchedulerState.PriceSeed for why it
            // cannot come from the roll counter or the session seed.
            if (_state.PriceSeed == 0 && spread > 0.0)
            {
                _state.PriceSeed = unchecked((int)_rng.NextUInt());
                if (_state.PriceSeed == 0) _state.PriceSeed = 1;   // 0 means unset
            }

            if (string.IsNullOrEmpty(record.RegionKey))
                record.RegionKey = RegionKeyFor(RecordPosition(record));

            for (int i = 0; i < profile.Lines.Count; i++)
            {
                var line = profile.Lines[i];
                if (line == null || string.IsNullOrEmpty(line.Item)) continue;

                var state = record.Find(line.Item, line.Side);
                if (state == null) continue;

                state.PriceMultiplier = Regional.Multiplier(
                    _state.PriceSeed, record.RegionKey, line.Item, spread);
            }
        }

        /// <summary>Where a station record actually is, encounter or foreign
        /// store. Zero when neither can be found, which prices it as deep
        /// space at the origin rather than throwing.</summary>
        private Vector3D RecordPosition(StationRecord record)
        {
            if (record == null) return Vector3D.Zero;

            if (record.EncounterId != 0L)
            {
                var enc = FindEncounter(record.EncounterId);
                if (enc != null) return enc.Position;
            }

            Vector3D at; string name;
            if (record.GridEntityId != 0L &&
                GameBridge.TryGetGridInfo(record.GridEntityId, out at, out name))
                return at;

            return Vector3D.Zero;
        }

        /// <summary>
        /// Which market this position trades in.
        ///
        /// A planet and everything in orbit around it is ONE economy, which
        /// is why the reach is a multiple of the radius rather than a flat
        /// distance - a station over a gas giant and a station over a moon
        /// should not be forced into the same market by a number that suits
        /// neither. Failing that, a cube of empty space.
        /// </summary>
        private string RegionKeyFor(Vector3D at)
        {
            double reach = _config != null ? _config.RegionPlanetReach : 3.0;
            double cell = _config != null ? _config.RegionCellMetres : 500000.0;

            try
            {
                var planets = GameBridge.GetPlanets();
                if (planets != null)
                {
                    double bestSq = double.MaxValue;
                    string best = null;

                    for (int i = 0; i < planets.Count; i++)
                    {
                        var pl = planets[i];
                        if (!pl.IsValid) continue;

                        double limit = pl.MaxRadius * reach;
                        double dSq = Vector3D.DistanceSquared(pl.Center, at);
                        if (dSq > limit * limit || dSq >= bestSq) continue;

                        bestSq = dSq;

                        // Named by the planet's ENTITY as well as its name.
                        // Two procedurally generated worlds can share a name
                        // and they are not the same market.
                        best = "planet:" + pl.EntityId.ToString(Inv) +
                               ":" + (pl.Name ?? "");
                    }

                    if (best != null) return best;
                }
            }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "RegionKeyFor fell back to deep space: " + e.Message);
            }

            return Regional.DeepSpaceKey(at, cell);
        }

        // ==============================================================
        //  THE SHOPFRONT
        //
        //  Two kinds of shop, one sign. A player's grid that has been
        //  opened with /hope shop, or one of this mod's own stations. They
        //  hold their listings in different places and neither is going to
        //  move, so the sign asks both and draws whichever answered.
        //
        //  Every number on it is live. Nothing here is authored except the
        //  owner's one line, and even that is read fresh off the block, so
        //  a sign cannot advertise a price that is no longer being charged.
        // ==============================================================

        private void DrawSign(PanelBlock panel)
        {
            var spec = SignFor(panel);

            GameBridge.WriteSignPanel(panel.EntityId,
                Panels.Render(spec == null ? "SHOPFRONT"
                                           : Fit(spec.ShopName, Panels.DefaultWidth),
                              Sign.Render(spec, Panels.DefaultWidth),
                              Panels.DefaultWidth, Panels.DefaultLines),
                spec);
        }

        private static string Fit(string s, int width)
        {
            if (string.IsNullOrEmpty(s)) return "SHOPFRONT";
            s = s.ToUpperInvariant();
            return s.Length <= width ? s : s.Substring(0, width);
        }

        /// <summary>What this grid is selling, or null when it is not a shop.</summary>
        private SignSpec SignFor(PanelBlock panel)
        {
            if (_state == null) return null;

            var cfg = _config.Currency;
            string ticker = cfg != null ? cfg.Ticker : "HOPE";

            // ---- a player's shop -------------------------------------
            var shop = _state.Ledger != null ? _state.Ledger.FindShop(panel.GridEntityId) : null;
            if (shop != null)
            {
                var spec = new SignSpec
                {
                    ShopName = string.IsNullOrEmpty(shop.Name) ? "A shop" : shop.Name,
                    Tagline = GameBridge.ReadSignTagline(panel.EntityId),
                    Faction = shop.Faction ?? "",
                    Ticker = ticker,
                    Open = shop.Open,
                    ClosedBecause = "The owner has shut this one. /hope shops finds others.",
                    IsStation = false
                };

                if (shop.Listings != null)
                {
                    for (int i = 0; i < shop.Listings.Count; i++)
                    {
                        var l = shop.Listings[i];
                        if (l == null || string.IsNullOrEmpty(l.Item)) continue;

                        spec.Lines.Add(new SignLine
                        {
                            Item = l.Item,
                            Selling = l.Selling,
                            Price = l.Price,
                            // A player shop sells out of its own cargo, and
                            // what is in somebody's containers is not the
                            // sign's business to count. Negative reads as
                            // "not counted" rather than as "none left".
                            Stock = -1,
                            Lean = ""
                        });
                    }
                }
                return spec;
            }

            // ---- one of ours ------------------------------------------
            var record = StationForGrid(panel.GridEntityId);
            if (record == null) return null;

            var profile = Economy.FindProfile(_config.EconomyProfiles, record.ProfileName);
            if (profile == null) return null;

            var station = new SignSpec
            {
                ShopName = record.Label,
                Tagline = GameBridge.ReadSignTagline(panel.EntityId),
                Faction = FactionOfStation(record),
                Ticker = ticker,
                Open = true,
                IsStation = true
            };

            // A station with nobody behind the counter says so, because the
            // till will refuse anyway and a sign that advertises a shut shop
            // is worse than no sign.
            var enc = record.EncounterId != 0L ? FindEncounter(record.EncounterId) : null;
            if (enc != null && !StationIsStaffed(enc))
            {
                station.Open = false;
                station.ClosedBecause = "Nobody is behind the counter. Another will be along.";
                return station;
            }

            for (int i = 0; i < profile.Lines.Count; i++)
            {
                var line = profile.Lines[i];
                if (line == null || string.IsNullOrEmpty(line.Item)) continue;

                var st = record.Find(line.Item, line.Side);
                if (st == null) continue;

                station.Lines.Add(new SignLine
                {
                    Item = line.Item,
                    Selling = line.Side == StoreSide.Offer,
                    Price = st.PricePerUnit,
                    Stock = line.Side == StoreSide.Offer ? st.Amount : -1,

                    // WHY THE SIGN IS WORTH BUILDING. Prices differ by
                    // market now, and a price on its own is only a bargain
                    // next to a price somewhere else. This is the line that
                    // makes a trade route findable from a cockpit.
                    Lean = Regional.Describe(st.PriceMultiplier)
                });
            }

            return station;
        }

        /// <summary>A station record by the grid it stands on, or null.</summary>
        private StationRecord StationForGrid(long gridEntityId)
        {
            if (_state == null || _state.Stations == null || gridEntityId == 0L) return null;

            for (int i = 0; i < _state.Stations.Count; i++)
            {
                var r = _state.Stations[i];
                if (r == null) continue;
                if (r.GridEntityId == gridEntityId) return r;

                // A station's store block and its sign can be on different
                // grids of the same encounter - a docked module, a second
                // platform - so the encounter's own grid list is the wider
                // question and is asked second.
                if (r.EncounterId == 0L) continue;
                var enc = FindEncounter(r.EncounterId);
                if (enc == null || enc.GridEntityIds == null) continue;
                for (int g = 0; g < enc.GridEntityIds.Count; g++)
                    if (enc.GridEntityIds[g] == gridEntityId) return r;
            }
            return null;
        }


        // ==============================================================
        //  The network - every market at once
        //
        // A sign says what ONE counter charges. It cannot say whether that
        // is a good price, because a price is only good next to another
        // one. Regional offsets gave every place its own number; this is
        // what turns those numbers into somewhere to fly.
        //
        // QUOTES ARE GATHERED, NOT STORED. Nothing here is written to the
        // save. The stations and shops already hold their own prices, and
        // a second copy would be a second thing to keep true. The cost is
        // one pass over a handful of records when somebody asks.
        // ==============================================================

        /// <summary>
        /// Every price this player could act on, from stations and player
        /// shops alike. A negative reach means no limit.
        /// </summary>
        private List<Sign.MarketQuote> GatherQuotes(Vector3D at, bool located, double reach)
        {
            var quotes = new List<Sign.MarketQuote>();
            if (_state == null) return quotes;

            // ---- NPC stations ----
            if (_state.Stations != null)
            {
                for (int i = 0; i < _state.Stations.Count; i++)
                {
                    var r = _state.Stations[i];
                    if (r == null || r.Lines == null) continue;

                    double dist = located ? Vector3D.Distance(r.Position, at) : -1.0;
                    if (located && reach > 0.0 && dist > reach) continue;

                    string place = r.IsForeign ? (r.ProfileName ?? "outpost") : r.RuleName;

                    for (int j = 0; j < r.Lines.Count; j++)
                    {
                        var l = r.Lines[j];
                        if (l == null || l.PricePerUnit <= 0) continue;

                        quotes.Add(new Sign.MarketQuote
                        {
                            Place = place,
                            Metres = dist,
                            Item = l.Item,
                            Selling = l.Side == StoreSide.Offer,
                            Price = l.PricePerUnit,
                            Stock = l.Amount
                        });
                    }
                }
            }

            // ---- player shops ----
            //
            // A shut shop is not a quote. Its prices are still in the save
            // and would happily top the board, and the player who flew
            // there would find a closed counter and conclude the board
            // lies.
            if (_state.Ledger != null && _state.Ledger.Shops != null)
            {
                for (int i = 0; i < _state.Ledger.Shops.Count; i++)
                {
                    var sh = _state.Ledger.Shops[i];
                    if (sh == null || !sh.Open || sh.Listings == null) continue;

                    Vector3D spos; string sname;
                    if (!GameBridge.TryGetGridInfo(sh.GridEntityId, out spos, out sname)) continue;

                    double dist = located ? Vector3D.Distance(spos, at) : -1.0;
                    if (located && reach > 0.0 && dist > reach) continue;

                    for (int j = 0; j < sh.Listings.Count; j++)
                    {
                        var l = sh.Listings[j];
                        if (l == null || l.Price <= 0) continue;

                        // A selling listing's stock is whatever is in the
                        // crates. Asking the grid is the only honest
                        // answer, and an unloaded grid answers -1, which
                        // RankRoutes reads as "not counted" rather than
                        // "none" - it will still rank it, and say so.
                        int stock = l.Selling
                            ? GameBridge.GetGridStock(sh.GridEntityId, l.Item)
                            : l.Wanted;

                        quotes.Add(new Sign.MarketQuote
                        {
                            Place = sh.Name,
                            Metres = dist,
                            Item = l.Item,
                            Selling = l.Selling,
                            Price = l.Price,
                            Stock = stock
                        });
                    }
                }
            }

            return quotes;
        }

        /// <summary>/hope deals - the best runs from what this player can see.</summary>
        public string DescribeDeals(PlayerInfo caller)
        {
            var cfg = _config.Currency;

            Vector3D at;
            bool located = GameBridge.TryGetPlayerPosition(caller.IdentityId, out at);

            var quotes = GatherQuotes(at, located, -1.0);
            if (quotes.Count == 0)
                return "Nothing is quoting a price yet. /hope market lists the stations.";

            var routes = Sign.RankRoutes(quotes, 6);

            var sb = new StringBuilder();
            sb.AppendLine("Best runs from " + CountPlaces(quotes) + " market(s), " +
                          quotes.Count + " quote(s).");
            sb.AppendLine(Sign.RenderRoutes(routes, cfg.Ticker, 58));

            if (!located)
                sb.AppendLine("");
            if (!located)
                sb.AppendLine("Distances are hidden because you are not in the world yet.");

            return sb.ToString().TrimEnd();
        }

        private static int CountPlaces(List<Sign.MarketQuote> quotes)
        {
            var seen = new List<string>();
            for (int i = 0; i < quotes.Count; i++)
                if (!seen.Contains(quotes[i].Place)) seen.Add(quotes[i].Place);
            return seen.Count;
        }

        private string FactionOfStation(StationRecord record)
        {
            if (record == null || record.EncounterId == 0L) return "";
            var rule = _config.FindRule(record.RuleName);
            return rule != null ? (rule.Faction ?? "") : "";
        }

        /// <summary>The station record for an encounter, or null.</summary>
        private StationRecord StationForEncounter(long encounterId)
        {
            if (_state == null || _state.Stations == null) return null;
            for (int i = 0; i < _state.Stations.Count; i++)
            {
                var r = _state.Stations[i];
                if (r != null && r.EncounterId == encounterId) return r;
            }
            return null;
        }

        // ==============================================================
        //  ONE PERSON, ONE TICK
        //
        //  Everything up to v0.37.0 gave people a POST and pushed them at
        //  it. That is a station with staff in it, which is already worth
        //  having, and it is also the reason a raid on a station was a
        //  raid on furniture: the dockhands kept walking to their marks
        //  while somebody ground the wall down behind them.
        //
        //  This is the same decision machine the ships and rovers use.
        //  The role picks a behaviour profile, the profile plus what the
        //  person can see picks a state, and the state picks what the
        //  body does. A dockhand and a soldier run identical code and
        //  behave completely differently, which is the entire point of
        //  having profiles rather than special cases.
        //
        //  The gun is deliberately drawn LATE - on entering Engage, not
        //  at spawn. A station full of people already holding rifles
        //  reads as a war zone before anything has happened, and it also
        //  means a player who never starts anything never sees one.
        // ==============================================================

        private void ThinkPerson(PersonRecord person, string factionTag,
                                 Vector3D here, Vector3D post, double now)
        {
            if (person == null) return;

            // The master switch. Off restores exactly what v0.37.0 did -
            // everybody walks to their mark and nobody notices anything -
            // which is worth keeping reachable as the first thing to try
            // when something odd happens at a station.
            if (!_config.BehaviourEnabled)
            {
                WalkPerson(person, post, false);
                return;
            }

            var profile = Behaviour.ForPersonnel(person.Role);
            if (profile == null) return;

            var sense = new BehaviourSense
            {
                Roll = _rng.NextDouble(),
                StateAge = now - person.StateSince,
                HasHome = true,
                ToHome = Vector3D.Zero
            };

            long targetId;
            Vector3D targetAt;
            if (!GameBridge.SensePerson(person.AgentId, factionTag, profile.AlertRange,
                                        sense, out targetId, out targetAt))
                return;

            // Damage since the last tick. Being shot is the single loudest
            // signal a person receives and it must survive one tick even
            // if the shooter has already stepped out of sight.
            if (sense.HullFraction < person.LastHealth - 0.001)
            {
                sense.RecentlyDamaged = true;
                person.AttackedAt = now;
                if (targetId != 0L) person.Attacker = targetId;
            }
            else
            {
                sense.RecentlyDamaged = now - person.AttackedAt <= 6.0;
            }
            person.LastHealth = sense.HullFraction;

            // Their post is home. HomeRange is what makes a guard chase a
            // thief across the pad and then come back rather than pursue
            // them to the horizon.
            Vector3D toPost = post - here;
            sense.HomeRange = toPost.Length();
            sense.ToHome = sense.HomeRange > 0.01 ? toPost / sense.HomeRange : Vector3D.Zero;

            if (sense.PlayerIdentity != 0L && _config.Crime.Enabled)
            {
                sense.PlayerHeat = Crime.Heat(_state.Crime, _config.Crime,
                                              sense.PlayerIdentity, now);
            }

            var decision = Behaviour.Decide(profile, person.State, sense);
            if (decision == null) return;

            if (decision.State != person.State)
            {
                person.State = decision.State;
                person.StateSince = now;
            }
            person.Doing = decision.Reason ?? "";

            // THE SEND-OFF, before the ordinary switch, because while it is
            // running it owns this person. It refuses to start during a
            // fight and refuses outright for anybody carrying a weapon, so
            // this cannot take a guard off their post - see SendOff.
            if (SendOffTick(person, sense, here, now)) return;

            switch (person.State)
            {
                case BehaviourState.Engage:
                    Fight(person, targetId, targetAt, now);
                    break;

                case BehaviourState.Investigate:
                    StandDown(person);
                    if (targetId != 0L) WalkPerson(person, targetAt, false);
                    break;

                case BehaviourState.Flee:
                case BehaviourState.Return:
                    StandDown(person);
                    // Away from whoever it is, and towards the post when
                    // that is not the same direction - a post BEHIND the
                    // threat is how you get an NPC that flees straight into
                    // the person it is fleeing.
                    WalkPerson(person, here + Retreat(sense) * 60.0, true);
                    break;

                case BehaviourState.Hide:
                    StandDown(person);
                    GameBridge.HaltCharacter(person.AgentId);
                    break;

                default:
                    StandDown(person);
                    WalkPerson(person, post, false);
                    break;
            }
        }

        /// <summary>
        /// The dockworker who has had enough of you.
        ///
        /// Returns true while the episode owns this person, in which case
        /// the ordinary behaviour switch is skipped for the tick.
        ///
        /// All the deciding is in SendOff, which is pure and has a harness
        /// on it. This is the half that cannot be: reading the standing off
        /// the sense the bridge already fills, finding a door, and doing as
        /// it is told.
        /// </summary>
        private bool SendOffTick(PersonRecord person, BehaviourSense sense,
                                 Vector3D here, double now)
        {
            if (_config == null || !_config.PersonnelSendOff) return false;
            if (person == null || person.AgentId == 0L) return false;

            var cfg = new SendOffSettings();
            cfg.Enabled = true;
            cfg.Chance = _config.PersonnelSendOffChance;
            cfg.NoticeMetres = _config.PersonnelSendOffMetres;
            cfg.GestureSeconds = _config.PersonnelSendOffSeconds;
            cfg.DoorMetres = 3.0;
            cfg.LeaveTimeoutSeconds = 25.0;

            // Zero means "use the number that already decides whether this
            // station will trade with you", which is the point: a player
            // told to leave is exactly the player who gets this, and there
            // is no second threshold to keep in step.
            cfg.AngryAtOrBelow = _config.PersonnelSendOffStanding != 0
                ? _config.PersonnelSendOffStanding
                : (_config.Crime != null ? _config.Crime.TradeRefusalReputation : -700);

            var s = new SendOffSense();
            s.Visitor = sense.PlayerIdentity;
            s.Distance = sense.PlayerRange;
            s.Standing = sense.PlayerStanding;
            s.Armed = Personnel.IsArmedRole(person.Role);
            s.Busy = person.State == BehaviourState.Engage ||
                     person.State == BehaviourState.Flee ||
                     sense.RecentlyDamaged;
            s.Now = now;
            s.DistanceToDoor = person.SendOffDoor != 0L
                ? Vector3D.Distance(here, person.SendOffDoorAt)
                : -1.0;

            SendOffState next;
            var order = SendOff.Next(cfg, person.SendOff, s, _rng.NextDouble(), out next);
            person.SendOff = next;

            if (order.Step == SendOffStep.None)
            {
                person.SendOffDoor = 0L;
                person.SendOffDoorAt = Vector3D.Zero;
                return false;
            }

            if (order.Step == SendOffStep.Gesturing)
            {
                // Pick the door now, while they are standing still, so the
                // sphere query happens once per episode. A site with no door
                // is a real answer and leaves them walking off instead.
                if (person.SendOffDoor == 0L)
                {
                    Vector3D at;
                    person.SendOffDoor = GameBridge.NearestDoor(here, 60.0, out at);
                    person.SendOffDoorAt = at;
                }
                GameBridge.HaltCharacter(person.AgentId);
            }

            SendAnimation(person, order.Animation);
            if (!string.IsNullOrEmpty(order.Doing)) person.Doing = order.Doing;

            if (order.Leaving)
            {
                // Note there is no walk CLIP here. WalkCustom is an in-place
                // cycle for somebody standing at a post; a character the game
                // is actually moving is already animated by vanilla's own
                // locomotion, and putting a body clip over it would fight it.
                // Releasing the gesture is the whole animation job.
                Vector3D to = person.SendOffDoor != 0L
                    ? person.SendOffDoorAt
                    : here + Retreat(sense) * 30.0;
                WalkPerson(person, to, true);
            }

            if (order.ShutDoor && person.SendOffDoor != 0L)
                GameBridge.CloseDoor(person.SendOffDoor);

            return order.Owns;
        }

        /// <summary>
        /// Shoot at somebody, or stand there aiming at them, whichever the
        /// gunnery brain decides.
        ///
        /// A role with no gun profile still ENTERS Engage - a dockhand who
        /// has decided the situation is a fight is a dockhand who stops
        /// stacking crates - it simply has nothing to do about it. That is
        /// the honest outcome and it beats arming everyone.
        /// </summary>
        private void Fight(PersonRecord person, long targetId, Vector3D targetAt, double now)
        {
            if (!_config.NpcCombatEnabled) return;

            var behaviour = Behaviour.ForPersonnel(person.Role);
            var gunProfile = behaviour == null ? null : NpcGun.For(behaviour.Name);
            if (gunProfile == null) return;

            if (targetId == 0L)
            {
                StandDown(person);
                return;
            }

            if (person.Gun == null) person.Gun = new GunState();

            // Draw on entering the fight, not at spawn.
            if (person.Gun.Weapon.Length == 0)
            {
                person.Gun.Weapon = GameBridge.EquipNpcWeapon(
                    person.AgentId, gunProfile.Weapons, gunProfile.Magazines);

                if (person.Gun.Weapon.Length == 0)
                {
                    // No weapon in this world, or they could not draw.
                    // Say so once and stop trying, rather than attempting
                    // an equip every tick for the life of the encounter.
                    person.Gun.Weapon = "-";
                    person.Doing = "wants to fight and has nothing to fight with";
                    return;
                }

                person.Gun.Magazines = gunProfile.Magazines;
            }

            if (person.Gun.Weapon == "-") return;

            // Ammunition is read back from the game rather than tracked
            // here, so a player who loots a guard's magazines actually
            // takes their reloads away.
            int rounds, mags; float perRound;
            if (GameBridge.NpcWeaponState(person.AgentId, out rounds, out mags, out perRound))
            {
                person.Gun.Ammo = rounds;
                person.Gun.Magazines = mags;
            }

            Vector3D muzzle = GameBridge.NpcMuzzle(person.AgentId);
            Vector3D aimAt = GameBridge.AimPointOn(targetId);
            if (aimAt == Vector3D.Zero) aimAt = targetAt;

            Vector3D line = aimAt - muzzle;
            double range = line.Length();

            var gunSense = new GunSense
            {
                TargetId = targetId,
                Range = range,
                ToTarget = range > 0.01 ? line / range : Vector3D.Zero,
                HasLineOfSight = GameBridge.NpcLineOfSight(person.AgentId, targetId,
                                                          muzzle, aimAt),
                Moving = false,
                Now = now,
                Roll = _rng.NextDouble()
            };

            var order = NpcGun.Decide(gunProfile, person.Gun, gunSense);
            if (order.Aim) GameBridge.NpcAimAt(person.AgentId, aimAt);

            person.Doing = order.Reason;

            // WHAT THE RIFLE LOOKS LIKE IT IS DOING.
            //
            // The gunnery brain has run a three-state weapon cycle since
            // the day it was written and none of it was visible: an armed
            // guard tracked, fired and reloaded in the pose of somebody
            // waiting for a bus. These clips are on a weapon layer, so the
            // legs stay free for whatever the planner has the person
            // doing. Only sent on a CHANGE - re-triggering a looping
            // state every tick restarts it, and a firing pose that never
            // gets past frame one is not a firing pose.
            // The weapon layer has its OWN latch. It plays at the same time
            // as whatever the planner is doing - that is the point of a
            // layer - so sharing one latch would have each forgetting the
            // other and re-firing every tick.
            //
            // And from here until StandDown, this layer is CLAIMED. The
            // planner also puts weapon clips on it - low ready on post,
            // looking a rifle over on a quiet shift - and without the claim
            // the next planned task would drop the muzzle of somebody who is
            // mid-burst. A fight outranks a job.
            string pose = Animation.ForGun(order.Fire, order.Aim, true);
            if (pose != null)
            {
                person.WeaponInCombat = true;
                if (pose != person.PlayingWeapon)
                {
                    person.PlayingWeapon = pose;
                    GameBridge.PlayCharacterAnimation(person.AgentId, pose);
                }
            }

            // The gunnery brain only decides WHEN. Actually putting a
            // magazine in is the game's job and it does not happen on its
            // own: without this the brain counts down through magazines it
            // thinks it has while the real weapon sits on zero, and every
            // armed NPC fires one magazine and then stands there for ever.
            if (order.Reload) GameBridge.NpcReloadWeapon(person.AgentId);

            if (!order.Fire) return;

            Vector3D shotAt = NpcGun.Deflect(muzzle, aimAt, order.SpreadRadians,
                                             _rng.NextDouble(), _rng.NextDouble());

            Vector3D hitAt;
            GameBridge.NpcFireShot(person.AgentId, shotAt,
                                   order.DamageFactor * _config.NpcWeaponDamageMultiplier,
                                   out hitAt);

            _roundsFired++;

            // The shot has been drawn on THIS machine. Everybody else
            // needs telling, or a player on a dedicated server takes
            // damage from nothing at all.
            if (GameBridge.AnyPlayerNear(muzzle, GameBridge.ShotBroadcastRange))
                Net.SendShot(person.AgentId, muzzle, hitAt);
        }

        /// <summary>
        /// Which way to run. Away from the threat, biased towards the post
        /// when that is not itself towards the threat.
        /// </summary>
        private static Vector3D Retreat(BehaviourSense sense)
        {
            Vector3D away = sense.ToPlayer.LengthSquared() > 0.0001
                ? -Vector3D.Normalize(sense.ToPlayer)
                : Vector3D.Zero;

            if (sense.HasHome && sense.ToHome.LengthSquared() > 0.0001)
            {
                Vector3D home = Vector3D.Normalize(sense.ToHome);
                if (home.Dot(away) > 0.0) away = Vector3D.Normalize(away + home);
            }

            if (away.LengthSquared() < 0.0001) away = Vector3D.Forward;
            return away;
        }

        /// <summary>
        /// Put the gun away. Called on every state that is not a fight, so
        /// a shopkeeper who drew a pistol during a robbery is not still
        /// holding it an hour later.
        ///
        /// And give the weapon LAYER back, which is a separate thing and was
        /// missing: stowing the rifle left the aiming pose latched, so the
        /// character went back to work still shouldered around a weapon that
        /// was no longer in their hands. Handing it back through
        /// SendAnimation means the planner's own clip is re-established in
        /// the same pass - and if the planner has nothing on that layer, the
        /// stop trigger goes out instead. Both are Animation.Plan's job.
        /// </summary>
        private void StandDown(PersonRecord person)
        {
            if (person == null) return;

            if (person.WeaponInCombat)
            {
                person.WeaponInCombat = false;
                SendAnimation(person, person.PlannedAnimation);
            }

            if (person.Gun == null) return;
            if (person.Gun.Weapon.Length == 0 || person.Gun.Weapon == "-") return;

            GameBridge.StowNpcWeapon(person.AgentId);
            person.Gun.Weapon = "";
            person.Gun.BurstFired = 0;
            person.Gun.TargetId = 0L;
        }

        /// <summary>
        /// The walk half, unchanged from v0.28.0 except that it is now
        /// called with a destination rather than always with the post.
        ///
        /// The stall detector stays exactly as it was. Keen's own bot
        /// behaviour tree also feeds MoveAndRotate, every frame, from
        /// inside the game loop, and which input wins is not something
        /// that can be settled by reading the API. So this MEASURES: a
        /// person who has not got closer for PersonnelStallTicks ticks is
        /// abandoned, halted cleanly and marked, and /hope staff says how
        /// many. A feature that might not work should say so.
        /// </summary>
        private void WalkPerson(PersonRecord person, Vector3D destination, bool run)
        {
            if (!_config.PersonnelWalk || person.WalkAbandoned) return;
            if (!destination.IsValid()) return;

            double remaining = GameBridge.WalkTowards(
                person.AgentId, destination, _config.PersonnelArriveMetres, run);

            if (remaining < 0.0) { person.AgentId = 0L; return; }
            if (remaining <= _config.PersonnelArriveMetres)
            {
                person.StalledTicks = 0;
                person.LastDistanceToPost = remaining;
                return;
            }

            // Did the last push achieve anything? Half a metre a tick is a
            // low bar deliberately - the question is whether the input has
            // ANY effect, not whether it is efficient.
            bool progressed = person.LastDistanceToPost <= 0.0
                           || remaining < person.LastDistanceToPost - 0.5;

            person.StalledTicks = progressed ? 0 : person.StalledTicks + 1;
            person.LastDistanceToPost = remaining;

            if (person.StalledTicks >= _config.PersonnelStallTicks)
            {
                person.WalkAbandoned = true;
                GameBridge.HaltCharacter(person.AgentId);
                _walkAbandoned++;

                GameBridge.Log(LogLevel.Debug, string.Format(
                    "{0} would not walk after {1} tries - the vanilla behaviour " +
                    "is holding them. Left standing.",
                    person.Name, person.StalledTicks));
            }
        }

        /// <summary>Rounds this mod's people have fired, for /hope staff.</summary>
        private int _roundsFired;

        /// <summary>Vehicles whose drive direction had to be corrected.</summary>
        private int _driveFlipped;

        /// <summary>
        /// How many people this mod has given up trying to walk, ever.
        /// Printed by /hope staff, because a feature that does not work
        /// should say so rather than be discovered.
        /// </summary>
        private int _walkAbandoned;

        /// <summary>
        /// How many of this mod's people can see a point.
        ///
        /// Every live encounter's staff is considered, not just the nearest
        /// station's - a patrol parked outside is a witness too, and the
        /// crime model should not care which payroll somebody is on.
        /// </summary>
        private int WitnessesAt(Vector3D point)
        {
            if (_state == null || _state.Active == null) return 0;

            double radius = _config.Crime.WitnessRadiusMetres;
            if (radius <= 0.0 || _config.Crime.WitnessMultiplier <= 0.0) return 0;

            // Plain head count, exactly as v0.27.0 did it.
            if (!_config.PersonnelRoleWitnesses)
            {
                int seen = 0;
                for (int i = 0; i < _state.Active.Count; i++)
                {
                    var enc = _state.Active[i];
                    if (enc == null || enc.PersonnelIds == null || enc.PersonnelIds.Count == 0)
                        continue;

                    seen += GameBridge.CountPersonnelNear(enc.PersonnelIds, point, radius);
                    if (seen >= _config.Crime.MaxWitnesses) return _config.Crime.MaxWitnesses;
                }
                return seen;
            }

            // Weighted by role instead, which asks a different question:
            // not how many people saw you, but how much it mattered that
            // THOSE people saw you. A soldier is worth two civilians. A
            // dealer is worth nothing, so a syndicate post is the one place
            // where robbery is free - which is the whole reason roles were
            // worth building.
            //
            // Costs a lookup per person, and runs on a CRIME rather than on
            // a tick, so the cost lands on whoever caused it.
            double r2 = radius * radius;
            double weight = 0.0;

            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || enc.Crew == null || enc.Crew.Count == 0) continue;

                for (int c = 0; c < enc.Crew.Count; c++)
                {
                    var person = enc.Crew[c];
                    if (person == null || person.AgentId == 0L) continue;

                    CharacterInfo info;
                    if (!GameBridge.TryGetCharacter(person.AgentId, out info)) continue;
                    if (!info.IsLiveStaff) continue;
                    if (Vector3D.DistanceSquared(info.Position, point) > r2) continue;

                    weight += Personnel.Of(person.Role).WitnessWeight;
                }
            }

            int witnesses = (int)Math.Round(weight);
            if (witnesses > _config.Crime.MaxWitnesses) witnesses = _config.Crime.MaxWitnesses;
            return witnesses < 0 ? 0 : witnesses;
        }

        /// <summary>
        /// Whether a station has anybody who can serve a counter.
        ///
        /// The sharpest thing roles do: kill a shopkeeper and the shop shuts
        /// until somebody replaces them. Three deliberate softenings, because
        /// the hard version of this would be miserable to play against:
        ///
        ///     a rule that asks for NO staff is always open. This must never
        ///     close a shop that was never staffed to begin with, which is
        ///     every station in every save made before this version.
        ///
        ///     a grace period after the last trader dies, so a restaff
        ///     landing a tick late does not shut a counter a player is
        ///     standing at.
        ///
        ///     and the whole hook is one config flag away from off.
        /// </summary>
        public bool StationIsStaffed(ActiveEncounter enc)
        {
            if (enc == null) return true;
            if (!_config.PersonnelStaffedTrading) return true;

            var rule = _config.FindRule(enc.RuleName);
            if (rule == null || rule.Personnel <= 0) return true;
            if (enc.Crew == null || enc.Crew.Count == 0) return true;

            double now = GameBridge.ElapsedSeconds;

            for (int i = 0; i < enc.Crew.Count; i++)
            {
                var person = enc.Crew[i];
                if (person == null || person.AgentId == 0L) continue;
                if (!Personnel.Of(person.Role).Trades) continue;

                CharacterInfo info;
                if (GameBridge.TryGetCharacter(person.AgentId, out info) && info.IsLiveStaff)
                {
                    enc.LastStaffedAtSeconds = now;
                    return true;
                }
            }

            // Nobody at the counter. Open anyway if it was staffed recently,
            // or if this is the first time anyone has ever asked.
            if (enc.LastStaffedAtSeconds <= 0.0)
            {
                enc.LastStaffedAtSeconds = now;
                return true;
            }

            return now - enc.LastStaffedAtSeconds < _config.PersonnelTradeGraceSeconds;
        }


        // ==============================================================
        //  Telling a player the mod is here
        //
        //  Every system in this mod was invisible from inside the game. A
        //  currency, a trade network, a crime model and a job board, all
        //  documented in three files a player never opens, and mentioned
        //  nowhere they actually look. A world could run for hours and
        //  read as nothing but the occasional passing ship.
        //
        //  ONE line, ONCE per player, remembered across reloads. That is
        //  the whole feature, and the restraint is the point: the fix for
        //  invisible must not be nagging.
        // ==============================================================

        private double _lastGreetCheckSeconds = double.NegativeInfinity;

        private bool _mesBlacklistApplied;

        /// <summary>
        /// Apply MES's blacklist once, on a tick rather than at init.
        ///
        /// THE ORDER IS THE WHOLE REASON THIS IS NOT DONE WITH THE IMPORT.
        /// Space Engineers runs every component's LoadData, then every
        /// component's BeforeStart, and MES broadcasts its API from ITS
        /// BeforeStart. Which component's BeforeStart runs first is not
        /// something either mod controls, so at import time the API may
        /// simply not have arrived - and an empty blacklist reads exactly
        /// like a blacklist with nothing on it.
        ///
        /// By the first ticks it has arrived or MES is not installed, and
        /// both of those are answerable.
        /// </summary>
        private void ApplyMesBlacklistOnce(double now)
        {
            if (_mesBlacklistApplied) return;
            if (now < MesBlacklistDelaySeconds) return;

            _mesBlacklistApplied = true;

            int dropped = DropMesBlacklisted();
            if (dropped > 0) RefreshContentGates();
        }

        /// <summary>Long enough for MES's BeforeStart to have run, short
        /// enough that a banned group has not had a chance to spawn.</summary>
        private const double MesBlacklistDelaySeconds = 20.0;

        private double _mesSharedAt = double.NegativeInfinity;

        /// <summary>
        /// Ask MES not to tidy away the encounters this mod placed.
        ///
        /// MES manages by OWNERSHIP, not by authorship: its NewGrid task
        /// takes any NPC-owned grid into its ActiveNpcs list, ours
        /// included, and its cleanup pass walks that list. One setting
        /// saves us by default - OnlyCleanNpcsFromMes, true in ConfigBase
        /// and not overridden for the profile our grids land in - and a
        /// server owner may reasonably turn it off. Then CleanupUseDistance
        /// at fifty kilometres applies to our stations and they disappear
        /// with nothing to say why.
        ///
        /// ONCE PER GRID, AND RETRIED. MES registers a new grid on a task
        /// with a sixty-tick trigger, so the call returns false until that
        /// has run. Asking once, immediately after spawning, would fail on
        /// every grid and look like it worked.
        ///
        /// THE SET IS OF GRIDS, NOT ENCOUNTERS. An encounter's grids can
        /// arrive at different times, and a docked module added later is
        /// as exposed as the hull it sits on.
        /// </summary>
        private void ShieldEncountersFromMes(double now)
        {
            if (!GameBridge.MesCanProtect) return;
            if (_state == null || _state.Active == null) return;
            if (now - _mesShieldedAt < MesShieldEverySeconds) return;
            _mesShieldedAt = now;

            int asked = 0, spared = 0;

            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || enc.GridEntityIds == null) continue;

                for (int g = 0; g < enc.GridEntityIds.Count; g++)
                {
                    long id = enc.GridEntityIds[g];
                    if (id == 0L || _mesShielded.Contains(id)) continue;

                    asked++;
                    if (GameBridge.MesProtectFromCleanup(id))
                    {
                        _mesShielded.Add(id);
                        spared++;
                    }
                }
            }

            // A grid that has gone is not worth remembering as protected.
            // Without this the set is the same slow leak the MES grid list
            // used to be, one encounter at a time.
            if (_mesShielded.Count > MesShieldMemory) _mesShielded.Clear();

            if (spared > 0)
                GameBridge.Log(LogLevel.Debug, "MES agreed to leave " + spared + " of " +
                                               asked + " grid(s) alone.");
        }

        private double _mesShieldedAt = double.NegativeInfinity;

        /// <summary>Grids MES has already agreed to spare, so a world with
        /// two hundred encounters does not re-ask two hundred times a
        /// minute for the life of the save.</summary>
        private readonly HashSet<long> _mesShielded = new HashSet<long>();

        /// <summary>
        /// How often to sweep for grids MES has not been asked about yet.
        ///
        /// Slow on purpose. The thing being prevented happens on MES's own
        /// cleanup timer, which is minutes at the fastest, so there is no
        /// benefit to asking more often than a grid can be swept up - and
        /// every pass is a call per unprotected grid.
        /// </summary>
        private const double MesShieldEverySeconds = 30.0;

        /// <summary>A bound on the set above, for the same reason the MES
        /// grid list has one. Losing it costs a repeated request, which
        /// MES answers idempotently.</summary>
        private const int MesShieldMemory = 8192;

        /// <summary>
        /// Tell MES where this mod's stations are, as Known Player
        /// Locations.
        ///
        /// WHY BOTHER. MES decides a great deal from whether somewhere is
        /// inhabited - reinforcements, patrol interest, whether an
        /// encounter treats an area as contested. Without this, a frontier
        /// this mod has covered in outposts looks like empty space to the
        /// other spawner, and the two mods produce two unrelated worlds
        /// overlaid on each other rather than one.
        ///
        /// Re-registered rather than registered once, because the entries
        /// expire - which is deliberate. A station destroyed between passes
        /// simply stops being renewed, so a demolished outpost fades from
        /// MES's map without this mod having to notice it died.
        /// </summary>
        private void ShareStationsWithMes(double now)
        {
            if (_config.Mes == null || !_config.Mes.ShareStationsWithMes) return;
            if (!GameBridge.MesApiReady) return;
            if (_state == null || _state.Stations == null) return;

            // Half the expiry, so an entry is renewed well before it lapses.
            double every = Math.Max(60.0, _config.Mes.ShareMinutes * 30.0);
            if (now - _mesSharedAt < every) return;
            _mesSharedAt = now;

            int shared = 0;
            for (int i = 0; i < _state.Stations.Count; i++)
            {
                var r = _state.Stations[i];
                if (r == null || r.GridEntityId == 0L) continue;

                // Adopted stations are somebody else's grid that we merely
                // trade through. Telling MES they are ours would be
                // claiming ground we did not place.
                if (r.IsForeign) continue;

                GridInfo gi;
                if (!GameBridge.TryGetGrid(r.GridEntityId, out gi)) continue;

                if (GameBridge.MesShareLocation(gi.Position, StationFactionTag(r),
                                                _config.StoreScanRadius > 0.0
                                                    ? Math.Min(_config.StoreScanRadius, 5000.0)
                                                    : 3000.0,
                                                _config.Mes.ShareMinutes))
                    shared++;
            }

            if (shared > 0 && _config.VerboseLogging)
                GameBridge.Log(LogLevel.Debug,
                    shared + " station(s) shared with MES as known locations.");
        }

        /// <summary>The faction tag behind a station record, for MES.</summary>
        private string StationFactionTag(StationRecord record)
        {
            if (record == null) return "";
            var rule = _config.FindRule(record.RuleName);
            return rule == null ? "" : (rule.Faction ?? "");
        }

        private bool _selfTested;

        /// <summary>
        /// Run the API self-test once, a little after the world has settled,
        /// and log the result.
        ///
        /// THIS WAS DOCUMENTED BEFORE IT EXISTED. README, TESTING.txt and the
        /// workshop page all said "on load the mod runs its own API self-test
        /// and logs the result", and all three printed the exact line to
        /// expect. SelfTest() was only ever called by /hope selftest. The
        /// first log ever read back from a live world proved it: one
        /// SelfTest line, immediately after a chat window opened, because a
        /// human had typed the command.
        ///
        /// That is the same class of mistake that got this mod unlisted -
        /// a page describing something the build does not do - and it
        /// survived a check whose whole purpose is to stop exactly that.
        /// DocCheck pinned the NUMBER in the sentence and never asked
        /// whether the sentence was true. Deriving a figure proves the
        /// figure, not the claim around it.
        ///
        /// Fixed by making the claim true rather than by softening it,
        /// because the claim is the useful one: a bug report is worth
        /// having only if the log already contains the answer.
        ///
        /// NOT AT INIT. Probes are written to be honest in any state, but
        /// running them before the world has finished being made would
        /// measure the loading screen. WorldReady already gates this whole
        /// tick, and the delay below is on top of it.
        /// </summary>
        private void SelfTestOnce(double now)
        {
            if (_selfTested) return;
            if (!GameBridge.IsServer) return;
            if (now < SelfTestDelaySeconds) return;

            _selfTested = true;
            GameBridge.SelfTest();   // logs the summary, and names any failures

            // The contract block hooks. Once only - hooking twice would
            // claim a job twice on a single Accept.
            if (!_contractsHooked)
            {
                _contractsHooked = GameBridge.HookContracts(
                    OnContractAccepted,
                    (contractId, identityId) => { },   // HE closes its own; see CloseJobContract
                    OnContractDropped);
            }
        }

        /// <summary>How long after session start the load self-test runs.
        /// Past the world build, past the optional-mod handshakes, and still
        /// inside the first minute somebody is looking at the log.</summary>
        private const double SelfTestDelaySeconds = 60.0;

        private void GreetPlayers()
        {
            if (_config == null || !_config.GreetNewPlayers) return;
            if (_state == null) return;

            double now = GameBridge.ElapsedSeconds;
            if (now - _lastGreetCheckSeconds < 15.0) return;
            _lastGreetCheckSeconds = now;

            // Nothing before the world has settled: a greeting delivered
            // over the loading screen is a greeting nobody reads.
            if (now < _config.GreetDelaySeconds) return;

            if (_state.GreetedIdentities == null)
                _state.GreetedIdentities = new List<long>();
            if (_state.GreetedNames == null)
                _state.GreetedNames = new List<string>();

            var players = GameBridge.GetPlayers(false);
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p.IdentityId == 0L || p.IsBot) continue;

                // BY NAME AS WELL AS BY ID. The id list alone greeted the
                // same three crew members ninety times, because every
                // restaff gives them a new identity and the same name.
                if (Welcome.AlreadySaid(_state.GreetedIdentities,
                                        _state.GreetedNames,
                                        p.IdentityId, p.DisplayName)) continue;

                // A NAMELESS IDENTITY IS NOT A PERSON YET.
                //
                // The first real run of this logged five greetings in the
                // same millisecond, all reading Greeted '' - five distinct
                // identities with a Steam id and no display name. The game
                // reports an empty name for a player before it has settled
                // (the engine's own MultiSeat line in that same log has the
                // same blank), and a world with other spawner mods carries
                // NPC identities that are not bots by the Steam-id test.
                //
                // Greeting them is not harmless: each one is now two
                // notifications, and the identity is marked greeted
                // forever, so a real player caught mid-join would have
                // silently used up their one welcome and never seen it.
                //
                // So skip WITHOUT marking. The next pass is fifteen seconds
                // away, and by then a real person has a name.
                if (string.IsNullOrEmpty(p.DisplayName) ||
                    p.DisplayName == "unknown")
                {
                    if (_config.VerboseLogging)
                        GameBridge.Log(LogLevel.Debug, string.Format(
                            "Identity {0} has no display name yet; greeting deferred.",
                            p.IdentityId));
                    continue;
                }

                Welcome.Remember(_state.GreetedIdentities, _state.GreetedNames,
                                 p.IdentityId, p.DisplayName);

                IntroduceFactions(p);

                // THE MANUAL GOES FIRST, and that ordering is the whole
                // point of it existing. This notification is the only
                // moment the mod is guaranteed to have somebody's
                // attention, and spending it on one feature - the currency -
                // told them about a tenth of the mod and left the rest to
                // be discovered by accident. A player who never reads
                // anything still reads this line.
                Tell(p.IdentityId,
                    "Hopeless Encounters is running. Type " + Manual.OpenCommand +
                    " - it explains the whole mod on one screen. " +
                    "/hope diag if nothing seems to happen, /hope quiet to silence it.",
                    10000, Talk.Welcome);

                Tell(p.IdentityId,
                    "This world also runs " + _config.Currency.Ticker +
                    " - a mined currency. /hope hopecoin to start earning.", 10000, Talk.Welcome);

                GameBridge.Log(LogLevel.Info, string.Format(
                    "Greeted '{0}' - pointed them at {1} and /hope hopecoin.",
                    p.DisplayName, Manual.OpenCommand));
            }
        }

        /// <summary>
        /// Give a player the standing these factions start strangers on.
        ///
        /// WHY THIS IS NEEDED AT ALL. Space Engineers answers "what does
        /// this NPC faction think of a player it has no record of" with
        /// Enemies at -1000 - MyPerGameSettings.DefaultFactionRelationship
        /// and m_defaultFactionReputation, read out of Keen's own IL. That
        /// is the vanilla default and nothing this mod did.
        ///
        /// But this mod refuses to trade below -700, so on a fresh world
        /// every one of its four factions turned a brand new player away
        /// while the manual was telling them to go and trade. The first live
        /// screenshot of the RECORD panel showed it plainly: four factions,
        /// -1000, CLOSED, on a record with nothing on it.
        ///
        /// ONCE, AND ONLY ONCE. This runs off the same greeted-identities
        /// list the welcome does, which is saved, so a player who is later
        /// hated at -1000 for good reasons is never handed a fresh start on
        /// their next login. There is no way to ask the game "is this the
        /// default or did they earn it" - the API returns the same number
        /// either way - so the mod has to remember, and it does.
        /// </summary>
        private void IntroduceFactions(PlayerInfo player)
        {
            if (player.IdentityId == 0L) return;

            for (int i = 0; i < _config.ModFactions.Count; i++)
            {
                var f = _config.ModFactions[i];
                if (f == null || string.IsNullOrEmpty(f.Tag)) continue;

                int now = GameBridge.GetReputation(player.IdentityId, f.Tag);

                // Never move somebody who is already better off than the
                // starting point. A world where the wardens already like
                // this player is a world where something gave them that,
                // and it was not this function.
                if (now >= f.StartingReputation) continue;

                if (!GameBridge.SetReputation(player.IdentityId, f.Tag, f.StartingReputation))
                    continue;

                GameBridge.Log(LogLevel.Info, string.Format(
                    "{0} starts '{1}' at {2} rather than the game's default of {3}.",
                    f.Tag, player.DisplayName, f.StartingReputation, now));
            }
        }

        /// <summary>
        /// Walk the live encounters and top up anybody's missing staff.
        ///
        /// Cheap: only encounters whose RULE asks for people are considered
        /// at all, and StaffEncounter returns immediately when the ones it
        /// has are still alive.
        /// </summary>
        private void RestaffEncounters()
        {
            if (_state == null || _state.Active == null) return;

            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null) continue;

                var rule = _config.FindRule(enc.RuleName);
                if (rule == null || rule.Personnel <= 0) continue;

                // Nobody near enough for the game to have streamed a bot in.
                // The spawn would fail anyway; this just stops asking.
                if (_config.PersonnelStaffRange > 0.0 &&
                    GameBridge.DistanceToNearestPlayer(enc.Position) >
                        _config.PersonnelStaffRange)
                    continue;

                StaffEncounter(enc, rule);
            }
        }

        // ==============================================================
        //  Content pack import
        //
        //  Reads spawn groups written for Modular Encounters Systems and
        //  turns the ones it understands into this mod's own rules, so a
        //  pack's content works in a world with no MES installed.
        //
        //  What it does NOT do is reimplement MES. A pack's behaviour
        //  files, manipulation profiles and spawn-condition profiles are
        //  not read; the grids come across, the AI does not. Every
        //  conversion records what it ignored and /hope mes prints it.
        //
        //  Runs once, at load. Imported rules are transient - they are
        //  never written into the config file, because they belong to the
        //  pack rather than to this mod, and a pack the player uninstalls
        //  should take its rules with it.
        // ==============================================================

        private readonly List<MesConversion> _mesReport = new List<MesConversion>();
        private int _mesImported;
        private int _mesProfiles;
        private bool _mesFrameworkPresent;

        private void RunMesImport()
        {
            _mesReport.Clear();
            _mesImported = 0;

            if (_config.Mes == null) return;

            // WHO SHOULD BE SPAWNING THE PACKS?
            //
            // The import exists so a pack works with NO MES installed. When
            // MES IS installed, both frameworks read the same spawn groups
            // and both spawn them - a live world showed roughly double the
            // pack traffic, and until now the mod's answer was a warning
            // telling the player to go and edit the config themselves.
            //
            // It decides for itself now. The stand-in stands down.
            _mesFrameworkPresent = GameBridge.MesInstalled;

            if (!MesLink.ShouldImport(_config.Mes.ImportWhen, _config.Mes.Enabled,
                                      _mesFrameworkPresent))
            {
                GameBridge.Log(LogLevel.Info, MesLink.ExplainImport(
                    _config.Mes.ImportWhen, _config.Mes.Enabled, _mesFrameworkPresent));
                return;
            }

            var groups = new List<MesGroup>();
            var details = GameBridge.GetSpawnGroupDetails();

            for (int i = 0; i < details.Count; i++)
            {
                if (!MesImport.IsMesGroup(details[i].Description)) continue;

                groups.Add(new MesGroup
                {
                    Subtype = details[i].Subtype,
                    Description = details[i].Description,
                    Prefabs = GameBridge.GetPrefabsInGroup(details[i].Subtype),
                    Frequency = details[i].Frequency,
                    IsPirate = details[i].IsPirate,
                    Speed = details[i].Speed,
                    Behaviour = details[i].Behaviour ?? ""
                });
            }

            if (groups.Count == 0) return;

            // The pack's behaviour and autopilot profiles, so an import
            // can fly at the speeds and altitudes it was written for
            // rather than at this mod's guesses.
            var profiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (_config.Mes.ReadBehaviours)
            {
                var found = GameBridge.GetBehaviourProfiles();
                for (int i = 0; i < found.Count; i++)
                {
                    if (string.IsNullOrEmpty(found[i].Subtype)) continue;
                    profiles[found[i].Subtype] = found[i].Description ?? "";
                }
                _mesProfiles = profiles.Count;
            }

            var converted = MesImport.ConvertAll(groups, _config.Mes, profiles);
            _mesReport.AddRange(converted);

            for (int i = 0; i < converted.Count; i++)
            {
                var conv = converted[i];
                if (conv.Rule == null) continue;

                // Never shadow one of this mod's own rules, or a config
                // the player has tuned by hand starts losing to a pack.
                if (_config.FindRule(conv.Rule.Name) != null)
                {
                    conv.Rule = null;
                    conv.Skipped = "a rule of that name already exists";
                    continue;
                }

                _config.Rules.Add(conv.Rule);
                _mesImported++;
            }

            // Sanitize the newcomers rather than trusting them: they were
            // written for a different framework and can carry combinations
            // this one refuses, such as a station that also drives.
            if (_mesImported > 0)
            {
                _config.Sanitize();
            PushWeaponSettings();

                // Sanitize resets ContentAvailable to true for every rule,
                // and the content scan that would correct that already ran
                // inside LoadConfig - before these rules existed. Without
                // this, an imported rule whose prefabs are not actually in
                // the world stays selectable and fails at spawn time, once
                // per attempt, forever.
                RefreshContentGates();

                GameBridge.Log(LogLevel.Info, string.Format(
                    "Content packs: {0} spawn group(s) found, {1} imported as rules.",
                    groups.Count, _mesImported));

                int downgraded = 0, ignoredTags = 0;
                for (int i = 0; i < converted.Count; i++)
                {
                    downgraded += converted[i].Downgraded.Count;
                    ignoredTags += converted[i].Ignored.Count;
                }

                GameBridge.Log(LogLevel.Info, string.Format(
                    "  {0} downgrade(s) and {1} unsupported tag reference(s). " +
                    "This imports a pack's SPAWN GROUPS only - not its behaviour, " +
                    "manipulation or spawn-condition profiles. Run /hope mes for the " +
                    "full account.", downgraded, ignoredTags));
            }

            // Reaching here with MES installed means somebody chose
            // ImportWhen=Always. That is a legitimate choice - more traffic
            // is a thing people want - but it is not the default and it
            // should never be a surprise.
            if (_mesFrameworkPresent && _mesImported > 0)
            {
                GameBridge.Log(LogLevel.Warn, MesLink.ExplainImport(
                    _config.Mes.ImportWhen, _config.Mes.Enabled, _mesFrameworkPresent));
            }
        }

        /// <summary>
        /// Drop imported rules whose spawn group a server owner banned on
        /// MES's side.
        ///
        /// Somebody who blacklisted a group in MES meant they did not want
        /// it in their world - not that they did not want MES to be the one
        /// spawning it. Importing it here would be a way round their own
        /// setting, arrived at by accident.
        /// </summary>
        private int DropMesBlacklisted()
        {
            if (_config.Mes == null || !_config.Mes.RespectMesBlacklist) return 0;

            var banned = GameBridge.MesSpawnGroupBlacklist();
            if (banned.Count == 0) return 0;

            int dropped = 0;
            for (int i = _config.Rules.Count - 1; i >= 0; i--)
            {
                var rule = _config.Rules[i];
                if (rule == null) continue;

                string group = MesLink.GroupBehind(rule.Name, _config.Mes.NamePrefix);
                if (group == null) continue;

                if (MesLink.BlacklistedByMes(group, banned, true))
                {
                    _config.Rules.RemoveAt(i);
                    dropped++;
                }
            }

            if (dropped > 0)
                GameBridge.Log(LogLevel.Info, dropped + " imported rule(s) dropped because " +
                                              "their spawn group is blacklisted in MES.");
            return dropped;
        }

        /// <summary>The import, explained. /hope mes.</summary>
        public string DescribeMesImport()
        {
            var sb = new StringBuilder();

            if (_config.Mes == null || !_config.Mes.Enabled)
                return "Content pack import is switched off (<Mes><Enabled>false).";

            if (_mesReport.Count == 0)
                return "No content-pack spawn groups found in this world. Nothing to import.";

            sb.AppendLine(string.Format(
                "{0} content-pack group(s) seen, {1} imported.",
                _mesReport.Count, _mesImported));
            sb.AppendLine();

            sb.AppendLine("WHAT THIS IMPORTS: a pack's spawn groups - its hulls, owners,");
            sb.AppendLine("environment and pacing - plus the FLIGHT ENVELOPE off its autopilot");
            sb.AppendLine("profiles, so imports move at the speeds and altitudes the pack was");
            sb.AppendLine("written for. WHAT IT DOES NOT: the behaviour's actual AI - target");
            sb.AppendLine("selection, manoeuvring, triggers, weapon handling - nor manipulation");
            sb.AppendLine("or spawn-condition profiles. Imported content flies on THIS mod's");
            sb.AppendLine("autopilot, at the pack's numbers.");
            if (_mesProfiles > 0)
                sb.AppendLine(_mesProfiles + " behaviour/autopilot profile(s) were readable.");
            sb.AppendLine();

            if (_mesFrameworkPresent)
            {
                sb.AppendLine("!! Modular Encounters Systems is also installed, so these");
                sb.AppendLine("   groups can spawn twice - once through each. Set");
                sb.AppendLine("   <Mes><Enabled>false</Enabled></Mes> to leave them to MES.");
                sb.AppendLine();

                // WHAT THE HANDSHAKE ACTUALLY GOT. "MES is installed" and
                // "MES answered" are different states, and a world can sit
                // in the first for a whole session - on a client, its API
                // is never broadcast at all, because MES sends it server
                // side only. Saying so here is the difference between a
                // player reporting a bug and a player understanding what
                // they are looking at.
                if (!GameBridge.MesApiReady)
                {
                    sb.AppendLine("   Its API has not answered. On a client that is normal:");
                    sb.AppendLine("   MES broadcasts server side only.");
                }
                else
                {
                    sb.AppendLine("   Its API answered. " + GameBridge.MesGridCount +
                                  " grid(s) of its own are known and left alone.");
                    sb.AppendLine(GameBridge.MesCanProtect
                        ? "   It will also spare this mod's encounters from its cleanup."
                        : "   It did NOT offer the cleanup exemption. If its own setting");
                    if (!GameBridge.MesCanProtect)
                        sb.AppendLine("   OnlyCleanNpcsFromMes is off, it may despawn our stations.");
                }
                sb.AppendLine();
            }

            // ---- prefab health ----------------------------------------
            //
            // The question people actually have is "will this pack work",
            // and importing its spawn groups only answers half of it. The
            // other half is whether the HULLS still load, which has nothing
            // to do with this mod: a prefab whose blocks were removed from
            // the game, or which came from a block mod that is gone, loads
            // hollow or not at all. No amount of our own AI fixes that.
            //
            // So the report says which it is, per pack rule.

            int missing = 0, hollow = 0, healthy = 0;
            var sick = new List<string>();

            for (int i = 0; i < _mesReport.Count; i++)
            {
                var c = _mesReport[i];
                if (c.Rule == null) continue;

                for (int pf = 0; pf < c.Rule.Prefabs.Count; pf++)
                {
                    string name = c.Rule.Prefabs[pf].Name;

                    GameBridge.PrefabFacts facts;
                    if (!GameBridge.TryGetPrefabFacts(name, out facts))
                    {
                        missing++;
                        if (sick.Count < 10)
                            sick.Add("  MISSING  " + name + "  (" + c.Rule.Name + ")");
                        continue;
                    }

                    // A handful of blocks is not a ship. Something that
                    // small in a content pack is almost always a hull that
                    // loaded after the game dropped the blocks it could not
                    // resolve - which looks like an import bug and is not.
                    if (facts.BlockCount < 10)
                    {
                        hollow++;
                        if (sick.Count < 10)
                            sick.Add("  HOLLOW   " + name + "  " + facts.BlockCount +
                                     " block(s)  (" + c.Rule.Name + ")");
                        continue;
                    }
                    healthy++;
                }
            }

            sb.AppendLine(string.Format(
                "Hull health: {0} load properly, {1} load nearly empty, {2} do not load at all.",
                healthy, hollow, missing));

            if (missing > 0 || hollow > 0)
            {
                sb.AppendLine("A hull that is missing or nearly empty is the PACK being out of");
                sb.AppendLine("date with the game, not this import. Nothing here can repair one -");
                sb.AppendLine("a rule whose hulls are all missing is switched off automatically.");
                for (int i = 0; i < sick.Count; i++) sb.AppendLine(sick[i]);
            }
            sb.AppendLine();

            int shown = 0;
            for (int i = 0; i < _mesReport.Count && shown < 20; i++)
            {
                var c = _mesReport[i];
                if (c.Rule == null) continue;
                shown++;

                sb.AppendLine("  " + c.Rule.Name);
                if (c.Honoured.Count > 0)
                    sb.AppendLine("      read    " + string.Join("; ", c.Honoured.ToArray()));
                for (int d = 0; d < c.Downgraded.Count; d++)
                    sb.AppendLine("      NOTE    " + c.Downgraded[d]);
                if (c.Ignored.Count > 0)
                    sb.AppendLine("      ignored " + string.Join(", ", c.Ignored.ToArray()));
            }

            int skipped = 0;
            for (int i = 0; i < _mesReport.Count; i++) if (_mesReport[i].Rule == null) skipped++;

            if (skipped > 0)
            {
                sb.AppendLine();
                sb.AppendLine(skipped + " group(s) were NOT imported:");

                int listed = 0;
                for (int i = 0; i < _mesReport.Count && listed < 12; i++)
                {
                    if (_mesReport[i].Rule != null) continue;
                    listed++;
                    sb.AppendLine("  " + _mesReport[i].Subtype + " - " + _mesReport[i].Skipped);
                }
            }

            return sb.ToString().TrimEnd();
        }

        /// <summary>How many walking NPCs this mod currently has out.</summary>
        private int PersonnelCount()
        {
            if (_state == null || _state.Active == null) return 0;

            int n = 0;
            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || enc.PersonnelIds == null) continue;
                n += GameBridge.CountPersonnelNear(enc.PersonnelIds, enc.Position, 500.0);
            }
            return n;
        }

        public bool IsSyndicateTag(string tag)
        {
            return !string.IsNullOrEmpty(tag) &&
                   Crime.SameFaction(tag, _config.SyndicateTag);
        }

        /// <summary>
        /// Create the mod's own NPC factions.
        ///
        /// Without owners the trade network cannot be wronged. Every
        /// station and hauler used to spawn unowned, which was invisible
        /// until the first time somebody asked who they had just robbed.
        /// </summary>
        private void EnsureFactions()
        {
            if (_config.ModFactions == null) return;

            int made = 0;
            for (int i = 0; i < _config.ModFactions.Count; i++)
            {
                var f = _config.ModFactions[i];
                if (f == null || string.IsNullOrEmpty(f.Tag)) continue;

                if (GameBridge.EnsureNpcFaction(f.Tag, f.Name, f.Description)) made++;
            }

            if (made > 0)
                GameBridge.Log(LogLevel.Info, made + " of " + _config.ModFactions.Count +
                    " mod faction(s) present. Syndicate: " +
                    (string.IsNullOrEmpty(_config.SyndicateTag) ? "none" : _config.SyndicateTag));
        }

        /// <summary>
        /// Fill a freshly spawned hauler's holds from the economy profile it
        /// would have been carrying.
        ///
        /// The vanilla cargo ship prefabs carry a roll of canvas and some
        /// turret ammo. A trade convoy with nothing aboard is scenery: there
        /// is no reason to intercept it, nothing to lose when it is lost,
        /// and nothing for the crime system to be about. So the mod loads
        /// them itself, and what it loads is what the manifest says was
        /// stolen if somebody takes it.
        /// </summary>
        private void LoadHauler(ActiveEncounter enc, EncounterRule rule)
        {
            if (rule == null || !rule.IsCargoRun) return;
            if (enc.GridEntityIds == null || enc.GridEntityIds.Count == 0) return;

            var profile = Economy.FindProfile(_config.EconomyProfiles, rule.EconomyProfile);
            if (profile == null)
                profile = Economy.FindProfile(_config.EconomyProfiles, _config.DefaultStoreProfile);
            if (profile == null || profile.Lines.Count == 0) return;

            // Two or three lines from the Offer side - the things a station
            // sells are the things a hauler carries between them.
            int loaded = 0, lines = 0;
            for (int i = 0; i < profile.Lines.Count && lines < 3; i++)
            {
                var line = profile.Lines[i];
                if (line == null || line.Side != StoreSide.Offer) continue;

                // A fraction of a station's stock, not a station's worth.
                int want = (int)(line.TargetAmount * 0.06);
                if (want < 20) want = 20;
                if (want > 4000) want = 4000;

                int put = GameBridge.LoadManifest(enc.GridEntityIds, line.Item, want);
                if (put <= 0) continue;

                loaded += put;
                lines++;
            }

            if (loaded > 0 && _config.VerboseLogging)
                GameBridge.Log(LogLevel.Info, string.Format(
                    "Loaded hauler #{0} '{1}' with {2} unit(s) across {3} line(s).",
                    enc.Id, rule.Name, loaded, lines));
        }

        /// <summary>
        /// Refresh the list of grids whose holds are worth watching, and
        /// snapshot them. Called when the active set changes.
        /// </summary>
        private void RefreshWatchlist()
        {
            if (!_config.Crime.Enabled) return;

            _watched.Clear();

            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || enc.GridEntityIds == null) continue;

                var rule = _config.FindRule(enc.RuleName);
                if (rule == null || string.IsNullOrEmpty(rule.Faction)) continue;

                // Only things that carry goods. A watchtower has no holds
                // worth diffing and walking it every five seconds is waste.
                if (!rule.IsCargoRun && !rule.IsStation) continue;

                for (int g = 0; g < enc.GridEntityIds.Count; g++)
                    if (!_watched.Contains(enc.GridEntityIds[g])) _watched.Add(enc.GridEntityIds[g]);
            }

            // Forget snapshots for grids that are no longer watched, or the
            // dictionary grows for the life of the world.
            var stale = new List<long>();
            foreach (var pair in _manifests)
                if (!_watched.Contains(pair.Key)) stale.Add(pair.Key);
            for (int i = 0; i < stale.Count; i++) _manifests.Remove(stale[i]);
        }

        /// <summary>
        /// Compare every watched hold against what was there last time. A
        /// hold that got lighter with a player standing next to it was
        /// robbed by that player.
        ///
        /// There is no "somebody took an item" event in the API, so the
        /// difference IS the evidence. The honest limitation is the
        /// attribution: with two players at the same wreck the nearer one
        /// gets the charge. That is the same answer a witness would give.
        /// </summary>
        private void PollForTheft()
        {
            var crime = _config.Crime;
            if (!crime.Enabled) return;

            double now = GameBridge.ElapsedSeconds;

            for (int i = 0; i < _watched.Count; i++)
            {
                long gridId = _watched[i];

                var seen = GameBridge.GetGridManifest(gridId);

                // null means unreadable, which is an unloaded grid, not an
                // emptied one. Keep the old snapshot and say nothing - this
                // is the same distinction that the stock-capacity bug got
                // wrong, and getting it wrong here would charge a player
                // with theft every time they flew out of range.
                if (seen == null) continue;

                Dictionary<string, int> before;
                if (!_manifests.TryGetValue(gridId, out before) || before == null)
                {
                    _manifests[gridId] = seen;
                    continue;
                }

                _manifests[gridId] = seen;

                string victim = GameBridge.GetGridFactionTag(gridId);
                if (string.IsNullOrEmpty(victim)) continue;

                Vector3D where;
                string gridName;
                if (!GameBridge.TryGetGridInfo(gridId, out where, out gridName)) continue;

                long thief = 0L;
                string thiefName = "";

                foreach (var pair in before)
                {
                    int nowHas;
                    seen.TryGetValue(pair.Key, out nowHas);

                    int lost = pair.Value - nowHas;
                    if (lost <= 0) continue;

                    // Only look for somebody once, and only if something
                    // actually went missing.
                    if (thief == 0L)
                    {
                        thief = GameBridge.NearestPlayerIdentity(where, TheftAttributionRange,
                                                                 out thiefName);
                        if (thief == 0L) break;   // nobody there: it was the game, not a person
                    }

                    Crime.AddContraband(_state.Crime, crime, thief, thiefName,
                                        pair.Key, lost, victim, now);

                    int cost = Crime.Record(_state.Crime, crime, thief, thiefName,
                                            OffenceKind.Theft, victim,
                                            lost + "x " + pair.Key + " off " + gridName, now,
                                            WitnessesAt(where));

                    if (cost != 0) ApplyReputation(thief, victim, cost, "theft");
                }
            }
        }

        /// <summary>Handle a grind report from the damage system.</summary>
        private void OnTheftReport(GameBridge.TheftReport report)
        {
            var crime = _config.Crime;
            if (!crime.Enabled) return;
            if (report.IdentityId == 0L || string.IsNullOrEmpty(report.Victim)) return;

            // Only OUR grids. Grinding a vanilla wreck is between the player
            // and whoever left it there.
            if (!IsOurGrid(report.GridEntityId)) return;

            double now = GameBridge.ElapsedSeconds;

            int cost = Crime.Record(_state.Crime, crime, report.IdentityId, report.PlayerName,
                                    OffenceKind.Vandalism, report.Victim,
                                    "grinding", now, WitnessesAt(report.Position));

            if (cost != 0) ApplyReputation(report.IdentityId, report.Victim, cost, "vandalism");
        }

        private bool IsOurGrid(long gridEntityId)
        {
            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || enc.GridEntityIds == null) continue;
                for (int g = 0; g < enc.GridEntityIds.Count; g++)
                    if (enc.GridEntityIds[g] == gridEntityId) return true;
            }
            return false;
        }

        /// <summary>
        /// Push a reputation change into the game's own faction standing,
        /// and tell the player why.
        ///
        /// The game's number, not a private one: it is what vanilla turrets,
        /// vanilla stations and the faction screen already read, so a
        /// reputation earned here is felt everywhere.
        /// </summary>
        private void ApplyReputation(long identityId, string factionTag, int delta, string because)
        {
            if (identityId == 0L || string.IsNullOrEmpty(factionTag) || delta == 0) return;

            // Both books, always, and only here. The game's reputation is
            // what opens and closes doors; the mod's own tally is what
            // /hope record can explain. Moving one without the other is how
            // a rap sheet starts lying about who is angry.
            var sheet = Crime.SheetFor(_state.Crime, identityId, "");
            if (sheet != null) Crime.NoteStanding(sheet, factionTag, delta);

            int after = GameBridge.AddReputation(identityId, factionTag, delta);

            // A reputation tick is chatter, not news. It was previously
            // an unconditional popup, and because ApplyLawfulReputation
            // loops over three faction tags, one act of fencing produced
            // three of them.
            //
            // When a batch is open the line is collected instead of shown,
            // and the caller renders one summary at the end. That is a
            // summary rather than a suppression: the player still learns
            // everything that moved.
            if (_repBatch != null)
            {
                _repBatch.Add(factionTag, delta, because);
            }
            else
            {
                Tell(identityId, string.Format("{0} {1:+#;-#;0} ({2}). Standing now {3}.",
                                               factionTag, delta, because, after),
                     Notice.Chatter, 5000, Talk.Reputation);
            }

            if (_config.VerboseLogging)
                GameBridge.Log(LogLevel.Info, string.Format(
                    "Reputation {0} {1:+#;-#;0} with {2} for {3}; now {4}.",
                    identityId, delta, factionTag, because, after));
        }

        /// <summary>
        /// Reputation with every lawful faction moves together when you
        /// deal with the syndicate. Fencing is not a crime against one
        /// shipping line - it is a crime against the idea of shipping.
        /// </summary>
        private void ApplyLawfulReputation(long identityId, int delta, string because)
        {
            // THE FAN-OUT THAT CAUSED THE COMPLAINT.
            //
            // Three lawful tags, one popup each, for a single action. The
            // reputation changes are all correct and all still happen -
            // what changes is that the player is told once.
            var tags = _config.LawfulTags;
            _repBatch = new ReputationBatch();
            try
            {
                for (int i = 0; i < tags.Count; i++)
                    ApplyReputation(identityId, tags[i], delta, because);

                string line = _repBatch.Render();
                if (line != null) Tell(identityId, line, Notice.Chatter, 5000, Talk.Reputation);
            }
            finally
            {
                // Must be cleared even if a reputation call throws, or
                // every later notification in the session would be
                // collected into a batch nobody ever renders - silence
                // that would look exactly like the mod having died.
                _repBatch = null;
            }
        }

        /// <summary>Open when reputation notices are being collected into
        /// one line instead of shown individually. Null the rest of the
        /// time.</summary>
        private ReputationBatch _repBatch;

        /// <summary>
        /// The multiplier on a station's list price for this player, now.
        /// Two things move it.
        ///
        /// RANK: what you are to them. This is the top of the reputation
        /// scale finally doing something - before it existed, standing only
        /// ever closed doors and never opened one, which made it a
        /// punishment meter rather than a thing worth climbing.
        ///
        /// WAR: what is happening to their routes. A faction with enemies
        /// cannot move goods safely, so its goods cost more and it pays
        /// more for what it needs. This is the only point where the faction
        /// wars and the economy are in the same world rather than running
        /// beside each other.
        /// </summary>
        private double StationPriceFactor(long identityId, StationRecord station, bool buying)
        {
            var crime = _config.Crime;
            if (!crime.Enabled || station == null || string.IsNullOrEmpty(station.Faction))
                return 1.0;

            int rep = GameBridge.GetReputation(identityId, station.Faction);
            double f = Crime.PriceFactor(crime, rep, buying);

            if (IsAtWar(station.Faction))
                f *= buying ? crime.WarPriceMultiplier : (1.0 / crime.WarPriceMultiplier);

            return f;
        }

        /// <summary>Whether this faction is actually fighting anybody.</summary>
        private bool IsAtWar(string tag)
        {
            if (string.IsNullOrEmpty(tag) || _config.FactionWars == null) return false;

            for (int i = 0; i < _config.FactionWars.Count; i++)
            {
                var w = _config.FactionWars[i];
                if (w == null) continue;
                if (!Crime.SameFaction(w.TagA, tag) && !Crime.SameFaction(w.TagB, tag)) continue;

                // Declared in the config is not the same as live in the
                // world. A war against a faction this world does not have
                // is not a war, and should not move anybody's prices.
                if (GameBridge.AtWar(w.TagA, w.TagB)) return true;
            }
            return false;
        }

        /// <summary>Whether a faction will deal with this player at all.</summary>
        private bool WillTrade(long identityId, string factionTag, out int standing)
        {
            standing = 0;
            if (string.IsNullOrEmpty(factionTag)) return true;
            if (!_config.Crime.Enabled) return true;

            standing = GameBridge.GetReputation(identityId, factionTag);
            return standing > _config.Crime.TradeRefusalReputation;
        }

        // ---- somebody comes ------------------------------------------

        /// <summary>
        /// Send people after players who have earned it.
        ///
        /// This is what turns the rap sheet from a ledger into a threat.
        /// Before this existed a player could strip every hauler in the
        /// sector and the only thing that changed was a refusal message at
        /// a shop counter.
        ///
        /// The hunters are ordinary encounter rules spawned by name against
        /// a person rather than selected as ambient traffic, which is why
        /// they are all EscortOnly - the world never produces them, only a
        /// record does.
        /// </summary>
        private void CheckBounties()
        {
            var crime = _config.Crime;
            if (!crime.Enabled || crime.MaxHunters <= 0) return;

            double now = GameBridge.ElapsedSeconds;
            if (now - _state.Crime.LastBountySeconds < crime.HuntIntervalSeconds) return;
            _state.Crime.LastBountySeconds = now;

            ReapHunters(now);

            var players = GameBridge.GetPlayers();
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p.IdentityId == 0L) continue;

                int tier;
                int want = Crime.HuntersWarranted(_state.Crime, crime, p.IdentityId, now, out tier);
                if (want <= 0) continue;

                var sheet = _state.Crime.Find(p.IdentityId);
                if (sheet == null) continue;
                if (sheet.HuntersOut >= want) continue;
                if (!Crime.MayHunt(_state.Crime, crime, p.IdentityId, now)) continue;

                // Who is chasing depends on who was wronged. A Deeprock
                // problem is not solved by a Consolidated Haulage patrol,
                // and crossing the syndicate is not a police matter at all.
                string wronged = Crime.MostWronged(_state.Crime, crime, p.IdentityId, now);
                bool syndicateBusiness = IsSyndicateTag(wronged);

                var pool = syndicateBusiness ? crime.SyndicateHunterRules : crime.HunterRules;
                if (pool == null || pool.Count == 0) continue;

                int idx = tier;
                if (idx >= pool.Count) idx = pool.Count - 1;
                if (idx < 0) idx = 0;

                var rule = _config.FindRule(pool[idx]);
                if (rule == null)
                {
                    GameBridge.Log(LogLevel.Warn, "Hunter rule '" + pool[idx] +
                        "' does not exist; nobody is coming. Check HunterRules in the config.");
                    continue;
                }

                var order = new SpawnOrder
                {
                    RuleName = rule.Name,
                    SpawnGroup = rule.SpawnGroup,
                    CandidatePosition = p.Position +
                        RandomDirection() * _rng.Range(rule.MinPlayerDistance,
                                                       rule.MaxPlayerDistance),
                    Environment = rule.Environment,
                    AnchorIdentityId = p.IdentityId,
                    SearchRadius = 300.0
                };

                ExecuteSpawn(order, now);
                _state.RandomState = _rng.State;

                Crime.NoteHunted(_state.Crime, p.IdentityId, now, 1);

                int heat = Crime.Heat(_state.Crime, crime, p.IdentityId, now);
                Tell(p.IdentityId,
                    (syndicateBusiness ? "Collections inbound." : "You are being looked for.") +
                    " (" + wronged + ", heat " + heat + ")", Talk.Law);

                GameBridge.Log(LogLevel.Info, string.Format(
                    "Sent '{0}' after {1} on behalf of {2}; heat {3}, tier {4}.",
                    rule.Name, p.DisplayName, wronged, heat, tier));
            }
        }

        /// <summary>
        /// Stand hunters down when they are dead, expired, or have lost the
        /// trail entirely.
        ///
        /// That last case is what stops death from being an escape. Nothing
        /// on a rap sheet is touched by dying - it is a respawn, not an
        /// exit, and a record that reset would make suicide the cheapest
        /// way to launder a reputation. But the two frigates chasing you
        /// are left orbiting a corpse on the far side of the system, and if
        /// they stayed on the books forever the count would never drop and
        /// no fresh pursuit could ever be issued. So a hunter that can no
        /// longer see its quarry gives up, the count falls, and because the
        /// HEAT is untouched the next sweep sends somebody new to wherever
        /// the player actually is.
        /// </summary>
        private void ReapHunters(double now)
        {
            var crime = _config.Crime;

            for (int i = _state.Active.Count - 1; i >= 0; i--)
            {
                var enc = _state.Active[i];
                if (enc == null || enc.QuarryIdentityId == 0L) continue;

                bool done = false;
                string why = "";

                if (!GameBridge.AnyGridAlive(enc.GridEntityIds)) { done = true; why = "destroyed"; }
                else if (enc.LifetimeSeconds > 0.0 &&
                         now - enc.SpawnedAtSeconds > enc.LifetimeSeconds)
                { done = true; why = "gave up"; }
                else
                {
                    Vector3D at;
                    if (GameBridge.TryGetPlayerPosition(enc.QuarryIdentityId, out at))
                    {
                        // Respawned across the map, or simply outrun.
                        if (Vector3D.Distance(at, enc.Position) > HunterLoseTrailRange)
                        { done = true; why = "lost the trail"; }
                    }
                }

                if (!done) continue;

                Crime.NoteHunterGone(_state.Crime, enc.QuarryIdentityId);

                if (why != "destroyed")
                    ExecuteDespawn(new DespawnOrder { EncounterId = enc.Id, Reason = why });
                else
                    _state.Active.RemoveAt(i);

                if (_config.VerboseLogging)
                    GameBridge.Log(LogLevel.Info, "Hunter #" + enc.Id + " " + why + ".");
            }
        }

        /// <summary>Metres beyond which a pursuer has plainly lost its quarry.</summary>
        private const double HunterLoseTrailRange = 20000.0;

        /// <summary>Whether a rule name is one of the pursuit rules.</summary>
        private bool IsHunterRule(string ruleName)
        {
            var crime = _config.Crime;
            if (crime == null || string.IsNullOrEmpty(ruleName)) return false;

            for (int i = 0; crime.HunterRules != null && i < crime.HunterRules.Count; i++)
                if (string.Equals(crime.HunterRules[i], ruleName,
                                  StringComparison.OrdinalIgnoreCase)) return true;

            for (int i = 0; crime.SyndicateHunterRules != null &&
                            i < crime.SyndicateHunterRules.Count; i++)
                if (string.Equals(crime.SyndicateHunterRules[i], ruleName,
                                  StringComparison.OrdinalIgnoreCase)) return true;

            return false;
        }

        private Vector3D RandomDirection()
        {
            for (int i = 0; i < 16; i++)
            {
                double x = _rng.Range(-1, 1), y = _rng.Range(-1, 1), z = _rng.Range(-1, 1);
                double len = x * x + y * y + z * z;
                if (len > 0.0001 && len <= 1.0)
                {
                    len = Math.Sqrt(len);
                    return new Vector3D(x / len, y / len, z / len);
                }
            }
            return new Vector3D(1, 0, 0);
        }

        // ---- honest work ---------------------------------------------

        /// <summary>
        /// Post hauling contracts across the network.
        ///
        /// This is the counterweight to the whole crime system. Without it
        /// standing is a one-way ratchet into hostility and the only
        /// rational play is total piracy, which turns the trade network
        /// into scenery. A job is deliberately the simplest thing that is
        /// still work: take this much of this to that station.
        /// </summary>
        private void RefreshJobs()
        {
            var crime = _config.Crime;
            if (!crime.Enabled || crime.MaxOpenJobs <= 0) return;

            double now = GameBridge.ElapsedSeconds;
            if (now - _state.Crime.LastPostingSeconds < crime.PostingIntervalSeconds) return;

            Crime.ExpireJobs(_state.Crime, now);

            // A job needs two stations: somewhere that wants the goods, and
            // an owner to be pleased when they arrive. One station on the
            // books is a world with nowhere to haul TO.
            var seeds = new List<JobSeed>();

            for (int i = 0; i < _state.Stations.Count; i++)
            {
                var dest = _state.Stations[i];
                if (dest == null || dest.IsForeign) continue;
                if (string.IsNullOrEmpty(dest.Faction)) continue;

                // The syndicate posts too, but never honest work: it wants
                // convoys hit and unmarked cargo moved. Handled below.
                if (dest.IsSyndicate) continue;

                for (int j = 0; j < dest.Lines.Count; j++)
                {
                    var l = dest.Lines[j];
                    if (l == null || l.Side != StoreSide.Order) continue;
                    if (l.Amount <= 0) continue;      // they are not short of it

                    seeds.Add(new JobSeed
                    {
                        Faction = dest.Faction,
                        Item = l.Item,
                        Origin = dest.RuleName,
                        Destination = dest.RuleName,
                        DestinationId = dest.EncounterId
                    });
                }
            }

            // ---- the other kind of work ----
            //
            // Fencing alone made piracy strictly worse than trading: 60% of
            // book minus standing with three factions, against 100% plus
            // standing. Nobody rational picks that, so the criminal path
            // was only ever a roleplay handicap. The syndicate has to
            // OUT-EARN honest work; what it costs is measured in doors.
            AddCrookedSeeds(seeds);

            if (seeds.Count == 0)
            {
                _state.Crime.LastPostingSeconds = now;
                return;
            }

            int open = Crime.PostJobs(_state.Crime, crime, seeds, _rng, now);
            SyncJobContracts(now);
            _state.RandomState = _rng.State;

            if (open > 0 && _config.VerboseLogging)
                GameBridge.Log(LogLevel.Info, open + " job(s) on the board.");
        }

        /// <summary>
        /// Syndicate postings, added to the same board so the player sees
        /// one list and makes one choice.
        ///
        /// Two kinds. A Raid names a hauler rule and pays for it being
        /// destroyed - which is the syndicate paying you to create exactly
        /// the wrecks it later buys the cargo from. A Smuggle is an
        /// ordinary delivery to a depot, paid over book, no questions.
        /// </summary>
        private void AddCrookedSeeds(List<JobSeed> seeds)
        {
            var crime = _config.Crime;
            if (string.IsNullOrEmpty(_config.SyndicateTag)) return;

            int allowed = (int)(crime.MaxOpenJobs * crime.CrookedShare);
            if (allowed <= 0) return;

            for (int i = 0; i < _state.Stations.Count && allowed > 0; i++)
            {
                var depot = _state.Stations[i];
                if (depot == null || depot.IsForeign || !depot.IsSyndicate) continue;

                // Raids: name a cargo rule that actually exists in this
                // config, so the contract can be completed.
                for (int r = 0; r < _config.Rules.Count && allowed > 0; r++)
                {
                    var rule = _config.Rules[r];
                    if (rule == null || !rule.IsCargoRun) continue;
                    if (IsSyndicateTag(rule.Faction)) continue;   // not their own

                    seeds.Add(new JobSeed
                    {
                        Kind = JobKind.Raid,
                        Faction = depot.Faction,
                        Item = "",
                        TargetRule = rule.Name,
                        Origin = depot.RuleName,
                        Destination = depot.RuleName,
                        DestinationId = depot.EncounterId
                    });
                    allowed--;
                }

                // Smuggling: whatever the depot is short of.
                for (int j = 0; j < depot.Lines.Count && allowed > 0; j++)
                {
                    var l = depot.Lines[j];
                    if (l == null || l.Side != StoreSide.Order || l.Amount <= 0) continue;

                    seeds.Add(new JobSeed
                    {
                        Kind = JobKind.Smuggle,
                        Faction = depot.Faction,
                        Item = l.Item,
                        Origin = depot.RuleName,
                        Destination = depot.RuleName,
                        DestinationId = depot.EncounterId
                    });
                    allowed--;
                }
            }
        }

        /// <summary>
        /// A hauler this mod spawned has been destroyed. If somebody is
        /// holding a contract for that, pay them.
        ///
        /// Called from the despawn path, where "grids gone" already means
        /// destroyed rather than expired.
        /// </summary>
        private void CreditRaid(string ruleName, Vector3D where, double now)
        {
            var crime = _config.Crime;
            if (!crime.Enabled || string.IsNullOrEmpty(ruleName)) return;

            for (int i = 0; i < _state.Crime.Jobs.Count; i++)
            {
                var job = _state.Crime.Jobs[i];
                if (job == null || job.State != JobState.Taken) continue;
                if (job.Kind != JobKind.Raid) continue;
                if (!Crime.SameItem(job.TargetRule, ruleName)) continue;

                // You have to have been there. A contract that pays out for
                // a hauler somebody else killed on the far side of the
                // system is a contract that pays for waiting.
                Vector3D at;
                if (!GameBridge.TryGetPlayerPosition(job.HolderId, out at)) continue;
                if (Vector3D.Distance(at, where) > RaidCreditRange) continue;

                if (--job.Amount > 0)
                {
                    // CHATTER, NOT IMPORTANT. This fires on every delivery
                    // increment, so on a long haul it is the single most
                    // repeated thing this mod says. The completion message
                    // below stays important - that one is worth an
                    // interruption because it is when you get paid.
                    Tell(job.HolderId, string.Format(
                        "Contract #{0}: {1} more.", job.Id, job.Amount),
                        Notice.Chatter, 4000, Talk.Contracts);
                    continue;
                }

                Crime.Complete(_state.Crime, job, now);
                CloseJobContract(job);

                var wallet = Ledger.WalletFor(_state.Ledger, _config.Currency,
                                              job.HolderId, "", now);
                if (wallet != null && job.RewardSparks > 0)
                {
                    wallet.Balance += job.RewardSparks;
                    Ledger.Append(_state.Ledger, LedgerKind.Sale, 0L, job.HolderId,
                                  job.RewardSparks, now, "raid contract #" + job.Id);
                }

                ApplyReputation(job.HolderId, job.Faction, job.RewardReputation, "contract");
                ApplyLawfulReputation(job.HolderId, -crime.CrookedLawfulCost, "raiding shipping");

                Tell(job.HolderId, string.Format(
                    "Contract #{0} paid: {1}.", job.Id,
                    Ledger.Format(job.RewardSparks, _config.Currency.Ticker)), Talk.Contracts);
                return;
            }
        }

        /// <summary>Metres from a kill within which the contract holder gets the credit.</summary>
        private const double RaidCreditRange = 6000.0;

        /// <summary>
        /// Called from Sell. If the goods just handed over satisfy a
        /// contract this player is holding, pay it and mend their standing.
        ///
        /// Delivery is detected at the point of sale rather than needing its
        /// own command, because selling the goods in IS the delivery - there
        /// is no sensible way to hand a station 200 iron that is not also
        /// selling it 200 iron.
        /// </summary>
        private string DeliverJob(PlayerInfo caller, StationRecord station,
                                  string item, int amount, double now)
        {
            var crime = _config.Crime;
            if (!crime.Enabled || amount <= 0) return "";

            var job = Crime.HeldJobFor(_state.Crime, caller.IdentityId,
                                       station.EncounterId, item);
            if (job == null) return "";

            job.Amount -= amount;
            if (job.Amount > 0)
                return string.Format(" Job #{0}: {1} more {2} to go.", job.Id, job.Amount, item);

            Crime.Complete(_state.Crime, job, now);
                CloseJobContract(job);

            var wallet = Ledger.WalletFor(_state.Ledger, _config.Currency,
                                          caller.IdentityId, caller.DisplayName, now);
            if (wallet != null && job.RewardSparks > 0)
            {
                wallet.Balance += job.RewardSparks;
                Ledger.Append(_state.Ledger, LedgerKind.Sale, 0L, caller.IdentityId,
                              job.RewardSparks, now, "contract #" + job.Id);
            }

            if (job.RewardReputation > 0)
                ApplyReputation(caller.IdentityId, job.Faction, job.RewardReputation,
                                "contract delivered");

            // Crooked work pays better and costs elsewhere. That trade IS
            // the criminal career - without the cost it is just better
            // hauling, and without the pay nobody would ever take it.
            if (job.Kind != JobKind.Haul && crime.CrookedLawfulCost > 0)
                ApplyLawfulReputation(caller.IdentityId, -crime.CrookedLawfulCost,
                                      "running for " + job.Faction);

            return string.Format(" Job #{0} complete: {1} and {2:+#;-#;0} with {3}.",
                job.Id, Ledger.Format(job.RewardSparks, _config.Currency.Ticker),
                job.RewardReputation, job.Faction);
        }

        /// <summary>The job board, for /hope jobs.</summary>
        public string DescribeJobs(PlayerInfo caller)
        {
            var crime = _config.Crime;
            if (!crime.Enabled) return "The law is switched off in this world; no work is posted.";

            double now = GameBridge.ElapsedSeconds;
            Crime.ExpireJobs(_state.Crime, now);

            var sb = new StringBuilder();
            int shown = 0;

            for (int i = 0; i < _state.Crime.Jobs.Count; i++)
            {
                var j = _state.Crime.Jobs[i];
                if (j == null) continue;
                if (j.State != JobState.Offered && j.State != JobState.Taken) continue;

                // Somebody else's job is not on your board.
                if (j.State == JobState.Taken && j.HolderId != caller.IdentityId) continue;

                if (shown == 0)
                {
                    sb.AppendLine("Work available:");
                    sb.AppendLine("  #   who      work                           where          pays");
                }

                // A raid has no item and no delivery, so describing it in
                // the delivery columns produced "1x" followed by nothing.
                string what = j.Kind == JobKind.Raid
                    ? "destroy " + j.TargetRule
                    : j.Amount + "x " + j.Item;

                string where = j.Kind == JobKind.Raid ? "(anywhere)" : j.Destination;

                sb.AppendLine(string.Format("  {0,-3} {1,-8} {2,-30} {3,-14} {4}{5}{6}",
                    j.Id, j.Faction, what, where,
                    Ledger.Format(j.RewardSparks, _config.Currency.Ticker),
                    j.Kind != JobKind.Haul ? "  [no questions]" : "",
                    j.State == JobState.Taken ? "  [yours]" : ""));
                shown++;
            }

            if (shown == 0)
            {
                sb.AppendLine("Nothing posted. Work appears where a station is short of");
                sb.AppendLine("something, so the board fills as the network grows.");
                return sb.ToString().TrimEnd();
            }

            sb.AppendLine();
            sb.AppendLine("/hope take <#> to claim one. Sell the goods at the destination");
            sb.AppendLine("to deliver - selling them in IS the delivery.");
            return sb.ToString().TrimEnd();
        }

        public string TakeJob(PlayerInfo caller, long jobId)
        {
            if (!_config.Crime.Enabled) return "The law is switched off in this world.";

            string no = Crime.Take(_state.Crime, jobId, caller.IdentityId);
            if (no != null) return no;

            var job = _state.Crime.FindJob(jobId);
            SaveState();

            return string.Format("Job #{0} is yours: {1}x {2} to '{3}'. Pays {4} and " +
                                 "{5:+#;-#;0} with {6}.",
                job.Id, job.Amount, job.Item, job.Destination,
                Ledger.Format(job.RewardSparks, _config.Currency.Ticker),
                job.RewardReputation, job.Faction);
        }

        // ---- things to spend it on ------------------------------------
        //
        // Hopecoin used to accumulate with nowhere to go but goods, which
        // meant that past a certain balance it stopped meaning anything.
        // Everything here buys POSITION rather than cargo.

        /// <summary>Take money out of a wallet, or say why not.</summary>
        private bool Charge(PlayerInfo caller, long coins, string what, out string error)
        {
            error = null;
            long sparks = coins * Ledger.SparksPerCoin;

            var wallet = Ledger.WalletFor(_state.Ledger, _config.Currency,
                                          caller.IdentityId, caller.DisplayName,
                                          GameBridge.ElapsedSeconds);
            if (wallet == null) { error = "No wallet."; return false; }

            if (wallet.Balance < sparks)
            {
                error = what + " costs " + Ledger.Format(sparks, _config.Currency.Ticker) +
                        ". You have " + Ledger.Format(wallet.Balance, _config.Currency.Ticker) + ".";
                return false;
            }

            wallet.Balance -= sparks;
            Ledger.Append(_state.Ledger, LedgerKind.Fee, caller.IdentityId, 0L, sparks,
                          GameBridge.ElapsedSeconds, what);
            return true;
        }

        /// <summary>
        /// Buy a trade licence: the shortcut past the reputation grind.
        /// Priced to be a real decision against simply doing the work.
        /// </summary>
        public string BuyLicence(PlayerInfo caller, string factionTag)
        {
            var crime = _config.Crime;
            if (!crime.Enabled) return "The law is switched off in this world.";
            if (string.IsNullOrEmpty(factionTag)) return "A licence with whom? /hope record lists them.";

            factionTag = factionTag.Trim().ToUpperInvariant();
            if (!KnownFaction(factionTag)) return "No faction '" + factionTag + "'.";

            int standing;
            if (!WillTrade(caller.IdentityId, factionTag, out standing))
                return factionTag + " will not sell you anything, least of all their good name. " +
                       "Standing " + standing + ".";

            string why;
            if (!Charge(caller, crime.LicenceCoins, "trade licence with " + factionTag, out why))
                return why;

            ApplyReputation(caller.IdentityId, factionTag, crime.LicenceReputation,
                            "trade licence");
            SaveState();

            int now = GameBridge.GetReputation(caller.IdentityId, factionTag);
            var rank = Crime.RankFor(crime, now);

            return string.Format("Licensed with {0}. Standing {1}{2}.",
                factionTag, now, rank != null ? " (" + rank.Name + ")" : "");
        }

        /// <summary>
        /// Register a player-run shop as part of a faction's network, so it
        /// is listed in /hope market beside the NPC posts. That listing is
        /// the thing a private shop can never buy for itself: other players
        /// being able to find it.
        /// </summary>
        public string BuyFranchise(PlayerInfo caller, string factionTag)
        {
            var crime = _config.Crime;
            if (!crime.Enabled) return "The law is switched off in this world.";

            var shop = _state.Ledger.ShopOf(caller.IdentityId);
            if (shop == null)
                return "You have no shop to franchise. Set one up first, then come back.";

            if (string.IsNullOrEmpty(factionTag)) return "Franchise with whom?";
            factionTag = factionTag.Trim().ToUpperInvariant();
            if (!KnownFaction(factionTag)) return "No faction '" + factionTag + "'.";

            if (Crime.SameFaction(shop.Faction, factionTag))
                return "That shop already flies their colours.";

            int standing;
            if (!WillTrade(caller.IdentityId, factionTag, out standing))
                return factionTag + " will not put their name on your door. Standing " +
                       standing + ".";

            string why;
            if (!Charge(caller, crime.FranchiseCoins, "franchise with " + factionTag, out why))
                return why;

            shop.Faction = factionTag;
            ApplyReputation(caller.IdentityId, factionTag, crime.FranchiseReputation, "franchise");
            SaveState();

            return string.Format("'{0}' is now a {1} house. It is listed on the network, and " +
                                 "what it does reflects on them.", shop.Name, factionTag);
        }

        /// <summary>
        /// Pay a fine instead of working it off. Deliberately a bad deal -
        /// it exists for the player with money and no patience, and it
        /// should cost them for it.
        /// </summary>
        public string PayFine(PlayerInfo caller, string factionTag, int points)
        {
            var crime = _config.Crime;
            if (!crime.Enabled) return "The law is switched off in this world.";
            if (points <= 0) return "Pay off how much? /hope fine <faction> <points>";

            factionTag = (factionTag ?? "").Trim().ToUpperInvariant();
            if (!KnownFaction(factionTag)) return "No faction '" + factionTag + "'.";

            if (IsSyndicateTag(factionTag))
                return "The syndicate does not take fines. Try /hope bribe.";

            int before = GameBridge.GetReputation(caller.IdentityId, factionTag);
            if (before >= 0) return "You are square with " + factionTag + ". Standing " + before + ".";

            int max = -before;
            if (points > max) points = max;

            string why;
            if (!Charge(caller, crime.FinePerPointCoins * points,
                        points + " points of restitution to " + factionTag, out why))
                return why;

            ApplyReputation(caller.IdentityId, factionTag, points, "restitution paid");
            SaveState();

            return string.Format("Paid. {0} standing {1}. Working it off would have been " +
                                 "cheaper, and they know it.",
                factionTag, GameBridge.GetReputation(caller.IdentityId, factionTag));
        }

        /// <summary>Pay the syndicate to call its collectors off.</summary>
        public string PayBribe(PlayerInfo caller)
        {
            var crime = _config.Crime;
            if (!crime.Enabled) return "The law is switched off in this world.";
            if (!crime.AllowBribes) return "Nobody here takes money to look away.";

            var sheet = _state.Crime.Find(caller.IdentityId);
            if (sheet == null || sheet.HuntersOut <= 0) return "Nobody is after you.";

            int pursuers = sheet.HuntersOut;

            string why;
            if (!Charge(caller, crime.BribePerHunterCoins * pursuers,
                        "calling off " + pursuers + " pursuer(s)", out why))
                return why;

            double now = GameBridge.ElapsedSeconds;
            int stood = 0;

            for (int i = _state.Active.Count - 1; i >= 0; i--)
            {
                var enc = _state.Active[i];
                if (enc == null || enc.QuarryIdentityId != caller.IdentityId) continue;

                ExecuteDespawn(new DespawnOrder { EncounterId = enc.Id, Reason = "paid off" });
                stood++;
            }

            sheet.HuntersOut = 0;
            sheet.LastHuntedSeconds = now;
            SaveState();

            return string.Format("{0} pursuer(s) turned around. It buys time, not forgiveness - " +
                                 "the record is unchanged and the heat is still on you.", stood);
        }

        /// <summary>
        /// Offer membership to anybody who has climbed high enough, once.
        /// Checked on the crime tick.
        /// </summary>
        private void CheckMembership()
        {
            var crime = _config.Crime;
            if (!crime.Enabled || !crime.AllowMembership) return;
            if (_config.ModFactions == null) return;

            var players = GameBridge.GetPlayers();
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p.IdentityId == 0L) continue;

                for (int f = 0; f < _config.ModFactions.Count; f++)
                {
                    var mf = _config.ModFactions[f];
                    if (mf == null || string.IsNullOrEmpty(mf.Tag)) continue;
                    if (Crime.AlreadyInvited(_state.Crime, p.IdentityId, mf.Tag)) continue;

                    int rep = GameBridge.GetReputation(p.IdentityId, mf.Tag);
                    var rank = Crime.RankFor(crime, rep);
                    if (rank == null || !rank.OffersMembership) continue;

                    Crime.SheetFor(_state.Crime, p.IdentityId, p.DisplayName);
                    Crime.NoteInvited(_state.Crime, p.IdentityId, mf.Tag);

                    Tell(p.IdentityId, string.Format(
                        "{0} would have you. /hope join {1}", mf.Name, mf.Tag), 10000, Talk.Factions);

                    GameBridge.Log(LogLevel.Info, string.Format(
                        "{0} reached {1} with {2} and was invited to join.",
                        p.DisplayName, rank.Name, mf.Tag));
                    SaveState();
                }
            }
        }

        /// <summary>Accept an invitation. The top of the ladder.</summary>
        public string JoinFaction(PlayerInfo caller, string factionTag)
        {
            var crime = _config.Crime;
            if (!crime.Enabled || !crime.AllowMembership)
                return "Nobody in this world is recruiting.";

            factionTag = (factionTag ?? "").Trim().ToUpperInvariant();
            if (!KnownFaction(factionTag)) return "No faction '" + factionTag + "'.";

            int rep = GameBridge.GetReputation(caller.IdentityId, factionTag);
            var rank = Crime.RankFor(crime, rep);
            if (rank == null || !rank.OffersMembership)
                return factionTag + " does not know you well enough. Standing " + rep +
                       (rank != null ? " (" + rank.Name + ")" : "") + ".";

            if (!GameBridge.JoinFaction(caller.IdentityId, factionTag))
                return "They could not take you on. Leave your current faction first.";

            SaveState();
            return "You are one of " + factionTag + " now. Their enemies are yours.";
        }

        private bool KnownFaction(string tag)
        {
            if (string.IsNullOrEmpty(tag) || _config.ModFactions == null) return false;
            for (int i = 0; i < _config.ModFactions.Count; i++)
                if (_config.ModFactions[i] != null &&
                    Crime.SameFaction(_config.ModFactions[i].Tag, tag)) return true;
            return false;
        }

        /// <summary>
        /// How to start earning, printed in chat.
        ///
        /// This exists because the currency has a cold start and nothing
        /// about it is discoverable: a player who has not registered a rig
        /// sees a working mod that pays them nothing, which is
        /// indistinguishable from a broken one. Numbers come from the live
        /// config rather than being written into the text, so a server that
        /// has retuned any of it tells its players the truth.
        /// </summary>
        public string DescribeHowTo(PlayerInfo caller)
        {
            var cfg = _config.Currency;
            var sb = new StringBuilder();

            sb.AppendLine(cfg.Name + " (" + cfg.Ticker + ") - getting started");
            sb.AppendLine();
            sb.AppendLine("1. /hope balance");
            sb.AppendLine("     Opens your wallet and pays a one-off grant of " +
                          cfg.StartingGrantCoins.ToString("F0") + " " + cfg.Ticker + ".");
            sb.AppendLine();
            sb.AppendLine("2. Build something that makes power, and give it work to do.");
            sb.AppendLine("     A rig earns by POWER DRAWN, not by power installed, so a");
            sb.AppendLine("     reactor with nothing running earns nothing. It needs at least");
            sb.AppendLine("     " + cfg.MinRigPowerMW.ToString("F2") + " MW of actual output.");
            sb.AppendLine();
            sb.AppendLine("3. /hope rig");
            sb.AppendLine("     Sit in the cockpit, or stand within 200m, and register it.");
            sb.AppendLine();
            sb.AppendLine("4. Wait " + (cfg.RewardIntervalSeconds / 60.0).ToString("F0") +
                          " minutes.");
            sb.AppendLine("     Every interval, " + cfg.BaseRewardCoins.ToString("F0") + " " +
                          cfg.Ticker + " is split across every rig running,");
            sb.AppendLine("     in proportion to power. No one rig may take more than " +
                          (cfg.MaxRigShare * 100.0).ToString("F0") + "%.");
            sb.AppendLine();
            sb.AppendLine("Check on it:");
            sb.AppendLine("  /hope rigs      your rigs, their power and their share");
            sb.AppendLine("  /hope supply    how much exists, and when it next halves");
            sb.AppendLine("  /hope ledger    recent transactions, chain verified");
            sb.AppendLine();
            sb.AppendLine("Spending it:");
            sb.AppendLine("  /hope market    stations in range, what they pay");
            sb.AppendLine("  /hope buy / sell <item> <qty>    at a station");
            sb.AppendLine("  /hope jobs      hauling contracts worth taking");
            sb.AppendLine("  /hope send <player> <amount>     pay somebody");
            sb.AppendLine();
            sb.AppendLine("Worth knowing:");
            sb.AppendLine("  Supply is capped at " + cfg.MaxSupplyCoins.ToString("N0") + " " +
                          cfg.Ticker + " forever, halving every " +
                          cfg.HalvingInterval.ToString("N0") + " payouts.");
            sb.AppendLine("  A rig left dark for " +
                          (cfg.RigDarkGraceSeconds / 60.0).ToString("F0") +
                          " minutes is deregistered - /hope rig again.");
            sb.AppendLine("  Nothing converts to or from Space Engineers credits, either way.");

            return sb.ToString().TrimEnd();
        }

        /// <summary>Rap sheet and standing, for /hope record.</summary>
        public string DescribeRecord(PlayerInfo caller)
        {
            var crime = _config.Crime;
            if (!crime.Enabled) return "The law is switched off in this world.";

            double now = GameBridge.ElapsedSeconds;
            Crime.Cool(_state.Crime, crime, now);

            var sb = new StringBuilder();
            sb.Append(Crime.Describe(_state.Crime, crime, caller.IdentityId,
                                     _config.Currency.Ticker, now));

            // The mod's own tally is only half the story - the game's
            // reputation moves for vanilla reasons too, and it is the number
            // that actually decides whether a door opens.
            if (_config.ModFactions.Count > 0)
            {
                sb.AppendLine("  standing as the game sees it:");
                for (int i = 0; i < _config.ModFactions.Count; i++)
                {
                    var f = _config.ModFactions[i];
                    if (f == null) continue;

                    int rep = GameBridge.GetReputation(caller.IdentityId, f.Tag);
                    bool shut = rep <= crime.TradeRefusalReputation;

                    // A BAR, BECAUSE "-1000" IS NOT A READING.
                    //
                    // The first live panel showed four factions at -1000 and
                    // CLOSED, and the number alone cannot say whether that is
                    // the bottom of the scale or a bad afternoon. It is
                    // neither: the scale runs -1500 to 1500 - the game says so
                    // itself, in the comment beside StartingReputation in its
                    // own Factions.sbc - so -1000 is a sixth of the way up
                    // with room to fall further. The bar says that without the
                    // player having to know where the ends are.
                    string reading = string.Format("{0,5}{1}", rep, shut ? " SHUT" : "     ");

                    sb.AppendLine("    " + Panels.BarRow(f.Tag, reading,
                        (rep - GameBridge.ReputationFloor) /
                        (double)(GameBridge.ReputationCeiling - GameBridge.ReputationFloor),
                        Panels.DefaultWidth - 4));
                }
            }

            return sb.ToString().TrimEnd();
        }

        // ---- how far anybody can actually travel ----------------------

        /// <summary>
        /// Grow the trade network to match the player's travel capability.
        ///
        /// Station spacing was authored for chemical thrusters, because that
        /// is what a new world has. A four-to-fourteen kilometre hop is a
        /// real errand at 100 m/s. Once a jump drive is online it is not an
        /// errand at all - every station in the network is one jump away and
        /// costs the same to reach, which is another way of saying the
        /// network has no shape.
        ///
        /// So the placement bands widen as the player's best jump ship gets
        /// better. Only stations built AFTER that point move outward; the
        /// ones already standing stay where they are, so what the player sees
        /// is a frontier pushing out rather than a world rearranging itself.
        /// </summary>
        private void RefreshReach()
        {
            var reach = _config.Reach;
            if (reach == null || !reach.Enabled) return;

            double now = GameBridge.ElapsedSeconds;
            if (now - _state.LastReachScanSeconds < reach.RescanSeconds) return;
            _state.LastReachScanSeconds = now;

            double jump = GameBridge.GetBestJumpRange();
            double scale = reach.ScaleFor(jump);

            double was = _state.SafeReachScale;

            // The ratchet. A scan taken while the jump ship is unloaded, or
            // the week after it was salvaged, must not pull the network back
            // in on top of itself.
            if (reach.Ratchet && scale < was) return;

            if (jump > _state.ReachJumpMeters) _state.ReachJumpMeters = jump;
            _state.ReachScale = scale;

            // Only announce a move worth noticing. Jump range wobbles with
            // grid mass every time somebody loads ore into the hold, and a
            // log line per ore run would bury everything else.
            if (Math.Abs(scale - was) < 0.05) return;

            GameBridge.Log(LogLevel.Info, string.Format(
                "Reach {0:F2}x -> {1:F2}x (best jump {2:F0}km). New stations will be sited " +
                "further out; haulers will look {3:F2}x further for a route.",
                was, scale, jump / 1000.0, reach.CargoFactor(scale)));

            SaveState();
        }

        /// <summary>What the reach scaling is currently doing, for /hope reach.</summary>
        public string DescribeReach()
        {
            var sb = new StringBuilder();
            var reach = _config.Reach;

            if (reach == null || !reach.Enabled)
            {
                sb.AppendLine("Reach scaling is OFF. Every band sits at its authored distance");
                sb.AppendLine("no matter what the players fly.");
                return sb.ToString();
            }

            double scale = _state.SafeReachScale;

            sb.AppendLine("Reach:");
            sb.AppendLine(string.Format("  best jump seen     {0:F0} km", _state.ReachJumpMeters / 1000.0));
            sb.AppendLine(string.Format("  scale              {0:F2}x  (ceiling {1:F2}x at {2:F0} km)",
                scale, reach.MaxScale, reach.FullScaleJumpMeters / 1000.0));
            sb.AppendLine(string.Format("  near edge          {0:F2}x  hauler range {1:F2}x",
                reach.NearFactor(scale), reach.CargoFactor(scale)));
            sb.AppendLine(string.Format("  ratchet            {0}", reach.Ratchet ? "on" : "off"));

            // What that actually means, in metres, for the rules the player
            // will notice. A multiplier is not a distance.
            int shown = 0;
            for (int i = 0; i < _config.Rules.Count && shown < 5; i++)
            {
                var r = _config.Rules[i];
                if (r == null || r.NetworkWith == null || r.NetworkWith.Count == 0) continue;

                double near, far;
                Scheduler.NetworkBand(_config, _state, r, out near, out far);

                if (shown == 0) sb.AppendLine("  bands now:");
                sb.AppendLine(string.Format("    {0,-22} {1:F0}m - {2:F0}m  (authored {3:F0}-{4:F0})",
                    r.Name, near, far, r.NetworkMinRange, r.NetworkMaxRange));
                shown++;
            }

            if (shown == 0) sb.AppendLine("  no networked rules in this config.");
            return sb.ToString();
        }

        /// <summary>Put reach back to authored distances. For /hope reach reset.</summary>
        public string ResetReach()
        {
            _state.ReachScale = 1.0;
            _state.ReachJumpMeters = 0.0;
            _state.LastReachScanSeconds = double.NegativeInfinity;
            SaveState();
            return "Reach reset to 1.00x. It will climb again at the next survey if " +
                   "a jump drive is standing.";
        }

        /// <summary>Which planets count as lived on, for /hope planets.</summary>
        public string DescribeSettlement()
        {
            var sb = new StringBuilder();

            if (_settling.Count == 0)
            {
                sb.AppendLine("Nobody has settled anywhere. Planetary stations are held, and");
                sb.AppendLine("space content is leaning " + _config.SpaceFocusBias.ToString("F1") + "x.");
                return sb.ToString();
            }

            double now = GameBridge.ElapsedSeconds;
            sb.AppendLine("Settlement:");

            foreach (var pair in _settling)
            {
                PlanetInfo info;
                string name = GameBridge.TryGetPlanetById(pair.Key, out info) ? info.Name : "planet " + pair.Key;

                double held = now - pair.Value;
                bool ready = held >= _config.PlanetOccupancyDelaySeconds;

                sb.AppendLine(string.Format("  {0,-22} {1}", name,
                    ready ? "settled - stations may be built"
                          : "occupied " + held.ToString("F0") + "s of " +
                            _config.PlanetOccupancyDelaySeconds.ToString("F0") + "s"));
            }
            return sb.ToString();
        }

        /// <summary>
        /// What is in the air, and how the world is set up to put it there.
        ///
        /// The second half matters more than the first on a quiet world: an
        /// empty sky is either "nothing has spawned yet" or "nothing CAN",
        /// and those want very different responses. Traffic that cannot
        /// place itself, or a global cooldown that has swallowed the rate,
        /// says so here rather than looking like bad luck.
        /// </summary>
        public string DescribeTraffic()
        {
            var sb = new StringBuilder();
            double now = GameBridge.ElapsedSeconds;

            int flying = 0;
            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || !enc.IsAirborne) continue;

                if (flying == 0) sb.AppendLine("In the air right now:");
                flying++;

                double clearance;
                string height = GameBridge.TryGetGroundClearance(enc.GridEntityIds.Count > 0
                                                                 ? enc.GridEntityIds[0] : 0L,
                                                                 out clearance)
                    ? clearance.ToString("F0") + "m"
                    : "unreadable";

                double left = enc.LifetimeSeconds > 0.0
                    ? enc.LifetimeSeconds - (now - enc.SpawnedAtSeconds) : 0.0;

                // Under the aerodynamic model the ASKED-FOR speed and the
                // achieved one are different numbers, and the difference
                // IS the drag. Printing both is the only way a player can
                // see the other mod working on this mod's traffic.
                string speeds = _aeroActive && enc.AeroSpeed >= 0.0
                    ? string.Format("{0:F0} of {1:F0} m/s", enc.AeroSpeed, enc.CruiseSpeed)
                    : string.Format("{0:F0} m/s", enc.CruiseSpeed);

                string model = "";
                if (_aeroActive)
                    model = enc.AeroFailures >= Aero.GiveUpAfter ? "  [ordinary]" : "  [aero]";

                sb.AppendLine(string.Format(
                    "  #{0,-4} {1,-20} {2,7} up (holding {3:F0}m) at {4}, {5}{6}",
                    enc.Id, enc.RuleName, height, enc.CruiseAltitude, speeds,
                    left > 0.0 ? left.ToString("F0") + "s left" : "no expiry", model));
            }

            if (flying == 0) sb.AppendLine("Nothing is in the air.");
            sb.AppendLine();

            // ---- which flight model, and why -------------------------
            sb.AppendLine("FLIGHT MODEL");
            if (!_aero.Present)
            {
                sb.AppendLine("  Ordinary. Aerodynamic Physics is not in this save, so the");
                sb.AppendLine("  mod holds its aircraft up by writing their velocity.");
            }
            else if (!_config.AeroPhysicsSupport)
            {
                sb.AppendLine("  Ordinary, by choice (AeroPhysicsSupport is off). Aerodynamic");
                sb.AppendLine("  Physics IS installed, so this mod's traffic will sail through");
                sb.AppendLine("  weather that pushes your own ship around.");
            }
            else if (!_aeroActive)
            {
                sb.AppendLine("  Ordinary. The aerodynamic model was switched off after it");
                sb.AppendLine("  threw - see the log.");
            }
            else
            {
                sb.AppendLine("  Aerodynamic. Traffic is flown with forces every frame, so");
                sb.AppendLine("  drag, lift and wind all apply to it.");
                sb.AppendLine("  Aerodynamic Physics: " + GameBridge.AeroStatus + ".");

                double ceiling = Aero.SafeCruiseCeiling(_aero);
                sb.AppendLine(string.Format(
                    "  Reentry heating starts at {0:F0} m/s here; nothing this mod flies",
                    ceiling));
                sb.AppendLine(string.Format(
                    "  goes above {0:F0} m/s, so none of it burns.", FastestAirborneSpeed()));

                if (!GameBridge.AeroWindLive)
                {
                    sb.AppendLine("  Wind is NOT connected - its API has not answered, so");
                    sb.AppendLine("  traffic is flying in still air. Everything else works.");
                }

                if (_aeroStoodDown > 0)
                {
                    sb.AppendLine("");
                    sb.AppendLine("  " + _aeroStoodDown + " encounter(s) would not fly on");
                    sb.AppendLine("  forces and were put back on the ordinary model. They are");
                    sb.AppendLine("  still flying; they just stopped feeling the weather.");
                }
            }

            sb.AppendLine(_config.SilenceOnboardAutopilots
                ? "  Onboard AI pilots: held off on hulls this mod flies (" +
                  _pilotsSilenced + " switched off since load)."
                : "  Onboard AI pilots: left alone (SilenceOnboardAutopilots false) -" +
                  " expect warships to fight the altitude hold.");
            sb.AppendLine();

            int wheels = 0;
            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || !enc.IsDriving) continue;

                if (wheels == 0) sb.AppendLine("On the ground and moving:");
                wheels++;

                double left = enc.LifetimeSeconds > 0.0
                    ? enc.LifetimeSeconds - (now - enc.SpawnedAtSeconds) : 0.0;

                // Observed speed from the stuck-check positions rather
                // than from physics: it is the number that actually matters
                // - whether the thing is GETTING anywhere - and a rover
                // spinning its wheels against a rock reads as 0 here while
                // its velocity would not.
                GridInfo gi;
                string moving = "no reading yet";
                if (enc.HasDrivePosition &&
                    GameBridge.TryGetGrid(enc.GridEntityIds.Count > 0
                                          ? enc.GridEntityIds[0] : 0L, out gi))
                {
                    double made = Vector3D.Distance(gi.Position, enc.LastDrivePosition)
                                  / Math.Max(_config.GroundDriveIntervalSeconds, 0.5);
                    moving = made < 0.5 ? "STUCK" : made.ToString("F0") + " m/s made";
                }

                sb.AppendLine(string.Format(
                    "  #{0,-4} {1,-20} {2,-16} (asked {3:F0} m/s), {4}",
                    enc.Id, enc.RuleName, moving, enc.GroundSpeed,
                    left > 0.0 ? left.ToString("F0") + "s left" : "no expiry"));
            }

            if (wheels == 0) sb.AppendLine("Nothing is driving.");
            sb.AppendLine();

            int staff = PersonnelCount();
            sb.AppendLine(staff > 0
                ? staff + " of this mod's people are out. Anything you do within " +
                  _config.Crime.WitnessRadiusMetres.ToString("F0") +
                  "m of one is witnessed, up to " + _config.Crime.MaxWitnesses + "."
                : "No personnel are out. Nothing you do is being watched.");
            sb.AppendLine();

            // The rules themselves, and whether each one COULD fly today.
            int airborneRules = 0, grounded = 0;
            var blocked = new StringBuilder();

            for (int i = 0; i < _config.Rules.Count; i++)
            {
                var r = _config.Rules[i];
                if (r == null || !r.IsAirborne) continue;
                airborneRules++;

                if (r.Weight <= 0f || !r.ContentAvailable || !r.SiteAvailable)
                {
                    grounded++;
                    blocked.AppendLine(string.Format("  {0,-20} {1}", r.Name,
                        r.Weight <= 0f ? "weight 0 - switched off in the config"
                        : !r.ContentAvailable ? "no prefab available in this world"
                        : "nowhere to fly - no settled planet"));
                }
            }

            int groundRules = 0;
            for (int i = 0; i < _config.Rules.Count; i++)
                if (_config.Rules[i] != null && _config.Rules[i].IsGroundVehicle) groundRules++;

            sb.AppendLine(string.Format(
                "{0} airborne rule(s), {1} of them currently unable to spawn. " +
                "{2} rule(s) on wheels.",
                airborneRules, grounded, groundRules));
            if (grounded > 0) sb.Append(blocked);

            double since = now - _state.LastGlobalSpawnSeconds;
            sb.AppendLine(string.Format(
                "Global cooldown {0:F0}s; last spawn of ANY kind was {1}.",
                _config.GlobalCooldownSeconds,
                double.IsInfinity(since) ? "never" : since.ToString("F0") + "s ago"));

            sb.Append(string.Format(
                "Cruise updates every {0:F1}s at up to {1:F0} m/s of climb. Stop the mod and " +
                "everything up there comes down - nothing else is holding it.",
                _config.CruiseIntervalSeconds, _config.CruiseClimbRate));

            return sb.ToString();
        }

        /// <summary>True when something this rule networks with is already up.</summary>
        private bool HasLiveNetwork(EncounterRule rule)
        {
            for (int i = 0; i < _state.Active.Count; i++)
            {
                var live = _state.Active[i];
                if (live == null || live.ParentId != 0L) continue;

                for (int n = 0; n < rule.NetworkWith.Count; n++)
                    if (string.Equals(live.RuleName, rule.NetworkWith[n],
                                      StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// Put the first station of a planetary network somewhere on the
        /// nearest planet's surface. Nearest, so a world of many planets
        /// grows a network on the one people are actually near.
        /// </summary>
        private bool TrySeedOnPlanet(Vector3D near, out Vector3D position)
        {
            position = Vector3D.Zero;

            // SETTLED planets only. The nearest planet is not necessarily
            // one anybody lives on, and a station founded on an empty world
            // is a permanent building for nobody.
            if (_settled.Count == 0) return false;

            PlanetInfo best = default(PlanetInfo);
            double bestDist = double.MaxValue;

            for (int i = 0; i < _settled.Count; i++)
            {
                PlanetInfo info;
                if (!GameBridge.TryGetPlanetById(_settled[i], out info)) continue;

                double d = Vector3D.DistanceSquared(info.Center, near);
                if (d >= bestDist) continue;

                bestDist = d;
                best = info;
            }
            if (!best.IsValid) return false;

            // Face the point we were already heading for, so the station
            // lands on the side of the planet the player is on rather than
            // the far side of the world.
            Vector3D dir = near - best.Center;
            if (dir.LengthSquared() < 1.0) dir = RandomUnitVector();

            if (!GameBridge.TrySurfacePoint(best, dir, _config.PlanetSpawnAltitude, out position))
                return false;

            // KEEP OUT OF EVERYBODY ELSE'S WAY.
            //
            // Vanilla economy places faction stations and keeps them
            // Station_Distance_MinimalFromOtherStation apart. Other mods -
            // ProceduralSystems among them - now work with those spawns.
            // This mod used to seed with no idea where any of them were.
            //
            // So it asks the GAME where stations already stand and declines
            // to build on top of one. A refusal, not a takeover: nothing is
            // moved and nobody is asked for anything, which is why it works
            // whether or not any particular mod is installed.
            if (!StationSiteIsClear(position, best.Name)) return false;

            GameBridge.Log(LogLevel.Info, "Seeding a station on '" + best.Name + "'.");
            return true;
        }

        /// <summary>
        /// Is this site far enough from every station the game already
        /// knows about? The rule is Siting.IsClear; this is the asking.
        /// </summary>
        private bool StationSiteIsClear(Vector3D candidate, string where)
        {
            try
            {
                var existing = GameBridge.FactionStationPositions();
                double minimum = Siting.MinimumFor(GameBridge.WorldStationSpacing());

                double nearest;
                if (Siting.IsClear(candidate, existing, minimum, out nearest)) return true;

                GameBridge.Log(LogLevel.Info, string.Format(
                    "Not seeding on '{0}': a station already stands {1:F0}m away and the " +
                    "world asks for {2:F0}m between them. Leaving the site to whoever " +
                    "got there first.", where, nearest, minimum));
                return false;
            }
            catch (Exception e)
            {
                // A siting check that throws must not stop the mod placing
                // anything ever again. Fail open and say so.
                GameBridge.Log(LogLevel.Warn,
                    "Station siting check threw: " + e.Message + ". Placing anyway.");
                return true;
            }
        }

        /// <summary>
        /// Bring on a rule's companions once the parent is actually in the
        /// world, placed in a loose shell around it.
        ///
        /// Deliberately fire-and-forget: each escort goes through the normal
        /// spawn path, so it gets the same placement safety, ownership and
        /// beacon handling as anything else. What it does NOT get is the
        /// eligibility check - see SpawnOrder.IsEscort for why.
        /// </summary>
        private void SpawnEscorts(EncounterRule parent, ActiveEncounter enc, Environment environment)
        {
            if (parent.Escorts == null || parent.Escorts.Count == 0) return;

            int launched = 0;

            for (int e = 0; e < parent.Escorts.Count; e++)
            {
                var spec = parent.Escorts[e];
                if (spec == null || string.IsNullOrEmpty(spec.Rule)) continue;

                var escortRule = _config.FindRule(spec.Rule);
                if (escortRule == null)
                {
                    GameBridge.Log(LogLevel.Warn, string.Format(
                        "Rule '{0}' wants escort '{1}', which is not a rule here.",
                        parent.Name, spec.Rule));
                    continue;
                }

                // Content gates still apply. A guard whose prefab needs a mod
                // nobody installed should be absent, not a spawn failure.
                if (!escortRule.ContentAvailable)
                {
                    if (_config.VerboseLogging)
                        GameBridge.Log(LogLevel.Debug, string.Format(
                            "Escort '{0}' skipped: required content not present.", spec.Rule));
                    continue;
                }

                int count = spec.MinCount >= spec.MaxCount
                    ? spec.MinCount
                    : spec.MinCount + _rng.NextIndex(spec.MaxCount - spec.MinCount + 1);

                for (int n = 0; n < count; n++)
                {
                    double range = _rng.Range(spec.MinRange, spec.MaxRange);
                    Vector3D offset = RandomUnitVector() * range;

                    ExecuteSpawn(new SpawnOrder
                    {
                        RuleName = escortRule.Name,
                        SpawnGroup = escortRule.SpawnGroup,
                        CandidatePosition = enc.Position + offset,
                        Environment = environment,
                        SearchRadius = range,
                        ParentEncounterId = enc.Id,
                        IsEscort = true
                    }, GameBridge.ElapsedSeconds);

                    launched++;
                }
            }

            if (launched > 0)
            {
                GameBridge.Log(LogLevel.Info, string.Format(
                    "Encounter #{0} '{1}' arrived with {2} escort(s).",
                    enc.Id, enc.RuleName, launched));
            }
        }

        private void ExecuteSpawn(SpawnOrder order, double now)
        {
            // Every attempt is counted, and every refusal below names
            // itself. A player who sees nothing happening can then ask the
            // mod why instead of guessing - see SpawnDiary for why that is
            // the difference between a bug report and an unsubscribe.
            Diary.Attempted(now);

            var rule = _config.FindRule(order.RuleName);
            if (rule == null)
            {
                Diary.Refuse("rule no longer in config", order.RuleName);
                return;
            }

            // THE GRACE PERIOD AND THE PANIC SWITCH.
            //
            // Checked here, at the one place every armed spawn passes
            // through, rather than at each of the callers. A gate with
            // several entrances is a gate somebody eventually walks around.
            //
            // Trade, traffic and stations are never gated - see
            // EncounterConfig.HostilesAllowed. A quiet start should still
            // have a world in it.
            string gated;
            if (!EncounterConfig.HostilesAllowed(_config, rule, _state.PlayedSeconds, out gated))
            {
                Diary.Refuse(gated, rule.Name);
                return;
            }

            // Airborne traffic, as a category. Previously this meant editing
            // a dozen rule weights by hand. Anything already in the air is
            // left alone to finish its run - stopping the scheduler is not a
            // reason to drop somebody's sightseeing out of the sky.
            if (_config != null && !_config.AirborneTraffic && rule.IsAirborne)
            {
                Diary.Refuse("airborne traffic is switched off (AirborneTraffic)", rule.Name);
                return;
            }

            // RESOLVE THE ENVIRONMENT BEFORE ANYTHING READS IT.
            //
            // Everything below - the ground drop, the airborne flag, the
            // ground-vehicle flag, zeroing drift, the placement branch and
            // the settle-to-ground pass - tests "== Environment.Planet". A
            // rule declaring Any answered no to every one of them and was
            // handled as though it were in space, wherever it actually was.
            //
            // Done once, here, and written back into the order so the
            // placement call and the encounter record carry the resolved
            // value rather than the declared one. See Flight.cs for why
            // this could not be done at config-validation time.
            Environment declared = order.Environment;
            order.Environment = Flight.ResolveEnvironment(
                declared, GameBridge.IsInNaturalGravity(order.CandidatePosition));

            if (declared == Environment.Any && _config.VerboseLogging)
                GameBridge.Log(LogLevel.Debug, string.Format(
                    "Rule '{0}' declares Environment=Any; this spawn resolved to {1}.",
                    rule.Name, order.Environment));

            string prefab = PickPrefab(rule, order);
            if (prefab == null)
            {
                Diary.Refuse("no prefab available for this rule", rule.Name);
                return;
            }

            // THE HULL HAS TO SUIT WHERE IT IS GOING - BOTH WAYS.
            //
            // The config-validation gate cannot ask this: it runs once at
            // load, per rule, with no position. This one has a position.
            //
            // Both directions matter. Ion on a planet sags out of the sky,
            // which is the reported bug; atmospheric in space cannot move at
            // all, which is the bug that fixing the first one creates.
            if (!HullSuitsSpawn(rule, order, prefab))
            {
                double picked;
                string better = PickSuitablePrefab(rule, order, out picked);
                if (better != null)
                {
                    prefab = better;
                }
                else
                {
                    GameBridge.Log(LogLevel.Warn, string.Format(
                        "Rule '{0}': no hull suits a {1} spawn - '{2}' does not have the " +
                        "thrust for it against a {3:P0} bar. Not spawning it here rather " +
                        "than dropping something that cannot move. Give the rule a hull " +
                        "that works there, or lower MinAtmosphericThrustFraction.",
                        rule.Name, order.Environment, prefab,
                        _config.MinAtmosphericThrustFraction));
                    Diary.Refuse("no hull has the thrust for a " + order.Environment + " spawn",
                                 rule.Name);
                    return;
                }
            }

            // Size the clearance to the thing being placed. Unknown prefab
            // means the definition is missing, but the spawn may still work,
            // so assume something medium rather than bailing.
            double prefabRadius = GameBridge.GetPrefabRadius(prefab);
            if (prefabRadius <= 0.0) prefabRadius = 50.0;

            // A planetary station with nowhere to anchor is sited on an
            // actual PLANET rather than wherever the player was standing.
            //
            // Planets do not move once a world is generated, so their
            // positions are a fact about the save. That is what makes this
            // safe to do from a survey taken once at startup - and it is
            // why a planetary trade network can exist at all before anybody
            // has flown there.
            if (rule.IsStation && order.Environment == Environment.Planet &&
                rule.NetworkWith.Count > 0 && !HasLiveNetwork(rule))
            {
                Vector3D seeded;
                if (TrySeedOnPlanet(order.CandidatePosition, out seeded))
                    order.CandidatePosition = seeded;
            }

            // How far this particular hull hangs below its own origin.
            // Handed to the placement, which is the only code that knows
            // where the surface actually is.
            //
            // An earlier version applied this lift HERE, to the candidate
            // position, and it did nothing whatsoever: TryFindPlacement
            // re-projects onto the surface and overwrites whatever comes in.
            // The in-game log said so on every planetary spawn - five
            // warnings, one per station, the worst 55m under.
            double groundDrop = order.Environment == Environment.Planet
                ? GameBridge.GetPrefabDrop(prefab) : 0.0;

            // Airborne rules are placed in the AIR over the terrain instead
            // of on it, and the altitude is rolled ONCE here rather than
            // being re-rolled by the cruise keeper - a rule with a wide band
            // should give a mix of low passes and high transits, not one
            // aircraft wandering up and down its own range.
            //
            // Space rules never fly: there is no terrain to fly over and no
            // gravity to hold against, and free drift already does the job.
            bool airborne = order.Environment == Environment.Planet && rule.IsAirborne;

            // A ground vehicle is placed exactly like any other planetary
            // encounter - on the ground, lifted clear - and then driven.
            // Nothing about its PLACEMENT is special; only what happens
            // to it afterwards.
            bool driving = order.Environment == Environment.Planet && rule.IsGroundVehicle;
            double cruiseAltitude = airborne
                ? _rng.Range(rule.FlightAltitudeMin, rule.FlightAltitudeMax)
                : 0.0;

            Vector3D placed;
            string rejection;
            if (!TryFindPlacement(order, prefab, !airborne && !driving, prefabRadius, groundDrop,
                                  airborne ? cruiseAltitude : 0.0,
                                  out placed, out rejection))
            {
                if (_config.VerboseLogging)
                    GameBridge.Log(LogLevel.Debug, string.Format(
                        "No safe placement for '{0}' after {1} attempt(s): {2}",
                        order.RuleName, _config.PlacementAttempts, rejection));

                // The commonest real refusal, and the one a player can
                // actually act on: too close, bad ground, no room. It was
                // already computed and then only whispered into a debug log
                // that VerboseLogging usually has switched off.
                Diary.Refuse(string.IsNullOrEmpty(rejection) ? "no safe placement" : rejection,
                             order.RuleName);
                return;
            }

            // Heading and drift share one direction, so a moving encounter
            // travels nose-first instead of sliding sideways.
            Vector3D heading = RandomUnitVector();
            double speed = rule.DriftSpeedMax > 0.0
                ? _rng.Range(rule.DriftSpeedMin, rule.DriftSpeedMax)
                : 0.0;

            // Drift planetside would just grind a hull along the terrain -
            // UNLESS the thing is in the air, or on wheels. A flyer is not
            // touching the ground; a rover is meant to be, and drives on
            // its own suspensions rather than being shoved.
            //
            // A ground vehicle keeps its rolled speed as a TARGET for the
            // drive keeper, but is not handed it as a velocity: pushing a
            // wheeled grid is what the wheels are for.
            double groundSpeed = driving ? speed : 0.0;
            if (order.Environment == Environment.Planet && !airborne) speed = 0.0;

            Vector3D up = GameBridge.GetNaturalGravity(placed);
            if (up.LengthSquared() > 0.0001)
            {
                up = -Vector3D.Normalize(up);

                // Keep the nose level with the ground rather than pointing
                // into it or at the sky.
                heading = Vector3D.Reject(heading, up);
                heading = heading.LengthSquared() < 0.001
                    ? Vector3D.Forward
                    : Vector3D.Normalize(heading);
            }
            else
            {
                up = Vector3D.Up;
            }

            // Ownership. A tag that is not in this world is an authoring
            // mistake, not a reason to skip the spawn - say so and go neutral.
            long owner = 0L;
            if (!string.IsNullOrEmpty(rule.Faction))
            {
                // Faction accepts a LIST - "FCTR,SPRT" takes the Factorum
                // where a world has them and the pirates where it does not.
                // That is how a rule can prefer a mod's faction without the
                // mod becoming a dependency.
                string tag = GameBridge.ResolveFactionTag(rule.Faction);

                if (string.IsNullOrEmpty(tag) || !GameBridge.TryGetFactionIdentity(tag, out owner))
                {
                    // An IMPORTED rule naming a faction this world has not
                    // created is the normal case for a content pack whose
                    // Factions.sbc did not mark it IsDefault. Make it,
                    // rather than spawning the pack's whole fleet neutral -
                    // an unowned warship cannot be at war with anybody, so
                    // every crime against it has no victim and none of the
                    // standing this mod runs on ever moves.
                    string wanted = FirstTag(rule.Faction);

                    if (rule.Imported && wanted.Length > 0 &&
                        GameBridge.EnsureNpcFaction(wanted, wanted + " (content pack)",
                                                    "Created by HopelessEncounters for an " +
                                                    "imported content pack.") &&
                        GameBridge.TryGetFactionIdentity(wanted, out owner))
                    {
                        GameBridge.Log(LogLevel.Info, string.Format(
                            "Created faction '{0}' for imported rule '{1}'. The pack's own " +
                            "Factions.sbc did not put it in this world, and its ships need " +
                            "an owner to be worth robbing.", wanted, rule.Name));
                    }
                    else
                    {
                        GameBridge.Log(LogLevel.Warn, string.Format(
                            "Rule '{0}' wants faction '{1}', and none of those tags exist in this " +
                            "world. Spawning neutral.", rule.Name, rule.Faction));
                        owner = 0L;
                    }
                }
            }

            // LET MES SPAWN ITS OWN CONTENT, IF IT IS HERE.
            //
            // The import is spawn GROUPS only - not behaviour, not
            // manipulation, not spawn-condition profiles - so a pack
            // encounter spawned by this mod is a lesser version of itself:
            // right hull, right faction, none of the AI its author wrote.
            //
            // When MES is connected it can do the job properly, so it is
            // asked to. This mod's OWN rules are never handed over; MES has
            // never heard of them, and they are the thing it is here for.
            if (_config.Mes != null &&
                MesLink.SpawnThroughMes(_config.Mes.SpawnPacksThroughMes,
                                        GameBridge.MesApiReady,
                                        MesLink.CameFromAPack(rule.Name, _config.Mes.NamePrefix)))
            {
                string group = MesLink.GroupBehind(rule.Name, _config.Mes.NamePrefix);
                if (GameBridge.MesSpawn(group, placed, heading, up, heading * speed, rule.Faction))
                {
                    // MES owns it from here: it tracks, flies and despawns
                    // it. Registering it as OUR encounter would mean two
                    // schedulers believing they are responsible for one
                    // grid, which is worse than not tracking it at all.
                    if (!order.IsEscort)
                    {
                        _state.SetLastFired(order.RuleName, now);
                        _state.LastGlobalSpawnSeconds = now;
                    }

                    if (_config.VerboseLogging)
                        GameBridge.Log(LogLevel.Debug, string.Format(
                            "Handed '{0}' to MES to spawn properly.", group));
                    return;
                }

                // MES refused - its own safety checks, a blacklist, or a
                // group it does not recognise. Fall through and spawn the
                // downgraded copy, which is what would have happened
                // anyway if MES were not installed.
                if (_config.VerboseLogging)
                    GameBridge.Log(LogLevel.Debug, string.Format(
                        "MES declined '{0}'; spawning it here instead.", group));
            }

            var req = new SpawnRequest
            {
                PrefabName = prefab,
                Position = placed,
                Forward = heading,
                Up = up,
                LinearVelocity = heading * speed,
                OwnerIdentityId = owner,
                BeaconName = string.IsNullOrEmpty(rule.BeaconName) ? null : rule.BeaconName,
                SpawnStatic = rule.SpawnStatic,
                RandomizeCargo = rule.RandomizeCargo
            };

            // Cooldowns are set at REQUEST time, not completion time. The spawn
            // is async; without this, several ticks could fire the same rule
            // while the first is still in flight.
            //
            // Escorts are exempt. They are part of somebody else's spawn, and
            // charging four guards against the GLOBAL cooldown would mean a
            // boss arriving silences the whole world for the next four
            // intervals.
            if (!order.IsEscort)
            {
                _state.SetLastFired(order.RuleName, now);
                _state.LastGlobalSpawnSeconds = now;
            }

            string ruleName = order.RuleName;
            string prefabName = prefab;
            Environment environment = order.Environment;
            string respondingTo = order.IsResponse ? order.RespondingTo : null;
            long parentId = order.ParentEncounterId;

            GameBridge.SpawnPrefabAsync(req, spawn =>
            {
                if (!spawn.Success)
                {
                    GameBridge.Log(LogLevel.Warn, string.Format(
                        "Spawn failed for rule '{0}' prefab '{1}': {2}",
                        ruleName, prefabName, spawn.FailureReason));
                    Diary.Refuse(string.IsNullOrEmpty(spawn.FailureReason)
                                     ? "the game refused the spawn"
                                     : spawn.FailureReason, ruleName);
                    return;
                }

                Diary.Succeeded(GameBridge.ElapsedSeconds, ruleName);

                var enc = new ActiveEncounter
                {
                    Id = _state.NextEncounterId++,
                    RuleName = ruleName,
                    PrefabName = prefabName,
                    ParentId = parentId,
                    SpawnedAtSeconds = GameBridge.ElapsedSeconds,
                    Position = spawn.ActualPosition,
                    LifetimeSeconds = rule != null ? rule.LifetimeSeconds : 0.0,

                    // A hunter remembers who it was sent after. Nothing
                    // else does, and a 0 here is what tells ReapHunters
                    // this is ordinary traffic rather than a pursuit.
                    QuarryIdentityId = IsHunterRule(ruleName) ? order.AnchorIdentityId : 0L,

                    // The course, recorded so the cruise keeper can fly it -
                    // and serialized, so a reload does not drop every
                    // aircraft in the world out of the sky.
                    CruiseAltitude = airborne ? cruiseAltitude : 0.0,
                    CruiseSpeed = airborne ? speed : 0.0,
                    CruiseHeading = airborne ? heading : Vector3D.Zero,

                    // The drive course, recorded for the same reason as the
                    // cruise course: a reload must not leave a convoy
                    // parked in a field for the rest of the save.
                    GroundSpeed = driving ? groundSpeed : 0.0,
                    GroundHeading = driving ? heading : Vector3D.Zero
                };
                for (int i = 0; i < spawn.GridEntityIds.Length; i++)
                    enc.GridEntityIds.Add(spawn.GridEntityIds[i]);

                enc.SiteName = NameSite(enc, rule);

                // Make it WORK. Until v0.41.0 this mod spawned a prefab and
                // then did nothing to it, which is why ships out of faction
                // packs arrived with no fuel, no ammunition and no owner -
                // "dead in space", as it was reported. See Provision.cs.
                CommissionEncounter(enc, rule, owner);
                SettleTurretPolicy(enc, rule);

                _state.Active.Add(enc);
                _state.IncrementTotalSpawns(ruleName);
                StampOrders(enc, rule);
                ApplyFlagChanges(rule.SetsFlagsOnSpawn, rule.ClearsFlagsOnSpawn, ruleName + " spawned");

                GameBridge.Log(LogLevel.Info, string.Format(
                    "Encounter #{0} '{1}'{2} registered: prefab '{3}' at {4:F0} ({5} grid(s)).",
                    enc.Id, enc.RuleName,
                    string.IsNullOrEmpty(respondingTo) ? "" : " [answering " + respondingTo + "]",
                    prefabName, enc.Position, enc.GridEntityIds.Count));

                // Report where the grid ACTUALLY came to rest, not where we
                // asked for it. A planetary encounter hovering in the sky is
                // otherwise invisible in the log.
                if (environment == Environment.Planet && !airborne && enc.GridEntityIds.Count > 0)
                {
                    GridInfo gi;
                    if (GameBridge.TryGetGrid(enc.GridEntityIds[0], out gi))
                    {
                        // MEASURE, then correct. Predicting the altitude did
                        // not work: the placement asks for a surface point
                        // plus an offset and the grid does not reliably end
                        // up there, which the log showed on every planetary
                        // spawn. So read where it actually is and move it.
                        double moved = 0.0, footing = 0.0;
                        for (int g = 0; g < enc.GridEntityIds.Count; g++)
                        {
                            double thisFooting;
                            moved += GameBridge.SettleOnGround(
                                enc.GridEntityIds[g],
                                rule.ClearanceOr(_config.PlanetSpawnAltitude),
                                out thisFooting);

                            if (g == 0) footing = thisFooting;
                        }

                        GridInfo after;
                        if (!GameBridge.TryGetGrid(enc.GridEntityIds[0], out after)) after = gi;

                        // Report the clearance UNDER THE HULL, which is the
                        // number a player can see, rather than the altitude
                        // of the grid origin - which on a large station can
                        // be tens of metres from anything solid and made the
                        // old log line read as fine while the thing hung in
                        // the air.
                        double clear = GameBridge.GetHullClearance(enc.GridEntityIds[0]);

                        GameBridge.Log(LogLevel.Info, string.Format(
                            "  '{0}' settled with {1:F1}m under its lowest block{2}, static={3}",
                            after.Name, clear,
                            Math.Abs(moved) < 0.01 ? "" :
                                (moved > 0.0 ? ", raised " + moved.ToString("F0") + "m"
                                             : ", lowered " + (-moved).ToString("F0") + "m"),
                            after.IsStatic));

                        // Complain only when it is STILL wrong after the
                        // correction, and say which way. Both directions are
                        // worth a line: buried is unusable, and hanging in
                        // the air is the bug a player actually reports.
                        // Only complain about burial the rule did not ASK for.
                        // A wreck with a negative clearance is buried on
                        // purpose and warning about it would be noise.
                        double want = rule.ClearanceOr(_config.PlanetSpawnAltitude);

                        // A prefab with an authored foundation is MEANT to
                        // read as buried - that is what the footings are
                        // for, and the game buries them too. Judging it by
                        // the gap under its lowest block would report every
                        // correctly placed outpost as ten metres underground.
                        // So the tolerance is widened by exactly the depth
                        // the author built.
                        if (clear < want - footing - 1.5)
                            GameBridge.Log(LogLevel.Warn, string.Format(
                                "  '{0}' ended {1:F1}m into the ground, deeper than the " +
                                "{2:F1}m this rule asked for{3}. Static={4}.",
                                after.Name, -clear, want,
                                footing > 1.0 ? " plus " + footing.ToString("F1") +
                                                "m of foundation" : "",
                                after.IsStatic));
                        else if (clear > want + 5.0 && footing <= 1.0)
                            GameBridge.Log(LogLevel.Warn, string.Format(
                                "  '{0}' is still {1:F1}m off the ground after settling, " +
                                "against a target of {2:F1}m. Static={3}.",
                                after.Name, clear, want, after.IsStatic));
                    }
                }

                // Airborne encounters get the opposite treatment: nothing
                // is lifted, and the first cruise update happens NOW rather
                // than up to CruiseIntervalSeconds later. Without this the
                // grid spends its first two seconds in free fall, which at
                // spawn is exactly when a player is looking at it.
                // Ground vehicles get their first drive order now, and
                // their first log line: a rover that never moves and never
                // explains itself is indistinguishable from a broken one.
                if (driving && enc.GridEntityIds.Count > 0)
                {
                    // A prefab saved as a station cannot be driven, and some
                    // are: Salvage_Planetary_RescueRover is a salvage TARGET
                    // its author made static. The rule says this thing has
                    // wheels, so the rule wins - otherwise the drive keeper
                    // sets every override correctly on a grid that physics
                    // will never move, and the failure reads as broken code.
                    int unlocked = 0;
                    for (int g = 0; g < enc.GridEntityIds.Count; g++)
                        if (GameBridge.MakeDynamic(enc.GridEntityIds[g])) unlocked++;

                    if (unlocked > 0)
                        GameBridge.Log(LogLevel.Info, string.Format(
                            "  '{0}' was saved as a station; {1} grid(s) unlocked so it can " +
                            "actually drive.", prefabName, unlocked));

                    int wheeled = DriveEncounter(enc);

                    GameBridge.Log(wheeled > 0 ? LogLevel.Info : LogLevel.Warn, string.Format(
                        "  '{0}' is on wheels at {1:F0} m/s ({2}/{3} grid(s) driving).{4}",
                        prefabName, enc.GroundSpeed, wheeled, enc.GridEntityIds.Count,
                        wheeled > 0 ? "" :
                        " Nothing on it has powered suspensions - it will sit there."));
                }

                // Staff it, if the rule asks for people.
                if (rule != null && rule.Personnel > 0)
                {
                    try { StaffEncounter(enc, rule); }
                    catch (Exception ex)
                    {
                        GameBridge.Log(LogLevel.Warn, "Staffing threw: " + ex.Message);
                    }
                }

                if (airborne && enc.GridEntityIds.Count > 0)
                {
                    int flying = FlyEncounter(enc);

                    GridInfo gi;
                    double clearance;
                    if (GameBridge.TryGetGrid(enc.GridEntityIds[0], out gi) &&
                        GameBridge.TryGetGroundClearance(enc.GridEntityIds[0], out clearance))
                    {
                        GameBridge.Log(LogLevel.Info, string.Format(
                            "  '{0}' is airborne at {1:F0}m over the terrain, holding {2:F0}m " +
                            "at {3:F0} m/s ({4}/{5} grid(s) flying).",
                            gi.Name, clearance, enc.CruiseAltitude, enc.CruiseSpeed,
                            flying, enc.GridEntityIds.Count));
                    }
                }

                // The economy hooks. These belong HERE and nowhere else: the
                // grids do not exist until the async spawn completes, so a
                // station cannot be stocked and a cargo run cannot be given a
                // course before this point.
                //
                // Guarded because a station that fails to open must not cost
                // the encounter its bookkeeping - it is already in _state and
                // already logged by the time we get here.
                try
                {
                    if (rule.IsStation) RegisterStation(enc, ruleName);
                    else if (rule.IsCargoRun)
                    {
                        // Load it BEFORE it is sent on its way, so what is
                        // aboard when somebody intercepts it is the manifest
                        // the crime system will say was stolen.
                        LoadHauler(enc, rule);
                        StartCargoRun(enc, ruleName);
                    }

                    if (_config.Crime.Enabled) RefreshWatchlist();
                }
                catch (Exception e)
                {
                    GameBridge.Log(LogLevel.Error, string.Format(
                        "Post-spawn economy step for '{0}' threw: {1}", ruleName, e.Message));
                }

                // Escorts last, and only for a parent - an escort never
                // brings escorts of its own, which is what stops a typo in
                // one rule from filling the sector.
                if (parentId == 0L)
                {
                    try { SpawnEscorts(rule, enc, environment); }
                    catch (Exception e)
                    {
                        GameBridge.Log(LogLevel.Error, string.Format(
                            "Escorts for '{0}' threw: {1}", ruleName, e.Message));
                    }
                }
            });
        }

        /// <summary>
        /// Work out, once, what is actually spawnable in this world, and stamp
        /// the answer onto the config so the scheduler never has to ask.
        ///
        /// A rule is unavailable when its own gates fail, OR when every prefab
        /// it could draw is gated out. The second half is the one that matters
        /// for the Vanilla+ / WeaponCore case: a rule whose only armed variant
        /// needs a framework nobody installed should go quiet rather than
        /// spawn a hull with holes where the turrets were.
        /// </summary>
        /// <summary>
        /// Give every tradeable thing in this world a market, including the
        /// things a mod added after this config was written.
        ///
        /// The catalogue is generated from the base game, which makes it
        /// coherent and makes it blind. Install an ore mod - Better Stone
        /// being the one most people run - and the ground starts yielding
        /// resources that no profile lists and no price covers. The player
        /// mines something the entire economy refuses to acknowledge, which
        /// reads as the mod being broken rather than as a gap in a table.
        ///
        /// So the item set is discovered the same way the prefab set is:
        /// asked of the world at load, priced from what the game itself
        /// says the thing is worth, and wired into the profiles that ought
        /// to want it. A modded ore ends up bought by the mining guild and
        /// the fence, at a price that respects whatever the mod declared.
        ///
        /// The reverse case matters too. A mod that RENAMES or removes an
        /// item leaves profile lines pointing at things this world does not
        /// have - stations advertising ore that cannot exist. Those lines
        /// are muted here rather than left to fail silently at the counter.
        /// </summary>
        private void AdoptWorldItems()
        {
            if (_config == null || _config.EconomyProfiles == null) return;

            var world = GameBridge.DiscoverItems();
            if (world.Count == 0) return;

            // ---- what is genuinely new ----
            var candidates = new List<GameBridge.ItemFacts>();
            for (int i = 0; i < world.Count; i++)
            {
                var f = world[i];

                // The vanilla economy's own flags: if the game says nobody
                // may order or offer it, it is not a trade good. That is
                // how the tool and decorative items stay out.
                if (!f.CanOrder && !f.CanOffer) continue;
                if (Catalogue.Find(f.Item) != null) continue;

                candidates.Add(f);
                if (candidates.Count >= MaxAdoptedItems) break;
            }

            // Price them from their RECIPES where the world has one.
            //
            // This matters most for the mod people actually run. Better
            // Stone's ores are mixtures - Kamacite yields iron, nickel and
            // cobalt; Electrum yields gold and silver - and what a mixture
            // is worth is not a matter of opinion. It is the value of what
            // comes out of it, and the refinery definition states exactly
            // that. Guessing from a category median would price a bag of
            // platinum ore the same as a bag of gravel.
            var derived = PriceFromRecipes(candidates);

            var adopted = new List<CatalogueEntry>();
            for (int i = 0; i < candidates.Count; i++)
            {
                var f = candidates[i];

                int fromRecipe;
                if (derived.TryGetValue(f.Item, out fromRecipe) && fromRecipe > 0)
                {
                    float vol = f.Volume;
                    int target; float restock;
                    Catalogue.StockForUnknown(fromRecipe, vol, out target, out restock);
                    adopted.Add(new CatalogueEntry(f.Item, f.Category, fromRecipe,
                                                   target, restock, vol));
                    continue;
                }

                adopted.Add(Catalogue.Adopt(f.Item, f.Category, f.MinimalPrice, f.Volume));
            }

            // ---- what has gone away ----
            int muted = 0;
            for (int p = 0; p < _config.EconomyProfiles.Count; p++)
            {
                var profile = _config.EconomyProfiles[p];
                if (profile == null) continue;

                for (int l = profile.Lines.Count - 1; l >= 0; l--)
                {
                    var line = profile.Lines[l];
                    if (line == null) { profile.Lines.RemoveAt(l); continue; }

                    if (GameBridge.ItemExists(line.Item)) continue;

                    profile.Lines.RemoveAt(l);
                    muted++;
                }
            }

            if (muted > 0)
                GameBridge.Log(LogLevel.Info, muted + " price-list line(s) name items this " +
                    "world does not have, and were dropped. A mod has renamed or removed them.");

            if (adopted.Count == 0) return;

            // ---- wire the new ones in ----
            //
            // Conservative on purpose. Everything gets BOUGHT somewhere -
            // that is the promise, and the fence exists to keep it - but
            // only ores and ingots are offered for sale, because a station
            // selling a modded component it has no recipe for is a claim
            // the world cannot back up.
            var market = Economy.FindProfile(_config.EconomyProfiles, "BlackMarket");
            var mining = Economy.FindProfile(_config.EconomyProfiles, "MiningStation");
            var trade = Economy.FindProfile(_config.EconomyProfiles, "TradeOutpost");
            var works = Economy.FindProfile(_config.EconomyProfiles, "Industrial");

            int wired = 0;
            for (int i = 0; i < adopted.Count; i++)
            {
                var e = adopted[i];
                bool ore = string.Equals(e.Category, "Ore", StringComparison.OrdinalIgnoreCase);
                bool ingot = string.Equals(e.Category, "Ingot", StringComparison.OrdinalIgnoreCase);

                // The fence takes anything. That is its entire service and
                // it is what guarantees a market for every new item.
                AddLine(market, e, StoreSide.Order, 0.7, 0.65);

                if (ore)
                {
                    AddLine(mining, e, StoreSide.Offer, 1.2, 0.90);
                    AddLine(trade, e, StoreSide.Order, 1.0, 0.80);
                    AddLine(works, e, StoreSide.Order, 0.8, 0.75);
                }
                else if (ingot)
                {
                    AddLine(mining, e, StoreSide.Offer, 1.0, 1.05);
                    AddLine(works, e, StoreSide.Order, 1.2, 1.00);
                }
                else
                {
                    AddLine(trade, e, StoreSide.Order, 0.5, 0.85);
                }
                wired++;
            }

            GameBridge.Log(LogLevel.Info, string.Format(
                "Adopted {0} item(s) this world defines but the catalogue did not: {1}{2}. " +
                "They are priced from the game's own numbers and every one of them has a buyer.",
                wired, Preview(adopted), adopted.Count > 6 ? " ..." : ""));
        }

        /// <summary>
        /// Work out what unknown items are worth from what they turn into.
        ///
        /// One pass per round, several rounds, because a chain can be more
        /// than one link long: a modded ore refines to a vanilla ingot
        /// (solvable at once), but a modded ore that refines to a MODDED
        /// ingot needs the ingot solved first.
        ///
        /// An ore is priced slightly UNDER the metal it yields. That is not
        /// a fudge - it is the whole reason refining is worth doing, and
        /// getting it backwards would mean the economy paid people to
        /// un-refine things.
        /// </summary>
        private Dictionary<string, int> PriceFromRecipes(List<GameBridge.ItemFacts> unknown)
        {
            var solved = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (unknown.Count == 0) return solved;

            var recipes = GameBridge.GetRecipes();
            if (recipes.Count == 0) return solved;

            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < unknown.Count; i++) wanted.Add(unknown[i].Item);

            for (int round = 0; round < 4; round++)
            {
                int gained = 0;

                for (int r = 0; r < recipes.Count; r++)
                {
                    var recipe = recipes[r];

                    // Only recipes that consume exactly one unknown thing.
                    // A recipe with two unknown inputs cannot be solved for
                    // either of them.
                    string subject = null;
                    double subjectAmount = 0.0;
                    bool ambiguous = false;

                    foreach (var input in recipe.Inputs)
                    {
                        if (!wanted.Contains(input.Key)) continue;
                        if (solved.ContainsKey(input.Key)) continue;
                        if (subject != null) { ambiguous = true; break; }
                        subject = input.Key;
                        subjectAmount = input.Value;
                    }
                    if (ambiguous || subject == null || subjectAmount <= 0.0) continue;

                    // All of this arithmetic happens in RAW production
                    // value, not in prices.
                    //
                    // Prices are compressed by an exponent, and compression
                    // is non-linear, which makes prices unsafe to add up:
                    // the curve lifts cheap things and pulls dear ones down.
                    // Summing them directly made a bag of iron ore worth
                    // more than a bag of platinum ore, because platinum ore
                    // yields very little platinum per unit and the sum lost
                    // the difference. Convert out, do the sum, convert back.
                    double otherInputValue = 0.0;
                    bool priceable = true;
                    foreach (var input in recipe.Inputs)
                    {
                        if (Crime.SameItem(input.Key, subject)) continue;

                        int p = KnownPrice(input.Key, solved);
                        if (p <= 0) { priceable = false; break; }
                        otherInputValue += Catalogue.RawOf(p) * input.Value;
                    }
                    if (!priceable) continue;

                    double outputValue = 0.0;
                    foreach (var output in recipe.Outputs)
                    {
                        int p = KnownPrice(output.Key, solved);
                        if (p <= 0) { priceable = false; break; }
                        outputValue += Catalogue.RawOf(p) * output.Value;
                    }
                    if (!priceable || outputValue <= 0.0) continue;

                    double perRaw = (outputValue - otherInputValue) / subjectAmount;
                    if (perRaw <= 0.0) continue;

                    // Under what it makes: refining has to pay, or the
                    // economy rewards running the factory backwards.
                    int price = Catalogue.Compress(perRaw * RefiningMargin);

                    solved[subject] = price;
                    gained++;
                }

                if (gained == 0) break;
            }

            if (solved.Count > 0)
                GameBridge.Log(LogLevel.Info, solved.Count + " unknown item(s) priced from " +
                    "their own recipes rather than guessed at.");

            return solved;
        }

        /// <summary>What an ore keeps of the value it yields. The rest is the refiner's.</summary>
        private const double RefiningMargin = 0.80;

        private static int KnownPrice(string item, Dictionary<string, int> solved)
        {
            var entry = Catalogue.Find(item);
            if (entry != null) return entry.Price;

            int p;
            return solved.TryGetValue(item, out p) ? p : 0;
        }

        /// <summary>Ceiling on adoptions, so a kitchen-sink modlist cannot bloat every station.</summary>
        private const int MaxAdoptedItems = 120;

        private static void AddLine(EconomyProfile profile, CatalogueEntry e,
                                    StoreSide side, double stockShare, double priceShare)
        {
            if (profile == null || e == null) return;

            for (int i = 0; i < profile.Lines.Count; i++)
            {
                var l = profile.Lines[i];
                if (l != null && l.Side == side &&
                    string.Equals(l.Item, e.Item, StringComparison.OrdinalIgnoreCase)) return;
            }
            profile.Lines.Add(Catalogue.Line(e, side, stockShare, priceShare));
        }

        private static string Preview(List<CatalogueEntry> list)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < list.Count && i < 6; i++)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(list[i].Item);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Adopt prefabs this config never named, from whatever content the
        /// world actually has.
        ///
        /// Run before the content gates, at load and on every /hope reload,
        /// so installing a ship pack and reloading is the whole procedure.
        /// Adopted entries are transient - they are re-derived every time
        /// rather than written back - so removing the mod removes its hulls
        /// without editing anything.
        ///
        /// What it does NOT do is retrofit anything already standing. A
        /// station that spawned yesterday keeps the hull it spawned with;
        /// discovery changes the pool that FUTURE spawns draw from. That is
        /// the same way every other content change in this mod behaves, and
        /// the alternative - swapping hulls under players - would be worse.
        /// </summary>
        private void RunDiscovery()
        {
            if (_config == null) return;

            int adoptedTotal = 0, rulesTouched = 0, blocked = 0, racks = 0;
            var sources = new List<string>();

            // The master switch, AND the neighbour check. Off means the mod
            // spawns exactly and only what the config names, which is what
            // it did before v0.33.0.
            //
            // THE SECOND HALF WAS MISSING HERE. Adoption uses Pattern=* over
            // every eligible rule, so a world with MES and its packs had this
            // mod adopting hulls MES was already spawning - MES starting
            // RivalAI and inhibitors from the blocks on the grid while this
            // mod wrote LinearVelocity to it. Two pilots, one aircraft.
            //
            // MesLink.ShouldAdoptModPrefabs has always said so; nothing
            // called it. The decision lives there, where it is tested, and
            // this asks rather than deciding again.
            if (!MesLink.ShouldAdoptModPrefabs(_config.AutoAdoptModPrefabs,
                                               _mesFrameworkPresent))
            {
                // Still clear last pass's adoptions, or turning the switch
                // off would leave the previous run's hulls in the lists.
                for (int i = 0; i < _config.Rules.Count; i++)
                {
                    var r = _config.Rules[i];
                    if (r == null) continue;
                    for (int p = r.Prefabs.Count - 1; p >= 0; p--)
                        if (r.Prefabs[p] != null && r.Prefabs[p].Discovered) r.Prefabs.RemoveAt(p);
                    if (r.Adopted != null) r.Adopted.Clear();
                }
                return;
            }

            for (int i = 0; i < _config.Rules.Count; i++)
            {
                var rule = _config.Rules[i];
                if (rule == null || rule.Discover == null || rule.Discover.Count == 0) continue;

                // Drop last pass's adoptions before re-deriving, or a
                // reload after removing a mod would keep its hulls.
                for (int p = rule.Prefabs.Count - 1; p >= 0; p--)
                {
                    var c = rule.Prefabs[p];
                    if (c != null && c.Discovered) rule.Prefabs.RemoveAt(p);
                }
                rule.Adopted.Clear();

                for (int d = 0; d < rule.Discover.Count; d++)
                {
                    var spec = rule.Discover[d];
                    if (spec == null || string.IsNullOrEmpty(spec.Pattern)) continue;
                    if (spec.MaxAdopted <= 0) continue;

                    // ==========================================================
                    //  NAMES FIRST, BLOCKS SECOND.
                    //
                    //  This used to be one call: walk the definition list and
                    //  read the blocks of the first 120 prefabs that matched.
                    //  Every shipped spec uses Pattern="*", which matches
                    //  everything, so "the first 120" was decided by
                    //  enumeration order and nothing else. On a real world
                    //  with 129 mods that meant one pack - "(ACI)", first
                    //  because of its leading parenthesis - was handed all 104
                    //  rules, 15 distinct hulls between them, and the log said
                    //  "adopted 6 prefab(s)" every time.
                    //
                    //  So the pool is now read WHOLE, by name, which is free;
                    //  Salvage picks a shortlist that suits this rule and is
                    //  shared fairly between packs; and only that shortlist
                    //  has its blocks read. The expensive step is bounded by
                    //  what we actually intend to use rather than deciding
                    //  what we are allowed to see.
                    // ==========================================================
                    var pool = GameBridge.GetPrefabNames(null);
                    var eligible = new List<string>();
                    for (int n = 0; n < pool.Count; n++)
                        if (PrefabDiscovery.Matches(pool[n], spec.Pattern))
                            eligible.Add(pool[n]);

                    // Ask for more than we need: the shape filters below will
                    // reject some, and a shortlist exactly the size of the
                    // budget would leave a rule short every time one fails.
                    int shortlistSize = spec.MaxAdopted * ShortlistOversample;
                    var shortlist = Salvage.Shortlist(eligible, rule.Name,
                                                      Salvage.WantedFor(rule.Name),
                                                      shortlistSize);

                    var found = new List<GameBridge.PrefabFacts>();
                    for (int s = 0; s < shortlist.Count; s++)
                    {
                        GameBridge.PrefabFacts pf;
                        if (GameBridge.TryGetPrefabFacts(shortlist[s], out pf)) found.Add(pf);
                    }

                    if (!_poolDescribed)
                    {
                        _poolDescribed = true;
                        // Say what this pool IS. It counts every prefab in
                        // the world that matched a rule's pattern, and almost
                        // all of those are vanilla hulls, which discovery
                        // deliberately never adopts - they are curated onto
                        // rules by hand already. Without that sentence this
                        // line reads as a contradiction of the "found nothing
                        // to adopt" line that follows it, which is how it
                        // read in David's log on 2026-10-19.
                        GameBridge.Log(LogLevel.Info,
                            "Adoption pool: " + Salvage.DescribePool(eligible) +
                            ". That is everything matching a rule's pattern, " +
                            "vanilla included - vanilla is curated by hand and " +
                            "never adopted, so this is the search space, not a " +
                            "count of what will be taken.");
                    }

                    int taken = 0;
                    for (int f = 0; f < found.Count && taken < spec.MaxAdopted; f++)
                    {
                        var facts = found[f];

                        // Vanilla is already curated by hand onto these rules.
                        // See PrefabDiscovery.ModdedOnly for why that matters.
                        if (spec.ModdedOnly && !facts.IsModded) continue;

                        if (spec.RequireStore && !facts.HasStore) continue;
                        if (spec.RequireNavigation && !facts.CanNavigate) continue;
                        if (spec.RequireCargo && !facts.HasCargo) continue;
                        if (spec.RequireWeapons && !facts.HasWeapons) continue;

                        // Judged by the same number the atmosphere gate will
                        // judge it by a moment later, so an ion hull is never
                        // adopted and then immediately muted - which would
                        // spend the rule's adoption budget on nothing and
                        // fill the log with contradictions.
                        if (spec.RequireAtmosphere &&
                            facts.AtmosphericFraction < _config.MinAtmosphericThrustFraction)
                            continue;

                        if (facts.BlockCount < spec.MinBlocks) continue;
                        if (spec.MaxBlocks > 0 && facts.BlockCount > spec.MaxBlocks) continue;
                        if (spec.MaxRadius > 0.0 && facts.Radius > spec.MaxRadius) continue;

                        // A DISPLAY RACK IS NOT A SHIP.
                        //
                        // A block mod ships one demo grid per block, forty
                        // identical corner blocks in a wall, named after the
                        // block - and every count above waves it through,
                        // because forty blocks is forty blocks. A live world
                        // gave ExpeditionCaretaker Symm-InvCorner,
                        // Symm-InvHalfSlope and Symm-IonThruster that way.
                        // Variety is what tells them apart; see
                        // PrefabDiscovery.MinBlockVariety for the numbers.
                        if (spec.MinBlockVariety > 0 &&
                            facts.BlockVariety < spec.MinBlockVariety) { racks++; continue; }

                        if (spec.StaticOnly.Length > 0)
                        {
                            bool wantStatic = spec.StaticOnly.StartsWith("t",
                                StringComparison.OrdinalIgnoreCase);
                            if (facts.IsStatic != wantStatic) continue;
                        }

                        // Somebody's test grid, caught by name because no
                        // shape filter can catch it - a test grid is often
                        // perfectly well formed. Two lists: the world's, and
                        // whatever this spec adds on top.
                        if (PrefabDiscovery.Blocked(facts.Name, _config.DiscoveryBlocklist)) { blocked++; continue; }
                        if (PrefabDiscovery.Blocked(facts.Name, spec.Exclude)) { blocked++; continue; }

                        // Never shadow a hull the author named by hand.
                        if (AlreadyListed(rule, facts.Name)) continue;

                        rule.Prefabs.Add(new PrefabChoice(facts.Name, spec.Weight)
                        {
                            Discovered = true
                        });
                        rule.Adopted.Add(facts.Name);

                        if (!string.IsNullOrEmpty(facts.ModName) && !sources.Contains(facts.ModName))
                            sources.Add(facts.ModName);

                        taken++;
                    }

                    if (taken > 0)
                    {
                        adoptedTotal += taken;
                        GameBridge.Log(LogLevel.Info, string.Format(
                            "Rule '{0}' adopted {1} prefab(s) matching '{2}': {3}",
                            rule.Name, taken, spec.Pattern,
                            string.Join(", ", rule.Adopted.ToArray())));
                    }
                }

                if (rule.Adopted.Count > 0) rulesTouched++;
            }

            if (adoptedTotal > 0)
            {
                GameBridge.Log(LogLevel.Info, string.Format(
                    "Discovery adopted {0} prefab(s) across {1} rule(s){2}. They spawn as their " +
                    "rule's faction, so they are inside the economy and the law like anything " +
                    "else. /hope ships lists them; set AutoAdoptModPrefabs false to stop.",
                    adoptedTotal, rulesTouched,
                    sources.Count > 0 ? " from " + string.Join(", ", sources.ToArray()) : ""));
            }
            else if (blocked == 0)
            {
                // Worth saying. A player who installed a ship pack expecting
                // to see it wants to know the pass ran and found nothing,
                // rather than wondering whether the feature exists.
                GameBridge.Log(LogLevel.Info,
                    "Discovery found no mod prefabs to adopt. Either no ship mod is loaded, or " +
                    "its hulls did not fit any rule's shape filters. /hope ships shows what is " +
                    "in the world and why it was or was not taken.");
            }

            if (blocked > 0)
                GameBridge.Log(LogLevel.Info, string.Format(
                    "Discovery skipped {0} prefab(s) whose names matched the blocklist - test " +
                    "grids, respawn pods and the like. Edit DiscoveryBlocklist to change that.",
                    blocked));

            if (racks > 0)
                GameBridge.Log(LogLevel.Info, string.Format(
                    "Discovery skipped {0} prefab(s) built from too few kinds of block to be " +
                    "anything somebody flew - block mods ship a demo grid per block and they " +
                    "are not encounters. Lower MinBlockVariety on a rule's Discover entry to " +
                    "take them anyway.", racks));
        }


        /// <summary>
        /// Cap on how many matches one pattern may pull in. Prefab grids are
        /// read lazily off disk, so an unbounded scan of a heavily modded
        /// world is a visible hitch at load.
        /// </summary>
        /// <summary>
        /// How many candidates to shortlist per adoption slot.
        ///
        /// The shape filters below - cargo, weapons, block count, radius,
        /// atmosphere - reject a fair proportion of any pool, so asking for
        /// exactly the budget leaves a rule short whenever one fails. Four
        /// times over is enough that a rule fills up without reading four
        /// times as many prefabs as it needs.
        /// </summary>
        private const int ShortlistOversample = 4;

        /// <summary>Logged once, so a server owner can see how much the
        /// world actually offers rather than only what was taken.</summary>
        private bool _poolDescribed;

        private const int DiscoveryScanCap = 120;

        private static bool AlreadyListed(EncounterRule rule, string prefabName)
        {
            for (int i = 0; i < rule.Prefabs.Count; i++)
            {
                var c = rule.Prefabs[i];
                if (c != null && string.Equals(c.Name, prefabName,
                                               StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private void RefreshContentGates()
        {
            if (_config == null) return;

            // Adopt first, gate second: a hull discovered this pass has to
            // go through the same mod, block and existence checks as one
            // the author typed.
            try { RunDiscovery(); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "Prefab discovery failed: " + e.Message);
            }

            try { AdoptWorldItems(); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "Item discovery failed: " + e.Message);
            }

            int mutedRules = 0, mutedPrefabs = 0;

            for (int i = 0; i < _config.Rules.Count; i++)
            {
                var rule = _config.Rules[i];
                if (rule == null) continue;

                // ---- per-prefab gates ----
                bool anyUsable = false;
                int storeless = 0;
                int missingPrefabs = 0;
                int ionGrounded = 0;
                for (int p = 0; p < rule.Prefabs.Count; p++)
                {
                    var choice = rule.Prefabs[p];
                    if (choice == null) continue;

                    choice.Available = ChoiceAvailable(choice);

                    // A prefab that does not exist in this world.
                    //
                    // Nothing checked this before, which meant a config
                    // naming a mod's hulls without a RequiresMods gate did
                    // not go quiet when the mod was absent - it went on
                    //selecting them and failing at spawn time, once per
                    // attempt, forever. Skipping is the correct answer and
                    // it is also what makes discovery safe: an adopted name
                    // stops being used the moment its mod is removed.
                    if (choice.Available && !GameBridge.PrefabExists(choice.Name))
                    {
                        choice.Available = false;
                        missingPrefabs++;
                    }

                    // A station prefab with no store block is FINE.
                    //
                    // It was not fine under the credits economy, where the
                    // store block was the shop and a prefab without one was
                    // a building that could not trade. Hopecoin moved the
                    // stock into the profile and the till into chat, so the
                    // block is now a sign. Counted, so /hope stations can say
                    // which stations have one; never excluded, because
                    // excluding them threw away most of the good station
                    // prefabs in the game - P5_ProspectingStation among them.
                    if (choice.Available && rule.IsStation &&
                        !GameBridge.PrefabHasStore(choice.Name))
                        storeless++;

                    // A cargo run needs something that can fly - a remote
                    // control, or at least the AI flight block every vanilla
                    // hauler carries. A pure wreck would just sit there.
                    if (choice.Available && rule.IsCargoRun &&
                        !GameBridge.PrefabCanNavigate(choice.Name))
                    {
                        choice.Available = false;
                        GameBridge.Log(LogLevel.Warn, string.Format(
                            "Cargo rule '{0}': prefab '{1}' has nothing that could fly it. " +
                            "Skipping it. Run /hope ships to see what can.", rule.Name, choice.Name));
                    }

                    // A hull that cannot fly in atmosphere, on a rule that
                    // flies in atmosphere.
                    //
                    // Ion thrusters are nearly dead down there, so an
                    // ion-only ship on a planetary flight rule sags into the
                    // terrain or hangs under the cruise keeper - which reads
                    // as a bug in this mod, and was reported as one. The
                    // check is the game's own thruster numbers, so a modded
                    // thruster is judged by its own definition rather than
                    // by its name.
                    if (choice.Available && rule.IsAirborne &&
                        rule.Environment != Environment.Space &&
                        _config.MinAtmosphericThrustFraction > 0.0)
                    {
                        double atmo = GameBridge.PrefabAtmosphericFraction(choice.Name);
                        if (atmo < _config.MinAtmosphericThrustFraction)
                        {
                            choice.Available = false;
                            ionGrounded++;
                            GameBridge.Log(LogLevel.Info, string.Format(
                                "Rule '{0}': '{1}' keeps only {2:P0} of its thrust in " +
                                "atmosphere, so it cannot fly there. Skipped for this " +
                                "planetary rule - it is space-worthy, not a flyer.",
                                rule.Name, choice.Name, atmo));
                        }
                    }

                    if (!choice.Available) mutedPrefabs++;
                    else if (choice.Weight > 0f) anyUsable = true;
                }

                if (ionGrounded > 0 && !anyUsable)
                    GameBridge.Log(LogLevel.Warn, string.Format(
                        "Planetary flight rule '{0}' has NO hull that can fly in " +
                        "atmosphere - all {1} of its prefabs are ion-powered. The rule is " +
                        "off. Give it atmospheric or hydrogen hulls, or lower " +
                        "MinAtmosphericThrustFraction.", rule.Name, ionGrounded));

                if (missingPrefabs > 0)
                    GameBridge.Log(LogLevel.Info, string.Format(
                        "Rule '{0}': {1} prefab(s) are not present in this world and were " +
                        "skipped. Install the content that provides them, or remove them " +
                        "from the config.", rule.Name, missingPrefabs));

                if (rule.IsStation && storeless > 0 && _config.VerboseLogging)
                {
                    GameBridge.Log(LogLevel.Info, string.Format(
                        "Station rule '{0}': {1} of its prefab(s) have no store block. They " +
                        "still trade - stock is virtual and /hope buy needs no block - but " +
                        "their catalogue goes to the LCDs only.", rule.Name, storeless));
                }

                // ---- whole-rule gates ----
                bool ruleOk = true;
                string why = null;

                if (rule.RequiresMods.Count > 0 &&
                    !GameBridge.HasAnyWorkshopMod(rule.RequiresMods.ToArray()))
                {
                    ruleOk = false;
                    why = "none of its RequiresMods are installed";
                }
                else if (rule.BlockedByMods.Count > 0 &&
                         GameBridge.HasAnyWorkshopMod(rule.BlockedByMods.ToArray()))
                {
                    ruleOk = false;
                    why = "a BlockedByMods entry is installed";
                }
                else if (rule.RequiresBlocks.Count > 0 &&
                         !GameBridge.HasAllBlockSubtypes(rule.RequiresBlocks.ToArray()))
                {
                    ruleOk = false;
                    why = "a required block subtype is not loaded";
                }
                else if (rule.Prefabs.Count > 0 && !anyUsable)
                {
                    // A spawn group is the fallback content source, so this is
                    // only fatal when there is no group to fall back to.
                    if (string.IsNullOrEmpty(rule.SpawnGroup))
                    {
                        ruleOk = false;
                        why = "every prefab it could draw is gated out";
                    }
                }

                // A role has to be believable. A warden patrol fielding a
                // rescue rover is not broken, but a rescue rover has no
                // weapons and no business being the law. Checked here
                // because this pass already runs after everything - the
                // content scan, adoption, discovery - so it sees the FULL
                // set of hulls the world can offer, including whatever a
                // ship pack added since the last load.
                if (ruleOk && _config.RoleEquipmentCheck)
                {
                    FitRoleToHulls(rule);
                    if (rule.RoleUnfit.Length > 0 && string.IsNullOrEmpty(rule.SpawnGroup))
                    {
                        ruleOk = false;
                        why = "nothing in this world has " + rule.RoleUnfit +
                              ", which this role needs to make any sense";
                    }
                }

                rule.ContentAvailable = ruleOk;
                if (!ruleOk)
                {
                    mutedRules++;
                    GameBridge.Log(LogLevel.Info,
                        "Rule '" + rule.Name + "' is inactive in this world: " + why + ".");
                }
            }

            if (mutedRules > 0 || mutedPrefabs > 0)
            {
                GameBridge.Log(LogLevel.Info, string.Format(
                    "Content gates: {0} rule(s) and {1} prefab variant(s) unavailable here.",
                    mutedRules, mutedPrefabs));
            }
        }

        private bool ChoiceAvailable(PrefabChoice choice)
        {
            if (choice.BlockingModIds.Length > 0 &&
                GameBridge.HasAnyWorkshopMod(choice.BlockingModIds)) return false;

            if (choice.RequiredModIds.Length > 0 &&
                !GameBridge.HasAnyWorkshopMod(choice.RequiredModIds)) return false;

            if (choice.RequiredBlockNames.Length > 0 &&
                !GameBridge.HasAllBlockSubtypes(choice.RequiredBlockNames)) return false;

            return true;
        }

        /// <summary>Human-readable content status, for /hope mods.</summary>
        public string DescribeContent()
        {
            var sb = new StringBuilder();
            sb.AppendLine(string.Format("Workshop mods in this world: {0}", GameBridge.WorldModCount));
            sb.AppendLine(string.Format("Block subtypes loaded: {0}",
                GameBridge.BlockScanAvailable ? GameBridge.BlockSubtypeCount.ToString()
                                              : "scan unavailable - gates assume present"));

            var ids = GameBridge.GetWorldModIds();
            if (ids.Count > 0)
            {
                sb.AppendLine("Ids (paste one into RequiresMods):");
                var line = new StringBuilder();
                for (int i = 0; i < ids.Count; i++)
                {
                    if (line.Length > 0) line.Append(", ");
                    line.Append(ids[i]);
                    if (line.Length > 70) { sb.AppendLine("  " + line); line.Length = 0; }
                }
                if (line.Length > 0) sb.AppendLine("  " + line);
            }

            if (_config == null) return sb.ToString().TrimEnd();

            int off = 0;
            for (int i = 0; i < _config.Rules.Count; i++)
            {
                var r = _config.Rules[i];
                if (r == null || r.ContentAvailable) continue;
                if (off == 0) sb.AppendLine("Rules inactive in this world:");
                sb.AppendLine("  " + r.Name);
                off++;
            }
            if (off == 0) sb.AppendLine("Every rule has the content it needs.");

            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// Weighted pick from the rule's own list, or uniform from a spawn
        /// group when the rule has no list of its own. Returns null when there
        /// is nothing to spawn, having already said why.
        ///
        /// Weights let one rule carry a common case and a rare one - a cargo
        /// run that is occasionally escorted - without splitting it into two
        /// rules that would then need their own cooldowns and caps.
        /// </summary>
        private string PickPrefab(EncounterRule rule, SpawnOrder order)
        {
            if (rule.Prefabs != null && rule.Prefabs.Count > 0)
            {
                // Two tiers. Anything gated and available wins; entries marked
                // Fallback are only reached when nothing else is. That is what
                // makes one rule work for a Vanilla+ world, a WeaponCore world
                // and a stock world without the author enumerating every
                // combination: mark the stock variant Fallback and let the
                // modded variants claim the slot when their mod is present.
                string picked = PickFromTier(rule, false);
                if (picked != null) return picked;

                picked = PickFromTier(rule, true);
                if (picked != null) return picked;

                GameBridge.Log(LogLevel.Warn, string.Format(
                    "Rule '{0}' has prefabs but none are usable here - every entry is either " +
                    "weighted zero or gated out by a missing mod.", rule.Name));

                if (string.IsNullOrEmpty(order.SpawnGroup)) return null;
            }

            var group = GameBridge.GetPrefabsInGroup(order.SpawnGroup);
            if (group.Count == 0)
            {
                GameBridge.Log(LogLevel.Warn, string.Format(
                    "Rule '{0}' has no Prefabs and spawn group '{1}' has none either. Skipping.",
                    rule.Name, order.SpawnGroup));
                return null;
            }

            return group[_rng.NextIndex(group.Count)];
        }

        /// <summary>
        /// Weighted pick restricted to one tier. Returns null when the tier is
        /// empty, which is how the caller knows to try the next one.
        /// </summary>
        /// <summary>
        /// The rule's best hull for flying in atmosphere, or null if it has
        /// none.
        ///
        /// Reached only when the weighted pick came back with something that
        /// cannot hold altitude where this spawn is going. Weights decide
        /// which hull is TYPICAL; they cannot decide which is possible, and
        /// a rule whose common hull is ion and whose rare one is atmospheric
        /// should fly the rare one rather than not spawn - so this walks
        /// every entry in weight order and takes the first that qualifies.
        ///
        /// It does not re-roll. A second roll would sometimes return the
        /// same unusable hull and make the fix intermittent, which is the
        /// worst possible shape for a bug that has already been reported
        /// once.
        /// </summary>
        private string PickSuitablePrefab(EncounterRule rule, SpawnOrder order,
                                          out double bestFraction)
        {
            bestFraction = 0.0;
            if (rule.Prefabs == null || rule.Prefabs.Count == 0) return null;

            bool wantAtmosphere = order.Environment == Environment.Planet;

            string best = null;
            for (int i = 0; i < rule.Prefabs.Count; i++)
            {
                var c = rule.Prefabs[i];
                if (c == null || !c.Available || c.Weight <= 0f) continue;
                if (!HullSuitsSpawn(rule, order, c.Name)) continue;

                double score = wantAtmosphere
                    ? GameBridge.PrefabAtmosphericFraction(c.Name)
                    : GameBridge.PrefabVacuumFraction(c.Name);

                if (best == null || score > bestFraction)
                {
                    best = c.Name;
                    bestFraction = score;
                }
            }

            if (best != null && _config.VerboseLogging)
                GameBridge.Log(LogLevel.Debug, string.Format(
                    "Rule '{0}': swapped to '{1}' ({2:P0} usable thrust) for a {3} spawn.",
                    rule.Name, best, bestFraction, order.Environment));

            return best;
        }

        /// <summary>
        /// Is this hull suited to the environment this spawn resolved to?
        ///
        /// The two game-side facts are read here; the judgement itself is in
        /// Flight, where a harness can reach it.
        ///
        /// "Steers itself" is anything the mod expects to CHOOSE where it
        /// goes - a cargo run flying a course, a hunter closing on a player,
        /// an escort holding station. Drift alone does not count: the mod
        /// applies drift as a velocity, so a hull with no working thrusters
        /// still drifts convincingly. A derelict is meant to be adrift.
        /// </summary>
        private bool HullSuitsSpawn(EncounterRule rule, SpawnOrder order, string prefab)
        {
            bool steers = rule.IsCargoRun || order.IsEscort || IsHunterRule(rule.Name);

            return Flight.HullSuitsEnvironment(
                order.Environment,
                rule.IsAirborne, rule.IsGroundVehicle, rule.IsStation, steers,
                GameBridge.PrefabAtmosphericFraction(prefab),
                GameBridge.PrefabVacuumFraction(prefab),
                _config.MinAtmosphericThrustFraction);
        }

        private string PickFromTier(EncounterRule rule, bool fallbackTier)
        {
            double total = 0.0;
            for (int i = 0; i < rule.Prefabs.Count; i++)
            {
                var c = rule.Prefabs[i];
                if (c == null || !c.Available || c.Weight <= 0f) continue;
                if (c.Fallback != fallbackTier) continue;
                total += c.Weight;
            }

            if (total <= 0.0) return null;

            double roll = _rng.NextDouble() * total;
            double acc = 0.0;
            for (int i = 0; i < rule.Prefabs.Count; i++)
            {
                var c = rule.Prefabs[i];
                if (c == null || !c.Available || c.Weight <= 0f) continue;
                if (c.Fallback != fallbackTier) continue;

                acc += c.Weight;
                if (roll <= acc) return c.Name;
            }

            // Float drift guard - last eligible entry in the tier.
            for (int i = rule.Prefabs.Count - 1; i >= 0; i--)
            {
                var c = rule.Prefabs[i];
                if (c == null || !c.Available || c.Weight <= 0f) continue;
                if (c.Fallback != fallbackTier) continue;
                return c.Name;
            }
            return null;
        }

        /// <summary>
        /// The Scheduler proposes a point. This turns it into somewhere a grid
        /// will survive being dropped: on the surface for planet rules, clear
        /// of terrain, other grids, players and existing encounters either way.
        ///
        /// Retries with jitter instead of giving up on the first rejection -
        /// one unlucky candidate should not cost the whole tick.
        /// </summary>
        /// <param name="flightAltitude">
        /// Above zero, the encounter is AIRBORNE: it is placed this far above
        /// the terrain rather than resting on it, and the ground drop is
        /// irrelevant because nothing is touching the ground. Zero is the
        /// ordinary ground placement everything used before traffic existed.
        /// </param>
        private bool TryFindPlacement(SpawnOrder order, string prefabName, bool stationary,
                                      double prefabRadius,
                                      double groundDrop, double flightAltitude,
                                      out Vector3D placed, out string rejection)
        {
            placed = Vector3D.Zero;
            rejection = "no attempts made";

            double clearance = prefabRadius + _config.PlacementClearanceMargin;

            for (int attempt = 0; attempt < _config.PlacementAttempts; attempt++)
            {
                var candidate = order.CandidatePosition;

                // Every attempt after the first moves, otherwise we retest the
                // same rejected point six times and call it diligence.
                if (attempt > 0)
                    candidate += RandomUnitVector() * _rng.Range(clearance, order.SearchRadius);

                // Which way is "probably open" from the candidate, for the
                // voxel test further down. On a planet this becomes the local
                // up; in space there is no up, and world Up is as good as any
                // other direction because the test only needs A reference
                // point, not the best one.
                Vector3D voxelHintOffset = Vector3D.Up;

                if (order.Environment == Environment.Planet)
                {
                    var surface = GameBridge.GetSurfacePoint(candidate);
                    var gravity = GameBridge.GetNaturalGravity(surface);
                    if (gravity.LengthSquared() < 0.0001)
                    {
                        rejection = "no gravity at candidate";
                        continue;
                    }

                    // Is this a body anyone could build on?
                    //
                    // GetSurfacePoint projects onto whatever the engine calls
                    // the closest planet, and that set includes bodies that are
                    // planets only in the sense that they are MyPlanet
                    // entities. A black hole is one. A star is one. Both pass
                    // every check above this line -- they have a surface, they
                    // have gravity, the altitude comes out right -- and an
                    // outpost on either is destroyed the moment it exists.
                    //
                    // Checked by gravity rather than by name so it holds for
                    // planet mods nobody has written yet.
                    if (_config.MaxPlacementGravityG > 0.0)
                    {
                        double g = gravity.Length() / 9.81;
                        if (g > _config.MaxPlacementGravityG)
                        {
                            rejection = "surface gravity " + g.ToString("F1") + "g exceeds the " +
                                        _config.MaxPlacementGravityG.ToString("F1") +
                                        "g placement cap";
                            continue;
                        }
                    }

                    var up = -Vector3D.Normalize(gravity);
                    voxelHintOffset = up;

                    // Up from the surface by the configured altitude PLUS
                    // however far this hull hangs below its own origin.
                    //
                    // The altitude alone is not enough and the prefab RADIUS
                    // is too much - a sphere around a wide flat station is
                    // mostly air, and adding it parks the thing in the sky.
                    // What is wanted is the measured distance from the origin
                    // to the lowest block, which is what groundDrop is.
                    // Airborne placement takes the flight altitude and adds
                    // the drop on top, for the same reason the ground case
                    // does: the altitude is the height of the hull's LOWEST
                    // point, and the position being set is the origin.
                    // Airborne keeps the old arithmetic: the altitude is
                    // the height of the hull's LOWEST point, so the drop is
                    // added to put the origin there. A flyer has no
                    // foundation to bury and nothing under it to rest on.
                    //
                    // On the GROUND it is different, and getting it wrong is
                    // what put buildings in the air. GroundPlacementLift
                    // holds the rule: a hull with authored footings goes
                    // origin-on-the-surface the way Keen places one, and only
                    // a hull without them is lifted by its drop.
                    double want = flightAltitude > 0.0
                        ? flightAltitude + groundDrop
                        : GameBridge.GroundPlacementLift(
                              prefabName, _config.PlanetSpawnAltitude);

                    // Is this ground anyone could build on?
                    //
                    // Keen's answer, and it is a refusal rather than a
                    // correction: MyPlanetSurfacePlacement.CheckEdgeSlopes
                    // samples the terrain around a candidate and REJECTS the
                    // site when it is too uneven, roughly 14 degrees. That is
                    // why vanilla installations sit flush - the only ground
                    // they are ever built on is ground flat enough for
                    // origin-on-the-surface to look right.
                    //
                    // Without it, a fifty-metre building lands across a gully
                    // and no amount of arguing about which corner to measure
                    // produces a good answer. Only stationary hulls care:
                    // a flyer is not touching the ground and a rover drives
                    // off whatever it landed on.
                    if (stationary && _config.MaxPlacementSlope > 0.0)
                    {
                        double rough = GameBridge.SurfaceRoughness(surface, prefabRadius);
                        if (rough > _config.MaxPlacementSlope)
                        {
                            rejection = "ground too uneven here (" +
                                        (Math.Asin(Math.Min(1.0, rough)) * 180.0 / Math.PI)
                                            .ToString("F0") + " degrees across the footprint)";
                            continue;
                        }
                    }

                    candidate = surface + up * want;

                    // Verify rather than trust. GetSurfacePoint can land on a
                    // slope or an overhang, and a grid spawned inside a hill
                    // is a grid that explodes on the first physics step.
                    // Verify against where the ORIGIN should now be, which
                    // is the altitude plus the drop. Checking the bare
                    // altitude would reject every hull with an overhang -
                    // most large stations - and leave the rule silently
                    // unable to place anything at all.
                    double altitude = GameBridge.GetAltitude(candidate);

                    // The airborne tolerance is proportional and tight; the
                    // ground one is loose because a hull resting on a slope
                    // legitimately measures anywhere in a wide band. Up here
                    // there is no slope to argue with - a reading well off
                    // the request means the surface point was not under the
                    // candidate, and the next attempt is a better bet.
                    if (flightAltitude > 0.0)
                    {
                        if (altitude < want * 0.7 || altitude > want * 1.4 + 50.0)
                        {
                            rejection = "flight altitude check failed (" + altitude.ToString("F0") +
                                        "m, wanted about " + want.ToString("F0") + "m)";
                            continue;
                        }
                    }
                    else if (altitude < want * 0.5 || altitude > want * 3.0 + 10.0)
                    {
                        rejection = "altitude check failed (" + altitude.ToString("F0") +
                                    "m, wanted about " + want.ToString("F0") + "m)";
                        continue;
                    }
                }
                else if (order.Environment == Environment.Space)
                {
                    if (GameBridge.IsInNaturalGravity(candidate))
                    {
                        rejection = "candidate is inside a gravity well";
                        continue;
                    }
                }

                // Never drop an encounter on a player, whatever the rule's
                // MinPlayerDistance said about the anchor specifically. That
                // number is about the anchor; this is about everyone else.
                double toPlayer = GameBridge.DistanceToNearestPlayer(candidate);
                if (toPlayer < clearance)
                {
                    rejection = "player within " + toPlayer.ToString("F0") + "m";
                    continue;
                }

                if (!IsSeparatedFromEncounters(candidate, clearance))
                {
                    rejection = "too close to a live encounter";
                    continue;
                }

                // A world with a boundary refuses the spawn silently and
                // leaves nothing behind to read. Ask first, and name it.
                // Unlimited worlds and a thrown call both answer true, so
                // this costs nothing on the ordinary save.
                if (!GameBridge.IsPointInsideWorld(candidate))
                {
                    rejection = "outside the world boundary (safe half extent " +
                                GameBridge.WorldSafeHalfExtentMetres().ToString("F0") + "m)";
                    continue;
                }

                string blocker;
                if (!GameBridge.IsAreaClear(candidate, clearance, out blocker))
                {
                    rejection = "blocked by " + blocker;
                    continue;
                }

                // IsAreaClear finds ENTITIES. Terrain is not an entity, so a
                // candidate buried in a hill passes it. The altitude checks
                // above are a projection and GetSurfacePoint can land on an
                // overhang - this asks the voxel storage itself.
                //
                // The hint is a point we believe is open: on a planet,
                // further out along the same up vector; in space, the
                // candidate pushed away from the nearest voxel is not known
                // here, so the clearance above the candidate is used. The
                // hint only steers the engine's walk outward; a wrong hint
                // costs accuracy in `escape`, never a wrong answer to
                // "inside?".
                Vector3D voxelHint = candidate + voxelHintOffset * (clearance + 1.0);
                Vector3D escape;
                if (GameBridge.IsInsideVoxel(candidate, voxelHint, out escape))
                {
                    rejection = "inside voxel terrain (nearest open point " +
                                Vector3D.Distance(candidate, escape).ToString("F0") +
                                "m away)";
                    continue;
                }

                // FindFreePlace is for space ONLY. It looks for somewhere a
                // sphere of the given radius is unobstructed, and on a planet
                // the ground is an obstruction - so it walks the point upward
                // until the whole clearance sphere clears the terrain. That is
                // how a "surface" wreck ends up hovering 200m up. On a planet
                // the surface projection above already IS the answer.
                if (order.Environment == Environment.Planet)
                {
                    placed = candidate;
                    return true;
                }

                var free = GameBridge.FindFreePlace(candidate, (float)clearance);
                if (!free.HasValue)
                {
                    rejection = "FindFreePlace found no volume";
                    continue;
                }

                // Verify rather than trust - the same rule the altitude
                // check above follows. FindFreePlace answers "is there room
                // here" from the engine's spawn helper; MEASURED, the mod
                // API's sphere test counts a SAFE ZONE as an obstruction
                // (allowSafezones is hardcoded false), and FindFreePlace
                // does not. So a volume it calls free can sit inside
                // somebody's safe zone. Ask the stricter question second.
                if (GameBridge.IsSphereBlocked(free.Value, clearance))
                {
                    rejection = "the free volume is obstructed (a safe zone, " +
                                "or terrain FindFreePlace ignored)";
                    continue;
                }

                placed = free.Value;
                return true;
            }

            return false;
        }

        private bool IsSeparatedFromEncounters(Vector3D candidate, double clearance)
        {
            double minimum = Math.Max(_config.MinEncounterSeparation, clearance);
            double minimumSq = minimum * minimum;

            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null) continue;
                if (Vector3D.DistanceSquared(enc.Position, candidate) < minimumSq)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Unit vector from the deterministic RNG. Rejection sampling keeps the
        /// distribution off the cube corners; same seed still gives the same
        /// sequence, which is the point of using _rng rather than Random.
        /// </summary>
        private Vector3D RandomUnitVector()
        {
            for (int i = 0; i < 8; i++)
            {
                var v = new Vector3D(
                    _rng.Range(-1.0, 1.0),
                    _rng.Range(-1.0, 1.0),
                    _rng.Range(-1.0, 1.0));

                double lengthSq = v.LengthSquared();
                if (lengthSq > 0.0001 && lengthSq <= 1.0)
                    return v / Math.Sqrt(lengthSq);
            }
            return Vector3D.Forward;
        }

        private void ExecuteDespawn(DespawnOrder order)
        {
            for (int i = _state.Active.Count - 1; i >= 0; i--)
            {
                var enc = _state.Active[i];
                if (enc == null || enc.Id != order.EncounterId) continue;

                // Take the staff with it, whatever the reason. A bot whose
                // station has gone is a person standing in an empty field
                // forever - RemoveGrid is used because it closes an ENTITY,
                // and a bot is one; the name is about the common case.
                if (enc.PersonnelIds != null)
                {
                    for (int b = 0; b < enc.PersonnelIds.Count; b++)
                        GameBridge.RemoveGrid(enc.PersonnelIds[b]);
                    enc.PersonnelIds.Clear();
                }

                if (order.Reason != "grids gone")
                {
                    for (int g = 0; g < enc.GridEntityIds.Count; g++)
                        GameBridge.RemoveGrid(enc.GridEntityIds[g]);
                }

                _state.Active.RemoveAt(i);

                // Only actual destruction advances a story. An admin clear or a
                // lifetime expiry is housekeeping, not a player achievement.
                if (order.Reason == "grids gone")
                {
                    var r = _config.FindRule(enc.RuleName);
                    if (r != null)
                        ApplyFlagChanges(r.SetsFlagsOnDestroyed, null, enc.RuleName + " destroyed");

                    // Remember WHERE, so a reinforcement has somewhere to arrive.
                    // Gravity is read here because the scheduler cannot ask.
                    _state.RecordDestruction(
                        enc.RuleName,
                        enc.Position,
                        GameBridge.IsInNaturalGravity(enc.Position),
                        GameBridge.ElapsedSeconds);

                    // Somebody may have been paid to do this.
                    try { CreditRaid(enc.RuleName, enc.Position, GameBridge.ElapsedSeconds); }
                    catch (Exception ce)
                    {
                        GameBridge.Log(LogLevel.Warn, "Raid credit failed: " + ce.Message);
                    }

                    // And a hunter that died stops counting against its quarry.
                    if (enc.QuarryIdentityId != 0L)
                        Crime.NoteHunterGone(_state.Crime, enc.QuarryIdentityId);
                }

                GameBridge.Log(LogLevel.Info, string.Format(
                    "Encounter #{0} '{1}' removed ({2}).", enc.Id, enc.RuleName, order.Reason));

                // A formation leaves together. Escorts of a cleared or
                // expired parent go with it; escorts of a DESTROYED parent
                // stay and keep fighting, which is the whole point of
                // killing the boss last.
                if (order.Reason != "grids gone") ClearEscortsOf(enc.Id, order.Reason);
                return;
            }
        }

        private void ApplyFlagChanges(List<string> toSet, List<string> toClear, string because)
        {
            double now = GameBridge.ElapsedSeconds;

            if (toSet != null)
            {
                for (int i = 0; i < toSet.Count; i++)
                {
                    if (_state.SetFlag(toSet[i], now))
                        GameBridge.Log(LogLevel.Info, "Flag SET '" + toSet[i] + "' (" + because + ")");
                }
            }

            if (toClear != null)
            {
                for (int i = 0; i < toClear.Count; i++)
                {
                    if (_state.ClearFlag(toClear[i]))
                        GameBridge.Log(LogLevel.Info, "Flag CLEARED '" + toClear[i] + "' (" + because + ")");
                }
            }
        }

        public string DescribeFlags()
        {
            if (!_active) return "Director is not running.";
            if (_state.Flags.Count == 0) return "No flags set.";

            double now = GameBridge.ElapsedSeconds;
            var sb = new StringBuilder();
            sb.AppendLine("World flags (" + _state.Flags.Count + "):");
            for (int i = 0; i < _state.Flags.Count; i++)
            {
                var f = _state.Flags[i];
                sb.AppendLine(string.Format("  {0}  (set {1:F0}s ago)", f.Name, now - f.SetAtSeconds));
            }
            return sb.ToString().TrimEnd();
        }

        public string SetFlagManual(string name)
        {
            if (!_active) return "Director is not running.";
            bool changed = _state.SetFlag(name, GameBridge.ElapsedSeconds);
            SaveState();
            return changed ? "Flag set: " + name : "Flag already set: " + name;
        }

        public string ClearFlagManual(string name)
        {
            if (!_active) return "Director is not running.";
            bool changed = _state.ClearFlag(name);
            SaveState();
            return changed ? "Flag cleared: " + name : "No such flag: " + name;
        }

        // ---- persistence ---------------------------------------------

        /// <summary>
        /// Config lives in a world-storage FILE, not a sandbox variable, so it
        /// can be edited by hand. State stays in sandbox variables - authored
        /// content and runtime bookkeeping are different things.
        /// </summary>
        private void LoadConfig()
        {
            string xml;

            if (GameBridge.ReadWorldFile(ConfigFile, out xml))
            {
                EncounterConfig loaded;
                if (GameBridge.TryFromXml(xml, out loaded) && loaded != null)
                {
                    loaded.Sanitize();
                    bool repaired = loaded.Repaired;
                    _config = loaded;
                    GameBridge.Log(LogLevel.Info, string.Format(
                        "Config loaded from {0} ({1} rule(s)).", ConfigFile, _config.Rules.Count));
                    RefreshContentGates();
                    ReportConfigWarnings();

                    // Write the repair back, or it is redone - and re-announced -
                    // on every single load while the file on disk stays broken.
                    if (repaired)
                    {
                        SaveConfig();
                        GameBridge.Log(LogLevel.Info, "Saved the repaired config back to " + ConfigFile);
                    }
                    return;
                }
                GameBridge.Log(LogLevel.Error,
                    ConfigFile + " exists but could not be parsed. Fix the XML or delete it " +
                    "to regenerate. Running on defaults WITHOUT overwriting your file.");
                _config = EncounterConfig.CreateDefault();
                _config.Sanitize();
            PushWeaponSettings();
                RefreshContentGates();
                return;
            }

            // One-time migration off the old sandbox-variable config.
            string legacy;
            if (GameBridge.LoadString(ConfigKey, out legacy))
            {
                EncounterConfig old;
                if (GameBridge.TryFromXml(legacy, out old) && old != null)
                {
                    old.Sanitize();
                    _config = old;
                    RefreshContentGates();
                    SaveConfig();
                    GameBridge.RemoveKey(ConfigKey);
                    GameBridge.Log(LogLevel.Info, "Migrated config from world storage to " + ConfigFile);
                    return;
                }
            }

            _config = EncounterConfig.CreateDefault();
            _config.Sanitize();
            PushWeaponSettings();
            RefreshContentGates();
            SaveConfig();
            GameBridge.Log(LogLevel.Info, "Wrote default config to " + ConfigFile);
        }

        public void SaveConfig()
        {
            var xml = GameBridge.ToXml(_config);
            if (xml == null) return;
            if (!GameBridge.WriteWorldFile(ConfigFile, xml))
                GameBridge.Log(LogLevel.Error, "Could not write " + ConfigFile);
        }

        /// <summary>Where the config file lives, for the chat command.</summary>
        public string DescribeConfigLocation()
        {
            return "Config file: " + ConfigFile + "\n" +
                   "  Saves\\<world>\\Storage\\<HopelessEncounters mod folder>\\\n" +
                   "  Edit it, then run /hope reload. " +
                   (GameBridge.WorldFileExists(ConfigFile) ? "File exists." : "File NOT found.");
        }

        /// <summary>
        /// Re-register every crew character this mod spawned in an earlier
        /// session. PersonnelIds is saved with the world, so the receipts
        /// survive a restart - without this, crew that existed before the
        /// reload would read as people again on the first tick.
        /// </summary>
        private void RestoreSpawnedCharacters()
        {
            if (_state == null || _state.Active == null) return;

            int restored = 0;
            for (int i = 0; i < _state.Active.Count; i++)
            {
                var enc = _state.Active[i];
                if (enc == null || enc.PersonnelIds == null) continue;
                for (int k = 0; k < enc.PersonnelIds.Count; k++)
                {
                    GameBridge.NoteSpawnedCharacter(enc.PersonnelIds[k]);
                    restored++;
                }
            }
            if (restored > 0)
                GameBridge.Log(LogLevel.Info, "Recognised " + restored +
                    " crew member(s) from earlier sessions; they will not be " +
                    "greeted or written to as players.");
        }

        private void LoadState()
        {
            string xml;
            if (GameBridge.LoadString(StateKey, out xml))
            {
                SchedulerState loaded;
                if (GameBridge.TryFromXml(xml, out loaded) && loaded != null)
                {
                    _state = loaded;
                    UpgradeLedgerChain();
                    return;
                }
                GameBridge.Log(LogLevel.Warn, "Stored state unreadable. Starting fresh.");
            }
            _state = new SchedulerState();
            UpgradeLedgerChain();
        }

        /// <summary>
        /// Give the ledger a chain key the first time a world loads under
        /// v0.33.0, and move it onto HMAC-SHA-256.
        ///
        /// The seed is assembled here rather than in Ledger.cs because
        /// Ledger.cs is pure - it has no clock and no world to ask, which is
        /// what lets a harness run ten thousand simulated minutes and get
        /// the same answer twice. Everything secret-ish the world can offer
        /// goes in: the session name, when it was made, where the save
        /// lives, and the tick we happen to be on.
        /// </summary>
        /// <summary>
        /// Verify the chain and print its fingerprint.
        ///
        /// The fingerprint is the point of this command. Verification only
        /// tells you the file is internally consistent, which it will be
        /// even if the host rewrote all of it - they hold the key. The
        /// fingerprint is a number that can leave the machine: post it, and
        /// history stops being rewritable without somebody noticing.
        /// </summary>
        public string DescribeAudit()
        {
            var led = _state == null ? null : _state.Ledger;
            if (led == null) return "No ledger.";

            var sb = new StringBuilder();
            var cfg = _config == null ? null : _config.Currency;
            string ticker = cfg == null ? CurrencySettings.DefaultTicker : cfg.Ticker;

            sb.AppendLine("LEDGER AUDIT");

            string problem;
            long bad = Ledger.Verify(led, out problem);

            if (bad < 0L) sb.AppendLine("  chain      sound across " + led.Entries.Count +
                                        " kept entries");
            else sb.AppendLine("  chain      BROKEN at entry " + bad + " - " + problem);

            sb.AppendLine("  hash       " + (led.HashVersion >= 2
                ? "HMAC-SHA-256, keyed to this world"
                : "legacy FNV, unkeyed - upgrading on next load"));
            sb.AppendLine("  entries    " + led.Entries.Count + " kept, " +
                          led.TotalEntries + " ever written");
            sb.AppendLine("  minted     " + Ledger.Format(led.MintedSparks, ticker));
            sb.AppendLine();

            // A CHAIN WITH NOTHING IN IT HAS NO FINGERPRINT, and saying so
            // beats printing an empty one. RootFingerprint returns "" when
            // there is no last hash and no root - which is every brand new
            // world - and the line rendered as "Ledger fingerprint is ."
            // A reader cannot tell that from a broken feature.
            string print = Ledger.RootFingerprint(led);

            if (string.IsNullOrEmpty(print))
            {
                sb.AppendLine("  FINGERPRINT   none yet");
                sb.AppendLine();
                sb.AppendLine("  Nothing has been earned, spent or mined in this world, so");
                sb.AppendLine("  there is no history to fingerprint. Run this again after");
                sb.AppendLine("  the first transaction and there will be one.");
            }
            else
            {
                sb.AppendLine("  FINGERPRINT   " + print);
                sb.AppendLine();
                sb.AppendLine("  That number is the whole of the tamper protection that");
                sb.AppendLine("  works against whoever owns this server - and it only works");
                sb.AppendLine("  if it leaves the machine. Post it somewhere with a date.");
                sb.AppendLine("  If the history is ever rewritten, it will not match what");
                sb.AppendLine("  you posted. Nothing else can give you that, because the");
                sb.AppendLine("  save file and the key are both on their disk.");
            }

            return sb.ToString();
        }

        private void UpgradeLedgerChain()
        {
            if (_state == null || _state.Ledger == null) return;

            try
            {
                var notes = new List<string>();
                if (!Ledger.UpgradeChain(_state.Ledger, GameBridge.WorldSeedMaterial(), notes))
                    return;

                for (int i = 0; i < notes.Count; i++)
                    GameBridge.Log(LogLevel.Info, notes[i]);

                // This is the line the live log printed as "Ledger
                // fingerprint is ." - an empty chain has no fingerprint, and
                // an empty string in the middle of a sentence reads as a
                // broken feature rather than as an empty ledger.
                string print = Ledger.RootFingerprint(_state.Ledger);

                GameBridge.Log(LogLevel.Info, string.IsNullOrEmpty(print)
                    ? "The ledger has no entries yet, so there is no fingerprint to " +
                      "print. /hope audit will show one after the first transaction."
                    : "Ledger fingerprint is " + print + ". /hope audit prints it any time.");
            }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "Ledger chain upgrade failed: " + e.Message);
            }
        }

        private void SaveState()
        {
            try
            {
                var xml = GameBridge.ToXml(_state);
                if (xml != null) GameBridge.SaveString(StateKey, xml);
            }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Error, "SaveState failed: " + e.Message);
            }
        }

        // ---- surface for chat commands -------------------------------

        public string DescribeStatus()
        {
            if (!_active) return "Director is not running (client, or failed to start).";

            var sb = new StringBuilder();

            // Say this first, and say it plainly. "Nothing has spawned yet"
            // and "the mod is broken" look identical from the cockpit.
            string holding = DescribeReadiness();
            if (holding.Length > 0) sb.AppendLine(holding);

            int airborne = AirborneCount();
            int wheeled = DrivingCount();
            int staff = PersonnelCount();
            sb.AppendLine(string.Format("Enabled={0} | {1} grid(s) live{2}{3}{4} | rules {5}",
                _config.Enabled, _state.Active.Count,
                airborne > 0 ? ", " + airborne + " airborne" : "",
                wheeled > 0 ? ", " + wheeled + " driving" : "",
                staff > 0 ? ", " + staff + " staff" : "",
                _config.Rules.Count));

            // Four budgets, counted apart. A single total hides the thing
            // you actually want to know, which is WHICH kind of encounter
            // has run out of room.
            sb.AppendLine("Budgets: " + Scheduler.DescribeOccupancy(_config, _state));

            double now = GameBridge.ElapsedSeconds;
            double globalLeft = _config.GlobalCooldownSeconds - (now - _state.LastGlobalSpawnSeconds);
            sb.AppendLine(globalLeft > 0
                ? string.Format("Global cooldown: {0:F0}s remaining", globalLeft)
                : "Global cooldown: ready");

            for (int i = 0; i < _config.Rules.Count; i++)
            {
                var r = _config.Rules[i];
                double left = r.CooldownSeconds - (now - _state.GetLastFired(r.Name));
                sb.AppendLine(string.Format("  {0}: {1}/{2} live, {3}",
                    r.Name,
                    _state.CountActiveForRule(r.Name),
                    r.MaxConcurrent,
                    left > 0 ? string.Format("{0:F0}s cooldown", left) : "ready"));
            }

            if (_state.DestructionSites.Count > 0)
            {
                sb.AppendLine(string.Format("Pending reinforcements: {0}", _state.DestructionSites.Count));
                for (int i = 0; i < _state.DestructionSites.Count; i++)
                {
                    var site = _state.DestructionSites[i];
                    if (site == null) continue;
                    sb.AppendLine(string.Format("  {0} destroyed {1:F0}s ago at {2:F0}{3}",
                        site.RuleName,
                        now - site.AtSeconds,
                        site.Position,
                        site.InGravity ? " (planetside)" : ""));
                }
            }

            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// A broken chain is otherwise invisible: a response rule pointing at a
        /// name that does not exist simply never fires, with no error anywhere.
        /// </summary>
        private void ReportConfigWarnings()
        {
            for (int i = 0; i < _config.Warnings.Count; i++)
                GameBridge.Log(LogLevel.Warn, "Config: " + _config.Warnings[i]);
        }

        /// <summary>Force the next tick to evaluate immediately. Admin testing aid.</summary>
        public string ForceTick()
        {
            if (!_active) return "Director is not running.";
            _frameCounter = _framesPerTick - 1;
            return "Next tick will run within one frame.";
        }

        /// <summary>Bypass all gating and spawn a named rule now. Admin testing aid.</summary>
        public string ForceSpawn(string ruleName, PlayerInfo caller)
        {
            if (!_active) return "Director is not running.";

            var rule = _config.FindRule(ruleName);
            if (rule == null) return "No rule named '" + ruleName + "'.";

            var order = new SpawnOrder
            {
                RuleName = rule.Name,
                SpawnGroup = rule.SpawnGroup,
                CandidatePosition = caller.Position + new Vector3D(0, 0, rule.MinPlayerDistance),
                Environment = rule.Environment,
                AnchorIdentityId = caller.IdentityId,
                SearchRadius = 200.0
            };

            // Spawning is async - there is nothing to report synchronously.
            ExecuteSpawn(order, GameBridge.ElapsedSeconds);
            return "Spawn requested for '" + rule.Name + "'. Result appears in the log shortly.";
        }

        public string ReloadConfig()
        {
            LoadConfig();

            // Imported pack rules are transient - they live only in memory,
            // never in the config file - so LoadConfig has just thrown all
            // of them away. Re-import, or /hope reload quietly costs the
            // world every content pack until the next time it loads.
            try { RunMesImport(); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Error, "Content pack re-import threw: " + e.Message);
            }

            _framesPerTick = (int)(_config.TickIntervalSeconds * TicksPerSecond);
            if (_framesPerTick < TicksPerSecond) _framesPerTick = TicksPerSecond;

            _framesPerCruiseTick = (int)(_config.CruiseIntervalSeconds * TicksPerSecond);
            if (_framesPerCruiseTick < 30) _framesPerCruiseTick = 30;
            GameBridge.CruiseIntervalSeconds = _config.CruiseIntervalSeconds;

            _framesPerDriveTick = (int)(_config.GroundDriveIntervalSeconds * TicksPerSecond);
            _framesPerStaffTick = (int)(_config.PersonnelTickSeconds * TicksPerSecond);
            if (_framesPerStaffTick < 30) _framesPerStaffTick = 30;
            if (_framesPerDriveTick < 30) _framesPerDriveTick = 30;

            return "Config reloaded from " + ConfigFile + ": " + _config.Rules.Count +
                   " rule(s)" + (_mesImported > 0
                       ? ", including " + _mesImported + " re-imported from content packs." : ".");
        }

        public string ClearAll()
        {
            int n = _state.Active.Count;
            for (int i = _state.Active.Count - 1; i >= 0; i--)
                ExecuteDespawn(new DespawnOrder { EncounterId = _state.Active[i].Id, Reason = "admin clear" });
            SaveState();
            return "Removed " + n + " encounter(s).";
        }

        /// <summary>
        /// Remove the escorts belonging to an encounter that has just gone.
        /// Recursion is not a risk: an escort never has escorts of its own.
        /// </summary>
        private void ClearEscortsOf(long parentId, string reason)
        {
            if (parentId == 0L) return;

            for (int i = _state.Active.Count - 1; i >= 0; i--)
            {
                var e = _state.Active[i];
                if (e == null || e.ParentId != parentId) continue;

                ExecuteDespawn(new DespawnOrder
                {
                    EncounterId = e.Id,
                    Reason = reason + " (escort)"
                });
            }
        }

        /// <summary>
        /// Count a rule's live encounters as DESTROYED BY A PLAYER rather than
        /// cleared: flags fire and a reinforcement site is recorded.
        ///
        /// This is the one place that deliberately blurs the admin/genuine
        /// distinction the rest of the mod is careful about, because otherwise
        /// testing a chain with a 45-minute reprisal delay means spending 45
        /// minutes. Testing aid only - the scheduler cannot tell the difference,
        /// which is exactly the point.
        /// </summary>
        public string ForceDestroy(string ruleName)
        {
            if (!_active) return "Director is not running.";

            var rule = _config.FindRule(ruleName);
            if (rule == null) return "No rule named '" + ruleName + "'.";

            int n = 0;
            for (int i = _state.Active.Count - 1; i >= 0; i--)
            {
                var enc = _state.Active[i];
                if (enc == null || !string.Equals(enc.RuleName, rule.Name, StringComparison.OrdinalIgnoreCase))
                    continue;

                // Remove the grids ourselves, then report it as "grids gone" so
                // the destruction path runs exactly as it would in play.
                for (int g = 0; g < enc.GridEntityIds.Count; g++)
                    GameBridge.RemoveGrid(enc.GridEntityIds[g]);

                ExecuteDespawn(new DespawnOrder { EncounterId = enc.Id, Reason = "grids gone" });
                n++;
            }

            SaveState();

            if (n == 0)
                return "No live encounters from '" + rule.Name + "'. Spawn one first: /hope spawn " + rule.Name;

            return "Destroyed " + n + " encounter(s) from '" + rule.Name +
                   "'. Flags fired and a reinforcement site was recorded - see /hope status.";
        }
    }
}
