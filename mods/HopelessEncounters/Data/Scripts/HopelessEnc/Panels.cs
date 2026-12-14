using System;
using System.Collections.Generic;
using System.Text;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Panels - readouts on a text panel you built, with no other mod.
    //
    //  PURE. The parsing, the safety rule and the formatting; GameBridge
    //  finds the blocks and writes the text.
    //
    //  WHY THIS IS ONE APP AND NOT SIX.
    //
    //  HudModel already settled the argument, for the Rich HUD terminal:
    //
    //      "a page is a COMMAND plus a title. The terminal runs it as the
    //       local player and shows the result... There is no second
    //       implementation to keep in step, which is the whole point."
    //
    //  That was right, and it was solving the same problem this does - so
    //  this does the same thing for a block anybody can build. Name a text
    //  panel [hope market] and it shows what /hope market says. Name it
    //  [hope rigs] and it is a mining readout. Name it [hope record] and it
    //  is a wanted poster.
    //
    //  One app, roughly fifty readouts, and no new formatting to keep in
    //  step with the commands. Writing a bespoke "market board" and a
    //  bespoke "rig monitor" would have been two more places for the same
    //  numbers to disagree.
    //
    //  AND IT CLOSES A GAP THE MOD WAS NOT ALLOWED TO HAVE. Until now the
    //  only way to read any of this on a screen was Rich HUD Master. Rich
    //  HUD is OPTIONAL by policy - this mod supports other mods and depends
    //  on none - which meant the supported path was the only good one. A
    //  vanilla world now gets the same readouts on a block.
    //
    //  ==============================================================
    //  THE SAFETY RULE, WHICH IS THE WHOLE DESIGN
    //  ==============================================================
    //
    //  A panel runs a command ON A TIMER, with nobody watching, as the
    //  block's OWNER. Every one of those three things is dangerous in a
    //  way that a human typing the same command is not:
    //
    //      ON A TIMER   /hope spawn PirateWarship typed once is a test.
    //                   The same string on a five second refresh is a
    //                   world full of warships by morning.
    //
    //      UNWATCHED    nobody sees a refusal, a confirmation, or a
    //                   mistake. The failure mode is silent.
    //
    //      AS THE OWNER the block acts with somebody's authority while
    //                   they are asleep, or not in the world at all.
    //
    //  So panels run READ-ONLY commands and nothing else, decided by an
    //  ALLOW-LIST rather than a deny-list. That direction matters: a
    //  deny-list means every command added in future is panel-runnable
    //  until somebody remembers to forbid it, and the day somebody forgets
    //  is the day a panel starts spending money. An allow-list fails
    //  CLOSED - a new command does nothing on a panel until a person has
    //  looked at it and said it is safe to repeat forever.
    //
    //  DocCheck asserts every verb below is a real registered command, so
    //  the list cannot rot into naming things that no longer exist.
    //
    //  BUTTONS ARE THE OTHER HALF, AND THEY WORK THE OTHER WAY. A reader
    //  cannot act, so the job board and the rig panel carry terminal
    //  buttons - and a button is pressed by a PERSON who is standing
    //  there. Those submit through the same path the fleet console uses,
    //  as the presser, with exactly the authority they already had. The
    //  timer never presses anything.
    // ==================================================================

    /// <summary>What a panel was asked to show.</summary>
    public class PanelSpec
    {
        /// <summary>The verb, without the prefix: "market", "rigs".</summary>
        public string Verb = "";

        /// <summary>Any arguments after the verb, as typed.</summary>
        public string Arguments = "";

        /// <summary>The whole line to hand to Commands.Execute.</summary>
        public string CommandLine = "";

        /// <summary>Heading drawn above the output.</summary>
        public string Title = "";

        public PanelSpec(string verb, string arguments, string commandLine, string title)
        {
            Verb = verb ?? "";
            Arguments = arguments ?? "";
            CommandLine = commandLine ?? "";
            Title = title ?? "";
        }
    }

    /// <summary>What a server owner may change about the panels.</summary>
    public class PanelSettings
    {
        /// <summary>Master switch. Default ON - a readout that reads is not
        /// a risk in the way that a spawner is, and the allow-list is what
        /// keeps it that way. One switch stops the sweep, the redraws and
        /// the buttons together.</summary>
        public bool Enabled = true;

        /// <summary>Seconds between redraws of one panel. Every redraw runs
        /// a command, so this is the knob that decides what panels cost.</summary>
        public double RefreshSeconds = 5.0;

        /// <summary>How often the world is swept for panel blocks. Far
        /// rarer than the redraw: blocks are renamed by hand, not by the
        /// second, and the sweep walks every grid's terminal system.</summary>
        public double RescanSeconds = 30.0;

        /// <summary>Most panels one world will drive. Past this the rest
        /// are left alone and the log says so ONCE - a cap that silently
        /// drops blocks is a cap nobody can diagnose.</summary>
        public int MaxPanels = 64;

        public void Sanitize()
        {
            if (RefreshSeconds < 1.0) RefreshSeconds = 1.0;
            if (RefreshSeconds > 300.0) RefreshSeconds = 300.0;
            if (RescanSeconds < 5.0) RescanSeconds = 5.0;
            if (RescanSeconds > 600.0) RescanSeconds = 600.0;
            if (MaxPanels < 1) MaxPanels = 1;
            if (MaxPanels > 512) MaxPanels = 512;
        }
    }

    public static class Panels
    {
        /// <summary>The name a block must carry. Opening marker only - the
        /// command follows it and a closing bracket ends it.</summary>
        public const string Marker = "[hope ";

        /// <summary>The job board: lists contracts, and its terminal carries
        /// a Take button per job.</summary>
        public const string JobBoardTag = "[jobs]";

        /// <summary>The rig panel: power, share and earnings, with a
        /// Register button so /hope rig is never typed on the rig.</summary>
        public const string RigPanelTag = "[rig]";

        /// <summary>
        /// Name a panel with this and its terminal grows a settings page:
        /// buttons for the things players ask for and previously had to
        /// type, and the panel face shows what is currently set.
        ///
        /// OPT-IN BY NAME, deliberately, and for the same reason the job
        /// board is. Terminal controls added to IMyTextPanel appear on
        /// EVERY text panel in the world - vanilla ones, other mods' ones,
        /// somebody's decorative sign. A block has to ask for this.
        /// </summary>
        public const string SettingsTag = "[hope settings]";

        /// <summary>The record screen. Short on purpose - it is a tag
        /// people will type onto a block by hand.</summary>
        public const string NoticeBoardTag = "[hope log]";

        /// <summary>
        /// A shopfront. The first panel in this mod pointed OUTWARD.
        ///
        /// Every other one answers a question its owner asked and is read
        /// by its owner. This one is built to be read by a stranger who has
        /// typed nothing, which is why it shows what the place sells rather
        /// than anything about whoever owns it.
        /// </summary>
        public const string SignTag = "[hope sign]";

        /// <summary>
        /// Characters per line.
        ///
        /// THIS NUMBER AND GameBridge.PanelFontSize ARE ONE SETTING. The
        /// panel composes to this width and the block is told that size; set
        /// one without the other and the renderer cuts the surplus off
        /// mid-word, which is exactly what the first build did.
        /// </summary>
        public const int DefaultWidth = 56;

        /// <summary>Lines kept. A text panel scrolls, but a readout that
        /// needs scrolling is not a readout. Moves with the font size, the
        /// same as the width does.</summary>
        public const int DefaultLines = 33;

        // --------------------------------------------------------------
        //  What may run on a timer
        // --------------------------------------------------------------

        /// <summary>
        /// Commands a panel may run: read-only, safe to repeat forever, and
        /// scoped to whoever owns the block.
        ///
        /// ALLOW-LIST, NOT DENY-LIST. See the header. Adding a command to
        /// the mod does NOT make it panel-runnable; somebody has to put it
        /// here, having decided it changes nothing.
        ///
        /// Admin verbs are deliberately absent even though Commands.Execute
        /// would refuse them anyway for a non-admin owner. An ADMIN's panel
        /// would be allowed to run them, and an admin-owned block quietly
        /// re-running /hope status every five seconds is noise at best.
        /// </summary>
        public static string[] Readable()
        {
            return new[]
            {
                // The world, and what is in it
                "market", "shelf", "shops", "deals", "staff", "word", "whois",

                // Money
                "balance", "rigs", "supply", "ledger", "audit",

                // Standing and trouble
                "record",

                // Work
                "jobs",

                // What you command
                "fleet",

                // The mod itself
                "version", "help", "manual"
            };
        }

        /// <summary>Is this verb safe to run unattended, on a timer?</summary>
        public static bool IsReadable(string verb)
        {
            if (string.IsNullOrEmpty(verb)) return false;
            var ok = Readable();
            for (int i = 0; i < ok.Length; i++)
                if (string.Equals(ok[i], verb, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        // --------------------------------------------------------------
        //  Reading the block's name
        // --------------------------------------------------------------

        /// <summary>
        /// Turn a block name into what it is asking for, or null if it is
        /// not asking for anything.
        ///
        /// The name may carry anything else around it - people name blocks
        /// "Bridge LCD 3 [hope market]" - so the marker is searched for
        /// rather than required at the start.
        /// </summary>
        public static PanelSpec Parse(string blockName)
        {
            if (string.IsNullOrEmpty(blockName)) return null;

            int open = blockName.IndexOf(Marker, StringComparison.OrdinalIgnoreCase);
            if (open < 0) return null;

            int from = open + Marker.Length;
            int close = blockName.IndexOf(']', from);
            if (close < 0) return null;                       // "[hope market" - unfinished

            string inside = blockName.Substring(from, close - from).Trim();
            if (inside.Length == 0) return null;              // "[hope ]" - asked for nothing

            // Collapse the whitespace a person types by accident.
            var parts = inside.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return null;

            string verb = parts[0];
            var rest = new StringBuilder();
            for (int i = 1; i < parts.Length; i++)
            {
                if (rest.Length > 0) rest.Append(' ');
                rest.Append(parts[i]);
            }

            string args = rest.ToString();
            string line = "/hope " + verb + (args.Length > 0 ? " " + args : "");

            return new PanelSpec(verb, args, line, TitleFor(verb, args));
        }

        /// <summary>The heading. The verb, upright, plus whatever narrowed
        /// it - so two market panels pointed at different things do not
        /// look identical across a room.</summary>
        public static string TitleFor(string verb, string arguments)
        {
            if (string.IsNullOrEmpty(verb)) return "";
            string t = verb.ToUpperInvariant();
            if (!string.IsNullOrEmpty(arguments))
                t += " " + arguments.ToUpperInvariant();
            return t;
        }

        // --------------------------------------------------------------
        //  What the panel says when it will not do what was asked
        // --------------------------------------------------------------

        /// <summary>
        /// A refusal is DRAWN ON THE PANEL rather than logged.
        ///
        /// The person who mistyped a block name is standing in front of the
        /// block, not reading the log. A panel that goes blank teaches them
        /// nothing; one that says why, and lists what it would accept,
        /// fixes itself.
        /// </summary>
        public static string Refusal(PanelSpec spec)
        {
            var sb = new StringBuilder();
            if (spec == null || string.IsNullOrEmpty(spec.Verb))
            {
                sb.Append("HOPELESS PANEL\n\n");
                sb.Append("Name this block [hope market] - or any\n");
                sb.Append("of the readouts below - and it will\n");
                sb.Append("show what that command says.\n\n");
            }
            else
            {
                sb.Append("HOPELESS PANEL\n\n");
                sb.Append("A panel cannot run '").Append(Fit(spec.Verb, 18)).Append("'.\n");
                sb.Append("Panels only READ, and only these:\n\n");
            }

            var ok = Readable();
            var line = new StringBuilder();
            for (int i = 0; i < ok.Length; i++)
            {
                if (line.Length + ok[i].Length + 2 > DefaultWidth)
                {
                    sb.Append(line).Append('\n');
                    line.Length = 0;
                }
                if (line.Length > 0) line.Append(", ");
                line.Append(ok[i]);
            }
            if (line.Length > 0) sb.Append(line).Append('\n');

            return sb.ToString();
        }

        /// <summary>Shown when the block has no owner to run as.</summary>
        public static string Unowned()
        {
            return "HOPELESS PANEL\n\n" +
                   "This block has no owner, so there is\n" +
                   "nobody for it to read as. Take\n" +
                   "ownership of it and it will fill in.";
        }

        /// <summary>Shown when panels are switched off in the config.</summary>
        public static string Disabled()
        {
            return "HOPELESS PANEL\n\n" +
                   "Panels are switched off in this world.\n" +
                   "Set Panels/Enabled to true in\n" +
                   "HopelessEncounters.xml to use them.";
        }

        // --------------------------------------------------------------
        //  The layout model
        //
        //  TEXT WAS NEVER THE CEILING. A text panel can be drawn on -
        //  IMyTextSurface.DrawFrame takes real rectangles, real lines,
        //  a colour per element and the game's own item icons - and a frame
        //  drawn SERVER-SIDE on a surface whose Script is empty is
        //  serialised and synced to every client by MyTextPanelComponent
        //  .DispatchSprites. So the existing server-side redraw needs no
        //  re-architecture to become a drawn panel.
        //
        //  What follows is the seam. The pure side still composes LINES,
        //  because a line is what a command returns and what chat needs;
        //  Layout then reads those lines back into typed elements, and the
        //  bridge turns elements into sprites. Nothing here knows about
        //  pixels and nothing in the bridge knows about the economy.
        //
        //  The classification only ever recognises patterns THIS FILE
        //  EMITS - an underscore rule, a bracketed bar - so it is not
        //  guessing at somebody's prose. Anything unrecognised stays a
        //  plain line, which is the safe answer.
        // --------------------------------------------------------------

        public enum PanelElementKind
        {
            /// <summary>A plain line of output, drawn as it came.</summary>
            Line = 0,

            /// <summary>A section name. Drawn brighter, with a rule under it.</summary>
            Heading,

            /// <summary>A horizontal hairline.</summary>
            Rule,

            /// <summary>A label, a drawn bar, and a reading.</summary>
            Bar,

            /// <summary>A label on the left and a reading on the right.</summary>
            Row
        }

        /// <summary>One drawable thing. Kind decides which fields matter.</summary>
        public class PanelElement
        {
            public PanelElementKind Kind = PanelElementKind.Line;

            /// <summary>Line and Heading: the whole text. Bar and Row: the label.</summary>
            public string Text = "";

            /// <summary>Bar and Row: the right-hand reading.</summary>
            public string Value = "";

            /// <summary>Bar only. Zero to one, already clamped.</summary>
            public double Fraction;

            /// <summary>Leading spaces the line arrived with, in characters,
            /// so an indented section stays indented when it is drawn.</summary>
            public int Indent;
        }

        /// <summary>
        /// Read composed panel text back into typed elements.
        ///
        /// A heading is recognised as "a line with a rule directly under
        /// it", which is exactly how this file emits one - no guessing at
        /// capitalisation, and a section added later is picked up for free.
        /// </summary>
        public static List<PanelElement> Layout(string title, string body, int maxLines)
        {
            var outList = new List<PanelElement>();

            outList.Add(new PanelElement
            {
                Kind = PanelElementKind.Heading,
                Text = string.IsNullOrEmpty(title) ? "READOUT" : title.ToUpperInvariant()
            });
            outList.Add(new PanelElement { Kind = PanelElementKind.Rule });

            outList.AddRange(Classify(body, maxLines <= 0 ? DefaultLines : maxLines - 2));
            return outList;
        }

        /// <summary>
        /// Classify text that has already been composed - the output of
        /// Render, or a command's own lines - without adding a heading.
        ///
        /// This is the half the sprite renderer uses, because by the time a
        /// panel is being drawn the heading is already the first line and
        /// prepending a second one would say READOUT above MARKET.
        /// </summary>
        public static List<PanelElement> Classify(string body, int maxLines)
        {
            if (maxLines <= 0) maxLines = DefaultLines;

            var outList = new List<PanelElement>();
            if (string.IsNullOrEmpty(body)) return outList;

            var lines = body.Replace("\r\n", "\n").Split('\n');

            for (int i = 0; i < lines.Length; i++)
            {
                if (outList.Count >= maxLines)
                {
                    outList.Add(new PanelElement
                    {
                        Kind = PanelElementKind.Line,
                        Text = "... more in chat"
                    });
                    break;
                }

                string raw = lines[i];
                string trimmed = raw.TrimStart();
                int indent = raw.Length - trimmed.Length;
                trimmed = trimmed.TrimEnd();

                if (IsRuleLine(trimmed))
                {
                    outList.Add(new PanelElement { Kind = PanelElementKind.Rule, Indent = indent });
                    continue;
                }

                var bar = ReadBar(trimmed);
                if (bar != null) { bar.Indent = indent; outList.Add(bar); continue; }

                // A line with a rule directly under it is a section name.
                bool heading = false;
                for (int j = i + 1; j < lines.Length; j++)
                {
                    string next = lines[j].Trim();
                    if (next.Length == 0) continue;      // blank lines do not break it
                    heading = IsRuleLine(next);
                    break;
                }

                outList.Add(new PanelElement
                {
                    Kind = heading && trimmed.Length > 0
                         ? PanelElementKind.Heading
                         : PanelElementKind.Line,
                    Text = trimmed,
                    Indent = indent
                });
            }

            return outList;
        }

        /// <summary>A line that is nothing but rule characters.</summary>
        public static bool IsRuleLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return false;

            for (int i = 0; i < line.Length; i++)
                if (line[i] != '_') return false;

            return line.Length >= 4;        // three underscores is somebody's prose
        }

        /// <summary>
        /// Read back a row BarRow wrote, or null.
        ///
        /// The fraction is recovered from the fill rather than carried
        /// alongside it, so there is exactly one number and no way for the
        /// picture and the parse to disagree. It is only ever as precise as
        /// the track was wide, which for a drawn bar is invisible.
        /// </summary>
        public static PanelElement ReadBar(string line)
        {
            if (string.IsNullOrEmpty(line)) return null;

            int open = line.IndexOf('[');
            if (open < 0) return null;

            int close = line.IndexOf(']', open + 1);
            if (close < 0) return null;

            int width = close - open - 1;
            if (width < 4) return null;             // too short to be a track

            int filled = 0;
            for (int i = open + 1; i < close; i++)
            {
                char c = line[i];
                if (c == BarFull) { filled++; continue; }
                if (c == BarEmpty) continue;
                return null;                        // not a track, just brackets
            }

            return new PanelElement
            {
                Kind = PanelElementKind.Bar,
                Text = line.Substring(0, open).TrimEnd(),
                Value = line.Substring(close + 1).Trim(),
                Fraction = filled / (double)width
            };
        }

        // --------------------------------------------------------------
        //  Drawing, the text way
        // --------------------------------------------------------------

        /// <summary>
        /// Title, rule, body - wrapped to the panel and capped in length.
        ///
        /// The cap is not decoration. Command output is unbounded (a busy
        /// market, a long ledger) and a text panel given ten thousand
        /// characters every second is a frame rate problem, not a readout.
        /// </summary>
        public static string Render(string title, string body, int width, int maxLines)
        {
            if (width <= 0) width = DefaultWidth;
            if (maxLines <= 0) maxLines = DefaultLines;

            var sb = new StringBuilder();

            // ==========================================================
            //  THE FRAME - a heading with a rule under it, and nothing else.
            //
            //  THE ASCII RULE DOES NOT REACH THIS TEXT, and an earlier
            //  version of this comment claimed it did. The rule is about the
            //  BYTES IN THIS FILE - DocCheck reads the source and fails the
            //  build on a non-ASCII byte in it - and it says nothing at all
            //  about what a panel displays. A backslash-u-2588 escape is six
            //  ASCII characters on disk and a solid block on the screen, so
            //  the rule was never what stopped this looking better. (Writing
            //  the block itself here instead of the escape is what DocCheck
            //  is for, and it caught exactly that while this was written.)
            //
            //  What actually governs the panel is the font atlas: a glyph
            //  the font has no entry for is drawn as VRageRender.MyFont's
            //  REPLACEMENT_CHARACTER, U+25A1, a hollow square. That is a
            //  visible, harmless, instantly reversible failure - so an
            //  unusual glyph is something to try in a world, not something
            //  to rule out here.
            //
            //  There used to be a box: a double rule above and below the
            //  title, a [ HOPELESS ] tag on the right, a closing rule at the
            //  foot. It looked like a chat window with a border drawn round
            //  it. The screens worth copying in this game do the opposite -
            //  a small heading, one hairline under it, then dense rows sat
            //  flush against the left edge, with the bezel gap coming from
            //  the block's own TextPadding rather than from spaces. Every
            //  line that is not information is a line of readout thrown
            //  away, and a panel only has about two dozen.
            //
            //  Every line is still clipped to the width, and the panel sets
            //  its own font and size to match that number.
            // ==========================================================
            string name = string.IsNullOrEmpty(title) ? "READOUT" : title.ToUpperInvariant();

            sb.Append(Fit(name, width)).Append('\n');
            sb.Append(Rule(width)).Append('\n');

            int used = 2;
            var lines = Wrap(body, width);

            for (int i = 0; i < lines.Count; i++)
            {
                if (used >= maxLines - 1)               // leave the last line for the footer
                {
                    sb.Append(Fit("... more in chat", width)).Append('\n');
                    break;
                }
                sb.Append(lines[i]).Append('\n');
                used++;
            }

            return sb.ToString();
        }

        /// <summary>
        /// The hairline under a heading. Underscores rather than dashes
        /// because they sit on the baseline, so the rule reads as one
        /// continuous line under the words instead of a row of ticks
        /// floating at mid height.
        /// </summary>
        public static string Rule(int width)
        {
            if (width <= 0) width = DefaultWidth;
            return new string('_', width);
        }


        /// <summary>Break text to the panel width, keeping the author's own
        /// line breaks - command output is already laid out, and reflowing
        /// it wholesale would destroy the columns it came with.</summary>
        public static List<string> Wrap(string text, int width)
        {
            var outLines = new List<string>();
            if (string.IsNullOrEmpty(text)) return outLines;
            if (width <= 0) width = DefaultWidth;

            var given = text.Replace("\r\n", "\n").Split('\n');
            for (int g = 0; g < given.Length; g++)
            {
                string line = given[g];
                if (line.Length <= width) { outLines.Add(line); continue; }

                // Too long: break on spaces where there are any, and hard
                // where there are not, so a wall of digits still fits.
                while (line.Length > width)
                {
                    int cut = line.LastIndexOf(' ', Math.Min(width, line.Length - 1));
                    if (cut <= 0) cut = width;
                    outLines.Add(line.Substring(0, cut).TrimEnd());
                    line = line.Substring(cut).TrimStart();
                }
                if (line.Length > 0) outLines.Add(line);
            }
            return outLines;
        }

        /// <summary>Clip one line to the width.</summary>
        public static string Fit(string s, int width)
        {
            if (s == null) return "";
            if (width <= 0) width = DefaultWidth;
            return s.Length <= width ? s : s.Substring(0, width);
        }

        // --------------------------------------------------------------
        //  Rows and categories
        //
        //  A PRICE LIST IS A TABLE, AND A TABLE HAS A RIGHT EDGE.
        //
        //  Eighty-nine goods in one flat run is a wall. What makes an
        //  inventory screen readable is that it is cut into named sections
        //  with a hairline under each, and that the numbers line up against
        //  the right edge so the eye can run down them without reading the
        //  names at all.
        //
        //  The sections are not a list somebody typed. Every tradeable id in
        //  this economy is "Type/Subtype" - Ore/Iron, Component/SteelPlate -
        //  so the section a good belongs in is the half of its own id before
        //  the slash. A mod that adds a category this file has never heard of
        //  gets a section of its own, spelled the way the game spells it,
        //  with no edit here.
        // --------------------------------------------------------------

        /// <summary>
        /// The category half of a "Type/Subtype" item id. Anything without a
        /// slash is its own category, because a name is better than "OTHER".
        /// </summary>
        public static string CategoryOf(string itemId)
        {
            if (string.IsNullOrEmpty(itemId)) return "OTHER";

            int slash = itemId.IndexOf('/');
            if (slash == 0) return "OTHER";             // "/Iron" is malformed, not a category
            if (slash < 0) return itemId.ToUpperInvariant();

            return itemId.Substring(0, slash).ToUpperInvariant();
        }

        /// <summary>
        /// What a category is called on a shelf. Plain plurals for the five
        /// the game ships; anything else keeps the name it came with rather
        /// than being filed under a catch-all.
        /// </summary>
        public static string CategoryHeading(string category)
        {
            switch (category)
            {
                case "ORE":               return "ORES";
                case "INGOT":             return "INGOTS";
                case "COMPONENT":         return "COMPONENTS";
                case "AMMOMAGAZINE":      return "AMMUNITION";
                case "PHYSICALGUNOBJECT": return "TOOLS AND WEAPONS";
                case "CONSUMABLEITEM":    return "CONSUMABLES";
                case "OXYGENCONTAINEROBJECT": return "OXYGEN";
                case "GASCONTAINEROBJECT":    return "GAS";
                default:                  return category;
            }
        }

        /// <summary>
        /// Shelf order: raw material first, then what it becomes, then what
        /// you carry. The order a player works through them in. Unknown
        /// categories sort last and then alphabetically among themselves, so
        /// a modded good never displaces a vanilla section.
        /// </summary>
        public static int CategoryOrder(string category)
        {
            switch (category)
            {
                case "ORE":               return 0;
                case "INGOT":             return 1;
                case "COMPONENT":         return 2;
                case "AMMOMAGAZINE":      return 3;
                case "PHYSICALGUNOBJECT": return 4;
                case "CONSUMABLEITEM":    return 5;
                default:                  return 9;
            }
        }

        /// <summary>
        /// A label on the left and its value hard against the right edge.
        ///
        /// The value wins when the two will not fit, and the label is cut:
        /// a row that has dropped the number it exists to show is worse than
        /// a row with a shortened name.
        /// </summary>
        public static string Row(string label, string value, int width)
        {
            if (width <= 0) width = DefaultWidth;
            label = label ?? "";
            value = value ?? "";

            if (value.Length >= width) return Fit(value, width);

            int room = width - value.Length - 1;        // one space between, at least
            if (label.Length > room) label = Fit(label, room);

            return label + new string(' ', width - label.Length - value.Length) + value;
        }

        // --------------------------------------------------------------
        //  Bars
        //
        //  A NUMBER WITH A CEILING SHOULD BE DRAWN, NOT SPELLED.
        //
        //  "-1000" told a player nothing on the first live panel. What it
        //  means is "as far down as this scale goes", and a bar says that
        //  in the width of the fill without the player having to know what
        //  the ends of the scale are. Every quantity in this economy that
        //  has a ceiling gets one: standing between its two limits, heat
        //  against the Warden threshold, coins mined against the cap, a
        //  rig's share of an issuance.
        //
        //  ASCII, because the whole mod is. '#' fills and '-' is the empty
        //  track: at a glance the filled run is solid and the empty run is
        //  a thin line, which is the same read a real bar gives.
        // --------------------------------------------------------------

        /// <summary>The character a bar is filled with.</summary>
        public const char BarFull = '#';

        /// <summary>The character an unfilled bar track is drawn with.</summary>
        public const char BarEmpty = '-';

        /// <summary>
        /// A bar of the given width for a value between zero and one.
        ///
        /// Out-of-range values are clamped rather than refused, because
        /// every caller is dividing two live numbers and the day one of them
        /// is briefly bigger than its own ceiling is not the day a readout
        /// should throw.
        /// </summary>
        public static string Bar(double fraction, int width)
        {
            if (width <= 0) return "";
            if (double.IsNaN(fraction)) fraction = 0.0;
            if (fraction < 0.0) fraction = 0.0;
            if (fraction > 1.0) fraction = 1.0;

            int filled = (int)Math.Round(fraction * width);

            // A value that is present but tiny must not draw as empty, and a
            // value short of the ceiling must not draw as full - those are
            // the two readings that would actually mislead somebody.
            if (filled == 0 && fraction > 0.0) filled = 1;
            if (filled == width && fraction < 1.0) filled = width - 1;

            return new string(BarFull, filled) + new string(BarEmpty, width - filled);
        }

        /// <summary>
        /// A bar for a value on a scale that runs from lo to hi - standing
        /// on its -1000..+1000 scale, say, where zero is not the bottom.
        /// </summary>
        public static string Bar(double value, double lo, double hi, int width)
        {
            if (hi <= lo) return Bar(0.0, width);
            return Bar((value - lo) / (hi - lo), width);
        }

        /// <summary>
        /// A whole row: label, bar, and the reading itself against the right
        /// edge - the shape an inventory screen uses for a component and its
        /// count, with the bar carrying the part you read without looking.
        ///
        /// The reading wins when the three will not fit, then the label, and
        /// the bar is dropped last: a row that has lost the number it exists
        /// to show is worse than a row with no picture.
        /// </summary>
        public static string BarRow(string label, string reading, double fraction, int width)
        {
            if (width <= 0) width = DefaultWidth;
            label = label ?? "";
            reading = reading ?? "";

            if (reading.Length >= width) return Fit(reading, width);

            // label + space + [bar] + space + reading
            int track = width - label.Length - reading.Length - 4;

            if (track < 4)
            {
                // No room to draw. Fall back to label and reading alone.
                int room = width - reading.Length - 1;
                if (room < 1) return Fit(reading, width);
                if (label.Length > room) label = Fit(label, room);
                return label + new string(' ', width - label.Length - reading.Length) + reading;
            }

            return label + " [" + Bar(fraction, track) + "] " + reading;
        }

        // --------------------------------------------------------------
        //  The job board
        // --------------------------------------------------------------

        /// <summary>One row on the job board. The board reads the same job
        /// list the chat command does; this is only how it is captioned and
        /// what pressing Take submits.</summary>
        public class JobRow
        {
            public int Number;
            public string Caption = "";

            public JobRow(int number, string caption)
            {
                Number = number;
                Caption = caption ?? "";
            }
        }

        /// <summary>What the Take button sends. Submitted BY THE PERSON who
        /// pressed it, through the same route the fleet console uses, so it
        /// carries their authority and no more.</summary>
        public static string TakeCommand(int number)
        {
            if (number <= 0) return null;
            return "/hope take " + number.ToString();
        }

        /// <summary>Caption for one job in the terminal list.</summary>
        public static string JobCaption(JobRow row)
        {
            if (row == null) return "";
            return row.Number.ToString() + ". " + row.Caption;
        }

        /// <summary>Is this block a job board?</summary>
        public static bool IsJobBoard(string blockName)
        {
            return !string.IsNullOrEmpty(blockName) &&
                   blockName.IndexOf(JobBoardTag, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // --------------------------------------------------------------
        //  The rig panel
        // --------------------------------------------------------------

        /// <summary>Is this block a settings panel?</summary>
        public static bool IsSettingsPanel(string blockName)
        {
            return !string.IsNullOrEmpty(blockName) &&
                   blockName.IndexOf(SettingsTag, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Does this kind of block carry terminal buttons?
        ///
        /// Stated per kind rather than inferred as "everything except a
        /// readout", which is what it used to be. That inference was
        /// true right up until the record screen was added - a panel
        /// that is not a readout and has no buttons - at which point the
        /// gallery card would have claimed four panels carry buttons
        /// when three do. The page has been pulled once for a claim the
        /// build did not keep; this is that same mistake in miniature.
        /// </summary>
        public static bool CarriesButtons(PanelKind kind)
        {
            switch (kind)
            {
                case PanelKind.JobBoard:     return true;   // Take, per row
                case PanelKind.RigPanel:     return true;   // Register / unregister
                case PanelKind.Settings:     return true;   // every switch
                case PanelKind.NoticeBoard:  return false;  // read-only by design
                case PanelKind.Readout:      return false;
            }
            return false;
        }

        /// <summary>Is this block the record screen?</summary>
        public static bool IsNoticeBoard(string blockName)
        {
            return !string.IsNullOrEmpty(blockName) &&
                   blockName.IndexOf(NoticeBoardTag, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// What a settings panel shows on its face.
        ///
        /// PURE, and it takes the values rather than reading a config, so
        /// the harness can render every combination without a world. The
        /// buttons live in the terminal; this is the part that tells you
        /// what pressing them did.
        /// </summary>
        public static string SettingsFace(bool hostiles, string difficulty, int graceMinutes,
                                          int maxHunters, string notices,
                                          bool economy, bool airborne, int width)
        {
            if (width < 20) width = 20;
            var sb = new StringBuilder();

            sb.Append(Rule(width)).Append('\n');
            sb.Append("HOPELESS ENCOUNTERS - SETTINGS").Append('\n');
            sb.Append(Rule(width)).Append('\n');

            sb.Append(Row("Armed spawns", hostiles ? "on" : "PAUSED", width)).Append('\n');
            sb.Append(Row("Difficulty", difficulty ?? "?", width)).Append('\n');
            sb.Append(Row("Grace period", graceMinutes + " min", width)).Append('\n');
            sb.Append(Row("Hunters at once", maxHunters.ToString(), width)).Append('\n');
            sb.Append(Row("Notices", notices ?? "?", width)).Append('\n');
            sb.Append(Row("Economy", economy ? "on" : "off", width)).Append('\n');
            sb.Append(Row("Airborne traffic", airborne ? "on" : "off", width)).Append('\n');
            sb.Append(Rule(width)).Append('\n');

            // The panel says where the buttons are, because a player who
            // named a block from a forum post has no reason to know the
            // controls exist until something points at them.
            sb.Append("Open this block's terminal to change these.").Append('\n');
            if (!hostiles)
                sb.Append("Armed spawns are paused. Trade and traffic carry on.").Append('\n');

            return sb.ToString();
        }

        /// <summary>
        /// One button on the settings panel's terminal.
        ///
        /// The COMMAND is the whole design. A button does not reach into
        /// the config; it submits the line a player would have typed, as
        /// that player, so Commands.Execute stays the single place that
        /// decides who may change what. AdminOnly here is a CLAIM made by
        /// the tooltip, not a gate - the gate is in Execute - and the
        /// harness checks the claim against the relay, so a tooltip cannot
        /// promise an ordinary player something they will then be refused.
        /// </summary>
        public class SettingsButton
        {
            public string Id;
            public string Title;
            public string Tooltip;
            public string Command;
            public bool AdminOnly;

            public SettingsButton(string id, string title, string tooltip,
                                  string command, bool adminOnly)
            {
                Id = id; Title = title; Tooltip = tooltip;
                Command = command; AdminOnly = adminOnly;
            }

            /// <summary>The verb Commands.Execute dispatches on - the first
            /// word, with any argument dropped.</summary>
            public string Verb
            {
                get
                {
                    if (string.IsNullOrEmpty(Command)) return "";
                    int sp = Command.IndexOf(' ');
                    return sp < 0 ? Command : Command.Substring(0, sp);
                }
            }
        }

        /// <summary>
        /// Every button the settings panel puts in a terminal, in order.
        ///
        /// HERE RATHER THAN IN GameBridge because a list of nine
        /// near-identical registrations is nine chances to paste a command
        /// that no longer exists, and a button wired to a dead verb does
        /// NOTHING - no error, no log line, no refusal. The player presses
        /// it, nothing happens, and the only way anyone finds out is a
        /// Steam comment. As data on the pure side, every command in it is
        /// checked against the relay by the harness before it ships.
        /// </summary>
        public static SettingsButton[] SettingsButtons()
        {
            var list = new List<SettingsButton>();
            list.AddRange(new[]
            {
                new SettingsButton("HopeSetQuiet", "Silence this mod for me",
                    "Stops notifications for YOU - the person pressing - and nobody " +
                    "else. Pressing it twice does not undo it; use the button below.",
                    "quiet", false),

                // THE WAY BACK IS ITS OWN BUTTON, not a second press of the
                // one above. That button used to toggle, and a player who
                // pressed it again to be sure turned their own noise back
                // on - which is precisely the bug a subscriber reported.
                new SettingsButton("HopeSetLoud", "Turn my notifications back on",
                    "Undoes 'Silence this mod for me', for you alone.",
                    "quiet off", false),

                // ONE PER SUBJECT, derived from Talkback rather than
                // written out here, so a subject added there cannot be
                // forgotten here. Silence only: a button title cannot
                // show its own state - it is registered once for the
                // whole block type - so a toggle would be the same trap
                // that made "quiet" undo itself. Turning one back on is
                // the rarer act and stays a command.
            });

            list.AddRange(SubjectButtons());

            list.AddRange(new[]
            {
                new SettingsButton("HopeSetPause", "Pause armed spawns",
                    "Stops hunters and patrols spawning. Trade, traffic and stations " +
                    "carry on. Admin only.", "pause", true),

                new SettingsButton("HopeSetResume", "Resume armed spawns",
                    "Turns armed spawns back on. Admin only.", "resume", true),

                new SettingsButton("HopeSetCalm", "Difficulty: calm",
                    "Ninety minutes of quiet on a new save, and one hunter at a time. " +
                    "Admin only.", "difficulty calm", true),

                new SettingsButton("HopeSetNormal", "Difficulty: normal",
                    "Thirty minutes of quiet, up to three hunters. The default. " +
                    "Admin only.", "difficulty normal", true),

                new SettingsButton("HopeSetHopeless", "Difficulty: hopeless",
                    "No grace period at all, up to six hunters. Admin only.",
                    "difficulty hopeless", true),

                new SettingsButton("HopeSetNoticesLess", "Notices: important only",
                    "Server-wide. Hunts, contracts and invitations still interrupt; " +
                    "reputation ticks stop. Admin only.", "notices important", true),

                new SettingsButton("HopeSetNoticesOff", "Notices: off",
                    "Server-wide silence. Admin only.", "notices off", true),

                new SettingsButton("HopeSetDiag", "Diagnose",
                    "Prints why nothing is spawning: attempts, refusals and the reason " +
                    "for each. Anyone may press this.", "diag", false)
            });

            return list.ToArray();
        }

        /// <summary>
        /// A silence button per subject, built from Talkback.
        ///
        /// DERIVED, NOT LISTED. A subject added to Talkback appears here
        /// on its own; a hand-written copy of that list is a copy that is
        /// wrong by the next release, and this mod has been pulled once
        /// over a page that promised what the build did not do.
        /// </summary>
        public static SettingsButton[] SubjectButtons()
        {
            var subjects = Talkback.All();
            var buttons = new SettingsButton[subjects.Length];

            for (int i = 0; i < subjects.Length; i++)
            {
                string name = Talkback.NameOf(subjects[i]);
                buttons[i] = new SettingsButton(
                    "HopeMute" + name,
                    "Silence: " + name,
                    "Stops " + Talkback.DescriptionOf(subjects[i]) +
                    " - for YOU alone. /hope quiet " + name +
                    " off brings this one back.",
                    "quiet " + name,
                    false);
            }
            return buttons;
        }

        /// <summary>
        /// Which of the mod's block apps a name asks for, or false if it
        /// asks for none of them.
        ///
        /// THE ORDER IN HERE IS THE WHOLE POINT OF THE METHOD. Two of the
        /// tags are contained by a third: "[hope settings]" also matches
        /// the readout marker "[hope ", so Parse will happily hand back a
        /// spec for a verb called "settings" that no command answers to.
        /// Ask the general question first and the one block aimed at
        /// people who do not want to type commands shows them a refusal.
        ///
        /// It lives here rather than in GameBridge - where it used to,
        /// beside the block scan - because an ordering bug is invisible
        /// until somebody builds the block, and a rule that can only be
        /// checked by building a block in a live world is a rule that
        /// gets broken. Specific before general, provably, in the harness.
        /// </summary>
        public static bool ClassifyBlock(string blockName, out PanelKind kind)
        {
            kind = PanelKind.Readout;
            if (string.IsNullOrEmpty(blockName)) return false;

            if (IsJobBoard(blockName)) { kind = PanelKind.JobBoard; return true; }
            if (IsRigPanel(blockName)) { kind = PanelKind.RigPanel; return true; }
            if (IsSettingsPanel(blockName)) { kind = PanelKind.Settings; return true; }

            // BEFORE the general Parse. "[hope log]" would otherwise be
            // read as a readout for a command called "log", which does
            // not exist - so the block would refuse instead of drawing.
            if (IsNoticeBoard(blockName)) { kind = PanelKind.NoticeBoard; return true; }

            // Before Parse, same reason as the notice board: "[hope sign]"
            // would otherwise be read as a readout for a command called
            // "sign", which does not exist, and the block would refuse.
            if (IsSign(blockName)) { kind = PanelKind.Sign; return true; }

            if (Parse(blockName) != null) { kind = PanelKind.Readout; return true; }
            return false;
        }

        /// <summary>Is this block a shopfront?</summary>
        public static bool IsSign(string blockName)
        {
            return !string.IsNullOrEmpty(blockName) &&
                   blockName.IndexOf(SignTag, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Is this block a rig panel?</summary>
        public static bool IsRigPanel(string blockName)
        {
            return !string.IsNullOrEmpty(blockName) &&
                   blockName.IndexOf(RigPanelTag, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>What the Register button sends, given whether the grid
        /// this panel is on is already registered.</summary>
        public static string RigCommand(bool alreadyRegistered)
        {
            return alreadyRegistered ? "/hope unrig" : "/hope rig";
        }

        /// <summary>What the Register button says. A button whose caption
        /// does not change with the state it controls is a button people
        /// press twice.</summary>
        public static string RigButtonCaption(bool alreadyRegistered)
        {
            return alreadyRegistered ? "Stop mining with this grid"
                                     : "Register this grid as a rig";
        }

        /// <summary>The command a rig panel reads. Fixed rather than parsed:
        /// the tag is [rig], not [hope rigs], because the block is a thing
        /// you build on a rig rather than a readout you configure.</summary>
        public static string RigReadCommand() { return "/hope rigs"; }

        /// <summary>The command a job board reads.</summary>
        public static string JobReadCommand() { return "/hope jobs"; }

        // --------------------------------------------------------------
        //  Which tag a block carries
        // --------------------------------------------------------------

        /// <summary>
        /// Every tag this mod claims on a text panel, so a collision is a
        /// thing that can be TESTED rather than discovered.
        ///
        /// This matters more than it looks. [HOPE] was already taken - it
        /// marks an LCD on an adopted station that the mod is allowed to
        /// overwrite - and [fleet] and [tactical] were taken by the fleet
        /// console and the plot. A new marker that overlapped any of them
        /// would quietly turn somebody's station sign into a market board.
        /// </summary>
        public static string[] ClaimedTags()
        {
            // NOT the [hope ...] family - SettingsTag, NoticeBoardTag and
            // SignTag all sit inside Marker by design, and ClassifyBlock's
            // order is what separates them. Listing them here would assert
            // they cannot contain one another, which is the opposite of how
            // they work.
            return new[] { Marker, JobBoardTag, RigPanelTag,
                           "[fleet]", "[tactical]", "[HOPE]" };
        }
    }
}
