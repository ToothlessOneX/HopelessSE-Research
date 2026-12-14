// Station (v0.62.0): /bio station -- the test research facility (Core/Settlement/StationPlan.cs) built on the REAL ground in front of the
// player: every cell's ground height is read from the game's own surface (planet.GetClosestSurfacePointGlobal, the final surface with
// all its detail), the plan sets the floor 1 m over the highest point and runs every pillar and stair down to the ground, and the grid
// is spawned static (no moving physics). No terrain is changed. /bio station remove takes it away again.
// Single player / the host only (a spawned grid is made by the server). Probes: station.*.
using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage;
using VRage.Game;
using VRage.Game.Entity;
using VRage.ObjectBuilders;
using VRageMath;
using HopelessBiosphere.Settlement;

namespace HopelessBiosphere
{
    static class Station
    {
        static long _last;

        internal static string Build()
        {
            var ch = MySession.Static != null ? MySession.Static.LocalCharacter : null; if (ch == null) return "stand on a planet first";
            var me = ch.PositionComp.GetPosition(); var planet = MyGamePruningStructure.GetClosestPlanet(me); if (planet == null) return "no planet near you";
            var pc = planet.PositionComp.GetPosition(); var up = Vector3D.Normalize(me - pc);
            var look = Vector3D.Reject((Vector3D)ch.WorldMatrix.Forward, up); if (look.LengthSquared() < 1e-6) look = Vector3D.CalculatePerpendicularVector(up); look.Normalize();
            // the facility runs east-west in its own frame: its long axis (+X) across the player's view, 30 m in front of the player
            var right = Vector3D.Cross(look, up); var back = -look;
            int W = StationPlan.Width; double C = StationPlan.Cell;
            var baseP = me + look * (30 + StationPlan.ModD * C) - right * (W * C / 2) ; baseP = planet.GetClosestSurfacePointGlobal(ref baseP);
            var sw = System.Diagnostics.Stopwatch.StartNew(); int asks = 0;
            var cache = new Dictionary<long, double>();
            Func<int, int, double> ground = (x, z) =>
            {
                long key = ((long)x << 32) ^ (uint)z; double h; if (cache.TryGetValue(key, out h)) return h;
                var at = baseP + right * (x * C) + back * (z * C) + up * 200; var s = planet.GetClosestSurfacePointGlobal(ref at); asks++;
                h = (s - baseP).Dot(up); cache[key] = h; return h;
            };
            StationPlan plan;
            try { plan = StationPlan.Make(ground); }
            catch (Exception e) { Probe.Error("station.plan", e); return "plan failed: " + e.Message; }
            var origin = baseP + up * plan.OriginUpM;
            int skipped; MyEntity made; string err = Spawn(plan.Blocks, origin, -back, up, "Hopeless Station (test)", out skipped, out made); if (err != null) return err;
            _last = made.EntityId;
            string msg = "station built: " + plan.Report + "; ground asked " + asks + " times in " + sw.Elapsed.TotalMilliseconds.ToString("F0") + " ms" + (skipped > 0 ? "; " + skipped + " blocks of unknown type left out" : "");
            Probe.Set("station.last", msg); Probe.Count("station.built"); Plugin.Log("station: " + msg + " at " + origin);
            return msg + ". /bio station remove";
        }

