// HD SCREENS START WITH GOD'S EYE RUNNING.
//
// A text panel ignores the Script attribute in its definition (only the
// multi-screen component reads it - checked in Sandbox.Game), so the HD blocks
// get their script here. Once, on the server, only on a real (not projected)
// block, and only while its Custom Data is still empty: writing the default
// [GodsEye] section is the mark that it has been done, so a player who later
// picks another script or text keeps their choice.
using System;
using Sandbox.Common.ObjectBuilders;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.GUI.TextPanel;
using VRage.ModAPI;
using VRage.ObjectBuilders;

namespace HopelessGodsEye
{
    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_TextPanel), false,
        "HopelessGodsEyeHD_Large", "HopelessGodsEyeHD_LargeWide", "HopelessGodsEyeHD_Small", "HopelessGodsEyeHD_SmallWide")]
    public class GodsEyeHdBlock : MyGameLogicComponent
    {
        public static int Started;

        public override void Init(MyObjectBuilder_EntityBase objectBuilder)
        {
            NeedsUpdate |= MyEntityUpdateEnum.BEFORE_NEXT_FRAME;
        }

        public override void UpdateOnceBeforeFrame()
        {
            try
            {
                if (MyAPIGateway.Multiplayer != null && !MyAPIGateway.Multiplayer.IsServer) return;
                var panel = Entity as IMyTextPanel;
                if (panel == null || panel.CubeGrid == null || panel.CubeGrid.Physics == null) return;
                if (!string.IsNullOrEmpty(panel.CustomData)) return;
                panel.CustomData = EyeSettings.DefaultSection();
                panel.ContentType = ContentType.SCRIPT;
                panel.Script = GodsEyeScript.Id;
                Started++;
                Credit.Log("HD screen '" + panel.CustomName + "' (" + panel.BlockDefinition.SubtypeId + ") started with God's Eye; surface " +
                           panel.SurfaceSize.X.ToString("0") + "x" + panel.SurfaceSize.Y.ToString("0") + ", texture " +
                           panel.TextureSize.X.ToString("0") + "x" + panel.TextureSize.Y.ToString("0"));
            }
            catch (Exception e) { Credit.Log("HD screen setup failed: " + e.Message); }
        }
    }
}
