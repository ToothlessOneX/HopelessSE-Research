using System;
using System.Collections.Generic;
using System.Text;

namespace HopelessBiosphere.Animals
{
    public enum Event
    {
        Born = 0,
        Died = 1,
        Killed = 2,          // by a player
        Starved = 3,
        OldAge = 4,
        KilledByRival = 5,   // another animal of its own kind
        Eaten = 6,           // taken by a predator
        Dispersed = 7,       // left its group to find ground of its own
        PackFounded = 8,
        PackLost = 9,
        MorphStep = 10,
        AteWell = 11,
        Drank = 12
    }

    /// <summary>One line of history. Fixed width on purpose - see Ledger.</summary>
    public struct Entry
    {
        public double At;          // game seconds
        public Event What;
        public int Species;        // index into Species.All
        public int Lineage;
        public int Animal;
        public int Pack;
        public double Detail;      // age, divergence, amount - per event

        public override string ToString()
        {
            var sb = new StringBuilder();
            sb.Append(At.ToString("F0")).Append('\t');
            sb.Append(Species).Append('\t');
            sb.Append((int)What).Append('\t');
            sb.Append(Lineage).Append('\t');
            sb.Append(Animal).Append('\t');
            sb.Append(Pack).Append('\t');
            sb.Append(Detail.ToString("R"));
            return sb.ToString();
        }
    }

    /// <summary>
    /// The history of every animal on a planet, as an append-only record.
    ///
    /// WHY A LEDGER AND NOT JUST SAVED STATE. Saved state answers "what is
    /// alive now". It cannot answer "has this lineage been here forty
    /// generations", "did the wolves on this planet get faster because of
    /// me", or "when did they stop looking like wolves" - and those are the
    /// only questions that make an evolving population worth having. A
    /// population you cannot read the history of is just a spawn table with
    /// extra steps.
    ///
    /// It is also the only honest way to show the player what happened while
    /// they were away. "The pack that denned north of you lost three pups to
    /// starvation last winter" is a sentence the ledger can produce and a
    /// state snapshot cannot.
    ///
    /// APPEND-ONLY, AND BOUNDED. A planet running for a hundred hours would
    /// write a lot of lines, so the file is rotated: the live tail stays in
    /// memory and in the newest file, and older spans are folded into
    /// summary rows rather than kept entry by entry. What survives folding
    /// is chosen to keep the questions above answerable - births, deaths by
    /// cause, and every morph step - and to discard what is only ever noise
    /// at a distance, like individual meals.
    /// </summary>
    public sealed class Ledger
    {
        /// <summary>Entries kept verbatim before the oldest get folded.</summary>
        public int TailLimit = 4000;

        private readonly List<Entry> _tail = new List<Entry>();

        /// <summary>Folded totals, by event, for everything older than the tail.</summary>
        private readonly Dictionary<int, int> _folded = new Dictionary<int, int>();

        /// <summary>Folded span: the history before this is summary only.</summary>
        public double FoldedUpTo;

        public int TailCount { get { return _tail.Count; } }

        public IList<Entry> Tail { get { return _tail; } }

        public void Write(double at, Event what, Species species, int lineage,
                          int animal, int pack, double detail)
        {
            int si = 0;
            for (int i = 0; i < Species.All.Length; i++)
                if (Species.All[i] == species) { si = i; break; }

            _tail.Add(new Entry
            {
                At = at, What = what, Species = si,
                Lineage = lineage, Animal = animal, Pack = pack, Detail = detail
            });

            if (_tail.Count > TailLimit) Fold();
        }

        /// <summary>
        /// Fold the oldest half of the tail into counts.
        ///
        /// Half rather than one entry at a time, so folding is amortised and
        /// a busy planet does not pay for it on every birth.
        /// </summary>
        public void Fold()
        {
            int cut = _tail.Count / 2;
            if (cut <= 0) return;

            for (int i = 0; i < cut; i++)
            {
                var e = _tail[i];
                int key = e.Species * 100 + (int)e.What;
                int had;
                _folded[key] = _folded.TryGetValue(key, out had) ? had + 1 : 1;
                if (e.At > FoldedUpTo) FoldedUpTo = e.At;
            }
            _tail.RemoveRange(0, cut);
        }

