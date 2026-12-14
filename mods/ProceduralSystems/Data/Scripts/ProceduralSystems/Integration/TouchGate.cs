using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRageMath;
using Lima.API;
using IngameTextSurface = Sandbox.ModAPI.Ingame.IMyTextSurface;
using IngameCubeBlock = VRage.Game.ModAPI.Ingame.IMyCubeBlock;
using IMyCubeBlock = VRage.Game.ModAPI.IMyCubeBlock;

namespace ProceduralSystems
{
    /// <summary>
    /// Touch, if there is any. Nothing at all if there is not.
    ///
    /// THE PROMISE THIS KEEPS
    ///
    /// Procedural Systems declares no dependencies and never will. The
    /// TouchScreenAPI mod makes the LCD map draggable and tappable; without it
    /// the map still draws and Custom Data still aims it. Nobody is told to go
    /// and install something.
    ///
    /// That is safe rather than hopeful, and it is safe because their client
    /// was read rather than assumed. TouchScreenAPI.Load registers a message
    /// handler on channel 2668820525 and sends one request on it. With their
    /// mod absent, nothing answers: no exception is raised, nothing is written
    /// to the log, and IsReady simply stays false forever. It also means a
    /// player who installs it LATER gets touch on their next world load with
    /// no further action.
    ///
    /// WHERE THEIR CODE CAME FROM, AND ON WHAT TERMS
    ///
    /// Data/Scripts/ProceduralSystems/Lima/Api/TouchScreenAPI.cs is Adriano
    /// Lima's client file, copied unchanged. Its own header says, in the
    /// author's words: "Copy this file to your mod, and add TouchScreenAPI mod
    /// as dependency." That header is the permission, and it is why the file is
    /// copied verbatim with the header intact rather than reworded. Only that
    /// one file is used. Nothing from their Touch, Utils or Apps folders is
    /// copied, and the 61 KB TouchUiKit is not used either -- the map draws its
    /// own widgets, so all that is wanted here is the cursor and the buttons.
    ///
    /// The dependency half of that instruction is deliberately NOT followed,
    /// for the reason at the top of this file. It costs their mod nothing:
    /// with it installed, everything works; without it, this mod asks nothing
    /// of anybody.
    /// </summary>
    public static class TouchGate
    {
        /// <summary>What one screen needs to know about the finger on it.</summary>
        public struct Reading
        {
            /// <summary>False whenever touch is not available for this surface.</summary>
            public bool Available;

            /// <summary>Cursor position in surface pixels. Only meaningful when Available.</summary>
            public Vector2 Cursor;

            public bool Pressed;
            public bool JustPressed;
            public bool JustReleased;
        }

        private static TouchScreenAPI _api;
        private static bool _tried;

        /// <summary>
        /// One TouchScreen per (block, surface), because that is what their API
        /// asks for and because releasing them again is our responsibility.
        /// </summary>
        private static readonly Dictionary<long, Entry> _screens = new Dictionary<long, Entry>();

        private class Entry
        {
            public TouchScreen Screen;
            public IngameTextSurface Surface;
            public IngameCubeBlock Block;
            public int LastTouchedTick;
        }

        private static int _tick;

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------

        /// <summary>
        /// Ask for the API. Called from the session component below, once.
        ///
        /// Not from a surface script: those are constructed per screen and
        /// would each register their own handler on the same channel.
        /// </summary>
        internal static void Load()
        {
            if (_tried) return;
            _tried = true;

            try
            {
                _api = new TouchScreenAPI();
                _api.Load();
            }
            catch (Exception ex)
            {
                _api = null;
                Log.Error("TouchScreenAPI could not be loaded. The system map still draws; " +
                          "it just will not be touchable.", ex);
            }
        }

        internal static void Unload()
        {
            foreach (KeyValuePair<long, Entry> kv in _screens)
            {
                try
                {
                    if (_api != null && kv.Value.Block != null && kv.Value.Surface != null)
                        _api.RemoveTouchScreen(kv.Value.Block, kv.Value.Surface);
                }
                catch { }
            }
            _screens.Clear();

            try { if (_api != null) _api.Unload(); }
            catch { }

            _api = null;
            _tried = false;
        }

        internal static void Tick()
        {
            unchecked { _tick++; }
        }

        // ------------------------------------------------------------------
        //  Per-screen
        // ------------------------------------------------------------------

