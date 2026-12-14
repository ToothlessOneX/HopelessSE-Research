// The bridge between the sky and the water.
//
// WHAT IT IS FOR. HopelessHydro simulates the water as columns - lakes, rivers,
// the sea, shallow-water flow, waves, swell - and HopelessWater draws its
// surface. Both need numbers from the sky that the GAME DOES NOT PROVIDE.
// Hydro's own source says so in as many words:
//
//     "It has no wind direction and no rain rate. So, all CHOSEN and labelled:
//        wind     U10 = BaseWind x the multiplier
//        heading  drifting slowly: two slow sines about a fixed heading
//        rain     mm/h by weather (RainLight 2.5, RainHeavy 10,
//                 ThunderstormLight 5, ThunderstormHeavy 30) x intensity"
//
// Keen's IMyWeatherEffects gives a weather NAME at a point, an intensity, and a
// wind multiplier. Not a wind vector. Not a rain rate. So Hydro invented three
// numbers and labelled them honestly, and HydroWeather.Tick converts the name
// into U10, RainMmH, Runoff and HeadingRad once a second.
//
// Those four are exactly what this plugin derives. The wind is the three
// circulation belts - trades, westerlies, polar easterlies - backed and slowed
// by the Ekman spiral and riding the jet's meander, so it is a real vector with
// a real direction that differs at every point. It did not always: until the
// belts existed the boundary-layer wind was one vector for the whole planet and
// this bridge published it varying by 34 millimetres a second from pole to
// pole. The rain is what
// the cloud's own plume condenses, sheds, and loses to evaporation on the way
// down, spread over the footprint it lands on. The runoff is the rain against
// the soil's infiltration capacity.
//
// AND IT RUNS BOTH WAYS, which is the whole point of doing it. Hydro knows
// where the open water is; open water is where evaporation comes from;
// evaporation is what clouds are made of. So:
//
//     Volumetrics -> Hydro    wind vector, rain rate, runoff
//     Volumetrics -> Water    wind (glitter and fine waves), rain (rings),
//                             flash rate (its underwater lightning)
//     Hydro -> Volumetrics    where the water is, how deep, how warm
//                             -> evaporation -> humidity -> cloud -> rain
//
// Neither half closes the cycle alone.
//
// HOW IT IS WIRED, and why it is reflection. These are three separate Pulsar
// plugins with no assembly reference between them, and any one of them must
// work with the others absent. So each side PUBLISHES a static class with a
// fixed name and a signature of nothing but doubles and arrays, and LOOKS UP
// the others by name once, caching the delegate. No shared assembly, no load
// order requirement, and a version number so the contract can change without
// either side crashing the other.
using System;
using System.Reflection;

namespace HopelessVolumetrics.Plugin
{
    /// <summary>What this plugin publishes. Primitives only, on purpose:
    /// anything else would need a type both assemblies can see.</summary>
    public static class WeatherBridge
    {
        /// <summary>Contract version. A consumer that does not recognise it
        /// should fall back to its own numbers rather than guess.
        ///
        /// VERSION 2 added the two fields the closed cycle produces -
        /// EvaporationMmPerDay and DewPointC - and so widened the array from
        /// eight doubles to ten. Bumping the number is the whole reason it is
        /// there: a v1 consumer reading a v2 publisher sees a version it does
        /// not know and keeps its own numbers, rather than reading past the
        /// end of what it allocated. Nothing consumes v1 yet, so this costs
        /// nothing today and is the rehearsal for when something does.
        ///
        /// VERSION 3 adds the snowpack: the water a planet is holding as snow
        /// at this point, how deep that looks, how bright it is, and what left
        /// it in the last hour. The last of those is the one that matters to
        /// Hydro - SnowOutflowMmPerHour is the meltwater inflow, and it is NOT
        /// the same thing as RainMmPerHour. A consumer that adds snowfall to
        /// its rivers on the day it falls has a river that rises in midwinter
        /// and runs dry in spring, which is backwards. Snow goes into the
        /// store; the store feeds the river months later.</summary>
        public const int Version = 3;

