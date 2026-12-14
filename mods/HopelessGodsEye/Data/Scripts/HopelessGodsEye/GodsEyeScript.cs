// GOD'S EYE VIEW, ON A SCREEN.
//
// A text surface script: any LCD, cockpit or control-seat screen offers it
// in its Content > Script list as "God's Eye View". No programmable block,
// no plugin.
//
// Each frame (six a second):
//   1. fill an EyeWorld from the shared scan: live positions, axes, block shapes
//   2. ask the core where the camera goes (EyePlanner)
//   3. sample the real planet surface under that view - a few hundred
//      points a frame, coarse to fine, into a HeightField
//   4. hand it all to the core (EyeScene) and turn its sprites into MySprites
//
// Like the plugin, each redraw also reads the world data the HUD needs
// (WorldFeed: GPS, gravity, weather, ore, weapons, your ship, encounters, the
// target's numbers), follows a Link= group's target, merges the contacts the
// server sent (multiplayer), and carries out route GPS / FLY and the alarm
// output (Orders). Faction tags and colours, and the height of moving ships
// over the ground, go on the contacts.
//
// The core files name no game type and are tested offline. The constructor
// signature and the sprite conversion follow Hopeless System Map.
using System;
using System.Collections.Generic;
using System.Text;
using System.Diagnostics;
using Sandbox.Game.Entities;
using Sandbox.Game.GameSystems.TextSurfaceScripts;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.GUI.TextPanel;
using VRage.Game.Models;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;
using IngameTextSurface = Sandbox.ModAPI.Ingame.IMyTextSurface;
using IngameCubeBlock = VRage.Game.ModAPI.Ingame.IMyCubeBlock;

namespace HopelessGodsEye
{
    [MyTextSurfaceScript(GodsEyeScript.Id, "God's Eye View")]
    public class GodsEyeScript : MyTSSCommon
    {
        public const string Id = "HopelessGodsEye";

        static readonly List<GodsEyeScript> s_live = new List<GodsEyeScript>();
        public static int LiveCount { get { return s_live.Count; } }
        public static List<GodsEyeScript> Live { get { return s_live; } }
        public static void ForgetAll() { s_live.Clear(); Links.Clear(); }

        /// <summary>Target locks shared by screens with the same Link= name (this session).</summary>
        public static readonly LinkBoard Links = new LinkBoard();
        readonly LinkSync m_link = new LinkSync();
        readonly WorldFeed m_feedData = new WorldFeed();
        readonly HashSet<long> m_known = new HashSet<long>();
        readonly Dictionary<long, IMyFaction> m_factions = new Dictionary<long, IMyFaction>();
        string m_marksKey;
        ViewPlan m_plan;
        MyPlanet m_planet;
        string m_sysLogKey = "";

        /// <summary>Does this mod's God's Eye script run on this block? (The plugin's replaces it when the plugin is loaded.)</summary>
        public static bool Has(long blockId)
        {
            for (int i = 0; i < s_live.Count; i++)
            {
                var e = s_live[i].m_block as IMyEntity;
                if (e != null && e.EntityId == blockId) return true;
            }
            return false;
        }

        /// <summary>Most surface samples per frame per screen; the real limit is
        /// time (SampleMs). GetClosestSurfacePointGlobal is the cost.</summary>
        public const int SampleBudget = 1000;
        public const double SampleMs = 1.5;

        /// <summary>Touch events since the last redraw, filled every tick by Touch.</summary>
        public readonly TouchLatch Latch = new TouchLatch();

        readonly EyeScene m_scene = new EyeScene();
        readonly EyeWorld m_world = new EyeWorld();
        readonly List<Contact> m_pool = new List<Contact>();
        readonly HashSet<long> m_construct = new HashSet<long>();
        string m_homeNote = "";
        readonly Dictionary<long, Relation> m_relations = new Dictionary<long, Relation>();
        readonly StringBuilder m_sb = new StringBuilder();

        EyeSettings m_settings = new EyeSettings();
        string m_lastData;
        string m_circle = "SquareSimple", m_ring = "SquareSimple", m_tri = "SquareSimple";
        float m_charW = 19f, m_lineH = 30f;
        int m_runs, m_scanVersion = -1;
        bool m_loggedFirst, m_loggedError, m_loggedField;
        HeightField m_field;
        MyPlanet m_fieldPlanet;
        Mat m_family;
        double m_sampleMs, m_frameMs;
        int m_samplesLast;
        string m_touchKey;
        ScreenRect m_calRect;           // calibrated, in the block's frame
        bool m_hasCal, m_isPanel;
        readonly Vector3D[] m_calPts = new Vector3D[3];
        double m_calStarted;

