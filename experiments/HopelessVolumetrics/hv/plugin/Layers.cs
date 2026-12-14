// Points the game's cloud layers at OUR textures, and hands the shader its
// parameters through the one float4 the engine lets a layer carry.
//
// Two patches, both prefixes, and they work as a pair:
//
//  1. MyRenderComponentPlanet.AddRenderObjects - runs first and has the
//     MyPlanet, so it records that planet's radii. Nothing else in the cloud
//     path knows them, and without them we cannot express an altitude in
//     metres above sea level.
//
//  2. MyRenderProxy.CreateRenderEntityCloudLayer - runs immediately after,
//     inside that same method, so "the planet we just recorded" is always the
//     right one. It rewrites the textures, the shell altitude and the colour.
//
// Color is a Vector4 the engine carries to the shader untouched. Vanilla used
// it as an RGB tint; our colour comes out of lighting, so we spend all four
// floats on parameters instead: (slabLo, slabHi, coverBias, density).
//
// Earthlike declares four cloud layers. We use the first and disable the rest
// by handing them a degenerate slab, which the shader discards on its first
// ray/sphere test. That is cheaper and far safer than skipping the engine's
// own call.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using VRageMath;
using HopelessVolumetrics;

namespace HopelessVolumetrics.Plugin
{
    internal static class Layers
    {
        internal static double SeaLevel;        // metres, planet AverageRadius
        internal static double MaxHill;         // metres, planet MaximumRadius
        internal static int Rewritten;
        internal static int Disabled;
        internal static bool Patched;
        static readonly Dictionary<uint, int> s_perParent = new Dictionary<uint, int>();

        // WHERE THE CLOUDS LIVE: wherever the physics says, in metres.
        //
        // This went through two wrong answers before this one. First fixed
        // metres out of the WMO low-etage table, which is an Earth number and
        // these are not Earth - a 1,800 m deck sat buried inside this
        // Earthlike's 7,200 m hills. Then fractions of the hill span, which at
        // least scaled, but still had no idea what a cloud is.
        //
        // The cloud base is the lifting condensation level of the airmass. It
        // does not care how tall the mountains are, which is exactly why real
        // cloud decks slice through mountains rather than draping over them.
        // The simulation computes it; this just places the proxy shell so the
        // shader can recover sea level from it on any planet.
        /// <summary>Centre of the planet the camera is near, in world metres.
        ///
        /// NOT YET POPULATED, and the shadow splice is gated on it. The cloud
        /// pass gets a planet transform because the cloud layer is an entity
        /// with a parent; the deferred light pass is a fullscreen pass with no
        /// entity at all, and the engine's frame constants carry no planet
        /// position - Frame.hlsli was checked and has nothing of the sort. So
        /// a cloud shadow in the light pass needs this number handed to it, and
        /// until something sets it a shadow would be computed about the origin
        /// and land in the wrong place.
        ///
        /// Filling it in means tracking which planet the camera is near and
        /// forcing the light shader to recompile when that changes - which is
        /// rare, because planets do not move. Said here rather than left as a
        /// silent zero.</summary>
        internal static VRageMath.Vector3D PlanetCentre
            = VRageMath.Vector3D.Zero;

        /// <summary>True when the shadow splice has everything it needs. While
        /// this is false the engine's light pass is left exactly as written,
        /// because a wrong shadow on every lit surface is far worse than
        /// none.</summary>
        internal static bool ShadowReady
        {
            get { return PlanetCentre != VRageMath.Vector3D.Zero; }
        }

        /// <summary>The offset the weather map was baked with, so a procedural
        /// cover recomputed in another pass lands on the same numbers. The
        /// generator solves it by bisection against the ISCCP cloud amount;
        /// this is that solved value.</summary>
        internal static double CoverOffset = 0.0;

        /// <summary>The planet's daily-mean surface temperature at the equator,
        /// C - the one number the whole temperature field is hung from.
        /// Synoptic.Temperature takes it and subtracts the pole-to-equator
        /// gradient, so every latitude follows from it. An Earthlike's sea-level
        /// equatorial mean is about 27 C; 22 is what this model used as its
        /// single fixed airmass and is kept as the default so nothing shifts
        /// without being asked.</summary>
        internal static double BaseSurfaceTempC = 22.0;

        internal static Sounding Airmass = Sounding.Standard(22.0, 14.0);

