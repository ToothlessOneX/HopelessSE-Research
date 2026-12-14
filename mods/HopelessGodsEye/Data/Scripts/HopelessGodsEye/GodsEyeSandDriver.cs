// THE SAND TABLE ON A CONSOLE BLOCK (mod; the plugin's SandDriver with the Mod API only).
//
// The Console block is a projector whose definition allows scaling (its
// holo table). On its projection-area screen (surface 0), God's Eye runs as
// Role=table: the core's SandTable decides the blocks, this file
//   1. samples the planet's real surface under the table square into a
//      HeightField (GetClosestSurfacePointGlobal + GetMaterialAt), a little
//      every frame, coarse to fine;
//   2. builds the model about once a second and, when SandTable.ShouldSend
//      says so (never sooner than HoloEvery), turns it into a small-grid
//      blueprint of light armour cubes coloured per block, and gives it to
//      the projector (IMyProjector.SetProjectedGrid: the game syncs it);
//   3. sets the projector's scale so the model is as wide as the table, and
//      MEASURES where the game put the hologram: the projected grid's cell
//      positions, in the console's own frame. From that it corrects the
//      offset (so the model stands on the table top) and the axis mapping
//      (so the model's north is the table screen's top edge), and logs both.
//
// Measured from the game's Console model (MyModelImporter, CockpitScreen_01):
// the table top is at y = -0.388 m in the block's frame, 1.98 m square; the
// screen texture's up is the block's +X (Right), its right is +Z.
//
// Mod API: the blueprint goes through Sandbox.ModAPI.IMyProjector.SetProjectedGrid,
// the offset through the projector's ProjectionOffset + UpdateOffsetAndRotation,
// and the scale through its "Scale" terminal property (0.02 .. 1).
//
// Multiplayer: one player drives a console - the nearest player within 20 m
// (single player and the host always). The others see what the game syncs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRageMath;

namespace HopelessGodsEye
{
    public class SandDriver
    {
        public const double TableTopY = -0.388, TableWidthM = 1.9, LiftM = 0.03;
        public const double SampleMs = 1.5, DriveRangeM = 20, NearM = 60, BuildEverySec = 1.0, AlignEverySec = 1.5;
        public const string ArmorSubtype = "SmallBlockArmorBlock";
        public const float SmallGridM = 0.5f;

        public static int Made, Sends, Aligns, Removals, Failures;

        readonly IMyProjector m_proj;
        readonly IMyCubeBlock m_block;
        HeightField m_field;
        MyPlanet m_fieldPlanet;
        SandModel m_sent, m_built;
        double m_sentAt = -1e9, m_builtAt = -1e9, m_alignAt = -1e9;
        bool m_ours;            // we gave the projector a model and have not removed it
        int m_align;            // alignment passes done for the current model
        Vector3I m_offset;      // the offset we sent
        float m_scale = -1;     // the scale we sent
        // Which blueprint axis carries the table's north and east, and their signs (measured).
        int m_northAxis = 0, m_eastAxis = 2, m_northSign = 1, m_eastSign = 1;
        bool m_mapped;
        // Placement: the model is moved inside the blueprint (the projector offset stays zero).
        readonly int[] m_corr = new int[3];   // measured correction, blueprint cells along X, Y, Z
        int m_rowY;                            // the blueprint row the model's bottom was sent in
        int m_fixes, m_waits;                  // moves since the last "in place"; scale waits this send
        double m_lastErr = -1;                 // the error before the last move, metres
        public const int MaxFixes = 4;
        public const double MaxCorrM = 6;      // a correction past this is wrong: reset and stop
        long m_buildTicks;
        public SandStatus Status;
        string m_lastLog = "";

        SandDriver(IMyProjector proj, IMyCubeBlock block)
        {
            m_proj = proj; m_block = block;
            Status.OnProjector = true;
            Made++;
        }

        /// <summary>A driver for this surface, or null: only a scaling projector's first surface (the Console's projection area).</summary>
        public static SandDriver For(object block, object surface)
        {
            var proj = block as IMyProjector;
            var cb = block as IMyCubeBlock;
            var provider = block as Sandbox.ModAPI.Ingame.IMyTextSurfaceProvider;
            if (proj == null || cb == null || provider == null || provider.SurfaceCount < 1 || !ReferenceEquals(provider.GetSurface(0), surface)) return null;
            bool scaling = false;
            try
            {
                var def = Sandbox.Definitions.MyDefinitionManager.Static.GetCubeBlockDefinition(cb.BlockDefinition) as Sandbox.Definitions.MyProjectorDefinition;
                scaling = def != null && def.AllowScaling;
            }
            catch { }
            if (!scaling) return null;
            return new SandDriver(proj, cb);
        }

