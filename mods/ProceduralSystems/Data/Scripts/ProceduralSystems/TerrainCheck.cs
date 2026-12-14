using System;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
using VRage.Game;
using VRage.Utils;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// IS THE TERRAIN UNDER YOUR FEET THE TERRAIN THIS MOD SHIPPED?
    ///
    /// Two failures land in the Discord as "your planets are broken", and they
    /// look identical to a player while having nothing in common:
    ///
    ///   REDEFINED  another planet mod declares a generator with one of our
    ///              subtype ids and loads after us. The world is then that mod's
    ///              terrain wearing our name. Nothing errors.
    ///   FLAT       the heightmaps did not load -- an interrupted download, a
    ///              half-extracted folder, a mod list that dropped our data. The
    ///              generator is ours, the definition is right, and the planet is
    ///              a billiard ball.
    ///
    /// Each gets a different answer and neither is a bug in the generator, so
    /// both are worth naming before somebody spends an evening on them.
    ///
    /// HOW IT TELLS THEM APART
    ///
    /// The baked TerrainSignature carries the HillParams this mod shipped. The
    /// loaded definition carries whatever the game actually has. Comparing the
    /// two catches REDEFINED -- and it has to be a baked value, because if our
    /// generator has been replaced then the loaded definition is the other mod's
    /// and any test it ran against itself would pass.
    ///
    /// Then the real surface is probed. If the definition promises relief and the
    /// ground has none, that is FLAT.
    ///
    /// COST. Probes are GetClosestSurfacePointGlobal, one cubemap sample each, no
    /// raycast. 64 per planet on a chat command, against the 512 WaterLevel
    /// already spends without anybody noticing.
    ///
    /// This measures. It does not generate, correct or write anything.
    /// </summary>
    public static class TerrainCheck
    {
        /// <summary>Surface probes per planet.</summary>
        public const int Probes = 64;

        /// <summary>
        /// How far the loaded HillParams may drift from the shipped value before
        /// it counts as a different generator. Wide enough to absorb float
        /// round-tripping through the .sbc, far below any real retune.
        /// </summary>
        public const float HillTolerance = 0.002f;

        /// <summary>
        /// Relief below this fraction of the planet's radius reads as no relief
        /// at all. A 60 km planet with HillMax 0.12 should swing some hundreds of
        /// metres; 0.001 is 30 m on that world, which nothing of ours is.
        /// </summary>
        public const double FlatFraction = 0.001;

        public enum Verdict
        {
            /// <summary>Not one of ours: another mod's planet, or a stock one.</summary>
            NotOurs,
            Ok,
            /// <summary>The loaded generator is not the one this mod shipped.</summary>
            Redefined,
            /// <summary>Our generator, but the ground has no relief.</summary>
            Flat,
            /// <summary>The planet could not be probed.</summary>
            Unreadable
        }

        public struct Result
        {
            public Verdict Verdict;
            public string Subtype;
            public float ExpectedMin, ExpectedMax;
            public float LoadedMin, LoadedMax;
            public double ReliefFraction;

            public bool Bad { get { return Verdict == Verdict.Redefined || Verdict == Verdict.Flat; } }
        }

        /// <summary>
        /// Where the loaded HillParams come from. Replaced in tests, because the
        /// definition manager is not something a stub harness can populate
        /// honestly. Returns false when there is no definition to read.
        /// </summary>
        public static Func<string, float[]> LoadedHills = DefaultLoadedHills;

        /// <summary>
        /// The HillParams the game actually loaded for this subtype, or null if
        /// there is no such definition. Null is not a fault: a subtype we ship
        /// that the game does not have is the ore-variant case, not a conflict.
        /// </summary>
        public static float[] DefaultLoadedHills(string subtype)
        {
            try
            {
                var def = MyDefinitionManager.Static.GetDefinition<MyPlanetGeneratorDefinition>(
                    MyStringHash.GetOrCompute(subtype));
                if (def == null) return null;
                return new float[] { def.HillParams.Min, def.HillParams.Max };
            }
            catch { return null; }
        }

        /// <summary>Surface probe. Same injection point SpawnSteer uses.</summary>
        public static Func<MyPlanet, Vector3D, Vector3D> Surface =
            (planet, q) => planet.GetClosestSurfacePointGlobal(ref q);

        public static Result Check(MyPlanet planet, string subtype)
        {
            var r = new Result { Subtype = subtype, Verdict = Verdict.NotOurs };

            TerrainSignature.Entry sig;
            if (!TerrainSignature.TryGet(subtype, out sig)) return r;

            r.ExpectedMin = sig.HillMin;
            r.ExpectedMax = sig.HillMax;

            // ---- 1. is the loaded generator still ours? ----------------------
            var probe = LoadedHills;
            if (probe != null)
            {
                float[] hills = null;
                try { hills = probe(subtype); } catch { hills = null; }
                if (hills != null && hills.Length >= 2)
                {
                    r.LoadedMin = hills[0];
                    r.LoadedMax = hills[1];
                    if (Math.Abs(hills[0] - sig.HillMin) > HillTolerance ||
                        Math.Abs(hills[1] - sig.HillMax) > HillTolerance)
                    {
                        r.Verdict = Verdict.Redefined;
                        return r;
                    }
                }
            }

            // ---- 2. does the ground actually have relief? ---------------------
            if (planet == null) { r.Verdict = Verdict.Unreadable; return r; }

            Vector3D centre;
            double radius;
            try
            {
                centre = planet.PositionComp.GetPosition();
                radius = planet.MaximumRadius > 0 ? planet.MaximumRadius : 0.0;
            }
            catch { r.Verdict = Verdict.Unreadable; return r; }
            if (radius <= 0.0) { r.Verdict = Verdict.Unreadable; return r; }

            double lo = double.MaxValue, hi = double.MinValue;
            int got = 0;
            for (int i = 0; i < Probes; i++)
            {
                Vector3D dir = Fibonacci(i, Probes);
                Vector3D outside = centre + dir * (radius * 1.5);
                Vector3D s;
                try { s = Surface(planet, outside); } catch { continue; }
                double d = Vector3D.Distance(s, centre);
                if (d <= 0.0) continue;
                if (d < lo) lo = d;
                if (d > hi) hi = d;
                got++;
            }
            if (got < Probes / 2) { r.Verdict = Verdict.Unreadable; return r; }

            r.ReliefFraction = (hi - lo) / radius;

            // A generator that declares no relief cannot be judged flat.
            bool shouldHaveRelief = (sig.HillMax - sig.HillMin) > 0.02f;
            r.Verdict = (shouldHaveRelief && r.ReliefFraction < FlatFraction)
                ? Verdict.Flat
                : Verdict.Ok;
            return r;
        }

        /// <summary>Evenly spread directions. Same construction WaterLevel probes with.</summary>
        public static Vector3D Fibonacci(int i, int count)
        {
            if (count < 1) count = 1;
            double z = 1.0 - (2.0 * i + 1.0) / count;
            double rxy = Math.Sqrt(Math.Max(0.0, 1.0 - z * z));
            double phi = i * 2.399963229728653;
            return new Vector3D(Math.Cos(phi) * rxy, Math.Sin(phi) * rxy, z);
        }

        /// <summary>The doctor line. Says what to do, not merely what is wrong.</summary>
        public static string Describe(Result r, string bodyName)
        {
            switch (r.Verdict)
            {
                case Verdict.Redefined:
                    return bodyName + " (" + r.Subtype + "): ANOTHER MOD HAS REDEFINED THIS GENERATOR. "
                         + "We ship hills " + r.ExpectedMin.ToString("0.###") + " to " + r.ExpectedMax.ToString("0.###")
                         + "; the game loaded " + r.LoadedMin.ToString("0.###") + " to " + r.LoadedMax.ToString("0.###")
                         + ". The terrain is that mod's, under our name. Find the other planet mod and "
                         + "remove one of them -- this is not fixable from our side.";
                case Verdict.Flat:
                    return bodyName + " (" + r.Subtype + "): NO RELIEF. The generator is ours and correct, "
                         + "but the ground is flat to within " + (r.ReliefFraction * 100.0).ToString("0.###")
                         + "% of the radius. The heightmaps did not load: resubscribe, or check the mod "
                         + "folder still has Data/PlanetDataFiles.";
                case Verdict.Unreadable:
                    return bodyName + ": could not be probed.";
                default:
                    return null;
            }
        }
    }
}