        public GodsEyeScript(IngameTextSurface surface, IngameCubeBlock block, Vector2 size)
            : base(surface, block, size)
        {
            try
            {
                var have = new List<string>();
                surface.GetSprites(have);
                if (have.Contains("Circle")) m_circle = "Circle";
                if (have.Contains("CircleHollow")) m_ring = "CircleHollow";
                if (have.Contains("Triangle")) m_tri = "Triangle";
            }
            catch (Exception) { }
            try
            {
                m_sb.Clear().Append("0000000000");
                Vector2 v = surface.MeasureStringInPixels(m_sb, "Monospace", 1f);
                if (v.X > 1) { m_charW = v.X / 10f; m_lineH = Math.Max(8f, v.Y); }
            }
            catch (Exception) { }

            long id = 0;
            try { id = block.EntityId; } catch { }
            m_scene.Seed = Credit.Seed(id, surface.GetHashCode());
            m_world.ScreenId = id;
            try
            {
                var cb = block as IMyCubeBlock;
                m_isPanel = block is Sandbox.ModAPI.Ingame.IMyTextPanel;
                string sub = cb != null ? cb.BlockDefinition.SubtypeId : "?";
                m_touchKey = (cb != null ? cb.BlockDefinition.TypeIdString : "?") + "/" + sub + "|" + (surface.Name ?? "");
                m_hasCal = Touch.TryGetCalibration(m_touchKey, out m_calRect);
                m_scene.Ui.Calibrated = m_hasCal;
            }
            catch (Exception) { m_touchKey = "?"; }
            s_live.Add(this);
            m_marksKey = id + "-" + (surface.Name ?? "s");
            WorldFeed.LoadMarks(m_marksKey, m_scene.Ui);
            // A Console block's projection area: the sand table (Role=table by default).
            try { m_sand = SandDriver.For(block, surface); } catch (Exception e) { Credit.Log("sand table: not set up: " + e.Message); }
            if (m_sand != null) Credit.Log("sand table: '" + BlockName(block as IMyCubeBlock) + "' is a holo table (projector that scales): God's Eye runs there as Role=table and projects the sand table");
        }
        SandDriver m_sand;

        public override ScriptUpdate NeedsUpdate { get { return ScriptUpdate.Update10; } }

        public override void Dispose()
        {
            try { if (m_sand != null) m_sand.Dispose(); } catch { }
            s_live.Remove(this);
            base.Dispose();
        }

        public override void Run()
        {
            try
            {
                base.Run();
                Draw();
            }
            catch (Exception e)
            {
                if (!m_loggedError)
                {
                    m_loggedError = true;
                    Credit.Log("drawing failed on one screen (logged once per screen): " + e);
                }
                try
                {
                    using (var f = m_surface.DrawFrame())
                        f.Add(MySprite.CreateText("GOD'S EYE: error, see the game log", "Monospace",
                                                  m_foregroundColor, 0.6f, TextAlignment.LEFT));
                }
                catch { }
            }
        }

