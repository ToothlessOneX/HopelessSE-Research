Hopeless Missile Controller v0.12.8 by David Mulkey (Hopeless Engineering)
Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.

Block: "Missile Controller" (large and small grid).
- Launch: separation from the host (auto) or the Launch action / button. Release blocks: name them [Launch].
- Delays from launch: clearance (straight thrust), tracking (guidance start), arming (+ safe distance).
- Host target mode: the host's target is read once at launch (PB handoff, player lock, parent missile,
  custom turret, AI offensive block, turrets) and kept. Lost target: search near its last position.
- GPS neighbourhood mode: finds an enemy grid inside the radius by priority; fallback strike / search.
- Cluster: name release blocks [Cluster] (merge, connector, rotor, hinge). Spin, release, post action.
  Spin rate is in rpm (revolutions per minute). Controllers saved before 0.12.4 kept
  their rate in rad/s; they are converted on load, so the spin stays the same.
- Programmable Block properties: HM.HandoffEntity (long), HM.HandoffPos (Vector3D), HM.Status (string).
Log lines start with [HopelessMissile].

Install: extract so the path is %AppData%\SpaceEngineers\Mods\HopelessMissile\Data\... (Data directly
inside HopelessMissile). One folder deeper and the game reports "LOADED ONLY x/6 PHASES".
0.2.1: fixes a failed world save ("Collection was modified") caused by the settings storage.
0.2.2: the controller's screen face is the missile's nose (FWD arrows on the block), its top is kept away
       from gravity (UP tags). Terminal phase: own navigation constant (default 3 from 800 m, measured best).
0.3.0: the front screen is a live LCD running the "Missile Controller" app (launch checklist before
       launch; state, target, range, warheads and timers in flight). The status light shows missile state.
0.4.0: TV guidance. Put a camera on the missile facing the nose. In flight, use the toolbar action
       "Missile camera (TV)" on any cockpit/remote/seat (or chat "/hm cam") to view it. In that view:
       hold right mouse = steer with the mouse, release = hold heading, left click = lock what is under
       the crosshair (15 km), middle click = back to autonomous guidance. Impact fuse while steered.
0.5.0: touch screen. Aim at the controller's screen and left-click the buttons (no other mod needed):
       TARGET MODE, AUTO LAUNCH, PAGE (checklist / 3 settings pages with - and +; hold to repeat),
       LAUNCH (asks to confirm: LAUNCH or LAUNCH+TV, CANCEL sits where LAUNCH was), RESET, TV VIEW.
       While you aim at the screen your tool and weapon buttons are off, so a click never fires.
       A screen behind another block cannot be touched. Reach: "Touch reach" slider (default 10 m).
       Chat "/hm touch" shows the touch counters.
0.6.0: missile nesting. A controller behind another controller's [Cluster] link is RIDING (purple light):
       it does not launch, and the parent does not use its thrusters or warheads. When the flying parent
       releases it, it launches itself: in GPS mode it flies to its OWN GPS area; in HOST mode it takes
       the parent's target. Any depth (a missile in a missile in a missile). Put the [Cluster] tag on the
       parent's side of the link (parent's merge block, rotor base or connector). A missile merged into
       another with no [Cluster] link rides too, with a warning: nothing can release it.
       Manual launch never releases [Cluster] links on the pad.
0.7.0: "Missile Launcher" app for any LCD: every Missile Controller on the ship and the missiles that
       launched from it. Touch on flat LCD panels (10 m): FIRE (tap, then tap CONFIRM within 5 s), TV view
       of a flying missile, pages. Riding and spent missiles have no FIRE. Cockpit screens show the list.