        /// <summary>Indices into the array Sample fills, so a consumer can be
        /// written against names instead of magic numbers.</summary>
        public const int WindSpeed = 0;      // m/s at 10 m
        public const int WindHeading = 1;    // radians, atan2(north, east)
        public const int RainMmPerHour = 2;  // area mean at the ground
        public const int RunoffMultiplier = 3;
        public const int CloudBase = 4;      // m above the surface
        public const int CloudTop = 5;
        public const int FlashesPerMinute = 6;
        public const int SurfaceTempC = 7;
        public const int EvaporationMmPerDay = 8;  // off the water under here
        public const int DewPointC = 9;            // what the budget settled at

        /// <summary>Water held as snow on the ground here, mm (= kg/m^2).
        /// The reservoir, not a rate.</summary>
        public const int SnowSweMm = 10;

        /// <summary>How deep that snow looks, mm. SWE divided by the pack's
        /// own density, which runs from about 100 fresh to 500 settled - so a
        /// hundred millimetres of water can be anything from 200 mm to a
        /// metre of snow depending on its age.</summary>
        public const int SnowDepthMm = 11;

        /// <summary>Albedo of the ground here, 0.85 fresh falling to 0.45 old,
        /// and 0 where there is no snow - so a renderer can blend straight on
        /// it.</summary>
        public const int SnowAlbedo = 12;

        /// <summary>What left the pack here in the last stepped hour, mm -
        /// melt, plus rain that ran through it, plus rain it could not freeze.
        /// THIS, not the snowfall, is what fills a river.</summary>
        public const int SnowOutflowMmPerHour = 13;

        public const int Fields = 14;

        /// <summary>True once an airmass has been built and the bridge has
        /// something real to say.</summary>
        public static bool Ready { get { return Layers.SeaLevel > 1000.0; } }

        static long s_calls, s_faults;
        static string s_lastFault;

        public static long Calls { get { return s_calls; } }
        public static long Faults { get { return s_faults; } }
        public static string LastFault { get { return s_lastFault; } }

