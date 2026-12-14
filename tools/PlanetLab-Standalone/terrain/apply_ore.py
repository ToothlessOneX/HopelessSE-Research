"""
Re-apply a subscriber's ore edits to v2 after a Workshop update.

WHY THIS IS NEEDED, AND WHY AN OVERRIDE MOD IS NOT THE ANSWER.

The obvious advice is "put your edits in a small mod loaded after
ProceduralSystems". It does not work, and it fails in a way that wastes a day.

Definitions do replace: MyDefinitionManager.InitPlanetGeneratorDefinitions ends
in MyDefinitionSet.AddOrReplaceDefinition, so the last mod to declare a subtype
wins outright -- there is no field-level merge. But the MAPS are found through
the CONTEXT of the mod that declared it:

    MyPlanetTextureMapProvider.TryGetPlanetTexture
        context.ModPathData + "PlanetDataFiles" + <FolderName>
        falling back only to MyFileSystem.ContentPath, the BASE GAME

Nothing searches other mods. So an override mod that redeclares
ProcSys_Continental to change three ore rows also takes ownership of where its
heightmaps live, looks for them in its own folder, finds nothing, and falls
back to the base game where a ProcSys planet has never existed. You get a
planet with no maps. The only way to make the override whole is to copy the
PlanetDataFiles folder into it too, which is hundreds of megabytes duplicated
to change three lines of XML.

SO: EDIT IN PLACE, AND MAKE PUTTING IT BACK ONE COMMAND.

A Workshop update replaces the mod folder, so edits inside it cannot survive.
What survives is anything outside it. Keep the ore file in Storage, run this
after an update, and the edits are back. The file is the source of truth; the
.sbc is a build artefact of it.

    python3 -m terrain.apply_ore                    put my ore back
    python3 -m terrain.apply_ore --check            say what would change
    python3 -m terrain.apply_ore --export           write today's ore out as a
                                                    starting file

FILE FORMAT -- one entry per planet, only the planets you care about:

    {
      "ProcSys_Continental": {
        "rows": [
          {"value": 1, "type": "Iron_02",  "start": 4,  "depth": 3},
          {"value": 4, "type": "Cobalt",   "start": 25, "depth": 4},
          {"value": 8, "type": "Platinum", "start": 60, "depth": 2}
        ]
      }
    }

THE VALUE IS THE PART THAT MATTERS AND THE PART PEOPLE GET WRONG.

`value` is the byte painted into the ore channel of that planet's maps, and the
maps already shipped. Keep the values the planet already uses and you are
changing WHICH ORE each existing deposit is and HOW DEEP it starts, with no map
work at all. Invent a new value and the game looks it up in m_ores, misses, and
yields nothing: ore that is painted and never spawns, with nothing logged.
--check refuses on an unknown value for exactly that reason.
"""
import io
import json
import os
import re
import sys

from . import ore_spec as OS

DEF_NAME = "ProcSys_PlanetGenerators.sbc"


def _storage_dir():
    """Where the ore file lives: outside the mod, so an update cannot reach it."""
    app = os.environ.get("APPDATA")
    if app:
        return os.path.join(app, "SpaceEngineers", "Storage", "ProceduralSystems")
    return os.path.join(os.path.expanduser("~"), ".procsys")


def _find_sbc(start=None):
    here = start or os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    for up in (os.path.join(here, os.pardir, "Data", DEF_NAME),
               os.path.join(here, "Data", DEF_NAME)):
        if os.path.exists(up):
            return os.path.abspath(up)
    return None


def _blocks(text):
    """Every definition in the file, as (subtype, start, end) over its whole element."""
    out = []
    for m in re.finditer(r"<SubtypeId>(ProcSys_\w+)</SubtypeId>", text):
        open_at = text.rfind("<Definition", 0, m.start())
        if open_at < 0:
            continue
        end = text.find("</Definition>", m.end())
        if end < 0:
            continue
        out.append((m.group(1), open_at, end + len("</Definition>")))
    return out


