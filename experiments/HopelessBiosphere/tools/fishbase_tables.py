# fishbase_tables.py - fill fish_species_db.json from the FishBase v24.07 tables (parquet, from the rfishbase open-data bucket
# us-west-2.opendata.source.coop/cboettig/fishbase/fb/v24.07/parquet, loaded through the browser to D:\fish). (saved tool)
# Page values stay; a table value fills only an empty field, and every filled field is named in "_filled_from".
# usage: python3 fishbase_tables.py <parquet dir> <db.json in> <db.json out>
import sys, json, re, math, pandas as pd, numpy as np
D, IN, OUT = sys.argv[1], sys.argv[2], sys.argv[3]
def T(n): return pd.read_parquet(f"{D}/fb2407_{n}.parquet")
sp, est, stk, swm, spd, mor, fam, gen = T("species"), T("estimate"), T("stocks"), T("swimming"), T("speed"), T("morphdat"), T("families"), T("genera")
spn, mat, pg, eggs, larv, pred, ecol, diet = T("spawning"), T("maturity"), T("popgrowth"), T("eggs"), T("larvae"), T("predats"), T("ecology"), T("diet")
key = {(g.strip(), s.strip()): c for g, s, c in zip(sp.Genus, sp.Species, sp.SpecCode)}
famname = dict(zip(fam.FamCode, fam.Family)); spfam = dict(zip(sp.SpecCode, sp.FamCode))
def num(v):
    try:
        v = float(v); return None if math.isnan(v) else v
    except Exception: return None
def first(df, col, code, c2="SpecCode"):
    r = df[df[c2] == code]
    for v in r[col]:
        if num(v) is not None or (isinstance(v, str) and v.strip()): return v
    return None
db = json.load(open(IN)); miss = []; stats = {}
def put(e, k, v, src):
    if v is None or (isinstance(v, str) and not v.strip()): return
    if e.get(k) in (None, "", [], {}):
        e[k] = v; e.setdefault("_filled_from", {})[k] = src; stats[k] = stats.get(k, 0) + 1
