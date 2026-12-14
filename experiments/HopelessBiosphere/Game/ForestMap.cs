// ForestMap (v0.42.0, owner 2026-11-02: tropical rainforest, deciduous forest, boreal forest, savanna and chaparral must exist): the game's
// tree map (m_biomeMap, the _mat.png green channel) is rewritten in memory from the land biomes (Core/ForestPlan.cs), so forests stand
// where the climate makes forest and not where it makes grassland, tundra or desert. Same way as the ore layout: the map's bytes change,
// nothing is done per sample. Made on a worker thread (each texel: its direction, its ground height from the game's own heightmap, its
// biome from Hopeless Water's climate); written on the game thread; then the planet's environment sectors are closed so the game
// places its trees again from the new map.
// What else this changes: only where the game's trees and bushes stand (and so where wood can be cut). Keen's values are kept under
// water, on perpetual frost, and on texels that are not tree densities.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using HopelessBiosphere.Core;
using Sandbox.Engine.Voxels.Planet;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Planet;
using VRageMath;

namespace HopelessBiosphere
{
    static unsafe class ForestMap
    {
        sealed class Job { public MyPlanet Planet; public object Map; public string Name; public Task<byte[][]> Work; public int[] ByValue = new int[256]; public long Changed; public double Ms; }
        static readonly List<Job> _jobs = new List<Job>();
        static readonly HashSet<object> _done = new HashSet<object>();
        internal static string Note = "no planet yet";

        /// <summary>Game thread (WaterLink.Build): start the tree map of this planet, once per map object.</summary>
        internal static void Start(MyPlanet planet, WaterView v)
        {
            if (v.Land == null || !Plugin.Settings.ForestOn) return;
            var prov = planet.Provider.Material; var shape = planet.Provider.Shape;
            var map = AccessTools.Field(typeof(MyPlanetMaterialProvider), "m_biomeMap").GetValue(prov);
            if (map == null) { Say(v.Name, "no tree map"); return; }
            lock (_done) if (_done.Contains(map)) return;
            foreach (var j in _jobs) if (ReferenceEquals(j.Map, map)) return;
            var faces = (Array)map.GetType().GetProperty("Faces").GetValue(map, null);
            var hm = AccessTools.Field(typeof(MyPlanetShapeProvider), "m_heightmap").GetValue(shape);
            var hfaces = (Array)hm.GetType().GetProperty("Faces").GetValue(hm, null);
            if (faces.Length != 6 || hfaces.Length != 6) { Say(v.Name, "maps are not 6 faces"); return; }
            // the game's map and heightmap bytes are COPIED here (game thread, ~50 ms): the worker never touches the game's native memory, so a
            // planet closed while it works cannot make it read freed memory
            var bp = new IntPtr[6]; var br = new int[6]; var breal = new int[6]; var hp = new IntPtr[6]; var hr = new int[6]; var hreal = new int[6];
            for (int f = 0; f < 6; f++)
            {
                var face = faces.GetValue(f); var ft = face.GetType();
                br[f] = (int)ft.GetProperty("Resolution").GetValue(face, null); breal[f] = (int)AccessTools.Field(ft, "m_realResolution").GetValue(face);
                bp[f] = (IntPtr)Pointer.Unbox(AccessTools.Field(ft, "Data").GetValue(face));
                var h = hfaces.GetValue(f); var ht = h.GetType();
                hr[f] = (int)ht.GetProperty("Resolution").GetValue(h, null); hreal[f] = (int)AccessTools.Field(ht, "m_realResolution").GetValue(h);
                hp[f] = (IntPtr)Pointer.Unbox(AccessTools.Field(ht, "Data").GetValue(h));
            }
            var bcopy = new byte[6][]; var hcopy = new ushort[6][];
            for (int f = 0; f < 6; f++)
            {
                bcopy[f] = new byte[breal[f] * breal[f]]; System.Runtime.InteropServices.Marshal.Copy(bp[f], bcopy[f], 0, bcopy[f].Length);
                hcopy[f] = new ushort[hreal[f] * hreal[f]]; fixed (ushort* dst = hcopy[f]) Buffer.MemoryCopy((void*)hp[f], dst, (long)hcopy[f].Length * 2, (long)hcopy[f].Length * 2);
            }
            float radius = (float)AccessTools.Field(typeof(MyPlanetShapeProvider), "m_radius").GetValue(shape);
            float minHill = (float)AccessTools.Field(typeof(MyPlanetShapeProvider), "m_minHillHeight").GetValue(shape);
            float ratio = (float)AccessTools.Field(typeof(MyPlanetShapeProvider), "m_heightRatio").GetValue(shape);
            var land = v.Land; var ocean = v.Ocean; var lakeAt = v.LakeAt; string name = v.Name;
            var job = new Job { Planet = planet, Map = map, Name = name };
            job.Work = Task.Run(() =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew(); var outp = new byte[6][]; var counts = new int[6][];
                Parallel.For(0, 6, f =>
                {
                    int res = br[f], real = breal[f]; byte[] b = bcopy[f]; ushort[] hd = hcopy[f]; int hres = hr[f], hrl = hreal[f];
                    var o = new byte[res * res]; var cnt = new int[256];
                    for (int y = 0; y < res; y++)
                    {
                        int row = (y + 1) * real + 1; int hy = Math.Min(hres - 1, (int)((y + 0.5) * hres / res));
                        for (int x = 0; x < res; x++)
                        {
                            byte keen = b[row + x]; byte val = keen;
                            if (ForestPlan.IsForestValue(keen))
                            {
                                double dx, dy, dz; ForestPlan.Dir(f, (x + 0.5) / res * 2 - 1, (y + 0.5) / res * 2 - 1, out dx, out dy, out dz);
                                var d = new Vector3D(dx, dy, dz);
                                if (!ocean(d) && lakeAt(d) < 0)
                                {
                                    int hx = Math.Min(hres - 1, (int)((x + 0.5) * hres / res));
                                    double ground = radius + minHill + hd[(hy + 1) * hrl + hx + 1] * (1.0 / 65535) * ratio;
                                    double surfM = (ground - land.Shift) / land.K - land.R;
                                    int bio = LandCover.BiomeAt(land.G, dx * ground, dy * ground, dz * ground, surfM);
                                    val = ForestPlan.Value(bio);
                                }
                            }
                            o[y * res + x] = val; cnt[val]++;
                        }
                    }
                    outp[f] = o; counts[f] = cnt;
                });
                for (int f = 0; f < 6; f++) for (int k = 0; k < 256; k++) job.ByValue[k] += counts[f][k];
                job.Ms = sw.Elapsed.TotalMilliseconds; return outp;
            });
            _jobs.Add(job); Say(name, "tree map being made from the land biomes (worker thread)");
        }

