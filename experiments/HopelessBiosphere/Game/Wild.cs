// Wild (v0.56.0): THE WILD ANIMAL LAYER. Animals appear by themselves where the land is theirs, at measured densities, drawn by the GPU
// crowd (Game/Crowd.cs). No chat command needed. Owner, 2026-11-03: "we should probably start animals soon as well so something lives in
// these biomes"; decided: deciduous first (deer), one land-animal system (HopelessWolves merged).
// HOW: every 2 s, the cells (Core/WildCells, CellM square cells on the planet) within ShowM of the player are wanted. A new cell asks the
// planet for its ground and Hopeless Water's land view for its biome (LandCover.BiomeAt, as /bio here); each species draws its groups:
// Poisson(density(biome) x cell area / mean group), group size 1 + Poisson(mean - 1), members within 15 m (GAME CHOICE), none under water.
// A cell beyond HideM is removed. Same cell, same animals: the draw is seeded by the cell and the species.
// Densities are the measured ones in Crowd.Kinds (deer: 6.9/km2 in the deciduous biome). The ledger (Core/Animals) will move them later.
// ShowM 1000 m: the game's own wildlife despawn distance (MySpaceFaunaComponent, read from the IL by HopelessWolves 2026-10-22).
// Limit: cells are looked up on the player's cube face only (near a cube edge the far side's cells are missing). Probe: wild.*.
// What else this changes: nothing when crowd.wild = 0 (the /bio crowd test still works).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using VRageMath;
using HopelessBiosphere.Core;

namespace HopelessBiosphere
{
    static class Wild
    {
        internal const double CellM = 500, ShowM = 1000, HideM = 1200, SpreadM = 15;
        sealed class Live { public List<Crowd.Handle> Groups = new List<Crowd.Handle>(); public Vector3D Centre; public int Animals; public int Biome; }
        static readonly Dictionary<string, Live> _cells = new Dictionary<string, Live>();
        static MyPlanet _planet; static int _tick, _said;
        internal static string Note = "not started";
        // v0.59.0: animals the player killed, by cell and species, for this session: a cell made again holds that many fewer
        static readonly Dictionary<string, int> _killed = new Dictionary<string, int>();
        internal static void Killed(string cellKey, string kind) { string k = cellKey + "|" + kind; int n; _killed.TryGetValue(k, out n); _killed[k] = n + 1; Probe.Count("wild.killed"); }

        internal static void Tick()
        {
            if (++_tick % 120 != 0) return;
            if (!Plugin.Settings.CrowdOn || !Plugin.Settings.CrowdWild) { if (_cells.Count > 0) Clear("crowd.wild off"); Note = "off (crowd.wild = 0)"; return; }
            if (MySession.Static == null || !MySession.Static.Ready) { _cells.Clear(); _planet = null; return; }
            var sw = Stopwatch.StartNew();
            var ch = MySession.Static.LocalCharacter; Vector3D me = ch != null ? ch.PositionComp.GetPosition() : MySector.MainCamera != null ? MySector.MainCamera.Position : Vector3D.Zero;
            var planet = MyGamePruningStructure.GetClosestPlanet(me);
            if (planet != _planet) { Clear("planet changed"); _planet = planet; }
            if (planet == null) { Note = "no planet"; return; }
            WaterView v = null; foreach (var x in WaterLink.Views) if (x.Provider == planet.Provider.Material) v = x;
            if (v == null || v.Land == null) { Note = "no land view for " + planet.Name + " (Hopeless Water climate needed)"; Probe.Count("wild.no_land_view"); return; }
            var c = planet.PositionComp.GetPosition(); var rel = me - c; double R = rel.Length(); if (R > planet.MaximumRadius + 3000) { Note = "too high over the ground"; Clear("left the ground"); return; }
            var d = rel / R; var mine = WildCells.Of(d.X, d.Y, d.Z, R, CellM); int reach = (int)Math.Ceiling(ShowM / CellM) + 1;
            int added = 0, removed = 0;
            for (int du = -reach; du <= reach; du++)
                for (int dv = -reach; dv <= reach; dv++)
                {
                    var cell = new WildCells.Cell { Face = mine.Face, U = mine.U + du, V = mine.V + dv }; string key = cell.ToString();
                    if (_cells.ContainsKey(key)) continue;
                    double cx, cy, cz; WildCells.Dir(cell.Face, (cell.U + 0.5) * CellM, (cell.V + 0.5) * CellM, R, out cx, out cy, out cz);
                    var cdir = new Vector3D(cx, cy, cz);
                    if (Vector3D.Distance(c + cdir * R, me) > ShowM + CellM * 0.71) continue;
                    _cells[key] = Fill(planet, v, cell, R, key); added++;
                }
            var drop = new List<string>();
            foreach (var kv in _cells) if (Vector3D.Distance(kv.Value.Centre, me) > HideM + CellM * 0.71) drop.Add(kv.Key);
            foreach (var k in drop) { foreach (var h in _cells[k].Groups) Crowd.RemoveGroup(h); _cells.Remove(k); removed++; }
            int animals = 0, occupied = 0; foreach (var l in _cells.Values) { animals += l.Animals; if (l.Animals > 0) occupied++; }
            Live here; if (_cells.TryGetValue(mine.ToString(), out here)) Probe.Set("wild.biome_here", here.Biome >= 0 && here.Biome < 10 ? LandCover.Names[here.Biome] + " (wolves " + Crowd.Kinds[0].PerKm2[here.Biome] + ", deer " + Crowd.Kinds[1].PerKm2[here.Biome] + ", coyotes " + Crowd.Kinds[2].PerKm2[here.Biome] + " per km2)" : "frost / none");
            Note = animals + " wild animals in " + occupied + " of " + _cells.Count + " cells within " + ShowM + " m";
            Probe.Set("wild.animals", animals.ToString()); Probe.Set("wild.cells", _cells.Count + " (" + occupied + " with animals)");
            if (added > 0) Probe.Count("wild.cells_added", added); if (removed > 0) Probe.Count("wild.cells_removed", removed);
            Probe.Time("wild.tick_ms", sw.Elapsed.TotalMilliseconds);
            if (added > 0 && _said++ < 5) Plugin.Log("wild: " + Note + " (+" + added + " -" + removed + " cells, " + sw.Elapsed.TotalMilliseconds.ToString("F1") + " ms)");
        }

