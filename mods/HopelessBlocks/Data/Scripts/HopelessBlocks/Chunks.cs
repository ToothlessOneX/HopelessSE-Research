// HopelessBlocks - Chunks.cs
//
// CHUNK BOOKKEEPING. PURE: no engine references.
//
// A chunk is Minecraft's chunk: 16 x 16 columns. The difference here is that the
// column only has to be WRITTEN over the ground band, because a mod-created
// octree storage is air by default (measured, see World.cs), so everything from
// the grass up is already correct before anybody touches it.
//
//     write region per chunk: 16 x (SurfaceY - MinY + 1) x 16
//                           = 16 x 128 x 16 = 32,768 voxels
//
// WHY THE BUDGET IS A COUNT AND NOT A STOPWATCH
// Carried from Hopeless Caverns, which learned it the hard way: a generator that
// abandons work on the clock abandons a DIFFERENT set of work on every machine
// and on every replay, and a world two machines disagree about is worse than a
// world that generates slowly. So the budget is a fixed number of chunks per
// tick. The stopwatch may MEASURE, and it may advise, but it never decides.
//
// Generation content does not depend on order - FlatGen is a pure function of
// position - so the queue order is a scheduling choice only, and it is nearest
// first so the ground under the player's feet exists before the view does.

using System.Collections.Generic;

namespace HopelessBlocks
{
    public struct ChunkPos
    {
        public int X;    // Minecraft chunk coordinates: worldX >> 4
        public int Z;

        public ChunkPos(int x, int z) { X = x; Z = z; }

        public override bool Equals(object o)
        {
            if (!(o is ChunkPos)) return false;
            ChunkPos c = (ChunkPos)o;
            return c.X == X && c.Z == Z;
        }

        public override int GetHashCode()
        {
            // Deliberately not X ^ Z: that collides every (a,b) with (b,a) and
            // every (a,a) with zero, which on a square chunk grid is most of them.
            unchecked { return (X * 73856093) ^ (Z * 19349663); }
        }

        public override string ToString() { return "chunk " + X + "," + Z; }
    }

    public static class Chunks
    {
        public const int SizeLog2 = 4;
        public const int Size = 1 << SizeLog2;          // 16
        public const int WriteHeight = World.TopWrittenY - World.MinY + 1;  // 128
        public const int VoxelsPerChunk = Size * Size * WriteHeight;        // 32768

        // Minecraft's own defaults for reference: simulation distance 10 chunks,
        // render distance 12. Generating a radius of 12 is 625 chunks, which at
        // 32,768 voxels each is 20.5 million voxels - too much for one load, which
        // is exactly why there is a queue.
        public const int DefaultRadiusChunks = 12;
        public const int DefaultPerTick = 2;

        // Floor division, because >> on a negative int is the floor already but
        // / is not, and chunk -1 must cover world x -16..-1 rather than 0..15.
        public static int ChunkCoord(int world) { return world >> SizeLog2; }

        public static ChunkPos ChunkOf(int worldX, int worldZ)
        {
            return new ChunkPos(ChunkCoord(worldX), ChunkCoord(worldZ));
        }

        public static int ChunkMinWorld(int chunkCoord) { return chunkCoord << SizeLog2; }
        public static int ChunkMaxWorld(int chunkCoord) { return (chunkCoord << SizeLog2) + Size - 1; }

        public static int MinChunkCoord { get { return ChunkCoord(-World.HalfSpan); } }      // -512
        public static int MaxChunkCoord { get { return ChunkCoord(World.HalfSpan - 1); } }   //  511

        public static bool InsideWorld(ChunkPos c)
        {
            return c.X >= MinChunkCoord && c.X <= MaxChunkCoord
                && c.Z >= MinChunkCoord && c.Z <= MaxChunkCoord;
        }

        // The voxel-space box this chunk writes. Inclusive min, inclusive max,
        // which is what IMyStorage.WriteRange takes.
        public static void VoxelRange(ChunkPos c,
                                      out int minX, out int minY, out int minZ,
                                      out int maxX, out int maxY, out int maxZ)
        {
            minX = World.VoxelXFromWorldX(ChunkMinWorld(c.X));
            maxX = World.VoxelXFromWorldX(ChunkMaxWorld(c.X));
            minZ = World.VoxelZFromWorldZ(ChunkMinWorld(c.Z));
            maxZ = World.VoxelZFromWorldZ(ChunkMaxWorld(c.Z));
            minY = World.VoxelYFromWorldY(World.MinY);
            maxY = World.VoxelYFromWorldY(World.TopWrittenY);
        }