        /// <summary>Game thread (every 2 s): write finished maps, then let the game place its trees again.</summary>
        internal static void Tick()
        {
            for (int i = _jobs.Count - 1; i >= 0; i--)
            {
                var j = _jobs[i]; if (!j.Work.IsCompleted) continue; _jobs.RemoveAt(i);
                if (j.Work.IsFaulted) { Probe.Error("forest.map " + j.Name, j.Work.Exception.GetBaseException()); Say(j.Name, "FAILED: " + j.Work.Exception.GetBaseException().Message + " (Keen's trees kept)"); continue; }
                try
                {
                    if (j.Planet == null || j.Planet.Closed) { Say(j.Name, "planet closed before its tree map was written: nothing written"); continue; }
                    var outp = j.Work.Result; var faces = (Array)j.Map.GetType().GetProperty("Faces").GetValue(j.Map, null); long changed = 0;
                    for (int f = 0; f < 6; f++)
                    {
                        var face = faces.GetValue(f); var ft = face.GetType();
                        int res = (int)ft.GetProperty("Resolution").GetValue(face, null), real = (int)AccessTools.Field(ft, "m_realResolution").GetValue(face);
                        byte* p = (byte*)Pointer.Unbox(AccessTools.Field(ft, "Data").GetValue(face)); var src = outp[f];
                        for (int y = 0; y < res; y++) { byte* row = p + (y + 1) * real + 1; int o = y * res; for (int x = 0; x < res; x++) { byte v = src[o + x]; if (row[x] != v) { row[x] = v; changed++; } } }
                    }
                    var prep = AccessTools.Method(j.Map.GetType(), "PrepareSides"); if (prep != null) prep.Invoke(j.Map, null); else Probe.Count("forest.map.no_prepare_sides");
                    lock (_done) _done.Add(j.Map); j.Changed = changed;
                    int all = 0; foreach (var c in j.ByValue) all += c;
                    string shares = "no trees " + Pct(j.ByValue[ForestPlan.None], all) + ", forest edge " + Pct(j.ByValue[ForestPlan.Edge], all) + ", forest " + Pct(j.ByValue[ForestPlan.Forest], all) + ", dense " + Pct(j.ByValue[ForestPlan.Dense], all);
                    Say(j.Name, "tree map from the land biomes: " + changed + " texels changed in " + j.Ms.ToString("0") + " ms (worker); map now " + shares);
                    Probe.Set("forest.map.changed." + j.Name, changed.ToString());
                    foreach (var planet in MyPlanets.GetPlanets())
                    {
                        if (planet == null || planet.Closed || planet.Provider == null || !ReferenceEquals(AccessTools.Field(typeof(MyPlanetMaterialProvider), "m_biomeMap").GetValue(planet.Provider.Material), j.Map)) continue;
                        var env = planet.Components.Get<Sandbox.Game.Entities.Planet.MyPlanetEnvironmentComponent>();
                        if (env != null) { env.CloseAll(); WaterLink.EnvRefreshes++; Plugin.Log("planet " + planet.StorageName + ": environment sectors closed for a rescan (trees placed again from the new tree map)"); }
                    }
                }
                catch (Exception e) { Probe.Error("forest.map.write " + j.Name, e); Say(j.Name, "write FAILED: " + e.Message); }
            }
        }

        static string Pct(int n, int all) { return (100.0 * n / Math.Max(1, all)).ToString("0.0") + " %"; }
        static void Say(string planet, string what) { Note = planet + ": " + what; Probe.Set("forest.map." + planet, what); Plugin.Log("forest map " + planet + ": " + what); }
    }
}
