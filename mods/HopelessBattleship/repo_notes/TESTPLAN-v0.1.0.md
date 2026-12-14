# Hopeless Battleship v0.1.0 - in-game test plan
Send the log lines with "[HopelessBattleship]" (%AppData%\SpaceEngineers\SpaceEngineers_*.log) and a screenshot when a test fails.

## 1. New Game list (the mod-only scenario)
1. Main menu > New Game.
   PASS: "Hopeless Battleship" is in the list, with the picture of the two boards.
2. Start it.
   PASS: a space world with no planets and no asteroids; a small station "Battleship Control Room" about 11 m behind you (turn around); two LCDs show HOPELESS BATTLESHIP LOBBY.
   If an LCD shows its back side, fly around it and tell Claude (the panel facing is not measured yet).
3. Log: "Hopeless Battleship v0.1.0 ... loaded (server)".

## 2. Touch
1. Aim at the left LCD from 2-8 m. PASS: a white dot under the crosshair. Hold a welder: it does not weld while you aim at the LCD.
2. Tap JOIN BLUE, then COMPUTER twice (NORMAL), then START.
   PASS: both LCDs go to PLACE YOUR FLEET.

## 3. Placement
1. Tap CARRIER, tap A1. PASS: carrier along row 1. BATTLESHIP is selected next.
2. Tap ROTATE, aim at B3: green ghost going down. Tap. PASS: placed down.
3. Aim where a ship does not fit. PASS: red ghost; a tap says "does not fit there".
4. RANDOM, then READY. PASS: battle starts; left LCD MY FLEET, right LCD TARGET GRID.

## 4. Battle
1. Right LCD: "YOUR TURN". Tap a cell. PASS: white dot (miss) or red dot (hit); 2 s later the computer fires (MY FLEET shows its shot).
2. Play to the end. PASS: "BLUE WINS / YOU WIN" (or COMPUTER WINS); PLAY AGAIN starts placement again.
3. Save and quit in the middle of a battle, load again. PASS: same shots, same turn.

## 5. Two players (with Roman or a friend)
1. Friend joins your game: he gets the mod automatically. He taps JOIN RED; you JOIN BLUE; START.
2. PASS: each sees only his own ships; he cannot fire on your turn ("Not your turn").
3. /bs status on both machines: send the lines to Claude.

## 6. Any world
Add the mod to another world, place two LCD panels, set the app "Battleship Board", name one "... [Target]". PASS: same game.
