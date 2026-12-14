// Chat commands (owner, 2026-10-31: "I need a command to take me to each type, so I dont have to find it").
//   /seabed                     status and help
//   /seabed goto <kelp|seagrass|sand|lake>   search outward from you and teleport to the nearest place with that surface
//   /seabed next                the next place of the same type, farther out
//   /bio goto <biome>           v0.53.1: the nearest place of a land biome (tundra, boreal, deciduous, temperate, tropical, savanna, desert,
//                               grassland, chaparral, colddesert): the plugin's own LandCover on Hopeless Water's climate, the same rule
//                               the ground swap uses, confirmed at the game's own ground height before the teleport. /bio next: the next one.
// The search is spread over frames on the game thread. Water's outlines skip dry ground cheaply; the game's own GetMaterialAt then
// confirms the voxel material at each candidate, so a "found" is the material the game really placed (ground truth, not our plan).
using System;
using System.Collections.Generic;
using System.Linq;
using HopelessBiosphere.Core;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRageMath;

namespace HopelessBiosphere
{
    static class Commands
    {
        static IMyUtilities _hooked;
        internal static void Hook()
        {
            var u = MyAPIGateway.Utilities;
            if (u == _hooked) return;
            if (_hooked != null) try { _hooked.MessageEntered -= OnMessage; } catch { }
            _hooked = u;
            if (u != null) { u.MessageEntered += OnMessage; Plugin.Log("chat commands ready: /seabed"); }
        }

        internal static void Say(string s) { try { MyAPIGateway.Utilities.ShowMessage("Seabed", s); } catch { } Plugin.Log("chat: " + s); }

        static readonly string[] Words = { null, "seagrass", "kelp", "sand", "lake", null, null, "beach", "shingle", "marsh", null, "ice", "coral", "deep" };
        static readonly string[] Mats = { null, "HS_Seagrass", "HS_Kelp", "HS_SeabedSand", "HS_LakeBed", null, null, "HS_Beach", "HS_Shingle", "HS_SaltMarsh", null, "HS_IceShore", "HS_CoralReef", "HS_DeepOoze" };

