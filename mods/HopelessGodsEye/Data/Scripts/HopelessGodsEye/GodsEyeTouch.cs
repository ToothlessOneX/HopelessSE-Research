// TOUCH, WITHOUT ANOTHER MOD.
//
// The player's aim is the cursor: a ray from the game camera, read EVERY game
// tick (60 a second), not only when the screens redraw. Where the ray meets a
// screen's rectangle gives the surface pixel, and each press and release is
// queued in that screen's TouchLatch with the pixel it happened at. So:
//
//   missed clicks     every tick is read and every edge is queued, so a click
//                     shorter than a redraw still lands
//   cursor offset     the rectangle is the screen's real surface. Plain LCD
//                     panels use their box face; anything else (or anything
//                     that feels off) is calibrated once by aiming at three
//                     crosses, and the result is kept per block type
//   range and angle   the ray-plane test has no angle limit. Reach is
//                     TouchRange metres (default 6, up to 50) from the
//                     character, measured from the head, not the third-person
//                     camera
//   clicks fire tools while the aim is on a touchable screen, the tool and
//                     weapon buttons, the toolbar wheel and the camera zoom are
//                     switched off for that player, and back on the moment the
//                     aim leaves
//
// Switching a player's controls off is a server call
// (MyVisualScriptLogicProvider.SetPlayerInputBlacklistState, a server-invoked
// broadcast). A client asks the server over a mod message; the server checks
// who sent it and only ever changes that sender's own controls. The game
// clears every such block when a world unloads. Where the broadcast does not
// reach the local player (a listen-server host), any shot already started is
// stopped every tick instead, and the log says which way this game is going.
//
// KEYS: with Keys=on, the number keys and arrows act on the screen under the
// aim (Shortcuts in the core): 1-6 vision modes, 7/8/9 views, 0 auto, arrows
// target and zoom. While the aim is on such a screen the toolbar slot controls
// are switched off the same way (server call), so 1-0 do not change tools.
// The first shortcut press measures it: the slot control must read as not pressed.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Sandbox.Game;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace HopelessGodsEye
{
    public static class Touch
    {
        /// <summary>Mod message channel. Any number no other mod uses.</summary>
        public const ushort Channel = 39517;
        const byte MsgVersion = 1;
        const string CalFile = "touch-calibration.txt";

        static readonly MyStringId[] Guarded =
        {
            MyControlsSpace.PRIMARY_TOOL_ACTION, MyControlsSpace.SECONDARY_TOOL_ACTION,
            MyControlsSpace.TOOLBAR_NEXT_ITEM, MyControlsSpace.TOOLBAR_PREV_ITEM,
            MyControlsSpace.CAMERA_ZOOM_IN, MyControlsSpace.CAMERA_ZOOM_OUT,
        };
        static readonly MyStringId[] SlotGuard =
        {
            MyControlsSpace.SLOT1, MyControlsSpace.SLOT2, MyControlsSpace.SLOT3, MyControlsSpace.SLOT4, MyControlsSpace.SLOT5,
            MyControlsSpace.SLOT6, MyControlsSpace.SLOT7, MyControlsSpace.SLOT8, MyControlsSpace.SLOT9, MyControlsSpace.SLOT0,
        };
        static readonly VRage.Input.MyKeys[] KeyOf =
        {
            VRage.Input.MyKeys.D1, VRage.Input.MyKeys.D2, VRage.Input.MyKeys.D3, VRage.Input.MyKeys.D4, VRage.Input.MyKeys.D5,
            VRage.Input.MyKeys.D6, VRage.Input.MyKeys.D7, VRage.Input.MyKeys.D8, VRage.Input.MyKeys.D9, VRage.Input.MyKeys.D0,
            VRage.Input.MyKeys.Left, VRage.Input.MyKeys.Right, VRage.Input.MyKeys.Up, VRage.Input.MyKeys.Down,
        };
        static bool s_keyProbed;
        public static int KeyPresses;
        public static string KeyProbe = "not measured yet";
        /// <summary>0 nothing switched off, 1 tools, 2 tools and toolbar slots.</summary>
        static int s_level;

        // ---- client ----
        static GodsEyeScript s_aimed;
        static bool s_downOnScreen;     // the press that is held began on s_aimed
        static int s_lastSend;
        static int s_probe = -1;        // -1 unknown, 0 broadcast did not reach us, 1 it did
        static int s_probeTicks;
        static readonly Dictionary<string, ScreenRect> s_cal = new Dictionary<string, ScreenRect>();
        static bool s_calLoaded;

        // ---- server ----
        static readonly Dictionary<long, int> s_serverBlocked = new Dictionary<long, int>();
        static readonly List<long> s_expired = new List<long>();
        static bool s_handler;

        // ---- for the minute log ----
        public static int Presses, Clicks, AimTicks, Calibrations, Messages, Refused, Stops;
        /// <summary>-1 not measured, 0 the server's switch-off did not reach this machine (shots are stopped each tick), 1 it did.</summary>
        public static int Probe { get { return s_probe; } }
        public static string Path = "none yet";

        public static void Load()
        {
            try
            {
                if (MyAPIGateway.Multiplayer != null)
                {
                    MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(Channel, OnMessage);
                    s_handler = true;
                }
            }
            catch (Exception e) { Credit.Log("touch: could not register the message handler: " + e.Message); }
        }

        public static void Unload()
        {
            try { if (s_handler) MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(Channel, OnMessage); }
            catch { }
            s_handler = false;
            // The world is going away and the game clears every input block as
            // it unloads; nothing to send. Forget our side.
            s_aimed = null; s_level = 0; s_downOnScreen = false; s_probe = -1; s_keyProbed = false;
            s_serverBlocked.Clear(); s_serverLevel.Clear(); s_cal.Clear(); s_calLoaded = false;
        }

        // =====================================================================
        // CLIENT: every tick, before simulation, on any machine with a player.
        // =====================================================================
        public static void ClientTick(int tick)
        {
            var input = MyAPIGateway.Input;
            var session = MyAPIGateway.Session;
            var cam = session != null ? session.Camera : null;
            var player = session != null ? session.Player : null;
            if (input == null || cam == null || player == null) { Leave(tick); return; }

            bool busy = false;
            try { busy = MyAPIGateway.Gui.IsCursorVisible || MyAPIGateway.Gui.ChatEntryVisible; } catch { }

            MatrixD cm = cam.WorldMatrix;
            Vector3D from = cm.Translation, dir = cm.Forward;
            double extra = 0;
            var ch = player.Character;
            if (ch != null)
            {
                MatrixD w = ch.WorldMatrix;
                Vector3D head = w.Translation + w.Up * 1.6;
                extra = Math.Max(0, Vector3D.Distance(from, head) - 0.3);
            }

            // Which screen is the aim on? The nearest one wins.
            GodsEyeScript best = null;
            float bx = 0, by = 0;
            double bt = double.MaxValue;
            bool calibrating = false;
            Vector3D calHit = Vector3D.Zero;
            if (!busy)
            {
                var live = GodsEyeScript.Live;
                for (int i = 0; i < live.Count; i++)
                {
                    var s = live[i];
                    if (!s.TouchEnabled) continue;
                    double t;
                    if (s.Calibrating)
                    {
                        Vector3D hit;
                        if (s.HitModel(from, dir, extra, out hit, out t) && t < bt) { best = s; bt = t; calibrating = true; calHit = hit; }
                        continue;
                    }
                    float x, y;
                    if (s.TryAim(from, dir, extra, out x, out y, out t) && t < bt) { best = s; bt = t; bx = x; by = y; calibrating = false; }
                }
            }

            bool down = input.IsLeftMousePressed();
            bool pressed = input.IsNewLeftMousePressed();
            bool released = input.IsNewLeftMouseReleased();
            int wheel = input.DeltaMouseScrollWheelValue();
            int notches = wheel == 0 ? 0 : (wheel > 0 ? Math.Max(1, wheel / 120) : Math.Min(-1, wheel / 120));

            // The aim moved off a screen: that screen sees the aim leave, and a
            // held press ends there without a click.
            if (s_aimed != null && s_aimed != best)
            {
                s_aimed.Latch.Move(false, 0, 0, false);
                if (s_downOnScreen) s_aimed.Latch.Release(false, 0, 0);
                s_downOnScreen = false;
            }
            s_aimed = best;

            if (best != null)
            {
                AimTicks++;
                if (calibrating)
                {
                    if (pressed) { Presses++; Calibrations++; best.CalibrationPoint(calHit); }
                    if (input.IsNewRightMousePressed()) best.CancelCalibration();
                }
                else
                {
                    best.Latch.Move(true, bx, by, down);
                    if (pressed) { best.Latch.Press(bx, by); s_downOnScreen = true; Presses++; }
                    if (released && s_downOnScreen) { best.Latch.Release(true, bx, by); s_downOnScreen = false; Clicks++; }
                    if (notches != 0) best.Latch.Wheel(notches);
                    if (best.KeysEnabled)
                        for (int k = 0; k < KeyOf.Length; k++)
                            if (input.IsNewKeyPressed(KeyOf[k]))
                            {
                                best.Latch.Key((EyeKey)(k + 1)); KeyPresses++;
                                if (k < 10 && !s_keyProbed && s_level == 2 && tick - s_lastSend > 30)
                                {
                                    // Measure it once: the slot control must read as not pressed.
                                    s_keyProbed = true;
                                    bool slot = input.IsNewGameControlPressed(SlotGuard[k]) || input.IsGameControlPressed(SlotGuard[k]);
                                    KeyProbe = slot ? "FAILED: toolbar slot still reads as pressed" : "confirmed: toolbar slot reads as not pressed";
                                    Credit.Log("touch: shortcut key " + KeyOf[k] + ", slot block " + KeyProbe);
                                }
                            }
                }
            }
            else if (released) s_downOnScreen = false;

            Guard(best == null ? 0 : (!calibrating && best.KeysEnabled ? 2 : 1), tick, down || input.IsRightMousePressed());
        }

        static void Leave(int tick)
        {
            if (s_aimed != null) { s_aimed.Latch.Move(false, 0, 0, false); if (s_downOnScreen) s_aimed.Latch.Release(false, 0, 0); }
            s_aimed = null; s_downOnScreen = false;
            Guard(0, tick, false);
        }

        /// <summary>Tools off while the aim is on a screen, on again when it leaves.</summary>
        static void Guard(int level, int tick, bool buttonHeld)
        {
            if (level != s_level || (level > 0 && tick - s_lastSend > 120))
            {
                if (level != s_level && level > 0) s_probeTicks = 0;
                s_level = level;
                s_lastSend = tick;
                Request(level);
            }
            if (s_level == 0) return;

            // Did the switch-off reach this machine? While the button is held on a
            // screen, the game control reads as not pressed if it did.
            if (buttonHeld && s_probe < 0 && ++s_probeTicks > 20)
            {
                bool reached = !MyAPIGateway.Input.IsGameControlPressed(MyControlsSpace.PRIMARY_TOOL_ACTION)
                            && !MyAPIGateway.Input.IsGameControlPressed(MyControlsSpace.SECONDARY_TOOL_ACTION);
                s_probe = reached ? 1 : 0;
                Path += reached ? ", confirmed here" : ", did not reach here: stopping shots each tick";
                Credit.Log("touch: tool switch-off " + (reached ? "confirmed on this machine (" : "did NOT reach this machine (") + Path + ")");
            }
            if (buttonHeld && s_probe != 1) StopShooting();
        }

        static void StopShooting()
        {
            try
            {
                var ce = MyAPIGateway.Session.ControlledObject as Sandbox.Game.Entities.IMyControllableEntity;
                if (ce == null) return;
                ce.EndShoot(MyShootActionEnum.PrimaryAction);
                ce.EndShoot(MyShootActionEnum.SecondaryAction);
                Stops++;
            }
            catch { }
        }

        static void Request(int level)
        {
            try
            {
                if (MyAPIGateway.Multiplayer == null || MyAPIGateway.Multiplayer.IsServer)
                {
                    var p = MyAPIGateway.Session.Player;
                    if (p != null) ServerApply(p.IdentityId, level, GodsEyeSession.Tick);
                    if (Path == "none yet") Path = "server call";
                }
                else
                {
                    MyAPIGateway.Multiplayer.SendMessageToServer(Channel, new byte[] { MsgVersion, (byte)level }, true);
                    if (Path == "none yet") Path = "asked the server";
                }
            }
            catch (Exception e) { Credit.Log("touch: tool switch-off request failed: " + e.Message); }
        }

        // =====================================================================
        // SERVER
        // =====================================================================
        static void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                if (MyAPIGateway.Multiplayer == null || !MyAPIGateway.Multiplayer.IsServer) return;
                Messages++;
                if (data == null || data.Length != 2 || data[0] != MsgVersion) { Refused++; return; }
                long identity = MyAPIGateway.Players.TryGetIdentityId(sender);
                if (identity == 0) { Refused++; return; }
                ServerApply(identity, Math.Min(2, (int)data[1]), GodsEyeSession.Tick);
            }
            catch (Exception e) { Credit.Log("touch: bad message: " + e.Message); }
        }

        static void ServerApply(long identity, int level, int tick)
        {
            int had;
            if (!s_serverLevel.TryGetValue(identity, out had)) had = 0;
            if (level > 0) { s_serverBlocked[identity] = tick; s_serverLevel[identity] = level; }
            else { s_serverBlocked.Remove(identity); s_serverLevel.Remove(identity); }
            if (had == level) return;     // a keep-alive, already so
            if ((had > 0) != (level > 0))
                for (int i = 0; i < Guarded.Length; i++)
                    MyVisualScriptLogicProvider.SetPlayerInputBlacklistState(Guarded[i].String, identity, level == 0);
            if ((had == 2) != (level == 2))
                for (int i = 0; i < SlotGuard.Length; i++)
                    MyVisualScriptLogicProvider.SetPlayerInputBlacklistState(SlotGuard[i].String, identity, level != 2);
        }
        static readonly Dictionary<long, int> s_serverLevel = new Dictionary<long, int>();

        /// <summary>A client that stops talking (crash, lost packet) gets its
        /// controls back after five seconds.</summary>
        public static void ServerTick(int tick)
        {
            if (s_serverBlocked.Count == 0) return;
            s_expired.Clear();
            foreach (var kv in s_serverBlocked) if (tick - kv.Value > 300) s_expired.Add(kv.Key);
            for (int i = 0; i < s_expired.Count; i++) ServerApply(s_expired[i], 0, tick);
        }

        // =====================================================================
        // CALIBRATION STORE: one rectangle per block type and surface, kept in
        // the player's own local storage for this mod, so every screen of that
        // type in every world is right once one has been calibrated.
        // =====================================================================
        public static bool TryGetCalibration(string key, out ScreenRect r)
        {
            LoadCalibrations();
            return s_cal.TryGetValue(key, out r);
        }

        public static void SaveCalibration(string key, ScreenRect r)
        {
            LoadCalibrations();
            s_cal[key] = r;
            WriteCalibrations();
        }

        public static void ForgetCalibration(string key)
        {
            LoadCalibrations();
            if (s_cal.Remove(key)) WriteCalibrations();
        }

        static void WriteCalibrations()
        {
            try
            {
                using (var w = MyAPIGateway.Utilities.WriteFileInLocalStorage(CalFile, typeof(Touch)))
                {
                    w.WriteLine("# God's Eye touch calibration: block type|surface, then O U V in the block's frame (metres)");
                    foreach (var kv in s_cal)
                    {
                        var v = kv.Value;
                        w.WriteLine(kv.Key + "\t" + F(v.O) + " " + F(v.U) + " " + F(v.V));
                    }
                }
            }
            catch (Exception e) { Credit.Log("touch: could not save calibration: " + e.Message); }
        }

        static void LoadCalibrations()
        {
            if (s_calLoaded) return;
            s_calLoaded = true;
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInLocalStorage(CalFile, typeof(Touch))) return;
                using (var r = MyAPIGateway.Utilities.ReadFileInLocalStorage(CalFile, typeof(Touch)))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        if (line.Length == 0 || line[0] == '#') continue;
                        int tab = line.IndexOf('\t');
                        if (tab <= 0) continue;
                        var n = line.Substring(tab + 1).Split(' ');
                        if (n.Length != 9) continue;
                        double[] d = new double[9];
                        bool ok = true;
                        for (int i = 0; i < 9; i++)
                            ok &= double.TryParse(n[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d[i]);
                        if (!ok) continue;
                        var rect = new ScreenRect { O = new V3(d[0], d[1], d[2]), U = new V3(d[3], d[4], d[5]), V = new V3(d[6], d[7], d[8]), Valid = true };
                        s_cal[line.Substring(0, tab)] = rect;
                    }
                }
                Credit.Log("touch: " + s_cal.Count + " calibrated screen type(s) loaded");
            }
            catch (Exception e) { Credit.Log("touch: could not read calibration: " + e.Message); }
        }

        static string F(V3 v)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return v.X.ToString("R", c) + " " + v.Y.ToString("R", c) + " " + v.Z.ToString("R", c);
        }
    }
}
