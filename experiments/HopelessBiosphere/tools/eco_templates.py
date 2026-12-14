# eco_templates.py (2026-11-01, v0.20 food web): builds Data/eco_templates.json, the food-web template of each habitat, from REAL published
# Ecopath models (EcoBase downloads in research/ecobase/ecobase_models.json; Lake Annecy read from Janjua & Gerdeaux 2009, Tables I-II).
# Every group keeps its published B (t/km2 wet = g/m2), P/B, Q/B, EE and diet. Fish groups become "slots": our species (Data/fish_eco.csv)
# are matched to the nearest slot of their habitat's template by trophic level and diet (FishBase diet shares: zooplankton, zoobenthos,
# plants+detritus, nekton) and take the slot's biomass and rates; a slot with no species of ours stays as an "other fish" pool, so the web
# is always complete (we model 298 of about 35,000 fish species).
# usage: python3 eco_templates.py <research/ecobase dir> <Data/fish_eco.csv> <out json>   (saved tool)
import sys, json, re, math
R, FISH, OUT = sys.argv[1:4]
models = json.load(open(f"{R}/ecobase_models.json")); models.update(json.load(open(f"{R}/lake_annecy.json")))

# habitat -> template model id, and the fish groups (seq) of each template (hand-read from the group lists; non-fish vertebrates such as
# mammals, birds and turtles stay as their own groups)
# (model id, fish group seqs, design water temperature C: the model's own mean where published, else the habitat's; species must
# tolerate it (FishBase temperature range))
TEMPL = {
 "reef":     ("499", [4,5,8,9,10,11,12,13,14], 26),
 "kelp":     ("48",  [1,3,6,7,9,10,11,12,14,18,21,27,32], 14),
 "seagrass": ("497", [1,2,3,4,5,6,7,10,11,12,13,14,15,16,17,27,34,36], 19),
 "open_cold": ("457", list(range(5,49)), 10),
 "open_warm": ("738", list(range(11,40)), 16),
 "open_trop": ("459", list(range(6,24)), 28),
 "deep":     ("522", [1,2,3,4,5,6,7,8,9,13], 13),
 "polar":    ("63",  [2,5,6,8,10,11,12,13,14,15,16,17,18,19,21,23,24,25,26], 3),
 "polar_s":  ("756", [19,20,21,22,23], 0),
 "lake":     ("lake_annecy", list(range(1,13)), 12),
}
ZOO = re.compile(r"zooplank|zoopl|zoo$|^zoo,|zoo,|micro-zool|krill|euphaus|salp|copepod|cladoc|rotif|protoz|larvae|micro-zool|mesopelagic crust|gelatin", re.I)
PLANT = re.compile(r"phyto|alga|seaweed|macrophyt|posidonia|grass|microflora|microphyt|production|turf|cca|kelp", re.I)
DET = re.compile(r"detrit|marine snow|carcass|discard|POM|DOM", re.I)

def cat(g, fishset):
    if g["s"] in fishset: return "nekton"
    if g["pp"] == 2 or DET.search(g["n"]): return "plants"          # FishBase puts detritus with plants
    if g["pp"] == 1 or PLANT.search(g["n"]): return "plants"
    if ZOO.search(g["n"]): return "zooplankton"
    if re.search(r"squid|cephalop|octop|cuttle", g["n"], re.I): return "nekton"
    if re.search(r"whale|dolphin|seal|bird|penguin|turtle|iguana|cetacean|sea lion", g["n"], re.I): return "nekton"
    return "zoobenthos"

def trophic_levels(groups):
    by = {g["s"]: g for g in groups}; tl = {g["s"]: 1.0 for g in groups}
    for _ in range(60):
        for g in groups:
            if g["pp"] in (1, 2) or not g["diet"]: continue
            tot = sum(p for s, p in g["diet"] if s in by) or 1
            tl[g["s"]] = 1 + sum(p / tot * tl[s] for s, p in g["diet"] if s in by)
    return tl

# taxonomy (family from research/fish_species_db.json, FishBase): elasmobranch families, and slots that name a taxon take it first
DB = json.load(open(f"{R}/../fish_species_db.json")); DB = DB if isinstance(DB, dict) else {x["species"]: x for x in DB}
ELASMO = {"Carcharhinidae","Lamnidae","Sphyrnidae","Squalidae","Rhincodontidae","Cetorhinidae","Alopiidae","Ginglymostomatidae","Hexanchidae","Somniosidae",
          "Triakidae","Scyliorhinidae","Odontaspididae","Orectolobidae","Heterodontidae","Etmopteridae","Dalatiidae","Squatinidae","Pristidae",
          "Rajidae","Dasyatidae","Myliobatidae","Mobulidae","Urotrygonidae","Rhinobatidae","Torpedinidae","Narcinidae","Gymnuridae","Potamotrygonidae",
          "Aetobatidae","Chimaeridae","Arhynchobatidae","Rhinopteridae","Urolophidae"}
