// Hopeless Fathom -- getting the player to a lake.
//
// WHY THIS EXISTS, AND WHY THE CATALOGUE WAS NOT ENOUGH
// -----------------------------------------------------
// Owner, after the catalogue shipped: *"How do I find the lakes? Im not seing
// anything outside of the ocean"*.
//
// The catalogue WORKED. The 2026-10-04 session log has all of it -- 421 lakes,
// 10.2% of the surface, and the 24 largest with latitude, longitude, area,
// deepest point and surface radius. The biggest is 612.7 km2 at lat -85.34,
// lon -7.94.
//
// AND IT WAS USELESS, because every word of that is in
// %AppData%\SpaceEngineers\Storage\HopelessFathom_HopelessFathom\Fathom.log
// and the player is in the game. "I need a better way to find inland lakes" was
// answered with a better way to RECORD them. A number the player cannot act on
// is not a finding, it is a note to myself.
//
// THE LAKES ALSO ALREADY RENDER. PlanetWater.RepointLevel reads Lakes.LevelAt
// every frame and re-points s_seaR, so standing over a lake gives lake water at
// the lake's own level -- surface, fog, buoyancy and depth readout together.
// Nothing was missing at the lake. What was missing was the way THERE. The log
// confirms where he actually was: "you=-537.6m vs waterline", 537 m under the
// ocean, roughly as far from a lake as it is possible to be.
//
// So this file is two things and no more:
//   * GPS markers, placed on the lake SURFACE, which the game draws on the HUD
//     with a live distance -- the game's own navigation, not a reinvented one.
//   * a chat command, because Fathom had no MessageEntered handler at all and
//     therefore no way for the player to ask it anything.
//
// MARKERS ARE LOCAL AND TEMPORARY ON PURPOSE.
// AddLocalGps is client-side: nothing is sent to a server, nothing is saved into
// the world, and a lake marker cannot end up in somebody else's GPS list or
// survive in a save the mod is later removed from. `temporary: true` keeps them
// out of the saved GPS file as well. The player asked where the lakes are, not
// to have 24 permanent waypoints written into his world.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRageMath;

namespace HopelessFathom
{
    public static class LakeFinder
    {
        public const string Command = "/lakes";

        /// <summary>Markers smaller than this are skipped by a plain `/lakes gps`.</summary>
        public static double MinAreaKm2 = 0.0;

        static readonly List<IMyGps> s_mine = new List<IMyGps>();
        static bool s_hooked;

        public static int MarkerCount { get { return s_mine.Count; } }

        // ------------------------------------------------------------- lifecycle

        public static void Hook()
        {
            if (s_hooked) return;
            try
            {
                if (MyAPIGateway.Utilities == null) return;
                MyAPIGateway.Utilities.MessageEntered += OnMessage;
                s_hooked = true;
            }
            catch (Exception e) { FathomLog.Line("lakes: could not hook chat: " + e.Message); }
        }

        public static void Unhook()
        {
            ClearMarkers();
            if (!s_hooked) return;
            try { MyAPIGateway.Utilities.MessageEntered -= OnMessage; } catch { }
            s_hooked = false;
        }

        // --------------------------------------------------------------- command

