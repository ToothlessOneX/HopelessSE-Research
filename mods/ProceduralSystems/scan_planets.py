#!/usr/bin/env python3
"""
scan_planets.py - read planet mods and write the config entries for
Procedural Systems.

    python scan_planets.py <folder or .sbc> [more...]
    python scan_planets.py --mods            scan every mod you have installed

    python scan_planets.py --workshop        scan subscribed workshop mods

It finds planet generator definitions, pulls out the SubtypeId, HillParams,
gravity, falloff, atmosphere and ore mappings, and prints the blocks to paste
into ProcSys_config.xml: the generator pool entries, the CustomPlanets
metadata, and -- if it spots one -- a Singularity block for a black hole.

Why the metadata matters: a subtype dropped into a pool will spawn, but
without HillParams the mod cannot predict the octree storage size and the
planet lands off its intended orbit; without ore data /procsys ores and find
have nothing to report; without gravity and atmosphere the GPS survey line is
blank.

Requires nothing but Python 3.
"""

import os
import re
import sys
import glob
import xml.etree.ElementTree as ET

APPDATA_MODS = os.path.join(
    os.environ.get("APPDATA", ""), "SpaceEngineers", "Mods")

# Subscribed workshop content, if Steam is where it usually is. Space
# Engineers is app 244850. A second library on another drive is common, so
# every plausible root is tried and the ones that exist are used.
WORKSHOP_ROOTS = [
    os.path.join(os.environ.get("ProgramFiles(x86)", r"C:\Program Files (x86)"),
                 "Steam", "steamapps", "workshop", "content", "244850"),
]
for _drive in "CDEFG":
    WORKSHOP_ROOTS.append(
        r"%s:\SteamLibrary\steamapps\workshop\content\244850" % _drive)
    WORKSHOP_ROOTS.append(
        r"%s:\Steam\steamapps\workshop\content\244850" % _drive)

# A body with gravity like this is not a planet anyone lands on. Terminus
# ships 100000g; the threshold is set low enough to catch a more modest black
# hole mod and high enough that no habitable world trips it.
SINGULARITY_GRAVITY_G = 50.0

ORE_FAMILY = [
    ("uranium", "Uranium"), ("uranin", "Uranium"), ("carnotite", "Uranium"),
    ("autunite", "Uranium"),
    ("platinum", "Platinum"), ("sperry", "Platinum"), ("niggl", "Platinum"),
    ("gold", "Gold"), ("electrum", "Gold"), ("petzite", "Gold"),
    ("porphyry", "Gold"),
    ("silver", "Silver"), ("galena", "Silver"), ("chlorarg", "Silver"),
    ("magnesium", "Magnesium"), ("cobalt", "Cobalt"), ("silicon", "Silicon"),
    ("nickel", "Nickel"), ("iron", "Iron"), ("ice", "Ice"), ("stone", "Stone"),
]


def ore_family(type_name):
    t = (type_name or "").lower()
    for key, fam in ORE_FAMILY:
        if key in t:
            return fam
    return None


def find_sbc_files(target):
    """Every .sbc under a path, or the file itself."""
    if os.path.isfile(target):
        return [target] if target.lower().endswith(".sbc") else []
    out = []
    for root, _dirs, files in os.walk(target):
        for f in files:
            if f.lower().endswith(".sbc"):
                out.append(os.path.join(root, f))
    return out