0.8.0: RANGE EST on the checklist: from the missile's own tanks, batteries, forward thrust and mass
       (space, no gravity) and its Max flight time. The game's own fuel rates are used (measured in IL).
       FLIGHT RECORDER: every flight writes flight_<id>_<date>.csv to this mod's folder in the world's
       Storage folder (2 samples/s) and logs a FLIGHT REPORT: path, top speed, closest approach, fuel and
       power used, and the estimate against the measured result. Open the CSV with FlightReplay.html.
       AUTO-REARM: name a projector (with the missile blueprint) and welders "[Rearm]" on the ship. The
       welders run while the projection is not complete and turn off when it is. A new controller welded
       where a launched one stood takes its settings. The launcher app shows REARM nn% / REARM READY.
       AIM AT (terminal, or settings page 4): Centre, Weapons, Propulsion or Power, like the vanilla
       turret's subsystem targeting: the nearest working block of that kind, the centre if none.
       NEW TGT (launcher app, flying missiles): the missile takes its launch ship's current target.
0.9.0: SELF-TEST (TEST on the screen, terminal button, PB action): checks every thruster, gyro, warhead,
       camera, tank and battery of the missile. Nothing moves, nothing arms. Result on the screen and log.
       PRESETS (screen page 6): 4 slots per player, SAVE (tap twice) and LOAD.
       FRIENDLY GUARD (default ON): refuses a launch command when a friendly grid or player is within 400 m
       ahead of the nose or on the line to the target (up to 3 km).
       WHO MAY FIRE: block access (default), owner only, faction only. It also guards the settings, and
       only the owner can change it. Every FIRE is logged with the player's name.
       LAUNCHER: bays from names ("Missile 3 [Bay A]" -> BAY A), SORT by NAME / STATE / BAY, a strip with the
       last launch or flight report, and a REARM parts strip (PARTS OK / SHORT: what is missing).
       CUES: sound blocks and lights named [Launch FX] (launch), [Ready FX] (rearm complete), sound blocks
       named [Confirm FX] (beep on CONFIRM, heard by the player who tapped).
       PB: HM.RangeEst, HM.Phase, HM.Notice, HM.Ready, HM.Riding, HM.LastEvent, HM.RearmProgress;
       actions HM.Reset, HM.SelfTest, HM.Retarget.
0.10.0: SERVER SETTINGS in the world's Storage folder (config.txt, all ON by default): MaxInFlightPerOwner,
       TvGuidance, NewTarget, Nesting, Cluster, Rearm, Touch, ForceFriendlyGuard, HudMarkers. Admin: /hm reload.
       HUD MARKERS for your own missiles in flight (name, state, distance, ARMED) and a message when a
       flight ends. /hm markers turns them off for you.
       "Missile Stats" LCD app: shots, hits, best closest approach, mean fuel used, per player (stats.csv).
       PERFORMANCE PROBES: a perf line in the log every minute; /hm perf shows it now.
       thumb.jpg for the workshop.
0.11.0: SCREEN THEMES (settings page 5): blue, amber, green, night (red, low glare).
       TRAINING MODE (settings page 5): warheads never arm; a pass within fuse range ends the flight as a
       "training hit" and counts in the stats as "<player> (training)". The missile still flies into the
       target (kinetic).
       DAMAGE REPORT in flight: "DAMAGE THR n/m GYRO n/m" on the flight page and in the log.
       "Missile Track" LCD app: top-down track of the last flight from this ship (launch, end, target).
       "Missile Help" LCD app: 8-page quick guide; touch < > on LCD panels.
0.12.0: PAD STATUS LIGHTS: a light named [Status] (optional bay tag, "[Status] [Bay A]") shows the pad:
       green = a missile READY, red blink = self-test fault, purple = riding only, amber blink = [Rearm]
       rebuilding, amber = not ready, dim = empty. Server setting StatusLights.
       MAINTENANCE SELF-TEST: every missile tests itself every AutoTestMinutes (10); a fault shows on the
       screen, the launcher row and the status light.
       COPY TO BAY (settings page 5, tap twice): this missile's settings to every missile of the same bay
       on the ship. Each keeps its own GPS point and WHO MAY FIRE.
       "Missile Logs" LCD app: the last 10 flights from this ship (since you joined); tap one for its track.
       FACTION SCOREBOARD: Missile Stats also totals per faction tag.
       OWN SOUNDS: HM_Confirm, HM_Launch, HM_Ready (made for this mod). Server setting Sounds.
       INVENTORY ALERT: the launcher parts strip warns "LOW: cargo for N more" below RearmAlertBelow (2).
