// 2026-11-06 THE SAME WATER IN THE SAME PLACES AS HOPELESS WATERS. Owner: "I need Fathom to work as close to our plugins as it can",
// then "I need the water placed in the same places on plug-in places water".
//
// MEASURED, David's log 2026-11-05 17:32: Hopeless Waters does not search the ground for water on Keen's planets. It makes each planet's
// WATER MANIFEST with its own planet model (climate, drainage, lakes by the water budget, the sea, rivers) and draws from it:
//     EarthLike: sea at radius 61039.7 m, 2301 lakes, ocean mask 1024 x 512   (EarthLike-r60000-v7-c4-p-fb8d1d17abbafd42.hydro)
// The model reads Keen's loaded heightmap and material map through MyPlanet.Provider, which a workshop mod may NOT touch (vault
// 2026-10-10: MyPlanet.Provider is MyPlanetStorageProvider, namespace Sandbox.Engine.Voxels.Planet, not whitelisted). The manifest
// does not depend on the world: its key is the planet, its radius, the model's version and a checksum of Keen's heightmap. So Fathom
// SHIPS the files the plugin made (Data/Hydro/<planet>.hydro in this mod), reads them with ReadBinaryFileInModLocation, and places
// the sea and every lake where the plugin does. A planet with no file keeps Fathom's own basin search (Lakes.Solve) -- the fallback.
//
// This is a port of Hopeless Waters src/Worlds/Manifest.cs (Read, Ocean, OceanNear, LakeAt, LakeNear, ClimateAt, Scale), HHYD v1-v4
// plus PREC, minus the file IO. Nothing here changes a manifest.
using System;
using System.IO;   // BinaryReader only
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRageMath;

namespace HopelessFathom
{
    public sealed class WaterManifest
    {
        public struct Lake { public Vector3D Dir; public double Level; public double Area; public bool Endorheic; public int Outlet; }

        public string Planet, Mark;
        public double R, MinRadius, SeaRadius;
        public int MaskW, MaskH, Version, LakeW, LakeH, NodeCount;
        public byte[] Mask;
        public Lake[] Lakes;
        public ushort[] LakeIds;
        public byte[] LakeKind; public byte SeaKind, SeaSalt;
        public int ClimW, ClimH; public float Lapse; public float[] ClimMean, ClimDay, ClimElev;

        /// <summary>Reads a manifest from the reader the game hands out (MemoryStream is NOT on the ModAPI whitelist: measured from
        /// MySpaceGameDefaultIlChecker.AllowDefaultNamespaces, 2026-11-06 -- System.IO allows BinaryReader, Stream, TextReader only).</summary>
        public static WaterManifest Read(BinaryReader r)
        {
            {
                if (new string(r.ReadChars(4)) != "HHYD") throw new Exception("not a water manifest");
                int v = r.ReadInt32(); if (v < 1 || v > 4) throw new Exception("manifest version " + v + " (Fathom reads 1 to 4)");
                var m = new WaterManifest { Version = v };
                int n = r.ReadInt32(); var nb = r.ReadBytes(n);
                for (int i = 0; i < nb.Length; i++) nb[i] ^= 0x5A;
                m.Mark = System.Text.Encoding.UTF8.GetString(nb);
                int slash = m.Mark.IndexOf('/'); m.Planet = slash > 0 ? m.Mark.Substring(0, slash) : m.Mark;
                m.R = r.ReadDouble(); m.MinRadius = r.ReadDouble(); m.SeaRadius = r.ReadDouble();
                m.MaskW = r.ReadInt32(); m.MaskH = r.ReadInt32();
                int bytesN = (int)(((long)m.MaskW * m.MaskH + 7) / 8);
                m.Mask = r.ReadBytes(bytesN);
                if (m.Mask.Length != bytesN) throw new Exception("manifest ends inside the ocean mask");
                m.Lakes = new Lake[r.ReadInt32()];
                for (int k = 0; k < m.Lakes.Length; k++)
                    m.Lakes[k] = new Lake { Dir = Vector3D.Normalize(new Vector3D(r.ReadSingle(), r.ReadSingle(), r.ReadSingle())), Level = r.ReadDouble(), Area = r.ReadSingle(), Endorheic = r.ReadByte() != 0, Outlet = r.ReadInt32() };
                // river nodes: Fathom draws no rivers (owner 2026-11-05: no river work), so they are read past, not kept
                m.NodeCount = r.ReadInt32();
                for (int k = 0; k < m.NodeCount; k++) { r.ReadSingle(); r.ReadSingle(); r.ReadSingle(); r.ReadDouble(); r.ReadSingle(); r.ReadSingle(); r.ReadInt32(); r.ReadByte(); }
                if (v >= 2)
                {
                    if (new string(r.ReadChars(4)) != "LAKM") throw new Exception("manifest v2 without its lake mask");
                    m.LakeW = r.ReadInt32(); m.LakeH = r.ReadInt32();
                    if (m.LakeW <= 0 || m.LakeH <= 0 || (long)m.LakeW * m.LakeH > 64L << 20) throw new Exception("lake mask " + m.LakeW + " x " + m.LakeH);
                    m.LakeIds = new ushort[m.LakeW * m.LakeH];
                    for (int j = 0; j < m.LakeH; j++)
                    {
                        int runs = r.ReadInt32();
                        for (int q = 0; q < runs; q++)
                        {
                            int s0 = r.ReadInt32(), len = r.ReadInt32(); ushort id = r.ReadUInt16();
                            if (s0 < 0 || len < 0 || s0 + len > m.LakeW || id == 0 || id > m.Lakes.Length) throw new Exception("lake mask row " + j + ": bad run");
                            for (int i = s0; i < s0 + len; i++) m.LakeIds[j * m.LakeW + i] = id;
                        }
                    }
                }
                if (v >= 3)
                {
                    if (new string(r.ReadChars(4)) != "LIQK") throw new Exception("manifest v3 without its liquids");
                    int nk = r.ReadInt32(); if (nk != m.Lakes.Length) throw new Exception("liquids for " + nk + " lakes, the manifest has " + m.Lakes.Length);
                    m.LakeKind = r.ReadBytes(nk); m.SeaKind = r.ReadByte(); m.SeaSalt = r.ReadByte();
                    if (new string(r.ReadChars(4)) != "CLIM") throw new Exception("manifest v3 without its climate");
                    m.ClimW = r.ReadInt32(); m.ClimH = r.ReadInt32(); m.Lapse = r.ReadSingle();
                    if (m.ClimW <= 0 || m.ClimH <= 0 || (long)m.ClimW * m.ClimH > 16L << 20) throw new Exception("climate grid " + m.ClimW + " x " + m.ClimH);
                    int cn = m.ClimW * m.ClimH; m.ClimMean = new float[cn]; m.ClimDay = new float[cn]; m.ClimElev = new float[cn];
                    for (int q = 0; q < cn; q++) { m.ClimMean[q] = r.ReadSingle(); m.ClimDay[q] = r.ReadSingle(); m.ClimElev[q] = r.ReadSingle(); }
                }
                // v4 owners and PREC: Fathom draws every body itself (Waters' 2026-10-26 split gives every body to Water too), not read
                return m;
            }
        }

