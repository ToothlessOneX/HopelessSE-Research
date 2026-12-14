// Hopeless Inventory -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// THE LEDGER. PURE (no game types).
// 1 Events: every move and assembler order the manager makes (time, kind, item, amount, from, to); last MaxEvents.
// 2 In / out: each scan's stock is compared with the last one. A rise is IN (made, mined, ground, docked in),
//   a fall is OUT (used, welded, removed). Moves inside the ship change nothing, so they never count.
// 3 Rates: a sample of the IN/OUT totals every SampleEvery seconds, kept for one hour; rate = change over the window.
// Time = the game's clock in seconds (GameDateTime: start date + ElapsedGameTime, saved with the world; measured).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HopelessInventory
{
    public class Ledger
    {
        public const int MaxEvents = 300, Version = 1;
        public const double SampleEvery = 60, Window = 3600;

        public struct Ev
        {
            public double T; public char Kind; public string Key, From, To; public double Amount;
            public string KindName()
            {
                return Kind == 'S' ? "sorted" : Kind == 'R' ? "to refinery" : Kind == 'F' ? "fuel" : Kind == 'Q' ? "queued" : Kind == 'I' ? "ice" : Kind == 'A' ? "ammo" : Kind == 'B' ? "bottle" : Kind == 'G' ? "gravel out"
                    : Kind == 'U' ? "unloaded" : Kind == 'L' ? "loaded" : Kind == 'D' ? "to disassembly" : Kind == 'K' ? "locker" : Kind == 'T' ? "trash out" : "?";
            }
            public string Text()
            {
                string k = KindName();
                return k + " " + Layout.Count(Amount) + " " + Items.Display(Key) + (Kind == 'Q' ? " on " + To : " " + From + " > " + To);
            }
        }
        class Sample { public double T; public Dictionary<string, double> In = new Dictionary<string, double>(), Out = new Dictionary<string, double>(), Stock = new Dictionary<string, double>(); }

        public readonly List<Ev> Events = new List<Ev>();
        public readonly Dictionary<string, double> In = new Dictionary<string, double>(), Out = new Dictionary<string, double>();
        readonly List<Sample> m_samples = new List<Sample>();
        Dictionary<string, double> m_prev;
        public double Start = -1, Last = -1;
        public int Observations;

        public void Add(double t, char kind, string key, double amount, string from, string to)
        {
            Events.Add(new Ev { T = t, Kind = kind, Key = key, Amount = amount, From = Clean(from), To = Clean(to) });
            if (Events.Count > MaxEvents) Events.RemoveRange(0, Events.Count - MaxEvents);
        }
        static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\n', ' '); }

        /// One scan. stock = every item on the ship now. The first scan (and the first after a load) only sets the base.
        public void Observe(double t, Dictionary<string, double> stock)
        {
            if (Start < 0) Start = t;
            if (m_prev != null && t >= Last)
            {
                foreach (var kv in stock) { double p; m_prev.TryGetValue(kv.Key, out p); Step(kv.Key, kv.Value - p); }
                foreach (var kv in m_prev) if (!stock.ContainsKey(kv.Key)) Step(kv.Key, -kv.Value);
            }
            m_prev = new Dictionary<string, double>(stock);
            Last = t; Observations++;
            if (m_samples.Count == 0 || t - m_samples[m_samples.Count - 1].T >= SampleEvery)
            {
                m_samples.Add(new Sample { T = t, In = new Dictionary<string, double>(In), Out = new Dictionary<string, double>(Out), Stock = new Dictionary<string, double>(stock) });
                while (m_samples.Count > 2 && t - m_samples[1].T >= Window) m_samples.RemoveAt(0);
            }
        }
        void Step(string key, double d)
        {
            if (Math.Abs(d) < 1e-6) return;
            var tbl = d > 0 ? In : Out; double a; tbl.TryGetValue(key, out a); tbl[key] = a + Math.Abs(d);
        }

        /// Per hour over the last hour (or since the start, at least 2 minutes). False when there is not enough data yet.
        public bool Rate(string key, out double inPerH, out double outPerH)
        {
            inPerH = outPerH = 0;
            if (m_samples.Count == 0) return false;
            var o = m_samples[0]; double dt = Last - o.T;
            if (dt < 120) return false;
            double a, b; In.TryGetValue(key, out a); o.In.TryGetValue(key, out b); inPerH = (a - b) * 3600 / dt;
            Out.TryGetValue(key, out a); o.Out.TryGetValue(key, out b); outPerH = (a - b) * 3600 / dt;
            return true;
        }
        public double WindowHours { get { return m_samples.Count == 0 ? 0 : (Last - m_samples[0].T) / 3600; } }

        /// Hours the stock lasts at the net use of the last hour; +inf when it is not going down.
        public static double Lasts(double stock, double inPerH, double outPerH)
        {
            double net = outPerH - inPerH; return net > 1e-9 ? stock / net : double.PositiveInfinity;
        }

        /// Keys with any IN or OUT in the window, busiest first.
        public List<string> Busiest(int n)
        {
            var l = new List<KeyValuePair<string, double>>();
            var keys = new HashSet<string>(In.Keys); keys.UnionWith(Out.Keys);
            foreach (var k in keys) { double i, o; if (Rate(k, out i, out o) && i + o > 0) l.Add(new KeyValuePair<string, double>(k, i + o)); }
            l.Sort((x, y) => y.Value.CompareTo(x.Value));
            var r = new List<string>(); for (int i = 0; i < l.Count && i < n; i++) r.Add(l[i].Key); return r;
        }

        /// Stock of key at each sample (one a minute, the last hour); missing = 0 once the item was seen. PURE.
        public List<KeyValuePair<double, double>> History(string key)
        {
            var o = new List<KeyValuePair<double, double>>(); bool seen = false;
            foreach (var s in m_samples)
            {
                double v; bool has = s.Stock.TryGetValue(key, out v);
                if (has) seen = true; else if (!seen || s.Stock.Count == 0) continue;
                o.Add(new KeyValuePair<double, double>(s.T, v));
            }
            return o;
        }
        /// Items with stock history, most samples first.
        public List<string> HistoryKeys()
        {
            var c = new Dictionary<string, int>();
            foreach (var s in m_samples) foreach (var k in s.Stock.Keys) { int n; c.TryGetValue(k, out n); c[k] = n + 1; }
            var l = new List<string>(c.Keys); l.Sort((a, b) => c[b] != c[a] ? c[b].CompareTo(c[a]) : string.CompareOrdinal(a, b)); return l;
        }

        /// Shift report: made, mined, used per hour over the window, and what runs out first. PURE.
        public List<string> Report(string baseName, Func<string, double> stockOf)
        {
            var o = new List<string>();
            o.Add(baseName + ": the last " + (WindowHours * 60).ToString("0") + " min");
            if (WindowHours < 2.0 / 60) { o.Add("measuring (needs 2 minutes)"); return o; }
            var made = new List<KeyValuePair<string, double>>(); var mined = new List<KeyValuePair<string, double>>(); var used = new List<KeyValuePair<string, double>>();
            string first = null; double firstH = double.PositiveInfinity;
            var keys = new HashSet<string>(In.Keys); keys.UnionWith(Out.Keys);
            foreach (var k in keys)
            {
                double i, ou; if (!Rate(k, out i, out ou)) continue;
                string t = Items.TypeOf(k); double net = i - ou;
                if (t == "Component" && net > 0) made.Add(new KeyValuePair<string, double>(k, net));
                else if (t == "Ore" && net > 0) mined.Add(new KeyValuePair<string, double>(k, net));
                if ((t == "Ingot" || t == "Component" || t == "Gas" || t == "AmmoMagazine") && net < 0) used.Add(new KeyValuePair<string, double>(k, -net));
                double l = Lasts(stockOf(k), i, ou); if (l < firstH) { firstH = l; first = k; }
            }
            o.Add("made per hour: " + List(made, false));
            o.Add("mined per hour: " + List(mined, true));
            o.Add("used per hour: " + List(used, true));
            o.Add(first == null ? "nothing runs out at this rate" : "runs out first: " + Items.Display(first) + " in " + Layout.Hours(firstH));
            return o;
        }
        static string List(List<KeyValuePair<string, double>> l, bool kg)
        {
            if (l.Count == 0) return "-";
            l.Sort((a, b) => b.Value.CompareTo(a.Value)); var o = new List<string>();
            for (int i = 0; i < l.Count && i < 4; i++) o.Add(Items.Display(l[i].Key) + " " + (kg && Items.TypeOf(l[i].Key) != "Component" ? (Items.TypeOf(l[i].Key) == "Gas" ? Layout.Count(l[i].Value) + " L" : Layout.Kg(l[i].Value)) : Layout.Count(l[i].Value)));
            return string.Join(", ", o) + (l.Count > 4 ? " (+" + (l.Count - 4) + ")" : "");
        }

        /// The ledger as CSV for a spreadsheet: the events, then IN / OUT per hour and how long stock lasts. PURE.
        public string Csv(Func<string, double> stockOf)
        {
            var sb = new StringBuilder();
            sb.Append("game time,kind,item,amount,from,to\n");
            foreach (var e in Events)
                sb.Append(Time(e.T)).Append(',').Append(Q(e.KindName())).Append(',').Append(Q(Items.Display(e.Key))).Append(',').Append(N(e.Amount)).Append(',').Append(Q(e.From)).Append(',').Append(Q(e.To)).Append('\n');
            sb.Append("\nitem,stock,in per hour,out per hour,lasts hours\n");
            var keys = new List<string>(In.Keys); foreach (var k in Out.Keys) if (!keys.Contains(k)) keys.Add(k); keys.Sort(string.CompareOrdinal);
            foreach (var k in keys)
            {
                double i, o; if (!Rate(k, out i, out o)) continue;
                double h = stockOf(k), l = Lasts(h, i, o);
                sb.Append(Q(Items.Display(k))).Append(',').Append(N(h)).Append(',').Append(N(i)).Append(',').Append(N(o)).Append(',').Append(double.IsInfinity(l) ? "" : N(l)).Append('\n');
            }
            return sb.ToString();
        }
        static string Q(string t) { t = t ?? ""; return t.IndexOf(',') >= 0 || t.IndexOf('"') >= 0 ? "\"" + t.Replace("\"", "\"\"") + "\"" : t; }
        static string Time(double t) { try { return new DateTime((long)(t * 1e7)).ToString("yyyy-MM-dd HH:mm:ss", Inv); } catch { return N(t); } }

        // ------------------------------------------------------------ save / load (text, one record per line)
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string N(double d) { return d.ToString("R", Inv); }

        public string Save()
        {
            var sb = new StringBuilder();
            sb.Append("HILEDGER\t").Append(Version).Append('\t').Append(N(Start)).Append('\t').Append(N(Last)).Append('\n');
            foreach (var kv in In) sb.Append("I\t").Append(kv.Key).Append('\t').Append(N(kv.Value)).Append('\n');
            foreach (var kv in Out) sb.Append("O\t").Append(kv.Key).Append('\t').Append(N(kv.Value)).Append('\n');
            foreach (var s in m_samples)
            {
                sb.Append("S\t").Append(N(s.T));
                foreach (var kv in s.In) sb.Append("\ti:").Append(kv.Key).Append('=').Append(N(kv.Value));
                foreach (var kv in s.Out) sb.Append("\to:").Append(kv.Key).Append('=').Append(N(kv.Value));
                foreach (var kv in s.Stock) sb.Append("\ts:").Append(kv.Key).Append('=').Append(N(kv.Value));
                sb.Append('\n');
            }
            foreach (var e in Events)
                sb.Append("E\t").Append(N(e.T)).Append('\t').Append(e.Kind).Append('\t').Append(e.Key).Append('\t').Append(N(e.Amount)).Append('\t').Append(e.From).Append('\t').Append(e.To).Append('\n');
            return sb.ToString();
        }

        /// Bad lines are skipped and counted. m_prev is not saved: the first scan after a load sets the base again.
        public static Ledger Load(string text, out int bad)
        {
            var l = new Ledger(); bad = 0;
            if (string.IsNullOrEmpty(text)) return l;
            foreach (var raw in text.Split('\n'))
            {
                if (raw.Length == 0) continue;
                var f = raw.Split('\t');
                try
                {
                    switch (f[0])
                    {
                        case "HILEDGER": l.Start = double.Parse(f[2], Inv); l.Last = double.Parse(f[3], Inv); break;
                        case "I": l.In[f[1]] = double.Parse(f[2], Inv); break;
                        case "O": l.Out[f[1]] = double.Parse(f[2], Inv); break;
                        case "S":
                            var s = new Sample { T = double.Parse(f[1], Inv) };
                            for (int i = 2; i < f.Length; i++)
                            {
                                int e = f[i].LastIndexOf('='); string k = f[i].Substring(2, e - 2); double v = double.Parse(f[i].Substring(e + 1), Inv);
                                (f[i][0] == 'i' ? s.In : f[i][0] == 's' ? s.Stock : s.Out)[k] = v;
                            }
                            l.m_samples.Add(s); break;
                        case "E":
                            l.Events.Add(new Ev { T = double.Parse(f[1], Inv), Kind = f[2][0], Key = f[3], Amount = double.Parse(f[4], Inv), From = f[5], To = f[6] }); break;
                        default: bad++; break;
                    }
                }
                catch { bad++; }
            }
            return l;
        }
    }
}
