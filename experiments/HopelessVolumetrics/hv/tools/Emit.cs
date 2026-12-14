// Emit.cs - prints the shader defines the simulation produces, so the CPU
// reference renderer reads the SAME numbers the game gets instead of having
// them retyped into Python. Usage:
//   mono emit.exe <seaRadius> <surfaceTempC> <dewPointC> <windMs> <windRad>
//                 [maritime] [envLapse] [freeTropRh]
//
// envLapse and freeTropRh exist so the harness can ask for AIR THAT CAN RAISE
// A STORM. Sounding.Standard is the ICAO troposphere at 6.5 K/km with a dry
// free troposphere, and nothing convective grows in it: every storm define
// came out zero until these were addable. test/Storm.cs' own storm day is
// 7.0 K/km with the free troposphere at 55 per cent, so those are the
// defaults when a lapse is asked for at all.
using System;
using System.Globalization;
using HopelessVolumetrics;

static class Emit
{
    static double A(string[] a, int i, double dflt)
    {
        return i < a.Length
            ? double.Parse(a[i], CultureInfo.InvariantCulture) : dflt;
    }

    static int Main(string[] args)
    {
        double R = A(args, 0, 60000.0);
        double t = A(args, 1, 22.0);
        double td = A(args, 2, 14.0);
        double ws = A(args, 3, 11.0);
        double wd = A(args, 4, 0.7);
        bool maritime = args.Length > 5 && args[5] == "maritime";
        double lapse = A(args, 6, 0.0);
        double rh = A(args, 7, 0.55);

        Sounding s;
        if (lapse > 0.0)
        {
            s = Sounding.Airmass(t, td, lapse, 1800.0, 3.0,
                                 Parcel.OrdinaryTrigger,
                                 Parcel.TradeInversionThickness, -60.0,
                                 Const.P0, rh);
            Humidity.Equilibrium(ref s, 18000.0, 180, false);
        }
        else
        {
            s = Sounding.Standard(t, td);
        }
        var cp = CloudProfile.FromSounding(s, maritime);
        var wind = WindProfile.Default(ws, wd);

        // THE UPPER DECKS, which this tool used to leave out entirely.
        //
        // UpperCloud.ForPlanet lived in plugin/Layers.cs, next to Keen's API,
        // where this tool could not reach it - so every define it emitted had
        // HV_MID_BASE and HV_HIGH_BASE at zero and every frame the harness
        // rendered drew the LOW DECK ALONE. The disc whiteness was measured
        // that way and reported against a whole-Earth reference with all three
        // cloud families in it.
        UpperDeck mid, high;
        double lift;
        UpperCloud.ForPlanet(s, R, UpperCloud.DefaultUpperRh,
                             out mid, out high, out lift);
        // The storm this airmass would raise, if any. Storms.ForRender
        // returns Exists false for air that cannot carry one, which is most
        // air, and the defines then say HV_STORM 0.
        var storm = Storms.ForRender(s, maritime);
        var flash = Electrification.ForRender(s, storm, maritime);
        Console.Write(Defines.ToHlsl(R, cp, cp, wind, mid, high, storm, flash));
        Console.WriteLine("// base " + cp.BaseM.ToString("F0") + " m, top "
            + cp.TopM.ToString("F0") + " m, form " + cp.Cumuliform.ToString("F2")
            + ", vertical optical depth " + cp.VerticalOpticalDepth().ToString("F1"));
        Console.WriteLine("// peak lift " + lift.ToString("F0") + " m; mid "
            + mid.BaseM.ToString("F0") + ".." + mid.TopM.ToString("F0")
            + " m tau " + mid.OpticalDepth.ToString("F2") + "; high "
            + high.BaseM.ToString("F0") + ".." + high.TopM.ToString("F0")
            + " m tau " + high.OpticalDepth.ToString("F2"));
        return 0;
    }
}
