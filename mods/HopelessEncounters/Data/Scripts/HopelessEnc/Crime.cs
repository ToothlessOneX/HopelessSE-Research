using System;
using System.Collections.Generic;
using System.Text;
using System.Xml.Serialization;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Crime - law, contraband, standing, and honest work.
    //
    //  PURE. Same rule as Scheduler, Economy and Ledger: nothing in this
    //  file knows what a grid is. It is handed facts by the director and
    //  answers questions about them.
    //
    //  The model, which is not the obvious one:
    //
    //    Attacking a freighter is not a crime. It is an attack. Ships get
    //    shot at; that is between you and the people shooting back.
    //
    //    TAKING is the crime. Grinding a block off a hull you do not own,
    //    or pulling cargo out of its holds, is theft, and it is theft
    //    against a specific party who will remember it.
    //
    //    Selling what you took is a SECOND crime, committed against the
    //    people who handle stolen goods for a living - which is to say,
    //    committed with them, and against everyone else.
    //
    //  Those stack. Grind a hauler, empty it, and fence the load, and you
    //  have three marks against you, not one. Standing falls further each
    //  time, and it falls with the party you actually wronged.
    //
    //  It is recoverable. Legal work for a faction buys back standing with
    //  that faction, at a deliberately worse rate than crime destroys it -
    //  a reputation is easier to lose than to build, which is the only
    //  thing that makes having one interesting.
    // ==================================================================

    /// <summary>What was done. Order matters: higher is worse.</summary>
    public enum OffenceKind
    {
        /// <summary>Grinding blocks off a hull belonging to somebody else.</summary>
        Vandalism = 0,

        /// <summary>Taking cargo out of somebody else's holds.</summary>
        Theft = 1,

        /// <summary>Trying to sell stolen goods somewhere legitimate.</summary>
        Smuggling = 2,

        /// <summary>Selling stolen goods to the syndicate. A crime WITH them, against everyone else.</summary>
        Fencing = 3
    }

    /// <summary>One entry on a rap sheet.</summary>
    public class Offence
    {
        public OffenceKind Kind;

        /// <summary>Faction tag of the party wronged. Empty means nobody in particular.</summary>
        public string Victim = "";

        /// <summary>Session seconds.</summary>
        public double AtSeconds;

        /// <summary>Reputation actually applied, negative. Recorded so it can be explained.</summary>
        public int Reputation;

        /// <summary>
        /// How many of the victim's people saw it. Stored on the offence
        /// rather than recomputed, because by the time anybody reads the rap
        /// sheet the witnesses have wandered off - and "you were seen" is
        /// part of what happened, not a property of the present.
        /// </summary>
        public int Witnesses;

        /// <summary>Free text for the readout: "14x Iron Ore off Consolidated Haulage".</summary>
        public string Detail = "";

        public Offence() { }
    }

    /// <summary>
    /// A quantity of one item that a specific party wants back.
    ///
    /// Contraband is tracked as a QUANTITY, not as tagged objects, because
    /// Space Engineers items are fungible - a kilo of stolen iron is
    /// physically identical to a kilo of mined iron, and pretending
    /// otherwise means lying to the player about which stack is which.
    ///
    /// So the mod tracks a debt instead: you took 400 iron from Deeprock,
    /// therefore the next 400 iron you try to sell anywhere legitimate is
    /// refused. Sell it honestly for long enough after it cools, or fence
    /// it, and the debt clears. This has the pleasant property of never
    /// confiscating anything the player legitimately mined.
    /// </summary>
    public class ContrabandLot
    {
        public string Item = "";
        public int Amount;

        /// <summary>Faction tag it was taken from.</summary>
        public string Victim = "";

        /// <summary>Session seconds it was taken.</summary>
        public double AtSeconds;

        public ContrabandLot() { }
    }

    /// <summary>
    /// Everything the law knows about one player.
    ///
    /// Nothing in here is touched by death. Dying in Space Engineers is a
    /// respawn, not an exit - the identity is the same identity, and a
    /// record that reset on respawn would make suicide the cheapest way to
    /// launder a reputation. The goods in your pockets are the game's to
    /// take; the debt and the heat are not.
    ///
    /// The corollary is about PURSUIT rather than paperwork: hunters have
    /// to re-acquire, because otherwise dying still works - the record
    /// survives but the two frigates chasing you are left orbiting a corpse
    /// on the far side of the system. See HuntersOut.
    /// </summary>
    public class RapSheet
    {
        public long IdentityId;
        public string DisplayName = "";

        [XmlArray("Offences")]
        [XmlArrayItem("O")]
        public List<Offence> Offences = new List<Offence>();

        [XmlArray("Hot")]
        [XmlArrayItem("Lot")]
        public List<ContrabandLot> Contraband = new List<ContrabandLot>();

        /// <summary>
        /// Reputation this mod has applied per faction, tag -> total delta.
        ///
        /// Tracked separately from the game's own reputation because the
        /// game's number moves for vanilla reasons too, and "how much of
        /// your standing did MY system cost you" is a question the rap
        /// sheet has to be able to answer honestly.
        /// </summary>
        [XmlArray("Standing")]
        [XmlArrayItem("S")]
        public List<StandingEntry> Standing = new List<StandingEntry>();

        /// <summary>Session seconds of the most recent offence of each kind, for rate limiting.</summary>
        [XmlArray("LastOf")]
        [XmlArrayItem("L")]
        public List<OffenceStamp> LastOffence = new List<OffenceStamp>();

        /// <summary>Session seconds somebody was last sent after this player.</summary>
        public double LastHuntedSeconds = double.NegativeInfinity;

        /// <summary>
        /// How many hunters are currently out after this player.
        ///
        /// Decremented when one dies, expires, OR loses the trail - that
        /// last case is what stops death from working as an escape. A
        /// player who respawns halfway across the system leaves their
        /// pursuers with nothing to chase; those hunters stand down, the
        /// count drops, and because the HEAT is untouched the next sweep
        /// simply sends fresh ones to wherever the player now is.
        /// </summary>
        public int HuntersOut;

        /// <summary>Factions this player has been invited to join, so the offer is made once.</summary>
        [XmlArray("Invited")]
        [XmlArrayItem("F")]
        public List<string> Invited = new List<string>();

        public RapSheet() { }
    }

    public class StandingEntry
    {
        public string Faction = "";
        public int Delta;
        public StandingEntry() { }
    }

    public class OffenceStamp
    {
        public int Kind;
        public string Victim = "";
        public double AtSeconds = double.NegativeInfinity;
        public OffenceStamp() { }
    }

    // ---- honest work -------------------------------------------------

    public enum JobState
    {
        Offered = 0,
        Taken = 1,
        Delivered = 2,
        Expired = 3
    }

    /// <summary>
    /// What kind of work this is.
    ///
    /// The criminal path needed its own economics. Fencing alone pays 60%
    /// of book and costs standing with three factions, while honest hauling
    /// pays 100% and gains standing - which made piracy strictly dominated
    /// and therefore only ever a roleplay handicap, never a choice. A
    /// system that works only if the player agrees to play badly is not
    /// working.
    ///
    /// So the syndicate posts too. Its work pays better than honest work
    /// because it has to; what it costs is the ability to walk into a
    /// lawful station afterwards.
    /// </summary>
    public enum JobKind
    {
        /// <summary>Take goods to a station. Lawful, modest, safe.</summary>
        Haul = 0,

        /// <summary>Destroy a named kind of hauler. Syndicate work.</summary>
        Raid = 1,

        /// <summary>Deliver goods to a syndicate depot, no questions. Pays over book.</summary>
        Smuggle = 2
    }

    /// <summary>
    /// One rung on a faction's ladder.
    ///
    /// Standing used to be a number that only ever closed doors. A ladder
    /// gives it a top as well as a bottom: a discount that makes the
    /// grinding worth it, and at the summit an actual offer of membership.
    /// </summary>
    public class FactionRank
    {
        [XmlAttribute("Name")]
        public string Name = "";

        /// <summary>Reputation at or above which this rank applies.</summary>
        [XmlAttribute("At")]
        public int Reputation;

        /// <summary>
        /// What their stations charge you, as a multiplier on the list
        /// price. Below 1 is a discount on things you buy; the same number
        /// is inverted when they buy FROM you, so a good rank always helps.
        /// </summary>
        [XmlAttribute("Price")]
        public double PriceMultiplier = 1.0;

        /// <summary>True on the rung that comes with an offer to join.</summary>
        [XmlAttribute("Member")]
        public bool OffersMembership = false;

        public FactionRank() { }
        public FactionRank(string name, int at, double price, bool member)
        {
            Name = name; Reputation = at; PriceMultiplier = price; OffersMembership = member;
        }
    }

    /// <summary>
    /// A hauling contract. Deliberately the simplest thing that is still a
    /// job: take this much of this to that station, get paid, get liked.
    ///
    /// It is the counterweight to the crime system. Without it, standing
    /// is a one-way ratchet into hostility and the only rational play is
    /// full piracy - which makes the trade network scenery rather than
    /// something you participate in.
    /// </summary>
    public class Job
    {
        public long Id;
        public JobState State = JobState.Offered;
        public JobKind Kind = JobKind.Haul;

        /// <summary>For a Raid: the encounter rule whose ships are the target.</summary>
        public string TargetRule = "";

        /// <summary>Faction offering it, and the one whose opinion changes.</summary>
        public string Faction = "";

        public string Item = "";
        public int Amount;

        /// <summary>Station rule name the goods must reach.</summary>
        public string Destination = "";

        /// <summary>Encounter id of the destination station.</summary>
        public long DestinationId;

        /// <summary>Where it was posted, for the readout.</summary>
        public string Origin = "";

        public long RewardSparks;
        public int RewardReputation;

        /// <summary>Who took it. 0 while unclaimed.</summary>
        public long HolderId;

        public double PostedAtSeconds;
        public double ExpiresAtSeconds;

        /// <summary>
        /// The game contract standing in for this job on a station's contract
        /// block, or 0 if there is none.
        ///
        /// It lives on the Job rather than in a side table so the two cannot
        /// desync: a job that is gone takes its contract id with it, and a
        /// reload cannot resurrect a link to a job that no longer exists.
        /// </summary>
        public long ContractId;

        public Job() { }
    }

    /// <summary>The whole legal apparatus, persisted with the world.</summary>
    public class CrimeState
    {
        public int Version = 1;

        [XmlArray("Sheets")]
        [XmlArrayItem("Sheet")]
        public List<RapSheet> Sheets = new List<RapSheet>();

        [XmlArray("Jobs")]
        [XmlArrayItem("Job")]
        public List<Job> Jobs = new List<Job>();

        public long NextJobId = 1;

        /// <summary>Session seconds of the last job-board refresh.</summary>
        public double LastPostingSeconds = double.NegativeInfinity;

        /// <summary>Session seconds of the last sweep for players worth hunting.</summary>
        public double LastBountySeconds = double.NegativeInfinity;

        public CrimeState() { }

        public RapSheet Find(long identityId)
        {
            for (int i = 0; i < Sheets.Count; i++)
                if (Sheets[i] != null && Sheets[i].IdentityId == identityId) return Sheets[i];
            return null;
        }

        public Job FindJob(long id)
        {
            for (int i = 0; i < Jobs.Count; i++)
                if (Jobs[i] != null && Jobs[i].Id == id) return Jobs[i];
            return null;
        }
    }

    // ---- tuning ------------------------------------------------------

    /// <summary>
    /// What the law costs and what honest work pays.
    ///
    /// Reputation in Space Engineers runs -1500 (hostile) to +1500
    /// (friendly), and the game clamps to that itself, so these numbers
    /// are all relative to a 3000-point scale. A single grind is small on
    /// purpose; stripping a whole hauler is not, because it is a hundred
    /// small things.
    /// </summary>
    public class CrimeSettings
    {
        public bool Enabled = true;

        /// <summary>Reputation lost per grinding offence against the owner.</summary>
        public int VandalismReputation = 8;

        /// <summary>Reputation lost per theft offence.</summary>
        public int TheftReputation = 15;

        /// <summary>Reputation lost for trying to pass stolen goods at a legitimate station.</summary>
        public int SmugglingReputation = 25;

        /// <summary>
        /// Reputation lost with the LAWFUL factions for fencing. The
        /// syndicate, of course, likes you more for it - see SyndicateGain.
        /// </summary>
        public int FencingReputation = 20;

        /// <summary>Reputation the syndicate gains from you for a fenced load.</summary>
        public int SyndicateGain = 12;

        /// <summary>
        /// Seconds between offences of the same kind against the same party
        /// that actually count. Grinding is a continuous act - it raises a
        /// damage event every tick - and one offence per block would put a
        /// player at war with the world for dismantling one wreck.
        /// </summary>
        public double OffenceCooldownSeconds = 20.0;

        /// <summary>
        /// Seconds before stolen goods stop being recognisable and legitimate
        /// stations will take them again. Zero disables cooling, which makes
        /// the syndicate the only buyer forever.
        /// </summary>
        public double ContrabandCoolSeconds = 3600.0;

        /// <summary>What the syndicate pays for hot goods, as a share of book price.</summary>
        public double FenceRate = 0.6;

        /// <summary>Offences kept per player. The oldest fall off.</summary>
        public int MaxOffences = 40;

        /// <summary>Contraband lots kept per player.</summary>
        public int MaxContrabandLots = 60;

        /// <summary>
        /// Standing at or below which a faction's stations refuse to trade
        /// with you at all. Above the game's hostile floor, so there is a
        /// warning band before the door closes.
        /// </summary>
        public int TradeRefusalReputation = -700;

        // ---- honest work ----

        /// <summary>Jobs posted across the whole network at once.</summary>
        public int MaxOpenJobs = 6;

        /// <summary>Seconds between job-board refreshes.</summary>
        public double PostingIntervalSeconds = 600.0;

        /// <summary>Seconds a posted job stays open.</summary>
        public double JobLifetimeSeconds = 5400.0;

        /// <summary>Reputation a completed job returns to its faction.</summary>
        public int JobReputation = 10;

        /// <summary>Smallest and largest job size, in units.</summary>
        public int JobMinAmount = 40;
        public int JobMaxAmount = 400;

        /// <summary>
        /// Pay per unit hauled, in hundredths of a coin, before the item's
        /// own price is considered. Kept modest: a job should be worth doing
        /// and never worth farming.
        /// </summary>
        public long JobPayPerUnit = 12;

        // ---- crooked work ----

        /// <summary>
        /// What syndicate work pays, relative to honest work of the same
        /// size. Above 1 on purpose: crime has to out-earn trade or nobody
        /// rational picks it, and what it costs is measured in doors that
        /// close rather than in coin.
        /// </summary>
        public double CrookedPayMultiplier = 2.2;

        /// <summary>
        /// Extra standing cost per WITNESS, as a fraction of the base cost.
        ///
        /// Robbing an empty outpost and robbing a staffed one are not the
        /// same act, and that difference is the whole reason this mod puts
        /// people in its stations rather than leaving them as empty hulls.
        /// At 0.25, a crime with two people watching costs half again as
        /// much standing as the same crime committed alone.
        ///
        /// Set to 0 to make personnel purely decorative.
        /// </summary>
        public double WitnessMultiplier = 0.25;

        /// <summary>Metres from an offence within which personnel are witnesses.</summary>
        public double WitnessRadiusMetres = 120.0;

        /// <summary>Cap on how many witnesses a single offence may count.</summary>
        public int MaxWitnesses = 4;

        /// <summary>Reputation a syndicate contract gains you WITH them.</summary>
        public int CrookedReputation = 14;

        /// <summary>Reputation a syndicate contract costs you with everyone lawful.</summary>
        public int CrookedLawfulCost = 10;

        /// <summary>Share of open postings that may be syndicate work.</summary>
        public double CrookedShare = 0.4;

        // ---- somebody comes ----

        /// <summary>
        /// Seconds over which offences count toward being worth hunting.
        /// Heat is RECENT trouble, not a lifetime total: a player who
        /// robbed a convoy last week and has been quiet since is not
        /// somebody a patrol is still looking for.
        /// </summary>
        public double HeatWindowSeconds = 2400.0;

        /// <summary>
        /// Heat at which somebody starts looking. Roughly three offences,
        /// which is a deliberate act rather than an accident with a grinder.
        /// </summary>
        public int HuntThreshold = 40;

        /// <summary>Heat per extra hunter, above the threshold.</summary>
        public int HeatPerHunter = 45;

        /// <summary>Never more than this many out after one player at once.</summary>
        public int MaxHunters = 3;

        /// <summary>Seconds between sweeps for people worth hunting.</summary>
        public double HuntIntervalSeconds = 420.0;

        /// <summary>Seconds after a hunter is sent before another may be.</summary>
        public double HuntCooldownSeconds = 900.0;

        /// <summary>
        /// Encounter rules the lawful factions send, cheapest first. Which
        /// one arrives depends on how much heat there is - a nuisance gets
        /// a patrol, a menace gets an interceptor.
        /// </summary>
        [XmlArray("HunterRules")]
        [XmlArrayItem("Rule")]
        public List<string> HunterRules = new List<string>
        {
            "WardenPatrol", "WardenInterceptor", "WardenStrikeGroup"
        };

        /// <summary>
        /// What the syndicate sends after somebody who crosses THEM. Being
        /// hated by criminals is its own problem and should not be quiet.
        /// </summary>
        [XmlArray("SyndicateHunterRules")]
        [XmlArrayItem("Rule")]
        public List<string> SyndicateHunterRules = new List<string> { "SyndicateEnforcer" };

        // ---- standing that opens doors ----

        /// <summary>
        /// The ladder. Ordered low to high on load; a player sits on the
        /// highest rung they clear.
        /// </summary>
        [XmlArray("Ranks")]
        [XmlArrayItem("Rank")]
        public List<FactionRank> Ranks = new List<FactionRank>();

        /// <summary>Whether a top-rank player is actually offered membership.</summary>
        public bool AllowMembership = true;

        // ---- things to spend it on -----------------------------------
        //
        // Hopecoin used to accumulate with nowhere to go but goods, which
        // meant that past a certain balance the currency stopped meaning
        // anything at all. These are the sinks, and every one buys POSITION
        // rather than cargo - standing, access, or a place on the network.
        // Money that only ever buys more money is a scoreboard.

        /// <summary>
        /// A trade licence with a faction, in whole coins. The shortcut past
        /// the reputation grind: it buys a step of standing outright.
        /// </summary>
        public long LicenceCoins = 900;

        /// <summary>Standing a licence grants with the faction that sold it.</summary>
        public int LicenceReputation = 250;

        /// <summary>
        /// Registering a player-run shop as part of a faction's network, in
        /// whole coins. A franchised shop is listed in /hope market beside
        /// the NPC posts, so other players can actually find it - which is
        /// the thing a private shop could never buy for itself.
        /// </summary>
        public long FranchiseCoins = 2500;

        /// <summary>Standing a franchise grants when it is taken out.</summary>
        public int FranchiseReputation = 120;

        /// <summary>
        /// Coins per point of standing when paying a fine instead of
        /// working it off.
        ///
        /// Deliberately a bad deal. A fine has to be worse than honest work
        /// or nobody hauls anything again; it exists for the player with
        /// money and no patience, and it should cost them for it.
        /// </summary>
        public long FinePerPointCoins = 6;

        /// <summary>Whether the syndicate will call its collectors off for money.</summary>
        public bool AllowBribes = true;

        /// <summary>Coins to buy off one pursuer.</summary>
        public long BribePerHunterCoins = 400;

        // ---- war ----

        /// <summary>
        /// What a war does to prices at the stations of the factions
        /// fighting it. Goods get scarce and dear when the routes are cut,
        /// which is the only way a war and an economy can be said to be in
        /// the same world.
        /// </summary>
        public double WarPriceMultiplier = 1.45;

        /// <summary>Restock slows to this share of normal for a faction at war.</summary>
        public double WarRestockMultiplier = 0.55;

        public void Sanitize()
        {
            if (VandalismReputation < 0) VandalismReputation = 0;
            if (TheftReputation < 0) TheftReputation = 0;
            if (SmugglingReputation < 0) SmugglingReputation = 0;
            if (FencingReputation < 0) FencingReputation = 0;
            if (SyndicateGain < 0) SyndicateGain = 0;

            if (OffenceCooldownSeconds < 0.0) OffenceCooldownSeconds = 0.0;
            if (ContrabandCoolSeconds < 0.0) ContrabandCoolSeconds = 0.0;

            if (FenceRate < 0.01) FenceRate = 0.01;
            if (FenceRate > 2.0) FenceRate = 2.0;

            if (MaxOffences < 1) MaxOffences = 1;
            if (MaxContrabandLots < 1) MaxContrabandLots = 1;

            if (TradeRefusalReputation < -1500) TradeRefusalReputation = -1500;
            if (TradeRefusalReputation > 0) TradeRefusalReputation = 0;

            if (MaxOpenJobs < 0) MaxOpenJobs = 0;
            if (PostingIntervalSeconds < 30.0) PostingIntervalSeconds = 30.0;
            if (JobLifetimeSeconds < 60.0) JobLifetimeSeconds = 60.0;
            if (JobReputation < 0) JobReputation = 0;
            if (JobMinAmount < 1) JobMinAmount = 1;
            if (JobMaxAmount < JobMinAmount) JobMaxAmount = JobMinAmount;
            if (JobPayPerUnit < 0L) JobPayPerUnit = 0L;

            if (CrookedPayMultiplier < 0.1) CrookedPayMultiplier = 0.1;
            if (CrookedPayMultiplier > 10.0) CrookedPayMultiplier = 10.0;
            if (WitnessMultiplier < 0.0) WitnessMultiplier = 0.0;
            if (WitnessMultiplier > 5.0) WitnessMultiplier = 5.0;
            if (WitnessRadiusMetres < 5.0) WitnessRadiusMetres = 5.0;
            if (WitnessRadiusMetres > 2000.0) WitnessRadiusMetres = 2000.0;
            if (MaxWitnesses < 0) MaxWitnesses = 0;
            if (MaxWitnesses > 32) MaxWitnesses = 32;
            if (CrookedReputation < 0) CrookedReputation = 0;
            if (CrookedLawfulCost < 0) CrookedLawfulCost = 0;
            if (CrookedShare < 0.0) CrookedShare = 0.0;
            if (CrookedShare > 1.0) CrookedShare = 1.0;

            if (HeatWindowSeconds < 60.0) HeatWindowSeconds = 60.0;
            if (HuntThreshold < 1) HuntThreshold = 1;
            if (HeatPerHunter < 1) HeatPerHunter = 1;
            if (MaxHunters < 0) MaxHunters = 0;
            if (HuntIntervalSeconds < 30.0) HuntIntervalSeconds = 30.0;
            if (HuntCooldownSeconds < 0.0) HuntCooldownSeconds = 0.0;

            if (HunterRules == null) HunterRules = new List<string>();
            if (SyndicateHunterRules == null) SyndicateHunterRules = new List<string>();

            if (LicenceCoins < 0L) LicenceCoins = 0L;
            if (LicenceReputation < 0) LicenceReputation = 0;
            if (FranchiseCoins < 0L) FranchiseCoins = 0L;
            if (FranchiseReputation < 0) FranchiseReputation = 0;
            if (FinePerPointCoins < 0L) FinePerPointCoins = 0L;
            if (BribePerHunterCoins < 0L) BribePerHunterCoins = 0L;

            if (WarPriceMultiplier < 0.1) WarPriceMultiplier = 0.1;
            if (WarPriceMultiplier > 10.0) WarPriceMultiplier = 10.0;
            if (WarRestockMultiplier < 0.0) WarRestockMultiplier = 0.0;
            if (WarRestockMultiplier > 1.0) WarRestockMultiplier = 1.0;

            if (Ranks == null) Ranks = new List<FactionRank>();
            if (Ranks.Count == 0) Ranks = DefaultRanks();

            for (int i = Ranks.Count - 1; i >= 0; i--)
            {
                var r = Ranks[i];
                if (r == null || string.IsNullOrEmpty(r.Name)) { Ranks.RemoveAt(i); continue; }
                if (r.PriceMultiplier < 0.1) r.PriceMultiplier = 0.1;
                if (r.PriceMultiplier > 5.0) r.PriceMultiplier = 5.0;
            }

            // Low to high, so RankFor can walk it once and stop.
            Ranks.Sort(delegate (FactionRank a, FactionRank b)
            {
                return a.Reputation.CompareTo(b.Reputation);
            });
        }

        /// <summary>
        /// The shipped ladder.
        ///
        /// Note the shape: hostility costs you money as well as access, and
        /// the discount only becomes real above neutral. That way standing
        /// is felt at every point on the scale rather than only at the ends.
        /// </summary>
        public static List<FactionRank> DefaultRanks()
        {
            return new List<FactionRank>
            {
                new FactionRank("Outlaw",    -1500, 1.40, false),
                new FactionRank("Distrusted", -600, 1.20, false),
                new FactionRank("Neutral",    -200, 1.00, false),
                new FactionRank("Known",       200, 0.95, false),
                new FactionRank("Trusted",     600, 0.88, false),
                new FactionRank("Partner",     900, 0.80, true)
            };
        }

        public CrimeSettings() { }
    }

    /// <summary>
    /// The law. Pure functions over CrimeState - nothing here knows what a
    /// grid is, only what an identity, a faction tag and an amount are.
    /// </summary>
    public static class Crime
    {
        /// <summary>Vanilla's reputation floor and ceiling. The game clamps to these itself.</summary>
        public const int ReputationFloor = -1500;
        public const int ReputationCeiling = 1500;

        public static RapSheet SheetFor(CrimeState state, long identityId, string name)
        {
            if (state == null || identityId == 0L) return null;

            var sheet = state.Find(identityId);
            if (sheet != null)
            {
                if (!string.IsNullOrEmpty(name)) sheet.DisplayName = name;
                return sheet;
            }

            sheet = new RapSheet { IdentityId = identityId, DisplayName = name ?? "" };
            state.Sheets.Add(sheet);
            return sheet;
        }

        // ---- offences ------------------------------------------------

        /// <summary>
        /// Whether an offence of this kind against this party would count
        /// right now, or whether it falls inside the cooldown.
        ///
        /// This is what stops one dismantled wreck reading as four hundred
        /// separate crimes. Grinding raises a damage event per tick per
        /// block; without a cooldown a player would be at -1500 with
        /// everyone before the first hull was half apart.
        /// </summary>
        public static bool Counts(RapSheet sheet, CrimeSettings cfg, OffenceKind kind,
                                  string victim, double now)
        {
            if (sheet == null || cfg == null) return false;
            if (cfg.OffenceCooldownSeconds <= 0.0) return true;

            var stamp = FindStamp(sheet, kind, victim);
            if (stamp == null) return true;

            return now - stamp.AtSeconds >= cfg.OffenceCooldownSeconds;
        }

        /// <summary>
        /// Write an offence to a rap sheet and return what it costs, as a
        /// NEGATIVE number. The caller applies it, because only the caller
        /// can talk to the game.
        ///
        /// Returns 0 when the offence did not count - inside the cooldown,
        /// disabled, or nobody identifiable was wronged.
        ///
        /// This deliberately does NOT move standing. Recording what
        /// happened and deciding who is angry about it are different
        /// questions, and fusing them was wrong in exactly one case that
        /// matters: fencing names the SYNDICATE as the party, but the
        /// syndicate is the accomplice, not the victim - they like you more
        /// for it. Charging the named party automatically made the rap
        /// sheet claim the fence resented its own customers. So the caller
        /// distributes standing, through NoteStanding, once per party that
        /// actually has an opinion.
        /// </summary>
        /// <summary>
        /// As below, with nobody watching. Kept as its own overload because
        /// most offences genuinely have no witnesses, and a caller that has
        /// not thought about it should get the unwitnessed cost rather than
        /// have to pass a 0 it does not understand.
        /// </summary>
        public static int Record(CrimeState state, CrimeSettings cfg, long identityId,
                                 string playerName, OffenceKind kind, string victim,
                                 string detail, double now)
        {
            return Record(state, cfg, identityId, playerName, kind, victim, detail, now, 0);
        }

        public static int Record(CrimeState state, CrimeSettings cfg, long identityId,
                                 string playerName, OffenceKind kind, string victim,
                                 string detail, double now, int witnesses)
        {
            if (state == null || cfg == null || !cfg.Enabled) return 0;
            if (identityId == 0L) return 0;

            var sheet = SheetFor(state, identityId, playerName);
            if (sheet == null) return 0;
            if (!Counts(sheet, cfg, kind, victim, now)) return 0;

            int cost = CostWithWitnesses(cfg, kind, witnesses);
            if (cost <= 0) return 0;

            sheet.Offences.Add(new Offence
            {
                Kind = kind,
                Victim = victim ?? "",
                AtSeconds = now,
                Reputation = -cost,
                Witnesses = witnesses < 0 ? 0 : witnesses,
                Detail = detail ?? ""
            });

            while (sheet.Offences.Count > cfg.MaxOffences) sheet.Offences.RemoveAt(0);

            Stamp(sheet, kind, victim, now);
            return -cost;
        }

        /// <summary>
        /// What an offence costs with people watching.
        ///
        /// Witnesses do not create a new offence, they make the existing one
        /// more expensive - which is the honest model. Being seen does not
        /// change what you did; it changes how much of a problem it is.
        ///
        /// The count is capped so that a crowded station cannot turn a
        /// single stolen crate into an unrecoverable reputation, and the
        /// result is always at least the base cost: a witness must never
        /// make a crime cheaper.
        /// </summary>
        public static int CostWithWitnesses(CrimeSettings cfg, OffenceKind kind, int witnesses)
        {
            int baseCost = CostOf(cfg, kind);
            if (cfg == null || baseCost <= 0) return baseCost;
            if (witnesses <= 0 || cfg.WitnessMultiplier <= 0.0) return baseCost;

            int seen = witnesses > cfg.MaxWitnesses ? cfg.MaxWitnesses : witnesses;
            double scaled = baseCost * (1.0 + cfg.WitnessMultiplier * seen);

            int cost = (int)Math.Round(scaled);
            return cost < baseCost ? baseCost : cost;
        }

        public static int CostOf(CrimeSettings cfg, OffenceKind kind)
        {
            if (cfg == null) return 0;
            switch (kind)
            {
                case OffenceKind.Vandalism: return cfg.VandalismReputation;
                case OffenceKind.Theft: return cfg.TheftReputation;
                case OffenceKind.Smuggling: return cfg.SmugglingReputation;
                case OffenceKind.Fencing: return cfg.FencingReputation;
            }
            return 0;
        }

        // ---- heat, and who comes for it ------------------------------

        /// <summary>
        /// How much recent trouble a player is in, as a positive number.
        ///
        /// Recent, not lifetime. Somebody who robbed a convoy last week and
        /// has been quiet since is not a person a patrol is still looking
        /// for, and a system that never forgets means a single bad hour
        /// makes the rest of the world permanently hostile.
        /// </summary>
        public static int Heat(CrimeState state, CrimeSettings cfg, long identityId, double now)
        {
            if (state == null || cfg == null) return 0;

            var sheet = state.Find(identityId);
            if (sheet == null) return 0;

            int heat = 0;
            for (int i = 0; i < sheet.Offences.Count; i++)
            {
                var o = sheet.Offences[i];
                if (o == null) continue;
                if (now - o.AtSeconds > cfg.HeatWindowSeconds) continue;
                heat += -o.Reputation;              // stored negative; heat is positive
            }
            return heat;
        }

        /// <summary>
        /// Which faction is most owed by this player right now, by recent
        /// offences. That is who sends somebody - a Deeprock problem is not
        /// solved by a Consolidated Haulage patrol.
        /// </summary>
        public static string MostWronged(CrimeState state, CrimeSettings cfg,
                                         long identityId, double now)
        {
            var sheet = state != null ? state.Find(identityId) : null;
            if (sheet == null) return "";

            var tally = new List<StandingEntry>();

            for (int i = 0; i < sheet.Offences.Count; i++)
            {
                var o = sheet.Offences[i];
                if (o == null || string.IsNullOrEmpty(o.Victim)) continue;
                if (now - o.AtSeconds > cfg.HeatWindowSeconds) continue;

                bool found = false;
                for (int k = 0; k < tally.Count; k++)
                {
                    if (!SameFaction(tally[k].Faction, o.Victim)) continue;
                    tally[k].Delta += -o.Reputation;
                    found = true;
                    break;
                }
                if (!found)
                    tally.Add(new StandingEntry { Faction = o.Victim, Delta = -o.Reputation });
            }

            string worst = "";
            int most = 0;
            for (int i = 0; i < tally.Count; i++)
                if (tally[i].Delta > most) { most = tally[i].Delta; worst = tally[i].Faction; }

            return worst;
        }

        /// <summary>
        /// How many hunters this player's record justifies having out, and
        /// which rule should arrive.
        ///
        /// Returns 0 when nobody is coming. The index is into the caller's
        /// escalation list: more heat means a worse visitor, capped at
        /// whatever the list actually has.
        /// </summary>
        public static int HuntersWarranted(CrimeState state, CrimeSettings cfg,
                                           long identityId, double now, out int tier)
        {
            tier = 0;
            if (state == null || cfg == null || !cfg.Enabled || cfg.MaxHunters <= 0) return 0;

            int heat = Heat(state, cfg, identityId, now);
            if (heat < cfg.HuntThreshold) return 0;

            int over = heat - cfg.HuntThreshold;
            int want = 1 + over / cfg.HeatPerHunter;
            if (want > cfg.MaxHunters) want = cfg.MaxHunters;

            // Escalation tier tracks the same curve, so the third visit is
            // worse than the first rather than merely more numerous.
            tier = over / Math.Max(1, cfg.HeatPerHunter);
            return want;
        }

        /// <summary>Whether enough time has passed to send somebody again.</summary>
        public static bool MayHunt(CrimeState state, CrimeSettings cfg, long identityId, double now)
        {
            var sheet = state != null ? state.Find(identityId) : null;
            if (sheet == null) return false;
            return now - sheet.LastHuntedSeconds >= cfg.HuntCooldownSeconds;
        }

        public static void NoteHunted(CrimeState state, long identityId, double now, int sent)
        {
            var sheet = state != null ? state.Find(identityId) : null;
            if (sheet == null) return;
            sheet.LastHuntedSeconds = now;
            sheet.HuntersOut += sent;
        }

        public static void NoteHunterGone(CrimeState state, long identityId)
        {
            var sheet = state != null ? state.Find(identityId) : null;
            if (sheet == null) return;
            if (--sheet.HuntersOut < 0) sheet.HuntersOut = 0;
        }

        // ---- standing that opens doors -------------------------------

        /// <summary>The highest rung this reputation clears.</summary>
        public static FactionRank RankFor(CrimeSettings cfg, int reputation)
        {
            if (cfg == null || cfg.Ranks == null || cfg.Ranks.Count == 0) return null;

            FactionRank best = null;
            for (int i = 0; i < cfg.Ranks.Count; i++)
            {
                var r = cfg.Ranks[i];
                if (r == null || reputation < r.Reputation) continue;
                best = r;                      // list is sorted low to high
            }
            return best ?? cfg.Ranks[0];
        }

        /// <summary>
        /// Price multiplier for a player at a faction's station.
        ///
        /// buying=true is the player buying FROM the station, where a low
        /// multiplier is the favour. buying=false is the station buying from
        /// the player, where the multiplier is inverted so that a good rank
        /// is a good thing in both directions - a discount that made your
        /// sales worse would read as a bug, not a benefit.
        /// </summary>
        public static double PriceFactor(CrimeSettings cfg, int reputation, bool buying)
        {
            var rank = RankFor(cfg, reputation);
            if (rank == null) return 1.0;

            double m = rank.PriceMultiplier;
            if (m <= 0.0) return 1.0;

            return buying ? m : 1.0 / m;
        }

        public static bool AlreadyInvited(CrimeState state, long identityId, string faction)
        {
            var sheet = state != null ? state.Find(identityId) : null;
            if (sheet == null) return false;

            for (int i = 0; i < sheet.Invited.Count; i++)
                if (SameFaction(sheet.Invited[i], faction)) return true;
            return false;
        }

        public static void NoteInvited(CrimeState state, long identityId, string faction)
        {
            var sheet = state != null ? state.Find(identityId) : null;
            if (sheet == null || string.IsNullOrEmpty(faction)) return;
            if (AlreadyInvited(state, identityId, faction)) return;
            sheet.Invited.Add(faction);
        }

        // ---- contraband ----------------------------------------------

        /// <summary>Record goods taken from a party. Merges into an existing lot of the same age.</summary>
        public static void AddContraband(CrimeState state, CrimeSettings cfg, long identityId,
                                         string playerName, string item, int amount,
                                         string victim, double now)
        {
            if (state == null || cfg == null || !cfg.Enabled) return;
            if (identityId == 0L || string.IsNullOrEmpty(item) || amount <= 0) return;

            var sheet = SheetFor(state, identityId, playerName);
            if (sheet == null) return;

            // Merge into a recent lot of the same item from the same party
            // rather than making a new row per grab. A player emptying a
            // hold pulls one stack at a time and would otherwise generate
            // dozens of one-unit lots.
            for (int i = sheet.Contraband.Count - 1; i >= 0; i--)
            {
                var lot = sheet.Contraband[i];
                if (lot == null) continue;
                if (!SameItem(lot.Item, item)) continue;
                if (!SameFaction(lot.Victim, victim)) continue;
                if (now - lot.AtSeconds > 300.0) continue;

                lot.Amount += amount;
                lot.AtSeconds = now;       // the whole lot is as hot as its newest part
                return;
            }

            sheet.Contraband.Add(new ContrabandLot
            {
                Item = item,
                Amount = amount,
                Victim = victim ?? "",
                AtSeconds = now
            });

            while (sheet.Contraband.Count > cfg.MaxContrabandLots) sheet.Contraband.RemoveAt(0);
        }

        /// <summary>
        /// Drop lots that have gone cold. Called on a timer; also called
        /// before any question about heat, so a stale sheet never refuses a
        /// sale it should allow.
        /// </summary>
        public static int Cool(CrimeState state, CrimeSettings cfg, double now)
        {
            if (state == null || cfg == null) return 0;
            if (cfg.ContrabandCoolSeconds <= 0.0) return 0;

            int cooled = 0;
            for (int s = 0; s < state.Sheets.Count; s++)
            {
                var sheet = state.Sheets[s];
                if (sheet == null) continue;

                for (int i = sheet.Contraband.Count - 1; i >= 0; i--)
                {
                    var lot = sheet.Contraband[i];
                    if (lot == null) { sheet.Contraband.RemoveAt(i); continue; }
                    if (now - lot.AtSeconds < cfg.ContrabandCoolSeconds) continue;

                    cooled += lot.Amount;
                    sheet.Contraband.RemoveAt(i);
                }
            }
            return cooled;
        }

        /// <summary>How much of this item the player is still carrying heat for.</summary>
        public static int HotAmount(CrimeState state, long identityId, string item)
        {
            if (state == null || string.IsNullOrEmpty(item)) return 0;

            var sheet = state.Find(identityId);
            if (sheet == null) return 0;

            int n = 0;
            for (int i = 0; i < sheet.Contraband.Count; i++)
            {
                var lot = sheet.Contraband[i];
                if (lot != null && SameItem(lot.Item, item)) n += lot.Amount;
            }
            return n;
        }

        /// <summary>Every party owed for a given hot item, worst first. Used to pick who to anger.</summary>
        public static string WorstVictim(CrimeState state, long identityId, string item)
        {
            var sheet = state != null ? state.Find(identityId) : null;
            if (sheet == null) return "";

            string best = "";
            int most = 0;
            for (int i = 0; i < sheet.Contraband.Count; i++)
            {
                var lot = sheet.Contraband[i];
                if (lot == null || !SameItem(lot.Item, item)) continue;
                if (lot.Amount <= most) continue;
                most = lot.Amount;
                best = lot.Victim;
            }
            return best;
        }

        /// <summary>
        /// Clear up to <paramref name="amount"/> units of heat on an item,
        /// oldest lot first. Returns how much was actually cleared.
        ///
        /// Oldest first matters: it means fencing a partial load clears the
        /// stuff that has been sitting longest, which is the same order it
        /// would have cooled in anyway.
        /// </summary>
        public static int ClearContraband(CrimeState state, long identityId, string item, int amount)
        {
            if (state == null || amount <= 0) return 0;

            var sheet = state.Find(identityId);
            if (sheet == null) return 0;

            int cleared = 0;
            for (int i = 0; i < sheet.Contraband.Count && cleared < amount; i++)
            {
                var lot = sheet.Contraband[i];
                if (lot == null || !SameItem(lot.Item, item)) continue;

                int take = Math.Min(lot.Amount, amount - cleared);
                lot.Amount -= take;
                cleared += take;
            }

            for (int i = sheet.Contraband.Count - 1; i >= 0; i--)
                if (sheet.Contraband[i] == null || sheet.Contraband[i].Amount <= 0)
                    sheet.Contraband.RemoveAt(i);

            return cleared;
        }

        // ---- standing ------------------------------------------------

        public static int StandingWith(CrimeState state, long identityId, string faction)
        {
            var sheet = state != null ? state.Find(identityId) : null;
            if (sheet == null) return 0;

            for (int i = 0; i < sheet.Standing.Count; i++)
            {
                var s = sheet.Standing[i];
                if (s != null && SameFaction(s.Faction, faction)) return s.Delta;
            }
            return 0;
        }

        public static void NoteStanding(RapSheet sheet, string faction, int delta)
        {
            if (sheet == null || string.IsNullOrEmpty(faction) || delta == 0) return;

            for (int i = 0; i < sheet.Standing.Count; i++)
            {
                var s = sheet.Standing[i];
                if (s == null || !SameFaction(s.Faction, faction)) continue;
                s.Delta += delta;
                return;
            }
            sheet.Standing.Add(new StandingEntry { Faction = faction, Delta = delta });
        }

        // ---- honest work ---------------------------------------------

        /// <summary>
        /// Post jobs up to the open cap. The caller supplies candidate
        /// (faction, item, destination) triples drawn from live stations,
        /// because only it can see the world.
        /// </summary>
        public static int PostJobs(CrimeState state, CrimeSettings cfg, List<JobSeed> seeds,
                                   DeterministicRandom rng, double now)
        {
            if (state == null || cfg == null || !cfg.Enabled) return 0;
            if (seeds == null || seeds.Count == 0) return 0;
            if (cfg.MaxOpenJobs <= 0) return 0;

            ExpireJobs(state, now);

            int open = OpenCount(state);
            int posted = 0;

            while (open < cfg.MaxOpenJobs && posted < seeds.Count)
            {
                var seed = seeds[rng != null ? rng.NextIndex(seeds.Count) : posted];
                posted++;
                if (seed == null || string.IsNullOrEmpty(seed.Item)) continue;

                // Never post the same run twice.
                if (HasOpenJobFor(state, seed)) continue;

                int amount = cfg.JobMinAmount;
                if (cfg.JobMaxAmount > cfg.JobMinAmount && rng != null)
                    amount = (int)rng.Range(cfg.JobMinAmount, cfg.JobMaxAmount);

                // A raid is counted in hulls, not crates.
                if (seed.Kind == JobKind.Raid) amount = 1 + (int)(amount / 200);

                long pay = Ledger.PriceToSparks(cfg.JobPayPerUnit) * amount;

                bool crooked = seed.Kind != JobKind.Haul;
                if (crooked) pay = (long)(pay * cfg.CrookedPayMultiplier);

                // A raid's pay cannot scale off crate count, so give it a
                // floor worth the trouble of finding and killing a hauler.
                if (seed.Kind == JobKind.Raid)
                {
                    long floor = Ledger.PriceToSparks(cfg.JobPayPerUnit) * 250L;
                    if (pay < floor) pay = floor;
                }

                state.Jobs.Add(new Job
                {
                    Id = state.NextJobId++,
                    State = JobState.Offered,
                    Kind = seed.Kind,
                    Faction = seed.Faction ?? "",
                    Item = seed.Item,
                    Amount = amount,
                    TargetRule = seed.TargetRule ?? "",
                    Destination = seed.Destination ?? "",
                    DestinationId = seed.DestinationId,
                    Origin = seed.Origin ?? "",
                    RewardSparks = pay,
                    RewardReputation = crooked ? cfg.CrookedReputation : cfg.JobReputation,
                    PostedAtSeconds = now,
                    ExpiresAtSeconds = now + cfg.JobLifetimeSeconds
                });

                open++;
            }

            state.LastPostingSeconds = now;
            return open;
        }

        public static int OpenCount(CrimeState state)
        {
            if (state == null) return 0;
            int n = 0;
            for (int i = 0; i < state.Jobs.Count; i++)
            {
                var j = state.Jobs[i];
                if (j != null && (j.State == JobState.Offered || j.State == JobState.Taken)) n++;
            }
            return n;
        }

        public static int ExpireJobs(CrimeState state, double now)
        {
            if (state == null) return 0;

            int gone = 0;
            for (int i = state.Jobs.Count - 1; i >= 0; i--)
            {
                var j = state.Jobs[i];
                if (j == null) { state.Jobs.RemoveAt(i); continue; }

                if (j.State == JobState.Delivered || j.State == JobState.Expired)
                {
                    // Keep finished jobs briefly so the player can see the
                    // result, then drop them.
                    if (now - j.ExpiresAtSeconds > 600.0) state.Jobs.RemoveAt(i);
                    continue;
                }

                if (now < j.ExpiresAtSeconds) continue;

                j.State = JobState.Expired;
                gone++;
            }
            return gone;
        }

        private static bool HasOpenJobFor(CrimeState state, JobSeed seed)
        {
            for (int i = 0; i < state.Jobs.Count; i++)
            {
                var j = state.Jobs[i];
                if (j == null) continue;
                if (j.State != JobState.Offered && j.State != JobState.Taken) continue;
                if (j.DestinationId == seed.DestinationId && SameItem(j.Item, seed.Item)) return true;
            }
            return false;
        }

        /// <summary>Claim a job. Returns null on success, or why not.</summary>
        public static string Take(CrimeState state, long jobId, long identityId)
        {
            var job = state != null ? state.FindJob(jobId) : null;
            if (job == null) return "No job #" + jobId + ".";
            if (job.State == JobState.Delivered) return "That one is already done.";
            if (job.State == JobState.Expired) return "That posting has expired.";
            if (job.State == JobState.Taken)
                return job.HolderId == identityId ? "You already have that one."
                                                  : "Somebody else has taken that one.";

            job.State = JobState.Taken;
            job.HolderId = identityId;
            return null;
        }

        /// <summary>
        /// Mark a job delivered. The caller has already verified the goods
        /// changed hands, because only it can see an inventory.
        /// </summary>
        public static void Complete(CrimeState state, Job job, double now)
        {
            if (job == null) return;
            job.State = JobState.Delivered;
            job.ExpiresAtSeconds = now;
        }

        /// <summary>
        /// The job a player is holding for this destination and item, or
        /// null. Used to spot a delivery the moment it is sold in.
        /// </summary>
        public static Job HeldJobFor(CrimeState state, long identityId, long destinationId, string item)
        {
            if (state == null) return null;
            for (int i = 0; i < state.Jobs.Count; i++)
            {
                var j = state.Jobs[i];
                if (j == null || j.State != JobState.Taken) continue;
                if (j.HolderId != identityId) continue;
                if (j.DestinationId != destinationId) continue;
                if (!SameItem(j.Item, item)) continue;
                return j;
            }
            return null;
        }

        // ---- readout -------------------------------------------------

        public static string Describe(CrimeState state, CrimeSettings cfg, long identityId,
                                      string ticker, double now)
        {
            var sb = new StringBuilder();
            var sheet = state != null ? state.Find(identityId) : null;

            if (sheet == null || (sheet.Offences.Count == 0 && sheet.Contraband.Count == 0))
            {
                sb.AppendLine("Record: clean. Nothing owed, nothing hot.");
                return sb.ToString();
            }

            sb.AppendLine("Record for " + (string.IsNullOrEmpty(sheet.DisplayName) ? "you"
                                                                                   : sheet.DisplayName) + ":");

            if (sheet.Standing.Count > 0)
            {
                sb.AppendLine("  standing:");
                for (int i = 0; i < sheet.Standing.Count; i++)
                {
                    var s = sheet.Standing[i];
                    if (s == null) continue;
                    sb.AppendLine(string.Format("    {0,-8} {1:+#;-#;0}", s.Faction, s.Delta));
                }
            }

            if (sheet.Contraband.Count > 0)
            {
                sb.AppendLine("  hot goods:");
                for (int i = 0; i < sheet.Contraband.Count; i++)
                {
                    var lot = sheet.Contraband[i];
                    if (lot == null) continue;

                    string cools = cfg != null && cfg.ContrabandCoolSeconds > 0.0
                        ? ((cfg.ContrabandCoolSeconds - (now - lot.AtSeconds)) / 60.0).ToString("F0") + "m"
                        : "never";

                    sb.AppendLine(string.Format("    {0,-22} {1,5}  from {2,-8} cools in {3}",
                        lot.Item, lot.Amount, lot.Victim, cools));
                }
            }

            int show = Math.Min(6, sheet.Offences.Count);
            if (show > 0)
            {
                sb.AppendLine("  recent:");
                for (int i = sheet.Offences.Count - show; i < sheet.Offences.Count; i++)
                {
                    var o = sheet.Offences[i];
                    if (o == null) continue;
                    sb.AppendLine(string.Format("    {0,-10} {1,-8} {2:+#;-#;0}  {3}",
                        o.Kind, o.Victim, o.Reputation, o.Detail));
                }
            }

            return sb.ToString();
        }

        // ---- helpers -------------------------------------------------

        private static OffenceStamp FindStamp(RapSheet sheet, OffenceKind kind, string victim)
        {
            for (int i = 0; i < sheet.LastOffence.Count; i++)
            {
                var s = sheet.LastOffence[i];
                if (s != null && s.Kind == (int)kind && SameFaction(s.Victim, victim)) return s;
            }
            return null;
        }

        private static void Stamp(RapSheet sheet, OffenceKind kind, string victim, double now)
        {
            var s = FindStamp(sheet, kind, victim);
            if (s != null) { s.AtSeconds = now; return; }

            sheet.LastOffence.Add(new OffenceStamp
            {
                Kind = (int)kind,
                Victim = victim ?? "",
                AtSeconds = now
            });
        }

        public static bool SameItem(string a, string b)
        {
            return string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);
        }

        public static bool SameFaction(string a, string b)
        {
            return string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>A candidate job, assembled by the director from live stations.</summary>
    public class JobSeed
    {
        public JobKind Kind = JobKind.Haul;
        public string Faction = "";
        public string Item = "";
        public string Origin = "";
        public string Destination = "";
        public string TargetRule = "";
        public long DestinationId;
        public JobSeed() { }
    }
    /// <summary>
    /// HE's jobs, expressed as the game's own contracts.
    ///
    /// WHY THIS EXISTS. HE posts its work on /hope jobs and on a board LCD.
    /// Both are places a player has to be TOLD about. Every station in the
    /// game already has a contract block, and that is where a player looks
    /// for work without being told - which is exactly the reasoning in
    /// JobBoard's own header about an empty contract block reading as a
    /// broken mod.
    ///
    /// MEASURED, from Sandbox.Common.dll and Sandbox.Game.dll on 2026-10-20:
    ///
    ///   MyAPIGateway.ContractSystem is IMyContractSystem, in
    ///   VRage.Game.ModAPI - a namespace HE already imports, so this adds no
    ///   whitelist risk at all.
    ///
    ///   AddContract dispatches on the contract's interface. IMyContractCustom
    ///   is one of the eleven it tests for, and it has its own generator
    ///   overload, so the custom route is real and not a dead branch.
    ///
    ///   That overload reads the issuing block's OwnerId and compares
    ///   MyBankingSystem.GetBalance(owner) against contract.MoneyReward. An
    ///   NPC station that cannot afford the reward would be REFUSED.
    ///
    /// THE CURRENCY RULE, which is the whole reason this class is careful.
    /// MoneyReward is space credits, and HE does not trade in credits - NPC
    /// station stock stays virtual and the ledger is the authority. So the
    /// reward offered to the game is ALWAYS zero and HE pays the job's own
    /// RewardSparks from the contract's success callback. That keeps the
    /// invariant and, as a side effect, makes the balance check above pass
    /// for free: a station with nothing in the bank can still post HE work.
    ///
    /// Everything here is arithmetic and text so it can be tested without a
    /// game. The engine calls live in GameBridge, as always.
    /// </summary>
    public static class JobContracts
    {
        /// <summary>
        /// What HE offers the game as the cash reward. Always zero, and not a
        /// tunable - a non-zero value here would pay space credits out of an
        /// NPC faction's bank for work the ledger has already paid in Sparks,
        /// which is double payment in a currency this mod does not use.
        /// </summary>
        public const int MoneyReward = 0;

        /// <summary>
        /// What HE asks a player to put up to accept. Zero: the job's own
        /// stake is the goods they have to buy, and a credit deposit would
        /// gate HE's economy behind the one it deliberately does not use.
        /// </summary>
        public const int Collateral = 0;

        /// <summary>Shortest contract worth posting, in seconds.</summary>
        public const int MinimumDurationSeconds = 120;

        /// <summary>
        /// Is this block the game's contract block?
        ///
        /// Matched on the definition's type STRING, not on the type, because
        /// MyContractBlock lives in Sandbox.Game.Entities.Blocks and that
        /// namespace is NOT on the script whitelist - naming it would have
        /// the in-game compiler reject the whole mod. Namespace matching is
        /// exact, so Sandbox.Game.Entities being allowed does not help.
        /// Same shape as Flight.IsAutopilotBlockType, for the same reason.
        /// </summary>
        public static bool IsContractBlockType(string typeId)
        {
            if (string.IsNullOrEmpty(typeId)) return false;

            string t = typeId.Trim();
            const string prefix = "MyObjectBuilder_";
            if (t.StartsWith(prefix, StringComparison.Ordinal)) t = t.Substring(prefix.Length);

            return string.Equals(t, "ContractBlock", StringComparison.Ordinal);
        }

        /// <summary>
        /// Should this job be standing on a contract block right now?
        ///
        /// Only an OFFERED job with somewhere to deliver to. A taken job is
        /// already somebody's, and a job with no destination has nothing for
        /// the contract to point at.
        /// </summary>
        public static bool ShouldPost(Job job, double now)
        {
            if (job == null) return false;
            if (job.ContractId != 0L) return false;
            if (job.State != JobState.Offered) return false;
            if (job.DestinationId == 0L) return false;
            return DurationSeconds(job, now) >= MinimumDurationSeconds;
        }

        /// <summary>
        /// Should the contract for this job be taken down?
        ///
        /// Anything that is not still on offer: delivered, expired, or taken
        /// by somebody who went through /hope take instead of the block. The
        /// contract is a shop window, and a window showing work nobody can
        /// accept is worse than an empty one.
        /// </summary>
        public static bool ShouldWithdraw(Job job, double now)
        {
            if (job == null) return false;
            if (job.ContractId == 0L) return false;
            if (job.State != JobState.Offered) return true;
            return DurationSeconds(job, now) < MinimumDurationSeconds;
        }

        /// <summary>
        /// How long the contract runs: whatever is left of the job's own
        /// posting life. Never negative, and never longer than the job.
        /// </summary>
        public static int DurationSeconds(Job job, double now)
        {
            if (job == null) return 0;
            double left = job.ExpiresAtSeconds - now;
            if (left <= 0.0) return 0;
            if (left > 2147483.0) return 2147483;
            return (int)left;
        }

        /// <summary>The contract's title, which is all a list shows.</summary>
        public static string NameFor(Job job)
        {
            if (job == null) return "";
            switch (job.Kind)
            {
                case JobKind.Raid:    return "Raid: " + job.TargetRule;
                case JobKind.Smuggle: return "Discreet run: " + job.Item;
                default:              return "Haul: " + job.Item;
            }
        }

        /// <summary>
        /// The body a player reads before accepting. It has to say what is
        /// wanted, where, and what it pays - in SPARKS, because the cash
        /// figure the game will show is zero and a player who is not told
        /// why would read that as broken.
        /// </summary>
        public static string DescriptionFor(Job job, string ticker)
        {
            if (job == null) return "";
            if (string.IsNullOrEmpty(ticker)) ticker = "SPK";

            var sb = new StringBuilder();
            switch (job.Kind)
            {
                case JobKind.Raid:
                    sb.Append("Destroy shipping of type ").Append(job.TargetRule).Append(".");
                    break;
                case JobKind.Smuggle:
                    sb.Append("Carry ").Append(job.Amount).Append(" x ").Append(job.Item);
                    sb.Append(" to ").Append(job.Destination).Append(". No questions asked.");
                    break;
                default:
                    sb.Append("Carry ").Append(job.Amount).Append(" x ").Append(job.Item);
                    sb.Append(" to ").Append(job.Destination).Append(".");
                    break;
            }

            if (!string.IsNullOrEmpty(job.Faction))
                sb.Append(" Posted by ").Append(job.Faction).Append(".");

            sb.Append(" Pays ").Append(job.RewardSparks).Append(" ").Append(ticker);
            if (job.RewardReputation != 0)
                sb.Append(" and ").Append(job.RewardReputation).Append(" standing");
            sb.Append(".");

            // Said plainly, because the game's own reward field will read 0
            // and that looks like a fault rather than a design.
            sb.Append(" This contract pays no space credits - the ");
            sb.Append(ticker).Append(" is paid into your account on delivery.");

            return sb.ToString();
        }

        /// <summary>The job a contract id belongs to, or null.</summary>
        public static Job FindByContract(CrimeState state, long contractId)
        {
            if (state == null || contractId == 0L) return null;
            for (int i = 0; i < state.Jobs.Count; i++)
            {
                var j = state.Jobs[i];
                if (j != null && j.ContractId == contractId) return j;
            }
            return null;
        }
    }
}
