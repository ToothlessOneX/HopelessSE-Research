// =============================================================================
//  FATHOM -- the log sink
//  Hopeless Engineering.
// =============================================================================
//
//  WHY THIS EXISTS AT ALL, INSTEAD OF MyLog.Default.WriteLineAndConsole.
//
//  Space Engineers enforces its script whitelist AT COMPILE TIME, in game, when
//  the mod loads. A prohibited type is not an exception you can catch -- it is a
//  compile error that kills the whole mod, and every other script in it.
//
//  Measured 2026-10-03 from the game's own compiler: MyStringId (VRage.Utils)
//  was used by the probe and NOT flagged, so that namespace is reachable. But
//  the probe never referenced MyLog, so MyLog's status is UNTESTED -- and this
//  project's rule is that an untested call is not a working call. Rather than
//  bet the whole mod's compilation on it, logging goes through the one route the
//  probe DID prove: MyAPIGateway.Utilities.WriteFileInLocalStorage.
//
//  It is buffered, not per-line, because opening a file for every message in a
//  renderer that touches 16,640 vertices a frame would be its own bug. Lines
//  accumulate and are flushed on a timer, on demand, and when the buffer grows.
//
//  THE FILE LANDS IN  %AppData%\SpaceEngineers\Storage\<mod>\Fathom.log
//  which is a path a player can find and paste into a bug report. That is the
//  point: a diagnostic nobody can retrieve is not a diagnostic.

using System;
using System.Text;
using Sandbox.ModAPI;

namespace HopelessFathom
{
    public static class FathomLog
    {
        public const string FileName = "Fathom.log";

        /// <summary>Flush when the buffer passes this, so one noisy frame cannot
        /// grow it without bound and a crash loses at most this much.</summary>
        /// <summary>
        /// LOWERED FROM 8192 ON 2026-10-03, and the old value made the log useless exactly when it
        /// was needed. The owner had water on screen with two visible faults; the log held one
        /// line -- the header -- because everything written since was sitting in the buffer waiting
        /// for 8 KB that a quiet session never reaches. A diagnostic that only arrives after the
        /// thing you are diagnosing is not a diagnostic.
        ///
        /// 512 costs a handful of small writes over a session (this log is one-shot lines and
        /// phase changes, not per-frame chatter) and means the file on disk is current within a
        /// line or two at any moment.
        /// </summary>
        public const int FlushAtChars = 512;

        static readonly StringBuilder s_buf = new StringBuilder();
        static readonly object s_lock = new object();
        static bool s_failed;          // one complaint, not one per line
        static int s_lines;

        public static int Lines { get { return s_lines; } }

        /// <summary>
        /// Thread-safe on purpose. The sea's grid is built on a worker and the draw
        /// runs on the game thread, so two threads really can log in the same frame.
        /// </summary>
        public static void Line(string text) { Line(text, false); }

        /// <summary>
        /// `now` forces the line to disk immediately. Used for anything that answers "did it get
        /// this far" -- startup, phase changes, failures -- because those are read while the
        /// session is still running and must not sit in a buffer.
        /// </summary>
        public static void Line(string text, bool now)
        {
            if (text == null) return;
            lock (s_lock)
            {
                s_buf.Append(text).Append('\n');
                s_lines++;
                if (now || s_buf.Length >= FlushAtChars) FlushLocked();
            }
        }

        public static void Flush()
        {
            lock (s_lock) { FlushLocked(); }
        }

        static void FlushLocked()
        {
            if (s_buf.Length == 0 || s_failed) return;
            try
            {
                // Read-then-append: WriteFileInLocalStorage truncates, so the whole
                // file is rewritten. At a few kilobytes of diagnostic that is cheap,
                // and it keeps the file readable as one document.
                string prior = "";
                try
                {
                    if (MyAPIGateway.Utilities.FileExistsInLocalStorage(FileName, typeof(FathomLog)))
                    {
                        var r = MyAPIGateway.Utilities.ReadFileInLocalStorage(FileName, typeof(FathomLog));
                        prior = r.ReadToEnd();
                        r.Close();
                    }
                }
                catch (Exception) { prior = ""; }

                var w = MyAPIGateway.Utilities.WriteFileInLocalStorage(FileName, typeof(FathomLog));
                w.Write(prior);
                w.Write(s_buf.ToString());
                w.Flush();
                w.Close();
                s_buf.Length = 0;
            }
            catch (Exception)
            {
                // A log that throws must not take the mod with it, and must not
                // retry every frame for the rest of the session.
                s_failed = true;
                s_buf.Length = 0;
            }
        }

        /// <summary>Start a session's file fresh, so a log is one run and not a pile.</summary>
        public static void Begin(string header)
        {
            lock (s_lock)
            {
                s_failed = false; s_lines = 0; s_buf.Length = 0;
                try
                {
                    var w = MyAPIGateway.Utilities.WriteFileInLocalStorage(FileName, typeof(FathomLog));
                    w.Write(header + "\n");
                    w.Flush();
                    w.Close();
                }
                catch (Exception) { s_failed = true; }
            }
        }
    }
}