ELASMO_SLOT = re.compile(r"shark|ray|skate|spurdog", re.I)
TAXON = [  # (slot name pattern, species test on (genus species, family))
 (r"parrotfish", lambda n,f: f == "Scaridae"), (r"wrasse", lambda n,f: f == "Labridae"), (r"gobies", lambda n,f: f == "Gobiidae"),
 (r"blenn", lambda n,f: f in ("Blenniidae","Tripterygiidae","Labrisomidae")), (r"pipefish", lambda n,f: f == "Syngnathidae"),
 (r"mullet", lambda n,f: f == "Mugilidae"), (r"red mulet", lambda n,f: f == "Mullidae"), (r"diplodus|pagellus", lambda n,f: f == "Sparidae"),
 (r"grouper|comber", lambda n,f: f == "Serranidae"), (r"scorpionfish", lambda n,f: f == "Scorpaenidae"), (r"salema", lambda n,f: n.startswith("Sarpa")),
 (r"corallivor", lambda n,f: f == "Chaetodontidae"), (r"^cod \(adult", lambda n,f: n == "Gadus morhua"), (r"^haddock \(adult", lambda n,f: n.startswith("Melanogrammus")),
 (r"^whiting \(adult", lambda n,f: n.startswith("Merlangius")), (r"^saithe \(adult", lambda n,f: n.startswith("Pollachius")), (r"^hake", lambda n,f: f == "Merlucciidae"),
 (r"herring \(adult|adult herring", lambda n,f: n == "Clupea harengus"), (r"^sprat", lambda n,f: n.startswith("Sprattus")), (r"^mackerel", lambda n,f: f == "Scombridae"),
 (r"horse mackerel", lambda n,f: n.startswith("Trachurus")), (r"sandeel", lambda n,f: f == "Ammodytidae"), (r"plaice|dab|flounder|lemon sole|witch|halibut", lambda n,f: f == "Pleuronectidae"),
 (r"^sole", lambda n,f: f == "Soleidae"), (r"turbot", lambda n,f: f == "Scophthalmidae"), (r"monkfish", lambda n,f: f == "Lophiidae"), (r"gurnard", lambda n,f: f == "Triglidae"),
 (r"dragonet", lambda n,f: f == "Callionymidae"), (r"wolf", lambda n,f: f == "Anarhichadidae"), (r"polar cod", lambda n,f: n.startswith("Boreogadus") or n.startswith("Arctogadus")),
 (r"adult capelin", lambda n,f: n.startswith("Mallotus")), (r"redfish", lambda n,f: n.startswith("Sebastes")), (r"salmon", lambda n,f: f == "Salmonidae"),
 (r"myctophid", lambda n,f: f == "Myctophidae"), (r"macrourid", lambda n,f: f == "Macrouridae"), (r"^pike", lambda n,f: f == "Esocidae"),
 (r"perch adult", lambda n,f: f == "Percidae"), (r"^roach", lambda n,f: n.startswith("Rutilus")), (r"^tench", lambda n,f: n.startswith("Tinca")),
 (r"^trout", lambda n,f: n.startswith("Salmo ") or n.startswith("Oncorhynchus")), (r"^burbot", lambda n,f: f == "Lotidae"),
 (r"arctic char >", lambda n,f: n.startswith("Salvelinus")), (r"whitefish >", lambda n,f: n.startswith("Coregonus")), (r"cyprinid", lambda n,f: f in ("Cyprinidae","Leuciscidae")),
 (r"on-shelf fish|n\. rossii|gunnari|gibberifrons", lambda n,f: f in ("Nototheniidae","Channichthyidae","Artedidraconidae","Bathydraconidae")),
]
species = []
for l in open(FISH):
    if not l[:1].isdigit(): continue
    c = l.rstrip("\n").split(",")
    species.append(dict(row=int(c[0]), name=c[1], hab=c[2], env=c[3], tl=float(c[5]), linf=float(c[11]), tmin=float(c[8]), tmax=float(c[10]),
                        diet=dict(zooplankton=float(c[24]), zoobenthos=float(c[25]), plants=float(c[26]), nekton=float(c[27])),
                        fam=(DB.get(c[1]) or {}).get("family") or ""))
# habitats a species may use (same rule as Core/FishEco.HabitatMatch: its own habitat at 1, neighbours at 0.3)
NEAR = {"reef": ["seagrass"], "kelp": ["seagrass", "open"], "seagrass": ["kelp", "reef", "open"], "open": ["kelp", "seagrass", "deep"],
        "deep": ["open"], "polar": ["deep", "open"], "lake": []}

