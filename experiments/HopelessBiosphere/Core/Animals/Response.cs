// Response (v0.59.0, 2026-11-04): HOW A WILD ANIMAL ANSWERS A PLAYER, from field measurements (research/predator_behaviour.md).
// Owner, 2026-11-04: "Predators also need appropriate responses to players like prey have. Wolves in the base game attack, but we could
// do better than that by using their real behaviour and doing the same for every other animal we create."
// Pure C#, no game types: Game/Crowd.cs gives it the distance to the player and how easy the player is to notice; it returns a state.
// Checks: Tests/ResponseCheck.cs.
//
// States: Unaware (wander) -> Alert (stop, face the player) -> Flee (run straight away) -> Resettle (wander, wary) -> Unaware.
// Coyote only: LeaveLooking (walk away, stop and look back). A hit from the player puts any animal in Flee at once (GAME CHOICE).
// v0.60.0 tameness (wolves, from the simulation: WildPacks / Taming): the distances are multiplied by the pack's DistanceFactor
// (1 - affinity), and a pack that Tolerates the player comes in to look (Approach): it walks toward the player and stands at
// StandM (10-30 m, drawn per group: GAME CHOICE inside the 30 m that defines a bold wolf, Linnell et al. 2021 / LWW25). A hit ends it.
// What this does NOT do yet: den defence, attack (research rule 8: only bold wolves after 3+ approaches; needs an attacking body).
using System;

namespace HopelessBiosphere.Animals
{
    public enum Mood { Unaware, Alert, Flee, LeaveLooking, Resettle, Approach }

    /// <summary>One species' measured response numbers. Distances in m, times in s.</summary>
    public sealed class ResponseRules
    {
        public string Name;
        // alert distance = AlertFirst (first meeting) or AlertLater, + the animal's own spread, - AlertDetectCut x (1 - detect); >= AlertMin
        public double AlertFirst, AlertLater, AlertDetectCut, AlertMin, Spread;
        // flight (tolerance) distance = Tol - TolDetectCut x (1 - detect); >= TolMin. Tol < 0: the deer's temperature rule (caller gives it)
        public double Tol, TolDetectCut, TolMin;
        // after flight: run until FleeM (lognormal median, sigma) metres, then wary until ResettleS (median, sigma) since the flight began
        public double FleeMedianM, FleeSigma, ResettleMedianS, ResettleSigma;
        // coyote: chance an alerted animal runs at once (else it leaves looking back); and the distance where a looking-back one runs
        public double RunAtOnce = 1, LookBackRunM;
        public double CalmFactor = 1.2;   // Alert -> Unaware when beyond alert distance x this (GAME CHOICE hysteresis)

        /// <summary>Grey wolf. Wam et al. 2014 (Scandinavia, GPS-collared, 169 approaches on foot): alert at 293 m mean, 324 m at the
        /// first approach and 264 m later; flight (tolerance) at 248 m; lowest detectability cuts alert by 200-400 m and tolerance by
        /// 200-250 m (we use the middles, 300 and 225). Karlsson et al. 2007: FID 17-310 m, so the floor 17 m; the spread SD 60 m is a
        /// GAME CHOICE inside that range. After flight the wolf settles a median 351 m away (IQR 201-573) after 8 min (6-15) (Wam14).
        /// A wolf runs straight away, with no bark and no stop to look (Wam14). Alert floor 30 m: GAME CHOICE.</summary>
        public static readonly ResponseRules Wolf = new ResponseRules
        {
            Name = "Wolf", AlertFirst = 324, AlertLater = 264, AlertDetectCut = 300, AlertMin = 30, Spread = 60,
            Tol = 248, TolDetectCut = 225, TolMin = 17,
            FleeMedianM = 351, FleeSigma = Math.Log(573.0 / 201.0) / 1.349, ResettleMedianS = 480, ResettleSigma = Math.Log(15.0 / 6.0) / 1.349,
        };

