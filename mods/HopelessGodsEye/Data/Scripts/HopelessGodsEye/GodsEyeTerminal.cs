// TERMINAL SETTINGS AND ACTIONS (mod; the same panel as the plugin's, without the voice items).
//
// A God's Eye panel in the terminal of every LCD panel that runs this mod's
// God's Eye script: role, vision mode, layout, inset, show filter, follow mode,
// tint, scanlines, target, alarm and the main switches. Each control reads the
// block's Custom Data and writes one key back with EyeSettings.SetKey (the
// core, tested offline), so Custom Data stays the one place the settings live
// and the game syncs it like any edit.
//
// Actions (toolbars, timers, programmable blocks): HGEM_Next, HGEM_Prev, ...
//
// When the God's Eye PLUGIN is loaded its script replaces this mod's script and
// it shows its own panel. So the mod's controls show only on a panel where this
// mod's script really runs (GodsEyeScript.Has), and the two never show twice.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage.ModAPI;
using VRage.Utils;

namespace HopelessGodsEye
{
    public static class Terminal
    {
        static readonly List<IMyTerminalControl> s_controls = new List<IMyTerminalControl>();
        static readonly List<IMyTerminalAction> s_actions = new List<IMyTerminalAction>();
        public static readonly string[][] ActionList =
        {
            new[] { "next", "God's Eye: next contact" }, new[] { "prev", "God's Eye: previous contact" }, new[] { "auto", "God's Eye: auto / hold" },
            new[] { "zoomin", "God's Eye: zoom in" }, new[] { "zoomout", "God's Eye: zoom out" }, new[] { "mode", "God's Eye: next vision mode" },
            new[] { "layout", "God's Eye: next layout" }, new[] { "replay", "God's Eye: replay on/off" }, new[] { "survey", "God's Eye: ore survey on/off" },
            new[] { "pause", "God's Eye: pause" }, new[] { "cinema", "God's Eye: cinematic" },
            new[] { "top", "God's Eye: top view" }, new[] { "oblique", "God's Eye: oblique view" }, new[] { "low", "God's Eye: low view" },
        };
        static bool s_hooked;
        public static bool Hooked { get { return s_hooked; } }
        public static int Writes, Shown, ActionsRun;
        static readonly string[] TintNames = { "none", "amber", "green", "blue", "red", "cyan" };

        public static void Load()
        {
            if (s_hooked) return;
            try
            {
                Build();
                BuildActions();
                MyAPIGateway.TerminalControls.CustomControlGetter += OnGetControls;
                MyAPIGateway.TerminalControls.CustomActionGetter += OnGetActions;
                s_hooked = true;
                Credit.Log("terminal: " + s_controls.Count + " controls and " + s_actions.Count + " actions ready for text panels");
            }
            catch (Exception e) { Credit.Log("terminal: controls not added: " + e.Message); }
        }

        public static void Unload()
        {
            if (!s_hooked) return;
            try { MyAPIGateway.TerminalControls.CustomControlGetter -= OnGetControls; } catch { }
            try { MyAPIGateway.TerminalControls.CustomActionGetter -= OnGetActions; } catch { }
            s_controls.Clear(); s_actions.Clear();
            s_hooked = false;
        }

        static void OnGetControls(IMyTerminalBlock block, List<IMyTerminalControl> list)
        {
            try { if (block is IMyTextPanel && GodsEyeScript.Has(block.EntityId)) { list.AddRange(s_controls); Shown++; } }
            catch (Exception e) { Credit.Log("terminal: control getter failed: " + e.Message); }
        }

        static void OnGetActions(IMyTerminalBlock block, List<IMyTerminalAction> list)
        {
            try { if (block is IMyTextPanel) list.AddRange(s_actions); }
            catch (Exception e) { Credit.Log("terminal: action getter failed: " + e.Message); }
        }

