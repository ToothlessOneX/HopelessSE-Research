using System;
using System.Collections.Generic;
using System.Text;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    // GRAMMAR - what the world says
    // ==================================================================
    //
    // A Tracery-style grammar expander. Kate Compton designed the notation
    // and it is the thing behind an enormous number of generative bots;
    // josh-perry/Tracery.Net is the .NET port. Neither is VENDORED here, and
    // the reason is the whitelist rather than the licence: Tracery.Net is
    // Apache-2.0 and could be pasted in, but it loads its grammars from JSON
    // and a mod script has no file I/O. So this is our own expander, written
    // against the XML config, and the design is credited to Compton.
    //
    // THIS FILE CALLS NOTHING. No Keen types, no I/O, no clock, no global
    // random. It is string in, string out, and the test harness runs it on a
    // machine with no game installed - same rule as the rest of the mod.
    //
    // WHAT IT IS FOR. Staff have names, jobs and a witness weight, and say
    // nothing at all. Station names, job postings, contraband rumours, what a
    // dealer greets you with, what a warden says when your standing is poor -
    // all of it is grammar work, and a grammar is data a server owner can
    // edit in the config without touching code.
    //
    // NOTATION
    //
    //     #symbol#            expand a rule, chosen at random
    //     #symbol.capitalize# expand, then apply a modifier
    //     [key:value]         bind a temporary symbol for the rest of the
    //                         expansion - this is how a sentence refers to
    //                         the same person twice
    //     [key:#other#]       bind the RESULT of an expansion
    //     \#                  a literal hash
    //
    // DETERMINISM IS THE POINT, not a detail. Every draw comes from a
    // DeterministicRandom the caller supplies, so a station seeded from its
    // own encounter id has the same name and the same rumours after a
    // reload. A grammar wired to an ambient Random would give the frontier a
    // fresh set of place names every time somebody restarted, which is worse
    // than having none.
    // ==================================================================

    /// <summary>One symbol and everything it can expand to. XML-serializable.</summary>
    public class GrammarRule
    {
        public string Symbol = "";
        public List<string> Expansions = new List<string>();

        public GrammarRule() { }

        public GrammarRule(string symbol, params string[] expansions)
        {
            Symbol = symbol;
            Expansions = new List<string>(expansions ?? new string[0]);
        }
    }

    /// <summary>
    /// A set of rules that turns "#greeting#" into something a person says.
    ///
    /// Not thread safe, and does not need to be: expansion happens on the
    /// game thread inside the personnel keeper.
    /// </summary>
    public class Grammar
    {
        /// <summary>
        /// Stops a cyclic grammar from hanging the session. A rule that
        /// expands to itself is a mistake somebody will make in the config,
        /// and the mod must survive it rather than lock the game up.
        /// </summary>
        public const int MaxDepth = 24;

        /// <summary>Cap on output length, for the same reason.</summary>
        public const int MaxLength = 4000;

        private readonly Dictionary<string, List<string>> _rules =
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Symbols bound by [key:value] during one expansion.</summary>
        private readonly Dictionary<string, string> _bindings =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Set when an expansion hit the depth or length guard. The caller
        /// logs it once rather than the expander throwing - a bad grammar
        /// should cost you a dull sentence, not a dead feature.
        /// </summary>
        public bool LastExpansionTruncated { get; private set; }

        public int SymbolCount { get { return _rules.Count; } }

        public Grammar() { }

        public Grammar(IEnumerable<GrammarRule> rules)
        {
            if (rules == null) return;
            foreach (var rule in rules) Add(rule);
        }

        // ----------------------------------------------------------------
        //  Building
        // ----------------------------------------------------------------

        public void Add(GrammarRule rule)
        {
            if (rule == null || string.IsNullOrEmpty(rule.Symbol)) return;
            Add(rule.Symbol, rule.Expansions == null
                ? new string[0] : rule.Expansions.ToArray());
        }

        /// <summary>
        /// Add expansions for a symbol. Adding twice EXTENDS rather than
        /// replaces, so a content pack can widen a vocabulary the base mod
        /// shipped without having to restate it.
        /// </summary>
        public void Add(string symbol, params string[] expansions)
        {
            if (string.IsNullOrEmpty(symbol) || expansions == null) return;

            List<string> list;
            if (!_rules.TryGetValue(symbol, out list))
            {
                list = new List<string>();
                _rules[symbol] = list;
            }
            for (int i = 0; i < expansions.Length; i++)
                if (expansions[i] != null) list.Add(expansions[i]);
        }

        public bool Has(string symbol)
        {
            return !string.IsNullOrEmpty(symbol) && _rules.ContainsKey(symbol);
        }

        /// <summary>
        /// Bind a symbol for every expansion from now on - the caller's
        /// facts, as opposed to the grammar's vocabulary. A storekeeper's
        /// own name goes in here, not in the rules.
        /// </summary>
        public void Bind(string symbol, string value)
        {
            if (string.IsNullOrEmpty(symbol)) return;
            _bindings[symbol] = value ?? "";
        }

        public void ClearBindings() { _bindings.Clear(); }

        /// <summary>
        /// Every symbol referenced by a rule that has no rule of its own.
        ///
        /// This is the config validator: a typo in "#storekeeprer#" produces
        /// a sentence with a stray token in it, and finding that at load is
        /// worth far more than finding it in a screenshot.
        /// </summary>
        public List<string> MissingSymbols()
        {
            var missing = new List<string>();
            foreach (var pair in _rules)
                for (int i = 0; i < pair.Value.Count; i++)
                    CollectReferences(pair.Value[i], missing);
            return missing;
        }

        private void CollectReferences(string text, List<string> missing)
        {
            if (string.IsNullOrEmpty(text)) return;
            int i = 0;
            while (i < text.Length)
            {
                if (text[i] == '\\') { i += 2; continue; }
                if (text[i] != '#') { i++; continue; }

                int close = IndexOfUnescaped(text, '#', i + 1);
                if (close < 0) return;

                string token = text.Substring(i + 1, close - i - 1);
                int dot = token.IndexOf('.');
                string symbol = dot >= 0 ? token.Substring(0, dot) : token;

                if (symbol.Length > 0 && !_rules.ContainsKey(symbol) &&
                    !_bindings.ContainsKey(symbol) && !missing.Contains(symbol))
                    missing.Add(symbol);

                i = close + 1;
            }
        }

        // ----------------------------------------------------------------
        //  Expanding
        // ----------------------------------------------------------------

        /// <summary>
        /// Expand a symbol by name. The usual entry point:
        /// Flatten("greeting", rng).
        /// </summary>
        public string Flatten(string origin, DeterministicRandom rng)
        {
            return Expand("#" + origin + "#", rng);
        }

        /// <summary>Expand a template that may contain #symbols# and [bindings].</summary>
        public string Expand(string text, DeterministicRandom rng)
        {
            LastExpansionTruncated = false;
            if (string.IsNullOrEmpty(text)) return "";

            // Bindings made inside one expansion must not leak into the next
            // sentence, but bindings the CALLER made must survive it.
            var scoped = new Dictionary<string, string>(_bindings, StringComparer.OrdinalIgnoreCase);
            var sb = new StringBuilder();
            ExpandInto(sb, text, rng, scoped, 0);
            return sb.ToString();
        }

        private void ExpandInto(StringBuilder sb, string text, DeterministicRandom rng,
                                Dictionary<string, string> scope, int depth)
        {
            if (text == null) return;
            if (depth > MaxDepth || sb.Length > MaxLength)
            {
                LastExpansionTruncated = true;
                return;
            }

            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];

                if (c == '\\' && i + 1 < text.Length)
                {
                    sb.Append(text[i + 1]);
                    i += 2;
                    continue;
                }

                if (c == '[')
                {
                    int close = IndexOfUnescaped(text, ']', i + 1);
                    if (close < 0) { sb.Append(c); i++; continue; }
                    ApplyBinding(text.Substring(i + 1, close - i - 1), rng, scope, depth);
                    i = close + 1;
                    continue;
                }

                if (c == '#')
                {
                    int close = IndexOfUnescaped(text, '#', i + 1);
                    if (close < 0) { sb.Append(c); i++; continue; }

                    // "##" is an empty token, not a symbol. Emit nothing.
                    if (close == i + 1) { i = close + 1; continue; }

                    string token = text.Substring(i + 1, close - i - 1);
                    sb.Append(ExpandToken(token, rng, scope, depth));
                    i = close + 1;
                    continue;
                }

                sb.Append(c);
                i++;
            }
        }

        private string ExpandToken(string token, DeterministicRandom rng,
                                   Dictionary<string, string> scope, int depth)
        {
            // A token may carry its own bindings: #[mood:angry]line#
            while (token.Length > 0 && token[0] == '[')
            {
                int close = IndexOfUnescaped(token, ']', 1);
                if (close < 0) break;
                ApplyBinding(token.Substring(1, close - 1), rng, scope, depth);
                token = token.Substring(close + 1);
            }

            var parts = token.Split('.');
            string symbol = parts[0];
            if (symbol.Length == 0) return "";

            string chosen;
            if (scope.TryGetValue(symbol, out chosen))
            {
                // A binding is a finished string, but it may itself contain
                // symbols if it was bound from a literal.
                var inner = new StringBuilder();
                ExpandInto(inner, chosen, rng, scope, depth + 1);
                chosen = inner.ToString();
            }
            else
            {
                List<string> options;
                if (!_rules.TryGetValue(symbol, out options) || options.Count == 0)
                    return "((" + symbol + "))";   // visible, and greppable in a log

                string pick = options[Index(rng, options.Count)];
                var inner = new StringBuilder();
                ExpandInto(inner, pick, rng, scope, depth + 1);
                chosen = inner.ToString();
            }

            for (int m = 1; m < parts.Length; m++)
                chosen = Modify(chosen, parts[m]);

            return chosen;
        }

        private void ApplyBinding(string body, DeterministicRandom rng,
                                  Dictionary<string, string> scope, int depth)
        {
            if (string.IsNullOrEmpty(body)) return;

            int colon = body.IndexOf(':');
            if (colon < 0)
            {
                // [symbol] with no value binds the symbol to one draw of
                // itself, which is how the same person is referred to twice.
                string key = body.Trim();
                if (key.Length == 0) return;
                var one = new StringBuilder();
                ExpandInto(one, "#" + key + "#", rng, scope, depth + 1);
                scope[key] = one.ToString();
                return;
            }

            string name = body.Substring(0, colon).Trim();
            string value = body.Substring(colon + 1);
            if (name.Length == 0) return;

            var sb = new StringBuilder();
            ExpandInto(sb, value, rng, scope, depth + 1);
            scope[name] = sb.ToString();
        }

        private static int Index(DeterministicRandom rng, int count)
        {
            if (count <= 1) return 0;
            return rng == null ? 0 : rng.NextIndex(count);
        }

        private static int IndexOfUnescaped(string text, char target, int from)
        {
            for (int i = from; i < text.Length; i++)
            {
                if (text[i] == '\\') { i++; continue; }
                if (text[i] == target) return i;
            }
            return -1;
        }

        // ----------------------------------------------------------------
        //  Modifiers
        // ----------------------------------------------------------------

        /// <summary>
        /// Tracery's standard modifier set. Deliberately small: every one of
        /// these is a guess about English, and a wrong guess in a sentence an
        /// NPC says is more visible than a missing feature.
        /// </summary>
        public static string Modify(string value, string modifier)
        {
            if (string.IsNullOrEmpty(value) || string.IsNullOrEmpty(modifier)) return value;

            switch (modifier.Trim().ToLowerInvariant())
            {
                case "capitalize": return Capitalize(value);
                case "capitalizeall": return CapitalizeAll(value);
                case "uppercase": case "upper": return value.ToUpperInvariant();
                case "lowercase": case "lower": return value.ToLowerInvariant();
                case "a": return Article(value) + value;
                case "s": return Pluralize(value);
                case "ed": return PastTense(value);
                case "trim": return value.Trim();
                default: return value;
            }
        }

        private static string Capitalize(string v)
        {
            for (int i = 0; i < v.Length; i++)
            {
                if (char.IsLetter(v[i]))
                    return v.Substring(0, i) + char.ToUpperInvariant(v[i]) + v.Substring(i + 1);
            }
            return v;
        }

        private static string CapitalizeAll(string v)
        {
            var sb = new StringBuilder(v.Length);
            bool boundary = true;
            for (int i = 0; i < v.Length; i++)
            {
                char c = v[i];
                sb.Append(boundary && char.IsLetter(c) ? char.ToUpperInvariant(c) : c);
                boundary = !char.IsLetter(c) && c != '\'';
            }
            return sb.ToString();
        }

        /// <summary>
        /// "a" or "an". Uses the WRITTEN letter, which is right far more
        /// often than it is wrong and is what every Tracery does.
        /// </summary>
        private static string Article(string v)
        {
            for (int i = 0; i < v.Length; i++)
            {
                if (!char.IsLetter(v[i])) continue;
                char c = char.ToLowerInvariant(v[i]);
                return (c == 'a' || c == 'e' || c == 'i' || c == 'o' || c == 'u') ? "an " : "a ";
            }
            return "a ";
        }

        private static string Pluralize(string v)
        {
            if (v.Length == 0) return v;
            char last = char.ToLowerInvariant(v[v.Length - 1]);
            char prev = v.Length > 1 ? char.ToLowerInvariant(v[v.Length - 2]) : ' ';

            if (last == 'y' && !IsVowel(prev)) return v.Substring(0, v.Length - 1) + "ies";
            if (last == 's' || last == 'x' || last == 'z') return v + "es";
            if (last == 'h' && (prev == 'c' || prev == 's')) return v + "es";
            return v + "s";
        }

        private static string PastTense(string v)
        {
            if (v.Length == 0) return v;
            char last = char.ToLowerInvariant(v[v.Length - 1]);
            char prev = v.Length > 1 ? char.ToLowerInvariant(v[v.Length - 2]) : ' ';

            if (last == 'e') return v + "d";
            if (last == 'y' && !IsVowel(prev)) return v.Substring(0, v.Length - 1) + "ied";
            return v + "ed";
        }

        private static bool IsVowel(char c)
        {
            return c == 'a' || c == 'e' || c == 'i' || c == 'o' || c == 'u';
        }
    }
}
