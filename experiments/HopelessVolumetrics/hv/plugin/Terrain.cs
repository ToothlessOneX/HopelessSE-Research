// THE PLANET'S SHAPE, TAKEN OFF THE ENGINE ONCE.
//
// Orographic rain needs the slope of the ground under the wind. The engine
// will give it - MyPlanet.GetClosestSurfacePointLocal reads the planet's real
// heightmap through its own shape provider, for a Keen planet and a modded one
// alike, with no knowledge of folder names, file formats or seeds - but a
// probe is not free, and the weather asks for the ground at every forecast
// hour, for five days, for every screen.
//
// So it is read ONCE. A few hundred thousand probes, spread over a few seconds
// at a couple of thousand a frame so that nothing stalls, into a cube map that
// is then written to disk. Every visit to that world afterwards reads the file
// back in milliseconds and the engine is never touched again. After that the
// slope is four array lookups.
//
// WHICH CALL, AND WHY - the System Map established this from the IL and it is
// worth not re-deriving:
//
//   GetClosestSurfacePointGlobal(Vector3D)   forwards to the ref overload
//   GetClosestSurfacePointGlobal(ref ...)    fetches WorldMatrix, subtracts
//                                            Translation, calls ...Local, adds
//                                            it back
//   GetClosestSurfacePointLocal(ref Vector3) ShapeProvider.ProjectToSurface
//
// Local is the cheapest: it skips a MatrixD fetch and two Vector3D operations
// per sample. Local means RELATIVE TO THE PLANET'S CENTRE.
//
// AND THE GUARD THAT MATTERS: MinimumRadius, AverageRadius and MaximumRadius
// all return 0 when the shape provider is not up yet rather than throwing, so
// a planet still streaming in reports a radius of zero and an ordinary-looking
// divide by (max - min) produces NaN across the entire globe. Ready() is that
// guard and it is checked every time, not once.
using System;
using System.IO;
using Sandbox.Game.Entities;
using VRageMath;
using HopelessVolumetrics;

namespace HopelessVolumetrics.Plugin
{
    internal static class Terrain
    {
        /// <summary>Ground resolution to aim for, metres per texel. The
        /// gradient the weather wants is over the distance air travels while
        /// its condensate forms and falls - a kilometre or two - so sampling
        /// much finer than a few hundred metres describes bumps the weather
        /// never notices and costs four times as much per halving.</summary>
        internal const double MetresPerTexel = 400.0;

        /// <summary>Probes per Update. The System Map budgets 1,500 a frame
        /// for a job a player is watching a progress bar for; this one runs
        /// unannounced while somebody flies around, so it is gentler.</summary>
        internal static int Budget = 800;

        internal static HeightField Field;
        internal static ITerrain Source = new FlatTerrain();
        internal static string Note = "no planet yet";
        internal static bool FromCache;
        internal static long Probes;
        internal static double BuildSeconds;

        static long s_key;
        static DateTime s_started;
        static bool s_saved;

        internal static bool Complete
        {
            get { return Field != null && Field.Complete; }
        }

        /// <summary>Called every Update with the planet under the camera.
        /// Cheap once the table is built: one comparison.</summary>
        internal static void Tick(MyPlanet planet)
        {
            try
            {
                if (planet == null) { Note = "not near a planet"; return; }
                if (!Ready(planet))
                { Note = "the planet's shape provider is not up yet"; return; }

                long key = KeyFor(planet);
                if (key != s_key) Begin(planet, key);
                if (Field == null || Field.Complete) return;

                double avg = planet.AverageRadius;
                Field.Fill((x, y, z) =>
                {
                    var probe = new Vector3((float)(x * avg), (float)(y * avg),
                                            (float)(z * avg));
                    try
                    {
                        Vector3D surf =
                            planet.GetClosestSurfacePointLocal(ref probe);
                        Probes++;
                        return Math.Sqrt(surf.X * surf.X + surf.Y * surf.Y
                                         + surf.Z * surf.Z);
                    }
                    catch (Exception) { return 0.0; }
                }, Budget);

                if (Field.Complete)
                {
                    BuildSeconds = (DateTime.UtcNow - s_started).TotalSeconds;
                    Source = new FieldTerrain(Field);
                    Save();
                    Note = string.Format(
                        "built from {0:N0} probes in {1:F1} s, {2:F0} m per"
                        + " texel, relief {3:F0} m", Probes, BuildSeconds,
                        Field.MetresPerTexel, Field.SpanM);
                    Log.Line("terrain: " + Note);
                }
                else
                {
                    Note = string.Format("building, {0:F0}% done",
                        100.0 * Field.Written / Math.Max(Field.Total, 1));
                }
            }
            catch (Exception e) { Log.Ex("Terrain.Tick", e); }
        }

