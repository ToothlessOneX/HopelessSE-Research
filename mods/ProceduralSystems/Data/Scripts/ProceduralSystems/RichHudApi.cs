using System;
using System.Text;
using System.Collections.Generic;

namespace ProceduralSystems
{
    /// <summary>
    /// Optional support for the Rich HUD Framework.
    ///
    /// WHAT THIS FILE DOES TODAY: it detects whether Rich HUD Master is present,
    /// and it assembles the menu that would be shown if it were. It does not yet
    /// draw anything, and it deliberately contains NO Rich HUD code.
    ///
    /// WHY IT STOPS THERE -- and this is the important part, so it is written
    /// here rather than left for someone to rediscover:
    ///
    ///   Rich HUD is not consumed as a library you call. Its own installation
    ///   guide says to "copy the Shared and Client folders to
    ///   /{ModName}/Data/Scripts/{ModName}/RichHudFramework". The client is
    ///   several hundred kilobytes of somebody else's source, and Space Engineers
    ///   compiles every .cs under Data/Scripts, subfolders included, into one
    ///   assembly. Which means:
    ///
    ///     - every subscriber's game compiles all of it, every load;
    ///     - a single type in it that is not on the modding whitelist is not a
    ///       broken menu, it is MOD_CRITICAL_ERROR and this mod not loading for
    ///       anyone;
    ///     - and its documented behaviour when Rich HUD Master is ABSENT is not
    ///       stated anywhere in its documentation. Not "it no-ops" -- unstated.
    ///
    ///   The whole premise of this integration is that the mod keeps working
    ///   perfectly for someone who has never heard of Rich HUD. That promise
    ///   cannot be made against unread code with unstated failure behaviour, and
    ///   it certainly cannot be made by guessing at a handshake from memory.
    ///   Guessing at an API is what broke this mod the last time.
    ///
    ///   So: the half that can be verified is here and is tested. The half that
    ///   requires reading their source is a single seam, Bind(), and it stays
    ///   empty until that source has actually been read and the bundled client
    ///   has been compiled against the real game assemblies with its type
    ///   references dumped and checked, exactly the way this mod's own code is.
    ///
    /// NO DEPENDENCY IS DECLARED. metadata.mod carries no DependencyIds and must
    /// not gain one. Rich HUD Master's own workshop page says "It's not strictly
    /// necessary for you to subscribe to this" precisely BECAUSE consuming mods
    /// normally declare it as a dependency and Steam installs it for you. That
    /// is the thing being avoided here. Detect, use if present, and otherwise
    /// behave exactly as before -- the same shape already used for Real Stars,
    /// the black hole mod, the Water Mod and Environmental Framework.
    /// </summary>
    public static class RichHudApi
    {
        /// <summary>
        /// Rich HUD Master, by ZachHembree. Detection only -- never a dependency.
        /// </summary>
        public const ulong RichHudMasterWorkshopId = 1965654081UL;

        /// <summary>
        /// True when Rich HUD Master is in this world's mod list.
        ///
        /// A false here is not proof of absence -- a locally installed or
        /// reuploaded copy carries a different id, the same caveat ModCompat
        /// documents. That is fine for this use: the consequence of a false
        /// negative is chat commands instead of a menu, which is the behaviour
        /// every player has today.
        /// </summary>
        public static bool MasterPresent
        {
            get { return Registered || ModCompat.HasWorkshopMod(RichHudMasterWorkshopId); }
        }

        /// <summary>
        /// Set by the menu component once Rich HUD Master has actually accepted
        /// this mod's registration.
        ///
        /// THE WORKSHOP ID IS NOT PROOF OF ABSENCE. A subscriber's log has the
        /// menu registering 157 controls with Rich HUD Master, and one second
        /// later this mod announcing "Rich HUD Master not present. Chat
        /// commands only, as normal." He was running Pulsar, which loads mods
        /// outside the Steam subscription list, so the id lookup found nothing
        /// while the framework was right there. The same happens to anyone
        /// running a local copy or a reupload.
        ///
        /// Nothing behaved wrongly -- the menu registers itself and never
        /// consulted this -- but a log that contradicts itself is a log nobody
        /// can use to diagnose anything, which is the whole point of the line.
        /// Registration succeeding is direct evidence; the id is the fallback
        /// for the window before registration happens.
        /// </summary>
        public static bool Registered;

