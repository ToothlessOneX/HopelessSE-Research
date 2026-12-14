using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// /procsys cave -- carve ONE test tunnel under the player and report what
    /// it cost. A measuring instrument, not a feature.
    ///
    /// WHY THIS EXISTS. Real caves in a Space Engineers planet cannot come
    /// from a heightmap (one height per direction, no tunnels) and the planet
    /// generator definition has no cave field; both were checked against the
    /// game's own binaries on 2026-09-05. The only route is carving the spawned
    /// planet's voxel storage at run time, and every design question about
    /// that -- how many, how long, lazily or at load -- hangs on two numbers
    /// nobody has: how long one tunnel takes to carve, and how much it adds to
    /// the save. This command produces the first and tells you how to read the
    /// second. Nothing here decides where caves go; that is PlanetLab's job if
    /// the numbers say caves are affordable at all.
    ///
    /// WHAT IT DOES. Finds the planet you are standing on, takes the surface
    /// point nearest you as the mouth, and carves a straight tunnel from it
    /// into the ground at 25 degrees below your facing, as a chain of
    /// overlapping capsules through IMyVoxelMaps.CutOutShape. It times the
    /// loop and replies with segments, milliseconds, the volume removed
    /// (arithmetic, not measured) and the name of the .vx2 to weigh.
    ///
    /// /procsys cave revert DOES NOT EXIST IN THIS BUILD, and says so. Two
    /// routes were tried: IMyVoxelMaps.RevertShape ran and changed nothing
    /// visible (2026-09-05, twice), and IMyStorage.DeleteRange was refused by
    /// the game's compiler as a prohibited type (2026-09-06, in a build that
    /// reached the Workshop). Filling the capsules back in would put SOME rock
    /// there, not the original ground, so it is not offered as a revert. Undo
    /// a probe by reloading the world without saving.
    ///
    /// ALWAYS ADMIN, NOT BY CONFIG. Everything else is gated by the
    /// AdminOnlyCommands list, which an operator can empty. This carves terrain
    /// on a shared server; it is not something a config edit should ever open
    /// to everyone, so the gate is hard-coded and the command is not counted
    /// among the "can be admin-gated" set the description quotes.
    ///
    /// SERVER ONLY. Voxel edits made on a client do not replicate; made on the
    /// server they reach everyone, and the save records them.
    /// </summary>
    public sealed class CaveProbe
    {
        public const double DefaultLength = 60.0;   // metres, along the axis
        public const double DefaultRadius = 3.0;    // metres, a person walks upright at 3
        public const double MaxLength = 400.0;
        public const double MaxRadius = 12.0;
        public const double DescentDegrees = 25.0;

        /// <summary>One carved segment, kept so it can be reverted.</summary>
        private struct Segment
        {
            public Vector3D A, B;
            public float Radius;
        }

        private struct Tunnel
        {
            public long PlanetId;
            public List<Segment> Segments;
        }

        private readonly Dictionary<ulong, Tunnel> _last = new Dictionary<ulong, Tunnel>();
        private readonly Func<SystemLayout> _getLayout;
        private readonly Action<ulong, string> _reply;

        public CaveProbe(Func<SystemLayout> getLayout, Action<ulong, string> reply)
        {
            _getLayout = getLayout;
            _reply = reply;
        }

        public void Clear() { _last.Clear(); }

        /// <summary>Entry from the command switch. parts[0] is "cave".</summary>
        public void Run(ulong sender, string[] parts)
        {
            if (MyAPIGateway.Multiplayer != null && !MyAPIGateway.Multiplayer.IsServer)
            {
                _reply(sender, "cave runs on the server. Voxel edits made on a client do not " +
                               "replicate, so this refuses rather than carve a hole only you can see.");
                return;
            }

            bool admin;
            try { admin = MyAPIGateway.Session.IsUserAdmin(sender); }
            catch (Exception ex) { Log.Error("cave: admin check failed", ex); admin = false; }
            if (!admin)
            {
                _reply(sender, "cave is admin only, always. It carves terrain on a shared world " +
                               "and no config setting opens it.");
                return;
            }

            if (parts.Length >= 2 && string.Equals(parts[1], "revert", StringComparison.OrdinalIgnoreCase))
            {
                Revert(sender);
                return;
            }

            double length = DefaultLength, radius = DefaultRadius;
            if (parts.Length >= 2 && !double.TryParse(parts[1], System.Globalization.NumberStyles.Float,
                                                      System.Globalization.CultureInfo.InvariantCulture, out length))
            {
                _reply(sender, "Usage: /procsys cave [length m] [radius m]   or   /procsys cave revert");
                return;
            }
            if (parts.Length >= 3 && !double.TryParse(parts[2], System.Globalization.NumberStyles.Float,
                                                      System.Globalization.CultureInfo.InvariantCulture, out radius))
            {
                _reply(sender, "Usage: /procsys cave [length m] [radius m]   or   /procsys cave revert");
                return;
            }
            // Clamped, not refused: an admin typing 5000 wants a big tunnel,
            // not a lecture, but a 5 km capsule chain is a server stall.
            length = Math.Max(5.0, Math.Min(MaxLength, length));
            radius = Math.Max(1.0, Math.Min(MaxRadius, radius));

            Carve(sender, length, radius);
        }

        // ------------------------------------------------------------------

        private void Carve(ulong sender, double length, double radius)
        {
            IMyCharacter character;
            Vector3D here, facing;
            if (!Locate(sender, out character, out here, out facing)) return;

            MyPlanet planet;
            PlanetSpec body;
            if (!Standing(here, out planet, out body))
            {
                _reply(sender, "You are not near a spawned planet. Stand on one, or within a " +
                               "few kilometres of its surface, and try again.");
                return;
            }

            // The mouth is the surface point nearest you. Up is radial, which
            // on a planet is the only "up" that means anything.
            // PositionComp, not GetPosition(): the real MyPlanet does not expose
            // GetPosition() on the concrete type, and the offline stub said it
            // did. The game's compiler caught it on 2026-09-05 (two errors, this
            // line and Standing). The stub no longer has the method.
            Vector3D centre = planet.PositionComp.GetPosition();
            Vector3D mouth = planet.GetClosestSurfacePointGlobal(ref here);
            Vector3D up = mouth - centre;
            up = up.LengthSquared() < 1.0 ? Vector3D.Up : Vector3D.Normalize(up);

            // Horizontal heading: your facing, flattened onto the ground. If you
            // are looking straight down there is no heading, so take any.
            Vector3D heading = facing - up * Vector3D.Dot(facing, up);
            if (heading.LengthSquared() < 1e-6)
            {
                // Any tangent will do. Cross with whichever world axis is
                // least parallel to up, so the cross product is never zero.
                Vector3D pick = Math.Abs(up.Y) < 0.9 ? Vector3D.Up : Vector3D.Right;
                heading = Vector3D.Cross(up, pick);
            }
            heading = Vector3D.Normalize(heading);

            double a = DescentDegrees * Math.PI / 180.0;
            Vector3D axis = Vector3D.Normalize(heading * Math.Cos(a) - up * Math.Sin(a));

            // Start one radius ABOVE the surface so the mouth is open rather
            // than a skin of ground over a tunnel. Overlap capsules by half a
            // radius so the chain reads as one bore, not a string of beads.
            Vector3D start = mouth + up * radius;
            double step = Math.Max(0.5, radius * 1.5);
            int count = (int)Math.Ceiling(length / step);

            var maps = MyAPIGateway.Session.VoxelMaps;
            var hand = maps.GetCapsuleVoxelHand();
            hand.Transform = MatrixD.Identity;
            hand.Radius = (float)radius;

            var segments = new List<Segment>(count);
            DateTime t0 = DateTime.UtcNow;
            int done = 0;
            try
            {
                for (int i = 0; i < count; i++)
                {
                    Vector3D p = start + axis * (i * step);
                    Vector3D q = start + axis * Math.Min(length, (i + 1) * step);
                    hand.A = p;
                    hand.B = q;
                    maps.CutOutShape(planet, hand);
                    segments.Add(new Segment { A = p, B = q, Radius = (float)radius });
                    done++;
                }
            }
            catch (Exception ex)
            {
                Log.Error("cave: CutOutShape threw after " + done + " of " + count + " segments", ex);
            }
            double ms = (DateTime.UtcNow - t0).TotalMilliseconds;

            _last[sender] = new Tunnel { PlanetId = planet.EntityId, Segments = segments };

            // Cylinder plus the two end caps. Arithmetic on the shape asked
            // for, not a measurement of voxels actually removed, and said so.
            double volume = Math.PI * radius * radius * length + 4.0 / 3.0 * Math.PI * radius * radius * radius;

            string name = body != null ? body.Name : planet.StorageName;
            Log.Info("cave: " + done + "/" + count + " capsules, r=" + radius.ToString("0.#") +
                     " L=" + length.ToString("0") + " on " + name + " in " + ms.ToString("0") + " ms");

            _reply(sender,
                "Carved " + done + " of " + count + " capsule segments on " + name + ".\n" +
                "  length " + length.ToString("0") + " m, radius " + radius.ToString("0.#") + " m, " +
                "descending " + DescentDegrees.ToString("0") + " degrees from your heading\n" +
                "  time    " + ms.ToString("0") + " ms on the server thread\n" +
                "  volume  about " + volume.ToString("#,0") + " m3 removed (arithmetic, not measured)\n" +
                (done < count ? "  STOPPED EARLY -- see SpaceEngineers.log for [ProcSys] ERROR\n" : "") +
                "\n" +
                "To price it: save now, then compare the size of\n" +
                "  " + planet.StorageName + ".vx2\n" +
                "in this world's save folder against the copy from before. That difference\n" +
                "is what one tunnel costs every save and every client.\n" +
                "\n" +
                "There is no revert: reload without saving to undo it.");
        }

        /// <summary>
        /// Voxel size on a planet, in metres. MyVoxelConstants.VOXEL_SIZE_IN_METRES
        /// is 1 in SE1 and is not whitelisted, so the number is here.
        /// </summary>
        public const double VoxelSize = 1.0;

        /// <summary>Extra voxels around the tunnel's box, so the rim goes too.</summary>
        public const int RevertMargin = 2;

        /// <summary>
        /// There is no revert. See the class note for the two that were tried
        /// and why filling is not one. The reply says exactly that, so nobody
        /// carves expecting to undo.
        /// </summary>
        private void Revert(ulong sender)
        {
            Tunnel t;
            bool remembered = _last.TryGetValue(sender, out t) && t.Segments != null && t.Segments.Count > 0;
            _last.Remove(sender);
            _reply(sender, (remembered ? "The last tunnel is forgotten but NOT put back. " : "") +
                           "This build has no cave revert: RevertShape does nothing visible, and the storage " +
                           "call that would work (IMyStorage.DeleteRange) is prohibited to mods by the game. " +
                           "To undo a probe, reload the world without saving.");
        }

        // ------------------------------------------------------------------

        /// <summary>Your character, where it is, and where it is looking.</summary>
        private bool Locate(ulong sender, out IMyCharacter character, out Vector3D pos, out Vector3D facing)
        {
            character = null; pos = Vector3D.Zero; facing = Vector3D.Forward;
            var players = new List<IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(players, p => p.SteamUserId == sender);
            if (players.Count == 0)
            {
                _reply(sender, "Could not find your player entity.");
                return false;
            }
            character = players[0].Character;
            if (character == null)
            {
                _reply(sender, "You must be in a character, on foot, to carve. Not from a seat.");
                return false;
            }
            var m = character.WorldMatrix;
            pos = m.Translation;
            facing = m.Forward;
            return true;
        }

        /// <summary>
        /// The spawned planet you are on or near, or null. "Near" is within
        /// half a radius of the surface: far enough that a hovering admin
        /// counts, close enough that a planet across the system does not.
        /// </summary>
        private bool Standing(Vector3D here, out MyPlanet planet, out PlanetSpec body)
        {
            planet = null; body = null;
            var layout = _getLayout != null ? _getLayout() : null;
            if (layout == null || layout.Planets == null) return false;

            double bestExcess = double.MaxValue;
            foreach (var p in layout.Planets)
            {
                if (p == null || !p.Spawned) continue;
                IMyEntity ent;
                if (!MyAPIGateway.Entities.TryGetEntityById(p.EntityId, out ent)) continue;
                var mp = ent as MyPlanet;
                if (mp == null) continue;
                if (mp.PositionComp == null) continue;
                Vector3D c = mp.PositionComp.GetPosition();
                double r = mp.MaximumRadius > 0 ? mp.MaximumRadius : p.Size * 0.5;
                double excess = (here - c).Length() - r;      // negative = inside the max radius
                if (excess < r * 0.5 && excess < bestExcess)
                {
                    bestExcess = excess; planet = mp; body = p;
                }
            }
            return planet != null;
        }
    }
}