for name, e in db.items():
    m = re.match(r"\s*([A-Z][a-z]+) ([a-z\-]+)", e.get("title") or "") or re.match(r"\s*([A-Z][a-z]+) (?:\([A-Za-z]+\) )?([a-z\-]+)", name)
    code = key.get((m.group(1), m.group(2))) if m else None
    if code is None:                                                        # FishBase 24.07 may still use the older name of the list
        m = re.match(r"\s*([A-Z][a-z]+) (?:\([A-Za-z]+\) )?([a-z\-]+)", name); code = key.get((m.group(1), m.group(2))) if m else None
    if code is None: miss.append(name); continue
    e["speccode"] = int(code); e["family"] = famname.get(spfam.get(code)); e["fb_name"] = f"{m.group(1)} {m.group(2)}"
    s = sp[sp.SpecCode == code].iloc[0]
    put(e, "max_length_cm", num(s.Length), "species.Length"); put(e, "common_length_cm", num(s.CommonLength), "species.CommonLength")
    put(e, "max_weight_kg", None if num(s.Weight) is None else num(s.Weight) / 1000, "species.Weight(g)")
    put(e, "max_age_y", num(s.LongevityWild), "species.LongevityWild")
    put(e, "depth_min_m", num(s.DepthRangeShallow), "species.DepthRangeShallow"); put(e, "depth_max_m", num(s.DepthRangeDeep), "species.DepthRangeDeep")
    put(e, "depth_usual_min_m", num(s.DepthRangeComShallow), "species.DepthRangeComShallow"); put(e, "depth_usual_max_m", num(s.DepthRangeComDeep), "species.DepthRangeComDeep")
    put(e, "body_shape", s.BodyShapeI if isinstance(s.BodyShapeI, str) else None, "species.BodyShapeI")
    put(e, "zone", s.DemersPelag if isinstance(s.DemersPelag, str) else None, "species.DemersPelag")
    put(e, "migration", s.AnaCat if isinstance(s.AnaCat, str) else None, "species.AnaCat")
    put(e, "dangerous", s.Dangerous if isinstance(s.Dangerous, str) else None, "species.Dangerous")
    r = est[est.SpecCode == code]
    if len(r):
        r = r.iloc[0]
        e["temp_pref_min_c"], e["temp_pref_mean_c"], e["temp_pref_max_c"] = num(r.TempPrefMin), num(r.TempPrefMean), num(r.TempPrefMax)
        e["temp_pref_cells"] = num(r.nCells); e["temp_pref_src"] = "estimate.TempPref* (AquaMaps native range, 10/50/90 %)"
        put(e, "trophic_level", num(r.Troph), "estimate.Troph"); put(e, "lw_a", num(r.a), "estimate.a"); put(e, "lw_b", num(r.b), "estimate.b")
        put(e, "k_per_y", num(r.K), "estimate.K (Bayesian)"); put(e, "growth_temp_c", num(r.Median_T), "estimate.Median_T")
        put(e, "max_age_y", num(r.AgeMax), "estimate.AgeMax")   # AgeMin is not the age at maturity; not used
        put(e, "depth_usual_min_m", num(r.ComDepthMin), "estimate.ComDepthMin"); put(e, "depth_usual_max_m", num(r.ComDepthMax), "estimate.ComDepthMax")
        e["pred_prey_ratio"] = [num(r.PredPreyRatioMin), num(r.PredPreyRatioMax)]; e["feeding_path"] = r.FeedingPath if isinstance(r.FeedingPath, str) else None
        e["r_intrinsic"] = num(r.prior_r)
    st = stk[stk.SpecCode == code]
    if len(st):
        put(e, "temp_min_c", num(st.TempMin.min()), "stocks.TempMin"); put(e, "temp_max_c", num(st.TempMax.max()), "stocks.TempMax")
        e["env_temp"] = next((v for v in st.EnvTemp if isinstance(v, str) and v), None)
        e["latitude_range"] = [num(st.Southermost.min()), num(st.Northernmost.max())]
        e["iucn"] = next((v for v in st.IUCN_Code if isinstance(v, str) and v), None)
    w = swm[swm.SpecCode == code]
    if len(w):
        put(e, "swim_mode", first(swm, "AdultMode", code), "swimming.AdultMode"); put(e, "swim_type", first(swm, "AdultType", code), "swimming.AdultType")
        put(e, "caudal_aspect_ratio", num(first(swm, "AspectRatio", code)), "swimming.AspectRatio")
    v = spd[spd.SpecCode == code]
    if len(v):
        e["speed_rows"] = [{k: (num(x) if k not in ("Mode", "LengthType") else x) for k, x in zip(["Length", "LengthType", "SpeedLS", "Speedms", "Mode"], [q.Length, q.LengthType, q.SpeedLS, q.Speedms, q.Mode])} for q in v.itertuples()]
    mo = mor[mor.Speccode == code]
    if len(mo):
        q = mo.iloc[0]
        keep = ["BodyShapeII", "Forehead", "TypeofEyes", "TypeofMouth", "PosofMouth", "TypeofScales", "CShape", "Dfinno", "DorsalSpinesMin", "DorsalSpinesMax",
                "DorsalSoftRaysMin", "DorsalSoftRaysMax", "Adifin", "AnalFinSpinesMin", "Araymin", "Araymax", "Praymin", "Praymax", "VPosition", "BarbelsNo",
                "StandardLengthCm", "HeadLength", "PreDorsalLength", "PrePelvicsLength", "PreAnalLength", "MaximumDepth", "PeduncleDepth", "PeduncleLength",
                "CaudalHeight", "EyeLength", "PreorbitalLength", "HorStripesTTI", "VerStripesTTI", "DiaStripesTTI", "CurStripesTTI", "SpotsTTI",
                "DorsalFinI", "CaudalFinI", "AnalFinI", "StrikingFeatures", "SexColors", "SexMorphology", "DFinletsmin", "VFinletsmin", "Scutes", "Keels"]
        e["morph"] = {k: (q[k] if isinstance(q[k], str) else num(q[k])) for k in keep if (isinstance(q[k], str) and q[k].strip()) or num(q[k]) is not None}
    sw = spn[spn.Speccode == code] if "Speccode" in spn.columns else spn[spn.SpecCode == code]
    if len(sw) and not e.get("spawning_month_counts"):
        mm = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"]
        cnt = [int(sum(1 for x in sw[m] if num(x) and num(x) > 0)) for m in mm if m in sw.columns]
        if len(cnt) == 12 and sum(cnt): put(e, "spawning_month_counts", dict(zip(mm, cnt)), "spawning.Jan..Dec")
    ma = mat[mat.Speccode == code] if "Speccode" in mat.columns else mat[mat.SpecCode == code]
    if len(ma):
        lm = [num(x) for x in ma.LengthMatMin if num(x)]; put(e, "lm_median_cm", float(np.median(lm)) if lm else None, "maturity.LengthMatMin median")
        tm = [num(x) for x in ma.tm if num(x)] if "tm" in ma.columns else []; put(e, "tm_median_y", float(np.median(tm)) if tm else None, "maturity.tm median")
    p = pg[pg.SpecCode == code] if "SpecCode" in pg.columns else pg[pg.Speccode == code]
    if len(p):
        li = [num(x) for x in p.Loo if num(x)]; ks = [num(x) for x in p.K if num(x)]
        put(e, "linf_cm", float(np.median(li)) if li else None, "popgrowth.Loo median"); put(e, "k_per_y", float(np.median(ks)) if ks else None, "popgrowth.K median")
    eg = eggs[eggs.Speccode == code] if "Speccode" in eggs.columns else eggs[eggs.SpecCode == code]
    if len(eg):
        q = eg.iloc[0]
        for k, c in [("egg_place", "PlaceofDevelopment"), ("egg_shape", "ShapeofEgg"), ("egg_color", "Color"), ("egg_attributes", "Attributes")]:
            if c in eg.columns: put(e, k, q[c] if isinstance(q[c], str) else None, "eggs." + c)
        for k, c in [("egg_diam_mm", "Eggdiammod"), ("egg_diam_min_mm", "EggdiamMin"), ("egg_diam_max_mm", "EggdiamMax")]:
            if c in eg.columns: put(e, k, num(q[c]), "eggs." + c)
    if not e.get("predators"):
        pr = pred[pred.SpecCode == code] if "SpecCode" in pred.columns else pred[pred.Speccode == code]
        if len(pr):
            nm = [n for n in pr.get("PredatorName", pr.get("Predatorname", pd.Series([]))) if isinstance(n, str)]
            put(e, "predators", sorted(set(nm)) or None, "predats.PredatorName")
    ec = ecol[ecol.SpecCode == code]
    if len(ec):
        q = ec.iloc[0]; flags = [c for c in ["CoralReefs", "SoftBottom", "HardBottom", "SeaGrassBeds", "Macrophyte", "Mangroves", "Estuaries", "Lakes", "Rivers",
                                              "Benthic", "Pelagic", "Schooling", "Shoaling", "Solitary", "Territorial", "Burrows", "Herbivory2", "FeedingType",
                                              "Neritic", "Oceanic", "Epipelagic", "Mesopelagic", "Bathypelagic", "Abyssopelagic", "Hadopelagic", "Intertidal",
                                              "Sublittoral", "Caves", "DeepWaterCorals"] if c in ec.columns]
        e["ecology_flags"] = {c: (q[c] if isinstance(q[c], str) else num(q[c])) for c in flags if (isinstance(q[c], str) and q[c].strip()) or (num(q[c]) not in (None, 0))}
