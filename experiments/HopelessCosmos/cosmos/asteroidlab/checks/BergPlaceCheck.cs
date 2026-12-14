// BergPlaceCheck.cs (2026-11-07): Cosmos's iceberg placement (CosmosIcebergs) handed to the OWNER'S GENERATOR, offline: every placed berg up
// to MAXSIZE is made by Hopeless Waters' own Iceberg.Make(seed, IceSize, IceShape) (the DLL given), and its MEASURED draft is set against the
// sea depth where it was placed: a drifting berg must clear the bottom, a grounded one must reach it. Also the enum orders. Read-only use of
// Waters. usage: mono BergPlaceCheck.exe <seed> [max class: Small|Medium|Large] [max bergs]
// build (from this folder; W = a built HopelessWaters.dll, G = the game DLLs, F = /usr/lib/mono/4.8-api):
//   cp $W HopelessWaters.dll; mcs -nologo -nostdlib -optimize+ -r:$G/netstandard.dll -r:$F/mscorlib.dll -r:$F/System.dll -r:$F/System.Core.dll
//     -r:$F/System.Xml.dll -r:$F/Facades/netstandard.dll -r:$G/VRage.Game.dll -r:$G/VRage.Math.dll -r:$G/VRage.Library.dll -r:$G/VRage.dll
//     -r:$G/Sandbox.Game.dll -r:$G/VRage.NativeWrapper.dll -r:HopelessWaters.dll -langversion:7 -out:BergPlaceCheck.exe BergPlaceCheck.cs
//     ../PlanetPlan.cs ../PlanClimate.cs ../PlanRivers.cs ../CosmosGround.cs ../CosmosCaves.cs ../CosmosCommon.cs ../CosmosIcebergs.cs
//     ../TerrainRefine.cs ../TerrainTiles.cs -define:COSMOS_PLUGIN ../../../biosphere/Core/LandCover.cs ../../../biosphere/Core/WhittakerTable.cs
//     ../../../biosphere/Core/SeabedPlan.cs
//   run: MONO_PATH=$G:. mono BergPlaceCheck.exe 3 Medium 60
using System; using System.Collections.Generic; using System.Diagnostics; using HopelessWorlds; using VRageMath;
static class BergPlaceCheck
{
    static int Main(string[] a)
    {
        int seed = int.Parse(a[0]); var maxC = a.Length > 1 ? (IceSize)Enum.Parse(typeof(IceSize), a[1]) : IceSize.Medium; int maxN = a.Length > 2 ? int.Parse(a[2]) : 60;
        int bad = 0;
        for (int k = 0; k < 6; k++) { if (((IceSize)k).ToString() != ((CosmosIcebergs.Size)k).ToString()) { Console.WriteLine("ENUM IceSize " + k + " differs"); bad++; } if (((IceShape)k).ToString() != ((CosmosIcebergs.Shape)k).ToString()) { Console.WriteLine("ENUM IceShape " + k + " differs"); bad++; } }
        var P = CosmosPlanet.Make(120, seed); var r = CosmosIcebergs.Plan(P, seed); Console.WriteLine(r.Note);
        int made = 0, okFloat = 0, okGround = 0, keelLow = 0; double worstRatio = 0; var sw = Stopwatch.StartNew();
        foreach (var b in r.Bergs)
        {
            if (b.Giant || b.Class > (CosmosIcebergs.Size)maxC) continue; if (made >= maxN) break;
            var body = Iceberg.Make(b.Seed, (IceSize)b.Class, (IceShape)b.Shape); made++;
            double depth = -P.H[P.G.CellOf(b.Dir)], planned = CosmosIcebergs.Keel(b.Class, b.Shape);
            if (body.Draft > planned) { keelLow++; worstRatio = Math.Max(worstRatio, body.Draft / planned); }
            if (b.Grounded) { if (depth <= Math.Max(body.Draft, planned)) okGround++; } else if (depth > body.Draft) okFloat++;
            if (made <= 12) Console.WriteLine("  " + b.Class + " " + b.Shape + " seed " + b.Seed + (b.Grounded ? " AGROUND" : " afloat") + ": generator draft " + body.Draft.ToString("0.0") + " m (planned keel " + planned.ToString("0") + "), sea " + depth.ToString("0") + " m; " + body.Describe());
        }
        int grounded = 0; foreach (var b in r.Bergs) if (b.Grounded) grounded++;
        Console.WriteLine("BERGPLACECHECK seed " + seed + ": " + made + " bergs made by Iceberg.Make in " + (sw.ElapsedMilliseconds / 1000.0).ToString("0.0") + " s; afloat clear of the bottom " + okFloat + ", aground where the sea is shallower than the keel " + okGround + "; generator draft deeper than the planned keel: " + keelLow + (keelLow > 0 ? " (worst x" + worstRatio.ToString("0.00") + ")" : "") + "; enum mismatches " + bad);
        return bad > 0 ? 1 : 0;
    }
}
