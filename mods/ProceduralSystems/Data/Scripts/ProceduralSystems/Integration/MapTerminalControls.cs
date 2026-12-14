using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.GUI.TextPanel;
using VRage.Utils;

using IMyTerminalBlock = Sandbox.ModAPI.IMyTerminalBlock;
using IMyTextSurfaceProvider = Sandbox.ModAPI.Ingame.IMyTextSurfaceProvider;
using IngameTextSurface = Sandbox.ModAPI.Ingame.IMyTextSurface;

namespace ProceduralSystems
{
    /// <summary>
    /// The map's settings, as real controls in the block's terminal.
    ///
    /// WHAT THIS REPLACES, AND WHAT IT DOES NOT
    ///
    /// Until now the only way to aim a map screen was to type into Custom Data:
    ///
    ///     ProcSysMap
    ///     Body=Kepler II
    ///     Cycle=off
    ///
    /// That still works, and it still has to, because it is what a player with
    /// a blueprint or a server admin with a script can set. What this adds is a
    /// dropdown, two checkboxes, a slider and a button on the block itself, for
    /// the large majority of players who were never going to read the manual to
    /// find out that the text box did anything.
    ///
    /// THE CONTROLS ARE A FRONT END ON THAT TEXT. Every getter parses the
    /// block's Custom Data and every setter rewrites one key in it, through
    /// MapOptionsWriter. There is no second copy of these settings anywhere, so
    /// there is nothing to sync, nothing new to persist, and no way for the
    /// checkbox and the text to disagree. See MapOptionsWriter for the full
    /// argument.
    ///
    /// NO DEPENDENCIES, AS EVERYWHERE ELSE
    ///
    /// Sandbox.ModAPI and Sandbox.ModAPI.Interfaces.Terminal are both
    /// whitelisted for mods at NAMESPACE level -- verified by reading
    /// AllowSandboxNamespaces out of SpaceEngineers.Game.dll rather than by
    /// assuming it. This is the game's own terminal API. Nothing is bundled and
    /// no other mod is required.
    ///
    ///
    /// WHY CustomControlGetter AND NOT AddControl. READ THIS BEFORE CHANGING IT.
    /// =======================================================================
    ///
    /// These controls belong on any block that can host a text surface: an LCD,
    /// a cockpit, a console, a control seat, a button panel, and whatever Keen
    /// adds next. Naming those types one by one would silently miss the next
    /// one, so the obvious move is to register once against IMyTerminalBlock,
    /// the base of every terminal block in the game, and hide them everywhere
    /// else with a Visible predicate.
    ///
    /// THAT IS WHAT THIS FILE USED TO DO, AND IT IS NOT SAFE.
    ///
    /// MyAPIGateway.TerminalControls.AddControl&lt;IMyTerminalBlock&gt; appends to
    /// the control list that MyTerminalControlFactory keeps for that type, and
    /// every derived block type inherits it through AddBaseClass when its own
    /// list is first built. So nine controls registered that way become part of
    /// the shared inheritance chain behind EVERY block's control panel in the
    /// world, forever, on every client. Everything then rests on Visible being
    /// honoured for all nine on all of them, and on none of our delegates ever
    /// throwing while the game is midway through building somebody else's
    /// panel. A subscriber reported K-menu buttons going missing, and whether
    /// or not this was the cause, this is the only mechanism in the whole mod
    /// that could have been.
    ///
    /// CustomControlGetter has no such reach. The game raises it while building
    /// the panel for ONE block, hands us that panel's list, and takes back
    /// whatever we appended. Decline the block and we have contributed nothing:
    /// no entry in any cached list, no delegate the game will ever call again,
    /// no way to affect a panel we were not invited into. The Visible predicate
    /// below is kept as a second lock on the same door, not as the door.
    ///
    /// The cost is one predicate call per block whose terminal is opened, which
    /// is a thing that happens when a human clicks, not per frame.
    ///
    /// EVERY DELEGATE HERE CATCHES ITS OWN EXCEPTIONS for the same reason. A
    /// getter, an Enabled test or a slider Writer that throws does not throw in
    /// our code, it throws inside the game's panel builder, and what the player
    /// sees is a control panel that came out wrong. There is no version of this
    /// mod's map settings that is worth a broken terminal, so all of them fail
    /// to a harmless default and say so once.
    ///
    /// PER BLOCK, NOT PER SURFACE
    ///
    /// Custom Data belongs to the block, so a cockpit with four screens all
    /// running the map shares one set of settings across them. That is exactly
    /// what the text box already did before these controls existed; it is not a
    /// new limitation, and matching it is the whole point.
    /// </summary>
    public static class MapTerminalControls
    {
        /// <summary>
        /// Must match the id in SystemMapScript's MyTextSurfaceScript
        /// attribute. The vanilla edition rewrites both together.
        /// </summary>
        public const string ScriptId = "ProcSys_SystemMap";

