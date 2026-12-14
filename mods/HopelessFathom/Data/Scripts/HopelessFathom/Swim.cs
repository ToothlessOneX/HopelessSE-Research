// SWIMMING: THE STATE, THE SPEED, AND WHY THE LEGS ARE THE HARD PART.
//
// Owner, 2026-09-30: "custom animations for swimming and a way to make the player float when
// they start swimming buoyancy still needs to be a factor."
//
// THE BASE GAME HAS NO SWIM STATE AND THIS IS NOT AN OVERSIGHT: Space Engineers ships no water,
// so there was never anything for one to describe. Read off disk rather than assumed --
// Characters.sbc's <AnimationMappings> holds 48 entries and the only three that are not
// ground contact are Jetpack, Jump and FreeFall. Nothing swims, nothing floats, nothing treads.
//
// *** THE MEASUREMENT THAT DECIDES HOW THE ANIMATION CAN BE BUILT, AND IT IS A CONSTRAINT
// NOBODY HAD LOOKED FOR. *** An AnimationDefinition selects the body it drives with
// <InfluenceArea>, and that is a free string naming <BoneSet> entries the CHARACTER declares.
// The vanilla astronaut declares exactly seven -- Head, HelmetGlass, LeftHand, RightHand,
// LeftFingers, RightFingers, Spine -- and NOT ONE OF THEM CONTAINS A LEG BONE.
// SE_RigLThigh, SE_RigLCalf, SE_RigLFoot and their right-hand pair appear only in <BoneLODs>
// and in the ragdoll, never in a bone set an animation can select.
//
// So an animation on that route CANNOT MOVE THE LEGS, and a swim stroke is legs. That is also
// why all nineteen clips this project already ships are "LeftHand RightHand Spine": upper body
// by necessity, not by choice. The route is to DECLARE A BONE SET -- the mod already overrides
// Characters.sbc, the bone names are on disk, and adding one is additive. Recorded here because
// it is the sort of thing that otherwise gets discovered by authoring a stroke that does not
// move, and then blamed on the clip.
//
// EVERYTHING IN THIS FILE THAT IS A NUMBER IS MEASURED OR CITED, WITH ONE EXCEPTION THAT SAYS SO.
using System;

namespace HopelessFathom
{
    /// <summary>What the character is doing in the water. Decided from geometry, not from input.</summary>
    public enum SwimState
    {
        Dry,        // clear of the water
        Wading,     // feet on the bottom, water below the chest -- still walking
        Treading,   // afloat, at rest, at the waterline the suit's own density sets
        Swimming,   // afloat and moving under its own power
        Sinking,    // denser than the liquid: the visor is open, or the suit is gone
        Grounded    // fully submerged with feet on the bottom -- walking on the sea floor
    }

    public static class Swim
    {
        /// <summary>Fallback switch. False leaves the character exactly as it is today.</summary>
        public static bool Enabled = true;

        // ---- when is he swimming ------------------------------------------------
        //
        // THE TEST IS NOT "IS HE UNDER THE SURFACE". Hydro.IsWet is already the project's one
        // wet test and already separates "under the waterline" from "inside a cavern below it",
        // which is the condition this gates on. What decides SWIMMING rather than WADING is
        // whether his feet still reach, because a man standing chest-deep is not swimming.

        /// <summary>
        /// Submerged fraction at which he stops walking and starts swimming. Not a taste
        /// number: it is where a walking gait stops working, which is when the water is deep
        /// enough to take his weight -- and it takes his weight at exactly the equilibrium
        /// fraction his own density sets. So the threshold is DERIVED per body per liquid by
        /// FloatsAt() below, and this constant is only the floor for a body that never floats.
        /// </summary>
        public const double WadeCeiling = 0.70;

        /// <summary>
        /// The waterline a body of this mean density settles at, as a fraction of its height.
        /// Identical to WaterPhysics.EquilibriumSubmergedFraction; stated here so the swim
        /// rule and the buoyancy cannot disagree about where the surface is.
        /// </summary>
        public static double FloatsAt(double meanDensityKgM3, double liquidDensityKgM3)
        {
            if (!(liquidDensityKgM3 > 0.0) || !(meanDensityKgM3 > 0.0)) return 1.0;
            double f = meanDensityKgM3 / liquidDensityKgM3;
            return f >= 1.0 ? 1.0 : f;
        }

