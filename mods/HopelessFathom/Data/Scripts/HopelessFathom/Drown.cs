using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;

namespace HopelessFathom
{
    /// <summary>
    /// *** WHAT WATER DOES TO A BODY THAT STAYS IN IT. ***
    ///
    /// Owner, 2026-10-11: *"water currently doesnt kill you. a fall does we have never implemented
    /// drowning mechanics of any kind. in a sealed space suit can run out of air, but our water
    /// would need to feed the need for the suit to start needing to use internal air when
    /// underneat the water the only danger would be crushing force from many atmospheres of water
    /// being overhead, but we havent implemented that either"*. Then: *"go"*.
    ///
    /// *** WHAT WAS ACTUALLY THERE BEFORE THIS FILE, MEASURED NOT ASSUMED. ***
    /// Nothing in the mod's 46 files called `DoDamage`, `Kill` or any damage type -- water could
    /// not hurt you by any route. `PlanetWater.HelmetSealed` only READ `ch.EnabledHelmet`, and
    /// used it for buoyancy (`Suit.cs`: an open visor vents the gas space, so you sink).
    /// `WaterPhysics.Pressure` already computed rho*g*h with the comment "which is what crushes
    /// things" -- and its only caller was the gauge readout. The number existed; the consequence
    /// did not. `Pressure.cs` is ATMOSPHERIC pressure for deciding where liquids can exist at all
    /// (triple points, why Mars is dry); it is not hydrostatic load on a body and is untouched.
    ///
    /// *** THE TWO MECHANICS, AND THE ONE INTERACTION BETWEEN THEM THAT NOBODY DESIGNED. ***
    ///
    ///   BREATHING  Underwater there is no breathable gas, whatever the planet's atmosphere says.
    ///              A sealed suit carries its own supply and the game already spends it. An open
    ///              visor underwater does not -- water goes in.
    ///   CRUSH      A rigid suit held at one atmosphere faces the full hydrostatic differential.
    ///
    /// And the interaction falls out of the physics rather than being chosen: **a flooded suit
    /// cannot be squeezed.** Crush is a DIFFERENTIAL load, so it needs a gas space to act across.
    /// Open the visor and the suit equalises with the water -- you lose the air and the buoyancy
    /// and you drown, but pressure stops mattering. Seal it and you breathe and float, and the
    /// column overhead is now trying to collapse the thing you are breathing out of. That is a
    /// real choice at depth and neither branch is free. It was not designed in; it is what the
    /// two models say when put side by side.
    ///
    /// *** NUMBERS FROM PHYSIOLOGY AND FROM HARDWARE, NOT FROM FEEL. ***
    /// Breath-hold: an untrained voluntary hold is about 30-60 s; hypoxic blackout follows at
    /// The gameplay defaults follow the installed reference mod: 15 seconds of grace, then
    /// 10 HP/s. These are game settings rather than a medical simulation.
    ///
    /// Crush: the honest reference is not a spacesuit's own 4.3 psid regulator setpoint, which is
    /// internal-over-vacuum and says nothing about external load. It is an ATMOSPHERIC DIVING
    /// SUIT -- a rigid shell holding one atmosphere inside while the sea presses on it, which is
    /// exactly this case. The Exosuit and Newtsuit class are rated to about 1,000 ft, 305 m. At
    /// 305 m, rho*g*h for sea water is 1025 * 9.81 * 305 = 3.07 MPa, about 30 atmospheres. So the
    /// rating is stated in kPa and the depth it corresponds to is a consequence of the planet's
    /// gravity rather than a second constant that could drift away from it.
    ///
    /// *** AND IT USES THE SCALE-AWARE PRESSURE CALL. *** `PressureAtGameDepth` takes the bound
    /// planet's scale and vertical exaggeration. v3's are 1.0 -- `PlanetWater` argues that at
    /// length and the optics confirm it independently -- so today this equals the plain rho*g*h.
    /// It stays correct for a world that genuinely is a scale model, where game metres are not
    /// metres and using them raw would make a deep ocean harmless.
    /// </summary>
    public static class Drown
    {
        /// <summary>Set false and water is harmless again, exactly as it was before this file.</summary>
        public static bool Enabled = true;

        /// <summary>Breathing: drowning when the head is under and there is no air to use.</summary>
        public static bool BreathingEnabled = true;
        /// <summary>Crush: hydrostatic load on a SEALED suit past its rating.</summary>
        public static bool CrushEnabled = true;

        /// <summary>Seconds a submerged head lasts before damage, matching the original water mod.</summary>
        public static double BreathHoldSeconds = 15.0;
        /// <summary>Health per second after the hold, matching the original mod's 10 HP update.</summary>
        public static double DrownHpPerSecond = 10.0;
        /// <summary>
        /// Recovery is faster than the hold but NOT instant: surfacing for one frame must not
        /// refill a full breath. Three times the spend rate, so 15 s of hold returns in 5 s.
        /// </summary>
        public static double RecoverMultiple = 3.0;

