using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;

namespace ProceduralSystems
{
    /// <summary>
    /// THE MANUAL, ON SCREEN.
    ///
    /// WHAT IT IS BUILT ON
    ///
    /// MyAPIGateway.Utilities.ShowMissionScreen: the window the campaign uses
    /// for briefings. It needs no dependency and no permission, and the Rich
    /// HUD framework bundled with this mod already uses it for its own error
    /// prompts, so it is proven present rather than assumed.
    ///
    /// WHAT THE WINDOW CAN AND CANNOT DO -- read out of MyGuiScreenText rather
    /// than guessed, because every one of these shaped the manual:
    ///
    ///   * The window is 0.60 x 0.70 of the screen and the text box inside it
    ///     is 0.50 x 0.44. Neither is adjustable through the mod API. That is
    ///     about sixteen lines at a time, which is why the manual is paged
    ///     rather than being one long document.
    ///   * The box scrolls, so a page slightly over sixteen lines is readable.
    ///     ManualText caps at eighteen for that reason.
    ///   * AutoParse is OFF on this control, so [color=#ff0000] and every other
    ///     markup tag would print as literal text. Plain ASCII only.
    ///   * The font is proportional, so columns of text do not line up. The
    ///     pages use lists, not tables.
    ///   * There is exactly ONE button. Its caption is ours to choose and its
    ///     result comes back through a callback, which is what turns it into
    ///     NEXT and makes the whole manual readable with one key.
    ///
    /// WHY THE PAGING IS DONE THIS WAY
    ///
    /// The callback fires while the screen it belongs to is closing. Opening
    /// the next page from inside it re-enters the GUI stack during a teardown,
    /// so the next page is queued onto the game thread instead and opens on the
    /// following frame. It looks identical and it does not fight the screen
    /// manager.
    /// </summary>
    public static class ManualScreen
    {
        /// <summary>Shown as the window's title.</summary>
        private const string ScreenTitle = "Procedural Systems";

        /// <summary>
        /// Where this player's manual state lives: whether they have turned the
        /// automatic opening off, and which worlds they have already seen it in.
        ///
        /// LOCAL storage, not world storage. This is a per-person preference,
        /// not a property of the world: on a server, a hundred players share
        /// one world and each of them meets it for the first time separately,
        /// and world storage is not writable by a client at all.
        /// </summary>
        private const string StateFile = "ProcSys_manual.txt";

        private const string AutoOffMarker = "auto=off";

        // ------------------------------------------------------------------
        //  Pages
        // ------------------------------------------------------------------

        private static List<ManualText.Page> _pages;
        private static int _builtFrom = int.MinValue;

        /// <summary>
        /// The pages, rebuilt when the world they describe changes.
        ///
        /// Keyed on SystemMapData.Version, which is bumped whenever the layout
        /// is published -- including after a reseed, when every number on the
        /// first page is about a system that no longer exists.
        /// </summary>
        private static List<ManualText.Page> Pages()
        {
            int version = SystemMapData.Version;
            if (_pages == null || _builtFrom != version)
            {
                _pages = ManualText.Build(SystemMapData.Config, SystemMapData.Layout);
                _builtFrom = version;
            }
            return _pages;
        }

        /// <summary>
        /// The same pages, for the Rich HUD copy of the manual.
        ///
        /// ONE SOURCE, TWO SURFACES. The mission-screen manual and the Rich HUD
        /// one are the same twenty pages built by the same call, cached the
        /// same way and invalidated by the same layout version. A second
        /// ManualText.Build somewhere in the integration folder would be a
        /// manual that drifts from the manual.
        /// </summary>
        internal static List<ManualText.Page> CurrentPages()
        {
            return Pages();
        }

        // ------------------------------------------------------------------
        //  Opening
        // ------------------------------------------------------------------