json.dump(db, open(OUT, "w"), indent=1, default=str)
have = lambda k: sum(1 for e in db.values() if e.get(k) not in (None, "", [], {}))
print(len(db), "species; no SpecCode:", miss)
print("filled:", stats)
print("now with:", {k: have(k) for k in ["temp_pref_mean_c", "temp_min_c", "max_length_cm", "swim_mode", "linf_cm", "k_per_y", "lm_median_cm", "morph",
                                         "spawning_month_counts", "predators", "body_shape", "depth_max_m", "egg_diam_mm", "speed_rows", "ecology_flags", "family"]})

# swim mode for species FishBase has no row for: the most common AdultMode of the same genus, else of the same family, in the swimming
# table (published per species rows; the group majority is the inference and is tagged as such with its count)
spg = dict(zip(sp.SpecCode, sp.GenCode)); sw2 = swm.dropna(subset=["AdultMode"]).copy()
famord = dict(zip(fam.FamCode, fam.Order)); spord = {c: famord.get(f) for c, f in spfam.items()}
sw2["Gen"] = sw2.SpecCode.map(spg); sw2["Fam"] = sw2.SpecCode.map(spfam); sw2["Ord"] = sw2.SpecCode.map(spord); n_g = n_f = n_o = 0
for name, e in db.items():
    if e.get("swim_mode") or "speccode" not in e: continue
    c = e["speccode"]
    for lvl, col, val in (("genus", "Gen", spg.get(c)), ("family", "Fam", spfam.get(c)), ("order", "Ord", spord.get(c))):
        g = sw2[sw2[col] == val]
        if len(g):
            vc = g.AdultMode.value_counts(); e["swim_mode"] = vc.index[0]
            e.setdefault("_filled_from", {})["swim_mode"] = f"swimming.AdultMode, {lvl} majority {int(vc.iloc[0])}/{len(g)} species"
            tc = g.AdultType.dropna().value_counts()
            if len(tc) and not e.get("swim_type"): e["swim_type"] = tc.index[0]
            n_g += lvl == "genus"; n_f += lvl == "family"; n_o += lvl == "order"; break
json.dump(db, open(OUT, "w"), indent=1, default=str)
print("swim mode by genus", n_g, "by family", n_f, "by order", n_o, "still none:", [n for n, e in db.items() if not e.get("swim_mode")])
