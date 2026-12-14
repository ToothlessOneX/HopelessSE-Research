using System;
using VRageMath;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.ModAPI;
using VRage.Game.Components;
using RichHudFramework;
using RichHudFramework.Client;
using RichHudFramework.UI;
using RichHudFramework.UI.Client;

namespace ProceduralSystems
{
    /// <summary>
    /// The only file in this mod that names a Rich HUD type.
    ///
    /// WHY IT IS SEPARATE FROM RichHudApi.cs
    ///
    /// RichHudApi decides WHAT the menu contains -- pages, controls, ranges --
    /// and it does that with no reference to any UI framework, so the offline
    /// regression can compile it and check it without Rich HUD present at all.
    /// This file only turns that answer into their widgets. Keeping the decision
    /// testable and the drawing thin is the whole point of the split.
    ///
    /// WHAT HAPPENS WHEN RICH HUD MASTER IS NOT INSTALLED
    ///
    /// Nothing, and this is confirmed from their client source rather than
    /// assumed. RichHudClient.Init sends one mod message on channel 1965654081.
    /// With no Master present nothing handles it, no exception is raised, and
    /// regFail stays false -- so the client registers a listener on the queue
    /// channel and waits. InitCallback never fires, Registered stays false, and
    /// this file never builds anything. No error, no log spam, no cost beyond an
    /// idle session component.
    ///
    /// It also means a player who installs Master LATER gets the menu without
    /// doing anything: Master broadcasts on the queue channel when it loads and
    /// the client re-sends its registration.
    ///
    /// NO DEPENDENCY IS DECLARED, AND NONE MAY BE. metadata.mod carries no
    /// DependencyIds. Every /procsys command keeps working exactly as before for
    /// everyone, which is the promise this whole integration is built around.
    /// </summary>
    /// <remarks>
    /// A session component of its OWN rather than a call from Session.cs.
    ///
    /// That is not tidiness, it is what keeps the rest of the mod testable. The
    /// offline regression compiles the top-level sources against lightweight
    /// stubs and does not compile this folder at all. The moment Session.cs
    /// named RichHudMenu, every one of those tests stopped building. Registering
    /// from here inverts the dependency: the core knows nothing about Rich HUD,
    /// and this file can be verified where it actually matters -- the real
    /// assembly build.
    ///
    /// NoUpdate on purpose. Their RichHudCore component drives its own ticking;
    /// this one only needs to exist long enough to ask for registration.
    /// </remarks>
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class RichHudMenuComponent : MySessionComponentBase
    {
        public override void LoadData()
        {
            RichHudMenu.Request();
        }
    }

    public static class RichHudMenu
    {
        /// <summary>Shown as the mod's name in the Rich HUD terminal.</summary>
        private const string DisplayName = "Procedural Systems";

        private static bool _requested;
        private static bool _built;

        /// <summary>
        /// Ask to register. Safe to call when Rich HUD is absent, and safe to
        /// call more than once -- the client itself guards re-entry, and so does
        /// _requested, because Init must come from exactly one session component.
        ///
        /// Asked for UNCONDITIONALLY, not only when the workshop-id check says
        /// Master is present. That check reads false for a locally installed or
        /// reuploaded copy, and their client handles absence correctly on its own
        /// -- it waits on a queue channel and simply never calls back. Asking
        /// always costs nothing when Master is missing and still works for
        /// someone whose copy the id check cannot see.
        /// </summary>
        public static void Request()
        {
            if (_requested) return;
            _requested = true;

            try
            {
                RichHudClient.Init(DisplayName, OnRegistered, OnReset);
            }
            catch (Exception ex)
            {
                // Never let an optional menu take the session down. If their
                // client throws for any reason, the mod carries on without it.
                Log.Error("Rich HUD registration failed. Chat commands are unaffected.", ex);
            }
        }

