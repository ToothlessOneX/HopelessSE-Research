using System;
using Sandbox.ModAPI;
using System.Collections.Generic;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessFathom
{
    /// <summary>Prevents atmospheric oxygen from replenishing a suit under Fathom water.</summary>
    public sealed class FathomOxygenProvider : IMyOxygenProvider
    {
        static FathomOxygenProvider s_provider;
        static bool s_failed;
        sealed class RoomSample
        {
            public Vector3D Position;
            public double ExpiresAt;
            public bool Airtight;
        }
        static readonly Dictionary<long, RoomSample> s_rooms = new Dictionary<long, RoomSample>();

        public static void Register()
        {
            if (s_provider != null || s_failed || MyAPIGateway.Session == null) return;
            var oxygen = MyAPIGateway.Session.OxygenProviderSystem;
            if (oxygen == null) return;
            try
            {
                s_provider = new FathomOxygenProvider();
                oxygen.AddOxygenGenerator(s_provider);
                FathomLog.Line("oxygen: Fathom submerged-air provider registered.");
            }
            catch (System.Exception e)
            {
                s_provider = null;
                s_failed = true;
                FathomLog.Line("oxygen: provider registration failed -- " + e.Message, true);
            }
        }

        public static void Unregister()
        {
            if (s_provider == null) return;
            try
            {
                if (MyAPIGateway.Session != null && MyAPIGateway.Session.OxygenProviderSystem != null)
                    MyAPIGateway.Session.OxygenProviderSystem.RemoveOxygenGenerator(s_provider);
            }
            catch { }
            s_provider = null;
            s_failed = false;
            s_rooms.Clear();
        }

        public float GetOxygenForPosition(Vector3D worldPoint)
        {
            return float.MinValue;
        }

        public bool IsPositionInRange(Vector3D worldPoint)
        {
            var character = PlanetWater.LocalCharacter();
            if (character == null || character.PositionComp == null) return false;
            Vector3D body = character.PositionComp.GetPosition();
            // The engine asks oxygen availability at the character's position. Grids keep their
            // normal atmosphere; only this player's underwater helmet is denied replenishment.
            if (Vector3D.DistanceSquared(body, worldPoint) > 0.01) return false;
            Vector3D head;
            try { head = character.GetHeadMatrix(false, false).Translation; }
            catch { head = body; }
            return PlanetWater.DepthAt(head) > 0.0 && !IsAirtight(character, head);
        }

        public static bool IsAirtight(IMyCharacter character, Vector3D position)
        {
            if (character == null || MyAPIGateway.Session == null
                || MyAPIGateway.Entities == null) return false;
            try
            {
                if (!MyAPIGateway.Session.SessionSettings.EnableOxygen
                    || !MyAPIGateway.Session.SessionSettings.EnableOxygenPressurization) return false;
            }
            catch { return false; }

            long now = MyAPIGateway.Session.ElapsedPlayTime.Ticks / TimeSpan.TicksPerSecond;
            RoomSample sample;
            if (s_rooms.TryGetValue(character.EntityId, out sample)
                && now < sample.ExpiresAt && Vector3D.DistanceSquared(position, sample.Position) < 4.0)
                return sample.Airtight;

            bool airtight = false;
            try
            {
                BoundingSphereD sphere = new BoundingSphereD(position, 5.0);
                List<IMyEntity> nearby = MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere);
                if (nearby != null)
                {
                    for (int i = 0; i < nearby.Count; i++)
                    {
                        var grid = nearby[i] as IMyCubeGrid;
                        if (grid != null && grid.IsRoomAtPositionAirtight(grid.WorldToGridInteger(position)))
                        { airtight = true; break; }
                    }
                }
            }
            catch { airtight = false; }
            s_rooms[character.EntityId] = new RoomSample
            {
                Position = position,
                ExpiresAt = now + 1.0,
                Airtight = airtight
            };
            return airtight;
        }
    }
}
