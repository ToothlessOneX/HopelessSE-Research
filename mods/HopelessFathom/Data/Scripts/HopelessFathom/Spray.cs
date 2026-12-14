// SEA SPRAY -- HOW MUCH WATER THE BREAKING SEA THROWS INTO THE AIR.
//
// Owner, 2026-09-28: "FSD supercruse uses particle effects. Figure out how it does it and use that
// to create the sea foam that you keep insisting you cant make."
//
// FIRST, THE RECORD, BECAUSE THE PREMISE DESERVES A STRAIGHT ANSWER: foam WAS built and shipped
// in `b70ebf57` -- `SeaState.WhitecapFraction`, `SurfFoam` and `Foam`, wired into `PlanetWater.Tint`.
// What was recorded as not-built is the TEXTURE: "the Water Mod's technique #6 (textured, UV-mapped
// billboards) is the route; it needs a transparent material definition and is not built." That
// sentence is now refuted on both halves, and reading the mod he pointed at is what refuted it:
//
//   * the texture does NOT need a new material -- FSD's own effect draws on `Atlas_D_01`, which
//     `se_lookup_definition` puts in VANILLA `Content\Data\TransparentMaterials.sbc` at line 2882.
//     Nothing had to be authored. I had recorded a blocker without checking whether the game
//     already shipped the thing I said was missing.
//   * and the engine will ANIMATE it: a GPU `ParticleGeneration` carries `Array size`, `Array
//     offset`, `Array modulo` and `Animation frame time`, so a sprite atlas plays as a film strip.
//     A per-vertex colour blend cannot do that at any quality.
//
// > RULE: "IT NEEDS AN ASSET WE DON'T HAVE" IS A CLAIM ABOUT THE ASSET LIBRARY, AND THE ASSET
// > LIBRARY IS ON DISK. I wrote that blocker from the shape of the problem instead of looking, and
// > it stood in the record for a day as though it had been measured. One lookup retired it.
//
// WHAT THIS FILE IS. Colour tells you a patch of sea IS foam. It cannot throw anything. Spray is
// water that has LEFT the surface -- it rises, it arcs, it drifts downwind and it falls back. That
// needs particles, and particles need a rate. This file is the rate, and it is measured.
//
// THE MEASUREMENT, Deike (2022) AGU Advances, via the NOAA repository copy. The quantity that
// governs how much water is thrown up is the volume of air entrained by breaking, and the paper
// gives it BOTH ways -- against whitecap coverage and against wind:
//
//     <V_A> = 4e-3  * W^(4/3)                     (whitecap route)
//     <V_A> = 1.8e-7 * (U10 - 5)^2.5              (wind route)
//
// TWO ROUTES TO ONE NUMBER IS AN OPPORTUNITY, NOT A REDUNDANCY -- and this project already has a
// rule about two sources of truth. Here they are not a bug, because they come from the same paper
// and are meant to agree: so the gate CHECKS that they agree instead of picking one on faith.
//
// AND THE CHECK SETTLED A UNITS QUESTION I WOULD OTHERWISE HAVE GUESSED. `W` in `W^(4/3)` could be
// a percentage or a fraction and the paper's excerpt does not say. Feeding this project's own
// whitecap fit through both readings at U10 = 15 m/s:
//
//     W as a FRACTION (0.02157)  ->  2.40e-5   against the wind route's 5.69e-5   -- factor 2.4
//     W as a PERCENT   (2.157)   ->  1.11e-2   against the wind route's 5.69e-5   -- factor 196
//
// So W is a FRACTION. That is not a preference, it is the only reading under which two independent
// parameterisations land within a factor of 2.4 of each other, and a factor of 2.4 across two
// campaigns and two fitted power laws is agreement.
//
// > RULE: WHEN A PAPER LEAVES UNITS AMBIGUOUS, DON'T PICK -- FEED BOTH READINGS THROUGH A SECOND
// > RELATION AND KEEP THE ONE THAT AGREES. The answer is then measured rather than assumed, and
// > the disagreement of the loser is the evidence.
//
// THE EXPONENT IS THE FINDING, exactly as it was for whitecaps. Deike's 2.5 in wind is stated to be
// "significantly smaller than the one originally proposed by Monahan and Muircheartaigh (1980)" --
// the SAME correction, from the SAME direction, that `SeaState.WhitecapExponent` already carries
// (1.42 where the textbook cubic said 3). Two independent modern datasets both say the classical
// wind dependence is too steep. Asserted below 3 in the gate so nobody restores it.
//
// AND THE THRESHOLD IS THE PART A GAME WANTS MOST, again: (U10 - 5) means a sea below 5 m/s throws
// NOTHING. Spray arrives with the wind. A calm sea is clean, which is what makes a storm read.
//
// SPUME IS A GAP AND IS LEFT AS ONE. Droplets torn straight off a crest by strong wind are a
// separate production mechanism; the paper says its model "does not account for spume drops" and,
// critically, gives NO wind threshold for their onset. Every secondary source that offers a round
// number for it traces back to a study this project has not read. So there is no spume term here.
// Not "approximately 9 m/s", not a reasonable-looking guess -- nothing. NO DATA IS NOT A LICENCE
// TO INVENT ONE.
using System;

