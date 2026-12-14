using System;
using System.Collections.Generic;
using System.Text;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  HudModel - what the Rich HUD terminal shows, and when.
    //
    //  PURE. No game references, no Rich HUD references. Like Scheduler
    //  and Ledger, this is the half of the feature that can be tested in
    //  a harness; GameBridge does the drawing and nothing else.
    //
    //  WHY THE TERMINAL RUNS COMMANDS RATHER THAN READING STATE.
    //
    //  The obvious design is for each page to reach into the director and
    //  format what it finds. That would be a second way to ask every
    //  question the mod already answers - a second set of formatting, a
    //  second set of permission decisions, and a second place for the two
    //  to disagree. The mod already has sixty-one commands that produce
    //  exactly this text, and Commands.Execute already applies admin
    //  gating through the bridge.
    //
    //  So a page is a COMMAND plus a title. The terminal runs it as the
    //  local player and shows the result. An admin sees admin output
    //  because Execute checked, not because this file did. A command that
    //  gains a new line gains it in the terminal on the same build. There
    //  is no second implementation to keep in step, which is the whole
    //  point.
    //
    //  WHAT THIS FILE DECIDES.
    //
    //  Which pages a given player should see - with the mod switched off,
    //  thirteen pages of empty tables tell them less than two that say so -
    //  in what order, and how the text is wrapped and capped for a panel
    //  that scrolls but should not have to scroll for a mile.
    // ==================================================================

    /// <summary>One page in the terminal: a title, and the command behind it.</summary>
    public class HudPageSpec
    {
        /// <summary>Stable identifier. Used to address the page for updates,
        /// and NOT shown to the player - renaming a page must not orphan it.</summary>
        public string Key = "";

        /// <summary>What the player sees in the page list.</summary>
        public string Title = "";

        /// <summary>The line handed to Commands.Execute, prefix included.</summary>
        public string Command = "";

        /// <summary>One line under the title, explaining what the page is.</summary>
        public string Subheader = "";

        /// <summary>True when the command behind it is admin-gated. The page
        /// is still offered - Execute decides - but it is marked so a
        /// non-admin is not left wondering why it says no.</summary>
        public bool AdminOnly;

        public HudPageSpec() { }

        public HudPageSpec(string key, string title, string command, string subheader,
                           bool adminOnly = false)
        {
            Key = key;
            Title = title;
            Command = command;
            Subheader = subheader;
            AdminOnly = adminOnly;
        }
    }

    public static class HudModel
    {
        /// <summary>Characters per line before wrapping. The terminal panel is
        /// resizable, so this is a readable default rather than a measurement.</summary>
        public const int DefaultWidth = 92;

        /// <summary>Lines kept per page. A page is a readout, not a log file;
        /// past this the panel is slower to build than it is useful to read.</summary>
        public const int MaxLines = 400;

        /// <summary>Seconds between refreshes while the menu is open. Every
        /// refresh runs a command, so this is deliberately not per-frame.</summary>
        public const double DefaultRefreshSeconds = 2.0;

        /// <summary>
        /// The pages this player should be offered.
        ///
        /// Ordered by how often a player wants them, not by how the mod is
        /// built: what is happening around me, then what I own, then the
        /// world, then the machinery.
        /// </summary>
        public static List<HudPageSpec> Pages(EncounterConfig cfg, bool isAdmin)
        {
            var pages = new List<HudPageSpec>();
            if (cfg == null) return pages;

            pages.Add(new HudPageSpec("howto", "Getting started", "/hope howto",
                "What this mod does, and the short path into it"));

            // SECOND, deliberately, and above everything except the
            // introduction. This is the page somebody opens when they think
            // the mod is broken, and the whole lesson of /hope diag is that
            // a player who cannot find the answer assumes there is not one.
            // Burying it under fifteen tables would undo that.
            pages.Add(new HudPageSpec("diag", "Diagnosis", "/hope diag",
                "Why nothing is spawning - attempts, refusals and the reason for each"));

            pages.Add(new HudPageSpec("version", "Version", "/hope version",
                "Build, run context, and what is switched on"));

            // With the master switch off nothing is spawning, trading or
            // being policed, so every page below would be an empty table
            // with no explanation. Two pages that still tell the truth is a
            // better answer than fifteen that quietly say nothing.
            if (!cfg.Enabled)
            {
                pages.Add(new HudPageSpec("status", "Status", "/hope status",
                    "The mod is switched off in this world", true));
                return pages;
            }

            pages.Add(new HudPageSpec("traffic", "Traffic", "/hope traffic",
                "What is in the air right now, and how high"));

            pages.Add(new HudPageSpec("ships", "Encounters", "/hope ships",
                "Every encounter this world is currently holding"));

            pages.Add(new HudPageSpec("stores", "Stations", "/hope stores",
                "Trading posts in range, and what they are short of"));

            pages.Add(new HudPageSpec("market", "Market", "/hope market",
                "What the nearest station will buy and sell today"));

            pages.Add(new HudPageSpec("balance", "Balance", "/hope balance",
                "Your holdings, and what the rigs are earning"));

            pages.Add(new HudPageSpec("rigs", "Rigs", "/hope rigs",
                "Registered mining rigs and their share of each issuance"));

            pages.Add(new HudPageSpec("ledger", "Ledger", "/hope ledger",
                "The hash-chained record of every transaction"));

            pages.Add(new HudPageSpec("shops", "Shops", "/hope shops",
                "Player shops, what they trade, and how far away they are"));

            pages.Add(new HudPageSpec("deals", "Deals", "/hope deals",
                "Where the same goods are worth more, best margin first"));

            if (cfg.Crime != null && cfg.Crime.Enabled)
            {
                pages.Add(new HudPageSpec("record", "Record", "/hope record",
                    "Heat, offences, and who is currently looking for you"));

                pages.Add(new HudPageSpec("jobs", "Jobs", "/hope jobs",
                    "Contracts on offer, and what they pay"));
            }

            pages.Add(new HudPageSpec("factions", "Factions", "/hope factions",
                "Who runs what, who is at war, and where you stand"));

            // The two settings pages. Offered to EVERYONE, not gated on
            // isAdmin - a first draft gated them here and HudTest caught
            // it, which is the test doing exactly its job. The rule this
            // file already settled is that Commands.Execute decides who may
            // run what, in one place, and a second permission check here
            // would be a second place for the two to disagree. A player
            // without rights sees the page and Execute tells them so.
            //
            // Read-only views, deliberately. Rich HUD gets a SECOND FACE on
            // a command anyone can type, never a control that exists only
            // here - Rich HUD Master is a separate subscription most
            // subscribers do not have, and a setting reachable only through
            // it would be a setting most of them cannot reach at all.
            pages.Add(new HudPageSpec("difficulty", "Difficulty", "/hope difficulty",
                "Grace period, hunter cap, and whether armed spawns are paused"));

            pages.Add(new HudPageSpec("notices", "Notices", "/hope notices",
                "How much this mod is allowed to say on screen"));

            pages.Add(new HudPageSpec("staff", "Crew", "/hope staff",
                "People aboard the things you have found"));

            pages.Add(new HudPageSpec("word", "Word going round", "/hope word",
                "What the staff are saying. None of it is checked"));

            pages.Add(new HudPageSpec("reach", "Reach", "/hope reach",
                "How far the mod thinks you can travel, and what set that"));

            pages.Add(new HudPageSpec("flags", "Story flags", "/hope flags",
                "World state that decides what unlocks next"));

            pages.Add(new HudPageSpec("mods", "Compatibility", "/hope mods",
                "What else is loaded, and what this mod does about it"));

            // The machinery. Offered to everyone because Execute is what
            // enforces the gate - a non-admin gets the refusal, not a
            // missing page, and that is a clearer answer than silence.
            pages.Add(new HudPageSpec("status", "Status", "/hope status",
                "Scheduler counts and budget occupancy", true));

            pages.Add(new HudPageSpec("selftest", "Self test", "/hope selftest",
                "Every game API the mod touches, probed", true));

            // An admin-gated page is still listed for everybody, because
            // Execute is what enforces the gate and its refusal is a
            // clearer answer than a page that is simply not there. Saying
            // so up front is the difference between a refusal and a bug.
            if (!isAdmin)
                for (int i = 0; i < pages.Count; i++)
                    if (pages[i].AdminOnly)
                        pages[i].Subheader += " - needs admin";

            return pages;
        }

        /// <summary>
        /// The page a player lands on. Not the first page in the list: the
        /// first thing somebody opening a settings menu wants is usually to
        /// find out what any of this is.
        /// </summary>
        public static string LandingKey { get { return "howto"; } }

        /// <summary>
        /// Look a page up by key. Returns null rather than throwing, because
        /// a key can outlive a config change that removed its page.
        /// </summary>
        public static HudPageSpec Find(IList<HudPageSpec> pages, string key)
        {
            if (pages == null || key == null) return null;
            for (int i = 0; i < pages.Count; i++)
            {
                var p = pages[i];
                if (p != null && string.Equals(p.Key, key, StringComparison.Ordinal)) return p;
            }
            return null;
        }

        /// <summary>
        /// Wrap to a column, preserving the blank lines and leading indent
        /// that the command output uses to mean something. A table that has
        /// been re-flowed is not a table any more, so a line that is already
        /// short enough is passed through untouched.
        /// </summary>
        public static string Wrap(string text, int width)
        {
            if (text == null) return "";
            if (width < 20) width = 20;

            var outp = new StringBuilder();
            var lines = text.Replace("\r\n", "\n").Split('\n');

            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) outp.Append('\n');
                WrapLine(outp, lines[i], width);
            }
            return outp.ToString();
        }

        private static void WrapLine(StringBuilder outp, string line, int width)
        {
            if (line.Length <= width) { outp.Append(line); return; }

            // Continuations line up under the original indent, so a wrapped
            // row still reads as one row rather than as a new entry.
            int indent = 0;
            while (indent < line.Length && line[indent] == ' ') indent++;
            if (indent > width / 2) indent = width / 2;
            string pad = new string(' ', indent);

            int start = 0;
            bool first = true;
            while (true)
            {
                if (!first) outp.Append('\n').Append(pad);

                int room = width - (first ? 0 : indent);
                if (room < 8) room = 8;

                int remaining = line.Length - start;
                if (remaining <= room)
                {
                    outp.Append(line, start, remaining);
                    return;
                }

                // Break on the last space that fits; if there is none, the
                // token is longer than the panel and gets cut mid-word,
                // which is better than running off the edge.
                int limit = start + room;
                int brk = -1;
                for (int i = limit; i > start; i--)
                    if (line[i] == ' ') { brk = i; break; }
                if (brk <= start) brk = limit;

                outp.Append(line, start, brk - start);

                start = brk;
                while (start < line.Length && line[start] == ' ') start++;
                if (start >= line.Length) return;
                first = false;
            }
        }

        /// <summary>
        /// Cap a page at MaxLines and say so. Silently truncating a readout
        /// is how somebody concludes the mod has lost half their ledger.
        /// </summary>
        public static string Cap(string text, int maxLines)
        {
            if (text == null) return "";
            if (maxLines < 1) maxLines = 1;

            var lines = text.Replace("\r\n", "\n").Split('\n');
            if (lines.Length <= maxLines) return text;

            var outp = new StringBuilder();
            for (int i = 0; i < maxLines; i++)
            {
                if (i > 0) outp.Append('\n');
                outp.Append(lines[i]);
            }
            outp.Append("\n\n... ").Append(lines.Length - maxLines)
                .Append(" more lines. The chat command shows all of it.");
            return outp.ToString();
        }

        /// <summary>Wrap and cap in the order that makes the cap mean lines
        /// the player would actually see.</summary>
        public static string Render(string text, int width, int maxLines)
        {
            return Cap(Wrap(text, width), maxLines);
        }

        /// <summary>
        /// Whether to rebuild the open page.
        ///
        /// A closed menu refreshes nothing at all: every refresh runs a
        /// command, and a command that scans stores is not free. This is the
        /// difference between a terminal page and a per-frame HUD element,
        /// and it is why the pages can afford to be this rich.
        /// </summary>
        public static bool ShouldRefresh(bool menuOpen, double now, double lastRefresh,
                                         double intervalSeconds)
        {
            if (!menuOpen) return false;
            if (intervalSeconds <= 0.0) return true;
            if (lastRefresh <= 0.0) return true;
            if (now < lastRefresh) return true;          // clock went backwards
            return now - lastRefresh >= intervalSeconds;
        }

        /// <summary>
        /// What a page shows before its command has ever run, and after one
        /// throws. A blank panel is indistinguishable from a broken one.
        /// </summary>
        public static string Placeholder(HudPageSpec page)
        {
            if (page == null) return "No page.";
            return "Reading " + page.Command + " ...";
        }

        public static string Failure(HudPageSpec page, string message)
        {
            string cmd = page == null ? "the command" : page.Command;
            return cmd + " could not be read.\n\n" + (message ?? "No reason given.") +
                   "\n\nRun it in chat to see the full error.";
        }
    }

    // ==================================================================
    //  Abandoned - the replies nobody is waiting for any more.
    //
    //  THIS IS THE CHAT SPAM. Not the notifications, which have had a
    //  mute for several versions; the ANSWERS.
    //
    //  A Rich HUD page asks the server for its text every two seconds
    //  while the menu is open, and gives up after six. Giving up cleared
    //  the slot that said "a page is waiting for this" - and then the
    //  reply arrived anyway, found nothing waiting, and was shown in
    //  chat instead. A full command output: a market listing, a contract
    //  board, thirty lines of it.
    //
    //  Once a server is lagging, a request every two seconds abandoned
    //  after six produces a QUEUE of those, and they all land in chat.
    //
    //  And /hope quiet cannot touch any of it, because command replies
    //  are deliberately never muted - muting somebody's own answers
    //  would be a worse bug than this one. So this was chat spam with no
    //  off switch, which is precisely what people were reporting.
    //
    //  The fix is to remember that we gave up. A reply we asked for and
    //  stopped waiting for is DISCARDED, not shouted. The memory is time
    //  bounded, because a reply the server never sent must not leave a
    //  swallow armed forever - the next thing it ate would be the
    //  player's own typed command, and a command that answers nothing is
    //  how this whole class of bug feels from the outside.
    // ==================================================================
    public static class Abandoned
    {
        /// <summary>How long a given-up request stays remembered. Long
        /// enough to cover the slow reply that caused the timeout,
        /// short enough that a reply which never comes cannot swallow
        /// something a player typed a minute later.</summary>
        public const double GraceSeconds = 30.0;

        /// <summary>Forget the ones too old to be waiting for. Returns
        /// how many are still live.</summary>
        public static int Prune(List<double> abandonedAt, double now, double grace)
        {
            if (abandonedAt == null) return 0;
            for (int i = abandonedAt.Count - 1; i >= 0; i--)
            {
                if (now - abandonedAt[i] > grace) abandonedAt.RemoveAt(i);
            }
            return abandonedAt.Count;
        }

        /// <summary>
        /// Should this reply be swallowed rather than put in chat?
        ///
        /// Consumes one remembered abandonment when it says yes, so two
        /// late replies need two abandonments. One give-up must not
        /// silence every answer that follows it.
        /// </summary>
        public static bool ShouldSwallow(List<double> abandonedAt, double now, double grace)
        {
            if (Prune(abandonedAt, now, grace) == 0) return false;

            // The OLDEST one, because replies come back in the order they
            // were asked for.
            abandonedAt.RemoveAt(0);
            return true;
        }
    }
}