        /// <summary>
        /// The menu, as data: what pages exist, what controls go on them, what
        /// each control is bound to and what range it may take.
        ///
        /// Built from SettingsCatalog, so it inherits that file's guarantee --
        /// every setting appears because the serialiser emitted it, and every
        /// range is the one Validate() actually enforces. A setting added to the
        /// config shows up in this menu with no edit here.
        ///
        /// This is deliberately independent of Rich HUD. It is the answer to
        /// "what should the menu contain", which is a question about this mod.
        /// Rendering is a separate question about somebody else's framework, and
        /// keeping them apart is what lets the first one be tested offline.
        /// </summary>
        public static List<Page> BuildMenu(string configXml)
        {
            var pages = new List<Page>();
            var entries = SettingsCatalog.Build(configXml);
            if (entries.Count == 0) return pages;

            var byPage = new Dictionary<string, Page>(StringComparer.Ordinal);

            for (int i = 0; i < entries.Count; i++)
            {
                SettingsCatalog.Entry e = entries[i];

                // Lists ARE editable now, as comma-separated text. See ListText
                // below for why that representation is safe and what it costs.

                string title = PageFor(e.Name);

                Page p;
                if (!byPage.TryGetValue(title, out p))
                {
                    p = new Page();
                    p.Title = title;
                    p.Controls = new List<Control>();
                    byPage[title] = p;
                    pages.Add(p);
                }

                var c = new Control();
                c.Setting = e.Name;
                c.Label = Humanise(e.Name);
                c.Value = e.Value;
                c.HasRange = e.HasRange;
                c.Min = e.Min;
                c.Max = e.Max;

                c.Whole = (e.Type == SettingsCatalog.Kind.Int);

                switch (e.Type)
                {
                    case SettingsCatalog.Kind.Bool:
                        c.Widget = Widget.Checkbox;
                        break;

                    case SettingsCatalog.Kind.Int:
                    case SettingsCatalog.Kind.Real:
                        c.Widget = e.HasRange ? Widget.Slider : Widget.Number;
                        break;

                    case SettingsCatalog.Kind.List:
                        // CustomPlanets is NOT a flat list of names. Each entry
                        // is an object with its own child elements, so the
                        // comma-separated editor would read it as gibberish and
                        // writing it back would destroy every hand-written pool
                        // entry the operator had. It stays in the file, where it
                        // is authored, and the manual says so.
                        if (IsStructuredList(e.Name)) continue;
                        c.Widget = Widget.List;
                        c.ItemTag = ItemTagFor(e.Name);
                        c.Value = ListText(e.Value);
                        break;

                    default:
                        {
                            string[] choices = ChoicesFor(e.Name);
                            if (choices != null)
                            {
                                c.Widget = Widget.Dropdown;
                                c.Options = choices;
                            }
                            else
                            {
                                c.Widget = Widget.TextField;
                            }
                        }
                        break;
                }

                // The three Monochrome channels are one colour, and three
                // sliders is a worse way to pick one than a colour picker.
                if (string.Equals(e.Name, "MonochromeR", StringComparison.Ordinal))
                {
                    c.Widget = Widget.Colour;
                    c.Label = "Monochrome colour";
                }
                else if (string.Equals(e.Name, "MonochromeG", StringComparison.Ordinal) ||
                         string.Equals(e.Name, "MonochromeB", StringComparison.Ordinal))
                {
                    continue;   // folded into the picker above
                }

                p.Controls.Add(c);
            }

            return pages;
        }

        /// <summary>
        /// Draw the menu through Rich HUD.
        ///
        /// INTENTIONALLY EMPTY. See the note at the top of this file. Filling
        /// this in means bundling their client, and bundling their client means
        /// first reading it and then proving the bundled result compiles against
        /// the real game assemblies with no non-whitelisted type references --
        /// the same bar every other file in this mod has cleared.
        ///
        /// Returns false so that every caller keeps its existing fallback path
        /// live and exercised, rather than growing a branch that is only ever
        /// taken on a machine nobody has tested.
        /// </summary>
        public static bool Bind(List<Page> menu)
        {
            return false;
        }

        // ====================================================================
        //  Grouping and labelling
        // ====================================================================
        //
        // Grouped by NAME PREFIX rather than by a hand-kept list of which
        // setting belongs on which page. A hand-kept list is one more thing that
        // silently rots when a setting is added; a prefix rule puts every new
        // setting somewhere sensible on its own, and the worst case is a setting
        // landing on the General page instead of an ideal one.

        /// <summary>
        /// A list body -- "&lt;Subtype&gt;Mars&lt;/Subtype&gt;..." -- as the
        /// comma-separated text a player edits.
        ///
        /// WHY COMMAS AND NOT A LIST WIDGET. Rich HUD has a list control, but it
        /// selects from fixed entries; it cannot add, remove or reorder, which is
        /// the entire point of editing a generator pool. A text field can do all
        /// three, and duplicates -- which are how this mod expresses WEIGHTING --
        /// survive it. A widget that silently deduplicated a pool would quietly
        /// halve the odds a player had deliberately doubled.
        /// </summary>
        public static string ListText(string body)
        {
            if (string.IsNullOrEmpty(body)) return "";

            var sb = new StringBuilder();
            int i = 0;
            while (i < body.Length)
            {
                int open = body.IndexOf('>', i);
                if (open < 0) break;
                int close = body.IndexOf('<', open + 1);
                if (close < 0) break;

                string item = body.Substring(open + 1, close - open - 1).Trim();
                if (item.Length > 0)
                {
                    if (sb.Length > 0) sb.Append(", ");
                    sb.Append(item);
                }
                i = close + 1;
                int end = body.IndexOf('>', i);
                if (end < 0) break;
                i = end + 1;
            }
            return sb.ToString();
        }