        void Draw()
        {
            m_runs++;
            var blk = m_block as IMyCubeBlock;
            if (blk == null || blk.CubeGrid == null) return;
            var grid = blk.CubeGrid;
            double now = MyAPIGateway.Session.ElapsedPlayTime.TotalSeconds;

            if (m_runs % 3 == 1 || m_lastData == null) ReadOptions();
            long t0 = Stopwatch.GetTimestamp();

            // ---- touch: everything since the last redraw, oldest first ----
            if (m_settings.Touch) Latch.Drain(m_scene.Ui, m_scene.LastLens, TouchLatch.RadiansPerPixel(m_scene.LastLens));
            else { Latch.Clear(); m_scene.Ui.CalibrationStep = -1; }
            m_link.Step(Links, m_settings.Link, m_scene.Ui);
            EyeScene.BaseCannotFly(m_world, m_scene.Ui);    // a static base cannot fly: FLY becomes GPS
            if (m_scene.Ui.RouteGpsRequest) { m_scene.Ui.RouteGpsRequest = false; m_scene.Ui.LastEvent = Orders.ToGps(m_scene.Ui.Route, BlockName(blk)); }
            if (m_scene.Ui.RouteFlyRequest) { m_scene.Ui.RouteFlyRequest = false; m_scene.Ui.LastEvent = Orders.Fly(blk, m_scene.Ui.Route); }
            if (m_scene.Ui.CalibrationStep >= 0 && now - m_calStarted > 60) CancelCalibration();
            if (m_scene.Ui.CalibrationStep == 0 && m_calStarted <= 0) m_calStarted = now;
            if (Scanner.Version != m_scanVersion)
            {
                m_scanVersion = Scanner.Version;
                Scanner.ConstructOf(grid, m_construct);
                string home = Scanner.HomeOf(grid, m_world);
                if (home != m_homeNote) { m_homeNote = home; Credit.Log("screen '" + BlockName(blk) + "' is on " + home); }
                m_relations.Clear();
                m_factions.Clear();
            }

            // ---- the world ----
            m_world.ScreenPosition = V(blk.GetPosition());
            m_world.SelfGridId = grid.EntityId;
            m_world.SessionSeconds = now;
            m_world.Utc = DateTime.UtcNow;
            m_world.Capped = Scanner.Capped;
            m_world.SunDirection = Sun();
            FillPlanet(blk.GetPosition());
            FillContacts(blk, now);
            m_feedData.Fill(m_world, m_scene, m_plan, blk, now);
            if (m_scene.Ui.MarksChanged) { m_scene.Ui.MarksChanged = false; WorldFeed.SaveMarks(m_marksKey, m_scene.Ui); }

            // ---- the camera, then the ground under it ----
            Vector2 tex = m_surface.TextureSize, surf = m_surface.SurfaceSize;
            Vector2 off = (tex - surf) * 0.5f;
            var vp = new Viewport(0, 0, surf.X, surf.Y, m_charW, m_lineH);
            var plan = m_scene.Plan(m_world, m_settings);
            m_plan = plan;
            if (m_sand != null) { m_sand.Step(m_world, plan, m_settings, now); m_world.Sand = m_sand.Status; }
            // The table screen draws no ground: its sand table samples its own.
            if (m_settings.Role != ScreenRole.Table) SampleGround(plan, EyeScene.FieldSamplesFor(EyeScene.Layout(vp)));
            m_world.Terrain = plan.OnPlanet ? m_field : null;
            m_world.Status = string.Format("{0:0.0} MS  CELL {1:0.0} PX  {2} SPRITES  {3} SAMPLES",
                m_frameMs, m_scene.CurrentCell, m_scene.LastSprites, m_samplesLast);
            if (m_settings.Touch && !m_hasCal && !m_isPanel && m_scene.Ui.CalibrationStep < 0 && string.IsNullOrEmpty(m_scene.Ui.LastEvent))
                m_scene.Ui.LastEvent = "set Touch=calibrate in Custom Data";

            // ---- draw ----
            var sprites = m_scene.Render(m_world, m_settings, vp, plan);
            if (m_scene.AlarmEdge != 0 && m_settings.Alarm.Length > 0)
            {
                string r = Orders.Alarm(blk, m_settings.Alarm, m_scene.AlarmEdge > 0);
                if (r.Length > 0) m_scene.Ui.LastEvent = r;
            }
            using (var f = m_surface.DrawFrame())
                for (int i = 0; i < sprites.Count; i++) f.Add(ToSprite(sprites[i], off));

            m_frameMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            m_scene.ReportFrameMs(m_frameMs, m_settings);

            if (!m_loggedFirst)
            {
                m_loggedFirst = true;
                Credit.Log(string.Format(
                    "screen on '{0}': surface {1:0}x{2:0}, font {3:0.0}x{4:0.0} px, sprites circle={5} ring={6} triangle={7}; " +
                    "first frame {8} sprites ({9} ground, {10} block cells), {11} candidates, planet {12}, settings {13}",
                    BlockName(blk), surf.X, surf.Y, m_charW, m_lineH, m_circle, m_ring, m_tri,
                    sprites.Count, m_scene.LastRasterSprites, m_scene.LastShapeCells, plan.CandidateCount,
                    m_world.Planet.Valid ? m_world.Planet.Name : "none",
                    m_settings.FoundSection ? "from Custom Data" : "defaults"));
            }
            if (!m_loggedField && m_field != null && m_field.Complete)
            {
                m_loggedField = true;
                Credit.Log(string.Format("ground for one screen complete: {0}x{0} samples over {1:0} m, heights {2:0.0}..{3:0.0} m, " +
                    "last frame's sampling {4:0.00} ms", m_field.N, m_field.Half * 2, m_field.MinH, m_field.MaxH, m_sampleMs));
            }
            SystemProbe(blk, plan);
        }

        /// <summary>System map probe: what the map knows, once when it first has every edge, and on each new route.</summary>
        void SystemProbe(IMyCubeBlock blk, ViewPlan plan)
        {
            if (!m_scene.SystemView(m_settings)) return;
            var map = m_scene.System;
            int known = 0; foreach (var b in map.Bodies) if (b.EdgeKnown) known++;
            string key = map.Bodies.Count + "/" + known + "/" + map.DestVersion;
            if (key == m_sysLogKey || (known != map.Bodies.Count && map.DestVersion == 0)) return;
            m_sysLogKey = key;
            var sb = new StringBuilder();
            foreach (var b in map.Bodies) sb.Append(b.Body.Name).Append(" r ").Append((b.Body.Radius / 1000).ToString("0.0")).Append(" km edge ").Append(b.EdgeKnown ? (b.EdgeM / 1000).ToString("0.0") + " km" : "?").Append("; ");
            Credit.Log(string.Format("system map on '{0}': {1} bodies ({2}gravity samples {3}), plane normal {4:0.000} {5:0.000} {6:0.000}, extent {7:0} km, camera {8:0} km out, {9} markers, {10} clusters, encounters {11}; route: {12}",
                BlockName(blk), map.Bodies.Count, sb, map.EdgeProbes, map.Normal.X, map.Normal.Y, map.Normal.Z, map.ExtentM / 1000, plan.Distance / 1000,
                m_scene.Hud.LastSysMarks, m_scene.Hud.LastSysClusters, WorldFeed.EncounterNote,
                map.Route.Valid ? map.Route.Dest + " " + (map.Route.DistanceM / 1000).ToString("0.0") + " km, " + map.Route.Points.Count + " legs, H2 " + map.Route.H2NeedL.ToString("0") + " L of " + map.Route.H2HaveL.ToString("0") + (map.Route.H2Measured ? " measured" : " est") + ", mass " + m_world.ShipMassKg.ToString("0") + " kg, limit " + m_world.MaxSpeed.ToString("0") + " m/s, " + map.Route.Dangers.Count + " dangers" : "none"));
        }

