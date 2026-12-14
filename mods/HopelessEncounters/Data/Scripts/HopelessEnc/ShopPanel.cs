using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  ShopPanel - what a store block says about itself, in a form the
    //  terminal can read back.
    //
    //  PURE. No game references, like Scheduler and Ledger.
    //
    //  WHY THIS EXISTS AT ALL, because the obvious question is why the
    //  terminal does not simply ask the server what is for sale.
    //
    //  Because it already knows. The catalogue is written into the store
    //  block's CustomData every time the station restocks, and CustomData
    //  replicates to clients on its own - the game does that, not us. A
    //  client opening the terminal therefore has the prices in hand
    //  already. Adding a request/response round trip to fetch data that is
    //  sitting in front of us would be a new network path, a new authority
    //  surface to get wrong, and a visible delay on opening a panel.
    //
    //  So the catalogue carries a machine-readable half alongside the
    //  human-readable one. Lines beginning with a marker are for the
    //  terminal; everything else is for the person reading CustomData.
    //  Both live inside the same [HopelessEnc] section, so the merge that
    //  protects somebody else's script config protects this too.
    //
    //  NOTHING HERE IS AUTHORITY. These lines are a display. Every actual
    //  purchase goes back through the same chat command a player could
    //  have typed, is re-validated server-side against the real stock and
    //  the real wallet, and would be refused if this text lied. A client
    //  editing its own CustomData gains a wrong-looking price list and
    //  nothing else.
    // ==================================================================

    /// <summary>Which way a line trades, from the STATION's point of view.</summary>
    public enum ShopSide
    {
        /// <summary>The station sells it. The player buys.</summary>
        Offer = 0,

        /// <summary>The station buys it. The player sells.</summary>
        Order = 1
    }

    /// <summary>Who owns the counter, which decides which command a button sends.</summary>
    public enum ShopKind
    {
        Station = 0,
        PlayerShop = 1
    }

    public class ShopPanelEntry
    {
        public ShopSide Side;

        /// <summary>The item key a command takes, eg "Ingot/Cobalt".</summary>
        public string Key = "";

        /// <summary>What to show in the list. Falls back to Key.</summary>
        public string Display = "";

        /// <summary>Hundredths of a coin, matching StoreLine and ShopListing.</summary>
        public int PricePerUnit;

        /// <summary>Stock for an offer, or how many more are wanted for an order.</summary>
        public int Quantity;

        public ShopPanelEntry() { }

        public ShopPanelEntry(ShopSide side, string key, string display, int price, int qty)
        {
            Side = side;
            Key = key ?? "";
            Display = display ?? "";
            PricePerUnit = price;
            Quantity = qty;
        }

        public string Label
        {
            get
            {
                string name = Display.Length > 0 ? Display : Key;
                return name;
            }
        }
    }

    public class ShopPanelData
    {
        public ShopKind Kind = ShopKind.Station;

        /// <summary>Shown at the top of the terminal panel.</summary>
        public string Title = "";

        /// <summary>Ticker, so the terminal can price without asking.</summary>
        public string Ticker = "HOPE";

        /// <summary>
        /// The shop's name, for a player shop, so shopbuy can name it rather
        /// than relying on "whichever is nearest" and picking the wrong one
        /// when two are parked together.
        /// </summary>
        public string ShopName = "";

        public readonly List<ShopPanelEntry> Entries = new List<ShopPanelEntry>();

        public bool Any { get { return Entries.Count > 0; } }
    }

    public static class ShopPanel
    {
        /// <summary>
        /// Prefix on every machine line. Chosen to look like a comment so a
        /// player reading CustomData sees something obviously not for them,
        /// and so a line wrapped or re-indented by an editor stops matching
        /// rather than parsing into something wrong.
        /// </summary>
        public const string Marker = "#HE|";

        private const string HeadMarker = "#HE:HEAD|";

        /// <summary>
        /// Render the machine half. The caller puts its own human-readable
        /// text above this and hands the whole thing to GridBrain.MergeText.
        /// </summary>
        public static string Render(ShopPanelData data)
        {
            if (data == null) return "";

            var sb = new StringBuilder();
            sb.Append(HeadMarker)
              .Append((int)data.Kind).Append('|')
              .Append(Clean(data.Ticker)).Append('|')
              .Append(Clean(data.ShopName)).Append('|')
              .Append(Clean(data.Title)).Append('\n');

            for (int i = 0; i < data.Entries.Count; i++)
            {
                var e = data.Entries[i];
                if (e == null || e.Key.Length == 0) continue;

                sb.Append(Marker)
                  .Append((int)e.Side).Append('|')
                  .Append(Clean(e.Key)).Append('|')
                  .Append(Clean(e.Label)).Append('|')
                  .Append(e.PricePerUnit.ToString(CultureInfo.InvariantCulture)).Append('|')
                  .Append(e.Quantity.ToString(CultureInfo.InvariantCulture)).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Read a panel back out of a block's section body. Returns null when
        /// there is nothing here for the terminal, which is the ordinary case
        /// on every block that is not a counter.
        /// </summary>
        public static ShopPanelData Parse(string body)
        {
            if (string.IsNullOrEmpty(body)) return null;
            if (body.IndexOf(HeadMarker, StringComparison.Ordinal) < 0) return null;

            var data = new ShopPanelData();
            var lines = body.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();

                if (line.StartsWith(HeadMarker, StringComparison.Ordinal))
                {
                    var h = line.Substring(HeadMarker.Length).Split('|');
                    if (h.Length >= 1) data.Kind = (ShopKind)Int(h[0]);
                    if (h.Length >= 2 && h[1].Length > 0) data.Ticker = h[1];
                    if (h.Length >= 3) data.ShopName = h[2];
                    if (h.Length >= 4) data.Title = h[3];
                    continue;
                }

                if (!line.StartsWith(Marker, StringComparison.Ordinal)) continue;

                var p = line.Substring(Marker.Length).Split('|');
                if (p.Length < 5) continue;
                if (p[1].Length == 0) continue;

                data.Entries.Add(new ShopPanelEntry(
                    Int(p[0]) == 1 ? ShopSide.Order : ShopSide.Offer,
                    p[1], p[2], Int(p[3]), Int(p[4])));
            }

            return data.Any || data.Title.Length > 0 ? data : null;
        }

        /// <summary>
        /// The command a Buy or Sell button should submit.
        ///
        /// It is EXACTLY the command a player could have typed, and that is
        /// the point of routing it this way. The button gains no privilege,
        /// touches no new server entry point, and is re-validated against
        /// the real stock and the real wallet like any other command. If a
        /// client fabricated a panel claiming iron ore at one spark, the
        /// server would still charge what the station charges.
        /// </summary>
        public static string CommandFor(ShopPanelData data, ShopPanelEntry entry, int quantity)
        {
            if (data == null || entry == null) return "";
            if (quantity < 1) quantity = 1;

            bool playerBuys = entry.Side == ShopSide.Offer;

            if (data.Kind == ShopKind.PlayerShop)
            {
                // shopbuy/shopsell take an optional shop name first. Naming
                // it matters when two shops are parked next to each other,
                // where "nearest" is a coin toss the player did not ask for.
                string name = data.ShopName.Length > 0 ? " " + data.ShopName : "";
                return "/hope " + (playerBuys ? "shopbuy" : "shopsell") +
                       name + " " + entry.Key + " " + quantity;
            }

            return "/hope " + (playerBuys ? "buy" : "sell") + " " + entry.Key + " " + quantity;
        }

        /// <summary>
        /// One line as the terminal list shows it. Price is hundredths of a
        /// coin, so it is rendered with two decimals and no unit conversion
        /// - the terminal is not the place to explain sparks.
        /// </summary>
        public static string LineFor(ShopPanelData data, ShopPanelEntry entry)
        {
            if (entry == null) return "";

            string price = (entry.PricePerUnit / 100.0).ToString("F2", CultureInfo.InvariantCulture);
            string ticker = data == null ? "" : data.Ticker;

            string qty = entry.Side == ShopSide.Offer
                ? (entry.Quantity > 0 ? entry.Quantity + " in stock" : "out of stock")
                : (entry.Quantity > 0 ? "wants " + entry.Quantity : "not buying");

            return entry.Label + "  -  " + price + " " + ticker + "  (" + qty + ")";
        }

        /// <summary>
        /// Strip the delimiter and anything that would break a line. A memo
        /// or an item name is player-adjacent text and a stray pipe would
        /// silently shift every field after it.
        /// </summary>
        private static string Clean(string s)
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

        private static int Int(string s)
        {
            int v;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
        }
    }
}
