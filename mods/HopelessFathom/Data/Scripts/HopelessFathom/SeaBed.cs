// Hopeless Fathom -- WHAT THE SHORE IS ACTUALLY MADE OF.
//
// THE OPENING, AND WHY IT IS AN INFORMATION ONE AND NOT A SPEED ONE
// -----------------------------------------------------------------
// I listed `IMyStorage.ReadRange` as an unused performance opening against the
// 5,504 `GetClosestSurfacePointLocal` calls a frame. *** THAT WAS WRONG, and the
// IL says so flatly. *** `MyPlanetShapeProvider.ProjectToSurface` -- the thing
// behind GetClosestSurfacePointLocal -- is:
//
//     normalize(localPos)
//     MyCubemapHelpers.CalculateSampleTexcoord(dir, out face, out texcoord)
//     GetValueForPositionCacheless(face, ref texcoord, ...)
//     (height + Radius) * unitDir
//
// It is a HEIGHTMAP CUBEMAP SAMPLE and a multiply -- essentially a texture fetch.
// There is nothing for a bulk voxel read to beat, and ReadRange goes through
// voxel storage that is GENERATED FROM THAT SAME HEIGHTMAP plus caves, so it
// would be strictly slower per surface sample and answers a different question.
// Recorded plainly because "a bulk read must be faster than N point reads" is a
// good instinct that happens to be false here, and the only way to know was to
// read what the point read actually does.
//
// BUT READRANGE GIVES SOMETHING NO HEIGHTMAP CAN: *** WHAT THE GROUND IS. ***
//
// Right now the shore is one global constant in two places -- SeaTint's land
// albedo and PlanetWater.ReflectLand -- so a sand bar, a basalt cliff and a
// glacier front all foam the same colour and reflect the same brown. The voxel
// storage knows which it is. `MyStorageDataTypeFlags.Material` on a 1x1x1 range
// is one byte, and MyDefinitionManager turns that byte into a definition with a
// MaterialTypeName.
//
// BUDGETED HARD, because this is a cache fill and not a per-frame read: a few
// samples a second, blended, and the result is a colour and a foam modifier that
// the renderer reads for free.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
using VRage.Game;
using VRage.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace HopelessFathom
{
    public static class SeaBed
    {
        public static bool Enabled = true;

        /// <summary>Samples taken per call of Tick. Small: this is a cache fill.</summary>
        public static int SamplesPerTick = 2;

        /// <summary>Ticks between fills. 30 is twice a second at 60 Hz.</summary>
        public static int EveryTicks = 30;

        /// <summary>How fast the blended shore colour follows a new reading. 0..1 per sample.</summary>
        public static double Blend = 0.12;

        /// <summary>Metres out from the camera to look for shore, along the waterline.</summary>
        public static double ReachM = 400.0;

        public static int Samples, Hits, Failures;
        /// <summary>Why a sample produced nothing, so a silent zero can never look like a reading.</summary>
        public static int NoWater, Dry, NoVoxel;
        /// <summary>Deepest water actually sampled, metres. 0 means every hit was at the shoreline.</summary>
        public static double DeepestSeenM;
        public static string LastMaterial = "";
        public static bool Ready { get { return s_haveAny; } }

        static bool s_dead;
        static bool s_haveAny;
        static int s_tick;
        static Vector3 s_colour = new Vector3(0.20f, 0.19f, 0.15f);   // the old ReflectLand
        static double s_foamScale = 1.0;
        static MyStorageData s_data;
        static readonly Dictionary<byte, Shore> s_byIndex = new Dictionary<byte, Shore>();

        /// <summary>Blended shore colour, for the terrain reflection and the foam tint.</summary>
        public static Vector3 ShoreColour { get { return s_colour; } }

        /// <summary>
        /// How much foam this shore makes, relative to 1. Sand and gravel are where surf piles
        /// up and holds; a sheer rock face reflects the wave back out instead of letting it run
        /// up a slope, and ice is not making foam at all.
        /// </summary>
        public static double FoamScale { get { return s_foamScale; } }

        struct Shore { public Vector3 Colour; public double Foam; }

        /// <summary>
        /// MaterialTypeName -> look. The NAME is the signal and not ColorKey: ColorKey is a
        /// nullable HSV offset used to tint a texture, absent on most materials, and it is not a
        /// colour anyone can read directly. The type name is a short, stable vocabulary.
        /// Anything unrecognised keeps the old constant, so a planet full of custom materials
        /// looks exactly as it does today rather than turning grey.
        /// </summary>
        static Shore Look(string typeName, string subtype)
        {
            string s = ((typeName ?? "") + " " + (subtype ?? "")).ToLowerInvariant();
            if (s.Contains("ice") || s.Contains("snow"))
                return new Shore { Colour = new Vector3(0.62f, 0.68f, 0.72f), Foam = 0.35 };
            if (s.Contains("sand") || s.Contains("desert") || s.Contains("dune"))
                return new Shore { Colour = new Vector3(0.52f, 0.45f, 0.33f), Foam = 1.30 };
            if (s.Contains("grass") || s.Contains("soil") || s.Contains("dirt") || s.Contains("tundra"))
                return new Shore { Colour = new Vector3(0.20f, 0.24f, 0.14f), Foam = 0.90 };
            if (s.Contains("gravel") || s.Contains("stone") || s.Contains("rock")
             || s.Contains("cliff") || s.Contains("basalt") || s.Contains("granite"))
                return new Shore { Colour = new Vector3(0.22f, 0.21f, 0.20f), Foam = 0.70 };
            if (s.Contains("lava") || s.Contains("scorch"))
                return new Shore { Colour = new Vector3(0.14f, 0.11f, 0.10f), Foam = 0.50 };
            return new Shore { Colour = new Vector3(0.20f, 0.19f, 0.15f), Foam = 1.0 };
        }

        public static void Forget()
        {
            s_dead = false; s_haveAny = false; s_tick = 0;
            Samples = Hits = Failures = 0; LastMaterial = "";
            NoWater = Dry = NoVoxel = 0; DeepestSeenM = 0.0;
            s_colour = new Vector3(0.20f, 0.19f, 0.15f); s_foamScale = 1.0;
            s_byIndex.Clear();
        }

        /// <summary>
        /// One budgeted fill. Called from the sim half, never from the draw.
        /// </summary>
        public static void Tick(MyPlanet planet, Vector3D eye, double seaR, Vector3D centre)
        {
            if (!Enabled || s_dead || planet == null) return;
            if ((++s_tick % Math.Max(1, EveryTicks)) != 0) return;
            try
            {
                var vb = planet as IMyVoxelBase;
                if (vb == null) { s_dead = true; return; }
                var st = vb.Storage;
                if (st == null) return;
                if (s_data == null) s_data = new MyStorageData();

                Vector3D up = eye - centre;
                double upl = up.Length();
                if (upl < 1.0) return;
                up /= upl;
                // A tangent pair, so samples walk the waterline rather than the radius.
                Vector3D seed = Math.Abs(up.Y) < 0.9 ? Vector3D.Up : Vector3D.Right;
                Vector3D e1 = Vector3D.Normalize(Vector3D.Cross(up, seed));
                Vector3D e2 = Vector3D.Cross(up, e1);

                for (int i = 0; i < SamplesPerTick; i++)
                {
                    // Walk a ring around the camera's sub-point, a different bearing each time,
                    // and take the material AT THE WATERLINE -- which is the only place a shore
                    // material means anything. Deterministic, so two clients agree.
                    double ang = (Samples * 0.6180339887498949) * 2.0 * Math.PI;
                    double rad = ReachM * (0.25 + 0.75 * ((Samples % 7) / 7.0));
                    Vector3D dir = Vector3D.Normalize(up * seaR + e1 * (rad * Math.Cos(ang))
                                                                + e2 * (rad * Math.Sin(ang)));
                    Samples++;

                    // *** THE WATERLINE ON THIS BEARING, NOT THE GLOBAL SEA RADIUS. ***
                    //
                    // This read `centre + dir * seaR`. This planet has no connected ocean --
                    // 421 lakes, surfaces from r=60,074 to r=62,044 -- and `PlanetWater.SeaRadius`
                    // is one number for all of them. Measured from the owner's 2026-10-09 session:
                    // seaR was 60,841 while the lake he was standing at sat at 60,343. Every
                    // sample was taken 498 m ABOVE his shoreline, in whatever highland rock
                    // happened to be at that altitude, which is exactly why the report read
                    // `last=Stone (Rock)` at a lakeside.
                    //
                    // `SeaFloor.LevelFor` in this same mod already answers this correctly, and
                    // says why in its own comment. This file simply never asked.
                    double lv = seaR;
                    if (Lakes.Ready) lv = Lakes.LevelAt(dir * seaR);
                    if (double.IsNaN(lv)) { NoWater++; continue; }   // no water on this bearing

                    // *** AND SAMPLE THE BED, NOT THE WATERLINE. ***
                    //
                    // Dropping 2 m below the water surface only finds ground where the water is
                    // less than 2 m deep -- i.e. exactly at the shoreline and nowhere else. In a
                    // lake 378 m deep that point is WATER, and water has no material byte, so
                    // `MaterialAt` returned false and the sample was silently discarded. The
                    // question this file exists to answer is what the GROUND under the water is,
                    // so it projects the bearing onto the terrain and reads just inside it.
                    Vector3D surfPt;
                    try { surfPt = planet.GetClosestSurfacePointGlobal(centre + dir * lv); }
                    catch { continue; }
                    double gr = (surfPt - centre).Length();

                    // Ground standing above the water on this bearing is not a shore or a bed.
                    if (gr > lv + 1.0) { Dry++; continue; }

                    Vector3D at = centre + dir * (gr - 1.5);   // 1.5 m into the bed

                    byte mat;
                    if (!MaterialAt(st, vb, at, out mat)) { NoVoxel++; continue; }
                    Hits++;
                    double d = lv - gr;
                    if (d > DeepestSeenM) DeepestSeenM = d;

                    Shore look;
                    if (!s_byIndex.TryGetValue(mat, out look))
                    {
                        string tn = null, sub = null;
                        try
                        {
                            var def = MyDefinitionManager.Static.GetVoxelMaterialDefinition(mat);
                            if (def != null) { tn = def.MaterialTypeName; sub = def.Id.SubtypeName; }
                        }
                        catch { }
                        look = Look(tn, sub);
                        s_byIndex[mat] = look;
                        LastMaterial = (sub ?? "?") + " (" + (tn ?? "?") + ")";
                    }

                    float b = (float)Blend;
                    s_colour = s_colour + (look.Colour - s_colour) * b;
                    s_foamScale = s_foamScale + (look.Foam - s_foamScale) * Blend;
                    s_haveAny = true;
                }
            }
            catch (Exception e)
            {
                Failures++;
                if (Failures > 8)
                {
                    s_dead = true;
                    FathomLog.Line("seabed: off after " + Failures + " failures -- " + e.ToString(), true);
                }
            }
        }

        /// <summary>
        /// The material byte at a world point.
        ///
        /// A 1x1x1 range at LOD 0. The voxel coordinate is
        /// (world - PositionLeftBottomCorner) / voxelSize, and voxelSize is 1 m at LOD 0 -- so
        /// the conversion is a subtraction and a floor, with no helper needed. ReadRange wants
        /// an inclusive min and max, so both are the same cell.
        ///
        /// MATERIAL ONLY. Asking for Content as well would double the work for a question we are
        /// not asking: whether the cell is solid is already answered by it being below the
        /// terrain surface we sampled to get here.
        /// </summary>
        static bool MaterialAt(IMyStorage st, IMyVoxelBase vb, Vector3D world, out byte mat)
        {
            mat = 0;
            Vector3D rel = world - vb.PositionLeftBottomCorner;
            var c = new Vector3I((int)Math.Floor(rel.X), (int)Math.Floor(rel.Y), (int)Math.Floor(rel.Z));
            Vector3I size = st.Size;
            if (c.X < 0 || c.Y < 0 || c.Z < 0 || c.X >= size.X || c.Y >= size.Y || c.Z >= size.Z)
                return false;
            s_data.Resize(Vector3I.One);
            st.ReadRange(s_data, MyStorageDataTypeFlags.Material, 0, c, c);
            mat = s_data.Material(0);
            // 0 is "no material" in SE's storage, not a material called zero.
            return mat != 0;
        }

        public static string Report()
        {
            return "seabed=" + (s_dead ? "OFF" : (s_haveAny ? "ready" : "warming"))
                 + " samples=" + Samples + " hits=" + Hits
                 + " [nowater=" + NoWater + " dry=" + Dry + " novoxel=" + NoVoxel + "]"
                 + " deepest=" + DeepestSeenM.ToString("0") + "m"
                 + " colour=" + s_colour.X.ToString("0.00") + "/" + s_colour.Y.ToString("0.00")
                 + "/" + s_colour.Z.ToString("0.00")
                 + " foam=" + s_foamScale.ToString("0.00")
                 + (LastMaterial.Length > 0 ? " last=" + LastMaterial : "");
        }
    }
}
