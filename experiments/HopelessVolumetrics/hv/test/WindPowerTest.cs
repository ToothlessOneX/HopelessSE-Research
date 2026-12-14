// WindPowerTest.cs - the wind turbine, as the GAME receives it.
//
// The first thing in this project with a gameplay consequence rather than a
// visual one, so the checks are about what a player would notice: does a
// typical day produce what it produces today, does a calm cost power, does a
// gust front pay, and can this plugin ever brown out a base by accident.
using System;
using HopelessVolumetrics;

static class WindPowerTest
{
    static int pass, fail;

    static void Ok(string what, bool cond, string detail)
    {
        if (cond) { pass++; Console.WriteLine("  PASS  " + what + "   " + detail); }
        else { fail++; Console.WriteLine("  FAIL  " + what + "   " + detail); }
    }

    static void Range(string what, double v, double lo, double hi, string unit)
    {
        Ok(what, v >= lo && v <= hi,
           v.ToString("F2") + unit + " in " + lo.ToString("F2") + ".."
             + hi.ToString("F2") + unit);
    }

    static void Main()
    {
        Console.WriteLine("WIND TURBINES, AS THE GAME RECEIVES THEM");

        var syn = Synoptic.Earthlike();
        var wind = WindProfile.Default(11.0, 0.7);
        double h = WeatherField.AnemometerHeightM;
        double typical = WindPower.TypicalSurfaceSpeed(wind, syn, h);
        double mean = WindPower.MeanSurfaceSpeed(wind, syn, h);

        Range("the planet has a typical surface wind, and it is a wind speed",
              typical, 0.5, 30.0, " m/s");

        // SAMPLED BY AREA, and this check exists because getting it wrong
        // once produced a design decision out of nothing. A diagnostic
        // sampling uniformly in LATITUDE over-weights the poles and reported
        // the median at 0.66 of the mean - an apparent skew that would have
        // cost a typical turbine a third of its output, and which is not in
        // the field at all. On an equal-area sample the two agree.
        Ok("the typical place and the average one agree, so the sampling is "
           + "by AREA and not by latitude",
           Math.Abs(typical / mean - 1.0) < 0.15,
           "median " + typical.ToString("F2") + " m/s against mean "
             + mean.ToString("F2") + " m/s, ratio "
             + (typical / mean).ToString("F3"));

        // THE CALIBRATION. A typical day must produce exactly what the game
        // produces today, or this plugin changes every existing base's power
        // budget the moment it loads.
        double stock = WindPower.StockSpeed(1.0, WindPower.StockMaxWindSpeed);
        double atMean = WindPower.TurbineSpeed(typical, typical, 1.0,
                                                WindPower.StockMaxWindSpeed);
        Ok("AT THE PLANET'S MEAN WIND A TURBINE PRODUCES EXACTLY WHAT IT DOES "
           + "TODAY", Math.Abs(atMean - stock) < 1e-9,
           atMean.ToString("F2") + " against the stock " + stock.ToString("F2"));

        // And the variation a player would actually feel.
        double calm = WindPower.TurbineSpeed(typical * 0.35, typical, 1.0,
                                              WindPower.StockMaxWindSpeed);
        double gust = WindPower.TurbineSpeed(typical * 1.6, typical, 1.0,
                                              WindPower.StockMaxWindSpeed);
        Ok("a calm costs power", calm < stock * 0.5,
           calm.ToString("F1") + " against " + stock.ToString("F1"));
        Ok("and a gust front pays", gust > stock * 1.4,
           gust.ToString("F1") + " against " + stock.ToString("F1"));

        // THE PROMISE TO THE PLAYER: this cannot run away.
        double absurd = WindPower.TurbineSpeed(typical * 50.0, typical, 1.0,
                                                WindPower.StockMaxWindSpeed);
        Ok("and nothing the weather does can drive a turbine past the ceiling",
           Math.Abs(absurd - stock * WindPower.Ceiling) < 1e-9,
           absurd.ToString("F1") + " = " + WindPower.Ceiling.ToString("F1")
             + "x stock");

        // THE ALTITUDE BEHAVIOUR PLAYERS ALREADY KNOW IS UNCHANGED. The stock
        // model's one correct instinct is that thin air carries less power,
        // and the patch keeps it.
        double low = WindPower.TurbineSpeed(typical, typical, 1.0,
                                             WindPower.StockMaxWindSpeed);
        double high = WindPower.TurbineSpeed(typical, typical, 0.35,
                                              WindPower.StockMaxWindSpeed);
        Ok("air density still matters, so a turbine up a mountain still loses",
           Math.Abs(high / low - 0.35) < 1e-9,
           high.ToString("F1") + " against " + low.ToString("F1")
             + " at 35 per cent density");

        // SAFETY. A plugin that zeroes a base's power because a float went bad
        // is worse than a plugin that does nothing.
        Ok("a simulation that cannot answer degrades to the stock value, "
           + "never to zero",
           WindPower.TurbineSpeed(double.NaN, typical, 1.0, 80.0) == stock
             && WindPower.TurbineSpeed(5.0, 0.0, 1.0, 80.0) == stock
             && WindPower.TurbineSpeed(double.PositiveInfinity, typical, 1.0, 80.0)
                  == stock,
           "NaN, no mean and infinity all return " + stock.ToString("F1"));

        Ok("and a turbine in vacuum still gets nothing",
           WindPower.TurbineSpeed(typical, typical, 0.0, 80.0) == 0.0, "0.0");

        // THE POINT OF THE WHOLE EXERCISE: the wind must actually VARY with
        // place and time, or this is a more expensive way to return a
        // constant. The stock model varies with altitude only.
        double w1 = wind.SpeedAtPoint(syn, 5.0, 0.0, h);
        double w2 = wind.SpeedAtPoint(syn, 55.0, 0.0, h);
        double w3 = wind.SpeedAtPoint(syn, 55.0, 2.0, h);
        Ok("THE WIND VARIES WITH LATITUDE, which the stock model cannot",
           Math.Abs(w1 - w2) > 0.1,
           "equator " + w1.ToString("F1") + " m/s against 55 N "
             + w2.ToString("F1") + " m/s");
        Ok("and with longitude, so a player can site a turbine somewhere "
           + "better",
           Math.Abs(w2 - w3) > 0.05,
           "two places at 55 N: " + w2.ToString("F1") + " and "
             + w3.ToString("F1") + " m/s");

        // The spread across the planet, which is what siting is worth.
        double lo = 1e9, hi = -1e9;
        for (int i = 0; i < 37; i++)
        {
            double lat = -90.0 + 180.0 * i / 36.0;
            for (int j = 0; j < 24; j++)
            {
                double s = wind.SpeedAtPoint(syn, lat, -Math.PI + 2.0 * Math.PI * j / 24.0, h);
                if (s < lo) lo = s;
                if (s > hi) hi = s;
            }
        }
        Ok("and the planet has windy places and sheltered ones",
           hi > lo * 1.5,
           lo.ToString("F1") + " to " + hi.ToString("F1") + " m/s, a factor of "
             + (hi / Math.Max(lo, 1e-9)).ToString("F1"));

        double bestOut = WindPower.TurbineSpeed(hi, typical, 1.0, 80.0);
        double worstOut = WindPower.TurbineSpeed(lo, typical, 1.0, 80.0);
        // AND NOWHERE IS A TRAP. A stagnation point in a smooth static field
        // is a permanent dead zone, which is not a difficulty but a base that
        // can never make power from wind. The Beaufort calm floor stops it.
        Ok("the worst place on the planet still makes SOME power, so no base "
           + "is a dead loss", worstOut > 0.0,
           worstOut.ToString("F1") + " of a stock " + stock.ToString("F0")
             + ", from a measured wind of " + lo.ToString("F2") + " m/s");

        Ok("WHICH IS WORTH SOMETHING: siting a turbine well against badly",
           bestOut > worstOut * 1.5,
           worstOut.ToString("F0") + " against " + bestOut.ToString("F0")
             + " of a stock " + stock.ToString("F0"));

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " WINDPOWER CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