out = {"source_note": "Groups, B (t/km2 wet), P/B, Q/B (1/y), EE and diets are the published Ecopath values (EcoBase / paper); slot assignment is ours", "templates": {}}
for hab, (mid, fishseq, tdesign) in TEMPL.items():
    m = models[mid]; groups = sorted(m["groups"], key=lambda g: g["s"]); fs = set(fishseq); tl = trophic_levels(groups)
    by = {g["s"]: g for g in groups}
    G = []
    for g in groups:
        d = {}
        tot = sum(p for s, p in g["diet"] if s in by)
        for s, p in g["diet"]:
            if s in by: k = cat(by[s], fs); d[k] = d.get(k, 0) + p / (tot or 1)
        G.append(dict(seq=g["s"], name=g["n"], kind=("fish" if g["s"] in fs else "producer" if g["pp"] == 1 else "detritus" if g["pp"] == 2 else
                        "producer_part" if (g["pp"] or 0) > 0 and g["pp"] < 1 else "consumer"),
                      pp=g["pp"], B=g["B"], PB=g["PB"], QB=g["QB"], EE=g["EE"], TL=round(tl[g["s"]], 3),
                      diet=[[s, p] for s, p in g["diet"] if s in by], dietcat={k: round(v, 3) for k, v in d.items()}))
    JUV = re.compile(r"juv|yoy|<\s*\d|\(0-|\(1\)|\(1-3\)|hatchling|egg|larva|small -|- small", re.I)
    slots = [g for g in G if g["kind"] == "fish" and not JUV.search(g["name"])]
    # match: our species that can live in this habitat (fresh only in lakes, salt only at sea)
    base = "polar" if hab == "polar_s" else "open" if hab.startswith("open") else hab
    assign = {}
    for sp in species:
        fresh = "F" in sp["env"]; salt = "M" in sp["env"] or "B" in sp["env"]
        if base == "lake" and not fresh: continue
        if base != "lake" and not salt: continue
        if sp["hab"] != base and base not in NEAR.get(sp["hab"], []): continue
        if (hab.startswith("open") or hab.startswith("polar")) and not (sp["tmin"] - 1 <= tdesign <= sp["tmax"] + 1): continue
        # (temperature only picks between the variants of one habitat; FishBase range with a 1 C margin, GAME CHOICE)
        el = sp["fam"] in ELASMO
        named = [g for g in slots for pat, test in TAXON if re.search(pat, g["name"], re.I) and test(sp["name"], sp["fam"])]
        ok = [g for g in slots if (ELASMO_SLOT.search(g["name"]) is not None) == el or re.search(r"sharks and jacks|pelagic predators|large demersal", g["name"], re.I)]
        pool = named or ok or slots
        best = min(pool, key=lambda g: abs(g["TL"] - sp["tl"]) + sum(abs(g["dietcat"].get(k, 0) - sp["diet"][k]) for k in sp["diet"]))
        assign[sp["row"]] = best["seq"]
    out["templates"][hab] = dict(temp_design=tdesign, model=mid, name=m["name"], ref=m.get("ref"), url=m.get("url"), units=m.get("units"), groups=G, species_slot=assign)
    used = {}; [used.setdefault(v, []).append(k) for k, v in assign.items()]
    print(f"{hab:9} {m['name'][:32]:32} {len(G):3} groups, {len(slots):2} fish slots, {len(assign):3} of our species; slots filled {len(used)}/{len(slots)}")
json.dump(out, open(OUT, "w"), indent=0)
# plain-text copy for the plugin (no JSON reader in .NET 4.8 without a package): one line per record
#   T,hab,temp_design,model id,model name     G,hab,seq,kind,pp,B,PB,QB,EE,TL,name     D,hab,pred seq,prey seq,share     S,hab,species row,slot seq
with open(OUT.replace(".json", ".csv"), "w") as f:
    f.write("# HopelessBiosphere food-web templates (tools/eco_templates.py). Values from the published Ecopath models; see eco_templates.json for sources\n")
    for hab, T in out["templates"].items():
        f.write(f"T,{hab},{T['temp_design']},{T['model']},{T['name'].replace(',', ' ')}\n")
        for g in T["groups"]:
            v = lambda x: "" if x is None or x == -9999 else ("%.6g" % x)
            f.write(f"G,{hab},{g['seq']},{g['kind']},{v(g['pp'])},{v(g['B'])},{v(g['PB'])},{v(g['QB'])},{v(g['EE'])},{g['TL']},{g['name'].replace(',', ' ')}\n")
            for s, p in g["diet"]: f.write(f"D,{hab},{g['seq']},{s},{p:.6g}\n")
        for r, s in sorted(T["species_slot"].items(), key=lambda kv: int(kv[0])): f.write(f"S,{hab},{r},{s}\n")
