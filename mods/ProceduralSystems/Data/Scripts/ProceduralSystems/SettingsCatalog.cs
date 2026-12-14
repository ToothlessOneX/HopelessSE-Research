using System;
using System.Collections.Generic;
using Sandbox.ModAPI;

namespace ProceduralSystems
{
    /// <summary>
    /// A machine-readable description of every setting: its name, its type, its
    /// current value, and -- for the numeric ones -- the range it is allowed to
    /// take.
    ///
    /// WHY THIS EXISTS, AND WHY IT IS BUILT THE WAY IT IS
    ///
    /// A settings UI needs to know three things about each setting: what it is
    /// called, what kind of control to draw, and what the limits are. All three
    /// facts are already written down somewhere in this mod. The temptation is
    /// to write them down a second time, in a table, next to the UI code.
    ///
    /// That table would be wrong within one release. Somebody adds a setting and
    /// forgets the table. Somebody widens a range in Validate() and the slider
    /// keeps the old one. The table cannot be tested against reality, because it
    /// IS the reality as far as the UI is concerned, so the drift is silent.
    ///
    /// So nothing here is written down twice:
    ///
    ///   NAMES and VALUES come from the serialiser. ConfigIO already round-trips
    ///   the config through MyAPIGateway.Utilities.SerializeToXML and walks the
    ///   element names to find settings a player's file is missing. The same
    ///   walk, over the same string, yields every setting that exists -- because
    ///   "what the serialiser emits" is the definition of what a setting is.
    ///   A new field appears here the moment it appears in the config, with no
    ///   edit to this file.
    ///
    ///   RANGES come from the clamp calls. ModConfig.Validate already states
    ///   every bound, because it already enforces every bound. ClampInt,
    ///   ClampFloat and ClampDouble now report what they were asked to enforce.
    ///   A range recorded here is therefore the range that is actually applied,
    ///   not a copy of it, and widening a bound in Validate widens the slider in
    ///   the same edit.
    ///
    ///   TYPES are read off the serialised value, not declared. "true"/"false"
    ///   is a checkbox, digits are a spinner, digits with a point are a slider.
    ///
    /// There is no reflection anywhere in this. System.Reflection is not on the
    /// Space Engineers modding whitelist, and naming a type that is not
    /// whitelisted is not a runtime problem -- it is a compile error inside the
    /// game, which means MOD_CRITICAL_ERROR and the mod not loading for anybody.
    ///
    /// NOTHING HERE CHANGES BEHAVIOUR. It only describes. The catalog is built
    /// on demand and is never consulted by generation, so a bug in this file can
    /// make a menu wrong; it cannot make a world wrong.
    /// </summary>
    public static class SettingsCatalog
    {
        public enum Kind { Bool, Int, Real, Text, List }

        public struct Entry
        {
            public string Name;
            public Kind   Type;
            public string Value;      // as serialised, culture-invariant
            public bool   HasRange;
            public double Min;
            public double Max;
        }

        // ====================================================================
        //  Ranges, recorded by the clamp calls that enforce them
        // ====================================================================
        //
        // Bounds are recorded per Validate() run, and some of them are DERIVED:
        // MaxPlanets cannot go below MinPlanets, FrostLineIndex cannot exceed
        // MaxPlanets - 1. Recording at call time is what captures that -- the
        // range a slider should offer really is the one that applies to the
        // config as it currently stands, not some notional static pair.
        //
        // Cleared at the start of each run so a range can never outlive the
        // config it was computed for.

        private static readonly Dictionary<string, double[]> Ranges =
            new Dictionary<string, double[]>(StringComparer.Ordinal);

        internal static void BeginValidation()
        {
            Ranges.Clear();
        }

        internal static void RecordRange(string name, double lo, double hi)
        {
            if (string.IsNullOrEmpty(name)) return;
            Ranges[name] = new double[] { lo, hi };
        }

