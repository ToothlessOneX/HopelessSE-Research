// GodsEyeSandTable - the world around the target as a model made of blocks. PURE.
//
// For the Console block (a projector with a holo table): the game can float a
// grid of blocks above the table as a real 3D hologram. This file decides
// which blocks: a square of the world, SideM metres across and N cells a side,
// centred on the camera's focus, level with gravity, its "north" along the
// table's forward edge.
//
//   ground    one column per cell, its top at the real ground height (the
//             adapter samples the planet into a HeightField in this frame),
//             filled down to its lowest neighbour so the surface is closed;
//             the outer ring is filled to the lowest point, a skirt.
//   contacts  ships and stations from their real block cells (GridShape),
//             moved into the table frame; anything smaller than a cell is one
//             marker block; airborne ships get a dotted stem to the ground;
//             asteroids are balls. Colours by relation; the target is white.
//   space     no ground: a frame round the edge at the lowest contact's level.
//
// Height cells are CellM / Relief metres tall, so Relief 2 doubles the hills;
// but the ground is never more than MaxHeightFrac of the side tall: steep
// ground gets less relief (Relief in the model is the one used).
// When the model has more blocks than MaxBlocks, N shrinks (coarser) and it is
// built again. The adapter turns the cells into a MyObjectBuilder_CubeGrid.

