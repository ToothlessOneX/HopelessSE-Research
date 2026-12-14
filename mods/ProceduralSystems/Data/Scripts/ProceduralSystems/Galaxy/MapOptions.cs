using System;
using System.Globalization;

namespace ProceduralSystems
{
    /// <summary>
    /// What a player can tell one map screen to do, written in the block's
    /// Custom Data.
    ///
    /// WHY A TEXT BOX AND NOT JUST TOUCH
    ///
    /// Because touch is optional and this mod does not have dependencies. If
    /// the only way to aim the map were to reach out and touch it, then every
    /// player without the touch mod would get a screen they can look at and
    /// not use -- and "install this other mod or the feature is decoration" is
    /// exactly the bargain this mod refuses to make everywhere else.
    ///
    /// So Custom Data is the floor, touch is the ceiling, and the two agree:
    /// a touch selects a body, and pinning one here does the same thing
    /// permanently.
    ///
    /// FORMAT
    ///
    ///     ProcSysMap
    ///     Body=Kepler II
    ///     Zoom=fit
    ///     Cycle=on
    ///
    /// The first line is a marker, so a block already carrying somebody else's
    /// script config is left alone rather than half-read. Unknown keys are
    /// ignored on purpose: another mod's block settings living in the same box
    /// must not turn this into an error message on the glass.
    /// </summary>
    public class MapOptions
    {
        public const string Marker = "ProcSysMap";

        /// <summary>
        /// Body to keep in the info panel, by name. Empty means "no pin".
        /// Matched case-insensitively, and on a prefix, so a player typing
        /// "kepler" gets Kepler II rather than nothing.
        /// </summary>
        public string PinnedBody = "";

        /// <summary>
        /// Metres per pixel, or 0 for "fit the whole system".
        /// </summary>
        public double Zoom;

        /// <summary>
        /// Step the info panel through the bodies on a timer.
        ///
        /// On by default, and that default matters: without touch and without
        /// a pin, a still map with a blank panel is all a player would ever
        /// see. Turning it off is for someone who has picked a body and wants
        /// it to stay picked.
        /// </summary>
        public bool Cycle = true;

        /// <summary>
        /// Draw faction-mates on this screen.
        ///
        /// OFF by default, and that default is the point. A screen showing
        /// where your faction is happens to be a screen showing where your
        /// faction is to anybody standing in front of it, and that is a choice
        /// for whoever builds the block rather than something a mod update
        /// turns on for everyone.
        ///
        /// Your own marker is not gated by this. Knowing where you are tells
        /// a bystander nothing they could not learn by looking up.
        /// </summary>
        public bool ShowFaction;

        /// <summary>
        /// Draw planets this mod did not place: Real Solar Systems, gas giants,
        /// anything hand-built or from the editor.
        ///
        /// ON by default, because a map that silently omits a planet you can
        /// see out of the window is worse than no map. The switch exists for
        /// the opposite case: on a world with a large hand-built system, the
        /// foreign bodies can outnumber ours badly enough to bury them, and
        /// somebody running this mod's system wants to look at this mod's
        /// system.
        /// </summary>
        public bool ShowOthers = true;

        /// <summary>
        /// Draw the ground around this block as a contour chart instead of the
        /// system. Off by default: the system map is what the block is for, and
        /// the chart only means anything when the block is on a planet.
        /// </summary>
        public bool Relief;

        /// <summary>
        /// How solid the map's own background is, 1 to 4.
        ///
        /// FOR TRANSPARENT PANELS. A transparent LCD composites everything
        /// drawn on it over the block behind, and the map was written assuming
        /// it owned an opaque surface -- mounted on a battery, the charge
        /// segments glow straight through the middle of the system.
        ///
        /// A script cannot turn the block opaque. What it can do is paint its
        /// background more than once: each pass blends again, so the ground
        /// builds up and whatever is behind it fades. Two is usually enough to
        /// read a busy block through; four is nearly solid.
        ///
        /// Default 1, which is exactly what an opaque panel has always done.
        /// Raising it costs one sprite per extra pass and nothing else.
        /// </summary>
        public int Density = 1;

        /// <summary>True when the Custom Data actually addressed this script.</summary>
        public bool Present;