        /// <summary>
        /// The manual, as pages you click rather than pages you type at.
        ///
        /// WHY THIS EXISTS
        ///
        /// The in-game manual is drawn on ShowMissionScreen, and that window is
        /// given exactly ONE button by the game -- the signature in
        /// VRage.Game.dll takes a single okButtonCaption and reports a single
        /// ResultEnum of OK or CANCEL. The button has to be NEXT, so going back
        /// a page meant typing "/procsys manual back", and a console command
        /// printed where a button should be is not a control, it is an
        /// instruction to go and find one.
        ///
        /// Rich HUD has no such limit. A page category puts every page of the
        /// manual in the terminal's own list, by title, and any of them is one
        /// click away -- which is not merely a back button but the whole of the
        /// navigation the mission screen cannot offer. The contents page is
        /// still there and still first, because it is worth reading.
        ///
        /// The mission-screen manual is untouched and stays the default for
        /// everyone. Nothing here is a dependency: with no Rich HUD Master this
        /// method is never called.
        /// </summary>
        private static TerminalPageCategory BuildManual()
        {
            List<ManualText.Page> pages = ManualScreen.CurrentPages();
            if (pages == null || pages.Count == 0)
            {
                Log.Info("Rich HUD: the manual came back empty, so only Settings was added.");
                return null;
            }

            var category = new TerminalPageCategory { Name = "Manual" };
            var built = new List<TextPage>();

            for (int i = 0; i < pages.Count; i++)
            {
                ManualText.Page p = pages[i];

                // Numbered as well as titled, so the list reads in the order it
                // is meant to be read and matches what /procsys manual <n> says
                // for anyone moving between the two.
                var text = new TextPage
                {
                    Name = i + "  " + p.Title,
                    HeaderText = "Procedural Systems",
                    SubHeaderText = "Page " + i + " of " + (pages.Count - 1) + "   " + p.Title,
                    Text = p.Body,
                };

                category.Add(text);
                built.Add(text);
            }

            _manualPages = built;
            SystemMapData.LayoutChanged = RefreshManual;

            Log.Info("Rich HUD manual ready: " + pages.Count + " page(s), each one click away. " +
                     "The chat manual is unchanged.");
            return category;
        }

        /// <summary>The TextPages handed to Rich HUD, so a reseed can rewrite them.</summary>
        private static List<TextPage> _manualPages;

        /// <summary>
        /// Rewrite the Rich HUD manual after the layout changed.
        ///
        /// The first page of the manual quotes this system: how many planets,
        /// how many moons, what seed. A reseed replaces all of it, and pages
        /// already living in another mod's terminal do not know that. The
        /// mission-screen manual rebuilds because it reads the pages every time
        /// it opens; this one has to be told.
        ///
        /// IN PLACE, not rebuilt. Rich HUD's root takes members and there is no
        /// remove, so tearing the category down and adding another would leave
        /// two Manuals in the list. Setting the text on the pages that are
        /// already there is both correct and cheaper.
        /// </summary>
        private static void RefreshManual()
        {
            try
            {
                if (_manualPages == null || _manualPages.Count == 0) return;

                List<ManualText.Page> pages = ManualScreen.CurrentPages();
                if (pages == null || pages.Count == 0) return;

                if (pages.Count != _manualPages.Count)
                {
                    // The shape of the manual changed, which a reseed does not
                    // do. Say so rather than writing page 7 into page 5.
                    Log.Info("Rich HUD manual: the page count changed from " +
                             _manualPages.Count + " to " + pages.Count +
                             ", so it was left as it was. /procsys manual is current.");
                    return;
                }

                for (int i = 0; i < pages.Count; i++)
                {
                    _manualPages[i].SubHeaderText =
                        "Page " + i + " of " + (pages.Count - 1) + "   " + pages[i].Title;
                    _manualPages[i].Text = pages[i].Body;
                }
            }
            catch (Exception ex)
            {
                Log.Error("The Rich HUD manual could not be refreshed. /procsys manual is " +
                          "unaffected and current.", ex);
            }
        }

        /// <summary>Registration succeeded. Only now is it safe to touch the API.</summary>
        private static void OnRegistered()
        {
            try
            {
                Build();
            }
            catch (Exception ex)
            {
                Log.Error("Rich HUD menu could not be built. Chat commands are unaffected.", ex);
            }
        }

        /// <summary>
        /// The client was unregistered -- session unloading, or an unhandled
        /// exception on either side. Drop the built flag so a later
        /// re-registration rebuilds rather than assuming the old tree survived.
        /// </summary>
        private static void OnReset()
        {
            _built = false;
        }

        public static bool Registered { get { return RichHudClient.Registered; } }

        // ====================================================================
        //  Building the menu
        // ====================================================================