using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public enum SandKind : byte { Ground = 0, Skirt = 1, Ship = 2, Station = 3, Person = 4, Asteroid = 5, Stem = 6, Frame = 7, Target = 8 }

    public struct SandCell
    {
        public short X, Y, Z;      // X east, Y up, Z north (cells, centred on the focus)
        public SandKind Kind;
        public Rgba Color;
    }

    /// <summary>What the adapter reports about the hologram, for the table screen.</summary>
    public struct SandStatus
    {
        /// <summary>The screen is on a projector that can scale (a Console block).</summary>
        public bool OnProjector;
        public bool Projecting;
        public int Blocks, N, Sends, GroundSamples, GroundNeeded;
        public double SideM, SentAgoSec, Scale;
        /// <summary>Why there is no hologram, or the last thing that happened (lower case).</summary>
        public string Note;
        /// <summary>The relief the model used (it is lowered for steep ground).</summary>
        public double Relief;
        /// <summary>The table's forward edge in the world (the projector's forward): the hologram's and the map's north.</summary>
        public V3 Heading;
    }

    public class SandSpec
    {
        public int N = SandTable.DefaultN;
        public double SideM = 1000;
        public double Relief = SandTable.DefaultRelief;
        public int MaxBlocks = SandTable.DefaultMaxBlocks;
        /// <summary>The table's forward edge in the world (the adapter: the projector's forward). Zero: the plan's north.</summary>
        public V3 Heading;
    }

    public class SandModel
    {
        public readonly List<SandCell> Cells = new List<SandCell>();
        public int N;
        public double SideM, CellM, CellV;
        public V3 Center, East, North, Up;
        public int MinY, MaxY;
        /// <summary>The relief used (lower than asked when the ground is steep).</summary>
        public double Relief;
        public int GroundCells, ContactCells, Contacts, Coarsened;
        public bool HasGround;
        public long TargetId;
        public ulong Signature;
    }

    public static class SandTable
    {
        public const int DefaultN = 48, DefaultMaxBlocks = 8000, MinN = 12;
        public const double DefaultRelief = 2;
        public const double MinSideM = 40, MaxSideM = 40000;
        /// <summary>The ground's height span is at most this part of the table's width.</summary>
        public const double MaxHeightFrac = 0.4;

        /// <summary>The table's side in metres: HoloSize when given, else 1.5x the camera distance (the zoom buttons work).</summary>
        public static double SideFor(ViewPlan plan, EyeSettings s)
        {
            double side = s.HoloSizeM > 0 ? s.HoloSizeM : plan.Distance * 1.5;
            if (double.IsNaN(side) || side <= 0) side = 1000;
            return Math.Max(MinSideM, Math.Min(MaxSideM, side));
        }

        /// <summary>The table frame: up from the plan, north along the heading laid flat (east = north x up, as HeightField uses).</summary>
        public static void Frame(ViewPlan plan, V3 heading, out V3 east, out V3 north, out V3 up)
        {
            up = plan.Up.LengthSq() > 0.5 ? plan.Up.Normalized() : new V3(0, 1, 0);
            V3 h = heading.LengthSq() > 1e-6 ? heading : plan.North;
            north = (h - up * V3.Dot(h, up));
            if (north.LengthSq() < 1e-9)
            {
                // Heading straight up or down: any flat direction.
                V3 a = Math.Abs(up.X) < 0.9 ? new V3(1, 0, 0) : new V3(0, 0, 1);
                north = a - up * V3.Dot(a, up);
            }
            north = north.Normalized();
            east = V3.Cross(north, up).Normalized();
        }

        /// <summary>Samples a HeightField needs for this table (one per cell corner, rounded the way HeightField rounds).</summary>
        public static int FieldSamples(int n) { return n + 1; }

        public static SandModel Build(EyeWorld w, ViewPlan plan, HeightField field, SandSpec spec)
        {
            int n = Math.Max(MinN, spec.N);
            SandModel m = null;
            for (int tries = 0; tries < 6; tries++)
            {
                m = BuildOnce(w, plan, field, spec, n);
                m.Coarsened = tries;
                if (m.Cells.Count <= spec.MaxBlocks || n <= MinN) break;
                // Blocks grow about as n^2: shrink to fit, at least 15% a step.
                int next = (int)(n * Math.Min(0.85, Math.Sqrt((double)spec.MaxBlocks / m.Cells.Count)));
                n = Math.Max(MinN, next);
            }
            m.Signature = Sign(m);
            return m;
        }

        static SandModel BuildOnce(EyeWorld w, ViewPlan plan, HeightField field, SandSpec spec, int n)
        {
            var m = new SandModel();
            m.N = n;
            m.SideM = spec.SideM;
            m.CellM = spec.SideM / n;
            double relief = spec.Relief > 0.1 ? spec.Relief : 1;
            m.CellV = m.CellM / relief;
            m.Center = plan.Focus;
            V3 e, no, up;
            Frame(plan, spec.Heading, out e, out no, out up);
            m.East = e; m.North = no; m.Up = up;
            m.TargetId = plan.Target != null ? plan.Target.Id : 0;
            var taken = new HashSet<long>();
            int half = n / 2;
            int lowest = int.MaxValue;

            // ---- ground ----
            m.Relief = m.CellM / m.CellV;
            if (field != null && field.KnownCount > 0 && plan.OnPlanet)
            {
                m.HasGround = true;
                var top = new int[n * n];
                var mat = new Mat[n * n];
                var hm = new double[n * n];
                double hMin = double.MaxValue, hMax = double.MinValue;
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        // Cell centre in the table plane, then in the field's own plane.
                        double x = (i - half + 0.5) * m.CellM, y = (j - half + 0.5) * m.CellM;
                        V3 p = m.Center + e * x + no * y;
                        V3 q = p - field.Center;
                        double fx = V3.Dot(q, field.East), fy = V3.Dot(q, field.North);
                        double h = field.Height(fx, fy) + V3.Dot(field.Center - m.Center, up);
                        hm[j * n + i] = h;
                        mat[j * n + i] = field.MatAt(fx, fy);
                        if (h < hMin) hMin = h;
                        if (h > hMax) hMax = h;
                    }
                // Steep ground: taller height cells, so the span fits MaxHeightFrac of the side.
                double fitV = (hMax - hMin) / Math.Max(1, n * MaxHeightFrac);
                if (fitV > m.CellV) { m.CellV = fitV; m.Relief = m.CellM / m.CellV; }
                for (int k = 0; k < n * n; k++)
                {
                    int t = (int)Math.Floor(hm[k] / m.CellV);
                    top[k] = t;
                    if (t < lowest) lowest = t;
                }
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        int t = top[j * n + i];
                        bool edge = i == 0 || j == 0 || i == n - 1 || j == n - 1;
                        int low = t;
                        if (edge) low = lowest;
                        else
                        {
                            low = Math.Min(low, top[j * n + i - 1] + 1);
                            low = Math.Min(low, top[j * n + i + 1] + 1);
                            low = Math.Min(low, top[(j - 1) * n + i] + 1);
                            low = Math.Min(low, top[(j + 1) * n + i] + 1);
                        }
                        Rgba g = EyeStyle.Ground(mat[j * n + i]);
                        for (int k = t; k >= low; k--)
                        {
                            // The surface block in the ground's colour, the fill below it darker.
                            Rgba c = k == t ? g : g.Scaled(0.62);
                            Add(m, taken, i - half, k, j - half, edge && k < t ? SandKind.Skirt : SandKind.Ground, c);
                            m.GroundCells++;
                        }
                    }
            }

            // ---- contacts ----
            int lowContact = int.MaxValue;
            for (int ci = 0; ci < w.Contacts.Count; ci++)
            {
                var c = w.Contacts[ci];
                if (c.Kind == ContactKind.Planet) continue;
                V3 d = c.Position - m.Center;
                double cx = V3.Dot(d, e), cy = V3.Dot(d, no), cz = V3.Dot(d, up);
                double reach = c.Radius + m.CellM;
                if (Math.Abs(cx) > spec.SideM / 2 + reach || Math.Abs(cy) > spec.SideM / 2 + reach) continue;
                if (cz < -spec.SideM / 2 - reach || cz > spec.SideM + reach) continue;
                bool target = plan.Target != null && c.Id == plan.Target.Id;
                Rgba col = target ? new Rgba(255, 255, 255) : EyeHud.RelColor(c.Rel);
                SandKind kind = target ? SandKind.Target : c.Kind == ContactKind.Station ? SandKind.Station : c.Kind == ContactKind.Character ? SandKind.Person : c.Kind == ContactKind.Asteroid ? SandKind.Asteroid : SandKind.Ship;
                int added = 0;
                if (c.Kind == ContactKind.Asteroid)
                {
                    double r = Math.Max(m.CellM * 0.5, c.Radius);
                    int rc = (int)Math.Ceiling(r / m.CellM);
                    for (int a = -rc; a <= rc; a++)
                        for (int b = -rc; b <= rc; b++)
                            for (int k = -rc; k <= rc; k++)
                            {
                                double ax = a * m.CellM, by = b * m.CellM, kz = k * m.CellM;
                                double dd = Math.Sqrt(ax * ax + by * by + kz * kz);
                                if (dd > r || dd < r - m.CellM * 1.2) continue;     // a shell, not a solid ball
                                if (AddWorld(m, taken, c.Position + e * ax + no * by + up * kz, SandKind.Asteroid, new Rgba(140, 132, 120), spec)) added++;
                            }
                }
                else if (c.Shape != null && c.Shape.Cells.Count > 0 && c.Radius * 2 >= m.CellM)
                {
                    var sh = c.Shape;
                    V3 R = c.Right, U = c.Up, B = -c.Forward;
                    bool axes = R.LengthSq() > 0.5 && U.LengthSq() > 0.5 && B.LengthSq() > 0.5;
                    for (int k = 0; k < sh.Cells.Count; k++)
                    {
                        var sc = sh.Cells[k];
                        V3 p = axes ? c.ShapeOrigin + R * (sc.X * sh.CellM) + U * (sc.Y * sh.CellM) + B * (sc.Z * sh.CellM) : c.Position;
                        if (AddWorld(m, taken, p, kind, col, spec)) added++;
                    }
                }
                else if (AddWorld(m, taken, c.Position, kind, col, spec)) added++;
                if (added > 0) { m.Contacts++; m.ContactCells += added; }

                // Airborne over ground: a dotted stem down to the surface (a cell every other one).
                if (m.HasGround && added > 0 && c.Kind != ContactKind.Asteroid && c.Kind != ContactKind.Character)
                {
                    int sx = Cell(cx, m.CellM), sz = Cell(cy, m.CellM), sy = (int)Math.Floor(cz / m.CellV);
                    int ground = GroundTop(m, sx, sz);
                    if (ground != int.MinValue && sy - ground > 3)
                        for (int k = sy - 2; k > ground; k -= 2) Add(m, taken, sx, k, sz, SandKind.Stem, col.Scaled(0.55));
                }
                if (added > 0) lowContact = Math.Min(lowContact, (int)Math.Floor(cz / m.CellV));
            }

            // ---- space: a frame at the lowest contact's level ----
            if (!m.HasGround)
            {
                int fy = lowContact == int.MaxValue ? 0 : lowContact - 1;
                var fc = new Rgba(70, 150, 170);
                for (int a = 0; a < n; a += 2)
                {
                    Add(m, taken, a - half, fy, -half, SandKind.Frame, fc);
                    Add(m, taken, a - half, fy, n - 1 - half, SandKind.Frame, fc);
                    Add(m, taken, -half, fy, a - half, SandKind.Frame, fc);
                    Add(m, taken, n - 1 - half, fy, a - half, SandKind.Frame, fc);
                }
            }

            m.MinY = int.MaxValue; m.MaxY = int.MinValue;
            foreach (var cell in m.Cells) { if (cell.Y < m.MinY) m.MinY = cell.Y; if (cell.Y > m.MaxY) m.MaxY = cell.Y; }
            if (m.Cells.Count == 0) { m.MinY = 0; m.MaxY = 0; }
            return m;
        }

        static int Cell(double metres, double cellM) { return (int)Math.Floor(metres / cellM + 0.5); }

        /// <summary>A world point into the table, if it is inside the square and within a table's height of the focus.</summary>
        static bool AddWorld(SandModel m, HashSet<long> taken, V3 p, SandKind kind, Rgba col, SandSpec spec)
        {
            V3 d = p - m.Center;
            double x = V3.Dot(d, m.East), y = V3.Dot(d, m.North), z = V3.Dot(d, m.Up);
            int half = m.N / 2;
            int i = Cell(x, m.CellM), j = Cell(y, m.CellM);
            if (i < -half || i > m.N - 1 - half || j < -half || j > m.N - 1 - half) return false;
            int k = (int)Math.Floor(z / m.CellV);
            int top = (int)(spec.SideM / m.CellV);
            if (k < -top || k > top) return false;
            return Add(m, taken, i, k, j, kind, col);
        }

        /// <summary>The highest ground cell in a column, or int.MinValue.</summary>
        static int GroundTop(SandModel m, int x, int z)
        {
            int best = int.MinValue;
            for (int k = 0; k < m.Cells.Count; k++)
            {
                var c = m.Cells[k];
                if (c.Kind != SandKind.Ground || c.X != x || c.Z != z) continue;
                if (c.Y > best) best = c.Y;
            }
            return best;
        }

        static long Key(int x, int y, int z) { return ((long)(x & 0xFFFFF) << 40) | ((long)(y & 0xFFFFF) << 20) | (long)(z & 0xFFFFF); }

        /// <summary>One block per cell: the first thing in a cell keeps it (ground first, then contacts in list order).</summary>
        static bool Add(SandModel m, HashSet<long> taken, int x, int y, int z, SandKind kind, Rgba c)
        {
            if (x < short.MinValue || x > short.MaxValue || y < short.MinValue || y > short.MaxValue || z < short.MinValue || z > short.MaxValue) return false;
            long key = Key(x, y, z);
            if (!taken.Add(key))
            {
                // A contact block wins over ground in the same cell (a landed ship stays visible).
                if (kind == SandKind.Ground || kind == SandKind.Skirt || kind == SandKind.Stem || kind == SandKind.Frame) return false;
                for (int k = 0; k < m.Cells.Count; k++)
                {
                    var o = m.Cells[k];
                    if (o.X == x && o.Y == y && o.Z == z && (o.Kind == SandKind.Ground || o.Kind == SandKind.Skirt || o.Kind == SandKind.Stem || o.Kind == SandKind.Frame))
                    { o.Kind = kind; o.Color = c; m.Cells[k] = o; return true; }
                }
                return false;
            }
            m.Cells.Add(new SandCell { X = (short)x, Y = (short)y, Z = (short)z, Kind = kind, Color = c });
            return true;
        }

        /// <summary>Order-free fingerprint of the cells (FNV over each cell, summed): the same model gives the same number.</summary>
        public static ulong Sign(SandModel m)
        {
            ulong sum = 0;
            foreach (var c in m.Cells)
            {
                ulong h = 1469598103934665603UL;
                h = (h ^ (ushort)c.X) * 1099511628211UL;
                h = (h ^ (ushort)c.Y) * 1099511628211UL;
                h = (h ^ (ushort)c.Z) * 1099511628211UL;
                h = (h ^ (byte)c.Kind) * 1099511628211UL;
                h = (h ^ ((uint)c.Color.R << 16 | (uint)c.Color.G << 8 | c.Color.B)) * 1099511628211UL;
                sum += h;
            }
            return sum ^ (ulong)m.N;
        }

        /// <summary>Cells in one model and not the other (both ways): how much a resend would change.</summary>
        public static int Difference(SandModel a, SandModel b)
        {
            int g, c;
            Difference(a, b, out g, out c);
            return g == int.MaxValue ? int.MaxValue : g + c;
        }

        static bool IsGround(SandKind k) { return k == SandKind.Ground || k == SandKind.Skirt || k == SandKind.Frame; }

        /// <summary>The difference split into ground (ground, skirt, frame) and contacts (ships, people, stems, asteroids).</summary>
        public static void Difference(SandModel a, SandModel b, out int ground, out int contacts)
        {
            ground = contacts = 0;
            if (a == null || b == null) { ground = int.MaxValue; return; }
            if (a.N != b.N) { ground = Math.Max(a.Cells.Count, b.Cells.Count); return; }
            var sa = new Dictionary<long, SandKind>();
            foreach (var c in a.Cells) sa[Key(c.X, c.Y, c.Z) ^ ((long)c.Kind << 60)] = c.Kind;
            var sb = new HashSet<long>();
            foreach (var c in b.Cells)
            {
                long k = Key(c.X, c.Y, c.Z) ^ ((long)c.Kind << 60);
                sb.Add(k);
                if (!sa.ContainsKey(k)) { if (IsGround(c.Kind)) ground++; else contacts++; }
            }
            foreach (var kv in sa) if (!sb.Contains(kv.Key)) { if (IsGround(kv.Value)) ground++; else contacts++; }
        }

        /// <summary>Should the hologram be sent again? Not before HoloEvery seconds; then when the target
        /// changed, the size changed, any contact block moved, or more than 1% of the ground (at least 4 cells) differs.</summary>
        // ---- placement on the table (measured in game 2026-11-01) ----------------
        //
        // The game puts the projected grid's cell (0,0,0) at the console block's
        // centre, and the projector's offset did NOT move the grid along the grid's
        // own axes (Y offset +14 moved it 14 cells DOWN). So the driver keeps the
        // offset at zero and moves the model inside the blueprint instead, along
        // the grid axes it measures. No sign is assumed anywhere.

        /// <summary>The blueprint row the model's bottom goes in: its centre half a cell above top + lift (cell k's centre is k cells from the block centre).</summary>
        public static int BottomRow(double topY, double liftM, double cellM)
        {
            if (!(cellM > 0)) return 0;
            return (int)Math.Round((topY + liftM) / cellM + 0.5);
        }

        /// <summary>
        /// The blueprint cells to move so the measured point 'at' lands on 'want'.
        /// ax, ay, az: one blueprint cell along each blueprint axis, measured in the
        /// same frame. Each step is the error projected on that axis, in cells.
        /// </summary>
        public static int[] Fix(V3 at, V3 ax, V3 ay, V3 az, V3 want, out double errM)
        {
            V3 d = want - at;
            errM = d.Length();
            var r = new int[3];
            V3[] axes = { ax, ay, az };
            for (int k = 0; k < 3; k++)
            {
                double l2 = V3.Dot(axes[k], axes[k]);
                r[k] = l2 > 1e-12 ? (int)Math.Round(V3.Dot(d, axes[k]) / l2) : 0;
            }
            return r;
        }

        /// <summary>Has the projector taken the new scale? Measured cell within 3% of the wanted one.</summary>
        public static bool ScaleSettled(double measuredCellM, double wantCellM)
        {
            return wantCellM > 0 && Math.Abs(measuredCellM - wantCellM) <= wantCellM * 0.03;
        }

        public static bool ShouldSend(SandModel sent, SandModel now, double sinceSent, double everySec)
        {
            if (now == null) return false;
            if (sent == null) return true;
            if (sinceSent < everySec) return false;
            if (sent.Signature == now.Signature) return false;
            if (sent.TargetId != now.TargetId || sent.N != now.N || Math.Abs(sent.SideM - now.SideM) > sent.SideM * 0.05) return true;
            int g, c;
            Difference(sent, now, out g, out c);
            return c > 0 || g >= Math.Max(4, now.GroundCells / 100);
        }
    }
}
