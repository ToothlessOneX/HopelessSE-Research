HOPELESS GOD'S EYE  v0.9.1
by David Mulkey (Hopeless Engineering)

An orbital camera view of your world, on any LCD or cockpit screen.
Inspired by God's Eye View (github.com/bilawalsidhu/gods-eye-view).

WHAT YOU SEE
  A circular lens with the world inside it:
  - the real ground under a camera that slowly circles its target
    (heights read from the planet itself; colours by planet type and height)
  - ships and stations drawn from their actual blocks: glass, thrusters,
    weapons, power and machinery each have their own colour
  - engineers as small figures; asteroids; planets seen from orbit,
    lit from the sun's side, with a glow of atmosphere at the edge
  - hills hide what is behind them
  Around the lens: the feed and mode, the date and clock, the target count,
  a planet sector reference and latitude/longitude, metres per pixel,
  altitude over the ground and the sun's elevation. On a wide screen, a
  CONTACTS list. On the target: corner brackets and a callout with its
  name, class, standing, speed and heading.

VISION MODES  (Mode= in Custom Data)
  normal   daylight colour (dark at night, as the real ground is)
  crt      posterized, warm, scanlines
  nvg      green phosphor night vision; shows relief by sky light at night
  flir     thermal: ironbow (black-purple-red-orange-yellow-white) or white-hot;
           thrusters run hot when a ship moves, reactors and batteries warm
  noir     high-contrast grey with a sepia tilt

HOW TO USE
  1. Add the mod to the world.
  2. Build a God's Eye HD screen (G menu, category "God's Eye"). It starts
     with God's Eye running. Or, on any LCD or cockpit screen:
     Content > Script > God's Eye View.
  The camera starts on your own ship and moves to the next contact every
  20 seconds.

HD SCREENS
  Four blocks, copies of the vanilla LCD panels (large, large wide, small,
  small wide: same model, cost and mount points) with a 2048 texture
  instead of 512. On these the screen shows the full console: subject,
  control and location panels, the contacts list with filters, and a dock
  with the vision modes. Text and ground are 4x sharper per side.

TOUCH  (no other mod needed)
  Aim at the screen and use the mouse. Your crosshair is the cursor.
  - click a button, a contact in the list, or a name tag to lock on
  - hold and drag across the lens to turn the camera
  - mouse wheel over the lens to zoom
  While you aim at a screen, your tool, weapons, toolbar wheel and camera
  zoom are switched off, and they come back the moment you look away.
  Reach is TouchRange metres from your character (third person works too).
  Plain LCD panels work at once. For any other screen (cockpits, corner
  LCDs), or if clicks land beside where you aim: press CAL in the dock, or
  set Touch=calibrate in Custom Data, then aim at each of the three crosses
  and click. Right click cancels. The result is kept for that block type on
  your machine, for every world.
  In a cockpit, hold the free-look key so the mouse moves your head.