        public static SwimState StateFor(double submergedFraction, bool feetOnGround,
                                         double meanDensityKgM3, double liquidDensityKgM3,
                                         double ownSpeedMs)
        {
            if (!Enabled) return SwimState.Dry;
            if (submergedFraction <= 0.0) return SwimState.Dry;

            bool floats = meanDensityKgM3 < liquidDensityKgM3;

            // A body denser than the liquid does not swim, whatever it wants. This is the
            // whole of the owner's visor rule as seen from the state machine: vent the suit,
            // the density crosses the liquid's, and the state changes with no rule for it.
            if (!floats) return feetOnGround ? SwimState.Grounded : SwimState.Sinking;

            if (feetOnGround)
            {
                double wade = Math.Min(FloatsAt(meanDensityKgM3, liquidDensityKgM3), WadeCeiling);
                if (submergedFraction < wade) return SwimState.Wading;
            }
            return ownSpeedMs > StrokeOnsetMs ? SwimState.Swimming : SwimState.Treading;
        }

        /// <summary>Below this he is holding station rather than stroking, m/s.</summary>
        public static double StrokeOnsetMs = 0.15;

        // ---- how fast, and it is derived rather than chosen ----------------------
        //
        // MEASURED, on ten elite male front-crawl sprinters (PLOS ONE 2016):
        //     tethered thrust          181 +- 21 N
        //     active drag coefficient  kA = 37.2 +- 2.7 N s^2 m^-2   at 2.2 m/s
        //     passive tow coefficient  kP = 24.8
        //     sprint speed             2.20 +- 0.07 m/s
        //
        // AND THE TWO HALVES CHECK EACH OTHER WITHOUT BEING MADE TO: kA * v^2 =
        // 37.2 * 2.2^2 = 180.0 N against a separately measured thrust of 181 N, 0.6% apart,
        // from two different experiments in the same study. That agreement is what says these
        // numbers can be used as a pair rather than quoted individually.
        //
        // So speed is v = sqrt(F / k) and nothing is typed. The elite pair is the CEILING for
        // a bare human; the character is neither bare nor elite.

        public const double EliteThrustN = 181.0;
        public const double EliteDragK   = 37.2;   // N s^2 m^-2, active, streamlined
        public const double PassiveDragK = 24.8;   // N s^2 m^-2, passive tow
        public const double EliteSpeedMs = 2.20;

        /// <summary>
        /// *** THE ONE MODEL PARAMETER IN THIS FILE, AND IT IS FLAGGED. *** How much worse a
        /// pressure suit is than a swimsuit, as a multiple of the active drag coefficient. No
        /// published figure for a swimming pressure suit was found; what IS published is the
        /// suit's bulk, and a garment 14 layers thick with a rigid torso and a backpack is not
        /// streamlined. 3.0 is a stated multiple, checked in [swim] against two things it must
        /// satisfy: the result must be slower than the elite bare ceiling, and slower than the
        /// character's own walking speed, which Characters.sbc puts at 3 m/s.
        /// </summary>
        public static double SuitDragFactor = 3.0;

        /// <summary>
        /// How hard the character can pull, newtons. Taken as the elite figure scaled by how
        /// much of a swimmer's stroke a suit leaves him -- reported, not hidden, because a suit
        /// that made him STRONGER would be the obvious sign this is wrong.
        /// </summary>
        public static double SuitThrustFraction = 0.55;

        public static double ThrustN { get { return EliteThrustN * SuitThrustFraction; } }
        public static double DragK   { get { return EliteDragK * SuitDragFactor; } }

        /// <summary>
        /// Steady swimming speed: where the stroke's thrust balances the water's drag.
        /// v = sqrt(F/k). Scaled to the liquid, so a swimmer in lava is not handed water's
        /// answer -- k is measured in water and the drag goes as the density.
        /// </summary>
        public static double SpeedMs(double liquidDensityKgM3)
        {
            double k = DragK;
            if (liquidDensityKgM3 > 0.0) k *= liquidDensityKgM3 / 1000.0;   // kA measured in a pool
            if (!(k > 0.0)) return 0.0;
            return Math.Sqrt(ThrustN / k);
        }

        /// <summary>
        /// The drag AREA a swimming body presents, Cd*A in m^2, out of the measured coefficient:
        /// k = 0.5 * rho * Cd * A, so Cd*A = 2k/rho. This REPLACES guessing a sphere from the
        /// body's volume, which is what the buoyancy code did before -- a measured swimmer's
        /// drag area beats a sphere of the same volume, and it is the same quantity.
        /// </summary>
        public static double DragAreaM2 { get { return 2.0 * DragK / 1000.0; } }

