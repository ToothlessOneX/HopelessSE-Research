using System;
using System.Collections.Generic;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** CAVE FLORA, BY GROWTH FORM, FROM SURVEY DATA. ***
    ///
    /// Owner, 2026-10-08: "you will probably need to do more research to find appropriate flora
    /// to add to the caves. do not copy the same model for every one. they need to appear
    /// natural, so shape and variation, just like we have with the caves, but based on real data."
    ///
    /// The data is the BCRA cave-life survey of Peak District entrances, which zones the
    /// community by MEASURED LIGHT and names the growth form of each group. That matters more
    /// than the species list: a fern, a moss cushion and a liverwort mat are three different
    /// SHAPES, and shape is what a player sees.
    ///
    ///   brightest   ferns -- Wall Rue, Maidenhair Spleenwort, Male-fern: frond ROSETTES
    ///   ~24 lux     the last flowering plants (Herb Robert, Wood Sorrel)
    ///   ~10 lux     mosses peak -- CUSHIONS
    ///   ~10-5 lux   liverworts peak -- flat thallose MATS
    ///   dripping    Fox-tail Feather-moss hangs in CURTAINS; Curled Hook-moss DRAPES wet cliffs
    ///   driest      lichens -- powdery CRUSTS in sheltered crevices and overhangs
    ///   deepest     algae and cyanobacteria only, and ONLY on surfaces facing the entrance
    ///
    /// *** TWO FINDINGS I WOULD NOT HAVE INVENTED, AND BOTH ARE RULES HERE. ***
    ///
    /// 1. THE DEEP ZONE IS DIRECTIONAL. The survey is explicit that the last growth is
    ///    "restricted to surfaces facing the entrance". So the deepest flora is not placed by
    ///    light level alone -- a face has to be able to SEE the opening. That is a dot product
    ///    against the direction of the nearest way out, and it is the difference between algae
    ///    that looks placed and algae that looks sprayed on.
    ///
    /// 2. DEEP SHADE CHANGES THE SHAPE, NOT JUST THE DENSITY. Several species are recorded
    ///    taking "a different form with larger leaves" in deep shade -- Hart's Tongue, the
    ///    spleenworts, Dog Violet, Whorled Tufa-moss. Plants in low light grow LARGER and laxer
    ///    reaching for it. So size here scales UP as light falls, which is the opposite of the
    ///    obvious rule and is why fading growth out by shrinking it would have looked wrong.
    ///
    /// Everything is built from oriented ellipsoids, so each form is a different arrangement
    /// rather than a different model, and every instance varies by a stable hash: no two
    /// cushions, curtains or rosettes are the same size, tilt or count.
    /// </summary>
    public static class CaveFlora
    {
        /// <summary>
        /// Voxel flora is OFF and is not coming back without a decision. Kept as a switch
        /// rather than a deletion because `CaveFlora`'s types are referenced by `CaveBiome`,
        /// `FillGuard` and both carvers -- stripping the file would not compile. The geometry
        /// is what was wrong, and the geometry is what no longer runs.
        /// </summary>
        public static bool Enabled = false;

        const int SPick = 0x4c71bd93, SVar = 0x1ea5f20b;

        public enum Form { Crust, Cushion, Mat, Curtain, Frond, Trailing }

        /// <summary>One community: where it lives and what shape it is.</summary>
        public struct Kind
        {
            public Form   Form;
            public string Material;
            /// <summary>
            /// *** LUX, NOT A 0..1 SCALE. ***
            /// These were written as "0..1 daylight" against the old depth proxy, and their own
            /// comments cite the survey in LUX -- "peak around 10 lux", "peak 10-5 lux". Neither
            /// a linear nor a logarithmic mapping from real illuminance lands the windows where
            /// those comments say they should be, which means the 0..1 scale was invented and the
            /// numbers were fitted to it. `Conduit.LuxAt` now gives real illuminance from path
            /// distance, passage radius and bend loss, solved against a measured anchor, so the
            /// windows are stated in the unit the survey used.
            /// </summary>
            public float  LightMinLux, LightMaxLux;
            public float  WetMin, WetMax;       // 0..1
            public float  FaceMin, FaceMax;     // dot(normal, up): -1 floor .. +1 ceiling
            public float  BaseSize;             // metres
            public bool   NeedsLineOfSight;     // deep zone: must face the way out
        }

        static Kind[] _kinds;
        static byte[] _mat;

        /// <summary>
        /// Resolve each community's material once. A name this game does not know comes back
        /// 255 and that community is simply not placed -- the plugin's Index pattern, because a
        /// typo should disable one kind loudly, not paint everything the wrong colour.
        /// </summary>
        public static void EnsureMaterials()
        {
            if (_mat != null) return;
            var ks = Kinds();
            _mat = new byte[ks.Length];
            Report = "";
            for (int i = 0; i < ks.Length; i++)
            {
                try
                {
                    var def = Sandbox.Definitions.MyDefinitionManager.Static
                                .GetVoxelMaterialDefinition(ks[i].Material ?? "");
                    _mat[i] = def == null ? (byte)255 : def.Index;
                    if (_mat[i] == 255) Report += "unknown '" + ks[i].Material + "'; ";
                }
                catch (Exception e) { _mat[i] = 255; Report += ks[i].Material + " failed: " + e.Message + "; "; }
            }
            if (Report.Length == 0) Report = "flora palette resolved";
        }

        public static string Report = "";
        /// <summary>
        /// A community's plant size in metres, for the entrance guard.
        ///
        /// `FillGuard.Allow` exists to stop a LARGE DEPOSIT choking an entrance, and its first
        /// exit is `size < EntranceClearanceM * 0.4f` -- which is exactly 1.0 m. Flora was passing
        /// a literal `1.0f`, and `1.0 < 1.0` is false, so every plant fell through to the room
        /// test, which refuses anything with less than half the passage radius of clearance.
        /// Flora is DELIBERATELY placed against the wall (`WallBand` 0.22), so the test could
        /// never pass: flora in the entrance zone -- lux >= 24, which is where ferns, flowering
        /// plants and moss live -- was refused every single time, in both carvers.
        /// A fern is not a dripstone column. This gives the guard the real size.
        /// </summary>
        public static float SizeOf(int kind)
        {
            var ks = Kinds();
            if (kind < 0 || kind >= ks.Length) return 0.25f;
            float b = ks[kind].BaseSize;
            return b > 0.01f ? b : 0.25f;
        }

        public static byte MaterialOf(int kind)
        {
            EnsureMaterials();
            return (kind >= 0 && kind < _mat.Length) ? _mat[kind] : (byte)255;
        }

        /// <summary>
        /// The table. Ordered loosely bright-to-dark; the first match whose window contains the
        /// site wins, so overlapping windows are deliberate -- real zones interleave rather than
        /// tiling, and the dither in the caller decides the boundary.
        /// </summary>
        /// <summary>
        /// Lux folded to 0..1 for anything that needs a RATIO rather than a threshold. Log,
        /// because plant response to light is logarithmic, over 0.01 lux (the survey's floor) to
        /// 10,000 (a cave mouth in daylight). Thresholds use lux directly and never this.
        /// </summary>
        public static float LuxNorm(float lux)
        {
            if (lux <= 0.01f) return 0f;
            if (lux >= 10000f) return 1f;
            return (float)((Math.Log10(lux) + 2.0) / 6.0);
        }

        public static Kind[] Kinds()
        {
            if (_kinds != null) return _kinds;
            var k = new List<Kind>();

            // FERNS: brightest light, on ledges and the floor of the entrance. Rosettes.
            k.Add(new Kind { Form = Form.Frond, Material = "Woods_grass",
                             LightMinLux = 100f, LightMaxLux = 1e9f, WetMin = 0.1f, WetMax = 0.9f,
                             FaceMin = -1.0f, FaceMax = 0.1f, BaseSize = 0.9f });

            // IVY and trailing growth over the lip: hangs from the roof near daylight.
            k.Add(new Kind { Form = Form.Trailing, Material = "Grass",
                             LightMinLux = 24f, LightMaxLux = 1e9f, WetMin = 0.0f, WetMax = 0.8f,
                             FaceMin = 0.25f, FaceMax = 1.01f, BaseSize = 2.0f });

            // LICHEN CRUSTS: the DRY niche -- sheltered crevices and overhangs where rain is
            // kept off. Dryness is the gate, which is why this sits above the mosses.
            k.Add(new Kind { Form = Form.Crust, Material = "Rocks_grass",
                             LightMinLux = 1f, LightMaxLux = 1e9f, WetMin = 0.0f, WetMax = 0.35f,
                             FaceMin = -0.2f, FaceMax = 1.01f, BaseSize = 0.45f });

            // MOSS CUSHIONS: the survey has mosses peaking at about 10 lux, so this band runs
            // from there UP. It used to start at 3 lux, which made it a strict superset of the
            // liverwort window in every dimension -- and `Pick` is first-match-wins, so
            // **liverworts measured ZERO placements across 41,592 wall sites.** The survey says
            // the two are ADJACENT bands (mosses peak ~10, liverworts 10 down to 5), not nested.
            k.Add(new Kind { Form = Form.Cushion, Material = "Rocks_grass",
                             LightMinLux = 8f, LightMaxLux = 100f, WetMin = 0.35f, WetMax = 1.01f,
                             FaceMin = -1.0f, FaceMax = 0.5f, BaseSize = 0.40f });

            // TUFA-MOSS CURTAINS: draped over DRIPPING rock. Wettest, and hangs.
            k.Add(new Kind { Form = Form.Curtain, Material = "Rocks_grass",
                             LightMinLux = 2f, LightMaxLux = 50f, WetMin = 0.65f, WetMax = 1.01f,
                             FaceMin = 0.15f, FaceMax = 1.01f, BaseSize = 1.1f });

            // LIVERWORT MATS: the survey's 10-5 lux band, on SEEPAGE -- wetter than the mosses,
            // which is the other thing that separates them. Flat thallose sheets on wet rock.
            k.Add(new Kind { Form = Form.Mat, Material = "Soil",
                             LightMinLux = 1f, LightMaxLux = 8f, WetMin = 0.70f, WetMax = 1.01f,
                             FaceMin = -0.6f, FaceMax = 0.4f, BaseSize = 0.6f });

            // ALGAE / CYANOBACTERIA: the last growth. Needs almost nothing -- but the survey is
            // explicit that it is found ONLY on surfaces facing the entrance, so this one alone
            // carries the line-of-sight requirement.
            k.Add(new Kind { Form = Form.Crust, Material = "Soil",
                             LightMinLux = 0.01f, LightMaxLux = 5f, WetMin = 0.3f, WetMax = 1.01f,
                             FaceMin = -1.0f, FaceMax = 1.01f, BaseSize = 0.5f,
                             NeedsLineOfSight = true });

            _kinds = k.ToArray();
            return _kinds;
        }

        /// <summary>
        /// Choose the community for a site, or -1 for bare rock.
        ///
        /// `toExit` is the unit direction toward the nearest way out, used only by the deep-zone
        /// entry. Pass Vector3.Zero when it is unknown and that entry is skipped rather than
        /// guessed -- an algae film on a wall facing away from the light is exactly the detail
        /// the survey says does not happen.
        /// </summary>
        public static int Pick(int seed, ref Vector3 rel, ref Vector3 normal, Vector3 toExit,
                               float lux, float wet)
        {
            var ks = Kinds();
            float up = 0f;
            float r = rel.Length();
            if (r > 1f) up = Vector3.Dot(normal, rel / r);

            float jitter = (CaveNoise.Hash(seed ^ SPick,
                            (int)Math.Floor(rel.X), (int)Math.Floor(rel.Y), (int)Math.Floor(rel.Z))
                            * 0.5f + 0.5f);

            for (int i = 0; i < ks.Length; i++)
            {
                var k = ks[i];
                // The window edges are softened by the per-site hash so two communities
                // INTERLEAVE across their boundary instead of meeting along a line.
                // The window edges are softened per site so zones interleave rather than tile.
                float lo = k.LightMinLux * (0.85f + 0.3f * jitter);
                float hi = k.LightMaxLux * (0.85f + 0.3f * jitter);
                if (lux < lo || lux >= hi) continue;
                if (wet < k.WetMin || wet >= k.WetMax) continue;
                if (up < k.FaceMin || up >= k.FaceMax) continue;

                if (k.NeedsLineOfSight)
                {
                    if (toExit == Vector3.Zero) continue;

                    // *** THIS TEST WAS WRITTEN FOR THE OPPOSITE NORMAL CONVENTION. ***
                    //
                    // `normal` is the rock face's direction INTO THE ROCK -- that is what
                    // `FaceMin`/`FaceMax` above document ("+1 ceiling, -1 floor"), what every
                    // one of the seven windows is tuned for (ferns -1.0..0.1 = floors not
                    // ceilings, ivy 0.25..1.01 = hanging from the roof), what
                    // `CaveBiome.Material` is self-consistent with, and what `Scallops` and
                    // `Vines` both produce.
                    //
                    // So the surface a viewer stands on looks along -normal, and
                    // `Dot(normal, toExit)` selected exactly the walls facing DEEPER IN.
                    // Measured on the conduit path: 0 algae facing the way out, 89 facing away
                    // -- a perfect inversion of the survey finding this entry exists to encode.
                    //
                    // It read as correct for years only because `FieldCarver` passed the density
                    // gradient, which its own comment says "points toward MORE open = away from
                    // the rock". Two wrongs agreeing. That also means the FACE WINDOWS were
                    // inverted on that path all along -- ferns on ceilings, ivy on floors --
                    // which no harness checked because the flora test only ever measured algae
                    // line of sight and kind counts.
                    if (Vector3.Dot(-normal, toExit) < 0.15f) continue;  // face cannot see the way out
                }
                return i;
            }
            return -1;
        }

        /// <summary>
        /// Build one instance as oriented ellipsoids. Every form is a different ARRANGEMENT, and
        /// every instance varies in size, count and tilt from a stable hash -- so no two are the
        /// same object, which is the whole of the owner's "do not copy the same model".
        ///
        /// Size scales UP as light falls, because that is what the survey records: plants in
        /// deep shade grow larger and laxer, not smaller.
        /// </summary>
        /// *** VOXEL FLORA IS REMOVED. ***
        ///
        /// Owner, 2026-10-11, with a screenshot of a tall black shard standing in the air
        /// where a cave mouth should be: *"we have an additive feature that was intended for
        /// adding voxel flora but we tested it and you arent able to produce convincing flora
        /// that way, so the feature should be removed."*
        ///
        /// He is right about the cause. `CaveFlora.Seg` emits a FILL ellipsoid with free
        /// `RA`, `RB` and `HalfLen`, so a long thin one is a black spike -- and a mouth is the
        /// brightest place in the system, which is exactly where entrance flora is seeded.
        /// Two live sources, not one: `CaveFeatures.Grow` (now reachable, because the conduit
        /// carver uses the furnishing loop) and `FieldCarver.Flora`, which was still true.
        ///
        /// Rock features are NOT affected -- dripstone, breakdown and the floor are fills too,
        /// and they stay. This removes plants only.
        public static void Build(int kindIndex, int seed, ref Vector3 at, ref Vector3 normal,
                                 float lux, byte material, List<CaveSegments.Seg> outp)
        {
            if (!Enabled) return;
            var ks = Kinds();
            if (kindIndex < 0 || kindIndex >= ks.Length) return;
            var k = ks[kindIndex];

            int hx = (int)Math.Floor(at.X), hy = (int)Math.Floor(at.Y), hz = (int)Math.Floor(at.Z);
            float v1 = CaveNoise.Hash(seed ^ SVar, hx, hy, hz) * 0.5f + 0.5f;
            float v2 = CaveNoise.Hash(seed ^ (SVar + 7), hx, hy, hz) * 0.5f + 0.5f;
            float v3 = CaveNoise.Hash(seed ^ (SVar + 13), hx, hy, hz) * 0.5f + 0.5f;

            // THE DEEP-SHADE ADAPTATION, as measured: larger in lower light, up to about 1.6x.
            // Light is now real illuminance, and plant response to it is logarithmic, so the
            // 0..1 the ratio needs comes from a log of lux over the biological range -- 0.01 lux
            // (the survey's own measurement floor for algae) to 10,000 (daylight at a mouth).
            float shade = MathHelper.Clamp(1f + 0.6f * (1f - LuxNorm(lux)), 1f, 1.6f);
            float size  = k.BaseSize * shade * (0.65f + 0.7f * v1);

            Vector3 n = normal;
            if (n.LengthSquared() < 1e-6f) n = Vector3.Up;
            n.Normalize();
            Vector3 t1 = Vector3.Normalize(Vector3.CalculatePerpendicularVector(n));
            Vector3 t2 = Vector3.Cross(n, t1);
            // A tilt per instance, so a row of them never lines up. Applied by rotating the
            // in-plane basis rather than the normal, so growth still sits ON the rock.
            float tilt = (v2 - 0.5f) * 0.9f;
            t1 = Vector3.Normalize(t1 + t2 * tilt);
            t2 = Vector3.Cross(n, t1);

            switch (k.Form)
            {
                case Form.Crust:
                    // A film: wide and almost flat against the rock. One piece, irregular.
                    outp.Add(Seg(at + n * (size * 0.05f), n, t1,
                                 size, size * (0.6f + 0.5f * v2), size * 0.07f, material));
                    break;

                case Form.Cushion:
                {
                    // A squashed dome, built from two or three overlapping lobes so the outline
                    // is lumpy rather than a hemisphere.
                    int lobes = 2 + (int)(v3 * 2.01f);
                    for (int i = 0; i < lobes; i++)
                    {
                        float a = (i + v1) * 2.399f;              // golden-angle spread
                        float off = size * 0.35f * (i == 0 ? 0f : 1f);
                        Vector3 c = at + n * (size * 0.3f)
                                  + t1 * ((float)Math.Cos(a) * off) + t2 * ((float)Math.Sin(a) * off);
                        float s = size * (0.55f + 0.45f * ((i * 0.37f + v2) % 1f));
                        outp.Add(Seg(c, n, t1, s, s * 0.85f, s * 0.45f, material));
                    }
                    break;
                }

                case Form.Mat:
                {
                    // Thallose liverwort: flat, spreading, lobed. Several thin plates side by side.
                    int plates = 3 + (int)(v2 * 3.01f);
                    for (int i = 0; i < plates; i++)
                    {
                        float a = (i + v3) * 2.399f;
                        float off = size * (0.2f + 0.5f * ((i * 0.29f + v1) % 1f));
                        Vector3 c = at + n * (size * 0.06f)
                                  + t1 * ((float)Math.Cos(a) * off) + t2 * ((float)Math.Sin(a) * off);
                        float s = size * (0.4f + 0.5f * ((i * 0.41f + v2) % 1f));
                        outp.Add(Seg(c, n, t1, s, s * 0.7f, size * 0.05f, material));
                    }
                    break;
                }

                case Form.Curtain:
                {
                    // Hanging strands of differing length -- the splash-zone drape. Length varies
                    // most here, because a curtain of equal strands reads as a comb.
                    int strands = 3 + (int)(v1 * 4.01f);
                    for (int i = 0; i < strands; i++)
                    {
                        float a = (i + v2) * 2.399f;
                        float off = size * 0.4f * ((i * 0.31f + v3) % 1f);
                        float len = size * (0.4f + 0.9f * ((i * 0.53f + v1) % 1f));
                        Vector3 top = at + t1 * ((float)Math.Cos(a) * off) + t2 * ((float)Math.Sin(a) * off);
                        Vector3 down = -Vector3.Normalize(at.LengthSquared() > 1f ? at : Vector3.Up);
                        outp.Add(Seg(top + down * (len * 0.5f), down, t1,
                                     size * 0.12f, size * 0.09f, len * 0.5f, material));
                    }
                    break;
                }

                case Form.Frond:
                {
                    // A fern rosette: fronds radiating from a crown, each a long thin ellipsoid
                    // leaning outward. Count and lean vary, so no two rosettes match.
                    int fronds = 4 + (int)(v1 * 4.01f);
                    for (int i = 0; i < fronds; i++)
                    {
                        float a = (i + v2) * (6.2831853f / Math.Max(1, fronds)) + v3;
                        Vector3 dir = Vector3.Normalize(
                            n * (0.55f + 0.35f * ((i * 0.37f + v1) % 1f))
                            + t1 * (float)Math.Cos(a) + t2 * (float)Math.Sin(a));
                        float len = size * (0.6f + 0.6f * ((i * 0.43f + v3) % 1f));
                        outp.Add(Seg(at + dir * (len * 0.5f), dir, t1,
                                     size * 0.16f, size * 0.07f, len * 0.5f, material));
                    }
                    break;
                }

                case Form.Trailing:
                {
                    // Ivy over the lip: a chain of small beads descending, drifting sideways as
                    // it falls so it hangs like a runner rather than a plumb line.
                    int beads = 4 + (int)(v3 * 5.01f);
                    Vector3 down = -Vector3.Normalize(at.LengthSquared() > 1f ? at : Vector3.Up);
                    Vector3 drift = t1 * (v1 - 0.5f) + t2 * (v2 - 0.5f);
                    for (int i = 0; i < beads; i++)
                    {
                        float f = (i + 1) / (float)beads;
                        Vector3 c = at + down * (size * f) + drift * (size * f * 0.45f);
                        float s = size * 0.13f * (1.1f - 0.5f * f);     // tapers toward the tip
                        outp.Add(Seg(c, down, t1, s, s * 0.8f, s * 1.4f, material));
                    }
                    break;
                }
            }
        }

        static CaveSegments.Seg Seg(Vector3 centre, Vector3 axis, Vector3 e1,
                                    float ra, float rb, float half, byte material)
        {
            Vector3 a = axis; if (a.LengthSquared() < 1e-6f) a = Vector3.Up; a.Normalize();
            Vector3 x = e1 - a * Vector3.Dot(e1, a);
            if (x.LengthSquared() < 1e-6f) x = Vector3.CalculatePerpendicularVector(a);
            x.Normalize();
            return new CaveSegments.Seg {
                Centre = centre, Axis = a, E1 = x, E2 = Vector3.Cross(a, x),
                RA = Math.Max(0.05f, ra), RB = Math.Max(0.05f, rb), HalfLen = Math.Max(0.05f, half),
                Material = material, IsFill = true };
        }
    }
}