def parse_planets(path):
    """
    Planet definitions in one sbc.

    Keen writes these two different ways in a single file - a flat
    <Definition xsi:type="PlanetGeneratorDefinition"> and a nested
    <PlanetGeneratorDefinitions><PlanetGeneratorDefinition> - and mods copy
    whichever they saw first, so both have to be handled.
    """
    try:
        text = open(path, encoding="utf-8-sig", errors="replace").read()
    except Exception:
        return []
    if "PlanetGeneratorDefinition" not in text:
        return []

    try:
        root = ET.fromstring(text)
    except ET.ParseError as exc:
        print("  ! %s: XML error, skipped (%s)" % (os.path.basename(path), exc))
        return []

    found = []
    XSI = "{http://www.w3.org/2001/XMLSchema-instance}type"
    for el in root.iter():
        tag = el.tag.split("}")[-1]
        is_planet = (tag == "PlanetGeneratorDefinition" or
                     (tag == "Definition" and
                      (el.get(XSI) or "").endswith("PlanetGeneratorDefinition")))
        if not is_planet:
            continue

        sub = el.find("Id/SubtypeId")
        if sub is None or not (sub.text or "").strip():
            continue
        info = {"subtype": sub.text.strip(), "file": path}

        hp = el.find("HillParams")
        if hp is not None:
            try:
                info["hillmax"] = float(hp.get("Max"))
            except (TypeError, ValueError):
                pass

        g = el.find("SurfaceGravity")
        if g is not None and g.text:
            try:
                info["gravity"] = float(g.text)
            except ValueError:
                pass

        fall = el.find("GravityFalloffPower")
        if fall is not None and fall.text:
            try:
                info["falloff"] = float(fall.text)
            except ValueError:
                pass

        atm = el.find("HasAtmosphere")
        if atm is not None and atm.text:
            info["atmosphere"] = atm.text.strip().lower() == "true"

        breath = el.find("Atmosphere/Breathable")
        if breath is not None and breath.text:
            info["breathable"] = breath.text.strip().lower() == "true"

        ores = {}
        for ore in el.iter():
            if ore.tag.split("}")[-1] != "Ore":
                continue
            fam = ore_family(ore.get("Type"))
            if not fam:
                continue
            try:
                start = int(ore.get("Start", "1"))
            except ValueError:
                start = 1
            if fam not in ores or start < ores[fam]:
                ores[fam] = start
        if ores:
            info["ores"] = ores

        # inheriting planets take their parent's ores unless they override
        inherit = el.find("InheritFrom")
        if inherit is not None and inherit.text:
            info["inherits"] = inherit.text.strip()

        found.append(info)
    return found