        // ---- terminal actions and programmable blocks ----

        /// <summary>Run one button on every God's Eye surface of this block.</summary>
        public static int Act(long blockId, string what)
        {
            int n = 0;
            for (int i = 0; i < s_live.Count; i++)
            {
                var sc = s_live[i];
                var ent = sc.m_block as IMyEntity;
                if (ent == null || ent.EntityId != blockId) continue;
                var ui = sc.m_scene.Ui;
                var r = new UiRegion();
                switch (what)
                {
                    case "next": r.Action = UiAction.Next; break;
                    case "prev": r.Action = UiAction.Prev; break;
                    case "auto": r.Action = UiAction.Auto; break;
                    case "zoomin": r.Action = UiAction.ZoomIn; break;
                    case "zoomout": r.Action = UiAction.ZoomOut; break;
                    case "mode": r.Action = UiAction.Mode; r.Arg = ((int)sc.m_settings.Mode + 1) % 6; break;
                    case "layout": r.Action = UiAction.Layout; r.Arg = (int)Insets.NextLayout(ui.Layout); break;
                    case "replay": r.Action = UiAction.Replay; break;
                    case "survey": r.Action = UiAction.Survey; break;
                    case "pause": r.Action = UiAction.Pause; break;
                    case "cinema": r.Action = UiAction.Cinema; break;
                    case "top": r.Action = UiAction.View; r.Arg = 90; break;
                    case "oblique": r.Action = UiAction.View; r.Arg = 55; break;
                    case "low": r.Action = UiAction.View; r.Arg = 25; break;
                    default: continue;
                }
                ui.Apply(r);
                ui.LastEvent = "action " + what;
                n++;
            }
            return n;
        }

        public bool KeysEnabled { get { return m_settings.Keys; } }

        /// <summary>For /godseye test: is this screen doing what its settings ask?</summary>
        public bool Healthy(out string why)
        {
            var blk = m_block as IMyCubeBlock;
            string name = blk != null ? BlockName(blk) : "?";
            string touch = "touch " + (m_settings.Touch ? (m_hasCal ? "calibrated" : m_isPanel ? "box face" : "none (calibrate)") : "off");
            if (m_settings.Problems.Count > 0) { why = name + ": Custom Data problems: " + string.Join("; ", m_settings.Problems) + ", " + touch; return false; }
            if (m_runs == 0) { why = name + ": not drawn yet, " + touch; return true; }
            why = string.Format("{0}: {1} sprites, {2:0.0} ms, {3}, keys {4}", name, m_scene.LastSprites, m_frameMs, touch, m_settings.Keys ? "on" : "off");
            return m_frameMs < 50;
        }

        /// <summary>/godseye log: one screen's state.</summary>
        public string Describe()
        {
            var blk = m_block as IMyCubeBlock;
            var s = m_settings; var ui = m_scene.Ui;
            return string.Format(
                "screen '{0}' key={1} touch={2} cal={3} role={4} mode={5} layout={6} show={7} link='{8}' keys={9} alarm='{10}'\n" +
                "  hud {11:0.0} ms, sprites {12}, ground samples {13}, plan candidates {14}, target {15}; ui pinned={16} auto={17} zoom={18:0.00} follow={19} keysPressed={20} clicks={21} drags={22}; link sent={23} taken={24}; marks key {25}\n" +
                "  world: gravity {26:0.00} g, weather '{27}', cursor ore '{28}', {29} waypoints, {30} weapon ranges, ship {31:0} kg, H2 {32:0}/{33:0} L, {34} encounters\n" +
                "  settings problems: {35}",
                blk != null ? BlockName(blk) : "?", m_touchKey, s.Touch, m_hasCal, EyeSettings.RoleName(s.Role), EyeSettings.ModeName(s.Mode), EyeSettings.LayoutName(s.Layout),
                EyeSettings.ShowName(s.Show), s.Link, s.Keys, s.Alarm,
                m_frameMs, m_scene.LastSprites, m_samplesLast, m_plan.CandidateCount, m_plan.Target != null ? m_plan.Target.Name : "none",
                ui.PinnedId, ui.AutoCycle, ui.ZoomMul, ui.Follow, ui.Keys, ui.Clicks, ui.Drags, m_link.Sent, m_link.Taken, m_marksKey,
                m_world.GravityG, m_world.Weather, m_world.CursorOre, m_world.Waypoints.Count, m_world.WeaponRanges.Count, m_world.ShipMassKg, m_world.H2StoredL, m_world.H2CapacityL, m_world.Encounters.Count,
                s.Problems.Count == 0 ? "none" : string.Join("; ", s.Problems)) + (m_sand != null ? "\n  " + m_sand.Describe() : "");
        }

