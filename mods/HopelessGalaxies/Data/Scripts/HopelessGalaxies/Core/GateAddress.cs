// EVERY SYSTEM HAS A GATE ADDRESS: SIX GLYPHS, NONE REPEATED.
//
// Owner, 2026-10-22: every address is available to every player from the start. So an address is not a
// secret to be learned. It is a NAME the dial understands, and the one property that matters is that it
// NEVER CHANGES for a given world: a player who wrote down home's address last month must still reach home.
//
// HOW IT STAYS FIXED. An address comes from the galaxy seed and the system's INDEX only -- never from where
// the system is, its planets or any generator setting -- so a generator change cannot move one. Systems are
// numbered 0 (home) upward; adding systems appends indices. Collisions are resolved in index order, so system
// k's address depends only on systems 0..k: adding system 65 can never change the address of system 12.
//
// 36 x 35 x 34 x 33 x 32 x 31 = 1,402,410,240 addresses, so a mistyped one almost never reaches a real system;
// the dial refuses it.
//
// A BUILT gate may carry a 7th glyph to pick one gate in a system (stage G2). Six glyphs reach the system's
// main gate.
//
// TEXT FORM, for chat and logs: glyph numbers 00-35 joined by '-', e.g. "07-22-13-31-04-18". The parser
// takes '-', ' ', ',' or '.' between them.
using System;
using System.Collections.Generic;
using System.Text;

namespace HopelessGalaxies.Core
{
    public sealed class GateAddress : IEquatable<GateAddress>
    {
        public const int Length = 6;
        readonly byte[] m_g;
        public GateAddress(byte[] glyphs) { m_g = (byte[])glyphs.Clone(); }
        public int Count { get { return m_g.Length; } }
        public int this[int i] { get { return m_g[i]; } }
        /// <summary>The system part: the first six glyphs.</summary>
        public string SystemKey { get { return Format(m_g, Math.Min(Length, m_g.Length)); } }
        public override string ToString() { return Format(m_g, m_g.Length); }

        static string Format(byte[] g, int n)
        {
            var sb = new StringBuilder(n * 3);
            for (int i = 0; i < n; i++) { if (i > 0) sb.Append('-'); sb.Append(g[i].ToString("00")); }
            return sb.ToString();
        }

        public bool Equals(GateAddress o)
        {
            if (ReferenceEquals(o, null) || o.m_g.Length != m_g.Length) return false;
            for (int i = 0; i < m_g.Length; i++) if (o.m_g[i] != m_g[i]) return false;
            return true;
        }
        public override bool Equals(object o) { return Equals(o as GateAddress); }
        public override int GetHashCode() { int h = 17; foreach (var b in m_g) h = h * 37 + b; return h; }

        /// <summary>Six or seven glyph numbers, each 0..35, none repeated. Null and a reason otherwise.</summary>
        public static GateAddress Parse(string text, out string why)
        {
            why = null;
            if (string.IsNullOrEmpty(text)) { why = "no address given"; return null; }
            var parts = text.Trim().Split(new[] { '-', ' ', ',', '.' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != Length && parts.Length != Length + 1) { why = "an address is " + Length + " glyphs (or " + (Length + 1) + " for one built gate); got " + parts.Length; return null; }
            var g = new byte[parts.Length];
            var seen = new bool[GateGlyphs.Count];
            for (int i = 0; i < parts.Length; i++)
            {
                int v;
                if (!int.TryParse(parts[i], out v) || v < 0 || v >= GateGlyphs.Count) { why = "'" + parts[i] + "' is not a glyph number (00-" + (GateGlyphs.Count - 1) + ")"; return null; }
                if (seen[v]) { why = "glyph " + v.ToString("00") + " appears twice; no address repeats a glyph"; return null; }
                seen[v] = true; g[i] = (byte)v;
            }
            return new GateAddress(g);
        }
    }

    /// <summary>The addresses of every system in one galaxy, and the reverse lookup.</summary>
    public sealed class GateNetwork
    {
        readonly List<GateAddress> m_bySystem = new List<GateAddress>();
        readonly Dictionary<string, int> m_byKey = new Dictionary<string, int>();
        public int Count { get { return m_bySystem.Count; } }
        /// <summary>How many draws were thrown away because another system already had that address.</summary>
        public int Collisions { get; private set; }

        public GateAddress Of(int system) { return system >= 0 && system < m_bySystem.Count ? m_bySystem[system] : null; }

        /// <summary>The system a dialled address reaches (its first six glyphs), or -1.</summary>
        public int SystemOf(GateAddress a)
        {
            int s;
            return a != null && a.Count >= GateAddress.Length && m_byKey.TryGetValue(a.SystemKey, out s) ? s : -1;
        }

        /// <summary>Addresses for systems 0..systems-1. Depends on the seed and the count only.</summary>
        public static GateNetwork Build(ulong galaxySeed, int systems) { return Build(galaxySeed, systems, null); }

        /// <param name="stream">test hook: the seed of system i's draw stream (null = the real one)</param>
        public static GateNetwork Build(ulong galaxySeed, int systems, Func<int, ulong> stream)
        {
            var n = new GateNetwork();
            for (int i = 0; i < systems; i++)
            {
                var rng = new DeterministicRandom(stream != null ? stream(i) : SeedFactory.Derive(galaxySeed, "gate-address", i));
                while (true)
                {
                    var a = Draw(rng);
                    if (n.m_byKey.ContainsKey(a.SystemKey)) { n.Collisions++; continue; }
                    n.m_byKey[a.SystemKey] = i; n.m_bySystem.Add(a);
                    break;
                }
            }
            return n;
        }

        /// <summary>Six distinct glyphs: a partial Fisher-Yates shuffle of 0..35.</summary>
        static GateAddress Draw(DeterministicRandom rng)
        {
            var pool = new byte[GateGlyphs.Count];
            for (int i = 0; i < pool.Length; i++) pool[i] = (byte)i;
            var g = new byte[GateAddress.Length];
            for (int i = 0; i < g.Length; i++)
            {
                int j = rng.NextInt(i, pool.Length);
                byte t = pool[i]; pool[i] = pool[j]; pool[j] = t;
                g[i] = pool[i];
            }
            return new GateAddress(g);
        }
    }
}
