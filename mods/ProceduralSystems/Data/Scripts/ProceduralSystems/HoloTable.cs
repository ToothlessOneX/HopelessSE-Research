using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// THE SYSTEM MAP, STANDING IN THE AIR ABOVE A BLOCK.
    ///
    /// Space Engineers has no holographic table. The nearest vanilla thing is the
    /// projector, which draws a blueprint and nothing else, and it cannot be told
    /// to draw something that is not a grid. So this does not adapt a block at
    /// all: it draws the map itself, as transparent billboards in world space,
    /// anchored above whatever block the player pointed at. Any block will do --
    /// a projector because it looks right, a cockpit, a beam block, a slab of
    /// armour in the middle of a bridge.
    ///
    /// TWO WAYS IN, AND THEY ARE NOT THE SAME THING
    ///
    ///   /procsys holo lights a table for ONE PLAYER, for ONE SESSION. Nothing
    ///   is simulated, no entity is created, no message crosses the wire and
    ///   nothing is written to the world file. Relog and it is dark again.
    ///   That is deliberate: a cosmetic toggle has no business writing to
    ///   somebody's save.
    ///
    ///   The Console Block's "Show the system map" tick is the opposite, and
    ///   has to be: the flag lives on the block, so it is saved with the world
    ///   and it is the same for everybody. The tick therefore goes to the
    ///   server and comes back as a broadcast -- see Integration/ConsoleMap and
    ///   MsgKind.ConsoleMap. Still nothing simulated and still no entity: the
    ///   only thing that travels is one bool and one entity id.
    ///
    /// The two are kept in separate sets below so that one player clearing
    /// their own view cannot switch off a console for the whole server.
    ///
    /// Either way the drawing is per client, a player without the mod sees
    /// nothing, and the whole thing is skipped on a dedicated server, which has
    /// no camera to draw for.
    ///
    /// WHY IT DRAWS EVERY FRAME RATHER THAN BUILDING GEOMETRY ONCE
    ///
    /// MyTransparentGeometry billboards are frame-scoped by design: the render
    /// thread consumes them and forgets them. There is nothing to keep and
    /// nothing to clean up, which is also why switching this off is just a
    /// matter of not calling Draw.
    /// </summary>
    public static class HoloTable
    {
        // Both of these are Space Engineers' own transparent materials, confirmed
        // present in Content/Data/TransparentMaterials.sbc rather than assumed. A
        // material name the game does not know renders as nothing, silently --
        // the same failure the water config once shipped.
        private static readonly MyStringId Dot = MyStringId.GetOrCompute("WhiteDot");
        private static readonly MyStringId Line = MyStringId.GetOrCompute("Square");

        // Precomputed unit-circle tables for orbit (48) and belt (32) rings so
        // Draw() never calls Math.Cos/Math.Sin inside its per-frame render loop.
        private static readonly double[] Ring48Cos = BuildTrig(48, true);
        private static readonly double[] Ring48Sin = BuildTrig(48, false);
        private static readonly double[] Ring32Cos = BuildTrig(32, true);
        private static readonly double[] Ring32Sin = BuildTrig(32, false);

        // Cached per-layout system assignments and spans (rebuilt only when layout changes).
        private static SystemLayout _cachedLayout;
        private static int _cachedPlanetCount = -1;
        private static int _cachedBeltCount = -1;
        private static int[] _cachedPlanetSystem;
        private static double[] _cachedSystemSpans;

        private static double[] BuildTrig(int segments, bool isCos)
        {
            var table = new double[segments + 1];
            double step = (Math.PI * 2.0) / segments;
            for (int i = 0; i <= segments; i++)
            {
                double a = i * step;
                table[i] = isCos ? Math.Cos(a) : Math.Sin(a);
            }
            return table;
        }

        private static void EnsureCache(SystemLayout layout)
        {
            int pCount = layout.Planets != null ? layout.Planets.Count : 0;
            int bCount = layout.Belts != null ? layout.Belts.Count : 0;
            if (ReferenceEquals(_cachedLayout, layout) &&
                _cachedPlanetCount == pCount &&
                _cachedBeltCount == bCount)
                return;

            int sysCount = layout.SystemCount;
            var planetSys = new int[pCount];
            var spans = new double[sysCount];

            for (int i = 0; i < pCount; i++)
            {
                var p = layout.Planets[i];
                if (p == null) { planetSys[i] = -1; continue; }
                int sys = SystemOf(layout, p, i);
                planetSys[i] = sys;
                if (sys >= 0 && sys < sysCount)
                {
                    double d = Vector3D.Distance(p.Position.ToVector3D(), layout.CentreOf(sys));
                    if (d > spans[sys]) spans[sys] = d;
                }
            }

            if (layout.Belts != null)
            {
                for (int i = 0; i < bCount; i++)
                {
                    var b = layout.Belts[i];
                    if (b == null || b.IsRing) continue;
                    int sys = sysCount > 1 ? b.SystemIndex : 0;
                    if (sys < 0 || sys >= sysCount) continue;
                    double r = BeltRadius(b);
                    if (r > spans[sys]) spans[sys] = r;
                }
            }

            _cachedLayout = layout;
            _cachedPlanetCount = pCount;
            _cachedBeltCount = bCount;
            _cachedPlanetSystem = planetSys;
            _cachedSystemSpans = spans;
        }

        /// <summary>Blocks the player has switched a table on for, this session only.</summary>
        private static readonly HashSet<long> _tables = new HashSet<long>();

        /// <summary>
        /// Console Blocks whose "Show the system map" tick is on. A SEPARATE set
        /// from _tables on purpose.
        ///
        /// These two look the same on screen and are nothing alike underneath.
        /// A table in _tables is this player's, for this session, and /procsys
        /// holo off is meant to clear it. A console in here belongs to the block
        /// and to everybody on the server, and one player clearing their own
        /// view must not switch it off -- least of all when the only way to get
        /// it back would be for somebody to re-tick the box.
        /// </summary>
        private static readonly HashSet<long> _consoles = new HashSet<long>();

        /// <summary>Metres across, for the whole system as drawn. Kept small enough to stand next to.</summary>
        public static float Diameter = 2.5f;

        /// <summary>Metres above the block's centre that the map floats.</summary>
        public static float Height = 1.25f;

        /// <summary>
        /// The Console Block. Read out of the game's own
        /// CubeBlocks_DecorativePack.sbc: a MyObjectBuilder_ProjectorDefinition
        /// with TypeId Projector, and a screen area the game itself calls a
        /// projection area. It is the block that already means "something is
        /// displayed above me".
        ///
        /// Recognised here by subtype alone, deliberately. The full check, which
        /// also demands the projector interface, lives in Integration/ConsoleMap
        /// with the rest of the terminal code; this file has to stay free of the
        /// terminal API so the offline harness can still compile it.
        /// </summary>
        public const string ConsoleSubtype = "LargeBlockConsole";

        /// <summary>
        /// A 1x1x1 large block is 2.5 m, so 1.25 is exactly its top face and this
        /// clears it. Any other block is whatever somebody chose to build a table
        /// out of and there is nothing to measure.
        /// </summary>
        public const float ConsoleLift = 1.85f;

        private static bool LooksLikeConsole(IMyEntity ent)
        {
            try
            {
                var b = ent as IMyCubeBlock;
                return b != null && b.BlockDefinition.SubtypeName == ConsoleSubtype;
            }
            catch { return false; }
        }

        /// <summary>Draw moons as well as planets. Off on a busy system reads better.</summary>
        public static bool ShowMoons = true;

        /// <summary>Draw the orbit rings. Off leaves just the bodies.</summary>
        public static bool ShowOrbits = true;

        /// <summary>How many the player lit by hand. /procsys holo off reports this.</summary>
        public static int Count { get { return _tables.Count; } }

        /// <summary>Everything being drawn, hand-lit and console alike.</summary>
        public static int DrawnCount
        {
            get
            {
                int n = _tables.Count;
                foreach (long id in _consoles) if (!_tables.Contains(id)) n++;
                return n;
            }
        }

        public static bool IsTable(long entityId)
        {
            return _tables.Contains(entityId) || _consoles.Contains(entityId);
        }

        public static bool Toggle(long entityId)
        {
            if (_tables.Remove(entityId)) return false;
            _tables.Add(entityId);
            return true;
        }

        public static void Clear()
        {
            _tables.Clear();
            _cachedLayout = null;
            _cachedPlanetCount = -1;
            _cachedBeltCount = -1;
            _cachedPlanetSystem = null;
            _cachedSystemSpans = null;
        }

        /// <summary>
        /// Switch one CONSOLE on or off by entity id, without toggling. This is
        /// the console set, not the player's own: ConsoleMap.Apply is the only
        /// caller, and it already knows which state the server said.
        ///
        /// Not a toggle, because a toggle would invert the state on every
        /// reload, and not _tables, because /procsys holo off must not reach it.
        /// </summary>
        public static void Set(long entityId, bool on)
        {
            if (on) _consoles.Add(entityId); else _consoles.Remove(entityId);
        }

        /// <summary>
        /// The block the player is looking at, within reach. Returns null if that is
        /// nothing, or is not a block. Deliberately generous about WHAT block: the
        /// point is to let somebody build a chart table out of whatever suits the room.
        /// </summary>
        public static IMyCubeBlock Aimed(double reach = 12.0)
        {
            try
            {
                var cam = MyAPIGateway.Session != null ? MyAPIGateway.Session.Camera : null;
                if (cam == null) return null;
                Vector3D from = cam.Position, to = from + cam.WorldMatrix.Forward * reach;

                var hits = new List<VRage.Game.ModAPI.IHitInfo>();
                MyAPIGateway.Physics.CastRay(from, to, hits);
                for (int i = 0; i < hits.Count; i++)
                {
                    var grid = hits[i].HitEntity as IMyCubeGrid;
                    if (grid == null) continue;
                    // Step a little INTO the surface before asking which cell was hit:
                    // the hit point sits exactly on the face, and rounding there lands on
                    // the empty cell in front of the block as often as on the block.
                    Vector3 n = hits[i].Normal;
                    Vector3D inward = new Vector3D(n.X, n.Y, n.Z) * 0.05;
                    Vector3I cell = grid.WorldToGridInteger(hits[i].Position - inward);
                    var slim = grid.GetCubeBlock(cell);
                    if (slim != null && slim.FatBlock != null) return slim.FatBlock;
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// Draw every switched-on table that is close enough to see. Call from
        /// Session.Draw. Never throws: a cosmetic overlay must not be able to take
        /// the rest of the mod down with it, so a fault switches the feature off
        /// and says so once rather than repeating every frame.
        /// </summary>
        public static void Draw(SystemLayout layout)
        {
            if ((_tables.Count == 0 && _consoles.Count == 0) || layout == null) return;
            if (MyAPIGateway.Utilities == null || MyAPIGateway.Utilities.IsDedicated) return;

            try
            {
                var cam = MyAPIGateway.Session != null ? MyAPIGateway.Session.Camera : null;
                if (cam == null) return;
                Vector3D eye = cam.Position;

                List<long> gone = null;

                // One pass over both sets, with a block lit both ways drawn once.
                // Allocated per frame and deliberately: a static scratch list is a
                // bug waiting for the day something re-enters Draw, and this is a
                // handful of longs in a method that is already building billboards.
                var ids = new List<long>(_tables);
                foreach (long id in _consoles) if (!_tables.Contains(id)) ids.Add(id);

                for (int k = 0; k < ids.Count; k++)
                {
                    long id = ids[k];
                    IMyEntity ent;
                    if (!MyAPIGateway.Entities.TryGetEntityById(id, out ent) || ent == null || ent.MarkedForClose)
                    {
                        // The block was ground down or the grid unloaded. Forget it
                        // rather than looking it up again every frame forever.
                        if (gone == null) gone = new List<long>();
                        gone.Add(id);
                        continue;
                    }

                    MatrixD m = ent.WorldMatrix;

                    // A Console Block is a known 1x1x1 large block, 2.5 m, so its
                    // top face is 1.25 m above the centre and the projection wants
                    // to clear it. Any other block is whatever the player chose to
                    // build a table out of, and Height alone is the best guess
                    // available. The player's own height setting is added to both.
                    float lift = LooksLikeConsole(ent) ? ConsoleLift + Height : Height;
                    Vector3D origin = m.Translation + m.Up * lift;

                    // Nothing is drawn from far away. Billboards do not cost much each,
                    // but a system can be a hundred of them and there is no reason to
                    // pay for a table nobody is standing at.
                    double d2 = Vector3D.DistanceSquared(eye, origin);
                    if (d2 > 60.0 * 60.0) continue;

                    DrawOne(layout, ref m, origin, eye);
                }
                if (gone != null)
                    foreach (long id in gone) { _tables.Remove(id); _consoles.Remove(id); }
            }
            catch (Exception ex)
            {
                _tables.Clear();
                _consoles.Clear();
                Log.Error("holo table failed and has been switched off for this session: " + ex.Message);
            }
        }

        private static void DrawOne(SystemLayout layout, ref MatrixD m, Vector3D origin, Vector3D eye)
        {
            EnsureCache(layout);

            // WHICH SYSTEM. A layout can hold several, hundreds of kilometres apart,
            // and drawing all of them at this scale would be a smear. The one the
            // player is actually in is the one worth a table.
            int sys = NearestSystem(layout, m.Translation);
            Vector3D centre = layout.CentreOf(sys);

            // The scale is set by the outermost body in that system, so a compact
            // system fills the table rather than sitting as a dot in the middle.
            double span = (_cachedSystemSpans != null && sys >= 0 && sys < _cachedSystemSpans.Length)
                ? _cachedSystemSpans[sys]
                : Span(layout, sys, centre);
            if (span <= 1.0) return;
            double scale = (Diameter * 0.5) / span;

            // A system is a disc, so it is laid flat on the table: the layout's own
            // Y becomes the block's up, squashed, so orbital inclination still reads
            // without the map turning into a ball.
            MatrixD toTable = MatrixD.CreateWorld(origin, m.Forward, m.Up);

            var star = layout.StarOf(sys);
            if (star != null)
            {
                var c = new Color(
                    MathHelper.Clamp(star.ColorR, 0, 255),
                    MathHelper.Clamp(star.ColorG, 0, 255),
                    MathHelper.Clamp(star.ColorB, 0, 255));
                Billboard(origin, c, 0.055f, eye);
            }

            int[] planetSys = _cachedPlanetSystem;
            for (int i = 0; i < layout.Planets.Count; i++)
            {
                var p = layout.Planets[i];
                if (p == null) continue;
                if (p.IsMoon && !ShowMoons) continue;
                int pSys = (planetSys != null && i < planetSys.Length) ? planetSys[i] : SystemOf(layout, p, i);
                if (pSys != sys) continue;

                Vector3D rel = p.Position.ToVector3D() - centre;
                Vector3D at = Project(ref toTable, rel, scale);

                // Body size is compressed hard on purpose. Real radii across a system
                // span three orders of magnitude, and drawn honestly the moons vanish
                // and the star swallows the table. This is a chart, not a scale model,
                // and it says so by being obviously not to scale.
                float r = p.IsMoon ? 0.012f : 0.020f + 0.012f * MathHelper.Clamp(p.Size / 120000f, 0f, 1f);
                Billboard(at, Tint(p), r, eye);

                if (ShowOrbits && !p.IsMoon)
                    Ring(ref toTable, rel.Length() * scale, new Color(70, 110, 160), eye);
            }

            if (ShowOrbits && layout.Belts != null)
            {
                for (int i = 0; i < layout.Belts.Count; i++)
                {
                    var b = layout.Belts[i];
                    if (b == null || b.IsRing) continue;      // a ring belongs to a planet, not the system disc
                    if (layout.SystemCount > 1 && b.SystemIndex != sys) continue;
                    double rad = BeltRadius(b);
                    if (rad <= 0) continue;
                    Ring(ref toTable, rad * scale, new Color(120, 100, 70), eye, 32);
                }
            }
        }

        /// <summary>Layout space to table space: flattened, scaled, and set on the block's plane.</summary>
        private static Vector3D Project(ref MatrixD toTable, Vector3D rel, double scale)
        {
            // Vertical spread is squashed to a fifth so that a system with real
            // inclination still shows it without the disc becoming a cloud.
            Vector3D local = new Vector3D(rel.X * scale, rel.Y * scale * 0.2, rel.Z * scale);
            return Vector3D.Transform(local, toTable);
        }

        private static void Billboard(Vector3D at, Color c, float radius, Vector3D eye)
        {
            Vector3D toEye = at - eye;
            double len = toEye.Length();
            if (len < 0.001) return;
            toEye /= len;
            Vector3D right = Vector3D.CalculatePerpendicularVector(toEye);
            Vector3D up = Vector3D.Cross(toEye, right);
            var v = c.ToVector4();
            MyTransparentGeometry.AddBillboardOriented(Dot, v, at, right, up, radius,
                VRageRender.MyBillboard.BlendTypeEnum.AdditiveTop);
        }

        private static void Ring(ref MatrixD toTable, double radius, Color c, Vector3D eye, int segments = 48)
        {
            if (radius < 0.01) return;
            var v = c.ToVector4();
            double[] cosTable = segments == 48 ? Ring48Cos : (segments == 32 ? Ring32Cos : null);
            double[] sinTable = segments == 48 ? Ring48Sin : (segments == 32 ? Ring32Sin : null);
            Vector3D prev = Vector3D.Zero;
            for (int i = 0; i <= segments; i++)
            {
                double cx, sx;
                if (cosTable != null)
                {
                    cx = cosTable[i];
                    sx = sinTable[i];
                }
                else
                {
                    double a = i * (Math.PI * 2.0) / segments;
                    cx = Math.Cos(a);
                    sx = Math.Sin(a);
                }
                Vector3D local = new Vector3D(cx * radius, 0, sx * radius);
                Vector3D at = Vector3D.Transform(local, toTable);
                if (i > 0)
                {
                    Vector3D dir = at - prev;
                    double len = dir.Length();
                    if (len > 0.0001)
                        MyTransparentGeometry.AddLineBillboard(Line, v, prev, dir / len, (float)len, 0.0022f,
                            VRageRender.MyBillboard.BlendTypeEnum.AdditiveTop);
                }
                prev = at;
            }
        }

        private static Color Tint(PlanetSpec p)
        {
            int packed = p.ColorPacked;
            if (packed == 0) return p.IsMoon ? new Color(170, 175, 185) : new Color(215, 220, 235);
            return new Color((packed >> 16) & 0xFF, (packed >> 8) & 0xFF, packed & 0xFF);
        }

        /// <summary>Which system a body belongs to, tolerating a layout that predates per-system indices.</summary>
        public static int SystemOf(SystemLayout layout, PlanetSpec p, int index)
        {
            if (layout.SystemCount <= 1) return 0;
            int best = 0; double bestD = double.MaxValue;
            Vector3D pos = p.Position.ToVector3D();
            for (int s = 0; s < layout.SystemCount; s++)
            {
                double d = Vector3D.DistanceSquared(pos, layout.CentreOf(s));
                if (d < bestD) { bestD = d; best = s; }
            }
            return best;
        }

        public static int NearestSystem(SystemLayout layout, Vector3D world)
        {
            int best = 0; double bestD = double.MaxValue;
            for (int s = 0; s < layout.SystemCount; s++)
            {
                double d = Vector3D.DistanceSquared(world, layout.CentreOf(s));
                if (d < bestD) { bestD = d; best = s; }
            }
            return best;
        }

        /// <summary>Distance from the system centre to its outermost drawn body.</summary>
        public static double Span(SystemLayout layout, int sys, Vector3D centre)
        {
            double max = 0;
            for (int i = 0; i < layout.Planets.Count; i++)
            {
                var p = layout.Planets[i];
                if (p == null || SystemOf(layout, p, i) != sys) continue;
                double d = Vector3D.Distance(p.Position.ToVector3D(), centre);
                if (d > max) max = d;
            }
            if (layout.Belts != null)
                for (int i = 0; i < layout.Belts.Count; i++)
                {
                    var b = layout.Belts[i];
                    if (b == null || b.IsRing) continue;
                    if (layout.SystemCount > 1 && b.SystemIndex != sys) continue;
                    double r = BeltRadius(b);
                    if (r > max) max = r;
                }
            return max;
        }

        /// <summary>A belt is drawn as one ring at its mid-radius; it has an inner and an outer.</summary>
        private static double BeltRadius(BeltSpec b)
        {
            if (b == null) return 0;
            return (b.InnerRadius + b.OuterRadius) * 0.5;
        }
    }
}
