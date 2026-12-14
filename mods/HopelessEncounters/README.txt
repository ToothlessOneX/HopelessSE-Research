HOPELESS ENCOUNTERS
==============================================================================
v0.51.1  -  PUBLIC BETA

  This mod is not finished. It works, it tests itself on load, and it will
  change. Play it on a save you would not mind losing, and tell me what
  breaks - that is the whole reason it is published in this state.

  Discord:  https://discord.gg/e6dnBMQmpR
  Bug reports, questions, and what is being worked on next.
  The Steam workshop comments are closed - everything goes here.
  Bring /hope selftest, what you were doing, and your game log.


WHAT IT IS
------------------------------------------------------------------------------

A frontier that is doing something whether or not you are watching. Ships
pass overhead. Stations have prices with reasons behind them. There is a
currency you mine, four factions who keep separate opinions of you, and a
police force with a threshold you can cross.

Concretely:

  75 encounter rules       convoys, patrols, derelicts, colonies, pirate
                           camps, warden interceptors, fleet actions
  12 airborne rules        freight, survey drones, patrols, smugglers and
                           raiders flying overhead on held altitudes
  4 ground rules           rovers on real wheels: convoys, warden patrols,
                           ore crawlers, syndicate runners
  10 staffed rules         walking NPCs who count as witnesses
  89 priced goods          every price derived from the game's own refinery
                           yields and assembler recipes
  4 NPC factions           three of them at war with the fourth
  1 currency               mined, capped, halving, hash-chained ledger
  86 chat commands         59 open to every player, 27 admin

No other mod is required. Every prefab it spawns is a vanilla one, and all
149 of them were checked against the game's own content before release.


INSTALL
------------------------------------------------------------------------------

FROM THE WORKSHOP
    Subscribe, then tick it in the world's mod list. Nothing else.

BY HAND
    Copy the HopelessEncounters folder - the one containing this file - to:

        %AppData%\SpaceEngineers\Mods\

    The layout must be exactly:

        Mods\HopelessEncounters\modinfo.sbmi
        Mods\HopelessEncounters\metadata.mod
        Mods\HopelessEncounters\thumb.jpg
        Mods\HopelessEncounters\Data\HopelessEncounters.sbc
        Mods\HopelessEncounters\Data\Scripts\HopelessEnc\*.cs

    NOT Mods\HopelessEncounters\HopelessEncounters\Data\... - double nesting
    produces MOD_CRITICAL_ERROR in MyDefinitionManager.LoadDefinitions.

    There must be exactly 33 .cs files:

        Aero.cs            Animation.cs       Behaviour.cs
        BridgeTypes.cs     Catalogue.cs       Command.cs
        Crime.cs           Economy.cs         EncounterConfig.cs
        EncounterDirector.cs
        Fleet.cs
        FleetPanel.cs
        Flight.cs          GameBridge.cs      Goap.cs
        Grammar.cs
        GridBrain.cs
        HopelessEncountersRelay.cs
        HudModel.cs        Ledger.cs          Manual.cs
        MesImport.cs       Navigation.cs      NetProtocol.cs
        NpcGun.cs          Panels.cs          Personnel.cs
        Provision.cs       Salvage.cs         Scheduler.cs
        SendOff.cs         ShopPanel.cs       Sign.cs

        Aero.cs            Animation.cs       Behaviour.cs
        BridgeTypes.cs     Catalogue.cs       Command.cs
        CreditBridge.cs    Crime.cs           Economy.cs
        EncounterConfig.cs
        EncounterDirector.cs
        Fleet.cs           FleetPanel.cs      Flight.cs
        GameBridge.cs      Goap.cs            Grammar.cs
        GridBrain.cs
        HopelessEncountersRelay.cs
        HudModel.cs        JobBoard.cs        Ledger.cs
        Manual.cs          MesImport.cs       Navigation.cs
        NetProtocol.cs     NpcGun.cs          Panels.cs
        Personnel.cs       Provision.cs       Salvage.cs
        Scheduler.cs       SendOff.cs         ShopPanel.cs
        Sign.cs

    That list is derived from the shipped folder by DocCheck rather than
    typed, because it had gone eight files stale before anybody noticed -
    which is the same rot the "any other .cs is a leftover" warning below
    was written to prevent, turned back on the warning itself.

    Goap.cs plans what people do next; Grammar.cs names places and
    supplies what they say. Both shipped complete but UNWIRED in v0.38.0
    and were connected in v0.39.0 - see the manual. Aero.cs is the
    separate flight model used when Aerodynamic Physics is in the save,
    and is inert on every world that does not have it. Manual.cs is the
    in-game manual: words only, drawn client-side, no game types at all.

    Any other .cs in that folder is a stale copy from an older version and
    will not compile. Delete the target folder before copying rather than
    copying over the top - a leftover file kills the whole mod, and the
    error message will not tell you which one.

