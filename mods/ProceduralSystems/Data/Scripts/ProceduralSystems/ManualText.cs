using System;
using System.Collections.Generic;
using System.Text;

namespace ProceduralSystems
{
    /// <summary>
    /// THE IN-GAME MANUAL, AS TEXT.
    ///
    /// WHY THIS EXISTS
    ///
    /// The complete manual is MANUAL.txt in the mod folder: two thousand lines,
    /// every setting, every edge case. Nobody reads it. Not because it is bad
    /// but because reading it means alt-tabbing out of a game, finding a mod
    /// folder inside AppData, and opening a text file -- three steps, each of
    /// which loses most of the people who started. A feature nobody can find
    /// is not a feature, and the mod had reached seventeen chat commands, a
    /// terminal settings menu and an LCD map that were documented only there.
    ///
    /// So the essentials live here, in the game, on a screen the player can
    /// open with one command and page through with one key.
    ///
    /// WHAT IS HERE AND WHAT IS NOT
    ///
    /// This is the player's manual, not the reference. Everything you would
    /// want in your first few hours, plus a tour of the settings people
    /// actually change. It deliberately does NOT reproduce the full config
    /// reference: those settings are edited far better by the Rich HUD menu,
    /// which shows each one with its range and its tooltip, and by the file
    /// itself, and a small scrolling window is the worst of the three places
    /// to read them.
    ///
    /// FRAMEWORK-FREE, ON PURPOSE
    ///
    /// Nothing in this file names a Space Engineers type. It takes the config
    /// and the layout and returns pages of text, which is why the offline
    /// regression can check every page: that no line is too wide to read, that
    /// no page is longer than the window, that the contents match the pages
    /// that exist, and that no command exists which the manual never mentions.
    /// The half that opens a window lives in Integration/ManualScreen.cs.
    ///
    /// EVERY NUMBER IS DERIVED
    ///
    /// Planet counts, sizes, orbit spacing, moon limits, belt sizes, day
    /// lengths, the stock-planet switch and the list of this edition's own
    /// worlds are all read from the live config. A manual that quotes the
    /// defaults is wrong for everybody who changed one, and wrong for the
    /// vanilla edition the moment it ships different ones.
    /// </summary>
    public static class ManualText
    {
        /// <summary>
        /// Where lines are wrapped.
        ///
        /// THE DESCRIPTION BOX IS 0.50 NORMALISED UNITS WIDE, read out of
        /// MyGuiScreenText's static constructor, in a proportional font, so
        /// the exact character count depends on the player's resolution, UI
        /// scale and which letters they are looking at. There is no honest
        /// exact answer, so this is set narrow enough to be safe on the small
        /// end rather than tuned to look full on one machine.
        ///
        /// If it ever needs retuning, this constant and the one below are the
        /// only two places to change, and regress/Manual.cs enforces both.
        /// </summary>
        public const int WrapColumns = 52;

        /// <summary>
        /// Lines per page.
        ///
        /// About sixteen are visible at once (a 0.44-tall box) and the box
        /// scrolls, so a little over is fine and a lot over means somebody
        /// misses the end of a page without knowing there was one.
        /// </summary>
        public const int MaxLinesPerPage = 18;

        /// <summary>
        /// Pages that ran over the cap, named, for the log.
        ///
        /// THE CAP WAS A COMMENT AND NOTHING ELSE. Page.Body carries the words
        /// "Never longer than MaxLinesPerPage" and nothing counted, so a page
        /// that grew past it simply lost its last lines off the bottom of a
        /// window that cannot be resized -- silently. Adding two sentences to
        /// ORE took it from sixteen lines to twenty-three, and that is exactly
        /// how it would have shipped.
        ///
        /// This truncates nothing. The page still renders; whoever reads the
        /// log finds out which page to shorten.
        /// </summary>
        public static readonly List<string> Overlong = new List<string>();

        private static void CheckLength(Page p)
        {
            if (p == null || string.IsNullOrEmpty(p.Body)) return;
            int lines = 1;
            for (int i = 0; i < p.Body.Length; i++) if (p.Body[i] == '\n') lines++;
            if (lines <= MaxLinesPerPage) return;
            Overlong.Add(p.Title + " (" + lines + ")");
        }

        /// <summary>One screen of the manual.</summary>
        public class Page
        {
            /// <summary>Shown in the screen's objective line, not in the body.</summary>
            public string Title;

            /// <summary>The body, already wrapped. Never longer than MaxLinesPerPage.</summary>
            public string Body;

            /// <summary>
            /// Words that jump here from the command line, lower case.
            /// The title's own words are added automatically.
            /// </summary>
            public string[] Keywords;
        }

        // ------------------------------------------------------------------
        //  Building
        // ------------------------------------------------------------------

