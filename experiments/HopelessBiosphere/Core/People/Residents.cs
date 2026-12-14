// Residents (v0.67.0, 2026-11-04): the people of a generated city -- one per bed -- and their day. Owner, 2026-11-04: the NPCs stay GPU
// renders until a player is within interaction distance, then switch to a physical body; GOAP plans their actions. This file is the
// simulation (pure C#): who lives where, works where, and what each one is doing and where they are at every moment. The renderer and
// the body swap read it.
// THE DAY, FROM MEASUREMENTS:
//   * time use (BLS American Time Use Survey 2025, Table 1, persons 15+, hours/day): sleeping 9.03, eating and drinking 1.21, personal
//     care other than sleep 0.77, household 1.99, leisure and sports 5.16; work on days worked 7.66, on weekdays 8.02 (Table 4: 80.5 %
//     of employed persons work on an average weekday, 30.3 % on a weekend day or holiday);
//   * shifts (BLS Job Flexibilities and Work Schedules 2024-25, Table 7, full-time wage and salary workers): regular day 87.4 %,
//     evening 3.2 %, night 3.4 %, rotating 1.9 %, irregular 2.1 %, split 0.9 %, other 1.0 % (others -> day here);
//   * sleep: Borbely's two-process model, homeostatic pressure S rising while awake with tau 18.2 h and falling while asleep with tau
//     4.2 h (Daan, Beersma & Borbely 1984), sleep from an upper to a lower threshold that a circadian cosine (24 h) shifts; thresholds
//     calibrated so the simulated week gives ATUS's 9.0 h (Tests/PeopleCheck.cs measures it);
//   * meals: 3 a day (ATUS 1.21 h / 3 = 0.40 h a meal); toilet 6-7 times a day (GAME CHOICE ~2.2 h awake between, 3 min); one shower a
//     day (0.33 h of ATUS's 0.77 h personal care); household 1.99 h at home; leisure fills the rest (mess, outdoors, home).
// GOAP (Core/People/Goap.cs): goals = needs weighted by urgency; actions = walk to a kind of place (cost = walking seconds from the
// Nav graph) and the act there. Shared objects (toilets, showers, tables, work stations) are RESERVED: one user at a time; a person
// who finds the nearest taken goes to the next one.
using System;
using System.Collections.Generic;
using System.Linq;
using HopelessBiosphere.Settlement;

namespace HopelessBiosphere.People
{
    public enum Act { None, Walk, Sleep, Eat, Toilet, Shower, Work, Chores, Leisure, Wait }

    /// <summary>A usable thing: a bed, a table, a toilet, a shower, a work station; a free place outdoors for leisure.</summary>
    public sealed class Spot { public string Kind; public int Building; public Placed Obj; public List<int> Use = new List<int>(); public int Holder = -1; public int Owner = -1; }

    public sealed class Resident
    {
        public int Id; public Spot Bed, Station; public int Home, Job, Shift; public double ShiftStart, Phase;   // Shift 0 day, 1 evening, 2 night, 3 rotating
        public double S = 0.3, Hunger = 0.5, Bladder = 0.3, Dirt = 0.5, WorkedToday, ChoresToday;
        public bool Asleep; public int Node; public List<int> Path; public int PathI; public double SegLeft;
        public Act Doing = Act.None; public double Left; public Spot Using; public string Plan = "";
        public GoapAgent Agent = new GoapAgent(); public int LastDay = -1;
        public readonly double[] Hours = new double[10]; public int Meals, Toilets, Showers, Trips, Waits, Replans;
        public double[] Pos = new double[3]; public double[] Dir = { 0, 0, -1 };   // cells (city frame) and heading, for the renderer
        /// <summary>v0.67.0: walking seconds per simulated second. 1 = the walk takes its own time on the city's clock. Near a player
        /// the game sets 1 / k (k = simulated seconds per real second), so the walk is seen at the real 1.36 m/s (Game/People.cs).</summary>
        public double WalkRate = 1;
    }