        /// <summary>Eastern coyote, rural and hunted. Breck et al. 2019: rural coyotes ran straight away in 81 % of encounters and left
        /// looking back in the other 19 % (no rural coyote stayed or came closer). Lajeunesse 2025 (Edmonton): 71 % had left before the
        /// person was within 40 m, so a looking-back coyote runs at 40 m. Alert distance in metres: NOT FOUND -> GAME CHOICE, the wolf's
        /// form scaled down: 150 - 100 x (1 - detect), floor 30, spread SD 30. Distance and time after flight: NOT FOUND -> GAME CHOICE
        /// 200 m (sigma 0.5) and 5 min (sigma 0.5).</summary>
        public static readonly ResponseRules Coyote = new ResponseRules
        {
            Name = "Coyote", AlertFirst = 150, AlertLater = 150, AlertDetectCut = 100, AlertMin = 30, Spread = 30,
            Tol = 150, TolDetectCut = 100, TolMin = 30, RunAtOnce = 0.81, LookBackRunM = 40,
            FleeMedianM = 200, FleeSigma = 0.5, ResettleMedianS = 300, ResettleSigma = 0.5,
        };

        /// <summary>White-tailed deer: no alert state yet (no measured alert distance found), flight at the temperature FID the caller
        /// gives (Sutton & Heske 2017, Kind.FleeM). Flight distance and time after: GAME CHOICE 150 m (sigma 0.5), 3 min (sigma 0.5).</summary>
        public static readonly ResponseRules Deer = new ResponseRules
        {
            Name = "Deer", Tol = -1, FleeMedianM = 150, FleeSigma = 0.5, ResettleMedianS = 180, ResettleSigma = 0.5,
        };

        /// <summary>v0.69.0 eastern cottontail. Behaviour (Animal Diversity Web): it freezes, then "flushes" -- escapes to cover "by a rapid
        /// and zig-zag series of bounds". Flight initiation distance in metres: NOT FOUND (searched: Sylvilagus FID; the European rabbit study
        /// of Ziege et al. 2013 gives its distances only in a figure) -> GAME CHOICE: freezes (alert) at 15 m, flushes at 6 m (a freezing prey
        /// lets a person come close), runs 30 m to cover (sigma 0.5), settles after 2 min (sigma 0.5).</summary>
        public static readonly ResponseRules Cottontail = new ResponseRules
        {
            Name = "Cottontail", AlertFirst = 15, AlertLater = 15, AlertDetectCut = 10, AlertMin = 4, Spread = 3,
            Tol = 6, TolDetectCut = 3, TolMin = 2.5, FleeMedianM = 30, FleeSigma = 0.5, ResettleMedianS = 120, ResettleSigma = 0.5,
        };

        /// <summary>v0.70.0 snowshoe hare. It relies on crypsis and sits tight, then bolts (radio-tracked hares chased by people, goshawks
        /// and dogs: Shuler Emmel 2024, U. Montana MSc; FID values are not in the abstract we could read). Flight initiation distance in
        /// metres: NOT FOUND (searched: snowshoe hare FID / flush distance) -> GAME CHOICE, the cottontail's numbers: freezes at 15 m,
        /// bolts at 6 m, runs 30 m (sigma 0.5), settles after 2 min.</summary>
        public static readonly ResponseRules SnowshoeHare = new ResponseRules
        {
            Name = "SnowshoeHare", AlertFirst = 15, AlertLater = 15, AlertDetectCut = 10, AlertMin = 4, Spread = 3,
            Tol = 6, TolDetectCut = 3, TolMin = 2.5, FleeMedianM = 30, FleeSigma = 0.5, ResettleMedianS = 120, ResettleSigma = 0.5,
        };

        /// <summary>v0.71.0 moose (cow). Baskin, Ball & Danell 2004 (Alces 40:123, northern Sweden, radio-collared moose approached on
        /// skis from 70-100 m): after the disturbance the moose ran, trotted or galloped 293 +- 222 m (mean +- SD) -> lognormal median
        /// 233 m, sigma 0.67. Neumann et al. (anti-hunter behaviour of female moose, Norway): disturbed cows settled after about two hours
        /// -> resettle 7200 s (sigma 0.5: GAME CHOICE). Alert and flight initiation distances: NOT FOUND (Sweden 2019 skiing study: FID
        /// "varied among individuals", no numbers in the abstract) -> GAME CHOICE: alert at 100 m (the start of Baskin's approaches), spread
        /// SD 20 m, floor 30 m; flight at 50 m (floor 20 m); hard to see players cut both (60 m, 30 m).</summary>
        public static readonly ResponseRules Moose = new ResponseRules
        {
            Name = "Moose", AlertFirst = 100, AlertLater = 100, AlertDetectCut = 60, AlertMin = 30, Spread = 20,
            Tol = 50, TolDetectCut = 30, TolMin = 20, FleeMedianM = 233, FleeSigma = 0.67, ResettleMedianS = 7200, ResettleSigma = 0.5,
        };

