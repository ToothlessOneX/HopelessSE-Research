// Ground.cs - the terrain table, the cache that keeps it, and the three
// things a mountain does to the weather.
using System;
using System.Collections.Generic;
using HopelessVolumetrics;

static class GroundTests
{
    static int pass = 0, fail = 0;

    static void Ok(string label, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Console.WriteLine(("  " + (ok ? "PASS" : "FAIL") + "  " + label)
                          + (detail.Length > 0 ? "   " + detail : ""));
    }

    const double R = 60000.0;

    /// <summary>A planet with one north-south ridge at longitude zero.
    /// Analytic, so the test knows the right answer.</summary>
    sealed class Ridge : ITerrain
    {
        public double Peak = 1800.0, HalfWidthRad = 0.06;
        public bool Ready { get { return true; } }
        public double H(double lonRad)
        {
            double x = Math.Atan2(Math.Sin(lonRad), Math.Cos(lonRad));
            return Peak / (1.0 + x * x / (HalfWidthRad * HalfWidthRad));
        }
        public double HeightAt(double lat, double lon) { return H(lon); }
        public void Slope(double lat, double lon, double step,
                          out double e, out double n)
        {
            double a = step / (R * Math.Max(Math.Cos(lat * Math.PI / 180.0),
                                            0.05));
            e = (H(lon + a) - H(lon - a)) / (2.0 * step);
            n = 0.0;
        }
        public double BarrierM(double lat, double lon, double reach)
        {
            double best = 0.0;
            for (int i = -8; i <= 8; i++)
            {
                double a = reach / R * i / 8.0
                    / Math.Max(Math.Cos(lat * Math.PI / 180.0), 0.05);
                double h = H(lon + a);
                if (h > best) best = h;
            }
            return best;
        }
        public double HeightAlong(double lat, double lon, double heading,
                                  double d)
        {
            double a = d / (R * Math.Max(Math.Cos(lat * Math.PI / 180.0),
                                         0.05));
            return H(lon + Math.Cos(heading) * a);
        }
    }

