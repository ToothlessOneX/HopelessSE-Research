// Hopeless Inventory -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// Screen layout. PURE: View in, sprites out.
using System;
using System.Collections.Generic;
using VRage.Game.GUI.TextPanel;
using VRageMath;

namespace HopelessInventory
{
    public class View
    {
        public string Ship = "", State = "ACTIVE";                 // ACTIVE / STANDBY / OFF
        public double CargoUsed, CargoMax;                         // m3, all cargo containers
        public readonly double[] CatAmount = new double[9];        // per Cat: kg for ore/ice/ingot, count for the rest
        public readonly bool[] CatHasBox = new bool[9];            // a container is tagged for the category
        public readonly List<Row> Quotas = new List<Row>();        // Have, Target, Queued
        public readonly List<Row> Refineries = new List<Row>();    // Name, Text (ore), Have = fill %
        public readonly List<Row> Reactors = new List<Row>();      // Name, Have kg, Target kg
        public int Assemblers, AssemblersBusy, Moves, Orders, Blocked, Cycle;
        public readonly List<Row> Ledger = new List<Row>();        // Name, Have, Target = IN/h, Queued = OUT/h, Text = lasts
        public readonly List<string> Events = new List<string>();  // newest first
        public double LedgerHours; public bool LedgerServer = true; public string FuelLasts = "";
        public readonly List<string> Needs = new List<string>();   // "Motor: needs 140 Iron Ingot"
        public readonly List<string> Alerts = new List<string>();
        public string Note = "";
        public readonly List<string> Extra = new List<string>();
        public readonly List<string> Plan = new List<string>();    // PLAN page: "#" header, "!" warning; "#GAS" draws the gas rows
        public readonly List<Row> Gas = new List<Row>();           // Name, Have litres, Target capacity, Text lasts
        public readonly List<Graph> Graphs = new List<Graph>();
        public int GraphPick;
        public readonly List<Row> Bases = new List<Row>();         // Name, Have cargo fraction, Target distance m, Text summary, Key first alert
        public readonly List<Row> Stats = new List<Row>();         // Name, Have busy %, Target waiting %, Text made per hour                                      // which graph a non-touch screen shows
        /// The PLAN page text: blueprint bill, gas header, power, conveyors. PURE.
        public void FillPlan(Bill bill, int blocks, int projectors, bool gas, double batteryPct, int batteries, int paused, bool guard, double low, double resume, int networks, int netBlocks, List<string> cut, string lifeSupport = null, string iceSaver = null)
        {
            Plan.Clear();
            if (bill != null)
            {
                Plan.Add("#BLUEPRINT  " + blocks + " blocks left on " + projectors + " projector" + (projectors == 1 ? "" : "s"));
                Plan.Add(bill.PartsShort.Count == 0 ? "parts: all in stock" : "parts short: " + Top(bill.PartsShort, 4, true));
                if (bill.IngotShort.Count > 0) Plan.Add("ingots short: " + Top(bill.IngotShort, 3, false));
                if (bill.OreShort.Count > 0) Plan.Add("!MINE: " + Top(bill.OreShort, 3, false));
                else if (bill.PartsShort.Count > 0) Plan.Add("ore: enough in stock");
            }
            else Plan.Add(projectors > 0 ? "#BLUEPRINT  all blocks built" : "#BLUEPRINT  no projector is projecting");
            if (gas) Plan.Add("#GAS");
            if (!string.IsNullOrEmpty(iceSaver)) Plan.Add(iceSaver);
            if (!string.IsNullOrEmpty(lifeSupport)) { Plan.Add("#LIFE SUPPORT"); Plan.Add(lifeSupport); }
            if (batteryPct >= 0)
            {
                Plan.Add("#POWER");
                Plan.Add(paused > 0 ? "!batteries " + batteryPct.ToString("0") + "%: " + paused + " blocks off until " + resume + "%"
                    : "batteries " + batteryPct.ToString("0") + "% (" + batteries + ")" + (guard ? ", production off below " + low + "%" : ", guard off"));
            }
            Plan.Add("#CONVEYORS");
            string names = string.Join(", ", cut.GetRange(0, Math.Min(3, cut.Count))) + (cut.Count > 3 ? " (+" + (cut.Count - 3) + ")" : "");
            Plan.Add(networks == 0 ? "checking..." : cut.Count == 0 ? "all " + netBlocks + " blocks on one network" : "!" + cut.Count + " cut off: " + names + "  (/hinv conveyors)");
        }
        static string Top(Dictionary<string, double> d, int n, bool parts)
        {
            var l = new List<KeyValuePair<string, double>>(d); l.Sort((a, b) => b.Value.CompareTo(a.Value));
            var o = new List<string>();
            for (int i = 0; i < l.Count && i < n; i++) o.Add((parts ? Items.SubOf(l[i].Key) : Items.Display(l[i].Key)) + " " + (parts ? Layout.Count(l[i].Value) : Layout.Kg(l[i].Value)));
            return string.Join(", ", o) + (l.Count > n ? " (+" + (l.Count - n) + ")" : "");
        }