        /// <summary>The storm the current airmass supports, or one with
        /// Exists false. Rebuilt with the profile, never per frame.</summary>
        internal static Storm Storm = new Storm();

        /// <summary>Whether the current storm makes lightning, how often, and
        /// where the flash starts. Rebuilt with the storm.</summary>
        internal static Electrification.Flash Flash
            = new Electrification.Flash();

        /// <summary>How many airmass rebuilds were done, and how many were
        /// skipped because the sounding had not moved. Reported by
        /// /volumetrics so the saving is visible rather than assumed.</summary>
        internal static long s_rebuilds, s_skippedRebuilds;
        internal static CloudProfile Profile = CloudProfile.FromSounding(
            Sounding.Standard(22.0, 14.0), true);
        internal static WindProfile Wind = WindProfile.Default(9.0, 0.7);

        /// <summary>How far into the night the night profile represents.
        ///
        /// The stable layer deepens as the square root of time, so there is no
        /// single "night"; this is the pre-dawn state, which is when observed
        /// stratiform cloud and fog peak (Eastman and Warren 2014). The shader
        /// blends toward it on sun elevation, so dusk gets a partial version
        /// of it rather than a jump.</summary>
        internal static double NightHours = 8.0;

        /// <summary>Mean cloud cover, for the nocturnal cooling feedback: a
        /// cloudy night loses far less heat than a clear one. Taken from the
        /// weather map's own area-weighted mean.</summary>
        internal static double MeanCover = 0.64;

        /// <summary>The same airmass after a night of radiative cooling.</summary>
        internal static CloudProfile NightProfile = NightOf(
            Sounding.Standard(22.0, 14.0), WindProfile.Default(9.0, 0.7), true);

        internal static CloudProfile NightOf(Sounding day, WindProfile wind,
                                             bool maritime)
        {
            var n = new Nocturnal
            {
                WindSpeed = wind.At(10.0).Speed,   // near-surface wind
                Hours = NightHours,
                CloudCover = MeanCover
            };
            // The DECK-AWARE night. A night under an optically thick deck is
            // not a night with a stable boundary layer: the cloud top is doing
            // the radiating, not the ground, so the layer stays stirred and
            // DEEPENS instead of collapsing. Handing Apply the day's own cloud
            // profile is what lets it tell the two nights apart, and a broken
            // deck gets a blend rather than a switch.
            var dayDeck = CloudProfile.FromSounding(day, maritime);
            return CloudProfile.FromSounding(n.Apply(day, dayDeck), maritime);
        }

        /// <summary>Sea level used when FORMATTING the defines. The shader never
        /// receives it - it recovers each planet's own sea level from the layer
        /// scale - so this only has to be a positive number.</summary>
        internal const double NominalSeaLevel = 60000.0;

        /// <summary>Multiplier on the weather map's stored cloud fraction.
        ///
        /// 1.0 means "use the climatology as generated". It replaced an
        /// ADDITIVE bias of -0.55, which was wrong in kind and not just in
        /// value: the map's mip chain averages cloud fraction, and subtracting
        /// a constant before saturate() does not survive that averaging. From
        /// orbit the footprint averaged the map toward its own mean of 0.62 and
        /// 0.62 - 0.55 clamped to nothing, so the planet had no clouds at all
        /// from space. A multiplier commutes with the box filter and does not.</summary>
        internal static float CoverScale = 1.0f;

        /// <summary>Recompute the cloud from an airmass. One call changes the
        /// weather, because there is now exactly one thing that decides it.</summary>
        /// <summary>Whether the last airmass set was a maritime one. Kept
        /// because the weather bridge needs it: droplet number decides how much
        /// of a cloud's water gets to be rain, and SetAirmass was taking the
        /// flag and forgetting it.</summary>
        internal static bool IsMaritime;