        /// <summary>Our controls show only while the panel runs this mod's God's Eye script.</summary>
        static bool Ours(IMyTerminalBlock b)
        {
            var tp = b as Sandbox.ModAPI.Ingame.IMyTextPanel;
            return tp != null && tp.Script == GodsEyeScript.Id && GodsEyeScript.Has(b.EntityId);
        }

        static EyeSettings Read(IMyTerminalBlock b) { return EyeSettings.Parse(b.CustomData ?? ""); }

        static void Write(IMyTerminalBlock b, string key, string value)
        {
            try { b.CustomData = EyeSettings.SetKey(b.CustomData ?? "", key, value); Writes++; }
            catch (Exception e) { Credit.Log("terminal: could not write " + key + ": " + e.Message); }
        }

        static void Build()
        {
            s_controls.Clear();
            var tc = MyAPIGateway.TerminalControls;
            var sep = tc.CreateControl<IMyTerminalControlSeparator, IMyTextPanel>("HGEM_Sep");
            sep.Visible = Ours;
            s_controls.Add(sep);
            var label = tc.CreateControl<IMyTerminalControlLabel, IMyTextPanel>("HGEM_Label");
            label.Label = MyStringId.GetOrCompute("God's Eye View (writes Custom Data)");
            label.Visible = Ours;
            s_controls.Add(label);

            Combo("Role", "Role", "The screen's job: main console, map, chase, intel board, hologram or system map",
                  new[] { "main", "map", "chase", "intel", "sky", "holo", "system", "table" }, s => (int)s.Role);
            Combo("Mode", "Vision mode", "Picture look", new[] { "normal", "crt", "nvg", "flir", "noir", "sat" }, s => (int)s.Mode);
            Combo("Layout", "Layout", "One picture, picture-in-picture, or split", new[] { "single", "pip", "split" }, s => (int)s.Layout);
            Combo("Inset", "Second picture", "What the PIP or split half shows", new[] { "auto", "overview", "close", "self" }, s => (int)s.Inset);
            Combo("Show", "Show contacts", "Filter contacts by relation", new[] { "all", "own", "friendly", "hostile", "neutral" }, s => (int)s.Show);
            Combo("Follow", "Follow", "How the camera follows its target", new[] { "orbit", "chase", "fixed" }, s => (int)s.Follow);
            Combo("Tint", "Tint", "Colour tint", TintNames, TintIndex);
            Combo("Scanlines", "Scanlines", "Auto: in CRT and NVG", new[] { "auto", "on", "off" }, s => (int)s.Scanlines);
            Text("Target", "Target", "Pin the camera to a contact whose name contains this", s => s.Target);
            Text("Link", "Link name", "Screens with the same link name follow the same target", s => s.Link);
            Text("Alarm", "Alarm block or group", "Switched on by a collision warning or a near hostile", s => s.Alarm);
            Combo("AlarmOn", "Alarm on", "What raises the alarm", new[] { "off", "collision", "hostile", "both" }, s => s.AlarmOn);

            Check("Touch", "Touch", "Aim and click on the screen", s => s.Touch);
            Check("Keys", "Keys", "Number keys and arrows act on the screen under the aim", s => s.Keys);
            Check("Hud", "HUD", "Panels and readouts", s => s.Hud);
            Check("Contacts", "Contacts list", "The contact list panel", s => s.Contacts);
            Check("MiniMap", "Mini-map", "Top-down radar in the view", s => s.MiniMap);
            Check("Trails", "Trails", "Trails behind contacts", s => s.Trails);
            Check("Vectors", "Velocity vectors", "Where contacts will be", s => s.Vectors);
            Check("Heat", "FLIR heat", "Real block heat glows in FLIR", s => s.Heat);
            Combo("HoloView", "Hologram shows", "Role=holo: one ship, or the whole system", new[] { "ship", "system" }, s => s.HoloSystem ? 1 : 0);
            Check("MapHistory", "Map: hostile history", "System map: where hostiles were seen in the last 4 hours", s => s.MapHistory);
            Check("MapOre", "Map: ore by planet", "System map: ore found by surveys, per planet", s => s.MapOre);
            Check("MapOwners", "Map: holdings", "System map: stations and large grids by faction", s => s.MapOwners);
            Check("MapEncounters", "Map: encounters", "System map: Hopeless Encounters sites", s => s.MapEncounters);
            Check("Paths", "Fall paths", "Where airborne contacts fall if unpowered", s => s.Paths);
            Check("FactionTags", "Faction tags", "Faction tag before names, colour stripe in lists", s => s.FactionTags);
            Check("Damage", "Damage marks", "Damaged blocks on the target", s => s.Damage);
        }

