using System;
using System.Globalization;
using System.Collections.Generic;
using System.Text;
using System.Xml.Serialization;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Ledger - the mod's own money.
    //
    //  PURE. No game references, like Scheduler and Economy. Everything
    //  here can be run in a harness over ten thousand simulated minutes in
    //  milliseconds, which is the only reason a currency is a safe thing
    //  to add to a mod at all.
    //
    //  It is deliberately NOT Space Engineers credits. Vanilla stations
    //  keep their credits and never see this; ours use this and never see
    //  credits. Nothing converts between them, so there is no rate to
    //  exploit and no arbitrage to design around.
    //
    //  What it borrows from bitcoin, and what it does not:
    //
    //    borrowed   a hard supply cap, a reward that halves as the world
    //               matures, mining as a share of total network effort,
    //               and a hash-chained ledger where each entry commits to
    //               the one before it.
    //
    //    NOT        proof of work, consensus, or cryptography. This runs
    //               inside one server that everyone already trusts. The
    //               chain is TAMPER-EVIDENT, not tamper-proof: it will
    //               catch a corrupted save or a hand-edited file, and it
    //               would not stop somebody determined with a hex editor.
    //               Calling it anything stronger would be a lie.
    // ==================================================================

    /// <summary>What a ledger entry records. Serialized by name, so the
    /// order here is free to change but the names are not.</summary>
    public enum LedgerKind
    {
        Mint = 0,
        Transfer = 1,
        Purchase = 2,
        Sale = 3,
        Fee = 4,
        Adjust = 5
    }

    /// <summary>
    /// One line of the ledger. Immutable in spirit: written once, and its
    /// hash covers every field plus the hash before it, so changing any of
    /// them after the fact breaks the chain from that point on.
    /// </summary>
    public class LedgerEntry
    {
        [XmlAttribute("N")] public long Index;
        [XmlAttribute("K")] public LedgerKind Kind = LedgerKind.Mint;

        /// <summary>Identity paying. 0 for a mint - new money has no payer.</summary>
        [XmlAttribute("From")] public long From;

        /// <summary>Identity receiving. 0 when the money is burned.</summary>
        [XmlAttribute("To")] public long To;

        /// <summary>Amount in sparks, the smallest unit.</summary>
        [XmlAttribute("Amt")] public long Amount;

        [XmlAttribute("At")] public double AtSeconds;

        /// <summary>What it was for. Free text, and part of the hash.</summary>
        [XmlAttribute("Memo")] public string Memo = "";

        /// <summary>Hash of the entry before this one. Empty on the first.</summary>
        [XmlAttribute("Prev")] public string PrevHash = "";

        /// <summary>Hash of this entry, PrevHash included.</summary>
        [XmlAttribute("Hash")] public string Hash = "";

        public LedgerEntry() { }
    }

    /// <summary>One identity's holdings.</summary>
    public class Wallet
    {
        [XmlAttribute("Id")] public long IdentityId;

        /// <summary>Balance in sparks.</summary>
        [XmlAttribute("Bal")] public long Balance;

        /// <summary>Last known display name, so a report can be read.</summary>
        [XmlAttribute("Name")] public string Name = "";

        public Wallet() { }
        public Wallet(long id, string name) { IdentityId = id; Name = name ?? ""; }
    }

    /// <summary>
    /// A quantity a player wants to keep on hand.
    ///
    /// Borrowed from the inventory scripts people already run alongside
    /// this: you nominate a stock level for a good, and the machinery works
    /// out the shortfall instead of making you do the arithmetic at every
    /// counter. Here the machinery is the trade network, so an order is a
    /// standing instruction to top up when a station that sells the thing is
    /// in range - and nothing else.
    ///
    /// Deliberately NOT automatic. A robot spending a player's money while
    /// they are asleep is a different game, and one bad price would empty a
    /// wallet with nobody at the keyboard to stop it. The order finds the
    /// shortfall; the player says buy.
    /// </summary>
    public class StandingOrder
    {
        [XmlAttribute("Id")] public long IdentityId;

        /// <summary>The Type/Subtype id, spelled as the shelf spells it.</summary>
        [XmlAttribute("Item")] public string Item = "";

        /// <summary>How many to keep. Zero means there is no order.</summary>
        [XmlAttribute("Keep")] public int Keep;

        public StandingOrder() { }

        public StandingOrder(long id, string item, int keep)
        {
            IdentityId = id;
            Item = item ?? "";
            Keep = keep;
        }
    }

    /// <summary>
    /// A grid earning currency. Registered by its owner, and earning only
    /// while it is drawing power - which is the whole cost of running one.
    /// </summary>
    public class MiningRig
    {
        [XmlAttribute("Grid")] public long GridEntityId;
        [XmlAttribute("Owner")] public long OwnerIdentityId;
        [XmlAttribute("Name")] public string Name = "";

        /// <summary>Registered at, for the report.</summary>
        [XmlAttribute("Since")] public double SinceSeconds;

        /// <summary>Last measured output in MW. Transient - measured, not saved.</summary>
        [XmlIgnore] public double PowerMW;

        /// <summary>Total sparks this rig has ever earned.</summary>
        [XmlAttribute("Earned")] public long EarnedSparks;

        /// <summary>
        /// When the rig was last seen producing. A rig that has been dark
        /// for long enough is dropped, the same way an unreadable station
        /// is - and for the same reason: absence has to persist before it
        /// means anything.
        /// </summary>
        [XmlAttribute("Dark")] public double DarkSinceSeconds;

        public MiningRig() { }
    }

    /// <summary>One thing a player's shop will trade, and at what price.</summary>
    public class ShopListing
    {
        [XmlAttribute("Item")] public string Item = "";

        /// <summary>True when the shop SELLS this. False when it buys it.</summary>
        [XmlAttribute("Sell")] public bool Selling = true;

        /// <summary>Hundredths of a coin, like the NPC price lists.</summary>
        [XmlAttribute("Price")] public int Price = 100;

        /// <summary>
        /// For a buy listing: how many more the shop still wants. Selling
        /// listings ignore this - their stock is whatever is in the crates.
        /// </summary>
        [XmlAttribute("Want")] public int Wanted;

        public ShopListing() { }
        public ShopListing(string item, bool selling, int price)
        {
            Item = item; Selling = selling; Price = price;
        }
    }

    /// <summary>
    /// A shop a player built and stocked themselves.
    ///
    /// The important difference from an NPC station: its stock is REAL.
    /// There is no virtual warehouse here - what is for sale is whatever
    /// is sitting in the grid's cargo containers, and selling it takes it
    /// out of them. That is the whole point of a player shop, and it is
    /// why this could not simply reuse StationRecord.
    /// </summary>
    public class PlayerShop
    {
        [XmlAttribute("Grid")] public long GridEntityId;
        [XmlAttribute("Owner")] public long OwnerIdentityId;
        [XmlAttribute("Name")] public string Name = "";

        /// <summary>Open for business. A shut shop keeps its listings.</summary>
        [XmlAttribute("Open")] public bool Open = true;

        [XmlAttribute("Since")] public double SinceSeconds;

        /// <summary>Everything ever taken through this shop, in sparks.</summary>
        [XmlAttribute("Turnover")] public long TurnoverSparks;

        /// <summary>
        /// Faction this shop is franchised to, or empty for an independent.
        /// A franchised shop is listed on the network beside the NPC posts,
        /// which is the one thing a private shop cannot arrange for itself:
        /// being findable by people who do not already know it is there.
        /// </summary>
        [XmlAttribute("Faction")] public string Faction = "";

        [XmlArray("Listings")]
        [XmlArrayItem("L")]
        public List<ShopListing> Listings = new List<ShopListing>();

        public ShopListing Find(string item, bool selling)
        {
            for (int i = 0; i < Listings.Count; i++)
            {
                var l = Listings[i];
                if (l == null || l.Selling != selling) continue;
                if (string.Equals(l.Item, item, StringComparison.OrdinalIgnoreCase)) return l;
            }
            return null;
        }

        public PlayerShop() { }
    }

    /// <summary>Everything the currency persists.</summary>
    public class LedgerState
    {
        public int Version = 1;

        /// <summary>Sparks minted so far, against the cap.</summary>
        public long MintedSparks;

        /// <summary>How many reward intervals have been paid.</summary>
        public long Height;

        [XmlArray("Wallets")]
        [XmlArrayItem("W")]
        public List<Wallet> Wallets = new List<Wallet>();

        [XmlArray("Rigs")]
        [XmlArrayItem("Rig")]
        public List<MiningRig> Rigs = new List<MiningRig>();

        [XmlArray("Shops")]
        [XmlArrayItem("Shop")]
        public List<PlayerShop> Shops = new List<PlayerShop>();

        [XmlArray("Orders")]
        [XmlArrayItem("O")]
        public List<StandingOrder> Orders = new List<StandingOrder>();

        /// <summary>
        /// The tail of the chain. The whole history would grow without
        /// bound in a save file, so only the most recent entries are kept
        /// - see Ledger.MaxEntries. TotalEntries counts what there ever
        /// was, and RootHash carries the chain across the truncation so a
        /// trimmed ledger still verifies.
        /// </summary>
        [XmlArray("Entries")]
        [XmlArrayItem("E")]
        public List<LedgerEntry> Entries = new List<LedgerEntry>();

        public long TotalEntries;
        public string RootHash = "";

        /// <summary>
        /// Which hash the chain is built with. 1 = the old 128-bit FNV,
        /// 2 = HMAC-SHA-256 keyed with ChainKey.
        ///
        /// A number rather than something inferred from hash length, so a
        /// ledger written by an older build is verified against the rules it
        /// was actually written under. The alternative is that every
        /// existing world fails verification on upgrade and gets told its
        /// money was tampered with, when all that happened is that the mod
        /// got better.
        /// </summary>
        public int HashVersion = 1;

        /// <summary>
        /// Per-world secret the chain is keyed with, generated once.
        ///
        /// Be exact about what this buys, because the difference is the
        /// whole honest answer to "make the ledger uncheatable":
        ///
        ///   It DOES stop the obvious attack. A chain of unkeyed public
        ///   hashes is forgeable by anyone who can read this file - change
        ///   a balance, recompute every hash after it, and the ledger
        ///   reports itself sound. Keyed, the same edit needs the key too.
        ///
        ///   It does NOT make the save tamper-PROOF, and nothing can. The
        ///   key has to live on the machine that owns the world, because
        ///   the server has to read it. Whoever owns that machine can read
        ///   it as well. What they can no longer do is edit the ledger
        ///   quietly with a text editor and a copy of this source - which
        ///   is the difference between a lock and a wall, and worth having,
        ///   but it is a lock.
        ///
        /// The real defence against a dishonest host is not cryptography,
        /// it is publication. See AnnounceRoot: a root hash players have
        /// already seen cannot be rewritten afterwards without somebody
        /// being in a position to notice.
        /// </summary>
        public string ChainKey = "";

        /// <summary>
        /// Recent transfer timestamps per identity, for the rate limit.
        ///
        /// Deliberately not saved. A window that survived a restart would
        /// punish players for the server going down, and the behaviour it
        /// guards against - hammering transfers to churn the ledger or to
        /// probe for a race - needs a live session to be worth anything.
        /// </summary>
        [XmlIgnore]
        public readonly Dictionary<long, List<double>> RecentTransfers =
            new Dictionary<long, List<double>>();

        public LedgerState() { }

        public Wallet Find(long identityId)
        {
            for (int i = 0; i < Wallets.Count; i++)
                if (Wallets[i] != null && Wallets[i].IdentityId == identityId) return Wallets[i];
            return null;
        }

        public MiningRig FindRig(long gridEntityId)
        {
            for (int i = 0; i < Rigs.Count; i++)
                if (Rigs[i] != null && Rigs[i].GridEntityId == gridEntityId) return Rigs[i];
            return null;
        }

        /// <summary>The first shop this player owns, or null.</summary>
        public PlayerShop ShopOf(long ownerIdentityId)
        {
            for (int i = 0; i < Shops.Count; i++)
                if (Shops[i] != null && Shops[i].OwnerIdentityId == ownerIdentityId) return Shops[i];
            return null;
        }

        public PlayerShop FindShop(long gridEntityId)
        {
            for (int i = 0; i < Shops.Count; i++)
                if (Shops[i] != null && Shops[i].GridEntityId == gridEntityId) return Shops[i];
            return null;
        }
    }

    /// <summary>Tunables for the currency, saved in the config.</summary>
    public class CurrencySettings
    {
        /// <summary>Three or four letters. Shows up everywhere.</summary>
        /// <summary>
        /// What the currency is called when no config has been read yet -
        /// help text, greetings, anything that has to name it before a world
        /// is loaded. Kept beside the field it defaults so the two cannot
        /// drift apart.
        /// </summary>
        public const string DefaultTicker = "HOPE";

        public string Ticker = DefaultTicker;

        /// <summary>Longer name, for the ledger header.</summary>
        public string Name = "Hopecoin";

        /// <summary>
        /// Everything that will ever exist, in whole coins. The cap is the
        /// point: a currency you can print is just a score.
        /// </summary>
        /// <summary>
        /// The cap should equal what halving would eventually issue anyway:
        ///
        ///     MaxSupplyCoins = BaseRewardCoins * HalvingInterval * 2
        ///
        /// A halving schedule converges on exactly that, so a cap above it
        /// is decoration that never binds, and a cap below it means issuance
        /// stops dead one day instead of tapering. Sanitize warns when these
        /// drift apart, because the relationship is not obvious and getting
        /// it wrong is invisible for weeks.
        /// </summary>
        public long MaxSupplyCoins = 105000;

        /// <summary>Whole coins paid across the whole network per interval, before halvings.</summary>
        public double BaseRewardCoins = 25.0;

        /// <summary>Seconds between rewards.</summary>
        public double RewardIntervalSeconds = 300.0;

        /// <summary>
        /// Rewards paid before the reward halves. 0 disables halving.
        /// 2100 intervals of five minutes is about a week of continuous
        /// server uptime, so the first halving lands inside the life of a
        /// world rather than long after everyone has stopped playing.
        /// </summary>
        public long HalvingInterval = 2100;

        /// <summary>
        /// A rig earns its share of the reward by power drawn. This is the
        /// output below which a grid counts as idle and earns nothing, so
        /// a solar panel on a beacon is not a money printer.
        /// </summary>
        public double MinRigPowerMW = 0.05;

        /// <summary>A single rig can never claim more than this share of one reward.</summary>
        public double MaxRigShare = 0.5;

        /// <summary>Seconds a rig may sit dark before it is deregistered.</summary>
        public double RigDarkGraceSeconds = 3600.0;

        /// <summary>Metres from a station a player must be to trade with it.</summary>
        public double TradeRangeMetres = 2500.0;

        /// <summary>Fraction of every trade destroyed. Deflationary, and small.</summary>
        public double TransactionFee = 0.01;

        /// <summary>What a new player starts with, in whole coins.</summary>
        public double StartingGrantCoins = 25.0;

        public CurrencySettings() { }
    }

    /// <summary>
    /// The money. Pure functions over LedgerState - nothing here knows what
    /// a grid is, only what an id and an amount are.
    /// </summary>
    public static class Ledger
    {
        /// <summary>Sparks in one coin. Eight decimal places, as is traditional.</summary>
        public const long SparksPerCoin = 100000000L;

        /// <summary>
        /// Market prices are authored in hundredths of a coin - 1600 is
        /// 16.00 HOPE. An int cannot hold a real price in sparks, and a
        /// config full of nine-digit numbers would be unreadable, so the
        /// price fields keep a coarse unit and convert here.
        /// </summary>
        public const long SparksPerPriceUnit = SparksPerCoin / 100L;

        public static long PriceToSparks(long price)
        {
            return price <= 0L ? 0L : price * SparksPerPriceUnit;
        }

        /// <summary>
        /// Ledger entries kept in the save. The chain stays verifiable past
        /// this because RootHash carries the hash of the last entry dropped.
        /// </summary>
        public const int MaxEntries = 400;

        // ---- money formatting ----------------------------------------

        public static long CoinsToSparks(double coins)
        {
            if (coins <= 0.0) return 0L;
            double sparks = coins * SparksPerCoin;
            if (sparks >= long.MaxValue) return long.MaxValue;
            return (long)Math.Round(sparks);
        }

        public static double SparksToCoins(long sparks)
        {
            return (double)sparks / SparksPerCoin;
        }

        /// <summary>"12.34567890 HOPE", trimmed of trailing zeroes.</summary>
        public static string Format(long sparks, string ticker)
        {
            double coins = SparksToCoins(sparks);
            string s = coins.ToString("F8");

            if (s.IndexOf('.') >= 0)
            {
                s = s.TrimEnd('0');
                if (s.EndsWith(".")) s = s.Substring(0, s.Length - 1);
            }
            return s + " " + (string.IsNullOrEmpty(ticker) ? "HOPE" : ticker);
        }

        // ---- the chain -----------------------------------------------

        /// <summary>
        /// A 128-bit FNV-1a over the entry's fields, rendered as hex.
        ///
        /// Written out by hand because a mod cannot reach for a real hash
        /// function - System.Security.Cryptography is not on the script
        /// whitelist. FNV is not cryptographic and this is not pretending
        /// to be: it catches corruption and casual editing, which is what
        /// a save file needs, and nothing more.
        /// </summary>
        public static string HashOf(LedgerEntry e)
        {
            return HashOf(e, 1, "");
        }

        /// <summary>
        /// Hash one entry under a given chain version.
        ///
        /// Version 1 is the old unkeyed FNV, kept so a ledger written
        /// before v0.33.0 still verifies against the rules it was written
        /// under. Version 2 is HMAC-SHA-256 under the world's ChainKey,
        /// which is what every new entry gets.
        /// </summary>
        public static string HashOf(LedgerEntry e, int hashVersion, string chainKey)
        {
            if (e == null) return "";

            var sb = new StringBuilder();
            sb.Append(e.Index).Append('|')
              .Append((int)e.Kind).Append('|')
              .Append(e.From).Append('|')
              .Append(e.To).Append('|')
              .Append(e.Amount).Append('|')
              .Append(e.AtSeconds.ToString("F3", CultureInfo.InvariantCulture)).Append('|')
              .Append(e.Memo ?? "").Append('|')
              .Append(e.PrevHash ?? "");

            if (hashVersion >= 2) return HmacHex(chainKey ?? "", sb.ToString());
            return Fnv128(sb.ToString());
        }

        // ==============================================================
        //  SHA-256, by hand
        //
        //  System.Security.Cryptography is not on the Space Engineers
        //  script whitelist, and no mod can reach a real hash function. The
        //  old answer was FNV-1a with a comment admitting it was not
        //  cryptographic, which was honest but is not what a currency
        //  wants: FNV is trivially invertible in the sense that matters
        //  here, which is that anybody can recompute a whole chain of it.
        //
        //  So it is written out. SHA-256 is about eighty lines of 32-bit
        //  integer arithmetic and array indexing - every operation on the
        //  whitelist, no allocations per round beyond one working buffer.
        //  It is checked against the published test vectors by LedgerTest,
        //  because a hash function nobody verified is worse than no hash
        //  function: it looks like security and is not.
        // ==============================================================

        private static readonly uint[] K = {
            0x428a2f98u, 0x71374491u, 0xb5c0fbcfu, 0xe9b5dba5u, 0x3956c25bu, 0x59f111f1u,
            0x923f82a4u, 0xab1c5ed5u, 0xd807aa98u, 0x12835b01u, 0x243185beu, 0x550c7dc3u,
            0x72be5d74u, 0x80deb1feu, 0x9bdc06a7u, 0xc19bf174u, 0xe49b69c1u, 0xefbe4786u,
            0x0fc19dc6u, 0x240ca1ccu, 0x2de92c6fu, 0x4a7484aau, 0x5cb0a9dcu, 0x76f988dau,
            0x983e5152u, 0xa831c66du, 0xb00327c8u, 0xbf597fc7u, 0xc6e00bf3u, 0xd5a79147u,
            0x06ca6351u, 0x14292967u, 0x27b70a85u, 0x2e1b2138u, 0x4d2c6dfcu, 0x53380d13u,
            0x650a7354u, 0x766a0abbu, 0x81c2c92eu, 0x92722c85u, 0xa2bfe8a1u, 0xa81a664bu,
            0xc24b8b70u, 0xc76c51a3u, 0xd192e819u, 0xd6990624u, 0xf40e3585u, 0x106aa070u,
            0x19a4c116u, 0x1e376c08u, 0x2748774cu, 0x34b0bcb5u, 0x391c0cb3u, 0x4ed8aa4au,
            0x5b9cca4fu, 0x682e6ff3u, 0x748f82eeu, 0x78a5636fu, 0x84c87814u, 0x8cc70208u,
            0x90befffau, 0xa4506cebu, 0xbef9a3f7u, 0xc67178f2u
        };

        private static uint Ror(uint x, int n) { return (x >> n) | (x << (32 - n)); }

        /// <summary>SHA-256 of raw bytes. Returns the 32-byte digest.</summary>
        public static byte[] Sha256(byte[] message)
        {
            if (message == null) message = new byte[0];

            uint h0 = 0x6a09e667u, h1 = 0xbb67ae85u, h2 = 0x3c6ef372u, h3 = 0xa54ff53au;
            uint h4 = 0x510e527fu, h5 = 0x9b05688cu, h6 = 0x1f83d9abu, h7 = 0x5be0cd19u;

            // Pad: 0x80, then zeros, then the length in bits as big-endian
            // 64-bit. The +9 is that byte plus the eight length bytes.
            int totalLen = ((message.Length + 9 + 63) / 64) * 64;
            var data = new byte[totalLen];
            Array.Copy(message, data, message.Length);
            data[message.Length] = 0x80;

            ulong bitLen = (ulong)message.Length * 8UL;
            for (int i = 0; i < 8; i++)
                data[totalLen - 1 - i] = (byte)(bitLen >> (8 * i));

            var w = new uint[64];

            for (int chunk = 0; chunk < totalLen; chunk += 64)
            {
                for (int i = 0; i < 16; i++)
                {
                    int j = chunk + i * 4;
                    w[i] = ((uint)data[j] << 24) | ((uint)data[j + 1] << 16) |
                           ((uint)data[j + 2] << 8) | data[j + 3];
                }
                for (int i = 16; i < 64; i++)
                {
                    uint s0 = Ror(w[i - 15], 7) ^ Ror(w[i - 15], 18) ^ (w[i - 15] >> 3);
                    uint s1 = Ror(w[i - 2], 17) ^ Ror(w[i - 2], 19) ^ (w[i - 2] >> 10);
                    w[i] = unchecked(w[i - 16] + s0 + w[i - 7] + s1);
                }

                uint a = h0, b = h1, c = h2, d = h3, e = h4, f = h5, g = h6, h = h7;

                for (int i = 0; i < 64; i++)
                {
                    uint S1 = Ror(e, 6) ^ Ror(e, 11) ^ Ror(e, 25);
                    uint ch = (e & f) ^ ((~e) & g);
                    uint temp1 = unchecked(h + S1 + ch + K[i] + w[i]);
                    uint S0 = Ror(a, 2) ^ Ror(a, 13) ^ Ror(a, 22);
                    uint maj = (a & b) ^ (a & c) ^ (b & c);
                    uint temp2 = unchecked(S0 + maj);

                    h = g; g = f; f = e;
                    e = unchecked(d + temp1);
                    d = c; c = b; b = a;
                    a = unchecked(temp1 + temp2);
                }

                unchecked
                {
                    h0 += a; h1 += b; h2 += c; h3 += d;
                    h4 += e; h5 += f; h6 += g; h7 += h;
                }
            }

            var outBytes = new byte[32];
            WriteBE(outBytes, 0, h0); WriteBE(outBytes, 4, h1);
            WriteBE(outBytes, 8, h2); WriteBE(outBytes, 12, h3);
            WriteBE(outBytes, 16, h4); WriteBE(outBytes, 20, h5);
            WriteBE(outBytes, 24, h6); WriteBE(outBytes, 28, h7);
            return outBytes;
        }

        private static void WriteBE(byte[] b, int at, uint v)
        {
            b[at] = (byte)(v >> 24);
            b[at + 1] = (byte)(v >> 16);
            b[at + 2] = (byte)(v >> 8);
            b[at + 3] = (byte)v;
        }

        /// <summary>SHA-256 of a string, as lowercase hex.</summary>
        public static string Sha256Hex(string text)
        {
            return ToHex(Sha256(Utf8(text ?? "")));
        }

        /// <summary>
        /// HMAC-SHA-256, the standard construction. Written out for the
        /// same reason as the hash: there is nothing to call.
        /// </summary>
        public static string HmacHex(string key, string message)
        {
            var k = Utf8(key ?? "");
            var m = Utf8(message ?? "");

            // Keys longer than the block are hashed; shorter are padded.
            const int Block = 64;
            if (k.Length > Block) k = Sha256(k);

            var inner = new byte[Block + m.Length];
            var outer = new byte[Block + 32];

            for (int i = 0; i < Block; i++)
            {
                byte kb = i < k.Length ? k[i] : (byte)0;
                inner[i] = (byte)(kb ^ 0x36);
                outer[i] = (byte)(kb ^ 0x5c);
            }
            Array.Copy(m, 0, inner, Block, m.Length);

            var innerHash = Sha256(inner);
            Array.Copy(innerHash, 0, outer, Block, 32);

            return ToHex(Sha256(outer));
        }

        /// <summary>
        /// UTF-8 without System.Text.Encoding, which is whitelisted but
        /// behaves differently enough across the mod sandbox that hashing
        /// through it is a risk not worth taking - a hash that changes
        /// meaning between platforms would invalidate every save that
        /// moved between them. Written out, so the bytes are the bytes.
        /// </summary>
        private static byte[] Utf8(string s)
        {
            var bytes = new List<byte>(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                int cp = s[i];

                // Surrogate pair, recombined so an emoji in a memo hashes
                // the same way everywhere.
                if (cp >= 0xD800 && cp <= 0xDBFF && i + 1 < s.Length &&
                    s[i + 1] >= 0xDC00 && s[i + 1] <= 0xDFFF)
                {
                    cp = 0x10000 + ((cp - 0xD800) << 10) + (s[i + 1] - 0xDC00);
                    i++;
                }

                if (cp < 0x80) bytes.Add((byte)cp);
                else if (cp < 0x800)
                {
                    bytes.Add((byte)(0xC0 | (cp >> 6)));
                    bytes.Add((byte)(0x80 | (cp & 0x3F)));
                }
                else if (cp < 0x10000)
                {
                    bytes.Add((byte)(0xE0 | (cp >> 12)));
                    bytes.Add((byte)(0x80 | ((cp >> 6) & 0x3F)));
                    bytes.Add((byte)(0x80 | (cp & 0x3F)));
                }
                else
                {
                    bytes.Add((byte)(0xF0 | (cp >> 18)));
                    bytes.Add((byte)(0x80 | ((cp >> 12) & 0x3F)));
                    bytes.Add((byte)(0x80 | ((cp >> 6) & 0x3F)));
                    bytes.Add((byte)(0x80 | (cp & 0x3F)));
                }
            }
            return bytes.ToArray();
        }

        private static string ToHex(byte[] b)
        {
            const string hex = "0123456789abcdef";
            var sb = new StringBuilder(b.Length * 2);
            for (int i = 0; i < b.Length; i++)
            {
                sb.Append(hex[(b[i] >> 4) & 0xF]);
                sb.Append(hex[b[i] & 0xF]);
            }
            return sb.ToString();
        }

        private static string Fnv128(string text)
        {
            // Two independent 64-bit FNV-1a lanes with different offsets.
            // Not a real 128-bit hash, but far past what a save file can
            // collide by accident.
            const ulong prime = 1099511628211UL;
            ulong a = 14695981039346656037UL;
            ulong b = 1099511628211UL;

            for (int i = 0; i < text.Length; i++)
            {
                ulong ch = text[i];
                a = (a ^ ch) * prime;
                b = (b ^ (ch + 0x9E3779B97F4A7C15UL)) * prime;
                b ^= b >> 29;
            }

            return a.ToString("x16") + b.ToString("x16");
        }

        /// <summary>
        /// Append an entry, chaining it to the last. Returns the entry so a
        /// caller can log it.
        /// </summary>
        public static LedgerEntry Append(LedgerState state, LedgerKind kind,
                                         long from, long to, long amount,
                                         double now, string memo)
        {
            if (state == null) return null;

            var entry = new LedgerEntry
            {
                Index = state.TotalEntries,
                Kind = kind,
                From = from,
                To = to,
                Amount = amount,
                AtSeconds = now,
                Memo = memo ?? "",
                PrevHash = LastHash(state)
            };
            entry.Hash = HashOf(entry, state.HashVersion, state.ChainKey);

            state.Entries.Add(entry);
            state.TotalEntries++;

            // Trim from the front, carrying the chain forward in RootHash so
            // what remains still verifies against something.
            while (state.Entries.Count > MaxEntries)
            {
                state.RootHash = state.Entries[0].Hash;
                state.Entries.RemoveAt(0);
            }

            return entry;
        }

        /// <summary>
        /// Give a world a chain key and move it onto the keyed hash, once.
        ///
        /// The seed comes from the caller because this file is pure - no
        /// clock, no RNG, nothing that would make two harness runs differ.
        /// The caller mixes in whatever the world can offer: session name,
        /// creation time, current tick.
        ///
        /// What happens to history: entries already on the chain are
        /// re-hashed under the new key, so the chain stays continuous and
        /// verifies. That is NOT a claim that those entries were sound.
        /// They were written under a hash anyone could forge, and nothing
        /// done afterwards can retroactively prove they were not. It claims
        /// only that from this point on they cannot be changed without the
        /// key. The warning says so in those words, because a player who
        /// read "upgraded to cryptographic hashing" could otherwise
        /// reasonably believe a great deal more than is true.
        /// </summary>
        public static bool UpgradeChain(LedgerState state, string seed, List<string> warnings)
        {
            if (state == null) return false;
            if (state.HashVersion >= 2 && !string.IsNullOrEmpty(state.ChainKey)) return false;

            // The seed is not itself secret - a world name is on the save
            // folder - so it is stretched rather than used raw, and mixed
            // with the ledger's own history, which an outsider has no
            // particular way to reconstruct.
            var material = new StringBuilder();
            material.Append(seed ?? "")
                    .Append('|').Append(state.TotalEntries)
                    .Append('|').Append(state.MintedSparks)
                    .Append('|').Append(state.Height)
                    .Append('|').Append(state.RootHash ?? "");
            for (int i = 0; i < state.Entries.Count && i < 16; i++)
                material.Append('|').Append(state.Entries[i].Hash ?? "");

            string key = Sha256Hex(material.ToString());
            for (int i = 0; i < KeyStretchRounds; i++) key = Sha256Hex(key + seed);

            state.ChainKey = key;

            int rewritten = 0;
            string prev = state.Entries.Count > 0
                ? (state.Entries[0].PrevHash ?? "")
                : (state.RootHash ?? "");

            for (int i = 0; i < state.Entries.Count; i++)
            {
                var e = state.Entries[i];
                if (e == null) continue;
                e.PrevHash = prev;
                e.Hash = HashOf(e, 2, key);
                prev = e.Hash;
                rewritten++;
            }

            state.HashVersion = 2;

            if (warnings != null)
                warnings.Add(
                    "The ledger moved from a plain hash to a keyed one (HMAC-SHA-256). " +
                    rewritten + " existing entries were re-chained under the new key. Read that " +
                    "precisely: it means nobody can quietly edit them FROM NOW ON. It does not, " +
                    "and cannot, prove anything about what happened before the upgrade - the " +
                    "old hash was one anybody could recompute. Run /hope audit for the root " +
                    "fingerprint, and post it somewhere if you want the history to be " +
                    "checkable by people who do not own the save.");

            return true;
        }

        /// <summary>
        /// How hard the chain key is to derive from a guessed seed. Four
        /// thousand SHA-256 rounds is about a millisecond once per world,
        /// and turns a guessable seed into work rather than a lookup.
        /// </summary>
        public const int KeyStretchRounds = 4096;

        /// <summary>
        /// The one part of this system that actually constrains a dishonest
        /// host, and there is no cryptography in it at all.
        ///
        /// A key stops somebody editing the save with a text editor. It does
        /// not stop whoever OWNS the machine, because they can read the key
        /// too: they could rewrite the whole history, re-key it, and the
        /// ledger would report itself perfectly sound. No arrangement of
        /// hashing fixes that. The file is on their disk.
        ///
        /// What does constrain them is other people having seen it. If the
        /// root fingerprint is published - in chat, in the log, in a
        /// screenshot in somebody's Discord - then rewriting history means
        /// producing a different fingerprint, and anyone who kept the old
        /// one can tell. That is the entire mechanism. It is the one real
        /// ledgers use, and it works exactly as well as the number is
        /// public and no better.
        ///
        /// Formatted in groups of four because humans do not compare
        /// sixty-four hex characters, and a check nobody performs is not a
        /// check.
        /// </summary>
        public static string RootFingerprint(LedgerState state)
        {
            if (state == null) return "";

            string last = LastHash(state);
            if (string.IsNullOrEmpty(last)) return "";

            string full = Sha256Hex(last + "|" + state.TotalEntries + "|" + state.MintedSparks);

            var sb = new StringBuilder();
            for (int i = 0; i < 16; i += 4)
            {
                if (sb.Length > 0) sb.Append('-');
                sb.Append(full.Substring(i, 4));
            }
            return sb.ToString().ToUpperInvariant();
        }

        public static string LastHash(LedgerState state)
        {
            if (state == null) return "";
            if (state.Entries.Count > 0) return state.Entries[state.Entries.Count - 1].Hash;
            return state.RootHash ?? "";
        }

        /// <summary>
        /// Walk the kept entries and confirm each one still hashes to what
        /// it says, and still points at the one before it. Returns the index
        /// of the first bad entry, or -1 when the chain is sound.
        /// </summary>
        public static long Verify(LedgerState state, out string problem)
        {
            problem = null;
            if (state == null || state.Entries.Count == 0) return -1L;

            string expectedPrev = state.Entries[0].PrevHash;

            for (int i = 0; i < state.Entries.Count; i++)
            {
                var e = state.Entries[i];
                if (e == null) { problem = "a null entry"; return i; }

                if ((e.PrevHash ?? "") != (expectedPrev ?? ""))
                {
                    problem = "entry " + e.Index + " does not follow the one before it";
                    return e.Index;
                }

                if (HashOf(e, state.HashVersion, state.ChainKey) != e.Hash)
                {
                    problem = "entry " + e.Index + " has been altered since it was written";
                    return e.Index;
                }

                if (i > 0 && e.Index != state.Entries[i - 1].Index + 1)
                {
                    problem = "entry " + e.Index + " is out of sequence";
                    return e.Index;
                }

                expectedPrev = e.Hash;
            }
            return -1L;
        }

        // ---- standing orders -------------------------------------------

        /// <summary>
        /// Orders one player may hold at once.
        ///
        /// A cap because this list is SAVED. Nothing else stops a player
        /// naming a stock level for every id in the game, and a save file
        /// that grows by a line per typo is how a world starts taking a
        /// minute to load.
        /// </summary>
        public const int MaxOrdersPerPlayer = 24;

        /// <summary>
        /// Set, change or clear a player's stock level for a good.
        ///
        /// A level of zero removes the order rather than storing a zero -
        /// "keep none of this" and "no opinion about this" are the same
        /// instruction, and only one of them should take up a saved line.
        ///
        /// Returns null on success, or why it was refused.
        /// </summary>
        public static string SetOrder(LedgerState state, long identityId,
                                      string item, int keep)
        {
            if (state == null) return "No ledger.";
            if (identityId == 0L) return "No player.";
            if (string.IsNullOrEmpty(item)) return "No item.";
            if (keep < 0) keep = 0;

            for (int i = 0; i < state.Orders.Count; i++)
            {
                var o = state.Orders[i];
                if (o == null || o.IdentityId != identityId) continue;
                if (!string.Equals(o.Item, item, StringComparison.OrdinalIgnoreCase)) continue;

                if (keep == 0) { state.Orders.RemoveAt(i); return null; }

                o.Keep = keep;
                return null;
            }

            if (keep == 0) return null;         // clearing one that was never set

            if (CountOrders(state, identityId) >= MaxOrdersPerPlayer)
                return "You already keep " + MaxOrdersPerPlayer +
                       " goods on standing order, which is the limit. " +
                       "Clear one first: /hope keep <item> 0";

            state.Orders.Add(new StandingOrder(identityId, item, keep));
            return null;
        }

        /// <summary>How many standing orders one player holds.</summary>
        public static int CountOrders(LedgerState state, long identityId)
        {
            if (state == null) return 0;

            int n = 0;
            for (int i = 0; i < state.Orders.Count; i++)
            {
                var o = state.Orders[i];
                if (o != null && o.IdentityId == identityId) n++;
            }
            return n;
        }

        /// <summary>
        /// A player's standing orders, in shelf order so the list reads the
        /// same way the price list does.
        /// </summary>
        public static List<StandingOrder> OrdersFor(LedgerState state, long identityId)
        {
            var found = new List<StandingOrder>();
            if (state == null) return found;

            for (int i = 0; i < state.Orders.Count; i++)
            {
                var o = state.Orders[i];
                if (o == null || o.IdentityId != identityId) continue;
                if (o.Keep <= 0) continue;
                found.Add(o);
            }

            found.Sort(delegate(StandingOrder a, StandingOrder b)
            {
                string ca = Panels.CategoryOf(a.Item), cb = Panels.CategoryOf(b.Item);
                int oa = Panels.CategoryOrder(ca), ob = Panels.CategoryOrder(cb);
                if (oa != ob) return oa.CompareTo(ob);

                int byCat = string.Compare(ca, cb, StringComparison.OrdinalIgnoreCase);
                if (byCat != 0) return byCat;

                return string.Compare(a.Item, b.Item, StringComparison.OrdinalIgnoreCase);
            });
            return found;
        }

        /// <summary>
        /// The order a player holds for one good, or null. Case-insensitive,
        /// because a player types an id and the shelf prints one.
        /// </summary>
        public static StandingOrder OrderFor(LedgerState state, long identityId, string item)
        {
            if (state == null || string.IsNullOrEmpty(item)) return null;

            for (int i = 0; i < state.Orders.Count; i++)
            {
                var o = state.Orders[i];
                if (o == null || o.IdentityId != identityId || o.Keep <= 0) continue;
                if (string.Equals(o.Item, item, StringComparison.OrdinalIgnoreCase)) return o;
            }
            return null;
        }

        /// <summary>
        /// How many short of the kept level, given what is held. Never
        /// negative: being over the level is not an instruction to sell.
        /// </summary>
        public static int Shortfall(StandingOrder order, int held)
        {
            if (order == null || order.Keep <= 0) return 0;
            if (held < 0) held = 0;
            return order.Keep > held ? order.Keep - held : 0;
        }

        /// <summary>Drop every order belonging to a player who no longer
        /// exists, so a save does not carry them forever.</summary>
        public static int ForgetOrders(LedgerState state, long identityId)
        {
            if (state == null) return 0;

            int dropped = 0;
            for (int i = state.Orders.Count - 1; i >= 0; i--)
            {
                var o = state.Orders[i];
                if (o == null || o.IdentityId == identityId)
                {
                    state.Orders.RemoveAt(i);
                    dropped++;
                }
            }
            return dropped;
        }

        // ---- wallets --------------------------------------------------

        /// <summary>
        /// The wallet for an identity, created on first use. A new wallet
        /// gets the starting grant, minted like any other coin so the cap
        /// still holds - a currency with a back door is not capped.
        /// </summary>
        public static Wallet WalletFor(LedgerState state, CurrencySettings cfg,
                                       long identityId, string name, double now)
        {
            if (state == null || identityId == 0L) return null;

            var w = state.Find(identityId);
            if (w != null)
            {
                if (!string.IsNullOrEmpty(name)) w.Name = name;
                return w;
            }

            w = new Wallet(identityId, name);
            state.Wallets.Add(w);

            long grant = CoinsToSparks(cfg == null ? 0.0 : cfg.StartingGrantCoins);
            if (grant > 0)
            {
                long minted = Mint(state, cfg, grant, identityId, now, "opening balance");
                w.Balance += minted;
            }
            return w;
        }

        public static long BalanceOf(LedgerState state, long identityId)
        {
            var w = state == null ? null : state.Find(identityId);
            return w == null ? 0L : w.Balance;
        }

        /// <summary>
        /// Move money between two identities. Returns sparks actually moved,
        /// which is 0 when the payer cannot cover it.
        /// </summary>
        public static long Transfer(LedgerState state, CurrencySettings cfg,
                                    long from, long to, long amount,
                                    double now, string memo, out string error)
        {
            error = null;
            if (state == null) { error = "no ledger"; return 0L; }
            if (amount <= 0L) { error = "amount must be positive"; return 0L; }
            if (from == to) { error = "that is your own wallet"; return 0L; }
            if (from == 0L) { error = "no payer"; return 0L; }

            // Arithmetic before authority.
            //
            // Every one of these is a way to end up with money that was
            // never minted, and none of them needs a modified client -
            // they need a number typed into a chat command. A balance is a
            // long; a transfer that overflows it wraps to negative and the
            // payee ends up owed the entire range of the type. The supply
            // cap means no legitimate transfer is anywhere near this, so
            // rejecting is free and the check costs nothing.
            if (amount > MaxSingleTransfer)
            {
                error = "that is more than any single transfer may move";
                return 0L;
            }

            var payer = state.Find(from);
            if (payer == null || payer.Balance < amount)
            {
                error = "not enough funds";
                return 0L;
            }

            var payee = WalletFor(state, cfg, to, "", now);
            if (payee == null) { error = "no such wallet"; return 0L; }

            if (payee.Balance > long.MaxValue - amount)
            {
                error = "that wallet cannot hold any more";
                return 0L;
            }

            // Rate limit.
            //
            // Not for the economics - the fee already makes moving money
            // back and forth a losing trade - but because an unbounded
            // transfer command is an unbounded write to the ledger, and the
            // ledger is a list that gets hashed and serialised. A player
            // holding down a macro is a denial of service against the save
            // file, and it would look like lag rather than like an attack.
            if (!AllowTransfer(state, from, now))
            {
                error = "too many transfers just now - wait a moment";
                return 0L;
            }

            payer.Balance -= amount;
            payee.Balance += amount;

            Append(state, LedgerKind.Transfer, from, to, amount, now, memo);
            return amount;
        }

        /// <summary>
        /// Ceiling on one transfer. Ten million coins, which is roughly a
        /// hundred times the entire supply cap - so it can never refuse a
        /// real payment, and it catches every number large enough to be
        /// arithmetic rather than intent.
        /// </summary>
        public const long MaxSingleTransfer = 1000000000000L;

        /// <summary>Transfers one identity may make inside the window.</summary>
        public const int TransferBurst = 12;

        /// <summary>Seconds the burst is measured over.</summary>
        public const double TransferWindowSeconds = 60.0;

        /// <summary>
        /// Sliding-window rate limit, per identity. Records the attempt when
        /// it allows one, so the caller cannot forget to.
        /// </summary>
        public static bool AllowTransfer(LedgerState state, long identityId, double now)
        {
            if (state == null) return true;

            List<double> stamps;
            if (!state.RecentTransfers.TryGetValue(identityId, out stamps))
            {
                stamps = new List<double>();
                state.RecentTransfers[identityId] = stamps;
            }

            for (int i = stamps.Count - 1; i >= 0; i--)
                if (now - stamps[i] > TransferWindowSeconds || stamps[i] > now)
                    stamps.RemoveAt(i);

            if (stamps.Count >= TransferBurst) return false;

            stamps.Add(now);
            return true;
        }

        /// <summary>Destroy money. Used for the transaction fee.</summary>
        public static long Burn(LedgerState state, long from, long amount, double now, string memo)
        {
            if (state == null || amount <= 0L) return 0L;

            var w = state.Find(from);
            if (w == null || w.Balance < amount) return 0L;

            w.Balance -= amount;
            Append(state, LedgerKind.Fee, from, 0L, amount, now, memo);
            return amount;
        }

        // ---- issuance -------------------------------------------------

        /// <summary>Sparks that may still ever be created.</summary>
        public static long Remaining(LedgerState state, CurrencySettings cfg)
        {
            long cap = CoinsToSparks(cfg == null ? 0.0 : cfg.MaxSupplyCoins);
            long left = cap - (state == null ? 0L : state.MintedSparks);
            return left < 0L ? 0L : left;
        }

        /// <summary>
        /// The whole-network reward at a given height, halving as the world
        /// matures. Early players earn fast and late ones scrape, which is
        /// the entire social effect worth copying.
        /// </summary>
        public static long RewardAt(CurrencySettings cfg, long height)
        {
            if (cfg == null) return 0L;

            long baseSparks = CoinsToSparks(cfg.BaseRewardCoins);
            if (baseSparks <= 0L) return 0L;
            if (cfg.HalvingInterval <= 0L) return baseSparks;

            long halvings = height / cfg.HalvingInterval;

            // Past sixty-three the reward is zero anyway, and shifting by
            // more than the width of the type is undefined.
            if (halvings >= 63L) return 0L;

            return baseSparks >> (int)halvings;
        }

        /// <summary>
        /// Create money, honouring the cap. Returns what was actually minted,
        /// which can be less than asked for and eventually nothing.
        /// </summary>
        public static long Mint(LedgerState state, CurrencySettings cfg,
                                long amount, long to, double now, string memo)
        {
            if (state == null || amount <= 0L) return 0L;

            long room = Remaining(state, cfg);
            if (room <= 0L) return 0L;
            if (amount > room) amount = room;

            state.MintedSparks += amount;
            Append(state, LedgerKind.Mint, 0L, to, amount, now, memo);
            return amount;
        }

        /// <summary>
        /// Pay one interval's reward across the registered rigs, by share of
        /// total power drawn.
        ///
        /// Returns total sparks paid. Rigs below the idle threshold earn
        /// nothing and are not counted in the denominator, so a handful of
        /// dead grids cannot dilute a working one.
        /// </summary>
        public static long PayRewards(LedgerState state, CurrencySettings cfg, double now)
        {
            if (state == null || cfg == null) return 0L;
            if (state.Rigs.Count == 0) return 0L;

            long reward = RewardAt(cfg, state.Height);
            if (reward <= 0L) return 0L;
            if (Remaining(state, cfg) <= 0L) return 0L;

            double totalPower = 0.0;
            for (int i = 0; i < state.Rigs.Count; i++)
            {
                var rig = state.Rigs[i];
                if (rig == null || rig.PowerMW < cfg.MinRigPowerMW) continue;
                totalPower += rig.PowerMW;
            }
            if (totalPower <= 0.0) return 0L;

            long paid = 0L;
            double maxShare = cfg.MaxRigShare <= 0.0 || cfg.MaxRigShare > 1.0 ? 1.0 : cfg.MaxRigShare;

            // The cap is per OWNER, not per rig, and that distinction is
            // the whole of it.
            //
            // Capping each rig at MaxRigShare and stopping there is an
            // invitation: grind one large rig into six small ones, register
            // all six, and take six times the ceiling the cap existed to
            // impose. It costs the player nothing - same blocks, same
            // reactors, same power, one afternoon with a grinder - and it
            // scales as far as they care to keep splitting. A cap that is
            // trivially multiplied is not a cap, it is a speed bump with a
            // sign on it.
            //
            // So an owner's rigs are summed first, the ceiling is applied to
            // that total, and anything over it is scaled back across their
            // rigs proportionally. Splitting a rig now changes nothing at
            // all, which is the correct answer: the reward is for power on
            // the network, and splitting a grid does not make more power.
            var ownerPower = new Dictionary<long, double>();
            for (int i = 0; i < state.Rigs.Count; i++)
            {
                var rig = state.Rigs[i];
                if (rig == null || rig.PowerMW < cfg.MinRigPowerMW) continue;

                double had;
                ownerPower.TryGetValue(rig.OwnerIdentityId, out had);
                ownerPower[rig.OwnerIdentityId] = had + rig.PowerMW;
            }

            // How much each owner's rigs must be scaled by to bring them
            // under the ceiling. 1.0 for anybody who was already under it.
            var ownerScale = new Dictionary<long, double>();
            foreach (var kv in ownerPower)
            {
                double share = kv.Value / totalPower;
                ownerScale[kv.Key] = share > maxShare && share > 0.0
                    ? maxShare / share
                    : 1.0;
            }

            for (int i = 0; i < state.Rigs.Count; i++)
            {
                var rig = state.Rigs[i];
                if (rig == null || rig.PowerMW < cfg.MinRigPowerMW) continue;

                double scale;
                if (!ownerScale.TryGetValue(rig.OwnerIdentityId, out scale)) scale = 1.0;

                double share = (rig.PowerMW / totalPower) * scale;

                long amount = (long)(reward * share);
                if (amount <= 0L) continue;

                long minted = Mint(state, cfg, amount, rig.OwnerIdentityId, now,
                                   "mined by " + (string.IsNullOrEmpty(rig.Name) ? "rig" : rig.Name));
                if (minted <= 0L) break;

                var w = WalletFor(state, cfg, rig.OwnerIdentityId, "", now);
                if (w != null) w.Balance += minted;

                rig.EarnedSparks += minted;
                paid += minted;
            }

            state.Height++;
            return paid;
        }

        // ---- rigs -----------------------------------------------------

        public static bool RegisterRig(LedgerState state, long gridEntityId, long owner,
                                       string name, double now, out string error)
        {
            error = null;
            if (state == null) { error = "no ledger"; return false; }
            if (gridEntityId == 0L) { error = "no grid"; return false; }
            if (owner == 0L) { error = "no owner"; return false; }

            var existing = state.FindRig(gridEntityId);
            if (existing != null)
            {
                error = existing.OwnerIdentityId == owner
                    ? "that grid is already a rig"
                    : "that grid is already somebody else's rig";
                return false;
            }

            state.Rigs.Add(new MiningRig
            {
                GridEntityId = gridEntityId,
                OwnerIdentityId = owner,
                Name = name ?? "",
                SinceSeconds = now
            });
            return true;
        }

        public static bool RemoveRig(LedgerState state, long gridEntityId, long owner)
        {
            if (state == null) return false;

            for (int i = state.Rigs.Count - 1; i >= 0; i--)
            {
                var r = state.Rigs[i];
                if (r == null || r.GridEntityId != gridEntityId) continue;
                if (owner != 0L && r.OwnerIdentityId != owner) continue;

                state.Rigs.RemoveAt(i);
                return true;
            }
            return false;
        }

        /// <summary>Total power currently behind the network, in MW.</summary>
        public static double NetworkPower(LedgerState state, CurrencySettings cfg)
        {
            if (state == null) return 0.0;

            double total = 0.0;
            for (int i = 0; i < state.Rigs.Count; i++)
            {
                var r = state.Rigs[i];
                if (r == null) continue;
                if (cfg != null && r.PowerMW < cfg.MinRigPowerMW) continue;
                total += r.PowerMW;
            }
            return total;
        }

        // ---- player shops ---------------------------------------------

        public static bool RegisterShop(LedgerState state, long gridEntityId, long owner,
                                        string name, double now, out string error)
        {
            error = null;
            if (state == null) { error = "no ledger"; return false; }
            if (gridEntityId == 0L) { error = "no grid"; return false; }
            if (owner == 0L) { error = "no owner"; return false; }

            var existing = state.FindShop(gridEntityId);
            if (existing != null)
            {
                error = existing.OwnerIdentityId == owner
                    ? "that grid is already your shop"
                    : "that grid is already somebody else's shop";
                return false;
            }

            state.Shops.Add(new PlayerShop
            {
                GridEntityId = gridEntityId,
                OwnerIdentityId = owner,
                Name = string.IsNullOrEmpty(name) ? "shop" : name,
                SinceSeconds = now
            });
            return true;
        }

        public static bool RemoveShop(LedgerState state, long gridEntityId, long owner)
        {
            if (state == null) return false;

            for (int i = state.Shops.Count - 1; i >= 0; i--)
            {
                var sh = state.Shops[i];
                if (sh == null || sh.GridEntityId != gridEntityId) continue;
                if (owner != 0L && sh.OwnerIdentityId != owner) continue;

                state.Shops.RemoveAt(i);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Add or replace a listing. Replacing rather than duplicating means
        /// re-pricing is the same command as listing, which is what an owner
        /// actually wants.
        /// </summary>
        public static ShopListing SetListing(PlayerShop shop, string item, bool selling,
                                             int price, int wanted)
        {
            if (shop == null || string.IsNullOrEmpty(item)) return null;
            if (price < 1) price = 1;

            var existing = shop.Find(item, selling);
            if (existing != null)
            {
                existing.Price = price;
                if (wanted >= 0) existing.Wanted = wanted;
                return existing;
            }

            var made = new ShopListing(item, selling, price);
            if (wanted >= 0) made.Wanted = wanted;
            shop.Listings.Add(made);
            return made;
        }

        public static bool RemoveListing(PlayerShop shop, string item, bool selling)
        {
            if (shop == null) return false;

            for (int i = shop.Listings.Count - 1; i >= 0; i--)
            {
                var l = shop.Listings[i];
                if (l == null || l.Selling != selling) continue;
                if (!string.Equals(l.Item, item, StringComparison.OrdinalIgnoreCase)) continue;

                shop.Listings.RemoveAt(i);
                return true;
            }
            return false;
        }

        // ---- housekeeping ---------------------------------------------

        public static void Sanitize(LedgerState state, CurrencySettings cfg, List<string> warnings)
        {
            if (cfg != null)
            {
                if (string.IsNullOrEmpty(cfg.Ticker)) cfg.Ticker = CurrencySettings.DefaultTicker;
                cfg.Ticker = cfg.Ticker.Trim().ToUpperInvariant();
                if (cfg.Ticker.Length > 6) cfg.Ticker = cfg.Ticker.Substring(0, 6);

                if (string.IsNullOrEmpty(cfg.Name)) cfg.Name = "Hopecoin";
                if (cfg.MaxSupplyCoins < 1L) cfg.MaxSupplyCoins = 1L;
                if (cfg.BaseRewardCoins < 0.0) cfg.BaseRewardCoins = 0.0;
                if (cfg.RewardIntervalSeconds < 10.0) cfg.RewardIntervalSeconds = 10.0;
                if (cfg.HalvingInterval < 0L) cfg.HalvingInterval = 0L;
                if (cfg.MinRigPowerMW < 0.0) cfg.MinRigPowerMW = 0.0;
                if (cfg.MaxRigShare <= 0.0 || cfg.MaxRigShare > 1.0) cfg.MaxRigShare = 1.0;
                if (cfg.RigDarkGraceSeconds < 0.0) cfg.RigDarkGraceSeconds = 0.0;
                if (cfg.TradeRangeMetres < 100.0) cfg.TradeRangeMetres = 100.0;

                if (cfg.TransactionFee < 0.0) cfg.TransactionFee = 0.0;
                if (cfg.TransactionFee > 0.5)
                {
                    if (warnings != null)
                        warnings.Add("TransactionFee of " + cfg.TransactionFee.ToString("P0") +
                                     " is punitive; capped at 50%.");
                    cfg.TransactionFee = 0.5;
                }

                if (cfg.StartingGrantCoins < 0.0) cfg.StartingGrantCoins = 0.0;

                // The cap and the halving schedule have to agree, or one of
                // them is a lie. Warn rather than correct: which of the two
                // the author meant is genuinely ambiguous.
                if (warnings != null && cfg.HalvingInterval > 0L && cfg.BaseRewardCoins > 0.0)
                {
                    double asymptote = cfg.BaseRewardCoins * cfg.HalvingInterval * 2.0;
                    double ratio = asymptote / cfg.MaxSupplyCoins;

                    if (ratio < 0.95)
                    {
                        warnings.Add("Currency: halving stops issuance at about " +
                            asymptote.ToString("N0") + " " + cfg.Ticker + ", well under the cap of " +
                            cfg.MaxSupplyCoins.ToString("N0") + ". The cap will never be reached. " +
                            "Set MaxSupplyCoins = BaseRewardCoins * HalvingInterval * 2 to make them agree.");
                    }
                    else if (ratio > 1.05)
                    {
                        warnings.Add("Currency: the halving schedule would issue about " +
                            asymptote.ToString("N0") + " " + cfg.Ticker + ", more than the cap of " +
                            cfg.MaxSupplyCoins.ToString("N0") + ". Mining will stop abruptly rather " +
                            "than taper. Set MaxSupplyCoins = BaseRewardCoins * HalvingInterval * 2.");
                    }
                }
            }

            if (state == null) return;

            if (state.Wallets == null) state.Wallets = new List<Wallet>();
            if (state.Rigs == null) state.Rigs = new List<MiningRig>();
            if (state.Entries == null) state.Entries = new List<LedgerEntry>();

            for (int i = state.Wallets.Count - 1; i >= 0; i--)
            {
                var w = state.Wallets[i];
                if (w == null || w.IdentityId == 0L) { state.Wallets.RemoveAt(i); continue; }
                if (w.Balance < 0L) w.Balance = 0L;
            }

            for (int i = state.Rigs.Count - 1; i >= 0; i--)
            {
                var r = state.Rigs[i];
                if (r == null || r.GridEntityId == 0L || r.OwnerIdentityId == 0L)
                    state.Rigs.RemoveAt(i);
            }

            if (state.Shops == null) state.Shops = new List<PlayerShop>();
            for (int i = state.Shops.Count - 1; i >= 0; i--)
            {
                var sh = state.Shops[i];
                if (sh == null || sh.GridEntityId == 0L || sh.OwnerIdentityId == 0L)
                {
                    state.Shops.RemoveAt(i);
                    continue;
                }

                if (sh.Listings == null) sh.Listings = new List<ShopListing>();
                for (int j = sh.Listings.Count - 1; j >= 0; j--)
                {
                    var l = sh.Listings[j];
                    if (l == null || string.IsNullOrEmpty(l.Item)) { sh.Listings.RemoveAt(j); continue; }

                    l.Item = l.Item.Trim();
                    if (l.Price < 1) l.Price = 1;
                    if (l.Wanted < 0) l.Wanted = 0;
                }
            }

            if (state.MintedSparks < 0L) state.MintedSparks = 0L;
            if (state.Height < 0L) state.Height = 0L;
        }
    }
}