        /// <summary>v0.72.0 caribou. Aastrup 2000 (Polar Research 19:83, West Greenland, people approaching on foot, laser range finder,
        /// 249 approaches): flight threshold distance 145.6 m for groups and 93.4 m for single animals (population means 129.5 and 103.6 m,
        /// pooled by n: 119 m); run distance 129.9 m (groups) and 93.0 m (singles), 146.6 m at calving -> lognormal median 115 m (sigma 0.5:
        /// GAME CHOICE, no SD given). Fright (alert) distance: only in a figure -> GAME CHOICE 200 m, spread SD 40 m, floor 50 m; hard-to-see
        /// players cut alert by 100 m and flight by 50 m (floor 30 m). Settling time NOT FOUND -> GAME CHOICE 5 min (sigma 0.5).</summary>
        public static readonly ResponseRules Caribou = new ResponseRules
        {
            Name = "Caribou", AlertFirst = 200, AlertLater = 200, AlertDetectCut = 100, AlertMin = 50, Spread = 40,
            Tol = 119, TolDetectCut = 50, TolMin = 30, FleeMedianM = 115, FleeSigma = 0.5, ResettleMedianS = 300, ResettleSigma = 0.5,
        };

        /// <summary>v0.72.0 arctic fox. "Arctic Fox Responses to Tourism Activity" (J. Wildl. Manage., doi 10.1002/jwmg.21827; experimental
        /// approaches to den sites in Fennoscandia): many foxes were already more vigilant at the 500 m start distance; the first hid at
        /// 300 m; the chance of hiding rose quickly at about 200 m. -> alert 500 m (spread SD 50, floor 100: GAME CHOICE), flight (hiding)
        /// at 200 m (floor 50 m); hard-to-see players cut them by 200 and 100 m (GAME CHOICE). How far a fox runs and when it comes back:
        /// NOT FOUND -> GAME CHOICE 100 m (sigma 0.5), 10 min (sigma 0.5).</summary>
        public static readonly ResponseRules ArcticFox = new ResponseRules
        {
            Name = "ArcticFox", AlertFirst = 500, AlertLater = 500, AlertDetectCut = 200, AlertMin = 100, Spread = 50,
            Tol = 200, TolDetectCut = 100, TolMin = 50, FleeMedianM = 100, FleeSigma = 0.5, ResettleMedianS = 600, ResettleSigma = 0.5,
        };

        /// <summary>v0.73.0 brown lemming. Flight initiation distance: NOT FOUND (searched: lemming FID / escape distance) -> GAME CHOICE, the
        /// cottontail's form scaled to a 13 cm animal: freezes (alert) at 8 m, bolts at 3 m, runs 5 m to cover (sigma 0.5), settles after
        /// 1 min (sigma 0.5).</summary>
        public static readonly ResponseRules Lemming = new ResponseRules
        {
            Name = "Lemming", AlertFirst = 8, AlertLater = 8, AlertDetectCut = 5, AlertMin = 2, Spread = 1.5,
            Tol = 3, TolDetectCut = 1.5, TolMin = 1, FleeMedianM = 5, FleeSigma = 0.5, ResettleMedianS = 60, ResettleSigma = 0.5,
        };

        /// <summary>v0.74.0 Roosevelt elk. Wisdom, Preisler, Naylor et al. 2018 (For. Ecol. Manage. 411:223, Starkey, GPS elk, people on
        /// trails): elk kept a minimum of 547 m (95 % CI +-44) from hikers, 558 m from riders, 662 m from bikers, 879 m from ATVs; flight
        /// probabilities rose at 500-1000 m (Wisdom et al. 2004). -> alert 600 m (spread SD 60, floor 150: GAME CHOICE), flight at 400 m
        /// (GAME CHOICE inside the kept distance; floor 100 m), runs to keep 547 m: median 550 m (sigma 0.5); hard-to-see players cut alert
        /// by 250 m and flight by 200 m (GAME CHOICE). Return: elk moved back toward trails over the 9-day controls, time not measured ->
        /// GAME CHOICE 1 h (sigma 0.5).</summary>
        public static readonly ResponseRules RooseveltElk = new ResponseRules
        {
            Name = "RooseveltElk", AlertFirst = 600, AlertLater = 600, AlertDetectCut = 250, AlertMin = 150, Spread = 60,
            Tol = 400, TolDetectCut = 200, TolMin = 100, FleeMedianM = 550, FleeSigma = 0.5, ResettleMedianS = 3600, ResettleSigma = 0.5,
        };