        /// <summary>The weather at a point, in planet-centred metres.
        ///
        /// Returns false and leaves the array alone if there is nothing to say,
        /// so a consumer can keep its own fallback for that frame rather than
        /// reading zeros as a calm day.</summary>
        public static bool Sample(double x, double y, double z, double[] into)
        {
            if (into == null || into.Length < Fields) return false;
            if (!Ready) return false;
            try
            {
                s_calls++;
                double r = Math.Sqrt(x * x + y * y + z * z);
                if (r < 1.0) return false;
                double latDeg = Math.Asin(Math.Max(Math.Min(y / r, 1.0), -1.0))
                              * 180.0 / Math.PI;
                double lonRad = Math.Atan2(z, x);

                var air = Layers.Airmass;
                var wind = Layers.Wind;
                var syn = Synoptic.Earthlike();
                // The cloud fraction here, from the same field the renderer
                // paints with - so the rain and the clouds agree.
                double cover = Defines.LowShare * CloudField.IsccpCloudAmount;

                // ASK HYDRO WHAT IS UNDER THIS POINT, and if it answers, the
                // dew point is no longer an input. This is the direction of the
                // bridge that closes the cycle: water temperature in,
                // evaporation, humidity, cloud, rain, and the rain goes back to
                // Hydro through the other direction of the same bridge.
                double waterT, depth; bool isWater;
                double waterFrac = 0.0;
                double waterTempC = double.NaN;
                if (WaterLookup.Water(x, y, z, out isWater, out waterT,
                                      out depth) && isWater)
                { waterTempC = waterT; waterFrac = 1.0; }
                else if (WaterLookup.Available)
                { waterTempC = air.SurfaceTemp; waterFrac = 0.0; }

                var w = Closure.At(air, wind, syn, latDeg, lonRad, cover,
                                   Layers.IsMaritime, Plume.TypicalRadius,
                                   waterTempC, waterFrac);

                into[WindSpeed] = w.WindSpeed10m;
                into[WindHeading] = w.WindHeadingRad;
                into[RainMmPerHour] = w.RainMmPerHour;
                // Filled below, once the snowpack is known: the rivers are
                // raised by ALL the water reaching the ground, and in spring
                // most of it is meltwater rather than rain.
                into[RunoffMultiplier] = w.RunoffMultiplier;
                into[CloudBase] = w.CloudBaseM;
                into[CloudTop] = w.CloudTopM;
                into[FlashesPerMinute] = w.FlashesPerMinute;
                into[SurfaceTempC] = w.SurfaceTempC;
                into[EvaporationMmPerDay] = w.EvaporationMmPerDay;
                into[DewPointC] = w.DewPointC;

                // The snowpack, if the field has been built. Zeroes are the
                // honest answer before then: no snow is known to be here.
                var snow = SnowStore.Field;
                if (snow != null)
                {
                    double ground = r - Layers.SeaLevel;
                    into[SnowSweMm] = snow.SweAt(x, y, z, ground);
                    into[SnowDepthMm] = snow.DepthAt(x, y, z, ground);
                    into[SnowAlbedo] = snow.AlbedoAt(x, y, z, ground);
                    into[SnowOutflowMmPerHour] = snow.OutflowAt(x, y, z);
                    // THE SPRING FLOOD. Infiltration excess is a property of
                    // the ground, which cannot tell meltwater from rain, so
                    // the runoff relation takes the total of the two. Without
                    // this line a consumer reading the bridge gets a dry
                    // spring however much snow the winter put down.
                    // THE FAST PATH AND THE SLOW ONE. Quickflow is what
                    // could not get into the ground; baseflow is what got in
                    // weeks ago and is still coming out. A consumer fed only
                    // the first has rivers that stop the hour the rain does.
                    //
                    // The field's MEANING is unchanged, so the contract stays
                    // at /3 - this is the number behind it getting better,
                    // which is exactly the case BridgeContract says not to
                    // bump the version for.
                    double melt = into[SnowOutflowMmPerHour];
                    double quick = WeatherField.RunoffFractionFrom(
                                       w.RainMmPerHour, melt)
                                 * (Math.Max(w.RainMmPerHour, 0.0)
                                    + Math.Max(melt, 0.0));
                    into[RunoffMultiplier] = Soil.RunoffMultiplier(
                        quick, SoilStore.BaseflowMmPerHourAt(x, y, z));
                }
                else
                {
                    into[SnowSweMm] = 0.0;
                    into[SnowDepthMm] = 0.0;
                    into[SnowAlbedo] = 0.0;
                    into[SnowOutflowMmPerHour] = 0.0;
                }
                return true;
            }
            catch (Exception e)
            { s_faults++; s_lastFault = e.Message; return false; }
        }

        // ---- PUBLISHING IT THE WAY THE OTHER TWO PLUGINS ALREADY TALK ----
        //
        // Hydro and Water found each other through AppDomain data under a
        // string key, holding a delegate built only from mscorlib types -
        // "HopelessWater.Draws/1" is a Func<string, bool>. Read their sources:
        // the convention is theirs, it predates this plugin, and it is better
        // than the type-name reflection WaterLookup uses in the other
        // direction, for two reasons.
        //
        // IT CANNOT MIS-READ. The version is IN THE KEY, so a consumer built
        // against /2 asking a publisher that offers /3 simply finds nothing
        // and keeps its own fallback. Compare WaterLookup, which finds the
        // type, reads a Version field and compares it: same outcome when it
        // works, but it has to go looking first and it has to be right about
        // the field.
        //
        // AND IT DOES NOT CARE ABOUT LOAD ORDER. No assembly scan, no
        // dependency on which plugin Pulsar got to first: whoever asks later
        // finds the key, and before that they get a null and their fallback.
        //
        // So this is published under the same convention, and Hydro consumes
        // it with the same five lines it already uses for Water.
        /// <summary>From the shared contract in src/BridgeContract.cs, which
        /// is engine-free and therefore testable without launching the game.
        /// </summary>
        internal const string Key = BridgeContract.Key;

