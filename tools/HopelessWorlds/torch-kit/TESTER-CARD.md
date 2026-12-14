# Hopeless Water + Hopeless Hydro — Torch test: tester card

By David Mulkey (Hopeless Engineering). Test build, 31 October 2026. Read this before you join.

## 1. Install (every player)

1. Close Space Engineers.
2. Copy `HopelessWater.dll` and `HopelessHydro.dll` from the `players` folder of this kit into your Pulsar **Legacy/Local** plugins folder. Replace the old files. Keep a copy of the old files.
3. Check the two files against `SHA256SUMS` (PowerShell: `Get-FileHash HopelessWater.dll`). The hashes must be the same as the list.
4. In Pulsar, turn on both plugins. Start the game and join the server.

All players and the server must use **these two DLLs, from this kit**. A different build is not "close enough": the plugins add their own voxel ice materials, and a different build or a different material list gives you the wrong ground.

## 2. Rules for the test

- **No other voxel-material mods** (no mod that adds or changes ore, ice or ground materials). They change the voxel material table, and your ground then differs from the server's.
- **Do not use `/water fill`, `/water ocean`, `/water clear`, `/water undo`, `/water lakes on|off`** or the `/hydro` water commands (`pour`, `spring`, `level`, `drain`, `sink`, `stop`, `clear`, `fill`, `fillall`, `sea`, `region here`, `auto on|off`) **unless you are an admin** of the server. From a player these commands go to the server. The server runs them only for an admin, and refuses everybody else.
- **Stay on one coast.** The server simulates the rivers (Hopeless Hydro) in **one** region, around the first player. Rivers and river ice far from that player are not simulated on the server. Play near each other.
- Reading commands (`/water`, `/water here`, `/hydro`, `/hydro here`, `/hydro status`) are fine at any time. They show only your own plugin.

## 3. What you see when you join

- A few seconds after your world loads, the two plugins compare your build with the server's.
- If they are **the same**, nothing is shown in chat. Your plugin logs `the server runs the same build`.
- If they are **different**, you get a chat line that starts with `THE SERVER RUNS ANOTHER HOPELESS WATER` or `THE SERVER RUNS ANOTHER HOPELESS HYDRO`. It names both builds. **Stop and fix your DLLs** (step 1) before you test anything.

## 4. What to test

1. **Ships float** on the sea and on a lake, the same for all players.
2. **Ice holds and breaks.** A heavy vehicle on thin ice breaks it at the same place for all players.
3. **Holes, late join.** Break a hole. Then a player who was NOT on the server joins. He must see the same hole, at the same stage of refreezing (lakes and rivers).
4. **Pocket lakes (admin).** An admin types `/water fill` in a basin. All players must get the lake, and a ship must float in it (the server now has that water too).
5. **Commands (non-admin).** A non-admin types `/water fill`. He must get the reply `the server refused ... only an admin may change the water`.
6. **Rivers after a copy.** The server admin copies the world folder and loads the copy. The rivers must still be there (the water file is now inside the world folder: `HopelessHydro.hydro`).

## 5. How to report

Send David, for each problem:

- **What you did, where, and the time** (your clock, to the minute).
- **Your logs:** `%AppData%\SpaceEngineers\HopelessWater\HopelessWater.log` and `%AppData%\SpaceEngineers\HopelessHydro\HopelessHydro.log` (and the `.previous.log` next to each), and `SpaceEngineers.log`.
- **The server admin:** the two plugin logs in the Torch instance folder (`HopelessWater\HopelessWater.log`, `HopelessHydro\HopelessHydro.log`), the Torch log, and the output of `measure.ps1` (section 6).
- A screenshot if you can.

## 6. Measurements (server admin)

On the Torch host, after the test, run in PowerShell:

```
powershell -ExecutionPolicy Bypass -File measure.ps1 -Instance "D:\Torch\Instance" -World "D:\Torch\Instance\Saves\<World>"
```

It writes `measure-<date>.txt`: the size of every `.vx2` voxel file in the world (and the plugins' files there), and each player's join time (from the moment Torch logs the connection to the moment his plugins say hello, that is, his world has loaded). Send that file to David.
