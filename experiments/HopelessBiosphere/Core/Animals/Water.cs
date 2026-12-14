using System;
using System.Collections.Generic;
using System.Text;

namespace HopelessBiosphere.Animals
{
    /// <summary>
    /// Water, as the animals can actually use it.
    ///
    /// THE OWNER'S PROBLEM, IN HIS WORDS: "We are creating water in other
    /// plugins and that would close the drinking part of the loop, but the
    /// wolves need to be able to find and interact with the water. It isnt
    /// currently visible to their ai as water in space engineers one is my
    /// creation and didnt exist at the time the model was created."
    ///
    /// MEASURED FROM HOPELESS HYDRO 0.12.2's OWN SOURCE, not from its notes:
    ///   - HydroSession.WaterAt(Vector3D p) returns a Sample carrying Hit,
    ///     Depth (how far the point is BELOW that column's surface, negative
    ///     above it), Up, SurfaceRadius, Centre and Current.
    ///   - It misses where the ground under the column has not been read
    ///     (Basin.Known) or the column holds less than SurfaceMesh.DrawMin,
    ///     which is 0.02 m. Basin.DryTicks draws anything under about 2 mm
    ///     as dry.
    ///   - Water lives on a Region: an N x N grid of columns at spacing Dx,
    ///     depth held as integer ticks of 2^-30 m.
    ///
    /// TWO THINGS FOLLOW, AND THEY SHAPE THIS WHOLE FILE.
    ///
    /// 1. WaterAt is `internal static`. A sibling plugin cannot call it. The
    ///    contract below is what Hydro would have to expose, and until it
    ///    does, this map is filled by whatever can see the basin.
    ///
    /// 2. WaterAt answers "is THIS POINT wet". An animal's question is
    ///    "where is the nearest water", which is a search over the basin,
    ///    not a lookup. Asking it per animal per tick would cost more than
    ///    the rest of the simulation put together, and the simulation has to
    ///    run with no player present and very possibly no Region loaded at
    ///    all. So HopelessWolves never queries Hydro per animal. It keeps a
    ///    small map of drinking places, refreshed occasionally by whoever
    ///    can see the water, and saved with the planet.
    /// </summary>
    public struct Waterhole
    {
        /// <summary>World metres.</summary>
        public double X, Y, Z;

        /// <summary>How far from the centre this water reaches, in metres.</summary>
        public double RadiusMetres;

        /// <summary>
        /// False for water that can dry up - a rain pool, a seasonal
        /// stream. Animals use it, but range cannot be planned on it.
        /// </summary>
        public bool Permanent;

        /// <summary>Game seconds when something last confirmed this water.</summary>
        public double SeenAt;

