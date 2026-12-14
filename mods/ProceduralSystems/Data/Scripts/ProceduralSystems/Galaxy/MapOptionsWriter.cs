using System;
using System.Collections.Generic;
using System.Globalization;

namespace ProceduralSystems
{
    /// <summary>
    /// Writes back into the same Custom Data that MapOptions reads.
    ///
    /// WHY THE TERMINAL GUI EDITS TEXT INSTEAD OF KEEPING ITS OWN STATE
    ///
    /// The obvious way to add checkboxes to a block is to store their values in
    /// a component on the block and sync it. That would give this mod a second
    /// source of truth for the same five settings, and the two would disagree
    /// within a week: a player edits Custom Data, the checkbox still shows the
    /// old value, one of them wins on next load and nobody can tell which.
    ///
    /// So the controls are a FRONT END ON THE TEXT. Every getter parses the
    /// block's Custom Data, every setter rewrites one key in it. Consequences,
    /// all of them good:
    ///
    ///   * Screens configured by hand before this existed keep working, and
    ///     their settings show up correctly in the new controls.
    ///   * Custom Data is already synchronised by the game, so multiplayer
    ///     needs no message, no channel and no server code.
    ///   * The surface script already re-reads Custom Data twice a second, so
    ///     a checkbox takes effect without anything being wired to it.
    ///   * Nothing new is persisted, so a world saved with this build loads
    ///     fine on the one before it.
    ///
    /// WHAT MAKES THIS FILE DANGEROUS, AND HOW THAT IS HANDLED
    ///
    /// Custom Data is a SHARED text box. Other mods keep their settings in it,
    /// players keep notes in it. A writer that is careless with the lines it
    /// does not understand will silently eat somebody else's configuration, and
    /// the player will blame whichever mod broke first.
    ///
    /// So the rules here are deliberately narrow:
    ///
    ///   * Only lines inside our own section are ever touched.
    ///   * Our section ends exactly where MapOptions says it ends -- at the
    ///     next [Section] header, or at the end of the text.
    ///   * Keys inside our section that we do not recognise are preserved.
    ///   * The marker's original spelling is preserved: a player who wrote
    ///     [ProcSysMap] does not get it silently rewritten to ProcSysMap.
    ///   * Line endings are preserved. The game's text box produces CRLF.
    ///
    /// Nothing here throws. It runs from a terminal control setter, and an
    /// exception there is a broken block panel with no explanation on it.
    /// </summary>
    public static class MapOptionsWriter
    {
        /// <summary>
        /// Set one key inside our section, creating the section if needed.
        /// A null or empty value REMOVES the key rather than writing a blank.
        /// </summary>
        public static string Set(string customData, string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return customData ?? "";

            try
            {
                bool crlf;
                List<string> lines = Split(customData, out crlf);

                int start, end;      // start = marker line index, end = one past our last line
                string marker;
                bool found = Locate(lines, out start, out end, out marker);

                if (!found)
                {
                    // Nothing to change, and nothing worth creating.
                    if (string.IsNullOrEmpty(value)) return Join(lines, crlf);

                    if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length != 0)
                        lines.Add("");
                    lines.Add(MapOptions.Marker);
                    lines.Add(key + "=" + value);
                    return Join(lines, crlf);
                }

                // Remove EVERY existing occurrence of the key within our
                // section, not just the first. MapOptions applies lines in
                // order, so a duplicate left behind further down would win and
                // the control would appear not to work.
                for (int i = end - 1; i > start; i--)
                {
                    if (KeyOf(lines[i]) == null) continue;
                    if (!string.Equals(KeyOf(lines[i]), key, StringComparison.OrdinalIgnoreCase)) continue;
                    lines.RemoveAt(i);
                    end--;
                }

                if (!string.IsNullOrEmpty(value))
                {
                    // Insert at the end of our section, skipping back over any
                    // blank lines so the key does not land after a gap.
                    int at = end;
                    while (at - 1 > start && lines[at - 1].Trim().Length == 0) at--;
                    lines.Insert(at, key + "=" + value);
                }

                return Join(lines, crlf);
            }
            catch
            {
                // Whatever went wrong, the player's text is worth more than our
                // setting. Hand back exactly what came in.
                return customData ?? "";
            }
        }

