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
    /// Client for the Real Solar Systems API.
    ///
    /// WHY THIS EXISTS, AND WHY IT IS SO SMALL
    ///
    /// Real Solar Systems keeps its real planets very far apart and draws a
    /// stand-in where each one appears to be, teleporting you between the two.
    /// A planet it does not know about gets none of that: no zone, no proxy,
    /// no gravity handling. It is simply absent from the system RSS presents.
    ///
    /// The obvious fix would be to register our worlds with it. THAT IS NOT
    /// POSSIBLE, and it is worth writing down so nobody goes looking again:
    /// the API published on this channel is twenty-two endpoints and every one
    /// of them is a QUERY. Zone centres, coordinate conversion, proxy scale
    /// and position, gravity, solar power. There is no add, register or
    /// capture. Read out of RealSolarSystems/ApiBackend.cs, not assumed.
    ///
    /// What RSS does have is a chat command, /addstrayplanets, which adopts
    /// every planet in the world it does not already own -- our whole system
    /// in one line. So the useful thing this client can do is not registration
    /// but DETECTION: ask whether our worlds have been adopted, and if they
    /// have not, have /procsys doctor say so and name the command. A player
    /// who does not know that command exists is a player who concludes the two
    /// mods do not work together.
    ///
    /// ONE ENDPOINT IS BOUND, for that question:
    ///
    ///     GetBodyZoneRange(MyPlanet) -> (bool known, double inner, double outer)
    ///
    /// The flag is RSS's own answer to "is this one of my bodies". Binding the
    /// other twenty-one would be surface area with no caller.
    ///
    /// SAME TWO DEPARTURES as the Real Stars and Real Gas Giants clients:
    ///
    ///   1. Guarded binding. A missing or reshaped endpoint is logged by name
    ///      and left null, and the wrapper null-checks.
    ///   2. No echo. The reference clients send the delegate table back down
    ///      the channel for the other mod's tamper check. Echoing a table we
    ///      did not author is not ours to do, and RSS treats a non-matching
    ///      echo as evidence of tampering -- so a wrong echo is worse than
    ///      none.
    ///
    /// NOTHING HERE IS REQUIRED. With RSS absent every wrapper returns a
    /// harmless default and nothing else in the mod changes.
    /// </summary>
    public class RealSolarSystemsApi
    {
        /// <summary>Read from RealSolarSystemsApiServer.cs, not guessed.</summary>
        public const long DefaultChannel = 453273308835L;

        private long _channel;
        private bool _registered;

        /// <summary>True once the endpoint this mod depends on is bound.</summary>
        public bool IsReady { get; private set; }

        /// <summary>Endpoints the other mod offered, for the doctor report.</summary>
        public int EndpointCount { get; private set; }

        private Func<MyPlanet, MyTuple<bool, double, double>> _bodyZoneRange;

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
                Log.Error("Real Solar Systems: could not open the API channel. The " +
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

            Unbind();
        }

        private void OnModMessage(object payload)
        {
            try
            {
                // Our own "ApiEndpointRequest" comes back through here too:
                // RegisterMessageHandler does not filter by sender. So does
                // RSS's "Compromised" string, if it ever decides a client
                // tampered with its table. Neither is a dictionary.
                var table = payload as IReadOnlyDictionary<string, Delegate>;
                if (table == null)
                {
                    var immutable = payload as ImmutableDictionary<string, Delegate>;
                    if (immutable == null) return;
                    table = immutable;
                }

                if (table.Count == 0)
                {
                    if (IsReady) Log.Info("Real Solar Systems: API withdrawn (mod unloading).");
                    Unbind();
                    return;
                }

                EndpointCount = table.Count;
                _bodyZoneRange = Bind<Func<MyPlanet, MyTuple<bool, double, double>>>(
                    table, "GetBodyZoneRange");

                bool wasReady = IsReady;
                IsReady = _bodyZoneRange != null;

                if (IsReady && !wasReady)
                    Log.Info("Real Solar Systems: API connected, " + table.Count +
                             " endpoint(s) offered. /procsys doctor can now say whether " +
                             "it has adopted these worlds.");
                else if (!IsReady)
                    Log.Error("Real Solar Systems: the API answered but GetBodyZoneRange " +
                              "was missing, so whether it has adopted these worlds cannot " +
                              "be reported. Nothing else is affected.");
            }
            catch (Exception ex)
            {
                Log.Error("Real Solar Systems: the API handshake failed. The integration " +
                          "is off; nothing else is affected.", ex);
                Unbind();
            }
        }

        private void Unbind()
        {
            _bodyZoneRange = null;
            EndpointCount = 0;
            IsReady = false;
        }

        private static T Bind<T>(IReadOnlyDictionary<string, Delegate> table, string name)
            where T : class
        {
            Delegate d;
            if (!table.TryGetValue(name, out d) || d == null)
            {
                Log.Info("Real Solar Systems: endpoint '" + name + "' not offered.");
                return null;
            }

            var typed = d as T;
            if (typed == null)
                Log.Error("Real Solar Systems: endpoint '" + name + "' has a different " +
                          "signature than this build expects. Left unbound rather than " +
                          "cast blindly.");
            return typed;
        }

        // ------------------------------------------------------------------
        //  The one question this mod asks
        // ------------------------------------------------------------------

        /// <summary>
        /// Has Real Solar Systems adopted this planet as one of its bodies?
        ///
        /// FALSE WHEN UNKNOWABLE as well as when the answer is no -- the mod is
        /// absent, the API never connected, the query threw. Every caller has
        /// to decide what to do about that separately, which is why Knows() is
        /// never asked without IsReady being checked first.
        /// </summary>
        public bool Knows(MyPlanet planet)
        {
            if (_bodyZoneRange == null || planet == null) return false;
            try
            {
                MyTuple<bool, double, double> range = _bodyZoneRange(planet);
                return range.Item1;
            }
            catch (Exception ex)
            {
                Log.Error("Real Solar Systems: the zone query threw. Treating the body " +
                          "as unknown to it.", ex);
                return false;
            }
        }

        /// <summary>
        /// How many of our spawned worlds RSS has adopted, and how many exist.
        ///
        /// Counts the LIVE PLANETS, not the layout entries: a body that failed
        /// to spawn is not something RSS could have adopted, and counting it
        /// would report a shortfall that no command can fix.
        /// </summary>
        public void CountAdopted(SystemLayout layout, out int adopted, out int total)
        {
            adopted = 0;
            total = 0;
            if (layout == null || layout.Planets == null || !IsReady) return;

            for (int i = 0; i < layout.Planets.Count; i++)
            {
                PlanetSpec spec = layout.Planets[i];
                if (spec == null || !spec.Spawned || spec.EntityId == 0) continue;

                try
                {
                    VRage.ModAPI.IMyEntity entity;
                    if (!MyAPIGateway.Entities.TryGetEntityById(spec.EntityId, out entity)) continue;

                    var planet = entity as MyPlanet;
                    if (planet == null) continue;

                    total++;
                    if (Knows(planet)) adopted++;
                }
                catch (Exception)
                {
                    // One body that cannot be looked up is not a reason to
                    // abandon the count.
                }
            }
        }
    }
}
