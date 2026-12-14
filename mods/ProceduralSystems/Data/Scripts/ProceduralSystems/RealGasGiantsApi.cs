using System;
using System.Collections.Generic;
using System.Collections.Immutable;

using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// Client for the Real Gas Giants mod API.
    ///
    /// WHY THIS EXISTS
    ///
    /// A gas giant is a MyPlanet like any other, so the pre-existing-planet
    /// scan already sees one and already refuses to generate inside it. What
    /// the scan CANNOT see is how far a gas giant actually reaches. Its rings
    /// and its atmosphere extend well past the voxel body, and MaximumRadius
    /// describes the body alone. Placing a world in the middle of somebody's
    /// ring system clears the letter of the check and fails the point of it.
    ///
    /// Real Gas Giants publishes exactly the queries needed to fix that, so
    /// this asks it rather than guessing at ring geometry.
    ///
    /// TRANSCRIBED, NOT RECONSTRUCTED. The channel id, the endpoint names and
    /// every delegate signature below were read out of RealGasGiantsApi.cs as
    /// it ships inside Real Solar Systems, which embeds this same client. The
    /// house rule after the Real Stars episode is that a published method list
    /// is not good enough: three signatures in that one were wrong in ways that
    /// bound cleanly and then did nothing.
    ///
    /// SAME TWO DEPARTURES as RealStarsApi:
    ///
    ///   1. Guarded binding. An endpoint that is missing or has changed shape
    ///      is logged by name and left null, and every wrapper null-checks. A
    ///      partially-understood API still gives us the parts we understood.
    ///
    ///   2. No echo. The reference client sends an ImmutableDictionary copy
    ///      back down the channel for the other mod's tamper check. Echoing a
    ///      table we did not author is not ours to do.
    ///
    /// ONLY WHAT WE USE IS BOUND. Real Gas Giants publishes about forty
    /// endpoints, most of them setters for authoring gas giants. This mod does
    /// not author them, it avoids them, so binding the other thirty-odd would
    /// be surface area with no caller.
    ///
    /// NOTHING HERE IS REQUIRED. With the mod absent, every wrapper returns a
    /// harmless default and the generator behaves exactly as it does today.
    /// </summary>
    public class RealGasGiantsApi
    {
        /// <summary>Read from the shipping client, not guessed.</summary>
        public const long DefaultChannel = 321421229679L;

        private long _channel;
        private bool _registered;

        /// <summary>True once at least the queries we depend on are bound.</summary>
        public bool IsReady { get; private set; }

        private Func<Vector3D, List<MyPlanet>> _overlapAt;
        private Func<Vector3D, List<MyPlanet>> _atmoAt;
        private Func<Vector3D, float> _ringInfluenceAt;
        private Func<MyPlanet, MyTuple<bool, float, Vector3I, string, float>> _basicInfo;
        private Func<MyPlanet, MyTuple<bool, float, float>> _gravity;

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------

        public void Load(long channelOverride)
        {
            _channel = channelOverride != 0 ? channelOverride : DefaultChannel;
            IsReady = false;

            try
            {
                if (!_registered)
                {
                    MyAPIGateway.Utilities.RegisterMessageHandler(_channel, OnModMessage);
                    _registered = true;
                }
                MyAPIGateway.Utilities.SendModMessage(_channel, "ApiEndpointRequest");
            }
            catch (Exception ex)
            {
                Log.Error("Real Gas Giants: could not open the API channel. The " +
                          "integration is off; nothing else is affected.", ex);
            }
        }

        public void Unload()
        {
            try
            {
                if (_registered)
                {
                    MyAPIGateway.Utilities.UnregisterMessageHandler(_channel, OnModMessage);
                    _registered = false;
                }
            }
            catch (Exception) { }

            _overlapAt = null;
            _atmoAt = null;
            _ringInfluenceAt = null;
            _basicInfo = null;
            _gravity = null;
            IsReady = false;
        }

        private void OnModMessage(object payload)
        {
            try
            {
                // Our own "ApiEndpointRequest" comes back through here as well:
                // RegisterMessageHandler does not filter by sender.
                var table = payload as IReadOnlyDictionary<string, Delegate>;
                if (table == null)
                {
                    var immutable = payload as ImmutableDictionary<string, Delegate>;
                    if (immutable == null) return;
                    table = immutable;
                }

                if (table.Count == 0)
                {
                    if (IsReady) Log.Info("Real Gas Giants: API withdrawn (mod unloading).");
                    Unbind();
                    return;
                }

                _overlapAt = Bind<Func<Vector3D, List<MyPlanet>>>(
                    table, "GetOverlapGasGiantsAtPosition");
                _atmoAt = Bind<Func<Vector3D, List<MyPlanet>>>(
                    table, "GetAtmoGasGiantsAtPosition");
                _ringInfluenceAt = Bind<Func<Vector3D, float>>(
                    table, "GetRingInfluenceAtPositionGlobal");
                _basicInfo = Bind<Func<MyPlanet, MyTuple<bool, float, Vector3I, string, float>>>(
                    table, "GetGasGiantConfig_BasicInfo_Base");
                _gravity = Bind<Func<MyPlanet, MyTuple<bool, float, float>>>(
                    table, "GetGasGiantConfig_BasicInfo_Gravity");

                // The overlap query is the one the clearance check needs. Ring
                // and atmosphere queries only widen an answer it can already
                // give, so their absence degrades the integration rather than
                // disabling it.
                bool wasReady = IsReady;
                IsReady = _overlapAt != null;

                if (IsReady && !wasReady)
                    Log.Info("Real Gas Giants: API connected, " + table.Count +
                             " endpoint(s) offered. Gas giants and their rings will be " +
                             "treated as occupied space.");
                else if (!IsReady)
                    Log.Error("Real Gas Giants: the API answered but " +
                              "GetOverlapGasGiantsAtPosition was missing, so gas giants " +
                              "are only avoided as ordinary planets.");
            }
            catch (Exception ex)
            {
                Log.Error("Real Gas Giants: the API handshake failed. The integration " +
                          "is off; nothing else is affected.", ex);
                Unbind();
            }
        }

        private void Unbind()
        {
            _overlapAt = null;
            _atmoAt = null;
            _ringInfluenceAt = null;
            _basicInfo = null;
            _gravity = null;
            IsReady = false;
        }

        private static T Bind<T>(IReadOnlyDictionary<string, Delegate> table, string name)
            where T : class
        {
            Delegate d;
            if (!table.TryGetValue(name, out d) || d == null)
            {
                Log.Info("Real Gas Giants: endpoint '" + name + "' not offered.");
                return null;
            }

            var typed = d as T;
            if (typed == null)
                Log.Error("Real Gas Giants: endpoint '" + name + "' has a different " +
                          "signature than this build expects. Left unbound rather than " +
                          "cast blindly.");
            return typed;
        }

        // ------------------------------------------------------------------
        //  The queries this mod actually makes
        // ------------------------------------------------------------------

        /// <summary>
        /// Is this point inside a gas giant's body? Empty list, and therefore
        /// false, whenever the mod is absent.
        /// </summary>
        public bool IsInsideGasGiant(Vector3D position)
        {
            if (_overlapAt == null) return false;
            try
            {
                List<MyPlanet> hit = _overlapAt(position);
                return hit != null && hit.Count > 0;
            }
            catch (Exception ex)
            {
                Log.Error("Real Gas Giants: the overlap query threw. Treating the point " +
                          "as clear.", ex);
                return false;
            }
        }

        /// <summary>Is this point inside a gas giant's atmosphere?</summary>
        public bool IsInsideGasGiantAtmosphere(Vector3D position)
        {
            if (_atmoAt == null) return false;
            try
            {
                List<MyPlanet> hit = _atmoAt(position);
                return hit != null && hit.Count > 0;
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// Ring density at a point, 0 when clear.
        ///
        /// Used as a clearance test rather than a visual one: anything above
        /// zero means the point is inside somebody's ring system, which is not
        /// a place to put a planet even though the voxel body is elsewhere.
        /// </summary>
        public float RingInfluenceAt(Vector3D position)
        {
            if (_ringInfluenceAt == null) return 0f;
            try { return _ringInfluenceAt(position); }
            catch (Exception) { return 0f; }
        }

        /// <summary>
        /// Is this planet one of Real Gas Giants' bodies, and if so how big?
        ///
        /// The config query answers both at once: its first tuple member is the
        /// success flag, so a body the mod does not know about reports false
        /// and a radius of zero.
        /// </summary>
        public bool TryGetGasGiant(MyPlanet planet, out float radius)
        {
            radius = 0f;
            if (_basicInfo == null || planet == null) return false;
            try
            {
                MyTuple<bool, float, Vector3I, string, float> info = _basicInfo(planet);
                if (!info.Item1) return false;
                radius = info.Item2;
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Gas giant surface gravity and falloff, for /procsys info.</summary>
        public bool TryGetGravity(MyPlanet planet, out float strength, out float falloff)
        {
            strength = 0f;
            falloff = 0f;
            if (_gravity == null || planet == null) return false;
            try
            {
                MyTuple<bool, float, float> g = _gravity(planet);
                if (!g.Item1) return false;
                strength = g.Item2;
                falloff = g.Item3;
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