        private const string Prefix = "ProcSysMap_";

        private static bool _created;
        private static bool _attached;
        private static bool _moaned;
        private static readonly List<IMyTerminalControl> _controls = new List<IMyTerminalControl>();

        /// <summary>How many controls this mod offers. For the regression test.</summary>
        public static int Count { get { return _controls.Count; } }

        /// <summary>
        /// Zoom choices, in metres per pixel. 0 means "fit the whole system",
        /// which is what the map does on its own.
        ///
        /// Fixed numbers rather than multiples of the current fit, because the
        /// value is written into Custom Data and has to keep meaning the same
        /// thing after a reseed puts a differently sized system around it.
        /// </summary>
        private static readonly double[] ZoomSteps =
        {
            0.0, 25000.0, 50000.0, 100000.0, 200000.0, 400000.0
        };

        private static readonly string[] ZoomLabels =
        {
            "Fit to system", "25 km / pixel", "50 km / pixel",
            "100 km / pixel", "200 km / pixel", "400 km / pixel"
        };

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------

        public static void Create()
        {
            if (_created) return;
            _created = true;

            try
            {
                AddSeparator();
                AddLabel();
                AddBodyCombo();
                AddCycleCheckbox();
                AddFactionCheckbox();
                AddOthersCheckbox();
                AddZoomCombo();
                AddDensitySlider();
                AddResetButton();

                Log.Info("Map terminal controls built (" + _controls.Count + " controls). " +
                         "They are offered per block through CustomControlGetter and are " +
                         "not registered against any block type.");
            }
            catch (Exception ex)
            {
                // A failure here costs the GUI and nothing else: Custom Data
                // still configures every one of these settings.
                Log.Info("Map terminal controls failed to build: " + ex.Message +
                         ". Custom Data still works; see the manual, section 22.");
            }
        }

        public static void Attach()
        {
            if (_attached) return;
            try
            {
                MyAPIGateway.TerminalControls.CustomControlGetter += OnControlGetter;
                _attached = true;
            }
            catch (Exception ex)
            {
                Log.Info("Map terminal controls could not attach: " + ex.Message +
                         ". Custom Data still works.");
            }
        }

        /// <summary>
        /// MUST run on unload. MyAPIGateway.TerminalControls outlives a single
        /// session, so a handler left subscribed is still subscribed in the
        /// next world the player loads, pointing at a component that is gone.
        /// </summary>
        public static void Detach()
        {
            if (!_attached) return;
            try { MyAPIGateway.TerminalControls.CustomControlGetter -= OnControlGetter; }
            catch (Exception) { }
            _attached = false;
        }

        /// <summary>
        /// The one place these controls ever reach a terminal.
        ///
        /// Note the order of the two guards: the try wraps IsMapBlock as well,
        /// because this method is called by the game for every block whose
        /// panel is opened and an exception escaping here is an exception
        /// inside the panel builder.
        /// </summary>
        private static void OnControlGetter(IMyTerminalBlock block, List<IMyTerminalControl> controls)
        {
            try
            {
                if (block == null || controls == null) return;
                if (!IsMapBlock(block)) return;

                for (int i = 0; i < _controls.Count; i++)
                    controls.Add(_controls[i]);
            }
            catch (Exception ex)
            {
                Moan("offering the map controls", ex);
            }
        }

