using System;
using System.Collections.Generic;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRageMath;

namespace HopelessFlora
{
    /// <summary>
    /// *** A TEST BED FOR THE ADDITIVE SYSTEM, AND NOTHING ELSE. ***
    ///
    /// Owner, 2026-10-10: *"I want to actually build full plants with our additive system. we
    /// should probably use a separate mod and try generating a tree instead to allow for us to
    /// build the tech and iterate more easily."*
    ///
    /// So: nothing here generates anything on its own. It writes when asked and it undoes exactly.
    /// That is the point -- the loop is build, look, undo, change a knob, build again, with no
    /// world regeneration and no reload. Hopeless Caverns cannot be iterated that way because its
    /// flora is a by-product of a planet-wide carve; this is the same technique with the carve
    /// taken out of the way.
    ///
    /// It touches the world ONLY on an explicit command, only as a FILL, and every write is
    /// recorded for an exact undo.
    /// </summary>
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public class FloraSession : MySessionComponentBase
    {
        readonly VoxelWriter _writer = new VoxelWriter();
        readonly FloraProbe _probe = new FloraProbe();
        readonly List<Stroke> _strokes = new List<Stroke>();

        bool _hooked, _said;
        int _tick;
        byte _wood = 255, _leaf = 255;
        string _matReport = "not resolved yet";
        Vector3D _lastBase;
        MyPlanet _planet;

        public override void UpdateBeforeSimulation()
        {
            if (!_hooked)
            {
                _hooked = true;
                try { MyAPIGateway.Utilities.MessageEntered += OnMessage; } catch { }
            }
            if (!_said)
            {
                _said = true;
                FloraLog.Line("loaded. " + Brand.Command + " for commands.");
            }
            _tick++;

            if (_writer.Active && _planet != null)
            {
                if (_writer.Step(_planet, _planet.PositionComp.GetPosition()))
                {
                    FloraLog.Line(_writer.Report());
                    // ARM THE PROBE FROM THE STROKES, not from the writer's own counters.
                    _probe.Arm(_strokes, _tick);
                    FloraLog.Line("probe armed; reading back in " + FloraProbe.DelayTicks + " ticks.");
                }
            }

            if (_probe.Armed && _planet != null && _probe.Tick(_planet, _tick))
            {
                FloraLog.Line(_probe.Report());
                FloraLog.Flush();
                Say(_probe.Report());
            }
        }

        protected override void UnloadData()
        {
            try { MyAPIGateway.Utilities.MessageEntered -= OnMessage; } catch { }
            try { FloraLog.Flush(); } catch { }
        }

        static void Say(string s)
        {
            try { MyAPIGateway.Utilities.ShowMessage(Brand.Prefix, s); } catch { }
        }

        bool ResolveMaterials()
        {
            _wood = Resolve(TreeBuilder.WoodMaterial);
            _leaf = Resolve(TreeBuilder.LeafMaterial);
            _matReport = TreeBuilder.WoodMaterial + "=" + (_wood == 255 ? "UNKNOWN" : _wood.ToString())
                       + ", " + TreeBuilder.LeafMaterial + "=" + (_leaf == 255 ? "UNKNOWN" : _leaf.ToString());
            return _wood != 255 && _leaf != 255;
        }

        static byte Resolve(string name)
        {
            try
            {
                var def = MyDefinitionManager.Static.GetVoxelMaterialDefinition(name ?? "");
                return def == null ? (byte)255 : def.Index;
            }
            catch { return 255; }
        }

        MyPlanet NearestPlanet(Vector3D at)
        {
            MyPlanet best = null;
            double bestD = double.MaxValue;
            var ents = new HashSet<VRage.ModAPI.IMyEntity>();
            try { MyAPIGateway.Entities.GetEntities(ents, null); } catch { return null; }
            foreach (var e in ents)
            {
                var p = e as MyPlanet;
                if (p == null) continue;
                double d = Vector3D.DistanceSquared(p.PositionComp.GetPosition(), at);
                if (d < bestD) { bestD = d; best = p; }
            }
            return best;
        }

        void OnMessage(string text, ref bool sendToOthers)
        {
            if (text == null) return;
            string t = text.Trim();
            if (!t.StartsWith(Brand.Command, StringComparison.OrdinalIgnoreCase)) return;
            sendToOthers = false;
            string rest = t.Length > Brand.Command.Length ? t.Substring(Brand.Command.Length).Trim() : "";

            if (rest.Length == 0) { Status(); return; }

            if (rest.StartsWith("help", StringComparison.OrdinalIgnoreCase))
            {
                Say(Brand.Credit);
                Say(Brand.Command + " tree        build a tree where you stand");
                Say(Brand.Command + " undo        put the world back exactly");
                Say(Brand.Command + " set <k> <v> height radius flare bole pipe dom anglelow anglehigh");
                Say("                 zig fall minr cluster segments depth lat leaves leaffrom");
                Say(Brand.Command + " knobs       list the knobs and their values");
                Say(Brand.Command + " probe       repeat the last readback report");
                return;
            }

            if (rest.StartsWith("tree", StringComparison.OrdinalIgnoreCase)
             || rest.StartsWith("oak", StringComparison.OrdinalIgnoreCase)) { BuildTree(); return; }

            if (rest.StartsWith("undo", StringComparison.OrdinalIgnoreCase))
            {
                if (_planet == null) { Say("nothing built yet."); return; }
                _writer.Cancel();
                int missed;
                int n = _writer.Undo(_planet, out missed);
                Say("undid " + n + " blocks" + (missed > 0 ? (", " + missed + " were past the history cap") : "") + ".");
                FloraLog.Line("undo: " + n + " blocks restored.");
                FloraLog.Flush();
                return;
            }

            if (rest.StartsWith("probe", StringComparison.OrdinalIgnoreCase)) { Say(_probe.Report()); return; }
            if (rest.StartsWith("knobs", StringComparison.OrdinalIgnoreCase)) { Say(TreeBuilder.Describe()); Say(VoxelWriter.DescribeKnobs()); return; }

            if (rest.StartsWith("set ", StringComparison.OrdinalIgnoreCase)) { SetKnob(rest.Substring(4).Trim()); return; }

            Say("unknown. " + Brand.Command + " help");
        }

        void Status()
        {
            Say(Brand.Credit);
            Say(TreeBuilder.Describe());
            Say("materials: " + _matReport);
            Say(_writer.Report());
            Say(_probe.Report());
        }

        void BuildTree()
        {
            if (_writer.Active) { Say("still writing -- wait, or " + Brand.Command + " undo."); return; }
            Vector3D eye;
            try
            {
                var p = MyAPIGateway.Session.Player;
                if (p == null || p.Character == null) { Say("no character."); return; }
                eye = p.Character.GetPosition();
            }
            catch { Say("no character."); return; }

            _planet = NearestPlanet(eye);
            if (_planet == null) { Say("no planet nearby -- this builds on a planet surface."); return; }

            if (!ResolveMaterials())
            {
                // LOUD, not silent: an unknown material name is the single most likely reason a
                // build produces nothing, and Hopeless Caverns lost days to exactly that.
                Say("MATERIAL NOT FOUND: " + _matReport + ". Use " + Brand.Command + " set wood <name>.");
                FloraLog.Line("materials unresolved: " + _matReport);
                FloraLog.Flush();
                return;
            }

            Vector3D centre = _planet.PositionComp.GetPosition();
            Vector3D up = eye - centre;
            if (up.LengthSquared() < 1.0) { Say("degenerate position."); return; }
            up = Vector3D.Normalize(up);

            // Stand it on the ground and sink the base a metre so the trunk joins rather than
            // floats. GetClosestSurfacePointGlobal is the terrain, not the water.
            Vector3D ground;
            try { ground = _planet.GetClosestSurfacePointGlobal(eye); } catch { ground = eye; }
            _lastBase = ground - up * 1.0;

            int seed = (int)(_lastBase.X * 13.0 + _lastBase.Y * 71.0 + _lastBase.Z * 131.0);
            _strokes.Clear();
            TreeBuilder.Build(_lastBase, up, seed, _wood, _leaf, _strokes);
            _writer.Queue(_strokes);

            Say("building " + _strokes.Count + " strokes. " + TreeBuilder.Describe());
            FloraLog.Line("build: " + _strokes.Count + " strokes, seed " + seed
                          + ", materials " + _matReport + " | " + TreeBuilder.Describe());
        }

        void SetKnob(string s)
        {
            int sp = s.IndexOf(' ');
            if (sp <= 0) { Say("set <knob> <value>"); return; }
            string k = s.Substring(0, sp).Trim().ToLowerInvariant();
            string v = s.Substring(sp + 1).Trim();

            if (k == "wood") { TreeBuilder.WoodMaterial = v; ResolveMaterials(); Say("wood=" + v + " -> " + _matReport); return; }
            if (k == "leaf") { TreeBuilder.LeafMaterial = v; ResolveMaterials(); Say("leaf=" + v + " -> " + _matReport); return; }

            // *** DISPATCH ON THE KNOB NAME, NOT ON HOW THE VALUE PARSES. ***
            // This used to try float.TryParse first. "5" parses as a float, so every integer knob
            // (segments, depth, lat, leaves, leaffrom, max) fell through to the float switch, hit
            // `default:` and reported "unknown knob" -- six knobs that read as typos instead of as
            // a bug, for as long as they have existed. The name decides the type now.
            int i; float f;
            switch (k)
            {
                case "segments": case "depth": case "lat":
                case "leaves": case "leaffrom": case "max":
                    if (!int.TryParse(v, out i)) { Say("'" + k + "' needs a whole number."); return; }
                    if (k == "segments")      TreeBuilder.SegmentsPerRun = i < 1 ? 1 : i;
                    else if (k == "depth")    TreeBuilder.MaxDepth       = i < 1 ? 1 : i;
                    else if (k == "lat")      TreeBuilder.LateralsPerRun = i < 0 ? 0 : i;
                    else if (k == "leaves")   TreeBuilder.LeafBlobs      = i < 0 ? 0 : i;
                    else if (k == "leaffrom") TreeBuilder.LeafFromDepth  = i < 0 ? 0 : i;
                    else                      TreeBuilder.MaxStrokes     = i < 1 ? 1 : i;
                    Say(k + " = " + i + ". " + Brand.Command + " tree to rebuild.");
                    return;
            }

            if (!float.TryParse(v, out f)) { Say("could not read '" + v + "' as a number."); return; }
            switch (k)
            {
                case "height":    TreeBuilder.HeightM = f;         break;
                case "radius":    TreeBuilder.TrunkRadiusM = f;    break;
                case "flare":     TreeBuilder.FlareM = f;          break;
                case "bole":      TreeBuilder.ClearBole = f;       break;
                case "pipe":      TreeBuilder.PipeExponent = f;    break;
                case "dom":       TreeBuilder.Dominance = f;       break;
                case "anglelow":  TreeBuilder.BranchAngleLow = f;  break;
                case "anglehigh": TreeBuilder.BranchAngleHigh = f; break;
                case "zig":       TreeBuilder.ZigZagDeg = f;       break;
                case "fall":      TreeBuilder.LengthFalloff = f;   break;
                case "minr":      TreeBuilder.MinRadiusM = f;      break;
                case "cluster":   TreeBuilder.LeafClusterM = f;    break;
                case "budget":    VoxelWriter.BudgetMs = f;        break;

                // *** Band DIVIDES the distance field. Zero or negative would put Inf/NaN into
                // content, and NaN defeats every "cannot answer" guard written as a <= test.
                // Clamped here, at the only place it can be set, and the clamp is reported. ***
                case "band":
                    if (f < 1.0f) { Say("band floored at 1.0 (it divides the field; 0 would be NaN)."); f = 1.0f; }
                    if (f > 6.0f) { Say("band capped at 6.0 (measured worst error grows past 2.0)."); f = 6.0f; }
                    VoxelWriter.Band = f;
                    Say("band = " + f.ToString("0.00") + "  (2.00 is measured-optimal: 3.80 mm worst"
                        + " placement error. 1.00 is the old convention: 88.50 mm.)");
                    return;
                case "relief":
                    if (f < 0f) f = 0f;
                    if (f > 0.5f) { Say("relief capped at 0.50 m."); f = 0.5f; }
                    VoxelWriter.ReliefM = f;
                    Say("relief = " + f.ToString("0.000") + " m  (floor is 0.0038 m; 0 = bare capsules)");
                    return;
                case "reliefpitch":
                    if (f < 2.5f) { Say("pitch floored at 2.5 m -- below that relief aliases into noise on the 1 m lattice."); f = 2.5f; }
                    VoxelWriter.ReliefPitchM = f;
                    Say("reliefpitch = " + f.ToString("0.00") + " m  (3.00 measured as the shape floor)");
                    return;
                case "reliefleaf":
                    if (f < 0f) f = 0f;
                    if (f > 0.5f) f = 0.5f;
                    VoxelWriter.ReliefLeafM = f;
                    Say("reliefleaf = " + f.ToString("0.000") + " m");
                    return;

                default: Say("unknown knob '" + k + "'. " + Brand.Command + " knobs"); return;
            }
            Say(k + " = " + f.ToString("0.00") + ". " + Brand.Command + " tree to rebuild.");
            return;
        }
    }
}
