// Goap.cs (HopelessBiosphere v0.67.0, 2026-11-04): taken from HopelessEncounters (Data/Scripts/HopelessEnc/Goap.cs, 2026-09-06) for
// the city's NPCs. Owner, 2026-11-04: "the goap planner in hopeless encounters never really worked. you will need to make it work to
// use it here". This is the HE file UNCHANGED (namespace only) -- the baseline that Tests/GoapCheck.cs measures; the fixes follow in
// GoapFixed.cs once the faults are measured.
using System;
using System.Collections.Generic;
using System.Text;

namespace HopelessBiosphere.People.HE
{
    // ==================================================================
    // GOAP - goals instead of loops
    // ==================================================================
    //
    // Personnel currently walk a fixed cycle: task one, task two, task
    // three, repeat. That is convincing for about ten minutes, because it
    // is the same ten minutes every time and nothing a player does changes
    // it. A storekeeper whose shelves are empty goes on cashing up.
    //
    // Goal-oriented action planning replaces the loop with a search. Give
    // an agent GOALS with weights and ACTIONS with preconditions and
    // effects, and it works out a route between them. The storekeeper low
    // on stock goes and gets some - not because anybody wrote "if low then
    // fetch", but because fetching is the only action whose effects reach
    // the goal.
    //
    // CREDIT. The design is Jeff Orkin's, from the F.E.A.R. AI, and this
    // shape in particular follows caesuric/mountain-goap (MIT), which the
    // Living World Sourcebook identified. Mountain GOAP is NOT vendored,
    // and the reason is the whitelist rather than the licence:
    //
    //     it plans on Tasks             a mod script has one thread and
    //                                   must not block the game on a
    //                                   background plan it cannot cancel
    //
    //     its state is <string, object> boxing, reference comparison, and
    //                                   a closed set that cannot be keyed
    //                                   deterministically
    //
    // Both are load-bearing for us, so this is our own, and small enough
    // to read in one sitting.
    //
    // WHAT WE CHANGED, AND WHY IT MATTERS HERE
    //
    //   STATE IS <string, int>. Booleans are 0 and 1, everything else is a
    //   count - stock on the shelf, metres from post, minutes since a
    //   break. No boxing, and a state can be hashed to a canonical string
    //   so the closed set actually closes.
    //
    //   PLANNING IS DETERMINISTIC. Actions are considered in list order and
    //   heap ties break by insertion order, so the same world plans the
    //   same way twice. This mod restaffs from a seed precisely so a
    //   station keeps the same people across a reload; it would be a poor
    //   trade if those people then behaved differently every load.
    //
    //   PLANNING IS BOUNDED. A node budget, not a timeout. Wall-clock
    //   budgets make a session's behaviour depend on how busy the machine
    //   is, which is the sort of bug that only ever reproduces on somebody
    //   else's server.
    //
    //   EVERY ACTION CARRIES ITS ANIMATION. The planner picks what to do;
    //   the trigger to play comes with it, so there is no second table
    //   mapping one to the other and no way for them to drift apart.
    //
    // THIS FILE CALLS NOTHING. No Keen types, no clock, no ambient random.
    // The harness runs it on a machine with no game installed.
    // ==================================================================

    /// <summary>How a precondition compares state against a value.</summary>
    public enum Compare { Eq = 0, Ne, Lt, Le, Gt, Ge }

    /// <summary>How an effect changes state.</summary>
    public enum Mutate { Set = 0, Add }

    /// <summary>"stock is at least 20", "at_counter is 1".</summary>
    public struct Condition
    {
        public string Key;
        public Compare Op;
        public int Value;

        public Condition(string key, Compare op, int value)
        {
            Key = key; Op = op; Value = value;
        }

        public bool Holds(int actual)
        {
            switch (Op)
            {
                case Compare.Eq: return actual == Value;
                case Compare.Ne: return actual != Value;
                case Compare.Lt: return actual < Value;
                case Compare.Le: return actual <= Value;
                case Compare.Gt: return actual > Value;
                case Compare.Ge: return actual >= Value;
                default: return false;
            }
        }