        /// <summary>The bounds actually enforced for a setting, if it has any.</summary>
        public static bool TryGetRange(string name, out double lo, out double hi)
        {
            double[] r;
            if (name != null && Ranges.TryGetValue(name, out r)) { lo = r[0]; hi = r[1]; return true; }
            lo = 0.0; hi = 0.0;
            return false;
        }

        public static int RangeCount { get { return Ranges.Count; } }

        // ====================================================================
        //  The catalog itself
        // ====================================================================

        /// <summary>
        /// Describe every setting the config serialises.
        ///
        /// Returns an empty list rather than throwing if anything goes wrong.
        /// This feeds a menu; a menu that is missing is a nuisance, and an
        /// exception thrown out of a session component is a crash.
        /// </summary>
        public static List<Entry> Build(string configXml)
        {
            var list = new List<Entry>();
            if (string.IsNullOrEmpty(configXml)) return list;

            try
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);

                // A SETTING IS A DIRECT CHILD OF THE ROOT. NOTHING DEEPER IS.
                //
                // This used to be a name blacklist -- skip "ModConfig", skip
                // "string", skip "int" -- and it was wrong twice over. The root
                // element is not called ModConfig, it is called
                // ProceduralSystemsConfig (see the XmlRoot attribute), so the
                // root was offered to the menu AS A SETTING, classified as a
                // list because its body has angle brackets in it. And the item
                // elements inside the lists are called Command, Subtype and
                // Word rather than "string", so those were offered too -- an
                // entry named Subtype that would silently rewrite the first
                // singularity subtype.
                //
                // Depth is the actual rule, so use depth. Descend into the root,
                // record its direct children, and SKIP EACH CHILD'S BODY so
                // nothing nested is ever looked at. That is exact regardless of
                // what anything is named, today or after the next field is
                // added.
                bool haveRoot = false;

                int i = 0;
                while (i < configXml.Length)
                {
                    int open = configXml.IndexOf('<', i);
                    if (open < 0 || open + 1 >= configXml.Length) break;

                    char c = configXml[open + 1];
                    if (c == '/' || c == '?' || c == '!')          // close, decl, comment
                    {
                        i = open + 1;
                        continue;
                    }
                    if (!char.IsLetter(c) && c != '_')
                    {
                        i = open + 1;
                        continue;
                    }

                    int nameEnd = open + 1;
                    while (nameEnd < configXml.Length &&
                           (char.IsLetterOrDigit(configXml[nameEnd]) || configXml[nameEnd] == '_'))
                        nameEnd++;

                    string name = configXml.Substring(open + 1, nameEnd - open - 1);

                    // Self-closing (<Foo />) means an empty collection.
                    int tagEnd = configXml.IndexOf('>', nameEnd);
                    if (tagEnd < 0) break;
                    bool selfClosing = configXml[tagEnd - 1] == '/';

                    // The first element is the root, whatever it is called.
                    // Step INSIDE it rather than recording it.
                    if (!haveRoot)
                    {
                        haveRoot = true;
                        if (selfClosing) break;      // an empty config has no settings
                        i = tagEnd + 1;
                        continue;
                    }

                    string value;
                    int afterElement;
                    if (selfClosing)
                    {
                        value = "";
                        afterElement = tagEnd + 1;
                    }
                    else
                    {
                        string closeTag = "</" + name + ">";
                        int close = configXml.IndexOf(closeTag, tagEnd, StringComparison.Ordinal);
                        if (close < 0) { i = tagEnd + 1; continue; }
                        value = configXml.Substring(tagEnd + 1, close - tagEnd - 1);
                        afterElement = close + closeTag.Length;
                    }

                    if (seen.Add(name))
                    {
                        var e = new Entry();
                        e.Name = name;
                        e.Value = value;
                        e.Type = Classify(value, selfClosing);

                        double lo, hi;
                        if (TryGetRange(name, out lo, out hi))
                        {
                            e.HasRange = true;
                            e.Min = lo;
                            e.Max = hi;
                        }

                        list.Add(e);
                    }

                    // Past the whole element, so its children are never seen.
                    i = afterElement;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Settings catalog could not be built -- the menu will be empty", ex);
                return new List<Entry>();
            }

