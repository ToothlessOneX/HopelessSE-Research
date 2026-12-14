// THE WORLD'S GALAXY SETTINGS, KEPT IN THE WORLD.
//
// File: HopelessGalaxies.xml in the world's storage (Storage\<mod>\ inside the save), written on the first
// load with every default spelled out, so an operator edits a real file instead of guessing names.
//
// TWO VALUES ARE DECIDED ONCE AND THEN NEVER CHANGE ON THEIR OWN:
//   Seed            picked on the first load of a world and written back. Every generated system follows from
//                   it, so changing it by hand moves every system that has not been visited yet.
//   HomeExtentKm    how far the world's own planets reach, measured on the first build and written back. The
//                   outer systems are spaced from it; if it were re-measured every load, adding one planet
//                   to the home system would slide the whole galaxy outward under the player.
//   MadeHome        whether the world had no planets of its own, so the mod made a home system (-1 = decide).
// The first two are written as 0 in a fresh file, which means "decide on first use".
//
// The sizes default to ProceduralSystems v2's own defaults (ModConfig.cs: planets 60..120 km across, moons
// from 19 km, 0.28..0.45 of their parent, 30 km surface gap, first orbit 1,000 km) so a player who knows v2
// meets the same scale. Sizes are DIAMETERS in kilometres, as v2 states them; the frame halves them.
using System;
using Sandbox.ModAPI;
using HopelessGalaxies.Core;

namespace HopelessGalaxies
{
    public class GalaxyConfig
    {
        public const string FileName = "HopelessGalaxies.xml";

        public bool   Enabled = true;
        public long   Seed = 0;
        public int    Systems = 64;
        public int    BodiesPerSystem = 8;
        public double HomeExtentKm = 0;
        /// <summary>
        /// A world with no planets of its own gets a home system made for it (owner, 2026-10-22). -1 = not decided
        /// yet (decided on the first build and written back), 0 = no, 1 = yes. MadeHomeX/Y/Z: where the first
        /// player was when it was made (metres); the starter world is placed from there. Not edited by hand.
        /// </summary>
        public int    MadeHome = -1;
        public bool   MadeHomeAnchored = false;
        public double MadeHomeX = 0, MadeHomeY = 0, MadeHomeZ = 0;

        public float  MinPlanetSizeKm = 60f;
        public float  MaxPlanetSizeKm = 120f;
        public float  MinMoonSizeKm = 19f;
        public float  MoonMinSizeRatio = 0.28f;
        public float  MoonMaxSizeRatio = 0.45f;
        public float  MoonParentMinSizeKm = 75f;
        public int    MaxMoonsPerPlanet = CatalogueFrame.DefaultMaxMoonsPerPlanet;
        public double MinSurfaceGapKm = 30.0;
        public double InnerOrbitKm = 1000.0;

        /// <summary>Planet bodies spawned per server tick at most. One is deliberate: a voxel planet is expensive.</summary>
        public int    SpawnPerTick = 1;
        /// <summary>Spawn belt rocks and captured rocks when a system is reached (voxel asteroids, not planets).</summary>
        public bool   SpawnRocks = true;
        /// <summary>Rocks created per spawn pass (every 10th server tick). v2 used 6 per batch.</summary>
        public int    RocksPerPass = 4;

        /// <summary>HopelessGate: chance a planet carries a gate on its surface (every system gets at least one).</summary>
        public double GatePlanetChance = 0.5;
        /// <summary>HopelessGate: chance a moon carries a gate.</summary>
        public double GateMoonChance = 0.25;
        /// <summary>HopelessGate: gates stand within this many degrees of the equator (no gates on the ice caps).</summary>
        public double GateMaxLatitudeDeg = 60.0;

        /// <summary>HopelessGate: power a dial draws while dialling and while its gate is open, megawatts. The only cost of travel.</summary>
        public float  GatePowerMW = 30f;
        /// <summary>HopelessGate: seconds each glyph takes to lock while dialling.</summary>
        public double GateLockSeconds = 1.0;
        /// <summary>HopelessGate: an open gate closes this many seconds after the last crossing.</summary>
        public double GateIdleCloseSeconds = 20.0;
        /// <summary>HopelessGate: an open gate closes after this many seconds whatever is crossing.</summary>
        public double GateMaxOpenSeconds = 120.0;

        public string[] TemperateGenerators = { "EarthLike", "Alien" };
        public string[] OceanGenerators     = { "EarthLike" };
        public string[] YoungGenerators     = { "EarthLike", "Alien" };
        public string[] DesertGenerators    = { "Pertam", "Triton" };
        public string[] ScorchedGenerators  = { "Mars", "Titan" };
        public string[] IceGenerators       = { "Europa" };
        public string[] InnerMoonGenerators = { "Moon" };
        public string[] OuterMoonGenerators = { "Europa", "Titan", "Moon" };

        public GeneratorPools Pools()
        {
            return new GeneratorPools
            {
                Temperate = TemperateGenerators, Ocean = OceanGenerators, Young = YoungGenerators,
                Desert = DesertGenerators, Scorched = ScorchedGenerators, Ice = IceGenerators,
                MoonInner = InnerMoonGenerators, MoonOuter = OuterMoonGenerators,
            };
        }