        static void OnMessage(string text, ref bool sendToOthers)
        {
            if (text == null) return;
            var t = text.Trim(); if (!t.StartsWith("/seabed", StringComparison.OrdinalIgnoreCase) && !t.StartsWith("/bio", StringComparison.OrdinalIgnoreCase)) return;   // v0.39.0: /bio (HopelessBiosphere); /seabed still works
            Probe.Count("commands.typed"); Plugin.Log("chat command: " + t);
            sendToOthers = false;
            var w = t.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            try
            {
                int bk = w.Length >= 3 && w[1].Equals("goto", StringComparison.OrdinalIgnoreCase) ? BiomeGo.Find(w[2]) : -1;
                if (bk == -2) return;                                                           // ambiguous word: BiomeGo said so
                if (bk >= 0) BiomeGo.Start(bk, false);
                else if (w.Length >= 2 && w[1].Equals("next", StringComparison.OrdinalIgnoreCase) && BiomeGo.Last >= 0) BiomeGo.Start(BiomeGo.Last, true);
                else if (w.Length >= 2 && w[1].Equals("stop", StringComparison.OrdinalIgnoreCase) && BiomeGo.Running) BiomeGo.Stop();
                else if (w.Length >= 3 && w[1].Equals("goto", StringComparison.OrdinalIgnoreCase))
                {
                    int k = Array.FindIndex(Words, x => x != null && x.StartsWith(w[2].ToLowerInvariant()));
                    if (k < 1) { Say("unknown type '" + w[2] + "'. Sea floor: kelp, seagrass, sand, lake, beach, shingle, marsh, ice, coral, deep. Land biomes: " + BiomeGo.List); return; }
                    Search.Start(k, Mats[k], Words[k], false);
                }
                else if (w.Length >= 2 && w[1].Equals("next", StringComparison.OrdinalIgnoreCase)) Search.Next();
                else if (w.Length >= 2 && w[1].Equals("stop", StringComparison.OrdinalIgnoreCase)) Search.Stop();
                else if (w.Length >= 2 && w[1].Equals("here", StringComparison.OrdinalIgnoreCase)) Here();
                else if (w.Length >= 2 && w[1].Equals("probe", StringComparison.OrdinalIgnoreCase))
                {   // v0.22.0: everything the plugin knows, in chat and in the log (/seabed probe fish_world, /seabed probe swap, ...)
                    var lines = Probe.Lines(w.Length >= 3 ? w[2] : null, false);
                    if (lines.Count == 0) Say("no probe matches '" + (w.Length >= 3 ? w[2] : "") + "'");
                    foreach (var l in lines) Say(l);
                }
                else if (w.Length >= 2 && w[1].Equals("town", StringComparison.OrdinalIgnoreCase))
                {   // v0.63.0: the test town on the flattest dry site near the player (Game/Station.cs): /bio town | remove
                    int seed; bool hasSeed = w.Length >= 3 && int.TryParse(w[2], out seed);
                    if (w.Length >= 3 && w[2].Equals("remove", StringComparison.OrdinalIgnoreCase)) Say(Station.RemoveTown());
                    else if (w.Length >= 3 && w[2].Equals("spine", StringComparison.OrdinalIgnoreCase)) Say(Station.Town());   // the 0.63.0 test town
                    else Say(Station.Generated(hasSeed ? int.Parse(w[2]) : new Random().Next(1, 1000000)));   // v0.64.0: a new settlement each time
                }
                else if (w.Length >= 2 && w[1].Equals("city", StringComparison.OrdinalIgnoreCase))
                {   // v0.65.0: a city of 10-100 independent, linked, multi-story buildings (Core/Settlement/CityGen.cs): /bio city [buildings] [seed] | remove
                    int size = 20, seed = new Random().Next(1, 1000000);
                    if (w.Length >= 3 && w[2].Equals("remove", StringComparison.OrdinalIgnoreCase)) Say(Station.RemoveCity());
                    else
                    {
                        if (w.Length >= 3 && !int.TryParse(w[2], out size)) { Say("usage: /bio city [buildings 10-100] [seed] | /bio city remove"); return; }
                        if (w.Length >= 4 && !int.TryParse(w[3], out seed)) { Say("usage: /bio city [buildings 10-100] [seed] | /bio city remove"); return; }
                        Say(Station.City(size, seed));
                    }
                }
                else if (w.Length >= 2 && w[1].Equals("cities", StringComparison.OrdinalIgnoreCase))
                {   // v0.68.0: the auto-placed cities (Game/Cities.cs): /bio cities | gps
                    Say(w.Length >= 3 && w[2].Equals("gps", StringComparison.OrdinalIgnoreCase) ? CityLayer.Gps() : CityLayer.Status());
                }
                else if (w.Length >= 2 && w[1].Equals("people", StringComparison.OrdinalIgnoreCase))
                {   // v0.67.0: the city's residents (Game/People.cs): /bio people | stop
                    Say(w.Length >= 3 && w[2].Equals("stop", StringComparison.OrdinalIgnoreCase) ? PeopleLayer.Stop("command") : PeopleLayer.Status());
                }
                else if (w.Length >= 2 && w[1].Equals("station", StringComparison.OrdinalIgnoreCase))
                {   // v0.62.0: the test research facility on the real ground (Game/Station.cs): /bio station | remove
                    Say(w.Length >= 3 && w[2].Equals("remove", StringComparison.OrdinalIgnoreCase) ? Station.Remove() : Station.Build());
                }
                else if (w.Length >= 2 && w[1].Equals("crowd", StringComparison.OrdinalIgnoreCase))
                {   // v0.54.0: the GPU animal layer test (Game/Crowd.cs): /bio crowd [n] | stop | hide | show
                    string a = w.Length >= 3 ? w[2].ToLowerInvariant() : ""; int n = 1000; Crowd.Kind kind = null;   // /bio crowd [n] [wolf|deer]
                    if (a == "stop") { Crowd.Stop(); Say("crowd removed"); }
                    else if (a == "hide" || a == "show") Say(Crowd.Show(a == "show"));
                    else
                    {
                        for (int j = 2; j < w.Length; j++) { int v; if (int.TryParse(w[j], out v)) n = v; else kind = Crowd.FindKind(w[j]) ?? kind; }
                        Say(Crowd.Spawn(n, kind));
                    }
                }
                else if (w.Length >= 3 && w[1].Equals("fish", StringComparison.OrdinalIgnoreCase))
                {
                    if (w[2].Equals("clear", StringComparison.OrdinalIgnoreCase)) { FishWorld.ClearVisible(); Say(FishTest.Clear()); }
                    else if (w[2].Equals("eco", StringComparison.OrdinalIgnoreCase)) Say(FishWorld.Report());
                    else if (w[2].Equals("find", StringComparison.OrdinalIgnoreCase)) Say(FishTest.FindNearest());
                    else
                    {
                        int n = 8, last = w.Length; int v;
                        if (w.Length >= 4 && int.TryParse(w[w.Length - 1], out v)) { n = v; last = w.Length - 1; }
                        Say(FishTest.Spawn(string.Join(" ", w, 2, last - 2), n) + "; fish shader: " + FishShader.Note);
                    }
                }
                else if (w.Length >= 2 && w[1].Equals("survey", StringComparison.OrdinalIgnoreCase))
                { double km = 3; if (w.Length >= 3) double.TryParse(w[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out km); Survey.Start(Math.Max(0.2, Math.Min(10, km))); }
                else
                    Say("v" + Plugin.Version + ": " + WaterLink.Views.Length + " planets with water; " + SeabedSwap.Swaps + " surface samples given seabed material, "
                        + SeabedSwap.KelpTooWarmOrCold + " kelp spots too warm/cold; 3D kelp in " + KelpMod.EnvironmentsGiven + " planet environments. Commands: /seabed goto kelp|seagrass|sand|lake|beach|shingle|marsh|ice|coral|deep, /bio goto " + BiomeGo.List.Replace(", ", "|") + ", /seabed next, /seabed stop, /seabed here, /seabed survey [km], /seabed fish <species> [count], /seabed fish eco, /seabed fish find, /seabed fish clear, /seabed probe [part]");
            }
            catch (Exception e) { Say("error: " + e.Message); Probe.Error("commands.chat", e); }
        }

        /// <summary>The plan at one place, read the same way /seabed goto reads it: ground from the game's surface, slope from 4 ground points
        /// 6 m apart, water from Water's outlines. Returns None (level NaN) where there is no water.</summary>
        internal static SeabedKind PlanAt(MyPlanet planet, WaterView v, Vector3D dir, out Vector3D surf, out double ground, out float cos, out double level)
            => PlanAt(planet.GetClosestSurfacePointGlobal, planet.PositionComp.GetPosition(), planet.AverageRadius, v, dir, out surf, out ground, out cos, out level);
        /// <summary>v0.27.2: the same, with the ground query handed in (the game's GetClosestSurfacePointGlobal, or the tick simulator's
        /// Keen shape) so the off-game simulator runs this exact code.</summary>
        internal static SeabedKind PlanAt(Func<Vector3D, Vector3D> closest, Vector3D c, double R, WaterView v, Vector3D dir, out Vector3D surf, out double ground, out float cos, out double level)
        {
            surf = closest(c + dir * R);
            ground = (surf - c).Length();
            var e1 = Vector3D.CalculatePerpendicularVector(dir); var e2 = Vector3D.Cross(dir, e1);
            Func<Vector3D, double, Vector3D> g = (side, m) => closest(c + Vector3D.Normalize(dir * R + side * m) * R);
            var n = Vector3D.Cross(g(e1, 3) - g(e1, -3), g(e2, 3) - g(e2, -3)); double nl = n.Length();
            cos = nl > 1e-6 ? (float)Math.Abs(Vector3D.Dot(n / nl, dir)) : 1f;
            return SeabedSwap.Kind(v, dir, ground, cos, out level);
        }

        static bool Where(out MyPlanet planet, out WaterView view, out Vector3D pos)
        {
            planet = null; view = null; pos = Vector3D.Zero;
            var ch = MySession.Static != null ? MySession.Static.LocalCharacter : null;
            if (ch == null) { Say("no character"); return false; }
            pos = ch.PositionComp.GetPosition();
            planet = MyGamePruningStructure.GetClosestPlanet(pos);
            if (planet == null) { Say("no planet near you"); return false; }
            foreach (var x in WaterLink.Views) if (x.Provider == planet.Provider.Material) view = x;
            if (view == null) { Say("Hopeless Water has no water for this planet yet"); return false; }
            return true;
        }

        static readonly string[] KindName = { "none (vanilla)", "seagrass", "kelp, low canopy (Laminaria)", "sand", "lake bed", "kelp, giant kelp canopy 4-6 m", "kelp park (deep, low)", "sand beach", "shingle beach", "salt marsh (high, short cordgrass)", "salt marsh (low, tall cordgrass)", "ice shore (boulder-strewn flat)", "coral reef crest (elkhorn thickets)", "deep-sea ooze", "coral reef slope (table canopy)", "coral reef, deep (no canopy)", "kelp, giant kelp canopy 6-8 m", "kelp, giant kelp canopy 8-10 m", "kelp, giant kelp canopy 10-12 m", "kelp, giant kelp canopy 12-14 m", "kelp, giant kelp canopy 14-16 m", "kelp, giant kelp canopy 16-18 m", "kelp, giant kelp canopy 18-20 m", "kelp, giant kelp canopy 20-22 m", "kelp, giant kelp canopy 22-24 m", "kelp, giant kelp canopy 24-26 m", "kelp, giant kelp canopy 26-28 m", "kelp, giant kelp canopy 28-30 m", "subtidal rock (bare or crust-covered)", "lake rock (boulders with periphyton)" };   // by material index (SeabedSwap.Names)

        /// <summary>/seabed here: what the plan and the game say at your feet.</summary>
        static void Here()
        {
            MyPlanet planet; WaterView v; Vector3D p; if (!Where(out planet, out v, out p)) return;
            var c = planet.PositionComp.GetPosition(); var dir = Vector3D.Normalize(p - c);
            Vector3D surf; double ground, level; float cos;
            var kind = PlanAt(planet, v, dir, out surf, out ground, out cos, out level);
            var at = surf - dir * 1.0; var m = planet.GetMaterialAt(ref at);
            string water = double.IsNaN(level) ? "no water here" : ("water " + (level - ground).ToString("F1") + " m deep" + (!double.IsNaN(v.Sea) && v.Ocean(dir) ? " (sea, " + v.SeaKind + ")" : " (lake)"));
            string temp = "";
            if (v.Climate != null && !double.IsNaN(level)) { double mean, day; double surfM = !double.IsNaN(v.Sea) && v.Ocean(dir) ? v.SeaSurfM : double.NaN;
                if (double.IsNaN(surfM)) { int L = v.LakeAt(dir); if (L >= 0 && L < v.LakeSurfM.Length) surfM = v.LakeSurfM[L]; }
                if (!double.IsNaN(surfM) && v.Climate(dir, surfM, out mean, out day)) temp = ", water mean " + mean.ToString("F1") + " C"; }
            string band = "";
            if (double.IsNaN(level) || level - ground <= 0)   // v0.42.1: on land, the land biome as the swap and the tree map see it
            {
                var l = v.Land;
                if (l == null) band = "; land: off (" + LandSwap.LoadNote + ", see probe land." + v.Name + ")";
                else
                {
                    double gr = (surf - c).Length(), surfM = (gr - l.Shift) / l.K - l.R, mean, warm, rain;
                    var q = dir * gr; l.G.At(dir.X, dir.Y, dir.Z, surfM, out mean, out warm, out rain);
                    int b = LandCover.BiomeAt(l.G, q.X, q.Y, q.Z, surfM);
                    band = "; land: " + (b == LandCover.Frost ? "perpetual frost (game's ground)" : LandCover.Names[b] + ", ground mix pick " + LandCover.Materials[LandCover.Pick(b, q.X, q.Y, q.Z)])
                        + ", trees " + (ForestPlan.Value(b) == ForestPlan.None ? "none" : ForestPlan.Value(b) == ForestPlan.Edge ? "scattered" : ForestPlan.Value(b) == ForestPlan.Forest ? "forest" : "dense")
                        + " (climate: mean " + mean.ToString("F1") + " C, warmest month " + warm.ToString("F1") + " C, rain " + (rain * 100).ToString("F0") + " cm/yr, " + surfM.ToString("F0") + " m over Water's radius)";
                }
            }
            Say("here: " + water + ", slope " + (Math.Acos(Math.Min(1, cos)) * 180 / Math.PI).ToString("F0") + " deg" + temp + "; plan: " + KindName[SeabedSwap.Index(kind, (float)(level - ground))] + band + "; game material: " + (m == null ? "none" : m.Id.SubtypeName));
        }

        /// <summary>/seabed survey [km]: the share of each kind on the sea and lake floor around you, by AREA (a 50 m grid), and how often
        /// the game's material agrees with the plan (every 10th point checked). The swap counters count samples, not area.</summary>
        static class Survey
        {
            static bool _on; static MyPlanet _planet; static WaterView _v; static Vector3D _c, _up, _e1, _e2;
            static int _n, _ix, _iy; static double _step; static long Canopy() { long n = _k[5]; for (int q = 16; q < 28; q++) n += _k[q]; return n; } static readonly long[] _k = new long[28]; static long _dry, _checked, _agree, _pts;
            static readonly System.Diagnostics.Stopwatch _fr = new System.Diagnostics.Stopwatch();
            internal static void Start(double km)
            {
                MyPlanet planet; WaterView v; Vector3D p; if (!Where(out planet, out v, out p)) return;
                _planet = planet; _v = v; _c = planet.PositionComp.GetPosition(); _up = Vector3D.Normalize(p - _c);
                _e1 = Vector3D.CalculatePerpendicularVector(_up); _e2 = Vector3D.Cross(_up, _e1);
                _step = 50; _n = (int)Math.Ceiling(km * 1000 / _step); _ix = -_n; _iy = -_n;
                Array.Clear(_k, 0, _k.Length); _dry = _checked = _agree = _pts = 0; _on = true;
                Say("surveying the floor " + km + " km around you (50 m grid) ...");
            }
            internal static void Tick()
            {
                if (!_on) return; _fr.Restart();
                while (_fr.Elapsed.TotalMilliseconds < 2.0)
                {
                    if (_iy > _n) { _on = false; Report(); return; }
                    double x = _ix * _step, y = _iy * _step;
                    if (++_ix > _n) { _ix = -_n; _iy++; }
                    if (x * x + y * y > (double)_n * _step * _n * _step) continue;
                    var dir = Vector3D.Normalize(_up * _planet.AverageRadius + _e1 * x + _e2 * y);
                    if (!(!double.IsNaN(_v.Sea) && (_v.Ocean(dir) || (_v.OceanNear != null && _v.OceanNear(dir))))) { int L = _v.LakeAt(dir); if (L < 0 || L >= _v.LakeLevel.Length) { _dry++; continue; } }
                    Vector3D surf; double ground, level; float cos;
                    var kind = PlanAt(_planet, _v, dir, out surf, out ground, out cos, out level);
                    if (double.IsNaN(level) || (level - ground <= 0 && kind == SeabedKind.None)) { _dry++; continue; }
                    int idx = SeabedSwap.Index(kind, (float)(level - ground));
                    _k[idx]++; _pts++;
                    if (_pts % 10 == 0)
                    {
                        var at = surf - dir * 1.0; var m = _planet.GetMaterialAt(ref at); _checked++;
                        string want = SeabedSwap.Names[idx];
                        if (m != null && (want == null ? !m.Id.SubtypeName.StartsWith("HS_") : m.Id.SubtypeName == want)) _agree++;
                    }
                }
            }
            static string Pct(long a) { return _pts == 0 ? "0" : (100.0 * a / _pts).ToString("F1"); }
            static void Report()
            {
                Say("survey: " + _pts + " floor points under water (" + _dry + " dry). seagrass " + Pct(_k[1]) + "%, kelp " + Pct(_k[2] + Canopy() + _k[6]) + "% (low canopy " + Pct(_k[2]) + ", surface canopy " + Pct(Canopy()) + ", park " + Pct(_k[6])
                    + "), sand " + Pct(_k[3]) + "%, lake bed " + Pct(_k[4]) + "%, sand beach " + Pct(_k[7]) + "%, shingle " + Pct(_k[8]) + "%, salt marsh " + Pct(_k[9] + _k[10]) + "% (high " + Pct(_k[9]) + ", low " + Pct(_k[10]) + "), ice shore " + Pct(_k[11]) + "%, coral reef " + Pct(_k[12] + _k[14] + _k[15]) + "% (crest " + Pct(_k[12]) + ", table canopy " + Pct(_k[14]) + ", deep " + Pct(_k[15]) + "), deep-sea ooze " + Pct(_k[13]) + "%, vanilla " + Pct(_k[0]) + "%. Game agrees with the plan at " + _agree + " of " + _checked + " checked points.");
            }
        }

        /// <summary>Outward spiral search, a budget of checks each frame. Rings 60 m apart, points 60 m apart, to 60 km.</summary>
        static class Search
        {
            const double Step = 60, MaxRange = 60000; const int DirsPerTick = 3000, ProbesPerTick = 150;
            static bool _on; static int _kind; static string _mat, _word;
            static MyPlanet _planet; static WaterView _view; static Vector3D _c, _up, _e1, _e2;
            static double _ring; static int _i, _n; static long _dirs, _probes; static Vector3D _last; static bool _haveLast;
            static readonly System.Diagnostics.Stopwatch _sw = new System.Diagnostics.Stopwatch();

            internal static void Start(int kind, string mat, string word, bool resume)
            {
                var ch = MySession.Static != null ? MySession.Static.LocalCharacter : null;
                if (ch == null) { Say("no character: get out of the seat or cockpit first"); return; }
                if (ch.IsSitting) { Say("you are seated: leave the seat first"); return; }
                var p = ch.PositionComp.GetPosition();
                var planet = MyGamePruningStructure.GetClosestPlanet(p);
                if (planet == null) { Say("no planet near you"); return; }
                WaterView v = null; foreach (var x in WaterLink.Views) if (x.Provider == planet.Provider.Material) v = x;
                if (v == null) { Say("Hopeless Water has no water for this planet yet"); return; }
                _planet = planet; _view = v; _kind = kind; _mat = mat; _word = word;
                _c = planet.PositionComp.GetPosition(); _up = Vector3D.Normalize(p - _c);
                _e1 = Vector3D.CalculatePerpendicularVector(_up); _e2 = Vector3D.Cross(_up, _e1);
                if (!resume) { _ring = 0; _i = 0; _n = 1; _haveLast = false; }
                _dirs = 0; _probes = 0; _frames = 0; _worstMs = 0; _planned = 0; _confirmChecks = 0; _misses = 0; _lastReport = 0; _sw.Restart(); _on = true;
                Say("searching for " + word + " (" + mat + ") around you, out to " + MaxRange / 1000 + " km ...");
            }

            internal static void Stop() { if (_on) { _on = false; Say("search stopped (" + (_ring / 1000).ToString("F1") + " km out)"); } else Say("no search running"); }

            internal static void Next()
            {
                if (_mat == null) { Say("use /seabed goto <type> first"); return; }
                Start(_kind, _mat, _word, true);
            }

            const double FrameBudgetMs = 2.0;                                  // game-thread time the search may take each frame
            static double _worstMs; static int _frames; static readonly System.Diagnostics.Stopwatch _fr = new System.Diagnostics.Stopwatch();
            internal static void Tick()
            {
                if (!_on) return;
                _fr.Restart(); _frames++;
                try { Step1(); }
                catch (Exception e) { _on = false; Say("search stopped by an error: " + e.Message); Plugin.Log("goto error: " + e); }
                finally
                {
                    double ms = _fr.Elapsed.TotalMilliseconds; if (ms > _worstMs) _worstMs = ms;
                    double t = _sw.Elapsed.TotalSeconds;
                    if (_on && t - _lastReport >= 5)
                    {
                        _lastReport = t;
                        string line = "still searching for " + _word + ": " + (_ring / 1000).ToString("F1") + " km out, " + _dirs + " places, " + _probes + " under water, "
                            + _planned + " planned as " + _word + ", " + _confirmChecks + " checked with the game (" + _frames + " frames, " + (_probes > 0 ? (t * 1000 / Math.Max(1, _frames)).ToString("F1") : "0") + " ms between search frames, worst frame " + _worstMs.ToString("F2") + " ms)";
                        if (((int)t) % 15 < 5) Say(line); else Plugin.Log(line);
                    }
                }
            }
            static void Step1()
            {
                int probes = 0;
                for (int d = 0; d < DirsPerTick && probes < ProbesPerTick; d++)
                {
                    if ((d & 31) == 0 && _fr.Elapsed.TotalMilliseconds > FrameBudgetMs) return;
                    if (_i >= _n) { _ring += Step; _i = 0; _n = Math.Max(1, (int)Math.Ceiling(2 * Math.PI * _ring / Step)); }
                    if (_ring > MaxRange) { _on = false; Say("no " + _word + " within " + MaxRange / 1000 + " km (" + _dirs + " places looked at, " + _probes + " under water, " + _planned + " planned as " + _word + ", " + _confirmChecks + " checked with the game, in " + _frames + " frames, worst frame " + _worstMs.ToString("F2") + " ms)"); return; }
                    double ang = _ring / _planet.AverageRadius, th = 2 * Math.PI * _i / _n; _i++; _dirs++;
                    var dir = Vector3D.Normalize(_up * Math.Cos(ang) + (_e1 * Math.Cos(th) + _e2 * Math.Sin(th)) * Math.Sin(ang));
                    // cheap: is there water above this place at all (Water's own outlines)?
                    if (!double.IsNaN(_view.Sea) && (_view.Ocean(dir) || (_view.OceanNear != null && _view.OceanNear(dir)))) { } else { int L = _view.LakeAt(dir); if (L < 0 || L >= _view.LakeLevel.Length) continue; }
                    probes++; _probes++;
                    // the plan at this place (depth from the ground, slope from 4 ground points 6 m apart): the same rule the swap uses
                    var surf = _planet.GetClosestSurfacePointGlobal(_c + dir * _planet.AverageRadius);
                    double ground = (surf - _c).Length();
                    var e1 = Vector3D.Normalize(Vector3D.Reject(_e1, dir)); var e2 = Vector3D.Cross(dir, e1);
                    var pa = Ground(dir, e1, 3); var pb = Ground(dir, e1, -3); var pc = Ground(dir, e2, 3); var pd = Ground(dir, e2, -3);
                    var n = Vector3D.Cross(pa - pb, pc - pd); double nl = n.Length();
                    float cos = nl > 1e-6 ? (float)Math.Abs(Vector3D.Dot(n / nl, dir)) : 1f;
                    double level;
                    var kind = SeabedSwap.Kind(_view, dir, ground, cos, out level);
                    if ((int)kind != _kind) continue;
                    _planned++;
                    if (_haveLast && Vector3D.DistanceSquared(surf, _last) < 300 * 300) continue;
                    var at = surf - dir * 1.0;
                    var m = _planet.GetMaterialAt(ref at);                           // the game's own voxel material: ground truth
                    _confirmChecks++;
                    if (m == null || !m.Id.SubtypeName.StartsWith(_mat, StringComparison.Ordinal))
                    {
                        if (_misses < 5) { _misses++; Plugin.Log("goto probe: plan says " + _word + " at " + (level - ground).ToString("F1") + " m deep, cos slope " + cos.ToString("F2") + ", but the game's material there is " + (m == null ? "none" : m.Id.SubtypeName)); }
                        continue;
                    }
                    _on = false; _last = surf; _haveLast = true;
                    Go(surf, dir, level);
                    return;
                }
            }

            static Vector3D Ground(Vector3D dir, Vector3D side, double metres)
            {
                var q = Vector3D.Normalize(dir * _planet.AverageRadius + side * metres);
                return _planet.GetClosestSurfacePointGlobal(_c + q * _planet.AverageRadius);
            }
            static long _planned, _confirmChecks; static int _misses; static double _lastReport;

            static void Go(Vector3D surf, Vector3D up, double level)
            {
                var ch = MySession.Static.LocalCharacter;
                if (ch == null || ch.IsSitting) { Say("found " + _word + " but you are not on foot; not moved"); return; }
                var fwd = Vector3D.Normalize(Vector3D.Reject(ch.WorldMatrix.Forward, up)); if (!fwd.IsValid() || fwd.LengthSquared() < 0.5) fwd = Vector3D.CalculatePerpendicularVector(up);
                var m = MatrixD.CreateWorld(surf + up * 1.5, fwd, up);
                double from = (ch.PositionComp.GetPosition() - surf).Length();
                ch.Teleport(m, null, false);
                Say("found " + _word + ": " + (from / 1000).ToString("F2") + " km away, " + (level - (surf - _c).Length()).ToString("F1") + " m under the surface ("
                    + _dirs + " places looked at, " + _probes + " checked, " + _frames + " frames, worst frame " + _worstMs.ToString("F2") + " ms). /seabed next for another");
            }
        }


        /// <summary>v0.53.1 /bio goto &lt;biome&gt;: the nearest place of a land biome. Pass 1 (spread over frames, 2 ms each): every cell of Water's
        /// climate grid that is dry land (not Water's sea or a lake), its biome by the plugin's own LandCover at the cell's height; the cells of
        /// the biome are kept nearest first. Pass 2: for the nearest ones, the game's own ground (GetClosestSurfacePointGlobal) and the biome
        /// again at that real height, also 300 m to four sides (so you land inside the biome, not on its edge), and ground the swap gives our
        /// material (slope under the swap's limit). Then the teleport, 1.5 m over the ground.</summary>
        internal static class BiomeGo
        {
            static readonly string[][] Words = {
                new[] { "tundra" }, new[] { "boreal", "taiga" }, new[] { "deciduous" }, new[] { "temperate", "temperaterain", "temperate_rain" },
                new[] { "tropical", "rainforest", "jungle", "tropical_rain" }, new[] { "savanna", "savannah" }, new[] { "desert", "hotdesert" },
                new[] { "grassland", "prairie" }, new[] { "chaparral", "shrubland" }, new[] { "colddesert", "cold_desert", "steppe", "sagebrush" } };
            internal static string List = "tundra, boreal, deciduous, temperate, tropical, savanna, desert, grassland, chaparral, colddesert";
            internal static int Last = -1; internal static bool Running => _on;
            static bool _on; static int _biome, _cell, _tried; static MyPlanet _planet; static WaterView _v; static Vector3D _c, _me;
            static readonly List<KeyValuePair<double, int>> _hits = new List<KeyValuePair<double, int>>();
            static readonly List<Vector3D> _visited = new List<Vector3D>();
            static readonly System.Diagnostics.Stopwatch _fr = new System.Diagnostics.Stopwatch(), _sw = new System.Diagnostics.Stopwatch();

            /// <summary>The biome for a word (a whole word or a 3+ letter start); -1 none, -2 ambiguous (said).</summary>
            internal static int Find(string word)
            {
                var x = word.ToLowerInvariant(); int hit = -1, n = 0;
                for (int b = 0; b < Words.Length; b++) foreach (var a in Words[b]) if (a == x) return b;
                if (x.Length < 3) return -1;
                for (int b = 0; b < Words.Length; b++) if (Words[b].Any(a => a.StartsWith(x))) { hit = b; n++; }
                if (n > 1) { Say("'" + word + "' could be more than one biome: " + List); return -2; }
                return hit;
            }

            internal static void Start(int biome, bool next)
            {
                MyPlanet planet; WaterView v; Vector3D p; if (!Where(out planet, out v, out p)) return;
                var ch = MySession.Static.LocalCharacter; if (ch.IsSitting) { Say("you are seated: leave the seat first"); return; }
                if (v.Land == null || v.Land.G == null || !v.Land.G.Ok) { Say("land biomes are off on this planet (" + LandSwap.LoadNote + ")"); return; }
                if (!next || biome != Last) _visited.Clear();
                _planet = planet; _v = v; _biome = biome; Last = biome; _c = planet.PositionComp.GetPosition(); _me = Vector3D.Normalize(p - _c);
                _cell = 0; _tried = 0; _hits.Clear(); _on = true; _sw.Restart();
                Say("looking for " + LandCover.Names[biome] + " on " + (v.Name ?? planet.Name) + " ...");
            }
            internal static void Stop() { _on = false; Say("biome search stopped"); }

            internal static void Tick()
            {
                if (!_on) return; _fr.Restart();
                try
                {
                    var l = _v.Land; var g = l.G; int cells = g.W * g.H;
                    while (_cell < cells)                                               // pass 1: the climate grid
                    {
                        if ((_cell & 255) == 0 && _fr.Elapsed.TotalMilliseconds > 2.0) return;
                        int cell = _cell++; double dx, dy, dz; int b = LandCover.CellBiome(g, cell, l.K, l.Shift, l.R, out dx, out dy, out dz);
                        if (b != _biome) continue;
                        var d = new Vector3D(dx, dy, dz);
                        if ((!double.IsNaN(_v.Sea) && _v.Ocean(d)) || _v.LakeAt(d) >= 0) continue;
                        _hits.Add(new KeyValuePair<double, int>(1 - d.Dot(_me), _cell - 1));
                    }
                    if (_tried == 0)
                    {
                        _hits.Sort((a, b) => a.Key.CompareTo(b.Key)); Probe.Set("biome_goto.cells_" + LandCover.Names[_biome], _hits.Count.ToString());
                        if (_hits.Count == 0) { _on = false; Say("no " + LandCover.Names[_biome] + " on this planet (Water's climate, the plugin's biome rule)"); return; }
                    }
                    for (; _tried < _hits.Count; _tried++)                              // pass 2: confirm at the game's own ground
                    {
                        if (_fr.Elapsed.TotalMilliseconds > 2.0) return;
                        int cell = _hits[_tried].Value; double dx, dy, dz; LandCover.CellBiome(g, cell, l.K, l.Shift, l.R, out dx, out dy, out dz); var d = new Vector3D(dx, dy, dz);
                        if (_visited.Any(q => q.Dot(d) > Math.Cos(2000.0 / _planet.AverageRadius))) continue;   // /bio next: 2 km from the places already visited
                        Vector3D surf; float cos; if (!Inside(d, out surf, out cos)) continue;
                        _on = false; _visited.Add(d); Go(surf, d, cos); return;
                    }
                    _on = false; Say("no confirmed place of " + LandCover.Names[_biome] + " left (" + _hits.Count + " grid cells looked at" + (_visited.Count > 0 ? ", " + _visited.Count + " visited" : "") + ")");
                }
                catch (Exception e) { _on = false; Say("biome search stopped by an error: " + e.Message); Probe.Error("commands.biome_goto", e); }
            }

            /// <summary>The biome at the game's real ground here and 300 m to four sides, on ground the swap gives our material.</summary>
            static bool Inside(Vector3D d, out Vector3D surf, out float cos)
            {
                var l = _v.Land; surf = _planet.GetClosestSurfacePointGlobal(_c + d * _planet.AverageRadius); cos = 1;
                var e1 = Vector3D.CalculatePerpendicularVector(d); var e2 = Vector3D.Cross(d, e1);
                Func<Vector3D, Vector3D> ground = q => _planet.GetClosestSurfacePointGlobal(_c + Vector3D.Normalize(q) * _planet.AverageRadius);
                var pa = ground(d * _planet.AverageRadius + e1 * 3); var pb = ground(d * _planet.AverageRadius - e1 * 3); var pc = ground(d * _planet.AverageRadius + e2 * 3); var pd = ground(d * _planet.AverageRadius - e2 * 3);
                var n = Vector3D.Cross(pa - pb, pc - pd); double nl = n.Length(); cos = nl > 1e-6 ? (float)Math.Abs(n.Dot(d) / nl) : 1f;
                if (cos < LandSwap.MinCosSlope) return false;                             // too steep: the swap leaves the game's ground there
                foreach (var off in new[] { Vector3D.Zero, e1 * 300, -e1 * 300, e2 * 300, -e2 * 300 })
                {
                    var q = off == Vector3D.Zero ? surf : ground(d * _planet.AverageRadius + off); double gr = (q - _c).Length(), surfM = (gr - l.Shift) / l.K - l.R;
                    var qd = Vector3D.Normalize(q - _c);
                    if ((!double.IsNaN(_v.Sea) && _v.Ocean(qd)) || _v.LakeAt(qd) >= 0) return false;
                    var p = qd * gr; if (LandCover.BiomeAt(l.G, p.X, p.Y, p.Z, surfM) != _biome) return false;
                }
                return true;
            }

            static void Go(Vector3D surf, Vector3D up, float cos)
            {
                var ch = MySession.Static.LocalCharacter;
                if (ch == null || ch.IsSitting) { Say("found " + LandCover.Names[_biome] + " but you are not on foot; not moved"); return; }
                var fwd = Vector3D.Normalize(Vector3D.Reject(ch.WorldMatrix.Forward, up)); if (!fwd.IsValid() || fwd.LengthSquared() < 0.5) fwd = Vector3D.CalculatePerpendicularVector(up);
                double from = (ch.PositionComp.GetPosition() - surf).Length();
                var at = surf - up * 1.0; var m = _planet.GetMaterialAt(ref at);
                ch.Teleport(MatrixD.CreateWorld(surf + up * 1.5, fwd, up), null, false);
                double lat = Math.Asin(up.Y) * 180 / Math.PI, lon = Math.Atan2(up.X, -up.Z) * 180 / Math.PI;
                Say("found " + LandCover.Names[_biome] + ": " + (from / 1000).ToString("F1") + " km away (lat " + lat.ToString("F1") + ", lon " + lon.ToString("F1") + "), slope " + (Math.Acos(Math.Min(1, cos)) * 180 / Math.PI).ToString("F0")
                    + " deg, ground " + (m == null ? "none" : m.Id.SubtypeName) + "; " + (_tried + 1) + " of " + _hits.Count + " grid cells, " + _sw.Elapsed.TotalSeconds.ToString("F1") + " s. /bio next: the next one");
                Probe.Count("biome_goto.found_" + LandCover.Names[_biome]);
            }
        }

        internal static void Tick() { Search.Tick(); Survey.Tick(); BiomeGo.Tick(); }
    }
}
