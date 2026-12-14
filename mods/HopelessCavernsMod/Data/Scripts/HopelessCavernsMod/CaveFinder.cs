using System;
using System.Collections.Generic;
using System.Diagnostics;
using VRageMath;

namespace HopelessCavernsMod
{
    public sealed class CaveMouth
    {
        public Vector3 Position;    // planet-relative metres, on the surface
        public double  Distance;    // from the search origin
        public int     Hits;        // surface samples that fell in this mouth
    }

    /// <summary>
    /// *** THE PLUGIN'S FINDER, MIGRATED. NOT A NEW ONE. ***
    ///
    /// Owner, 2026-10-09: *"cant find any caverns. you only installed one command and didnt
    /// migrate the one that worked at distance."* He is right. The mod shipped a `find` that
    /// searched `RegionM * 3` -- 576 m -- around the player's feet, while the plugin had
    /// `find [radius]` AND `goto [radius]`, both taking a distance, and a whole file behind
    /// them: `HopelessCaverns/src/CaveFinder.cs`. This is that file, ported.
    ///
    /// The algorithm is the plugin's and is unchanged, because it worked:
    ///   * sample a grid in the TANGENT PLANE around the origin, out to `radius`
    ///   * project every sample onto the surface
    ///   * ask the same `CaveSampler` the carve uses whether the rock 2 m and 5 m below that
    ///     point is cave
    ///   * cluster the hits by distance, nearest first, and return the nearest `maxMouths`
    ///
    /// TWO THINGS HAD TO CHANGE, both forced:
    ///
    ///  1. THE PLUGIN RAN IT ON A WORKER THREAD. `System.Threading` is not on the mod script
    ///     whitelist, so 600,000 samples cannot happen in one tick without freezing the game.
    ///     It is a state machine stepped under a measured millisecond budget instead -- the
    ///     same shape `PlanetGeology` already uses, for the same reason.
    ///  2. The plugin worked in its storage's local coordinates (`corner`, `size`,
    ///     `outerRadius`). The mod works in planet-relative metres and builds its sampler with
    ///     `centre = Vector3.Zero` to say so, which `FieldCarver` already does. The outer-radius
    ///     clip goes away with it: the mod's carve admission decides that.
    ///
    /// Sample spacing and the clustering separation are the plugin's own:
    /// `Scale / 16` and `max(20, Scale * 0.75)`. At the owner's tuned Scale of 440 that is a
    /// 27.5 m grid and mouths no closer than 330 m, which is why it could sweep kilometres.
    /// </summary>
    public sealed class CaveFinder
    {
        /// <summary>The plugin's cap. Spacing grows until the grid fits inside it.</summary>
        public static int MaxSamples = 600000;

        /// <summary>Depths below the surface point tested for cave. The plugin's two.</summary>
        public static readonly double[] Depths = { 2.0, 5.0 };

        /// <summary>Milliseconds of main thread per tick. The plugin had a thread; we have this.</summary>
        public static double BudgetMs = 1.5;

        // PLAIN FIELDS, NOT AUTO-PROPERTIES. An auto-property's compiler-generated backing
        // field carries [DebuggerBrowsable], which the strict whitelist gate reports as DENIED.
        // Caverns' gate was 0 denied before this file; three `{ get; private set; }` took it to
        // 2. Fathom ships the same artifacts and runs, so it is very likely a false positive --
        // but "very likely" is not worth spending a clean gate on.
        public bool Running;
        public bool Done;
        public double Radius;
        public long Sampled, HitCount;
        public int GridN;
        public double Spacing;

        readonly List<Vector3> _hits = new List<Vector3>();
        readonly Stopwatch _sw = new Stopwatch();
        CaveSampler _s;
        Func<Vector3, float> _surf;
        Vector3 _from, _t1, _t2;
        int _i, _j;
        int _maxMouths;
        CaveParams _c;

        public List<CaveMouth> Mouths = new List<CaveMouth>();

        public void Begin(CaveParams c, int seed, float planetRadius, Func<Vector3, float> surfaceAt,
                          Vector3 fromRel, double radius, int maxMouths)
        {
            _c = c; _surf = surfaceAt; _from = fromRel; Radius = radius; _maxMouths = maxMouths;
            _s = new CaveSampler(seed, c, Vector3.Zero, planetRadius);
            try { _s.SetSurfaceGrid(surfaceAt); } catch { }

            var up = Vector3.Normalize(fromRel);
            FractureSet.Tangent(ref up, out _t1, out _t2);

            // The plugin's spacing: well under a tunnel diameter, then grown until the grid
            // fits MaxSamples. Kept verbatim -- it is what makes a kilometre sweep affordable.
            Spacing = Math.Max(2.0, c.Scale / 16.0);
            GridN = (int)Math.Ceiling(radius / Spacing);
            while ((2L * GridN + 1) * (2L * GridN + 1) > MaxSamples)
            { Spacing *= 1.25; GridN = (int)Math.Ceiling(radius / Spacing); }

            _i = -GridN; _j = -GridN;
            _hits.Clear(); Mouths.Clear();
            Sampled = 0; HitCount = 0; Visited = 0; Declined = 0;
            Running = true; Done = false;
        }

