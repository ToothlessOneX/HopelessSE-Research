// The hook into Hopeless Water: read-only, by reflection, on the game thread. Water is not changed.
// For each planet: Water's own manifest object (its ocean mask and lake outlines, pure array lookups that are safe on worker
// threads), the sea level and every lake level as Water places them in game (level * k + shift: PlanetWater.StillOn).
using System;
using System.Collections.Generic;
using System.Reflection;
using HopelessBiosphere.Core;
using Sandbox.Engine.Voxels.Planet;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Planet;
using Sandbox.Game.World;
using VRage.Voxels;
using VRageMath;

namespace HopelessBiosphere
{
    /// <summary>One planet's water as Seabed needs it. Immutable once published; read by worker threads.</summary>
    delegate bool ClimateFn(Vector3D d, double surfM, out double meanC, out double dayRangeC);

    sealed class WaterView
    {
        public ClimateFn Climate;                               // Water's Manifest.ClimateAt (pure lookup); null before manifest v3
        public double SeaSurfM = double.NaN; public double[] LakeSurfM;   // each level as the manifest's height over its radius
        public MyPlanetMaterialProvider Provider;
        public Func<Vector3D, bool> Ocean, OceanNear; public Func<Vector3D, int> LakeAt;
        public double Sea = double.NaN; public WaterKind SeaKind;
        public double[] LakeLevel; public WaterKind[] LakeKind;
        public object[] Mat;                                    // our PlanetMaterial for each SeabedKind (index), built for this planet
        public string Name;
        /// <summary>The shape's base radius: the game's SampledHeight is metres over THIS radius (measured from MyPlanetShapeProvider IL
        /// 2026-10-31: SignedDistance = |p| - m_radius - height), so the ground radius is ShapeRadius + SampledHeight.</summary>
        public float ShapeRadius;
        public LandView Land;                                   // v0.41.0 land biomes (null: no v6 climate or land off)
        public int Said;                                        // probe: first sample logged (0/1, set with Interlocked)
    }

    static class WaterLink
    {
        internal static volatile WaterView[] Views = new WaterView[0];
        internal static int EnvRefreshes;   // v0.21.1 probe: planets whose environment sectors were closed for a rescan
        static bool _nearSaid; static Type _pw; static MethodInfo _for, _shift; static FieldInfo _by; static bool _looked, _missingSaid;
        static readonly Dictionary<MyPlanet, string> _said = new Dictionary<MyPlanet, string>(); static MySession _session;   // v0.22.1: per planet object, cleared per session
        sealed class Cached { public object M; public double K, Shift; public WaterView View; }
        static readonly Dictionary<long, Cached> _cache = new Dictionary<long, Cached>();

        static bool Find()
        {
            if (_pw != null) return true;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = a.GetType("HopelessWater.PlanetWater", false);
                if (t == null) continue;
                _pw = t;
                _for = t.GetMethod("For", BindingFlags.NonPublic | BindingFlags.Static);
                _shift = t.GetMethod("Shift", BindingFlags.NonPublic | BindingFlags.Static);
                _by = t.GetField("_by", BindingFlags.NonPublic | BindingFlags.Static);
                Plugin.Log("Hopeless Water found (" + a.GetName().Name + " " + a.GetName().Version + "): For " + (_for != null) + ", Shift " + (_shift != null) + ", _by " + (_by != null));
                if (_for == null || _shift == null || _by == null) { _pw = null; Plugin.Log("ERROR: Water's PlanetWater has changed; Seabed stays off"); _looked = true; return false; }
                return true;
            }
            if (!_missingSaid) { Plugin.Log("Hopeless Water is not loaded: Seabed does nothing until it is"); _missingSaid = true; }
            return false;
        }

