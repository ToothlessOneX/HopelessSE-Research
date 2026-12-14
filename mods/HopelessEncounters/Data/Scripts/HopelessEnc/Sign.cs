using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Sign - a shopfront, composed.
    //
    //  PURE. No game references, like Scheduler, Ledger and ShopPanel. It
    //  takes what a shop is selling and hands back the text a panel draws.
    //
    //  WHY A SIGN AND NOT ANOTHER READOUT. Every other panel in this mod
    //  answers a question its OWNER asked - your standing, your contracts,
    //  your rigs - and is therefore pointed inward. A shop sign is the
    //  first one pointed OUTWARD: it exists to be read by somebody who
    //  does not own the block and has not typed anything. That changes
    //  what belongs on it. Nothing here is private, nothing here is a
    //  number only the owner would care about, and the biggest text is the
    //  thing a stranger flying past needs: what this place sells.
    //
    //  IT IS ALSO WHERE THE REGIONAL PRICES BECOME VISIBLE. A price is
    //  only a bargain next to a price somewhere else, and nobody is
    //  holding two screens side by side. The lean - cheap here, dear here -
    //  is the whole reason a trade route is findable from a cockpit
    //  instead of from a spreadsheet.
    //
    //  ONE LINE OF THE OWNER'S OWN WORDS, and exactly one. See Tagline.
    // ==================================================================

    /// <summary>One thing a shop deals in, as the sign needs it.</summary>
    public struct SignLine
    {
        /// <summary>Item id, e.g. "Ingot/Iron".</summary>
        public string Item;

        /// <summary>True when the shop SELLS it, false when it buys.</summary>
        public bool Selling;

        /// <summary>Price in hundredths, the same unit the ledger uses.</summary>
        public int Price;

        /// <summary>How many are actually there. Negative means "not
        /// counted" - a player shop sells out of its own cargo and the
        /// number is not always knowable.</summary>
        public int Stock;

        /// <summary>Plain words from Regional.Describe, or empty.</summary>
        public string Lean;
    }

    /// <summary>Everything a sign draws, gathered by the caller.</summary>
    public class SignSpec
    {
        /// <summary>What the place is called.</summary>
        public string ShopName = "";

        /// <summary>The owner's one line, already cleaned. May be empty.</summary>
        public string Tagline = "";

        /// <summary>Faction tag for a franchised shop or an NPC post.</summary>
        public string Faction = "";

        /// <summary>Currency ticker, for the prices.</summary>
        public string Ticker = "HOPE";

        /// <summary>False when the shop is shut or nobody is at the counter.</summary>
        public bool Open = true;

        /// <summary>Why it is shut, if it is. Shown instead of the stock.</summary>
        public string ClosedBecause = "";

        /// <summary>True for a station this mod runs rather than a player's.</summary>
        public bool IsStation;

        public List<SignLine> Lines = new List<SignLine>();
    }

    public static class Sign
    {
        /// <summary>
        /// The longest line of the owner's own words a sign will show.
        ///
        /// ONE LINE, CAPPED, AND THAT IS A DECISION RATHER THAN A LIMIT OF
        /// THE RENDERER. This is the first player-authored text this mod
        /// displays at size, on a thing built to be read by strangers, and
        /// it persists whether or not its author is online. A block name
        /// is already free text, so the surface is not new - but a sign is
        /// bigger, and the honest place to bound it is here, where the
        /// bound can be tested, rather than in a review later.
        ///
        /// Forty characters is a shop name and a short boast. It is not
        /// enough to hold a conversation, which is the point.
        /// </summary>
        public const int MaxTagline = 40;

        /// <summary>How many deal lines fit before the sign stops listing.
        /// A sign that needs scrolling is not a sign.</summary>
        public const int MaxLines = 8;

        /// <summary>
        /// Clean one line of somebody's own words.
        ///
        /// Everything that is not a printable ASCII character goes,
        /// including the newlines that would otherwise let one line become
        /// six and push the prices off the bottom of the board. Runs of
        /// whitespace collapse, because a hundred spaces is a blank sign
        /// that still passes a length check.
        ///
        /// Returns empty for anything that cleans down to nothing, so the
        /// caller has one case and not three.
        /// </summary>
        public static string Tagline(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";

            var sb = new StringBuilder(raw.Length);
            bool lastWasSpace = true;          // true, so leading space is dropped

            for (int i = 0; i < raw.Length && sb.Length < MaxTagline; i++)
            {
                char c = raw[i];

                if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                {
                    if (!lastWasSpace) { sb.Append(' '); lastWasSpace = true; }
                    continue;
                }

                // Printable ASCII only. The mod's own documents are ASCII
                // and its panels are drawn in a monospace font that has no
                // opinion about anything else.
                if (c < 32 || c > 126) continue;

                sb.Append(c);
                lastWasSpace = false;
            }

            return sb.ToString().Trim();
        }

        /// <summary>Price in hundredths as whole coins, e.g. 1240 -> "12.40".</summary>
        public static string Coins(int hundredths)
        {
            if (hundredths < 0) hundredths = 0;
            return (hundredths / 100.0).ToString("0.00", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The whole sign, as panel text.
        ///
        /// Composed through the same vocabulary every other panel uses -
        /// headings, rules, plain lines - so it goes down the existing
        /// compose-then-draw seam and gets sprites where sprites exist and
        /// readable text where they do not. A sign that needed its own
        /// renderer would be a second place for the theme to drift.
        /// </summary>
        public static string Render(SignSpec spec, int width)
        {
            if (width <= 0) width = Panels.DefaultWidth;
            var sb = new StringBuilder();

            if (spec == null)
            {
                sb.AppendLine("This grid is not a shop.");
                sb.AppendLine("");
                sb.AppendLine("Stand on it and run /hope shop to open one,");
                sb.AppendLine("then /hope list <item> <price> to put something out.");
                return sb.ToString().TrimEnd();
            }

            string name = string.IsNullOrEmpty(spec.ShopName) ? "A SHOP" : spec.ShopName;
            sb.AppendLine(Fit(name.ToUpperInvariant(), width));

            if (spec.Tagline.Length > 0)
                sb.AppendLine(Fit(spec.Tagline, width));

            if (!string.IsNullOrEmpty(spec.Faction))
                sb.AppendLine(Fit((spec.IsStation ? "" : "franchised to ") + spec.Faction, width));

            sb.AppendLine(Panels.Rule(width));

            if (!spec.Open)
            {
                sb.AppendLine("CLOSED");
                sb.AppendLine("");
                sb.AppendLine(Fit(string.IsNullOrEmpty(spec.ClosedBecause)
                    ? "Nobody is trading here at the moment."
                    : spec.ClosedBecause, width));
                return sb.ToString().TrimEnd();
            }

            if (spec.Lines == null || spec.Lines.Count == 0)
            {
                sb.AppendLine("Nothing listed yet.");
                return sb.ToString().TrimEnd();
            }

            // MEASURE, THEN DRAW. The name column is the longest name on
            // this board, so every price on the sign sits under the one
            // above it. Sizing each row on its own put them in three
            // different places, which is the difference between a price
            // board and a list of sentences.
            int column = 0;
            int counted = 0;
            for (int i = 0; i < spec.Lines.Count && counted < MaxLines; i++)
            {
                if (string.IsNullOrEmpty(spec.Lines[i].Item)) continue;
                int len = ShortItem(spec.Lines[i].Item).Length;
                if (len > column) column = len;
                counted++;
            }

            int shown = 0;
            for (int i = 0; i < spec.Lines.Count && shown < MaxLines; i++)
            {
                var l = spec.Lines[i];
                if (string.IsNullOrEmpty(l.Item)) continue;

                sb.AppendLine(DealRow(l, spec.Ticker, width, column));
                shown++;
            }

            int left = CountListable(spec.Lines) - shown;
            if (left > 0)
                sb.AppendLine("... and " + left.ToString(CultureInfo.InvariantCulture) + " more");

            sb.AppendLine(Panels.Rule(width));
            sb.AppendLine(Fit(spec.IsStation
                ? "/hope buy <item> <n> in range. /hope shelf for the rest."
                : "/hope shopbuy <item> <n> in range.", width));

            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// One deal, laid out so the eye finds the price.
        ///
        /// SELL and BUY are from the SHOP's side, which is the side a
        /// stranger cares about: SELL means you can take one away. The word
        /// is spelled out rather than shown as an arrow because an arrow
        /// means the opposite thing to half the people who read it.
        /// </summary>
        public static string DealRow(SignLine line, string ticker, int width)
        {
            return DealRow(line, ticker, width, 0);
        }

        /// <summary>
        /// One deal, with the item column set from outside.
        ///
        /// WHY THE COLUMN IS SHARED. Sized per row, the name column is as
        /// wide as whatever is left after THAT row's stock and lean, so a
        /// board of three goods came out with its prices in three different
        /// places and read as a ragged list rather than as a price board.
        /// The caller measures every row first and passes the one width
        /// they all use, which is the only way columns can line up.
        ///
        /// Zero means "size it for this row alone", which is what a single
        /// row outside a board wants.
        /// </summary>
        public static string DealRow(SignLine line, string ticker, int width, int itemColumn)
        {
            if (width <= 0) width = Panels.DefaultWidth;

            string verb = line.Selling ? "SELL" : "BUY ";
            string price = Coins(line.Price) + " " + (ticker ?? "");
            string tail = line.Lean;

            if (line.Selling && line.Stock >= 0)
            {
                string stock = line.Stock.ToString(CultureInfo.InvariantCulture) + " left";
                tail = tail.Length > 0 ? stock + ", " + tail : stock;
            }

            // Item name takes what is left after the fixed parts, so a long
            // subtype is cut rather than pushing the price off the board.
            string item = ShortItem(line.Item);
            int room = width - verb.Length - price.Length - 2;

            // FOUR, not three. The tail is written as "  (" + tail + ")",
            // which is the two spaces, the opening bracket, the tail, and
            // the closing bracket. Reserving three left every row with a
            // tail exactly one character over the panel, and Fit took the
            // closing bracket off the end - so a sign read "(2400 left,
            // cheap here" and looked like a rendering fault rather than an
            // arithmetic one. The gallery found it, by drawing a real sign
            // with this code; nobody reading the code did.
            if (tail.Length > 0) room -= tail.Length + 4;
            if (room < 6) { room = 6; tail = ""; }

            // A shared column never grows the row past what this row can
            // afford; it only shrinks it to match its neighbours.
            if (itemColumn > 0 && itemColumn < room) room = itemColumn;

            if (item.Length > room) item = item.Substring(0, room);

            var sb = new StringBuilder();
            sb.Append(verb).Append(' ').Append(item.PadRight(room)).Append(' ').Append(price);
            if (tail.Length > 0) sb.Append("  (").Append(tail).Append(')');

            return Fit(sb.ToString(), width);
        }

        /// <summary>"Ingot/Iron" reads as "Iron" on a sign. The category is
        /// for a command line, not for somebody flying past.</summary>
        public static string ShortItem(string item)
        {
            if (string.IsNullOrEmpty(item)) return "";
            int slash = item.LastIndexOf('/');
            return slash >= 0 && slash + 1 < item.Length ? item.Substring(slash + 1) : item;
        }

        private static int CountListable(List<SignLine> lines)
        {
            if (lines == null) return 0;
            int n = 0;
            for (int i = 0; i < lines.Count; i++)
                if (!string.IsNullOrEmpty(lines[i].Item)) n++;
            return n;
        }

        private static string Fit(string s, int width)
        {
            if (s == null) return "";
            return s.Length <= width ? s : s.Substring(0, width);
        }

        // ==============================================================
        //  THE ROUTE FINDER
        //
        //  A sign tells you what ONE place charges. This answers the
        //  question a sign cannot: where is the same thing worth more.
        //
        //  It exists because of regional pricing. Before that, every shop
        //  in the world quoted the same number and there was no answer to
        //  find - the whole map was one price. Now there is a cheapest
        //  place to buy a thing and a dearest place to sell it, and
        //  without this a player only finds that out by flying to every
        //  station and writing numbers down. Nobody does that. They
        //  conclude the economy is flat and stop hauling.
        //
        //  PURE, so the ranking can be argued with in a harness rather
        //  than in a world.
        // ==============================================================


        // ==============================================================
        //  The billboard - art the game already owns
        //
        // A sign made of text is a notice. A sign with a picture on it is
        // advertising, and that is the difference between a shopfront
        // somebody reads and one somebody notices from a hundred metres
        // out in a cockpit.
        //
        // NO ART SHIPS WITH THIS MOD, AND THAT IS THE DESIGN, NOT A
        // SHORTCUT. The game builds an LCD sprite for every physical item
        // it defines and for every faction icon, from the icons those
        // definitions already carry - MyDefinitionManager does it at load,
        // from MyDefinitionBase.Icons, and gives each one a name made from
        // the definition id. So there is already a picture of an iron
        // ingot, of every ore, of every component, of every faction, sized
        // and lit to match the rest of the game, in every language, on
        // every machine that can run it.
        //
        // Shipping .dds files of my own would mean a second set of icons
        // that look almost but not quite like the game's, that go stale
        // when Keen retouches theirs, that a mod adding a new ore is not
        // in, and that cost download size to be worse. The good a shop
        // sells already has a face. Use that one.
        //
        // NAMES ARE CANDIDATES, NOT FACTS. Nothing here asserts that a
        // sprite exists; it proposes names in preference order and the
        // bridge asks IMyTextSurface.GetSprites which of them this build
        // actually has. A build that has none draws the text sign it drew
        // before, and nothing is broken.
        // ==============================================================

        /// <summary>
        /// The prefix the game puts on a physical item's LCD sprite name.
        ///
        /// Derived, not chosen: the sprite is registered under the item
        /// definition's id as a string, and a physical item's id prints as
        /// "MyObjectBuilder_Ingot/Iron". A shop's listing carries only the
        /// "Ingot/Iron" half, so this is the missing half.
        /// </summary>
        public const string ItemSpritePrefix = "MyObjectBuilder_";

        /// <summary>
        /// Sprite names worth trying for this sign, best first.
        ///
        /// ORDER IS THE WHOLE VALUE. The first choice is the thing the
        /// shop is most about - the good it is selling, because that is
        /// what a passing pilot is deciding whether to stop for. The
        /// faction badge comes after, because a badge says who runs the
        /// place rather than what is in it, and a sign that leads with
        /// the badge is a flag, not an advertisement.
        ///
        /// A shop that only BUYS leads with what it buys, for the same
        /// reason: the picture should be of the thing the trip is about.
        /// </summary>
        public static List<string> ArtCandidates(SignSpec spec)
        {
            var names = new List<string>();
            if (spec == null) return names;

            // Selling first, then buying, in the order the sign lists them,
            // so the picture matches the top of the board rather than an
            // arbitrary pick.
            for (int pass = 0; pass < 2; pass++)
            {
                bool wantSelling = pass == 0;
                for (int i = 0; i < spec.Lines.Count; i++)
                {
                    var l = spec.Lines[i];
                    if (l.Selling != wantSelling) continue;
                    if (string.IsNullOrEmpty(l.Item)) continue;

                    // A shop with none of it in the crates is not
                    // advertising it. The picture would be the one honest
                    // part of the sign that lies.
                    if (l.Selling && l.Stock == 0) continue;

                    Add(names, ItemSpritePrefix + l.Item);
                    Add(names, l.Item);
                }
            }

            // The badge, last. Faction icons are registered under the icon
            // path itself rather than the tag, so the tag is a guess worth
            // making and not worth relying on - which is exactly what a
            // candidate list is for.
            if (!string.IsNullOrEmpty(spec.Faction)) Add(names, spec.Faction);

            return names;
        }

        private static void Add(List<string> names, string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (!names.Contains(name)) names.Add(name);
        }

        /// <summary>
        /// The first candidate this build actually has, or empty.
        ///
        /// The available list comes from IMyTextSurface.GetSprites, so
        /// this is the seam where a proposal becomes a fact. Pure, so the
        /// choosing can be tested without a game.
        /// </summary>
        public static string ChooseArt(SignSpec spec, List<string> available)
        {
            if (available == null || available.Count == 0) return "";

            var wanted = ArtCandidates(spec);
            for (int i = 0; i < wanted.Count; i++)
                for (int j = 0; j < available.Count; j++)
                    if (string.Equals(wanted[i], available[j], StringComparison.Ordinal))
                        return wanted[i];

            return "";
        }

        /// <summary>One price, at one place, for one thing.</summary>
        public struct MarketQuote
        {
            /// <summary>What the place is called.</summary>
            public string Place;

            /// <summary>Metres from whoever asked. Negative when unknown.</summary>
            public double Metres;

            public string Item;

            /// <summary>True when the PLACE sells it - so you can buy.</summary>
            public bool Selling;

            /// <summary>Hundredths, as everywhere else.</summary>
            public int Price;

            /// <summary>Units available. Negative when not counted.</summary>
            public int Stock;
        }

        /// <summary>A run worth making.</summary>
        public struct Route
        {
            public string Item;
            public string BuyAt;
            public int BuyPrice;
            public double BuyMetres;
            public string SellAt;
            public int SellPrice;
            public double SellMetres;

            /// <summary>Margin as a fraction: 0.45 is forty-five per cent.</summary>
            public double Margin;

            /// <summary>Units the buying end actually has, or -1.</summary>
            public int Stock;
        }

        /// <summary>
        /// Every run worth making, best margin first.
        ///
        /// ONE ROUTE PER ITEM. The cheapest place to buy against the
        /// dearest place to sell, and nothing else - the second-best pair
        /// for the same item is the same trip with a worse number on it,
        /// and a board that listed both would push a different item off the
        /// bottom. Variety is worth more to somebody deciding where to fly
        /// than completeness is.
        ///
        /// A place is never paired with itself. Selling a thing back to the
        /// counter you bought it from is not a trade route, and where an
        /// Offer and an Order line sit on the same station it would often
        /// be the highest number on the list.
        /// </summary>
        public static List<Route> RankRoutes(List<MarketQuote> quotes, int max)
        {
            var routes = new List<Route>();
            if (quotes == null || quotes.Count == 0) return routes;
            if (max <= 0) max = 6;

            // Items, in the order first seen, so the result does not depend
            // on how a dictionary happened to bucket them.
            var items = new List<string>();
            for (int i = 0; i < quotes.Count; i++)
            {
                string it = quotes[i].Item;
                if (!string.IsNullOrEmpty(it) && !items.Contains(it)) items.Add(it);
            }

            for (int n = 0; n < items.Count; n++)
            {
                string item = items[n];

                bool haveBuy = false, haveSell = false;
                MarketQuote buy = new MarketQuote(), sell = new MarketQuote();

                for (int i = 0; i < quotes.Count; i++)
                {
                    var q = quotes[i];
                    if (q.Item != item || q.Price <= 0) continue;

                    if (q.Selling)
                    {
                        // Somewhere that has none of it is not somewhere to
                        // buy it, whatever the price says.
                        if (q.Stock == 0) continue;
                        if (!haveBuy || q.Price < buy.Price) { buy = q; haveBuy = true; }
                    }
                    else
                    {
                        if (!haveSell || q.Price > sell.Price) { sell = q; haveSell = true; }
                    }
                }

                if (!haveBuy || !haveSell) continue;
                if (sell.Price <= buy.Price) continue;
                if (sell.Place == buy.Place) continue;

                routes.Add(new Route
                {
                    Item = item,
                    BuyAt = buy.Place, BuyPrice = buy.Price, BuyMetres = buy.Metres,
                    SellAt = sell.Place, SellPrice = sell.Price, SellMetres = sell.Metres,
                    Margin = (double)(sell.Price - buy.Price) / buy.Price,
                    Stock = buy.Stock
                });
            }

            // Best margin first. Insertion sort: the list is a handful of
            // entries and Sort with a comparison delegate is not on Keen's
            // whitelist in every version this mod has to run on.
            for (int i = 1; i < routes.Count; i++)
            {
                var key = routes[i];
                int j = i - 1;
                while (j >= 0 && routes[j].Margin < key.Margin)
                {
                    routes[j + 1] = routes[j];
                    j--;
                }
                routes[j + 1] = key;
            }

            if (routes.Count > max) routes.RemoveRange(max, routes.Count - max);
            return routes;
        }

        /// <summary>The route board, as panel text.</summary>
        public static string RenderRoutes(List<Route> routes, string ticker, int width)
        {
            if (width <= 0) width = Panels.DefaultWidth;
            var sb = new StringBuilder();

            if (routes == null || routes.Count == 0)
            {
                sb.AppendLine("No run worth making from what you can see.");
                sb.AppendLine("");
                sb.AppendLine("Every market prices differently, so this fills in");
                sb.AppendLine("as you find more of them. /hope market lists what");
                sb.AppendLine("is in range now.");
                return sb.ToString().TrimEnd();
            }

            for (int i = 0; i < routes.Count; i++)
            {
                var r = routes[i];

                sb.AppendLine(Fit(ShortItem(r.Item) + "   +" +
                    (r.Margin * 100.0).ToString("0", CultureInfo.InvariantCulture) + "%" +
                    (r.Stock >= 0 ? "   " + r.Stock.ToString(CultureInfo.InvariantCulture)
                                            + " there" : ""), width));

                sb.AppendLine(Fit("   buy  " + Coins(r.BuyPrice) + " " + ticker +
                                  "  at " + r.BuyAt + Away(r.BuyMetres), width));
                sb.AppendLine(Fit("   sell " + Coins(r.SellPrice) + " " + ticker +
                                  "  at " + r.SellAt + Away(r.SellMetres), width));
            }

            return sb.ToString().TrimEnd();
        }

        private static string Away(double metres)
        {
            if (metres < 0.0) return "";
            if (metres < 1000.0)
                return " (" + metres.ToString("0", CultureInfo.InvariantCulture) + "m)";
            return " (" + (metres / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "km)";
        }
    }
}
