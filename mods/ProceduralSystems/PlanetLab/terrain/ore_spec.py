"""
Per-world ore control: what ore, how deep, how many patches, how big.

WHY THIS EXISTS AS ITS OWN MODULE.

Ore is decided in TWO places that must agree, and nothing was holding them
together:

    the .sbc     <OreMappings> says which ore each BYTE VALUE means, where it
                 starts and how thick the seam is.
    the map      the BLUE channel of the material cubemap scatters those byte
                 values across the sphere -- how many deposits, how big.

A byte painted into the map that the definition does not declare is INVISIBLE
ORE. MyPlanetMaterialProvider.GetMaterialForPosition looks the byte up in
m_ores and yields nothing on a miss, with nothing logged. So the two halves
cannot be edited independently by a user and cannot be derived from two
different tables in the code. One spec produces both, and check_ore.py asserts
they still agree.

WHAT THIS REPLACES.

The world settings already carried an "ore" density number, and it was applied
by REWRITING ore_profiles.json ON DISK, generating, then restoring the file
from a string held in memory. That is a shipped data file being mutated for the
duration of a render: not safe against two worlds at once, and a crash in
between leaves the installation's profile table permanently scaled. It also
only ever moved the deposit COUNT, which is half of what people ask for.

WHAT A SPEC MEANS.

    count_scale   multiplies deposits per face.  1.0 is the measured profile.
    size_scale    multiplies deposit radius.     1.0 is the measured profile.
    weights       relative share of deposits per ore byte, or None for the
                  uniform draw that shipped.
    rows          the <Ore .../> rows to write, or None to keep the ones the
                  cloned definition already has.

EVERY DEFAULT IS THE SHIPPED BEHAVIOUR, and check_ore.py proves it: a default
spec paints a map byte-identical to the one built before this module existed.
That is the property that lets this be added to a tool people have already made
worlds with.

WHY COUNT AND SIZE ARE SEPARATE KNOBS, and not one "abundance" slider.

Because coverage is not what a player experiences. The maps that shipped before
repaint_ore.py carried Keen's total ore coverage almost exactly -- 3.5% either
way -- and subscribers still could not find ore, because they carried about 290
deposits a face against Keen's 5,890. The same paint in twenty times fewer and
seventeen times bigger blobs means flying twenty times further between finds.
A single slider cannot express that, which is why there are two.
"""
import re


class OreSpec(object):
    def __init__(self, count_scale=1.0, size_scale=1.0, weights=None, rows=None):
        self.count_scale = float(count_scale)
        self.size_scale = float(size_scale)
        self.weights = weights            # {value: relative weight} or None
        self.rows = rows                  # [(value, type, start, depth, influence)] or None

    @property
    def is_default(self):
        return (abs(self.count_scale - 1.0) < 1e-9
                and abs(self.size_scale - 1.0) < 1e-9
                and not self.weights and not self.rows)

    def scaled(self, profile):
        """
        The measured profile with this spec's multipliers applied.

        A COPY, ALWAYS. The caller's dict is the table loaded from
        ore_profiles.json and is shared by every world in the run; scaling it in
        place is the bug this module was written to remove.
        """
        p = dict(profile)
        if self.count_scale != 1.0:
            n = int(round(p["deposits_per_2048_face"] * self.count_scale))
            # A world with no deposits at all is a world with no ore, which is
            # never what a scale of 0.01 was asking for.
            p["deposits_per_2048_face"] = max(1, n)
        if self.size_scale != 1.0:
            p["r_lo"] = p["r_lo"] * self.size_scale
            p["r_hi"] = p["r_hi"] * self.size_scale
        return p

    def values_for(self, declared):
        """
        The byte values to paint, and their weights.

        ALWAYS A SUBSET OF WHAT THE DEFINITION DECLARES. If this spec writes its
        own rows, `declared` is what those rows say; otherwise it is what the
        cloned definition already carried. Either way the painter is handed the
        set the game will look up, which is what stops invisible ore.
        """
        if self.rows:
            declared = [r[0] for r in self.rows]
        if not self.weights:
            return list(declared), None
        w = [max(0.0, float(self.weights.get(v, 1.0))) for v in declared]
        if sum(w) <= 0:
            return list(declared), None
        return list(declared), w

    def ore_xml(self, indent="\t\t\t"):
        """The <OreMappings> body this spec asks for, or None to keep the existing one."""
        if not self.rows:
            return None
        out = []
        for value, typ, start, depth, influence in self.rows:
            out.append('%s<Ore Value="%d" Type="%s" Start="%d" Depth="%d"'
                       ' TargetColor="#616c83" ColorInfluence="%d"/>'
                       % (indent, int(value), typ, int(start), int(depth), int(influence)))
        return "\r\n".join(out)


DEFAULT = OreSpec()


ORE_ROW = re.compile(r'<Ore\s+Value="(\d+)"\s+Type="([^"]+)"'
                     r'(?:\s+Start="(\d+)")?(?:\s+Depth="(\d+)")?'
                     r'(?:[^>]*?ColorInfluence="(\d+)")?', re.S)


def rows_from_xml(block):
    """
    Read <Ore .../> rows out of an <OreMappings> body.

    Used to SHOW the user what a world currently has before they change it, so
    the panel opens on the truth rather than on a default nobody chose.
    """
    rows = []
    for m in ORE_ROW.finditer(block or ""):
        rows.append((int(m.group(1)), m.group(2),
                     int(m.group(3) or 1), int(m.group(4) or 1),
                     int(m.group(5) or 15)))
    return rows


def replace_ore_mappings(definition_xml, spec):
    """
    Put this spec's rows into a cloned definition.

    Returns the definition unchanged when the spec has no rows of its own,
    which is the normal path: the clone keeps the archetype's ore exactly.
    """
    body = spec.ore_xml() if spec else None
    if body is None:
        return definition_xml
    m = re.search(r"(<OreMappings>)(.*?)(</OreMappings>)", definition_xml, re.S)
    if not m:
        raise ValueError("this definition has no <OreMappings> to replace")
    return definition_xml[:m.start(2)] + "\r\n" + body + "\r\n\t\t" + definition_xml[m.end(2):]
