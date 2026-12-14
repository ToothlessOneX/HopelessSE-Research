HopelessCal
===========

Custom astronaut animations built with serig.

Contents
--------
  HopelessCal01        STEP-1 PIPELINE PROOF, not a shipping clip. Verifies ORIENTATION, SCALE, DEFORMATION and LAYER behaviour in one short loop. HANDEDNESS: left is +X. The serig README says 'left is -X'; the built rig and the SE-space signatures both disagree (CTL-ik_hand.L rests at +0.572, LeftLightDummy at +0.151). Authoring the left hand at -X put it 0.904 m from a 0.526 m arm, so the IK extended across the chest and fell 0.377 m short. Targets below are measured to sit at ~91% of arm extension so the pose is reachable, not clamped.

Installing
----------
1. Copy this whole folder into:
       %AppData%\SpaceEngineers\Mods\
2. In the world's settings, add "HopelessCal" to the mod list.
3. Load the world.

Triggering an animation
-----------------------
Each clip is registered both as an AnimationDefinition and as an emote, so the
quickest test is the chat command:

  /hopelesscal01

Emotes are the simplest route and work in multiplayer. For animations that
should be a held *state* — a posture the game keeps you in while you sit in a
block — regenerate with the animation-controller option, which grafts new
nodes into a copy of the vanilla controller.

Notes
-----
- The astronaut mesh is untouched. These are animation-only .mwm files, which
  carry a bone table and keyframes and nothing else, so no MwmBuilder or Havok
  tooling was involved.
- Clip names inside each .mwm are "AnimStack::<SubtypeId>", which is what the
  Animations.sbc entries and any controller nodes refer to.