        internal static void SetAirmass(Sounding s, bool maritime)
        {
            // SKIP THE REBUILD WHEN THE AIRMASS HAS NOT MATERIALLY MOVED.
            //
            // The three calls below are the expensive ones in this plugin:
            // a plume rise, a night profile and the upper decks. Weather.Tick
            // asks for them whenever the sun has moved a degree, and profiled
            // in David's world that was a 190 ms hitch every 22.5 seconds -
            // while the log printed an IDENTICAL answer every time: the same
            // peak lift to the metre, the same deck tops, the same optical
            // depth to two places, twenty times running.
            //
            // So the gate belongs on the INPUTS and not on the clock. These
            // five numbers are what the profile is a function of; a sounding
            // that matches the last one this closely cannot produce a
            // different cloud. The tolerances are not guessed: measured, the
            // geometry does not move at all inside them - the inversion pins
            // the base and the top - and the only sensitive one is the
            // temperature, where a twentieth of a kelvin moved the optical
            // depth by 1.4 per cent. Two hundredths keeps that under one, and
            // a hundredth of a kelvin against a diurnal range of ten or more
            // is far finer than the model resolves. test/Profile.cs measures
            // it rather than taking this comment's word.
            // Profile is a struct and always exists; s_rebuilds counts the
            // real ones, so a first call (count zero) always builds.
            if (s_rebuilds > 0 && maritime == IsMaritime
                && Math.Abs(s.SurfaceTemp - Airmass.SurfaceTemp) < 0.02
                && Math.Abs(s.SurfaceDewPoint - Airmass.SurfaceDewPoint) < 0.02
                && Math.Abs(s.InversionHeight - Airmass.InversionHeight) < 5.0
                && Math.Abs(s.InversionStrength - Airmass.InversionStrength) < 0.05
                && Math.Abs(s.EnvLapse - Airmass.EnvLapse) < 1e-5)
            {
                Airmass = s;             // keep the exact numbers for readers
                s_skippedRebuilds++;
                return;
            }

            Airmass = s;
            IsMaritime = maritime;
            s_rebuilds++;
            Profile = CloudProfile.FromSounding(s, maritime);
            NightProfile = NightOf(s, Wind, maritime);
            SetUpperDecks(SeaLevel > 1000.0 ? SeaLevel : NominalSeaLevel);

            // THE STORM THIS AIR WOULD RAISE. Behind the memo above on
            // purpose: it is a plume integration, measured at 1.8 ms, and
            // this project has already shipped one unbudgeted per-frame
            // simulation call. It runs only when the airmass has actually
            // moved, which is the same gate the cloud profile is behind.
            Storm = Storms.ForRender(s, maritime);
            // The typical wind is solved from Layers.Wind, which this rebuild
            // may have changed, so it has to be re-solved with it.
            WindTurbines.Invalidate();
            // And whether it is electrified. Behind the same memo: Assess
            // raises its own plume, so it costs what a raise costs.
            Flash = Electrification.ForRender(s, Storm, maritime);
        }

        /// <summary>Radius of the proxy shell for a planet.
        ///
        /// The shader inverts this to recover sea level:
        ///     seaRadius = layerScale - HV_CLOUD_TOP * (1 + HV_SHELL_MARGIN)
        /// so these two expressions must stay exact inverses of each other.
        /// Defines.FitShell is the single definition; this calls it rather
        /// than restating the arithmetic.</summary>
        /// <summary>The radius a cloud base is measured FROM on this planet.
        ///
        /// Not the average radius. A cloud base is a height above the ground,
        /// and on an Earthlike the ground runs 7,200 m above the average
        /// radius, so measuring from the average put the deck INSIDE the
        /// hills: logged as "slab 61000..61700 m" on a planet reaching
        /// 67,200 m, and reported from the game as clouds a couple of hundred
        /// feet overhead.
        ///
        /// This is the engine's own cloud datum, read from
        /// MyRenderComponentPlanet where it builds a layer's altitude as
        ///     mid + (MaximumRadius - mid) * RelativeAltitude,  mid = (Avg + Max)/2
        /// Using the same datum puts our deck on the same footing as the
        /// layers Keen places, while the height above it stays the lifting
        /// condensation level the simulation computed.</summary>
        internal static double GroundDatum(double sea, double maxHill)
        {
            return 0.5 * (sea + Math.Max(maxHill, sea));
        }

        /// <summary>The mid-level and high decks, from the same airmass.
        ///
        /// These were the largest single gap in the model: about forty per cent
        /// of the Earth's cloud area is above the boundary layer and none of it
        /// was drawn. See src/UpperCloud.cs for how they are formed and for the
        /// one scaling the small planet forces.</summary>
        internal static UpperDeck MidDeck;
        internal static UpperDeck HighDeck;

