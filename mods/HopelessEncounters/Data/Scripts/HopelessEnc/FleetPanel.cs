using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  FleetPanel - the fleet console on an LCD, and the terminal controls
    //  beside it.
    //
    //  PURE, like ShopPanel, and for the same reasons.
    //
    //  WHY A PANEL RATHER THAN MORE COMMANDS.
    //
    //  Command is the first thing this mod has added that a player does
    //  REPEATEDLY and QUICKLY. Buying ore is a sentence you type once;
    //  moving four ships while something is shooting at you is not. Sixty
    //  commands is already a lot to hold in your head, and "/hope order
    //  1471 move Alpha-3" is the wrong shape for a thing you do twice a
    //  minute with one hand.
    //
    //  So the console is a block: a text panel that lists what you command
    //  and what it is doing, with the orders as BUTTONS on the same block's
    //  terminal. Pick a ship, pick a waypoint off your own GPS list, press
    //  Move. The chat commands all still work and are still the authority -
    //  see below - but nobody has to type them.
    //
    //  WHY THE WAYPOINT COMES FROM THE PLAYER'S OWN GPS LIST.
    //
    //  An RTS clicks the ground. Space Engineers has no world cursor, and
    //  the one thing every player already has is a GPS list they made
    //  themselves, replicated to their client, named in their own words.
    //  Picking "Alpha Relay" out of a listbox is the closest honest
    //  equivalent of clicking a spot on a minimap, and it costs no new UI
    //  and no new network path.
    //
    //  NOTHING HERE IS AUTHORITY. Exactly as in ShopPanel: a button press
    //  produces the same chat command a player could have typed, and the
    //  server re-validates it against the real contract, the real ownership
    //  and the real wallet. A client that edits this text gets a wrong
    //  looking panel and nothing else.
    // ==================================================================

    /// <summary>One line on the console: something you command.</summary>
    public class FleetPanelRow
    {
        /// <summary>The grid, which is what every order names.</summary>
        public long GridEntityId;

        /// <summary>What to call it.</summary>
        public string Label = "";

        public FleetSource Source;
        public FleetOrder Order;
        public FleetStance Stance;

        /// <summary>Plain words from the steering law.</summary>
        public string Doing = "";

        /// <summary>Seconds of contract remaining. Infinite for a ship you own.</summary>
        public double SecondsLeft;

        /// <summary>Metres from the console, or negative when unknown.</summary>
        public double Distance = -1.0;
    }

    /// <summary>One line on the market half: somebody else's ship, for hire.</summary>
    public class FleetOfferRow
    {
        public long GridEntityId;
        public string Label = "";
        public string OwnerName = "";
        public long RatePerMinute;
        public double Distance = -1.0;
    }

    /// <summary>Everything the console shows one player.</summary>
    public class FleetPanelData
    {
        public string Viewer = "";
        public long ViewerIdentity;
        public long Balance;
        public string Ticker = "HC";

        /// <summary>What this player commands.</summary>
        public List<FleetPanelRow> Fleet = new List<FleetPanelRow>();

        /// <summary>What is on the mercenary board.</summary>
        public List<FleetOfferRow> Market = new List<FleetOfferRow>();

        /// <summary>The player's own GPS names, which are the waypoints they
        /// can order a Move to.</summary>
        public List<string> Waypoints = new List<string>();
    }

    public static class FleetPanel
    {
        /// <summary>Marks the machine-readable lines inside the section.</summary>
        public const string Marker = "#F|";

        /// <summary>A sane default for a wide LCD at a readable font.</summary>
        public const int DefaultWidth = 46;

        // ---- the human half ------------------------------------------

        /// <summary>
        /// What the LCD actually shows.
        ///
        /// Deliberately a STATUS BOARD rather than a menu: the buttons are
        /// on the terminal, so the screen's whole job is to answer "what
        /// have I got and what is it doing" from across the bridge, at a
        /// glance, without being interacted with.
        /// </summary>
        public static string Render(FleetPanelData d, int width)
        {
            if (d == null) return "";
            if (width < 24) width = 24;

            var sb = new StringBuilder();
            sb.Append("FLEET COMMAND").Append('\n');
            sb.Append(Rule(width)).Append('\n');

            if (d.Fleet.Count == 0)
            {
                sb.Append("Nothing under command.\n\n");
                sb.Append("Charter one from a faction that\n");
                sb.Append("thinks well of you, take command\n");
                sb.Append("of a grid you own, or hire one\n");
                sb.Append("off the board below.\n");
            }
            else
            {
                for (int i = 0; i < d.Fleet.Count; i++)
                {
                    var r = d.Fleet[i];
                    if (r == null) continue;

                    // Padded, not just cut: an LCD is read as a column, and
                    // a tag that slides left and right with the length of the
                    // ship's name is a tag nobody can scan down.
                    sb.Append(Pad(Fit(r.Label, width - 9), width - 9));
                    sb.Append(Right(SourceTag(r.Source), 8));
                    sb.Append('\n');

                    sb.Append("  ").Append(Fleet.OrderName(r.Order));
                    if (r.Stance != FleetStance.Defensive)
                        sb.Append(" / ").Append(Fleet.StanceName(r.Stance));
                    if (r.Distance >= 0.0)
                        sb.Append("  ").Append(Metres(r.Distance));
                    sb.Append('\n');

                    if (!string.IsNullOrEmpty(r.Doing))
                        sb.Append("  ").Append(Fit(r.Doing, width - 2)).Append('\n');

                    sb.Append("  ").Append(Fleet.Clock(r.SecondsLeft)).Append('\n');
                    sb.Append('\n');
                }
            }

            if (d.Market.Count > 0)
            {
                sb.Append(Rule(width)).Append('\n');
                sb.Append("FOR HIRE").Append('\n');
                for (int i = 0; i < d.Market.Count; i++)
                {
                    var m = d.Market[i];
                    if (m == null) continue;
                    sb.Append(Pad(Fit(m.Label, width - 11), width - 11));
                    sb.Append(Right(m.RatePerMinute.ToString(CultureInfo.InvariantCulture)
                                    + "/m", 10)).Append('\n');
                    sb.Append("  ").Append(Fit(m.OwnerName, width - 12));
                    if (m.Distance >= 0.0) sb.Append("  ").Append(Metres(m.Distance));
                    sb.Append('\n');
                }
                sb.Append('\n');
            }

            sb.Append(Rule(width)).Append('\n');
            sb.Append(d.Balance.ToString("N0", CultureInfo.InvariantCulture))
              .Append(' ').Append(d.Ticker).Append('\n');
            return sb.ToString();
        }

        // ---- the machine half ----------------------------------------

        /// <summary>
        /// The same rows, in a form the terminal controls can read back off
        /// the block. One line per row, marker-prefixed, so the merge that
        /// protects somebody else's CustomData protects this too.
        /// </summary>
        public static string RenderMachine(FleetPanelData d)
        {
            if (d == null) return "";
            var sb = new StringBuilder();

            for (int i = 0; i < d.Fleet.Count; i++)
            {
                var r = d.Fleet[i];
                if (r == null) continue;
                sb.Append(Marker).Append("F|")
                  .Append(r.GridEntityId.ToString(CultureInfo.InvariantCulture)).Append('|')
                  .Append(Clean(r.Label)).Append('|')
                  .Append((int)r.Source).Append('|')
                  .Append((int)r.Order).Append('|')
                  .Append((int)r.Stance).Append('\n');
            }
            for (int i = 0; i < d.Market.Count; i++)
            {
                var m = d.Market[i];
                if (m == null) continue;
                sb.Append(Marker).Append("M|")
                  .Append(m.GridEntityId.ToString(CultureInfo.InvariantCulture)).Append('|')
                  .Append(Clean(m.Label)).Append('|')
                  .Append(Clean(m.OwnerName)).Append('|')
                  .Append(m.RatePerMinute.ToString(CultureInfo.InvariantCulture)).Append('\n');
            }
            for (int i = 0; i < d.Waypoints.Count; i++)
                sb.Append(Marker).Append("W|").Append(Clean(d.Waypoints[i])).Append('\n');

            return sb.ToString();
        }

        /// <summary>
        /// Read it back. Anything malformed is SKIPPED rather than thrown
        /// on: this text can be edited by hand, and a panel that refuses to
        /// draw because one line is wrong is worse than one that draws the
        /// rest.
        /// </summary>
        public static FleetPanelData Parse(string body)
        {
            var d = new FleetPanelData();
            if (string.IsNullOrEmpty(body)) return d;

            var lines = body.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line == null) continue;
                line = line.Trim();
                if (!line.StartsWith(Marker, StringComparison.Ordinal)) continue;

                var f = line.Substring(Marker.Length).Split('|');
                if (f.Length < 2) continue;

                try
                {
                    if (f[0] == "F" && f.Length >= 6)
                    {
                        var r = new FleetPanelRow();
                        r.GridEntityId = long.Parse(f[1], CultureInfo.InvariantCulture);
                        r.Label = f[2];
                        r.Source = (FleetSource)int.Parse(f[3], CultureInfo.InvariantCulture);
                        r.Order = (FleetOrder)int.Parse(f[4], CultureInfo.InvariantCulture);
                        r.Stance = (FleetStance)int.Parse(f[5], CultureInfo.InvariantCulture);
                        d.Fleet.Add(r);
                    }
                    else if (f[0] == "M" && f.Length >= 5)
                    {
                        var m = new FleetOfferRow();
                        m.GridEntityId = long.Parse(f[1], CultureInfo.InvariantCulture);
                        m.Label = f[2];
                        m.OwnerName = f[3];
                        m.RatePerMinute = long.Parse(f[4], CultureInfo.InvariantCulture);
                        d.Market.Add(m);
                    }
                    else if (f[0] == "W" && f.Length >= 2)
                    {
                        d.Waypoints.Add(f[1]);
                    }
                }
                catch (Exception)
                {
                    // One bad row costs one row.
                }
            }
            return d;
        }

        // ---- what a button press sends -------------------------------

        /// <summary>
        /// The chat command a button produces.
        ///
        /// A COMMAND, not a private message format, and that is the point:
        /// there is one way to order a ship, it is the way a player could
        /// type by hand, and it is validated in one place. A second path
        /// would be a second set of permission checks to get wrong.
        /// </summary>
        public static string OrderCommand(long gridEntityId, FleetOrder order, string waypoint)
        {
            if (gridEntityId == 0L) return "";
            string cmd = "/hope order " +
                         gridEntityId.ToString(CultureInfo.InvariantCulture) + " " +
                         Fleet.OrderName(order);

            if (order == FleetOrder.Move || order == FleetOrder.Patrol)
            {
                if (string.IsNullOrEmpty(waypoint)) return "";   // nowhere to go
                cmd += " " + waypoint;
            }
            return cmd;
        }

        public static string StanceCommand(long gridEntityId, FleetStance stance)
        {
            if (gridEntityId == 0L) return "";
            return "/hope stance " + gridEntityId.ToString(CultureInfo.InvariantCulture) +
                   " " + StanceWord(stance);
        }

        public static string ReleaseCommand(long gridEntityId)
        {
            if (gridEntityId == 0L) return "";
            return "/hope release " + gridEntityId.ToString(CultureInfo.InvariantCulture);
        }

        public static string HireCommand(long gridEntityId, int minutes)
        {
            if (gridEntityId == 0L || minutes <= 0) return "";
            return "/hope hire " + gridEntityId.ToString(CultureInfo.InvariantCulture) +
                   " " + minutes.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The word the command parser expects, which is not always
        /// the words the readout prints.</summary>
        public static string StanceWord(FleetStance s)
        {
            switch (s)
            {
                case FleetStance.Aggressive: return "aggressive";
                case FleetStance.HoldFire: return "holdfire";
            }
            return "defensive";
        }

        /// <summary>What the listbox shows for one row.</summary>
        public static string RowCaption(FleetPanelRow r)
        {
            if (r == null) return "";
            var sb = new StringBuilder();
            sb.Append(r.Label);
            sb.Append("  [").Append(Fleet.OrderName(r.Order)).Append(']');
            if (r.Stance != FleetStance.Defensive)
                sb.Append(' ').Append(Fleet.StanceName(r.Stance));
            return sb.ToString();
        }

        public static string OfferCaption(FleetOfferRow m)
        {
            if (m == null) return "";
            return m.Label + "  " + m.RatePerMinute.ToString(CultureInfo.InvariantCulture) +
                   "/min  (" + m.OwnerName + ")";
        }

        // ---- small helpers -------------------------------------------

        private static string SourceTag(FleetSource s)
        {
            switch (s)
            {
                case FleetSource.Owned: return "OWNED";
                case FleetSource.Mercenary: return "HIRED";
            }
            return "CHARTER";
        }

        private static string Metres(double m)
        {
            if (m < 0.0) return "";
            if (m >= 1000.0) return (m / 1000.0).ToString("F1", CultureInfo.InvariantCulture) + "km";
            return m.ToString("F0", CultureInfo.InvariantCulture) + "m";
        }

        private static string Rule(int width)
        {
            return new string('-', width);
        }

        /// <summary>Cut to width, with an ellipsis that fits INSIDE it -
        /// a truncation that overflows is not a truncation.</summary>
        public static string Fit(string s, int width)
        {
            if (s == null) return "";
            if (width < 1) return "";
            if (s.Length <= width) return s;
            if (width <= 3) return s.Substring(0, width);
            return s.Substring(0, width - 3) + "...";
        }

        private static string Pad(string s, int width)
        {
            if (s == null) s = "";
            if (s.Length >= width) return s;
            return s + new string(' ', width - s.Length);
        }

        private static string Right(string s, int width)
        {
            if (s == null) s = "";
            if (s.Length >= width) return s;
            return new string(' ', width - s.Length) + s;
        }

        /// <summary>
        /// Strip the delimiters out of anything a player named, so a ship
        /// called "Bar|Baz" cannot forge a field. Newlines go too: one row
        /// is one line, and a label with a newline in it would become two.
        /// </summary>
        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '|' || c == '\n' || c == '\r') { sb.Append(' '); continue; }
                sb.Append(c);
            }
            return sb.ToString().Trim();
        }
    }
}
