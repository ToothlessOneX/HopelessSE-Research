using System;
using System.Collections.Generic;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** THE PORT'S ONE REAL IDEA: THE CAVES WERE ALWAYS CAPSULES. ***
    ///
    /// The plugin never stores a cave. It Harmony-patches `MyPlanetStorageProvider.ReadRange` and
    /// asks, per voxel, "is this point inside a passage" -- a DENSITY FIELD evaluated during
    /// generation. A mod cannot do that: the provider type is prohibited, Harmony is prohibited,
    /// and `IMyStorage` is prohibited too, so there is no way to write voxels directly at all.
    /// Only SHAPES can be carved.
    ///
    /// That looked like it would force an approximation, and it does not, because of what
    /// Branchwork actually is. It is not noise. It is a LATTICE OF NODES, each connected to the
    /// node of the coarser cell containing it, with a radius per level and a bend count per link
    /// -- `BranchBend` is literally documented as "capsules per link". The density field is a
    /// rendering of that skeleton, not the thing itself. So enumerating the skeleton and carving
    /// a capsule per segment reproduces the SAME GEOMETRY by a different route, rather than
    /// approximating it.
    ///
    /// Everything here calls Branchwork's own public functions -- CellOf, TryNode, TryParent,
    /// Radius, PointOnLink -- on the verbatim copy of that file. No geometry is reinvented, so
    /// none of its hard-won corrections can be lost in translation.
    ///
    /// WHAT IS GENUINELY LOST, stated rather than hidden: the density field also carries Soft
    /// walls, chambers, strata, joints, rubble and speleothems. A capsule has a hard surface.
    /// Passage LAYOUT and SIZE port exactly; surface TEXTURE does not, and no shape-based carve
    /// can bring it across.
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
    public static class CaveSegments
    {
        /// <summary>
        /// One carve: an ORIENTED TRIAXIAL ELLIPSOID, which is what
        /// MyVoxelBase.RequestVoxelOperationElipsoid takes and what a round capsule could not be.
        /// Centre is planet-relative metres; Axis runs along the passage; E1/E2 span the
        /// cross-section; RA/RB are its two radii and HalfLen covers the step.
        /// </summary>
        public struct Seg
        {
            public Vector3 Centre, Axis, E1, E2;
            public float   RA, RB, HalfLen;
            /// <summary>Material to repaint this surface, or 255 to leave Keen's paint alone.</summary>
            public byte    Material;
            /// <summary>True ADDS rock (dripstone, breakdown) instead of cutting it away.</summary>
            public bool    IsFill;
        }

        /// <summary>
        /// *** SCALLOPS: THE RADII ARE PER CALL, SO A SMALL FLAT ELLIPSOID IS A DISH. ***
        ///
        /// Owner: "you should also be able to resize the elipsoid. I have seen mods do that in
        /// custom drills." That is the piece I was not using. I had been calling
        /// RequestVoxelOperationElipsoid once per segment at one size, as though the shape were
        /// fixed -- but every call takes its own Vector3 of radii, so the same API that carves a
        /// 27 m trunk carves a 1.5 m dish, and a dish pressed into a wall IS a scallop.
        ///
        /// Caverns describes Pockets as "two octaves of ridged noise: solution pockets and
        /// SCALLOPS", and I had written them off as unreachable for a mod. They were never
        /// unreachable; they were one more carve each, and I had not measured whether we could
        /// afford them. Now the mod measures its own carve cost, so it can.
        ///
        /// Flattened along the wall normal -- wide and shallow, not a sphere -- because a
        /// hemisphere gouged out of a wall reads as a bubble and a dish reads as dissolution.
        /// </summary>
        public static void Scallops(CaveParams c, int seed, ref Seg sg, float planetRadius,
                                    Func<Vector3, float> surfaceAt, int perSegment, List<Seg> outp)
        {
            if (perSegment <= 0 || c.Pockets <= 0f) return;
            float meanR = (sg.RA + sg.RB) * 0.5f;
            if (meanR < 2f) return;                     // a crawl has no room for a dish

            for (int i = 0; i < perSegment; i++)
            {
                float th = (i + 0.5f) * MathHelper.TwoPi / perSegment;
                float ca = (float)Math.Cos(th), sa = (float)Math.Sin(th);
                Vector3 n = sg.E1 * ca + sg.E2 * sa;            // outward wall normal
                float wallR = sg.RA * sg.RB
                            / (float)Math.Sqrt(sg.RB*sg.RB*ca*ca + sg.RA*sg.RA*sa*sa);  // ellipse radius at th
                Vector3 onWall = sg.Centre + n * wallR;

                // The plugin's own pocket field decides WHERE a scallop is and how deep, so the
                // spacing and the clustering are its, not a pattern I invented.
                float pk = CaveWall.PocketStrength(c, seed, ref onWall);
                if (pk <= 0.05f) continue;

                float width = MathHelper.Clamp(meanR * 0.28f, 0.8f, 3.5f) * (0.6f + 0.8f * pk);
                float depth = MathHelper.Clamp(width * 0.35f, 0.3f, 1.4f);

                // A scallop has a DEFINITE normal, so the soffit test is exact here: a dish in
                // the roof paints stone, which is the grass-ceiling fix at its finest grain.
                byte smat = CavePaint.For(c, seed, ref onWall, ref n, surfaceAt(onWall));

                outp.Add(new Seg {
                    Material = smat,
                    // Sunk so the dish bites the wall rather than floating in the void.
                    Centre  = onWall + n * (depth * 0.35f),
                    Axis    = n,            // the FLAT axis points into the rock
                    E1      = sg.Axis,
                    E2      = Vector3.Cross(n, sg.Axis),
                    RA      = width,
                    RB      = width * (0.7f + 0.6f * pk),   // not circular: dissolution is not
                    HalfLen = depth });
            }
        }

        /// <summary>
        /// Every capsule whose link belongs to a cell overlapping [relMin, relMax].
        ///
        /// Enumeration is BY CELL, not by sampling the region: a cell's node is guaranteed to lie
        /// in or near its own cell (Branchwork's TryNode comment is an essay on why that property
        /// was hard to get and what broke without it), so walking the cell range that covers the
        /// box finds every link that can reach into it. Cells are widened by one in each
        /// direction so a link whose node sits just outside still contributes the part of itself
        /// that crosses the boundary -- without that, caves stop dead at region edges.
        /// </summary>
        public static void Build(CaveParams c, int seed, float planetRadius,
                                 Func<Vector3, float> surfaceAt,
                                 Vector3 relMin, Vector3 relMax, List<Seg> outp)
        {
            if (c == null || c.Branchwork <= 0f || c.BranchLevels <= 0) return;

            int top = Math.Min(c.MaxCarveLevel, c.BranchLevels - 1);
            for (int level = 0; level <= top; level++)
            {
                float s = Branchwork.CellSize(c, level);
                var lo = new Vector3I((int)Math.Floor(relMin.X / s) - 1,
                                      (int)Math.Floor(relMin.Y / s) - 1,
                                      (int)Math.Floor(relMin.Z / s) - 1);
                var hi = new Vector3I((int)Math.Floor(relMax.X / s) + 1,
                                      (int)Math.Floor(relMax.Y / s) + 1,
                                      (int)Math.Floor(relMax.Z / s) + 1);

                float rHere = Branchwork.Radius(c, level);
                // CLAMP THE PARENT RADIUS TO A LEVEL THAT EXISTS.
                //
                // Radius() happily extrapolates: at BranchGrow 2.6 a "level 3" is 70 m of radius,
                // 140 m wall to wall. But the top level's parent is the SURFACE, not a bigger
                // passage, so tapering toward level+1 there inflated every trunk toward a tunnel
                // that is never carved. Measured: dmax 117 m against a 26 m hall target.
                int up = level + 1; if (up > c.BranchLevels - 1) up = level;
                float rUp = Branchwork.Radius(c, up);   // retained: see the taper note below
                if (rUp < rHere) rUp = rHere;

                Vector3I cell;
                for (cell.Z = lo.Z; cell.Z <= hi.Z; cell.Z++)
                for (cell.Y = lo.Y; cell.Y <= hi.Y; cell.Y++)
                for (cell.X = lo.X; cell.X <= hi.X; cell.X++)
                {
                    Vector3 node, parent;
                    if (!Branchwork.TryNode(c, level, ref cell, seed, planetRadius, out node)) continue;
                    if (Thinned(c, level, ref cell, seed)) continue;
                    if (!Branchwork.TryParent(c, level, ref cell, seed, planetRadius, out parent)) continue;

                    // ---- THE LINK, AS A DENSE MODULATED CHAIN ----
                    //
                    // NOT `BranchBend` capsules. Bend is the plugin's MEANDER resolution -- how
                    // many straight pieces approximate the curve -- and at 3 per link it gives a
                    // smooth tapered tube, which is the v1.7 failure this file exists to avoid.
                    // The chain is stepped at WallStepM instead so every capsule can take its own
                    // radius from CaveWall, and the wall moves at the wavelength of the joints
                    // and pockets rather than once per link.
                    float linkLen = (parent - node).Length();
                    int steps = (int)Math.Ceiling(linkLen / Math.Max(1f, c.WallStepM));
                    if (steps < c.BranchBend) steps = c.BranchBend;   // never coarser than the meander
                    if (steps > 512) steps = 512;                     // a runaway link cannot eat a frame

                    Vector3 prev = node;
                    for (int i = 1; i <= steps; i++)
                    {
                        float t = i / (float)steps;
                        // The centreline is still the plugin's: PointOnLink carries the meander,
                        // so the path is unchanged and only the RADIUS is now alive.
                        Vector3 pt = Branchwork.PointOnLink(c, ref node, ref parent, ref cell, level, t);

                        // *** NO TAPER. THE 0.5 COEFFICIENT WAS MINE AND IT WAS WRONG. ***
                        //
                        // I had `brad = rHere + (rUp - rHere) * tm * 0.5f`, inventing a half-lerp
                        // toward the parent's radius. Measured, that inflated every level-0
                        // tributary from 4 m of radius to as much as 7.2 m along its own length
                        // and pushed the whole distribution up: d10 9.1 m and d50 12.8 m, against
                        // a plugin median clearance recorded at 8.2-10.3 m. A third too wide,
                        // everywhere, because of a coefficient I made up.
                        //
                        // Branchwork does not need it. Each level carves its OWN radius, and a
                        // tributary meeting a trunk is already two overlapping carves at that
                        // junction -- the widening is emergent from the levels overlapping, which
                        // is how the lattice was built to work. `rUp` is kept only for the
                        // junction blend below.
                        float brad = rHere;

                        // CLIP TO THE REGION FIRST. A level-2 link is roughly a kilometre long
                        // and the region is 192 m, so stepping the whole link emitted hundreds of
                        // carves for the twenty that touch it -- 28,362 per region, measured.
                        // Rejecting before the wall sampling also saves four noise evaluations.
                        if (!SegmentTouchesBox(ref prev, ref pt, brad * 1.6f, ref relMin, ref relMax))
                        { prev = pt; continue; }

                        Vector3 mid = (prev + pt) * 0.5f;
                        Vector3 axis = pt - prev;
                        float seglen = axis.Length();
                        if (seglen < 1e-4f) { prev = pt; continue; }
                        axis /= seglen;

                        // *** THE CROSS-SECTION FRAME MUST BE ALIGNED TO THE LOCAL VERTICAL. ***
                        //
                        // The first ellipsoid build used CalculatePerpendicularVector, an
                        // arbitrary perpendicular, and measured an aspect ratio of 1.05 -- the
                        // sections came out round and the ellipsoid bought nothing at all.
                        //
                        // The reason is that the anisotropy is RADIAL. Strata is a function of
                        // r (beds are spherical shells) and Joints are sampled in a frame
                        // stretched 6.7x radially, so both distinguish "up" from "sideways" and
                        // neither distinguishes one arbitrary sideways from another. With a
                        // tilted frame each axis straddled the same bed and the two means came
                        // out equal, which is exactly the cancellation the measurement showed.
                        //
                        // With e2 along the local vertical, sampling at +/-e2 crosses BEDS while
                        // +/-e1 stays within one, so bedding widens the passage horizontally and
                        // a joint extends it vertically -- the real shapes, arising from the
                        // plugin's own terms rather than from an anisotropy factor I invented.
                        Vector3 vert = mid;                      // radial = local "up"
                        float ul = vert.Length();
                        Vector3 e1, e2;
                        if (ul > 1e-3f)
                        {
                            vert /= ul;
                            e2 = vert - axis * Vector3.Dot(vert, axis);  // vertical, minus the axis part
                            float e2l = e2.Length();
                            if (e2l > 1e-3f) { e2 /= e2l; e1 = Vector3.Cross(axis, e2); }
                            else   // the passage runs straight up or down: any frame will do
                            { e1 = Vector3.Normalize(Vector3.CalculatePerpendicularVector(axis));
                              e2 = Vector3.Cross(axis, e1); }
                        }
                        else
                        { e1 = Vector3.Normalize(Vector3.CalculatePerpendicularVector(axis));
                          e2 = Vector3.Cross(axis, e1); }

                        float rA, rB; Vector3 off;
                        CaveWall.CrossSection(c, seed, ref mid, ref e1, ref e2,
                                              planetRadius, brad, out rA, out rB, out off);

                        // ---- THE SEAL, AND THEREFORE THE CAVE MOUTHS ----
                        // Outside mouth country a passage rising into the top Seal metres
                        // pinches shut; inside it, it breaks the surface. Without this the top
                        // level's surface run either never happens (no entrances at all) or
                        // happens everywhere (a shaft under every trunk on the planet).
                        // PER POINT, not per region. A single surface radius for a 192 m box is
                        // wrong by however much the hillside moves across it, which is more than
                        // the seal depth itself -- so mouths opened inside hills and sealed on
                        // ridges. This asks about THIS point.
                        float sR = surfaceAt(mid);
                        if (sR <= 0f) { prev = pt; continue; }     // planet could not answer
                        float seal = CaveWall.SealScale(c, seed, ref mid, sR);
                        if (seal <= 0.02f) { prev = pt; continue; }
                        rA *= seal; rB *= seal;

                        // The whole tube takes one material. Near the surface that is stone --
                        // everything within Keen's layer stack should be, and a uniform repaint
                        // is both correct there and cheaper than splitting the ellipsoid.
                        // Deeper, it is the bedding band for this radius.
                        Vector3 nUp = Vector3.Normalize(mid);
                        byte mat = CavePaint.For(c, seed, ref mid, ref nUp, sR);

                        outp.Add(new Seg {
                            Material = mat,
                            Centre = mid + off, Axis = axis, E1 = e1, E2 = e2,
                            RA = rA, RB = rB,
                            // Overlap the step so consecutive ellipsoids do not leave a ring of
                            // rock between them; they are carves, so overlap costs nothing.
                            HalfLen = seglen * 0.5f + Math.Max(rA, rB) * 0.25f });
                        prev = pt;
                    }
                }
            }
        }

        /// <summary>
        /// Cheap reject: does this capsule's bounding box reach the region at all? Conservative
        /// -- it can say yes for a capsule that only grazes -- which is the right way round,
        /// because a false yes costs one carve and a false no leaves a hole in the cave.
        /// </summary>
        static bool SegmentTouchesBox(ref Vector3 a, ref Vector3 b, float r,
                                      ref Vector3 min, ref Vector3 max)
        {
            float lo, hi;
            lo = Math.Min(a.X, b.X) - r; hi = Math.Max(a.X, b.X) + r;
            if (hi < min.X || lo > max.X) return false;
            lo = Math.Min(a.Y, b.Y) - r; hi = Math.Max(a.Y, b.Y) + r;
            if (hi < min.Y || lo > max.Y) return false;
            lo = Math.Min(a.Z, b.Z) - r; hi = Math.Max(a.Z, b.Z) + r;
            if (hi < min.Z || lo > max.Z) return false;
            return true;
        }

        /// <summary>
        /// DENSITY, AND ONLY DENSITY. Returns true when this node is dropped.
        ///
        /// Applied at level 0 ONLY. Branchwork's guarantee is that following parents reaches the
        /// surface in Levels steps; a level-0 node is a leaf, so removing one cannot sever a path,
        /// because no path routes THROUGH a leaf. Thinning a trunk would orphan everything that
        /// drains into it, which is why this is not "drop a fraction of all nodes" -- the obvious
        /// version of this knob silently disconnects the cave system.
        ///
        /// The decision is a pure hash of the cell, so it is identical on every machine and
        /// stable across reloads: a region carved today and re-carved next session gets the same
        /// network. A random draw here would make caves move, which is the one thing a player
        /// notices immediately.
        /// </summary>
        static bool Thinned(CaveParams c, int level, ref Vector3I cell, int seed)
        {
            if (level != 0) return false;
            if (c.Thin >= 1f) return false;
            if (c.Thin <= 0f) return true;
            float h = CaveNoise.Hash(seed ^ 0x5bd1e995, cell.X, cell.Y, cell.Z);  // -1..1
            return (h * 0.5f + 0.5f) > c.Thin;
        }
    }
}