        // ---- the lat/lon grid every manifest map uses: rows from the north pole, columns from longitude -pi, lon = atan2(x, -z) ----
        public static void Cell(Vector3D d, int w, int h, out int i, out int j)
        {
            double lat = Math.Asin(Math.Max(-1, Math.Min(1, d.Y))), lon = Math.Atan2(d.X, -d.Z);
            j = Math.Max(0, Math.Min(h - 1, (int)((0.5 - lat / Math.PI) * h))); i = Math.Max(0, Math.Min(w - 1, (int)((lon + Math.PI) / (2 * Math.PI) * w)));
        }
        bool OceanBit(int i, int j) { i = ((i % MaskW) + MaskW) % MaskW; if (j < 0 || j >= MaskH) return false; long bit = (long)j * MaskW + i; return (Mask[bit >> 3] >> (int)(bit & 7) & 1) != 0; }
        public bool HasSea { get { return !double.IsNaN(SeaRadius) && Mask != null; } }
        public bool Ocean(Vector3D d) { if (Mask == null) return false; int i, j; Cell(d, MaskW, MaskH, out i, out j); return OceanBit(i, j); }
        /// <summary>The ocean mask or any of its eight neighbours (the ground under the level decides the shore inside it).</summary>
        public bool OceanNear(Vector3D d)
        {
            if (Mask == null) return false;
            int i, j; Cell(d, MaskW, MaskH, out i, out j);
            for (int dj = -1; dj <= 1; dj++) for (int di = -1; di <= 1; di++) if (OceanBit(i + di, j + dj)) return true;
            return false;
        }
        /// <summary>The lake whose outline holds this place, or -1.</summary>
        public int LakeAt(Vector3D d)
        {
            if (LakeIds == null) return -1;
            int i, j; Cell(d, LakeW, LakeH, out i, out j);
            return LakeIds[j * LakeW + i] - 1;
        }
        /// <summary>The lake in this cell or, if none, the LOWEST lake among its eight neighbours (Fathom's own-cell-first rule, Lakes.LevelHere),
        /// or -1.</summary>
        public int LakeNear(Vector3D d)
        {
            if (LakeIds == null) return -1;
            int i, j; Cell(d, LakeW, LakeH, out i, out j);
            int own = LakeIds[j * LakeW + i] - 1;
            if (own >= 0) return own;
            int best = -1;
            for (int dj = -1; dj <= 1; dj++)
            {
                int jj = j + dj; if (jj < 0 || jj >= LakeH) continue;
                for (int di = -1; di <= 1; di++)
                {
                    int ii = ((i + di) % LakeW + LakeW) % LakeW, id = LakeIds[jj * LakeW + ii] - 1;
                    if (id >= 0 && (best < 0 || Lakes[id].Level < Lakes[best].Level)) best = id;
                }
            }
            return best;
        }
        /// <summary>The level (manifest radius, unscaled) of the water at this place: its own lake, else the sea where the mask says sea;
        /// with near, a dry cell takes the LOWEST of the sea (mask or a neighbour) and its neighbouring lakes. NaN: no body here.</summary>
        public double LevelRadius(Vector3D d, bool near, out int lake, out bool sea)
        {
            lake = LakeAt(d); sea = false;
            if (lake >= 0) return Lakes[lake].Level;
            if (HasSea && Ocean(d)) { sea = true; return SeaRadius; }
            if (!near) return double.NaN;
            double best = double.NaN;
            if (HasSea && OceanNear(d)) { best = SeaRadius; sea = true; }
            int ln = LakeNear(d);
            if (ln >= 0 && (double.IsNaN(best) || Lakes[ln].Level < best)) { best = Lakes[ln].Level; lake = ln; sea = false; }
            return best;
        }

