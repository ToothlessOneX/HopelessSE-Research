#!/usr/bin/env python3
"""
mkclip -- author a Space Engineers character animation, headless, in Blender.

RUN WITH THE bpy MODULE:  python3 mkclip.py --src <keen.FBX> --out <ours.fbx> --clip swim_forward

WHY THIS IS POSSIBLE AT ALL
    Keen's animation FBXs are not armature+skin files. `freefall_loop.FBX` imports as 68 EMPTY
    objects -- a bone-NAMED transform hierarchy under `SE_main_root`, each node carrying its own
    action. That is what the engine consumes: per-node transforms over time. So a clip can be
    authored by writing keyframes onto that hierarchy, with no skinning, no weights and no rig
    rebuild. `freefall_loop.mwm` is in the shipped game and plays, which is the proof that this
    shape of file is valid.

    (`run.FBX` DOES import as an armature with 61 bones. Keen's own files are not consistent, and
    the empties form is the easier and safer one to author.)

THE AXES WERE MEASURED, NOT GUESSED
    Each joint was perturbed 25 degrees on each local axis and the WORLD displacement of its child
    tip recorded:
        SE_RigLThigh     +Z -> foot moves +0.25 along the body's front/back  => hip swing
        SE_RigLCalf      +Z -> foot moves -0.17                              => knee bend
        SE_RigLUpperarm  +Y -> palm rises +0.21 up the spine                 => arm raise
                         +Z -> palm sweeps -0.16,-0.16                       => arm sweep across
        SE_RigLForearm1  +Y -> palm rises +0.10                              => elbow bend
        SE_RigSpine1     +Z -> head moves -0.29 front/back                   => spine pitch
    Those five facts are the whole basis of the poses below.

WHAT IT DELIBERATELY DOES NOT DO
    It does not pitch the whole body prone. The character capsule stays upright in SE and the
    camera is parented to it, so rotating the root to lie flat fights the engine rather than the
    art. The base pose is `freefall_loop`'s floating pose, which already reads as weightless, and
    the stroke is overlaid on it. A prone crawl is a later decision, with the capsule in mind.

SCALE IS CHECKED, NOT ASSUMED
    Keen's sidecar says RescaleFactor 0.01, i.e. the source FBX is in CENTIMETRES, and Blender's
    importer converts to metres on the way in. So the export has to come back out at the same
    scale the source went in at, or the shared .xml recipe is wrong for our file. `--verify`
    re-imports the result and compares the pelvis height against the source's. That is the one
    check that catches the 100x mistake before the game does.
"""
import argparse, math, os, sys

try:
    import bpy
    from mathutils import Euler
except ImportError:
    sys.exit("this must run where the bpy module is importable (pip install bpy)")

FPS = 30


# ---------------------------------------------------------------- Blender 5 action plumbing
def fcurves_of(obj):
    """Blender 5 moved Actions to slots/layers/strips; `action.fcurves` no longer exists."""
    ad = obj.animation_data
    if not ad or not ad.action:
        return None
    act = ad.action
    if not act.layers:
        return None
    strip = act.layers[0].strips[0]
    slot = ad.action_slot or (act.slots[0] if act.slots else None)
    if slot is None:
        return None
    return strip.channelbag(slot)


def clear_anim(obj):
    if obj.animation_data:
        obj.animation_data_clear()


def key(obj, frame, loc, rot):
    obj.location = loc
    obj.rotation_euler = rot
    obj.keyframe_insert("location", frame=frame)
    obj.keyframe_insert("rotation_euler", frame=frame)


# ---------------------------------------------------------------- the strokes
def swim_forward(t):
    """
    t is the phase, 0..1 over one loop. Returns {node: (dx,dy,dz)} in DEGREES, added to the base.

    A flutter kick with an alternating arm sweep. The legs run at twice the arm rate, which is
    what a real flutter does against a slow pull, and it stops the whole body reading as one
    pendulum.
    """
    a = 2.0 * math.pi * t
    leg = 2.0 * a                      # legs beat twice per arm cycle
    s, c = math.sin, math.cos
    return {
        # flutter kick: hips opposite, knees trailing a quarter phase
        "SE_RigLThigh":    (0, 0, +16.0 * s(leg)),
        "SE_RigRThigh":    (0, 0, -16.0 * s(leg)),
        "SE_RigLCalf":     (0, 0, +14.0 * max(0.0, s(leg - math.pi / 2))),
        "SE_RigRCalf":     (0, 0, -14.0 * max(0.0, s(leg + math.pi / 2))),
        # arm pull: raise/lower on Y, sweep across on Z, arms in antiphase
        "SE_RigLUpperarm": (0, +22.0 * s(a),          +18.0 * c(a)),
        "SE_RigRUpperarm": (0, +22.0 * s(a + math.pi), -18.0 * c(a + math.pi)),
        "SE_RigLForearm1": (0, 18.0 + 14.0 * s(a - math.pi / 3), 0),
        "SE_RigRForearm1": (0, 18.0 + 14.0 * s(a + math.pi - math.pi / 3), 0),
        # a little body undulation, small -- the spine is what makes it look alive
        "SE_RigSpine1":    (0, 0, +3.0 * s(leg)),
        "SE_RigSpine3":    (0, 0, -2.0 * s(leg)),
        # head steady, countering the spine so he keeps looking forward
        "SE_RigNeck":      (0, 0, -2.0 * s(leg)),
    }


def swim_idle(t):
    """Treading water: the same shape at a third the amplitude and half the rate."""
    base = swim_forward(t * 0.5)
    return {k: tuple(v * 0.33 for v in val) for k, val in base.items()}


CLIPS = {"swim_forward": (swim_forward, 48), "swim_idle": (swim_idle, 72)}