        /// <summary>Relative humidity of the upper troposphere, 0..1.
        ///
        /// Separate from FreeTropRh because they are different air. The free
        /// troposphere just above the boundary layer has subsided and is dry;
        /// the upper troposphere in disturbed flow carries the moisture that
        /// makes cirrus, and cirrus is observed over about 37 to 43% of the
        /// time (Mandija et al. 2024). 0.55 is what gives this airmass a
        /// cirrus deck at the observed optical depth; it is an input to the
        /// model, not a tuning constant inside it.</summary>
        internal static double UpperRh = UpperCloud.DefaultUpperRh;

        /// <summary>Peak synoptic ascent the planet's weather does, in metres,
        /// with an Earth-like residence time. Recomputed when the airmass or
        /// the planet changes.</summary>
        internal static double PeakLiftM = 2867.0;

        internal static void SetUpperDecks(double planetRadiusM)
        {
            try
            {
                // The logic lives in src/UpperCloud.ForPlanet so the offline
                // harness reads the same numbers. It used to live only here,
                // and the harness therefore drew the low deck alone.
                UpperCloud.ForPlanet(Airmass, planetRadiusM, UpperRh,
                                     out MidDeck, out HighDeck, out PeakLiftM);
                Log.Line(string.Format(
                    "upper decks: peak lift {0:F0} m; mid {1:F0}..{2:F0} m, "
                    + "{3:F1} C at top, tau {4:F2}; high {5:F0}..{6:F0} m, "
                    + "tau {7:F2}",
                    PeakLiftM, MidDeck.BaseM, MidDeck.TopM, MidDeck.TopTempC,
                    MidDeck.OpticalDepth, HighDeck.BaseM, HighDeck.TopM,
                    HighDeck.OpticalDepth));
            }
            catch (Exception e) { Log.Ex("Layers.SetUpperDecks", e); }
        }

        /// <summary>Top of everything the march has to cover, metres above the
        /// ground datum. The shell goes above this, and the shader recovers the
        /// datum by subtracting it - so this one number has to agree with
        /// HV_SLAB_HI exactly.</summary>
        internal static double SlabTop
        {
            get
            {
                // THE LOW DECK'S TOP IS NOT ITS CEILING any more: cells
                // overshoot it, the lid they grew under varies, and the top
                // itself is a layer rather than a surface. A march that stops
                // at Profile.TopM clips all three flat - which is the same
                // fault as the deck clipping its own cells, one level up.
                double depth = Math.Max(Profile.TopM - Profile.BaseM, 0.0);
                double t = CloudTop.MarchTopM(
                    Profile.TopM,
                    CloudTop.OvershootM(Profile.PeakW,
                                        Profile.InversionStrengthK),
                    CloudTop.InterfaceM(depth),
                    CloudTop.TopSpreadM(Profile.TopM) * 0.5);
                if (MidDeck.Exists && MidDeck.TopM > t) t = MidDeck.TopM;
                if (HighDeck.Exists && HighDeck.TopM > t) t = HighDeck.TopM;
                return t;
            }
        }

        internal static double ShellRadiusFor(double sea, double maxHill)
        {
            return Defines.FitShell(GroundDatum(sea, maxHill), Profile,
                                    SlabTop).ShellRadius;
        }

        internal static string TextureStem;     // absolute; the engine appends _cm / _alphamask

        internal static bool Apply(Harmony h)
        {
            if (Patched) return true;
            try
            {
                var rc = AccessTools.TypeByName("Sandbox.Game.Components.MyRenderComponentPlanet");
                var addRo = rc == null ? null : AccessTools.Method(rc, "AddRenderObjects");
                if (addRo != null)
                    h.Patch(addRo, new HarmonyMethod(
                        typeof(Layers).GetMethod("PlanetPrefix", BindingFlags.Static | BindingFlags.NonPublic)));
                else
                    Log.Line("WARNING: MyRenderComponentPlanet.AddRenderObjects not found; "
                             + "cloud altitudes will fall back to the shell-derived band.");

                var proxy = AccessTools.TypeByName("VRageRender.MyRenderProxy");
                var create = proxy == null ? null : AccessTools.Method(proxy, "CreateRenderEntityCloudLayer");
                if (create == null)
                {
                    Log.Line("ERROR: MyRenderProxy.CreateRenderEntityCloudLayer not found. "
                             + "Our textures will not be bound.");
                    return false;
                }
                h.Patch(create, new HarmonyMethod(
                    typeof(Layers).GetMethod("CloudPrefix", BindingFlags.Static | BindingFlags.NonPublic)));
                Patched = true;
                Log.Line("patched CreateRenderEntityCloudLayer" + (addRo != null ? " and AddRenderObjects" : ""));
                return true;
            }
            catch (Exception e) { Log.Ex("Layers.Apply", e); return false; }
        }

