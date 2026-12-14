using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage.Game.Components;
using Sandbox.Game.EntityComponents;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;
using VRage.Game.Components;
using IMyTerminalBlock = Sandbox.ModAPI.IMyTerminalBlock;

namespace ProceduralSystems
{
    /// <summary>
    /// The system map, projected out of the Console Block.
    ///
    /// ===================================================================
    ///  WHY THIS BLOCK AND NOT ANY BLOCK
    /// ===================================================================
    ///
    /// HoloTable was written to draw the map above whatever block you aimed at,
    /// because the game has no holographic table and the assumption was that a
    /// chart table had to be built out of something.
    ///
    /// It does have one. Read out of the game's own definitions:
    ///
    ///     CubeBlocks_DecorativePack.sbc
    ///     &lt;Definition xsi:type="MyObjectBuilder_ProjectorDefinition"&gt;
    ///       &lt;TypeId&gt;Projector&lt;/TypeId&gt;
    ///       &lt;SubtypeId&gt;LargeBlockConsole&lt;/SubtypeId&gt;
    ///       &lt;ScreenArea Name="CockpitScreen_01"
    ///                   DisplayName="DisplayName_Screen_ProjectionArea" ... /&gt;
    ///
    /// The Console Block is a PROJECTOR with a screen area the game itself calls
    /// a projection area. It is the block that already means "something is
    /// displayed above me", it already has the emitter look, and a player who
    /// builds one is already expecting a hologram over it.
    ///
    /// Three things follow, and all three are better than aiming at a slab of
    /// armour:
    ///
    ///   IT IS A BLOCK SETTING, NOT A CHAT COMMAND. Being a terminal block, it
    ///   gets a checkbox in the K menu, next to the block's own controls, where
    ///   somebody will find it without being told it exists.
    ///
    ///   IT IS PER BLOCK AND IT PERSISTS. The flag lives in the block's own mod
    ///   storage, so it survives a relog and travels with the grid. HoloTable
    ///   deliberately saved nothing, and that was right for "any block you happen
    ///   to aim at" and is wrong for a console somebody deliberately built and
    ///   switched on. A projector that forgets it is projecting is a bug.
    ///
    ///   THE ANCHOR IS KNOWN. A 1x1x1 large block is 2.5 m, so the top face is
    ///   1.25 m above the centre and the projection sits just clear of it. No
    ///   guessing where a hologram should float above an arbitrary shape.
    ///
    /// The chat command still works on any block. This is added beside it, not
    /// instead of it: somebody who has already built a table out of a beam block
    /// does not lose it.
    ///
    /// ===================================================================
    ///  WHAT IS STILL CLIENT SIDE
    /// ===================================================================
    ///
    /// The drawing. The billboards are drawn on the machine looking at them and
    /// nowhere else, exactly as before. What is now shared is the one bit saying
    /// whether this console is switched on, because that is a property of the
    /// grid rather than of a viewer.
    /// </summary>
    public static class ConsoleMap
    {
        /// <summary>
        /// The Console Block, by subtype. Verified against the shipped
        /// CubeBlocks_DecorativePack.sbc rather than assumed: it is a
        /// MyObjectBuilder_ProjectorDefinition with TypeId Projector.
        /// </summary>
        public static string ConsoleSubtype { get { return HoloTable.ConsoleSubtype; } }

        /// <summary>
        /// Where the per-block flag lives. A fixed GUID, and it is a save format:
        /// changing it makes every console that is already switched on forget.
        /// </summary>
        private static readonly Guid StorageKey =
            new Guid("7f3a1c62-9d48-4b17-9a5e-2c6b0d4e81f3");

        /// <summary>
        /// How far above the block centre the projection sits. A 1x1x1 large
        /// block is 2.5 m, so 1.25 is exactly the top face and this clears it.
        /// The /procsys holo height knob is added on top of this.
        /// </summary>
        public static float ConsoleHeight { get { return HoloTable.ConsoleLift; } }

        private const string Prefix = "ProcSys_Console_";

        private static bool _registered;
        private static bool _broken;
        private static bool _subscribed;
        private static IMyTerminalControlCheckbox _toggle;

        // ===================================================================
        //  Recognition
        // ===================================================================

