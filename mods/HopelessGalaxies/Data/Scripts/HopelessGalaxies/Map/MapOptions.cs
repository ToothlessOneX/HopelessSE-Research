// A MAP SCREEN'S SETTINGS, IN THE BLOCK'S CUSTOM DATA.
//
// The technique is ProceduralSystems v2's (Galaxy/MapOptions.cs and
// MapOptionsWriter.cs), taken and rewritten for v3's settings: the options live
// in their own section of Custom Data, so they survive copy-paste, blueprints and
// multiplayer (Custom Data is synced by the game), and they sit beside whatever
// else a player or another mod keeps there without touching it.
//
//   [ProcSys3Map]
//   View=Auto        Auto follows the system you are in, and shows the ground
//                    when the screen is near it; Galaxy; Ground; S12 to pin a
//                    system; S12-p3 to pin a visited body's globe
//   Tilt=35          degrees above the galactic plane, 10..90 (90 = straight down)
//   Spin=4           degrees a second the galaxy view turns when nobody touches it
//   Labels=2         0 none, 1 few, 2 normal, 3 many
//   Globe=Shaded     Shaded (a picture), or Contour (lines only, no generated texture)
//
// Unknown keys are ignored; a missing key keeps its default. The writer changes
// only the key it is asked to, inside this section, and returns the text it was
// given unchanged if anything about it is unexpected.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HopelessGalaxies.Core;

namespace HopelessGalaxies.Map
{
    public sealed class MapOptions
    {
        public const string Section = "HopelessGalaxies";

        public const int ViewAuto = -1, ViewGalaxy = -2, ViewGround = -3;
        public int View = ViewAuto;          // or a system index
        /// <summary>"S12-p3" when View= names a body; View is then that body's system.</summary>
        public string BodyName;
        public bool GlobeContour;
        public double TiltDeg = 35;
        public double SpinDeg = 4;
        public int Labels = 2;

        public static MapOptions Parse(string text, int systems)
        {
            var o = new MapOptions();
            if (string.IsNullOrEmpty(text)) return o;
            bool inside = false;
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    inside = string.Equals(line.Substring(1, line.Length - 2).Trim(), Section, StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inside) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim().ToLowerInvariant(), v = line.Substring(eq + 1).Trim();
                double d;
                switch (k)
                {
                    case "view":
                        if (v.Equals("auto", StringComparison.OrdinalIgnoreCase)) o.View = ViewAuto;
                        else if (v.Equals("galaxy", StringComparison.OrdinalIgnoreCase)) o.View = ViewGalaxy;
                        else if (v.Equals("ground", StringComparison.OrdinalIgnoreCase)) o.View = ViewGround;
                        else { int s = StarIndex.Parse(v, systems); o.View = s >= 0 ? s : ViewAuto; o.BodyName = s >= 0 ? BodyPart(v, s) : null; }
                        break;
                    case "tilt":
                        if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) o.TiltDeg = Math.Max(10, Math.Min(90, d));
                        break;
                    case "spin":
                        if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) o.SpinDeg = Math.Max(-30, Math.Min(30, d));
                        break;
                    case "globe":
                        o.GlobeContour = v.Equals("contour", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "labels":
                        int l; if (int.TryParse(v, out l)) o.Labels = Math.Max(0, Math.Min(3, l));
                        break;
                }
            }
            return o;
        }

        public static string ViewText(int view)
        {
            return view == ViewGalaxy ? "Galaxy" : view == ViewGround ? "Ground" : view >= 0 ? "S" + view : "Auto";
        }

        /// <summary>
        /// "S12-p3" from "s12-P3" and the like: the catalogue's own spelling
        /// (Catalogue.cs: "S" + system + "-" + p|m + index), or null when the
        /// text after the dash is not a body.
        /// </summary>
        static string BodyPart(string v, int system)
        {
            int dash = v.IndexOf('-');
            if (dash < 0 || dash + 2 > v.Length) return null;
            string rest = v.Substring(dash + 1).Trim();
            if (rest.Length < 2) return null;
            char k = char.ToLowerInvariant(rest[0]);
            int n;
            if ((k != 'p' && k != 'm') || !int.TryParse(rest.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out n)) return null;
            return "S" + system + "-" + k + n;
        }

        /// <summary>
        /// Set one key in our section, creating the section if it is not there.
        /// Everything outside the section, and every other key inside it, is left
        /// exactly as it was -- including the line endings the text already uses.
        /// </summary>
        public static string Set(string text, string key, string value)
        {
            try
            {
                text = text ?? "";
                string nl = text.Contains("\r\n") ? "\r\n" : "\n";
                var lines = new List<string>(text.Length == 0 ? new string[0] : text.Replace("\r\n", "\n").Split('\n'));
                int start = -1, end = lines.Count;
                for (int i = 0; i < lines.Count; i++)
                {
                    string t = lines[i].Trim();
                    if (!(t.StartsWith("[") && t.EndsWith("]"))) continue;
                    if (start < 0 && string.Equals(t.Substring(1, t.Length - 2).Trim(), Section, StringComparison.OrdinalIgnoreCase)) { start = i; continue; }
                    if (start >= 0) { end = i; break; }
                }
                string entry = key + "=" + value;
                if (start < 0)
                {
                    while (lines.Count > 0 && lines[lines.Count - 1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
                    if (lines.Count > 0) lines.Add("");
                    lines.Add("[" + Section + "]");
                    lines.Add(entry);
                    return string.Join(nl, lines.ToArray());
                }
                bool done = false;
                for (int i = start + 1; i < end; i++)
                {
                    string t = lines[i].Trim();
                    int eq = t.IndexOf('=');
                    if (eq <= 0 || !string.Equals(t.Substring(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!done) { lines[i] = entry; done = true; }
                    else { lines.RemoveAt(i); i--; end--; }            // a duplicate key would win on read; keep one
                }
                if (!done)
                {
                    int at = end;
                    while (at > start + 1 && lines[at - 1].Trim().Length == 0) at--;   // before trailing blank lines
                    lines.Insert(at, entry);
                }
                return string.Join(nl, lines.ToArray());
            }
            catch (Exception) { return text; }
        }

        public static string F(double d) { return d.ToString("0.#", CultureInfo.InvariantCulture); }
    }
}
