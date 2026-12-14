# fishbase_parse.py - turn the FishBase page dumps (hs_fb_*.json: summary page text + linked sub-page tables, fetched from fishbase.se
# by the built-in browser, 2026-11-01) into one species table for the fish ecosystem: research/fish_species_db.json.
# Every value keeps its source (the FishBase page URL it came from); a value not on the pages stays null. No value is invented here:
# where FishBase gives several rows (growth, maturity, spawning), the table keeps the median and the count, and says so.
# usage: python3 fishbase_parse.py <dir with hs_fb_*.json> <species_list.md> <out.json>
import sys, os, re, json, glob, statistics
D, LIST, OUT = sys.argv[1:4]

def num(s):
    s = s.replace(",", "").strip()
    m = re.match(r"^-?\d+(\.\d+)?$", s)
    return float(s) if m else None
def rx(pat, t, g=1, f=float):
    m = re.search(pat, t)
    if not m: return None
    try: return f(m.group(g))
    except Exception: return None
def rows(tables):
    return [r.split(" | ") for r in tables.split("\n") if " | " in r]
def med(v):
    v = [x for x in v if x is not None]
    return (round(statistics.median(v), 4), len(v)) if v else (None, 0)

roles = {}; habitat = {}
cur = None
for line in open(LIST):
    if line.startswith("## "): cur = line[3:].strip(); continue
    for n, r in re.findall(r"([A-Z][a-z]+ (?:\([A-Za-z]+\) )?[a-z]+) ([PHIFA])\b", line):
        q = n; m = re.match(r"([A-Z][a-z]+) \(([A-Za-z]+)\) ([a-z]+)", n)
        if m: q = m.group(2) + " " + m.group(3)
        roles[q] = r; habitat[q] = cur

