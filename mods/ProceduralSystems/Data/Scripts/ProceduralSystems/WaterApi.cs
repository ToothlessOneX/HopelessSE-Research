using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// Client for the Water Mod API (workshop 2200451495, by Jakaria).
    ///
    /// Bound from Water Mod's own source, not from its published guide: the
    /// channel id, the version constant and every delegate signature below were
    /// read out of WaterAPIComponent.cs and WaterModAPI.cs.
    ///
    /// WHAT IT IS FOR, WHICH IS ONE THING
    ///
    /// Data/WaterConfig.xml puts lava on Volcanic without a line of code. What
    /// it CANNOT do is make the lava hurt, because Water Mod's only damage path
    /// scales on pressure:
    ///
    ///     WaterPhysicsComponentCharacter.cs:108
    ///     Character.DoDamage(Settings.CrushDamage * (FluidPressure / MaximumPressure),
    ///                        MyDamageType.Temperature, true);
    ///
    /// and pressure at the surface is zero. At 2600 kg/m3 a character floats
    /// high, so somebody standing in a lava lake takes NOTHING. LavaHeat fixes
    /// that, and this class is how it finds out where the lava surface is.
    ///
    /// THE HANDSHAKE IS ONE-SHOT AND WE MUST BE EARLY
    ///
    /// Water Mod broadcasts its method table exactly once, from
    /// WaterAPIComponent.BeforeStart:
    ///
    ///     MyAPIGateway.Utilities.SendModMessage(MOD_SYNC_ID, _modAPIMethods);
    ///
    /// There is no request channel and no rebroadcast. A handler registered
    /// after that fires never hears anything, so Register() MUST be called from
    /// LoadData -- which is what Water Mod's own client class does. This is
    /// unlike Real Stars, where the handshake is retried from the update loop.
    /// Moving this call later disables the lava damage silently.
    ///
    /// THE VERSION NUMBER IS A FLOOR, NOT A MATCH
    ///
    /// WaterAPIComponent.VerifyVersion returns false only when the caller's
    /// version is BELOW MIN_API_VERSION (19 at the time of writing) and shows
    /// the player a chat nag when it does. Declaring the current 22 therefore
    /// passes today and keeps passing as the floor rises, and declaring
    /// anything lower risks nagging every subscriber in chat. Do not "fix" a
    /// non-working integration by lowering it.
    ///
    /// BINDING IS GUARDED. Water Mod's own client uses hard casts and indexer
    /// lookups, so one renamed method throws out of the message handler and
    /// takes the whole table with it. Ours logs the name and leaves the
    /// delegate null; every wrapper null-checks and returns a "no water"
    /// answer. A partially-understood API still gives us the parts we did
    /// understand, and the worst case is lava that does not burn rather than an
    /// exception in somebody's log.
    /// </summary>
    public class WaterApi
    {
        /// <summary>
        /// Water Mod's mod-message channel. WaterAPIComponent.MOD_SYNC_ID and
        /// WaterModAPI.ModHandlerID are both 50271; they have to be, it is the
        /// same channel from both ends.
        /// </summary>
        public const ushort Channel = 50271;

        /// <summary>
        /// The API version we claim. See the class comment: this is compared
        /// against a MINIMUM, so a higher number is always safe.
        /// </summary>
        public const int ApiVersion = 22;

        private bool _registered;

        /// <summary>True once the method table arrived and the version passed.</summary>
        public bool IsReady { get; private set; }

        /// <summary>
        /// Set when the table arrived but VerifyVersion said no. Distinct from
        /// "never arrived", because the two mean completely different things to
        /// somebody reading /procsys doctor: one is Water Mod missing, the
        /// other is Water Mod present and refusing us.
        /// </summary>
        public bool VersionRejected { get; private set; }

        public int ResolvedMethodCount { get; private set; }

        /// <summary>Method names we were handed but could not bind.</summary>
        private readonly List<string> _unbound = new List<string>();

        private Func<MyPlanet, bool> _hasWater;
        private Func<Vector3D, MyPlanet, float?> _getDepth;
        private Func<Vector3D, MyPlanet> _getClosestWater;
        private Func<MyPlanet, MyTuple<float, float>> _getPhysicsData;

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------

        /// <summary>
        /// MUST be called from LoadData. See the class comment.
        /// </summary>
        public void Register()
        {
            if (_registered) return;
            try
            {
                MyAPIGateway.Utilities.RegisterMessageHandler(Channel, OnMessage);
                _registered = true;
                Log.Info("Water API: listening on channel " + Channel);
            }
            catch (Exception ex)
            {
                Log.Error("Water API: could not register message handler", ex);
            }
        }

        public void Unload()
        {
            if (!_registered) return;
            try
            {
                MyAPIGateway.Utilities.UnregisterMessageHandler(Channel, OnMessage);
            }
            catch (Exception ex)
            {
                Log.Error("Water API: could not unregister message handler", ex);
            }
            finally
            {
                _registered = false;
                IsReady = false;
                _hasWater = null;
                _getDepth = null;
                _getClosestWater = null;
                _getPhysicsData = null;
                _unbound.Clear();
            }
        }

        private void OnMessage(object payload)
        {
            try
            {
                var table = payload as Dictionary<string, Delegate>;
                if (table == null) return;      // not for us, or an echo

                var verify = Bind<Func<int, string, bool>>(table, "VerifyVersion");
                if (verify == null)
                {
                    Log.Info("Water API: table arrived without VerifyVersion; ignoring it");
                    return;
                }

                if (!verify(ApiVersion, "ProceduralSystems"))
                {
                    VersionRejected = true;
                    Log.Error("Water API: version " + ApiVersion + " rejected by Water Mod. " +
                              "Lava will still appear -- it comes from Data/WaterConfig.xml, " +
                              "not from this API -- but it will not burn.", null);
                    return;
                }

                _hasWater = Bind<Func<MyPlanet, bool>>(table, "HasWater");
                _getDepth = Bind<Func<Vector3D, MyPlanet, float?>>(table, "GetDepth");
                _getClosestWater = Bind<Func<Vector3D, MyPlanet>>(table, "GetClosestWater");
                _getPhysicsData = Bind<Func<MyPlanet, MyTuple<float, float>>>(table, "GetPhysicsData");

                IsReady = _getDepth != null;

                Log.Info("Water API: connected, " + ResolvedMethodCount + " method(s) bound" +
                         (_unbound.Count > 0 ? ", unbound: " + string.Join(", ", _unbound.ToArray()) : ""));

                if (!IsReady)
                    Log.Error("Water API: GetDepth did not bind, so nothing can tell how deep " +
                              "in the lava anything is. Lava damage is off.", null);
            }
            catch (Exception ex)
            {
                Log.Error("Water API: failed while reading the method table", ex);
            }
        }

        private T Bind<T>(Dictionary<string, Delegate> table, string name) where T : class
        {
            Delegate d;
            if (!table.TryGetValue(name, out d) || d == null)
            {
                if (!_unbound.Contains(name)) _unbound.Add(name);
                return null;
            }

            T typed = d as T;
            if (typed == null)
            {
                // Present but the wrong shape. That is a signature change, and
                // it is worth saying so by name rather than reporting "missing".
                if (!_unbound.Contains(name)) _unbound.Add(name + " (wrong signature)");
                return null;
            }

            ResolvedMethodCount++;
            return typed;
        }

        // ------------------------------------------------------------------
        //  Wrappers. Every one is safe to call before the handshake.
        // ------------------------------------------------------------------

        /// <summary>Does this planet have a liquid surface right now?</summary>
        public bool HasLiquid(MyPlanet planet)
        {
            if (planet == null || _hasWater == null) return false;
            try { return _hasWater(planet); }
            catch (Exception ex) { Log.Error("Water API: HasWater threw", ex); return false; }
        }

        /// <summary>
        /// Depth at a world position: NEGATIVE below the surface, positive
        /// above it. The sign is Water Mod's, not a convention of ours --
        /// WaterPhysicsComponentBase computes pressure as
        /// Density * g * Math.Max(-FluidDepth, 0), which is only non-zero when
        /// the value is negative.
        ///
        /// Returns null when there is no liquid there, which is not the same as
        /// zero and must not be treated as "exactly at the surface".
        /// </summary>
        public float? Depth(Vector3D position, MyPlanet planet)
        {
            if (planet == null || _getDepth == null) return null;
            try { return _getDepth(position, planet); }
            catch (Exception ex) { Log.Error("Water API: GetDepth threw", ex); return null; }
        }

        /// <summary>The planet whose liquid is nearest, or null.</summary>
        public MyPlanet ClosestLiquid(Vector3D position)
        {
            if (_getClosestWater == null) return null;
            try { return _getClosestWater(position); }
            catch (Exception ex) { Log.Error("Water API: GetClosestWater threw", ex); return null; }
        }

        /// <summary>
        /// (density kg/m3, buoyancy multiplier) for a planet's liquid.
        ///
        /// Read-only, and the reason it is bound at all is that
        /// Data/WaterConfig.xml carries its physics in BUOYANCY rather than in
        /// a material -- a mod cannot bind a water to a material it declares in
        /// its own config file, because the whole document is deserialised
        /// before any of it is registered. So the density Water Mod actually
        /// applied is density * buoyancy, and /procsys doctor prints it. If
        /// that product ever stops matching the file, this is what shows it.
        /// </summary>
        public bool TryGetLiquidDensity(MyPlanet planet, out float effectiveDensity)
        {
            effectiveDensity = 0f;
            if (planet == null || _getPhysicsData == null) return false;
            try
            {
                MyTuple<float, float> t = _getPhysicsData(planet);
                effectiveDensity = t.Item1 * t.Item2;
                return effectiveDensity > 0f;
            }
            catch (Exception ex)
            {
                Log.Error("Water API: GetPhysicsData threw", ex);
                return false;
            }
        }

        /// <summary>One line for /procsys doctor.</summary>
        public string Status()
        {
            if (IsReady)
                return "connected (" + ResolvedMethodCount + " methods" +
                       (_unbound.Count > 0 ? ", " + _unbound.Count + " unbound" : "") + ")";
            if (VersionRejected)
                return "present but rejected our API version " + ApiVersion +
                       " -- lava appears but does not burn";
            if (_registered)
                return "not detected -- Water Mod is not in this world, so there is no lava " +
                       "to burn anybody";
            return "not registered";
        }
    }
}