        /// <summary>
        /// What a rigid one-atmosphere suit takes before it starts to fail, kPa gauge.
        /// 3,000 kPa is an atmospheric diving suit's ~305 m rating at Earth gravity.
        /// </summary>
        public static double SuitRatedKPa = 3000.0;
        /// <summary>
        /// Health a second for every kPa past the rating. 0.0033 kills in about 20 s at 1.5x the
        /// rating, and the suit is untouched below it.
        /// </summary>
        public static double CrushHpPerSecondPerKPa = 0.0033;

        /// <summary>Seconds after binding before any of this applies. A probe needs a delay.</summary>
        public static double SettleSeconds = 6.0;

        sealed class CharacterState
        {
            public double Breath = double.NaN;
            public double LastT;
            public double BoundAt;
            public long PlanetId;
            public bool Said;
        }

        static readonly Dictionary<long, CharacterState> s_characters = new Dictionary<long, CharacterState>();

        public static long DrownTicks, CrushTicks;
        public static double DrownDealt, CrushDealt;
        public static double LastDepthM, LastPressKPa;
        public static string LastState = "not run";

        /// <summary>Called when the planet binding changes, so the clock and the lungs reset.</summary>
        public static void Rebind(double nowSeconds)
        {
            foreach (CharacterState state in s_characters.Values)
            {
                state.BoundAt = nowSeconds;
                state.Breath = double.NaN;
                state.LastT = nowSeconds;
            }
            LastState = "settling";
        }

        public static void Forget()
        {
            s_characters.Clear();
            DrownTicks = CrushTicks = 0; DrownDealt = CrushDealt = 0.0;
            LastDepthM = LastPressKPa = 0.0; LastState = "not run";
        }

