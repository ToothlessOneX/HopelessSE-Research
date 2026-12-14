using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Serialization;
using VRageMath;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Economy - the pure layer.
    //
    //  No game references. This file decides WHAT a station should be
    //  selling, how much of it, and at what price. Writing those numbers
    //  into a real store block is GameBridge's job.
    //
    //  The split matters more here than anywhere else in the mod, because
    //  an economy is the one subsystem whose behaviour you actually want
    //  to reason about - and, being pure, it can be simulated over days of
    //  game time in a test that runs in milliseconds.
    // ==================================================================

    public enum StoreSide
    {
        /// <summary>The station SELLS this. Scarcity pushes the price up.</summary>
        Offer = 0,

        /// <summary>The station BUYS this. Being sated pushes the price down.</summary>
        Order = 1
    }

    /// <summary>One tradeable line on a station's board.</summary>
    public class StoreLine
    {
        /// <summary>
        /// Definition id, "Type/Subtype". The type prefix may be written
        /// with or without MyObjectBuilder_:
        ///     Ore/Iron        MyObjectBuilder_Ore/Iron
        ///     Ingot/Gold      Component/SteelPlate
        /// </summary>
        public string Item = "";

        public StoreSide Side = StoreSide.Offer;

        /// <summary>Stock the station settles at when nobody is trading.</summary>
        public int TargetAmount = 5000;

        /// <summary>Hard ceiling. 0 means twice the target.</summary>
        public int MaxAmount = 0;

        /// <summary>
        /// Units restocked per minute of game time. This is the dial that
        /// decides whether a station is a shop or a bottleneck: buy it out
        /// and this is how long the shelf stays empty.
        /// </summary>
        public double RestockPerMinute = 250.0;

        /// <summary>Price when stock sits exactly at TargetAmount.</summary>
        public int BasePrice = 10;

        /// <summary>
        /// How hard price reacts to stock. 0 = fixed price. 1 = an empty
        /// shelf costs double base, and a fully sated buyer pays nothing.
        /// </summary>
        public double PriceElasticity = 0.75;

        /// <summary>Floor. 0 means a quarter of BasePrice.</summary>
        public int MinPrice = 0;

        /// <summary>Ceiling. 0 means four times BasePrice.</summary>
        public int MaxPrice = 0;

        public StoreLine() { }

        public StoreLine(string item, StoreSide side, int target, double restock, int basePrice)
        {
            Item = item; Side = side; TargetAmount = target;
            RestockPerMinute = restock; BasePrice = basePrice;
        }

        [XmlIgnore] public int EffectiveMax { get { return MaxAmount > 0 ? MaxAmount : TargetAmount * 2; } }
        [XmlIgnore] public int EffectiveMin { get { return MinPrice > 0 ? MinPrice : Math.Max(1, BasePrice / 4); } }
        [XmlIgnore] public int EffectiveCeiling { get { return MaxPrice > 0 ? MaxPrice : Math.Max(2, BasePrice * 4); } }
    }

    /// <summary>A named set of lines a station rule can point at.</summary>
    public class EconomyProfile
    {
        public string Name = "";

        [XmlArray("Lines")]
        [XmlArrayItem("Line")]
        public List<StoreLine> Lines = new List<StoreLine>();

        public EconomyProfile() { }
        public EconomyProfile(string name) { Name = name; }
    }

    /// <summary>Live state of one line at one station. Persisted in the save.</summary>
    public class StoreLineState
    {
        public string Item = "";
        public StoreSide Side = StoreSide.Offer;
        public int Amount;
        public int PricePerUnit;

        /// <summary>Cumulative units players have taken (Offer) or delivered (Order).</summary>
        public int Traded;

        /// <summary>
        /// What this ITEM costs HERE, relative to everywhere else.
        ///
        /// 1.0 is the author's price. Below one and this place is cheap in
        /// this item; above one and it is dear. Fixed for the life of the
        /// world, derived from where the station is and what the item is -
        /// see Regional.
        ///
        /// WHY IT IS STORED AND NOT COMPUTED. It never changes, it is read
        /// on every price query, and a number a player can see on a screen
        /// has to be the same number the till charges. Storing it makes
        /// those the same by construction; recomputing it in two places is
        /// how they stop being.
        ///
        /// Defaults to 1.0 on records written before this existed, so an old
        /// save keeps flat pricing until Reconcile fills it in.
        /// </summary>
        public double PriceMultiplier = 1.0;
    }

    // ==================================================================
    //  REGIONAL PRICING - why it is ever worth flying anywhere
    //
    //  PURE. A hash and some arithmetic. No game, no session, no state.
    //
    //  THE PROBLEM IT FIXES. Price was a function of the line's own
    //  elasticity curve and how much of it was left, and nothing else. Two
    //  stations running the same profile with the same stock quoted the
    //  same number, at opposite ends of the system. So there was no
    //  arbitrage anywhere in this mod: nowhere to buy low, nowhere to sell
    //  high, and no reason to move a cargo further than the nearest
    //  station. A trade network where every node has the same prices is a
    //  set of vending machines.
    //
    //  PER REGION AND PER ITEM, which is the part that actually matters. A
    //  region that is uniformly dear is a region you avoid, and that makes
    //  one fewer place worth visiting rather than one more. A region that
    //  is cheap in ore and dear in components, next to one that is the
    //  reverse, is a route - and the route is the thing worth having.
    //
    //  DETERMINISTIC, from a seed stored with the world. The same station
    //  quotes the same price for the same item forever, a reload does not
    //  reshuffle the map, and a bug report comes back with a world where
    //  the numbers are what they were. That rules out string.GetHashCode,
    //  which is not stable across runtimes and would quietly repaint the
    //  economy on a game update.
    // ==================================================================
    public static class Regional
    {
        /// <summary>
        /// FNV-1a, written out rather than borrowed.
        ///
        /// string.GetHashCode is randomised per process on some runtimes and
        /// has changed between framework versions on others. Either would
        /// mean a station's prices shifting under a player for a reason
        /// nobody could ever diagnose.
        /// </summary>
        private static uint Hash(string text)
        {
            unchecked
            {
                uint h = 2166136261u;
                if (text == null) return h;
                for (int i = 0; i < text.Length; i++)
                {
                    h ^= text[i];
                    h *= 16777619u;
                }
                return h;
            }
        }

        /// <summary>
        /// The price multiplier for one item in one region.
        ///
        /// Returns exactly 1.0 when the spread is off or either name is
        /// missing, so a caller never has to check first and a world with
        /// the feature disabled prices exactly as it did before.
        /// </summary>
        public static double Multiplier(int worldSeed, string regionKey,
                                        string item, double spread)
        {
            if (spread <= 0.0) return 1.0;
            if (string.IsNullOrEmpty(regionKey) || string.IsNullOrEmpty(item)) return 1.0;

            // The separators matter. Without them "ore" in region "Pyke2"
            // and "ore2" in region "Pyke" would hash to the same place.
            uint h = Hash(worldSeed.ToString(CultureInfo.InvariantCulture) +
                          "|" + regionKey + "|" + item);

            // 0..1, then -1..1. The division is by 2^32 so the top of the
            // range is reachable and the bottom is not lopsided.
            double t = h / 4294967296.0;
            return 1.0 + spread * (t * 2.0 - 1.0);
        }

        /// <summary>
        /// A region key for somewhere with no planet near it.
        ///
        /// Deep space is quantised into cubes so that two stations in the
        /// same stretch of nothing share a market, and two a long way apart
        /// do not. Floor, not truncate: truncation folds -0.5 and +0.5 onto
        /// the same cell and puts a seam through the world origin.
        /// </summary>
        public static string DeepSpaceKey(Vector3D at, double cellMetres)
        {
            if (cellMetres < 1.0) cellMetres = 1.0;

            long x = (long)Math.Floor(at.X / cellMetres);
            long y = (long)Math.Floor(at.Y / cellMetres);
            long z = (long)Math.Floor(at.Z / cellMetres);

            return "deep:" + x.ToString(CultureInfo.InvariantCulture) +
                   ":" + y.ToString(CultureInfo.InvariantCulture) +
                   ":" + z.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Plain words for a multiplier, or empty when it is close enough to
        /// ordinary not to be worth a player's attention.
        ///
        /// A mechanic nobody can see is a mechanic that does not exist -
        /// this mod has shipped that mistake before. The point of regional
        /// pricing is that somebody notices ore is cheap here and carries
        /// some, so the readout has to say so in words rather than leave it
        /// to be inferred from two numbers on two different screens.
        /// </summary>
        public static string Describe(double multiplier)
        {
            if (multiplier <= 0.90) return "cheap here";
            if (multiplier <= 0.97) return "a little cheap here";
            if (multiplier >= 1.10) return "dear here";
            if (multiplier >= 1.03) return "a little dear here";
            return "";
        }
    }

    /// <summary>
    /// A station this mod is keeping stocked. Persisted, so a station keeps
    /// its prices and its depleted shelves across a reload rather than
    /// resetting to full every time the world loads.
    /// </summary>
    public class StationRecord
    {
        /// <summary>Encounter this station belongs to. 0 for a foreign store.</summary>
        public long EncounterId;

        /// <summary>
        /// Grid carrying the store, used when this record describes a store
        /// block on something this mod did not spawn.
        /// </summary>
        public long GridEntityId;

        public string RuleName = "";
        public string ProfileName = "";

        /// <summary>
        /// Which market this station trades in - a planet, or a cube of deep
        /// space. Resolved once, from where it stood when it was first
        /// stocked, and then kept.
        ///
        /// Kept rather than recomputed because a station that drifts, or one
        /// whose planet is unloaded at the moment somebody asks, must not
        /// change its prices. A shop's prices are a property of the shop.
        /// </summary>
        public string RegionKey = "";

        /// <summary>
        /// What this place is called, copied from its encounter at
        /// creation. Empty on foreign stores, on worlds with SiteNames
        /// off, and on records written before v0.39.0 - Label falls back
        /// to the rule name in every one of those cases.
        /// </summary>
        public string SiteName = "";

        /// <summary>
        /// The name to print. One fallback, in one place, so a station
        /// cannot be called two different things by two commands.
        /// </summary>
        public string Label
        {
            get { return string.IsNullOrEmpty(SiteName) ? RuleName : SiteName; }
        }
        public Vector3D Position;
        public double LastTickSeconds = double.NegativeInfinity;

        /// <summary>0 while the station has never been stocked.</summary>
        public double FirstStockedSeconds;

        /// <summary>
        /// Whether this station carries a store block to hang its catalogue
        /// on.
        ///
        /// It does NOT gate trading. Stock is virtual and delivery goes
        /// straight into the buyer's own inventory, so /hope buy works at a
        /// station with no store block, no cargo container and no conveyor
        /// line anywhere on it. This flag only decides whether there is a
        /// shop SIGN in addition to the LCD panels.
        /// </summary>
        public bool HasStoreFront = true;

        /// <summary>
        /// Faction tag that owns this station. Empty means nobody, which
        /// means crimes against it have no victim and it posts no work.
        /// </summary>
        public string Faction = "";

        /// <summary>
        /// True for a syndicate depot: it buys stolen goods, pays under
        /// book for them, and is the only place that will.
        /// </summary>
        public bool IsSyndicate = false;

        /// <summary>
        /// How far this station's shelves were shrunk to fit the space it
        /// actually has. 1.0 is a station big enough for its whole profile.
        /// Recomputed each tick, so welding a conveyed container onto a
        /// cramped station makes its shop grow on the next pass.
        /// </summary>
        public double StockScale = 1.0;

        /// <summary>
        /// When an adopted store first became unreadable, or 0 while it is
        /// visible. Only absence that LASTS means the station is gone; a
        /// player flying out of range looks the same for a moment.
        /// </summary>
        public double MissingSinceSeconds;

        [XmlArray("Lines")]
        [XmlArrayItem("Line")]
        public List<StoreLineState> Lines = new List<StoreLineState>();

        [XmlIgnore] public bool IsForeign { get { return EncounterId == 0L; } }

        public StoreLineState Find(string item, StoreSide side)
        {
            for (int i = 0; i < Lines.Count; i++)
            {
                var l = Lines[i];
                if (l.Side == side && string.Equals(l.Item, item, StringComparison.OrdinalIgnoreCase))
                    return l;
            }
            return null;
        }
    }

    public static class Economy
    {
        /// <summary>
        /// Price for a line at a given stock level.
        ///
        /// An Offer gets dearer as the shelf empties; an Order gets cheaper
        /// as the buyer fills up. Both are the same curve read from opposite
        /// ends, which is why one formula covers them.
        /// </summary>
        public static int PriceFor(StoreLine line, int amount)
        {
            return PriceFor(line, amount, 1.0);
        }

        /// <summary>
        /// The same curve, shifted by where this station is.
        ///
        /// The regional multiplier goes on BEFORE the author's floor and
        /// ceiling, not after. Those bounds are a statement about what this
        /// item may ever cost, and a region is not entitled to argue with
        /// them - all it decides is where inside them this place sits.
        /// </summary>
        public static int PriceFor(StoreLine line, int amount, double regionMultiplier)
        {
            if (line == null) return 1;
            if (regionMultiplier <= 0.0) regionMultiplier = 1.0;

            int target = line.TargetAmount > 0 ? line.TargetAmount : 1;
            double ratio = (double)amount / target;
            if (ratio < 0.0) ratio = 0.0;
            if (ratio > 2.0) ratio = 2.0;

            // scarcity is +1 at empty, 0 at target, -1 at twice target
            double scarcity = 1.0 - ratio;

            double factor = line.Side == StoreSide.Offer
                ? 1.0 + line.PriceElasticity * scarcity
                : 1.0 - line.PriceElasticity * scarcity;

            double price = line.BasePrice * factor * regionMultiplier;

            int min = line.EffectiveMin;
            int max = line.EffectiveCeiling;
            if (price < min) price = min;
            if (price > max) price = max;

            return (int)Math.Round(price);
        }

        
        /// <summary>
        /// The same line, quantities shrunk to fit the shop.
        ///
        /// Amounts and rates scale; price, elasticity and bounds do not. The
        /// shape of the curve is the author's decision and survives being
        /// run in a smaller room - a shelf at half its target still prices
        /// as a shelf at half its target.
        /// </summary>
        public static StoreLine Scaled(StoreLine line, double scale)
        {
            if (line == null) return null;
            if (scale >= 1.0 || scale < 0.0) return line;

            var copy = new StoreLine
            {
                Item = line.Item,
                Side = line.Side,
                TargetAmount = AtLeastOne(line.TargetAmount, scale),
                MaxAmount = line.MaxAmount > 0 ? AtLeastOne(line.MaxAmount, scale) : 0,
                RestockPerMinute = line.RestockPerMinute * scale,
                BasePrice = line.BasePrice,
                PriceElasticity = line.PriceElasticity,
                MinPrice = line.MinPrice,
                MaxPrice = line.MaxPrice
            };
            return copy;
        }

        private static int AtLeastOne(int value, double scale)
        {
            int scaled = (int)(value * scale);
            return scaled < 1 ? 1 : scaled;
        }

        /// <summary>
        /// Fold one observation of the live shelf into the record and work
        /// out what the shelf should say next.
        ///
        /// observedAmount is what the block currently holds - which is the
        /// state we last wrote MINUS whatever players have traded since. The
        /// difference is the only honest measure of trade we get, and it is
        /// why restocking is computed from the observation rather than from
        /// our own last number.
        /// </summary>
        public static void ApplyTick(StoreLine line, StoreLineState state,
                                     int observedAmount, double now)
        {
            if (line == null || state == null) return;

            // First sight of this line: start it at target rather than zero,
            // so a freshly placed station is open for business immediately.
            if (state.PricePerUnit <= 0 && state.Amount == 0 && state.Traded == 0)
            {
                state.Amount = line.TargetAmount;
                state.PricePerUnit = PriceFor(line, state.Amount, state.PriceMultiplier);
                return;
            }

            if (observedAmount < 0) observedAmount = 0;

            int traded = state.Amount - observedAmount;
            if (traded > 0) state.Traded += traded;

            state.Amount = observedAmount;
        }

        /// <summary>
        /// Restock toward the target and reprice. Separated from ApplyTick so
        /// a caller can observe without restocking, which is what the very
        /// first stocking pass wants.
        /// </summary>
        public static void Restock(StoreLine line, StoreLineState state, double elapsedSeconds)
        {
            if (line == null || state == null) return;
            if (elapsedSeconds <= 0.0) { state.PricePerUnit = PriceFor(line, state.Amount, state.PriceMultiplier); return; }

            // Restock is one-directional: toward the target, never past it.
            // An Order that players have over-filled drains back down at the
            // same rate, so a station that bought too much stops buying.
            double delta = line.RestockPerMinute * (elapsedSeconds / 60.0);

            if (state.Amount < line.TargetAmount)
            {
                state.Amount = (int)Math.Min(line.TargetAmount, state.Amount + delta);
            }
            else if (state.Amount > line.EffectiveMax)
            {
                state.Amount = (int)Math.Max(line.EffectiveMax, state.Amount - delta);
            }

            if (state.Amount < 0) state.Amount = 0;
            if (state.Amount > line.EffectiveMax) state.Amount = line.EffectiveMax;

            state.PricePerUnit = PriceFor(line, state.Amount, state.PriceMultiplier);
        }

        /// <summary>
        /// Make sure the record has a state entry for every line in the
        /// profile, and drop entries for lines the author has since removed.
        /// </summary>
        public static void Reconcile(EconomyProfile profile, StationRecord record)
        {
            if (profile == null || record == null) return;

            for (int i = 0; i < profile.Lines.Count; i++)
            {
                var line = profile.Lines[i];
                if (line == null || string.IsNullOrEmpty(line.Item)) continue;

                if (record.Find(line.Item, line.Side) == null)
                {
                    record.Lines.Add(new StoreLineState
                    {
                        Item = line.Item,
                        Side = line.Side,
                        Amount = 0,
                        PricePerUnit = 0,
                        Traded = 0
                    });
                }
            }

            for (int i = record.Lines.Count - 1; i >= 0; i--)
            {
                var s = record.Lines[i];
                bool stillListed = false;
                for (int j = 0; j < profile.Lines.Count; j++)
                {
                    var line = profile.Lines[j];
                    if (line == null) continue;
                    if (line.Side == s.Side &&
                        string.Equals(line.Item, s.Item, StringComparison.OrdinalIgnoreCase))
                    { stillListed = true; break; }
                }
                if (!stillListed) record.Lines.RemoveAt(i);
            }
        }

        /// <summary>Default profiles, so a fresh world has something to trade with.</summary>
        /// <summary>
        /// The Offer amounts and restock rates shipped before v0.13.0, which
        /// were sized as if a station had a warehouse. They asked for about
        /// 180 m3 against a store block's few, so every shelf ended up
        /// scaled to nearly nothing. Kept here only so a saved config
        /// carrying them can be recognised and retuned.
        /// </summary>
        private static readonly string[] LegacyOfferSignatures =
        {
            "TradeOutpost|Ingot/Iron=40000@1200|Ingot/Silicon=12000@300|Component/SteelPlate=8000@200|" +
            "Component/Construction=6000@150|Component/Motor=1500@30|Component/Computer=2500@60",

            "MiningStation|Ore/Iron=80000@2500|Ore/Nickel=25000@600|Ore/Cobalt=15000@350|Ore/Silicon=30000@700",

            "MilitaryDepot|Component/MetalGrid=3000@80|Component/PowerCell=2000@50|" +
            "Component/Superconductor=800@15"
        };

        /// <summary>
        /// A profile's Offer lines as a comparable string. Orders are left
        /// out: they never occupied shelf space, so they were never wrong.
        /// </summary>
        private static string OfferSignature(EconomyProfile profile)
        {
            if (profile == null) return "";

            var sb = new System.Text.StringBuilder();
            sb.Append(profile.Name);
            for (int i = 0; i < profile.Lines.Count; i++)
            {
                var l = profile.Lines[i];
                if (l == null || l.Side != StoreSide.Offer) continue;
                sb.Append('|').Append(l.Item).Append('=').Append(l.TargetAmount)
                  .Append('@').Append((int)l.RestockPerMinute);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Retune shipped profiles that still carry the pre-v0.13.0 amounts.
        /// Only an EXACT match is touched: an author who changed a single
        /// number has made a decision, and a station too small for it will
        /// scale the shelves rather than overrule them.
        ///
        /// Returns true if anything changed.
        /// </summary>
        public static bool RetuneLegacyProfiles(List<EconomyProfile> profiles, List<string> warnings)
        {
            if (profiles == null) return false;

            var fresh = CreateDefaultProfiles();
            bool changed = false;

            for (int i = 0; i < profiles.Count; i++)
            {
                string sig = OfferSignature(profiles[i]);

                bool legacy = false;
                for (int k = 0; k < LegacyOfferSignatures.Length; k++)
                    if (sig == LegacyOfferSignatures[k]) { legacy = true; break; }
                if (!legacy) continue;

                EconomyProfile replacement = FindProfile(fresh, profiles[i].Name);
                if (replacement == null) continue;

                // Offers only. An author's Order lines are their own business
                // and were never part of the problem.
                for (int j = profiles[i].Lines.Count - 1; j >= 0; j--)
                    if (profiles[i].Lines[j] != null && profiles[i].Lines[j].Side == StoreSide.Offer)
                        profiles[i].Lines.RemoveAt(j);

                for (int j = 0; j < replacement.Lines.Count; j++)
                    if (replacement.Lines[j].Side == StoreSide.Offer)
                        profiles[i].Lines.Insert(j, replacement.Lines[j]);

                changed = true;
                if (warnings != null)
                    warnings.Add("Economy profile '" + profiles[i].Name + "' still had the " +
                                 "pre-v0.13.0 Offer amounts, which ask for far more goods than a " +
                                 "station can physically hold. Retuned them to fit. Edit <Lines> " +
                                 "if you want the bigger numbers back.");
            }

            return changed;
        }

        /// <summary>
        /// How far every Offer has to shrink for the whole shelf to fit in
        /// the space the station actually has.
        ///
        /// A store block holds 6.25 m3. A profile that asks for 8000 steel
        /// plates wants 24 m3 of it. Something has to give, and it must be
        /// the listed amount - a listing the cargo cannot back is exactly
        /// what makes a sale fail with "not enough amount of the item".
        ///
        /// Returns 1.0 when it all fits, or the fraction that does.
        /// </summary>
        public static double FitFactor(double desiredVolume, double capacityVolume, double headroom)
        {
            if (headroom <= 0.0 || headroom > 1.0) headroom = 0.9;
            if (desiredVolume <= 0.0) return 1.0;

            // A capacity we could not measure must not silently empty every
            // shelf in the world. Unknown means "carry on as before".
            if (capacityVolume < 0.0) return 1.0;

            double allowed = capacityVolume * headroom;
            if (allowed <= 0.0) return 0.0;
            if (desiredVolume <= allowed) return 1.0;

            return allowed / desiredVolume;
        }

        public static List<EconomyProfile> CreateDefaultProfiles()
        {
            var list = new List<EconomyProfile>();

            // Profiles are assembled from the master Catalogue rather than
            // typed out, so every tradeable item in the game has a market
            // somewhere and none of it goes stale when the game adds one.
            //
            // What distinguishes a profile is not WHICH items exist in it
            // but which direction they run and at what margin. A mining
            // post sells you ore and wants components back; a trade post
            // does the opposite. The spread between them IS the trade route
            // - if every station bought and sold everything at book, there
            // would be nothing to haul.

            // ---- a trade post: refined goods out, raw materials in ----
            var trade = new EconomyProfile("TradeOutpost");
            AddAll(trade, Catalogue.Of("Component"), StoreSide.Offer, 1.0, 1.15);
            AddAll(trade, Catalogue.Of("Ingot"), StoreSide.Offer, 0.6, 1.10);
            AddAll(trade, Catalogue.Of("Ore"), StoreSide.Order, 1.0, 0.80);
            AddAll(trade, Catalogue.Band("Ingot", 0, 1000), StoreSide.Order, 0.5, 0.85);
            list.Add(trade);

            // ---- a mining station: raw out, finished goods in ----
            var mining = new EconomyProfile { Name = "MiningStation" };
            AddAll(mining, Catalogue.Of("Ore"), StoreSide.Offer, 1.2, 0.90);
            AddAll(mining, Catalogue.Of("Ingot"), StoreSide.Offer, 1.0, 1.05);
            AddAll(mining, Catalogue.Of("Component"), StoreSide.Order, 0.5, 0.85);
            AddAll(mining, Catalogue.Of("PhysicalGunObject"), StoreSide.Order, 0.4, 0.90);
            list.Add(mining);

            // ---- a depot: ordnance and tools, paid for in metal ----
            var depot = new EconomyProfile { Name = "MilitaryDepot" };
            AddAll(depot, Catalogue.Of("AmmoMagazine"), StoreSide.Offer, 1.0, 1.20);
            AddAll(depot, Catalogue.Of("PhysicalGunObject"), StoreSide.Offer, 0.8, 1.20);
            AddAll(depot, Catalogue.Band("Component", 5000, 0), StoreSide.Offer, 0.5, 1.25);
            AddAll(depot, Catalogue.Band("Ingot", 1000, 0), StoreSide.Order, 0.8, 0.90);
            list.Add(depot);

            // ---- an industrial post: the middle of the chain ----
            //
            // Buys ingots, sells the things made from them. This is the
            // profile that makes refining worth doing: it pays over book
            // for ingots and asks over book for what it assembles.
            var works = new EconomyProfile { Name = "Industrial" };
            AddAll(works, Catalogue.Band("Component", 0, 6000), StoreSide.Offer, 1.4, 1.05);
            AddAll(works, Catalogue.Of("Ingot"), StoreSide.Order, 1.2, 1.00);
            AddAll(works, Catalogue.Of("Ore"), StoreSide.Order, 0.8, 0.75);
            list.Add(works);

            // ---- the fence ----
            //
            // Buys EVERYTHING - that is the entire service, and the reason
            // it is worth the trip when nowhere else will take what you are
            // carrying. It pays badly for it, and CrimeSettings.FenceRate
            // is applied on top for goods that are actually hot.
            //
            // It sells what a lawful post will not: the restricted, the
            // rare, and the things with no paperwork. Small quantities and
            // steep prices, because a syndicate depot is not a supply chain.
            var market = new EconomyProfile { Name = "BlackMarket" };
            AddAll(market, Catalogue.All, StoreSide.Order, 0.7, 0.65);
            AddAll(market, Catalogue.Band("Component", 50000, 0), StoreSide.Offer, 0.25, 1.60);
            AddAll(market, Catalogue.Band("Ingot", 5000, 0), StoreSide.Offer, 0.3, 1.50);
            AddAll(market, Catalogue.Band("AmmoMagazine", 20000, 0), StoreSide.Offer, 0.35, 1.55);
            AddAll(market, Catalogue.Band("PhysicalGunObject", 15000, 0), StoreSide.Offer, 0.3, 1.50);
            list.Add(market);

            return list;
        }

        /// <summary>
        /// Add a whole slice of the catalogue to a profile at once.
        ///
        /// stockShare scales how much of it the station keeps; priceShare
        /// is the margin over or under book. A line already present is left
        /// alone, so a profile can list a specific item first and then
        /// bulk-add its category without the bulk overwriting the choice.
        /// </summary>
        private static void AddAll(EconomyProfile p, IList<CatalogueEntry> entries,
                                   StoreSide side, double stockShare, double priceShare)
        {
            if (p == null || entries == null) return;

            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e == null) continue;

                bool already = false;
                for (int j = 0; j < p.Lines.Count; j++)
                {
                    var l = p.Lines[j];
                    if (l != null && l.Side == side &&
                        string.Equals(l.Item, e.Item, StringComparison.OrdinalIgnoreCase))
                    { already = true; break; }
                }
                if (already) continue;

                p.Lines.Add(Catalogue.Line(e, side, stockShare, priceShare));
            }
        }

        /// <summary>Clamp hand-edited nonsense. Mirrors EncounterConfig.Sanitize.</summary>
        public static void Sanitize(List<EconomyProfile> profiles, List<string> warnings)
        {
            if (profiles == null) return;

            for (int i = 0; i < profiles.Count; i++)
            {
                var p = profiles[i];
                if (p == null) continue;
                if (string.IsNullOrEmpty(p.Name)) p.Name = "profile" + i;
                if (p.Lines == null) p.Lines = new List<StoreLine>();

                for (int j = p.Lines.Count - 1; j >= 0; j--)
                {
                    var l = p.Lines[j];
                    if (l == null || string.IsNullOrEmpty(l.Item) || l.Item.Trim().Length == 0)
                    {
                        p.Lines.RemoveAt(j);
                        continue;
                    }

                    l.Item = l.Item.Trim();

                    // A line with no slash cannot be turned into a definition
                    // id, and would otherwise fail silently at stocking time.
                    if (l.Item.IndexOf('/') < 0 && warnings != null)
                        warnings.Add("Economy profile '" + p.Name + "': item '" + l.Item +
                                     "' is not Type/Subtype and will not resolve.");

                    if (l.TargetAmount < 1) l.TargetAmount = 1;
                    if (l.MaxAmount < 0) l.MaxAmount = 0;
                    if (l.MaxAmount > 0 && l.MaxAmount < l.TargetAmount) l.MaxAmount = l.TargetAmount;
                    if (l.RestockPerMinute < 0.0) l.RestockPerMinute = 0.0;
                    if (l.BasePrice < 1) l.BasePrice = 1;
                    if (l.PriceElasticity < 0.0) l.PriceElasticity = 0.0;
                    if (l.PriceElasticity > 4.0) l.PriceElasticity = 4.0;
                    if (l.MinPrice < 0) l.MinPrice = 0;
                    if (l.MaxPrice < 0) l.MaxPrice = 0;
                    if (l.MaxPrice > 0 && l.MinPrice > l.MaxPrice) l.MinPrice = l.MaxPrice;
                }
            }
        }

        public static EconomyProfile FindProfile(List<EconomyProfile> profiles, string name)
        {
            if (profiles == null || string.IsNullOrEmpty(name)) return null;
            for (int i = 0; i < profiles.Count; i++)
            {
                if (profiles[i] != null &&
                    string.Equals(profiles[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return profiles[i];
            }
            return null;
        }
    }
}