        static Func<double, double, double, double[], bool> s_published;

        /// <summary>Put the sampler where the other two plugins look. Called
        /// once from Plugin.Init - before any world exists, which is fine: the
        /// delegate answers false until Ready, and a consumer that asks early
        /// keeps its fallback for that frame.</summary>
        internal static void Publish()
        {
            try
            {
                s_published = Sample;
                AppDomain.CurrentDomain.SetData(Key, s_published);
                Log.Line("weather bridge published as " + Key
                         + " (" + Fields + " fields)");
            }
            catch (Exception e) { Log.Ex("WeatherBridge.Publish", e); }
        }

        /// <summary>Read our own key back out of the AppDomain and call it.
        /// The house rule is that nothing counts until it is read back out of
        /// the running system, and this is the only way to find out that the
        /// delegate a consumer will actually get is the one we meant.</summary>
        internal static bool RoundTrip(out string note)
        {
            note = "";
            try
            {
                var f = AppDomain.CurrentDomain.GetData(Key)
                        as Func<double, double, double, double[], bool>;
                if (f == null)
                { note = "the key is not there, or holds another type"; return false; }
                var buf = new double[Fields];
                double sl = Layers.SeaLevel > 1000.0 ? Layers.SeaLevel
                                                     : Layers.NominalSeaLevel;
                bool ok = f(sl, 0.0, 0.0, buf);
                note = ok
                    ? "answered: wind " + buf[WindSpeed].ToString("F1")
                      + " m/s, rain " + buf[RainMmPerHour].ToString("F2")
                      + " mm/h, snow " + buf[SnowSweMm].ToString("F0")
                      + " mm, rivers x"
                      + buf[RunoffMultiplier].ToString("F2")
                    : "bound, and correctly declined (not ready)";
                return true;
            }
            catch (Exception e) { note = "threw: " + e.Message; return false; }
        }

        internal static string Status()
        {
            return "bridge v" + Version + (Ready ? " ready" : " NOT READY")
                 + ", " + s_calls + " samples, " + s_faults + " faults"
                 + (s_lastFault != null ? " (" + s_lastFault + ")" : "");
        }
    }

    /// <summary>The water budget, solved once per distinct set of conditions
    /// instead of once per sample.
    ///
    /// WHY THIS EXISTS AND IS NOT AN OPTIMISATION. Closing the cycle means
    /// solving for the dew point at which evaporation balances rain, and the
    /// rain side of that is the plume model: measured, 0.5 ms per evaluation,
    /// and bisection wants twenty-two of them. Twelve milliseconds. Hydro
    /// samples this bridge per water column, so an uncached closure would cost
    /// more per frame than the entire renderer.
    ///
    /// So the answer is cached against the conditions it depends on, quantised:
    /// a quarter of a degree of air and water temperature, half a metre a
    /// second of wind, two per cent of cloud cover, twenty-five metres of
    /// inversion height. Those are all finer than the inputs are known to, so
    /// the quantisation costs nothing real, and across a lake or a coastline
    /// thousands of columns share one solve.
    ///
    /// THE CACHE IS BOUNDED and cleared wholesale when it fills, rather than
    /// evicting cleverly. A weather field changes slowly, so the working set is
    /// small; a dictionary that can only grow is the kind of thing that works
    /// for an hour and then does not.</summary>
    internal static class Closure
    {
        const int MaxEntries = 4096;
        static readonly System.Collections.Generic.Dictionary<long, double[]>
            s_cache = new System.Collections.Generic.Dictionary<long, double[]>();
        static long s_hits, s_misses;

