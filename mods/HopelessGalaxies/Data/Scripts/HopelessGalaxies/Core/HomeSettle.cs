// WHEN TO DECIDE WHAT THE HOME SYSTEM IS.
//
// Owner, 2026-10-22, about loading HopelessGalaxies together with the published ProceduralSystems: he chose the
// fix "never make a home system when ProceduralSystems is loaded, or wait a couple of minutes to confirm the
// world really has no planets" ("1"). Both are done:
//   * THE FIRST BUILD OF A WORLD WAITS until the world's planet count has held still for SettleS seconds of play.
//     Another mod may still be spawning its planets: ProceduralSystems with SpreadPlanetSpawn makes 2 per second
//     (PlanetsPerBatch 2, every 60 ticks; read from its published source, 7.0.0). Deciding while they arrive
//     would make a home system on top of them, and would measure the home system too small and store that for
//     good. Only the first build waits: after it the extent is stored and later loads build at once.
//   * A HOME SYSTEM IS MADE only when, after that wait, the world has no planets at all (its own or ours), no
//     extent was stored before, and no planet-making mod is loaded.
// Pure, so it is checked offline; the game supplies the counts, the clock and whether such a mod is loaded.
namespace HopelessGalaxies.Core
{
    public sealed class HomeSettle
    {
        public const double SettleS = 60.0;
        int m_count = -1;
        double m_since;

        /// <summary>True once `planets` has not changed for SettleS seconds (`now` in seconds of play).</summary>
        public bool Settled(int planets, double now)
        {
            if (planets != m_count) { m_count = planets; m_since = now; }
            return now - m_since >= SettleS;
        }

        /// <summary>Seconds still to wait (0 when settled), for the log.</summary>
        public double Left(double now) { double l = SettleS - (now - m_since); return l > 0 ? l : 0; }

        /// <summary>Make a home system? Only for a world with no planets of any kind, never measured, and no planet-making mod.</summary>
        public static bool MakeHome(bool extentStored, int worldPlanets, int ourPlanets, bool planetModLoaded)
        {
            return !extentStored && worldPlanets == 0 && ourPlanets == 0 && !planetModLoaded;
        }
    }
}