        private static void Build()
        {
            if (_built) return;

            var cfg = ConfigIO.LoadRaw();
            string xml = Sandbox.ModAPI.MyAPIGateway.Utilities.SerializeToXML(cfg);

            List<RichHudApi.Page> model = RichHudApi.BuildMenu(xml);
            if (model.Count == 0)
            {
                Log.Error("Rich HUD registered but the settings model came back empty. " +
                          "No menu was added.");
                return;
            }

            var categories = new List<ControlCategory>();
            int made = 0, skipped = 0;

            for (int p = 0; p < model.Count; p++)
            {
                RichHudApi.Page page = model[p];

                var tiles = new List<ControlTile>();
                ControlTile tile = new ControlTile();
                int onTile = 0;

                for (int c = 0; c < page.Controls.Count; c++)
                {
                    // A ranged number now yields TWO widgets: the slider for
                    // coarse travel and a field for the exact value. So this
                    // takes a list rather than one control.
                    List<TerminalControlBase> widgets = MakeWidgets(page.Controls[c]);
                    if (widgets == null || widgets.Count == 0) { skipped++; continue; }

                    for (int w = 0; w < widgets.Count; w++)
                    {
                        tile.Add(widgets[w]);
                        made++;
                        onTile++;

                        if (onTile == 3)
                        {
                            tiles.Add(tile);
                            tile = new ControlTile();
                            onTile = 0;
                        }
                    }

                }

                if (onTile > 0) tiles.Add(tile);
                if (tiles.Count == 0) continue;

                var category = new ControlCategory { HeaderText = page.Title };
                for (int t = 0; t < tiles.Count; t++)
                    category.Add(tiles[t]);

                categories.Add(category);
            }

            if (categories.Count == 0)
            {
                Log.Error("Rich HUD registered but no settings could be drawn. No menu was added.");
                return;
            }

            var controlPage = new ControlPage { Name = "Settings" };
            for (int i = 0; i < categories.Count; i++)
                controlPage.Add(categories[i]);

            RichHudTerminal.Root.Enabled = true;

            var members = new List<IModRootMember>();
            members.Add(controlPage);

            TerminalPageCategory manual = BuildManual();
            if (manual != null) members.Add(manual);

            RichHudTerminal.Root.AddRange(members);

            _built = true;
            RichHudApi.Registered = true;   // direct evidence, unlike a workshop id

            Log.Info("Rich HUD settings menu ready: " + made + " control(s) across " +
                     categories.Count + " section(s)." +
                     (skipped > 0
                        ? " " + skipped + " setting(s) have no slider or checkbox and stay in the " +
                          "config file and the /procsys commands."
                        : ""));
        }