0.12.1: LAUNCH-SHIP SAFETY (fix: a missile could fly into the ship it was launched from).
       - The launch ship (its whole construct) is never a target: not at launch, not in a GPS search,
         not on NEW TGT, not on a TV-mode lock.
       - If the straight way to the target passes the launch ship, the missile steers around it first.
       - Warheads never arm while the missile avoids the ship or is inside ARM SAFE DIST of it; they are
         disarmed again if it comes back that close, and a detonation that close is refused.
       Log lines: "SAFETY: ..." and "capture REFUSED / retarget REFUSED / operator lock REFUSED".
0.12.2: TARGETING FIXES for 0.12.1.
       - Own and faction grids are targets again (as in 0.12.0). FRIENDLY GUARD only checks the launch.
       - "Launch ship" = its rotor/piston/hinge construct. Grids held by a landing gear or a locked
         connector are no longer counted as the launch ship (0.12.1 refused them as targets).
       - The path guard uses the real hull box of the ship (15 m margin). A missile with a clear way
         no longer steers away from the target after launch.
       - A refused target now shows on the screen: "TARGET REFUSED: ...".
       Log: "launch ship: '<name>', N grid(s) in its mechanical construct".
0.12.3: TARGETING FIXES (reported by a tester).
       - HOST mode never uses the GPS point. Before, with nothing captured, it flew to the GPS area; and a
         cluster with deploy reference GPS used the GPS point in HOST mode too. Now both need GPS mode.
       - Nothing captured at launch (HOST mode): the missile asks the host again 2 times a second while it
         waits (5 s), so a turret / AI block / lock that finds the target just after launch still counts.
       - Probes: "capture at launch: no target captured (...)" now lists what the host had (controllers and
         lock, custom turret controllers, AI offensive blocks on and found, turrets with a target).
         GPS search logs every 20th empty scan with what it skipped (unowned, neutral, friendly, launch ship).
         A late capture logs "late capture at t=...".

0.12.4: SPIN RATE IN RPM.
       - The cluster spin rate is set in rpm (default 30 rpm, range 0 to 300). Old controllers kept
         rad/s; they convert on load (3 rad/s becomes 28.6 rpm), so the spin is the same.
0.12.5: TARGETING FIX (0.12.3 broke it).
       - HOST mode: when the ship gives no target, the missile asks it again for 2 s, then searches the
         GPS area if a GPS point is set (as 0.12.2 and before). 0.12.3 had removed that search, so these
         missiles went inert. Log: "HOST mode: the ship gave no target in 2 s ...; searching the GPS area".
         Screen: "NO SHIP TARGET: searching GPS area".
       - Cluster: deploys at the GPS point again when the missile flies to the GPS area.
0.12.6: THE MISSILE FINDS A TARGET ITSELF.
       - HOST mode, no target from the ship after 2 s and no GPS point: the missile searches itself for
         enemy grids within GPS RADIUS (default 1000 m) of a point that far ahead on its way, by its
         priority setting. Nothing found within SEARCH TIME: it disarms (it never detonates at an empty
         point it chose). Log: "searching itself". Screen: "NO TARGET GIVEN: searching ahead".
0.12.7: SEARCH THE LAUNCH AREA.
       - With no target and no GPS point the missile searches its launch area: enemy grids within
         GPS RADIUS (default 1000 m) of the point it was launched from, circling it at half that radius.
         Screen: "NO TARGET GIVEN: searching launch area".
0.12.8: ENEMIES ONLY.
       - Every target (ship lock, parent missile, turret controller, AI block, turrets, PB handoff, late
         capture, NEW TGT, operator lock) must be an enemy of the controller's owner, the same test the
         area search uses. Own, faction, friendly, neutral and unowned grids are refused. Log: "is not an
         enemy (...)". A refused source is passed over, so the next source can still give an enemy.
       - TRAINING MODE still takes any target (warheads never arm), for training on your own drones.
