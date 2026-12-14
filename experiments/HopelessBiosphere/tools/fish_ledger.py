# fish_ledger.py - write the fish species database into David's Obsidian ledger as one note per species plus index notes, so any fish
# can be looked up by name, habitat, role, family, swim mode or food-web link. (saved tool)
# usage: python3 fish_ledger.py <fish_species_db.json> <out dir>   -> <out>/Fish/<Common name> (Genus species).md, <out>/Fish/_*.md
import sys, os, json, ast, re, collections
DB, OUT = sys.argv[1], sys.argv[2]
db = json.load(open(DB)); F = os.path.join(OUT, "Fish"); os.makedirs(F, exist_ok=True)
MON = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"]
ROLE = {"P": "plankton / detritus eater (prey base)", "H": "herbivore / grazer", "I": "invertebrate eater", "F": "fish eater (predator)", "A": "apex predator"}
def lit(v):
    if isinstance(v, str) and v[:1] in "[{":
        try: return ast.literal_eval(v)
        except Exception: return v
    return v
def safe(s): return re.sub(r'[\\/:*?"<>|#^\[\]]', "", s).strip()
def title(n, e): return safe(n)                       # file = Latin name; the common name is an Obsidian alias, so both find it
T = {n: title(n, e) for n, e in db.items()}
alias = {}
for n, e in db.items():
    alias[n] = n
    if e.get("fb_name"): alias[e["fb_name"]] = n
CN = {n: (e.get("common_name") or "").strip() for n, e in db.items()}
def link(x):
    n = alias.get(x); return (f"[[{T[n]}|{CN[n]}]]" if CN[n] else f"[[{T[n]}]]") if n else None
def fmt(v, u=""):
    if v is None or v == "": return "-"
    if isinstance(v, float): v = round(v, 3)
    if isinstance(v, list): return "-".join(fmt(x) for x in v) + u
    return f"{v}{u}"
eaten_by = collections.defaultdict(set); eats = collections.defaultdict(set)
for n, e in db.items():
    for p in lit(e.get("predators")) or []:
        if isinstance(p, str) and p in alias and alias[p] != n: eaten_by[n].add(alias[p]); eats[alias[p]].add(n)
    for p in lit(e.get("prey_species")) or []:
        if isinstance(p, str) and p in alias and alias[p] != n: eats[n].add(alias[p]); eaten_by[alias[p]].add(n)