            return list;
        }

        /// <summary>
        /// Return a copy of <paramref name="config"/> with one setting changed.
        ///
        /// WHY IT GOES THROUGH XML RATHER THAN ASSIGNING THE FIELD
        ///
        /// Assigning the field needs a name-to-field table: 88 entries, written
        /// by hand, that nothing can check. Add a setting and forget the table
        /// and its control silently does nothing when you drag it -- the worst
        /// kind of bug, because the menu looks like it worked.
        ///
        /// Serialising, replacing one element and deserialising needs no table
        /// at all. It reaches every setting the config has, including ones added
        /// after this file was last touched, and a name that does not exist
        /// fails loudly here instead of silently doing nothing in game.
        ///
        /// The replacement is NOT a regex. It reuses the same walk Build() uses,
        /// so it matches a real top-level element and cannot be fooled by the
        /// same text appearing inside a value or a comment.
        ///
        /// Returns null if the setting could not be found or the result would
        /// not deserialise -- callers must treat null as "leave the config
        /// alone", never as "use defaults".
        /// </summary>
        /// <param name="raw">
        /// When true the value is spliced in WITHOUT XML-escaping it, which is
        /// how a list setting is written: its body is elements, not text.
        /// Escaping a list body would store the literal string
        /// "&amp;lt;Subtype&amp;gt;Mars..." as a single entry and the pool would
        /// silently contain one planet named after its own markup.
        ///
        /// Raw is not a hole in the validation. The result is deserialised
        /// before it is returned either way, so malformed XML produces null and
        /// a log line rather than a broken config.
        /// </param>
        public static ModConfig Apply(ModConfig config, string name, string newValue,
                                      bool raw = false)
        {
            if (config == null || string.IsNullOrEmpty(name)) return null;

            try
            {
                string xml = MyAPIGateway.Utilities.SerializeToXML(config);
                if (string.IsNullOrEmpty(xml)) return null;

                string edited = Splice(xml, name, newValue, raw);
                if (edited == null)
                {
                    Log.Error("Settings menu tried to change '" + name + "', which the config " +
                              "does not contain. Nothing was changed.");
                    return null;
                }

                ModConfig result = MyAPIGateway.Utilities.SerializeFromXML<ModConfig>(edited);
                if (result == null)
                {
                    Log.Error("Setting '" + name + "' to '" + newValue + "' produced a config that " +
                              "would not parse. Nothing was changed.");
                    return null;
                }

                return result;
            }
            catch (Exception ex)
            {
                Log.Error("Could not change setting '" + name + "'. Nothing was changed.", ex);
                return null;
            }
        }

        /// <summary>
        /// Byte range of the TEXT INSIDE the first element with this name.
        /// Shares Build()'s scanning rules so the two can never disagree about
        /// what counts as an element.
        /// </summary>
        /// <summary>
        /// Replace one top-level element's body, in the serialised config.
        ///
        /// SEPARATE FROM Apply BECAUSE THIS IS THE PART THAT CAN BE WRONG.
        /// Apply cannot run outside the game -- it needs MyAPIGateway to
        /// serialise -- so for as long as the string surgery lived inside it,
        /// nothing tested the surgery. That is how an empty list stayed
        /// un-settable from the menu through every release that had one: the
        /// regression harness could reach the code only through a method that
        /// throws on the first line.
        ///
        /// Returns null if the element is not there. Never throws.
        /// </summary>
        internal static string Splice(string xml, string name, string newValue, bool raw)
        {
            if (string.IsNullOrEmpty(xml) || string.IsNullOrEmpty(name)) return null;

            // An EMPTY list serialises as <Name />, which has no body to splice
            // into. Build() already knows that shape -- it is how a list is
            // recognised at all -- but this half only looked for
            // <Name>...</Name> and reported the setting as missing.
            //
            // The effect was that the FIRST entry could never be added to any
            // empty list from the menu. ModdedPlanetBlacklist ships empty, so
            // it could never be used from the menu at all: the field accepted
            // what you typed, nothing changed, and the only trace was one ERROR
            // line in a log. A subscriber hit exactly that.
            xml = ExpandEmptyElement(xml, name);

            int open, close;
            if (!FindElementBody(xml, name, out open, out close)) return null;

            string body = raw ? newValue : Escape(newValue);
            return xml.Substring(0, open) + body + xml.Substring(close);
        }