out = {}
for f in sorted(glob.glob(os.path.join(D, "hs_fb_*.json"))):
    d = json.load(open(f))
    if "items" not in d: continue
    for it in d["items"]:
        name = it["name"]; rec = {"name": name, "role": roles.get(name), "habitat": habitat.get(name), "source_url": it.get("url"), "sub_urls": it.get("links", {})}
        if it.get("error"): rec["error"] = it["error"]; out[name] = rec; continue
        t = it["text"]; S = it.get("sub", {})
        def sub(k): v = S.get(k); return v if isinstance(v, dict) else None
        rec["title"] = it.get("title")
        rec["common_name"] = (it.get("title") or "").split(",")[1].split(":")[0].strip() if "," in (it.get("title") or "") else None
        # ---- environment
        eco = re.search(r"distribution range Ecology (.*?) Distribution", t)
        eco = eco.group(1) if eco else ""
        rec["environment"] = eco[:300] or None
        rec["depth_min_m"] = rx(r"depth range (\d+(?:\.\d+)?) - \d+", eco); rec["depth_max_m"] = rx(r"depth range \d+(?:\.\d+)? - (\d+(?:\.\d+)?) m", eco)
        rec["depth_usual_min_m"] = rx(r"usually (\d+(?:\.\d+)?) - \d+", eco); rec["depth_usual_max_m"] = rx(r"usually \d+(?:\.\d+)? - (\d+(?:\.\d+)?) m", eco)
        rec["temp_min_c"] = rx(r"(-?\d+(?:\.\d+)?)\s*°C\s*-\s*-?\d+(?:\.\d+)?\s*°C", eco); rec["temp_max_c"] = rx(r"-?\d+(?:\.\d+)?\s*°C\s*-\s*(-?\d+(?:\.\d+)?)\s*°C", eco)
        rec["climate"] = rx(r"(Tropical|Subtropical|Temperate|Boreal|Polar|Deep-water)", eco, f=str)
        rec["fresh"] = "Freshwater" in eco; rec["brackish"] = "brackish" in eco.lower(); rec["marine"] = "Marine" in eco
        for k in ("reef-associated", "pelagic-oceanic", "pelagic-neritic", "benthopelagic", "demersal", "bathypelagic", "bathydemersal", "pelagic"):
            if k in eco: rec["zone"] = k; break
        rec["migration"] = rx(r"(anadromous|catadromous|amphidromous|oceanodromous|potamodromous|diadromous|non-migratory)", eco, f=str)
        # ---- size, age, maturity (summary)
        sz = re.search(r"Size / Weight / Age (.*?) Short description", t); sz = sz.group(1) if sz else ""
        rec["size_text"] = sz[:400] or None
        rec["max_length_cm"] = rx(r"Max length : (\d+(?:\.\d+)?) cm", sz); rec["max_length_type"] = rx(r"Max length : \d+(?:\.\d+)? cm (\w+)", sz, f=str)
        rec["common_length_cm"] = rx(r"common length : (\d+(?:\.\d+)?) cm", sz)
        w = re.search(r"max\. published weight: ([\d.,]+) (k?g)", sz)
        rec["max_weight_kg"] = (float(w.group(1).replace(",", "")) / (1 if w.group(2) == "kg" else 1000)) if w else None
        rec["max_age_y"] = rx(r"max\. reported age: (\d+(?:\.\d+)?) years", sz)
        rec["lm_cm"] = rx(r"Lm (\d+(?:\.\d+)?)", sz)
        # ---- description, body shape
        de = re.search(r"Morphometrics (.*?) Biology", t); de = de.group(1) if de else ""
        rec["description"] = de[:900] or None
        rec["body_shape"] = rx(r"Body shape \(shape guide\): ([^;]+);", de, f=str); rec["cross_section"] = rx(r"Cross section: ([^.]+)\.", de, f=str)
        bi = re.search(r"\(e\.g\. epibenthic\) (.*?) Life cycle and mating behavior", t); rec["biology"] = (bi.group(1)[:1500] if bi else None)
        lc = re.search(r"Fecundity \| Larvae (.*?) Main reference", t); rec["life_cycle"] = (lc.group(1)[:900] if lc else None)
        rec["trophic_level"] = rx(r"Trophic level \(Ref\. 69278\) (\d+(?:\.\d+)?)", t); rec["trophic_se"] = rx(r"Trophic level \(Ref\. 69278\) \d+(?:\.\d+)? ±(\d+(?:\.\d+)?)", t)
        rec["resilience"] = rx(r"Resilience \(Ref\. 120179\) (\w+)", t, f=str)
        rec["doubling_time"] = rx(r"minimum population doubling time ([^(]+?)\s*\(", t, f=str)
        rec["lw_a"] = rx(r"Bayesian length-weight a=(\d+\.\d+)", t); rec["lw_b"] = rx(r"Bayesian length-weight a=\d+\.\d+ \([^)]*\), b=(\d+\.\d+)", t)
        # ---- growth: median of non-questionable rows (Loo, K, t0, temperature)
        g = sub("Growth parameters"); L, K, T0, TT = [], [], [], []
        if g:
            for r in rows(g["tables"]):
                if len(r) >= 13 and num(r[1]) is not None and num(r[3]) is not None:
                    if r[12].strip() == "Yes": continue
                    L.append(num(r[1])); K.append(num(r[3])); T0.append(num(r[4])); TT.append(num(r[7]))
        rec["linf_cm"], rec["growth_rows"] = med(L); rec["k_per_y"], _ = med(K); rec["t0_y"], _ = med(T0); rec["growth_temp_c"], _ = med(TT)
        # ---- maturity: median Lm and tm
        mt = sub("Maturity"); LM, TM = [], []
        if mt:
            for r in rows(mt["tables"]):
                c = [x.strip() for x in r]
                if len(c) >= 9 and c[1] and num(c[1]) is not None: LM.append(num(c[1]))
                if len(c) >= 9 and c[6] and num(c[6]) is not None: TM.append(num(c[6]))
        m1, n1 = med(LM); m2, n2 = med(TM); rec["lm_median_cm"], rec["lm_rows"] = m1, n1; rec["tm_median_y"], rec["tm_rows"] = m2, n2
        # ---- max ages
        ma = sub("Max. ages / sizes"); TX = []
        if ma:
            for r in rows(ma["tables"]):
                if len(r) >= 5 and num(r[4]) is not None: TX.append(num(r[4]))
        rec["tmax_rows_max_y"] = max(TX) if TX else None
        # ---- swimming
        sw = sub("Swimming type")
        if sw:
            tx = sw["tables"].replace("\n", " ")
            rec["swim_mode"] = rx(r"Swimming mode \| ([a-z\- ]+?) \|", tx, f=str); rec["swim_type"] = rx(r"Swimming type \| ([^|]+?) \|", tx, f=str)
            rec["caudal_aspect_ratio"] = rx(r"Aspect ratio of caudal fin \(shape guide\) \| (\d+(?:\.\d+)?)", tx)
        sp = sub("Swimming speed"); SPD = []
        if sp:
            for r in rows(sp["tables"]):
                if len(r) >= 5 and num(r[3]) is not None: SPD.append({"bl_per_s": num(r[3]), "m_per_s": num(r[2]), "mode": r[4].strip(), "length_cm": num(r[0])})
        rec["swim_speeds"] = SPD or None
        # ---- reproduction
        rp = sub("Reproduction")
        if rp:
            tx = rp["tables"]
            for key, lab in (("fertilization", "Fertilization"), ("spawning_frequency", "Spawning frequency"), ("reproductive_guild", "Reproductive guild"), ("parental_care", "Parental Care"), ("sex_mode", "Mode")):
                m = re.search(lab + r" \| ([^\n]*)", tx); rec[key] = m.group(1).strip() if m else None
            m = re.search(r"Description of life cycle and mating behavior \| ([^\n]*)", tx); rec["mating"] = m.group(1)[:800] if m else None
        spn = sub("Spawning"); months = [0] * 12
        if spn:
            for r in rows(spn["tables"]):
                if len(r) >= 12:
                    for i in range(12):
                        if num(r[i]) is not None and num(r[i]) > 0: months[i] += 1
        rec["spawning_month_counts"] = months if any(months) else None
        fe = sub("Fecundity"); FMIN, FMAX = [], []
        if fe:
            for r in rows(fe["tables"]):
                if len(r) >= 4 and num(r[2]) is not None: FMIN.append(num(r[2]))
                if len(r) >= 4 and num(r[3]) is not None: FMAX.append(num(r[3]))
        rec["fecundity_min"] = min(FMIN) if FMIN else None; rec["fecundity_max"] = max(FMAX) if FMAX else None
        eg = sub("Eggs")
        if eg:
            tx = eg["tables"]
            for key, lab in (("egg_place", "Place of Development"), ("egg_shape", "Shape of Egg"), ("egg_attributes", "Attributes"), ("egg_colour", "Color of Eggs")):
                m = re.search(lab + r" \| ([^\n]*)", tx); rec[key] = m.group(1).strip() if m else None
            rec["egg_diam_mm"] = rx(r"(\d+(?:\.\d+)?)(?:-\d+(?:\.\d+)?)? mm", tx)
        ed = sub("Egg development"); DT, DTT = [], []
        if ed:
            for r in rows(ed["tables"]):
                if len(r) >= 3 and num(r[0]) is not None: DT.append(num(r[0])); DTT.append(num(r[1]))
        rec["egg_dev_days"], _ = med(DT); rec["egg_dev_temp_c"], _ = med(DTT)
        la = sub("Larval dynamics")
        if la:
            tx = la["tables"]
            rec["larval_days"] = rx(r"Larval stage duration: \(d\): \| (\d+(?:\.\d+)?)", tx); rec["larval_temp_c"] = rx(r"Temperature: \(° C\): \| (-?\d+(?:\.\d+)?)", tx)
            rec["larval_mortality_per_d"] = rx(r"Mortality rate: \(M; 1/d\): \| (\d+(?:\.\d+)?)", tx)
        lv = sub("Larvae")
        if lv:
            tx = lv["tables"]; rec["larva_length_at_birth_mm"] = rx(r"Length at birth \(mm\) \| (\d+(?:\.\d+)?)", tx)
            m = re.search(r"Place of development \| ([^\n|]*)", tx); rec["larva_place"] = m.group(1).strip() if m else None
        # ---- diet and predators
        dc = sub("Diet composition"); diet = {}
        if dc:
            for r in rows(dc["tables"]):
                if len(r) >= 3 and num(r[1]) is not None and r[0].strip() and r[0].strip() != "Main Food":
                    diet.setdefault(r[0].strip(), []).append(num(r[1]))
        rec["diet_main"] = {k: round(statistics.mean(v), 1) for k, v in diet.items()} or None
        fi = sub("Food items (preys)"); food = {}; preyspp = []
        if fi:
            for r in rows(fi["tables"]):
                if len(r) >= 4 and r[0].strip() and r[0].strip() != "Food I":
                    k = r[1].strip() or r[0].strip(); food[k] = food.get(k, 0) + 1
                    if re.match(r"^[A-Z][a-z]+ [a-z]+$", r[3].strip()): preyspp.append(r[3].strip())
        rec["food_groups"] = food or None; rec["prey_species"] = sorted(set(preyspp)) or None
        pr = sub("Predators"); preds = []; pgroups = {}
        if pr:
            for r in rows(pr["tables"]):
                if len(r) >= 5 and r[1].strip() and r[1].strip() != "Functional Groups":
                    preds.append(r[4].strip()); pgroups[r[2].strip()] = pgroups.get(r[2].strip(), 0) + 1
        rec["predators"] = sorted(set(p for p in preds if p)) or None; rec["predator_groups"] = pgroups or None
        ec = sub("Ecology")
        if ec:
            m = re.search(r"Remarks \| ([^\n]*)", ec["tables"]); rec["ecology_remarks"] = m.group(1)[:1200] if m else None
        fc = sub("Food consumption"); QB = []
        if fc:
            for r in rows(fc["tables"]):
                if len(r) >= 2 and num(r[1]) is not None: QB.append(num(r[1]))
        rec["q_per_b_per_y"], _ = med(QB)
        out[name] = rec
json.dump(out, open(OUT, "w"), indent=1, ensure_ascii=False)
ok = [r for r in out.values() if not r.get("error")]
def have(k): return sum(1 for r in ok if r.get(k) not in (None, [], {}))
print(len(out), "species,", len(ok), "ok; with:", {k: have(k) for k in ("max_length_cm", "depth_max_m", "temp_min_c", "trophic_level", "linf_cm", "k_per_y", "lm_median_cm", "swim_mode", "swim_speeds", "spawning_month_counts", "fecundity_max", "egg_diam_mm", "egg_dev_days", "larval_days", "diet_main", "food_groups", "predators", "body_shape", "lw_a")})