        /// <summary>Grid cells looked at, whether or not the planet answered -- this is what the
        /// deadline counts. `Sampled` counts only the ones that produced a surface radius, and
        /// gating the deadline on THAT is what let a whole sweep run inside one tick.</summary>
        public long Visited;
        /// <summary>Cells where the surface query threw or returned "cannot answer".</summary>
        public long Declined;

        /// <summary>Advance by at most BudgetMs. Returns true when the sweep is finished.</summary>
        public bool Step()
        {
            if (!Running) return Done;
            _sw.Restart();
            double r2max = Radius * Radius;

            while (_j <= GridN)
            {
                double dy = _j * Spacing;
                while (_i <= GridN)
                {
                    // *** THE DEADLINE IS CHECKED ON EVERY CELL, NOT EVERY 256 SUCCESSES. ***
                    //
                    // The check used to be at the BOTTOM of this loop, gated on
                    // `(Sampled & 255) == 0` -- and `Sampled++` happens only after the surface
                    // query succeeds. A grid cell outside the radius, or a direction the planet
                    // declines, `continue`s past both. So on a planet that cannot answer, or a
                    // sweep whose radius clips most of its grid, `Sampled` barely moves and the
                    // deadline is never consulted: the whole grid -- up to `MaxSamples` -- runs
                    // in ONE tick. The visited count is its own counter now, and the check is at
                    // the top, before anything can `continue` past it.
                    if ((++Visited & 63) == 0 && _sw.Elapsed.TotalMilliseconds >= BudgetMs)
                    { _sw.Stop(); return false; }

                    double dx = _i * Spacing;
                    _i++;
                    if (dx * dx + dy * dy > r2max) continue;

                    var q = _from + _t1 * (float)dx + _t2 * (float)dy;
                    float sR = 0f;
                    try { sR = _surf(q); } catch { Declined++; continue; }
                    if (sR <= 0f) { Declined++; continue; }       // planet could not answer
                    var dir = Vector3.Normalize(q);
                    var s = dir * sR;
                    Sampled++;

                    try { _s.SetSurfaceRadius(sR); } catch { }
                    for (int d = 0; d < Depths.Length; d++)
                    {
                        var local = s - dir * (float)Depths[d];
                        bool cave = false;
                        try { cave = _s.IsCave(ref local); } catch { }
                        if (cave) { _hits.Add(s); HitCount++; break; }
                    }

                }
                _i = -GridN; _j++;
            }

            _sw.Stop();
            Mouths = Cluster(_hits, _from, Math.Max(20.0, _c.Scale * 0.75), _maxMouths);
            Running = false; Done = true;
            return true;
        }

        public void Cancel() { Running = false; Done = false; _hits.Clear(); }

        /// <summary>
        /// Nearest-first greedy clustering: a hit starts a new mouth unless an accepted mouth is
        /// within minSeparation. The plugin's, unchanged.
        /// </summary>
        public static List<CaveMouth> Cluster(List<Vector3> hits, Vector3 from,
                                              double minSeparation, int maxMouths)
        {
            var idx = new int[hits.Count];
            var key = new double[hits.Count];
            for (int i = 0; i < hits.Count; i++)
            { idx[i] = i; key[i] = Vector3.Distance(hits[i], from); }
            Array.Sort(key, idx);

            var mouths = new List<CaveMouth>();
            double sep2 = minSeparation * minSeparation;
            for (int k = 0; k < idx.Length; k++)
            {
                var h = hits[idx[k]];
                CaveMouth near = null;
                for (int m = 0; m < mouths.Count; m++)
                    if (Vector3.DistanceSquared(mouths[m].Position, h) <= sep2) { near = mouths[m]; break; }
                if (near != null) { near.Hits++; continue; }
                if (mouths.Count >= maxMouths) continue;
                mouths.Add(new CaveMouth { Position = h, Distance = key[k], Hits = 1 });
            }
            return mouths;
        }

        public string Report()
        {
            if (Running)
                return "finder: sweeping " + (Radius / 1000.0).ToString("0.00") + " km, "
                     + Sampled + " samples, " + HitCount + " hits so far"
                     + " (grid " + (2 * GridN + 1) + "^2 at " + Spacing.ToString("0.0") + " m)";
            if (Done)
                return "finder: " + Mouths.Count + " mouth(s) in "
                     + (Radius / 1000.0).ToString("0.00") + " km, from " + Sampled
                     + " samples and " + HitCount + " hits";
            return "finder: idle";
        }
    }
}
