// HopelessBlocks - SelfTest.cs
//
// THE IN-GAME PROBES. One per public Bridge method, which is the standing rule:
// a seam nobody probes is a seam that breaks on somebody else's machine, and the
// pure suite cannot see the engine at all.
//
// These probes do what the pure suite cannot: they ask the ENGINE what it thinks,
// and compare. The gravity probe is the important one - World.GravityAt returning
// the right vector proves nothing about whether the engine is asking us for it.

using System;
using System.Collections.Generic;
using System.Text;
using VRageMath;

namespace HopelessBlocks
{
    public static class SelfTest
    {
        private static int s_pass, s_fail;
        private static readonly List<string> s_failures = new List<string>();

        private static void Check(bool ok, string what)
        {
            if (ok) s_pass++;
            else { s_fail++; s_failures.Add(what); Log.Line("  PROBE FAIL  " + what); }
        }

        public static void Run()
        {
            s_pass = 0; s_fail = 0; s_failures.Clear();
            Log.Line("selftest begin");

            ProbePalette();
            ProbeWorld();
            ProbeChunkWrite();
            ProbeGravity();
            ProbeAir();
            ProbePlayers();

            string head = s_fail == 0
                ? ("selftest PASS " + s_pass + "/" + s_pass)
                : ("selftest FAIL " + s_pass + " passed, " + s_fail + " failed");
            Log.Line(head);
            Bridge.Say(head);
            for (int i = 0; i < s_failures.Count && i < 6; i++) Bridge.Say("  " + s_failures[i]);
            if (s_failures.Count > 6) Bridge.Say("  ... and " + (s_failures.Count - 6) + " more, see " + Log.FileName);
        }

        // Bridge.ResolveMaterials / Bridge.TryMaterial
        private static void ProbePalette()
        {
            Check(Bridge.MaterialsResolved == Blocks.Count - 1,
                  "every block but air resolved to a material byte ("
                  + Bridge.MaterialsResolved + "/" + (Blocks.Count - 1) + ")");

            byte air;
            Check(Bridge.TryMaterial(BlockId.Air, out air) && air == Blocks.NullMaterial,
                  "air maps to the null material");

            // Distinct bytes, or two blocks are the same block.
            Dictionary<byte, BlockId> seen = new Dictionary<byte, BlockId>();
            bool distinct = true;
            for (int i = 0; i < Blocks.Count; i++)
            {
                BlockId id = (BlockId)i;
                if (Blocks.IsAir(id)) continue;
                byte m;
                if (!Bridge.TryMaterial(id, out m)) continue;
                if (seen.ContainsKey(m)) distinct = false;
                else seen[m] = id;
            }
            Check(distinct, "no two blocks share a material byte");
        }

        // Bridge.EnsureWorld / Bridge.FindWorld / Bridge.MinCorner
        private static void ProbeWorld()
        {
            Check(Bridge.WorldReady, "the world voxel map exists");
            if (!Bridge.WorldReady) return;

            Check(Bridge.FindWorld() != null, "the world can be found again by storage name");

            Vector3I size = Bridge.WorldMap.Storage.Size;
            Check(size.X == World.StorageSize && size.Y == World.StorageSize && size.Z == World.StorageSize,
                  "storage is " + World.StorageSize + " cubed (got " + size + ")");

            // The min corner the engine ended up with has to be the one World.cs
            // assumes, or every coordinate conversion in the mod is off.
            Vector3D want = Bridge.MinCorner();
            Vector3D got = Bridge.WorldMap.PositionLeftBottomCorner;
            Check(Vector3D.Distance(want, got) < 1.0,
                  "min corner is where World.cs expects (want " + want + ", got " + got + ")");
        }

