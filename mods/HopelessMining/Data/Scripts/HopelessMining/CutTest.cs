using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace HopelessMining
{
    /// <summary>
    /// Proof that the voxel API does something, not that it compiles.
    ///
    /// v1 of this file reported solid=0 for every command, including a plain
    /// read. It was not measuring rock and finding none: it was measuring
    /// empty air, because it aimed with IMyCharacter.AimedPoint, and that is
    /// evidently not a surface hit. A planet's bounding box covers the sky
    /// above it, so GetOverlappingWithSphere happily returned the planet for
    /// a point well clear of the ground, the read succeeded, and every voxel
    /// in it was air. Valid measurement, wrong place, and the report did not
    /// print the coordinates or the cell count, so it could not say so.
    ///
    /// v2 aims by walking the view ray in small steps and stopping at the
    /// first voxel with content, using only the read path already proven to
    /// work. It prints where it looked, how far away that was, how many
    /// cells it covered, and what AimedPoint claimed, so a wrong place can
    /// never again look like a null result.
    ///
    ///   /hm where           walk the view ray, report the first solid hit
    ///                       and what AimedPoint says. Changes nothing.
    ///   /hm read [r]        measure at the hit point. Changes nothing.
    ///   /hm null [r]        THE CONTROL. Measures twice with no operation
    ///                       between. Must report NO CHANGE. If it ever
    ///                       reports a change, the instrument is lying and
    ///                       every other number here is void.
    ///   /hm cut [r]         measure, CutOutShape, measure again.
    ///   /hm fill [r]        measure, FillInShape, measure again.
    ///   /hm harvest <mult>  set DrillHarvestMultiplier on the nearest ship
    ///                       drill, then read it back off the block.
    ///
    /// Every operation re-measures immediately AND 30 ticks later, because a
    /// queued write and a write that never happened look identical if you
    /// only look once.
    ///
    /// Nothing runs on load. Server-authoritative for anything that writes.
    /// </summary>
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class CutTest : MySessionComponentBase
    {
        private const float DefaultRadius = 1.5f;
        private const int DelayedCheckTicks = 30;

        // View-ray walk. 0.25 m steps to 150 m: 600 single-voxel reads worst
        // case, on a command you typed. Fine here, far too slow per tick.
        private const double RayStep = 0.25;
        private const double RayMax = 150.0;

        private bool _hooked;
        private int _tick;

        private bool _pending;
        private int _pendingAtTick;
        private string _pendingLabel;
        private Vector3D _pendingCenter;
        private float _pendingRadius;
        private Measurement _before;

        private readonly MyStorageData _scratch = new MyStorageData();
        private readonly MyStorageData _point = new MyStorageData();
        private readonly Dictionary<byte, int> _tally = new Dictionary<byte, int>();

        private struct Measurement
        {
            public bool Valid;
            public int Cells;
            public int Solid;
            public byte Dominant;
            public int Distinct;
            public float Fullness;
            public string VoxelName;

            public string Describe()
            {
                if (!Valid) return "INVALID (no voxel body / zero cells)";
                return "cells=" + Cells + " solid=" + Solid +
                       " fullness=" + Fullness.ToString("0.0000") +
                       " dominant=" + MaterialName(Dominant) +
                       " distinct=" + Distinct;
            }
        }

        public override void LoadData()
        {
            try
            {
                MyAPIGateway.Utilities.MessageEntered += OnMessage;
                _hooked = true;
                Log.Info("cut test v2 ready -- '/hm where' first, then '/hm null'. Nothing runs until you ask.");
            }
            catch (Exception ex)
            {
                Log.Error("CutTest.LoadData failed", ex);
            }
        }

        protected override void UnloadData()
        {
            try
            {
                if (_hooked)
                {
                    MyAPIGateway.Utilities.MessageEntered -= OnMessage;
                    _hooked = false;
                }
            }
            catch (Exception ex)
            {
                Log.Error("CutTest.UnloadData failed", ex);
            }
        }

        public override void UpdateAfterSimulation()
        {
            try
            {
                _tick++;
                if (!_pending || _tick < _pendingAtTick) return;
                _pending = false;
                Measurement late = Measure(_pendingCenter, _pendingRadius);
                Report(_pendingLabel + " [after " + DelayedCheckTicks + " ticks]",
                       _before, late, _pendingCenter, _pendingRadius);
            }
            catch (Exception ex)
            {
                Log.Error("CutTest.UpdateAfterSimulation failed", ex);
            }
        }

        // ------------------------------------------------------------------

        private void OnMessage(string text, ref bool sendToOthers)
        {
            try
            {
                if (text == null) return;
                string t = text.Trim();
                if (!t.StartsWith("/hm", StringComparison.OrdinalIgnoreCase)) return;

                sendToOthers = false;
                string[] parts = t.Split(' ');
                string cmd = parts.Length > 1 ? parts[1].ToLowerInvariant() : "help";
                string arg = parts.Length > 2 ? parts[2] : null;

                switch (cmd)
                {
                    case "where": DoWhere(); break;
                    case "read": DoSphere("read", arg, Op.None); break;
                    case "null": DoSphere("null (control)", arg, Op.None); break;
                    case "cut": DoSphere("cut", arg, Op.Cut); break;
                    case "fill": DoSphere("fill", arg, Op.Fill); break;
                    case "harvest": DoHarvest(arg); break;
                    default: Help(); break;
                }
            }
            catch (Exception ex)
            {
                Log.Error("OnMessage failed", ex);
                Say("command threw, see log");
            }
        }

        private void Help()
        {
            Say("/hm where | /hm null [r] | /hm read [r] | /hm cut [r] | /hm fill [r] | /hm harvest <mult>");
            Say("Run 'where' first, then 'null' (must say NO CHANGE).");
        }

        private enum Op { None, Cut, Fill }

        // ------------------------------------------------------------------
        // Aiming.
        // ------------------------------------------------------------------

        /// <summary>
        /// Walks the view ray until a voxel with content is found. Uses the
        /// same ReadRange path as everything else on purpose: if the read is
        /// broken, this fails visibly rather than silently aiming at sky.
        /// </summary>
        private bool FindSurface(out Vector3D hit, out double distance, out string detail)
        {
            hit = Vector3D.Zero;
            distance = -1;
            detail = "";

            var cam = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.Camera;
            if (cam == null)
            {
                detail = "no camera";
                return false;
            }

            Vector3D from = cam.Position;
            Vector3D dir = Vector3D.Normalize(cam.WorldMatrix.Forward);

            for (double d = 0.5; d <= RayMax; d += RayStep)
            {
                Vector3D probe = from + dir * d;
                byte content;
                if (!ContentAt(probe, out content)) continue;
                if (content == 0) continue;

                hit = probe;
                distance = d;
                detail = "first content=" + content + " at " + d.ToString("0.00") + "m";
                return true;
            }

            detail = "no solid voxel within " + RayMax + "m of the camera along view";
            return false;
        }

        /// <summary>Content of the single voxel containing a world point.</summary>
        private bool ContentAt(Vector3D world, out byte content)
        {
            content = 0;
            var sphere = new BoundingSphereD(world, 0.5);
            IMyVoxelBase voxel = MyAPIGateway.Session.VoxelMaps.GetOverlappingWithSphere(ref sphere);
            if (voxel == null) return false;

            IMyStorage storage = voxel.Storage;
            if (storage == null || storage.Closed) return false;

            Vector3D lbc = voxel.PositionLeftBottomCorner;
            Vector3D local = world - lbc;
            Vector3I size = storage.Size;
            Vector3I c = new Vector3I(
                Clamp((int)Math.Floor(local.X), 0, size.X - 1),
                Clamp((int)Math.Floor(local.Y), 0, size.Y - 1),
                Clamp((int)Math.Floor(local.Z), 0, size.Z - 1));

            _point.Resize(c, c);
            storage.ReadRange(_point, MyStorageDataTypeFlags.Content, 0, c, c);
            content = _point.Content(0);
            return true;
        }

        private void DoWhere()
        {
            var player = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.Player;
            if (player == null || player.Character == null) { Say("no character"); return; }

            var cam = MyAPIGateway.Session.Camera;
            Vector3D camPos = cam == null ? Vector3D.Zero : cam.Position;
            Vector3D aimed = player.Character.AimedPoint;

            Vector3D hit;
            double dist;
            string detail;
            bool found = FindSurface(out hit, out dist, out detail);

            var sb = new StringBuilder();
            sb.Append("where: camera=").Append(Fmt(camPos))
              .Append(" AimedPoint=").Append(Fmt(aimed));
            if (aimed != Vector3D.Zero && camPos != Vector3D.Zero)
                sb.Append(" (AimedPoint is ")
                  .Append(Vector3D.Distance(camPos, aimed).ToString("0.0"))
                  .Append("m from camera)");
            sb.Append("  |  raywalk: ").Append(detail);
            if (found) sb.Append(" hit=").Append(Fmt(hit));

            Log.Info(sb.ToString());
            Say(sb.ToString());

            if (found)
            {
                Measurement m = Measure(hit, DefaultRadius);
                string line = "where: sphere r=" + DefaultRadius + " at hit -> " + m.Describe() +
                              " voxel=" + m.VoxelName;
                Log.Info(line);
                Say(line);
            }
        }

        // ------------------------------------------------------------------

        private void DoSphere(string label, string arg, Op op)
        {
            float radius = DefaultRadius;
            if (arg != null && !float.TryParse(arg, out radius)) radius = DefaultRadius;
            if (radius < 0f) radius = 0f;
            if (radius > 8f) { Say("radius capped at 8"); radius = 8f; }

            Vector3D center;
            double dist;
            string detail;
            if (!FindSurface(out center, out dist, out detail))
            {
                Say("no surface: " + detail);
                Log.Info(label + ": aborted, " + detail);
                return;
            }

            Measurement before = Measure(center, radius);
            if (!before.Valid)
            {
                Say("measurement invalid at hit point -- see log");
                Log.Info(label + ": INVALID at " + Fmt(center) + " (" + detail + ")");
                return;
            }

            if (op != Op.None)
            {
                if (!IsServer()) { Say("not the server; refusing to write"); return; }

                var sphere = new BoundingSphereD(center, radius);
                IMyVoxelBase voxel = MyAPIGateway.Session.VoxelMaps.GetOverlappingWithSphere(ref sphere);
                if (voxel == null) { Say("voxel body vanished between measure and write"); return; }

                IMyVoxelShapeSphere shape = MyAPIGateway.Session.VoxelMaps.GetSphereVoxelHand();
                shape.Center = center;
                shape.Radius = radius;

                if (op == Op.Cut)
                    MyAPIGateway.Session.VoxelMaps.CutOutShape(voxel, shape);
                else
                    MyAPIGateway.Session.VoxelMaps.FillInShape(voxel, shape, before.Dominant);
            }

            Measurement immediate = Measure(center, radius);
            Report(label + " [immediate]", before, immediate, center, radius);

            _pending = true;
            _pendingAtTick = _tick + DelayedCheckTicks;
            _pendingLabel = label;
            _pendingCenter = center;
            _pendingRadius = radius;
            _before = before;
        }

        private void DoHarvest(string arg)
        {
            float mult;
            if (arg == null || !float.TryParse(arg, out mult))
            {
                Say("usage: /hm harvest <multiplier>");
                return;
            }

            var player = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.Player;
            if (player == null || player.Character == null) { Say("no character"); return; }

            Vector3D me = player.Character.WorldMatrix.Translation;
            IMyShipDrill nearest = null;
            double bestDist = double.MaxValue;

            var entities = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(entities);
            var blocks = new List<IMySlimBlock>();
            foreach (var e in entities)
            {
                var grid = e as IMyCubeGrid;
                if (grid == null) continue;
                blocks.Clear();
                grid.GetBlocks(blocks);
                for (int i = 0; i < blocks.Count; i++)
                {
                    var d = blocks[i].FatBlock as IMyShipDrill;
                    if (d == null) continue;
                    double dist = Vector3D.DistanceSquared(d.GetPosition(), me);
                    if (dist >= bestDist) continue;
                    bestDist = dist;
                    nearest = d;
                }
            }

            if (nearest == null) { Say("no ship drill found"); return; }

            float was = nearest.DrillHarvestMultiplier;
            nearest.DrillHarvestMultiplier = mult;
            float now = nearest.DrillHarvestMultiplier;

            string line = "harvest: drill " + nearest.EntityId +
                          " was=" + was.ToString("0.###") +
                          " asked=" + mult.ToString("0.###") +
                          " readback=" + now.ToString("0.###") +
                          " at " + Math.Sqrt(bestDist).ToString("0.0") + "m" +
                          (Math.Abs(now - mult) < 0.0001f
                              ? "  SETTER TOOK"
                              : "  SETTER DID NOT TAKE");
            Log.Info(line);
            Say(line);
        }

        // ------------------------------------------------------------------

        private void Report(string label, Measurement before, Measurement after,
                            Vector3D center, float radius)
        {
            var sb = new StringBuilder();
            sb.Append(label).Append(" at ").Append(Fmt(center))
              .Append(" r=").Append(radius.ToString("0.##")).Append(": ");

            if (!before.Valid || !after.Valid)
            {
                sb.Append("before[").Append(before.Describe())
                  .Append("] after[").Append(after.Describe()).Append("]");
                Log.Info(sb.ToString());
                Say(sb.ToString());
                return;
            }

            int dSolid = after.Solid - before.Solid;
            float dFull = after.Fullness - before.Fullness;

            sb.Append("cells=").Append(before.Cells)
              .Append(" mat=").Append(MaterialName(before.Dominant))
              .Append("  solid ").Append(before.Solid).Append(" -> ").Append(after.Solid)
              .Append(" (").Append(dSolid >= 0 ? "+" : "").Append(dSolid).Append(")")
              .Append("  fullness ").Append(before.Fullness.ToString("0.0000"))
              .Append(" -> ").Append(after.Fullness.ToString("0.0000"))
              .Append(" (").Append(dFull >= 0 ? "+" : "").Append(dFull.ToString("0.0000")).Append(")")
              .Append(dSolid == 0 ? "   NO CHANGE" : "   CHANGED");

            Log.Info(sb.ToString());
            Say(sb.ToString());
        }

        private static string Fmt(Vector3D v)
        {
            return "(" + v.X.ToString("0.0") + "," + v.Y.ToString("0.0") + "," + v.Z.ToString("0.0") + ")";
        }

        private static bool IsServer()
        {
            return MyAPIGateway.Multiplayer == null || MyAPIGateway.Multiplayer.IsServer;
        }

        private static void Say(string s)
        {
            try { MyAPIGateway.Utilities.ShowMessage("HopelessMining", s); }
            catch { }
        }

        private static string MaterialName(byte index)
        {
            try
            {
                MyVoxelMaterialDefinition def =
                    MyDefinitionManager.Static.GetVoxelMaterialDefinition(index);
                if (def != null) return def.Id.SubtypeName + "/" + def.MaterialTypeName;
            }
            catch
            {
            }
            return "idx" + index;
        }

        private static int Clamp(int v, int lo, int hi)
        {
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }

        /// <summary>
        /// Reads the sphere and totals what is in it. Deliberately its own
        /// copy of this logic rather than a call into Probe.cs: if the
        /// sampler and the thing checking the sampler share one routine, a
        /// bug in that routine is invisible to both.
        /// </summary>
        private Measurement Measure(Vector3D center, float radius)
        {
            var result = new Measurement();

            var sphere = new BoundingSphereD(center, Math.Max(radius, 0.5f));
            IMyVoxelBase voxel = MyAPIGateway.Session.VoxelMaps.GetOverlappingWithSphere(ref sphere);
            if (voxel == null) return result;

            IMyStorage storage = voxel.Storage;
            if (storage == null || storage.Closed) return result;

            result.VoxelName = voxel.StorageName;

            Vector3D lbc = voxel.PositionLeftBottomCorner;
            Vector3D lo = center - lbc - new Vector3D(radius + 1);
            Vector3D hi = center - lbc + new Vector3D(radius + 1);

            Vector3I size = storage.Size;
            Vector3I vmin = new Vector3I(
                Clamp((int)Math.Floor(lo.X), 0, size.X - 1),
                Clamp((int)Math.Floor(lo.Y), 0, size.Y - 1),
                Clamp((int)Math.Floor(lo.Z), 0, size.Z - 1));
            Vector3I vmax = new Vector3I(
                Clamp((int)Math.Ceiling(hi.X), 0, size.X - 1),
                Clamp((int)Math.Ceiling(hi.Y), 0, size.Y - 1),
                Clamp((int)Math.Ceiling(hi.Z), 0, size.Z - 1));
            if (vmax.X < vmin.X || vmax.Y < vmin.Y || vmax.Z < vmin.Z) return result;

            _scratch.Resize(vmin, vmax);
            storage.ReadRange(_scratch, MyStorageDataTypeFlags.ContentAndMaterial, 0, vmin, vmax);

            _tally.Clear();
            int solid = 0;
            int cells = 0;
            float r2 = radius * radius;

            Vector3I span = vmax - vmin;
            Vector3I p;
            for (p.X = 0; p.X <= span.X; p.X++)
            for (p.Y = 0; p.Y <= span.Y; p.Y++)
            for (p.Z = 0; p.Z <= span.Z; p.Z++)
            {
                Vector3D world = lbc + new Vector3D(
                    vmin.X + p.X + 0.5, vmin.Y + p.Y + 0.5, vmin.Z + p.Z + 0.5);
                if (Vector3D.DistanceSquared(world, center) > r2) continue;

                cells++;
                byte content = _scratch.Content(ref p);
                if (content == 0) continue;
                solid += content;

                byte material = _scratch.Material(ref p);
                int n;
                _tally.TryGetValue(material, out n);
                _tally[material] = n + content;
            }

            if (cells == 0) return result;

            byte dominant = 0;
            int best = 0;
            foreach (var kv in _tally)
            {
                if (kv.Value <= best) continue;
                best = kv.Value;
                dominant = kv.Key;
            }

            result.Valid = true;
            result.Cells = cells;
            result.Solid = solid;
            result.Dominant = dominant;
            result.Distinct = _tally.Count;
            result.Fullness = solid / (255f * cells);
            return result;
        }
    }
}