        /// <summary>v0.74.0 black bear. Flight distances: NOT FOUND (the Kenai Fjords study, Ursus 23(2), could not be read here) ->
        /// GAME CHOICE: alert 100 m (spread SD 20, floor 30), moves off at 50 m (floor 15), 200 m away (sigma 0.5), back after 30 min
        /// (sigma 0.5); hard-to-see players cut them by 50 and 25 m.</summary>
        public static readonly ResponseRules BlackBear = new ResponseRules
        {
            Name = "BlackBear", AlertFirst = 100, AlertLater = 100, AlertDetectCut = 50, AlertMin = 30, Spread = 20,
            Tol = 50, TolDetectCut = 25, TolMin = 15, FleeMedianM = 200, FleeSigma = 0.5, ResettleMedianS = 1800, ResettleSigma = 0.5,
        };

        /// <summary>v0.74.0 Douglas squirrel. Flight distances: NOT FOUND -> GAME CHOICE as the cottontail's form for a tree squirrel:
        /// alert (freezes, calls) at 15 m, bolts at 5 m, 10 m to a tree (sigma 0.5), settles after 2 min (sigma 0.5).</summary>
        public static readonly ResponseRules DouglasSquirrel = new ResponseRules
        {
            Name = "DouglasSquirrel", AlertFirst = 15, AlertLater = 15, AlertDetectCut = 8, AlertMin = 4, Spread = 3,
            Tol = 5, TolDetectCut = 2.5, TolMin = 1.5, FleeMedianM = 10, FleeSigma = 0.5, ResettleMedianS = 120, ResettleSigma = 0.5,
        };

        /// <summary>v0.75.0 tropical rain forest. Flight distances for peccary, ocelot and agouti: NOT FOUND (searched: agouti / peccary flight
        /// initiation distance) -> GAME CHOICE. Peccary (hunted, flees early): alert 40 m, flight 20 m, runs 60 m, back after 10 min.
        /// Ocelot (secretive): alert 60 m, slips away at 30 m, 100 m, back after 20 min. Agouti (freezes, then bolts with a call): alert
        /// 25 m, bolts at 10 m, 30 m to cover, settles after 5 min. Sigma 0.5 throughout.</summary>
        public static readonly ResponseRules Peccary = new ResponseRules
        {
            Name = "Peccary", AlertFirst = 40, AlertLater = 40, AlertDetectCut = 20, AlertMin = 10, Spread = 8,
            Tol = 20, TolDetectCut = 10, TolMin = 5, FleeMedianM = 60, FleeSigma = 0.5, ResettleMedianS = 600, ResettleSigma = 0.5,
        };
        public static readonly ResponseRules Ocelot = new ResponseRules
        {
            Name = "Ocelot", AlertFirst = 60, AlertLater = 60, AlertDetectCut = 30, AlertMin = 15, Spread = 12,
            Tol = 30, TolDetectCut = 15, TolMin = 8, FleeMedianM = 100, FleeSigma = 0.5, ResettleMedianS = 1200, ResettleSigma = 0.5,
        };
        public static readonly ResponseRules Agouti = new ResponseRules
        {
            Name = "Agouti", AlertFirst = 25, AlertLater = 25, AlertDetectCut = 12, AlertMin = 6, Spread = 5,
            Tol = 10, TolDetectCut = 5, TolMin = 3, FleeMedianM = 30, FleeSigma = 0.5, ResettleMedianS = 300, ResettleSigma = 0.5,
        };

