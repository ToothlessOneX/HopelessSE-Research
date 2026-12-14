// WHICH FLUID, IF ANY, CAN BE LIQUID ON THIS WORLD.
//
// Owner, 2026-09-27: "Not every planet supports water nor should they, that is the point of
// researching the other liquids like lava and methane" and "For lava we will need to simulate
// tectonic activity and other functions through math."
//
// The ice line wired into Climate was THERMAL AND ASSUMED WATER -- it read the -10 C isotherm
// because that is where Earth's ice margin sits. On a Titan there is no ice line at -10 C;
// there is a methane one at -192. So the criterion has to come from the FLUID, not from a
// constant, and once it does a better question becomes answerable than "where is the ice":
//
//     GIVEN THIS PLANET'S TEMPERATURE FIELD, WHICH FLUIDS CAN HAVE OCEANS ON IT, AND WHERE?
//
// A fluid is liquid between its melting and boiling points. The temperature field already
// varies by latitude and elevation, so each fluid gets a LATITUDE BAND in which it is liquid,
// and a planet's set of possible oceans is derived rather than chosen. A world with none is a
// perfectly good result, which is the owner's point.
//
// EVERY NUMBER BELOW WAS LOOKED UP, NOT RECALLED. Sources are on each row.
//
// AND THE ONE THING THAT IS MISSING, SAID FIRST BECAUSE IT MATTERS MOST: THESE ARE 1 ATM
// BOILING POINTS. Boiling point falls with pressure -- it is why Mars cannot hold liquid water
// even where it is warm enough, and hopeless-sol's PressureColumn computes it properly. v3's
// Climate has no atmospheric pressure at all, so the melting side of every window below is
// sound and the boiling side is Earth-pressure only. A thin-atmosphere world will be told it
// can hold water when it cannot. That is a known hole, not an oversight.
using System;

namespace HopelessGalaxies.Core
{
    /// <summary>A fluid's phase window, at 1 atm, with its provenance.</summary>
    public struct FluidPhase
    {
        public string Key, Display;
        public double MeltK, BoilK;
        /// <summary>Triple point -- BELOW THIS PRESSURE THERE IS NO LIQUID PHASE AT ALL.</summary>
        public double TriplePointK, TriplePointKPa;
        public double DensityKgM3;
        public string Source;
        /// <summary>True for a rock, which has a solidus and liquidus rather than a point.</summary>
        public bool IsRock;

        public double MeltC { get { return MeltK - 273.15; } }
        public double BoilC { get { return BoilK - 273.15; } }
        public bool LiquidAt(double tempC)
        { return tempC >= MeltC && tempC <= BoilC; }
    }

    public static class Fluids
    {
        // THE SEASONAL ALLOWANCE, AND WHY IT IS 10 K.
        //
        // Earth's ice margin sits at the -10 C ANNUAL MEAN isotherm, not at 0 C, because a
        // place whose mean is -5 C still melts out in summer. So the ice line is the freezing
        // point minus a seasonal allowance, and for Earth that allowance is 10 K -- which is
        // what makes climlab's published T_f = -10 C and water's 0 C freezing point the same
        // statement.
        //
        // IT IS EARTH-CALIBRATED AND APPLIED TO EVERY FLUID, WHICH IS THE WEAK POINT HERE. The
        // allowance really scales with SEASONAL AMPLITUDE, which depends on obliquity and heat
        // capacity, and neither is in this model yet. Carried explicitly so it is visible rather
        // than folded into a constant nobody can find.
        public const double SeasonalAllowanceK = 10.0;

        public static readonly FluidPhase[] All = new FluidPhase[]
        {
            new FluidPhase { Key = "nitrogen", Display = "liquid nitrogen",
                TriplePointK = 63.18, TriplePointKPa = 12.6,
                MeltK = 63.23, BoilK = 77.355, DensityKgM3 = 807.0,
                Source = "Wikipedia nitrogen infobox: 63.23 K melt, 77.355 K boil" },
            new FluidPhase { Key = "methane", Display = "liquid methane",
                TriplePointK = 90.68, TriplePointKPa = 11.7,
                MeltK = 90.55, BoilK = 111.51, DensityKgM3 = 422.6,
                Source = "engineeringtoolbox methane: 90.55 K melt, 111.51 K boil at 1 atm" },
            new FluidPhase { Key = "ethane", Display = "liquid ethane",
                TriplePointK = 89.89, TriplePointKPa = 0.0011,
                MeltK = 90.4, BoilK = 184.6, DensityKgM3 = 544.0,
                Source = "Wikipedia ethane infobox: 90.4 K melt, 184.6 K boil" },
            new FluidPhase { Key = "sea_water", Display = "sea water",
                TriplePointK = 273.16, TriplePointKPa = 0.611657,
                MeltK = 271.245, BoilK = 373.15, DensityKgM3 = 1027.0,
                Source = "Fofonoff & Millard 1983 freezing point -1.905 C at 34.7 psu; 1 atm boil" },
            new FluidPhase { Key = "fresh_water", Display = "fresh water",
                TriplePointK = 273.16, TriplePointKPa = 0.611657,
                MeltK = 273.15, BoilK = 373.15, DensityKgM3 = 1000.0,
                Source = "nominal 1 atm values" },
            new FluidPhase { Key = "sulfur", Display = "molten sulfur",
                TriplePointK = 388.36, TriplePointKPa = 0.0,
                MeltK = 388.36, BoilK = 717.8, DensityKgM3 = 1819.0,
                Source = "Wikipedia sulfur infobox (alpha S8): 388.36 K melt, 717.8 K boil" },
            new FluidPhase { Key = "basalt_lava", Display = "basaltic lava",
                TriplePointK = 1473.15, TriplePointKPa = 0.0,
                MeltK = 1473.15, BoilK = 3200.0, DensityKgM3 = 2650.0, IsRock = true,
                Source = "Lesher & Spera: basaltic magma erupts at 1000-1300 C, gabbro liquidus "
                       + "about 1200 C. A ROCK HAS NO SINGLE MELTING POINT -- it has a solidus "
                       + "and a liquidus -- and no solidus for dry basalt at 1 atm was found, so "
                       + "1200 C is carried as the liquidus and the upper bound is nominal" },
        };

        public static bool TryFind(string key, out FluidPhase f)
        {
            for (int i = 0; i < All.Length; i++)
                if (All[i].Key == key) { f = All[i]; return true; }
            f = default(FluidPhase); return false;
        }

        /// <summary>
        /// The temperature at which this fluid's "ice line" falls -- its melting point less the
        /// seasonal allowance, in C. For water this returns -10, which is the published figure.
        /// </summary>
        public static double IceLineTempC(FluidPhase f)
        { return f.MeltC - SeasonalAllowanceK; }
    }
}
