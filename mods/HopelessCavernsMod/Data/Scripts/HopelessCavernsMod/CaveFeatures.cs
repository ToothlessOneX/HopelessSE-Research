using System;
using System.Collections.Generic;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** PUTTING ROCK BACK: THE OTHER HALF OF A CAVE. ***
    ///
    /// Owner: "you have the ability to add voxels as well as carve so we could genuinely create
    /// a cave biome like minecraft has." OperationType has Fill as well as Cut, and I had only
    /// ever used Cut. A cave that is purely subtracted is a hole; a cave with dripstone, rubble
    /// and a floor is a place.
    ///
    /// Everything here is ported from CaveField's own terms, including the two bugs its comments
    /// record, because both are mistakes this implementation could trivially repeat:
    ///
    ///   * "every wall in the cave wearing a fuzz of thin blades" (2026-09-08). A stalactite
    ///     needs open space AROUND it, not just rock above it. Beside a vertical wall or inside
    ///     a slot, "is there rock within reach upwards" is usually yes, so sites anchored there
    ///     grow sideways out of every surface. The plugin pays two tangential probes to refuse
    ///     those. This mod does not have to probe at all -- it knows the passage cross-section at
    ///     every station -- so the same refusal is a comparison against RA and RB.
    ///
    ///   * Rubble "simply never ran, at any setting", because FloorLift replaced the density at
    ///     a point with the density FloorLift metres below, and at a lift of 3 that made the
    ///     breakdown test dead on every world. Here they are separate passes over an explicit
    ///     floor, so they cannot cancel each other.
    ///
    /// *** THE SITE FIELD IS A COLUMN, NOT A BLOB, AND THAT IS THE WHOLE TRICK. ***
    /// Sampled in a frame with kr = 0.03 it barely varies along the radius, so one site is a
    /// vertical thread several metres tall. A stalactite hanging from the ceiling and the
    /// stalagmite growing under it therefore SHARE a site and line up, and where the passage is
    /// short enough they meet and become a column without that ever being written down. Copied
    /// exactly; a rounder frame would scatter tips and floor cones independently and the columns
    /// would never happen.
    /// </summary>
    /// *** DORMANT, NOT DEAD. READ THIS BEFORE DELETING ANYTHING HERE. ***
    ///
    /// Nothing in the DEFAULT configuration calls into this file. `Caverns.FindWork` reaches
    /// the furnishing loop that uses it only when `fromNetwork` is true -- that is, when
    /// `Caverns.UseConduits` is ON -- because with conduits off the voxel path and the field
    /// path both `return` before the loop.
    ///
    /// `UseConduits` is currently `false`, so on the owner's world this code does not run.
    /// **That is a switch, not a verdict.** Turning conduits on makes every line of this file
    /// live again, and hollowing it out would break that path silently.
    ///
    /// Recorded 2026-10-11 because I twice described this as "dead code", and was one
    /// instruction away from emptying it on the strength of that description. The standing
    /// lesson it belongs to: a thing that is empty may simply be switched off -- look for the
    /// switch before calling it a defect, and before removing it.
    ///
    /// Its effects are NOT missing from the current world: `FloorLift`, `Rubble` and
    /// `Speleothems` are implemented independently inside `CaveSampler.Density`, and scallops
    /// are the `Pockets` term. If conduits are ever enabled, note that BOTH implementations
    /// would then apply and would double up.
    public static class CaveFeatures
    {
        const int SDrip = 0x2b1e4f77, SDripLen = 0x6d9f23a1, SRubble = 0x3b67ae86;
        const int SVine = 0x11c3a95d;

        static void Frame(ref Vector3 rel, float r, float planetR, float kr, float scale,
                          out float x, out float y, out float z)
        {
            float m = (planetR + kr * (r - planetR)) / r / scale;
            x = rel.X * m; y = rel.Y * m; z = rel.Z * m;
        }

        /// <summary>
        /// Dripstone for one passage station: a stalactite, a stalagmite, or the column they
        /// become when the passage is short enough for them to meet.
        /// </summary>
        public static void Dripstone(CaveParams c, int seed, ref CaveSegments.Seg sg,
                                     float planetR, byte material, List<CaveSegments.Seg> outp)
        {
            if (c.Speleothems <= 0f || c.SpeleothemLength <= 0.5f) return;

            Vector3 rel = sg.Centre;
            float r = rel.Length();
            if (r < 1f) return;
            Vector3 up = rel / r;

            float sx, sy, sz; Frame(ref rel, r, planetR, 0.03f, 2.5f, out sx, out sy, out sz);
            float ridge = 1f - Math.Abs(CaveNoise.Noise3(seed ^ SDrip, sx + 61.7f, sy - 22.3f, sz + 14.1f));

            // The plugin's threshold, unchanged. It is deliberately severe -- about 95% of sites
            // are rejected here -- and its comment records why: an earlier version was tuned
            // against percentage of open VOLUME, which is the wrong metric, because a one-voxel
            // shell on every surface is a tiny volume and a total visual takeover. Tuned against
            // wall coverage instead.
            float th = 0.972f - 0.030f * c.Speleothems;
            if (ridge <= th) return;
            float strength = (ridge - th) / (1f - th);

            float lenN = CaveNoise.Noise3(seed ^ SDripLen, sx * 0.4f + 5.5f, sy * 0.4f + 9.9f, sz * 0.4f - 3.3f);
            float reach = c.SpeleothemLength * (0.45f + 0.55f * (lenN * 0.5f + 0.5f));
            if (reach < 0.5f) return;

            // ---- THE FUZZ-OF-BLADES REFUSAL, done by knowing rather than probing ----
            // A formation needs open space around it. The plugin spends two tangential density
            // probes to find that out; the cross-section is already here, so a site in a slot or
            // against a wall is simply one whose passage is too narrow for its own reach.
            float halfW = Math.Min(sg.RA, sg.RB);
            if (halfW < reach * 0.5f) return;

            // The ceiling and floor of THIS station, along the local vertical. The ellipse radius
            // in the vertical direction is what the tip hangs from.
            float cosv = Math.Abs(Vector3.Dot(up, sg.E2));
            float vR = sg.RA * sg.RB / (float)Math.Sqrt(
                       sg.RB * sg.RB * (1f - cosv) * (1f - cosv) + sg.RA * sg.RA * cosv * cosv);
            if (vR < 1f) return;

            float tipW = MathHelper.Clamp(0.25f + 0.55f * strength, 0.2f, 1.1f);
            float span = vR * 2f;

            // A COLUMN when the two would meet, which is a consequence of the shared site rather
            // than a special case: if the pair's combined reach spans the passage, fill it.
            // The column test, scaled by the floor budget: at a lower `SpeleothemFloor` a
            // site has to be in a genuinely short passage before it bridges it, so columns
            // go back to being a feature instead of a thicket.
            float fl = c.SpeleothemFloor < 0f ? 0f : (c.SpeleothemFloor > 1f ? 1f : c.SpeleothemFloor);
            if (reach * 1.6f * fl >= span)
            {
                outp.Add(Fill(sg.Centre, up, sg.E1, tipW * 0.9f, tipW * 0.9f, vR, material));
                return;
            }

            // Stalactite: hangs from the roof, thickest at the root.
            float sLen = Math.Min(reach, vR * 0.8f);
            outp.Add(Fill(sg.Centre + up * (vR - sLen * 0.5f), up, sg.E1, tipW, tipW, sLen * 0.5f, material));

            // Stalagmite: shorter, because drip builds slower than it hangs. Same site, so it is
            // directly underneath -- which is the column mechanism in its unmet form.
            // Stalagmite length carries the same factor. The stalactite above is NOT
            // scaled: the ceiling is the part he likes and the part that does not block.
            float gLen = sLen * (0.45f + 0.35f * strength) * fl;
            if (gLen > 0.4f)
                outp.Add(Fill(sg.Centre - up * (vR - gLen * 0.5f), up, sg.E1,
                              tipW * 1.25f, tipW * 1.25f, gLen * 0.5f, material));
        }

        /// <summary>
        /// Breakdown: blocky rock put back on the floor. The plugin's Rubble is a 4 m blob noise
        /// wherever the floor is within 3 m, and the stones in the owner's photograph are that
        /// -- not resolved boulders. 4 m blobs are what this fills.
        /// </summary>
        public static void Rubble(CaveParams c, int seed, ref CaveSegments.Seg sg,
                                  float planetR, byte material, List<CaveSegments.Seg> outp)
        {
            if (c.Rubble <= 0f) return;
            Vector3 rel = sg.Centre;
            float r = rel.Length();
            if (r < 1f) return;
            Vector3 up = rel / r;

            float bx, by, bz; Frame(ref rel, r, planetR, 1f, 4f, out bx, out by, out bz);
            float bl = CaveNoise.Noise3(seed ^ SRubble, bx + 3.7f, by - 8.1f, bz + 2.9f) * 0.5f + 0.5f;
            float th = 0.75f - 0.35f * c.Rubble;
            if (bl <= th) return;

            float cosv = Math.Abs(Vector3.Dot(up, sg.E2));
            float vR = sg.RA * sg.RB / (float)Math.Sqrt(
                       sg.RB * sg.RB * (1f - cosv) * (1f - cosv) + sg.RA * sg.RA * cosv * cosv);
            if (vR < 1.5f) return;

            float size = MathHelper.Clamp(1.2f + 2.2f * (bl - th) / (1f - th), 0.8f, 3.0f);
            // Sunk into the floor so it reads as breakdown resting there, not as a ball dropped
            // in the passage.
            outp.Add(Fill(sg.Centre - up * (vR - size * 0.35f), up, sg.E1,
                          size, size * 0.8f, size * 0.6f, material));
        }

        /// <summary>
        /// *** VINES -- OURS, AND ONLY WHERE LIGHT REACHES. ***
        ///
        /// Not a port: HopelessCaverns has no vegetation term. It is possible here because Fill
        /// and Paint together can do something the density field could not do cheaply -- hang a
        /// thin strand of a DIFFERENT MATERIAL in open air.
        ///
        /// The gate is daylight, not water. Dripstone grows wherever water drips, which is most
        /// of a cave system; growth needs light, so it belongs within VineDaylightM of the
        /// surface and nowhere else. Hanging vines in a chamber eight hundred metres down would
        /// be the vegetation equivalent of the grass ceiling -- the giveaway that nobody thought
        /// about why the thing is there.
        ///
        /// They hang from the ROOF only (the dot test against local up), they are thin, and they
        /// are painted rather than left as stone, which is the whole point of the owner's note:
        /// the material byte makes a strand read as growth instead of as a rock icicle.
        /// </summary>
        public static void Vines(CaveParams c, int seed, ref CaveSegments.Seg sg,
                                 float planetR, Func<Vector3, float> surfaceAt, byte material,
                                 List<CaveSegments.Seg> outp)
        {
            if (!CaveFlora.Enabled) return;   // voxel flora removed -- see CaveFlora.Enabled
            if (c.Vines <= 0f || material == 255) return;
            Vector3 rel = sg.Centre;
            float r = rel.Length();
            if (r < 1f) return;

            float surfaceR = surfaceAt(sg.Centre);
            if (surfaceR <= 0f) return;
            // GROWTH IS DECIDED BY THE BIOME MODEL, not by a depth cutoff.
            //
            // The first version gated vines on "within VineDaylightM of the surface", which is
            // wrong in both directions: it hangs vines in a sealed pocket five metres down with
            // no opening above it, and it cannot tell a floor from a ceiling. CaveBiome.Growth
            // asks whether there is LIGHT here and whether this face could hold anything, which
            // is what actually decides where a plant is.
            Vector3 up = rel / r;
            Vector3 face = up;                       // a vine hangs from the roof
            float lit = CaveBiome.Growth(c, seed, ref rel, ref face, surfaceR);
            if (lit <= 0.05f) return;
            float vx, vy, vz; Frame(ref rel, r, planetR, 0.06f, 1.8f, out vx, out vy, out vz);
            float n = CaveNoise.Noise3(seed ^ SVine, vx + 12.3f, vy - 5.1f, vz + 7.9f) * 0.5f + 0.5f;
            float th = 1f - 0.45f * c.Vines * lit;
            if (n <= th) return;

            float cosv = Math.Abs(Vector3.Dot(up, sg.E2));
            float vR = sg.RA * sg.RB / (float)Math.Sqrt(
                       sg.RB * sg.RB * (1f - cosv) * (1f - cosv) + sg.RA * sg.RA * cosv * cosv);
            if (vR < 1.5f) return;

            float len = Math.Min(c.VineLength * (0.5f + 0.5f * lit), vR * 0.75f);
            if (len < 0.6f) return;
            float w = MathHelper.Clamp(0.22f + 0.2f * (n - th) / (1f - th), 0.18f, 0.5f);

            outp.Add(Fill(sg.Centre + up * (vR - len * 0.5f), up, sg.E1, w, w, len * 0.5f, material));
        }

        /// <summary>
        /// *** THE FLOOR: FLAT FLOORS, ROUND ROOFS. ***
        ///
        /// CaveField's header states the whole feature in one line -- "a point is cave only if
        /// the point FloorLift metres below is cave too: flat floors, round roofs" -- and it is
        /// the difference between a passage and a pipe. A round-bottomed tube cannot be walked
        /// along, reads as plumbing rather than geology, and is the shape no cave has, because
        /// anything that falls or washes along a passage collects in the bottom of it.
        ///
        /// The plugin gets this by asking its density field about a point below. A carve cannot
        /// ask, so it FILLS: a shallow lens of rock laid in the bottom of the tube, FloorLift
        /// deep, as wide as the passage. Being an ellipsoid it rounds up to meet the walls
        /// instead of ending in a seam, which is what a sediment floor does anyway.
        ///
        /// It is also why Rubble is a SEPARATE pass here. The plugin's note records that Rubble
        /// "simply never ran, at any setting" because FloorLift replaced the density at a point
        /// with the density below it, killing the breakdown test on every world with a lift of
        /// 3 or more. Two independent fills cannot cancel one another that way.
        /// </summary>
        public static void Floor(CaveParams c, int seed, ref CaveSegments.Seg sg,
                                 byte material, List<CaveSegments.Seg> outp)
        {
            if (c.FloorLift <= 0.1f) return;

            Vector3 rel = sg.Centre;
            float r = rel.Length();
            if (r < 1f) return;
            Vector3 up = rel / r;

            // How far the wall is straight down from the axis, for THIS cross-section.
            float cosv = Math.Abs(Vector3.Dot(up, sg.E2));
            float vR = sg.RA * sg.RB / (float)Math.Sqrt(
                       sg.RB * sg.RB * (1f - cosv) * (1f - cosv) + sg.RA * sg.RA * cosv * cosv);

            // CAPPED SO IT CANNOT SEAL -- NOT SO IT STAYS WALKABLE.
            //
            // This cap used to keep 2.5 m of headroom, reasoning from the gauge's on-foot
            // target. The owner: "the jetpack will handle that so we dont need every meter to
            // be walkable." He is right and the constraint was mine: vertical scale is
            // traversable, and real caves are mostly climbed rather than walked. The cap now
            // only stops a floor filling its own passage solid.
            //
            // ORIGINAL NOTE, kept because the measurement behind it still stands:
            //
            // The first version capped the lift at 0.66 of the half-height, and measured p05
            // headroom of 1.3 m at 300 m depth: a 1.9 m tributary took a 0.64 m floor and became
            // uncrawlable. A proportional cap cannot express "a person has to fit" -- a person
            // is an absolute size -- so it quietly seals exactly the narrow passages that most
            // need to stay passable. The gauge's on-foot target is the right bound.
            float lift = Math.Min(c.FloorLift, 2f * vR - c.MinHeadroomM);   // MinHeadroomM is now a seal guard, not a walking target
            if (lift < 0.4f) return;      // nothing worth laying, and nothing sealed

            // Widest where the passage is widest, so the floor meets the walls rather than
            // sitting in the tube like a plank.
            float halfW = Math.Max(sg.RA, sg.RB) * 0.95f;

            outp.Add(Fill(sg.Centre - up * (vR - lift * 0.5f), up, sg.E1,
                          halfW, halfW, lift * 0.5f, material));
        }

        static CaveSegments.Seg Fill(Vector3 centre, Vector3 axis, Vector3 e1,
                                     float ra, float rb, float half, byte material)
        {
            Vector3 e2 = Vector3.Cross(axis, e1);
            return new CaveSegments.Seg {
                Centre = centre, Axis = axis, E1 = e1, E2 = e2,
                RA = ra, RB = rb, HalfLen = half,
                Material = material, IsFill = true };
        }
        /// <summary>Flora sites tried per passage segment, spread as a helix so they do not ring.</summary>
        public static int FloraSitesPerSegment = 10;

        /// <summary>Counters, so "flora is working" is a number and not a claim.</summary>
        public static long FloraTried, FloraGrown, FloraNoMaterial, FloraNoKind;

        /// <summary>
        /// *** THE SEVEN COMMUNITIES, ON THE PATH THAT ACTUALLY CARVES. ***
        ///
        /// `CaveFlora.Pick` was called from exactly one place -- `FieldCarver` -- and with the
        /// conduit network doing the carving (and the owner's live config setting
        /// `Branchwork = 0`, which makes `CaveSegments.Build` return immediately) that path is
        /// dead code. So every one of the seven light-zoned communities, the BCRA illuminance
        /// windows they were fitted to, the solved 3.7-radii absorption and the measured result
        /// that algae appear on 22 faces toward the entrance and 0 away from it, were all
        /// attached to something that never runs in game.
        ///
        /// That is the third time replacing the generator orphaned its consumers: `find` first,
        /// then the paint and the furnishing, now the flora. The rule is recorded; this is the
        /// last consumer it had left.
        ///
        /// Sites are walked around the cross-section exactly as `Scallops` walks it, which also
        /// settles the normal convention: `E1*cos + E2*sin` points from the axis out to the wall,
        /// i.e. INTO the rock, which is the face direction `CaveBiome.Material` and
        /// `CaveFlora.Pick` both expect (+1 dot up = a soffit, -1 = a floor).
        ///
        /// Entrances are deliberately NOT excluded: ferns and ivy at a cave mouth is the
        /// brightest band of the zonation, not a defect.
        /// </summary>
        public static void Grow(CaveParams c, int seed, ref CaveSegments.Seg sg,
                                float planetR, Func<Vector3, float> surfaceAt,
                                List<CaveSegments.Seg> outp)
        {
            if (!CaveFlora.Enabled) return;   // voxel flora removed -- see CaveFlora.Enabled
            if (!CaveBiome.Enabled) return;
            int n = FloraSitesPerSegment;
            if (n <= 0) return;

            float meanR = (sg.RA + sg.RB) * 0.5f;
            if (meanR < 0.8f) return;                 // a crawl too tight for anything to grow in

            for (int i = 0; i < n; i++)
            {
                float t = (i + 0.5f) / n;
                // A helix: ten sites in a ring at the same station would read as a pattern.
                double th = t * MathHelper.TwoPi * 2.3;
                float ca = (float)Math.Cos(th), sa = (float)Math.Sin(th);

                Vector3 face = sg.E1 * ca + sg.E2 * sa;            // axis -> wall = into the rock
                float wallR = sg.RA * sg.RB
                            / (float)Math.Sqrt(sg.RB * sg.RB * ca * ca + sg.RA * sg.RA * sa * sa);
                Vector3 onWall = sg.Centre
                               + sg.Axis * ((t - 0.5f) * 2f * sg.HalfLen)
                               + face * wallR;

                float surfaceR = surfaceAt(onWall);
                if (surfaceR <= 0f) continue;                      // planet declined
                if (surfaceR - onWall.Length() < 1.0f) continue;    // do not grow through the ground

                FloraTried++;

                // REAL ILLUMINANCE from the conduit network: path from daylight, passage radius
                // and the light lost at every joint bend.
                float lux = CaveBiome.LuxFor(c, seed, ref onWall, surfaceR, surfaceAt);
                float wet = CaveBiome.Moisture(c, ref onWall, surfaceR);
                Vector3 toExit;
                CaveBiome.TryExitDir(ref onWall, out toExit);

                int kind = CaveFlora.Pick(seed, ref onWall, ref face, toExit, lux, wet);
                if (kind < 0) { FloraNoKind++; continue; }
                byte fm = CaveFlora.MaterialOf(kind);
                if (fm == 255) { FloraNoMaterial++; continue; }

                // Seat it ON the wall, a touch inside the void, so it is rooted and not floating.
                Vector3 seat = onWall - face * 0.3f;
                CaveFlora.Build(kind, seed, ref seat, ref face, lux, fm, outp);
                FloraGrown++;
            }
        }

    }
}