        /// <summary>v0.76.0 savanna. Impala: hunted impala are more flight-prone than protected ones (Tarakini et al. 2014, S. Afr. J. Wildl.
        /// Res. 44:76: no metre values reached) -> GAME CHOICE alert 80 m, flight 40 m, 100 m, back after 5 min. Hyena: NOT FOUND -> GAME
        /// CHOICE alert 100 m, moves off at 50 m, 150 m, back after 20 min. Cape hare: as the cottontail's form (GAME CHOICE): freezes at
        /// 20 m, bolts at 8 m, 40 m, settles after 3 min. Sigma 0.5 throughout.</summary>
        public static readonly ResponseRules Impala = new ResponseRules
        {
            Name = "Impala", AlertFirst = 80, AlertLater = 80, AlertDetectCut = 40, AlertMin = 20, Spread = 15,
            Tol = 40, TolDetectCut = 20, TolMin = 10, FleeMedianM = 100, FleeSigma = 0.5, ResettleMedianS = 300, ResettleSigma = 0.5,
        };
        public static readonly ResponseRules Hyena = new ResponseRules
        {
            Name = "Hyena", AlertFirst = 100, AlertLater = 100, AlertDetectCut = 50, AlertMin = 25, Spread = 20,
            Tol = 50, TolDetectCut = 25, TolMin = 12, FleeMedianM = 150, FleeSigma = 0.5, ResettleMedianS = 1200, ResettleSigma = 0.5,
        };
        public static readonly ResponseRules CapeHare = new ResponseRules
        {
            Name = "CapeHare", AlertFirst = 20, AlertLater = 20, AlertDetectCut = 10, AlertMin = 5, Spread = 4,
            Tol = 8, TolDetectCut = 4, TolMin = 2, FleeMedianM = 40, FleeSigma = 0.5, ResettleMedianS = 180, ResettleSigma = 0.5,
        };

        /// <summary>v0.77.0 desert, grassland, shrubland, cold desert. Mule deer and pronghorn: Antelope Island, Utah (Taylor & Knight 2003, as
        /// summarised by czaw.org): both "exhibited a 70% probability of flushing from on-trail recreationists within 100 m" -> flight 100 m;
        /// alert 200 m, 150 m run, back after 10 min: GAME CHOICE (Price et al. 2014: mule deer alert and flight distances plateau with
        /// distance from people; no metre means reached). Kit fox, gray fox, jackrabbit, prairie dog, ground squirrel: NOT FOUND -> GAME
        /// CHOICE (foxes as the ocelot's form; jackrabbit as the Cape hare; the ground-dwelling squirrels call, then dive for a burrow
        /// 10 m off). Sigma 0.5 throughout.</summary>
        public static readonly ResponseRules MuleDeer = new ResponseRules
        {
            Name = "MuleDeer", AlertFirst = 200, AlertLater = 200, AlertDetectCut = 100, AlertMin = 40, Spread = 30,
            Tol = 100, TolDetectCut = 50, TolMin = 20, FleeMedianM = 150, FleeSigma = 0.5, ResettleMedianS = 600, ResettleSigma = 0.5,
        };
        public static readonly ResponseRules Pronghorn = new ResponseRules
        {
            Name = "Pronghorn", AlertFirst = 200, AlertLater = 200, AlertDetectCut = 100, AlertMin = 40, Spread = 30,
            Tol = 100, TolDetectCut = 50, TolMin = 20, FleeMedianM = 150, FleeSigma = 0.5, ResettleMedianS = 600, ResettleSigma = 0.5,
        };
        public static readonly ResponseRules KitFox = new ResponseRules
        {
            Name = "KitFox", AlertFirst = 50, AlertLater = 50, AlertDetectCut = 25, AlertMin = 12, Spread = 10,
            Tol = 25, TolDetectCut = 12, TolMin = 6, FleeMedianM = 80, FleeSigma = 0.5, ResettleMedianS = 900, ResettleSigma = 0.5,
        };
        public static readonly ResponseRules GrayFox = new ResponseRules
        {
            Name = "GrayFox", AlertFirst = 50, AlertLater = 50, AlertDetectCut = 25, AlertMin = 12, Spread = 10,
            Tol = 25, TolDetectCut = 12, TolMin = 6, FleeMedianM = 80, FleeSigma = 0.5, ResettleMedianS = 900, ResettleSigma = 0.5,
        };
        public static readonly ResponseRules Jackrabbit = new ResponseRules
        {
            Name = "Jackrabbit", AlertFirst = 25, AlertLater = 25, AlertDetectCut = 12, AlertMin = 6, Spread = 5,
            Tol = 10, TolDetectCut = 5, TolMin = 3, FleeMedianM = 60, FleeSigma = 0.5, ResettleMedianS = 180, ResettleSigma = 0.5,
        };
        public static readonly ResponseRules PrairieDog = new ResponseRules
        {
            Name = "PrairieDog", AlertFirst = 30, AlertLater = 30, AlertDetectCut = 15, AlertMin = 8, Spread = 6,
            Tol = 15, TolDetectCut = 8, TolMin = 4, FleeMedianM = 10, FleeSigma = 0.5, ResettleMedianS = 120, ResettleSigma = 0.5,
        };
        public static readonly ResponseRules GroundSquirrel = new ResponseRules
        {
            Name = "GroundSquirrel", AlertFirst = 20, AlertLater = 20, AlertDetectCut = 10, AlertMin = 5, Spread = 4,
            Tol = 8, TolDetectCut = 4, TolMin = 2, FleeMedianM = 10, FleeSigma = 0.5, ResettleMedianS = 120, ResettleSigma = 0.5,
        };