        internal static long Hits { get { return s_hits; } }
        internal static long Misses { get { return s_misses; } }

        static long Key(Sounding air, double waterTempC, double waterFrac,
                        double windSpeed, double cover, bool maritime)
        {
            long a = (long)Math.Round(air.SurfaceTemp * 4.0) + 512;
            long w = (long)Math.Round(waterTempC * 4.0) + 512;
            long f = (long)Math.Round(waterFrac * 10.0);
            long u = (long)Math.Round(Math.Min(windSpeed, 100.0) * 2.0);
            long c = (long)Math.Round(Math.Min(cover, 1.0) * 50.0);
            long i = (long)Math.Round(air.InversionHeight / 25.0);
            return (a & 0x7FF) | ((w & 0x7FF) << 11) | ((f & 0xF) << 22)
                 | ((u & 0xFF) << 26) | ((c & 0x3F) << 34)
                 | ((maritime ? 1L : 0L) << 40) | ((i & 0x1FF) << 41);
        }

        /// <summary>WeatherField.At, with the dew-point solve memoised. The
        /// wind has to be worked out first, because the solve depends on it -
        /// which is cheap, and is then handed back to WeatherField so it is not
        /// computed twice.</summary>
        internal static SurfaceWeather At(Sounding air, WindProfile wind,
            Synoptic syn, double latDeg, double lonRad, double cover,
            bool maritime, double stormRadiusM, double waterTempC,
            double waterFrac, double importKgPerM2S = 0.0)
        {
            if (double.IsNaN(waterTempC))
                return WeatherField.At(air, wind, syn, latDeg, lonRad, cover,
                                       maritime, stormRadiusM);
            double east, north;
            wind.AtPoint(syn, latDeg, lonRad, WeatherField.AnemometerHeightM,
                         out east, out north);
            double u = Math.Sqrt(east * east + north * north);
            long k = Key(air, waterTempC, waterFrac, u, cover, maritime);
            double[] got;
            if (s_cache.TryGetValue(k, out got)) s_hits++;
            else
            {
                s_misses++;
                var copy = air;
                var mb = Moisture.Close(ref copy, waterTempC, waterFrac, u,
                                        cover, maritime, stormRadiusM,
                                        importKgPerM2S);
                got = new[] { mb.DewPointC, mb.EvaporationMmPerDay,
                              mb.Balanced ? 1.0 : 0.0 };
                if (s_cache.Count >= MaxEntries) s_cache.Clear();
                s_cache[k] = got;
            }
            air.SurfaceDewPoint = got[0];
            var sw = WeatherField.At(air, wind, syn, latDeg, lonRad, cover,
                                     maritime, stormRadiusM);
            sw.DewPointC = got[0];
            sw.EvaporationMmPerDay = got[1];
            sw.BudgetClosed = got[2] > 0.5;
            return sw;
        }

        internal static string Status()
        {
            return "closure cache: " + s_cache.Count + " entries, "
                 + s_hits + " hits, " + s_misses + " solves";
        }
    }

    /// <summary>What this plugin LOOKS UP: Hydro's water, if Hydro is loaded.
    ///
    /// This is the half that closes the cycle. Without it the model's
    /// evaporation has nowhere to come from and the surface humidity is an
    /// input; with it, open water is the source and the cycle runs
    /// ocean -> evaporation -> humidity -> cloud -> rain -> ocean.
    ///
    /// Bound by reflection, once, and cached. If Hydro is absent every call
    /// returns false and the model keeps using the sounding's own dew point -
    /// which is what it did before this existed, so nothing regresses.</summary>
    internal static class WaterLookup
    {
        internal const string TypeName = "HopelessHydro.WaterBridge";
        internal const int WantVersion = 1;

