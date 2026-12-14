using System;
using System.Text;
using System.Collections.Generic;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Definitions;
using VRage.Game.Definitions.SessionComponents;
using Sandbox.Game.Entities;
using Sandbox.Game;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Contracts;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage;
using VRage.Game;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRage.Game.ObjectBuilders.Definitions;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  GameBridge
    //
    //  THIS IS THE ONLY FILE PERMITTED TO REFERENCE KEEN TYPES.
    //
    //  Rules, enforced by review not by the compiler:
    //    1. No other file in this mod has a `using Sandbox.*` or
    //       `using VRage.*` line, except VRageMath in BridgeTypes.cs.
    //    2. Nothing here throws. Every public method catches, logs, and
    //       returns a failure value. A runtime API change degrades one
    //       feature instead of killing the session component.
    //    3. Every public method is listed in SelfTest(). If you add a
    //       call, add a probe.
    //    4. Prefer the oldest stable overload. New overloads are where
    //       churn happens.
    //
    //  Caveat that catch{} cannot help with: if Keen removes or changes
    //  a *signature*, this file fails to COMPILE, and in Space Engineers
    //  a compile error in one file kills the entire mod. That is exactly
    //  why the surface is this small - so a post-update fix is a diff
    //  against one file, not archaeology across thirteen.
    // ==================================================================

    public static class GameBridge
    {
        private const string LogPrefix = "[HopelessEnc] ";

        private static bool _initialized;
        private static RunContext _context = RunContext.Unknown;

        /// <summary>
        /// Set by the network module at init. Lets NotifyPlayer reach a remote
        /// player without GameBridge knowing anything about packet formats.
        /// </summary>
        public static Action<ulong, string> RemoteNotifier;

        // --------------------------------------------------------------
        //  Lifecycle
        // --------------------------------------------------------------

        public static bool Init()
        {
            if (_initialized) return true;
            try
            {
                if (MyAPIGateway.Session == null)
                {
                    Log(LogLevel.Error, "Init called before Session exists.");
                    return false;
                }

                _context = DetectContext();
                _initialized = true;
                Log(LogLevel.Info, "Bridge initialized. Context=" + _context);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "Init failed: " + e.Message);
                return false;
            }
        }

        public static void Unload()
        {
            MesDetach();
            RichHudDetach();
            RemoteNotifier = null;
            _initialized = false;
            _context = RunContext.Unknown;
        }

        // ==============================================================
        //  MODULAR ENCOUNTERS SYSTEMS - the optional neighbour
        //
        //  MES publishes a real mod API, and this is it: in its own
        //  BeforeStart it calls
        //
        //      MyAPIGateway.Utilities.SendModMessage(1521905890, dict)
        //
        //  with a Dictionary<string, Delegate>. Anybody who registered a
        //  handler for that id in LoadData receives it. Read out of MES's
        //  own LocalAPI.cs and MESApi.cs rather than guessed at - the
        //  signatures below are copied from its GetApiDictionary, and a
        //  wrong one is a hard cast failure at runtime.
        //
        //  THE TIMING IS WHY WE REGISTER IN LoadData. Space Engineers runs
        //  LoadData on every session component before it runs BeforeStart
        //  on any of them, so a handler registered in our LoadData is in
        //  place before MES broadcasts. Registering in BeforeStart would
        //  be a coin toss on component order.
        //
        //  EVERY DELEGATE IS FETCHED SEPARATELY.
        //
        //  MES's own sample casts all thirty in one try block, so a single
        //  changed signature in a future version loses the whole API and
        //  logs one line about it. Ours takes them one at a time: a
        //  signature that moves costs exactly the feature that used it,
        //  and the log names which. This mod does not depend on MES, and
        //  a partial API is not a reason to stop working.
        //
        //  NOTHING HERE IS REQUIRED. Every accessor answers safely when
        //  MES is absent, which is the normal case.
        // ==============================================================

        /// <summary>
        /// MES's workshop id, which is also its mod message id - they are
        /// the same number, which is how MES's own sample addresses it.
        ///
        /// ONE PLACE KNOWS IT. The director used to carry its own copy for
        /// the is-it-installed check, and two files knowing a neighbour's
        /// identity is how a mod ends up half-integrated with something in
        /// two different ways. DocCheck now fails if this number appears
        /// anywhere but here.
        /// </summary>
        private const long MesModMessageId = 1521905890L;

        /// <summary>Is Modular Encounters Systems in this world's mod list?
        /// True whether or not its API has answered - a world can have MES
        /// installed and this mod still be waiting for the handshake.</summary>
        public static bool MesInstalled
        {
            get { return HasWorkshopMod((ulong)MesModMessageId); }
        }

        private static bool _mesHandlerRegistered;
        private static bool _mesApiReady;

        private static Action<Vector3D, string, double, int, int, int> _mesAddKnownPlayerLocation;
        private static Func<Vector3D, bool, string, bool> _mesIsInKnownPlayerLocation;
        private static Func<List<string>> _mesSpawnGroupBlackList;
        private static Func<List<string>, MatrixD, Vector3, bool, string, string, bool> _mesCustomSpawnRequest;
        private static Action<Action<IMyCubeGrid>, bool> _mesRegisterSpawnAction;
        private static Func<IMyCubeGrid, bool, bool> _mesSetIgnoreCleanup;

        /// <summary>Grids MES told us it spawned. The whole reason the
        /// economy can now leave another spawner's stations alone.</summary>
        private static readonly HashSet<long> _mesSpawnedGrids = new HashSet<long>();

        /// <summary>True once MES has handed over its API.</summary>
        public static bool MesApiReady { get { return _mesApiReady; } }

        /// <summary>
        /// Listen for MES. Safe to call when MES is not installed - the
        /// message simply never arrives.
        /// </summary>
        public static void MesAttach()
        {
            if (_mesHandlerRegistered) return;
            try
            {
                MyAPIGateway.Utilities.RegisterMessageHandler(MesModMessageId, MesApiListener);
                _mesHandlerRegistered = true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "Could not listen for the MES API: " + e.Message +
                                   ". Everything else is unaffected.");
            }
        }

        public static void MesDetach()
        {
            try
            {
                if (_mesHandlerRegistered)
                    MyAPIGateway.Utilities.UnregisterMessageHandler(MesModMessageId, MesApiListener);

                // Hand the callback back, or MES keeps calling into a mod
                // that has unloaded.
                if (_mesRegisterSpawnAction != null)
                    _mesRegisterSpawnAction(MesGridSpawned, false);
            }
            catch { /* unloading must never be the thing that throws */ }

            _mesHandlerRegistered = false;
            _mesApiReady = false;
            _mesAddKnownPlayerLocation = null;
            _mesIsInKnownPlayerLocation = null;
            _mesSpawnGroupBlackList = null;
            _mesCustomSpawnRequest = null;
            _mesRegisterSpawnAction = null;
            _mesSetIgnoreCleanup = null;
            _mesSpawnedGrids.Clear();
        }

        /// <summary>One delegate, on its own, so a changed signature costs
        /// one feature instead of all of them.</summary>
        private static T MesDelegate<T>(Dictionary<string, Delegate> dict, string key)
            where T : class
        {
            try
            {
                Delegate d;
                if (dict == null || !dict.TryGetValue(key, out d) || d == null)
                {
                    Log(LogLevel.Debug, "MES API has no '" + key + "'; skipping that part.");
                    return null;
                }

                var typed = d as T;
                if (typed == null)
                    Log(LogLevel.Warn, "MES API '" + key + "' has a signature this build does " +
                                       "not recognise. That one feature is off; the rest is fine.");
                return typed;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "MES API '" + key + "' could not be read: " + e.Message);
                return null;
            }
        }

        private static void MesApiListener(object data)
        {
            try
            {
                var dict = data as Dictionary<string, Delegate>;
                if (dict == null) return;

                _mesAddKnownPlayerLocation =
                    MesDelegate<Action<Vector3D, string, double, int, int, int>>(
                        dict, "AddKnownPlayerLocation");

                _mesIsInKnownPlayerLocation =
                    MesDelegate<Func<Vector3D, bool, string, bool>>(
                        dict, "IsPositionInKnownPlayerLocation");

                _mesSpawnGroupBlackList =
                    MesDelegate<Func<List<string>>>(dict, "GetSpawnGroupBlackList");

                _mesCustomSpawnRequest =
                    MesDelegate<Func<List<string>, MatrixD, Vector3, bool, string, string, bool>>(
                        dict, "CustomSpawnRequest");

                _mesRegisterSpawnAction =
                    MesDelegate<Action<Action<IMyCubeGrid>, bool>>(
                        dict, "RegisterSuccessfulSpawnAction");

                _mesSetIgnoreCleanup =
                    MesDelegate<Func<IMyCubeGrid, bool, bool>>(
                        dict, "SetSpawnerIgnoreForDespawn");

                // Ask to be told about every grid MES spawns. This is the
                // one that fixes a real bug rather than adding a feature.
                if (_mesRegisterSpawnAction != null)
                {
                    try { _mesRegisterSpawnAction(MesGridSpawned, true); }
                    catch (Exception e)
                    {
                        Log(LogLevel.Warn, "Could not subscribe to MES spawns: " + e.Message);
                    }
                }

                _mesApiReady = true;
                Log(LogLevel.Info, "Modular Encounters Systems answered. Its content is its " +
                                   "own: this mod will not restock, reprice or relabel a " +
                                   "station MES spawned.");
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "The MES API handshake failed: " + e.Message +
                                   ". This mod runs normally without it.");
            }
        }

        /// <summary>
        /// Guards the set above.
        ///
        /// MES calls this back from ITS code, and this mod does not get to
        /// decide which thread that is on. A HashSet written by one thread
        /// while another enumerates or resizes it does not throw politely -
        /// it corrupts, and then Contains either loops or throws somewhere
        /// unrelated. Cheap lock, uncontended in practice, and it removes a
        /// whole class of intermittent failure that would have been
        /// impossible to reproduce.
        /// </summary>
        private static readonly object _mesLock = new object();

        /// <summary>
        /// A ceiling on what we remember.
        ///
        /// The set only ever grew. A long-running server with MES spawning
        /// steadily would accumulate an entry per grid forever, including
        /// every one that has since been despawned - a slow leak in a mod
        /// that is meant to be a good neighbour. Past this the oldest
        /// knowledge is dropped: the cost is that a very old MES station
        /// might become adoptable again, which is a cosmetic wrong rather
        /// than an unbounded one.
        /// </summary>
        private const int MesGridMemory = 4096;

        /// <summary>
        /// Drop the entries whose grids are gone.
        ///
        /// THIS REPLACES CLEARING THE LOT. At the cap the set used to empty
        /// itself, which bounded the memory and threw away every true thing
        /// it knew at the same moment: after it, every MES station in the
        /// world looked adoptable again, all at once, and this mod would
        /// start restocking and repricing another spawner's content. That
        /// is the exact bug the set exists to prevent, arriving on a timer.
        ///
        /// Asking the world which grids still exist keeps the answers that
        /// are still true and drops only the ones that are not - which is
        /// what the set was always supposed to hold.
        ///
        /// MES PUBLISHES RegisterDespawnWatcher AND IT IS NOT USED HERE, on
        /// purpose. It would tell us the moment a grid went, which sounds
        /// better than sweeping - but it needs MES's API to have answered,
        /// it only works for grids MES has already registered, and in
        /// 2.73.07 the list it appends to (NpcData.DespawnActions) has no
        /// caller in any file read. A sweep needs none of that and cannot
        /// be switched off by a neighbour's release.
        ///
        /// Only ever called with _mesLock held.
        /// </summary>
        private static void PruneMesGrids()
        {
            int before = _mesSpawnedGrids.Count;

            var alive = new List<long>(_mesSpawnedGrids.Count);
            foreach (long id in _mesSpawnedGrids)
            {
                try
                {
                    IMyEntity ent;
                    if (!MyAPIGateway.Entities.TryGetEntityById(id, out ent)) continue;
                    if (ent == null || ent.MarkedForClose) continue;
                    alive.Add(id);
                }
                catch { /* an entity that cannot be asked about is not alive */ }
            }

            _mesSpawnedGrids.Clear();
            for (int i = 0; i < alive.Count; i++) _mesSpawnedGrids.Add(alive[i]);

            // A world genuinely holding this many live MES grids would grow
            // past the cap again on the next spawn and sweep every time.
            // Raising the cap would be wrong - the point is a bound - so
            // the honest thing is to say so once and keep working.
            if (_mesSpawnedGrids.Count >= MesGridMemory && !_mesPruneWarned)
            {
                _mesPruneWarned = true;
                Log(LogLevel.Warn, "There are " + _mesSpawnedGrids.Count + " live MES grids, " +
                                   "at or past the " + MesGridMemory + " this mod tracks. The " +
                                   "oldest will be forgotten and may be treated as adoptable.");
            }

            Log(LogLevel.Debug, "Swept the MES grid list: " + before + " -> " +
                                _mesSpawnedGrids.Count + " still in the world.");
        }

        private static bool _mesPruneWarned;

        private static void MesGridSpawned(IMyCubeGrid grid)
        {
            try
            {
                if (grid == null) return;
                lock (_mesLock)
                {
                    if (_mesSpawnedGrids.Count >= MesGridMemory) PruneMesGrids();
                    _mesSpawnedGrids.Add(grid.EntityId);
                }
            }
            catch { /* a neighbour's callback must never throw into their code */ }
        }

        /// <summary>Did MES spawn this grid? False when MES is absent,
        /// which is correct - nothing is MES's in a world without it.</summary>
        public static bool IsMesGrid(long gridEntityId)
        {
            if (gridEntityId == 0L) return false;
            lock (_mesLock) { return _mesSpawnedGrids.Contains(gridEntityId); }
        }

        /// <summary>How many MES grids we have been told about. For the
        /// probe and for /hope mes.</summary>
        public static int MesGridCount
        {
            get { lock (_mesLock) { return _mesSpawnedGrids.Count; } }
        }

        /// <summary>
        /// Ask MES not to clean up a grid THIS mod placed.
        ///
        /// WHY THIS IS NEEDED, and it is not obvious. MES does not only
        /// manage the grids it spawned. Its NewGrid task runs over every
        /// new grid in the world, and the gate is ownership, not
        /// authorship:
        ///
        ///     if (!NpcMajority && !NpcMinority && Ownership != None)
        ///         return;
        ///
        /// An encounter this mod places is NPC-owned, so it passes that
        /// gate, gets blank NpcData with SpawnType OtherNPC, and joins
        /// MES's ActiveNpcs list. Its cleanup pass then walks that list.
        ///
        /// WHAT SAVES US BY DEFAULT is one line: OnlyCleanNpcsFromMes,
        /// which ConfigBase sets true, and which makes the pass skip any
        /// grid MES did not spawn. ConfigOtherNPCs - the profile our grids
        /// fall under - does not override it, so out of the box this mod's
        /// encounters are left alone.
        ///
        /// It is an editable setting. A server owner who turns it off,
        /// reasonably enough, to make MES tidy up everything, gets
        /// CleanupUseDistance true and CleanupDistanceTrigger 50000 applied
        /// to OUR stations, and they vanish fifty kilometres from the
        /// nearest player. Nothing would say why. That is the failure this
        /// prevents, and it costs one call per grid.
        ///
        /// TIMING MATTERS. MES registers a new grid from a task with a
        /// sixty-tick trigger, and this call returns false until that has
        /// run - GetNpcFromGrid finds nothing before then. So the caller
        /// retries rather than assuming one attempt is the answer.
        ///
        /// Read out of MES 2.73.07's LocalAPI.cs. Note that its
        /// implementation sets IgnoreCleanup = true whatever the second
        /// argument says, so passing false does NOT undo it. We only ever
        /// ask for protection, so that costs us nothing - but it is why
        /// there is no MesAllowCleanup to match.
        /// </summary>
        public static bool MesProtectFromCleanup(long gridEntityId)
        {
            if (_mesSetIgnoreCleanup == null || gridEntityId == 0L) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return false;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return false;

                return _mesSetIgnoreCleanup(grid, true);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "Asking MES to spare a grid failed: " + e.Message +
                                   ". Nothing else is affected.");
                return false;
            }
        }

        /// <summary>True when MES handed over the cleanup exemption call.
        /// Separate from MesApiReady because a future version could drop
        /// this one delegate and keep the rest.</summary>
        public static bool MesCanProtect { get { return _mesSetIgnoreCleanup != null; } }

        /// <summary>The spawn groups a server owner banned on MES's side.</summary>
        public static List<string> MesSpawnGroupBlacklist()
        {
            try
            {
                if (_mesSpawnGroupBlackList == null) return new List<string>();
                return _mesSpawnGroupBlackList() ?? new List<string>();
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "Reading the MES blacklist failed: " + e.Message);
                return new List<string>();
            }
        }

        /// <summary>
        /// Ask MES to spawn a pack group properly, with its own behaviour
        /// and cleanup, instead of this mod spawning its downgraded copy.
        /// </summary>
        public static bool MesSpawn(string spawnGroup, Vector3D at, Vector3D forward,
                                    Vector3D up, Vector3D velocity, string factionOverride)
        {
            if (_mesCustomSpawnRequest == null || string.IsNullOrEmpty(spawnGroup)) return false;

            try
            {
                var matrix = MatrixD.CreateWorld(at,
                    forward.LengthSquared() > 0.0001 ? Vector3D.Normalize(forward) : Vector3D.Forward,
                    up.LengthSquared() > 0.0001 ? Vector3D.Normalize(up) : Vector3D.Up);

                return _mesCustomSpawnRequest(
                    new List<string> { spawnGroup },
                    matrix,
                    (Vector3)velocity,
                    false,                                   // keep MES's safety checks
                    string.IsNullOrEmpty(factionOverride) ? null : factionOverride,
                    MesLink.SpawnProfileId);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "Asking MES to spawn '" + spawnGroup + "' failed: " + e.Message);
                return false;
            }
        }

        /// <summary>Tell MES that a place on the frontier belongs to
        /// somebody, so its encounters can react to it.</summary>
        public static bool MesShareLocation(Vector3D at, string factionTag, double radius,
                                            int minutes)
        {
            if (_mesAddKnownPlayerLocation == null) return false;

            try
            {
                _mesAddKnownPlayerLocation(at, factionTag ?? "", radius, minutes,
                                           -1,      // no spawn cap of our own
                                           0);      // no threat floor
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "Sharing a location with MES failed: " + e.Message);
                return false;
            }
        }

        /// <summary>Does MES already consider this somebody's patch?</summary>
        public static bool MesKnowsLocation(Vector3D at)
        {
            if (_mesIsInKnownPlayerLocation == null) return false;
            try { return _mesIsInKnownPlayerLocation(at, false, ""); }
            catch { return false; }
        }

        /// <summary>What a shop owner set up in the block's own store screen.</summary>
        public class StoreOffer
        {
            public ShopSide Side;
            public string Item = "";
            public int PricePerUnit;
            public int Quantity;
        }

        /// <summary>
        /// Read the offers and orders a player configured on a store block.
        ///
        /// This is the answer to the worst thing about listing goods, which
        /// was that "/hope list Ingot/Cobalt 250" requires knowing that
        /// cobalt ingots are called Ingot/Cobalt - a string the game does
        /// not show anywhere a player would look. A store block already has
        /// an item picker and a price field built for precisely this job, so
        /// the owner uses those and the mod reads the result.
        ///
        /// Prices come back in hundredths, matching ShopListing.Price, so
        /// the number an owner typed in credits becomes the same number in
        /// Hopecoin. That is a deliberate choice rather than a conversion:
        /// there is no exchange rate between the two currencies and inventing
        /// one would be the first lie in a system built on not having any.
        /// </summary>
        public static List<StoreOffer> ReadStoreOffers(long gridEntityId)
        {
            var found = new List<StoreOffer>();
            try
            {
                var stores = GetStoreBlocks(gridEntityId);
                for (int i = 0; i < stores.Count; i++)
                {
                    var store = stores[i];
                    if (store == null) continue;

                    var items = new List<Sandbox.ModAPI.Ingame.MyStoreQueryItem>();
                    store.GetPlayerStoreItems(items);

                    for (int k = 0; k < items.Count; k++)
                    {
                        var q = items[k];
                        if (q.PricePerUnit <= 0) continue;

                        string key = ItemKeyOf(q.ItemId);
                        if (string.IsNullOrEmpty(key)) continue;

                        // An offer is the block selling; an order is it
                        // buying. GetPlayerStoreItems does not separate them,
                        // so the amount does: a standing order carries the
                        // count still wanted, an offer the count on the
                        // shelf. Both map onto the same two sides we already
                        // have, and getting it wrong only mislabels a line
                        // the owner can correct.
                        found.Add(new StoreOffer
                        {
                            Side = ShopSide.Offer,
                            Item = key,
                            PricePerUnit = q.PricePerUnit,
                            Quantity = q.Amount
                        });
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ReadStoreOffers failed: " + e.Message);
            }
            return found;
        }

        /// <summary>
        /// "Ingot/Cobalt" from a definition id, which is the form every
        /// command in this mod takes.
        /// </summary>
        private static string ItemKeyOf(SerializableDefinitionId id)
        {
            try
            {
                string type = id.TypeIdString ?? "";
                int dot = type.LastIndexOf('_');
                if (dot >= 0 && dot + 1 < type.Length) type = type.Substring(dot + 1);

                string sub = id.SubtypeName ?? "";
                if (type.Length == 0 || sub.Length == 0) return "";

                return type + "/" + sub;
            }
            catch { return ""; }
        }

        // ==============================================================
        //  The terminal shop counter
        //
        //  A store block gets a HOPECOIN section in its terminal: what is
        //  for sale, a quantity, and two buttons. It replaces having to
        //  type "/hope shopbuy Ingot/Cobalt 250" - which required knowing
        //  an internal item key, and was the single worst thing about
        //  trading in this mod.
        //
        //  THREE THINGS MAKE THIS SAFE, and they are worth stating because
        //  a UI that can spend money usually needs a great deal of care:
        //
        //  It reads what is already there. The catalogue lives in the
        //  block's CustomData, which the game replicates to clients on its
        //  own. No request, no response, no new network path, no delay when
        //  the panel opens.
        //
        //  It submits a chat command. A button builds the exact string a
        //  player could have typed and hands it to the relay, which
        //  dispatches it in place on a host or puts it on the wire from a
        //  client. The server re-validates it against the real stock and
        //  the real wallet. A button therefore has precisely the authority
        //  a player already had.
        //
        //  It cannot lie profitably. A client editing its own CustomData
        //  gets a wrong-looking price list. The command still goes to the
        //  server, which prices it from ITS copy. The worst outcome is a
        //  player surprised by the real price, which is the same outcome as
        //  a stale panel.
        //
        //  CLIENT-SIDE. Terminal controls are a screen, and a dedicated
        //  server has nobody looking at one.
        // ==============================================================

        private static bool _shopControlsRegistered;
        private static Action<string> _shopSubmit;

        /// <summary>Per-block quantity, remembered while the session lasts.</summary>
        private static readonly Dictionary<long, int> _shopQty = new Dictionary<long, int>();

        /// <summary>Per-block selection, by item key.</summary>
        private static readonly Dictionary<long, string> _shopPick = new Dictionary<long, string>();

        /// <summary>
        /// Add the counter to store blocks. submit receives the command the
        /// player's button press produced.
        /// </summary>
        public static bool RegisterShopControls(Action<string> submit)
        {
            if (_shopControlsRegistered) return true;

            try
            {
                if (MyAPIGateway.Utilities != null && MyAPIGateway.Utilities.IsDedicated)
                    return false;

                _shopSubmit = submit;

                var head = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlSeparator, IMyStoreBlock>("HopeSep");
                head.Visible = HasShopPanel;
                MyAPIGateway.TerminalControls.AddControl<IMyStoreBlock>(head);

                var label = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlLabel, IMyStoreBlock>("HopeTitle");
                label.Label = MyStringId.GetOrCompute("HOPECOIN COUNTER");
                label.Visible = HasShopPanel;
                MyAPIGateway.TerminalControls.AddControl<IMyStoreBlock>(label);

                var list = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlListbox, IMyStoreBlock>("HopeStock");
                list.Title = MyStringId.GetOrCompute("On the counter");
                list.Tooltip = MyStringId.GetOrCompute(
                    "What this counter trades, priced in Hopecoin. Pick a line, " +
                    "set a quantity, then Buy or Sell.");
                list.Visible = HasShopPanel;
                list.Enabled = HasShopPanel;
                list.VisibleRowsCount = 8;
                list.Multiselect = false;
                list.ListContent = ShopListContent;
                list.ItemSelected = ShopItemSelected;
                MyAPIGateway.TerminalControls.AddControl<IMyStoreBlock>(list);

                var qty = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlSlider, IMyStoreBlock>("HopeQty");
                qty.Title = MyStringId.GetOrCompute("Quantity");
                qty.Visible = HasShopPanel;
                qty.Enabled = HasShopPanel;
                qty.SetLimits(1f, 5000f);
                qty.Getter = b => ShopQtyOf(b);
                qty.Setter = (b, v) => _shopQty[Key(b)] = Clamp((int)Math.Round(v), 1, 5000);
                qty.Writer = (b, sb) => sb.Append(ShopQtyOf(b).ToString("F0"));
                MyAPIGateway.TerminalControls.AddControl<IMyStoreBlock>(qty);

                var buy = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlButton, IMyStoreBlock>("HopeBuy");
                buy.Title = MyStringId.GetOrCompute("Buy");
                buy.Tooltip = MyStringId.GetOrCompute(
                    "Buy the selected line. Goods go to your ship or a container " +
                    "near you, the same as the chat command.");
                buy.Visible = HasShopPanel;
                buy.Enabled = b => HasShopPanel(b) && SelectedEntry(b) != null;
                buy.Action = b => ShopAct(b, true);
                MyAPIGateway.TerminalControls.AddControl<IMyStoreBlock>(buy);

                var sell = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlButton, IMyStoreBlock>("HopeSell");
                sell.Title = MyStringId.GetOrCompute("Sell");
                sell.Tooltip = MyStringId.GetOrCompute(
                    "Sell the selected line to this counter, out of your ship or " +
                    "a container near you.");
                sell.Visible = HasShopPanel;
                sell.Enabled = b => HasShopPanel(b) && SelectedEntry(b) != null;
                sell.Action = b => ShopAct(b, false);
                MyAPIGateway.TerminalControls.AddControl<IMyStoreBlock>(sell);

                _shopControlsRegistered = true;
                Log(LogLevel.Info, "Terminal shop counter registered on store blocks.");
            }
            catch (Exception e)
            {
                // A terminal that failed to gain a section is a lost
                // convenience, not a broken mod - every command still works.
                Log(LogLevel.Warn, "RegisterShopControls failed: " + e.Message +
                                   ". The chat commands are unaffected.");
            }
            return _shopControlsRegistered;
        }

        // ==============================================================
        //  THE FLEET CONSOLE
        //
        //  A text panel whose CustomData carries the fleet, and whose
        //  terminal carries the orders as buttons. Same shape as the shop
        //  counter above and for the same reasons: CustomData replicates to
        //  clients on its own, so the console has its data in hand the
        //  moment it opens, with no request, no round trip and no new
        //  authority surface.
        //
        //  A BUTTON SENDS A CHAT COMMAND. Not a private message format -
        //  the same line a player could type, re-validated server-side.
        //  There is one way to order a ship and one place it is checked.
        // ==============================================================

        private static bool _fleetControlsRegistered;
        private static Action<string> _fleetSubmit;
        private static readonly Dictionary<long, long> _fleetPick = new Dictionary<long, long>();
        private static readonly Dictionary<long, string> _fleetWaypoint =
            new Dictionary<long, string>();
        private static readonly Dictionary<long, int> _fleetMinutes = new Dictionary<long, int>();

        /// <summary>True for a text panel a player has named as a console.
        /// Opt-in by name rather than on every LCD in the world, because a
        /// section of fleet controls on somebody's door sign is clutter.</summary>
        public const string FleetConsoleTag = "[fleet]";

        private static bool IsFleetConsole(IMyTerminalBlock block)
        {
            if (block == null) return false;
            var name = block.CustomName;
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf(FleetConsoleTag, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static FleetPanelData FleetPanelOf(IMyTerminalBlock block)
        {
            try
            {
                if (block == null) return null;
                return FleetPanel.Parse(GridBrain.SectionBody(block.CustomData));
            }
            catch { return null; }
        }

        private static long FleetPickOf(IMyTerminalBlock block)
        {
            long id;
            return _fleetPick.TryGetValue(Key(block), out id) ? id : 0L;
        }

        private static string FleetWaypointOf(IMyTerminalBlock block)
        {
            string w;
            return _fleetWaypoint.TryGetValue(Key(block), out w) ? w : null;
        }

        private static float FleetMinutesOf(IMyTerminalBlock block)
        {
            int m;
            return _fleetMinutes.TryGetValue(Key(block), out m) ? m : 15;
        }

        private static void FleetSend(string command)
        {
            if (string.IsNullOrEmpty(command)) return;
            var submit = _fleetSubmit;
            if (submit == null) return;
            try { submit(command); }
            catch (Exception e) { Log(LogLevel.Warn, "Fleet console submit failed: " + e.Message); }
        }

        /// <summary>
        /// Add the console to text panels. submit receives the chat command a
        /// button press produced.
        /// </summary>
        public static bool RegisterFleetControls(Action<string> submit)
        {
            if (_fleetControlsRegistered) return true;

            try
            {
                if (MyAPIGateway.Utilities != null && MyAPIGateway.Utilities.IsDedicated)
                    return false;

                _fleetSubmit = submit;

                var sep = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlSeparator, IMyTextPanel>("HopeFleetSep");
                sep.Visible = IsFleetConsole;
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(sep);

                var title = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlLabel, IMyTextPanel>("HopeFleetTitle");
                title.Label = MyStringId.GetOrCompute("FLEET COMMAND");
                title.Visible = IsFleetConsole;
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(title);

                var ships = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlListbox, IMyTextPanel>("HopeFleetShips");
                ships.Title = MyStringId.GetOrCompute("Under your command");
                ships.Tooltip = MyStringId.GetOrCompute(
                    "Ships you have chartered, built or hired. Pick one, then give it an order.");
                ships.Visible = IsFleetConsole;
                ships.Enabled = IsFleetConsole;
                ships.VisibleRowsCount = 6;
                ships.Multiselect = false;
                ships.ListContent = FleetShipContent;
                ships.ItemSelected = FleetShipSelected;
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(ships);

                var marks = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlListbox, IMyTextPanel>("HopeFleetMarks");
                marks.Title = MyStringId.GetOrCompute("Waypoint");
                marks.Tooltip = MyStringId.GetOrCompute(
                    "Your own GPS list. Space Engineers has no cursor to click the ground " +
                    "with, so a waypoint you named is what an order points at.");
                marks.Visible = IsFleetConsole;
                marks.Enabled = IsFleetConsole;
                marks.VisibleRowsCount = 5;
                marks.Multiselect = false;
                marks.ListContent = FleetMarkContent;
                marks.ItemSelected = FleetMarkSelected;
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(marks);

                AddFleetOrderButton("HopeFleetMove", "Move", FleetOrder.Move,
                    "Send the selected ship to the selected waypoint. It slows as it "
                    + "closes and stops there rather than flying past.");
                AddFleetOrderButton("HopeFleetHold", "Hold", FleetOrder.Hold,
                    "Stop where it is and stay there.");
                AddFleetOrderButton("HopeFleetEscort", "Escort me", FleetOrder.Escort,
                    "Follow you, closing up whenever it drifts too far behind.");
                AddFleetOrderButton("HopeFleetPatrol", "Patrol here", FleetOrder.Patrol,
                    "Circle the selected waypoint.");

                AddFleetStanceButton("HopeFleetDef", "Defensive", FleetStance.Defensive,
                    "Fires only when fired upon.");
                AddFleetStanceButton("HopeFleetAgg", "Aggressive", FleetStance.Aggressive,
                    "Engages anything its faction counts as an enemy.");
                AddFleetStanceButton("HopeFleetHold2", "Hold fire", FleetStance.HoldFire,
                    "Does not shoot at all, whatever happens.");

                var release = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlButton, IMyTextPanel>("HopeFleetRelease");
                release.Title = MyStringId.GetOrCompute("Release");
                release.Tooltip = MyStringId.GetOrCompute(
                    "Give the selected ship back. No refund - you had the use of it.");
                release.Visible = IsFleetConsole;
                release.Enabled = b => IsFleetConsole(b) && FleetPickOf(b) != 0L;
                release.Action = b => FleetSend(FleetPanel.ReleaseCommand(FleetPickOf(b)));
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(release);

                var market = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlListbox, IMyTextPanel>("HopeFleetMarket");
                market.Title = MyStringId.GetOrCompute("For hire");
                market.Tooltip = MyStringId.GetOrCompute(
                    "Ships other players have listed, at the rate they set.");
                market.Visible = IsFleetConsole;
                market.Enabled = IsFleetConsole;
                market.VisibleRowsCount = 5;
                market.Multiselect = false;
                market.ListContent = FleetMarketContent;
                market.ItemSelected = FleetMarketSelected;
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(market);

                var minutes = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlSlider, IMyTextPanel>("HopeFleetMinutes");
                minutes.Title = MyStringId.GetOrCompute("Minutes");
                minutes.Visible = IsFleetConsole;
                minutes.Enabled = IsFleetConsole;
                minutes.SetLimits(5f, 60f);
                minutes.Getter = b => FleetMinutesOf(b);
                minutes.Setter = (b, v) => _fleetMinutes[Key(b)] = Clamp((int)Math.Round(v), 1, 720);
                minutes.Writer = (b, sb) => sb.Append(FleetMinutesOf(b).ToString("F0"));
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(minutes);

                var hire = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlButton, IMyTextPanel>("HopeFleetHire");
                hire.Title = MyStringId.GetOrCompute("Hire");
                hire.Tooltip = MyStringId.GetOrCompute(
                    "Hire the selected listing for the chosen number of minutes. The fee "
                    + "goes to its owner.");
                hire.Visible = IsFleetConsole;
                hire.Enabled = b => IsFleetConsole(b) && FleetPickOf(b) != 0L;
                hire.Action = b => FleetSend(
                    FleetPanel.HireCommand(FleetPickOf(b), (int)FleetMinutesOf(b)));
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(hire);

                _fleetControlsRegistered = true;
                Log(LogLevel.Info, "Fleet console registered on text panels named "
                                   + FleetConsoleTag + ".");
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "RegisterFleetControls failed: " + e.Message +
                                   ". The chat commands are unaffected.");
            }
            return _fleetControlsRegistered;
        }

        private static void AddFleetOrderButton(string id, string title, FleetOrder order,
                                                string tip)
        {
            var b = MyAPIGateway.TerminalControls
                .CreateControl<IMyTerminalControlButton, IMyTextPanel>(id);
            b.Title = MyStringId.GetOrCompute(title);
            b.Tooltip = MyStringId.GetOrCompute(tip);
            b.Visible = IsFleetConsole;

            // Move and Patrol are DISABLED without a waypoint rather than
            // sending a command the server would refuse. A button that
            // cannot work should look like it cannot work.
            bool needsMark = order == FleetOrder.Move || order == FleetOrder.Patrol;
            b.Enabled = blk => IsFleetConsole(blk) && FleetPickOf(blk) != 0L &&
                               (!needsMark || !string.IsNullOrEmpty(FleetWaypointOf(blk)));
            b.Action = blk => FleetSend(FleetPanel.OrderCommand(
                FleetPickOf(blk), order, FleetWaypointOf(blk)));
            MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(b);
        }

        private static void AddFleetStanceButton(string id, string title, FleetStance stance,
                                                 string tip)
        {
            var b = MyAPIGateway.TerminalControls
                .CreateControl<IMyTerminalControlButton, IMyTextPanel>(id);
            b.Title = MyStringId.GetOrCompute(title);
            b.Tooltip = MyStringId.GetOrCompute(tip);
            b.Visible = IsFleetConsole;
            b.Enabled = blk => IsFleetConsole(blk) && FleetPickOf(blk) != 0L;
            b.Action = blk => FleetSend(FleetPanel.StanceCommand(FleetPickOf(blk), stance));
            MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(b);
        }

        private static void FleetShipContent(IMyTerminalBlock block,
                                             List<MyTerminalControlListBoxItem> items,
                                             List<MyTerminalControlListBoxItem> selected)
        {
            var data = FleetPanelOf(block);
            if (data == null) return;
            long picked = FleetPickOf(block);

            for (int i = 0; i < data.Fleet.Count; i++)
            {
                var row = data.Fleet[i];
                if (row == null) continue;
                var item = new MyTerminalControlListBoxItem(
                    MyStringId.GetOrCompute(FleetPanel.RowCaption(row)),
                    MyStringId.GetOrCompute(row.Doing ?? ""), row.GridEntityId);
                items.Add(item);
                if (row.GridEntityId == picked) selected.Add(item);
            }
        }

        private static void FleetShipSelected(IMyTerminalBlock block,
                                              List<MyTerminalControlListBoxItem> chosen)
        {
            if (block == null || chosen == null || chosen.Count == 0) return;
            var id = chosen[0].UserData;
            if (id is long) _fleetPick[Key(block)] = (long)id;
        }

        private static void FleetMarketContent(IMyTerminalBlock block,
                                               List<MyTerminalControlListBoxItem> items,
                                               List<MyTerminalControlListBoxItem> selected)
        {
            var data = FleetPanelOf(block);
            if (data == null) return;
            long picked = FleetPickOf(block);

            for (int i = 0; i < data.Market.Count; i++)
            {
                var row = data.Market[i];
                if (row == null) continue;
                var item = new MyTerminalControlListBoxItem(
                    MyStringId.GetOrCompute(FleetPanel.OfferCaption(row)),
                    MyStringId.GetOrCompute(row.OwnerName ?? ""), row.GridEntityId);
                items.Add(item);
                if (row.GridEntityId == picked) selected.Add(item);
            }
        }

        private static void FleetMarketSelected(IMyTerminalBlock block,
                                                List<MyTerminalControlListBoxItem> chosen)
        {
            FleetShipSelected(block, chosen);
        }

        private static void FleetMarkContent(IMyTerminalBlock block,
                                             List<MyTerminalControlListBoxItem> items,
                                             List<MyTerminalControlListBoxItem> selected)
        {
            var data = FleetPanelOf(block);
            if (data == null) return;
            string picked = FleetWaypointOf(block);

            for (int i = 0; i < data.Waypoints.Count; i++)
            {
                string name = data.Waypoints[i];
                if (string.IsNullOrEmpty(name)) continue;
                var item = new MyTerminalControlListBoxItem(
                    MyStringId.GetOrCompute(name), MyStringId.GetOrCompute(""), name);
                items.Add(item);
                if (string.Equals(name, picked, StringComparison.Ordinal)) selected.Add(item);
            }
        }

        private static void FleetMarkSelected(IMyTerminalBlock block,
                                              List<MyTerminalControlListBoxItem> chosen)
        {
            if (block == null || chosen == null || chosen.Count == 0) return;
            var name = chosen[0].UserData as string;
            if (name != null) _fleetWaypoint[Key(block)] = name;
        }

        /// <summary>
        /// Write one player's fleet onto a console block: the screen text,
        /// and the machine-readable half the controls read back.
        /// </summary>
        public static bool WriteFleetConsole(long blockEntityId, string screen, string machine)
        {
            if (blockEntityId == 0L) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(blockEntityId, out ent)) return false;

                var panel = ent as IMyTextPanel;
                if (panel == null || panel.MarkedForClose) return false;

                panel.ContentType = VRage.Game.GUI.TextPanel.ContentType.TEXT_AND_IMAGE;
                panel.WriteText(screen ?? "", false);

                // The merge, so somebody's own notes and somebody else's
                // script config survive us writing here.
                panel.CustomData = GridBrain.MergeText(panel.CustomData, machine ?? "");
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "WriteFleetConsole failed: " + e.Message);
                return false;
            }
        }

        // --------------------------------------------------------------
        //  Readout panels - [hope market] and friends
        // --------------------------------------------------------------

        /// <summary>
        /// Every text panel in the world carrying a name this mod answers
        /// to as a readout, a job board or a rig panel.
        ///
        /// ONE SWEEP FOR ALL THREE, because the expensive part is walking
        /// every grid's terminal system and doing it three times over would
        /// cost three times as much to learn the same thing. The caller is
        /// told which kind each block is.
        /// </summary>
        /// <summary>
        /// Any text surface in the world, for the sprite probe.
        ///
        /// ANY, deliberately. The question the probe asks - which sprite
        /// names this build has - is a property of the BUILD and not of a
        /// particular block, so the first surface found answers it as well
        /// as the right one would, and looking for a particular one would
        /// mean the probe silently skipped in every world that has not
        /// built a sign yet.
        /// </summary>
        private static IMyTextSurface FindAnyTextSurface()
        {
            try
            {
                var ents = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(ents, e => e is IMyCubeGrid);
                foreach (var e in ents)
                {
                    var grid = e as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;

                    var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                    if (sys == null) continue;

                    var panels = new List<IMyTextPanel>();
                    sys.GetBlocksOfType(panels);

                    for (int i = 0; i < panels.Count; i++)
                    {
                        var surface = panels[i] as IMyTextSurface;
                        if (surface != null) return surface;
                    }
                }
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "Looking for a text surface threw: " + ex.Message);
            }
            return null;
        }

        public static List<PanelBlock> FindHopePanels()
        {
            var found = new List<PanelBlock>();
            try
            {
                var ents = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(ents, e => e is IMyCubeGrid);
                foreach (var e in ents)
                {
                    var grid = e as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;

                    var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                    if (sys == null) continue;

                    var panels = new List<IMyTextPanel>();
                    sys.GetBlocksOfType(panels);

                    for (int i = 0; i < panels.Count; i++)
                    {
                        var p = panels[i];
                        if (p == null || p.MarkedForClose) continue;

                        // The console and the plot own their own blocks and
                        // are published elsewhere. Skipping them here is what
                        // stops a block being drawn twice by two features.
                        if (IsFleetConsole(p) || IsTactical(p)) continue;

                        string name = p.CustomName ?? "";
                        PanelKind kind;

                        // The decision is Panels.Classify's, not this file's.
                        // One of the tags contains another, so the order the
                        // questions are asked in changes the answer - and
                        // that is exactly the kind of rule that has to live
                        // where the harness can check it rather than out
                        // here, where it can only be checked by building a
                        // block and looking at it.
                        if (!Panels.ClassifyBlock(name, out kind)) continue;

                        found.Add(new PanelBlock
                        {
                            EntityId = p.EntityId,
                            Name = name,
                            Kind = kind,
                            OwnerIdentityId = p.OwnerId,
                            GridEntityId = grid.EntityId
                        });
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "FindHopePanels failed: " + e.Message);
            }
            return found;
        }

        /// <summary>
        /// Draw a readout panel.
        ///
        /// TWO WAYS, AND THE FIRST ONE IS DRAWN. A text panel is not limited
        /// to text: IMyTextSurface.DrawFrame takes real rectangles, real
        /// lines, a colour per element and the game's own textures, and a
        /// frame drawn on the SERVER over a surface whose Script is empty is
        /// serialised and sent to every client - MyTextPanelComponent
        /// .DispatchSprites returns early for a client, and queues the
        /// collection for sync when it is the server and Script is "". So
        /// this runs in exactly the place the text writer already ran.
        ///
        /// The text path below it is not dead weight. It is what happens if
        /// the sprite the theme is built from is not in this build's texture
        /// list, and it is what a panel falls back to if drawing throws -
        /// a readout that is plain is worth having; a readout that is blank
        /// is not.
        /// </summary>
        public static bool WritePanel(long blockEntityId, string text)
        {
            if (blockEntityId == 0L) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(blockEntityId, out ent)) return false;

                var panel = ent as IMyTextPanel;
                if (panel == null || panel.MarkedForClose) return false;

                if (SpritesAvailable(panel) && DrawPanelSprites(panel, text)) return true;

                panel.ContentType = VRage.Game.GUI.TextPanel.ContentType.TEXT_AND_IMAGE;

                // SET THE FONT TO SOMETHING THE TEXT ACTUALLY FITS IN.
                //
                // The first live screenshot showed every panel clipping its
                // own words: "PrototechPropulsionUn", "where a stat is short
                // of", "Warden Contracts CLOSE". Nothing was wrong with the
                // text - the panel was simply drawing it at the default
                // font size, where a large LCD holds far fewer than the 44
                // columns this mod wraps to, and the surplus is cut off
                // rather than wrapped.
                //
                // Wrapping to a width while leaving the font alone is only
                // half a decision. The two have to agree, so the writer sets
                // both. Monospace as well, because these readouts came from
                // commands that lay their columns out with spaces, and a
                // proportional font turns a table into a ragged list - the
                // same lesson the manual screen taught this morning, in the
                // other direction.
                panel.Font = PanelFont;
                panel.FontSize = PanelFontSize;
                panel.TextPadding = 2f;
                panel.Alignment = VRage.Game.GUI.TextPanel.TextAlignment.LEFT;

                // THE LOOK. Amber on near-black, which is the palette every
                // ship's console in fiction has had since 1979 and which
                // happens to be the most legible thing you can do with a
                // dark surface across a hangar. The alpha is full: a
                // readable panel beats a stylish one, and a transparent
                // background over a bright planet is neither.
                panel.BackgroundColor = PanelBackground;
                panel.BackgroundAlpha = 255;
                panel.FontColor = PanelForeground;

                panel.WriteText(text ?? "", false);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "WritePanel failed: " + e.Message);
                return false;
            }
        }

        // --------------------------------------------------------------
        //  Drawing a panel
        // --------------------------------------------------------------

        /// <summary>
        /// The texture every drawn element is built from.
        ///
        /// One filled square, scaled: it is the background, the header band,
        /// every hairline, the bar track and the bar fill. Sprites are
        /// stretched to their Size, so a rule is a square one pixel tall and
        /// a bar is a square as wide as the reading.
        /// </summary>
        public const string PanelSquare = "SquareSimple";

        /// <summary>
        /// Whether this build has the texture the theme is built from.
        ///
        /// ASKED, NOT ASSUMED. IMyTextSurface.GetSprites reports what the
        /// game actually ships, so a renamed or missing texture drops this
        /// mod back to the text panel instead of drawing nothing at all -
        /// and the answer is cached because it cannot change inside a
        /// session.
        /// </summary>
        public static bool SpritesAvailable(IMyTextSurface surface)
        {
            if (surface == null) return false;
            if (_spriteCheck.HasValue) return _spriteCheck.Value;

            try
            {
                var names = new List<string>();
                surface.GetSprites(names);

                bool ok = false;
                for (int i = 0; i < names.Count; i++)
                {
                    if (string.Equals(names[i], PanelSquare, StringComparison.Ordinal))
                    {
                        ok = true;
                        break;
                    }
                }

                if (!ok)
                    Log(LogLevel.Warn, "This build has no '" + PanelSquare + "' texture, so " +
                                       "readout panels will be drawn as plain text. Nothing is " +
                                       "broken; they will simply be less pretty.");

                _spriteCheck = ok;
                return ok;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetSprites failed, falling back to text panels: " + e.Message);
                _spriteCheck = false;
                return false;
            }
        }

        private static bool? _spriteCheck;

        /// <summary>
        /// Every sprite name this build has, asked once.
        ///
        /// WHY THE WHOLE LIST AND NOT A LOOKUP. There is no "does this
        /// sprite exist" call; GetSprites fills a list and that is the
        /// only question the surface answers. It cannot change inside a
        /// session - the definitions are built at load - so asking once
        /// and keeping the answer is not a cache of something volatile,
        /// it is reading a constant.
        ///
        /// The list is large (an entry per physical item, per faction
        /// icon, plus the built-ins) which is precisely why a sign must
        /// ASK rather than assume: the names are made from definition ids
        /// at load time, and every mod in the world can add to them.
        /// </summary>
        public static List<string> KnownSprites(IMyTextSurface surface)
        {
            if (_spriteNames != null) return _spriteNames;
            if (surface == null) return new List<string>();

            try
            {
                var names = new List<string>();
                surface.GetSprites(names);
                _spriteNames = names;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetSprites failed, so signs will be drawn without a " +
                                   "picture: " + e.Message);
                _spriteNames = new List<string>();
            }
            return _spriteNames;
        }

        private static List<string> _spriteNames;

        /// <summary>Reset the texture check. For /hope reload and the tests.</summary>
        public static void ForgetSpriteCheck() { _spriteCheck = null; _spriteNames = null; }

        /// <summary>
        /// Write a shopfront, with the picture of what it sells on it.
        ///
        /// Separate from WritePanel because it is the only readout in the
        /// mod that has art, and because the art choice needs the SPEC and
        /// not the composed text - by the time the sign is a string, the
        /// item ids that name the pictures are gone.
        ///
        /// Falls all the way back. No sprites, no picture, no picture that
        /// this build has: each step drops to the one below and the sign
        /// still says what it sells.
        /// </summary>
        public static bool WriteSignPanel(long blockEntityId, string text, SignSpec spec)
        {
            if (blockEntityId == 0L) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(blockEntityId, out ent))
                    return false;

                var panel = ent as IMyTextPanel;
                if (panel == null || panel.MarkedForClose) return false;

                var surface = panel as IMyTextSurface;
                if (surface != null && SpritesAvailable(surface))
                {
                    string art = Sign.ChooseArt(spec, KnownSprites(surface));
                    if (DrawPanelSprites(panel, text, art)) return true;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "WriteSignPanel failed, falling back to a plain sign: " +
                                   e.Message);
            }

            return WritePanel(blockEntityId, text);
        }

        /// <summary>
        /// Draw the readout as sprites. False means "could not", and the
        /// caller falls back to text rather than leaving a blank screen.
        /// </summary>
        private static bool DrawPanelSprites(IMyTextPanel panel, string text)
        {
            return DrawPanelSprites(panel, text, "");
        }

        private static bool DrawPanelSprites(IMyTextPanel panel, string text, string art)
        {
            try
            {
                // SCRIPT with an EMPTY Script is the mode that lets someone
                // else do the drawing. It is also the exact condition
                // MyTextPanelComponent.DispatchSprites tests before queueing
                // the frame for the network, so this is what makes a
                // server-drawn panel appear on a client at all.
                panel.ContentType = VRage.Game.GUI.TextPanel.ContentType.SCRIPT;
                panel.Script = "";
                panel.ScriptBackgroundColor = PanelBackground;
                panel.ScriptForegroundColor = PanelForeground;

                var surface = panel as IMyTextSurface;
                if (surface == null) return false;

                Vector2 texture = surface.TextureSize;
                Vector2 visible = surface.SurfaceSize;
                if (texture.X <= 0f || visible.X <= 0f) return false;

                // The drawable area is centred in the texture, so everything
                // is offset by half the difference. Getting this wrong is
                // how a panel ends up with its content half off the glass.
                Vector2 origin = (texture - visible) / 2f;

                // MEASURED, NOT ASSUMED. Character cell and line height come
                // from the game measuring our own font at our own scale, so
                // a font change or a game update moves the layout with it
                // instead of leaving the text overlapping the furniture.
                var ruler = new StringBuilder("M");
                Vector2 cell = surface.MeasureStringInPixels(ruler, PanelFont, PanelFontSize);
                if (cell.X <= 0f || cell.Y <= 0f) return false;

                float pad = 6f;
                float lineHeight = cell.Y;
                float left = origin.X + pad;
                float right = origin.X + visible.X - pad;
                float usableWidth = right - left;
                if (usableWidth <= cell.X * 4f) return false;

                int rows = (int)((visible.Y - pad * 2f) / lineHeight);
                if (rows < 3) return false;

                // HOW MANY COLUMNS THIS GLASS ACTUALLY HOLDS.
                //
                // In text mode the block wrapped for us and clipped the
                // surplus. Drawing our own sprites means owning that: the
                // composed text is wrapped to Panels.DefaultWidth, and if
                // this surface is narrower than that - a small LCD, a corner
                // screen, a cockpit panel - every line would run off the
                // right edge. Measured, so it is right on all of them.
                int columns = (int)(usableWidth / cell.X);
                if (columns < 8) return false;

                var elements = Panels.Classify(text, rows);

                using (var frame = surface.DrawFrame())
                {
                    // The ground. Drawn rather than left to BackgroundColor
                    // because in SCRIPT mode the background colour is the
                    // script's to paint.
                    frame.Add(Filled(origin + visible / 2f, visible, PanelBackground));

                    // THE BILLBOARD. Behind the words, not beside them: a
                    // sign is read at a glance from a cockpit, and the
                    // picture is there to make somebody look, not to be
                    // studied. Dimmed hard for the same reason - at full
                    // strength it competes with the prices, which are the
                    // part the trip actually turns on.
                    //
                    // Square, sized off the glass rather than off a number,
                    // so it fills a wide LCD and a cockpit screen alike.
                    if (!string.IsNullOrEmpty(art))
                    {
                        float side = Math.Min(visible.X, visible.Y) * 0.72f;
                        frame.Add(new MySprite(SpriteType.TEXTURE, art,
                            new Vector2(origin.X + visible.X - side * 0.5f - pad,
                                        origin.Y + visible.Y * 0.5f),
                            new Vector2(side, side), PanelWatermark));
                    }

                    float y = origin.Y + pad;

                    for (int i = 0; i < elements.Count && i < rows; i++)
                    {
                        var e = elements[i];
                        float indent = e.Indent * cell.X;
                        float x = left + indent;
                        float mid = y + lineHeight / 2f;

                        switch (e.Kind)
                        {
                            case Panels.PanelElementKind.Rule:
                                frame.Add(Filled(new Vector2((x + right) / 2f, mid),
                                                 new Vector2(right - x, 1f), PanelRule));
                                break;

                            case Panels.PanelElementKind.Heading:
                                // A band behind the name, so a section reads
                                // as a section at a glance rather than as a
                                // line that happens to be in capitals.
                                frame.Add(Filled(new Vector2((x + right) / 2f, mid),
                                                 new Vector2(right - x, lineHeight),
                                                 PanelBand));
                                frame.Add(Label(Panels.Fit(e.Text, columns - e.Indent),
                                                new Vector2(x + 2f, y), PanelHeading));
                                break;

                            case Panels.PanelElementKind.Bar:
                                DrawBarRow(frame, e, x, right, y, mid, lineHeight, cell,
                                           columns - e.Indent);
                                break;

                            default:
                                frame.Add(Label(Panels.Fit(e.Text, columns - e.Indent),
                                                new Vector2(x, y), PanelForeground));
                                break;
                        }

                        y += lineHeight;
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                // ONCE. A panel that cannot be drawn is redrawn every few
                // seconds, and a log line per attempt would bury the world.
                if (!_spriteDrawFailed)
                {
                    _spriteDrawFailed = true;
                    Log(LogLevel.Warn, "Drawing a readout panel threw, so panels will be " +
                                       "written as plain text from here: " + e.Message);
                }
                _spriteCheck = false;
                return false;
            }
        }

        private static bool _spriteDrawFailed;

        /// <summary>
        /// A label, a real bar and a reading, laid out across the row.
        ///
        /// The reading is measured and its width reserved before the track
        /// is sized, so a bar never grows over the number it exists to
        /// annotate - which is the same rule Panels.BarRow follows in text.
        /// </summary>
        /// <remarks>
        /// The frame is taken BY VALUE and that is safe, which is worth
        /// saying because it does not look it. MySpriteDrawFrame is a struct,
        /// but its Add only ever reads the MyList reference it was built
        /// with and never assigns it - so a copy appends to the same list the
        /// caller will submit. It cannot be passed by ref instead: C# will
        /// not hand out a ref to a using-statement variable.
        /// </remarks>
        private static void DrawBarRow(VRage.Game.GUI.TextPanel.MySpriteDrawFrame frame,
                                       Panels.PanelElement e,
                                       float x, float right, float y, float mid,
                                       float lineHeight, Vector2 cell, int columns)
        {
            // The reading first, and the label gets whatever is left. Same
            // order of precedence Panels.BarRow uses in text, for the same
            // reason: a row that lost its number has lost its point.
            string value = Panels.Fit(e.Value, columns);
            string label = Panels.Fit(e.Text, Math.Max(0, columns - value.Length - 1));

            float labelWidth = label.Length * cell.X;
            float valueWidth = value.Length * cell.X;

            frame.Add(Label(label, new Vector2(x, y), PanelForeground));
            frame.Add(Label(value, new Vector2(right - valueWidth, y), PanelForeground));

            float trackLeft = x + labelWidth + cell.X;
            float trackRight = right - valueWidth - cell.X;
            float trackWidth = trackRight - trackLeft;

            // No room to draw one is not a failure - the label and the
            // reading are already there, which is the information.
            if (trackWidth < cell.X * 3f) return;

            float height = lineHeight * 0.45f;

            frame.Add(Filled(new Vector2((trackLeft + trackRight) / 2f, mid),
                             new Vector2(trackWidth, height), PanelTrack));

            float fill = (float)(trackWidth * e.Fraction);
            if (fill <= 0f) return;

            frame.Add(Filled(new Vector2(trackLeft + fill / 2f, mid),
                             new Vector2(fill, height), PanelForeground));
        }

        /// <summary>A filled rectangle, centred on a point.</summary>
        private static VRage.Game.GUI.TextPanel.MySprite Filled(Vector2 centre, Vector2 size,
                                                                Color colour)
        {
            var s = VRage.Game.GUI.TextPanel.MySprite.CreateSprite(PanelSquare, centre, size);
            s.Color = colour;
            return s;
        }

        /// <summary>A line of text, positioned by its top-left corner.</summary>
        private static VRage.Game.GUI.TextPanel.MySprite Label(string text, Vector2 at, Color colour)
        {
            var s = VRage.Game.GUI.TextPanel.MySprite.CreateText(
                text ?? "", PanelFont, colour, PanelFontSize,
                VRage.Game.GUI.TextPanel.TextAlignment.LEFT);
            s.Position = at;
            return s;
        }

        /// <summary>The font both paths draw in. Monospace because the
        /// commands lay their columns out with spaces.</summary>
        public const string PanelFont = "Monospace";

        /// <summary>
        /// Font size for a readout panel.
        ///
        /// Chosen against Panels.DefaultWidth, and the two are ONE SETTING:
        /// columns scale as 1/size, so 44 at 0.5 and 56 at 0.4 fill the same
        /// glass. Change one without the other and the renderer cuts the
        /// surplus off mid-word.
        ///
        /// 0.4 rather than 0.5 because the screens worth copying in this
        /// game are dense - a readout is a wall of numbers you scan, not a
        /// page you read.
        /// </summary>
        public const float PanelFontSize = 0.4f;

        /// <summary>Near-black, not black: a true zero reads as a dead
        /// screen rather than a lit one.</summary>
        public static readonly Color PanelBackground = new Color(4, 7, 10);

        /// <summary>
        /// Cyan, the colour the game's own consoles and holograms are lit
        /// in, and the colour the readout mods worth copying use.
        ///
        /// This was amber for one build, on the reasoning that warm text
        /// stands off a blue-white planet better. It does - and it also
        /// looks like a piece of somebody else's software bolted to the
        /// wall. Matching the game beats being legible against a horizon
        /// the panel is rarely seen against.
        /// </summary>
        public static readonly Color PanelForeground = new Color(0, 200, 255);

        /// <summary>Section headings, a shade brighter than the body.</summary>
        public static readonly Color PanelHeading = new Color(170, 235, 255);

        /// <summary>Hairlines. Dim enough to divide without competing.</summary>
        public static readonly Color PanelRule = new Color(0, 90, 120);

        /// <summary>The band behind a section heading.</summary>
        public static readonly Color PanelBand = new Color(0, 40, 58);

        /// <summary>The unfilled part of a bar.</summary>
        public static readonly Color PanelTrack = new Color(0, 55, 75);

        /// <summary>
        /// The billboard picture, behind the words.
        ///
        /// The alpha is the whole decision. The game's item icons are lit
        /// and coloured for a toolbar, at full strength against this
        /// palette they are the brightest thing on the glass, and the
        /// prices - which are what the sign is actually for - stop being
        /// the thing the eye lands on. Forty-odd out of 255 is enough to
        /// read as a picture across a hangar and not enough to argue with
        /// a number a metre away.
        /// </summary>
        public static readonly Color PanelWatermark = new Color(255, 255, 255, 44);

        // --------------------------------------------------------------
        //  The buttons: a job board's Take, and a rig panel's Register
        //
        //  A READER CANNOT ACT, and that is the point of the split. The
        //  timer draws; a person presses. Both buttons submit through the
        //  same route the fleet console uses, which dispatches as whoever
        //  is at the keyboard - so a button carries exactly the authority
        //  the presser already had and never the block owner's.
        // --------------------------------------------------------------

        private static bool _panelControlsRegistered;
        private static Action<string> _panelSubmit;
        private static int _selectedJob;

        private static bool IsJobBoardBlock(IMyTerminalBlock b)
        {
            return b != null && Panels.IsJobBoard(b.CustomName);
        }

        private static bool IsRigPanelBlock(IMyTerminalBlock b)
        {
            return b != null && Panels.IsRigPanel(b.CustomName);
        }

        private static bool IsSettingsPanelBlock(IMyTerminalBlock b)
        {
            return b != null && Panels.IsSettingsPanel(b.CustomName);
        }

        /// <summary>
        /// One settings button, built from its row in Panels.SettingsButtons.
        ///
        /// THE ROW IS THE TRUTH and this only renders it. Nine
        /// near-identical registrations written out by hand would be nine
        /// chances to paste a command that no longer exists, and a button
        /// wired to a dead verb does nothing at all - no error, no log
        /// line. Keeping the list on the pure side is what lets the
        /// harness check every command against the relay before it ships.
        /// </summary>
        private static void AddSettingsButton(Action<string> submit, Panels.SettingsButton spec)
        {
            string command = spec.Command;
            var b = MyAPIGateway.TerminalControls
                .CreateControl<IMyTerminalControlButton, IMyTextPanel>(spec.Id);
            b.Title = MyStringId.GetOrCompute(spec.Title);
            b.Tooltip = MyStringId.GetOrCompute(spec.Tooltip);
            b.Visible = IsSettingsPanelBlock;
            b.Enabled = IsSettingsPanelBlock;
            b.Action = block =>
            {
                try { if (submit != null) submit(HopelessEncountersRelay.Prefix + " " + command); }
                catch (Exception e)
                {
                    Log(LogLevel.Warn, "settings button '" + command + "' threw: " + e.Message);
                }
            };
            MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(b);
        }

        public static bool RegisterPanelControls(Action<string> submit)
        {
            if (_panelControlsRegistered) return true;

            try
            {
                if (MyAPIGateway.Utilities != null && MyAPIGateway.Utilities.IsDedicated)
                    return false;

                _panelSubmit = submit;

                // ---- the job board ----------------------------------
                var jsep = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlSeparator, IMyTextPanel>("HopeJobSep");
                jsep.Visible = IsJobBoardBlock;
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(jsep);

                var jtitle = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlLabel, IMyTextPanel>("HopeJobTitle");
                jtitle.Label = MyStringId.GetOrCompute("CONTRACT BOARD");
                jtitle.Visible = IsJobBoardBlock;
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(jtitle);

                var jobs = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlListbox, IMyTextPanel>("HopeJobList");
                jobs.Title = MyStringId.GetOrCompute("On offer");
                jobs.Tooltip = MyStringId.GetOrCompute(
                    "Contracts posted near this board. Pick one, then press Take.");
                jobs.Visible = IsJobBoardBlock;
                jobs.Enabled = IsJobBoardBlock;
                jobs.VisibleRowsCount = 6;
                jobs.Multiselect = false;
                jobs.ListContent = JobListContent;
                jobs.ItemSelected = JobSelected;
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(jobs);

                var take = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlButton, IMyTextPanel>("HopeJobTake");
                take.Title = MyStringId.GetOrCompute("Take this contract");
                take.Tooltip = MyStringId.GetOrCompute(
                    "Claims it for YOU - the person pressing - not for whoever owns the board.");
                take.Visible = IsJobBoardBlock;
                take.Enabled = IsJobBoardBlock;
                take.Action = TakeJobPressed;
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(take);

                // ---- the settings panel ------------------------------
                //
                // EVERY BUTTON SUBMITS A COMMAND. None of them reaches into
                // the config directly, and that is deliberate: Commands.
                // Execute already decides who may change what, in one
                // place. A button with its own permission check would be a
                // second place for the two to disagree, which is the exact
                // mistake HudTest caught in the Rich HUD pages.
                //
                // So a player without rights can press these and be told
                // no, in the same words they would get from typing it.
                var ssep = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlSeparator, IMyTextPanel>("HopeSetSep");
                ssep.Visible = IsSettingsPanelBlock;
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(ssep);

                var stitle = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlLabel, IMyTextPanel>("HopeSetTitle");
                stitle.Label = MyStringId.GetOrCompute("HOPELESS ENCOUNTERS - SETTINGS");
                stitle.Visible = IsSettingsPanelBlock;
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(stitle);

                var setButtons = Panels.SettingsButtons();
                for (int i = 0; i < setButtons.Length; i++)
                    AddSettingsButton(submit, setButtons[i]);

                // ---- the rig panel -----------------------------------
                var rsep = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlSeparator, IMyTextPanel>("HopeRigSep");
                rsep.Visible = IsRigPanelBlock;
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(rsep);

                var rtitle = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlLabel, IMyTextPanel>("HopeRigTitle");
                rtitle.Label = MyStringId.GetOrCompute("MINING RIG");
                rtitle.Visible = IsRigPanelBlock;
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(rtitle);

                var reg = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlButton, IMyTextPanel>("HopeRigRegister");
                reg.Title = MyStringId.GetOrCompute("Register this grid as a rig");
                reg.Tooltip = MyStringId.GetOrCompute(
                    "Registers the grid this panel is on, so its power draw earns a share " +
                    "of each issuance. Press again to stop.");
                reg.Visible = IsRigPanelBlock;
                reg.Enabled = IsRigPanelBlock;
                reg.Action = RigRegisterPressed;
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(reg);

                var unreg = MyAPIGateway.TerminalControls
                    .CreateControl<IMyTerminalControlButton, IMyTextPanel>("HopeRigUnregister");
                unreg.Title = MyStringId.GetOrCompute("Stop mining with this grid");
                unreg.Tooltip = MyStringId.GetOrCompute(
                    "Takes this grid off the rig list. It stops earning.");
                unreg.Visible = IsRigPanelBlock;
                unreg.Enabled = IsRigPanelBlock;
                unreg.Action = RigUnregisterPressed;
                MyAPIGateway.TerminalControls.AddControl<IMyTextPanel>(unreg);

                _panelControlsRegistered = true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "RegisterPanelControls failed: " + e.Message +
                                   ". The chat commands are unaffected.");
            }
            return _panelControlsRegistered;
        }

        /// <summary>The job list the board is currently showing. Filled by
        /// the director each redraw, because only it knows the jobs.</summary>
        public static List<Panels.JobRow> BoardJobs = new List<Panels.JobRow>();

        private static void JobListContent(IMyTerminalBlock block,
                                           List<MyTerminalControlListBoxItem> items,
                                           List<MyTerminalControlListBoxItem> selected)
        {
            try
            {
                var rows = BoardJobs;
                for (int i = 0; i < rows.Count; i++)
                {
                    var item = new MyTerminalControlListBoxItem(
                        MyStringId.GetOrCompute(Panels.JobCaption(rows[i])),
                        MyStringId.GetOrCompute("Press Take to claim this contract."),
                        rows[i].Number);
                    items.Add(item);
                    if (rows[i].Number == _selectedJob) selected.Add(item);
                }
            }
            catch (Exception e) { Log(LogLevel.Warn, "JobListContent failed: " + e.Message); }
        }

        private static void JobSelected(IMyTerminalBlock block,
                                        List<MyTerminalControlListBoxItem> selected)
        {
            try
            {
                _selectedJob = 0;
                if (selected == null || selected.Count == 0) return;
                if (selected[0].UserData is int) _selectedJob = (int)selected[0].UserData;
            }
            catch (Exception e) { Log(LogLevel.Warn, "JobSelected failed: " + e.Message); }
        }

        private static void TakeJobPressed(IMyTerminalBlock block)
        {
            try
            {
                if (_panelSubmit == null) return;
                string cmd = Panels.TakeCommand(_selectedJob);
                if (cmd == null)
                {
                    ShowLocalChat("Hopeless", "Pick a contract from the list first.");
                    return;
                }
                _panelSubmit(cmd);
            }
            catch (Exception e) { Log(LogLevel.Warn, "TakeJobPressed failed: " + e.Message); }
        }

        private static void RigRegisterPressed(IMyTerminalBlock block)
        {
            try { if (_panelSubmit != null) _panelSubmit(Panels.RigCommand(false)); }
            catch (Exception e) { Log(LogLevel.Warn, "RigRegisterPressed failed: " + e.Message); }
        }

        private static void RigUnregisterPressed(IMyTerminalBlock block)
        {
            try { if (_panelSubmit != null) _panelSubmit(Panels.RigCommand(true)); }
            catch (Exception e) { Log(LogLevel.Warn, "RigUnregisterPressed failed: " + e.Message); }
        }

        /// <summary>Every text panel in the world flagged as a console.</summary>
        public static List<long> FindFleetConsoles()
        {
            var found = new List<long>();
            try
            {
                var grids = new HashSet<IMyCubeGrid>();
                var ents = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(ents, e => e is IMyCubeGrid);
                foreach (var e in ents)
                {
                    var grid = e as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;

                    var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                    if (sys == null) continue;

                    var panels = new List<IMyTextPanel>();
                    sys.GetBlocksOfType(panels);
                    for (int i = 0; i < panels.Count; i++)
                        if (IsFleetConsole(panels[i])) found.Add(panels[i].EntityId);
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "FindFleetConsoles failed: " + e.Message);
            }
            return found;
        }

        // ==============================================================
        //  THE COMMAND SHIP
        //
        //  A flagship is a grid you own carrying a fleet console and an
        //  antenna. The antenna is the interesting half: its Radius is a
        //  real number off a real block that had to be built, powered and
        //  kept alive, and it is what decides how far your orders reach.
        //  That is the honest version of an ansible.
        // ==============================================================

        /// <summary>Read the command capability off a grid: the best working
        /// broadcast on it, and whether a laser link is up.</summary>
        public static bool ReadFlagship(long gridEntityId, out double antennaMetres,
                                        out bool laserUp, out long laserTarget)
        {
            antennaMetres = 0.0;
            laserUp = false;
            laserTarget = 0L;
            if (gridEntityId == 0L) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return false;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return false;

                var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                if (sys == null) return false;

                var radios = new List<IMyRadioAntenna>();
                sys.GetBlocksOfType(radios);
                for (int i = 0; i < radios.Count; i++)
                {
                    var a = radios[i];
                    if (a == null || a.MarkedForClose) continue;

                    // Working AND broadcasting. An antenna switched to
                    // receive-only is not relaying anybody's orders, and a
                    // dead one is a block, not a range.
                    if (!a.IsFunctional || !a.IsWorking) continue;
                    if (!a.EnableBroadcasting) continue;
                    if (a.Radius > antennaMetres) antennaMetres = a.Radius;
                }

                var lasers = new List<IMyLaserAntenna>();
                sys.GetBlocksOfType(lasers);
                for (int i = 0; i < lasers.Count; i++)
                {
                    var l = lasers[i];
                    if (l == null || l.MarkedForClose) continue;
                    if (!l.IsFunctional || !l.IsWorking) continue;
                    if (l.Status != Sandbox.ModAPI.Ingame.MyLaserAntennaStatus.Connected) continue;

                    laserUp = true;

                    // Whatever grid its target coordinates land on. A laser
                    // is aimed at a POINT, so the ship it commands is
                    // whichever one is sitting on that point.
                    laserTarget = GridNearest(l.TargetCoords, 500.0);
                    break;
                }

                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ReadFlagship failed: " + e.Message);
                return false;
            }
        }

        /// <summary>The nearest grid to a point within a radius, or 0.</summary>
        public static long GridNearest(Vector3D at, double radius)
        {
            if (!at.IsValid() || radius <= 0.0) return 0L;
            try
            {
                var sphere = new BoundingSphereD(at, radius);
                var hits = MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere);
                if (hits == null) return 0L;

                long best = 0L; double bestD = double.MaxValue;
                for (int i = 0; i < hits.Count; i++)
                {
                    var grid = hits[i] as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;
                    double d = Vector3D.DistanceSquared(grid.GetPosition(), at);
                    if (d < bestD) { bestD = d; best = grid.EntityId; }
                }
                return best;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GridNearest failed: " + e.Message);
                return 0L;
            }
        }

        /// <summary>Local up: away from the ground where there is any, and the
        /// world's own up where there is not. A plan view has to be flat
        /// against SOMETHING.</summary>
        public static Vector3D LocalUp(Vector3D at)
        {
            try
            {
                float interference;
                Vector3D g = MyAPIGateway.Physics.CalculateNaturalGravityAt(at, out interference);
                if (g.LengthSquared() > 0.0001) return Vector3D.Normalize(-g);
            }
            catch (Exception) { }
            return Vector3D.Up;
        }

        // ---- the tactical plot ---------------------------------------

        /// <summary>Text panels flagged as a tactical plot.</summary>
        public const string TacticalTag = "[tactical]";

        private static bool IsTactical(IMyTerminalBlock block)
        {
            if (block == null) return false;
            var name = block.CustomName;
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf(TacticalTag, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static List<long> FindTacticalPlots()
        {
            var found = new List<long>();
            try
            {
                var ents = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(ents, e => e is IMyCubeGrid);
                foreach (var e in ents)
                {
                    var grid = e as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;

                    var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                    if (sys == null) continue;

                    var panels = new List<IMyTextPanel>();
                    sys.GetBlocksOfType(panels);
                    for (int i = 0; i < panels.Count; i++)
                        if (IsTactical(panels[i])) found.Add(panels[i].EntityId);
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "FindTacticalPlots failed: " + e.Message);
            }
            return found;
        }

        /// <summary>The drawable size of a plot panel, so the geometry can be
        /// worked out before anything is drawn.</summary>
        public static bool TacticalSurface(long blockEntityId, out Vector2 size)
        {
            size = new Vector2(512f, 512f);
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(blockEntityId, out ent)) return false;
                var surface = ent as Sandbox.ModAPI.Ingame.IMyTextSurface;
                if (surface == null) return false;
                size = surface.SurfaceSize;
                return size.X > 1f && size.Y > 1f;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TacticalSurface failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Draw the plot.
        ///
        /// Sprites, not text: DrawFrame gives real 2D primitives, so a
        /// contact is a dot at a bearing rather than a row in a table. The
        /// caller has already worked out every position in pixels - this
        /// only picks shapes and colours.
        /// </summary>
        public static bool DrawTactical(long blockEntityId, List<PlotMark> marks,
                                        List<double> rings, double metresPerPixel,
                                        string title, string footer)
        {
            if (blockEntityId == 0L) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(blockEntityId, out ent)) return false;

                var surface = ent as Sandbox.ModAPI.Ingame.IMyTextSurface;
                if (surface == null) return false;

                surface.ContentType = VRage.Game.GUI.TextPanel.ContentType.SCRIPT;
                surface.Script = "";
                surface.ScriptBackgroundColor = new Color(6, 10, 16);

                Vector2 size = surface.SurfaceSize;
                Vector2 middle = size * 0.5f;

                using (var frame = surface.DrawFrame())
                {
                    // Range rings first, so contacts sit on top of them.
                    if (rings != null && metresPerPixel > 0.0)
                    {
                        for (int i = 0; i < rings.Count; i++)
                        {
                            float px = (float)(rings[i] / metresPerPixel) * 2f;
                            if (px < 8f || px > Math.Max(size.X, size.Y) * 2f) continue;
                            var ring = MySprite.CreateSprite("Circle", middle, new Vector2(px, px));
                            ring.Color = new Color(24, 54, 62);
                            frame.Add(ring);

                            var hole = MySprite.CreateSprite("Circle", middle,
                                                             new Vector2(px - 2f, px - 2f));
                            hole.Color = new Color(6, 10, 16);
                            frame.Add(hole);
                        }
                    }

                    if (marks != null)
                    {
                        for (int i = 0; i < marks.Count; i++) DrawMark(frame, marks[i]);
                    }

                    if (!string.IsNullOrEmpty(title))
                    {
                        var t = MySprite.CreateText(title, "Monospace", new Color(120, 200, 220),
                                                    0.7f, TextAlignment.LEFT);
                        t.Position = new Vector2(10f, 6f);
                        frame.Add(t);
                    }
                    if (!string.IsNullOrEmpty(footer))
                    {
                        var f = MySprite.CreateText(footer, "Monospace", new Color(96, 116, 140),
                                                    0.6f, TextAlignment.LEFT);
                        f.Position = new Vector2(10f, size.Y - 26f);
                        frame.Add(f);
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "DrawTactical failed: " + e.Message);
                return false;
            }
        }

        private static void DrawMark(MySpriteDrawFrame frame, PlotMark m)
        {
            Color colour;
            float dot;
            string shape = "Circle";

            switch (m.Kind)
            {
                case PlotKind.Flagship:
                    colour = new Color(239, 138, 44); dot = 16f; shape = "SquareSimple"; break;
                case PlotKind.Player:
                    colour = new Color(230, 236, 244); dot = 10f; break;
                case PlotKind.Destination:
                    colour = new Color(95, 191, 135); dot = 8f; shape = "SquareSimple"; break;
                case PlotKind.Unreachable:
                    colour = new Color(120, 96, 96); dot = 10f; break;
                default:
                    colour = new Color(111, 182, 203); dot = 12f; break;
            }

            // A destination is drawn with its leg back to the ship, because
            // a waypoint with no line to it is just another contact.
            if (m.Kind == PlotKind.Destination)
            {
                Vector2 span = m.At - m.From;
                float length = span.Length();
                if (length > 1f)
                {
                    var leg = MySprite.CreateSprite("SquareSimple",
                        m.From + span * 0.5f, new Vector2(length, 1f));
                    leg.Color = new Color(40, 92, 66);
                    leg.RotationOrScale = (float)Math.Atan2(span.Y, span.X);
                    frame.Add(leg);
                }
            }

            var body = MySprite.CreateSprite(shape, m.At, new Vector2(dot, dot));
            body.Color = colour;
            frame.Add(body);

            // An edge contact is hollowed out, so "off the plot" reads
            // differently from "right there" at a glance.
            if (m.Edge || m.Kind == PlotKind.Unreachable)
            {
                var inner = MySprite.CreateSprite(shape, m.At, new Vector2(dot - 4f, dot - 4f));
                inner.Color = new Color(6, 10, 16);
                frame.Add(inner);
            }

            if (!string.IsNullOrEmpty(m.Label))
            {
                var text = MySprite.CreateText(m.Label, "Monospace", colour, 0.5f,
                                               TextAlignment.LEFT);
                text.Position = m.At + new Vector2(dot * 0.6f + 3f, -8f);
                frame.Add(text);
            }
        }

        // ---- the bridge camera ---------------------------------------

        /// <summary>
        /// Put the caller into the detached command view, above their fleet.
        ///
        /// This is the game's own spectator camera, which it exposes to mods
        /// through MyAPIGateway.SpectatorTools - Free is the detached one.
        /// Client-side by nature: it is a camera, and only the person looking
        /// through it has one.
        /// </summary>
        public static bool EnterCommandView(Vector3D at)
        {
            try
            {
                var tools = MyAPIGateway.SpectatorTools;
                if (tools == null) return false;

                tools.SetMode(MyCameraMode.Free);
                if (at.IsValid()) MyAPIGateway.Session.SetCameraController(
                    MyCameraControllerEnum.Spectator, null, at);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "EnterCommandView failed: " + e.Message);
                return false;
            }
        }

        public static bool LeaveCommandView()
        {
            try
            {
                var tools = MyAPIGateway.SpectatorTools;
                if (tools != null) tools.SetMode(MyCameraMode.None);

                var me = MyAPIGateway.Session != null ? MyAPIGateway.Session.Player : null;
                if (me != null && me.Character != null)
                    MyAPIGateway.Session.SetCameraController(
                        MyCameraControllerEnum.Entity, me.Character);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "LeaveCommandView failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Save a squadron into one of the game's own tracked slots, so it
        /// can be recalled with the camera's existing keys.
        ///
        /// Keen built control groups and exposed them; this only points them
        /// at a squadron. Failing here costs the shortcut, not the squadron.
        /// </summary>
        public static bool TrackSlot(int slot, long gridEntityId)
        {
            try
            {
                var tools = MyAPIGateway.SpectatorTools;
                if (tools == null) return false;

                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return false;

                tools.SetTarget(ent);
                tools.SaveTrackedSlot(slot);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TrackSlot failed: " + e.Message);
                return false;
            }
        }

        /// <summary>Who owns one block, or 0. Used to decide whose fleet a
        /// console shows.</summary>
        public static long BlockOwner(long blockEntityId)
        {
            if (blockEntityId == 0L) return 0L;
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(blockEntityId, out ent)) return 0L;
                var block = ent as IMyTerminalBlock;
                if (block == null || block.MarkedForClose) return 0L;
                return block.OwnerId;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "BlockOwner failed: " + e.Message);
                return 0L;
            }
        }

        /// <summary>A player's display name from their identity, or "".</summary>
        public static string PlayerName(long identityId)
        {
            if (identityId == 0L) return "";
            try
            {
                var players = new List<IMyPlayer>();
                MyAPIGateway.Players.GetPlayers(players,
                    p => p != null && p.IdentityId == identityId);
                if (players.Count > 0 && players[0].DisplayName != null)
                    return players[0].DisplayName;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "PlayerName failed: " + e.Message);
            }
            return "";
        }

        private static long Key(IMyTerminalBlock block)
        {
            return block == null ? 0L : block.EntityId;
        }

        private static int Clamp(int v, int lo, int hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }

        private static float ShopQtyOf(IMyTerminalBlock block)
        {
            int q;
            return _shopQty.TryGetValue(Key(block), out q) ? q : 1;
        }

        /// <summary>
        /// <summary>
        /// The owner's own line off a sign block, already cleaned.
        ///
        /// Read out of this mod's own section of CustomData, so a player
        /// who keeps a script config on the same block keeps it - the same
        /// merge that protects the shop catalogue protects this.
        ///
        /// Cleaning happens in Sign.Tagline, where a harness can reach it.
        /// What comes back here is safe to draw or empty, never anything in
        /// between.
        /// </summary>
        public static string ReadSignTagline(long blockEntityId)
        {
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(blockEntityId, out ent)) return "";

                var block = ent as IMyTerminalBlock;
                if (block == null) return "";

                return Sign.Tagline(GridBrain.SectionBody(block.CustomData));
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ReadSignTagline failed: " + e.Message);
                return "";
            }
        }

        /// Read the panel off the block. Not cached: CustomData changes when
        /// the station restocks, and a cached price list is a price list
        /// that lies. Parsing a few lines is cheaper than being wrong.
        /// </summary>
        private static ShopPanelData PanelOf(IMyTerminalBlock block)
        {
            try
            {
                if (block == null) return null;
                return ShopPanel.Parse(GridBrain.SectionBody(block.CustomData));
            }
            catch { return null; }
        }

        private static bool HasShopPanel(IMyTerminalBlock block)
        {
            var panel = PanelOf(block);
            return panel != null && panel.Any;
        }

        private static ShopPanelEntry SelectedEntry(IMyTerminalBlock block)
        {
            var panel = PanelOf(block);
            if (panel == null || !panel.Any) return null;

            string pick;
            if (!_shopPick.TryGetValue(Key(block), out pick) || string.IsNullOrEmpty(pick))
                return null;

            for (int i = 0; i < panel.Entries.Count; i++)
            {
                var e = panel.Entries[i];
                if (e != null && SameKey(e, pick)) return e;
            }
            return null;
        }

        /// <summary>
        /// A selection is a SIDE plus a key, not a key. A station that both
        /// sells ice and buys ice has two lines, and picking one of them has
        /// to mean the one that was picked.
        /// </summary>
        private static string PickKey(ShopPanelEntry e)
        {
            return e == null ? "" : ((int)e.Side) + "|" + e.Key;
        }

        private static bool SameKey(ShopPanelEntry e, string pick)
        {
            return string.Equals(PickKey(e), pick, StringComparison.OrdinalIgnoreCase);
        }

        private static void ShopListContent(IMyTerminalBlock block,
                                            List<MyTerminalControlListBoxItem> items,
                                            List<MyTerminalControlListBoxItem> selected)
        {
            try
            {
                var panel = PanelOf(block);
                if (panel == null) return;

                string pick;
                _shopPick.TryGetValue(Key(block), out pick);

                for (int i = 0; i < panel.Entries.Count; i++)
                {
                    var e = panel.Entries[i];
                    if (e == null) continue;

                    var item = new MyTerminalControlListBoxItem(
                        MyStringId.GetOrCompute(ShopPanel.LineFor(panel, e)),
                        MyStringId.GetOrCompute(e.Key),
                        PickKey(e));

                    items.Add(item);
                    if (!string.IsNullOrEmpty(pick) && SameKey(e, pick)) selected.Add(item);
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "Shop list failed: " + e.Message);
            }
        }

        private static void ShopItemSelected(IMyTerminalBlock block,
                                             List<MyTerminalControlListBoxItem> selected)
        {
            try
            {
                if (selected == null || selected.Count == 0)
                {
                    _shopPick.Remove(Key(block));
                    return;
                }
                _shopPick[Key(block)] = selected[0].UserData as string ?? "";
            }
            catch { }
        }

        /// <summary>
        /// Buy or Sell. Note what this does NOT do: it does not move goods,
        /// touch a wallet, or consult the ledger. It builds the string a
        /// player would have typed and hands it over.
        /// </summary>
        private static void ShopAct(IMyTerminalBlock block, bool buying)
        {
            try
            {
                var panel = PanelOf(block);
                var entry = SelectedEntry(block);
                if (panel == null || entry == null) return;

                // Buy and Sell name what the PLAYER is doing, so pressing
                // Sell on a line the counter offers has to become a sell,
                // not a buy of the same line. CommandFor reads the side off
                // the entry, so the side is flipped here rather than there -
                // one place decides, and it is the one holding the button.
                var acted = buying
                    ? entry
                    : new ShopPanelEntry(
                        entry.Side == ShopSide.Offer ? ShopSide.Order : ShopSide.Offer,
                        entry.Key, entry.Display, entry.PricePerUnit, entry.Quantity);

                string command = ShopPanel.CommandFor(panel, acted, (int)ShopQtyOf(block));
                if (command.Length == 0) return;

                if (_shopSubmit != null) _shopSubmit(command);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "Shop action failed: " + e.Message);
            }
        }

        // ==============================================================
        //  Rich HUD Master - OPTIONAL, in the strong sense
        //
        //  Rich HUD Master (workshop 1965654081) is a UI framework other
        //  mods can draw real windowed interfaces with. This mod supports
        //  it and does not need it: with Master absent nothing here does
        //  anything, nothing logs an error, and every command behaves
        //  exactly as it did before. Same promise as Vanilla+ and
        //  WeaponCore, kept the same way - by asking, never by requiring.
        //
        //  WHY THIS IS HAND-WRITTEN rather than the official client.
        //
        //  Rich HUD ships a Client module you are meant to copy into your
        //  own mod: several hundred files of somebody else's C#, all of it
        //  touching Keen's API. Dropping that in would break the one rule
        //  this codebase actually has - exactly one file talks to the game,
        //  and every method in it has a self-test probe. It would also mean
        //  that the next time Keen moves something, the breakage would be
        //  in a third party's code sitting inside our mod.
        //
        //  So this speaks the wire protocol instead. Two hundred lines,
        //  behind the same wall as everything else, probed like everything
        //  else.
        //
        //  THE PROTOCOL, read out of Master's own source rather than
        //  guessed (RichHudMaster.cs, RichHudClient.cs, MsgEnums.cs):
        //
        //    Master listens on mod-message channel 1965654081.
        //    Master announces readiness by sending its own id on channel
        //      1314086443, the "client queue".
        //    A client registers by sending, on Master's channel, a tuple
        //      { name, Action<int,object> receive, Action reload, apiVersion }.
        //    Master answers through that receive delegate with
        //      RegistrationSuccessful(2) and { unregister, getApiData,
        //      apiVersion }, or RegistrationFailed(3) and a reason string.
        //    Supported API versions are 7 through 13 inclusive.
        //
        //  WHAT IS HERE AND WHAT IS NOT. This is the connection: it
        //  registers, negotiates a version, holds the accessors Master
        //  hands back, and lets go cleanly on unload. It does NOT yet draw
        //  a terminal page - that needs the nested control-container
        //  protocol, which is mapped but not written. /hope hud says which
        //  of those two states you are in, because a UI integration that
        //  silently does nothing is exactly the sort of half-finished claim
        //  that got this mod unlisted once already.
        // ==============================================================

        private const long RichHudModId = 1965654081L;
        private const long RichHudQueueId = 1314086443L;

        /// <summary>
        /// The API version we speak. 13 is HudNodeHandleSupport, the newest
        /// Master accepts as of Rich HUD 1.3.3.0. Master refuses anything
        /// above its own ceiling, so this is pinned rather than optimistic:
        /// bumping it is a deliberate act after re-reading their source, not
        /// a number that drifts upward and starts failing registration on
        /// somebody else's machine.
        /// </summary>
        private const int RichHudApiVersion = 13;

        private const int RichHudMinApiVersion = 7;

        private static bool _richHudListening;
        private static bool _richHudRegistered;
        private static string _richHudError = "";
        private static int _richHudServerVersion;
        private static Action _richHudUnregister;
        private static Func<int, object> _richHudGetApiData;
        private static readonly Action<object> _richHudQueueHandler = RichHudOnQueue;

        /// <summary>True once Master has accepted us and handed back accessors.</summary>
        public static bool RichHudReady { get { return _richHudRegistered; } }

        /// <summary>Why it is not connected, in words. Says so when it is.</summary>
        public static string RichHudStatus
        {
            get
            {
                if (_richHudRegistered)
                    return "connected (API v" + _richHudServerVersion + ")";
                if (_richHudError.Length > 0) return _richHudError;
                if (_richHudListening) return "not installed, or not loaded yet";
                return "not started";
            }
        }

        /// <summary>
        /// Start listening for Rich HUD Master and offer to register.
        ///
        /// Client-side only, and that is not a detail. Rich HUD draws a UI;
        /// a dedicated server has no screen to draw on and Master is not
        /// even loaded there. Registering from a DS would connect a client
        /// that can never be shown anything.
        ///
        /// Safe when Master is absent - the send goes nowhere and the
        /// handler is never called. Safe to call twice.
        /// </summary>
        public static bool RichHudAttach()
        {
            if (_richHudListening) return _richHudRegistered;

            try
            {
                if (MyAPIGateway.Utilities == null || MyAPIGateway.Session == null) return false;
                if (MyAPIGateway.Utilities.IsDedicated) return false;

                // Listen for Master's readiness ping FIRST, then announce.
                //
                // The order matters and the failure is asymmetric. If Master
                // loaded before us, our send registers us at once and the
                // listener is spare. If Master loads after us, the send
                // lands on nobody and the listener is the only thing that
                // will ever connect us. Announcing first and listening
                // second loses that second case - intermittently, depending
                // on mod load order, which is the worst kind of bug to be
                // handed in a report.
                MyAPIUtilities.Static.RegisterMessageHandler(RichHudQueueId, _richHudQueueHandler);
                _richHudListening = true;

                RichHudSendRegistration();
            }
            catch (Exception e)
            {
                _richHudError = "attach failed: " + e.Message;
                Log(LogLevel.Warn, "Rich HUD attach failed: " + e.Message +
                                   ". The mod carries on without it.");
            }
            return _richHudRegistered;
        }

        private static void RichHudSendRegistration()
        {
            try
            {
                var data = new MyTuple<string, Action<int, object>, Action, int>(
                    "Hopeless Encounters",
                    RichHudReceive,
                    RichHudReload,
                    RichHudApiVersion);

                MyAPIUtilities.Static.SendModMessage(RichHudModId, data);
            }
            catch (Exception e)
            {
                _richHudError = "registration send failed: " + e.Message;
            }
        }

        /// <summary>Master saying it is ready. It sends its own mod id.</summary>
        private static void RichHudOnQueue(object message)
        {
            try
            {
                if (_richHudRegistered) return;
                if (!(message is long) || (long)message != RichHudModId) return;
                RichHudSendRegistration();
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "Rich HUD queue message failed: " + e.Message);
            }
        }

        /// <summary>Master's answer to a registration attempt.</summary>
        private static void RichHudReceive(int msgType, object data)
        {
            try
            {
                // 2 = RegistrationSuccessful, 3 = RegistrationFailed.
                if (msgType == 2)
                {
                    if (!(data is MyTuple<Action, Func<int, object>, int>))
                    {
                        _richHudError = "Master answered in a shape this build does not know";
                        Log(LogLevel.Warn,
                            "Rich HUD registered but returned an unexpected payload. Its API " +
                            "has probably moved. Ignoring it; nothing else is affected.");
                        return;
                    }

                    var server = (MyTuple<Action, Func<int, object>, int>)data;
                    _richHudUnregister = server.Item1;
                    _richHudGetApiData = server.Item2;
                    _richHudServerVersion = server.Item3;
                    _richHudRegistered = true;
                    _richHudError = "";

                    Log(LogLevel.Info,
                        "Rich HUD Master found and connected (API v" + _richHudServerVersion +
                        "). Optional enhancement - everything works without it.");
                }
                else if (msgType == 3)
                {
                    _richHudError = data as string ?? "refused";
                    _richHudRegistered = false;

                    Log(LogLevel.Info,
                        "Rich HUD Master declined the connection: " + _richHudError +
                        ". Not an error - the mod runs unchanged without it.");
                }
            }
            catch (Exception e)
            {
                _richHudError = "receive failed: " + e.Message;
                Log(LogLevel.Warn, "Rich HUD receive failed: " + e.Message);
            }
        }

        /// <summary>
        /// Master reloading. It drops every client and expects them back on
        /// the next queue ping, so this forgets the accessors WITHOUT
        /// unregistering: calling back into a module that is tearing itself
        /// down is how a reload becomes a crash.
        /// </summary>
        private static void RichHudReload()
        {
            _richHudRegistered = false;
            _richHudUnregister = null;
            _richHudGetApiData = null;
            _richHudServerVersion = 0;
        }

        /// <summary>Let go. Unregisters if connected, stops listening either way.</summary>
        public static void RichHudDetach()
        {
            try
            {
                if (_richHudUnregister != null)
                {
                    var go = _richHudUnregister;
                    _richHudUnregister = null;
                    go();
                }
            }
            catch { /* Master may already be gone, which is fine */ }

            try
            {
                if (_richHudListening)
                    MyAPIUtilities.Static.UnregisterMessageHandler(
                        RichHudQueueId, _richHudQueueHandler);
            }
            catch { }

            _richHudListening = false;
            _richHudRegistered = false;
            _richHudGetApiData = null;
            _richHudServerVersion = 0;
            _richHudError = "";
            RichHudForgetPages();
        }

        /// <summary>
        /// Fetch one of Master's API modules. 1 = BindManager, 2 = HudMain,
        /// 3 = FontManager, 4 = SettingsMenu, 5 = BillBoardUtils.
        ///
        /// Returns null when not connected, and every caller must treat
        /// that as the ordinary case rather than a failure - most worlds do
        /// not have Rich HUD installed.
        /// </summary>
        public static object RichHudModule(int moduleType)
        {
            if (!_richHudRegistered || _richHudGetApiData == null) return null;
            try { return _richHudGetApiData(moduleType); }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "Rich HUD module " + moduleType + " failed: " + e.Message);
                return null;
            }
        }

        /// <summary>The version window this build negotiates within.</summary>
        public static bool RichHudVersionSupported(int version)
        {
            return version >= RichHudMinApiVersion && version <= RichHudApiVersion;
        }

        // ==============================================================
        //  THE TERMINAL PAGES
        //
        //  Rich HUD ships a Client module you are meant to copy into your
        //  mod. We do not, for the same reason only one file in this mod
        //  touches a Keen API: a copied framework is a second body of code
        //  that breaks on somebody else's release schedule, in files that
        //  are supposed to be harness-testable. So the terminal is driven
        //  through the raw accessors instead, and every one of the shapes
        //  below was read out of Rich HUD's own source rather than guessed:
        //
        //    SettingsMenuMembers = MyTuple<
        //        Func<object,int,object>,        // Item1 terminal accessors
        //        ControlContainerMembers,        // Item2 THIS client's root
        //        Func<int, ControlMembers>,      // Item3 new control
        //        Func<int, ControlContainerMembers>, // Item4 new container
        //        Func<int, ControlMembers>>      // Item5 new page
        //
        //    ControlMembers          = MyTuple<Func<object,int,object>, object>
        //    ControlContainerMembers = MyTuple<Func<object,int,object>,
        //                                      MyTuple<object, Func<int>>, object>
        //    RichStringMembers       = MyTuple<StringBuilder,
        //                                MyTuple<byte, float, Vector2I, Color>>
        //
        //  The one non-obvious part: a page's ID (ControlMembers.Item2) is
        //  Master's own TerminalPageBase instance - GetApiData() returns
        //  "Item2 = this". AddPage does "data as TerminalPageBase", so
        //  handing the ID straight back is exactly what it wants. That is
        //  what makes driving this without the client module possible at
        //  all, and it is the single fact this whole feature rests on.
        // ==============================================================

        // Enum values, from Rich HUD's Shared/UI/SettingsMenu. Named
        // constants because a bare 12 in a call to an untyped accessor is
        // unreadable and unverifiable.
        private const int TerminalToggleMenu = 0;
        private const int TerminalGetMenuOpen = 5;

        private const int PageAccessorName = 1;
        private const int PageAccessorEnabled = 2;

        private const int TextPageHeader = 10;
        private const int TextPageSubheader = 11;
        private const int TextPageText = 12;

        private const int CategoryAddPage = 5;

        private const int ModPageText = 3;

        /// <summary>Module 4 of Master's API is the settings menu.</summary>
        private const int RichHudSettingsModule = 4;

        private static object _richHudTerminalAccessor;
        private static object _richHudRoot;
        private static readonly Dictionary<string, Func<object, int, object>> _richHudPages =
            new Dictionary<string, Func<object, int, object>>(StringComparer.Ordinal);
        private static bool _richHudPagesBuilt;

        /// <summary>True once pages have been created and handed to Master.</summary>
        public static bool RichHudPagesReady { get { return _richHudPagesBuilt; } }

        /// <summary>How many pages this client has put in the terminal.</summary>
        public static int RichHudPageCount { get { return _richHudPages.Count; } }

        /// <summary>
        /// Create one text page per key and attach them to our root.
        ///
        /// Idempotent by key: calling it again with the same keys does
        /// nothing, so a config reload does not stack duplicate pages in
        /// somebody's menu.
        ///
        /// Returns the number of pages that now exist. Zero is the ordinary
        /// answer in a world without Rich HUD and must not be logged as a
        /// failure.
        /// </summary>
        public static int RichHudBuildPages(IList<string> keys, IList<string> titles,
                                            IList<string> subheaders)
        {
            if (!_richHudRegistered || keys == null || titles == null) return 0;
            if (keys.Count != titles.Count) return 0;

            try
            {
                var menu = RichHudModule(RichHudSettingsModule);
                if (menu == null) return 0;

                var members = (MyTuple<Func<object, int, object>,
                                       MyTuple<Func<object, int, object>,
                                               MyTuple<object, Func<int>>, object>,
                                       Func<int, MyTuple<Func<object, int, object>, object>>,
                                       Func<int, MyTuple<Func<object, int, object>,
                                                         MyTuple<object, Func<int>>, object>>,
                                       Func<int, MyTuple<Func<object, int, object>, object>>>)menu;

                _richHudTerminalAccessor = members.Item1;
                var root = members.Item2;
                _richHudRoot = root;
                var newPage = members.Item5;

                for (int i = 0; i < keys.Count; i++)
                {
                    string key = keys[i];
                    if (key == null || key.Length == 0) continue;
                    if (_richHudPages.ContainsKey(key)) continue;

                    var page = newPage(ModPageText);
                    var accessor = page.Item1;
                    if (accessor == null) continue;

                    accessor(titles[i] ?? key, PageAccessorName);
                    accessor(true, PageAccessorEnabled);

                    if (subheaders != null && i < subheaders.Count && subheaders[i] != null)
                        accessor(RichHudString(subheaders[i]), TextPageSubheader);
                    accessor(RichHudString(titles[i] ?? key), TextPageHeader);

                    // The ID is Master's own page object; AddPage casts it
                    // straight back to TerminalPageBase.
                    root.Item1(page.Item2, CategoryAddPage);

                    _richHudPages[key] = accessor;
                }

                _richHudPagesBuilt = _richHudPages.Count > 0;
                Log(LogLevel.Info, "Rich HUD: " + _richHudPages.Count + " terminal page(s) built");
                return _richHudPages.Count;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "Rich HUD page build failed: " + e.Message);
                _richHudPagesBuilt = false;
                return 0;
            }
        }

        /// <summary>
        /// Replace the body of one page. Returns false when there is no such
        /// page, which is the ordinary answer without Rich HUD.
        /// </summary>
        public static bool RichHudSetPageText(string key, string body)
        {
            if (!_richHudRegistered || key == null) return false;

            Func<object, int, object> accessor;
            if (!_richHudPages.TryGetValue(key, out accessor) || accessor == null) return false;

            try
            {
                accessor(RichHudString(body ?? ""), TextPageText);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "Rich HUD page '" + key + "' update failed: " + e.Message);
                return false;
            }
        }

        /// <summary>Is the terminal window on screen? Drives whether pages
        /// are worth refreshing at all.</summary>
        public static bool RichHudMenuOpen
        {
            get
            {
                if (!_richHudRegistered || _richHudTerminalAccessor == null) return false;
                try
                {
                    var f = _richHudTerminalAccessor as Func<object, int, object>;
                    if (f == null) return false;
                    var open = f(null, TerminalGetMenuOpen);
                    return open is bool && (bool)open;
                }
                catch { return false; }
            }
        }

        /// <summary>Open or close the terminal. Used by /hope hud so the
        /// menu is reachable without remembering Rich HUD's own bind.</summary>
        public static bool RichHudToggleMenu()
        {
            if (!_richHudRegistered || _richHudTerminalAccessor == null) return false;
            try
            {
                var f = _richHudTerminalAccessor as Func<object, int, object>;
                if (f == null) return false;
                f(null, TerminalToggleMenu);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "Rich HUD toggle failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Wrap a plain string as the one-element RichText list Master
        /// expects. White, left aligned, default font - the format Master's
        /// own text pages use.
        /// </summary>
        private static List<MyTuple<StringBuilder, MyTuple<byte, float, Vector2I, Color>>>
            RichHudString(string text)
        {
            var format = new MyTuple<byte, float, Vector2I, Color>(
                0, 1.0f, new Vector2I(0, 0), Color.White);

            return new List<MyTuple<StringBuilder, MyTuple<byte, float, Vector2I, Color>>>
            {
                new MyTuple<StringBuilder, MyTuple<byte, float, Vector2I, Color>>(
                    new StringBuilder(text ?? ""), format)
            };
        }

        /// <summary>Forget the pages. Master owns the objects; this only
        /// drops our handles so a re-attach rebuilds cleanly.</summary>
        private static void RichHudForgetPages()
        {
            _richHudPages.Clear();
            _richHudPagesBuilt = false;
            _richHudTerminalAccessor = null;
            _richHudRoot = null;
        }

        private static RunContext DetectContext()
        {
            if (!MyAPIGateway.Session.IsServer)
                return RunContext.Client;

            if (MyAPIGateway.Utilities.IsDedicated)
                return RunContext.DedicatedServer;

            // Listen server and singleplayer are indistinguishable at load
            // time - the difference is only whether anyone joins. Treat them
            // identically; nothing in core should branch on it.
            return MyAPIGateway.Multiplayer.MultiplayerActive
                ? RunContext.ListenServerHost
                : RunContext.Singleplayer;
        }

        /// <summary>
        /// Whether anybody else could be watching. Used to decide whether
        /// a shot needs putting on the wire - in single player the machine
        /// that fired it has already drawn it.
        /// </summary>
        public static bool MultiplayerActive
        {
            get
            {
                try
                {
                    return MyAPIGateway.Multiplayer != null &&
                           MyAPIGateway.Multiplayer.MultiplayerActive;
                }
                catch { return false; }
            }
        }

        // --------------------------------------------------------------
        //  Context gates - the two checks that must never be conflated
        // --------------------------------------------------------------

        /// <summary>True in SP, on a listen host, and on a DS. False on clients.</summary>
        public static bool IsServer
        {
            get
            {
                try { return MyAPIGateway.Session != null && MyAPIGateway.Session.IsServer; }
                catch { return false; }
            }
        }

        /// <summary>True only where no local human exists. Gate ALL HUD/player access on this.</summary>
        public static bool IsDedicated
        {
            get
            {
                try { return MyAPIGateway.Utilities != null && MyAPIGateway.Utilities.IsDedicated; }
                catch { return false; }
            }
        }

        public static RunContext Context { get { return _context; } }

        /// <summary>Identity of the local player, or 0 on a dedicated server.</summary>
        public static long LocalIdentityId
        {
            get
            {
                try
                {
                    if (IsDedicated) return 0L;
                    var p = MyAPIGateway.Session.Player;
                    return p == null ? 0L : p.IdentityId;
                }
                catch { return 0L; }
            }
        }

        /// <summary>Seconds of in-game time since session start. Server clock.</summary>
        public static double ElapsedSeconds
        {
            get
            {
                try { return MyAPIGateway.Session.ElapsedPlayTime.TotalSeconds; }
                catch { return 0.0; }
            }
        }

        // --------------------------------------------------------------
        //  Logging
        // --------------------------------------------------------------

        public static void Log(LogLevel level, string message)
        {
            try
            {
                MyLog.Default.WriteLineAndConsole(LogPrefix + level + ": " + message);
            }
            catch { /* logging must never be the thing that kills us */ }
        }

        // --------------------------------------------------------------
        //  Notification - routes local or remote without core caring
        // --------------------------------------------------------------

        public static void NotifyPlayer(long identityId, string text, int durationMs = 4000)
        {
            try
            {
                // THE LAST GATE, and the one that would have stopped the
                // whole thing. A notice addressed to an NPC used to
                // resolve that NPC's borrowed Steam id and arrive in a
                // human's chat, past every mute, because the mute is
                // keyed on the identity the message names. Nothing that
                // is not a person gets mail.
                if (!IsHumanIdentity(identityId)) return;

                // Local human, and it is us: show directly. Covers SP and the
                // host of a listen server. Short-circuits the network entirely.
                if (!IsDedicated && identityId == LocalIdentityId && identityId != 0)
                {
                    MyAPIGateway.Utilities.ShowNotification(text, durationMs, "White");
                    return;
                }

                if (RemoteNotifier == null) return;

                ulong steamId;
                if (TryGetSteamId(identityId, out steamId))
                    RemoteNotifier(steamId, text);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "NotifyPlayer failed: " + e.Message);
            }
        }

        // --------------------------------------------------------------
        //  The manual screen
        // --------------------------------------------------------------

        /// <summary>
        /// Put a page of text on a full screen the local player can read and
        /// scroll. Returns false when it refused, which is a real answer and
        /// not an error - a dedicated server has nobody looking at a monitor,
        /// and a blank screen is worse than no screen.
        ///
        /// ShowMissionScreen is the only reading surface in the base game
        /// that a mod can open with no dependency on anything: it scrolls,
        /// it takes as much text as we will ever give it, and it exists in
        /// singleplayer, on a listen server and on a client identically.
        /// Rich HUD would be prettier and would make the manual require
        /// another mod, which is the one thing the manual must not do.
        ///
        /// CALLED CLIENT-SIDE ONLY. The relay intercepts the command before
        /// it is dispatched or transmitted, because this draws for whoever
        /// is running this process.
        /// </summary>
        public static bool ShowManual(string title, string heading, string body,
                                      string closeCaption)
        {
            return ShowManual(title, heading, body, closeCaption, null);
        }

        /// <summary>
        /// As above, with somewhere to go when the button is pressed.
        ///
        /// THE MISSION SCREEN HAS ONE BUTTON, so a back button has to BE
        /// that button. Read out of MyGuiScreenText: m_screenResult starts
        /// at OK, Canceling() sets it to CANCEL, and CloseScreen passes
        /// whichever it ended up as to the callback on every close. So the
        /// button means OK and the X means CANCEL, and "go back" is simply
        /// "the reader pressed the button rather than dismissing the page".
        ///
        /// The move is DEFERRED a tick rather than done in the callback.
        /// The callback runs from inside CloseScreen, before the screen is
        /// actually gone; opening the next one there would be pushing a
        /// screen onto the stack while an old one is being taken off it.
        /// InvokeOnGameThread puts it after, which is the difference between
        /// working and working most of the time.
        /// </summary>
        public static bool ShowManual(string title, string heading, string body,
                                      string closeCaption, Action onBack)
        {
            try
            {
                if (IsDedicated) return false;
                if (string.IsNullOrEmpty(body)) return false;
                if (MyAPIGateway.Utilities == null) return false;

                Action<VRage.Game.ModAPI.ResultEnum> callback = null;

                if (onBack != null)
                {
                    callback = delegate(VRage.Game.ModAPI.ResultEnum result)
                    {
                        // The X and Escape close the manual for good. Only
                        // the button goes back - otherwise a reader trying
                        // to get out of the manual would be handed another
                        // page of it, which is a trap rather than a feature.
                        if (result != VRage.Game.ModAPI.ResultEnum.OK) return;

                        try
                        {
                            MyAPIGateway.Utilities.InvokeOnGameThread(onBack);
                        }
                        catch (Exception ex)
                        {
                            Log(LogLevel.Warn, "The manual's back button threw: " + ex.Message);
                        }
                    };
                }

                MyAPIGateway.Utilities.ShowMissionScreen(
                    string.IsNullOrEmpty(title) ? "Manual" : title,
                    "",
                    string.IsNullOrEmpty(heading) ? "" : heading,
                    body,
                    callback,
                    string.IsNullOrEmpty(closeCaption) ? "Close" : closeCaption);

                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ShowManual failed: " + e.Message);
                return false;
            }
        }

        /// <summary>Chat line to the local player only. No-op on a DS.</summary>
        public static void ShowLocalChat(string sender, string message)
        {
            try
            {
                if (IsDedicated) return;
                MyAPIGateway.Utilities.ShowMessage(sender, message);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ShowLocalChat failed: " + e.Message);
            }
        }

        // --------------------------------------------------------------
        //  Players
        // --------------------------------------------------------------

        private static readonly List<IMyPlayer> _playerBuffer = new List<IMyPlayer>();

        public static List<PlayerInfo> GetPlayers(bool includeBots = false)
        {
            var result = new List<PlayerInfo>();
            try
            {
                _playerBuffer.Clear();
                MyAPIGateway.Players.GetPlayers(_playerBuffer);

                foreach (var p in _playerBuffer)
                {
                    if (p == null) continue;

                    // ASK THE ENGINE. p.IsBot is Keen's own answer and
                    // this mod never read it - it computed its own from
                    // SteamUserId == 0, which is false for an animal bot
                    // carrying the host's id, which is how a release
                    // ended up greeting wolves.
                    long charId = 0L;
                    try { charId = p.Character == null ? 0L : p.Character.EntityId; }
                    catch { charId = 0L; }

                    bool isBot = !Humans.IsReal(p.IdentityId, p.SteamUserId,
                                                IdentityForSteamId(p.SteamUserId),
                                                p.IsBot, HasClient(p),
                                                IsModSpawnedCharacter(charId));
                    if (isBot && !includeBots) continue;

                    result.Add(new PlayerInfo
                    {
                        IdentityId = p.IdentityId,
                        SteamId = p.SteamUserId,
                        DisplayName = p.DisplayName ?? "unknown",
                        Position = p.GetPosition(),
                        FactionId = GetFactionIdSafe(p.IdentityId),
                        PromoteLevel = (int)p.PromoteLevel,
                        IsBot = isBot,
                        InNaturalGravity = IsInNaturalGravity(p.GetPosition())
                    });
                }
                _playerBuffer.Clear();
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "GetPlayers failed: " + e.Message);
            }
            return result;
        }

        /// <summary>Did somebody actually connect as this player?
        /// Null Client means the game made the character.</summary>
        private static bool HasClient(IMyPlayer p)
        {
            try { return p != null && p.Client != null; }
            catch { return true; }   // never let a quirk here silence a person
        }

        /// <summary>
        /// Who the game says owns this Steam id. Zero when nobody does.
        ///
        /// The other half of Humans.IsReal, and the only reason it can
        /// tell a person from an NPC wearing their id.
        /// </summary>
        public static long IdentityForSteamId(ulong steamId)
        {
            if (steamId == 0UL) return 0L;
            try { return MyAPIGateway.Players.TryGetIdentityId(steamId); }
            catch { return 0L; }
        }

        /// <summary>
        /// Is this identity a real person? See Humans.
        ///
        /// Reads IMyPlayer.IsBot off the live player rather than trusting
        /// anything cached, because this is the gate that decides whether
        /// a notification is sent at all.
        /// </summary>
        public static bool IsHumanIdentity(long identityId)
        {
            if (identityId == 0L) return false;
            try
            {
                _playerBuffer.Clear();
                MyAPIGateway.Players.GetPlayers(_playerBuffer);
                foreach (var p in _playerBuffer)
                {
                    if (p == null || p.IdentityId != identityId) continue;
                    long cid = 0L;
                    try { cid = p.Character == null ? 0L : p.Character.EntityId; }
                    catch { cid = 0L; }
                    return Humans.IsReal(p.IdentityId, p.SteamUserId,
                                         IdentityForSteamId(p.SteamUserId),
                                         p.IsBot, HasClient(p),
                                         IsModSpawnedCharacter(cid));
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "IsHumanIdentity failed: " + e.Message);
            }
            return false;
        }

        public static bool TryGetPlayerBySteamId(ulong steamId, out PlayerInfo info)
        {
            info = default(PlayerInfo);
            foreach (var p in GetPlayers(true))
            {
                if (p.SteamId == steamId) { info = p; return true; }
            }
            return false;
        }

        public static bool TryGetSteamId(long identityId, out ulong steamId)
        {
            steamId = 0UL;
            foreach (var p in GetPlayers(true))
            {
                if (p.IdentityId == identityId) { steamId = p.SteamId; return true; }
            }
            return false;
        }

        private static long GetFactionIdSafe(long identityId)
        {
            try
            {
                var f = MyAPIGateway.Session.Factions.TryGetPlayerFaction(identityId);
                return f == null ? 0L : f.FactionId;
            }
            catch { return 0L; }
        }

        /// <summary>
        /// Server-side authority check. Never trust a flag inside a packet -
        /// resolve the sender's SteamID from the transport layer and check here.
        /// </summary>
        /// <summary>
        /// Server-side authority check. Never trust a flag inside a packet -
        /// resolve the sender's SteamID from the transport layer and check here.
        ///
        /// Uses IMySession.GetUserPromoteLevel, which is the game's own authority
        /// source. Verified against VRage.Game metadata:
        ///     MyPromoteLevel GetUserPromoteLevel(ulong steamId)
        ///     bool          IsUserPromoted(ulong steamId)
        /// This beats scanning the player list, which fails when the sender
        /// cannot be resolved to an online IMyPlayer.
        /// </summary>
        /// <summary>
        /// The Steam id of the player at this keyboard, or 0 on a machine
        /// with nobody at it (a dedicated server).
        ///
        /// Client-side identity, and that is the point: the terminal runs
        /// on a client and has to say who is asking. It is NEVER used to
        /// decide authority - Commands.Execute checks the transport-supplied
        /// id against IsAdmin, and a client that lies here only lies to its
        /// own menu.
        /// </summary>
        public static ulong LocalSteamId
        {
            get
            {
                try
                {
                    if (MyAPIGateway.Multiplayer == null) return 0UL;
                    return MyAPIGateway.Multiplayer.MyId;
                }
                catch { return 0UL; }
            }
        }

        public static bool IsAdmin(ulong steamId)
        {
            try
            {
                if (steamId == 0UL)
                {
                    // Offline singleplayer: no Steam identity on the message, but
                    // the only person here owns the world.
                    return !IsDedicated && MyAPIGateway.Multiplayer != null
                           && !MyAPIGateway.Multiplayer.MultiplayerActive;
                }
                return (int)MyAPIGateway.Session.GetUserPromoteLevel(steamId) >= 3;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "IsAdmin failed: " + e.Message);
                return false;
            }
        }

        // --------------------------------------------------------------
        //  Planets
        // --------------------------------------------------------------

        private static List<PlanetInfo> _planets;

        /// <summary>
        /// Every planet in the world, found once and remembered.
        ///
        /// Caching this is only safe because of an assumption worth stating
        /// out loud: A WORLD IS NOT RESEEDED AFTER IT IS CREATED. Planets in
        /// Space Engineers are placed at generation and do not move, appear
        /// or vanish, so their positions are a fact about the save rather
        /// than a fact about right now.
        ///
        /// If somebody DOES add a planet to a live world - admin tools, a
        /// procedural generator - this list will be stale until the session
        /// restarts. /hope planets is how you check what the mod believes,
        /// and reloading the world is how you correct it.
        /// </summary>
        /// <summary>
        /// Session seconds of the last survey, and how long we keep
        /// re-checking before trusting the answer.
        ///
        /// The original assumption - survey once, worlds are not reseeded -
        /// holds for a base solar system and fails for a procedurally
        /// generated one, where planets can appear after this component has
        /// already started. Caching a survey taken a moment too early meant
        /// caching it FOREVER, and an empty one meant no planetary content
        /// for the life of the world.
        ///
        /// So: never trust an empty survey, and keep re-checking through an
        /// opening window before settling. After that the original
        /// assumption is a good one and the scan stops costing anything.
        /// </summary>
        private static double _planetSurveySeconds = double.NegativeInfinity;

        /// <summary>Seconds after load during which the planet set may still be growing.</summary>
        private const double PlanetSettleWindow = 600.0;

        /// <summary>Minimum seconds between re-surveys inside that window.</summary>
        private const double PlanetRescanSeconds = 60.0;

        /// <summary>Forget the survey, so the next call takes a fresh one.</summary>
        public static void ForgetPlanets()
        {
            _planets = null;
            _planetSurveySeconds = double.NegativeInfinity;
        }

        public static List<PlanetInfo> GetPlanets()
        {
            // Trust the cache only once it is non-empty AND the world has
            // had time to finish placing planets.
            if (_planets != null && _planets.Count > 0 &&
                ElapsedSeconds - _planetSurveySeconds > PlanetSettleWindow)
                return _planets;

            // Inside the window, re-scan at a sane interval rather than on
            // every caller - this walks the whole entity list.
            if (_planets != null && _planets.Count > 0 &&
                ElapsedSeconds - _planetSurveySeconds < PlanetRescanSeconds)
                return _planets;

            var found = new List<PlanetInfo>();
            try
            {
                var entities = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(entities);

                foreach (var ent in entities)
                {
                    // MyPlanet, not IMyPlanet: the ModAPI interface does not
                    // expose the radii, and the concrete type is whitelisted.
                    var planet = ent as MyPlanet;
                    if (planet == null) continue;

                    found.Add(new PlanetInfo
                    {
                        EntityId = planet.EntityId,
                        Name = planet.StorageName ?? planet.DisplayName ?? "planet",
                        Center = planet.PositionComp.GetPosition(),
                        AverageRadius = planet.AverageRadius,
                        MaxRadius = planet.MaximumRadius,
                        HasAtmosphere = planet.HasAtmosphere
                    });
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "GetPlanets failed: " + e.Message);
                return found;      // NOT cached - a failed scan must be retried
            }

            int was = _planets != null ? _planets.Count : -1;

            _planets = found;
            _planetSurveySeconds = ElapsedSeconds;

            if (found.Count != was)
                Log(LogLevel.Info, string.Format(
                    "Planet survey: {0} planet(s){1}.", found.Count,
                    was < 0 ? ""
                            : " (was " + was + " - a generator is still placing them)"));

            return _planets;
        }

        /// <summary>
        /// A point on a planet's surface in a random direction, at the
        /// altitude asked for. This is how a planetary station gets sited
        /// somewhere real rather than wherever a player happened to stand.
        /// </summary>
        public static bool TrySurfacePoint(PlanetInfo planet, Vector3D direction,
                                           double altitude, out Vector3D position)
        {
            position = Vector3D.Zero;
            try
            {
                if (!planet.IsValid) return false;
                if (direction.LengthSquared() < 1e-6) return false;

                direction.Normalize();
                var guess = planet.Center + direction * (planet.MaxRadius + 1000.0);

                position = GetSurfacePoint(guess);
                if (position == Vector3D.Zero) return false;

                Vector3D up = position - planet.Center;
                if (up.LengthSquared() < 1e-6) return false;

                up.Normalize();
                position += up * altitude;
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TrySurfacePoint failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Planets that a player has actually built on.
        ///
        /// "Built on" means a grid owned by a real player, sitting inside a
        /// planet's gravity. That is the signal that somebody has moved in -
        /// as opposed to flown past, which is what a player position alone
        /// would tell us.
        ///
        /// One pass over the entity list, so the caller should throttle it.
        /// </summary>
        /// <summary>
        /// The best jump capability standing anywhere in the world on a
        /// player-owned grid, in metres. Zero when nobody has a working jump
        /// drive.
        ///
        /// MaxJumpDistanceMeters is the game's own number - it already folds
        /// in drive count and grid mass, so a heavy hauler with four drives
        /// and a light scout with one land where they should relative to each
        /// other without this mod guessing at the formula.
        ///
        /// Deliberately NOT filtered to the nearby: a jump ship parked at a
        /// base on the far side of the system is still capability the player
        /// has. Deliberately NOT filtered to powered, either - a drive that
        /// is charging still counts, and a drive that has just jumped is
        /// empty by definition.
        ///
        /// One pass over the entity list. The caller must throttle it.
        /// </summary>
        public static double GetBestJumpRange()
        {
            double best = 0.0;
            try
            {
                var entities = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(entities);

                foreach (var ent in entities)
                {
                    var grid = ent as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;
                    if (grid.BigOwners == null || grid.BigOwners.Count == 0) continue;

                    // NPC grids do not count. Several of this mod's own
                    // encounters carry jump drives, and a warship the mod
                    // spawned is not evidence of what the PLAYER can do.
                    bool playerOwned = false;
                    for (int i = 0; i < grid.BigOwners.Count; i++)
                    {
                        if (MyAPIGateway.Players.TryGetSteamId(grid.BigOwners[i]) == 0UL) continue;
                        playerOwned = true;
                        break;
                    }
                    if (!playerOwned) continue;

                    var concrete = grid as MyCubeGrid;
                    if (concrete == null) continue;

                    // Fat blocks only - a jump drive is never a slim block,
                    // and walking every armour cube on a big base would cost
                    // far more than this is worth.
                    var fats = concrete.GetFatBlocks();
                    for (int b = 0; b < fats.Count; b++)
                    {
                        var block = fats[b];
                        if (block == null || !block.IsFunctional) continue;

                        // The Ingame interface, explicitly: MaxJumpDistanceMeters
                        // lives there, not on the modAPI one, and both are in
                        // scope here under the same short name.
                        var drive = block as Sandbox.ModAPI.Ingame.IMyJumpDrive;
                        if (drive == null) continue;

                        double d = drive.MaxJumpDistanceMeters;
                        if (d > best) best = d;
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetBestJumpRange failed: " + e.Message);
                return 0.0;
            }
            return best;
        }

        public static List<long> GetOccupiedPlanets(int minBlocks)
        {
            var occupied = new List<long>();
            try
            {
                var planets = GetPlanets();
                if (planets.Count == 0) return occupied;

                var entities = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(entities);

                foreach (var ent in entities)
                {
                    var grid = ent as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;
                    if (grid.BigOwners == null || grid.BigOwners.Count == 0) continue;

                    // A handful of blocks is a dropped tool or a piece of
                    // debris somebody happens to own, not a presence.
                    if (minBlocks > 0)
                    {
                        var concrete = grid as MyCubeGrid;
                        if (concrete != null && concrete.BlocksCount < minBlocks) continue;
                    }

                    // NPC-owned grids do not count - the point is where the
                    // PLAYERS are, and this mod spawns plenty of NPC grids.
                    bool playerOwned = false;
                    for (int i = 0; i < grid.BigOwners.Count; i++)
                    {
                        if (MyAPIGateway.Players.TryGetSteamId(grid.BigOwners[i]) == 0UL) continue;
                        playerOwned = true;
                        break;
                    }
                    if (!playerOwned) continue;

                    Vector3D at = grid.GetPosition();
                    for (int p = 0; p < planets.Count; p++)
                    {
                        // Inside roughly one atmosphere's reach of the
                        // surface. Generous on purpose: a station in low
                        // orbit still means somebody lives here.
                        double d = Vector3D.Distance(planets[p].Center, at);
                        if (d > planets[p].MaxRadius * 1.25) continue;

                        if (!occupied.Contains(planets[p].EntityId))
                            occupied.Add(planets[p].EntityId);
                        break;
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetOccupiedPlanets failed: " + e.Message);
            }
            return occupied;
        }

        public static bool TryGetPlanetById(long entityId, out PlanetInfo info)
        {
            info = default(PlanetInfo);

            var planets = GetPlanets();
            for (int i = 0; i < planets.Count; i++)
            {
                if (planets[i].EntityId != entityId) continue;
                info = planets[i];
                return true;
            }
            return false;
        }

        public static bool TryGetClosestPlanet(Vector3D position, out PlanetInfo info)
        {
            info = default(PlanetInfo);
            try
            {
                var planet = MyGamePruningStructure.GetClosestPlanet(position);
                if (planet == null) return false;

                info = new PlanetInfo
                {
                    EntityId = planet.EntityId,
                    Name = planet.StorageName ?? planet.DisplayName ?? "planet",
                    Center = planet.PositionComp.GetPosition(),
                    AverageRadius = planet.AverageRadius,
                    MaxRadius = planet.MaximumRadius,
                    HasAtmosphere = planet.HasAtmosphere
                };
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TryGetClosestPlanet failed: " + e.Message);
                return false;
            }
        }

        /// <summary>Surface point directly under/over a world position, or the input on failure.</summary>
        public static Vector3D GetSurfacePoint(Vector3D near)
        {
            try
            {
                var planet = MyGamePruningStructure.GetClosestPlanet(near);
                if (planet == null) return near;
                return planet.GetClosestSurfacePointGlobal(ref near);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetSurfacePoint failed: " + e.Message);
                return near;
            }
        }

        /// <summary>Natural gravity vector at a point. Zero in space.</summary>
        public static Vector3D GetNaturalGravity(Vector3D position)
        {
            try
            {
                float interference;
                return MyAPIGateway.Physics.CalculateNaturalGravityAt(position, out interference);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetNaturalGravity failed: " + e.Message);
                return Vector3D.Zero;
            }
        }

        public static bool IsInNaturalGravity(Vector3D position)
        {
            return GetNaturalGravity(position).LengthSquared() > 0.0001;
        }

        // --------------------------------------------------------------
        //  Placement
        // --------------------------------------------------------------

        /// <summary>Nearest clear volume of the given radius, or null if none found.</summary>
        public static Vector3D? FindFreePlace(Vector3D near, float radiusMeters)
        {
            try
            {
                return MyAPIGateway.Entities.FindFreePlace(near, radiusMeters);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "FindFreePlace failed: " + e.Message);
                return null;
            }
        }

        // --------------------------------------------------------------
        //  Spawn group definitions - vanilla content format, free reuse
        //  of every spawn-group mod on the workshop.
        // --------------------------------------------------------------

        /// <summary>
        /// Bounding radius of a prefab in metres, 0 when unknown. Placement
        /// needs this: a 300m station and a 12m drone are not the same
        /// problem, and treating them alike is how you get a station
        /// intersecting an asteroid.
        ///
        /// Verified: MyDefinitionManager.GetPrefabDefinition(string) and
        /// MyPrefabDefinition.get_BoundingSphere().
        /// </summary>
        public static double GetPrefabRadius(string prefabSubtypeId)
        {
            if (string.IsNullOrEmpty(prefabSubtypeId)) return 0.0;
            try
            {
                var def = MyDefinitionManager.Static.GetPrefabDefinition(prefabSubtypeId);
                if (def == null) return 0.0;
                return def.BoundingSphere.Radius;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetPrefabRadius('" + prefabSubtypeId + "') failed: " + e.Message);
                return 0.0;
            }
        }

        /// <summary>
        /// True when nothing solid occupies the sphere. Grids, characters and
        /// asteroids block; planets deliberately do not, because a planet's
        /// bounding box covers every planetside candidate and would reject
        /// all of them.
        ///
        /// Fails OPEN: if the probe throws, the spawn proceeds. A missing
        /// safety check is better than a mod that stops spawning entirely.
        /// </summary>
        public static bool IsAreaClear(Vector3D center, double radius, out string blockedBy)
        {
            blockedBy = null;
            if (radius <= 0.0) return true;

            try
            {
                var sphere = new BoundingSphereD(center, radius);
                var hits = MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere);
                if (hits == null) return true;

                for (int i = 0; i < hits.Count; i++)
                {
                    var e = hits[i];
                    if (e == null || e.MarkedForClose) continue;

                    var grid = e as IMyCubeGrid;
                    if (grid != null)
                    {
                        blockedBy = "grid '" + grid.CustomName + "'";
                        return false;
                    }

                    if (e is IMyCharacter)
                    {
                        blockedBy = "character";
                        return false;
                    }

                    // Asteroids block. Planets do not - see summary above.
                    // MyPlanet, not IMyPlanet: the ModAPI interface is not
                    // visible here, and MyGamePruningStructure hands back
                    // MyPlanet anyway, so this file already depends on it.
                    if (e is IMyVoxelBase && !(e is MyPlanet))
                    {
                        blockedBy = "voxel";
                        return false;
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "IsAreaClear failed: " + ex.Message);
                return true;
            }
        }

        // ==============================================================
        //  VOLUMETRIC PLACEMENT TESTS THE ENGINE ALREADY PROVIDES
        // ==============================================================
        //
        //  WHY THESE EXIST, AND WHAT THE OLD NOTE GOT WRONG.
        //
        //  The note further down this file reads "IMyPhysics (rays only:
        //  CastRay, CastLongRay, CastRayParallel)". That is TRUE OF
        //  IMyPhysics and it is not the whole mod API. The volumetric
        //  primitives live on IMyEntities, not on IMyPhysics, and that is
        //  why a search of the physics interface missed them.
        //
        //  Read out of VRage.Game.dll, 2026-10-19, all on IMyEntities and
        //  all with whitelisted parameter types:
        //
        //    bool IsInsideVoxel(Vector3D pos, Vector3D hint,
        //                       out Vector3D lastOutsidePos)
        //    bool IsSpherePenetrating(ref BoundingSphereD bs)
        //    bool IsInsideWorld(Vector3D pos)
        //    bool IsWorldLimited()
        //    float WorldSafeHalfExtent()
        //    bool IsRaycastBlocked(Vector3D pos, Vector3D target)
        //
        //  IsAreaClear above stays. It walks GetTopMostEntitiesInSphere and
        //  names its blocker, which is worth more in a log than a bare bool.
        //  What it CANNOT see is rock, a safe zone, and the world edge.
        //  These three fill those gaps and nothing else. A new path goes
        //  beside the working one.

        /// <summary>
        /// Is this point inside terrain, and if it is, where is the nearest
        /// way out?
        ///
        /// `hint` is a position the engine walks towards to find open space -
        /// pass somewhere you believe is clear, such as straight up.
        ///
        /// FAILS OPEN - a thrown call reports "not inside". The alternative
        /// is refusing every spawn on one engine fault, which stops the
        /// world; and HE already fails open on the thrust fractions for the
        /// same reason. A fault is logged, so it cannot be silent.
        /// </summary>
        public static bool IsInsideVoxel(Vector3D pos, Vector3D hint, out Vector3D lastOutside)
        {
            lastOutside = pos;
            try
            {
                Vector3D outside;
                bool inside = MyAPIGateway.Entities.IsInsideVoxel(pos, hint, out outside);
                if (inside) lastOutside = outside;
                return inside;
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "IsInsideVoxel failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Does anything solid overlap this sphere?
        ///
        /// MEASURED: the mod API's IsSpherePenetrating calls the engine's own
        /// with `allowSafezones` hardcoded FALSE (ldc.i4.0 at
        /// MyEntitiesHelper_ModAPI). So a safe zone COUNTS as an obstruction,
        /// which is what we want - a spawn inside somebody's safe zone is a
        /// complaint, and IsAreaClear cannot see one.
        ///
        /// FAILS OPEN, as above.
        /// </summary>
        public static bool IsSphereBlocked(Vector3D centre, double radius)
        {
            if (radius <= 0.0) return false;
            try
            {
                var sphere = new BoundingSphereD(centre, radius);
                return MyAPIGateway.Entities.IsSpherePenetrating(ref sphere);
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "IsSphereBlocked failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>Does this world have a boundary at all?</summary>
        public static bool WorldIsLimited()
        {
            try { return MyAPIGateway.Entities.IsWorldLimited(); }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "WorldIsLimited failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Half the width of the safe area, in metres. 0 when the world is
        /// not limited. "Safe" is the engine's own word: it is inside the
        /// hard edge.
        /// </summary>
        public static double WorldSafeHalfExtentMetres()
        {
            try { return MyAPIGateway.Entities.WorldSafeHalfExtent(); }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "WorldSafeHalfExtent failed: " + ex.Message);
                return 0.0;
            }
        }

        /// <summary>
        /// Is this point inside the world boundary?
        ///
        /// A world-limited server is ordinary on public hosts, and a spawn
        /// outside the boundary simply does not happen. Settled fact 8's
        /// lesson is how long a SILENT spawn failure takes to find, so this
        /// is a gate with a log line rather than a mystery.
        ///
        /// FAILS OPEN - an unlimited world and a thrown call both answer
        /// true, because refusing everything on a fault is worse.
        /// </summary>
        public static bool IsPointInsideWorld(Vector3D pos)
        {
            try
            {
                if (!MyAPIGateway.Entities.IsWorldLimited()) return true;
                return MyAPIGateway.Entities.IsInsideWorld(pos);
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "IsPointInsideWorld failed: " + ex.Message);
                return true;
            }
        }

        /// <summary>
        /// Is the straight line between these two points blocked?
        ///
        /// NpcGun keeps its own line-of-sight and KEEPS it. This is beside
        /// it, not instead of it: the engine's test and ours may disagree,
        /// and until a probe says which is right the working one stays.
        ///
        /// FAILS OPEN - a thrown call reports "not blocked".
        /// </summary>
        public static bool IsSightBlocked(Vector3D from, Vector3D to)
        {
            try { return MyAPIGateway.Entities.IsRaycastBlocked(from, to); }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "IsSightBlocked failed: " + ex.Message);
                return false;
            }
        }

        // =============================================================
        //  THE GAME'S OWN CONTRACT SYSTEM
        //
        //  MyAPIGateway.ContractSystem, type VRage.Game.ModAPI
        //  .IMyContractSystem - a namespace this file already imports, so
        //  none of this widens the mod's whitelist surface. Sandbox.ModAPI
        //  .Contracts, which MyContractCustom comes from, is allowed at
        //  ModApi too; both were checked with the decoder, not assumed.
        //
        //  MEASURED about the engine side, because two of these would have
        //  cost a release to find in game:
        //
        //    AddContract dispatches on the contract's INTERFACE. There are
        //    eleven isinst tests and IMyContractCustom is one of them, with
        //    its own generator overload - the custom route is not a dead
        //    branch.
        //
        //    That overload reads the issuing block's OwnerId and compares
        //    MyBankingSystem.GetBalance(owner) with contract.MoneyReward.
        //    A reward an NPC station cannot afford is REFUSED. HE always
        //    offers zero (see JobContracts.MoneyReward) so this passes
        //    whatever is in the bank.
        //
        //    The start block must resolve to a real contract block entity.
        //    FindContractBlockOnGrid finds one WITHOUT naming the block
        //    type, because MyContractBlock lives in
        //    Sandbox.Game.Entities.Blocks and that namespace is prohibited.
        //
        //  Every one of these fails SOFT and logs: a world with the economy
        //  switched off has no contract system, and refusing to post a job
        //  is not a reason to take the rest of the mod down.
        // =============================================================

        /// <summary>
        /// Is there a contract system to talk to? False on a world with the
        /// economy off, which is ordinary and not a fault.
        /// </summary>
        public static bool ContractSystemReady()
        {
            try { return MyAPIGateway.ContractSystem != null; }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "ContractSystemReady failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Find the contract block on a grid, by DEFINITION STRING rather
        /// than by type - see JobContracts.IsContractBlockType for why
        /// naming the type would have the in-game compiler reject the mod.
        /// Returns the block's entity id, or 0.
        /// </summary>
        public static long FindContractBlockOnGrid(long gridEntityId)
        {
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return 0L;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return 0L;

                var blocks = new List<IMySlimBlock>();
                grid.GetBlocks(blocks, null);

                for (int i = 0; i < blocks.Count; i++)
                {
                    var slim = blocks[i];
                    if (slim == null || slim.FatBlock == null) continue;

                    var def = slim.FatBlock.BlockDefinition;
                    if (!JobContracts.IsContractBlockType(def.TypeId.ToString())) continue;

                    return slim.FatBlock.EntityId;
                }
                return 0L;
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "FindContractBlockOnGrid failed: " + ex.Message);
                return 0L;
            }
        }

        /// <summary>
        /// Put one job on a contract block. Returns the contract id, or 0 if
        /// the game refused it - and says WHY in the log when it does,
        /// because a silently missing contract is the kind of thing that
        /// takes a release to notice.
        /// </summary>
        public static long PostJobContract(string contractTypeSubtype, long startBlockId,
                                           string name, string description,
                                           int durationSeconds, int reputationReward,
                                           int failReputationPrice)
        {
            if (startBlockId == 0L) return 0L;
            if (string.IsNullOrEmpty(contractTypeSubtype)) return 0L;

            try
            {
                var system = MyAPIGateway.ContractSystem;
                if (system == null) return 0L;

                var typeId = new MyDefinitionId(
                    typeof(MyObjectBuilder_ContractTypeDefinition), contractTypeSubtype);

                var contract = new MyContractCustom(
                    typeId, startBlockId,
                    JobContracts.MoneyReward, JobContracts.Collateral,
                    durationSeconds, name, description,
                    reputationReward, failReputationPrice, null);

                var result = system.AddContract(contract);
                if (!result.Success)
                {
                    Log(LogLevel.Warn, "The game refused a contract for '" + name +
                        "'. Usual cause: no ContractTypeDefinition named " +
                        contractTypeSubtype + ", or the station block is gone.");
                    return 0L;
                }
                return result.ContractId;
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "PostJobContract failed: " + ex.Message);
                return 0L;
            }
        }

        /// <summary>Take a contract back down. True if it was removed.</summary>
        public static bool WithdrawJobContract(long contractId)
        {
            if (contractId == 0L) return false;
            try
            {
                var system = MyAPIGateway.ContractSystem;
                return system != null && system.RemoveContract(contractId);
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "WithdrawJobContract failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>Mark a contract done. HE pays the Sparks itself.</summary>
        public static bool FinishJobContract(long contractId)
        {
            if (contractId == 0L) return false;
            try
            {
                var system = MyAPIGateway.ContractSystem;
                return system != null && system.TryFinishCustomContract(contractId);
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "FinishJobContract failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>Mark a contract failed.</summary>
        public static bool FailJobContract(long contractId)
        {
            if (contractId == 0L) return false;
            try
            {
                var system = MyAPIGateway.ContractSystem;
                return system != null && system.TryFailCustomContract(contractId);
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "FailJobContract failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// The contract's state as the game sees it, as a plain int so no
        /// caller outside this file has to name an engine enum. MEASURED
        /// values of MyCustomContractStateEnum: 0 Inactive, 1 Active,
        /// 2 Finished, 3 Failed, 4 ToBeDisposed, 5 Disposed, 6 Invalid.
        /// -1 means the question could not be asked.
        /// </summary>
        public static int JobContractState(long contractId)
        {
            if (contractId == 0L) return -1;
            try
            {
                var system = MyAPIGateway.ContractSystem;
                if (system == null) return -1;
                return (int)system.GetContractState(contractId);
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "JobContractState failed: " + ex.Message);
                return -1;
            }
        }

        /// <summary>
        /// Is this contract still live? Asked separately from the state
        /// because the engine answers it separately, and the two can
        /// disagree while a contract is being disposed.
        /// </summary>
        public static bool JobContractActive(long contractId)
        {
            if (contractId == 0L) return false;
            try
            {
                var system = MyAPIGateway.ContractSystem;
                return system != null && system.IsContractActive(contractId);
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "JobContractActive failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Listen for a player accepting, finishing or dropping a contract.
        /// The delegate types are the engine's, so the director never names
        /// them; it passes plain Actions.
        ///
        /// Call once. Hooking twice would take a job twice on one accept.
        /// </summary>
        public static bool HookContracts(Action<long, long> onAccepted,
                                         Action<long, long> onFinished,
                                         Action<long, long, bool> onFailed)
        {
            try
            {
                var system = MyAPIGateway.ContractSystem;
                if (system == null) return false;

                if (onAccepted != null)
                    system.CustomActivateContract += (contractId, identityId) =>
                    {
                        try { onAccepted(contractId, identityId); }
                        catch (Exception ex)
                        { Log(LogLevel.Warn, "a contract accept handler threw: " + ex.Message); }
                    };

                if (onFinished != null)
                    system.CustomFinishFor += (contractId, identityId, rewardeeCount) =>
                    {
                        try { onFinished(contractId, identityId); }
                        catch (Exception ex)
                        { Log(LogLevel.Warn, "a contract finish handler threw: " + ex.Message); }
                    };

                if (onFailed != null)
                    system.CustomFailFor += (contractId, identityId, isAbandon) =>
                    {
                        try { onFailed(contractId, identityId, isAbandon); }
                        catch (Exception ex)
                        { Log(LogLevel.Warn, "a contract fail handler threw: " + ex.Message); }
                    };

                return true;
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "HookContracts failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Signed metres above the surface directly below. Negative means
        /// inside the terrain. 0 when there is no planet nearby.
        /// </summary>
        public static double GetAltitude(Vector3D position)
        {
            try
            {
                PlanetInfo p;
                if (!TryGetClosestPlanet(position, out p)) return 0.0;

                var surface = GetSurfacePoint(position);
                double rSurface = Vector3D.Distance(surface, p.Center);
                double rPosition = Vector3D.Distance(position, p.Center);
                return rPosition - rSurface;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetAltitude failed: " + e.Message);
                return 0.0;
            }
        }

        /// <summary>
        /// Every prefab subtype loaded in this world, optionally filtered by
        /// substring. This is how an author finds the real names inside a
        /// content pack - an MES encounter mod, say - without unpacking its
        /// sbc files by hand.
        ///
        /// Prefabs are the reliable target for third-party content. A spawn
        /// group can be authored disabled so the vanilla spawner ignores it,
        /// but a prefab is a prefab: if the definition loaded, this mod can
        /// place it.
        /// </summary>
        public static List<string> GetPrefabNames(string filter)
        {
            var names = new List<string>();
            try
            {
                var defs = MyDefinitionManager.Static.GetPrefabDefinitions();
                foreach (var kv in defs)
                {
                    string name = kv.Key;
                    if (string.IsNullOrEmpty(name)) continue;
                    if (!string.IsNullOrEmpty(filter) &&
                        name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    names.Add(name);
                }
                names.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "GetPrefabNames failed: " + e.Message);
            }
            return names;
        }

        // --------------------------------------------------------------
        //  Store-bearing prefabs
        //
        //  A station rule is only a shop if the prefab it draws actually
        //  contains a store block. Most encounter prefabs do not - of the
        //  vanilla planetary set, none does. Asking the prefab BEFORE
        //  spawning turns "spawned a prefab with no store block" from a
        //  thing you discover by flying out there into a gate.
        //
        //  Read from the prefab's own object builders rather than from a
        //  spawned grid: no entity needs to exist, and the answer is the
        //  same every time, so it is cached.
        // --------------------------------------------------------------

        private static readonly Dictionary<string, bool> _prefabStore =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// True if this prefab definition contains a store block (which
        /// includes vending machines - MyObjectBuilder_VendingMachine
        /// derives from MyObjectBuilder_StoreBlock).
        ///
        /// Deliberately OPTIMISTIC on failure: an unknown prefab name, or a
        /// definition we cannot read, answers true. A gate that cannot see
        /// should not silently delete content - the spawn will report the
        /// real problem instead.
        /// </summary>
        public static bool PrefabHasStore(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return true;

            bool cached;
            if (_prefabStore.TryGetValue(prefabName, out cached)) return cached;

            bool found = true;
            try
            {
                var def = MyDefinitionManager.Static.GetPrefabDefinition(prefabName);
                if (def == null || def.CubeGrids == null)
                {
                    // Unknown prefab. Not our problem to diagnose here.
                    _prefabStore[prefabName] = true;
                    return true;
                }

                found = false;
                for (int g = 0; g < def.CubeGrids.Length && !found; g++)
                {
                    var grid = def.CubeGrids[g];
                    if (grid == null || grid.CubeBlocks == null) continue;

                    for (int b = 0; b < grid.CubeBlocks.Count; b++)
                    {
                        if (grid.CubeBlocks[b] is MyObjectBuilder_StoreBlock)
                        {
                            found = true;
                            break;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "PrefabHasStore('" + prefabName + "') failed: " + e.Message);
                found = true;
            }

            _prefabStore[prefabName] = found;
            return found;
        }

        /// <summary>
        /// Prefabs matching the filter that contain a store block. This is
        /// the answer to "what can I actually point a station rule at", and
        /// it is world-specific: mod prefabs count.
        ///
        /// NOT CHEAP. MyPrefabDefinition.CubeGrids is lazy - reading it
        /// pulls the prefab's .sbc off disk if it has not been touched yet.
        /// One prefab is nothing; several thousand is a visible hitch and a
        /// lot of memory. Hence the cap, and hence the caller is expected
        /// to pass a filter. `examined` reports how many were actually
        /// read so the caller can say when it stopped early.
        /// </summary>
        public static List<string> GetStorePrefabNames(string filter, int cap, out int examined, out int total)
        {
            var names = new List<string>();
            examined = 0;
            total = 0;
            try
            {
                var all = GetPrefabNames(filter);
                total = all.Count;
                if (cap <= 0) cap = int.MaxValue;

                for (int i = 0; i < all.Count && examined < cap; i++)
                {
                    examined++;
                    if (PrefabHasStore(all[i])) names.Add(all[i]);
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "GetStorePrefabNames failed: " + e.Message);
            }
            return names;
        }

        /// <summary>
        /// How far a prefab extends BELOW its own origin, in metres.
        ///
        /// This is the difference between a station standing on the ground
        /// and a station standing IN it. A prefab's origin is wherever its
        /// author happened to put the first block, which for a large station
        /// is often somewhere in the middle of the hull rather than at its
        /// feet. Placing the origin ten metres above the surface therefore
        /// buries everything below it - and what a player notices is not a
        /// number in a log, it is the bottom of a ladder they cannot reach.
        ///
        /// NOT def.BoundingBox, and that distinction cost four buried
        /// stations.
        ///
        /// A prefab .sbc stores each grid with a PositionAndOrientation left
        /// over from the world it was cut out of, and for every vanilla
        /// Economy station that orientation is a ninety degree roll -
        /// Up="-1,0,0" in all fourteen files. MyPrefabDefinition.InitLazy
        /// builds def.BoundingBox by TRANSFORMING each grid's box by that
        /// leftover matrix, so its Y axis is not the building's up. Asked
        /// for the foundation of Economy_Outpost_10 it answers 31.3 m, which
        /// is that station's WIDTH, and the placement rule then treated a
        /// 3.75 m footing as thirty metres of basement.
        ///
        /// Keen never uses that box to place anything. MyStationGenerator
        /// builds its own from MyCubeGridExtensions.CalculateBoundingBox
        /// WITHOUT the transform, and MyStationCellGenerator spawns with
        /// SpawningOptions.UseOnlyWorldMatrix, which divides every grid by
        /// the largest grid's matrix - so the frame a prefab is really
        /// placed in is the largest grid's own. That is the frame measured
        /// here, and SpawnPrefabAsync passes the same flag.
        ///
        /// The half cube matters too: a block's low corner is
        /// Min * cube - cube/2, not Min * cube, so a footing one large block
        /// deep is 3.75 m and not 2.5.
        /// </summary>
        public static double GetPrefabDrop(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return 0.0;

            double cached;
            if (_prefabDrop.TryGetValue(prefabName, out cached)) return cached;

            double drop = 0.0, height = 0.0;
            try
            {
                var def = MyDefinitionManager.Static.GetPrefabDefinition(prefabName);
                if (def != null && def.CubeGrids != null && def.CubeGrids.Length > 0)
                {
                    // The placement frame is the grid with the most blocks.
                    // Keen picks the same one, in CreateGridsFromPrefab.
                    int frame = 0, most = -1;
                    for (int i = 0; i < def.CubeGrids.Length; i++)
                    {
                        var g = def.CubeGrids[i];
                        int n = (g == null || g.CubeBlocks == null) ? 0 : g.CubeBlocks.Count;
                        if (n > most) { most = n; frame = i; }
                    }

                    MatrixD intoFrame = MatrixD.Invert(PrefabGridMatrix(def.CubeGrids[frame]));

                    double lowest = 0.0, highest = 0.0;
                    bool measured = false;

                    for (int g = 0; g < def.CubeGrids.Length; g++)
                    {
                        var cg = def.CubeGrids[g];
                        if (cg == null || cg.CubeBlocks == null || cg.CubeBlocks.Count == 0) continue;

                        double cube = cg.GridSizeEnum == MyCubeSize.Large ? 2.5 : 0.5;

                        int loX = int.MaxValue, loY = int.MaxValue, loZ = int.MaxValue;
                        int hiX = int.MinValue, hiY = int.MinValue, hiZ = int.MinValue;

                        for (int b = 0; b < cg.CubeBlocks.Count; b++)
                        {
                            var ob = cg.CubeBlocks[b];
                            if (ob == null) continue;
                            if (ob.Min.X < loX) loX = ob.Min.X;
                            if (ob.Min.Y < loY) loY = ob.Min.Y;
                            if (ob.Min.Z < loZ) loZ = ob.Min.Z;
                            if (ob.Min.X > hiX) hiX = ob.Min.X;
                            if (ob.Min.Y > hiY) hiY = ob.Min.Y;
                            if (ob.Min.Z > hiZ) hiZ = ob.Min.Z;
                        }
                        if (loX == int.MaxValue) continue;

                        // Cells to metres. The low corner is exact. The high
                        // corner is a lower bound, because a multi-cell block
                        // reaches past its own Min - and only a rotated
                        // SUBgrid can turn a high corner into the lowest
                        // point, so under-reading there errs towards saying
                        // "no foundation", which lifts rather than buries.
                        var min = new Vector3D(loX, loY, loZ) * cube - new Vector3D(cube * 0.5);
                        var max = new Vector3D(hiX, hiY, hiZ) * cube + new Vector3D(cube * 0.5);

                        MatrixD m = PrefabGridMatrix(cg) * intoFrame;

                        for (int c = 0; c < 8; c++)
                        {
                            var corner = new Vector3D(
                                (c & 1) == 0 ? min.X : max.X,
                                (c & 2) == 0 ? min.Y : max.Y,
                                (c & 4) == 0 ? min.Z : max.Z);

                            double y = Vector3D.Transform(corner, m).Y;
                            if (y < lowest) lowest = y;
                            if (y > highest) highest = y;
                            measured = true;
                        }
                    }

                    if (measured)
                    {
                        if (lowest < 0.0) drop = -lowest;
                        height = highest - lowest;
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetPrefabDrop('" + prefabName + "') failed: " + e.Message);
                drop = 0.0;
            }

            if (drop < 0.0) drop = 0.0;
            if (drop > 500.0) drop = 500.0;    // a 500m station is somebody else's problem
            if (height < 0.0) height = 0.0;

            _prefabHeight[prefabName] = height;
            _prefabDrop[prefabName] = drop;
            return drop;
        }

        private static readonly Dictionary<string, double> _prefabDrop =
            new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, double> _prefabHeight =
            new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Top to bottom of a prefab in its placement frame, in metres.
        /// Filled by GetPrefabDrop, which walks the blocks anyway.
        /// </summary>
        public static double GetPrefabHeight(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return 0.0;

            double cached;
            if (_prefabHeight.TryGetValue(prefabName, out cached)) return cached;

            GetPrefabDrop(prefabName);              // fills both

            return _prefabHeight.TryGetValue(prefabName, out cached) ? cached : 0.0;
        }

        /// <summary>
        /// Was this hull built to stand partly underground?
        ///
        /// Depth alone cannot answer it. Measured properly, RespawnRover
        /// reaches 1.75 m below its origin and Eco_Ship_Pirate_RookGunship
        /// 1.25 m - not because they have footings, but because a ship's
        /// origin sits inside the ship. Read as a foundation, that buries a
        /// rover to its roof.
        ///
        /// What separates them is the SHARE of the hull under the origin.
        /// Measured across every prefab the game ships:
        ///
        ///   Economy_Outpost_10 to _14     3.75 m of 37 to 55 m    7 - 10%
        ///   P12_MilitaryWatchtower        6.25 m of 52.5 m          11.9%
        ///   P8_ShippingPlatform           6.25 m of 32.5 m          19.2%
        ///   ---------------------------- a fifth ------------------------
        ///   Eco_Ship_WaylineSutler        3.75 m of 17.5 m          21.4%
        ///   P16_FrozenRover               3.75 m of 12.5 m          30.0%
        ///   RespawnRover                  1.75 m of 3 m             58.3%
        ///   C42_Pirate_SalvageCarrier    13.75 m of 22.5 m          61.1%
        ///
        /// At or under a fifth, every prefab in the game is a planetary
        /// building - ten of them, no exceptions. Above it the set is mixed,
        /// so the cut is drawn at a fifth and doubtful hulls are treated as
        /// hulls: a building standing a few metres proud looks wrong, a rover
        /// buried to its roof cannot be driven, and only one of those two is
        /// something a player can recover from.
        /// </summary>
        public static bool HasAuthoredFoundation(string prefabName)
        {
            double drop = GetPrefabDrop(prefabName);
            if (drop <= FoundationThreshold) return false;

            double height = GetPrefabHeight(prefabName);
            if (height <= 0.0) return false;

            return drop / height <= FoundationShare;
        }

        /// <summary>The share of a hull that may sit below its origin before
        /// the hull stops being a building. See HasAuthoredFoundation.</summary>
        private const double FoundationShare = 0.20;

        /// <summary>
        /// The spawn options every placement uses, named so the self test can
        /// see the same value the spawner does rather than a copy of it.
        /// </summary>
        public static readonly SpawningOptions PlacementOptions =
            SpawningOptions.RotateFirstCockpitTowardsDirection |
            SpawningOptions.UseOnlyWorldMatrix;

        /// <summary>
        /// A prefab grid's baked matrix - where its author's world put it,
        /// carried along in the .sbc. Identity when the file omits it.
        /// </summary>
        private static MatrixD PrefabGridMatrix(VRage.Game.MyObjectBuilder_CubeGrid cg)
        {
            if (cg == null || !cg.PositionAndOrientation.HasValue) return MatrixD.Identity;

            var po = cg.PositionAndOrientation.Value;
            Vector3D forward = (Vector3)po.Forward;
            Vector3D up = (Vector3)po.Up;

            // A malformed pair would make CreateWorld produce NaNs, which
            // would then be inverted and silently poison every measurement
            // taken from it.
            if (forward.LengthSquared() < 0.0001 || up.LengthSquared() < 0.0001)
                return MatrixD.Identity;

            return MatrixD.CreateWorld((Vector3D)po.Position, forward, up);
        }

        /// <summary>
        /// Smallest clearance under any corner of an oriented box.
        ///
        /// A grid rests where its LOWEST point meets the ground, so the
        /// minimum across the footprint is the number that matters. An
        /// average would bury one end of anything on a slope.
        /// </summary>
        /// <summary>
        /// How far above the surface a grid's ORIGIN should be placed, given
        /// the gap the rule asked for.
        ///
        /// This is the whole ground-placement rule, in one function, because
        /// it used to live in two and they agreed with each other about the
        /// wrong answer. TryFindPlacement lifted the origin by
        /// clearance + drop when it spawned the hull, and SettleOnGround then
        /// measured the result and corrected it to the same thing - so a
        /// building floated, was measured, was found to be exactly where it
        /// was supposed to be, and stayed there.
        ///
        /// The rule, which is Keen's:
        ///
        ///   A hull WITH an authored foundation goes origin-on-the-surface.
        ///   Its footings are meant to be underground - that is what the
        ///   author built them for, and MyPlanetSurfacePlacement buries them
        ///   by setting the placement translation to the surface point and
        ///   nothing else.
        ///
        ///   A hull WITHOUT one is lifted so its lowest block clears, because
        ///   its lowest block is its base and there is nothing to bury.
        /// </summary>
        public static double GroundPlacementLift(string prefabName, double clearance)
        {
            return HasAuthoredFoundation(prefabName)
                 ? clearance
                 : clearance + GetPrefabDrop(prefabName);
        }

        /// <summary>
        /// How rough the ground is under a footprint, as the worst slope
        /// from the centre to any sampled point - 0 is a billiard table,
        /// 1 is a cliff.
        ///
        /// This is Keen's own site test, reimplemented. MyPlanetSurfacePlacement
        /// .CheckEdgeSlopes samples the surface around a candidate point,
        /// fits a plane, then walks the footprint and REJECTS the site if any
        /// corner's surface deviates by more than 0.245 - about 14 degrees.
        ///
        /// The point being that Keen never corrects a bad site. It refuses
        /// it and tries somewhere else, which is why vanilla installations
        /// sit flush: the only ground they are ever built on is ground flat
        /// enough for origin-at-surface to look right. Placing a fifty-metre
        /// building across a gully and then arguing about which corner to
        /// measure is a question with no good answer, and the fix is not to
        /// ask it.
        /// </summary>
        /// <summary>
        /// A point in this world where the game reports no natural gravity.
        ///
        /// Only the self-test wants this, and it wants it because "deep
        /// space" is not a coordinate. The world origin is empty in a
        /// vanilla world and is not guaranteed to be in a modded one, so
        /// the probe that needs a gravity-free point goes and finds one.
        ///
        /// Returns false when every sample sits in somebody's gravity well,
        /// which is a legitimate answer for a world built that way and must
        /// not be reported as a fault.
        /// </summary>
        private static bool TryFindGravityFreePoint(out Vector3D found)
        {
            found = Vector3D.Zero;

            // The origin first, because in most worlds it is the answer and
            // costs one call. Then outward along the three axes, both ways,
            // at distances that leave any plausible body behind. A planet's
            // gravity limit is a small multiple of its radius; the largest
            // radius Space Engineers will generate is a long way under a
            // thousand kilometres.
            var steps = new double[] { 0.0, 5.0e6, 5.0e7, 5.0e8, 5.0e9 };
            var axes = new Vector3D[]
            {
                new Vector3D(1.0, 0.0, 0.0), new Vector3D(-1.0, 0.0, 0.0),
                new Vector3D(0.0, 1.0, 0.0), new Vector3D(0.0, -1.0, 0.0),
                new Vector3D(0.0, 0.0, 1.0), new Vector3D(0.0, 0.0, -1.0),
            };

            for (int i = 0; i < steps.Length; i++)
            {
                if (steps[i] == 0.0)
                {
                    if (!IsInNaturalGravity(Vector3D.Zero)) return true;
                    continue;
                }

                for (int a = 0; a < axes.Length; a++)
                {
                    Vector3D at = axes[a] * steps[i];
                    if (IsInNaturalGravity(at)) continue;
                    found = at;
                    return true;
                }
            }
            return false;
        }

        public static double SurfaceRoughness(Vector3D centre, double radius)
        {
            try
            {
                if (radius < 1.0) radius = 1.0;

                var gravity = GetNaturalGravity(centre);
                if (gravity.LengthSquared() < 0.0001) return 0.0;   // space is flat

                Vector3D up = -Vector3D.Normalize(gravity);
                Vector3D east = Vector3D.CalculatePerpendicularVector(up);
                Vector3D north = Vector3D.Cross(east, up);

                Vector3D middle = GetSurfacePoint(centre);
                double worst = 0.0;

                // Eight around the rim. Keen samples three to fit its plane
                // and then the box corners; eight evenly spaced costs the
                // same and does not care which way the building faces.
                for (int i = 0; i < 8; i++)
                {
                    double a = i * (Math.PI * 2.0 / 8.0);
                    Vector3D at = centre + (east * Math.Cos(a) + north * Math.Sin(a)) * radius;

                    Vector3D surface = GetSurfacePoint(at);
                    Vector3D delta = surface - middle;
                    if (delta.LengthSquared() < 0.0001) continue;

                    // Sine of the slope along that spoke.
                    double slope = Math.Abs(Vector3D.Dot(Vector3D.Normalize(delta), up));
                    if (slope > worst) worst = slope;
                }
                return worst;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "SurfaceRoughness failed: " + e.Message);

                // Fail FLAT. A site we could not measure is not evidence of
                // a bad site, and refusing to build on unreadable ground
                // would empty a planet on a transient voxel error.
                return 0.0;
            }
        }

        /// <summary>
        /// The slope Keen refuses to build on, as a sine. asin(0.245) is
        /// about 14 degrees.
        /// </summary>
        public const double MaxBuildSlope = 0.245;

        /// <summary>
        /// A foundation shallower than this is not a foundation. One large
        /// block is 2.5 m, so a metre is comfortably below the smallest real
        /// footing and comfortably above rounding.
        /// </summary>
        private const double FoundationThreshold = 1.0;


        /// <summary>
        /// How far the hull reaches BELOW its own origin, measured along the
        /// local up axis, in metres.
        ///
        /// This is the number that says whether a prefab was authored with a
        /// foundation. A planetary installation is built with its origin at
        /// ground level and its footings underneath, so this comes back at
        /// 2.5 to 10 metres. A ship, a wreck or a rover has its origin
        /// somewhere inside itself and this comes back near zero.
        ///
        /// Measured against the WORLD up rather than the grid's local down,
        /// because a grid placed on a sphere is not axis-aligned with
        /// anything and the question being asked is about gravity.
        /// </summary>
        private static double DepthBelowOrigin(BoundingBox local, MatrixD m, Vector3D up)
        {
            double deepest = 0.0;

            for (int i = 0; i < 8; i++)
            {
                var c = new Vector3D(
                    (i & 1) == 0 ? local.Min.X : local.Max.X,
                    (i & 2) == 0 ? local.Min.Y : local.Max.Y,
                    (i & 4) == 0 ? local.Min.Z : local.Max.Z);

                // The corner relative to the origin, projected onto up.
                // Negative means below.
                double along = Vector3D.Dot(Vector3D.TransformNormal(c, m), up);
                if (along < deepest) deepest = along;
            }
            return -deepest;
        }

        private static double LowestCornerClearance(BoundingBox local, MatrixD m)
        {
            // Corners built by hand from Min/Max. BoundingBox has no
            // GetCorner(int) - only an allocating GetCorners() - and this
            // runs on every planetary spawn and every cruise update.
            double lowest = double.MaxValue;

            for (int i = 0; i < 8; i++)
            {
                var c = new Vector3D(
                    (i & 1) == 0 ? local.Min.X : local.Max.X,
                    (i & 2) == 0 ? local.Min.Y : local.Max.Y,
                    (i & 4) == 0 ? local.Min.Z : local.Max.Z);

                double under = GetAltitude(Vector3D.Transform(c, m));
                if (under < lowest) lowest = under;
            }
            return lowest;
        }

        /// <summary>
        /// Unlock a grid so physics owns it again. Returns true if it was
        /// static and is not any more.
        ///
        /// This exists because of a rover that would not move. GroundConvoy
        /// spawned Salvage_Planetary_RescueRover, a prefab its author saved
        /// as a STATION, and a static grid has no physics to push: the drive
        /// keeper set every suspension override on it, correctly, and the
        /// thing sat in the field like a monument.
        ///
        /// Nothing in the rule was wrong. The prefab simply disagreed with
        /// it, and a rule that says GroundVehicle has to win that argument -
        /// otherwise the failure is silent and looks like broken driving
        /// code rather than a mislabelled hull.
        /// </summary>
        public static bool MakeDynamic(long gridEntityId)
        {
            if (!IsServer) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return false;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return false;
                if (!grid.IsStatic) return false;

                // IsStatic has a setter; OnConvertToDynamic is marked
                // obsolete in the API and points here instead.
                grid.IsStatic = false;
                return !grid.IsStatic;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "MakeDynamic failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// How much air is under a grid's lowest block, in metres.
        ///
        /// This is the number a player can actually see, and it is the one
        /// worth logging. The altitude of the grid ORIGIN is not: on a large
        /// station the origin can sit tens of metres from anything solid, so
        /// a log line quoting it read as perfectly healthy while the outpost
        /// hung in the sky.
        ///
        /// 0 for a grid off-planet or unreadable.
        /// </summary>
        public static double GetHullClearance(long gridEntityId)
        {
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return 0.0;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return 0.0;

                var gravity = GetNaturalGravity(grid.GetPosition());
                if (gravity.LengthSquared() < 0.0001) return 0.0;

                double clearance = LowestCornerClearance(ent.LocalAABB, ent.WorldMatrix);
                return clearance == double.MaxValue ? 0.0 : clearance;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetHullClearance failed: " + e.Message);
                return 0.0;
            }
        }

        /// <summary>
        /// Measure a spawned grid against the ground and move it so it SITS
        /// on the terrain. Returns the metres moved: positive up, negative
        /// down, 0 if it was already where it should be.
        ///
        /// This exists because PREDICTING the right altitude did not work.
        /// The placement code asks for a surface point plus an offset, and
        /// the grid does not reliably end up there - the in-game log showed
        /// origins at negative altitude on every planetary spawn when the
        /// placement had asked for a positive one. Whatever the prefab
        /// spawner does with the position, it is not simply honouring it.
        ///
        /// So this does not predict. It measures.
        ///
        /// TWO THINGS THE FIRST VERSION GOT WRONG, both visible in game as
        /// stations hanging in the air:
        ///
        ///   It measured WorldAABB. That is an axis-aligned box drawn round
        ///   a grid that is usually rotated, so its lowest corner sits well
        ///   below any actual block - on a large outpost, tens of metres
        ///   below. Lifting until that phantom corner was clear left the
        ///   real hull that far up. This uses LocalAABB through the grid's
        ///   own matrix instead, which is an ORIENTED box tight to the
        ///   blocks.
        ///
        ///   It only ever lifted. A grid that spawned too high stayed too
        ///   high, because the only correction available was upwards. It
        ///   now moves in whichever direction the measurement calls for.
        ///
        /// On a slope the grid comes down until its FIRST corner touches,
        /// which is what resting on ground means - the minimum clearance
        /// across the footprint is what gets set, not the average.
        ///
        /// Only for static grids. Moving something with physics under it is
        /// how you get a wreck that launches itself into orbit.
        /// </summary>
        public static double SettleOnGround(long gridEntityId, double clearance)
        {
            double ignored;
            return SettleOnGround(gridEntityId, clearance, out ignored);
        }

        /// <summary>
        /// As above, and reports the authored foundation depth it measured.
        ///
        /// The caller needs that number to judge the result: a hull with ten
        /// metres of footings is SUPPOSED to read as ten metres underground,
        /// and warning about it would report every correctly placed outpost
        /// as a fault.
        /// </summary>
        public static double SettleOnGround(long gridEntityId, double clearance,
                                            out double foundationDepth)
        {
            foundationDepth = 0.0;
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return 0.0;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return 0.0;
                if (!grid.IsStatic) return 0.0;

                var gravity = GetNaturalGravity(grid.GetPosition());
                if (gravity.LengthSquared() < 0.0001) return 0.0;

                Vector3D up = -Vector3D.Normalize(gravity);

                // The ORIENTED box: the grid's own local bounds carried
                // through its own matrix. Every corner here is a real
                // extreme of the hull rather than of a box drawn round it.
                var local = ent.LocalAABB;
                var m = ent.WorldMatrix;

                double move;

                // ---- which part of the grid are we putting on the ground?
                //
                // This is the whole bug, and it was not a measurement error.
                // The measurement was right and it was aimed at the wrong
                // thing.
                //
                // Keen's own planetary placement is MyPlanetSurfacePlacement
                // .TryGetPlacementMatrix, and it does one thing: sets
                // worldMatrix.Translation to the surface point. The grid
                // ORIGIN goes on the ground. It never looks at where the
                // hull's lowest block is, and it never lifts anything - a
                // site too rough for that is REJECTED by CheckEdgeSlopes
                // rather than corrected.
                //
                // That works because the vanilla planetary prefabs are
                // authored around it. Every one of them carries foundation
                // below its origin, meant to be buried, measured off the
                // .sbc files:
                //
                //     P9_RegionalHeadquarters      -10.0 m
                //     P6_OreProcessingFacility      -7.5 m
                //     P28_LogisticsPost             -7.5 m
                //     P2_StorageDepot               -5.0 m
                //     P12_MilitaryWatchtower        -5.0 m
                //     Economy_Outpost_10..14        -2.5 m
                //
                // Putting the LOWEST BLOCK at ground level therefore lifts
                // one of these by its entire foundation depth. A regional
                // headquarters ended up ten and a half metres in the air
                // with its footings on show. Which is exactly what was
                // reported, twice, and why moving the default gap from 3 m
                // to 0.5 m only ever trimmed the symptom.
                double belowOrigin = DepthBelowOrigin(local, m, up);
                foundationDepth = belowOrigin;

                if (belowOrigin > FoundationThreshold)
                {
                    // Authored foundation. Do what the game does: origin on
                    // the surface, footings underground where they belong.
                    // A rule asking for extra clearance still gets it, and a
                    // rule asking to be buried deeper still buries.
                    double originClearance = GetAltitude(m.Translation);
                    move = clearance - originClearance;

                    // ...and then MEASURE IT, because origin-on-the-surface
                    // is only right where the surface is flat. On a slope
                    // the far end of a long hull goes under: measured in
                    // game, a 37.5m shuttle on a site the slope gate passed
                    // finished 5.3m deeper than its own footings explain.
                    //
                    // The arithmetic is in Siting.SlopeLift, where it can be
                    // unit tested; this only supplies the measurement.
                    var settled = m;
                    settled.Translation += up * move;

                    double lowestAfter = LowestCornerClearance(local, settled);
                    if (lowestAfter != double.MaxValue)
                        move += Siting.SlopeLift(clearance, belowOrigin, lowestAfter);
                }
                else
                {
                    // No foundation - a wreck, a rover, a hull that simply
                    // ends where it ends. Its lowest point IS its base, so
                    // resting it on the ground is the right question and the
                    // two methods agree anyway.
                    double lowestClearance = LowestCornerClearance(local, m);
                    if (lowestClearance == double.MaxValue) return 0.0;
                    move = clearance - lowestClearance;
                }

                // Nothing worth doing, and nothing insane. The cap catches a
                // bad altitude reading rather than a genuinely deep burial:
                // teleporting a station half a kilometre is never the right
                // answer to a measurement this mod is not certain of.
                if (Math.Abs(move) < 0.25) return 0.0;
                if (Math.Abs(move) > 500.0)
                {
                    Log(LogLevel.Warn, string.Format(
                        "Refusing to move '{0}' {1:F0}m to settle it - that reading is not " +
                        "trustworthy. Leaving it where the spawner put it.", grid.DisplayName, move));
                    return 0.0;
                }

                m.Translation += up * move;
                ent.WorldMatrix = m;

                return move;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "SettleOnGround failed: " + e.Message);
                return 0.0;
            }
        }

        /// <summary>
        /// The smallest gap between a grid's hull and the terrain under it,
        /// in metres. Negative means buried.
        ///
        /// Shared by the after-spawn ground fix and the cruise keeper, which
        /// want the same number for opposite reasons: one to push a station
        /// out of a hill, the other to stop a drone flying into one.
        ///
        /// Returns false in zero gravity, where "above the terrain" has no
        /// meaning worth reporting.
        /// </summary>
        public static bool TryGetGroundClearance(long gridEntityId, out double clearance)
        {
            clearance = 0.0;
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return false;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return false;

                var gravity = GetNaturalGravity(grid.GetPosition());
                if (gravity.LengthSquared() < 0.0001) return false;

                // Oriented box, not WorldAABB - the same correction the
                // ground settle needed. An axis-aligned box round a banked
                // aircraft has corners well below any real block, so this
                // used to under-read the clearance and the cruise keeper
                // climbed away from terrain that was never there.
                clearance = LowestCornerClearance(ent.LocalAABB, ent.WorldMatrix);
                if (clearance == double.MaxValue) return false;
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TryGetGroundClearance failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Fly an unpiloted grid level over the terrain at a held altitude.
        ///
        /// WHY THIS EXISTS AT ALL. Planetary encounters were placed on the
        /// ground and had their drift speed forced to zero, because drift on
        /// a planet just grinds a hull along the dirt. That left the whole
        /// planetside world static: installations, wrecks, rovers, and one
        /// cargo run that needs two registered stations before it will move.
        /// Nothing ever passed overhead, which is the thing that makes a
        /// planet feel inhabited rather than decorated.
        ///
        /// Autopilot is not available. Not one vanilla cargo prefab carries
        /// a remote control (see SetCourse), and the Automatons flight
        /// blocks want a waypoint object the mod API does not expose. So an
        /// airborne encounter is flown the only honest way left: its linear
        /// velocity is re-applied every cruise tick, which overrides the
        /// gravity the physics step keeps adding. Stop calling this and the
        /// grid falls, which is the correct failure - a ship the mod has
        /// stopped flying should come down.
        ///
        /// The vertical component is a proportional altitude hold rather
        /// than a constant, so a drone crossing a ridge climbs over it
        /// instead of into it, and settles back down the far side rather
        /// than bobbing.
        ///
        /// Returns false when this grid can no longer be flown - gone,
        /// static, out of gravity, or physics-less. The caller drops it from
        /// the cruise list and lets it be.
        /// </summary>
        /// <param name="heading">Direction of travel. Levelled against gravity here.</param>
        /// <param name="speed">Horizontal speed, m/s.</param>
        /// <param name="holdAltitude">Altitude of the hull's LOWEST point, metres.</param>
        /// <param name="climbRate">Cap on the vertical correction, m/s.</param>
        /// <summary>
        /// How long the director leaves a grid between velocity writes.
        /// HoldRate needs it to know how much velocity gravity will take
        /// back before the next one, and getting this wrong is a permanent
        /// altitude error rather than a wobble.
        /// </summary>
        public static double CruiseIntervalSeconds = 2.0;

        public static bool HoldCruise(long gridEntityId, Vector3D heading, double speed,
                                      double holdAltitude, double climbRate)
        {
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return false;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return false;

                // A grid a player has converted to a station is a grid the
                // player has claimed. Stop flying it.
                if (grid.IsStatic || grid.Physics == null) return false;

                var gravity = GetNaturalGravity(grid.GetPosition());
                if (gravity.LengthSquared() < 0.0001) return false;   // left the well

                Vector3D up = -Vector3D.Normalize(gravity);

                // Level the heading. A heading with a vertical component
                // would make the altitude hold fight the course.
                Vector3D flat = Vector3D.Reject(heading, up);
                flat = flat.LengthSquared() < 0.0001
                    ? Vector3D.Normalize(Vector3D.Reject(grid.WorldMatrix.Forward, up))
                    : Vector3D.Normalize(flat);

                if (flat.LengthSquared() < 0.0001) flat = Vector3D.Forward;

                // The altitude law lives in Flight, where a harness can
                // reach it. It used to live here, inline, which is why the
                // model that almost every world uses was the one model
                // nothing had ever simulated - and why it spent every
                // flight roughly g*dt/2/gain below the altitude it had been
                // given. HoldRate is the same correction plus the velocity
                // gravity will take back before the next write.
                double vertical = 0.0;
                if (climbRate > 0.0)
                {
                    double clearance;
                    if (TryGetGroundClearance(gridEntityId, out clearance))
                        vertical = Flight.HoldRate(holdAltitude, clearance, climbRate,
                                                   gravity.Length(), CruiseIntervalSeconds);
                }

                grid.Physics.LinearVelocity = flat * speed + up * vertical;

                // Nothing is holding the nose steady, and a tumbling
                // freighter reads as wreckage rather than traffic.
                grid.Physics.AngularVelocity = Vector3.Zero;
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "HoldCruise failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Every second pilot on a grid: its AI Flight (Move) blocks and
        /// remote controls, as block entity ids. Which types count is
        /// decided in Flight.IsAutopilotBlockType, where a harness can
        /// reach it. Empty for a grid that is gone or has none.
        /// </summary>
        public static List<long> FindAutopilotBlocks(long gridEntityId)
        {
            var found = new List<long>();
            try
            {
                IMyEntity ent;
                if (gridEntityId == 0L ||
                    !MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return found;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return found;

                var blocks = new List<IMySlimBlock>();
                grid.GetBlocks(blocks, b => b.FatBlock != null);

                for (int i = 0; i < blocks.Count; i++)
                {
                    var fat = blocks[i].FatBlock;
                    if (fat == null) continue;
                    if (Flight.IsAutopilotBlockType(fat.BlockDefinition.TypeId.ToString()))
                        found.Add(fat.EntityId);
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "FindAutopilotBlocks failed: " + e.Message);
            }
            return found;
        }

        /// <summary>
        /// Keep a grid's own pilots off while this mod flies it: every AI
        /// Flight (Move) block switched off, every remote-control autopilot
        /// disengaged. Asked every cruise tick, not once, because a hull's
        /// own event controllers and timers can switch them back on.
        /// Returns how many it had to switch off this time.
        /// </summary>
        public static int HoldAutopilotsOff(List<long> blockEntityIds)
        {
            if (blockEntityIds == null || blockEntityIds.Count == 0) return 0;

            int switched = 0;
            for (int i = 0; i < blockEntityIds.Count; i++)
            {
                try
                {
                    IMyEntity ent;
                    if (!MyAPIGateway.Entities.TryGetEntityById(blockEntityIds[i], out ent)) continue;

                    var rc = ent as IMyRemoteControl;
                    if (rc != null)
                    {
                        if (rc.IsAutoPilotEnabled) { rc.SetAutoPilotEnabled(false); switched++; }
                        continue;
                    }

                    var block = ent as IMyFunctionalBlock;
                    if (block != null && block.Enabled) { block.Enabled = false; switched++; }
                }
                catch (Exception e)
                {
                    Log(LogLevel.Warn, "HoldAutopilotsOff failed: " + e.Message);
                }
            }
            return switched;
        }

        /// <summary>
        /// Hand a grid back to its own pilots: the AI Flight (Move) blocks
        /// switched on again. For a hull this mod has stopped flying - MES
        /// taking it over - so it is flown by something rather than left
        /// to fall. Remote-control autopilots stay off: this mod never gave
        /// them a route. Returns how many it switched on.
        /// </summary>
        public static int ReleaseAutopilots(List<long> blockEntityIds)
        {
            if (blockEntityIds == null || blockEntityIds.Count == 0) return 0;

            int released = 0;
            for (int i = 0; i < blockEntityIds.Count; i++)
            {
                try
                {
                    IMyEntity ent;
                    if (!MyAPIGateway.Entities.TryGetEntityById(blockEntityIds[i], out ent)) continue;
                    if (ent is IMyRemoteControl) continue;

                    var block = ent as IMyFunctionalBlock;
                    if (block != null && !block.Enabled) { block.Enabled = true; released++; }
                }
                catch (Exception e)
                {
                    Log(LogLevel.Warn, "ReleaseAutopilots failed: " + e.Message);
                }
            }
            return released;
        }

        /// <summary>
        /// How many second pilots a prefab carries, read off its definition
        /// with the same type test the live scan uses - so the self test can
        /// prove that test against the game's own hulls.
        /// </summary>
        public static int PrefabAutopilotCount(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return 0;
            int n = 0;
            try
            {
                var def = MyDefinitionManager.Static.GetPrefabDefinition(prefabName);
                if (def == null || def.CubeGrids == null) return 0;

                for (int g = 0; g < def.CubeGrids.Length; g++)
                {
                    var cg = def.CubeGrids[g];
                    if (cg == null || cg.CubeBlocks == null) continue;
                    for (int b = 0; b < cg.CubeBlocks.Count; b++)
                    {
                        var ob = cg.CubeBlocks[b];
                        if (ob != null && Flight.IsAutopilotBlockType(ob.TypeId.ToString())) n++;
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "PrefabAutopilotCount('" + prefabName + "') failed: " + e.Message);
            }
            return n;
        }

        /// <summary>
        /// Drive a wheeled grid along a heading, using its own wheels.
        ///
        /// THIS IS NOT THE CRUISE KEEPER, and the difference is the point.
        /// HoldCruise overrides a flyer's velocity because there is nothing
        /// else holding it up. A rover is already held up - by the ground -
        /// so overriding its velocity would fight its own suspension, skate
        /// it across slopes and flip it on the first rock.
        ///
        /// So this drives it the way a player would: PropulsionOverride on
        /// the wheels for throttle, SteeringOverride for the turn. Physics
        /// then does the rest, which means the vehicle climbs what it can
        /// climb, slides on what is slippery, and gets stuck on what would
        /// stick a real one. That behaviour is free and it is better than
        /// anything worth simulating.
        ///
        /// Vanilla rovers have no remote control either - the same problem
        /// the aircraft had - so there is no autopilot to borrow here.
        ///
        /// Returns false when the grid cannot be driven: gone, static, no
        /// suspensions, or every wheel unpowered. The caller stands it down.
        /// </summary>
        /// <param name="heading">Direction of travel, levelled against gravity here.</param>
        /// <param name="targetSpeed">Wanted ground speed in m/s. The throttle is
        /// worked out from the error, so a light scout and a loaded ore crawler
        /// both end up doing what the rule asked rather than whatever their
        /// power-to-weight happens to give.</param>
        /// <summary>
        /// Commission a grid that has just spawned: fuel, ammunition,
        /// power, and an owner.
        ///
        /// This is the work Modular Encounters Systems does for its
        /// ReplenishSystems tag, and the absence of it is why ships from
        /// faction packs arrived as inert hulls. See Provision.cs.
        ///
        /// Returns a short account of what it did, for the log, or empty
        /// when it did nothing.
        /// </summary>
        public static string ProvisionGrid(long gridEntityId, ProvisionPlan plan,
                                           long ownerIdentityId)
        {
            if (!IsServer || plan == null || plan.IsNothing) return "";

            int enabled = 0, fuelled = 0, armed = 0, woken = 0;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return "";

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return "";

                var blocks = new List<IMySlimBlock>();
                grid.GetBlocks(blocks);

                for (int i = 0; i < blocks.Count; i++)
                {
                    var slim = blocks[i];
                    if (slim == null) continue;

                    var fat = slim.FatBlock;
                    if (fat == null) continue;

                    try
                    {
                        // ---- switch it on ----
                        if (plan.EnableBlocks)
                        {
                            var func = fat as IMyFunctionalBlock;
                            if (func != null && !func.Enabled)
                            {
                                func.Enabled = true;
                                enabled++;
                            }
                        }

                        // ---- uranium ----
                        if (plan.UraniumPerReactor > 0.0)
                        {
                            var reactor = fat as IMyReactor;
                            if (reactor != null && AddToInventory(
                                    reactor.GetInventory(),
                                    new MyDefinitionId(typeof(MyObjectBuilder_Ingot), "Uranium"),
                                    plan.UraniumPerReactor))
                                fuelled++;
                        }

                        // ---- ammunition, from the weapon's OWN definition ----
                        //
                        // Not from a table of weapon names. A modded gun
                        // then gets the magazine it was built for instead
                        // of NATO rounds it cannot chamber, and a weapon
                        // framework this mod has never heard of still ends
                        // up loaded.
                        if (plan.MagazinesPerWeapon > 0)
                        {
                            var gun = fat as IMyUserControllableGun;
                            if (gun != null && LoadWeapon(gun, plan.MagazinesPerWeapon))
                                armed++;
                        }

                        // ---- batteries ----
                        if (plan.WakeBatteries)
                        {
                            var battery = fat as IMyBatteryBlock;
                            if (battery != null)
                            {
                                battery.ChargeMode = Sandbox.ModAPI.Ingame.ChargeMode.Auto;
                                woken++;
                            }
                        }
                    }
                    catch
                    {
                        // One awkward block must not cost the rest of the
                        // ship its fuel.
                    }
                }

                // ---- ownership ----
                //
                // Last, and over the whole grid at once, because changing
                // ownership per block is both slower and how you end up
                // with a ship half owned by nobody.
                if (plan.AssignOwner && ownerIdentityId != 0L)
                {
                    try
                    {
                        grid.ChangeGridOwnership(ownerIdentityId,
                                                 MyOwnershipShareModeEnum.Faction);
                    }
                    catch (Exception e)
                    {
                        Log(LogLevel.Warn, "Could not assign ownership: " + e.Message);
                    }
                }

                if (enabled + fuelled + armed + woken == 0) return "";

                return string.Format("{0} block(s) switched on, {1} reactor(s) fuelled, " +
                                     "{2} weapon(s) loaded, {3} batter(y/ies) woken",
                                     enabled, fuelled, armed, woken);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ProvisionGrid failed: " + e.Message);
                return "";
            }
        }

        /// <summary>Put an amount of something into an inventory.</summary>
        private static bool AddToInventory(IMyInventory inventory, MyDefinitionId id,
                                           double amount)
        {
            try
            {
                if (inventory == null || amount <= 0.0) return false;
                if (MyDefinitionManager.Static.GetPhysicalItemDefinition(id) == null) return false;

                var fits = ((MyInventory)inventory).ComputeAmountThatFits(id);
                var want = (MyFixedPoint)amount;
                if (want > fits) want = fits;
                if (want <= 0) return false;

                if (!inventory.CanItemsBeAdded(want, id)) return false;

                var ob = MyObjectBuilderSerializer.CreateNewObject(id)
                             as MyObjectBuilder_PhysicalObject;
                if (ob == null) return false;

                inventory.AddItems(want, ob);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Load a weapon with its own ammunition.
        ///
        /// Already-loaded weapons are left alone, so a prefab whose author
        /// shipped it with a particular magazine keeps that choice.
        /// </summary>
        private static bool LoadWeapon(IMyUserControllableGun gun, int magazines)
        {
            try
            {
                var inventory = gun.GetInventory();
                if (inventory == null) return false;

                // Something in there already: the author loaded it.
                if (!inventory.Empty()) return false;

                var blockDef = gun.SlimBlock == null
                    ? null
                    : gun.SlimBlock.BlockDefinition as MyWeaponBlockDefinition;
                if (blockDef == null) return false;

                var weaponDef = MyDefinitionManager.Static
                    .GetWeaponDefinition(blockDef.WeaponDefinitionId);
                if (weaponDef == null) return false;
                if (weaponDef.AmmoMagazinesId == null ||
                    weaponDef.AmmoMagazinesId.Length == 0) return false;

                return AddToInventory(inventory, weaponDef.AmmoMagazinesId[0], magazines);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Drive a wheeled grid along a heading.
        ///
        /// direction is +1 or -1 and says which sign of PropulsionOverride
        /// actually moves THIS vehicle at its nose. It cannot be read off
        /// the blocks: a suspension's override is signed against the wheel,
        /// and a prefab's Forward is whatever its author built towards. So
        /// the caller measures it - see Provision.ResolveDirection - and a
        /// rescue rover that would otherwise reverse down its own route
        /// gets its sign flipped after two ticks of going the wrong way.
        ///
        /// alongSpeed comes back as the speed made good ALONG the heading,
        /// which is both the measurement the direction check needs and the
        /// honest answer to "is this thing actually getting anywhere".
        /// </summary>
        public static bool DriveGround(long gridEntityId, Vector3D heading,
                                       double targetSpeed, int direction,
                                       out double alongSpeed)
        {
            alongSpeed = 0.0;
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return false;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return false;

                // A grid a player has converted to a station is theirs now.
                if (grid.IsStatic || grid.Physics == null) return false;

                var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                if (sys == null) return false;

                var wheels = new List<IMyMotorSuspension>();
                sys.GetBlocksOfType(wheels);
                if (wheels.Count == 0) return false;

                // Level the heading. A rover cannot drive at the sky, and a
                // heading with a vertical component would bleed into the
                // steering as a permanent turn.
                var gravity = GetNaturalGravity(grid.GetPosition());
                Vector3D up = gravity.LengthSquared() > 0.0001
                    ? -Vector3D.Normalize(gravity) : (Vector3D)grid.WorldMatrix.Up;

                Vector3D want = Vector3D.Reject(heading, up);
                if (want.LengthSquared() < 0.0001) return false;
                want = Vector3D.Normalize(want);

                // Where the vehicle is pointing now, flattened the same way.
                Vector3D nose = Vector3D.Reject(grid.WorldMatrix.Forward, up);
                nose = nose.LengthSquared() < 0.0001
                    ? want : Vector3D.Normalize(nose);

                // Signed turn: dot gives how far off, the triple product
                // gives which way round. Without the sign a vehicle steers
                // hard over and stays there.
                double off = MathHelper.Clamp(Vector3D.Dot(nose, want), -1.0, 1.0);
                double side = Vector3D.Dot(Vector3D.Cross(nose, want), up);
                double steer = MathHelper.Clamp(Math.Acos(off) / (Math.PI * 0.5), 0.0, 1.0);
                if (side < 0.0) steer = -steer;

                // Closed loop on speed. Measure what the vehicle is
                // actually doing along its heading and correct, rather than
                // handing every rover the same throttle and letting mass
                // decide how fast the convoy moves.
                //
                // Speed ALONG the heading, not raw magnitude: a rover
                // sliding sideways down a slope is not making progress and
                // should not have the throttle cut for it.
                double along = Vector3D.Dot(grid.Physics.LinearVelocity, want);
                alongSpeed = along;
                double error = targetSpeed - along;

                // Half a metre per second of error per unit of throttle.
                // Gentle enough not to oscillate on a rough surface.
                double power = MathHelper.Clamp(error * 0.5, -1.0, 1.0);

                // Back off in a hard turn. Full power into a 90-degree
                // correction is how a rover ends up on its roof.
                power *= (1.0 - 0.55 * Math.Abs(steer));

                // Overspeeding downhill: brake rather than reverse the
                // wheels, which would look like a stall.
                bool braking = along > targetSpeed * 1.35 && targetSpeed > 0.0;

                // Which sign of propulsion drives this hull at its nose.
                // Zero means nobody has measured yet; assume the usual one.
                double sign = direction < 0 ? -1.0 : 1.0;

                int driven = 0;
                for (int i = 0; i < wheels.Count; i++)
                {
                    var w = wheels[i];
                    if (w == null || !w.IsFunctional) continue;

                    w.Brake = braking;
                    w.Power = 100f;
                    w.PropulsionOverride = braking ? 0f : (float)(power * sign);
                    w.SteeringOverride = w.Steering ? (float)steer : 0f;
                    driven++;
                }

                if (driven == 0) return false;

                // Nothing else keeps a driverless rover upright, and a
                // tumbling one reads as wreckage rather than traffic. This
                // is deliberately gentler than the flyer's hard zero: the
                // wheels need SOME angular freedom to follow the ground.
                var av = grid.Physics.AngularVelocity;
                grid.Physics.AngularVelocity = av * 0.85f;
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "DriveGround failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Bring a wheeled grid to a stop and leave it parked.
        ///
        /// Called when an encounter is stood down rather than removed, so a
        /// rover the mod has stopped driving does not coast off a cliff on
        /// the momentum of its last order.
        /// </summary>
        public static bool ParkGround(long gridEntityId)
        {
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return false;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return false;

                var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                if (sys == null) return false;

                var wheels = new List<IMyMotorSuspension>();
                sys.GetBlocksOfType(wheels);

                for (int i = 0; i < wheels.Count; i++)
                {
                    var w = wheels[i];
                    if (w == null) continue;
                    w.PropulsionOverride = 0f;
                    w.SteeringOverride = 0f;
                    w.Brake = true;
                }
                return wheels.Count > 0;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ParkGround failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// True when this prefab has wheels the mod could drive. Read from
        /// the prefab's object builders, like PrefabHasStore.
        /// </summary>
        public static bool PrefabHasWheels(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return false;

            bool cached;
            if (_prefabWheels.TryGetValue(prefabName, out cached)) return cached;

            bool found = false;
            try
            {
                var def = MyDefinitionManager.Static.GetPrefabDefinition(prefabName);
                if (def != null && def.CubeGrids != null)
                {
                    for (int g = 0; g < def.CubeGrids.Length && !found; g++)
                    {
                        var cg = def.CubeGrids[g];
                        if (cg == null || cg.CubeBlocks == null) continue;

                        for (int b = 0; b < cg.CubeBlocks.Count; b++)
                        {
                            if (cg.CubeBlocks[b] is MyObjectBuilder_MotorSuspension)
                            {
                                found = true;
                                break;
                            }
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "PrefabHasWheels failed for '" + prefabName + "': " + e.Message);
            }

            _prefabWheels[prefabName] = found;
            return found;
        }

        private static readonly Dictionary<string, bool> _prefabWheels =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// How much of a prefab's thrust still works in thick atmosphere,
        /// as a fraction of its total thrust. 1.0 means every thruster it
        /// has is fully effective down there; 0.0 means none of them are.
        ///
        /// WHY THIS EXISTS. Ion thrusters barely function inside an
        /// atmosphere - that is the whole point of the three thruster
        /// families - so an ion-only hull put on a planetary flight rule
        /// does not fly. It sags, grinds along the terrain, or hangs there
        /// under the cruise keeper looking like a bug in this mod. It was
        /// reported as exactly that.
        ///
        /// The test is the game's own numbers rather than a guess at
        /// subtype names: every thruster definition carries the force it
        /// makes and how effective it is at maximum planetary influence, so
        /// this weights one by the other. A modded thruster called anything
        /// at all is classified correctly, because its own definition is
        /// what answers.
        ///
        /// A prefab with NO thrusters returns 1.0. A station is not failing
        /// an atmospheric flight test; it is simply not taking one.
        /// </summary>
        public static double PrefabAtmosphericFraction(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return 1.0;

            double cached;
            if (_prefabAtmo.TryGetValue(prefabName, out cached)) return cached;

            double fraction = 1.0;
            try
            {
                var def = MyDefinitionManager.Static.GetPrefabDefinition(prefabName);
                if (def != null && def.CubeGrids != null)
                {
                    double total = 0.0, effective = 0.0;

                    for (int g = 0; g < def.CubeGrids.Length; g++)
                    {
                        var cg = def.CubeGrids[g];
                        if (cg == null || cg.CubeBlocks == null) continue;

                        for (int b = 0; b < cg.CubeBlocks.Count; b++)
                        {
                            var thrust = cg.CubeBlocks[b] as MyObjectBuilder_Thrust;
                            if (thrust == null) continue;

                            var id = new MyDefinitionId(typeof(MyObjectBuilder_Thrust),
                                                        thrust.SubtypeName);

                            MyCubeBlockDefinition blockDef;
                            if (!MyDefinitionManager.Static.TryGetCubeBlockDefinition(id, out blockDef))
                                continue;

                            var td = blockDef as MyThrustDefinition;
                            if (td == null) continue;

                            double force = td.ForceMagnitude;
                            if (force <= 0.0) continue;

                            total += force;
                            effective += force * td.EffectivenessAtMaxInfluence;
                        }
                    }

                    // No thrust at all: a station, a wreck, a rover. Not a
                    // flight question, so it passes.
                    fraction = total <= 0.0 ? 1.0 : effective / total;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "PrefabAtmosphericFraction('" + prefabName + "') failed: " + e.Message);
                fraction = 1.0;   // fail OPEN: never mute a hull over a read error
            }

            _prefabAtmo[prefabName] = fraction;
            return fraction;
        }

        private static readonly Dictionary<string, double> _prefabAtmo =
            new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The same question asked the other way: how much of a prefab's
        /// thrust still works in VACUUM.
        ///
        /// WHY THIS EXISTS. The atmospheric check above stops an ion hull
        /// being sent to a planet. Adding atmospheric hulls to the rules
        /// that needed them immediately creates the mirror of that bug,
        /// because an atmospheric thruster produces exactly ZERO thrust in
        /// space - EffectivenessAtMinInfluence is 0 for every one of them
        /// in the game's own definitions. A hull chosen for a planet and
        /// then spawned in space cannot manoeuvre at all.
        ///
        /// That failure is quieter than falling out of the sky, which is
        /// precisely why it is worth checking here rather than waiting for
        /// somebody to notice a warden that never closes the distance.
        ///
        /// Same shape as PrefabAtmosphericFraction, same fail-open, and a
        /// prefab with no thrusters returns 1.0 for the same reason.
        /// </summary>
        public static double PrefabVacuumFraction(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return 1.0;

            double cached;
            if (_prefabVacuum.TryGetValue(prefabName, out cached)) return cached;

            double fraction = 1.0;
            try
            {
                var def = MyDefinitionManager.Static.GetPrefabDefinition(prefabName);
                if (def != null && def.CubeGrids != null)
                {
                    double total = 0.0, effective = 0.0;

                    for (int g = 0; g < def.CubeGrids.Length; g++)
                    {
                        var cg = def.CubeGrids[g];
                        if (cg == null || cg.CubeBlocks == null) continue;

                        for (int b = 0; b < cg.CubeBlocks.Count; b++)
                        {
                            var thrust = cg.CubeBlocks[b] as MyObjectBuilder_Thrust;
                            if (thrust == null) continue;

                            var id = new MyDefinitionId(typeof(MyObjectBuilder_Thrust),
                                                        thrust.SubtypeName);

                            MyCubeBlockDefinition blockDef;
                            if (!MyDefinitionManager.Static.TryGetCubeBlockDefinition(id, out blockDef))
                                continue;

                            var td = blockDef as MyThrustDefinition;
                            if (td == null) continue;

                            double force = td.ForceMagnitude;
                            if (force <= 0.0) continue;

                            total += force;
                            effective += force * td.EffectivenessAtMinInfluence;
                        }
                    }

                    fraction = total <= 0.0 ? 1.0 : effective / total;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "PrefabVacuumFraction('" + prefabName + "') failed: " + e.Message);
                fraction = 1.0;   // fail OPEN, as above
            }

            _prefabVacuum[prefabName] = fraction;
            return fraction;
        }

        private static readonly Dictionary<string, double> _prefabVacuum =
            new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        // ==============================================================
        //  Control anchors - where a grid keeps its own orders
        //
        //  A note on what this is NOT, because the obvious reading of
        //  the name is wrong.
        //
        //  Space Engineers has no way to change a block's type while the
        //  game is running. A cockpit cannot become a remote control, and
        //  a remote control cannot be conjured onto a grid that lacks
        //  one without building it, which means finding a legal position
        //  with the right mount points on somebody else's hull. So
        //  nothing here converts anything.
        //
        //  It also would not help if it did. This mod flies grids by
        //  writing Physics.LinearVelocity and drives them by writing
        //  suspension overrides. Neither goes anywhere near an autopilot,
        //  and both work on a hull with no control blocks at all - which
        //  is just as well, since not one of the nine vanilla rovers has
        //  a remote control.
        //
        //  What WAS missing is somewhere for a grid to remember what it
        //  is. Every terminal block carries a CustomData string that the
        //  game saves and restores. Pick the most sensible block on the
        //  grid, write the orders there, and the answer to "what is this
        //  hull" survives everything that can lose the Scheduler's row -
        //  a rollback, a copy-paste, a grid split, a storage wipe.
        //
        //  The parsing and merging is in GridBrain.cs, which is pure and
        //  tested. This half only finds the block and moves the string.
        // ==============================================================

        /// <summary>
        /// Pick the block on a grid that should carry its orders.
        ///
        /// Preference runs remote control, then seat, then any terminal
        /// block, because that is the order of how well the block matches
        /// the idea of "the thing in charge". Blocks on the grid itself
        /// beat blocks on its subgrids, so a rover's orders do not end up
        /// on a turret that can be shot off.
        ///
        /// Returns Found=false with a reason for a grid that has no
        /// terminal blocks at all, which is a real case: debris, and the
        /// odd all-armour decoy.
        /// </summary>
        public static ControlAnchor FindControlAnchor(long gridEntityId)
        {
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent))
                    return ControlAnchor.Missing(gridEntityId, "grid not found");

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose)
                    return ControlAnchor.Missing(gridEntityId, "grid closed");

                var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                if (sys == null)
                    return ControlAnchor.Missing(gridEntityId, "no terminal system");

                var blocks = new List<IMyTerminalBlock>();
                sys.GetBlocks(blocks);
                if (blocks.Count == 0)
                    return ControlAnchor.Missing(gridEntityId, "no terminal blocks");

                IMyTerminalBlock best = null;
                AnchorKind bestKind = AnchorKind.None;
                bool bestOnGrid = false;

                for (int i = 0; i < blocks.Count; i++)
                {
                    var b = blocks[i];
                    if (b == null || b.MarkedForClose) continue;

                    AnchorKind kind = AnchorKind.Terminal;
                    if (b is IMyRemoteControl) kind = AnchorKind.RemoteControl;
                    else if (b is IMyShipController) kind = AnchorKind.ShipController;

                    bool onGrid = b.CubeGrid != null && b.CubeGrid.EntityId == gridEntityId;

                    // Kind first, then "is it on the grid we were asked
                    // about". A seat on the hull beats a seat on a subgrid;
                    // a remote control anywhere beats a battery here.
                    bool better = best == null
                               || kind > bestKind
                               || (kind == bestKind && onGrid && !bestOnGrid);

                    if (!better) continue;

                    best = b;
                    bestKind = kind;
                    bestOnGrid = onGrid;
                }

                if (best == null)
                    return ControlAnchor.Missing(gridEntityId, "no usable terminal block");

                return new ControlAnchor
                {
                    Found = true,
                    GridEntityId = gridEntityId,
                    BlockEntityId = best.EntityId,
                    Kind = bestKind,
                    BlockName = best.CustomName ?? "",
                    CustomData = best.CustomData ?? "",
                    FailureReason = ""
                };
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "FindControlAnchor failed: " + e.Message);
                return ControlAnchor.Missing(gridEntityId, "exception: " + e.Message);
            }
        }

        /// <summary>
        /// Read one block's CustomData. Returns false and an empty string
        /// for a block that has gone, which is the common case - the anchor
        /// was recorded and then somebody ground it off.
        /// </summary>
        public static bool ReadAnchorData(long blockEntityId, out string customData)
        {
            customData = "";
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(blockEntityId, out ent)) return false;

                var block = ent as IMyTerminalBlock;
                if (block == null || block.MarkedForClose) return false;

                customData = block.CustomData ?? "";
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ReadAnchorData failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Write one block's CustomData, whole.
        ///
        /// The caller is expected to have built this string with
        /// GridBrain.Write, which merges our section into whatever was
        /// already there. Handing a bare section to this method would
        /// throw away a player's script config, so it is worth saying
        /// plainly: this method overwrites, and GridBrain is what stops
        /// that from being destructive.
        ///
        /// Server only. CustomData replicates from server to client on its
        /// own, and a client writing it would be overwritten anyway.
        /// </summary>
        public static bool WriteAnchorData(long blockEntityId, string customData)
        {
            if (!IsServer) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(blockEntityId, out ent)) return false;

                var block = ent as IMyTerminalBlock;
                if (block == null || block.MarkedForClose) return false;

                block.CustomData = customData ?? "";
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "WriteAnchorData failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Every grid within range that carries this mod's marker in the
        /// CustomData of one of its blocks, paired with that text.
        ///
        /// This is the orphan sweep: grids the world still has and the
        /// Scheduler does not. It walks entities rather than blocks, and
        /// only opens the terminal system of grids close enough to matter,
        /// because doing it for every grid in a long-running world is the
        /// kind of thing that shows up on a server's sim speed.
        /// </summary>
        public static List<ControlAnchor> FindMarkedGrids(Vector3D near, double radiusMetres,
                                                          string marker, int limit)
        {
            var found = new List<ControlAnchor>();
            if (string.IsNullOrEmpty(marker) || limit <= 0) return found;

            try
            {
                double r2 = radiusMetres * radiusMetres;
                var entities = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(entities, e => e is IMyCubeGrid);

                foreach (var ent in entities)
                {
                    if (found.Count >= limit) break;

                    var grid = ent as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose || grid.Physics == null) continue;
                    if (Vector3D.DistanceSquared(grid.WorldAABB.Center, near) > r2) continue;

                    var anchor = FindControlAnchor(grid.EntityId);
                    if (!anchor.Found) continue;
                    if (anchor.CustomData.IndexOf(marker, StringComparison.Ordinal) < 0) continue;

                    found.Add(anchor);
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "FindMarkedGrids failed: " + e.Message);
            }
            return found;
        }

        // ==============================================================
        //  Personnel
        //
        //  Vanilla has exactly two humanoid agents - Astronaut and
        //  Female_Astronaut - and they walk on a basic behaviour tree.
        //  They cannot be given a faction, they cannot trade, and they do
        //  not survive a reload. What they CAN do is be present, and a
        //  station with somebody standing in it reads as a place that
        //  belongs to someone.
        //
        //  That presence is not only decoration here: the crime system
        //  counts them as witnesses. See Crime.WitnessMultiplier.
        // ==============================================================

        /// <summary>
        /// Put a walking NPC at a position. Returns its entity id, or 0.
        ///
        /// The agent subtype must exist in Bots.sbc; vanilla ships
        /// "Astronaut" and "Female_Astronaut". An unknown subtype fails
        /// quietly rather than throwing, which is what you want when a
        /// world has removed one.
        /// </summary>
        /// <summary>
        /// Every character THIS MOD created, by character entity id.
        ///
        /// Recorded at the single point where spawning happens, so it
        /// cannot drift from reality: a crew member that exists was
        /// spawned here, and a crew member spawned here is in this set.
        /// </summary>
        private static readonly HashSet<long> _spawnedCharacters = new HashSet<long>();

        /// <summary>Did this mod create this character? See Humans.</summary>
        public static bool IsModSpawnedCharacter(long characterEntityId)
        {
            return characterEntityId != 0L && _spawnedCharacters.Contains(characterEntityId);
        }

        /// <summary>Re-register a crew member read back from world state,
        /// so the set survives a restart the way PersonnelIds does.</summary>
        public static void NoteSpawnedCharacter(long characterEntityId)
        {
            if (characterEntityId != 0L) _spawnedCharacters.Add(characterEntityId);
        }

        /// <summary>Forget one, when its encounter is cleared.</summary>
        public static void ForgetSpawnedCharacter(long characterEntityId)
        {
            _spawnedCharacters.Remove(characterEntityId);
        }

        /// <summary>How many characters this mod is holding a receipt for.
        /// For the self test.</summary>
        public static int SpawnedCharacterCount { get { return _spawnedCharacters.Count; } }

        public static long SpawnPersonnel(string agentSubtype, Vector3D position,
                                          Vector3D forward, Vector3D up, string name)
        {
            if (!IsServer || string.IsNullOrEmpty(agentSubtype)) return 0L;

            try
            {
                if (forward.LengthSquared() < 0.0001) forward = Vector3D.Forward;
                if (up.LengthSquared() < 0.0001) up = Vector3D.Up;

                forward = Vector3D.Normalize(Vector3D.Reject(forward, up));
                if (forward.LengthSquared() < 0.0001) forward = Vector3D.Forward;

                long id = MyVisualScriptLogicProvider.SpawnBot(
                    agentSubtype, position, forward, Vector3D.Normalize(up), name ?? "");

                // The receipt, taken at the moment of spawning. This is a
                // CHARACTER ENTITY ID - see Humans for where that is
                // established in Keen's own IL.
                NoteSpawnedCharacter(id);
                return id;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "SpawnPersonnel failed for agent '" +
                                   agentSubtype + "': " + e.Message);
                return 0L;
            }
        }

        /// <summary>
        /// How many of these crew members are alive and at the site.
        ///
        /// Not the same question as CountPersonnelNear, which counts
        /// bodies: a corpse is still an entity at a position. This counts
        /// people who are actually working, which is what decides whether
        /// a post needs somebody new.
        /// </summary>
        public static int CountLiveStaff(List<long> personnelIds, Vector3D point, double radius)
        {
            if (personnelIds == null || personnelIds.Count == 0) return 0;

            int live = 0;
            double r2 = radius > 0.0 ? radius * radius : double.MaxValue;

            for (int i = 0; i < personnelIds.Count; i++)
            {
                CharacterInfo info;
                if (!TryGetCharacter(personnelIds[i], out info)) continue;
                if (!info.IsLiveStaff) continue;
                if (Vector3D.DistanceSquared(info.Position, point) > r2) continue;
                live++;
            }
            return live;
        }

        /// <summary>
        /// Remove a crew member this mod created, and forget the receipt.
        ///
        /// ONLY OURS. It refuses anything without a receipt, so a bug in
        /// the caller can delete this mod's own NPCs and nothing else -
        /// not a player, not another mod's bot, not a wolf.
        ///
        /// This exists to clear up after the hiring bug: a world that ran
        /// an earlier build can hold hundreds of surplus crew, all of them
        /// on this mod's own books, and they have to be removable without
        /// asking the player to hunt them down with a rifle.
        /// </summary>
        public static bool RemoveStaffCharacter(long characterEntityId)
        {
            if (characterEntityId == 0L) return false;
            if (!IsModSpawnedCharacter(characterEntityId)) return false;

            bool removed = RemoveGrid(characterEntityId);
            ForgetSpawnedCharacter(characterEntityId);
            return removed;
        }

        /// <summary>
        /// How many of the given personnel are still alive and within range
        /// of a point. This is the witness count.
        ///
        /// Counted rather than merely tested for existence: one bystander
        /// and a full shift floor are different situations, and the crime
        /// model is allowed to care.
        /// </summary>
        public static int CountPersonnelNear(List<long> personnelIds, Vector3D point,
                                             double radius)
        {
            if (personnelIds == null || personnelIds.Count == 0) return 0;

            int seen = 0;
            try
            {
                double r2 = radius * radius;
                for (int i = 0; i < personnelIds.Count; i++)
                {
                    IMyEntity ent;
                    if (!MyAPIGateway.Entities.TryGetEntityById(personnelIds[i], out ent)) continue;
                    if (ent == null || ent.MarkedForClose) continue;

                    if (Vector3D.DistanceSquared(ent.GetPosition(), point) <= r2) seen++;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "CountPersonnelNear failed: " + e.Message);
            }
            return seen;
        }

        // --------------------------------------------------------------
        //  Walking people about
        //
        //  IMyCharacter implements IMyControllableEntity, which exposes
        //  MoveAndRotate - literally the same movement input a player's
        //  keyboard produces. So a bot CAN be walked rather than only
        //  placed, which is the difference between a station that has
        //  people at it and a station that has statues at it.
        //
        //  THE CATCH, and it is not a small one. Vanilla bots run Keen's
        //  own behaviour tree, and that tree feeds MoveAndRotate too,
        //  every frame, from inside the game loop. This mod feeds it on a
        //  keeper tick from outside. Which one wins is not something that
        //  can be established by reading the API surface - it needs a
        //  running game, and this build has not had one.
        //
        //  So none of this is written as though it works. WalkTowards
        //  reports whether the character actually got closer, the director
        //  counts failures, and after enough of them it STOPS and says in
        //  /hope staff that the vanilla behaviour is winning. A feature
        //  that might not work should say so; it should not quietly do
        //  nothing while the documentation claims otherwise.
        // --------------------------------------------------------------

        /// <summary>What core is allowed to know about a character.</summary>
        public static bool TryGetCharacter(long characterEntityId, out CharacterInfo info)
        {
            info = new CharacterInfo();
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(characterEntityId, out ent)) return false;

                var ch = ent as IMyCharacter;
                if (ch == null || ch.MarkedForClose) return false;

                info.EntityId = characterEntityId;
                info.Position = ch.GetPosition();
                info.IsDead = ch.IsDead;
                info.IsBot = ch.IsBot;
                info.IsPlayer = ch.IsPlayer;

                // THE RECEIPT. IsPlayer and IsBot both read the wrong way
                // round for a bot this mod spawned - see
                // CharacterInfo.IsLiveStaff - so the answer that matters
                // is whether we made this one.
                info.IsOurs = IsModSpawnedCharacter(characterEntityId);
                info.Name = ch.DisplayName ?? "";
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TryGetCharacter failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Push a character one keeper tick towards a position, by feeding
        /// it a walk input.
        ///
        /// Returns the distance still to go, or -1 if the character could
        /// not be moved at all. The CALLER compares that against last
        /// tick's distance: this method cannot tell whether it worked,
        /// because the effect of a move input only shows up after the game
        /// has simulated it.
        ///
        /// Within arrivalMetres it stops pushing and only turns to face,
        /// so somebody at their post stands still instead of jittering
        /// against the destination forever.
        /// </summary>
        public static double WalkTowards(long characterEntityId, Vector3D target,
                                         double arrivalMetres, bool run)
        {
            if (!IsServer) return -1.0;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(characterEntityId, out ent)) return -1.0;

                var ch = ent as IMyCharacter;
                if (ch == null || ch.MarkedForClose || ch.IsDead) return -1.0;

                Vector3D here = ch.GetPosition();
                Vector3D toTarget = target - here;
                double distance = toTarget.Length();

                if (distance <= arrivalMetres)
                {
                    // Arrived. Explicitly send a zero input rather than
                    // simply not calling: a stale non-zero input is how a
                    // bot ends up walking into a wall for ten minutes.
                    ch.MoveAndRotate(Vector3.Zero, Vector2.Zero, 0f);
                    return distance;
                }

                var m = ch.WorldMatrix;

                // Strip the component along the character's own up, so a
                // destination slightly below the floor does not read as
                // "walk downwards" - there is no downwards on foot.
                Vector3D flat = Vector3D.Reject(toTarget, m.Up);
                if (flat.LengthSquared() < 0.0001)
                {
                    ch.MoveAndRotate(Vector3.Zero, Vector2.Zero, 0f);
                    return distance;
                }
                flat = Vector3D.Normalize(flat);

                // The move indicator is in the character's own frame:
                // X right, Z BACKWARDS. Forward is negative Z, which is
                // the single easiest sign error to make here.
                double forward = flat.Dot(m.Forward);
                double right = flat.Dot(m.Right);

                var move = new Vector3((float)right, 0f, (float)(-forward));
                if (move.LengthSquared() > 1f) move = Vector3.Normalize(move);
                if (!run) move *= 0.5f;

                // Turn towards the target as well as walking at it, so
                // people face where they are going and, once there, face
                // outwards rather than at the floor.
                float yaw = (float)Math.Atan2(right, forward);
                var rotate = new Vector2(0f, MathHelper.Clamp(yaw * 2f, -1f, 1f));

                ch.MoveAndRotate(move, rotate, 0f);
                return distance;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "WalkTowards failed: " + e.Message);
                return -1.0;
            }
        }

        /// <summary>
        /// Stop a character walking. Called when a person is abandoned or
        /// removed, because a move input persists until it is replaced.
        /// </summary>
        public static bool HaltCharacter(long characterEntityId)
        {
            if (!IsServer) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(characterEntityId, out ent)) return false;

                var ch = ent as IMyCharacter;
                if (ch == null || ch.MarkedForClose) return false;

                ch.MoveAndRotate(Vector3.Zero, Vector2.Zero, 0f);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "HaltCharacter failed: " + e.Message);
                return false;
            }
        }

        // --------------------------------------------------------------
        //  NPC GUNFIRE
        //
        //  Space Engineers has no supported way to make a spawned NPC
        //  shoot. The handheld weapon code runs off the local controller,
        //  and a bot has none, so the ordinary path is wired to nothing.
        //  Keen's own bot behaviour offers exactly one attack verb and it
        //  is the wolf's melee lunge.
        //
        //  This is the path AiEnabled (jturp, workshop 2596208372) has
        //  used in the field for years, read directly from its source
        //  before any of this was written rather than guessed at:
        //
        //    EQUIP through Sandbox.Game.Entities.IMyControllableEntity.
        //      IMyCharacter implements it. CanSwitchToWeapon and
        //      SwitchToWeapon take a MyDefinitionId and do exactly what
        //      the player's weapon wheel does. Note this is the
        //      INTERFACE, not the concrete MyCharacter class - the
        //      concrete class is the whitelist gamble, and a whitelist
        //      rejection does not disable one feature, it fails the whole
        //      mod at load. The interface is what a shipped, subscribed,
        //      working mod uses.
        //
        //    FIRE ourselves. Do not ask the gun. gun.Shoot compiles and
        //    goes nowhere useful for an unconstrolled character. So we
        //    trace the line, apply the ammo definition's own damage, draw
        //    the tracer and play the gun's own sound. The bullet is ours;
        //    everything the player sees, hears and takes is the game's.
        //
        //  Hitscan rather than a travelling projectile is a deliberate
        //  narrowing. AiEnabled simulates real projectiles because it
        //  also handles shields, missiles and lead on fast movers. This
        //  mod shoots people on foot inside 260 m, where flight time is
        //  under a tenth of a second, and a raycast costs a fraction of
        //  what a per-tick projectile pool costs. The honest trade is
        //  stated rather than hidden: our bullets cannot be dodged in
        //  flight, because they have none.
        // --------------------------------------------------------------

        /// <summary>
        /// Give a character a weapon and put it in their hands.
        ///
        /// Takes a list of subtypes best-first and uses the first one the
        /// world actually defines, so a world that has removed a weapon
        /// arms its guards with the next choice instead of with nothing.
        /// Returns the subtype equipped, or empty.
        /// </summary>
        public static string EquipNpcWeapon(long characterEntityId,
                                            IList<string> weaponSubtypes,
                                            int magazines)
        {
            if (!IsServer || weaponSubtypes == null || weaponSubtypes.Count == 0) return "";

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(characterEntityId, out ent)) return "";

                var ch = ent as IMyCharacter;
                if (ch == null || ch.MarkedForClose || ch.IsDead) return "";

                var inventory = ch.GetInventory();
                if (inventory == null) return "";

                var control = ch as Sandbox.Game.Entities.IMyControllableEntity;
                if (control == null) return "";

                for (int i = 0; i < weaponSubtypes.Count; i++)
                {
                    string subtype = weaponSubtypes[i];
                    if (string.IsNullOrEmpty(subtype)) continue;

                    var gunId = new MyDefinitionId(
                        typeof(MyObjectBuilder_PhysicalGunObject), subtype);

                    // Does this world even have it? A removed weapon must
                    // fall through to the next choice, not throw.
                    var itemDef = MyDefinitionManager.Static
                        .GetPhysicalItemDefinition(gunId) as MyWeaponItemDefinition;
                    if (itemDef == null) continue;

                    if (!inventory.ContainItems(1, gunId))
                    {
                        if (!inventory.CanItemsBeAdded(1, gunId)) continue;

                        var gunItem = (MyObjectBuilder_PhysicalGunObject)
                            MyObjectBuilderSerializer.CreateNewObject(gunId);
                        inventory.AddItems(1, gunItem);
                    }

                    // Ammunition, from the weapon's own definition rather
                    // than from a hard-coded table - a modded rifle then
                    // gets its own magazines instead of NATO rounds it
                    // cannot chamber.
                    string ammoSubtype = AmmoSubtypeFor(itemDef);
                    if (!string.IsNullOrEmpty(ammoSubtype) && magazines > 0)
                    {
                        var ammoId = new MyDefinitionId(
                            typeof(MyObjectBuilder_AmmoMagazine), ammoSubtype);

                        var fits = ((MyInventory)inventory).ComputeAmountThatFits(ammoId);
                        int amount = magazines;
                        if (amount > (int)fits) amount = (int)fits;

                        if (amount > 0 && inventory.CanItemsBeAdded(amount, ammoId))
                        {
                            var mag = (MyObjectBuilder_AmmoMagazine)
                                MyObjectBuilderSerializer.CreateNewObject(ammoId);
                            inventory.AddItems(amount, mag);
                        }
                    }

                    if (!control.CanSwitchToWeapon(gunId)) continue;

                    // Somebody sitting down cannot draw. Refuse rather
                    // than producing a character holding a rifle inside a
                    // cockpit mesh.
                    if (ch.Parent is IMyCockpit) return "";

                    control.SwitchToWeapon(gunId);

                    var equipped = ch.EquippedTool
                        as IMyHandheldGunObject<Sandbox.Game.Weapons.MyGunBase>;
                    if (equipped == null) continue;

                    // Without this the gun is held but not live - no ammo
                    // count, no muzzle, no sound.
                    equipped.OnControlAcquired(ch);
                    return subtype;
                }

                return "";
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "EquipNpcWeapon failed: " + e.Message);
                return "";
            }
        }

        /// <summary>
        /// The first magazine subtype a weapon definition accepts, or empty.
        /// </summary>
        private static string AmmoSubtypeFor(MyWeaponItemDefinition itemDef)
        {
            try
            {
                if (itemDef == null) return "";
                var weaponDef = MyDefinitionManager.Static
                    .GetWeaponDefinition(itemDef.WeaponDefinitionId);
                if (weaponDef == null) return "";
                if (weaponDef.AmmoMagazinesId == null ||
                    weaponDef.AmmoMagazinesId.Length == 0) return "";
                return weaponDef.AmmoMagazinesId[0].SubtypeName ?? "";
            }
            catch
            {
                return "";
            }
        }

        /// <summary>
        /// Take the weapon back off somebody. Called when a person is
        /// removed or stands down, because a shopkeeper who drew a pistol
        /// during a robbery should not still be holding it at closing time.
        /// </summary>
        public static bool StowNpcWeapon(long characterEntityId)
        {
            if (!IsServer) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(characterEntityId, out ent)) return false;

                var ch = ent as IMyCharacter;
                if (ch == null || ch.MarkedForClose) return false;

                var gun = ch.EquippedTool
                    as IMyHandheldGunObject<Sandbox.Game.Weapons.MyGunBase>;
                if (gun != null) gun.OnControlReleased();

                var control = ch as Sandbox.Game.Entities.IMyControllableEntity;
                if (control == null) return false;

                control.SwitchToWeapon(null);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "StowNpcWeapon failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// What a shooter's gun currently holds. False when they have no
        /// gun in hand at all.
        /// </summary>
        public static bool NpcWeaponState(long characterEntityId,
                                          out int roundsInMagazine,
                                          out int magazinesLeft,
                                          out float damagePerRound)
        {
            roundsInMagazine = 0;
            magazinesLeft = 0;
            damagePerRound = 0f;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(characterEntityId, out ent)) return false;

                var ch = ent as IMyCharacter;
                if (ch == null || ch.MarkedForClose || ch.IsDead) return false;

                var gun = ch.EquippedTool
                    as IMyHandheldGunObject<Sandbox.Game.Weapons.MyGunBase>;
                if (gun == null) return false;

                var gunBase = gun.GunBase;
                if (gunBase == null) return false;

                roundsInMagazine = gunBase.CurrentAmmo;

                var ammoDef = gunBase.CurrentAmmoDefinition as MyProjectileAmmoDefinition;
                if (ammoDef != null) damagePerRound = ammoDef.ProjectileHealthDamage;

                // Magazines are counted out of the inventory rather than
                // tracked in our own state, so a player who loots a dead
                // guard actually takes their reloads away.
                var inventory = ch.GetInventory();
                if (inventory != null)
                {
                    var magId = gunBase.CurrentAmmoMagazineId;
                    if (!magId.TypeId.IsNull)
                        magazinesLeft = (int)inventory.GetItemAmount(magId);
                }

                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "NpcWeaponState failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// The nearest door somebody could go through, and where it is.
        ///
        /// Returns the door's entity id, or 0 when there is nothing to head
        /// for - which is a real outcome, not an error: plenty of sites are
        /// a pad and a cargo rack with no door on them at all, and the
        /// send-off has to read correctly when there is nowhere to storm off
        /// to. The caller walks them off and skips the shutting.
        ///
        /// Only doors that WORK are offered. A door with no power is not a
        /// door somebody walks through, and picking one would have a
        /// dockhand jog into a wall.
        /// </summary>
        public static long NearestDoor(Vector3D near, double radius, out Vector3D at)
        {
            at = Vector3D.Zero;
            if (!IsServer) return 0L;
            if (!near.IsValid() || radius <= 0.0) return 0L;

            try
            {
                var sphere = new BoundingSphereD(near, radius);
                var hits = MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere);
                if (hits == null) return 0L;

                long best = 0L;
                double bestDistance = double.MaxValue;

                for (int i = 0; i < hits.Count; i++)
                {
                    var grid = hits[i] as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;

                    var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                    if (sys == null) continue;

                    var doors = new List<IMyDoor>();
                    sys.GetBlocksOfType(doors);

                    for (int d = 0; d < doors.Count; d++)
                    {
                        var door = doors[d];
                        if (door == null || door.MarkedForClose) continue;
                        if (!door.IsFunctional || !door.IsWorking) continue;

                        Vector3D where = door.GetPosition();
                        if (!where.IsValid()) continue;

                        double distance = Vector3D.Distance(where, near);
                        if (distance > radius || distance >= bestDistance) continue;

                        bestDistance = distance;
                        best = door.EntityId;
                        at = where;
                    }
                }

                return best;
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "NearestDoor failed: " + ex.Message);
                at = Vector3D.Zero;
                return 0L;
            }
        }

        /// <summary>
        /// Shut a door.
        ///
        /// CloseDoor rather than a toggle, and deliberately: a toggle on a
        /// door that was already shut opens it, so a dockhand going inside
        /// would hold the door for the person he was getting away from.
        ///
        /// It does not force one that is not working, and it never touches
        /// a door somebody is standing in - the game's own Close handles
        /// that, and overriding it would crush people in doorways.
        /// </summary>
        public static bool CloseDoor(long doorEntityId)
        {
            if (!IsServer || doorEntityId == 0L) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(doorEntityId, out ent)) return false;

                var door = ent as IMyDoor;
                if (door == null || door.MarkedForClose) return false;
                if (!door.IsFunctional || !door.IsWorking) return false;
                if (door.Status == Sandbox.ModAPI.Ingame.DoorStatus.Closed ||
                    door.Status == Sandbox.ModAPI.Ingame.DoorStatus.Closing)
                    return true;

                door.CloseDoor();
                return true;
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, "CloseDoor failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Put a fresh magazine in.
        ///
        /// This is not bookkeeping - it is the game's own reload, pulling a
        /// magazine out of the character's inventory into the gun. Without
        /// it the gunnery brain counts down through magazines it believes
        /// it has while the actual weapon sits on zero for ever, and every
        /// armed NPC in the world fires exactly one magazine and then
        /// stands there. Found by asking what refills CurrentAmmo, and the
        /// answer was nothing.
        /// </summary>
        public static bool NpcReloadWeapon(long characterEntityId)
        {
            if (!IsServer) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(characterEntityId, out ent)) return false;

                var ch = ent as IMyCharacter;
                if (ch == null || ch.MarkedForClose || ch.IsDead) return false;

                var gun = ch.EquippedTool
                    as IMyHandheldGunObject<Sandbox.Game.Weapons.MyGunBase>;
                if (gun == null) return false;
                if (gun.IsReloading) return true;
                if (!gun.NeedsReload) return true;

                return gun.Reload();
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "NpcReloadWeapon failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Point a character's aim at a world position.
        ///
        /// AimedPoint is settable on the ModAPI interface, which is the
        /// one piece of this that Keen handed over willingly. It moves the
        /// head and the held weapon, so a guard tracking a player looks
        /// like a guard tracking a player before anybody fires.
        /// </summary>
        public static bool NpcAimAt(long characterEntityId, Vector3D target)
        {
            if (!IsServer) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(characterEntityId, out ent)) return false;

                var ch = ent as IMyCharacter;
                if (ch == null || ch.MarkedForClose || ch.IsDead) return false;
                if (!target.IsValid()) return false;

                ch.AimedPoint = target;
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "NpcAimAt failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Where a character's shots leave from.
        ///
        /// Falls back to a shoulder offset when the gun cannot report a
        /// muzzle, which is the normal case on a dedicated server -
        /// GetMuzzleWorldPosition returns a zero vector there, and a shot
        /// traced from the world origin travels several million metres
        /// through everything in its path. Worth the fallback.
        /// </summary>
        public static Vector3D NpcMuzzle(long characterEntityId)
        {
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(characterEntityId, out ent))
                    return Vector3D.Zero;

                var ch = ent as IMyCharacter;
                if (ch == null || ch.MarkedForClose) return Vector3D.Zero;

                Vector3D shoulder = ch.WorldAABB.Center
                                  + Vector3D.Rotate(new Vector3D(0.2, 0.5, -0.6), ch.WorldMatrix);

                var gun = ch.EquippedTool
                    as IMyHandheldGunObject<Sandbox.Game.Weapons.MyGunBase>;
                if (gun == null || gun.GunBase == null) return shoulder;

                Vector3D muzzle = gun.GunBase.GetMuzzleWorldPosition();
                if (!muzzle.IsValid() || muzzle.LengthSquared() < 1.0) return shoulder;

                // Sanity: a muzzle should be on the person holding it. If
                // it is not, the gun is lying and the shoulder is right.
                if (Vector3D.DistanceSquared(muzzle, shoulder) > 100.0) return shoulder;
                return muzzle;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "NpcMuzzle failed: " + e.Message);
                return Vector3D.Zero;
            }
        }

        /// <summary>
        /// Whether a shot from one point to another would arrive.
        ///
        /// The shooter's own body and their own gun are ignored, since
        /// otherwise every NPC discovers it is standing in its own way.
        /// </summary>
        public static bool NpcLineOfSight(long shooterEntityId, long targetEntityId,
                                          Vector3D from, Vector3D to)
        {
            try
            {
                if (!from.IsValid() || !to.IsValid()) return false;

                IHitInfo hit;
                if (!MyAPIGateway.Physics.CastLongRay(from, to, out hit, false)) return true;
                if (hit == null || hit.HitEntity == null) return true;

                long hitId = hit.HitEntity.EntityId;

                // Hitting the TARGET is the definition of a clear shot, not
                // an obstruction. The first version of this returned false
                // in exactly that case, which would have produced guards
                // that track you perfectly and never once open fire - a
                // silent failure with no error anywhere to find it.
                if (targetEntityId != 0L && hitId == targetEntityId) return true;

                // A character standing inside a grid reads as a hit on the
                // grid's subpart rather than on the character, so check what
                // the target is parented to as well.
                if (targetEntityId != 0L)
                {
                    IMyEntity targetEnt;
                    if (MyAPIGateway.Entities.TryGetEntityById(targetEntityId, out targetEnt)
                        && targetEnt != null
                        && hit.HitEntity.GetTopMostParent() == targetEnt.GetTopMostParent())
                        return true;
                }

                if (hitId == shooterEntityId) return true;

                IMyEntity shooterEnt;
                if (MyAPIGateway.Entities.TryGetEntityById(shooterEntityId, out shooterEnt))
                {
                    var shooter = shooterEnt as IMyCharacter;
                    if (shooter != null && shooter.EquippedTool != null &&
                        hitId == shooter.EquippedTool.EntityId) return true;
                }

                // Anything else in the way blocks the shot.
                return false;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "NpcLineOfSight failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Send one round. Returns true if it hit something.
        ///
        /// Damage is the ammo definition's own number scaled by the
        /// caller's factor, so a vanilla rifle round does vanilla rifle
        /// damage and the balancing knob is visible in the config rather
        /// than buried in a constant here.
        /// </summary>
        public static bool NpcFireShot(long shooterEntityId, Vector3D aimPoint,
                                       double damageFactor, out Vector3D hitPoint)
        {
            hitPoint = aimPoint;
            if (!IsServer) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(shooterEntityId, out ent)) return false;

                var ch = ent as IMyCharacter;
                if (ch == null || ch.MarkedForClose || ch.IsDead) return false;
                if (!aimPoint.IsValid()) return false;

                var gun = ch.EquippedTool
                    as IMyHandheldGunObject<Sandbox.Game.Weapons.MyGunBase>;
                if (gun == null || gun.GunBase == null) return false;

                Vector3D muzzle = NpcMuzzle(shooterEntityId);
                if (muzzle == Vector3D.Zero) return false;

                Vector3D line = aimPoint - muzzle;
                double distance = line.Length();
                if (distance < 0.1) return false;
                Vector3D direction = line / distance;

                float damage = 0f;
                var ammoDef = gun.GunBase.CurrentAmmoDefinition as MyProjectileAmmoDefinition;
                if (ammoDef != null) damage = ammoDef.ProjectileHealthDamage;
                if (damage <= 0f) damage = 20f;

                if (damageFactor <= 0.0 || double.IsNaN(damageFactor)) damageFactor = 1.0;
                damage = (float)(damage * damageFactor);

                // Spend the round BEFORE resolving the hit. A shot that
                // costs nothing when it misses is a shot an NPC can take
                // forever, and the magazine is what makes a firefight end.
                gun.GunBase.ConsumeAmmo();

                bool hitSomething = false;
                IHitInfo hit;
                if (MyAPIGateway.Physics.CastLongRay(muzzle, aimPoint, out hit, false)
                    && hit != null && hit.HitEntity != null
                    && hit.HitEntity.EntityId != shooterEntityId)
                {
                    hitPoint = hit.Position;

                    var victim = hit.HitEntity as IMyCharacter;
                    if (victim != null && !victim.IsDead)
                    {
                        victim.DoDamage(damage, MyDamageType.Bullet, true, null, shooterEntityId);
                        hitSomething = true;
                    }
                    else
                    {
                        var grid = hit.HitEntity as IMyCubeGrid;
                        if (grid == null) grid = hit.HitEntity.GetTopMostParent() as IMyCubeGrid;

                        if (grid != null && !grid.MarkedForClose)
                        {
                            var block = grid.GetCubeBlock(grid.WorldToGridInteger(hit.Position));
                            if (block == null)
                            {
                                // Skim off the surface and try again - a
                                // hit exactly on a block face rounds to
                                // the empty cell next door about half the
                                // time, which reads as bullets passing
                                // through armour.
                                Vector3D inside = hit.Position + direction * (grid.GridSize * 0.2);
                                block = grid.GetCubeBlock(grid.WorldToGridInteger(inside));
                            }

                            if (block != null)
                            {
                                float blockDamage = ammoDef != null
                                    ? (float)(ammoDef.ProjectileMassDamage * damageFactor)
                                    : damage;
                                block.DoDamage(blockDamage, MyDamageType.Bullet, true,
                                               null, shooterEntityId);
                                hitSomething = true;
                            }
                        }
                    }
                }

                // The visible half. On a listen server or in single
                // player this draws locally; on a dedicated server the
                // caller broadcasts so that clients draw it too, because
                // damage with no bullets is how a mod earns a bug report
                // that says "I am being shot by nothing".
                DrawShot(ch, muzzle, hitPoint);

                return hitSomething;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "NpcFireShot failed: " + e.Message);
                return false;
            }
        }

        private static readonly MyStringId TracerMaterial =
            MyStringId.GetOrCompute("ProjectileTrailLine");

        /// <summary>
        /// Draw and sound one shot on THIS machine. Does nothing on a
        /// machine with no player at the keyboard, which is every
        /// dedicated server, so it costs nothing where it would be wasted.
        /// </summary>
        public static void DrawShot(IMyCharacter shooter, Vector3D from, Vector3D to)
        {
            try
            {
                if (MyAPIGateway.Session == null || MyAPIGateway.Session.Player == null) return;
                if (!from.IsValid() || !to.IsValid()) return;

                Vector3D line = to - from;
                float length = (float)line.Length();
                if (length < 0.1f) return;

                Vector3D direction = line / length;

                MyTransparentGeometry.AddLineBillboard(
                    TracerMaterial, Color.White.ToVector4(), from,
                    (Vector3)direction, length, 0.02f,
                    VRageRender.MyBillboard.BlendTypeEnum.PostPP);

                if (shooter == null || shooter.Components == null) return;

                var gun = shooter.EquippedTool
                    as IMyHandheldGunObject<Sandbox.Game.Weapons.MyGunBase>;
                if (gun == null || gun.GunBase == null) return;

                var sound = shooter.Components
                    .Get<Sandbox.Game.Components.MyCharacterSoundComponent>();
                if (sound != null) sound.PlayActionSound(gun.GunBase.ShootSound);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "DrawShot failed: " + e.Message);
            }
        }

        /// <summary>
        /// Draw a shot from ids alone, for a client acting on a broadcast.
        /// </summary>
        public static void DrawShotById(long shooterEntityId, Vector3D from, Vector3D to)
        {
            try
            {
                IMyEntity ent;
                IMyCharacter ch = null;
                if (MyAPIGateway.Entities.TryGetEntityById(shooterEntityId, out ent))
                    ch = ent as IMyCharacter;

                DrawShot(ch, from, to);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "DrawShotById failed: " + e.Message);
            }
        }

        /// <summary>
        /// Sit a character in a grid's cockpit.
        ///
        /// Worth being exact about what this is for, because the name
        /// oversells it: this mod's cruise and drive keepers already fly
        /// and drive grids with no control block at all. A seated pilot
        /// adds a person in the chair - somebody to see through the
        /// canopy, somebody who can be shot, somebody whose death means
        /// something. It does not add flight capability that was missing.
        ///
        /// Prefers an unoccupied cockpit on the grid itself, and refuses
        /// rather than evicting anyone already sitting there.
        /// </summary>
        public static bool SeatPilot(long gridEntityId, long characterEntityId)
        {
            if (!IsServer) return false;

            try
            {
                IMyEntity gridEnt, charEnt;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out gridEnt)) return false;
                if (!MyAPIGateway.Entities.TryGetEntityById(characterEntityId, out charEnt)) return false;

                var grid = gridEnt as IMyCubeGrid;
                var ch = charEnt as IMyCharacter;
                if (grid == null || grid.MarkedForClose) return false;
                if (ch == null || ch.MarkedForClose || ch.IsDead) return false;

                var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                if (sys == null) return false;

                var seats = new List<IMyCockpit>();
                sys.GetBlocksOfType(seats);

                for (int i = 0; i < seats.Count; i++)
                {
                    var seat = seats[i];
                    if (seat == null || seat.MarkedForClose || !seat.IsFunctional) continue;

                    // Never evict. A player sitting in a seat this mod
                    // decided to crew would be an appalling surprise.
                    if (seat.Pilot != null) continue;

                    seat.AttachPilot(ch);
                    return true;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "SeatPilot failed: " + e.Message);
            }
            return false;
        }

        /// <summary>Whether a bot agent of this subtype exists in this world.</summary>
        public static bool AgentExists(string agentSubtype)
        {
            AgentKind kind;
            return TryGetAgent(agentSubtype, out kind);
        }

        /// <summary>
        /// What KIND of bot definition an agent is, which decides whether
        /// this mod can spawn it at all.
        ///
        /// This distinction cost a release. MyVisualScriptLogicProvider's
        /// SpawnBot - the only bot-spawning call a mod is allowed to make -
        /// hardcodes MyObjectBuilder_AnimalBot when it looks the definition
        /// up, and the lookup is a strict dictionary hit. So it can spawn
        /// wolves and spiders and NOTHING ELSE. Not our humanoids, and not
        /// even the vanilla Astronaut.
        ///
        /// The humanoid-capable call is MyAIComponent.SpawnNewBot, which
        /// takes the definition directly - and Sandbox.Game.AI is not on the
        /// mod whitelist, so we cannot reach it.
        /// </summary>
        public enum AgentKind { Missing = 0, Animal, Humanoid, Other }

        /// <summary>
        /// Find a bot definition by subtype, whatever type it was declared
        /// as, and report which kind it is.
        ///
        /// Deliberately a scan rather than a MyDefinitionId lookup. The old
        /// version guessed MyObjectBuilder_BotDefinition as the type, which
        /// is the BASE class and matches nothing - so it answered "no" for
        /// every agent in the game including vanilla, and printed a "No
        /// definition ... Maybe a mistake in XML?" line into the log each
        /// time it asked. Scanning costs one pass, is cached, and cannot be
        /// wrong about a type it never has to name.
        /// </summary>
        public static bool TryGetAgent(string agentSubtype, out AgentKind kind)
        {
            kind = AgentKind.Missing;
            if (string.IsNullOrEmpty(agentSubtype)) return false;

            AgentKind cached;
            if (_agentKinds.TryGetValue(agentSubtype, out cached))
            {
                kind = cached;
                return cached != AgentKind.Missing;
            }

            try
            {
                var all = MyDefinitionManager.Static.GetAllDefinitions();
                foreach (var d in all)
                {
                    var bot = d as MyBotDefinition;
                    if (bot == null) continue;
                    if (!string.Equals(bot.Id.SubtypeName, agentSubtype, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string type = bot.Id.TypeId.ToString();
                    if (type.IndexOf("AnimalBot", StringComparison.OrdinalIgnoreCase) >= 0)
                        kind = AgentKind.Animal;
                    else if (type.IndexOf("HumanoidBot", StringComparison.OrdinalIgnoreCase) >= 0)
                        kind = AgentKind.Humanoid;
                    else
                        kind = AgentKind.Other;
                    break;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TryGetAgent('" + agentSubtype + "') failed: " + e.Message);
            }

            _agentKinds[agentSubtype] = kind;
            return kind != AgentKind.Missing;
        }

        /// <summary>
        /// Whether SpawnPersonnel can actually create this agent, as opposed
        /// to merely finding its definition. Only animal-typed bots qualify;
        /// see TryGetAgent for why.
        /// </summary>
        public static bool AgentSpawnable(string agentSubtype)
        {
            AgentKind kind;
            return TryGetAgent(agentSubtype, out kind) && kind == AgentKind.Animal;
        }

        private static readonly Dictionary<string, AgentKind> _agentKinds =
            new Dictionary<string, AgentKind>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Whether a prefab of this name exists in this world at all.</summary>
        public static bool PrefabExists(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return false;

            bool cached;
            if (_prefabExists.TryGetValue(prefabName, out cached)) return cached;

            bool found = false;
            try
            {
                // Deliberately NOT touching CubeGrids: existence is a
                // dictionary lookup, and reading the grids would pull the
                // whole .sbc off disk to answer a question that does not
                // need it.
                found = MyDefinitionManager.Static.GetPrefabDefinition(prefabName) != null;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "PrefabExists('" + prefabName + "') failed: " + e.Message);
                found = true;   // assume present rather than mute content on a wobble
            }

            _prefabExists[prefabName] = found;
            return found;
        }

        private static readonly Dictionary<string, bool> _prefabExists =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        /// <summary>What a discovery pass learned about one prefab.</summary>
        public struct PrefabFacts
        {
            public string Name;
            public double Radius;
            public int BlockCount;
            public bool HasStore;
            public bool CanNavigate;
            public bool IsStatic;

            /// <summary>
            /// The definition came from a mod rather than the base game.
            ///
            /// This is the field automatic adoption turns on, and the
            /// reason it can be automatic at all. The shipped rules already
            /// name the vanilla hulls that belong on them, chosen one at a
            /// time; adopting the rest of vanilla as well would bury those
            /// decisions under every hull Keen ships. A mod's prefabs have
            /// had no such pass, and the player who installed the ship pack
            /// is expecting to see its ships.
            /// </summary>
            public bool IsModded;

            /// <summary>Which mod, for the log line. Empty for base game.</summary>
            public string ModName;

            /// <summary>
            /// Fraction of thrust still effective at full atmosphere, by the
            /// same measure as PrefabAtmosphericFraction. 1.0 when the hull
            /// has no thrusters at all, which is the right answer for a
            /// station and harmless for anything else.
            /// </summary>
            public double AtmosphericFraction;

            /// <summary>Carries a turret or a fixed gun.</summary>
            public bool HasWeapons;

            /// <summary>Carries a cargo container, so it can be robbed.</summary>
            public bool HasCargo;

            /// <summary>Carries a seat somebody could be sitting in.</summary>
            public bool HasSeat;

            /// <summary>
            /// How many DIFFERENT block subtypes the prefab uses.
            ///
            /// This is what tells a ship from a display rack, and it exists
            /// because a live world adopted Symm-InvCorner,
            /// Symm-InvHalfSlope and Symm-IonThruster onto an encounter
            /// rule. A block mod ships one demo grid per block - a wall of
            /// forty identical corner blocks, named after the block - and
            /// every count-based filter waves those through, because forty
            /// blocks is forty blocks.
            ///
            /// Variety separates them cleanly. Measured across every prefab
            /// the game ships with thirty blocks or more, the LEAST varied
            /// is Container_MK-13 at fourteen subtypes, and the next is
            /// nineteen. A demo rack is one, sometimes two.
            /// </summary>
            public int BlockVariety;
        }

        /// <summary>
        /// Everything a rule needs in order to decide whether a prefab it
        /// has never heard of is suitable for it.
        ///
        /// The expensive one: it reads the prefab's grids, which pulls the
        /// .sbc off disk the first time. Cached, and callers cap how many
        /// they ask about.
        /// </summary>
        public static bool TryGetPrefabFacts(string prefabName, out PrefabFacts facts)
        {
            facts = default(PrefabFacts);
            facts.Name = prefabName;
            if (string.IsNullOrEmpty(prefabName)) return false;

            PrefabFacts cached;
            if (_prefabFacts.TryGetValue(prefabName, out cached)) { facts = cached; return true; }

            try
            {
                var def = MyDefinitionManager.Static.GetPrefabDefinition(prefabName);
                if (def == null || def.CubeGrids == null) return false;

                facts.Radius = def.BoundingSphere.Radius;

                // Where the definition came from. Wrapped on its own because
                // Context is a field that has been null on malformed
                // definitions before, and a null here would cost us the
                // whole prefab rather than one boolean.
                try
                {
                    var ctx = def.Context;
                    if (ctx != null)
                    {
                        facts.IsModded = !ctx.IsBaseGame;
                        facts.ModName = ctx.ModName ?? "";
                    }
                }
                catch { facts.IsModded = false; facts.ModName = ""; }

                double thrustTotal = 0.0, thrustEffective = 0.0;

                // Distinct block subtypes, across every grid in the prefab.
                // A HashSet rather than a running count because the same
                // subtype recurs thousands of times in a big hull and the
                // question is how many KINDS there are.
                var kinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                for (int g = 0; g < def.CubeGrids.Length; g++)
                {
                    var grid = def.CubeGrids[g];
                    if (grid == null || grid.CubeBlocks == null) continue;

                    facts.BlockCount += grid.CubeBlocks.Count;
                    if (grid.IsStatic) facts.IsStatic = true;

                    for (int b = 0; b < grid.CubeBlocks.Count; b++)
                    {
                        var ob = grid.CubeBlocks[b];

                        // TypeId as well as SubtypeName: two different blocks
                        // can share a subtype name, and counting them as one
                        // kind would make a varied hull look like a rack.
                        if (ob != null)
                            kinds.Add(ob.TypeId.ToString() + "/" + (ob.SubtypeName ?? ""));
                        if (ob is MyObjectBuilder_StoreBlock) facts.HasStore = true;
                        else if (ob is MyObjectBuilder_RemoteControl) facts.CanNavigate = true;
                        else if (ob is MyObjectBuilder_FlightMovementBlock) facts.CanNavigate = true;
                        else if (ob is MyObjectBuilder_CargoContainer) facts.HasCargo = true;
                        else if (ob is MyObjectBuilder_Cockpit) facts.HasSeat = true;
                        else if (ob is MyObjectBuilder_ConveyorSorter) { /* WeaponCore guns */ }

                        if (ob is MyObjectBuilder_UserControllableGun) facts.HasWeapons = true;

                        // Thrust, weighted the same way PrefabAtmosphericFraction
                        // weights it, so a discovered hull is judged against
                        // MinAtmosphericThrustFraction by the identical number
                        // the gate will use on it a moment later.
                        var thrust = ob as MyObjectBuilder_Thrust;
                        if (thrust != null)
                        {
                            MyCubeBlockDefinition blockDef;
                            var id = new MyDefinitionId(typeof(MyObjectBuilder_Thrust),
                                                        thrust.SubtypeName);
                            if (MyDefinitionManager.Static.TryGetCubeBlockDefinition(id, out blockDef))
                            {
                                var td = blockDef as MyThrustDefinition;
                                if (td != null && td.ForceMagnitude > 0.0)
                                {
                                    thrustTotal += td.ForceMagnitude;
                                    thrustEffective += td.ForceMagnitude *
                                                       td.EffectivenessAtMaxInfluence;
                                }
                            }
                        }
                    }
                }

                facts.AtmosphericFraction = thrustTotal <= 0.0
                    ? 1.0
                    : thrustEffective / thrustTotal;

                facts.BlockVariety = kinds.Count;

                _prefabFacts[prefabName] = facts;
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TryGetPrefabFacts('" + prefabName + "') failed: " + e.Message);
                return false;
            }
        }

        private static readonly Dictionary<string, PrefabFacts> _prefabFacts =
            new Dictionary<string, PrefabFacts>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Walk this world's prefab definitions and report the ones matching
        /// a name pattern, with their facts.
        ///
        /// This is what lets an installed ship pack turn up in the spawn
        /// pool without the config naming every hull in it by hand - and
        /// because the RULE owns the faction, anything adopted this way
        /// inherits the whole economy and crime system for free.
        /// </summary>
        public static List<PrefabFacts> DiscoverPrefabs(string pattern, int cap,
                                                        out int examined, out int total)
        {
            var found = new List<PrefabFacts>();
            examined = 0;
            total = 0;

            try
            {
                var all = GetPrefabNames(null);
                total = all.Count;
                if (cap <= 0) cap = 200;

                for (int i = 0; i < all.Count && found.Count < cap; i++)
                {
                    if (!MatchesPattern(all[i], pattern)) continue;
                    examined++;

                    PrefabFacts f;
                    if (TryGetPrefabFacts(all[i], out f)) found.Add(f);
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "DiscoverPrefabs failed: " + e.Message);
            }
            return found;
        }

        /// <summary>
        /// Substring match, or a wildcard one when the pattern contains *.
        /// "MES_" matches anything containing it; "*Freighter*" the same;
        /// "RE*Station" anchors both ends. Real globbing would be nicer and
        /// is not worth a regex engine inside a session component.
        /// </summary>
        public static bool MatchesPattern(string name, string pattern)
        {
            // The logic itself is pure string work and lives in
            // EncounterConfig.cs so a harness can reach it. This forwarder
            // stays because it is a probed public surface and because
            // "where does pattern matching live" should have one answer
            // from the caller's point of view.
            return PrefabDiscovery.Matches(name, pattern);
        }

        // --------------------------------------------------------------
        //  Items this world has that the catalogue never heard of
        //
        //  The catalogue is generated from the base game's own definition
        //  files, which makes it coherent and makes it blind: an ore mod
        //  like Better Stone adds resources nobody can sell, because no
        //  profile lists them and no price exists for them. The player
        //  mines something the whole economy refuses to acknowledge.
        //
        //  So the item set is discovered the same way the prefab set is.
        // --------------------------------------------------------------

        /// <summary>One tradeable item as this world actually defines it.</summary>
        public struct ItemFacts
        {
            /// <summary>Type/Subtype, as the rest of the mod spells items.</summary>
            public string Item;

            /// <summary>Ore, Ingot, Component, AmmoMagazine, PhysicalGunObject...</summary>
            public string Category;

            /// <summary>The game's own price, or 0 when the definition sets none.</summary>
            public int MinimalPrice;

            public float Volume;
            public float Mass;
            public bool CanOrder;
            public bool CanOffer;
            public bool IsOre;
            public bool IsIngot;
        }

        /// <summary>
        /// Every physical item this world defines, base game and mods
        /// alike. Cheap - these are already-loaded definitions, not lazy
        /// prefab grids - so it does not need a cap the way DiscoverPrefabs
        /// does.
        /// </summary>
        public static List<ItemFacts> DiscoverItems()
        {
            var found = new List<ItemFacts>();
            try
            {
                var defs = MyDefinitionManager.Static.GetPhysicalItemDefinitions();
                if (defs.Count == 0) return found;

                for (int i = 0; i < defs.Count; i++)
                {
                    var d = defs[i];
                    if (d == null) continue;
                    if (!d.Public) continue;

                    string type = d.Id.TypeId.ToString().Replace("MyObjectBuilder_", "");
                    string sub = d.Id.SubtypeName;
                    if (string.IsNullOrEmpty(sub)) continue;

                    found.Add(new ItemFacts
                    {
                        Item = type + "/" + sub,
                        Category = type,
                        MinimalPrice = d.MinimalPricePerUnit,
                        Volume = d.Volume,
                        Mass = d.Mass,
                        CanOrder = d.CanPlayerOrder,
                        CanOffer = d.CanPlayerOffer,
                        IsOre = d.IsOre,
                        IsIngot = d.IsIngot
                    });
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "DiscoverItems failed: " + e.Message);
            }
            return found;
        }

        /// <summary>One recipe, reduced to what it costs and what it makes.</summary>
        public struct RecipeFacts
        {
            /// <summary>Type/Subtype -> amount consumed.</summary>
            public Dictionary<string, double> Inputs;

            /// <summary>Type/Subtype -> amount produced.</summary>
            public Dictionary<string, double> Outputs;
        }

        /// <summary>
        /// Every recipe in this world, base game and mods alike.
        ///
        /// This is what makes a modded ore priceable rather than guessable.
        /// Better Stone - which a large share of players run - adds ores
        /// that are MIXTURES: Kamacite yields iron, nickel and cobalt;
        /// Electrum yields gold and silver. What such a thing is worth is
        /// not a matter of opinion, it is the value of the metals that come
        /// out of it, and the refinery definition says exactly what those
        /// are.
        ///
        /// So the same principle the base catalogue was built on extends to
        /// content that did not exist when it was generated: price the ore
        /// from what it refines into, at prices already established.
        /// </summary>
        public static List<RecipeFacts> GetRecipes()
        {
            var list = new List<RecipeFacts>();
            try
            {
                var blueprints = MyDefinitionManager.Static.GetBlueprintDefinitions();

                foreach (var bp in blueprints)
                {
                    if (bp == null || bp.Prerequisites == null || bp.Results == null) continue;
                    if (bp.Prerequisites.Length == 0 || bp.Results.Length == 0) continue;

                    var r = new RecipeFacts
                    {
                        Inputs = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase),
                        Outputs = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                    };

                    for (int i = 0; i < bp.Prerequisites.Length; i++)
                        Accumulate(r.Inputs, bp.Prerequisites[i]);

                    for (int i = 0; i < bp.Results.Length; i++)
                        Accumulate(r.Outputs, bp.Results[i]);

                    if (r.Inputs.Count == 0 || r.Outputs.Count == 0) continue;
                    list.Add(r);
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "GetRecipes failed: " + e.Message);
            }
            return list;
        }

        private static void Accumulate(Dictionary<string, double> into,
                                       MyBlueprintDefinitionBase.Item item)
        {
            if (item.Id.TypeId.IsNull) return;

            string key = item.Id.TypeId.ToString().Replace("MyObjectBuilder_", "") +
                         "/" + item.Id.SubtypeName;

            double have;
            into.TryGetValue(key, out have);
            into[key] = have + (double)item.Amount;
        }

        /// <summary>
        /// Whether an item id resolves in this world. Used to mute profile
        /// lines for things a mod removed or renamed, rather than leaving a
        /// station advertising goods that cannot exist.
        /// </summary>
        public static bool ItemExists(string item)
        {
            if (string.IsNullOrEmpty(item)) return false;

            bool cached;
            if (_itemExists.TryGetValue(item, out cached)) return cached;

            bool found = false;
            try
            {
                MyDefinitionId id;
                if (TryResolveItem(item, out id))
                    found = MyDefinitionManager.Static.GetPhysicalItemDefinition(id) != null;
            }
            catch
            {
                found = true;    // a wobble should not mute the whole shop
            }

            _itemExists[item] = found;
            return found;
        }

        private static readonly Dictionary<string, bool> _itemExists =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public static List<string> GetSpawnGroupNames()
        {
            var names = new List<string>();
            try
            {
                var defs = MyDefinitionManager.Static.GetDefinitionsOfType<MySpawnGroupDefinition>();
                foreach (var d in defs)
                {
                    if (d == null || d.Id.SubtypeName == null) continue;
                    names.Add(d.Id.SubtypeName);
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "GetSpawnGroupNames failed: " + e.Message);
            }
            return names;
        }

        /// <summary>
        /// Every spawn group in the world, with its DESCRIPTION.
        ///
        /// The description is why this exists. Content packs written for
        /// other spawning frameworks declare themselves in a tag block in
        /// that field - it is ordinary vanilla definition data, readable by
        /// anybody, and it is how this mod can host a pack's content
        /// without the framework it was written for. MesImport does the
        /// interpreting; this only fetches.
        /// </summary>
        public static List<SpawnGroupInfo> GetSpawnGroupDetails()
        {
            var groups = new List<SpawnGroupInfo>();
            try
            {
                var defs = MyDefinitionManager.Static.GetDefinitionsOfType<MySpawnGroupDefinition>();
                foreach (var d in defs)
                {
                    if (d == null || d.Id.SubtypeName == null) continue;

                    double fastest = 0.0;
                    if (d.Prefabs != null)
                    {
                        for (int i = 0; i < d.Prefabs.Count; i++)
                        {
                            // SpawnGroupPrefab is a STRUCT here, so there
                            // is nothing to null-check - reading Speed
                            // straight off it is the whole operation.
                            if (d.Prefabs[i].Speed > fastest) fastest = d.Prefabs[i].Speed;
                        }
                    }

                    // The Behaviour field is per-prefab. A group's ships
                    // normally share one, so the first non-empty is the
                    // group's intent and a second one would be a detail
                    // this mod has nothing to do with anyway.
                    string behaviour = "";
                    if (d.Prefabs != null)
                    {
                        for (int i = 0; i < d.Prefabs.Count; i++)
                        {
                            if (string.IsNullOrEmpty(d.Prefabs[i].Behaviour)) continue;
                            behaviour = d.Prefabs[i].Behaviour;
                            break;
                        }
                    }

                    groups.Add(new SpawnGroupInfo
                    {
                        Subtype = d.Id.SubtypeName,
                        Description = d.DescriptionText ?? "",
                        Frequency = d.Frequency,
                        IsPirate = d.IsPirate,
                        Speed = fastest,
                        Behaviour = behaviour
                    });
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "GetSpawnGroupDetails failed: " + e.Message);
            }
            return groups;
        }

        /// <summary>
        /// Every definition in the world carrying a content-pack profile.
        ///
        /// TYPE-AGNOSTIC ON PURPOSE. Packs store these as whatever
        /// definition class was convenient - RivalAI profiles ride on
        /// inventory component definitions, which have nothing to do with
        /// inventories - so asking for a particular class would find some
        /// packs and miss others. Scanning every definition for the marker
        /// finds all of them and cannot be broken by a pack author picking
        /// a different carrier.
        /// </summary>
        public static List<BehaviourProfile> GetBehaviourProfiles()
        {
            var found = new List<BehaviourProfile>();
            try
            {
                var all = MyDefinitionManager.Static.GetAllDefinitions();
                foreach (var d in all)
                {
                    if (d == null || d.Id.SubtypeName == null) continue;

                    string desc = d.DescriptionText;
                    if (string.IsNullOrEmpty(desc)) continue;
                    if (desc.IndexOf("RivalAI", StringComparison.OrdinalIgnoreCase) < 0) continue;

                    found.Add(new BehaviourProfile
                    {
                        Subtype = d.Id.SubtypeName,
                        Description = desc
                    });
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetBehaviourProfiles failed: " + e.Message);
            }
            return found;
        }

        /// <summary>Prefab subtypes inside a spawn group, in definition order.</summary>
        public static List<string> GetPrefabsInGroup(string spawnGroupName)
        {
            var prefabs = new List<string>();
            try
            {
                var defs = MyDefinitionManager.Static.GetDefinitionsOfType<MySpawnGroupDefinition>();
                foreach (var d in defs)
                {
                    if (d == null || d.Id.SubtypeName != spawnGroupName) continue;
                    if (d.Prefabs == null) break;
                    foreach (var pr in d.Prefabs)
                    {
                        // SpawnGroupPrefab is a STRUCT, not a class. No null check.
                        if (!string.IsNullOrEmpty(pr.SubtypeId))
                            prefabs.Add(pr.SubtypeId);
                    }
                    break;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "GetPrefabsInGroup failed: " + e.Message);
            }
            return prefabs;
        }

        // --------------------------------------------------------------
        //  Spawning - server only, always
        // --------------------------------------------------------------

        /// <summary>
        /// Spawns a prefab. ASYNCHRONOUS - the result list is not populated when
        /// the call returns, which is why IMyPrefabManager.SpawnPrefab takes an
        /// Action callback at all. onComplete fires once the grids exist.
        ///
        /// Returns false only if the request could not be issued. A false return
        /// means onComplete will never fire.
        /// </summary>
        public static bool SpawnPrefabAsync(SpawnRequest req, Action<SpawnResult> onComplete)
        {
            if (!IsServer)
            {
                if (onComplete != null) onComplete(SpawnResult.Failed("spawn attempted on client"));
                return false;
            }

            if (string.IsNullOrEmpty(req.PrefabName))
            {
                if (onComplete != null) onComplete(SpawnResult.Failed("no prefab name"));
                return false;
            }

            try
            {
                var forward = req.Forward;
                var up = req.Up;
                if (forward.LengthSquared() < 0.001) forward = Vector3D.Forward;
                if (up.LengthSquared() < 0.001) up = Vector3D.Up;
                forward = Vector3D.Normalize(forward);
                up = Vector3D.Normalize(Vector3D.Reject(up, forward));

                var spawned = new List<IMyCubeGrid>();
                var position = req.Position;
                var prefabName = req.PrefabName;
                bool makeStatic = req.SpawnStatic;
                bool fired = false;

                Action done = () =>
                {
                    if (fired) return;      // guard against double invocation
                    fired = true;
                    try
                    {
                        if (spawned.Count == 0)
                        {
                            if (onComplete != null)
                                onComplete(SpawnResult.Failed("callback fired with zero grids - prefab '" + prefabName + "' may not exist"));
                            return;
                        }

                        if (makeStatic) ConvertToStatic(spawned);

                        var ids = new long[spawned.Count];
                        for (int i = 0; i < spawned.Count; i++) ids[i] = spawned[i].EntityId;

                        Log(LogLevel.Info, string.Format("Spawned '{0}' x{1} at {2:F0}",
                            prefabName, ids.Length, position));

                        if (onComplete != null)
                            onComplete(new SpawnResult
                            {
                                Success = true,
                                GridEntityIds = ids,
                                ActualPosition = position
                            });
                    }
                    catch (Exception ex)
                    {
                        Log(LogLevel.Error, "Spawn callback threw: " + ex.Message);
                    }
                };

                // UseOnlyWorldMatrix means "the up and forward I am handing
                // you are the HULL'S, not the .sbc author's".
                //
                // Without it, MyPrefabManager.CreateGridsFromPrefab multiplies
                // each grid's baked PositionAndOrientation ON TOP of the
                // matrix built from our up and forward - and that baked matrix
                // is whatever rotation the prefab happened to have in the
                // world it was cut out of. Every vanilla Economy station
                // carries Up="-1,0,0", a ninety degree roll, so every station
                // this mod placed landed on its side and drove its flank into
                // the ground. That is the buried-station report.
                //
                // With the flag, the game divides through by the largest
                // grid's matrix first and our up is the hull's up. Keen's own
                // station spawner passes 0x700 - this flag, ReplaceColor and
                // SetAuthorship - for exactly this reason, and GetPrefabDrop
                // measures in the frame this flag selects.
                var options = PlacementOptions;

                // SetNeutralOwner would undo an explicit owner, so it is only
                // applied when nobody was asked for. This is the whole reason
                // faction ownership never worked before v0.10.0.
                if (req.OwnerIdentityId == 0L)
                    options |= SpawningOptions.SetNeutralOwner;

                // SpawnRandomCargo is a verified member of the enum - see
                // API_REFERENCE.txt. Off unless a rule asks, so wrecks stay
                // empty and looting one means something.
                if (req.RandomizeCargo)
                    options |= SpawningOptions.SpawnRandomCargo;

                // SpawnStatic is NOT a SpawningOptions flag - verified against
                // the enum in API_REFERENCE.txt. It is applied after the grids
                // exist, in the callback below, via MyCubeGrid.ConvertToStatic.

                MyAPIGateway.PrefabManager.SpawnPrefab(
                    resultList: spawned,
                    prefabName: prefabName,
                    position: position,
                    forward: (Vector3)forward,
                    up: (Vector3)up,
                    initialLinearVelocity: (Vector3)req.LinearVelocity,
                    initialAngularVelocity: Vector3.Zero,
                    beaconName: req.BeaconName,
                    spawningOptions: options,
                    ownerId: req.OwnerIdentityId,
                    updateSync: true,
                    callback: done);

                // Some paths populate synchronously. If so, finish now rather
                // than waiting for a callback that already came and went.
                if (spawned.Count > 0) done();

                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "SpawnPrefabAsync threw: " + e.Message);
                if (onComplete != null) onComplete(SpawnResult.Failed(e.Message));
                return false;
            }
        }

        // --------------------------------------------------------------
        //  Content presence - "is that other mod actually here?"
        //
        //  Two independent questions, answered by two independent mechanisms,
        //  because either one alone gives the wrong answer in a case that
        //  really happens:
        //
        //    IS THE MOD SUBSCRIBED?   MyAPIGateway.Session.Mods, matched on
        //    PublishedFileId. Cheap, exact, available immediately. But a
        //    reuploaded or locally-installed copy has a different id or none
        //    at all, so a "no" here does not prove the content is absent.
        //    It is also why a rule takes a LIST of ids rather than one -
        //    WeaponCore alone ships as 3.0 and a retired 2.4.
        //
        //    IS THE BLOCK LOADED?     a scan of cube block definitions. This
        //    is the question that actually matters for spawning a prefab, and
        //    it is immune to reuploads. But definitions only exist once the
        //    session is up, so this cannot be asked during LoadData.
        //
        //  Scan() is called from the director's BeforeStart, never LoadData.
        // --------------------------------------------------------------

        private static readonly HashSet<ulong> _worldMods = new HashSet<ulong>();
        private static readonly HashSet<string> _blockSubtypes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static bool _contentScanned;

        /// <summary>
        /// False when the block scan could not run. Callers must treat "not
        /// found" as "unknown" while this is false.
        /// </summary>
        public static bool BlockScanAvailable { get; private set; }

        public static bool ContentScanned { get { return _contentScanned; } }
        public static int WorldModCount { get { return _worldMods.Count; } }
        public static int BlockSubtypeCount { get { return _blockSubtypes.Count; } }

        /// <summary>
        /// Populate both tables. Safe to call again; a second call re-scans
        /// rather than throwing, which is what /hope reload wants.
        /// </summary>
        public static void ScanContent()
        {
            _worldMods.Clear();
            _blockSubtypes.Clear();
            BlockScanAvailable = false;

            try
            {
                var mods = MyAPIGateway.Session != null ? MyAPIGateway.Session.Mods : null;
                if (mods != null)
                {
                    for (int i = 0; i < mods.Count; i++)
                    {
                        MyObjectBuilder_Checkpoint.ModItem item = mods[i];
                        if (item.PublishedFileId != 0) _worldMods.Add(item.PublishedFileId);
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "Could not read the world's mod list: " + e.Message);
            }

            // GetDefinitionsOfType, the same accessor GetSpawnGroupNames uses.
            // It returns a ListReader struct, so there is no null to test - the
            // only failure mode that reaches us is an exception.
            try
            {
                var defs = MyDefinitionManager.Static.GetDefinitionsOfType<MyCubeBlockDefinition>();
                foreach (var d in defs)
                {
                    if (d == null) continue;
                    string sub = d.Id.SubtypeName;
                    if (!string.IsNullOrEmpty(sub)) _blockSubtypes.Add(sub);
                }

                // An empty result is not proof that no blocks exist - on a real
                // world it means the scan is broken rather than the world. Say
                // so, and leave the scan marked unavailable so RequiresBlocks
                // stays optimistic instead of silently disabling content.
                if (_blockSubtypes.Count == 0)
                {
                    Log(LogLevel.Warn, "Block definition scan found nothing. Treating it as " +
                                       "unavailable - RequiresBlocks will assume present.");
                }
                else
                {
                    BlockScanAvailable = true;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "Block definition scan unavailable: " + e.Message);
            }

            _contentScanned = true;
            Log(LogLevel.Info, string.Format(
                "Content scan: {0} workshop mod(s), {1} block subtype(s){2}.",
                _worldMods.Count, _blockSubtypes.Count,
                BlockScanAvailable ? "" : " (block scan UNAVAILABLE)"));
        }

        // --------------------------------------------------------------
        //  AERODYNAMIC PHYSICS (workshop 571920453, "SEDrag")
        //
        //  Drag, lift, wind and reentry heat. Popular, and the one other
        //  mod whose model directly contradicts how this one flies things
        //  - see Aero.cs for why, and for the arithmetic.
        //
        //  All of it is OPTIONAL and none of it is a dependency. The
        //  types crossing the boundary are Func delegates inside a
        //  MyTuple, so this mod does not reference a single SEDrag type
        //  and compiles identically whether or not it is installed.
        //
        //  DETECTION IS DELIBERATELY BELT AND BRACES, because each way on
        //  its own is wrong in a case that really happens:
        //
        //    THE WORLD VARIABLE. SEDrag writes "DragSettings" into the
        //    save. Reading it needs no handshake and no cooperation, and
        //    it works for a REUPLOADED copy with a different workshop id.
        //    But it only appears once SEDrag has saved once.
        //
        //    THE WORKSHOP ID. Exact and available immediately, and wrong
        //    the moment somebody runs a reupload or a local copy.
        //
        //    THE HANDSHAKE. Proof, because it hands over working
        //    delegates - but it can be missed if the two mods initialise
        //    in an unlucky order, so it is never the ONLY answer.
        // --------------------------------------------------------------

        private static Func<int, object> _aeroGetSetting;
        private static Func<MyPlanet, Vector3D, IMyEntity, Vector3D> _aeroGetWind;
        private static readonly Action<object> _aeroHandler = OnAeroMessage;
        private static bool _aeroRegistered;
        private static bool _aeroSawVariable;
        private static int _aeroWindFailures;

        /// <summary>The wind API answered at least once.</summary>
        public static bool AeroWindLive { get { return _aeroGetWind != null; } }

        /// <summary>
        /// Ask Aerodynamic Physics to introduce itself.
        ///
        /// Sending is harmless when it is not installed - a mod message on
        /// a channel nobody listens to simply goes nowhere - so this is
        /// called unconditionally rather than gated on detection, which
        /// avoids a chicken-and-egg with the handshake being one of the
        /// ways we detect it.
        /// </summary>
        public static bool AeroAttach()
        {
            if (_aeroRegistered) return true;

            try
            {
                MyAPIUtilities.Static.RegisterMessageHandler(Aero.ModId, _aeroHandler);
                _aeroRegistered = true;

                MyAPIGateway.Utilities.SendModMessage(Aero.ModId, Aero.RequestSettings);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "AeroAttach failed: " + e.Message);
                return false;
            }
        }

        public static void AeroDetach()
        {
            if (!_aeroRegistered) return;

            try { MyAPIUtilities.Static.UnregisterMessageHandler(Aero.ModId, _aeroHandler); }
            catch { }

            _aeroRegistered = false;
            _aeroGetSetting = null;
            _aeroGetWind = null;
        }

        private static void OnAeroMessage(object payload)
        {
            try
            {
                // Our own request, echoed back on the shared channel.
                if (payload is int) return;

                if (!(payload is MyTuple<Func<int, object>,
                                         Func<MyPlanet, Vector3D, IMyEntity, Vector3D>>))
                    return;

                var api = (MyTuple<Func<int, object>,
                                   Func<MyPlanet, Vector3D, IMyEntity, Vector3D>>)payload;

                _aeroGetSetting = api.Item1;
                _aeroGetWind = api.Item2;
                _aeroWindFailures = 0;

                Log(LogLevel.Info, "Aerodynamic Physics answered. Wind is live; " +
                                   "airborne traffic will fly with forces rather than " +
                                   "by having its velocity written.");
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "Aerodynamic Physics handshake failed: " + e.Message);
            }
        }

        /// <summary>
        /// What Aerodynamic Physics is running with, or a not-present
        /// answer. Reads its own saved settings rather than assuming
        /// defaults, because a server that has raised the speed cap has
        /// also moved the speed at which things start to burn.
        /// </summary>
        public static AeroSettings ReadAeroSettings()
        {
            var result = new AeroSettings();

            try
            {
                string xml = null;
                bool gotVariable = MyAPIGateway.Utilities != null &&
                                   MyAPIGateway.Utilities.GetVariable(
                                       Aero.SettingsVariable, out xml) &&
                                   !string.IsNullOrEmpty(xml);

                if (gotVariable) _aeroSawVariable = true;

                result.Present = _aeroSawVariable
                              || _aeroGetWind != null
                              || HasWorkshopMod((ulong)Aero.ModId);

                if (!result.Present || !gotVariable) return result;

                // Parsed by hand rather than deserialized into their type,
                // which this mod does not have and must not gain. Four
                // numbers off an XML blob does not justify a dependency.
                result.SmallShipMaxSpeed =
                    XmlNumber(xml, "SmallShipMaxSpeed", result.SmallShipMaxSpeed);
                result.LargeShipMaxSpeed =
                    XmlNumber(xml, "LargeShipMaxSpeed", result.LargeShipMaxSpeed);
                result.SimulationMaxSpeed =
                    XmlNumber(xml, "SimulationMaxSpeed", result.SimulationMaxSpeed);
                result.ReentryDisabled = XmlFlag(xml, "DisableReEntry", false);
                result.IgnoreStatic = XmlFlag(xml, "IgnoreStatic", false);
                result.Wind = XmlFlag(xml, "SimulateWind", true);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ReadAeroSettings failed: " + e.Message);
            }

            return result;
        }

        private static double XmlNumber(string xml, string tag, double fallback)
        {
            string text = XmlValue(xml, tag);
            double parsed;
            return double.TryParse(text, System.Globalization.NumberStyles.Float,
                                   System.Globalization.CultureInfo.InvariantCulture,
                                   out parsed) ? parsed : fallback;
        }

        private static bool XmlFlag(string xml, string tag, bool fallback)
        {
            string text = XmlValue(xml, tag);
            if (text.Length == 0) return fallback;
            return text.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        private static string XmlValue(string xml, string tag)
        {
            if (string.IsNullOrEmpty(xml) || string.IsNullOrEmpty(tag)) return "";

            string open = "<" + tag + ">";
            int start = xml.IndexOf(open, StringComparison.Ordinal);
            if (start < 0) return "";
            start += open.Length;

            int end = xml.IndexOf("</" + tag + ">", start, StringComparison.Ordinal);
            if (end < 0) return "";

            return xml.Substring(start, end - start).Trim();
        }

        /// <summary>
        /// The wind at a point, or zero.
        ///
        /// Zero is also the honest answer when Aerodynamic Physics is
        /// installed but has not handed over its API, and callers must
        /// not be able to tell the difference - a headwind of zero is a
        /// calm day, which is a state the world is allowed to be in.
        ///
        /// A delegate that throws is retired after a few attempts rather
        /// than called sixty times a second forever. It belongs to
        /// another mod and this one does not get to assume it is well.
        /// </summary>
        public static Vector3D AeroWindAt(Vector3D at)
        {
            var wind = _aeroGetWind;
            if (wind == null || !at.IsValid()) return Vector3D.Zero;

            try
            {
                Vector3D result = wind(null, at, null);
                return result.IsValid() ? result : Vector3D.Zero;
            }
            catch (Exception e)
            {
                if (++_aeroWindFailures >= 5)
                {
                    _aeroGetWind = null;
                    Log(LogLevel.Warn, "Aerodynamic Physics wind threw " +
                                       _aeroWindFailures + " times; not asking again " +
                                       "this session. Traffic flies in still air. " +
                                       "Last error: " + e.Message);
                }
                return Vector3D.Zero;
            }
        }

        /// <summary>
        /// Fly a grid one physics frame by APPLYING A FORCE.
        ///
        /// The whole point, and the one line that matters, is AddForce
        /// rather than an assignment to LinearVelocity. A force is added
        /// to what the world is already doing; an assignment erases it,
        /// and what it would erase is every gust, every bit of drag and
        /// all of the lift the other mod spent a frame calculating.
        ///
        /// Returns the speed it is actually managing, or -1 when the grid
        /// could not be flown at all, so the caller can tell the
        /// difference between "slow" and "gone".
        /// </summary>
        public static double PushCruise(long gridEntityId, Vector3D wantVelocity,
                                        double gain, double maxAcceleration)
        {
            if (!IsServer) return -1.0;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return -1.0;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return -1.0;

                // A grid a player has converted to a station is a grid the
                // player has claimed. Stop flying it - same rule as
                // HoldCruise, and it has to be the same rule or converting
                // a captured freighter would behave differently depending
                // on which mods the server runs.
                if (grid.IsStatic || grid.Physics == null) return -1.0;

                float mass = grid.Physics.Mass;
                if (mass <= 0f || float.IsNaN(mass)) return -1.0;

                Vector3D gravity = GetNaturalGravity(grid.Physics.CenterOfMassWorld);

                Vector3D accel = Aero.Correction(wantVelocity, grid.Physics.LinearVelocity,
                                                 gravity, gain, maxAcceleration);
                if (!accel.IsValid()) return -1.0;

                grid.Physics.AddForce(
                    VRage.Game.Components.MyPhysicsForceType.APPLY_WORLD_FORCE,
                    (Vector3)(accel * mass),
                    grid.Physics.CenterOfMassWorld, null);

                // Angular velocity is DAMPED here rather than zeroed.
                //
                // HoldCruise sets it to zero outright, which is fine when
                // it is also writing linear velocity - the whole grid is
                // on rails anyway. Doing it under Aerodynamic Physics
                // would cancel that mod's deflection and rotational drag
                // every single frame, which is precisely the sort of
                // silent override this support exists to stop. Damping
                // keeps a freighter from tumbling while still letting the
                // air turn it.
                grid.Physics.AngularVelocity = grid.Physics.AngularVelocity * 0.85f;

                return grid.Physics.LinearVelocity.Length();
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "PushCruise failed: " + e.Message);
                return -1.0;
            }
        }

        /// <summary>One line for /hope traffic and the self test.</summary>
        public static string AeroStatus
        {
            get
            {
                if (_aeroGetWind != null) return "connected, wind live";
                if (_aeroSawVariable) return "installed, API not answered";
                if (HasWorkshopMod((ulong)Aero.ModId)) return "subscribed, not initialised";
                return "not installed";
            }
        }

        /// <summary>True if this workshop item is in the world's mod list.</summary>
        public static bool HasWorkshopMod(ulong publishedFileId)
        {
            if (publishedFileId == 0) return false;
            return _worldMods.Contains(publishedFileId);
        }

        /// <summary>True if ANY of these workshop items is present. Empty = false.</summary>
        public static bool HasAnyWorkshopMod(ulong[] ids)
        {
            if (ids == null) return false;
            for (int i = 0; i < ids.Length; i++)
                if (HasWorkshopMod(ids[i])) return true;
            return false;
        }

        /// <summary>
        /// True if a cube block with this subtype is loaded.
        ///
        /// Returns TRUE when the scan is unavailable. That is deliberate: an
        /// optimistic answer costs one logged spawn failure, a pessimistic one
        /// silently deletes content the player installed.
        /// </summary>
        public static bool HasBlockSubtype(string subtype)
        {
            if (string.IsNullOrEmpty(subtype)) return false;
            if (!BlockScanAvailable) return true;
            return _blockSubtypes.Contains(subtype.Trim());
        }

        /// <summary>True only if EVERY listed block subtype is loaded.</summary>
        public static bool HasAllBlockSubtypes(string[] subtypes)
        {
            if (subtypes == null || subtypes.Length == 0) return true;
            for (int i = 0; i < subtypes.Length; i++)
                if (!HasBlockSubtype(subtypes[i])) return false;
            return true;
        }

        /// <summary>Workshop ids in this world, ascending. For /hope mods.</summary>
        public static List<ulong> GetWorldModIds()
        {
            var list = new List<ulong>(_worldMods);
            list.Sort();
            return list;
        }

        // --------------------------------------------------------------
        //  Economy - store blocks and autopilot
        //
        //  Everything the game knows about trading is behind here. The
        //  Economy file decides what a shelf should say; this writes it.
        // --------------------------------------------------------------

        /// <summary>
        /// Store blocks on one grid, as opaque handles. Core never sees an
        /// IMyStoreBlock - it hands back a list of ids and asks us to read or
        /// write named lines against them.
        /// </summary>
        private static List<IMyStoreBlock> GetStoreBlocks(long gridEntityId)
        {
            var found = new List<IMyStoreBlock>();
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return found;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return found;

                var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                if (sys == null) return found;

                sys.GetBlocksOfType(found);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetStoreBlocks failed: " + e.Message);
            }
            return found;
        }

        /// <summary>True if any grid in the list has a store block.</summary>
        public static bool HasStore(List<long> gridEntityIds)
        {
            if (gridEntityIds == null) return false;
            for (int i = 0; i < gridEntityIds.Count; i++)
                if (GetStoreBlocks(gridEntityIds[i]).Count > 0) return true;
            return false;
        }

        /// <summary>
        /// Resolve "Ore/Iron" or "MyObjectBuilder_Ore/Iron" to a definition id.
        /// False for anything that does not resolve, which the caller reports
        /// rather than silently skipping.
        /// </summary>
        public static bool TryResolveItem(string item, out MyDefinitionId id)
        {
            id = default(MyDefinitionId);
            if (string.IsNullOrEmpty(item)) return false;

            try
            {
                string s = item.Trim();
                int slash = s.IndexOf('/');
                if (slash <= 0 || slash >= s.Length - 1) return false;

                string type = s.Substring(0, slash);
                string sub = s.Substring(slash + 1);
                if (!type.StartsWith("MyObjectBuilder_", StringComparison.OrdinalIgnoreCase))
                    type = "MyObjectBuilder_" + type;

                return MyDefinitionId.TryParse(type, sub, out id);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TryResolveItem('" + item + "') failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Read what one grid's stores currently hold for a given line, and
        /// write back the amount and price the economy decided.
        ///
        /// Returns the observed amount BEFORE the write, which is what the
        /// pure layer needs to work out how much players traded. -1 means the
        /// line is not present on any store block, so the caller should
        /// create it.
        /// </summary>
        public static int ReadStoreLine(List<long> gridEntityIds, string item, bool isOffer)
        {
            MyDefinitionId id;
            if (!TryResolveItem(item, out id)) return -1;

            int total = -1;
            try
            {
                for (int g = 0; g < gridEntityIds.Count; g++)
                {
                    var blocks = GetStoreBlocks(gridEntityIds[g]);
                    for (int b = 0; b < blocks.Count; b++)
                    {
                        var items = new List<IMyStoreItem>();
                        blocks[b].GetStoreItems(items);

                        for (int i = 0; i < items.Count; i++)
                        {
                            var it = items[i];
                            if (it == null || !it.Item.HasValue) continue;
                            if ((MyDefinitionId)it.Item.Value != id) continue;

                            bool offer = it.StoreItemType == StoreItemTypes.Offer;
                            if (offer != isOffer) continue;

                            if (total < 0) total = 0;
                            total += it.Amount;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ReadStoreLine failed: " + e.Message);
            }
            return total;
        }

        // --------------------------------------------------------------
        //  Physical stock behind an Offer
        //
        //  A store OFFER is not a promise, it is a listing against real
        //  goods. MyStoreBlock.BuyPhysicalItemFromPlayer first tries to
        //  pull the item through the grid's conveyor system, and failing
        //  that reads the store block's own inventory. If neither holds
        //  enough, the sale is refused with NotEnoughAmount - the client
        //  says "There is not enough amount of the item" while the listing
        //  sits there advertising thousands.
        //
        //  So an Offer line has to put the goods on the grid, not just on
        //  the board. Order lines need no such thing: the player brings
        //  the goods.
        //
        //  Store blocks are filled BEFORE cargo containers, deliberately.
        //  The conveyor pull needs a working, powered network; the store
        //  block's own inventory is read even when the station is dark.
        // --------------------------------------------------------------

        /// <summary>
        /// Inventories the buy path can actually reach, in the order stock
        /// should fill them.
        ///
        /// The order is not cosmetic. When a player buys, the game first
        /// tries to pull the item through the conveyor network and, if that
        /// fails, reads THE STORE BLOCK'S OWN inventory - nothing else. So
        /// store blocks are filled first: that is the one shelf that works
        /// on an unpowered, unplumbed station. A store block only holds
        /// 6.25 m3 though, which is nothing, so connected cargo follows.
        ///
        /// Cargo is included ONLY when IsConnectedTo says the conveyor can
        /// actually serve it. A container the network cannot reach is worse
        /// than useless here: it inflates the listing, and the sale then
        /// fails with "there is not enough amount of the item" while the
        /// goods sit twenty metres away.
        /// </summary>
        private static List<IMyInventory> GetStockInventories(List<long> gridEntityIds)
        {
            int stores, cargo;
            return GetStockInventories(gridEntityIds, out stores, out cargo);
        }

        /// <summary>Store blocks on the last-inspected station that carry no listing.</summary>
        private static int _extraStoreBlocks;

        private static List<IMyInventory> GetStockInventories(List<long> gridEntityIds,
                                                              out int storeCount, out int cargoCount)
        {
            _extraStoreBlocks = 0;
            var found = new List<IMyInventory>();
            storeCount = 0;
            cargoCount = 0;
            if (gridEntityIds == null) return found;

            try
            {
                var storeInvs = new List<IMyInventory>();
                var cargoInvs = new List<IMyInventory>();

                for (int g = 0; g < gridEntityIds.Count; g++)
                {
                    IMyEntity ent;
                    if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityIds[g], out ent)) continue;

                    var grid = ent as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;

                    var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                    if (sys == null) continue;

                    var stores = new List<IMyStoreBlock>();
                    sys.GetBlocksOfType(stores);
                    for (int i = 0; i < stores.Count; i++) AddInventory(storeInvs, stores[i]);

                    var cargo = new List<IMyCargoContainer>();
                    sys.GetBlocksOfType(cargo);
                    for (int i = 0; i < cargo.Count; i++) AddInventory(cargoInvs, cargo[i]);
                }

                // ONE store block, not all of them. WriteStoreLine puts the
                // whole listing on the first store block it finds, and the
                // buy path reads THAT block's inventory. Spreading goods
                // across a second store block would advertise stock the
                // sale cannot reach - the same failure as unreachable
                // cargo, just closer to home. Iteration order here matches
                // WriteStoreLine's, so "first" means the same block.
                if (storeInvs.Count > 0)
                {
                    found.Add(storeInvs[0]);
                    storeCount = 1;
                }
                if (storeInvs.Count > 1)
                    _extraStoreBlocks = storeInvs.Count - 1;

                for (int c = 0; c < cargoInvs.Count; c++)
                {
                    if (!ReachableFromAny(found, cargoInvs[c])) continue;
                    found.Add(cargoInvs[c]);
                    cargoCount++;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetStockInventories failed: " + e.Message);
            }
            return found;
        }

        private static bool ReachableFromAny(List<IMyInventory> stores, IMyInventory candidate)
        {
            for (int i = 0; i < stores.Count; i++)
            {
                try { if (stores[i].IsConnectedTo(candidate)) return true; }
                catch { /* a moved API must not cost us the whole station */ }
            }
            return false;
        }

        private static void AddInventory(List<IMyInventory> into, object block)
        {
            var ent = block as IMyEntity;
            if (ent == null || !ent.HasInventory) return;

            var inv = ent.GetInventory(0);
            if (inv != null) into.Add(inv);
        }

        
        /// <summary>
        /// Plain-language answer to "why is this shop not selling", for
        /// /hope stock. One line per line of the profile, plus what the
        /// station can physically hold.
        /// </summary>
        public static string DescribeStock(List<long> gridEntityIds, List<string> items)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                int storeCount, cargoCount;
                var invs = GetStockInventories(gridEntityIds, out storeCount, out cargoCount);

                if (invs.Count == 0)
                {
                    sb.AppendLine("     no reachable inventory at all - nothing can be sold from here");
                    return sb.ToString();
                }

                double used = 0.0, max = 0.0;
                for (int i = 0; i < invs.Count; i++)
                {
                    used += (double)invs[i].CurrentVolume;
                    max += (double)invs[i].MaxVolume;
                }

                sb.AppendLine(string.Format(
                    "     {0} store block(s) + {1} conveyor-reachable container(s), {2:F1}/{3:F1} m3 used",
                    storeCount, cargoCount, used * 1000.0, max * 1000.0));

                if (cargoCount == 0)
                    sb.AppendLine("     NO container is conveyor-reachable from the store block - " +
                                  "the store block's own 6.25 m3 is the whole shop");

                if (items == null) return sb.ToString();

                for (int k = 0; k < items.Count; k++)
                {
                    MyDefinitionId id;
                    if (!TryResolveItem(items[k], out id))
                    {
                        sb.AppendLine("     " + items[k] + ": DOES NOT RESOLVE to a definition");
                        continue;
                    }

                    int inStores = 0, inCargo = 0;
                    for (int i = 0; i < invs.Count; i++)
                    {
                        int here = (int)invs[i].GetItemAmount(id);
                        if (i < storeCount) inStores += here; else inCargo += here;
                    }

                    if (inStores == 0 && inCargo == 0) continue;
                    sb.AppendLine(string.Format("     {0}: {1} in store block(s), {2} in cargo",
                                                items[k], inStores, inCargo));
                }
            }
            catch (Exception e)
            {
                sb.AppendLine("     stock report failed: " + e.Message);
            }
            return sb.ToString();
        }

        private static readonly Dictionary<string, double> _itemVolume =
            new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Cubic metres one unit of an item occupies. -1 when it does not
        /// resolve to a physical item, which is the caller's cue that it
        /// cannot be stocked as cargo at all.
        ///
        /// MyPhysicalItemDefinition.Volume is already m3 - the game divides
        /// the .sbc figure by 1000 on load - so this is directly comparable
        /// with IMyInventory.MaxVolume.
        /// </summary>
        public static double GetItemVolume(string item)
        {
            if (string.IsNullOrEmpty(item)) return -1.0;

            double cached;
            if (_itemVolume.TryGetValue(item, out cached)) return cached;

            double v = -1.0;
            try
            {
                MyDefinitionId id;
                if (TryResolveItem(item, out id))
                {
                    var def = MyDefinitionManager.Static.GetPhysicalItemDefinition(id);
                    if (def != null) v = def.Volume;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetItemVolume('" + item + "') failed: " + e.Message);
            }

            _itemVolume[item] = v;
            return v;
        }

        /// <summary>
        /// Total cubic metres of shelf this station has: the store blocks
        /// plus any container the conveyor can actually serve. This is the
        /// hard ceiling on how big a shop can be, and on a bare vanilla
        /// economy prefab it is one store block - 6.25 m3.
        /// </summary>
        public static double GetStockCapacity(List<long> gridEntityIds)
        {
            try
            {
                var invs = GetStockInventories(gridEntityIds);

                // NO inventories is not a station with no room. A station
                // always has at least its store block. It means the grid
                // could not be read at all - unloaded, out of streaming
                // range, or momentarily absent - and the honest answer is
                // "unknown", NOT "zero". Answering zero here is what let a
                // station's whole shelf be scaled away every time a player
                // flew out of range.
                if (invs.Count == 0) return -1.0;

                double total = 0.0;
                for (int i = 0; i < invs.Count; i++) total += (double)invs[i].MaxVolume;
                return total;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetStockCapacity failed: " + e.Message);
                return -1.0;
            }
        }

        
        /// <summary>How much of an item the station physically holds.</summary>
        public static int ReadGridStock(List<long> gridEntityIds, string item)
        {
            MyDefinitionId id;
            if (!TryResolveItem(item, out id)) return -1;

            try
            {
                var invs = GetStockInventories(gridEntityIds);
                if (invs.Count == 0) return -1;

                int total = 0;
                for (int i = 0; i < invs.Count; i++)
                    total += (int)invs[i].GetItemAmount(id);
                return total;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ReadGridStock failed: " + e.Message);
                return -1;
            }
        }

        /// <summary>
        /// Make the station physically hold `desired` of an item - topping up
        /// or skimming off as needed - and report what it actually holds
        /// afterwards. That number can be lower than asked for: cargo has a
        /// volume, and the caller is expected to list what is really there
        /// rather than what it wanted.
        /// </summary>
        public static int WriteGridStock(List<long> gridEntityIds, string item, int desired)
        {
            MyDefinitionId id;
            if (!TryResolveItem(item, out id)) return -1;
            if (desired < 0) desired = 0;

            try
            {
                var invs = GetStockInventories(gridEntityIds);
                if (invs.Count == 0) return -1;

                int total = 0;
                for (int i = 0; i < invs.Count; i++)
                    total += (int)invs[i].GetItemAmount(id);

                if (total > desired)
                {
                    int excess = total - desired;
                    for (int i = invs.Count - 1; i >= 0 && excess > 0; i--)
                    {
                        int here = (int)invs[i].GetItemAmount(id);
                        if (here <= 0) continue;

                        int take = here < excess ? here : excess;
                        invs[i].RemoveItemsOfType((MyFixedPoint)take, id, MyItemFlags.None, false);
                        excess -= take;
                    }
                }
                else if (total < desired)
                {
                    var ob = MyObjectBuilderSerializer.CreateNewObject(id) as MyObjectBuilder_PhysicalObject;
                    if (ob == null)
                    {
                        // Gases and anything else that is not a physical item
                        // cannot be stacked in a cargo container.
                        Log(LogLevel.Warn, "WriteGridStock: '" + item +
                            "' is not a physical item; it cannot be stocked as cargo.");
                        return total;
                    }

                    int missing = desired - total;
                    for (int i = 0; i < invs.Count && missing > 0; i++)
                    {
                        // Binary search the largest chunk that fits, rather
                        // than adding one at a time or giving up on the first
                        // refusal. Volume, not count, is the real limit.
                        int lo = 0, hi = missing;
                        while (lo < hi)
                        {
                            int mid = lo + (hi - lo + 1) / 2;
                            if (invs[i].CanItemsBeAdded((MyFixedPoint)mid, id)) lo = mid;
                            else hi = mid - 1;
                        }
                        if (lo <= 0) continue;

                        // AddItems returns void here, so trust nothing: the
                        // re-measure below is the only honest answer.
                        invs[i].AddItems((MyFixedPoint)lo, ob);
                        missing -= lo;
                    }
                }

                int actual = 0;
                for (int i = 0; i < invs.Count; i++)
                    actual += (int)invs[i].GetItemAmount(id);
                return actual;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "WriteGridStock failed: " + e.Message);
                return -1;
            }
        }

        /// <summary>
        /// Set a line on the FIRST store block of the first grid that has
        /// one, creating it if absent and removing duplicates elsewhere so a
        /// multi-store station does not sell the same thing three times.
        /// </summary>
        public static bool WriteStoreLine(List<long> gridEntityIds, string item, bool isOffer,
                                          int amount, int price)
        {
            MyDefinitionId id;
            if (!TryResolveItem(item, out id)) return false;
            if (amount < 0) amount = 0;
            if (price < 1) price = 1;

            try
            {
                IMyStoreBlock primary = null;
                IMyStoreItem existing = null;

                for (int g = 0; g < gridEntityIds.Count; g++)
                {
                    var blocks = GetStoreBlocks(gridEntityIds[g]);
                    for (int b = 0; b < blocks.Count; b++)
                    {
                        if (primary == null) primary = blocks[b];

                        var items = new List<IMyStoreItem>();
                        blocks[b].GetStoreItems(items);

                        for (int i = 0; i < items.Count; i++)
                        {
                            var it = items[i];
                            if (it == null || !it.Item.HasValue) continue;
                            if ((MyDefinitionId)it.Item.Value != id) continue;
                            if ((it.StoreItemType == StoreItemTypes.Offer) != isOffer) continue;

                            if (existing == null && blocks[b] == primary) existing = it;
                            else blocks[b].RemoveStoreItem(it);
                        }
                    }
                }

                if (primary == null) return false;

                if (existing != null)
                {
                    existing.Amount = amount;
                    existing.PricePerUnit = price;
                    return true;
                }

                var made = primary.CreateStoreItem(id, amount, price,
                    isOffer ? StoreItemTypes.Offer : StoreItemTypes.Order);
                if (made == null) return false;

                primary.InsertStoreItem(made);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "WriteStoreLine failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Grids within range of a player that carry a store block and are
        /// NOT already one of this mod's stations. This is what "stock every
        /// store" reaches for.
        /// </summary>
        /// <summary>
        /// True when a real human owns any meaningful part of this grid.
        ///
        /// The test is the one used elsewhere in this file: an identity with
        /// a Steam id behind it is a person, and one without is an NPC
        /// faction. A grid with no owner at all is unowned - a derelict, a
        /// wreck, an abandoned outpost - and unowned is not player-owned,
        /// which is the whole category adoption exists to pick up.
        /// </summary>
        public static bool IsPlayerOwned(IMyCubeGrid grid)
        {
            try
            {
                if (grid == null) return false;
                var owners = grid.BigOwners;
                if (owners == null || owners.Count == 0) return false;

                for (int i = 0; i < owners.Count; i++)
                    if (MyAPIGateway.Players.TryGetSteamId(owners[i]) != 0UL) return true;

                return false;
            }
            catch (Exception e)
            {
                // Fail CLOSED, unlike most things here. An unreadable owner
                // list must not end with somebody's base being adopted and
                // rewritten - the cost of being wrong is asymmetric, so the
                // uncertain answer is "leave it alone".
                Log(LogLevel.Warn, "IsPlayerOwned failed: " + e.Message +
                                   " - treating the grid as owned and skipping it.");
                return true;
            }
        }

        public static List<long> FindForeignStoreGrids(double radius, List<long> known)
        {
            var result = new List<long>();
            try
            {
                var players = GetPlayers(false);
                if (players.Count == 0) return result;

                var entities = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(entities, e => e is IMyCubeGrid);

                double r2 = radius * radius;
                foreach (var ent in entities)
                {
                    var grid = ent as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;
                    if (known != null && known.Contains(grid.EntityId)) continue;

                    var pos = grid.GetPosition();
                    bool near = false;
                    for (int p = 0; p < players.Count; p++)
                    {
                        if (Vector3D.DistanceSquared(players[p].Position, pos) <= r2) { near = true; break; }
                    }
                    if (!near) continue;

                    // NEVER adopt a grid a player owns.
                    //
                    // This check was missing, and its absence was the worst
                    // bug in the economy. Adoption was scoped by distance and
                    // nothing else, so a player who built a store block on
                    // their own base - within StoreScanRadius of themselves,
                    // which is exactly where a person tends to be standing -
                    // had it taken over as an NPC station. What followed was
                    // not cosmetic: PublishCatalogue deleted every store
                    // offer they had configured, renamed the block, and
                    // overwrote its CustomData and every LCD on the grid.
                    //
                    // Adoption exists to fold ABANDONED and NPC commerce into
                    // the economy, which is what makes a world feel joined
                    // up. A player's shop is theirs. If they want it inside
                    // this economy, /hope shop does that, and choosing it is
                    // theirs to do.
                    if (IsPlayerOwned(grid)) continue;

                    if (GetStoreBlocks(grid.EntityId).Count > 0) result.Add(grid.EntityId);
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "FindForeignStoreGrids failed: " + e.Message);
            }
            return result;
        }

        // ==============================================================
        //  NAVIGATION PROBING
        //
        //  The only part of routing that has to ask the game anything.
        //  Everything else - the decision, the waypoints, the ledger - is
        //  in Navigation.cs and is testable without a world.
        //
        //  THERE IS NO SHAPE CAST IN THE MOD API. This was checked against
        //  IMyPhysics (rays only: CastRay, CastLongRay, CastRayParallel)
        //  and against Sandbox.Engine.Physics.MyPhysicsHelper, which holds
        //  only InitSpherePhysics / InitBoxPhysics / InitCharacterPhysics -
        //  constructors, not queries. Havok's CastShape is not exposed.
        //
        //  So a corridor test is synthesised in three widening steps, each
        //  of which is allowed to answer "clear" and stop:
        //
        //    1. MyGamePruningStructure - a BVH walk, microseconds, no
        //       allocation if you bring your own list. Rejects the empty
        //       case, which in space is nearly every case.
        //    2. A volumetric sphere test at the reported hit, which is the
        //       closest thing to a shape cast the API has.
        //    3. CastLongRay for the confirmation. LONG, not CastRay -
        //       plain CastRay silently stops at physics cluster edges, and
        //       every route worth probing is longer than a cluster.
        // ==============================================================

        /// <summary>Phase 0 instrumentation. Counts what actually defeats
        /// NPC ships so a planner is costed against measurement rather than
        /// against a guess. Read with /hope diag.</summary>
        public static readonly StuckLedger NavLedger = new StuckLedger();

        /// <summary>
        /// The world's sync distance, in metres.
        ///
        /// Reported by /hope diag because it is a documented cause of a mod
        /// looking completely dead: a server owner spent two weeks adding
        /// more encounter mods before discovering their sync distance was
        /// the reason none of them spawned anything. Nothing this mod does
        /// can overcome it, so the honest move is to show it.
        /// </summary>
        /// <summary>
        /// The world's own maximum grid speed in m/s, or 0 if it cannot be
        /// read. Pass true for a large grid.
        ///
        /// WHY THIS EXISTS: this mod ASSIGNS LinearVelocity to grids it
        /// drives, including a player's own ship once they command it. For
        /// four releases the number it assigned was a hardcoded 60, so a
        /// player running a speed mod had their ship pinned to a third of
        /// what their world allowed and reported that this mod broke their
        /// speed mod. They were right.
        ///
        /// READ, NEVER WRITTEN. Speed belongs to the world and to whatever
        /// mod the owner installed to set it. Every dedicated speed mod
        /// writes this same value, and two mods writing one number is the
        /// fight this codebase refuses on principle. We ask what it is and
        /// fly accordingly.
        ///
        /// THROUGH MyDefinitionManager, NOT MySector. Both hold the same
        /// object, and MySector.EnvironmentDefinition is the spelling most
        /// examples use - but Sandbox.Game.World has no entry in Keen's
        /// mod whitelist, while Sandbox.Definitions does, anchored by
        /// MyDefinitionManager itself. A type outside the whitelist does
        /// not degrade: the whole mod fails to compile at load, every
        /// command included. Checked in SpaceEngineers.Game.dll's own
        /// whitelist batch rather than assumed.
        ///
        /// ZERO ON FAILURE, and the caller falls back rather than stopping.
        /// A definition this cannot read is not worth a dead fleet.
        /// </summary>
        /// <summary>
        /// How far apart the GAME wants stations, in metres.
        ///
        /// Read out of MySessionComponentEconomyDefinition rather than
        /// hardcoded, because Station_Distance_MinimalFromOtherStation is
        /// Keen's number and they may change it. The shipped value in
        /// SessionComponents_Economy.sbc is 10000.
        ///
        /// Returns 0 when it cannot be read at all - the caller decides
        /// what to do about that, and Siting.MinimumFor supplies the
        /// fallback, so the decision lives on the pure side.
        /// </summary>
        public static double WorldStationSpacing()
        {
            try
            {
                var mgr = MyDefinitionManager.Static;
                if (mgr == null) return 0.0;

                foreach (var def in mgr.GetAllDefinitions())
                {
                    var econ = def as MySessionComponentEconomyDefinition;
                    if (econ == null) continue;
                    return econ.Station_Distance_MinimalFromOtherStation;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "WorldStationSpacing failed: " + e.Message +
                                   ". Falling back to the built-in spacing.");
            }
            return 0.0;
        }

        /// <summary>
        /// Where every faction station in this world already stands.
        ///
        /// This is how the mod stays out of vanilla's way, and out of
        /// ProceduralSystems' way, without either of them knowing it
        /// exists: it asks the GAME where the stations are. Anything that
        /// registered a faction station - vanilla economy, another mod -
        /// is in here.
        /// </summary>
        public static List<Vector3D> FactionStationPositions()
        {
            var result = new List<Vector3D>();
            try
            {
                var factions = MyAPIGateway.Session == null
                    ? null : MyAPIGateway.Session.Factions;
                if (factions == null) return result;

                foreach (var kv in factions.Factions)
                {
                    var f = kv.Value;
                    if (f == null) continue;
                    foreach (var station in f.Stations)
                    {
                        if (station == null) continue;
                        result.Add(station.Position);
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "FactionStationPositions failed: " + e.Message +
                                   ". Siting will not avoid existing stations this pass.");
            }
            return result;
        }

        public static double WorldMaxSpeed(bool largeGrid)
        {
            try
            {
                var mgr = MyDefinitionManager.Static;
                if (mgr == null) return 0.0;

                var env = mgr.EnvironmentDefinition;
                if (env == null) return 0.0;

                float speed = largeGrid ? env.LargeShipMaxSpeed : env.SmallShipMaxSpeed;

                // Keen clamps this to [0, c/2] internally. A definition
                // carrying a nonsense value is a broken mod somewhere, and
                // flying at it would be worse than falling back.
                if (speed <= 0.0f || float.IsNaN(speed) || float.IsInfinity(speed))
                    return 0.0;

                return speed;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "WorldMaxSpeed failed: " + e.Message +
                                   ". Falling back to the configured cruise speed.");
                return 0.0;
            }
        }

        public static int SyncDistanceMetres()
        {
            try
            {
                return MyAPIGateway.Session != null &&
                       MyAPIGateway.Session.SessionSettings != null
                    ? MyAPIGateway.Session.SessionSettings.SyncDistance
                    : 0;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "SyncDistanceMetres failed: " + e.Message);
                return 0;
            }
        }

        /// <summary>
        /// Is the straight line from A to B clear for a hull of this radius?
        ///
        /// Cheap when clear, which is the point - a broadphase miss costs a
        /// BVH walk and nothing else. Only a broadphase hit pays for the
        /// narrowphase.
        /// </summary>
        public static NavProbe ProbeCorridor(Vector3D from, Vector3D to, double radius, string who)
        {
            var probe = NavProbe.Clear();
            try
            {
                Vector3D delta = to - from;
                double journey = delta.Length();
                if (journey < 1.0) { NavLedger.Record(NavBlock.Clear, who); return probe; }

                // --- 1. broadphase -------------------------------------
                // A box around the whole corridor, tested for VOXELS ONLY.
                //
                // Grids are deliberately not broadphased here. Keen's
                // per-grid octree already routes around structures, and this
                // probe exists to cover what that octree cannot see.
                // Broadphasing grids as well would buy a narrowphase on the
                // one case already handled, on every route, forever.
                var corridor = BoundingBoxD.CreateFromPoints(new[] { from, to });
                corridor.Inflate(radius);

                if (!MyGamePruningStructure.AnyVoxelMapInBox(ref corridor))
                {
                    NavLedger.Record(NavBlock.Clear, who);
                    return probe;
                }

                // --- 2 and 3. narrowphase ------------------------------
                IHitInfo hit;
                if (MyAPIGateway.Physics.CastLongRay(from, to, out hit, false) && hit != null)
                {
                    Vector3D at = hit.Position;
                    probe.Hit = at;
                    probe.Distance = Vector3D.Distance(from, at);
                    probe.Block = ClassifyObstruction(hit.HitEntity, at);
                    NavLedger.Record(probe.Block, who);
                    return probe;
                }

                // The ray missed but the broadphase did not. That happens
                // when the hull is wider than a ray - which is the whole
                // reason a shape cast would be better. Fall back to the
                // volumetric sphere test at the midpoint, which is the
                // nearest substitute the API offers.
                if (radius > 1.0)
                {
                    Vector3D mid = from + delta * 0.5;
                    var sphere = new BoundingSphereD(mid, radius);
                    // This five-argument overload returns a LIST, not a
                    // single entity - the single-entity form needs the sixth
                    // optional argument to be named. It allocates, which is
                    // why it sits behind the broadphase and the ray: it runs
                    // only when a voxel is in the box AND the centre ray
                    // missed, which is the narrow case of a hull wider than
                    // a line.
                    List<IMyEntity> touching = MyAPIGateway.Entities.GetIntersectionWithSphere(
                        ref sphere, (IMyEntity)null, (IMyEntity)null, false, true);
                    IMyEntity blocker = (touching != null && touching.Count > 0) ? touching[0] : null;
                    if (blocker != null)
                    {
                        probe.Hit = mid;
                        probe.Distance = journey * 0.5;
                        probe.Block = ClassifyObstruction(blocker, mid);
                        NavLedger.Record(probe.Block, who);
                        return probe;
                    }
                }

                NavLedger.Record(NavBlock.Clear, who);
                return probe;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ProbeCorridor failed: " + e.Message);
                // An unknown answer must not read as "clear" - that would
                // fly the ship into whatever the exception hid.
                probe.Block = NavBlock.NoProgress;
                return probe;
            }
        }

        /// <summary>Which kind of thing is in the way. Voxel and Terrain
        /// are separated because they have different fixes: a planet is
        /// routed OVER, an asteroid is routed AROUND.</summary>
        private static NavBlock ClassifyObstruction(IMyEntity entity, Vector3D at)
        {
            if (entity is IMyCubeGrid) return NavBlock.Grid;

            var planet = MyGamePruningStructure.GetClosestPlanet(at);
            if (planet != null)
            {
                Vector3D surface = planet.GetClosestSurfacePointGlobal(at);
                if (Vector3D.Distance(at, surface) < 500.0) return NavBlock.Terrain;
            }
            return NavBlock.Voxel;
        }

        /// <summary>The planet near a point, in the terms Navigation cares
        /// about. Present=false in deep space, which is the common case and
        /// makes PlanetRoute decline immediately.</summary>
        public static PlanetInfo PlanetNear(Vector3D position)
        {
            try
            {
                var planet = MyGamePruningStructure.GetClosestPlanet(position);
                if (planet == null) return default(PlanetInfo);

                Vector3D centre = planet.PositionComp.GetPosition();
                Vector3D surface = planet.GetClosestSurfacePointGlobal(position);

                // Outside the gravity well the planet is just scenery, and
                // routing over it would send ships on absurd detours.
                double reach = planet.MaximumRadius * 2.0;
                if (Vector3D.Distance(position, centre) > reach)
                    return default(PlanetInfo);

                PlanetInfo info = default(PlanetInfo);
                info.EntityId = planet.EntityId;
                info.Name = planet.StorageName;
                info.Center = centre;
                info.AverageRadius = Vector3D.Distance(centre, surface);
                info.MaxRadius = planet.MaximumRadius;
                info.HasAtmosphere = planet.HasAtmosphere;
                return info;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "PlanetNear failed: " + e.Message);
                return default(PlanetInfo);
            }
        }

        /// <summary>
        /// Point a grid's remote control at a destination and switch on the
        /// autopilot. False when the grid has no remote control, which is the
        /// common case and not an error - the caller falls back to drift.
        /// </summary>
        /// <summary>
        /// Point a cargo run at a destination, by whatever means the prefab
        /// actually has. Returns the method used, for the log.
        ///
        /// THE VANILLA CARGO SHIPS HAVE NO REMOTE CONTROL. Not one of the
        /// twelve does. They fly by being handed a velocity at spawn and
        /// drifting in a straight line, and their "AI" is a FlightMovement
        /// block, which needs a waypoint object the mod API does not offer
        /// a way to build.
        ///
        /// So there are two honest tiers. A remote control gets a real
        /// autopilot: it steers, avoids obstacles and stops on arrival.
        /// Everything else gets its velocity aimed at the destination -
        /// which is exactly what the game does with its own cargo ships,
        /// and turns a random heading into a route.
        /// </summary>
        public static CourseResult SetCourse(List<long> gridEntityIds, Vector3D destination,
                                             double speed, string waypointName)
        {
            try
            {
                IMyCubeGrid biggest = null;
                double biggestSize = -1.0;

                for (int g = 0; g < gridEntityIds.Count; g++)
                {
                    IMyEntity ent;
                    if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityIds[g], out ent)) continue;

                    var grid = ent as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;

                    // Remember the largest grid: if no autopilot turns up, it
                    // is the one worth aiming.
                    double size = grid.WorldAABB.Size.Length();
                    if (size > biggestSize) { biggestSize = size; biggest = grid; }

                    var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                    if (sys == null) continue;

                    var controls = new List<IMyRemoteControl>();
                    sys.GetBlocksOfType(controls);

                    for (int i = 0; i < controls.Count; i++)
                    {
                        var rc = controls[i];
                        if (rc == null || !rc.IsFunctional) continue;

                        rc.ClearWaypoints();

                        // Keen's own octree avoider stays on. It is a better
                        // pathfinder than this mod will write and it is free -
                        // but it is built PER GRID (MyPathfindingOctree..ctor
                        // takes an IMyCubeGrid), so it sees structures and not
                        // voxels. The waypoints below cover the half it cannot.
                        rc.SetCollisionAvoidance(true);

                        Vector3D here = grid.GetPosition();
                        double hull = grid.WorldVolume.Radius;
                        var probe = ProbeCorridor(here, destination, hull, waypointName ?? "course");
                        var plan = Navigation.Decide(here, destination, probe, PlanetNear(here));

                        if (plan.Action == NavAction.Route && Navigation.PlanIsSane(plan))
                        {
                            for (int w = 0; w < plan.Legs.Count; w++)
                                rc.AddWaypoint(plan.Legs[w], (waypointName ?? "leg") + "-" + (w + 1));
                        }
                        else
                        {
                            // Direct, or a plan that failed the sanity check.
                            // A NaN waypoint is a ship that flies away and
                            // never arrives, so a bad plan degrades to the
                            // straight line rather than being trusted.
                            rc.AddWaypoint(destination, waypointName ?? "destination");
                        }

                        rc.SpeedLimit = (float)speed;
                        rc.SetAutoPilotEnabled(true);
                        return CourseResult.Autopilot;
                    }
                }

                if (biggest != null && AimAt(biggest, destination, speed))
                    return CourseResult.Aimed;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "SetCourse failed: " + e.Message);
            }
            return CourseResult.None;
        }

        /// <summary>
        /// Point a grid's existing motion at somewhere, rather than steering
        /// it. No obstacle avoidance and it will sail straight past on
        /// arrival - but it is a course, and it needs no blocks at all.
        /// </summary>
        private static bool AimAt(IMyCubeGrid grid, Vector3D destination, double speed)
        {
            try
            {
                if (grid.Physics == null || grid.IsStatic) return false;

                Vector3D toward = destination - grid.GetPosition();
                double distance = toward.Length();
                if (distance < 1.0) return false;

                toward /= distance;
                grid.Physics.LinearVelocity = toward * speed;

                // Left spinning, a hauler looks broken rather than bound
                // somewhere. Costs nothing to stop it.
                grid.Physics.AngularVelocity = Vector3.Zero;
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "AimAt failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// True if this prefab carries something that could fly it - a remote
        /// control, or one of the Automatons AI flight blocks. Read from the
        /// prefab's object builders, like PrefabHasStore.
        /// </summary>
        public static bool PrefabCanNavigate(string prefabName)
        {
            bool rc, ai;
            return PrefabNavigation(prefabName, out rc, out ai) && (rc || ai);
        }

        private static bool PrefabNavigation(string prefabName, out bool remoteControl, out bool aiFlight)
        {
            remoteControl = false;
            aiFlight = false;
            if (string.IsNullOrEmpty(prefabName)) return false;

            try
            {
                var def = MyDefinitionManager.Static.GetPrefabDefinition(prefabName);
                if (def == null || def.CubeGrids == null) return false;

                for (int g = 0; g < def.CubeGrids.Length; g++)
                {
                    var grid = def.CubeGrids[g];
                    if (grid == null || grid.CubeBlocks == null) continue;

                    for (int b = 0; b < grid.CubeBlocks.Count; b++)
                    {
                        var ob = grid.CubeBlocks[b];
                        if (ob is MyObjectBuilder_RemoteControl) remoteControl = true;
                        else if (ob is MyObjectBuilder_FlightMovementBlock) aiFlight = true;
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "PrefabNavigation('" + prefabName + "') failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Prefabs matching the filter that can be given a course, and how.
        /// Same disk cost as GetStorePrefabNames, same cap, same reason.
        /// </summary>
        public static List<string> GetNavigablePrefabNames(string filter, int cap,
                                                           out int examined, out int total)
        {
            var names = new List<string>();
            examined = 0;
            total = 0;
            try
            {
                var all = GetPrefabNames(filter);
                total = all.Count;
                if (cap <= 0) cap = int.MaxValue;

                for (int i = 0; i < all.Count && examined < cap; i++)
                {
                    examined++;
                    bool rc, ai;
                    if (!PrefabNavigation(all[i], out rc, out ai)) continue;
                    if (rc) names.Add(all[i] + "  [remote control - real autopilot]");
                    else if (ai) names.Add(all[i] + "  [AI flight block - aimed only]");
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "GetNavigablePrefabNames failed: " + e.Message);
            }
            return names;
        }

        // --------------------------------------------------------------
        //  Factions
        // --------------------------------------------------------------

        /// <summary>
        /// Identity id that should own a rule's grids, looked up by faction TAG.
        ///
        /// The founder is used rather than an arbitrary member: it always
        /// exists for an NPC faction, and ownership by the founder is what the
        /// game itself does when it spawns faction-owned encounters.
        ///
        /// False means the tag is not present in this world. That is a normal
        /// outcome, not a fault - a tag can be missing because the matching
        /// content is switched off.
        /// </summary>
        public static bool TryGetFactionIdentity(string tag, out long identityId)
        {
            identityId = 0L;
            if (string.IsNullOrEmpty(tag)) return false;

            try
            {
                if (MyAPIGateway.Session == null || MyAPIGateway.Session.Factions == null)
                    return false;

                var faction = MyAPIGateway.Session.Factions.TryGetFactionByTag(tag);
                if (faction == null) return false;

                identityId = faction.FounderId;
                return identityId != 0L;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TryGetFactionIdentity failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Every faction tag in the world, NPC ones first. This is how a
        /// rule can name a mod's faction without the mod being a dependency:
        /// author "FCTR,SPRT" and the first tag that exists here wins.
        /// </summary>
        public static List<string> GetFactionTags(bool npcOnly)
        {
            var tags = new List<string>();
            try
            {
                if (MyAPIGateway.Session == null || MyAPIGateway.Session.Factions == null) return tags;

                var all = MyAPIGateway.Session.Factions.Factions;
                if (all == null) return tags;

                foreach (var kv in all)
                {
                    var f = kv.Value;
                    if (f == null || string.IsNullOrEmpty(f.Tag)) continue;
                    if (npcOnly && !f.IsEveryoneNpc()) continue;
                    tags.Add(f.Tag);
                }
                tags.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetFactionTags failed: " + e.Message);
            }
            return tags;
        }

        /// <summary>
        /// First tag in a comma-separated list that actually exists in this
        /// world. "FCTR,SPRT" gives the Factorum where a world has them and
        /// the pirates where it does not, with no mod dependency either way.
        /// Empty string when none of them is present.
        /// </summary>
        public static string ResolveFactionTag(string tagOrList)
        {
            if (string.IsNullOrEmpty(tagOrList)) return "";

            try
            {
                var parts = tagOrList.Split(',');
                for (int i = 0; i < parts.Length; i++)
                {
                    string tag = parts[i].Trim();
                    if (tag.Length == 0) continue;

                    if (MyAPIGateway.Session != null && MyAPIGateway.Session.Factions != null &&
                        MyAPIGateway.Session.Factions.TryGetFactionByTag(tag) != null)
                        return tag;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ResolveFactionTag failed: " + e.Message);
            }
            return "";
        }

        /// <summary>
        /// Put a player into an NPC faction. The top of the reputation
        /// ladder, and the only thing in this mod that changes who the
        /// player IS rather than what they can afford.
        ///
        /// Fails if they already belong somewhere - leaving is their
        /// decision to make, not ours.
        /// </summary>
        public static bool JoinFaction(long identityId, string factionTag)
        {
            if (identityId == 0L || string.IsNullOrEmpty(factionTag)) return false;

            try
            {
                var factions = MyAPIGateway.Session != null ? MyAPIGateway.Session.Factions : null;
                if (factions == null) return false;

                if (factions.TryGetPlayerFaction(identityId) != null) return false;

                var f = factions.TryGetFactionByTag(factionTag);
                if (f == null) return false;

                // SendJoinRequest, not AddPlayerToFaction - the latter is
                // deprecated and slated for removal. An NPC faction with
                // AutoAcceptMember takes the request immediately; one
                // without leaves it pending, which is a legitimate outcome
                // and not a failure, so a still-pending join reports true.
                factions.SendJoinRequest(f.FactionId, identityId);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "JoinFaction failed: " + e.Message);
                return false;
            }
        }

        /// <summary>Whether two factions are actually at war in this world.</summary>
        public static bool AtWar(string tagA, string tagB)
        {
            if (string.IsNullOrEmpty(tagA) || string.IsNullOrEmpty(tagB)) return false;

            try
            {
                var factions = MyAPIGateway.Session != null ? MyAPIGateway.Session.Factions : null;
                if (factions == null) return false;

                var a = factions.TryGetFactionByTag(tagA);
                var b = factions.TryGetFactionByTag(tagB);
                if (a == null || b == null) return false;

                return factions.AreFactionsEnemies(a.FactionId, b.FactionId);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "AtWar failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Create an NPC faction if this world does not already have one
        /// with that tag. Returns true if it exists afterwards, whether or
        /// not this call is what made it.
        ///
        /// Creation is asynchronous in some builds - CreateNPCFaction posts
        /// the work rather than doing it - so a caller that needs the id
        /// must be prepared to look again on a later tick rather than
        /// assuming it can read one back immediately.
        /// </summary>
        public static bool EnsureNpcFaction(string tag, string name, string description)
        {
            if (string.IsNullOrEmpty(tag) || string.IsNullOrEmpty(name)) return false;

            try
            {
                var factions = MyAPIGateway.Session != null ? MyAPIGateway.Session.Factions : null;
                if (factions == null) return false;

                if (factions.TryGetFactionByTag(tag) != null) return true;

                // A tag that exists under another name is somebody else's -
                // a player faction, or another mod's. Never stamp on it.
                if (factions.FactionTagExists(tag))
                {
                    Log(LogLevel.Warn, "Faction tag '" + tag + "' is taken by somebody else. " +
                        "Skipping; rules pointed at it will spawn neutral.");
                    return false;
                }

                factions.CreateNPCFaction(tag, name, description ?? "", "");
                Log(LogLevel.Info, "Created NPC faction " + tag + " (" + name + ").");

                return factions.TryGetFactionByTag(tag) != null;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "EnsureNpcFaction('" + tag + "') failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// The ends of the game's reputation scale.
        ///
        /// Not invented: MyFactionCollection.ClampReputation clamps to
        /// MySessionComponentEconomyDefinition.ReputationHostileMin and
        /// ReputationFriendlyMax, and the game documents those bounds in its
        /// own Factions.sbc - "Accepts a value between -1500 and 1500. 0 is
        /// neutral." They are here so a readout can draw a bar rather than
        /// print a number nobody can place on a scale they cannot see.
        /// </summary>
        public const int ReputationFloor = -1500;

        /// <summary>See ReputationFloor.</summary>
        public const int ReputationCeiling = 1500;

        /// <summary>
        /// A player's standing with a faction, on the game's own -1500..1500
        /// scale.
        ///
        /// Deliberately the GAME's reputation rather than a private number.
        /// It is what vanilla turrets, vanilla stations and the faction
        /// screen already read, so a player the syndicate likes and the
        /// haulage line hates finds that true everywhere, not only inside
        /// this mod's chat commands.
        ///
        /// A player with NO stored relation reads back -1000 and hostile.
        /// That is the game's default, not a judgement - see
        /// EncounterDirector.IntroduceFactions, which is why a new player
        /// does not arrive to four closed doors.
        /// </summary>
        public static int GetReputation(long identityId, string factionTag)
        {
            if (identityId == 0L || string.IsNullOrEmpty(factionTag)) return 0;

            try
            {
                var factions = MyAPIGateway.Session != null ? MyAPIGateway.Session.Factions : null;
                if (factions == null) return 0;

                var f = factions.TryGetFactionByTag(factionTag);
                if (f == null) return 0;

                return factions.GetReputationBetweenPlayerAndFaction(identityId, f.FactionId);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetReputation failed: " + e.Message);
                return 0;
            }
        }

        /// <summary>
        /// Move a player's standing with a faction by a delta and return the
        /// new value. The game clamps to its own floor and ceiling, so a
        /// large delta cannot drive anyone off the scale.
        /// </summary>
        public static int AddReputation(long identityId, string factionTag, int delta)
        {
            if (identityId == 0L || string.IsNullOrEmpty(factionTag)) return 0;

            try
            {
                var factions = MyAPIGateway.Session != null ? MyAPIGateway.Session.Factions : null;
                if (factions == null) return 0;

                var f = factions.TryGetFactionByTag(factionTag);
                if (f == null) return 0;

                int now = factions.GetReputationBetweenPlayerAndFaction(identityId, f.FactionId);
                int want = now + delta;

                // Clamp here as well as trusting the game to. Some builds
                // clamp on the setter and some on the visual-script wrapper,
                // and being wrong about which means writing a number the
                // faction screen renders as nonsense.
                if (want < -1500) want = -1500;
                if (want > 1500) want = 1500;

                if (want == now) return now;

                factions.SetReputationBetweenPlayerAndFaction(identityId, f.FactionId, want);
                return want;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "AddReputation failed: " + e.Message);
                return 0;
            }
        }

        /// <summary>
        /// Put a player's standing with a faction at an exact value.
        ///
        /// Separate from AddReputation because the caller that needs this is
        /// setting a STARTING value, and "add the difference" would be a lie
        /// about what it is doing - the difference is computed from a number
        /// the game invented, not from anything the player earned.
        /// </summary>
        public static bool SetReputation(long identityId, string factionTag, int value)
        {
            if (identityId == 0L || string.IsNullOrEmpty(factionTag)) return false;

            try
            {
                var factions = MyAPIGateway.Session != null ? MyAPIGateway.Session.Factions : null;
                if (factions == null) return false;

                var f = factions.TryGetFactionByTag(factionTag);
                if (f == null) return false;

                if (value < ReputationFloor) value = ReputationFloor;
                if (value > ReputationCeiling) value = ReputationCeiling;

                factions.SetReputationBetweenPlayerAndFaction(identityId, f.FactionId, value);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "SetReputation failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Faction tag owning a grid, or empty. This is how a crime finds
        /// its victim: the mod knows which encounter a grid belongs to, but
        /// the OWNER is the thing that can be wronged.
        /// </summary>
        public static string GetGridFactionTag(long gridEntityId)
        {
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return "";

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.BigOwners == null || grid.BigOwners.Count == 0) return "";

                var factions = MyAPIGateway.Session != null ? MyAPIGateway.Session.Factions : null;
                if (factions == null) return "";

                for (int i = 0; i < grid.BigOwners.Count; i++)
                {
                    var f = factions.TryGetPlayerFaction(grid.BigOwners[i]);
                    if (f != null && !string.IsNullOrEmpty(f.Tag)) return f.Tag;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetGridFactionTag failed: " + e.Message);
            }
            return "";
        }

        /// <summary>
        /// Put two factions at war, so their turrets engage each other
        /// instead of two fleets sitting politely in formation.
        ///
        /// Both directions are declared. War in this game is a pair of
        /// one-way relations, and declaring only one leaves a fleet being
        /// shot at without shooting back.
        /// </summary>
        public static bool DeclareWar(string tagA, string tagB)
        {
            try
            {
                if (MyAPIGateway.Session == null || MyAPIGateway.Session.Factions == null) return false;

                var factions = MyAPIGateway.Session.Factions;
                var a = factions.TryGetFactionByTag(tagA);
                var b = factions.TryGetFactionByTag(tagB);
                if (a == null || b == null) return false;
                if (a.FactionId == b.FactionId) return false;

                if (a.IsEnemy(b.FactionId)) return true;   // already fighting

                factions.DeclareWar(a.FactionId, b.FactionId);
                factions.DeclareWar(b.FactionId, a.FactionId);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "DeclareWar(" + tagA + "," + tagB + ") failed: " + e.Message);
                return false;
            }
        }

        // --------------------------------------------------------------
        //  Currency support
        //
        //  Everything the ledger needs from the game: what a rig is drawing,
        //  what a player is carrying, and how to put a catalogue somewhere
        //  a player will read it.
        //
        //  Note what is NOT here: nothing touches MyBankingSystem or any
        //  store block Offer. The mod's currency and Space Engineers credits
        //  never meet, which is the point of running our own.
        // --------------------------------------------------------------

        /// <summary>
        /// What a grid is currently producing, in MW. This stands in for
        /// what it is DRAWING, because a grid in balance produces exactly
        /// what it consumes and production is the number the API will
        /// actually give us.
        ///
        /// Returns -1 when the grid cannot be read, which the caller must
        /// treat as "unknown" and not as "idle" - the same trap that ate
        /// the station shelves.
        /// </summary>
        /// <summary>
        /// Whatever this world can offer as seed material for the ledger's
        /// chain key. Read once, at load.
        ///
        /// None of it is a secret on its own - the session name is the save
        /// folder, the procedural seed is in the world settings - and that
        /// is fine, because Ledger.UpgradeChain stretches it through four
        /// thousand rounds of SHA-256 and mixes in the ledger's own history
        /// before it becomes a key. The job here is only to supply enough
        /// distinct material that two worlds do not end up with the same
        /// key, not to supply something unguessable.
        ///
        /// Every field is fetched in its own try. A world with an odd
        /// session setup should get a shorter seed, not no ledger.
        /// </summary>
        public static string WorldSeedMaterial()
        {
            var sb = new StringBuilder();
            sb.Append("HopelessEnc/1");

            try { sb.Append('|').Append(MyAPIGateway.Session.Name ?? ""); } catch { }
            try { sb.Append('|').Append(MyAPIGateway.Session.CurrentPath ?? ""); } catch { }
            try { sb.Append('|').Append(MyAPIGateway.Session.GameDateTime.Ticks); } catch { }
            try { sb.Append('|').Append(MyAPIGateway.Session.ElapsedPlayTime.Ticks); } catch { }
            try { sb.Append('|').Append(MyAPIGateway.Session.SessionSettings.ProceduralSeed); } catch { }
            try { sb.Append('|').Append(MyAPIGateway.Session.OnlineMode); } catch { }

            return sb.ToString();
        }

        public static double GetGridPowerMW(long gridEntityId)
        {
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return -1.0;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return -1.0;

                var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                if (sys == null) return -1.0;

                // NET output, and that word carries more weight than
                // anything else in this method.
                //
                // A battery is an IMyPowerProducer. Summing CurrentOutput
                // across every producer therefore counts batteries - and two
                // batteries wired to each other, one discharging while the
                // other recharges, report a large and perfectly steady
                // output forever. The loop consumes nothing, costs a few
                // components to build, and under the old sum it minted
                // currency at the full rate of the circulation. Free money,
                // in a mod whose entire claim is that the money is earned.
                //
                // So batteries count NET: what they put out, less what they
                // take in. A recirculating pair nets to zero, which is the
                // truth about it. A battery genuinely carrying a base
                // through the night still counts for what it carries.
                // Reactors, solar, wind and hydrogen engines count in full,
                // because each is either burning fuel somebody mined or
                // standing in weather somebody built for.
                var producers = new List<IMyPowerProducer>();
                sys.GetBlocksOfType(producers);

                double generated = 0.0, batteryOut = 0.0, batteryIn = 0.0;

                for (int i = 0; i < producers.Count; i++)
                {
                    var p = producers[i];
                    if (p == null || !p.Enabled || !p.IsFunctional) continue;

                    var battery = p as IMyBatteryBlock;
                    if (battery != null)
                    {
                        batteryOut += battery.CurrentOutput;
                        batteryIn += battery.CurrentInput;
                    }
                    else generated += p.CurrentOutput;
                }

                double batteryNet = batteryOut - batteryIn;
                if (batteryNet < 0.0) batteryNet = 0.0;   // charging is not earning

                double mw = generated + batteryNet;
                return mw < 0.0 ? 0.0 : mw;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetGridPowerMW failed: " + e.Message);
                return -1.0;
            }
        }

        /// <summary>Grid a player is standing on or piloting, for /hope rig.</summary>
        public static bool TryGetGridUnderPlayer(long identityId, out long gridEntityId, out string gridName)
        {
            gridEntityId = 0L;
            gridName = "";
            try
            {
                var player = FindPlayer(identityId);
                if (player == null || player.Controller == null ||
                    player.Controller.ControlledEntity == null) return false;

                var controlled = player.Controller.ControlledEntity.Entity;
                if (controlled == null) return false;

                // Piloting a ship: the controlled entity is the seat, so walk
                // up to the grid. On foot: the character's support is what we
                // want, which SE does not expose, so the seat case is the one
                // that works and standing on a grid needs the terminal open.
                var block = controlled as IMyCubeBlock;
                if (block != null && block.CubeGrid != null)
                {
                    gridEntityId = block.CubeGrid.EntityId;
                    gridName = block.CubeGrid.CustomName ?? block.CubeGrid.DisplayName ?? "";
                    return true;
                }

                var grid = controlled.Parent as IMyCubeGrid;
                if (grid != null)
                {
                    gridEntityId = grid.EntityId;
                    gridName = grid.CustomName ?? grid.DisplayName ?? "";
                    return true;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TryGetGridUnderPlayer failed: " + e.Message);
            }
            return false;
        }

        /// <summary>Nearest grid to a player that they own, within range.</summary>
        public static bool TryGetNearestOwnedGrid(long identityId, double range,
                                                  out long gridEntityId, out string gridName)
        {
            gridEntityId = 0L;
            gridName = "";
            try
            {
                Vector3D at;
                if (!TryGetPlayerPosition(identityId, out at)) return false;

                var sphere = new BoundingSphereD(at, range);
                var found = MyAPIGateway.Entities.GetEntitiesInSphere(ref sphere);
                if (found == null) return false;

                double best = double.MaxValue;
                foreach (var ent in found)
                {
                    var grid = ent as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;
                    if (grid.BigOwners == null || grid.BigOwners.Count == 0) continue;

                    bool mine = false;
                    for (int i = 0; i < grid.BigOwners.Count; i++)
                        if (grid.BigOwners[i] == identityId) { mine = true; break; }
                    if (!mine) continue;

                    double d = Vector3D.DistanceSquared(grid.GetPosition(), at);
                    if (d >= best) continue;

                    best = d;
                    gridEntityId = grid.EntityId;
                    gridName = grid.CustomName ?? grid.DisplayName ?? "";
                }
                found.Clear();
                return gridEntityId != 0L;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TryGetNearestOwnedGrid failed: " + e.Message);
                return false;
            }
        }

        public static bool TryGetPlayerPosition(long identityId, out Vector3D position)
        {
            position = Vector3D.Zero;
            var player = FindPlayer(identityId);
            if (player == null || player.Character == null) return false;

            position = player.Character.GetPosition();
            return true;
        }

        private static IMyPlayer FindPlayer(long identityId)
        {
            try
            {
                _playerBuffer.Clear();
                MyAPIGateway.Players.GetPlayers(_playerBuffer);

                foreach (var p in _playerBuffer)
                    if (p != null && p.IdentityId == identityId) return p;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "FindPlayer failed: " + e.Message);
            }
            return null;
        }

        /// <summary>
        /// Put goods in a player's hands. Returns how many actually fit -
        /// the caller charges for THAT, never for what it tried to give.
        /// </summary>
        // --------------------------------------------------------------
        //  Where a player's goods actually are
        //
        //  These used to look only at player.Character.GetInventory(0) -
        //  the SUIT. That is roughly 400 litres, and it is the wrong place
        //  for almost everything the economy is about.
        //
        //  The consequence was not subtle. A player spends an hour filling
        //  a mining ship, flies to a station, types /hope sell, and is told
        //  they are not carrying any ore - because the ore is in the ship's
        //  containers and the mod was looking in their pockets. Buying was
        //  the mirror image: forty thousand ingots would not fit in a suit,
        //  so the purchase silently shrank to whatever did.
        //
        //  So trade now spans the suit AND the grid the player is aboard.
        //  Order matters and is deliberate:
        //
        //    SELLING drains the suit first, then the ship. Somebody holding
        //    a few components in hand expects those to go.
        //
        //    BUYING fills the suit first, then overflows into the ship. A
        //    small purchase lands in your hands ready to weld; a large one
        //    goes to the hold, which is the only place it would fit.
        // --------------------------------------------------------------

        /// <summary>
        /// Every inventory a trade may draw on, suit first.
        ///
        /// The grid is whatever the player is controlling - a seat, a
        /// cockpit, a remote. On foot with no seat, this is the suit alone,
        /// which is correct: standing next to a ship is not the same as
        /// being in it, and SE gives no reliable "what am I stood on".
        /// </summary>
        public static List<IMyInventory> GetTradeInventories(long identityId)
        {
            var found = new List<IMyInventory>();
            try
            {
                var player = FindPlayer(identityId);
                if (player == null) return found;

                // The suit.
                var character = player.Character as IMyEntity;
                if (character != null && character.HasInventory)
                {
                    var suit = character.GetInventory(0);
                    if (suit != null) found.Add(suit);
                }

                if (!TradeUsesShip) return found;

                Vector3D at;
                if (!TryGetPlayerPosition(identityId, out at)) return found;

                // The grid being controlled always counts, however far the
                // seat is from the hold.
                long controlled = 0L;
                string gridName;
                TryGetGridUnderPlayer(identityId, out controlled, out gridName);

                // Everything else has to be WITHIN REACH. This is what lets
                // a base be a base: stand in your hangar and the containers
                // around you are tradeable, without having to sit in a seat.
                //
                // Bounded on purpose. The point of the whole economy is that
                // goods have to be somewhere; letting a player sell out of a
                // base on another planet would delete every cargo run in the
                // mod. You still have to be near a market, and the goods
                // still have to be near you.
                var sphere = new BoundingSphereD(at, TradeReachMetres);
                var entities = MyAPIGateway.Entities.GetEntitiesInSphere(ref sphere);
                if (entities == null) entities = new List<IMyEntity>();

                if (controlled != 0L)
                {
                    IMyEntity ce;
                    if (MyAPIGateway.Entities.TryGetEntityById(controlled, out ce) && ce != null &&
                        !entities.Contains(ce))
                        entities.Add(ce);
                }

                foreach (var ent in entities)
                {
                    var grid = ent as MyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;
                    if (!OwnedBy(grid, identityId)) continue;

                    AddGridInventories(grid, found);
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetTradeInventories failed: " + e.Message);
            }
            return found;
        }

        /// <summary>
        /// Add a grid's tradeable inventories.
        ///
        /// Two modes, and which one applies is the player's choice rather
        /// than a setting:
        ///
        ///   TAGGED - if any inventory block on the grid carries the trade
        ///   tag, ONLY those are used. That is the precise mode, and it is
        ///   what makes sorters work: point a sorter at the tagged
        ///   container and you have said exactly what is for sale and where
        ///   purchases should land, with the rest of the base untouched.
        ///
        ///   OTHERWISE - every storage block on the grid. That is the
        ///   convenient mode, and it means the thing works the first time
        ///   somebody tries it without reading anything.
        /// </summary>
        private static void AddGridInventories(MyCubeGrid grid, List<IMyInventory> into)
        {
            var fats = grid.GetFatBlocks();

            // One pass to find out whether this grid has been marked up.
            bool tagged = false;
            for (int i = 0; i < fats.Count && !tagged; i++)
            {
                var term = fats[i] as IMyTerminalBlock;
                if (term == null) continue;

                var ent = fats[i] as IMyEntity;
                if (ent == null || !ent.HasInventory) continue;

                if (term.CustomName != null &&
                    term.CustomName.IndexOf(TradeTag, StringComparison.OrdinalIgnoreCase) >= 0)
                    tagged = true;
            }

            for (int i = 0; i < fats.Count; i++)
            {
                var ent = fats[i] as IMyEntity;
                if (ent == null || !ent.HasInventory) continue;

                var cube = fats[i] as IMyCubeBlock;

                if (tagged)
                {
                    var term = fats[i] as IMyTerminalBlock;
                    if (term == null || term.CustomName == null) continue;
                    if (term.CustomName.IndexOf(TradeTag, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                }
                else if (cube != null && !IsStorage(cube)) continue;

                for (int k = 0; k < ent.InventoryCount; k++)
                {
                    var inv = ent.GetInventory(k);
                    if (inv == null || into.Contains(inv)) continue;
                    into.Add(inv);
                }
            }
        }

        /// <summary>Whether a grid belongs to this player, or to their faction.</summary>
        private static bool OwnedBy(IMyCubeGrid grid, long identityId)
        {
            if (grid.BigOwners == null || grid.BigOwners.Count == 0) return false;

            for (int i = 0; i < grid.BigOwners.Count; i++)
                if (grid.BigOwners[i] == identityId) return true;

            try
            {
                var factions = MyAPIGateway.Session != null ? MyAPIGateway.Session.Factions : null;
                if (factions == null) return false;

                var mine = factions.TryGetPlayerFaction(identityId);
                if (mine == null) return false;

                for (int i = 0; i < grid.BigOwners.Count; i++)
                {
                    var theirs = factions.TryGetPlayerFaction(grid.BigOwners[i]);
                    if (theirs != null && theirs.FactionId == mine.FactionId) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Marks a block as a trade endpoint. Deliberately the same tag the
        /// screens use - a player learns one word, and a container named
        /// "Loading Bay [HOPE]" reads as what it is.
        /// </summary>
        public const string TradeTag = "[HOPE]";

        /// <summary>Metres from the player that goods may be drawn from. Set from config.</summary>
        public static double TradeReachMetres = 150.0;

        /// <summary>
        /// Whether a block is somewhere goods belong. Cargo containers and
        /// connectors yes; a reactor's fuel slot or a refinery's input no.
        /// </summary>
        private static bool IsStorage(IMyCubeBlock block)
        {
            return block is IMyCargoContainer ||
                   block is IMyShipConnector ||
                   block is IMyCockpit;
        }

        /// <summary>Whether trade reaches past the suit into the ship. Set from config.</summary>
        public static bool TradeUsesShip = true;

        /// <summary>Total of an item across every inventory a trade may use.</summary>
        public static int CountTradeItems(long identityId, string item)
        {
            MyDefinitionId id;
            if (!TryResolveItem(item, out id)) return 0;

            int total = 0;
            try
            {
                var invs = GetTradeInventories(identityId);
                for (int i = 0; i < invs.Count; i++)
                    total += (int)invs[i].GetItemAmount(id);
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "CountTradeItems failed: " + e.Message);
            }
            return total;
        }

        /// <summary>
        /// Put goods into the player's reach, suit first then the ship.
        /// Returns how many actually fitted - the caller charges for that
        /// and no more.
        /// </summary>
        public static int GiveToTrade(long identityId, string item, int amount)
        {
            if (amount <= 0) return 0;

            MyDefinitionId id;
            if (!TryResolveItem(item, out id)) return 0;

            int placed = 0;
            try
            {
                var ob = MyObjectBuilderSerializer.CreateNewObject(id) as MyObjectBuilder_PhysicalObject;
                if (ob == null) return 0;

                var invs = GetTradeInventories(identityId);
                for (int i = 0; i < invs.Count && placed < amount; i++)
                {
                    var inv = invs[i];
                    if (inv == null) continue;

                    // Largest chunk that fits, by halving. Volume is the
                    // limit, not count, and asking is cheaper than failing.
                    int lo = 0, hi = amount - placed;
                    while (lo < hi)
                    {
                        int mid = lo + (hi - lo + 1) / 2;
                        if (inv.CanItemsBeAdded((MyFixedPoint)mid, id)) lo = mid;
                        else hi = mid - 1;
                    }
                    if (lo <= 0) continue;

                    inv.AddItems((MyFixedPoint)lo, ob);
                    placed += lo;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GiveToTrade failed: " + e.Message);
            }
            return placed;
        }

        /// <summary>Take goods from the player's reach, suit first then the ship.</summary>
        public static int TakeFromTrade(long identityId, string item, int amount)
        {
            if (amount <= 0) return 0;

            MyDefinitionId id;
            if (!TryResolveItem(item, out id)) return 0;

            int taken = 0;
            try
            {
                var invs = GetTradeInventories(identityId);
                for (int i = 0; i < invs.Count && taken < amount; i++)
                {
                    var inv = invs[i];
                    if (inv == null) continue;

                    int here = (int)inv.GetItemAmount(id);
                    if (here <= 0) continue;

                    int want = Math.Min(here, amount - taken);

                    var items = new List<VRage.Game.ModAPI.Ingame.MyInventoryItem>();
                    inv.GetItems(items);

                    for (int k = 0; k < items.Count && want > 0; k++)
                    {
                        var it = items[k];
                        if (it.Type.TypeId != id.TypeId.ToString() ||
                            it.Type.SubtypeId != id.SubtypeName) continue;

                        int chunk = (int)Math.Min((double)want, (double)it.Amount);
                        if (chunk <= 0) continue;

                        inv.RemoveItemsAt(k, (MyFixedPoint)chunk);
                        taken += chunk;
                        want -= chunk;
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TakeFromTrade failed: " + e.Message);
            }
            return taken;
        }

        /// <summary>
        /// What the trade can currently see, named. Used in every refusal,
        /// because "you are not carrying any iron" is useless when the iron
        /// is forty metres away in a container the mod did not look in.
        /// </summary>
        public static string DescribeTradeReach(long identityId)
        {
            var invs = GetTradeInventories(identityId);
            if (invs.Count == 0) return "nowhere";
            if (invs.Count == 1) return "your suit";

            var names = new List<string>();
            bool tagged = false;

            try
            {
                Vector3D at;
                if (TryGetPlayerPosition(identityId, out at))
                {
                    var sphere = new BoundingSphereD(at, TradeReachMetres);
                    var near = MyAPIGateway.Entities.GetEntitiesInSphere(ref sphere);

                    if (near != null)
                    {
                        foreach (var ent in near)
                        {
                            var grid = ent as IMyCubeGrid;
                            if (grid == null || grid.MarkedForClose) continue;
                            if (!OwnedBy(grid, identityId)) continue;

                            string n = grid.CustomName ?? grid.DisplayName;
                            if (!string.IsNullOrEmpty(n) && !names.Contains(n)) names.Add(n);
                        }
                    }
                }

                long controlled;
                string gridName;
                if (TryGetGridUnderPlayer(identityId, out controlled, out gridName) &&
                    !string.IsNullOrEmpty(gridName) && !names.Contains(gridName))
                    names.Add(gridName);

                tagged = AnyTagged(identityId);
            }
            catch { }

            if (names.Count == 0) return "your suit";

            var sb = new StringBuilder("your suit");
            for (int i = 0; i < names.Count && i < 3; i++)
                sb.Append(i == 0 ? " and '" : ", '").Append(names[i]).Append("'");

            if (names.Count > 3) sb.Append(" +" + (names.Count - 3) + " more");
            if (tagged) sb.Append(" (" + TradeTag + " blocks only)");

            return sb.ToString();
        }

        /// <summary>Whether anything in reach has been marked up with the trade tag.</summary>
        private static bool AnyTagged(long identityId)
        {
            try
            {
                Vector3D at;
                if (!TryGetPlayerPosition(identityId, out at)) return false;

                var sphere = new BoundingSphereD(at, TradeReachMetres);
                var near = MyAPIGateway.Entities.GetEntitiesInSphere(ref sphere);
                if (near == null) return false;

                foreach (var ent in near)
                {
                    var grid = ent as MyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;
                    if (!OwnedBy(grid, identityId)) continue;

                    var fats = grid.GetFatBlocks();
                    for (int i = 0; i < fats.Count; i++)
                    {
                        var term = fats[i] as IMyTerminalBlock;
                        var e = fats[i] as IMyEntity;
                        if (term == null || e == null || !e.HasInventory) continue;

                        if (term.CustomName != null &&
                            term.CustomName.IndexOf(TradeTag,
                                StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        
        
        
        /// <summary>
        /// Turn a station's store block into a shop FRONT rather than a
        /// shop: rename it, write the catalogue into its detail text and
        /// onto any screen on the grid, and REMOVE every buyable offer.
        ///
        /// That last part is not tidiness. An offer left on the block is
        /// purchasable with Space Engineers credits, which would quietly
        /// undercut the entire currency.
        /// </summary>
        /// <summary>
        /// The name a player puts on a panel to volunteer it as a price
        /// board. Matched case-insensitively, anywhere in the name, so
        /// "Hangar LCD [HOPE]" works as well as "[HOPE]".
        /// </summary>
        public const string StoreFrontMarker = "[HOPE]";

        private static bool HasStoreFrontMarker(IMyTerminalBlock block)
        {
            try
            {
                if (block == null) return false;
                var name = block.CustomName ?? "";
                return name.IndexOf(StoreFrontMarker, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }

        /// <summary>
        /// Publish a station's catalogue onto its own grid.
        ///
        /// modOwned says whether this grid is one the MOD SPAWNED, and it
        /// governs how destructive this is allowed to be. On our own prefab
        /// the block is furniture: clear its vanilla offers so they cannot
        /// compete with ours, rename it, fill its CustomData. On anything
        /// else - an abandoned outpost, a vanilla economy station, anything
        /// adopted - none of that is ours to do, so the catalogue is MERGED
        /// into CustomData inside a delimited section and the block keeps
        /// its name, its offers and whatever text was already there.
        ///
        /// The distinction was missing before v0.34.0 and everything was
        /// treated as ours. Combined with adoption having no owner check,
        /// that meant a player's own shop could be adopted and then stripped
        /// of every offer they had configured.
        /// </summary>
        public static bool WriteStoreFront(List<long> gridEntityIds, string title, string catalogue,
                                           bool modOwned)
        {
            bool wrote = false;
            try
            {
                for (int g = 0; g < gridEntityIds.Count; g++)
                {
                    IMyEntity ent;
                    if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityIds[g], out ent)) continue;

                    var grid = ent as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;

                    var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                    if (sys == null) continue;

                    var stores = new List<IMyStoreBlock>();
                    sys.GetBlocksOfType(stores);

                    for (int i = 0; i < stores.Count; i++)
                    {
                        var store = stores[i];
                        if (store == null) continue;

                        // Vanilla offers are cleared ONLY on our own hulls,
                        // where they are part of the prefab and would sell
                        // for credits alongside a catalogue priced in HOPE.
                        // On somebody else's block they are somebody else's
                        // work, and deleting them was destroying player
                        // configuration on every economy tick.
                        if (modOwned)
                        {
                            var items = new List<IMyStoreItem>();
                            store.GetStoreItems(items);
                            for (int k = 0; k < items.Count; k++)
                                if (items[k] != null) store.RemoveStoreItem(items[k]);
                        }

                        var term = store as IMyTerminalBlock;
                        if (term != null)
                        {
                            if (modOwned)
                            {
                                if (!string.IsNullOrEmpty(title)) term.CustomName = title;
                                term.CustomData = catalogue ?? "";
                            }
                            else
                            {
                                // Merge, never overwrite. CustomData on a
                                // block we did not build may be a script
                                // config, and the mod already owns a merge
                                // that preserves foreign text byte for byte -
                                // the same one /hope whois writes orders
                                // with. Use it rather than inventing a
                                // second, worse one.
                                term.CustomData = GridBrain.MergeText(term.CustomData, catalogue ?? "");
                            }
                        }
                        wrote = true;
                    }

                    // LCD panels.
                    //
                    // On our own station every panel is ours and gets the
                    // catalogue. On anything else a panel is a thing a player
                    // set up, so it has to ASK: put the marker in its name
                    // and it becomes a price board, leave it alone and it
                    // stays exactly as it was. Writing to all of them was
                    // wiping people's displays.
                    var panels = new List<IMyTextPanel>();
                    sys.GetBlocksOfType(panels);
                    for (int i = 0; i < panels.Count; i++)
                    {
                        var panel = panels[i];
                        if (panel == null) continue;

                        if (!modOwned && !HasStoreFrontMarker(panel)) continue;

                        panel.WriteText(catalogue ?? "", false);
                        wrote = true;
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "WriteStoreFront failed: " + e.Message);
            }
            return wrote;
        }

        /// <summary>
        /// Write a snapshot into every block on these grids whose name
        /// carries the tag.
        ///
        /// This exists because a programmable block CANNOT see this mod. PB
        /// scripts run in the Ingame sandbox: no MyAPIGateway, no session
        /// components, no reaching across to a mod's types. CustomData is
        /// one of the few things both sides can touch, so it is the seam.
        ///
        /// Returns how many blocks were written to.
        /// </summary>
        public static int PublishToTaggedBlocks(List<long> gridEntityIds, string tag, string text)
        {
            if (gridEntityIds == null || string.IsNullOrEmpty(tag)) return 0;

            int written = 0;
            try
            {
                for (int g = 0; g < gridEntityIds.Count; g++)
                {
                    IMyEntity ent;
                    if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityIds[g], out ent)) continue;

                    var grid = ent as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;

                    var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                    if (sys == null) continue;

                    var blocks = new List<IMyTerminalBlock>();
                    sys.GetBlocks(blocks);

                    for (int i = 0; i < blocks.Count; i++)
                    {
                        var b = blocks[i];
                        if (b == null || string.IsNullOrEmpty(b.CustomName)) continue;
                        if (b.CustomName.IndexOf(tag, StringComparison.OrdinalIgnoreCase) < 0) continue;

                        b.CustomData = text ?? "";
                        written++;
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "PublishToTaggedBlocks failed: " + e.Message);
            }
            return written;
        }

        // --------------------------------------------------------------
        //  Player shops - REAL stock
        //
        //  An NPC station's warehouse is a number this mod keeps. A player
        //  shop is the opposite: what is for sale is whatever is actually
        //  sitting in the owner's crates, and selling it takes it out of
        //  them. That is what makes it their shop rather than a listing.
        //
        //  Conveyor connectivity is IRRELEVANT here, which is worth saying
        //  out loud after the week we had with store blocks. The game's buy
        //  path needed a conveyor because IT was moving the goods. We move
        //  them ourselves, straight between inventories, so a container
        //  bolted on anywhere counts.
        // --------------------------------------------------------------

        private static List<IMyInventory> GetGridCargo(long gridEntityId)
        {
            var found = new List<IMyInventory>();
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return found;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return found;

                var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                if (sys == null) return found;

                var cargo = new List<IMyCargoContainer>();
                sys.GetBlocksOfType(cargo);

                for (int i = 0; i < cargo.Count; i++)
                {
                    var e = cargo[i] as IMyEntity;
                    if (e == null || !e.HasInventory) continue;

                    var inv = e.GetInventory(0);
                    if (inv != null) found.Add(inv);
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetGridCargo failed: " + e.Message);
            }
            return found;
        }

        /// <summary>
        /// How many of an item a shop grid holds. -1 when the grid cannot be
        /// read - unknown, NOT empty. A shop whose grid is unloaded must
        /// look shut rather than sold out.
        /// </summary>
        public static int GetGridStock(long gridEntityId, string item)
        {
            MyDefinitionId id;
            if (!TryResolveItem(item, out id)) return 0;

            var invs = GetGridCargo(gridEntityId);
            if (invs.Count == 0) return -1;

            int total = 0;
            for (int i = 0; i < invs.Count; i++) total += (int)invs[i].GetItemAmount(id);
            return total;
        }

        /// <summary>Take goods out of a shop's crates. Returns what was taken.</summary>
        public static int TakeFromGrid(long gridEntityId, string item, int amount)
        {
            if (amount <= 0) return 0;

            MyDefinitionId id;
            if (!TryResolveItem(item, out id)) return 0;

            try
            {
                var invs = GetGridCargo(gridEntityId);
                int left = amount;

                for (int i = 0; i < invs.Count && left > 0; i++)
                {
                    int here = (int)invs[i].GetItemAmount(id);
                    if (here <= 0) continue;

                    int take = here < left ? here : left;
                    invs[i].RemoveItemsOfType((MyFixedPoint)take, id, MyItemFlags.None, false);
                    left -= take;
                }
                return amount - left;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TakeFromGrid failed: " + e.Message);
                return 0;
            }
        }

        /// <summary>Put goods into a shop's crates. Returns what fitted.</summary>
        public static int GiveToGrid(long gridEntityId, string item, int amount)
        {
            if (amount <= 0) return 0;

            MyDefinitionId id;
            if (!TryResolveItem(item, out id)) return 0;

            try
            {
                var invs = GetGridCargo(gridEntityId);
                if (invs.Count == 0) return 0;

                var ob = MyObjectBuilderSerializer.CreateNewObject(id) as MyObjectBuilder_PhysicalObject;
                if (ob == null) return 0;

                int left = amount;
                for (int i = 0; i < invs.Count && left > 0; i++)
                {
                    int lo = 0, hi = left;
                    while (lo < hi)
                    {
                        int mid = lo + (hi - lo + 1) / 2;
                        if (invs[i].CanItemsBeAdded((MyFixedPoint)mid, id)) lo = mid;
                        else hi = mid - 1;
                    }
                    if (lo <= 0) continue;

                    invs[i].AddItems((MyFixedPoint)lo, ob);
                    left -= lo;
                }
                return amount - left;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GiveToGrid failed: " + e.Message);
                return 0;
            }
        }

        // ==============================================================
        //  FLEET COMMAND
        //
        //  Six calls, and between them they answer every question the
        //  command layer cannot answer for itself: is this grid yours, is
        //  anybody flying it, where is the waypoint you named, and how do I
        //  draw a marker only YOU can see.
        // ==============================================================

        /// <summary>
        /// Whether this identity may command this grid: they own it, or
        /// their faction does.
        ///
        /// Read off the BLOCKS rather than off the grid, because a grid's
        /// "owner" in Space Engineers is a derived thing and an unowned
        /// armour cube can drag it to nobody. What matters here is whether
        /// the working blocks answer to this player, so the test is the
        /// majority of owned blocks - a ship somebody has half-hacked is
        /// not one this mod should hand over on a technicality.
        /// </summary>
        public static bool GridOwnedBy(long gridEntityId, long identityId)
        {
            if (!IsServer || gridEntityId == 0L || identityId == 0L) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return false;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return false;

                long faction = 0L;
                var myFaction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(identityId);
                if (myFaction != null) faction = myFaction.FactionId;

                var blocks = new List<IMySlimBlock>();
                grid.GetBlocks(blocks, b => b != null && b.FatBlock != null);

                int owned = 0, total = 0;
                for (int i = 0; i < blocks.Count; i++)
                {
                    var fat = blocks[i].FatBlock;
                    if (fat == null || fat.OwnerId == 0L) continue;
                    total++;
                    if (fat.OwnerId == identityId) { owned++; continue; }
                    if (faction == 0L) continue;

                    var theirs = MyAPIGateway.Session.Factions.TryGetPlayerFaction(fat.OwnerId);
                    if (theirs != null && theirs.FactionId == faction) owned++;
                }

                if (total == 0) return false;          // nobody owns it at all
                return owned * 2 > total;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GridOwnedBy failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Whether somebody is sitting in it.
        ///
        /// This is a REFUSAL, not a detail. The cruise keeper writes linear
        /// velocity every couple of seconds; commanding an occupied cockpit
        /// would take the ship out from under whoever is flying it, on a
        /// loop, for as long as the order stood.
        /// </summary>
        /// <summary>
        /// Is this a large grid? False for a small grid, and for anything
        /// that cannot be found - large is the safer guess, because the
        /// large-grid cap is the lower of the two in most worlds and
        /// erring low means a ship that lags rather than one that
        /// judders against a limit it cannot pass.
        /// </summary>
        public static bool GridIsLarge(long gridEntityId)
        {
            try
            {
                if (gridEntityId == 0L) return true;

                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return true;

                var grid = ent as IMyCubeGrid;
                if (grid == null) return true;

                return grid.GridSizeEnum == MyCubeSize.Large;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GridIsLarge failed: " + e.Message);
                return true;
            }
        }

        public static bool GridIsPiloted(long gridEntityId)
        {
            if (gridEntityId == 0L) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return false;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return false;

                var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                if (sys == null) return false;

                var seats = new List<IMyShipController>();
                sys.GetBlocksOfType(seats);
                for (int i = 0; i < seats.Count; i++)
                {
                    var seat = seats[i];
                    if (seat == null || seat.MarkedForClose) continue;
                    if (seat.IsUnderControl) return true;
                }
                return false;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GridIsPiloted failed: " + e.Message);
                return true;      // fail CLOSED: refuse the order rather than fight a pilot
            }
        }

        /// <summary>
        /// The names on a player's own GPS list.
        ///
        /// These are the waypoints an order can name. A player made them,
        /// named them and can see them - which is as close to clicking a
        /// minimap as this game gets.
        /// </summary>
        public static List<string> ListPlayerGps(long identityId)
        {
            var names = new List<string>();
            if (identityId == 0L) return names;

            try
            {
                var list = MyAPIGateway.Session.GPS.GetGpsList(identityId);
                if (list == null) return names;
                for (int i = 0; i < list.Count; i++)
                {
                    var g = list[i];
                    if (g == null || string.IsNullOrEmpty(g.Name)) continue;
                    if (g.Name.StartsWith(FleetMarkerPrefix, StringComparison.Ordinal)) continue;
                    if (!names.Contains(g.Name)) names.Add(g.Name);
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ListPlayerGps failed: " + e.Message);
            }
            return names;
        }

        /// <summary>
        /// Where one of them is. Matched loosely, because a player typing a
        /// waypoint name into chat will not reproduce their own capitals.
        /// </summary>
        public static bool TryGetPlayerGps(long identityId, string name, out Vector3D at)
        {
            at = Vector3D.Zero;
            if (identityId == 0L || string.IsNullOrEmpty(name)) return false;

            try
            {
                var list = MyAPIGateway.Session.GPS.GetGpsList(identityId);
                if (list == null) return false;

                // Exact first, then a prefix, then anything containing it.
                for (int pass = 0; pass < 3; pass++)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        var g = list[i];
                        if (g == null || string.IsNullOrEmpty(g.Name)) continue;
                        if (g.Name.StartsWith(FleetMarkerPrefix, StringComparison.Ordinal)) continue;

                        bool hit =
                            pass == 0 ? string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase) :
                            pass == 1 ? g.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase) :
                                        g.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!hit) continue;

                        at = g.Coords;
                        return at.IsValid();
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TryGetPlayerGps failed: " + e.Message);
            }
            return false;
        }

        /// <summary>Marks the GPS entries this mod owns, so they can be
        /// cleaned up without touching a player's own waypoints.</summary>
        public const string FleetMarkerPrefix = "> ";

        /// <summary>
        /// Draw, move or remove one player's marker for one commanded ship.
        ///
        /// Per-identity, which is what makes this multiplayer-safe with no
        /// client mod and no new network path: the game replicates a GPS to
        /// the one player it belongs to and nobody else sees another
        /// commander's fleet cluttering their HUD.
        /// </summary>
        public static bool SetFleetMarker(long identityId, string key, string label,
                                          Vector3D at, bool show)
        {
            if (!IsServer || identityId == 0L || string.IsNullOrEmpty(key)) return false;

            try
            {
                string name = FleetMarkerPrefix + key;
                var list = MyAPIGateway.Session.GPS.GetGpsList(identityId);
                IMyGps found = null;
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        var g = list[i];
                        if (g == null || g.Name == null) continue;
                        if (string.Equals(g.Name, name, StringComparison.Ordinal)) { found = g; break; }
                    }
                }

                if (!show)
                {
                    if (found != null) MyAPIGateway.Session.GPS.RemoveGps(identityId, found);
                    return true;
                }

                if (!at.IsValid()) return false;

                if (found == null)
                {
                    var made = MyAPIGateway.Session.GPS.Create(name, label ?? "", at, true, false);
                    if (made == null) return false;
                    MyAPIGateway.Session.GPS.AddGps(identityId, made);
                    return true;
                }

                found.Coords = at;
                found.Description = label ?? "";
                MyAPIGateway.Session.GPS.ModifyGps(identityId, found);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "SetFleetMarker failed: " + e.Message);
                return false;
            }
        }

        /// <summary>Take every marker this mod put on one player's list back
        /// off it. Used when they release a ship and on shutdown.</summary>
        public static int ClearFleetMarkers(long identityId)
        {
            if (!IsServer || identityId == 0L) return 0;
            int removed = 0;
            try
            {
                var list = MyAPIGateway.Session.GPS.GetGpsList(identityId);
                if (list == null) return 0;

                // Copy first: removing while enumerating the live list is
                // how a cleanup silently skips half of what it meant to do.
                var doomed = new List<IMyGps>();
                for (int i = 0; i < list.Count; i++)
                {
                    var g = list[i];
                    if (g == null || g.Name == null) continue;
                    if (g.Name.StartsWith(FleetMarkerPrefix, StringComparison.Ordinal))
                        doomed.Add(g);
                }
                for (int i = 0; i < doomed.Count; i++)
                {
                    MyAPIGateway.Session.GPS.RemoveGps(identityId, doomed[i]);
                    removed++;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ClearFleetMarkers failed: " + e.Message);
            }
            return removed;
        }

        public static bool TryGetGridInfo(long gridEntityId, out Vector3D position, out string name)
        {
            position = Vector3D.Zero;
            name = "";
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return false;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return false;

                position = grid.GetPosition();
                name = grid.CustomName ?? grid.DisplayName ?? "";
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TryGetGridInfo failed: " + e.Message);
                return false;
            }
        }

        // ==============================================================
        //  GUNNERY - driving weapons, and knowing when not to
        //
        //  THE STAND-DOWN RULE IS THE FIRST THING IN THIS SECTION because
        //  it is the thing that must never be forgotten. Other mods make
        //  weapons their whole subject. WeaponCore replaces Keen's
        //  targeting outright. If this mod also drives a turret, the two
        //  take turns overwriting each other every tick and the result is
        //  worse than either alone - a turret that stutters between two
        //  minds and hits nothing.
        //
        //  So: when anything else is driving the guns, this does nothing
        //  at all, says so once, and gets out of the way. Same promise as
        //  MES, Rich HUD and Vanilla+, kept the same way.
        //
        //  THIS IS SETTLED POLICY, not a temporary limitation. The
        //  question of whether this mod should take over the weapons a
        //  framework provides - and remove the need for it - was asked
        //  and answered NO, for two reasons that are not going to change:
        //  those weapons' behaviour is that framework's own code and
        //  definitions, under a licence this mod will not build on; and
        //  reimplementing it would be larger than this entire mod and
        //  would break the one rule the codebase has.
        //
        //  What this mod does instead is make VANILLA weapons good, so
        //  that a world without a framework is not a lesser world. That
        //  is a goal we can reach on our own, with no dependency in
        //  either direction, which is the whole doctrine.
        //
        //  HOW STAND-DOWN IS DECIDED, AND WHY IT IS NOT A LIST OF IDS.
        //
        //  A workshop id is the obvious check and the weakest one. A
        //  framework ships under several ids, gets reuploaded, gets copied
        //  locally for a server, and the id changes while the behaviour
        //  does not. EncounterConfig already says this about content
        //  gates, in those words, and it is just as true here.
        //
        //  So the primary check asks the BLOCK, not the mod list: a
        //  turret whose own AI is not running is a turret somebody else
        //  is flying. That covers a weapon framework, a player in the
        //  seat, and a case nobody has thought of yet, and it needs no
        //  number to be right.
        //
        //  The id list is kept as well, because a server owner may know
        //  something this code does not. It ships EMPTY on purpose. A
        //  number typed from memory that turns out to be the wrong mod
        //  would stand this feature down in worlds that wanted it, and
        //  silently - which is worse than not having the list.
        // ==============================================================

        /// <summary>
        /// True when something other than this mod is driving this
        /// turret, and it must be left alone.
        ///
        /// READ-ONLY BY DESIGN. AIEnabled is a getter on a turret, so this
        /// observes rather than asserts: false means the turret's own
        /// targeting is not running, and the only honest response to that
        /// is to keep our hands off it.
        /// </summary>
        private static bool SomebodyElseIsDriving(IMyTerminalBlock block)
        {
            var turret = block as Sandbox.ModAPI.Ingame.IMyLargeTurretBase;
            if (turret == null) return false;
            try { return !turret.AIEnabled || turret.IsUnderControl; }
            catch { return true; }   // cannot tell - assume not ours
        }

        /// <summary>Workshop ids a server owner has declared as weapon
        /// frameworks. Empty by default; see the note above.</summary>
        public static ulong[] WeaponFrameworkModIds = new ulong[0];

        /// <summary>What the subscriber chose. Pushed from config; the
        /// decision itself is Fleet.MayDriveWeapons, which is pure.</summary>
        public static Fleet.WeaponControl WeaponControl = Fleet.WeaponControl.Auto;

        private static bool _weaponStandDownLogged;

        /// <summary>
        /// Is a weapon framework installed in this world? Logged ONCE when
        /// it first answers true, because a feature that silently does
        /// nothing is the thing this codebase keeps having to apologise
        /// for.
        /// </summary>
        public static bool WeaponFrameworkInstalled
        {
            get
            {
                bool present = HasAnyWorkshopMod(WeaponFrameworkModIds);
                if (present && !_weaponStandDownLogged)
                {
                    _weaponStandDownLogged = true;
                    Log(LogLevel.Info, "A weapon framework is installed. This mod will " +
                                       "not drive any weapon block; stance is recorded " +
                                       "but not applied.");
                }
                return present;
            }
        }

        /// <summary>
        /// Apply a stance to every weapon on one grid.
        ///
        /// Returns how many blocks it actually reached, which is the
        /// number the player is told - "hold fire" that moved nothing and
        /// "hold fire" that switched off eleven turrets must not read the
        /// same.
        ///
        /// SUBGRIDS ARE INCLUDED. A turret on a rotor is on a different
        /// grid to the hull it is bolted to, and a player who told their
        /// ship to hold fire did not mean "except the ones on rotors".
        /// </summary>
        public static int ApplyStance(long gridEntityId, Fleet.WeaponPolicy policy,
                                      out bool standDown)
        {
            standDown = false;
            int touched = 0;
            try
            {
                if (!Fleet.MayDriveWeapons(WeaponControl, WeaponFrameworkInstalled))
                { standDown = true; return 0; }

                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return 0;
                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return 0;

                var grids = new List<IMyCubeGrid>();
                MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, grids);
                if (grids.Count == 0) grids.Add(grid);

                var guns = new List<IMySlimBlock>();
                for (int g = 0; g < grids.Count; g++)
                {
                    var sub = grids[g];
                    if (sub == null || sub.MarkedForClose) continue;

                    guns.Clear();
                    sub.GetBlocks(guns, b => b != null && b.FatBlock is IMyUserControllableGun);

                    for (int i = 0; i < guns.Count; i++)
                    {
                        var fat = guns[i].FatBlock as IMyTerminalBlock;
                        if (fat == null || fat.MarkedForClose) continue;
                        if (SomebodyElseIsDriving(fat)) continue;
                        if (ApplyPolicyToWeapon(fat, policy)) touched++;
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ApplyStance on grid " + gridEntityId +
                                   " failed: " + e.Message);
            }
            return touched;
        }

        /// <summary>
        /// One weapon, one policy.
        ///
        /// THE FLAGS ARE SET BEFORE Enabled, and that order matters on the
        /// way back from hold fire: a turret switched on with last week's
        /// target flags would get one tick to shoot a neutral before the
        /// flags landed. Cheap to get right, impossible to notice wrong.
        /// </summary>
        private static bool ApplyPolicyToWeapon(IMyTerminalBlock block,
                                                Fleet.WeaponPolicy policy)
        {
            try
            {
                if (policy.TouchFlags)
                {
                    var turret = block as Sandbox.ModAPI.Ingame.IMyLargeTurretBase;
                    if (turret != null)
                    {
                        turret.TargetEnemies = policy.TargetEnemies;
                        turret.TargetNeutrals = policy.TargetNeutrals;
                    }
                }

                var func = block as IMyFunctionalBlock;
                if (func != null) func.Enabled = policy.Enabled;
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "Could not set weapon '" + (block.CustomName ?? "?") +
                                   "': " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Set whether a grid's turrets shoot people they have no quarrel
        /// with, across the whole mechanical group.
        ///
        /// WHY THE MOD TOUCHES THIS AT ALL. Several of the game's own
        /// prefabs carry TargetNeutrals TRUE - Keen spawns them as
        /// hostiles, so that is right for Keen. This mod spawns them as
        /// traffic belonging to factions a player can have standing with,
        /// and a neutral standing that gets you shot at makes standing
        /// meaningless.
        ///
        /// Weapons somebody else is driving are left alone, the same test
        /// the fleet stance uses. Returns how many turrets were changed.
        /// </summary>
        public static int SetTurretNeutralTargeting(long gridEntityId, bool targetNeutrals)
        {
            int changed = 0;
            try
            {
                IMyEntity ent;
                if (gridEntityId == 0L ||
                    !MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return 0;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return 0;

                var grids = new List<IMyCubeGrid>();
                MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, grids);
                if (grids.Count == 0) grids.Add(grid);

                var guns = new List<IMySlimBlock>();
                for (int g = 0; g < grids.Count; g++)
                {
                    var sub = grids[g];
                    if (sub == null || sub.MarkedForClose) continue;

                    guns.Clear();
                    sub.GetBlocks(guns, b => b != null && b.FatBlock is IMyUserControllableGun);

                    for (int i = 0; i < guns.Count; i++)
                    {
                        var fat = guns[i].FatBlock as IMyTerminalBlock;
                        if (fat == null || fat.MarkedForClose) continue;
                        if (SomebodyElseIsDriving(fat)) continue;

                        var turret = fat as Sandbox.ModAPI.Ingame.IMyLargeTurretBase;
                        if (turret == null) continue;
                        if (turret.TargetNeutrals == targetNeutrals) continue;

                        turret.TargetNeutrals = targetNeutrals;
                        changed++;
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "SetTurretNeutralTargeting on grid " + gridEntityId +
                                   " failed: " + e.Message);
            }
            return changed;
        }

        /// <summary>How many weapon blocks one grid group carries. Used by
        /// the probe, and by the reply when a stance reaches nothing.</summary>
        public static int CountWeapons(long gridEntityId)
        {
            int n = 0;
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return 0;
                var grid = ent as IMyCubeGrid;
                if (grid == null) return 0;

                var grids = new List<IMyCubeGrid>();
                MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, grids);
                if (grids.Count == 0) grids.Add(grid);

                var guns = new List<IMySlimBlock>();
                for (int g = 0; g < grids.Count; g++)
                {
                    if (grids[g] == null || grids[g].MarkedForClose) continue;
                    guns.Clear();
                    grids[g].GetBlocks(guns, b => b != null && b.FatBlock is IMyUserControllableGun);
                    n += guns.Count;
                }
            }
            catch { }
            return n;
        }

        /// <summary>One block's outgoing request, with who is asking.</summary>
        public struct BlockRequest
        {
            public long BlockEntityId;
            public long OwnerIdentityId;
            public string Text;
        }

        /// <summary>
        /// Collect requests a programmable block has posted for us.
        ///
        /// The tag is DIFFERENT from the snapshot tag on purpose. The mod
        /// overwrites the snapshot block's CustomData every interval, so a
        /// script writing a request into the same block would have it
        /// erased mid-sentence. Two mailboxes, one each way.
        ///
        /// OwnerIdentityId is the block's owner, and it is the only thing
        /// that decides whose wallet a request spends. A script cannot ask
        /// for somebody else's money by writing a name into a string.
        /// </summary>
        public static List<BlockRequest> ReadTaggedRequests(List<long> gridEntityIds, string tag)
        {
            var found = new List<BlockRequest>();
            if (gridEntityIds == null || string.IsNullOrEmpty(tag)) return found;

            try
            {
                for (int g = 0; g < gridEntityIds.Count; g++)
                {
                    IMyEntity ent;
                    if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityIds[g], out ent)) continue;

                    var grid = ent as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;

                    var sys = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                    if (sys == null) continue;

                    var blocks = new List<IMyTerminalBlock>();
                    sys.GetBlocks(blocks);

                    for (int i = 0; i < blocks.Count; i++)
                    {
                        var b = blocks[i];
                        if (b == null || string.IsNullOrEmpty(b.CustomName)) continue;
                        if (b.CustomName.IndexOf(tag, StringComparison.OrdinalIgnoreCase) < 0) continue;

                        string data = b.CustomData;
                        if (string.IsNullOrEmpty(data) || data.IndexOf("REQ|", StringComparison.Ordinal) < 0)
                            continue;

                        found.Add(new BlockRequest
                        {
                            BlockEntityId = b.EntityId,
                            OwnerIdentityId = b.OwnerId,
                            Text = data
                        });
                    }
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "ReadTaggedRequests failed: " + e.Message);
            }
            return found;
        }

        /// <summary>Reply into the block that asked.</summary>
        public static bool WriteBlockData(long blockEntityId, string text)
        {
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(blockEntityId, out ent)) return false;

                var block = ent as IMyTerminalBlock;
                if (block == null) return false;

                block.CustomData = text ?? "";
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "WriteBlockData failed: " + e.Message);
                return false;
            }
        }

        /// <summary>Every grid a player owns that we already know about, for polling.</summary>
        public static void CollectPlayerGrids(long identityId, List<long> into, double range)
        {
            try
            {
                Vector3D at;
                if (!TryGetPlayerPosition(identityId, out at)) return;

                var sphere = new BoundingSphereD(at, range);
                var found = MyAPIGateway.Entities.GetEntitiesInSphere(ref sphere);
                if (found == null) return;

                foreach (var ent in found)
                {
                    var grid = ent as IMyCubeGrid;
                    if (grid == null || grid.MarkedForClose) continue;
                    if (into.Contains(grid.EntityId)) continue;
                    into.Add(grid.EntityId);
                }
                found.Clear();
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "CollectPlayerGrids failed: " + e.Message);
            }
        }

        /// <summary>The grid a player is currently in control of, or 0.</summary>
        public static long GetControlledGrid(long identityId)
        {
            long id;
            string name;
            return TryGetGridUnderPlayer(identityId, out id, out name) ? id : 0L;
        }

        // --------------------------------------------------------------
        //  Entities
        // --------------------------------------------------------------

        public static bool TryGetGrid(long entityId, out GridInfo info)
        {
            info = default(GridInfo);
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(entityId, out ent)) return false;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return false;

                info = new GridInfo
                {
                    EntityId = grid.EntityId,
                    Name = grid.CustomName ?? grid.DisplayName ?? "grid",
                    Position = grid.GetPosition(),
                    BlockCount = GetBlockCount(grid),
                    IsStatic = grid.IsStatic,
                    OwnerIdentityId = (grid.BigOwners != null && grid.BigOwners.Count > 0)
                        ? grid.BigOwners[0] : 0L
                };
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "TryGetGrid failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Freeze grids in place. A static grid cannot fall, drift or be
        /// shoved, which is what a ground installation wants and what a ship
        /// does not.
        ///
        /// Concrete MyCubeGrid, because IMyCubeGrid.IsStatic is read-only in
        /// the ModAPI - the same reason GetBlockCount below reaches for the
        /// concrete type. Per-grid try/catch: a subgrid that refuses should not
        /// cost the rest of the encounter.
        /// </summary>
        private static void ConvertToStatic(List<IMyCubeGrid> grids)
        {
            for (int i = 0; i < grids.Count; i++)
            {
                try
                {
                    var concrete = grids[i] as MyCubeGrid;
                    if (concrete == null || concrete.IsStatic) continue;
                    concrete.ConvertToStatic();
                }
                catch (Exception e)
                {
                    Log(LogLevel.Warn, "ConvertToStatic failed: " + e.Message);
                }
            }
        }

        /// <summary>
        /// IMyCubeGrid exposes no block count. MyCubeGrid does. Isolated here so
        /// the concrete-type dependency lives in exactly one method.
        /// </summary>
        private static int GetBlockCount(IMyCubeGrid grid)
        {
            try
            {
                var concrete = grid as MyCubeGrid;
                return concrete == null ? 0 : concrete.BlocksCount;
            }
            catch { return 0; }
        }

        /// <summary>
        /// Whether any grid in a set still exists. An encounter is gone
        /// when all of its grids are, not when the first one is - a hunter
        /// that has lost a wing is still a hunter.
        /// </summary>
        public static bool AnyGridAlive(List<long> gridEntityIds)
        {
            if (gridEntityIds == null || gridEntityIds.Count == 0) return false;
            for (int i = 0; i < gridEntityIds.Count; i++)
                if (GridExists(gridEntityIds[i])) return true;
            return false;
        }

        public static bool GridExists(long entityId)
        {
            GridInfo ignored;
            return TryGetGrid(entityId, out ignored);
        }

        /// <summary>Closes a grid. Server only. Safe to call on an already-dead id.</summary>
        public static bool RemoveGrid(long entityId)
        {
            if (!IsServer) return false;
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(entityId, out ent)) return false;
                if (ent.MarkedForClose) return false;

                MyAPIGateway.Utilities.InvokeOnGameThread(() =>
                {
                    try { ent.Close(); }
                    catch (Exception ex) { Log(LogLevel.Warn, "Close failed: " + ex.Message); }
                });
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "RemoveGrid failed: " + e.Message);
                return false;
            }
        }

        /// <summary>Distance from a position to the nearest real player. double.MaxValue if none.</summary>
        public static double DistanceToNearestPlayer(Vector3D position)
        {
            double best = double.MaxValue;
            foreach (var p in GetPlayers(false))
            {
                double d = Vector3D.Distance(position, p.Position);
                if (d < best) best = d;
            }
            return best;
        }

        // --------------------------------------------------------------
        //  Persistence - sandbox variables travel with the save, so a
        //  world can move SP -> listen -> DS without losing state.
        // --------------------------------------------------------------

        public static bool SaveString(string key, string value)
        {
            if (!IsServer) return false;
            try
            {
                MyAPIGateway.Utilities.SetVariable(key, value);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "SaveString failed for '" + key + "': " + e.Message);
                return false;
            }
        }

        public static bool LoadString(string key, out string value)
        {
            value = null;
            try
            {
                return MyAPIGateway.Utilities.GetVariable(key, out value) && value != null;
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "LoadString failed for '" + key + "': " + e.Message);
                return false;
            }
        }

        public static bool RemoveKey(string key)
        {
            if (!IsServer) return false;
            try
            {
                MyAPIGateway.Utilities.RemoveVariable(key);
                return true;
            }
            catch { return false; }
        }

        // --------------------------------------------------------------
        //  Networking primitives - byte arrays only. Packet shapes live
        //  in the net module, not here.
        // --------------------------------------------------------------

        // --------------------------------------------------------------
        //  World storage files - an editable config on disk.
        //
        //  Verified signatures (API_REFERENCE.txt):
        //    TextReader ReadFileInWorldStorage(string file, Type callingType)
        //    TextWriter WriteFileInWorldStorage(string file, Type callingType)
        //    bool       FileExistsInWorldStorage(string file, Type callingType)
        //
        //  Files land in Saves\<world>\Storage\<mod folder>\ and travel with
        //  the save, so editing works the same in SP and on a server.
        // --------------------------------------------------------------

        public static bool WorldFileExists(string name)
        {
            try { return MyAPIGateway.Utilities.FileExistsInWorldStorage(name, typeof(GameBridge)); }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "WorldFileExists failed: " + e.Message);
                return false;
            }
        }

        public static bool WriteWorldFile(string name, string contents)
        {
            if (!IsServer) return false;
            try
            {
                using (var w = MyAPIGateway.Utilities.WriteFileInWorldStorage(name, typeof(GameBridge)))
                {
                    if (w == null) return false;
                    w.Write(contents);
                    w.Flush();
                }
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "WriteWorldFile('" + name + "') failed: " + e.Message);
                return false;
            }
        }

        public static bool ReadWorldFile(string name, out string contents)
        {
            contents = null;
            try
            {
                if (!WorldFileExists(name)) return false;
                using (var r = MyAPIGateway.Utilities.ReadFileInWorldStorage(name, typeof(GameBridge)))
                {
                    if (r == null) return false;
                    contents = r.ReadToEnd();
                }
                return !string.IsNullOrEmpty(contents);
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "ReadWorldFile('" + name + "') failed: " + e.Message);
                return false;
            }
        }

        /// <summary>XML round trip for the config file. Goes through Keen's
        /// serializer because System.Xml is not fully whitelisted for mods.</summary>
        public static string ToXml<T>(T obj)
        {
            try { return MyAPIGateway.Utilities.SerializeToXML(obj); }
            catch (Exception e)
            {
                Log(LogLevel.Error, "ToXml failed: " + e.Message);
                return null;
            }
        }

        public static bool TryFromXml<T>(string xml, out T obj)
        {
            obj = default(T);
            if (string.IsNullOrEmpty(xml)) return false;
            try
            {
                obj = MyAPIGateway.Utilities.SerializeFromXML<T>(xml);
                return obj != null;
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "TryFromXml failed: " + e.Message);
                return false;
            }
        }

        public static byte[] Serialize<T>(T obj)
        {
            try { return MyAPIGateway.Utilities.SerializeToBinary(obj); }
            catch (Exception e)
            {
                Log(LogLevel.Error, "Serialize failed: " + e.Message);
                return null;
            }
        }

        public static bool TryDeserialize<T>(byte[] data, out T obj)
        {
            obj = default(T);
            if (data == null || data.Length == 0) return false;
            try
            {
                // Not a typo: the read side is SerializeFromBinary, not
                // DeserializeFromBinary. Keen named it that way and never changed it.
                obj = MyAPIGateway.Utilities.SerializeFromBinary<T>(data);
                return obj != null;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "Deserialize failed: " + e.Message);
                return false;
            }
        }

        /// <summary>Secure handler gives us the sender's SteamID from the transport layer.</summary>
        public static bool RegisterHandler(ushort netId, Action<ushort, byte[], ulong, bool> handler)
        {
            try
            {
                MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(netId, handler);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "RegisterHandler failed: " + e.Message);
                return false;
            }
        }

        public static void UnregisterHandler(ushort netId, Action<ushort, byte[], ulong, bool> handler)
        {
            try { MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(netId, handler); }
            catch { }
        }

        public static void SendToServer(ushort netId, byte[] data)
        {
            try { MyAPIGateway.Multiplayer.SendMessageToServer(netId, data, true); }
            catch (Exception e) { Log(LogLevel.Warn, "SendToServer failed: " + e.Message); }
        }

        public static void SendToPlayer(ushort netId, byte[] data, ulong steamId)
        {
            try { MyAPIGateway.Multiplayer.SendMessageTo(netId, data, steamId, true); }
            catch (Exception e) { Log(LogLevel.Warn, "SendToPlayer failed: " + e.Message); }
        }

        /// <summary>
        /// Send to every client. Used only for gunfire, which is the one
        /// thing this mod produces that a player must SEE at the moment it
        /// happens rather than read about afterwards.
        ///
        /// Sent unreliable on purpose: a dropped tracer is a bullet you did
        /// not see, and a retransmitted one is a bullet you see late, which
        /// is worse. The damage is server-side and already authoritative -
        /// nothing about the outcome depends on this arriving.
        /// </summary>
        public static void SendToAll(ushort netId, byte[] data)
        {
            try { MyAPIGateway.Multiplayer.SendMessageToOthers(netId, data, false); }
            catch (Exception e) { Log(LogLevel.Warn, "SendToAll failed: " + e.Message); }
        }

        /// <summary>
        /// How far away a shot is worth telling clients about. Beyond this
        /// nobody could see the tracer anyway and the packet is waste.
        /// </summary>
        public const double ShotBroadcastRange = 900.0;

        /// <summary>Whether any player is close enough to see a shot.</summary>
        public static bool AnyPlayerNear(Vector3D point, double radius)
        {
            try
            {
                var players = new List<IMyPlayer>();
                MyAPIGateway.Players.GetPlayers(players);

                double r2 = radius * radius;
                for (int i = 0; i < players.Count; i++)
                {
                    var ch = players[i] == null ? null : players[i].Character;
                    if (ch == null || ch.MarkedForClose) continue;
                    if (Vector3D.DistanceSquared(ch.GetPosition(), point) <= r2) return true;
                }
                return false;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "AnyPlayerNear failed: " + e.Message);
                return false;
            }
        }

        // --------------------------------------------------------------
        //  Crime scene - who is taking what off whom
        //
        //  Two hooks, because there are two ways to rob a ship.
        //
        //  Grinding is caught through the damage system, where a grinder
        //  arrives as damage of type Grind with the attacker attached. That
        //  is the only place the game will tell us WHO, which is the whole
        //  question.
        //
        //  Taking cargo is caught by watching the holds of grids this mod
        //  spawned and noticing when they get lighter with a player nearby.
        //  There is no "player took an item" event to subscribe to, so the
        //  before/after difference is the evidence.
        // --------------------------------------------------------------

        /// <summary>One act of taking, as the bridge saw it.</summary>
        public struct TheftReport
        {
            /// <summary>Identity of the player responsible. 0 when unattributable.</summary>
            public long IdentityId;
            public string PlayerName;

            /// <summary>Grid that was robbed, and the faction that owned it.</summary>
            public long GridEntityId;
            public string Victim;

            /// <summary>Empty for a grind; Type/Subtype for cargo.</summary>
            public string Item;
            public int Amount;

            /// <summary>True when this was a grinder rather than an emptied hold.</summary>
            public bool Grinding;

            /// <summary>
            /// Where it happened. Carried on the report rather than looked
            /// up later because the grid may be gone by the time anybody
            /// asks - and "who saw this" is a question about the moment.
            /// </summary>
            public Vector3D Position;
        }

        private static Action<TheftReport> _onTheft;
        private static bool _damageHooked;

        /// <summary>
        /// Start watching for theft. The handler is called on the server
        /// thread during damage processing, so it must be cheap and must
        /// not throw - anything expensive belongs on the caller's own tick.
        /// </summary>
        public static bool WatchForTheft(Action<TheftReport> handler)
        {
            if (handler == null) return false;
            _onTheft = handler;

            if (_damageHooked) return true;

            try
            {
                var dmg = MyAPIGateway.Session != null ? MyAPIGateway.Session.DamageSystem : null;
                if (dmg == null) return false;

                // Priority 0 and a BEFORE handler, so this sees the event
                // even if something later cancels the damage. We never
                // modify the damage - reading is the entire purpose.
                dmg.RegisterBeforeDamageHandler(0, OnBeforeDamage);
                _damageHooked = true;
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "WatchForTheft failed: " + e.Message);
                return false;
            }
        }

        public static void StopWatchingForTheft()
        {
            // The damage system has no unregister. Dropping the callback is
            // the unhook: the handler stays subscribed but does nothing.
            _onTheft = null;
        }

        private static void OnBeforeDamage(object target, ref MyDamageInformation info)
        {
            try
            {
                var report = _onTheft;
                if (report == null) return;
                if (info.Type != MyDamageType.Grind) return;

                var slim = target as IMySlimBlock;
                if (slim == null || slim.CubeGrid == null) return;

                string victim = GetGridFactionTag(slim.CubeGrid.EntityId);
                if (string.IsNullOrEmpty(victim)) return;   // nobody owns it, nobody is wronged

                long identity;
                string name;
                if (!ResolveAttacker(info.AttackerId, out identity, out name)) return;

                report(new TheftReport
                {
                    IdentityId = identity,
                    PlayerName = name,
                    GridEntityId = slim.CubeGrid.EntityId,
                    Victim = victim,
                    Item = "",
                    Amount = 1,
                    Grinding = true,
                    Position = slim.CubeGrid.GridIntegerToWorld(slim.Position)
                });
            }
            catch
            {
                // Damage handlers run inside the game's own loop. An
                // exception here would be attributed to whatever was being
                // shot, so it is swallowed on purpose.
            }
        }

        /// <summary>
        /// Turn a damage AttackerId into a player.
        ///
        /// The id can be almost anything that dealt damage: the character
        /// holding the grinder, the grinder block, or the grid the block is
        /// on. All three have to lead back to the same person, or a player
        /// in a ship gets away with what a player on foot does not.
        /// </summary>
        private static bool ResolveAttacker(long attackerId, out long identityId, out string name)
        {
            identityId = 0L;
            name = "";
            if (attackerId == 0L) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(attackerId, out ent) || ent == null)
                    return false;

                // On foot.
                var character = ent as IMyCharacter;
                if (character != null)
                {
                    var player = PlayerOfCharacter(character);
                    if (player == null) return false;
                    identityId = player.IdentityId;
                    name = player.DisplayName ?? "";
                    return identityId != 0L;
                }

                // A block, or a grid. Either way, whoever owns it.
                long owner = 0L;

                var block = ent as IMyCubeBlock;
                if (block != null) owner = block.OwnerId;

                if (owner == 0L)
                {
                    var grid = ent as IMyCubeGrid;
                    if (grid == null && block != null) grid = block.CubeGrid;
                    if (grid != null && grid.BigOwners != null && grid.BigOwners.Count > 0)
                        owner = grid.BigOwners[0];
                }

                if (owner == 0L) return false;

                // NPC-owned means an NPC did it, which is not a crime we
                // are policing - the syndicate grinding a hauler is Tuesday.
                if (MyAPIGateway.Players.TryGetSteamId(owner) == 0UL) return false;

                identityId = owner;
                name = NameOfIdentity(owner);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static IMyPlayer PlayerOfCharacter(IMyCharacter character)
        {
            try
            {
                var players = new List<IMyPlayer>();
                MyAPIGateway.Players.GetPlayers(players);
                for (int i = 0; i < players.Count; i++)
                    if (players[i] != null && players[i].Character == character) return players[i];
            }
            catch { }
            return null;
        }

        private static string NameOfIdentity(long identityId)
        {
            try
            {
                var players = new List<IMyPlayer>();
                MyAPIGateway.Players.GetPlayers(players);
                for (int i = 0; i < players.Count; i++)
                    if (players[i] != null && players[i].IdentityId == identityId)
                        return players[i].DisplayName ?? "";
            }
            catch { }
            return "";
        }

        /// <summary>
        /// Everything in a grid's holds, as Type/Subtype -> amount. This is
        /// the snapshot the theft check diffs against.
        ///
        /// Returns null - not an empty dictionary - when the grid cannot be
        /// read at all, because "unloaded" and "emptied" are different
        /// facts and confusing them is how the shelf-clamping bug happened.
        /// </summary>
        public static Dictionary<string, int> GetGridManifest(long gridEntityId)
        {
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return null;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return null;

                var concrete = grid as MyCubeGrid;
                if (concrete == null) return null;

                var manifest = new Dictionary<string, int>();
                var fats = concrete.GetFatBlocks();

                for (int b = 0; b < fats.Count; b++)
                {
                    var block = fats[b] as IMyEntity;
                    if (block == null || !block.HasInventory) continue;

                    for (int i = 0; i < block.InventoryCount; i++)
                    {
                        var inv = block.GetInventory(i);
                        if (inv == null) continue;

                        // The non-allocating overload: the allocating one is
                        // obsolete, and this runs over every block on every
                        // watched hauler.
                        var items = new List<VRage.Game.ModAPI.Ingame.MyInventoryItem>();
                        inv.GetItems(items);

                        for (int k = 0; k < items.Count; k++)
                        {
                            var id = items[k].Type;

                            string key = id.TypeId.Replace("MyObjectBuilder_", "") +
                                         "/" + id.SubtypeId;

                            int have;
                            manifest.TryGetValue(key, out have);
                            manifest[key] = have + (int)items[k].Amount;
                        }
                    }
                }
                return manifest;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "GetGridManifest failed: " + e.Message);
                return null;
            }
        }

        /// <summary>
        /// Load a grid's holds with a manifest. Returns how many units
        /// actually fit.
        ///
        /// The mod's haulers used to fly empty, because the vanilla cargo
        /// ship prefabs carry a roll of canvas and some turret ammo and
        /// nothing else. A trade convoy with nothing aboard is scenery -
        /// there is no reason to intercept it and nothing to steal - so the
        /// mod loads them itself.
        /// </summary>
        public static int LoadManifest(List<long> gridEntityIds, string item, int amount)
        {
            if (gridEntityIds == null || string.IsNullOrEmpty(item) || amount <= 0) return 0;

            int placed = 0;
            for (int g = 0; g < gridEntityIds.Count && placed < amount; g++)
                placed += GiveToGrid(gridEntityIds[g], item, amount - placed);

            return placed;
        }

        /// <summary>
        /// The nearest player to a position within a radius, or 0. Used to
        /// attribute an emptied hold: inventories give no event naming who
        /// pulled from them, so the only honest answer is "whoever was
        /// standing there".
        /// </summary>
        /// <summary>
        /// Everything a grid can notice about the world around it, in one
        /// call, filled into the pure Behaviour sense structure.
        ///
        /// One call rather than six because sensing is the expensive half:
        /// every question here walks the player list or the block list, and
        /// a cruise keeper running over a dozen grids twice a second cannot
        /// afford to ask them separately. It is also the only place that
        /// knows how to answer them consistently - a decision made from a
        /// player range measured at one instant and a standing looked up at
        /// another is a decision about a situation that never existed.
        ///
        /// blocksAtSpawn is what the grid had when it was created. Hull
        /// fraction is measured against it, because there is no integrity
        /// number in the ModAPI and counting blocks is the honest
        /// approximation: a hull that has lost a third of its blocks has
        /// been in a fight, whatever its armour rating was.
        /// </summary>
        public static bool SenseAround(long gridEntityId, string factionTag,
                                       double alertRange, int blocksAtSpawn,
                                       int lastBlockCount, BehaviourSense into,
                                       out int blocksNow)
        {
            blocksNow = 0;
            if (into == null) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridEntityId, out ent)) return false;

                var grid = ent as IMyCubeGrid;
                if (grid == null || grid.MarkedForClose) return false;

                Vector3D at = grid.GetPosition();

                // ---- how hurt is it ----
                blocksNow = GetBlockCount(grid);
                into.HullFraction = blocksAtSpawn > 0
                    ? Math.Min(1.0, (double)blocksNow / blocksAtSpawn)
                    : 1.0;

                // Damage is a DROP since the last look, not an absolute. A
                // hull that lost blocks an hour ago and has been quiet since
                // is not under fire, and treating it as though it were left
                // wardens permanently enraged at nobody.
                into.RecentlyDamaged = lastBlockCount > 0 && blocksNow < lastBlockCount;

                // ---- who is near ----
                var players = new List<IMyPlayer>();
                MyAPIGateway.Players.GetPlayers(players);

                double bestSq = alertRange * alertRange;
                IMyPlayer nearest = null;

                for (int i = 0; i < players.Count; i++)
                {
                    var pl = players[i];
                    if (pl == null || pl.Character == null || pl.IdentityId == 0L) continue;
                    if (pl.Character.MarkedForClose) continue;

                    double d = Vector3D.DistanceSquared(pl.GetPosition(), at);
                    if (d > bestSq) continue;

                    bestSq = d;
                    nearest = pl;
                }

                if (nearest != null)
                {
                    Vector3D delta = nearest.GetPosition() - at;
                    into.PlayerRange = delta.Length();
                    into.ToPlayer = into.PlayerRange > 0.01
                        ? delta / into.PlayerRange
                        : Vector3D.Zero;

                    into.PlayerStanding = string.IsNullOrEmpty(factionTag)
                        ? 0 : GetReputation(nearest.IdentityId, factionTag);

                    into.PlayerIdentity = nearest.IdentityId;
                }
                else
                {
                    into.PlayerRange = double.MaxValue;
                    into.ToPlayer = Vector3D.Zero;
                    into.PlayerStanding = 0;
                    into.PlayerIdentity = 0L;
                }

                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "SenseAround failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// The same look around, for somebody standing on their own feet.
        ///
        /// Two things differ from the grid version and both matter.
        ///
        /// HullFraction is real health here rather than a block count -
        /// a person has an integrity number and a ship does not, so this
        /// half is exact where the ship half is an approximation.
        ///
        /// And it reports the nearest player's CHARACTER, not just their
        /// identity, because a guard needs something to aim at. An
        /// identity is a database row; you cannot shoot a database row.
        /// </summary>
        public static bool SensePerson(long characterEntityId, string factionTag,
                                       double alertRange, BehaviourSense into,
                                       out long nearestPlayerEntityId,
                                       out Vector3D nearestPlayerPosition)
        {
            nearestPlayerEntityId = 0L;
            nearestPlayerPosition = Vector3D.Zero;
            if (into == null) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(characterEntityId, out ent)) return false;

                var me = ent as IMyCharacter;
                if (me == null || me.MarkedForClose) return false;

                Vector3D at = me.GetPosition();

                // ---- how hurt ----
                // Integrity runs 0..100 on a character. A dead one reads
                // zero, and the caller has already checked for that, but
                // clamping is free and a NaN in here poisons every
                // comparison downstream.
                double health = me.Integrity / 100.0;
                if (double.IsNaN(health) || health < 0.0) health = 0.0;
                if (health > 1.0) health = 1.0;
                into.HullFraction = health;

                // ---- who is near ----
                var players = new List<IMyPlayer>();
                MyAPIGateway.Players.GetPlayers(players);

                double bestSq = alertRange * alertRange;
                IMyPlayer nearest = null;

                for (int i = 0; i < players.Count; i++)
                {
                    var pl = players[i];
                    if (pl == null || pl.Character == null || pl.IdentityId == 0L) continue;
                    if (pl.Character.MarkedForClose || pl.Character.IsDead) continue;

                    double d = Vector3D.DistanceSquared(pl.Character.GetPosition(), at);
                    if (d > bestSq) continue;

                    bestSq = d;
                    nearest = pl;
                }

                if (nearest == null)
                {
                    into.PlayerRange = double.MaxValue;
                    into.ToPlayer = Vector3D.Zero;
                    into.PlayerStanding = 0;
                    into.PlayerIdentity = 0L;
                    into.PlayerArmed = false;
                    return true;
                }

                Vector3D theirPosition = nearest.Character.GetPosition();
                Vector3D delta = theirPosition - at;

                into.PlayerRange = delta.Length();
                into.ToPlayer = into.PlayerRange > 0.01 ? delta / into.PlayerRange : Vector3D.Zero;
                into.PlayerIdentity = nearest.IdentityId;
                into.PlayerStanding = string.IsNullOrEmpty(factionTag)
                    ? 0 : GetReputation(nearest.IdentityId, factionTag);

                // Visibly armed. Not "has a gun in a crate somewhere" -
                // holding one, which is the thing a shopkeeper reacts to.
                into.PlayerArmed = nearest.Character.EquippedTool
                    as IMyHandheldGunObject<Sandbox.Game.Weapons.MyGunBase> != null;

                nearestPlayerEntityId = nearest.Character.EntityId;
                nearestPlayerPosition = theirPosition;
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "SensePerson failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// A point on somebody worth aiming at: chest height rather than
        /// the origin, which on a character sits at the feet. Aiming at
        /// the feet produces NPCs that shoot the floor.
        /// </summary>
        public static Vector3D AimPointOn(long characterEntityId)
        {
            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(characterEntityId, out ent))
                    return Vector3D.Zero;

                var ch = ent as IMyCharacter;
                if (ch == null || ch.MarkedForClose) return Vector3D.Zero;

                return ch.WorldAABB.Center;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "AimPointOn failed: " + e.Message);
                return Vector3D.Zero;
            }
        }

        /// <summary>
        /// What a SITE can see: the nearest player, how far off, and
        /// whether they are visibly carrying a weapon.
        ///
        /// One call rather than three because it is asked once per person
        /// per shift change, and walking the player list three times to
        /// answer three halves of the same question is the sort of thing
        /// that only shows up on a full server.
        /// </summary>
        public static bool SenseSite(Vector3D at, double radius,
                                     out long identityId, out double range,
                                     out bool armed)
        {
            identityId = 0L;
            range = double.MaxValue;
            armed = false;

            try
            {
                var players = new List<IMyPlayer>();
                MyAPIGateway.Players.GetPlayers(players);

                double bestSq = radius * radius;
                IMyPlayer nearest = null;

                for (int i = 0; i < players.Count; i++)
                {
                    var pl = players[i];
                    if (pl == null || pl.Character == null || pl.IdentityId == 0L) continue;
                    if (pl.Character.MarkedForClose || pl.Character.IsDead) continue;

                    double d = Vector3D.DistanceSquared(pl.Character.GetPosition(), at);
                    if (d > bestSq) continue;

                    bestSq = d;
                    nearest = pl;
                }

                if (nearest == null) return false;

                identityId = nearest.IdentityId;
                range = Math.Sqrt(bestSq);
                armed = nearest.Character.EquippedTool
                    as IMyHandheldGunObject<Sandbox.Game.Weapons.MyGunBase> != null;
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "SenseSite failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Fire an animation trigger on a character.
        ///
        /// The planner picks an action and the animation comes WITH it,
        /// which is why there is no table here mapping one to the other.
        /// An unknown trigger is ignored by the game rather than throwing,
        /// so a world whose animation set differs simply shows nothing -
        /// the person still goes to the right place and does the right
        /// job, they just do not mime it.
        /// </summary>
        public static bool PlayCharacterAnimation(long characterEntityId, string trigger)
        {
            if (!IsServer || string.IsNullOrEmpty(trigger)) return false;

            try
            {
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(characterEntityId, out ent)) return false;

                var ch = ent as IMyCharacter;
                if (ch == null || ch.MarkedForClose || ch.IsDead) return false;

                ch.TriggerCharacterAnimationEvent(trigger, true);
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "PlayCharacterAnimation failed: " + e.Message);
                return false;
            }
        }

        public static long NearestPlayerIdentity(Vector3D at, double radius, out string name)
        {
            name = "";
            try
            {
                var players = new List<IMyPlayer>();
                MyAPIGateway.Players.GetPlayers(players);

                long best = 0L;
                double bestDist = radius * radius;

                for (int i = 0; i < players.Count; i++)
                {
                    var p = players[i];
                    if (p == null || p.Character == null) continue;
                    if (p.IdentityId == 0L) continue;

                    double d = Vector3D.DistanceSquared(p.GetPosition(), at);
                    if (d > bestDist) continue;

                    bestDist = d;
                    best = p.IdentityId;
                    name = p.DisplayName ?? "";
                }
                return best;
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "NearestPlayerIdentity failed: " + e.Message);
                return 0L;
            }
        }

        // --------------------------------------------------------------
        //  Chat hook - client side only, this is where /hope originates
        // --------------------------------------------------------------

        public static bool HookChat(MessageEnteredHandler handler)
        {
            try
            {
                if (IsDedicated) return false; // no chat input without a local human
                MyAPIGateway.Utilities.MessageEntered += handler.Invoke;
                return true;
            }
            catch (Exception e)
            {
                Log(LogLevel.Error, "HookChat failed: " + e.Message);
                return false;
            }
        }

        public static void UnhookChat(MessageEnteredHandler handler)
        {
            try
            {
                if (IsDedicated) return;
                MyAPIGateway.Utilities.MessageEntered -= handler.Invoke;
            }
            catch { }
        }

        /// <summary>Wrapper so the relay does not need Keen's delegate type by name.</summary>
        public class MessageEnteredHandler
        {
            private readonly Action<string> _onCommand;
            private readonly string _prefix;

            public MessageEnteredHandler(string prefix, Action<string> onCommand)
            {
                _prefix = prefix;
                _onCommand = onCommand;
            }

            public void Invoke(string messageText, ref bool sendToOthers)
            {
                try
                {
                    if (messageText == null) return;

                    // NEAR MISSES COUNT. "./hope quiet" used to fall
                    // straight through this test, which meant the
                    // command did nothing AND sendToOthers stayed true,
                    // so a player trying to silence the mod broadcast
                    // the attempt to everybody instead. ChatPrefix
                    // rewrites what they meant; see its header.
                    string command;
                    if (!ChatPrefix.Matches(messageText, _prefix, out command)) return;

                    // Swallowed either way. A command aimed at this mod
                    // is never public chat, however it was spelled.
                    sendToOthers = false;

                    if (ChatPrefix.WasCorrected(messageText, _prefix))
                    {
                        Log(LogLevel.Info, "Read '" + messageText + "' as '" + command + "'.");

                        // TELL THEM THE REAL SPELLING. Accepting the near
                        // miss silently would fix this one server and
                        // leave the player still not knowing what the
                        // command is - and the whole failure here was a
                        // command that gave no feedback.
                        ShowLocalChat("Hopeless",
                            "Read that as '" + command + "'. The command starts with " +
                            _prefix + " - no dot in front.");
                    }

                    if (_onCommand != null) _onCommand(command);
                }
                catch (Exception e)
                {
                    Log(LogLevel.Warn, "Chat handler threw: " + e.Message);
                }
            }
        }

        // --------------------------------------------------------------
        //  Self test - run after every game update before touching
        //  anything else. Ten seconds to know if the API moved.
        // --------------------------------------------------------------


        /// <summary>
        /// This mod's entry in the world's mod list, so its own files can be
        /// read back. Matched on the folder name the scripts live under,
        /// which is the one identifier that is the same for a local copy and
        /// a workshop subscription.
        /// </summary>
        private static MyObjectBuilder_Checkpoint.ModItem ModItemForThisMod()
        {
            try
            {
                var mods = MyAPIGateway.Session != null ? MyAPIGateway.Session.Mods : null;
                if (mods == null) return default(MyObjectBuilder_Checkpoint.ModItem);

                for (int i = 0; i < mods.Count; i++)
                {
                    var item = mods[i];
                    string n = item.Name ?? "";
                    string f = item.FriendlyName ?? "";
                    if (n.IndexOf("HopelessEncounters", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        f.IndexOf("HopelessEncounters", StringComparison.OrdinalIgnoreCase) >= 0)
                        return item;
                }
            }
            catch (Exception e)
            {
                Log(LogLevel.Warn, "Looking up this mod in the mod list threw: " + e.Message);
            }
            return default(MyObjectBuilder_Checkpoint.ModItem);
        }

        /// <summary>Just the file name, for a message somebody has to read.</summary>
        private static string ShortName(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            int i = path.LastIndexOf('\\');
            return i >= 0 && i + 1 < path.Length ? path.Substring(i + 1) : path;
        }

        public static List<ProbeResult> SelfTest()
        {
            var results = new List<ProbeResult>();

            results.Add(new ProbeResult("context", _context != RunContext.Unknown, _context.ToString()));

            Probe(results, "session.isServer", () => IsServer.ToString());
            Probe(results, "utilities.isDedicated", () => IsDedicated.ToString());
            Probe(results, "session.elapsedTime", () => ElapsedSeconds.ToString("F0") + "s");

            Probe(results, "players.getPlayers", () =>
            {
                var ps = GetPlayers(false);
                return ps.Count + " online";
            });

            Probe(results, "definitions.spawnGroups", () =>
            {
                var g = GetSpawnGroupNames();
                if (g.Count == 0) throw new Exception("zero spawn groups found");
                return g.Count + " groups";
            });

            Probe(results, "pruning.closestPlanet", () =>
            {
                var origin = ReferencePoint();
                PlanetInfo pi;
                return TryGetClosestPlanet(origin, out pi)
                    ? pi.Name + " r=" + pi.AverageRadius.ToString("F0")
                    : "none in range (ok in deep space)";
            });

            Probe(results, "physics.naturalGravity", () =>
            {
                var g = GetNaturalGravity(ReferencePoint());
                return "|g|=" + g.Length().ToString("F2");
            });

            Probe(results, "entities.findFreePlace", () =>
            {
                var p = FindFreePlace(ReferencePoint() + new Vector3D(0, 500, 0), 25f);
                return p.HasValue ? "found" : "no free volume";
            });

            Probe(results, "definitions.prefabRadius", () =>
            {
                double r = GetPrefabRadius("RE02_Hullbreaker");
                if (r <= 0.0) throw new Exception("known vanilla prefab reported radius 0");
                return "RE02_Hullbreaker r=" + r.ToString("F0") + "m";
            });

            Probe(results, "entities.areaClear", () =>
            {
                string blocker;
                bool clear = IsAreaClear(ReferencePoint() + new Vector3D(0, 3000, 0), 100.0, out blocker);
                return clear ? "clear" : "blocked by " + blocker;
            });

            Probe(results, "entities.voxelEscape", () =>
            {
                Vector3D origin = ReferencePoint();
                Vector3D outside;

                // Deep space, or high above a planet, must read as NOT inside.
                Vector3D high = origin + new Vector3D(0, 100000, 0);
                if (IsInsideVoxel(high, high + new Vector3D(0, 1000, 0), out outside))
                    throw new Exception("a point 100 km up reads as inside terrain");

                PlanetInfo pi;
                if (!TryGetClosestPlanet(origin, out pi) || !pi.IsValid)
                    return "no planet in range; vacuum case passed";

                // One metre under the surface must read inside, and the way
                // out must be further from the planet centre than the point.
                Vector3D up = Vector3D.Normalize(origin - pi.Center);
                if (up.IsValid() == false) up = Vector3D.Up;
                Vector3D under = pi.Center + up * (pi.AverageRadius - 1.0);
                Vector3D hint = pi.Center + up * (pi.AverageRadius + 500.0);

                if (!IsInsideVoxel(under, hint, out outside))
                    return "under-surface point on " + pi.Name + " did not read inside"
                           + " (ok on a planet whose surface sits off the average radius)";

                double dPos = Vector3D.Distance(under, pi.Center);
                double dOut = Vector3D.Distance(outside, pi.Center);
                if (dOut <= dPos)
                    throw new Exception("escape point is not further out than the buried point");

                return pi.Name + ": buried point escapes " + (dOut - dPos).ToString("F0") + "m outward";
            });

            Probe(results, "entities.sphereBlocked", () =>
            {
                // A zero radius can never be blocked. Cheap invariant, and it
                // fails if the guard is removed.
                if (IsSphereBlocked(ReferencePoint(), 0.0))
                    throw new Exception("a zero-radius sphere reported blocked");

                PlanetInfo pi;
                if (!TryGetClosestPlanet(ReferencePoint(), out pi) || !pi.IsValid)
                    return "no planet in range; zero-radius case passed";

                // A sphere swallowing the planet centre must be blocked.
                if (!IsSphereBlocked(pi.Center, pi.AverageRadius * 0.5))
                    throw new Exception("a sphere inside " + pi.Name + " reported clear");

                return pi.Name + ": interior sphere correctly blocked";
            });

            Probe(results, "entities.worldBounds", () =>
            {
                bool limited = WorldIsLimited();
                double half = WorldSafeHalfExtentMetres();

                if (!limited) return "world is not limited";

                if (half <= 0.0)
                    throw new Exception("world is limited but the safe half extent is " + half);

                // Far outside the boundary must read outside. This is the
                // assertion the whole guard rests on.
                Vector3D wayOut = new Vector3D(half * 10.0, 0, 0);
                if (IsPointInsideWorld(wayOut))
                    throw new Exception("a point at 10x the safe extent reads as inside the world");

                return "limited, safe half extent " + half.ToString("F0") + "m";
            });

            Probe(results, "entities.sightBlocked", () =>
            {
                Vector3D origin = ReferencePoint();

                // A zero-length ray cannot be blocked.
                if (IsSightBlocked(origin, origin))
                    throw new Exception("a zero-length ray reported blocked");

                PlanetInfo pi;
                if (!TryGetClosestPlanet(origin, out pi) || !pi.IsValid)
                    return "no planet in range; zero-length case passed";

                // A ray from here to the planet centre must hit something.
                if (!IsSightBlocked(origin, pi.Center))
                    throw new Exception("a ray into " + pi.Name + "'s centre reported clear");

                return pi.Name + ": ray to centre correctly blocked";
            });

            Probe(results, "planet.altitude", () =>
            {
                return GetAltitude(ReferencePoint()).ToString("F0") + "m above surface";
            });

            // ---- the contract system -------------------------------
            //
            // These assert things that CAN be false. The temptation with a
            // system that may be switched off is to write a probe that
            // reports "absent, fine" whatever happens, and this project has
            // shipped one probe that could not fail already.

            Probe(results, "contracts.ready", () =>
            {
                bool ready = ContractSystemReady();

                // Whichever way that came out, these must hold. A null
                // contract system must not make the wrappers throw, and it
                // must not make them claim success either.
                if (PostJobContract("HopelessJob", 0L, "n", "d", 300, 0, 0) != 0L)
                    throw new Exception("posting against block id 0 returned a contract id");
                if (WithdrawJobContract(0L))
                    throw new Exception("withdrawing contract 0 reported success");
                if (FinishJobContract(0L))
                    throw new Exception("finishing contract 0 reported success");
                if (JobContractState(0L) != -1)
                    throw new Exception("contract 0 reported a real state");
                if (JobContractActive(0L))
                    throw new Exception("contract 0 reported active");

                return ready ? "contract system present"
                             : "no contract system (economy off); the guards hold";
            });

            Probe(results, "contracts.definition", () =>
            {
                // The definition HE ships must be loadable, because
                // PostJobContract names it and a missing one fails every
                // post with nothing but a log line to show.
                var id = new MyDefinitionId(
                    typeof(MyObjectBuilder_ContractTypeDefinition), "HopelessJob");

                MyDefinitionBase def;
                if (!MyDefinitionManager.Static.TryGetDefinition(id, out def) || def == null)
                    throw new Exception("ContractTypeDefinition/HopelessJob did not load - " +
                                        "Data/ContractTypes_HopelessEnc.sbc is missing or malformed");

                return "ContractTypeDefinition/HopelessJob loaded";
            });

            Probe(results, "contracts.blockType", () =>
            {
                // The one piece of this that cannot be read off an engine
                // call: HE identifies the contract block by definition
                // string because naming the type is prohibited. If that
                // string is wrong, FindContractBlockOnGrid silently never
                // finds anything, which is the quietest possible failure.
                if (!JobContracts.IsContractBlockType("MyObjectBuilder_ContractBlock"))
                    throw new Exception("the contract block type string no longer matches");
                if (JobContracts.IsContractBlockType("MyObjectBuilder_Cockpit"))
                    throw new Exception("the contract block test matches a cockpit");
                if (FindContractBlockOnGrid(0L) != 0L)
                    throw new Exception("searching entity 0 for a contract block found one");

                return "contract block identified by definition string";
            });


            // The three grid-motion calls. Every one takes an entity id, and
            // a probe must not go looking for a real grid to try them on:
            // SettleOnGround and HoldCruise MOVE what they are given, and
            // the only grid a self test is guaranteed to find is the
            // player's own ship.
            //
            // So they are called against an id that cannot exist. That is
            // still worth doing - it is the whole "nothing throws" contract
            // under test, and it is the signature check that catches a Keen
            // rename at load rather than at the first spawn.
            Probe(results, "grids.motion", () =>
            {
                const long nobody = 0L;

                double clearance;
                if (TryGetGroundClearance(nobody, out clearance))
                    throw new Exception("ground clearance reported for a grid that does not exist");

                double footing;
                if (SettleOnGround(nobody, 3.0, out footing) != 0.0)
                    throw new Exception("lift reported for a grid that does not exist");
                if (footing != 0.0)
                    throw new Exception("a missing grid reported a foundation");

                if (HoldCruise(nobody, Vector3D.Forward, 40.0, 400.0, 12.0))
                    throw new Exception("cruise held on a grid that does not exist");

                return "clearance, lift and cruise all decline a missing grid";
            });

            // Ground vehicles. Same reasoning as grids.motion: DriveGround
            // and ParkGround MOVE what they are handed, so a probe must not
            // go looking for a real rover to try them on.
            Probe(results, "grids.ground", () =>
            {
                const long nobody = 0L;

                double madeGood;
                if (DriveGround(nobody, Vector3D.Forward, 12.0, 1, out madeGood))
                    throw new Exception("drove a grid that does not exist");
                if (madeGood != 0.0)
                    throw new Exception("a grid that does not exist reported progress");

                // The measured direction fix, checked on the game side as
                // well as in the harness: a vehicle that has never moved
                // must not have its sign flipped, or a stuck rover spends
                // its life oscillating instead of being stuck.
                int wrong = 0;
                if (Provision.ResolveDirection(1, 0.0, 12.0, ref wrong) != 1 || wrong != 0)
                    throw new Exception("a stationary vehicle changed its drive direction");
                if (ParkGround(nobody))
                    throw new Exception("parked a grid that does not exist");
                if (MakeDynamic(nobody))
                    throw new Exception("unlocked a grid that does not exist");

                // The wheel scan IS safe to run for real, and worth running:
                // it decides whether a ground rule has anything to spawn.
                // RespawnRover ships with every copy of the game.
                bool wheels = PrefabHasWheels("RespawnRover");
                return "drive and park decline a missing grid; RespawnRover " +
                       (wheels ? "reads as wheeled" : "READS AS UNWHEELED - the scan is broken");
            });

            Probe(results, "personnel.motion", () =>
            {
                // WalkTowards, HaltCharacter and SeatPilot all MOVE what
                // they are handed, so as with the grid keepers a probe
                // must not find a real character to try them on. It checks
                // that each declines a missing one, and that the pure crew
                // planner - which is what decides who exists at all -
                // produces somebody sane.
                const long nobody = 0L;

                CharacterInfo info;
                if (TryGetCharacter(nobody, out info))
                    throw new Exception("found a character that does not exist");
                if (WalkTowards(nobody, Vector3D.Zero, 1.0, false) >= 0.0)
                    throw new Exception("walked a character that does not exist");
                if (HaltCharacter(nobody))
                    throw new Exception("halted a character that does not exist");
                if (SeatPilot(nobody, nobody))
                    throw new Exception("seated a pilot that does not exist");

                var crew = Personnel.Plan("HTCU", true, false, 3,
                                          new[] { "Astronaut" },
                                          new DeterministicRandom(1), 0.0);
                if (crew.Count != 3) throw new Exception("crew planner returned " + crew.Count);
                if (!Personnel.HasTrader(crew))
                    throw new Exception("a trade station planned no one who can serve it");

                return "motion calls decline a missing character; crew planner staffs a counter";
            });

            Probe(results, "ground.placement", () =>
            {
                // The rule that decides whether a building stands on the
                // ground or above it, checked against hulls the game ships.
                //
                // This is deliberately NOT a null-argument probe. The
                // previous version of it asked whether a nonexistent grid
                // reported a foundation, which is true of every possible
                // implementation including a broken one - a check that
                // cannot fail is worse than none, because it reads as
                // coverage. Buildings floated for two releases while a probe
                // said the ground code was fine.
                //
                // These numbers are measured off the shipped .sbc files:
                // Economy_Outpost_10's lowest block sits in cell Y -1, whose
                // low face is -1 * 2.5 - 1.25, so the authored footing is
                // 3.75 m. RespawnRover carries none.
                //
                // The window is deliberately tight. The version of this that
                // read def.BoundingBox answered 31.3 m - the station's width,
                // because that box is transformed by the .sbc's leftover
                // ninety degree roll - and a window of "more than a metre"
                // would have called that a pass.
                double outpost = GetPrefabDrop("Economy_Outpost_10");
                if (Math.Abs(outpost - 3.75) > 0.01)
                    throw new Exception("Economy_Outpost_10 reports a " +
                                        outpost.ToString("F2") + "m foundation, expected 3.75m - " +
                                        "a wrong axis here buries the station");

                // The measurement above is only right if the hull is spawned
                // in the frame it was measured in. These two travel together
                // and there is no way to check the flag after the fact, so it
                // is checked here, where changing one without the other fails
                // on load rather than in somebody's world.
                if ((PlacementOptions & SpawningOptions.UseOnlyWorldMatrix) == 0)
                    throw new Exception("spawn options dropped UseOnlyWorldMatrix - " +
                                        "every station will land on its side");

                // With footings, the origin goes on the surface and they
                // bury - so the lift is the requested gap and no more.
                double withFooting = GroundPlacementLift("Economy_Outpost_10", 0.5);
                if (Math.Abs(withFooting - 0.5) > 0.001)
                    throw new Exception("a hull with footings would be lifted " +
                                        withFooting.ToString("F1") + "m, not 0.5m - " +
                                        "that is the bug that floated buildings");

                // Without them, the lift includes the drop so the base rests.
                //
                // RespawnRover is the fixture BECAUSE it is awkward: measured
                // in its own frame it reaches 1.75 m below its origin, which
                // a depth-only rule reads as footings and buries the rover in
                // its own respawn point. It is 58% of the hull, so the share
                // test calls it what it is.
                double rover = GetPrefabDrop("RespawnRover");
                if (HasAuthoredFoundation("RespawnRover"))
                    throw new Exception("RespawnRover was called a building - " +
                                        "it would spawn " + rover.ToString("F2") + "m underground");

                double withoutFooting = GroundPlacementLift("RespawnRover", 0.5);
                if (Math.Abs(withoutFooting - (0.5 + rover)) > 0.001)
                    throw new Exception("a hull with no footings was not lifted to clear");

                if (!HasAuthoredFoundation("Economy_Outpost_10"))
                    throw new Exception("Economy_Outpost_10 was not recognised as a building");

                // Flat ground is flat. Where there is no down, the answer
                // must be 0 rather than a throw.
                //
                // THE POINT IS FOUND, NOT ASSUMED. The first version of this
                // asked about Vector3D.Zero, on the reasoning that the world
                // origin is empty space. That is true of a vanilla world and
                // it is not true of every world: a solar-system mod is free
                // to put a body, or a gravity field of its own, wherever it
                // likes, and on 2026-09-07 this probe failed on a player's
                // machine for exactly that reason - the placement code was
                // correct and the assertion was about their star system.
                //
                // A self-test may only fail for something this mod did. So
                // the emptiness is established first and the rule is checked
                // second, and a world with no empty point anywhere reports
                // that it could not be checked rather than reporting a bug.
                string spaceNote;
                Vector3D empty;
                if (TryFindGravityFreePoint(out empty))
                {
                    if (SurfaceRoughness(empty, 50.0) > 0.0)
                        throw new Exception("a point with no natural gravity reported " +
                                            "a slope, so nothing could ever be built there");
                    spaceNote = ", flat where there is no down";
                }
                else
                {
                    spaceNote = ", no gravity-free point in this world so the " +
                                "space case was not checked";
                }

                return "outpost footing " + outpost.ToString("F1") + "m, lift " +
                       withFooting.ToString("F1") + "m" + spaceNote;
            });

            Probe(results, "shop.counter", () =>
            {
                // The terminal counter. Registration is client-side, so on a
                // dedicated server the honest answer is "not registered" and
                // that must not read as a failure.
                //
                // What is checked everywhere is the part that could actually
                // hurt: that a block with no panel offers no counter, and
                // that a panel cannot produce a command for a line nobody
                // selected. A button that submitted something on an empty
                // selection would be spending money the player did not ask
                // to spend.
                var probe = new ShopPanelData { Kind = ShopKind.Station, Ticker = "HOPE" };
                if (ShopPanel.CommandFor(probe, null, 5).Length != 0)
                    throw new Exception("a command was produced with nothing selected");

                probe.Entries.Add(new ShopPanelEntry(ShopSide.Offer, "Ore/Iron", "Iron Ore", 100, 5));
                string cmd = ShopPanel.CommandFor(probe, probe.Entries[0], 3);
                if (cmd != "/hope buy Ore/Iron 3")
                    throw new Exception("the button would submit '" + cmd + "'");

                // Round trip through the same section grid orders use.
                var merged = GridBrain.MergeText("keep me", ShopPanel.Render(probe));
                if (merged.IndexOf("keep me", StringComparison.Ordinal) < 0)
                    throw new Exception("publishing a counter destroyed existing CustomData");
                if (ShopPanel.Parse(GridBrain.SectionBody(merged)) == null)
                    throw new Exception("a published counter did not read back");

                bool dedicated = MyAPIGateway.Utilities != null &&
                                 MyAPIGateway.Utilities.IsDedicated;
                if (!dedicated && !_shopControlsRegistered)
                    return "controls not registered yet";

                return dedicated ? "server - no terminal to draw on" : "registered";
            });

            Probe(results, "npc.weapons", () =>
            {
                // Whether this world can arm anybody at all.
                //
                // The important half is the DEFINITION check, not a null
                // argument. Every weapon this mod hands out is looked up
                // by subtype at equip time, and a world that has removed
                // them - a total conversion, a hardcore pack - would arm
                // nobody. That must be discoverable from /hope selftest
                // rather than from a guard standing there empty-handed.
                var wanted = new List<string>
                {
                    "SemiAutoPistolItem", "FullAutoPistolItem", "ElitePistolItem",
                    "AutomaticRifleItem", "PreciseAutomaticRifleItem",
                    "RapidFireAutomaticRifleItem", "UltimateAutomaticRifleItem"
                };

                int found = 0;
                string firstAmmo = "";
                for (int i = 0; i < wanted.Count; i++)
                {
                    var id = new MyDefinitionId(
                        typeof(MyObjectBuilder_PhysicalGunObject), wanted[i]);
                    var def = MyDefinitionManager.Static
                        .GetPhysicalItemDefinition(id) as MyWeaponItemDefinition;
                    if (def == null) continue;

                    found++;
                    if (firstAmmo.Length == 0) firstAmmo = AmmoSubtypeFor(def);
                }

                if (found == 0)
                    throw new Exception("this world defines none of the handheld weapons " +
                                        "this mod issues, so no NPC can be armed");

                // A weapon nobody can feed is a prop. If the definition
                // exists its magazine must resolve too.
                if (firstAmmo.Length == 0)
                    throw new Exception("a weapon definition exists but names no magazine, " +
                                        "so an armed NPC would spawn dry");

                // Equipping nobody must fail quietly. This runs inside a
                // keeper tick that owns every NPC in the world; a throw
                // here stops all of them, not one.
                if (EquipNpcWeapon(0L, wanted, 1).Length != 0)
                    throw new Exception("a nonexistent character was armed");
                if (StowNpcWeapon(0L))
                    throw new Exception("a nonexistent character was disarmed");

                int rounds, mags; float dmg;
                if (NpcWeaponState(0L, out rounds, out mags, out dmg))
                    throw new Exception("a nonexistent character reported a loaded gun");

                if (NpcAimAt(0L, Vector3D.Zero))
                    throw new Exception("a nonexistent character took aim");

                if (NpcReloadWeapon(0L))
                    throw new Exception("a nonexistent character reloaded");

                if (NpcMuzzle(0L) != Vector3D.Zero)
                    throw new Exception("a nonexistent character has a muzzle position");

                Vector3D hit;
                if (NpcFireShot(0L, new Vector3D(0, 0, 100), 1.0, out hit))
                    throw new Exception("a nonexistent character fired a shot");

                // Line of sight with a degenerate line must not report a
                // clear shot - a shooter standing exactly on its target
                // would otherwise fire through it forever.
                if (NpcLineOfSight(0L, 0L, Vector3D.PositiveInfinity, Vector3D.Zero))
                    throw new Exception("an impossible line of fire read as clear");

                // Drawing must be safe with no shooter and with a
                // degenerate line - a client acting on a broadcast has
                // neither guaranteed.
                DrawShot(null, Vector3D.Zero, Vector3D.Zero);
                DrawShotById(0L, Vector3D.Zero, new Vector3D(0, 0, 10));

                return found + " of " + wanted.Count + " weapons, first magazine " + firstAmmo;
            });

            Probe(results, "spawn.commission", () =>
            {
                // The work this mod did NOT do until v0.41.0, and the
                // reason ships from content packs arrived as inert hulls:
                // nothing put fuel, ammunition or an owner on a grid after
                // it spawned.
                //
                // Provisioning nothing must be safe - it runs inside the
                // spawn callback, where a throw costs the whole encounter.
                var armed = Provision.PlanFor(ProvisionLevel.Armed);
                if (ProvisionGrid(0L, armed, 0L).Length != 0)
                    throw new Exception("a nonexistent grid was provisioned");
                if (ProvisionGrid(0L, null, 0L).Length != 0)
                    throw new Exception("a null plan did something");

                // A wreck must get NOTHING. If this ever starts doing work,
                // every derelict in the world turns into a fuel dump and
                // salvage stops meaning anything.
                var nothing = Provision.PlanFor(ProvisionLevel.None);
                if (!nothing.IsNothing)
                    throw new Exception("wrecks would be provisioned");
                if (ProvisionGrid(0L, nothing, 0L).Length != 0)
                    throw new Exception("a wreck plan did something");

                // The uranium this world would actually issue has to exist
                // in it. A total conversion that removed the vanilla ingot
                // would otherwise leave every reactor empty with nothing
                // saying why.
                var uranium = new MyDefinitionId(typeof(MyObjectBuilder_Ingot), "Uranium");
                bool haveUranium =
                    MyDefinitionManager.Static.GetPhysicalItemDefinition(uranium) != null;

                return haveUranium
                    ? "uranium " + Provision.UraniumKilograms.ToString("F0") + "kg, " +
                      Provision.Magazines + " magazine(s) per weapon"
                    : "this world has no Uranium ingot - reactors will spawn empty";
            });

            Probe(results, "flight.altitude", () =>
            {
                // BOTH flight models, checked against each other on the
                // machine that will actually fly them.
                //
                // This probe exists because the ordinary model - the one
                // almost every world uses - had no test of any kind for its
                // whole life. Its arithmetic lived inline in this file
                // where no harness could reach it, and it spent every
                // flight roughly forty metres below the altitude it had
                // been given, because a velocity write is followed by two
                // seconds of unopposed gravity and nothing accounted for
                // that. A subscriber reported the symptom on the OTHER
                // model and the assumption was that the new one was at
                // fault. Both were.
                double g = 9.81, climb = 14.0, dt = CruiseIntervalSeconds;

                // The write must lead the commanded rate by exactly the
                // velocity gravity takes back over the interval.
                double commanded = Flight.VerticalRate(400.0, 400.0, climb);
                double written = Flight.HoldRate(400.0, 400.0, climb, g, dt);
                double average = written - g * dt * 0.5;
                if (Math.Abs(average - commanded) > 0.001)
                    throw new Exception("the velocity write does not average out to the "
                                        + "rate it was asked for");

                // A grid on its target altitude must be commanded to hold,
                // not to climb or sink.
                if (Math.Abs(commanded) > 0.001)
                    throw new Exception("a grid on altitude was told to move");

                // The two models must agree, or a grid changes height the
                // moment Aerodynamic Physics is installed or removed.
                var up = new Vector3D(0, 1, 0);
                for (double err = -200.0; err <= 200.0; err += 100.0)
                {
                    double ordinary = Flight.VerticalRate(400.0, 400.0 - err, climb);
                    var target = Aero.TargetVelocity(new Vector3D(1, 0, 0), 40.0,
                                                     Vector3D.Zero, 0.66, up, ordinary);
                    if (Math.Abs(target.Y - ordinary) > 0.001)
                        throw new Exception("the two flight models disagree about altitude");
                }

                // Wind pushes traffic about; it does not lift it. This was
                // the reported defect.
                var lifted = Aero.TargetVelocity(new Vector3D(1, 0, 0), 0.0,
                                                 new Vector3D(0, 40, 0), 0.66, up, 0.0);
                if (Math.Abs(lifted.Y) > 0.001)
                    throw new Exception("wind is lifting a stopped ship");

                return "dt=" + dt.ToString("F1") + "s lead=" +
                       (g * dt * 0.5).ToString("F1") + "m/s";
            });

            Probe(results, "aero.physics", () =>
            {
                // Aerodynamic Physics support.
                //
                // OPTIONAL, so this probe is not "is it connected" - on
                // most worlds it is absent and that is the correct state.
                // What is checked is that the adapter is honest about
                // which state it is in and cannot throw in any of them,
                // and that the one number the support actually depends on
                // still matches the other mod's own formula.
                string status = AeroStatus;
                if (string.IsNullOrEmpty(status))
                    throw new Exception("status should always say something");

                var settings = ReadAeroSettings();
                if (settings == null)
                    throw new Exception("settings should never come back null");

                // The ablation speed is reproduced from the other mod's
                // Core.cs because its API does not expose it. These are
                // its own numbers at its own defaults; if they stop
                // matching, the warning this mod prints about traffic
                // speed has gone stale and should be re-derived.
                if (Math.Abs(Aero.AblationSpeed(150.0, false, 1000.0) - 127.0) > 0.001)
                    throw new Exception("the reentry speed no longer matches the one " +
                                        "read out of Aerodynamic Physics");
                if (Math.Abs(Aero.AblationSpeed(600.0, false, 1000.0) - 520.0) > 0.001)
                    throw new Exception("the reentry curve no longer matches");

                // Wind with no API must be calm, not an exception - every
                // caller treats zero as "still air" and a throw here would
                // land inside the per-frame flight loop.
                if (AeroWindAt(Vector3D.Zero) != Vector3D.Zero && !AeroWindLive)
                    throw new Exception("wind was reported with no wind API");
                AeroWindAt(Vector3D.PositiveInfinity);

                // And flying nothing must fail rather than throw. This runs
                // sixty times a second per airborne grid; it is the single
                // hottest path in the mod.
                if (PushCruise(0L, Vector3D.Forward, Aero.DefaultGain,
                               Aero.DefaultMaxAcceleration) >= 0.0)
                    throw new Exception("a nonexistent grid was flown");

                if (!settings.Present) return "not installed - ordinary flight model";

                return status + ", burns above " +
                       Aero.SafeCruiseCeiling(settings).ToString("F0") + " m/s";
            });

            Probe(results, "staff.planning", () =>
            {
                // The planner's two game-side calls.
                //
                // Neither can be proven to WORK without a running world -
                // an animation trigger has no return value worth trusting
                // and an empty world has no players - so what is checked is
                // the half that could hurt: that both fail quietly. This
                // runs at every shift change for every person in the world,
                // and a throw here stops all of them.
                long who; double range; bool armed;
                if (SenseSite(Vector3D.Zero, 0.0, out who, out range, out armed))
                    throw new Exception("a player was found within zero metres of nowhere");
                if (who != 0L || armed)
                    throw new Exception("a failed sense still reported a player");

                if (PlayCharacterAnimation(0L, "go_idle"))
                    throw new Exception("a nonexistent character played an animation");
                if (PlayCharacterAnimation(0L, null))
                    throw new Exception("a null animation trigger was accepted");

                // And the planner itself, on the game side, because the
                // harness cannot prove the shipped action sets still reach
                // their goals after somebody edits one. A family whose
                // goals are unreachable is a family that silently falls
                // back to the old round-robin for ever.
                var families = new[] { "keeper", "guard", "medic", "pilot", "miner", "worker" };
                for (int i = 0; i < families.Length; i++)
                {
                    var world = new WorldState().Set(Personnel.KeyStock, 0);
                    var plan = GoapPlanner.Best(world,
                                                Personnel.GoalsFor(families[i]),
                                                Personnel.ActionsFor(families[i]));
                    if (plan == null || !plan.Found || plan.Actions.Count == 0)
                        throw new Exception("the '" + families[i] + "' action set reaches " +
                                            "no goal, so those people would never plan anything");
                }

                return families.Length + " action sets, all reaching a goal";
            });

            // ==========================================================
            //  THE PROBE THAT SHOULD HAVE EXISTED FIRST.
            //
            //  Nineteen animation clips shipped that the game could not
            //  open, on every machine, for the life of the feature. Every
            //  check that existed passed: DocCheck read the trigger names
            //  out of Animation.cs and out of both controllers, the
            //  personnel.animationChoice probe swept what the keeper can
            //  send against what it declares, Animations.sbc named every
            //  clip and every clip was on disk at a sensible size.
            //
            //  All of that compared a NAME against another NAME. None of
            //  it opened a file. The game said so plainly and repeatedly -
            //  "Cannot load MWM track ...\Animations\DeskNotes.mwm" -
            //  2489 times in a single session, in a log nobody read.
            //
            //  So this opens the files, here, at load, on the machine that
            //  is about to try to play them. It reads the clip list out of
            //  Animations.sbc rather than carrying its own, so a clip
            //  added later is checked without anybody remembering to.
            // ==========================================================
            Probe(results, "staff.clips", () =>
            {
                var mod = ModItemForThisMod();
                if (mod.Name == null && mod.PublishedFileId == 0)
                    throw new Exception("cannot identify this mod in the world's " +
                                        "mod list, so its clip files cannot be read");

                string sbc;
                using (var reader = MyAPIGateway.Utilities.ReadFileInModLocation(
                           "Data\\Animations.sbc", mod))
                {
                    if (reader == null)
                        throw new Exception("Data\\Animations.sbc is not readable");
                    sbc = reader.ReadToEnd();
                }

                var paths = MwmTags.ModelPaths(sbc);
                if (paths.Count == 0)
                    throw new Exception("Animations.sbc names no <AnimationModel>, " +
                                        "so no clip can ever play");

                var broken = new List<string>();
                int undecoded = 0;

                for (int i = 0; i < paths.Count; i++)
                {
                    byte[] bytes;
                    using (var br = MyAPIGateway.Utilities.ReadBinaryFileInModLocation(
                               paths[i], mod))
                    {
                        if (br == null) { broken.Add(paths[i] + " (missing)"); continue; }
                        bytes = br.ReadBytes((int)br.BaseStream.Length);
                    }

                    bool decoded;
                    List<string> missing;
                    try { missing = MwmTags.Missing(bytes, out decoded); }
                    catch (Exception e)
                    {
                        broken.Add(paths[i] + " (unreadable: " + e.Message + ")");
                        continue;
                    }

                    // A file older than the indexed format is NOT counted as
                    // passing. Reporting "fine" about a file this did not
                    // read is the exact mistake being corrected.
                    if (!decoded) { undecoded++; continue; }
                    if (missing.Count > 0)
                        broken.Add(ShortName(paths[i]) + " needs " + missing[0]);
                }

                if (broken.Count > 0)
                    throw new Exception(broken.Count + " of " + paths.Count +
                        " animation clip(s) cannot be loaded by the engine, so " +
                        "they will never play: " +
                        string.Join("; ", broken.ToArray()));

                return paths.Count + " clip(s) readable" +
                       (undecoded > 0 ? ", " + undecoded + " in an older format not checked" : "");
            });

            Probe(results, "npc.broadcast", () =>
            {
                // Gunfire is the one thing this mod does that a player must
                // SEE at the moment it happens. Damage is server-side;
                // tracers and gunshots are client-side. On a dedicated
                // server nobody is at the keyboard, so the shot goes on the
                // wire or it is invisible - a player losing health with
                // nothing happening on screen.
                //
                // What is checked is the plumbing, not delivery: sending to
                // nobody must be safe, and the range gate must actually
                // gate. Whether a packet arrives can only be answered by a
                // server with a client on it.
                // An EMPTY payload, not a null one.
                //
                // This probe used to pass null, and Keen's
                // SendMessageToOthers throws a NullReferenceException on it.
                // SendToAll catches that, so the probe passed - but it wrote
                //
                //     [HopelessEnc] Warn: SendToAll failed: Object reference
                //     not set to an instance of an object.
                //
                // into every player's log, 59 milliseconds before the
                // self-test summary. A scary line, caused entirely by the
                // test, sitting immediately above the number people are
                // asked to report. An empty array exercises the same
                // plumbing and says nothing.
                SendToAll(Net.NetId, new byte[0]);

                // Nobody is within nothing of anywhere.
                if (AnyPlayerNear(Vector3D.Zero, 0.0))
                    throw new Exception("a player was found within zero metres of the origin");

                return MultiplayerActive
                    ? "multiplayer - shots go on the wire within " +
                      ShotBroadcastRange.ToString("F0") + "m"
                    : "single player - shots are drawn locally";
            });

            Probe(results, "fleet.command", () =>
            {
                // The four questions the command layer cannot answer for
                // itself, asked here where they will actually be asked.
                //
                // What is proved is not that a fleet exists - at load there
                // is none - but that every call REFUSES cleanly. Each of
                // these is a permission gate, and a gate that throws instead
                // of saying no is a gate that has to be wrapped in a catch
                // by every caller, which is how one of them ends up open.
                if (GridOwnedBy(0L, 0L)) throw new Exception("nothing is owned by nobody");
                if (GridOwnedBy(-1L, 1L)) throw new Exception("a missing grid reported an owner");

                // Piloted fails CLOSED, deliberately: a world where this
                // call is broken must REFUSE orders rather than hand out
                // grids somebody is flying. A missing grid is not piloted,
                // but a throwing one reports that it is.
                if (GridIsPiloted(-1L))
                    throw new Exception("a missing grid reported a pilot");

                var waypoints = ListPlayerGps(0L);
                if (waypoints == null) throw new Exception("the waypoint list was null");
                if (waypoints.Count != 0)
                    throw new Exception("identity 0 has waypoints, which cannot be");

                Vector3D at;
                if (TryGetPlayerGps(0L, "nowhere", out at))
                    throw new Exception("resolved a waypoint for nobody");
                if (at != Vector3D.Zero)
                    throw new Exception("a failed waypoint lookup returned a position anyway");

                if (SetFleetMarker(0L, "probe", "probe", Vector3D.Zero, true))
                    throw new Exception("drew a marker for identity 0");
                if (ClearFleetMarkers(0L) != 0)
                    throw new Exception("cleared markers for identity 0");

                // And the pure rules the whole feature rests on, checked on
                // the machine that will run them rather than only in the
                // harness.
                string why;
                var fleetCfg = new FleetSettings();
                if (Fleet.CanCommandOwned(fleetCfg, false, false, 0, out why))
                    throw new Exception("a grid that is not yours was commandable");
                if (Fleet.CanCommandOwned(fleetCfg, true, true, 0, out why))
                    throw new Exception("a grid somebody is FLYING was commandable");

                var merc = new FleetContract { Source = FleetSource.Mercenary,
                                               Owner = 1L, Hirer = 2L };
                if (Fleet.MayOrder(merc, 1L))
                    throw new Exception("an owner could order a ship they had hired out - "
                                        + "that is two commanders on one keeper");

                return "gates refuse cleanly; " + Fleet.OrderName(FleetOrder.Move) + "/" +
                       Fleet.OrderName(FleetOrder.Escort) + "/" +
                       Fleet.OrderName(FleetOrder.Patrol) + " available";
            });

            Probe(results, "station.doors", () =>
            {
                // The two calls the send-off needs, exercised where they
                // will actually run. NearestDoor finding NOTHING is a
                // legitimate answer - most worlds have no station near the
                // origin at load - so what is proved here is that the calls
                // return rather than throw, that a miss is a clean 0 with a
                // zero position rather than a stale one, and that closing
                // nothing is refused rather than swallowed.
                Vector3D at;
                long door = NearestDoor(Vector3D.Zero, 50.0, out at);

                if (door == 0L && at != Vector3D.Zero)
                    throw new Exception("no door found but a position came back anyway");
                if (door != 0L && !at.IsValid())
                    throw new Exception("a door was found at an invalid position");

                if (CloseDoor(0L))
                    throw new Exception("closing door id 0 reported success");
                if (CloseDoor(-1L))
                    throw new Exception("closing a nonexistent door reported success");

                // And the rule that decides whether any of this runs.
                if (SendOff.CanSendOff(true))
                    throw new Exception("an ARMED person was cleared for the send-off, "
                                        + "which would take the rifle out of their hands");
                if (!SendOff.CanSendOff(false))
                    throw new Exception("an unarmed person cannot send anybody off");

                return door == 0L
                    ? "no door within 50m of the origin - the send-off walks them off instead"
                    : "nearest door #" + door.ToString();
            });

            Probe(results, "npc.gunnery", () =>
            {
                // The trigger itself, checked on the game side as well as
                // in the harness, because the harness cannot prove the
                // profiles the bridge actually issues line up with the
                // weapons the bridge actually looks up. A profile naming a
                // weapon that does not exist arms nobody, silently.
                var names = NpcGun.Names();
                if (names.Count == 0)
                    throw new Exception("no armed profiles at all");

                for (int i = 0; i < names.Count; i++)
                {
                    var profile = NpcGun.For(names[i]);
                    if (profile == null || profile.Weapons.Length == 0)
                        throw new Exception(names[i] + " carries no weapon");

                    bool any = false;
                    for (int w = 0; w < profile.Weapons.Length; w++)
                    {
                        var id = new MyDefinitionId(
                            typeof(MyObjectBuilder_PhysicalGunObject), profile.Weapons[w]);
                        if (MyDefinitionManager.Static.GetPhysicalItemDefinition(id) != null)
                        {
                            any = true;
                            break;
                        }
                    }

                    if (!any)
                        throw new Exception("no weapon named by the '" + names[i] +
                                            "' profile exists in this world");
                }

                // And the one behaviour that matters most: a shooter with
                // no target does not fire. An NPC that fails this fires
                // continuously at nothing for as long as it is alive.
                var state = new GunState { Weapon = "AutomaticRifleItem", Ammo = 30, Magazines = 2 };
                var order = NpcGun.Decide(NpcGun.For("soldier"), state,
                                          new GunSense { TargetId = 0L, Now = 100.0 });
                if (order.Fire)
                    throw new Exception("a shooter with no target pulled the trigger");

                return names.Count + " armed profiles, all with a weapon this world has";
            });

            Probe(results, "stores.ownership", () =>
            {
                // The check that decides whether a grid is somebody's
                // property. It is the guard on adoption, and adoption used
                // to have none - a player's own shop could be taken over and
                // stripped of every offer they had configured.
                //
                // A null grid must read as NOT player-owned rather than
                // throwing, because the caller treats a throw as "skip" and
                // that would silently disable adoption altogether.
                if (IsPlayerOwned(null))
                    throw new Exception("a null grid was reported as player-owned");

                // And the marker that opts a panel in as a price board.
                if (StoreFrontMarker.Length == 0)
                    throw new Exception("no storefront marker, so no panel could ever opt in");

                return "marker " + StoreFrontMarker;
            });

            Probe(results, "richhud.link", () =>
            {
                // Rich HUD is OPTIONAL, so this probe is not "is it
                // connected" - on most worlds it is not installed and that
                // is the correct state. What it checks is that the adapter
                // is honest about which state it is in and cannot throw in
                // either.
                string status = RichHudStatus;
                if (string.IsNullOrEmpty(status))
                    throw new Exception("status should always say something");

                if (RichHudReady && status.IndexOf("connected", StringComparison.Ordinal) < 0)
                    throw new Exception("reports ready but does not say connected");

                // The version window, checked against Master's own numbers
                // as read from its source. If Rich HUD ever widens or
                // narrows it, a mismatch here is the early warning.
                if (!RichHudVersionSupported(13) || !RichHudVersionSupported(7))
                    throw new Exception("the negotiated version window is wrong");
                if (RichHudVersionSupported(6) || RichHudVersionSupported(14))
                    throw new Exception("the version window accepts something Master refuses");

                // Asking for a module while disconnected must answer null,
                // not throw - every caller treats absent as ordinary.
                if (!RichHudReady && RichHudModule(4) != null)
                    throw new Exception("returned a module while disconnected");

                return status;
            });

            Probe(results, "personnel.animationChoice", () =>
            {
                // WHAT THE KEEPER CAN SEND, checked against what it SAYS it
                // can send.
                //
                // Personnel.AllAnimations() is the list DocCheck verifies
                // against both animation controllers. If the keeper can
                // produce a trigger the list omits, that check is a lie -
                // it would be proving the wrong set. So the real decision
                // functions are swept here, at load, on the machine that
                // will run them.
                var declared = Personnel.AllAnimations();
                if (declared == null || declared.Count == 0)
                    throw new Exception("no animations declared at all");

                var families = new[] { "guard", "keeper", "medic", "miner", "pilot", "" };
                var actions = new[] {
                    "MindCounter", "ToWork", "StockShelf", "ToHelm", "Break", "Patrol",
                    "TakePost", "CheckWeapon", "HaulOre", "Treat", "SomethingUnmapped", "" };

                foreach (var a in actions)
                    foreach (var f in families)
                        foreach (var armed in new[] { true, false })
                        {
                            string clip = Animation.ForAction(a, f, armed);
                            if (clip == null) continue;
                            if (!declared.Contains(clip))
                                throw new Exception("the keeper can send '" + clip +
                                                    "', which AllAnimations does not list");

                            // The rule the whole layer split exists for.
                            if (armed && Animation.LayerOf(clip) == AnimLayer.Upper)
                                throw new Exception("an armed person would be given the "
                                    + "upper clip '" + clip + "', which takes the palms "
                                    + "and fingers and drops the weapon");
                        }

                foreach (var firing in new[] { true, false })
                    foreach (var aiming in new[] { true, false })
                    {
                        string clip = Animation.ForGun(firing, aiming, true);
                        if (!declared.Contains(clip))
                            throw new Exception("the gunnery layer can send an undeclared '"
                                                + clip + "'");
                        if (Animation.LayerOf(clip) != AnimLayer.Weapon)
                            throw new Exception("the gunnery layer sent a non-weapon clip");
                    }

                // Every held clip must have a way out, or its pose is
                // permanent.
                foreach (var t in Animation.Custom())
                {
                    if (!Animation.Holds(t)) continue;
                    if (!declared.Contains(Animation.StopFor(Animation.LayerOf(t))))
                        throw new Exception("'" + t + "' can be started but never stopped");
                }

                return declared.Count + " triggers, " +
                       Animation.Custom().Count + " of them ours";
            });

            Probe(results, "richhud.terminal", () =>
            {
                // The page layer, checked the same way: on a world without
                // Rich HUD every one of these must decline quietly rather
                // than throw, because that is the path almost every player
                // takes. Building pages while disconnected must be a no-op,
                // not an exception and not a half-built menu.
                if (!RichHudReady)
                {
                    var keys = new List<string> { "probe" };
                    var titles = new List<string> { "Probe" };

                    if (RichHudBuildPages(keys, titles, null) != 0)
                        throw new Exception("built pages while disconnected");
                    if (RichHudPagesReady)
                        throw new Exception("claims pages exist while disconnected");
                    if (RichHudSetPageText("probe", "x"))
                        throw new Exception("set text on a page that cannot exist");
                    if (RichHudMenuOpen)
                        throw new Exception("reports an open menu with no menu");
                    if (RichHudToggleMenu())
                        throw new Exception("toggled a menu that is not there");
                }

                // Mismatched lists are a caller bug, and the answer is to
                // build nothing rather than to pair a title with the wrong
                // page. Checked in both states.
                if (RichHudBuildPages(new List<string> { "a", "b" },
                                      new List<string> { "only one" }, null) != 0)
                    throw new Exception("accepted mismatched key and title lists");

                if (RichHudBuildPages(null, null, null) != 0)
                    throw new Exception("accepted null lists");

                if (RichHudSetPageText(null, "x"))
                    throw new Exception("accepted a null page key");

                if (RichHudPageCount < 0)
                    throw new Exception("page count is negative");

                return RichHudReady
                    ? RichHudPageCount + " page(s), menu " + (RichHudMenuOpen ? "open" : "shut")
                    : "no terminal (Rich HUD absent)";
            });

            Probe(results, "world.seed", () =>
            {
                // The chain key's raw material. It does not have to be
                // secret, but it does have to EXIST - a world that returns
                // nothing here would key every ledger identically.
                string seed = WorldSeedMaterial();
                if (string.IsNullOrEmpty(seed))
                    throw new Exception("no seed material at all");
                if (seed.Length < 8)
                    throw new Exception("seed material is suspiciously short: " + seed);

                return seed.Length + " chars of seed material";
            });

            Probe(results, "nav.corridor", () =>
            {
                // THE PROBE THAT DECIDES WHERE NPC SHIPS FLY.
                //
                // Written so it can genuinely fail. The obvious version of
                // this - "ask for a corridor and check nothing threw" -
                // would pass against an implementation that returned Clear
                // unconditionally, which is precisely the implementation
                // that flies ships into asteroids. So this asserts that the
                // ledger MOVED, that a far-away query declines a planet,
                // and that the pipeline end to end produces a usable plan.

                int before = NavLedger.Probes;

                // Somewhere the world almost certainly has nothing: two
                // points a kilometre apart, a long way out. The answer is
                // not asserted - what is asserted is that asking counted.
                Vector3D a = new Vector3D(1.0e9, 1.0e9, 1.0e9);
                Vector3D b = a + new Vector3D(1000.0, 0.0, 0.0);
                var probe = ProbeCorridor(a, b, 10.0, "selftest");

                if (NavLedger.Probes != before + 1)
                    throw new Exception("ProbeCorridor did not record to the ledger - " +
                                        "Phase 0 would measure nothing and a planner " +
                                        "would be costed against a guess");

                // Deep space, a billion kilometres out: there is no planet
                // there, and claiming one would send every route on a climb
                // to an imaginary orbit.
                var far = PlanetNear(a);
                if (far.IsValid)
                    throw new Exception("PlanetNear found a planet at 1e9 - routing would " +
                                        "climb to an altitude that does not exist");

                // End to end: probe answer plus planet in, plan out, and
                // the plan has to survive the sanity check that keeps NaN
                // waypoints away from the autopilot.
                var plan = Navigation.Decide(a, b, probe, far);
                if (plan == null)
                    throw new Exception("Navigation.Decide returned nothing");
                if (!Navigation.PlanIsSane(plan))
                    throw new Exception("Navigation.Decide produced a plan with a NaN or " +
                                        "infinite waypoint - the autopilot would chase it forever");

                // The flag that makes Keen's own octree do the half of the
                // job this mod deliberately does not: it is set in
                // SetCourse, and losing it would silently hand every grid
                // collision back to the mod without anything failing.
                // The other public this probe is responsible for. A sync
                // distance of zero means the read failed, and /hope diag
                // would then print a reassuring zero at exactly the moment
                // somebody is trying to work out why nothing spawns.
                int sync = SyncDistanceMetres();
                if (sync <= 0)
                    throw new Exception("SyncDistanceMetres read " + sync + " - /hope diag " +
                                        "would report a world setting it cannot actually see");

                return "corridor probe records to the ledger; deep space declines a planet; " +
                       "plan sane; sync " + sync + "m; verdict: " + NavLedger.Verdict();
            });

            Probe(results, "crime.hunters", () =>
            {
                // CAN THE LAW ACTUALLY REACH YOU WHERE YOU ARE?
                //
                // This is the check that was missing, and its absence was
                // silent for the worst possible reason: every part of the
                // machinery was working. CheckBounties picked a rule,
                // ExecuteSpawn resolved Environment.Any from the player's
                // position, HullSuitsSpawn correctly refused to drop an ion
                // hull into atmosphere, and PickSuitablePrefab correctly
                // looked for a better one in the same rule. There simply was
                // not one, in any hunter rule, so on a planet the answer was
                // always "not spawning it here" - and the player got a
                // notification saying they were being looked for, followed
                // by nothing at all.
                //
                // Prefab thrust only exists where the definitions do, which
                // is here and not in the offline harness. So this walks the
                // real hunter pools and asserts each rule can field a hull
                // in every environment it is allowed to be sent to.
                var director = EncounterDirector.Instance;
                if (director == null) return "director not loaded, hunters not checked";

                var cfg = director.Config;
                if (cfg == null || cfg.Crime == null) return "no crime settings";

                var pools = new List<string>();
                if (cfg.Crime.HunterRules != null) pools.AddRange(cfg.Crime.HunterRules);
                if (cfg.Crime.SyndicateHunterRules != null)
                    pools.AddRange(cfg.Crime.SyndicateHunterRules);

                if (pools.Count == 0) return "no hunter rules configured";

                int checkedRules = 0, planetCapable = 0;

                for (int i = 0; i < pools.Count; i++)
                {
                    var rule = cfg.FindRule(pools[i]);
                    if (rule == null)
                        throw new Exception("hunter rule '" + pools[i] + "' does not exist, " +
                                            "so nobody is ever sent for that tier");

                    checkedRules++;

                    bool mayFlyPlanet = rule.Environment != Environment.Space;
                    bool mayFlySpace = rule.Environment != Environment.Planet;

                    bool hasPlanetHull = false, hasSpaceHull = false;

                    for (int p2 = 0; p2 < rule.Prefabs.Count; p2++)
                    {
                        var choice = rule.Prefabs[p2];
                        if (choice == null || string.IsNullOrEmpty(choice.Name)) continue;
                        if (!PrefabExists(choice.Name)) continue;

                        if (PrefabAtmosphericFraction(choice.Name) >=
                            cfg.MinAtmosphericThrustFraction) hasPlanetHull = true;

                        if (PrefabVacuumFraction(choice.Name) >=
                            cfg.MinAtmosphericThrustFraction) hasSpaceHull = true;
                    }

                    if (mayFlyPlanet && !hasPlanetHull)
                        throw new Exception("hunter rule '" + rule.Name + "' may be sent to a " +
                                            "planet and owns no hull that can fly there - a " +
                                            "warrant on the ground would go unanswered");

                    if (mayFlySpace && !hasSpaceHull)
                        throw new Exception("hunter rule '" + rule.Name + "' may be sent to " +
                                            "space and owns no hull that works there");

                    if (mayFlyPlanet) planetCapable++;
                }

                return checkedRules + " hunter rule(s), " + planetCapable +
                       " able to reach a planet";
            });

            Probe(results, "turrets.neutrals", () =>
            {
                // No grid, no turrets, no exception. The live effect of
                // this call cannot be probed at load - there is nothing
                // spawned yet - so what is proved here is that it is safe
                // to call and that the pure rule behind it holds.
                if (SetTurretNeutralTargeting(0L, false) != 0)
                    throw new Exception("entity 0 reported turrets changed");
                if (SetTurretNeutralTargeting(-1L, false) != 0)
                    throw new Exception("a missing grid reported turrets changed");

                if (!Behaviour.FactionAttacksNeutrals("SPRT") ||
                    !Behaviour.FactionAttacksNeutrals("FCTR,SPRT") ||
                    !Behaviour.FactionAttacksNeutrals(" sprt "))
                    throw new Exception("pirates stopped counting as hostile to everybody");
                if (Behaviour.FactionAttacksNeutrals("HWDN") ||
                    Behaviour.FactionAttacksNeutrals("") ||
                    Behaviour.FactionAttacksNeutrals(null))
                    throw new Exception("a non-pirate faction read as hostile to everybody");

                return "safe on nothing; pirates still exempt";
            });

            Probe(results, "staff.receipts", () =>
            {
                // The receipt is what tells a crew member from a player,
                // and a character nobody spawned must never carry one.
                if (IsModSpawnedCharacter(0L))
                    throw new Exception("entity 0 read as a character this mod spawned");

                const long token = -987654321L;
                bool had = IsModSpawnedCharacter(token);
                if (had) throw new Exception("the probe's own token was already on the books");

                NoteSpawnedCharacter(token);
                if (!IsModSpawnedCharacter(token))
                    throw new Exception("a receipt did not survive being written");

                // The reading this fixes: a crew member reads back as
                // IsPlayer TRUE, because bot identities are not marked as
                // NPCs by the game. Ours plus that must still be staff.
                var asGame = new CharacterInfo
                {
                    EntityId = token, IsDead = false, IsPlayer = true, IsOurs = true
                };
                if (!asGame.IsLiveStaff)
                    throw new Exception("a live crew member of ours read as not staff");

                asGame.IsDead = true;
                if (asGame.IsLiveStaff)
                    throw new Exception("a dead crew member read as staff");

                ForgetSpawnedCharacter(token);
                if (IsModSpawnedCharacter(token))
                    throw new Exception("a receipt survived being forgotten");

                return SpawnedCharacterCount + " receipt(s) held";
            });

            Probe(results, "staff.cleanup", () =>
            {
                // Removing crew is how a world that filled up with them
                // gets cleared, so the guard on it is worth a probe of
                // its own: no receipt, no removal.
                if (RemoveStaffCharacter(0L))
                    throw new Exception("entity 0 was accepted for removal");
                if (RemoveStaffCharacter(-424242L))
                    throw new Exception("a character with no receipt was accepted for removal");

                if (CountLiveStaff(null, Vector3D.Zero, 100.0) != 0 ||
                    CountLiveStaff(new List<long>(), Vector3D.Zero, 100.0) != 0)
                    throw new Exception("an empty crew list counted somebody");
                if (CountLiveStaff(new List<long> { 0L, -1L }, Vector3D.Zero, 100.0) != 0)
                    throw new Exception("missing characters counted as live staff");

                return "no receipt, no removal";
            });

            Probe(results, "autopilots.find", () =>
            {
                // No grid, no pilots - and no exception on the way.
                if (FindAutopilotBlocks(0L).Count != 0)
                    throw new Exception("entity 0 reported autopilot blocks");
                if (FindAutopilotBlocks(-1L).Count != 0)
                    throw new Exception("a missing grid reported autopilot blocks");

                // The type test, proved against the game's own hulls. Every
                // Automatons perimeter drone carries an AI Flight (Move)
                // block; the respawn rover carries nothing that flies. If
                // the game ever renames the type, the drone reads 0 here
                // and every warden gets two pilots again.
                int drone = PrefabAutopilotCount("DS_PerimeterDrone");
                if (drone < 1)
                    throw new Exception("DS_PerimeterDrone read " + drone +
                                        " autopilot blocks; the type test no longer matches the game");
                int rover = PrefabAutopilotCount("RespawnRover");
                if (rover != 0)
                    throw new Exception("RespawnRover read " + rover + " autopilot blocks");
                if (PrefabAutopilotCount("") != 0 ||
                    PrefabAutopilotCount("NoSuchPrefab_HopelessEnc") != 0)
                    throw new Exception("an empty or unknown prefab reported autopilot blocks");

                return "perimeter drone " + drone + ", rover " + rover;
            });

            Probe(results, "autopilots.hold", () =>
            {
                if (HoldAutopilotsOff(null) != 0 || HoldAutopilotsOff(new List<long>()) != 0)
                    throw new Exception("nothing to hold switched something off");
                if (HoldAutopilotsOff(new List<long> { -1L, 0L }) != 0)
                    throw new Exception("missing blocks were counted as switched off");
                if (ReleaseAutopilots(null) != 0 || ReleaseAutopilots(new List<long>()) != 0)
                    throw new Exception("nothing to release switched something on");
                if (ReleaseAutopilots(new List<long> { -1L, 0L }) != 0)
                    throw new Exception("missing blocks were counted as switched on");
                return "empty and missing ids are no-ops";
            });

            Probe(results, "prefabs.atmosphere", () =>
            {
                // Vanilla's own hulls are the fixture. RespawnRover has no
                // thrusters at all and must read as 1.0 - "not a flight
                // question" - because muting every thrusterless prefab
                // would take out every station in the game.
                double rover = PrefabAtmosphericFraction("RespawnRover");
                if (rover < 0.999)
                    throw new Exception("a thrusterless hull scored " + rover.ToString("F2") +
                                        " instead of passing");

                if (PrefabAtmosphericFraction("") < 0.999)
                    throw new Exception("an empty prefab name should pass, not mute a rule");

                // And a name that does not exist must fail OPEN rather than
                // silently muting somebody's rule.
                if (PrefabAtmosphericFraction("NoSuchPrefab_HopelessEnc") < 0.999)
                    throw new Exception("an unknown prefab muted itself instead of failing open");

                // The measurement that matters, taken against the hulls the
                // bug was reported on. C30_Military_Escort is 100 percent
                // ion in a stock install - 0.20 atmospheric - and it is on
                // WardenPatrol, which the crime system sends after players.
                // If this ever reads high, an ion warship is being cleared
                // to fly on a planet again.
                double ion = PrefabAtmosphericFraction("C30_Military_Escort");
                if (ion > 0.5)
                    throw new Exception("an all-ion warden hull scored " + ion.ToString("F2") +
                                        " atmospheric, which would clear it to fly on a planet");

                // AND THE MIRROR - an atmospheric-only hull must read LOW in
                // vacuum, or the reverse gate is not gating anything.
                //
                // THIS ASSERTION SHIPPED BROKEN ONCE, and the way it broke is
                // worth keeping. The fixture was Eco_Ship_RookGunship, on the
                // strength of it measuring 1.00 atmospheric. It measures 1.00
                // in VACUUM as well, because it is a HYDROGEN ship - good
                // everywhere, which is exactly why it is a poor fixture for a
                // test about being good in only one place. The probe threw on
                // every world it ran on, and it was mine.
                //
                // Eco_Ship_Pirate_CR2Shrike is the real thing: 1.00
                // atmospheric, 0.00 vacuum, measured off the game's own
                // definitions.
                const string AtmosphericOnly = "Eco_Ship_Pirate_CR2Shrike";
                double atmoDown = 0.0, atmoInSpace = 0.0;

                // AND IT IS ONLY ASKED WHERE IT CAN BE ANSWERED. Both scans
                // fail OPEN at 1.0 for a prefab that is not loaded, so an
                // absent fixture is indistinguishable from a broken gate.
                // Asserting anyway turns "this world does not have that ship"
                // into a red self-test line, which is how a probe stops being
                // believed.
                if (PrefabExists(AtmosphericOnly))
                {
                    atmoDown = PrefabAtmosphericFraction(AtmosphericOnly);
                    atmoInSpace = PrefabVacuumFraction(AtmosphericOnly);

                    if (atmoDown < 0.5)
                        throw new Exception("an atmospheric hull scored " +
                                            atmoDown.ToString("F2") + " atmospheric");
                    if (atmoInSpace > 0.5)
                        throw new Exception("an atmospheric hull scored " +
                                            atmoInSpace.ToString("F2") + " in vacuum, which " +
                                            "would clear it for a space spawn where it cannot move");
                }

                // Ion is the other way round: fine in vacuum.
                double ionInSpace = PrefabVacuumFraction("C30_Military_Escort");
                if (ionInSpace < 0.5)
                    throw new Exception("an ion hull scored " + ionInSpace.ToString("F2") +
                                        " in vacuum, where it should be at its best");

                if (PrefabVacuumFraction("") < 0.999 ||
                    PrefabVacuumFraction("NoSuchPrefab_HopelessEnc") < 0.999)
                    throw new Exception("the vacuum scan does not fail open");

                return PrefabExists(AtmosphericOnly)
                    ? string.Format("ion {0:F2} atmo / {1:F2} vacuum, atmospheric {2:F2} / {3:F2}",
                                    ion, ionInSpace, atmoDown, atmoInSpace)
                    : string.Format("ion {0:F2} atmo / {1:F2} vacuum; no atmospheric-only " +
                                    "fixture in this world, mirror not asserted",
                                    ion, ionInSpace);
            });

            Probe(results, "grids.anchor", () =>
            {
                // Like the motion probes, this one must not go looking for a
                // real grid to write on: a self-test that edits a player's
                // CustomData would be an appalling thing to ship. So it
                // checks the refusals, and exercises the merge for real -
                // the merge being the half that can actually destroy data.
                const long nobody = 0L;

                var anchor = FindControlAnchor(nobody);
                if (anchor.Found) throw new Exception("found an anchor on a grid that does not exist");

                string data;
                if (ReadAnchorData(nobody, out data))
                    throw new Exception("read CustomData off a block that does not exist");
                if (WriteAnchorData(nobody, "x"))
                    throw new Exception("wrote CustomData to a block that does not exist");

                // The promise the whole feature rests on, checked at runtime
                // and not only in the harness: writing our section into
                // somebody else's CustomData and removing it again has to
                // give their text back untouched.
                const string foreign = "@1 TextPanel\nsourceTag=Cargo";
                var orders = new BrainOrders { Rule = "SelfTest", Role = GridBrain.RolePark };
                string merged = GridBrain.Write(foreign, orders);

                if (GridBrain.Read(merged).Rule != "SelfTest")
                    throw new Exception("orders did not survive a merge");
                if (GridBrain.Clear(merged) != foreign)
                    throw new Exception("MERGE IS DESTRUCTIVE - foreign CustomData was not restored");

                return "anchor lookup declines a missing grid; merge preserves foreign CustomData";
            });

            Probe(results, "personnel.agents", () =>
            {
                // This probe used to ask only whether an agent EXISTS, and
                // that question was the wrong one - it is answerable yes for
                // agents this mod can never spawn. It now reports what can
                // actually be created, because the gap between those two
                // shipped as a working feature for four versions.
                AgentKind vanilla;
                bool haveVanilla = TryGetAgent("Astronaut", out vanilla);

                int spawnable = 0, defined = 0;
                var names = new[] { "HopelessKeeper", "HopelessWorker",
                                    "HopelessGuard", "HopelessPilot" };
                for (int i = 0; i < names.Length; i++)
                {
                    AgentKind k;
                    if (!TryGetAgent(names[i], out k)) continue;
                    defined++;
                    if (k == AgentKind.Animal) spawnable++;
                }

                // Counting nobody near nowhere must be 0 rather than a throw.
                if (CountPersonnelNear(new List<long> { 0L }, ReferencePoint(), 50.0) != 0)
                    throw new Exception("counted a witness that does not exist");

                if (defined == 0)
                    throw new Exception("this mod's own bot definitions did not load at all");

                if (spawnable == 0)
                    throw new Exception(
                        "NO PERSONNEL CAN SPAWN. " + defined + " of this mod's agents are " +
                        "defined but none is an AnimalBot, and SpawnBot - the only bot call " +
                        "a mod may make - looks up AnimalBot only. Vanilla Astronaut " +
                        (haveVanilla ? "has the same problem (" + vanilla + ")" : "is missing too") +
                        ". Staff will never appear until the definitions change type.");

                return spawnable + " of " + defined + " agents are spawnable; " +
                       "witness count declines a missing bot";
            });

            Probe(results, "definitions.spawnGroupTags", () =>
            {
                // The import path's one game call. If descriptions ever
                // stop coming through, every content pack silently stops
                // being seen - so it is worth a line of its own.
                var groups = GetSpawnGroupDetails();
                if (groups.Count == 0) throw new Exception("zero spawn groups readable");

                int described = 0, packs = 0;
                for (int i = 0; i < groups.Count; i++)
                {
                    if (!string.IsNullOrEmpty(groups[i].Description)) described++;
                    if (MesImport.IsMesGroup(groups[i].Description)) packs++;
                }
                return groups.Count + " group(s), " + described + " with a description, " +
                       packs + " from content packs";
            });

            Probe(results, "definitions.prefabList", () =>
            {
                var p = GetPrefabNames(null);
                if (p.Count == 0) throw new Exception("zero prefab definitions found");
                return p.Count + " prefabs";
            });

            Probe(results, "definitions.prefabStore", () =>
            {
                // Two known-vanilla prefabs, one of each answer. If this
                // probe ever reports both the same, the object-builder walk
                // has stopped working and every station rule is guessing.
                bool shop = PrefabHasStore("Economy_SpaceStation_10");
                bool notShop = PrefabHasStore("P5_ProspectingStation");
                if (shop && !notShop) return "store detection agrees with vanilla";
                if (!shop && !notShop) throw new Exception(
                    "Economy_SpaceStation_10 reports no store - block walk is broken");
                return "inconclusive (prefabs missing?) shop=" + shop + " notShop=" + notShop;
            });

            Probe(results, "factions.tags", () =>
            {
                var npc = GetFactionTags(true);
                var all = GetFactionTags(false);
                if (all.Count == 0) throw new Exception("no factions at all - war rules will spawn neutral");
                return npc.Count + " NPC of " + all.Count + " faction(s)";
            });

            Probe(results, "prefabs.exists", () =>
            {
                // Cheap and total: if this stops working, every rule in the
                // config gets muted at once and the world goes empty.
                if (!PrefabExists("Economy_SpaceStation_10"))
                    throw new Exception("a known vanilla prefab reports as absent");
                if (PrefabExists("NoSuchPrefabAnywhere_HopelessEnc"))
                    throw new Exception("a nonsense prefab reports as present");
                return "existence check agrees with vanilla";
            });

            Probe(results, "prefabs.drop", () =>
            {
                // What stops a station standing in the ground. A zero here
                // on a large station means the bounding box went away and
                // planetary siting is back to burying things.
                double drop = GetPrefabDrop("Economy_Outpost_14");
                if (drop <= 0.0) return "no overhang reported (check for buried stations)";
                return "hull hangs " + drop.ToString("F1") + "m below its origin";
            });

            Probe(results, "prefabs.facts", () =>
            {
                PrefabFacts f;
                if (!TryGetPrefabFacts("Economy_SpaceStation_10", out f))
                    throw new Exception("could not read a known prefab");
                if (f.BlockCount <= 0) throw new Exception("block walk returned nothing");

                // VARIETY IS A REAL MEASUREMENT, not a leftover zero.
                //
                // It is the whole of the display-rack filter, and a field
                // that quietly stayed at zero would reject every prefab in
                // the world - discovery would find nothing and log that it
                // had found nothing, which reads exactly like "no ship mods
                // installed". A silent total failure is the one this has to
                // catch.
                //
                // The floor is deliberately low. Measured off the shipped
                // .sbc files, the least varied prefab in the game with
                // thirty blocks or more is Container_MK-13 at fourteen
                // subtypes, and this station is far above that; asserting
                // "more than one" only proves the walk happened, which is
                // the failure that matters here.
                if (f.BlockVariety <= 1)
                    throw new Exception("block variety came back as " + f.BlockVariety +
                                        " for a whole station - the rack filter would " +
                                        "reject every prefab in the world");

                return f.BlockCount + " blocks of " + f.BlockVariety + " kinds, r=" +
                       f.Radius.ToString("F0") + "m, store=" + f.HasStore;
            });

            Probe(results, "prefabs.pattern", () =>
            {
                // Pure, so a failure here is a logic slip rather than an
                // API change - which is exactly why it is cheap to assert.
                if (!MatchesPattern("MES_CargoShip", "MES_")) throw new Exception("substring");
                if (!MatchesPattern("BS_HeavyFreighter", "*Freighter")) throw new Exception("suffix");
                if (MatchesPattern("RE04_Drone", "RE*Station")) throw new Exception("false positive");
                return "wildcards behave";
            });

            Probe(results, "items.discover", () =>
            {
                var items = DiscoverItems();
                if (items.Count == 0) throw new Exception("no physical items in this world");

                int tradeable = 0;
                for (int i = 0; i < items.Count; i++)
                    if (items[i].CanOrder || items[i].CanOffer) tradeable++;

                return items.Count + " item(s), " + tradeable + " tradeable";
            });

            Probe(results, "items.exists", () =>
            {
                if (!ItemExists("Ore/Iron")) throw new Exception("Ore/Iron reports as absent");
                // NOT a made-up subtype. Asking the game for a definition
                // that cannot exist makes it print "Critical: Definition of
                // ... is missing" into the log, and a mod that cries wolf in
                // somebody's log has no business complaining when they
                // ignore a real error. A malformed id proves the same thing
                // - that a miss returns false - without the game logging it.
                if (ItemExists("NotAnItemAtAll"))
                    throw new Exception("a nonsense item reports as present");
                return "item resolution agrees with vanilla";
            });

            Probe(results, "items.recipes", () =>
            {
                // The whole modded-ore pricing story rests on this. Empty
                // means Better Stone's ores would be priced by guesswork.
                var recipes = GetRecipes();
                if (recipes.Count == 0) throw new Exception("no blueprints readable");
                return recipes.Count + " recipe(s) readable";
            });

            Probe(results, "trade.reach", () =>
            {
                // Read-only. GiveToTrade and TakeFromTrade are deliberately
                // NOT probed: a self-test must never move a player's goods.
                var invs = GetTradeInventories(LocalIdentityId);
                return invs.Count + " inventory(ies) in reach - " +
                       DescribeTradeReach(LocalIdentityId);
            });

            Probe(results, "trade.count", () =>
            {
                int n = CountTradeItems(LocalIdentityId, "Ore/Iron");
                return "counted " + n + " Ore/Iron without throwing";
            });

            Probe(results, "law.war", () =>
            {
                // Both directions of a question that must not throw on
                // tags this world does not have.
                AtWar("SPRT", "NoSuchFaction_HopelessEnc");
                return "war lookup survives an unknown tag";
            });

            Probe(results, "law.jumpRange", () =>
            {
                double km = GetBestJumpRange() / 1000.0;
                return km <= 0.0 ? "no player jump drive standing"
                                 : "best jump " + km.ToString("F0") + "km";
            });

            Probe(results, "law.reputation", () =>
            {
                // Read-only, against a faction that always exists. If the
                // reputation API has moved, every crime and every completed
                // contract would silently do nothing - which looks exactly
                // like a working system nobody has provoked yet.
                var factions = MyAPIGateway.Session != null ? MyAPIGateway.Session.Factions : null;
                if (factions == null) throw new Exception("no faction collection");

                var any = factions.TryGetFactionByTag("SPRT");
                if (any == null) return "no SPRT in this world; reputation untested";

                int rep = factions.GetReputationBetweenPlayerAndFaction(LocalIdentityId,
                                                                       any.FactionId);
                return "readable (SPRT " + rep + ")";
            });

            Probe(results, "law.damageHook", () =>
            {
                var dmg = MyAPIGateway.Session != null ? MyAPIGateway.Session.DamageSystem : null;
                if (dmg == null) throw new Exception(
                    "no damage system - grinding will never be noticed");
                return _damageHooked ? "hooked" : "available, not yet hooked";
            });

            Probe(results, "law.grindType", () =>
            {
                // Grind is what separates a grinder from a gun. If it ever
                // stops resolving, every gunshot would read as theft.
                var grind = MyDamageType.Grind;
                if (grind == MyStringHash.NullOrEmpty) throw new Exception("Grind damage type is null");
                return "Grind resolves";
            });

            Probe(results, "currency.ledger", () =>
            {
                // The chain is the one part that fails silently: a broken
                // hash looks exactly like a working one until somebody
                // reads it. So prove it end to end at startup.
                var probe = new LedgerState();
                var cfg = new CurrencySettings();
                Ledger.Sanitize(probe, cfg, null);

                Ledger.Append(probe, LedgerKind.Adjust, 1L, 2L, 42L, 0.0, "selftest");
                Ledger.Append(probe, LedgerKind.Adjust, 2L, 1L, 7L, 1.0, "selftest");

                string problem;
                if (Ledger.Verify(probe, out problem) >= 0L)
                    throw new Exception("a fresh chain does not verify: " + problem);

                probe.Entries[0].Amount = 43L;
                if (Ledger.Verify(probe, out problem) < 0L)
                    throw new Exception("tampering is NOT detected - the ledger is decorative");

                return "chains and detects tampering";
            });

            Probe(results, "currency.inventory", () =>
            {
                // GiveItems and TakeItems are the whole trade path. If the
                // item ids do not resolve, every purchase fails at the till.
                MyDefinitionId id;
                if (!TryResolveItem("Ingot/Iron", out id))
                    throw new Exception("Ingot/Iron does not resolve");

                var ob = MyObjectBuilderSerializer.CreateNewObject(id) as MyObjectBuilder_PhysicalObject;
                if (ob == null) throw new Exception("cannot build a physical item object");

                return "item ids resolve and build";
            });

            Probe(results, "planets.survey", () =>
            {
                var planets = GetPlanets();
                if (planets.Count == 0) return "no planets - a space-only world";

                var sb = new System.Text.StringBuilder();
                sb.Append(planets.Count).Append(" planet(s): ");
                for (int i = 0; i < planets.Count && i < 4; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(planets[i].Name).Append(' ')
                      .Append((planets[i].AverageRadius / 1000.0).ToString("F0")).Append("km");
                }
                return sb.ToString();
            });

            Probe(results, "content.scan", () =>
            {
                if (!_contentScanned) throw new Exception("ScanContent has not run yet");
                return _worldMods.Count + " mod(s), " +
                       (BlockScanAvailable ? _blockSubtypes.Count + " block subtype(s)"
                                           : "block scan UNAVAILABLE");
            });

            Probe(results, "factions.byTag", () =>
            {
                // SPRT is IsDefault=true in vanilla Factions.sbc, so its absence
                // means either the lookup moved or this is a very unusual world.
                long id;
                return TryGetFactionIdentity("SPRT", out id)
                    ? "SPRT founder=" + id
                    : "SPRT not present in this world";
            });

            Probe(results, "mes.link", () =>
            {
                // MES IS OPTIONAL, so this probe is not "is it connected".
                // On most worlds it is absent and that is the correct
                // state. What is proved is that every accessor answers
                // safely in whichever state this world is in - because the
                // failure this guards against is a mod that stops working
                // when a NEIGHBOUR is missing.
                if (MesGridCount < 0) throw new Exception("a negative MES grid count");

                if (IsMesGrid(0L)) throw new Exception("grid id 0 reported as MES-spawned");
                if (IsMesGrid(-1L)) throw new Exception("a missing grid reported as MES-spawned");

                var banned = MesSpawnGroupBlacklist();
                if (banned == null) throw new Exception("the blacklist came back null");

                // Asking MES to spawn nothing must be refused rather than
                // attempted - an empty group name reaching MES is a bug
                // report on somebody else's mod.
                if (MesSpawn("", Vector3D.Zero, Vector3D.Forward, Vector3D.Up,
                             Vector3D.Zero, null))
                    throw new Exception("an empty spawn group was sent to MES");
                if (MesSpawn(null, Vector3D.Zero, Vector3D.Forward, Vector3D.Up,
                             Vector3D.Zero, null))
                    throw new Exception("a null spawn group was sent to MES");

                // Protection is asked for by GRID, and a grid that is not
                // there cannot be protected. Same shape as the spawn
                // refusals above: a nonexistent id must not reach MES.
                if (MesProtectFromCleanup(0L))
                    throw new Exception("asked MES to spare grid id 0");
                if (MesProtectFromCleanup(-1L))
                    throw new Exception("asked MES to spare a grid that does not exist");

                // And with MES absent, every call has to be a clean no.
                if (!_mesApiReady)
                {
                    if (MesShareLocation(Vector3D.Zero, "HTCU", 1000.0, 60))
                        throw new Exception("shared a location with an MES that is not here");
                    if (MesKnowsLocation(Vector3D.Zero))
                        throw new Exception("an absent MES claimed to know a location");
                    if (banned.Count != 0)
                        throw new Exception("an absent MES returned a blacklist");
                    if (MesCanProtect)
                        throw new Exception("an absent MES offered to spare our grids");
                    return "not installed; every call refuses cleanly";
                }

                // WHICH PARTS ANSWERED, not just "it answered". Every
                // delegate is fetched separately so a signature that moves
                // costs one feature - and a feature that has quietly gone
                // is exactly what a self test should name.
                return "connected: " + MesGridCount + " grid(s) known, " +
                       banned.Count + " group(s) blacklisted, cleanup exemption " +
                       (MesCanProtect ? "available" : "NOT offered by this MES build");
            });

            Probe(results, "panels.readout", () =>
            {
                // The block sweep, exercised where it will actually run.
                // Finding NOTHING is the right answer in most worlds, so
                // what is proved is that it returns rather than throws, that
                // writing to nothing is refused rather than swallowed, and
                // that anything it did find is a panel this mod claims.
                var found = FindHopePanels();
                if (found == null) throw new Exception("the panel sweep returned null");

                for (int i = 0; i < found.Count; i++)
                {
                    if (found[i].EntityId == 0L)
                        throw new Exception("a panel came back with no entity id");

                    // Whatever kind it was filed under, the name must
                    // actually say so - otherwise the sweep and the parser
                    // disagree and a block gets drawn by the wrong feature.
                    //
                    // ASKED THROUGH ClassifyBlock, not by re-listing the
                    // tags here. This probe used to carry its own copy of
                    // the classification, which meant it agreed with
                    // itself and with nothing else. Adding [hope settings]
                    // made the copy stale the same minute: a live world
                    // would have failed this probe for a block the sweep
                    // had filed perfectly correctly.
                    string n = found[i].Name ?? "";
                    PanelKind should;
                    if (!Panels.ClassifyBlock(n, out should))
                        throw new Exception("'" + n + "' was swept up but is not a panel name");
                    if (should != found[i].Kind)
                        throw new Exception("'" + n + "' was filed as " + found[i].Kind +
                                            " but classifies as " + should);
                }

                if (WritePanel(0L, "x")) throw new Exception("writing to id 0 reported success");
                if (WritePanel(-1L, "x"))
                    throw new Exception("writing to a nonexistent block reported success");

                return found.Count + " panel(s); " + Panels.Readable().Length +
                       " readable commands";
            });

            Probe(results, "gunnery.stance", () =>
            {
                // THE FEATURE THAT SHIPPED DOING NOTHING. /hope stance
                // stored a value and printed a sentence; nothing applied
                // it. A ship told to hold fire kept shooting while the
                // manual said it would not.
                //
                // What this probe can prove in a live world is the part
                // that was missing: that the policies differ, that the
                // apply path runs without throwing on a grid that does
                // not exist, and whether this world is one where we stand
                // aside. What it cannot prove is that a turret obeyed -
                // that needs a turret, and it is stated here rather than
                // implied.
                var hold = Fleet.PolicyFor(FleetStance.HoldFire);
                var def = Fleet.PolicyFor(FleetStance.Defensive);
                var agg = Fleet.PolicyFor(FleetStance.Aggressive);

                if (hold.Enabled)
                    throw new Exception("hold fire does not switch weapons off");
                if (!def.Enabled || !def.TargetEnemies)
                    throw new Exception("defensive does not return fire");
                if (def.TargetNeutrals == agg.TargetNeutrals)
                    throw new Exception("defensive and aggressive are the same policy");

                // A missing grid must be a quiet zero, not a throw: the
                // re-apply tick walks stored contracts, and a contract can
                // outlive its grid by a tick or two.
                bool standDown;
                if (ApplyStance(0L, def, out standDown) != 0)
                    throw new Exception("applying a stance to no grid reported success");
                if (CountWeapons(0L) != 0)
                    throw new Exception("counting weapons on no grid returned some");

                return WeaponFrameworkInstalled
                    ? "standing aside: a weapon framework is installed"
                    : "3 stances, " + WeaponFrameworkModIds.Length +
                      " framework id(s) configured";
            });

            Probe(results, "players.identity", () =>
            {
                // WHO IS A PERSON, and the probe that would have caught a
                // release spent greeting wolves.
                //
                // The old test was SteamUserId == 0, and NPC identities
                // from other spawner mods carry the HOST'S id, so they
                // passed as people - and a notice addressed to one of
                // them resolved that borrowed id and landed in a human's
                // chat, past every mute.
                //
                // A silent failure again: TryGetIdentityId returning 0
                // does not throw, it just makes every identity fail the
                // round trip, and then the mod goes SILENT for everyone
                // rather than noisy. Both directions are checked here,
                // because a mute that cannot be escaped is as bad as one
                // that cannot be set.
                long me = LocalIdentityId;
                if (me == 0L) return "no local identity (dedicated server)";

                ulong steam;
                if (!TryGetSteamId(me, out steam) || steam == 0UL)
                    return "FAILED: the local player has no Steam id";

                long back = IdentityForSteamId(steam);
                if (back == 0L)
                    return "FAILED: TryGetIdentityId answered 0 - every " +
                           "identity would fail the round trip and the mod " +
                           "would go silent for everybody";
                if (back != me)
                    return "FAILED: identity round trip gave " + back +
                           " for " + me;
                if (!IsHumanIdentity(me))
                    return "FAILED: the local player is not recognised as a person";

                // The dangerous direction of the Client test: if a host's
                // own client reads null, this mod would go silent for the
                // person who owns the world. Say so here rather than there.
                bool localHasClient = false;
                _playerBuffer.Clear();
                MyAPIGateway.Players.GetPlayers(_playerBuffer);
                foreach (var p in _playerBuffer)
                    if (p != null && p.IdentityId == me) localHasClient = HasClient(p);
                if (!localHasClient)
                    return "FAILED: the local player has no network client, so every " +
                           "notification would be suppressed";

                // Count what the engine calls bots, so a world full of
                // them shows up here rather than in somebody's chat.
                int bots = 0, people = 0;
                _playerBuffer.Clear();
                MyAPIGateway.Players.GetPlayers(_playerBuffer);
                foreach (var p in _playerBuffer)
                {
                    if (p == null) continue;
                    if (p.IsBot) bots++; else people++;
                }

                return "round trip holds; " + people + " person(s), " +
                       bots + " bot(s) the engine flagged, " +
                       SpawnedCharacterCount + " crew this mod spawned and " +
                       "holds a receipt for - none of them get mail";
            });

            Probe(results, "world.siting", () =>
            {
                // BOTH NEW READERS, and the failure they guard against is
                // silent in both directions.
                //
                // If WorldStationSpacing cannot read the economy definition
                // it returns 0 and Siting.MinimumFor quietly substitutes
                // ours - which is correct, but it means the mod is no
                // longer honouring the world's number and nobody would
                // know. If FactionStationPositions throws, the mod goes
                // back to seeding blind on top of vanilla and
                // ProceduralSystems, which is the whole bug this exists
                // to stop.
                double spacing = WorldStationSpacing();
                var stations = FactionStationPositions();

                string how = spacing > 0.0
                    ? "world says " + spacing.ToString("F0") + "m"
                    : "world did not answer; using our " +
                      Siting.FallbackMinimumMetres.ToString("F0") + "m";

                return how + "; " + stations.Count +
                       " faction station(s) known, and no site will be taken " +
                       "within that distance of one";
            });

            Probe(results, "world.speed", () =>
            {
                // THE NUMBER WE FLY SOMEBODY ELSE'S SHIP AT.
                //
                // This probe exists because the failure it catches is
                // silent by construction: WorldMaxSpeed returning 0 does
                // not throw, it just falls back, and the fleet quietly
                // goes back to flying at our constant instead of the
                // world's. That is the exact bug a subscriber had to
                // report, so it gets a probe rather than a comment.
                //
                // It also proves the whitelist claim. Sandbox.Definitions
                // is whitelisted and Sandbox.Game.World is not; if that
                // ever stops being true this line is where it shows.
                double large = WorldMaxSpeed(true);
                double small = WorldMaxSpeed(false);

                if (large < 0.0 || small < 0.0)
                    throw new Exception("a negative speed cap came back");

                // A DEFAULT FleetSettings, not the live one. GameBridge
                // holds no config reference and should not start: the
                // split is what keeps the rest of the mod testable. What
                // this proves is the pair - the world read, and that the
                // resolver never exceeds what came back - which is the
                // half that needs a running game. The live config's own
                // branches are covered in FleetTest.
                var fleet = new FleetSettings();
                double flown = Fleet.CruiseSpeedFor(fleet, large);

                if (Fleet.CruiseSpeedFor(null, large) <= 0.0)
                    throw new Exception("a missing config would stop the fleet dead");

                if (flown <= 0.0)
                    throw new Exception("commanded ships would be flown at " + flown);

                // The whole point: never faster than the world allows.
                if (large > 0.0 && flown > large + 0.001)
                    throw new Exception("would fly a commanded ship at " + flown +
                                        " in a world capped at " + large);

                if (large <= 0.0)
                    return "the world would not say; falling back to " +
                           flown.ToString("0.#") + " m/s";

                return "large " + large.ToString("0.#") + ", small " +
                       small.ToString("0.#") + ", commanded ships fly at " +
                       flown.ToString("0.#") + " m/s";
            });

            Probe(results, "panels.billboard", () =>
            {
                // THE BILLBOARD'S ART, checked where a wrong guess is
                // invisible.
                //
                // A sprite name this build does not have draws NOTHING. No
                // exception, no log line, no missing-texture chequerboard -
                // the sign simply comes out plain, and the only way to find
                // out is to build one and look at it, which is to say
                // nobody finds out.
                //
                // The names are not this mod's to choose. The game builds
                // one LCD sprite per physical item at load, named from the
                // item definition's id, and this probe asks a real surface
                // for the real list and proves the mod's derivation of that
                // name lands on it. A rename in a game update fails here
                // rather than in a screenshot from a subscriber.
                var surface = FindAnyTextSurface();
                if (surface == null)
                    return "not checked; no text surface in this world yet";

                var names = KnownSprites(surface);
                if (names == null || names.Count == 0)
                    return "not checked; this build reports no sprites at all";

                var spec = new SignSpec { ShopName = "probe", Open = true };
                spec.Lines.Add(new SignLine { Item = "Ingot/Iron", Selling = true,
                                              Price = 100, Stock = 10 });

                var wanted = Sign.ArtCandidates(spec);
                if (wanted.Count == 0)
                    throw new Exception("a shop selling iron proposes no picture at all");

                string chosen = Sign.ChooseArt(spec, names);
                if (string.IsNullOrEmpty(chosen))
                    return "no picture for iron among " + names.Count +
                           " sprite(s); signs will draw as text. Tried: " +
                           string.Join(", ", wanted.ToArray());

                // And the seam the other way: whatever was chosen must
                // really be in the list, or the chooser is inventing.
                if (!names.Contains(chosen))
                    throw new Exception("chose '" + chosen + "', which this build does not have");

                return chosen + ", from " + names.Count + " sprite(s)";
            });

            Probe(results, "panels.settings", () =>
            {
                // THE SETTINGS PANEL'S BUTTONS, checked where a dead one
                // would otherwise be invisible.
                //
                // A terminal button whose command no longer exists does
                // NOTHING when pressed. No exception, no log line, no
                // refusal on screen - the player presses it, the panel
                // does not change, and they conclude the mod is broken.
                // Nothing in the game will ever say so, which is exactly
                // why it belongs in the self test.
                var buttons = Panels.SettingsButtons();
                if (buttons == null || buttons.Length == 0)
                    throw new Exception("the settings panel has no buttons");

                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int admin = 0;
                for (int i = 0; i < buttons.Length; i++)
                {
                    var b = buttons[i];
                    if (string.IsNullOrEmpty(b.Id))
                        throw new Exception("a settings button has no control id");

                    // A DUPLICATE ID SILENTLY REPLACES THE EARLIER CONTROL.
                    // Two buttons with one id is one button, and the one
                    // that vanishes is whichever was registered first.
                    if (!seen.Add(b.Id))
                        throw new Exception("two settings buttons share the id '" + b.Id + "'");

                    if (string.IsNullOrEmpty(b.Title))
                        throw new Exception("settings button '" + b.Id + "' has no title");
                    if (string.IsNullOrEmpty(b.Command))
                        throw new Exception("settings button '" + b.Id + "' submits nothing");

                    if (!Commands.IsRegistered(b.Verb))
                        throw new Exception("settings button '" + b.Title + "' submits /" +
                                            HopelessEncountersRelay.Prefix.TrimStart('/') +
                                            " " + b.Command + ", but '" + b.Verb +
                                            "' is not a registered command - pressing it " +
                                            "would do nothing");

                    // The tooltip's promise against the real gate. A button
                    // that says "Admin only" and is not, or says nothing
                    // and is, teaches somebody the wrong thing about who
                    // can run this world.
                    if (Commands.IsAdminOnly(b.Verb) != b.AdminOnly)
                        throw new Exception("settings button '" + b.Title +
                                            "' claims adminOnly=" + b.AdminOnly +
                                            " but /" + b.Verb + " is " +
                                            (b.AdminOnly ? "open to everyone" : "admin only"));
                    if (b.AdminOnly) admin++;
                }

                return buttons.Length + " settings button(s), " + admin +
                       " admin, every command registered";
            });

            Probe(results, "panels.sprites", () =>
            {
                // THE SEAM BETWEEN COMPOSING AND DRAWING.
                //
                // The drawing itself needs a real surface and there may not
                // be one in this world, so what is checked here is the part
                // that is wrong in every world if it is wrong in any: that
                // the text this mod composes reads back as the elements the
                // renderer expects. A rule that stopped being recognised
                // would draw as the word "________", and a bar that stopped
                // being recognised would draw as its own ASCII - both look
                // like a theme that did not apply rather than like a fault,
                // which is exactly the kind of failure that survives.
                string composed = Panels.Render("MARKET",
                    "SECTION\n" + Panels.Rule(20) + "\n" +
                    Panels.BarRow("standing", "-1000", 0.25, 40) + "\nplain line",
                    56, 20);

                var parts = Panels.Classify(composed, 20);
                int rules = 0, bars = 0, headings = 0;
                double fraction = -1.0;

                for (int i = 0; i < parts.Count; i++)
                {
                    if (parts[i].Kind == Panels.PanelElementKind.Rule) rules++;
                    else if (parts[i].Kind == Panels.PanelElementKind.Heading) headings++;
                    else if (parts[i].Kind == Panels.PanelElementKind.Bar)
                    {
                        bars++;
                        fraction = parts[i].Fraction;
                    }
                }

                if (headings < 2)
                    throw new Exception("only " + headings + " heading(s) survived composing - " +
                                        "section names will draw as body text");
                if (rules < 2)
                    throw new Exception("only " + rules + " rule(s) survived composing - " +
                                        "hairlines will draw as rows of underscores");
                if (bars != 1)
                    throw new Exception(bars + " bar(s) survived composing, expected 1 - " +
                                        "bars will draw as their own ASCII");
                if (Math.Abs(fraction - 0.25) > 0.03)
                    throw new Exception("a bar drawn at 25% read back as " +
                                        (fraction * 100.0).ToString("F0") + "%");

                // The texture check must answer without a surface rather
                // than throw, because it is asked on every single redraw.
                SpritesAvailable(null);

                return "layout: " + headings + " headings, " + rules + " rules, " +
                       bars + " bar at " + (fraction * 100.0).ToString("F0") + "%";
            });

            Probe(results, "manual.screen", () =>
            {
                // WHAT THIS CANNOT DO, said plainly: it cannot open the
                // screen. A self-test that threw a full-screen window over
                // the player's face on every world load would be a bug in
                // its own right, and there is no way to close one from code.
                //
                // So what is proved is the part that is provable, which is
                // the part that has actually gone wrong before: that the
                // guard rails refuse rather than draw rubbish, and that the
                // Utilities interface the screen hangs off is live in this
                // context. If Keen ever removed ShowMissionScreen the mod
                // would fail to LOAD rather than fail here, which is a
                // louder failure than this probe could produce anyway.
                if (ShowManual("t", "h", null, "c"))
                    throw new Exception("a null page opened a screen");
                if (ShowManual("t", "h", "", "c"))
                    throw new Exception("an empty page opened a screen");

                if (MyAPIGateway.Utilities == null)
                    throw new Exception("MyAPIGateway.Utilities is null in this context");

                // The words themselves, checked here because a manual that
                // has lost its pages is a broken manual and nobody would
                // find out until they typed the command.
                var pages = Manual.Topics();
                if (pages == null || pages.Count == 0)
                    throw new Exception("the manual has no pages");

                for (int i = 0; i < pages.Count; i++)
                {
                    if (string.IsNullOrEmpty(pages[i].Key))
                        throw new Exception("a manual page has no name");
                    if (string.IsNullOrEmpty(Manual.Page(pages[i])))
                        throw new Exception("manual page '" + pages[i].Key + "' is empty");
                }

                if (string.IsNullOrEmpty(Manual.Contents()))
                    throw new Exception("the contents page is empty");

                // THE REFERENCE PAGE, CHECKED WHERE THE REGISTRY EXISTS.
                //
                // Its body is not in Manual.cs - it is read out of the live
                // command table when a player opens it - so the offline
                // harness cannot see it at all. What it CAN go wrong as is a
                // page that opens blank or names half the commands, and both
                // of those are only visible from in here.
                var generated = Manual.Find(Manual.CommandPageKey);
                if (generated == null)
                    throw new Exception("the manual has no '" + Manual.CommandPageKey + "' page");
                if (!generated.Generated)
                    throw new Exception("the command page is not marked generated, so it would " +
                                        "show its placeholder instead of the command list");

                string listing = Commands.CommandListing(true);
                if (string.IsNullOrEmpty(listing))
                    throw new Exception("the generated command page is empty");

                var registered = Commands.AllNames();
                for (int i = 0; i < registered.Count; i++)
                {
                    if (listing.IndexOf(registered[i], StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;

                    throw new Exception("/hope " + registered[i] + " is registered but missing " +
                                        "from the generated command page");
                }

                return pages.Count + " pages, " + registered.Count + " commands listed" +
                       (IsDedicated ? ", not drawn here" : "");
            });

            Probe(results, "utilities.variables", () =>
            {
                const string k = "HopelessEnc_SelfTest";
                string token = Guid.NewGuid().ToString("N");
                if (!SaveString(k, token)) throw new Exception("write refused (client?)");
                string read;
                if (!LoadString(k, out read) || read != token) throw new Exception("round trip mismatch");
                RemoveKey(k);
                return "round trip ok";
            });

            Probe(results, "utilities.serialization", () =>
            {
                var bytes = Serialize(new int[] { 1, 2, 3 });
                if (bytes == null) throw new Exception("serialize returned null");
                int[] back;
                if (!TryDeserialize(bytes, out back) || back.Length != 3)
                    throw new Exception("deserialize mismatch");
                return bytes.Length + " bytes";
            });

            int failed = 0;
            foreach (var r in results) if (!r.Passed) failed++;
            Log(failed == 0 ? LogLevel.Info : LogLevel.Error,
                string.Format("SelfTest: {0}/{1} passed.", results.Count - failed, results.Count));

            // NAME THE FAILURES IN THE LOG, not only in chat.
            //
            // This line was a bare count for its whole life, and the first
            // time it ever ran in a real world it said 58/60 and nothing
            // else. Two probes had failed and the log did not say which -
            // so the one artefact the workshop page asks people to paste
            // could not answer the question it exists to answer.
            //
            // /hope selftest prints the detail, but only to the person who
            // typed it, only if they are an admin, and only if they think
            // to run it. A log line is what actually arrives attached to a
            // bug report.
            for (int i = 0; i < results.Count; i++)
            {
                if (results[i].Passed) continue;
                Log(LogLevel.Error, "  SelfTest FAILED: " + results[i].Name +
                                    " - " + results[i].Detail);
            }

            return results;
        }

        private static void Probe(List<ProbeResult> into, string name, Func<string> body)
        {
            try { into.Add(new ProbeResult(name, true, body())); }
            catch (Exception e) { into.Add(new ProbeResult(name, false, e.Message)); }
        }

        /// <summary>A world position to probe against - local player, first player, or origin.</summary>
        private static Vector3D ReferencePoint()
        {
            try
            {
                if (!IsDedicated && MyAPIGateway.Session.Player != null)
                    return MyAPIGateway.Session.Player.GetPosition();
                var ps = GetPlayers(false);
                if (ps.Count > 0) return ps[0].Position;
            }
            catch { }
            return Vector3D.Zero;
        }
    }
}
