// THE LOG, WHERE THIS SESSION CAN READ IT.
//
// %AppData%\SpaceEngineers\HopelessWater\HopelessWater.log, flushed on every line. A log that only
// exists once it is large is not a log: the lines that answer "did it get this far" are the early
// ones, and they are read while the game is still running. Everything also goes to the game's own
// log with the plugin's name in front.
using System;
using System.IO;
using VRage.FileSystem;
using VRage.Utils;

namespace HopelessSun
{
    internal static class Log
    {
        static readonly object _lock = new object();
        static StreamWriter _w;
        internal static string Folder;
        internal static string Path_;

        internal static void Open()
        {
            lock (_lock)
            {
                if (_w != null) return;
                try
                {
                    Folder = Path.Combine(MyFileSystem.UserDataPath, Brand.Prefix);
                    Directory.CreateDirectory(Folder);
                    Path_ = Path.Combine(Folder, Brand.Prefix + ".log");
                    // Keep the previous run's log beside this one: the run that went wrong is usually the last one.
                    if (File.Exists(Path_)) File.Copy(Path_, Path.Combine(Folder, Brand.Prefix + ".previous.log"), true);
                    _w = new StreamWriter(Path_, false) { AutoFlush = true };
                }
                catch (Exception ex)
                {
                    try { MyLog.Default.WriteLineAndConsole("[" + Brand.Prefix + "] could not open own log: " + ex); } catch { }
                }
            }
        }

        internal static void Line(string s)
        {
            string stamped = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + s;
            lock (_lock)
            {
                try { if (_w != null) _w.WriteLine(stamped); } catch { }
            }
            try { MyLog.Default.WriteLineAndConsole("[" + Brand.Prefix + "] " + s); } catch { }
        }

        internal static void Close()
        {
            lock (_lock) { try { if (_w != null) _w.Dispose(); } catch { } _w = null; }
        }
    }
}
