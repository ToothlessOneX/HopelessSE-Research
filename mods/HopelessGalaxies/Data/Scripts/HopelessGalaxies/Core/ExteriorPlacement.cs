// WHERE THE SEEDED GALAXY GOES, AND WHY IT IS NOT WHERE I FIRST PUT IT.
//
// *** WHAT WAS WRONG, 2026-10-05. MEASURED, AFTER THE OWNER ASKED HOW FAR HE HAD TO FLY. ***
//
// I fed `frame.GalaxySpacing` -- which comes from ProcSys v2's `SystemSpacingKm`, default
// 20,000 km -- into `Catalogue.Build` as the LATTICE PITCH. Two faults followed, and both are
// mine:
//
//   1. THE LATTICE IS CENTRED ON THE ORIGIN, which is exactly where the authored main system is.
//      `Catalogue.Build` places system si at `(sx - (side-1)*0.5) * spacing`. With 64 systems
//      (side 4) and a 20,000 km pitch the nearest exterior star landed 17,937 km from the origin
//      with a reach of 4,093 km, so its bodies came as close as 13,844 km. v2's own defaults --
//      13-16 planets, orbit gaps 800..3500 km -- put the authored system's outermost orbit
//      between 10,600 and 53,500 km. **The exterior overlapped the home system.** That is the
//      hundred-kilometre-body-inside-somebody's-planet failure `ExistingWorlds.cs` exists to
//      prevent, and nothing was checking for it.
//
//   2. `SystemSpacingKm` IS NOT A PITCH. It is v2's MINIMUM CLEARANCE between its own few
//      systems -- `ChooseSystemCentre` steps outward by it until a candidate is clear. Using a
//      clearance as a lattice pitch gave a galaxy whose first system was 11,343 km of flight
//      away: 31.5 hours at 100 m/s. Same class of error as reading v2's DIAMETER as a radius --
//      a number taken from where it was defined into a place where it means something else.
//
// WHAT THIS FILE DOES INSTEAD
// ---------------------------
// NOTHING IS TYPED. The pitch is DERIVED from the authored system's own measured extent, so it
// scales with the operator's config: someone running 16 planets on 3,500 km gaps gets a
// proportionally larger galaxy than someone running 13 on 800 km, without touching a setting.
// That is the same principle as `RealBody.ScaleForWholeSystem` in v3 -- move the inputs and the
// frame follows.
//
//   pitch     = authoredExtent * PitchFactor        (how far apart neighbouring systems sit)
//   innerWall = authoredExtent * ClearanceFactor    (nothing exterior may come inside this)
//
// Then every exterior system is pushed RADIALLY OUTWARD until its nearest body clears the wall.
// Radially, because the direction is what gives the galaxy a sense of place -- the owner's
// complaint about v3 was "a lack of sense of direction", so a system seen in one direction must
// stay in that direction. This is v2's `ExistingWorlds` philosophy applied: preserve everything
// you can (here, bearing) and move the minimum (here, range).
//
// A system is MOVED, never dropped. v2 drops a body it cannot clear, which is right when a
// foreign planet already occupies the space; here the space is empty and further out, so there is
// nothing to refuse.