        public override string ToString()
        {
            string op;
            switch (Op)
            {
                case Compare.Eq: op = "=="; break;
                case Compare.Ne: op = "!="; break;
                case Compare.Lt: op = "<"; break;
                case Compare.Le: op = "<="; break;
                case Compare.Gt: op = ">"; break;
                default: op = ">="; break;
            }
            return Key + " " + op + " " + Value;
        }
    }

    /// <summary>"set at_counter to 1", "add -5 to stock".</summary>
    public struct Effect
    {
        public string Key;
        public Mutate Op;
        public int Value;

        public Effect(string key, Mutate op, int value)
        {
            Key = key; Op = op; Value = value;
        }

        public override string ToString()
        {
            return Key + (Op == Mutate.Set ? " = " : " += ") + Value;
        }
    }

    /// <summary>
    /// What the agent believes about the world.
    ///
    /// Absent keys read as zero rather than throwing, which means a goal
    /// can name a fact no sensor has reported yet and simply be unmet.
    /// That is the right default: an agent that has not been told the
    /// shelves are stocked should assume they are not.
    /// </summary>
    public class WorldState
    {
        private readonly Dictionary<string, int> _values;

        public WorldState()
        {
            _values = new Dictionary<string, int>(StringComparer.Ordinal);
        }

        private WorldState(Dictionary<string, int> values)
        {
            _values = new Dictionary<string, int>(values, StringComparer.Ordinal);
        }

        public int Count { get { return _values.Count; } }

        public int Get(string key)
        {
            int v;
            return _values.TryGetValue(key, out v) ? v : 0;
        }

        public WorldState Set(string key, int value)
        {
            if (!string.IsNullOrEmpty(key)) _values[key] = value;
            return this;
        }

        public WorldState SetFlag(string key, bool value = true)
        {
            return Set(key, value ? 1 : 0);
        }

        public bool Flag(string key) { return Get(key) != 0; }

        public WorldState Clone() { return new WorldState(_values); }

        public bool Holds(Condition condition)
        {
            return condition.Holds(Get(condition.Key));
        }

        public void Apply(Effect effect)
        {
            if (string.IsNullOrEmpty(effect.Key)) return;
            if (effect.Op == Mutate.Set) _values[effect.Key] = effect.Value;
            else _values[effect.Key] = Get(effect.Key) + effect.Value;
        }

        /// <summary>
        /// A canonical string for the closed set.
        ///
        /// Sorted, because Dictionary enumeration order is not guaranteed
        /// and a closed set keyed on an unstable string is a closed set
        /// that lets the same state back in - which turns a search into a
        /// budget-exhausting walk.
        /// </summary>
        public string Signature()
        {
            var keys = new List<string>(_values.Keys);
            keys.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder();
            for (int i = 0; i < keys.Count; i++)
            {
                int v = _values[keys[i]];
                if (v == 0) continue;      // zero is the default; omit it
                if (sb.Length > 0) sb.Append('|');
                sb.Append(keys[i]).Append('=').Append(v);
            }
            return sb.ToString();
        }

        public override string ToString() { return Signature(); }
    }

    /// <summary>Something an agent can do, and what it looks like.</summary>
    public class GoapAction
    {
        public string Name = "";

        /// <summary>What /hope staff prints. Lower case, no full stop.</summary>
        public string Label = "";

        /// <summary>
        /// Animation trigger to fire while this action runs, or null.
        ///
        /// Carried BY the action rather than looked up from it. A second
        /// table mapping action to animation is a second table that can
        /// disagree with the first.
        /// </summary>
        public string Animation;

        /// <summary>
        /// How expensive this is, in whatever unit the goals are weighed
        /// in. Seconds of work is the natural one and what the shipped
        /// actions use.
        /// </summary>
        public float Cost = 1.0f;

        public List<Condition> Preconditions = new List<Condition>();
        public List<Effect> Effects = new List<Effect>();

        public GoapAction() { }

        public GoapAction(string name, float cost = 1.0f, string label = null,
                          string animation = null)
        {
            Name = name;
            Cost = cost;
            Label = label ?? name;
            Animation = animation;
        }

        public GoapAction Needs(string key, Compare op, int value)
        {
            Preconditions.Add(new Condition(key, op, value));
            return this;
        }

