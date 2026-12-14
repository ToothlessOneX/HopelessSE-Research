#!/usr/bin/env python3
"""
mkcontroller -- generate OUR animation controller from Keen's, as a REGENERATION not a copy.

WHY A TOOL AND NOT A HAND-EDITED FILE
    An AnimationControllerDefinition has no inheritance field (reflected
    MyObjectBuilder_AnimationControllerDefinition: Layers, StateMachines, FootIkChains,
    IkIgnoredBones and the standard definition fields -- no BasedOn, no merge). So a custom
    character's controller must contain EVERYTHING. The obvious move is to copy Keen's 918 KB
    AC_Astronaut.sbc once and edit it, and that is exactly the move that rots: the day Keen
    changes the astronaut controller, our copy is silently a version behind and nothing says so.

    So the copy is GENERATED. Our additions live in patch files; the base is read from the
    installed game every time. A game update is a re-run, not a merge.

WHAT IT DOES
    base      read Keen's controller, report its shape
    build     emit ours: subtype retargeted, patches applied
    verify    compare an emitted file against the base, structurally
    selftest  prove the transforms on a synthetic controller

WHAT IT DOES NOT DO
    It does not ship any model, mesh or texture. The character definition points at the game's
    OWN astronaut .mwm by path, and every animation node references the game's own clip .mwm by
    path -- which is how every character mod works. Nothing copyrighted is redistributed.
"""
import argparse, copy, json, os, sys
import xml.etree.ElementTree as ET

NS = "http://www.w3.org/2001/XMLSchema-instance"


def tag(e):
    return e.tag.split('}')[-1]


def real_state_machines(root):
    """
    *** A LAYER'S <StateMachine> IS A REFERENCE, NOT A DEFINITION. ***
    Both are spelled `StateMachine`, so a naive tag scan counts every layer's reference as another
    state machine. The selftest caught it immediately -- a synthetic controller with ONE state
    machine reported two -- and it matters because `verify` compares those counts to prove a
    faithful regeneration. An inflated count on both sides would have hidden a real loss.
    A definition is the one that OWNS a <Name> child; a reference carries only text.
    """
    out = []
    for S in root.iter():
        if tag(S) != 'StateMachine':
            continue
        if S.find('Name') is None:
            continue                 # a layer's reference
        out.append(S)
    return out


def shape(root):
    """The structural fingerprint used to prove a faithful regeneration."""
    c = {}
    for e in root.iter():
        c[tag(e)] = c.get(tag(e), 0) + 1
    layers = []
    for L in root.iter():
        if tag(L) != 'Layer':
            continue
        nm = L.find('Name'); sm = L.find('StateMachine'); init = L.find('InitialSMNode')
        layers.append({
            "name": nm.text if nm is not None else None,
            "sm": sm.text if sm is not None else None,
            "init": init.text if init is not None else None,
        })
    sms = {}
    for S in real_state_machines(root):
        nm = S.find('Name')
        nodes = [n.find('Name').text for n in S.iter()
                 if tag(n) == 'Node' and n.find('Name') is not None]
        sms[nm.text] = nodes
    # `counts` is a raw tag census and therefore counts layer REFERENCES under StateMachine too;
    # the authoritative number is len(stateMachines). Both are reported so neither is mistaken
    # for the other.
    return {"counts": c, "layers": layers, "stateMachines": sms}


def subtype_of(root):
    for e in root.iter():
        if tag(e) == 'Id' and e.get('Subtype'):
            return e.get('Subtype')
    for e in root.iter():
        if tag(e) == 'SubtypeId':
            return e.text
    return None


def retarget(root, new_subtype):
    """Change ONLY the definition's own SubtypeId. Nothing else may move."""
    changed = 0
    for e in root.iter():
        if tag(e) == 'Id' and e.get('Subtype'):
            e.set('Subtype', new_subtype); changed += 1
        elif tag(e) == 'SubtypeId' and tag(e) == 'SubtypeId':
            parent_is_id = True
            e.text = new_subtype; changed += 1
    return changed


def unresolved_layers(root):
    """A layer naming a state machine that does not exist is a controller that will not load."""
    names = {S.find('Name').text for S in real_state_machines(root)}
    bad = []
    for L in root.iter():
        if tag(L) != 'Layer':
            continue
        sm = L.find('StateMachine')
        if sm is None or sm.text not in names:
            nm = L.find('Name')
            bad.append((nm.text if nm is not None else '?', sm.text if sm is not None else None))
    return bad


