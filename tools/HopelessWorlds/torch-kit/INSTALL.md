# Hopeless Water 0.10.0 and Hopeless Hydro 0.18.0 — Torch server test

By David Mulkey (Hopeless Engineering). Built 29 October 2026, updated 31 October 2026. This is a test build.

The server and every player must run **the same build** of both plugins. The plugins add their own voxel ice materials. A player without the plugins, or with a different build, gets different material numbers than the server and sees wrong ground.

## Part 1. The server (Torch)

1. Stop Torch.
2. Make a copy of the world folder. Use the copy for the test.
3. Put the two zips in the `Plugins` folder of Torch. Do not unzip them.
   - `HopelessWater-Torch-0.10.0.zip`
   - `HopelessHydro-Torch-0.18.0.zip`
4. Open `torch.cfg` (in the Torch folder) in a text editor. Find `<Plugins>`. Add these two lines in it:

   ```xml
   <guid>ab746b8a-19a7-486b-b353-5e3bf0940c9a</guid>
   <guid>3243a20d-4c03-45ef-828c-7b7fb86aef81</guid>
   ```

   Torch loads only the zips that are on this list. If `<Plugins>` is empty or `<Plugins />`, Torch adds them on its first start, and you can skip this step.
5. Start Torch and load the world.
6. Look in the Torch log for these lines:
   - `Loading plugin 'Hopeless Water' (v0.10.0)`
   - `Loading plugin 'Hopeless Hydro' (v0.18.0)`

   A warning that a plugin "does not have any releases on torchapi.com" is normal. These plugins are not on torchapi.com.
7. Each plugin writes its own log in the instance folder:
   - `<Instance>\HopelessWater\HopelessWater.log`
   - `<Instance>\HopelessHydro\HopelessHydro.log`

   Each log must contain `started on the dedicated server (Torch)` and `added to the game's user assemblies`.

**After the test**, send David these files: the two plugin logs, the `.previous.log` files next to them, and the Torch log.

## Part 2. Each player (Pulsar)

1. Close Space Engineers.
2. Put `HopelessWater.dll` and `HopelessHydro.dll` from the `players` folder in your Pulsar local plugins, in place of any older copy. Keep a copy of your old files.
3. In Pulsar, turn on both plugins. Start the game and join the server.

## What to test

1. **Ships float.** Put a ship on the sea and on a lake. It must float the same for all players.
2. **Ice holds and breaks.** Walk on a frozen lake. Drive a heavy vehicle onto thin ice (near a spring or a gas hole). The ice must break at the same place for all players.
3. **Holes.** A hole that one player breaks must be open for the other players, and it must freeze over again with time.
4. **Frozen in.** A ship that is still in a lake when the lake freezes becomes static (a station). When the ice melts, it becomes a ship again. If a player converts it back to a ship, the plugin leaves it alone until the ice melts. One year is 96 real hours, so this needs a lake that freezes soon (high latitude, in winter).
5. **Late join.** A player who joins later must see the same holes and the same season.

## What changed on 31 October 2026 (Revale's playtest gap list)

- **Version check.** On join, each player's plugins send their version, build and voxel material table to the server. The server logs every player (`net: player <id> joined with ...`). If the builds or the tables differ, the player gets a chat line that names both builds, and both logs get a `WARNING` line.
- **Late join, river ice.** A player who joins late gets the river ice holes that the server still remembers, at the server's stage of refreezing (lake holes already worked).
- **Hydro's water is in the world folder.** `HopelessHydro.hydro` is now written in the save folder. A copy of the world keeps its rivers. A world saved by an older build is read from the old place once and copied into the save folder.
- **Pocket lakes on the server.** The server builds the remembered lakes (`/water fill`) too, so ships float and players swim in them on the server. The server sends the lake list and the ocean settings to every player.
- **Chat commands.** World-changing `/water` and `/hydro` commands from a player go to the server. The server runs them only for an **Admin** or **Owner** (Keen's promote level), keeps the result in the world, and sends the new state to all players (for `/hydro`, every player's plugin runs the same command at the same aim point). Other players get a refusal. Reading commands stay on each player's plugin.
- **One river region.** The server logs a `WARNING single region` line when a player is outside the one simulated river region.
- **Tester kit.** `TESTER-CARD.md`, `measure.ps1` and `SHA256SUMS` come with the zips.

## Known limits of this test build

- In multiplayer, ships and swimmers float at the calm water level. The waves are still drawn, but ships do not rise and fall with them. Each machine makes the waves from a tile centred on its own player, so two machines do not have the same crests yet. The calm level is the same on every machine, so your own ship does not jump. Single player does not change.
- Hydro's river region on the server follows only the first player. Rivers near other players are not simulated on the server (the server log now says so). Stay on one coast.
- Hydro's rivers run on every machine. A server-run `/hydro` command is run again by each player's plugin at the same aim point; if a player's own region does not hold that point, his plugin answers with an error in his log and his water differs.
- Nobody has run this on a real Torch server yet. The checks were done offline: Torch's own way of loading a plugin, copied from the Torch source, with and without SharpDX on the server; the messages, the late-join ice, the save-folder file and the command rules by their own tests (Hydro `test/TorchCheck`, Water `test/NetCheck`).
