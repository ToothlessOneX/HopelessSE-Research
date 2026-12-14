Hopeless Inventory by David Mulkey (Hopeless Engineering)
Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.

BLOCK
"Inventory Manager" (large and small grid), a rugged laptop. Build one on a base or ship. Every feature is ON.
One manager works per construct; a second one shows STANDBY. Settings: the block's terminal (K menu) or its
Custom Data (written the first time it runs). Every move uses the game's own conveyor check.

NAME TAGS (put them in block names)
  Cargo:      [Ore] [Ice] [Ingot] [Component] [Tool] [Ammo] [Bottle] [Misc] [Gravel]  - sorting targets
              [Lock]      - never touched           [Locker]  - player locker      [Pickup]  - request drop box
  Connectors: [Eject]     - gravel and trash out    [NoUnload] - do not unload ships docked here
              [Miner] etc - a ship profile (see PROFILES)
  Assembler:  [Disassemble] - takes surplus apart   [NoAuto]  - left alone (also refineries, reactors,
                                                                generators, tanks, guns, projectors)
  Screens:    [Inventory] - shows the pages; add STOCK, QUOTAS, PRODUCTION, LEDGER, PLAN, GRAPH, BASES or
              STATS to the name to keep one page;
              [Inventory:2] = surface 2 of a cockpit or programmable block
  Lights and sound blocks: [Alert]

WHAT IT DOES
- SORT items into tagged boxes; BALANCE boxes with the same tag to equal fill.
- QUOTAS: [Quotas] in Custom Data (SteelPlate=1000). Assemblers are queued only for what the ingots can make;
  "WAITING ... needs ..." shows the shortage. Motor=50! = urgent: first, and at the front of the queue.
- BUILD LIST: parts that working projectors still need count as quotas. PLAN page: parts, ingots and ore to mine.
- REFINERIES fed with the ore you have the least ingots of (or [OrePriority]).
- REACTORS, O2/H2 GENERATORS (ice), GUNS (ammo) kept filled. Bottles refilled (the mod switches on
  "auto-refill" on the generator or tank it uses). ICE SAVER: generators off when the tanks are full.
- DOCKED SHIPS (connector, yours or your faction's): ore, ice and gravel unloaded. Restocked from a [Load] list
  in any ship block's Custom Data (SteelPlate=200), a ship profile, or the parts its own projector needs.
- PROFILES: [Profile:Miner] in the manager's Custom Data; a base connector named "Dock [Miner]".
- LOCKER: a box named [Locker] with a [Locker] list (and [Locker:YourName]) in its Custom Data is kept stocked;
  stand within 4 m and your own inventory is topped up.
- REQUEST: chat "/hinv get 50 steel plate" - to the nearest [Pickup] box, or to you at a [Locker].
- DISASSEMBLY: only with [Max] lines (SteelPlate=20000) and an assembler named [Disassemble].
- TRASH: a [Trash] list in Custom Data goes out through [Eject] connectors. GRAVEL too when cargo is nearly full.
- POWER GUARD: batteries below 15 %: refineries and assemblers off until 30 % (not [NoAuto] blocks).
- LEDGER: every move and order, IN / OUT per hour, how long stock lasts; saved with the world.
- ALERTS: cargo full, uranium low, empty reactor, gas low, quota waiting, conveyor cut, power low, life support.
  On the screens, on [Alert] lights and sound blocks, and as a notice and chat line for you.
- LIFE SUPPORT: medical rooms and survival kits checked for power and oxygen.
- CONVEYORS: blocks cut off from the main conveyor network are listed (PLAN page).
- BASES: your other bases with a manager in two-way antenna range or laser-linked.

SCREENS (the manager's own screen is a touch screen: aim and left-click)
  INVENTORY / QUOTAS (- and + per item) / PRODUCTION / LEDGER / PLAN / GRAPH (< >) / BASES / STATS

CHAT
  /hinv                 status of every manager            /hinv find <item>    where it is (outlined, GPS)
  /hinv get <n> <item>  item request                       /hinv conveyors      outline cut-off blocks
  /hinv report          made / mined / used per hour       /hinv ledger         last 10 events
  /hinv export          the ledger as a CSV file in the world's Storage folder

No other mod is needed. Works in single player and multiplayer (the server does the work).