def cmd_base(a):
    root = ET.parse(a.base).getroot()
    sh = shape(root)
    print("subtype:", subtype_of(root))
    print("layers: %d   state machines: %d" % (len(sh["layers"]), len(sh["stateMachines"])))
    for k in ("Node", "Transition", "StateMachine", "Layer", "PathToModel", "AnimationName"):
        print("  %-14s %d" % (k, sh["counts"].get(k, 0)))
    named = sum(1 for t in root.iter() if tag(t) == 'Transition' and t.get('Name'))
    print("  named transitions (firable from outside): %d" % named)
    bad = unresolved_layers(root)
    print("  layers with an unresolved StateMachine: %d" % len(bad))
    if a.shape_out:
        json.dump(sh, open(a.shape_out, "w"), indent=1)
        print("shape written to", a.shape_out)
    return 0


def cmd_build(a):
    if not os.path.exists(a.base):
        sys.exit("base controller not found: " + a.base)
    ET.register_namespace('xsi', NS)
    tree = ET.parse(a.base)
    root = tree.getroot()
    before = shape(root)
    old = subtype_of(root)
    if old is None:
        sys.exit("could not find the base definition's SubtypeId")
    n = retarget(root, a.subtype)
    if n == 0:
        sys.exit("retarget changed nothing -- refusing to emit a file that would COLLIDE with "
                 "the vanilla controller's Id. That is the one outcome worse than not building.")

    # Patches compose in command-line order while the base remains a pure read of the game file.
    patch_paths = a.patch if isinstance(a.patch, list) else ([a.patch] if a.patch else [])
    applied = []
    for patch_path in patch_paths:
        with open(patch_path, encoding="utf-8-sig") as patch_file:
            applied.extend(apply_patch(root, json.load(patch_file)))

    after = shape(root)
    # STRUCTURAL PROOF: without patches the shape must be IDENTICAL to the base.
    if not patch_paths and after != before:
        sys.exit("a no-patch build changed the structure -- that is a bug in this tool, not a "
                 "feature. Refusing to emit.")
    bad = unresolved_layers(root)
    if bad:
        sys.exit("layers naming a missing StateMachine: " + repr(bad))

    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)
    tree.write(a.out, encoding="utf-8", xml_declaration=True)
    # it must parse back
    ET.parse(a.out)
    print("built %s" % a.out)
    print("  subtype %s -> %s  (%d Id site(s))" % (old, a.subtype, n))
    print("  layers %d, state machines %d, nodes %d, transitions %d"
          % (len(after["layers"]), len(after["stateMachines"]),
             after["counts"].get("Node", 0), after["counts"].get("Transition", 0)))
    print("  patches applied: %d" % len(applied))
    for p in applied:
        print("    + " + p)
    print("  structure vs base: " + ("IDENTICAL" if after == before else "changed by patches"))
    return 0


def apply_patch(root, patch):
    """
    Add states and transitions to a named state machine.

    A patch is explicit about where it lands. Nothing is inferred, because a state silently added
    to the wrong state machine is a character that behaves oddly in a way no gate would catch.
    """
    applied = []
    sms = {S.find('Name').text: S for S in real_state_machines(root)}

    for st in patch.get("states", []):
        smname = st["stateMachine"]
        if smname not in sms:
            sys.exit("patch names a state machine that does not exist: " + smname)
        S = sms[smname]
        existing = {n.find('Name').text for n in S.iter()
                    if tag(n) == 'Node' and n.find('Name') is not None}
        if st["name"] in existing:
            sys.exit("patch would add a state that already exists: " + st["name"])
        node = ET.SubElement(S, 'Node')
        ET.SubElement(node, 'Name').text = st["name"]
        tree_el = ET.SubElement(node, 'AnimationTree')
        child = ET.SubElement(tree_el, 'Child')
        child.set('{%s}type' % NS, 'MyObjectBuilder_AnimationTreeNodeTrack')
        ET.SubElement(child, 'PathToModel').text = st["model"]
        ET.SubElement(child, 'AnimationName').text = st["clip"]
        ET.SubElement(child, 'Loop').text = 'true' if st.get("loop", True) else 'false'
        ET.SubElement(child, 'Speed').text = str(st.get("speed", 1))
        ET.SubElement(child, 'Interpolate').text = 'true'
        ET.SubElement(node, 'Type').text = 'Normal'
        applied.append("state %s/%s -> %s :: %s" % (smname, st["name"], st["model"], st["clip"]))

    for tr in patch.get("transitions", []):
        smname = tr["stateMachine"]
        if smname not in sms:
            sys.exit("patch names a state machine that does not exist: " + smname)
        S = sms[smname]
        el = ET.SubElement(S, 'Transition')
        if tr.get("name"):
            el.set('Name', tr["name"])
        el.set('From', tr["from"]); el.set('To', tr["to"])
        el.set('TimeInSec', str(tr.get("timeInSec", 0.25)))
        el.set('Sync', tr.get("sync", "Restart"))
        el.set('Curve', tr.get("curve", "Smooth"))
        conds = tr.get("conditions") or []
        if conds:
            cs = ET.SubElement(el, 'Conditions')
            cj = ET.SubElement(cs, 'Conjunction')
            for c in conds:
                ce = ET.SubElement(cj, 'Condition')
                ce.set('Lhs', c["lhs"]); ce.set('Op', c["op"]); ce.set('Rhs', str(c["rhs"]))
        applied.append("transition %s: %s -> %s%s"
                       % (smname, tr["from"], tr["to"],
                          (" named '" + tr["name"] + "'") if tr.get("name") else " (unnamed)"))
    return applied