def hab_short(h): return (h or "").split(" (")[0]
for n, e in db.items():
    ff = e.get("_filled_from") or {}
    src = lambda k: f" ({ff[k]})" if k in ff else ""
    L = []
    tags = ["fish", "hopeless-seabed", "fish/" + re.sub(r"[^a-z]+", "-", hab_short(e.get("habitat")).lower()).strip("-"),
            "fish-role/" + (e.get("role") or "?"), "fish-family/" + (e.get("family") or "unknown"), "swim/" + re.sub(r"[^a-z]+", "-", (e.get("swim_mode") or "unknown").lower())]
    L += ["---", f"species: {n}", f"common_name: {e.get('common_name') or ''}", "aliases: [" + ", ".join(json.dumps(a) for a in [CN[n], e.get("fb_name")] if a and a != n) + "]", f"family: {e.get('family') or ''}", f"habitat: {e.get('habitat')}",
          f"role: {e.get('role')}", f"swim_mode: {e.get('swim_mode') or ''}", f"speccode: {e.get('speccode')}", f"source: {e.get('source_url')}",
          "tags: [" + ", ".join(tags) + "]", "---", "", f"# {CN[n] + ' (' + n + ')' if CN[n] else n}", ""]
    L += [f"Habitat in the plugin: **{e.get('habitat')}**. Role: **{e.get('role')}** = {ROLE.get(e.get('role'), '?')}. Family: [[Fish families#{e.get('family')}|{e.get('family')}]].",
          f"FishBase: {e.get('source_url')} (SpecCode {e.get('speccode')}). Values are FishBase v24.07 unless a source is named.", ""]
    L += ["## Size and growth", "| Value | Number | Source |", "|---|---|---|",
          f"| Max length | {fmt(e.get('max_length_cm'), ' cm')} {e.get('max_length_type') or ''} | species page{src('max_length_cm')} |",
          f"| Common length | {fmt(e.get('common_length_cm'), ' cm')} | {src('common_length_cm') or 'species page'} |",
          f"| Max weight | {fmt(e.get('max_weight_kg'), ' kg')} | {src('max_weight_kg') or 'species page'} |",
          f"| Max age | {fmt(e.get('max_age_y'), ' y')} | {src('max_age_y') or 'species page'} |",
          f"| Growth Linf / K / t0 | {fmt(e.get('linf_cm'), ' cm')} / {fmt(e.get('k_per_y'), ' per y')} / {fmt(e.get('t0_y'), ' y')} | popgrowth ({e.get('growth_rows') or 0} rows){src('k_per_y')} |",
          f"| Length at maturity | {fmt(e.get('lm_median_cm') or e.get('lm_cm'), ' cm')} | maturity{src('lm_median_cm')} |",
          f"| Age at maturity | {fmt(e.get('tm_median_y'), ' y')} | {src('tm_median_y') or 'maturity'} |",
          f"| Length-weight W = a L^b | a {fmt(e.get('lw_a'))}, b {fmt(e.get('lw_b'))} (g, cm) | estimate |",
          f"| Resilience / doubling | {e.get('resilience') or '-'} / {e.get('doubling_time') or '-'} | species page |", ""]
    tl = e.get("temp_lit") or {}
    L += ["## Where it lives", "| Value | Number | Source |", "|---|---|---|",
          f"| Depth range | {fmt(e.get('depth_min_m'))}-{fmt(e.get('depth_max_m'))} m | species page{src('depth_max_m')} |",
          f"| Usual depth | {fmt(e.get('depth_usual_min_m'))}-{fmt(e.get('depth_usual_max_m'))} m | {src('depth_usual_min_m') or 'species page'} |",
          f"| Preferred temperature (10/50/90 %) | {fmt(e.get('temp_pref_min_c'))} / {fmt(e.get('temp_pref_mean_c'))} / {fmt(e.get('temp_pref_max_c'))} C | AquaMaps (estimate table, {fmt(e.get('temp_pref_cells'))} cells) |",
          f"| Temperature range | {fmt(e.get('temp_min_c'))}-{fmt(e.get('temp_max_c'))} C | species page / stocks{src('temp_min_c')} |"]
    if tl:
        L += [f"| Literature preference | {fmt(tl.get('pref_c'))} C ({tl.get('pref_kind') or '-'}) | see sources below |",
              f"| CTmax / best growth | {fmt(tl.get('ctmax_c'))} / {fmt(tl.get('opt_growth_c'))} C, guild {tl.get('thermal_guild') or '-'} | see sources below |"]
    L += [f"| Climate / zone / migration | {e.get('climate') or e.get('env_temp') or '-'} / {e.get('zone') or '-'} / {e.get('migration') or '-'} | species page |",
          f"| Water | {'fresh ' if e.get('fresh') else ''}{'brackish ' if e.get('brackish') else ''}{'marine' if e.get('marine') else ''} | species page |",
          f"| Latitude | {fmt(e.get('latitude_range'))} | stocks |", ""]
    if e.get("environment"): L += ["> " + " ".join(str(e["environment"]).split()), ""]
    fl = e.get("ecology_flags") or {}
    if fl: L += ["Ecology flags (FishBase ecology table): " + ", ".join(k if v in (-1, -1.0) else f"{k}: {v}" for k, v in fl.items()), ""]
    sl = e.get("swim_lit") or {}
    L += ["## Movement", f"- Swim mode: **{e.get('swim_mode') or 'not found'}**{src('swim_mode') or ' (FishBase swimming table)'}" + (" - UNVERIFIED order-level guess" if e.get("swim_mode_unverified") else ""),
          f"- Swim type: {e.get('swim_type') or '-'}; burst mode: {e.get('swim_burst_mode') or sl.get('burst_mode') or '-'}; caudal aspect ratio: {fmt(e.get('caudal_aspect_ratio'))}"]
    for r in lit(e.get("swim_speeds")) or e.get("speed_rows") or []:
        if isinstance(r, dict): L.append(f"- Speed: {fmt(r.get('bl_per_s') or r.get('SpeedLS'))} BL/s = {fmt(r.get('m_per_s') or r.get('Speedms'))} m/s, {r.get('mode') or r.get('Mode')}, fish {fmt(r.get('length_cm') or r.get('Length'))} cm (FishBase speed table)")
    if sl.get("habits"): L.append(f"- Habits (literature): {sl['habits']}")
    L.append("")
    lk = e.get("looks") or {}
    L += ["## Look (from photos)"]
    if lk: L += [f"- Body: {lk.get('body')}", f"- Tail: {lk.get('tail')}", f"- Fins: {lk.get('fins')}", f"- Colour: {lk.get('colour')}", f"- Pose: {lk.get('pose')}", f"- Photos: {', '.join(lk.get('files') or [])}"]
    if e.get("looks_notes"): L.append(f"- Notes: {e['looks_notes']}")
    L += [f"- FishBase body shape: {e.get('body_shape') or '-'}; cross-section: {e.get('cross_section') or '-'}"]
    mo = e.get("morph") or {}
    if mo: L += ["- Morphology (FishBase morphdat): " + "; ".join(f"{k} {fmt(v)}" for k, v in mo.items())]
    if e.get("description"): L += ["", "> " + " ".join(str(e["description"]).split())]
    L += [""]
    L += ["## Food web", f"- Trophic level: {fmt(e.get('trophic_level'))} (se {fmt(e.get('trophic_se'))}); feeding path: {e.get('feeding_path') or '-'}; predator/prey length ratio: {fmt(e.get('pred_prey_ratio'))}",
          f"- Diet (share of studies): {lit(e.get('diet_main')) or '-'}", f"- Food groups (items): {lit(e.get('food_groups')) or '-'}",
          f"- Eats, in our set: {', '.join(sorted(link(x) for x in eats[n])) or '-'}",
          f"- Eaten by, in our set: {', '.join(sorted(link(x) for x in eaten_by[n])) or '-'}",
          f"- Predator groups (FishBase): {lit(e.get('predator_groups')) or '-'}", f"- Q/B: {fmt(e.get('q_per_b_per_y'), ' per y')}", ""]
    others = [p for p in (lit(e.get("predators")) or []) if isinstance(p, str) and p not in alias]
    if others: L += ["Other predators (not in the plugin set): " + ", ".join(others[:40]), ""]
    sm = e.get("spawning_month_counts"); sm = lit(sm)
    if isinstance(sm, dict): sm = [sm.get(m, 0) for m in MON]
    L += ["## Life cycle", f"- Reproduction: {e.get('sex_mode') or '-'}, fertilization {e.get('fertilization') or '-'}, guild {e.get('reproductive_guild') or '-'}, parental care {e.get('parental_care') or '-'}",
          "- Spawning months (number of FishBase spawning rows): " + (" ".join(f"{m} {c}" for m, c in zip(MON, sm)) if sm else "-"),
          f"- Fecundity: {fmt(e.get('fecundity_min'))}-{fmt(e.get('fecundity_max'))} eggs",
          f"- Eggs: {e.get('egg_place') or '-'}, {e.get('egg_shape') or '-'}, {fmt(e.get('egg_diam_mm'), ' mm')}; hatch in {fmt(e.get('egg_dev_days'), ' d')} at {fmt(e.get('egg_dev_temp_c'), ' C')}",
          f"- Larvae: {fmt(e.get('larva_length_at_birth_mm'), ' mm')} at hatch, {fmt(e.get('larval_days'), ' d')} larval phase at {fmt(e.get('larval_temp_c'), ' C')}, mortality {fmt(e.get('larval_mortality_per_d'), ' per d')}, place {e.get('larva_place') or '-'}"]
    if e.get("life_cycle"): L += ["", "> " + " ".join(str(e["life_cycle"]).split())]
    if e.get("biology"): L += ["", "## Biology (FishBase text)", "> " + " ".join(str(e["biology"]).split())]
    srcs = (tl.get("sources") or []) + (sl.get("sources") or [])
    if srcs:
        L += ["", "## Literature sources"] + [f"- {s.get('value', '')}: {s.get('cite', '')} {s.get('url', '')}" for s in srcs if isinstance(s, dict)]
    if ff: L += ["", "## Filled from FishBase tables (page had no value)"] + [f"- {k}: {v}" for k, v in ff.items()]
    L += ["", f"Indexes: [[_Fish by habitat]] | [[_Fish by role]] | [[Fish families]] | [[_Fish by swim mode]] | [[_Fish data gaps]]", ""]
    open(os.path.join(F, T[n] + ".md"), "w", encoding="utf-8").write("\n".join(L))