        public GoapAction NeedsFlag(string key, bool value = true)
        {
            return Needs(key, Compare.Eq, value ? 1 : 0);
        }

        public GoapAction Sets(string key, int value)
        {
            Effects.Add(new Effect(key, Mutate.Set, value));
            return this;
        }

        public GoapAction SetsFlag(string key, bool value = true)
        {
            return Sets(key, value ? 1 : 0);
        }

        public GoapAction Adds(string key, int delta)
        {
            Effects.Add(new Effect(key, Mutate.Add, delta));
            return this;
        }

        public bool IsApplicable(WorldState state)
        {
            for (int i = 0; i < Preconditions.Count; i++)
                if (!state.Holds(Preconditions[i])) return false;
            return true;
        }

        public WorldState Apply(WorldState state)
        {
            var next = state.Clone();
            for (int i = 0; i < Effects.Count; i++) next.Apply(Effects[i]);
            return next;
        }

        public override string ToString() { return Name; }
    }

    /// <summary>A state the agent would like to bring about, and how much.</summary>
    public class Goal
    {
        public string Name = "";

        /// <summary>
        /// How badly. Compared across goals, so the numbers only mean
        /// anything relative to each other.
        /// </summary>
        public float Weight = 1.0f;

        public List<Condition> Desired = new List<Condition>();

        public Goal() { }

        public Goal(string name, float weight = 1.0f)
        {
            Name = name;
            Weight = weight;
        }

        public Goal Wants(string key, Compare op, int value)
        {
            Desired.Add(new Condition(key, op, value));
            return this;
        }

        public Goal WantsFlag(string key, bool value = true)
        {
            return Wants(key, Compare.Eq, value ? 1 : 0);
        }

        public bool SatisfiedBy(WorldState state)
        {
            for (int i = 0; i < Desired.Count; i++)
                if (!state.Holds(Desired[i])) return false;
            return true;
        }

        /// <summary>How many of the wanted conditions do not hold. The heuristic.</summary>
        public int Unmet(WorldState state)
        {
            int n = 0;
            for (int i = 0; i < Desired.Count; i++)
                if (!state.Holds(Desired[i])) n++;
            return n;
        }

        public override string ToString() { return Name; }
    }

    /// <summary>The route the planner found, and what it cost to find.</summary>
    public class GoapPlan
    {
        public Goal Goal;
        public List<GoapAction> Actions = new List<GoapAction>();
        public float Cost;
        public int NodesExpanded;

        /// <summary>False when no sequence of actions reaches the goal.</summary>
        public bool Found;

        /// <summary>
        /// True when the search was cut short - by the node budget or by the
        /// plan-length cap - rather than having run out of options. When this
        /// is set, <see cref="Found"/> being false is not proof that no plan
        /// exists, only that none was found within the bounds.
        /// </summary>
        public bool Exhausted;

        /// <summary>How far along the plan the agent has got.</summary>
        public int Step;

        public bool Complete { get { return Step >= Actions.Count; } }

        public GoapAction Current
        {
            get { return Step >= 0 && Step < Actions.Count ? Actions[Step] : null; }
        }

        /// <summary>The trigger for what the agent is doing right now, or "".</summary>
        public string CurrentAnimation
        {
            get
            {
                var a = Current;
                return a == null || a.Animation == null ? "" : a.Animation;
            }
        }

        public string CurrentLabel
        {
            get
            {
                var a = Current;
                return a == null ? "" : a.Label;
            }
        }

        public void Advance() { Step++; }

        public override string ToString()
        {
            if (!Found) return "(no plan" + (Exhausted ? ", search truncated)" : ")");
            var sb = new StringBuilder();
            sb.Append(Goal == null ? "?" : Goal.Name).Append(": ");
            for (int i = 0; i < Actions.Count; i++)
            {
                if (i > 0) sb.Append(" -> ");
                if (i == Step) sb.Append('[');
                sb.Append(Actions[i].Name);
                if (i == Step) sb.Append(']');
            }
            sb.Append("  cost ").Append(Cost.ToString("F1"));
            return sb.ToString();
        }
    }

