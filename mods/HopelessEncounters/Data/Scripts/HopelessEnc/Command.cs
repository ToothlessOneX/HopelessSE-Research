using System;
using System.Collections.Generic;
using System.Globalization;
using VRageMath;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Command - the flagship, how far your orders reach, and the plot.
    //
    //  PURE. Range arithmetic, squadrons, and the geometry of the tactical
    //  display; GameBridge reads the antenna and draws the sprites.
    //
    //  WHY COMMAND HAS A RANGE AT ALL.
    //
    //  Without one, "order a ship" is a menu that works everywhere, and a
    //  fleet is a spreadsheet. The moment it has a range, the range is a
    //  BLOCK - an antenna somebody built, powered and put on a ship that
    //  can be shot at - and commanding a fleet becomes something you
    //  engineer rather than something you select.
    //
    //  That is also the honest version of the command ship. There is no
    //  ansible in Space Engineers, but there is a radio antenna with a real
    //  Radius, and a laser antenna that reaches one target at any distance
    //  and has to be aimed and kept connected. Those are the two tiers, and
    //  the game shipped them; this file only decides what they mean.
    //
    //  THREE TIERS, AND WHY THE FIRST ONE EXISTS.
    //
    //    Direct    a few hundred metres, from the player themselves.
    //    Flagship  the broadcast radius of the best working antenna on a
    //              grid you own that carries a console.
    //    Laser     unlimited, to one target, while the link holds.
    //
    //  The personal tier is there so the feature is not gated behind
    //  building a flagship. Somebody who has just chartered their first
    //  escort can tell it where to go while standing next to it. The
    //  flagship EXTENDS your reach; it is not a licence to have any.
    //
    //  OUT OF RANGE DOES NOT DROP THE ORDER. It refuses a NEW one. A ship
    //  told to hold a position ten kilometres away keeps holding it - it
    //  was told, and it has no reason to forget. Dropping command at the
    //  edge of the envelope would make every long-range order a countdown
    //  to the fleet wandering home, which is not a stake, it is a chore.
    // ==================================================================

    /// <summary>How an order is reaching a ship, if it is.</summary>
    public enum LinkState
    {
        /// <summary>Nothing reaches it. It keeps its last order.</summary>
        None = 0,

        /// <summary>Close enough to shout. No flagship needed.</summary>
        Direct = 1,

        /// <summary>Inside a flagship's broadcast radius.</summary>
        Flagship = 2,

        /// <summary>On the end of a laser link: any distance, one target.</summary>
        Laser = 3
    }

    /// <summary>What the command layer can see about a flagship. Filled by
    /// the bridge from real blocks.</summary>
    public struct FlagshipState
    {
        /// <summary>The grid, or 0 when this player has none.</summary>
        public long GridEntityId;

        public string Label;
        public Vector3D Position;

        /// <summary>Best working broadcast radius on it, in metres. Zero
        /// when the antenna is off, unpowered or shot off.</summary>
        public double AntennaMetres;

        /// <summary>True when a laser antenna aboard is connected.</summary>
        public bool LaserUp;

        /// <summary>What the laser is pointed at, when it is up.</summary>
        public long LaserTarget;

        /// <summary>False when the grid is gone. A flagship that has been
        /// destroyed is not a flagship with zero range - it is not there,
        /// and the readout should say so.</summary>
        public bool Present;
    }

    /// <summary>The answer for one ship.</summary>
    public struct CommandLink
    {
        public LinkState State;

        /// <summary>Metres to whatever is carrying the order.</summary>
        public double Distance;

        /// <summary>The reach that applied. Infinite on a laser link.</summary>
        public double Limit;

        /// <summary>Plain words for the console and the refusal.</summary>
        public string Why;

        public bool Reaches { get { return State != LinkState.None; } }
    }

    /// <summary>A named group of ships, ordered together.</summary>
    public class Squadron
    {
        public string Name = "";
        public long Owner;

        /// <summary>Grid ids. Members that stop existing are dropped by the
        /// keeper rather than leaving holes in the list.</summary>
        public List<long> Members = new List<long>();
    }

    public class CommandSettings
    {
        /// <summary>How far a player can order a ship with no flagship at
        /// all. Deliberately short - it is shouting range, not command.</summary>
        public double DirectMetres = 500.0;

        /// <summary>Ceiling on what an antenna is allowed to grant, so a
        /// server can bound fleet reach without banning big antennas.</summary>
        public double MaxFlagshipMetres = 50000.0;

        /// <summary>Whether a connected laser antenna gives unlimited reach
        /// to its target.</summary>
        public bool AllowLaserLink = true;

        /// <summary>Most ships in one squadron.</summary>
        public int MaxSquadronSize = 12;

        /// <summary>Most squadrons one player may name.</summary>
        public int MaxSquadrons = 6;
    }

    // ---- the tactical plot -------------------------------------------

    /// <summary>What a glyph on the plot is, so the drawing side can pick a
    /// shape and colour without knowing anything about fleets.</summary>
    public enum PlotKind
    {
        Ship = 0,
        Destination = 1,
        Flagship = 2,
        Player = 3,

        /// <summary>In the envelope on the map, but out of command range -
        /// drawn hollow, because "I can see it and cannot talk to it" is the
        /// single most useful thing this display says.</summary>
        Unreachable = 4
    }

    /// <summary>One thing to draw, in PIXELS on the surface.</summary>
    public struct PlotMark
    {
        public PlotKind Kind;
        public Vector2 At;
        public string Label;

        /// <summary>Metres from the plot centre, for the label.</summary>
        public double Range;

        /// <summary>True when it was outside the view and has been pinned to
        /// the edge instead of dropped. A ship you cannot see is exactly the
        /// ship you want to know the bearing of.</summary>
        public bool Edge;

        /// <summary>Where to draw a line to, for a destination. Only set on
        /// Destination marks.</summary>
        public Vector2 From;
    }

    public static class Command
    {
        /// <summary>
        /// Can this player order this ship right now, and how.
        ///
        /// Tried best-first: a laser link beats a flagship beats standing
        /// next to it, because the answer the player wants is the strongest
        /// reason it works rather than the first one checked.
        /// </summary>
        public static CommandLink Reach(CommandSettings cfg, FlagshipState flag,
                                        Vector3D playerAt, bool playerKnown,
                                        Vector3D shipAt, long shipGridId)
        {
            var link = new CommandLink();
            link.State = LinkState.None;
            link.Limit = 0.0;
            link.Distance = 0.0;
            link.Why = "no link";

            if (cfg == null) return link;

            if (cfg.AllowLaserLink && flag.Present && flag.LaserUp &&
                flag.LaserTarget != 0L && flag.LaserTarget == shipGridId)
            {
                link.State = LinkState.Laser;
                link.Distance = Vector3D.Distance(flag.Position, shipAt);
                link.Limit = double.PositiveInfinity;
                link.Why = "laser link";
                return link;
            }

            if (flag.Present && flag.AntennaMetres > 0.0)
            {
                double reach = flag.AntennaMetres;
                if (reach > cfg.MaxFlagshipMetres) reach = cfg.MaxFlagshipMetres;

                double d = Vector3D.Distance(flag.Position, shipAt);
                if (d <= reach)
                {
                    link.State = LinkState.Flagship;
                    link.Distance = d;
                    link.Limit = reach;
                    link.Why = string.IsNullOrEmpty(flag.Label) ? "flagship" : flag.Label;
                    return link;
                }
            }

            if (playerKnown)
            {
                double d = Vector3D.Distance(playerAt, shipAt);
                if (d <= cfg.DirectMetres)
                {
                    link.State = LinkState.Direct;
                    link.Distance = d;
                    link.Limit = cfg.DirectMetres;
                    link.Why = "in voice range";
                    return link;
                }
                link.Distance = d;
            }

            link.Why = WhyNot(cfg, flag);
            return link;
        }

        /// <summary>
        /// Why an order cannot get there, in words that say what to DO about
        /// it. "Out of range" tells somebody nothing; "your flagship has no
        /// working antenna" tells them to go and fix one.
        /// </summary>
        private static string WhyNot(CommandSettings cfg, FlagshipState flag)
        {
            if (!flag.Present)
                return "too far, and you have no flagship. Stand within " +
                       Metres(cfg.DirectMetres) + ", or build one with an antenna.";

            if (flag.AntennaMetres <= 0.0)
                return "your flagship has no working antenna - check power and that "
                     + "broadcasting is on.";

            return "outside your flagship's " + Metres(flag.AntennaMetres) + " broadcast.";
        }

        public static string Metres(double m)
        {
            if (double.IsPositiveInfinity(m)) return "unlimited";
            if (m >= 1000.0) return (m / 1000.0).ToString("F1", CultureInfo.InvariantCulture) + "km";
            return m.ToString("F0", CultureInfo.InvariantCulture) + "m";
        }

        public static string LinkName(LinkState s)
        {
            switch (s)
            {
                case LinkState.Direct: return "voice";
                case LinkState.Flagship: return "relay";
                case LinkState.Laser: return "laser";
            }
            return "no link";
        }

        // ---- squadrons ------------------------------------------------

        public static Squadron FindSquadron(List<Squadron> all, long owner, string name)
        {
            if (all == null || string.IsNullOrEmpty(name)) return null;
            for (int i = 0; i < all.Count; i++)
            {
                var s = all[i];
                if (s == null || s.Owner != owner) continue;
                if (string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) return s;
            }
            return null;
        }

        public static int CountSquadrons(List<Squadron> all, long owner)
        {
            int n = 0;
            if (all == null) return 0;
            for (int i = 0; i < all.Count; i++)
                if (all[i] != null && all[i].Owner == owner) n++;
            return n;
        }

        /// <summary>
        /// Put a ship in a squadron, making the squadron if it is new.
        ///
        /// A ship belongs to at most ONE squadron, and joining a second
        /// removes it from the first. Two squadrons sharing a ship means an
        /// order to each sends it two places, and the one that arrives
        /// second wins - which is the same bug as two commanders on one
        /// keeper, in a smaller costume.
        /// </summary>
        public static bool Enlist(CommandSettings cfg, List<Squadron> all, long owner,
                                  string name, long gridId, out string error)
        {
            error = "";
            if (cfg == null || all == null) { error = "no squadron list"; return false; }
            if (string.IsNullOrEmpty(name)) { error = "name the squadron"; return false; }
            if (gridId == 0L) { error = "no ship given"; return false; }

            var squad = FindSquadron(all, owner, name);
            if (squad == null)
            {
                if (CountSquadrons(all, owner) >= cfg.MaxSquadrons)
                {
                    error = "you already have " +
                            cfg.MaxSquadrons.ToString(CultureInfo.InvariantCulture) +
                            " squadrons, which is the limit";
                    return false;
                }
                squad = new Squadron { Name = name, Owner = owner };
                all.Add(squad);
            }

            if (squad.Members.Contains(gridId))
            {
                error = "already in " + squad.Name;
                return false;
            }
            if (squad.Members.Count >= cfg.MaxSquadronSize)
            {
                error = squad.Name + " is full at " +
                        cfg.MaxSquadronSize.ToString(CultureInfo.InvariantCulture);
                return false;
            }

            Discharge(all, owner, gridId);
            squad.Members.Add(gridId);
            return true;
        }

        /// <summary>Take a ship out of whatever squadron it is in. Returns the
        /// squadron it left, or null.</summary>
        public static Squadron Discharge(List<Squadron> all, long owner, long gridId)
        {
            if (all == null) return null;
            for (int i = 0; i < all.Count; i++)
            {
                var s = all[i];
                if (s == null || s.Owner != owner) continue;
                if (s.Members.Remove(gridId)) return s;
            }
            return null;
        }

        /// <summary>Drop empty squadrons and members that no longer exist.
        /// The caller says which ids are still real.</summary>
        public static int Prune(List<Squadron> all, List<long> live)
        {
            if (all == null) return 0;
            int dropped = 0;

            for (int i = all.Count - 1; i >= 0; i--)
            {
                var s = all[i];
                if (s == null) { all.RemoveAt(i); dropped++; continue; }

                if (live != null)
                    for (int m = s.Members.Count - 1; m >= 0; m--)
                        if (!live.Contains(s.Members[m])) { s.Members.RemoveAt(m); dropped++; }

                if (s.Members.Count == 0) { all.RemoveAt(i); }
            }
            return dropped;
        }

        /// <summary>
        /// Turn what a player typed into a list of ships: an entity id, or a
        /// squadron name. One entry point, so "/hope order alpha move X" and
        /// "/hope order 1471 move X" are the same command.
        /// </summary>
        public static List<long> Targets(List<Squadron> all, long owner, string word)
        {
            var found = new List<long>();
            if (string.IsNullOrEmpty(word)) return found;

            long id;
            if (long.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out id)
                && id != 0L)
            {
                found.Add(id);
                return found;
            }

            var squad = FindSquadron(all, owner, word);
            if (squad != null) found.AddRange(squad.Members);
            return found;
        }

        // ---- the plot -------------------------------------------------

        /// <summary>
        /// Project a world position onto a top-down plan view.
        ///
        /// TOP-DOWN RELATIVE TO WHAT, is the question that matters. In space
        /// there is no up, and on a planet the only up anybody means is away
        /// from the ground. So the caller passes the up it wants - gravity
        /// where there is some, the flagship's own up where there is not -
        /// and everything is flattened onto the plane across it. A plot that
        /// used world axes would tilt as you flew round a planet, which is
        /// worse than useless: it would be confidently wrong.
        /// </summary>
        public static bool Project(Vector3D centre, Vector3D up, Vector3D forward,
                                   Vector3D world, double metresPerPixel,
                                   Vector2 surface, out Vector2 at, out bool edge)
        {
            at = surface * 0.5f;
            edge = false;

            if (metresPerPixel <= 0.0) return false;
            if (up.LengthSquared() < 1e-9 || forward.LengthSquared() < 1e-9) return false;

            up = Vector3D.Normalize(up);

            // Forward, with any component along up taken out, so the plot's
            // "north" lies in the plane it is drawn on.
            Vector3D fwd = forward - up * Vector3D.Dot(forward, up);
            if (fwd.LengthSquared() < 1e-9)
            {
                // Looking straight up or down: any heading in the plane will
                // do, and picking one beats returning nothing.
                fwd = Math.Abs(up.Z) < 0.9 ? Vector3D.Forward : Vector3D.Right;
                fwd = fwd - up * Vector3D.Dot(fwd, up);
                if (fwd.LengthSquared() < 1e-9) return false;
            }
            fwd = Vector3D.Normalize(fwd);
            Vector3D right = Vector3D.Normalize(Vector3D.Cross(up, fwd));

            Vector3D rel = world - centre;
            double x = Vector3D.Dot(rel, right);
            double y = Vector3D.Dot(rel, fwd);

            // Screen y grows downward, and north should be up.
            float px = (float)(surface.X * 0.5 + x / metresPerPixel);
            float py = (float)(surface.Y * 0.5 - y / metresPerPixel);

            float margin = 8f;
            if (px < margin || px > surface.X - margin ||
                py < margin || py > surface.Y - margin)
            {
                edge = true;
                px = Clamp(px, margin, surface.X - margin);
                py = Clamp(py, margin, surface.Y - margin);
            }

            at = new Vector2(px, py);
            return true;
        }

        private static float Clamp(float v, float lo, float hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }

        /// <summary>
        /// Metres per pixel for a plot that should just contain the furthest
        /// thing on it.
        ///
        /// Snapped to a round number, because a scale bar reading "1,847 m"
        /// is a scale bar nobody can use, and because a plot whose zoom
        /// drifts every tick is a plot that never looks still.
        /// </summary>
        public static double ScaleFor(double furthestMetres, Vector2 surface)
        {
            float half = Math.Min(surface.X, surface.Y) * 0.5f;
            if (half < 1f) half = 1f;
            if (furthestMetres < 1.0) furthestMetres = 1.0;

            double raw = furthestMetres * 1.15 / half;

            // 1, 2, 5, 10, 20, 50 ... per pixel.
            double magnitude = Math.Pow(10.0, Math.Floor(Math.Log10(raw)));
            double n = raw / magnitude;
            double snapped = n <= 1.0 ? 1.0 : n <= 2.0 ? 2.0 : n <= 5.0 ? 5.0 : 10.0;
            return snapped * magnitude;
        }

        /// <summary>The rings to draw, in metres: a round scale the eye can
        /// count, plus the command envelope wherever it falls.</summary>
        public static List<double> Rings(double scaleMetresPerPixel, Vector2 surface,
                                         double envelopeMetres)
        {
            var rings = new List<double>();
            float half = Math.Min(surface.X, surface.Y) * 0.5f;
            double span = half * scaleMetresPerPixel;
            if (span <= 0.0) return rings;

            double step = ScaleFor(span, new Vector2(2f, 2f));
            if (step <= 0.0) return rings;

            for (double r = step; r <= span; r += step)
            {
                rings.Add(r);
                if (rings.Count >= 6) break;
            }

            if (envelopeMetres > 0.0 && !double.IsPositiveInfinity(envelopeMetres) &&
                envelopeMetres <= span)
                rings.Add(envelopeMetres);

            return rings;
        }
    }
}
