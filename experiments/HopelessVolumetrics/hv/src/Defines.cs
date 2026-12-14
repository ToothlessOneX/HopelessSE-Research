// Defines.cs - the single place where the simulation becomes shader numbers.
//
// WHY THIS FILE EXISTS
//
// The renderer used to carry its own idea of what a cloud is: a hand-made
// vertical gradient, a cloud top picked by a lerp, and an extinction constant
// (0.055) that I tuned until a screenshot looked acceptable. All three were
// inventions. The simulation in Thermo/Parcel/CloudProfile now says what the
// cloud actually is, and this file is the only translation step between them.
//
// Nothing here decides anything. It formats. If a number in the shader looks
// wrong, the fault is in the physics or in the airmass fed to it, and that is
// the point: there is now one place to be wrong, not two.
//
// Both consumers read this same output, so they cannot drift:
//   - the plugin, which injects these as #defines at shader compile time
//   - the CPU reference renderer, which parses them to reproduce the sky
//     without launching the game
//
// ASCII only, no dependencies, no game types.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace HopelessVolumetrics
{
    public struct ShellFit
    {
        public double SeaRadius;    // m, the radius cloud base is measured FROM
        public double ShellRadius;  // m, radius of the proxy sphere we render on
        public double BaseFrac;     // cloud base as a fraction of ShellRadius
        public double TopFrac;      // cloud top likewise
    }

    public static class Defines
    {
        // The proxy shell has to fully contain the cloud, with enough room that
        // a ray entering near the horizon still starts outside the slab. 6% of
        // the cloud top proved sufficient at every camera height tested; it is
        // margin, not tuning, because nothing about the image depends on it.
        public const double ShellMargin = 0.06;

        /// <summary>Place the proxy shell for a planet.
        ///
        /// `groundRadius` is the radius the cloud base is measured FROM, and
        /// it is NOT the planet's average radius. Cloud base is a height above
        /// the GROUND the air is sitting on - that is why meteorology quotes
        /// it above ground level - and on a Space Engineers Earthlike the
        /// ground is nowhere near the average radius: hills span 7,200 m above
        /// it. Measuring from the average radius put a 1,000 m deck at 61,000 m
        /// on a planet whose terrain reaches 67,200 m, so the clouds sat inside
        /// the hills and a player standing at 900 m had them a hundred metres
        /// over his head.
        ///
        /// The engine's own datum for cloud layers, read from
        /// MyRenderComponentPlanet: (AverageRadius + MaximumRadius) / 2.</summary>
        public static ShellFit FitShell(double groundRadius, CloudProfile cp)
        {
            return FitShell(groundRadius, cp, 0.0);
        }

        /// <summary>Place the proxy shell so it encloses the WHOLE STACK.
        ///
        /// The shell has to be above everything the march will draw, and with
        /// cirrus in the stack that is twelve kilometres up rather than two.
        /// The shader inverts this to recover the ground datum, so slabTopM
        /// must be the same number the defines carry as HV_SLAB_HI or the
        /// altitudes in the march are all wrong by the difference - and wrong
        /// altitudes mean the decks appear at the wrong heights, which is
        /// exactly the fault that once put the boundary-layer deck a couple of
        /// hundred feet above David's head.</summary>
        public static ShellFit FitShell(double groundRadius, CloudProfile cp,
                                        double slabTopM)
        {
            ShellFit f;
            f.SeaRadius = groundRadius;
            double topAlt = Math.Max(Math.Max(cp.TopM, slabTopM), 1.0);
            // The shader inverts exactly this to recover the ground datum, so
            // the form of this line is load-bearing, not just its value.
            f.ShellRadius = groundRadius + topAlt * (1.0 + ShellMargin);
            f.BaseFrac = (groundRadius + cp.BaseM) / f.ShellRadius;
            f.TopFrac = (groundRadius + topAlt) / f.ShellRadius;
            return f;
        }

        static string N(double v)
        {
            // Round-trippable, invariant, and always with a decimal point so
            // HLSL never silently treats one of these as an integer.
            string s = v.ToString("R", CultureInfo.InvariantCulture);
            if (s.IndexOf('.') < 0 && s.IndexOf('E') < 0 && s.IndexOf('e') < 0)
                s += ".0";
            return s;
        }

        /// <summary>Every shader constant that the simulation owns.
        ///
        /// Two complete cloud profiles go out, not one: the daytime sky and
        /// the sky the same airmass becomes after a night of radiative
        /// cooling. The shader blends between them on the local sun elevation,
        /// which the engine already hands it as the directional light vector.
        ///
        /// It has to work this way because these are COMPILE-TIME constants -
        /// the shader is spliced and compiled once - so the diurnal cycle
        /// cannot be recomputed per frame on the CPU and pushed in. Sending
        /// both ends and interpolating is what fits through that constraint.</summary>
        public static List<KeyValuePair<string, string>> Build(
            double groundRadius, CloudProfile cp, WindProfile wind)
        {
            return Build(groundRadius, cp, cp, wind);
        }

        /// <summary>Area fractions of the sky each deck covers, from ISCCP's
        /// cloud-type table (Rossow and Schiffer 1999, Table 5, daytime, ice
        /// plus liquid):
        ///
        ///     low    cumulus 12.5 + stratocumulus 12.1 + stratus 1.9 = 26.5%
        ///     middle altocumulus 9.3 + altostratus 7.8 + nimbostratus 2.1 = 19.2%
        ///     high   cirrus 13.2 + cirrostratus 5.8 + deep convection 2.6 = 21.6%
        ///
        /// These are how the mid and high decks get their coverage WITHOUT a
        /// new texture channel. The weather map's stored coverage is a measure
        /// of how much lifting a place is getting, and the three cloud families
        /// need progressively more of it: a subsiding subtropical high gets
        /// stratocumulus and nothing else, a frontal zone gets all three
        /// stacked. So each deck reads the same map through its own threshold,
        /// and the thresholds are whatever reproduces the observed area
        /// fractions. One measurement each, and no format change.
        ///
        /// Cirrus is the exception to the ordering: it is MORE widespread than
        /// mid-level cloud despite needing air that is harder to saturate,
        /// because it streams out far ahead of a front where nothing below it
        /// is cloudy at all. Its threshold is therefore lower than the
        /// mid-level one, which is what the area fractions say.</summary>
        public const double LowSkyFraction = 0.265;
        public const double MidSkyFraction = 0.192;
        public const double HighSkyFraction = 0.216;

        /// <summary>Each deck's share of the calibrated total coverage.
        ///
        /// THE OVERLAP IS INVERTED, which is the whole of this. ISCCP assigns
        /// each pixel the type of its TOPMOST cloud, so its 26.5 per cent for
        /// low cloud is the fraction of sky where low cloud is what a
        /// satellite SEES - not the fraction where low cloud exists. Low cloud
        /// under a cirrus sheet is still there.
        ///
        /// LowShare used to be 1.0 for that reason, and that is the other
        /// extreme and also wrong: it says low cloud exists everywhere any
        /// cloud does, which would mean cirrus never occurs over clear air.
        /// Measured, it put 67 per cent of the planet's disc under saturated
        /// white low cloud - the low deck alone painting the entire calibrated
        /// total.
        ///
        /// The renderer composites the decks by RANDOM OVERLAP,
        /// frac = 1 - prod(1 - f). So invert that, with the same assumption,
        /// to get the amounts which - composited the way this renderer
        /// composites - reproduce what ISCCP observed:
        ///
        ///     h = H
        ///     m = M / (1 - h)
        ///     l = L / ((1 - m)(1 - h))
        ///
        /// From ISCCP's 26.5 / 19.2 / 21.6 that gives TRUE amounts of
        /// 0.448 / 0.245 / 0.216, and checking the inversion: those give
        /// topmost-low 0.2650, topmost-mid 0.1920, topmost-high 0.2160 and a
        /// total of 0.6730 against ISCCP's 0.676. Exact, to the printed digits.
        ///
        /// AND THE LOW NUMBER IS INDEPENDENTLY OBSERVED. Layer-based detection
        /// from CALIPSO and CloudSat - which counts a column toward every layer
        /// in it, overlapped or not - puts low cloud at 44 per cent over ocean
        /// and 23 per cent over land, and finds about 30 per cent of low cloud
        /// overlapped by high cloud. The inversion's 0.448 lands on the ocean
        /// value; a global mean weighted 71/29 ocean to land would be nearer
        /// 0.38, so this sits at the maritime end of the observed range.
        ///
        /// THE ASSUMPTION, said plainly: that same work finds random overlap
        /// does NOT hold in general - underestimating over the oceans,
        /// overestimating over tropical and subtropical land. So these are not
        /// nature's amounts. They are the amounts that are self-consistent with
        /// how this renderer stacks its decks, which is the thing that has to
        /// be true for the composited sky to match the observation.
        ///
        /// It is a MULTIPLIER and not a threshold, in every deck. A threshold
        /// cannot select a fraction of this coverage field, which is
        /// deliberately bimodal: cutting the low deck to 39 per cent of itself
        /// with a threshold once made the clouds come back as RECTANGLES about
        /// one weather-map texel across, because the cut selected only the top
        /// slice of the noise and the map's own texels dominated what
        /// survived.</summary>
        public static double LowTrueFraction
        {
            get
            {
                double h = HighSkyFraction;
                double m = MidSkyFraction / Math.Max(1.0 - h, 1e-6);
                return LowSkyFraction
                     / Math.Max((1.0 - m) * (1.0 - h), 1e-6);
            }
        }

        public static double MidTrueFraction
        {
            get
            {
                return MidSkyFraction
                     / Math.Max(1.0 - HighSkyFraction, 1e-6);
            }
        }

        public static double HighTrueFraction { get { return HighSkyFraction; } }

        /// <summary>Observed low-cloud amount from layer-based detection, which
        /// counts overlapped cloud: 44 per cent over ocean, 23 over land.</summary>
        public const double ObservedLowOverOcean = 0.44;
        public const double ObservedLowOverLand = 0.23;

        public static double LowShare
        { get { return LowTrueFraction / CloudField.IsccpCloudAmount; } }
        public static double MidShare
        { get { return MidTrueFraction / CloudField.IsccpCloudAmount; } }
        public static double HighShare
        { get { return HighTrueFraction / CloudField.IsccpCloudAmount; } }

        public static List<KeyValuePair<string, string>> Build(
            double groundRadius, CloudProfile day, CloudProfile night,
            WindProfile wind)
        {
            return Build(groundRadius, day, night, wind,
                         new UpperDeck(), new UpperDeck());
        }

        public static List<KeyValuePair<string, string>> Build(
            double groundRadius, CloudProfile day, CloudProfile night,
            WindProfile wind, UpperDeck mid, UpperDeck high)
        {
            return Build(groundRadius, day, night, wind, mid, high,
                         Synoptic.Earthlike());
        }

        public static List<KeyValuePair<string, string>> Build(
            double groundRadius, CloudProfile day, CloudProfile night,
            WindProfile wind, UpperDeck mid, UpperDeck high, Synoptic syn)
        {
            return Build(groundRadius, day, night, wind, mid, high, syn,
                         new Storm());
        }

        public static List<KeyValuePair<string, string>> Build(
            double groundRadius, CloudProfile day, CloudProfile night,
            WindProfile wind, UpperDeck mid, UpperDeck high, Synoptic syn,
            Storm storm)
        {
            return Build(groundRadius, day, night, wind, mid, high, syn, storm,
                         new Electrification.Flash());
        }

        public static List<KeyValuePair<string, string>> Build(
            double groundRadius, CloudProfile day, CloudProfile night,
            WindProfile wind, UpperDeck mid, UpperDeck high, Synoptic syn,
            Storm storm, Electrification.Flash flash)
        {
            CloudProfile cp = day;
            var d = new List<KeyValuePair<string, string>>();
            Action<string, double> put = delegate(string k, double v)
                { d.Add(new KeyValuePair<string, string>(k, N(v))); };

            // Sea level is NOT sent: the shader recovers it from the layer
            // scale, because one compiled shader has to serve every planet.
            // groundRadius is deliberately unused in the emitted set: the
            // shader recovers it from the layer scale. It stays a parameter because
            // FitShell needs it and because a caller that has one should not
            // have to find out that it is not wanted.
            put("HV_SHELL_MARGIN", ShellMargin);
            put("HV_LOW_COVER", LowShare);

            put("HV_CLOUD_BASE", cp.BaseM);
            put("HV_CLOUD_TOP", cp.TopM);
            put("HV_LWC_SLOPE", cp.LwcSlope);
            put("HV_ENTRAIN", cp.EntrainFrac);
            put("HV_ENTRAIN_SCALE", cp.EntrainScaleM);
            // The droplet radius is no longer a constant the renderer is told;
            // it is derived per sample from the water that is there, on the
            // droplet population the air carries. So the shader needs the
            // aerosol and the thresholds, not a size.
            put("HV_DROPLET_N", cp.DropletNumber);
            put("HV_LWC_CAP", Math.Min(cp.RainoutLwc, CloudProfile.ObservedMaxLwc));
            put("HV_FREEZING", cp.FreezingM);
            put("HV_ICE_RADIUS", CloudProfile.IceRadius);
            put("HV_R_EFF_RATIO", CloudProfile.EffectiveToVolumeRadius);
            put("HV_EFF_RADIUS", cp.EffRadiusM);   // representative, for fallbacks

            // How cumuliform this cloud is. The renderer needs it because the
            // SHAPE of a cloud is not a style choice: air that stayed under
            // the lid spreads into a sheet with a flat top, air that broke
            // through builds a dome. Without it every sky is an extruded slab.
            put("HV_CUMULIFORM", cp.Cumuliform);

            // The same airmass after a night of radiative cooling. The deep
            // mixed layer has collapsed into a shallow stable layer, so the
            // convective deck has nothing feeding it; the surface has cooled
            // toward its dew point, so any cloud that remains sits lower.
            put("HV_NIGHT_BASE", night.BaseM);
            put("HV_NIGHT_TOP", night.TopM);
            put("HV_NIGHT_LWC_SLOPE", night.LwcSlope);
            put("HV_NIGHT_ENTRAIN", night.EntrainFrac);
            put("HV_NIGHT_ENTRAIN_SCALE", night.EntrainScaleM);
            put("HV_NIGHT_CUMULIFORM", night.Cumuliform);
            put("HV_NIGHT_DROPLET_N", night.DropletNumber);
            put("HV_NIGHT_LWC_CAP",
                Math.Min(night.RainoutLwc, CloudProfile.ObservedMaxLwc));
            // Zero depth means the night sky is simply clear.
            put("HV_NIGHT_HAS_CLOUD", night.TopM - night.BaseM > 1.0 ? 1.0 : 0.0);

            put("HV_WIND_SPEED", wind.GeostrophicSpeed);
            put("HV_WIND_DIR", wind.GeostrophicDirection);
            put("HV_WIND_VEER", wind.SurfaceVeer);
            put("HV_EKMAN_DEPTH", wind.EkmanDepth);
            // The shear above the friction layer, and the height the jet is
            // reached at. Without these the shader's wind stopped changing at
            // 1 km and cirrus rode a cumulus deck's wind.
            put("HV_WIND_SHEAR", wind.ThermalShear);
            put("HV_TROPOPAUSE", wind.TropopauseM);

            // THE JET, so the shader can compute a wind that varies with
            // POSITION and not only with height. Without these the shader has
            // one wind vector for the whole planet, every level slides as a
            // rigid sheet, and a cloud field can never stretch along shear or
            // gather where the flow converges - which is most of what
            // advection is.
            //
            // These are the same numbers Synoptic uses, so the shader computes
            // the same field the simulation does rather than an imitation of
            // it, and test/Bridge.cs checks the two against each other point
            // by point the way it already does for the Ekman spiral.
            put("HV_JET_SPEED", syn.JetSpeed);
            put("HV_JET_LAT", syn.JetLatitude);
            put("HV_JET_WIDTH", syn.JetWidth);
            put("HV_WAVE_N", syn.WaveNumber);
            put("HV_WAVE_AMP", syn.WaveAmplitude);
            put("HV_JET_PHASE", syn.Phase);
            put("HV_PHASE_TILT", syn.PhaseTiltPerDegree);

            // THE LIFE CYCLE. src/CloudLife.cs has modelled growing, mature
            // and dissipating cells since before the renderer existed, with
            // eleven tests on it, and the shader never called it - so the sky
            // carried the same pattern around forever and no cloud ever formed
            // or died. With the wind set to zero it was a photograph.
            //
            // Two numbers carry it. The SPACING is derived: cells of the
            // modal width covering a fraction f of the sky sit on a lattice of
            // pitch w/sqrt(f), because the area per cell is w^2/f. The
            // LIFETIME is Cell.LifetimeForDepth of this deck's own depth, so a
            // shallow cumulus dies in ten minutes and a deep one takes an
            // hour - which is what that function was written to say.
            double cover = Math.Min(Math.Max(LowShare
                               * CloudField.IsccpCloudAmount, 0.02), 1.0);
            put("HV_CELL_METRES", CloudSize.SpacingM(cover));
            put("HV_CELL_LIFE", Cell.LifetimeForDepth(cp.TopM - cp.BaseM));

            // THE MID-LEVEL DECK. Altocumulus and altostratus: a thin liquid
            // layer at the level the frontal ascent most exceeds what
            // saturation needs, with its condensate PEAKING AT THE TOP rather
            // than at the base, because it is filled from a base aloft and
            // driven by cooling at its own top. Nine of Carey's twelve
            // measured profiles put the peak in the upper half of the layer.
            // WHAT BREAKS THE TWO PLANES. The deck's base and top came from
            // one airmass, so without these every cloud in the sky shared
            // both of them - flat tops and flat bottoms, which is exactly
            // what it looked like.
            double deckDepth = Math.Max(cp.TopM - cp.BaseM, 0.0);
            double overshoot = CloudTop.OvershootM(cp.PeakW,
                                   cp.InversionStrengthK);
            double eil = CloudTop.InterfaceM(deckDepth);
            put("HV_OVERSHOOT", overshoot);
            put("HV_EIL", eil);
            put("HV_BASE_SPREAD", CloudTop.BaseSpreadM());
            // And the LID ITSELF IS NOT A PLANE: mixed ground heats unevenly,
            // the boundary layer grows as the square root of the heat it has
            // taken, so its depth varies by a tenth across a field. For a
            // capped deck this is the term that matters.
            put("HV_TOP_SPREAD", CloudTop.TopSpreadM(cp.TopM));

            put("HV_MID_BASE", mid.Exists ? mid.BaseM : 0.0);
            put("HV_MID_TOP", mid.Exists ? mid.TopM : 0.0);
            put("HV_MID_LWC", mid.PeakCondensate);
            put("HV_MID_RADIUS", mid.EffRadiusM);
            put("HV_MID_COVER", MidShare);

            // THE HIGH DECK. Cirrus: ice, a kilometre and a half thick near the
            // tropopause, at an optical depth of a few tenths. A veil, not a
            // cloud - which is why its condensate is given in thousandths of a
            // gram per cubic metre and its radius is an ice-crystal radius.
            put("HV_HIGH_BASE", high.Exists ? high.BaseM : 0.0);
            put("HV_HIGH_TOP", high.Exists ? high.TopM : 0.0);
            put("HV_HIGH_IWC", high.PeakCondensate);
            put("HV_HIGH_RADIUS", high.EffRadiusM);
            put("HV_HIGH_COVER", HighShare);
            put("HV_RHO_ICE", Thermo.RhoIce);

            // THE STORM, which the renderer has never been told about.
            //
            // Storm.cs has computed all of this since before this file carried
            // a single convective number, and nothing referenced it - not one
            // other file in the simulation, and none of the 57 defines. So the
            // sky could draw a 520 m boundary-layer deck and nothing else: no
            // tower, no anvil, no gust front, on a planet whose physics knew
            // the height of all three.
            //
            // Nothing is decided here, as everywhere else in this file. The
            // caller raises the storm from the airmass it already has, through
            // Storms.ForRender, and this formats it.
            bool hasStorm = storm.Exists;
            put("HV_STORM", hasStorm ? 1.0 : 0.0);
            put("HV_STORM_BASE", hasStorm ? storm.BaseM : 0.0);
            put("HV_STORM_TOP", hasStorm ? storm.TopM : 0.0);
            // The level the outflow spreads at: the anvil's altitude, and the
            // height the overshooting top is measured ABOVE.
            put("HV_STORM_NEUTRAL", hasStorm ? storm.NeutralM : 0.0);
            put("HV_STORM_OVERSHOOT", hasStorm ? storm.OvershootM : 0.0);
            put("HV_STORM_CORE_R", hasStorm ? storm.CoreRadiusM : 0.0);
            put("HV_STORM_ANVIL_R", hasStorm ? storm.AnvilRadiusM : 0.0);
            put("HV_STORM_ANVIL_THICK", hasStorm ? storm.AnvilThicknessM : 0.0);
            put("HV_STORM_PEAK_W", hasStorm ? storm.PeakUpdraft : 0.0);
            // The shelf cloud rides the cold pool's head, so its altitude is
            // the pool's depth and its radius grows at the gust-front speed.
            put("HV_STORM_COLD_DEPTH", hasStorm ? storm.ColdPoolDepthM : 0.0);
            put("HV_STORM_GUST", hasStorm ? storm.GustFrontSpeed : 0.0);
            put("HV_STORM_RAIN_R", hasStorm ? storm.RainFootprintM : 0.0);
            put("HV_STORM_LIFE", hasStorm ? storm.LifetimeSeconds : 0.0);
            // HOW FAR APART THEY STAND, and it is an output rather than a
            // spacing anyone chose. A cell gathers its inflow over its own
            // lifetime at its own gust-front speed, so two cells closer than
            // that are competing for the same air. Storms.InflowLimitedRadius
            // is exactly that reach.
            put("HV_STORM_SPACING",
                hasStorm ? Math.Max(Storms.InflowLimitedRadius(storm), 1.0)
                         : 1.0);

            // LIGHTNING. Electrification.cs has computed the flash rate, the
            // charging zone and where a flash starts for as long as it has
            // existed; it feeds Forecast and WeatherField, and never the
            // shader. A storm that cannot be seen to flash is a grey cloud.
            bool sparks = hasStorm && flash.Electrified && flash.PerMinute > 0.0;
            put("HV_FLASH", sparks ? 1.0 : 0.0);
            put("HV_FLASH_RATE", sparks ? flash.PerMinute : 0.0);
            // Where the leader starts: the top of the charging zone, where the
            // runaway threshold is lowest because the air is thinnest.
            put("HV_FLASH_M",
                sparks && !double.IsNaN(flash.InitiationM) ? flash.InitiationM
                                                           : 0.0);
            put("HV_FLASH_ZONE", sparks ? flash.ZoneDepthM : 0.0);
            put("HV_FLASH_SECONDS", Electrification.FlashSeconds);

            // The slab the march has to cover now spans every deck, so it is
            // the lowest base to the highest top rather than the one deck's.
            double slabLo = cp.BaseM;
            double slabHi = cp.TopM;
            if (night.TopM > night.BaseM) { slabLo = Math.Min(slabLo, night.BaseM); }
            if (mid.Exists) { slabLo = Math.Min(slabLo, mid.BaseM); slabHi = Math.Max(slabHi, mid.TopM); }
            if (high.Exists) { slabLo = Math.Min(slabLo, high.BaseM); slabHi = Math.Max(slabHi, high.TopM); }
            // AND THE SLAB HAS TO REACH THE STORM, which is the same trap the
            // overshooting cloud top fell into one level down: a top the march
            // never reaches is clipped flat by the shell instead of by the
            // physics. A 13.8 km tower through a 12.2 km slab is a cumulonimbus
            // with its head cut off.
            if (hasStorm)
            {
                slabLo = Math.Min(slabLo, storm.ColdPoolDepthM > 0.0
                                          ? Math.Min(storm.BaseM, storm.ColdPoolDepthM)
                                          : storm.BaseM);
                slabHi = Math.Max(slabHi, storm.TopM);
            }
            put("HV_SLAB_LO", slabLo);
            put("HV_SLAB_HI", slabHi);
            // The thinnest deck in the stack, so the march can be stopped from
            // stepping straight over it. A 200 m altocumulus inside an 11 km
            // slab is invisible to a step sized for the slab.
            double thinnest = Math.Max(cp.TopM - cp.BaseM, 1.0);
            if (mid.Exists) thinnest = Math.Min(thinnest, mid.DepthM);
            if (high.Exists) thinnest = Math.Min(thinnest, high.DepthM);
            put("HV_THINNEST_DECK", Math.Max(thinnest, 25.0));
            return d;
        }

        /// <summary>The same set as HLSL text, for injection or for the CPU model.</summary>
        public static string ToHlsl(double groundRadius, CloudProfile cp,
                                    WindProfile wind)
        {
            return ToHlsl(groundRadius, cp, cp, wind);
        }

        public static string ToHlsl(double groundRadius, CloudProfile day,
                                    CloudProfile night, WindProfile wind)
        {
            return ToHlsl(groundRadius, day, night, wind,
                          new UpperDeck(), new UpperDeck());
        }

        public static string ToHlsl(double groundRadius, CloudProfile day,
                                    CloudProfile night, WindProfile wind,
                                    UpperDeck mid, UpperDeck high)
        {
            return ToHlsl(groundRadius, day, night, wind, mid, high, new Storm());
        }

        public static string ToHlsl(double groundRadius, CloudProfile day,
                                    CloudProfile night, WindProfile wind,
                                    UpperDeck mid, UpperDeck high, Storm storm)
        {
            return ToHlsl(groundRadius, day, night, wind, mid, high, storm,
                          new Electrification.Flash());
        }

        public static string ToHlsl(double groundRadius, CloudProfile day,
                                    CloudProfile night, WindProfile wind,
                                    UpperDeck mid, UpperDeck high, Storm storm,
                                    Electrification.Flash flash)
        {
            var sb = new System.Text.StringBuilder();
            // Synoptic.Earthlike(), NOT new Synoptic(): the six-argument Build
            // above supplies it and an empty one emits a jet of zero speed.
            // Writing `new Synoptic()` here silently flattened the jet
            // everywhere and test/Bridge.cs caught it at 30 m/s of error.
            foreach (var kv in Build(groundRadius, day, night, wind, mid, high,
                                     Synoptic.Earthlike(), storm, flash))
                sb.Append("#define ").Append(kv.Key).Append(' ')
                  .Append(kv.Value).Append('\n');
            return sb.ToString();
        }
    }
}