        // v0.38.1 the ONE shared clock (owner 2026-11-02): Hopeless Water's season clock, HopelessWorlds.Net.WorldSeconds (the world's play time,
        // the server's on a client) over HopelessWorlds.IceSeason.DaySeconds (a season day: a year in 96 h of play). Read, never kept by us.
        static MethodInfo _worldSec; static double _daySec = double.NaN; static bool _clockLooked;
        /// <summary>Days on the shared season clock since the world began (not wrapped at a year); NaN when Water or its clock is missing.</summary>
        internal static double SharedDays()
        {
            try
            {
                if (!_clockLooked)
                {
                    if (_pw == null && !Find()) return double.NaN;
                    _clockLooked = true; var a = _pw.Assembly;
                    var net = a.GetType("HopelessWorlds.Net", false); var ice = a.GetType("HopelessWorlds.IceSeason", false);
                    _worldSec = net == null ? null : net.GetMethod("WorldSeconds", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                    var f = ice == null ? null : ice.GetField("DaySeconds", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
                    if (f != null) _daySec = Convert.ToDouble(f.IsLiteral ? f.GetRawConstantValue() : f.GetValue(null));
                    Plugin.Log("shared clock: Water's season clock " + (_worldSec != null && _daySec > 0 ? "found (a season day is " + _daySec.ToString("0.0") + " s)" : "NOT found (Net.WorldSeconds " + (_worldSec != null) + ", IceSeason.DaySeconds " + _daySec + "): the fish wait"));
                }
                if (_worldSec == null || !(_daySec > 0)) return double.NaN;
                return (double)_worldSec.Invoke(null, null) / _daySec;
            }
            catch (Exception e) { Probe.Error("water_link.clock", e); return double.NaN; }
        }

        internal static void Refresh()
        {
            if (MySession.Static == null || !MySession.Static.Ready) { Probe.Set("water_link.state", "waiting for the session"); return; }
            if (_looked && _pw == null) { Probe.Set("water_link.state", "Hopeless Water's API changed: seabed off"); return; }
            if (!Find()) { Probe.Set("water_link.state", "Hopeless Water not loaded yet"); return; }
            // v0.22.1 (owner 2026-11-01 22:32: "still seing some trees in the water ... i started a new one"): what was done per planet was
            // kept by planet EntityId across worlds; a new world from the same scenario has the same ids, so in the new world the seabed
            // was never switched on: no re-mesh, no tree rescan (log 22:00: no "seabed on" lines). Everything per planet is forgotten when
            // the session changes, and the 'done' record is kept per planet object.
            if (!ReferenceEquals(_session, MySession.Static))
            {
                if (_session != null) Plugin.Log("water link: new session (" + MySession.Static.Name + "): planets will be switched on again (" + _said.Count + " forgotten)");
                _session = MySession.Static; _said.Clear(); _cache.Clear(); Views = new WaterView[0]; Probe.Count("water_link.sessions");
            }
            Probe.Count("water_link.refreshes");
            var planets = MyPlanets.GetPlanets(); if (planets == null) return;
            var next = new List<WaterView>(); var old = Views;
            foreach (var planet in planets)
            {
                if (planet == null || planet.Closed || planet.Provider == null || planet.Provider.Material == null) continue;
                var v = Build(planet);
                if (v == null) { Probe.Set("water_link.planet." + planet.StorageName, "no water view (see water_link.build counters)"); continue; }
                next.Add(v); Probe.Set("water_link.planet." + planet.StorageName, "water view: " + v.Name + ", sea " + (double.IsNaN(v.Sea) ? "none" : v.Sea.ToString("F0") + " m") + ", " + v.LakeLevel.Length + " lakes");
                Probe.Set("water_link.state", Views.Length + " planets with water");
                string key = v.Sea.ToString("F1") + "/" + v.LakeLevel.Length;
                string was; _said.TryGetValue(planet, out was);
                if (was != key)
                {
                    _said[planet] = key; Probe.Count("water_link.switched_on");
                    Plugin.Log("planet " + v.Name + ": sea " + (double.IsNaN(v.Sea) ? "none" : v.Sea.ToString("F1") + " m (" + v.SeaKind + ")") + ", " + v.LakeLevel.Length + " lakes; "
                        + (was == null ? "seabed on" : "levels changed") + ", planet re-meshed");
                    Publish(next, old);                          // the swap must see the view before the re-mesh reads materials
                    try { planet.Storage.NotifyChanged(planet.StorageMin, planet.StorageMax, MyStorageDataTypeFlags.Material); }
                    catch (Exception e) { Probe.Error("water_link.remesh " + v.Name, e); }
                    // v0.21.1 (owner 2026-11-01 21:25: "I still see trees and other land items on the seabed"): the game places trees,
                    // bushes and boulders per environment sector when the sector first loads, and keeps them. Sectors that loaded before
                    // Hopeless Water was found (log: 77556 environment asks at 21:14:51, seabed on at 21:15:01) kept their land items.
                    // Close every sector so each one is scanned again with our material: the same call as the game's own debug
                    // screen (MyGuiScreenDebugEnvironment.RefreshSectors). Game thread (Refresh runs from the plugin's update).
                    try
                    {
                        var env = planet.Components.Get<Sandbox.Game.Entities.Planet.MyPlanetEnvironmentComponent>();
                        if (env != null) { long asks = SeabedSwap.EnvAsks; env.CloseAll(); EnvRefreshes++; Plugin.Log("planet " + v.Name + ": environment sectors closed for a rescan (trees, bushes, boulders placed again with the seabed on; " + asks + " environment asks so far)"); }
                    }
                    catch (Exception e) { Probe.Error("water_link.environment_refresh " + v.Name, e); }
                }
            }
            Publish(next, old);
            try { ForestMap.Tick(); } catch (Exception e) { Probe.Error("forest.map.tick", e); }
        }

        static void Publish(List<WaterView> next, WaterView[] old)
        {
            // keep views of planets not yet rebuilt this pass, so the swap never loses a planet halfway through
            var all = new List<WaterView>(next);
            foreach (var o in old) if (!all.Exists(x => x.Provider == o.Provider)) all.Add(o);
            Views = all.ToArray();
        }

        static WaterView Build(MyPlanet planet)
        {
            var c = planet.PositionComp.GetPosition();
            var f = _for.Invoke(null, new object[] { c + Vector3D.Up * planet.MinimumRadius });   // makes Water read the manifest now
            if (f == null) { Probe.Count("water_link.build.no_water_for_planet"); return null; }
            var by = (System.Collections.IDictionary)_by.GetValue(null);
            object e; lock (by) e = by.Contains(planet.EntityId) ? by[planet.EntityId] : null;
            if (e == null) { Probe.Count("water_link.build.planet_not_in_water_list"); return null; }
            var m = e.GetType().GetField("M").GetValue(e); if (m == null) { Probe.Count("water_link.build.no_manifest_yet"); return null; }
            double k = (double)e.GetType().GetField("K").GetValue(e);
            double shift = (double)_shift.Invoke(null, new object[] { planet, e });
            Cached was;   // the same manifest at the same scale and shift: keep the view (no rebuild, no re-mesh)
            if (_cache.TryGetValue(planet.EntityId, out was) && ReferenceEquals(was.M, m) && was.K == k && was.Shift == shift && was.View.Provider == planet.Provider.Material) return was.View;
            var mt = m.GetType();
            var v = new WaterView { Provider = planet.Provider.Material, ShapeRadius = planet.Provider.Shape.Radius, Name = planet.Generator != null ? planet.Generator.Id.SubtypeName : planet.StorageName };
            v.Ocean = (Func<Vector3D, bool>)mt.GetMethod("Ocean").CreateDelegate(typeof(Func<Vector3D, bool>), m);
            v.LakeAt = (Func<Vector3D, int>)mt.GetMethod("LakeAt").CreateDelegate(typeof(Func<Vector3D, int>), m);
            var near = mt.GetMethod("OceanNear"); if (near == null && !_nearSaid) { _nearSaid = true; Plugin.Log("Hopeless Water has no OceanNear: sea beaches only inside the ocean mask"); } if (near != null) v.OceanNear = (Func<Vector3D, bool>)near.CreateDelegate(typeof(Func<Vector3D, bool>), m);   // shore outside the mask (null: older Water, no sea beach above the line)
            double sea = (double)mt.GetField("SeaRadius").GetValue(m);
            byte seaKind = (byte)mt.GetField("SeaKind").GetValue(m), seaSalt = (byte)mt.GetField("SeaSalt").GetValue(m);
            v.Sea = double.IsNaN(sea) ? double.NaN : sea * k + shift;
            v.SeaKind = seaKind != 0 ? WaterKind.Other : seaSalt != 0 ? WaterKind.SaltSea : WaterKind.FreshSea;
            var lakes = (Array)mt.GetField("Lakes").GetValue(m);
            var lk = (byte[])mt.GetField("LakeKind").GetValue(m);
            int n = lakes == null ? 0 : lakes.Length;
            v.LakeLevel = new double[n]; v.LakeKind = new WaterKind[n]; v.LakeSurfM = new double[n];
            double R = (double)mt.GetField("R").GetValue(m);
            if (mt.GetField("ClimMean").GetValue(m) != null)
                v.Climate = (ClimateFn)mt.GetMethod("ClimateAt").CreateDelegate(typeof(ClimateFn), m);
            v.SeaSurfM = sea - R;
            FieldInfo lev = n > 0 ? lakes.GetValue(0).GetType().GetField("Level") : null;
            for (int i = 0; i < n; i++)
            {
                double raw = (double)lev.GetValue(lakes.GetValue(i));
                v.LakeLevel[i] = raw * k + shift; v.LakeSurfM[i] = raw - R;
                v.LakeKind[i] = lk == null || i >= lk.Length || lk[i] == 0 ? WaterKind.Lake : WaterKind.Other;
            }
            v.Mat = SeabedSwap.MaterialsFor(planet);
            try { v.Land = LandSwap.Build(planet, m, k, shift, R); } catch (Exception ex) { Probe.Error("land.build " + v.Name, ex); v.Land = null; }
            try { ForestMap.Start(planet, v); } catch (Exception ex) { Probe.Error("forest.map.start " + v.Name, ex); }
            _cache[planet.EntityId] = new Cached { M = m, K = k, Shift = shift, View = v };
            return v;
        }
    }
}