        /// <summary>
        /// One catalog entry becomes one widget, or null when it is not something
        /// a slider or a checkbox can honestly represent.
        ///
        /// Deliberately conservative. A numeric setting with no declared range has
        /// no sensible slider travel, and guessing one would let a player pick a
        /// value that Validate() then silently overrides -- a control that lies
        /// about what it did is worse than no control.
        /// </summary>
        private static List<TerminalControlBase> MakeWidgets(RichHudApi.Control c)
        {
            var made = new List<TerminalControlBase>();
            string setting = c.Setting;

            switch (c.Widget)
            {
                // ---------------------------------------------------------
                case RichHudApi.Widget.Checkbox:
                    {
                        var box = new TerminalCheckbox
                        {
                            Name = c.Label,
                            Value = string.Equals(c.Value, "true", StringComparison.OrdinalIgnoreCase),
                        };
                        box.ControlChangedHandler = (sender, args) =>
                        {
                            var b = sender as TerminalCheckbox;
                            if (b == null) return;
                            Commit(setting, b.Value ? "true" : "false");
                        };
                        made.Add(box);
                        break;
                    }

                // ---------------------------------------------------------
                //  A slider AND a field, kept in step with each other.
                //
                //  A slider alone cannot hit a value. Its travel is the whole
                //  declared range -- MaxBeltRocks runs 0 to 400 in a control a
                //  few hundred pixels wide, so one pixel is about two rocks and
                //  there are values you simply cannot select. The field is how
                //  you type 137 and get 137.
                // ---------------------------------------------------------
                case RichHudApi.Widget.Slider:
                    {
                        double parsed;
                        if (!double.TryParse(c.Value, NumberStyles.Float,
                                             CultureInfo.InvariantCulture, out parsed))
                            return null;

                        bool whole = c.Whole;
                        double min = c.Min, max = c.Max;

                        var slider = new TerminalSlider
                        {
                            Name = c.Label,
                            Min = (float)min,
                            Max = (float)max,
                            Value = (float)parsed,
                            ValueText = Format(parsed, whole),
                        };

                        var field = new TerminalTextField
                        {
                            Name = c.Label + "  exact",
                            Value = Format(parsed, whole),
                        };

                        slider.ControlChangedHandler = (sender, args) =>
                        {
                            var sl = sender as TerminalSlider;
                            if (sl == null) return;
                            double v = sl.Value;
                            if (whole) v = Math.Round(v);
                            sl.ValueText = Format(v, whole);
                            field.Value = Format(v, whole);
                            Commit(setting, Format(v, whole));
                        };

                        field.ControlChangedHandler = (sender, args) =>
                        {
                            var f = sender as TerminalTextField;
                            if (f == null) return;

                            double v;
                            if (!double.TryParse(f.Value, NumberStyles.Float,
                                                 CultureInfo.InvariantCulture, out v))
                            {
                                // Put back what the slider still holds rather than
                                // leaving nonsense sitting in the box looking as
                                // though it took.
                                f.Value = Format(slider.Value, whole);
                                Log.Info("Settings menu: '" + f.Value + "' is not a number for " +
                                         setting + ". Left unchanged.");
                                return;
                            }

                            if (whole) v = Math.Round(v);

                            // Clamped to the SAME range the slider offers, and the
                            // clamp is shown rather than applied behind the
                            // player's back.
                            double clamped = v < min ? min : (v > max ? max : v);
                            if (clamped != v)
                                Log.Info("Settings menu: " + setting + " clamped from " +
                                         Format(v, whole) + " to " + Format(clamped, whole) +
                                         " (allowed " + Format(min, whole) + " to " +
                                         Format(max, whole) + ").");

                            f.Value = Format(clamped, whole);
                            slider.Value = (float)clamped;
                            slider.ValueText = Format(clamped, whole);
                            Commit(setting, Format(clamped, whole));
                        };

                        made.Add(slider);
                        made.Add(field);
                        break;
                    }

                // ---------------------------------------------------------
                //  A number with no declared range. Previously skipped
                //  entirely, because there is no honest slider travel for it.
                //  A field has no such problem.
                // ---------------------------------------------------------
                case RichHudApi.Widget.Number:
                    {
                        bool whole = c.Whole;
                        var field = new TerminalTextField
                        {
                            Name = c.Label,
                            Value = c.Value,
                        };
                        field.ControlChangedHandler = (sender, args) =>
                        {
                            var f = sender as TerminalTextField;
                            if (f == null) return;

                            double v;
                            if (!double.TryParse(f.Value, NumberStyles.Float,
                                                 CultureInfo.InvariantCulture, out v))
                            {
                                f.Value = c.Value;
                                Log.Info("Settings menu: '" + setting + "' needs a number. Left unchanged.");
                                return;
                            }
                            string text = Format(whole ? Math.Round(v) : v, whole);
                            f.Value = text;
                            Commit(setting, text);
                        };
                        made.Add(field);
                        break;
                    }

                // ---------------------------------------------------------
                case RichHudApi.Widget.TextField:
                    {
                        var field = new TerminalTextField
                        {
                            Name = c.Label,
                            Value = c.Value ?? "",
                        };
                        field.ControlChangedHandler = (sender, args) =>
                        {
                            var f = sender as TerminalTextField;
                            if (f == null) return;
                            Commit(setting, f.Value ?? "");
                        };
                        made.Add(field);
                        break;
                    }

                // ---------------------------------------------------------
                //  Generator pools, blacklists, the admin-command set.
                //  Comma separated, duplicates preserved -- listing a subtype
                //  twice is how this mod expresses weighting.
                // ---------------------------------------------------------
                case RichHudApi.Widget.List:
                    {
                        string tag = c.ItemTag;
                        string original = c.Value ?? "";

                        var field = new TerminalTextField
                        {
                            Name = c.Label + "  (comma separated)",
                            Value = original,
                        };
                        field.ControlChangedHandler = (sender, args) =>
                        {
                            var f = sender as TerminalTextField;
                            if (f == null) return;

                            string body = RichHudApi.ListBody(f.Value, tag);
                            if (body == null)
                            {
                                f.Value = original;
                                Log.Info("Settings menu: " + setting + " contains a character that " +
                                         "cannot go in the config (< > or &). Left unchanged.");
                                return;
                            }

                            // An emptied pool is refused here as well as in
                            // Validate, so the player sees it bounce rather than
                            // discovering later that the pool was put back.
                            if (body.Length == 0 && IsGeneratorPool(setting))
                            {
                                f.Value = original;
                                Log.Info("Settings menu: " + setting + " cannot be emptied -- a pool " +
                                         "with nothing in it is a system with nothing in it.");
                                return;
                            }

                            CommitRaw(setting, body);
                        };
                        made.Add(field);
                        break;
                    }

                // ---------------------------------------------------------
                case RichHudApi.Widget.Dropdown:
                    {
                        var drop = new TerminalDropdown<string>
                        {
                            Name = c.Label,
                        };
                        string[] options = c.Options ?? new string[0];
                        for (int i = 0; i < options.Length; i++)
                            drop.List.Add(options[i], options[i]);

                        drop.List.SetSelection(c.Value);
                        drop.ControlChangedHandler = (sender, args) =>
                        {
                            var dd = sender as TerminalDropdown<string>;
                            if (dd == null || dd.Value == null) return;
                            Commit(setting, dd.Value.AssocObject);
                        };
                        made.Add(drop);
                        break;
                    }

                // ---------------------------------------------------------
                //  One colour instead of three sliders. Writes all three
                //  channels, because that is what the config actually holds.
                // ---------------------------------------------------------
                case RichHudApi.Widget.Colour:
                    {
                        var picker = new TerminalColorPicker
                        {
                            Name = c.Label,
                            Value = ReadMonochrome(),
                        };
                        picker.ControlChangedHandler = (sender, args) =>
                        {
                            var pk = sender as TerminalColorPicker;
                            if (pk == null) return;
                            Color v = pk.Value;
                            Commit("MonochromeR", ((int)v.R).ToString(CultureInfo.InvariantCulture));
                            Commit("MonochromeG", ((int)v.G).ToString(CultureInfo.InvariantCulture));
                            Commit("MonochromeB", ((int)v.B).ToString(CultureInfo.InvariantCulture));
                        };
                        made.Add(picker);
                        break;
                    }
            }

            return made;
        }