        /// <summary>The level of the nearest body within 'rings' lake-mask cells (square rings, nearest first), or NaN.</summary>
        public double NearestRadius(Vector3D d, int rings)
        {
            if (LakeIds == null) return double.NaN;
            int i0, j0; Cell(d, LakeW, LakeH, out i0, out j0);
            for (int r = 0; r <= rings; r++)
                for (int dj = -r; dj <= r; dj++)
                {
                    int j = j0 + dj; if (j < 0 || j >= LakeH) continue;
                    int step = (r == 0 || dj == -r || dj == r) ? 1 : 2 * r;
                    for (int di = -r; di <= r; di += step)
                    {
                        int i = ((i0 + di) % LakeW + LakeW) % LakeW;
                        int id = LakeIds[j * LakeW + i] - 1;
                        if (id >= 0) return Lakes[id].Level;
                        if (HasSea && OceanBit((int)((long)i * MaskW / LakeW), (int)((long)j * MaskH / LakeH))) return SeaRadius;
                    }
                }
            return double.NaN;
        }

        /// <summary>Mean temperature of water standing at surfM (m over R) here, lapse-corrected from the grid's ground. False before v3.</summary>
        public bool ClimateAt(Vector3D d, double surfM, out double meanC)
        {
            meanC = double.NaN; if (ClimMean == null) return false;
            int i, j; Cell(d, ClimW, ClimH, out i, out j);
            int q = j * ClimW + i; meanC = ClimMean[q] - Lapse * (surfM - ClimElev[q]); return true;
        }
        /// <summary>The planet's size over the manifest's (Waters ManifestSource.Scale): every manifest radius times this is the planet's own.</summary>
        public double ScaleFor(double planetMinimumRadius) { return MinRadius > 0 && planetMinimumRadius > 0 ? planetMinimumRadius / MinRadius : 1.0; }

        public string Describe()
        {
            return "planet " + Planet + " v" + Version + ": sea " + (double.IsNaN(SeaRadius) ? "none" : "at radius " + SeaRadius.ToString("0.0") + " m")
                 + ", " + Lakes.Length + " lakes, ocean mask " + MaskW + " x " + MaskH + ", lake mask " + LakeW + " x " + LakeH
                 + (ClimMean != null ? ", climate " + ClimW + " x " + ClimH : "");
        }

        // ---- loading: the file this mod ships for the planet ----
        public static MyObjectBuilder_Checkpoint.ModItem ModItem;   // set by Fathom.LoadData from its ModContext
        public static bool Shipped = true;                          // false: ignore shipped manifests, use Fathom's own search
        public static string LastNote = "not asked yet";

        /// <summary>The manifest this mod ships for the planet (Data/Hydro/&lt;subtype&gt;.hydro), or null. Logged either way.</summary>
        public static WaterManifest For(MyPlanet planet)
        {
            if (!Shipped) { LastNote = "shipped manifests switched off"; return null; }
            if (planet == null || planet.Generator == null) { LastNote = "no planet"; return null; }
            string sub = planet.Generator.Id.SubtypeName, path = "Data/Hydro/" + sub + ".hydro";
            try
            {
                var u = MyAPIGateway.Utilities;
                if (u == null || ModItem.Name == null) { LastNote = "mod location unknown"; return null; }
                if (!u.FileExistsInModLocation(path, ModItem)) { LastNote = sub + ": no shipped manifest (" + path + ") -- Fathom's own basin search"; return null; }
                WaterManifest m;
                using (var br = u.ReadBinaryFileInModLocation(path, ModItem))
                    m = Read(br);
                if (m.Planet != sub) { LastNote = path + " belongs to '" + m.Planet + "', not " + sub + " -- not used"; return null; }
                LastNote = sub + ": shipped manifest read: " + m.Describe();
                return m;
            }
            catch (Exception e) { LastNote = sub + ": manifest could not be read (" + path + "): " + e.Message; return null; }
        }
    }
}