        public void Step(EyeWorld w, ViewPlan plan, EyeSettings s, double now)
        {
            Status.OnProjector = true;
            if (!s.Holo || s.Role != ScreenRole.Table) { RemoveIfOurs("hologram off"); Status.Note = s.Holo ? "role is not table" : "holo=off"; return; }
            var blk = m_block as IMyEntity;
            if (blk == null || m_block.Closed) return;
            if (!Near(blk)) { Status.Note = "nobody near"; return; }
            if (!Drives(blk)) { Status.Note = "another player drives it"; return; }
            if (!m_block.IsFunctional) { Status.Note = "console damaged"; return; }
            try
            {
                if (!m_proj.Enabled) { m_proj.Enabled = true; Log("console was off: switched on"); }
                var heading = (Vector3D)blk.WorldMatrix.Right;    // the table screen's top edge (measured from the model)
                Status.Heading = new V3(heading.X, heading.Y, heading.Z);
                double side = SandTable.SideFor(plan, s);
                Sample(plan, s, side, now);
                if (now - m_builtAt >= BuildEverySec)
                {
                    m_builtAt = now;
                    long t0 = Stopwatch.GetTimestamp();
                    var spec = new SandSpec { N = s.HoloCells, SideM = side, Relief = s.HoloRelief, MaxBlocks = s.HoloBlocks, Heading = Status.Heading };
                    m_built = SandTable.Build(w, plan, plan.OnPlanet ? m_field : null, spec);
                    m_buildTicks = Stopwatch.GetTimestamp() - t0;
                }
                bool groundReady = !plan.OnPlanet || (m_field != null && (m_field.Complete || now - m_fieldStarted > 4));
                Status.GroundSamples = m_field != null ? m_field.KnownCount : 0;
                Status.GroundNeeded = m_field != null ? m_field.N * m_field.N : 0;
                if (m_built != null && groundReady && SandTable.ShouldSend(m_sent, m_built, now - m_sentAt, s.HoloEverySec))
                    Send(m_built, s, now);
                Align(s, now);
                Status.Projecting = m_ours;
                Status.Blocks = m_sent != null ? m_sent.Cells.Count : 0;
                Status.N = m_sent != null ? m_sent.N : 0;
                Status.SideM = m_sent != null ? m_sent.SideM : side;
                Status.Relief = m_sent != null ? m_sent.Relief : s.HoloRelief;
                Status.SentAgoSec = m_ours ? now - m_sentAt : -1;
                Status.Sends = m_sends;
                Status.Scale = m_scale;
                if (m_ours) Status.Note = null;
                else if (!groundReady) Status.Note = "reading the ground " + Status.GroundSamples + "/" + Status.GroundNeeded;
            }
            catch (Exception e) { Failures++; Status.Note = "failed: " + e.Message; if (Failures <= 3) Log("failed: " + e); }
        }

        int m_sends;
        double m_fieldStarted;

        // ---- the ground ------------------------------------------------------

