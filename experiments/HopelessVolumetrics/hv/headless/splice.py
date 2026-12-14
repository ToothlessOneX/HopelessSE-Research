"""Build /tmp/spliced.hlsl the way the PLUGIN does at runtime, from the engine's
own Clouds.hlsl plus the current payload and the current simulation's defines.

WHY THIS EXISTS, and it is the worst harness fault this project has had.

/tmp/spliced.hlsl was a file left behind by an earlier run. It was never
regenerated, so after the three-deck stack was built the harness was still
compiling a SINGLE-DECK payload - no HvUpperDeck, no HV_SLAB_HI, no
HvInsideDeck, none of it. Three performance measurements were taken against it
and reported:

    light march 6 -> 12 steps      +32%   substitution APPLIED, number stands
    shell 2.4 km -> 18 km tall     +31%   HV_SLAB_HI absent: NEVER APPLIED
    losing empty-space skipping    +6%    HvInsideDeck absent: NEVER APPLIED

The two that never applied were run-to-run noise reported as findings, and one
of them carried a headline conclusion - "the empty space is nearly free, and I
expected the opposite". It was nothing of the kind. The base runs alone varied
1.65 / 1.88 / 1.81 s, which is plus or minus seven per cent, so a 3-6 per cent
"effect" was inside the noise floor twice over.

The cause was checking the substitution against the NAME in my own source file
instead of against the file being compiled. Hence `assert_contains` below:
nothing may be measured through a substitution that has not been proven present
in the spliced text first.
"""
import os, re, subprocess, sys

HV = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ENGINE = "/mnt/user-data/uploads/common--SpaceEngineers/Content/Shaders"
CLOUDS = os.path.join(ENGINE, "Transparent/Clouds/Clouds.hlsl")

BEGIN = "// ===================== HV PAYLOAD BEGIN ====================="
END   = "// ====================== HV PAYLOAD END ======================"
MARKER = "HOPELESS VOLUMETRICS SPLICE"
ANCHOR_ALPHA = "Texture2D<float> AlphamaskTexture : register(t1);"
ANCHOR_ALPHA_NEW = "Texture2D<float4> AlphamaskTexture : register(t1);"
ANCHOR_PS = "void __pixel_shader(PsInput input, out float4 output : SV_Target0)"


PAYLOAD_SRC = os.environ.get("HV_PAYLOAD",
                             os.path.join(HV, "shaders/Clouds_HV.hlsl"))


def payload():
    """The payload text, from HV_PAYLOAD if set and the shipped shader if not.

    THIS EXISTS SO THAT NOTHING HAS TO SWAP THE LIVE FILE. Comparing a change
    against a baseline used to mean copying the live shader aside, writing the
    baseline over it, rendering, and copying back. Three ways to be wrong, and
    two of them happened in one session: a restore from a stale backup threw
    away five edits, and a guard that fired BEFORE the swap left the renders
    labelled as the baseline while they came from the new shader - a mislabel
    that would have been reported as "the change does nothing".

    A variant is now just another file. The live one is never touched.
    """
    src = open(PAYLOAD_SRC).read()
    a = src.index(BEGIN)
    b = src.index(END) + len(END)
    # The MARKERS ARE KEPT. tools/validate_payload.sh locates the payload in
    # the spliced file by them and takes the injected defines as the
    # "#define HV_" lines above; stripping them made that tool silently find
    # nothing to check.
    return src[a:b]


def defines(args=("60000", "22", "14", "11", "0.7")):
    exe = os.path.join(HV, "tools/emit.exe")
    if not os.path.exists(exe):
        raise RuntimeError("tools/emit.exe is not built; "
                           "mcs -target:exe -out:tools/emit.exe src/*.cs tools/Emit.cs")
    return subprocess.check_output(["mono", exe] + list(args), text=True)


def end_of_function(src, sig):
    """The closing brace of the function whose signature starts at sig."""
    i = src.index("{", sig)
    depth = 0
    while i < len(src):
        if src[i] == "{":
            depth += 1
        elif src[i] == "}":
            depth -= 1
            if depth == 0:
                return i + 1
        i += 1
    return -1