        // ---- touch ---------------------------------------------------------

        public bool TouchEnabled { get { return m_settings.Touch && m_block != null; } }
        public bool Calibrating { get { return m_scene.Ui.CalibrationStep >= 0; } }

        /// <summary>Close enough to bother with? Reach is TouchRange from the
        /// character plus however far the camera sits behind the head.</summary>
        bool Reach(Vector3D from, double extra, out IMyEntity ent, out double range)
        {
            ent = m_block as IMyEntity;
            range = 0;
            var blk = m_block as IMyCubeBlock;
            if (ent == null || blk == null || ent.Closed || blk.CubeGrid == null) return false;
            range = m_settings.TouchRangeM + extra;
            double r = range + ent.LocalAABB.HalfExtents.Length();
            return Vector3D.DistanceSquared(from, ent.WorldMatrix.Translation) <= r * r;
        }

        /// <summary>Where the aim meets this screen, in surface pixels, and how
        /// far away. Uses the calibrated rectangle when there is one, else the
        /// face of a plain LCD panel's box; other blocks need calibrating.</summary>
        public bool TryAim(Vector3D from, Vector3D dir, double extra, out float x, out float y, out double t)
        {
            x = y = 0; t = 0;
            IMyEntity ent; double range;
            if (!Reach(from, extra, out ent, out range)) return false;
            if (!m_hasCal && Touch.TryGetCalibration(m_touchKey, out m_calRect)) { m_hasCal = true; m_scene.Ui.Calibrated = true; }
            MatrixD inv = MatrixD.Invert(ent.WorldMatrix);
            V3 lf = V(Vector3D.Transform(from, inv)), ld = V(Vector3D.TransformNormal(dir, inv));
            Vector2 surf = m_surface.SurfaceSize;
            ScreenRect r;
            if (m_hasCal) r = m_calRect;
            else if (m_isPanel)
            {
                BoundingBox bb = ent.LocalAABB;
                r = ScreenRect.FaceRect(V(bb.Min), V(bb.Max), lf, ld, new V3(0, 1, 0), surf.X / Math.Max(1f, surf.Y));
            }
            else return false;
            double u, v;
            if (!r.Ray(lf, ld, range, out u, out v, out t)) return false;
            x = (float)(u * surf.X);
            y = (float)(v * surf.Y);
            return true;
        }

        /// <summary>For calibration: the exact point on the block's model under
        /// the aim (the box, if the model can't be hit).</summary>
        public bool HitModel(Vector3D from, Vector3D dir, double extra, out Vector3D hit, out double t)
        {
            hit = Vector3D.Zero; t = 0;
            IMyEntity ent; double range;
            if (!Reach(from, extra, out ent, out range)) return false;
            var line = new LineD(from, from + dir * range);
            try
            {
                MyIntersectionResultLineTriangleEx? res;
                if (ent.GetIntersectionWithLine(ref line, out res, IntersectionFlags.ALL_TRIANGLES) && res.HasValue)
                {
                    hit = res.Value.IntersectionPointInWorldSpace;
                    t = Vector3D.Distance(from, hit);
                    m_calByModel = true;
                    return true;
                }
            }
            catch (Exception) { }
            MatrixD inv = MatrixD.Invert(ent.WorldMatrix);
            BoundingBox bb = ent.LocalAABB;
            var ray = new RayD(Vector3D.Transform(from, inv), Vector3D.TransformNormal(dir, inv));
            double? d = new BoundingBoxD(bb.Min, bb.Max).Intersects(ray);
            if (!d.HasValue || d.Value > range) return false;
            t = d.Value;
            hit = from + dir * t;
            m_calByModel = false;
            return true;
        }
        bool m_calByModel;

