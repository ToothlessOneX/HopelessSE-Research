// THE CONTRACT BETWEEN THE THREE PLUGINS, IN ONE PLACE.
//
// HopelessVolumetrics publishes the weather, HopelessHydro and HopelessWater
// consume it. They are three separate Pulsar plugins, any of which must work
// with the others absent, so there is no assembly reference in either
// direction - only a delegate under an AppDomain key, built from nothing but
// mscorlib types.
//
// THE CONVENTION IS HYDRO AND WATER'S, not this plugin's: they already found
// each other this way ("HopelessWater.Draws/1", a Func<string, bool>), it
// predates the weather bridge, and it has two properties worth keeping.
//
//   THE VERSION IS IN THE KEY. A consumer built against /3 asking a publisher
//   that offers /4 finds nothing at all and keeps its own fallback. It cannot
//   half-read a contract it does not know, which is the failure mode a
//   Version field compared at runtime still leaves open.
//
//   LOAD ORDER DOES NOT MATTER. No assembly scan, no dependency on which
//   plugin Pulsar got to first. Whoever asks before the key exists gets null
//   and uses its fallback for that frame.
//
// WHY THE LAYOUT LIVES HERE rather than in the plugin: the indices are the
// contract, the plugin half cannot be compiled without the game, and a
// contract that cannot be tested without launching Space Engineers is a
// contract that drifts. Everything in this file is ints and strings.

namespace HopelessVolumetrics
{
    /// <summary>What the weather bridge publishes, and where.</summary>
    public static class BridgeContract
    {
        /// <summary>Bump the number here and the whole handshake re-negotiates
        /// safely: old consumers stop finding the key instead of misreading
        /// the new layout. So this changes whenever the FIELD ORDER OR MEANING
        /// changes - not when a number behind a field gets better.</summary>
        public const int Version = 3;

        public const string Key = "HopelessVolumetrics.Weather/3";

        // The array a consumer passes in and the publisher fills.
        public const int WindSpeed = 0;              // m/s at 10 m
        public const int WindHeading = 1;            // rad, atan2(north, east)
        public const int RainMmPerHour = 2;          // area mean at the ground
        public const int RunoffMultiplier = 3;       // INCLUDES meltwater
        public const int CloudBase = 4;              // m above the surface
        public const int CloudTop = 5;
        public const int FlashesPerMinute = 6;
        public const int SurfaceTempC = 7;
        public const int EvaporationMmPerDay = 8;
        public const int DewPointC = 9;
        public const int SnowSweMm = 10;             // water held as snow
        public const int SnowDepthMm = 11;           // how deep that stands
        public const int SnowAlbedo = 12;            // 0 where there is none
        public const int SnowOutflowMmPerHour = 13;  // WHAT FEEDS THE RIVERS
        public const int Fields = 14;

        /// <summary>The key a given version would publish under. The one place
        /// the two halves of the key are joined, so Key and Version cannot
        /// drift apart without a check noticing.</summary>
        public static string KeyFor(int version)
        {
            return "HopelessVolumetrics.Weather/" + version;
        }

        /// <summary>Which fields a consumer must NOT confuse.
        ///
        /// This exists because the single easiest way to get this integration
        /// wrong is to feed rivers with the precipitation rate. Snow that
        /// falls today is in the river in April; a consumer that adds
        /// snowfall to its runoff on the day it falls gets rivers that rise in
        /// midwinter and run dry in spring, which is backwards. The field that
        /// feeds a river is SnowOutflowMmPerHour, and RunoffMultiplier has
        /// already accounted for it.</summary>
        public const string RiverFeedNote =
            "rivers are fed by RunoffMultiplier, which already includes"
            + " SnowOutflowMmPerHour; never by snowfall";
    }
}