        public static ResponseRules For(string name) { return name == "Wolf" ? Wolf : name == "Coyote" ? Coyote : name == "Deer" ? Deer : name == "Cottontail" ? Cottontail : name == "SnowshoeHare" ? SnowshoeHare : name == "Moose" ? Moose : name == "Caribou" ? Caribou : name == "ArcticFox" ? ArcticFox : name == "Lemming" ? Lemming : name == "RooseveltElk" ? RooseveltElk : name == "BlackBear" ? BlackBear : name == "DouglasSquirrel" ? DouglasSquirrel : name == "Peccary" ? Peccary : name == "Ocelot" ? Ocelot : name == "Agouti" ? Agouti : name == "Impala" ? Impala : name == "Hyena" ? Hyena : name == "CapeHare" ? CapeHare : name == "MuleDeer" ? MuleDeer : name == "Pronghorn" ? Pronghorn : name == "KitFox" ? KitFox : name == "GrayFox" ? GrayFox : name == "Jackrabbit" ? Jackrabbit : name == "PrairieDog" ? PrairieDog : name == "GroundSquirrel" ? GroundSquirrel : null; }
    }

    /// <summary>The response state of one group of animals (a pack moves together).</summary>
    public sealed class Response
    {
        public Mood State = Mood.Unaware;
        public bool MetBefore;          // a meeting with the player has ended before (wolf: the 264 m 'later' alert at the next one)
        public double Z;                // this group's own spread (SD units), drawn once
        public double FledM, SinceS, NeedM, NeedS, LookT, AlertAt, StandM; public int Approaches;   // AlertAt: the alert distance when this meeting began
        public string Last = "";        // the last change, for the log and the probes
        readonly Random _rng; readonly ResponseRules _k;
        public Response(ResponseRules k, Random rng) { _k = k; _rng = rng; Z = Normal(rng); StandM = 10 + 20 * rng.NextDouble(); }

        public static double Normal(Random r) { double u = 1 - r.NextDouble(), v = r.NextDouble(); return Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * v); }
        static double LogNormal(Random r, double median, double sigma) { return median * Math.Exp(sigma * Normal(r)); }

        public static double AlertM(ResponseRules k, double detect, bool metBefore, double z)
        {
            if (k.Tol < 0) return -1;
            return Math.Max(k.AlertMin, (metBefore ? k.AlertLater : k.AlertFirst) + k.Spread * z - k.AlertDetectCut * (1 - Clamp01(detect)));
        }
        public static double TolM(ResponseRules k, double detect, double z, double deerFid)
        {
            if (k.Tol < 0) return deerFid;
            double mean = (k.AlertFirst + k.AlertLater) / 2, tol = k.Tol + k.Spread * z * (k.Tol / mean) - k.TolDetectCut * (1 - Clamp01(detect));
            return Math.Max(k.TolMin, tol);
        }
        static double Clamp01(double x) { return x < 0 ? 0 : x > 1 ? 1 : x; }