        /// <summary>
        /// Log a delegate failure ONCE. These run on every panel build and
        /// some of them every frame the panel is open; a per-call log line
        /// would turn a cosmetic fault into a gigabyte of log.
        /// </summary>
        private static void Moan(string what, Exception ex)
        {
            if (_moaned) return;
            _moaned = true;
            Log.Info("Map terminal controls: " + what + " failed once and was contained " +
                     "so the block's control panel still builds. Custom Data still " +
                     "configures every one of these settings. " + ex.Message);
        }

        // ------------------------------------------------------------------
        //  Visibility: only on a block actually running the map
        // ------------------------------------------------------------------

        private static bool IsMapBlock(IMyTerminalBlock block)
        {
            try
            {
                var provider = block as IMyTextSurfaceProvider;
                if (provider == null) return false;

                int count = provider.SurfaceCount;
                for (int i = 0; i < count; i++)
                {
                    IngameTextSurface surface = provider.GetSurface(i);
                    if (surface == null) continue;
                    if (surface.ContentType != ContentType.SCRIPT) continue;
                    if (string.Equals(surface.Script, ScriptId, StringComparison.Ordinal))
                        return true;
                }
            }
            catch
            {
                // A block that throws on being asked is not one of ours.
            }
            return false;
        }

        // ------------------------------------------------------------------
        //  Reading and writing, always through the block's Custom Data
        // ------------------------------------------------------------------

        // A ONE-ENTRY PARSE CACHE, and it earns its keep.
        //
        // Every getter here parses the block's Custom Data, and the terminal
        // calls all of them -- plus the slider's Writer -- on every frame the
        // panel is open. That is six full string splits per frame on text a
        // player can make arbitrarily long, to answer six questions that have
        // not changed since the last frame.
        //
        // The surface script already refuses to do this: it reads Custom Data
        // about twice a second rather than six times, for exactly this reason.
        // The terminal cannot be throttled the same way because the getters
        // are called when the game decides, so the parse is cached instead.
        //
        // Keyed on the block AND the text, so it cannot go stale: a setter
        // that rewrites Custom Data changes the text, which misses the cache.
        private static long _cachedId;
        private static string _cachedData;
        private static MapOptions _cachedOptions;

        private static MapOptions Read(IMyTerminalBlock block)
        {
            if (block == null) return new MapOptions();

            string data = block.CustomData;
            if (_cachedOptions != null && _cachedId == block.EntityId &&
                string.Equals(_cachedData, data, StringComparison.Ordinal))
                return _cachedOptions;

            MapOptions parsed = MapOptions.Parse(data);
            _cachedId = block.EntityId;
            _cachedData = data;
            _cachedOptions = parsed;
            return parsed;
        }

        private static void Write(IMyTerminalBlock block, string key, string value)
        {
            if (block == null) return;
            block.CustomData = MapOptionsWriter.Set(block.CustomData, key, value);
        }

        private static SystemLayout Layout()
        {
            return SystemMapData.Layout;
        }

        // ------------------------------------------------------------------
        //  The controls
        // ------------------------------------------------------------------

        private static void AddSeparator()
        {
            var c = MyAPIGateway.TerminalControls
                .CreateControl<IMyTerminalControlSeparator, IMyTerminalBlock>(Prefix + "sep");
            c.Visible = IsMapBlock;
            Register(c);
        }

        private static void AddLabel()
        {
            var c = MyAPIGateway.TerminalControls
                .CreateControl<IMyTerminalControlLabel, IMyTerminalBlock>(Prefix + "label");
            c.Label = MyStringId.GetOrCompute("System Map");
            c.Visible = IsMapBlock;
            Register(c);
        }