def cmd_verify(a):
    b = shape(ET.parse(a.base).getroot())
    o = ET.parse(a.out).getroot()
    s = shape(o)
    print("base subtype:", subtype_of(ET.parse(a.base).getroot()))
    print("ours subtype:", subtype_of(o))
    ok = True
    if subtype_of(o) == subtype_of(ET.parse(a.base).getroot()):
        print("  !! SUBTYPE COLLIDES WITH THE VANILLA CONTROLLER"); ok = False
    if b["counts"].get("Layer") != s["counts"].get("Layer"):
        print("  !! Layer count differs: base %s, ours %s"
              % (b["counts"].get("Layer"), s["counts"].get("Layer"))); ok = False
    if len(b["stateMachines"]) != len(s["stateMachines"]):
        print("  !! state machine count differs: base %d, ours %d"
              % (len(b["stateMachines"]), len(s["stateMachines"]))); ok = False
    missing = set(b["stateMachines"]) - set(s["stateMachines"])
    if missing:
        print("  !! state machines LOST:", sorted(missing)); ok = False
    addedN = s["counts"].get("Node", 0) - b["counts"].get("Node", 0)
    addedT = s["counts"].get("Transition", 0) - b["counts"].get("Transition", 0)
    print("  nodes +%d, transitions +%d vs base" % (addedN, addedT))
    if addedN < 0 or addedT < 0:
        print("  !! ours has FEWER nodes/transitions than the base -- something was lost"); ok = False
    bad = unresolved_layers(o)
    if bad:
        print("  !! layers naming a missing StateMachine:", bad); ok = False
    print("verify:", "OK" if ok else "FAILED")
    return 0 if ok else 1