        // Chunks within radius of a centre chunk, nearest first, clipped to the
        // world. Square radius with a round order: the SET is a square because
        // the storage is, the ORDER is by true distance because that is what the
        // player notices.
        //
        // BUCKETED, NOT SORTED, AND NOT FOR SPEED. The obvious version was
        // outp.Sort(delegate(a, b) { ... }), and the whitelist gate denied it:
        // System.Comparison`1 has no allowance at ModApi, so that version
        // compiles green on a desktop and is rejected by the game. Squared chunk
        // distance is a small bounded integer, so bucketing by it gives the same
        // order with no comparator at all - and it is O(n) and needs no tie
        // break, because within a bucket the dx/dz loop order is already the
        // same on every machine.
        public static List<ChunkPos> Wanted(ChunkPos centre, int radiusChunks)
        {
            if (radiusChunks < 0) return new List<ChunkPos>();
            int maxDist2 = 2 * radiusChunks * radiusChunks;
            List<ChunkPos>[] bucket = new List<ChunkPos>[maxDist2 + 1];

            for (int dz = -radiusChunks; dz <= radiusChunks; dz++)
            {
                for (int dx = -radiusChunks; dx <= radiusChunks; dx++)
                {
                    ChunkPos c = new ChunkPos(centre.X + dx, centre.Z + dz);
                    if (!InsideWorld(c)) continue;
                    int d2 = dx * dx + dz * dz;
                    if (bucket[d2] == null) bucket[d2] = new List<ChunkPos>();
                    bucket[d2].Add(c);
                }
            }

            List<ChunkPos> outp = new List<ChunkPos>();
            for (int d2 = 0; d2 <= maxDist2; d2++)
            {
                if (bucket[d2] == null) continue;
                for (int i = 0; i < bucket[d2].Count; i++) outp.Add(bucket[d2][i]);
            }
            return outp;
        }

        public static long Dist2(ChunkPos a, ChunkPos b)
        {
            long dx = a.X - b.X, dz = a.Z - b.Z;
            return dx * dx + dz * dz;
        }
    }

    // The queue. Holds what has been generated and what is still owed, and hands
    // out a fixed number per tick. Knows nothing about the engine or about time.
    public class ChunkQueue
    {
        private readonly HashSet<ChunkPos> m_done = new HashSet<ChunkPos>();
        private readonly List<ChunkPos> m_pending = new List<ChunkPos>();
        private readonly HashSet<ChunkPos> m_pendingSet = new HashSet<ChunkPos>();

        public int DoneCount { get { return m_done.Count; } }
        public int PendingCount { get { return m_pending.Count; } }

        public bool IsDone(ChunkPos c) { return m_done.Contains(c); }
        public bool IsPending(ChunkPos c) { return m_pendingSet.Contains(c); }

        // Adds anything in the list that is neither done nor already queued.
        // Returns how many were added. Order of the input is preserved, so a
        // nearest-first list stays nearest-first.
        public int Request(List<ChunkPos> wanted)
        {
            int added = 0;
            for (int i = 0; i < wanted.Count; i++)
            {
                ChunkPos c = wanted[i];
                if (m_done.Contains(c) || m_pendingSet.Contains(c)) continue;
                m_pending.Add(c);
                m_pendingSet.Add(c);
                added++;
            }
            return added;
        }

        // Up to `perTick` chunks off the front. Removed from pending, NOT marked
        // done: the caller marks done only once the write actually happened, so a
        // failed write is retried instead of leaving a hole in the world.
        public List<ChunkPos> Take(int perTick)
        {
            List<ChunkPos> outp = new List<ChunkPos>();
            int n = perTick < m_pending.Count ? perTick : m_pending.Count;
            for (int i = 0; i < n; i++)
            {
                ChunkPos c = m_pending[i];
                outp.Add(c);
                m_pendingSet.Remove(c);
            }
            if (n > 0) m_pending.RemoveRange(0, n);
            return outp;
        }

        public void MarkDone(ChunkPos c)
        {
            m_done.Add(c);
            if (m_pendingSet.Remove(c)) m_pending.Remove(c);
        }

        // A write that failed goes back to the front, because the player is
        // standing on it.
        public void Requeue(ChunkPos c)
        {
            if (m_done.Contains(c) || m_pendingSet.Contains(c)) return;
            m_pending.Insert(0, c);
            m_pendingSet.Add(c);
        }

        public void Clear()
        {
            m_done.Clear();
            m_pending.Clear();
            m_pendingSet.Clear();
        }

        // For the save file: which chunks exist. Nothing else needs persisting,
        // because FlatGen is a pure function and player edits live in the voxel
        // storage, which the engine saves itself.
        public ChunkPos[] DoneList()
        {
            ChunkPos[] a = new ChunkPos[m_done.Count];
            m_done.CopyTo(a);
            return a;
        }

        public void LoadDone(ChunkPos[] done)
        {
            if (done == null) return;
            for (int i = 0; i < done.Length; i++) m_done.Add(done[i]);
        }
    }
}
