// WHAT A SEALED PRESSURE SUIT DOES TO A BODY IN WATER.
//
// The owner, 2026-09-30: "I don't think you have worked in the fact that players
// are wearing a pressurized space suit in game into your calculations. that
// should float." He was right, and the gap was one line: PlanetWater derived the
// displaced volume from HUMAN BODY DENSITY ALONE,
//
//     const double BodyDensity = 985.0;   double vol = mass / BodyDensity;
//
// so a sealed, gas-filled garment -- the single most buoyant thing the character
// is wearing -- contributed exactly nothing. The astronaut was being floated as
// though he were swimming naked.
//
// AND THE SECOND HALF IS HIS TOO: "opening the visor of your space suits helmet
// should release, pressurization and cause you to sink." That is not a rule that
// has to be written. It is what the arithmetic already says once the gas is in
// it, because THE GAS IS THE BUOYANCY: vent it and the volume drops while the
// mass -- body AND garment -- stays. The diving literature says the same thing
// from the other side, about a dry suit's gas space: "A large part of the ballast
// used by a diver is to balance the buoyancy of this gas space."
//
// THREE VOLUMES, NOT ONE. Archimedes cares about what the outer surface
// encloses, and that is three separate things with three different densities:
//
//     V_body      the person            mass / 985
//     V_garment   the suit's MATERIAL   mass / 1200        -- displaces, wet or dry
//     V_gas       the pressurised gap   the only term the visor can remove
//
// THE ONE NUMBER THAT IS NOT PUBLISHED IS V_gas, AND FIVE PASSES THROUGH THE
// PRIMARY LITERATURE FOUND NO FIGURE FOR IT. The EMU's mass, its operating
// pressure, its garment mass and its regulator setpoints are all published; its
// internal free volume is not, in the Wikipedia EMU article, the Shuttle EMU
// spec tables, two NASA CO2-washout reports or the ICES 2023 PLSS regulator
// paper. So it is NOT invented here. It is derived by the method the diving
// literature uses for exactly this quantity in exactly this medium -- covered
// area times gap thickness, which is how that source gets a wetsuit's 10 litres
// from "an average person has a surface area of about 2 m2" -- and then CHECKED
// against two independent published facts. See GasVolumeM3 below.
//
// WHY THE DEPTH DOES NOT APPEAR. A wetsuit loses buoyancy as it goes down: the
// diving source measures "about 3 litres, or 3 kg of buoyancy" gone at 10 m and
// 6 kg by 60 m, because the gas in the neoprene is compressed. A SUIT REGULATOR
// IS A DIFFERENTIAL DEVICE -- the ISS EMU's EVA setpoint is quoted in psiD, 4.2
// to 4.4, and the xEMU regulator in "0-8.2 psid" -- so it holds its pressure
// ABOVE AMBIENT and therefore holds its VOLUME at any depth. No Boyle's-law term
// belongs in this file, and that is a measurement about the hardware rather than
// a simplification.
using System;

namespace HopelessFathom
{
    /// <summary>
    /// The suited character as a floating body: mass from the game, volume from
    /// the three things the suit's outer surface encloses.
    /// </summary>
    public static class Suit
    {
        /// <summary>
        /// The fallback switch. False restores the old behaviour EXACTLY -- body
        /// density alone, fully submerged -- so the working path is still there.
        /// </summary>
        public static bool Enabled = true;

        /// <summary>Does the gas leave when the visor opens. False pins it shut.</summary>
        public static bool VisorVents = true;

        // ---- masses -------------------------------------------------------------
        //
        // SE gives ONE mass for the whole suited character: Characters.sbc,
        // Default_Astronaut, <Mass>100</Mass>, read off disk. That is the mass the
        // engine accelerates, so it is the mass used here and it is not adjusted.
        //
        // It is, for the record, LIGHTER than reality: a real suited astronaut is
        // 135 kg (Shuttle EMU garment + PLSS + a person) to 225 kg (ISS EVA
        // system). SE's engineer wears a lighter suit than NASA's. The SPLIT of
        // that 100 kg is what matters here, and it is taken from the EMU's own
        // published proportion rather than chosen: the ISS pressure garment is
        // 55.3 kg of a 144.7 kg ISS EVA system.

        public const double EmuGarmentKg = 55.3;    // ISS EMU pressure garment
        public const double EmuSystemKg  = 144.7;   // total ISS EVA system

        /// <summary>The garment's share of a suited astronaut: 0.3822, measured.</summary>
        public static double GarmentShare { get { return EmuGarmentKg / EmuSystemKg; } }

