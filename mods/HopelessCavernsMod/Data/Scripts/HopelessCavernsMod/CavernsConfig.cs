using System;
using System.Collections.Generic;
using System.Xml.Serialization;
using Sandbox.ModAPI;

namespace HopelessCavernsMod
{
    /// <summary>
    /// The mod's own config, so the look can be tuned WITHOUT a redeploy.
    ///
    /// This exists because of how the first build got the look wrong. I took the defaults out of
    /// CaveField.cs and shipped them as "the plugin's values"; the owner's actual look lived in
    /// a 33 KB config.xml he had tuned over weeks, and on the parameters that matter the two
    /// disagreed by as much as 2.5x. Baking numbers into source is what made that failure
    /// possible and what made fixing it cost a deploy. A file he can edit removes both.
    ///
    /// IT IS THE MOD'S OWN FILE, NOT THE PLUGIN'S. The standing rule is that the plugin's
    /// config.xml is never written to -- it is read for its values and otherwise left alone --
    /// and beyond that the plugin is never shipping, so a mod that depended on its file would
    /// break for everyone else. The DEFAULTS here are the plugin config's values; the FILE is
    /// separate.
    ///
    /// World storage, not global: two worlds can want different caves.
    /// </summary>
    public class CavernsConfig
    {
        public const string FileName = "HopelessCaverns.xml";

        /// <summary>
        /// Bumped whenever the code's choices change in a way a saved file would otherwise
        /// override. `Load` migrates the world-level scalars once per bump -- see the migration
        /// block there. The cave parameters need no version at all, because `Caves` is
        /// `[XmlIgnore]` and always comes from code.
        /// </summary>
        public const int CurrentVersion = 3;
        public int Version = CurrentVersion;

        /// <summary>
        /// *** THE OWNER'S OWN CHANGES, AND THE ONLY CAVE VALUES THE FILE CARRIES. ***
        ///
        /// Applied LAST, after the code defaults and after this planet's preset, so a value
        /// written here cannot be undone by walking up to a planet. One entry per knob; the
        /// names are the field names of `CaveParams`, and `CaveKnobs.Apply` says out loud when
        /// it does not recognise one instead of ignoring it.
        /// </summary>
        public List<CaveKnob> Overrides = new List<CaveKnob>();

        // Shape and abundance. Defaults are the live tuned values; see CaveParams.
        // *** THE OWNER'S TUNED LOOK IS THE DEFAULT, NOT CaveField.cs's SOURCE DEFAULTS. ***
        // `new CaveParams()` is where the code started, not where the caves are. Shipping those
        // as "the look" has already happened once; LiveConfig exists so it cannot happen by
        // omission, and until now it was an empty method nobody called.
        /// *** NOT SERIALISED, AND THAT IS THE FIX. ***
        ///
        /// This field used to be written to the file and read back as the authority, and two
        /// defects followed from that one decision:
        ///
        ///   1. `ApplyPlanetTuning` called `LiveConfig.ApplyFor(Params, gen)` where `Params` IS
        ///      this object -- the same reference -- so a planet preset overwrote the saved
        ///      values in place, and `/caverns save` wrote the preset back into the file. Every
        ///      value the owner put here was eaten on first approach to a planet.
        ///   2. Once a number is IN the file, the file wins over every later change to the code.
        ///      That is exactly how the owner's tuned look sat hidden behind source defaults for
        ///      a week, and it would have blocked every change made from here on.
        ///
        /// So the base is ALWAYS the code's, the planet preset is applied to a COPY, and the
        /// owner's deliberate changes live in `Overrides` where they are visible, few, and
        /// applied last. `[XmlIgnore]` also means an OLD file's `<Caves>` block is simply an
        /// unknown element and is skipped, so nothing has to be migrated by hand.
        [XmlIgnore]
        public CaveParams Caves = LiveConfig.Tuned();

        // Carving budget.
        public float  RegionM         = 192f;
        public double CarveRadiusM    = 420.0;
        public int    CapsulesPerTick = 20;
        public int    SettleTicks     = 300;

