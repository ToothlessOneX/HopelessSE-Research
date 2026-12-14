// HOPELESS LIFE PROBE -- what order does the game do things in, and when is each
// thing safe to read?
//
// NOT FOR DISTRIBUTION. This mod exists to be deleted. It is not watermarked and
// it ships no content; it writes one text file and nothing else.
//
// WHY
// ---
// Owner: *"this would help us establish every path the game takes during a
// playthrough"*. He is right that we have been guessing. The clearest evidence is
// Fathom's own standing rule:
//
//     "EVERY PROBE NEEDS A DELAY -- a reading at load measures the loader."
//
// That rule is true and it is also an admission: 180 ticks is a GUESS covering a
// gap. Nobody has ever measured the tick at which each thing actually becomes
// valid, so every mod we write waits an invented number of frames and hopes.
//
// *** THIS PROBE DELIBERATELY BREAKS THAT RULE, AND THAT IS THE POINT. ***
// It reads from the very first callback, on purpose, because its entire job is to
// find out WHEN the readings stop being wrong. Every read is individually wrapped,
// because reading too early is exactly what it is doing: a probe that dies on the
// first null measures nothing. A null, a zero and a throw are three different
// answers and all three are recorded.
//
// REPORTING: WriteFileInLocalStorage, never MyLog. Not because MyLog is illegal --
// the whitelist says it is fine -- but because this probe runs during world load
// where MyLog's own state is one of the things under test, and a probe that cannot
// report is useless. One file, appended, read-then-write because that API
// truncates.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using Sandbox.Game.Entities;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessLifeProbe
{
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation
                                 | MyUpdateOrder.AfterSimulation
                                 | MyUpdateOrder.NoUpdate)]
    public class LifeProbe : MySessionComponentBase
    {
        public const string FileName = "LifeProbe.log";

        /// <summary>Ticks to follow before going quiet. 1,800 is ~30 s at 60 Hz.</summary>
        public static int WatchTicks = 1800;

        /// <summary>After the first 120 ticks, only sample every Nth. Early is where it matters.</summary>
        public static int CoarseEvery = 30;

        static StringBuilder s_buf = new StringBuilder();
        static bool s_wrote;
        int m_tick = -1;
        readonly Dictionary<string, string> m_last = new Dictionary<string, string>();
        bool m_entityHook;

        // ------------------------------------------------------------- lifecycle
        // Every override MySessionComponentBase offers, each one stamped. The ORDER
        // these appear in the file is the answer to "what path does the game take";
        // nothing else in this file is as valuable as that ordering.

        public override void LoadData()            { Mark("LoadData"); }
        public override void BeforeStart()         { Mark("BeforeStart"); HookEntities(); }
        public override void Init(MyObjectBuilder_SessionComponent sessionComponent)
                                                   { Mark("Init"); base.Init(sessionComponent); }
        protected override void UnloadData()       { Mark("UnloadData"); Flush(true); }
        public override void SaveData()            { Mark("SaveData"); Flush(false); }

        public override void UpdateBeforeSimulation()
        {
            m_tick++;
            if (m_tick == 0) Mark("first UpdateBeforeSimulation");
            Sample();
        }

        public override void UpdateAfterSimulation()
        {
            if (m_tick == 0) Mark("first UpdateAfterSimulation");
            if (m_tick == WatchTicks) { Mark("watch window closed"); Flush(false); }
        }

        public override void UpdatingStopped()     { Mark("UpdatingStopped"); }

        void HookEntities()
        {
            if (m_entityHook) return;
            try
            {
                MyAPIGateway.Entities.OnEntityAdd += OnAdd;
                m_entityHook = true;
                Line("hooked Entities.OnEntityAdd");
            }
            catch (Exception e) { Line("could NOT hook OnEntityAdd: " + e.Message); }
        }

        void OnAdd(IMyEntity e)
        {
            // The planet appearing is the event every water and terrain mod actually
            // waits for, and it is the one nobody has timed.
            try
            {
                var p = e as MyPlanet;
                if (p == null) return;
                Line("PLANET ADDED  " + Safe(() => p.StorageName)
                     + "  minR=" + Safe(() => p.MinimumRadius.ToString("0"))
                     + "  avgR=" + Safe(() => p.AverageRadius.ToString("0"))
                     + "  maxR=" + Safe(() => p.MaximumRadius.ToString("0"))
                     + "  generator=" + Safe(() => p.Generator == null ? "NULL" : p.Generator.FolderName));
            }
            catch (Exception ex) { Line("OnEntityAdd threw: " + ex.Message); }
        }

        // --------------------------------------------------------------- sampling

        /// <summary>
        /// Each probe is a NAME and a value, and a line is written only when the value
        /// CHANGES. That is what turns 1,800 ticks into a readable transition list
        /// instead of 1,800 identical rows -- the same reason PlanetWater's draw trace
        /// logs on transition. The question is "when did this become valid", and only a
        /// change answers it.
        /// </summary>
        void Sample()
        {
            if (m_tick > WatchTicks) return;
            if (m_tick > 120 && (m_tick % CoarseEvery) != 0) return;

            Probe("Session",            () => MyAPIGateway.Session == null ? "null" : "ok");
            Probe("Session.Player",     () => MyAPIGateway.Session.Player == null ? "null" : "ok");
            Probe("Session.Camera",     () => MyAPIGateway.Session.Camera == null ? "null" : "ok");
            Probe("Session.IsServer",   () => MyAPIGateway.Session.IsServer.ToString());
            Probe("Utilities",          () => MyAPIGateway.Utilities == null ? "null" : "ok");
            Probe("Utilities.IsDedicated", () => MyAPIGateway.Utilities.IsDedicated.ToString());
            Probe("Entities",           () => MyAPIGateway.Entities == null ? "null" : "ok");
            Probe("Multiplayer",        () => MyAPIGateway.Multiplayer == null ? "null" : "ok");
            Probe("Physics",            () => MyAPIGateway.Physics == null ? "null" : "ok");
            Probe("TerminalActionsHelper", () => MyAPIGateway.TerminalActionsHelper == null ? "null" : "ok");
            Probe("GPS",                () => MyAPIGateway.Session.GPS == null ? "null" : "ok");
            Probe("WeatherEffects",     () => MyAPIGateway.Session.WeatherEffects == null ? "null" : "ok");
            Probe("character",          () => MyAPIGateway.Session.Player.Character == null ? "null" : "ok");
            Probe("controlled",         () => MyAPIGateway.Session.ControlledObject == null ? "null" : "ok");
            Probe("sun",                () => Sandbox.Game.MyVisualScriptLogicProvider
                                                 .GetSunDirection().ToString());
            Probe("mods",               () => MyAPIGateway.Session.Mods == null
                                                 ? "null" : MyAPIGateway.Session.Mods.Count.ToString());
            Probe("planets",            () => CountPlanets());
            Probe("planet0.radii",      () => FirstPlanetRadii());
            Probe("planet0.surfaceCall",() => FirstPlanetSurface());
        }

        // GetEntities takes a HashSet, not a List -- the mod API's signature is
        // GetEntities(HashSet<IMyEntity>, Func<IMyEntity,bool>). Worth a note because
        // the obvious List version compiles nowhere and the error names a conversion
        // rather than the signature.
        static readonly HashSet<IMyEntity> s_ents = new HashSet<IMyEntity>();

        static string CountPlanets()
        {
            s_ents.Clear();
            MyAPIGateway.Entities.GetEntities(s_ents, null);
            int n = 0;
            foreach (var e in s_ents) if (e is MyPlanet) n++;
            return n + " of " + s_ents.Count + " entities";
        }

        static MyPlanet First()
        {
            s_ents.Clear();
            MyAPIGateway.Entities.GetEntities(s_ents, null);
            foreach (var e in s_ents)
            {
                var p = e as MyPlanet;
                if (p != null) return p;
            }
            return null;
        }

        static string FirstPlanetRadii()
        {
            var p = First();
            if (p == null) return "no planet";
            // THE ZERO IS THE FINDING. MinimumRadius and friends return 0.0f when the
            // shape provider is null, rather than throwing, so "0/0/0" here marks a
            // planet that EXISTS but cannot yet be measured -- which is precisely the
            // window every mod's invented startup delay is trying to clear.
            return p.MinimumRadius.ToString("0") + "/" + p.AverageRadius.ToString("0")
                 + "/" + p.MaximumRadius.ToString("0");
        }

        static string FirstPlanetSurface()
        {
            var p = First();
            if (p == null) return "no planet";
            Vector3D c = p.PositionComp.GetPosition();
            double far = Math.Max(1.0, p.MaximumRadius) * 1.5;
            Vector3D probe = c + new Vector3D(0, far, 0);
            Vector3D s = p.GetClosestSurfacePointGlobal(ref probe);
            double r = (s - c).Length();
            // A radius of ~0 means the call RETURNED but had nothing to answer with,
            // which is a different failure from a throw and has to be told apart.
            return r < 1.0 ? "returned ZERO" : r.ToString("0");
        }

        // ---------------------------------------------------------------- plumbing

        void Probe(string name, Func<string> read)
        {
            string v;
            try { v = read(); }
            catch (Exception e) { v = "THREW " + e.GetType().Name; }
            string prev;
            if (m_last.TryGetValue(name, out prev) && prev == v) return;
            m_last[name] = v;
            Line((prev == null ? "  " : "  ~") + name + " = " + v);
        }

        static string Safe(Func<string> f)
        { try { return f() ?? "null"; } catch (Exception e) { return "THREW " + e.GetType().Name; } }

        void Mark(string what)
        {
            Line("== " + what);
        }

        void Line(string m)
        {
            s_buf.Append("t").Append(m_tick.ToString().PadLeft(5)).Append("  ").Append(m).Append('\n');
            // Flush early and often while the interesting window is open: if the load
            // CRASHES, the lines written before it are the whole value of the run.
            if (m_tick < 0 || m_tick < 8 || s_buf.Length > 8000) Flush(false);
        }

        static void Flush(bool final)
        {
            if (s_buf.Length == 0) return;
            try
            {
                string prev = "";
                if (s_wrote && MyAPIGateway.Utilities.FileExistsInLocalStorage(FileName, typeof(LifeProbe)))
                {
                    using (var r = MyAPIGateway.Utilities.ReadFileInLocalStorage(FileName, typeof(LifeProbe)))
                        prev = r.ReadToEnd();
                }
                string head = s_wrote ? "" :
                    ("Hopeless Life Probe -- callback order and when each thing becomes valid.\n"
                   + "NOT FOR DISTRIBUTION. Session " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss") + "Z\n"
                   + "'==' is a callback firing. '  name = v' is a first reading, '  ~name = v' a CHANGE.\n"
                   + "Only changes are logged, so every line is a transition.\n\n");
                using (var w = MyAPIGateway.Utilities.WriteFileInLocalStorage(FileName, typeof(LifeProbe)))
                { w.Write(prev + head + s_buf.ToString()); w.Flush(); }
                s_wrote = true;
                s_buf.Clear();
            }
            catch { /* a probe that cannot report must still not take the session down */ }
        }
    }
}
