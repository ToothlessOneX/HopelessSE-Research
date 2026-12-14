using System;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
using VRageMath;
using VRage.Game.ModAPI;
using Sandbox.ModAPI;

namespace HopelessFathom
{
    /// <summary>
    /// *** THE STAR THE PLAYER CAN ACTUALLY SEE. ***
    ///
    /// Everything that makes water read as water in a still frame comes off the sun: the glitter
    /// path, the Fresnel rim at grazing angles, the colour split between the lit face of a swell
    /// and its shadowed back, and whether any of it should be there at all at midnight. Until
    /// 2026-10-03 this mod had ONE line of sun code, wrapped in a try/catch, with a comment saying
    /// the call was UNTESTED against the script whitelist and that a throw would leave a highlight
    /// that does not track the sun. That was the last unknown in the whole mod.
    ///
    /// It is no longer unknown. IT WAS MEASURED, out of the game's own whitelist registration.
    ///
    /// === WHAT THE WHITELIST ACTUALLY SAYS ===
    ///
    /// `SpaceEngineers.Game.MySpaceGameDefaultIlChecker` builds the script whitelist at startup
    /// through `IMyWhitelistBatch`, and it only ever calls three methods: AllowNamespaceOfTypes,
    /// AllowTypes, AllowMembers. THERE IS NO DENY CALL AND NO DENY LIST -- the checker is
    /// allow-only, so a namespace allowance is the whole story for every type inside it.
    /// `MyWhitelistTarget`: None=0, ModApi=1, Ingame=2, Both=3. A mod is ModApi.
    ///
    /// Allowed for ModApi, among others:  Sandbox.Game           <-- THIS ONE
    ///                                    Sandbox.Game.Entities
    ///                                    Sandbox.Game.WorldEnvironment
    ///                                    Sandbox.Definitions
    ///                                    VRage.Game
    /// And NOT allowed, not at any target:  Sandbox.Game.World
    ///                                      Sandbox.Game.Entities.Character
    ///
    /// `MyVisualScriptLogicProvider` is declared in namespace `Sandbox.Game`. So GetSunDirection
    /// is whitelisted, and so are SunRotationGetDayLength, SunRotationGetCurrentTime and
    /// IsOnDarkSide beside it.
    ///
    /// I did not take that decode on trust. It has to reproduce the four cases this project had
    /// already measured by in-game compile, and it does, 4 for 4:
    ///
    ///     MyPlanet              ALLOWED   <- Sandbox.Game.Entities is in the allow list
    ///     MyDefinitionManager   ALLOWED   <- Sandbox.Definitions is in the allow list
    ///     MySession             PROHIBITED<- Sandbox.Game.World is absent
    ///     MyCharacter           PROHIBITED<- Sandbox.Game.Entities.Character is absent
    ///
    /// A decode that explains the two allows and both prohibitions is not a guess any more. (The
    /// in-game compile is still the court of final appeal -- see Fathom's build notes -- but this
    /// is now a prediction with a track record, not a shrug.)
    ///
    /// === AND IT IS LITERALLY THE SKYBOX SUN ===
    ///
    /// GetSunDirection's entire body is two instructions:
    ///
    ///     ldsflda  VRage.Game.MySunProperties Sandbox.Game.World.MySector::SunProperties
    ///     ldfld    VRageMath.Vector3 MySunProperties::SunDirectionNormalized
    ///
    /// -- the live, already-rotated field that the renderer lights the world from and draws the
    /// sun disc with. Not a definition default, not a copy: the same memory.
    ///
    /// SIGN, which matters and which I refuse to assume. `MySector.DirectionToSunNormalized` --
    /// the property solar panels are aimed with -- disassembles to the SAME two instructions, the
    /// same field. So this vector points FROM the world TOWARD the sun. dot(Direction, up) is
    /// therefore sin(sun altitude): positive by day, negative at night.
    ///
    /// === WHY THE WRAPPER AND NOT THE FIELD ===
    ///
    /// MySector is in Sandbox.Game.World, which is prohibited; MySunProperties is in VRage.Game,
    /// which is allowed. The static that holds it is the part a mod cannot touch. Keen's wrapper
    /// is in an allowed namespace and the whitelist only inspects MY references, never the
    /// callee's -- so the wrapper launders the read. Same trick carries IsOnDarkSide (it calls
    /// MySectorWeatherComponent.IsThereNight) and SunRotationGetDayLength (it goes through
    /// MySession.Static.GetComponent, which I could not have written myself).
    ///
    /// Units measured, not assumed: SunRotationGetDayLength returns
    /// MySectorWeatherComponent.RotationInterval, which is SunRotationIntervalMinutes --
    /// MINUTES. SunRotationGetCurrentTime returns MyTimeOfDayHelper.TimeOfDay.
    ///
    /// === THE FALLBACK CHAIN STAYS ===
    /// Standing rule on this project: a new path goes BESIDE the working one. Three sources, in
    /// order, and the mod says in the log which one it is on rather than looking subtly wrong:
    ///   Live       GetSunDirection()                        -- the rotated sky
    ///   Definition EnvironmentDefinition.SunProperties       -- the world's start-of-day sun
    ///   Fallback   Vector3D.Up                              -- flagged once, never silent
    /// </summary>
    public static class Sun
    {
        public enum Route { Unknown = 0, Live = 1, Definition = 2, Fallback = 3 }

