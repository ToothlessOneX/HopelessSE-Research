// WHAT EVERY GALAXY MAP SCREEN SHARES: THE WORLD, AND WHAT THIS PLAYER HAS FOUND.
//
// Each LCD running the map has its own camera (Plugin/MapScript.cs), but they all
// draw the same catalogue and the same discoveries, so those live here, once.
//
// DISCOVERY IS RECORDED FROM WHERE THIS PLAYER IS, not from what the streamer
// spawns. The streamer spawns for EVERY player in a multiplayer world, and a map
// that lit up because a crewmate flew somewhere would not be "each player's own"
// -- the rule chosen on 2026-09-21. So, about once a second: the system whose
// star is nearest you is discovered when you are inside its reach, and a body is
// discovered when you come within load range of it. That is also what makes the
// map fill in retroactively on the first session: wherever you already are is
// found the moment the map is running.
//
// THE RECORD is Storage\ProcSys3\discovery\<galaxy>-<world>.txt, written at most
// every ten seconds when something changed, and at the end of the session. It is
// plain text (see Core/Discovery.cs), so it survives a version change and can be
// read, merged or edited by hand.
using System;
using Sandbox.ModAPI;
using System.Collections.Generic;
using System.Text;
using VRage.Utils;
using VRageMath;
using HopelessGalaxies.Core;

namespace HopelessGalaxies.Map
{
    public static class MapHost
    {
        public static List<Star> Stars { get; private set; }
        public static List<Body> Bodies { get; private set; }
        public static readonly Discovery Found = new Discovery();
        public static int Current { get; private set; }             // nearest system to the local player, -1 unknown
        public static bool HavePlayer { get; private set; }
        public static Vector3D Player { get; private set; }

        static double[] s_reach;                                    // per system: star to outermost body, metres
        static int[] s_rgb;                                         // per body: kind colour
        static string[] s_kind;                                     // per body: kind word
        static string s_file;
        static int s_tick;
        static int s_lastSave;

        /// <summary>A body within this distance of the player is discovered: the streamer's own load radius.</summary>
        public static double BodyRange = 2500000;

        public static void Forget()
        {
            Save();
            Stars = null; Bodies = null; s_reach = null; s_rgb = null; s_kind = null; s_file = null;
            Found.Clear(); Found.Dirty = false;
            Current = -1; HavePlayer = false; s_tick = 0; s_lastSave = 0;
        }

        // `storageDir` is kept in the signature so call sites do not move, but it is UNUSED:
        // mod local storage is per-mod and flat, and the mod does not choose where it lives.
        public static void Prepare(List<Star> stars, List<Body> bodies, string storageDir, ulong galaxySeed)
        {
            Stars = stars; Bodies = bodies; Current = -1;
            int n = stars.Count;
            s_reach = new double[n];
            s_rgb = new int[bodies.Count]; s_kind = new string[bodies.Count];
            for (int b = 0; b < bodies.Count; b++)
            {
                var bd = bodies[b];
                try
                {
                    var c = Climate.For(bd.Seed, bd.Luminosity, bd.OrbitAu, bd.Gravity);
                    s_rgb[b] = BodyKind.Rgb(c); s_kind[b] = BodyKind.Kind(c);
                }
                catch (Exception) { s_rgb[b] = 0xCCCCCC; s_kind[b] = "unknown"; }
                if (bd.System < 0 || bd.System >= n) continue;
                var st = stars[bd.System];
                double dx = bd.X - st.X, dy = bd.Y - st.Y, dz = bd.Z - st.Z;
                double r = Math.Sqrt(dx * dx + dy * dy + dz * dz) + bd.Radius;
                if (r > s_reach[bd.System]) s_reach[bd.System] = r;
            }
            s_file = null;
            try
            {
                // MySession.Static IS DENIED TO A MOD. Measured 2026-10-05 against the
                // whitelist in SpaceEngineers.Game.dll: `Sandbox.Game.World.MySession` is
                // DENIED -- Sandbox.Game.World is not a listed namespace, and its ancestor
                // Sandbox.Game being listed does NOT cover it. Confirmed independently by the
                // Fathom in-game probe, which had MySession.Static.LocalCharacter rejected.
                //
                // `VRage.Game.ModAPI.IMySession` IS allowed, and it carries Name (read out of
                // VRage.Game.dll, not assumed). MyAPIGateway.Session is that interface.
                var ses = MyAPIGateway.Session;
                string world = ses != null && !string.IsNullOrEmpty(ses.Name) ? ses.Name : "world";
                var safe = new StringBuilder();
                foreach (char ch in world ?? "world") safe.Append(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '_');
                // *** MOD STORAGE, NOT System.IO. ***
                // System.IO is NOT on Space Engineers' script whitelist -- a mod that touches
                // File, Directory or Path is refused at load. The plugin could use it; a mod
                // cannot, and "a couple percent of the community uses plugins", so the mod has
                // to win. MyAPIGateway.Utilities local storage is the sanctioned route and
                // FathomLog already proves it works. It is a FLAT namespace with no
                // directories, so the old "discovery/<name>.txt" path becomes one filename.
                s_file = "discovery-" + galaxySeed + "-" + n + "-" + safe + ".txt";
                if (MyAPIGateway.Utilities.FileExistsInLocalStorage(s_file, typeof(MapHost)))
                {
                    string all;
                    using (var r = MyAPIGateway.Utilities.ReadFileInLocalStorage(s_file, typeof(MapHost)))
                        all = r.ReadToEnd();
                    int skipped = Found.FromLines(
                        all.Replace("\r\n", "\n").Split('\n'), n, bodies.Count);
                    Log("map: " + Found.SystemCount + " of " + n + " systems discovered in this world"
                        + (skipped > 0 ? " (" + skipped + " unreadable lines skipped)" : ""));
                }
                else Log("map: no discoveries yet in this world; they are recorded as you travel");
            }
            catch (Exception e) { Log("map: could not read discoveries: " + e.Message); }
        }

