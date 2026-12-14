// HopelessSystemMap -- the planet's OWN heightmap, read out of the live planet.
//
// WHY THIS FILE EXISTS, AND WHY IT IS NOT v3's Heightmaps.cs
// ---------------------------------------------------------
// v3's Heightmaps.cs ran the other way round. v3 GENERATED planets, so it
// turned noise into a MyHeightCubemap and handed that to the engine; the pcube
// on disk was a cache of something v3 had invented. Two reasons that file
// cannot be the one here:
//   * Sandbox.Engine.Voxels.Planet is NOT on the mod whitelist. MyHeightCubemap
//     and MyPlanetShapeProvider both live there (verified by decoding
//     MySpaceModApi's whitelist batches: the namespaces opened to ModApi
//     include Sandbox.Game.Entities, Sandbox.Definitions, VRage.Voxels and
//     VRage.ModAPI, and Sandbox.Engine appears only as three individual types
//     -- MyPhysics/CollisionLayers, MyPhysicsHelper, MySpectatorCameraController).
//     So a mod may not even NAME the cubemap type, let alone build one.
//   * the map mod does not generate anything. The planets already exist.
//
// BUT THE HEIGHTMAP IS REACHABLE, which is the point that got this file written.
// Sandbox.Game.Entities is whitelisted whole, so every public member of
// MyPlanet is callable from a mod, and the one that matters is
//
//     Vector3D GetClosestSurfacePointLocal(ref Vector3 localPos)
//
// That is a read of the planet's real heightmap through the engine's own shape
// provider -- the same data the terrain is built from, for a Keen planet and a
// modded one alike, with no knowledge of folder names, file formats or seeds.
// It works on a base-game world, which is the whole feature.
//
// WHICH CALL, AND WHY -- FROM THE IL, NOT FROM THE NAME
//   GetClosestSurfacePointGlobal(Vector3D)  -> forwards to the ref overload
//   GetClosestSurfacePointGlobal(ref ...)   -> fetches WorldMatrix, subtracts
//                                              Translation, calls ...Local,
//                                              adds it back
//   GetClosestSurfacePointLocal(ref Vector3)-> ShapeProvider.ProjectToSurface
//   GetHeightFromSurface(Vector3D)          -> GetDistanceToSurfaceCacheless
//
// So Local is the cheapest of the three: it skips a MatrixD fetch and two
// Vector3D operations per sample that the Global pair pays every call, and it
// is NOT the "Cacheless" path that GetHeightFromSurface goes down. Local space
// here means RELATIVE TO THE PLANET'S CENTRE -- established by reading what the
// Global overload subtracts, which is WorldMatrix.Translation, not
// PositionLeftBottomCorner. Guessing that one wrong puts the whole globe half a
// planet off with nothing throwing.
//
// MinimumRadius / AverageRadius / MaximumRadius are InnerRadius / Radius /
// OuterRadius off the same shape provider, and each one RETURNS 0.0f WHEN THE
// PROVIDER IS NULL rather than throwing. A planet still streaming in therefore
// reports a radius of zero and a perfectly ordinary-looking divide by (max-min)
// produces NaN across the entire globe. Ready() is that guard.
using System;
using System.Collections.Generic;
using System.IO;
using Sandbox.ModAPI;
using Sandbox.Game.Entities;
using VRageMath;
using HopelessGalaxies.Core;

namespace HopelessGalaxies.Map
{
    public static class Heightmaps
    {
        /// <summary>Samples taken per Step() call. See the note on cost below.</summary>
        public static int StepBudget = 1500;

        /// <summary>Metres per texel aimed for; PCube.AutoResolution snaps to a legal size.</summary>
        public static double TargetMetresPerTexel = 240.0;

        /// <summary>Hard ceiling on face resolution. 128 is 6*16,384 = 98,304 samples.</summary>
        public static int MaxResolution = 128;

        public static bool CacheEnabled = true;

        public static int Sampled, Loaded, Saved, Failed;

        /// <summary>
        /// A planet whose shape provider is up. Every radius getter returns 0 until
        /// it is, so this is the difference between a globe and a field of NaN.
        /// </summary>
        public static bool Ready(MyPlanet p)
        {
            if (p == null || p.MarkedForClose) return false;
            float avg = p.AverageRadius, lo = p.MinimumRadius, hi = p.MaximumRadius;
            if (!(avg > 0f) || !(hi > lo)) return false;
            return true;
        }

        /// <summary>
        /// The hill envelope in the units Globe already speaks: Globe.Build takes
        /// hillMin/hillMax as fractions of radiusM and maps height 0..1 across
        /// them, so a real planet lines up exactly when they come from its own
        /// inner and outer radius. No new unit, no conversion at the far end.
        /// </summary>
        public static bool Envelope(MyPlanet p, out double radiusM, out double hillMin, out double hillMax)
        {
            radiusM = hillMin = hillMax = 0.0;
            if (!Ready(p)) return false;
            double avg = p.AverageRadius;
            radiusM = avg;
            hillMin = p.MinimumRadius / avg - 1.0;
            hillMax = p.MaximumRadius / avg - 1.0;
            return hillMax > hillMin;
        }

