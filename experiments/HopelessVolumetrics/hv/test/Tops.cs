// Tops.cs - why a cloud field is not a slab.
using System;
using HopelessVolumetrics;

static class TopsTests
{
    static int pass = 0, fail = 0;
    static void Ok(string label, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Console.WriteLine(("  " + (ok ? "PASS" : "FAIL") + "  " + label)
                          + (detail.Length > 0 ? "   " + detail : ""));
    }

    static void Main()
    {
        Console.WriteLine("TOPS  overshoot, the entrainment interface, and the"
            + " spread of bases");

        // ---- the overshoot --------------------------------------------------
        {
            double w5 = CloudTop.OvershootM(5.0, 6.0);
            double w10 = CloudTop.OvershootM(10.0, 6.0);
            double w15 = CloudTop.OvershootM(15.0, 6.0);
            Ok("A STRONGER UPDRAFT PUNCHES FURTHER, as the square of its speed"
               + " - which is what makes the tops of a cumulus field lumpy"
               + " instead of level",
               Math.Abs(w10 / w5 - 4.0) < 1e-9
               && Math.Abs(w15 / w5 - 9.0) < 1e-9,
               w5.ToString("F0") + " m at 5 m/s, " + w10.ToString("F0")
               + " at 10, " + w15.ToString("F0") + " at 15, against a 6 K lid");
            Ok("a dying cell with no updraft left overshoots by nothing, so"
               + " the variation dies with the cell rather than being noise",
               CloudTop.OvershootM(0.0, 6.0) == 0.0, "");
            Ok("and a stronger lid stops the same updraft sooner",
               CloudTop.OvershootM(10.0, 12.0) < CloudTop.OvershootM(10.0, 6.0) * 0.6,
               CloudTop.OvershootM(10.0, 12.0).ToString("F0")
               + " m against a 12 K lid, "
               + CloudTop.OvershootM(10.0, 6.0).ToString("F0") + " m against 6 K");
            Ok("the magnitudes are the ones a sky shows: a fair-weather cell"
               + " bulges tens of metres, a vigorous one hundreds",
               w5 > 20.0 && w5 < 120.0 && w15 > 300.0 && w15 < 900.0,
               "5 m/s -> " + w5.ToString("F0") + " m, 15 m/s -> "
               + w15.ToString("F0") + " m");
        }

        // ---- the interface ---------------------------------------------------
        {
            double sc = CloudTop.InterfaceM(500.0);
            Ok("THE CLOUD TOP IS A LAYER, NOT A SURFACE, and its thickness"
               + " lands in the band aircraft measure through stratocumulus",
               sc >= 20.0 && sc <= 80.0,
               sc.ToString("F0") + " m for a 500 m deck; measured interfaces"
               + " are 20 to 80 m");
            Ok("and it scales with the deck, because the eddies doing the"
               + " mixing are the deck's own",
               CloudTop.InterfaceM(1500.0) > CloudTop.InterfaceM(500.0) * 2.9,
               CloudTop.InterfaceM(1500.0).ToString("F0")
               + " m for a 1500 m deck");
        }

        // ---- the base spread --------------------------------------------------
        {
            double spread = CloudTop.BaseSpreadM();
            Ok("BASES ARE SPREAD, NOT BLURRED: half a kelvin of dew point"
               + " across a field moves the condensation level sixty metres,"
               + " and each cloud's own base stays sharp",
               spread > 40.0 && spread < 100.0,
               spread.ToString("F0") + " m from 0.5 K, at "
               + CloudTop.LclMetresPerK.ToString("F0") + " m per K");
            Ok("a uniform airmass gives one base, which is why cumulus bases"
               + " look sawn off in the first place",
               CloudTop.BaseSpreadM(0.0) == 0.0, "");
        }

        // ---- the lid is not a plane either -----------------------------------
        {
            double spread = CloudTop.TopSpreadM(1540.0);
            Ok("THE CAPPING LID VARIES BY A TENTH OF ITS DEPTH, because mixed"
               + " ground heats unevenly and a boundary layer grows as the"
               + " square root of the heat it has taken - this is the term"
               + " that breaks the ceiling of a capped field",
               spread > 100.0 && spread < 200.0,
               spread.ToString("F0") + " m on a 1540 m lid, from 20 per cent"
               + " of flux variation over mixed ground");
            Ok("uniform ground gives a flat lid, which is why a sea-breeze"
               + " stratocumulus sheet really does look sawn off",
               CloudTop.TopSpreadM(1540.0, 0.0) == 0.0, "");
            Ok("and it dominates the overshoot for an ordinary capped deck,"
               + " where the updrafts are two or three metres a second",
               spread > CloudTop.OvershootM(2.5, 6.0) * 5.0,
               spread.ToString("F0") + " m of lid variation against "
               + CloudTop.OvershootM(2.5, 6.0).ToString("F0")
               + " m of overshoot at 2.5 m/s - and the overshoot takes over"
               + " when something climbs hard: at 15 m/s it is "
               + CloudTop.OvershootM(15.0, 6.0).ToString("F0") + " m");
        }

        // ---- the march has to contain what punches out of the deck -----------
        {
            double deckTop = 1540.0;
            double over = CloudTop.OvershootM(12.0, 6.0);
            double eil = CloudTop.InterfaceM(520.0);
            double march = CloudTop.MarchTopM(deckTop, over, eil,
                                              CloudTop.TopSpreadM(deckTop));
            Ok("AND THE RAYMARCH IS RAISED TO CONTAIN THEM - an overshooting"
               + " top the slab does not reach is clipped flat by the slab"
               + " instead of by the deck, which is the same bug one level up",
               march > deckTop + over && march > deckTop + 100.0,
               "deck top " + deckTop.ToString("F0") + " m, overshoot "
               + over.ToString("F0") + " m, interface " + eil.ToString("F0")
               + " m -> the march must reach " + march.ToString("F0") + " m");
        }

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " TOPS CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
