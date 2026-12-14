// StandCheck (v0.53.0): the stand generator's hooks on the real game assembly (no game running), and Core/StandGen's own rules. (saved test)
// T1 PatchAll takes; our patches sit on MyProceduralLogicalSector.ComputeRandomItemPosition (prefix), GetItemForPosition (postfix), ScanItems (probe).
// T2 every private game member StandItems reads exists (fields of the sector, the environment's ItemDensity and Items, the surface fields).
// T3 GetItemForPosition's first parameter is ref MySurfaceParams (the postfix writes the tree's sunk position back through it).
// T4 StandGen.Candidate: the first side^2 spots fill every grid cell once (no two spots in one cell), all inside -1..1, same on a rerun.
// T5 a first part of the spots (the game's coarse LOD, here 1/16) is spread over the sector: every quarter of it gets 15-35 %.
using System; using System.Collections.Generic; using System.Linq; using System.Reflection; using HarmonyLib;
using Sandbox.Game.WorldEnvironment; using Sandbox.Game.WorldEnvironment.Definitions;
class StandCheck {
  static int fail;
  static void Check(string what, bool ok, string detail = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + what + (detail.Length > 0 ? ": " + detail : "")); if (!ok) fail++; }
  static int Main() {
    var asm = typeof(HopelessBiosphere.Plugin).Assembly; var S = typeof(MyProceduralLogicalSector);
    try { new Harmony("stand.test").PatchAll(asm); Check("T1 PatchAll", true); } catch (Exception e) { Check("T1 PatchAll", false, e.Message); return 1; }
    Func<string, Patches> info = n => Harmony.GetPatchInfo(AccessTools.Method(S, n));
    var a = info("ComputeRandomItemPosition"); var b = info("GetItemForPosition"); var c = info("ScanItems");
    Check("T1 ComputeRandomItemPosition has our prefix", a != null && a.Prefixes.Any(p => p.PatchMethod.DeclaringType.FullName.Contains("StandItems")));
    Check("T1 GetItemForPosition has our postfix", b != null && b.Postfixes.Any(p => p.PatchMethod.DeclaringType.FullName.Contains("StandItems")));
    Check("T1 ScanItems has our time probe", c != null && c.Prefixes.Count > 0 && c.Postfixes.Count > 0);
    foreach (var f in new[] { "m_itemCountTotal", "m_seed", "m_basisX", "m_basisY", "m_environment", "m_candidates" }) Check("T2 sector field " + f, AccessTools.Field(S, f) != null);
    Check("T2 MyLogicalEnvironmentSectorBase.WorldPos", AccessTools.Field(typeof(MyLogicalEnvironmentSectorBase), "WorldPos") != null);
    Check("T2 MyWorldEnvironmentDefinition.ItemDensity + Items", AccessTools.Field(typeof(MyWorldEnvironmentDefinition), "ItemDensity") != null && AccessTools.Field(typeof(MyWorldEnvironmentDefinition), "Items") != null);
    foreach (var f in new[] { "Position", "Gravity", "Normal", "Material" }) Check("T2 MySurfaceParams." + f, AccessTools.Field(typeof(MySurfaceParams), f) != null);
    Check("T2 MyPlanetEnvironmentComponent.Planet (water rule)", AccessTools.Property(typeof(Sandbox.Game.Entities.Planet.MyPlanetEnvironmentComponent), "Planet") != null);
    Check("T2 MyLogicalEnvironmentSectorBase.Owner (water rule)", AccessTools.Property(typeof(MyLogicalEnvironmentSectorBase), "Owner") != null);
    var gp = AccessTools.Method(S, "GetItemForPosition").GetParameters();
    Check("T3 GetItemForPosition(ref MySurfaceParams, int)", gp.Length == 2 && gp[0].ParameterType == typeof(MySurfaceParams).MakeByRefType() && gp[1].ParameterType == typeof(int), string.Join(", ", gp.Select(p => p.ParameterType.Name)));
    // T4/T5 through the plugin's own StandGen (internal: reflection)
    var sg = asm.GetType("HopelessBiosphere.Core.StandGen"); var cand = sg.GetMethod("Candidate", BindingFlags.NonPublic | BindingFlags.Static);
    int side = 57, cells = side * side; var seen = new HashSet<int>(); bool inside = true, same = true; var first = new List<double[]>();
    for (int n = 0; n < cells; n++)
    {
      var args = new object[] { n, side, 12345, 0.0, 0.0 }; cand.Invoke(null, args); double u = (double)args[3], v = (double)args[4];
      var again = new object[] { n, side, 12345, 0.0, 0.0 }; cand.Invoke(null, again); if ((double)again[3] != u || (double)again[4] != v) same = false;
      if (u < -1 || u > 1 || v < -1 || v > 1) inside = false;
      int ci = Math.Min(side - 1, (int)((u + 1) / 2 * side)), cj = Math.Min(side - 1, (int)((v + 1) / 2 * side)); seen.Add(cj * side + ci);
      if (n < cells / 16) first.Add(new[] { u, v });
    }
    Check("T4 the first side^2 spots fill every cell once, inside -1..1, the same on a rerun", seen.Count == cells && inside && same, seen.Count + " of " + cells + " cells");
    var q = new int[4]; foreach (var p in first) q[(p[0] < 0 ? 0 : 1) + (p[1] < 0 ? 0 : 2)]++;
    Check("T5 the first 1/16 of the spots spread over the sector (each quarter 15-35 %)", q.All(x => x >= 0.15 * first.Count && x <= 0.35 * first.Count), string.Join(" ", q));
    Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail;
  }
}