        public static int ResolutionFor(MyPlanet p)
        {
            if (!Ready(p)) return 32;
            return PCube.AutoResolution(p.AverageRadius, TargetMetresPerTexel, MaxResolution);
        }

        // ------------------------------------------------------------------ keys

        /// <summary>
        /// Cache key. GetInstanceHash() is the universal hash of MyEntity.Name,
        /// which for a planet carries its generator and seed, so two worlds using
        /// the same generator do not collide and the same planet in the same world
        /// hits its cache. The resolution and the envelope are in the key too: a
        /// file written at another resolution, or for a planet whose radii differ,
        /// is a DIFFERENT file rather than a wrong one silently reused.
        /// </summary>
        public static string KeyFor(MyPlanet p, int res)
        {
            string folder = "unknown";
            try
            {
                var gen = p.Generator;
                if (gen != null && !string.IsNullOrEmpty(gen.FolderName)) folder = gen.FolderName;
            }
            catch { }
            var sb = new System.Text.StringBuilder();
            foreach (char c in folder)
                sb.Append((char.IsLetterOrDigit(c) || c == '-' || c == '_') ? c : '_');
            int lo = (int)Math.Round((double)p.MinimumRadius);
            int hi = (int)Math.Round((double)p.MaximumRadius);
            return "height-" + sb + "-" + ((uint)p.GetInstanceHash()).ToString("x8")
                   + "-" + res + "-" + lo + "-" + hi + ".pcube";
        }

        // ------------------------------------------------------------------ job

        /// <summary>
        /// One planet's sampling, carried across frames.
        ///
        /// THE SAMPLING IS ON THE GAME THREAD AND THAT IS DELIBERATE.
        /// GetClosestSurfacePointLocal reaches into the planet's shape provider,
        /// which is engine state with its own caches; nothing documents it as
        /// thread safe and a map is not worth finding out the hard way. So it is
        /// budgeted instead: StepBudget samples a frame, never a whole planet at
        /// once. At 1,500 a frame a 128 face set (98,304 samples) completes in 66
        /// frames, a little over a second, and no frame pays more than Fathom's
        /// water grid already pays for 5,504 of the same family of call.
        ///
        /// Nothing starts on its own. Begin() is called by the map when a globe is
        /// actually wanted -- no sampling at load.
        /// </summary>
        public sealed class Job
        {
            public MyPlanet Planet;
            public int Size;
            public ushort[][] Faces;
            public int Face, Row;          // cursor
            public bool Done, Aborted;
            public string Key;
            public bool FromCache;
            public long Samples;

            public double Progress
            {
                get
                {
                    if (Done) return 1.0;
                    if (Size <= 0) return 0.0;
                    return (Face * (double)Size + Row) / (PCube.Faces * (double)Size);
                }
            }
        }

        public static Job Begin(MyPlanet planet)
        {
            if (!Ready(planet)) return null;
            int res = ResolutionFor(planet);
            var j = new Job { Planet = planet, Size = res, Key = KeyFor(planet, res) };

            ushort[][] cached;
            if (CacheEnabled && TryLoad(j.Key, res, out cached))
            {
                j.Faces = cached; j.Done = true; j.FromCache = true;
                Loaded++;
                return j;
            }

            j.Faces = new ushort[PCube.Faces][];
            for (int f = 0; f < PCube.Faces; f++) j.Faces[f] = new ushort[res * res];
            return j;
        }