        static bool Ready(MyPlanet p)
        {
            if (p == null || p.MarkedForClose) return false;
            float avg = p.AverageRadius, lo = p.MinimumRadius,
                  hi = p.MaximumRadius;
            return avg > 0f && hi > lo;
        }

        /// <summary>What the table was built FOR. A file that does not match
        /// is a cache miss, not a mountain in the wrong place.</summary>
        static long KeyFor(MyPlanet p)
        {
            string name = "";
            try { name = p.StorageName ?? ""; } catch (Exception) { }
            if (name.Length == 0)
            {
                try { name = p.Generator != null
                        ? p.Generator.Id.SubtypeName : ""; }
                catch (Exception) { }
            }
            return Store.Key(name, p.AverageRadius, p.MinimumRadius,
                             p.MaximumRadius, HeightField.SizeFor(
                                 p.AverageRadius, MetresPerTexel));
        }

        static void Begin(MyPlanet planet, long key)
        {
            s_key = key;
            s_saved = false;
            Probes = 0;
            FromCache = false;
            s_started = DateTime.UtcNow;
            if (Load())
            {
                Source = new FieldTerrain(Field);
                FromCache = true;
                Note = string.Format(
                    "read from the cache, {0:F0} m per texel, relief {1:F0} m",
                    Field.MetresPerTexel, Field.SpanM);
                Log.Line("terrain: " + Note);
                return;
            }

            int size = HeightField.SizeFor(planet.AverageRadius,
                                           MetresPerTexel);
            Field = new HeightField(size, planet.AverageRadius,
                                    planet.MinimumRadius,
                                    planet.MaximumRadius);
            // Until it is finished the weather behaves as it did before there
            // was any terrain at all - a smooth sphere - rather than as though
            // half a planet were flat.
            Source = new FlatTerrain();
            Note = "building " + size + "x" + size + " x 6";
            Log.Line("terrain: " + Note + " for " + planet.StorageName
                     + " (" + Field.Total.ToString("N0") + " probes, about "
                     + (Field.Total / Math.Max(Budget, 1) / 60).ToString("F0")
                     + " s)");
        }

        static bool Load()
        {
            byte[] payload;
            if (!Cache.TryRead(HeightField.Kind, s_key, out payload))
                return false;
            var f = HeightField.FromBytes(payload);
            if (f == null || !f.Complete)
            {
                Log.Line("terrain cache rejected: incomplete table");
                return false;
            }
            Field = f;
            return true;
        }

        static void Save()
        {
            if (s_saved || Field == null || !Field.Complete) return;
            s_saved = true;
            Cache.Write(HeightField.Kind, s_key, Field.ToBytes());
        }

        internal static string Status()
        {
            if (Field == null) return "terrain: " + Note;
            return string.Format(
                "terrain {0}: {1}x{1} x 6, {2:F0} m per texel, {3:F0}% built,"
                + " relief {4:F0} m{5}",
                FromCache ? "from cache" : "sampled", Field.Size,
                Field.MetresPerTexel,
                100.0 * Field.Written / Math.Max(Field.Total, 1),
                Field.SpanM,
                BuildSeconds > 0.0
                    ? ", " + BuildSeconds.ToString("F1") + " s to build" : "");
        }

        internal static void Forget()
        {
            Field = null;
            Source = new FlatTerrain();
            s_key = 0; s_saved = false;
            Note = "forgotten";
        }
    }
}
