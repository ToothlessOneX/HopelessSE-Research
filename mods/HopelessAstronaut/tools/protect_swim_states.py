import argparse
import copy
import re
import xml.etree.ElementTree as ET
from pathlib import Path

TARGETS = {"Jetpack", "JetpackWithTools", "JumpFall/FallStart"}
BLOCKED_SOURCES = {"Any", "Swim", "SwimIdle"}


def tag_name(tag):
    return tag.rsplit("}", 1)[-1]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("input")
    ap.add_argument("output")
    args = ap.parse_args()
    src = Path(args.input).read_text(encoding="utf-8-sig")
    root = ET.fromstring(src)
    machine = next((e for e in root.iter() if tag_name(e.tag) == "StateMachine" and
                    any(tag_name(c.tag) == "Name" and c.text == "SMBody" for c in e)), None)
    if machine is None:
        raise SystemExit("SMBody state machine not found")
    nodes_el = next(c for c in machine if tag_name(c.tag) == "Nodes")
    state_names = []
    for node in nodes_el:
        name_el = next((c for c in node if tag_name(c.tag) == "Name"), None)
        if name_el is not None and name_el.text:
            state_names.append(name_el.text)
    allowed_sources = [n for n in state_names if n not in BLOCKED_SOURCES]
    replacements = 0
    clones = 0

    pattern = re.compile(r"<Transition\b(?![^>]*?/\s*>)[^>]*>.*?</Transition>", re.S)
    def replace(match):
        nonlocal replacements, clones
        block = match.group(0)
        open_tag = block[:block.find(">") + 1]
        attrs = dict(re.findall(r'([A-Za-z_:][\w:.-]*)="([^"]*)"', open_tag))
        if (attrs.get("From") != "Any" or attrs.get("To") not in TARGETS or
                "<Conditions>" not in block):
            return block
        line_start = src.rfind("\n", 0, match.start()) + 1
        prefix = src[line_start:match.start()]
        indent = prefix if not prefix.strip() else "            "
        rendered = []
        for state in allowed_sources:
            rendered.append(block.replace('From="Any"', f'From="{state}"', 1))
        replacements += 1
        clones += len(rendered)
        return ("\n" + indent).join(rendered)

    result, found = pattern.subn(replace, src)
    # Verify the exact dangerous wildcard paths are gone and every emitted transition is valid XML.
    out_root = ET.fromstring(result)
    out_machine = next(e for e in out_root.iter() if tag_name(e.tag) == "StateMachine" and
                       any(tag_name(c.tag) == "Name" and c.text == "SMBody" for c in e))
    transitions = [e for e in out_machine.iter() if tag_name(e.tag) == "Transition"]
    for transition in transitions:
        if (tag_name(transition.tag) == "Transition" and transition.get("From") == "Any" and
                transition.get("To") in TARGETS and
                any(tag_name(e.tag) == "Conditions" for e in transition)):
            raise SystemExit("A conditional Any flight/fall transition remains: " + str(transition.attrib))
    if not any(e.get("Name") == "swim_start" and e.get("From") == "Any" and
               e.get("To") == "SwimIdle" for e in transitions):
        raise SystemExit("swim_start transition was not preserved")
    Path(args.output).write_text(result, encoding="utf-8")
    if replacements:
        print(f"Expanded {replacements} automatic Any transitions into {clones} explicit sources; excluded {', '.join(sorted(BLOCKED_SOURCES))}.")
    else:
        print("Swim-state guard already applied; no changes needed.")
    print("Preserved swim_start; controller XML is valid.")

if __name__ == "__main__":
    main()


