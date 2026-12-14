# fish_merge_looks.py - put the photo study (research/looks.jsonl, later lines win; research/fish_looks.md first batch, "(Genus species)")
# and the literature fills (fish_temp_lit.json, fish_swim_lit.json, when present) into fish_species_db.json. (saved tool)
# usage: python3 fish_merge_looks.py <research dir>
import sys, os, json, re
R = sys.argv[1]; P = lambda n: os.path.join(R, n)
db = json.load(open(P("fish_species_db.json")))
alias = {}
for n, e in db.items():
    alias[n] = n
    if e.get("fb_name"): alias[e["fb_name"]] = n
looks = {}
for l in open(P("looks.jsonl")):
    if l.strip():
        o = json.loads(l); looks[alias.get(o["name"], o["name"])] = o
md = open(P("fish_looks.md")).read()
for m in re.finditer(r"^- (.+?) \(([A-Z][a-z]+ [a-z]+)\) -- (.+?)(?=^- |^## |\Z)", md, re.S | re.M):
    n = alias.get(m.group(2), m.group(2))
    if n in db: db[n]["looks_notes"] = " ".join(m.group(3).split())
for n, o in looks.items():
    if n in db: db[n]["looks"] = {k: v for k, v in o.items() if k != "name"}
for fn, key in (("fish_temp_lit.json", "temp_lit"), ("fish_swim_lit.json", "swim_lit")):
    if os.path.exists(P(fn)):
        for n, v in json.load(open(P(fn))).items():
            n = alias.get(n, n)
            if n in db: db[n][key] = v
for n, e in db.items():                                 # a cited literature mode replaces a genus/family/order majority guess
    sl = e.get("swim_lit") or {}
    if sl.get("cruise_mode") and "majority" in (e.get("_filled_from") or {}).get("swim_mode", "majority"):
        e["swim_mode"] = sl["cruise_mode"]; e.setdefault("_filled_from", {})["swim_mode"] = "fish_swim_lit.json (" + str(sl.get("level")) + " level, cited)"
        if sl.get("burst_mode"): e["swim_burst_mode"] = sl["burst_mode"]
    if (e.get("_filled_from") or {}).get("swim_mode", "").startswith("swimming.AdultMode, order"): e["swim_mode_unverified"] = True
json.dump(db, open(P("fish_species_db.json"), "w"), indent=1, default=str)
c = lambda k: sum(1 for e in db.values() if e.get(k))
print(len(db), "species; looks", c("looks"), "looks_notes", c("looks_notes"), "either", sum(1 for e in db.values() if e.get("looks") or e.get("looks_notes")),
      "temp_lit", c("temp_lit"), "swim_lit", c("swim_lit"))
print("no looks:", [n for n, e in db.items() if not (e.get("looks") or e.get("looks_notes"))])
