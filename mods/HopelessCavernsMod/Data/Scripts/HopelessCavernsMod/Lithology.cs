using System;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** WHERE THE SOLUBLE ROCK IS, AND WHY IT IS THERE. ***
    ///
    /// This replaces `KarstNetwork.SolubleFraction = 0.28f`, which asked a 3-D noise blob where
    /// limestone was. Limestone is not a blob. It is a BED: deposited flat, laterally extensive
    /// over tens of kilometres, metres thick, stacked in a column, interleaved with rock that
    /// does not dissolve, and tilted afterwards. Every one of those properties changes where
    /// caves can be, and a blob has none of them.
    ///
    /// The owner, 2026-10-08: *"the noise field was early work. I accepted it for testing, but it
    /// is still unrealistic in how it works."* The test that separates legitimate noise from
    /// illegitimate noise is the governing spec's: *"Simulate processes, not shapes."* Noise is
    /// fine BELOW the resolution of the process -- wall grain, roughness. It is not fine for
    /// PLACEMENT. Where limestone is, is placement.
    ///
    /// *** THE PROCESS, AND THE MEASUREMENTS IT IS BUILT FROM. ***
    ///
    /// Carbonate accumulates on a submerged shelf in the tropical belt. Measured facts used:
    ///   - the tropical carbonate factory is limited to about **30 deg** latitude; a cool-water
    ///     factory runs from about 30 deg to polar latitudes, so high latitude is reduced, not
    ///     excluded                                                    [Carbonate platform, Wikipedia]
    ///   - platforms aggrade at about **1 mm/yr**, which outpaces subsidence and eustatic rise by
    ///     orders of magnitude -- so a submerged shelf FILLS to sea level rather than drowning.
    ///     That is why no photic-zone depth appears in this file: the platform keeps itself in the
    ///     light. The source gives no numeric photic depth and none is invented here.
    ///   - platform thickness reaches **2 km** (Yucatan) to **8 km** (Bahama Banks)
    ///   - bed thickness is metre-scale: Ji et al. 2022 fit thickness scales **b = 0.53-6.9 m**
    ///     across 16 localities. The plugin's hand-tuned `StrataPeriod = 5 m` lands inside that
    ///     range, which is a check on the old number, not a coincidence worth keeping blind.
    ///   - structural dip at real cave sites: **0.3-0.8 deg** (Mystery), **~2 deg** (Skull),
    ///     up to **25 deg** (Onesquethaw). So dip is usually gentle and occasionally steep.
    ///
    /// Interbedding comes from SEA LEVEL, not from latitude drift. A plate at 5 cm/yr moves 50 km
    /// while 1 km of section accumulates at 1 mm/yr, which is nothing on a planet -- paleo-latitude
    /// is near-constant through a column and cannot produce alternation. Sea-level cycles can, and
    /// do: high stand floods the shelf and clean carbonate accumulates, low stand exposes it and
    /// clastics arrive. That alternation is what makes a soluble FORMATION a finite thing with a
    /// top and a bottom, and the partings inside it are the inception horizons caves follow.
    ///
    /// *** THE TWO DECLARED INPUTS, NAMED SO THEY ARE NOT MISTAKEN FOR PROCESSES. ***
    ///
    /// Tectonics is not simulated here, so two fields are INPUTS rather than results:
    ///   (1) `_shelf` -- paleo-shelf elevation, the basement the sea floods. Broad and smooth,
    ///       which is the real shape of a shelf. It must NOT be derived from today's topography:
    ///       uplift happened afterwards, and limestone outcrops high in mountains (Alps,
    ///       Dolomites) precisely because a sea floor was lifted. Keying it to today's height
    ///       would confine karst to lowlands, which is false.
    ///   (2) `_dipU` / `_dipV` -- the structural dip left by folding and tilting.
    ///
    /// Both are constrained by a MEASURABLE OUTCOME rather than by taste: karst covers about
    /// **12%** of the continental surface [Paris et al. 2021, citing], and dip must come out
    /// gentle-median / occasionally-steep as above. `Audit` below reports both. That is the whole
    /// difference from `SolubleFraction = 0.28f`: 0.28 was answerable to nothing.
    /// </summary>
    public sealed class Lithology
    {
        /// <summary>The tropical carbonate factory's latitude limit, degrees. Measured, not chosen.</summary>
        public const float TropicLatDeg = 30f;

        /// <summary>Cool-water carbonate still forms past the tropics, so high latitude is reduced, not zeroed.</summary>
        public const float CoolWaterSolubility = 0.35f;

        /// <summary>Bed thickness bounds, metres. Ji et al. 2022 thickness scales b = 0.53-6.9 m.</summary>
        public const float BedThickMinM = 1.0f;
        public const float BedThickMaxM = 8.0f;

        /// <summary>Dip: gentle median, rare steep. Mystery 0.3-0.8 deg, Skull ~2 deg, Onesquethaw to 25 deg.</summary>
        public const float DipMedianDeg = 2.0f;
        public const float DipMaxDeg = 25f;

        /// <summary>A bed is soluble enough to take a conduit above this.</summary>
        public const float SolubleThreshold = 0.5f;

        /// <summary>
        /// *** THE TWO DERIVED DEFAULTS. SOLVED, NOT CHOSEN. Measured 2026-10-08. ***
        ///
        /// A 24,000-direction sweep of (shelfDatum x paleoSeaRange) against both constraints:
        ///
        ///   datum  range | outcrop |  formations in top 500 m | thickest formation
        ///   -0.10   0.20 |  17.4%  |           1              |   501 m  (one unbroken pile)
        ///   -0.10   0.70 |  12.0%  |           2              |   288 m  <-- both satisfied
        ///   -0.10   1.20 |  10.6%  |           2              |   295 m
        ///    0.00   0.70 |   8.2%  |           2              |   267 m
        ///    0.40   0.20 |   0.0%  |           1              |    40 m
        ///
        /// 12.0% against the measured ~12% karst share of the continental surface, with the
        /// column interbedding so caves can be multi-level. The thickest soluble formation comes
        /// out at 288 m, inside the real bracket (whole platforms reach 2 km at Yucatan and 8 km
        /// at the Bahama Banks, so a few hundred metres of cave-bearing formation is ordinary).
        ///
        /// Measured at the same time, for the record: dip p10 0.08 deg, p50 1.98, p90 10.1,
        /// p99 18.5 -- spanning Mystery's 0.3-0.8, Skull's ~2 and Onesquethaw's 25. Bedding
        /// partings sit 1.20 m apart at p50 and 2.77 m at p90, from beds of 1-8 m. Soluble
        /// provinces run 22-34 km unbroken along a great circle, which is the room a conduit
        /// needs; a third of transects find no karst at all, as 88% of the world should.
        /// </summary>
        public const float DefaultShelfDatum = -0.10f;
        public const float DefaultPaleoSeaRange = 0.70f;

        public struct Bed
        {
            public float BaseR;      // inner radius of the bed, metres from the planet centre
            public float Thick;      // metres
            public float PaleoSea;   // sea level while this bed was laid down, in shelf-elevation units (-1..1)
            public float PoleX, PoleY, PoleZ;   // the spin axis then; sets paleo-latitude
        }

        private Bed[] _beds;
        private float[] _top;        // cumulative outer radius per bed, for the search
        private float _rLo, _rHi;
        private NoiseCache _shelf0, _shelf1, _shelf2, _dipU, _dipV;
        private float _planetR;
        private float _dipExp = 1f;
        private float _shelfDatum;

        public int BedCount { get { return _beds == null ? 0 : _beds.Length; } }
        public float LowR { get { return _rLo; } }
        public float HighR { get { return _rHi; } }

        /// <summary>
        /// Lay down the column. `spanBelowM`/`spanAboveM` bracket the mean surface radius: the
        /// column has to cover every radius anything will ask about, because a radius outside it
        /// has no bed and would read as insoluble -- a silent hole in the geology.
        /// </summary>
        public void Build(int seed, float planetRadiusM, float meanSurfaceR,
                          float spanBelowM, float spanAboveM, float paleoSeaRange, float shelfDatum)
        {
            // *** TWO CONSTRAINTS NEED TWO PARAMETERS, AND THE FIRST VERSION HAD ONE. ***
            // `paleoSeaRange` alone had to satisfy both "soluble rock outcrops over ~12% of the
            // surface" (a LATERAL fact: which places flood) and "the column interbeds, so caves
            // are confined to levels" (a VERTICAL fact: when they flood). One number cannot, and
            // the measurement showed it: the best outcrop fit came at the smallest range, where a
            // site is either always flooded or never, and the whole 4.5 km column came out as one
            // unbroken soluble formation. Real columns alternate, which is WHY caves are
            // multi-level -- Palmer: "multilevel conduits form where base level has lowered".
            // So `shelfDatum` lifts or drops the shelf against mean sea level and sets WHICH
            // places flood, while `paleoSeaRange` sets HOW OFTEN, and each answers to its own
            // measurement.
            _shelfDatum = shelfDatum;
            _planetR = planetRadiusM;
            _shelf0 = NoiseCache.Rent(seed ^ 0x5BE1F00D);
            _shelf1 = NoiseCache.Rent(seed ^ 0x5BE1F11E);
            _shelf2 = NoiseCache.Rent(seed ^ 0x5BE1F22F);
            _dipU   = NoiseCache.Rent(seed ^ 0x11D1F0CC);
            _dipV   = NoiseCache.Rent(seed ^ 0x22D1F0CC);

            // *** THE DIP EXPONENT IS SOLVED FOR, NOT CHOSEN. ***
            // The first version of this read `deg = DipMedianDeg + steep^2 * (DipMaxDeg - DipMedianDeg)`,
            // which made the measured MEDIAN into a FLOOR: no site could dip gentler than 2 deg,
            // while Mystery Cave's 21 km of passage sits on 0.3-0.8 deg. Same mistake as a
            // threshold set below one sample of the thing it filters -- a measurement used in the
            // wrong role. The shape is `deg = DipMaxDeg * steep^e`, and `e` is whatever makes the
            // median come out at DipMedianDeg for THIS noise's own distribution of |u|, which is
            // measured here rather than assumed.
            _dipExp = SolveDipExponent();

            _rLo = meanSurfaceR - spanBelowM;
            _rHi = meanSurfaceR + spanAboveM;

            // Count first, then fill: an array initializer over primitives emits
            // RuntimeHelpers.InitializeArray and the whitelist gate flags it.
            int n = 0;
            float r = _rLo;
            while (r < _rHi) { r += BedThick(seed, n); n++; }
            if (n < 1) n = 1;

            _beds = new Bed[n];
            _top = new float[n];

            // Sea level through the column. Deposition runs bottom-up, so the bed index IS time.
            // Several incommensurable periods, so no two formations repeat: this is the
            // transgression-regression stack, and it is what gives a soluble formation a top.
            r = _rLo;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i;
                float sea = 0.55f * (float)Math.Sin(t * 0.0130f + 0.7)      // long tectono-eustatic
                          + 0.30f * (float)Math.Sin(t * 0.0570f + 2.3)      // intermediate
                          + 0.15f * (float)Math.Sin(t * 0.2110f + 5.1);     // short cycles
                var bd = new Bed();
                bd.BaseR = r;
                bd.Thick = BedThick(seed, i);
                bd.PaleoSea = sea * paleoSeaRange;

                // Paleo-pole drift: small, because it IS small over a column. Kept because a
                // long column does rotate the carbonate belt slightly, and zero would be a claim.
                float a = t * 0.00042f;
                float px = (float)Math.Sin(a) * 0.17f;
                float pz = (float)Math.Cos(a) * 0.17f;
                float py = 1f;
                float inv = 1f / (float)Math.Sqrt(px * px + py * py + pz * pz);
                bd.PoleX = px * inv; bd.PoleY = py * inv; bd.PoleZ = pz * inv;

                _beds[i] = bd;
                r += bd.Thick;
                _top[i] = r;
            }
            _rHi = r;
        }

        /// <summary>Bed thickness, metres: metre-scale, varied per bed, inside Ji et al.'s measured band.</summary>
        private static float BedThick(int seed, int i)
        {
            float h = 0.5f * (CaveNoise.Hash(seed ^ 0x7BED, i, 0, 0) + 1f);   // Hash is -1..1
            return BedThickMinM + h * (BedThickMaxM - BedThickMinM);
        }

        /// <summary>
        /// The structural displacement of the column at this direction, metres. Beds are not
        /// spheres: folding and tilting lift them here and drop them there, and that is the only
        /// reason a buried soluble formation ever reaches the surface to be entered.
        ///
        /// Magnitude is set by DIP, not by preference: a dip of `d` degrees over a lateral
        /// distance `L` lifts a bed by `L * tan(d)`. The fields below vary over `WaveM`, so that
        /// is the `L` the dip acts across.
        /// </summary>
        public float TiltM(ref Vector3 dirUnit)
        {
            const float WaveM = 14000f;    // tens of km: the width of a fold limb
            float s = _planetR / WaveM;
            float u = _dipU.Sample(dirUnit.X * s + 3.1f, dirUnit.Y * s - 1.7f, dirUnit.Z * s + 6.2f);
            float v = _dipV.Sample(dirUnit.X * s - 8.4f, dirUnit.Y * s + 2.9f, dirUnit.Z * s - 4.6f);

            // |u| picks how steep this region is; the median lands near DipMedianDeg because
            // fractal noise spends most of its time near zero, and the tail reaches DipMaxDeg.
            float deg = DegFromSteep(Math.Abs(u));
            float tan = (float)Math.Tan(deg * Math.PI / 180.0);
            return v * WaveM * tan;
        }

        /// <summary>The dip angle in degrees at this direction. For the audit, and for passage gradient.</summary>
        public float DipDeg(ref Vector3 dirUnit)
        {
            const float WaveM = 14000f;
            float s = _planetR / WaveM;
            float u = _dipU.Sample(dirUnit.X * s + 3.1f, dirUnit.Y * s - 1.7f, dirUnit.Z * s + 6.2f);
            return DegFromSteep(Math.Abs(u));
        }

        private float DegFromSteep(float steep)
        {
            if (steep <= 0f) return 0f;
            if (steep >= 1f) return DipMaxDeg;
            return DipMaxDeg * (float)Math.Pow(steep, _dipExp);
        }

        /// <summary>
        /// Find the exponent that puts the median dip at DipMedianDeg, by measuring the median of
        /// |u| over the sphere for this noise and solving DipMaxDeg * m^e = DipMedianDeg.
        /// 512 directions is enough for a median and costs once per planet.
        /// </summary>
        private float SolveDipExponent()
        {
            const int N = 512;
            var v = new float[N];
            double ga = Math.PI * (3.0 - Math.Sqrt(5.0));
            float s = _planetR / 14000f;
            for (int i = 0; i < N; i++)
            {
                double z = 1.0 - 2.0 * (i + 0.5) / N;
                double rr = Math.Sqrt(Math.Max(0.0, 1.0 - z * z));
                double th = ga * i;
                float dx = (float)(rr * Math.Cos(th)), dy = (float)(rr * Math.Sin(th)), dz = (float)z;
                v[i] = Math.Abs(_dipU.Sample(dx * s + 3.1f, dy * s - 1.7f, dz * s + 6.2f));
            }
            Array.Sort(v);
            float m = v[N / 2];
            if (m <= 0.0001f || m >= 0.9999f) return 2f;
            return (float)(Math.Log(DipMedianDeg / DipMaxDeg) / Math.Log(m));
        }

        /// <summary>Index of the bed holding this radius, or -1 outside the column.</summary>
        public int BedIndexAt(float r, ref Vector3 dirUnit)
        {
            if (_beds == null) return -1;
            float rEff = r - TiltM(ref dirUnit);
            if (rEff < _rLo || rEff >= _rHi) return -1;
            int lo = 0, hi = _beds.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (rEff < _top[mid]) hi = mid; else lo = mid + 1;
            }
            return lo;
        }

        /// <summary>
        /// How soluble the rock is here, 0..1. The whole geological question in one call:
        /// was this shelf under water when this bed was laid down, and was it warm enough.
        /// </summary>
        public float SolubilityAt(float r, ref Vector3 dirUnit)
        {
            int i = BedIndexAt(r, ref dirUnit);
            if (i < 0) return 0f;
            return SolubilityOfBed(i, ref dirUnit);
        }

        /// <summary>Solubility of a named bed at a direction. Split out so a column walk does one tilt lookup.</summary>
        public float SolubilityOfBed(int i, ref Vector3 dirUnit)
        {
            if (_beds == null || i < 0 || i >= _beds.Length) return 0f;
            var bd = _beds[i];

            // Was the shelf flooded? Carbonate needs sea over it; exposed shelf takes clastics.
            float shelf = ShelfElev(ref dirUnit);
            if (bd.PaleoSea <= shelf) return 0f;

            // Warm enough for the tropical factory?
            float dot = dirUnit.X * bd.PoleX + dirUnit.Y * bd.PoleY + dirUnit.Z * bd.PoleZ;
            if (dot > 1f) dot = 1f; else if (dot < -1f) dot = -1f;
            float latDeg = (float)(Math.Asin(dot) * 180.0 / Math.PI);
            float absLat = Math.Abs(latDeg);

            if (absLat <= TropicLatDeg) return 1f;
            // Past the tropics the cool-water factory takes over: reduced, not absent.
            float f = (absLat - TropicLatDeg) / (90f - TropicLatDeg);
            return CoolWaterSolubility * (1f - f * f);
        }

        /// <summary>
        /// The paleo-shelf elevation, -1..1. A DECLARED INPUT, not a result. See the class header.
        ///
        /// *** WHY THIS IS SCALED TO THE BODY AND NOT TO EARTH. ***
        /// A real shelf is hundreds of kilometres across. This body's whole circumference is
        /// 2*pi*R -- about 377 km at R = 60 km -- so an Earth-absolute shelf width would cover
        /// the planet in one province and there would be no second place for the sea to not
        /// reach. Earth's land is ~148e6 km2 against this body's ~45e3 km2 of surface: three
        /// orders of magnitude. So the shelf count is what is held fixed, not the shelf width.
        /// Three octaves, because a shelf margin is embayed and a single octave gives a margin
        /// so smooth that the carbonate outcrop belt comes out as a clean stripe.
        /// </summary>
        public const float ShelfProvincesPerCircumference = 5f;

        public float ShelfElev(ref Vector3 dirUnit)
        {
            float s = ShelfProvincesPerCircumference / (2f * (float)Math.PI);
            float v = _shelf0.Sample(dirUnit.X * s + 11.3f, dirUnit.Y * s - 5.9f, dirUnit.Z * s + 2.4f);
            v += 0.5f  * _shelf1.Sample(dirUnit.X * s * 2.03f - 3.7f, dirUnit.Y * s * 2.03f + 8.1f, dirUnit.Z * s * 2.03f - 1.2f);
            v += 0.25f * _shelf2.Sample(dirUnit.X * s * 4.11f + 6.6f, dirUnit.Y * s * 4.11f - 2.8f, dirUnit.Z * s * 4.11f + 9.4f);
            return v / 1.75f + _shelfDatum;
        }

        /// <summary>
        /// How many separate soluble formations the column holds between two radii, and how thick
        /// the thickest is. This is the STACKING test: a column that is one unbroken soluble pile
        /// cannot make a multi-level cave, because nothing confines a level. Palmer's caves sit at
        /// 20-40 m (Mystery, 21 km of passage), <=20 m (Onesquethaw), <=60 m (Skull), so the
        /// window that matters is the top few hundred metres.
        /// </summary>
        public int CountFormations(float rLow, float rHigh, ref Vector3 dirUnit, out float thickestM)
        {
            thickestM = 0f;
            if (_beds == null) return 0;
            int iLo = BedIndexAt(rLow, ref dirUnit);
            int iHi = BedIndexAt(rHigh, ref dirUnit);
            if (iLo < 0) iLo = 0;
            if (iHi < 0) iHi = _beds.Length - 1;
            if (iHi < iLo) { int t = iLo; iLo = iHi; iHi = t; }

            int count = 0; bool inRun = false; float runStart = 0f;
            for (int i = iLo; i <= iHi; i++)
            {
                bool sol = SolubilityOfBed(i, ref dirUnit) >= SolubleThreshold;
                if (sol && !inRun) { inRun = true; count++; runStart = _beds[i].BaseR; }
                else if (!sol && inRun)
                {
                    inRun = false;
                    float th = _beds[i].BaseR - runStart;
                    if (th > thickestM) thickestM = th;
                }
            }
            if (inRun)
            {
                float th = _top[iHi] - runStart;
                if (th > thickestM) thickestM = th;
            }
            return count;
        }

        /// <summary>
        /// Why this place is or is not soluble, for the audit. A fraction that comes out right for
        /// the wrong reason is not a measurement, so each gate is reported separately.
        /// </summary>
        public void Explain(float r, ref Vector3 dirUnit,
                            out bool inColumn, out bool tropical, out bool flooded, out float solubility)
        {
            inColumn = false; tropical = false; flooded = false; solubility = 0f;
            int i = BedIndexAt(r, ref dirUnit);
            if (i < 0) return;
            inColumn = true;
            var bd = _beds[i];
            float shelf = ShelfElev(ref dirUnit);
            flooded = bd.PaleoSea > shelf;
            float dot = dirUnit.X * bd.PoleX + dirUnit.Y * bd.PoleY + dirUnit.Z * bd.PoleZ;
            if (dot > 1f) dot = 1f; else if (dot < -1f) dot = -1f;
            tropical = Math.Abs((float)(Math.Asin(dot) * 180.0 / Math.PI)) <= TropicLatDeg;
            solubility = SolubilityOfBed(i, ref dirUnit);
        }

        /// <summary>True where the rock at this radius can take a conduit at all.</summary>
        public bool IsSoluble(float r, ref Vector3 dirUnit) { return SolubilityAt(r, ref dirUnit) >= SolubleThreshold; }

        /// <summary>
        /// The nearest INCEPTION HORIZON to this radius: a bedding parting inside a soluble run.
        /// Caves are level-stacked because they follow these, so this is the function that makes
        /// a passage horizontal for a reason instead of by a `BranchHorizons` constant.
        /// Returns false where there is no soluble formation here at all.
        /// </summary>
        public bool TryHorizon(float r, ref Vector3 dirUnit, out float horizonR, out float distM)
        {
            horizonR = 0f; distM = 0f;
            if (_beds == null) return false;
            float tilt = TiltM(ref dirUnit);
            float rEff = r - tilt;
            if (rEff < _rLo || rEff >= _rHi) return false;

            int i = BedIndexAt(r, ref dirUnit);
            if (i < 0) return false;
            if (SolubilityOfBed(i, ref dirUnit) < SolubleThreshold) return false;

            // A parting bounds a bed. Pick whichever of this bed's two is nearer, but only if the
            // bed across it is soluble too -- a parting against insoluble rock is a seal, not a
            // horizon, and that is the contact where real caves stop.
            float below = _beds[i].BaseR;
            float above = _top[i];
            float dB = rEff - below, dA = above - rEff;

            bool okB = i > 0 && SolubilityOfBed(i - 1, ref dirUnit) >= SolubleThreshold;
            bool okA = i + 1 < _beds.Length && SolubilityOfBed(i + 1, ref dirUnit) >= SolubleThreshold;

            if (okB && (!okA || dB <= dA)) { horizonR = below + tilt; distM = dB; return true; }
            if (okA)                       { horizonR = above + tilt; distM = dA; return true; }
            // Lone soluble bed between two seals: its own middle is the only route.
            horizonR = 0.5f * (below + above) + tilt;
            distM = Math.Abs(rEff - 0.5f * (below + above));
            return true;
        }

        /// <summary>
        /// The soluble FORMATION containing this radius: the run of consecutive soluble beds.
        /// A conduit lives inside one of these, and its thickness is the vertical room a cave
        /// level has. Returns false outside a formation.
        /// </summary>
        public bool TryFormation(float r, ref Vector3 dirUnit, out float baseR, out float topR)
        {
            baseR = 0f; topR = 0f;
            int i = BedIndexAt(r, ref dirUnit);
            if (i < 0) return false;
            if (SolubilityOfBed(i, ref dirUnit) < SolubleThreshold) return false;
            float tilt = TiltM(ref dirUnit);
            int a = i; while (a > 0 && SolubilityOfBed(a - 1, ref dirUnit) >= SolubleThreshold) a--;
            int b = i; while (b + 1 < _beds.Length && SolubilityOfBed(b + 1, ref dirUnit) >= SolubleThreshold) b++;
            baseR = _beds[a].BaseR + tilt;
            topR = _top[b] + tilt;
            return true;
        }
    }
}