        void Sample(ViewPlan plan, EyeSettings s, double side, double now)
        {
            if (!plan.OnPlanet) { m_field = null; return; }
            var focus = new Vector3D(plan.Focus.X, plan.Focus.Y, plan.Focus.Z);
            var planet = MyGamePruningStructure.GetClosestPlanet(focus);
            if (planet == null) { m_field = null; return; }
            V3 e, n, up;
            SandTable.Frame(plan, Status.Heading, out e, out n, out up);
            double half = side / 2 + side / Math.Max(SandTable.MinN, s.HoloCells);
            int samples = SandTable.FieldSamples(s.HoloCells);
            bool renew = m_field == null || planet != m_fieldPlanet || Math.Abs(m_field.Half - half) > half * 0.05
                || (m_field.Center - plan.Focus).Length() > side * 0.1 || V3.Dot(m_field.North, n) < 0.995 || V3.Dot(m_field.Up, up) < 0.995;
            if (renew)
            {
                m_field = new HeightField(samples, plan.Focus, e, n, up, half);
                m_fieldPlanet = planet;
                m_fieldStarted = now;
            }
            if (m_field.Complete) return;
            long t0 = Stopwatch.GetTimestamp(), limit = t0 + (long)(SampleMs * Stopwatch.Frequency / 1000.0);
            int i, j, k = 0;
            for (; m_field.NextToSample(out i, out j); k++)
            {
                if ((k & 15) == 15 && Stopwatch.GetTimestamp() > limit) break;
                V3 p = m_field.CellWorld(i, j);
                var q = new Vector3D(p.X, p.Y, p.Z);
                Vector3D surf = planet.GetClosestSurfacePointGlobal(ref q);
                float h = (float)V3.Dot(new V3(surf.X, surf.Y, surf.Z) - m_field.Center, m_field.Up);
                Mat mat = Mat.Unknown;
                try
                {
                    Vector3D down = Vector3D.Normalize(planet.PositionComp.GetPosition() - surf);
                    var under = surf + down * 0.5;
                    var vm = planet.GetMaterialAt(ref under);
                    if (vm != null) mat = MatOf(vm.Id.SubtypeName, vm.MaterialTypeName);
                }
                catch { }
                m_field.Set(i, j, h, mat);
            }
        }

        /// <summary>A voxel material to a ground class by its names (the game's material types: Rock, Grass, Soil, Sand, Snow, Ice...).</summary>
        public static Mat MatOf(string subtype, string type)
        {
            string s = ((subtype ?? "") + " " + (type ?? "")).ToLowerInvariant();
            if (s.Contains("snow")) return Mat.Snow;
            if (s.Contains("ice")) return Mat.Ice;
            if (s.Contains("sand") || s.Contains("desert")) return Mat.Sand;
            if (s.Contains("grass") || s.Contains("moss") || s.Contains("forest")) return Mat.Grass;
            if (s.Contains("soil") || s.Contains("dirt") || s.Contains("mud")) return Mat.Soil;
            if (s.Contains("alien")) return Mat.Alien;
            if (s.Contains("mars") || s.Contains("rust")) return Mat.Rust;
            if (s.Contains("moon")) return Mat.Moon;
            if (s.Contains("rock") || s.Contains("stone") || s.Contains("ore")) return Mat.Rock;
            return Mat.Soil;
        }

        // ---- sending ---------------------------------------------------------

        void Send(SandModel m, EyeSettings s, double now)
        {
            // The projector's Scale slider allows 0.02 .. 1 (MySpaceProjector.CreateTerminalControls).
            float scale = (float)Math.Max(0.02, Math.Min(1.0, s.HoloScale > 0 ? s.HoloScale : TableWidthM / (m.N * SmallGridM)));
            m_rowY = SandTable.BottomRow(TableTopY, LiftM, scale * SmallGridM) + s.HoloLift + m_corr[1];
            var gb = Blueprint(m);
            m_proj.SetProjectedGrid(gb);
            m_sent = m; m_sentAt = now; m_ours = true; m_align = 0; m_alignAt = now; m_waits = 0;
            m_sends++; Sends++;
            // Offset stays zero (it also clears an old offset kept in the save); only the scale changes.
            if (Math.Abs(scale - m_scale) > 1e-4 || m_sends == 1) { m_scale = scale; SendOffset(Vector3I.Zero); }
            if (m_sends <= 3 || m_sends % 20 == 0)
                Log(string.Format("sent {0} blocks (N {1}, {2:0} m side, relief x{3:0.0}, ground {4}, contacts {5} in {6} blocks), build {7:0.0} ms, scale {8:0.000}, send #{9}",
                    m.Cells.Count, m.N, m.SideM, m.Relief, m.GroundCells, m.Contacts, m.ContactCells, m_buildTicks * 1000.0 / Stopwatch.Frequency, m_scale, m_sends));
        }

        /// <summary>The blueprint as XML in the game's own layout (as a saved blueprint's CubeGrid), read back by
        /// MyAPIGateway.Utilities.SerializeFromXML: the mod never names the VRage vector types (not on the script whitelist).</summary>
        MyObjectBuilder_CubeGrid Blueprint(SandModel m)
        {
            return MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(BlueprintXml(m, m_northAxis, m_northSign, m_eastAxis, m_eastSign, m_rowY - m.MinY, m_corr[0], m_corr[2]));
        }