namespace HopelessFathom
{
    /// <summary>
    /// How much water a breaking sea throws into the air, and how long it stays there.
    /// Pure arithmetic on published fits -- no game types, so the gate can score all of it.
    /// </summary>
    public static class Spray
    {
        // ---- Deike (2022), entrained air volume, whitecap route -------------------------------

        /// <summary>Coefficient of the whitecap route, `&lt;V_A&gt; = 4e-3 W^(4/3)`.</summary>
        public const double AirFromWhitecapCoeff = 4.0e-3;

        /// <summary>
        /// Exponent of the whitecap route. Four thirds, not one: entrained air is NOT proportional
        /// to whitecap coverage, because coverage is the second moment of the breaking-crest
        /// distribution and entrained volume is the third. Using W directly would under-drive
        /// heavy seas and over-drive light ones.
        /// </summary>
        public const double AirFromWhitecapExponent = 4.0 / 3.0;

        // ---- Deike (2022), entrained air volume, wind route ------------------------------------

        /// <summary>Coefficient of the wind route, `&lt;V_A&gt; = 1.8e-7 (U10 - 5)^2.5`.</summary>
        public const double AirFromWindCoeff = 1.8e-7;

        /// <summary>
        /// Wind speed below which breaking entrains no air, m/s. Independent of, and close to,
        /// `SeaState.WhitecapThresholdMs` (4.23) -- two separate fits, two separate campaigns,
        /// both finding a threshold in the same place. That agreement is worth more than either.
        /// </summary>
        public const double AirFromWindThresholdMs = 5.0;

        /// <summary>
        /// Wind exponent, measured, and "significantly smaller" than Monahan &amp; Muircheartaigh
        /// (1980). The gate asserts it below 3 for the same reason the whitecap gate does.
        /// </summary>
        public const double AirFromWindExponent = 2.5;

        /// <summary>Entrained air volume from whitecap coverage. `W` is a FRACTION -- see the header.</summary>
        public static double AirFromWhitecap(double whitecapFraction)
        {
            if (!(whitecapFraction > 0.0)) return 0.0;
            return AirFromWhitecapCoeff * Math.Pow(whitecapFraction, AirFromWhitecapExponent);
        }

        /// <summary>Entrained air volume from wind speed, thresholded at 5 m/s.</summary>
        public static double AirFromWind(double windMs)
        {
            if (!(windMs > AirFromWindThresholdMs)) return 0.0;
            return AirFromWindCoeff * Math.Pow(windMs - AirFromWindThresholdMs, AirFromWindExponent);
        }

        /// <summary>
        /// The two routes' ratio at one wind, which is what the gate scores. 1.0 would be exact
        /// agreement; anything within a small factor is two fits agreeing. Returns 0 when both
        /// are silent (below threshold), which is itself agreement.
        /// </summary>
        public static double RouteRatio(double windMs)
        {
            double a = AirFromWhitecap(SeaState.WhitecapFraction(windMs));
            double b = AirFromWind(windMs);
            if (!(a > 0.0) || !(b > 0.0)) return 0.0;
            return b > a ? b / a : a / b;
        }

        // ---- What the renderer actually asks for ----------------------------------------------

        /// <summary>
        /// The wind at which the emission rate is normalised to 1. This is the whitecap fit's own
        /// stated ceiling, not a round number: past it the fit is being extrapolated, and this
        /// project clamps at published validity limits rather than running off the end of them
        /// (the same rule as the UNESCO freezing polynomial).
        /// </summary>
        public const double FullRateWindMs = SeaState.WhitecapMaxValidMs;

        /// <summary>
        /// Emission strength in 0..1 for a given wind, taking the WHITECAP route because that is
        /// the one wired to this project's own measured coverage, so spray and foam cannot
        /// disagree about how broken the sea is. Exactly 0 below threshold.
        /// </summary>
        public static double Rate(double windMs)
        {
            double ceiling = AirFromWhitecap(SeaState.WhitecapFraction(FullRateWindMs));
            if (!(ceiling > 0.0)) return 0.0;
            double here = AirFromWhitecap(SeaState.WhitecapFraction(windMs));
            double r = here / ceiling;
            return r < 0.0 ? 0.0 : (r > 1.0 ? 1.0 : r);
        }

