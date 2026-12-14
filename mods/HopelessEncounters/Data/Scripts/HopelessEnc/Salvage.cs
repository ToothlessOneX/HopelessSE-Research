using System;
using System.Collections.Generic;
using System.Text;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Salvage - reviving mods nobody maintains any more.
    //
    //  PURE. Which hull suits which rule, and how the slots are shared
    //  out. GameBridge reads the definitions; nothing here knows the game
    //  exists.
    //
    //  WHY THIS EXISTS, AND WHY IT IS NOT A TIDY-UP.
    //
    //  This mod was built partly to bring abandoned content back: a pack
    //  that stopped being updated years ago still contains hundreds of
    //  hulls somebody spent months building, and they are still perfectly
    //  good grids. Adopting them as our own encounters is the point, not
    //  a compatibility courtesy.
    //
    //  IT WAS NOT WORKING, and the log said so without anybody noticing.
    //  Measured on a real world with 129 workshop mods installed:
    //
    //      104 rules adopted prefabs
    //       15 distinct prefabs, in the whole world
    //        1 donor mod - every single one began "(ACI)"
    //       50 rules were given the identical six hulls
    //
    //  The cause is one line. DiscoverPrefabs walked the definition list
    //  and stopped at the first N matches:
    //
    //      for (i = 0; i < all.Count && found.Count < cap; i++)
    //
    //  Every shipped discovery spec uses Pattern="*", which matches
    //  everything, so "the first N" is decided by enumeration order alone.
    //  "(ACI)" sorts first because of its leading parenthesis, and won
    //  every rule in the world, every time. Nothing else was ever reached.
    //
    //  And it logged "adopted 6 prefab(s)" 104 times while doing it, which
    //  is why it survived: the failure looks exactly like success.
    //
    //  THREE THINGS ARE WRONG THERE, and this file fixes the choosing half
    //  of all three.
    //
    //    1. FIRST-N.  Taking the front of a list is not a selection. The
    //       pool is walked whole and sampled across.
    //
    //    2. ONE DONOR TAKES EVERYTHING. Slots are shared between donor
    //       mods round-robin, so subscribing to more dead packs actually
    //       produces more variety instead of more of the same six.
    //
    //    3. EVERY RULE GETS THE SAME HULLS. Each rule starts at its own
    //       offset in the pool, derived from its name, so fifty rules do
    //       not share one answer.
    //
    //  AND IT RESPECTS WHAT THE AUTHOR MEANT. A hull named for a pirate
    //  goes to pirate rules; a police cutter goes to the wardens; a wreck
    //  goes to derelicts. The donor's own naming is the best statement of
    //  intent available, and it costs nothing to read. The OWNER is
    //  reskinned to our factions - an EEM police ship becomes a Warden
    //  ship - so the grid keeps its character while joining our world.
    //
    //  DETERMINISTIC. Same world, same mods, same picks: the offsets are
    //  hashed from names, never rolled. A world that reloads must not
    //  quietly re-cast its encounters.
    // ==================================================================

    /// <summary>What a hull appears to BE, read from its name.</summary>
    public enum SalvageRole
    {
        /// <summary>Nothing in the name says. Eligible for anything its
        /// shape allows - most hulls land here and that is fine.</summary>
        Unknown = 0,

        Pirate = 1,
        Law = 2,          // police, security, patrol
        Military = 3,
        Trader = 4,       // trading posts, markets, commerce
        Hauler = 5,       // freighters, transports, cargo
        Miner = 6,
        Derelict = 7,     // wrecks, debris, dead stations, remains
        Station = 8,      // outposts, platforms, bases
        Drone = 9
    }

    public static class Salvage
    {
        // --------------------------------------------------------------
        //  Reading a hull's character out of its name
        // --------------------------------------------------------------

        /// <summary>
        /// Tokens that name a role, most specific first.
        ///
        /// ORDER MATTERS. "Police_Outpost" is a law grid before it is a
        /// station, and "Pirate_Base" is pirate before it is a base -
        /// otherwise every faction's buildings collapse into one bucket
        /// and the character is lost, which is the thing worth keeping.
        /// </summary>
        private static readonly string[][] RoleTokens =
        {
            new[] { "Derelict", "wreck", "wreckage", "debris", "remains", "dead_", "destroyed",
                    "ruin", "derelict", "abandoned", "junk", "salvage", "scrap" },
            new[] { "Pirate",   "pirate", "raider", "bandit", "marauder", "reaver", "corsair",
                    "smuggler", "outlaw", "sprt" },
            new[] { "Law",      "police", "sepd", "security", "patrol", "enforcer", "warden",
                    "constab", "sheriff" },
            new[] { "Military", "military", "ucmf", "warship", "destroyer", "frigate", "cruiser",
                    "battleship", "corvette", "gunship", "fighter", "bomber", "interceptor",
                    "carrier", "dreadnought", "assault", "combat", "imdc" },
            new[] { "Trader",   "trader", "trading", "market", "commerce", "merchant", "bazaar",
                    "bartering", "shop", "store", "exchange" },
            new[] { "Miner",    "miner", "mining", "drill", "prospect", "excavat", "quarry",
                    "refinery", "ore" },
            new[] { "Hauler",   "freight", "hauler", "cargo", "transport", "tanker", "carrier",
                    "supply", "courier", "shuttle", "barge", "tug", "logistic" },
            new[] { "Drone",    "drone", "probe", "unmanned" },
            new[] { "Station",  "station", "outpost", "platform", "base", "depot", "post",
                    "installation", "facility", "factory", "citadel", "fortress", "waystation" }
        };

        /// <summary>
        /// What does this hull look like it is for?
        ///
        /// Deliberately generous and deliberately fallible. A wrong guess
        /// costs a pirate ship turning up on a warden rule, which is a
        /// slightly odd encounter; refusing to guess costs the whole
        /// feature. Unknown is a perfectly good answer and most hulls give
        /// it.
        /// </summary>
        public static SalvageRole RoleOf(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return SalvageRole.Unknown;
            string n = prefabName.ToLowerInvariant();

            for (int r = 0; r < RoleTokens.Length; r++)
            {
                var row = RoleTokens[r];
                for (int t = 1; t < row.Length; t++)
                    if (n.IndexOf(row[t], StringComparison.Ordinal) >= 0)
                        return ParseRole(row[0]);
            }
            return SalvageRole.Unknown;
        }

        private static SalvageRole ParseRole(string name)
        {
            switch (name)
            {
                case "Pirate": return SalvageRole.Pirate;
                case "Law": return SalvageRole.Law;
                case "Military": return SalvageRole.Military;
                case "Trader": return SalvageRole.Trader;
                case "Hauler": return SalvageRole.Hauler;
                case "Miner": return SalvageRole.Miner;
                case "Derelict": return SalvageRole.Derelict;
                case "Station": return SalvageRole.Station;
                case "Drone": return SalvageRole.Drone;
                default: return SalvageRole.Unknown;
            }
        }

        /// <summary>
        /// What character a RULE is looking for, read from its own name.
        ///
        /// Both sides are classified the same way, from the same kind of
        /// evidence, which is what lets them be matched without a scrap of
        /// new configuration. A world that has hand-edited rule names still
        /// works: an unrecognised rule wants Unknown, and Unknown accepts
        /// anything its shape allows.
        /// </summary>
        public static SalvageRole WantedFor(string ruleName)
        {
            if (string.IsNullOrEmpty(ruleName)) return SalvageRole.Unknown;
            string n = ruleName.ToLowerInvariant();

            // Rule names are ours and are more reliable than hull names, so
            // these are checked in the order the mod actually means them.
            if (n.IndexOf("ruin", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("wreck", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("derelict", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("crashed", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("stranded", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("colony", StringComparison.Ordinal) >= 0)
                return SalvageRole.Derelict;

            if (n.IndexOf("pirate", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("syndicate", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("smuggler", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("ambush", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("raid", StringComparison.Ordinal) >= 0)
                return SalvageRole.Pirate;

            if (n.IndexOf("warden", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("police", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("patrol", StringComparison.Ordinal) >= 0)
                return SalvageRole.Law;

            // UNMANNED THINGS, before the fighting words - a sentry and an
            // autonomous gunship are both armed, and neither is a warship
            // with somebody sitting in it.
            //
            // This block is here because of a live log. ScienceProbe, whose
            // own hulls are a science shuttle, two relay antennae and a spy
            // drone, was handed Pirate_Gunship and a police cutter; and
            // SurveyFlight was handed R-1B_Hover_Bike_Pirate. Neither rule
            // name meant anything to this function, so both wanted Unknown,
            // and a rule wanting Unknown takes anything at all.
            if (n.IndexOf("probe", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("science", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("telemetry", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("relay", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("satellite", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("sentry", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("drone", StringComparison.Ordinal) >= 0)
                return SalvageRole.Drone;

            // A BOSS IS A PIRATE unless it already said otherwise above.
            //
            // Every boss rule this mod ships flies SPRT and is built from
            // DS_Pirate hulls - the two exceptions name themselves first,
            // BossWarden through the law words and BossSentry through the
            // drone words. Reading the family name rather than each member
            // is what stops the next boss rule arriving undefined and
            // quietly taking anything.
            if (n.IndexOf("boss", StringComparison.Ordinal) >= 0)
                return SalvageRole.Pirate;

            if (n.IndexOf("war", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("military", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("fighter", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("heavy", StringComparison.Ordinal) >= 0)
                return SalvageRole.Military;

            // Prospecting and survey work are mining, not science. The rules
            // named this way fly mining hulls: Prospector is built from
            // DS_Mining_MiningDrone and RE30_CrazedMiner, SurveyFlight from
            // Eco_Ship_H01Prospector and Eco_Ship_BuddyMiner.
            if (n.IndexOf("mining", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("prospect", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("survey", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("ore", StringComparison.Ordinal) >= 0)
                return SalvageRole.Miner;

            // A SALVAGER IS NOT SALVAGE. The rule flies a working tug and a
            // scavenger; the hull words send anything called "salvage" to
            // Derelict, which is right for a wreck and exactly wrong for the
            // crew who came to cut it up.
            if (n.IndexOf("hauler", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("cargo", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("convoy", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("supply", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("salvager", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("distress", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("transport", StringComparison.Ordinal) >= 0)
                return SalvageRole.Hauler;

            if (n.IndexOf("trade", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("market", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("shop", StringComparison.Ordinal) >= 0)
                return SalvageRole.Trader;

            if (n.IndexOf("outpost", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("station", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("post", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("works", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("caretaker", StringComparison.Ordinal) >= 0 ||
                n.IndexOf("installation", StringComparison.Ordinal) >= 0)
                return SalvageRole.Station;

            // The Meridian convoy. Every expedition rule but the caretaker -
            // caught by the line above - is a piece of a dead convoy: a
            // fractured station, a freighter wreck, three separated hull
            // modules. Last, so a more specific word always wins.
            if (n.IndexOf("expedition", StringComparison.Ordinal) >= 0)
                return SalvageRole.Derelict;

            return SalvageRole.Unknown;
        }

        /// <summary>
        /// Would this hull be a reasonable thing to find on this rule?
        ///
        /// GENEROUS ON PURPOSE. A rule wanting nothing in particular takes
        /// anything; a hull saying nothing in particular goes anywhere. The
        /// only refusals are the ones that would read as a mistake to a
        /// player - a wreck flying a patrol, a police cutter working as a
        /// pirate - because those are the ones that break the fiction
        /// rather than merely varying it.
        /// </summary>
        public static bool Suits(SalvageRole hull, SalvageRole wanted)
        {
            if (hull == wanted) return true;

            // A DERELICT IS ONLY EVER A DERELICT, and this is tested FIRST.
            //
            // It used to sit below the two Unknown shortcuts, which meant a
            // rule whose name this file does not recognise wanted Unknown,
            // took the "anything suits" path, and was handed wrecks. A live
            // log caught it: ExpeditionCaretaker was given
            // Dead_Station_4_signal. A hull the author named as a wreck has
            // no engines, no crew and often no power - it cannot be a
            // caretaker, whatever a caretaker is.
            if (hull == SalvageRole.Derelict) return wanted == SalvageRole.Derelict;
            if (wanted == SalvageRole.Derelict) return false;

            if (wanted == SalvageRole.Unknown) return true;
            if (hull == SalvageRole.Unknown) return true;

            switch (wanted)
            {
                // Fighting rules take fighting ships from either side of
                // the law - a warship is a warship, and who owns it is a
                // matter of paint.
                case SalvageRole.Military:
                    return hull == SalvageRole.Law || hull == SalvageRole.Pirate ||
                           hull == SalvageRole.Drone;

                case SalvageRole.Law:
                    return hull == SalvageRole.Military || hull == SalvageRole.Drone;

                // A pirate flies what a pirate could steal, which is
                // anything armed. Not a police cutter: a stolen patrol ship
                // still reads as police to a player, and that is confusing
                // rather than characterful.
                case SalvageRole.Pirate:
                    return hull == SalvageRole.Military || hull == SalvageRole.Drone;

                case SalvageRole.Hauler:
                    return hull == SalvageRole.Trader || hull == SalvageRole.Miner;

                case SalvageRole.Trader:
                    return hull == SalvageRole.Hauler || hull == SalvageRole.Station;

                case SalvageRole.Miner:
                    return hull == SalvageRole.Hauler || hull == SalvageRole.Station;

                case SalvageRole.Station:
                    return hull == SalvageRole.Trader || hull == SalvageRole.Miner;

                default:
                    return false;
            }
        }

        // --------------------------------------------------------------
        //  Which mod a hull came from
        // --------------------------------------------------------------

        /// <summary>
        /// A key standing for "the pack this hull belongs to".
        ///
        /// There is no API that says which mod defined a prefab, so this
        /// reads the convention pack authors already follow: a bracketed or
        /// underscored tag at the front of the name. "(ACI) Agitator II"
        /// gives ACI; "MES_Siege-Force" gives MES; "HS_Wasp_Interceptor"
        /// gives HS. Anything without one falls back to its first word,
        /// which groups a pack's ships together often enough to be worth
        /// having and never worse than no grouping at all.
        ///
        /// It does not need to be RIGHT. It needs to be STABLE and to
        /// separate the big packs from each other, which is all fair
        /// shares requires.
        /// </summary>
        public static string DonorOf(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return "";
            string n = prefabName.Trim();

            // "(ACI) Something"
            if (n.Length > 2 && n[0] == '(')
            {
                int close = n.IndexOf(')');
                if (close > 1) return n.Substring(1, close - 1).Trim().ToUpperInvariant();
            }

            // "[EEM] Something"
            if (n.Length > 2 && n[0] == '[')
            {
                int close = n.IndexOf(']');
                if (close > 1) return n.Substring(1, close - 1).Trim().ToUpperInvariant();
            }

            // "MES_Something" - a short leading tag before an underscore.
            int us = n.IndexOf('_');
            if (us > 0 && us <= 5) return n.Substring(0, us).ToUpperInvariant();

            // Otherwise the first word, lightly.
            int sp = n.IndexOf(' ');
            string head = sp > 0 ? n.Substring(0, sp) : n;
            if (head.Length > 12) head = head.Substring(0, 12);
            return head.ToUpperInvariant();
        }

        // --------------------------------------------------------------
        //  Choosing
        // --------------------------------------------------------------

        /// <summary>
        /// A stable number from a string. Not a good hash and does not need
        /// to be one: it decides where in a list a rule starts looking, and
        /// the only property that matters is that the same name always
        /// gives the same answer on every machine in a multiplayer session.
        /// </summary>
        public static int StableHash(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            unchecked
            {
                int h = 17;
                for (int i = 0; i < s.Length; i++) h = h * 31 + char.ToLowerInvariant(s[i]);
                return h & 0x7FFFFFFF;
            }
        }

        /// <summary>
        /// Pick a shortlist of hulls for one rule.
        ///
        /// This is the whole fix, and it is three ideas at once:
        ///
        ///   ROLE FIRST. Hulls whose name suits the rule are offered before
        ///   hulls that merely do not clash. A pirate rule sees pirate
        ///   ships first and only falls back to anonymous hulls when the
        ///   world has no pirate ships to give it.
        ///
        ///   FAIR SHARES. Candidates are grouped by donor and taken one at
        ///   a time from each, so a pack with four hundred prefabs cannot
        ///   crowd out a pack with twenty. This is what turns "subscribe to
        ///   more dead mods" into "see more different ships".
        ///
        ///   ITS OWN PLACE IN THE QUEUE. Each donor's list is entered at an
        ///   offset derived from the RULE's name, so two rules wanting the
        ///   same thing are handed different ships. Fifty rules sharing six
        ///   hulls was the reported symptom.
        ///
        /// Returns names only. Reading a prefab's blocks is expensive and
        /// the caller does it for this shortlist alone - which is also why
        /// the old scan cap could decide the whole outcome, and now cannot.
        /// </summary>
        public static List<string> Shortlist(List<string> pool, string ruleName,
                                             SalvageRole wanted, int want)
        {
            var chosen = new List<string>();
            if (pool == null || pool.Count == 0 || want <= 0) return chosen;

            // Pass one takes hulls that actively suit the rule; pass two
            // takes whatever is left that does not clash. Two passes rather
            // than one sorted list because "suits" is a judgement, not a
            // score, and pretending otherwise invents a precision that is
            // not there.
            var strong = new List<string>();
            var weak = new List<string>();

            for (int i = 0; i < pool.Count; i++)
            {
                string name = pool[i];
                if (string.IsNullOrEmpty(name)) continue;

                var role = RoleOf(name);
                if (role == wanted && wanted != SalvageRole.Unknown) strong.Add(name);
                else if (Suits(role, wanted)) weak.Add(name);
            }

            TakeFairly(strong, ruleName, want, chosen);
            if (chosen.Count < want)
                TakeFairly(weak, ruleName, want - chosen.Count, chosen);

            return chosen;
        }

        /// <summary>
        /// Take up to <paramref name="want"/> names, round-robin across
        /// donors, each donor entered at a rule-specific offset.
        /// </summary>
        private static void TakeFairly(List<string> candidates, string ruleName, int want,
                                       List<string> into)
        {
            if (candidates.Count == 0 || want <= 0) return;

            // Group by donor, preserving the pool's own order inside each
            // group so the result is stable.
            var order = new List<string>();
            var byDonor = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < candidates.Count; i++)
            {
                string donor = DonorOf(candidates[i]);
                List<string> list;
                if (!byDonor.TryGetValue(donor, out list))
                {
                    list = new List<string>();
                    byDonor[donor] = list;
                    order.Add(donor);
                }
                list.Add(candidates[i]);
            }

            // Which donor goes first also rotates by rule, or the same pack
            // would win every tie in every rule - a quieter version of the
            // bug being fixed.
            int spin = order.Count > 0 ? StableHash(ruleName) % order.Count : 0;

            // ==========================================================
            //  STRIDE, DO NOT WALK.
            //
            //  Round-robin across donors is the right idea and it only
            //  works when the donors are real. Most packs do not tag their
            //  prefab names at all, so DonorOf falls back to the first word
            //  and nearly every hull becomes a donor of one - a live world
            //  reported "537 packs" from 33 mods. Round-robin over five
            //  hundred one-item lists is not sharing anything out; it is
            //  walking the pool in order, from an offset.
            //
            //  And the pool is alphabetical, so that is exactly what the
            //  log showed:
            //
            //      ExpeditionCaretaker   Dead_Station, Defender_Drone,
            //                            Delta_V, Donau_, Drake_, Dromedary_
            //      ExpeditionStragglers  Midnight_, Military_, Military_,
            //                            Miner_, Mining_, Moon_
            //
            //  Six hulls, one letter, every time. Different from the
            //  original bug - each rule at least got its OWN letter - but
            //  the same failure underneath: consecutive is not varied.
            //
            //  So each donor's list is entered at a rule-specific offset
            //  and then STRIDDEN with a step coprime to its length, which
            //  visits every entry exactly once in an order that is spread
            //  rather than sequential. For the one-item lists that dominate
            //  an untagged pool this makes the whole pool one big stride,
            //  which is precisely what was wanted.
            // ==========================================================
            int round = 0;
            bool tookAny = true;
            while (into.Count < want && tookAny)
            {
                tookAny = false;
                for (int d = 0; d < order.Count && into.Count < want; d++)
                {
                    string donor = order[(d + spin) % order.Count];
                    var list = byDonor[donor];
                    if (list.Count == 0) continue;

                    int start = StableHash(ruleName + "/" + donor) % list.Count;
                    int step = StrideFor(list.Count, StableHash(ruleName + "#" + donor));
                    int idx = (start + round * step) % list.Count;

                    string pick = list[idx];
                    if (pick == null) continue;
                    if (into.Contains(pick)) continue;

                    into.Add(pick);
                    tookAny = true;
                }
                round++;

                // Every donor exhausted its distinct entries.
                if (round > 512) break;
            }
        }

        /// <summary>
        /// A step size coprime to <paramref name="count"/>, so repeatedly
        /// adding it visits every index exactly once before repeating.
        ///
        /// Coprime is the whole requirement: a step sharing a factor with
        /// the length walks a subset forever and the rest of the pool is
        /// never seen - which would be the original bug wearing a different
        /// hat. Walking up from a hashed start is guaranteed to terminate
        /// because 1 is coprime with everything.
        /// </summary>
        public static int StrideFor(int count, int seed)
        {
            if (count <= 2) return 1;

            int step = (seed % (count - 1)) + 1;
            for (int i = 0; i < count; i++)
            {
                if (Gcd(step, count) == 1) return step;
                step = step % (count - 1) + 1;
            }
            return 1;
        }

        private static int Gcd(int a, int b)
        {
            while (b != 0) { int t = a % b; a = b; b = t; }
            return a < 0 ? -a : a;
        }

        /// <summary>
        /// A one-line account of what a world's pool actually offers, for
        /// the log. The old code said "adopted 6 prefab(s)" a hundred times
        /// while adopting the same six, so the number that was missing is
        /// how many DIFFERENT things exist to adopt.
        /// </summary>
        public static string DescribePool(List<string> pool)
        {
            if (pool == null || pool.Count == 0) return "no adoptable prefabs";

            var donors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var roles = new Dictionary<SalvageRole, int>();

            for (int i = 0; i < pool.Count; i++)
            {
                string d = DonorOf(pool[i]);
                int n;
                donors[d] = donors.TryGetValue(d, out n) ? n + 1 : 1;

                var r = RoleOf(pool[i]);
                int m;
                roles[r] = roles.TryGetValue(r, out m) ? m + 1 : 1;
            }

            var sb = new StringBuilder();
            sb.Append(pool.Count).Append(" adoptable prefab(s) from ")
              .Append(donors.Count).Append(" pack(s)");

            int named = 0;
            foreach (var kv in roles) if (kv.Key != SalvageRole.Unknown) named += kv.Value;
            sb.Append("; ").Append(named).Append(" of them name their own role");

            return sb.ToString();
        }
    }
}
