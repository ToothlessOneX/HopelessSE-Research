# AsteroidLab (2026-11-07)
Outside-the-game analysis of how big a Space Engineers asteroid can be. Runs the GAME'S OWN code (installed
Sandbox.Game.dll, VRage.Game.dll, VRage.Math.dll) under Mono; no game launch.

    G=/path/to/Bin64 ./build.sh
    mono AsteroidLab.exe /path/to/Bin64 2,16,64,512,1024     # sizes in km

Per size: the game's MyOctreeStorage (tree height), MyCellCoord key round trip, a surface edit and a CORNER edit read
back (catches node-key collisions), reads at every LOD, saved size, managed memory; the game's MyClusterTree with the
asteroid as a static body (as voxel maps are) and as a dynamic body, plus two ships at opposite sides; the Havok grid
the game would ask for. The test shape is our own sphere (no game definitions needed).

Results 2026-11-07: run-2026-11-07.txt. Companion tool: ../ildump (IL reader for game DLLs).
