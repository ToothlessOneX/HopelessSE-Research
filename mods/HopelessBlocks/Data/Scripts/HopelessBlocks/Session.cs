// HopelessBlocks - Session.cs
//
// THE GAME, TAKING OVER ON WORLD LOAD.
//
// This is not a mod that adds blocks to Space Engineers. It is a different game
// wearing VRage as a coat, so on load it builds its own world, installs its own
// gravity and its own air, and from then on the voxel map IS the world.
//
// Order matters and is stated, because every one of these has a reason:
//   LoadData     - log, then resolve the block palette. Definitions are loaded
//                  by now and nothing else can proceed without the material bytes.
//   BeforeStart  - register gravity and air, then create or attach the world.
//                  Fields first: a player who spawns before gravity exists falls
//                  through nothing, and registering is cheap.
//   Update       - stream chunks around the players, within a fixed budget.
//   SaveData     - persist WHICH chunks exist. Load-bearing: FlatGen is pure, so
//                  a chunk could always be regenerated - and regenerating one
//                  would overwrite whatever the player has mined or built in it.
//                  The generated set is the only thing standing between a reload
//                  and a flattened base.
//   UnloadData   - unregister the fields, close the log.

using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRageMath;

namespace HopelessBlocks
{
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public class Session : MySessionComponentBase
    {
        public const string Version = "0.1.0";
        public const string ChunkFile = "HopelessBlocks.chunks";

        private readonly ChunkQueue m_queue = new ChunkQueue();
        private bool m_fieldsOk;
        private bool m_announced;
        private int m_tick;
        private int m_written;
        private List<string> m_missingMaterials = new List<string>();

        // Chunks are only requested every so often; the player cannot outrun a
        // chunk in half a second, and asking every frame is pure waste.
        private const int RequestEveryTicks = 30;

        public override void LoadData()
        {
            try
            {
                Log.Begin(Version);
                m_missingMaterials = Bridge.ResolveMaterials();
            }
            catch (Exception e) { Log.Fault("LoadData", e); }
        }

        public override void BeforeStart()
        {
            try
            {
                m_fieldsOk = Bridge.RegisterFields();

                if (Bridge.IsServer())
                {
                    LoadChunkIndex();
                    Bridge.EnsureWorld();
                }

                MyAPIGateway.Utilities.MessageEntered += OnChat;
            }
            catch (Exception e) { Log.Fault("BeforeStart", e); }
        }

        public override void UpdateBeforeSimulation()
        {
            try
            {
                m_tick++;

                if (!m_announced && m_tick > 120)
                {
                    m_announced = true;
                    Announce();
                }

                if (!Bridge.IsServer()) return;
                if (!Bridge.EnsureWorld()) return;

                if (m_tick % RequestEveryTicks == 0) RequestAroundPlayers();

                List<ChunkPos> batch = m_queue.Take(Chunks.DefaultPerTick);
                for (int i = 0; i < batch.Count; i++)
                {
                    if (Bridge.WriteChunk(batch[i]))
                    {
                        m_queue.MarkDone(batch[i]);
                        m_written++;
                    }
                    else
                    {
                        // Back to the front: the player is standing on it.
                        m_queue.Requeue(batch[i]);
                    }
                }
            }
            catch (Exception e) { Log.Fault("UpdateBeforeSimulation", e); }
        }

        private void RequestAroundPlayers()
        {
            List<Vector3D> players = Bridge.PlayerPositions();
            // With nobody in the world yet, generate around spawn so the first
            // player does not arrive inside an ungenerated hole.
            if (players.Count == 0)
            {
                double sx, sy, sz;
                World.SpawnPoint(out sx, out sy, out sz);
                players.Add(new Vector3D(sx, sy, sz));
            }
            for (int i = 0; i < players.Count; i++)
            {
                ChunkPos c = Chunks.ChunkOf((int)Math.Floor(players[i].X),
                                            (int)Math.Floor(players[i].Z));
                m_queue.Request(Chunks.Wanted(c, Chunks.DefaultRadiusChunks));
            }
        }

        private void Announce()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("HopelessBlocks ").Append(Version).Append(" - ");
            sb.Append(Bridge.WorldReady ? "world ready" : "NO WORLD");
            sb.Append(", gravity ").Append(Bridge.GravityRegistered ? "on" : "OFF");
            sb.Append(", air ").Append(Bridge.AirRegistered ? "on" : "OFF");
            sb.Append(", blocks ").Append(Bridge.MaterialsResolved).Append("/").Append(Blocks.Count - 1);
            Bridge.Say(sb.ToString());
            if (m_missingMaterials != null && m_missingMaterials.Count > 0)
                Bridge.Say("missing block materials: " + string.Join(", ", m_missingMaterials.ToArray()));
            if (!m_fieldsOk)
                Bridge.Say("one of gravity or air failed to register - see " + Log.FileName);
            Bridge.Say("type /hb for status, /hb selftest to run the probes");
            Log.Line(sb.ToString());
        }

