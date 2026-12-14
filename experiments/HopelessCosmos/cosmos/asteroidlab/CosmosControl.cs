// CosmosControl.cs (2026-11-08). HOPELESS COSMOS: THE PROCESS FIELDS -- the tiles' process settings per plan cell (368 m), GENERATED from the
// planet itself, never set by hand. The Overlord: "we are building a generator. not an editor ... it should be able to do this by itself".
//   U      rock uplift, m/yr: the plan's own uplift field (PlanetPlan: from the plate boundaries, up to UPLIFT_MAX 5 mm/yr), the same field
//          PlanRivers ran against erosion to make the plan's mountains -- so the tiles run the same balance below the plan's scale
//   K      a multiplier on TerrainRefine.K (1 until the generated geology: rock strength by rock type, Stock & Montgomery 1999)
//   Kd     a multiplier on TerrainRefine.Kd (1 until the generated geology/climate: Fernandes & Dietrich 1997)
// TerrainTiles keys each tile by the values of the cells it reads, so a change in the generated fields rebuilds only the tiles it touches.
// TILE_UPLIFT (env COSMOS_TILE_UPLIFT=1, tests only until it passes the quality gate) -- the before/after compare of the uplift.
using System; using System.Collections.Generic; using VRageMath;

sealed class CosmosControl
{
    public static bool TILE_UPLIFT = Environment.GetEnvironmentVariable("COSMOS_TILE_UPLIFT") != "0";   // ON (2026-11-08, approved by the Overlord with the landslides and debris flows); tests: COSMOS_TILE_UPLIFT=0 = the old ground
    public readonly float[] U, K, Kd;
    readonly CosmosPlanet P;

    public CosmosControl(CosmosPlanet p)
    {
        P = p; int C = p.G.Count; U = new float[C]; K = new float[C]; Kd = new float[C];
        for (int c = 0; c < C; c++) { K[c] = 1; Kd[c] = 1; if (TILE_UPLIFT && p.Plan.Uplift != null) U[c] = p.Plan.Uplift[c]; }
    }

    /// <summary>True when the cell has all the defaults (no uplift, K 1, Kd 1).</summary>
    public bool Default(int c) { return U[c] == 0 && K[c] == 1 && Kd[c] == 1; }

    /// <summary>A fingerprint of the field values in the plan cells a tile's grid reads (0: all defaults).</summary>
    public long Hash(IEnumerable<int> cells)
    {
        long h = 0; bool any = false;
        unchecked { foreach (int c in cells) { if (Default(c)) continue; any = true; h = (h * 1099511628211) ^ c; h = (h * 1099511628211) ^ BitConverter.ToInt32(BitConverter.GetBytes(U[c]), 0); h = (h * 1099511628211) ^ BitConverter.ToInt32(BitConverter.GetBytes(K[c]), 0); h = (h * 1099511628211) ^ BitConverter.ToInt32(BitConverter.GetBytes(Kd[c]), 0); } }
        return any ? (h == 0 ? 1 : h) : 0;
    }

    /// <summary>The fields at a direction (bilinear between plan cells).</summary>
    public double UAt(Vector3D d) { return P.G.Sample(U, d); }
    public double KAt(Vector3D d) { return P.G.Sample(K, d); }
    public double KdAt(Vector3D d) { return P.G.Sample(Kd, d); }
}
