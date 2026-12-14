using System;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** THE OWNER'S TUNED LOOK, APPLIED. GENERATED FROM HIS OWN config.xml. ***
    ///
    /// Source: %AppData%\\SpaceEngineers\\Storage\\HopelessCaverns\\config.xml, 33,377 bytes,
    /// tuned over weeks with the EDT gauge against Space Engineers block sizes. Read, never
    /// written. Generated field by field against the real `CaveParams` declarations in
    /// CaveFieldFull.cs -- not transcribed by hand.
    ///
    /// *** WHY THIS FILE WAS EMPTY AND WHAT THAT COST. ***
    /// It existed, with a long header explaining that shipping CaveField.cs's SOURCE DEFAULTS as
    /// "the look" had already happened once and must not happen again -- and `Apply` had an
    /// EMPTY BODY. Nothing referenced it and it was never deployed. So the mod has been running
    /// source defaults the whole time, on 42 of 64 fields, including **Branchwork = 0**, which
    /// switches off the plugin's branchwork generator entirely. The owner's caves come FROM that
    /// generator. The file written to prevent the failure contained the failure.
    ///
    /// *** AND THE RULES ARE HERE NOW TOO. ***
    /// The header said the per-generator overrides could not come across because the plugin
    /// applies them by reflection and System.Reflection is not whitelisted, so "every planet
    /// currently gets EarthLike's numbers". It then named the fix: "an explicit per-generator
    /// applier -- the same shape as this file, keyed on the generator name -- and no reflection
    /// is needed for it." That is `ApplyFor` below: all 38 rules, written out.
    ///
    /// UNRESOLVED AND NOT GUESSED: the config carries both `Mars` and `@Mars` style keys with
    /// DIFFERENT numbers (Scale 462 vs 450). The plugin's matcher decided what the `@` meant and
    /// it is not in the mod. `ApplyFor` tries the plain name first and the `@` form second, and
    /// says so here rather than inventing a rule.
    /// </summary>
    public static class LiveConfig
    {
        /// <summary>How many base fields this applies. Reported by /caverns stats.</summary>
        public const int BaseFieldCount = 64;
        /// <summary>How many per-generator rules are written out below.</summary>
        public const int RuleCount = 38;

        /// <summary>The owner's tuned BASE configuration.</summary>
        public static void Apply(CaveParams p)
        {
            if (p == null) return;
            p.Avens = 0.45f;
            p.BranchBend = 3;
            p.BranchCell = 130f;
            p.BranchCore = 0.06f;
            p.BranchFactor = 3;
            p.BranchGrow = 2.6f;
            p.BranchHorizons = 0;
            p.BranchJitter = 0.75f;
            p.BranchLevelDrop = 1;
            p.BranchLevels = 3;
            p.BranchMeander = 20f;
            p.BranchRadius = 4f;
            p.BranchRooms = 0.5f;
            p.BranchSpacing = 90f;
            p.BranchTop = 80f;
            p.BranchWall = 2.5f;
            p.Branchwork = 1f;
            p.Canyons = 0.6f;
            p.Chambers = 0.7f;
            p.DepthMetres = 60000f;
            p.FloorLift = 3f;
            p.JointDepth = 2f;
            p.Joints = 0.7f;
            // *** THE LANTERN, FROM MEASUREMENT RATHER THAN FROM THE PLUGIN'S config.xml. ***
            //
            // These four were 2 / 40 / 8 / 100 -- lifted from the plugin's file -- and that is a
            // TORCH. Stock `MyCharacter` carries `REFLECTOR_INTENSITY = 25` and a cone half-angle
            // of about 68 degrees (`ReflectorConeMaxAngleCos = 0.373`), so an intensity of 2.4
            // against 25 and a 38-degree cone was dimmer and narrower than the helmet lamp it
            // was supposed to extend. Owner: *"the point was extended light distance to be able
            // to light up a large cave in front of me"*, and the measured room sizes say how far
            // that has to reach -- half-width p90 118 m, sight line p90 300 m (capped).
            //
            // THEY ALSO HAVE TO LIVE HERE NOW. `CavernsConfig.Caves` is no longer read back from
            // the world file, so a value that exists only in `HopelessCaverns.xml` is a value
            // that is about to be lost -- and `ApplyLamp` reads `LampRange > 0` as the on switch,
            // so leaving the old 100 here would quietly hand back the torch.
            p.LampBrightness = 90f;     // against stock 25
            p.LampCone = 65f;           // half-angle, just inside stock's ~68
            p.LampGlow = 120f;          // the point light that fills a hall rather than a spot
            p.LampRange = 300f;         // p90 sight line in the measured rooms
            p.Layering = 0.25f;
            p.MaxLod = 2;
            p.Mouths = 0.28f;
            p.Ore = 0.5f;
            p.OreBand = 60f;
            p.OreDepth = 700f;
            p.OreRadius = 14f;
            p.OreSpacing = 1200f;
            p.OreSubtype = "Iron_02";
            p.PitDepth = 260f;
            p.Pits = 0.6f;
            p.Pockets = 1.6f;
            p.Regions = 0.5f;
            p.RoomLayers = 0.35f;
            p.Rough = 0.5f;
            p.Round = 1f;
            p.Rubble = 0.35f;
            p.Scale = 440f;
            p.ScaleCeil = 1f;
            p.ScaleFloor = 0.45f;
            p.ScaleRadius = 60000f;
            p.Seal = 50f;
            p.SeedOffset = 0;
            p.Soft = 0.15f;
            p.SpeleothemLength = 5f;
            p.Speleothems = 0.5f;
            p.Strata = 2.5f;
            p.StrataPeriod = 7f;
            p.Taper = 5000f;
            p.TraverseBore = 60f;
            p.TraverseHalo = 900f;
            p.TraverseWall = 20f;
            p.Traverses = 0;
            p.WaterTable = 350f;
            p.Width = 0.115f;
            p.WidthVar = 0.55f;
            p.Wobble = 0.35f;
        }

        /// <summary>
        /// The base config, then this generator's own overrides. `generator` is the planet
        /// generator's subtype, e.g. "EarthLike", "Mars", "ProcSys_Volcanic".
        /// </summary>
        public static void ApplyFor(CaveParams p, string generator)
        {
            if (p == null) return;
            Apply(p);
            // *** THE FLOOR FOLLOWS THE PROCESS, AND THE PROCESS DIFFERS BY PLANET. ***
            // Owner, 2026-10-11: "caves form differently in different settings ... they have
            // different environments and geology that a single tune would not cover."
            // Applied BEFORE the per-generator rules below, so any rule still wins.
            CaveGenesis.Apply(p, CaveGenesis.For(generator));
            if (string.IsNullOrEmpty(generator)) return;
            if (!Rule(p, generator)) Rule(p, "@" + generator);
        }

        /// <summary>False where the owner turned caves off for a generator outright.</summary>
        public static bool CavesEnabledFor(string generator)
        {
            if (generator == "RealStar") return false;
            return true;
        }

        /// <summary>One generator's overrides. Returns false when no rule matched.</summary>
        static bool Rule(CaveParams p, string m)
        {
            switch (m)
            {
                case "EarthLike":
                    return true;            // base config, no overrides
                case "Alien":
                    p.Scale = 422f;
                    return true;
                case "Mars":
                    p.Avens = 0.6f;
                    p.Canyons = 0.8f;
                    p.Mouths = 0.36f;
                    p.PitDepth = 320f;
                    p.Pits = 0.7f;
                    p.Pockets = 0.8f;
                    p.Round = 0.75f;
                    p.Rubble = 0.45f;
                    p.Scale = 462f;
                    p.Seal = 35f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.12f;
                    p.WaterTable = 950f;
                    return true;
                case "Pertam":
                    p.Avens = 0.6f;
                    p.Canyons = 0.8f;
                    p.Mouths = 0.36f;
                    p.PitDepth = 320f;
                    p.Pits = 0.7f;
                    p.Pockets = 0.8f;
                    p.Round = 0.75f;
                    p.Rubble = 0.45f;
                    p.Scale = 405f;
                    p.Seal = 35f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.12f;
                    p.WaterTable = 1050f;
                    return true;
                case "Moon":   // preset lavatube
                    p.Avens = 0.2f;
                    p.BranchBend = 3;
                    p.BranchCell = 130f;
                    p.BranchCore = 0.06f;
                    p.BranchFactor = 3;
                    p.BranchGrow = 2.6f;
                    p.BranchHorizons = 0;
                    p.BranchJitter = 0.75f;
                    p.BranchLevelDrop = 1;
                    p.BranchLevels = 3;
                    p.BranchMeander = 20f;
                    p.BranchRadius = 4f;
                    p.BranchRooms = 0.35f;
                    p.BranchSpacing = 90f;
                    p.BranchTop = 80f;
                    p.BranchWall = 2.5f;
                    p.Branchwork = 1f;
                    p.Chambers = 0.25f;
                    p.DepthMetres = 60000f;
                    p.JointDepth = 1f;
                    p.Joints = 0.25f;
                    p.MaxLod = 2;
                    p.Mouths = 0.3f;
                    p.PitDepth = 120f;
                    p.Pits = 0.3f;
                    p.Pockets = 0.2f;
                    p.Regions = 0.3f;
                    p.RoomLayers = 0f;
                    p.Rough = 0.2f;
                    p.Rubble = 0.6f;
                    p.Scale = 1306f;
                    p.Seal = 40f;
                    p.SpeleothemLength = 0f;
                    p.Speleothems = 0f;
                    p.Strata = 0f;
                    p.Taper = 5000f;
                    p.WaterTable = 0f;
                    return true;
                case "Europa":
                    p.Avens = 0.5f;
                    p.Canyons = 0.85f;
                    p.Chambers = 0.4f;
                    p.JointDepth = 3f;
                    p.Joints = 1f;
                    p.Mouths = 0.2f;
                    p.Pits = 0.45f;
                    p.Pockets = 0.35f;
                    p.RoomLayers = 0.25f;
                    p.Rough = 0.6f;
                    p.Round = 0.4f;
                    p.Rubble = 0.5f;
                    p.Scale = 821f;
                    p.Seal = 70f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.15f;
                    p.Strata = 3.5f;
                    p.StrataPeriod = 10f;
                    p.WaterTable = 0f;
                    return true;
                case "Titan":
                    p.Canyons = 0.35f;
                    p.Chambers = 0.65f;
                    p.Mouths = 0.3f;
                    p.Pockets = 1.2f;
                    p.Rubble = 0.3f;
                    p.Scale = 821f;
                    p.SpeleothemLength = 4f;
                    p.Speleothems = 0.3f;
                    p.Strata = 1.8f;
                    p.WaterTable = 180f;
                    return true;
                case "Triton":
                    p.Avens = 0.5f;
                    p.Canyons = 0.85f;
                    p.Chambers = 0.4f;
                    p.JointDepth = 3f;
                    p.Joints = 1f;
                    p.Mouths = 0.2f;
                    p.Pits = 0.45f;
                    p.Pockets = 0.35f;
                    p.RoomLayers = 0.25f;
                    p.Rough = 0.6f;
                    p.Round = 0.4f;
                    p.Rubble = 0.5f;
                    p.Seal = 70f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.15f;
                    p.Strata = 3.5f;
                    p.StrataPeriod = 10f;
                    p.WaterTable = 0f;
                    return true;
                case "ProcSys_Continental":
                    return true;            // base config, no overrides
                case "ProcSys_Archipelago":
                    p.Pits = 0.7f;
                    p.Scale = 450f;
                    p.WaterTable = 220f;
                    return true;
                case "ProcSys_Highland":
                    p.Scale = 422f;
                    p.WaterTable = 480f;
                    return true;
                case "ProcSys_Tundra":
                    p.Scale = 444f;
                    p.Speleothems = 0.35f;
                    p.WaterTable = 160f;
                    return true;
                case "ProcSys_Quagi":
                    p.Pits = 0.7f;
                    p.Speleothems = 0.6f;
                    p.WaterTable = 120f;
                    return true;
                case "ProcSys_Terminator":
                    p.Scale = 430f;
                    return true;
                case "ProcSys_Spire":
                    p.Scale = 450f;
                    return true;
                case "ProcSys_Canyon":
                    p.Avens = 0.6f;
                    p.Canyons = 0.8f;
                    p.Mouths = 0.36f;
                    p.PitDepth = 320f;
                    p.Pits = 0.7f;
                    p.Pockets = 0.8f;
                    p.Round = 0.75f;
                    p.Rubble = 0.45f;
                    p.Scale = 462f;
                    p.Seal = 35f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.12f;
                    p.WaterTable = 950f;
                    return true;
                case "ProcSys_Mesa":
                    p.Avens = 0.6f;
                    p.Canyons = 0.8f;
                    p.Mouths = 0.36f;
                    p.PitDepth = 320f;
                    p.Pits = 0.7f;
                    p.Pockets = 0.8f;
                    p.Round = 0.75f;
                    p.Rubble = 0.45f;
                    p.Scale = 457f;
                    p.Seal = 35f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.12f;
                    p.WaterTable = 950f;
                    return true;
                case "ProcSys_Dunes":
                    p.Avens = 0.6f;
                    p.Canyons = 0.8f;
                    p.Mouths = 0.36f;
                    p.PitDepth = 320f;
                    p.Pits = 0.7f;
                    p.Pockets = 0.8f;
                    p.Round = 0.75f;
                    p.Rubble = 0.45f;
                    p.Seal = 35f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.05f;
                    p.WaterTable = 1100f;
                    return true;
                case "ProcSys_Shattered":
                    p.Avens = 0.6f;
                    p.Canyons = 0.9f;
                    p.JointDepth = 3f;
                    p.Joints = 1f;
                    p.Mouths = 0.36f;
                    p.PitDepth = 320f;
                    p.Pits = 0.7f;
                    p.Pockets = 0.8f;
                    p.Round = 0.75f;
                    p.Rubble = 0.45f;
                    p.Scale = 430f;
                    p.Seal = 35f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.12f;
                    p.WaterTable = 950f;
                    return true;
                case "ProcSys_Glacial":
                    p.Avens = 0.5f;
                    p.Canyons = 0.85f;
                    p.Chambers = 0.4f;
                    p.JointDepth = 3f;
                    p.Joints = 1f;
                    p.Mouths = 0.2f;
                    p.Pits = 0.45f;
                    p.Pockets = 0.35f;
                    p.RoomLayers = 0.25f;
                    p.Rough = 0.6f;
                    p.Round = 0.4f;
                    p.Rubble = 0.5f;
                    p.Scale = 664f;
                    p.Seal = 70f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.15f;
                    p.Strata = 3.5f;
                    p.StrataPeriod = 10f;
                    p.WaterTable = 0f;
                    return true;
                case "ProcSys_Fissure":
                    p.Avens = 0.5f;
                    p.Canyons = 0.95f;
                    p.Chambers = 0.4f;
                    p.JointDepth = 3f;
                    p.Joints = 1f;
                    p.Mouths = 0.2f;
                    p.Pits = 0.45f;
                    p.Pockets = 0.35f;
                    p.RoomLayers = 0.25f;
                    p.Rough = 0.6f;
                    p.Round = 0.4f;
                    p.Rubble = 0.5f;
                    p.Scale = 756f;
                    p.Seal = 70f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.15f;
                    p.Strata = 3.5f;
                    p.StrataPeriod = 10f;
                    p.WaterTable = 0f;
                    return true;
                case "ProcSys_Floe":
                    p.Avens = 0.5f;
                    p.Canyons = 0.85f;
                    p.Chambers = 0.4f;
                    p.JointDepth = 3f;
                    p.Joints = 1f;
                    p.Mouths = 0.2f;
                    p.Pits = 0.45f;
                    p.Pockets = 0.35f;
                    p.RoomLayers = 0.25f;
                    p.Rough = 0.6f;
                    p.Round = 0.4f;
                    p.Rubble = 0.5f;
                    p.Scale = 735f;
                    p.Seal = 70f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.15f;
                    p.Strata = 3.5f;
                    p.StrataPeriod = 10f;
                    p.WaterTable = 0f;
                    return true;
                case "ProcSys_Rift":
                    p.Avens = 0.5f;
                    p.Canyons = 0.95f;
                    p.Chambers = 0.4f;
                    p.JointDepth = 3f;
                    p.Joints = 1f;
                    p.Mouths = 0.2f;
                    p.Pits = 0.45f;
                    p.Pockets = 0.35f;
                    p.RoomLayers = 0.25f;
                    p.Rough = 0.6f;
                    p.Round = 0.4f;
                    p.Rubble = 0.5f;
                    p.Scale = 706f;
                    p.Seal = 70f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.15f;
                    p.Strata = 3.5f;
                    p.StrataPeriod = 10f;
                    p.WaterTable = 0f;
                    return true;
                case "ProcSys_Methane":
                    p.Canyons = 0.35f;
                    p.Chambers = 0.65f;
                    p.Mouths = 0.3f;
                    p.Pockets = 1.2f;
                    p.Rubble = 0.3f;
                    p.Scale = 473f;
                    p.SpeleothemLength = 4f;
                    p.Speleothems = 0.3f;
                    p.Strata = 1.8f;
                    p.WaterTable = 180f;
                    return true;
                case "ProcSys_Volcanic":   // preset lavatube
                    p.Avens = 0.2f;
                    p.BranchBend = 3;
                    p.BranchCell = 130f;
                    p.BranchCore = 0.06f;
                    p.BranchFactor = 3;
                    p.BranchGrow = 2.6f;
                    p.BranchHorizons = 0;
                    p.BranchJitter = 0.75f;
                    p.BranchLevelDrop = 1;
                    p.BranchLevels = 3;
                    p.BranchMeander = 20f;
                    p.BranchRadius = 4f;
                    p.BranchRooms = 0.35f;
                    p.BranchSpacing = 90f;
                    p.BranchTop = 80f;
                    p.BranchWall = 2.5f;
                    p.Branchwork = 1f;
                    p.Chambers = 0.35f;
                    p.DepthMetres = 60000f;
                    p.JointDepth = 1f;
                    p.Joints = 0.25f;
                    p.MaxLod = 2;
                    p.Mouths = 0.35f;
                    p.PitDepth = 120f;
                    p.Pits = 0.45f;
                    p.Pockets = 0.2f;
                    p.Regions = 0.3f;
                    p.RoomLayers = 0f;
                    p.Rough = 0.2f;
                    p.Rubble = 0.55f;
                    p.Scale = 657f;
                    p.Seal = 40f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.15f;
                    p.Strata = 0f;
                    p.Taper = 5000f;
                    p.WaterTable = 0f;
                    return true;
                case "ProcSys_Cinder":   // preset lavatube
                    p.Avens = 0.2f;
                    p.BranchBend = 3;
                    p.BranchCell = 130f;
                    p.BranchCore = 0.06f;
                    p.BranchFactor = 3;
                    p.BranchGrow = 2.6f;
                    p.BranchHorizons = 0;
                    p.BranchJitter = 0.75f;
                    p.BranchLevelDrop = 1;
                    p.BranchLevels = 3;
                    p.BranchMeander = 20f;
                    p.BranchRadius = 4f;
                    p.BranchRooms = 0.35f;
                    p.BranchSpacing = 90f;
                    p.BranchTop = 80f;
                    p.BranchWall = 2.5f;
                    p.Branchwork = 1f;
                    p.Chambers = 0.35f;
                    p.DepthMetres = 60000f;
                    p.JointDepth = 1f;
                    p.Joints = 0.25f;
                    p.MaxLod = 2;
                    p.Mouths = 0.35f;
                    p.PitDepth = 120f;
                    p.Pits = 0.45f;
                    p.Pockets = 0.2f;
                    p.Regions = 0.3f;
                    p.RoomLayers = 0f;
                    p.Rough = 0.2f;
                    p.Rubble = 0.55f;
                    p.Scale = 1241f;
                    p.Seal = 40f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.15f;
                    p.Strata = 0f;
                    p.Taper = 5000f;
                    p.WaterTable = 0f;
                    return true;
                case "ProcSys_Cratered":   // preset lavatube
                    p.Avens = 0.2f;
                    p.BranchBend = 3;
                    p.BranchCell = 130f;
                    p.BranchCore = 0.06f;
                    p.BranchFactor = 3;
                    p.BranchGrow = 2.6f;
                    p.BranchHorizons = 0;
                    p.BranchJitter = 0.75f;
                    p.BranchLevelDrop = 1;
                    p.BranchLevels = 3;
                    p.BranchMeander = 20f;
                    p.BranchRadius = 4f;
                    p.BranchRooms = 0.35f;
                    p.BranchSpacing = 90f;
                    p.BranchTop = 80f;
                    p.BranchWall = 2.5f;
                    p.Branchwork = 1f;
                    p.Chambers = 0.25f;
                    p.DepthMetres = 60000f;
                    p.JointDepth = 1f;
                    p.Joints = 0.25f;
                    p.MaxLod = 2;
                    p.Mouths = 0.3f;
                    p.PitDepth = 120f;
                    p.Pits = 0.3f;
                    p.Pockets = 0.2f;
                    p.Regions = 0.3f;
                    p.RoomLayers = 0f;
                    p.Rough = 0.2f;
                    p.Rubble = 0.6f;
                    p.Scale = 1306f;
                    p.Seal = 40f;
                    p.SpeleothemLength = 0f;
                    p.Speleothems = 0f;
                    p.Strata = 0f;
                    p.Taper = 5000f;
                    p.WaterTable = 0f;
                    return true;
                case "ProcSys_Basin":   // preset lavatube
                    p.Avens = 0.2f;
                    p.BranchBend = 3;
                    p.BranchCell = 130f;
                    p.BranchCore = 0.06f;
                    p.BranchFactor = 3;
                    p.BranchGrow = 2.6f;
                    p.BranchHorizons = 0;
                    p.BranchJitter = 0.75f;
                    p.BranchLevelDrop = 1;
                    p.BranchLevels = 3;
                    p.BranchMeander = 20f;
                    p.BranchRadius = 4f;
                    p.BranchRooms = 0.35f;
                    p.BranchSpacing = 90f;
                    p.BranchTop = 80f;
                    p.BranchWall = 2.5f;
                    p.Branchwork = 1f;
                    p.Chambers = 0.25f;
                    p.DepthMetres = 60000f;
                    p.JointDepth = 1f;
                    p.Joints = 0.25f;
                    p.MaxLod = 2;
                    p.Mouths = 0.3f;
                    p.PitDepth = 120f;
                    p.Pits = 0.3f;
                    p.Pockets = 0.2f;
                    p.Regions = 0.3f;
                    p.RoomLayers = 0f;
                    p.Rough = 0.2f;
                    p.Rubble = 0.6f;
                    p.Scale = 1384f;
                    p.Seal = 40f;
                    p.SpeleothemLength = 0f;
                    p.Speleothems = 0f;
                    p.Strata = 0f;
                    p.Taper = 5000f;
                    p.WaterTable = 0f;
                    return true;
                case "ProcSys_Seam":   // preset lavatube
                    p.Avens = 0.2f;
                    p.BranchBend = 3;
                    p.BranchCell = 130f;
                    p.BranchCore = 0.06f;
                    p.BranchFactor = 3;
                    p.BranchGrow = 2.6f;
                    p.BranchHorizons = 0;
                    p.BranchJitter = 0.75f;
                    p.BranchLevelDrop = 1;
                    p.BranchLevels = 3;
                    p.BranchMeander = 20f;
                    p.BranchRadius = 4f;
                    p.BranchRooms = 0.35f;
                    p.BranchSpacing = 90f;
                    p.BranchTop = 80f;
                    p.BranchWall = 2.5f;
                    p.Branchwork = 1f;
                    p.Chambers = 0.25f;
                    p.DepthMetres = 60000f;
                    p.JointDepth = 1f;
                    p.Joints = 0.25f;
                    p.MaxLod = 2;
                    p.Mouths = 0.3f;
                    p.PitDepth = 120f;
                    p.Pits = 0.3f;
                    p.Pockets = 0.2f;
                    p.Regions = 0.3f;
                    p.RoomLayers = 0f;
                    p.Rough = 0.2f;
                    p.Rubble = 0.6f;
                    p.Scale = 1331f;
                    p.Seal = 40f;
                    p.SpeleothemLength = 0f;
                    p.Speleothems = 0f;
                    p.Strata = 0f;
                    p.Taper = 5000f;
                    p.WaterTable = 0f;
                    return true;
                case "@EarthLike":
                    return true;            // base config, no overrides
                case "@Alien":
                    p.Scale = 430f;
                    return true;
                case "@Mars":
                    p.Avens = 0.6f;
                    p.Canyons = 0.8f;
                    p.Mouths = 0.36f;
                    p.PitDepth = 320f;
                    p.Pits = 0.7f;
                    p.Pockets = 0.8f;
                    p.Round = 0.75f;
                    p.Rubble = 0.45f;
                    p.Scale = 450f;
                    p.Seal = 35f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.12f;
                    p.WaterTable = 950f;
                    return true;
                case "@Pertam":
                    p.Avens = 0.6f;
                    p.Canyons = 0.8f;
                    p.Mouths = 0.36f;
                    p.PitDepth = 320f;
                    p.Pits = 0.7f;
                    p.Pockets = 0.8f;
                    p.Round = 0.75f;
                    p.Rubble = 0.45f;
                    p.Scale = 430f;
                    p.Seal = 35f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.12f;
                    p.WaterTable = 950f;
                    return true;
                case "@Triton":
                    p.Avens = 0.5f;
                    p.Canyons = 0.85f;
                    p.Chambers = 0.4f;
                    p.JointDepth = 3f;
                    p.Joints = 1f;
                    p.Mouths = 0.2f;
                    p.Pits = 0.45f;
                    p.Pockets = 0.35f;
                    p.RoomLayers = 0.25f;
                    p.Rough = 0.6f;
                    p.Round = 0.4f;
                    p.Rubble = 0.5f;
                    p.Scale = 462f;
                    p.Seal = 70f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.15f;
                    p.Strata = 3.5f;
                    p.StrataPeriod = 10f;
                    p.WaterTable = 0f;
                    return true;
                case "@Europa":
                    p.Avens = 0.5f;
                    p.Canyons = 0.85f;
                    p.Chambers = 0.4f;
                    p.JointDepth = 3f;
                    p.Joints = 1f;
                    p.Mouths = 0.2f;
                    p.Pits = 0.45f;
                    p.Pockets = 0.35f;
                    p.RoomLayers = 0.25f;
                    p.Rough = 0.6f;
                    p.Round = 0.4f;
                    p.Rubble = 0.5f;
                    p.Scale = 630f;
                    p.Seal = 70f;
                    p.SpeleothemLength = 3f;
                    p.Speleothems = 0.15f;
                    p.Strata = 3.5f;
                    p.StrataPeriod = 10f;
                    p.WaterTable = 0f;
                    return true;
                case "@Titan":
                    p.Canyons = 0.35f;
                    p.Chambers = 0.65f;
                    p.Mouths = 0.3f;
                    p.Pockets = 1.2f;
                    p.Rubble = 0.3f;
                    p.Scale = 554f;
                    p.SpeleothemLength = 4f;
                    p.Speleothems = 0.3f;
                    p.Strata = 1.8f;
                    p.WaterTable = 180f;
                    return true;
                case "@Moon":   // preset lavatube
                    p.Avens = 0.2f;
                    p.BranchBend = 3;
                    p.BranchCell = 130f;
                    p.BranchCore = 0.06f;
                    p.BranchFactor = 3;
                    p.BranchGrow = 2.6f;
                    p.BranchHorizons = 0;
                    p.BranchJitter = 0.75f;
                    p.BranchLevelDrop = 1;
                    p.BranchLevels = 3;
                    p.BranchMeander = 20f;
                    p.BranchRadius = 4f;
                    p.BranchRooms = 0.35f;
                    p.BranchSpacing = 90f;
                    p.BranchTop = 80f;
                    p.BranchWall = 2.5f;
                    p.Branchwork = 1f;
                    p.Chambers = 0.25f;
                    p.DepthMetres = 60000f;
                    p.JointDepth = 1f;
                    p.Joints = 0.25f;
                    p.MaxLod = 2;
                    p.Mouths = 0.3f;
                    p.PitDepth = 120f;
                    p.Pits = 0.3f;
                    p.Pockets = 0.2f;
                    p.Regions = 0.3f;
                    p.RoomLayers = 0f;
                    p.Rough = 0.2f;
                    p.Rubble = 0.6f;
                    p.Scale = 1057f;
                    p.Seal = 40f;
                    p.SpeleothemLength = 0f;
                    p.Speleothems = 0f;
                    p.Strata = 0f;
                    p.Taper = 5000f;
                    p.WaterTable = 0f;
                    return true;
                case "RealStar":   // caves OFF -- see CavesEnabledFor
                    return true;            // base config, no overrides
            }
            return false;
        }

        public static CaveParams Tuned()
        {
            var p = new CaveParams();
            Apply(p);
            return p;
        }

        public static CaveParams TunedFor(string generator)
        {
            var p = new CaveParams();
            ApplyFor(p, generator);
            return p;
        }
    }
}
