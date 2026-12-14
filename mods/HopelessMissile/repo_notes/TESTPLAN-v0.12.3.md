# Hopeless Missile Controller v0.12.3 — in-game test plan

Do the tests in order. Each test has a PASS line. If a test fails, send the log
(`%AppData%\SpaceEngineers\SpaceEngineers_*.log`, lines with `HopelessMissile`) and a screenshot.
Type `/hm perf` at the end of each session and send that line too.

**Setup (creative world, space, one large ship):**
- Missile A: small grid. Thrusters toward the nose, 1 gyro, 1 warhead, 1 battery, 1 camera on the nose, Missile Controller (screen toward the nose). Merge block to the ship named `[Launch]`.
- Target: any grid with an enemy owner (or unowned), 2 km away.
- Ship: 1 LCD panel set to the app "Missile Launcher", 1 LCD panel set to "Missile Stats".

## 1. Block and screen
1. Place the controller. The screen shows the app (READY / IDLE) and the checklist.
   PASS: text fits inside the screen; FWD arrows point at the nose.
2. Check RANGE EST on the checklist.
   PASS: a value is shown (not "NO FWD THRUST").

## 2. Touch screen
1. Aim at the screen from 2 m, straight on. A white dot follows the aim.
   PASS: the dot is under the crosshair.
2. Aim from a steep angle (about 60°) and from 8 m.
   PASS: the dot is still under the crosshair.
3. Hold a hand drill or welder and click buttons on the screen.
   PASS: the tool does not fire; it works again when you look away.
4. Tap PAGE through all 6 pages. On page 2, hold `+` on ARM DELAY.
   PASS: the value goes up 0.5 at a time and repeats after about 0.5 s.
5. Tap TEST.
   PASS: "SELF-TEST OK: n blocks" (green). Turn off one thruster and tap TEST again → it is named as BAD.

## 3. Launch and flight (HOST mode)
1. Lock the target (vanilla lock), tap LAUNCH, then CONFIRM LAUNCH.
   PASS: the missile separates, flies straight for the clearance time, then turns to the target.
2. Watch the state on the HUD marker (`> name STATE distance`).
   PASS: the marker moves with the missile; ARMED appears after the arm delay.
3. Hit.
   PASS: detonation near the target; message "FLIGHT COMPLETE"; the Missile Stats LCD shows 1 shot, 1 hit.
4. Log check: `FLIGHT REPORT` line and `flight log written: flight_….csv`.
   PASS: the CSV is in the world's Storage folder; it opens in FlightReplay.html.
5. Compare RANGE EST (before launch) with the FLIGHT REPORT.
   Report the two numbers to Claude.

## 4. TV guidance
1. Build Missile B with a nose camera. Launch with LAUNCH+TV.
   PASS: the view switches to the missile camera after separation.
2. Hold right mouse and move the mouse. Then left-click on a grid. Then middle-click.
   PASS: steer works (tell Claude if up/down is reversed); the lock takes the grid; middle-click returns to autonomous.

## 5. GPS mode
1. Missile C in GPS mode with a GPS 1 km from a target grid, radius 1500 m.
   PASS: it flies to the area, finds the target, hits it.
2. Same, but no grid in the area, fallback "Search, then disarm".
   PASS: it circles for the search time, then disarms (log: `search time over -> Disarm`).

## 6. Launcher app
1. Tap FIRE on a READY row, then CONFIRM.
   PASS: that missile launches (and only that one).
2. Tap NEW TGT on a flying missile after you lock a new target.
   PASS: log `RETARGET … -> <new target>`.
3. Name two missiles `… [Bay A]` and one `… [Bay B]`. Tap SORT.
   PASS: BAY chips show; SORT BAY groups them.

## 7. Nesting
1. Missile P (parent) carries Missile K (child) through a merge block named `[Cluster]` on P's side. K in GPS mode.
   PASS: K shows RIDING (purple light); P's checklist says "1 nested".
2. Launch P.
   PASS: K stays attached until P releases it near the target; then K flies to its own GPS area. Log: `RIDING on`, `released by parent`.

## 8. Rearm, cues, safety
1. Projector with Missile A's blueprint and 2 welders, all named `[Rearm]`. Components in a cargo container.
   PASS: after a launch, the welders turn on, rebuild the missile, then turn off; the launcher shows REARM % and PARTS OK / SHORT.
   PASS: the new controller has the old settings (log: `rearm - settings taken from`).
2. Sound block named `[Launch FX]`, light named `[Launch FX]`.
   PASS: sound plays and the light blinks at launch.
3. Put a friendly grid 200 m in front of the nose. Tap LAUNCH → CONFIRM.
   PASS: refused, screen shows "GUARD: friendly …".

## 9. Multiplayer (dedicated server or with a friend)
1. Friend joins. Both see the same state on the screens and the launcher.
2. Set WHO MAY FIRE = OWNER on your missile. Friend taps FIRE.
   PASS: refused ("owner only"); log shows the friend's name.