    static void Main()
    {
        Console.WriteLine("GROUND  terrain, the cache, and rain on hills");

        // ---- the cube ---------------------------------------------------
        {
            // THE ROUND TRIP IS OF THE DIRECTION, not of the face index.
            // The eight corners of a cube belong to three faces each, so no
            // tie-break can make a corner come back on the face it was asked
            // for - and it does not matter, because what the table is indexed
            // by is where the point IS.
            bool round = true; string bad = "";
            for (int f = 0; f < HeightField.Faces && round; f++)
                for (int i = 0; i <= 8 && round; i++)
                    for (int j = 0; j <= 8 && round; j++)
                    {
                        double u = i / 8.0, v = j / 8.0;
                        double x, y, z;
                        HeightField.Direction(f, u, v, out x, out y, out z);
                        double len = Math.Sqrt(x * x + y * y + z * z);
                        int f2; double u2, v2;
                        HeightField.Face(x, y, z, out f2, out u2, out v2);
                        double x2, y2, z2;
                        HeightField.Direction(f2, u2, v2, out x2, out y2,
                                              out z2);
                        double len2 = Math.Sqrt(x2 * x2 + y2 * y2 + z2 * z2);
                        double d = Math.Abs(x / len - x2 / len2)
                                 + Math.Abs(y / len - y2 / len2)
                                 + Math.Abs(z / len - z2 / len2);
                        if (d > 1e-9)
                        {
                            round = false;
                            bad = "face " + f + " (" + u.ToString("F2") + ","
                                + v.ToString("F2") + ") came back pointing"
                                + " somewhere else";
                        }
                    }
            Ok("every point on the cube maps to a direction and back to the"
               + " same direction", round,
               round ? "6 faces x 81 points, both ways" : bad);

            // And every direction lands on exactly one face.
            bool covered = true;
            var rng = new Random(7);
            for (int k = 0; k < 2000 && covered; k++)
            {
                double x = rng.NextDouble() * 2 - 1;
                double y = rng.NextDouble() * 2 - 1;
                double z = rng.NextDouble() * 2 - 1;
                if (x * x + y * y + z * z < 1e-6) continue;
                int f; double u, v;
                HeightField.Face(x, y, z, out f, out u, out v);
                if (f < 0 || f > 5 || u < -1e-9 || u > 1 + 1e-9
                    || v < -1e-9 || v > 1 + 1e-9) covered = false;
            }
            Ok("and no direction falls off the cube", covered,
               "2000 random directions");

            Ok("the table is sized to the planet, not to a guess",
               HeightField.SizeFor(60000.0, 400.0) > HeightField.SizeFor(6000.0, 400.0)
               && HeightField.SizeFor(1e9, 400.0) <= 256,
               "60 km world: " + HeightField.SizeFor(60000.0, 400.0)
               + " texels a face at "
               + (Math.PI * 0.5 * 60000.0
                  / HeightField.SizeFor(60000.0, 400.0)).ToString("F0")
               + " m each; capped at 256 whatever the planet");
        }

        // ---- a sampled field remembers what it was given ----------------
        HeightField field = null;
        {
            // A smooth two-lobed planet, so every texel is different and a
            // mistake anywhere shows.
            Func<double, double, double, double> sampler = (x, y, z) =>
                R + 900.0 * x + 600.0 * y * y - 300.0 * z;
            field = new HeightField(32, R, R - 2000.0, R + 2000.0);
            while (!field.Complete) field.Fill(sampler, 777);
            Ok("the table fills to the last texel on a budget",
               field.Complete && field.Written == field.Total,
               field.Written.ToString("N0") + " texels in budgets of 777");

            double worst = 0.0;
            var rng = new Random(11);
            for (int k = 0; k < 500; k++)
            {
                double x = rng.NextDouble() * 2 - 1;
                double y = rng.NextDouble() * 2 - 1;
                double z = rng.NextDouble() * 2 - 1;
                double len = Math.Sqrt(x * x + y * y + z * z);
                if (len < 0.2) continue;
                x /= len; y /= len; z /= len;
                double want = sampler(x, y, z) - R;
                double got = field.HeightAt(x, y, z);
                worst = Math.Max(worst, Math.Abs(got - want));
            }
            Ok("and reads back the height it was given", worst < 60.0,
               "worst error " + worst.ToString("F1")
               + " m on a 2 km relief sampled at "
               + field.MetresPerTexel.ToString("F0")
               + " m a texel - a bilinear read of a smooth field");

            // A slope it knows the answer to: due east at the equator on a
            // field that varies as 900x - 300z.
            double dE, dN;
            field.Slope(1, 0, 0, 0, 0, 1, 0, 1, 0, 200.0, out dE, out dN);
            double wantE = -300.0 / R;
            Ok("the slope is a real gradient of the real surface",
               Math.Abs(dE - wantE) < Math.Abs(wantE) * 0.25,
               "got " + dE.ToString("E3") + " against " + wantE.ToString("E3")
               + " for a field that falls 300 m across a radian of longitude");
        }

        // ---- the cache --------------------------------------------------
        {
            var payload = field.ToBytes();
            long key = Store.Key("a planet", R, 1.0, 2.0);
            var file = Store.Wrap(HeightField.Kind, key, payload);
            byte[] back; string why;
            Ok("a cache file round-trips",
               Store.Unwrap(file, HeightField.Kind, key, out back, out why)
               && back.Length == payload.Length,
               (file.Length / 1024) + " KB");
            var restored = HeightField.FromBytes(back);
            bool same = restored != null && restored.Size == field.Size;
            if (same)
                for (int f = 0; f < HeightField.Faces && same; f++)
                    for (int i = 0; i < field.Data[f].Length && same; i++)
                        if (restored.Data[f][i] != field.Data[f][i]) same = false;
            Ok("and every texel survives it", same, "");

            Ok("a file built for a different planet is REFUSED",
               !Store.Unwrap(file, HeightField.Kind, key + 1, out back,
                             out why),
               why);
            Ok("and so is one built for a different thing entirely",
               !Store.Unwrap(file, Climatology.Kind, key, out back, out why),
               why);
            var torn = (byte[])file.Clone();
            torn[torn.Length / 2] ^= 0xFF;
            Ok("and a half-written one", !Store.Unwrap(torn,
                   HeightField.Kind, key, out back, out why), why);
            Ok("a file that is not ours is not parsed at all",
               !Store.Unwrap(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10,
                                          11, 12, 13, 14, 15, 16, 17, 18,
                                          19, 20, 21, 22, 23, 24, 25 },
                   HeightField.Kind, key, out back, out why), why);
        }