        /// <summary>Clamp everything to a range the generator is known to handle. Returns what was changed.</summary>
        public string Clamp()
        {
            var sb = new System.Text.StringBuilder();
            Func<string, double, double, double, double> c = (name, v, lo, hi) =>
            {
                if (double.IsNaN(v) || v < lo || v > hi)
                {
                    double nv = double.IsNaN(v) ? lo : Math.Max(lo, Math.Min(hi, v));
                    sb.Append(name).Append(' ').Append(v).Append("->").Append(nv).Append("; ");
                    return nv;
                }
                return v;
            };
            Systems = (int)c("Systems", Systems, 1, 512);
            BodiesPerSystem = (int)c("BodiesPerSystem", BodiesPerSystem, 1, 24);
            MinPlanetSizeKm = (float)c("MinPlanetSizeKm", MinPlanetSizeKm, 5, 500);
            MaxPlanetSizeKm = (float)c("MaxPlanetSizeKm", MaxPlanetSizeKm, MinPlanetSizeKm + 1, 500);
            MinMoonSizeKm = (float)c("MinMoonSizeKm", MinMoonSizeKm, 1, 200);
            MoonMinSizeRatio = (float)c("MoonMinSizeRatio", MoonMinSizeRatio, 0.05, 0.9);
            MoonMaxSizeRatio = (float)c("MoonMaxSizeRatio", MoonMaxSizeRatio, MoonMinSizeRatio, 0.9);
            MoonParentMinSizeKm = (float)c("MoonParentMinSizeKm", MoonParentMinSizeKm, 5, 500);
            MaxMoonsPerPlanet = (int)c("MaxMoonsPerPlanet", MaxMoonsPerPlanet, 0, 24);
            MinSurfaceGapKm = c("MinSurfaceGapKm", MinSurfaceGapKm, 5, 500);
            InnerOrbitKm = c("InnerOrbitKm", InnerOrbitKm, 100, 100000);
            SpawnPerTick = (int)c("SpawnPerTick", SpawnPerTick, 1, 4);
            RocksPerPass = (int)c("RocksPerPass", RocksPerPass, 1, 50);
            GatePowerMW = (float)c("GatePowerMW", GatePowerMW, 0, 1000);
            GateLockSeconds = c("GateLockSeconds", GateLockSeconds, 0.1, 10);
            GateIdleCloseSeconds = c("GateIdleCloseSeconds", GateIdleCloseSeconds, 3, 600);
            GateMaxOpenSeconds = c("GateMaxOpenSeconds", GateMaxOpenSeconds, GateIdleCloseSeconds, 3600);
            GatePlanetChance = c("GatePlanetChance", GatePlanetChance, 0, 1);
            GateMoonChance = c("GateMoonChance", GateMoonChance, 0, 1);
            GateMaxLatitudeDeg = c("GateMaxLatitudeDeg", GateMaxLatitudeDeg, 0, 85);
            if (HomeExtentKm < 0) HomeExtentKm = 0;
            return sb.ToString();
        }

        /// <summary>Read the world's file, or make one. Server only. Never throws.</summary>
        public static GalaxyConfig LoadOrCreate(out bool created)
        {
            created = false;
            GalaxyConfig cfg = null;
            try
            {
                if (MyAPIGateway.Utilities.FileExistsInWorldStorage(FileName, typeof(GalaxyConfig)))
                {
                    string xml;
                    using (var r = MyAPIGateway.Utilities.ReadFileInWorldStorage(FileName, typeof(GalaxyConfig)))
                        xml = r.ReadToEnd();
                    cfg = MyAPIGateway.Utilities.SerializeFromXML<GalaxyConfig>(xml);
                }
            }
            catch (Exception e)
            {
                // An unreadable file is NOT replaced: writing defaults over it would throw away the seed and
                // move every system. The galaxy is switched off for the session and the reason is logged.
                Log.Error("config: " + FileName + " could not be read; the galaxy is OFF for this session and the file is left as it is", e);
                var off = new GalaxyConfig(); off.Enabled = false; off.m_readOnly = true;
                return off;
            }
            if (cfg == null) { cfg = new GalaxyConfig(); created = true; }
            string clamped = cfg.Clamp();
            if (clamped.Length > 0) Log.Warn("config: out-of-range values clamped: " + clamped);
            if (cfg.Seed == 0)
            {
                // A new world's seed. Ticks are fine here: it is used once and then stored.
                long t = DateTime.UtcNow.Ticks;
                ulong h = unchecked((ulong)t * 0x9E3779B97F4A7C15UL); h ^= h >> 29;
                cfg.Seed = unchecked((long)(h & 0x7FFFFFFFFFFFFFFFUL)) | 1L;
                created = true;
            }
            if (created) cfg.Save();
            return cfg;
        }

        bool m_readOnly;

        public void Save()
        {
            if (m_readOnly) return;
            try
            {
                string xml = MyAPIGateway.Utilities.SerializeToXML(this);
                using (var w = MyAPIGateway.Utilities.WriteFileInWorldStorage(FileName, typeof(GalaxyConfig)))
                { w.Write(xml); w.Flush(); }
            }
            catch (Exception e) { Log.Error("config: could not write " + FileName, e); }
        }

        public GatePlanSettings Gates()
        { return new GatePlanSettings { PlanetChance = GatePlanetChance, MoonChance = GateMoonChance, MaxLatitudeDeg = GateMaxLatitudeDeg }; }

        /// <summary>The same settings in the pure form the generator takes.</summary>
        public PlanSettings Plan()
        {
            return new PlanSettings
            {
                Seed = unchecked((ulong)Seed), Systems = Systems, BodiesPerSystem = BodiesPerSystem,
                MinPlanetSizeKm = MinPlanetSizeKm, MaxPlanetSizeKm = MaxPlanetSizeKm, MinMoonSizeKm = MinMoonSizeKm,
                MoonMinSizeRatio = MoonMinSizeRatio, MoonMaxSizeRatio = MoonMaxSizeRatio,
                MoonParentMinSizeKm = MoonParentMinSizeKm, MaxMoonsPerPlanet = MaxMoonsPerPlanet,
                MinSurfaceGapKm = MinSurfaceGapKm, InnerOrbitKm = InnerOrbitKm, Pools = Pools(),
            };
        }
    }
}