# ---------------------------------------------------------------- build
def build(src, out, clip, frames=None):
    fn, default_frames = CLIPS[clip]
    n = frames or default_frames

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=src)
    sc = bpy.context.scene
    sc.render.fps = FPS
    sc.frame_start, sc.frame_end = 1, n + 1

    nodes = [o for o in bpy.data.objects]
    if not nodes:
        sys.exit("source imported nothing")

    # THE BASE POSE: whatever the source holds at frame 1. Captured BEFORE anything is cleared,
    # because clearing the action resets the transform to the rest value and the pose is lost.
    sc.frame_set(1)
    bpy.context.view_layer.update()
    base = {o.name: (o.location.copy(), o.rotation_euler.copy()) for o in nodes}

    for o in nodes:
        clear_anim(o)

    pelvis_before = None
    for o in nodes:
        if o.name == "SE_RigPelvis":
            pelvis_before = o.matrix_world.translation.z

    # Key EVERY node on every frame. Nodes the stroke does not touch are held at their base pose,
    # so the clip is fully specified and cannot inherit a pose from whatever played before it.
    for f in range(1, n + 2):
        t = (f - 1) / float(n)            # f == n+1 gives t == 1.0, identical to t == 0 -> seamless
        delta = fn(t % 1.0)
        for o in nodes:
            loc, rot = base[o.name]
            d = delta.get(o.name)
            if d is None:
                key(o, f, loc, rot)
            else:
                e = Euler((rot.x + math.radians(d[0]),
                           rot.y + math.radians(d[1]),
                           rot.z + math.radians(d[2])), rot.order)
                key(o, f, loc, e)

    for o in nodes:
        fcs = fcurves_of(o)
        if fcs:
            for fc in fcs.fcurves:
                for kp in fc.keyframe_points:
                    kp.interpolation = 'BEZIER'

    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=out,
        use_selection=False,
        object_types={'EMPTY', 'ARMATURE', 'MESH'},
        bake_anim=True,
        bake_anim_use_all_bones=True,
        bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=False,
        bake_anim_force_startend_keying=True,
        bake_anim_step=1.0,
        bake_anim_simplify_factor=0.0,
        add_leaf_bones=False,
        apply_unit_scale=True,
        global_scale=1.0,
        axis_forward='-Z',
        axis_up='Y',
    )
    print("wrote %s  (%d frames at %d fps = %.2f s)" % (out, n + 1, FPS, (n + 1) / float(FPS)))
    return pelvis_before


def verify(src, out):
    """Re-import both and compare. The scale check is the one that catches the 100x mistake."""
    def pelvis_z(path):
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=path)
        bpy.context.scene.frame_set(1)
        bpy.context.view_layer.update()
        o = bpy.data.objects.get("SE_RigPelvis")
        if o is None:
            return None, 0, []
        acts = [a.name for a in bpy.data.actions]
        rng = (0, 0)
        if o.animation_data and o.animation_data.action:
            rng = tuple(int(x) for x in o.animation_data.action.frame_range)
        return o.matrix_world.translation.z, len(bpy.data.objects), (acts, rng)

    a, na, (aa, ra) = pelvis_z(src)
    b, nb, (ab, rb) = pelvis_z(out)
    bad = 0
    def ck(name, cond, extra=""):
        nonlocal bad
        print("    " + name.ljust(54) + ("PASS" if cond else "**FAIL**") + ("  " + extra if extra else ""))
        if not cond:
            bad += 1
    print("\n  VERIFY (re-imported both files)")
    print("    source pelvis z = %.4f   ours = %.4f" % (a or -1, b or -1))
    ck("SE_RigPelvis exists in our export", b is not None)
    ck("scale round-trips (within 1 mm)", a is not None and b is not None and abs(a - b) < 0.001,
       "a 100x error would show here")
    ck("node count preserved", na == nb, "source %d, ours %d" % (na, nb))
    ck("our clip is longer than 1 frame", rb[1] > rb[0], "range %s" % (rb,))
    print("    our action frame range:", rb)

    # *** THE SEAM IS THE THING THAT WILL LOOK WRONG. ***
    # A looping clip whose first and last pose differ snaps once per cycle, and that reads as a
    # bug rather than as animation. The sinusoids are built so frame 1 and frame n+1 are the same
    # value, but the FBX round trip also shifted the range by one frame, so the claim is checked
    # on the EXPORTED file rather than trusted from the generator.
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=out)
    sc = bpy.context.scene
    o = bpy.data.objects.get("SE_RigPelvis")
    f0, f1 = rb
    worst, worst_node = 0.0, None
    sc.frame_set(f0); bpy.context.view_layer.update()
    first = {x.name: (x.matrix_world.translation.copy(), x.rotation_euler.copy())
             for x in bpy.data.objects}
    sc.frame_set(f1); bpy.context.view_layer.update()
    for x in bpy.data.objects:
        p0, r0 = first[x.name]
        dp = (x.matrix_world.translation - p0).length
        dr = max(abs(x.rotation_euler[i] - r0[i]) for i in range(3))
        d = max(dp, dr)
        if d > worst:
            worst, worst_node = d, x.name
    print("    worst first-vs-last difference: %.6f  (%s)" % (worst, worst_node))
    ck("the loop CLOSES (first pose == last pose)", worst < 1e-4,
       "a seam here snaps once per cycle")
    return bad


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--src", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--clip", required=True, choices=sorted(CLIPS))
    ap.add_argument("--frames", type=int)
    ap.add_argument("--verify", action="store_true")
    a = ap.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else None)
    build(a.src, a.out, a.clip, a.frames)
    if a.verify:
        rc = verify(a.src, a.out)
        sys.exit(1 if rc else 0)


if __name__ == "__main__":
    main()
