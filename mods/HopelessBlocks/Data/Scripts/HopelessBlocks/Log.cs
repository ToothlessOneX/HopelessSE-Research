// HopelessBlocks - Log.cs
//
// The log. Touches MyAPIGateway.Utilities only, and nothing else in the mod
// writes to disk.
//
// A degraded state is stated, never hidden: if the log cannot be opened the mod
// keeps running and says so in chat once, rather than failing silently or
// throwing out of LoadData and taking the whole mod down with it.

using System;
using System.IO;
using System.Text;
using Sandbox.ModAPI;

namespace HopelessBlocks
{
    public static class Log
    {
        public const string FileName = "HopelessBlocks.log";
        private static TextWriter s_writer;
        private static bool s_tried;
        private static bool s_broken;
        private static readonly StringBuilder s_line = new StringBuilder(256);

        public static bool Broken { get { return s_broken; } }

        public static void Begin(string version)
        {
            if (s_tried) return;
            s_tried = true;
            try
            {
                s_writer = MyAPIGateway.Utilities.WriteFileInLocalStorage(FileName, typeof(Log));
                Line("HopelessBlocks " + version + " starting");
            }
            catch (Exception e)
            {
                s_broken = true;
                s_writer = null;
                try { MyAPIGateway.Utilities.ShowMessage("HopelessBlocks",
                      "log unavailable, continuing without it: " + e.Message); }
                catch { }
            }
        }

        public static void Line(string text)
        {
            if (s_writer == null) return;
            try
            {
                s_line.Clear();
                s_line.Append(DateTime.UtcNow.ToString("HH:mm:ss.fff"));
                s_line.Append("  ");
                s_line.Append(text);
                s_writer.WriteLine(s_line.ToString());
                s_writer.Flush();
            }
            catch
            {
                s_broken = true;
                s_writer = null;
            }
        }

        public static void Fault(string where, Exception e)
        {
            Line("FAULT in " + where + ": " + (e == null ? "null exception" : e.ToString()));
        }

        public static void End()
        {
            if (s_writer == null) return;
            try { Line("HopelessBlocks stopping"); s_writer.Flush(); s_writer.Close(); }
            catch { }
            s_writer = null;
            s_tried = false;
        }
    }
}
