using System;
using System.Collections.Generic;
using VRageMath;

namespace HopelessEncounters
{
    // ==================================================================
    //  NPC GUNNERY
    //
    //  WHY THIS FILE EXISTS AT ALL
    //
    //  Space Engineers gives a modder a bot that walks and a bot that
    //  lunges. It does not give a modder a bot that shoots. Keen's own
    //  handheld weapon code is driven by the LOCAL CONTROLLER - the
    //  player holding the mouse - and a spawned NPC has no controller,
    //  so the ordinary path is simply not connected to anything. The
    //  wolf behaviour tree's "Attack" verb is a claw swipe. That is the
    //  whole vanilla arsenal.
    //
    //  Every mod that has solved this has solved it the same way, and
    //  this build follows the one that has been in the field longest
    //  (AiEnabled, jturp, workshop 2596208372, read before writing a
    //  line of this):
    //
    //    1. EQUIP a real weapon, so the character HOLDS something and
    //       the muzzle, the sounds, the animations and the ammo counts
    //       are all the game's own.
    //    2. Do NOT ask the gun to fire. Drive the shot yourself.
    //
    //  Step 2 is the part people find surprising, so it is worth being
    //  plain about it: the bullets are ours. We pick the moment, the
    //  direction and the spread; we trace the line; we apply the damage
    //  the game's own ammo definition specifies. What the player sees,
    //  hears and takes is vanilla. What decides it is this file.
    //
    //  WHAT LIVES HERE AND WHAT DOES NOT
    //
    //  This file is PURE. It holds the arithmetic - who carries what,
    //  how often they pull the trigger, how badly they miss, when they
    //  run dry, when they stop. It never touches a game type, so every
    //  line of it is exercised by GunTest before it ever reaches a
    //  world. GameBridge holds the half that needs the game: equipping,
    //  raycasting, damage, tracers.
    //
    //  ON NPCs THAT SHOOT STRAIGHT
    //
    //  A hitscan NPC with no spread is not a challenge, it is a bug
    //  report. Accuracy here degrades with range, with movement, and
    //  with the role - a shop guard is not a soldier and should not
    //  shoot like one - and every role has a burst pattern with real
    //  pauses in it, because continuous fire from a rifle reads as a
    //  turret and turrets are not frightening.
    // ==================================================================

    /// <summary>What a role carries, and how it uses it.</summary>
    public class GunProfile
    {
        /// <summary>Profile name, matching the behaviour profile it serves.</summary>
        public string Name = "";

        /// <summary>
        /// PhysicalGunObject subtypes, best first. The bridge takes the
        /// first one the world actually defines, so a world that has
        /// removed a weapon degrades to the next rather than to nothing.
        /// </summary>
        public string[] Weapons = new string[0];

        /// <summary>Magazines handed out at spawn. Not infinite on purpose.</summary>
        public int Magazines = 2;

        /// <summary>Metres beyond which this role does not open fire.</summary>
        public double MaxRange = 220.0;

        /// <summary>
        /// Metres at which accuracy is at its best. Closer than this is no
        /// better; a rifle does not become a laser at ten metres, and a
        /// role that cannot miss at knife range is unfair rather than hard.
        /// </summary>
        public double SweetSpot = 25.0;

        /// <summary>
        /// Radians of spread at the sweet spot. 0.01 is roughly a 25 cm
        /// group at 25 m - good shooting, not perfect shooting.
        /// </summary>
        public double BaseSpread = 0.020;

        /// <summary>
        /// Extra radians of spread per 100 m past the sweet spot. This is
        /// what makes distance actually protect a player.
        /// </summary>
        public double SpreadPerHundredMetres = 0.020;

        /// <summary>Multiplier on spread while the shooter is moving.</summary>
        public double MovingSpreadFactor = 2.0;

        /// <summary>Rounds in a burst before the pause.</summary>
        public int BurstRounds = 4;

        /// <summary>Seconds between rounds inside a burst.</summary>
        public double RoundInterval = 0.12;

        /// <summary>Seconds of pause between bursts.</summary>
        public double BurstPause = 1.1;

        /// <summary>Seconds to put a fresh magazine in.</summary>
        public double ReloadSeconds = 2.6;