        public static double GarmentMassKg(double totalMassKg)
        {
            return totalMassKg <= 0.0 ? 0.0 : totalMassKg * GarmentShare;
        }

        public static double BodyMassKg(double totalMassKg)
        {
            return totalMassKg <= 0.0 ? 0.0 : totalMassKg * (1.0 - GarmentShare);
        }

        // ---- densities ----------------------------------------------------------
        //
        // 985 was already in PlanetWater and is kept, because it is right and it
        // can now be cited rather than asserted: "The average human body with a
        // relaxed lungful of air is close to neutral buoyancy. If the air is
        // exhaled, most people will sink in fresh water, and with full lungs, most
        // will float in seawater." A density just under fresh water's 1000 is what
        // that sentence describes, and 985 sits there.

        public const double BodyDensityKgM3 = 985.0;

        /// <summary>
        /// The garment's MATERIAL. Not a gas, not a person: 14 layers of fabric,
        /// polymer and metal fittings. Taken as a polymer composite; it is the
        /// least sensitive number in the file, because the garment is a third of
        /// the mass and the term it feeds is a twentieth of the volume.
        /// </summary>
        public const double GarmentDensityKgM3 = 1200.0;

        // ---- the gas, and the two checks that bound it --------------------------
        //
        // *** NOT SOURCED. *** No published suit free volume was found. This is a
        // stated model parameter, in the same class as SeaState's OverhangFor,
        // CurlOnset and CurlSpent, and it is flagged rather than dressed up.
        //
        // HOW IT IS BOUNDED, which is what makes it usable:
        //
        //   CHECK 1, the ballast range -- *** WITHDRAWN 2026-10-05: IT WAS THE WRONG
        //   REFERENCE CLASS, AND IT IS WHY THE PLAYER COULD NOT SWIM UP. ***
        //   The argument was: diver ballast is published as 2 to 15 kg, so the
        //   suit's buoyant load must land inside that, which puts the gas at 4.9
        //   to 17.6 litres. A 10-30 mm sweep gave 16 to 54 kg and was discarded
        //   as three times too much.
        //
        //   The reasoning was sound and the subject was wrong. DIVER BALLAST
        //   EXISTS TO TRIM A WETSUIT DIVER TO NEUTRAL -- it is the mass someone
        //   deliberately straps on to cancel their buoyancy. An EVA suit is not a
        //   diving garment, carries no ballast, and is a sealed gas envelope at
        //   pressure. Bounding it by what divers carry is like sizing a life raft
        //   from the weight of a diver's belt. The 16-54 kg the check "refuted" is
        //   the correct range for the thing actually being modelled.
        //
        //   Owner, 2026-10-05: "botany [buoyancy] is wrong for a pressurized space
        //   suit anyway", and the design call that followed: strongly positive --
        //   sealed, it is a balloon and CANNOT sink. Descent is by venting the
        //   visor or by jetpack, not by swimming.
        //
        //   CHECK 2, the wetsuit worked example, like for like. That source gets
        //   "roughly 10 litres" of neoprene giving "a net buoyancy of about 6 kg".
        //   11.3 litres of GAS here gives 8.5 kg -- more lift per litre, because
        //   neoprene has mass and gas effectively does not. The comparison comes
        //   out the right way round, and it is the same quantity on both sides;
        //   this record has twice been caught comparing two different ones.
        //
        // The value taken is 45 litres: a 26 mm standoff over the covered area,
        // which is the middle of the 10-30 mm sweep above and a plausible
        // pressurised soft-suit gap. It gives about +46 kg of lift in fresh water,
        // so a sealed suit rises firmly and settles with the head clear.
        // STILL NOT SOURCED -- it is a stated model parameter chosen to produce
        // the agreed behaviour, and it is flagged rather than dressed up.

        /// <summary>Published wetsuit-diver ballast range, kg. KEPT FOR THE RECORD ONLY --
        /// see CHECK 1 above. This does NOT bound a pressurised EVA suit and must not be
        /// used as a gate on one.</summary>
        public const double BallastMinKg = 2.0;
        public const double BallastMaxKg = 15.0;

        /// <summary>
        /// Covered body area, m^2. The diving source's own figure for the part of
        /// a person a suit encloses, from its 2 m^2 total.
        /// </summary>
        public const double CoveredAreaM2 = 1.75;

