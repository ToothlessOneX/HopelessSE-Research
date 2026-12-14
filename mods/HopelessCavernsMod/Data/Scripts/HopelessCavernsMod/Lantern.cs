using System;
using Sandbox.ModAPI;
using Sandbox.Game.Lights;
using VRage.Game.ModAPI;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// THE HELMET LAMP, MADE LONG ENOUGH TO SEE A CAVE WITH -- FROM A MOD.
    ///
    /// Stock reach is 35 m in a ~68 degree cone. In a chamber sixty metres across that lights the
    /// floor in front of your boots and nothing else, and the far wall stays black.
    ///
    /// *** WHY THIS EXISTS, AND WHY THE OLD NOTE SAYING IT WAS IMPOSSIBLE WAS WRONG. ***
    /// The plugin's `Lamp.cs` carried this claim, and I believed it for a month:
    ///
    ///     "MyCharacter.REFLECTOR_RANGE ... is a C# const, so it is baked into every call site ...
    ///      a whitelisted script mod cannot reach this at all, so it has to drag a spawned light
    ///      entity along behind the player, and that is what flickers and lags when you move."
    ///
    /// Half of that is still true and verified against today's binary --
    /// `MyRenderComponentCharacter.UpdateLightBasics` really does write the 35 as a literal
    /// (`ldc.r4 35` -> `set_ReflectorRange`), the cone really is `ldc.r4 0.373`, and the
    /// character's own `MyLight` really is a private field named `m_light` with no public
    /// accessor. `System.Reflection.FieldInfo` is NOT whitelisted, so that field is unreachable.
    ///
    /// The conclusion drawn from it was wrong. `Sandbox.Game.Lights` IS a whitelisted namespace
    /// for a mod, and the engine's own light factory is public:
    ///
    ///     MyLights.AddLight()                     public static -> MyLight
    ///     MyLights.RemoveLight(MyLight)           public static
    ///     MyLight.Start(), MyLight.UpdateLight()  public instance
    ///     Position, ReflectorDirection, ReflectorUp, ReflectorOn, LightOn, Range,
    ///     ReflectorIntensity, ReflectorRange, ReflectorConeDegrees ... all public setters
    ///
    /// So a mod cannot change the character's light, but it can own A REAL ENGINE LIGHT of its
    /// own and carry it on the player's head. That is not the spawned-entity hack the note was
    /// describing: there is no entity, no grid, and nothing replicated. It is the same light
    /// object a lighting block uses, driven from the head matrix each frame.
    ///
    /// *** PERMISSION VERIFIED FROM THE ENGINE'S OWN WHITELIST REGISTRATION. ***
    /// This used to say "ALLOWED by the decode is a prediction, not a measurement", which was true
    /// but weaker than it needed to be -- the primary source is readable.
    /// `SpaceEngineers.Game.MySpaceGameDefaultIlChecker.AllowDefaultNamespaces`:
    ///
    ///     IL_03ef:  ldc.i4.1                                 <- MyWhitelistTarget.ModApi
    ///     IL_047d:  ldtoken  Sandbox.Game.Lights.MyLight     <- element 10 of 13
    ///     IL_04a4:  callvirt AllowNamespaceOfTypes(MyWhitelistTarget, Type[])
    ///
    /// The game registers the WHOLE `Sandbox.Game.Lights` namespace for mods. And the carve-out
    /// API that could take a type back out -- `RemoveTypes`, `RemoveNamespaceOfTypes`,
    /// `RemoveMembers` on `IMyWhitelistBatch` -- is DECLARED AND NEVER CALLED: zero call sites in
    /// SpaceEngineers.Game.dll or Sandbox.Game.dll.
    ///
    /// That also settles the `VRage.ModAPI.IMyStorage` precedent this file used to cite as grounds
    /// for doubt. It was never a carve-out: there are TWO types named `IMyStorage`, and the
    /// scanner's old prefix match passed the one whose namespace is NOT allowed. The whitelist was
    /// right and the tool was permissive. There is no mechanism by which an allowed namespace
    /// loses a type.
    ///
    /// So the offline compile proves the API shape and the registration proves the permission.
    /// Between them the compile is accounted for. What is NOT proven is how it looks -- that is
    /// the owner's to judge, and it is a different question from whether it loads.
    ///
    /// CLIENT-SIDE AND COSMETIC. No entity, no replication, nothing the server simulates and
    /// nothing another player sees. Off unless `RangeM` is above zero, and it follows the
    /// player's own flashlight: when they switch the helmet lamp off, this goes dark with it.
    /// </summary>
    public static class Lantern
    {
        /// <summary>Master switch. Off restores the stock lamp exactly, by doing nothing.</summary>
        public static bool Enabled = true;

        // ---------------------------------------------------------------------------------
        // *** ANCHORED ON THE GAME'S OWN NUMBERS, NOT ON GUESSES. ***
        // Read out of MyCharacter's static constructor, 2026-10-10:
        //
        //     REFLECTOR_INTENSITY    25       <- the beam
        //     REFLECTOR_FALLOFF       1
        //     POINT_LIGHT_INTENSITY   0.5     <- the glow at the suit
        //     POINT_LIGHT_RANGE       1.08 m  <- barely more than the suit itself
        //     ReflectorRange         35 m     (literal in UpdateLightBasics)
        //     ReflectorConeMaxAngleCos 0.373  => about a 68 degree HALF-angle
        //
        // *** TWO THINGS THAT WRONG-FOOTED THE FIRST VERSION. ***
        //
        // 1. I shipped Intensity 2.4 against a stock 25 -- TEN TIMES TOO DIM. The number came
        //    from the plugin's config (`LampBrightness = 2`), and I carried it without checking
        //    what the engine's own value was. Worth noting the plugin set that same property as a
        //    Harmony POSTFIX, so the game may well have written 25 back over it afterwards --
        //    which would mean the light the owner remembers liking was stock intensity at extended
        //    RANGE, and the 2 never took effect at all.
        //
        // 2. I NARROWED THE CONE to 38 degrees "because range alone makes a beam dimmer". That is
        //    correct reasoning for a TORCH and wrong for this job. Stock is already a ~68 degree
        //    half-angle -- a floodlight. The owner asked to "light up a large cave in front of
        //    me", and narrowing the cone is the one change that makes that harder.
        //
        // Neither setter is clamped by the engine (`set_Range` only guards <= 0; `set_ReflectorRange`
        // has no clamp at all), so the size is not the constraint. The design was.
        // ---------------------------------------------------------------------------------

        /// <summary>
        /// Beam reach in metres. Stock is 35. **300 is measured, not chosen.**
        /// 600 interior points in the real cave field, 26 rays each: the longest sight line is
        /// p50 173.5 m and p90 300 m -- p90 sat on the probe's own 300 m cap, so passages
        /// routinely run further than this. 35 m lights the first fifth of one.
        /// </summary>
        public static float RangeM = 300f;

        /// <summary>
        /// Beam HALF-angle in degrees. Stock is ~68 and that is a floodlight, which is what
        /// lighting a chamber needs. Do not narrow this to "keep it bright" -- raise `Intensity`
        /// instead; that is what the intensity term is for.
        /// </summary>
        public static float ConeDegrees = 65f;

        /// <summary>
        /// Beam brightness. **Stock is 25.**
        ///
        /// *** THIS AND THE TWO FALLOFFS ARE THE ONLY NUMBERS HERE I COULD NOT MEASURE. ***
        /// Range and glow come from the cave field; brightness is a renderer response, and there
        /// is no way to measure it outside the running game. So they are reasoned, not guessed:
        /// intensity is raised well above stock because the same light now fills a cone 8.6x
        /// longer, and the FALLOFFS are pulled BELOW stock (0.5 and 0.7 against a stock 1.0)
        /// because a flatter curve carries light further before it dies -- which is the correct
        /// lever for a big room, and costs less near-field blow-out than raising intensity alone.
        /// If these are wrong they will be wrong by being too bright close up, not too dark far
        /// away; that is the failure that is obvious on sight rather than invisible.
        /// </summary>
        public static float Intensity = 90f;

        /// <summary>
        /// *** THE CHAMBER FILL, AND THE PART THAT ACTUALLY ANSWERS THE REQUEST. ***
        /// A spotlight lights what you aim at. A ROOM is lit by the POINT light, and stock is
        /// 1.08 m -- a glow on the suit, nothing more.
        ///
        /// **120 m is measured.** Room half-width in the real cave field (mean of 26 rays from
        /// 600 interior points): p10 10.2 m, p50 43.2 m, **p90 118.2 m**, p99 198.8 m, max 265.8 m.
        /// So a one-metre point light is lighting under 1% of the room it is standing in, and no
        /// amount of beam fixes that, because a beam only lights what you are aiming at.
        /// </summary>
        public static float GlowM = 120f;

        /// <summary>Point-light brightness. Stock is 0.5 at 1.08 m; this carries far further.</summary>
        public static float GlowIntensity = 4.0f;

        /// <summary>Falloff curves. Stock reflector falloff is 1. Lower spreads the light further
        /// out before it dies, which is what a cave wants and a corridor does not.</summary>
        public static float ReflectorFalloff = 0.5f;
        public static float GlowFalloff = 0.7f;

        /// <summary>Metres forward of the head the beam starts, so the visor does not self-shadow.</summary>
        public static float ForwardOffsetM = 0.35f;

        // ---- ledger: a feature without a readout is a hope with a switch on it ----
        public static bool Created;
        public static long Updates, Failures;
        public static string LastError = "";

        static MyLight _light;
        static bool _gaveUp;

        static bool Make()
        {
            if (_light != null) return true;
            if (_gaveUp) return false;
            try
            {
                _light = MyLights.AddLight();
                if (_light == null) { _gaveUp = true; LastError = "AddLight returned null"; return false; }
                _light.Start("HopelessCavernsLantern");
                // The game sets LightType = SPOTLIGHT (ldc.i4.1) and gates the two halves
                // separately: `ReflectorOn` draws the beam, `LightOn` draws the point glow. There
                // is no POINTLIGHT member -- the enum is DEFAULT(0) and SPOTLIGHT(1) only.
                _light.LightType = MyLightType.SPOTLIGHT;
                _light.ReflectorTexture = "Textures\\Lights\\reflector.dds";
                _light.ReflectorColor = Color.White;
                _light.Color = Color.White;
                // falloff is applied every tick now, so it is tunable without a world reload
                _light.CastShadows = false;   // the character already casts; a second caster is cost for nothing
                Created = true;
                return true;
            }
            catch (Exception e)
            {
                // Log e.ToString(), never e.Message alone -- the type and the stack are the half
                // that says WHICH call was refused, and a whitelist refusal is exactly what this
                // file is most likely to hit.
                _gaveUp = true;
                LastError = e.ToString();
                Failures++;
                return false;
            }
        }

        /// <summary>Put the light out without destroying it -- the player switched their lamp off.</summary>
        static void Dark()
        {
            if (_light == null) return;
            try
            {
                _light.ReflectorOn = false;
                _light.LightOn = false;
                _light.UpdateLight();
            }
            catch (Exception e) { Failures++; LastError = e.ToString(); }
        }

        /// <summary>
        /// Called every frame with the LOCAL character. Dedicated servers never reach here:
        /// there is no camera to light and no character to carry it.
        /// </summary>
        public static void Tick(IMyCharacter ch)
        {
            if (!Enabled || RangeM <= 0f) { Dark(); return; }
            if (ch == null) { Dark(); return; }

            bool on;
            try { on = ch.EnabledLights; }
            catch { on = false; }
            if (!on) { Dark(); return; }          // follow the player's own switch, do not override it

            if (!Make()) return;

            try
            {
                MatrixD head = ch.GetHeadMatrix(true, true, false);
                Vector3D fwd = head.Forward;
                Vector3D pos = head.Translation + fwd * ForwardOffsetM;

                _light.Position = pos;
                _light.ReflectorDirection = fwd;
                _light.ReflectorUp = head.Up;

                _light.ReflectorRange = RangeM;
                // ConeDegrees here is the HALF angle; MaxAngleCos is its cosine, and BIGGER is
                // NARROWER, which is the opposite of what the name suggests and is worth saying.
                double half = Math.Max(5.0, Math.Min(80.0, ConeDegrees)) * Math.PI / 180.0;
                _light.ReflectorConeMaxAngleCos = (float)Math.Cos(half);
                _light.ReflectorIntensity = Intensity;
                _light.ReflectorFalloff = ReflectorFalloff;
                _light.ReflectorOn = true;

                _light.Range = GlowM;
                _light.Intensity = GlowIntensity;
                _light.Falloff = GlowFalloff;
                _light.LightOn = GlowM > 0f;

                _light.UpdateLight();
                Updates++;
            }
            catch (Exception e)
            {
                Failures++;
                LastError = e.ToString();
                if (Failures > 120) { _gaveUp = true; Close(); }   // stop shouting into the log
            }
        }

        /// <summary>Give the light back to the engine's pool. A mod that leaks one leaks it for the session.</summary>
        public static void Close()
        {
            if (_light == null) return;
            try { MyLights.RemoveLight(_light); }
            catch (Exception e) { LastError = e.ToString(); }
            _light = null;
            Created = false;
        }

        public static string Report()
        {
            return "lantern: " + (Enabled ? "on" : "off")
                 + (Created ? " created" : " NOT created")
                 + ", range " + RangeM.ToString("0") + "m (stock 35)"
                 + " cone " + ConeDegrees.ToString("0") + "deg (stock 68)"
                 + " beam " + Intensity.ToString("0") + " (stock 25)"
                 + " | GLOW " + GlowM.ToString("0") + "m @ " + GlowIntensity.ToString("0.0")
                 + " (stock 1.08m @ 0.5) <- this is what lights the room"
                 + ", " + Updates + " updates"
                 + (Failures > 0 ? (", " + Failures + " FAILURES: " + LastError) : "");
        }
    }
}