        // ---- what a mountain does ----------------------------------------
        {
            var air = Sounding.Standard(15.0, 11.0);
            double n = Orographic.BruntVaisala(air);
            Ok("the air's stiffness comes out of the sounding",
               n > 0.008 && n < 0.014,
               n.ToString("F4") + " /s; a standard troposphere is 0.011");

            Ok("the forcing is the wind up the slope and nothing else",
               Math.Abs(Orographic.UpslopeMs(10.0, 0.0, 0.1, 0.0) - 1.0) < 1e-12
               && Math.Abs(Orographic.UpslopeMs(0.0, 10.0, 0.1, 0.0)) < 1e-12,
               "a 10 m/s wind up a one-in-ten slope lifts at 1 m/s, which is"
               + " twenty times a front and two hundred times the mean"
               + " circulation");
            Ok("and it reverses on the far side",
               Orographic.UpslopeMs(10.0, 0.0, -0.1, 0.0) < 0.0,
               "which is the whole of why a lee slope is dry: the stratiform"
               + " scheme already returns nothing for sinking air");

            Ok("air goes over a small hill and around a big one",
               Orographic.OverFraction(Orographic.Froude(10.0, n, 200.0)) > 0.9
               && Orographic.OverFraction(Orographic.Froude(10.0, n, 4000.0))
                      < 0.15,
               "200 m: "
               + Orographic.OverFraction(Orographic.Froude(10.0, n, 200.0))
                   .ToString("F2") + " goes over; 4000 m: "
               + Orographic.OverFraction(Orographic.Froude(10.0, n, 4000.0))
                   .ToString("F2"));
            Ok("and the turn happens at a Froude number of one, where the"
               + " energy exactly matches",
               Math.Abs(Orographic.OverFraction(1.0) - 0.5) < 1e-12, "");

            Ok("the forced ascent reaches about a kilometre in an ordinary"
               + " wind", Orographic.VerticalScaleM(10.0, n, 300.0) > 700.0
               && Orographic.VerticalScaleM(10.0, n, 300.0) < 1300.0,
               Orographic.VerticalScaleM(10.0, n, 300.0).ToString("F0")
               + " m, which is U/N and the depth of an ordinary orographic"
               + " cloud");
            Ok("and at least as far as the barrier is high",
               Orographic.VerticalScaleM(10.0, n, 3000.0) >= 3000.0,
               "air going over a 3 km ridge is lifted 3 km whatever the wave"
               + " does");

            Ok("a slope can set convection off where a thermal cannot",
               Orographic.TriggerEnergyFromLift(n, 1000.0) > 40.0
               && Orographic.TriggerEnergyFromLift(n, 1000.0) < 90.0,
               Orographic.TriggerEnergyFromLift(n, 1000.0).ToString("F0")
               + " J/kg for a kilometre of climb, against the 85 J/kg of"
               + " inhibition a tropical sounding carries and the 3 J/kg a"
               + " thermal brings");
        }

        // ---- the walk upwind ------------------------------------------------
        {
            var moist = Sounding.Standard(15.0, 11.0);
            double peak = 1500.0, half = 8000.0, crest = 12000.0;
            Func<double, double> ridge = d =>
            {
                double x = d - crest;
                return peak / (1.0 + x * x / (half * half));
            };
            // Windward foot, crest and deep lee, all on the same ridge.
            Func<double, OroResult> at = here =>
            {
                Func<double, double> h = d => ridge(here - d);
                double slope = (ridge(here + 500.0) - ridge(here - 500.0))
                             / 1000.0;
                return Orographic.At(moist, 12.0, 0.0, slope, 0.0, peak, h,
                                     40000.0, 48);
            };
            var foot = at(0.0);
            var top = at(12000.0);
            var lee = at(24000.0);
            var deepLee = at(32000.0);

            Ok("flat ground changes nothing at all",
               Math.Abs(Orographic.At(moist, 12.0, 0.0, 0.0, 0.0, 0.0,
                            d => 0.0, 20000.0, 24).ArrivingTempC
                        - moist.SurfaceTemp) < 0.01,
               "a model with terrain in it must behave exactly as it did"
               + " without any where there is none");

            Ok("THE AIR RAINS ON THE WAY UP", lee.DryingRatio > 0.05,
               (lee.DryingRatio * 100).ToString("F0")
               + " per cent of its water gone by the far side, having climbed "
               + lee.ClimbM.ToString("F0")
               + " m; observed drying ratios over a barrier this size are"
               + " 10 to 40 per cent. At the crest itself it is only "
               + (top.DryingRatio * 100).ToString("F1")
               + " per cent, because the cloud there has only just formed and"
               + " the drops have not had time to fall.");
            Ok("and arrives in the lee WARMER than it would have been with no"
               + " hills in the way", deepLee.FoehnWarmingK > 0.5,
               "a foehn: " + deepLee.FoehnWarmingK.ToString("F1")
               + " K warmer, " + deepLee.ArrivingTempC.ToString("F1")
               + " C against " + foot.ArrivingTempC.ToString("F1")
               + " C at the windward foot");
            Ok("and DRIER", deepLee.ArrivingDewPointC
                   < foot.ArrivingDewPointC - 1.0,
               "dew point " + deepLee.ArrivingDewPointC.ToString("F1")
               + " C in the lee against "
               + foot.ArrivingDewPointC.ToString("F1") + " at the foot");
            Ok("the windward side is lifted and the lee side is not",
               foot.UpslopeMs > 0.0 && lee.UpslopeMs < 0.0,
               "+" + foot.UpslopeMs.ToString("F2") + " m/s against "
               + lee.UpslopeMs.ToString("F2"));
            Ok("high ground is COLD", top.ArrivingTempC
                   < foot.ArrivingTempC - 5.0,
               top.ArrivingTempC.ToString("F1") + " C at "
               + top.GroundM.ToString("F0") + " m against "
               + foot.ArrivingTempC.ToString("F1") + " C at "
               + foot.GroundM.ToString("F0")
               + " m - which is what puts snow on a mountain in a temperate"
               + " latitude, and the model had no way to do it before");
        }