        private static void AddBodyCombo()
        {
            var c = MyAPIGateway.TerminalControls
                .CreateControl<IMyTerminalControlCombobox, IMyTerminalBlock>(Prefix + "body");

            c.Title = MyStringId.GetOrCompute("Body");
            c.Tooltip = MyStringId.GetOrCompute(
                "Which body to hold in the info panel.\n" +
                "Auto steps through them on a timer.");
            c.Visible = IsMapBlock;

            c.ComboBoxContent = list =>
            {
                try
                {
                    if (list == null) return;

                    list.Add(new VRage.ModAPI.MyTerminalControlComboBoxItem
                    {
                        Key = 0,
                        Value = MyStringId.GetOrCompute("Auto (step through all)")
                    });

                    SystemLayout layout = Layout();
                    if (layout == null || layout.Planets == null) return;

                    for (int i = 0; i < layout.Planets.Count; i++)
                    {
                        PlanetSpec p = layout.Planets[i];
                        if (p == null || string.IsNullOrEmpty(p.Name)) continue;
                        list.Add(new VRage.ModAPI.MyTerminalControlComboBoxItem
                        {
                            Key = i + 1,
                            Value = MyStringId.GetOrCompute(p.Name)
                        });
                    }
                }
                catch (Exception ex) { Moan("filling the body list", ex); }
            };

            c.Getter = block =>
            {
                try
                {
                    int pin = Read(block).ResolvePin(Layout());
                    return pin < 0 ? 0L : (long)(pin + 1);
                }
                catch (Exception ex) { Moan("reading the pinned body", ex); return 0L; }
            };

            c.Setter = (block, key) =>
            {
                try
                {
                    if (key <= 0)
                    {
                        Write(block, MapOptionsWriter.KeyBody, null);
                        return;
                    }

                    SystemLayout layout = Layout();
                    int index = (int)key - 1;
                    if (layout == null || layout.Planets == null ||
                        index < 0 || index >= layout.Planets.Count)
                    {
                        Write(block, MapOptionsWriter.KeyBody, null);
                        return;
                    }

                    PlanetSpec p = layout.Planets[index];
                    Write(block, MapOptionsWriter.KeyBody, p != null ? p.Name : null);
                }
                catch (Exception ex) { Moan("pinning a body", ex); }
            };

            Register(c);
        }

        private static void AddCycleCheckbox()
        {
            var c = MyAPIGateway.TerminalControls
                .CreateControl<IMyTerminalControlCheckbox, IMyTerminalBlock>(Prefix + "cycle");

            c.Title = MyStringId.GetOrCompute("Step through bodies");
            c.Tooltip = MyStringId.GetOrCompute(
                "Move the info panel to the next body every few seconds.\n" +
                "Ignored while a body is pinned above, or while somebody is\n" +
                "touching the screen.");
            c.Visible = IsMapBlock;

            c.Getter = block =>
            {
                try { return Read(block).Cycle; }
                catch (Exception ex) { Moan("reading the cycle setting", ex); return false; }
            };
            c.Setter = (block, on) =>
            {
                try { Write(block, MapOptionsWriter.KeyCycle, MapOptionsWriter.OnOff(on)); }
                catch (Exception ex) { Moan("writing the cycle setting", ex); }
            };

            Register(c);
        }

        private static void AddFactionCheckbox()
        {
            var c = MyAPIGateway.TerminalControls
                .CreateControl<IMyTerminalControlCheckbox, IMyTerminalBlock>(Prefix + "faction");

            c.Title = MyStringId.GetOrCompute("Show my faction");
            c.Tooltip = MyStringId.GetOrCompute(
                "Draw faction-mates on this screen as well as yourself.\n\n" +
                "Off by default on purpose: a screen that shows where your\n" +
                "faction is shows it to whoever walks past it too.\n" +
                "The server only ever sends a player their own faction.");
            c.Visible = IsMapBlock;

            c.Getter = block =>
            {
                try { return Read(block).ShowFaction; }
                catch (Exception ex) { Moan("reading the faction setting", ex); return false; }
            };
            c.Setter = (block, on) =>
            {
                try { Write(block, MapOptionsWriter.KeyFaction, MapOptionsWriter.OnOff(on)); }
                catch (Exception ex) { Moan("writing the faction setting", ex); }
            };

            Register(c);
        }