        // Bridge.WriteChunk / Bridge.TryReadBlock / Bridge.SetBlock
        private static void ProbeChunkWrite()
        {
            if (!Bridge.WorldReady) { Check(false, "cannot probe writing without a world"); return; }

            // A chunk far from anywhere a player will be, so the probe never
            // disturbs somebody's base.
            ChunkPos probe = new ChunkPos(Chunks.MaxChunkCoord, Chunks.MaxChunkCoord);
            Check(Bridge.WriteChunk(probe), "a chunk writes without throwing");

            int x = Chunks.ChunkMinWorld(probe.X);
            int z = Chunks.ChunkMinWorld(probe.Z);

            byte content, material;

            // Air above the surface has to read back as empty, which also proves
            // the storage default really is air and not rock.
            Check(Bridge.TryReadBlock(x, World.StandY, z, out content, out material)
                  && content == Blocks.ContentEmpty,
                  "the block the player stands in is empty (content " + content + ")");

            // The surface has to read back FULL, not partial. A partial value
            // here is the whole project failing: it would mean the mesher is
            // being handed a soft edge and will round the cube off.
            Check(Bridge.TryReadBlock(x, World.SurfaceY, z, out content, out material)
                  && content == Blocks.ContentFull,
                  "the surface block is completely full (content " + content + ")");

            byte grass;
            Check(Bridge.TryMaterial(BlockId.GrassBlock, out grass) && material == grass,
                  "the surface block is grass (material " + material + ")");

            Check(Bridge.TryReadBlock(x, World.MinY, z, out content, out material)
                  && content == Blocks.ContentFull,
                  "the world floor is full");
            byte bedrock;
            Check(Bridge.TryMaterial(BlockId.Bedrock, out bedrock) && material == bedrock,
                  "the world floor is bedrock");

            // Out of bounds has to be refused rather than silently clamped.
            Check(!Bridge.TryReadBlock(x, World.MaxY + 1, z, out content, out material),
                  "reading above the build limit is refused");
            Check(!Bridge.SetBlock(x, World.MinY - 1, z, BlockId.Stone),
                  "writing below the world floor is refused");

            // Place and break, then put it back the way it was. The probe must
            // leave the world as it found it.
            int px = x + 8, py = World.StandY, pz = z + 8;
            Check(Bridge.SetBlock(px, py, pz, BlockId.Stone), "a block can be placed");
            Check(Bridge.TryReadBlock(px, py, pz, out content, out material)
                  && content == Blocks.ContentFull,
                  "the placed block reads back solid");
            byte stone;
            Check(Bridge.TryMaterial(BlockId.Stone, out stone) && material == stone,
                  "the placed block is the block that was asked for");
            Check(Bridge.SetBlock(px, py, pz, BlockId.Air), "a block can be broken");
            Check(Bridge.TryReadBlock(px, py, pz, out content, out material)
                  && content == Blocks.ContentEmpty,
                  "the broken block reads back empty");
        }

        // Bridge.RegisterFields / Bridge.EngineGravityAt
        private static void ProbeGravity()
        {
            Check(Bridge.GravityRegistered, "gravity is registered with the engine");
            if (!Bridge.GravityRegistered) return;

            // THE PROBE THAT MATTERS. World.GravityAt being correct says nothing
            // about whether the engine is asking us. This asks the engine.
            Vector3D at = new Vector3D(0, World.StandY, 0);
            Vector3 g = Bridge.EngineGravityAt(at);
            Check(Math.Abs(g.Y - World.GravityY) < 0.01f,
                  "the engine's gravity at spawn is ours (" + g + ")");
            Check(Math.Abs(g.X) < 0.001f && Math.Abs(g.Z) < 0.001f,
                  "the engine's gravity is straight down");

            // Flat: the same vector at two far-apart places, which is the one
            // thing a planet can never give.
            Vector3 a = Bridge.EngineGravityAt(new Vector3D(-8000, 200, -8000));
            Vector3 b = Bridge.EngineGravityAt(new Vector3D(8000, 200, 8000));
            Check((a - b).Length() < 0.001f,
                  "the engine's gravity is identical at opposite corners (" + a + " vs " + b + ")");

            Vector3 outside = Bridge.EngineGravityAt(new Vector3D(0, 500000, 0));
            Check(outside.Length() < 0.001f, "there is no gravity far outside the world");
        }

        // Bridge.RegisterFields / Bridge.EngineOxygenAt
        private static void ProbeAir()
        {
            Check(Bridge.AirRegistered, "air is registered with the engine");
            if (!Bridge.AirRegistered) return;

            float o = Bridge.EngineOxygenAt(new Vector3D(0, World.StandY, 0));
            Check(o >= World.Oxygen - 0.01f, "the engine reports breathable air at spawn (" + o + ")");

            float vac = Bridge.EngineOxygenAt(new Vector3D(0, 500000, 0));
            Check(vac < 0.5f, "there is no air far outside the world (" + vac + ")");
        }

        // Bridge.PlayerPositions / Bridge.IsServer / Bridge.Say
        private static void ProbePlayers()
        {
            List<Vector3D> players = Bridge.PlayerPositions();
            Check(players != null, "player positions can be read");
            // Not an assertion about COUNT: a dedicated server legitimately has
            // nobody in it, and a probe that failed for that would be noise.
            Log.Line("  players seen: " + (players == null ? 0 : players.Count)
                     + ", server " + Bridge.IsServer());
        }
    }
}
