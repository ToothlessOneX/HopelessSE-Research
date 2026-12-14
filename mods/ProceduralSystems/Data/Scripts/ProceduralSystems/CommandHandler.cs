using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// Chat command handler for /procsys commands.
    ///
    /// All commands are server-side -- the issuing client's message arrives,
    /// the server executes it, and the result is sent back as a chat reply
    /// to that player only. No state is ever changed on a client.
    ///
    /// Commands:
    ///   /procsys status
    ///   /procsys reseed [seed]
    ///   /procsys reseed confirm
    ///   /procsys goto <name>
    ///   /procsys gps
    ///
    /// Lifecycle: Register() in LoadData, Unregister() in UnloadData (both
    /// guarded against throw, as per the pattern in the rest of this mod).
    /// </summary>
    public class CommandHandler
    {
        private const string Prefix = "/procsys";

        /// <summary>
        /// Pending reseed seed, per-player. Cleared after confirm or after
        /// the player disconnects. Stored on the server only.
        /// </summary>
        private readonly Dictionary<ulong, int> _pendingReseed = new Dictionary<ulong, int>();

        private readonly Func<SystemLayout> _getLayout;
        private readonly Action<int> _doReseed;
        private readonly Action<SystemLayout> _forceGpsResync;
        private readonly GpsManager _gps;
        private readonly Func<ValidatedConfig> _getConfig;
        private readonly Action<long, GpsTheme, VRageMath.Color> _setTheme;
        private readonly Action<int> _storeSeed;
        private readonly Func<StarIntegration> _getStars;
        private readonly Func<WaterApi> _getWater;
        private readonly Func<LavaHeat> _getLava;
        private readonly Func<RealSolarSystemsApi> _getRss;

        /// <summary>
        /// Players who have been warned that their goto target is a black hole
        /// and have not yet confirmed. Same shape as _pendingReseed, and for
        /// the same reason: the destructive thing gets asked about twice.
        /// </summary>
        private readonly HashSet<ulong> _pendingHazardGoto = new HashSet<ulong>();

        /// <summary>
        /// /procsys cave. Lives in its own file because it is a measuring
        /// instrument with its own lifecycle (it remembers the last tunnel to
        /// revert it), and because it carves terrain, which nothing else in
        /// this class does. It replies through Reply like everything else.
        /// </summary>
        private readonly CaveProbe _cave;

        private bool _registered;
        private bool _disposed;

        public CommandHandler(
            Func<SystemLayout> getLayout,
            Action<int> doReseed,
            Action<SystemLayout> forceGpsResync,
            GpsManager gps,
            Func<ValidatedConfig> getConfig,
            Action<long, GpsTheme, VRageMath.Color> setTheme,
            Action<int> storeSeed,
            Func<StarIntegration> getStars,
            Func<RealSolarSystemsApi> getRealSolarSystems,
            Func<WaterApi> getWater,
            Func<LavaHeat> getLava)
        {
            _getLayout      = getLayout;
            _doReseed       = doReseed;
            _forceGpsResync = forceGpsResync;
            _gps            = gps;
            _getConfig      = getConfig;
            _setTheme       = setTheme;
            _storeSeed      = storeSeed;
            _getStars       = getStars;
            _getRss         = getRealSolarSystems;
            _getWater       = getWater;
            _getLava        = getLava;
            _cave           = new CaveProbe(getLayout, Reply);
        }

        public void Register()
        {
            if (_registered) return;
            try
            {
                MyAPIGateway.Utilities.MessageEnteredSender += OnMessageEntered;
                _registered = true;
                Log.Debug("CommandHandler registered");
            }
            catch (Exception ex) { Log.Error("CommandHandler.Register failed", ex); }
        }

        public void Unregister()
        {
            _disposed = true;
            if (!_registered) return;
            try
            {
                MyAPIGateway.Utilities.MessageEnteredSender -= OnMessageEntered;
                Log.Debug("CommandHandler unregistered");
            }
            catch (Exception ex) { Log.Error("CommandHandler.Unregister failed", ex); }
            finally
            {
                _registered = false;
                _pendingReseed.Clear();
                if (_cave != null) _cave.Clear();
                _pendingHazardGoto.Clear();
            }
        }

        // ===================================================================
        //  Admin gate
        // ===================================================================

        private bool IsAdmin(ulong steamId)
        {
            try
            {
                return MyAPIGateway.Session.IsUserAdmin(steamId);
            }
            catch (Exception ex)
            {
                Log.Error("IsAdmin check failed for " + steamId, ex);
                return false; // fail closed
            }
        }

        private bool RequiresAdmin(string command)
        {
            var cfg = _getConfig != null ? _getConfig() : null;
            if (cfg == null || cfg.AdminOnlyCommands == null) return false;
            return cfg.AdminOnlyCommands.Contains(command);
        }

        private bool CheckAdmin(string command, ulong sender)
        {
            if (!RequiresAdmin(command)) return true;
            if (IsAdmin(sender)) return true;
            Reply(sender, "'" + command + "' requires admin privileges.");
            return false;
        }

        // ===================================================================
        //  Entry point
        // ===================================================================

        /// <summary>
        /// Fires on EVERY player's client that typed a message. On a
        /// dedicated server this fires only for the server player (rare),
        /// so we also handle commands arriving over the net handler.
        ///
        /// For client->server flow: the client's Net.cs forwards the raw
        /// message text; the server parses and replies via chat.
        /// </summary>
        public void HandleRaw(string raw, ulong senderSteamId, bool sendFeedback)
        {
            if (_disposed) return;
            raw = (raw ?? "").Trim();
            if (!raw.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return;

            string args = raw.Length > Prefix.Length
                ? raw.Substring(Prefix.Length).Trim()
                : string.Empty;

            string[] parts = args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string sub = parts.Length > 0 ? parts[0].ToLowerInvariant() : string.Empty;

            // Every command is logged, including the read-only ones. Replies go
            // to chat and leave no trace in SpaceEngineers.log, so without this
            // a bug report saying "the command did nothing" has no evidence
            // attached: no way to tell whether it ran, what it was given, or
            // whether it even reached the handler.
            Log.Info("Command from " + senderSteamId + ": /procsys " + args);

            try
            {
                switch (sub)
                {
                    case "status":
                        if (CheckAdmin("status", senderSteamId)) CmdStatus(senderSteamId);
                        break;
                    case "reseed":
                        if (CheckAdmin("reseed", senderSteamId)) CmdReseed(senderSteamId, parts);
                        break;
                    case "goto":
                        if (CheckAdmin("goto", senderSteamId)) CmdGoto(senderSteamId, parts);
                        break;
                    case "gps":
                        if (CheckAdmin("gps", senderSteamId)) CmdGps(senderSteamId, parts);
                        break;
                    case "theme":
                        if (CheckAdmin("theme", senderSteamId)) CmdTheme(senderSteamId, parts);
                        break;
                    case "nearest":
                        if (CheckAdmin("nearest", senderSteamId)) CmdNearest(senderSteamId);
                        break;
                    case "info":
                        if (CheckAdmin("info", senderSteamId)) CmdInfo(senderSteamId, parts);
                        break;
                    case "seed":
                        if (CheckAdmin("seed", senderSteamId)) CmdSeed(senderSteamId, parts);
                        break;
                    // map, ores, find, travel, star and config went through
                    // here UNGATED while the config documented AdminOnlyCommands
                    // as accepting any command name. An operator locking down a
                    // public server would have listed them, seen no error, and
                    // believed they had. Nine of seventeen commands honoured the
                    // list; the rest quietly did not.
                    case "map":
                        if (CheckAdmin("map", senderSteamId)) CmdMap(senderSteamId);
                        break;
                    case "ores":
                        if (CheckAdmin("ores", senderSteamId)) CmdOres(senderSteamId, parts);
                        break;
                    case "survey":
                        if (CheckAdmin("survey", senderSteamId)) CmdSurvey(senderSteamId, parts);
                        break;
                    case "find":
                        if (CheckAdmin("find", senderSteamId)) CmdFind(senderSteamId, parts);
                        break;
                    case "travel":
                        if (CheckAdmin("travel", senderSteamId)) CmdTravel(senderSteamId, parts);
                        break;
                    case "water":
                        if (CheckAdmin("water", senderSteamId)) CmdWater(senderSteamId, parts);
                        break;
                    case "star":
                        if (CheckAdmin("star", senderSteamId)) CmdStar(senderSteamId, parts);
                        break;
                    // NOT admin-gated, unlike its neighbours. Every other command here
                    // changes the world for everyone; this one draws billboards on one
                    // player's own screen, saves nothing and sends nothing. Gating a
                    // personal view behind admin would be gating the wrong thing.
                    case "holo":
                        CmdHolo(senderSteamId, parts);
                        break;
                    case "config":
                        if (CheckAdmin("config", senderSteamId)) CmdConfig(senderSteamId);
                        break;
                    case "doctor":
                    case "diag":
                        if (CheckAdmin("doctor", senderSteamId)) CmdDoctor(senderSteamId);
                        break;
                    case "cave":
                        // No CheckAdmin: the gate is inside and cannot be
                        // opened by config. See CaveProbe.
                        _cave.Run(senderSteamId, parts);
                        break;
                    case "start":
                        if (CheckAdmin("start", senderSteamId)) CmdStart(senderSteamId, parts);
                        break;
                    case "manual":
                        // Only reachable when an older client forwarded it.
                        // Opening a window here would open it on the SERVER.
                        Reply(senderSteamId, "The manual opens on your own screen. If " +
                              "nothing appeared, your copy of the mod is older than the " +
                              "server's -- resubscribe, or use /procsys help.");
                        break;
                    case "help":
                    case "?":
                        CmdHelp(senderSteamId, parts);
                        break;
                    default:
                        CmdHelp(senderSteamId, parts);
                        break;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Command '" + raw + "' threw", ex);
                Reply(senderSteamId, "Internal error -- check SpaceEngineers.log for [ProcSys] ERROR");
            }
        }

        private void OnMessageEntered(ulong sender, string messageText, ref bool sendToOthers)
        {
            if (!messageText.TrimStart().StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                return;

            sendToOthers = false; // don't broadcast /procsys commands to chat

            // THE MANUAL NEVER LEAVES THIS MACHINE.
            //
            // Every other command is answered by the server and replied to over
            // chat. The manual is a GUI screen, and a GUI screen can only be
            // opened where somebody is looking at it: forwarded to the server it
            // would either do nothing or, on a listen server, open the manual on
            // the host's screen because a different player asked for it.
            //
            // So it is handled here, before the forward, for host and client
            // alike. HandleRaw still carries a case for it in case an older
            // client forwards one; that case replies rather than opening
            // anything.
            if (TryHandleManual(messageText)) return;

            if (!MyAPIGateway.Multiplayer.IsServer)
            {
                // Client: forward to server via Net channel. The server will
                // handle it and reply. We don't have the layout here anyway.
                Net.SendCommand(messageText, sender);
                return;
            }

            HandleRaw(messageText, sender, true);
        }

        /// <summary>
        /// "/procsys manual [page|word|on|off]", answered locally.
        ///
        /// Returns true when the message was ours, whether or not a window
        /// could be opened: a dedicated server has no GUI, and swallowing the
        /// command there is still the right answer -- the alternative is
        /// forwarding it to be answered by a screen nobody is in front of.
        /// </summary>
        private bool TryHandleManual(string raw)
        {
            try
            {
                string text = (raw ?? "").Trim();
                if (!text.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return false;

                string args = text.Length > Prefix.Length
                    ? text.Substring(Prefix.Length).Trim()
                    : string.Empty;

                string[] parts = args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) return false;
                if (!string.Equals(parts[0], "manual", StringComparison.OrdinalIgnoreCase))
                    return false;

                Log.Info("Command from local player: /procsys " + args);

                if (!ManualHook.Available)
                {
                    // No screen on this machine. Say so rather than failing
                    // silently, which reads as the command not existing.
                    Log.Info("The manual was asked for, but there is no GUI on this " +
                             "machine to open it on.");
                    return true;
                }

                ManualHook.Open(parts.Length > 1 ? parts[1] : string.Empty);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Opening the manual threw", ex);
                return true;
            }
        }

        // ===================================================================
        //  /procsys status
        // ===================================================================

        private void CmdStatus(ulong sender)
        {
            SystemLayout layout = _getLayout != null ? _getLayout() : null;
            if (layout == null)
            {
                Reply(sender, "No system loaded yet.");
                return;
            }

            int total = layout.Planets.Count;
            int spawned = 0, moons = 0, moonSpawned = 0, exotic = 0, exoticSpawned = 0;
            foreach (var p in layout.Planets)
            {
                if (p == null) continue;
                if (p.IsExotic) { exotic++; if (p.Spawned) exoticSpawned++; }
                else if (p.IsMoon) { moons++; if (p.Spawned) moonSpawned++; }
                else if (p.Spawned) spawned++;
            }
            int primaries = total - moons - exotic;

            var sb = new StringBuilder();
            sb.AppendLine("=== ProceduralSystems ===");
            sb.AppendLine("Seed    : " + layout.Seed);
            sb.AppendLine("Format  : v" + layout.FormatVersion);
            sb.AppendLine("Bodies  : " + total + " (" + primaries + " planets, " + moons + " moons" +
                          (exotic > 0 ? ", " + exotic + " exotic" : "") + ")");

            // WHAT THE WORLD HAS, AGAINST WHAT THE FILE ASKS FOR.
            //
            // Generation settings apply when a system is GENERATED. The layout
            // is then persisted and read back on every later load, so raising
            // SystemCount in an existing world changes nothing until a reseed
            // -- which is correct, and was completely invisible. A server
            // operator set it to 3, reloaded repeatedly, got one system every
            // time, and had nothing anywhere to tell him why.
            //
            // So the two numbers are printed side by side, and when they
            // disagree the line says what to do about it.
            {
                ValidatedConfig sc = SystemMapData.Config;
                int have = layout.SystemCount;
                int want = sc != null ? sc.SystemCount : have;

                if (want > have)
                    sb.AppendLine("Systems : " + have + " in this world, but the config asks for " +
                                  want + ". Generation settings apply when a system is made, and " +
                                  "this one was made before the change. /procsys reseed builds a " +
                                  "new one with all " + want + ".");
                else if (have > 1)
                    sb.AppendLine("Systems : " + have + ", at least " +
                                  (sc != null ? (sc.SystemSpacing / 1000.0).ToString("0,0") : "?") +
                                  "km apart. /procsys map shows them all.");
            }
            sb.AppendLine("Spawned : " + (spawned + moonSpawned + exoticSpawned) + " / " + total);
            if (layout.Star != null)
                sb.AppendLine("Star    : class " + (layout.Star.SpectralClass ?? "?") + ", " +
                              (layout.Star.Spawned ? "spawned" : "not spawned -- /procsys star"));
            sb.AppendLine();

            foreach (var p in layout.Planets)
            {
                if (p == null) continue;
                string kind  = p.IsExotic ? "EXOTIC" : p.IsMoon ? "moon  " : "planet";
                string state = p.Spawned ? "OK  " : "MISSING";
                double dist  = layout.DistanceFromCentre(p.GetCenter());
                sb.AppendLine(string.Format("  {0} {1}  {2}  {3,6:0}km  {4,8:0,0}km out",
                    state, kind, PadRight(p.Name, 14),
                    p.Size / 1000f, dist / 1000.0));
            }

            Reply(sender, sb.ToString());
        }

        // ===================================================================
        //  /procsys reseed [seed] | confirm
        // ===================================================================

        private void CmdReseed(ulong sender, string[] parts)
        {
            if (!MyAPIGateway.Multiplayer.IsServer)
            {
                Reply(sender, "Reseed must be run from the server console or by an admin on the server.");
                return;
            }

            // /procsys reseed confirm
            if (parts.Length >= 2 &&
                string.Equals(parts[1], "confirm", StringComparison.OrdinalIgnoreCase))
            {
                int pending;
                if (!_pendingReseed.TryGetValue(sender, out pending))
                {
                    Reply(sender, "No pending reseed. Run: /procsys reseed <seed>");
                    return;
                }

                _pendingReseed.Remove(sender);
                Reply(sender, "Reseeding to " + pending + " -- deleting existing planets...");

                try
                {
                    _doReseed(pending);
                    // DO NOT TELL THEM TO RELOAD.
                    //
                    // Reseed writes through world storage, so reloading WITHOUT
                    // SAVING reverts the entire thing: old planets back, old
                    // layout back. The previous wording said "Reload the world
                    // to finish spawning", which is an instruction to undo the
                    // command they just ran -- and is the most likely single
                    // explanation for "reseed seems broken".
                    Reply(sender, "Reseed complete. Bodies are spawning now -- watch the " +
                                  "notifications, or run /procsys status.");
                    Reply(sender, "SAVE THE WORLD before you reload. Reseed is written to " +
                                  "world storage, so reloading without saving brings the old " +
                                  "system back.");
                }
                catch (Exception ex)
                {
                    Log.Error("Reseed failed", ex);
                    Reply(sender, "Reseed failed -- see [ProcSys] ERROR in log.");
                }
                return;
            }

            // /procsys reseed [seed]
            int newSeed;
            if (parts.Length >= 2 && int.TryParse(parts[1], out newSeed))
            {
                // explicit seed
            }
            else
            {
                // random seed from the PCG so it's logged and reproducible
                newSeed = (int)(new DeterministicRandom(
                    (int)MyAPIGateway.Session.ElapsedPlayTime.TotalSeconds, 99).NextUInt() >> 1);
            }

            _pendingReseed[sender] = newSeed;
            Reply(sender,
                "WARNING: This will DELETE all " + (_getLayout() != null ? _getLayout().Planets.Count : 0) +
                " planet entities and spawn a new system from seed " + newSeed + ".\n" +
                "Any grids or characters on planets will be stranded in space.\n" +
                RssReseedWarning() +
                "To confirm: /procsys reseed confirm\n" +
                "To cancel: do nothing (or log out).");
        }

        /// <summary>
        /// The extra paragraph a reseed needs when Real Solar Systems has
        /// adopted our worlds. Empty when it has not.
        ///
        /// WHY THIS IS HERE AND NOT A FIX.
        ///
        /// /addstrayplanets makes RSS take ownership of every planet it does
        /// not already have: it builds a CelestialBody around each one, holds
        /// the MyPlanet reference, and saves the lot into its own config, so
        /// adoption survives a reload. That is exactly what we tell people to
        /// do, and it is what makes the two mods work together.
        ///
        /// A reseed then closes those planets. RSS is not told, has no way to
        /// find out, and keeps the references. Its system editor draws each
        /// body's gravity range with
        ///
        ///     if (body?.bodyConfig?.planet != null)
        ///         ... planet.Components.Get&lt;MyGravityProviderComponent&gt;().GravityLimit
        ///
        /// and a CLOSED planet is not null -- it is a live object whose
        /// components are gone -- so Get returns null and the next line throws.
        /// It throws in UpdateBeforeSimulation, which means every frame, which
        /// means the game is gone. A subscriber sent the crash: a
        /// NullReferenceException in RealSolarSystems.SolarSystemEditor
        /// .DrawBodyGravRealRange, minutes after a reseed.
        ///
        /// We cannot fix it from here. RSS publishes twenty-two endpoints and
        /// every one is a query -- there is no "forget this body", and its own
        /// /deleteall is not a way out either: CelestialBody.Close() calls
        /// planet.Close(), so telling RSS to drop its bodies DELETES THE
        /// PLANETS, which after adoption is the whole system.
        ///
        /// What is left is to say so before the irreversible thing happens,
        /// with the one recovery that works: reload the world before opening
        /// RSS's editor. A reload rebuilds its bodies from its config, finds no
        /// planet behind the dead entries, and the null check that failed on a
        /// closed planet succeeds on a missing one.
        /// </summary>
        private string RssReseedWarning()
        {
            try
            {
                if (!ModCompat.HasWorkshopMod(ModCompat.RealSolarSystemsWorkshopId)) return "";

                RealSolarSystemsApi rss = _getRss != null ? _getRss() : null;
                SystemLayout layout = _getLayout != null ? _getLayout() : null;
                if (rss == null || !rss.IsReady || layout == null) return "";

                int adopted, total;
                rss.CountAdopted(layout, out adopted, out total);
                if (adopted <= 0) return "";

                return "\nREAL SOLAR SYSTEMS has adopted " + adopted + " of these worlds.\n" +
                       "Deleting them leaves it holding bodies that no longer exist, and its\n" +
                       "system editor CRASHES THE GAME on the next frame it draws one.\n" +
                       "After the reseed: SAVE AND RELOAD before opening the RSS editor,\n" +
                       "then run /addstrayplanets again to adopt the new worlds.\n" +
                       "Do NOT use RSS's /deleteall to clear the old entries -- it closes the\n" +
                       "planets with them, which after adoption is every planet you have.\n";
            }
            catch (Exception ex)
            {
                Log.Error("Could not check Real Solar Systems before a reseed", ex);
                return "";
            }
        }

        // ===================================================================
        //  /procsys goto <name>
        // ===================================================================

        private void CmdGoto(ulong sender, string[] parts)
        {
            if (parts.Length < 2)
            {
                Reply(sender, "Usage: /procsys goto <name>\nExample: /procsys goto Pyreis");
                return;
            }

            SystemLayout layout = _getLayout != null ? _getLayout() : null;
            if (layout == null) { Reply(sender, "No system loaded."); return; }

            // Substring matching used to pick an arbitrary body when several
            // names shared a prefix, which is precisely when you most need it
            // to be right. ResolveBody reports the ambiguity instead.
            string query = JoinFrom(parts, 1);
            List<string> gcands;
            PlanetSpec best = ResolveBody(layout, query, out gcands);
            if (best != null && !best.Spawned) best = null;

            if (best == null)
            {
                Reply(sender, "No spawned body matches '" + query + "'.\n" +
                              "Use /procsys status to list available bodies.");
                return;
            }

            // Two kilometres above a black hole is not a viewing platform, it
            // is inside a six-figure gravity well. The command still does it --
            // an admin asking to be put next to the thing usually means it --
            // but not on the first press.
            if (best.IsExotic && !_pendingHazardGoto.Contains(sender))
            {
                _pendingHazardGoto.Add(sender);
                Reply(sender, "WARNING: " + best.Name + " is a singularity. Arriving 2km " +
                              "above it means arriving inside its gravity well, and nothing " +
                              "you are flying will climb back out.\n" +
                              "Repeat the command to go anyway.");
                return;
            }
            _pendingHazardGoto.Remove(sender);

            // Teleport to 2 km above the planet centre. SpawnPlanet places
            // the planet so that its centre is at the supplied coordinates,
            // so arriving at centre + (size/2 + 2km) puts you just outside
            // the surface.
            Vector3D centre = best.GetCenter();
            Vector3D up     = Vector3D.Normalize(centre == Vector3D.Zero
                ? Vector3D.Up : centre);
            double   offset = best.Size * 0.5 + 2000.0;
            Vector3D dest   = centre + up * offset;

            // Find the player entity
            var players = new List<IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(players, p => p.SteamUserId == sender);
            if (players.Count == 0)
            {
                Reply(sender, "Could not find your player entity.");
                return;
            }

            IMyPlayer player = players[0];
            var character = player.Character;
            if (character == null)
            {
                Reply(sender, "You must be in a character to teleport.");
                return;
            }

            // If the player is in a cockpit, move the whole grid.
            var controlled = player.Controller != null
                ? player.Controller.ControlledEntity : null;
            var cubeGrid = controlled != null
                ? (controlled.Entity is IMyCubeGrid ? (IMyCubeGrid)controlled.Entity
                   : controlled.Entity?.Parent as IMyCubeGrid)
                : null;

            if (cubeGrid != null)
            {
                // Offset from grid centre to avoid clipping into terrain.
                Vector3D gridOffset = dest - cubeGrid.GetPosition();
                var matrix = cubeGrid.WorldMatrix;
                matrix.Translation += gridOffset;
                cubeGrid.SetWorldMatrix(matrix);
                Reply(sender, "Teleported ship to " + best.Name +
                              " (" + (best.Size / 1000f).ToString("0") + " km, " +
                              BodyNoun(best) + ")");
            }
            else
            {
                character.SetPosition(dest);
                Reply(sender, "Teleported to " + best.Name +
                              " (" + (best.Size / 1000f).ToString("0") + " km, " +
                              BodyNoun(best) + ")");
            }
        }

        // ===================================================================
        //  /procsys theme [name] [#RRGGBB]
        // ===================================================================

        private void CmdTheme(ulong sender, string[] parts)
        {
            if (parts.Length < 2)
            {
                Reply(sender, "Usage: /procsys theme <name> [#RRGGBB for mono]\nThemes: " + string.Join(", ", GpsThemeEngine.ThemeNames()) + "\nExample: /procsys theme biome\nExample: /procsys theme mono #FF8040");
                return;
            }

            GpsTheme theme;
            if (!GpsThemeEngine.TryParse(parts[1], out theme))
            {
                Reply(sender, "Unknown theme '" + parts[1] + "'. Valid: " +
                              string.Join(", ", GpsThemeEngine.ThemeNames()));
                return;
            }

            VRageMath.Color monoColor = GpsThemeEngine.DefaultMonochromeColor;
            if (theme == GpsTheme.Monochrome && parts.Length >= 3)
            {
                VRageMath.Color parsed;
                if (!TryParseHexColor(parts[2], out parsed))
                {
                    Reply(sender, "Invalid color '" + parts[2] + "'. Use hex format: #RRGGBB");
                    return;
                }
                monoColor = parsed;
            }

            long identityId = GetIdentityId(sender);
            if (identityId == 0) { Reply(sender, "Could not resolve your identity."); return; }

            if (_setTheme != null) _setTheme(identityId, theme, monoColor);
            Reply(sender, "GPS theme set to " + theme +
                          (theme == GpsTheme.Monochrome ? " (" + ColorToHex(monoColor) + ")" : "") +
                          ". Markers will update within a few seconds.");
        }

        // ===================================================================
        //  /procsys nearest
        // ===================================================================

        /// <summary>
        /// Text map of the whole system, sorted outward from the star.
        ///
        /// Space Engineers has no system map at all, so without this the only
        /// way to understand the layout is to read the GPS list and guess at
        /// the ordering.
        /// </summary>
        private void CmdMap(ulong sender)
        {
            SystemLayout layout = _getLayout != null ? _getLayout() : null;
            if (layout == null) { Reply(sender, "No system loaded."); return; }

            Vector3D myPos = GetPlayerPosition(sender);
            bool havePos = myPos != Vector3D.MaxValue;

            var rows = new List<KeyValuePair<double, string>>();

            foreach (var p in layout.Planets)
            {
                if (p == null || p.IsMoon) continue;
                double orbit = layout.DistanceFromCentre(p.GetCenter());
                int moons = 0;
                int index = layout.Planets.IndexOf(p);
                foreach (var m in layout.Planets)
                    if (m != null && m.IsMoon && m.ParentIndex == index) moons++;

                string line = "  " + (orbit / 1000.0).ToString("00000") + "km  " +
                              p.Name + " (" + ShortType(p.Generator) + ", " +
                              (p.Size / 1000f).ToString("0") + "km)";
                if (p.IsExotic) line += "  <<< SINGULARITY";
                if (moons > 0) line += ", " + moons + (moons == 1 ? " moon" : " moons");
                if (havePos)
                    line += "  [" + (Vector3D.Distance(myPos, p.GetCenter()) / 1000.0)
                            .ToString("0") + "km away]";
                rows.Add(new KeyValuePair<double, string>(orbit, line));
            }

            // The star sits in the same outward ordering as everything else.
            // In an ordinary system that puts it first at 0km; in a Singularity
            // system it lands between the black hole and the innermost world,
            // which is exactly where it is.
            if (layout.Star != null && layout.Star.Spawned)
            {
                Vector3D sp = layout.Star.GetCenter();
                double sOrbit = layout.DistanceFromCentre(sp);
                string line = "  " + (sOrbit / 1000.0).ToString("00000") + "km  " +
                              (layout.Star.Name ?? "Primary") + " (star, class " +
                              (layout.Star.SpectralClass ?? "?") + ", " +
                              (layout.Star.Radius / 1000f).ToString("0") + "km radius)";
                if (havePos)
                    line += "  [" + (Vector3D.Distance(myPos, sp) / 1000.0).ToString("0") +
                            "km away]";
                rows.Add(new KeyValuePair<double, string>(sOrbit, line));
            }

            if (layout.Belts != null)
            {
                foreach (var b in layout.Belts)
                {
                    if (b == null || b.IsRing) continue;
                    double mid = (b.InnerRadius + b.OuterRadius) * 0.5;
                    rows.Add(new KeyValuePair<double, string>(mid,
                        "  " + (mid / 1000.0).ToString("00000") + "km  " + b.Name +
                        " (" + b.Count + " asteroids)"));
                }
            }

            rows.Sort((a, b) => a.Key.CompareTo(b.Key));

            string arch = string.IsNullOrEmpty(layout.Archetype) ? "" : layout.Archetype;
            string blurb = SystemGenerator.ArchetypeBlurb(arch);
            Reply(sender, "== System map ==  seed " + layout.Seed +
                          (arch.Length > 0 ? ", " + arch : "") +
                          (blurb.Length > 0 ? ": " + blurb : ""));
            foreach (var r in rows) Reply(sender, r.Value);
            Reply(sender, "(" + rows.Count + " entries, outward from the centre)");
        }

        private static string ShortType(string generator)
        {
            if (string.IsNullOrEmpty(generator)) return "?";
            return generator.StartsWith("ProcSys_", StringComparison.OrdinalIgnoreCase)
                ? generator.Substring(8) : generator;
        }

        /// <summary>What ore a body carries and how deep it starts.</summary>
        private void CmdOres(ulong sender, string[] parts)
        {
            SystemLayout layout = _getLayout != null ? _getLayout() : null;
            if (layout == null) { Reply(sender, "No system loaded."); return; }

            PlanetSpec target = null;
            if (parts.Length >= 2)
            {
                string q = JoinFrom(parts, 1);
                List<string> cands;
                target = ResolveBody(layout, q, out cands);
                if (target == null) { ReplyNoBody(sender, q, cands); return; }
            }
            else
            {
                Vector3D myPos = GetPlayerPosition(sender);
                if (myPos == Vector3D.MaxValue)
                { Reply(sender, "Usage: /procsys ores <name>"); return; }
                double best = double.MaxValue;
                foreach (var p in layout.Planets)
                {
                    if (p == null || !p.Spawned) continue;
                    double d = Vector3D.Distance(myPos, p.GetCenter());
                    if (d < best) { best = d; target = p; }
                }
                if (target == null) { Reply(sender, "No spawned bodies found."); return; }
            }

            string summary = OreInfo.Summary(target.Generator);
            Reply(sender, "== Ore on " + target.Name + " ==  " + ShortType(target.Generator));
            if (summary.Length == 0)
            {
                Reply(sender, "No ore data for this planet type. It is probably from " +
                              "another mod; land and use an ore detector.");
                return;
            }
            Reply(sender, summary);
            Reply(sender, "Depths are where each ore first appears below the surface.");
        }

        /// <summary>Nearest body carrying a given ore or trait.</summary>
        private void CmdFind(ulong sender, string[] parts)
        {
            SystemLayout layout = _getLayout != null ? _getLayout() : null;
            if (layout == null) { Reply(sender, "No system loaded."); return; }
            if (parts.Length < 2)
            {
                Reply(sender, "Usage: /procsys find <ore or trait>");
                Reply(sender, "Ores: " + string.Join(", ", OreInfo.KnownOres()));
                Reply(sender, "Traits: breathable, ice, lakes, airless");
                return;
            }

            string what = JoinFrom(parts, 1).Trim();
            Vector3D myPos = GetPlayerPosition(sender);
            bool havePos = myPos != Vector3D.MaxValue;

            string ore = OreInfo.Canonical(what);
            string trait = ore == null ? what.ToLowerInvariant() : null;

            PlanetSpec best = null;
            double bestDist = double.MaxValue;
            int matches = 0;

            foreach (var p in layout.Planets)
            {
                if (p == null || !p.Spawned) continue;
                bool hit;
                if (ore != null) hit = OreInfo.Has(p.Generator, ore);
                else hit = PlanetGeometry.HasTrait(p.Generator, trait);
                if (!hit) continue;
                matches++;
                double d = havePos ? Vector3D.Distance(myPos, p.GetCenter())
                                   : p.GetCenter().Length();
                if (d < bestDist) { bestDist = d; best = p; }
            }

            if (ore == null && !PlanetGeometry.IsKnownTrait(trait))
            {
                Reply(sender, "Do not know '" + what + "'.");
                Reply(sender, "Ores: " + string.Join(", ", OreInfo.KnownOres()));
                Reply(sender, "Traits: breathable, ice, lakes, airless");
                return;
            }

            if (best == null)
            {
                Reply(sender, "Nothing in this system has " + what + ".");
                if (ore == "Uranium")
                    Reply(sender, "Uranium is not on any vanilla planet. Try asteroids.");
                return;
            }

            Reply(sender, "== Nearest " + what + " ==");
            string extra = ore != null
                ? ", from " + OreInfo.Depth(best.Generator, ore) + "m down" : "";
            Reply(sender, best.Name + " (" + ShortType(best.Generator) + ")" + extra);
            Reply(sender, (bestDist / 1000.0).ToString("0") + "km " +
                          (havePos ? "away" : "from the centre") + ". " +
                          matches + (matches == 1 ? " body" : " bodies") + " match.");
        }

        /// <summary>Distance and travel time to a body.</summary>
        private void CmdTravel(ulong sender, string[] parts)
        {
            SystemLayout layout = _getLayout != null ? _getLayout() : null;
            if (layout == null) { Reply(sender, "No system loaded."); return; }
            if (parts.Length < 2)
            { Reply(sender, "Usage: /procsys travel <name> [speed m/s]"); return; }

            double speed = 100.0;
            string name = JoinFrom(parts, 1);
            string[] bits = name.Split(' ');
            double parsed;
            if (bits.Length > 1 && double.TryParse(bits[bits.Length - 1], out parsed)
                && parsed > 0.1)
            {
                speed = parsed;
                name = string.Join(" ", bits, 0, bits.Length - 1);
            }

            List<string> tcands;
            PlanetSpec target = ResolveBody(layout, name, out tcands);
            if (target == null) { ReplyNoBody(sender, name, tcands); return; }

            Vector3D myPos = GetPlayerPosition(sender);
            if (myPos == Vector3D.MaxValue)
            { Reply(sender, "Could not determine your position."); return; }

            double dist = Vector3D.Distance(myPos, target.GetCenter()) - target.Size * 0.5;
            if (dist < 0) dist = 0;
            double seconds = dist / speed;

            Reply(sender, "== Travel to " + target.Name + " ==");
            Reply(sender, (dist / 1000.0).ToString("0") + "km to the surface at " +
                          speed.ToString("0") + " m/s");
            Reply(sender, "Roughly " + FormatDuration(seconds) +
                          " of burn, ignoring acceleration.");

            if (target.IsExotic)
            {
                // The distance figure above is the honest answer to the
                // question asked, and on its own it is dangerously incomplete:
                // it reads like every other travel estimate this command
                // prints, and the thing it is describing is a one-way trip.
                ValidatedConfig cfg = _getConfig != null ? _getConfig() : null;
                Reply(sender, "WARNING: " + target.Name + " is a singularity.");
                if (cfg != null && cfg.SingularityClearance > 0)
                    Reply(sender, "Gravity reaches " + cfg.SingularitySafeGravityG + "g at " +
                                  (cfg.SingularityClearance / 1000.0).ToString("0,0") +
                                  "km and rises steeply inside that. There is no surface " +
                                  "to arrive at.");
            }
        }

        private static string FormatDuration(double seconds)
        {
            if (seconds < 90) return seconds.ToString("0") + " seconds";
            double mins = seconds / 60.0;
            if (mins < 90) return mins.ToString("0") + " minutes";
            double hours = mins / 60.0;
            if (hours < 48) return hours.ToString("0.0") + " hours";
            return (hours / 24.0).ToString("0.0") + " days";
        }

        private static string JoinFrom(string[] parts, int start)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = start; i < parts.Length; i++)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(parts[i]);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Resolve a body by name, forgivingly.
        ///
        /// Exact match first, then a unique case-insensitive prefix. Typing a
        /// full name exactly is a poor thing to demand in chat, especially for
        /// moons like "Thessa I". If a prefix is ambiguous the caller gets the
        /// candidates rather than an arbitrary pick.
        /// </summary>
        private static PlanetSpec FindByName(SystemLayout layout, string name)
        {
            List<string> ignored;
            return ResolveBody(layout, name, out ignored);
        }

        private static PlanetSpec ResolveBody(SystemLayout layout, string name,
                                              out List<string> candidates)
        {
            candidates = new List<string>();
            if (layout == null || layout.Planets == null ||
                string.IsNullOrWhiteSpace(name)) return null;

            string q = name.Trim();

            foreach (var p in layout.Planets)
                if (p != null && p.Name != null &&
                    string.Equals(p.Name, q, StringComparison.OrdinalIgnoreCase))
                    return p;

            PlanetSpec first = null;
            foreach (var p in layout.Planets)
            {
                if (p == null || p.Name == null) continue;
                if (p.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase))
                {
                    candidates.Add(p.Name);
                    if (first == null) first = p;
                }
            }
            if (candidates.Count == 1)
            {
                Log.Debug("Resolved '" + q + "' to " + first.Name + " by prefix");
                return first;
            }
            Log.Debug("Could not resolve '" + q + "': " + candidates.Count + " candidates");
            return null;   // none, or ambiguous
        }

        /// <summary>Shared "no such body" reply, listing near misses.</summary>
        private void ReplyNoBody(ulong sender, string query, List<string> candidates)
        {
            if (candidates != null && candidates.Count > 1)
            {
                Reply(sender, "'" + query + "' matches " + candidates.Count + " bodies:");
                Reply(sender, string.Join(", ", candidates.ToArray()));
                Reply(sender, "Type more of the name.");
            }
            else
            {
                Reply(sender, "No body called '" + query + "'. Try /procsys map.");
            }
        }

        /// <summary>
        /// Print the Water Mod commands that put water at a sensible level on
        /// the planet you are nearest.
        ///
        /// The Water Mod API is read-only -- it can report depth, buoyancy and
        /// pressure, but exposes no method to create water. The only write
        /// path is the chat commands, which act on the planet the issuing
        /// player is nearest. So rather than pretend to automate it, this
        /// works out the correct value for the body you are standing on and
        /// hands you the exact commands to paste.
        ///
        /// TWO commands, not one. /wcreate takes no argument -- it just makes
        /// water at the nearest planet using the mod's default level, which on
        /// these worlds drowns the coastlines the terrain was built around.
        /// /wradius then moves the surface, and it takes a RATIO in the range
        /// 0.1 to 2.0, measured against the planet's minimum voxel radius --
        /// not a distance in metres. An earlier build printed
        /// "/wcreate &lt;metres&gt;", which is wrong on both counts.
        ///
        /// TWO SOURCES FOR THE LEVEL, and the reply always says which one it
        /// used, because they do not mean the same thing:
        ///
        ///   DESIGNED  -- Continental, Archipelago and Methane have terrain
        ///                authored around a specific shoreline. The number is
        ///                read from the archetype. It is the right answer and
        ///                there is nothing to tune.
        ///
        ///   MEASURED  -- everything else, including EarthLike, Alien, Mars and
        ///                planets from other mods. Nobody drew a coastline on
        ///                those, so there is no correct level to look up. The
        ///                terrain is sampled and a level chosen that floods the
        ///                requested share of the surface. A suggestion, not a
        ///                fact -- and it is reported as one.
        ///
        /// An optional argument overrides the coverage for one run:
        /// /procsys water 30. Given on a designed world it switches that world
        /// to the measured path too, which is the only way to ask Continental
        /// for something other than its authored sea.
        /// </summary>
        private void CmdWater(ulong sender, string[] parts)
        {
            SystemLayout layout = _getLayout != null ? _getLayout() : null;
            if (layout == null) { Reply(sender, "No system loaded."); return; }

            ValidatedConfig cfg = _getConfig != null ? _getConfig() : null;
            double coverage    = cfg != null ? cfg.WaterCoverage    : WaterLevel.DefaultCoverage;
            int    sampleCount = cfg != null ? cfg.WaterSampleCount : WaterLevel.DefaultSamples;
            if (coverage <= 0.0) coverage = WaterLevel.DefaultCoverage;
            if (sampleCount <= 0) sampleCount = WaterLevel.DefaultSamples;

            // A coverage given on the command line is a deliberate override, so
            // it wins over the designed level as well as over the config.
            bool coverageGiven = false;
            if (parts != null && parts.Length > 1)
            {
                double asked;
                string arg = parts[1].TrimEnd('%');
                if (!double.TryParse(arg, out asked))
                {
                    Reply(sender, "Usage: /procsys water [coverage%]  --  e.g. /procsys water 30");
                    return;
                }

                // Accept both "30" and "0.30". Nobody means 1% when they type
                // 1, and nobody means 100% when they type 0.5.
                if (asked > 0.0 && asked <= 1.0) asked *= 100.0;

                double lo = WaterLevel.MinCoverage * 100.0;
                double hi = WaterLevel.MaxCoverage * 100.0;
                if (asked < lo || asked > hi)
                {
                    Reply(sender, "Coverage must be between " + lo.ToString("0") + "% and " +
                                  hi.ToString("0") + "%. Outside that the level lands on a " +
                                  "single peak or a single trench and means nothing.");
                    return;
                }

                coverage = asked / 100.0;
                coverageGiven = true;
            }

            Vector3D myPos = GetPlayerPosition(sender);
            if (myPos == Vector3D.MaxValue)
            { Reply(sender, "Could not determine your position."); return; }

            PlanetSpec nearest = null;
            double nearestDist = double.MaxValue;
            foreach (var p in layout.Planets)
            {
                if (p == null || !p.Spawned) continue;
                double d = Vector3D.Distance(myPos, p.GetCenter());
                if (d < nearestDist) { nearestDist = d; nearest = p; }
            }
            if (nearest == null) { Reply(sender, "No spawned bodies found."); return; }

            // A black hole is not a world with terrain to flood, and the Water
            // Mod acts on whatever you are nearest -- so this has to refuse
            // before printing anything paste-able.
            if (nearest.IsExotic)
            {
                Reply(sender, nearest.Name + " is a " + BodyNoun(nearest) + ". There is no " +
                              "surface to put water on. Fly to a planet and run this again.");
                return;
            }

            // Volcanic ships lava, not water, and answering it with a water
            // level would be worse than answering nothing: the player would
            // paste a /wradius for an ocean onto a world that already has a
            // lava surface at a different height. Data/WaterConfig.xml is the
            // one that puts it there; this only reports it.
            if (PlanetGeometry.HasLava(nearest.Generator) && !coverageGiven)
            {
                double lavaMetres = PlanetGeometry.LavaRadius(nearest.Generator, nearest.Size);
                Reply(sender, "== " + nearest.Name + " ==");
                Reply(sender, nearest.Generator + ", " + (nearest.Size / 1000f).ToString("0.0") +
                              "km across. This world has LAVA, not water, at radius " +
                              lavaMetres.ToString("0") + " m -- about 7% of the surface, " +
                              "pooled in the deepest basins with the shield volcanoes " +
                              "standing clear.");
                Reply(sender, "With Water Mod installed it is placed automatically when the " +
                              "planet spawns. Nothing to run and nothing to paste.");
                Reply(sender, "Want water here instead? /procsys water <percent> measures this " +
                              "world and prints a command for it.");
                return;
            }

            bool designed = PlanetGeometry.HasSea(nearest.Generator) && !coverageGiven;

            double metres;
            string source;
            double lowest = 0.0, highest = 0.0, actualCoverage = -1.0;

            if (designed)
            {
                metres = PlanetGeometry.WaterRadius(nearest.Generator, nearest.Size);
                source = "designed";
            }
            else
            {
                MyPlanet live = LivePlanet(nearest.EntityId);
                if (live == null)
                {
                    Reply(sender, "Cannot measure " + nearest.Name + " -- it is not loaded " +
                                  "right now. Fly closer and run this again.");
                    return;
                }

                int used;
                if (!WaterLevel.TrySuggestRadius(live, coverage, sampleCount,
                                                 out metres, out lowest, out highest, out used))
                {
                    Reply(sender, "Could not measure " + nearest.Name + ". Its terrain came " +
                                  "back flat, which usually means the heightmap has not " +
                                  "streamed in yet. Fly closer and run this again.");
                    return;
                }

                source = "measured";
                actualCoverage = coverage;
            }

            Reply(sender, "== Water for " + nearest.Name + " ==");

            if (designed)
            {
                Reply(sender, nearest.Generator + ", " + (nearest.Size / 1000f).ToString("0.0") +
                              "km across. DESIGNED sea level: radius " + metres.ToString("0") +
                              " m. This world's terrain was built around that shoreline.");

                // Same units as the measured path reports, so the two are
                // comparable and "/procsys water 45" means something concrete.
                MyPlanet live = LivePlanet(nearest.EntityId);
                if (live != null)
                {
                    double share = WaterLevel.CoverageAt(live, metres, sampleCount);
                    if (share >= 0.0)
                        Reply(sender, "That floods about " + (share * 100.0).ToString("0") +
                                      "% of the surface. Want a different amount? " +
                                      "/procsys water <percent> measures this world instead.");
                }
            }
            else
            {
                Reply(sender, nearest.Generator + ", " + (nearest.Size / 1000f).ToString("0.0") +
                              "km across. No designed sea, so this is MEASURED" +
                              " from the terrain: surface runs " + lowest.ToString("0") +
                              " m to " + highest.ToString("0") + " m radius, a relief of " +
                              (highest - lowest).ToString("0") + " m.");
                Reply(sender, "Suggested level: radius " + metres.ToString("0") + " m -- " +
                              (metres - lowest).ToString("0") + " m above the lowest ground, " +
                              "putting about " + (actualCoverage * 100.0).ToString("0") +
                              "% of the surface under water.");
            }

            // The ratio needs the body's real minimum voxel radius, which only
            // the live entity knows. Bail with an explanation rather than
            // printing a number we cannot stand behind.
            double minRadius = MinVoxelRadius(nearest.EntityId);
            if (minRadius <= 0.0)
            {
                Reply(sender, "Could not read that planet's minimum radius -- it is not " +
                              "loaded right now. Fly closer and run this again.");
                return;
            }

            double ratio = PlanetGeometry.WaterRatio(metres, minRadius);

            if (ratio < PlanetGeometry.WaterRatioMin || ratio > PlanetGeometry.WaterRatioMax)
            {
                Reply(sender, "Computed ratio " + ratio.ToString("0.0000") + " falls outside " +
                              "Water Mod's 0.1-2.0 range, so something is wrong with this " +
                              "body's geometry. Not printing a command for it.");
                return;
            }

            if (designed)
            {
                // These worlds ship their sea in Data/WaterConfig.xml, which
                // Water Mod reads out of this mod's folder and applies when
                // the planet spawns. Telling somebody to run /wcreate on a
                // planet that already has water gets them "water already
                // exists" and makes the mod look broken.
                Reply(sender, "With Water Mod installed this sea is placed automatically when " +
                              "the planet spawns. Nothing to run.");
                Reply(sender, "To move it anyway: /wradius " + ratio.ToString("0.0000") +
                              " is where it currently sits.");
            }
            else
            {
                Reply(sender, "Stand near the planet with Water Mod installed and run:");
                Reply(sender, "/wcreate");
                Reply(sender, "/wradius " + ratio.ToString("0.0000"));
                Reply(sender, "/wradius is a RATIO, not metres. Leaving it at the default " +
                              "will flood the coastlines.");
            }

            if (source == "measured")
            {
                Reply(sender, "Too much or too little water? Re-run with a number: " +
                              "/procsys water 30 for more land, /procsys water 60 for more sea. " +
                              "Change it for good with WaterCoveragePercent in ProcSys_config.xml.");
            }
        }

        /// <summary>
        /// The planet's minimum voxel radius in metres, or 0 if the entity is
        /// not loaded or is not actually a planet. Never throws.
        /// </summary>
        private static double MinVoxelRadius(long entityId)
        {
            MyPlanet planet = LivePlanet(entityId);
            return planet != null ? planet.MinimumRadius : 0.0;
        }

        /// <summary>
        /// The live MyPlanet for a body, or null if it is not loaded or is not
        /// a planet. Never throws.
        /// </summary>
        private static MyPlanet LivePlanet(long entityId)
        {
            if (entityId == 0) return null;
            try
            {
                IMyEntity entity;
                if (!MyAPIGateway.Entities.TryGetEntityById(entityId, out entity))
                    return null;

                return entity as MyPlanet;
            }
            catch (Exception ex)
            {
                Log.Error("Could not resolve planet entity " + entityId, ex);
                return null;
            }
        }

        private void CmdNearest(ulong sender)
        {
            SystemLayout layout = _getLayout != null ? _getLayout() : null;
            if (layout == null) { Reply(sender, "No system loaded."); return; }

            Vector3D myPos = GetPlayerPosition(sender);
            if (myPos == Vector3D.MaxValue) { Reply(sender, "Could not determine your position."); return; }

            PlanetSpec nearest = null;
            double nearestDist = double.MaxValue;

            foreach (var p in layout.Planets)
            {
                if (p == null || !p.Spawned) continue;
                double dist = Vector3D.Distance(myPos, p.GetCenter());
                if (dist < nearestDist) { nearestDist = dist; nearest = p; }
            }

            if (nearest == null) { Reply(sender, "No spawned bodies found."); return; }

            PrintBodyInfo(sender, nearest, layout, nearestDist, "Nearest body");
        }

        // ===================================================================
        //  /procsys info [name]
        // ===================================================================

        private void CmdInfo(ulong sender, string[] parts)
        {
            SystemLayout layout = _getLayout != null ? _getLayout() : null;
            if (layout == null) { Reply(sender, "No system loaded."); return; }

            PlanetSpec target = null;

            if (parts.Length >= 2)
            {
                // Lookup by name
                string query = JoinFrom(parts, 1);
                List<string> icands;
                target = ResolveBody(layout, query, out icands);
                if (target == null) { ReplyNoBody(sender, query, icands); return; }
            }
            else
            {
                // No name given: find nearest
                Vector3D myPos = GetPlayerPosition(sender);
                if (myPos != Vector3D.MaxValue)
                {
                    double best = double.MaxValue;
                    foreach (var p in layout.Planets)
                    {
                        if (p == null || !p.Spawned) continue;
                        double d = Vector3D.Distance(myPos, p.GetCenter());
                        if (d < best) { best = d; target = p; }
                    }
                }
                if (target == null) { Reply(sender, "No spawned bodies found."); return; }
            }

            double dist = double.MaxValue;
            Vector3D pos = GetPlayerPosition(sender);
            if (pos != Vector3D.MaxValue && target.Spawned)
                dist = Vector3D.Distance(pos, target.GetCenter());

            PrintBodyInfo(sender, target, layout, dist < double.MaxValue ? dist : -1, "Body info");
        }

        // ===================================================================
        //  /procsys seed [value]
        // ===================================================================

        private void CmdSeed(ulong sender, string[] parts)
        {
            if (parts.Length < 2)
            {
                // Print current seed
                var layout = _getLayout != null ? _getLayout() : null;
                string current = layout != null ? layout.Seed.ToString() : "unknown";
                Reply(sender, "Current system seed: " + current + "\nTo lock a seed: /procsys seed <value>\nTo clear: /procsys seed 0\nNote: locked seed takes effect on next reseed or fresh world.");
                return;
            }

            int newSeed;
            if (!int.TryParse(parts[1], out newSeed))
            {
                Reply(sender, "Invalid seed '" + parts[1] + "'. Must be an integer.");
                return;
            }

            if (_storeSeed != null) _storeSeed(newSeed);

            Reply(sender, newSeed == 0
                ? "Seed cleared. World seed or fallback will be used on next generation."
                : "Seed " + newSeed + " stored. It will be used on next reseed or fresh world.");
        }

        // ===================================================================
        //  Shared helpers
        // ===================================================================

        private void PrintBodyInfo(ulong sender, PlanetSpec p, SystemLayout layout,
                                   double distMetres, string header)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== " + header + ": " + p.Name + " ===");
            sb.AppendLine("Type     : " + (p.IsExotic ? "SINGULARITY"
                                         : p.IsMoon ? "Moon" : "Planet"));
            sb.AppendLine("Generator: " + (p.Generator ?? "unknown"));
            sb.AppendLine("Diameter : " + (p.Size / 1000f).ToString("0.0") + " km");
            sb.AppendLine("State    : " + (p.Spawned ? "Spawned" : "NOT SPAWNED"));

            string survey = PlanetGeometry.SurveyLine(p.Generator);
            if (survey.Length > 0)
                sb.AppendLine("Survey   : " + survey.TrimStart(' ', '-'));

            if (p.EntityId != 0)
                sb.AppendLine("EntityId : " + p.EntityId);

            Vector3D pos = p.GetCenter();

            // Distance to the CENTRE of the system, which is the star in an
            // ordinary system and the black hole in a Singularity one. Labelled
            // for whichever it actually is rather than always saying "star",
            // which was wrong the moment a system could have its centre taken.
            double centreDist = layout.DistanceFromCentre(pos);
            bool singular = SystemGenerator.IsSingularity(layout.Archetype);
            sb.AppendLine((singular ? "Core dist: " : "Star dist: ") +
                          (centreDist / 1000.0).ToString("0,0") + " km");

            if (distMetres >= 0)
                sb.AppendLine("Your dist: " + (distMetres / 1000.0).ToString("0,0") + " km");

            // Real Stars lines. Absent entirely when the integration is not
            // running, rather than printed as "unknown" -- a row of unknowns in
            // every info readout on every unmodded world would be noise.
            AppendStarLines(sb, p, layout, pos);

            if (p.IsMoon && p.ParentIndex >= 0 && p.ParentIndex < layout.Planets.Count)
                sb.AppendLine("Parent   : " + layout.Planets[p.ParentIndex].Name);

            // List moons if it's a primary
            if (!p.IsMoon)
            {
                var moons = new System.Collections.Generic.List<string>();
                int pi = layout.Planets.IndexOf(p);
                foreach (var m in layout.Planets)
                    if (m != null && m.IsMoon && m.ParentIndex == pi)
                        moons.Add(m.Name + " (" + (m.Size / 1000f).ToString("0") + "km)");
                if (moons.Count > 0)
                    sb.AppendLine("Moons    : " + string.Join(", ", moons));
            }

            sb.AppendLine("Coords   : " + pos.X.ToString("0,0") + ", " +
                                          pos.Y.ToString("0,0") + ", " +
                                          pos.Z.ToString("0,0") + " m");

            Reply(sender, sb.ToString());
        }

        /// <summary>
        /// Day cycle and solar viability, when Real Stars is answering.
        ///
        /// Brightness comes from GetSunInfoAtPosition, which is Real Stars' own
        /// weighted figure -- it accounts for every star in the world, not just
        /// ours. That matters on a world running more than one system mod, and
        /// it is why this asks the API rather than computing an inverse square
        /// from our own StarSpec, which would confidently report full sunlight
        /// on a planet standing in another star's shadow.
        /// </summary>
        private void AppendStarLines(System.Text.StringBuilder sb, PlanetSpec p,
                                     SystemLayout layout, Vector3D pos)
        {
            StarIntegration stars = _getStars != null ? _getStars() : null;
            if (stars == null || !stars.Ready) return;

            if (!p.IsExotic)
            {
                // Ask the live entity first. Our layout records what we ASKED
                // for; Real Stars knows what is actually turning, and if an
                // admin has changed it since, the second one is the answer to
                // the question the player asked.
                bool enabled = p.DayCycleEnabled;
                float seconds = p.DayLengthSeconds;
                bool ccw = p.SpinCounterClockwise;
                bool live = stars.TryGetLiveCycle(p.EntityId, out enabled, out seconds, out ccw);
                if (!live)
                {
                    enabled = p.DayCycleEnabled;
                    seconds = p.DayLengthSeconds;
                    ccw = p.SpinCounterClockwise;
                }

                ValidatedConfig dcfg = _getConfig != null ? _getConfig() : null;
                float lockedAt = dcfg != null ? dcfg.LockedDaySeconds : 86400f;
                string day = seconds >= lockedAt * 0.99f
                    ? (seconds / 3600f).ToString("0") + " h -- near-locked"
                    : (seconds / 60f).ToString("0") + " min";
                sb.AppendLine("Day      : " + day + (ccw ? " (retrograde)" : ""));
            }

            float brightness;
            double sunDist;
            if (stars.TryGetSunBrightness(pos, out brightness, out sunDist))
            {
                sb.AppendLine("Sunlight : " + (brightness * 100f).ToString("0") + "% -- " +
                              StarIntegration.SolarVerdict(brightness));
                if (sunDist >= 0)
                    sb.AppendLine("Sun dist : " + (sunDist / 1000.0).ToString("0,0") + " km");
            }
        }

        private Vector3D GetPlayerPosition(ulong steamId)
        {
            try
            {
                var players = new List<IMyPlayer>();
                MyAPIGateway.Players.GetPlayers(players, pl => pl.SteamUserId == steamId);
                if (players.Count == 0) return Vector3D.MaxValue;
                var ch = players[0].Character;
                if (ch != null) return ch.GetPosition();
                var ctrl = players[0].Controller?.ControlledEntity;
                if (ctrl != null) return ctrl.Entity?.GetPosition() ?? Vector3D.MaxValue;
            }
            catch (Exception ex) { Log.Error("GetPlayerPosition failed", ex); }
            return Vector3D.MaxValue;
        }

        private static bool TryParseHexColor(string hex, out VRageMath.Color color)
        {
            color = VRageMath.Color.White;
            if (string.IsNullOrWhiteSpace(hex)) return false;
            hex = hex.TrimStart('#');
            if (hex.Length != 6) return false;
            try
            {
                int r = Convert.ToInt32(hex.Substring(0, 2), 16);
                int g = Convert.ToInt32(hex.Substring(2, 2), 16);
                int b = Convert.ToInt32(hex.Substring(4, 2), 16);
                color = new VRageMath.Color(r, g, b);
                return true;
            }
            catch { return false; }
        }

        private static string ColorToHex(VRageMath.Color c)
        {
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        // ===================================================================
        //  /procsys gps
        // ===================================================================

        /// <summary>
        /// Resync markers, and switch categories on and off.
        ///
        /// A full system is roughly two dozen markers, permanently on the HUD,
        /// and until now there was no way to remove any of them -- no filter,
        /// no toggle, not even a way to keep the mod and drop its markers. For
        /// a lot of people that is the difference between a navigation aid and
        /// a wall of text over the sky.
        ///
        /// The choice is per player and is remembered across reloads.
        /// </summary>
        private void CmdGps(ulong sender, string[] parts)
        {
            SystemLayout layout = _getLayout != null ? _getLayout() : null;
            if (layout == null) { Reply(sender, "No system loaded."); return; }
            if (_gps == null) { Reply(sender, "GPS manager not available."); return; }

            long identity = GetIdentityId(sender);

            if (parts != null && parts.Length >= 2)
            {
                string what = parts[1].ToLowerInvariant();

                MarkerKinds which;
                switch (what)
                {
                    case "planets": which = MarkerKinds.Planets; break;
                    case "moons":   which = MarkerKinds.Moons;   break;
                    case "belts":
                    case "rings":   which = MarkerKinds.Belts;   break;
                    case "star":    which = MarkerKinds.Star;    break;
                    case "all":     which = MarkerKinds.All;     break;
                    default:
                        Reply(sender, "Usage: /procsys gps [planets|moons|belts|star|all] [on|off]");
                        Reply(sender, "With no arguments it just resyncs your markers.");
                        return;
                }

                // No on/off given: toggle, because that is what somebody who
                // typed half the command almost always meant.
                MarkerKinds current = _gps.VisibilityFor(identity);
                bool turnOn;
                if (parts.Length >= 3)
                {
                    string state = parts[2].ToLowerInvariant();
                    if (state == "on" || state == "show" || state == "1") turnOn = true;
                    else if (state == "off" || state == "hide" || state == "0") turnOn = false;
                    else
                    {
                        Reply(sender, "Say 'on' or 'off'. /procsys gps " + what + " off");
                        return;
                    }
                }
                else
                {
                    turnOn = (current & which) == 0;
                }

                MarkerKinds updated = turnOn ? (current | which) : (current & ~which);
                _gps.SetVisibility(identity, updated);
                _gps.SyncAll(layout);

                Reply(sender, "GPS " + what + ": " + (turnOn ? "shown" : "hidden") + ".");
                Reply(sender, "Now showing: " + DescribeKinds(updated));
                if ((updated & MarkerKinds.Planets) == 0)
                    Reply(sender, "A black hole keeps its marker whatever else is off -- " +
                                  "it is a hazard warning, not decoration.");
                return;
            }

            _gps.ForgetIdentity(identity);
            _gps.SyncAll(layout);
            Reply(sender, "GPS markers resynced (" + layout.Planets.Count + " bodies).");
            Reply(sender, "Showing: " + DescribeKinds(_gps.VisibilityFor(identity)) +
                          ".  Hide some with /procsys gps moons off");
        }

        private static string DescribeKinds(MarkerKinds kinds)
        {
            if (kinds == MarkerKinds.None) return "nothing (except hazards)";
            if (kinds == MarkerKinds.All) return "everything";
            var bits = new List<string>();
            if ((kinds & MarkerKinds.Planets) != 0) bits.Add("planets");
            if ((kinds & MarkerKinds.Moons) != 0) bits.Add("moons");
            if ((kinds & MarkerKinds.Belts) != 0) bits.Add("belts");
            if ((kinds & MarkerKinds.Star) != 0) bits.Add("star");
            return string.Join(", ", bits.ToArray());
        }

        // ===================================================================
        //  /procsys star
        // ===================================================================

        /// <summary>
        /// Report the Real Stars integration honestly, including when it is not
        /// working.
        ///
        /// This command exists because the integration's failure mode is
        /// SILENCE: no star appears, no error is thrown, and the world plays
        /// exactly as it would without it. That is the right behaviour and it
        /// is also indistinguishable from "the mod is broken", so there has to
        /// be one place that says which. Not admin-gated -- anyone wondering
        /// why the sun is not where they expect deserves the answer.
        /// </summary>
        private void CmdStar(ulong sender, string[] parts)
        {
            StarIntegration stars = _getStars != null ? _getStars() : null;

            // /procsys star radiation <value>
            //
            // Live, because this is the knob you reach for while dying rather
            // than while editing a config file. Real Stars protects you from
            // solar radiation in proportion to AIR DENSITY, so an airless world
            // gives none at all -- and this generator makes a lot of airless
            // worlds. Admin-gated with the reseed group: it changes the world
            // for everyone on it.
            if (parts.Length >= 2 &&
                string.Equals(parts[1], "radiation", StringComparison.OrdinalIgnoreCase))
            {
                if (!CheckAdmin("reseed", sender)) return;

                if (stars == null) { Reply(sender, "Real Stars integration is not initialised."); return; }

                float value;
                if (parts.Length < 3 || !float.TryParse(parts[2], out value))
                {
                    float current = stars.GetLiveRadiation(_getLayout != null ? _getLayout() : null);
                    Reply(sender, "Usage: /procsys star radiation <value>\n" +
                                  "0 turns solar radiation off; 1 is Real Stars' default.\n" +
                                  (current >= 0f
                                      ? "Currently " + current.ToString("0.##") + "."
                                      : "Current value could not be read."));
                    return;
                }

                if (value < 0f) value = 0f;
                if (value > 10f) value = 10f;

                string detail;
                if (stars.TrySetLiveRadiation(_getLayout != null ? _getLayout() : null, value, out detail))
                    Reply(sender, "Star radiation set to " + value.ToString("0.##") +
                                  (value <= 0f
                                      ? ". Airless worlds are now survivable in daylight."
                                      : ". 1 is Real Stars' default.") +
                                  "\nThis is a live change; put it in StarRadiationStrength " +
                                  "to make it stick for new worlds.");
                else
                    Reply(sender, "Could not change star radiation -- " + detail);
                return;
            }

            // /procsys star clean
            //
            // Removes stars that belong to no system. They come from reseeds on
            // builds before the reseed sweep could match a star by its
            // generator, and because every star sits on an inner orbit they pile
            // up in roughly the same place -- which is what "stars inside each
            // other" looks like from a cockpit. Admin-gated with reseed: it
            // deletes voxel bodies.
            if (parts.Length >= 2 &&
                string.Equals(parts[1], "clean", StringComparison.OrdinalIgnoreCase))
            {
                if (!CheckAdmin("reseed", sender)) return;
                if (!MyAPIGateway.Multiplayer.IsServer)
                {
                    Reply(sender, "Star cleanup must be run on the server.");
                    return;
                }

                SystemLayout live = _getLayout != null ? _getLayout() : null;
                int strays = Session.CountStrayStars(live);
                if (strays == 0)
                {
                    Reply(sender, "Every star in this world belongs to a system. " +
                                  "Nothing to clean.");
                    return;
                }

                int gone = Session.CleanStrayStars(live);
                Reply(sender, "Removed " + gone + " of " + strays + " stray star(s).\n" +
                              (gone < strays
                                  ? "The rest could not be released -- see [ProcSys] ERROR in the log.\n"
                                  : "") +
                              "SAVE THE WORLD to make this stick.");
                return;
            }

            if (stars == null)
            {
                Reply(sender, "Real Stars integration is not initialised.");
                return;
            }

            SystemLayout layout = _getLayout != null ? _getLayout() : null;
            Reply(sender, stars.StatusText(layout));

            if (!stars.Ready)
            {
                ValidatedConfig cfg = _getConfig != null ? _getConfig() : null;
                if (cfg != null && cfg.RealStarsEnabled && cfg.RealStarsApiChannel == 0)
                    Reply(sender, "Fix: copy the channel constant from the Real Stars mod's " +
                                  "RealStarsApiClient.cs into RealStarsApiChannel in " +
                                  "ProcSys_config.xml, then restart the world. " +
                                  "See INTEGRATION.md.");
            }

            // Whether the singularity content resolved is a separate question
            // from whether Real Stars connected, and someone running this
            // command is usually asking about the celestial furniture in
            // general rather than about one mod.
            ValidatedConfig c = _getConfig != null ? _getConfig() : null;
            if (c != null && c.SingularityEnabled)
            {
                Reply(sender, "Singularity   : " + (c.SingularityAvailable
                    ? "'" + c.SingularitySubtypeResolved + "' available, " +
                      (c.SingularityChance * 100f).ToString("0.#") + "% per seed, clearance " +
                      (c.SingularityClearance / 1000.0).ToString("0,0") + "km"
                    : "no black hole generator found (" + ModCompat.Describe() + ")"));
            }
        }

        // ===================================================================
        //  /procsys help
        // ===================================================================

        /// <summary>
        /// Per-command detail. The flat list cannot explain what traits find
        /// accepts, that /wradius is a ratio, or why goto asks twice -- and a
        /// list that cannot answer the obvious follow-up question sends people
        /// to the workshop comments instead.
        /// </summary>
        private static readonly Dictionary<string, string> HelpTopics =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "map", "/procsys map\n" +
                     "Every body in the system, ordered outward from the centre, with its\n" +
                     "distance and type. The fastest way to see what you were given." },

            { "start", "/procsys start\n" +
                       "The best body to start on, and two runners-up, with the reasons: air,\n" +
                       "ice, the starter ores, gravity, hazards. The same answer for everyone on\n" +
                       "this seed. New players are told this when they join (RecommendStart), and\n" +
                       "RecommendStart controls whether that is announced. Advice only: " +
                       "spawn steering is withdrawn and nothing moves you.\n\n" +
                       "/procsys start site [body]\n" +
                       "A specific patch of ground, not a 90 km ball. Finds ground that is\n" +
                       "level across 25 m in four directions and not under liquid, as near the\n" +
                       "day side as it can manage, and marks it on your HUD. Defaults to the\n" +
                       "best body; name any other from the list. Still advice only: it adds one\n" +
                       "marker you can delete and moves nobody. If no flat dry ground is found\n" +
                       "within 15 degrees of noon it says so rather than handing you a cliff." },

            { "survey", "/procsys survey [depth m]\n" +
                        "What is ACTUALLY in the ground where you are standing. Reads the real\n" +
                        "voxels in a 192 m box around you, down 96 m by default, and reports the\n" +
                        "ores it finds and how deep they run.\n\n" +
                        "This is the other half of ore randomisation. With OreRandomise on you\n" +
                        "cannot read a planet's ore off its archetype any more, so this is how\n" +
                        "you find out instead: by going there and looking. It only ever reports\n" +
                        "the patch you are in, so no single survey gives a planet away.\n\n" +
                        "One number sets how deep to look, 16 to 400 m. Deeper surveys are read\n" +
                        "at a coarser resolution to stay inside a fixed sample budget." },

            { "cave", "/procsys cave [length m] [radius m]\n" +
                      "ADMIN ONLY, ALWAYS. Carves one straight test tunnel into the planet\n" +
                      "you are standing on, from the surface point nearest you, sloping\n" +
                      "down at 25 degrees in the direction you face. Default 60 m long and\n" +
                      "3 m wide. It reports how long the carve took and which .vx2 file\n" +
                      "to compare before and after a save: that difference is what one\n" +
                      "tunnel costs every save and every client. There is NO revert (the\n" +
                      "engine's is a no-op and the storage call is prohibited to mods):\n" +
                      "reload without saving to undo. A measuring tool, not a feature." },

            { "status", "/procsys status\n" +
                        "Like map, but shows whether each body actually SPAWNED. Use it when\n" +
                        "something is missing from the sky: a body listed MISSING failed to\n" +
                        "spawn and the reason is in SpaceEngineers.log." },

            // NOT "ores and depths". info does not report them and never has;
            // /procsys ores does. The in-game help and the Workshop description
            // both said it, so anyone who believed either was sent to the wrong
            // command.
            { "info", "/procsys info [name]\n" +
                      "Gravity, atmosphere, surface ice, day length and solar viability\n" +
                      "for one body. No name means the nearest one. Partial names work --\n" +
                      "'/procsys info conti' is enough if only one body matches.\n" +
                      "For ores and the depth each starts at, use /procsys ores." },

            { "nearest", "/procsys nearest\n" +
                         "The same report as info, for whatever body is closest to you." },

            { "find", "/procsys find <ore|trait>\n" +
                      "Nearest body carrying something, with distance and bearing.\n" +
                      "Ores: iron, nickel, silicon, cobalt, silver, gold, magnesium,\n" +
                      "platinum, uranium, ice. Loose spellings work -- fe, au, plat.\n" +
                      "Traits: breathable, airless, ice, lakes.\n" +
                      "Worth knowing that vanilla puts uranium on NO planet and platinum\n" +
                      "on only three, which is what makes this more than decorative." },

            { "ores", "/procsys ores [name]\n" +
                      "What a world carries and how deep you have to dig for it. Depths\n" +
                      "are metres below the surface where that ore first appears." },

            { "travel", "/procsys travel <name> [m/s]\n" +
                        "Distance to a body and how long the burn takes. Speed defaults to\n" +
                        "100 m/s, the vanilla cap. Give your own if you fly modded drives." },

            { "goto", "/procsys goto <name>                    ADMIN by default\n" +
                      "Teleport you, or the ship you are piloting, to a body.\n" +
                      "Targeting the black hole makes you type it twice, on purpose." },

            { "holo", "/procsys holo                            everyone\n" +
                      "  Puts the system map in the air above the block you are looking at.\n" +
                      "  Look at any block within about twelve metres and run it; run it again\n" +
                      "  on the same block to switch it off. A projector looks the part, but a\n" +
                      "  slab of armour on a bridge works just as well.\n" +
                      "\n" +
                      "  It is drawn on your own machine only. Nothing is saved, nothing is sent,\n" +
                      "  no block is changed, and a player without the mod sees an empty table.\n" +
                      "  Relog and it is dark again.\n" +
                      "\n" +
                      "  /procsys holo size 4          how many metres across, 0.5 to 12\n" +
                      "  /procsys holo height 1.5      how far above the block, 0 to 6\n" +
                      "  /procsys holo moons off       hide moons; a busy system reads better\n" +
                      "  /procsys holo orbits off      hide the orbit rings\n" +
                      "  /procsys holo off             clear every table you have lit\n" +
                      "\n" +
                      "  The map is NOT to scale, and obviously so on purpose: real radii across a\n" +
                      "  system span three orders of magnitude, and drawn honestly the moons vanish\n" +
                      "  and the star swallows the table. It is a chart." },
            { "water", "/procsys water [coverage%]              ADMIN by default\n" +
                       "Works out a sea level for the planet you are nearest and prints the\n" +
                       "Water Mod commands to paste. Works on EVERY planet, not just the\n" +
                       "three that were authored with a sea.\n" +
                       "/wradius is a RATIO against the planet's minimum voxel radius,\n" +
                       "range 0.1-2.0 -- NOT metres. That is the mistake everybody makes.\n" +
                       "Optional number is how much surface goes under water, 5 to 90." },

            { "star", "/procsys star\n" +
                      "/procsys star radiation <n>            ADMIN by default\n" +
                      "/procsys star clean                    ADMIN by default\n" +
                      "Real Stars status: whether the mod is present, whether the API\n" +
                      "connected, the star's class and position, how many day cycles were\n" +
                      "applied, and whether any star belongs to no system. The\n" +
                      "integration's failure mode is SILENCE, so this is the one place\n" +
                      "that tells you whether it worked.\n" +
                      "radiation sets solar radiation on the live star; 0 turns it off.\n" +
                      "clean removes stars left over from a reseed on an older build." },

            { "theme", "/procsys theme <name> [#hex]\n" +
                       "GPS marker colours: temperature, biome, or mono with your own hex.\n" +
                       "Per-player, so everyone on a server can have their own." },

            { "gps", "/procsys gps\n" +
                     "Resync your markers.\n" +
                     "/procsys gps <planets|moons|belts|star|all> <on|off>\n" +
                     "Hide a category you do not want on the HUD. A full system is about\n" +
                     "two dozen markers; hiding moons alone usually halves that. Your\n" +
                     "choice is per player and is remembered across reloads.\n" +
                     "A black hole keeps its marker whatever else is off." },

            { "seed", "/procsys seed [value]\n" +
                      "Show the current system seed, or store one for the next reseed or\n" +
                      "fresh world. 0 clears it." },

            { "reseed", "/procsys reseed [seed]                  ADMIN by default\n" +
                        "/procsys reseed confirm\n" +
                        "DESTROYS every generated body and builds a new system. Anything you\n" +
                        "built on a planet goes with it. Asks twice for that reason.\n" +
                        "This is also how you pick up planet mods installed after the world\n" +
                        "was created." },

            { "config", "/procsys config\n" +
                        "Where the config file is, and the settings most people want to\n" +
                        "change. Also reports any settings a mod update just added." },

            { "manual", "/procsys manual [page|word]\n" +
                        "/procsys manual back\n" +
                        "Opens the in-game manual: what the mod did, every command, ore,\n" +
                        "the LCD map, and the settings people actually change.\n" +
                        "A number jumps to a page, a word finds one -- 'manual ore'.\n" +
                        "The window has one button and it goes forward, so back is a\n" +
                        "command: /procsys manual back. next works too.\n" +
                        "It opens on YOUR screen and is never sent to anyone else.\n" +
                        "/procsys manual off stops it opening by itself on a new world." },

            { "help", "/procsys help [command]                 (also /procsys ?)\n" +
                      "With no argument, the command list. With one, the detail on that\n" +
                      "command. A mistyped command prints the list too." },

            { "doctor", "/procsys doctor\n" +
                        "One answer to 'is this working?'. Bodies spawned versus expected,\n" +
                        "Real Stars, black hole generator, planets discovered from other\n" +
                        "mods, and anything that went wrong this session." },
        };

        /// <summary>
        /// Every command that has a help entry, sorted.
        ///
        /// Exposed for the in-game manual and for the test that asserts the
        /// manual mentions all of them. The table is the closest thing this
        /// mod has to a command registry -- the dispatch itself is a switch,
        /// which nothing can enumerate.
        /// </summary>
        public static string[] HelpCommands()
        {
            var names = new List<string>(HelpTopics.Keys);
            names.Sort(StringComparer.Ordinal);
            return names.ToArray();
        }

        /// <summary>The detail text for one command, or null.</summary>
        public static string HelpFor(string command)
        {
            if (string.IsNullOrEmpty(command)) return null;
            string body;
            return HelpTopics.TryGetValue(command.TrimStart('/'), out body) ? body : null;
        }

        private void CmdHelp(ulong sender, string[] parts)
        {
            // "/procsys help find" and "/procsys fnid" both land here. The
            // first is a question, the second is a typo, and they deserve
            // different answers.
            string topic = null;
            if (parts != null && parts.Length > 0)
            {
                string first = parts[0].ToLowerInvariant();
                bool asked = first == "help" || first == "?";
                if (asked && parts.Length > 1) topic = parts[1];
                else if (!asked) topic = first;
            }

            if (!string.IsNullOrEmpty(topic))
            {
                string body;
                if (HelpTopics.TryGetValue(topic.TrimStart('/'), out body))
                {
                    Reply(sender, body);
                    return;
                }

                // Unknown word. Say so before printing the list, otherwise a
                // typo looks like the command silently did nothing.
                Reply(sender, "No command called '" + topic + "'.");
            }

            Reply(sender,
                "ProceduralSystems commands:\n" +
                "  /procsys status              -- list all bodies and their state\n" +
                "  /procsys info [name]         -- detailed info (nearest if no name)\n" +
                "  /procsys nearest             -- info on the closest body to you\n" +
                "  /procsys start               -- the best body to start on, and why\n" +
                "  /procsys goto <name>         -- teleport you or your ship to a body\n" +
                "  /procsys gps [what] [on|off] -- resync, or hide planets/moons/belts/star\n" +
                "  /procsys theme <name> [#hex] -- GPS colors: temperature/biome/mono\n" +
                "  /procsys seed [value]        -- show or lock the system seed\n" +
                "  /procsys map                 -- the whole system, outward\n" +
                "  /procsys ores [name]         -- what ore a body carries\n" +
                "  /procsys find <ore|trait>    -- nearest body with it\n" +
                "  /procsys travel <name> [m/s] -- distance and burn time\n" +
                "  /procsys water [coverage%]   -- Water Mod: sea level for this world\n" +
                "  /procsys star                -- Real Stars status, star, day cycles\n" +
                "  /procsys star radiation <n>  -- solar radiation, 0 = off\n" +
                "  /procsys config              -- where settings live, and what they do\n" +
                "  /procsys doctor              -- is everything working?\n" +
                "  /procsys manual [page]       -- the in-game manual\n" +
                "  /procsys reseed [seed]       -- stage a reseed\n" +
                "  /procsys reseed confirm      -- execute staged reseed\n" +
                "  /procsys cave [m] [r]        -- admin: carve one test tunnel, time it\n" +
                "\n" +
                "  /procsys help <command>      -- detail on any one of these");
        }

        // ===================================================================
        //  /procsys start
        // ===================================================================

        /// <summary>
        /// Where to start, and the runners-up. The ranking is StartPicker's and
        /// is the same for every player on this seed; this only prints it.
        /// Available whether or not RecommendStart is on -- the setting gates
        /// the unasked-for welcome line and the spawn steer, not a question a
        /// player typed. The reply says which of the two is in effect.
        /// </summary>
        private void CmdStart(ulong sender, string[] parts)
        {
            bool wantSite = parts != null && parts.Length > 1 &&
                (string.Equals(parts[1], "site", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(parts[1], "where", StringComparison.OrdinalIgnoreCase));

            var layout = _getLayout != null ? _getLayout() : null;
            if (layout == null)
            {
                Reply(sender, "No system yet -- the layout has not arrived from the server.");
                return;
            }
            var ranked = StartPicker.Rank(layout);
            if (ranked.Count == 0)
            {
                Reply(sender, "Nothing to recommend: no spawned, non-exotic body in this system.");
                return;
            }

            if (wantSite)
            {
                CmdStartSite(sender, layout, ranked, parts.Length > 2 ? parts[2] : null);
                return;
            }

            var cfg = _getConfig != null ? _getConfig() : null;
            var sb = new StringBuilder();
            sb.AppendLine("== Where to start ==");
            int shown = Math.Min(3, ranked.Count);
            for (int i = 0; i < shown; i++)
            {
                var pick = ranked[i];
                sb.Append(i == 0 ? "  BEST  " : "  " + (i + 1) + ".    ")
                  .Append(pick.Body.Name).Append("  ").Append(pick.Reasons);
                if (!string.IsNullOrEmpty(pick.Cautions)) sb.Append("  [").Append(pick.Cautions).Append("]");
                sb.AppendLine();
            }
            if (ranked.Count > shown) sb.AppendLine("  and " + (ranked.Count - shown) + " more");
            sb.AppendLine("Scored on air, ice, iron/nickel/silicon/cobalt/magnesium, gravity, lava,");
            sb.AppendLine("radiation, tidal lock. Same answer for everyone on this seed.");
            if (cfg != null)
            {
                // The SteerFirstSpawn branch is gone, not merely unreachable.
                // Validate forces the setting false, so a reply keyed off it
                // could only ever have said one thing -- and a player reading
                // "first spawns are steered here" on a build where they are not
                // is the mod lying to them. Withdrawn 2026-09-09.
                sb.Append(cfg.RecommendStart
                    ? "Advice only: nothing moves you. Spawn steering is withdrawn."
                    : "RecommendStart is off: this is not announced to joining players.");
                sb.AppendLine();
                sb.Append("/procsys start site  finds flat dry ground on the best body and marks it.");
            }
            Reply(sender, sb.ToString().TrimEnd());
        }

        /// <summary>
        /// /procsys start site [body] -- a specific patch of ground, not a planet.
        ///
        /// Runs on the server, because the search reads the planet's real
        /// surface and a client may not have that planet streamed in. Adds one
        /// GPS for the player who asked and moves nothing.
        /// </summary>
        private void CmdStartSite(ulong sender, SystemLayout layout,
                                  System.Collections.Generic.List<StartPicker.Pick> ranked, string wanted)
        {
            PlanetSpec body = null;
            if (!string.IsNullOrEmpty(wanted))
            {
                for (int i = 0; i < ranked.Count; i++)
                    if (ranked[i].Body != null &&
                        ranked[i].Body.Name.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0)
                    { body = ranked[i].Body; break; }
                if (body == null)
                {
                    Reply(sender, "No recommended body matches \"" + wanted + "\". " +
                                  "/procsys start lists them.");
                    return;
                }
            }
            else body = ranked[0].Body;

            if (body == null) { Reply(sender, "No body to survey."); return; }

            MyPlanet planet = null;
            try
            {
                IMyEntity ent;
                if (MyAPIGateway.Entities.TryGetEntityById(body.EntityId, out ent)) planet = ent as MyPlanet;
            }
            catch (Exception ex) { Log.Error("start site: entity lookup failed", ex); }

            if (planet == null)
            {
                // Not a failure worth dressing up: without the planet there is
                // no surface to read, and guessing one would be inventing terrain.
                Reply(sender, body.Name + " is not loaded on the server, so its ground cannot be read. " +
                              "Try again once something is near it.");
                return;
            }

            StartSite.Site site;
            if (!StartSite.Find(layout, body, planet, out site))
            {
                Reply(sender, "Could not survey " + body.Name + ".");
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine("== Landing site ==");
            sb.AppendLine("  " + StartSite.Describe(site));
            sb.AppendLine("  " + StartSite.GpsString(site));

            long identity = GetIdentityId(sender);
            bool marked = false;
            if (identity != 0)
            {
                try
                {
                    var coll = MyAPIGateway.Session != null ? MyAPIGateway.Session.GPS : null;
                    if (coll != null)
                    {
                        // Replace rather than pile up: asking twice should leave
                        // one marker, not two.
                        var existing = coll.GetGpsList(identity);
                        if (existing != null)
                            for (int i = 0; i < existing.Count; i++)
                                if (existing[i] != null && existing[i].Name == StartSite.GpsName)
                                    coll.RemoveGps(identity, existing[i]);

                        IMyGps gps = coll.Create(StartSite.GpsName,
                                                 StartSite.Describe(site),
                                                 site.Surface, true, false);
                        if (gps != null)
                        {
                            gps.DiscardAt = null;
                            gps.GPSColor = site.Flat ? Color.LightGreen : Color.Orange;
                            coll.AddGps(identity, gps);
                            marked = true;
                        }
                    }
                }
                catch (Exception ex) { Log.Error("start site: could not add the GPS", ex); }
            }

            sb.Append(marked
                ? "  Marked on your HUD. Advice only: nothing has moved you, and you can delete the marker."
                : "  Could not add a HUD marker; the coordinates above still work.");
            Reply(sender, sb.ToString().TrimEnd());
        }

        /// <summary>
        /// /procsys survey -- what is actually in the ground where you stand.
        ///
        /// The other half of OreVariants. Randomising the ore mapping took away
        /// the ability to read a planet's ore off its archetype; this is what
        /// gives a way to find out instead. It reports the patch you are in and
        /// says so, so it is a surveying tool rather than a map of the planet.
        ///
        /// Server-side, because the voxels are.
        /// </summary>
        private void CmdSurvey(ulong sender, string[] parts)
        {
            Vector3D at;
            var players = new List<IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(players, p => p.SteamUserId == sender);
            if (players.Count == 0 || players[0].Character == null)
            {
                Reply(sender, "You need a character in the world to survey from.");
                return;
            }
            at = players[0].Character.WorldMatrix.Translation;

            MyPlanet planet = null;
            try { planet = MyGamePruningStructure.GetClosestPlanet(at); }
            catch (Exception ex) { Log.Error("survey: planet lookup failed", ex); }
            if (planet == null) { Reply(sender, "Not near a planet. There is nothing to survey."); return; }

            Vector3D pc;
            try { pc = planet.PositionComp.GetPosition(); }
            catch { Reply(sender, "That planet cannot be read."); return; }

            // Depths are reported below the LOCAL surface, so the surface has to
            // be measured rather than assumed from the planet radius.
            Vector3D ground;
            try { ground = planet.GetClosestSurfacePointGlobal(ref at); }
            catch { Reply(sender, "That planet's surface cannot be read."); return; }
            double surfaceR = Vector3D.Distance(ground, pc);

            double half = OreSurvey.DefaultHalfWidth;
            double depth = OreSurvey.DefaultDepth;
            double given;
            if (parts != null && parts.Length > 1 &&
                double.TryParse(parts[1], System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out given))
            {
                // One number: how deep to look. Clamped, because the read is
                // bounded by a sample budget and a silly number just raises the
                // lod until the answer is useless.
                depth = Math.Max(16.0, Math.Min(400.0, given));
            }

            OreSurvey.Result res = OreSurvey.Survey(planet, pc, ground, surfaceR, half, depth, OreSurvey.DefaultLod);

            Reply(sender, "== Survey ==");
            List<string> lines = OreSurvey.Describe(res);
            for (int i = 0; i < lines.Count; i++) Reply(sender, lines[i]);
        }

        // ===================================================================
        //  /procsys config
        // ===================================================================

        /// <summary>
        /// Where the settings are and what the useful ones do.
        ///
        /// The file lives in the world's Storage folder under a doubled
        /// directory name, which is not somewhere anybody finds by looking.
        /// Printing the path is most of the value of this command.
        /// </summary>
        private void CmdConfig(ulong sender)
        {
            ValidatedConfig c = _getConfig != null ? _getConfig() : null;

            Reply(sender, "== ProceduralSystems config ==");
            Reply(sender, "File: %APPDATA%\\SpaceEngineers\\Saves\\<world>\\Storage\\" +
                          "ProceduralSystems_ProceduralSystems\\" + ConfigIO.FileNameOnDisk);
            Reply(sender, "Edit it with the game CLOSED, then /procsys reseed to apply it -- "+
                          "reseed re-reads this file. It is otherwise read once, at load.");

            if (ConfigIO.RepairedFields != null && ConfigIO.RepairedFields.Length > 0)
            {
                Reply(sender, "This load ADDED " + ConfigIO.RepairedFields.Length +
                              " new setting(s) from a mod update, at their defaults, keeping " +
                              "everything you had set. Previous file kept as " +
                              "ProcSys_config.backup.xml.");
                Reply(sender, "Added: " + string.Join(", ", ConfigIO.RepairedFields));
            }

            if (c == null) { Reply(sender, "Config not loaded."); return; }

            Reply(sender, "-- what most people change --");
            Reply(sender, "Planets " + c.MinPlanets + "-" + c.MaxPlanets +
                          ", size " + (c.MinPlanetSize / 1000f).ToString("0") + "-" +
                          (c.MaxPlanetSize / 1000f).ToString("0") + "km, inner orbit " +
                          (c.InnerOrbit / 1000.0).ToString("0,0") + "km");
            Reply(sender, "Pools: inner " + Len(c.InnerGenerators) + " entries, outer " +
                          Len(c.OuterGenerators) + ", moons " + Len(c.MoonGenerators) +
                          ". Listing a subtype twice doubles its odds -- that IS the " +
                          "weighting mechanism.");
            Reply(sender, "Planet mods: AutoAddModdedPlanets=" + c.AutoAddModdedPlanets +
                          ", weight " + c.ModdedPlanetWeight +
                          ", guarantee=" + c.GuaranteeModdedPlanets +
                          " (" + c.GuaranteeBudget() + " slots" +
                          (c.ScaleGuaranteeWithSystemSize
                              ? ", scaled from " + c.MinPlanets + " primaries x " +
                                c.SystemCount + " system(s), floor " +
                                c.MaxGuaranteedModdedPlanets
                              : ", fixed") + ")");
            Reply(sender, "Water: " + (c.WaterCoverage * 100.0).ToString("0") +
                          "% coverage, " + c.WaterSampleCount + " samples");
            Reply(sender, "Real Stars: " + c.RealStarsEnabled + ", day cycles " +
                          c.DayCyclesEnabled + " (" + (c.MinDaySeconds / 60f).ToString("0") +
                          "-" + (c.MaxDaySeconds / 60f).ToString("0") + " min)");
            Reply(sender, "Black hole: " + (c.SingularityEnabled
                          ? (c.SingularityChance * 100f).ToString("0.#") + "% per seed"
                          : "disabled"));
            Reply(sender, "Changing generation settings does NOT change a system that " +
                          "already exists -- the layout is saved. Use /procsys reseed.");
            Reply(sender, "Full reference: MANUAL.txt in the mod folder.");
        }

        private static int Len(string[] a) { return a == null ? 0 : a.Length; }

        // ===================================================================
        //  /procsys doctor
        // ===================================================================

        /// <summary>
        /// The single "is this working?" answer.
        ///
        /// Everything here was previously findable, but only by knowing which
        /// of two commands to run and how to read SpaceEngineers.log. The
        /// failure modes this mod actually has are quiet ones -- a planet mod
        /// that never got into a pool, a Real Stars handshake that never
        /// completed, a body that failed to spawn -- and every one of them
        /// looks identical to "working fine" from inside the cockpit.
        /// </summary>
        private void CmdDoctor(ulong sender)
        {
            SystemLayout layout = _getLayout != null ? _getLayout() : null;
            ValidatedConfig c = _getConfig != null ? _getConfig() : null;

            Reply(sender, "== ProceduralSystems doctor (Hopeless Engineering · David & Clara) ==");

            // -- the system itself -------------------------------------------
            if (layout == null)
            {
                Reply(sender, "SYSTEM   : no layout. On a client this means the server has " +
                              "not sent one yet; on a server it means generation failed -- " +
                              "check SpaceEngineers.log for [ProcSys] ERROR.");
            }
            else
            {
                int spawned = 0, missing = 0;
                foreach (var p in layout.Planets)
                {
                    if (p == null) continue;
                    if (p.Spawned) spawned++; else missing++;
                }
                Reply(sender, "SYSTEM   : seed " + layout.Seed + ", " + layout.Archetype +
                              ", format v" + layout.FormatVersion);
                Reply(sender, "BODIES   : " + spawned + " spawned" +
                              (missing > 0
                                 ? ", " + missing + " MISSING -- run /procsys status to see " +
                                   "which, then look for that subtype in the log"
                                 : ", none missing"));

                try
                {
                    byte[] packed = LayoutCodec.EncodeBytes(layout);
                    uint crc = LayoutCodec.ComputeFnv1a(packed, packed.Length - 4);
                    string storedRaw;
                    bool hasVar = MyAPIGateway.Utilities.GetVariable<string>(Session.StorageKeyLayout, out storedRaw);
                    if (hasVar && LayoutCodec.IsPacked(storedRaw))
                    {
                        Reply(sender, "STORAGE  : PSB1 binary packed (" + packed.Length +
                                      " bytes, fnv1a 0x" + crc.ToString("X8") + ", persisted)");
                    }
                    else if (hasVar && !string.IsNullOrEmpty(storedRaw))
                    {
                        Reply(sender, "STORAGE  : legacy XML in save (" + storedRaw.Length +
                                      " chars) -> will pack to PSB1 (" + packed.Length +
                                      " bytes, fnv1a 0x" + crc.ToString("X8") + ") on next save");
                    }
                    else
                    {
                        Reply(sender, "STORAGE  : PSB1 ready (" + packed.Length +
                                      " bytes, fnv1a 0x" + crc.ToString("X8") + ", pending first save)");
                    }
                }
                catch (Exception ex) { Log.Error("doctor: storage check threw", ex); }
            }

            // -- definitions --------------------------------------------------
            Reply(sender, "DEFS     : " + ModCompat.Describe() +
                          (ModCompat.PlanetScanAvailable
                             ? ""
                             : "  <- scan unavailable, everything below is a guess"));

            // -- is the terrain ours? ------------------------------------------
            //
            // Two reports that look identical to a player and share no cause: a
            // planet mod that redefined one of our generators, and heightmaps
            // that never loaded. Naming them here saves an evening each time.
            if (layout != null)
            {
                int checkedBodies = 0, badBodies = 0, unreadable = 0;
                var said = new System.Collections.Generic.List<string>();
                try
                {
                    for (int i = 0; i < layout.Planets.Count && said.Count < 4; i++)
                    {
                        PlanetSpec spec = layout.Planets[i];
                        if (spec == null || !spec.Spawned) continue;

                        MyPlanet pl = null;
                        IMyEntity ent;
                        if (MyAPIGateway.Entities.TryGetEntityById(spec.EntityId, out ent)) pl = ent as MyPlanet;
                        if (pl == null) continue;      // not loaded: nothing to read, and no guess

                        TerrainCheck.Result res = TerrainCheck.Check(pl, spec.Generator);
                        if (res.Verdict == TerrainCheck.Verdict.NotOurs) continue;
                        checkedBodies++;
                        if (res.Verdict == TerrainCheck.Verdict.Unreadable) { unreadable++; continue; }
                        if (!res.Bad) continue;
                        badBodies++;
                        said.Add(TerrainCheck.Describe(res, spec.Name));
                    }
                }
                catch (Exception ex) { Log.Error("doctor: terrain check threw", ex); }

                if (checkedBodies == 0)
                    Reply(sender, "TERRAIN  : no world of ours is loaded here, so its ground " +
                                  "cannot be read. Fly to one and ask again.");
                else if (badBodies == 0)
                    Reply(sender, "TERRAIN  : " + checkedBodies + " world(s) checked, all carrying the " +
                                  "generator and the relief this mod shipped" +
                                  (unreadable > 0 ? " (" + unreadable + " could not be probed)" : "") + ".");
                else
                {
                    Reply(sender, "TERRAIN  : " + badBodies + " of " + checkedBodies + " world(s) are NOT what this mod ships:");
                    for (int i = 0; i < said.Count; i++) Reply(sender, "  " + said[i]);
                }
            }

            // -- planets from other mods --------------------------------------
            if (c != null && !c.AutoAddModdedPlanets)
            {
                Reply(sender, "MODPLANET: auto-add is OFF. Planets from other mods only " +
                              "appear if you list them in the pools yourself.");
            }
            else
            {
                Reply(sender, "MODPLANET: " + PlanetDiscovery.Describe());

            // -- who else is in this world ------------------------------------
            //
            // Presence, not a handshake. Two of these three publish no
            // mod-message API, and the answer a player wants is "are these
            // loaded together", which the mod list already knows.
            {
                var alongside = new List<string>();
                if (ModCompat.HasWorkshopMod(ModCompat.RealSolarSystemsWorkshopId))
                    alongside.Add("Real Solar Systems");
                if (ModCompat.HasWorkshopMod(ModCompat.RealGasGiantsWorkshopId))
                    alongside.Add("Real Gas Giants");
                if (ModCompat.HasWorkshopMod(ModCompat.RealOrbitsWorkshopId))
                    alongside.Add("Real Orbits");

                if (alongside.Count > 0)
                    Reply(sender, "ALONGSIDE: " + string.Join(", ", alongside.ToArray()) +
                                  " -- their worlds are avoided, and ours are ordinary " +
                                  "planets to them");
            }

            // -- has Real Solar Systems actually adopted our worlds? ----------
            //
            // THE QUESTION A PLAYER CANNOT ANSWER FOR THEMSELVES. Running both
            // mods works, but RSS only gives zones, proxies and gravity to the
            // bodies it knows about, and it learns about a planet in exactly
            // one way: somebody types /addstrayplanets. A world it has not
            // adopted is simply missing from the system it presents -- no
            // error, no warning, and no way to tell from inside the game.
            //
            // Its API cannot be used to register them: all twenty-two of its
            // endpoints are queries. So this asks the one question it CAN
            // answer -- does it know this body -- and names the command.
            {
                RealSolarSystemsApi rss = _getRss != null ? _getRss() : null;
                bool present = ModCompat.HasWorkshopMod(ModCompat.RealSolarSystemsWorkshopId);

                if (present && rss != null && !rss.IsReady)
                {
                    Reply(sender, "RSS: installed, but its API has not answered this " +
                                  "session, so whether it has adopted these worlds " +
                                  "cannot be checked here.");
                }
                else if (present && rss != null && layout != null)
                {
                    int adopted, total;
                    rss.CountAdopted(layout, out adopted, out total);

                    if (total == 0)
                        Reply(sender, "RSS: connected. Nothing of ours has spawned yet.");
                    else if (adopted >= total)
                        Reply(sender, "RSS: all " + total + " of our worlds are Real Solar " +
                                      "Systems bodies -- they get its zones, gravity and a " +
                                      "proxy.\n" +
                                      "      Adoption gives each one RSS's DEFAULTS: proxy " +
                                      "scale 1, no orbit, and a\n" +
                                      "      root body at the planet's own position. So the " +
                                      "proxy sits exactly where\n" +
                                      "      the planet is and does not move -- that is " +
                                      "/addstrayplanets doing the\n" +
                                      "      minimum, not a fault. Per-body scale and orbits " +
                                      "are set in RSS's own\n" +
                                      "      system editor; nothing in its API lets this mod " +
                                      "set them for you.");
                    else
                        Reply(sender, "RSS: " + adopted + " of " + total + " of our worlds " +
                                      "are known to it. Type /addstrayplanets ON THE SERVER " +
                                      "to adopt the rest; until then they have no proxy at " +
                                      "distance. Do NOT use /removestrayplanets -- it deletes " +
                                      "every planet RSS does not own, which here is all of ours.");
                }
            }

            // -- planets that were here before us -----------------------------
            //
            // Installing over an existing world -- Real Solar System, an editor
            // build -- is common enough that "did our system land on top of
            // theirs?" needs an answer someone can read, not a log line.
            // Reported, never fixed: moving a planet that already exists would
            // move the ground out from under whatever is built on it.
            if (layout != null)
            {
                List<string> foreign = ExistingWorlds.Report(layout, c);
                if (foreign.Count == 0)
                    Reply(sender, "PRE-EXIST: no planets here but ours");
                else
                    foreach (string line in foreign) Reply(sender, line);
            }
                if (PlanetDiscovery.Found.Count > 0)
                {
                    var names = new List<string>();
                    foreach (var e in PlanetDiscovery.Found)
                        names.Add(e.SubtypeId + (e.IsMoonLike ? " (moon)" : ""));
                    Reply(sender, "  added  : " + string.Join(", ", names.ToArray()));
                }
                foreach (string s in PlanetDiscovery.Skipped)
                    Reply(sender, "  skipped: " + s);

                if (PlanetDiscovery.Ran && PlanetDiscovery.Found.Count == 0 &&
                    PlanetDiscovery.Skipped.Count == 0)
                    Reply(sender, "  No planet mods installed, or they were already in your " +
                                  "pools. Nothing wrong.");

                // The one that catches people out: mods installed after the
                // world was made cannot appear in a system already generated.
                if (layout != null && PlanetDiscovery.Found.Count > 0)
                {
                    var absent = new List<string>();
                    foreach (var e in PlanetDiscovery.Found)
                    {
                        bool here = false;
                        foreach (var p in layout.Planets)
                            if (p != null && string.Equals(p.Generator, e.SubtypeId,
                                                           StringComparison.OrdinalIgnoreCase))
                            { here = true; break; }
                        if (!here) absent.Add(e.SubtypeId);
                    }
                    if (absent.Count > 0)
                        Reply(sender, "  NOT IN THIS SYSTEM: " +
                                      string.Join(", ", absent.ToArray()) +
                                      " -- this world was generated before they were " +
                                      "installed. A new world will include them, or " +
                                      "/procsys reseed this one (destroys everything built).");
            }
            }

            // -- optional integrations ----------------------------------------
            StarIntegration stars = _getStars != null ? _getStars() : null;
            string starState;
            if (c != null && !c.RealStarsEnabled) starState = "disabled in config";
            else if (stars == null) starState = "not initialised";
            else if (stars.Ready) starState = "connected";
            else if (stars.GaveUp) starState = "Real Stars not found -- no star, no day " +
                                               "cycles. This is normal without that mod.";
            else starState = "still trying to connect (the handshake is retried for a " +
                             "while after load)";
            Reply(sender, "STARS    : " + starState);

            // -- water and lava -------------------------------------------------
            //
            // Two separate facts and they are reported separately on purpose,
            // because they fail independently and a subscriber who is told one
            // thing will assume the other.
            //
            //   the SEAS come from Data/WaterConfig.xml, which Water Mod reads
            //   out of this mod's folder with no API involved at all;
            //
            //   the BURNING comes from LavaHeat, which needs the API handshake.
            //
            // So "lava is there but does not hurt" is a real and reachable
            // state, and it is exactly what a player would report as "the lava
            // is broken".
            {
                WaterApi water = _getWater != null ? _getWater() : null;
                Reply(sender, "WATER    : " + (water == null
                              ? "not initialised"
                              : water.Status()));

                LavaHeat lava = _getLava != null ? _getLava() : null;
                if (c != null && !c.LavaDamage)
                {
                    Reply(sender, "LAVA     : damage disabled in config. The lava is still " +
                                  "there and still looks the same; it just cannot hurt " +
                                  "anybody.");
                }
                else if (lava == null)
                {
                    Reply(sender, "LAVA     : not initialised");
                }
                else if (water == null || !water.IsReady)
                {
                    Reply(sender, "LAVA     : waiting on Water Mod. Without it there is no " +
                                  "lava surface to burn anybody, which is normal if you do " +
                                  "not run that mod.");
                }
                else
                {
                    Reply(sender, "LAVA     : " + lava.LavaPlanetCount + " world(s) with a " +
                                  "live lava surface, multiplier " +
                                  (c != null ? c.LavaDamageMultiplier : 1f).ToString("0.0#") +
                                  ". " + lava.CharacterHits + " burn(s), " +
                                  lava.BlockHits + " block(s) damaged this session.");
                }
            }

            // Dangerous Decompression. Detected by workshop id because it
            // publishes no API at all -- no mod message, no method table.
            // Reported because it changes how a breach behaves on these
            // worlds, and because the lava case below is the sort of thing
            // that gets filed as a bug against whichever mod the player
            // happens to blame.
            if (ModCompat.Scanned &&
                ModCompat.HasWorkshopMod(ModCompat.DangerousDecompressionWorkshopId))
            {
                Reply(sender, "DECOMPRESS: Dangerous Decompression is installed. It works on " +
                              "these worlds already -- it reads each planet's own atmosphere, " +
                              "and the Water Mod's pressure inside a sea.");
                Reply(sender, "            In LAVA it reads water-like pressure: that pressure " +
                              "scales on the liquid's material density, and our lava carries " +
                              "its density through buoyancy instead. A breach under lava is " +
                              "gentler than it looks. Nothing is broken.");
            }

            // -- the config asks for more systems than the world has -----------
            //
            // The single most confusing thing an operator can do to themselves,
            // because nothing is broken and nothing says anything: generation
            // settings are applied when a system is generated, the layout is
            // persisted, and a later edit changes nothing until a reseed.
            {
                SystemLayout doctorLayout = _getLayout != null ? _getLayout() : null;
                if (c != null && doctorLayout != null && c.SystemCount > doctorLayout.SystemCount)
                    Reply(sender, "SYSTEMS  : the config asks for " + c.SystemCount +
                                  " and this world has " + doctorLayout.SystemCount +
                                  ". Nothing is wrong: generation settings apply when a system " +
                                  "is MADE, and this one was made before the change. " +
                                  "/procsys reseed rebuilds it with all " + c.SystemCount +
                                  ". Everything else you change works the same way.");
            }

            if (c != null && c.SingularityEnabled)
                Reply(sender, "BLACKHOLE: " + (c.SingularityAvailable
                              ? "'" + c.SingularitySubtypeResolved + "' available"
                              : "no black hole generator found -- Singularity systems " +
                                "will not roll"));

            // -- a singularity that is already here, under overridden gravity --
            //
            // The load-time check stops NEW singularity systems rolling while a
            // falloff override is installed, but a world that already has one
            // keeps it: the layout is persisted and this mod does not delete
            // bodies behind a player's back. Someone in that position is
            // exactly the person running doctor, having just been dragged off a
            // moon, so this says what happened and what the two ways out are.
            if (c != null && ModCompat.HasWorkshopMod(ModCompat.RealOrbitsWorkshopId) &&
                LayoutHasSingularity())
            {
                Reply(sender, "BLACKHOLE: this system already contains one, and Real Orbits " +
                              "is installed. It overrides every planet's gravity falloff to " +
                              "inverse square, and the clearance around a black hole was " +
                              "worked out from the falloff its own definition declares -- so " +
                              "worlds near it sit in far more gravity than intended, and " +
                              "ships are pulled off moons. New singularity systems are held " +
                              "back while Real Orbits is on; this one predates that. " +
                              "/procsys reseed replaces the system without one, or remove " +
                              "Real Orbits to get the physics the clearance assumes.");
            }

            // -- another mod has changed the physics the spacing assumes ------
            // (LayoutHasSingularity is below, next to the other doctor helpers)
            //
            // Last of the compatibility lines because it is the one somebody
            // reads after noticing something odd rather than before. It only
            // appears when the combination that causes it is actually present.
            string gravityAdvice;
            if (Session.GravityOverrideAdvice(c, out gravityAdvice))
                Reply(sender, "GRAVITY  : " + gravityAdvice);

            // -- config --------------------------------------------------------
            if (ConfigIO.RepairedFields != null && ConfigIO.RepairedFields.Length > 0)
                Reply(sender, "CONFIG   : " + ConfigIO.RepairedFields.Length +
                              " setting(s) added by a mod update this load. /procsys config");

            // The file this edition actually reads, named. Both editions log
            // under the same tag and read differently named files, so "I edited
            // the config and nothing changed" is usually "you edited the other
            // edition's file" -- and nothing in the game said which was which.
            // Which build is actually running. On a dedicated server this is
            // the difference between "the setting is broken" and "the server is
            // running last month's copy", and they look identical otherwise.
            Reply(sender, "BUILD    : " + ConfigIO.EditionName + " edition, build " +
                          Session.Build + ". If this is not the build you published, the " +
                          "server is running a cached copy and nothing you change will apply.");

            Reply(sender, "CONFIG   : this edition reads " + ConfigIO.ConfigFileName +
                          " in the save's Storage folder. A file with any other name is not " +
                          "this mod's, whatever it contains.");

            // Not a hint but a finding: the other edition's file is really
            // there, so somebody has probably been editing it and wondering why
            // nothing happens.
            if (ConfigIO.OtherEditionConfigPresent())
                Reply(sender, "CONFIG   : WRONG FILE PRESENT. " + ConfigIO.OtherEditionFileName +
                              " is in this world's storage too and this edition ignores it. " +
                              "If you have been editing that one, none of it has ever applied " +
                              "and reseed will not help. Edit " + ConfigIO.ConfigFileName + ".");

            Reply(sender, "Anything above that reads wrong has a matching [ProcSys] line in " +
                          "SpaceEngineers.log with the detail.");
        }

        /// <summary>
        /// Is there a black hole in the system as it stands?
        ///
        /// The layout, not the config: the question is what this world already
        /// has, which is a different question from whether a new one would be
        /// allowed to roll.
        /// </summary>
        private bool LayoutHasSingularity()
        {
            SystemLayout layout = _getLayout != null ? _getLayout() : null;
            if (layout == null || layout.Planets == null) return false;

            foreach (var p in layout.Planets)
                if (p != null && p.IsExotic) return true;

            return false;
        }

        /// <summary>Noun for a body in a sentence.</summary>
        private static string BodyNoun(PlanetSpec p)
        {
            if (p == null) return "body";
            if (p.IsExotic) return "singularity";
            return p.IsMoon ? "moon" : "planet";
        }

        // ===================================================================
        //  Helpers
        // ===================================================================

        /// <summary>
        /// Send one line to one player, from outside this class. Same path as
        /// a command reply -- HUD locally, over the network to a remote client.
        /// </summary>
        public void SendTo(ulong steamId, string message)
        {
            if (_disposed) return;
            Reply(steamId, message);
        }

        /// <summary>
        /// EVERY line this mod says to a player, and the ONE place it is
        /// written down.
        ///
        /// WHY THE LOGGING IS HERE AND NOT IN THE COMMANDS
        ///
        /// It was in neither, and that was a quiet, recurring defect. Command
        /// output went to the chat window and nowhere else, so the answer to
        /// "what did the mod say when you ran that" could only leave a
        /// player's machine by being retyped or photographed. /procsys doctor
        /// is the sharp end of it: a command whose entire purpose is to be run
        /// when something looks wrong and the result sent to somebody who can
        /// read it, producing twenty-two lines that no log ever contained.
        ///
        /// Putting it in the commands would have fixed the commands that
        /// existed on the day it was noticed. Putting it in the funnel fixes
        /// the ones nobody has written yet, which is the only version of this
        /// that stays fixed. regress/CommandLog.cs fails if a command ever
        /// reaches a player any other way.
        ///
        /// BOTH SIDES LOG. On a dedicated server this line lands in the
        /// server owner's log as it is sent, and in the player's own log as it
        /// arrives -- see Net. Either log alone is enough to answer the
        /// question, which matters because they are rarely both available.
        /// </summary>
        /// <summary>
        /// /procsys holo -- put the system map in the air above the block you are
        /// looking at, or take it away again.
        ///
        /// Everything this touches is client-side and session-scoped: no entity, no
        /// network message, nothing written to the save. See HoloTable for why.
        /// </summary>
        private void CmdHolo(ulong sender, string[] parts)
        {
            string arg = parts.Length > 1 ? parts[1].ToLowerInvariant() : "";

            if (arg == "off" || arg == "clear")
            {
                int n = HoloTable.Count;
                HoloTable.Clear();
                Reply(sender, n == 0 ? "no holo tables were lit" : n + " holo table(s) switched off");
                return;
            }

            if (arg == "size" || arg == "height" || arg == "moons" || arg == "orbits")
            {
                string val = parts.Length > 2 ? parts[2].ToLowerInvariant() : "";
                float f;
                switch (arg)
                {
                    case "size":
                        if (!float.TryParse(val, System.Globalization.NumberStyles.Float,
                                            System.Globalization.CultureInfo.InvariantCulture, out f))
                        { Reply(sender, "usage: /procsys holo size <metres across, 0.5 to 12>"); return; }
                        HoloTable.Diameter = MathHelper.Clamp(f, 0.5f, 12f);
                        Reply(sender, "holo map is " + HoloTable.Diameter + " m across");
                        return;
                    case "height":
                        if (!float.TryParse(val, System.Globalization.NumberStyles.Float,
                                            System.Globalization.CultureInfo.InvariantCulture, out f))
                        { Reply(sender, "usage: /procsys holo height <metres above the block, 0 to 6>"); return; }
                        HoloTable.Height = MathHelper.Clamp(f, 0f, 6f);
                        Reply(sender, "holo map floats " + HoloTable.Height + " m above the block");
                        return;
                    case "moons":
                        HoloTable.ShowMoons = !(val == "off" || val == "false" || val == "0");
                        Reply(sender, "moons " + (HoloTable.ShowMoons ? "shown" : "hidden"));
                        return;
                    default:
                        HoloTable.ShowOrbits = !(val == "off" || val == "false" || val == "0");
                        Reply(sender, "orbit rings " + (HoloTable.ShowOrbits ? "shown" : "hidden"));
                        return;
                }
            }

            var block = HoloTable.Aimed();
            if (block == null)
            {
                Reply(sender, "look at a block within about twelve metres and run /procsys holo again. " +
                              "Any block will do -- a projector looks the part, but a slab of armour works. " +
                              "/procsys holo off clears them all.");
                return;
            }

            bool on = HoloTable.Toggle(block.EntityId);
            string what = block.DisplayNameText;
            if (string.IsNullOrEmpty(what)) what = block.BlockDefinition.SubtypeName;
            Reply(sender, on
                ? "holo map lit above " + what + ". It is yours alone -- nothing is saved and nobody else sees it. " +
                  "/procsys holo size 4, holo height 1.5, holo moons off, holo orbits off, holo off."
                : "holo map above " + what + " switched off");
        }

        private void Reply(ulong steamId, string message)
        {
            Log.Info("reply -> " + steamId + " | " + message);

            try
            {
                // If this is the local server player, show in HUD.
                if (steamId == MyAPIGateway.Multiplayer.MyId)
                {
                    MyAPIGateway.Utilities.ShowMessage("ProcSys", message);
                    return;
                }

                // Otherwise send back over the net channel.
                Net.SendReply(steamId, message);
            }
            catch (Exception ex)
            {
                Log.Error("Reply failed to " + steamId, ex);
            }
        }

        private long GetIdentityId(ulong steamId)
        {
            var players = new List<IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(players, p => p.SteamUserId == steamId);
            return players.Count > 0 ? players[0].IdentityId : 0L;
        }

        private static string PadRight(string s, int len)
        {
            if (s == null) s = "";
            return s.Length >= len ? s : s + new string(' ', len - s.Length);
        }
    }
}
