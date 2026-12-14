// A MAP SCREEN'S SETTINGS, IN THE BLOCK'S CUSTOM DATA.
//
// ProcSys v2's technique (Galaxy/MapOptions.cs + MapOptionsWriter.cs), via v3: the options live in their
// own section of Custom Data, so they survive copy-paste, blueprints and multiplayer (Custom Data is
// synced by the game), and sit beside whatever else a player or another mod keeps there untouched.
//
//   [SystemMap]
//   View=Auto        Auto: the whole system, and the ground chart when the screen is near a planet's
//                    surface. System: the whole system always. Ground: the ground chart always.
//                    A planet's name (EarthLike, Mars ...): that planet and its moons.
//                    Chart:<name>: that planet's whole surface as a contour chart.
//   Tilt=35          degrees above the system's plane, 10..90 (90 = straight down)
//   Spin=0           degrees a second the view turns when nobody touches it
//   Labels=2         0 none, 1 few, 2 normal, 3 many
//
// Unknown keys are ignored; a missing key keeps its default. The writer changes only the key it is asked
// to, inside this section, and returns the text unchanged if anything about it is unexpected.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace HopelessSystemMap.Core
{
    public enum ViewMode { Auto, System, Ground, Body, Chart }

    public sealed class MapOptions
    {
        public const string Section = "SystemMap";

        public ViewMode View = ViewMode.Auto;
        public string BodyName;              // View=Body and View=Chart: the planet named
        public double TiltDeg = 35;
        public double SpinDeg = 0;
        public int Labels = 2;

        public static MapOptions Parse(string text)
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
                        if (v.Length == 0 || v.Equals("auto", StringComparison.OrdinalIgnoreCase)) o.View = ViewMode.Auto;
                        else if (v.Equals("system", StringComparison.OrdinalIgnoreCase) || v.Equals("all", StringComparison.OrdinalIgnoreCase)) o.View = ViewMode.System;
                        else if (v.Equals("ground", StringComparison.OrdinalIgnoreCase)) o.View = ViewMode.Ground;
                        else if (v.StartsWith("chart:", StringComparison.OrdinalIgnoreCase) && v.Length > 6) { o.View = ViewMode.Chart; o.BodyName = v.Substring(6).Trim(); }
                        else { o.View = ViewMode.Body; o.BodyName = v; }
                        break;
                    case "tilt":
                        if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) o.TiltDeg = Math.Max(10, Math.Min(90, d));
                        break;
                    case "spin":
                        if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) o.SpinDeg = Math.Max(-30, Math.Min(30, d));
                        break;
                    case "labels":
                        int l; if (int.TryParse(v, out l)) o.Labels = Math.Max(0, Math.Min(3, l));
                        break;
                }
            }
            return o;
        }

        public string ViewText()
        {
            switch (View)
            {
                case ViewMode.System: return "System";
                case ViewMode.Ground: return "Ground";
                case ViewMode.Body: return BodyName ?? "Auto";
                case ViewMode.Chart: return "Chart:" + (BodyName ?? "");
                default: return "Auto";
            }
        }

        public bool SameView(MapOptions o)
        {
            return o != null && o.View == View && string.Equals(o.BodyName ?? "", BodyName ?? "", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Set one key in our section, creating the section if it is not there. Everything outside the section,
        /// and every other key inside it, is left exactly as it was -- line endings included.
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
                    else { lines.RemoveAt(i); i--; end--; }
                }
                if (!done)
                {
                    int at = end;
                    while (at > start + 1 && lines[at - 1].Trim().Length == 0) at--;
                    lines.Insert(at, entry);
                }
                return string.Join(nl, lines.ToArray());
            }
            catch (Exception) { return text; }
        }

        public static string F(double d) { return d.ToString("0.#", CultureInfo.InvariantCulture); }
    }
}