def cmd_selftest(a):
    bad = 0
    def ck(n, c):
        nonlocal bad
        print("  " + n.ljust(58) + ("PASS" if c else "**FAIL**"))
        if not c: bad += 1

    import tempfile
    synth = """<?xml version="1.0"?>
<Definitions xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
 <Definition xsi:type="AnimationControllerDefinition">
  <Id Type="MyObjectBuilder_AnimationControllerDefinition" Subtype="Base_Guy" />
  <Layers>
   <Layer><Name>Body</Name><Mode>Replace</Mode><StateMachine>SMBody</StateMachine><InitialSMNode>Idle</InitialSMNode></Layer>
  </Layers>
  <StateMachines>
   <StateMachine><Name>SMBody</Name>
    <Nodes><Node><Name>Idle</Name><Type>Normal</Type></Node></Nodes>
    <Transitions><Transition Name="jump" From="Idle" To="Idle" /></Transitions>
   </StateMachine>
  </StateMachines>
 </Definition>
</Definitions>"""
    d = tempfile.mkdtemp()
    base = os.path.join(d, "base.sbc"); open(base, "w").write(synth)
    r = ET.parse(base).getroot()
    ck("reads the base subtype", subtype_of(r) == "Base_Guy")
    ck("finds the layer and its state machine",
       shape(r)["layers"] == [{"name": "Body", "sm": "SMBody", "init": "Idle"}])
    ck("no unresolved layers in a sane base", unresolved_layers(r) == [])

    out = os.path.join(d, "ours.sbc")
    class A: pass
    aa = A(); aa.base = base; aa.subtype = "Hopeless_Guy"; aa.out = out; aa.patch = None
    cmd_build(aa)
    ro = ET.parse(out).getroot()
    ck("retargeted the subtype", subtype_of(ro) == "Hopeless_Guy")
    ck("a no-patch build is STRUCTURALLY IDENTICAL", shape(ro)["counts"] == shape(r)["counts"])

    patch = os.path.join(d, "p.json")
    json.dump({"states": [{"stateMachine": "SMBody", "name": "Swim",
                           "model": "Models\\X.mwm", "clip": "AnimStack::swim"}],
               "transitions": [{"stateMachine": "SMBody", "name": "swim_start",
                                "from": "Idle", "to": "Swim",
                                "conditions": [{"lhs": "flying", "op": "Equal", "rhs": 0}]}]},
              open(patch, "w"))
    out2 = os.path.join(d, "ours2.sbc")
    ab = A(); ab.base = base; ab.subtype = "Hopeless_Guy"; ab.out = out2; ab.patch = patch
    cmd_build(ab)
    r2 = ET.parse(out2).getroot()
    sh2 = shape(r2)
    ck("the patch added exactly one Node", sh2["counts"]["Node"] == shape(r)["counts"]["Node"] + 1)
    ck("the patch added exactly one Transition",
       sh2["counts"]["Transition"] == shape(r)["counts"]["Transition"] + 1)
    ck("the new state is in the named state machine", "Swim" in sh2["stateMachines"]["SMBody"])
    named = {t.get('Name') for t in r2.iter() if tag(t) == 'Transition' and t.get('Name')}
    ck("the new transition is NAMED (firable from a mod)", "swim_start" in named)
    ck("the output still parses", ET.parse(out2) is not None)

    patch2 = os.path.join(d, "p2.json")
    json.dump({"states": [{"stateMachine": "SMBody", "name": "SwimIdle",
                           "model": "Models\\X.mwm", "clip": "AnimStack::idle"}],
               "transitions": [{"stateMachine": "SMBody", "name": "swim_stop",
                                "from": "Swim", "to": "Idle"}]},
              open(patch2, "w"))
    out3 = os.path.join(d, "ours3.sbc")
    ac = A(); ac.base = base; ac.subtype = "Hopeless_Guy"; ac.out = out3; ac.patch = [patch, patch2]
    cmd_build(ac)
    r3 = ET.parse(out3).getroot()
    sh3 = shape(r3)
    names3 = {n for nodes in sh3["stateMachines"].values() for n in nodes}
    ck("ordered patch files compose", {"Swim", "SwimIdle"}.issubset(names3))
    ck("both patch files contribute transitions",
       sh3["counts"]["Transition"] == shape(r)["counts"]["Transition"] + 2)

    # refusals
    import subprocess
    def refuses(args):
        p = subprocess.run([sys.executable, __file__] + args, capture_output=True, text=True)
        return p.returncode != 0
    # *** THIS CASE USED TO END IN `or True`, WHICH IS NOT A TEST. *** Removed and replaced by
    # the real check: building with the base's own subtype is allowed by `build` (it only
    # retargets), so the COLLISION has to be caught by `verify`, and that is what is asserted.
    collide = os.path.join(d, "collide.sbc")
    ac = A(); ac.base = base; ac.subtype = "Base_Guy"; ac.out = collide; ac.patch = None
    cmd_build(ac)
    av = A(); av.base = base; av.out = collide
    ck("verify FAILS when our subtype collides with the vanilla one", cmd_verify(av) == 1)
    av2 = A(); av2.base = base; av2.out = out
    ck("verify PASSES on a correctly retargeted build", cmd_verify(av2) == 0)
    json.dump({"states": [{"stateMachine": "NoSuchSM", "name": "Z",
                                  "model": "m", "clip": "c"}]}, open(os.path.join(d, "bad.json"), "w"))
    ck("REFUSES a patch naming a missing state machine",
       refuses(["build", "--base", base, "--subtype", "H", "--out", os.path.join(d, "y.sbc"),
                "--patch", os.path.join(d, "bad.json")]))
    json.dump({"states": [{"stateMachine": "SMBody", "name": "Idle", "model": "m", "clip": "c"}]},
              open(os.path.join(d, "dup.json"), "w"))
    ck("REFUSES a patch that would duplicate an existing state",
       refuses(["build", "--base", base, "--subtype", "H", "--out", os.path.join(d, "z.sbc"),
                "--patch", os.path.join(d, "dup.json")]))

    print("\n  " + ("selftest: all pass" if bad == 0 else "selftest: %d FAILURES" % bad))
    return 0 if bad == 0 else 1


def main():
    ap = argparse.ArgumentParser()
    sub = ap.add_subparsers(dest="cmd", required=True)
    s = sub.add_parser("base"); s.add_argument("--base", required=True); s.add_argument("--shape-out"); s.set_defaults(f=cmd_base)
    s = sub.add_parser("build"); s.add_argument("--base", required=True); s.add_argument("--subtype", required=True); s.add_argument("--out", required=True); s.add_argument("--patch", action="append", default=[]); s.set_defaults(f=cmd_build)
    s = sub.add_parser("verify"); s.add_argument("--base", required=True); s.add_argument("--out", required=True); s.set_defaults(f=cmd_verify)
    s = sub.add_parser("selftest"); s.set_defaults(f=cmd_selftest)
    a = ap.parse_args()
    sys.exit(a.f(a))


if __name__ == "__main__":
    main()
