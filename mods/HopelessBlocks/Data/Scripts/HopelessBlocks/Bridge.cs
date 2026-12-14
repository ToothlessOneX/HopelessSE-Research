// HopelessBlocks - Bridge.cs
//
// THE ONLY FILE IN THIS MOD THAT TOUCHES KEEN'S API.
//
// Everything else - Blocks, World, Chunks, FlatGen - is pure and tested without
// the game running. This file is the seam, and the rule carried from
// HopelessEncounters holds here too: EVERY PUBLIC METHOD BELOW HAS A SELFTEST
// PROBE. A seam nobody probes is a seam that breaks on somebody else's machine.
//
// Everything Keen-side that this mod relies on, measured out of the binaries:
//
//   MyAPIGateway.Session.VoxelMaps.CreateStorage(Vector3I size)
//       -> new MyOctreeStorage(null, size). The size is rounded UP to the next
//          power of two and made a CUBE. With a null provider the content root
//          node is zeroed, so the storage is AIR, not rock.
//   MyAPIGateway.Session.VoxelMaps.CreateVoxelMap(name, storage, position, id)
//       -> MyVoxelBase.Init(storageName, storage, positionMinCorner). The
//          parameter really is named positionMinCorner, so `position` is the
//          MIN CORNER in world metres, not the centre.
//   IMyStorage.WriteRange(source, flags, min, max, notify = true)
//       -> notify defaults to TRUE, so a write already marks the range changed
//          and no separate NotifyRangeChanged call is needed.
//   MyAPIGateway.GravityProviderSystem.AddNaturalModAPI(position, impl)
//       -> builds MyModAPINaturalGravityComponent and registers it through
//          MyGravityProviderSystem.AddNaturalGravityProvider, which is the SAME
//          collection planet gravity lives in. Every member forwards straight
//          to our implementation.
//   MyAPIGateway.Session.OxygenProviderSystem.AddOxygenGenerator(impl)
//       -> the same shape for breathable air.
//   MyDefinitionManager.Static.TryGetVoxelMaterialDefinition(name, out def)
//       -> def.Index is the material BYTE, assigned in definition load order,
//          which is exactly why no byte is ever written down in this mod.

