using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using VRage.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace HopelessFlora
{
    /// <summary>
    /// *** THE PROBE, BUILT WITH THE FEATURE AND NOT AFTER IT. ***
    ///
    /// Standing rule, 2026-10-10: we probe everything we create. A feature without a probe is a
    /// hope with a counter on it. `VoxelWriter.VoxelsSet` counts voxels this code DECIDED to set;
    /// it says nothing about what the engine's storage now holds.
    ///
    /// So this samples points along the strokes that were actually queued, waits, reads the voxel
    /// back, and classifies PRESENT / WRONG MATERIAL / MISSING -- per PART, because "the leaves
    /// are there and the twigs are not" is a different bug from "nothing is there".
    ///
    /// THE DELAY: `WriteRange` is a direct write rather than a request, so an immediate read would
    /// largely re-read this code's own effect. The delay is kept anyway -- the rule says every
    /// probe needs one -- and it is the only way to see whether the write SURVIVED the storage's
    /// own invalidate and any later pass over the same ground.
    /// </summary>
    public class FloraProbe
    {
        public static int DelayTicks = 45;
        public static int SamplesPerStroke = 2;
        public static int MaxChecks = 400;

        struct Want { public Vector3D At; public byte Mat; public byte Part; }

        readonly List<Want> _want = new List<Want>();
        int _due = -1;
        MyStorageData _data;

        public long Checked, Present, WrongMaterial, Missing, Unreadable;

        /// <summary>`MyVoxelConstants.VOXEL_ISO_LEVEL`, verified from VRage.Game.dll:
        /// `.field public static literal uint8 VOXEL_ISO_LEVEL = uint8(0x7F)`. Content below this
        /// is not a surface -- it is air with a number in it.</summary>
        public const byte Iso = 0x7F;

        /// <summary>Written, but came back BELOW iso: invisible in game. This is the failure a
        /// `content == 0` test is blind to, and the reason the wood vanished while the counters
        /// insisted it was present.</summary>
        public long SubIso;
        public readonly long[] PresentByPart = new long[4];
        public readonly long[] MissingByPart = new long[4];
        string _detail = "";

        public bool Armed { get { return _due >= 0; } }

        /// <summary>
        /// Arm from the strokes that were queued -- not from what the writer thinks it did.
        /// Points are taken along each capsule's axis, inside the radius, so a correct build must
        /// have material there.
        /// </summary>
        public void Arm(List<Stroke> strokes, int tick)
        {
            _want.Clear();
            Checked = Present = WrongMaterial = Missing = Unreadable = SubIso = 0;
            for (int i = 0; i < PresentByPart.Length; i++) { PresentByPart[i] = 0; MissingByPart[i] = 0; }
            _detail = "";

            int perStroke = Math.Max(1, SamplesPerStroke);
            int stride = Math.Max(1, (strokes.Count * perStroke) / Math.Max(1, MaxChecks));
            for (int i = 0; i < strokes.Count; i += stride)
            {
                var s = strokes[i];
                for (int k = 0; k < perStroke; k++)
                {
                    double t = perStroke == 1 ? 0.5 : (k + 0.5) / perStroke;
                    Vector3D at = s.A + (s.B - s.A) * t;
                    _want.Add(new Want { At = at, Mat = s.Material, Part = s.Part });
                    if (_want.Count >= MaxChecks) break;
                }
                if (_want.Count >= MaxChecks) break;
            }
            _due = tick + Math.Max(1, DelayTicks);
        }

        public bool Tick(MyPlanet planet, int tick)
        {
            if (_due < 0 || tick < _due) return false;
            _due = -1;
            if (planet == null) return false;
            var vb = planet as IMyVoxelBase;
            if (vb == null) return false;
            IMyStorage st = vb.Storage;
            if (st == null) return false;
            if (_data == null) _data = new MyStorageData();

            Vector3I size = st.Size;
            for (int i = 0; i < _want.Count; i++)
            {
                var w = _want[i];
                Checked++;
                try
                {
                    Vector3D rel = w.At - vb.PositionLeftBottomCorner;
                    var c = new Vector3I((int)Math.Floor(rel.X), (int)Math.Floor(rel.Y), (int)Math.Floor(rel.Z));
                    if (c.X < 0 || c.Y < 0 || c.Z < 0 || c.X >= size.X || c.Y >= size.Y || c.Z >= size.Z)
                    { Unreadable++; continue; }
                    _data.Resize(Vector3I.One);
                    st.ReadRange(_data, MyStorageDataTypeFlags.ContentAndMaterial, 0, c, c);
                    byte content = _data.Content(0), mat = _data.Material(0);
                    // *** THE THRESHOLD IS THE MESHER'S, NOT ZERO. CORRECTED 2026-10-10. ***
                    // This asked `content == 0`. The mesher puts a surface where content crosses
                    // VOXEL_ISO_LEVEL (127), so a voxel at content 40 is AIR on screen. Testing
                    // against 0 counted every faint sub-iso smear as PRESENT -- which is how this
                    // probe reported "375 PRESENT, 0 MISSING" for a tree that rendered 235 solid
                    // voxels, 5 of them wood. A probe that cannot fail is not a probe.
                    if (content < Iso)
                    {
                        Missing++;
                        if (w.Part < MissingByPart.Length) MissingByPart[w.Part]++;
                        if (content > 0) SubIso++;
                        if (Missing <= 2)
                            _detail = (content == 0
                                ? "empty voxel on a "
                                : "sub-iso smear (content " + content + " < " + Iso + ") on a ")
                                + Part.Name(w.Part);
                    }
                    else if (mat != w.Mat)
                    {
                        WrongMaterial++;
                        if (WrongMaterial <= 2)
                            _detail = Part.Name(w.Part) + " wanted material " + w.Mat + ", found " + mat;
                    }
                    else
                    {
                        Present++;
                        if (w.Part < PresentByPart.Length) PresentByPart[w.Part]++;
                    }
                }
                catch (Exception e) { Unreadable++; if (Unreadable <= 2) _detail = e.Message; }
            }
            return true;
        }

        public string Report()
        {
            if (Checked == 0) return "probe: nothing read back yet";
            return "probe: " + Checked + " points read " + DelayTicks + " ticks after the write -> "
                 + Present + " PRESENT, " + WrongMaterial + " wrong material, " + Missing
                 + " MISSING, " + Unreadable + " unreadable"
                 + (SubIso > 0
                    ? (" *** " + SubIso + " SUB-ISO: written but under " + Iso
                       + ", so INVISIBLE -- too thin to exist on a 1 m lattice ***") : "")
                 + " | present by part: trunk " + PresentByPart[0] + " branch " + PresentByPart[1]
                 + " twig " + PresentByPart[2] + " leaf " + PresentByPart[3]
                 + " | missing by part: trunk " + MissingByPart[0] + " branch " + MissingByPart[1]
                 + " twig " + MissingByPart[2] + " leaf " + MissingByPart[3]
                 + " | WOOD present " + (PresentByPart[0] + PresentByPart[1] + PresentByPart[2])
                 + " of " + (PresentByPart[0] + PresentByPart[1] + PresentByPart[2]
                           + MissingByPart[0] + MissingByPart[1] + MissingByPart[2])
                 + ((PresentByPart[0] + PresentByPart[1] + PresentByPart[2]) * 4
                     < (MissingByPart[0] + MissingByPart[1] + MissingByPart[2])
                    ? "  *** THE WOOD IS NOT THERE. the skeleton is below the ~1 m solid-thickness"
                      + " floor; this is a tree only in the stroke list ***" : "")
                 + (_detail.Length > 0 ? ("; " + _detail) : "");
        }
    }
}
