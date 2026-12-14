// ONE SCREEN'S SETTINGS, IN THE BLOCK'S OWN CUSTOM DATA.
//
// The same technique HopelessSystemMap uses (Core/MapOptions.cs), for the same
// reasons: the settings live in their own section, so they survive copy-paste,
// blueprints and multiplayer - Custom Data is synced by the game - and sit
// beside whatever else a player or another mod keeps there, untouched.
//
//   [HopelessWeather]
//   Page=Auto        Auto, Full, Now, Hours, Days, Clock
//   Units=C          C or F
//   Clock=24         24 or 12
//   Colour=Auto      Auto: weather colours. Mono: the block's own ink only.
//   Rose=On          the compass rose on the Now page
//
// The terminal panel writes the same keys through Set, so the panel is a
// convenience over Custom Data and never a second store of the same setting.
// Unknown keys are left alone; a missing key keeps its default.
using System;
using System.Collections.Generic;

namespace HopelessVolumetrics
{
    public enum Page { Auto, Full, Now, Hours, Days, Clock }

    public sealed class ScreenOptions
    {
        public const string Section = "HopelessWeather";

        public Page Page = Page.Auto;
        public bool Fahrenheit;
        public bool TwelveHour;
        public bool Mono;
        public bool Rose = true;

        /// <summary>Anything in the section that could not be read. Logged
        /// once, never silently swallowed: a player who mistypes Units=K should
        /// be told, not left wondering.</summary>
        public readonly List<string> Problems = new List<string>();

        public bool FoundSection;

        public static ScreenOptions Parse(string text)
        {
            var o = new ScreenOptions();
            if (string.IsNullOrEmpty(text)) return o;
            bool inside = false;
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("[", StringComparison.Ordinal)
                    && line.EndsWith("]", StringComparison.Ordinal))
                {
                    inside = string.Equals(
                        line.Substring(1, line.Length - 2).Trim(), Section,
                        StringComparison.OrdinalIgnoreCase);
                    if (inside) o.FoundSection = true;
                    continue;
                }
                if (!inside) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                string v = line.Substring(eq + 1).Trim();
                switch (k)
                {
                    case "page":
                        if (Same(v, "auto") || v.Length == 0) o.Page = Page.Auto;
                        else if (Same(v, "full") || Same(v, "all")) o.Page = Page.Full;
                        else if (Same(v, "now")) o.Page = Page.Now;
                        else if (Same(v, "hours") || Same(v, "hourly")) o.Page = Page.Hours;
                        else if (Same(v, "days") || Same(v, "5day")) o.Page = Page.Days;
                        else if (Same(v, "clock") || Same(v, "time")) o.Page = Page.Clock;
                        else o.Problems.Add("Page=" + v + " is not one of Auto, Full, Now, Hours, Days, Clock");
                        break;
                    case "units":
                        if (Same(v, "c") || Same(v, "celsius") || Same(v, "metric")) o.Fahrenheit = false;
                        else if (Same(v, "f") || Same(v, "fahrenheit")) o.Fahrenheit = true;
                        else o.Problems.Add("Units=" + v + " is not C or F");
                        break;
                    case "clock":
                        if (v == "24") o.TwelveHour = false;
                        else if (v == "12") o.TwelveHour = true;
                        else o.Problems.Add("Clock=" + v + " is not 24 or 12");
                        break;
                    case "colour":
                    case "color":
                        if (Same(v, "auto") || Same(v, "weather")) o.Mono = false;
                        else if (Same(v, "mono") || Same(v, "ink")) o.Mono = true;
                        else o.Problems.Add("Colour=" + v + " is not Auto or Mono");
                        break;
                    case "rose":
                        if (!TryBool(v, out o.Rose))
                            o.Problems.Add("Rose=" + v + " is not on or off");
                        break;
                }
            }
            return o;
        }

        public string PageText()
        {
            switch (Page)
            {
                case Page.Full: return "Full";
                case Page.Now: return "Now";
                case Page.Hours: return "Hours";
                case Page.Days: return "Days";
                case Page.Clock: return "Clock";
            }
            return "Auto";
        }

        static bool Same(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        static bool TryBool(string v, out bool b)
        {
            if (Same(v, "on") || Same(v, "true") || Same(v, "1")
                || Same(v, "yes")) { b = true; return true; }
            if (Same(v, "off") || Same(v, "false") || Same(v, "0")
                || Same(v, "no")) { b = false; return true; }
            b = true;
            return false;
        }

        /// <summary>Change one key inside the section, leaving everything else
        /// in Custom Data exactly as it was. Returns the text unchanged if
        /// anything about it is unexpected - a settings writer that can lose a
        /// player's notes is worse than one that declines.</summary>
        public static string Set(string text, string key, string value)
        {
            try
            {
                text = text ?? "";
                string nl = text.Contains("\r\n") ? "\r\n" : "\n";
                var lines = new List<string>(text.Length == 0
                    ? new string[0]
                    : text.Replace("\r\n", "\n").Split('\n'));
                int start = -1, end = lines.Count;
                for (int i = 0; i < lines.Count; i++)
                {
                    string t = lines[i].Trim();
                    if (!(t.StartsWith("[", StringComparison.Ordinal)
                          && t.EndsWith("]", StringComparison.Ordinal))) continue;
                    if (start < 0 && string.Equals(
                            t.Substring(1, t.Length - 2).Trim(), Section,
                            StringComparison.OrdinalIgnoreCase))
                    { start = i; continue; }
                    if (start >= 0) { end = i; break; }
                }
                string entry = key + "=" + value;
                if (start < 0)
                {
                    while (lines.Count > 0
                           && lines[lines.Count - 1].Trim().Length == 0)
                        lines.RemoveAt(lines.Count - 1);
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
                    if (eq <= 0 || !string.Equals(t.Substring(0, eq).Trim(),
                            key, StringComparison.OrdinalIgnoreCase)) continue;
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

        /// <summary>What a screen gets when its Custom Data says nothing, ready
        /// to paste.</summary>
        public static string Template()
        {
            return "[" + Section + "]\nPage=Auto\nUnits=C\nClock=24\n"
                 + "Colour=Auto\nRose=On\n";
        }
    }
}
