using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Weapons;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace HopelessMining
{
    /// <summary>
    /// Read probe, v2. Does nothing to the world.
    ///
    /// v1 compiled, loaded, tracked 36 drills and logged not one sample,
    /// because none of those drills were ever switched on. That is a fair
    /// result but a useless one, and it was impossible to tell from the log
    /// whether the sampler was running and finding nothing or not running at
    /// all. A probe that is silent when nothing happens cannot tell you it is
    /// alive. That was a flaw in the probe, not in the world.
    ///
    /// v2 fixes it:
    ///   * a heartbeat every five seconds, always, saying how many drills
    ///     are tracked, how many are on, and how many were sampled,
    ///   * the equipped HAND drill is sampled too, so a test needs a player
    ///     and a drill and nothing else -- no ship, no power, no ownership,
    ///   * counters for cells read per second, which is the cost number the
    ///     per-tick question turns on.
    ///
    /// Whitelist status as of the 14:19 world load on 2026-09-05: the mod
    /// compiled with WhitelistProbe.cs present and no script errors, so
    /// every member referenced there is callable from a mod. IMyHandDrill
    /// included, which is why it is used directly below now.
    /// </summary>
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class MiningProbe : MySessionComponentBase
    {
        // Vanilla ship-drill cutout geometry.
        // [checked: CubeBlocks_Tools.sbc, 2026-09-05]
        private const float LargeCutOutRadius = 1.9f;
        private const float LargeCutOutOffset = 2.8f;
        private const float SmallCutOutRadius = 1.3f;
        private const float SmallCutOutOffset = 0.6f;

        // Hand-drill cutout geometry.
        // [estimate] NOT in HandItems.sbc -- that file carries SpeedMultiplier,
        // DistanceMultiplier and a ParticleOffset of Z=-0.72, but no cutout
        // radius or offset at all. The real values are baked into
        // MyHandDrill's constructor, which is not readable from the metadata
        // and not whitelisted. These two numbers are a guess and are logged
        // as a guess. Dial them until the sampled material matches what you
        // actually see crumbling, then they stop being a guess.
        private const float HandCutOutRadius = 0.5f;
        private const float HandCutOutOffset = 1.3f;

        private const int TicksPerSample = 60;      // about 1 second
        private const int TicksPerHeartbeat = 300;  // about 5 seconds

        // The hand-drill line goes to the HUD so you can read it while you
        // are holding the trigger. Ship drills go to the log only: with 36
        // of them in a world, the HUD is unreadable.
        private const bool HandDrillOnHud = true;

        private readonly HashSet<IMyShipDrill> _drills = new HashSet<IMyShipDrill>();
        private readonly List<IMySlimBlock> _blockScratch = new List<IMySlimBlock>();
        private readonly MyStorageData _voxelScratch = new MyStorageData();
        private readonly Dictionary<byte, int> _tally = new Dictionary<byte, int>();

        private int _tick;
        private int _heartbeat;
        private bool _hooked;

        // Counters, reset each heartbeat.
        private int _enabledSeen;
        private int _workingSeen;
        private int _sampled;
        private int _cellsRead;
        private int _handSamples;

        public override void LoadData()
        {
            try
            {
                MyAPIGateway.Entities.OnEntityAdd += OnEntityAdd;
                _hooked = true;
                Log.Info("probe v2 loaded; heartbeat every " + TicksPerHeartbeat + " ticks");
            }
            catch (Exception ex)
            {
                Log.Error("LoadData failed", ex);
            }
        }

        protected override void UnloadData()
        {
            try
            {
                if (_hooked)
                {
                    MyAPIGateway.Entities.OnEntityAdd -= OnEntityAdd;
                    _hooked = false;
                }

                _drills.Clear();
                Log.Info("probe unloaded");
            }
            catch (Exception ex)
            {
                Log.Error("UnloadData failed", ex);
            }
        }

        // ------------------------------------------------------------------
        // Tracking which ship drills exist.
        // ------------------------------------------------------------------

        private void OnEntityAdd(IMyEntity entity)
        {
            try
            {
                var grid = entity as IMyCubeGrid;
                if (grid == null) return;

                grid.OnBlockAdded += OnBlockAdded;
                grid.OnBlockRemoved += OnBlockRemoved;
                grid.OnMarkForClose += OnGridClose;

                _blockScratch.Clear();
                grid.GetBlocks(_blockScratch);
                for (int i = 0; i < _blockScratch.Count; i++)
                    TrackIfDrill(_blockScratch[i]);
                _blockScratch.Clear();
            }
            catch (Exception ex)
            {
                Log.Error("OnEntityAdd failed", ex);
            }
        }

        private void OnGridClose(IMyEntity entity)
        {
            try
            {
                var grid = entity as IMyCubeGrid;
                if (grid == null) return;

                grid.OnBlockAdded -= OnBlockAdded;
                grid.OnBlockRemoved -= OnBlockRemoved;
                grid.OnMarkForClose -= OnGridClose;

                _blockScratch.Clear();
                grid.GetBlocks(_blockScratch);
                for (int i = 0; i < _blockScratch.Count; i++)
                {
                    var drill = _blockScratch[i].FatBlock as IMyShipDrill;
                    if (drill != null) _drills.Remove(drill);
                }
                _blockScratch.Clear();
            }
            catch (Exception ex)
            {
                Log.Error("OnGridClose failed", ex);
            }
        }

        private void OnBlockAdded(IMySlimBlock block)
        {
            try { TrackIfDrill(block); }
            catch (Exception ex) { Log.Error("OnBlockAdded failed", ex); }
        }

        private void OnBlockRemoved(IMySlimBlock block)
        {
            try
            {
                var drill = block.FatBlock as IMyShipDrill;
                if (drill != null) _drills.Remove(drill);
            }
            catch (Exception ex)
            {
                Log.Error("OnBlockRemoved failed", ex);
            }
        }

        private void TrackIfDrill(IMySlimBlock block)
        {
            var drill = block.FatBlock as IMyShipDrill;
            if (drill == null) return;
            _drills.Add(drill);
        }

        // ------------------------------------------------------------------
        // Sampling.
        // ------------------------------------------------------------------

        public override void UpdateAfterSimulation()
        {
            try
            {
                _heartbeat++;
                _tick++;

                if (_tick >= TicksPerSample)
                {
                    _tick = 0;
                    SampleShipDrills();
                    SampleHandDrill();
                }

                if (_heartbeat >= TicksPerHeartbeat)
                {
                    _heartbeat = 0;
                    Beat();
                }
            }
            catch (Exception ex)
            {
                Log.Error("UpdateAfterSimulation failed", ex);
            }
        }

        /// <summary>
        /// Always logs, even when everything is zero. Silence in the log
        /// should mean the component is not running, and nothing else.
        /// </summary>
        private void Beat()
        {
            var sb = new StringBuilder();
            sb.Append("heartbeat: drills=").Append(_drills.Count)
              .Append(" enabled=").Append(_enabledSeen)
              .Append(" working=").Append(_workingSeen)
              .Append(" sampled=").Append(_sampled)
              .Append(" handSamples=").Append(_handSamples)
              .Append(" cellsRead=").Append(_cellsRead);

            if (_drills.Count > 0 && _workingSeen == 0)
                sb.Append("  (drills tracked but none running -- turn one on, or use a hand drill)");

            Log.Info(sb.ToString());

            _enabledSeen = 0;
            _workingSeen = 0;
            _sampled = 0;
            _handSamples = 0;
            _cellsRead = 0;
        }

        private void SampleShipDrills()
        {
            if (_drills.Count == 0) return;

            foreach (var drill in _drills)
            {
                if (drill == null || drill.Closed || drill.MarkedForClose) continue;
                if (!drill.Enabled) continue;
                _enabledSeen++;
                if (!drill.IsWorking) continue;
                _workingSeen++;

                bool large = drill.CubeGrid != null &&
                             drill.CubeGrid.GridSizeEnum == MyCubeSize.Large;
                float radius = large ? LargeCutOutRadius : SmallCutOutRadius;
                float offset = large ? LargeCutOutOffset : SmallCutOutOffset;

                MatrixD m = drill.WorldMatrix;
                Vector3D center = m.Translation + m.Forward * offset;

                string line = Sample(center, radius,
                                     "shipdrill " + drill.EntityId + (large ? " [large]" : " [small]"));
                if (line != null)
                {
                    _sampled++;
                    Log.Info(line);
                }
            }
        }

        private void SampleHandDrill()
        {
            try
            {
                // Local player only. This is a read probe; there is no reason
                // to walk every player on a server to log something.
                if (MyAPIGateway.Session == null) return;
                var player = MyAPIGateway.Session.Player;
                if (player == null) return;

                IMyCharacter character = player.Character;
                if (character == null) return;

                IMyEntity tool = character.EquippedTool;
                if (tool == null) return;

                var hand = tool as IMyHandDrill;
                if (hand == null) return;

                MatrixD m = hand.WorldMatrix;
                Vector3D center = m.Translation + m.Forward * HandCutOutOffset;

                string line = Sample(center, HandCutOutRadius,
                                     "handdrill [r=" + HandCutOutRadius.ToString("0.00") +
                                     " off=" + HandCutOutOffset.ToString("0.00") + " both estimates]");
                if (line == null) return;

                _handSamples++;
                if (HandDrillOnHud) Log.Notify(line, 1200);
                else Log.Info(line);
            }
            catch (Exception ex)
            {
                Log.Error("SampleHandDrill failed", ex);
            }
        }

        private static int Clamp(int v, int lo, int hi)
        {
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }

        /// <summary>
        /// Reads the voxel sphere at <paramref name="center"/> and returns a
        /// one-line description of what is in it, or null if there is no
        /// voxel body there at all.
        /// </summary>
        private string Sample(Vector3D center, float radius, string label)
        {
            var sphere = new BoundingSphereD(center, radius);
            IMyVoxelBase voxel = MyAPIGateway.Session.VoxelMaps.GetOverlappingWithSphere(ref sphere);
            if (voxel == null) return null;

            IMyStorage storage = voxel.Storage;
            if (storage == null || storage.Closed) return null;

            // Voxel storage is axis-aligned in world space and one voxel is
            // one metre at LOD 0, so storage coordinates are the world offset
            // from the map's left-bottom corner, floored.
            //
            // MyVoxelCoordSystems turned out to be whitelisted after all, so
            // this can be swapped for the engine's own conversion once the
            // numbers below have been confirmed correct against known ground.
            // Not swapping it yet: two unverified things at once is how you
            // end up unable to tell which one is wrong.
            Vector3D lbc = voxel.PositionLeftBottomCorner;
            Vector3D lo = center - lbc - new Vector3D(radius);
            Vector3D hi = center - lbc + new Vector3D(radius);

            Vector3I size = storage.Size;
            Vector3I vmin = new Vector3I(
                Clamp((int)Math.Floor(lo.X), 0, size.X - 1),
                Clamp((int)Math.Floor(lo.Y), 0, size.Y - 1),
                Clamp((int)Math.Floor(lo.Z), 0, size.Z - 1));
            Vector3I vmax = new Vector3I(
                Clamp((int)Math.Ceiling(hi.X), 0, size.X - 1),
                Clamp((int)Math.Ceiling(hi.Y), 0, size.Y - 1),
                Clamp((int)Math.Ceiling(hi.Z), 0, size.Z - 1));
            if (vmax.X < vmin.X || vmax.Y < vmin.Y || vmax.Z < vmin.Z) return null;

            _voxelScratch.Resize(vmin, vmax);
            storage.ReadRange(_voxelScratch, MyStorageDataTypeFlags.ContentAndMaterial, 0, vmin, vmax);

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
                byte content = _voxelScratch.Content(ref p);
                if (content == 0) continue;

                solid += content;
                byte material = _voxelScratch.Material(ref p);
                int n;
                _tally.TryGetValue(material, out n);
                _tally[material] = n + content;
            }

            _cellsRead += cells;
            if (cells == 0) return null;

            byte dominant = 0;
            int best = 0;
            foreach (var kv in _tally)
            {
                if (kv.Value <= best) continue;
                best = kv.Value;
                dominant = kv.Key;
            }

            if (best == 0)
                return label + ": empty air (cells=" + cells + ", voxel=" + voxel.StorageName + ")";

            string subtype = "?";
            string typeName = "?";
            string ore = "?";
            string ratio = "?";
            try
            {
                MyVoxelMaterialDefinition def =
                    MyDefinitionManager.Static.GetVoxelMaterialDefinition(dominant);
                if (def != null)
                {
                    subtype = def.Id.SubtypeName;
                    typeName = def.MaterialTypeName;
                    ore = def.MinedOre;
                    ratio = def.MinedOreRatio.ToString("0.##");
                }
            }
            catch (Exception ex)
            {
                Log.Error("material lookup failed for index " + dominant, ex);
            }

            // 255 is a wholly solid voxel, so this is the fraction of the
            // sphere that is rock rather than air. It is the number any
            // correction step has to work in.
            float fullness = solid / (255f * cells);

            var sb = new StringBuilder();
            sb.Append(label)
              .Append(" mat=").Append(subtype)
              .Append(" type=").Append(typeName)
              .Append(" ore=").Append(ore)
              .Append(" oreRatio=").Append(ratio)
              .Append(" idx=").Append(dominant)
              .Append(" distinct=").Append(_tally.Count)
              .Append(" fullness=").Append(fullness.ToString("0.000"))
              .Append(" cells=").Append(cells)
              .Append(" voxel=").Append(voxel.StorageName);
            return sb.ToString();
        }
    }
}