        /// <summary>One static large grid from plan blocks: grid -Z = fwd (the plan's +Z = -fwd), +Y = up. Returns an error or null.</summary>
        static string Spawn(List<Block> blocks, Vector3D origin, Vector3D fwd, Vector3D up, string name, out int skipped, out MyEntity made, long owner = 0)
        {
            made = null; skipped = 0;
            var grid = new MyObjectBuilder_CubeGrid
            {
                GridSizeEnum = MyCubeSize.Large, IsStatic = true, DisplayName = name,
                PersistentFlags = VRage.ObjectBuilders.MyPersistentEntityFlags2.InScene | VRage.ObjectBuilders.MyPersistentEntityFlags2.CastShadows,
                PositionAndOrientation = new MyPositionAndOrientation(origin, fwd, up)
            };
            foreach (var b in blocks)
            {
                MyObjectBuilderType t; if (!MyObjectBuilderType.TryParse("MyObjectBuilder_" + b.Type, out t)) { skipped++; continue; }
                var ob = MyObjectBuilderSerializer.CreateNewObject(t, b.Subtype) as MyObjectBuilder_CubeBlock; if (ob == null) { skipped++; continue; }
                ob.Min = new SerializableVector3I(b.X, b.Y, b.Z);
                ob.BlockOrientation = new SerializableBlockOrientation((Base6Directions.Direction)(int)b.Fwd, (Base6Directions.Direction)(int)b.Up);
                ob.ColorMaskHSV = new SerializableVector3(0, -0.8f, 0.55f); ob.BuildPercent = 1; ob.IntegrityPercent = 1;
                if (owner != 0 && b.Type != "CubeBlock" && b.Type != "Conveyor") { ob.Owner = owner; ob.BuiltBy = owner; ob.ShareMode = MyOwnershipShareModeEnum.Faction; }
                if (b.Type == "BatteryBlock") SetField(ob, "CurrentStoredPower", 3f);   // full (3 MWh, CubeBlocks_Energy.sbc); the type lives in SpaceEngineers.ObjectBuilders
                grid.CubeBlocks.Add(ob);
            }
            try
            {
                MyAPIGateway.Entities.RemapObjectBuilder(grid);
                made = MyAPIGateway.Entities.CreateFromObjectBuilderAndAdd(grid) as MyEntity; if (made == null) return "the game refused the grid";
            }
            catch (Exception ex) { Probe.Error("station.spawn", ex); return "spawn failed: " + ex.Message; }
            return null;
        }