        /// <summary>
        /// Emission strength at one VERTEX, which is not the same question as the open sea's.
        /// Surf throws water where there is no wind to speak of -- a swell arriving at a beach on a
        /// calm day still breaks -- so the two causes are taken as `max`, the same construction
        /// `SeaState.Foam` already uses, and for the same reason: neither may mask the other.
        /// </summary>
        public static double RateAt(double windMs, double shoaledHeightM, double depthM,
                                    double localSteepness)
        {
            // *** A COVERAGE FRACTION IS NOT A PER-POINT INTENSITY. ***
            //
            // Owner: "ocean spray doesnt need to cover the entire surface of the water. You are
            // doing too much rendering it on the entire surface. real water does not do that."
            // He is right and the arithmetic says so. `Rate(wind)` depends ONLY on wind, so it
            // returned THE SAME NUMBER AT EVERY WET VERTEX ON THE PLANET. Measured against this
            // project's own whitecap fit:
            //     wind  7.0 m/s -> whitecaps cover 0.31% of the sea, open rate 0.022
            //     wind  9.0 m/s -> 0.68% coverage,                  open rate 0.061
            //     wind 25.1 m/s -> 5.52% coverage,                  open rate 1.000
            // Past about 9 m/s that cleared SeaSpray.MinStrength everywhere, so every vertex was
            // an equally good candidate and which 24 won was arbitrary -- spray scattered over
            // the whole sea with no reason to be where it was. And at 25 m/s the fit says 5.5%
            // OF THE SURFACE is breaking while we handed 100% of it full strength.
            //
            // WHITECAPS ARE NOT A FIELD, THEY ARE EVENTS AT STEEP CRESTS. The physical criterion
            // is local steepness a*k: a wave spills when it approaches the Stokes limit. That is
            // already computed per vertex per train here (s_ampC, s_kLoc), so gating on it costs
            // a multiply and turns the fraction back into what it actually means -- HOW MUCH of
            // the surface breaks, not how hard all of it breaks.
            //
            // Surf is untouched: a swell arriving at a beach on a calm day still breaks, which is
            // why the two causes are still taken as `max` and never allowed to mask each other.
            double surf = SeaState.SurfFoam(shoaledHeightM, depthM);
            double open = Rate(windMs) * WhitecapGate(localSteepness);
            return surf > open ? surf : open;
        }

        /// <summary>Steepness at which a crest starts to spill. Below this the open-sea term is
        /// exactly 0, which is what keeps calm water dry.</summary>
        public static double WhitecapOnsetSteepness = 0.10;

        /// <summary>The Stokes limiting steepness, a*k = pi/7. A crest cannot exceed it; at it the
        /// open-sea term is at full strength.</summary>
        public const double StokesLimitSteepness = 0.4487989505;

        /// <summary>0 below onset, 1 at the Stokes limit, smooth between. A negative steepness
        /// means the caller has none to give, and then the gate is open -- so an uninstrumented
        /// caller behaves exactly as this did before.</summary>
        public static double WhitecapGate(double localSteepness)
        {
            if (localSteepness < 0.0) return 1.0;
            double lo = WhitecapOnsetSteepness;
            if (!(StokesLimitSteepness > lo)) return 1.0;
            double t = (localSteepness - lo) / (StokesLimitSteepness - lo);
            if (t <= 0.0) return 0.0;
            if (t >= 1.0) return 1.0;
            return t * t * (3.0 - 2.0 * t);     // smoothstep, so the onset is not a hard edge
        }

        // ---- Ballistics: how long a droplet is in the air --------------------------------------
        //
        // This is kinematics, not a fit -- arithmetic is allowed where inference is not. A droplet
        // leaving at speed v at 45 degrees is up for 2 v sin(45) / g and travels v^2 / g.
        //
        // IT EARNS ITS PLACE BY BEING PER-PLANET. The whole point of v3 is that Earth is one sample.
        // On a body at a third of Earth's gravity the same breaking wave throws spray THREE TIMES
        // as far and it hangs THREE TIMES as long, and that falls out of these two lines rather
        // than out of a per-planet constant somebody has to tune.

        /// <summary>Seconds a droplet launched at `launchMs` on a 45 degree arc stays airborne.</summary>
        public static double HangTimeS(double launchMs, double gravityMs2)
        {
            if (!(launchMs > 0.0) || !(gravityMs2 > 0.0)) return 0.0;
            return 2.0 * launchMs * 0.70710678118654752 / gravityMs2;
        }

        /// <summary>Metres a droplet launched at `launchMs` on a 45 degree arc travels.</summary>
        public static double ReachM(double launchMs, double gravityMs2)
        {
            if (!(launchMs > 0.0) || !(gravityMs2 > 0.0)) return 0.0;
            return launchMs * launchMs / gravityMs2;
        }

        /// <summary>
        /// How much longer spray hangs here than it would on Earth, which is what the renderer
        /// multiplies a particle definition's `Life` by. Straight from `HangTimeS`: hang time goes
        /// as 1/g at a fixed launch speed, so the factor is `g_earth / g`.
        ///
        /// **UNVERIFIED AGAINST THE ENGINE AND DEFAULTED OFF AT THE CALL SITE.** A GPU generation
        /// has its own `Gravity` property and it is NOT established here whether the engine already
        /// scales that by the world's ambient gravity. If it does, applying this too would count
        /// the same physics twice. The arithmetic is right; whether the renderer needs it is a
        /// measurement nobody has made, so it ships switched off with this note rather than
        /// switched on with a shrug.
        /// </summary>
        public const double EarthGravityMs2 = 9.81;

        public static double LifeMultiplierFor(double gravityMs2)
        {
            if (!(gravityMs2 > 0.0)) return 1.0;
            return EarthGravityMs2 / gravityMs2;
        }
    }
}
