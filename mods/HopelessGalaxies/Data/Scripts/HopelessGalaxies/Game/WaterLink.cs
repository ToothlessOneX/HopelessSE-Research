// THE SEA, ASKED OF THE WATER MOD -- NEVER GUESSED.
//
// A planet's whole-surface chart draws a coastline only where Jakaria's Water Mod (workshop 2200451495)
// has really put water. Ported from ProcSys v2's WaterApi.cs (the owner's own binding, read out of Water
// Mod's WaterAPIComponent.cs and WaterModAPI.cs), cut to the two READS this map needs: HasWater and
// GetDepth -- and, since 0.6.5 (owner, 2026-10-22: Water Mod compatibility for normal users), the two WRITES that
// give this mod's OWN planets a sea: CreateWater and SetWaterRadius (Game/SeaMaker.cs). Both are in the Water Mod
// that Steam downloaded to the owner's PC (WaterAPIComponent.cs, updated 2026-08-17): CreateWater(planet) adds
// water with default settings and returns false if the planet already has some; SetWaterRadius(planet, ratio)
// sets the sea radius as a multiple of the planet's MinimumRadius (clamped 0.1..1.75 by Water Mod) and syncs
// it to the clients. Both are server-only. An older Water Mod without them: the writes simply do not bind, and
// planets spawn dry exactly as before. A world's own planets are never written to.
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

namespace HopelessGalaxies
{
    public static class WaterLink
    {
        public const ushort Channel = 50271;
        public const int ApiVersion = 22;
        static bool s_registered;
        static Func<MyPlanet, bool> s_hasWater;
        static Func<Vector3D, MyPlanet, float?> s_getDepth;
        static Func<MyPlanet, bool> s_createWater;
        static Func<MyPlanet, float, bool> s_setRadius;
        /// <summary>Water Mod is here and can be asked to make and size water (server side).</summary>
        public static bool CanCreate { get { return s_createWater != null && s_setRadius != null && s_hasWater != null; } }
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
            s_registered = false; s_hasWater = null; s_getDepth = null; s_createWater = null; s_setRadius = null;
        }

        static void OnMessage(object payload)
        {
            try
            {
                var table = payload as Dictionary<string, Delegate>;
                if (table == null) return;
                Delegate d;
                var verify = table.TryGetValue("VerifyVersion", out d) ? d as Func<int, string, bool> : null;
                if (verify == null || !verify(ApiVersion, "HopelessGalaxies")) { Log("Water Mod present but did not accept API version " + ApiVersion + "; charts draw without a sea"); return; }
                s_hasWater = table.TryGetValue("HasWater", out d) ? d as Func<MyPlanet, bool> : null;
                s_getDepth = table.TryGetValue("GetDepth", out d) ? d as Func<Vector3D, MyPlanet, float?> : null;
                s_createWater = table.TryGetValue("CreateWater", out d) ? d as Func<MyPlanet, bool> : null;
                s_setRadius = table.TryGetValue("SetWaterRadius", out d) ? d as Func<MyPlanet, float, bool> : null;
                if (!CanCreate) Log("this Water Mod cannot create water for other mods (no CreateWater/SetWaterRadius); this mod's planets spawn without seas");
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

        public static bool HasWater(MyPlanet p)
        {
            try { return p != null && s_hasWater != null && s_hasWater(p); } catch (Exception) { return false; }
        }

        /// <summary>Give `p` water whose surface is `seaRadius` metres from its centre. False when Water Mod refused.</summary>
        public static bool MakeSea(MyPlanet p, double seaRadius, out string why)
        {
            why = null;
            if (!CanCreate) { why = "Water Mod cannot create water"; return false; }
            if (p == null || p.MinimumRadius <= 0) { why = "no planet"; return false; }
            try
            {
                if (s_hasWater(p)) { why = "it already has water"; return false; }
                if (!s_createWater(p)) { why = "Water Mod's CreateWater refused"; return false; }
                float ratio = (float)(seaRadius / p.MinimumRadius);
                if (!s_setRadius(p, ratio)) { why = "Water Mod's SetWaterRadius refused (ratio " + ratio.ToString("0.0000") + ")"; return false; }
                return true;
            }
            catch (Exception e) { why = e.GetType().Name + ": " + e.Message; return false; }
        }

        static void Log(string m) { MyLog.Default.WriteLineAndConsole("[" + Credit.Prefix + "] " + m); }
    }
}
