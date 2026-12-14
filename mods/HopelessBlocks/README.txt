HOPELESSBLOCKS 0.1.0
A block game inside VRage. Not a Space Engineers mod that adds blocks - a
different game, with Space Engineers wearing the engine as a coat.

WHAT IT DOES WHEN A WORLD LOADS
  1. Resolves its block palette to the engine's voxel material bytes.
  2. Registers ITS OWN gravity: flat, constant, 9.81 m/s2 straight down,
     through MyAPIGateway.GravityProviderSystem.AddNaturalModAPI. Not a
     gravity generator - the engine files it in the same collection planet
     gravity lives in, so it is natural gravity as far as the game is concerned.
  3. Registers ITS OWN breathable air, the same way, so there is no helmet and
     no suit drain with no planet in the save.
  4. Creates one voxel map, 16384 m cube, 1 m voxels, min corner at
     (-8192, -64, -8192) so that WORLD Y IS MINECRAFT Y: stand on the plain and
     the readout says 64.
  5. Streams chunks around the players, 16 x 16 columns, Minecraft's own layer
     stack: bedrock at -64, deepslate to -1, stone to 57, dirt to 62, grass at
     63, air above.

THERE IS NO PLANET, AND THAT IS NOT A COMPROMISE
MyPlanet.set_Storage does a castclass to MyPlanetStorageProvider and every
IMyStorageDataProvider member on that class is final virtual, so a planet can
never be given terrain of our own - not from a mod, not from a plugin. A flat
world is also something a planet cannot be. So the world is ours, and so are
the two things a planet would have provided.

COMMANDS
  /hb            status: world, chunk counts, gravity, air, palette
  /hb selftest   runs the in-game probes and prints the result
  /hb where      your coordinates, your chunk, and the block under your feet

HOW TO TRY IT
  Create a NEW world - empty world is fine, it does not matter what you pick,
  because this mod builds its own. Enable HopelessBlocks. Load. Wait a few
  seconds for the first chunks, then /hb selftest.
  USE A SAVE YOU ARE WILLING TO LOSE. This is a beta and the state format will
  change without migrations.

WHAT THIS BUILD PROVES, AND WHAT IT DOES NOT
  Proven here, by the suite:    the generator, the chunk maths, the queue, the
                                coordinate conversions, the palette, and that
                                every gate can actually fail.
  Proven here, by the compiler: the mod compiles against the engine's own
                                assemblies, and references nothing the script
                                whitelist prohibits.
  NOT PROVEN - needs the game:  that a 1 m voxel written with binary content
                                comes out of the mesher as a CUBE. That is the
                                whole point and it cannot be tested from
                                outside. The selftest probe checks the voxel
                                reads back completely full rather than partial,
                                which is the necessary condition; whether it
                                LOOKS like Minecraft is your eye, not a test.
  NOT PROVEN - needs the game:  that mod gravity makes a character walk rather
                                than drift. The probe asks the engine what
                                gravity it thinks is at spawn and compares, so
                                a failure there is caught - but the character
                                code is in a whitelist-prohibited namespace and
                                cannot be inspected from a mod either way.

STATED LIMITS
  World span      +/- 8192 blocks. Minecraft's border is +/- 29,999,984. This
                  is a chosen number, not an engine wall: the octree lod field
                  is 4 bits (MyCellCoord packs lod << 60) so the ceiling is
                  2^19 voxels, +/- 262,144 - 32 times larger if it is wanted.
  Block types     255, ever. A block is a voxel material and material 255 is
                  the engine's null sentinel. Minecraft has more blocks than
                  that, so blocks past the ceiling have to be something else.
  Block faces     A voxel material textures top-vs-sides at best, never six
                  faces independently, so a directional block - a furnace
                  front - cannot be a voxel.
  Gravity         9.81 m/s2, the engine's own G, not Minecraft's ~32. The
                  character's walk and jump are tuned to 9.81, so matching
                  Minecraft's number would break the thing it was meant to
                  make faithful. Recorded rather than quietly split.
  Distant terrain Stored voxels are downsampled by the engine, so the cubes go
                  smooth with distance. Stable and seamless, just not blocky
                  far away. A procedural cube field would flicker instead -
                  that is why the cubes are written and stored.
  Art             None is shipped. Every texture is a path into the base game's
                  own Content, which is also why this mod has no dependencies
                  and never will.
  Drops           MinedOre is a placeholder: one ore per material, where
                  Minecraft's drops vary by block and by tool. The real drop
                  table has to be ours.

THE GATES
  test/suite.sh runs all six:
    1 pure suite      458 checks, the game's logic with no engine in the room
    2 break test      24 mutations, every one caught - proof the suite can fail
    3 real compile    semantic compile against Bin64. mcs --parse is a syntax
                      check and is never used alone: it has accepted
                      non-existent members on this project before.
    4 whitelist gate  every referenced type against the allow list decoded out
                      of SpaceEngineers.Game.dll. A green desktop build proves
                      syntax, never permission.
    5 block palette   the .sbc parses, its subtypes match Blocks.cs, every
                      texture is a base-game .dds, BareVariant and
                      DamagedMaterial name materials that exist
    6 ascii           nothing non-ASCII in a shipped file

SOURCE
  Data/VoxelMaterials_HopelessBlocks.sbc    the block palette
  Data/Scripts/HopelessBlocks/
    Blocks.cs     PURE  block ids, names, subtypes, binary content
    World.cs      PURE  the world's shape, gravity and air as functions
    Chunks.cs     PURE  chunk maths and the generation queue
    FlatGen.cs    PURE  the generator: position in, block out
    Bridge.cs           THE ONLY FILE THAT TOUCHES KEEN'S API
    Session.cs          takes over on world load, streams chunks, persists
    SelfTest.cs         the in-game probes, one per public Bridge method
    Log.cs              the log