        /// <summary>The three pools that must never be emptied.</summary>
        private static bool IsGeneratorPool(string setting)
        {
            return setting == "InnerGenerators" || setting == "OuterGenerators" ||
                   setting == "MoonGenerators";
        }

        /// <summary>The monochrome theme colour as it stands in the config.</summary>
        private static Color ReadMonochrome()
        {
            try
            {
                ModConfig cfg = ConfigIO.LoadRaw();
                if (cfg != null)
                    return new Color(cfg.MonochromeR, cfg.MonochromeG, cfg.MonochromeB);
            }
            catch { }
            return new Color(220, 220, 220);
        }

        /// <summary>
        /// An integer setting must be written back as an integer -- "7", not
        /// "7.0000" -- or the config will not deserialise and the change is
        /// silently dropped.
        /// </summary>
        private static bool IsWhole(RichHudApi.Control c)
        {
            double ignored;
            long asLong;
            return long.TryParse(c.Value, NumberStyles.Integer,
                                 CultureInfo.InvariantCulture, out asLong)
                   && double.TryParse(c.Value, NumberStyles.Float,
                                      CultureInfo.InvariantCulture, out ignored);
        }

        private static string Format(double v, bool whole)
        {
            return whole
                ? ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture)
                : v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Write one changed setting to the config file.
        ///
        /// Re-reads the file each time rather than holding an object. A player
        /// can edit the file by hand or use /procsys while the menu is open, and
        /// caching a config here would silently throw those edits away the next
        /// time a slider moved.
        ///
        /// THIS DOES NOT REGENERATE ANYTHING. It writes the file and stops.
        ///
        /// Layout settings take effect on the next /procsys reseed, which re-reads
        /// this file, or on the next world. They do NOT change a system that has
        /// already generated, and moving a slider will not appear to do anything
        /// until one of those happens -- which is correct, but worth knowing.
        ///
        /// An earlier version of this comment claimed reseed already honoured it.
        /// It did not: reseed used the config from world load and ignored the file
        /// entirely. That was fixed in Session.DoReseed rather than papered over.
        /// </summary>
        /// <summary>
        /// Commit a LIST body, which is XML and must not be escaped.
        /// See SettingsCatalog.Apply's raw parameter.
        /// </summary>
        private static void CommitRaw(string setting, string body)
        {
            try
            {
                ModConfig updated = SettingsCatalog.Apply(ConfigIO.LoadRaw(), setting, body, true);
                if (updated == null) return;
                if (!ConfigIO.Save(updated))
                    Log.Error("Setting '" + setting + "' could not be saved to the config file.");
            }
            catch (Exception ex)
            {
                Log.Error("Setting '" + setting + "' could not be applied.", ex);
            }
        }

        private static void Commit(string setting, string value)
        {
            try
            {
                ModConfig updated = SettingsCatalog.Apply(ConfigIO.LoadRaw(), setting, value);
                if (updated == null) return;          // Apply already logged why

                if (!ConfigIO.Save(updated))
                    Log.Error("Setting '" + setting + "' could not be saved to the config file.");
            }
            catch (Exception ex)
            {
                Log.Error("Setting '" + setting + "' could not be applied.", ex);
            }
        }
    }
}
