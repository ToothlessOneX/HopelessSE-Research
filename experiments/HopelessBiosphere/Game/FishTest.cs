// FishTest (2026-11-01): the first fish in the game, before the ecosystem exists -- to see the GPU body wave on our models in the
// owner's own game. "/seabed fish <species> [count]" puts count fish of that species (Latin or common name, any prefix) 3-8 m in front
// of the camera; each swims a slow circle at the cruise speed the model's beat was made for (1 body length per second, the same game
// choice as Data/fish_waves.csv), nose first, level. "/seabed fish clear" removes them. They are render-only entities: no physics, not
// saved, not synced; each fish gets its own phase and a beat rate within +-11 % through its key colour (FishShader).
// What else this changes: nothing until the command is used.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using VRage.Game.ModAPI;
using Sandbox.Game.Entities;
using Sandbox.Game.GameSystems;
using Sandbox.Game.World;
using VRage.Game.Entity;
using VRageMath;

namespace HopelessBiosphere
{
    static class FishTest
    {
        sealed class Fish { public MyEntity E; public Vector3D C; public double R, W, A0, Y; public float L; public int Pose; }
        static readonly List<Fish> _fish = new List<Fish>();
        static List<string[]> _rows;
        internal static string Note = "none";
        static List<string[]> Rows()
        {
            if (_rows != null) return _rows;
            _rows = new List<string[]>();
            var s = typeof(FishTest).Assembly.GetManifestResourceStream("HS/Data/fish_waves.csv");
            using (var r = new StreamReader(s)) { string l; while ((l = r.ReadLine()) != null) if (l.Length > 0 && l[0] != '#') _rows.Add(l.Split(',')); }
            return _rows;
        }
        // match the Latin name or the FishBase English name (fish_waves.csv column 11): exact, then the last word, then any whole word, then the start, then any part
        internal static float LengthM(int row) { var r = Rows().FirstOrDefault(x => int.Parse(x[0]) == row); return r == null ? 0.3f : float.Parse(r[2], CultureInfo.InvariantCulture); }
        internal static string CommonName(int row) { var r = Rows().FirstOrDefault(x => int.Parse(x[0]) == row); return r != null && r.Length > 10 ? r[10].Trim() : ""; }
        internal static int Pose(int row) { var r = Rows().FirstOrDefault(x => int.Parse(x[0]) == row); return r != null && r.Length > 9 ? int.Parse(r[9]) : 0; }
        internal static string[] Find(string name, out string also)
        {
            var rows = Rows(); string q = name.Trim().ToLowerInvariant();
            Func<string[], string> cn = x => x.Length > 10 ? x[10].ToLowerInvariant() : "";
            Func<string[], string> la = x => x[1].ToLowerInvariant();
            var hits = rows.Where(x => la(x) == q || cn(x) == q).ToList();
            if (hits.Count == 0) hits = rows.Where(x => cn(x).EndsWith(" " + q)).ToList();                 // the kind: "pike" -> Northern pike
            if (hits.Count == 0) hits = rows.Where(x => cn(x).Split(' ', '-').Contains(q)).ToList();
            if (hits.Count == 0) hits = rows.Where(x => la(x).StartsWith(q) || cn(x).StartsWith(q)).ToList();
            if (hits.Count == 0) hits = rows.Where(x => la(x).Contains(q) || cn(x).Contains(q)).ToList();
            if (hits.Count == 0) { also = "no species matches '" + name + "' (try a Latin or English name, e.g. pike, cod, shark, eel)"; return null; }
            also = hits.Count > 1 ? " (" + (hits.Count - 1) + " more match '" + name + "': " + string.Join(", ", hits.Skip(1).Take(6).Select(x => x.Length > 10 && x[10].Length > 0 ? x[10] : x[1])) + ")" : "";
            return hits[0];
        }
        internal static string Spawn(string name, int count)
        {
            var cam = MySector.MainCamera; if (cam == null) return "no camera";
            var rows = Rows();
            string also; var row = Find(name, out also);
            if (row == null) return also;
            int idx = int.Parse(row[0]); float L = float.Parse(row[2], CultureInfo.InvariantCulture);
            int pose = row.Length > 9 ? int.Parse(row[9]) : 0;                                         // fish_waves.csv column 10
            string model0 = Path.Combine(Plugin.Folder, "Mod", "Models", string.Format("HS_Fish_{0:000}.mwm", idx));
            if (!File.Exists(model0)) return row[1] + ": its model is not installed (" + Path.GetFileName(model0) + ")";
            var rnd = new Random(); var fwd = (Vector3D)cam.ForwardVector; var pos = cam.Position;
            var g = MyGravityProviderSystem.CalculateNaturalGravityInPoint(pos); var up = g.LengthSquared() > 1e-6 ? -Vector3D.Normalize(g) : (Vector3D)cam.UpVector;
            for (int i = 0; i < Math.Max(1, Math.Min(64, count)); i++)
            {
                var model = model0;
                var e = new MyEntity(); e.Init(null, model, null, null, null); e.Save = false; e.SyncFlag = false;
                e.Flags &= ~VRage.ModAPI.EntityFlags.Sync;
                var f = new Fish { E = e, L = L, Pose = pose, R = Math.Max(0.4, Math.Min(4.0, L * (3 + rnd.NextDouble() * 5))), Y = (rnd.NextDouble() - 0.5) * 1.5, A0 = rnd.NextDouble() * 2 * Math.PI };
                f.W = L * 1.0 / f.R * (rnd.Next(2) == 0 ? 1 : -1);                                   // 1 body length per second along the circle
                f.C = pos + fwd * (Math.Max(1.5, Math.Min(6.0, L * 12)) + f.R) + up * f.Y * Math.Min(1.0, L * 4);   // closer for small fish: a 9 cm clownfish at 6 m was a dot
                _fish.Add(f); MyEntities.Add(e); Place(f, 0, up);
                // key colour = (phase in beats, log2 of the beat rate, 0): the setter only reaches the renderer when EnableColorMaskHsv
                // is on and the render object exists (MyRenderComponentBase IL), so set it after the add. Z = 0 keeps clear of the
                // renderer's (0,-1,-1) sentinel (MyRenderableComponent.UpdateKeyColor IL).
                e.Render.EnableColorMaskHsv = true;
                e.Render.ColorMaskHsv = new Vector3((float)rnd.NextDouble(), (float)((rnd.NextDouble() - 0.5) * 0.3), 0);   // +-11 % rate
            }
            Note = _fish.Count + " test fish (" + row[1] + ", " + L.ToString("0.00") + " m)";
            return "spawned " + count + " " + (row.Length > 10 && row[10].Length > 0 ? row[10] + ", " : "") + row[1] + " (model row " + idx + ", " + L.ToString("0.00") + " m long)" + also;
        }
        static double _t;
        static void Place(Fish f, double t, Vector3D up)
        {
            var side = Vector3D.CalculatePerpendicularVector(up); var side2 = Vector3D.Cross(up, side);
            double a = f.A0 + f.W * t;
            var p = f.C + f.R * (Math.Cos(a) * side + Math.Sin(a) * side2);
            var vel = f.R * f.W * (-Math.Sin(a) * side + Math.Cos(a) * side2);
            var fwd = Vector3D.Normalize(vel);
            // model: snout at -Z = forward, back at +Y, its right side at +X (CreateWorld: right = forward x up)
            Vector3D mf = fwd, mu = up;
            if (f.Pose == 1) mu = Vector3D.Cross(up, fwd);          // right-eyed flatfish: lies on its blind left side, right side (+X) up
            else if (f.Pose == -1) mu = Vector3D.Cross(fwd, up);    // left-eyed flatfish: lies on its right side, left side up
            else if (f.Pose == 2) { mf = up; mu = -fwd; }           // seahorse: head up, drifting along its path
            f.E.WorldMatrix = MatrixD.CreateWorld(p, mf, mu);
        }
        internal static void Tick(double dt)
        {
            if (_fish.Count == 0) return; _t += dt;
            var cam = MySector.MainCamera; if (cam == null) return;
            var g = MyGravityProviderSystem.CalculateNaturalGravityInPoint(cam.Position); var up = g.LengthSquared() > 1e-6 ? -Vector3D.Normalize(g) : (Vector3D)cam.UpVector;
            foreach (var f in _fish) if (f.E != null && !f.E.Closed) Place(f, _t, up);
        }
        // /seabed fish find: a HUD marker on the nearest test fish and the nearest wild fish, with what the game says about them (probe)
        internal static string FindNearest()
        {
            var cam = MySector.MainCamera; if (cam == null) return "no camera";
            string t = Probe("test", _fish.Where(f => f.E != null && !f.E.Closed).Select(f => f.E), cam.Position);
            string w = Probe("wild", FishWorld.Entities(), cam.Position);
            return t + " | " + w;
        }
        static string Probe(string what, IEnumerable<MyEntity> es, Vector3D cam)
        {
            var list = es.ToList(); if (list.Count == 0) return "no " + what + " fish";
            var e = list.OrderBy(x => Vector3D.DistanceSquared(x.PositionComp.GetPosition(), cam)).First(); var p = e.PositionComp.GetPosition();
            double d = Vector3D.Distance(p, cam);
            try
            {
                var gps = Sandbox.ModAPI.MyAPIGateway.Session.GPS.Create("Fish (" + what + ")", "nearest " + what + " fish", p, true, true);
                Sandbox.ModAPI.MyAPIGateway.Session.GPS.AddLocalGps(gps);
            }
            catch { }
            uint id = e.Render.RenderObjectIDs != null && e.Render.RenderObjectIDs.Length > 0 ? e.Render.RenderObjectIDs[0] : uint.MaxValue;
            string label = FishWorld.Label(e);
            return list.Count + " " + what + " fish, nearest " + d.ToString("0.0") + " m away" + (label != null ? ": " + label : "") + " (HUD marker added); model " + (e.Model != null ? "loaded, " + e.Model.BoundingBoxSize.Length().ToString("0.00") + " m" : "NOT LOADED")
                + ", in scene " + e.InScene + ", render id " + (id == uint.MaxValue ? "none" : id.ToString()) + ", visible " + e.Render.Visible;
        }
        internal static string Clear()
        {
            int n = _fish.Count; foreach (var f in _fish) try { if (f.E != null && !f.E.Closed) f.E.Close(); } catch { }
            _fish.Clear(); Note = "none"; return "removed " + n + " test fish";
        }
    }
}
