# Building the character animation controller

The compiled animation files are in `Models\Characters\Animations\Hopeless`. When re-exporting a
clip, build its `.mwm` beside the matching `.fbx` in that folder. The stock sidecars use
`RescaleFactor 0.01` and `RotationY 180`.

The checked-in patch recipes now use paths to those compiled files. Rebuild the controller from
the current game SDK by applying both patches in order, then run the swim-state guard:

```powershell
python tools/mkcontroller.py build `
  --base "<SDK>\AnimationControllers\AC_Astronaut.sbc" `
  --subtype Hopeless_Astronaut `
  --patch movement-patch.json `
  --patch swim-patch-v2.json `
  --out Data\AnimationControllers\AC_Hopeless.sbc

python tools/protect_swim_states.py `
  Data\AnimationControllers\AC_Hopeless.sbc `
  Data\AnimationControllers\AC_Hopeless.sbc
```

The first patch adds the movement states. The second adds `SwimIdle` and `Swim` plus the named
`swim_start`, `swim_move`, `swim_hold`, and `swim_stop` transitions used by Hopeless Fathom.
The guard keeps engine-driven flight and falling transitions from `Any` out of those two swim
states; otherwise the controller can leave the swim pose as soon as Fathom enters it.

The swim clips must exist before loading the mod. The controller references them directly, and the
game treats a missing `.mwm` as a broken definition.

## Authored swim clip take name

The swim FBXs exported by `anim/mkclip.py` use the FBX take name `Scene`. Their controller tracks
must therefore use `AnimStack::Scene`. `AnimStack::Take 001` is used by some stock game clips;
reusing it for these authored clips leaves the track unable to resolve its animation and the
character in the bind pose. When a swim event fires but the character stays in a T-pose, check the
FBX take name against the controller `AnimationName` before changing the transition logic.

