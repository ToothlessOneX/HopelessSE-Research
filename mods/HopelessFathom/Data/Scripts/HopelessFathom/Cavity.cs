using System;
using Sandbox.Game.Entities;
using VRage.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace HopelessFathom
{
    /// <summary>
    /// *** IS THIS POINT OPEN SPACE, OR IS IT ROCK? ***
    ///
    /// Owner, 2026-10-04: "We also need to be able to flood caverns that are underwater ...
    /// because the water magically disappears and when that happens the player drops out of the
    /// water and dies in survival."
    ///
    /// THE BUG WAS ONE LINE, AND IT WAS DELIBERATE. `Hydro.IsWet` reads:
    ///
    ///     return pointRadius >= groundRadius &amp;&amp; pointRadius &lt;= waterRadius;
    ///
    /// and its comment calls the first half "the cave guarantee": a point below the terrain
    /// surface has rock above it, not water. That is TRUE OF SOLID ROCK and FALSE OF A CAVERN,
    /// and radii cannot tell the two apart -- both are "below the surface". So a cavern under the
    /// sea came back dry: no depth, no buoyancy, no fog, and a player who had been swimming
    /// suddenly had nothing holding him up. In survival that is a fall and a death.
    ///
    /// Rock and void are a VOXEL question, so this asks the voxels.
    ///
    /// *** IT FAILS CLOSED. *** Every failure path -- no planet, no storage, a throw, a read
    /// that returns nothing -- answers "rock". Answering "open" on a failed read would flood the
    /// interior of the planet below sea level, which is far worse than the bug being fixed. A
    /// broken probe therefore restores exactly today's behaviour and nothing more.
    ///
    /// This only reads voxels and has no dependency on the system that created them. A void
    /// carved by any source can be detected here because the query is about voxel state.
    /// </summary>
    public static class Cavity
    {
        /// <summary>
        /// Below this voxel content a cell counts as open water rather than rock. Voxel content
        /// is 0 (empty) to 255 (solid); the engine's own surface sits near the middle, so a
        /// conservative threshold keeps the rock face solid and only floods real space.
        /// </summary>
        public static byte OpenBelow = 96;

        /// <summary>Set false to restore the pure-radius rule exactly as it was.</summary>
        public static bool Enabled = true;

        public static long Reads, Hits, Opens;
        public static string LastError = "";

        /// <summary>
        /// WHY the last answer was what it was. `open=False` on its own cannot be acted on: a
        /// solid voxel and a failed read look identical from outside, and the first vanish report
        /// printed exactly that and left the cause invisible.
        /// </summary>
        public static string LastReason = "not asked";

        // One-cell cache. The player does not leave a 1 m voxel every tick, and standing still
        // must not cost a storage read per frame.
        static Vector3I s_at;
        static bool s_have, s_open;
        static MyStorageData s_data;

        public static bool OpenAt(MyPlanet planet, Vector3D world)
        {
            if (!Enabled) { LastReason = "disabled"; return false; }
            if (planet == null) { LastReason = "no planet"; return false; }
            try
            {
                var vb = planet as IMyVoxelBase;
                if (vb == null) { LastReason = "not a voxel base"; return false; }
                IMyStorage st = vb.Storage;
                if (st == null) { LastReason = "no storage"; return false; }

                Vector3D rel = world - vb.PositionLeftBottomCorner;
                var c = new Vector3I((int)Math.Floor(rel.X), (int)Math.Floor(rel.Y), (int)Math.Floor(rel.Z));

                if (s_have && c == s_at) { Hits++; LastReason = "cached " + (s_open ? "open" : "solid"); return s_open; }

                Vector3I size = st.Size;
                if (c.X < 0 || c.Y < 0 || c.Z < 0) { LastReason = "coord " + c + " negative"; return false; }
                if (c.X >= size.X || c.Y >= size.Y || c.Z >= size.Z)
                { LastReason = "coord " + c + " outside storage " + size; return false; }

                if (s_data == null) s_data = new MyStorageData();
                s_data.Resize(Vector3I.One);
                st.ReadRange(s_data, MyStorageDataTypeFlags.Content, 0, c, c);
                Reads++;

                var zero = Vector3I.Zero;
                byte content = s_data.Content(s_data.ComputeLinear(ref zero));
                s_open = content < OpenBelow;
                LastReason = "content=" + content + (s_open ? " < " : " >= ") + OpenBelow;
                s_at = c; s_have = true;
                if (s_open) Opens++;
                return s_open;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                LastReason = "threw: " + e.Message;
                return false;                       // FAIL CLOSED
            }
        }

        public static void Forget()
        {
            s_have = false; s_data = null; Reads = Hits = Opens = 0; LastError = "";
            LastReason = "not asked";
        }

        public static string Report()
        {
            return "cavity: " + (Enabled ? "on" : "OFF") + ", open below " + OpenBelow
                 + "; reads " + Reads + ", cache hits " + Hits + ", open " + Opens
                 + "; last answer: " + LastReason
                 + (LastError.Length > 0 ? ("; last error: " + LastError) : "");
        }
    }
}
