// API probe for HopelessGate: every engine call the design depends on, compiled against the game's
// assemblies and scanned against the decoded whitelist. Not shipped.
using System;
using System.Collections.Generic;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;
using VRageRender;

namespace GateProbe
{
    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_UpgradeModule), false, "HopelessGate_Large")]
    public class GateLogic : MyGameLogicComponent
    {
        IMyFunctionalBlock m_block;
        MyEntity3DSoundEmitter m_sound;
        public override void Init(MyObjectBuilder_EntityBase ob)
        {
            m_block = (IMyFunctionalBlock)Entity;
            NeedsUpdate |= MyEntityUpdateEnum.BEFORE_NEXT_FRAME | MyEntityUpdateEnum.EACH_FRAME;
        }
        public override void UpdateOnceBeforeFrame()
        {
            m_sound = new MyEntity3DSoundEmitter((MyEntity)Entity);
            m_sound.PlaySound(new MySoundPair("HopelessGate_Open"));
            var b = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlButton, IMyUpgradeModule>("HopelessGate_Dial");
            b.Title = MyStringId.GetOrCompute("Dial"); b.Action = blk => { };
            MyAPIGateway.TerminalControls.AddControl<IMyUpgradeModule>(b);
            var t = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlTextbox, IMyUpgradeModule>("HopelessGate_Address");
            MyAPIGateway.TerminalControls.AddControl<IMyUpgradeModule>(t);
        }
        public override void UpdateAfterSimulation()
        {
            // the surface: an oriented billboard disc, additive
            var m = Entity.WorldMatrix;
            MyTransparentGeometry.AddBillboardOriented(MyStringId.GetOrCompute("HopelessGate_Surface"), Color.White.ToVector4(), m.Translation, m.Left, m.Up, 5f, MyBillboard.BlendTypeEnum.AdditiveBottom);
            MyTransparentGeometry.AddPointBillboard(MyStringId.GetOrCompute("HopelessGate_Glow"), Color.White.ToVector4(), m.Translation, 6f, 0f);
            // who is inside the ring
            var box = new BoundingBoxD(m.Translation - 5, m.Translation + 5);
            var found = new List<MyEntity>();
            MyGamePruningStructure.GetTopMostEntitiesInBox(ref box, found, MyEntityQueryType.Dynamic);
            var hits = MyAPIGateway.Entities.GetTopMostEntitiesInBox(ref box);
        }
        public static void Send(IMyCubeGrid grid, IMyCharacter ch, MatrixD to, long playerId, Vector3D at)
        {
            var group = grid.GetGridGroup(GridLinkTypeEnum.Physical);
            var grids = group.GetGrids(new List<IMyCubeGrid>());
            grid.Teleport(to);                          // moves the whole physical group, children, velocities
            ch.Teleport(to);
            ch.SetWorldMatrix(to);
            MyVisualScriptLogicProvider.SetPlayersPosition(playerId, at);
            var aabb = grid.WorldAABB; var size = grid.GridSizeEnum; var lv = grid.Physics.LinearVelocity;
            MyVisualScriptLogicProvider.CreateParticleEffectAtPosition("HopelessGate_Burst", at);
            MyVisualScriptLogicProvider.PlaySingleSoundAtPosition("HopelessGate_Close", at);
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(48121, (id, data, sender, fromServer) => { });
            MyAPIGateway.Multiplayer.SendMessageToServer(48121, new byte[1]);
            MyAPIGateway.Multiplayer.SendMessageTo(48121, new byte[1], 0);
            var bytes = MyAPIGateway.Utilities.SerializeToBinary(new GateMsg());
            var back = MyAPIGateway.Utilities.SerializeFromBinary<GateMsg>(bytes);
            MyAPIGateway.PrefabManager.SpawnPrefab(new List<IMyCubeGrid>(), "HopelessGate_Ancient", at, Vector3.Forward, Vector3.Up, Vector3.Zero, Vector3.Zero, "HopelessGalaxies:G1", SpawningOptions.None, true, null);
            var safe = MyAPIGateway.Entities.FindFreePlace(at, 50f, 20, 5, 1f);
            var ob = MyAPIGateway.Entities.CreateFromObjectBuilderParallel(grid.GetObjectBuilder(), true);
            MyAPIGateway.Utilities.ShowNotification("dial", 2000);
            var gps = MyAPIGateway.Session.GPS.Create("Gate", "", at, true);
            MyAPIGateway.Session.GPS.AddGps(playerId, gps);
            float interference; var gravity = MyAPIGateway.Physics.CalculateNaturalGravityAt(at, out interference);
            var planet = MyGamePruningStructure.GetClosestPlanet(at);
        }
    }
    [ProtoBuf.ProtoContract] public class GateMsg { [ProtoBuf.ProtoMember(1)] public long Gate; [ProtoBuf.ProtoMember(2)] public string Address; }
}
