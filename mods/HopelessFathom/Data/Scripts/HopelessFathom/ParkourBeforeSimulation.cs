using Sandbox.ModAPI;
using VRage.Game.Components;

namespace HopelessFathom
{
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation, -1)]
    public sealed class ParkourBeforeSimulation : MySessionComponentBase
    {
        bool m_dedicated;

        public override void LoadData()
        {
            m_dedicated = MyAPIGateway.Utilities != null && MyAPIGateway.Utilities.IsDedicated;
        }

        public override void UpdateBeforeSimulation()
        {
            if (m_dedicated) return;
            try { Parkour.BeforePhysics(); }
            catch { }
        }
    }
}