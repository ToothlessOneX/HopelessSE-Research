// Probe (v0.22.0, owner 2026-11-01 22:18: "if it isnt logging then you are missing a probe. you need to be able to see everything that
// happens within this plugin. fix that"). One place that every part of the plugin reports to:
//   Count(key)      an outcome or a reason something did not happen ("fish.fill.skip.no_room"); cheap, any thread
//   Set(key, text)  a state ("fish.here" = "kelp cell 12,40, 14 m"); logged when it changes (at most once in 10 s a key; the changes
//                   in between are counted and the last one is in the report)
//   Error(key, e)   a fault: counted, the first 3 of each key logged with the stack, then every 100th as one line
//   Time(key, ms)   how long a task took (count, mean, max for the minute)
//   Gauge(key, f)   a value read only when reporting (for hot paths that keep their own fields: the material swap runs on the game's
//                   worker threads millions of times a minute and must not lock)
// Every 60 s: "probe report" in HopelessBiosphere.log (counters that changed with their change, notes, gauges, timings) and the whole
// state in HopelessBiosphere.probe.txt (overwritten). Chat: /seabed probe [prefix]. Probes never throw.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace HopelessBiosphere
{
    static class Probe
    {
        static readonly object L = new object();
        static readonly Dictionary<string, long> C = new Dictionary<string, long>(), CLast = new Dictionary<string, long>();
        static readonly Dictionary<string, string> N = new Dictionary<string, string>();
        static readonly Dictionary<string, DateTime> NSaid = new Dictionary<string, DateTime>();
        static readonly Dictionary<string, int> NHeld = new Dictionary<string, int>();
        static readonly Dictionary<string, Func<string>> G = new Dictionary<string, Func<string>>();
        sealed class Tm { public long N, NAll; public double Sum, Max, MaxAll; }
        static readonly Dictionary<string, Tm> T = new Dictionary<string, Tm>();
        static DateTime _last = DateTime.Now; internal static readonly DateTime Started = DateTime.Now;

        internal static void Count(string k, long n = 1) { try { lock (L) { long v; C.TryGetValue(k, out v); C[k] = v + n; } } catch { } }

        internal static void Set(string k, string v)
        {
            try
            {
                bool say = false; int held = 0;
                lock (L)
                {
                    string o; N.TryGetValue(k, out o); if (o == v) return; N[k] = v;
                    DateTime t; if (!NSaid.TryGetValue(k, out t) || (DateTime.Now - t).TotalSeconds >= 10) { say = true; NSaid[k] = DateTime.Now; NHeld.TryGetValue(k, out held); NHeld[k] = 0; }
                    else { int h; NHeld.TryGetValue(k, out h); NHeld[k] = h + 1; }
                }
                if (say) Plugin.Log("probe " + k + ": " + v + (held > 0 ? " (" + held + " changes in between not shown)" : ""));
            }
            catch { }
        }

        internal static void Error(string k, Exception e)
        {
            try
            {
                long n; lock (L) { C.TryGetValue("error." + k, out n); C["error." + k] = ++n; }
                if (n <= 3) Plugin.Log("ERROR " + k + " (" + n + "): " + e);
                else if (n % 100 == 0) Plugin.Log("ERROR " + k + " (" + n + " times): " + e.GetType().Name + ": " + e.Message);
            }
            catch { }
        }

        internal static void Time(string k, double ms)
        {
            try { lock (L) { Tm t; if (!T.TryGetValue(k, out t)) T[k] = t = new Tm(); t.N++; t.NAll++; t.Sum += ms; if (ms > t.Max) t.Max = ms; if (ms > t.MaxAll) t.MaxAll = ms; } } catch { }
        }

        internal static void Gauge(string k, Func<string> f) { lock (L) G[k] = f; }

        /// <summary>Game thread, every frame: the report once a minute.</summary>
        internal static void Tick()
        {
            if ((DateTime.Now - _last).TotalSeconds < 60) return;
            _last = DateTime.Now;
            try
            {
                var lines = Lines(null, true);
                Plugin.Log("probe report (" + (DateTime.Now - Started).TotalMinutes.ToString("0") + " min since start):\r\n    " + string.Join("\r\n    ", lines));
                File.WriteAllText(Path.Combine(Plugin.Folder, "HopelessBiosphere.probe.txt"), "HopelessBiosphere v" + Plugin.Version + " probe snapshot " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n" + string.Join("\r\n", Lines(null, false)) + "\r\n");
                lock (L) { foreach (var kv in C) CLast[kv.Key] = kv.Value; foreach (var t in T.Values) { t.N = 0; t.Sum = 0; t.Max = 0; } }
            }
            catch (Exception e) { try { Plugin.Log("probe report failed: " + e); } catch { } }
        }

        /// <summary>The report: grouped by the key's first part. changedOnly: counters that moved since the last report (with the change).</summary>
        internal static List<string> Lines(string prefix, bool changedOnly)
        {
            var g = new SortedDictionary<string, List<string>>();
            Action<string, string> add = (k, s) => { if (prefix != null && !k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return; string grp = k.Contains('.') ? k.Substring(0, k.IndexOf('.')) : k; List<string> l; if (!g.TryGetValue(grp, out l)) g[grp] = l = new List<string>(); l.Add(s); };
            Dictionary<string, Func<string>> gauges;
            lock (L)
            {
                foreach (var kv in C.OrderBy(x => x.Key)) { long was; CLast.TryGetValue(kv.Key, out was); if (changedOnly && was == kv.Value) continue; add(kv.Key, kv.Key + " " + kv.Value + (changedOnly ? " (+" + (kv.Value - was) + ")" : "")); }
                foreach (var kv in N.OrderBy(x => x.Key)) { int h; NHeld.TryGetValue(kv.Key, out h); add(kv.Key, kv.Key + " = " + kv.Value + (h > 0 ? " [" + h + " unlogged changes]" : "")); }
                foreach (var kv in T.OrderBy(x => x.Key)) { var t = kv.Value; if (changedOnly && t.N == 0) continue; add(kv.Key, kv.Key + ": " + (t.N > 0 ? t.N + " runs, mean " + (t.Sum / t.N).ToString("0.000") + " ms, max " + t.Max.ToString("0.000") + " ms this minute; " : "") + "max ever " + t.MaxAll.ToString("0.000") + " ms in " + t.NAll + " runs"); }
                gauges = new Dictionary<string, Func<string>>(G);
            }
            foreach (var kv in gauges.OrderBy(x => x.Key)) { string v; try { v = kv.Value(); } catch (Exception e) { v = "(gauge failed: " + e.Message + ")"; } add(kv.Key, kv.Key + " = " + v); }
            var sb = new List<string>();
            foreach (var kv in g) sb.Add("[" + kv.Key + "] " + string.Join("; ", kv.Value));
            return sb;
        }
    }

    /// <summary>Times a block for Probe.Time and reports its fault to Probe.Error (the caller decides whether to go on).</summary>
    struct ProbeTimer : IDisposable
    {
        readonly string _k; readonly System.Diagnostics.Stopwatch _sw;
        public ProbeTimer(string k) { _k = k; _sw = System.Diagnostics.Stopwatch.StartNew(); }
        public void Dispose() { Probe.Time(_k, _sw.Elapsed.TotalMilliseconds); }
    }
}
