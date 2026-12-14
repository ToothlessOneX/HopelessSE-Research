// THE NINE WORLD-FRAMING ASSERTIONS, AS VALUES A GENERATOR CARRIES.
//
// WHY THIS FILE EXISTS. Owner, 2026-10-05:
//
//   "the main problem I had with combining v3 with a system like v2 is the assertions it pushes
//    globally. this would need to be 2 seed generators to continue to function as it was intended
//    in v2, but allow users to switch on the seeded exterior galaxy if they wish to do so."
//
// He is describing a real defect, not a preference. `Catalogue` carried its sizing and spacing
// rules as MUTABLE PUBLIC STATICS. One assignment -- v3's `Config.cs` does exactly this:
// `Catalogue.MinRadius = D(p[6]) * 1000.0` -- silently reframes EVERY body the process will ever
// describe, including bodies some other generator already made and bodies another mod placed.
// There is no way to run two generators side by side on top of that, because there is only ever
// one set of numbers and the last writer wins.
//
// WHAT WAS MEASURED BEFORE THIS WAS WRITTEN (2026-10-05). 22 mutable public statics across the
// 34-file tree, against 55 const/readonly. Of the 22, only these NINE decide what EXISTS and how
// BIG -- the rest are render cost (Heightmaps budget, Globe.Exaggeration, MapHost.BodyRange,
// Water.Enabled) or per-body shaping (Terrain, Climate) which never runs on an authored body
// anyway. So the fix is nine fields, not a rewrite.
//
// WHY IMMUTABLE, AND WHY NOT A PUSH/POP GLOBAL. The obvious shape -- keep the statics and have
// each generator swap them in and out around its run -- is wrong here, and specifically wrong in
// THIS code: `MapGlobes.For` charts bodies on `ThreadPool.QueueUserWorkItem` workers while the
// main thread is still running. A frame that can be swapped is a frame a worker can read
// half-written, and the symptom would be one wrongly-sized body per session with no repro. Every
// field is `readonly` and set once in the constructor, so a frame handed to a worker cannot change
// underneath it.
//
// RULE THIS FOLLOWS: a tuning knob that can silently corrupt its input is not a tuning knob. The
// constructor REFUSES nonsense rather than clamping quietly and reporting success, except for the
// engine wall, which is a fact about the engine and is therefore enforced rather than rejected.

using System;

namespace ProcSys3.Core
{
    /// <summary>
    /// One generator's world-framing rules. Immutable; create one per generator.
    ///
    /// `Label` is carried so a log line, a map panel or a bug report can say WHICH generator
    /// produced a body. Two generators that cannot be told apart in a log are one generator with
    /// extra steps.
    /// </summary>
    public sealed class CatalogueFrame
    {
        public readonly string Label;

        /// <summary>Smallest body generated, metres of radius.</summary>
        public readonly double MinRadius;
        /// <summary>Largest planet, metres of radius. Held under the engine wall -- see the ctor.</summary>
        public readonly double MaxPlanetRadius;
        /// <summary>Largest moon, metres of radius. Moons are small by census, not by fiat.</summary>
        public readonly double MaxMoonRadius;
        /// <summary>How hard the census is stretched onto the playable band.</summary>
        public readonly double SizeExponent;
        /// <summary>Re-weights the uniform draw before it meets the census. 1.0 = untouched.</summary>
        public readonly double SizeBias;
        /// <summary>Clear metres required between two bodies' surfaces.</summary>
        public readonly double MinSurfaceGap;
        /// <summary>Fraction of the system spacing a system's own bodies may occupy.</summary>
        public readonly double SystemFootprint;
        /// <summary>First orbit, in sqrt(L) AU.</summary>
        public readonly double InnerHzFraction;
        /// <summary>Metres between neighbouring systems.</summary>
        public readonly double GalaxySpacing;

        /// <summary>
        /// THE ENGINE WALL IS NOT A PREFERENCE, so it is enforced here rather than trusted to the
        /// caller. `Catalogue.EngineMaxRadius(hillMax)` is `262144 / (2 * (1 + hillMax))` -- past
        /// it the voxel storage needs a 19-bit octree and the clipmap's four-bit LOD field wraps.
        /// A frame that asked for more would produce bodies that cannot be indexed, and the
        /// failure would show up as terrain misbehaving at distance rather than as a refusal.
        ///
        /// Hill max 0.12 is the figure the rest of this code uses when a generator definition does
        /// not state its own.
        /// </summary>
        public const double DefaultHillMax = 0.12;

