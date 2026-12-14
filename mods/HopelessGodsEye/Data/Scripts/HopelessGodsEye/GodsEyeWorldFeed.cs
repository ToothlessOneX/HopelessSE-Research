// WORLD DATA FOR THE HUD (mod; the same jobs as the plugin's WorldFeed, Mod API only).
//
// What the core cannot know: the player's GPS markers, gravity and weather at
// the view, the ore under the cursor, the real ground under a picked point,
// your ship's weapon ranges, your ship for routes (mass, speed limit,
// hydrogen), Hopeless Encounters' sites, and the target's numbers. Each is
// read on its own slow clock (never every frame) and capped, so a huge grid
// costs a bounded slice of a second. Bookmarks (MARK / B1..B3) are kept per
// screen in this mod's local storage on the player's PC.
//
// Ore: the voxel body under the point (the nearest planet, or the asteroid
// whose box holds it) is read with its own GetMaterialAt, at 1, 5, 15 and 35 m
// toward its centre; the first material that gives an ore other than stone wins.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessGodsEye
{
    public class WorldFeed
    {
        public const int MaxBlocks = 20000;
        double _gpsAt = -10, _envAt = -10, _oreAt = -10, _weaponsAt = -10, _detailAt = -10, _shipAt = -10;
        long _detailId;
        GridDetail _detail;
        readonly List<IMyGps> _gps = new List<IMyGps>();
        readonly List<IMySlimBlock> _slims = new List<IMySlimBlock>();
        readonly List<double> _ranges = new List<double>();
        MyPlanet _planet;
        public static int GpsReads, DetailReads, OreReads, WeatherReads, Failures;
        public static string LastFailure = "";

        public void Fill(EyeWorld w, EyeScene scene, ViewPlan last, IMyCubeBlock screen, double now)
        {
            try
            {
                Vector3D focus = new Vector3D(last.Focus.X, last.Focus.Y, last.Focus.Z);
                if (last.Distance <= 0) focus = screen.GetPosition();
                _planet = MyGamePruningStructure.GetClosestPlanet(focus);
                var planet = _planet;
                w.GroundSnap = planet == null ? (Func<V3, V3>)null : p =>
                {
                    var q = new Vector3D(p.X, p.Y, p.Z);
                    var g = planet.GetClosestSurfacePointGlobal(ref q);
                    return new V3(g.X, g.Y, g.Z);
                };

                if (w.OreAt == null) w.OreAt = OreProbe.At;
                if (now - _gpsAt > 2) { _gpsAt = now; Gps(w); }
                if (now - _envAt > 1) { _envAt = now; Environment(w, focus); }
                if (now - _oreAt > 0.5) { _oreAt = now; Ore(w, scene.Ui); }
                if (now - _weaponsAt > 5) { _weaponsAt = now; Weapons(w, screen); }
                if (now - _shipAt > 2) { _shipAt = now; Ship(w, screen, now); }
                Encounters(w, now);
                var t = last.Target;
                if (t != null && (t.Kind == ContactKind.Ship || t.Kind == ContactKind.Station))
                {
                    if (t.Id != _detailId || now - _detailAt > 2) { _detailAt = now; _detailId = t.Id; _detail = Detail(t); }
                }
                // Contacts come from a pool: put the detail back on whichever contact has its id now.
                for (int i = 0; i < w.Contacts.Count; i++) if (w.Contacts[i].Id == _detailId) w.Contacts[i].Detail = _detail;
            }
            catch (Exception e)
            {
                Failures++;
                LastFailure = e.Message;
                if (Failures <= 3) Credit.Log("world data failed (logged 3 times at most): " + e);
            }
        }

        void Gps(EyeWorld w)
        {
            w.Waypoints.Clear();
            var p = MyAPIGateway.Session.Player;
            if (p == null || MyAPIGateway.Session.GPS == null) return;
            _gps.Clear();
            MyAPIGateway.Session.GPS.GetGpsList(p.IdentityId, _gps);
            for (int i = 0; i < _gps.Count && w.Waypoints.Count < 64; i++)
            {
                var g = _gps[i];
                if (g == null || !g.ShowOnHud) continue;
                var c = g.GPSColor;
                w.Waypoints.Add(new Waypoint { Name = g.Name ?? "", Position = new V3(g.Coords.X, g.Coords.Y, g.Coords.Z), Color = new Rgba(c.R, c.G, c.B) });
            }
            GpsReads++;
        }

        void Environment(EyeWorld w, Vector3D focus)
        {
            float interference;
            Vector3 g = MyAPIGateway.Physics.CalculateNaturalGravityAt(focus, out interference);
            w.GravityG = g.Length() / 9.81;
            w.Weather = ""; w.WeatherIntensity = 0;
            var we = MyAPIGateway.Session.WeatherEffects;
            if (we != null)
            {
                string name = we.GetWeather(focus);
                if (!string.IsNullOrEmpty(name) && name != "Clear") { w.Weather = name; w.WeatherIntensity = we.GetWeatherIntensity(focus); }
                WeatherReads++;
            }
        }

        void Ore(EyeWorld w, UiState ui)
        {
            w.CursorOre = "";
            if (!ui.HasCursorGround || _planet == null) return;
            var p = new Vector3D(ui.CursorGround.X, ui.CursorGround.Y, ui.CursorGround.Z);
            // Half a metre under the surface, inside the voxels.
            Vector3D down = Vector3D.Normalize(_planet.PositionComp.GetPosition() - p);
            var q = p + down * 0.5;
            var mat = _planet.GetMaterialAt(ref q);
            if (mat == null) return;
            w.CursorOre = !string.IsNullOrEmpty(mat.MinedOre) ? mat.MinedOre : mat.Id.SubtypeName;
            OreReads++;
        }

        void Weapons(EyeWorld w, IMyCubeBlock screen)
        {
            w.WeaponRanges.Clear();
            _ranges.Clear();
            var grid = screen.CubeGrid;
            if (grid == null) return;
            _slims.Clear();
            grid.GetBlocks(_slims, b => b.FatBlock is Sandbox.ModAPI.Ingame.IMyLargeTurretBase);
            for (int i = 0; i < _slims.Count; i++)
            {
                var tb = _slims[i].FatBlock as Sandbox.ModAPI.Ingame.IMyLargeTurretBase;
                if (tb != null && tb.IsFunctional) _ranges.Add(tb.Range);
            }
            _ranges.Sort((a, b) => b.CompareTo(a));
            for (int i = 0; i < _ranges.Count; i++)
                if (i == 0 || Math.Abs(_ranges[i] - _ranges[i - 1]) > 1) w.WeaponRanges.Add(_ranges[i]);
        }

        // ---- system map: Hopeless Encounters' sites (read only) -------------

        static double s_encAt = -100;
        static readonly List<EncounterMark> s_enc = new List<EncounterMark>();
        static bool s_encLogged;
        public static int EncounterReads, EncounterCount;
        public static string EncounterNote = "not read yet";

        /// <summary>Hopeless Encounters' saved state (sandbox variable), read every 10 s for all screens; nothing is written.</summary>
        static void Encounters(EyeWorld w, double now)
        {
            if (now - s_encAt > 10 || now < s_encAt)
            {
                s_encAt = now;
                try
                {
                    string xml;
                    if (MyAPIGateway.Utilities != null && MyAPIGateway.Utilities.GetVariable<string>(EncounterState.Variable, out xml) && !string.IsNullOrEmpty(xml))
                    {
                        var l = EncounterState.Parse(xml);
                        s_enc.Clear(); s_enc.AddRange(l);
                        EncounterReads++; EncounterCount = l.Count;
                        EncounterNote = l.Count + " active from " + xml.Length + " chars";
                    }
                    else { s_enc.Clear(); EncounterCount = 0; EncounterNote = "no Hopeless Encounters state in this world" + (MyAPIGateway.Multiplayer != null && !MyAPIGateway.Multiplayer.IsServer ? " (client: the server keeps it)" : ""); }
                }
                catch (Exception e) { EncounterNote = "read failed: " + e.Message; }
                if (!s_encLogged) { s_encLogged = true; Credit.Log("system map: encounters: " + EncounterNote); }
            }
            w.Encounters.Clear();
            w.Encounters.AddRange(s_enc);
        }

        // ---- system map: your ship for routes ---------------------------------

        double _h2Last = -1, _h2At = -1;
        public static double LastH2PerNsDef = -1, LastH2PerNsMeasured = -1;
        public static int H2Samples;
        readonly List<IMySlimBlock> _shipBlocks = new List<IMySlimBlock>();

        /// <summary>
        /// Mass (ship controller, else physics), the speed limit (environment
        /// definition), hydrogen in the tanks, and litres per newton-second of
        /// hydrogen thrust: from the definitions (MaxPowerConsumption over
        /// efficiency x energy density, per newton of MaxThrust), then MEASURED in
        /// flight - tank litres gone over thrust x time, when the ship has thrust
        /// on and no tank gained - and the measure wins once it has a sample.
        /// </summary>
        void Ship(EyeWorld w, IMyCubeBlock screen, double now)
        {
            w.ShipMassKg = -1; w.MaxSpeed = -1; w.H2StoredL = -1; w.H2CapacityL = -1; w.H2LitresPerNs = -1; w.H2Measured = false;
            var grid = screen.CubeGrid;
            if (grid == null) return;
            if (w.Home == HomeKind.Station) { _h2Last = -1; return; }     // a static base does not fly: no mass, fuel or speed for routes
            try
            {
                var env = Sandbox.Definitions.MyDefinitionManager.Static.EnvironmentDefinition;
                if (env != null) w.MaxSpeed = grid.GridSizeEnum == VRage.Game.MyCubeSize.Large ? env.LargeShipMaxSpeed : env.SmallShipMaxSpeed;
            }
            catch { }
            _shipBlocks.Clear();
            grid.GetBlocks(_shipBlocks, b => b.FatBlock != null);
            double cap = 0, stored = 0, defL = 0, defN = 0, thrustNow = 0;
            bool anyH2Thrust = false;
            for (int i = 0; i < _shipBlocks.Count && i < MaxBlocks; i++)
            {
                var fb = _shipBlocks[i].FatBlock;
                var sc = fb as Sandbox.ModAPI.Ingame.IMyShipController;
                if (sc != null && w.ShipMassKg < 0 && sc.IsFunctional)
                {
                    try { w.ShipMassKg = sc.CalculateShipMass().PhysicalMass; } catch { }
                }
                var cb = fb as MyCubeBlock;
                var tank = fb as Sandbox.ModAPI.Ingame.IMyGasTank;
                if (tank != null && tank.IsFunctional)
                {
                    var td = cb != null ? cb.BlockDefinition as Sandbox.Definitions.MyGasTankDefinition : null;
                    if (td != null && td.StoredGasId.SubtypeName == "Hydrogen") { cap += tank.Capacity; stored += tank.Capacity * tank.FilledRatio; }
                    continue;
                }
                var th = fb as Sandbox.ModAPI.Ingame.IMyThrust;
                if (th == null || !th.IsFunctional) continue;
                var thd = cb != null ? cb.BlockDefinition as Sandbox.Definitions.MyThrustDefinition : null;
                if (thd == null || thd.FuelConverter == null || thd.FuelConverter.FuelId.SubtypeName != "Hydrogen") continue;
                anyH2Thrust = true;
                try
                {
                    var gas = Sandbox.Definitions.MyDefinitionManager.Static.GetDefinition<Sandbox.Definitions.MyGasProperties>(thd.FuelConverter.FuelId);
                    var mt = fb as Sandbox.ModAPI.IMyThrust;
                    double pmul = mt != null ? mt.PowerConsumptionMultiplier : 1;
                    if (gas != null && gas.EnergyDensity > 0 && thd.FuelConverter.Efficiency > 0)
                    {
                        defL += thd.MaxPowerConsumption * pmul / (thd.FuelConverter.Efficiency * gas.EnergyDensity);
                        defN += th.MaxThrust;
                    }
                }
                catch { }
                thrustNow += th.CurrentThrust;
            }
            if (w.ShipMassKg < 0 && grid.Physics != null) w.ShipMassKg = grid.Physics.Mass;
            if (!string.IsNullOrEmpty(w.DockedTo))
            {
                // Docked: the controller's mass can take in what the ship is locked to.
                // Use the ship's own grids (rotor, piston and hinge parts included).
                double own = OwnMass(grid);
                if (own > 0)
                {
                    if (w.DockedTo != _dockLogged) { _dockLogged = w.DockedTo; Credit.Log(string.Format("system map: docked at '{0}': controller mass {1:0} kg, own grids {2:0} kg; routes use own", w.DockedTo, w.ShipMassKg, own)); }
                    w.ShipMassKg = own;
                }
            }
            else _dockLogged = "";
            if (cap > 0) { w.H2CapacityL = cap; w.H2StoredL = stored; }
            if (!anyH2Thrust) { _h2Last = -1; return; }
            double def = defN > 0 ? defL / defN : -1;
            LastH2PerNsDef = def;
            // Measure: litres gone over newton-seconds of thrust since the last read.
            if (_h2Last >= 0 && _h2At >= 0 && cap > 0)
            {
                double dt = now - _h2At, used = _h2Last - stored, ns = thrustNow * dt;
                if (dt > 0.5 && dt < 10 && ns > 1e5 && used > 0)
                {
                    double m = used / ns;
                    if (def <= 0 || (m > def * 0.2 && m < def * 5))
                    {
                        LastH2PerNsMeasured = LastH2PerNsMeasured < 0 ? m : LastH2PerNsMeasured * 0.7 + m * 0.3;
                        H2Samples++;
                        if (H2Samples <= 3) Credit.Log(string.Format("system map: hydrogen measured {0:G4} L/Ns (definitions say {1:G4}); {2:0} L over {3:0} kNs", m, def, used, ns / 1000));
                    }
                }
            }
            _h2Last = cap > 0 ? stored : -1; _h2At = now;
            if (LastH2PerNsMeasured > 0) { w.H2LitresPerNs = LastH2PerNsMeasured; w.H2Measured = true; }
            else w.H2LitresPerNs = def;
        }

        string _dockLogged = "";
        readonly List<IMyCubeGrid> _ownGrids = new List<IMyCubeGrid>();

        double OwnMass(IMyCubeGrid grid)
        {
            _ownGrids.Clear();
            try { MyAPIGateway.GridGroups.GetGroup(grid, VRage.Game.ModAPI.GridLinkTypeEnum.Mechanical, _ownGrids); } catch { }
            if (_ownGrids.Count == 0) _ownGrids.Add(grid);
            double m = 0;
            foreach (var g in _ownGrids) if (g != null && g.Physics != null && !g.IsStatic) m += g.Physics.Mass;
            return m;
        }

        GridDetail Detail(Contact t)
        {
            var grid = MyAPIGateway.Entities.GetEntityById(t.Id) as IMyCubeGrid;
            if (grid == null) return null;
            var d = new GridDetail { Own = t.Rel == Relation.Self || t.Rel == Relation.Own };
            _slims.Clear();
            grid.GetBlocks(_slims, null);
            int n = Math.Min(_slims.Count, MaxBlocks);
            d.Blocks = _slims.Count;
            double vol = 0, max = 0;
            for (int i = 0; i < n; i++)
            {
                var s = _slims[i];
                d.MassKg += s.Mass;
                if (!s.IsFullIntegrity || s.CurrentDamage > 0) d.Damaged++;
                if (!d.Own) continue;
                var fb = s.FatBlock;
                if (fb == null) continue;
                var pp = fb as Sandbox.ModAPI.Ingame.IMyPowerProducer;
                if (pp != null) { d.PowerMW += pp.CurrentOutput; d.PowerMaxMW += pp.MaxOutput; }
                var th = fb as Sandbox.ModAPI.Ingame.IMyThrust;
                if (th != null) d.ThrustN += th.MaxEffectiveThrust;
                var ent = fb as VRage.Game.Entity.MyEntity;
                if (ent != null && ent.HasInventory)
                    for (int k = 0; k < ent.InventoryCount; k++)
                    {
                        var inv = ent.GetInventoryBase(k);
                        if (inv == null) continue;
                        vol += (double)inv.CurrentVolume; max += (double)inv.MaxVolume;
                    }
            }
            d.CargoFill = max > 0 ? vol / max : 0;
            DetailReads++;
            return d;
        }

        // ---- bookmarks, per screen, in this mod's local storage ----
        static string MarksFile(string key)
        {
            var sb = new StringBuilder("marks-");
            foreach (char ch in key) sb.Append(char.IsLetterOrDigit(ch) || ch == '-' ? ch : '_');
            return sb.Append(".txt").ToString();
        }

        public static void LoadMarks(string key, UiState ui)
        {
            try
            {
                string f = MarksFile(key);
                if (!MyAPIGateway.Utilities.FileExistsInLocalStorage(f, typeof(WorldFeed))) return;
                string all;
                using (var r = MyAPIGateway.Utilities.ReadFileInLocalStorage(f, typeof(WorldFeed))) all = r.ReadToEnd();
                var c = System.Globalization.CultureInfo.InvariantCulture;
                var lines = all.Split('\n');
                for (int i = 0; i < lines.Length && i < ui.Marks.Length; i++)
                {
                    var n = lines[i].Trim().Split(' ');
                    if (n.Length != 4) continue;
                    ui.Marks[i] = new Mark { Set = true, Focus = new V3(double.Parse(n[0], c), double.Parse(n[1], c), double.Parse(n[2], c)), Distance = double.Parse(n[3], c) };
                }
            }
            catch (Exception e) { Credit.Log("could not read bookmarks: " + e.Message); }
        }

        public static void SaveMarks(string key, UiState ui)
        {
            try
            {
                var c = System.Globalization.CultureInfo.InvariantCulture;
                var sb = new StringBuilder();
                foreach (var m in ui.Marks)
                    sb.Append(m.Set ? m.Focus.X.ToString("R", c) + " " + m.Focus.Y.ToString("R", c) + " " + m.Focus.Z.ToString("R", c) + " " + m.Distance.ToString("R", c) : "-").Append('\n');
                using (var w = MyAPIGateway.Utilities.WriteFileInLocalStorage(MarksFile(key), typeof(WorldFeed))) w.Write(sb.ToString());
            }
            catch (Exception e) { Credit.Log("could not save bookmarks: " + e.Message); }
        }
    }

    /// <summary>The ore under a point, for SURVEY and the system map's ore by planet.</summary>
    public static class OreProbe
    {
        static readonly double[] Depths = { 1, 5, 15, 35 };
        static readonly List<IMyVoxelBase> s_voxels = new List<IMyVoxelBase>();
        static double s_listedAt = -100;
        public static int Probes, Found, Failures;

        public static void Forget() { s_voxels.Clear(); s_listedAt = -100; }

        public static string At(V3 p)
        {
            try
            {
                var q = new Vector3D(p.X, p.Y, p.Z);
                MyVoxelBase body = Body(q);
                if (body == null) return "";
                Vector3D center = body.PositionComp.WorldAABB.Center;
                var planet = body as MyPlanet;
                if (planet != null) center = planet.PositionComp.GetPosition();
                Vector3D down = center - q;
                if (down.LengthSquared() < 1) return "";
                down.Normalize();
                Probes++;
                for (int i = 0; i < Depths.Length; i++)
                {
                    var at = q + down * Depths[i];
                    var mat = body.GetMaterialAt(ref at);
                    if (mat == null) continue;
                    string ore = mat.MinedOre ?? "";
                    if (ore.Length > 0 && !string.Equals(ore, "Stone", StringComparison.OrdinalIgnoreCase)) { Found++; return ore; }
                }
                return "";
            }
            catch (Exception e) { Failures++; if (Failures <= 3) Credit.Log("survey: ore probe failed: " + e.Message); return ""; }
        }

        static MyVoxelBase Body(Vector3D q)
        {
            var planet = MyGamePruningStructure.GetClosestPlanet(q);
            if (planet != null && Vector3D.Distance(q, planet.PositionComp.GetPosition()) < planet.AverageRadius * 1.2) return planet;
            double now = MyAPIGateway.Session.ElapsedPlayTime.TotalSeconds;
            if (now - s_listedAt > 5)
            {
                s_listedAt = now;
                s_voxels.Clear();
                MyAPIGateway.Session.VoxelMaps.GetInstances(s_voxels, v => v is IMyVoxelMap);
            }
            MyVoxelBase best = null; double bd = double.MaxValue;
            foreach (var v in s_voxels)
            {
                var vb = v as MyVoxelBase;
                if (vb == null || vb.MarkedForClose) continue;
                var box = vb.PositionComp.WorldAABB;
                if (box.Contains(q) == ContainmentType.Disjoint) continue;
                double d = Vector3D.DistanceSquared(q, box.Center);
                if (d < bd) { bd = d; best = vb; }
            }
            return best;
        }
    }
}