        static Route  s_route = Route.Unknown;
        static Route  s_said  = Route.Unknown;
        static Action<string> s_log = FathomLog.Line;

        /// <summary>Which source the last Direction() call came from.</summary>
        public static Route Using { get { return s_route; } }

        /// <summary>
        /// Unit vector from the water TOWARD the sun. Never NaN, never zero -- a draw path cannot
        /// be handed a degenerate light vector.
        /// </summary>
        public static Vector3D Direction()
        {
            // 1. The live sky.
            try
            {
                Vector3 v = Sandbox.Game.MyVisualScriptLogicProvider.GetSunDirection();
                double len = Math.Sqrt((double)v.X * v.X + (double)v.Y * v.Y + (double)v.Z * v.Z);
                if (len > 1e-6 && !double.IsNaN(len))
                {
                    Announce(Route.Live);
                    return new Vector3D(v.X / len, v.Y / len, v.Z / len);
                }
            }
            catch { }

            // 2. The world's own definition -- start-of-day, so a rotating sun will be wrong by
            //    the time of day, but it is the RIGHT AXIS and the right hemisphere.
            try
            {
                var env = MyDefinitionManager.Static == null ? null
                        : MyDefinitionManager.Static.EnvironmentDefinition;
                if (env != null)
                {
                    Vector3 v = env.SunProperties.SunDirectionNormalized;
                    double len = Math.Sqrt((double)v.X * v.X + (double)v.Y * v.Y + (double)v.Z * v.Z);
                    if (len > 1e-6 && !double.IsNaN(len))
                    {
                        Announce(Route.Definition);
                        return new Vector3D(v.X / len, v.Y / len, v.Z / len);
                    }
                }
            }
            catch { }

            Announce(Route.Fallback);
            return Vector3D.Up;
        }

        /// <summary>
        /// sin(sun altitude) at a point whose local up is given: +1 sun overhead, 0 on the
        /// horizon, negative below it. This is the single number the glitter, the Fresnel rim and
        /// the day/night tint should all be driven from, so they cannot disagree with each other.
        /// </summary>
        public static double Elevation(Vector3D up)
        {
            double l = up.Length();
            if (!(l > 1e-9)) return 0.0;
            double e = Vector3D.Dot(Direction(), up / l);
            return e < -1.0 ? -1.0 : (e > 1.0 ? 1.0 : e);
        }

        /// <summary>
        /// The engine's OWN night test for a point on a planet, rather than my own threshold on
        /// Elevation. Keen's IsThereNight accounts for the planet's shadow properly; a naive
        /// dot-product test disagrees with it in the twilight band, and the player sees the
        /// engine's answer in the sky, not mine. False when it cannot be asked.
        /// </summary>
        public static bool NightAt(MyPlanet planet, Vector3D position)
        {
            if (planet == null) return false;
            try { return Sandbox.Game.MyVisualScriptLogicProvider.IsOnDarkSide(planet, position); }
            catch { return Elevation(position - planet.PositionComp.GetPosition()) < 0.0; }
        }