        // ---- and it reaches the forecast --------------------------------------
        {
            var wind = WindProfile.Default(12.0, 0.0);
            var ctx = ForecastContext.Build(R, 7200.0, 22.0);
            var ridge = new Ridge();

            ctx.Terrain = new FlatTerrain();
            var flatAt0 = Forecast.At(0.0, 40.0, 0.0, 100.5, 0.0, double.NaN,
                              365.0, 23.44, wind, ctx);
            ctx.Terrain = ridge;
            var windward = Forecast.At(0.0, 40.0, -3.0 * Math.PI / 180.0,
                               100.5, 0.0, double.NaN, 365.0, 23.44, wind,
                               ctx);
            var leeward = Forecast.At(0.0, 40.0, 6.0 * Math.PI / 180.0,
                              100.5, 0.0, double.NaN, 365.0, 23.44, wind,
                              ctx);
            var summit = Forecast.At(0.0, 40.0, 0.0, 100.5, 0.0, double.NaN,
                             365.0, 23.44, wind, ctx);

            Ok("with no terrain the forecast is what it always was",
               flatAt0.GroundM == 0.0 && flatAt0.OrographicMs == 0.0, "");
            Ok("the ground lifts the air far harder than a front does",
               windward.OrographicMs
                   > 10.0 * Math.Abs(windward.WaveAscentMs),
               (windward.OrographicMs * 1000).ToString("F0")
               + " mm/s from the slope against "
               + (windward.WaveAscentMs * 1000).ToString("F1")
               + " from the wave; the mean circulation on this 60 km world is "
               + (windward.MeanAscentMs * 1000).ToString("F0")
               + " mm/s, which is the scale artefact the water budget caps");
            Ok("IT RAINS ON THE WINDWARD SLOPE AND NOT IN THE LEE",
               windward.RainMmPerHour > 0.0
               && leeward.RainMmPerHour < windward.RainMmPerHour * 0.2,
               windward.RainMmPerHour.ToString("F3") + " mm/h of "
               + Precipitation.Name(windward.Phase) + " at 1,000 m on the"
               + " windward side against "
               + leeward.RainMmPerHour.ToString("F3") + " in the lee");
            Ok("the lee is cloudier than nothing and clearer than the"
               + " windward side",
               leeward.CloudCover < windward.CloudCover,
               Report.Oktas(windward.CloudCover) + " windward, "
               + Report.Oktas(leeward.CloudCover) + " lee");
            Ok("and the summit is below freezing when the plain is not",
               summit.TempC < 0.0 && flatAt0.TempC > 5.0,
               summit.TempC.ToString("F1") + " C at "
               + summit.GroundM.ToString("F0") + " m against "
               + flatAt0.TempC.ToString("F1") + " C at sea level");
            // THE WATER BUDGET'S CAP MUST NOT TOUCH A MOUNTAIN. That cap
            // exists because the mean circulation's ascent scales as one over
            // the planet's radius and blows up on a small world. A slope is a
            // slope on any planet.
            var capped = ctx;
            capped.SupplyFactor = 1.0;
            var uncapped = Forecast.At(0.0, 40.0, -3.0 * Math.PI / 180.0,
                               100.5, 0.0, double.NaN, 365.0, 23.44, wind,
                               capped);
            Ok("and a mountain's rain is not cut by the budget cap that the"
               + " circulation needs",
               Math.Abs(uncapped.StratiformMmPerHour
                        - windward.StratiformMmPerHour)
                   < windward.StratiformMmPerHour * 0.2
               && ctx.SupplyFactor < 0.5,
               "with the cap at " + (ctx.SupplyFactor * 100).ToString("F0")
               + " per cent the slope still rains "
               + windward.StratiformMmPerHour.ToString("F3")
               + " mm/h against " + uncapped.StratiformMmPerHour.ToString("F3")
               + " with no cap at all: the deck is integrated once and its"
               + " rain attributed in proportion to the ascents that made it");

            Ok("the lee air has been through the mountains and says so",
               leeward.DryingRatio > 0.0,
               (leeward.DryingRatio * 100).ToString("F1")
               + " per cent of its water left on the far side");
        }

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " GROUND CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
