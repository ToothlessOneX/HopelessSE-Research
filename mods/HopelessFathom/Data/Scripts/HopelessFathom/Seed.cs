using System;
using System.Text;

// PORT 2026-10-03: brought into Fathom from this author's own ProcSys v3 (Core/Seed.cs),
// unchanged but for the namespace. The climate's draws and the obliquity are seeded, so the
// same world gives the same sea every time it loads -- which is the whole reason a
// deterministic generator is used instead of Random.

namespace HopelessFathom
{
    public static class SeedFactory
    {
        public static ulong Derive(ulong parent, string scope, int index = 0)
        {
            ulong h = 0xcbf29ce484222325UL ^ parent;
            byte[] b = Encoding.UTF8.GetBytes(scope ?? "");
            for (int i = 0; i < b.Length; i++) { h ^= b[i]; h *= 0x100000001b3UL; }
            h ^= (ulong)index; h *= 0x100000001b3UL; h ^= (ulong)(index >> 16);
            return Mix(h);
        }
        static ulong Mix(ulong v)
        {
            v += 0x9E3779B97F4A7C15UL;
            v = (v ^ (v >> 30)) * 0xBF58476D1CE4E5B9UL;
            v = (v ^ (v >> 27)) * 0x94D049BB133111EBUL;
            return v ^ (v >> 31);
        }
    }

    public sealed class DeterministicRandom
    {
        ulong m_state;
        public DeterministicRandom(ulong seed) { m_state = seed; }
        public ulong NextUInt64()
        {
            m_state += 0x9E3779B97F4A7C15UL;
            ulong v = m_state;
            v = (v ^ (v >> 30)) * 0xBF58476D1CE4E5B9UL;
            v = (v ^ (v >> 27)) * 0x94D049BB133111EBUL;
            return v ^ (v >> 31);
        }
        public double NextDouble() { return (NextUInt64() >> 11) * 1.1102230246251565E-16; }
        public double NextDouble(double a, double b) { return a + (b - a) * NextDouble(); }
        public int NextInt(int a, int b) { return a + (int)(NextDouble() * (b - a)); }
    }
}