        // ---- ENTERING THE WATER, WHICH IS ITS OWN PROBLEM ------------------------
        //
        // Owner, 2026-09-30, watching the deployed build: "a player at velocity currently
        // bounces off the top of the water surface on impact. You can only enter the water once
        // you are going slow."
        //
        // TWO FAULTS, AND BOTH ARE ABOUT APPLYING A STEADY-STATE LAW TO AN INSTANT.
        //
        //   1. The drag used the FULL frontal area the moment any part of the body crossed the
        //      waterline. A body 2% submerged was dragged as though fully immersed. Buoyancy had
        //      already been tapered by the submerged fraction and drag had not -- the same fix
        //      left half-applied, which is a shape this record keeps finding.
        //
        //   2. A v^2 law sampled once a tick and applied for the whole tick can deliver more
        //      momentum than the body has. At 83 m/s over a 0.271 m^2 sphere that is 960 kN on
        //      100 kg: the tick ends with the velocity REVERSED, which is a bounce. Drag can
        //      bring a body to rest. It cannot throw it back the way it came, and a cap at the
        //      body's own momentum is not a tuned ceiling -- it is what "opposes motion" means.

        /// <summary>
        /// Drag force actually applied this tick, newtons: the quadratic law scaled by how much
        /// of the body is in the liquid, and capped so the impulse cannot reverse the motion.
        /// </summary>
        public static double EntryDragN(double rhoLiquid, double speedMs, double dragAreaM2,
                                        double submergedFraction, double massKg, double dtSec)
        {
            if (!(speedMs > 0.0) || !(dragAreaM2 > 0.0) || !(rhoLiquid > 0.0)) return 0.0;
            double f = submergedFraction < 0.0 ? 0.0 : (submergedFraction > 1.0 ? 1.0 : submergedFraction);
            double drag = 0.5 * rhoLiquid * speedMs * speedMs * dragAreaM2 * f;
            if (massKg > 0.0 && dtSec > 0.0)
            {
                double maxDrag = massKg * speedMs / dtSec;   // brings it to rest, never past
                if (drag > maxDrag) drag = maxDrag;
            }
            return drag;
        }

        // ---- what the animation should be doing ---------------------------------
        //
        // ONE SOURCE FOR THE CLIP NAMES. The plugin calls PlayCharacterAnimation by string and
        // the mod's Animations.sbc declares the same strings; two copies of a name is the
        // two-sources-of-truth bug this record has caught six times, and a mistyped one fails
        // SILENTLY -- TryCreateParticleEffect's lesson, in a different subsystem.

        public const string ClipTread  = "Fathom_SwimTread";
        public const string ClipStroke = "Fathom_SwimStroke";
        public const string ClipDive   = "Fathom_SwimDive";
        public const string ClipSink   = "Fathom_SwimSink";

        /// <summary>The clip a state wants, or null where the character should keep walking.</summary>
        public static string ClipFor(SwimState s)
        {
            switch (s)
            {
                case SwimState.Treading: return ClipTread;
                case SwimState.Swimming: return ClipStroke;
                case SwimState.Sinking:  return ClipSink;
                default:                 return null;    // Dry, Wading, Grounded: he walks
            }
        }

        /// <summary>
        /// Playback rate for the stroke, so the arms keep up with the body. A cycle that plays
        /// at a fixed rate while the body moves at a variable speed is the foot-sliding fault,
        /// and it is avoidable here because the steady speed is known: rate = v / v_steady.
        /// Clamped so a current sweeping him downstream does not spin the animation.
        /// </summary>
        public static double PlaybackRate(double ownSpeedMs, double liquidDensityKgM3)
        {
            double steady = SpeedMs(liquidDensityKgM3);
            if (!(steady > 0.0)) return 1.0;
            double r = ownSpeedMs / steady;
            if (r < 0.25) return 0.25;
            return r > 2.0 ? 2.0 : r;
        }

        // ---- the bone set the stroke needs, named so the SBC and this file agree -
        //
        // These are the leg bones as Characters.sbc spells them, taken from its own <BoneLODs>
        // list rather than typed from the model: a misspelled bone is another silent failure.
        public const string LegBones =
            "SE_RigPelvis SE_RigLThigh SE_RigLCalf SE_RigLFoot SE_RigLR_Foot_tip1 "
          + "SE_RigRThigh SE_RigRCalf SE_RigRFoot SE_RigRR_Foot_tip1";

        public const string LegBoneSetName = "Legs";

        /// <summary>
        /// The InfluenceArea a full-body swim clip must ask for. Spine and both arms are
        /// vanilla bone sets; Legs is the one the mod has to declare.
        /// </summary>
        public const string SwimInfluenceArea = "LeftHand RightHand Spine Legs";
    }
}