        /// <summary>
        /// Every page, in reading order, with the contents page first.
        ///
        /// <paramref name="cfg"/> may be null on a client that has not been
        /// sent the config yet; the pages then describe the mod rather than
        /// this world, which is better than refusing to open.
        /// </summary>
        public static List<Page> Build(ValidatedConfig cfg, SystemLayout layout)
        {
            var pages = new List<Page>();

            pages.Add(null);                    // placeholder: contents needs the rest first
            pages.Add(WhatHappened(cfg, layout));
            pages.Add(FindingYourWay());
            pages.Add(CommandsLooking());
            pages.Add(CommandsFinding());
            pages.Add(CommandsMarkers());
            pages.Add(CommandsRest());
            pages.Add(EveryCommand());
            pages.Add(Ore());
            pages.Add(Worlds(cfg));
            pages.Add(MapOnAnyLcd());
            pages.Add(MapAiming());
            pages.Add(Water());
            pages.Add(HoloPage(cfg));
            pages.Add(OtherPlanetMods(cfg));
            pages.Add(RealSolarSystems());
            pages.Add(Multiplayer());
            pages.Add(SettingsWhere());
            pages.Add(SettingsCommon(cfg));
            pages.Add(SettingsMore(cfg));
            pages.Add(Trouble());

            pages[0] = Contents(pages);
            // EVERY PAGE, ONCE THE LIST IS FINISHED. The only place that knows
            // all of them. See CheckLength.
            Overlong.Clear();
            for (int i = 0; i < pages.Count; i++) CheckLength(pages[i]);
            if (Overlong.Count > 0)
                Log.Info("manual: page(s) over " + MaxLinesPerPage + " lines: "
                       + string.Join(", ", Overlong));
            return pages;
        }

        /// <summary>
        /// Which page a word means, or -1.
        ///
        /// Numbers first, so "/procsys manual 7" is always page 7 even if some
        /// page title happens to contain a 7. Then keywords, then any word of
        /// a title. Prefix matching last, so "com" finds the commands rather
        /// than nothing.
        /// </summary>
        public static int Resolve(List<Page> pages, string word)
        {
            if (pages == null || string.IsNullOrEmpty(word)) return -1;

            int n;
            if (int.TryParse(word, out n))
                return (n >= 0 && n < pages.Count) ? n : -1;

            string w = word.Trim().ToLowerInvariant();

            for (int i = 0; i < pages.Count; i++)
            {
                Page p = pages[i];
                if (p == null) continue;
                if (p.Keywords != null)
                    for (int k = 0; k < p.Keywords.Length; k++)
                        if (p.Keywords[k] == w) return i;
            }

            for (int i = 0; i < pages.Count; i++)
                if (pages[i] != null && pages[i].Title.ToLowerInvariant().Contains(w))
                    return i;

            return -1;
        }

        // ------------------------------------------------------------------
        //  The pages
        // ------------------------------------------------------------------

        private static Page Contents(List<Page> pages)
        {
            var b = new Builder();

            // NO HEADER LINE. It was "Jump with /procsys manual <number>:",
            // and it fitted until an eighteenth page was added -- at which
            // point the last entry in the contents was the one nobody could
            // see, which is the exact failure this page exists to prevent.
            //
            // The instruction moved into the TITLE, which the mission screen
            // draws in its own objective line above the text box. That line
            // was already there and was already ours; it just was not being
            // used for anything.

            // ONE COLUMN WHILE IT FITS, TWO WHEN IT DOES NOT.
            //
            // The single column was exactly full at eighteen pages, which meant
            // the next page anyone added pushed the last entry off the bottom
            // of the box -- and the entry that goes missing is always the newest
            // one, which is the one nobody yet knows to look for. That is the
            // failure this page exists to prevent, so it now folds instead of
            // overflowing, and keeps folding up to thirty-six pages.
            var titles = new List<string>();
            var numbers = new List<int>();
            for (int i = 1; i < pages.Count; i++)
            {
                if (pages[i] == null) continue;
                numbers.Add(i);
                titles.Add(pages[i].Title);
            }

            if (titles.Count <= MaxLinesPerPage)
            {
                for (int i = 0; i < titles.Count; i++)
                    b.Raw(Pad(numbers[i].ToString(), 3) + titles[i]);
            }
            else
            {
                // Left column takes the first half, so reading down the left and
                // then down the right is still reading in page order.
                int rows = (titles.Count + 1) / 2;
                for (int r = 0; r < rows; r++)
                {
                    string line = Pad(numbers[r].ToString(), 3) + Fit(titles[r], ColumnWidth);
                    int right = r + rows;
                    if (right < titles.Count)
                        line = line + "  " + Pad(numbers[right].ToString(), 3) +
                               Fit(titles[right], ColumnWidth);
                    b.Raw(line.TrimEnd());
                }
            }

            return new Page
            {
                Title = "CONTENTS   /procsys manual <n> to jump",
                Body = b.Text2(),
                Keywords = new[] { "contents", "index", "list", "help" }
            };
        }

