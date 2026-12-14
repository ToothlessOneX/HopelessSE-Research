using System;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** WHAT A DEPOSIT MAY NOT DO -- AND IT IS MUCH NARROWER THAN I FIRST WROTE. ***
    ///
    /// Owner, 2026-10-08: "the rules are also built on assumptions. we can improve on the
    /// discoveries. Do not reinstate old rules that prevent us from our goals."
    ///
    /// He stopped this file being the wrong thing. The first version enforced CavesWin as a
    /// BLANKET CLEARANCE RULE -- no deposit may take more than 55% of a void, nothing may leave
    /// less than 2.5 m. I took that from v3's CarveContract and it is a good rule THERE, for the
    /// problem it was written for: two INDEPENDENT plugins composing, where Revale's additive
    /// stamps land on Caverns' carves and neither knows the other exists. Order is undefined,
    /// so the deposit has to be defensive.
    ///
    /// WE DO NOT HAVE THAT PROBLEM. Carve and fill here are one system, authored together, run
    /// in a known order. And applied blanket, the rule forbids half of what a real cave is:
    ///
    ///     SUMPS           a passage closed by water. The entire point of the water work.
    ///     BREAKDOWN CHOKES how real caves actually end -- collapse fills the passage.
    ///     SEDIMENT FILLS   silted to the roof; routine in an abandoned phreatic level.
    ///     COLUMNS          a stalactite meeting a stalagmite genuinely blocks part of a passage.
    ///
    /// A cave every metre of which is walkable is the UNREALISTIC one. Enforcing clearance
    /// everywhere would have quietly deleted the features that make a system feel surveyed
    /// rather than built, and it would have done it invisibly -- nothing would look broken, it
    /// would just all look the same.
    ///
    /// *** SO THE RULE IS CONNECTIVITY, NOT CLEARANCE. ***
    ///
    /// The real failure is not "a passage got blocked". It is "the only way in got blocked", and
    /// the reason that one is different is that it is UNRECOVERABLE: a choke deep in a system is
    /// an obstacle the player can see, dig, or go around, while a sealed entrance means the cave
    /// was never found at all and nothing indicates it was there. One is content; the other is
    /// the content not existing.
    ///
    /// Until the conduit network can answer "is this the last route through", the honest
    /// approximation is the one place where the answer is always yes: an opening to the surface.
    /// Those are rare -- mouth country is 28% of the surface and a breach needs a passage to
    /// reach it -- so protecting them costs almost nothing and protects the thing that cannot be
    /// recovered.
    ///
    /// Everything else is allowed to choke, silt up, flood and collapse.
    /// </summary>
    public static class FillGuard
    {
        /// <summary>
        /// Light above which a point counts as part of an entrance, and deposits are held back.
        /// Daylight is the signal because it IS the signature of a way out: light only reaches
        /// where the cave is open to the surface.
        /// </summary>
        /// <summary>
        /// *** THE ENTRANCE ZONE, IN LUX. ***
        /// This was `0.35f` on the old 0..1 light proxy, which was itself driven by a noise patch
        /// standing in for an entrance. Light is now real illuminance from the conduit network,
        /// so the boundary is stated in the unit the cave-life survey uses: **24 lux**, where
        /// flowering plants stop. That is a measured ecological boundary and it is as good a
        /// definition of "the entrance zone" as exists.
        /// </summary>
        public static float EntranceLuxThreshold = 24f;

        /// <summary>
        /// Clearance kept in an entrance, metres -- the gauge's on-foot target, which is the
        /// smallest thing that still counts as a way in.
        /// </summary>
        public static float EntranceClearanceM = 2.5f;

        public static long Allowed, Refused;

        /// <summary>
        /// May this deposit be placed? Almost always yes.
        ///
        /// Refuses only where the deposit would obstruct a lit opening -- a cave mouth -- and
        /// only when it is large enough to matter. Moss on the wall of an entrance is fine; a
        /// breakdown block across it is not.
        /// </summary>
        public static bool Allow(CaveParams c, int seed, CaveSampler sampler,
                                 ref Vector3 at, float size, float lux)
        {
            if (lux < EntranceLuxThreshold) { Allowed++; return true; }     // not an entrance: anything goes
            if (size < EntranceClearanceM * 0.4f) { Allowed++; return true; }  // too small to block

            // In an entrance, a large deposit is only allowed where there is room to spare.
            if (sampler != null)
            {
                float d;
                try { d = sampler.Density(ref at); } catch { Allowed++; return true; }
                float room = (d - 0.5f) / 0.5f;        // 0 at the wall, 1 mid-void
                if (room < 0.5f) { Refused++; return false; }
            }
            Allowed++;
            return true;
        }

        public static string Report()
        {
            long t = Allowed + Refused;
            return "fill guard: " + Allowed + " placed, " + Refused + " refused at entrances"
                 + (t > 0 ? " (" + (100.0 * Refused / t).ToString("0.00") + "%)" : "")
                 + "; chokes, sumps and sediment are ALLOWED everywhere else";
        }
    }
}