3. Friend views your missile through its camera (if allowed).
   PASS: tell Claude how far away the camera view still updates.

## 10. Performance
Fly 4 missiles at once. Type `/hm perf`.
PASS: send the line to Claude (target: well below 1 ms/s per probe).

## 11. v0.11.0 additions
1. Settings page 5: tap SCREEN THEME four times.
   PASS: the screen goes BLUE → AMBER → GREEN → NIGHT (red) and back; text stays readable.
2. TRAINING MODE ON, launch at a target grid.
   PASS: the warheads never arm (ARM bar stays orange); a close pass ends with "training hit"; the missile still hits the target as a kinetic hit; Missile Stats shows "<you> (training)".
3. LCD app "Missile Track" on the launch ship.
   PASS: after a flight it shows the top-down path, launch, end and target markers, and the result line.
4. LCD app "Missile Help" on an LCD panel. Tap > and <.
   PASS: 9 pages; text fits.
5. Shoot one thruster off a missile in flight (or grind it from a second ship).
   PASS: the flight page shows "DAMAGE THR n/m" in red.

## 12. v0.12.0 additions
1. Interior light named `Pad light [Status]` on the ship with Missile A (READY).
   PASS: within 3 s it turns green. Launch: it goes dim (empty pad).
2. Add `[Rearm]` projector and welders, launch again.
   PASS: the light blinks amber while the welders build, then green.
3. Turn off one thruster on a missile on the pad. Wait up to 10 min (or set AutoTestMinutes=1 in config.txt, `/hm reload`).
   PASS: the screen and launcher row show the fault in red; the status light blinks red.
4. Name two missiles `… [Bay A]`. On one, change ARM DELAY, then settings page 5 → COPY TO BAY, tap twice.
   PASS: "Copied to 1 missile(s) in BAY A"; the other one has the new ARM DELAY and still its own GPS.
5. LCD app "Missile Logs". Fly 2 missiles. Tap a row, then BACK.
   PASS: list shows both flights, newest first; tap shows the track; BACK returns.
6. Join a faction, fly 1 missile. Missile Stats.
   PASS: a FACTIONS table with your tag.
7. Sounds: CONFIRM beep (HM_Confirm), launch sound (HM_Launch), rearm complete chime (HM_Ready).
   PASS: you hear all 3. If not: send the log lines with "sound".
8. Cargo with parts for 1 missile only (RearmAlertBelow = 2).
   PASS: the launcher parts strip shows "LOW: cargo for 1 more" in amber.

## 13. v0.12.1 launch-ship safety
1. Lock a target on the far side of your ship (the ship between the missile and the target). Launch.
   PASS: the missile does not touch the ship. Log: "SAFETY: the way to the target passes the launch ship ... steering around it", then "SAFETY: clear of the launch ship".
2. Lock your own launch ship (or a grid on a rotor/piston of it), launch.
   PASS: log "capture REFUSED (...): '<ship>' is the launch ship"; the missile does not attack it.
3. (changed in 0.12.2) Your own test target (owned by you), FRIENDLY GUARD ON, auto-launch by separation: the missile attacks it.
4. TV mode: fly the missile back at your ship.
   PASS: within ARM SAFE DIST the log says "warheads DISARMED"; no warhead explosion at the ship.

## 14. v0.12.2 targeting fixes
1. Park the launch ship with a landing gear on a pad grid. Park your test target on the same pad. Lock the target, launch.
   PASS: the missile attacks the target. Log: "launch ship: '<ship>', N grid(s) in its mechanical construct" (the pad and the target are not in N); no "capture REFUSED".
2. Same with the launch ship docked by a locked connector to a station; target on the station's own pad.
   PASS: as test 1.
3. Missile on a side rail, target straight out from the rail (clear way).
   PASS: no "SAFETY: the way to the target passes the launch ship" line; the missile turns straight to the target.
4. Lock your own launch ship. Launch.
   PASS: the screen shows "TARGET REFUSED: '<ship>' is the launch ship"; log "capture REFUSED".
5. Target on the far side of the ship (as 13.1).
   PASS: the missile goes round the ship and hits; log "SAFETY: ... steering around it", then "SAFETY: clear".

## 15. v0.12.3 targeting fixes
1. HOST mode, a GPS point typed in the block, nothing locked, no turret target. Launch.
   PASS: the missile does NOT fly to the GPS point. Log: "capture at launch: no target captured (<what the host had>)", then "HOST mode: nothing captured (...)", "inert" after 5 s.
2. HOST mode, turrets on, enemy just inside turret range. Launch at once (before the turrets lock).
   PASS: log "late capture at t=... s: turrets (...)"; the missile attacks.
3. GPS mode, GPS point near an enemy grid. Launch.
   PASS: as before, "search found ...". If nothing is found, every 20th scan logs what was skipped.
4. Cluster with deploy reference GPS, HOST mode: deploys on the time-to-go to the TARGET, not the GPS point.