        public static string BlueprintXml(SandModel m, int northAxis, int northSign, int eastAxis, int eastSign, int addY = 0, int addX = 0, int addZ = 0)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder(m.Cells.Count * 190 + 800);
            sb.Append("<?xml version=\"1.0\"?>\n<MyObjectBuilder_CubeGrid xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">\n");
            sb.Append("<SubtypeName /><EntityId>0</EntityId><PersistentFlags>InScene</PersistentFlags>");
            sb.Append("<PositionAndOrientation><Position x=\"0\" y=\"0\" z=\"0\" /><Forward x=\"0\" y=\"0\" z=\"-1\" /><Up x=\"0\" y=\"1\" z=\"0\" /><Orientation><X>0</X><Y>0</Y><Z>0</Z><W>1</W></Orientation></PositionAndOrientation>");
            sb.Append("<GridSizeEnum>Small</GridSizeEnum><CubeBlocks>\n");
            var v = new int[3];
            foreach (var c in m.Cells)
            {
                v[0] = v[1] = v[2] = 0;
                v[northAxis] = c.Z * northSign;
                v[eastAxis] = c.X * eastSign;
                v[1] = c.Y + addY;
                v[0] += addX; v[2] += addZ;
                var hsv = new Color(c.Color.R, c.Color.G, c.Color.B).ColorToHSV();
                var off = MyColorPickerConstants.HSVToHSVOffset(hsv);
                sb.Append("<MyObjectBuilder_CubeBlock xsi:type=\"MyObjectBuilder_CubeBlock\"><SubtypeName>").Append(ArmorSubtype).Append("</SubtypeName><Min x=\"")
                  .Append(v[0]).Append("\" y=\"").Append(v[1]).Append("\" z=\"").Append(v[2]).Append("\" /><ColorMaskHSV x=\"")
                  .Append(off.X.ToString("R", ci)).Append("\" y=\"").Append(off.Y.ToString("R", ci)).Append("\" z=\"").Append(off.Z.ToString("R", ci)).Append("\" /></MyObjectBuilder_CubeBlock>\n");
            }
            sb.Append("</CubeBlocks><DisplayName>God's Eye sand table</DisplayName><IsStatic>true</IsStatic></MyObjectBuilder_CubeGrid>\n");
            return sb.ToString();
        }

        void SendOffset(Vector3I offset)
        {
            m_offset = offset;
            var ing = (Sandbox.ModAPI.Ingame.IMyProjector)m_proj;
            if (m_scale > 0) Sandbox.ModAPI.Interfaces.TerminalPropertyExtensions.SetValueFloat((Sandbox.ModAPI.Ingame.IMyTerminalBlock)m_proj, "Scale", m_scale);
            ing.ProjectionOffset = offset;
            ing.ProjectionRotation = Vector3I.Zero;
            ing.UpdateOffsetAndRotation();
        }

        // ---- measure and correct ---------------------------------------------

