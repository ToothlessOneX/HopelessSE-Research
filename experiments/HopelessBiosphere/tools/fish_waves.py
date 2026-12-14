# fish_waves.py - the per-species body-wave table the GPU uses (Data/fish_waves.csv) with the source of every number
# (research/fish_waves_sources.json). (saved tool)
#   A(s) = a0 + a1 s + a2 s^2: HALF the peak-to-peak lateral amplitude, in body lengths, s = 0 snout .. 1 tail tip.
#     Measured: Di Santo et al. 2021 PNAS (Zenodo 4623882 dat.mat; amplitude = max - min, i.e. peak-to-peak, per their Kinematics.rmd),
#     fitted as their polyfitDat.m does (research/kinematics/envelopes_disanto2021.json). The species' own clips when it is in the
#     data; else the median of its swimming mode (anguilliform / subcarangiform / carangiform / thunniform).
#   lambda (body lengths): the species' value where published (research/fish_kinematics_lit.json), else the mode median from
#     Di Santo et al. 2021 (a 0.75, sc 0.93, t 1.14); carangiform 0.96 (Atlantic mackerel, the one carangiform value in that list).
#   Fin swimmers (labriform, balistiform, ...) get the subcarangiform row: it is their BURST gait (Korsmeyer et al. 2002: parrotfish
#     switch to body and caudal fin above 3-3.5 L/s); their slow fin gait is not this table.
#   L (m): the length the model is built at = FishBase common length, else 0.6 x max length (GAME CHOICE, marked), snout at z = -L/2.
# usage: python3 fish_waves.py <research dir> <out csv> <out sources json>
import sys, json
R, OUT, SRC = sys.argv[1], sys.argv[2], sys.argv[3]
db = json.load(open(f"{R}/fish_species_db.json")); env = json.load(open(f"{R}/kinematics/envelopes_disanto2021.json"))
MODE = {"anguilliform": "a", "subcarangiform": "sc", "carangiform": "c", "thunniform": "t"}
LAM_MODE = {"a": (0.75, "Di Santo 2021, anguilliform median"), "sc": (0.93, "Di Santo 2021, subcarangiform median"),
            "c": (0.96, "Di Santo 2021, Atlantic mackerel (only carangiform value)"), "t": (1.14, "Di Santo 2021, thunniform median")}
# 2026-11-01: wavelengths from the Dryad data itself (Megakine.csv "wavelength", BL; median of the species' clips; mode medians below)
import csv, statistics as st
_mk = list(csv.DictReader(open(f"{R}/kinematics/dryad/Megakine.csv")))
_by = {}
for q in _mk:
    try: _by.setdefault(q["species"].replace("_", " ").strip(), []).append(float(q["wavelength"]))
    except ValueError: pass
LAM_SP = {k: (round(st.median(v), 3), "Di Santo 2021 Dryad Megakine.csv, median of %d clips" % len(v)) for k, v in _by.items()}
_bm = {}
for q in _mk:
    try: _bm.setdefault({"Anguilliform": "a", "Sub-carangiform": "sc", "Carangiform": "c", "Thunniform": "t"}[q["Swimmingmode"]], []).append(float(q["wavelength"]))
    except (ValueError, KeyError): pass
LAM_MODE = {k: (round(st.median(v), 3), "Di Santo 2021 Dryad Megakine.csv, %s median of %d clips" % (k, len(v))) for k, v in _bm.items()}
envsp = {k.replace("_", " "): v for k, v in env["by_species"].items()}
# beat frequency the model's material carries (Hz), from the Strouhal number St = f * A_pp / U (Triantafyllou; Taylor et al. 2003) with the
# species' own measured St and tail amplitude A_pp (Di Santo 2021 Megakine.csv medians), else its mode's medians, at a cruise speed
# U = CRUISE body lengths per second (GAME CHOICE: the simulation will set the speed; this is the idle beat).
CRUISE = 1.0
def _med(rows, k):
    v = []
    for q in rows:
        try: v.append(float(q[k]))
        except ValueError: pass
    return st.median(v) if v else None
_sprows, _mrows = {}, {}
for q in _mk:
    _sprows.setdefault(q["species"].replace("_", " ").strip(), []).append(q)
    _mrows.setdefault({"Anguilliform": "a", "Sub-carangiform": "sc", "Carangiform": "c", "Thunniform": "t"}.get(q["Swimmingmode"]), []).append(q)
rows, src = [], {}
for i, (n, e) in enumerate(sorted(db.items())):
    m = MODE.get((e.get("swim_mode") or "").lower(), "sc"); fin = (e.get("swim_mode") or "").lower() not in MODE
    if n in envsp: E, es = envsp[n], "Di Santo 2021 species clips (n=%d)" % envsp[n]["n_clips"]
    else: E, es = env["by_mode"][m], "Di Santo 2021 %s median (n=%d)" % (m, env["by_mode"][m]["n_clips"])
    lam, ls = LAM_SP.get(n) or LAM_MODE[m]
    L = e.get("common_length_cm"); lsrc = "FishBase common length"
    if not L: L = 0.6 * (e.get("max_length_cm") or 30); lsrc = "GAME CHOICE 0.6 x FishBase max length"
    L = round(L / 100.0, 4)
    rr = _sprows.get(n); stv = rr and _med(rr, "St"); amp = rr and _med(rr, "tailAmp"); fs_ = "St and tail amplitude: species medians (Di Santo 2021)"
    if not stv or not amp: stv, amp, fs_ = _med(_mrows[m], "St"), _med(_mrows[m], "tailAmp"), "St and tail amplitude: %s medians (Di Santo 2021)" % m
    f = round(stv * CRUISE / amp, 3); fs_ += "; f = St U / A_pp at U = %g L/s (game choice)" % CRUISE
    # pose (column 10, read by the game's placement, not the shader): 0 upright fish; 1 flatfish of a right-eyed family (Pleuronectidae
    # "righteye flounders", Soleidae) lying on its blind left side; -1 left-eyed (Paralichthyidae, Bothidae) on its right side;
    # 2 seahorse (Hippocampus) swimming upright: its model is built from the picture turned so the head leads (fish_outline_overrides)
    fam = e.get("family") or ""
    pose = 1 if fam in ("Pleuronectidae", "Soleidae") else -1 if fam in ("Paralichthyidae", "Bothidae") else 2 if n.startswith("Hippocampus ") else 0
    cn = (e.get("common_name") or "").replace(",", " ").strip()           # column 11: FishBase English name, for /seabed fish (not the shader)
    rows.append([i, n, L, lam, -L / 2, E["c0"] / 2, E["c1"] / 2, E["c2"] / 2, f, pose, cn])
    src[n] = {"row": i, "swim_mode": e.get("swim_mode"), "table_mode": m, "fin_swimmer_burst_row": fin, "envelope": es, "lambda": ls, "L_m": L, "L": lsrc, "f_hz": f, "f": fs_}
with open(OUT, "w") as f:
    f.write("# row,species,L_m,lambda_L,z_snout_m,a0,a1,a2,f_hz,pose,common_name  (HopelessBiosphere fish body wave; sources: research/fish_waves_sources.json)\n")
    for r in rows: f.write("%d,%s,%.4f,%.3f,%.4f,%.6f,%.6f,%.6f,%.3f,%d,%s\n" % tuple(r))
json.dump(src, open(SRC, "w"), indent=1)
print(len(rows), "rows;", sum(1 for v in src.values() if "species clips" in v["envelope"]), "with the species' own envelope;",
      sum(1 for v in src.values() if v["fin_swimmer_burst_row"]), "fin swimmers (burst row)")