    // ------------------------------------------------------------------
    //  The planner
    // ------------------------------------------------------------------

    public static class GoapPlanner
    {
        /// <summary>
        /// Nodes, not milliseconds.
        ///
        /// A wall-clock budget makes behaviour depend on how loaded the
        /// machine is, so the same station plans differently on a busy
        /// dedicated server than it does in your test world - and that is
        /// the kind of bug that only reproduces on somebody else's box.
        /// </summary>
        public const int DefaultNodeBudget = 2000;

        /// <summary>Refuse to build a plan longer than this.</summary>
        public const int MaxPlanLength = 12;

        private struct Node
        {
            public WorldState State;
            public int Parent;
            public int ActionIndex;
            public float G;
            public float F;
            public int Depth;
        }

        /// <summary>
        /// A* from the current state to one that satisfies the goal.
        ///
        /// The heuristic is the count of unmet goal conditions, which is
        /// the standard GOAP one. It is admissible when an action fixes at
        /// most one condition and can overestimate when one fixes several,
        /// making the search greedy rather than strictly optimal. That is
        /// the accepted trade: for the plan lengths a station needs, a
        /// slightly suboptimal plan found quickly beats an optimal one
        /// found on the next tick.
        /// </summary>
        public static GoapPlan Plan(WorldState start, Goal goal,
                                    IList<GoapAction> actions,
                                    int nodeBudget = DefaultNodeBudget)
        {
            var plan = new GoapPlan { Goal = goal };
            if (start == null || goal == null || actions == null) return plan;

            if (goal.SatisfiedBy(start))
            {
                plan.Found = true;       // nothing to do, and that is a plan
                return plan;
            }

            var nodes = new List<Node>();
            var open = new MinHeap();
            var closed = new HashSet<string>(StringComparer.Ordinal);

            nodes.Add(new Node
            {
                State = start,
                Parent = -1,
                ActionIndex = -1,
                G = 0f,
                F = goal.Unmet(start),
                Depth = 0,
            });
            open.Push(0, nodes[0].F);

            int expanded = 0;
            bool truncated = false;

            while (open.Count > 0)
            {
                if (expanded >= nodeBudget)
                {
                    plan.Exhausted = true;
                    break;
                }

                int index = open.Pop();
                var node = nodes[index];

                string signature = node.State.Signature();
                if (!closed.Add(signature)) continue;
                expanded++;

                if (goal.SatisfiedBy(node.State))
                {
                    Reconstruct(plan, nodes, index, actions);
                    plan.Found = true;
                    plan.Cost = node.G;
                    plan.NodesExpanded = expanded;
                    return plan;
                }

                // The depth cap cuts this branch off. That is a truncation, not
                // a proof that nothing lies beyond it, so the plan must say so
                // rather than reporting a clean "impossible".
                if (node.Depth >= MaxPlanLength) { truncated = true; continue; }

                // In list order, deliberately: the search must be repeatable.
                for (int a = 0; a < actions.Count; a++)
                {
                    var action = actions[a];
                    if (action == null || !action.IsApplicable(node.State)) continue;

                    var next = action.Apply(node.State);

                    // An action that changes nothing is a loop with extra
                    // steps. Dropping it here is cheaper than letting the
                    // closed set catch it later.
                    if (next.Signature() == signature) continue;
                    if (closed.Contains(next.Signature())) continue;

                    float g = node.G + (action.Cost < 0f ? 0f : action.Cost);
                    var child = new Node
                    {
                        State = next,
                        Parent = index,
                        ActionIndex = a,
                        G = g,
                        F = g + goal.Unmet(next),
                        Depth = node.Depth + 1,
                    };
                    nodes.Add(child);
                    open.Push(nodes.Count - 1, child.F);
                }
            }

            plan.NodesExpanded = expanded;
            if (truncated) plan.Exhausted = true;
            return plan;
        }

        private static void Reconstruct(GoapPlan plan, List<Node> nodes, int index,
                                        IList<GoapAction> actions)
        {
            var reversed = new List<GoapAction>();
            int cursor = index;
            while (cursor >= 0)
            {
                var node = nodes[cursor];
                if (node.ActionIndex >= 0) reversed.Add(actions[node.ActionIndex]);
                cursor = node.Parent;
            }
            for (int i = reversed.Count - 1; i >= 0; i--) plan.Actions.Add(reversed[i]);
        }