REQUIRED: Experimental mode, in game options. Scripted mods do not run
without it. This is a game setting, not a mod setting.


WORLD SETTINGS
------------------------------------------------------------------------------

Set these when you CREATE the world. Most can be changed afterwards, but
the trash-removal one below has already deleted things by the time you
notice, so it is worth getting right first.

THE ONE THAT WILL ACTUALLY BITE YOU: TRASH REMOVAL.

    Look at the auto-removal options under Advanced. If "remove grids with
    no owner" - or whatever your build calls it - is on, it will quietly
    eat a large part of this mod's content.

    20 of the 75 rules spawn UNOWNED grids, and 14 of those never expire:
    every ruin, wreck, derelict, crashed convoy, stranded rover and frozen
    colony ship. PlanetaryRuin, CrashedConvoy, AnomalousWreck,
    ColonyFarmstead, SpaceWreck, StrandedRover, the whole Expedition chain.
    They are unowned on purpose - a derelict with an owner is not derelict -
    and that is exactly the signature trash removal hunts for.

    The mod is NOT told when this happens. A landmark you walked past
    yesterday is simply gone, with no line in the log explaining it, and it
    looks like a mod bug. It is not.

    The other 55 rules are faction-owned and safe.

THE VANILLA SYSTEMS THIS ONE OVERLAPS.

    Setting          Suggested      Why
    ---------------  -------------  --------------------------------------
    Economy          OFF at first   see below - this is the big one
    Cargo Ships      OFF at first   the mod draws on 20 of the same hulls
    Encounters       OFF at first   28 RandomEncounters and 27
                                    PlanetaryEncounters prefabs are shared
    Unknown Signals  ON             the one vanilla content folder this mod
                                    never touches. No overlap at all.
    Wolves           your call      no interaction, though they will chew
    Spiders          your call      on ground stations and downed aircraft
    In-game scripts  ON             only needed for the optional LCD
                                    scripts in IngameScripts\
    Drones           your call      vanilla pirate antennas spawn drone
                                    waves off SPRT grids, and this mod puts
                                    up to 30 SPRT-owned rules in the world.
                                    Not a problem, just expect company.

    None of the OFF suggestions are requirements. They are there so that
    while you are working out whether THIS mod is behaving, every freighter
    overhead and every wreck on the ground is unambiguously one of its.
    Turn them back on whenever you want a busier world - this mod only ever
    tracks grids it spawned itself, so nothing breaks. Expect roughly double
    the traffic, and for the four budgets to matter less, since they only
    govern this mod's share of it.

ECONOMY, IN PARTICULAR.

    With the vanilla economy on, this mod will find and ADOPT other
    people's stations. StockAllStores defaults to true, which means it
    scans 30 km around each player for any store block it did not spawn -
    vanilla economy stations included - registers them, and restocks them
    with this mod's goods at this mod's prices.

    IT WILL NOT TOUCH A GRID YOU OWN. That check was missing before
    v0.37.0, and its absence meant a store block on your own base could be
    adopted as an NPC station and stripped of every offer you had set up.
    Adoption now skips anything a player owns, and on a station it did not
    spawn it adds to the block's CustomData rather than overwriting it and
    leaves LCDs alone unless they are named [HOPE].

    That is deliberate, and it competes with the game's own restocker on
    those same blocks. As a feature it is reasonable: it folds the whole
    world into one economy. While you are testing, it makes the question
    "is my economy working?" impossible to answer, because you cannot tell
    whose station you are standing in.

    Every adopted station gets the SAME profile - DefaultStoreProfile,
    "TradeOutpost" - regardless of what kind of station it actually is.

    To keep the vanilla economy AND leave it alone, set this in the config
    rather than turning the game setting off:

        <StockAllStores>false</StockAllStores>