        /// <summary>
        /// Advance one job. Returns true when it is finished (this call or earlier).
        /// Row-at-a-time so the cursor is two ints and a resume costs nothing.
        /// </summary>
        public static bool Step(Job j)
        {
            if (j == null || j.Done) return true;
            if (!Ready(j.Planet)) { j.Aborted = true; j.Done = true; return true; }

            int size = j.Size;
            double avg = j.Planet.AverageRadius;
            double lo = j.Planet.MinimumRadius, hi = j.Planet.MaximumRadius;
            double span = hi - lo;
            if (!(span > 0.0)) { j.Aborted = true; j.Done = true; return true; }

            int budget = StepBudget > 0 ? StepBudget : 1;
            int spent = 0;
            double inv = 1.0 / (size - 1);

            while (spent < budget)
            {
                if (j.Face >= PCube.Faces) break;
                ushort[] face = j.Faces[j.Face];
                int y = j.Row;
                for (int x = 0; x < size; x++)
                {
                    V3 d = Cube.Direction(j.Face, x * inv, y * inv);
                    // Feed the probe at the planet's own average radius rather than
                    // at unit length: ProjectToSurface takes a position, and a
                    // position one metre from the centre is not obviously the same
                    // request as a direction. This one is unambiguous.
                    var probe = new Vector3((float)(d.X * avg), (float)(d.Y * avg), (float)(d.Z * avg));
                    Vector3D surf;
                    try { surf = j.Planet.GetClosestSurfacePointLocal(ref probe); }
                    catch { j.Aborted = true; j.Done = true; return true; }
                    double r = Math.Sqrt(surf.X * surf.X + surf.Y * surf.Y + surf.Z * surf.Z);
                    // A zero comes back when the probe was rejected as invalid.
                    // Clamping it to the floor would paint a real trench; treat it
                    // as "no reading" and hold the inner radius instead.
                    double q = r > 1.0 ? (r - lo) / span : 0.0;
                    if (q < 0.0) q = 0.0; else if (q > 1.0) q = 1.0;
                    face[y * size + x] = (ushort)(q * 65535.0);
                }
                spent += size;
                j.Samples += size;
                Sampled += size;
                j.Row++;
                if (j.Row >= size) { j.Row = 0; j.Face++; }
            }

            if (j.Face >= PCube.Faces)
            {
                j.Done = true;
                if (CacheEnabled) Save(j.Key, j.Faces, j.Size);
            }
            return j.Done;
        }

        /// <summary>Run a job to completion, ignoring the frame budget. Tools only.</summary>
        public static Job BuildNow(MyPlanet planet)
        {
            var j = Begin(planet);
            if (j == null) return null;
            int guard = 0;
            while (!Step(j) && guard++ < 1000000) { }
            return j;
        }

        // ------------------------------------------------------------- the cache

        public static bool TryLoad(string key, int expectSize, out ushort[][] faces)
        {
            faces = null;
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInLocalStorage(key, typeof(Heightmaps)))
                    return false;
                byte[] image;
                using (var br = MyAPIGateway.Utilities.ReadBinaryFileInLocalStorage(key, typeof(Heightmaps)))
                    image = PCubeReader.Slurp(br);
                using (var rd = new PCubeReader(image))
                {
                    if (rd.BaseSize != expectSize) return false;
                    var got = new ushort[PCube.Faces][];
                    int top = rd.LevelCount - 1;
                    for (int f = 0; f < PCube.Faces; f++) got[f] = rd.DecodeLevel(f, top);
                    faces = got;
                }
                return true;
            }
            catch (Exception e) { Failed++; Log("heightmap cache read failed (" + key + "): " + e.Message); return false; }
        }

        public static void Save(string key, ushort[][] faces, int size)
        {
            try
            {
                // A face below one tile has no pyramid and PCubeWriter refuses it.
                // Silently skipping is right: the samples are already in memory and
                // the only thing lost is the next session's shortcut.
                if (size < PCube.Tile) return;
                using (var bw = MyAPIGateway.Utilities.WriteBinaryFileInLocalStorage(key, typeof(Heightmaps)))
                    PCubeWriter.Write(bw, faces, size, PCube.MapHeight16);
                Saved++;
            }
            catch (Exception e) { Failed++; Log("heightmap cache write failed (" + key + "): " + e.Message); }
        }

        // ------------------------------------------------------- sampling the set

        /// <summary>
        /// Bilinear height, 0..1, from finished cubemap faces -- the same number
        /// Terrain.ShapedHeightAt returns for a generated body, so Globe.Build can
        /// take either source and not know which it got.
        /// </summary>
        public static double HeightAt(ushort[][] faces, int size, V3 dir)
        {
            if (faces == null || size <= 0) return 0.0;
            int face; double u, v;
            Cube.Project(dir, out face, out u, out v);
            if (face < 0 || face >= PCube.Faces) return 0.0;
            ushort[] f = faces[face];
            if (f == null) return 0.0;
            double fx = u * (size - 1), fy = v * (size - 1);
            int x0 = (int)fx, y0 = (int)fy;
            if (x0 < 0) x0 = 0; else if (x0 > size - 2) x0 = size - 2;
            if (y0 < 0) y0 = 0; else if (y0 > size - 2) y0 = size - 2;
            double tx = fx - x0, ty = fy - y0;
            double a = f[y0 * size + x0], b = f[y0 * size + x0 + 1];
            double c = f[(y0 + 1) * size + x0], d = f[(y0 + 1) * size + x0 + 1];
            double top = a + (b - a) * tx, bot = c + (d - c) * tx;
            return (top + (bot - top) * ty) / 65535.0;
        }

        // The game log, not chat. A cache miss is not the player's problem and a
        // ShowMessage per planet would be six lines of chat spam on first sight.
        static void Log(string m)
        {
            try { VRage.Utils.MyLog.Default.WriteLineAndConsole("[HopelessGalaxies] " + m); } catch { }
        }
    }
}
