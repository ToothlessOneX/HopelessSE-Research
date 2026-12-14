using System;
using System.Text;

namespace HopelessBiosphere.Animals
{
    /// <summary>
    /// What one animal learned while it was alive.
    ///
    /// THIS IS NOT THE GENOME AND MUST NOT BE CONFUSED WITH IT. The genome
    /// is what the animal was born with and what it passes on. This is what
    /// happened to it, and it dies with the animal.
    ///
    /// Keeping them apart is the whole point. If experience inherited
    /// directly, one wolf being shot would make its grandchildren afraid of
    /// guns they have never seen, and the population would converge in
    /// three generations onto whatever the player did last Tuesday. What
    /// actually inherits is the STARTING disposition (BornBold) and the
    /// CAPACITY to change (Plasticity), so selection favours animals that
    /// learn the right things quickly - which is the Baldwin effect, and it
    /// makes learning and evolution reinforce each other instead of one
    /// replacing the other.
    ///
    /// The engine has somewhere to put this: MyPerTreeBotMemory carries a
    /// blackboard with AddBlackboardMemoryInstance and an
    /// OnMemoryValueChanged event, which is per-bot and is exactly what a
    /// behaviour tree reads when it decides whether to flee.
    /// </summary>
    public sealed class Personality
    {
        /// <summary>
        /// Willingness to close with something dangerous. 0 flees from
        /// everything, 1 charges anything. Starts at the genome's BornBold.
        /// </summary>
        public double Boldness;

        /// <summary>
        /// Learned wariness of players specifically. Separate from Boldness
        /// because an animal can be bold about terrain and cowardly about
        /// the thing that shot it - and that distinction is most of what
        /// makes an animal feel like it has a history.
        /// </summary>
        public double FearOfPlayers;

        /// <summary>Trust in its own pack. Grows by hunting together.</summary>
        public double PackTrust;

        /// <summary>
        /// How much THIS animal has come to tolerate players, 0 to 1.
        ///
        /// Learned, like everything else here, and it dies with the animal.
        /// It starts at the genome's Tameness, exactly as Boldness starts
        /// at BornBold: what inherits is the starting disposition and the
        /// capacity to change, never the experience itself.
        ///
        /// Separate from FearOfPlayers on purpose, and the pair is the
        /// whole of what taming is. Fear is what a player DID to it;
        /// affinity is what a player is WORTH to it. An animal can be
        /// wary of people and still come for food - that is most of what
        /// early domestication actually looked like - and an animal with
        /// no fear and no affinity is not tame, it is merely indifferent.
        /// </summary>
        public double Affinity;

        /// <summary>
        /// How much it has learned to prefer hunting over scavenging. Shifts
        /// toward whatever actually fed it.
        /// </summary>
        public double HuntPreference;

        /// <summary>Experiences recorded. Used to report, and to age.</summary>
        public int Lessons;

        private readonly double _plasticity;

        readonly double _tameness;

        public Personality(Genome g)
        {
            double bold = g != null ? g.Get("BornBold") : 0.5;
            _plasticity = g != null ? g.Get("Plasticity") : 0.3;

            Boldness = bold;
            FearOfPlayers = 1.0 - bold;   // a bold animal starts incautious
            PackTrust = g != null ? g.Get("Sociability") : 0.4;
            HuntPreference = 0.5;
            // The Baldwin structure again: what inherits is where the
            // animal STARTS, not what it learned. A cub born to a tame
            // lineage begins part-way along the road its parents walked,
            // which is exactly why domestication accelerates.
            _tameness = g != null ? g.Get("Tameness") : 0.0;
            Affinity = _tameness;
        }

        /// <summary>
        /// A trait revised in one go, WITHOUT the animal's plasticity.
        ///
        /// Learning is gradual and an incurious animal learns slowly; that
        /// is what Learn is for and what _plasticity scales. Trauma is not
        /// learning. One-trial aversive conditioning is the best-attested
        /// asymmetry in animal behaviour - a creature that needed repeated
        /// exposure to decide a predator was dangerous would not be here -
        /// and routing it through the gradual path made being shot cost a
        /// tamed wolf a quarter of its affinity instead of nearly all.
        /// </summary>
        private void Collapse(ref double trait, double target, double fraction)
        {
            if (fraction <= 0.0) return;
            if (fraction > 1.0) fraction = 1.0;
            trait += (target - trait) * fraction;
            if (trait < 0.0) trait = 0.0;
            if (trait > 1.0) trait = 1.0;
        }

        /// <summary>
        /// The most this animal could ever come to tolerate a player,
        /// however long it is fed for.
        ///
        /// A wild wolf can be got used to a person - that is the low end,
        /// and it is real. It cannot be domesticated inside its own life,
        /// and that is the whole reason tameness is a gene.
        /// </summary>
        public double Ceiling()
        {
            double c = WildCeiling + (1.0 - WildCeiling) * _tameness;
            return c > 1.0 ? 1.0 : c;
        }

        /// <summary>
        /// How far a wolf with no tameness in it at all can be brought.
        /// Enough to stop fleeing and come for food; nowhere near enough to
        /// be handled.
        /// </summary>
        public const double WildCeiling = 0.38;