        private static Page WhatHappened(ValidatedConfig cfg, SystemLayout layout)
        {
            var b = new Builder();

            if (layout != null)
            {
                int moons = 0, exotic = 0;
                if (layout.Planets != null)
                {
                    for (int i = 0; i < layout.Planets.Count; i++)
                    {
                        PlanetSpec p = layout.Planets[i];
                        if (p == null) continue;
                        if (p.IsExotic) exotic++;
                        else if (p.IsMoon) moons++;
                    }
                    int primaries = layout.Planets.Count - moons - exotic;
                    b.Text("This world's system was built from seed " + layout.Seed +
                           ": " + primaries + " planets, " + moons + " moons" +
                           (layout.Belts != null && layout.Belts.Count > 0
                                ? ", " + layout.Belts.Count + " belts and rings" : "") +
                           (layout.Star != null ? ", and a star" : "") + ".");
                }
            }
            else
            {
                b.Text("On the first load of a world this mod generates a whole " +
                       "solar system from the world's seed and spawns it.");
            }

            b.Blank();
            b.Text("The same seed always builds the same system, on any " +
                   "machine. It is then saved. Reloading never moves a planet " +
                   "and never makes a second one.");
            b.Blank();
            b.Text("Nothing about your world is taken over. There are no " +
                   "required mods, nothing is force-subscribed, and every " +
                   "integration is optional.");
            b.Blank();
            b.Text("Belts and rings fill in over the first minute or so, a " +
                   "few rocks at a time, so the game does not stall.");
            b.Blank();
            // A player whose first sight of the mod is a lumpy grey lump in a
            // moon orbit reads this page, not the settings reference.
            b.Text("Some planets keep a captured rock instead of a moon. It " +
                   "is a real asteroid with no gravity at all, so you land " +
                   "on it with thrusters.");

            return new Page
            {
                Title = "WHAT JUST HAPPENED",
                Body = b.Text2(),
                Keywords = new[] { "start", "first", "seed", "what" }
            };
        }

        private static Page FindingYourWay()
        {
            var b = new Builder();
            b.Text("Every body has a GPS marker, so the system is already on " +
                   "your HUD. Four commands cover most of what you need:");
            b.Blank();
            b.Cmd("/procsys nearest", "what you are closest to, and what it is like");
            b.Cmd("/procsys map", "the whole system, ordered outward");
            b.Cmd("/procsys find ice", "the nearest body carrying something");
            b.Cmd("/procsys travel <name>", "how far, and how long the burn takes");
            b.Blank();
            b.Text("Partial names work everywhere a name is asked for.");

            return new Page
            {
                Title = "FINDING YOUR WAY",
                Body = b.Text2(),
                Keywords = new[] { "gps", "start", "navigate", "markers" }
            };
        }

        private static Page CommandsLooking()
        {
            var b = new Builder();
            b.Text("Every command starts with /procsys. Add help to any of " +
                   "them for detail: /procsys help find");
            b.Blank();
            b.Cmd("map", "every body, ordered outward from the centre");
            b.Cmd("status", "the same, plus whether each one actually spawned");
            b.Cmd("info [name]", "gravity, air, ice, day length. Nearest if no name");
            b.Cmd("nearest", "info on whatever is closest to you");
            b.Cmd("start", "the best body to start on, and why");
            b.Cmd("travel <name> [m/s]", "distance and burn time. Speed defaults to 100");

            return new Page
            {
                Title = "COMMANDS: LOOKING",
                Body = b.Text2(),
                Keywords = new[] { "commands", "map", "info", "nearest", "travel", "status" }
            };
        }

        private static Page CommandsFinding()
        {
            var b = new Builder();
            b.Cmd("ores [name]", "what a world carries, and how deep it starts");
            b.Cmd("find <ore>", "nearest body with it, distance and bearing");
            b.Blank();
            b.Text("find takes loose spellings: fe, au, plat all work. It also " +
                   "takes traits rather than ores:");
            b.Blank();
            b.Raw("  breathable   airless   ice   lakes");
            b.Blank();
            b.Text("Worth knowing before you go looking: vanilla Space " +
                   "Engineers puts uranium on no planet at all, and platinum " +
                   "on only three.");

            return new Page
            {
                Title = "COMMANDS: FINDING",
                Body = b.Text2(),
                Keywords = new[] { "find", "ores", "search" }
            };
        }

        private static Page CommandsMarkers()
        {
            var b = new Builder();
            b.Text("A full system is around two dozen GPS markers. Both of " +
                   "these are per player and are remembered.");
            b.Blank();
            b.Cmd("gps", "resync your markers if any went missing");
            b.Cmd("gps moons off", "hide a category. planets, moons, belts, star, all");
            b.Cmd("theme <name>", "marker colours: temperature, biome, or mono");
            b.Cmd("theme mono #44ff88", "mono takes your own hex colour");
            b.Blank();
            b.Text("Hiding moons alone usually halves the clutter. A black " +
                   "hole keeps its marker whatever else you turn off.");

            return new Page
            {
                Title = "COMMANDS: MARKERS",
                Body = b.Text2(),
                Keywords = new[] { "gps", "theme", "markers", "colours", "colors" }
            };
        }

        private static Page CommandsRest()
        {
            var b = new Builder();
            b.Cmd("seed [value]", "show the system seed, or set one for next time");
            b.Cmd("config", "where the settings file is, and what is in it");
            b.Cmd("doctor", "one answer to: is this working?");
            b.Cmd("star [clean]", "Real Stars status; clean drops orphans");
            b.Cmd("water [percent]", "sea level for the Water Mod. See page 12");
            b.Cmd("goto <name>", "teleport to a body. Admin by default");
            b.Cmd("reseed [seed]", "destroy this system and build another. Admin");
            b.Cmd("manual [page]", "this manual");
            b.Blank();
            b.Text("reseed asks twice, because it takes everything you have " +
                   "built on a planet with it.");

            return new Page
            {
                Title = "COMMANDS: THE REST",
                Body = b.Text2(),
                Keywords = new[] { "seed", "config", "doctor", "reseed", "goto", "manual", "star" }
            };
        }