        // MessageEnteredDel is (string messageText, ref bool sendToOthers) - no
        // sender argument. Measured by the compiler, not assumed.
        private void OnChat(string text, ref bool sendToOthers)
        {
            try
            {
                if (text == null) return;
                string t = text.Trim();
                if (!t.StartsWith("/hb", StringComparison.OrdinalIgnoreCase)) return;
                sendToOthers = false;

                string rest = t.Length > 3 ? t.Substring(3).Trim() : "";
                if (rest.Length == 0) { Status(); return; }
                if (rest.Equals("selftest", StringComparison.OrdinalIgnoreCase)) { SelfTest.Run(); return; }
                if (rest.Equals("where", StringComparison.OrdinalIgnoreCase)) { Where(); return; }
                Bridge.Say("commands: /hb, /hb selftest, /hb where");
            }
            catch (Exception e) { Log.Fault("OnChat", e); }
        }

        private void Status()
        {
            Bridge.Say("world " + (Bridge.WorldReady ? "ready" : "missing")
                       + ", chunks done " + m_queue.DoneCount
                       + ", pending " + m_queue.PendingCount
                       + ", written this session " + m_written);
            Bridge.Say("gravity " + (Bridge.GravityRegistered ? "on" : "OFF")
                       + ", air " + (Bridge.AirRegistered ? "on" : "OFF")
                       + ", blocks " + Bridge.MaterialsResolved + "/" + (Blocks.Count - 1)
                       + ", span " + World.StorageSize + " m"
                       + ", y " + World.MinY + ".." + World.MaxY);
        }

        private void Where()
        {
            List<Vector3D> players = Bridge.PlayerPositions();
            if (players.Count == 0) { Bridge.Say("no players found"); return; }
            Vector3D p = players[0];
            int x = (int)Math.Floor(p.X), y = (int)Math.Floor(p.Y), z = (int)Math.Floor(p.Z);
            ChunkPos c = Chunks.ChunkOf(x, z);
            byte content, material;
            bool read = Bridge.TryReadBlock(x, y - 1, z, out content, out material);
            Bridge.Say("x " + x + " y " + y + " z " + z + "  " + c
                       + (read ? ("  block below: content " + content + " material " + material)
                               : "  block below: unreadable"));
        }

        // ---- persistence ----
        // Format is deliberately plain text, "x,z;x,z;...", because a save file
        // nobody can read by eye is a save file nobody can debug. Chunk counts
        // here are thousands, not millions: the index only holds what has
        // actually been generated.
        public override void SaveData()
        {
            if (!Bridge.IsServer()) return;
            try
            {
                ChunkPos[] done = m_queue.DoneList();
                StringBuilder sb = new StringBuilder(done.Length * 10);
                for (int i = 0; i < done.Length; i++)
                {
                    if (i > 0) sb.Append(';');
                    sb.Append(done[i].X).Append(',').Append(done[i].Z);
                }
                using (System.IO.TextWriter w =
                       MyAPIGateway.Utilities.WriteFileInWorldStorage(ChunkFile, typeof(Session)))
                {
                    w.Write(sb.ToString());
                    w.Flush();
                }
                Log.Line("saved chunk index, " + done.Length + " chunks");
            }
            catch (Exception e) { Log.Fault("SaveData", e); }
        }

        private void LoadChunkIndex()
        {
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInWorldStorage(ChunkFile, typeof(Session)))
                {
                    Log.Line("no chunk index, this is a new world");
                    return;
                }
                string blob;
                using (System.IO.TextReader r =
                       MyAPIGateway.Utilities.ReadFileInWorldStorage(ChunkFile, typeof(Session)))
                {
                    blob = r.ReadToEnd();
                }
                if (string.IsNullOrEmpty(blob)) { Log.Line("chunk index is empty"); return; }

                string[] parts = blob.Split(';');
                List<ChunkPos> done = new List<ChunkPos>(parts.Length);
                int bad = 0;
                for (int i = 0; i < parts.Length; i++)
                {
                    string[] xz = parts[i].Split(',');
                    int cx, cz;
                    if (xz.Length == 2 && int.TryParse(xz[0], out cx) && int.TryParse(xz[1], out cz))
                        done.Add(new ChunkPos(cx, cz));
                    else if (parts[i].Length > 0) bad++;
                }
                m_queue.LoadDone(done.ToArray());
                Log.Line("loaded chunk index, " + done.Count + " chunks"
                         + (bad > 0 ? ", " + bad + " unreadable entries skipped" : ""));
                // A corrupt index is NOT a reason to regenerate: regenerating
                // would overwrite the player's own digging. Entries that cannot
                // be read are skipped and said out loud, and the worst case is
                // that a chunk is rewritten - so the count is reported rather
                // than swallowed.
                if (bad > 0) Bridge.Say(bad + " chunk index entries were unreadable, see " + Log.FileName);
            }
            catch (Exception e) { Log.Fault("LoadChunkIndex", e); }
        }

        protected override void UnloadData()
        {
            try
            {
                MyAPIGateway.Utilities.MessageEntered -= OnChat;
                Bridge.UnregisterFields();
                Log.End();
            }
            catch (Exception e) { Log.Fault("UnloadData", e); }
        }
    }
}