def declared(text, subtype):
    for name, a, b in _blocks(text):
        if name != subtype:
            continue
        om = re.search(r"<OreMappings>(.*?)</OreMappings>", text[a:b], re.S)
        return OS.rows_from_xml(om.group(1)) if om else []
    return None


def export(text):
    """Today's ore, as a file somebody can edit."""
    out = {}
    for name, a, b in _blocks(text):
        om = re.search(r"<OreMappings>(.*?)</OreMappings>", text[a:b], re.S)
        if not om:
            continue
        rows = OS.rows_from_xml(om.group(1))
        out[name] = {"rows": [{"value": v, "type": t, "start": s, "depth": d}
                              for v, t, s, d, _ in rows]}
    return out


def _rows_of(entry, existing):
    rows = []
    for r in entry.get("rows", []):
        infl = int(r.get("influence", 15))
        rows.append((int(r["value"]), str(r["type"]),
                     int(r.get("start", 1)), int(r.get("depth", 1)), infl))
    return rows


def apply(text, wanted, check_only=False):
    """
    Put `wanted` into the .sbc text. Returns (new_text, [messages], [problems]).

    IDEMPOTENT ON PURPOSE. Running it twice is what a subscriber will do after
    every update, often without remembering whether they already had; the
    second run must be a no-op rather than a second edit.
    """
    msgs, bad = [], []
    for subtype, entry in sorted(wanted.items()):
        have = declared(text, subtype)
        if have is None:
            bad.append("%s is not in the file" % subtype)
            continue

        rows = _rows_of(entry, have)
        if not rows:
            bad.append("%s lists no rows" % subtype)
            continue

        known = set(v for v, _, _, _, _ in have)
        unknown = sorted(set(v for v, _, _, _, _ in rows) - known)
        if unknown:
            # The whole point of the warning: the maps already shipped, and a
            # value they do not carry is ore that never spawns.
            bad.append("%s: value(s) %s are not painted into its maps, so that ore "
                       "would never spawn. Keep to %s, or repaint the maps first."
                       % (subtype, unknown, sorted(known)))
            continue

        if rows == have:
            msgs.append("%s already as asked" % subtype)
            continue

        for name, a, b in _blocks(text):
            if name != subtype:
                continue
            block = text[a:b]
            new = OS.replace_ore_mappings(block, OS.OreSpec(rows=rows))
            if not check_only:
                text = text[:a] + new + text[b:]
            msgs.append("%s: %d rows -> %d" % (subtype, len(have), len(rows)))
            break
    return text, msgs, bad


def main(argv):
    check = "--check" in argv
    do_export = "--export" in argv

    sbc = _find_sbc()
    if not sbc:
        print("no %s found next to this script" % DEF_NAME)
        return 1
    text = io.open(sbc, encoding="utf-8").read()

    store = _storage_dir()
    path = os.path.join(store, "ore_overrides.json")

    if do_export:
        if not os.path.isdir(store):
            os.makedirs(store)
        io.open(path, "w", encoding="utf-8").write(
            json.dumps(export(text), indent=2, sort_keys=True))
        print("wrote %s" % path)
        print("Edit it, then run this again without --export to apply.")
        return 0

    if not os.path.exists(path):
        print("no ore file at %s" % path)
        print("Run with --export to start one from what the mod ships today.")
        return 1

    wanted = json.load(io.open(path, encoding="utf-8"))
    new, msgs, bad = apply(text, wanted, check_only=check)

    for m in msgs:
        print("  " + m)
    for b in bad:
        print("  REFUSED: " + b)

    if bad:
        print("nothing written")
        return 1
    if check:
        print("check only, nothing written")
        return 0
    if new == text:
        print("already up to date")
        return 0

    backup = sbc + ".before-ore"
    if not os.path.exists(backup):
        io.open(backup, "w", encoding="utf-8").write(text)
        print("  kept the original at %s" % os.path.basename(backup))
    io.open(sbc, "w", encoding="utf-8").write(new)
    print("applied to %s" % sbc)
    print("Re-run this after any Workshop update; the mod folder is replaced, "
          "your ore file is not.")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
