// GodsEyeVoice - what the screen says out loud, and when. PURE.
//
// Spoken alerts for the two things that need eyes elsewhere:
//   COLLISION  "Collision warning. Raider Kestrel. Twelve seconds."
//   HOSTILE    "Hostile contact. Raider Kestrel. Two point four kilometers."
//   CLEAR      "All clear." once everything above has gone
// Each contact is announced once per cause; again only after it has left that
// cause (hysteresis) and the cooldown has passed. Collision outranks hostile;
// the queue holds a few lines and drops the least urgent. The adapter speaks
// the lines (Windows speech, or the player's own recorded clips) and makes
// sure two screens do not say the same thing.

using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public enum VoiceKind { Nav = -1, Clear = 0, Hostile = 1, Collision = 2 }

    public struct VoiceLine
    {
        public VoiceKind Kind;
        public long ContactId;
        public string Text;
        /// <summary>Said on a static base: a collision line is "incoming" (its own clip; with no such clip the text is spoken).</summary>
        public bool OnBase;
        /// <summary>The clip a voice pack may hold for this line: collision (incoming on a base), hostile, clear.</summary>
        public string Clip { get { return Kind == VoiceKind.Collision ? (OnBase ? "incoming" : "collision") : Kind == VoiceKind.Hostile ? "hostile" : Kind == VoiceKind.Nav ? "nav" : "clear"; } }
    }

    public class VoiceLogic
    {
        public const double CooldownSec = 30, HostileExitMul = 1.15;
        public const int MaxQueue = 3;
        readonly Dictionary<long, double> _collisionSaid = new Dictionary<long, double>(), _hostileSaid = new Dictionary<long, double>();
        readonly HashSet<long> _inCollision = new HashSet<long>(), _inHostile = new HashSet<long>();
        readonly List<long> _drop = new List<long>();
        bool _danger;
        public readonly List<VoiceLine> Queue = new List<VoiceLine>();
        public int Said;

        public void Update(ViewPlan plan, EyeSettings s, double now)
        {
            if (!s.Voice || plan.Candidates == null) return;
            var self = Intel.SelfOf(plan.Candidates);
            double sr = self != null ? self.Radius : 0;
            var nowCollide = new HashSet<long>(); var nowHostile = new HashSet<long>();
            foreach (var c in plan.Candidates)
            {
                if (c.Rel == Relation.Self) continue;
                if ((s.AlarmOn & 1) != 0 && Intel.Collision(c, sr))
                {
                    nowCollide.Add(c.Id);
                    if (!_inCollision.Contains(c.Id) && Ready(_collisionSaid, c.Id, now))
                        Push(new VoiceLine { Kind = VoiceKind.Collision, OnBase = Intel.IsOwnBase(self), ContactId = c.Id, Text = Phrase(VoiceKind.Collision, s.VoiceTheme, Speak(c.Name), Seconds(c.Approach.Tcpa), "", Said, Intel.IsOwnBase(self)) }, _collisionSaid, now);
                }
                if ((s.AlarmOn & 2) != 0 && c.Rel == Relation.Hostile)
                {
                    // Enter at AlarmRange, leave only past 15% more: no chatter at the edge.
                    bool was = _inHostile.Contains(c.Id);
                    if (c.Distance <= s.AlarmRangeM || (was && c.Distance <= s.AlarmRangeM * HostileExitMul))
                    {
                        nowHostile.Add(c.Id);
                        if (!was && Ready(_hostileSaid, c.Id, now))
                            Push(new VoiceLine { Kind = VoiceKind.Hostile, ContactId = c.Id, Text = Phrase(VoiceKind.Hostile, s.VoiceTheme, Speak(c.Name), "", Distance(c.Distance), Said) }, _hostileSaid, now);
                    }
                }
            }
            _inCollision.Clear(); foreach (var id in nowCollide) _inCollision.Add(id);
            _inHostile.Clear(); foreach (var id in nowHostile) _inHostile.Add(id);
            bool danger = nowCollide.Count > 0 || nowHostile.Count > 0;
            if (_danger && !danger) Push(new VoiceLine { Kind = VoiceKind.Clear, Text = Phrase(VoiceKind.Clear, s.VoiceTheme, "", "", "", Said) }, null, now);
            _danger = danger;
            // Forget old cooldowns.
            Trim(_collisionSaid, now); Trim(_hostileSaid, now);
        }

        bool Ready(Dictionary<long, double> said, long id, double now)
        {
            double t;
            return !said.TryGetValue(id, out t) || now - t >= CooldownSec;
        }

        void Push(VoiceLine l, Dictionary<long, double> said, double now)
        {
            if (said != null) said[l.ContactId] = now;
            Queue.Add(l);
            Queue.Sort((a, b) => b.Kind.CompareTo(a.Kind));      // most urgent first (stable enough for 3)
            while (Queue.Count > MaxQueue) Queue.RemoveAt(Queue.Count - 1);
            Said++;
        }

        void Trim(Dictionary<long, double> d, double now)
        {
            _drop.Clear();
            foreach (var kv in d) if (now - kv.Value > CooldownSec * 4) _drop.Add(kv.Key);
            foreach (var k in _drop) d.Remove(k);
        }

        readonly Dictionary<string, double> _navSaid = new Dictionary<string, double>();
        public const double NavCooldownSec = 60;

        /// <summary>A navigation line (gravity edge, asteroid field, route set), least urgent of all; the same one at most once a minute.</summary>
        public void Nav(NavEvent e, EyeSettings s, double now)
        {
            if (!s.Voice || !s.VoiceNav) return;
            string key = e.Kind + ":" + (e.Name ?? "");
            double t;
            if (_navSaid.TryGetValue(key, out t) && now - t < NavCooldownSec) return;
            _navSaid[key] = now;
            long id = 0; foreach (char ch in key) id = id * 31 + ch;
            Push(new VoiceLine { Kind = VoiceKind.Nav, ContactId = id, Text = NavPhrase(e, s.VoiceTheme, Said) }, null, now);
        }

        static readonly string[] PlainLeave = { "Leaving {n} gravity." }, PlainEnter = { "Entering {n} gravity." };
        static readonly string[] PlainFieldIn = { "Entering asteroid field." }, PlainFieldOut = { "Clear of the asteroid field." };
        static readonly string[] PlainRoute = { "Route set. {n}. Arrival in {t}." };
        static readonly string[] RyanLeave = { "Leaving {n} gravity. Try not to miss it.", "Out of {n}'s pull. Space again. Lovely.", "{n} gravity is behind us. Nothing to fall on now. Mostly." };
        static readonly string[] RyanEnter = { "We're in {n}'s gravity now. Down is a thing again.", "Entering {n} gravity. The ground does not move. Remember that.", "{n} has us. Watch the altitude." };
        static readonly string[] RyanFieldIn = { "Asteroid field. Big rocks, small ship. Steer.", "Rocks ahead. Lots of them. Fun.", "We're in the rocks. Eyes open." };
        static readonly string[] RyanFieldOut = { "Out of the rocks. Told you it was fine.", "Clear of the asteroids. You can breathe now." };
        static readonly string[] RyanRoute = { "Route set for {n}. {t}. Pack a lunch.", "{n}. {t} out. I'll wake you when we're close.", "Heading for {n}. {t}, give or take a disaster." };

        public static string NavPhrase(NavEvent e, string theme, int turn)
        {
            bool ryan = string.Equals(theme, "ryan", StringComparison.OrdinalIgnoreCase);
            string[] set;
            switch (e.Kind)
            {
                case NavEventKind.LeaveGravity: set = ryan ? RyanLeave : PlainLeave; break;
                case NavEventKind.EnterGravity: set = ryan ? RyanEnter : PlainEnter; break;
                case NavEventKind.EnterField: set = ryan ? RyanFieldIn : PlainFieldIn; break;
                case NavEventKind.LeaveField: set = ryan ? RyanFieldOut : PlainFieldOut; break;
                default: set = ryan ? RyanRoute : PlainRoute; break;
            }
            string line = set[((turn % set.Length) + set.Length) % set.Length];
            line = line.Replace("{n}", Speak(e.Name)).Replace("{t}", Duration(e.Seconds));
            return line.Length > 0 ? char.ToUpperInvariant(line[0]) + line.Substring(1) : line;
        }

        /// <summary>A travel time in words: seconds, minutes, or hours with one decimal.</summary>
        public static string Duration(double sec)
        {
            if (sec <= 0 || double.IsNaN(sec) || double.IsInfinity(sec)) return "unknown time";
            if (sec < 90) return Seconds(sec);
            if (sec < 5400) { int m = (int)Math.Round(sec / 60); return Number(m) + (m == 1 ? " minute" : " minutes"); }
            double h = sec / 3600; int whole = (int)Math.Floor(h), tenth = (int)Math.Round((h - whole) * 10);
            if (tenth == 10) { whole++; tenth = 0; }
            return Number(whole) + (tenth > 0 ? " point " + Number(tenth) : "") + (whole == 1 && tenth == 0 ? " hour" : " hours");
        }

        /// <summary>Take the next line to say, most urgent first.</summary>
        public bool Next(out VoiceLine l)
        {
            if (Queue.Count == 0) { l = new VoiceLine(); return false; }
            l = Queue[0]; Queue.RemoveAt(0);
            return true;
        }

        // ---- themes ---------------------------------------------------------
        //
        // "plain": the bare facts. "ryan": the same facts said the way a
        // sarcastic, unflappable old soldier-scientist would say them - David's
        // chosen theme, after the Jon Ryan character of Craig Robertson's
        // Forever series. Every line here is original; none is from the books.
        // {n} name, {t} time, {d} distance.

        static readonly string[] PlainCollision = { "Collision warning. {n}. {t}." };
        /// <summary>A static base cannot dodge: the same warning says what is coming at it.</summary>
        static readonly string[] PlainIncoming = { "Incoming. {n}. {t}." };
        static readonly string[] PlainHostile = { "Hostile contact. {n}. {d}." };
        static readonly string[] PlainClear = { "All clear." };

        static readonly string[] RyanCollision =
        {
            "Hey. {n} is about to hit us in {t}. Somebody steer.",
            "{n}, {t} out and closing. I'd rather not be a pancake today.",
            "Collision coming. {n}. {t}. This is me being calm.",
            "We are about to trade paint with {n}. {t}. Move.",
            "Brace. Or better yet, dodge. {n}, {t}.",
        };
        /// <summary>A base cannot steer or dodge: what is coming at it, and brace.</summary>
        static readonly string[] RyanIncoming =
        {
            "Incoming. {n}, {t}. The base is not going anywhere, so brace.",
            "{n} is headed straight for the base. {t}. Hold on to something.",
            "Heads up. {n} hits the base in {t}. Can't dodge, we're bolted down.",
        };
        static readonly string[] RyanHostile =
        {
            "Company. Hostile {n}, {d}. And they did not bring cookies.",
            "Hostile contact. {n}, {d}. Here we go again.",
            "{n} just showed up at {d}. Bad guys. Of course.",
            "Heads up. {n}, {d}. Not friendly. They never are.",
            "Got a hostile. {n}, {d}. Remember I said this.",
        };
        static readonly string[] RyanClear =
        {
            "All clear. See? Nothing to it.",
            "And they're gone. You're welcome.",
            "Clear. Back to doing nothing heroic.",
            "Threat's over. Breathe.",
        };

        /// <summary>One line for an alert, in the chosen theme; the variant turns over each time.</summary>
        public static string Phrase(VoiceKind k, string theme, string name, string time, string dist, int turn, bool onBase = false)
        {
            bool ryan = string.Equals(theme, "ryan", StringComparison.OrdinalIgnoreCase);
            string[] set = k == VoiceKind.Collision ? (onBase ? (ryan ? RyanIncoming : PlainIncoming) : (ryan ? RyanCollision : PlainCollision))
                         : k == VoiceKind.Hostile ? (ryan ? RyanHostile : PlainHostile)
                         : (ryan ? RyanClear : PlainClear);
            string line = set[((turn % set.Length) + set.Length) % set.Length];
            line = line.Replace("{n}", name).Replace("{t}", time).Replace("{d}", dist);
            // A sentence that starts with the name still starts with a capital.
            return line.Length > 0 ? char.ToUpperInvariant(line[0]) + line.Substring(1) : line;
        }

        public static string[] Themes { get { return new[] { "ryan", "plain" }; } }

        // ---- words ----------------------------------------------------------

        /// <summary>A name a speech engine reads well: letters, digits and spaces only.</summary>
        public static string Speak(string name)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char ch in EyeSettings.Ascii(name ?? ""))
            {
                char c = char.IsLetterOrDigit(ch) ? ch : ' ';
                if (c == ' ' && (sb.Length == 0 || sb[sb.Length - 1] == ' ')) continue;
                sb.Append(c);
            }
            string s = sb.ToString().Trim();
            if (s.Length > 32) s = s.Substring(0, 32).Trim();
            return s.Length > 0 ? s : "unknown";
        }

        public static string Seconds(double s)
        {
            int n = (int)Math.Max(1, Math.Round(s));
            return Number(n) + (n == 1 ? " second" : " seconds");
        }

        public static string Distance(double m)
        {
            if (m < 1000) return Number((int)Math.Round(m / 10) * 10) + " meters";
            double km = m / 1000;
            if (km < 10)
            {
                int whole = (int)Math.Floor(km), tenth = (int)Math.Round((km - whole) * 10);
                if (tenth == 10) { whole++; tenth = 0; }
                return Number(whole) + (tenth > 0 ? " point " + Number(tenth) : "") + (whole == 1 && tenth == 0 ? " kilometer" : " kilometers");
            }
            return Number((int)Math.Round(km)) + " kilometers";
        }

        static readonly string[] Ones = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
                                          "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen" };
        static readonly string[] Tens = { "", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };

        /// <summary>A whole number in words (0..999999), so every engine says it the same way.</summary>
        public static string Number(int n)
        {
            if (n < 0) return "minus " + Number(-n);
            if (n < 20) return Ones[n];
            if (n < 100) return Tens[n / 10] + (n % 10 > 0 ? " " + Ones[n % 10] : "");
            if (n < 1000) return Ones[n / 100] + " hundred" + (n % 100 > 0 ? " " + Number(n % 100) : "");
            if (n < 1000000) return Number(n / 1000) + " thousand" + (n % 1000 > 0 ? " " + Number(n % 1000) : "");
            return n.ToString();
        }
    }
}
