# HopelessSeabed test maintenance

Owner 2026-11-02: tests must also be tested for efficiency, regularly, so they do not build on errors or waste compute.

**Every run:** `sh tools/run_tests.sh out` prints `TIME` for each suite, appends the run to `Tests/history.tsv` (committed) and prints the TO DO list from `tools/testmaint.py`. The list holds SLOWER (more than 1.25 x the median and +5 s), BUDGET (more than 60 s), MISSING, FAIL, BUILD_FAIL and SKIP. Work the list before new work.

**Log**
- 2026-11-02: 12 suites, 57 s.
  - EcoWebCheck check 7 ran 600 worker passes on 16,000 cells (13 s) and checked only the lag at the end.
  - Measured over 2,400 passes, the lag is a sawtooth from 0.5 to 1.6 days with a period of about 1,400 passes and no drift. The first peak, 1.60 days, comes at pass 150.
  - Now 300 passes, with the PEAK lag checked every 10 passes. That is a stronger check in half the time. The suite now takes 41 s.
- 2026-11-02: FishLedgerCheck takes 14 s: 6 habitats x 10 years of catch-up compared against 1-day steps (0.1-0.9 % apart). It is kept, because the 10-year span is the claim it tests.
- The off-game tick simulator (`tools/benthos_sim.sh`) is a measurement, not a gate. It takes about 8 minutes for before and after together. Never run it while the test suites run (2 cores: the timing gets contended).
