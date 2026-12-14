HOPECOIN LCD SCRIPTS - OPTIONAL
==============================================================================

Two programmable-block scripts. Neither is required; the mod works fully
without them. They exist so a base can show its books on a wall instead of
in chat.

    HopecoinBookkeeper.cs      wallet, rigs, cargo and ledger screens
    HopecoinStoreTerminal.cs   a browsable store board with a selection bar

HOW TO INSTALL ONE
------------------------------------------------------------------------------

Space Engineers cannot install a programmable-block script from a mod. You
have to paste it in yourself, once:

  1.  Place a programmable block.
  2.  Open it, Edit, and paste the whole contents of the .cs file.
  3.  Remember and exit. It should say "Assembly compiled" with no errors.

WHICH SCREEN YOU GET IS SET BY THE BLOCK'S NAME
------------------------------------------------------------------------------

The Bookkeeper draws a different screen depending on the tag in an LCD's
name, so one script can drive a whole wall:

    [HOPE]           BOOKS    the overview
    [HOPE:WALLET]    WALLET   your balance and recent movement
    [HOPE:RIG]       RIGS     each rig, its power and its share
    [HOPE:CARGO]     HOLD     what is in the tagged containers
    [HOPE:LEDGER]    LEDGER   the last transactions and chain state

Rename an LCD to include one of those and it will be claimed on the next
run. An LCD with no tag is left alone.

A NOTE ON THE STYLING
------------------------------------------------------------------------------

Both scripts draw with sprites rather than text, so the screens have panels,
meters and a header rather than a wall of monospace. Both fall back to plain
WriteText inside a try/catch if the sprite path fails, so a game update that
breaks sprite drawing costs you the styling and not the readout.

BETA: these have been compiled and their rendering exercised, but they have
had less time in a running world than the mod itself. If a screen is blank,
check the block's name for the tag first, then the programmable block for a
compile error.