        /// <summary>
        /// Deepest carve, metres below the surface. 0 = no limit.
        ///
        /// THIS IS THE OTHER HALF OF THE SWISS-CHEESE ANSWER. The plugin's config sets
        /// BranchHorizons 0, which Branchwork reads as "run horizons all the way to the core",
        /// so the network continues down to BranchCore (6% of the planet radius). For a 60 km
        /// planet that is fifty-six kilometres of cave. The plugin could afford it because its
        /// caves cost nothing and are only evaluated where a voxel is actually requested; a mod
        /// pays per capsule AND per byte of save, so a depth limit is worth far more here than
        /// it ever was there.
        ///
        /// *** IT IS NOW 0, AND THE 1200 WAS MY MISTAKE, NOT A BUDGET. ***
        ///
        /// Owner, 2026-10-10: *"Caverns arent close to as deep as before ... I want to travel for
        /// miles within cave systems."* Measured the same day over a 5 km cube: the generator's
        /// biggest system reaches 6,380 m, and **MaxDepthM 1200 throws away 66% of the capsules
        /// in that cube**. A mile is 1,609 m, so the cap was below the thing he asked for.
        ///
        /// The reasoning above is wrong in one specific way: the carve is ALREADY bounded, by
        /// `CarveRadiusM` around a player. A depth limit does not stop work being done on rock
        /// nobody sees -- proximity does that -- it stops work being done on rock a player is
        /// STANDING NEXT TO, once he is deep enough. A player 2 km down with a 1,200 m cap gets
        /// no caves at all, which is the complaint.
        ///
        /// So the budget is distance, as it always really was. 0 = no depth limit; the horizon
        /// stack runs to BranchCore (0.06R) and the player decides how far down he goes.
        /// </summary>
        public double MaxDepthM = 0.0;

        /// <summary>
        /// *** WHICH GENERATOR CARVES. FALSE = the plugin's branchwork, which is the one that
        /// worked. ***
        ///
        /// Owner, 2026-10-09, looking at a 60 m round pit: "this is not even close to the
        /// success we had with the plugin ... why is it so hard for you to repeat the success
        /// you already had?" The answer was that the plugin's generator had been switched off
        /// the whole time -- `LiveConfig.Apply` was an empty method, so `Branchwork` sat at the
        /// SOURCE default of 0 instead of his tuned 1 -- and a process-driven conduit network
        /// was built alongside it and given precedence.
        ///
        /// So the default is now his: Branchwork carves, tuned by LiveConfig from his own
        /// config.xml. The conduit network stays, behind this switch, because the measured work
        /// in it is real (mouths that breach, 95.5% walkable, the shared water table) -- but it
        /// is NOT the look, and it does not get to override the look by default.
        ///
        /// `/caverns conduit` toggles it at runtime.
        /// </summary>
        /// Default TRUE from 2026-10-11: the conduit network is the carver. A world
        /// written before that date carries `false` in its own config and keeps branchwork
        /// until `/caverns conduit` is typed -- the saved value wins, which is correct.
        public bool UseConduitNetwork = true;

        /// <summary>
        /// 0 auto-detect HopelessFathom in the save, 1 assume present, 2 assume absent.
        /// Persisted so a world run without Fathom does not pay for it on every load.
        /// </summary>
        public int ForFathom = 0;

        public static CavernsConfig Load()
        {
            var cfg = new CavernsConfig();
            try
            {
                if (MyAPIGateway.Utilities.FileExistsInWorldStorage(FileName, typeof(CavernsConfig)))
                {
                    string xml;
                    using (var r = MyAPIGateway.Utilities.ReadFileInWorldStorage(FileName, typeof(CavernsConfig)))
                        xml = r.ReadToEnd();
                    var got = MyAPIGateway.Utilities.SerializeFromXML<CavernsConfig>(xml);
                    if (got != null)
                    {
                        // `Caves` is [XmlIgnore], so this is always the code's base, never the
                        // file's. The null guard stays because a hand-edited file can still
                        // produce an object graph nobody predicted.
                        if (got.Caves == null) got.Caves = LiveConfig.Tuned();
                        if (got.Overrides == null) got.Overrides = new List<CaveKnob>();

                        // *** MIGRATION: THE CODE WINS ONCE, PER VERSION. ***
                        //
                        // These five are world-level and ARE persisted, so `/caverns save` can
                        // record a runtime change. That also means an old file's value beats a
                        // new default forever -- the same trap `Caves` fell into. MaxDepthM is
                        // the live example: it was 1200 in every saved world and the measurement
                        // says 1200 discards two thirds of the network.
                        //
                        // `Version` is what breaks the tie. On an older file the code's choices
                        // are taken ONCE and written back; after that the owner's saved values
                        // stick until the next bump. `Overrides` and the carver switch are his
                        // and are never migrated.
                        if (got.Version < CurrentVersion)
                        {
                            var def = new CavernsConfig();
                            got.RegionM = def.RegionM;
                            got.CarveRadiusM = def.CarveRadiusM;
                            got.CapsulesPerTick = def.CapsulesPerTick;
                            got.SettleTicks = def.SettleTicks;
                            got.MaxDepthM = def.MaxDepthM;
                            got.Version = CurrentVersion;
                            Save(got);
                        }
                        return got;
                    }
                }
            }
            catch { /* a broken config must not stop the mod: fall through to defaults */ }
            Save(cfg);
            return cfg;
        }

        public static void Save(CavernsConfig cfg)
        {
            try
            {
                string xml = MyAPIGateway.Utilities.SerializeToXML(cfg);
                using (var w = MyAPIGateway.Utilities.WriteFileInWorldStorage(FileName, typeof(CavernsConfig)))
                    w.Write(xml);
            }
            catch { }
        }
    }
}