        /// <summary>After each send: where is the hologram, in the console's frame? Correct the axis mapping
        /// first (resend), then the offset, until cell (0, MinY, 0) stands at the table's centre, on the top.</summary>
        void Align(EyeSettings s, double now)
        {
            if (!m_ours || m_sent == null || m_align >= 3 || now - m_alignAt < AlignEverySec) return;
            m_alignAt = now;
            var pg = m_proj.ProjectedGrid;
            if (pg == null) { if (now - m_sentAt > 8 && m_align == 0) { Log("no projected grid 8 s after the send (is the console on and powered?)"); m_align = 3; } return; }
            var blk = (IMyEntity)m_block;
            MatrixD inv = MatrixD.Invert(blk.WorldMatrix);
            // The model's cell (0, MinY, 0) in the blueprint.
            var p0 = new Vector3I(m_corr[0], m_rowY, m_corr[2]);
            Vector3D o = Vector3D.Transform(pg.GridIntegerToWorld(p0), inv);
            Vector3D ax = Vector3D.Transform(pg.GridIntegerToWorld(p0 + new Vector3I(1, 0, 0)), inv) - o;
            Vector3D ay = Vector3D.Transform(pg.GridIntegerToWorld(p0 + new Vector3I(0, 1, 0)), inv) - o;
            Vector3D az = Vector3D.Transform(pg.GridIntegerToWorld(p0 + new Vector3I(0, 0, 1)), inv) - o;
            double cs = ax.Length(), wantCs = m_scale * SmallGridM;
            string line = string.Format("placement: model bottom cell at {0:0.000} {1:0.000} {2:0.000} m in the console frame (want 0 {3:0.000} 0); blueprint +X -> {4}, +Y -> {5}, +Z -> {6}; cell {7:0.0000} m (want {8:0.0000}); row {9}, correction {10} {11} {12}",
                o.X, o.Y, o.Z, TableTopY + LiftM + cs / 2, Dir(ax), Dir(ay), Dir(az), cs, wantCs, m_rowY, m_corr[0], m_corr[1], m_corr[2]);
            // The projector takes a new scale a moment after the model: measure only once it has.
            if (!SandTable.ScaleSettled(cs, wantCs))
            {
                m_waits++;
                if (m_waits == 1) Log(line + " -> scale not taken yet, waiting");
                if (m_waits < 8) return;
                Log(line + " -> scale never matched; measuring anyway");
            }
            m_align++; Aligns++;
            // Axis mapping: the table's north is the console's +X, east is +Z, up is +Y.
            if (!m_mapped)
            {
                m_mapped = true;
                int nAxis, nSign, eAxis, eSign;
                if (Mapping(ax, ay, az, new Vector3D(1, 0, 0), out nAxis, out nSign) && Mapping(ax, ay, az, new Vector3D(0, 0, 1), out eAxis, out eSign) && nAxis != 1 && eAxis != 1 && nAxis != eAxis)
                {
                    if (nAxis != m_northAxis || nSign != m_northSign || eAxis != m_eastAxis || eSign != m_eastSign)
                    {
                        m_northAxis = nAxis; m_northSign = nSign; m_eastAxis = eAxis; m_eastSign = eSign;
                        Log(line + " -> north now on blueprint axis " + "XYZ"[nAxis] + (nSign < 0 ? "-" : "+") + ", east on " + "XYZ"[eAxis] + (eSign < 0 ? "-" : "+") + "; sending again");
                        Send(m_sent, s, now);
                        return;
                    }
                }
                else Log(line + " -> the blueprint's axes do not lie along the console's (projection rotation?); mapping kept");
            }
            if (cs < 1e-6) { Log(line + " -> zero cell size, stop"); m_align = 3; return; }
            double err;
            int[] step = SandTable.Fix(new V3(o.X, o.Y, o.Z), new V3(ax.X, ax.Y, ax.Z), new V3(ay.X, ay.Y, ay.Z), new V3(az.X, az.Y, az.Z),
                                       new V3(0, TableTopY + LiftM + cs / 2, 0), out err);
            if (step[0] == 0 && step[1] == 0 && step[2] == 0)
            {
                if (line != m_lastLog) Log(line + string.Format(" -> in place ({0:0.000} m off)", err));
                m_lastLog = line; m_align = 3; m_fixes = 0; m_lastErr = -1;
                return;
            }
            // Guards: a move must make the error smaller; never more than MaxFixes moves; never past MaxCorrM.
            if (m_lastErr >= 0 && err > m_lastErr * 0.95)
            {
                Log(line + string.Format(" -> the last move did not help ({0:0.000} m before, {1:0.000} m now): correction cleared, placement stopped", m_lastErr, err));
                m_corr[0] = m_corr[1] = m_corr[2] = 0; m_align = 3; m_fixes = MaxFixes; m_lastErr = -1; Failures++;
                return;
            }
            if (m_fixes >= MaxFixes) { if (line != m_lastLog) Log(line + " -> not in place after " + MaxFixes + " moves: holding"); m_lastLog = line; m_align = 3; return; }
            int lim = (int)Math.Ceiling(MaxCorrM / cs);
            int nx = m_corr[0] + step[0], ny = m_corr[1] + step[1], nz = m_corr[2] + step[2];
            if (Math.Abs(nx) > lim || Math.Abs(ny) > lim || Math.Abs(nz) > lim)
            {
                Log(line + " -> correction would pass " + MaxCorrM + " m: cleared, placement stopped");
                m_corr[0] = m_corr[1] = m_corr[2] = 0; m_align = 3; m_fixes = MaxFixes; Failures++;
                return;
            }
            m_corr[0] = nx; m_corr[1] = ny; m_corr[2] = nz;
            m_fixes++; m_lastErr = err;
            Log(line + string.Format(" -> {0:0.000} m off: move the model {1} {2} {3} cells in the blueprint, send again (move {4})", err, step[0], step[1], step[2], m_fixes));
            Send(m_sent, s, now);
        }