        /// <summary>
        /// Seconds after losing sight of a target before the shooter gives
        /// up on it. Zero would mean an NPC forgets you the instant you
        /// step behind a pillar, which is not a fight, it is a hiding game.
        /// </summary>
        public double MemorySeconds = 6.0;

        /// <summary>
        /// Multiplier on the damage the ammo definition specifies. Below 1
        /// for roles that are meant to be survivable.
        /// </summary>
        public double DamageFactor = 1.0;

        public GunProfile() { }
    }

    /// <summary>
    /// One shooter's live state. Owned by the caller and carried between
    /// ticks; this file never keeps a static of it, because two encounters
    /// firing at once must not share a trigger.
    /// </summary>
    public class GunState
    {
        /// <summary>The weapon actually equipped, or empty for none.</summary>
        public string Weapon = "";

        /// <summary>Rounds left in the magazine, as the game reports them.</summary>
        public int Ammo;

        /// <summary>Magazines left in the pack.</summary>
        public int Magazines;

        /// <summary>Rounds fired so far in this burst.</summary>
        public int BurstFired;

        /// <summary>Game seconds at which the next round may leave.</summary>
        public double NextShotAt;

        /// <summary>Game seconds at which a reload finishes. 0 for none.</summary>
        public double ReloadDoneAt;

        /// <summary>Entity id of what is being shot at, or 0.</summary>
        public long TargetId;

        /// <summary>Game seconds the target was last actually seen.</summary>
        public double TargetSeenAt;

        /// <summary>Total rounds this shooter has fired, for /hope staff.</summary>
        public int RoundsFired;

        public GunState() { }
    }

    /// <summary>What the shooter can see this tick.</summary>
    public class GunSense
    {
        /// <summary>Entity id of the best candidate, or 0 for nobody.</summary>
        public long TargetId;

        /// <summary>Metres to it.</summary>
        public double Range = double.MaxValue;

        /// <summary>Unit vector from muzzle to target.</summary>
        public Vector3D ToTarget;

        /// <summary>Nothing solid in the way.</summary>
        public bool HasLineOfSight;

        /// <summary>The shooter is walking, which spoils its aim.</summary>
        public bool Moving;

        /// <summary>Game seconds now.</summary>
        public double Now;

        /// <summary>A 0..1 roll, supplied so this file stays deterministic.</summary>
        public double Roll;

        public GunSense() { }
    }

    /// <summary>What to do about it.</summary>
    public class GunOrder
    {
        /// <summary>Point the character's aim here regardless of firing.</summary>
        public bool Aim;

        /// <summary>Send a round this tick.</summary>
        public bool Fire;

        /// <summary>Start a reload this tick.</summary>
        public bool Reload;

        /// <summary>
        /// Radians of spread to apply to this shot. The bridge turns it
        /// into an actual deflection; the angle is decided here so the
        /// harness can check it.
        /// </summary>
        public double SpreadRadians;

        /// <summary>Multiplier on the ammo's own damage.</summary>
        public double DamageFactor = 1.0;

        /// <summary>Plain words, for /hope staff and the log.</summary>
        public string Reason = "";

        public GunOrder() { }
    }

    public static class NpcGun
    {
        // ---- profiles ------------------------------------------------
        //
        // Weapon subtypes are vanilla PhysicalGunObject names. They are
        // listed best-first and the bridge falls through the list, so a
        // world with a weapon mod removing one still arms its guards.
        //
        // AutomaticRifleItem            - the basic MR-20
        // PreciseAutomaticRifleItem     - MR-8P, the marksman one
        // RapidFireAutomaticRifleItem   - MR-50A, the sprayer
        // UltimateAutomaticRifleItem    - MR-30E, elite
        // SemiAutoPistolItem            - S-10
        // FullAutoPistolItem            - S-20A
        // ElitePistolItem               - S-10E

        private static readonly Dictionary<string, GunProfile> _profiles = Build();