    public sealed class Residents
    {
        public const double TauWake = 18.2, TauSleep = 4.2;                        // Daan, Beersma & Borbely 1984
        public static double Upper = 0.59, Lower = 0.095, Amp = 0.10;               // thresholds and circadian amplitude (calibrated to ATUS 9.0 h)
        public const double MealH = 0.40, ToiletH = 0.05, ShowerH = 0.33, ShiftH = 8.02, ChoresH = 1.99, WorkChunkH = 4.0;
        public const double HungerPerH = 1 / 3.9, BladderPerH = 1 / 1.8, DirtPerH = 1 / 16.7;   // GAME CHOICE rates, set so a week gives 3 meals, 6-7 toilet visits, 1 shower a day
        public readonly CityGen City; public readonly Nav Nav; public readonly List<Resident> People = new List<Resident>();
        public readonly List<Spot> Spots = new List<Spot>(); public double Clock;     // day-hours since day 0, 00:00 (day 0 a Monday)
        readonly Random _r; readonly Dictionary<string, List<Spot>> _byKind = new Dictionary<string, List<Spot>>();
        readonly Dictionary<int, float[]> _field = new Dictionary<int, float[]>();   // building -> walking seconds from every node to it
        public int Day { get { return (int)Math.Floor(Clock / 24); } }
        public double Hour { get { return Clock - 24 * Day; } }
        public bool Workday(int day) { int w = ((day % 7) + 7) % 7; return w < 5; }
        public string Failure = "";

        static readonly string[] Jobs = { "desk", "lab desk", "farm plot", "refinery", "assembler", "kitchen", "food processor", "medical room", "container", "status screen", "hangar door" };

        public Residents(CityGen city, Nav nav, int seed)
        {
            City = city; Nav = nav; _r = new Random(seed * 31 + 7);
            foreach (var p in city.Blocks)
            {
                string k = p.Role == "bed" ? "bed" : p.Role == "table" ? "table" : p.Role == "toilet" ? "toilet" : p.Role == "shower" ? "shower" : Jobs.Contains(p.Role) ? "job" : null;
                if (k == null) continue; var s = new Spot { Kind = k, Building = p.Building, Obj = p, Use = nav.UseCells(p).Where(nav.InMain).ToList() }; if (s.Use.Count == 0) continue;   // only what the city's walkable whole reaches
                if (k == "job" && p.Role == "hangar door" && city.Blocks.Any(q => q.Role == "hangar door" && q.Building == p.Building && q.X == p.X - 1 && q.Z == p.Z)) continue;   // one job per bay
                Spots.Add(s); List<Spot> l; if (!_byKind.TryGetValue(k, out l)) _byKind[k] = l = new List<Spot>(); l.Add(s);
            }
            // leisure outdoors: ground nodes near the buildings' exits (GAME CHOICE: one spot per exit)
            foreach (var e in city.Exits) { int best = -1; double bd = 1e9; for (int i = 0; i < nav.Node.Count; i++) { var q = nav.Node[i]; if (q[3] != 2) continue; double d = Math.Abs(q[0] - e[0]) + Math.Abs(q[2] - e[2]); if (d < bd && d > 4) { bd = d; best = i; } } if (best >= 0) { var s = new Spot { Kind = "outdoors", Building = -1, Use = new List<int> { best } }; Spots.Add(s); List<Spot> l; if (!_byKind.TryGetValue("outdoors", out l)) _byKind["outdoors"] = l = new List<Spot>(); l.Add(s); } }
            var jobs = _byKind.ContainsKey("job") ? _byKind["job"].OrderBy(x => _r.Next()).ToList() : new List<Spot>(); int ji = 0;
            foreach (var bed in _byKind["bed"])
            {
                var p = new Resident { Id = People.Count, Bed = bed, Home = bed.Building }; bed.Owner = p.Id;
                if (jobs.Count > 0) { p.Station = jobs[ji++ % jobs.Count]; p.Job = p.Station.Building; }   // a station may have more than one worker (shifts)
                // BLS Table 7: day 87.4 + split 0.9 + other 1.0 + irregular 2.1 = 91.4 % day; evening 3.2; night 3.4; rotating 1.9 (sums to 99.9)
                double u = _r.NextDouble() * 99.9; p.Shift = u < 91.4 ? 0 : u < 94.6 ? 1 : u < 98.0 ? 2 : 3;
                // GAME CHOICE start hours: day around 08:00 (a sum of two uniforms: 06:00-10:00, most near 08:00), evening 15:00, night 23:00
                p.ShiftStart = p.Shift == 1 ? 15 : p.Shift == 2 ? 23 : 6 + 2 * _r.NextDouble() + 2 * _r.NextDouble();
                p.Phase = p.ShiftStart - 6.5;     // the circadian trough ~6.5 h before the shift: wake ~1 h before it
                p.Node = bed.Use[0]; Place(p, p.Node);
                p.S = 0.15 + 0.4 * _r.NextDouble(); p.Hunger = _r.NextDouble(); p.Bladder = _r.NextDouble(); p.Dirt = _r.NextDouble();
                p.Agent.NodeBudget = 400;
                People.Add(p);
            }
        }

