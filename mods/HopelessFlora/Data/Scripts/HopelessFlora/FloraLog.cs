using System;
using System.Text;
using Sandbox.ModAPI;
using VRage.Utils;

namespace HopelessFlora
{
    /// <summary>
    /// Two destinations on purpose.
    ///
    /// `MyLog.Default.WriteLineAndConsole` lands in `SpaceEngineers*.log`, which is the file a
    /// remote session can read without the owner relaying anything -- that is the standing rule:
    /// anything the owner is asked to run must write its result where the session can read it.
    /// The local-storage copy is there because the game log is enormous and this one is not.
    ///
    /// The first line carries the open credit.
    /// </summary>
    public static class FloraLog
    {
        static readonly StringBuilder _buf = new StringBuilder();
        static bool _said;
        static int _pending;

        public static void Line(string s)
        {
            if (!_said)
            {
                _said = true;
                Emit(Brand.Credit);
            }
            Emit(s);
        }

        static void Emit(string s)
        {
            try { MyLog.Default.WriteLineAndConsole("[" + Brand.Prefix + "] " + s); } catch { }
            try
            {
                _buf.AppendLine(DateTime.UtcNow.ToString("HH:mm:ss") + "  " + s);
                if (++_pending >= 4) Flush();
            }
            catch { }
        }

        /// <summary>Append to local storage. Batched: a file handle per line is wasteful.</summary>
        public static void Flush()
        {
            if (_buf.Length == 0) return;
            try
            {
                string prior = "";
                if (MyAPIGateway.Utilities.FileExistsInLocalStorage(Brand.LogFile, typeof(FloraLog)))
                {
                    var r = MyAPIGateway.Utilities.ReadFileInLocalStorage(Brand.LogFile, typeof(FloraLog));
                    prior = r.ReadToEnd();
                    r.Close();
                    // keep it small: this is a working log, not a history
                    if (prior.Length > 120000) prior = prior.Substring(prior.Length - 60000);
                }
                var w = MyAPIGateway.Utilities.WriteFileInLocalStorage(Brand.LogFile, typeof(FloraLog));
                w.Write(prior + _buf.ToString());
                w.Flush();
                w.Close();
                _buf.Clear();
                _pending = 0;
            }
            catch { }
        }
    }
}
