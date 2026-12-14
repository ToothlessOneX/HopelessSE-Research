// A PLANET GATE: WHERE EXACTLY IT STANDS, AND WHAT IT IS MADE OF. Pure, so both are proven offline.
//
// WHERE. The plan (GatePlan) gives a first-choice latitude/longitude. The game then asks the REAL surface:
// SurfaceAt(direction) returns the ground's distance from the planet's centre, SeaAt the sea's (or null).
// Candidates spiral out from the planned spot in SearchStepM steps; the first one that is
//   * dry: the lowest ground under the ring is above the sea by DryMarginM, and
//   * flat: the ground under the ring's foot and in front of and behind it varies by at most MaxReliefM,
// wins. None in SearchRings rings: the flattest dry one seen; none dry at all: the gate is not built and the
// reason is logged (a water world gets no planet gate rather than a drowned one).
// Poles: SE planets turn about world Y, so latitude is measured from the XZ plane.
//
// WHAT. A large grid, standing upright (grid Up = away from the planet's centre), facing a direction drawn
// from the site's seed:
//   * the ring: GateRing.Raster(RingRadiusCells) in the grid's XY plane (Z = 0): a 30 m clear opening;
//   * the dial: in FRONT of the ring (+Z, which is the gate's front: the front is the dial's side), beside
//     its foot, on a heavy-armour pedestal down into the ground;
//   * RAISED ON A PLINTH, WITH A PAD AND A RAMP (owner, 2026-10-22): the top of the ring's lowest row sits
//     PadClearM above the HIGHEST ground under the gate, and a landing pad in front is level with it (the floor
//     a walker or a rover crosses the opening on). Under the ring and the pad, solid armour reaches BuryM below
//     the LOWEST ground, so nothing floats. In front of the pad a gentle ramp of slope2 armour (one cell down for
//     every two cells out) runs down until it is below the lowest ground. Block orientation for the ramp is the
//     game's default: read from CubeBlocks_Armor.sbc mount points, Slope2Base is tall at -Z and half height at
//     +Z, Slope2Tip half height at -Z and nothing at +Z, so Base then Tip descend toward +Z, the gate's front.
// The grid is made static, indestructible and not editable by the game side; nothing touches terrain.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public sealed class GateSiteResult
    {
        public bool Ok;
        public string Why;
        public GV Up, Forward;        // unit; Forward is the gate's FRONT (towards the dial side)
        public GV Origin;             // the grid's cell (0,0,0) = the ring's centre, planet-relative metres
        public double Relief, Dry;    // what the chosen site measured
        public double PadAboveLowM;   // the pad's top above the lowest ground under the gate (sets the plinth and ramp)
        public int Tried;
    }

    public static class GateBuild
    {
        public const double Cell = 2.5;                 // large grid
        public const double RingRadiusCells = 7.25;     // clear opening 6.04 cells = 30.2 m across (checked offline, X1)
        /// <summary>The top face of the ring's lowest row sits this far below the LOWEST ground under the ring.</summary>
        public const double BuryM = 0.5;
        /// <summary>The pad (and the ring's lowest row) sits this far above the HIGHEST ground under the gate.</summary>
        public const double PadClearM = 0.25;
        public const int PadHalfWidth = 4, PadDepth = 3;
        public const double MaxReliefM = 6.0;
        public const double DryMarginM = 4.0;
        public const double SearchStepM = 400.0;
        public const int SearchRings = 12;

        public static GV FromLatLon(double latDeg, double lonDeg)
        {
            double la = latDeg * Math.PI / 180.0, lo = lonDeg * Math.PI / 180.0;
            return new GV(Math.Cos(la) * Math.Cos(lo), Math.Sin(la), Math.Cos(la) * Math.Sin(lo));
        }

        static GV Unit(GV v) { return v * (1.0 / v.Length()); }

        /// <summary>A unit vector at right angles to `up`, turned `yaw` radians about it from a fixed reference.</summary>
        public static GV Tangent(GV up, double yaw)
        {
            var refAxis = Math.Abs(up.Y) < 0.9 ? new GV(0, 1, 0) : new GV(1, 0, 0);
            var e1 = Unit(GV.Cross(refAxis, up)); var e2 = GV.Cross(up, e1);
            return e1 * Math.Cos(yaw) + e2 * Math.Sin(yaw);
        }

        /// <param name="surfaceAt">ground distance from the centre along a unit direction (planet-relative)</param>
        /// <param name="seaAt">the sea's distance from the centre along a direction, or null for no sea</param>
        public static GateSiteResult FindSite(double latDeg, double lonDeg, double yaw, double planetRadius,
                                              Func<GV, double> surfaceAt, Func<GV, double?> seaAt)
        {
            var start = FromLatLon(latDeg, lonDeg);
            GateSiteResult best = null; int tried = 0; bool anyDry = false;
            double half = (RingRadiusCells + 0.5) * Cell;
            for (int ring = 0; ring <= SearchRings; ring++)
            {
                int around = ring == 0 ? 1 : 6 * ring;
                for (int k = 0; k < around; k++)
                {
                    tried++;
                    GV dir = start;
                    if (ring > 0)
                    {
                        var t = Tangent(start, k * 2 * Math.PI / around + ring * 0.37);
                        double ang = ring * SearchStepM / planetRadius;
                        dir = Unit(start * Math.Cos(ang) + t * Math.Sin(ang));
                    }
                    var fwd = Tangent(dir, yaw); var across = GV.Cross(dir, fwd);
                    // ground under the ring's foot (across it) and in front of / behind it
                    double lo = double.MaxValue, hi = double.MinValue;
                    GV lowDir = dir;
                    double[] offA = { -half, -half / 2, 0, half / 2, half, 0, 0, 0, 0 };
                    double[] offF = { 0, 0, 0, 0, 0, 12, 24, -12, -24 };
                    for (int i = 0; i < offA.Length; i++)
                    {
                        var p = dir * planetRadius + across * offA[i] + fwd * offF[i];
                        var d = Unit(p);
                        double h = surfaceAt(d);
                        if (h < lo) { lo = h; lowDir = d; }
                        hi = Math.Max(hi, h);
                    }
                    double? sea = seaAt != null ? seaAt(lowDir) : null;
                    double dry = sea.HasValue ? lo - sea.Value : double.MaxValue;
                    if (dry < DryMarginM) continue;
                    anyDry = true;
                    double relief = hi - lo;
                    var r = new GateSiteResult { Ok = true, Up = dir, Forward = fwd, Relief = relief, Dry = dry, Tried = tried };
                    double centreH = hi + PadClearM + (-LowestRow() - 0.5) * Cell;
                    r.Origin = dir * centreH;
                    r.PadAboveLowM = hi - lo + PadClearM;
                    if (relief <= MaxReliefM) return r;
                    if (best == null || relief < best.Relief) best = r;
                }
            }
            if (best != null) { best.Tried = tried; best.Why = "no spot flatter than " + MaxReliefM + " m within " + (SearchRings * SearchStepM / 1000.0) + " km; using the flattest dry one (" + best.Relief.ToString("0.0") + " m)"; return best; }
            return new GateSiteResult { Ok = false, Tried = tried, Why = anyDry ? "no site" : "every spot within " + (SearchRings * SearchStepM / 1000.0) + " km of the planned site is under water" };
        }

        /// <summary>The ring's lowest row (a negative cell index).</summary>
        public static int LowestRow()
        {
            int m = 0; foreach (var c in GateRing.Raster(RingRadiusCells, 2, 0)) m = Math.Min(m, c.Y);
            return m;
        }

        public struct Part { public string Subtype; public int X, Y, Z; public bool Dial; }

        /// <summary>
        /// The blocks of a planet gate, in grid cells (ring in XY at Z=0, front = +Z), for a site whose pad stands
        /// `padAboveLowM` above the lowest ground under the gate.
        /// </summary>
        public static List<Part> Layout(double padAboveLowM)
        {
            var parts = new List<Part>();
            var taken = new HashSet<long>();
            Action<string, int, int, int, bool> add = (sub, x, y, z, dial) =>
            {
                long key = (x + 1000) * 1000000L + (y + 1000) * 1000L + (z + 1000);
                if (taken.Add(key)) parts.Add(new Part { Subtype = sub, X = x, Y = y, Z = z, Dial = dial });
            };
            const string Armour = "LargeHeavyBlockArmorBlock";
            int minY = 0;
            var lowestInColumn = new Dictionary<int, int>();
            foreach (var c in GateRing.Raster(RingRadiusCells, 2, 0))
            {
                add("HopelessGate_RingSegment", c.X, c.Y, c.Z, false);
                minY = Math.Min(minY, c.Y);
                int lc; lowestInColumn[c.X] = lowestInColumn.TryGetValue(c.X, out lc) ? Math.Min(lc, c.Y) : c.Y;
            }
            // the lowest ground, in cells relative to the ring's centre; solid armour reaches BuryM below it
            double lowCell = (minY + 0.5) - Math.Max(0, padAboveLowM) / Cell;
            int yBot = (int)Math.Floor(lowCell - BuryM / Cell + 0.5);
            if (yBot > minY - 1) yBot = minY - 1;
            // the plinth: under every ring column, from just below the ring down to yBot
            foreach (var kv in lowestInColumn)
                for (int y = kv.Value - 1; y >= yBot; y--) add(Armour, kv.Key, y, 0, false);
            // the pad: level with the ring's lowest row, in front of the opening, with solid armour under it
            for (int x = -PadHalfWidth; x <= PadHalfWidth; x++)
                for (int z = 1; z <= PadDepth; z++)
                    for (int y = minY; y >= yBot; y--) add(Armour, x, y, z, false);
            // the ramp: Base then Tip, one row down per pair, until a pair's bottom is below the lowest ground
            int rows = Math.Max(1, (int)Math.Ceiling(Math.Max(0, padAboveLowM) / Cell));
            for (int j = 0; j < rows; j++)
            {
                int y = minY - j, zb = PadDepth + 1 + 2 * j;
                for (int x = -PadHalfWidth; x <= PadHalfWidth; x++)
                {
                    add("LargeHeavyBlockArmorSlope2Base", x, y, zb, false);
                    add("LargeHeavyBlockArmorSlope2Tip", x, y, zb + 1, false);
                    for (int yy = y - 1; yy >= yBot; yy--) { add(Armour, x, yy, zb, false); add(Armour, x, yy, zb + 1, false); }
                }
            }
            // the dial stands in front of the ring, beside its foot, two cells out, on a pedestal down to yBot
            int dx = (int)Math.Ceiling(RingRadiusCells) - 2, dz = 2, dy = minY + 3;
            for (int y = dy - 1; y >= yBot; y--) add(Armour, dx, y, dz, false);
            add("HopelessGate_Dial", dx, dy, dz, true);
            return parts;
        }
    }
}
