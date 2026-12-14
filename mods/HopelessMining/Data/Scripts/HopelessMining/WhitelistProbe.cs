using System;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Weapons;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace HopelessMining
{
    /// <summary>
    /// This file exists to be COMPILED, not to be run.
    ///
    /// Every member the "correct-after" design would depend on is referenced
    /// once below, behind a flag that is false and is never set true. The
    /// game's own script compiler and whitelist check then answer, in the
    /// ten seconds it takes to load a world, a question that no amount of
    /// reading the DLLs can settle: whether a mod is ALLOWED to call these,
    /// not merely whether they exist.
    ///
    /// If the world loads with no script error, every member here is
    /// callable from a mod, and design A is on the table.
    ///
    /// If the world does not load, SpaceEngineers.log names the member that
    /// was refused. That is the result -- write it down, then delete this
    /// file alone and reload; Probe.cs will still run and still log
    /// materials.
    ///
    /// Nothing in here touches the world. AlwaysFalse is a static readonly
    /// field rather than a const on purpose: a const would let the compiler
    /// drop the branch, and a dropped branch is a question not asked.
    /// </summary>
    public static class WhitelistProbe
    {
        private static readonly bool AlwaysFalse = false;

        public static void NeverCallThis(IMyShipDrill drill, IMyVoxelBase voxel,
                                         IMyCharacter character, Vector3D center)
        {
            if (!AlwaysFalse) return;

            // --- Q1: can a mod scale a ship drill's yield at run time? ---
            // This is the lever that makes rock give less per cut without
            // touching the cut itself.
            float harvest = drill.DrillHarvestMultiplier;
            drill.DrillHarvestMultiplier = harvest;

            float power = drill.PowerConsumptionMultiplier;
            drill.PowerConsumptionMultiplier = power;

            // --- Q2: can a mod build a voxel shape and cut or refill with it? ---
            // This is the whole of design A. GetSphereVoxelHand gives the
            // shape; CutOutShape takes more away for soil; FillInShape puts
            // some back for rock.
            IMyVoxelShapeSphere shape = MyAPIGateway.Session.VoxelMaps.GetSphereVoxelHand();
            shape.Center = center;
            shape.Radius = 1.0f;

            MyAPIGateway.Session.VoxelMaps.CutOutShape(voxel, shape);
            MyAPIGateway.Session.VoxelMaps.FillInShape(voxel, shape, 0);
            MyAPIGateway.Session.VoxelMaps.PaintInShape(voxel, shape, 0);
            MyAPIGateway.Session.VoxelMaps.RevertShape(voxel, shape);

            // --- Q3: can a mod write voxels directly? ---
            // The fallback if the shape API is refused or too coarse.
            IMyStorage storage = voxel.Storage;
            var data = new MyStorageData();
            Vector3I a = Vector3I.Zero;
            Vector3I b = Vector3I.One;
            data.Resize(a, b);
            storage.ReadRange(data, MyStorageDataTypeFlags.ContentAndMaterial, 0, a, b);
            storage.WriteRange(data, MyStorageDataTypeFlags.ContentAndMaterial, a, b, true, true);
            storage.NotifyRangeChanged(ref a, ref b, MyStorageDataTypeFlags.ContentAndMaterial);

            // --- Q4: is the hand drill reachable at all? ---
            // The seed pack listed this as an open question and searched for
            // the wrong namespace. The type is Sandbox.ModAPI.Weapons.
            // IMyHandDrill, and it declares no members of its own -- it is a
            // marker over IMyEntity. So the most a mod can do here is notice
            // that one is equipped and where it is pointing. There is no
            // hand-drill equivalent of DrillHarvestMultiplier.
            IMyEntity tool = character.EquippedTool;
            IMyHandDrill hand = tool as IMyHandDrill;
            if (hand != null)
            {
                MatrixD m = hand.WorldMatrix;
                Log.Debug("hand drill at " + m.Translation);
            }

            // --- Q5: is the engine's own coord conversion available? ---
            // Probe.cs deliberately does this arithmetic by hand instead.
            // If this is allowed, the hand-rolled version can be replaced by
            // the engine's and stop being a thing that can quietly be wrong.
            Vector3D lbc = voxel.PositionLeftBottomCorner;
            Vector3D world = center;
            Vector3I coord;
            MyVoxelCoordSystems.WorldPositionToVoxelCoord(lbc, ref world, out coord);
            Log.Debug("coord " + coord);
        }
    }
}