        static Live Fill(MyPlanet planet, WaterView v, WildCells.Cell cell, double R, string key)
        {
            var live = new Live(); var c = planet.PositionComp.GetPosition();
            double cx, cy, cz; WildCells.Dir(cell.Face, (cell.U + 0.5) * CellM, (cell.V + 0.5) * CellM, R, out cx, out cy, out cz);
            var surf = Crowd.GroundAt(planet, c + new Vector3D(cx, cy, cz) * R); live.Centre = surf;
            var l = v.Land; double gr = (surf - c).Length(), surfM = (gr - l.Shift) / l.K - l.R;
            int b = LandCover.BiomeAt(l.G, surf.X - c.X, surf.Y - c.Y, surf.Z - c.Z, surfM); live.Biome = b;
            if (b < 0 || b >= 10) { Probe.Count("wild.cell_frost"); return live; }
            Probe.Count("wild.cells_biome." + LandCover.Names[b]);   // v0.62.0: which biome each new cell is (0.60.0 test: 0 animals, biome unknown)
            double km2 = WildCells.AreaM2(cell, R, CellM) / 1e6;
            for (int si = 0; si < Crowd.Kinds.Length; si++)
            {
                var k = Crowd.Kinds[si]; double dens = k.PerKm2[b]; if (dens <= 0) continue;
                var rng = new Random(WildCells.Seed(cell, si, 20261103));
                int groups = WildCells.Poisson(rng, dens * km2 / k.MeanGroup); int gone; _killed.TryGetValue(key + "|" + k.Name, out gone);
                for (int gi = 0; gi < groups; gi++)
                {
                    double gx, gy, gz; WildCells.Dir(cell.Face, (cell.U + rng.NextDouble()) * CellM, (cell.V + rng.NextDouble()) * CellM, R, out gx, out gy, out gz);
                    var gdir = new Vector3D(gx, gy, gz); var e1 = Vector3D.CalculatePerpendicularVector(gdir); var e2 = Vector3D.Cross(gdir, e1);
                    int n = 1 + WildCells.Poisson(rng, k.MeanGroup - 1); int take = Math.Min(n, gone); n -= take; gone -= take; var pts = new List<Vector3D>();
                    // v0.60.0: a wolf group is a pack of the wolf simulation (Game/WolfLife): its living wolves, not the draw (the draw only
                    // founds it); a killed wolf is dead in the simulation, so the session kill memory is not used for wolves
                    HopelessBiosphere.Animals.Pack pack = null; List<HopelessBiosphere.Animals.Animal> wolves = null;
                    if (k.Name == "Wolf") { n += take; pack = WolfLife.Bind(key + "|Wolf|" + gi, n, Crowd.GroundAt(planet, c + gdir * R)); if (pack != null) { wolves = HopelessBiosphere.Animals.WildPacks.Living(pack); n = wolves.Count; } }
                    for (int i = 0; i < n; i++)
                    {
                        double rr = SpreadM * Math.Sqrt(rng.NextDouble()), aa = rng.NextDouble() * 2 * Math.PI;
                        var p = Crowd.GroundAt(planet, c + gdir * R + (e1 * Math.Cos(aa) + e2 * Math.Sin(aa)) * rr);
                        if (Crowd.IsUnderWater(planet, p)) { Probe.Count("wild.skipped_in_water"); continue; }
                        pts.Add(p);
                    }
                    if (pts.Count == 0) { rng.NextDouble(); continue; }
                    var h = Crowd.AddGroup(planet, k, pts, rng.NextDouble() * 2 * Math.PI, rng);
                    if (h != null && pack != null) { h.G.Pack = pack; h.G.Animals = wolves.GetRange(0, Math.Min(wolves.Count, pts.Count)).ToArray(); }
                    if (h != null) { h.G.CellKey = key; live.Groups.Add(h); live.Animals += pts.Count; Probe.Count("wild.added." + k.Name.ToLowerInvariant(), pts.Count); }
                }
            }
            return live;
        }

        internal static void Clear(string why)
        {
            if (_cells.Count == 0) return;
            foreach (var l in _cells.Values) foreach (var h in l.Groups) Crowd.RemoveGroup(h);
            _cells.Clear(); Plugin.Log("wild: cleared (" + why + ")");
        }
    }
}