        /// <summary>
        /// Linear RGB of the sunlight, from the world's environment definition --
        /// SunProperties.EnvironmentLight.SunColorRaw, a type Keen WHITELISTS BY NAME
        /// (VRageRender.MyEnvironmentLightData, AllowTypes/ModApi) precisely so a mod can read it.
        /// White when unavailable, which is the neutral that changes nothing.
        /// </summary>
        public static Vector3 Colour()
        {
            try
            {
                var env = MyDefinitionManager.Static == null ? null
                        : MyDefinitionManager.Static.EnvironmentDefinition;
                if (env != null)
                {
                    Vector3 c = env.SunProperties.EnvironmentLight.SunColorRaw;
                    if (c.LengthSquared() > 1e-9) return c;
                }
            }
            catch { }
            return Vector3.One;
        }

        /// <summary>Sun intensity from the same definition; 1.0 when unavailable.</summary>
        public static double Intensity()
        {
            try
            {
                var env = MyDefinitionManager.Static == null ? null
                        : MyDefinitionManager.Static.EnvironmentDefinition;
                if (env != null)
                {
                    double i = env.SunProperties.SunIntensity;
                    if (i > 0.0 && !double.IsNaN(i)) return i;
                }
            }
            catch { }
            return 1.0;
        }

        /// <summary>
        /// Whether the world rotates its sun at all. A world with it switched off has NO time of
        /// day, and the honest thing is to say so rather than to show one -- the same case the
        /// Compass mod flags, noted in Instruments.cs.
        /// </summary>
        public static bool Rotating()
        {
            try
            {
                var s = MyAPIGateway.Session;
                if (s == null || s.SessionSettings == null) return false;
                return s.SessionSettings.EnableSunRotation;
            }
            catch { return false; }
        }

        /// <summary>
        /// Length of the world's day in SECONDS. Measured unit: SunRotationGetDayLength returns
        /// MySectorWeatherComponent.RotationInterval, which is SunRotationIntervalMinutes.
        /// NaN when the sun does not rotate -- there is no day length to report.
        /// </summary>
        public static double DayLengthSeconds()
        {
            if (!Rotating()) return double.NaN;
            try
            {
                double min = Sandbox.Game.MyVisualScriptLogicProvider.SunRotationGetDayLength();
                if (min > 0.0 && !double.IsNaN(min)) return min * 60.0;
            }
            catch { }
            try
            {
                var s = MyAPIGateway.Session;
                if (s != null && s.SessionSettings != null)
                {
                    double min = s.SessionSettings.SunRotationIntervalMinutes;
                    if (min > 0.0) return min * 60.0;
                }
            }
            catch { }
            return double.NaN;
        }

        /// <summary>
        /// The engine's own time-of-day phase, straight off MyTimeOfDayHelper.TimeOfDay (which
        /// SunRotationGetCurrentTime returns verbatim -- measured, one instruction). NaN when the
        /// sun does not rotate. The RANGE is the engine's to define, not mine, so this is passed
        /// through unscaled and anything reading it must treat it as a phase, not as hours.
        /// </summary>
        public static double PhaseRaw()
        {
            if (!Rotating()) return double.NaN;
            try
            {
                double t = Sandbox.Game.MyVisualScriptLogicProvider.SunRotationGetCurrentTime();
                if (!double.IsNaN(t)) return t;
            }
            catch { }
            return double.NaN;
        }

        public static string Report()
        {
            double day = DayLengthSeconds();
            Vector3 c = Colour();
            return "sun: source=" + s_route
                 + " dir=" + Direction().ToString("0.###")
                 + " rotating=" + (Rotating() ? "yes" : "no")
                 + " day=" + (double.IsNaN(day) ? "n/a" : (day / 60.0).ToString("0.#") + " min")
                 + " colour=" + c.ToString("0.##")
                 + " intensity=" + Intensity().ToString("0.##");
        }

        static void Announce(Route r)
        {
            s_route = r;
            if (s_said == r) return;
            s_said = r;
            if (r == Route.Live)
                s_log("sun: reading the live sky (MyVisualScriptLogicProvider.GetSunDirection -- "
                    + "the same MySunProperties.SunDirectionNormalized the renderer lights from).");
            else if (r == Route.Definition)
                s_log("sun: the live call is unavailable; falling back to the world's environment "
                    + "definition. Right axis, but it does NOT follow the day -- the glitter will "
                    + "sit where the sun started.");
            else
                s_log("sun: NO sun source available. Lighting the sea from local up, which means "
                    + "the highlight will not track the sun at all. This is degraded, not broken.");
        }
    }
}