        // ---------------------------------------------------------------- distances
        float[] Field(int building)
        {
            float[] f; if (_field.TryGetValue(building, out f)) return f;
            // multi-source Dijkstra from every node inside the building
            f = new float[Nav.Node.Count]; for (int i = 0; i < f.Length; i++) f[i] = float.PositiveInfinity; var heap = new SortedSet<long>();
            var b = City.Buildings[building];
            for (int i = 0; i < Nav.Node.Count; i++) { var q = Nav.Node[i]; if (q[3] != 2 && b.InFoot(q[0], q[2], 0)) { f[i] = 0; heap.Add(i); } }
            while (heap.Count > 0)
            {
                long top = heap.Min; heap.Remove(top); int u = (int)(top & 0xFFFFFF); float du = f[u];
                for (int e = 0; e < Nav.Adj[u].Length; e++) { int v = Nav.Adj[u][e]; float nd = du + Nav.Cost[u][e]; if (nd < f[v]) { if (!float.IsPositiveInfinity(f[v])) heap.Remove(((long)(f[v] * 1000) << 24) | (uint)v); f[v] = nd; heap.Add(((long)(nd * 1000) << 24) | (uint)v); } }
            }
            _field[building] = f; return f;
        }
        /// <summary>Walking seconds from a node to a spot (via its building's field; outdoors: straight-line estimate).</summary>
        double Secs(int node, Spot s)
        {
            if (s.Building < 0) { var a = Nav.Node[node]; var b = Nav.Node[s.Use[0]]; return (Math.Abs(a[0] - b[0]) + Math.Abs(a[2] - b[2])) * Nav.Cell / Nav.WalkMs; }
            var f = Field(s.Building); double d = f[node]; if (float.IsPositiveInfinity((float)d)) return double.PositiveInfinity;
            var nb = City.Buildings[s.Building]; return d + (nb.W + nb.D) * 0.25 * Nav.Cell / Nav.WalkMs;   // + about half the way across inside (GAME CHOICE estimate)
        }

        // ---------------------------------------------------------------- the clock
        public void Step(double dtH)
        {
            Clock += dtH;
            foreach (var p in People) Tick(p, dtH);
        }

        void Tick(Resident p, double dt)
        {
            // needs
            if (p.Asleep) p.S *= Math.Exp(-dt / TauSleep); else p.S = 1 - (1 - p.S) * Math.Exp(-dt / TauWake);
            if (!p.Asleep) { p.Hunger += HungerPerH * dt; p.Bladder += BladderPerH * dt; }
            p.Dirt += DirtPerH * dt;
            if (Day != p.LastDay) { p.LastDay = Day; p.WorkedToday = 0; p.ChoresToday = 0; }
            p.Hours[(int)p.Doing] += dt;
            // the current activity
            if (p.Doing == Act.Walk) { Walk(p, dt * 3600 * p.WalkRate); return; }
            if (p.Doing != Act.None)
            {
                p.Left -= dt;
                if (p.Doing == Act.Sleep) { if (!(p.S <= Lower + Amp * Circ(p))) return; }       // sleep ends at the lower threshold
                else if (p.Doing == Act.Work) { p.WorkedToday += dt; if (p.Left > 0 && p.Hunger < 1.2 && p.Bladder < 1.2) return; }
                else if (p.Doing == Act.Chores) { p.ChoresToday += dt; if (p.Left > 0) return; }
                else if (p.Left > 0) return;
                Finish(p);
            }
            Decide(p);
        }
        double Circ(Resident p) { return Math.Cos(2 * Math.PI * (Hour - p.Phase - 12) / 24); }   // +1 half a day from the trough: thresholds high

        void Finish(Resident p)
        {
            switch (p.Doing)
            {
                case Act.Sleep: p.Asleep = false; break;
                case Act.Eat: p.Hunger = 0; p.Meals++; break;
                case Act.Toilet: p.Bladder = 0; p.Toilets++; break;
                case Act.Shower: p.Dirt = 0; p.Showers++; break;
            }
            if (p.Using != null) { p.Using.Holder = -1; p.Using = null; }
            p.Doing = Act.None; p.Agent.Finished();
        }