        /// <summary>Whether the body whose layers are being created now has
        /// clouds, and why. Set by PlanetPrefix, read by CloudPrefix.</summary>
        internal static bool BodyHasClouds = true;
        internal static string BodyCloudNote = "not asked yet";
        internal static long BodiesWithout;

        /// <summary>Ask the simulation whether this body has clouds.
        ///
        /// Everything about the body comes off the engine; the DECISION is
        /// CloudPresence's, which is in the engine-free half and checked by
        /// the suite. Anything that cannot be read falls back to "yes", so a
        /// planet this cannot interrogate behaves exactly as it did before
        /// rather than losing its sky.</summary>
        static bool DecideClouds(object planet, out string why)
        {
            why = "could not read the atmosphere; left as it was";
            try
            {
                var hasAtmo = AccessTools.PropertyGetter(planet.GetType(),
                                                         "HasAtmosphere");
                if (hasAtmo != null
                    && !Convert.ToBoolean(hasAtmo.Invoke(planet, null)))
                {
                    why = "the body has no atmosphere";
                    BodiesWithout++;
                    return false;
                }

                // The density multiplier, 1.0 being Earth's, off the planet's
                // own generator definition.
                double density = 1.0;
                var gen = AccessTools.PropertyGetter(planet.GetType(), "Generator");
                object g = gen == null ? null : gen.Invoke(planet, null);
                if (g != null)
                {
                    var atmoField = AccessTools.Field(g.GetType(), "Atmosphere");
                    object a = atmoField == null ? null : atmoField.GetValue(g);
                    if (a != null)
                    {
                        var dens = AccessTools.Field(a.GetType(), "Density");
                        if (dens != null)
                            density = Convert.ToDouble(dens.GetValue(a));
                    }
                }

                string note;
                bool yes = CloudPresence.HasClouds(
                    CloudPresence.PressureFromDensity(density),
                    Airmass.SurfaceTemp, Airmass.SurfaceDewPoint,
                    IsMaritime, out note);
                why = "density " + density.ToString("F2") + " of Earth's; " + note;
                if (!yes) BodiesWithout++;
                return yes;
            }
            catch (Exception e)
            {
                Log.Ex("Layers.DecideClouds", e);
                return true;          // never lose a sky to a reflection fault
            }
        }

        static void PlanetPrefix(object __instance)
        {
            try
            {
                var f = AccessTools.Field(__instance.GetType(), "m_planet");
                var planet = f == null ? null : f.GetValue(__instance);
                if (planet == null) return;
                var avg = AccessTools.PropertyGetter(planet.GetType(), "AverageRadius");
                var max = AccessTools.PropertyGetter(planet.GetType(), "MaximumRadius");
                if (avg == null || max == null) return;
                // Layers for one planet are created immediately after this, so
                // clearing here keeps the "first layer wins" rule correct when a
                // planet's render objects are rebuilt. Without this the counter
                // persists and the real layer gets disabled as if it were a repeat.
                s_perParent.Clear();
                SeaLevel = Convert.ToDouble(avg.Invoke(planet, null));
                MaxHill = Convert.ToDouble(max.Invoke(planet, null));

                // DOES THIS BODY HAVE CLOUDS AT ALL? Decided here, once per
                // planet, because the cloud layers for it are created in the
                // very next breath and this is the only place that has the
                // MyPlanet to ask.
                BodyHasClouds = DecideClouds(planet, out BodyCloudNote);

                Log.Line(string.Format(
                    "planet radii: sea level {0:F0} m, max hill {1:F0} m;"
                    + " clouds {2}", SeaLevel, MaxHill,
                    (BodyHasClouds ? "YES - " : "NONE - ") + BodyCloudNote));
            }
            catch (Exception e) { Log.Ex("Layers.PlanetPrefix", e); }
        }

