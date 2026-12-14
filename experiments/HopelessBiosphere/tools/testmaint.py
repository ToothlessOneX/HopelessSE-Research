# testmaint.py - test maintenance for HopelessBiosphere (skill test-maintenance; owner 2026-11-02: "Your tests need to also be tested for
# efficiency ... this needs to be a regular activity"). Appends this run's times (tools/run_tests.sh times.tsv) to Tests/history.tsv
# (committed) and prints the TO DO list: SLOWER (> 1.25 x median of earlier runs and +5 s), BUDGET (> 60 s), MISSING (ran last time,
# not now), FAIL, BUILD_FAIL, SKIP. (saved tool)   usage: python3 testmaint.py <times.tsv> <history.tsv>
import sys, os, time, statistics
cur = [l.rstrip("\n").split("\t") for l in open(sys.argv[1]) if l.strip()]; hist = sys.argv[2]
rows = [l.rstrip("\n").split("\t") for l in open(hist)] if os.path.exists(hist) else []
run_id = time.strftime("%Y-%m-%dT%H:%M:%S"); runs = sorted({r[0] for r in rows})
prev = {r[1] for r in rows if runs and r[0] == runs[-1]}
todo = []
for n, st, t in cur:
    t = float(t); past = [float(r[3]) for r in rows if r[1] == n and r[2] == "PASS"]
    if st != "PASS": todo.append("%s %s" % (st, n))
    if t > 60: todo.append("BUDGET %s: %.0f s (over 60 s)" % (n, t))
    if len(past) >= 2 and t > 1.25 * statistics.median(past) + 5: todo.append("SLOWER %s: %.0f s (median %.0f s)" % (n, t, statistics.median(past)))
for n in sorted(prev - {c[0] for c in cur}): todo.append("MISSING %s (ran last time)" % n)
with open(hist, "a") as f:
    for n, st, t in cur: f.write("%s\t%s\t%s\t%s\n" % (run_id, n, st, t))
tot = sum(float(c[2]) for c in cur)
print("TEST MAINTENANCE: %d checks, %.0f s in all; slowest: %s" % (len(cur), tot, ", ".join("%s %.0f s" % (c[0], float(c[2])) for c in sorted(cur, key=lambda c: -float(c[2]))[:3])))
print("TO DO: " + ("none" if not todo else "\n  " + "\n  ".join(todo)))