using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public static class ExteriorPlacement
    {
        /// <summary>
        /// Neighbouring exterior systems sit this many authored-system-extents apart.
        ///
        /// 1.0 would put them shoulder to shoulder with the home system's own diameter, which
        /// reads as one crowded cluster. 2.0 means a journey between systems is about the same
        /// order as crossing the home system -- a distance the owner's players already live with,
        /// since v2 ships a 13-16 planet system and nobody complains it is too small to cross.
        /// </summary>
        public static double PitchFactor = 2.0;

        /// <summary>
        /// The empty shell around the authored system, as a multiple of its extent. 1.5 leaves
        /// half the home system's own size as clear space before anything exterior begins, so an
        /// outer authored orbit and an exterior body can never share a cubic kilometre.
        /// </summary>
        public static double ClearanceFactor = 1.5;

        /// <summary>
        /// Floor for the authored extent, metres. A world whose layout has one small planet, or
        /// none yet, must not collapse the whole galaxy onto the origin. 20,000 km is v2's own
        /// SystemSpacingKm default, used here as a FLOOR -- which is what a clearance figure is
        /// actually for -- rather than as a pitch.
        /// </summary>
        public static double MinExtentM = 20000000.0;

        /// <summary>
        /// How far the authored system reaches: the furthest body's centre plus its radius,
        /// measured from the origin. Derived, never assumed.
        /// </summary>
        public static double AuthoredExtent(IList<SuppliedBody> supplied)
        {
            double max = 0.0;
            if (supplied != null)
                for (int i = 0; i < supplied.Count; i++)
                {
                    var s = supplied[i];
                    double d = Math.Sqrt(s.X * s.X + s.Y * s.Y + s.Z * s.Z) + s.RadiusM;
                    if (d > max) max = d;
                }
            return max < MinExtentM ? MinExtentM : max;
        }

        /// <summary>The pitch to hand `Catalogue.Build` as its `spacing`.</summary>
        public static double PitchFor(double authoredExtentM)
        {
            double p = authoredExtentM * PitchFactor;
            return p < MinExtentM ? MinExtentM : p;
        }

        /// <summary>
        /// Push every exterior system radially outward until its nearest body clears the authored
        /// system. Stars and bodies move together, rigidly, so a system's internal geometry --
        /// orbit radii, the strictly-increasing ordering the generator is built on -- is untouched.
        /// </summary>
        /// <returns>how many systems had to be moved</returns>
        public static int ClearAuthored(IList<Star> stars, IList<Body> bodies,
                                        double authoredExtentM, int firstExteriorSystem)
        {
            if (stars == null || bodies == null) return 0;

            double wall = authoredExtentM * ClearanceFactor;

            // reach of each exterior system: star to its outermost body surface
            var reach = new double[stars.Count];
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                if (b.System < firstExteriorSystem || b.System >= stars.Count) continue;
                var st = stars[b.System];
                double dx = b.X - st.X, dy = b.Y - st.Y, dz = b.Z - st.Z;
                double r = Math.Sqrt(dx * dx + dy * dy + dz * dz) + b.Radius;
                if (r > reach[b.System]) reach[b.System] = r;
            }

            int moved = 0;
            for (int s = firstExteriorSystem; s < stars.Count; s++)
            {
                var st = stars[s];
                double d = Math.Sqrt(st.X * st.X + st.Y * st.Y + st.Z * st.Z);

                // A system that generated exactly on the origin has no direction to be pushed
                // along. Give it one rather than divide by zero -- +X, deterministically, so the
                // same seed still gives the same galaxy.
                double ux, uy, uz;
                if (d < 1.0) { ux = 1.0; uy = 0.0; uz = 0.0; d = 0.0; }
                else { ux = st.X / d; uy = st.Y / d; uz = st.Z / d; }

                double need = wall + reach[s];
                if (d >= need) continue;

                double push = need - d;
                moved++;

                st.X = ux * (d + push); st.Y = uy * (d + push); st.Z = uz * (d + push);
                stars[s] = st;

                for (int i = 0; i < bodies.Count; i++)
                {
                    var b = bodies[i];
                    if (b.System != s) continue;
                    b.X += ux * push; b.Y += uy * push; b.Z += uz * push;
                    bodies[i] = b;
                }
            }
            return moved;
        }

        /// <summary>One line for the log: what the galaxy ended up looking like.</summary>
        public static string Report(IList<Star> stars, double authoredExtentM,
                                    int firstExteriorSystem, int moved)
        {
            double near = double.MaxValue, far = 0.0;
            int n = 0;
            if (stars != null)
                for (int s = firstExteriorSystem; s < stars.Count; s++)
                {
                    var st = stars[s];
                    double d = Math.Sqrt(st.X * st.X + st.Y * st.Y + st.Z * st.Z);
                    if (d < near) near = d;
                    if (d > far) far = d;
                    n++;
                }
            if (n == 0) return "exterior placement: no exterior systems";
            return "exterior placement: authored extent " + (authoredExtentM / 1000.0).ToString("N0")
                 + " km, clear wall " + ((authoredExtentM * ClearanceFactor) / 1000.0).ToString("N0")
                 + " km, pitch " + (PitchFor(authoredExtentM) / 1000.0).ToString("N0")
                 + " km; " + n + " systems from " + (near / 1000.0).ToString("N0")
                 + " to " + (far / 1000.0).ToString("N0") + " km (" + moved + " pushed clear)";
        }
    }
}