        /// <summary>
        /// One pass, from the physics tick. Server only: damage is authoritative state, and a
        /// client applying it as well would deal it twice.
        /// </summary>
        public static void Step(IMyCharacter ch, double nowSeconds, double gravityMs2)
        {
            if (!Enabled) { LastState = "off (Drown.Enabled=false)"; return; }
            if (MyAPIGateway.Session == null || !MyAPIGateway.Session.IsServer)
            { LastState = "not the authority"; return; }
            if (ch == null || ch.Closed || ch.MarkedForClose) { LastState = "no character"; return; }

            CharacterState state;
            if (!s_characters.TryGetValue(ch.EntityId, out state))
            {
                state = new CharacterState();
                state.LastT = nowSeconds;
                state.BoundAt = nowSeconds;
                var planet = PlanetWater.BoundPlanet;
                state.PlanetId = planet == null ? 0L : planet.EntityId;
                s_characters.Add(ch.EntityId, state);
            }
            else
            {
                var planet = PlanetWater.BoundPlanet;
                long planetId = planet == null ? 0L : planet.EntityId;
                if (state.PlanetId != planetId)
                {
                    state.PlanetId = planetId;
                    state.BoundAt = nowSeconds;
                    state.LastT = nowSeconds;
                    state.Breath = double.NaN;
                    state.Said = false;
                }
            }

            double dt = nowSeconds - state.LastT;
            state.LastT = nowSeconds;
            if (!(dt > 0.0) || dt > 1.0) dt = dt > 1.0 ? 1.0 : 0.0;   // a load hitch is not an hour underwater
            if (nowSeconds - state.BoundAt < SettleSeconds) { LastState = "settling"; return; }

            // *** THE HEAD, NOT THE FEET. *** Standing chest-deep is not drowning. `DepthAt` is
            // DepthAt is the mod's shared wetness query, so the head goes through it rather than
            // through a radius comparison. This keeps drowning aligned with the water physics
            // and the voxel terrain check without depending on another mod.
            Vector3D head;
            try { head = ch.GetHeadMatrix(true, true).Translation; }
            catch { head = ch.PositionComp.GetPosition(); }

            double headDepth;
            try { headDepth = PlanetWater.DepthAt(head); }
            catch (Exception e) { LastState = "DepthAt threw: " + e.ToString(); return; }
            LastDepthM = headDepth;

            bool sealedSuit;
            try { sealedSuit = PlanetWater.HelmetSealed(ch); }
            catch { sealedSuit = false; }

            bool under = headDepth > 0.0 && !FathomOxygenProvider.IsAirtight(ch, head);

            // ---- BREATHING ------------------------------------------------------------------
            if (BreathingEnabled)
            {
                // Air is available only to a SEALED suit, and only while it has any. `OxygenLevel`
                // is the suit's own fill, 0..1 -- the same number the HUD shows.
                double suitO2 = 1.0;
                try { suitO2 = ch.OxygenLevel; } catch { suitO2 = 1.0; }
                bool hasAir = sealedSuit && suitO2 > 0.0;

                if (under && !hasAir)
                {
                    if (double.IsNaN(state.Breath)) state.Breath = BreathHoldSeconds;
                    state.Breath -= dt;
                    if (state.Breath <= 0.0)
                    {
                        double hp = DrownHpPerSecond * dt;
                        if (Hurt(ch, hp, MyDamageType.Asphyxia))
                        { DrownTicks++; DrownDealt += hp; }
                        LastState = sealedSuit ? "DROWNING -- the suit is sealed and out of air"
                                               : "DROWNING -- the visor is open under water";
                    }
                    else LastState = "holding breath, " + state.Breath.ToString("0.0") + " s left"
                                   + (sealedSuit ? " (sealed, no air left)" : " (visor open)");
                    if (!state.Said)
                    {
                        state.Said = true;
                        FathomLog.Line("drown: the head went under with no air to use -- "
                            + (sealedSuit ? "sealed suit, oxygen " + suitO2.ToString("0.00")
                                          : "visor OPEN")
                            + ". Hold " + BreathHoldSeconds.ToString("0") + " s, then "
                            + DrownHpPerSecond.ToString("0.0") + " HP/s.", true);
                    }
                }
                else
                {
                    // Recovering, or breathing normally. Never above the full hold.
                    if (double.IsNaN(state.Breath)) state.Breath = BreathHoldSeconds;
                    else if (state.Breath < BreathHoldSeconds)
                    {
                        state.Breath += dt * RecoverMultiple;
                        if (state.Breath > BreathHoldSeconds) state.Breath = BreathHoldSeconds;
                    }
                    LastState = under ? "under, breathing the suit (" + (suitO2 * 100.0).ToString("0") + "%)"
                                      : "dry";
                }
            }

            // ---- CRUSH ----------------------------------------------------------------------
            // A flooded suit cannot be squeezed: with the visor open there is no gas space for a
            // differential to act across. So this is the sealed branch only, and that is physics,
            // not a difficulty setting.
            LastPressKPa = 0.0;
            if (CrushEnabled && under && sealedSuit)
            {
                double pa = WaterPhysics.PressureAtGameDepth(WaterLiquids.At(head), headDepth,
                                gravityMs2, PlanetWater.BoundScale, PlanetWater.BoundVertical);
                if (!double.IsNaN(pa))
                {
                    double kPa = pa / 1000.0;
                    LastPressKPa = kPa;
                    double over = kPa - SuitRatedKPa;
                    if (over > 0.0)
                    {
                        double hp = over * CrushHpPerSecondPerKPa * dt;
                        if (Hurt(ch, hp, MyDamageType.Temperature))
                        { CrushTicks++; CrushDealt += hp; }
                        LastState = "CRUSHING -- " + kPa.ToString("0") + " kPa against a "
                                  + SuitRatedKPa.ToString("0") + " kPa suit";
                    }
                }
            }
        }

        /// <summary>
        /// Apply damage through the Mod API's own destroyable interface. Returns whether it was
        /// actually delivered, so a counter can never report damage that did not land.
        /// </summary>
        static bool Hurt(IMyCharacter ch, double hp, MyStringHash damageType)
        {
            if (!(hp > 0.0)) return false;
            try
            {
                if (ch == null) return false;
                // This is the same authoritative character damage route used by the original
                // water mod. A custom MyStringHash compiles but does not select the game's
                // Asphyxia / Temperature damage handling.
                ch.DoDamage((float)hp, damageType, true);
                return true;
            }
            catch (Exception e)
            {
                FathomLog.Line("drown: DoDamage threw -- " + e.ToString(), true);
                return false;
            }
        }

        public static string Report()
        {
            if (!Enabled) return "drown/crush: OFF (Drown.Enabled=false) -- water is harmless";
            return "drown/crush: " + LastState
                 + " | head depth " + LastDepthM.ToString("0.0") + " m"
                 + ", column " + LastPressKPa.ToString("0") + " kPa vs suit " + SuitRatedKPa.ToString("0")
                 + " | breath " + LocalBreath()
                 + " | dealt " + DrownDealt.ToString("0.0") + " HP drowning over " + DrownTicks
                 + " ticks, " + CrushDealt.ToString("0.0") + " HP crush over " + CrushTicks;
        }

        static string LocalBreath()
        {
            var ch = PlanetWater.LocalCharacter();
            CharacterState state;
            if (ch == null || !s_characters.TryGetValue(ch.EntityId, out state)
                || double.IsNaN(state.Breath)) return "-";
            return state.Breath.ToString("0.0") + " s";
        }
    }
}
