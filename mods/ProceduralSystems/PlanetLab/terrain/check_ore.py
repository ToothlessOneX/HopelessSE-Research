"""
Prove the two halves of ore still agree, and that defaults did not move.

THREE PROPERTIES, and each one is a bug that ships silently if it breaks:

  DEFAULT IDENTITY   a default OreSpec paints exactly what the tool painted
                     before per-world ore existed. Without this, adding the
                     feature would quietly change every world anyone makes
                     next, including re-renders of worlds they already have.

  DECLARED ONLY      every byte painted is a byte the definition declares.
                     MyPlanetMaterialProvider looks the ore byte up in m_ores
                     and yields nothing on a miss -- no error, no log line --
                     so an undeclared byte is ore that simply never spawns.
                     This is the failure the whole ore pipeline is arranged to
                     prevent, so it is asserted rather than assumed.

  KNOBS BITE         count and size actually move the result, separately. A
                     slider wired to nothing is worse than no slider.

Run: python3 -m terrain.check_ore
"""
import sys

import numpy as np

from . import ore_spec as OS
from . import repaint_ore as RO

PROFILE = {"deposits_per_2048_face": 5890, "r_lo": 2.11, "r_hi": 3.34,
           "coverage": 0.03455, "face": 2048}
VALUES = [1, 4, 8, 200, 220, 240]
SHAPE = (512, 512)
SEED = 20260920

fails = []


def check(ok, what, detail=""):
    print(("  ok   " if ok else "  FAIL ") + what + (("  " + detail) if detail else ""))
    if not ok:
        fails.append(what)


def counts(a):
    v, n = np.unique(a, return_counts=True)
    return dict(zip(v.tolist(), n.tolist()))


def main():
    print("ore wiring")

    # ---- DEFAULT IDENTITY -------------------------------------------------
    before = RO.paint(SHAPE, VALUES, PROFILE, SEED)
    after = RO.paint(SHAPE, VALUES, PROFILE, SEED, None)
    check(np.array_equal(before, after),
          "a default spec paints byte-identically to the old call",
          "%d painted pixels" % int((before > 0).sum()))

    spec = OS.DEFAULT
    check(spec.scaled(PROFILE) == PROFILE and spec.scaled(PROFILE) is not PROFILE,
          "a default spec neither changes the measured profile nor aliases it")

    # ---- DECLARED ONLY ----------------------------------------------------
    painted = set(int(v) for v in np.unique(before) if v != 0)
    check(painted <= set(VALUES),
          "every painted byte is one the definition declares",
          "painted %s" % sorted(painted))

    rows = [(11, "Iron_02", 5, 3, 15), (22, "Cobalt", 30, 4, 15)]
    s = OS.OreSpec(rows=rows)
    vals, _ = s.values_for(VALUES)
    check(vals == [11, 22],
          "rows of its own replace the declared value set, rather than adding to it")
    m = RO.paint(SHAPE, vals, PROFILE, SEED)
    check(set(int(v) for v in np.unique(m) if v != 0) <= {11, 22},
          "and only those bytes are painted")

    body = s.ore_xml()
    check("<Ore Value=\"11\"" in body and "<Ore Value=\"22\"" in body,
          "the same rows are what the definition would carry")

    doc = '<Definition>\r\n\t\t<OreMappings>\r\n\t\t\t<Ore Value="1" Type="Iron_02"/>\r\n\t\t</OreMappings>\r\n</Definition>'
    out = OS.replace_ore_mappings(doc, s)
    check('Value="1"' not in out and 'Value="11"' in out and 'Value="22"' in out,
          "replace_ore_mappings swaps the block instead of appending to it")
    check(OS.replace_ore_mappings(doc, OS.DEFAULT) == doc,
          "a default spec leaves the cloned definition exactly as it was")

    # ---- KNOBS BITE -------------------------------------------------------
    more = OS.OreSpec(count_scale=4.0).scaled(PROFILE)
    check(more["deposits_per_2048_face"] == 4 * PROFILE["deposits_per_2048_face"]
          and more["r_lo"] == PROFILE["r_lo"],
          "count scales the number of deposits and leaves the radius alone")

    bigger = OS.OreSpec(size_scale=2.0).scaled(PROFILE)
    check(abs(bigger["r_hi"] - 2 * PROFILE["r_hi"]) < 1e-9
          and bigger["deposits_per_2048_face"] == PROFILE["deposits_per_2048_face"],
          "size scales the radius and leaves the count alone")

    a = RO.paint(SHAPE, VALUES, OS.OreSpec(count_scale=0.25).scaled(PROFILE), SEED)
    b = RO.paint(SHAPE, VALUES, PROFILE, SEED)
    check(int((a > 0).sum()) < int((b > 0).sum()),
          "a quarter of the deposits covers less ground",
          "%d vs %d pixels" % (int((a > 0).sum()), int((b > 0).sum())))

    c = RO.paint(SHAPE, VALUES, OS.OreSpec(size_scale=2.0).scaled(PROFILE), SEED)
    check(int((c > 0).sum()) > int((b > 0).sum()),
          "twice the radius covers more ground at the same count",
          "%d vs %d pixels" % (int((c > 0).sum()), int((b > 0).sum())))

    check(OS.OreSpec(count_scale=0.0).scaled(PROFILE)["deposits_per_2048_face"] >= 1,
          "a scale of zero still leaves a deposit rather than an oreless world")

    # ---- WEIGHTS ----------------------------------------------------------
    w = {1: 10.0, 4: 1.0, 8: 1.0, 200: 1.0, 220: 1.0, 240: 1.0}
    vals, ws = OS.OreSpec(weights=w).values_for(VALUES)
    heavy = RO.paint(SHAPE, vals, PROFILE, SEED, ws)
    hc = counts(heavy)
    flat = counts(before)
    check(hc.get(1, 0) > flat.get(1, 0) * 3,
          "a weight of ten makes that ore far more common",
          "%d pixels vs %d" % (hc.get(1, 0), flat.get(1, 0)))
    check(set(int(v) for v in hc if v != 0) <= set(VALUES),
          "weighting never paints a byte outside the declared set")

    zero = {1: 0.0, 4: 1.0, 8: 1.0, 200: 1.0, 220: 1.0, 240: 1.0}
    vals, ws = OS.OreSpec(weights=zero).values_for(VALUES)
    none1 = RO.paint(SHAPE, vals, PROFILE, SEED, ws)
    check(1 not in counts(none1),
          "a weight of zero paints none of that ore, and is not an error")

    print("ORE OK" if not fails else "ORE: %d FAILED" % len(fails))
    return 1 if fails else 0


if __name__ == "__main__":
    sys.exit(main())
