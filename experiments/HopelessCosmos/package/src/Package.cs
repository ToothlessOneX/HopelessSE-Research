// HOPELESS COSMOS -- THE PACKAGE'S ONE ENTRY (2026-11-08). Pulsar loads one plugin from this DLL: this one. It runs the three systems in
// order -- Cosmos (the sky and the planets it makes), then Waters (water on those planets), then Biosphere (life on that ground and water)
// -- each step wrapped and logged, so one system's fault never stops the others. Shutdown runs in the reverse order.
// Each system keeps its own folder under AppData\Roaming\SpaceEngineers (HopelessCosmos, HopelessWaters/Hydro, HopelessBiosphere) and its
// own log; this entry's own lines go to the game log and to HopelessCosmos\Package.log.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using VRage.Plugins;
using VRage.Utils;

namespace HopelessCosmos
{
    public sealed class Package : IPlugin
    {
        public const string Name = "Hopeless Cosmos", Version = "0.5.27";
        Plugin _cosmos; HopelessWaters.Plugin _waters; HopelessBiosphere.Plugin _bio;
        IReadOnlyDictionary<string, string> _assets; bool _init;
        static string _log;

        /// <summary>Pulsar calls this before Init when source assets are supplied (Waters reads its shaders from them).</summary>
        public void LoadAssets(IReadOnlyDictionary<string, string> assets) { _assets = assets; Make(); Run("Waters assets", () => _waters.LoadAssets(assets)); }

        public void Init(object gameInstance)
        {
            try { string f = Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceEngineers"), "HopelessCosmos"); Directory.CreateDirectory(f); _log = Path.Combine(f, "Package.log"); File.WriteAllText(_log, ""); } catch { }
            Log(Name + " v" + Version + " by David Mulkey (Hopeless Engineering): Hopeless Cosmos " + Plugin.Version + " + Hopeless Waters " + HopelessWaters.Plugin.Version + " + Hopeless Biosphere " + HopelessBiosphere.Plugin.Version + " in one package");
            if (_init) return; _init = true; Make();
            Standalone("HopelessWaters"); Standalone("HopelessBiosphere"); Standalone("HopelessHydro"); Standalone("HopelessWater");
            Run("Cosmos init", () => _cosmos.Init(gameInstance));
            Run("Waters init", () => _waters.Init(gameInstance));
            Run("Biosphere init", () => _bio.Init(gameInstance));
            Log("init done");
        }

        public void Update()
        {
            Run("Cosmos update", () => _cosmos.Update());
            Run("Waters update", () => _waters.Update());
            Run("Biosphere update", () => _bio.Update());
        }

        public void Dispose()
        {
            Run("Biosphere shutdown", () => { if (_bio != null) _bio.Dispose(); });
            Run("Waters shutdown", () => { if (_waters != null) _waters.Dispose(); });
            Run("Cosmos shutdown", () => { if (_cosmos != null) _cosmos.Dispose(); });
        }

        void Make()
        {
            if (_cosmos == null) _cosmos = new Plugin();
            if (_waters == null) _waters = new HopelessWaters.Plugin();
            if (_bio == null) _bio = new HopelessBiosphere.Plugin();
        }

        /// <summary>Probe: a standalone build of a system loaded beside the package would patch the game twice. Logged loudly (the Overlord
        /// turns the standalones off when the package runs).</summary>
        static void Standalone(string asmName)
        {
            try { foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) if (a != typeof(Package).Assembly && a.GetName().Name == asmName) Log("WARNING: the standalone " + asmName + " " + a.GetName().Version + " is loaded beside the package -- turn it off in Pulsar (two copies patch the game twice)"); }
            catch { }
        }

        /// <summary>One assembly holds all three systems: each system's Harmony instance patches only the [HarmonyPatch] classes in its own
        /// namespace (PatchAll on the assembly would patch the other systems' classes too, under the wrong id, and twice).</summary>
        internal static void PatchOwn(Harmony h, string ns)
        {
            // 0.5.1 (game log 2026-11-08 05:33, 0.5.0): ONLY classes with a [HarmonyPatch] attribute -- the game's Harmony ran the auxiliary
            // methods (Prepare, TargetMethod ...) of plain classes too (Cosmos Atmo.Prepare, Biosphere Sqlite.Prepare) and threw, which stopped
            // Biosphere's start. Each class in its own try: one failing patch class no longer stops the others; each one is logged.
            int n = 0, bad = 0;
            foreach (var t in AccessTools.GetTypesFromAssembly(typeof(Package).Assembly))
            {
                if (t.Namespace == null || !(t.Namespace == ns || t.Namespace.StartsWith(ns + "."))) continue;
                bool patchClass = false; foreach (var d in t.GetCustomAttributesData()) if (typeof(HarmonyAttribute).IsAssignableFrom(d.AttributeType)) { patchClass = true; break; }
                if (!patchClass) continue;
                try { h.CreateClassProcessor(t).Patch(); n++; Log(h.Id + ": patched " + t.FullName); }
                catch (Exception e) { bad++; Log(h.Id + ": PATCH CLASS FAILED " + t.FullName + ": " + e); }
            }
            Log(h.Id + ": " + n + " patch classes applied in " + ns + (bad > 0 ? ", " + bad + " FAILED" : ""));
        }

        static void Run(string label, Action a)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try { a(); } catch (Exception e) { Log(label + " FAILED: " + e); }
            if (sw.ElapsedMilliseconds > 500) Log(label + " took " + sw.ElapsedMilliseconds + " ms");   // probe: a slow step on the game thread
        }

        internal static void Log(string s)
        {
            try { MyLog.Default.WriteLineAndConsole("[Hopeless Cosmos package] " + s); } catch { }
            try { if (_log != null) File.AppendAllText(_log, DateTime.Now.ToString("HH:mm:ss.fff") + " " + s + Environment.NewLine); } catch { }
        }
    }
}