        static string Dir(Vector3D v)
        {
            if (v.LengthSquared() < 1e-12) return "0";
            v.Normalize();
            double x = Math.Abs(v.X), y = Math.Abs(v.Y), z = Math.Abs(v.Z);
            if (x >= y && x >= z) return (v.X < 0 ? "-" : "+") + "X" + (x < 0.99 ? "~" : "");
            if (y >= z) return (v.Y < 0 ? "-" : "+") + "Y" + (y < 0.99 ? "~" : "");
            return (v.Z < 0 ? "-" : "+") + "Z" + (z < 0.99 ? "~" : "");
        }

        /// <summary>Which blueprint axis (0 X, 1 Y, 2 Z) lies along a console direction, and its sign.</summary>
        static bool Mapping(Vector3D ax, Vector3D ay, Vector3D az, Vector3D want, out int axis, out int sign)
        {
            var dirs = new[] { ax, ay, az };
            axis = -1; sign = 1; double best = 0.9;
            for (int k = 0; k < 3; k++)
            {
                if (dirs[k].LengthSquared() < 1e-12) continue;
                double c = Vector3D.Dot(Vector3D.Normalize(dirs[k]), want);
                if (Math.Abs(c) > best) { best = Math.Abs(c); axis = k; sign = c < 0 ? -1 : 1; }
            }
            return axis >= 0;
        }

        // ---- who drives, when -------------------------------------------------

        static bool Near(IMyEntity blk)
        {
            try { return Vector3D.DistanceSquared(MyAPIGateway.Session.Camera.Position, blk.GetPosition()) < NearM * NearM; } catch { return false; }
        }

        static readonly List<IMyPlayer> s_players = new List<IMyPlayer>();

        /// <summary>Single player and the host drive; a client drives when its player is the nearest within DriveRangeM.</summary>
        static bool Drives(IMyEntity blk)
        {
            var mp = MyAPIGateway.Multiplayer;
            if (mp == null || !mp.MultiplayerActive || mp.IsServer) return true;
            var me = MyAPIGateway.Session.Player;
            if (me == null || me.Character == null) return false;
            Vector3D at = blk.GetPosition();
            double mine = Vector3D.Distance(me.Character.GetPosition(), at);
            if (mine > DriveRangeM) return false;
            s_players.Clear();
            MyAPIGateway.Players.GetPlayers(s_players);
            foreach (var p in s_players)
            {
                if (p == null || p.Character == null || p.IdentityId == me.IdentityId) continue;
                double d = Vector3D.Distance(p.Character.GetPosition(), at);
                if (d < mine || (Math.Abs(d - mine) < 1e-3 && p.IdentityId < me.IdentityId)) return false;
            }
            return true;
        }

        void RemoveIfOurs(string why)
        {
            if (!m_ours) return;
            try { m_proj.SetProjectedGrid(null); Removals++; Log("hologram removed: " + why); } catch (Exception e) { Log("could not remove the hologram: " + e.Message); }
            m_ours = false; m_sent = null;
        }

        public void Dispose() { RemoveIfOurs("screen closed"); }

        public string Describe()
        {
            return string.Format("sand table: projecting {0}, {1} blocks N {2} side {3:0} m relief {4:0.0}, sends {5}, last {6:0} s ago, scale {7:0.000}, offset {8}, north axis {9}{10} east axis {11}{12}, aligned {13}x, ground {14}/{15}, note '{16}'",
                m_ours, Status.Blocks, Status.N, Status.SideM, Status.Relief, m_sends, Status.SentAgoSec, m_scale, m_offset,
                "XYZ"[m_northAxis], m_northSign < 0 ? "-" : "+", "XYZ"[m_eastAxis], m_eastSign < 0 ? "-" : "+", m_align, Status.GroundSamples, Status.GroundNeeded, Status.Note ?? "");
        }

        void Log(string msg)
        {
            string name = "?";
            try { name = ((Sandbox.ModAPI.Ingame.IMyTerminalBlock)m_block).CustomName; } catch { }
            Credit.Log("sand table on '" + name + "': " + msg);
        }
    }
}