        /// <summary>
        /// EVERY command and every form of it, on one page.
        ///
        /// WHY THIS EXISTS SEPARATELY from the four pages above it.
        ///
        /// Those pages teach: they group commands by what you are trying to do
        /// and explain each one in a sentence. That is the right shape for
        /// somebody who has just landed and the wrong shape for somebody who
        /// knows what they want and cannot remember the spelling. A reference
        /// has to be COMPLETE and it has to be one screen, and the teaching
        /// pages were neither -- they name the commands worth explaining, which
        /// is not the same set as the commands that exist.
        ///
        /// The sub-forms are the part that was really missing. reseed confirm,
        /// star clean, theme mono, gps &lt;category&gt; on|off and manual back are
        /// all things the mod answers to and none of them appeared in a list
        /// anywhere; you found them by reading a paragraph that happened to
        /// mention one.
        ///
        /// regress/Manual.cs checks this page against CommandHandler's own
        /// switch, so a command added without a line here fails the build
        /// rather than going unmentioned.
        /// </summary>
        private static Page EveryCommand()
        {
            var b = new Builder();

            // TWO COLUMNS AND FIFTEEN LINES, because the box shows about
            // sixteen before it scrolls. An eighteen-line version of this page
            // put "manual back" on the last line, below the fold, which is the
            // one entry a reader most needs to find and the one they would
            // never see.
            b.Raw(Pad("map", 26) + "ores [name]");
            b.Raw(Pad("survey [depth]", 26) + "start site [body]");
            b.Raw(Pad("status", 26) + "find <ore|trait>");
            b.Raw(Pad("info [name]", 26) + "travel <name> [m/s]");
            b.Raw(Pad("nearest", 26) + "water [percent]");
            b.Raw(Pad("config", 26) + "goto <name>");
            b.Raw(Pad("doctor  (= diag)", 26) + "reseed [seed]");
            b.Raw(Pad("seed [value]", 26) + "reseed confirm");
            b.Raw(Pad("help [command]  (= ?)", 26) + "star");
            b.Raw(Pad("manual <n|word>", 26) + "star radiation <n>");
            b.Raw(Pad("manual back | on|off", 26) + "star clean");
            b.Raw(Pad("start", 26) + "gps");
            b.Raw(Pad("theme <name>", 26) + "gps <what> on|off");
            // cave shares the line so the page stays fifteen lines; see above.
            // It takes the LEFT column because regress/Manual.cs recognises a
            // command by a line beginning with its name.
            // holo shares this line for the same reason cave shares its own: the page
            // has to stay short enough for the window. Left column, so Manual.cs sees it.
            b.Raw(Pad("holo [size|height|off]", 26) + "theme mono <#hex>");
            b.Raw(Pad("cave [m] [r]", 26) + "holo moons|orbits on|off");
            b.Raw("  name: temperature, biome, mono");
            b.Raw("  what: planets, moons, belts, rings, star, all");

            return new Page
            {
                Title = "EVERY COMMAND",
                Body = b.Text2(),
                Keywords = new[] { "every", "all", "reference", "commands", "list", "cheat" }
            };
        }

        private static Page Ore()
        {
            var b = new Builder();
            b.Text("Ore is read from each planet's own definition, so it is " +
                   "true for stock worlds, ours, and any planet mod you have.");
            b.Blank();
            b.Cmd("ores", "what the nearest world carries, and how deep");
            b.Cmd("find uranium", "the nearest world that has any");
            b.Cmd("survey", "what is really in the ground where you stand");
            b.Blank();
            b.Text("Depths are metres below the surface where that ore first " +
                   "appears, so 40 m means a hole, not a scan.");
            b.Blank();
            b.Text("Ore sits in deposits: fly, watch the detector, dig.");
            b.Blank();
            b.Text("With OreRandomization on, the table stops describing " +
                   "THIS world; survey reads the real voxels.");
            b.Blank();
            // ONE LINE, BECAUSE THE PAGE HAD ONE LEFT. The window is about
            // sixteen lines and scrolls to eighteen; the long version of this
            // lives in the ORES section of MANUAL.txt, where there is room.
            b.Text("No setting moves the ore TABLE -- see ORES.");

            return new Page
            {
                Title = "ORE, AND WHERE TO DIG",
                Body = b.Text2(),
                Keywords = new[] { "ore", "ores", "mining", "uranium", "platinum" }
            };
        }