        delegate bool SampleFn(double x, double y, double z, double[] into);
        static SampleFn s_sample;
        static bool s_tried;
        internal static int FoundVersion = -1;
        internal static string Note = "not looked for yet";

        // Indices Hydro fills, the mirror of ours.
        internal const int IsWater = 0;      // 1 if open water under the point
        internal const int DepthM = 1;
        internal const int TempC = 2;
        internal const int Fields = 3;

        internal static bool Available
        {
            get { Bind(); return s_sample != null; }
        }

        static void Bind()
        {
            if (s_tried) return;
            s_tried = true;
            try
            {
                Type t = null;
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try { t = a.GetType(TypeName, false); }
                    catch { t = null; }
                    if (t != null) break;
                }
                if (t == null) { Note = "Hydro not loaded"; return; }
                var vp = t.GetProperty("Version",
                    BindingFlags.Public | BindingFlags.Static);
                var vf = t.GetField("Version",
                    BindingFlags.Public | BindingFlags.Static);
                object v = vp != null ? vp.GetValue(null, null)
                         : (vf != null ? vf.GetValue(null) : null);
                FoundVersion = v is int ? (int)v : -1;
                if (FoundVersion != WantVersion)
                {
                    Note = "Hydro bridge is v" + FoundVersion + ", wanted v"
                         + WantVersion;
                    return;
                }
                var m = t.GetMethod("Sample",
                    BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(double), typeof(double), typeof(double),
                            typeof(double[]) }, null);
                if (m == null) { Note = "Hydro has no Sample(d,d,d,double[])"; return; }
                s_sample = (SampleFn)Delegate.CreateDelegate(typeof(SampleFn), m);
                Note = "bound to Hydro bridge v" + FoundVersion;
            }
            catch (Exception e) { Note = "bind failed: " + e.Message; }
        }

        /// <summary>What is under this point: open water or not, how warm, how
        /// deep. Returns false only if Hydro is absent or declined to answer -
        /// NOT if the point is dry land, which is an answer.
        ///
        /// This is separate from Evaporation below because the evaporation
        /// needs the air's humidity and the humidity is what the closure is
        /// solving for. Asking Hydro for the water and then solving breaks that
        /// circle; asking Hydro for an evaporation rate would not.</summary>
        internal static bool Water(double x, double y, double z,
                                    out bool isWater, out double waterTempC,
                                    out double depthM)
        {
            isWater = false; waterTempC = double.NaN; depthM = 0.0;
            Bind();
            if (s_sample == null) return false;
            var buf = new double[Fields];
            bool ok;
            try { ok = s_sample(x, y, z, buf); }
            catch (Exception e)
            { Note = "sample failed: " + e.Message; return false; }
            if (!ok) return false;
            isWater = buf[IsWater] >= 0.5;
            waterTempC = buf[TempC];
            depthM = buf[DepthM];
            return true;
        }

        /// <summary>Open water under this point, and the evaporation off it.
        /// Returns false if Hydro is absent or there is no water here.</summary>
        internal static bool Evaporation(double x, double y, double z,
                                          double airTempC, double airRh,
                                          double windSpeed10m,
                                          out double kgPerM2PerS,
                                          out double waterTempC,
                                          out double depthM)
        {
            kgPerM2PerS = 0.0; waterTempC = double.NaN; depthM = 0.0;
            Bind();
            if (s_sample == null) return false;
            var buf = new double[Fields];
            bool ok;
            try { ok = s_sample(x, y, z, buf); }
            catch (Exception e) { Note = "sample failed: " + e.Message; return false; }
            if (!ok || buf[IsWater] < 0.5) return false;
            depthM = buf[DepthM];
            waterTempC = buf[TempC];
            kgPerM2PerS = WeatherField.OpenWaterEvaporation(
                waterTempC, airTempC, airRh, windSpeed10m);
            return true;
        }

        internal static string Status()
        {
            Bind();
            return "water lookup: " + Note;
        }
    }
}
