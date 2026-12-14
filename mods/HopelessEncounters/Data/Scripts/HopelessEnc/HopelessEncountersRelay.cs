using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  EncountersRelay
    //
    //  The one component that loads everywhere, clients included. Its
    //  entire job is: read chat, get it to the server, print what comes
    //  back. No update loop, no entity access, no state.
    //
    //  If a game update breaks THIS, it has broken every mod in existence,
    //  which is the point.
    //
    //  Server-side simulation lives in a separate component that never
    //  runs on a client. This file only dispatches commands.
    // ==================================================================

    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class HopelessEncountersRelay : MySessionComponentBase
    {
        public const string Prefix = "/hope";
        public const string ModVersion = "0.51.1";

        /// <summary>How long a silence has to last before /hope diag calls
        /// it out. Twenty minutes: long enough that a quiet stretch is not
        /// reported as a fault, short enough that a real stall is caught in
        /// the same session it starts.</summary>
        public const double QuietSeconds = 1200.0;

        private GameBridge.MessageEnteredHandler _chatHandler;
        private bool _chatHooked;

        public override void LoadData()
        {
            // THIS COMPONENT LOADS ON EVERY CLIENT, so a throw here is not
            // one broken world - it is every player who joins. Nothing in
            // here is worth crashing somebody's game over: without the
            // relay the mod is silent, which is survivable, and a crash is
            // not.
            try { LoadDataCore(); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Error,
                    "The relay failed to load and this mod will be silent: " +
                    e.GetType().Name + ": " + e.Message);
            }
        }

        private void LoadDataCore()
        {
            Instance = this;
            if (!GameBridge.Init()) return;

            // Register on both sides. The receiver callback is only ever
            // invoked server-side; passing it on a client is harmless.
            Net.Register(OnCommandFromNetwork);

            // Listen for MES here rather than in BeforeStart: SE runs LoadData
            // on every component before BeforeStart on any of them, and MES
            // broadcasts its API from ITS BeforeStart. Registering later is a
            // coin toss on component order.
            GameBridge.MesAttach();

            if (GameBridge.IsServer)
                Commands.RegisterBuiltins();
        }

        public override void BeforeStart()
        {
            try { BeforeStartCore(); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Error,
                    "The relay's start-up failed; chat and the terminal panels may be " +
                    "missing: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private void BeforeStartCore()
        {
            // Chat is client-side. A dedicated server has no local human,
            // so there is nothing to hook and HookChat returns false.
            if (GameBridge.IsDedicated) return;

            _chatHandler = new GameBridge.MessageEnteredHandler(Prefix, OnLocalChat);
            _chatHooked = GameBridge.HookChat(_chatHandler);

            // The terminal shop counter. Client-side for the same reason
            // chat is: it is a screen, and a dedicated server has nobody
            // looking at one.
            GameBridge.RegisterShopControls(SubmitCommand);
            GameBridge.RegisterFleetControls(SubmitCommand);
            GameBridge.RegisterPanelControls(SubmitCommand);

        }

        protected override void UnloadData()
        {
            try { UnloadDataCore(); }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "The relay's unload threw: " + e.Message);
            }
        }

        private void UnloadDataCore()
        {
            Instance = null;

            if (_chatHooked && _chatHandler != null)
                GameBridge.UnhookChat(_chatHandler);

            _chatHandler = null;
            _chatHooked = false;

            Net.Unregister();
            GameBridge.Unload();
        }

        /// <summary>
        /// Fires only in the process where a human typed. The branch below is
        /// the whole SP/host/DS difference: SP and host dispatch in-process,
        /// a client puts it on the wire. Same code path either way.
        /// </summary>
        private void OnLocalChat(string message)
        {
            try
            {
                // THE MANUAL NEVER GOES ON THE WIRE.
                //
                // It is static text. It needs no world state, no wallet and
                // no server, so asking a server for it would be pure
                // latency - and worse, it would mean the one thing a player
                // reaches for when something is broken is the one thing that
                // stops working when the server side is broken.
                //
                // Handling it here also puts the screen in the process that
                // has a screen. ShowMissionScreen draws for the local human;
                // called on a server on behalf of a remote player it would
                // either do nothing or open a window on the host's monitor.
                if (TryShowManual(message)) return;

                if (GameBridge.IsServer)
                {
                    var player = MyAPIGateway.Session.Player;
                    ulong steam = player == null ? 0UL : player.SteamUserId;
                    Dispatch(steam, message, localEcho: true);
                }
                else
                {
                    Net.SendCommand(message);
                }
            }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Error, "OnLocalChat threw: " + e.Message);
            }
        }

        /// <summary>
        /// Open the manual locally if that is what was typed.
        ///
        /// Returns true when it handled the line, meaning the caller must
        /// NOT go on to dispatch or transmit it. Returns false for anything
        /// else, including a manual command it could not draw - in that case
        /// the line carries on to the server and comes back as chat, which
        /// is a worse manual but is never no manual.
        /// </summary>
        private bool TryShowManual(string message)
        {
            try
            {
                if (string.IsNullOrEmpty(message)) return false;
                if (GameBridge.IsDedicated) return false;

                string rest = message.Trim();
                if (!rest.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return false;
                rest = rest.Substring(Prefix.Length).Trim();

                int space = rest.IndexOf(' ');
                string verb = space < 0 ? rest : rest.Substring(0, space);
                string arg = space < 0 ? "" : rest.Substring(space + 1).Trim();

                if (!verb.Equals("manual", StringComparison.OrdinalIgnoreCase) &&
                    !verb.Equals("guide", StringComparison.OrdinalIgnoreCase))
                    return false;

                if (arg.Length == 0) return ShowContents();

                var topic = Manual.Find(arg) ?? Manual.ForCommand(arg);
                if (topic == null)
                {
                    // Say so in chat and show the contents, rather than
                    // opening a screen headed with a page that is not there.
                    GameBridge.ShowLocalChat("Hopeless", Manual.NotFound(arg));
                    return ShowContents();
                }

                return ShowPage(topic);
            }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "TryShowManual threw: " + e.Message);
                return false;
            }
        }

        /// <summary>The contents page. Its button leaves the manual, because
        /// there is nowhere further back to go.</summary>
        private static bool ShowContents()
        {
            return GameBridge.ShowManual(Manual.ScreenTitle, "Contents",
                                         Manual.Contents(), Manual.CloseCaption);
        }

        /// <summary>
        /// One page, with the button wired to come back here.
        ///
        /// The command page is the one whose body is not in Manual.cs: it is
        /// read out of the live registry so it cannot go stale, and it is
        /// filtered by who is asking so nobody is shown a command the server
        /// will refuse them.
        /// </summary>
        private static bool ShowPage(ManualTopic topic)
        {
            try
            {
                string body;

                if (string.Equals(topic.Key, Manual.CommandPageKey, StringComparison.OrdinalIgnoreCase))
                {
                    var player = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.Player;
                    bool admin = player != null && GameBridge.IsAdmin(player.SteamUserId);

                    body = Commands.CommandListing(admin);
                }
                else
                {
                    body = Manual.Page(topic);
                }

                return GameBridge.ShowManual(Manual.ScreenTitle, topic.Title, body,
                                             Manual.BackCaption,
                                             delegate { ShowContents(); });
            }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Warn, "TryShowManual threw: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Submit a command as though the local player had typed it.
        ///
        /// This is what the terminal shop buttons call, and routing them
        /// here rather than into the director directly is the entire reason
        /// that UI needed no new server code. A button produces a string, a
        /// string goes where a typed string goes: dispatched in place on a
        /// host, put on the wire from a client, re-validated server-side
        /// against the real stock and the real wallet either way.
        ///
        /// A button therefore has exactly the authority a player already
        /// has, which is the only amount it should ever have.
        /// </summary>
        public static void SubmitCommand(string command)
        {
            if (string.IsNullOrEmpty(command)) return;

            var relay = Instance;
            if (relay == null) return;

            relay.OnLocalChat(command);
        }

        /// <summary>Set in BeforeStart so static callers can reach the relay.</summary>
        public static HopelessEncountersRelay Instance;

        private void OnCommandFromNetwork(ulong senderSteamId, string message)
        {
            Dispatch(senderSteamId, message, localEcho: false);
        }

        private void Dispatch(ulong senderSteamId, string message, bool localEcho)
        {
            if (!GameBridge.IsServer) return;

            string reply;
            try
            {
                reply = Commands.Execute(senderSteamId, message);
            }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Error, "Command threw: " + e.Message);
                reply = "Command failed: " + e.Message;
            }

            if (string.IsNullOrEmpty(reply)) return;

            // EVERY COMMAND AND ITS ANSWER GO TO THE LOG.
            //
            // The chat window cannot be copied out of. A player who is asked
            // what /hope staff said has to photograph their screen and type
            // it back, and what comes back is a paraphrase of a paraphrase -
            // which is how a question gets answered wrongly twice before
            // anybody looks at the real output.
            //
            // The log can be sent whole. This is the same reason the load
            // self-test writes its result there rather than waiting to be
            // asked: a bug report is worth having only if the log already
            // contains the answer.
            //
            // It is not chat, so it costs a player nothing, and it only ever
            // fires on a command somebody typed - there is no background
            // traffic here to drown a log in.
            LogCommand(senderSteamId, message, reply);

            if (localEcho)
                GameBridge.ShowLocalChat("HopelessEnc", reply);
            else
                Net.SendResponse(senderSteamId, reply);
        }

        /// <summary>
        /// Write a command and its answer to the log, one line per line of
        /// output so a long reply stays readable and greppable.
        /// </summary>
        private static void LogCommand(ulong senderSteamId, string message, string reply)
        {
            try
            {
                GameBridge.Log(LogLevel.Info, string.Format(
                    "command from {0}: {1}", senderSteamId, (message ?? "").Trim()));

                var lines = (reply ?? "").Replace("\r\n", "\n").Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    // Blank lines are layout for the chat window and carry
                    // nothing here, so they are dropped rather than filling
                    // the log with empty entries.
                    if (lines[i].Trim().Length == 0) continue;
                    GameBridge.Log(LogLevel.Info, "  | " + lines[i]);
                }
            }
            catch (Exception e)
            {
                // A logging failure must never take a command down with it.
                GameBridge.Log(LogLevel.Warn, "Logging a command reply threw: " + e.Message);
            }
        }
    }

    // ==================================================================
    //  HudTerminal - the Rich HUD pages, filled from the command surface.
    //
    //  Lives here rather than in the director because the director is
    //  SERVER-side: its Instance is null on a machine that joined someone
    //  else's world, which is where most people will be looking at this.
    //  The relay runs everywhere, and it already owns Commands.
    //
    //  HOW A PAGE GETS ITS TEXT.
    //
    //  Commands run on the server and nowhere else - Dispatch returns
    //  early otherwise, and that is what makes authority checkable. So
    //  there are two paths, and they are genuinely different:
    //
    //    Single player, or a listen host: we ARE the server. Execute runs
    //    in-process and hands the text straight back.
    //
    //    A client on a dedicated server: the command goes over the wire as
    //    if it had been typed, and the reply comes back as a Response
    //    packet. Offer() intercepts that reply and puts it in the page
    //    instead of the chat window, so a refreshing panel does not fill
    //    somebody's chat with its own output.
    //
    //  THE HONEST LIMITATION. Response packets carry no correlation id, so
    //  the interception is "the next reply, once, within a few seconds of
    //  asking". If a player types a command at the exact moment a page
    //  refreshes, the panel can show the answer to what they typed. It
    //  self-corrects on the next refresh, nothing is lost, and adding an
    //  id would change a wire format that older clients still speak. That
    //  trade is deliberate and is why the window is short.
    // ==================================================================
    public static class HudTerminal
    {
        /// <summary>How long a request stays willing to claim a reply.</summary>
        private const double ClaimWindowSeconds = 6.0;

        private static readonly List<HudPageSpec> _pages = new List<HudPageSpec>();
        private static bool _built;
        private static int _cursor;
        private static double _lastRefresh;
        private static string _awaitingKey;
        private static double _awaitingSince;

        /// <summary>When we gave up on a reply. A late one arriving
        /// against any of these is discarded rather than put in chat.</summary>
        private static readonly List<double> _abandoned = new List<double>();

        /// <summary>Pages currently in the terminal. Empty without Rich HUD.</summary>
        public static int PageCount { get { return _pages.Count; } }

        /// <summary>
        /// Called every tick on every machine. Cheap and silent until Rich
        /// HUD is connected AND the player has the menu open.
        /// </summary>
        public static void Tick(double now)
        {
            if (!GameBridge.RichHudReady) return;

            // The switch is read every tick rather than cached, so turning
            // it off in the config and reloading takes effect without a
            // restart - and turning it off with the menu already built
            // stops the refreshes rather than leaving stale pages that
            // never update again.
            var live = EncounterDirector.Instance != null
                ? EncounterDirector.Instance.Config : null;
            if (live != null && !live.RichHudSupport)
            {
                if (_built) Forget();
                return;
            }

            if (!_built)
            {
                Build();
                return;                      // never build and refresh in one tick
            }

            // A reply that never came must not wedge the page forever.
            if (_awaitingKey != null && now - _awaitingSince > ClaimWindowSeconds)
            {
                GameBridge.RichHudSetPageText(_awaitingKey,
                    "No answer from the server within " + (int)ClaimWindowSeconds +
                    " seconds.\n\nThe command may be admin-only, or the server may be busy.");
                _awaitingKey = null;

                // REMEMBER THAT WE GAVE UP. Clearing the slot used to be
                // the whole of this, and the reply then arrived, found
                // nobody waiting, and went to CHAT - a full command
                // output, every two seconds, on any server slow enough to
                // miss the six second window. See Abandoned.
                _abandoned.Add(now);
            }

            Abandoned.Prune(_abandoned, now, Abandoned.GraceSeconds);

            if (!GameBridge.RichHudMenuOpen) return;
            if (_awaitingKey != null) return;                 // one in flight at a time

            double interval = live != null
                ? live.RichHudRefreshSeconds : HudModel.DefaultRefreshSeconds;
            if (!HudModel.ShouldRefresh(true, now, _lastRefresh, interval))
                return;
            _lastRefresh = now;

            if (_pages.Count == 0) return;

            // Round-robin rather than refreshing every page at once: the
            // open page is the only one anybody is reading, but we cannot
            // ask Rich HUD which that is through the accessors we have, so
            // spreading the cost keeps any single tick cheap.
            _cursor = (_cursor + 1) % _pages.Count;
            Request(_pages[_cursor]);
        }

        private static void Build()
        {
            // On a client the server's config is not in hand, so the page
            // LIST is gated on defaults. A page the server has switched off
            // still appears, and its command then says so - the command
            // output is authoritative, this list is only a menu.
            var cfg = EncounterDirector.Instance != null
                ? EncounterDirector.Instance.Config
                : EncounterConfig.CreateDefault();

            _pages.Clear();
            _pages.AddRange(HudModel.Pages(cfg, GameBridge.IsAdmin(GameBridge.LocalSteamId)));
            if (_pages.Count == 0) return;

            var keys = new List<string>();
            var titles = new List<string>();
            var subs = new List<string>();
            for (int i = 0; i < _pages.Count; i++)
            {
                keys.Add(_pages[i].Key);
                titles.Add(_pages[i].Title);
                subs.Add(_pages[i].Subheader);
            }

            if (GameBridge.RichHudBuildPages(keys, titles, subs) == 0)
            {
                _pages.Clear();
                return;
            }

            for (int i = 0; i < _pages.Count; i++)
                GameBridge.RichHudSetPageText(_pages[i].Key, HudModel.Placeholder(_pages[i]));

            _built = true;
        }

        private static void Request(HudPageSpec page)
        {
            if (page == null) return;

            if (GameBridge.IsServer)
            {
                // We are the server: no wire, no waiting, no ambiguity.
                string text;
                try
                {
                    text = Commands.Execute(GameBridge.LocalSteamId, page.Command);
                }
                catch (Exception e)
                {
                    text = HudModel.Failure(page, e.Message);
                }
                Show(page, text);
                return;
            }

            _awaitingKey = page.Key;
            _awaitingSince = _lastRefresh;
            HopelessEncountersRelay.SubmitCommand(page.Command);
        }

        private static void Show(HudPageSpec page, string text)
        {
            GameBridge.RichHudSetPageText(page.Key,
                HudModel.Render(text ?? "", HudModel.DefaultWidth, HudModel.MaxLines));
        }

        /// <summary>
        /// Offered every server reply before it reaches the chat window.
        /// Returns true when a page claimed it, in which case chat is
        /// skipped - a panel refreshing every couple of seconds must not
        /// also be shouting into chat.
        /// </summary>
        public static bool Offer(string text)
        {
            if (_awaitingKey == null)
            {
                // Nothing is waiting - but did we ASK for this and give
                // up? If so it is ours, it is stale, and it is not chat.
                return Abandoned.ShouldSwallow(
                    _abandoned, GameBridge.ElapsedSeconds,
                    Abandoned.GraceSeconds);
            }

            var page = HudModel.Find(_pages, _awaitingKey);
            _awaitingKey = null;
            if (page == null) return false;

            Show(page, text);
            return true;
        }

        /// <summary>Drop everything. Used when Rich HUD goes away, so a
        /// re-attach rebuilds rather than writing to dead handles.</summary>
        public static void Forget()
        {
            _pages.Clear();
            _built = false;
            _cursor = 0;
            _lastRefresh = 0.0;
            _awaitingKey = null;
            _abandoned.Clear();
        }
    }

    // ==================================================================
    //  Commands
    //
    //  Server-side only. Every handler returns the text to send back.
    //  Authority is checked here, against the transport-supplied SteamID,
    //  never against anything the client claimed.
    // ==================================================================

    public static class Commands
    {
        /// <summary>How many matching prefabs /hope stores will read before it stops.</summary>
        private const int StoreScanCap = 250;

        public delegate string Handler(PlayerInfo caller, string[] args);

        private class Entry
        {
            public Handler Run;
            public bool AdminOnly;
            public string Usage;
            public string Help;
        }

        private static readonly Dictionary<string, Entry> _commands =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        public static void Register(string name, Handler run, bool adminOnly, string usage, string help)
        {
            _commands[name] = new Entry
            {
                Run = run,
                AdminOnly = adminOnly,
                Usage = usage,
                Help = help
            };
        }

        /// <summary>Is this verb a command at all? Asked by anything that
        /// SUBMITS a command line it did not get from a player - a terminal
        /// button, a HUD page - because a submitted line naming a verb that
        /// does not exist fails silently by design: the relay simply does
        /// not recognise it, and whoever pressed the button sees nothing
        /// happen.</summary>
        public static bool IsRegistered(string verb)
        {
            return !string.IsNullOrEmpty(verb) && _commands.ContainsKey(verb);
        }

        /// <summary>Does this verb require admin? For checking that a
        /// button or page which CLAIMS to be admin only actually is, and
        /// that one which claims nothing is not.</summary>
        public static bool IsAdminOnly(string verb)
        {
            Entry e;
            if (string.IsNullOrEmpty(verb) || !_commands.TryGetValue(verb, out e) || e == null)
                return false;
            return e.AdminOnly;
        }

        public static void RegisterBuiltins()
        {
            Register("help", CmdHelp, false, "/hope help", "list commands");
            Register("manual", CmdManual, false, "/hope manual [page]",
                     "the in-game manual, on a screen you can read");
            Register("guide", CmdManual, false, "/hope guide [page]", "as manual");
            Register("version", CmdVersion, false, "/hope version", "mod version and run context");
            Register("selftest", CmdSelfTest, true, "/hope selftest", "probe every game API this mod uses");
            Register("pause", CmdPause, true, "/hope pause",
                     "stop all armed spawns now - trade and traffic keep running");
            Register("resume", CmdResume, true, "/hope resume",
                     "turn armed spawns back on");
            Register("difficulty", CmdDifficulty, true, "/hope difficulty [calm|normal|hopeless]",
                     "show or set the difficulty preset");
            Register("quiet", CmdQuiet, false, "/hope quiet [subject|status|off]",
                     "silence this mod for you, all of it or one subject at a time");
            Register("notices", CmdNotices, true, "/hope notices [off|important|all]",
                     "how much the mod says on screen, for the whole world");
            Register("diag", CmdDiag, false, "/hope diag",
                     "why nothing is spawning - attempts, refusals and reasons");
            Register("find", CmdFind, false, "/hope find <word>",
                     "search every command by name and description");
            Register("status", CmdStatus, true, "/hope status", "scheduler and encounter counts");
            Register("tick", CmdTick, true, "/hope tick", "run a scheduler tick immediately");
            Register("spawn", CmdSpawn, true, "/hope spawn <rule>", "force-spawn a rule, ignoring all gating");
            Register("reload", CmdReload, true, "/hope reload", "reload config from world storage");
            Register("clear", CmdClear, true, "/hope clear", "remove every active encounter");
            Register("kill", CmdKill, true, "/hope kill <rule>", "count a rule's encounters as player-destroyed (testing)");
            Register("groups", CmdGroups, true, "/hope groups [filter]", "list real spawn group names in this world");
            Register("config", CmdConfig, true, "/hope config", "where the config file lives");
            Register("mods", CmdMods, true, "/hope mods", "workshop ids in this world and which rules are gated off");
            Register("prefabs", CmdPrefabs, true, "/hope prefabs [filter]", "list REAL prefab names in this world");
            Register("stores", CmdStores, true, "/hope stores <filter>", "prefabs that actually contain a store block");
            Register("economy", CmdEconomy, true, "/hope economy", "stations on the books, their stock and prices");

            // ---- currency. Everything here is open to any player: it is
            // their money, and a wallet nobody but an admin can see is not
            // a currency.
            Register("hopecoin", CmdHowTo, false, "/hope hopecoin",
                     "how to start earning, step by step");
            Register("howto", CmdHowTo, false, "/hope howto", "as hopecoin");
            Register("start", CmdHowTo, false, "/hope start", "as hopecoin");
            Register("balance", CmdBalance, false, "/hope balance", "what you are holding");
            Register("market", CmdMarket, false, "/hope market", "stations, stock and prices, with ranges");
            Register("buy", CmdBuy, false, "/hope buy <item> <qty>", "buy from the station you are at");
            Register("sell", CmdSell, false, "/hope sell <item> <qty>", "sell to the station you are at");
            Register("send", CmdSend, false, "/hope send <player> <amount>", "pay another player");
            Register("rig", CmdRig, false, "/hope rig", "register the grid you are on as a mining rig");
            Register("unrig", CmdUnrig, false, "/hope unrig", "stop mining with it");
            Register("rigs", CmdRigs, false, "/hope rigs [all]", "your rigs, their power and their share");
            Register("keep", CmdKeep, false, "/hope keep <item> <qty>", "keep a good in stock; 0 stops");
            Register("keeping", CmdKeeping, false, "/hope keeping", "what you keep, and what you are short of");
            Register("restock", CmdRestock, false, "/hope restock", "buy every shortfall this station can fill");
            Register("supply", CmdSupply, false, "/hope supply", "issuance, halving and chain health");
            Register("ledger", CmdLedger, false, "/hope ledger [n]", "the last n transactions, verified");

            // ---- player shops. Your crates, your prices, your wallet.
            Register("shop", CmdShop, false, "/hope shop", "open the grid you are on as a shop");
            Register("closeshop", CmdCloseShop, false, "/hope closeshop", "close it again");
            Register("list", CmdList, false, "/hope list <item> <price>", "sell something from your crates");
            Register("want", CmdWant, false, "/hope want <item> <price> <qty>", "buy something into them");
            Register("unlist", CmdUnlist, false, "/hope unlist <item>", "stop trading it");
            Register("shops", CmdShops, false, "/hope shops", "player shops, what they trade and how far");
            Register("deals", CmdDeals, false, "/hope deals",
                     "where the same goods are worth more, best margin first");
            Register("shopbuy", CmdShopBuy, false, "/hope shopbuy <item> <qty>", "buy from the shop you are at");
            Register("shopsell", CmdShopSell, false, "/hope shopsell <item> <qty>", "sell to the shop you are at");
            Register("stock", CmdStock, true, "/hope stock", "what a station physically holds, and what the conveyor can reach");
            Register("ships", CmdShips, true, "/hope ships <filter>", "prefabs that can be given a cargo-run course");
            Register("factions", CmdFactions, true, "/hope factions", "faction tags in this world, and who is at war");
            Register("planets", CmdPlanets, true, "/hope planets [refresh]",
                     "the planet survey the mod is working from");
            Register("traffic", CmdTraffic, true, "/hope traffic",
                     "what is in the air right now, and how high");
            Register("mes", CmdMes, true, "/hope mes",
                     "content packs imported, and what did not come with them");
            Register("whois", CmdWhois, false, "/hope whois",
                     "what the mod-made grids around you think they are");
            Register("staff", CmdStaff, false, "/hope staff",
                     "who works where, what they are doing, and whether they can walk");
            Register("word", CmdWord, false, "/hope word",
                     "what the people around you are saying");
            Register("audit", CmdAudit, false, "/hope audit",
                     "verify the ledger and print its fingerprint");
            Register("hud", CmdHud, false, "/hope hud [open]",
                     "the Rich HUD terminal, and whether it is connected");
            // ---- the criminal career. Open to every player, for the same
            // reason the wallet is.
            //
            // These nine were admin-only until v0.26.0, which was a plain
            // mistake rather than a policy: it meant that on any server the
            // whole loop this mod is built around - rob something, carry the
            // heat, work it off or pay it off - could only be played by the
            // person who owned the server. Every one of them is scoped to
            // the CALLER and spends the caller's own money and standing, so
            // there was never anything to protect.
            Register("record", CmdRecord, false, "/hope record",
                     "your rap sheet, hot goods and standing");
            // ---- fleet command ---------------------------------------
            Register("fleet", CmdFleet, false, "/hope fleet",
                     "what you command, and what is for hire");
            Register("command", CmdCommandOwned, false, "/hope command",
                     "take command of the grid you are standing on");
            Register("hire", CmdHire, false, "/hope hire <id> [minutes]",
                     "charter an encounter, or hire a listed ship");
            Register("order", CmdOrder, false, "/hope order <id|squad> <order> [waypoint]",
                     "hold, move, escort or patrol");
            Register("stance", CmdStance, false, "/hope stance <id> <stance>",
                     "defensive, aggressive or holdfire");
            Register("release", CmdRelease, false, "/hope release <id>",
                     "give a ship back");
            Register("recall", CmdRecall, false, "/hope recall <id>",
                     "take your ship back off a hirer, refunding the unused time");
            Register("offer", CmdOffer, false, "/hope offer <rate>",
                     "list the grid you are on for hire, per minute");
            Register("unoffer", CmdUnoffer, false, "/hope unoffer <id>",
                     "take a listing off the board");

            Register("bridge", CmdBridge, false, "/hope bridge [off]",
                     "the detached command view, above your fleet");
            Register("squad", CmdSquad, false, "/hope squad <name> [id...]",
                     "name a squadron, or add ships to one");
            Register("disband", CmdDisband, false, "/hope disband <name>",
                     "break a squadron up");

            Register("jobs", CmdJobs, false, "/hope jobs", "honest work on offer");
            Register("take", CmdTakeJob, false, "/hope take <#>", "claim a posted job");
            Register("shelf", CmdShelf, false, "/hope shelf [station] [filter]",
                     "one station's whole board");
            Register("licence", CmdLicence, false, "/hope licence <faction>",
                     "buy standing outright, at a price");
            Register("license", CmdLicence, false, "/hope license <faction>", "as licence");
            Register("franchise", CmdFranchise, false, "/hope franchise <faction>",
                     "put your shop on a faction's network");
            Register("fine", CmdFine, false, "/hope fine <faction> <points>",
                     "pay off standing instead of working it off");
            Register("bribe", CmdBribe, false, "/hope bribe", "call off whoever is chasing you");
            Register("join", CmdJoin, false, "/hope join <faction>", "accept an invitation");
            Register("reach", CmdReach, true, "/hope reach [reset]",
                     "how far the network is spreading, and why");
            Register("flags", CmdFlags, true, "/hope flags", "list world story flags");
            Register("setflag", CmdSetFlag, true, "/hope setflag <name>", "set a flag by hand (testing)");
            Register("clearflag", CmdClearFlag, true, "/hope clearflag <name>", "clear a flag by hand (testing)");
        }

        public static string Execute(ulong senderSteamId, string raw)
        {
            var parts = Tokenize(raw);
            if (parts.Length == 0) return null;

            // parts[0] is the prefix itself
            string verb = parts.Length > 1 ? parts[1] : "help";
            var args = parts.Length > 2 ? Slice(parts, 2) : new string[0];

            Entry entry;
            if (!_commands.TryGetValue(verb, out entry))
                return "Unknown command '" + verb + "'. Try /hope help";

            PlayerInfo caller;
            bool known = GameBridge.TryGetPlayerBySteamId(senderSteamId, out caller);

            if (entry.AdminOnly)
            {
                // Authority comes from IMySession.GetUserPromoteLevel via the
                // bridge, not from the resolved PlayerInfo - a sender who is not
                // in the online player list can still be a legitimate admin.
                if (!GameBridge.IsAdmin(senderSteamId))
                {
                    GameBridge.Log(LogLevel.Warn, string.Format(
                        "Denied '{0}' to steam {1} (known={2})", verb, senderSteamId, known));
                    return "That command requires admin.";
                }
            }

            return entry.Run(caller, args);
        }

        // ---- builtins ------------------------------------------------

        /// <summary>
        /// Command groups, in the order a player meets them.
        ///
        /// This exists because the old /hope help printed fifty-eight command
        /// names in one comma-separated line. Everything was in there and
        /// nothing was findable - and the currency in particular may as well
        /// not have existed, because nothing in the game ever said the word.
        /// A player who never opens the manual is entitled to discover the
        /// mod from inside it.
        /// </summary>
        private static readonly string[][] HelpGroups =
        {
            new[] { "MONEY",     "hopecoin", "balance", "rig", "unrig", "rigs",
                                 "supply", "ledger", "send" },
            new[] { "TRADING",   "market", "buy", "sell", "shop", "closeshop",
                                 "list", "want", "unlist", "shops", "deals", "shopbuy",
                                 "shopsell", "shelf" },
            new[] { "THE LAW",   "record", "jobs", "take", "licence", "franchise",
                                 "fine", "bribe", "join" },
            new[] { "THE WORLD", "whois", "staff", "audit", "hud", "help", "version",
                                 "manual", "guide" }
        };

        /// <summary>Every registered verb, admin or not. For the self test,
        /// which proves the generated page names all of them.</summary>
        public static List<string> AllNames()
        {
            var names = new List<string>(_commands.Keys);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        /// <summary>
        /// Every registered command, with its usage and what it does.
        ///
        /// READ OUT OF THE REGISTRY, not written down. This is the manual's
        /// reference page, and the whole reason it is generated is that a
        /// hand-written command list is a list that is wrong by the third
        /// release - the workshop page this mod was pulled over made exactly
        /// that kind of promise.
        ///
        /// Sorted, because a reference is something you look things up in.
        /// Admin commands are a separate block at the end and are only there
        /// at all for a reader who can actually run them.
        /// </summary>
        public static string CommandListing(bool includeAdmin)
        {
            var open = new List<string>();
            var admin = new List<string>();

            foreach (var kv in _commands)
            {
                if (kv.Value == null) continue;
                (kv.Value.AdminOnly ? admin : open).Add(kv.Key);
            }

            open.Sort(StringComparer.OrdinalIgnoreCase);
            admin.Sort(StringComparer.OrdinalIgnoreCase);

            var sb = new StringBuilder();
            sb.AppendLine("Every command this build registers. " + open.Count +
                          " open to any player" +
                          (includeAdmin ? ", " + admin.Count + " for admins" : "") + ".");
            sb.AppendLine("");
            sb.AppendLine("Type them in chat. Anything in <angle brackets> is");
            sb.AppendLine("something you fill in; anything in [square brackets]");
            sb.AppendLine("is optional.");
            sb.AppendLine("");

            AppendCommandBlock(sb, "OPEN TO EVERYONE", open);

            if (includeAdmin && admin.Count > 0)
            {
                sb.AppendLine("");
                AppendCommandBlock(sb, "ADMIN ONLY", admin);
            }

            return sb.ToString().TrimEnd();
        }

        private static void AppendCommandBlock(StringBuilder sb, string heading, List<string> names)
        {
            sb.AppendLine(heading);
            sb.AppendLine("");

            for (int i = 0; i < names.Count; i++)
            {
                Entry e;
                if (!_commands.TryGetValue(names[i], out e) || e == null) continue;

                // Usage first, because it is the line you copy. The help
                // goes underneath rather than in a second column: the
                // mission screen's font is proportional, so columns do not
                // line up there and pretending otherwise makes a mess.
                sb.AppendLine(string.IsNullOrEmpty(e.Usage)
                              ? HopelessEncountersRelay.Prefix + " " + names[i]
                              : e.Usage);

                if (!string.IsNullOrEmpty(e.Help))
                    sb.AppendLine("    " + e.Help);

                sb.AppendLine("");
            }
        }

        private static string CmdHelp(PlayerInfo caller, string[] args)
        {
            var sb = new StringBuilder();

            // Lead with the thing a new player most needs and is least likely
            // to guess at.
            sb.AppendLine("HOPELESS ENCOUNTERS - /hope <command>");
            sb.AppendLine("");
            // A list of 52 verbs is a reference, not an explanation, and
            // somebody typing /hope help is usually asking the second
            // question rather than the first. Point at the manual before
            // the list, not after it.
            sb.AppendLine("New here? " + Manual.OpenCommand + " explains the whole mod on");
            sb.AppendLine("one screen, in " + Manual.Topics().Count +
                          " short pages. Everything below is in there.");
            sb.AppendLine("");
            sb.AppendLine("This world also runs a mined currency called " +
                          CurrencySettings.DefaultTicker + " - /hope hopecoin");
            sb.AppendLine("walks you through earning your first coins, step by step.");
            sb.AppendLine("");

            var shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int g = 0; g < HelpGroups.Length; g++)
            {
                var group = HelpGroups[g];
                var line = new StringBuilder();

                for (int i = 1; i < group.Length; i++)
                {
                    Entry e;
                    if (!_commands.TryGetValue(group[i], out e)) continue;
                    if (e.AdminOnly && !caller.IsAdmin) continue;

                    if (line.Length > 0) line.Append(", ");
                    line.Append(group[i]);
                    shown.Add(group[i]);
                }

                if (line.Length == 0) continue;
                sb.AppendLine(group[0]);
                sb.AppendLine("  " + line);
            }

            // Whatever the groups did not name, so a new command can never go
            // missing from help just because nobody remembered to list it.
            var rest = new StringBuilder();
            var admin = new StringBuilder();

            foreach (var kv in _commands)
            {
                if (shown.Contains(kv.Key)) continue;
                if (kv.Value.AdminOnly)
                {
                    if (!caller.IsAdmin) continue;
                    if (admin.Length > 0) admin.Append(", ");
                    admin.Append(kv.Key);
                }
                else
                {
                    if (rest.Length > 0) rest.Append(", ");
                    rest.Append(kv.Key);
                }
            }

            if (rest.Length > 0) { sb.AppendLine("MORE"); sb.AppendLine("  " + rest); }
            if (admin.Length > 0) { sb.AppendLine("ADMIN"); sb.AppendLine("  " + admin); }

            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// The manual, as CHAT. This is the fallback, not the main event.
        ///
        /// The main event is the full-screen window, and that is opened
        /// client-side in OnLocalChat before the command ever gets here -
        /// because a screen has to be drawn in the process where the human
        /// is sitting, and this method runs on the server.
        ///
        /// So the only ways to reach this are: a client whose local
        /// intercept did not fire, or something calling Commands.Execute
        /// directly. Both should still get the words rather than an error,
        /// which is why this returns the same text the screen shows.
        /// </summary>
        private static string CmdManual(PlayerInfo caller, string[] args)
        {
            if (args == null || args.Length == 0)
                return "HOPELESS ENCOUNTERS - manual\n" + Manual.Contents();

            string asked = string.Join(" ", args);
            var topic = Manual.Find(asked) ?? Manual.ForCommand(asked);
            if (topic == null) return Manual.NotFound(asked);

            return topic.Title + "\n" + Manual.Page(topic);
        }

        private static string CmdVersion(PlayerInfo caller, string[] args)
        {
            return string.Format("HopelessEncounters v{0} | context={1} | players={2}",
                HopelessEncountersRelay.ModVersion,
                GameBridge.Context,
                GameBridge.GetPlayers(false).Count);
        }

        private static string CmdSelfTest(PlayerInfo caller, string[] args)
        {
            var results = GameBridge.SelfTest();

            int failed = 0;
            var sb = new StringBuilder();
            sb.AppendLine("--- HopelessEncounters self test (" + GameBridge.Context + ") ---");
            foreach (var r in results)
            {
                sb.AppendLine(r.ToString());
                if (!r.Passed) failed++;
            }
            sb.Append(failed == 0
                ? "All probes passed."
                : failed + " probe(s) FAILED - see log for detail.");

            return sb.ToString();
        }

        private static string CmdKill(PlayerInfo caller, string[] args)
        {
            if (args.Length < 1) return "Usage: /hope kill <rule>";
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.ForceDestroy(args[0]);
        }

        private static string CmdPrefabs(PlayerInfo caller, string[] args)
        {
            string filter = args.Length > 0 ? args[0] : null;
            var names = GameBridge.GetPrefabNames(filter);

            if (names.Count == 0)
                return string.IsNullOrEmpty(filter)
                    ? "No prefab definitions loaded."
                    : "No prefab matches '" + filter + "'.";

            var sb = new StringBuilder();
            sb.AppendLine(names.Count + " prefab(s)" +
                          (string.IsNullOrEmpty(filter) ? "" : " matching '" + filter + "'") + ":");

            // Chat has a practical ceiling. Say what was withheld rather than
            // truncating silently - a half list reads as a complete one.
            int shown = names.Count < 60 ? names.Count : 60;
            for (int i = 0; i < shown; i++) sb.AppendLine("  " + names[i]);
            if (shown < names.Count)
                sb.AppendLine("  ... and " + (names.Count - shown) +
                              " more. Narrow it: /hope prefabs <filter>");

            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// Which prefabs can be a shop. Reading a prefab's blocks pulls its
        /// file off disk, so this insists on a filter and stops at a cap
        /// rather than quietly loading every prefab in a ninety-mod world.
        /// </summary>
        private static string CmdStores(PlayerInfo caller, string[] args)
        {
            string filter = args.Length > 0 ? args[0] : null;
            if (string.IsNullOrEmpty(filter))
                return "This one reads prefab files off disk, so it needs a filter.\n" +
                       "  /hope stores Economy_      the vanilla trade stations\n" +
                       "  /hope stores Station       anything with Station in the name";

            int examined, total;
            var names = GameBridge.GetStorePrefabNames(filter, StoreScanCap, out examined, out total);

            var sb = new StringBuilder();
            sb.AppendLine(string.Format("{0} of {1} prefab(s) matching '{2}' contain a store block:",
                                        names.Count, examined, filter));

            int shown = names.Count < 40 ? names.Count : 40;
            for (int i = 0; i < shown; i++) sb.AppendLine("  " + names[i]);
            if (shown < names.Count)
                sb.AppendLine("  ... and " + (names.Count - shown) + " more.");

            if (names.Count == 0)
                sb.AppendLine("  (none - try /hope stores Economy_)");

            if (examined < total)
                sb.AppendLine(string.Format("Stopped after {0} of {1} matches to avoid a hitch. Narrow the filter.",
                                            examined, total));

            sb.AppendLine("Paste one into a station rule's <Prefabs>.");
            return sb.ToString().TrimEnd();
        }

        // ---- currency -------------------------------------------------

        private static string CmdHowTo(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DescribeHowTo(caller);
        }

        private static string CmdBalance(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DescribeWallet(caller);
        }

        private static string CmdMarket(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DescribeMarket(caller);
        }

        private static string CmdBuy(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 1) return "Usage: /hope buy <Type/Subtype> <qty>   e.g. /hope buy Ingot/Iron 500";

            int qty;
            if (args.Length < 2 || !int.TryParse(args[1], out qty)) qty = 1;
            return d.Buy(caller, args[0], qty);
        }

        private static string CmdKeep(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 1)
                return "Usage: /hope keep <Type/Subtype> <qty>   e.g. /hope keep Ingot/Iron 500. " +
                       "Zero stops keeping it.";

            // No quantity means "how many am I keeping of this", not "keep
            // one" - defaulting to 1 here would silently rewrite an order
            // somebody had already set to five hundred.
            if (args.Length < 2) return d.DescribeKeeping(caller);

            int qty;
            if (!int.TryParse(args[1], out qty))
                return "'" + args[1] + "' is not a number.";

            return d.KeepOrder(caller, args[0], qty);
        }

        private static string CmdKeeping(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DescribeKeeping(caller);
        }

        private static string CmdRestock(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.Restock(caller);
        }

        private static string CmdSell(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 1) return "Usage: /hope sell <Type/Subtype> <qty>";

            int qty;
            if (args.Length < 2 || !int.TryParse(args[1], out qty)) qty = 1;
            return d.Sell(caller, args[0], qty);
        }

        private static string CmdSend(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 2) return "Usage: /hope send <player> <amount>";

            double amount;
            if (!double.TryParse(args[1], out amount)) return "'" + args[1] + "' is not an amount.";
            return d.SendCurrency(caller, args[0], amount);
        }

        private static string CmdRig(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.RegisterRig(caller);
        }

        private static string CmdUnrig(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DeregisterRig(caller);
        }

        private static string CmdRigs(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";

            bool all = args.Length > 0 && args[0].Equals("all", StringComparison.OrdinalIgnoreCase);
            return d.DescribeRigs(caller, all);
        }

        private static string CmdSupply(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DescribeSupply();
        }

        private static string CmdLedger(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";

            int n;
            if (args.Length < 1 || !int.TryParse(args[0], out n)) n = 10;
            return d.DescribeLedger(n);
        }

        // ---- player shops ---------------------------------------------

        private static string CmdShop(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.OpenShop(caller);
        }

        private static string CmdCloseShop(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.CloseShop(caller);
        }

        private static string CmdList(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 2) return "Usage: /hope list <Type/Subtype> <price>   e.g. /hope list Ingot/Iron 2.5";

            double price;
            if (!double.TryParse(args[1], out price)) return "'" + args[1] + "' is not a price.";
            return d.ListForSale(caller, args[0], price, true, -1);
        }

        private static string CmdWant(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 2) return "Usage: /hope want <Type/Subtype> <price> [qty]";

            double price;
            if (!double.TryParse(args[1], out price)) return "'" + args[1] + "' is not a price.";

            int qty;
            if (args.Length < 3 || !int.TryParse(args[2], out qty)) qty = 1000;
            return d.ListForSale(caller, args[0], price, false, qty);
        }

        private static string CmdUnlist(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 1) return "Usage: /hope unlist <Type/Subtype>";
            return d.Unlist(caller, args[0]);
        }

        private static string CmdShops(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DescribeShops(caller);
        }

        private static string CmdDeals(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DescribeDeals(caller);
        }

        private static string CmdShopBuy(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 1) return "Usage: /hope shopbuy <Type/Subtype> <qty>";

            int qty;
            if (args.Length < 2 || !int.TryParse(args[1], out qty)) qty = 1;
            return d.ShopBuy(caller, null, args[0], qty);
        }

        private static string CmdShopSell(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 1) return "Usage: /hope shopsell <Type/Subtype> <qty>";

            int qty;
            if (args.Length < 2 || !int.TryParse(args[1], out qty)) qty = 1;
            return d.ShopSell(caller, null, args[0], qty);
        }

        private static string CmdEconomy(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DescribeEconomy();
        }

        /// <summary>
        /// Which prefabs can fly a route. Reads prefab files off disk, so it
        /// insists on a filter, exactly like /hope stores.
        /// </summary>
        private static string CmdShips(PlayerInfo caller, string[] args)
        {
            string filter = args.Length > 0 ? args[0] : null;
            if (string.IsNullOrEmpty(filter))
                return "This one reads prefab files off disk, so it needs a filter.\n" +
                       "  /hope ships C2         the vanilla trade haulers\n" +
                       "  /hope ships Drone      drones, which more often carry a remote control";

            int examined, total;
            var names = GameBridge.GetNavigablePrefabNames(filter, StoreScanCap, out examined, out total);

            var sb = new StringBuilder();
            sb.AppendLine(string.Format("{0} of {1} prefab(s) matching '{2}' can be given a course:",
                                        names.Count, examined, filter));

            int shown = names.Count < 30 ? names.Count : 30;
            for (int i = 0; i < shown; i++) sb.AppendLine("  " + names[i]);
            if (shown < names.Count)
                sb.AppendLine("  ... and " + (names.Count - shown) + " more.");

            if (names.Count == 0)
                sb.AppendLine("  (none - they will still fly, aimed at the destination)");

            if (examined < total)
                sb.AppendLine(string.Format("Stopped after {0} of {1} matches to avoid a hitch. Narrow the filter.",
                                            examined, total));

            sb.AppendLine("A prefab with no remote control is still usable: its velocity is aimed");
            sb.AppendLine("at the station instead, which is how the game flies its own cargo ships.");
            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// Real faction tags in this world. A rule's Faction field takes a
        /// LIST, so this is how you find a mod's tag to prefer.
        /// </summary>
        private static string CmdFactions(PlayerInfo caller, string[] args)
        {
            var npc = GameBridge.GetFactionTags(true);
            var all = GameBridge.GetFactionTags(false);

            var sb = new StringBuilder();
            sb.AppendLine(all.Count + " faction(s) in this world, " + npc.Count + " of them NPC:");

            var line = new StringBuilder();
            for (int i = 0; i < npc.Count; i++)
            {
                if (line.Length > 0) line.Append(", ");
                line.Append(npc[i]);
                if (line.Length > 60) { sb.AppendLine("  " + line); line.Length = 0; }
            }
            if (line.Length > 0) sb.AppendLine("  " + line);

            sb.AppendLine("A rule's <Faction> takes a list - the first tag present wins:");
            sb.AppendLine("  <Faction>FCTR,SPRT</Faction>");

            var d = EncounterDirector.Instance;
            if (d != null) sb.Append(d.DescribeWars());
            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// What the mod believes about this world's planets. Surveyed once
        /// at startup, because planets do not move after generation - so
        /// this is also how you spot a stale survey if somebody added one.
        /// </summary>
        private static string CmdPlanets(PlayerInfo caller, string[] args)
        {
            // A procedural generator can place planets after this mod has
            // already surveyed. The survey re-checks itself for the first
            // ten minutes, but an explicit refresh costs nothing and saves
            // a world reload when somebody has just made one.
            if (args.Length > 0 && string.Equals(args[0], "refresh",
                                                 StringComparison.OrdinalIgnoreCase))
                GameBridge.ForgetPlanets();

            var planets = GameBridge.GetPlanets();
            if (planets.Count == 0)
                return "No planets found. Either this is a space-only world, or the survey ran early.";

            var sb = new StringBuilder();
            sb.AppendLine(planets.Count + " planet(s), surveyed once at startup:");

            for (int i = 0; i < planets.Count; i++)
            {
                var p = planets[i];
                sb.AppendLine(string.Format("  {0,-22} r={1:F0}km  {2}",
                    p.Name, p.AverageRadius / 1000.0, p.HasAtmosphere ? "atmosphere" : "airless"));
            }

            var d = EncounterDirector.Instance;
            if (d != null) sb.Append(d.DescribeSettlement());

            sb.AppendLine("Surveyed at load and re-checked for the first ten minutes, so a");
            sb.AppendLine("generator still placing planets is picked up. /hope planets refresh");
            sb.AppendLine("forces a fresh look.");
            return sb.ToString().TrimEnd();
        }

        private static string CmdMes(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            return d.DescribeMesImport();
        }

        private static string CmdTraffic(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            return d.DescribeTraffic();
        }

        private static string CmdWord(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            return d.DescribeWord(caller);
        }

        private static string CmdWhois(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            return d.DescribeOrders(caller);
        }

        private static string CmdStaff(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            return d.DescribeStaff(caller);
        }

        private static string CmdAudit(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            return d.DescribeAudit();
        }

        /// <summary>
        /// Client-side, and it has to be. Rich HUD runs on the machine with
        /// the screen, so the server has no idea whether YOUR game has it
        /// and asking the server would answer the wrong question.
        /// </summary>
        private static string CmdHud(PlayerInfo caller, string[] args)
        {
            if (args.Length > 0 &&
                string.Equals(args[0], "open", StringComparison.OrdinalIgnoreCase))
            {
                if (!GameBridge.RichHudReady)
                    return "Rich HUD is not connected. " + GameBridge.RichHudStatus + ".";

                // Only meaningful where there is a screen. On a dedicated
                // server this is nobody's menu to open.
                return GameBridge.RichHudToggleMenu()
                    ? "Terminal toggled."
                    : "Could not reach the terminal. " + GameBridge.RichHudStatus + ".";
            }

            var sb = new StringBuilder();
            sb.AppendLine("RICH HUD");
            sb.AppendLine("  " + GameBridge.RichHudStatus);
            sb.AppendLine();

            if (GameBridge.RichHudReady)
            {
                sb.AppendLine("  Connected. " + GameBridge.RichHudPageCount +
                              " page(s) in the terminal under Hopeless Encounters,");
                sb.AppendLine("  showing the same readouts as the chat commands.");
                sb.AppendLine("  Menu is currently " +
                              (GameBridge.RichHudMenuOpen ? "OPEN" : "shut") + ".");
                sb.AppendLine();
                sb.AppendLine("  /hope hud open   toggles the terminal");
                sb.AppendLine();
                sb.AppendLine("  Pages refresh only while the menu is open, one at a time,");
                sb.AppendLine("  every " + HudModel.DefaultRefreshSeconds +
                              "s. Nothing is drawn or sent while it is shut.");
            }
            else
            {
                sb.AppendLine("  Rich HUD Master is optional. Everything in this mod works");
                sb.AppendLine("  without it, and nothing is broken by its absence.");
                sb.AppendLine("  Workshop id 1965654081 if you want it.");
            }
            return sb.ToString();
        }

        private static string CmdShelf(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            return d.DescribeShelfOf(caller,
                args.Length > 0 ? args[0] : null,
                args.Length > 1 ? args[1] : null);
        }

        private static string CmdLicence(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            return d.BuyLicence(caller, args.Length > 0 ? args[0] : null);
        }

        private static string CmdFranchise(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            return d.BuyFranchise(caller, args.Length > 0 ? args[0] : null);
        }

        private static string CmdFine(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 2) return "/hope fine <faction> <points>";

            int points;
            if (!int.TryParse(args[1], out points))
                return "'" + args[1] + "' is not a number of points.";

            return d.PayFine(caller, args[0], points);
        }

        private static string CmdBribe(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.PayBribe(caller);
        }

        private static string CmdJoin(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            return d.JoinFaction(caller, args.Length > 0 ? args[0] : null);
        }

        private static string CmdRecord(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DescribeRecord(caller);
        }

        // ---- fleet command -------------------------------------------

        private static string CmdFleet(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DescribeFleet(caller);
        }

        private static string CmdCommandOwned(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.CommandOwnedGrid(caller);
        }

        private static string CmdHire(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 1) return "Usage: /hope hire <id> [minutes]";

            long id;
            if (!long.TryParse(args[0], out id)) return "'" + args[0] + "' is not an id.";

            int minutes = 15;
            if (args.Length > 1 && !int.TryParse(args[1], out minutes))
                return "'" + args[1] + "' is not a number of minutes.";

            return d.HireShip(caller, id, minutes);
        }

        private static string CmdOrder(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 2) return "Usage: /hope order <id> <hold|move|escort|patrol> [waypoint]";

            // Everything after the order word is the waypoint, joined back
            // up: players name GPS points with spaces in them and should not
            // have to quote anything to say so.
            string waypoint = "";
            if (args.Length > 2)
                waypoint = string.Join(" ", args, 2, args.Length - 2);

            // args[0] is an entity id OR a squadron name; the director sorts
            // out which, so there is one order command rather than two.
            return d.OrderTarget(caller, args[0], args[1], waypoint);
        }

        private static string CmdStance(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 2) return "Usage: /hope stance <id> <defensive|aggressive|holdfire>";

            long id;
            if (!long.TryParse(args[0], out id)) return "'" + args[0] + "' is not an id.";
            return d.StanceShip(caller, id, args[1]);
        }

        private static string CmdRelease(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 1) return "Usage: /hope release <id>";

            long id;
            if (!long.TryParse(args[0], out id)) return "'" + args[0] + "' is not an id.";
            return d.ReleaseShip(caller, id);
        }

        private static string CmdRecall(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 1) return "Usage: /hope recall <id>";

            long id;
            if (!long.TryParse(args[0], out id)) return "'" + args[0] + "' is not an id.";
            return d.RecallShip(caller, id);
        }

        private static string CmdOffer(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 1) return "Usage: /hope offer <rate per minute>";

            long rate;
            if (!long.TryParse(args[0], out rate)) return "'" + args[0] + "' is not a rate.";
            return d.OfferShip(caller, rate);
        }

        private static string CmdUnoffer(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 1) return "Usage: /hope unoffer <id>";

            long id;
            if (!long.TryParse(args[0], out id)) return "'" + args[0] + "' is not an id.";
            return d.WithdrawOffer(caller, id);
        }

        private static string CmdBridge(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            bool off = args.Length > 0 &&
                       args[0].Equals("off", StringComparison.OrdinalIgnoreCase);
            return off ? d.LeaveBridge(caller) : d.EnterBridge(caller);
        }

        private static string CmdSquad(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 1) return "Usage: /hope squad <name> [id...]";

            var ships = new string[Math.Max(0, args.Length - 1)];
            for (int i = 1; i < args.Length; i++) ships[i - 1] = args[i];
            return d.EnlistSquadron(caller, args[0], ships);
        }

        private static string CmdDisband(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length < 1) return "Usage: /hope disband <name>";
            return d.DisbandSquadron(caller, args[0]);
        }

        private static string CmdJobs(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DescribeJobs(caller);
        }

        private static string CmdTakeJob(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length == 0) return "Take which job? /hope jobs lists them.";

            long id;
            if (!long.TryParse(args[0].TrimStart('#'), out id))
                return "'" + args[0] + "' is not a job number.";

            return d.TakeJob(caller, id);
        }

        private static string CmdReach(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";

            if (args.Length > 0 && string.Equals(args[0], "reset",
                                                 StringComparison.OrdinalIgnoreCase))
                return d.ResetReach();

            return d.DescribeReach().TrimEnd();
        }

        private static string CmdStock(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DescribeStock();
        }

        private static string CmdMods(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DescribeContent();
        }

        /// <summary>
        /// Per-player silence.
        ///
        /// Open to everyone and remembered per person, because the
        /// complaint that produced it came from individuals on shared
        /// servers - one player wanting quiet must not silence the rest.
        /// </summary>
        private static string CmdQuiet(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";

            // WHO IS ASKING? This used to go unchecked, and an unresolved
            // caller has IdentityId 0 - so the mute was stored against
            // nobody, and the player was told "Quiet." anyway. A mute
            // command that lies is worse than one that fails, because the
            // person stops looking for the real problem.
            if (caller.IdentityId == 0L)
                return "I cannot tell who you are, so I cannot mute you. " +
                       "Rejoin the world and try again, and tell the mod author if it persists.";

            double now = GameBridge.ElapsedSeconds;

            // ---- the readout ------------------------------------------
            //
            // Exists because "it is still talking to me" is not something
            // anybody can act on. This turns it into a report.
            if (args != null && args.Length > 0 &&
                args[0].Equals("status", StringComparison.OrdinalIgnoreCase))
            {
                var sb = new StringBuilder();
                sb.Append(Talkback.Describe(d.TalkMask(caller.IdentityId),
                                            d.IsMuted(caller.IdentityId)));
                sb.Append(" World volume: ").Append(d.NoticeLevelName()).Append(". ");
                sb.Append("Last: ").Append(
                    NoticeLog.Recent(d.NoticesFor(caller.IdentityId), now, 3));
                return sb.ToString();
            }

            // ---- one subject ------------------------------------------
            Talk subject;
            if (args != null && args.Length > 0 &&
                Talkback.TryParse(args[0], out subject))
            {
                bool subjectOff = true;
                if (args.Length > 1)
                {
                    bool? want = Notices.QuietIntent(new[] { args[1] });
                    if (want == null)
                        return "Usage: /hope quiet " + Talkback.NameOf(subject) + " [on|off].";
                    subjectOff = want.Value;
                }

                d.SetTalk(caller.IdentityId, subject, subjectOff);

                // READ IT BACK. Reporting what we asked for rather than
                // what happened is exactly how the old lie worked.
                bool nowOff = Talkback.IsOff(d.TalkMask(caller.IdentityId), subject);
                if (nowOff != subjectOff)
                    return "That did not stick. Nothing has changed - please report this.";

                return (nowOff
                        ? "Off: " + Talkback.DescriptionOf(subject) + ". "
                        : "Back on: " + Talkback.DescriptionOf(subject) + ". ") +
                       "/hope quiet status shows everything.";
            }

            // ---- everything -------------------------------------------
            //
            // NO ARGUMENT MEANS QUIET. IT USED TO TOGGLE, AND THAT WAS A
            // BUG WITH A SUBSCRIBER'S NAME ON IT. The manual has always
            // said this stops notifications; the code did the opposite of
            // whatever it was doing, so somebody being spammed typed it,
            // was not sure, typed it again, and turned the noise back on.
            //
            // The parse lives in Notices.QuietIntent, on the pure side,
            // where a harness pins it. A function with no access to the
            // current state is a function that cannot toggle.
            bool? intent = Notices.QuietIntent(args);
            if (intent == null)
                return "Usage: /hope quiet [on|off], /hope quiet <subject> [on|off], " +
                       "or /hope quiet status. Subjects: " +
                       string.Join(", ", Talkback.Names()) + ".";

            bool want2 = intent.Value;
            bool already = d.IsMuted(caller.IdentityId);
            d.SetMuted(caller.IdentityId, want2);

            // Again: report what IS, not what was asked for.
            bool stored = d.IsMuted(caller.IdentityId);
            if (stored != want2)
                return "That did not stick. Nothing has changed - please report this.";

            if (want2)
                return already
                    ? "Still quiet. You were already muted, and asking again does not undo it. " +
                      "/hope quiet off is the only thing that brings notifications back."
                    : "Quiet. This mod will not send you notifications again. " +
                      "/hope quiet off brings them back, every command still works, and a " +
                      "screen named " + Panels.NoticeBoardTag + " still shows what it would have said.";

            return "Notifications are back on for you.";
        }

        /// <summary>
        /// The world-wide volume, for a server owner who wants it turned
        /// down for everybody without each player having to ask.
        /// </summary>
        private static string CmdNotices(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null || d.Config == null) return "Director not loaded.";

            if (args == null || args.Length == 0)
                return "Notices: " + d.Config.Notices + ". Set one of: " +
                       string.Join(", ", Notices.Names()) +
                       ". (A single player can use /hope quiet instead.)";

            NoticeLevel level;
            if (!Notices.TryParse(args[0], out level))
                return "Unknown level '" + args[0] + "'. Choose one of: " +
                       string.Join(", ", Notices.Names()) + ".";

            d.Config.Notices = Notices.Name(level);
            d.SaveConfig();
            return "Notices set to " + d.Config.Notices + " for this world.";
        }

        /// <summary>
        /// The panic switch.
        ///
        /// A player reaching for this is not configuring, they are trying
        /// to make something stop, so it takes no arguments and its effect
        /// is immediate. Admin-gated because on a shared server one
        /// person's panic is everybody's quiet evening.
        /// </summary>
        private static string CmdPause(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null || d.Config == null) return "Director not loaded.";
            d.Config.HostilesEnabled = false;
            d.SaveConfig();
            return "Armed encounters are paused. Trade, traffic and stations carry on.\n" +
                   "/hope resume turns them back on. Nothing already spawned is removed - " +
                   "/hope cleanup is a separate decision.";
        }

        private static string CmdResume(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null || d.Config == null) return "Director not loaded.";
            d.Config.HostilesEnabled = true;
            d.SaveConfig();
            return "Armed encounters are on again.";
        }

        /// <summary>
        /// Show or set the difficulty.
        ///
        /// Named presets rather than a wall of multipliers, because the
        /// evidence is that players judge a mod's difficulty from its
        /// description before they ever install it - one rejected a mod
        /// outright because its text read as a death spiral with no way
        /// out. A word they can say out loud is the answer to that.
        /// </summary>
        private static string CmdDifficulty(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null || d.Config == null) return "Director not loaded.";
            var cfg = d.Config;

            if (args == null || args.Length == 0)
            {
                var sb = new StringBuilder();
                sb.Append("Difficulty: ").Append(cfg.Difficulty).Append("\n");
                sb.Append("  grace period   ").Append(cfg.GraceMinutes).Append(" min of play\n");
                sb.Append("  hunters at once ")
                  .Append(cfg.Crime != null ? cfg.Crime.MaxHunters : 0).Append("\n");
                sb.Append("  armed spawns   ").Append(cfg.HostilesEnabled ? "on" : "PAUSED").Append("\n");
                sb.Append("Set one of: ").Append(string.Join(", ", EncounterConfig.DifficultyNames()));
                return sb.ToString();
            }

            if (!EncounterConfig.ApplyDifficulty(cfg, args[0]))
                return "Unknown difficulty '" + args[0] + "'. Choose one of: " +
                       string.Join(", ", EncounterConfig.DifficultyNames()) + ".";

            d.SaveConfig();
            return "Difficulty set to " + cfg.Difficulty + ": grace " + cfg.GraceMinutes +
                   " min, up to " + (cfg.Crime != null ? cfg.Crime.MaxHunters : 0) +
                   " hunters at once.";
        }

        /// <summary>
        /// The command that answers "I installed it and nothing happened".
        ///
        /// Deliberately NOT admin-only. The player who needs it is the one
        /// who is about to unsubscribe, and they are usually not the server
        /// owner. It reads only counters, so there is nothing here worth
        /// gating.
        /// </summary>
        private static string CmdDiag(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null)
                return "The director is not loaded. That is the problem - nothing else " +
                       "in this mod will work until it is. Check the log for [HopelessEnc].";

            var diary = d.Diary;
            double now = GameBridge.ElapsedSeconds;
            var sb = new StringBuilder();

            sb.Append("HOPELESS ENCOUNTERS v").Append(HopelessEncountersRelay.ModVersion)
              .Append(" - diagnosis\n");
            sb.Append(diary.Verdict(now, HopelessEncountersRelay.QuietSeconds)).Append("\n\n");

            sb.Append("attempts   ").Append(diary.Attempts).Append("\n");
            sb.Append("spawned    ").Append(diary.Spawned).Append("\n");
            sb.Append("refused    ").Append(diary.Refused).Append("\n");

            if (diary.LastSpawnAt >= 0.0)
                sb.Append("last spawn ").Append((int)((now - diary.LastSpawnAt) / 60.0))
                  .Append(" min ago\n");

            var reasons = diary.Reasons();
            if (reasons.Count > 0)
            {
                sb.Append("\nWHY THEY WERE REFUSED\n");
                for (int i = 0; i < reasons.Count && i < 8; i++)
                    sb.Append("  ").Append(reasons[i].Value).Append("x  ")
                      .Append(reasons[i].Key).Append("\n");
            }

            // The two world settings that most often produce total silence,
            // and which no amount of mod configuration can overcome. Both
            // were the actual cause in documented week-long support threads.
            sb.Append("\nWORLD SETTINGS THAT CAN SILENCE THIS MOD\n");
            sb.Append("  sync distance   ").Append(GameBridge.SyncDistanceMetres())
              .Append(" m").Append(GameBridge.SyncDistanceMetres() < 10000 ? "  (low)" : "").Append("\n");

            sb.Append("\nNavigation: ").Append(GameBridge.NavLedger.Verdict());
            sb.Append("\nIf this looks wrong, paste it into a bug report - it turns ");
            sb.Append("\"it does not work\" into a fix.");
            return sb.ToString();
        }

        /// <summary>
        /// Search the command table. Seventy-eight commands is an asset
        /// only once they can be found; a player asked for exactly this on
        /// another mod's forum and was handed a wiki link.
        /// </summary>
        private static string CmdFind(PlayerInfo caller, string[] args)
        {
            if (args == null || args.Length == 0)
                return "Usage: /hope find <word>. Searches every command name and description.";

            string needle = args[0];
            var hits = new List<string>();
            foreach (var kv in _commands)
            {
                var e = kv.Value;
                if (e.AdminOnly && !caller.IsAdmin) continue;

                if (kv.Key.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (e.Help != null && e.Help.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (e.Usage != null && e.Usage.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0))
                    hits.Add("  " + e.Usage + "  -  " + e.Help);
            }
            hits.Sort(StringComparer.OrdinalIgnoreCase);

            if (hits.Count == 0)
                return "Nothing matches '" + args[0] + "'. /hope help lists everything.";

            var sb = new StringBuilder();
            sb.Append(hits.Count).Append(" command").Append(hits.Count == 1 ? "" : "s")
              .Append(" matching '").Append(args[0]).Append("':\n");
            for (int i = 0; i < hits.Count; i++) sb.Append(hits[i]).Append("\n");
            return sb.ToString();
        }

        private static string CmdStatus(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DescribeStatus();
        }

        private static string CmdTick(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.ForceTick();
        }

        private static string CmdSpawn(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length == 0) return "Usage: /hope spawn <rule>";
            return d.ForceSpawn(args[0], caller);
        }

        private static string CmdReload(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.ReloadConfig();
        }

        /// <summary>
        /// Lists the spawn groups actually loaded in this world, with prefab
        /// counts. Rules must reference these exact names - guessing at them
        /// is how you get "group has no prefabs".
        /// </summary>
        private static string CmdGroups(PlayerInfo caller, string[] args)
        {
            var names = GameBridge.GetSpawnGroupNames();
            if (names.Count == 0) return "No spawn groups loaded in this world.";

            string filter = args.Length > 0 ? args[0] : null;

            var sb = new StringBuilder();
            int shown = 0;
            for (int i = 0; i < names.Count; i++)
            {
                if (filter != null &&
                    names[i].IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;

                int prefabs = GameBridge.GetPrefabsInGroup(names[i]).Count;
                sb.AppendLine("  " + names[i] + "  (" + prefabs + " prefab" + (prefabs == 1 ? ")" : "s)"));
                shown++;

                // Chat has limits and some worlds carry hundreds of groups.
                if (shown >= 40)
                {
                    sb.AppendLine("  ... truncated. Narrow it with /hope groups <filter>");
                    break;
                }
            }

            if (shown == 0) return "No spawn group matches '" + filter + "' (" + names.Count + " total).";

            return "Spawn groups (" + shown + " of " + names.Count + "):\n" + sb.ToString().TrimEnd();
        }

        private static string CmdFlags(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DescribeFlags();
        }

        private static string CmdSetFlag(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length == 0) return "Usage: /hope setflag <name>";
            return d.SetFlagManual(args[0]);
        }

        private static string CmdClearFlag(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            if (d == null) return "Director not loaded.";
            if (args.Length == 0) return "Usage: /hope clearflag <name>";
            return d.ClearFlagManual(args[0]);
        }

        private static string CmdConfig(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.DescribeConfigLocation();
        }

        private static string CmdClear(PlayerInfo caller, string[] args)
        {
            var d = EncounterDirector.Instance;
            return d == null ? "Director not loaded." : d.ClearAll();
        }

        // ---- helpers -------------------------------------------------

        private static string[] Tokenize(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return new string[0];
            return raw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static string[] Slice(string[] src, int from)
        {
            var outp = new string[src.Length - from];
            Array.Copy(src, from, outp, 0, outp.Length);
            return outp;
        }
    }
}