def build(out="/tmp/spliced.hlsl", emit_args=("60000", "22", "14", "11", "0.7"),
          overrides=None):
    src = open(CLOUDS).read()
    if MARKER in src:
        raise RuntimeError("engine source already spliced")
    if src.count(ANCHOR_ALPHA) != 1:
        raise RuntimeError("expected 1 alphamask declaration, found %d"
                           % src.count(ANCHOR_ALPHA))
    if src.count(ANCHOR_PS) != 1:
        raise RuntimeError("expected 1 __pixel_shader, found %d"
                           % src.count(ANCHOR_PS))
    src = src.replace(ANCHOR_ALPHA, ANCHOR_ALPHA_NEW)
    sig = src.index(ANCHOR_PS)
    end = end_of_function(src, sig)

    d = defines(emit_args)
    for k, v in (overrides or {}).items():
        pat = r"#define %s\s+[0-9.eE+-]+" % re.escape(k)
        if re.search(pat, d):
            d = re.sub(pat, "#define %s %s" % (k, v), d)
        else:
            d = "#define %s %s\n" % (k, v) + d

    text = (src[:sig]
            + "// " + MARKER + " - harness\n"
            + d + "\n" + payload() + "\n"
            + src[end:])
    open(out, "w").write(text)
    return text


def assert_effective(path, **vals):
    """Refuse to measure through a define whose value is not the one in force.

    THE SECOND WAY TO MEASURE NOTHING. assert_contains below catches a
    substitution that never reached the file. This catches one that reached it
    and was then IGNORED.

    Every tunable in the payload is written

        #ifndef HV_OVERSHOOT
        #define HV_OVERSHOOT 240.0
        #endif

    and the plugin's own emitted block, spliced in ABOVE it, already defines
    HV_OVERSHOOT. So the payload line is dead: editing 240.0 in
    shaders/Clouds_HV.hlsl changes the file, changes the spliced text, and
    changes nothing at all about the render.

    Two experiments were run that way and returned byte-identical frames -
    identical mean luminance, identical residual to five decimals - which is
    the only reason it was caught. A less lucky pair of numbers would have been
    reported as "no effect" and believed.

    The supported way to change one of these is build(overrides={...}), which
    rewrites the EMITTED define. This checks the value that actually survives
    the preprocessor: the first definition wins, because every later one is
    guarded.
    """
    t = open(path).read()
    bad = []
    for k, want in vals.items():
        m = re.search(r"^#define\s+%s\s+([^/\r\n]+)" % re.escape(k), t, re.M)
        if not m:
            bad.append("%s is not defined at all" % k)
            continue
        got = m.group(1).strip()
        if abs(float(got) - float(want)) > 1e-9 * max(1.0, abs(float(want))):
            bad.append("%s is %s in force, not %s (a later #define is "
                       "shadowed by this one)" % (k, got, want))
    if bad:
        raise RuntimeError("NOT THE VALUE IN FORCE, so nothing measured "
                           "through it means anything: " + "; ".join(bad))
    return True


def assert_contains(path, *needles):
    """Refuse to measure through a substitution that is not in the file."""
    t = open(path).read()
    missing = [n for n in needles if n not in t]
    if missing:
        raise RuntimeError("NOT IN THE SPLICED FILE, so nothing measured "
                           "through it means anything: " + "; ".join(missing))
    return True


if __name__ == "__main__":
    t = build()
    print("spliced %d chars -> /tmp/spliced.hlsl" % len(t))
    for n in ("HvUpperDeck", "HvInsideDeck", "HV_SLAB_HI", "HV_SLAB_LO",
              "HV_THINNEST_DECK", "HV_LIGHT_STEPS", "HV_MID_BASE",
              "HV_HIGH_BASE", "HvLowDeck"):
        print("  %-18s %s" % (n, "present" if n in t else "MISSING"))
