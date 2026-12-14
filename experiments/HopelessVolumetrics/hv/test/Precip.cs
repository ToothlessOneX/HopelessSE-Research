// Precip.cs - the half of the rain that is not a shower, the circulation that
// drives it, and what it is when it lands.
using System;
using System.Collections.Generic;
using HopelessVolumetrics;

static class PrecipTests
{
    static int pass = 0, fail = 0;

    static void Ok(string label, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Console.WriteLine(("  " + (ok ? "PASS" : "FAIL") + "  " + label)
                          + (detail.Length > 0 ? "   " + detail : ""));
    }

    const double Earth = 6371000.0, Small = 60000.0;

    static void Main()
    {
        Console.WriteLine("PRECIP  stratiform rain, the mean circulation and phase");

        // ---- the Bergeron process ------------------------------------------
        {
            double best = -1.0, bestT = 0.0;
            for (double t = 0.0; t >= -40.0; t -= 0.1)
            {
                double v = Stratiform.WbfDrivingHpa(t);
                if (v > best) { best = v; bestT = t; }
            }
            Ok("the Bergeron driving force peaks at -12 C", Math.Abs(bestT + 12.0) <= 0.5,
               "peak " + best.ToString("F4") + " hPa at " + bestT.ToString("F1")
               + " C; every cloud physics text names -12 and this is the"
               + " saturation curves themselves, not a number copied from one");
            Ok("and it is zero at the freezing point and positive below it",
               Stratiform.WbfDrivingHpa(0.0) == 0.0
               && Stratiform.WbfDrivingHpa(-1.0) > 0.0
               && Stratiform.WbfDrivingHpa(5.0) == 0.0, "");
            Ok("ice supersaturation at water saturation rises as it gets"
               + " colder",
               Stratiform.IceSupersaturation(-20.0)
                   > Stratiform.IceSupersaturation(-10.0)
               && Stratiform.IceSupersaturation(-10.0)
                   > Stratiform.IceSupersaturation(-2.0),
               "-2 C " + Stratiform.IceSupersaturation(-2.0).ToString("F3")
               + ", -20 C " + Stratiform.IceSupersaturation(-20.0).ToString("F3"));
        }

        // ---- the growth race ------------------------------------------------
        {
            double warm = Stratiform.CrystalGrowthSeconds(-3.0, 800.0);
            double cold = Stratiform.CrystalGrowthSeconds(-15.0, 700.0);
            Ok("a crystal grows to precipitation size in tens of minutes where"
               + " the Bergeron process is strongest",
               cold > 300.0 && cold < 3600.0,
               (cold / 60.0).ToString("F0") + " minutes at -15 C against "
               + (warm / 60.0).ToString("F0") + " at -3 C");
            Ok("and nothing grows at all above freezing",
               Stratiform.CrystalGrowthSeconds(2.0, 900.0)
                   > double.MaxValue * 0.5, "");
            Ok("snow falls at about a metre a second",
               Stratiform.SnowFallSpeed(0.002) > 0.7
               && Stratiform.SnowFallSpeed(0.002) < 1.1,
               Stratiform.SnowFallSpeed(0.002).ToString("F2")
               + " m/s for a 2 mm aggregate, Locatelli and Hobbs");
            Ok("the condensate is all liquid above freezing and all ice by -38",
               Stratiform.IceFraction(1.0) == 0.0
               && Stratiform.IceFraction(-40.0) == 1.0
               && Math.Abs(Stratiform.IceFraction(-15.0) - 0.5) < 0.12,
               "half frozen at -15 C: "
               + Stratiform.IceFraction(-15.0).ToString("F2"));
        }

        // ---- the deck itself --------------------------------------------------
        {
            var s = Sounding.Standard(5.0, 2.0);
            var r = Stratiform.At(s, 0.05, 0.0, false);
            Ok("a frontal deck lifted at 5 cm/s rains at the rate a real one"
               + " does", r.Present && r.CloudBaseMmPerHour > 0.05
               && r.CloudBaseMmPerHour < 3.0,
               r.CondensationMmPerHour.ToString("F2") + " mm/h condensed, "
               + r.CloudBaseMmPerHour.ToString("F2") + " mm/h out of the base,"
               + " efficiency " + r.Efficiency.ToString("F2")
               + "; observed nimbostratus rains 1 to 3 mm/h");
            Ok("and the efficiency is a RESULT, between a tenth and nine"
               + " tenths", r.Efficiency > 0.1 && r.Efficiency < 0.95,
               "no precipitation-efficiency constant exists in the file: it is"
               + " a growth time against a residence time");

            // A PARTICLE THAT FALLS FURTHER CONVERTS MORE, which is the
            // whole of the conversion: a growth time against a residence
            // time. Tested on the mechanism rather than on two decks, because
            // every deck in this model runs from its condensation level to
            // the tropopause - a capping inversion only exists where the air
            // is SINKING, and sinking air has no stratiform deck to cap.
            double tg = Stratiform.CrystalGrowthSeconds(-15.0, 600.0);
            double v = Stratiform.FallSpeed(-15.0);
            double shallow = 1.0 - Math.Exp(-(500.0 / v) / tg);
            double deep = 1.0 - Math.Exp(-(4000.0 / v) / tg);
            Ok("a crystal with four kilometres to fall converts far more than"
               + " one with five hundred metres",
               deep > 0.9 && shallow < 0.5 && deep > shallow * 2.0,
               "500 m gives " + shallow.ToString("F2") + " and 4000 m gives "
               + deep.ToString("F2") + " at -15 C");
            double warmTg = Stratiform.CrystalGrowthSeconds(-2.0, 800.0);
            Ok("and a crystal in the Bergeron zone grows several times faster"
               + " than one near freezing", warmTg > tg * 2.0,
               (tg / 60.0).ToString("F0") + " minutes at -15 C against "
               + (warmTg / 60.0).ToString("F0") + " at -2 C");

            var warmBase = Sounding.Standard(18.0, 15.0);
            var coldBase = Sounding.Standard(0.0, -3.0);
            Ok("a cold deck makes more of its precipitation as ice",
               Stratiform.At(coldBase, 0.05, 0.0, false).IceFraction
                   > Stratiform.At(warmBase, 0.05, 0.0, true).IceFraction,
               "base at 0 C: "
               + Stratiform.At(coldBase, 0.05, 0.0, false).IceFraction.ToString("F2")
               + " frozen; base at 18 C: "
               + Stratiform.At(warmBase, 0.05, 0.0, true).IceFraction.ToString("F2"));

            var dry = Sounding.Standard(15.0, 2.0);
            var d = Stratiform.At(dry, 0.05, 0.0, false);
            Ok("rain falling into dry air can arrive as nothing at all",
               d.CloudBaseMmPerHour > 0.1 && d.SurfaceMmPerHour < 0.05,
               d.CloudBaseMmPerHour.ToString("F2") + " mm/h leaves the base at "
               + d.BaseM.ToString("F0") + " m and "
               + d.SurfaceMmPerHour.ToString("F3")
               + " reaches the ground. That is virga.");

            Ok("sinking air makes no deck at all",
               !Stratiform.At(s, -0.05, 0.0, false).Present, "");
            Ok("and twice the ascent condenses twice as much",
               Math.Abs(Stratiform.At(s, 0.10, 0.0, false).CondensationMmPerHour
                   / Math.Max(r.CondensationMmPerHour, 1e-9) - 2.0) < 0.02,
               "the condensation is linear in the ascent, as rho w dq/dz is");
        }

        // ---- the mean circulation ---------------------------------------------
        Overturning.Cells cells = null;
        {
            var wind = WindProfile.Default(12.0, 0.0);
            var syn = Synoptic.Earthlike();
            syn.PlanetRadiusM = Earth; syn.DayLengthSeconds = 86400.0;
            Func<double, double> T = lat => 27.0 - 52.0
                * Math.Pow(Math.Sin(lat * Math.PI / 180.0), 2);
            cells = Overturning.Build(Earth, 0.0, syn, wind, T,
                        lat => 0.67, lat => 0.7, 10.0, 1000.0, 180, 32);

            double eq = Overturning.AscentAt(cells, 0.0);
            double sub = Overturning.AscentAt(cells, 30.0);
            double storm = Overturning.AscentAt(cells, 55.0);
            double pole = Overturning.AscentAt(cells, 85.0);
            Ok("THE THREE CELLS ARE THERE, out of a wind field derived for"
               + " something else",
               eq > 0.0 && sub < 0.0 && storm > 0.0 && pole < 0.0,
               "equator " + (eq * 1000).ToString("F2") + ", subtropics "
               + (sub * 1000).ToString("F2") + ", polar front "
               + (storm * 1000).ToString("F2") + ", pole "
               + (pole * 1000).ToString("F2")
               + " mm/s: rise, sink, rise, sink");
            Ok("and the equator rises at the few millimetres a second the ITCZ"
               + " does", eq * 1000.0 > 1.0 && eq * 1000.0 < 10.0,
               (eq * 1000).ToString("F2") + " mm/s against an observed 5 to 10"
               + " over a band a few degrees wide");
            Ok("the subtropical descent is where the deserts are",
               Math.Abs(Overturning.AscentAt(cells, 30.0))
                   > Math.Abs(Overturning.AscentAt(cells, 10.0)) * 0.5
               && Overturning.AscentAt(cells, 30.0) < 0.0,
               "30 degrees sinks at "
               + (-Overturning.AscentAt(cells, 30.0) * 1000).ToString("F2")
               + " mm/s");

            Ok("the poleward energy transport is the right size",
               cells.PeakTransportW / 1e15 > 2.0
               && cells.PeakTransportW / 1e15 < 8.0
               && Math.Abs(cells.PeakTransportLatDeg) > 25.0
               && Math.Abs(cells.PeakTransportLatDeg) < 55.0,
               (cells.PeakTransportW / 1e15).ToString("F2") + " PW at "
               + cells.PeakTransportLatDeg.ToString("F0")
               + " degrees, against Earth's 5.5 PW near 35 to 40");
            Ok("Budyko's longwave fit gives Earth back",
               Math.Abs(Overturning.OutgoingLongwave(14.0) - 239.0) < 10.0,
               Overturning.OutgoingLongwave(14.0).ToString("F0")
               + " W/m2 at Earth's mean 14 C; Earth radiates 239");
            Ok("ice brightens a cold planet",
               Overturning.SurfaceAlbedo(0.0, -20.0)
                   > Overturning.SurfaceAlbedo(0.0, 20.0) * 2.0,
               "land at -20 C reflects "
               + Overturning.SurfaceAlbedo(0.0, -20.0).ToString("F2")
               + " against " + Overturning.SurfaceAlbedo(0.0, 20.0).ToString("F2"));

            // The shapes.
            Ok("the mean circulation's ascent vanishes at the ground and at"
               + " the tropopause and peaks between",
               Overturning.MeanShape(0.0, 10000.0) == 0.0
               && Overturning.MeanShape(10000.0, 10000.0) == 0.0
               && Overturning.MeanShape(5000.0, 10000.0) > 0.99, "");
            Ok("and a front's does not - it is flat through the frontal zone",
               Overturning.WaveShape(2000.0, 10000.0, 1000.0) > 0.99
               && Overturning.WaveShape(4000.0, 10000.0, 1000.0) > 0.99
               && Overturning.WaveShape(300.0, 10000.0, 1000.0) < 0.4,
               "a front is a sloping surface and the air rides up it at the"
               + " same speed all the way; giving it the overturning's half"
               + " sine cost the storm track two thirds of its rain");
        }

        // ---- the water budget ---------------------------------------------------
        {
            var wind = WindProfile.Default(12.0, 0.0);
            var synS = Synoptic.Earthlike();
            synS.PlanetRadiusM = Small; synS.DayLengthSeconds = 7200.0;
            Func<double, double> T = lat => 27.0 - 52.0
                * Math.Pow(Math.Sin(lat * Math.PI / 180.0), 2);
            var small = Overturning.Build(Small, 0.0, synS, wind, T,
                            lat => 0.67, lat => 0.7, 10.0, 1000.0, 180, 32);
            double eqSmall = Overturning.AscentAt(small, 0.0);
            double eqEarth = Overturning.AscentAt(cells, 0.0);
            Ok("a planet a hundred times smaller converges a hundred times"
               + " harder", eqSmall / eqEarth > 50.0,
               (eqSmall * 1000).ToString("F0") + " mm/s against Earth's "
               + (eqEarth * 1000).ToString("F1")
               + ": the same winds over a hundredth of the distance");

            Func<double, Sounding> air = lat => Sounding.Standard(T(lat),
                T(lat) - 4.0);
            var bSmall = Overturning.Budget(small, air, lat => 2.7,
                             lat => true);
            var bEarth = Overturning.Budget(cells, air, lat => 2.7,
                             lat => true);
            Ok("and the water budget stops it raining the sea dry",
               bSmall.Capped && bSmall.Factor < 0.5,
               "it would have rained " + bSmall.MeanPrecipMmPerDay.ToString("F1")
               + " mm/day out of air that evaporates "
               + bSmall.MeanEvapMmPerDay.ToString("F1") + "; capped to "
               + (bSmall.Factor * 100).ToString("F0") + " per cent");
            Ok("while an Earthlike is nowhere near the ceiling and is left"
               + " alone", !bEarth.Capped && bEarth.Factor == 1.0,
               bEarth.MeanPrecipMmPerDay.ToString("F2")
               + " mm/day of large-scale rain against a supply of "
               + bEarth.MeanEvapMmPerDay.ToString("F1")
               + ": the cap only ever acts downwards and here it does not act");
        }

        // ---- the wet bulb and what falls -----------------------------------------
        {
            Ok("the wet bulb is solved, not guessed",
               Math.Abs(Thermo.WetBulb(20.0, 10.0, 1000.0) - 14.1) < 0.3
               && Math.Abs(Thermo.WetBulb(30.0, 10.0, 1000.0) - 17.7) < 0.4,
               "20/10 gives " + Thermo.WetBulb(20.0, 10.0, 1000.0).ToString("F2")
               + " and 30/10 gives "
               + Thermo.WetBulb(30.0, 10.0, 1000.0).ToString("F2")
               + ", against 14.1 and 17.7 in the psychrometric tables");
            Ok("and saturated air has no wet-bulb depression at all",
               Math.Abs(Thermo.WetBulb(15.0, 15.0, 1000.0) - 15.0) < 1e-6, "");

            Ok("a flake survives two to three hundred metres of air a degree"
               + " above freezing",
               Precipitation.MeltDistanceM(1.0) > 180.0
               && Precipitation.MeltDistanceM(1.0) < 350.0,
               Precipitation.MeltDistanceM(1.0).ToString("F0")
               + " m, which is the number every winter forecast rule of thumb"
               + " quotes, out of a heat balance rather than out of the rule");
            Ok("and a tenth of that in air eight degrees above it",
               Precipitation.MeltDistanceM(8.0)
                   < Precipitation.MeltDistanceM(1.0) / 6.0,
               Precipitation.MeltDistanceM(8.0).ToString("F0") + " m");
            Ok("a drop needs the better part of a kilometre to refreeze",
               Precipitation.RefreezeDistanceM(5.0, 2.0) > 400.0
               && Precipitation.RefreezeDistanceM(5.0, 2.0) < 2000.0,
               Precipitation.RefreezeDistanceM(5.0, 2.0).ToString("F0")
               + " m at five degrees below zero, which is why a shallow cold"
               + " layer gives freezing rain instead of ice pellets");
            Ok("snow piles up deepest when it is made near -15 C",
               Precipitation.SnowRatio(-15.0) > Precipitation.SnowRatio(-2.0)
               && Precipitation.SnowRatio(-15.0) > Precipitation.SnowRatio(-30.0)
               && Precipitation.SnowRatio(-5.0) > 9.0
               && Precipitation.SnowRatio(-5.0) < 14.0,
               "-5 C gives " + Precipitation.SnowRatio(-5.0).ToString("F1")
               + ":1 and -15 C gives "
               + Precipitation.SnowRatio(-15.0).ToString("F1")
               + ":1; the ten to one everyone quotes is the -5 value");

            // THE CASE THE OLD RULE GOT WRONG.
            var dryCold = Sounding.Airmass(4.0, -6.0, 0.0065, 1500.0, 4.0);
            var wetMild = Sounding.Airmass(2.0, 1.0, 0.0065, 1500.0, 4.0);
            var p1 = Precipitation.Decide(dryCold, 900.0, 2.0, -20.0);
            var p2 = Precipitation.Decide(wetMild, 900.0, 2.0, -20.0);
            Ok("IT SNOWS AT FOUR DEGREES when the air is dry enough",
               p1.Phase == Phase.Snow,
               "surface 4.0 C, dew point -6.0, wet bulb "
               + p1.SurfaceWetBulbC.ToString("F2")
               + ": " + p1.Why + ". The old rule looked at the dry bulb and"
               + " called this rain.");
            Ok("and it does not at two, when the air is saturated",
               p2.Phase != Phase.Snow,
               "surface 2.0 C, wet bulb "
               + p2.SurfaceWetBulbC.ToString("F2") + ": "
               + Precipitation.Name(p2.Phase) + ", " + p2.Why);

            var cold = Sounding.Airmass(-4.0, -8.0, 0.0065, 1200.0, 4.0);
            Ok("a cold column snows", Precipitation.Decide(cold, 900.0, 2.0,
                   -20.0).Phase == Phase.Snow, "");
            var warmCloud = Sounding.Airmass(-2.0, -3.0, 0.0065, 1200.0, 4.0);
            var fz = Precipitation.Decide(warmCloud, 600.0, 1.0, -2.0);
            Ok("but a cloud whose top never froze cannot snow whatever the"
               + " ground is doing", fz.Phase == Phase.FreezingRain
               || fz.Phase == Phase.FreezingDrizzle,
               "cloud top -2 C over a surface at -2 C gives "
               + Precipitation.Name(fz.Phase) + ": " + fz.Why);
        }

        // ---- naming the weather ----------------------------------------------------
        {
            Ok("visibility in rain comes out of the drop spectrum",
               WeatherTypes.RainVisibilityM(1.0) > 8000.0
               && WeatherTypes.RainVisibilityM(1.0) < 14000.0
               && WeatherTypes.RainVisibilityM(25.0) > 900.0
               && WeatherTypes.RainVisibilityM(25.0) < 2200.0,
               "1 mm/h gives "
               + (WeatherTypes.RainVisibilityM(1.0) / 1000).ToString("F1")
               + " km and 25 mm/h gives "
               + (WeatherTypes.RainVisibilityM(25.0) / 1000).ToString("F1")
               + " km: Marshall-Palmer through Koschmieder, not a visibility"
               + " fit");
            Ok("and snow blinds you where the same water as rain does not",
               WeatherTypes.SnowVisibilityM(1.0)
                   < WeatherTypes.RainVisibilityM(1.0) / 10.0,
               WeatherTypes.SnowVisibilityM(1.0).ToString("F0")
               + " m of visibility in snow against "
               + (WeatherTypes.RainVisibilityM(1.0) / 1000).ToString("F0")
               + " km in rain at the same millimetre an hour");
            Ok("fog is a few hundred metres", 
               WeatherTypes.FogVisibilityFrom(1e-4, 1e-5) > 150.0
               && WeatherTypes.FogVisibilityFrom(1e-4, 1e-5) < 500.0,
               WeatherTypes.FogVisibilityFrom(1e-4, 1e-5).ToString("F0")
               + " m at a tenth of a gram a cubic metre");

            Ok("the biggest hailstone is the one the updraft can hold up",
               WeatherTypes.MaxHailDiameterM(30.0, 0.9) * 1000 > 25.0
               && WeatherTypes.MaxHailDiameterM(30.0, 0.9) * 1000 < 50.0
               && WeatherTypes.MaxHailDiameterM(50.0, 0.9) * 1000 > 80.0,
               "a 30 m/s updraft holds "
               + (WeatherTypes.MaxHailDiameterM(30.0, 0.9) * 1000).ToString("F0")
               + " mm and a 50 m/s updraft holds "
               + (WeatherTypes.MaxHailDiameterM(50.0, 0.9) * 1000).ToString("F0")
               + " mm: golf balls and the ones that make the news");
            Ok("and it goes as the SQUARE of the updraft, which is the force"
               + " balance and not a curve",
               Math.Abs(WeatherTypes.MaxHailDiameterM(40.0, 0.9)
                   / WeatherTypes.MaxHailDiameterM(20.0, 0.9) - 4.0) < 1e-6, "");

            Ok("sand starts moving at about six metres a second",
               WeatherTypes.DustThresholdWindMs() > 4.5
               && WeatherTypes.DustThresholdWindMs() < 7.5,
               WeatherTypes.DustThresholdWindMs().ToString("F2")
               + " m/s: Bagnold's threshold friction velocity carried down the"
               + " log profile");
            Ok("and nothing lifts below it",
               WeatherTypes.DustLoad(4.0, 1.0) == 0.0
               && WeatherTypes.DustLoad(15.0, 1.0) > 0.5
               && WeatherTypes.DustLoad(15.0, 0.0) == 0.0,
               "wet ground lifts nothing at any speed");

            // The precedence.
            var s = Sounding.Airmass(25.0, 20.0, 0.0075, 2000.0, 2.0);
            var storm = WeatherTypes.Assess(s, 1.0, 800.0, -40.0, 12.0, 8.0,
                            4.0, 35.0, 0.0);
            Ok("a thunderstorm is a thunderstorm even though it is also"
               + " raining hard",
               storm.Kind == WeatherKind.SevereThunderstorm
               || storm.Kind == WeatherKind.Hail,
               WeatherTypes.Name(storm.Kind) + ", hail "
               + (storm.HailDiameterM * 1000).ToString("F0") + " mm");
            var snowy = Sounding.Airmass(-6.0, -9.0, 0.0065, 1000.0, 4.0);
            var bliz = WeatherTypes.Assess(snowy, 1.0, 400.0, -25.0, 2.0, 20.0,
                           0.0, 0.0, 0.0);
            Ok("and a blizzard is not just heavy snow - it is snow plus wind",
               bliz.Kind == WeatherKind.Blizzard,
               WeatherTypes.Name(bliz.Kind) + ": " + bliz.Why);
            var calmSnow = WeatherTypes.Assess(snowy, 1.0, 400.0, -25.0, 2.0,
                               4.0, 0.0, 0.0, 0.0);
            Ok("the same snow without the wind is not",
               calmSnow.Kind != WeatherKind.Blizzard,
               WeatherTypes.Name(calmSnow.Kind) + ", piling up at "
               + calmSnow.SnowDepthMmPerHour.ToString("F1") + " mm/h of depth"
               + " from " + calmSnow.RateMmPerHour.ToString("F1")
               + " mm/h of water");
            Ok("snow is reported as DEPTH as well as water",
               calmSnow.SnowDepthMmPerHour > calmSnow.RateMmPerHour * 5.0,
               "a world that wants to put some on the ground needs the depth");
        }

        // ---- and it reaches the forecast ---------------------------------------------
        {
            var wind = WindProfile.Default(12.0, 0.0);
            var ctx = ForecastContext.Build(Small, 7200.0, 22.0);
            Ok("the forecast knows about the mean circulation", ctx.Cells != null,
               ctx.Cells != null ? ctx.Cells.N + " latitude bands" : "none");

            bool anySnow = false, anyStrat = false;
            string snowWhere = "";
            for (double lat = -75.0; lat <= 75.0; lat += 15.0)
                for (double doy = 15.0; doy < 366.0; doy += 90.0)
                {
                    var o = Forecast.At(0.0, lat, 0.7, doy + 0.5, 0.0,
                                double.NaN, 365.0, 23.44, wind, ctx);
                    if (o.StratiformMmPerHour > 0.0) anyStrat = true;
                    if (o.Phase == Phase.Snow && o.RainMmPerHour > 0.0)
                    {
                        anySnow = true;
                        if (snowWhere.Length == 0)
                            snowWhere = "lat " + lat.ToString("F0") + " on day "
                                + doy.ToString("F0") + ", "
                                + o.TempC.ToString("F1") + " C, "
                                + o.SnowDepthMmPerHour.ToString("F1")
                                + " mm/h of depth";
                    }
                }
            Ok("A FRONTAL OVERCAST CAN NOW RAIN", anyStrat,
               "which it could not before: the model's own caveat used to read"
               + " 'the overcast is real and it is FRONTAL; the model draws it"
               + " and cannot rain it out'");
            Ok("AND IT SNOWS", anySnow, snowWhere);
        }

        // ---- speaking the game's language --------------------------------
        {
            var rain = GameWeather.Names(WeatherKind.HeavyRain, 0.8,
                           WeatherFamily.Earthlike);
            var snow = GameWeather.Names(WeatherKind.Blizzard, 0.9,
                           WeatherFamily.Earthlike);
            var mars = GameWeather.Names(WeatherKind.Rain, 0.6,
                           WeatherFamily.Mars);
            var alien = GameWeather.Names(WeatherKind.Thunderstorm, 0.8,
                            WeatherFamily.Alien);
            Ok("every weather the model can name maps to an effect the game"
               + " ships", rain.Count > 0 && snow.Count > 0 && mars.Count > 0
               && alien.Count > 0,
               "heavy rain -> " + rain[0] + ", blizzard -> " + snow[0]
               + ", rain on Mars -> " + mars[0] + ", alien storm -> "
               + alien[0]);

            bool allNamed = true; string missing = "";
            foreach (WeatherKind k in Enum.GetValues(typeof(WeatherKind)))
            {
                if (k == WeatherKind.Clear || k == WeatherKind.Cloudy
                    || k == WeatherKind.Overcast) continue;
                if (GameWeather.Names(k, 0.7, WeatherFamily.Earthlike).Count == 0)
                { allNamed = false; missing = WeatherTypes.Name(k); }
            }
            Ok("and none of them falls through with nothing to show",
               allNamed, allNamed ? "a clear sky is the one that correctly has"
                   + " no effect at all" : WeatherTypes.Name(WeatherKind.Clear)
                   + " aside, " + missing + " has none");

            Ok("a clear sky is no effect rather than a gentle one",
               GameWeather.Names(WeatherKind.Clear, 0.1,
                   WeatherFamily.Earthlike).Count == 0, "");

            var known = new HashSet<string>(new string[] {
                "ColdFront","ExtremeCold","HeatWave","ExtremeHeat","LowWinds",
                "HighWinds","FogLight","FogHeavy","RainLight","RainHeavy",
                "ThunderstormLight","ThunderstormHeavy","Hailstorm",
                "SnowLight","SnowHeavy","Dust","SandStormLight",
                "SandStormHeavy","MarsStormLight","MarsStormHeavy","MarsSnow",
                "AlienFogLight","AlienFogHeavy","AlienRainLight",
                "AlienRainHeavy","AlienThunderstormLight",
                "AlienThunderstormHeavy","AlienSandStormLight",
                "AlienSandStormHeavy","AlienHeatWave","AlienExtremeHeat",
                "ElectricStorm" });
            bool real = true; string bad = "";
            foreach (WeatherFamily fam in Enum.GetValues(typeof(WeatherFamily)))
                foreach (WeatherKind k in Enum.GetValues(typeof(WeatherKind)))
                    foreach (var n in GameWeather.Names(k, 0.8, fam))
                        if (!known.Contains(n)) { real = false; bad = n; }
            Ok("EVERY NAME IT CAN EMIT IS ONE THE GAME REALLY DEFINES",
               real, real ? "checked against the 32 subtypes in"
                   + " Content/Data/WeatherEffects.sbc, read off disk"
                   : "'" + bad + "' is not a weather this game has");

            Ok("a heavier version is offered first and a lighter one kept as"
               + " a fallback",
               GameWeather.Names(WeatherKind.Rain, 0.9,
                   WeatherFamily.Earthlike)[0] == "RainHeavy"
               && GameWeather.Names(WeatherKind.Rain, 0.1,
                   WeatherFamily.Earthlike)[0] == "RainLight", "");

            double big = GameWeather.SystemSeconds(6371000.0, 20.0, 5);
            double small = GameWeather.SystemSeconds(60000.0, 20.0, 5);
            Ok("a weather system lasts as long as it takes to pass",
               big > small && small >= 60.0 && big <= 21600.0
               && small < 21600.0,
               "an Earthlike " + (big / 60.0).ToString("F0")
               + " minutes against a 60 km world's "
               + (small / 60.0).ToString("F0")
               + "; the Earthlike is at the six-hour clamp and the small"
               + " world is not");
            Ok("and it covers an area a player can be inside of",
               GameWeather.SystemRadiusM(60000.0, 5) >= 2000.0
               && GameWeather.SystemRadiusM(6371000.0, 5) <= 60000.0,
               GameWeather.SystemRadiusM(60000.0, 5).ToString("F0")
               + " m on a 60 km world");

            Ok("a planet with no air gets no weather",
               GameWeather.FamilyOf("EarthLike", false)
                   == WeatherFamily.Barren
               && GameWeather.FamilyOf("Mars", true) == WeatherFamily.Mars
               && GameWeather.FamilyOf("Alien", true) == WeatherFamily.Alien,
               "");
        }

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " PRECIPITATION CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