        /// <summary>
        /// Rewrite &lt;Name /&gt; as &lt;Name&gt;&lt;/Name&gt; so a body can be put in it.
        ///
        /// Character scan rather than a regex: System.Text.RegularExpressions
        /// is not on the Space Engineers whitelist, so a regex here compiles
        /// offline and fails in the game.
        ///
        /// The name has to be followed by whitespace, '/' or '&gt;' before it
        /// counts. Without that check &lt;Seed /&gt; would match inside
        /// &lt;SeedSource /&gt; and the wrong element would be rewritten.
        /// </summary>
        private static string ExpandEmptyElement(string xml, string name)
        {
            string opening = "<" + name;
            int i = 0;

            while (true)
            {
                i = xml.IndexOf(opening, i, StringComparison.Ordinal);
                if (i < 0) return xml;

                int after = i + opening.Length;
                if (after >= xml.Length) return xml;

                char c = xml[after];
                if (c != ' ' && c != '\t' && c != '\r' && c != '\n' &&
                    c != '/' && c != '>')
                {
                    i = after;                       // a longer name, keep looking
                    continue;
                }

                int end = xml.IndexOf('>', after);
                if (end <= 0) return xml;

                // Already has a body: leave it exactly as it is.
                if (xml[end - 1] != '/') return xml;

                return xml.Substring(0, i) + "<" + name + "></" + name + ">" +
                       xml.Substring(end + 1);
            }
        }

        private static bool FindElementBody(string xml, string name, out int open, out int close)
        {
            open = close = -1;
            string tag = "<" + name + ">";
            int i = xml.IndexOf(tag, StringComparison.Ordinal);
            if (i < 0) return false;

            int end = xml.IndexOf("</" + name + ">", i + tag.Length, StringComparison.Ordinal);
            if (end < 0) return false;

            open = i + tag.Length;
            close = end;
            return true;
        }

        /// <summary>XML-escape a scalar. Values here are numbers and booleans in
        /// practice, but a text setting must not be able to break the document.</summary>
        private static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        /// <summary>
        /// What control this setting wants, read off the serialised value.
        ///
        /// Order matters. "true" parses as neither int nor real, so bool has to
        /// be tested first anyway, but stating it explicitly stops a later edit
        /// from reordering these into a subtle bug.
        /// </summary>
        private static Kind Classify(string value, bool selfClosing)
        {
            if (selfClosing) return Kind.List;
            if (value == null) return Kind.Text;

            // A container: its content is more elements, not a scalar.
            if (value.IndexOf('<') >= 0) return Kind.List;

            string t = value.Trim();
            if (t.Length == 0) return Kind.Text;

            if (t == "true" || t == "false") return Kind.Bool;

            // Culture-invariant on purpose. The serialiser writes invariant, and
            // a player on a comma-decimal locale must not get a different menu.
            int iv;
            if (int.TryParse(t, System.Globalization.NumberStyles.Integer,
                             System.Globalization.CultureInfo.InvariantCulture, out iv))
                return Kind.Int;

            double dv;
            if (double.TryParse(t, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out dv))
                return Kind.Real;

            return Kind.Text;
        }
    }
}
