// The glue between the sun's look (ported from Hopeless Sun 0.2.0, 2026-11-07: SunGame, SunPhysics, SunRender, SunShader, SunImage) and
// Hopeless Cosmos. Hopeless Sun's names and log now come from Cosmos: its log lines go to HopelessCosmos.log with "sun: " kept, its
// shader file is written in Cosmos's folder, its chat command stays /sun.
namespace HopelessCosmos
{
    internal static class Brand
    {
        internal const string Prefix = "HopelessCosmos", Command = "/sun", HarmonyId = "HopelessEngineering.HopelessCosmos.Sun";
    }

    internal static class Log
    {
        internal static string Folder { get { return Plugin.Folder; } }
        internal static void Line(string s) { Plugin.Log(s); }
    }
}
