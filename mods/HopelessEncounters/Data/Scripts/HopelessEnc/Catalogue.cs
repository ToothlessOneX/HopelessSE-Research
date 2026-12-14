using System;
using System.Collections.Generic;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Catalogue - every tradeable thing in the base game, and what it
    //  is worth.
    //
    //  PURE. Generated from the game's own definition files rather than
    //  authored by hand, because 89 hand-written prices are 89 chances to
    //  make the economy incoherent. The derivation:
    //
    //    Ore prices come from MinimalPricePerUnit in PhysicalItems.sbc.
    //    Ingots come from the refinery blueprint yields - the value of the
    //      ore consumed, split across what comes out.
    //    Everything else comes from its assembler recipe, costed at those
    //      ingot prices, times a margin for the work of assembling it.
    //
    //  Then the whole ladder is compressed by an exponent of 0.75, anchored
    //  so that Ore/Iron stays at exactly 1.00 HOPE where it has always been.
    //  Raw production value spans 10 to 741,000, and used directly that
    //  would price a single gravity generator at seven percent of the
    //  entire coin supply. Compression keeps every item in the right ORDER
    //  relative to every other while pulling the top of the range back into
    //  a world with 105,000 coins in it.
    //
    //  The practical consequence is that arbitrage works the way the
    //  factory does. Refining ore into ingots is worth doing. Assembling
    //  ingots into components is worth more. Nothing in this table pays
    //  better than the thing it is made from, because it cannot - the price
    //  came from the recipe.
    // ==================================================================

    /// <summary>One priced line in the master catalogue.</summary>
    public class CatalogueEntry
    {
        /// <summary>Type/Subtype, as the rest of the mod spells items.</summary>
        public readonly string Item;

        /// <summary>Ore, Ingot, Component, AmmoMagazine, PhysicalGunObject.</summary>
        public readonly string Category;

        /// <summary>Price in hundredths of a coin. See Ledger.PriceToSparks.</summary>
        public readonly int Price;

        /// <summary>How much a well-stocked station holds.</summary>
        public readonly int Target;

        /// <summary>Units restocked per minute.</summary>
        public readonly float Restock;

        /// <summary>Litres per unit, from the game. Bulky things stock shallower.</summary>
        public readonly float Volume;

        public CatalogueEntry(string item, string category, int price,
                              int target, float restock, float volume)
        {
            Item = item; Category = category; Price = price;
            Target = target; Restock = restock; Volume = volume;
        }
    }

    public static class Catalogue
    {
        /// <summary>Every tradeable item in the base game, priced off its own recipe.</summary>
        public static readonly CatalogueEntry[] All = new CatalogueEntry[]
        {
            new CatalogueEntry("AmmoMagazine/LargeCalibreAmmo", "AmmoMagazine", 31723, 78, 1.6f, 100f),
            new CatalogueEntry("AmmoMagazine/NATO_25x184mm", "AmmoMagazine", 21414, 116, 2.3f, 16f),
            new CatalogueEntry("AmmoMagazine/AutocannonClip", "AmmoMagazine", 15722, 159, 3.2f, 24f),
            new CatalogueEntry("AmmoMagazine/Missile200mm", "AmmoMagazine", 13891, 179, 3.6f, 60f),
            new CatalogueEntry("AmmoMagazine/LargeRailgunAmmo", "AmmoMagazine", 12373, 202, 4.0f, 40f),
            new CatalogueEntry("AmmoMagazine/MediumCalibreAmmo", "AmmoMagazine", 10729, 233, 4.7f, 30f),
            new CatalogueEntry("AmmoMagazine/InteriorTurret_Mag_100rd", "AmmoMagazine", 7269, 343, 6.9f, 1f),
            new CatalogueEntry("AmmoMagazine/FireworksBoxBlue", "AmmoMagazine", 5202, 480, 9.6f, 6f),
            new CatalogueEntry("AmmoMagazine/FireworksBoxGreen", "AmmoMagazine", 5202, 480, 9.6f, 6f),
            new CatalogueEntry("AmmoMagazine/FireworksBoxRed", "AmmoMagazine", 5202, 480, 9.6f, 6f),
            new CatalogueEntry("AmmoMagazine/FireworksBoxPink", "AmmoMagazine", 5202, 480, 9.6f, 6f),
            new CatalogueEntry("AmmoMagazine/FireworksBoxYellow", "AmmoMagazine", 5202, 480, 9.6f, 6f),
            new CatalogueEntry("AmmoMagazine/FireworksBoxRainbow", "AmmoMagazine", 5202, 480, 9.6f, 6f),
            new CatalogueEntry("AmmoMagazine/RapidFireAutomaticRifleGun_Mag_50rd", "AmmoMagazine", 4527, 552, 11.0f, 0.5f),
            new CatalogueEntry("AmmoMagazine/SmallRailgunAmmo", "AmmoMagazine", 3632, 688, 13.8f, 8f),
            new CatalogueEntry("AmmoMagazine/UltimateAutomaticRifleGun_Mag_30rd", "AmmoMagazine", 3186, 784, 15.7f, 0.3f),
            new CatalogueEntry("AmmoMagazine/AutomaticRifleGun_Mag_20rd", "AmmoMagazine", 2174, 1149, 23.0f, 0.2f),
            new CatalogueEntry("AmmoMagazine/PreciseAutomaticRifleGun_Mag_5rd", "AmmoMagazine", 2174, 1149, 23.0f, 0.15f),
            new CatalogueEntry("AmmoMagazine/FullAutoPistolMagazine", "AmmoMagazine", 1598, 1564, 31.3f, 0.15f),
            new CatalogueEntry("AmmoMagazine/ElitePistolMagazine", "AmmoMagazine", 1582, 1580, 31.6f, 0.1f),
            new CatalogueEntry("AmmoMagazine/SemiAutoPistolMagazine", "AmmoMagazine", 88, 28409, 568.2f, 0.1f),
            new CatalogueEntry("AmmoMagazine/FlareClip", "AmmoMagazine", 77, 32467, 649.3f, 0.05f),
            new CatalogueEntry("Component/GravityGenerator", "Component", 79884, 31, 0.6f, 200f),
            new CatalogueEntry("Component/PrototechPanel", "Component", 26484, 94, 1.9f, 6f),
            new CatalogueEntry("Component/PrototechPropulsionUnit", "Component", 19100, 130, 2.6f, 160f),
            new CatalogueEntry("Component/ZoneChip", "Component", 17783, 140, 2.8f, 0.2f),
            new CatalogueEntry("Component/PrototechFrame", "Component", 17783, 140, 2.8f, 50f),
            new CatalogueEntry("Component/Medical", "Component", 16935, 147, 2.9f, 160f),
            new CatalogueEntry("Component/Thrust", "Component", 15927, 156, 3.1f, 10f),
            new CatalogueEntry("Component/PrototechMachinery", "Component", 15042, 166, 3.3f, 35f),
            new CatalogueEntry("Component/Explosives", "Component", 14657, 170, 3.4f, 2f),
            new CatalogueEntry("Component/PrototechCoolingUnit", "Component", 13609, 183, 3.7f, 80f),
            new CatalogueEntry("Component/Superconductor", "Component", 11616, 215, 4.3f, 8f),
            new CatalogueEntry("Component/PrototechCapacitor", "Component", 11357, 220, 4.4f, 50f),
            new CatalogueEntry("Component/PrototechCircuitry", "Component", 9770, 255, 5.1f, 20f),
            new CatalogueEntry("Component/EngineerPlushie", "Component", 7208, 346, 6.9f, 3f),
            new CatalogueEntry("Component/EngineerPlushieSE2", "Component", 7208, 346, 6.9f, 3f),
            new CatalogueEntry("Component/SabiroidPlushie", "Component", 7208, 346, 6.9f, 3f),
            new CatalogueEntry("Component/Reactor", "Component", 5882, 425, 8.5f, 8f),
            new CatalogueEntry("Component/Canvas", "Component", 3141, 795, 15.9f, 8f),
            new CatalogueEntry("Component/MetalGrid", "Component", 2910, 859, 17.2f, 15f),
            new CatalogueEntry("Component/LargeTube", "Component", 2684, 931, 18.6f, 38f),
            new CatalogueEntry("Component/Motor", "Component", 2432, 1027, 20.5f, 8f),
            new CatalogueEntry("Component/Detector", "Component", 2263, 1104, 22.1f, 6f),
            new CatalogueEntry("Component/SteelPlate", "Component", 2054, 1217, 24.3f, 3f),
            new CatalogueEntry("Component/BulletproofGlass", "Component", 1596, 1566, 31.3f, 8f),
            new CatalogueEntry("Component/PowerCell", "Component", 1476, 1693, 33.9f, 40f),
            new CatalogueEntry("Component/SolarCell", "Component", 1158, 2158, 43.2f, 12f),
            new CatalogueEntry("Component/RadioCommunication", "Component", 1088, 200, 4.0f, 70f),
            new CatalogueEntry("Component/Construction", "Component", 996, 2510, 50.2f, 2f),
            new CatalogueEntry("Component/Girder", "Component", 803, 3113, 62.3f, 2f),
            new CatalogueEntry("Component/Display", "Component", 803, 3113, 62.3f, 6f),
            new CatalogueEntry("Component/SmallTube", "Component", 700, 3571, 71.4f, 2f),
            new CatalogueEntry("Component/InteriorPlate", "Component", 477, 5241, 104.8f, 5f),
            new CatalogueEntry("Component/Computer", "Component", 160, 15625, 312.5f, 1f),
            new CatalogueEntry("Ingot/Platinum", "Ingot", 13609, 183, 3.7f, 0.047f),
            new CatalogueEntry("Ingot/Uranium", "Ingot", 8092, 308, 6.2f, 0.052f),
            new CatalogueEntry("Ingot/Magnesium", "Ingot", 6949, 359, 7.2f, 0.575f),
            new CatalogueEntry("Ingot/PrototechScrap", "Ingot", 6287, 397, 7.9f, 1.5f),
            new CatalogueEntry("Ingot/Gold", "Ingot", 5318, 470, 9.4f, 0.052f),
            new CatalogueEntry("Ingot/Silver", "Ingot", 946, 2642, 52.8f, 0.095f),
            new CatalogueEntry("Ingot/Cobalt", "Ingot", 562, 4448, 89.0f, 0.112f),
            new CatalogueEntry("Ingot/Nickel", "Ingot", 199, 12562, 251.2f, 0.112f),
            new CatalogueEntry("Ingot/Stone", "Ingot", 167, 14970, 299.4f, 0.37f),
            new CatalogueEntry("Ingot/Iron", "Ingot", 167, 14970, 299.4f, 0.127f),
            new CatalogueEntry("Ingot/Silicon", "Ingot", 167, 14970, 299.4f, 0.429f),
            new CatalogueEntry("Ore/Platinum", "Ore", 256, 9765, 195.3f, 0.37f),
            new CatalogueEntry("Ore/Uranium", "Ore", 256, 9765, 195.3f, 0.37f),
            new CatalogueEntry("Ore/Cobalt", "Ore", 228, 10964, 219.3f, 0.37f),
            new CatalogueEntry("Ore/Magnesium", "Ore", 168, 14880, 297.6f, 0.37f),
            new CatalogueEntry("Ore/Silver", "Ore", 168, 14880, 297.6f, 0.37f),
            new CatalogueEntry("Ore/Gold", "Ore", 168, 14880, 297.6f, 0.37f),
            new CatalogueEntry("Ore/Iron", "Ore", 100, 25000, 500.0f, 0.37f),
            new CatalogueEntry("Ore/Nickel", "Ore", 100, 25000, 500.0f, 0.37f),
            new CatalogueEntry("Ore/Silicon", "Ore", 100, 25000, 500.0f, 0.37f),
            new CatalogueEntry("Ore/Ice", "Ore", 59, 42372, 847.4f, 0.37f),
            new CatalogueEntry("Ore/Stone", "Ore", 18, 90000, 1800.0f, 0.37f),
            new CatalogueEntry("PhysicalGunObject/HandDrill4Item", "PhysicalGunObject", 19305, 129, 2.6f, 25f),
            new CatalogueEntry("PhysicalGunObject/Welder4Item", "PhysicalGunObject", 18831, 132, 2.6f, 8f),
            new CatalogueEntry("PhysicalGunObject/AngleGrinder4Item", "PhysicalGunObject", 18779, 133, 2.7f, 20f),
            new CatalogueEntry("PhysicalGunObject/HandDrill3Item", "PhysicalGunObject", 3772, 662, 13.2f, 25f),
            new CatalogueEntry("PhysicalGunObject/Welder3Item", "PhysicalGunObject", 3151, 793, 15.9f, 8f),
            new CatalogueEntry("PhysicalGunObject/AngleGrinder3Item", "PhysicalGunObject", 3081, 811, 16.2f, 20f),
            new CatalogueEntry("PhysicalGunObject/HandDrill2Item", "PhysicalGunObject", 2515, 994, 19.9f, 25f),
            new CatalogueEntry("PhysicalGunObject/Welder2Item", "PhysicalGunObject", 1985, 1259, 25.2f, 8f),
            new CatalogueEntry("PhysicalGunObject/AngleGrinder2Item", "PhysicalGunObject", 1924, 1299, 26.0f, 20f),
            new CatalogueEntry("PhysicalGunObject/HandDrillItem", "PhysicalGunObject", 1578, 1584, 31.7f, 25f),
            new CatalogueEntry("PhysicalGunObject/AngleGrinderItem", "PhysicalGunObject", 1223, 2044, 40.9f, 20f),
            new CatalogueEntry("PhysicalGunObject/WelderItem", "PhysicalGunObject", 1111, 2250, 45.0f, 8f),
        };
        // ==============================================================
        //  Items this world has that the table does not
        //
        //  The table above is generated from the base game and is
        //  therefore blind to mods. An ore mod - Better Stone being the
        //  obvious one, since a large share of players run it - adds
        //  resources that no profile lists and no price covers, so the
        //  player mines something the entire economy refuses to
        //  acknowledge. Worse, it can RENAME what the ground yields, and
        //  then the stations are advertising ores this world no longer has.
        //
        //  These functions price an unknown item well enough to trade,
        //  from what the game itself says about it.
        // ==============================================================

        /// <summary>
        /// A price for an item the table does not carry, in hundredths of a
        /// coin.
        ///
        /// Order of preference, best evidence first:
        ///
        ///   1. The definition's own MinimalPricePerUnit, run through the
        ///      same compression as everything else, so a modded ore that
        ///      declares itself twice as valuable as iron IS twice as
        ///      valuable here. Most ore mods set this.
        ///
        ///   2. Failing that, the median of its category. An unpriced new
        ///      component is probably worth about what components are
        ///      worth, and that is a far better guess than zero.
        ///
        ///   3. Failing even that, the median of everything.
        ///
        /// It will not be perfect. It will be COHERENT, which is what
        /// matters: nothing gets a price that makes it a money printer, and
        /// nothing gets a price of zero that makes it worthless.
        /// </summary>
        public static int PriceForUnknown(string category, int minimalPricePerUnit)
        {
            // Same curve and anchor as the generated table: an item the
            // game prices at 100 lands exactly where iron ore lands.
            if (minimalPricePerUnit > 0) return Compress(minimalPricePerUnit);

            int median = MedianOf(category);
            if (median > 0) return median;

            return MedianOf(null);
        }

        /// <summary>
        /// Undo the compression: recover the raw production value a price
        /// was built from.
        ///
        /// This exists because compression is NON-LINEAR, and that makes
        /// compressed prices unsafe to add up. Working out what a mixed ore
        /// is worth means summing the value of the metals it yields - and
        /// doing that sum on compressed numbers gets it badly wrong, because
        /// the curve lifts cheap things and pulls dear ones down. Summed
        /// naively, a bag of iron ore came out worth more than a bag of
        /// platinum ore, which is exactly backwards.
        ///
        /// So recipe arithmetic happens in RAW space and the result is
        /// compressed once, at the end. Then a mixture sits where the sum of
        /// its parts says it should.
        /// </summary>
        public static double RawOf(int price)
        {
            if (price <= 0) return 0.0;
            return Math.Pow(price / Scale, 1.0 / Exponent);
        }

        /// <summary>Compress a raw production value into a price, as the table was built.</summary>
        public static int Compress(double raw)
        {
            if (raw <= 0.0) return 1;
            int p = (int)Math.Round(Scale * Math.Pow(raw, Exponent));
            return p < 1 ? 1 : p;
        }

        /// <summary>The compression the generated table was built with.</summary>
        public const double Exponent = 0.75;
        public static readonly double Scale = 100.0 / Math.Pow(100.0, Exponent);

        private static int MedianOf(string category)
        {
            var prices = new List<int>();
            for (int i = 0; i < All.Length; i++)
            {
                if (!string.IsNullOrEmpty(category) &&
                    !string.Equals(All[i].Category, category, StringComparison.OrdinalIgnoreCase))
                    continue;
                prices.Add(All[i].Price);
            }
            if (prices.Count == 0) return 0;

            prices.Sort();
            return prices[prices.Count / 2];
        }

        /// <summary>
        /// Stock and restock for an unknown item, on the same curve the
        /// generated table uses: cheap bulk goods sit in warehouse
        /// quantities, expensive ones do not, and bulky ones stock shallow.
        /// </summary>
        public static void StockForUnknown(int price, float volume,
                                           out int target, out float restock)
        {
            int t = (int)(2500000.0 / (price < 1 ? 1 : price));
            if (t < 12) t = 12;
            if (t > 90000) t = 90000;

            if (volume > 50f) { if (t > 200) t = 200; }
            else if (volume > 10f) { if (t > 3000) t = 3000; }

            target = t;
            restock = (float)Math.Max(0.4, t / 50.0);
        }

        /// <summary>
        /// Build a catalogue entry for something the table never heard of,
        /// so the rest of the economy can treat it exactly like the rest.
        /// </summary>
        public static CatalogueEntry Adopt(string item, string category,
                                           int minimalPricePerUnit, float volume)
        {
            int price = PriceForUnknown(category, minimalPricePerUnit);

            int target;
            float restock;
            StockForUnknown(price, volume, out target, out restock);

            return new CatalogueEntry(item, category, price, target, restock, volume);
        }

        public static CatalogueEntry Find(string item)
        {
            if (string.IsNullOrEmpty(item)) return null;
            for (int i = 0; i < All.Length; i++)
                if (string.Equals(All[i].Item, item, StringComparison.OrdinalIgnoreCase))
                    return All[i];
            return null;
        }

        /// <summary>Everything in one category.</summary>
        public static List<CatalogueEntry> Of(string category)
        {
            var list = new List<CatalogueEntry>();
            for (int i = 0; i < All.Length; i++)
                if (string.Equals(All[i].Category, category, StringComparison.OrdinalIgnoreCase))
                    list.Add(All[i]);
            return list;
        }

        /// <summary>
        /// Everything in a category within a price band, so a profile can
        /// say "the cheap components" without naming thirty of them and
        /// going stale the moment the game adds a thirty-first.
        /// </summary>
        public static List<CatalogueEntry> Band(string category, int minPrice, int maxPrice)
        {
            var list = new List<CatalogueEntry>();
            for (int i = 0; i < All.Length; i++)
            {
                var e = All[i];
                if (!string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase)) continue;
                if (e.Price < minPrice) continue;
                if (maxPrice > 0 && e.Price > maxPrice) continue;
                list.Add(e);
            }
            return list;
        }

        /// <summary>Build a store line from a catalogue entry.</summary>
        public static StoreLine Line(CatalogueEntry e, StoreSide side,
                                     double stockShare, double priceShare)
        {
            int target = (int)(e.Target * stockShare);
            if (target < 1) target = 1;

            int price = (int)(e.Price * priceShare);
            if (price < 1) price = 1;

            return new StoreLine(e.Item, side, target, e.Restock * stockShare, price);
        }
    }
}