        public static bool IsConsole(IMyCubeBlock block)
        {
            if (block == null) return false;
            try
            {
                // Subtype AND the projector interface. The subtype alone would
                // match a reupload that shares the name but is a different block,
                // and the interface alone matches every projector in the game.
                if (!(block is IMyProjector)) return false;
                return string.Equals(block.BlockDefinition.SubtypeName, ConsoleSubtype,
                                     StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        /// <summary>
        /// Validate a network-supplied entity id on the server. A client-side
        /// terminal selection is not proof that the id in a packet names a
        /// live Console Block.
        /// </summary>
        public static bool IsConsoleEntity(long entityId, ulong senderSteamId)
        {
            if (entityId == 0) return false;
            try
            {
                IMyEntity entity = MyAPIGateway.Entities.GetEntityById(entityId);
                IMyTerminalBlock block = entity as IMyTerminalBlock;
                if (block == null || !IsConsole(block)) return false;

                var players = new List<IMyPlayer>();
                MyAPIGateway.Players.GetPlayers(players);
                for (int i = 0; i < players.Count; i++)
                {
                    IMyPlayer player = players[i];
                    if (player == null || player.SteamUserId != senderSteamId ||
                        player.IdentityId == 0) continue;
                    return block.HasPlayerAccess(player.IdentityId);
                }
                return false;
            }
            catch { return false; }
        }

        // ===================================================================
        //  The per-block flag
        // ===================================================================

        public static bool Enabled(IMyEntity block)
        {
            try
            {
                if (block == null || block.Storage == null) return false;
                string raw;
                if (!block.Storage.TryGetValue(StorageKey, out raw)) return false;
                return raw == "1";
            }
            catch { return false; }
        }

        /// <summary>
        /// What the checkbox calls. This does NOT write the flag: it asks the
        /// server to, and the server tells everybody, including whoever asked.
        ///
        /// Writing here instead would look right on the machine that clicked and
        /// be wrong everywhere else -- a run-time change to mod storage does not
        /// replicate, so the server would never learn of it, the world would
        /// save without it, and the hologram would be gone after a relog.
        /// </summary>
        public static void SetEnabled(IMyEntity block, bool on)
        {
            try
            {
                if (block == null) return;
                Net.SendConsoleMap(block.EntityId, on);
            }
            catch (Exception ex) { Log.Error("ConsoleMap.SetEnabled", ex); }
        }

        /// <summary>
        /// What actually writes the flag, on every machine that has the block,
        /// once the server has said so. Hooked to Net.ConsoleMapApply.
        ///
        /// The write on a client is a local cache so the tick reads back right
        /// and the hologram lights; the copy that is saved is the server's.
        /// </summary>
        public static void Apply(long entityId, bool on)
        {
            try
            {
                IMyEntity ent = MyAPIGateway.Entities.GetEntityById(entityId);
                if (ent != null)
                {
                    if (ent.Storage == null) ent.Storage = new MyModStorageComponent();
                    ent.Storage[StorageKey] = on ? "1" : "0";
                }

                // Lit even when the entity has not streamed in here: the id is
                // all HoloTable needs, and a console can be switched on from
                // across the system. If it never arrives, nothing is drawn.
                HoloTable.Set(entityId, on);
            }
            catch (Exception ex) { Log.Error("ConsoleMap.Apply", ex); }
        }

        // ===================================================================
        //  Terminal control
        // ===================================================================

        /// <summary>
        /// CustomControlGetter, for the reason MapTerminalControls sets out at
        /// length: AddControl reaches every block of the type across every mod
        /// and has taken other people's buttons away before. This offers the
        /// checkbox per block, only on ours, and detaches cleanly.
        /// </summary>
        public static void Register()
        {
            if (_registered || _broken) return;
            try
            {
                Build();
                MyAPIGateway.TerminalControls.CustomControlGetter += OnControlGetter;
                _registered = true;

                // Consoles that were already switched on when the world was saved.
                // Their flag is in their own storage, so it is simply read back.
                AdoptExisting();

                // AdoptExisting only sees what has streamed in by now, which on a
                // client is very little: registration happens on the first frame
                // the terminal API is up, and grids arrive for minutes after that.
                // Without this subscription a saved-on console two hundred metres
                // away would stay dark until the player switched it off and on.
                MyAPIGateway.Entities.OnEntityAdd += Adopt;
                _subscribed = true;
            }
            catch (Exception ex)
            {
                _broken = true;
                Log.Error("ConsoleMap: could not register the console control. " +
                          "The chat command still works.", ex);
            }
        }

        public static void Unregister()
        {
            if (_subscribed)
            {
                // Detached even when registration failed half way: the handler
                // belongs to the process, not the session, and one left attached
                // is still attached in the next world.
                try { MyAPIGateway.Entities.OnEntityAdd -= Adopt; }
                catch { }
                _subscribed = false;
            }

            // Cleared unconditionally. A static left pointing at the last
            // world's code is the same class of leak as a live handler.
            Net.ConsoleMapApply = null;
            Net.ConsoleMapValidate = null;
            if (!_registered) return;
            try { MyAPIGateway.TerminalControls.CustomControlGetter -= OnControlGetter; }
            catch { }
            _registered = false;
        }

        private static void Build()
        {
            _toggle = MyAPIGateway.TerminalControls
                .CreateControl<IMyTerminalControlCheckbox, IMyProjector>(Prefix + "map");
            _toggle.Title = MyStringIdShim("Show the system map");
            _toggle.Tooltip = MyStringIdShim(
                "Project this world's system above the console: the star, the planets " +
                "and moons, the orbit rings and the belts.\n\n" +
                "Body sizes are not to scale and inclination is flattened, so the disc " +
                "reads as a disc. Drawn on each player's own screen; a player without " +
                "the mod sees nothing.");
            _toggle.OnText = MyStringIdShim("On");
            _toggle.OffText = MyStringIdShim("Off");
            _toggle.SupportsMultipleBlocks = true;
            _toggle.Visible = b => IsConsole(b);
            _toggle.Enabled = b => IsConsole(b);
            _toggle.Getter = b => Enabled(b);
            _toggle.Setter = (b, v) => SetEnabled(b, v);
        }

        /// <summary>
        /// The terminal control properties want a VRage.Utils.MyStringId, and the
        /// whole file reads better with the strings inline. One place to change
        /// if the API ever wants something else.
        /// </summary>
        private static VRage.Utils.MyStringId MyStringIdShim(string s)
        {
            return VRage.Utils.MyStringId.GetOrCompute(s);
        }

        private static void OnControlGetter(IMyTerminalBlock block, List<IMyTerminalControl> controls)
        {
            try
            {
                if (_toggle == null || !IsConsole(block)) return;
                controls.Add(_toggle);
            }
            catch (Exception ex)
            {
                // Never let a control getter throw: the game is building somebody's
                // terminal when it calls this, and an exception here takes the whole
                // panel down, including blocks that have nothing to do with us.
                _broken = true;
                Log.Error("ConsoleMap.OnControlGetter", ex);
            }
        }

        // ===================================================================
        //  Adoption
        // ===================================================================

        /// <summary>
        /// Every console already in the world that is switched on. Run once at
        /// start; new ones arrive through Adopt.
        /// </summary>
        private static void AdoptExisting()
        {
            try
            {
                var ents = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(ents, e => e is IMyCubeGrid);
                foreach (var e in ents)
                {
                    var grid = e as IMyCubeGrid;
                    if (grid == null) continue;
                    ScanGrid(grid);
                }
            }
            catch (Exception ex) { Log.Error("ConsoleMap.AdoptExisting", ex); }
        }

        private static void ScanGrid(IMyCubeGrid grid)
        {
            try
            {
                var slims = new List<IMySlimBlock>();
                grid.GetBlocks(slims, s => s != null && s.FatBlock != null && IsConsole(s.FatBlock));
                for (int i = 0; i < slims.Count; i++)
                {
                    var fat = slims[i].FatBlock;
                    if (Enabled(fat)) HoloTable.Set(fat.EntityId, true);
                }
            }
            catch (Exception ex) { Log.Error("ConsoleMap.ScanGrid", ex); }
        }

        /// <summary>
        /// A grid that arrived after start: streamed in, pasted, or welded up.
        /// Cheap enough to call per grid because it only looks at console blocks.
        /// </summary>
        public static void Adopt(IMyEntity entity)
        {
            if (_broken) return;
            var grid = entity as IMyCubeGrid;
            if (grid != null) { ScanGrid(grid); return; }

            var block = entity as IMyCubeBlock;
            if (block != null && IsConsole(block) && Enabled(block))
                HoloTable.Set(block.EntityId, true);
        }

        // ===================================================================
        //  Reporting
        // ===================================================================

        public static string Status()
        {
            return "Console map: " +
                   (_broken ? "FAILED, chat command only"
                            : _registered ? "checkbox registered on the Console Block"
                                          : "not registered");
        }
    }

    /// <summary>
    /// Registers the console checkbox, the same way MapTerminalControls does and
    /// for the same reasons: the terminal API belongs to the process rather than
    /// the session, so it has to be attached once it is up and detached when the
    /// world unloads, or the handler is still subscribed in the next world.
    ///
    /// Its own component rather than a call out of Session, because nothing
    /// outside Integration/ reaches into Integration/ -- the offline harness
    /// compiles the top level without this folder, and a call from Session would
    /// break that build without telling anyone why.
    /// </summary>
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class ConsoleMapComponent : MySessionComponentBase
    {
        private bool _done;

        public override void UpdateAfterSimulation()
        {
            if (_done) return;
            if (MyAPIGateway.Session == null) return;
            bool dedicated = MyAPIGateway.Utilities != null && MyAPIGateway.Utilities.IsDedicated;
            if (!dedicated && MyAPIGateway.TerminalControls == null) return;
            _done = true;

            // BEFORE the dedicated-server return, because a dedicated server is
            // exactly the machine that has to write the flag: it owns the save.
            // It draws nothing and shows no checkbox, but if this hook were not
            // set there, a tick would be relayed to the other clients and then
            // lost on the next reload.
            Net.ConsoleMapApply = ConsoleMap.Apply;
            Net.ConsoleMapValidate = ConsoleMap.IsConsoleEntity;

            // A dedicated server has no terminal to put a checkbox in and no
            // camera to draw a hologram for.
            if (dedicated) return;

            ConsoleMap.Register();
        }

        protected override void UnloadData()
        {
            // Cleared here rather than only in Unregister, which a dedicated
            // server never calls because it never registered.
            Net.ConsoleMapApply = null;
            Net.ConsoleMapValidate = null;
            ConsoleMap.Unregister();
        }
    }
}