        /// <summary>
        /// "/procsys manual", with whatever followed it.
        ///
        /// Accepts a page number, a word to look for, or on/off for the
        /// automatic opening. Anything it cannot make sense of opens the
        /// contents rather than complaining: a manual is the wrong place to be
        /// strict about spelling.
        /// </summary>
        public static void Open(string argument)
        {
            try
            {
                string arg = (argument ?? "").Trim();

                if (string.Equals(arg, "off", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(arg, "on", StringComparison.OrdinalIgnoreCase))
                {
                    bool on = arg.Length == 2;
                    SetAutoOpen(on);
                    Log.Notify(on
                        ? "The manual will open by itself in a new world."
                        : "The manual will not open by itself again. /procsys manual still works.");
                    return;
                }

                List<ManualText.Page> pages = Pages();
                int page = 0;

                // GOING BACK.
                //
                // The window Space Engineers gives a mod has exactly one
                // button, and it has to be the one that moves forward, so
                // reading a page too far meant starting again from the
                // contents and counting. These words go the other way, and
                // "next" is here as well so the pair is symmetrical rather
                // than a special case someone has to remember.
                if (IsWord(arg, "back", "prev", "previous", "b", "<"))
                {
                    Show(_current - 1);
                    return;
                }
                if (IsWord(arg, "next", "n", ">"))
                {
                    Show(_current + 1);
                    return;
                }

                if (arg.Length > 0)
                {
                    int at = ManualText.Resolve(pages, arg);
                    if (at >= 0) page = at;
                    else Log.Notify("No manual page called '" + arg + "'. Here is the contents.");
                }

                Show(page);
            }
            catch (Exception ex)
            {
                Log.Error("The manual could not be opened", ex);
            }
        }

        /// <summary>Which page is on screen, so "back" has something to go back from.</summary>
        private static int _current;

        /// <summary>Case-insensitive match against any of several spellings.</summary>
        private static bool IsWord(string arg, params string[] words)
        {
            if (string.IsNullOrEmpty(arg)) return false;
            for (int i = 0; i < words.Length; i++)
                if (string.Equals(arg, words[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>Draw one page, with the button wired to the next.</summary>
        private static void Show(int index)
        {
            List<ManualText.Page> pages = Pages();
            if (pages == null || pages.Count == 0) return;
            if (index < 0) index = 0;
            if (index >= pages.Count) index = pages.Count - 1;

            ManualText.Page page = pages[index];
            int last = pages.Count - 1;
            bool more = index < last;
            _current = index;

            // The objective line is the only other piece of chrome this window
            // has, and it was carrying the page number and the title with room
            // to spare. It carries the way back as well now, on the pages where
            // there is one to go to.
            string objective = "Page " + index + " of " + last + "   " + page.Title +
                               (index > 0 ? "   (back: /procsys manual back)" : "");
            string caption = more ? "NEXT  >" : "CLOSE";

            int next = index + 1;

            MyAPIGateway.Utilities.ShowMissionScreen(
                ScreenTitle,
                "",                    // blanks the "Current objective: " default
                objective,
                page.Body,
                result =>
                {
                    // OK is the button; anything else is the X or Escape, and
                    // both of those mean stop.
                    if (result != ResultEnum.OK || !more) return;
                    Queue(next);
                },
                caption);
        }

        /// <summary>
        /// Open a page on the NEXT frame.
        ///
        /// See the class note: the callback runs while its own screen is being
        /// torn down, and opening another one from inside that is how a mod
        /// ends up with two screens fighting over the top of the stack.
        /// </summary>
        private static void Queue(int index)
        {
            try
            {
                MyAPIGateway.Utilities.InvokeOnGameThread(() =>
                {
                    try { Show(index); }
                    catch (Exception ex) { Log.Error("The next manual page threw", ex); }
                });
            }
            catch (Exception ex)
            {
                Log.Error("Could not queue the next manual page", ex);
            }
        }

        // ------------------------------------------------------------------
        //  Opening it by itself, once per world
        // ------------------------------------------------------------------

        /// <summary>
        /// Show the manual if this player has not seen it in this world.
        ///
        /// Called from the session component once the world is actually up.
        /// Marks the world as seen BEFORE opening: if the screen throws for any
        /// reason, the player gets one failed attempt rather than one on every
        /// load forever.
        /// </summary>
        public static void ShowOnceForThisWorld()
        {
            try
            {
                string key = WorldKey();
                if (key == null) return;

                List<string> seen = ReadState();
                if (seen.Contains(AutoOffMarker)) return;
                if (seen.Contains(key)) return;

                seen.Add(key);
                WriteState(seen);

                Log.Info("First time in this world for this player: opening the manual. " +
                         "/procsys manual off turns this off.");
                Show(0);
            }
            catch (Exception ex)
            {
                Log.Error("The first-visit manual check failed. Nothing else is affected.", ex);
            }
        }

        /// <summary>
        /// What counts as "this world" for the purpose of showing the manual
        /// once.
        ///
        /// The seed and the world's name together. Neither alone is enough and
        /// the pair is not perfect either, and both failure modes are harmless
        /// by design: two different worlds built from the same seed with the
        /// same name are the same system, so seeing the manual once across them
        /// is right; renaming a world shows it once more, which is a page of
        /// text, not a problem.
        ///
        /// There is nothing better available. A world has no id a client can
        /// read, and anything the server could mint would have to be persisted
        /// and synced to solve a problem this size.
        /// </summary>
        private static string WorldKey()
        {
            try
            {
                SystemLayout layout = SystemMapData.Layout;
                if (layout == null) return null;

                string name = MyAPIGateway.Session != null && MyAPIGateway.Session.Name != null
                    ? MyAPIGateway.Session.Name
                    : "";

                var clean = new StringBuilder();
                for (int i = 0; i < name.Length && clean.Length < 40; i++)
                {
                    char c = name[i];
                    if (char.IsLetterOrDigit(c)) clean.Append(c);
                }

                return layout.Seed + "-" + clean;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static void SetAutoOpen(bool on)
        {
            try
            {
                List<string> state = ReadState();
                state.Remove(AutoOffMarker);
                if (!on) state.Add(AutoOffMarker);
                WriteState(state);
            }
            catch (Exception ex)
            {
                Log.Error("Could not save the manual preference", ex);
            }
        }

        private static List<string> ReadState()
        {
            var lines = new List<string>();
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInLocalStorage(StateFile, typeof(ManualScreen)))
                    return lines;

                using (TextReader reader =
                       MyAPIGateway.Utilities.ReadFileInLocalStorage(StateFile, typeof(ManualScreen)))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        line = line.Trim();
                        if (line.Length > 0) lines.Add(line);
                    }
                }
            }
            catch (Exception ex)
            {
                // A state file that cannot be read means the manual opens once
                // more than it should. Not worth a warning to the player.
                Log.Debug("Could not read the manual state file: " + ex.Message);
            }
            return lines;
        }

        private static void WriteState(List<string> lines)
        {
            try
            {
                // Bounded. A player who starts hundreds of worlds should not
                // grow a file forever, and the oldest entries are the ones
                // least likely to be loaded again.
                const int keep = 200;
                if (lines.Count > keep) lines.RemoveRange(0, lines.Count - keep);

                using (TextWriter writer =
                       MyAPIGateway.Utilities.WriteFileInLocalStorage(StateFile, typeof(ManualScreen)))
                {
                    for (int i = 0; i < lines.Count; i++) writer.WriteLine(lines[i]);
                    writer.Flush();
                }
            }
            catch (Exception ex)
            {
                Log.Error("Could not write the manual state file", ex);
            }
        }
    }

    /// <summary>
    /// Wires the manual to the chat command, and opens it on a player's first
    /// visit to a world.
    ///
    /// ITS OWN COMPONENT, like the map's terminal controls and the touch gate.
    /// Everything in Integration/ names GUI types and can only exist with the
    /// game running, so none of it is reachable from the tested half of the
    /// mod; each piece registers itself instead.
    /// </summary>
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class ManualScreenComponent : MySessionComponentBase
    {
        /// <summary>
        /// How long after the layout is known before the manual may appear.
        ///
        /// A hundred and eighty ticks is three seconds. The moment a world
        /// finishes loading is the worst possible time to put a window in
        /// front of somebody: the game is still streaming, the respawn screen
        /// may still be up, and a screen opened into that is a screen that
        /// looks like it crashed the game.
        /// </summary>
        private const int SettleTicks = 180;

        private int _ticks;
        private int _readySince = -1;
        private bool _done;

        public override void LoadData()
        {
            try
            {
                // A dedicated server has no screen to draw on and no player to
                // draw it for. Leaving the hook null there means the command
                // says so instead of opening a window into the void.
                if (MyAPIGateway.Utilities != null && MyAPIGateway.Utilities.IsDedicated)
                {
                    _done = true;
                    return;
                }

                ManualHook.Open = ManualScreen.Open;
            }
            catch (Exception ex)
            {
                Log.Error("The manual could not be registered. /procsys manual will say so.", ex);
            }
        }

        protected override void UnloadData()
        {
            ManualHook.Open = null;
        }

        public override void UpdateAfterSimulation()
        {
            if (_done) return;

            // Once a second is far more often than a once-per-world check
            // needs, and it costs a null test.
            if (++_ticks % 60 != 0) return;

            try
            {
                if (MyAPIGateway.Session == null || MyAPIGateway.Session.Player == null) return;
                if (SystemMapData.Layout == null) return;

                if (_readySince < 0) _readySince = _ticks;
                if (_ticks - _readySince < SettleTicks) return;

                _done = true;
                ManualScreen.ShowOnceForThisWorld();
            }
            catch (Exception ex)
            {
                _done = true;
                Log.Error("The manual's first-visit check failed", ex);
            }
        }
    }
}