        private static Page Worlds(ValidatedConfig cfg)
        {
            var b = new Builder();
            List<string> ours = OurWorlds(cfg);

            if (ours.Count > 0)
            {
                b.Text("This edition ships " + ours.Count + " worlds of its own, " +
                       "each with its own terrain, surface materials and ore:");
                b.Blank();
                b.Raw(Columns(ours, 3));
                b.Blank();
                b.Text("Each inherits its gravity and atmosphere from a stock " +
                       "planet, so nothing behaves in a way you have to relearn.");
                b.Blank();
                if (cfg != null && !cfg.IncludeStockPlanets)
                    b.Text("Stock planets are OFF by default here. Set " +
                           "IncludeStockPlanets to true to mix them back in.");
            }
            else
            {
                b.Text("This edition ships no worlds of its own. It arranges " +
                       "the stock Space Engineers planets, and any planet mods " +
                       "you have installed, into a system.");
                b.Blank();
                b.Text("That is the whole point of it: a few kilobytes of " +
                       "scripts rather than hundreds of megabytes of terrain.");
                b.Blank();
                b.Text("EarthLike, Mars, Alien, Triton and Pertam all have " +
                       "breathable air. Moon, Europa and Titan do not.");
            }

            return new Page
            {
                Title = "THE WORLDS",
                Body = b.Text2(),
                Keywords = new[] { "worlds", "planets", "archetypes", "types" }
            };
        }

        private static Page MapOnAnyLcd()
        {
            var b = new Builder();
            b.Text("Any LCD, cockpit screen or console can draw the system as " +
                   "a live map. There is no programmable block and no script " +
                   "slot involved.");
            b.Blank();
            b.Text("Open the block's terminal, find the Content dropdown, and " +
                   "pick Procedural Systems Map from the same list as Energy " +
                   "and Artificial Horizon.");
            b.Blank();
            b.Text("It draws the star, every orbit, belts and rings, and each " +
                   "body in its marker colour. A cross marks the screen " +
                   "itself, so it is a live instrument rather than a picture.");
            b.Blank();
            b.Text("Planets other mods placed are drawn too, hollow and grey.");

            return new Page
            {
                Title = "THE MAP ON ANY LCD",
                Body = b.Text2(),
                Keywords = new[] { "lcd", "map", "screen", "panel" }
            };
        }

        private static Page MapAiming()
        {
            var b = new Builder();
            b.Text("Three ways to aim the map, and none of them needs another " +
                   "mod:");
            b.Blank();
            b.Raw("1. On its own. It frames the whole system and");
            b.Raw("   steps through the bodies on a timer.");
            b.Raw("2. The block's terminal controls: a body list,");
            b.Raw("   zoom, and checkboxes.");
            b.Raw("3. The block's Custom Data:");
            b.Blank();
            b.Raw("   ProcSysMap");
            b.Raw("   Body=Kepler II");
            b.Raw("   Zoom=fit");
            b.Raw("   Cycle=on");
            b.Blank();
            b.Text("With TouchScreenAPI installed you can also drag to pan and " +
                   "tap a world to select it. Without it nothing is missing.");

            return new Page
            {
                Title = "THE MAP: AIMING IT",
                Body = b.Text2(),
                Keywords = new[] { "custom", "data", "zoom", "touch", "aiming" }
            };
        }

        private static Page Water()
        {
            var b = new Builder();
            b.Text("If you have the Water Mod, this works out a sea level for " +
                   "any planet, not just the three that were authored with a " +
                   "sea.");
            b.Blank();
            b.Cmd("water 45", "sample the terrain for 45 percent coverage");
            b.Blank();
            b.Text("It prints the Water Mod commands to paste. It does not run " +
                   "them for you, because putting an ocean on a world someone " +
                   "has built on is not a thing to do by accident.");
            b.Blank();
            b.Text("The number Water Mod wants is a RATIO of the planet's " +
                   "radius, not metres. That is the mistake everybody makes, " +
                   "and it is why this command exists.");

            return new Page
            {
                Title = "WATER",
                Body = b.Text2(),
                Keywords = new[] { "water", "sea", "ocean" }
            };
        }

        private static Page HoloPage(ValidatedConfig cfg)
        {
            var b = new Builder();
            b.Text("Puts the system map in the air above a block. Look at any block " +
                   "within twelve metres and run it; run it again to switch it off.");
            b.Blank();
            b.Cmd("holo", "light the block you are looking at");
            b.Cmd("holo size 4", "metres across, 0.5 to 12");
            b.Cmd("holo height 1.5", "metres above the block, 0 to 6");
            b.Cmd("holo moons off", "hide moons; a busy system reads better");
            b.Cmd("holo orbits off", "hide the orbit rings");
            b.Cmd("holo off", "clear every table you have lit");
            b.Blank();
            b.Text("Any block works. It draws on your machine only: nothing saved, " +
                   "nothing sent, and it is dark again after a relog. Not to scale, " +
                   "on purpose -- drawn honestly the moons would vanish.");

            return new Page
            {
                Title = "HOLO TABLE",
                Body = b.Text2(),
                Keywords = new[] { "holo", "hologram", "table", "map", "chart", "projector" }
            };
        }