        /// <summary>The player clicked on the current cross. After the third,
        /// solve the rectangle, check it is screen-shaped, keep it.</summary>
        public void CalibrationPoint(Vector3D worldHit)
        {
            var ui = m_scene.Ui;
            int k = ui.CalibrationStep;
            if (k < 0 || k > 2) return;
            var ent = m_block as IMyEntity;
            if (ent == null) return;
            m_calPts[k] = Vector3D.Transform(worldHit, MatrixD.Invert(ent.WorldMatrix));
            ui.CalibrationStep = k + 1;
            ui.LastEvent = "point " + (k + 1) + " of 3" + (m_calByModel ? "" : " (box)");
            if (ui.CalibrationStep < 3) return;

            ui.CalibrationStep = -1;
            m_calStarted = 0;
            var r = ScreenRect.FromThree(V(m_calPts[0]), UiState.CalU[0], UiState.CalV[0],
                                         V(m_calPts[1]), UiState.CalU[1], UiState.CalV[1],
                                         V(m_calPts[2]), UiState.CalU[2], UiState.CalV[2]);
            double w = r.U.Length(), h = r.V.Length();
            double skew = r.Valid ? Math.Abs(V3.Dot(r.U, r.V)) / (w * h) : 1;
            if (!r.Valid || w < 0.05 || h < 0.05 || w > 25 || h > 25 || skew > 0.25)
            {
                ui.LastEvent = "calibration did not fit, try again";
                Credit.Log(string.Format("touch: calibration of {0} rejected: {1:0.00} x {2:0.00} m, skew {3:0.00}", m_touchKey, w, h, skew));
                return;
            }
            m_calRect = r;
            m_hasCal = true;
            ui.Calibrated = true;
            Touch.SaveCalibration(m_touchKey, r);
            ui.LastEvent = "calibrated";
            Credit.Log(string.Format("touch: {0} calibrated: {1:0.000} x {2:0.000} m, skew {3:0.000}, by {4}",
                m_touchKey, w, h, skew, m_calByModel ? "model" : "box"));
        }

        public void CancelCalibration()
        {
            m_scene.Ui.CalibrationStep = -1;
            m_calStarted = 0;
            m_scene.Ui.LastEvent = "calibration cancelled";
        }

        // ---- contacts ----------------------------------------------------

        void FillContacts(IMyCubeBlock blk, double now)
        {
            long viewer = blk.OwnerId;
            if (viewer == 0 && MyAPIGateway.Session.Player != null) viewer = MyAPIGateway.Session.Player.IdentityId;

            m_world.Contacts.Clear();
            m_world.Bodies.Clear();
            // The system map measures gravity edges with the game's own gravity (Mod API).
            if (m_world.GravityAt == null)
                m_world.GravityAt = p => { float interference; Vector3 g = MyAPIGateway.Physics.CalculateNaturalGravityAt(new Vector3D(p.X, p.Y, p.Z), out interference); return new V3(g.X, g.Y, g.Z); };
            var items = Scanner.Items;
            for (int i = 0; i < items.Count; i++)
            {
                var t = items[i];
                var e = t.Entity;
                if (e == null || e.MarkedForClose || e.Closed) continue;

                Contact c = Pooled(m_world.Contacts.Count);
                c.Id = e.EntityId;
                c.Kind = t.Kind;
                c.Name = t.Name;
                c.Radius = t.Radius;
                c.AtmosphereRadius = t.Atmosphere;
                c.LargeGrid = t.Large;
                c.Position = V(e.GetPosition());
                c.Velocity = e.Physics != null ? V(e.Physics.LinearVelocity) : new V3(0, 0, 0);
                MatrixD m = e.WorldMatrix;
                c.Forward = V(m.Forward); c.Up = V(m.Up); c.Right = V(m.Right);
                c.Shape = null;
                c.Detail = null;
                c.PlanetMat = Mat.Unknown;
                c.FactionTag = ""; c.FactionColor = new Rgba(0, 0, 0, 0);
                c.Altitude = -1;
                c.Remote = false;
                if (t.OwnerId != 0 && t.Kind != ContactKind.Planet && t.Kind != ContactKind.Asteroid) Faction(t.OwnerId, c);

                if (t.Kind == ContactKind.Planet) { c.Rel = Relation.Unowned; c.PlanetMat = Family(t.Name); }
                else if (t.Kind == ContactKind.Asteroid) c.Rel = Relation.Unowned;
                else if (m_construct.Contains(c.Id)) c.Rel = Relation.Self;
                else c.Rel = RelationTo(viewer, t.OwnerId);

                if (t.Kind == ContactKind.Ship || t.Kind == ContactKind.Station)
                {
                    // Only grids near the screen are worth reading block by block.
                    if ((c.Position - m_world.ScreenPosition).Length() < m_settings.CycleRangeM * 1.5)
                    {
                        Vector3D origin;
                        c.Shape = Shapes.Get(e as IMyCubeGrid, now, GodsEyeSession.Tick, out origin);
                        c.ShapeOrigin = V(origin);
                    }
                }
                if (m_planet != null && (t.Kind == ContactKind.Ship || t.Kind == ContactKind.Character) && c.Velocity.LengthSq() > 4)
                {
                    try
                    {
                        Vector3D pos = e.GetPosition();
                        c.Altitude = Vector3D.Distance(pos, m_planet.GetClosestSurfacePointGlobal(ref pos));
                    }
                    catch { }
                }
                m_world.Contacts.Add(c);
                if (t.Kind == ContactKind.Planet) m_world.Bodies.Add(c);
            }
            // Beyond sync distance: what the server sent (multiplayer, this mod on the server).
            var remote = RemoteFeed.Remote;
            if (remote.Count > 0)
            {
                m_known.Clear();
                for (int i = 0; i < m_world.Contacts.Count; i++) m_known.Add(m_world.Contacts[i].Id);
                int before = m_world.Contacts.Count;
                int added = remote.AddTo(m_world.Contacts, m_known, now, () => Pooled(m_world.Contacts.Count));
                for (int i = 0; i < added; i++)
                {
                    var c = m_world.Contacts[before + i];
                    if (m_construct.Contains(c.Id)) c.Rel = Relation.Self;
                }
                RemoteFeed.Shown = added;
            }
        }

