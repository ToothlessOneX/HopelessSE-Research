// THE SEA, ASKED OF THE WATER MOD -- NEVER GUESSED.
//
// A planet's whole-surface chart draws a coastline only where Jakaria's Water Mod (workshop 2200451495)
// has really put water. Ported from ProcSys v2's WaterApi.cs (the owner's own binding, read out of Water
// Mod's WaterAPIComponent.cs and WaterModAPI.cs), cut to the two READS this map needs: HasWater and
// GetDepth. This mod never creates or changes water.
//
// THE HANDSHAKE IS ONE-SHOT. Water Mod broadcasts its method table once, from its BeforeStart, on channel
// 50271, with no rebroadcast -- so Register() must run from LoadData. VerifyVersion compares against a
// MINIMUM, so the version claimed (22, v2's) passes as long as the floor stays at or below it.
//
// Every wrapper is safe before the handshake and with no Water Mod at all: the answer is then "no sea",
// which is the truth for a world without the mod.
using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Utils;
using VRageMath;

namespace HopelessSystemMap
{
    public static class WaterLink
    {
        public const ushort Channel = 50271;
        public const int ApiVersion = 22;
        static bool s_registered;
        static Func<MyPlanet, bool> s_hasWater;
        static Func<Vector3D, MyPlanet, float?> s_getDepth;
        public static bool Ready { get { return s_getDepth != null; } }

        public static void Register()
        {
            if (s_registered) return;
            try { MyAPIGateway.Utilities.RegisterMessageHandler(Channel, OnMessage); s_registered = true; }
            catch (Exception e) { Log("could not listen for the Water Mod: " + e.Message); }
        }

        public static void Unload()
        {
            try { if (s_registered) MyAPIGateway.Utilities.UnregisterMessageHandler(Channel, OnMessage); } catch { }
            s_registered = false; s_hasWater = null; s_getDepth = null;
        }

        static void OnMessage(object payload)
        {
            try
            {
                var table = payload as Dictionary<string, Delegate>;
                if (table == null) return;
                Delegate d;
                var verify = table.TryGetValue("VerifyVersion", out d) ? d as Func<int, string, bool> : null;
                if (verify == null || !verify(ApiVersion, "HopelessSystemMap")) { Log("Water Mod present but did not accept API version " + ApiVersion + "; charts draw without a sea"); return; }
                s_hasWater = table.TryGetValue("HasWater", out d) ? d as Func<MyPlanet, bool> : null;
                s_getDepth = table.TryGetValue("GetDepth", out d) ? d as Func<Vector3D, MyPlanet, float?> : null;
                Log("Water Mod connected" + (s_getDepth == null ? ", but GetDepth did not bind: charts draw without a sea" : ""));
            }
            catch (Exception e) { Log("reading the Water Mod's table failed: " + e.Message); }
        }

        /// <summary>
        /// The radius (m from the planet's centre) of its sea, or null when it has none. Water Mod's depth is
        /// NEGATIVE below the surface, so at a point r from the centre the surface lies at r - depth.
        /// </summary>
        public static double? SeaRadius(MyPlanet p)
        {
            if (p == null || s_getDepth == null) return null;
            try
            {
                if (s_hasWater != null && !s_hasWater(p)) return null;
                Vector3D c = p.PositionComp.GetPosition();
                double r = p.AverageRadius;
                float? depth = s_getDepth(c + new Vector3D(0, r, 0), p);
                if (!depth.HasValue) return null;
                return r - depth.Value;
            }
            catch (Exception) { return null; }
        }

        static void Log(string m) { MyLog.Default.WriteLineAndConsole("[" + Credit.Prefix + "] " + m); }
    }
}