        public double DistanceTo(double x, double y, double z)
        {
            double dx = x - X, dy = y - Y, dz = z - Z;
            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz) - RadiusMetres;
            return d < 0.0 ? 0.0 : d;
        }
    }

    /// <summary>
    /// The drinking places inside the simulated range.
    ///
    /// WHY THERE IS NO THIRST METER, AND WHY ADDING ONE WOULD BE WRONG.
    ///
    /// Work it out on the clock this project already fixed. A species-year
    /// is 360 game seconds, so one game second is about 1.014 real days.
    /// The simulation steps in 5 to 40 game seconds - between five and
    /// forty DAYS at a time. A wolf's feeding cycle of 40 seconds is about
    /// forty days, which is why the food model counts nine feeds a year
    /// rather than meals.
    ///
    /// Drinking is daily. One real day is 0.986 game seconds - finer than
    /// the smallest step the simulation ever takes. An animal would fill and
    /// empty a thirst meter several times inside a single step, every step,
    /// for ever. Such a meter cannot distinguish anything: it is either
    /// always satisfied or always fatal, and which one it is depends on
    /// nothing but where the constant was set.
    ///
    /// At this time scale water is not an appetite. It is a property of
    /// GROUND. The question that survives the step size is not "is this
    /// animal thirsty" but "does this ground have water an animal can
    /// live by", and that question has a measured answer:
    ///
    ///   White-tailed deer management puts at least one permanent water
    ///   source per square mile, spaced so that no deer is more than about
    ///   half a mile - 800 m - from water, and notes that dry ridges
    ///   without water are avoided. Most of a deer's water comes from its
    ///   food, which is 50 to 90 percent water; free water supplements it.
    ///   A deer needs roughly 1.4 L a day in winter and 2.8 in summer per
    ///   100 lb, and a wolf-sized canid 50 to 80 mL per kg per day, most of
    ///   which arrives inside its prey - muscle is about three quarters
    ///   water.
    ///
    /// So water enters the simulation exactly where the measurements put
    /// it: as the share of a range that animals can actually use. Dry
    /// ground carries fewer deer, and fewer deer carry fewer wolves through
    /// Fuller's regression, with no new meter anywhere.
    ///
    /// The BEHAVIOUR - walking to the water, drinking, the animation the
    /// owner asked for - is driven by this map on the plugin side, where
    /// the clock is the game's own and a drink takes seconds. That is a
    /// different clock from this one, and keeping them apart is the point.
    /// </summary>
    public sealed class WaterMap
    {
        public readonly List<Waterhole> Holes = new List<Waterhole>();

        /// <summary>
        /// Game seconds when the map was last rebuilt from the real water.
        /// A map nothing has refreshed is still used - the alternative is a
        /// planet that forgets its rivers the moment the player leaves.
        /// </summary>
        public double RefreshedAt = double.NegativeInfinity;

        public int Count { get { return Holes.Count; } }

        public void Add(double x, double y, double z, double radiusMetres,
                        bool permanent, double seenAt)
        {
            if (radiusMetres < 0.0) radiusMetres = 0.0;
            Holes.Add(new Waterhole
            {
                X = x, Y = y, Z = z,
                RadiusMetres = radiusMetres,
                Permanent = permanent,
                SeenAt = seenAt
            });
        }

        public void Clear() { Holes.Clear(); }

        /// <summary>
        /// Metres to the nearest water, or positive infinity if there is
        /// none. Permanent-only when asked, because a range cannot be
        /// planned on a puddle.
        /// </summary>
        public double NearestMetres(double x, double y, double z, bool permanentOnly)
        {
            double best = double.PositiveInfinity;
            for (int i = 0; i < Holes.Count; i++)
            {
                if (permanentOnly && !Holes[i].Permanent) continue;
                double d = Holes[i].DistanceTo(x, y, z);
                if (d < best) best = d;
            }
            return best;
        }

        /// <summary>
        /// The share of a range of this area that lies within reach of
        /// water, 0 to 1.
        ///
        /// Each drinking place serves a disc of its own radius plus the
        /// reach. APPROXIMATE AND KNOWINGLY SO: overlapping discs are
        /// counted twice and the result is capped at 1, so a range with
        /// several waterholes close together reads as better served than it
        /// is. The error is on the generous side and bounded by the cap,
        /// and the alternative - real coverage geometry - needs the shape
        /// of the range, which the simulation does not carry.
        /// </summary>
        public double ServedShare(double rangeKm2, double reachMetres, bool permanentOnly)
        {
            if (rangeKm2 <= 0.0) return 0.0;
            if (reachMetres < 0.0) reachMetres = 0.0;

            double served = 0.0;
            for (int i = 0; i < Holes.Count; i++)
            {
                if (permanentOnly && !Holes[i].Permanent) continue;
                double r = (Holes[i].RadiusMetres + reachMetres) / 1000.0;   // km
                served += Math.PI * r * r;
            }
            double share = served / rangeKm2;
            if (share < 0.0) share = 0.0;
            return share > 1.0 ? 1.0 : share;
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            int permanent = 0;
            for (int i = 0; i < Holes.Count; i++) if (Holes[i].Permanent) permanent++;
            sb.Append(Holes.Count).Append(" drinking place(s), ");
            sb.Append(permanent).Append(" permanent");
            return sb.ToString();
        }

        /// <summary>
        /// Save the map with the planet, so a world loaded with no water
        /// region built yet still knows where its rivers are. Plain text on
        /// purpose, like the ledger: a human can read it and see whether the
        /// planet's water is what they think it is.
        /// </summary>
        public string Serialise()
        {
            var sb = new StringBuilder();
            sb.Append("HopelessWolves water 1\n");
            sb.Append(RefreshedAt.ToString("R")).Append('\n');
            for (int i = 0; i < Holes.Count; i++)
            {
                var h = Holes[i];
                sb.Append(h.X.ToString("R")).Append(' ')
                  .Append(h.Y.ToString("R")).Append(' ')
                  .Append(h.Z.ToString("R")).Append(' ')
                  .Append(h.RadiusMetres.ToString("R")).Append(' ')
                  .Append(h.Permanent ? '1' : '0').Append(' ')
                  .Append(h.SeenAt.ToString("R")).Append('\n');
            }
            return sb.ToString();
        }

        public static WaterMap Parse(string text)
        {
            var map = new WaterMap();
            if (string.IsNullOrEmpty(text)) return map;
            var lines = text.Split('\n');
            if (lines.Length < 2 || !lines[0].StartsWith("HopelessWolves water")) return map;
            double refreshed;
            if (double.TryParse(lines[1], System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out refreshed))
                map.RefreshedAt = refreshed;

            for (int i = 2; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0) continue;
                var f = line.Split(' ');
                if (f.Length < 6) continue;
                double x, y, z, r, seen;
                if (!Num(f[0], out x) || !Num(f[1], out y) || !Num(f[2], out z)
                    || !Num(f[3], out r) || !Num(f[5], out seen)) continue;
                map.Add(x, y, z, r, f[4] == "1", seen);
            }
            return map;
        }

        static bool Num(string s, out double v)
        {
            return double.TryParse(s, System.Globalization.NumberStyles.Float,
                                   System.Globalization.CultureInfo.InvariantCulture, out v);
        }
    }

    /// <summary>
    /// What Hopeless Hydro has to hand over, and nothing more.
    ///
    /// Written as an interface with no game types in it so the simulation
    /// stays buildable and testable with no game assemblies, which is the
    /// whole reason the dynamics could be proved before any plugin existed.
    /// The plugin implements this over HydroSession and Region; the tests
    /// implement it over a few numbers.
    ///
    /// THE CONTRACT, in one sentence: give me the drinking places inside
    /// this range, occasionally, and I will never ask you anything per
    /// animal.
    /// </summary>
    public interface IWaterWorld
    {
        /// <summary>
        /// Fill the map with the water inside a sphere about a point.
        /// Return false if the water cannot be seen right now - the region
        /// is not built, the ground is unread - in which case the previous
        /// map is kept rather than cleared. A planet does not lose its
        /// rivers because nobody was looking.
        /// </summary>
        bool Survey(double x, double y, double z, double radiusMetres,
                    double now, WaterMap into);
    }
}