def index(fname, head, key, order=None):
    g = collections.defaultdict(list)
    for n, e in db.items(): g[key(e)].append(n)
    L = ["---", "tags: [fish, hopeless-seabed, fish-index]", "---", f"# {head}", "", f"{len(db)} species. One note per species in this folder.", ""]
    for k in (order or sorted(g, key=str)):
        if k not in g: continue
        L += [f"## {k} ({len(g[k])})", ""] + [f"- {link(n)} - {db[n].get('role')}, {fmt(db[n].get('max_length_cm'), ' cm')}, {db[n].get('swim_mode') or 'swim mode ?'}" for n in sorted(g[k], key=lambda x: T[x])] + [""]
    open(os.path.join(F, fname), "w", encoding="utf-8").write("\n".join(L))
habs = []
for e in db.values():
    if e.get("habitat") not in habs: habs.append(e.get("habitat"))
index("_Fish by habitat.md", "Fish by habitat", lambda e: e.get("habitat"), habs)
index("_Fish by role.md", "Fish by role (food-web level)", lambda e: f"{e.get('role')} = {ROLE.get(e.get('role'), '?')}", [f"{r} = {ROLE[r]}" for r in "PHIFA"])
index("Fish families.md", "Fish families", lambda e: e.get("family") or "unknown")
index("_Fish by swim mode.md", "Fish by swim mode", lambda e: e.get("swim_mode") or "not found")
gaps = ["---", "tags: [fish, hopeless-seabed, fish-index]", "---", "# Fish data gaps", "", "What is still missing or weak, per field. Fill from published sources only.", ""]
for k, lab in [("temp_pref_mean_c", "No AquaMaps preferred temperature"), ("swim_mode", "No swim mode"), ("linf_cm", "No growth Linf"), ("spawning_month_counts", "No spawning months"),
               ("egg_diam_mm", "No egg diameter"), ("larval_days", "No larval duration")]:
    m = [n for n, e in db.items() if not e.get(k)]
    gaps += [f"## {lab} ({len(m)})", ", ".join(link(n) for n in m), ""]
u = [n for n, e in db.items() if e.get("swim_mode_unverified")]
gaps += [f"## Swim mode only an order-level guess ({len(u)})", ", ".join(link(n) for n in u), ""]
open(os.path.join(F, "_Fish data gaps.md"), "w", encoding="utf-8").write("\n".join(gaps))
print(len(os.listdir(F)), "notes written to", F)