        /// <summary>
        /// Delete our whole section, leaving every other line untouched.
        /// This is what the Reset button does.
        /// </summary>
        public static string RemoveSection(string customData)
        {
            try
            {
                bool crlf;
                List<string> lines = Split(customData, out crlf);

                int start, end;
                string marker;
                if (!Locate(lines, out start, out end, out marker)) return Join(lines, crlf);

                lines.RemoveRange(start, end - start);

                // A section removed from the middle can leave a double blank.
                while (start > 0 && start < lines.Count &&
                       lines[start].Trim().Length == 0 && lines[start - 1].Trim().Length == 0)
                    lines.RemoveAt(start);

                // And a trailing blank at the very end.
                while (lines.Count > 0 && lines[lines.Count - 1].Trim().Length == 0)
                    lines.RemoveAt(lines.Count - 1);

                return Join(lines, crlf);
            }
            catch
            {
                return customData ?? "";
            }
        }

        /// <summary>
        /// True when the text already addresses this script. Used to decide
        /// whether the Reset button has anything to do.
        /// </summary>
        public static bool HasSection(string customData)
        {
            bool crlf;
            int s, e;
            string m;
            return Locate(Split(customData, out crlf), out s, out e, out m);
        }

        // ------------------------------------------------------------------
        //  The section boundaries. These rules MUST match MapOptions.Parse.
        //  If the two ever disagree, the controls edit lines the script is not
        //  reading, which looks exactly like the controls being broken.
        // ------------------------------------------------------------------

        private static bool Locate(List<string> lines, out int start, out int end, out string marker)
        {
            start = -1;
            end = -1;
            marker = MapOptions.Marker;

            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;

                if (start < 0)
                {
                    string bare = line.Trim('[', ']').Trim();
                    if (string.Equals(bare, MapOptions.Marker, StringComparison.OrdinalIgnoreCase))
                    {
                        start = i;
                        marker = lines[i];     // keep the player's spelling
                    }
                    continue;
                }

                // A different mod's section header ends ours.
                if (line.StartsWith("[", StringComparison.Ordinal) &&
                    line.EndsWith("]", StringComparison.Ordinal))
                {
                    end = i;
                    return true;
                }
            }

            if (start < 0) return false;
            end = lines.Count;
            return true;
        }

        /// <summary>The key part of a Key=Value line, or null if it is not one.</summary>
        private static string KeyOf(string line)
        {
            if (line == null) return null;
            string t = line.Trim();
            if (t.Length == 0) return null;
            if (t.StartsWith("[", StringComparison.Ordinal)) return null;
            int eq = t.IndexOf('=');
            if (eq <= 0) return null;
            return t.Substring(0, eq).Trim();
        }

        private static List<string> Split(string s, out bool crlf)
        {
            crlf = s != null && s.IndexOf("\r\n", StringComparison.Ordinal) >= 0;
            var list = new List<string>();
            if (string.IsNullOrEmpty(s)) return list;
            list.AddRange(s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'));
            return list;
        }

        private static string Join(List<string> lines, bool crlf)
        {
            return string.Join(crlf ? "\r\n" : "\n", lines.ToArray());
        }

        // ------------------------------------------------------------------
        //  Value formatting. Kept here so the controls and the parser cannot
        //  drift apart on what "on" or a zoom number looks like.
        // ------------------------------------------------------------------

        public const string KeyBody = "Body";
        public const string KeyZoom = "Zoom";
        public const string KeyCycle = "Cycle";
        public const string KeyFaction = "ShowFaction";
        public const string KeyDensity = "Density";
        public const string KeyOthers = "ShowOthers";

        public static string OnOff(bool on) { return on ? "on" : "off"; }

        /// <summary>
        /// Metres per pixel, written so MapOptions.Parse reads it back exactly.
        /// InvariantCulture on purpose: a player on a German client writing
        /// 25000,5 produces a number this mod cannot read on an English one,
        /// and the block would travel between them in a blueprint.
        /// </summary>
        public static string Metres(double metresPerPixel)
        {
            if (metresPerPixel <= 0.0) return "fit";
            return metresPerPixel.ToString("0.###", CultureInfo.InvariantCulture);
        }

        public static string Count(int n)
        {
            return n.ToString(CultureInfo.InvariantCulture);
        }
    }
}
