// ONE LOG FOR THE MOD: the game log (with a prefix you can search for) and, when it can be opened, a log
// of its own in the mod's local storage, so a report can be read without the game log's noise.
// Log the STACK on an error, never e.Message alone -- a handler that discards it turns a five-minute fix
// into a reading exercise.
using System;
using System.IO;
using Sandbox.ModAPI;
using VRage.Utils;

namespace HopelessGalaxies
{
    public static class Log
    {
        static TextWriter s_file;
        static bool s_tried;

        public static void Info(string m) { Write("", m); }
        public static void Warn(string m) { Write("WARNING ", m); }
        public static void Error(string m, Exception e) { Write("ERROR ", e == null ? m : m + "\n" + e); }

        static void Write(string level, string m)
        {
            string line = "[" + Credit.Prefix + "] " + level + m;
            try { MyLog.Default.WriteLineAndConsole(line); } catch (Exception) { }
            try
            {
                if (!s_tried)
                {
                    s_tried = true;
                    if (MyAPIGateway.Utilities != null)
                        s_file = MyAPIGateway.Utilities.WriteFileInLocalStorage("HopelessGalaxies.log", typeof(Log));
                }
                if (s_file != null) { s_file.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + " " + level + m); s_file.Flush(); }
            }
            catch (Exception) { s_file = null; }
        }

        public static void Close()
        {
            try { if (s_file != null) { s_file.Flush(); s_file.Dispose(); } } catch (Exception) { }
            s_file = null; s_tried = false;
        }
    }
}
