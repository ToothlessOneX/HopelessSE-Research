# fish_eco_table.py - the ecosystem's per-species table (Data/fish_eco.csv) from the FishBase-filled database (research/fish_species_db.json),
# one row per species in the SAME row order as Data/fish_waves.csv. Every value is FishBase's (v24.07 tables / species pages) unless the
# sources file (research/fish_eco_sources.json) marks it otherwise:
#   M (natural mortality, 1/y): Pauly (1980) empirical equation from Linf (cm, TL), K (1/y) and mean water temperature T (C):
#       log10 M = -0.0066 - 0.279 log10 Linf + 0.6543 log10 K + 0.4634 log10 T     (T = the species' TempPref mean, min 1 C)
#   missing growth (Linf, K): Linf = max length / 0.95 (Froese & Binohlan 2000: log Linf = 0.044 + 0.9841 log Lmax),
#       K from the FishBase resilience class midpoint (High 0.75, Medium 0.3, Low 0.1, Very low 0.04 1/y; FishBase resilience table)
#   missing length at maturity: Froese & Binohlan (2000) log Lm = 0.8979 log Linf - 0.0782
#   missing fecundity: FROM THE CLASS MEDIAN of species with the same reproductive guild in this set (GAME CHOICE, marked)
# Food web: links only between our 298 species, from FishBase predator/prey records (predats, diet items); plus each species' share
# of plankton / benthos / plants / fish in its diet (FishBase diet: zooplankton, zoobenthos, plants+detritus, nekton).
# usage: python3 fish_eco_table.py <research dir> <waves csv> <out csv> <sources json>   (saved tool)
import sys, json, math, statistics as st
R, WAV, OUT, SRC = sys.argv[1:5]
db = json.load(open(f"{R}/fish_species_db.json")); db = db if isinstance(db, dict) else {x["species"]: x for x in db}
order = [l.split(",")[1] for l in open(WAV) if l[:1].isdigit()]
idx = {n: i for i, n in enumerate(order)}
HAB = {"Coral reef": "reef", "Lakes and rivers": "lake", "Open water": "open", "Kelp forest": "kelp", "Seagrass": "seagrass", "Deep water": "deep", "Polar": "polar"}
RES_K = {"High": 0.75, "Medium": 0.3, "Low": 0.1, "Very low": 0.04}
def hab(r): return next((v for k, v in HAB.items() if r["habitat"].startswith(k)), "open")
guild_fec = {}
for r in db.values():
    if r.get("fecundity_max"): guild_fec.setdefault(r.get("reproductive_guild") or "?", []).append(r["fecundity_max"])