        // Argument order verified from the method signature in VRage.Render.dll:
        // (parentId, debugName, model, textures, centerPoint, altitude,
        //  minScaledAltitude, scalingEnabled, fadeOutStart, fadeOutEnd,
        //  applyFogRelativeDistance, maxPlanetHillRadius, rotationAxis,
        //  angularVelocity, initialRotation, color, fadeIn)
        static void CloudPrefix(uint __0, ref List<string> __3, ref double __5,
                                ref double __8, ref double __9, ref Vector4 __15)
        {
            try
            {
                int n;
                s_perParent.TryGetValue(__0, out n);
                s_perParent[__0] = n + 1;

                // A BODY WITH NO CLOUDS GETS NO LAYER AT ALL. Zeroing W makes
                // the engine skip it outright - no draw, no pixel shader, no
                // bound textures - which is the same mechanism the spare
                // Earthlike layers use below, and is why this costs nothing
                // rather than costing a discarded raymarch.
                if (!BodyHasClouds)
                {
                    __15 = Vector4.Zero;
                    Disabled++;
                    if (n == 0)
                        Log.Line("no clouds on this body: " + BodyCloudNote);
                    return;
                }

                if (n > 0)
                {
                    // The engine skips a layer outright when its Color.W is zero
                    // (MyCloudRenderer::Render, IL_375DF), so the spare Earthlike
                    // layers cost nothing at all - no draw, no pixel shader, no
                    // discard. Better than the shader-side test this replaces.
                    __15 = Vector4.Zero;
                    Disabled++;
                    return;
                }

                double sea = SeaLevel > 1000.0 ? SeaLevel : (MaxHill > 1000.0 ? MaxHill / 1.12 : 0.0);
                if (sea <= 1000.0)
                {
                    Log.Line("WARNING: no planet radius recorded; leaving this layer alone.");
                    return;
                }

                if (TextureStem != null)
                {
                    __3 = new List<string> { TextureStem };
                }
                __5 = ShellRadiusFor(sea, MaxHill);   // the proxy shell
                __8 = 1e9; __9 = 1e9;                 // never fade this layer out
                // Color is NOT a parameter channel: the engine multiplies it by
                // the fade and by CloudsIntensityMultiplier before the shader
                // sees it. All it has to do now is be non-zero in W, or the
                // engine skips the layer. The real numbers go in as #defines.
                __15 = Vector4.One;
                Rewritten++;
                double groundR = __5 - SlabTop * (1.0 + Defines.ShellMargin);
                double rLo = groundR + Profile.BaseM, rHi = groundR + Profile.TopM;
                // Logged against BOTH datums on purpose. Quoting only "above
                // sea level" is what hid the fault: 1000..1700 m above sea
                // level reads as a perfectly ordinary cloud deck, and says
                // nothing about the deck being buried in 7,200 m hills.
                Log.Line(string.Format(
                    "cloud layer rewritten: shell {0:F0} m, slab {1:F0}..{2:F0} m "
                    + "({3:F0}..{4:F0} m above the ground datum {5:F0} m; "
                    + "{6:F0}..{7:F0} m above average radius; hill span {8:F0} m), "
                    + "textures -> {9}",
                    __5, rLo, rHi, rLo - groundR, rHi - groundR, groundR,
                    rLo - sea, rHi - sea, MaxHill - sea,
                    TextureStem ?? "(unchanged)"));
                if (rLo < MaxHill)
                    Log.Line(string.Format(
                        "  note: peaks reach {0:F0} m, so the highest {1:F0} m of "
                        + "terrain breaks through the deck - which is what mountains do",
                        MaxHill, MaxHill - rLo));
            }
            catch (Exception e) { Log.Ex("Layers.CloudPrefix", e); }
        }

        internal static string FindTextures()
        {
            try
            {
                var dir = Path.Combine(Log.Folder, "textures");
                var stem = Path.Combine(dir, "hv_clouds.dds");
                var cm = Path.Combine(dir, "hv_clouds_cm.dds");
                var am = Path.Combine(dir, "hv_clouds_alphamask.dds");
                if (File.Exists(cm) && File.Exists(am)) { TextureStem = stem; return stem; }
                Log.Line("ERROR: textures missing. Expected " + cm + " and " + am);
                return null;
            }
            catch (Exception e) { Log.Ex("Layers.FindTextures", e); return null; }
        }
    }
}