def emit(planets):
    if not planets:
        print("\nNo planet definitions found.")
        return

    print("\n" + "=" * 68)
    print("Found %d planet definition(s)" % len(planets))
    print("=" * 68)

    holes = [p for p in planets
             if p.get("gravity", 0.0) >= SINGULARITY_GRAVITY_G]
    hole_names = set(h["subtype"] for h in holes)

    print("\n--- 1. Add the subtypes to a generator pool ---")
    print("Put each planet in whichever pool suits it. Listing one twice")
    print("doubles its odds.\n")
    for p in planets:
        # A black hole is deliberately absent from this list. It belongs in
        # the Singularity block below, which places it at the system centre
        # with a derived clearance radius -- drawn from a generator pool it
        # would land on an ordinary orbit with nothing kept away from it.
        if p["subtype"] in hole_names:
            print("    <!-- %s: %.0fg, see the Singularity block below. Do NOT"
                  " put this in a pool. -->" % (p["subtype"], p.get("gravity", 0.0)))
            continue
        note = []
        if p.get("atmosphere") is False:
            note.append("airless, suits MoonGenerators")
        if p.get("breathable"):
            note.append("breathable, suits InnerGenerators")
        print("    <Subtype>%s</Subtype>%s"
              % (p["subtype"], "      <!-- %s -->" % ", ".join(note) if note else ""))

    print("\n--- 2. Paste this CustomPlanets block into ProcSys_config.xml ---")
    print("It replaces any existing <CustomPlanets> section.\n")
    print("  <CustomPlanets>")
    for p in planets:
        attrs = ['SubtypeId="%s"' % p["subtype"]]
        if "hillmax" in p:
            attrs.append('HillMax="%.3f"' % p["hillmax"])
        if "gravity" in p:
            attrs.append('Gravity="%.2f"' % p["gravity"])
        if p.get("breathable"):
            attrs.append('Breathable="true"')
        if p.get("atmosphere") is False:
            attrs.append('Airless="true"')
        ores = p.get("ores") or {}
        if "Ice" in ores:
            attrs.append('HasIce="true"')
        if ores:
            ordered = sorted(ores.items(), key=lambda kv: kv[1])
            attrs.append('Ores="%s"'
                         % ", ".join("%s %d" % (k, v) for k, v in ordered))
        print("    <Planet %s />" % " ".join(attrs))
    print("  </CustomPlanets>")

    if holes:
        print("\n--- 3. Black hole detected: paste this Singularity block ---")
        print("These fields replace the shipped defaults in ProcSys_config.xml.")
        print("The mod derives the clearance radius from the gravity and the")
        print("size, so getting these two right is what keeps the innermost")
        print("planet out of the well.\n")
        h = holes[0]
        if len(holes) > 1:
            print("    <!-- %d candidates found; the first is used below. -->"
                  % len(holes))
        print("  <SingularityEnabled>true</SingularityEnabled>")
        print("  <SingularityChance>0.08</SingularityChance>")
        # Display name, not the SubtypeId. Terminus's subtype is
        # "Terminus (Black Hole)", which is correct in SingularitySubtypes and
        # unwieldy on a GPS marker, so the parenthetical is dropped here.
        display = h["subtype"].split("(")[0].strip() or h["subtype"]
        print("  <SingularityName>%s</SingularityName>" % display)
        print("  <SingularitySizeKm>120</SingularitySizeKm>")
        if "hillmax" in h:
            print("  <SingularityHillMax>%.3f</SingularityHillMax>" % h["hillmax"])
        print("  <SingularityGravityG>%.0f</SingularityGravityG>" % h["gravity"])
        if "falloff" in h:
            print("  <SingularityGravityFalloff>%.2f</SingularityGravityFalloff>"
                  % h["falloff"])
        print("  <SingularitySubtypes>")
        for c in holes:
            print("    <Subtype>%s</Subtype>" % c["subtype"])
        print("  </SingularitySubtypes>")

    missing = [p["subtype"] for p in planets if "hillmax" not in p]
    if missing:
        print("\nNote: no HillParams found for: %s" % ", ".join(missing))
        print("Those inherit from a stock planet, so the mod's default is")
        print("usually right. If one lands off its orbit, add HillMax by hand.")

    inheriting = [(p["subtype"], p["inherits"]) for p in planets
                  if "inherits" in p and not p.get("ores")]
    if inheriting:
        print("\nNote: these inherit ores from a parent, so no Ores attribute")
        print("was written. The mod already knows the stock parents:")
        for sub, par in inheriting:
            print("    %s inherits %s" % (sub, par))


def main():
    args = sys.argv[1:]
    if not args:
        print(__doc__)
        return

    targets = []
    if "--workshop" in args:
        roots = [r for r in WORKSHOP_ROOTS if os.path.isdir(r)]
        if not roots:
            print("No Steam workshop folder for Space Engineers found. Tried:")
            for r in WORKSHOP_ROOTS:
                print("    %s" % r)
            print("Pass the folder directly instead.")
            return
        for root in roots:
            subs = [os.path.join(root, d) for d in os.listdir(root)
                    if os.path.isdir(os.path.join(root, d))]
            targets.extend(subs)
            print("Scanning %d subscribed mod(s) in %s" % (len(subs), root))
    elif "--mods" in args:
        if not os.path.isdir(APPDATA_MODS):
            print("Could not find %s" % APPDATA_MODS)
            return
        targets = [os.path.join(APPDATA_MODS, d)
                   for d in os.listdir(APPDATA_MODS)
                   if os.path.isdir(os.path.join(APPDATA_MODS, d))]
        print("Scanning %d mod folder(s) in %s" % (len(targets), APPDATA_MODS))
    else:
        targets = args

    planets = []
    seen = set()
    for t in targets:
        for sbc in find_sbc_files(t):
            for p in parse_planets(sbc):
                if p["subtype"] in seen:
                    continue
                seen.add(p["subtype"])
                planets.append(p)

    planets.sort(key=lambda p: p["subtype"].lower())
    emit(planets)


if __name__ == "__main__":
    main()
