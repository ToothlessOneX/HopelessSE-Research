# benthos_simchart.py - chart of Tests/BenthosSim output (sim.csv, sim.txt): game-thread ms per tick of the REAL Benthos code for each food
# web and each spawn-cost MODEL, the 2 ms budget, objects shown over time; and a top-down map of what the code placed (objects_<t>.csv).
# (saved tool, 2026-11-02)   usage: python3 benthos_simchart.py <sim dir> <out prefix> [compare dir]
import sys, csv, collections
import numpy as np
import matplotlib; matplotlib.use("Agg")
import matplotlib.pyplot as plt
d, out = sys.argv[1], sys.argv[2]; cmp_dir = sys.argv[3] if len(sys.argv) > 3 else None
def load(dd):
    R = collections.defaultdict(list)
    for r in csv.DictReader(open(dd + "/sim.csv")): R[(r["template"], float(r["spawn_ms"]))].append(r)
    return R
R = load(d); C = load(cmp_dir) if cmp_dir else None
temps = sorted({k[0] for k in R}); spawns = sorted({k[1] for k in R})
fig, ax = plt.subplots(len(temps), 2, figsize=(15, 3.2 * len(temps)), constrained_layout=True, squeeze=False)
cols = {s: c for s, c in zip(spawns, ["#1f77b4", "#ff7f0e", "#c0392b", "#2ca02c"])}
for i, t in enumerate(temps):
    for s in spawns:
        rows = R[(t, s)]; x = np.array([float(r["seconds"]) for r in rows]); y = np.array([float(r["ms"]) for r in rows])
        ax[i][0].plot(x, y, lw=0.6, color=cols[s], label="spawn MODEL %.2f ms (mean %.2f, worst %.1f)" % (s, y.mean(), y.max()))
        if C and (t, s) in C:
            rc = C[(t, s)]; ax[i][0].plot([float(r["seconds"]) for r in rc], [float(r["ms"]) for r in rc], lw=0.5, color=cols[s], ls=":", alpha=0.7)
        ax[i][1].plot(x, [int(r["objects"]) for r in rows], color=cols[s], lw=1)
        if C and (t, s) in C:
            rc = C[(t, s)]; ax[i][1].plot([float(r["seconds"]) for r in rc], [int(r["objects"]) for r in rc], color=cols[s], lw=0.8, ls=":")
    ax[i][0].axhline(2, color="#555", ls="--", lw=0.8); ax[i][0].text(0, 2.05, "2 ms budget a pass", fontsize=7, color="#555")
    ax[i][0].set_ylabel(t + "\nms a tick"); ax[i][0].legend(fontsize=7, loc="upper right"); ax[i][0].axvline(10, color="#aaa", lw=0.6)
    ax[i][1].set_ylabel("objects shown"); ax[i][1].axhline(600, color="#555", ls="--", lw=0.8); ax[i][1].axvline(10, color="#aaa", lw=0.6)
ax[-1][0].set_xlabel("seconds (still for 10 s, then swimming 1 m/s)"); ax[-1][1].set_xlabel("seconds")
fig.suptitle("HopelessBiosphere bottom animals, simulated tick by tick: REAL Game/Benthos.cs on Keen's EarthLike shape; entity creation is a MODEL (busy wait)" + ("; dotted = " + cmp_dir.split("/")[-1] if cmp_dir else ""), fontsize=10)
fig.savefig(out + "_ticks.png", dpi=90)
# map: one panel per food web, objects coloured by model, size by animals
fig, ax = plt.subplots(1, len(temps), figsize=(5 * len(temps), 5.2), constrained_layout=True, squeeze=False)
for i, t in enumerate(temps):
    try: rows = list(csv.DictReader(open(d + "/objects_%s.csv" % t)))
    except FileNotFoundError: continue
    models = sorted({r["model"] for r in rows}); cm = plt.get_cmap("tab20")
    for j, m in enumerate(models):
        rr = [r for r in rows if r["model"] == m]
        p = np.array([[float(r["x"]), float(r["y"])] for r in rr])          # metres east, north of the diver (BenthosSim writes the local frame)
        ax[0][i].scatter(p[:, 0], p[:, 1], s=[4 + 3 * int(r["animals"]) for r in rr], color=cm(j % 20), label="%s (%d)" % (m, len(rr)))
    ax[0][i].set_title(t + ": %d objects" % len(rows), fontsize=9); ax[0][i].set_aspect("equal"); ax[0][i].legend(fontsize=6, loc="lower left")
fig.suptitle("Where the real code placed the bottom animals around the diver at the end of the run (metres)", fontsize=10)
fig.savefig(out + "_map.png", dpi=90); print(out + "_ticks.png", out + "_map.png")