        // ---------------------------------------------------------------- the town (v0.63.0)
        static long _town;
        internal const double SiteSearchM = 480, SiteStepM = 80, SiteMinM = 60;
        /// <summary>/bio town: a small town (Core/Settlement/TownPlan.cs) on the flattest dry site within SiteSearchM of the player.
        /// SITE: candidate centres every SiteStepM; each is scored by the ground's height range over a coarse 7 x 4 sample of the town's
        /// footprint (less range = shorter pillars, the polar stations' rule: build on the flattest ground); any sample under water rules
        /// it out (Hopeless Water's sea and lakes). The town's long axis runs across the player's view.</summary>
        internal static string Town()
        {
            var ch = MySession.Static != null ? MySession.Static.LocalCharacter : null; if (ch == null) return "stand on a planet first";
            var me = ch.PositionComp.GetPosition(); var planet = MyGamePruningStructure.GetClosestPlanet(me); if (planet == null) return "no planet near you";
            var pc = planet.PositionComp.GetPosition(); var up = Vector3D.Normalize(me - pc);
            var look = Vector3D.Reject((Vector3D)ch.WorldMatrix.Forward, up); if (look.LengthSquared() < 1e-6) look = Vector3D.CalculatePerpendicularVector(up); look.Normalize();
            var right = Vector3D.Cross(look, up); var back = -look; double C = TownPlan.Cell;
            var ext = TownPlan.Extent(); double lenM = (ext[1] - ext[0] + 1) * C, depM = (ext[3] - ext[2] + 1) * C;
            var sw = System.Diagnostics.Stopwatch.StartNew(); int asks = 0, cands = 0, wet = 0;
            Func<Vector3D, Vector3D> surf = at => { var a = at + Vector3D.Normalize(at - pc) * 300; asks++; return planet.GetClosestSurfacePointGlobal(ref a); };
            Vector3D best = Vector3D.Zero; double bestRange = double.MaxValue, bestDist = 0;
            int n = (int)(SiteSearchM / SiteStepM);
            for (int i = -n; i <= n; i++) for (int j = -n; j <= n; j++)
            {
                double dist = Math.Sqrt(i * i + j * j) * SiteStepM; if (dist > SiteSearchM || dist < SiteMinM) continue;
                var c = me + right * (i * SiteStepM) + look * (j * SiteStepM); cands++;
                var cu = Vector3D.Normalize(c - pc); double lo = double.MaxValue, hi = double.MinValue; bool water = false;
                for (int a = 0; a < 7 && !water; a++) for (int b = 0; b < 4; b++)
                {
                    var s = surf(c + right * ((a / 6.0 - 0.5) * lenM) + back * ((b / 3.0 - 0.5) * depM));
                    if (Crowd.IsUnderWater(planet, s)) { water = true; wet++; break; }
                    double h = (s - pc).Length(); lo = Math.Min(lo, h); hi = Math.Max(hi, h);
                }
                if (water) continue;
                double range = hi - lo; if (range < bestRange - 0.5 || (Math.Abs(range - bestRange) <= 0.5 && dist < bestDist)) { bestRange = range; best = c; bestDist = dist; }
            }
            if (bestRange == double.MaxValue) return "no dry site within " + SiteSearchM + " m (" + cands + " candidates, " + wet + " in water)";
            double searchMs = sw.Elapsed.TotalMilliseconds;
            // the plan's base point: cell (0, 0) on the ground, so the town's centre is the chosen site
            var baseP = best - right * ((ext[0] + ext[1]) / 2.0 * C); baseP = surf(baseP);
            var cache = new Dictionary<long, double>();
            Func<int, int, double> ground = (x, z) =>
            {
                long key = ((long)x << 32) ^ (uint)z; double h; if (cache.TryGetValue(key, out h)) return h;
                var s = surf(baseP + right * (x * C) + back * (z * C)); h = (s - baseP).Dot(up); cache[key] = h; return h;
            };
            TownPlan plan;
            try { plan = TownPlan.Make(ground); }
            catch (Exception ex) { Probe.Error("town.plan", ex); return "town plan failed: " + ex.Message; }
            var origin = baseP + up * plan.OriginUpM;
            int skipped; MyEntity made; string err = Spawn(plan.Blocks, origin, -back, up, "Hopeless Town (test)", out skipped, out made); if (err != null) return err;
            _town = made.EntityId;
            string msg = "town built " + bestDist.ToString("F0") + " m from you (the flattest dry site of " + cands + " within " + SiteSearchM + " m, ground range " + bestRange.ToString("F1") + " m; " + wet + " in water; search "
                + searchMs.ToString("F0") + " ms): " + plan.Report + "; ground asked " + asks + " times in " + sw.Elapsed.TotalMilliseconds.ToString("F0") + " ms" + (skipped > 0 ? "; " + skipped + " blocks of unknown type left out" : "");
            Probe.Set("town.last", msg); Probe.Count("town.built"); Plugin.Log("town: " + msg + " at " + origin);
            try { MyAPIGateway.Session.GPS.AddLocalGps(MyAPIGateway.Session.GPS.Create("Hopeless Town (test)", "", origin, true, true)); } catch (Exception ex) { Probe.Error("town.gps", ex); }
            return msg + ". A GPS marker shows it. /bio town remove";
        }
        /// <summary>/bio town [seed]: a GENERATED, FUNCTIONAL settlement (Core/Settlement/TownGen.cs), a new seed on every spawn unless one
        /// is given. Site: the flattest dry place within SiteSearchM (as before). After the spawn: every terminal block is owned by the
        /// player and shared with the faction (the medical room's respawn needs the owner or the faction, research 5), and the ice
        /// store gets IceKg of ice so the oxygen generators and the irrigation run from the start (GAME CHOICE amount).</summary>
        internal const double IceKg = 100000;
        internal static string Generated(int seed)
        {
            var ch = MySession.Static != null ? MySession.Static.LocalCharacter : null; if (ch == null) return "stand on a planet first";
            var me = ch.PositionComp.GetPosition(); var planet = MyGamePruningStructure.GetClosestPlanet(me); if (planet == null) return "no planet near you";
            var pc = planet.PositionComp.GetPosition(); var up = Vector3D.Normalize(me - pc);
            var look = Vector3D.Reject((Vector3D)ch.WorldMatrix.Forward, up); if (look.LengthSquared() < 1e-6) look = Vector3D.CalculatePerpendicularVector(up); look.Normalize();
            var right = Vector3D.Cross(look, up); var back = -look; double C = TownGen.Cell;
            var sw = System.Diagnostics.Stopwatch.StartNew(); int asks = 0, cands = 0, wet = 0;
            // the layout does not depend on the ground: a flat run gives the town's extent for the site search
            TownGen flat; try { flat = TownGen.Make(seed, (x, z) => 0.0); } catch (Exception ex) { Probe.Error("town.plan", ex); return "town plan failed (seed " + seed + "): " + ex.Message; }
            double lenM = (flat.X1 - flat.X0) * C, depM = (flat.Z1 - flat.Z0) * C, midX = (flat.X0 + flat.X1) / 2.0, midZ = (flat.Z0 + flat.Z1) / 2.0;
            Func<Vector3D, Vector3D> surf = at => { var a = at + Vector3D.Normalize(at - pc) * 300; asks++; return planet.GetClosestSurfacePointGlobal(ref a); };
            Vector3D best = Vector3D.Zero; double bestRange = double.MaxValue, bestDist = 0; int n = (int)(SiteSearchM / SiteStepM);
            for (int i = -n; i <= n; i++) for (int j = -n; j <= n; j++)
            {
                double dist = Math.Sqrt(i * i + j * j) * SiteStepM; if (dist > SiteSearchM || dist < SiteMinM) continue;
                var c = me + right * (i * SiteStepM) + look * (j * SiteStepM); cands++; double lo = double.MaxValue, hi = double.MinValue; bool water = false;
                for (int a = 0; a < 6 && !water; a++) for (int b = 0; b < 6; b++)
                {
                    var s2 = surf(c + right * ((a / 5.0 - 0.5) * lenM) + back * ((b / 5.0 - 0.5) * depM));
                    if (Crowd.IsUnderWater(planet, s2)) { water = true; wet++; break; }
                    double h = (s2 - pc).Length(); lo = Math.Min(lo, h); hi = Math.Max(hi, h);
                }
                if (water) continue; double range = hi - lo;
                if (range < bestRange - 0.5 || (Math.Abs(range - bestRange) <= 0.5 && dist < bestDist)) { bestRange = range; best = c; bestDist = dist; }
            }
            if (bestRange == double.MaxValue) return "no dry site within " + SiteSearchM + " m (" + cands + " candidates, " + wet + " in water)";
            var baseP = surf(best - right * (midX * C) - back * (midZ * C));
            var cache = new Dictionary<long, double>();
            Func<int, int, double> ground = (x, z) => { long key = ((long)x << 32) ^ (uint)z; double h; if (cache.TryGetValue(key, out h)) return h; var s2 = surf(baseP + right * (x * C) + back * (z * C)); h = (s2 - baseP).Dot(up); cache[key] = h; return h; };
            TownGen town; try { town = TownGen.Make(seed, ground); } catch (Exception ex) { Probe.Error("town.plan", ex); return "town plan failed (seed " + seed + "): " + ex.Message; }
            var origin = baseP + up * town.OriginUpM;
            long owner = MyAPIGateway.Session != null && MyAPIGateway.Session.Player != null ? MyAPIGateway.Session.Player.IdentityId : 0;
            var blocks = new List<Block>();
            foreach (var p in town.Blocks)
                blocks.Add(new Block { Type = p.Type, Subtype = p.Subtype, X = p.Cells.Min(q => q[0]), Y = p.Cells.Min(q => q[1]), Z = p.Cells.Min(q => q[2]), Fwd = p.Fwd, Up = p.Up, Role = p.Role });
            int skipped; MyEntity made; string err = Spawn(blocks, origin, -back, up, "Hopeless Settlement " + seed, out skipped, out made, owner); if (err != null) return err;
            _town = made.EntityId;
            // ice into the ice store
            string ice = "no ice store";
            try
            {
                var grid = made as VRage.Game.ModAPI.IMyCubeGrid; var st = town.Blocks.FirstOrDefault(p => p.Role == "ice store");
                if (grid != null && st != null)
                {
                    var sb = grid.GetCubeBlock(new Vector3I(st.Cells.Min(q => q[0]), st.Cells.Min(q => q[1]), st.Cells.Min(q => q[2])));
                    var inv = sb != null && sb.FatBlock != null ? sb.FatBlock.GetInventory(0) : null;
                    if (inv != null) { inv.AddItems((VRage.MyFixedPoint)IceKg, new MyObjectBuilder_Ore { SubtypeName = "Ice" }); ice = IceKg.ToString("F0") + " kg of ice in the ice store"; } else ice = "ice store has no inventory";
                }
            }
            catch (Exception ex) { Probe.Error("town.ice", ex); ice = "ice: " + ex.Message; }
            string msg = "settlement " + seed + " built " + bestDist.ToString("F0") + " m from you (flattest dry site of " + cands + ", ground range " + bestRange.ToString("F1") + " m): " + town.Report + "; " + ice
                + "; ground asked " + asks + " times in " + sw.Elapsed.TotalMilliseconds.ToString("F0") + " ms" + (skipped > 0 ? "; " + skipped + " blocks of unknown type left out" : "");
            Probe.Set("town.last", msg); Probe.Count("town.built"); Plugin.Log("town: " + msg + " at " + origin);
            try { MyAPIGateway.Session.GPS.AddLocalGps(MyAPIGateway.Session.GPS.Create("Hopeless Settlement " + seed, "", origin, true, true)); } catch (Exception ex) { Probe.Error("town.gps", ex); }
            return "settlement " + seed + ": population " + town.Population + ", " + town.Buildings.Count + " buildings, " + town.Blocks.Count + " blocks, " + bestDist.ToString("F0") + " m away (GPS marker). Full report in the log. /bio town remove";
        }

