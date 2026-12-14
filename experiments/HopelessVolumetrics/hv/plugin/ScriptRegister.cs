// GETTING INTO THE SCREEN'S OWN SCRIPT LIST.
//
// Read out of Sandbox.Game.dll rather than assumed (ikdasm,
// MyTextSurfaceScriptFactory::LoadScripts, 2026-10-25):
//
//     m_scripts.Clear();
//     RegisterFromAssembly(Assembly.GetExecutingAssembly());
//     RegisterFromAssembly(MySession.Static.ScriptManager.Scripts.Values);
//     RegisterFromAssembly(MyPlugins.GameAssembly);
//     RegisterFromAssembly(MyPlugins.UserAssemblies);
//
// Four sources: the game itself, the world's MOD script assemblies, and the
// two sets of assemblies that VRage's own plugin loader knows about. A Pulsar
// plugin is loaded by Pulsar, not by MyPlugins.RegisterUserAssemblyFiles, so
// it is in none of them and its screen scripts would never be offered.
//
// So this adds the assembly itself, with the factory's own public method,
// AFTER the game has filled the list - which is also why the list is CLEARED
// at the top of LoadScripts and why registering any earlier would be undone.
// RegisterFromAssembly writes into a dictionary keyed by the script's id, so
// registering twice is a replacement and not a duplicate.
//
// A Harmony postfix rather than a timer: LoadScripts runs on a world load, and
// a postfix is attached to that event exactly. Verify() is the belt to that
// braces - it reads the list back and says whether the entry is really there,
// which is what /volumetrics selftest reports.
using System;
using System.Reflection;
using HarmonyLib;
using Sandbox.Game.GameSystems.TextSurfaceScripts;

namespace HopelessVolumetrics.Plugin
{
    internal static class ScriptRegister
    {
        internal static bool Patched;
        internal static long Registrations;
        internal static string LastError;

        internal static void Apply(Harmony harmony)
        {
            try
            {
                var target = AccessTools.Method(
                    typeof(MyTextSurfaceScriptFactory), "LoadScripts");
                if (target == null)
                {
                    LastError = "MyTextSurfaceScriptFactory.LoadScripts not found";
                    Log.Line("screen script: " + LastError);
                    return;
                }
                harmony.Patch(target, null, new HarmonyMethod(
                    typeof(ScriptRegister).GetMethod("After",
                        BindingFlags.Static | BindingFlags.NonPublic)));
                Patched = true;
                Log.Line("screen script: LoadScripts patched; \""
                         + WeatherScreen.DisplayName
                         + "\" will be offered on every screen");
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Log.Ex("ScriptRegister.Apply", e);
            }
        }

        static void After()
        {
            try
            {
                var f = MyTextSurfaceScriptFactory.Instance;
                if (f == null) { LastError = "no factory instance"; return; }
                f.RegisterFromAssembly(typeof(WeatherScreen).Assembly);
                Registrations++;
                LastError = null;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Log.Ex("ScriptRegister.After", e);
            }
        }

        /// <summary>Is the entry really in the list the terminal reads? Answers
        /// from the factory's own dictionary, not from whether the patch
        /// applied - "the hook ran" and "the screen offers it" are different
        /// claims and only the second one matters.</summary>
        internal static bool Verify(out int total)
        {
            total = 0;
            try
            {
                var f = MyTextSurfaceScriptFactory.Instance;
                if (f == null) return false;
                bool found = false;
                foreach (var kv in f.Scripts)
                {
                    total++;
                    if (kv.Key == WeatherScreen.Id) found = true;
                }
                return found;
            }
            catch (Exception e) { LastError = e.Message; return false; }
        }

        internal static string Status()
        {
            int total;
            bool ok = Verify(out total);
            return "screen script " + (ok ? "registered" : "NOT REGISTERED")
                 + " (" + total + " scripts offered, patch "
                 + (Patched ? "on" : "OFF") + ", " + Registrations
                 + " registrations"
                 + (LastError != null ? ", last error " + LastError : "") + ")";
        }
    }
}