FIRST RUN
------------------------------------------------------------------------------

Load a world with this mod ticked, then look in:

    %AppData%\SpaceEngineers\SpaceEngineers.log

Search for [HopelessEnc]. Before you type anything you want to see:

    [HopelessEnc] Info: Bridge initialized. Context=Singleplayer
    [HopelessEnc] Info: SelfTest: 84/84 passed.

The first line means the scripts compiled. The second means every game API
this mod uses answered. If the MOD_CRITICAL_ERROR popup is gone but the
first line is missing, the scripts still are not compiling.

Then, in chat:

    /hope manual        the whole mod, on a screen, sixteen short pages
    /hope hopecoin      the currency, start to finish, in order
    /hope help          all 86 commands
    /hope status        what the scheduler is doing right now

/hope manual is the one to give a player who has not read anything. It
opens a full-screen window rather than filling chat, it is organised by
what somebody is trying to DO rather than by subsystem, and it is drawn
client-side from static text - so it still works when the server side of
this mod is the thing that is broken. Typing a command name instead of a
page name opens whichever page explains that command.

NOTHING WILL SPAWN FOR THE FIRST MINUTE. That is deliberate. A procedural
world generator places planets during or shortly after session start, and
this mod surveys the planets once and then sites stations against that
survey. A survey taken too early does not merely miss a planet - it decides
where everything goes for the life of the world. So it waits 60 seconds,
takes two surveys that agree, and only then starts. /hope status says so
while it is holding.


THE FIRST TWENTY MINUTES
------------------------------------------------------------------------------

  1.  /hope hopecoin       read it. It is written for exactly this moment.
  2.  Build or find a grid with a reactor. /hope rig registers it, and its
      real power draw starts earning you a share of each issuance.
  3.  /hope balance        you start with 25 coins.
  4.  /hope market         where the stations are and what they pay.
  5.  Fly to one, stand inside it, /hope sell Ore/Iron 500.
  6.  Look up occasionally. Something should go over.

If nothing has spawned after ten minutes, /hope status and /hope traffic
both explain themselves in plain words - which budget is full, which rule
is on cooldown, whether a rule has nowhere to put anything.


COMMANDS
------------------------------------------------------------------------------

/hope help lists all of them with usage. The ones worth knowing first:

  EVERYONE
    /hope hopecoin              how to start earning, step by step
    /hope balance               what you are holding
    /hope market                stations, stock and prices, with ranges
    /hope buy <item> <qty>      buy from the station you are standing in
    /hope sell <item> <qty>     sell to it
    /hope rig                   register this grid as a mining rig
    /hope ledger [n]            the last n transactions, verified
    /hope record                your rap sheet, hot goods and standing
    /hope jobs                  honest work on offer
    /hope shop                  open this grid as a shop
    /hope send <player> <n>     pay another player

  ADMIN
    /hope selftest              probe every game API this mod uses
    /hope status                scheduler, budgets, rule cooldowns
    /hope traffic               what is in the air, and how high
    /hope spawn <rule>          force a rule, ignoring all gating
    /hope tick                  run a scheduler tick now
    /hope clear                 remove every active encounter
    /hope reload                reload the config from world storage
    /hope config                where the config file is

MANUAL.txt documents every one of them, and every system behind them.


CONFIGURATION
------------------------------------------------------------------------------

    Saves\<world>\Storage\HopelessEncounters_HopelessEnc\
        HopelessEncounters.xml

Written on first load, read on every load after. Every rule, prefab, price,
altitude, faction, cooldown and budget is in there and editable. /hope
config prints the path.