        /// <summary>One step. d = metres to the player (nearest animal of the group); detect 0-1 (how easy the player is to notice);
        /// moved = metres the group moved this step; hit = the player hurt one of them since the last step; deerFid = Kind.FleeM.</summary>
        public Mood Step(double d, double detect, double dt, double moved, bool hit, double deerFid = 0, double distFactor = 1, bool tolerates = false)
        {
            var k = _k; var was = State; _d = d;
            double alert = AlertM(k, detect, MetBefore, Z), tol = TolM(k, detect, Z, deerFid);
            alert *= distFactor; tol *= distFactor;
            if (tolerates && !hit && State != Mood.Flee)
            {
                double see = AlertM(k, detect, MetBefore, Z);   // a tolerant pack comes in from where a wild one would notice the player
                if (State != Mood.Approach && d < see) { State = Mood.Approach; Approaches++; Last = "tolerates the player at " + d.ToString("F0") + " m; comes to " + StandM.ToString("F0") + " m"; }
                else if (State == Mood.Approach && d > see * k.CalmFactor) { State = Mood.Unaware; MetBefore = true; Last = "player gone"; }
                return was;
            }
            if (State == Mood.Approach) { State = Mood.Unaware; Last = hit ? "hit" : "no longer tolerates the player"; }
            if (State == Mood.Flee || State == Mood.LeaveLooking || State == Mood.Resettle) { FledM += moved; SinceS += dt; }
            if (hit && State != Mood.Flee) Start(Mood.Flee, "hit");
            switch (State)
            {
                case Mood.Unaware:
                case Mood.Resettle:
                    if (State == Mood.Resettle && SinceS >= NeedS) { State = Mood.Unaware; MetBefore = true; Last = "settled after " + SinceS.ToString("F0") + " s, " + FledM.ToString("F0") + " m"; }
                    if (d < tol) Start(Leave(k), "player at " + d.ToString("F0") + " m < flight " + tol.ToString("F0") + " m");
                    else if (alert > 0 && d < alert) { State = Mood.Alert; AlertAt = alert; Last = "player at " + d.ToString("F0") + " m < alert " + alert.ToString("F0") + " m"; }
                    break;
                case Mood.Alert:
                    if (d < tol) Start(Leave(k), "player at " + d.ToString("F0") + " m < flight " + tol.ToString("F0") + " m");
                    else if (d > AlertAt * k.CalmFactor) { State = Mood.Unaware; MetBefore = true; Last = "player gone beyond " + (AlertAt * k.CalmFactor).ToString("F0") + " m"; }
                    break;
                case Mood.LeaveLooking:
                    LookT += dt;
                    if (d < k.LookBackRunM) Start(Mood.Flee, "player at " + d.ToString("F0") + " m < " + k.LookBackRunM + " m while looking back");
                    else if (FledM >= NeedM) { State = Mood.Resettle; Last = "left " + FledM.ToString("F0") + " m"; }
                    break;
                case Mood.Flee:
                    if (FledM >= NeedM) { State = Mood.Resettle; Last = "ran " + FledM.ToString("F0") + " m"; }
                    break;
            }
            return was;
        }
        Mood Leave(ResponseRules k) { return k.RunAtOnce >= 1 || _rng.NextDouble() < k.RunAtOnce ? Mood.Flee : Mood.LeaveLooking; }
        void Start(Mood m, string why)
        {
            bool episode = State == Mood.Flee || State == Mood.LeaveLooking;   // already leaving: the same flight goes on
            State = m; Last = why; LookT = 0;
            if (!episode) { FledM = 0; SinceS = 0; NeedM = Math.Max(30, LogNormal(_rng, _k.FleeMedianM, _k.FleeSigma)); NeedS = LogNormal(_rng, _k.ResettleMedianS, _k.ResettleSigma); }
        }

        /// <summary>LeaveLooking: walk 4 s, stand facing the player 2 s (GAME CHOICE rhythm for 'leave while looking back').</summary>
        public bool LookingBack { get { return State == Mood.LeaveLooking && (LookT % 6.0) >= 4.0; } }
        /// <summary>Stands still (the walk pose is held).</summary>
        public bool Standing { get { return State == Mood.Alert || LookingBack || (State == Mood.Approach && _d <= StandM); } }
        public bool FacesPlayer { get { return Standing || State == Mood.Approach; } }
        /// <summary>Walks toward the player (Approach, beyond StandM).</summary>
        public bool TowardPlayer { get { return State == Mood.Approach && _d > StandM; } }
        double _d = double.MaxValue;
        public bool AwayFromPlayer { get { return State == Mood.Flee || State == Mood.LeaveLooking; } }
        public bool Running { get { return State == Mood.Flee; } }

        /// <summary>How easy the player is to notice, from the player's speed on foot (m/s). GAME CHOICE weights: Wam14 measured the size
        /// of the effect (up to 200-400 m) but scored detectability from wind, ground and noise, which the game does not give us yet.
        /// Still (< 0.5 m/s, or crouched) 0.3; walking 0.6; running (> 4 m/s) 1.0.</summary>
        public static double DetectFromSpeed(double speed, bool crouched) { if (crouched || speed < 0.5) return 0.3; return speed > 4 ? 1.0 : 0.6; }
    }
}