        static void OnMessage(string text, ref bool sendToOthers)
        {
            if (string.IsNullOrEmpty(text)) return;
            string t = text.Trim();

            // *** EVERY COMMAND GOES IN THE LOG. ***
            // Commands only ever spoke to chat, so when the owner said "i ran the commands" there
            // was no record of WHICH, and I tried to read his results out of a status line that
            // had latched at tick 13. A diagnostic I cannot correlate with what he actually did
            // is not a diagnostic. One line per command, and the reply is logged with it.
            if (t.Length > 1 && t[0] == '/'
                && (t.StartsWith("/anim", StringComparison.OrdinalIgnoreCase)
                 || t.StartsWith("/swim", StringComparison.OrdinalIgnoreCase)
                 || t.StartsWith("/seabed", StringComparison.OrdinalIgnoreCase)
                 || t.StartsWith("/water", StringComparison.OrdinalIgnoreCase)
                 || t.StartsWith("/lakes", StringComparison.OrdinalIgnoreCase)))
                try { FathomLog.Line("cmd: " + t, true); } catch { }

            if (t.Equals("/water", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("/water ", StringComparison.OrdinalIgnoreCase))
            {
                sendToOthers = false;
                string waterArgs = t.Length > 6 ? t.Substring(6).Trim() : "";
                try
                {
                    string[] replies;
                    if (waterArgs.Equals("perf", StringComparison.OrdinalIgnoreCase))
                        replies = WaterPerformance.Report();
                    else if (waterArgs.Equals("perf reset", StringComparison.OrdinalIgnoreCase))
                        { WaterPerformance.Reset(); replies = new string[] { "water perf: samples reset; collecting now." }; }
                    else if (waterArgs.Equals("audio", StringComparison.OrdinalIgnoreCase)
                          || waterArgs.StartsWith("audio ", StringComparison.OrdinalIgnoreCase))
                        replies = WaterAudio.Command(waterArgs.Length > 5 ? waterArgs.Substring(5).Trim() : "");
                    else if (waterArgs.Equals("instruments", StringComparison.OrdinalIgnoreCase)
                          || waterArgs.StartsWith("instruments ", StringComparison.OrdinalIgnoreCase))
                        replies = WaterInstruments.Command(waterArgs.Length > 11 ? waterArgs.Substring(11).Trim() : "");
                    else if (waterArgs.Equals("type", StringComparison.OrdinalIgnoreCase)
                          || waterArgs.StartsWith("type ", StringComparison.OrdinalIgnoreCase))
                    {
                        // 2026-11-06 /water type [on|off]: colour and clarity by water type (WaterTypes); off = the old look.
                        string ta = waterArgs.Length > 4 ? waterArgs.Substring(4).Trim() : "";
                        if (ta.Equals("on", StringComparison.OrdinalIgnoreCase)) WaterTypes.Enabled = true;
                        else if (ta.Equals("off", StringComparison.OrdinalIgnoreCase)) WaterTypes.Enabled = false;
                        replies = new string[] { "water type: " + (WaterTypes.Enabled ? "ON, " + WaterTypes.Describe(WaterTypes.Here) + " -- " + WaterTypes.Why : "OFF (old look: one colour, fog fades to black over 400 m)") };
                        FathomLog.Line(replies[0]);
                    }
                    else if (waterArgs.Equals("manifest", StringComparison.OrdinalIgnoreCase))
                        replies = new string[] { "water manifest: " + (Lakes.FromManifest ? "IN USE -- " + Lakes.Manifest.Describe() + ", scale " + Lakes.ManifestScale.ToString("0.0000") + ", level asks " + Lakes.ManifestAsks : "not in use -- " + WaterManifest.LastNote), Lakes.Report() };
                    else replies = PlanetWaterSelection.Command(waterArgs);
                    for (int i = 0; i < replies.Length; i++) Say(replies[i]);
                    if (waterArgs.StartsWith("perf", StringComparison.OrdinalIgnoreCase))
                        for (int i = 0; i < replies.Length; i++) FathomLog.Line(replies[i], true);
                }
                catch (Exception e) { Say("water: " + e.Message); }
                return;
            }

            // *** /anim -- fire a named transition by hand. ***
            // The movement set shipped with nothing to trigger it, so this is the first proof
            // that the chain (our controller is loaded -> the name resolves -> the clip plays)
            // actually closes. `/anim` on its own lists the names.
            if (t.StartsWith("/anim", StringComparison.OrdinalIgnoreCase))
            {
                sendToOthers = false;
                string an = t.Length > 5 ? t.Substring(5).Trim() : "";
                var chx = MyAPIGateway.Session != null ? MyAPIGateway.Session.Player : null;
                var chr = chx != null ? chx.Character : null;
                if (an.Length == 0)
                {
                    Say("anim: /anim <name>. vault mantle step_up ledge_drop gap wall");
                    Say("      walk run sprint crouch crouch_walk strafe_l strafe_r turn_l turn_r");
                    Say("      jump fall land roll swim_up swim_down");
                    Say("anim: /anim diag       -- READ the live controller: which animation");
                    Say("                          controller definition the character actually");
                    Say("                          uses. Run this FIRST. No inference.");
                    Say("anim: /anim raw <name> -- fire a name VERBATIM, no hop_ prefix.");
                    Say("                          'raw emote' is one of Keen's own: if that");
                    Say("                          plays, TriggerAction works and the fault is");
                    Say("                          ours; if it does not, the route is wrong.");
                    Say(MoveAnim.Report());
                    return;
                }

                // *** /anim diag -- the measurement. ***
                // Added because I had begun guessing at the transition shape without ever
                // checking whether our controller was loaded. This answers that one first.
                // *** /anim reset -- the escape hatch. ***
                // 11 of our 23 nodes had no exit at all and the other 12 had one nothing fired,
                // so entering any of them stranded the player. This gets him out.
                // *** /anim parkour [on|off] -- the driver's own switch and report. ***
                if (an.StartsWith("parkour", StringComparison.OrdinalIgnoreCase))
                {
                    string pa = an.Length > 7 ? an.Substring(7).Trim() : "";
                    if (pa.Equals("on", StringComparison.OrdinalIgnoreCase))
                    { Parkour.Enabled = true; Parkour.Suppressed = false; }
                    else if (pa.Equals("off", StringComparison.OrdinalIgnoreCase))
                        Parkour.Enabled = false;
                    Say(Parkour.Report());
                    Say("parkour: JUMP at a waist/chest-high block or a gap plays the move that");
                    Say("         fits. CROUCH at a ledge drops off it. Hold SPRINT to commit.");
                    Say("         A kerb steps up on its own. No obstacle = stock jump/crouch.");
                    return;
                }

                if (an.Equals("reset", StringComparison.OrdinalIgnoreCase))
                {
                    Say(MoveAnim.Reset(chr));
                    return;
                }

                if (an.Equals("diag", StringComparison.OrdinalIgnoreCase))
                {
                    var lines = MoveAnim.Diag(chr);
                    for (int i = 0; i < lines.Count; i++) Say(lines[i]);
                    return;
                }

                // *** /anim probe -- the self-interpreting test. ***
                // Fires Keen's own `emote` and then our `hop_vault`, measuring the SKELETON for
                // each. A clip that plays must move bones, so this answers "did it play" with a
                // number instead of a judgement, and comparing against Keen's own clip in the
                // same run says whose side the fault is on.
                if (an.Equals("probe", StringComparison.OrdinalIgnoreCase))
                {
                    Say(MoveAnim.ProbeStart(chr));
                    return;
                }

                // *** /anim cal -- the CONTROL the probe was missing. ***
                // Measures the same bone number with NO trigger while he walks, so there is a
                // known-good reading to compare 0.0098 m against. Without it I cannot tell a
                // weak clip from a broken ruler.
                if (an.Equals("cal", StringComparison.OrdinalIgnoreCase))
                {
                    Say(MoveAnim.CalStart(chr));
                    return;
                }

                // *** /anim trace -- the two-phase trace with its control in the same run. ***
                if (an.Equals("trace", StringComparison.OrdinalIgnoreCase))
                {
                    Say(MoveAnim.TraceStart(chr));
                    return;
                }

                // *** /anim auto -- the only honest harness for a movement animation. ***
                // Owner: "It's physically impossible for me to be running while typing a code
                // in." Correct, so the trigger must come from gameplay, not from chat.
                // *** /anim rec -- the owner's idea: record real movement, per state. ***
                // One command to start, then he plays. Standing / walking / running / jumping
                // each get their own row, and every transition between them is logged as it
                // happens -- which is the reference library every earlier reading lacked.
                if (an.StartsWith("rec", StringComparison.OrdinalIgnoreCase))
                {
                    string recArg = an.Length > 3 ? an.Substring(3).Trim() : "";
                    bool ron = !recArg.Equals("off", StringComparison.OrdinalIgnoreCase);
                    int recSecs = 0;
                    if (ron && recArg.Length > 0) int.TryParse(recArg, out recSecs);
                    Say(MoveAnim.RecStart(chr, ron, recSecs));
                    return;
                }

                if (an.StartsWith("auto", StringComparison.OrdinalIgnoreCase))
                {
                    string autoArg = an.Length > 4 ? an.Substring(4).Trim() : "";
                    bool on = !autoArg.Equals("off", StringComparison.OrdinalIgnoreCase);
                    Say(MoveAnim.AutoSet(chr, on));
                    return;
                }

                // *** /anim raw <name> -- no prefix. ***
                // The discriminating test for whether TriggerAction fires named transitions AT
                // ALL on this character. Keen's `emote` is From="Any" To="BeforeEmote" with
                // conditions sitting==0 and crouch==0, both satisfied while Standing. There is
                // no mod-legal way to READ whether a transition matched (the state machine is
                // denied), so this one is judged by eye and by nothing else.
                if (an.StartsWith("raw ", StringComparison.OrdinalIgnoreCase))
                {
                    string rn = an.Substring(4).Trim();
                    if (rn.Length == 0) { Say("anim: /anim raw <name>"); return; }
                    Say("anim: firing VERBATIM (no hop_ prefix): '" + rn + "'");
                    Say(MoveAnim.Fire(chr, rn));
                    return;
                }

                if (!an.StartsWith("hop_", StringComparison.OrdinalIgnoreCase)) an = "hop_" + an;
                Say(MoveAnim.FireOneShot(chr, an));
                return;
            }

            if (t.StartsWith("/parkour", StringComparison.OrdinalIgnoreCase))
            {
                sendToOthers = false;
                try
                {
                    var ch = PlanetWater.LocalCharacter();
                    if (ch == null) { Say("parkour: no local character."); return; }
                    Traverse.Read(ch);
                    Say(Traverse.Report());
                    Say(Traverse.ProfileLine());
                    Say("Reads blocks and voxel terrain. Jump, crouch, and sprint drive traversal actions.");
                }
                catch (Exception e) { Say("parkour: " + e.Message); }
                return;
            }

            if (t.StartsWith("/swim", StringComparison.OrdinalIgnoreCase))
            {
                sendToOthers = false;
                try { Swimming(t.Length > 5 ? t.Substring(5).Trim() : ""); }
                catch (Exception e) { Say("swim: " + e.Message); }
                return;
            }

            if (t.StartsWith("/seabed", StringComparison.OrdinalIgnoreCase))
            {
                sendToOthers = false;
                try { Seabed(t.Length > 7 ? t.Substring(7).Trim() : ""); }
                catch (Exception e) { Say("seabed: " + e.Message); }
                return;
            }
            if (!t.StartsWith(Command, StringComparison.OrdinalIgnoreCase)) return;
            // Swallow it. Letting it through posts "/lakes" into chat for everyone.
            sendToOthers = false;
            string arg = t.Length > Command.Length ? t.Substring(Command.Length).Trim() : "";
            try { Run(arg); }
            catch (Exception e) { Say("lakes: " + e.Message); }
        }

        static void Run(string arg)
        {
            if (arg.Equals("off", StringComparison.OrdinalIgnoreCase)
             || arg.Equals("clear", StringComparison.OrdinalIgnoreCase))
            { int n = s_mine.Count; ClearMarkers(); Say("cleared " + n + " lake marker(s)."); return; }

            if (arg.Equals("help", StringComparison.OrdinalIgnoreCase) || arg == "?")
            { Help(); return; }

            if (!Lakes.Ready)
            {
                Say("lakes: not solved yet (" + Lakes.State + "). The fill takes about "
                    + "64 ticks after the planet is bound -- try again in a moment.");
                return;
            }
            if (Lakes.CatalogueCount <= 0) { Say("lakes: the catalogue is empty."); return; }

            if (arg.Length == 0) { Report(); return; }

            // "/lakes gps"  -> all of them;  "/lakes gps 3" / "/lakes 3" -> one
            bool gps = false;
            if (arg.StartsWith("gps", StringComparison.OrdinalIgnoreCase))
            { gps = true; arg = arg.Substring(3).Trim(); }

            if (arg.Length == 0) { if (gps) { MarkAll(); return; } Report(); return; }

            int which;
            if (!int.TryParse(arg, out which)) { Help(); return; }
            if (which < 1 || which > Lakes.CatalogueCount)
            { Say("lakes: pick 1.." + Lakes.CatalogueCount + "."); return; }
            MarkOne(which - 1, true);
        }

        /// <summary>
        /// THE SEABED COMMANDS LIVE HERE because this file already owns the only chat hook in
        /// the mod, and a second MessageEntered handler is a second thing to forget to unhook.
        ///
        /// `paint` IS DELIBERATELY AWKWARD TO REACH. It calls IMyStorage.WriteRange, which is
        /// written into the save and survives removing this mod, so it is not a toggle in a
        /// config file that someone flips without reading -- it is typed, it states what it is
        /// about to do, and it does one bounded radius per invocation.
        /// </summary>
        /// <summary>
        /// What the water is doing to the player, as NUMBERS. The owner's complaint about the old
        /// buoyancy was "I never actually got to see it working" -- so this reports the asked-for
        /// velocity change AND how much of it the engine discarded, which is the one measurement
        /// that distinguishes "not computed" from "computed and thrown away".
        /// </summary>
        static bool Swimming(string arg)
        {
            if (arg.Length == 0 || arg.Equals("status", StringComparison.OrdinalIgnoreCase))
            { Say(Buoyancy.Report()); Say(GridBuoyancy.Report()); return true; }

            // ---- THE ANIMATION PROOF ----
            // Deliberately manual. The mechanism was found by reading AC_Astronaut.sbc, but
            // whether the astronaut VISIBLY moves is an in-engine question, and "it compiled" has
            // already been mistaken for "it worked" once on exactly this feature.
            if (arg.StartsWith("anim", StringComparison.OrdinalIgnoreCase))
            {
                string clip = arg.Length > 4 ? arg.Substring(4).Trim() : "";
                var ch = PlanetWater.LocalCharacter();
                if (ch == null) { Say("swim: no local character."); return true; }
                Say(SwimAnim.Play(ch, clip));
                return true;
            }

            if (arg.StartsWith("route", StringComparison.OrdinalIgnoreCase))
            {
                string n = arg.Substring(5).Trim();
                if (n == "0") SwimAnim.Which = SwimAnim.Route.CharacterEvent;
                else if (n == "1") SwimAnim.Which = SwimAnim.Route.ControllerTryGet;
                else if (n == "2") SwimAnim.Which = SwimAnim.Route.ControllerGet;
                else { Say("swim route 0|1|2 -- 0 CharacterEvent (control), 1 TryGet, 2 Get"); return true; }
                Say("swim: animation route is now " + SwimAnim.Which);
                return true;
            }

            if (arg.Equals("clips", StringComparison.OrdinalIgnoreCase))
            {
                // Read out of Content/Data/Emotes.sbc -- 58 subtypes ship. These are real names,
                // not invented ones, so a miss means the route is wrong and not the spelling.
                Say("shipped clips you can try with '/swim anim <name>':");
                Say("  Stretching  Dance  DanceDisco1  DanceDisco2  Salute  Charge  Cold");
                Say("  LookingAround  CheckWrist  Drunk  GotHit  Yelling  Whatever  Angry");
                Say("  PointForward  PointDown  ComeHereBaby  FingerGuns  AssistCome");
                Say("A real swim clip is a .mwm authored in Blender, shipped as an");
                Say("AnimationDefinition -- these prove the MECHANISM with no art.");
                return true;
            }

            if (arg.Equals("where", StringComparison.OrdinalIgnoreCase))
            { Say(Buoyancy.Where()); return true; }

            if (arg.Equals("reset", StringComparison.OrdinalIgnoreCase))
            { Buoyancy.Reset(); Say("swim: counters reset."); return true; }

            if (arg.Equals("velocity", StringComparison.OrdinalIgnoreCase))
            { Buoyancy.Release(); Buoyancy.Mode = Buoyancy.How.Velocity; Say("swim: mode VELOCITY -- we set the speed."); return true; }

            if (arg.Equals("force", StringComparison.OrdinalIgnoreCase))
            { Buoyancy.Release(); Buoyancy.Mode = Buoyancy.How.Force; Say("swim: mode FORCE -- AddForce before the step."); return true; }

            if (arg.Equals("gravity", StringComparison.OrdinalIgnoreCase) || arg.Equals("g", StringComparison.OrdinalIgnoreCase))
            {
                Buoyancy.Mode = Buoyancy.How.GravityOverride;
                Say("swim: mode GRAVITY -- effective gravity applies buoyancy and drag.");
                return true;
            }

            if (arg.Equals("linearvel", StringComparison.OrdinalIgnoreCase) || arg.Equals("lv", StringComparison.OrdinalIgnoreCase))
            {
                Buoyancy.Release(); Buoyancy.Mode = Buoyancy.How.LinearVel;
                Say("swim: mode LINEARVEL -- the LinearVelocity setter instead of SetSpeeds.");
                return true;
            }

            if (arg.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                Buoyancy.Release(); Buoyancy.Mode = Buoyancy.How.Off;
                Say("swim: mode OFF -- the old AfterSimulation force path takes it back, unchanged.");
                return true;
            }

            Say("/swim            what the water is doing to you, with numbers");
            Say("/swim velocity   we integrate and SET your speed (default)");
            Say("/swim force      AddForce, but before the step, for comparison");
            Say("/swim lv         the LinearVelocity setter instead of SetSpeeds");
            Say("/swim gravity    buoyancy and drag through effective gravity (default)");
            Say("/swim off        hand it back to the old path");
            Say("/swim where      every number that decides if you are wet, here");
            Say("/swim anim <clip> fire an animation at your astronaut NOW");
            Say("/swim clips      shipped clip names that need no art");
            Say("/swim route 0|1|2  which animation route to use");
            Say("/swim reset      zero the counters");
            return true;
        }

        static bool Seabed(string arg)
        {
            if (arg.Length == 0 || arg.Equals("status", StringComparison.OrdinalIgnoreCase))
            { Say(SeaFloor.Report()); Say(SeaBed.Report()); Say("seabed shaping: removed; water surface and material-only paint remain."); return true; }

            if (arg.Equals("trees", StringComparison.OrdinalIgnoreCase))
            {
                SeaFloor.CullItems = !SeaFloor.CullItems;
                // Turning it ON also clears the died-after-6-failures latch. Without this the
                // toggle reported ON while `s_cullDead` kept it off, which is a switch that lies.
                if (SeaFloor.CullItems) SeaFloor.ReviveCulling();
                Say("seabed: underwater tree culling " + (SeaFloor.CullItems ? "ON" : "OFF")
                    + ". This is runtime state only -- a reload brings the trees back either way.");
                return true;
            }

            if (arg.Equals("paint", StringComparison.OrdinalIgnoreCase))
            {
                if (SeaFloor.Painting) { Say("seabed: already painting. /seabed stop to cancel."); return true; }
                Vector3D at = EyePosition();
                if (at == Vector3D.Zero) { Say("seabed: no camera to paint around."); return true; }
                Say(SeaFloor.QueuePaint(at));
                Say("seabed: /seabed stop cancels it. Material only -- the terrain SHAPE is never"
                    + " touched, so nothing can collapse.");
                return true;
            }

            if (arg.Equals("preview", StringComparison.OrdinalIgnoreCase)
             || arg.Equals("bed preview", StringComparison.OrdinalIgnoreCase)
             || arg.Equals("bed", StringComparison.OrdinalIgnoreCase)
             || arg.Equals("fill", StringComparison.OrdinalIgnoreCase))
            {
                Say("seabed: terrain shaping was removed because it did not work reliably. Water rendering is unchanged.");
                return true;
            }

            // ---- WHAT THE WATER DOES TO YOU: read it, and switch it off. -----------------
            if (arg.StartsWith("drown", StringComparison.OrdinalIgnoreCase))
            {
                string a = arg.Length > 5 ? arg.Substring(5).Trim() : "";
                if (a.Equals("off", StringComparison.OrdinalIgnoreCase)) Drown.Enabled = false;
                else if (a.Equals("on", StringComparison.OrdinalIgnoreCase)) Drown.Enabled = true;
                else if (a.Equals("breath", StringComparison.OrdinalIgnoreCase))
                    Drown.BreathingEnabled = !Drown.BreathingEnabled;
                else if (a.Equals("crush", StringComparison.OrdinalIgnoreCase))
                    Drown.CrushEnabled = !Drown.CrushEnabled;
                Say(Drown.Report());
                Say("  breathing " + (Drown.BreathingEnabled ? "on" : "OFF")
                    + ", crush " + (Drown.CrushEnabled ? "on" : "OFF")
                    + "; hold " + Drown.BreathHoldSeconds.ToString("0") + " s then "
                    + Drown.DrownHpPerSecond.ToString("0.0") + " HP/s; suit rated "
                    + Drown.SuitRatedKPa.ToString("0") + " kPa (~"
                    + (Drown.SuitRatedKPa * 1000.0 / (1025.0 * 9.81)).ToString("0") + " m of sea water)");
                Say("  an OPEN visor under water drowns you and cannot be crushed; a SEALED one");
                Say("  breathes and floats and takes the whole column. /seabed drown off|breath|crush");
                return true;
            }

            if (arg.Equals("stop", StringComparison.OrdinalIgnoreCase))
            {
                SeaFloor.CancelPaint();
                Say("seabed: manual material paint cancelled."); return true;
            }

            if (arg.StartsWith("material", StringComparison.OrdinalIgnoreCase))
            {
                string m = arg.Substring(8).Trim();
                if (m.Length == 0) { Say("seabed: material is " + SeaFloor.BedMaterial); return true; }
                SeaFloor.BedMaterial = m;
                Say("seabed: material set to " + m + " (checked when painting starts).");
                return true;
            }
            Say("/seabed            what the floor looks like and what has been culled");
            Say("/seabed trees      toggle culling trees under the water (runtime only)");
            Say("/seabed paint      WRITES THE SAVE: paint the bed material near you");
            Say("/seabed stop       cancel manual material paint");
            Say("/seabed drown      drowning and crush: read it, or switch it off");
            Say("/seabed material <subtype>");
            return true;
        }

        static void Help()
        {
            Say("/water perf       recent Fathom simulation and surface timings");
            Say("/water perf reset clear the timing window");
            Say("/lakes            the catalogue, nearest first");
            Say("/lakes gps        a HUD marker on every catalogued lake");
            Say("/lakes gps 3      a marker on lake 3 only");
            Say("/lakes off        remove the markers");
            Say("/seabed           the sea floor: culling and material");
            Say("/swim             buoyancy and drag on you, measured");
        }

        // ---------------------------------------------------------------- report

        /// <summary>
        /// NEAREST FIRST, not biggest first. The log prints the catalogue biggest
        /// first because that is how it was built, and that ordering is the right
        /// one for "how much lake is there". It is the wrong one for "where do I
        /// go", which is this question: the 612 km2 lake is at latitude -85 and
        /// the useful answer is usually the 33 km2 one over the next ridge.
        /// </summary>
        static void Report()
        {
            Vector3D centre = PlanetWater.Centre;
            Vector3D eye = EyePosition();
            Vector3D up = eye - centre;
            double eyeLen = up.Length();
            bool haveMe = eyeLen > 1.0;
            if (haveMe) up /= eyeLen;

            int n = Lakes.CatalogueCount;
            var order = new int[n];
            var dist = new double[n];
            for (int i = 0; i < n; i++)
            {
                order[i] = i;
                dist[i] = haveMe ? SurfaceDistance(up, Lakes.CatDir(i), Lakes.CatLevelM(i))
                                 : -Lakes.CatAreaKm2(i);
            }
            // n is 24. An insertion sort is the whole of it and allocates nothing.
            for (int i = 1; i < n; i++)
                for (int j = i; j > 0 && dist[order[j]] < dist[order[j - 1]]; j--)
                { int tmp = order[j]; order[j] = order[j - 1]; order[j - 1] = tmp; }

            Say("lakes: " + Lakes.LakeCount + " on this planet, "
                + Lakes.OverflowCount + " overflowing; catalogue holds the "
                + n + " largest" + (haveMe ? ", nearest first:" : ":"));
            int show = n < 8 ? n : 8;
            for (int k = 0; k < show; k++)
            {
                int i = order[k];
                string where = haveMe
                    ? (Km(dist[i]) + " " + Bearing(up, eye - centre, Lakes.CatDir(i)))
                    : ("lat " + Lakes.CatLatDeg(i).ToString("0.0")
                       + " lon " + Lakes.CatLonDeg(i).ToString("0.0"));
                Say("  " + (i + 1).ToString("00") + "  " + Lakes.CatAreaKm2(i).ToString("0.0")
                    + " km2, " + Lakes.CatDepthM(i).ToString("0") + " m deep"
                    + (Lakes.CatOverflowing(i) ? ", OVERFLOWING" : "") + "  --  " + where);
            }
            if (show < n) Say("  ... and " + (n - show) + " more. /lakes gps marks them all.");
            Say("/lakes gps  puts these on your HUD.");
        }

        // --------------------------------------------------------------- markers

        static void MarkAll()
        {
            ClearMarkers();
            int made = 0;
            for (int i = 0; i < Lakes.CatalogueCount; i++)
                if (Lakes.CatAreaKm2(i) >= MinAreaKm2 && MarkOne(i, false)) made++;
            Say(made > 0
                ? ("lakes: " + made + " marker(s) on your HUD. /lakes off to remove them.")
                : "lakes: no markers could be placed.");
        }

        static bool MarkOne(int i, bool chatty)
        {
            var gps = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.GPS;
            if (gps == null) { if (chatty) Say("lakes: no GPS collection."); return false; }

            Vector3D centre = PlanetWater.Centre;
            if (centre == Vector3D.Zero && !PlanetWater.Bound)
            { if (chatty) Say("lakes: no ocean bound, so no planet centre to measure from."); return false; }

            // A DIRECTION TIMES THE LAKE'S OWN SURFACE RADIUS -- not the sea radius.
            // Lake 02 sits at r=61548 and the ocean at 60682; marking it at sea
            // radius would put the waypoint 866 m underground and the HUD arrow
            // would point into a hillside.
            Vector3D pos = centre + Lakes.CatDir(i) * Lakes.CatLevelM(i);

            string name = "Lake " + (i + 1).ToString("00") + "  "
                        + Lakes.CatAreaKm2(i).ToString("0.0") + " km2";
            string desc = "Hopeless Fathom: inland lake " + (i + 1) + " of "
                        + Lakes.CatalogueCount + ".\n"
                        + "area " + Lakes.CatAreaKm2(i).ToString("0.0") + " km2, deepest "
                        + Lakes.CatDepthM(i).ToString("0") + " m, surface radius "
                        + Lakes.CatLevelM(i).ToString("0") + " m\n"
                        + "lat " + Lakes.CatDeepLatDeg(i).ToString("0.00")
                        + "  lon " + Lakes.CatDeepLonDeg(i).ToString("0.00") + "\n"
                        + (Lakes.CatOverflowing(i)
                           ? ("OVERFLOWING -- catchment " + Lakes.CatCatchmentKm2(i).ToString("0")
                              + " km2 feeds it past its lip\n")
                           : ("closed -- " + Lakes.CatFreeboardM(i).ToString("0")
                              + " m of lip left, catchment " + Lakes.CatCatchmentKm2(i).ToString("0")
                              + " km2\n"))
                        + (Lakes.CatAreaKm2(i) < 3.0
                           ? "UNDER ~3 km2: this is one grid cell, so its outline is the "
                             + "sampling grid's, not the terrain's."
                           : "");
            try
            {
                // temporary: true keeps it out of the saved GPS list.
                IMyGps g = gps.Create(name, desc, pos, true, true);
                if (g == null) return false;
                g.GPSColor = new Color(80, 190, 255);
                gps.AddLocalGps(g);
                s_mine.Add(g);
                if (chatty)
                    Say("lakes: marked lake " + (i + 1) + " -- "
                        + Lakes.CatAreaKm2(i).ToString("0.0") + " km2, "
                        + Lakes.CatDepthM(i).ToString("0") + " m deep.");
                return true;
            }
            catch (Exception e)
            { if (chatty) Say("lakes: GPS refused: " + e.Message); return false; }
        }

        public static void ClearMarkers()
        {
            var gps = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.GPS;
            for (int i = 0; i < s_mine.Count; i++)
            { try { if (gps != null) gps.RemoveLocalGps(s_mine[i]); } catch { } }
            s_mine.Clear();
        }

        // ------------------------------------------------------------------ maths

        static Vector3D EyePosition()
        {
            try
            {
                var cam = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.Camera;
                if (cam != null) return cam.Position;
            }
            catch { }
            return Vector3D.Zero;
        }

        /// <summary>
        /// Great-circle distance along the lake's own surface. Straight-line
        /// distance through the planet is shorter and useless: at this radius a
        /// lake a quarter of the way round reads 86 km chord against 95 km of
        /// actual travel, and the error grows with the angle.
        /// </summary>
        static double SurfaceDistance(Vector3D meUnit, Vector3D lakeUnit, double lakeR)
        {
            double dot = meUnit.X * lakeUnit.X + meUnit.Y * lakeUnit.Y + meUnit.Z * lakeUnit.Z;
            if (dot > 1.0) dot = 1.0; else if (dot < -1.0) dot = -1.0;
            return Math.Acos(dot) * lakeR;
        }

        /// <summary>Compass bearing from the player to a lake, as a word.</summary>
        static string Bearing(Vector3D meUnit, Vector3D meFull, Vector3D lakeUnit)
        {
            // North is the component of the polar axis perpendicular to local up.
            // Fathom's lake grid uses Y as the polar axis (DirOf), so north is Y
            // flattened into the tangent plane -- not an arbitrary world axis.
            Vector3D pole = new Vector3D(0, 1, 0);
            Vector3D north = pole - meUnit * (pole.X * meUnit.X + pole.Y * meUnit.Y + pole.Z * meUnit.Z);
            double nl = north.Length();
            if (nl < 1e-6) return "(at a pole)";
            north /= nl;
            Vector3D east = Vector3D.Cross(north, meUnit);
            Vector3D to = lakeUnit - meUnit * (lakeUnit.X * meUnit.X + lakeUnit.Y * meUnit.Y + lakeUnit.Z * meUnit.Z);
            double tl = to.Length();
            if (tl < 1e-9) return "(here)";
            to /= tl;
            double n = north.X * to.X + north.Y * to.Y + north.Z * to.Z;
            double e = east.X * to.X + east.Y * to.Y + east.Z * to.Z;
            double deg = Math.Atan2(e, n) * 180.0 / Math.PI;
            if (deg < 0) deg += 360.0;
            string[] pt = { "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE",
                            "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW" };
            int idx = (int)Math.Floor((deg + 11.25) / 22.5) % 16;
            return pt[idx] + " (" + deg.ToString("0") + " deg)";
        }

        static string Km(double metres)
        {
            if (metres < 1000.0) return metres.ToString("0") + " m";
            return (metres / 1000.0).ToString(metres < 100000.0 ? "0.0" : "0") + " km";
        }

        static void Say(string m)
        {
            
            try { FathomLog.Line("  -> " + m); } catch { }
try { MyAPIGateway.Utilities.ShowMessage("Fathom", m); } catch { }
        }
    }
}