A config from an older version migrates forward automatically and writes a
warning saying what it changed and why. It never silently overwrites a
number you chose yourself - the migrations only move values still sitting
on their old defaults.

To start over: delete the file. It regenerates.


IF SOMETHING IS WRONG
------------------------------------------------------------------------------

Run /hope selftest and paste the output. That turns "it does not work" into
a fix, because the probe names the exact API and the exact exception.

Common answers, in the order people hit them:

  Nothing spawns at all
      Experimental mode is off, or you are inside the 60-second startup
      hold. /hope status distinguishes the two.

  Nothing spawns on a planet
      The mod holds planetary stations until it is sure the planets have
      finished generating. /hope planets shows the survey; /hope planets
      refresh forces a new one.

  A station is buried or floating
      Report it with the log line. Placement measures where a hull actually
      landed and lifts it clear, and it says in the log when it could not.

  Aircraft fall out of the sky when I disable the mod
      Correct, and by design. Airborne encounters are held up by this mod
      re-applying their velocity. Nothing else is holding them.

  My old world got new rules I did not ask for
      A migration added them. Every one is named in a warning at load.
      Delete them from the XML if you do not want them.

  A wreck or ruin I found yesterday has vanished
      Almost certainly the game's trash removal, not this mod. 20 rules
      spawn unowned grids on purpose and 14 of those are permanent, which
      is exactly what "remove grids with no owner" is looking for. See
      WORLD SETTINGS above. The mod is not told when this happens, so
      there will be nothing in the log.


WHAT IS IN THIS FOLDER
------------------------------------------------------------------------------

  THE MOD ITSELF - this is all the game reads
    modinfo.sbmi        workshop id
    metadata.mod        version
    thumb.jpg           workshop thumbnail
    Data\               the .sbc definitions and the twenty-one .cs files
      HopelessBots.sbc      this mod's eight bot agents
      HopelessBehaviors.sbc their four behaviour trees
    Tools\              btverify.py - checks behaviour trees against your
                        own installed copy of the game. Not needed to play;
                        included because other modders can use it.

  DOCUMENTATION
    README.txt          this file - install, first run, troubleshooting
    MANUAL.txt          every system and every command, in depth
    TESTING.txt         how to verify a build actually works
    SCENARIOS.txt       every rule, every story flag, and what unlocks what
    PREFABS.txt         all 705 vanilla prefab names, and which this uses
    SPAWNGROUPS.txt     all vanilla spawn group names
    API_REFERENCE.txt   the game API surface, and why it is one file

  OPTIONAL
    IngameScripts\      two programmable-block LCD scripts, and how to
                        install them. Not required; the mod works without.

  NOT PART OF THE MOD - development and publishing material. Safe to
  delete, and none of it is read by the game.
    Workshop\           the store page images
    WORKSHOP_DESCRIPTION.bbcode.txt   the store page text
    MES_PACK_RULES.xml  a Modular Encounters compatibility experiment
    ilscan.py           the tool that extracts API signatures from the DLLs

SCENARIOS.txt, PREFABS.txt, SPAWNGROUPS.txt and API_REFERENCE.txt are all
GENERATED - from the shipped config and from the game's own content, rather
than written by hand - so they cannot drift out of date the way the ones
they replace did.


BETA: WHAT HAS AND HAS NOT BEEN TESTED
------------------------------------------------------------------------------

Tested, in a running game:
    encounter spawning, station placement, station trading, the startup
    survey, faction creation, faction wars, the self test, the config
    migration path.

Tested only by harness, not yet by a long human play session:
    the crime and reputation loop end to end, faction membership invites
    on mod-created factions, base-container trading through sorters,
    airborne traffic over a full session, and the hulls the flight rules
    were repointed at in v0.37.0 - their thrust is measured from the
    game's own definitions, but nobody has yet watched one fly for an
    hour.

The 35 automated harnesses in the development tree cover the pure logic -
scheduler, economy, ledger, crime, pricing, migration, placement
arithmetic, traffic. They all pass. They cannot tell you whether it is fun,
or whether a warden actually turns up when you rob a freighter. That is
what this beta is for.