        // ---------------------------------------------------------------- the city (v0.65.0)
        /// <summary>/bio city [buildings] [seed]: a city of independent, linked, multi-story buildings (Core/Settlement/CityGen.cs). Each
        /// building and each walkway is its OWN static grid; all share one origin and orientation, so they sit on one lattice. The grids
        /// spawn one a frame (Tick) so 100 buildings do not stall one frame. After each building spawns, its oxygen generators and
        /// irrigation get IcePerGeneratorKg of ice each (4 m3 inventory, 0.37 L/kg: 10.8 t fits). Probes: city.*.</summary>
        sealed class Pending { public string Name; public List<Block> Blocks; public List<Placed> Ice = new List<Placed>(); }
        /// <summary>v0.68.0: one city to spawn (the /bio city test or an auto-placed city, Game/Cities.cs): the plan, its frame on the
        /// planet (origin = centre of grid cell 0,0,0; right = +x, up = +y, back = +z), the ground heights it was planned on (m above
        /// Base along Up), and what to do when the last grid is in.</summary>
        internal sealed class CityJob
        {
            public CityGen Plan; public MyPlanet Planet; public Vector3D Base, Origin, Right, Up, Back; public Dictionary<long, double> Ground; public int Seed; public long Owner;
            public string Name; public bool Test; public Action<CityJob> Done; public readonly List<long> Grids = new List<long>(); public int Made, Skipped, Total; public System.Diagnostics.Stopwatch Watch;
        }
        static readonly Queue<Pending> _queue = new Queue<Pending>(); static readonly List<long> _city = new List<long>(); static CityJob _job;
        internal static bool CityBusy { get { return _queue.Count > 0; } }
        internal static void QueueCity(CityJob job)
        {
            _job = job; job.Watch = System.Diagnostics.Stopwatch.StartNew(); job.Origin = job.Base + job.Up * job.Plan.OriginUpM;
            foreach (var g in job.Plan.Blocks.GroupBy(p => p.Grid).OrderBy(g => g.Key))
            {
                var b = g.Key < CityGen.WalkGrid ? job.Plan.Buildings[g.Key] : null;
                var pd = new Pending { Name = job.Name + " - " + (b != null ? b.Kind + " " + b.Id + " (" + b.Floors + " floors)" : "walkway " + (g.Key - CityGen.WalkGrid)), Blocks = new List<Block>() };
                foreach (var p in g) { pd.Blocks.Add(new Block { Type = p.Type, Subtype = p.Subtype, X = p.Cells.Min(q => q[0]), Y = p.Cells.Min(q => q[1]), Z = p.Cells.Min(q => q[2]), Fwd = p.Fwd, Up = p.Up, Role = p.Role }); if (p.Role == "oxygen generator" || p.Role == "irrigation") pd.Ice.Add(p); }
                _queue.Enqueue(pd);
            }
            job.Total = _queue.Count;
        }
        internal static string City(int size, int seed)
        {
            if (_queue.Count > 0) return "a city is still spawning (" + _queue.Count + " grids left)";
            var ch = MySession.Static != null ? MySession.Static.LocalCharacter : null; if (ch == null) return "stand on a planet first";
            var me = ch.PositionComp.GetPosition(); var planet = MyGamePruningStructure.GetClosestPlanet(me); if (planet == null) return "no planet near you";
            var pc = planet.PositionComp.GetPosition(); var up = Vector3D.Normalize(me - pc);
            var look = Vector3D.Reject((Vector3D)ch.WorldMatrix.Forward, up); if (look.LengthSquared() < 1e-6) look = Vector3D.CalculatePerpendicularVector(up); look.Normalize();
            var right = Vector3D.Cross(look, up); var back = -look; double C = CityGen.Cell;
            var sw = System.Diagnostics.Stopwatch.StartNew(); int asks = 0, cands = 0, wet = 0;
            CityGen flat; try { flat = CityGen.Make(seed, size, (x, z) => 0.0); } catch (Exception ex) { Probe.Error("city.plan", ex); return "city plan failed (seed " + seed + "): " + ex.Message; }
            double lenM = (flat.X1 - flat.X0) * C, depM = (flat.Z1 - flat.Z0) * C, midX = (flat.X0 + flat.X1) / 2.0, midZ = (flat.Z0 + flat.Z1) / 2.0;
            Func<Vector3D, Vector3D> surf = at => { var a = at + Vector3D.Normalize(at - pc) * 400; asks++; return planet.GetClosestSurfacePointGlobal(ref a); };
            // site: the centre whose 8 x 8 sample of the footprint is dry and has the least ground range; the city's centre at least
            // half its size + SiteMinM from the player (so the player does not stand inside it)
            Vector3D best = Vector3D.Zero; double bestRange = double.MaxValue, bestDist = 0; int n = (int)(SiteSearchM / SiteStepM); double minD = Math.Max(lenM, depM) / 2 + SiteMinM;
            for (int i = -n; i <= n; i++) for (int j = -n; j <= n; j++)
            {
                double dist = Math.Sqrt(i * i + j * j) * SiteStepM; if (dist > SiteSearchM + minD || dist < minD) continue;
                var c = me + right * (i * SiteStepM) + look * (j * SiteStepM); cands++; double lo = double.MaxValue, hi = double.MinValue; bool water = false;
                for (int a = 0; a < 8 && !water; a++) for (int b = 0; b < 8; b++)
                {
                    var s2 = surf(c + right * ((a / 7.0 - 0.5) * lenM) + back * ((b / 7.0 - 0.5) * depM));
                    if (Crowd.IsUnderWater(planet, s2)) { water = true; wet++; break; }
                    double h = (s2 - pc).Length(); lo = Math.Min(lo, h); hi = Math.Max(hi, h);
                }
                if (water) continue; double range = hi - lo;
                if (range < bestRange - 0.5 || (Math.Abs(range - bestRange) <= 0.5 && dist < bestDist)) { bestRange = range; best = c; bestDist = dist; }
            }
            if (bestRange == double.MaxValue) return "no dry site for a " + size + "-building city (" + cands + " candidates, " + wet + " in water)";
            var baseP = surf(best - right * (midX * C) - back * (midZ * C));
            var cache = new Dictionary<long, double>();
            Func<int, int, double> ground = (x, z) => { long key = ((long)x << 32) ^ (uint)z; double h; if (cache.TryGetValue(key, out h)) return h; var s2 = surf(baseP + right * (x * C) + back * (z * C)); h = (s2 - baseP).Dot(up); cache[key] = h; return h; };
            CityGen city; try { city = CityGen.Make(seed, size, ground); } catch (Exception ex) { Probe.Error("city.plan", ex); return "city plan failed (seed " + seed + "): " + ex.Message; }
            double planMs = sw.Elapsed.TotalMilliseconds;
            long owner = MyAPIGateway.Session != null && MyAPIGateway.Session.Player != null ? MyAPIGateway.Session.Player.IdentityId : 0;
            var job = new CityJob { Plan = city, Planet = planet, Base = baseP, Right = right, Up = up, Back = back, Ground = cache, Seed = seed, Owner = owner, Name = "Hopeless City " + seed, Test = true };
            job.Done = j => { try { PeopleLayer.Start(j.Plan, j.Planet, j.Base, j.Origin, j.Right, j.Up, j.Back, j.Ground, j.Seed); } catch (Exception ex) { Probe.Error("people.start", ex); } };
            QueueCity(job);
            string msg = "city " + seed + " planned " + bestDist.ToString("F0") + " m from you (dry site of " + cands + ", ground range " + bestRange.ToString("F1") + " m): " + city.Report + "; ground asked " + asks + " times; plan " + planMs.ToString("F0") + " ms";
            Probe.Set("city.last", msg); Probe.Count("city.planned"); Plugin.Log("city: " + msg + " at " + job.Origin);
            try { MyAPIGateway.Session.GPS.AddLocalGps(MyAPIGateway.Session.GPS.Create("Hopeless City " + seed, city.Buildings.Count + " buildings", job.Origin, true, true)); } catch (Exception ex) { Probe.Error("city.gps", ex); }
            return "city " + seed + ": " + city.Buildings.Count + " buildings, " + city.Walks.Count + " walkways, population " + city.Population + ", " + city.Blocks.Count + " blocks; spawning " + job.Total + " grids, one a frame, " + bestDist.ToString("F0") + " m away (GPS marker). Full report in the log. /bio city remove";
        }
        /// <summary>One queued city grid a frame (Plugin.Update).</summary>
        internal static void Tick()
        {
            if (_queue.Count == 0 || _job == null) return;
            var j = _job; var pd = _queue.Dequeue(); int skipped; MyEntity made;
            string err = Spawn(pd.Blocks, j.Origin, -j.Back, j.Up, pd.Name, out skipped, out made, j.Owner); j.Skipped += skipped;
            if (err != null) { Probe.Count("city.spawn_failed"); Plugin.Log("city: " + pd.Name + ": " + err); }
            else
            {
                j.Grids.Add(made.EntityId); if (j.Test) _city.Add(made.EntityId); j.Made++; Probe.Count("city.grids");
                var grid = made as VRage.Game.ModAPI.IMyCubeGrid; int iced = 0;
                foreach (var p in pd.Ice)
                    try
                    {
                        var sb = grid.GetCubeBlock(new Vector3I(p.Cells.Min(q => q[0]), p.Cells.Min(q => q[1]), p.Cells.Min(q => q[2])));
                        var inv = sb != null && sb.FatBlock != null ? sb.FatBlock.GetInventory(0) : null;
                        if (inv != null) { inv.AddItems((VRage.MyFixedPoint)CityGen.IcePerGeneratorKg, new MyObjectBuilder_Ore { SubtypeName = "Ice" }); iced++; } else Probe.Count("city.ice_no_inventory");
                    }
                    catch (Exception ex) { Probe.Error("city.ice", ex); }
                Probe.Count("city.iced", iced);
            }
            if (_queue.Count == 0)
            {
                string m = j.Name + " spawned: " + j.Made + " of " + j.Total + " grids in " + j.Watch.Elapsed.TotalSeconds.ToString("F1") + " s" + (j.Skipped > 0 ? "; " + j.Skipped + " blocks of unknown type left out" : "");
                Probe.Set("city.spawned", m); Plugin.Log("city: " + m); if (j.Test) Commands.Say(m);
                try { if (j.Done != null) j.Done(j); } catch (Exception ex) { Probe.Error("city.done", ex); }
                _job = null;
            }
        }
        internal static string RemoveCity()
        {
            int n = 0; if (_job != null && _job.Test) { _queue.Clear(); _job = null; }
            foreach (var id in _city) { MyEntity e; if (MyEntities.TryGetEntityById(id, out e)) { e.Close(); n++; } }
            PeopleLayer.Stop("city removed");
            _city.Clear(); Probe.Count("city.removed"); return n == 0 ? "no test city to remove" : "test city removed (" + n + " grids)";
        }

        internal static string RemoveTown()
        {
            MyEntity e; if (_town == 0 || !MyEntities.TryGetEntityById(_town, out e)) return "no test town to remove";
            e.Close(); _town = 0; Probe.Count("town.removed"); return "test town removed";
        }

        static void SetField(object o, string name, object v)
        {
            var f = o.GetType().GetField(name); if (f != null) { f.SetValue(o, v); return; }
            var pr = o.GetType().GetProperty(name); if (pr != null && pr.CanWrite) pr.SetValue(o, v, null); else Probe.Count("station.no_field." + name);
        }

        internal static string Remove()
        {
            MyEntity e; if (_last == 0 || !MyEntities.TryGetEntityById(_last, out e)) return "no test station to remove";
            e.Close(); _last = 0; Probe.Count("station.removed"); return "test station removed";
        }
    }
}
