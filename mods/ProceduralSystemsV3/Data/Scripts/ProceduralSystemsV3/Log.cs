using VRage.Utils;

namespace ProceduralSystemsV3
{
    internal static class Log
    {
        public static void Info(string message)
        {
            try { MyLog.Default.WriteLineAndConsole("[ProcSysV3] " + message); }
            catch { }
        }

        public static void Error(string message)
        {
            try { MyLog.Default.WriteLineAndConsole("[ProcSysV3] ERROR: " + message); }
            catch { }
        }
    }
}