rows, src = [], {}
for n in order:
    r = db[n]; s = {}
    Lmax = r["max_length_cm"]
    Linf, K = r.get("linf_cm"), r.get("k_per_y")
    if not Linf: Linf = round(10 ** (0.044 + 0.9841 * math.log10(Lmax)), 1); s["Linf"] = "Froese & Binohlan 2000 from max length"
    if not K: K = RES_K.get(r.get("resilience") or "Medium", 0.3); s["K"] = "FishBase resilience class midpoint (%s)" % r.get("resilience")
    t0 = r.get("t0_y") if r.get("t0_y") is not None else -0.1
    if r.get("t0_y") is None: s["t0"] = "GAME CHOICE -0.1 y"
    Lm = r.get("lm_median_cm") or r.get("lm_cm")
    if not Lm: Lm = round(10 ** (0.8979 * math.log10(Linf) - 0.0782), 1); s["Lm"] = "Froese & Binohlan 2000 from Linf"
    tm = r.get("tm_median_y")
    if not tm: tm = round(t0 - math.log(max(1e-3, 1 - min(Lm / Linf, 0.99))) / K, 2); s["tm"] = "age at Lm from von Bertalanffy"
    tmax = r.get("max_age_y") or r.get("tmax_rows_max_y")
    if not tmax: tmax = round(3.0 / K, 1); s["tmax"] = "3/K (Taylor 1958 rule of thumb, t95 approx 3/K)"
    T = max(1.0, r.get("temp_pref_mean_c") or r.get("growth_temp_c") or 15.0)
    M = round(10 ** (-0.0066 - 0.279 * math.log10(Linf) + 0.6543 * math.log10(K) + 0.4634 * math.log10(T)), 4)
    fec = r.get("fecundity_max")
    if not fec:
        g = guild_fec.get(r.get("reproductive_guild") or "?") or [v for l in guild_fec.values() for v in l]
        fec = float(st.median(g)); s["fecundity"] = "GAME CHOICE median of the same reproductive guild in this set"
    dmin, dmax = r.get("depth_usual_min_m"), r.get("depth_usual_max_m")
    if dmin is None: dmin = r.get("depth_min_m") or 0.0
    if dmax is None: dmax = r.get("depth_max_m") or 50.0; s.setdefault("depth", "full range (no usual range)") if r.get("depth_max_m") else s.setdefault("depth", "GAME CHOICE 0-50 m")
    tmin, tmean, tmaxc = r.get("temp_pref_min_c"), r.get("temp_pref_mean_c"), r.get("temp_pref_max_c")
    if tmean is None:
        e = r.get("env_temp") or [5, 25]; tmin, tmaxc = (e[0], e[1]) if isinstance(e, list) and len(e) == 2 else (5, 25); tmean = (tmin + tmaxc) / 2; s["temp"] = "FishBase environment range"
    pp = r.get("pred_prey_ratio") or [2.0, 50.0]
    if not r.get("pred_prey_ratio"): s["pred_prey"] = "GAME CHOICE 2-50 (prey length ratio)"
    dm = r.get("diet_main") or {}; tot = sum(dm.values()) or 1.0
    diet = [round(dm.get(k, 0) / tot, 3) for k in ("zooplankton", "zoobenthos", "plants", "nekton")]
    if not dm:
        role = r["role"]; diet = {"P": [1, 0, 0, 0], "I": [0.2, 0.8, 0, 0], "H": [0, 0.2, 0.8, 0], "F": [0, 0.3, 0, 0.7], "A": [0, 0, 0, 1]}[role]; s["diet"] = "GAME CHOICE from role " + role
    months = r.get("spawning_month_counts") or []
    sp = "".join("1" if (months and v >= max(months) * 0.25) else "0" for v in months) if months and max(months) > 0 else "111111111111"
    if not months or max(months) == 0: s["spawn"] = "GAME CHOICE all year"
    prey = sorted(idx[p] for p in set(r.get("prey_species") or []) if p in idx and p != n)
    prey += sorted(idx[o] for o, ro in db.items() if o in idx and n in (ro.get("predators") or []) and idx[o] not in prey and o != n)
    school = 1 if (r.get("ecology_flags") or {}).get("Schooling") == -1.0 else 0
    # environment flags from FishBase's environment text, case-insensitive (v0.20: the parsed flags missed "Marine; freshwater; ..." for
    # anadromous and catadromous species such as Salmo trutta and Anguilla anguilla, so 11 lake species could not live in lakes)
    et = (r.get("environment") or "").split(";")[:4]; et = " ".join(et).lower()
    env = ("F" if (r.get("fresh") or "freshwater" in et) else "") + ("B" if (r.get("brackish") or "brackish" in et) else "") + ("M" if (r.get("marine") or "marine" in et) else "")
    w_inf = r["lw_a"] * Linf ** r["lw_b"] / 1000.0
    rows.append([idx[n], n, hab(r), env, r["role"], round(r["trophic_level"], 2), dmin, dmax, round(tmin, 1), round(tmean, 1), round(tmaxc, 1),
                 Linf, K, t0, Lm, tm, tmax, M, round(w_inf, 4), r["lw_a"], r["lw_b"], fec, round(pp[0], 2), round(pp[1], 1), *diet, sp, school, " ".join(map(str, sorted(set(prey))))])
    src[n] = s
with open(OUT, "w") as f:
    f.write("# row,species,habitat,env(F/B/M),role,trophic,depth_min_m,depth_max_m,temp_min_c,temp_mean_c,temp_max_c,Linf_cm,K_per_y,t0_y,Lm_cm,tm_y,tmax_y,M_per_y,Winf_kg,lw_a,lw_b,fecundity,pp_min,pp_max,diet_zooplankton,diet_zoobenthos,diet_plants,diet_nekton,spawn_months,schooling,prey_rows  (HopelessBiosphere fish ecosystem; FishBase v24.07 unless research/fish_eco_sources.json says otherwise)\n")
    for r in rows: f.write(",".join(("%.6g" % x) if isinstance(x, float) else str(x) for x in r) + "\n")
json.dump(src, open(SRC, "w"), indent=1)
print(len(rows), "species;", sum(1 for s in src.values() if s), "with at least one derived value;", sum(len(r[-1].split()) for r in rows), "food-web links")