        public static int BodyRgb(int b) { return s_rgb != null && b >= 0 && b < s_rgb.Length ? s_rgb[b] : 0xCCCCCC; }
        public static string BodyKindWord(int b) { return s_kind != null && b >= 0 && b < s_kind.Length ? s_kind[b] : "unknown"; }

        /// <summary>Every frame from Plugin.Update, with the LOCAL player's position.</summary>
        public static void Tick(bool have, Vector3D me)
        {
            if (Stars == null) return;
            HavePlayer = have;
            if (have) Player = me;
            if (++s_tick % 60 != 0) return;                              // once a second is plenty
            if (have)
            {
                var near = StarIndex.Nearest(Stars, me.X, me.Y, me.Z, 1);
                if (near.Length > 0)
                {
                    int s = near[0];
                    Current = s;
                    double d = StarIndex.Distance(Stars[s], me.X, me.Y, me.Z);
                    if (d < s_reach[s] + BodyRange) Found.AddSystem(s);
                    // Bodies of the nearest system only: a body is never nearer
                    // you than its own star's system is, at this spacing.
                    for (int b = 0; b < Bodies.Count; b++)
                    {
                        if (Bodies[b].System != s) continue;
                        double bx = Bodies[b].X - me.X, by = Bodies[b].Y - me.Y, bz = Bodies[b].Z - me.Z;
                        if (bx * bx + by * by + bz * bz < BodyRange * BodyRange) Found.AddBody(b, s);
                    }
                }
            }
            if (Found.Dirty && s_tick - s_lastSave >= 600) Save();
        }

        public static void Save()
        {
            if (!Found.Dirty || s_file == null) return;
            try
            {
                // The write-to-temp-then-move dance is gone because mod storage has no move
                // and no delete. WriteFileInLocalStorage TRUNCATES and rewrites, which is the
                // same atomicity this ever really had for a few kilobytes of text.
                var lines = Found.ToLines();
                var sb = new System.Text.StringBuilder();
                foreach (var ln in lines) sb.Append(ln).Append('\n');
                using (var w = MyAPIGateway.Utilities.WriteFileInLocalStorage(s_file, typeof(MapHost)))
                { w.Write(sb.ToString()); w.Flush(); }
                Found.Dirty = false;
                s_lastSave = s_tick;
            }
            catch (Exception e) { Log("map: could not save discoveries: " + e.Message); }
        }

        static void Log(string m) { MyLog.Default.WriteLineAndConsole("[HopelessGalaxies] " + m); }
    }
}