        /// <summary>
        /// Parse, forgivingly. Never throws: this runs on text a player types
        /// by hand, into a box shared with every other mod, and an exception
        /// here would take the whole screen down.
        /// </summary>
        public static MapOptions Parse(string customData)
        {
            var o = new MapOptions();
            if (string.IsNullOrEmpty(customData)) return o;

            string[] lines = customData.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

            bool inSection = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;

                // The marker may be bare or bracketed -- players write both,
                // and refusing one of them is a support question, not a rule.
                string bare = line.Trim('[', ']').Trim();
                if (string.Equals(bare, Marker, StringComparison.OrdinalIgnoreCase))
                {
                    inSection = true;
                    o.Present = true;
                    continue;
                }

                if (!inSection) continue;

                // A different mod's section header ends ours.
                if (line.StartsWith("[", StringComparison.Ordinal) &&
                    line.EndsWith("]", StringComparison.Ordinal))
                {
                    inSection = false;
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0) continue;

                string key = line.Substring(0, eq).Trim();
                string val = line.Substring(eq + 1).Trim();

                if (string.Equals(key, "Body", StringComparison.OrdinalIgnoreCase))
                {
                    o.PinnedBody = val;
                }
                else if (string.Equals(key, "Zoom", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.Equals(val, "fit", StringComparison.OrdinalIgnoreCase))
                    {
                        o.Zoom = 0.0;
                    }
                    else
                    {
                        double z;
                        if (double.TryParse(val, NumberStyles.Float,
                                            CultureInfo.InvariantCulture, out z) && z > 0.0)
                            o.Zoom = z;
                    }
                }
                else if (string.Equals(key, "ShowFaction", StringComparison.OrdinalIgnoreCase))
                {
                    o.ShowFaction = string.Equals(val, "on", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(val, "true", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(val, "1", StringComparison.Ordinal);
                }
                else if (string.Equals(key, "ShowOthers", StringComparison.OrdinalIgnoreCase))
                {
                    // Default ON, so this key reads as an opt-OUT: anything
                    // that is not a recognised "no" leaves it on. Cycle below
                    // is written the same way and for the same reason.
                    o.ShowOthers = !(string.Equals(val, "off", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(val, "false", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(val, "0", StringComparison.Ordinal));
                }
                else if (string.Equals(key, "Density", StringComparison.OrdinalIgnoreCase))
                {
                    int d;
                    if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out d))
                        o.Density = d < 1 ? 1 : (d > 4 ? 4 : d);
                }
                else if (string.Equals(key, "Relief", StringComparison.OrdinalIgnoreCase)
                      || string.Equals(key, "Terrain", StringComparison.OrdinalIgnoreCase))
                {
                    // Opt IN, so the default stays the system map: absent or
                    // unreadable means off, the same shape as Cycle inverted.
                    o.Relief = string.Equals(val, "on", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(val, "true", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(val, "1", StringComparison.Ordinal);
                }
                else if (string.Equals(key, "Cycle", StringComparison.OrdinalIgnoreCase))
                {
                    o.Cycle = !(string.Equals(val, "off", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(val, "false", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(val, "0", StringComparison.Ordinal));
                }
                // Anything else: not ours. Left alone deliberately.
            }

            return o;
        }

        /// <summary>
        /// Which planet the pin names, or -1.
        ///
        /// Exact match first, then prefix. Doing it in that order matters when
        /// a system contains both "Kepler" and "Kepler II": typing the shorter
        /// name must select the body with that name, not the first one that
        /// happens to start with it.
        /// </summary>
        public int ResolvePin(SystemLayout layout)
        {
            if (layout == null || layout.Planets == null) return -1;
            if (string.IsNullOrEmpty(PinnedBody)) return -1;

            for (int i = 0; i < layout.Planets.Count; i++)
            {
                PlanetSpec p = layout.Planets[i];
                if (p != null && string.Equals(p.Name, PinnedBody, StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            for (int i = 0; i < layout.Planets.Count; i++)
            {
                PlanetSpec p = layout.Planets[i];
                if (p != null && !string.IsNullOrEmpty(p.Name) &&
                    p.Name.StartsWith(PinnedBody, StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            return -1;
        }
    }
}