        private static Dictionary<string, GunProfile> Build()
        {
            var d = new Dictionary<string, GunProfile>(StringComparer.OrdinalIgnoreCase);

            // A shop guard. Armed so that robbing the place has a cost,
            // deliberately mediocre so that it is not a death sentence.
            d["guard"] = new GunProfile
            {
                Name = "guard",
                Weapons = new[] { "SemiAutoPistolItem", "FullAutoPistolItem", "AutomaticRifleItem" },
                Magazines = 2,
                MaxRange = 90.0,
                SweetSpot = 15.0,
                BaseSpread = 0.035,
                SpreadPerHundredMetres = 0.060,
                BurstRounds = 3,
                RoundInterval = 0.22,
                BurstPause = 1.6,
                ReloadSeconds = 3.0,
                MemorySeconds = 5.0,
                DamageFactor = 0.75
            };

            // Actual infantry. This is the profile that should worry you.
            d["soldier"] = new GunProfile
            {
                Name = "soldier",
                Weapons = new[] { "PreciseAutomaticRifleItem", "AutomaticRifleItem", "RapidFireAutomaticRifleItem" },
                Magazines = 4,
                MaxRange = 260.0,
                SweetSpot = 40.0,
                BaseSpread = 0.014,
                SpreadPerHundredMetres = 0.018,
                BurstRounds = 5,
                RoundInterval = 0.11,
                BurstPause = 0.9,
                ReloadSeconds = 2.4,
                MemorySeconds = 9.0,
                DamageFactor = 1.0
            };

            // Paid by the job, so equipped better and less careful with it.
            d["mercenary"] = new GunProfile
            {
                Name = "mercenary",
                Weapons = new[] { "RapidFireAutomaticRifleItem", "UltimateAutomaticRifleItem", "AutomaticRifleItem" },
                Magazines = 4,
                MaxRange = 200.0,
                SweetSpot = 30.0,
                BaseSpread = 0.022,
                SpreadPerHundredMetres = 0.030,
                BurstRounds = 8,
                RoundInterval = 0.07,
                BurstPause = 1.4,
                ReloadSeconds = 2.8,
                MemorySeconds = 8.0,
                DamageFactor = 0.9
            };

            // A pilot who has been dragged out of the seat. Has a sidearm
            // and is not pleased about needing it.
            d["pilot"] = new GunProfile
            {
                Name = "pilot",
                Weapons = new[] { "SemiAutoPistolItem", "ElitePistolItem" },
                Magazines = 1,
                MaxRange = 60.0,
                SweetSpot = 12.0,
                BaseSpread = 0.050,
                SpreadPerHundredMetres = 0.090,
                BurstRounds = 2,
                RoundInterval = 0.30,
                BurstPause = 2.0,
                ReloadSeconds = 3.4,
                MemorySeconds = 4.0,
                DamageFactor = 0.6
            };

            // The syndicate's man. Draws late, shoots close, runs early.
            d["dealer"] = new GunProfile
            {
                Name = "dealer",
                Weapons = new[] { "FullAutoPistolItem", "ElitePistolItem", "SemiAutoPistolItem" },
                Magazines = 2,
                MaxRange = 70.0,
                SweetSpot = 12.0,
                BaseSpread = 0.045,
                SpreadPerHundredMetres = 0.080,
                BurstRounds = 4,
                RoundInterval = 0.10,
                BurstPause = 1.8,
                ReloadSeconds = 3.2,
                MemorySeconds = 5.0,
                DamageFactor = 0.7
            };

            return d;
        }

        /// <summary>
        /// The gun profile for a behaviour profile name, or null when that
        /// role does not carry a weapon.
        ///
        /// Null is the RIGHT answer here and not a failure. Most people in
        /// this mod are dockhands and shopkeepers; arming them by accident
        /// would turn every station into a firefight, which is the exact
        /// failure mode that makes encounter mods unplayable.
        /// </summary>
        public static GunProfile For(string behaviourProfile)
        {
            if (string.IsNullOrEmpty(behaviourProfile)) return null;

            GunProfile p;
            return _profiles.TryGetValue(behaviourProfile, out p) ? p : null;
        }

        /// <summary>Whether a behaviour profile carries a gun at all.</summary>
        public static bool IsArmed(string behaviourProfile)
        {
            return For(behaviourProfile) != null;
        }