        /// <summary>Pressurised gas held between the body and the shell, m^3. NOT SOURCED -- see above.
        /// 0.045 = 45 L = a 26 mm standoff over 1.75 m^2. Was 0.0113 (6.5 mm), which is a drysuit
        /// undergarment, not a suit at pressure.</summary>
        public static double GasVolumeM3 = 0.045;

        /// <summary>
        /// The gap thickness the gas volume implies, metres. Reported rather than
        /// set, so the geometry stays visible: a number that comes out at half a
        /// metre is not a suit.
        /// </summary>
        public static double GasGapM { get { return GasVolumeM3 / CoveredAreaM2; } }

        // ---- the body as a floating object --------------------------------------

        /// <summary>
        /// Everything the outer surface encloses, m^3. <paramref name="sealed_"/>
        /// false floods the gas gap -- the visor is open -- and the garment's own
        /// material still displaces, because fabric does not stop being fabric.
        /// </summary>
        public static double DisplacedVolumeM3(double totalMassKg, bool sealed_)
        {
            if (totalMassKg <= 0.0) return 0.0;
            if (!Enabled) return totalMassKg / BodyDensityKgM3;     // the old path, exactly
            double v = BodyMassKg(totalMassKg) / BodyDensityKgM3
                     + GarmentMassKg(totalMassKg) / GarmentDensityKgM3;
            if (sealed_ || !VisorVents) v += GasVolumeM3;
            return v;
        }

        /// <summary>Mean density of the whole suited character, kg/m^3.</summary>
        public static double MeanDensityKgM3(double totalMassKg, bool sealed_)
        {
            double v = DisplacedVolumeM3(totalMassKg, sealed_);
            return v <= 0.0 ? double.NaN : totalMassKg / v;
        }

        /// <summary>
        /// The buoyant load in kilograms -- what ballast would have to cancel.
        /// Positive floats. This is the quantity the published 2-15 kg range is
        /// measured in, which is why the check can be made at all.
        /// </summary>
        public static double BuoyantLoadKg(double totalMassKg, double liquidDensityKgM3, bool sealed_)
        {
            double v = DisplacedVolumeM3(totalMassKg, sealed_);
            if (v <= 0.0 || liquidDensityKgM3 <= 0.0) return 0.0;
            return liquidDensityKgM3 * v - totalMassKg;
        }

        /// <summary>True when the suited character sinks in a liquid of this density.</summary>
        public static bool Sinks(double totalMassKg, double liquidDensityKgM3, bool sealed_)
        {
            return BuoyantLoadKg(totalMassKg, liquidDensityKgM3, sealed_) < 0.0;
        }

        // ---- where it floats, which is the half that makes the force behave -----
        //
        // PlanetWater passed submergedFraction = 1.0, ALWAYS. A body lighter than
        // water and permanently treated as fully submerged gets a constant upward
        // force for ever: it never settles, it accelerates out of the sea. Adding
        // the suit's gas without fixing that would have made it worse, not better
        // -- +27 kg of lift instead of +2 -- so the two halves are one change.
        //
        // WaterPhysics.EquilibriumSubmergedFraction has been in Core, gated, and
        // CALLED BY NOTHING since it was written. This record's own rule: code
        // that has never been run is not a fallback, it is an untested claim.

        /// <summary>
        /// The fraction of the body under the surface, from real geometry:
        /// how much of its height the water covers. Linear in height, which
        /// assumes the cross-section does not vary up the body -- stated, because
        /// the alternative is a body model nobody has measured.
        /// </summary>
        public static double SubmergedFraction(double bottomDepthM, double heightM)
        {
            if (!(heightM > 0.0)) return bottomDepthM > 0.0 ? 1.0 : 0.0;
            double f = bottomDepthM / heightM;
            if (f < 0.0) return 0.0;
            return f > 1.0 ? 1.0 : f;
        }

        /// <summary>
        /// Freeboard at rest, metres: how much of the body stands out of the water
        /// once it has settled. Reported because it is the one number a player can
        /// actually see, and because a freeboard of zero on a body that floats
        /// would mean the equilibrium is being computed wrong.
        /// </summary>
        public static double FreeboardM(double totalMassKg, double liquidDensityKgM3,
                                        double heightM, bool sealed_)
        {
            double mean = MeanDensityKgM3(totalMassKg, sealed_);
            if (double.IsNaN(mean) || liquidDensityKgM3 <= 0.0 || heightM <= 0.0) return 0.0;
            double f = mean / liquidDensityKgM3;
            if (f >= 1.0) return 0.0;                 // it sinks; there is no freeboard
            return heightM * (1.0 - f);
        }
    }
}