        static void BuildActions()
        {
            s_actions.Clear();
            foreach (var a in ActionList)
            {
                string what = a[0];
                var act = MyAPIGateway.TerminalControls.CreateAction<IMyTextPanel>("HGEM_" + char.ToUpperInvariant(what[0]) + what.Substring(1));
                act.Name = new StringBuilder(a[1]);
                act.Icon = @"Textures\GUI\Icons\Actions\Toggle.dds";
                act.Enabled = Ours;
                act.ValidForGroups = true;
                act.Action = b => { ActionsRun += GodsEyeScript.Act(b.EntityId, what); };
                s_actions.Add(act);
            }
        }

        static int TintIndex(EyeSettings s)
        {
            if (!s.HasTint) return 0;
            for (int i = 1; i < TintNames.Length; i++)
            {
                V3 c;
                if (EyeSettings.TintOf(TintNames[i], out c) && (c - s.Tint).Length() < 1e-6) return i;
            }
            return 0;
        }

        static void Combo(string key, string title, string tip, string[] values, Func<EyeSettings, int> current)
        {
            var c = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlCombobox, IMyTextPanel>("HGEM_" + key);
            c.Title = MyStringId.GetOrCompute(title);
            c.Tooltip = MyStringId.GetOrCompute(tip + " (Custom Data: " + key + "=)");
            c.Visible = Ours;
            c.SupportsMultipleBlocks = true;
            c.ComboBoxContent = items =>
            {
                for (int i = 0; i < values.Length; i++)
                    items.Add(new MyTerminalControlComboBoxItem { Key = i, Value = MyStringId.GetOrCompute(values[i]) });
            };
            c.Getter = b => { try { return current(Read(b)); } catch { return 0; } };
            c.Setter = (b, v) => { if (v >= 0 && v < values.Length) Write(b, key, values[v]); };
            s_controls.Add(c);
        }

        static void Text(string key, string title, string tip, Func<EyeSettings, string> current)
        {
            var c = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlTextbox, IMyTextPanel>("HGEM_" + key);
            c.Title = MyStringId.GetOrCompute(title);
            c.Tooltip = MyStringId.GetOrCompute(tip + " (Custom Data: " + key + "=)");
            c.Visible = Ours;
            c.Getter = b => { try { return new StringBuilder(current(Read(b)) ?? ""); } catch { return new StringBuilder(); } };
            c.Setter = (b, v) => Write(b, key, v != null ? v.ToString() : "");
            s_controls.Add(c);
        }

        static void Check(string key, string title, string tip, Func<EyeSettings, bool> current)
        {
            var c = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlCheckbox, IMyTextPanel>("HGEM_" + key);
            c.Title = MyStringId.GetOrCompute(title);
            c.Tooltip = MyStringId.GetOrCompute(tip + " (Custom Data: " + key + "=)");
            c.Visible = Ours;
            c.SupportsMultipleBlocks = true;
            c.Getter = b => { try { return current(Read(b)); } catch { return true; } };
            c.Setter = (b, v) => Write(b, key, v ? "on" : "off");
            s_controls.Add(c);
        }
    }
}
