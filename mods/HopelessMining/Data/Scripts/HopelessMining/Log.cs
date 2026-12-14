using System;
using Sandbox.ModAPI;

namespace HopelessMining
{
    /// <summary>
    /// Logging that can never be the reason a session fails to unload.
    ///
    /// Every method is null-guarded and swallows its own exceptions. A logger
    /// that throws during teardown is exactly the failure that takes down
    /// MySession.UnloadDataComponents() and poisons the next world load.
    ///
    /// Output goes to SpaceEngineers.log only, except Notify().
    ///
    /// Lifted from ProceduralSystems/Log.cs, renamed. Same shape, same reasons.
    /// </summary>
    public static class Log
    {
        private const string Prefix = "[HopelessMining] ";
        private static bool _debug = true;

        public static void SetDebug(bool enabled)
        {
            _debug = enabled;
        }

        public static void Info(string message)
        {
            Write(message);
        }

        public static void Debug(string message)
        {
            if (_debug) Write(message);
        }

        public static void Error(string message, Exception ex = null)
        {
            Write("ERROR: " + message + (ex != null ? Environment.NewLine + ex : string.Empty));
        }

        /// <summary>
        /// Log, and also surface it to the player as a HUD notification.
        /// Use sparingly.
        /// </summary>
        public static void Notify(string message, int ms = 3000)
        {
            Write(message);
            try
            {
                if (MyAPIGateway.Utilities != null)
                    MyAPIGateway.Utilities.ShowNotification(Prefix + message, ms);
            }
            catch
            {
                // Deliberately silent: the HUD is not available in every
                // session state, and a failed notification must never
                // propagate into caller logic.
            }
        }

        private static void Write(string message)
        {
            try
            {
                var log = VRage.Utils.MyLog.Default;
                if (log != null) log.WriteLineAndConsole(Prefix + message);
            }
            catch
            {
            }
        }
    }
}