        /// <summary>Total of one event for one species, folded plus tail.</summary>
        public int Count(Species species, Event what)
        {
            int si = 0;
            for (int i = 0; i < Species.All.Length; i++)
                if (Species.All[i] == species) { si = i; break; }

            int total;
            _folded.TryGetValue(si * 100 + (int)what, out total);

            for (int i = 0; i < _tail.Count; i++)
                if (_tail[i].Species == si && _tail[i].What == what) total++;

            return total;
        }

        /// <summary>
        /// What happened on this planet, in a form a player can read. This
        /// is the point of the whole file.
        /// </summary>
        public string Chronicle(Species species)
        {
            var sb = new StringBuilder();
            sb.Append(species.Name).Append(": ");
            sb.Append(Count(species, Event.Born)).Append(" born, ");

            int killed = Count(species, Event.Killed);
            int starved = Count(species, Event.Starved);
            int old = Count(species, Event.OldAge);
            int rival = Count(species, Event.KilledByRival);
            int eaten = Count(species, Event.Eaten);
            int dead = killed + starved + old + rival + eaten;

            sb.Append(dead).Append(" dead (");
            sb.Append(killed).Append(" by players, ");
            sb.Append(eaten).Append(" taken, ");
            sb.Append(starved).Append(" starved, ");
            sb.Append(rival).Append(" by their own kind, ");
            sb.Append(old).Append(" of old age)");

            int morphs = Count(species, Event.MorphStep);
            if (morphs > 0) sb.Append(", ").Append(morphs).Append(" change(s) of form");

            int founded = Count(species, Event.PackFounded);
            int lost = Count(species, Event.PackLost);
            if (founded > 0 || lost > 0)
                sb.Append(", ").Append(founded).Append(" group(s) founded and ")
                  .Append(lost).Append(" lost");

            return sb.ToString();
        }

        /// <summary>
        /// Serialise for the save. Tab-separated lines, newest last, with
        /// the folded counts first - plain text because a history nobody can
        /// read with a text editor is a history nobody will ever check.
        /// </summary>
        public string Serialise()
        {
            var sb = new StringBuilder();
            sb.Append("# HopelessWolves ledger v1\n");
            sb.Append("# foldedUpTo\t").Append(FoldedUpTo.ToString("R")).Append('\n');
            foreach (var kv in _folded)
                sb.Append("F\t").Append(kv.Key).Append('\t').Append(kv.Value).Append('\n');
            for (int i = 0; i < _tail.Count; i++)
                sb.Append("E\t").Append(_tail[i].ToString()).Append('\n');
            return sb.ToString();
        }

        public static Ledger Parse(string text)
        {
            var led = new Ledger();
            if (string.IsNullOrEmpty(text)) return led;

            var lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.Length == 0) continue;

                if (line.StartsWith("# foldedUpTo", StringComparison.Ordinal))
                {
                    var bits = line.Split('\t');
                    if (bits.Length > 1) led.FoldedUpTo = ParseD(bits[1]);
                    continue;
                }
                if (line[0] == '#') continue;

                var f = line.Split('\t');
                if (f[0] == "F" && f.Length >= 3)
                {
                    led._folded[(int)ParseD(f[1])] = (int)ParseD(f[2]);
                }
                else if (f[0] == "E" && f.Length >= 8)
                {
                    led._tail.Add(new Entry
                    {
                        At = ParseD(f[1]),
                        Species = (int)ParseD(f[2]),
                        What = (Event)(int)ParseD(f[3]),
                        Lineage = (int)ParseD(f[4]),
                        Animal = (int)ParseD(f[5]),
                        Pack = (int)ParseD(f[6]),
                        Detail = ParseD(f[7])
                    });
                }
            }
            return led;
        }

        private static double ParseD(string s)
        {
            double v;
            return double.TryParse(s, System.Globalization.NumberStyles.Float,
                                   System.Globalization.CultureInfo.InvariantCulture, out v)
                   ? v : 0.0;
        }
    }
}