using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using Sandbox.Definitions;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace HopelessBlocks
{
    public static class Bridge
    {
        public const string StorageName = "HopelessBlocksWorld";

        // ---- state ----
        private static readonly Dictionary<BlockId, byte> s_material = new Dictionary<BlockId, byte>();
        private static IMyVoxelBase s_world;
        private static IMyStorage s_storage;
        private static MyStorageData s_buffer;
        private static GravityField s_gravity;
        private static AirField s_air;
        private static object s_gravityHandle;
        private static readonly List<IMyPlayer> s_players = new List<IMyPlayer>();
        private static readonly List<IMyVoxelBase> s_maps = new List<IMyVoxelBase>();

        public static bool WorldReady { get { return s_world != null && s_storage != null; } }
        public static IMyVoxelBase WorldMap { get { return s_world; } }
        public static int MaterialsResolved { get { return s_material.Count; } }
        public static bool GravityRegistered { get { return s_gravityHandle != null; } }
        public static bool AirRegistered { get { return s_air != null; } }

        // ---------------------------------------------------------------
        // MATERIALS
        // ---------------------------------------------------------------
        // Resolves every non-air block's subtype to its material byte. Returns
        // the names it could NOT resolve, so the caller can say which block is
        // missing rather than reporting a bare failure.
        public static List<string> ResolveMaterials()
        {
            List<string> missing = new List<string>();
            s_material.Clear();
            string[] subtypes = Blocks.Subtypes();
            for (int i = 0; i < subtypes.Length; i++)
            {
                MyVoxelMaterialDefinition def = null;
                bool got = false;
                try { got = MyDefinitionManager.Static.TryGetVoxelMaterialDefinition(subtypes[i], out def); }
                catch (Exception e) { Log.Fault("ResolveMaterials(" + subtypes[i] + ")", e); }
                if (!got || def == null) { missing.Add(subtypes[i]); continue; }
                if (def.Index == Blocks.NullMaterial) { missing.Add(subtypes[i] + " (index is the null material)"); continue; }
                for (int b = 0; b < Blocks.Count; b++)
                {
                    BlockId id = (BlockId)b;
                    if (Blocks.SubtypeOf(id) == subtypes[i]) { s_material[id] = def.Index; break; }
                }
            }
            Log.Line("materials resolved " + s_material.Count + " of " + subtypes.Length
                     + (missing.Count > 0 ? ", MISSING " + string.Join(", ", missing.ToArray()) : ""));
            return missing;
        }

        public static bool TryMaterial(BlockId id, out byte material)
        {
            if (Blocks.IsAir(id)) { material = Blocks.NullMaterial; return true; }
            return s_material.TryGetValue(id, out material);
        }

        // ---------------------------------------------------------------
        // THE WORLD
        // ---------------------------------------------------------------
        // Finds the world voxel map if a save already has it, otherwise null.
        // Called before creating one, because creating a second would give the
        // player two worlds stacked in the same place.
        public static IMyVoxelBase FindWorld()
        {
            s_maps.Clear();
            try { MyAPIGateway.Session.VoxelMaps.GetInstances(s_maps, null); }
            catch (Exception e) { Log.Fault("FindWorld", e); return null; }
            for (int i = 0; i < s_maps.Count; i++)
            {
                if (s_maps[i] != null && s_maps[i].StorageName == StorageName) return s_maps[i];
            }
            return null;
        }

        // Min corner in world metres. World.cs decides it; this only states it
        // in the engine's own type.
        public static Vector3D MinCorner()
        {
            return new Vector3D(-World.HalfSpan, World.MinY, -World.HalfSpan);
        }

        // Attaches to the existing world, or creates it. Returns true when
        // WorldReady. Idempotent: safe to call every tick.
        public static bool EnsureWorld()
        {
            if (WorldReady) return true;
            try
            {
                IMyVoxelBase found = FindWorld();
                if (found != null)
                {
                    s_world = found;
                    s_storage = found.Storage;
                    Log.Line("attached to existing world, storage size " + s_storage.Size);
                    return WorldReady;
                }

                Vector3I size = new Vector3I(World.StorageSize, World.StorageSize, World.StorageSize);
                IMyStorage storage = MyAPIGateway.Session.VoxelMaps.CreateStorage(size);
                if (storage == null) { Log.Line("CreateStorage returned null"); return false; }

                // Entity id 0 lets the engine assign one.
                IMyVoxelMap map = MyAPIGateway.Session.VoxelMaps.CreateVoxelMap(
                    StorageName, storage, MinCorner(), 0L);
                if (map == null) { Log.Line("CreateVoxelMap returned null"); return false; }

                s_world = map;
                s_storage = storage;
                Log.Line("world created, storage size " + storage.Size
                         + ", min corner " + MinCorner());
                return WorldReady;
            }
            catch (Exception e)
            {
                Log.Fault("EnsureWorld", e);
                return false;
            }
        }

        // ---------------------------------------------------------------
        // WRITING A CHUNK
        // ---------------------------------------------------------------
        // One chunk of ground. Content is binary - 0 or 255, nothing between -
        // because that is what makes the mesher draw a flat face instead of a
        // rounded blob. Returns true when the write went through.
        public static bool WriteChunk(ChunkPos chunk)
        {
            if (!WorldReady) return false;
            if (!Chunks.InsideWorld(chunk)) return false;
            try
            {
                int minX, minY, minZ, maxX, maxY, maxZ;
                Chunks.VoxelRange(chunk, out minX, out minY, out minZ, out maxX, out maxY, out maxZ);

                Vector3I min = new Vector3I(minX, minY, minZ);
                Vector3I max = new Vector3I(maxX, maxY, maxZ);
                Vector3I span = max - min + Vector3I.One;

                if (s_buffer == null) s_buffer = new MyStorageData();
                s_buffer.Resize(span);

                int worldXBase = Chunks.ChunkMinWorld(chunk.X);
                int worldZBase = Chunks.ChunkMinWorld(chunk.Z);

                for (int lz = 0; lz < span.Z; lz++)
                {
                    int worldZ = worldZBase + lz;
                    for (int lx = 0; lx < span.X; lx++)
                    {
                        int worldX = worldXBase + lx;
                        for (int ly = 0; ly < span.Y; ly++)
                        {
                            int worldY = World.WorldYFromVoxelY(minY + ly);
                            BlockId id = FlatGen.At(worldX, worldY, worldZ);
                            byte material;
                            if (!TryMaterial(id, out material)) material = Blocks.NullMaterial;
                            Vector3I p = new Vector3I(lx, ly, lz);
                            s_buffer.Content(ref p, Blocks.ContentOf(id));
                            s_buffer.Material(ref p, material);
                        }
                    }
                }

                // notify defaults to true, so this both writes and invalidates.
                s_storage.WriteRange(s_buffer, MyStorageDataTypeFlags.ContentAndMaterial, min, max);
                return true;
            }
            catch (Exception e)
            {
                Log.Fault("WriteChunk " + chunk, e);
                return false;
            }
        }

        // ---------------------------------------------------------------
        // READING AND SETTING ONE BLOCK
        // ---------------------------------------------------------------
        // Reading back is how the probe proves a write landed, and it is the
        // first half of the break/place loop.
        public static bool TryReadBlock(int worldX, int worldY, int worldZ,
                                        out byte content, out byte material)
        {
            content = 0; material = Blocks.NullMaterial;
            if (!WorldReady) return false;
            if (!World.InsideWorld(worldX, worldY, worldZ)) return false;
            try
            {
                Vector3I v = new Vector3I(World.VoxelXFromWorldX(worldX),
                                          World.VoxelYFromWorldY(worldY),
                                          World.VoxelZFromWorldZ(worldZ));
                if (s_buffer == null) s_buffer = new MyStorageData();
                MyStorageData one = new MyStorageData();
                one.Resize(Vector3I.One);
                s_storage.ReadRange(one, MyStorageDataTypeFlags.ContentAndMaterial, 0, v, v);
                Vector3I zero = Vector3I.Zero;
                content = one.Content(ref zero);
                material = one.Material(ref zero);
                return true;
            }
            catch (Exception e)
            {
                Log.Fault("TryReadBlock", e);
                return false;
            }
        }

        public static bool SetBlock(int worldX, int worldY, int worldZ, BlockId id)
        {
            if (!WorldReady) return false;
            if (!World.InsideWorld(worldX, worldY, worldZ)) return false;
            try
            {
                byte material;
                if (!TryMaterial(id, out material)) return false;
                Vector3I v = new Vector3I(World.VoxelXFromWorldX(worldX),
                                          World.VoxelYFromWorldY(worldY),
                                          World.VoxelZFromWorldZ(worldZ));
                MyStorageData one = new MyStorageData();
                one.Resize(Vector3I.One);
                Vector3I zero = Vector3I.Zero;
                one.Content(ref zero, Blocks.ContentOf(id));
                one.Material(ref zero, material);
                s_storage.WriteRange(one, MyStorageDataTypeFlags.ContentAndMaterial, v, v);
                return true;
            }
            catch (Exception e)
            {
                Log.Fault("SetBlock", e);
                return false;
            }
        }

        // ---------------------------------------------------------------
        // GRAVITY AND AIR
        // ---------------------------------------------------------------
        public static bool RegisterFields()
        {
            bool ok = true;
            try
            {
                if (s_gravityHandle == null)
                {
                    s_gravity = new GravityField();
                    s_gravityHandle = MyAPIGateway.GravityProviderSystem.AddNaturalModAPI(
                        Vector3D.Zero, s_gravity);
                    if (s_gravityHandle == null) { ok = false; Log.Line("AddNaturalModAPI returned null"); }
                    else Log.Line("gravity registered, flat " + World.GravityY + " m/s2");
                }
            }
            catch (Exception e) { ok = false; Log.Fault("RegisterFields(gravity)", e); }

            try
            {
                if (s_air == null)
                {
                    s_air = new AirField();
                    MyAPIGateway.Session.OxygenProviderSystem.AddOxygenGenerator(s_air);
                    Log.Line("air registered, oxygen " + World.Oxygen);
                }
            }
            catch (Exception e) { ok = false; s_air = null; Log.Fault("RegisterFields(air)", e); }

            return ok;
        }

        public static void UnregisterFields()
        {
            try
            {
                if (s_gravityHandle != null)
                {
                    IMyNaturalGravityComponent g = s_gravityHandle as IMyNaturalGravityComponent;
                    if (g != null) MyAPIGateway.GravityProviderSystem.RemoveNaturalGravity(g);
                }
            }
            catch (Exception e) { Log.Fault("UnregisterFields(gravity)", e); }
            s_gravityHandle = null; s_gravity = null;

            try
            {
                if (s_air != null) MyAPIGateway.Session.OxygenProviderSystem.RemoveOxygenGenerator(s_air);
            }
            catch (Exception e) { Log.Fault("UnregisterFields(air)", e); }
            s_air = null;
        }

        // What the engine thinks gravity is at a point. The probe compares this
        // against World.GravityAt, which is how we find out whether the engine
        // is actually asking us.
        public static Vector3 EngineGravityAt(Vector3D p)
        {
            try { return MyAPIGateway.GravityProviderSystem.CalculateNaturalGravityInPoint(p); }
            catch (Exception e) { Log.Fault("EngineGravityAt", e); return Vector3.Zero; }
        }

        public static float EngineOxygenAt(Vector3D p)
        {
            try { return MyAPIGateway.Session.OxygenProviderSystem.GetOxygenInPoint(p); }
            catch (Exception e) { Log.Fault("EngineOxygenAt", e); return -1f; }
        }

        // ---------------------------------------------------------------
        // PLAYERS AND CHAT
        // ---------------------------------------------------------------
        public static List<Vector3D> PlayerPositions()
        {
            List<Vector3D> outp = new List<Vector3D>();
            try
            {
                s_players.Clear();
                MyAPIGateway.Players.GetPlayers(s_players, null);
                for (int i = 0; i < s_players.Count; i++)
                {
                    IMyPlayer p = s_players[i];
                    if (p == null) continue;
                    outp.Add(p.GetPosition());
                }
            }
            catch (Exception e) { Log.Fault("PlayerPositions", e); }
            return outp;
        }

        public static void Say(string text)
        {
            try { MyAPIGateway.Utilities.ShowMessage("HopelessBlocks", text); }
            catch (Exception e) { Log.Fault("Say", e); }
        }

        public static bool IsServer()
        {
            try { return MyAPIGateway.Session == null || MyAPIGateway.Session.IsServer; }
            catch (Exception e) { Log.Fault("IsServer", e); return false; }
        }

        // ---------------------------------------------------------------
        // THE FIELDS THEMSELVES
        // ---------------------------------------------------------------
        // Both forward every question to the pure World functions, so the
        // physics of this game is testable without the game.

        private class GravityField : IMyModAPINaturalGravityImplementation
        {
            public Vector3 GetWorldGravity(Vector3D worldPoint)
            {
                float gx, gy, gz;
                World.GravityAt(worldPoint.X, worldPoint.Y, worldPoint.Z, out gx, out gy, out gz);
                return new Vector3(gx, gy, gz);
            }

            public Vector3 GetWorldGravityNormalized(Vector3D worldPoint)
            {
                Vector3 g = GetWorldGravity(worldPoint);
                return g.LengthSquared() > 0f ? Vector3.Normalize(g) : Vector3.Zero;
            }

            public bool IsPositionInRange(Vector3D worldPoint)
            {
                return World.InField(worldPoint.X, worldPoint.Y, worldPoint.Z);
            }

            public float GetGravityMultiplier(Vector3D worldPoint)
            {
                // 1.0 means "one g" to the engine, and this world is one g.
                return IsPositionInRange(worldPoint) ? 1f : 0f;
            }

            public void GetProxyAABB(out BoundingBoxD aabb)
            {
                double a, b, c, d, e, f;
                World.FieldBounds(out a, out b, out c, out d, out e, out f);
                aabb = new BoundingBoxD(new Vector3D(a, b, c), new Vector3D(d, e, f));
            }

            public double? DoesTrajectoryIntersectNaturalGravity(RayD trajectory, double raySize)
            {
                BoundingBoxD box;
                GetProxyAABB(out box);
                if (raySize > 0) box = box.Inflate(raySize);
                return box.Intersects(trajectory);
            }

            // The engine tells a provider when its own position moved. Ours is
            // bolted to the world, so there is nothing to recompute - but the
            // member is on the interface and a real compile against the engine's
            // assemblies is what found that out. (`mcs --parse` would not have.)
            public void OnPositionChanged(Vector3D newPosition)
            {
            }

            public float GetGravityLimit()
            {
                // How far out the engine should consider this well. The field is
                // a box, so the limit is its longest half-diagonal.
                BoundingBoxD box;
                GetProxyAABB(out box);
                return (float)(box.HalfExtents.Length());
            }
        }

        private class AirField : IMyOxygenProvider
        {
            public float GetOxygenForPosition(Vector3D worldPoint)
            {
                return World.OxygenAt(worldPoint.X, worldPoint.Y, worldPoint.Z);
            }

            public bool IsPositionInRange(Vector3D worldPoint)
            {
                return World.InField(worldPoint.X, worldPoint.Y, worldPoint.Z);
            }
        }
    }
}
