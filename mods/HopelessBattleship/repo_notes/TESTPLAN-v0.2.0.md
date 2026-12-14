# Hopeless Battleship v0.2.0 - in-game test plan
Send the log lines with "[HopelessBattleship]" (%AppData%\SpaceEngineers\SpaceEngineers_*.log) and a screenshot when a test fails.

## 1. New Game list (the mod-only scenario)
1. Main menu > New Game.
   PASS: "Hopeless Battleship" is in the list, with the picture of the two boards.
2. Start it.
   PASS: you stand on the lower deck (BLUE command) of the station, looking east through the glass at the
   RED fleet zone (lit grid, letters A-J, numbers 1-10). Two LCDs in front of you show the LOBBY (screen
   facing measured from LCDPanel.mwm: screen normal = block Backward). The upper deck is RED command.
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

## 7. Real ships (v0.2.0)
1. Start a match vs computer, place, READY.
   PASS: within about 4 s both fleets appear: your ships in the BLUE zone (west, behind you), the computer's in the RED zone. Log: "arena: HB_<ship>_<side> at <cell> ... origin x,y,z (wanted x,y,z)" for all 10 ships; send these lines.
2. Look east (the RED zone).
   PASS: the RED ships are NOT drawn on your machine; your own ships (west) are.
3. Fire at a cell.
   PASS: a pole appears over the cell (white miss / red hit) and an explosion effect plays.
4. Sink a ship. PASS: that RED ship becomes visible and its lights are off.
5. Win, then PLAY AGAIN. PASS: the old ships and poles are removed; the new fleets appear at READY.
6. Fly to a ship: check the shape (carrier deck and island, battleship gun turrets). Tell Claude what looks wrong.
7. /bs status: send the arena counters line. Note the frame time while the carrier spawns (it has 17,000 blocks).