        private static Page OtherPlanetMods(ValidatedConfig cfg)
        {
            var b = new Builder();
            b.Text("Planet mods you have installed are found automatically and " +
                   "added to the pools. No configuration, no list to write.");
            b.Blank();
            if (cfg != null && cfg.GuaranteeModdedPlanets)
                b.Text("Up to " + cfg.GuaranteeBudget() + " of them are guaranteed " +
                       "a place rather than merely eligible for one" +
                       (cfg.ScaleGuaranteeWithSystemSize
                           ? " -- a share of this world's " +
                             (cfg.MinPlanets * cfg.SystemCount) +
                             " primary slots, so a bigger sky guarantees more."
                           : "."));
            b.Blank();
            b.Text("Installing this over a world that already has planets is " +
                   "handled: they are found and measured first, and the new " +
                   "system is laid out around them.");
            b.Blank();
            b.Text("Real Gas Giants and Real Orbits need nothing: these " +
                   "worlds behave like stock ones to them.");
            b.Blank();
            b.Text("Add a planet mod later and /procsys doctor reports any " +
                   "overlap rather than moving ground you have built on.");

            return new Page
            {
                Title = "OTHER PLANET MODS",
                Body = b.Text2(),
                Keywords = new[] { "mods", "compatibility", "rss", "gas", "orbits" }
            };
        }

        private static Page RealSolarSystems()
        {
            var b = new Builder();
            b.Text("RSS only gives zones, gravity and a proxy to worlds it " +
                   "has adopted. The host adopts ours once, after the system " +
                   "generates, with /addstrayplanets. It is remembered, and " +
                   "/procsys doctor says whether it worked.");
            b.Blank();
            b.Text("Adoption uses RSS's DEFAULTS: proxy scale 1, no orbit, so " +
                   "the proxy sits where the planet is and does not move. Set " +
                   "those per body in RSS's editor; its API has no way for " +
                   "this mod to.");
            b.Blank();
            b.Text("RESEED AFTER ADOPTING and RSS holds planets that are gone. " +
                   "Save and reload before opening its editor or it crashes.");
            b.Blank();
            b.Text("Never type /removestrayplanets or /deleteall. Both close " +
                   "planets, which after adoption is all of ours.");

            return new Page
            {
                Title = "REAL SOLAR SYSTEMS",
                Body = b.Text2(),
                Keywords = new[] { "rss", "solar", "real", "stray", "adopt", "proxy" }
            };
        }

        private static Page Multiplayer()
        {
            var b = new Builder();
            b.Text("The server owns the system. It generates, spawns and holds " +
                   "the settings; clients are sent the result.");
            b.Blank();
            b.Text("Your marker colours, hidden marker categories and this " +
                   "manual are yours alone and are stored on your machine.");
            b.Blank();
            b.Text("Three commands are admin-only by default: reseed, goto and " +
                   "water. An operator can gate any of the others as well, so " +
                   "on some servers a command may answer that you are not " +
                   "allowed to run it.");
            b.Blank();
            b.Text("Everything else works the same in single player, on a " +
                   "listen server and on a dedicated server.");

            return new Page
            {
                Title = "MULTIPLAYER AND ADMINS",
                Body = b.Text2(),
                Keywords = new[] { "multiplayer", "server", "admin", "dedicated" }
            };
        }

        private static Page SettingsWhere()
        {
            var b = new Builder();
            b.Text("Every setting lives in one XML file, per world:");
            b.Blank();
            b.Raw("  Saves\\<world>\\Storage\\");
            b.Raw("  " + ConfigIO.FileNameOnDisk);
            b.Blank();
            b.Cmd("config", "prints the full path, and what is set");
            b.Blank();
            b.Text("Two ways to change things:");
            b.Blank();
            b.Raw("- With Rich HUD Master installed, every setting is");
            b.Raw("  editable in game. Press F2, choose Procedural");
            b.Raw("  Systems.");
            b.Raw("- Or edit the file with the game CLOSED.");
            b.Blank();
            b.Text("Generation settings do not change a system that already " +
                   "exists. The layout is saved. Use /procsys reseed.");

            return new Page
            {
                Title = "SETTINGS: THE FILE",
                Body = b.Text2(),
                Keywords = new[] { "settings", "config", "file", "richhud" }
            };
        }

        private static Page SettingsCommon(ValidatedConfig cfg)
        {
            var b = new Builder();
            b.Text("The handful most people change, with this world's values:");
            b.Blank();

            if (cfg == null)
            {
                // A CLIENT GENUINELY DOES NOT KNOW. The config is server-only,
                // so printing the defaults here would be a confident lie to
                // every player whose operator changed one.
                b.Text("These live on the server, and this machine has not " +
                       "been told them. /procsys config prints what is set.");
            }
            else
            {
                b.Set("MinPlanets / MaxPlanets", cfg.MinPlanets + " to " + cfg.MaxPlanets,
                      "how many bodies the system gets");
                b.Set("MinPlanetDiameterKm", Km(cfg.MinPlanetSize) + " to " +
                      Km(cfg.MaxPlanetSize) + " km", "how big they are");
                b.Set("MinSurfaceGapKm", Km(cfg.MinSurfaceGap) + " km",
                      "clearance kept between any two surfaces");
                b.Set("MaxMoonsPerPlanet", cfg.MaxMoonsPerPlanet.ToString(),
                      "0 turns moons off entirely");
            }

            b.Blank();
            b.Text("Orbits are always strictly increasing, so nothing can " +
                   "generate inside anything else whatever you set.");

            return new Page
            {
                Title = "SETTINGS: COMMON",
                Body = b.Text2(),
                Keywords = new[] { "planets", "size", "moons", "orbit", "spacing" }
            };
        }