SETTINGS (the block's Custom Data; every line is optional)
  [GodsEye]
  Mode=normal          normal, crt, nvg, flir, noir
  Palette=ironbow      FLIR colours: ironbow or whitehot
  Tilt=55              camera angle below the horizon, 20..90 (90 = straight down)
  Orbit=4              degrees per second the camera circles; 0 holds still
  Zoom=1               multiplies the camera distance
  Cycle=20             seconds per target; 0 stays on one
  CycleRange=20km      contacts farther than this from the screen are skipped
  Target=              pin the camera to a contact whose name contains this
  Resolution=auto      auto (fits the frame time), low, medium, high, or 2..32 px
  Budget=6             auto resolution aims for this many ms per frame
  Touch=on             on, off, or calibrate
  TouchRange=6         metres, 1..50
  Labels=5             name tags on the nearest other contacts
  Contacts=true        the CONTACTS list on wide screens
  Hud=true             the readouts around the lens
  Role=main            main, map (top-down, north up, wide), chase, intel (contact board)
  Show=all             all, own, friendly, hostile, neutral
  Follow=orbit         orbit, chase, fixed
  Trails=true          trails behind contacts; TrailColor=speed or relation
  Vectors=true         velocity vectors; VectorSec=30 how far ahead
  Rings=true           range rings round the target
  MiniMap=true         top-down radar in the corner
  Sort=threat          threat (hostiles first) or distance
  WeaponRings=true     your turret ranges
  Waypoints=true       your GPS markers
  Mode=sat             also: a survey satellite look
  Keys=true            number keys and arrows act on the screen under the aim
  Link=                screens with the same link name follow the same target
  Alarm=               a block or group switched on by a collision warning
                       or a near hostile; AlarmOn=both (off, collision, hostile)
  Every key, with its values: SETTINGS.md in this folder.
  (Feed, Layout PIP/split pictures and the sky camera act only in the God's
   Eye PLUGIN, which draws the live 3D picture.)

TERMINAL
  A God's Eye panel in the LCD's terminal sets the same keys (it writes
  Custom Data). Toolbar and timer actions: God's Eye next / previous / auto /
  zoom / mode / layout / replay / survey / pause / cinematic / top / oblique / low.

KEYS  (Keys=on, aim at the screen)
  1-6 vision modes, 7/8/9 top / oblique / low view, 0 auto or hold,
  left/right previous/next contact, up/down zoom. While you aim at the
  screen the number keys do not change your toolbar.

SYSTEM MAP ROUTES
  GPS makes one GPS marker per route point for you. FLY gives the route to
  the first working remote control on the screen's ship and turns its
  autopilot on (the server checks that you may use it).

MULTIPLAYER
  With this mod on the server, every player's screens also show the ships
  and stations beyond their sync distance (within 50 km).

HOLO TABLE (the Console block)
  Put God's Eye on a Console block's projection area (its table top). It
  becomes a sand table: the ground around the target, and every ship near
  it, float above the table as a 3D hologram made of blocks, built by the
  console's own projector. Ships keep their real shapes and their relation
  colours; the target is white; ships in the air have a dotted stem.
  The table top under it shows the same square from above, with names,
  a scale bar and ZOOM / PREV / AUTO / NEXT buttons.
  Custom Data: Holo=on, HoloSize=auto (or 2km), HoloCells=48, HoloRelief=2,
  HoloEvery=3 (seconds between updates), HoloBlocks=8000, HoloLift=0,
  HoloScale=auto. Role=main gives the normal screen back.
  In multiplayer the nearest player drives the hologram; everyone sees it.

BASE OR SHIP
  God's Eye knows what its screen is built on. If any grid of the screen's
  construct (rotor, piston and hinge parts included) is static, it is a BASE;
  else it is a SHIP. A ship locked by connector or landing gear to another
  grid is DOCKED. The title line says it: BASE ALPHA, SHIP KESTREL, or
  SHIP KESTREL DOCKED AT ALPHA.
  On a base:
  - Your own construct is THIS BASE / YOUR BASE / OWN BASE.
  - Something on a collision course is INCOMING (spoken "Incoming" too).
  - Static grids show MOTION STATIC, not speed, heading or top speed.
  - Routes on the system map give distance and dangers only: no fuel plan,
    no flight time, no FLY button. FLY from a key or toolbar sends GPS.
  When docked, routes use your ship's own mass, not what it is locked to.

CHAT
  /godseye        status          /godseye test   self-test
  /godseye log    every screen's state to a file and the log
  (With the God's Eye plugin loaded the plugin answers; "/godseye mod ..."
   reaches the mod.)

  A line the screen cannot read is shown in red on the screen, and in the log.

WHAT "EVERYTHING" MEANS
  The screen shows every entity the game has loaded on your machine. In
  single player and on the host that is the whole world. A multiplayer
  client only has what the server sends it (sync distance).

PERFORMANCE
  Each frame is timed. With Resolution=auto the ground cells grow when a
  frame costs more than Budget ms and shrink when it costs less; the dock
  shows the real ms, cell size, sprites and samples. The ground is sampled
  for at most 1.5 ms per frame per screen and
  sharpens over a second or two after the camera moves to a new place.
  Block shapes are read at most twice a game tick and kept for 30 seconds.
  Resolution=low halves the sprite count.

FOR BUG REPORTS
  Game log lines start with [HopelessGodsEye]:
    the credit line; "self-check 5/5 PASS"; one line per screen when it
    starts (size, font, sprites found, first-frame counts); one line when
    a screen's ground is complete (with what sampling cost); a scan
    summary and a touch summary once a minute; one line when the tool
    switch-off is confirmed (or not) on your machine; one line per
    calibration (size and skew); one line when an HD screen starts.