        private static void AddOthersCheckbox()
        {
            var c = MyAPIGateway.TerminalControls
                .CreateControl<IMyTerminalControlCheckbox, IMyTerminalBlock>(Prefix + "others");

            c.Title = MyStringId.GetOrCompute("Show other mods' planets");
            c.Tooltip = MyStringId.GetOrCompute(
                "Draw planets this mod did not place: Real Solar Systems,\n" +
                "gas giants, hand-built and editor worlds. Shown hollow, in\n" +
                "grey, because there is no survey or ore data for them.\n\n" +
                "On by default. Turn it off on a world with a large\n" +
                "hand-built system, where they can outnumber this one's.");
            c.Visible = IsMapBlock;

            c.Getter = block =>
            {
                try { return Read(block).ShowOthers; }
                catch (Exception ex) { Moan("reading the others setting", ex); return true; }
            };
            c.Setter = (block, on) =>
            {
                try { Write(block, MapOptionsWriter.KeyOthers, MapOptionsWriter.OnOff(on)); }
                catch (Exception ex) { Moan("writing the others setting", ex); }
            };

            Register(c);
        }

        private static void AddZoomCombo()
        {
            var c = MyAPIGateway.TerminalControls
                .CreateControl<IMyTerminalControlCombobox, IMyTerminalBlock>(Prefix + "zoom");

            c.Title = MyStringId.GetOrCompute("Zoom");
            c.Tooltip = MyStringId.GetOrCompute(
                "Fit sizes the map to whatever system you are in, and re-fits\n" +
                "itself after a reseed. A fixed scale stays where you put it.");
            c.Visible = IsMapBlock;

            c.ComboBoxContent = list =>
            {
                try
                {
                    if (list == null) return;
                    for (int i = 0; i < ZoomSteps.Length; i++)
                        list.Add(new VRage.ModAPI.MyTerminalControlComboBoxItem
                        {
                            Key = i,
                            Value = MyStringId.GetOrCompute(ZoomLabels[i])
                        });
                }
                catch (Exception ex) { Moan("filling the zoom list", ex); }
            };

            c.Getter = block =>
            {
                try
                {
                    double zoom = Read(block).Zoom;
                    if (zoom <= 0.0) return 0L;

                    // Nearest step, so a number typed by hand still selects
                    // something sensible instead of showing a blank dropdown.
                    int best = 0;
                    double bestGap = double.MaxValue;
                    for (int i = 1; i < ZoomSteps.Length; i++)
                    {
                        double gap = Math.Abs(ZoomSteps[i] - zoom);
                        if (gap < bestGap) { bestGap = gap; best = i; }
                    }
                    return (long)best;
                }
                catch (Exception ex) { Moan("reading the zoom setting", ex); return 0L; }
            };

            c.Setter = (block, key) =>
            {
                try
                {
                    int i = (int)key;
                    if (i <= 0 || i >= ZoomSteps.Length)
                    {
                        Write(block, MapOptionsWriter.KeyZoom, null);
                        return;
                    }
                    Write(block, MapOptionsWriter.KeyZoom, MapOptionsWriter.Metres(ZoomSteps[i]));
                }
                catch (Exception ex) { Moan("writing the zoom setting", ex); }
            };

            Register(c);
        }

        private static void AddDensitySlider()
        {
            var c = MyAPIGateway.TerminalControls
                .CreateControl<IMyTerminalControlSlider, IMyTerminalBlock>(Prefix + "density");

            c.Title = MyStringId.GetOrCompute("Background density");
            c.Tooltip = MyStringId.GetOrCompute(
                "For TRANSPARENT panels, where the block behind glows through\n" +
                "the map. Each step paints the background once more, so it\n" +
                "builds up and whatever is behind it fades.\n\n" +
                "Leave at 1 on an ordinary opaque LCD.");
            c.Visible = IsMapBlock;

            c.SetLimits(1f, 4f);

            c.Getter = block =>
            {
                try { return Read(block).Density; }
                catch (Exception ex) { Moan("reading the density setting", ex); return 1f; }
            };

            c.Setter = (block, value) =>
            {
                try
                {
                    int d = (int)Math.Round(value);
                    if (d < 1) d = 1;
                    if (d > 4) d = 4;
                    Write(block, MapOptionsWriter.KeyDensity, MapOptionsWriter.Count(d));
                }
                catch (Exception ex) { Moan("writing the density setting", ex); }
            };

            c.Writer = (block, sb) =>
            {
                try
                {
                    if (sb == null) return;
                    int d = Read(block).Density;
                    sb.Append(d.ToString());
                    if (d == 1) sb.Append("  (opaque panels)");
                }
                catch (Exception ex) { Moan("labelling the density slider", ex); }
            };

            Register(c);
        }

