using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using VRageMath;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Fleet - hiring an encounter, and telling it where to go.
    //
    //  PURE. The contract, the price, the parsing, the steering law and
    //  the expiry all live here; the director charges the wallet, moves
    //  the grids and draws the markers.
    //
    //  TWO WAYS TO GET A SHIP TO TAKE ORDERS, ONE WAY TO GIVE THEM.
    //
    //  CHARTER. This mod is about things you MEET, so the first route is
    //  bought: a contract on one encounter, for a stretch of minutes, from
    //  a faction that already thinks well enough of you to take the job.
    //  Run it out of contract and it goes back to its own business, which
    //  is the point - a hired escort that never leaves is just a pet. It
    //  also keeps the standing ladder meaningful, because the ladder is
    //  what decides who will work for you at all.
    //
    //  OWNED. The second route is a ship you built. No fee, no clock, no
    //  standing check - it is yours. What it costs instead is the work of
    //  building it, and the two limits that keeps: it must actually be
    //  owned by you or your faction, and it must not be one somebody is
    //  sitting in. Commanding a grid a player is flying would have the
    //  keeper writing velocity underneath their hands every couple of
    //  seconds, which is not a feature, it is a fight.
    //
    //  MERCENARY. The third route is somebody else's ship. An owner LISTS
    //  a grid at a rate they set; another player hires it, and the fee goes
    //  owner-ward through the same hash-chained ledger that moves every
    //  other coin in this world. Nobody's ship is rentable without them
    //  offering it, and an owner who recalls one early refunds the unused
    //  minutes exactly, because the fee that was paid is written down.
    //
    //  ONE SHIP, ONE COMMANDER. That is the rule the mercenary route exists
    //  to be careful about. While a grid is under contract to somebody, its
    //  OWNER cannot order it either - two commanders writing orders to one
    //  keeper is the same bug as two latches writing to one animation layer,
    //  and it goes wrong the same way: whoever spoke last wins, neither
    //  knows the other is there, and the ship does something neither asked
    //  for. Command has exactly one holder at a time. The owner's remedy is
    //  to recall it, which ends the contract rather than competing with it.
    //
    //  EVERYTHING AFTER ACQUISITION IS SHARED. Same orders, same steering
    //  law, same stances, same markers. The difference between a charter, a
    //  fleet you built and a ship you rented from another player is how you
    //  got it, who is paid and how long you keep it - not what "move here"
    //  means.
    //
    //  WHAT COMMAND ACTUALLY IS, MECHANICALLY.
    //
    //  Every encounter this mod flies is steered by a HEADING and a speed,
    //  re-applied by the cruise keeper every couple of seconds. Nothing in
    //  the mod has ever steered one to a POINT and stopped, because a
    //  cargo run is supposed to pass overhead and carry on.
    //
    //  So "move here" needed a law of its own, and it is the interesting
    //  part of this file. Point the heading at the destination; inside
    //  SlowRadius scale the speed down so it arrives instead of overshoots;
    //  inside ArriveRadius call it arrived and hold station. Without the
    //  slowing band a commanded ship sails past its waypoint at cruise and
    //  turns round for ever, which is exactly what "aim the velocity at it"
    //  does and exactly why SetCourse was never the answer here.
    // ==================================================================

    /// <summary>What a hired encounter has been told to do.</summary>
    public enum FleetOrder
    {
        /// <summary>Under contract, no order yet. Sits where it is.</summary>
        None = 0,

        /// <summary>Hold this position.</summary>
        Hold = 1,

        /// <summary>Go to a point and stop there.</summary>
        Move = 2,

        /// <summary>Stay within EscortMetres of the hirer, wherever they go.</summary>
        Escort = 3,

        /// <summary>Circle a point, so it covers ground rather than parking.</summary>
        Patrol = 4
    }

    /// <summary>Where the authority to command this thing comes from.</summary>
    public enum FleetSource
    {
        /// <summary>Hired from a faction. Costs sparks, runs out.</summary>
        Charter = 0,

        /// <summary>A grid the commander owns. Free, and theirs until they
        /// release it or somebody climbs into the cockpit.</summary>
        Owned = 1,

        /// <summary>Another player's grid, listed by them and rented at the
        /// rate they set. The fee goes to the owner, not to nobody.</summary>
        Mercenary = 2
    }

    /// <summary>
    /// A grid its owner has put up for hire, and the price.
    ///
    /// The rate is the OWNER'S, not the mod's. A charter has a configured
    /// price because the faction is fictional; a player renting out a ship
    /// they built should be able to charge what they think it is worth, and
    /// be undercut when it is not.
    /// </summary>
    public class FleetOffer
    {
        public long GridEntityId;
        public long Owner;
        public string OwnerName = "";
        public string Label = "";

        /// <summary>Sparks per minute, set by the owner.</summary>
        public long RatePerMinute;

        /// <summary>World clock second it was listed, for the board order.</summary>
        public double ListedAt;
    }

    /// <summary>What it may shoot at while doing it.</summary>
    public enum FleetStance
    {
        /// <summary>Fires only when fired upon. The default, deliberately.</summary>
        Defensive = 0,

        /// <summary>Engages anything its faction counts as an enemy.</summary>
        Aggressive = 1,

        /// <summary>Does not fire at all. For walking past something.</summary>
        HoldFire = 2
    }

    /// <summary>One thing under command. Serialized with the world.</summary>
    public class FleetContract
    {
        public FleetSource Source = FleetSource.Charter;

        /// <summary>The encounter under contract, or 0 for an owned grid
        /// that this mod never spawned and has no row for.</summary>
        public long EncounterId;

        /// <summary>
        /// The grid actually being steered.
        ///
        /// This, not EncounterId, is the key the keeper works from. A
        /// charter resolves to the encounter's lead grid; an owned ship IS
        /// the grid and has no encounter at all. Keying on the grid means
        /// one steering path serves both instead of two that must agree.
        /// </summary>
        public long GridEntityId;

        /// <summary>What to call it in a readout.</summary>
        public string Label = "";

        /// <summary>
        /// Who gives the orders. Exactly one identity, always - see the
        /// one-ship-one-commander rule at the top of this file.
        /// </summary>
        public long Hirer;

        /// <summary>Their name at the time, for readouts after they log off.</summary>
        public string HirerName = "";

        /// <summary>
        /// The player who owns the grid, for a Mercenary contract. Zero for
        /// a charter (the owner is a fiction) and equal to Hirer for Owned.
        /// Kept separate so a refund knows who to pay back.
        /// </summary>
        public long Owner;

        public string OwnerName = "";

        /// <summary>The rate this was rented at, so a partial refund is
        /// arithmetic rather than a guess.</summary>
        public long RatePerMinute;

        /// <summary>The faction that took the job. Empty for an owned grid.</summary>
        public string Faction = "";

        /// <summary>World clock second the contract began.</summary>
        public double StartedAt;

        /// <summary>World clock second the contract ends. Ignored for an
        /// owned grid, which has no clock on it.</summary>
        public double ExpiresAt;

        /// <summary>What was paid, in sparks. Kept so a refund can be exact.</summary>
        public long FeePaid;

        public FleetOrder Order = FleetOrder.None;
        public FleetStance Stance = FleetStance.Defensive;

        /// <summary>Where Move and Patrol are aimed.</summary>
        public Vector3D Destination = Vector3D.Zero;

        /// <summary>True once a Move has been reached, so the arrival is
        /// announced once rather than every tick.</summary>
        public bool Arrived;

        /// <summary>World clock second the order was given, for the readout.</summary>
        public double OrderedAt;
    }

    /// <summary>What the caller must tell the steering law.</summary>
    public struct FleetSense
    {
        public Vector3D Position;

        /// <summary>Where the hirer is, for Escort. Zero when unknown.</summary>
        public Vector3D HirerPosition;

        /// <summary>True when the hirer could actually be located this tick.</summary>
        public bool HirerKnown;

        /// <summary>The encounter's own cruise speed before any order.</summary>
        public double BaseSpeed;

        public double Now;
    }

    /// <summary>What the keeper should do with it this tick.</summary>
    public struct FleetSteer
    {
        /// <summary>True when this contract is steering at all.</summary>
        public bool Steer;

        /// <summary>Unit heading to hold. Zero means "keep the current one".</summary>
        public Vector3D Heading;

        /// <summary>Fraction of BaseSpeed. Zero is a full stop.</summary>
        public double SpeedFraction;

        /// <summary>True on the tick a Move completes.</summary>
        public bool JustArrived;

        /// <summary>Plain words for /hope fleet.</summary>
        public string Doing;
    }

    public class FleetSettings
    {
        /// <summary>Master switch.</summary>
        public bool Enabled = true;

        /// <summary>Sparks per minute of contract, before the rank discount.</summary>
        public long FeePerMinute = 250L;

        /// <summary>Shortest and longest contract anybody may buy.</summary>
        public int MinMinutes = 5;
        public int MaxMinutes = 60;

        /// <summary>Whether a player may command grids they own.</summary>
        public bool AllowOwned = true;

        /// <summary>Whether players may list their ships for other players
        /// to hire, and hire each other's.</summary>
        public bool AllowMercenaries = true;

        /// <summary>How many CHARTERS one player may hold at once. Small on
        /// purpose: a hired escort is an escort, not an army.</summary>
        public int MaxPerPlayer = 3;

        /// <summary>
        /// How many OWNED grids one player may command at once.
        ///
        /// Larger, and it should be: this is the number for somebody who
        /// built the ships. The cap is here to bound the keeper's work per
        /// tick, not to ration the feature.
        /// </summary>
        public int MaxOwned = 12;

        /// <summary>Standing below which a faction will not take the job at
        /// all. Well above the trade-refusal line - they will sell you fuel
        /// long before they will take your orders.</summary>
        public int MinStanding = 100;

        /// <summary>
        /// How fast a commanded ship flies, m/s, when nothing else says.
        ///
        /// THIS WAS A HARDCODED 60 AND IT BROKE PEOPLE'S SPEED MODS.
        /// FleetBaseSpeed ended in "return _config.Fleet != null ? 60.0 :
        /// 60.0" - a conditional returning the same number down both
        /// branches, which is what a half-finished wiring looks like once
        /// the compiler has stopped complaining. Nothing configured it and
        /// no test could fail, because both answers were "correct".
        ///
        /// The cost was real. HoldCruise ASSIGNS LinearVelocity, so a
        /// player running a speed mod who commanded their own ship had it
        /// pinned at 60 m/s every couple of seconds, and reported - fairly
        /// - that this mod broke their speed mod.
        ///
        /// ZERO MEANS "ASK THE WORLD", and is the default. The world's own
        /// cap is read from the environment definition, so a world running
        /// any speed mod is matched without anybody configuring anything.
        /// A positive number overrides that, for an owner who wants their
        /// escorts slower than their own ship.
        /// </summary>
        public double CruiseSpeed = 0.0;

        /// <summary>
        /// Share of the world speed cap a commanded ship uses when
        /// CruiseSpeed is 0.
        ///
        /// Not the full cap: a ship that escorts you at exactly your own
        /// top speed can never catch up after a turn, and one flown at the
        /// limit has nothing left for the altitude hold. Eight tenths
        /// leaves both some room.
        /// </summary>
        public double CruiseSpeedFraction = 0.8;

        /// <summary>Metres a Move counts as reached.</summary>
        public double ArriveMetres = 150.0;

        /// <summary>Metres out at which it starts slowing down, so it
        /// arrives rather than sails past.</summary>
        public double SlowMetres = 900.0;

        /// <summary>How far an escort may drift from the hirer before it
        /// closes back up.</summary>
        public double EscortMetres = 400.0;

        /// <summary>Radius of a patrol circle.</summary>
        public double PatrolMetres = 1200.0;

        /// <summary>How far orders reach, and what a flagship is worth.</summary>
        public CommandSettings Command = new CommandSettings();
    }

    public static class Fleet
    {
        /// <summary>
        /// The fee for a contract, in sparks.
        ///
        /// Rank discount comes off the top, using the SAME multiplier that
        /// already moves the price of everything else at that faction's
        /// stations. Somebody they trust gets a better rate on a charter for
        /// the same reason they get a better rate on ore, and there is no
        /// second discount table to drift out of step with the first.
        /// </summary>
        public static long Quote(FleetSettings cfg, int minutes, double priceMultiplier)
        {
            if (cfg == null || minutes <= 0) return 0L;
            if (priceMultiplier <= 0.0) priceMultiplier = 1.0;

            double fee = (double)cfg.FeePerMinute * minutes * priceMultiplier;
            if (fee < 1.0) fee = 1.0;
            if (fee > (double)long.MaxValue / 2.0) fee = (double)long.MaxValue / 2.0;
            return (long)Math.Round(fee);
        }

        /// <summary>
        /// Whether this faction will take the job, and why not when they
        /// will not. The reason is the whole value here: "they will not
        /// work for you" with no number attached is indistinguishable from
        /// a bug.
        /// </summary>
        public static bool CanHire(FleetSettings cfg, int standing, int held,
                                   bool hostileFaction, out string reason)
        {
            reason = "";
            if (cfg == null || !cfg.Enabled)
            {
                reason = "chartering is switched off in this world";
                return false;
            }
            if (hostileFaction)
            {
                reason = "they are at war with you";
                return false;
            }
            if (standing < cfg.MinStanding)
            {
                reason = "they will not take your orders at standing " +
                         standing.ToString(CultureInfo.InvariantCulture) +
                         " - they want " + cfg.MinStanding.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            if (held >= cfg.MaxPerPlayer)
            {
                reason = "you already have " + held.ToString(CultureInfo.InvariantCulture) +
                         " on charter, which is the limit";
                return false;
            }
            return true;
        }

        /// <summary>
        /// Whether a player may take command of a grid they own.
        ///
        /// No fee, no standing, no clock - what is checked instead is that
        /// it is genuinely theirs and that nobody is flying it. That second
        /// one matters more than it looks: the keeper writes linear velocity
        /// every couple of seconds, so commanding an occupied cockpit would
        /// yank the ship out from under whoever is in it, twice a second,
        /// for as long as the order stood.
        /// </summary>
        public static bool CanCommandOwned(FleetSettings cfg, bool owned, bool piloted,
                                           int held, out string reason)
        {
            reason = "";
            if (cfg == null || !cfg.Enabled)
            {
                reason = "fleet command is switched off in this world";
                return false;
            }
            if (!cfg.AllowOwned)
            {
                reason = "commanding your own grids is switched off in this world";
                return false;
            }
            if (!owned)
            {
                reason = "that grid is not yours";
                return false;
            }
            if (piloted)
            {
                reason = "somebody is sitting in it - a commanded grid is flown by the "
                       + "mod, not by a pilot";
                return false;
            }
            if (held >= cfg.MaxOwned)
            {
                reason = "you already command " + held.ToString(CultureInfo.InvariantCulture) +
                         " of your own grids, which is the limit";
                return false;
            }
            return true;
        }

        /// <summary>
        /// The fee for renting another player's ship: their rate, their
        /// call. The mod does not price this and should not - an owner who
        /// overcharges gets undercut, which is a better regulator than a
        /// number in a config file.
        /// </summary>
        public static long QuoteMercenary(FleetOffer offer, int minutes)
        {
            if (offer == null || minutes <= 0) return 0L;
            if (offer.RatePerMinute <= 0L) return 0L;

            double fee = (double)offer.RatePerMinute * minutes;
            if (fee > (double)long.MaxValue / 2.0) fee = (double)long.MaxValue / 2.0;
            return (long)Math.Round(fee);
        }

        /// <summary>
        /// Whether one player may rent another's listed ship.
        ///
        /// The refusals here are all about consent and arithmetic rather
        /// than reputation: it has to be listed, it cannot be your own, and
        /// you have to be able to pay. Standing does not come into it -
        /// that is between the two of you.
        /// </summary>
        public static bool CanHireMercenary(FleetSettings cfg, FleetOffer offer,
                                            long hirer, int held, long balance,
                                            int minutes, out string reason)
        {
            reason = "";
            if (cfg == null || !cfg.Enabled)
            {
                reason = "fleet command is switched off in this world";
                return false;
            }
            if (!cfg.AllowMercenaries)
            {
                reason = "hiring other players' ships is switched off in this world";
                return false;
            }
            if (offer == null)
            {
                reason = "that ship is not up for hire";
                return false;
            }
            if (offer.Owner == hirer)
            {
                reason = "that is your own ship - command it directly, no charge";
                return false;
            }
            if (offer.RatePerMinute <= 0L)
            {
                reason = "its owner has not set a rate";
                return false;
            }
            if (held >= cfg.MaxPerPlayer)
            {
                reason = "you already have " + held.ToString(CultureInfo.InvariantCulture) +
                         " on hire, which is the limit";
                return false;
            }

            long fee = QuoteMercenary(offer, minutes);
            if (balance < fee)
            {
                reason = "that is " + fee.ToString(CultureInfo.InvariantCulture) +
                         " and you have " + balance.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            return true;
        }

        /// <summary>
        /// What an owner owes back when they recall a ship early.
        ///
        /// The unused minutes, exactly. It is exact because the fee that was
        /// paid is written on the contract rather than recomputed from a
        /// rate that may since have changed - an owner who raises their
        /// price mid-contract must not thereby owe a different refund.
        /// </summary>
        public static long Refund(FleetContract c, double now)
        {
            if (c == null || c.Source != FleetSource.Mercenary) return 0L;
            if (c.FeePaid <= 0L) return 0L;

            double total = c.ExpiresAt - c.StartedAt;
            if (total <= 0.0) return 0L;

            double left = c.ExpiresAt - now;
            if (left <= 0.0) return 0L;
            if (left > total) left = total;

            double back = (double)c.FeePaid * (left / total);
            long owed = (long)Math.Floor(back);
            if (owed < 0L) owed = 0L;
            if (owed > c.FeePaid) owed = c.FeePaid;
            return owed;
        }

        /// <summary>
        /// Whether this identity is allowed to give this contract orders.
        ///
        /// One holder at a time, always. An owner whose ship is out on hire
        /// is NOT its commander until the hire ends - see the note at the
        /// top of the file about two producers and one keeper.
        /// </summary>
        public static bool MayOrder(FleetContract c, long identityId)
        {
            return c != null && c.Hirer == identityId;
        }

        /// <summary>Whether this identity may recall a ship: only its owner,
        /// and only when it is out on hire to somebody else.</summary>
        public static bool MayRecall(FleetContract c, long identityId)
        {
            return c != null && c.Source == FleetSource.Mercenary &&
                   c.Owner == identityId && c.Hirer != identityId;
        }

        public static FleetOffer FindOffer(List<FleetOffer> offers, long gridEntityId)
        {
            if (offers == null || gridEntityId == 0L) return null;
            for (int i = 0; i < offers.Count; i++)
                if (offers[i] != null && offers[i].GridEntityId == gridEntityId) return offers[i];
            return null;
        }

        /// <summary>Clamp a requested length to what may be bought.</summary>
        public static int ClampMinutes(FleetSettings cfg, int minutes)
        {
            if (cfg == null) return 0;
            if (minutes < cfg.MinMinutes) return cfg.MinMinutes;
            if (minutes > cfg.MaxMinutes) return cfg.MaxMinutes;
            return minutes;
        }

        /// <summary>
        /// Whether the contract is over. An OWNED grid never expires - there
        /// is no clock on a ship you built, and putting one there would mean
        /// re-issuing an order every hour to keep your own fleet.
        /// </summary>
        public static bool Expired(FleetContract c, double now)
        {
            if (c == null) return true;
            if (c.Source == FleetSource.Owned) return false;
            return now >= c.ExpiresAt;
        }

        public static double SecondsLeft(FleetContract c, double now)
        {
            if (c == null) return 0.0;
            if (c.Source == FleetSource.Owned) return double.PositiveInfinity;
            double left = c.ExpiresAt - now;
            return left > 0.0 ? left : 0.0;
        }

        /// <summary>
        /// Read an order off the words a player typed. Returns null and sets
        /// error when it cannot, because a command that silently does the
        /// wrong thing is worse than one that says it did not understand.
        /// </summary>
        public static bool ParseOrder(string word, out FleetOrder order, out string error)
        {
            order = FleetOrder.None;
            error = "";
            if (string.IsNullOrEmpty(word)) { error = "no order given"; return false; }

            switch (word.ToLowerInvariant())
            {
                case "hold": case "stop": case "stay": order = FleetOrder.Hold; return true;
                case "move": case "go": case "goto": order = FleetOrder.Move; return true;
                case "escort": case "follow": order = FleetOrder.Escort; return true;
                case "patrol": case "circle": order = FleetOrder.Patrol; return true;
            }
            error = "'" + word + "' is not an order. Try hold, move, escort or patrol.";
            return false;
        }

        public static bool ParseStance(string word, out FleetStance stance, out string error)
        {
            stance = FleetStance.Defensive;
            error = "";
            if (string.IsNullOrEmpty(word)) { error = "no stance given"; return false; }

            switch (word.ToLowerInvariant())
            {
                case "defensive": case "defend": stance = FleetStance.Defensive; return true;
                case "aggressive": case "engage": stance = FleetStance.Aggressive; return true;
                case "holdfire": case "hold-fire": case "cease":
                    stance = FleetStance.HoldFire; return true;
            }
            error = "'" + word + "' is not a stance. Try defensive, aggressive or holdfire.";
            return false;
        }

        /// <summary>
        /// THE STEERING LAW.
        ///
        /// Everything this mod flies holds a heading, not a destination, and
        /// the cruise keeper re-applies it every couple of seconds. Aiming
        /// the velocity straight at a point instead - which is what SetCourse
        /// does - is overwritten by the very next keeper pass, so it looks
        /// like it worked and does nothing. See the cargo-run comment in the
        /// director, where that was learned the hard way.
        ///
        /// So a Move turns the HEADING toward the point and scales the SPEED
        /// down as it closes. The slowing band is what makes it an arrival
        /// rather than a fly-past: without it a commanded ship crosses its
        /// waypoint at full cruise, turns round, crosses it again, and does
        /// that until the contract runs out.
        /// </summary>
        public static FleetSteer Steer(FleetSettings cfg, FleetContract c, FleetSense sense)
        {
            var s = new FleetSteer();
            s.Heading = Vector3D.Zero;
            s.SpeedFraction = 0.0;
            s.Doing = "";

            if (cfg == null || c == null) return s;

            switch (c.Order)
            {
                case FleetOrder.None:
                    s.Doing = "awaiting orders";
                    s.Steer = true;
                    return s;                       // stopped, holds altitude

                case FleetOrder.Hold:
                    s.Steer = true;
                    s.Doing = "holding position";
                    return s;

                case FleetOrder.Move:
                    return MoveTo(cfg, c, sense, c.Destination, ref s, "moving to the mark");

                case FleetOrder.Escort:
                    if (!sense.HirerKnown)
                    {
                        // Not an error and not a stop: a hirer who has logged
                        // off or jumped away leaves the escort where it is
                        // rather than flying at the origin.
                        s.Steer = true;
                        s.Doing = "waiting - cannot see who hired it";
                        return s;
                    }
                    double gap = Vector3D.Distance(sense.Position, sense.HirerPosition);
                    if (gap <= cfg.EscortMetres)
                    {
                        s.Steer = true;
                        s.Doing = "on station, " + gap.ToString("F0") + "m off";
                        return s;
                    }
                    return MoveTo(cfg, c, sense, sense.HirerPosition, ref s, "closing up");

                case FleetOrder.Patrol:
                    return Patrol(cfg, c, sense, ref s);
            }

            return s;
        }

        private static FleetSteer MoveTo(FleetSettings cfg, FleetContract c, FleetSense sense,
                                         Vector3D target, ref FleetSteer s, string doing)
        {
            Vector3D toward = target - sense.Position;
            double range = toward.Length();

            s.Steer = true;

            if (range <= cfg.ArriveMetres)
            {
                s.SpeedFraction = 0.0;
                s.JustArrived = !c.Arrived && c.Order == FleetOrder.Move;
                s.Doing = c.Order == FleetOrder.Move ? "arrived" : "on station";
                return s;
            }

            if (range > 0.001) s.Heading = toward / range;

            // Linear taper through the slowing band, floored so it does not
            // creep the last hundred metres for a minute.
            if (range < cfg.SlowMetres && cfg.SlowMetres > cfg.ArriveMetres)
            {
                double span = cfg.SlowMetres - cfg.ArriveMetres;
                double t = (range - cfg.ArriveMetres) / span;
                s.SpeedFraction = 0.25 + 0.75 * t;
            }
            else
            {
                s.SpeedFraction = 1.0;
            }

            s.Doing = doing + ", " + range.ToString("F0") + "m out";
            return s;
        }

        /// <summary>
        /// A patrol is a circle held by aiming along the tangent, which is
        /// the only shape a heading-steered grid can actually fly. Aiming at
        /// the centre would have it orbit by accident at best and spiral in
        /// at worst.
        /// </summary>
        private static FleetSteer Patrol(FleetSettings cfg, FleetContract c, FleetSense sense,
                                         ref FleetSteer s)
        {
            Vector3D fromCentre = sense.Position - c.Destination;
            double range = fromCentre.Length();

            s.Steer = true;
            s.SpeedFraction = 1.0;

            if (range < 1.0)
            {
                // Sitting on the centre: any direction is a tangent, so pick
                // one rather than dividing by nothing.
                s.Heading = Vector3D.Right;
                s.Doing = "starting a patrol";
                return s;
            }

            Vector3D outward = fromCentre / range;

            // A world-up that is not parallel to outward, so the cross
            // product is stable wherever on a planet this happens.
            Vector3D up = Vector3D.Up;
            if (Math.Abs(Vector3D.Dot(up, outward)) > 0.95) up = Vector3D.Forward;

            Vector3D tangent = Vector3D.Cross(outward, up);
            if (tangent.LengthSquared() < 0.0001) tangent = Vector3D.Right;
            tangent = Vector3D.Normalize(tangent);

            // Bias back toward the ring so the circle is held rather than
            // drifted out of.
            double error = (range - cfg.PatrolMetres) / Math.Max(1.0, cfg.PatrolMetres);
            if (error > 1.0) error = 1.0;
            if (error < -1.0) error = -1.0;

            Vector3D heading = tangent - outward * error;
            if (heading.LengthSquared() < 0.0001) heading = tangent;

            s.Heading = Vector3D.Normalize(heading);
            s.Doing = "patrolling, " + range.ToString("F0") + "m out";
            return s;
        }

        /// <summary>Whether the gunnery brain may open fire under this stance.</summary>
        public static bool MayEngage(FleetStance stance, bool wasAttacked)
        {
            if (stance == FleetStance.HoldFire) return false;
            if (stance == FleetStance.Aggressive) return true;
            return wasAttacked;
        }

        public static string OrderName(FleetOrder o)
        {
            switch (o)
            {
                case FleetOrder.Hold: return "hold";
                case FleetOrder.Move: return "move";
                case FleetOrder.Escort: return "escort";
                case FleetOrder.Patrol: return "patrol";
            }
            return "none";
        }

        public static string StanceName(FleetStance s)
        {
            switch (s)
            {
                case FleetStance.Aggressive: return "aggressive";
                case FleetStance.HoldFire: return "hold fire";
            }
            return "defensive";
        }

        /// <summary>Minutes and seconds, because "1847s left" is not an
        /// answer anybody wants at a keyboard.</summary>
        public static string Clock(double seconds)
        {
            if (double.IsPositiveInfinity(seconds)) return "yours";
            if (seconds < 0.0) seconds = 0.0;
            int total = (int)Math.Round(seconds);
            int m = total / 60, sec = total % 60;
            return m.ToString(CultureInfo.InvariantCulture) + "m " +
                   sec.ToString("00", CultureInfo.InvariantCulture) + "s";
        }

        /// <summary>Every contract a player holds, of either kind.</summary>
        public static List<FleetContract> HeldBy(List<FleetContract> all, long identityId)
        {
            var mine = new List<FleetContract>();
            if (all == null) return mine;
            for (int i = 0; i < all.Count; i++)
                if (all[i] != null && all[i].Hirer == identityId) mine.Add(all[i]);
            return mine;
        }

        /// <summary>
        /// How many of one kind they hold. The caps are separate because the
        /// things being limited are different: a charter is rationed because
        /// it is bought, and an owned grid is bounded only so the keeper has
        /// a finite amount to do each tick.
        /// </summary>
        public static int CountOf(List<FleetContract> all, long identityId, FleetSource source)
        {
            int n = 0;
            if (all == null) return 0;
            for (int i = 0; i < all.Count; i++)
            {
                var c = all[i];
                if (c != null && c.Hirer == identityId && c.Source == source) n++;
            }
            return n;
        }

        /// <summary>Find by the key the keeper actually steers on.</summary>
        public static FleetContract FindByGrid(List<FleetContract> all, long gridEntityId)
        {
            if (all == null || gridEntityId == 0L) return null;
            for (int i = 0; i < all.Count; i++)
                if (all[i] != null && all[i].GridEntityId == gridEntityId) return all[i];
            return null;
        }

        public static FleetContract Find(List<FleetContract> all, long encounterId)
        {
            if (all == null) return null;
            for (int i = 0; i < all.Count; i++)
                if (all[i] != null && all[i].EncounterId == encounterId) return all[i];
            return null;
        }

        // --------------------------------------------------------------
        //  WHAT A STANCE ACTUALLY MEANS TO A WEAPON
        //
        //  This was the missing half of the feature. /hope stance stored a
        //  value, printed it back, and nothing read it - so a ship set to
        //  hold fire kept shooting, while the manual and the workshop page
        //  both said it would not. That is the class of mistake that got
        //  this mod unlisted once, and it was sitting in a shipped build.
        //
        //  PURE ON PURPOSE. Deciding what a stance means is arithmetic over
        //  three booleans and belongs where the harness can check every
        //  combination. GameBridge does the applying, block by block, and
        //  nothing else in the mod needs to know how a turret is spelled.
        //
        //  DEFENSIVE IS NOT "GUNS OFF". A defensive ship still shoots back
        //  at somebody its faction counts as an enemy - that is what the
        //  manual says it does. What it must NOT do is start something with
        //  a neutral. So the difference between defensive and aggressive is
        //  TargetNeutrals, not Enabled.
        // --------------------------------------------------------------

        /// <summary>Who drives the weapons on a grid.</summary>
        public enum WeaponControl
        {
            /// <summary>Stand aside when a weapon framework is present.</summary>
            Auto = 0,

            /// <summary>Drive them whatever else is installed.</summary>
            Always = 1,

            /// <summary>Never touch a weapon. Vanilla behaviour.</summary>
            Never = 2
        }

        /// <summary>
        /// Read the setting, or false with the value left at Auto.
        ///
        /// A TYPO FALLS BACK TO AUTO, NOT TO NEVER. Getting this backwards
        /// would let one misspelled word in a hand-edited config silently
        /// switch a feature off for a whole server, and the only symptom
        /// would be that nothing happened.
        /// </summary>
        public static bool TryParseControl(string word, out WeaponControl control)
        {
            control = WeaponControl.Auto;
            if (string.IsNullOrEmpty(word)) return false;
            switch (word.Trim().ToLowerInvariant())
            {
                case "auto": control = WeaponControl.Auto; return true;
                case "always": case "on": control = WeaponControl.Always; return true;
                case "never": case "off": control = WeaponControl.Never; return true;
            }
            return false;
        }

        /// <summary>The names TryParseControl accepts, for help text and
        /// for a test that proves every advertised name works.</summary>
        public static string[] ControlNames()
        {
            return new[] { "auto", "always", "never" };
        }

        public static string ControlName(WeaponControl c)
        {
            switch (c)
            {
                case WeaponControl.Always: return "always";
                case WeaponControl.Never: return "never";
            }
            return "auto";
        }

        /// <summary>
        /// Should this mod drive weapons at all, given the setting and
        /// whether a framework was found?
        ///
        /// The whole decision, in one pure place, so the harness can
        /// assert every combination and GameBridge holds no policy.
        /// </summary>
        public static bool MayDriveWeapons(WeaponControl control, bool frameworkPresent)
        {
            switch (control)
            {
                case WeaponControl.Never: return false;
                case WeaponControl.Always: return true;
                default: return !frameworkPresent;
            }
        }

        /// <summary>
        /// How a stance leaves one weapon block. A plain value so the
        /// harness can assert on it without a world in the way.
        /// </summary>
        public struct WeaponPolicy
        {
            /// <summary>Whether the block may function at all. False only
            /// for hold fire, which is the one stance that means silence.</summary>
            public bool Enabled;

            /// <summary>Shoot at what the faction counts as an enemy.</summary>
            public bool TargetEnemies;

            /// <summary>Shoot at somebody who has done nothing yet. The
            /// single flag that separates aggressive from defensive.</summary>
            public bool TargetNeutrals;

            /// <summary>
            /// Whether to write the target flags at all.
            ///
            /// FALSE ONLY WHEN LETTING GO. Giving a ship back is undoing
            /// what we did, and what we did was switch the guns off - we
            /// never knew what the owner's target flags were before we
            /// arrived. Writing our idea of them on release would be a
            /// smaller version of the same mistake: imposing a preference
            /// on somebody else's ship because it was convenient.
            /// </summary>
            public bool TouchFlags;

            public WeaponPolicy(bool enabled, bool enemies, bool neutrals)
            {
                Enabled = enabled;
                TargetEnemies = enemies;
                TargetNeutrals = neutrals;
                TouchFlags = true;
            }

            public WeaponPolicy(bool enabled, bool enemies, bool neutrals, bool touchFlags)
            {
                Enabled = enabled;
                TargetEnemies = enemies;
                TargetNeutrals = neutrals;
                TouchFlags = touchFlags;
            }
        }

        /// <summary>
        /// What to leave a ship in when command ends.
        ///
        /// THIS EXISTS BECAUSE ITS ABSENCE COULD DISARM SOMEBODY FOR GOOD.
        /// Hold fire sets Enabled=false on every weapon, and Enabled is
        /// stored with the block - so it survives the contract, the save
        /// and the reload. EndContract cleared the markers and returned,
        /// and nothing anywhere switched the guns back on.
        ///
        /// The sequence that made it dangerous is the ordinary one: set
        /// hold fire to slip past something, climb into the ship to fly it
        /// yourself, and the pilot guard ends the contract the moment you
        /// sit down. You are then flying an unarmed ship, with no message,
        /// no cause a player could ever connect to the effect, and turrets
        /// that stay off across every future load.
        ///
        /// ENABLED ONLY, FLAGS UNTOUCHED. Undo the harm; invent nothing.
        ///
        /// It will also switch on a weapon the owner had parked by hand
        /// before they gave us the ship, and that is the deliberate side
        /// of the trade: a turret on that somebody wanted off is a nuisance
        /// they can see and fix, while a turret off that they expect to be
        /// on is found by being shot.
        /// </summary>
        public static WeaponPolicy ReleasePolicy()
        {
            return new WeaponPolicy(true, false, false, false);
        }

        /// <summary>Does ending this stance need weapons handed back? Only
        /// hold fire ever switched them off, so only hold fire has anything
        /// to undo.</summary>
        public static bool NeedsWeaponRelease(FleetStance stance)
        {
            return stance == FleetStance.HoldFire;
        }

        /// <summary>
        /// What a stance means for every weapon on the grid.
        ///
        /// HOLD FIRE DISABLES THE BLOCK rather than clearing its target
        /// flags. Flags alone are not silence: a turret with every flag off
        /// still fires at a missile, and vanilla drives that trigger, not
        /// us. The only reliable way to make a gun quiet is to switch it
        /// off, and "hold fire" is a promise a player relies on when they
        /// are trying to walk past something.
        /// </summary>
        /// <summary>
        /// How fast a commanded ship should be flown, given the settings
        /// and what the world allows.
        ///
        /// PURE, AND THAT IS THE POINT. The number this returns is
        /// ASSIGNED to a grid's LinearVelocity, so getting it wrong does
        /// not throw - the ship just flies at somebody else's idea of the
        /// right speed. That failure is invisible to every check except
        /// somebody noticing their ship feels wrong, which is exactly how
        /// the hardcoded 60 survived to a subscriber report.
        ///
        /// ORDER OF AUTHORITY:
        ///   1. An explicit CruiseSpeed, if a server owner set one.
        ///   2. A share of the world's own cap, when the cap is known.
        ///   3. A last-resort constant, only when the world will not say.
        ///
        /// worldCap is 0 when the environment definition could not be
        /// read. It is NOT an error - a fallback the player can still fly
        /// with is better than a stopped ship - but it is the one path
        /// that can put our number on somebody else's world, so it is the
        /// narrowest.
        /// </summary>
        public static double CruiseSpeedFor(FleetSettings settings, double worldCap)
        {
            double fallback = 60.0;

            if (settings == null)
                return worldCap > 0.0 ? Math.Min(worldCap, fallback) : fallback;

            // An owner who typed a number meant it - but never above what
            // the world physically allows, because a velocity write past
            // the cap is clamped by the engine anyway and would only make
            // the ship judder against the limit.
            if (settings.CruiseSpeed > 0.0)
                return worldCap > 0.0
                    ? Math.Min(settings.CruiseSpeed, worldCap)
                    : settings.CruiseSpeed;

            if (worldCap > 0.0)
            {
                double share = settings.CruiseSpeedFraction;
                if (share <= 0.0 || share > 1.0) share = 0.8;
                double speed = worldCap * share;

                // A very slow world must not produce a ship that cannot
                // move at all, and a very fast one must not produce a
                // fleet that outruns its own altitude hold.
                if (speed < 5.0) speed = Math.Min(worldCap, 5.0);
                return speed;
            }

            return fallback;
        }

        public static WeaponPolicy PolicyFor(FleetStance stance)
        {
            switch (stance)
            {
                case FleetStance.HoldFire:
                    return new WeaponPolicy(false, false, false);

                case FleetStance.Aggressive:
                    return new WeaponPolicy(true, true, true);

                default:
                    return new WeaponPolicy(true, true, false);
            }
        }

        /// <summary>
        /// What to tell somebody after a stance change, given how many
        /// weapons it actually reached.
        ///
        /// THE COUNT IS THE POINT. "Hold fire" on a ship with no guns and
        /// "hold fire" on a ship whose guns another mod is driving read
        /// identically unless the reply says how many blocks moved. A
        /// player trying to sneak past a station needs to know the order
        /// landed, not that it was accepted.
        /// </summary>
        public static string StanceReport(FleetStance stance, int weapons, bool standDown)
        {
            if (standDown)
                return "Stance recorded, but another mod is driving the weapons on this " +
                       "grid, so it was not applied. This mod stands aside rather than " +
                       "fighting a weapon framework for control.";

            if (weapons <= 0)
                return "Stance recorded. No weapons on this grid to apply it to.";

            string what = weapons == 1 ? "1 weapon" :
                          weapons.ToString(CultureInfo.InvariantCulture) + " weapons";

            switch (stance)
            {
                case FleetStance.HoldFire:
                    return what + " switched off. It will not fire, at anything, until " +
                           "you change the stance back.";
                case FleetStance.Aggressive:
                    return what + " set to engage enemies and neutrals.";
                default:
                    return what + " set to return fire. It will not start anything with " +
                           "a neutral.";
            }
        }

        /// <summary>
        /// The name a marker gets. Short, because it is drawn in the world
        /// next to everything else competing for the same corner of screen.
        /// </summary>
        public static string MarkerName(FleetContract c, double now)
        {
            if (c == null) return "";
            return "#" + c.EncounterId.ToString(CultureInfo.InvariantCulture) + " " +
                   OrderName(c.Order) + " " + Clock(SecondsLeft(c, now));
        }
    }
}