        /// <summary>Every armed profile name, for the docs and /hope staff.</summary>
        public static List<string> Names()
        {
            var names = new List<string>(_profiles.Keys);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        /// <summary>
        /// The spread this shot should carry, in radians.
        ///
        /// Separate from Decide so the harness can pin the curve directly:
        /// a number buried inside a decision is a number nobody checks.
        /// </summary>
        public static double SpreadFor(GunProfile p, double range, bool moving)
        {
            if (p == null) return 0.1;
            if (double.IsNaN(range) || range < 0.0) range = 0.0;

            double over = range - p.SweetSpot;
            if (over < 0.0) over = 0.0;

            double spread = p.BaseSpread + (over / 100.0) * p.SpreadPerHundredMetres;
            if (moving) spread *= p.MovingSpreadFactor;

            // A cone wider than about 11 degrees is not aiming, it is
            // gesturing, and it produces the comedy of an NPC emptying a
            // magazine into the sky. Cap it.
            if (spread > 0.20) spread = 0.20;
            if (spread < 0.0) spread = 0.0;
            return spread;
        }

        /// <summary>
        /// Whether this shooter still counts as holding its target, given
        /// how long it has been since it actually saw it.
        /// </summary>
        public static bool StillHolding(GunProfile p, GunState s, double now)
        {
            if (p == null || s == null || s.TargetId == 0L) return false;
            double age = now - s.TargetSeenAt;
            if (double.IsNaN(age) || age < 0.0) age = 0.0;
            return age <= p.MemorySeconds;
        }

        /// <summary>
        /// The trigger.
        ///
        /// Ordered by what STOPS a shot, hardest stop first, because the
        /// ordering is the logic: a reloading shooter does not fire even
        /// with a perfect target, and an empty one does not fire even
        /// mid-burst. Getting that order wrong is how you get an NPC that
        /// fires while reloading, which looks like nothing and is a
        /// gameplay lie.
        /// </summary>
        public static GunOrder Decide(GunProfile p, GunState s, GunSense sense)
        {
            var o = new GunOrder();

            // Guard before dereferencing anything. Behaviour.Decide shipped
            // with this exact bug in its first draft - a read one line above
            // the null check - and the harness caught it. Same shape, same
            // cost if it throws: this runs inside a keeper tick that owns
            // every NPC in the world.
            if (p == null || s == null) return o;
            o.DamageFactor = p.DamageFactor;

            if (sense == null) return o;

            double now = sense.Now;
            if (double.IsNaN(now) || now < 0.0) now = 0.0;

            double range = sense.Range;
            if (double.IsNaN(range) || range < 0.0) range = double.MaxValue;

            // ---- 1. Reloading. Nothing else matters until it finishes.
            if (s.ReloadDoneAt > 0.0)
            {
                if (now < s.ReloadDoneAt)
                {
                    o.Reason = "reloading";
                    return o;
                }

                // Finished. Take a magazine off the pack. Ammo itself is
                // read back from the game by the bridge - this file does
                // not get to invent rounds.
                s.ReloadDoneAt = 0.0;
                if (s.Magazines > 0) s.Magazines--;
                s.BurstFired = 0;
                s.NextShotAt = now + 0.2;
            }

            // ---- 2. No weapon.
            if (string.IsNullOrEmpty(s.Weapon))
            {
                o.Reason = "unarmed";
                return o;
            }

            // ---- 3. Dry. Reload if there is anything to reload with.
            if (s.Ammo <= 0)
            {
                if (s.Magazines > 0)
                {
                    s.ReloadDoneAt = now + p.ReloadSeconds;
                    o.Reload = true;
                    o.Reason = "reloading";
                    return o;
                }

                o.Reason = "out of ammunition";
                return o;
            }

            // ---- 4. Nothing to shoot at.
            if (sense.TargetId == 0L)
            {
                // Losing the target ends the burst, so the next contact
                // opens with a fresh one rather than the tail of the last.
                s.BurstFired = 0;
                o.Reason = "no target";
                return o;
            }

            // Aim happens from here on even when the shot does not, which
            // is what makes a guard TRACK you across a room rather than
            // stare through you until the instant it decides to fire.
            o.Aim = true;

            // ---- 5. Out of range.
            if (range > p.MaxRange)
            {
                s.BurstFired = 0;
                o.Reason = "target out of range";
                return o;
            }

            // ---- 6. No line of sight. Remember the target, do not fire
            // through the wall. StillHolding decides how long the memory
            // lasts; the caller is what puts TargetSeenAt in.
            if (!sense.HasLineOfSight)
            {
                o.Reason = StillHolding(p, s, now)
                         ? "target behind cover"
                         : "target lost";
                return o;
            }

            s.TargetId = sense.TargetId;
            s.TargetSeenAt = now;

            // ---- 7. Burst pacing.
            if (s.BurstFired >= p.BurstRounds)
            {
                s.BurstFired = 0;
                s.NextShotAt = now + p.BurstPause;
                o.Reason = "between bursts";
                return o;
            }

            if (now < s.NextShotAt)
            {
                o.Reason = "cycling";
                return o;
            }

            // ---- 8. Fire.
            o.Fire = true;
            o.SpreadRadians = SpreadFor(p, range, sense.Moving);
            o.Reason = "firing";

            s.BurstFired++;
            s.RoundsFired++;
            s.NextShotAt = now + p.RoundInterval;

            return o;
        }

        /// <summary>
        /// Turn a spread angle and a 0..1 roll into an actual aim point.
        ///
        /// The deflection is applied PERPENDICULAR to the line of fire and
        /// scaled by the distance, which is what makes the same angle mean
        /// a tight group up close and a loose one far away. Doing it as a
        /// fixed metre offset instead - the obvious shortcut - gives you an
        /// NPC that is equally inaccurate at 5 m and 200 m, and that reads
        /// as broken in both directions at once.
        /// </summary>
        public static Vector3D Deflect(Vector3D from, Vector3D at,
                                       double spreadRadians, double rollA, double rollB)
        {
            Vector3D line = at - from;
            double distance = line.Length();
            if (distance < 0.001 || !line.IsValid()) return at;
            if (double.IsNaN(spreadRadians) || spreadRadians <= 0.0) return at;

            Vector3D dir = line / distance;

            Vector3D perp = Vector3D.CalculatePerpendicularVector(dir);
            if (!perp.IsValid() || perp.LengthSquared() < 0.0001) return at;
            perp = Vector3D.Normalize(perp);

            Vector3D side = Vector3D.Cross(dir, perp);
            if (!side.IsValid() || side.LengthSquared() < 0.0001) return at;
            side = Vector3D.Normalize(side);

            if (double.IsNaN(rollA)) rollA = 0.5;
            if (double.IsNaN(rollB)) rollB = 0.5;

            // rollA picks how far out in the cone, rollB picks which way
            // round. Square-rooting the radius keeps the scatter even
            // across the disc instead of clustering it at the centre.
            double radius = Math.Sqrt(Math.Max(0.0, Math.Min(1.0, rollA)));
            double angle = Math.Max(0.0, Math.Min(1.0, rollB)) * Math.PI * 2.0;

            double offset = Math.Tan(spreadRadians) * distance * radius;

            Vector3D aim = at
                         + perp * (offset * Math.Cos(angle))
                         + side * (offset * Math.Sin(angle));

            return aim.IsValid() ? aim : at;
        }

        /// <summary>
        /// Score a candidate target. Higher wins.
        ///
        /// Closer is better, hurt-us-recently is much better, and anything
        /// beyond the profile's range scores zero so it is never chosen.
        /// A shooter that picks the furthest player because it saw them
        /// first is a shooter that ignores the person shooting it.
        /// </summary>
        public static double ScoreTarget(GunProfile p, double range,
                                         bool hasLineOfSight, bool attackedUs)
        {
            if (p == null) return 0.0;
            if (double.IsNaN(range) || range < 0.0) return 0.0;
            if (range > p.MaxRange) return 0.0;

            double score = 1.0 - (range / p.MaxRange);   // 0..1, nearer higher
            if (score < 0.0) score = 0.0;

            if (hasLineOfSight) score += 1.0;
            if (attackedUs) score += 2.0;

            return score;
        }

        /// <summary>
        /// Pick the best of several candidates. Returns the index, or -1.
        /// Ties go to the earlier entry, so the result is stable across
        /// ticks and an NPC does not flicker between two identical targets.
        /// </summary>
        public static int PickTarget(GunProfile p, IList<double> ranges,
                                     IList<bool> lineOfSight, IList<bool> attackedUs)
        {
            if (p == null || ranges == null || ranges.Count == 0) return -1;

            int best = -1;
            double bestScore = 0.0;

            for (int i = 0; i < ranges.Count; i++)
            {
                bool los = lineOfSight != null && i < lineOfSight.Count && lineOfSight[i];
                bool hit = attackedUs != null && i < attackedUs.Count && attackedUs[i];

                double score = ScoreTarget(p, ranges[i], los, hit);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }

            return best;
        }
    }
}
