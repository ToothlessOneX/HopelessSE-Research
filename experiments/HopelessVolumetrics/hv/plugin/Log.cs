using System;
using System.IO;
using System.Text;

namespace HopelessVolumetrics.Plugin
{
    internal static class Log
    {
        static StreamWriter s_w;
        static readonly object s_lock = new object();

        internal static string Folder
        {
            get
            {
                string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(Path.Combine(baseDir, "SpaceEngineers"), Brand.Prefix);
            }
        }

        internal static void Open()
        {
            lock (s_lock)
            {
                if (s_w != null) return;
                try
                {
                    Directory.CreateDirectory(Folder);
                    var path = Path.Combine(Folder, Brand.Prefix + ".log");
                    s_w = new StreamWriter(path, false, Encoding.UTF8);
                    s_w.AutoFlush = true;
                }
                catch { s_w = null; }
            }
        }

        internal static void Line(string s)
        {
            lock (s_lock)
            {
                if (s_w == null) return;
                try { s_w.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + "  " + s); }
                catch { }
            }
        }

        internal static void Ex(string where, Exception e)
        {
            Line("EXCEPTION in " + where + ": " + e);
        }

        internal static void Close()
        {
            lock (s_lock)
            {
                if (s_w == null) return;
                try { s_w.Flush(); s_w.Dispose(); } catch { }
                s_w = null;
            }
        }
    }
}