        /// <summary>The owner's faction tag and colour (cached per owner until the scan changes).
        /// The colour is the faction's HSV offset turned to HSV the way the game does it
        /// (MyColorPickerConstants.HSVOffsetToHSV, read from VRage.Game: +0.8 saturation, +0.55-0.1 value).</summary>
        void Faction(long owner, Contact c)
        {
            IMyFaction f;
            if (!m_factions.TryGetValue(owner, out f))
            {
                try { f = MyAPIGateway.Session.Factions.TryGetPlayerFaction(owner); } catch { f = null; }
                m_factions[owner] = f;
            }
            if (f == null) return;
            c.FactionTag = f.Tag ?? "";
            try
            {
                Vector3 o = f.CustomColor;
                var hsv = new Vector3(o.X, MathHelper.Clamp(o.Y + 0.8f, 0f, 1f), MathHelper.Clamp(o.Z + 0.55f - 0.1f, 0f, 1f));
                Color col = hsv.HSVtoColor();
                c.FactionColor = new Rgba(col.R, col.G, col.B, 255);
            }
            catch { }
        }

        Contact Pooled(int index)
        {
            while (m_pool.Count <= index) m_pool.Add(new Contact());
            return m_pool[index];
        }

        Relation RelationTo(long viewer, long owner)
        {
            Relation r;
            if (m_relations.TryGetValue(owner, out r)) return r;
            r = Scanner.RelationOf(viewer, owner);
            m_relations[owner] = r;
            return r;
        }

        // ---- planet and ground -------------------------------------------

        void FillPlanet(Vector3D near)
        {
            m_world.Planet = new PlanetFacts();
            var planet = MyGamePruningStructure.GetClosestPlanet(near);
            m_planet = planet;
            if (planet == null) return;
            string name = Scanner.PlanetName(planet);
            m_world.Planet = new PlanetFacts
            {
                Valid = true,
                Name = name,
                Center = V(planet.PositionComp.GetPosition()),
                Radius = planet.AverageRadius,
                AtmosphereRadius = planet.HasAtmosphere ? planet.AtmosphereRadius : 0,
                Ground = Family(name)
            };
            if (planet != m_fieldPlanet) { m_fieldPlanet = planet; m_field = null; m_family = Family(name); }
        }

        /// <summary>
        /// Keep a HeightField under the view and fill it a little each frame.
        /// Heights are the planet's real surface (GetClosestSurfacePointGlobal,
        /// as HE uses it). Colours are chosen from the planet's kind and the
        /// sample's height above the planet's mean radius - the material at
        /// each point is not read in this version.
        /// </summary>
        void SampleGround(ViewPlan plan, int samples)
        {
            m_samplesLast = 0;
            if (!plan.OnPlanet || m_fieldPlanet == null) return;
            if (EyePlanner.NeedsNewField(m_field, plan) || m_field.N != samples)
            {
                V3 n = (plan.North - plan.Up * V3.Dot(plan.North, plan.Up)).Normalized();
                V3 e = V3.Cross(n, plan.Up).Normalized();
                m_field = new HeightField(samples, plan.Focus, e, n, plan.Up, EyePlanner.FieldHalf(plan.Distance));
                m_loggedField = false;
            }
            if (m_field.Complete) return;

            long t0 = Stopwatch.GetTimestamp();
            long limit = t0 + (long)(SampleMs * Stopwatch.Frequency / 1000.0);
            var planet = m_fieldPlanet;
            Vector3D center = planet.PositionComp.GetPosition();
            double avg = planet.AverageRadius, span = Math.Max(1, planet.MaximumRadius - avg);
            int i, j;
            int k = 0;
            for (; k < SampleBudget && m_field.NextToSample(out i, out j); k++)
            {
                if ((k & 15) == 15 && Stopwatch.GetTimestamp() > limit) break;   // this cell stays next in line
                V3 p = m_field.CellWorld(i, j);
                Vector3D q = new Vector3D(p.X, p.Y, p.Z);
                Vector3D surface = planet.GetClosestSurfacePointGlobal(ref q);
                V3 s = V(surface);
                float h = (float)V3.Dot(s - m_field.Center, m_field.Up);
                double alt = (Vector3D.Distance(surface, center) - avg) / span;
                m_field.Set(i, j, h, MatFor(m_family, alt));
            }
            m_samplesLast = k;
            m_sampleMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        }