        private static void AddResetButton()
        {
            var c = MyAPIGateway.TerminalControls
                .CreateControl<IMyTerminalControlButton, IMyTerminalBlock>(Prefix + "reset");

            c.Title = MyStringId.GetOrCompute("Reset map settings");
            c.Tooltip = MyStringId.GetOrCompute(
                "Remove this script's section from Custom Data and go back to\n" +
                "the defaults. Anything else in the box is left alone.");
            c.Visible = IsMapBlock;
            c.Enabled = block =>
            {
                try { return block != null && MapOptionsWriter.HasSection(block.CustomData); }
                catch (Exception ex) { Moan("testing for a settings section", ex); return false; }
            };

            c.Action = block =>
            {
                try
                {
                    if (block == null) return;
                    block.CustomData = MapOptionsWriter.RemoveSection(block.CustomData);
                    RefreshAll();
                }
                catch (Exception ex) { Moan("resetting the map settings", ex); }
            };

            Register(c);
        }

        // ------------------------------------------------------------------

        /// <summary>
        /// Keep the control. DELIBERATELY DOES NOT CALL AddControl -- see the
        /// class comment. Everything in this list is handed out per block by
        /// OnControlGetter and belongs to no block type.
        /// </summary>
        private static void Register(IMyTerminalControl control)
        {
            _controls.Add(control);
        }

        /// <summary>
        /// Redraw every control after something changed more than one of them.
        /// Without this the Reset button clears the text and leaves the
        /// checkboxes showing what used to be in it.
        /// </summary>
        private static void RefreshAll()
        {
            for (int i = 0; i < _controls.Count; i++)
            {
                try { _controls[i].UpdateVisual(); }
                catch { }
            }
        }
    }

    /// <summary>
    /// Owns the one-time build and the event subscription.
    ///
    /// Terminal controls are a CLIENT concern: a dedicated server has no
    /// terminal and creating them there is work with nobody to show it to.
    /// They are also created once per session, not once per block, which is
    /// why this is a session component and not a block component.
    ///
    /// UnloadData is not optional here. MyAPIGateway.TerminalControls belongs
    /// to the process, not the session, so a CustomControlGetter handler left
    /// subscribed would still be subscribed in the next world.
    /// </summary>
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class MapTerminalControlsComponent : MySessionComponentBase
    {
        private bool _done;

        public override void UpdateAfterSimulation()
        {
            if (_done) return;

            // Wait for the API to be up. Registering into a half-initialised
            // terminal is the classic way to get controls that exist but never
            // appear.
            if (MyAPIGateway.TerminalControls == null || MyAPIGateway.Session == null) return;

            // _done alone retires this method -- it becomes one branch per
            // frame and nothing else.
            //
            // SetUpdateOrder(NoUpdate) would be the tidier way to say that,
            // and it is deliberately NOT called here: it mutates the game's
            // component update list from inside the loop that is currently
            // walking that list. The saving is one boolean test per frame,
            // which is not worth reaching into a collection mid-iteration for.
            _done = true;

            if (MyAPIGateway.Utilities != null && MyAPIGateway.Utilities.IsDedicated) return;

            MapTerminalControls.Create();
            MapTerminalControls.Attach();
        }

        protected override void UnloadData()
        {
            MapTerminalControls.Detach();
        }
    }
}
