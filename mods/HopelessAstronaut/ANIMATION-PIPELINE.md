# Hopeless Astronaut — the animation pipeline, and the clip list

Everything below was read off this machine, not recalled. Paths are literal.

## The headline: you are EDITING Keen's cycles, not animating from scratch

`SpaceEngineersModSDK\OriginalContent\Models\Characters\` holds **714 FBX source files** — the
actual animation sources, with the real rig. Every movement cycle is there:

```
Animations\run.FBX          walk.FBX          sprint.FBX
Animations\jump.FBX         jump_mirror.fbx
Animations\landing.FBX      landing_harder.fbx
Animations\freefall.FBX     freefall_loop.FBX    freefall_start.FBX
Animations\run_leftfront.FBX  run_rightfront.FBX  run_leftback.FBX  run_rightback.FBX
Animations\runback.FBX      runstrafe_left.FBX   runstrafe_right.FBX
Animations\strafeleft.FBX   straferight.FBX
Animations\stand_leftturn.FBX  stand_rightturn.FBX
Animations\crouchwalk*.FBX  crouchidle.FBX  crouch_leftturn.FBX  (full crouch set)
Animations\ladderup.FBX     ladderdown.FBX   ladderIdle.FBX   ladderStepOff.FBX
Animations\idle.FBX         idle_raisedhands.FBX
Animations\Female\...       (a complete parallel set)
```

Open `run.FBX` in Blender and you have Keen's rig, their timing, their foot contacts. A new run
is a **rework of a working cycle**, which is a different job from building one.

## The toolchain, exact

| step | tool | command |
|---|---|---|
| author | Blender 5.0 | `C:\Program Files\Blender Foundation\Blender 5.0` |
| export | Blender FBX exporter | see settings below |
| compile FBX -> .mwm | **ModelBuilder** | `Tools\VRageEditor\ModelBuilder.bat` |
| inspect .mwm | ModelViewer | `Tools\VRageEditor\ModelViewer.bat` |
| inspect/edit the state machine | **AnimationController** | `Tools\VRageEditor\AnimationController.bat` |

**ModelBuilder is 32-bit and needs the VS2012 x86 redistributables** — its own .bat says so:

```
rem VS2012 X86 redists needed!
rem https://www.microsoft.com/en-au/download/details.aspx?id=30679
cd Plugins\ModelBuilder\
start "" "..\..\Bin\VRageEditor.exe" "profile:ModelBuilder"
```

The other two are 64-bit (`Bin64\VRageEditor.exe` with `profile:AnimationController` /
`profile:ModelViewer`). If ModelBuilder refuses to start, install that redist first — it is not an
SE problem.

**`AnimationController.bat` is a visual editor for the exact file we generate.** Use it to LOOK at
`Default_Astronaut` and to prototype. Keep the shipped file coming from `tools/mkcontroller.py`,
because a hand-saved controller stops being regenerable and starts rotting against game updates.

## The build recipe — and the two parameters that silently ruin an export

Every one of the 714 animations ships with a sidecar `.xml`, and **all of them are identical**:

```xml
<?xml version="1.0"?>
<Model Name="Default">
  <Parameter Name="Centered">false</Parameter>
  <Parameter Name="RescaleFactor">0.01</Parameter>
  <Parameter Name="RescaleToLengthInMeters">false</Parameter>
  <Parameter Name="SpecularPower">10</Parameter>
  <Parameter Name="SpecularShininess">0.8</Parameter>
  <Parameter Name="RotationY">180</Parameter>
