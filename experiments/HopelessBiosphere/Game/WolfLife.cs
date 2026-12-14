// WolfLife (v0.60.0): the wolf simulation (Core/Animals/WildPacks: HopelessWolves' generations, taming, hunting, breeding) running in
// the game again, one per world, on the shared season clock. Owner, 2026-11-04: "Did this destroy the generational taming we built" /
// "Yes" (to: run it again, the wild wolves are its wolves, feeding works, the response reads tameness).
// CLOCK: Hopeless Water's shared season clock (WaterLink.SharedDays; owner 2026-11-02: "one clock"): one season year (365 shared days)
// is one wolf year (Species.Wolf.YearSeconds of simulation). No shared clock: the wolves wait (probe wolves.clock), like the fish.
// STORE: <world folder>/HopelessBiosphere_wolves.txt, every 300 s (never while the game saves) and when the world changes.
// FEEDING: raw or cooked meat on the ground within 40 m of a wolf group that is not running or alert: the group walks to it and eats
// it (WildPacks.Feed -> Taming.Feed). Meat from a wolf the player killed is the pack's own carrion: eaten without teaching anything.
// Probes: wolves.*. What else this changes: wolf group sizes now come from the simulation (crowd.wild); nothing when crowd.wild = 0.
using System;
using System.Collections.Generic;
using System.IO;
using Sandbox.Game.World;
using VRageMath;
using HopelessBiosphere.Animals;

namespace HopelessBiosphere
{
    static class WolfLife
    {
        internal static WildPacks WP; static string _world, _file; static double _lastShared = double.NaN, _saveT, _carry;
        internal static string Note = "no world";
        const double SaveEverySec = 300;
        static readonly List<Vector3D> _carrion = new List<Vector3D>();   // where wolves were killed (their meat is carrion, not a gift)

        internal static void Init() { Probe.Gauge("wolves.state", () => WP == null ? Note : WP.Describe()); Probe.Gauge("wolves.note", () => Note); }

        internal static void Tick(double dt)
        {
            try
            {
                string world = MySession.Static != null && MySession.Static.Ready ? MySession.Static.CurrentPath : null;
                if (world != _world) Switch(world);
                if (WP == null) return;
                double shared = WaterLink.SharedDays();
                if (double.IsNaN(shared)) { Probe.Set("wolves.clock", "waiting: no shared season clock (Hopeless Water)"); }
                else
                {
                    if (!double.IsNaN(_lastShared) && shared > _lastShared && shared - _lastShared < 30)
                    {
                        _carry += (shared - _lastShared) / 365.0 * Species.Wolf.YearSeconds;   // steps of at least Offline.MinStepSeconds, as HopelessWolves
                        if (_carry >= Offline.MinStepSeconds) { var sw = System.Diagnostics.Stopwatch.StartNew(); int steps = WP.Advance(_carry); _carry = 0; Probe.Count("wolves.steps", steps); Probe.Time("wolves.step_ms", sw.Elapsed.TotalMilliseconds); }
                    }
                    else if (!double.IsNaN(_lastShared) && shared != _lastShared) Probe.Count("wolves.clock_jump_ignored");
                    _lastShared = shared; Probe.Set("wolves.clock", "shared day " + shared.ToString("0.00") + "; wolf year " + (WP.Clock / Species.Wolf.YearSeconds).ToString("0.000"));
                }
                _saveT += dt; bool saving = false; try { saving = Sandbox.Game.Screens.Helpers.MyAsyncSaving.InProgress; } catch { }
                if (_saveT >= SaveEverySec && !saving) { _saveT = 0; Save(); }
            }
            catch (Exception e) { Note = "error: " + e.Message; Probe.Error("wolves.tick", e); }
        }

        static void Switch(string world)
        {
            if (WP != null && _file != null) Save();
            WP = null; _world = world; _file = null; _lastShared = double.NaN; _carry = 0; _carrion.Clear();
            if (world == null) { Note = "no world"; return; }
            _file = Path.Combine(world, "HopelessBiosphere_wolves.txt");
            try
            {
                if (File.Exists(_file)) using (var r = new StreamReader(_file)) WP = WildPacks.Load(r, "", 0);
                Note = WP != null ? "loaded " + Path.GetFileName(_file) : "new (no " + Path.GetFileName(_file) + " yet)";
            }
            catch (Exception e) { Note = "could not read " + _file + " (" + e.Message + "): new wolves"; Probe.Error("wolves.load", e); WP = null; }
            if (WP == null) WP = new WildPacks("", 0, (ulong)(uint)world.ToLowerInvariant().GetHashCode() | 1UL);
            Plugin.Log("wolves: " + Note + "; " + WP.Describe());
        }

        static void Save()
        {
            if (WP == null || _file == null) return;
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew(); string tmp = _file + ".new";
                using (var w = new StreamWriter(tmp)) WP.Save(w);
                if (File.Exists(_file)) File.Delete(_file); File.Move(tmp, _file);
                Probe.Count("wolves.saves"); Probe.Time("wolves.save_ms", sw.Elapsed.TotalMilliseconds);
                Plugin.Log("wolves: saved (" + sw.Elapsed.TotalMilliseconds.ToString("0") + " ms): " + WP.Describe());
            }
            catch (Exception e) { Probe.Error("wolves.save", e); }
        }

        /// <summary>The pack of a wild cell's wolf group (null when the simulation is not running).</summary>
        internal static Pack Bind(string key, int n, Vector3D at)
        {
            if (WP == null) return null;
            var p = WP.Bind(key, n, at.X, at.Y, at.Z); Probe.Set("wolves.binds", WP.Founded + " founded, " + WP.Adopted + " adopted, " + WP.Rebound + " found again");
            return p;
        }
        internal static void Killed(Animal a, Vector3D at) { if (WP == null || a == null) return; WP.Kill(a); _carrion.Add(at); if (_carrion.Count > 64) _carrion.RemoveAt(0); Probe.Count("wolves.killed"); }
        internal static void Hurt(Animal a, double fraction) { if (WP != null) { WP.Hurt(a, fraction); Probe.Count("wolves.hurt"); } }
        internal static bool IsCarrion(Vector3D at) { foreach (var c in _carrion) if ((c - at).LengthSquared() < 9) return true; return false; }

        /// <summary>The pack eats kg of meat. Carrion: plain food. Else the player's gift (Taming.Feed). Returns kg left uneaten.</summary>
        internal static double Eat(Pack p, double kg, bool carrion)
        {
            if (WP == null || p == null) return kg; double left;
            if (carrion)
            {
                left = kg; var l = WildPacks.Living(p); l.Sort((a, b) => b.Hunger.CompareTo(a.Hunger));
                foreach (var a in l) { if (left <= 1e-9) break; double room = Math.Max(0, a.Hunger - Lifecycle.HungerFloor), meal = Math.Min(room, left / WildPacks.MealKg); Lifecycle.Eat(a, meal, false, true); left -= meal * WildPacks.MealKg; }
                Probe.Count("wolves.ate_carrion");
            }
            else { double worth = WP.Feed(p, kg, out left); Probe.Count("wolves.fed"); Probe.Set("wolves.last_feed", (kg - left).ToString("F1") + " kg eaten, worth " + worth.ToString("F3") + "; pack affinity now " + Taming.PackAffinity(p).ToString("F3") + (Taming.Tolerates(p) ? " (tolerates the player)" : "")); }
            return left;
        }
    }
}
