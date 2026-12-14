using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using VRageMath;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    // GRID BRAIN - a grid that carries its own orders
    // ==================================================================
    //
    // WHY THIS EXISTS
    //
    // Until now, everything this mod knew about a spawned grid lived in
    // one place: the Scheduler's list of ActiveEncounter, keyed by entity
    // ID and saved into world storage. That works right up until it does
    // not, and it stops working in ways that are all the same shape - the
    // grid still exists, and the row that described it does not.
    //
    //     a save is rolled back, or storage is cleared
    //     an admin copy-pastes an encounter
    //     a grid is cut in half and the half that flies is the new one
    //     the mod is removed and re-added
    //     the row is trimmed by a budget while the hull is still in world
    //
    // In every case the result is an ORPHAN: a mod-made hull nobody is
    // steering, sitting in the world forever. The list cannot fix this,
    // because the list is what went missing.
    //
    // So the grid carries a copy. Every terminal block in Space Engineers
    // has a CustomData field - a free-text box the game saves with the
    // block and hands back on load. Writing the orders there means the
    // answer to "what is this thing" travels WITH the thing.
    //
    // WHAT THIS IS NOT
    //
    // It is not a second source of truth. The Scheduler stays
    // authoritative for anything live. This is a RECOVERY record: it is
    // read when the list has no row for a grid, and otherwise ignored.
    // Two systems that both think they are in charge is a worse bug than
    // the one being fixed here.
    //
    // It is also not how anything MOVES. The cruise keeper and the drive
    // keeper move grids by touching physics and suspensions directly, and
    // needed no controller block before this file existed. Nothing here
    // changes that. The anchor block is a place to write on, not a thing
    // that flies the ship.
    //
    // THE ONE RULE THIS FILE MUST NEVER BREAK
    //
    // CustomData is not ours. Players script against it. Other mods store
    // state in it. Automation reads it. So every function here is a MERGE:
    // our section is delimited, everything outside those delimiters is
    // preserved byte for byte, and Clear puts the text back the way it was
    // found. There is a test for exactly that, because getting it wrong
    // means silently eating somebody's script config.
    //
    // This file is pure. It touches no game type and can be run in the
    // test harness.

    /// <summary>What this mod believes a grid is, as written on the grid.</summary>
    public class BrainOrders
    {
        /// <summary>Name of the encounter rule that spawned it.</summary>
        public string Rule = "";

        /// <summary>Cruise, Drive, Park, Station - what the keeper does with it.</summary>
        public string Role = "";

        /// <summary>Faction tag it was spawned for, or empty for unowned.</summary>
        public string Faction = "";

        /// <summary>The Scheduler's encounter ID, so a row can be rejoined.</summary>
        public long Encounter = 0L;

        /// <summary>Held cruise altitude in metres. 0 for anything not flying.</summary>
        public double Altitude = 0.0;

        /// <summary>Held speed in m/s.</summary>
        public double Speed = 0.0;

        /// <summary>
        /// Held heading as a unit vector, for flyers and rovers alike.
        /// Written as "x,y,z". Zero means "no heading recorded", which a
        /// re-adopting keeper treats as "roll a fresh one" rather than as
        /// an instruction to fly nowhere.
        /// </summary>
        public Vector3D Heading = Vector3D.Zero;

        /// <summary>Mod version that wrote this, so a future build can tell.</summary>
        public string Stamp = "";

        /// <summary>
        /// What the grid is currently DOING, as a behaviour state name.
        ///
        /// Carried here rather than only in the mod's own list for the same
        /// reason everything else is: the grid outlives the row. A patrol
        /// that was chasing somebody when the server restarted comes back
        /// still chasing, and /hope whois can answer "what is that thing
        /// doing" for a hull the scheduler has forgotten.
        /// </summary>
        public string State = "";

        /// <summary>Seconds on the world clock when that state began.</summary>
        public double StateSince = 0.0;

        /// <summary>True when this came from a real section rather than nothing.</summary>
        public bool Any = false;

        /// <summary>True when there is enough here to act on.</summary>
        public bool Usable
        {
            get { return Any && !string.IsNullOrEmpty(Rule); }
        }
    }

    public static class GridBrain
    {
        /// <summary>Opening delimiter. Deliberately unmistakable.</summary>
        public const string Begin = "[HopelessEnc]";

        /// <summary>Closing delimiter.</summary>
        public const string End = "[/HopelessEnc]";

        /// <summary>Roles, as written into Role. Strings rather than an enum
        /// because this text is read by humans and by future builds.</summary>
        public const string RoleCruise = "Cruise";
        public const string RoleDrive = "Drive";
        public const string RolePark = "Park";
        public const string RoleStation = "Station";

        // ---- reading -----------------------------------------------------

        /// <summary>
        /// Pull this mod's orders out of a block's CustomData. Returns orders
        /// with Any=false for anything it does not recognise, including null,
        /// empty, foreign text, and a section that has been mangled by hand.
        /// Never throws: this parses text a player is free to edit.
        /// </summary>
        public static BrainOrders Read(string customData)
        {
            var orders = new BrainOrders();
            if (string.IsNullOrEmpty(customData)) return orders;

            int start, bodyStart, bodyEnd;
            if (!Locate(customData, out start, out bodyStart, out bodyEnd)) return orders;

            orders.Any = true;

            string body = customData.Substring(bodyStart, bodyEnd - bodyStart);
            var lines = body.Split('\n');

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;

                int eq = line.IndexOf('=');
                if (eq <= 0) continue;

                string key = line.Substring(0, eq).Trim();
                string val = line.Substring(eq + 1).Trim();

                // Last one wins. A hand-edited section with a key twice is
                // not an error worth refusing the whole record over.
                switch (key)
                {
                    case "Rule": orders.Rule = val; break;
                    case "Role": orders.Role = val; break;
                    case "Faction": orders.Faction = val; break;
                    case "Stamp": orders.Stamp = val; break;
                    case "State": orders.State = val; break;
                    case "StateSince": orders.StateSince = Double(val); break;
                    case "Encounter": orders.Encounter = Long(val); break;
                    case "Altitude": orders.Altitude = Double(val); break;
                    case "Speed": orders.Speed = Double(val); break;
                    case "Heading": orders.Heading = Vec(val); break;
                }
            }

            return orders;
        }

        // ---- writing -----------------------------------------------------

        /// <summary>
        /// Return customData with this mod's section set to these orders.
        /// An existing section is REPLACED IN PLACE, so anything a player or
        /// another mod wrote above or below it stays exactly where it was.
        /// With no existing section, ours is appended after a blank line.
        /// </summary>
        public static string Write(string customData, BrainOrders orders)
        {
            if (orders == null) return customData ?? "";
            string section = Render(orders);
            string existing = customData ?? "";

            int start, bodyStart, bodyEnd;
            if (Locate(existing, out start, out bodyStart, out bodyEnd))
            {
                // bodyEnd is the start of the End marker line; step past it.
                int after = existing.IndexOf(End, bodyEnd, StringComparison.Ordinal);
                int tail = after < 0 ? existing.Length : after + End.Length;
                return existing.Substring(0, start) + section + existing.Substring(tail);
            }

            string head = existing.TrimEnd('\r', '\n', ' ', '\t');
            if (head.Length == 0) return section;
            return head + "\n\n" + section;
        }

        /// <summary>
        /// Same merge, but for FREE TEXT rather than structured orders.
        ///
        /// Written for the station catalogue, which used to be assigned
        /// straight over a block's CustomData. On a hull the mod spawned
        /// that was harmless. On an adopted one it destroyed whatever was
        /// there - and CustomData on somebody else's block is routinely a
        /// script configuration, so "harmless" was doing a lot of work.
        ///
        /// Shares the delimiters and the locate logic with Write, so the
        /// promise is identical and already proven: anything above or below
        /// our section survives byte for byte, and Clear puts the text back.
        /// </summary>
        public static string MergeText(string customData, string body)
        {
            string section = Begin + "\n" + (body ?? "").TrimEnd('\r', '\n') + "\n" + End;
            string existing = customData ?? "";

            int start, bodyStart, bodyEnd;
            if (Locate(existing, out start, out bodyStart, out bodyEnd))
            {
                int after = existing.IndexOf(End, bodyEnd, StringComparison.Ordinal);
                int tail = after < 0 ? existing.Length : after + End.Length;
                return existing.Substring(0, start) + section + existing.Substring(tail);
            }

            string head = existing.TrimEnd('\r', '\n', ' ', '\t');
            if (head.Length == 0) return section;
            return head + "\n\n" + section;
        }

        /// <summary>
        /// Return customData with this mod's section removed and nothing else
        /// touched. Clear(Write(x, o)) gives back x, give or take trailing
        /// whitespace - which is the promise the merge test pins down.
        /// </summary>
        public static string Clear(string customData)
        {
            string existing = customData ?? "";

            int start, bodyStart, bodyEnd;
            if (!Locate(existing, out start, out bodyStart, out bodyEnd)) return existing;

            int after = existing.IndexOf(End, bodyEnd, StringComparison.Ordinal);
            int tail = after < 0 ? existing.Length : after + End.Length;

            string head = existing.Substring(0, start).TrimEnd('\r', '\n', ' ', '\t');
            string rest = existing.Substring(tail).TrimStart('\r', '\n');

            if (rest.Length == 0) return head;
            if (head.Length == 0) return rest;
            return head + "\n\n" + rest;
        }

        /// <summary>
        /// The body of our section, without the delimiters, or empty when
        /// there is none.
        ///
        /// Public because the terminal shop panel reads its lines back out
        /// of a block's CustomData, and it must use the SAME locator that
        /// writes them. Two implementations of "where does our section
        /// start" is two chances to disagree, and the one that loses eats
        /// somebody's script config.
        /// </summary>
        public static string SectionBody(string customData)
        {
            string existing = customData ?? "";

            int start, bodyStart, bodyEnd;
            if (!Locate(existing, out start, out bodyStart, out bodyEnd)) return "";
            if (bodyEnd < bodyStart) return "";

            return existing.Substring(bodyStart, bodyEnd - bodyStart);
        }

        /// <summary>True when this text already carries our section.</summary>
        public static bool Has(string customData)
        {
            int a, b, c;
            return !string.IsNullOrEmpty(customData) && Locate(customData, out a, out b, out c);
        }

        /// <summary>The section on its own, for logs and for /hope whois.</summary>
        public static string Render(BrainOrders orders)
        {
            var sb = new StringBuilder();
            sb.Append(Begin).Append('\n');
            Line(sb, "Rule", orders.Rule);
            Line(sb, "Role", orders.Role);
            Line(sb, "Faction", orders.Faction);
            if (orders.Encounter != 0L)
                Line(sb, "Encounter", orders.Encounter.ToString(CultureInfo.InvariantCulture));
            if (orders.Altitude != 0.0) Line(sb, "Altitude", Num(orders.Altitude));
            if (orders.Speed != 0.0) Line(sb, "Speed", Num(orders.Speed));
            if (orders.Heading != Vector3D.Zero)
                Line(sb, "Heading", Num(orders.Heading.X) + "," +
                                    Num(orders.Heading.Y) + "," +
                                    Num(orders.Heading.Z));
            if (orders.State.Length > 0)
            {
                Line(sb, "State", orders.State);
                Line(sb, "StateSince", Num(orders.StateSince));
            }
            Line(sb, "Stamp", orders.Stamp);
            sb.Append(End);
            return sb.ToString();
        }

        /// <summary>One line of a plain-language summary, for chat.</summary>
        public static List<string> Describe(BrainOrders orders)
        {
            var lines = new List<string>();
            if (orders == null || !orders.Any)
            {
                lines.Add("No orders on this grid.");
                return lines;
            }

            lines.Add("Rule      " + (orders.Rule.Length == 0 ? "-" : orders.Rule));
            lines.Add("Role      " + (orders.Role.Length == 0 ? "-" : orders.Role));
            lines.Add("Faction   " + (orders.Faction.Length == 0 ? "unowned" : orders.Faction));
            if (orders.Encounter != 0L) lines.Add("Encounter " + orders.Encounter);
            if (orders.Altitude != 0.0) lines.Add("Altitude  " + Num(orders.Altitude) + " m");
            if (orders.Speed != 0.0) lines.Add("Speed     " + Num(orders.Speed) + " m/s");
            if (orders.Stamp.Length != 0) lines.Add("Written   v" + orders.Stamp);
            if (!orders.Usable)
                lines.Add("The section is present but names no rule, so it cannot be acted on.");
            return lines;
        }

        // ---- internals ---------------------------------------------------

        /// <summary>
        /// Find our section. start is the index of the Begin marker, bodyStart
        /// the first character after it, bodyEnd the index of the End marker
        /// (or the end of the text if the closing marker was deleted by hand,
        /// which is treated as "the rest is ours" rather than as a failure).
        /// </summary>
        private static bool Locate(string text, out int start, out int bodyStart, out int bodyEnd)
        {
            start = bodyStart = bodyEnd = -1;
            if (string.IsNullOrEmpty(text)) return false;

            start = text.IndexOf(Begin, StringComparison.Ordinal);
            if (start < 0) return false;

            bodyStart = start + Begin.Length;
            int close = text.IndexOf(End, bodyStart, StringComparison.Ordinal);
            bodyEnd = close < 0 ? text.Length : close;
            return true;
        }

        private static void Line(StringBuilder sb, string key, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            sb.Append(key).Append('=').Append(Safe(value)).Append('\n');
        }

        /// <summary>
        /// A value may not carry a newline or it would end its own line, and
        /// may not carry our closing marker or it would end the section.
        /// </summary>
        private static string Safe(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            string s = value.Replace("\r", " ").Replace("\n", " ");
            s = s.Replace(End, "").Replace(Begin, "");
            return s.Trim();
        }

        private static string Num(double d)
        {
            return d.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static long Long(string s)
        {
            long v;
            return long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0L;
        }

        /// <summary>"x,y,z" back to a vector. Anything else is Zero.</summary>
        private static Vector3D Vec(string s)
        {
            if (string.IsNullOrEmpty(s)) return Vector3D.Zero;
            var parts = s.Split(',');
            if (parts.Length != 3) return Vector3D.Zero;
            return new Vector3D(Double(parts[0]), Double(parts[1]), Double(parts[2]));
        }

        private static double Double(string s)
        {
            double v;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0.0;
        }
    }
}