        private static Page SettingsMore(ValidatedConfig cfg)
        {
            var b = new Builder();

            if (cfg != null)
            {
                b.Set("BeltsEnabled", cfg.BeltsEnabled ? "on" : "off",
                      "up to " + cfg.MaxBelts + ", " + cfg.MinBeltRocks + "-" +
                      cfg.MaxBeltRocks + " rocks each");
                b.Set("RingsEnabled", cfg.RingsEnabled ? "on" : "off",
                      Pct(cfg.RingChance) + " chance on a big enough world");
                b.Set("DayCyclesEnabled", cfg.DayCyclesEnabled ? "on" : "off",
                      "days of " + Min(cfg.MinDaySeconds) + "-" + Min(cfg.MaxDaySeconds) +
                      " minutes");
                b.Set("IncludeStockPlanets", cfg.IncludeStockPlanets ? "true" : "false",
                      "whether stock worlds join the pools");
                b.Set("AsteroidBodies", cfg.AsteroidBodies ? "on" : "off",
                      Pct(cfg.AsteroidMoonChance) + " a planet holds rocks, up to " +
                      cfg.AsteroidMoonMaxCount);
                b.Blank();
            }

            b.Text("The generator pools are three lists of planet subtypes: " +
                   "inner orbits, outer orbits and moons. Listing a subtype " +
                   "twice doubles its odds. That IS the weighting.");
            b.Blank();
            b.Text("Everything else is in the file and in the Rich HUD " +
                   "menu, each with its own range and note.");

            return new Page
            {
                Title = "SETTINGS: BELTS, DAYS",
                Body = b.Text2(),
                Keywords = new[] { "belts", "rings", "days", "pools", "stock" }
            };
        }

        private static Page Trouble()
        {
            var b = new Builder();
            b.Cmd("doctor", "run this first. It answers most of these");
            b.Blank();
            b.Raw("No planets at all?");
            b.Text("  Check /procsys status. A body listed MISSING failed to " +
                   "spawn, and the reason is in SpaceEngineers.log.");
            b.Blank();
            b.Raw("Changed a setting and nothing happened?");
            b.Text("  The system is saved once and never regenerated. " +
                   "/procsys reseed applies it.");
            b.Blank();
            b.Raw("Too many GPS markers?");
            b.Text("  /procsys gps moons off");
            b.Blank();
            b.Text("Still stuck, or found a bug:");
            b.Raw("  discord.gg/e6dnBMQmpR");

            return new Page
            {
                Title = "IF SOMETHING IS WRONG",
                Body = b.Text2(),
                Keywords = new[] { "trouble", "broken", "bug", "discord", "support", "missing" }
            };
        }

        // ------------------------------------------------------------------
        //  Derivation helpers
        // ------------------------------------------------------------------

        /// <summary>
        /// This edition's own worlds, read out of the generator pools.
        ///
        /// Derived rather than listed because the two editions differ here and
        /// nothing else does: the vanilla edition's pools carry stock subtypes
        /// only, so this comes back empty there and the page writes itself
        /// differently. A hand-written list would need a second copy kept in
        /// step by the vanilla rebuild, which is exactly the kind of thing that
        /// silently stops being true.
        /// </summary>
        public static List<string> OurWorlds(ValidatedConfig cfg)
        {
            var found = new List<string>();
            if (cfg == null) return found;

            Collect(found, cfg.BaseInnerGenerators);
            Collect(found, cfg.BaseOuterGenerators);
            Collect(found, cfg.BaseMoonGenerators);

            // Falls back to the live pools when the baseline is empty, which is
            // the case before PlanetDiscovery has taken its snapshot.
            if (found.Count == 0)
            {
                Collect(found, cfg.InnerGenerators);
                Collect(found, cfg.OuterGenerators);
                Collect(found, cfg.MoonGenerators);
            }

            found.Sort(StringComparer.Ordinal);
            return found;
        }

        private const string OurPrefix = "ProcSys_";

        private static void Collect(List<string> into, string[] pool)
        {
            if (pool == null) return;
            for (int i = 0; i < pool.Length; i++)
            {
                string s = pool[i];
                if (string.IsNullOrEmpty(s)) continue;
                if (!s.StartsWith(OurPrefix, StringComparison.Ordinal)) continue;
                string name = s.Substring(OurPrefix.Length);
                if (!into.Contains(name)) into.Add(name);
            }
        }

        private static string Columns(List<string> names, int perRow)
        {
            var sb = new StringBuilder();
            int width = 0;
            for (int i = 0; i < names.Count; i++)
                if (names[i].Length > width) width = names[i].Length;
            width += 2;

            for (int i = 0; i < names.Count; i += perRow)
            {
                if (i > 0) sb.Append('\n');
                sb.Append("  ");
                for (int j = i; j < i + perRow && j < names.Count; j++)
                    sb.Append(Pad(names[j], j == names.Count - 1 ? 0 : width));
            }
            return sb.ToString();
        }

        private static string Km(double metres)
        {
            return (metres / 1000.0).ToString("0");
        }