        /// <summary>
        /// The reverse: comma-separated text back into a list body.
        ///
        /// Blank entries are dropped, but DUPLICATES ARE KEPT. Listing a subtype
        /// twice is how a pool is weighted, and the config does not deduplicate
        /// either.
        /// </summary>
        public static string ListBody(string text, string tag)
        {
            if (string.IsNullOrEmpty(tag)) tag = "Subtype";
            var sb = new StringBuilder();
            if (string.IsNullOrEmpty(text)) return "";

            string[] parts = text.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim();
                if (t.Length == 0) continue;
                // Anything that would break the XML is refused rather than
                // escaped: a generator subtype containing a bracket is a typo,
                // not a name.
                if (t.IndexOf('<') >= 0 || t.IndexOf('>') >= 0 || t.IndexOf('&') >= 0)
                    return null;
                sb.Append('<').Append(tag).Append('>')
                  .Append(t)
                  .Append("</").Append(tag).Append('>');
            }
            return sb.ToString();
        }

        /// <summary>
        /// The element name the serialiser uses for each item of a given list.
        /// Read off the shipped config's own XmlArrayItem attributes.
        /// </summary>
        /// <summary>
        /// Lists whose entries are OBJECTS rather than plain strings. A flat
        /// text editor cannot represent these and must not be offered one.
        /// </summary>
        public static bool IsStructuredList(string setting)
        {
            return string.Equals(setting, "CustomPlanets", StringComparison.Ordinal);
        }

        public static string ItemTagFor(string setting)
        {
            switch (setting)
            {
                case "AdminOnlyCommands":        return "Command";
                case "ModdedPlanetBlacklist":    return "Subtype";
                case "ModdedPlanetExcludeWords": return "Word";
                case "SingularitySubtypes":      return "Subtype";
                case "InnerGenerators":
                case "OuterGenerators":
                case "MoonGenerators":           return "Subtype";
                default:                         return "Subtype";
            }
        }

        /// <summary>
        /// Settings whose text is one of a fixed set, so they get a dropdown
        /// rather than a field somebody can misspell.
        /// </summary>
        public static string[] ChoicesFor(string setting)
        {
            if (string.Equals(setting, "DefaultGpsTheme", StringComparison.Ordinal))
                return new[] { "Temperature", "Monochrome", "Biome" };
            return null;
        }

        private static string PageFor(string name)
        {
            if (name == null) return "General";

            if (name.StartsWith("Singularity", StringComparison.Ordinal)) return "Black Hole";
            if (name.StartsWith("Moon", StringComparison.Ordinal)) return "Moons";
            if (name.StartsWith("Belt", StringComparison.Ordinal) ||
                name.StartsWith("Asteroid", StringComparison.Ordinal)) return "Belts";
            if (name.StartsWith("Water", StringComparison.Ordinal)) return "Water";
            if (name.StartsWith("Gps", StringComparison.Ordinal)) return "GPS";
            if (name.StartsWith("Star", StringComparison.Ordinal) ||
                name.StartsWith("RealStars", StringComparison.Ordinal)) return "Stars";
            if (name.IndexOf("Orbit", StringComparison.Ordinal) >= 0 ||
                name.IndexOf("Inclination", StringComparison.Ordinal) >= 0 ||
                name.IndexOf("Planet", StringComparison.Ordinal) >= 0 ||
                name.IndexOf("FrostLine", StringComparison.Ordinal) >= 0) return "System Layout";

            return "General";
        }

        /// <summary>MaxMoonsPerPlanet -> "Max Moons Per Planet".</summary>
        private static string Humanise(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";

            var sb = new System.Text.StringBuilder(name.Length + 8);
            for (int i = 0; i < name.Length; i++)
            {
                char ch = name[i];
                if (i > 0 && char.IsUpper(ch) && !char.IsUpper(name[i - 1]))
                    sb.Append(' ');
                sb.Append(ch);
            }
            return sb.ToString();
        }

        // ====================================================================
        //  Menu model
        // ====================================================================

        /// <summary>
        /// What kind of control a setting gets.
        ///
        /// Number and TextField were declared here from the first version and
        /// never handled, so every setting that mapped to one was counted as
        /// "skipped" and left out of the menu. List was not even offered: the
        /// generator pools, the blacklists and the admin-command set -- the
        /// most-tuned settings in the mod -- were unreachable from the GUI.
        /// All of them are drawn now.
        /// </summary>
        public enum Widget { Checkbox, Slider, Number, TextField, List, Dropdown, Colour }

        public class Control
        {
            public string Setting;
            public string Label;
            public string Value;
            public Widget Widget;
            public bool   HasRange;
            public double Min;
            public double Max;

            /// <summary>Integer settings must be written back without a decimal
            /// point or the config will not deserialise.</summary>
            public bool Whole;

            /// <summary>Choices for a Dropdown, or null.</summary>
            public string[] Options;

            /// <summary>The element name inside a list body, e.g. "Subtype".</summary>
            public string ItemTag;
        }

        public class Page
        {
            public string Title;
            public List<Control> Controls;
        }
    }
}