        /// <summary>
        /// Plan for every goal and keep the best bargain.
        ///
        /// Scored as weight divided by cost, not weight alone. A goal worth
        /// twice as much but six times as far away is the wrong thing to
        /// walk towards, and picking purely on weight is how an agent ends
        /// up permanently in transit to the most important thing it will
        /// never reach.
        ///
        /// Goals are tried in list order and ties keep the earlier one, so
        /// the caller decides precedence by how they write the list.
        /// </summary>
        public static GoapPlan Best(WorldState start, IList<Goal> goals,
                                    IList<GoapAction> actions,
                                    int nodeBudget = DefaultNodeBudget)
        {
            GoapPlan best = null;
            float bestWeight = 0f;
            float bestCost = 0f;
            int spent = 0;

            if (goals == null) return new GoapPlan();

            for (int i = 0; i < goals.Count; i++)
            {
                var goal = goals[i];
                if (goal == null) continue;

                int remaining = nodeBudget - spent;
                if (remaining <= 0) break;

                var plan = Plan(start, goal, actions, remaining);
                spent += plan.NodesExpanded;
                if (!plan.Found) continue;

                // An already-satisfied goal costs nothing and is not worth
                // acting on.
                if (plan.Actions.Count == 0) continue;

                if (best == null || Beats(goal.Weight, plan.Cost, bestWeight, bestCost))
                {
                    bestWeight = goal.Weight;
                    bestCost = plan.Cost;
                    best = plan;
                }
            }

            return best ?? new GoapPlan();
        }

        /// <summary>
        /// How far apart two goals' weights have to be before importance
        /// decides on its own.
        ///
        /// Inside this band two goals are treated as equally important and
        /// the cheaper plan wins, which is the sensible thing to do with
        /// two jobs that both need doing. Outside it, the more important
        /// one wins however long it takes.
        ///
        /// Fifteen per cent is wide enough that an author nudging a weight
        /// from 1.0 to 1.1 gets "about the same, do the quick one" rather
        /// than a silent change of priority, and narrow enough that the
        /// weights this mod actually ships - 0.6 to 5.0, none of them
        /// within fifteen per cent of another in the same family - are
        /// ordered by importance alone.
        /// </summary>
        public const float WeightTolerance = 0.15f;

        /// <summary>
        /// Does a goal of this weight, reachable at this cost, beat the
        /// best one so far?
        ///
        /// WHY THIS IS NOT A SCORE ANY MORE. It used to be
        /// weight / (1 + cost), and that puts cost in the denominator,
        /// where it can outweigh any amount of importance. With the mod's
        /// own numbers: a keeper standing at an empty counter scored
        /// "serve" (weight 3) at 3/35 = 0.086 because restocking means a
        /// walk to the stores and back, and "balance" (weight 1) at
        /// 1/7 = 0.143 because cashing up is right there. So the shop ran
        /// out of stock and the keeper counted the till, over and over,
        /// and every part of that was working as written.
        ///
        /// The two questions were confused. Cost answers HOW to reach a
        /// goal, and the search already minimises it - the plan handed in
        /// here is the cheapest one that reaches this goal. Weight answers
        /// WHICH goal is worth reaching, and an expensive job does not stop
        /// being the important one because it is expensive. Cost only gets
        /// a say between goals that are about equally important.
        ///
        /// The failure this replaces was not a tuning problem. No pair of
        /// weights makes weight/(1+cost) rank a distant goal above a near
        /// one when the near one is cheap enough, because the ordering
        /// depends on the world, not on the weights.
        /// </summary>
        public static bool Beats(float weight, float cost, float bestWeight, float bestCost)
        {
            if (weight > bestWeight * (1f + WeightTolerance)) return true;
            if (bestWeight > weight * (1f + WeightTolerance)) return false;

            // Comparably important. Do the one that is done sooner, and
            // break an exact tie by keeping what was already chosen, so
            // the order goals are declared in stays the tie-breaker and
            // the planner stays repeatable.
            return cost < bestCost;
        }