        // ---------------------------------------------------------------- deciding (GOAP)
        static readonly string[] PlaceKinds = { "", "bed", "table", "toilet", "shower", "job", "outdoors" };
        void Decide(Resident p)
        {
            bool sleepy = p.S >= Upper + Amp * Circ(p);
            bool inShift = Workday(Day) && InShift(p) && p.WorkedToday < ShiftH;
            var goals = new List<Goal>();
            if (sleepy) goals.Add(new Goal("sleep", 10).WantsFlag("slept"));
            if (p.Bladder >= 1) goals.Add(new Goal("toilet", 9).WantsFlag("relieved"));
            if (p.Hunger >= 1) goals.Add(new Goal("eat", 6 + (float)p.Hunger).WantsFlag("fed"));
            if (inShift && p.Station != null) goals.Add(new Goal("work", 5).WantsFlag("worked"));
            if (p.Dirt >= 1) goals.Add(new Goal("shower", 3).WantsFlag("clean"));
            if (p.ChoresToday < ChoresH && !inShift) goals.Add(new Goal("chores", 2).WantsFlag("tidied"));
            goals.Add(new Goal("leisure", 1).WantsFlag("relaxed"));
            // actions: walking to each kind of place (cost from where they stand), and the act there
            int at = 0; for (int k = 1; k < PlaceKinds.Length; k++) if (AtKind(p, PlaceKinds[k])) { at = k; break; }
            var acts = new List<GoapAction>();
            for (int k = 1; k < PlaceKinds.Length; k++)
            {
                if (k == at) continue; var s = Nearest(p, PlaceKinds[k]); if (s == null) continue;
                acts.Add(new GoapAction("walk to " + PlaceKinds[k], (float)Secs(p.Node, s)).Sets("at", k));
            }
            acts.Add(new GoapAction("sleep", 300).Needs("at", Compare.Eq, 1).SetsFlag("slept"));
            acts.Add(new GoapAction("eat", (float)(MealH * 3600)).Needs("at", Compare.Eq, 2).SetsFlag("fed"));
            acts.Add(new GoapAction("toilet", (float)(ToiletH * 3600)).Needs("at", Compare.Eq, 3).SetsFlag("relieved"));
            acts.Add(new GoapAction("shower", (float)(ShowerH * 3600)).Needs("at", Compare.Eq, 4).SetsFlag("clean"));
            acts.Add(new GoapAction("work", 3600).Needs("at", Compare.Eq, 5).SetsFlag("worked"));
            acts.Add(new GoapAction("chores", 1800).Needs("at", Compare.Eq, 1).SetsFlag("tidied"));
            acts.Add(new GoapAction("leisure", 1800).Needs("at", Compare.Eq, 2).SetsFlag("relaxed"));
            acts.Add(new GoapAction("leisure outdoors", 1800).Needs("at", Compare.Eq, 6).SetsFlag("relaxed"));
            acts.Add(new GoapAction("leisure at home", 2400).Needs("at", Compare.Eq, 1).SetsFlag("relaxed"));
            var plan = GoapPlanner.Best(new WorldState().Set("at", at), goals, acts, p.Agent.NodeBudget); p.Replans++;
            // v0.67.0: a cell can serve two kinds (a bed's use cell next to a toilet); "at" holds the first. If the plan walks to a kind
            // the person already stands at, plan once more from there (else a walk of no length: PeopleCheck P3 found 1.4 % of samples)
            if (plan.Found && plan.Actions.Count > 0 && plan.Actions[0].Name.StartsWith("walk to "))
            {
                int k2 = Array.IndexOf(PlaceKinds, plan.Actions[0].Name.Substring(8));
                if (k2 > 0 && k2 != at && AtKind(p, PlaceKinds[k2]))
                {
                    acts.RemoveAll(x => x.Name == "walk to " + PlaceKinds[k2]);
                    var here = Nearest(p, PlaceKinds[at]); if (at > 0 && here != null) acts.Add(new GoapAction("walk to " + PlaceKinds[at], (float)Secs(p.Node, here)).Sets("at", at));
                    plan = GoapPlanner.Best(new WorldState().Set("at", k2), goals, acts, p.Agent.NodeBudget); p.Replans++;
                }
            }
            if (!plan.Found || plan.Actions.Count == 0) { Begin(p, Act.Wait, 0.1, null); return; }
            p.Plan = plan.ToString(); var a = plan.Actions[0];
            if (a.Name.StartsWith("walk to ")) { var kind = a.Name.Substring(8); var s = Nearest(p, kind); if (s == null || !Go(p, s)) Begin(p, Act.Wait, 0.1, null); return; }
            switch (a.Name)
            {
                case "sleep": p.Asleep = true; Begin(p, Act.Sleep, 24, p.Bed); break;
                case "eat": Use(p, "table", Act.Eat, MealH); break;
                case "toilet": Use(p, "toilet", Act.Toilet, ToiletH); break;
                case "shower": Use(p, "shower", Act.Shower, ShowerH); break;
                case "work": Begin(p, Act.Work, Math.Min(WorkChunkH, ShiftH - p.WorkedToday), p.Station); break;
                case "chores": Begin(p, Act.Chores, 0.5, null); break;
                default: Begin(p, Act.Leisure, 0.5, null); break;
            }
        }
        bool InShift(Resident p)
        {
            double st = p.ShiftStart; if (p.Shift == 3) st = new[] { 7.0, 15, 23 }[(Day / 7) % 3];   // rotating: a week each
            double h = Hour - st; if (h < 0) h += 24; return h < ShiftH + 2;                               // the shift window, 2 h of slack
        }
        bool AtKind(Resident p, string kind)
        {
            if (kind == "bed") return p.Bed.Use.Contains(p.Node);
            if (kind == "job") return p.Station != null && p.Station.Use.Contains(p.Node);
            return _byKind.ContainsKey(kind) && _byKind[kind].Any(s => s.Use.Contains(p.Node));
        }
        /// <summary>Own bed / own station; else the nearest free one of the kind (the home building's toilets and showers first).</summary>
        Spot Nearest(Resident p, string kind)
        {
            if (kind == "bed") return p.Bed; if (kind == "job") return p.Station;
            List<Spot> l; if (!_byKind.TryGetValue(kind, out l)) return null;
            Spot best = null; double bd = double.MaxValue;
            foreach (var s in l)
            {
                if (s.Holder >= 0 && s.Holder != p.Id) continue;
                double d = (kind == "toilet" || kind == "shower") && s.Building == p.Home ? Math.Abs(s.Obj.Y - p.Bed.Obj.Y) * 30 : Secs(p.Node, s);
                if (d < bd) { bd = d; best = s; }
            }
            return best;
        }
        void Use(Resident p, string kind, Act act, double h)
        {
            var s = l_(kind).FirstOrDefault(q => q.Use.Contains(p.Node) && (q.Holder < 0 || q.Holder == p.Id));
            if (s == null) { p.Waits++; Begin(p, Act.Wait, 0.05, null); return; }   // taken: wait a moment, then decide again (the next nearest)
            s.Holder = p.Id; Begin(p, act, h, s);
        }
        List<Spot> l_(string k) { List<Spot> l; return _byKind.TryGetValue(k, out l) ? l : new List<Spot>(); }
        void Begin(Resident p, Act a, double h, Spot s) { p.Doing = a; p.Left = h; p.Using = s; if (s != null && s.Holder < 0 && s.Kind != "bed" && s.Kind != "job") s.Holder = p.Id; }