        /// <summary>
        /// Move a trait toward what just happened, by this animal's own
        /// learning rate.
        ///
        /// Exponential, not additive: each lesson closes some fraction of
        /// the gap to the target, so a trait approaches but never overshoots
        /// and no number of lessons can drive it out of 0..1. An additive
        /// rule would need clamping, and a clamped trait stops responding
        /// at the ends - which reads in game as an animal that cannot be
        /// taught anything once it is frightened.
        /// </summary>
        private void Learn(ref double trait, double target, double weight)
        {
            double rate = _plasticity * weight;
            if (rate <= 0.0) return;
            if (rate > 1.0) rate = 1.0;
            trait += (target - trait) * rate;
            if (trait < 0.0) trait = 0.0;
            if (trait > 1.0) trait = 1.0;
        }

        /// <summary>It was hurt by a player and lived.</summary>
        public void Hurt(double severity)
        {
            if (severity < 0.0) severity = 0.0;
            if (severity > 1.0) severity = 1.0;
            Learn(ref FearOfPlayers, 1.0, 0.5 + 0.5 * severity);
            Learn(ref Boldness, 0.0, 0.3 * severity);
            // Everything a player built is spent at once. Trust is cheap to
            // lose and expensive to earn, which is true of animals and is
            // also the only thing stopping a player taming a pack, shooting
            // one for its meat, and keeping the pack.
            Collapse(ref Affinity, 0.0, 0.7 + 0.3 * severity);
            Lessons++;
        }

        /// <summary>
        /// A player fed it, and nothing bad happened.
        ///
        /// The single most effective thing a person can do to a wild canid,
        /// and the one lever this gives a player. Affinity rises, fear
        /// falls - but fear falls more slowly than affinity rises, because
        /// an animal that has been shot does not forget it for a sausage.
        /// </summary>
        public void FedByPlayer(double generosity)
        {
            if (generosity < 0.0) generosity = 0.0;
            if (generosity > 1.0) generosity = 1.0;
            // TOWARD THE CEILING THE GENOME ALLOWS, not toward 1.
            //
            // No amount of feeding makes a wild-born wolf a dog. Learning
            // realises what the genome permits and cannot exceed it, which
            // is the Baldwin structure applied properly rather than only
            // described - and it is what makes taming a thing done to a
            // LINEAGE instead of to an animal.
            //
            // Without this the model let four meals carry a wild-gened
            // animal to the top of the scale, every animal converged, and
            // the farm-fox curve came out as a step instead of the
            // thirty-generation approach that was actually measured.
            Learn(ref Affinity, Ceiling(), 0.35 * generosity);
            Learn(ref FearOfPlayers, 0.0, 0.15 * generosity);
            Learn(ref Boldness, 1.0, 0.10 * generosity);
            Lessons++;
        }

        /// <summary>
        /// Time passing with no contact at all.
        ///
        /// Affinity decays and fear does not. That asymmetry is deliberate
        /// and it is most of the balance: a player who tames a pack and
        /// walks away has to do it again, while a player who shoots one is
        /// remembered for the rest of that animal's life. Taming is a
        /// relationship and it has to be kept up; harm is a fact and it
        /// does not need to be.
        /// </summary>
        public void Forget(double dtSeconds, double halfLifeSeconds)
        {
            if (dtSeconds <= 0.0 || halfLifeSeconds <= 0.0) return;
            Affinity *= Math.Pow(0.5, dtSeconds / halfLifeSeconds);
            if (Affinity < 1e-6) Affinity = 0.0;
        }

        /// <summary>It got a kill, or ate from one.</summary>
        public void Fed(bool byHunting, bool withPack)
        {
            Learn(ref HuntPreference, byHunting ? 1.0 : 0.0, 0.4);
            Learn(ref Boldness, 1.0, 0.25);
            if (withPack) Learn(ref PackTrust, 1.0, 0.5);
            Lessons++;
        }

        /// <summary>It went hungry.</summary>
        public void Starved()
        {
            // Hunger makes an animal bolder, not warier. A starving wolf
            // takes the risk it refused yesterday, which is why a hungry
            // pack is the dangerous one.
            Learn(ref Boldness, 1.0, 0.45);
            Learn(ref FearOfPlayers, 0.0, 0.2);
            Lessons++;
        }

        /// <summary>A packmate died beside it.</summary>
        public void SawPackmateDie(bool toPlayer)
        {
            if (toPlayer)
            {
                Learn(ref FearOfPlayers, 1.0, 0.35);
                // The pack saw it. Not as costly as being shot yourself,
                // but a player cannot cull a pack and tame the survivors.
                Collapse(ref Affinity, 0.0, 0.45);
            }
            Learn(ref PackTrust, 0.0, 0.15);
            Lessons++;
        }

        /// <summary>
        /// How willing this animal is, right now, to go at a player.
        /// This is what a behaviour tree would read.
        /// </summary>
        public double Nerve()
        {
            double n = Boldness * (1.0 - 0.7 * FearOfPlayers);
            return n < 0.0 ? 0.0 : (n > 1.0 ? 1.0 : n);
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append("bold ").Append(Boldness.ToString("F2"));
            sb.Append(", fear ").Append(FearOfPlayers.ToString("F2"));
            sb.Append(", trust ").Append(PackTrust.ToString("F2"));
            sb.Append(", hunts ").Append(HuntPreference.ToString("F2"));
            sb.Append(", affinity ").Append(Affinity.ToString("F2"));
            sb.Append(", nerve ").Append(Nerve().ToString("F2"));
            sb.Append(" (").Append(Lessons).Append(" lessons)");
            return sb.ToString();
        }
    }
}
