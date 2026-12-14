using System;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** A CAVE'S FLOOR IS DECIDED BY HOW THE CAVE WAS MADE. ***
    ///
    /// Owner, 2026-10-11: *"caves form differently in different settings and we need to start
    /// taking that into account. I intend for this feature to work on all of the planets
    /// eventualy and they have different environments and geology that a single tune would
    /// not cover."*
    ///
    /// He is right, and I had just made exactly that mistake: `FloorRelief`, `FloorSediment`
    /// and `FloorClutter` went in as single global defaults on `CaveParams` -- one tune for
    /// about thirty generators, from EarthLike to Europa.
    ///
    /// The per-planet machinery already exists (`LiveConfig.ApplyFor` switches on the
    /// generator). What was missing is that the floor is not an arbitrary per-planet number:
    /// it follows from SPELEOGENESIS, and there are only a few ways a cave gets made. Giving
    /// each generator its own three numbers would be thirty chances to be inconsistent;
    /// naming the process once and deriving the numbers is one chance to be wrong and one
    /// place to fix it.
    ///
    /// *** THE FAMILIES, AND WHAT EACH ONE'S FLOOR ACTUALLY IS. ***
    ///
    ///   KARST -- limestone dissolved by water. The classic cave. Floors are sediment banks,
    ///       breakdown piles and flowstone, with bare rock between. Speleothems everywhere,
    ///       because dissolved carbonate is what builds them. Moderate sediment, clutter in
    ///       clumps. This is what EarthLike has been tuned as, and it is the only family the
    ///       existing numbers were ever chosen for.
    ///
    ///   LAVATUBE -- a crust over a drained lava river. **The floor is frozen lava and it is
    ///       SMOOTH BY ORIGIN** -- ropy pahoehoe, not rubble. The clutter that exists is
    ///       ceiling collapse, which lands in distinct piles rather than an even scatter.
    ///       There is no carbonate, so there is NO DRIPSTONE: lava stalactites are a
    ///       different, much smaller thing. Smooth and drivable here is not a concession to
    ///       gameplay, it is what the rock does.
    ///
    ///   ICE -- glacier and sub-ice meltwater. Scalloped, polished, continuous. Nothing
    ///       accumulates and nothing precipitates: no breakdown field, no speleothems. The
    ///       smoothest floors of the lot.
    ///
    ///   AEOLIAN -- wind and water in sandstone. The photograph he sent of a sand-floored
    ///       sandstone passage is this family exactly: deep, level, rippled sand wall to
    ///       wall, arched roof, no formations at all. Maximum sediment, minimum clutter.
    ///
    ///   CRYO -- methane and nitrogen ices at very low temperature. Treated as ICE until
    ///       there is something real to base it on. Named rather than folded in, so the
    ///       guess is visible instead of hidden inside another family's numbers.
    ///
    /// *** WHAT THIS DOES NOT DO. ***
    /// It sets the three FLOOR knobs only. Every number the owner tuned -- `Branchwork`,
    /// `Chambers`, `Strata`, `Joints`, `Pockets`, `Scale`, and the rest -- is untouched, and
    /// `LiveConfig`'s own per-generator rules still run and still win, because this is
    /// applied BEFORE them. A planet that wants to disagree can simply say so.
    /// </summary>
    public static class CaveGenesis
    {
        /// *** NO `Cryo`. ***
        /// I had a methane-ice family for Titan. The game's Titan is MarsRocks and MarsSoil,
        /// so the family ended up with ZERO members -- and a family with no members is dead
        /// code that makes the classifier look broader than it is. Removed rather than kept
        /// "for later": if a methane world ever appears, it can come back with a planet
        /// attached to it.
        public enum Kind { Karst, LavaTube, Ice, Aeolian }

        /// <summary>
        /// Which process made this planet's caves. Matched on the generator name, because
        /// that is the only identity available here, and defaulting to KARST because that is
        /// what every existing number was tuned against -- an unknown planet therefore
        /// behaves exactly as it does today rather than silently getting a new look.
        /// </summary>
        public static Kind For(string generator)
        {
            if (string.IsNullOrEmpty(generator)) return Kind.Karst;
            string g = generator.StartsWith("@") ? generator.Substring(1) : generator;

            // *** THE BASE GAME SET, AND ONLY IT. ***
            // Owner, 2026-10-11: *"those presets were made for v2 and not for the base game
            // planets so they will never be used in the solar system game type we are
            // building on"*, then *"we are using the base game not v3!!!"*.
            //
            // My first cut matched `ProcSys_Dunes`, `ProcSys_Volcanic` and eighteen more.
            // Those are ProcSys v2 generators and they will never be instantiated here, so
            // every one of those branches was dead code that made this look like it covered
            // more ground than it does. Worse, v3's generators are NUMERIC HASHES
            // (`ProcSys3_1008050509`), so name matching could never have worked there
            // either -- a fact I only found by going and looking, after being told.
            //
            // The base game ships eight cave-bearing generators and they are exactly the
            // eight `LiveConfig` already has rules for. That is the whole domain.
            // *** MEASURED FROM PlanetGeneratorDefinitions.sbc, NOT ASSUMED. ***
            // Owner: *"you never mentioned the alien planet"* -- and he was right that I had
            // lumped it in with EarthLike for convenience rather than reasoning. Going and
            // reading the game's own definitions to answer that one question caught TWO
            // live errors in the classifications I had already shipped.
            //
            //   gen        atmosphere          surface materials                   -> family
            //   EarthLike  breathable O2 0.9   Grass, Snow, Sand_02, Soil          -> Karst
            //   Alien      breathable O2 0.1   alien grasses, Snow, Sand, Soil     -> Karst
            //   Europa     NOT breathable      Ice, Ice_02 -- nothing else         -> Ice
            //   Moon       NO ATMOSPHERE       MoonRocks, MoonSoil                 -> LavaTube
            //   Mars       NOT breathable      MarsRocks, MarsSoil                 -> Aeolian
            //   Pertam     breathable O2 0.8   CrackedSoil, DustyRocks, PertamSand -> Aeolian
            //   Triton     breathable O2 0.8   IDENTICAL SET TO PERTAM             -> Aeolian
            //   Titan      NOT breathable      IDENTICAL SET TO MARS               -> Aeolian
            //
            // ALIEN IS KARST, and now for a reason: it has snow, soil and four grasses under
            // a breathable atmosphere. That is a water cycle, and a water cycle on soluble
            // rock is what makes a dissolution cave. It is a different world from EarthLike
            // -- oxygen 0.1 against 0.9 -- but not a different CAVE.
            //
            // TRITON WAS WRONG. I had it as Ice on the strength of the name. Space Engineers'
            // Triton is breathable, grassed, and carries the exact same material set as
            // Pertam -- there is not one ice material on it. Dusty desert, not ice moon.
            //
            // TITAN WAS WRONG. I had it as Cryo, reasoning from the real Titan's methane.
            // The game's Titan is MarsRocks and MarsSoil -- it IS Mars, with a different
            // name and an unbreathable atmosphere.
            //
            // Both of those are the same mistake: I classified a planet from what its NAME
            // means in the solar system instead of from what the game actually builds. The
            // governing spec's warning applies exactly -- EarthLike is not Earth, and
            // Triton is not Triton.
            switch (g)
            {
                case "Moon":      return Kind.LavaTube;  // the only airless one
                case "Europa":    return Kind.Ice;       // the only one made of ice
                case "Mars":      return Kind.Aeolian;
                case "Pertam":    return Kind.Aeolian;
                case "Triton":    return Kind.Aeolian;   // measured: Pertam's materials
                case "Titan":     return Kind.Aeolian;   // measured: Mars's materials
                case "EarthLike": return Kind.Karst;
                case "Alien":     return Kind.Karst;     // water cycle -> dissolution
            }

            // Anything unrecognised -- including a modded planet -- gets KARST, which is what
            // every existing number was tuned against. An unknown planet therefore behaves
            // exactly as it does today instead of silently acquiring a new look.
            return Kind.Karst;
        }

        /// <summary>Set the floor knobs from the process. Called BEFORE `LiveConfig`'s
        /// per-generator rules, so any of them can still override a value here.</summary>
        public static void Apply(CaveParams p, Kind k)
        {
            if (p == null) return;
            switch (k)
            {
                case Kind.LavaTube:
                    // Frozen lava river: smooth by origin, clutter only where the roof fell.
                    p.FloorRelief = 0.20f;
                    p.FloorSediment = 3.0f;
                    p.FloorClutter = 0.40f;
                    p.SpeleothemFloor = 0.0f;      // no carbonate, no dripstone
                    break;

                case Kind.Ice:
                    // Polished and scalloped. Nothing settles, nothing precipitates.
                    p.FloorRelief = 0.15f;
                    p.FloorSediment = 3.5f;
                    p.FloorClutter = 0.15f;
                    p.SpeleothemFloor = 0.0f;
                    break;

                case Kind.Aeolian:
                    // The sandstone photograph: deep level sand, wall to wall, no formations.
                    p.FloorRelief = 0.12f;
                    p.FloorSediment = 4.0f;
                    p.FloorClutter = 0.20f;
                    p.SpeleothemFloor = 0.0f;
                    break;

                default:
                    // KARST. Sediment banks and breakdown between bare rock, speleothems kept
                    // at full strength -- his reference photographs are full of them and he
                    // asked only that they be sparser underfoot, not smaller.
                    p.FloorRelief = 0.30f;
                    p.FloorSediment = 2.5f;
                    p.FloorClutter = 0.45f;
                    p.SpeleothemFloor = 1.0f;
                    break;
            }
        }

        public static string Describe(string generator)
        {
            Kind k = For(generator);
            return "genesis: " + k + " for '" + (generator ?? "(none)") + "'";
        }
    }
}