        // ---------------------------------------------------------------- walking
        bool Go(Resident p, Spot s)
        {
            int target = s.Use.OrderBy(u => Math.Abs(Nav.Node[u][0] - Nav.Node[p.Node][0]) + Math.Abs(Nav.Node[u][2] - Nav.Node[p.Node][2])).First();
            var path = Nav.Path(p.Node, target); if (path == null) { Failure = "no path for resident " + p.Id + " to " + s.Kind; return false; }
            if (s.Kind != "bed" && s.Kind != "job" && s.Kind != "outdoors") s.Holder = p.Id;   // reserve on the way (released on use or replan)
            p.Path = path; p.PathI = 0; p.SegLeft = 0; p.Doing = Act.Walk; p.Trips++; p.Using = s; return true;
        }
        void Walk(Resident p, double secs)
        {
            while (secs > 0 && p.PathI < p.Path.Count - 1)
            {
                int a = p.Path[p.PathI], b = p.Path[p.PathI + 1];
                if (p.SegLeft <= 0) { int e = Array.IndexOf(Nav.Adj[a], b); p.SegLeft = e >= 0 ? Nav.Cost[a][e] : 2; }
                double step = Math.Min(secs, p.SegLeft); p.SegLeft -= step; secs -= step;
                if (p.SegLeft <= 1e-6) { p.PathI++; p.Node = b; Place(p, b); var na = Nav.Node[a]; var nb = Nav.Node[b]; p.Dir = new double[] { nb[0] - na[0], 0, nb[2] - na[2] }; }
            }
            if (p.PathI >= p.Path.Count - 1)
            {   // arrived: the reservation passes to the act; decide what to do here
                var s = p.Using; p.Doing = Act.None; p.Using = null; p.Path = null; p.Agent.Finished();
                if (s != null && s.Holder == p.Id) s.Holder = -1;   // released; Use() takes it again at once if still free
                Decide(p);
            }
        }
        void Place(Resident p, int node) { var q = Nav.Node[node]; p.Pos[0] = q[0]; p.Pos[1] = q[1]; p.Pos[2] = q[2]; }
    }
}