        /// <summary>
        /// The current state of the finger on one surface.
        ///
        /// Registers the surface with their API the first time it is asked
        /// about, and only once their API is actually ready. Registering
        /// eagerly would mean registering into a mod that is not there.
        /// </summary>
        public static Reading Read(IMyCubeBlock block, IngameTextSurface surface)
        {
            var r = new Reading();

            if (_api == null || !_api.IsReady) return r;
            if (block == null || surface == null) return r;

            Entry e = Ensure(block, surface);
            if (e == null || e.Screen == null) return r;

            try
            {
                r.Available = e.Screen.IsOnScreen;
                if (!r.Available) return r;

                r.Cursor = e.Screen.CursorPosition;

                ButtonState m1 = e.Screen.Mouse1;
                if (m1 != null)
                {
                    r.Pressed = m1.IsPressed;
                    r.JustPressed = m1.JustPressed;
                    r.JustReleased = m1.JustReleased;
                }

                if (r.Pressed || r.JustPressed || r.JustReleased)
                    e.LastTouchedTick = _tick;
            }
            catch (Exception ex)
            {
                // Their mod being unloaded mid-session is the realistic cause.
                // Drop the screen and carry on drawing without touch.
                Log.Error("Touch reading failed; continuing without touch for this screen.", ex);
                _screens.Remove(Key(block, surface));
                return new Reading();
            }

            return r;
        }

        /// <summary>
        /// True if somebody has touched this screen in the last few seconds.
        ///
        /// Used to hold the auto-cycle off: a panel that starts stepping
        /// through planets a moment after a player selected one reads as the
        /// selection having failed.
        /// </summary>
        public static bool RecentlyTouched(IMyCubeBlock block, IngameTextSurface surface)
        {
            if (block == null || surface == null) return false;

            Entry e;
            if (!_screens.TryGetValue(Key(block, surface), out e)) return false;
            if (e.LastTouchedTick == 0) return false;

            // Session ticks, ~60 a second. Ten seconds of grace.
            return unchecked(_tick - e.LastTouchedTick) < 600;
        }

        /// <summary>
        /// The surface script is going away. Hand the TouchScreen back, or
        /// their manager keeps checking a screen that no longer draws.
        /// </summary>
        public static void Release(IMyCubeBlock block, IngameTextSurface surface)
        {
            if (block == null || surface == null) return;

            long key = Key(block, surface);
            Entry e;
            if (!_screens.TryGetValue(key, out e)) return;

            _screens.Remove(key);

            try
            {
                if (_api != null && e.Block != null && e.Surface != null)
                    _api.RemoveTouchScreen(e.Block, e.Surface);
            }
            catch { }
        }

        private static Entry Ensure(IMyCubeBlock block, IngameTextSurface surface)
        {
            long key = Key(block, surface);

            Entry e;
            if (_screens.TryGetValue(key, out e)) return e;

            var ingameBlock = block as IngameCubeBlock;
            if (ingameBlock == null) return null;

            object handle = _api.CreateTouchScreen(ingameBlock, surface);
            if (handle == null) return null;

            e = new Entry
            {
                Screen = new TouchScreen(handle),
                Surface = surface,
                Block = ingameBlock
            };

            _screens[key] = e;
            return e;
        }

        /// <summary>
        /// One key for one surface of one block.
        ///
        /// EntityId alone is not enough -- a cockpit has several surfaces and
        /// they would all share an entry, so the second screen would answer
        /// with the first one's cursor. Mixing the surface's hash in separates
        /// them without needing their index, which the surface itself does not
        /// offer here.
        /// </summary>
        private static long Key(IMyCubeBlock block, IngameTextSurface surface)
        {
            return unchecked(block.EntityId * 397L + surface.GetHashCode());
        }
    }

    /// <summary>
    /// Owns the touch API's lifetime, and nothing else.
    ///
    /// A component of its own for the same reason RichHudMenuComponent is one:
    /// the tested core must not name an optional integration. Session.cs knows
    /// nothing about touch, and the offline regression never compiles this
    /// folder.
    /// </summary>
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public class TouchGateComponent : MySessionComponentBase
    {
        public override void LoadData()
        {
            // A dedicated server draws no screens and has no cursor. Asking
            // there would be harmless but pointless.
            if (MyAPIGateway.Utilities != null && MyAPIGateway.Utilities.IsDedicated) return;

            TouchGate.Load();
        }

        public override void UpdateBeforeSimulation()
        {
            TouchGate.Tick();
        }

        protected override void UnloadData()
        {
            TouchGate.Unload();
        }
    }
}
