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
    /// Client for the Real Stars mod API (workshop 3152436752, by Echthros).
    ///
    /// Transcribed from the RealStarsApiClient.cs that ships inside the mod, so
    /// the channel id and every delegate signature below are the real ones,
    /// not a reconstruction. An earlier build of this file WAS a reconstruction
    /// built from the published method list, and it was wrong in three ways
    /// that each would have silently killed the integration:
    ///
    ///   * SpawnStar returns MyPlanet, not void. As an Action&lt;...&gt; the cast
    ///     failed, so it never bound and no star could ever spawn.
    ///   * GetSunInfoAtPosition returns a THREE-item tuple
    ///     (position, strength, radius), not two.
    ///   * The dictionary keys carry no "API_" prefix, whatever the published
    ///     list suggests.
    ///
    /// Which is the argument for reading the other mod's source rather than
    /// its documentation.
    ///
    /// TWO DELIBERATE DEPARTURES from the official client:
    ///
    ///   1. It binds with hard casts and indexer lookups -- delegates["X"] --
    ///      so a renamed or dropped method throws KeyNotFoundException or
    ///      InvalidCastException straight out of the message handler. Ours uses
    ///      guarded lookups: an unbound method is logged by name and left null,
    ///      and every wrapper null-checks. A partially-understood API still
    ///      gives us the parts we did understand.
    ///
    ///   2. It echoes an ImmutableDictionary copy back on the channel, which
    ///      Real Stars uses to detect tampering (RealStarsApiServer.Protection
    ///      -> ApiBackend.DetectedTampering). We do NOT echo. The echo is a
    ///      protective handshake, not a precondition -- the server sends the
    ///      method table on request either way -- and an echo that ever
    ///      disagreed with the server's own table would trip a global
    ///      "Compromised" for every mod on the channel. Not participating
    ///      cannot cause that.
    ///
    /// We also ignore ImmutableDictionary payloads, exactly as the official
    /// client does: those are other clients' echoes, and binding from one would
    /// mean trusting delegates that did not come from Real Stars.
    /// </summary>
    public class RealStarsApi
    {
        /// <summary>
        /// Real Stars' mod-message channel, from RealStarsApiClient.cs and
        /// RealStarsApiServer.cs (both declare it as a private const).
        ///
        /// Overridable from config only as an escape hatch: if Echthros ever
        /// changes it, an operator can correct it without waiting for a mod
        /// update. Do not change the default to "fix" a non-working
        /// integration -- run /procsys star first, because the usual cause is
        /// Real Stars not being enabled in the world at all.
        /// </summary>
        public const long DefaultChannel = 635917436927L;

        private long _channel;
        private bool _registered;
        private bool _requestSent;

        public bool IsReady { get; private set; }
        public bool Configured { get { return _channel != 0; } }
        public int ResolvedMethodCount { get; private set; }

        /// <summary>Method names we were handed but could not bind.</summary>
        private readonly List<string> _unbound = new List<string>();

        /// <summary>
        /// Set if Real Stars broadcasts "Compromised" -- it has detected that
        /// somebody on this channel tampered with its method table. Not us; we
        /// never echo. Surfaced because it means the API may stop working and
        /// the cause is another mod.
        /// </summary>
        public bool Compromised { get; private set; }

        // ---- bound methods -------------------------------------------------
        //
        // Signatures copied verbatim from RealStarsApiClient.cs. The argument
        // ORDER of the brightness and gravity parameters is not recoverable
        // from their types -- they are all floats -- so do not reorder these
        // to look tidier.

        private Func<Vector3D, float, Vector3I, float, float, float, float, float, MyPlanet> _spawnStar;
        private Func<MyPlanet, MyTuple<bool, float, Vector3I, float, float, float>> _getStarInfo;
        private Func<MyPlanet, MyTuple<bool, float, float>> _getStarGravity;
        private Func<MyPlanet, MyTuple<bool, float>> _getStarRadiation;
        private Func<MyPlanet, float, bool> _setStarRadiation;
        private Func<MyPlanet, float, Vector3I, float, float, float, float, float, bool> _setStarInfo;
        private Func<MyPlanet, string, bool> _setStarName;
        private Func<MyPlanet, MyTuple<bool, bool, float, bool>> _getPlanetInfo;
        private Func<MyPlanet, bool, float, bool, bool> _setPlanetInfo;
        private Func<Vector3D, MyTuple<Vector3D, float, float>> _getSunInfoAtPosition;
        private Func<Vector3D> _getCurrentRealSunDirection;

        // ====================================================================
        //  Lifecycle
        // ====================================================================

        public void Load(long channelOverride)
        {
            _channel = channelOverride != 0 ? channelOverride : DefaultChannel;
            IsReady = false;
            ResolvedMethodCount = 0;
            _unbound.Clear();

            try
            {
                MyAPIGateway.Utilities.RegisterMessageHandler(_channel, OnModMessage);
                _registered = true;
                Log.Info("Real Stars: listening on channel " + _channel +
                         (channelOverride != 0 && channelOverride != DefaultChannel
                             ? " (overridden in config)" : ""));
            }
            catch (Exception ex)
            {
                Log.Error("Real Stars: could not register message handler", ex);
            }
        }

        /// <summary>
        /// Ask for the method table.
        ///
        /// Separate from Load and retried by the caller, because Real Stars may
        /// not have registered its own handler yet at LoadData time. Its server
        /// also broadcasts the table unprompted when it loads, so on many
        /// worlds we are bound before the first request even goes out.
        /// </summary>
        public void RequestEndpoints()
        {
            if (_channel == 0 || IsReady) return;
            try
            {
                MyAPIGateway.Utilities.SendModMessage(_channel, "ApiEndpointRequest");
                _requestSent = true;
            }
            catch (Exception ex)
            {
                Log.Error("Real Stars: endpoint request failed", ex);
            }
        }

        public void Unload()
        {
            try
            {
                if (_registered) MyAPIGateway.Utilities.UnregisterMessageHandler(_channel, OnModMessage);
            }
            catch (Exception ex)
            {
                Log.Error("Real Stars: handler unregister failed", ex);
            }
            finally
            {
                _registered = false;
                IsReady = false;
                _spawnStar = null;
                _getStarInfo = null;
                _getStarGravity = null;
                _getStarRadiation = null;
                _setStarRadiation = null;
                _setStarInfo = null;
                _setStarName = null;
                _getPlanetInfo = null;
                _setPlanetInfo = null;
                _getSunInfoAtPosition = null;
                _getCurrentRealSunDirection = null;
            }
        }

        // ====================================================================
        //  Handshake
        // ====================================================================

        private void OnModMessage(object payload)
        {
            try
            {
                string text = payload as string;
                if (text != null)
                {
                    // Our own "ApiEndpointRequest" comes back through here too;
                    // RegisterMessageHandler does not filter by sender.
                    if (text == "Compromised")
                    {
                        Compromised = true;
                        Log.Error("Real Stars reports its API was tampered with by something " +
                                  "on this channel. Not us -- this client never echoes. The " +
                                  "star integration may stop responding.");
                    }
                    return;
                }

                // Another client's tamper-check echo. Not from Real Stars.
                if (payload is ImmutableDictionary<string, Delegate>) return;

                var table = payload as IReadOnlyDictionary<string, Delegate>;
                if (table == null) return;

                // An empty table is Real Stars unloading, not a method list.
                if (table.Count == 0)
                {
                    if (IsReady) Log.Info("Real Stars: API withdrawn (mod unloading).");
                    IsReady = false;
                    return;
                }

                Bind(table);
            }
            catch (Exception ex)
            {
                // A throwing message handler would take down whatever is
                // pumping the channel, which is not ours to break.
                Log.Error("Real Stars: message handler failed", ex);
            }
        }

        private void Bind(IReadOnlyDictionary<string, Delegate> table)
        {
            int count = 0;
            _unbound.Clear();

            _spawnStar = Get<Func<Vector3D, float, Vector3I, float, float, float, float, float, MyPlanet>>(
                table, "SpawnStar", ref count);
            _getStarInfo = Get<Func<MyPlanet, MyTuple<bool, float, Vector3I, float, float, float>>>(
                table, "GetStarInfo", ref count);
            _getStarGravity = Get<Func<MyPlanet, MyTuple<bool, float, float>>>(
                table, "GetStarGravity", ref count);
            _setStarInfo = Get<Func<MyPlanet, float, Vector3I, float, float, float, float, float, bool>>(
                table, "SetStarInfo", ref count);
            _setStarName = Get<Func<MyPlanet, string, bool>>(
                table, "SetStarName", ref count);
            _getStarRadiation = Get<Func<MyPlanet, MyTuple<bool, float>>>(
                table, "GetStarRadiation", ref count);
            _setStarRadiation = Get<Func<MyPlanet, float, bool>>(
                table, "SetStarRadiation", ref count);
            _getPlanetInfo = Get<Func<MyPlanet, MyTuple<bool, bool, float, bool>>>(
                table, "GetPlanetInfo", ref count);
            _setPlanetInfo = Get<Func<MyPlanet, bool, float, bool, bool>>(
                table, "SetPlanetInfo", ref count);
            _getSunInfoAtPosition = Get<Func<Vector3D, MyTuple<Vector3D, float, float>>>(
                table, "GetSunInfoAtPosition", ref count);
            _getCurrentRealSunDirection = Get<Func<Vector3D>>(
                table, "GetCurrentRealSunDirection", ref count);

            ResolvedMethodCount = count;

            // The star is the point of the integration. Without SpawnStar there
            // is nothing worth calling ready, and claiming otherwise would make
            // StarIntegration mark a star spawned that does not exist.
            bool wasReady = IsReady;
            IsReady = _spawnStar != null;

            if (!wasReady)
                Log.Info("Real Stars: bound " + count + "/11 method(s) from a table of " +
                         table.Count + (IsReady ? "" : " -- SpawnStar missing, integration off"));

            if (_unbound.Count > 0)
                Log.Error("Real Stars: could not bind " + string.Join(", ", _unbound.ToArray()) +
                          ". The API has changed shape since this was written; those features " +
                          "are skipped and the rest still works.");
        }

        private T Get<T>(IReadOnlyDictionary<string, Delegate> table, string name, ref int count)
            where T : class
        {
            Delegate d;
            if (!table.TryGetValue(name, out d) || d == null)
            {
                _unbound.Add(name + " (absent)");
                return null;
            }

            T typed = d as T;
            if (typed == null)
            {
                _unbound.Add(name + " (" + d.GetType().Name + ")");
                return null;
            }

            count++;
            return typed;
        }

        // ====================================================================
        //  Wrapped calls -- all null-guarded, all try/caught
        // ====================================================================

        public bool CanSpawnStar { get { return _spawnStar != null; } }
        public bool CanTestStar { get { return _getStarInfo != null; } }
        public bool CanSetPlanetInfo { get { return _setPlanetInfo != null; } }
        public bool CanReadSun { get { return _getSunInfoAtPosition != null; } }

        /// <summary>
        /// Create a star and return its entity, or null.
        ///
        /// Worth knowing what Real Stars does with these arguments, because it
        /// is not what the parameter names suggest.
        ///
        /// UNITS ARE KILOMETRES. StarInfo.Radius and DamageRadius are both
        /// multiplied by 1000 wherever Real Stars uses them as a distance --
        /// the gravity component's MaxRadius, the incineration sphere, the
        /// damage falloff. Handing it metres is a factor-of-1000 error that
        /// looks like nothing until a star's damage sphere swallows the system.
        ///
        /// `radiusKm` is the star's VISUAL and gameplay radius, stored in its
        /// own StarInfo. The voxel body it spawns is a fixed 19 km "RealStar"
        /// planet regardless. So a 600 km star is a 19 km rock inside a 600 km
        /// light, and the thing you can collide with is the rock.
        ///
        /// It also passes `position` straight into SpawnPlanet, which consumes
        /// it as a MIN CORNER -- the same trap this mod already hit with
        /// planets. StarIntegration pre-compensates and then reads the real
        /// centre back off the returned entity.
        /// </summary>
        public MyPlanet SpawnStar(Vector3D position, float radiusKm, Vector3I color,
                                  float effectBrightness, float lightBrightness,
                                  float damageRadiusKm,
                                  float gravityStrength, float gravityFalloff)
        {
            if (_spawnStar == null) return null;
            try
            {
                return _spawnStar(position, radiusKm, color, effectBrightness, lightBrightness,
                                  damageRadiusKm, gravityStrength, gravityFalloff);
            }
            catch (Exception ex)
            {
                Log.Error("Real Stars: SpawnStar threw", ex);
                return null;
            }
        }

        /// <summary>True if Real Stars considers this planet entity to be a star.</summary>
        public bool IsStar(MyPlanet planet)
        {
            if (_getStarInfo == null || planet == null) return false;
            try { return _getStarInfo(planet).Item1; }
            catch (Exception ex) { Log.Error("Real Stars: GetStarInfo threw", ex); return false; }
        }

        /// <summary>
        /// Overwrite an existing star's properties. Used only on the adoption
        /// repair path -- pushing this every load would fight an admin who has
        /// retuned the star through Real Stars' own tools.
        /// </summary>
        public bool SetStarInfo(MyPlanet planet, float radiusKm, Vector3I color,
                                float effectBrightness, float lightBrightness,
                                float damageRadiusKm,
                                float gravityStrength, float gravityFalloff)
        {
            if (_setStarInfo == null || planet == null) return false;
            try
            {
                return _setStarInfo(planet, radiusKm, color, effectBrightness, lightBrightness,
                                    damageRadiusKm, gravityStrength, gravityFalloff);
            }
            catch (Exception ex) { Log.Error("Real Stars: SetStarInfo threw", ex); return false; }
        }

        public bool CanSetRadiation { get { return _setStarRadiation != null; } }

        /// <summary>
        /// Solar radiation strength. This is the number behind dying of
        /// Radioactivity while standing on an airless world in daylight:
        /// Real Stars' SunRadiationSource protects you by
        /// GetAirDensity(position) * SolarRadiationProtectionFactor, which is
        /// ZERO where there is no air. 0 turns star radiation off entirely.
        ///
        /// SpawnStar takes no radiation argument -- it hardcodes 1.0 into the
        /// StarInfo it builds -- so this has to be a separate call afterwards.
        /// </summary>
        public bool SetStarRadiation(MyPlanet planet, float strength)
        {
            if (_setStarRadiation == null || planet == null) return false;
            try { return _setStarRadiation(planet, strength); }
            catch (Exception ex) { Log.Error("Real Stars: SetStarRadiation threw", ex); return false; }
        }

        public bool TryGetStarRadiation(MyPlanet planet, out float strength)
        {
            strength = 0f;
            if (_getStarRadiation == null || planet == null) return false;
            try
            {
                MyTuple<bool, float> r = _getStarRadiation(planet);
                if (!r.Item1) return false;
                strength = r.Item2;
                return true;
            }
            catch (Exception ex) { Log.Error("Real Stars: GetStarRadiation threw", ex); return false; }
        }

        /// <summary>Give the star a display name in Real Stars' own UI. Optional.</summary>
        public bool SetStarName(MyPlanet planet, string name)
        {
            if (_setStarName == null || planet == null) return false;
            try { return _setStarName(planet, name); }
            catch (Exception ex) { Log.Error("Real Stars: SetStarName threw", ex); return false; }
        }

        /// <summary>Live gravity of a star entity: (isStar, strength, falloff).</summary>
        public bool TryGetStarGravity(MyPlanet planet, out float strength, out float falloff)
        {
            strength = 0f;
            falloff = 0f;
            if (_getStarGravity == null || planet == null) return false;
            try
            {
                MyTuple<bool, float, float> r = _getStarGravity(planet);
                if (!r.Item1) return false;
                strength = r.Item2;
                falloff = r.Item3;
                return true;
            }
            catch (Exception ex) { Log.Error("Real Stars: GetStarGravity threw", ex); return false; }
        }

        /// <summary>
        /// What Real Stars currently believes about a planet's rotation:
        /// (isManaged, dayCycleEnabled, dayLengthSeconds, spinCounterClockwise).
        /// </summary>
        public bool TryGetPlanetCycle(MyPlanet planet, out bool enabled, out float seconds,
                                      out bool counterClockwise)
        {
            enabled = false;
            seconds = 0f;
            counterClockwise = false;
            if (_getPlanetInfo == null || planet == null) return false;
            try
            {
                MyTuple<bool, bool, float, bool> r = _getPlanetInfo(planet);
                if (!r.Item1) return false;
                enabled = r.Item2;
                seconds = r.Item3;
                counterClockwise = r.Item4;
                return true;
            }
            catch (Exception ex) { Log.Error("Real Stars: GetPlanetInfo threw", ex); return false; }
        }

        public bool SetPlanetInfo(MyPlanet planet, bool dayCycleEnabled, float dayLengthSeconds,
                                  bool spinCounterClockwise)
        {
            if (_setPlanetInfo == null || planet == null) return false;
            try { return _setPlanetInfo(planet, dayCycleEnabled, dayLengthSeconds, spinCounterClockwise); }
            catch (Exception ex) { Log.Error("Real Stars: SetPlanetInfo threw", ex); return false; }
        }

        /// <summary>
        /// Weighted sun state at a point: (sun position, strength, apparent radius).
        /// Strength is the number behind "can I run solar here".
        /// </summary>
        public bool TryGetSunInfo(Vector3D position, out Vector3D sunPosition,
                                  out float strength, out float sunRadius)
        {
            sunPosition = Vector3D.Zero;
            strength = 0f;
            sunRadius = 0f;
            if (_getSunInfoAtPosition == null) return false;
            try
            {
                MyTuple<Vector3D, float, float> r = _getSunInfoAtPosition(position);
                sunPosition = r.Item1;
                strength = r.Item2;
                sunRadius = r.Item3;
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Real Stars: GetSunInfoAtPosition threw", ex);
                return false;
            }
        }

        public bool TryGetSunDirection(out Vector3D direction)
        {
            direction = Vector3D.Zero;
            if (_getCurrentRealSunDirection == null) return false;
            try { direction = _getCurrentRealSunDirection(); return true; }
            catch (Exception ex)
            {
                Log.Error("Real Stars: GetCurrentRealSunDirection threw", ex);
                return false;
            }
        }

        /// <summary>One-line state for /procsys star.</summary>
        public string StatusText()
        {
            if (_channel == 0) return "disabled";
            if (!_registered) return "handler registration failed";
            if (!IsReady)
            {
                return _requestSent
                    ? "listening on " + _channel + ", no response yet"
                    : "registered, request not sent yet";
            }
            return "connected on " + _channel + ", " + ResolvedMethodCount + "/11 method(s) bound" +
                   (_unbound.Count > 0 ? " (unbound: " + string.Join(", ", _unbound.ToArray()) + ")" : "") +
                   (Compromised ? " [Real Stars reports tampering by another mod]" : "");
        }
    }
}