        /// <summary>A planet's colour family from its name.</summary>
        static Mat Family(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            if (n.Contains("earth")) return Mat.Grass;
            if (n.Contains("mars")) return Mat.Rust;
            if (n.Contains("moon") || n.Contains("europa")) return Mat.Moon;
            if (n.Contains("alien")) return Mat.Alien;
            if (n.Contains("titan") || n.Contains("triton")) return Mat.Ice;
            if (n.Contains("pertam")) return Mat.Sand;
            return Mat.Soil;
        }

        /// <summary>Ground class from the family and the height (0 = mean
        /// radius, 1 = the planet's highest point).</summary>
        static Mat MatFor(Mat family, double alt)
        {
            switch (family)
            {
                case Mat.Grass:
                    if (alt < -0.08) return Mat.Sand;
                    if (alt < 0.30) return Mat.Grass;
                    if (alt < 0.55) return Mat.Soil;
                    if (alt < 0.80) return Mat.Rock;
                    return Mat.Snow;
                case Mat.Rust: return alt < 0.5 ? Mat.Rust : Mat.Rock;
                case Mat.Moon: return alt < 0.6 ? Mat.Moon : Mat.Rock;
                case Mat.Alien: return alt < 0.6 ? Mat.Alien : Mat.Rock;
                case Mat.Ice: return alt < 0.5 ? Mat.Ice : Mat.Snow;
                case Mat.Sand: return alt < 0.5 ? Mat.Sand : Mat.Rock;
            }
            return alt < 0.5 ? Mat.Soil : Mat.Rock;
        }

        static V3 Sun()
        {
            try
            {
                Vector3 d = Sandbox.Game.MyVisualScriptLogicProvider.GetSunDirection();
                if (d.LengthSquared() > 0.5f) return new V3(d.X, d.Y, d.Z).Normalized();
            }
            catch (Exception) { }
            return new V3(0, 0, 0);
        }

        // ---- settings and output ----------------------------------------

        void ReadOptions()
        {
            string data = "";
            try
            {
                var tb = m_block as Sandbox.ModAPI.Ingame.IMyTerminalBlock;
                if (tb != null) data = tb.CustomData ?? "";
            }
            catch { }
            if (data == m_lastData) return;
            m_lastData = data;
            m_settings = EyeSettings.Parse(data);
            if (m_sand != null) m_settings.UseTableDefaults();
            if (m_settings.TouchCalibrate) { m_scene.Ui.CalibrationStep = 0; m_calStarted = 0; }
            if (m_settings.Problems.Count > 0)
                Credit.Log("Custom Data problems on one screen: " + string.Join("; ", m_settings.Problems));
        }

        static string BlockName(IMyCubeBlock blk)
        {
            var tb = blk as Sandbox.ModAPI.Ingame.IMyTerminalBlock;
            return tb != null ? (tb.CustomName ?? "?") : "?";
        }

        /// <summary>One core sprite, one MySprite. Colours PREMULTIPLIED by alpha,
        /// as Keen's own scripts do (System Map measured this).</summary>
        MySprite ToSprite(EyeSprite s, Vector2 off)
        {
            var col = new Color(s.Color.R, s.Color.G, s.Color.B);
            if (s.Color.A < 255) col = col * (s.Color.A / 255f);
            var at = off + new Vector2(s.X, s.Y);

            if (s.Shape == SpriteShape.Text)
            {
                var align = s.Align == Align.Center ? TextAlignment.CENTER
                          : s.Align == Align.Right ? TextAlignment.RIGHT : TextAlignment.LEFT;
                var t = MySprite.CreateText(s.Text ?? "", "Monospace", col, s.Scale, align);
                t.Position = at;
                return t;
            }
            string texture = s.Shape == SpriteShape.Circle ? m_circle
                           : s.Shape == SpriteShape.Ring ? m_ring
                           : s.Shape == SpriteShape.Triangle ? m_tri : "SquareSimple";
            return new MySprite(SpriteType.TEXTURE, texture, at, new Vector2(s.W, s.H), col, null,
                                TextAlignment.CENTER, s.Rotation);
        }

        static V3 V(Vector3D v) { return new V3(v.X, v.Y, v.Z); }
        static V3 V(Vector3 v) { return new V3(v.X, v.Y, v.Z); }
    }
}
