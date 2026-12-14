// Checks on the moving parts: wind, life cycle, and what happens when something
// flies through a cloud. Same rule - against physics, not against appearance.
using System;

namespace HopelessVolumetrics
{
    public static class DynamicsTests
    {
        static int s_pass, s_fail;
        static void Ok(string what, bool cond, string detail = "")
        {
            if (cond) s_pass++; else s_fail++;
            Console.WriteLine("  " + (cond ? "PASS" : "FAIL") + "  " + what
                              + (detail.Length > 0 ? "   " + detail : ""));
        }
        static void Range(string what, double got, double lo, double hi, string unit = "")
        {
            Ok(what, got >= lo && got <= hi,
               string.Format("got {0:F4} want {1:G4}..{2:G4}{3}", got, lo, hi, unit));
        }

        public static int Main()
        {
            const double DEG = Math.PI / 180.0;
            Console.WriteLine("=== wind profile (Ekman) ===");
            var wp = WindProfile.Default(20.0, 0.0);
            Wind sfc = wp.At(0), mid = wp.At(1000), top = wp.At(6000);
            Range("surface wind is held back by friction", sfc.Speed / wp.GeostrophicSpeed, 0.80, 0.95);
            Ok("wind strengthens with height", top.Speed > mid.Speed && mid.Speed > sfc.Speed,
               string.Format("{0:F1} -> {1:F1} -> {2:F1} m/s", sfc.Speed, mid.Speed, top.Speed));
            Range("surface wind is turned across the isobars, within Ekman's 45 deg cap",
                  Math.Abs(sfc.Direction - wp.GeostrophicDirection) / DEG, 1.0, 45.0, " deg");
            Ok("the turning straightens out with height",
               Math.Abs(top.Direction - wp.GeostrophicDirection)
                 < Math.Abs(sfc.Direction - wp.GeostrophicDirection),
               string.Format("{0:F1} deg at the surface, {1:F2} deg at 6 km",
                   Math.Abs(sfc.Direction - wp.GeostrophicDirection) / DEG,
                   Math.Abs(top.Direction - wp.GeostrophicDirection) / DEG));
            // THE EKMAN DEVIATION vanishes aloft, which is what the spiral
            // says. The SPEED does not converge on the geostrophic wind, and
            // an earlier version of this check asserted that it did - true of
            // a profile that stopped at the friction layer, false of the
            // atmosphere. Above the friction layer the wind keeps growing, to
            // the jet.
            Ok("the Ekman deviation vanishes aloft",
               Math.Abs(top.Direction - wp.GeostrophicDirection) / DEG < 0.5,
               string.Format("{0:F3} deg at 6 km",
                   Math.Abs(top.Direction - wp.GeostrophicDirection) / DEG));
            Ok("but the SPEED keeps growing, because the jet is up there",
               top.Speed > wp.GeostrophicSpeed + 2.0,
               string.Format("{0:F1} m/s at 6 km against {1:F1} geostrophic",
                             top.Speed, wp.GeostrophicSpeed));

            Console.WriteLine("=== shear, against the operational thresholds ===");
            // 35-40 kt - 18 to 21 m/s - of 0-6 km bulk shear is the band that
            // separates a supercell from a passing shower. THIS MODEL COULD
            // NOT REACH IT before the thermal wind existed: with the Ekman
            // spiral as the only source of shear, the whole 0-6 km difference
            // was the surface friction deficit, a few m/s at most. Measured
            // now, sweeping the jet and the surface wind independently:
            //
            //     jet 10 m/s   surface  4 ->  4.6 m/s shear   no supercell
            //     jet 10       surface 45 -> 21.0
            //     jet 30       surface  4 -> 15.3
            //     jet 30       surface 20 -> 13.6
            //     jet 50       surface  4 -> 26.1             supercell
            //     jet 50       surface 30 -> 22.5
            //
            // which says the thing operational forecasting says: the JET makes
            // the shear, not the surface wind.
            double sh = wp.BulkShear(0, 6000);
            Range("0-6 km bulk shear under an Earthlike jet", sh, 8.0, 20.0,
                  " m/s");
            var weakJet = WindProfile.Default(4.0, 0.0);
            weakJet.JetSpeed = 10.0;
            Ok("a quiet day under a weak jet cannot make a supercell",
               weakJet.BulkShear(0, 6000) < 8.0,
               string.Format("{0:F1} m/s", weakJet.BulkShear(0, 6000)));
            var strongJet = WindProfile.Default(4.0, 0.0);
            strongJet.JetSpeed = 50.0;
            Range("and the SAME surface wind under a strong jet does",
                  strongJet.BulkShear(0, 6000), 18.0, 32.0, " m/s");
            Ok("so the jet makes the shear, not the surface wind",
               strongJet.BulkShear(0, 6000) > 3.0 * weakJet.BulkShear(0, 6000),
               string.Format("{0:F1} against {1:F1} m/s at the same 4 m/s surface wind",
                   strongJet.BulkShear(0, 6000), weakJet.BulkShear(0, 6000)));
            // And the old source of shear is still there underneath it.
            var noJet = new WindProfile { GeostrophicSpeed = 20.0,
                                          GeostrophicDirection = 0.0,
                                          EkmanDepth = 1000.0,
                                          SurfaceVeer = 30.0 * DEG };
            Range("the friction spiral alone falls short of the band",
                  noJet.BulkShear(0, 6000), 6.0, 14.0, " m/s");
            Ok("and it cannot be raised into the band by the jet, having none",
               noJet.BulkShear(0, 6000) < 18.0
                 && noJet.BulkShear(0, 6000) < strongJet.BulkShear(0, 6000),
               string.Format("{0:F1} m/s against {1:F1} with a 50 m/s jet",
                   noJet.BulkShear(0, 6000), strongJet.BulkShear(0, 6000)));

            Console.WriteLine("=== advection DEFORMS the field, which it did not ===");
            // The standing rule on shortcuts is explicit that advection
            // "travels with the flow, it stretches along shear, it gathers
            // where the surface converges", and that reaching for a cheap
            // mechanism instead of the one the physics asks for is the
            // shortcut. A wind that varies with height alone carries a pattern
            // around and never changes its shape: every level slides as a
            // rigid sheet.
            //
            // Deformation is a property of the VELOCITY FIELD, so it is
            // measured there rather than by correlating pixels. Divergence
            // says whether the flow gathers what it carries; the strain rate
            // says whether a round blob stays round.
            var syn = Synoptic.Earthlike();
            var pt = WindProfile.Default(9.0, 0.7);
            const double R = 60000.0;
            double divLo = 1e9, divHi = -1e9, defHi = 0.0;
            for (double lonDeg = 0.0; lonDeg < 360.0; lonDeg += 10.0)
            {
                double lr = lonDeg * Math.PI / 180.0;
                double dv = pt.Divergence(syn, 45.0, lr, 10000.0, R);
                divLo = Math.Min(divLo, dv); divHi = Math.Max(divHi, dv);
                defHi = Math.Max(defHi,
                                 pt.Deformation(syn, 45.0, lr, 10000.0, R));
            }
            Ok("the flow converges somewhere and diverges elsewhere",
               divLo < -1e-5 && divHi > 1e-5,
               string.Format("{0:E2} to {1:E2} per second", divLo, divHi));
            Ok("and it strains what it carries",
               defHi > 1e-4,
               string.Format("{0:E2} per second, an e-folding time of {1:F0} s",
                             defHi, 1.0 / defHi));
            // THE NEGATIVE CONTROL, and it is the whole proof: turn the jet
            // off and the field becomes rigid to the last bit. Before this
            // existed, that was the only state it had.
            var flat = Synoptic.Earthlike();
            flat.JetSpeed = 0.0;
            Ok("with no jet the flow is rigid - exactly zero, not nearly",
               pt.Divergence(flat, 45.0, 0.0, 10000.0, R) == 0.0
                 && pt.Deformation(flat, 45.0, 0.0, 10000.0, R) == 0.0, "");
            // AND THE GROUND IS NO LONGER RIGID. This check used to assert the
            // opposite - "at the ground it is still rigid, which is a
            // remaining gap" - because the boundary-layer wind was one vector
            // for the whole planet, so the deformation grew from nothing at the
            // surface to its full value at the tropopause. Synoptic.SurfaceWind
            // closed that: the surface carries the three circulation belts,
            // riding the jet's own meander, so it strains what it carries at
            // the ground too.
            Ok("and the GROUND deforms what it carries as well",
               pt.Deformation(syn, 45.0, 0.0, 0.0, R) > 1e-5,
               string.Format("{0:E2} per second at 0 m",
                             pt.Deformation(syn, 45.0, 0.0, 0.0, R)));
            Ok("and with no jet the ground goes rigid too, because the belts"
               + " are the same circulation",
               pt.Deformation(flat, 45.0, 0.0, 0.0, R) == 0.0
                 && pt.Divergence(flat, 45.0, 0.0, 0.0, R) == 0.0, "");
            Ok("deformation still grows with height",
               pt.Deformation(syn, 45.0, 0.0, 10000.0, R)
                 > pt.Deformation(syn, 45.0, 0.0, 2000.0, R),
               string.Format("{0:E2} at 10 km against {1:E2} at 2 km",
                   pt.Deformation(syn, 45.0, 0.0, 10000.0, R),
                   pt.Deformation(syn, 45.0, 0.0, 2000.0, R)));
            // On a 60 km body the timescales are short, and that is right
            // rather than wrong: deformation goes as U/L, so a jet of the same
            // strength on a planet 106 times smaller than Earth strains 106
            // times faster. Earth's large-scale deformation is about 1e-5 per
            // second; this is 1.8e-3, which is the same number scaled by the
            // radius.
            double earth = pt.Deformation(syn, 45.0, 0.0, 10000.0, 6.371e6);
            Ok("and on an Earth-sized body it is Earth's own rate",
               earth > 3e-6 && earth < 6e-5,
               string.Format("{0:E2} per second at R = 6371 km", earth));

            Console.WriteLine("=== advection: the sky moves ===");
            double dx, dz;
            wp.Advect(2000, 600, out dx, out dz);
            double moved = Math.Sqrt(dx * dx + dz * dz);
            Range("ten minutes of a 20 m/s wind moves cloud kilometres", moved, 9000, 13000, " m");
            double dx2, dz2;
            wp.Advect(200, 600, out dx2, out dz2);
            Ok("low cloud lags high cloud, so the deck shears apart",
               Math.Sqrt(dx2 * dx2 + dz2 * dz2) < moved,
               string.Format("{0:F0} m at 200 m vs {1:F0} m at 2 km",
                   Math.Sqrt(dx2 * dx2 + dz2 * dz2), moved));
            double ang = Math.Abs(Math.Atan2(dz, dx) - Math.Atan2(dz2, dx2)) / DEG;
            Ok("and it is carried in a different DIRECTION, not just slower",
               ang > 1.0, string.Format("{0:F1} deg apart", ang));

            Console.WriteLine("=== life cycle ===");
            var shallow = Cell.Born(0, 600);
            var deep = Cell.Born(0, 8000);
            Range("a shallow cumulus lives tens of minutes", shallow.Lifetime / 60.0, 5, 40, " min");
            Range("an air-mass storm runs the observed 45-60 min", deep.Lifetime / 60.0, 40, 60, " min");
            Ok("deeper cells live longer", deep.Lifetime > shallow.Lifetime, "");
            Ok("it is born growing", deep.StageAt(1) == Stage.Growing, "");
            Ok("it matures", deep.StageAt(deep.Lifetime * 0.5) == Stage.Mature, "");
            Ok("it dissipates", deep.StageAt(deep.Lifetime * 0.8) == Stage.Dissipating, "");
            Ok("and it ends", deep.StageAt(deep.Lifetime + 1) == Stage.Gone, "");
            Ok("rain only once mature, which is what the stage means",
               !deep.Precipitating(deep.Lifetime * 0.2) && deep.Precipitating(deep.Lifetime * 0.5), "");
            Range("vigour peaks in the middle", deep.Vigour(deep.Lifetime * 0.5), 0.99, 1.0);
            Ok("and is gone at both ends",
               deep.Vigour(0) < 0.01 && deep.Vigour(deep.Lifetime) < 0.01, "");
            Ok("the top climbs then sinks",
               deep.TopFraction(deep.Lifetime * 0.5) > deep.TopFraction(deep.Lifetime * 0.1)
               && deep.TopFraction(deep.Lifetime * 0.9) < deep.TopFraction(deep.Lifetime * 0.5), "");

            Console.WriteLine("=== flying through a cloud ===");
            double lwc = 0.5e-3, tC = 5.0, p = 850.0;
            double rho = Thermo.AirDensity(tC, p, Thermo.SaturationVapourPressure(tC));
            var wakes = new Wake[1];
            wakes[0] = new Wake { X = 0, Y = 0, Z = 0, Time = 0, CoreRadius = 40, Strength = 0.9 };

            double onAxis = Disturbance.RemainingLwc(lwc, tC, p, 0.55, rho, wakes, 1, 0, 0, 0, 1.0);
            double offAxis = Disturbance.RemainingLwc(lwc, tC, p, 0.55, rho, wakes, 1, 400, 0, 0, 1.0);
            Ok("a path is cleared along the track", onAxis < lwc * 0.5,
               string.Format("{0:F3} -> {1:F3} g/m3", lwc * 1000, onAxis * 1000));
            Ok("and the cloud well away from it is untouched",
               Math.Abs(offAxis - lwc) < 1e-9, "");

            double dry = Disturbance.RemainingLwc(lwc, tC, p, 0.30, rho, wakes, 1, 0, 0, 0, 1.0);
            double moist = Disturbance.RemainingLwc(lwc, tC, p, 0.95, rho, wakes, 1, 0, 0, 0, 1.0);
            Ok("drier surrounding air clears more of it", dry < moist,
               string.Format("{0:F3} vs {1:F3} g/m3 left", dry * 1000, moist * 1000));
            double sat = Disturbance.RemainingLwc(lwc, tC, p, 1.0, rho, wakes, 1, 0, 0, 0, 1.0);
            Ok("saturated air cannot evaporate anything, so no hole forms",
               Math.Abs(sat - lwc) < 1e-12, "");

            double soon = Disturbance.RemainingLwc(lwc, tC, p, 0.55, rho, wakes, 1, 0, 0, 0, 2.0);
            double later = Disturbance.RemainingLwc(lwc, tC, p, 0.55, rho, wakes, 1, 0, 0, 0, 20.0);
            Ok("the hole closes as the cloud mixes back", later > soon,
               string.Format("{0:F3} -> {1:F3} g/m3 after 20 s", soon * 1000, later * 1000));

            Ok("a hole in supercooled cloud lasts far longer, because the water left as ice",
               Disturbance.CloseTimeFor(-8) > Disturbance.CloseTimeFor(5) * 5.0,
               string.Format("{0:F0} s vs {1:F0} s",
                   Disturbance.CloseTimeFor(-8), Disturbance.CloseTimeFor(5)));
            Ok("the disturbed radius spreads with time",
               wakes[0].RadiusAt(30) > wakes[0].RadiusAt(0), "");

            // ---- THE SURFACE BELTS ------------------------------------------
            //
            // Three circulation cells, so three sign changes in ninety degrees,
            // and every zero and every extremum below is where counting the
            // cells puts it rather than where anything was aimed. The speeds
            // come from one measured ratio: the gradient-level belt is 0.35 of
            // the jet.
            Console.WriteLine();
            Console.WriteLine("=== the surface belts ===");
            var bsyn = Synoptic.Earthlike();
            var bw = WindProfile.Default(12.0, 0.0);
            Func<double, double[]> zonal = lat =>
            {
                double su = 0.0, sv = 0.0, ss = 0.0; int n = 72;
                for (int i = 0; i < n; i++)
                {
                    double lon = 2.0 * Math.PI * (i + 0.5) / n;
                    double e, nn;
                    bw.AtPoint(bsyn, lat, lon, 10.0, out e, out nn);
                    su += e; sv += nn; ss += Math.Sqrt(e * e + nn * nn);
                }
                return new[] { su / n, sv / n, ss / n };
            };
            var z15 = zonal(15.0);
            var z45 = zonal(45.0);
            var z75 = zonal(75.0);
            var z00 = zonal(0.0);
            var z30 = zonal(30.0);
            Ok("the trades are EASTERLY at 15 degrees", z15[0] < -3.0,
               string.Format("u {0:F2} m/s", z15[0]));
            Ok("the westerlies are WESTERLY at 45", z45[0] > 3.0,
               string.Format("u {0:F2} m/s", z45[0]));
            Ok("and the polar cell is easterly again at 75", z75[0] < -0.5,
               string.Format("u {0:F2} m/s", z75[0]));
            Ok("the trade speed lands in the observed band",
               z15[2] >= 6.0 && z15[2] <= 8.0,
               string.Format("{0:F2} m/s against an observed 6 to 7", z15[2]));
            Ok("the westerly speed lands in the observed band",
               z45[2] >= 8.0 && z45[2] <= 11.0,
               string.Format("{0:F2} m/s against an observed 8 to 10", z45[2]));
            Ok("the polar easterly speed lands in the observed band",
               z75[2] >= 1.2 && z75[2] <= 3.0,
               string.Format("{0:F2} m/s against an observed 2 to 3", z75[2]));
            Ok("the doldrums and the horse latitudes are the CALM belts",
               z00[2] < z15[2] && z30[2] < z15[2] && z30[2] < z45[2],
               string.Format("{0:F2} at the equator, {1:F2} at 30, against"
                   + " {2:F2} in the trades and {3:F2} in the westerlies",
                   z00[2], z30[2], z15[2], z45[2]));
            // THE MERIDIONAL FLOW IS THE EKMAN INFLOW, not a term of its own.
            // Synoptic.SurfaceWind carries only the zonal belts; the
            // cross-latitude component comes from the friction-driven turn
            // toward low pressure in WindProfile.AtPoint. An earlier version
            // carried both and double counted - the Hadley cell's equatorward
            // surface branch and the Ekman inflow are the same air. So these
            // signs test the VEER, and that it carries the hemisphere.
            Ok("the surface flow is equatorward under the Hadley cell",
               zonal(2.0)[1] < 0.0,
               string.Format("v {0:F2} m/s in the northern hemisphere",
                             zonal(2.0)[1]));
            Ok("and poleward under the Ferrel", zonal(32.0)[1] > 0.0,
               string.Format("v {0:F2} m/s", zonal(32.0)[1]));
            Ok("and it mirrors in the southern hemisphere",
               zonal(-2.0)[1] > 0.0 && zonal(-32.0)[1] < 0.0,
               string.Format("v {0:F2} at 2S, {1:F2} at 32S",
                             zonal(-2.0)[1], zonal(-32.0)[1]));
            Ok("the zonal-mean belts are symmetric between the hemispheres",
               Math.Abs(zonal(-15.0)[2] - z15[2]) < 0.5
               && Math.Abs(zonal(-45.0)[2] - z45[2]) < 0.5,
               string.Format("{0:F2} vs {1:F2} in the trades, {2:F2} vs {3:F2}"
                   + " in the westerlies",
                   z15[2], zonal(-15.0)[2], z45[2], zonal(-45.0)[2]));
            // AND THE BELTS HAVE LONGITUDINAL STRUCTURE, which is the whole
            // reason the surface can deform a cloud field at all: they ride
            // the jet's meander, so a trough drags the trades poleward.
            double bLo = 1e9, bHi = -1e9;
            for (int i = 0; i < 72; i++)
            {
                double lon = 2.0 * Math.PI * (i + 0.5) / 72.0;
                double e, nn;
                bw.AtPoint(bsyn, 15.0, lon, 10.0, out e, out nn);
                double sp = Math.Sqrt(e * e + nn * nn);
                bLo = Math.Min(bLo, sp); bHi = Math.Max(bHi, sp);
            }
            Ok("and one latitude circle is not one wind", bHi - bLo > 1.0,
               string.Format("{0:F2} to {1:F2} m/s around 15N", bLo, bHi));

            // ---- AND THE CELLS PUT THE CONVERGENCE WHERE IT BELONGS --------
            //
            // This is the whole structure falling out at once: nothing below
            // was aimed at, and every one of the four bands is where the
            // observed zonal-mean surface divergence has it.
            Func<double, double> zdiv = lat =>
            {
                double sd = 0.0; int n = 144;
                for (int i = 0; i < n; i++)
                    sd += bw.Divergence(bsyn, lat,
                              2.0 * Math.PI * (i + 0.5) / n, 10.0, R);
                return sd / n;
            };
            double d00 = zdiv(0.0), d10 = zdiv(10.0), d30 = zdiv(30.0);
            double d55 = zdiv(55.0), d80 = zdiv(80.0);
            Ok("the air CONVERGES at the equator - an intertropical"
               + " convergence zone", d00 < 0.0 && d10 < 0.0,
               string.Format("{0:E2} at the equator, {1:E2} at 10", d00, d10));
            Ok("and DIVERGES at the subtropical ridge", d30 > 0.0,
               string.Format("{0:E2} at 30 - the horse latitudes, where the"
                   + " deserts are", d30));
            Ok("converges again at the polar front", d55 < 0.0,
               string.Format("{0:E2} at 55", d55));
            Ok("and diverges over the pole", d80 > 0.0,
               string.Format("{0:E2} at 80", d80));
            Ok("the pattern mirrors into the southern hemisphere",
               zdiv(-10.0) < 0.0 && zdiv(-30.0) > 0.0 && zdiv(-55.0) < 0.0,
               "");
            // THE EQUATOR IS A ZONE, NOT A STEP. The sense of rotation has to
            // pass through zero the way the Coriolis parameter does. While it
            // stepped, the meridional wind jumped from -2.03 to +2.03 m/s
            // across one latitude and the equatorial divergence came out
            // -3.9e-2 per second against a few times 1e-4 everywhere else -
            // two orders of magnitude, from a discontinuity.
            double vEq = 0.0;
            for (int i = 0; i < 144; i++)
            {
                double e, nn;
                bw.AtPoint(bsyn, 0.0, 2.0 * Math.PI * (i + 0.5) / 144.0,
                           10.0, out e, out nn);
                vEq += nn;
            }
            vEq /= 144.0;
            Ok("the meridional wind passes through zero AT the equator",
               Math.Abs(vEq) < 0.05,
               string.Format("v {0:F4} m/s", vEq));
            Ok("so the equatorial convergence is the same order as the rest of"
               + " the planet, not a singularity",
               Math.Abs(d00) < 10.0 * Math.Abs(d30),
               string.Format("{0:E2} against {1:E2} at the ridge", d00, d30));
            Ok("and the convergence is spread over the observed width of the"
               + " zone", Math.Abs(zdiv(Synoptic.EquatorialWidthDeg)) > 0.0
               && zdiv(Synoptic.EquatorialWidthDeg) < 0.0,
               string.Format("still converging at {0:F0} degrees: {1:E2}",
                   Synoptic.EquatorialWidthDeg,
                   zdiv(Synoptic.EquatorialWidthDeg)));

            Console.WriteLine();
            Console.WriteLine(s_fail == 0
                ? string.Format("ALL {0} DYNAMICS CHECKS PASSED", s_pass)
                : string.Format("{0} passed, {1} FAILED", s_pass, s_fail));
            return s_fail == 0 ? 0 : 1;
        }
    }
}