        // --------------------------------------------------------------
        //  A binary heap, because System.Collections.Generic has no
        //  priority queue on this runtime and a mod may not add one.
        //  Ties break by insertion order so the search is repeatable.
        // --------------------------------------------------------------
        private class MinHeap
        {
            private readonly List<int> _ids = new List<int>();
            private readonly List<float> _keys = new List<float>();
            private readonly List<int> _seq = new List<int>();
            private int _counter;

            public int Count { get { return _ids.Count; } }

            public void Push(int id, float key)
            {
                _ids.Add(id);
                _keys.Add(key);
                _seq.Add(_counter++);
                int i = _ids.Count - 1;
                while (i > 0)
                {
                    int parent = (i - 1) / 2;
                    if (!Less(i, parent)) break;
                    Swap(i, parent);
                    i = parent;
                }
            }

            public int Pop()
            {
                int top = _ids[0];
                int last = _ids.Count - 1;
                Swap(0, last);
                _ids.RemoveAt(last);
                _keys.RemoveAt(last);
                _seq.RemoveAt(last);

                int i = 0;
                while (true)
                {
                    int l = 2 * i + 1, r = 2 * i + 2, smallest = i;
                    if (l < _ids.Count && Less(l, smallest)) smallest = l;
                    if (r < _ids.Count && Less(r, smallest)) smallest = r;
                    if (smallest == i) break;
                    Swap(i, smallest);
                    i = smallest;
                }
                return top;
            }

            private bool Less(int a, int b)
            {
                if (_keys[a] < _keys[b]) return true;
                if (_keys[a] > _keys[b]) return false;
                return _seq[a] < _seq[b];
            }

            private void Swap(int a, int b)
            {
                int id = _ids[a]; _ids[a] = _ids[b]; _ids[b] = id;
                float k = _keys[a]; _keys[a] = _keys[b]; _keys[b] = k;
                int s = _seq[a]; _seq[a] = _seq[b]; _seq[b] = s;
            }
        }
    }

    // ------------------------------------------------------------------
    //  An agent: goals, actions, and the plan it is partway through
    // ------------------------------------------------------------------

    /// <summary>
    /// One planning entity. Holds no game references and does not act -
    /// it decides, and the keeper carries the decision out.
    ///
    /// The replanning rule is the important part. Planning every tick
    /// would make an agent change its mind faster than it can walk
    /// anywhere; never replanning would make it finish a plan whose
    /// premise has gone. So: replan when the plan runs out, when the
    /// current action's preconditions stop holding, or when the caller
    /// says the world moved.
    /// </summary>
    public class GoapAgent
    {
        public string Name = "";
        public List<Goal> Goals = new List<Goal>();
        public List<GoapAction> Actions = new List<GoapAction>();
        public GoapPlan Plan = new GoapPlan();

        public int NodeBudget = GoapPlanner.DefaultNodeBudget;

        /// <summary>How many times this agent has planned. Diagnostics.</summary>
        public int Replans;

        /// <summary>Set when the last planning attempt found nothing to do.</summary>
        public bool Idle { get { return Plan == null || !Plan.Found || Plan.Complete; } }

        public GoapAgent() { }

        public GoapAgent(string name) { Name = name; }

        /// <summary>
        /// Decide what to do now. Returns the action to be running, or null
        /// when there is nothing worth doing.
        /// </summary>
        public GoapAction Think(WorldState state, bool worldChanged = false)
        {
            if (state == null) return null;

            bool needsPlan =
                worldChanged
                || Plan == null
                || !Plan.Found
                || Plan.Complete
                || (Plan.Current != null && !Plan.Current.IsApplicable(state));

            if (needsPlan)
            {
                Plan = GoapPlanner.Best(state, Goals, Actions, NodeBudget);
                Replans++;
            }
            return Plan.Current;
        }

        /// <summary>Report the current action finished, and move on.</summary>
        public void Finished() { if (Plan != null) Plan.Advance(); }

        /// <summary>Throw the plan away; the next Think starts fresh.</summary>
        public void Forget() { Plan = new GoapPlan(); }
    }
}