</Model>
```

Put that beside your FBX with the same base name. The two that matter:

- **`RescaleFactor` 0.01** — the rig is authored in **centimetres**. Export from Blender in cm, or
  set Blender's unit scale to 0.01. Get this wrong and your astronaut is 100x too big or small.
- **`RotationY` 180** — the source faces the opposite way from SE's forward. Get this wrong and he
  runs backwards. This is the one that looks like a mystery and is a parameter.

## How the engine names a clip

An animation node references **a model path plus an AnimStack name**, not an `AnimationDefinition`:

```xml
<PathToModel>Models\Characters\Animations\run.mwm</PathToModel>
<AnimationName>AnimStack::Astronaut_character_walk_final</AnimationName>
```

So the clip name is `AnimStack::` + the FBX take name. Keen's are things like
`AnimStack::Astronaut_character_walk_final`; `freefall_loop.mwm` is just
**`AnimStack::Take 001`** — the FBX default, which means an unnamed export still works. Name your
takes anyway: `AnimStack::Hopeless_run_v1` tells you which clip you are looking at a month later.

## THE CONSTRAINT THAT SHAPES THE DESIGN

A mod **cannot set an animation controller variable** —
`VRage.Generics.IMyVariableStorage<float>` is DENIED to mods. The engine sets `crouch, flying,
lean, turningspeed, shooting, firstperson, holdingtool, ironsight, ...` and we can only read them
in conditions and blends.

So our movement logic lives in **states entered by NAMED transitions** (the `swim_start` pattern),
driven from code — not in blends we drive. Anything new must either key off an engine parameter
that already exists, or be detected in C# and expressed as a state change.

Also: the only blend node type in use is **Mix1D** (one parameter). There is **no Mix2D**, so
8-way directional blending is done the way Keen does it — as discrete states.

## The clip list, in build order

Each row names the source FBX to open as a starting point. "New" means no close source exists.

### 1. Swim — the reason we started (nothing close ships)
| clip | source to start from | notes |
|---|---|---|
| `swim_idle` | `freefall_loop.FBX` | currently shipping as the placeholder; a slow flutter, horizontal |
| `swim_forward` | new (from `freefall_loop`) | front crawl or a frog kick; must loop seamlessly |
| `swim_up` / `swim_down` | new | pitch the body; can be one clip played at +/- speed |
| `swim_surface_idle` | new | treading water, head out |
| `water_entry` | `jump.FBX` + `landing.FBX` | one-shot, not looped |

### 2. Running and jumping — "natural" lives mostly here
| clip | source | what makes it read as natural |
|---|---|---|
| `run` | `run.FBX` | foot contacts matched to actual 6 m/s; Keen's cycle drifts against real speed |
| `sprint` | `sprint.FBX` | longer stride, more forward lean |
| `walk` | `walk.FBX` | |
| `jump_start` | `jump.FBX` | the crouch-and-push windup is what is missing in game |
| `jump_apex` | new | a held float, short |
| `land_soft` / `land_hard` | `landing.FBX`, `landing_harder.fbx` | pick by impact speed from code |
| `run_to_stop` | new | the deceleration step. Its absence is most of why SE movement feels slidey |

### 3. States the vanilla controller has no concept of (all code-driven, all new)
`wade` (shallow water, legs only) · `drift` (zero-g, no jetpack) · `heavy_carry` ·
`low_gravity_bound` · `exhausted` · `brace` (high wind) · `slip` (steep slope)

### 4. Already covered by shipped sources — reskin only if you want a different feel
all 8 directional runs/walks, strafes, turns, the crouch set, ladders.

## The order I would build in

1. **One clip, end to end.** Export anything from Blender, compile it, patch it into a state, see
   it in game. That proves the pipeline. Do not animate a run until a clip you made has played.
2. `swim_forward` — it has no vanilla equivalent, so there is nothing to compare against and
   nothing to disappoint.
3. `run_to_stop` and `jump_start` — the two that change how the game FEELS most per hour spent.
4. Everything else.

## Two legal notes, from Keen's own readme

`OriginalContent\Models\readme.txt` is Keen's DLC policy. The astronaut animations are base game,
not DLC, so editing them for a mod is the intended use of this SDK. **But the SDK also contains
DLC content**, and anything derived from a DLC asset must ship with the matching
`<DLC>Name</DLC>` tag — their words: incorrectly flagged content "will be removed without warning".
Nothing in our mod touches DLC today.

Separately: our controller is a regenerated copy of Keen's definition data. Normal modding
practice, and it is data in their own folder referenced by path, but worth a deliberate look
before any public release.
