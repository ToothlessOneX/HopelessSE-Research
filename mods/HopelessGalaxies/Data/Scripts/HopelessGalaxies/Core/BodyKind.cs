// WHAT KIND OF WORLD IS THIS, IN ONE WORD -- ONE PLACE FOR IT.
//
// The GPS marker (Plugin/Markers.cs) and the LCD map (GalaxyView) both say it,
// and two copies of the thresholds would drift: a world the HUD calls "ice" and
// the map calls "temperate". So both read it from here. The thresholds and
// colours are exactly the ones Markers.cs shipped with.
namespace HopelessGalaxies.Core
{
    public static class BodyKind
    {
        public static string Kind(Climate c)
        {
            if (c.IceFraction > 0.85) return "ice";
            if (c.Insolation > 1.8) return "scorched";
            if (c.Aridity > 0.75) return "desert";
            if (c.Aridity < 0.25) return "ocean";
            if (c.Tectonics > 0.7) return "young";
            return "temperate";
        }

        /// <summary>Colour as 0xRRGGBB, carrying the same fact at a glance.</summary>
        public static int Rgb(Climate c)
        {
            if (c.IceFraction > 0.85) return 0x96CDFF;   // pale blue
            if (c.Insolation > 1.8)   return 0xFF8C5A;   // hot orange
            if (c.Aridity > 0.75)     return 0xE1C378;   // sand
            if (c.Aridity < 0.25)     return 0x6EAFEB;   // water blue
            return 0x8CDC96;                             // green: liveable
        }

        /// <summary>Star colour by class, M K G F A B, as 0xRRGGBB.</summary>
        public static int StarRgb(int cls)
        {
            switch (cls)
            {
                case 0: return 0xFF8C64;
                case 1: return 0xFFB96E;
                case 2: return 0xFFEB8C;
                case 3: return 0xFFFAD7;
                case 4: return 0xEBF0FF;
                default: return 0xA5C3FF;
            }
        }
    }
}