        public CatalogueFrame(string label,
                              double minRadius, double maxPlanetRadius, double maxMoonRadius,
                              double sizeExponent, double sizeBias, double minSurfaceGap,
                              double systemFootprint, double innerHzFraction, double galaxySpacing)
        {
            if (string.IsNullOrEmpty(label))
                throw new ArgumentException("a frame must be able to say which generator it is", "label");

            // Refuse, do not clamp. A frame built from a bad config should fail loudly at
            // construction, where the caller can say which setting was wrong, not produce a
            // plausible world that is quietly not the one anybody asked for.
            Need(minRadius       > 0.0, "minRadius",       minRadius);
            Need(maxPlanetRadius > 0.0, "maxPlanetRadius", maxPlanetRadius);
            Need(maxMoonRadius   > 0.0, "maxMoonRadius",   maxMoonRadius);
            Need(sizeExponent    > 0.0, "sizeExponent",    sizeExponent);
            Need(sizeBias        > 0.0, "sizeBias",        sizeBias);
            Need(minSurfaceGap  >= 0.0, "minSurfaceGap",   minSurfaceGap);
            Need(galaxySpacing   > 0.0, "galaxySpacing",   galaxySpacing);
            Need(systemFootprint > 0.0 && systemFootprint <= 1.0, "systemFootprint", systemFootprint);
            Need(innerHzFraction > 0.0, "innerHzFraction", innerHzFraction);

            if (maxPlanetRadius < minRadius)
                throw new ArgumentException("frame '" + label + "': maxPlanetRadius ("
                    + maxPlanetRadius.ToString("0") + ") is below minRadius ("
                    + minRadius.ToString("0") + "), so no planet could be generated at all");

            if (maxMoonRadius > maxPlanetRadius)
                throw new ArgumentException("frame '" + label + "': maxMoonRadius ("
                    + maxMoonRadius.ToString("0") + ") exceeds maxPlanetRadius ("
                    + maxPlanetRadius.ToString("0") + ")");

            // The one value that is enforced instead of refused, because it is the engine's
            // number and not the operator's.
            double wall = Catalogue.EngineMaxRadius(DefaultHillMax);
            if (maxPlanetRadius > wall) maxPlanetRadius = wall;
            if (maxMoonRadius   > wall) maxMoonRadius   = wall;

            Label           = label;
            MinRadius       = minRadius;
            MaxPlanetRadius = maxPlanetRadius;
            MaxMoonRadius   = maxMoonRadius;
            SizeExponent    = sizeExponent;
            SizeBias        = sizeBias;
            MinSurfaceGap   = minSurfaceGap;
            SystemFootprint = systemFootprint;
            InnerHzFraction = innerHzFraction;
            GalaxySpacing   = galaxySpacing;
        }

        static void Need(bool ok, string name, double value)
        {
            if (!ok) throw new ArgumentOutOfRangeException(
                name, value, "CatalogueFrame." + name + " is not a usable value");
        }

        /// <summary>
        /// A snapshot of the legacy statics on `Catalogue` and `Config`.
        ///
        /// THIS IS THE COMPATIBILITY PATH AND IT MATTERS. Every existing caller that never
        /// mentions a frame keeps the exact numbers it had, so behaviour is unchanged until
        /// somebody deliberately passes a different frame. The statics stay where they are for
        /// that reason -- removing them would be a bigger edit that fixes nothing today.
        /// </summary>
        /// <param name="galaxySpacing">
        /// PASSED IN, not read from `Config`. `Config` lives in ProcSys3.Plugin and this file is
        /// ProcSys3.Core -- and Core having zero references into Plugin is the entire reason these
        /// files ported to a mod cleanly in the first place (measured: the map port produced 42
        /// errors, every one a missing type, and ZERO whitelist errors). Reaching up one layer for
        /// one number would have quietly spent that, so the caller supplies it.
        /// </param>
        public static CatalogueFrame FromStatics(string label, double galaxySpacing)
        {
            return new CatalogueFrame(label,
                Catalogue.MinRadius, Catalogue.MaxPlanetRadius, Catalogue.MaxMoonRadius,
                Catalogue.SizeExponent, Catalogue.SizeBias, Catalogue.MinSurfaceGap,
                Catalogue.SystemFootprint, Catalogue.InnerHzFraction, galaxySpacing);
        }

        /// <summary>One line, for a log. Says what this generator asserts about its worlds.</summary>
        public override string ToString()
        {
            return "frame '" + Label + "': bodies "
                 + (MinRadius / 1000.0).ToString("0.#") + ".." + (MaxPlanetRadius / 1000.0).ToString("0")
                 + " km radius (moons to " + (MaxMoonRadius / 1000.0).ToString("0")
                 + " km), exponent " + SizeExponent.ToString("0.##")
                 + ", bias " + SizeBias.ToString("0.##")
                 + ", surface gap " + (MinSurfaceGap / 1000.0).ToString("0") + " km"
                 + ", footprint " + SystemFootprint.ToString("0.##")
                 + ", inner orbit " + InnerHzFraction.ToString("0.##") + " sqrt(L) AU"
                 + ", system spacing " + (GalaxySpacing / 1000.0).ToString("0") + " km";
        }
    }
}
