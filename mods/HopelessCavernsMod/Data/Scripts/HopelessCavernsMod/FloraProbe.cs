using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using VRage.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** DID THE PLANT ACTUALLY LAND? READ THE VOXEL BACK AND SAY. ***
    ///
    /// Owner, 2026-10-10: *"can you see flora at all? if not it needs a probe. this should have
    /// been obvious and I need it to be a rule. we probe everything we create."*
    ///
    /// He is right and the answer was no. Every flora measurement this session was offline, and
    /// offline `MyDefinitionManager` does not exist, so `CaveFlora.MaterialOf` returns 255 and a
    /// placed plant is indistinguishable from a rejected one. Three separate flora defects today
    /// were found only by elimination -- an uncounted `continue`, a guard threshold the caller
    /// landed on exactly, a starved queue -- and NONE of them would have survived a probe that
    /// asked the one question that matters: is there a plant in the voxel or not?
    ///
    /// *** WHAT MAKES THIS A PROBE AND NOT A COUNTER. ***
    /// `Grown++` counts intentions. `RequestVoxelOperationElipsoid` is a REQUEST -- it returns
    /// before the voxel changes -- so counting calls proves nothing about the world. This records
    /// the seat and the material it asked for, waits, then does a one-voxel `ReadRange` and
    /// compares. A plant that was requested and did not appear shows up as `MISSING`, and a plant
    /// that appeared as the wrong material shows up as `WRONG`.
    ///
    /// *** THE DELAY IS THE OWNER'S STANDING RULE. *** "Every probe needs a delay" -- no readings
    /// at load, and none in the same tick as the write. `DelayTicks` is a full second by default.
    ///
    /// Sampled, not exhaustive: one in `SampleEvery` plants is checked, because the point is to
    /// know whether placement works, not to re-read every plant.
    /// </summary>
    public static class FloraProbe
    {
        public static bool Enabled = true;

        /// <summary>Ticks between the fill request and the readback. Never zero.</summary>
        public static int DelayTicks = 60;

        /// <summary>Check one plant in this many. 1 checks all of them.</summary>
        public static int SampleEvery = 8;

        /// <summary>Hard cap on outstanding checks, so a stall cannot grow a list forever.</summary>
        public static int MaxPending = 256;

        public static long Requested, Checked, Correct, WrongMaterial, Missing, Unreadable, Dropped;

        struct Pending { public Vector3 Seat; public byte Want; public int Due; }
        static readonly List<Pending> _pending = new List<Pending>();
        static MyStorageData _data;
        static long _seen;
        static string _lastDetail = "";

        public static void Forget()
        {
            _pending.Clear(); _data = null; _seen = 0; _lastDetail = "";
            Requested = Checked = Correct = WrongMaterial = Missing = Unreadable = Dropped = 0;
        }

        /// <summary>
        /// Record that a plant was REQUESTED at this seat with this material. Called from the
        /// point that issues the fill, so nothing can be counted that was not actually asked for.
        /// </summary>
        public static void Expect(ref Vector3 seat, byte material, int tick)
        {
            if (!Enabled || material == 255) return;
            Requested++;
            if ((++_seen % Math.Max(1, SampleEvery)) != 0) return;
            if (_pending.Count >= MaxPending) { Dropped++; return; }
            _pending.Add(new Pending { Seat = seat, Want = material, Due = tick + Math.Max(1, DelayTicks) });
        }

        /// <summary>
        /// Read back whatever is due. One voxel per check, material only.
        /// </summary>
        public static void Tick(MyPlanet planet, Vector3D centre, int tick)
        {
            if (!Enabled || _pending.Count == 0 || planet == null) return;
            var vb = planet as IMyVoxelBase;
            if (vb == null) return;
            IMyStorage st = vb.Storage;
            if (st == null) return;
            if (_data == null) _data = new MyStorageData();

            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                var pz = _pending[i];
                if (tick < pz.Due) continue;
                _pending.RemoveAt(i);
                Checked++;
                try
                {
                    Vector3D w = centre + (Vector3D)pz.Seat;
                    Vector3D rel = w - vb.PositionLeftBottomCorner;
                    var cell = new Vector3I((int)Math.Floor(rel.X), (int)Math.Floor(rel.Y), (int)Math.Floor(rel.Z));
                    Vector3I size = st.Size;
                    if (cell.X < 0 || cell.Y < 0 || cell.Z < 0
                     || cell.X >= size.X || cell.Y >= size.Y || cell.Z >= size.Z) { Unreadable++; continue; }

                    _data.Resize(Vector3I.One);
                    st.ReadRange(_data, MyStorageDataTypeFlags.ContentAndMaterial, 0, cell, cell);
                    byte content = _data.Content(0);
                    byte mat = _data.Material(0);

                    if (content == 0) { Missing++; if (Missing <= 3) _lastDetail = "empty voxel at a seat"; }
                    else if (mat == pz.Want) Correct++;
                    else
                    {
                        WrongMaterial++;
                        if (WrongMaterial <= 3) _lastDetail = "wanted material " + pz.Want + ", found " + mat;
                    }
                }
                catch (Exception e) { Unreadable++; if (Unreadable <= 2) _lastDetail = e.Message; }
            }
        }

        public static string Report()
        {
            if (!Enabled) return "floraprobe: off";
            return "floraprobe: " + Requested + " requested, " + Checked + " read back after "
                 + DelayTicks + " ticks -> " + Correct + " PRESENT, " + WrongMaterial + " wrong material, "
                 + Missing + " MISSING, " + Unreadable + " unreadable, " + _pending.Count + " pending"
                 + (Dropped > 0 ? (", " + Dropped + " unsampled") : "")
                 + (_lastDetail.Length > 0 ? ("; " + _lastDetail) : "")
                 + " | materials: " + CaveFlora.Report;
        }
    }
}