        /// The GRAPH page: the preferred items (uranium, gas) first, then the busiest; up to 8 with 2+ points. PURE.
        public void FillGraphs(HopelessInventory.Ledger L, List<string> first, Func<string, bool> whole)
        {
            Graphs.Clear();
            var keys = new List<string>(first); foreach (var k in L.Busiest(8)) if (!keys.Contains(k)) keys.Add(k);
            foreach (var k in keys)
            {
                if (Graphs.Count >= 8) break;
                var h = L.History(k); if (h.Count < 2) continue;
                bool gasK = Items.TypeOf(k) == "Gas";
                var g = new Graph { Name = gasK ? Items.SubOf(k).ToUpperInvariant() : Items.Display(k), Unit = gasK ? "L" : whole(k) ? "" : "kg", Minutes = (h[h.Count - 1].Key - h[0].Key) / 60 };
                foreach (var p in h) g.V.Add(p.Value);
                Graphs.Add(g);
            }
        }

        public class Graph { public string Name = "", Unit = "kg"; public readonly List<double> V = new List<double>(); public double Minutes; }   // PRODUCTION page: build list, docked ships, disassembly; "!" first = warning
        public class Row { public string Name = "", Text = "", Key; public double Have, Target, Queued; }

        /// Multiplayer: the server's ledger page (rows, events, fuel time) as text, for clients. PURE.
        public string LedgerWire()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("HILW1\t").Append(LedgerHours.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('\t').Append(Clean(FuelLasts)).Append('\n');
            foreach (var r in Ledger) sb.Append("R\t").Append(Clean(r.Name)).Append('\t').Append(N(r.Have)).Append('\t').Append(N(r.Target)).Append('\t').Append(N(r.Queued)).Append('\t').Append(Clean(r.Text)).Append('\n');
            foreach (var e in Events) sb.Append("E\t").Append(Clean(e)).Append('\n');
            foreach (var b in Bases) sb.Append("B\t").Append(Clean(b.Name)).Append('\t').Append(N(b.Have)).Append('\t').Append(N(b.Target)).Append('\t').Append(Clean(b.Text)).Append('\t').Append(Clean(b.Key)).Append('\n');
            return sb.ToString();
        }
        /// Read LedgerWire text into this view. False (and nothing changed) when it is not ledger text.
        public bool ApplyLedgerWire(string w)
        {
            if (w == null || !w.StartsWith("HILW1\t")) return false;
            var lines = w.Split('\n'); var h = lines[0].Split('\t'); double d;
            var rows = new List<Row>(); var ev = new List<string>(); var bases = new List<Row>();
            for (int i = 1; i < lines.Length; i++)
            {
                var f = lines[i].Split('\t');
                if (f[0] == "R" && f.Length >= 6) rows.Add(new Row { Name = f[1], Have = P(f[2]), Target = P(f[3]), Queued = P(f[4]), Text = f[5] });
                else if (f[0] == "E" && f.Length >= 2) ev.Add(f[1]);
                else if (f[0] == "B" && f.Length >= 6) bases.Add(new Row { Name = f[1], Have = P(f[2]), Target = P(f[3]), Text = f[4], Key = f[5] });
            }
            Ledger.Clear(); Ledger.AddRange(rows); Events.Clear(); Events.AddRange(ev); Bases.Clear(); Bases.AddRange(bases);
            LedgerHours = h.Length > 1 && double.TryParse(h[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? d : 0;
            FuelLasts = h.Length > 2 ? h[2] : ""; LedgerServer = true;
            return true;
        }
        static string Clean(string t) { return (t ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '); }
        static string N(double v) { return v.ToString("R", System.Globalization.CultureInfo.InvariantCulture); }
        static double P(string t) { double d; return double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? d : 0; }
    }

    public static class Layout
    {
        public static readonly string[] CatName = { "ORE", "ICE", "INGOTS", "COMPONENTS", "TOOLS", "AMMO", "BOTTLES", "OTHER", "GRAVEL" };
        static Color Bg = new Color(6, 12, 24), Panel = new Color(14, 26, 46), Line = new Color(40, 110, 200), Txt = new Color(200, 225, 255),
            Dim = new Color(100, 130, 170), Ok = new Color(60, 200, 110), Warn = new Color(230, 180, 40), Bad = new Color(230, 70, 60);

        public const int Pages = 8;

        /// page 0 STOCK, 1 QUOTAS, 2 PRODUCTION. vp = the visible part of the surface texture.
        public static void Build(View v, RectangleF vp, int page, List<MySprite> o, TouchUi ui = null)
        {
            if (ui != null) ui.Hits.Clear();
            float W = vp.Width, H = vp.Height, X = vp.X, Y = vp.Y, s = Math.Min(W / 512f, H / 400f);     // a 512x400 design area
            Rect(o, X + W / 2, Y + H / 2, W, H, Bg);
            Rect(o, X + W / 2, Y + 31 * s, W, 62 * s, Panel);
            Rect(o, X + W / 2, Y + 63 * s, W, 2 * s, Line);
            string[] title = { "INVENTORY", "QUOTAS", "PRODUCTION", "LEDGER", "PLAN", "GRAPH", "BASES", "STATS" };
            Text(o, title[page % Pages], X + 14 * s, Y + 8 * s, 0.8f * s, Txt, TextAlignment.LEFT);
            Color sc = v.State == "ACTIVE" ? Ok : v.State == "STANDBY" ? Warn : Bad;
            Text(o, v.State, X + W - 14 * s, Y + 8 * s, 0.6f * s, sc, TextAlignment.RIGHT);
            if (ui == null) Text(o, Trim(v.Ship, 34) + "   page " + (page % Pages + 1) + "/" + Pages, X + 14 * s, Y + 38 * s, 0.42f * s, Dim, TextAlignment.LEFT);
            else
            {
                // touch tabs on the right of the second header line
                string[] tab = { "INV", "QUOTA", "PROD", "LEDGER", "PLAN", "GRAPH", "BASES", "STATS", "AUTO" }; float[] tw = { 42, 56, 48, 62, 46, 54, 54, 50, 48 };
                float tx = X + W - 6 * s; for (int i = tab.Length - 1; i >= 0; i--) tx -= (tw[i] + 3) * s;
                for (int i = 0; i < tab.Length; i++)
                {
                    int id = i < Pages ? Btn.Tab + i : Btn.Auto;
                    bool on = i < Pages ? ui.Page == i : ui.Page < 0;
                    Button(o, ui, id, null, tx, Y + 36 * s, tw[i] * s, 22 * s, tab[i], on, s);
                    tx += (tw[i] + 3) * s;
                }
            }
            float y = Y + 76 * s;
            switch (page % Pages)
            {
                case 0: Stock(v, o, X, y, W, s); break;
                case 1: Quota(v, o, X, y, W, H - (y - Y) - 30 * s, s, ui); break;
                case 2: Production(v, o, X, y, W, H - (y - Y) - 30 * s, s); break;
                case 3: LedgerPage(v, o, X, y, W, H - (y - Y) - 30 * s, s); break;
                case 4: PlanPage(v, o, X, y, W, H - (y - Y) - 30 * s, s); break;
                case 5: GraphPage(v, o, X, y, W, H - (y - Y) - 30 * s, s, ui); break;
                case 6: BasesPage(v, o, X, y, W, H - (y - Y) - 30 * s, s); break;
                default: StatsPage(v, o, X, y, W, H - (y - Y) - 30 * s, s); break;
            }
            // footer: what the manager did in its last cycle (probe)
            if (v.Alerts.Count > 0)
            {
                Rect(o, X + W / 2, Y + H - 14 * s, W, 28 * s, new Color(120, 20, 20));
                Text(o, Trim("! " + v.Alerts[0] + (v.Alerts.Count > 1 ? "  (+" + (v.Alerts.Count - 1) + ")" : ""), 58), X + 14 * s, Y + H - 25 * s, 0.42f * s, new Color(255, 225, 225), TextAlignment.LEFT);
                return;
            }
            Rect(o, X + W / 2, Y + H - 14 * s, W, 28 * s, Panel);
            if (ui != null && ui.ShowToast) { Text(o, Trim(ui.Toast, 60), X + 14 * s, Y + H - 24 * s, 0.4f * s, Txt, TextAlignment.LEFT); Cursor(o, ui, s); return; }
            string f = v.State == "ACTIVE" ? "cycle " + v.Cycle + ": moved " + v.Moves + ", queued " + v.Orders + (v.Blocked > 0 ? ", " + v.Blocked + " blocked by conveyors" : "") : v.Note;
            Text(o, Trim(f, 60), X + 14 * s, Y + H - 24 * s, 0.4f * s, v.Blocked > 0 ? Warn : Dim, TextAlignment.LEFT);
            Cursor(o, ui, s);
        }

        /// A touch button: drawn, and its rectangle kept for the click test (top-left x, y).
        static void Button(List<MySprite> o, TouchUi ui, int id, string key, float x, float y, float w, float h, string label, bool on, float s)
        {
            bool hov = ui.Hover == id && ui.HoverKey == key, prs = ui.Pressed == id && ui.PressedKey == key;
            Rect(o, x + w / 2, y + h / 2, w, h, prs ? Line : hov ? new Color(30, 60, 100) : on ? new Color(24, 48, 84) : Bg);
            Rect(o, x + w / 2, y + h - 1 * s, w, 2 * s, on ? Ok : Line);
            Text(o, label, x + w / 2, y + 2 * s, 0.38f * s, on || hov ? Txt : Dim, TextAlignment.CENTER);
            ui.Hits.Add(new Hit { R = new RectangleF(x, y, w, h), Id = id, Key = key });
        }

        static void Cursor(List<MySprite> o, TouchUi ui, float s)
        {
            if (ui == null || !ui.Over) return;
            Rect(o, ui.X, ui.Y, 10 * s, 2 * s, Txt); Rect(o, ui.X, ui.Y, 2 * s, 10 * s, Txt);
        }

        static void Stock(View v, List<MySprite> o, float X, float y, float W, float s)
        {
            double pct = v.CargoMax > 0 ? v.CargoUsed / v.CargoMax : 0;
            Text(o, "CARGO " + Pct(pct) + "  (" + Vol(v.CargoUsed) + " / " + Vol(v.CargoMax) + ")", X + 14 * s, y, 0.5f * s, Txt, TextAlignment.LEFT);
            y += 26 * s; Bar(o, X + 14 * s, y, W - 28 * s, 14 * s, pct, pct > 0.9 ? Bad : pct > 0.75 ? Warn : Ok);
            y += 28 * s;
            for (int i = 0; i < CatName.Length; i++)
            {
                bool kg = i <= 2 || i == (int)Cat.Gravel;
                Text(o, CatName[i], X + 14 * s, y, 0.5f * s, Txt, TextAlignment.LEFT);
                Text(o, kg ? Kg(v.CatAmount[i]) : Count(v.CatAmount[i]), X + W * 0.62f, y, 0.5f * s, Txt, TextAlignment.RIGHT);
                Text(o, v.CatHasBox[i] ? Items.CatTag[i] : "no " + Items.CatTag[i] + " box", X + W - 14 * s, y + 3 * s, 0.4f * s, v.CatHasBox[i] ? Dim : Warn, TextAlignment.RIGHT);
                y += 30 * s;
            }
        }

        static void Quota(View v, List<MySprite> o, float X, float y, float W, float room, float s, TouchUi ui)
        {
            if (v.Quotas.Count == 0) { Text(o, "No quotas. Add them in [Quotas] in the manager's Custom Data.", X + 14 * s, y, 0.45f * s, Dim, TextAlignment.LEFT); return; }
            Text(o, "ITEM", X + 14 * s, y, 0.42f * s, Dim, TextAlignment.LEFT);
            Text(o, "HAVE / KEEP   QUEUED", X + W - 14 * s, y, 0.42f * s, Dim, TextAlignment.RIGHT);
            y += 24 * s;
            int needLines = Math.Min(2, v.Needs.Count);
            int rows = Math.Max(1, (int)((room - 24 * s - needLines * 22 * s) / (30 * s)));
            var list = new List<View.Row>(v.Quotas);
            list.Sort((a, b) => Ratio(a).CompareTo(Ratio(b)));                    // shortest first
            for (int i = 0; i < list.Count && i < rows; i++)
            {
                var r = list[i]; double q = Ratio(r);
                Color c = q >= 1 ? Ok : r.Queued > 0 ? Warn : Bad;
                Text(o, Trim(r.Name, 18), X + 14 * s, y, 0.45f * s, Txt, TextAlignment.LEFT);
                if (ui == null)
                {
                    Bar(o, X + W * 0.40f, y + 6 * s, W * 0.22f, 12 * s, q, c);
                    Text(o, Count(r.Have) + " / " + Count(r.Target), X + W * 0.86f, y, 0.42f * s, c, TextAlignment.RIGHT);
                }
                else
                {
                    Bar(o, X + W * 0.36f, y + 6 * s, W * 0.14f, 12 * s, q, c);
                    Text(o, Count(r.Have) + " / " + Count(r.Target), X + W * 0.73f, y, 0.42f * s, c, TextAlignment.RIGHT);
                    Button(o, ui, Btn.Minus, r.Key, X + W * 0.745f, y - 1 * s, W * 0.06f, 24 * s, "-", false, s);
                    Button(o, ui, Btn.Plus, r.Key, X + W * 0.81f, y - 1 * s, W * 0.06f, 24 * s, "+", false, s);
                }
                Text(o, r.Queued > 0 ? Count(r.Queued) : "-", X + W - 14 * s, y, 0.42f * s, Dim, TextAlignment.RIGHT);
                y += 30 * s;
            }
            if (list.Count > rows && needLines == 0) Text(o, "+ " + (list.Count - rows) + " more (all others full first)", X + 14 * s, y, 0.38f * s, Dim, TextAlignment.LEFT);
            for (int i = 0; i < needLines; i++) { Text(o, Trim("WAITING  " + v.Needs[i], 60), X + 14 * s, y, 0.38f * s, Warn, TextAlignment.LEFT); y += 22 * s; }
        }

        static void Production(View v, List<MySprite> o, float X, float y, float W, float room, float s)
        {
            Text(o, "ASSEMBLERS  " + v.AssemblersBusy + " of " + v.Assemblers + " working", X + 14 * s, y, 0.5f * s, Txt, TextAlignment.LEFT);
            y += 32 * s;
            Text(o, "REFINERIES", X + 14 * s, y, 0.45f * s, Dim, TextAlignment.LEFT); y += 24 * s;
            int extra = Math.Min(4, v.Extra.Count);
            // rows that fit: 92 = the fixed lines (title 32, two labels 24 + 24, gaps 8 + 4); refineries get what reactors leave
            int total = Math.Max(2, (int)((room - 92 * s - extra * 22 * s) / (26 * s)));
            int refRows = Math.Min(v.Refineries.Count, Math.Max(1, total - Math.Min(v.Reactors.Count, total / 2)));
            int reaRows = Math.Max(1, total - Math.Max(1, refRows));
            if (v.Refineries.Count == 0) { Text(o, "none", X + 24 * s, y, 0.42f * s, Dim, TextAlignment.LEFT); y += 26 * s; }
            for (int i = 0; i < v.Refineries.Count && i < refRows; i++)
            {
                var r = v.Refineries[i];
                Text(o, Trim(r.Name, 16), X + 24 * s, y, 0.42f * s, Txt, TextAlignment.LEFT);
                Text(o, r.Text.Length > 0 ? r.Text : "empty", X + W * 0.58f, y, 0.42f * s, r.Text.Length > 0 ? Txt : Warn, TextAlignment.RIGHT);
                Bar(o, X + W * 0.62f, y + 6 * s, W * 0.34f, 12 * s, r.Have / 100.0, r.Have > 5 ? Ok : Warn);
                y += 26 * s;
            }
            y += 8 * s;
            Text(o, "REACTORS (uranium)", X + 14 * s, y, 0.45f * s, Dim, TextAlignment.LEFT); y += 24 * s;
            if (v.Reactors.Count == 0) Text(o, "none", X + 24 * s, y, 0.42f * s, Dim, TextAlignment.LEFT);
            for (int i = 0; i < v.Reactors.Count && i < reaRows; i++)
            {
                var r = v.Reactors[i]; double q = r.Target > 0 ? r.Have / r.Target : 1;
                Color c = q >= 0.99 ? Ok : q > 0.25 ? Warn : Bad;
                Text(o, Trim(r.Name, 16), X + 24 * s, y, 0.42f * s, Txt, TextAlignment.LEFT);
                Text(o, Kg(r.Have) + " / " + Kg(r.Target), X + W * 0.58f, y, 0.42f * s, c, TextAlignment.RIGHT);
                Bar(o, X + W * 0.62f, y + 6 * s, W * 0.34f, 12 * s, q, c);
                y += 26 * s;
            }
            if (v.Reactors.Count == 0) y += 26 * s;
            y += 4 * s;
            for (int i = 0; i < extra; i++)
            {
                string t = v.Extra[i]; bool warn = t.StartsWith("!");
                Text(o, Trim(warn ? t.Substring(1) : t, 60), X + 14 * s, y, 0.38f * s, warn ? Warn : Txt, TextAlignment.LEFT); y += 22 * s;
            }
        }

        static void PlanPage(View v, List<MySprite> o, float X, float y, float W, float room, float s)
        {
            float yEnd = y + room;
            if (v.Plan.Count == 0) { Text(o, "Nothing to plan yet.", X + 14 * s, y, 0.45f * s, Dim, TextAlignment.LEFT); return; }
            foreach (var l in v.Plan)
            {
                if (y + 20 * s > yEnd) break;
                if (l == "#GAS")
                {
                    Text(o, "GAS", X + 14 * s, y, 0.42f * s, Dim, TextAlignment.LEFT); y += 20 * s;
                    if (v.Gas.Count == 0) { Text(o, "no tanks", X + 24 * s, y, 0.4f * s, Dim, TextAlignment.LEFT); y += 22 * s; }
                    foreach (var g in v.Gas)
                    {
                        if (y + 20 * s > yEnd) break;
                        double f = g.Target > 0 ? g.Have / g.Target : 0; Color c = f > 0.5 ? Ok : f > 0.2 ? Warn : Bad;
                        Text(o, g.Name, X + 24 * s, y, 0.4f * s, Txt, TextAlignment.LEFT);
                        Bar(o, X + W * 0.30f, y + 6 * s, W * 0.30f, 12 * s, f, c);
                        Text(o, Pct(f), X + W * 0.70f, y, 0.4f * s, c, TextAlignment.RIGHT);
                        Text(o, "lasts " + g.Text, X + W - 14 * s, y, 0.38f * s, Dim, TextAlignment.RIGHT);
                        y += 19 * s;
                    }
                    y += 2 * s; continue;
                }
                bool head = l.StartsWith("#"), warn = l.StartsWith("!");
                string t = head || warn ? l.Substring(1) : l;
                Text(o, Trim(t, head ? 56 : 62), X + (head ? 14 : 24) * s, y, (head ? 0.42f : 0.38f) * s, head ? Dim : warn ? Warn : Txt, TextAlignment.LEFT);
                y += (head ? 19 : 18) * s;
            }
        }

        static void GraphPage(View v, List<MySprite> o, float X, float y, float W, float room, float s, TouchUi ui)
        {
            if (v.Graphs.Count == 0) { Text(o, "measuring (a point a minute; needs 2)", X + 14 * s, y, 0.45f * s, Dim, TextAlignment.LEFT); return; }
            int n = v.Graphs.Count, pick = ((ui != null ? ui.Graph : v.GraphPick) % n + n) % n; var g = v.Graphs[pick];
            double now = g.V.Count > 0 ? g.V[g.V.Count - 1] : 0;
            Text(o, Trim(g.Name, 22), X + 14 * s, y, 0.5f * s, Txt, TextAlignment.LEFT);
            Text(o, Fmt(g, now) + "   " + (pick + 1) + "/" + n, X + W - (ui != null ? 100 : 14) * s, y + 2 * s, 0.42f * s, Dim, TextAlignment.RIGHT);
            if (ui != null)
            {
                Button(o, ui, Btn.GraphPrev, null, X + W - 90 * s, y - 2 * s, 36 * s, 24 * s, "<", false, s);
                Button(o, ui, Btn.GraphNext, null, X + W - 50 * s, y - 2 * s, 36 * s, 24 * s, ">", false, s);
            }
            y += 30 * s;
            float gx = X + 64 * s, gw = W - 80 * s, gy = y, gh = room - 30 * s - 22 * s;
            Rect(o, gx + gw / 2, gy + gh / 2, gw, gh, Panel);
            double lo = double.MaxValue, hi = double.MinValue; foreach (var d in g.V) { lo = Math.Min(lo, d); hi = Math.Max(hi, d); }
            if (hi - lo < 1e-9) { hi = lo + 1; lo = Math.Max(0, lo - 1); }
            double pad = (hi - lo) * 0.08; hi += pad; lo = Math.Max(0, lo - pad);
            for (int k = 0; k <= 4; k++) { float ly = gy + gh * k / 4f; Rect(o, gx + gw / 2, ly, gw, 1 * s, new Color(30, 50, 80)); }
            Text(o, Fmt(g, hi), gx - 6 * s, gy - 8 * s, 0.34f * s, Dim, TextAlignment.RIGHT);
            Text(o, Fmt(g, lo), gx - 6 * s, gy + gh - 10 * s, 0.34f * s, Dim, TextAlignment.RIGHT);
            Text(o, "-" + g.Minutes.ToString("0") + " min", gx, gy + gh + 4 * s, 0.34f * s, Dim, TextAlignment.LEFT);
            Text(o, "now", gx + gw, gy + gh + 4 * s, 0.34f * s, Dim, TextAlignment.RIGHT);
            int m = g.V.Count; Color lc = g.V[m - 1] >= g.V[0] ? Ok : Warn;
            for (int k = 1; k < m; k++)
            {
                float x0 = gx + gw * (k - 1) / (m - 1f), x1 = gx + gw * k / (m - 1f);
                float y0 = gy + gh * (float)(1 - (g.V[k - 1] - lo) / (hi - lo)), y1 = gy + gh * (float)(1 - (g.V[k] - lo) / (hi - lo));
                float dx = x1 - x0, dy = y1 - y0, len = (float)Math.Sqrt(dx * dx + dy * dy);
                o.Add(new MySprite(SpriteType.TEXTURE, "SquareSimple", new Vector2((x0 + x1) / 2, (y0 + y1) / 2), new Vector2(len + 1.5f * s, 3 * s), lc, null, TextAlignment.CENTER, (float)Math.Atan2(dy, dx)));
            }
        }

        static void BasesPage(View v, List<MySprite> o, float X, float y, float W, float room, float s)
        {
            float yEnd = y + room;
            if (v.Bases.Count == 0) { Text(o, "No other base in antenna range.", X + 14 * s, y, 0.45f * s, Dim, TextAlignment.LEFT); Text(o, "Needs a working manager there and two-way radio range or a laser link.", X + 14 * s, y + 24 * s, 0.36f * s, Dim, TextAlignment.LEFT); return; }
            foreach (var b in v.Bases)
            {
                if (y + 64 * s > yEnd) break;
                Color c = b.Have > 0.9 ? Bad : b.Have > 0.75 ? Warn : Ok;
                Text(o, Trim(b.Name, 24), X + 14 * s, y, 0.46f * s, Txt, TextAlignment.LEFT);
                Text(o, (b.Target >= 1000 ? (b.Target / 1000).ToString("0.0") + " km" : b.Target.ToString("0") + " m"), X + W - 14 * s, y, 0.4f * s, Dim, TextAlignment.RIGHT);
                y += 22 * s;
                Text(o, "cargo", X + 24 * s, y, 0.36f * s, Dim, TextAlignment.LEFT);
                Bar(o, X + 80 * s, y + 5 * s, W * 0.30f, 10 * s, b.Have, c);
                Text(o, Pct(b.Have), X + 90 * s + W * 0.30f, y, 0.36f * s, c, TextAlignment.LEFT);
                y += 18 * s;
                Text(o, Trim(b.Text, 64), X + 24 * s, y, 0.36f * s, Txt, TextAlignment.LEFT); y += 18 * s;
                if (b.Key.Length > 0) { Text(o, Trim("! " + b.Key, 60), X + 24 * s, y, 0.36f * s, Bad, TextAlignment.LEFT); y += 18 * s; }
                y += 6 * s;
            }
        }

        static void StatsPage(View v, List<MySprite> o, float X, float y, float W, float room, float s)
        {
            float yEnd = y + room;
            if (v.Stats.Count == 0) { Text(o, "No refineries or assemblers.", X + 14 * s, y, 0.45f * s, Dim, TextAlignment.LEFT); return; }
            Text(o, "BLOCK (most waiting first)", X + 14 * s, y, 0.38f * s, Dim, TextAlignment.LEFT);
            Text(o, "BUSY", X + W * 0.62f, y, 0.38f * s, Dim, TextAlignment.RIGHT);
            Text(o, "WAITING", X + W - 14 * s, y, 0.38f * s, Dim, TextAlignment.RIGHT);
            y += 20 * s;
            foreach (var r in v.Stats)
            {
                if (y + 40 * s > yEnd) break;
                Color wc = r.Target > 25 ? Bad : r.Target > 5 ? Warn : Dim;
                Text(o, Trim(r.Name, 22), X + 14 * s, y, 0.4f * s, Txt, TextAlignment.LEFT);
                Bar(o, X + W * 0.40f, y + 5 * s, W * 0.14f, 10 * s, r.Have / 100, r.Have > 50 ? Ok : Warn);
                Text(o, r.Have.ToString("0") + "%", X + W * 0.62f, y, 0.38f * s, Txt, TextAlignment.RIGHT);
                Text(o, r.Target.ToString("0") + "%", X + W - 14 * s, y, 0.38f * s, wc, TextAlignment.RIGHT);
                y += 18 * s;
                Text(o, Trim(r.Text, 66), X + 24 * s, y, 0.34f * s, Dim, TextAlignment.LEFT); y += 20 * s;
            }
        }

        static string Fmt(View.Graph g, double v) { return g.Unit == "kg" ? Kg(v) : g.Unit == "L" ? Count(v) + " L" : Count(v); }

        /// "[Inventory:2]" -> 2. PURE.
        public static int SurfaceIndex(string name)
        {
            int i = name.IndexOf("[Inventory:", StringComparison.OrdinalIgnoreCase); if (i < 0) return 0;
            int e = name.IndexOf(']', i); if (e < 0) return 0;
            int n; return int.TryParse(name.Substring(i + 11, e - i - 11), out n) && n >= 0 ? n : 0;
        }
        /// A screen named with QUOTAS / PRODUCTION / STOCK / LEDGER keeps that page; others rotate (each one a page ahead). PURE.
        public static int PageFor(string name, int rotating)
        {
            string n = name.ToUpperInvariant();
            if (n.Contains("QUOTA")) return 1;
            if (n.Contains("PRODUCTION")) return 2;
            if (n.Contains("STOCK")) return 0;
            if (n.Contains("LEDGER")) return 3;
            if (n.Contains("PLAN")) return 4;
            if (n.Contains("GRAPH")) return 5;
            if (n.Contains("BASES")) return 6;
            if (n.Contains("STATS")) return 7;
            return rotating % Layout.Pages;
        }

        static void LedgerPage(View v, List<MySprite> o, float X, float y, float W, float room, float s)
        {
            float yEnd = y + room;
            Text(o, "LAST " + (v.LedgerHours >= 0.95 ? "HOUR" : (v.LedgerHours * 60).ToString("0") + " MIN") + (v.FuelLasts.Length > 0 ? "     URANIUM LASTS " + v.FuelLasts : ""), X + 14 * s, y, 0.45f * s, Txt, TextAlignment.LEFT);
            y += 24 * s;
            Text(o, "ITEM", X + 14 * s, y, 0.38f * s, Dim, TextAlignment.LEFT);
            Text(o, "STOCK", X + W * 0.52f, y, 0.38f * s, Dim, TextAlignment.RIGHT);
            Text(o, "IN/h", X + W * 0.67f, y, 0.38f * s, Dim, TextAlignment.RIGHT);
            Text(o, "OUT/h", X + W * 0.82f, y, 0.38f * s, Dim, TextAlignment.RIGHT);
            Text(o, "LASTS", X + W - 14 * s, y, 0.38f * s, Dim, TextAlignment.RIGHT);
            y += 20 * s;
            int rows = Math.Max(1, (int)((room * 0.55f - 44 * s) / (22 * s)));          // the top half: rates
            if (v.Ledger.Count == 0) { Text(o, v.LedgerHours < 2.0 / 60 ? "measuring (needs 2 minutes)" : "nothing came in or went out", X + 14 * s, y, 0.4f * s, Dim, TextAlignment.LEFT); y += 22 * s; }
            for (int i = 0; i < v.Ledger.Count && i < rows; i++)
            {
                var r = v.Ledger[i]; bool low = r.Text != "-" && !r.Text.StartsWith("> ") && r.Text.EndsWith("h") && Lt(r.Text, 2);
                Text(o, Trim(r.Name, 16), X + 14 * s, y, 0.4f * s, Txt, TextAlignment.LEFT);
                Text(o, Count(r.Have), X + W * 0.52f, y, 0.4f * s, Txt, TextAlignment.RIGHT);
                Text(o, r.Target > 0 ? "+" + Count(r.Target) : "-", X + W * 0.67f, y, 0.4f * s, r.Target > 0 ? Ok : Dim, TextAlignment.RIGHT);
                Text(o, r.Queued > 0 ? "-" + Count(r.Queued) : "-", X + W * 0.82f, y, 0.4f * s, r.Queued > 0 ? Warn : Dim, TextAlignment.RIGHT);
                Text(o, r.Text, X + W - 14 * s, y, 0.4f * s, low ? Bad : Dim, TextAlignment.RIGHT);
                y += 22 * s;
            }
            y += 8 * s;
            Text(o, "RECENT" + (v.LedgerServer ? "" : " (kept by the server)"), X + 14 * s, y, 0.4f * s, Dim, TextAlignment.LEFT); y += 20 * s;
            for (int i = 0; i < v.Events.Count; i++)
            {
                if (y + 19 * s > yEnd) break;
                Text(o, Trim(v.Events[i], 64), X + 14 * s, y, 0.36f * s, i == 0 ? Txt : Dim, TextAlignment.LEFT);
                y += 19 * s;
            }
            if (v.Events.Count == 0) Text(o, v.LedgerServer ? "no moves or orders yet" : "", X + 14 * s, y, 0.36f * s, Dim, TextAlignment.LEFT);
        }
        static bool Lt(string hours, double max) { double h; return double.TryParse(hours.TrimEnd('h'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out h) && h < max; }
        public static string Hours(double h) { return double.IsInfinity(h) || h > 999 ? "-" : h >= 10 ? h.ToString("0") + "h" : h.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "h"; }
        public static string Ago(double sec) { return sec < 60 ? sec.ToString("0") + "s" : sec < 3600 ? (sec / 60).ToString("0") + "m" : (sec / 3600).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "h"; }

        static double Ratio(View.Row r) { return r.Target > 0 ? r.Have / r.Target : 1; }

        // ---- primitives
        static void Rect(List<MySprite> o, float cx, float cy, float w, float h, Color c)
        { o.Add(new MySprite(SpriteType.TEXTURE, "SquareSimple", new Vector2(cx, cy), new Vector2(w, h), c, null, TextAlignment.CENTER, 0)); }
        static void Text(List<MySprite> o, string t, float x, float y, float scale, Color c, TextAlignment a)
        { o.Add(new MySprite(SpriteType.TEXT, t, new Vector2(x, y), null, c, "White", a, scale)); }
        static void Bar(List<MySprite> o, float x, float y, float w, float h, double f, Color c)
        {
            f = Math.Max(0, Math.Min(1, f));
            Rect(o, x + w / 2, y + h / 2, w, h, Panel);
            if (f > 0) Rect(o, x + (float)(w * f) / 2, y + h / 2, (float)(w * f), h, c);
        }
        public static string Trim(string t, int n) { return t == null ? "" : t.Length <= n ? t : t.Substring(0, n - 1) + "~"; }
        public static string Pct(double f) { return (f * 100).ToString("0") + "%"; }
        public static string Kg(double kg) { return kg >= 1e6 ? (kg / 1e6).ToString("0.0") + " kt" : kg >= 1e4 ? (kg / 1e3).ToString("0") + " t" : kg >= 1e3 ? (kg / 1e3).ToString("0.0") + " t" : kg.ToString("0") + " kg"; }
        public static string Count(double n) { return n >= 1e6 ? (n / 1e6).ToString("0.0") + "M" : n >= 1e4 ? (n / 1e3).ToString("0") + "k" : n.ToString("0"); }
        public static string Vol(double m3) { return m3 >= 100 ? m3.ToString("0") + " m3" : m3.ToString("0.0") + " m3"; }
    }
}