        private static string Min(float seconds)
        {
            return (seconds / 60f).ToString("0");
        }

        private static string Pct(float f)
        {
            return (f * 100f).ToString("0") + "%";
        }

        private static string Pad(string s, int width)
        {
            if (s == null) s = "";
            if (s.Length >= width) return s;
            return s + new string(' ', width - s.Length);
        }

        /// <summary>
        /// Width of one contents column when the list has folded in two.
        ///
        /// 3 for the number, 22 for the title, two spaces between the pair:
        /// 3 + 22 + 2 + 3 + 22 = 52, which is WrapColumns exactly.
        /// </summary>
        private const int ColumnWidth = 22;

        /// <summary>Pad or cut to exactly width. Used only by the folded contents.</summary>
        private static string Fit(string s, int width)
        {
            if (s == null) s = "";
            if (s.Length > width) return s.Substring(0, width);
            return Pad(s, width);
        }

        // ------------------------------------------------------------------
        //  Wrapping
        // ------------------------------------------------------------------

        /// <summary>
        /// Wrap a paragraph to the column, breaking on spaces only.
        ///
        /// <paramref name="hanging"/> indents every line after the first, which
        /// is what keeps a wrapped bullet from reading as two bullets.
        /// A word longer than the column is left alone rather than cut: a
        /// hyphenated command name split across two lines is worse than a
        /// slightly long line, and the box scrolls sideways if it must.
        /// </summary>
        public static string Wrap(string text, int columns, int hanging)
        {
            if (string.IsNullOrEmpty(text)) return "";

            string[] words = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var sb = new StringBuilder();
            var line = new StringBuilder();
            string pad = hanging > 0 ? new string(' ', hanging) : "";
            bool first = true;

            for (int i = 0; i < words.Length; i++)
            {
                string w = words[i];
                int room = columns - (first ? 0 : hanging);

                if (line.Length > 0 && line.Length + 1 + w.Length > room)
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(first ? "" : pad).Append(line.ToString());
                    line.Length = 0;
                    first = false;
                }

                if (line.Length > 0) line.Append(' ');
                line.Append(w);
            }

            if (line.Length > 0)
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(first ? "" : pad).Append(line.ToString());
            }

            return sb.ToString();
        }

        /// <summary>Accumulates one page, wrapping as it goes.</summary>
        private class Builder
        {
            private readonly StringBuilder _sb = new StringBuilder();

            public void Raw(string line)
            {
                if (_sb.Length > 0) _sb.Append('\n');
                _sb.Append(line);
            }

            public void Text(string paragraph)
            {
                Raw(Wrap(paragraph, WrapColumns, 0));
            }

            public void Blank()
            {
                Raw("");
            }

            /// <summary>A command and what it does, on one line where it fits.</summary>
            public void Cmd(string command, string gloss)
            {
                string head = command.StartsWith("/", StringComparison.Ordinal)
                    ? command
                    : "/procsys " + command;

                // One line if the pair fits, two if not. Two short lines read
                // better than one that wraps in the middle of a command name.
                if (head.Length + 3 + gloss.Length <= WrapColumns)
                {
                    Raw(head + " - " + gloss);
                    return;
                }
                Raw(head);
                Raw(Indent(Wrap(gloss, WrapColumns - GlossIndent, 0), GlossIndent));
            }

            /// <summary>A setting, its value in this world, and what it is for.</summary>
            public void Set(string name, string value, string gloss)
            {
                Raw(name + " = " + value);
                Raw(Indent(Wrap(gloss, WrapColumns - GlossIndent, 0), GlossIndent));
            }

            /// <summary>
            /// How far a wrapped gloss sits under the thing it explains.
            ///
            /// Wrap() cannot do this itself: it splits on spaces and drops the
            /// empty ones, so a leading indent handed to it disappears. The
            /// indent is what makes a two-line entry read as one entry rather
            /// than as a command followed by an unrelated sentence.
            /// </summary>
            private const int GlossIndent = 4;

            private static string Indent(string block, int spaces)
            {
                string pad = new string(' ', spaces);
                string[] lines = block.Split('\n');
                var sb = new StringBuilder();
                for (int i = 0; i < lines.Length; i++)
                {
                    if (i > 0) sb.Append('\n');
                    sb.Append(pad).Append(lines[i]);
                }
                return sb.ToString();
            }

            public string Text2()
            {
                return _sb.ToString();
            }
        }
    }

    /// <summary>
    /// The one line of glue between the chat command and the window.
    ///
    /// CommandHandler lives beside the generator and is built without the game
    /// present, which is what makes it testable; the manual's window is a GUI
    /// screen and can only exist in the game. Rather than have the tested half
    /// name the untested half, the window registers itself here at load, and
    /// the command calls whatever it finds.
    ///
    /// Null is a NORMAL state, not an error: on a dedicated server there is no
    /// screen to open, and in the offline test build there is no game at all.
    /// </summary>
    public static class ManualHook
    {
        /// <summary>
        /// Opens the manual on THIS machine. The argument is whatever followed
        /// "/procsys manual", or an empty string.
        /// </summary>
        public static Action<string> Open;

        public static bool Available { get { return Open != null; } }
    }
}
