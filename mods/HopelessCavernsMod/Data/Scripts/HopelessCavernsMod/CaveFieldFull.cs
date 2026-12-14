using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// The cave function, in a planet's own voxel space. PURE: no game types
    /// beyond VRageMath, so it is benchmarked, checked and DRAWN offline
    /// exactly as the plugin calls it (test/Bench.cs, test/Agree.cs,
    /// test/Slice.cs).
    ///
    /// v0.6 "KARST". Density() returns 0..1 (0 rock, 1 open, 0.5 = the wall)
    /// as the MAX of several soft fields, the way Minecraft 1.18 combines its
    /// cave density functions and the way real solution caves stack:
    ///
    ///   TUBES     two-band worms (Minecraft "spaghetti"): cave where the two
    ///             noise fields a, b are both near zero. Round cross-section,
    ///             soft wall, domain-warped so they meander, width varied by
    ///             a slow noise, mildly layered so they run level (phreatic
    ///             tubes follow bedding).
    ///   CANYONS   the same construction sampled in a frame stretched along
    ///             the radial axis, so the passages are tall narrow slots
    ///             (vadose canyons). Where a canyon crosses a tube you get the
    ///             keyhole profile of real caves. Gated by a region noise so
    ///             they exist in some areas only.
    ///   ROOMS     blob noise above a threshold: chambers. Sampled flattened
    ///             (wide low halls, breakdown rooms) with thin level stone
    ///             layers put back inside them (Minecraft's cave_layer term).
    ///   PITS      blob noise stretched vertically whose threshold drops
    ///             towards the surface (Minecraft's cave_entrance + gradient):
    ///             sinkholes and shafts that open UPWARD into daylight and
    ///             pinch out below, meeting the tubes.
    ///   REGIONS   a very slow noise scales Width and tube Scale per region
    ///             (Minecraft's rarity select) and gates canyons and pits, so
    ///             cave country and caveless country both exist.
    ///   ROUGH     small-scale noise added to every wall coordinate:
    ///             scalloped, ragged walls (Minecraft's spaghetti_roughness).
    ///   FLOOR     a point is cave only if the point FloorLift metres straight
    ///             below is cave too: flat floors, round roofs.
    ///
    /// ANISOTROPY ON A SPHERE. "Stretch the radial axis" cannot be done by
    /// scaling the position vector (that is a uniform scale). It is done by
    /// mapping p to n * (R + kr*(r-R)): a sphere whose radial spacing is
    /// scaled by kr while tangential spacing stays 1, smooth everywhere, no
    /// seams. kr < 1 stretches features radially (canyons, pits); kr > 1
    /// flattens them (rooms, layers).
    ///
    /// COST. Every noise field is read through a NoiseCache: the eight
    /// lattice corners of the current cell are kept, so consecutive voxels
    /// in a block re-hash only when they cross a cell. The cached value is
    /// bit for bit the plain value (test/Agree.cs).
    ///
    /// WHERE. Only within DepthMetres below the local surface (the postfix
    /// decides that) and only where the generator's own content is non-zero.
    ///
    /// DETERMINISM. Everything hangs off a seed derived from the generator
    /// name and the storage size, so the same planet gets the same caves on
    /// every load and every client running the plugin, and NOTHING is stored
    /// in the save.
    /// </summary>
    public sealed class CaveParams
    {
        public float Width = 0.12f;       // tube half-width in noise units ("big": 16 m median passages, 41 m at the 90th percentile)
        public float Scale = 300f;        // tube wavelength in metres
        // HOW DEEP THE CAVES GO, AND WHY IT IS NO LONGER 900.
        //
        // 900 m was never a limit anyone found; it was the number the plugin started
        // with. On a 61 km planet it is a 1.5% skin, and everything below it was
        // untouched rock nobody could tell from the core.
        //
        // NOTHING IN THE ENGINE BOUNDS THIS. MyPlanetShapeProvider.SignedDistanceLocal
        // returns "fully inside" for anything under InnerRadius - lodVoxelSize, the exact
        // centre included: there is no core, no inner cutoff, no depth clamp. Natural
        // gravity is defined all the way down too -- constant to InnerRadius, then a
        // linear ramp floored at 1% (MySphericalNaturalGravityComponent), so 6 km down is
        // still 90% g.
        //
        // AND IT IS NOT A COST. Measured over 24 directions, one 33^3 LOD 0 block:
        // 9.3 ms at 30 m, 9.6 ms at 2 km, 9.5 ms at 20 km, 9.5 ms at 40 km -- flat at
        // about 265 ns/voxel wherever you stand. A deep block costs what a shallow block
        // costs, and you only pay for blocks somebody is standing in. What the old cull
        // was really protecting was KEEN's shortcut (one BoundingSphere.Contains and a
        // BlockFillContent for any deep request over 8 voxels), and that is a cost paid
        // only where a player has gone.
        //
        // 6 km IS A STARTING POINT, NOT A LIMIT. It is about three times the deepest cave
        // on Earth, a real descent rather than a basement, and it leaves the journey to
        // the centre to the traverse rather than to noise. /caverns set depth now takes
        // anything up to 120,000 -- past the surface radius of any planet, which simply
        // means "all of it", because Carve measures depth from the local surface.
        public float DepthMetres = 6000f; // only this far below the local surface
        // THE LAST STRETCH CLOSES INSTEAD OF BEING SLICED.
        //
        // Density is scaled by k = 1 - into/Taper over the last Taper metres. The wall
        // sits at 0.5, so even a full-strength passage is solid rock once k drops below a
        // half -- which means everything is CLOSED by the halfway point and the lower half
        // of the taper is a solid basement. That is deliberate: it guarantees the cull
        // shell at DepthMetres is buried in rock and can never be a floor you stand on.
        public float Taper = 900f;        // metres at the BOTTOM of the band over which caves pinch out (0 = the old hard shell)

        // THE TRAVERSE (see src/DeepShaft.cs) -- a shaft clean through the planet, whose
        // connectivity is geometric rather than statistical. OFF until it has been flown:
        // it is the one feature here that changes a world at every depth at once, and
        // shipping it on by default before anyone has been down one would be a guess.
        // BRANCHWORK (see src/Branchwork.cs) -- the cave as a TREE rather than as
        // unstructured worms. Palmer makes branchwork the dominant pattern of real
        // caves; what this plugin generated before was closer to a hypogene maze.
        //
        // OFF BY DEFAULT while it is unflown. It does not modify the worm field, it
        // stands beside it, so turning it on adds a tree and turning Width to 0 leaves
        // the tree alone. That lets both be looked at in the same world.
        public float Branchwork = 0f;       // 0 = off; 1 = on (a scale on the whole network)
        public int BranchLevels = 3;        // tributary / branch / trunk
        public int BranchFactor = 3;        // cells per level; radius grows by factor^1.2 a level
        public float BranchCell = 110f;     // metres, the finest cell
        public float BranchRadius = 1.6f;   // metres, a level-0 tributary (a crawl)
        public float BranchGrow = 2.9f;     // radius multiplier per level: 1.6 -> 4.6 -> 13.5 m trunk
        public float BranchWall = 2.5f;     // metres of soft wall outside the passage
        public float BranchJitter = 0.75f;  // 0 = dead on the lattice, 1 = anywhere in the cell
        // MEANDER. A passage from node to parent is a straight capsule, and the first
        // render showed exactly that: arrowheads of dead-straight tributaries
        // converging on a point. Real passages wander. Warping the QUERY point before
        // the distance test bends every segment at once for three noise samples, and
        // because the warp is a continuous invertible map of space it cannot break the
        // connectivity the tree is built on -- the carved set is the preimage of a
        // connected tube under a homeomorphism, which is connected. BranchMeander is
        // held below BranchMeanderScale/4 so the Jacobian stays invertible; test
        // Branch.cs checks that numerically rather than taking the algebra on trust.
        public float BranchMeander = 16f;   // metres a link's midpoint may swing sideways
        public int BranchBend = 3;          // capsules per link: 1 is a straight tube
        public float BranchTop = 90f;       // metres below the reference radius for the first horizon
        public float BranchSpacing = 70f;   // metres between cave horizons (former base levels)
        // HOW DEEP THE HORIZONS GO. (v1.6.3)
        //
        // 0 = AS DEEP AS THE BODY ALLOWS, which is the setting for a generated
        // system. The old fixed count of 5 put the deepest passage at
        // BranchTop + 4*Spacing = 370 m, the top 0.6% of a 60 km world -- correct
        // for Palmer branchwork on Earth, where rock below the water table is
        // under pressure and stays shut. These planets have no pressure gradient,
        // so there is nothing to stop water having worked its way through over
        // geological time, and nothing in the code either: kLo/kHi come from the
        // CELL's own depth range, so raising this costs NOTHING per block. It only
        // stops the clamp truncating.
        public int BranchHorizons = 5;

        // The innermost fraction of the radius left solid, so the very centre is
        // not a single point every passage converges on. 0 = carve to the centre.
        public float BranchCore = 0.05f;
        /// <summary>
        /// The fraction of lattice junctions that open into a chamber (0 = off, the
        /// pre-1.7 tree of plain corridors). The chamber is 1.7x to 3.4x the radius of
        /// the passage that made it, so it scales with the level: a crawl junction is a
        /// room you can stand up in, a trunk junction is a hall you can fly a ship into.
        /// </summary>
        public float BranchRooms = 0.5f;
        public int BranchLevelDrop = 1;     // horizons a level descends: trunks sit below tributaries

        /// <summary>
        /// *** THE MASTER TRUNK. 0 = off, 1 = a passage as wide as the trunk itself. ***
        ///
        /// Owner, 2026-10-10: *"I want to travel for miles within cave systems."*
        ///
        /// Without this, Branchwork is a FOREST, not a network. Every node drains to its parent
        /// and the top-level node runs radially to the surface -- so a connected cave system is
        /// exactly one top-level cell's subtree, and at the tuned numbers that cell is 1,170 m
        /// across. Measured over a 5 km cube on 2026-10-10: 159 top-level trees, collapsing to
        /// 38 systems ONLY because 246 capsules from neighbouring trees happened to cross. Miles
        /// of connected cave existed, but by accident -- change any radius or jitter and it is
        /// gone, which is not a feature, it is luck that has not run out yet.
        ///
        /// Real karst does not work that way either. A mature system has a MASTER CONDUIT -- one
        /// trunk running kilometres along a bedding horizon, with the tributary network hanging
        /// off it. Mammoth Cave is tens of kilometres of exactly that. The mod had every part of
        /// that picture except the master conduit.
        ///
        /// So each top-level cell gets ONE lateral link to a neighbouring top-level cell, chosen
        /// by hash from the directions that lie ALONG the local horizon rather than across it,
        /// so the master passage stays sub-horizontal instead of stair-stepping down. One edge
        /// per cell is a mean degree of about two once both endpoints are counted, which is the
        /// threshold where a lattice graph forms one giant component -- the trunk network
        /// becomes continuous rather than a set of basins.
        ///
        /// WHAT IT COSTS: one extra node evaluation per gathered top cell in a skeleton build,
        /// and about 0.17% more open volume per top cell (a 1,170 m run at 27 m radius inside a
        /// 1,170 m cube). The surface run is UNTOUCHED, so every system still has its own mouth
        /// and nothing becomes unreachable.
        /// </summary>
        public float TrunkLink = 1f;

        public int Traverses = 0;         // how many shafts through the planet (0 = off)
        // BIG ENOUGH TO FLY A SHIP THROUGH, WHICH IS AN ARITHMETIC QUESTION.
        //
        // The mesher's wall sits where density crosses 0.5, and the wall term ramps 1 to
        // 0 across TraverseWall -- so the OPEN radius is Bore + Wall/2, and the flyable
        // diameter is twice that: 2 * (60 + 10) = 140 m at these numbers.
        //
        // Against that: a large-grid block is 2.5 m, so 140 m is 56 blocks across. A big
        // hauler is twenty-odd blocks wide, which leaves more than its own width of
        // clearance on either side at 100 m/s -- the speed that makes the crossing twenty
        // minutes rather than an afternoon. The first draft was 24 m bore, 48 m across:
        // fine on foot, and a tunnel you would clip a wing on.
        //
        // It also has to survive the coarse rings. At LOD 5 a voxel is 32 m, so 140 m is
        // four voxels across and the mean-of-7 estimator still carries it; the 48 m draft
        // was one and a half and would have flickered out at distance.
        public float TraverseBore = 60f;  // metres of guaranteed clear bore around the centreline
        public float TraverseWall = 20f;  // metres of soft wall outside it (open radius is Bore + Wall/2)
        public float TraverseHalo = 600f; // metres around the axis where ordinary cave generates at ANY depth
        public int MaxLod = 5;            // 32 m voxels can still carry a 16 m passage, so distant terrain does not pop
        public int SeedOffset = 0;
        // shape
        public float Round = 1f;          // 1 circular tube, 0 square band
        public float Soft = 0.15f;        // wall ramp, fraction of the radius (a soft wall blurs the definition terms)
        public float Wobble = 0.35f;      // domain warp amplitude, in warp wavelengths
        public float Layering = 0.3f;     // radial term keeping tubes near level shells (0.6 squashes them flat)
        public float WidthVar = 0.5f;     // slow width variation 0..1
        public float Chambers = 0.4f;     // rooms 0..1
        public float FloorLift = 0f;      // metres clipped off the bottom of every passage (0 = off)
        // karst (v0.6)
        public float Regions = 0.6f;      // 0 uniform .. 1 strongly regional: width/scale vary by area, canyons and pits gated
        public float Canyons = 0.5f;      // 0 none .. 1 many tall narrow vadose slots
        public float Pits = 0.5f;         // 0 none .. 1 many sinkholes/shafts opening at the surface
        public float PitDepth = 120f;     // metres below the surface where pits pinch out
        public float Rough = 0.5f;        // wall roughness 0..1
        public float RoomLayers = 0.5f;   // thin level stone layers left inside rooms 0..1
        // definition (v0.7): the rock's structure carved into every wall
        public float Strata = 1.5f;       // metres: bedding ledges, hard beds stand proud of soft beds (0 = off)
        public float StrataPeriod = 5f;   // metres between beds
        public float Joints = 0.6f;       // 0..1: vertical fissures cut into the walls along joints
        public float JointDepth = 1.5f;   // metres a fissure cuts in
        public float Pockets = 1.2f;      // metres: solution pockets and scallops (0 = off)
        public float Rubble = 0.35f;      // 0..1: breakdown blocks on the floor
        // the surface (v1.1): how much of it the caves are allowed to break through
        public float Mouths = 0.3f;       // 0..1: fraction of the surface that is cave-mouth country (1 = everywhere, the pre-1.1 look)
        public float Seal = 60f;          // metres of unbroken crust outside mouth country; caves pinch out as they rise into it

        // TREES ON AIR. The environment scatter places items from the HEIGHTMAP and never
        // reads a voxel, so a cave mouth leaves trees standing on nothing. See TreeGuard.cs.
        // OFF by default: it has never run in a world, and it works by swapping the surface
        // material, which may feed more than the scatter.
        public bool TreeGuard = true;                // ON since 1.7.1 -- see TreeGuard.cs for why it was off and why that was wrong
        public string TreeGuardMaterial = "Stone";   // what bare ground over a cave reads as
        public float TreeGuardProbe = 6f;            // metres below the surface to treat as "no floor here"

        // formations (v1.2)
        public float Speleothems = 0.35f;   // 0..1: how much of the ceiling and floor grows dripstone (0 = off)
        public float SpeleothemLength = 4f; // metres: the longest a stalactite or stalagmite reaches

        /// <summary>
        /// *** HOW MUCH OF THE DRIPSTONE BUDGET GOES ON THE FLOOR. 1 = as before. ***
        ///
        /// Owner, 2026-10-11: *"The only thing I would change is making things less spiky
        /// especially the cave floor as it makes it hard to traverse"*.
        ///
        /// MEASURED in his live world with `/caverns floor`: 48.8% of adjacent metres of
        /// floor are a step of 1 m or more -- a climb, not a stride -- mean step 0.70 m,
        /// p99 4.00 m, max 7.00 m. The floor is not rough, it is OBSTRUCTED.
        ///
        /// His tune is `Speleothems = 0.5`, `SpeleothemLength = 5`. One site emits BOTH a
        /// stalactite and a stalagmite, and becomes a floor-to-ceiling COLUMN whenever
        /// `reach * 1.6 >= span` -- with reach 2.25-5 m that is any passage under about 8 m
        /// tall, which is most of them. So the floor carries stalagmites up to ~4 m plus
        /// columns through most passages, plus 4 m breakdown blobs from `Rubble`.
        ///
        /// WHY A FLOOR-ONLY KNOB RATHER THAN LOWERING `Speleothems`: a stalactite hangs from
        /// the roof and costs him nothing to walk under. The drama is all overhead; the
        /// obstruction is all underfoot. Dropping `Speleothems` would take both, and he has
        /// said his tune is exaggerated on purpose. This takes only what he is tripping over.
        ///
        /// It scales the stalagmite's length and the column threshold. Stalactites are
        /// untouched at any value.
        ///
        /// 0.45 is a STARTING POINT, not a tuned value -- the honest way to set it is to
        /// carve fresh ground and re-run `/caverns floor` against the 48.8% above. There is
        /// no closed form from this knob to a step histogram, so it gets measured.
        /// </summary>
        /// *** DEFAULT PUT BACK TO 1 (NO CHANGE) WITHIN MINUTES OF SHIPPING 0.45. ***
        ///
        /// He then sent two screenshots of "my favorite features in the room" and there is
        /// NO DRIPSTONE IN EITHER ONE. A flat pale bench with a defined rim, a skylight to
        /// open sky, heavy strata banding on the walls, and scattered breakdown boulders on
        /// the bench. Not one stalagmite, not one column.
        ///
        /// So the floor he is tripping over is probably not the floor I just "fixed". The
        /// visible obstruction is BREAKDOWN -- which he has now shown me is a feature he
        /// likes -- and the broken rim around the bench, which the 48 m probe grid would
        /// have covered along with the flat part.
        ///
        /// Shipping 0.45 was me doing the same thing a fourth time today: taking a plausible
        /// mechanism, matching it to a number (p99 step 4.00 m against SpeleothemLength),
        /// and changing his look before the mechanism was confirmed. The parameter match is
        /// real and still suggestive. It is not evidence that dripstone is what is in his
        /// way HERE.
        ///
        /// The knob stays, because it is correct and it costs nothing at 1. The DEFAULT goes
        /// back until a probe says dripstone is the obstruction.
        /// 0.3. On the field path dripstone is live, and `SpeleothemLength` is 5 m -- a
        /// forest of 5 m stalagmites is not a floor anyone drives across. Stalactites keep
        /// their full length; this is the floor side only.
        public float SpeleothemFloor = 0.3f;

        /// <summary>
        /// *** RELIEF ON AN UP-FACING SURFACE. 1 = as before, 0 = a bare floor. ***
        ///
        /// Owner, 2026-10-11, with ten reference photographs of real caves: *"the spiky
        /// floor needs toned down. you mentioned the carve being orientation blind. we need
        /// to fix that ... the last 2 show a dry smoothe sand floor"*.
        ///
        /// The photographs all say the same thing and it is a rule, not a preference: in a
        /// real cave the relief is on the CEILING and the WALLS. Stalactites hang in
        /// thousands; the floor beneath them is sand, silt, flowstone or a boulder pile, and
        /// it is smooth or gently rolling. Floors are where sediment LANDS. Nothing
        /// accumulates on a ceiling, so the ceiling keeps every bit of its structure.
        ///
        /// Our relief terms were orientation-blind: the same joints and pockets that make a
        /// wall magnificent were cut into the floor, where they are 2 m teeth you trip over.
        /// He tuned them looking at walls, which is the only place he ever LOOKED at them.
        ///
        /// WHICH TERMS THIS TOUCHES, and why not all three:
        ///   Joints  -- ridged noise stretched 7x RADIALLY, so it varies fast laterally.
        ///              On a wall: vertical fissures. On a floor: lateral teeth, cut
        ///              `JointDepth` deep. His `JointDepth` is 2.0 m and the measured p90
        ///              floor step is 2.00 m. ATTENUATED.
        ///   Pockets -- isotropic ridged noise at 1.6 m, so it pits every surface equally,
        ///              floor included. ATTENUATED.
        ///   Strata  -- samples `r / StrataPeriod`: a 1-D function of RADIUS, i.e.
        ///              spherical shells. On a wall that is horizontal bedding ledges; on a
        ///              near-horizontal floor it is almost CONSTANT and cannot make it
        ///              spiky. The measured floor had no 7 m periodicity, which is the same
        ///              fact from the other end. LEFT ALONE -- it is the banding he likes.
        /// </summary>
        public float FloorRelief = 0.3f;

        /// <summary>
        /// How far above a point to look for void when deciding "is this a floor", in
        /// metres. Bigger reads the room rather than the bump it is standing on.
        /// </summary>
        public float FloorProbeM = 2.5f;

        /// <summary>
        /// *** SEDIMENT: HOW FAR SIDEWAYS THE FLOOR IS LEVELLED, IN METRES. 0 = off. ***
        ///
        /// Owner, 2026-10-11: *"i also need the ability for players to drive through the
        /// caves and having the floor littered with spikes and rubble would prevent that ...
        /// alot of the floor needs to look like the one in this picture"* -- a smooth,
        /// continuous, gently rippled sand floor running wall to wall.
        ///
        /// THIS IS A DIFFERENT OPERATION FROM `FloorLift` AND THAT IS THE WHOLE POINT.
        /// `FloorLift` makes a point rock if the point L BELOW it is rock, which fills
        /// depressions and raises the floor -- it TRANSLATES the surface and keeps its shape.
        /// It is why 2 m joint slots get buried while the plates between them keep standing,
        /// and why the measured p90 step stayed at 2.00 m under a 3 m lift.
        ///
        /// Sand does not translate a surface, it LEVELS one. So this takes the minimum
        /// openness over a horizontal neighbourhood: a point with rock beside it at the same
        /// height becomes rock. That fills the gaps BETWEEN the teeth and leaves a continuous
        /// surface at tooth height, which is what a sand floor is.
        ///
        /// It cannot flood a passage, by construction rather than by a cap: the minimum is
        /// taken over points at the SAME height, so open air in mid-passage has open air
        /// beside it and stays open. Only ground that is already mostly rock closes up.
        ///
        /// Gated on the same up-facing test as `FloorRelief`, so walls and ceilings never
        /// see it -- a lateral minimum on a ceiling would thicken it, which is nonsense.
        /// </summary>
        /// 4 m, raised from 2.5. `Rubble` is a 4 m blob noise, so a 2.5 m lateral reach
        /// could fill gaps BETWEEN boulders but not span one. Measured before the change:
        /// DRIVABLE 3.5% of columns, largest connected patch 23 m2 of 2304.
        public float FloorSediment = 4f;

        /// <summary>
        /// *** HOW MUCH OF THE FLOOR CLUTTER SURVIVES. 1 = as before. ***
        ///
        /// Owner, 2026-10-11: *"the rubble and dripstone need to be more sparce"* -- stated
        /// as a DRIVING requirement, not a look one: *"i also need the ability for players to
        /// drive through the caves"*.
        ///
        /// This is sparsity, not removal. His reference photographs are full of breakdown
        /// piles and columns, and he has called the boulders a favourite feature. What a
        /// rover needs is not a bare floor but a floor where the clutter is in CLUMPS with
        /// clear ground between them -- which is also what the photographs show, and what a
        /// continuous blob noise at a low threshold does not give.
        ///
        /// It raises the acceptance threshold on the breakdown blob noise, so the strongest
        /// sites still build piles and the marginal ones stop firing.
        /// </summary>
        public float FloorClutter = 0.45f;

        /// Half-width of the breakdown boulder's density ramp, in noise units, which is what
        /// turns a boulder from a block into a mound. 0.30 against the hardcoded 0.06 it
        /// replaces. Raising it flattens the flanks without moving the footprint; lowering it
        /// sharpens them. Tuned against `/caverns floor` step distribution, not by eye.
        public float RubbleFlank = 0.30f;

        // structure (v1.2)
        // NO KEYHOLE PARAMETER, AND THE REASON IS WORTH KEEPING.
        //
        // A keyhole -- a round phreatic tube with a vadose slot cut down its floor -- is
        // the most recognisable cross-section in a limestone cave, and three designs for
        // it were built and measured and all three were rejected by the regression:
        //
        //   1. A narrower worm sampled in a radially stretched FRAME. The coordinates
        //      here are two hundred wavelengths from the planet centre, so a metric
        //      changed by half a per cent slides the field a whole wavelength: 13% of
        //      slots landed under a passage. Same trap the Regions comment warns about.
        //   2. The same field sampled at an offset RADIUS. Better (38%), then exactly
        //      zero once the layering term was carried across honestly -- with Layering
        //      on, the tube moves radially, so "the same worm lower down" is a different
        //      passage.
        //   3. An asymmetric cross-section, stretching the band along a on the side the
        //      layering says is downhill. Measured height:width went 2.53 -> 2.32: it
        //      made passages WIDER, not deeper, which is the opposite of a keyhole.
        //
        // Why 3 fails is the general answer: a = noise + Layering*sin(2*pi*r/Scale), and
        // at the shipped numbers the radial part is about a quarter of it. NEITHER
        // cross-section axis of this field is radial, so there is no "down" to stretch
        // along. A real keyhole needs the tube rebuilt with one cross-section axis
        // genuinely radial. That is a change to the shape of every existing seed, so it
        // is a deliberate piece of work and not a parameter, and it is not done here.
        public float Avens = 0.3f;        // 0..1: blind shafts rising from a passage that never reach the surface

        // the player's lamp (v1.3; renamed from Torch* in 1.5.1) -- cosmetic, client-side, not part of the field
        public float LampRange = 0f;      // metres; 0 = the game's own 35 m, untouched
        public float LampCone = 40f;      // half-angle in degrees; stock is 68, smaller is a tighter beam
        public float LampBrightness = 0f;  // 0 = leave the game's intensity alone
        public float LampGlow = 0f;       // metres of point light around you; 0 = leave alone

        // ore vaults (v1.6). These change MATERIAL only and never content, so none of
        // them can move a wall -- but they do change what a player sees, so they are in
        // the fingerprint like everything else that is not the lamp.
        public float Ore = 0f;            // 0..1: fraction of lattice cells holding a vault (0 = off)
        public float OreSpacing = 1200f;  // metres between candidate vault cells
        public float OreRadius = 14f;     // metres: how big a pocket is
        public float OreBand = 40f;       // metres of slack either side of the band depth
        public float OreDepth = 0f;       // metres below the surface; 0 = half of DepthMetres
        public string OreSubtype = "Iron_02";

        // hydrology (v1.2)
        public float WaterTable = 0f;     // metres below the local surface where the water table sits (0 = off, the pre-1.2 look)

        // wall paint (v1.6.1) -- see src/WallPaint.cs. Keen paints its layer stack
        // (grass, soil, snow) for the first ~22 m, so a shallow cave mouth or an aven
        // roof comes out with a GRASS CEILING. This repaints a cave face that
        // ColossusScale's own rule would not leave as grass: a soffit, or a face
        // steeper than 28 degrees. Gentle floors keep Keen's paint.
        public float WallPaint = 1f;            // 0 = off (the pre-1.6.1 look: materials untouched)
        public string WallMaterial = "Stone";   // what a soffit or steep cave face paints as

        // ================= MOD-ONLY KNOBS =================
        // Not in the plugin. These exist because a mod CARVES a field instead of generating it,
        // so it needs budget and safety limits the plugin never did. Kept together and labelled
        // so nobody later reads them as part of the tuned look.

        /// <summary>Deepest Branchwork level carved as an explicit skeleton.</summary>
        public int   MaxCarveLevel = 2;
        /// <summary>Metres between carves along a skeleton link -- the detail resolution.</summary>
        public float WallStepM = 3f;
        /// <summary>Most the definition terms may move a wall, in units of passage radius.</summary>
        public float MaxWallShift = 0.5f;
        /// <summary>Fraction of finest-level skeleton nodes kept. 1 = the full network.</summary>
        public float Thin = 1f;
        /// <summary>Headroom a laid floor must leave: the gauge's on-foot target.</summary>
        public float MinHeadroomM = 1.0f;   // a seal guard only: the jetpack handles vertical scale

        // Vines are ours, not the plugin's -- see the note in CaveFeatures.
        public float  Vines = 0.6f;
        public float  VineLength = 3.5f;
        public float  VineDaylightM = 45f;
        public string VineMaterial = "Rocks_grass";

        public CaveParams Copy() { return (CaveParams)MemberwiseClone(); }

        public CaveParams Clone() { return (CaveParams)MemberwiseClone(); }

        // ---------------------------------------------------------------------
        // SIZE IS RELATIVE TO THE BODY. (v1.6.3)
        //
        // Every metre value in this class was tuned on a ~60 km planet, and for
        // years that was the only size there was. A generated system is not: it
        // has 4 km moons alongside 60 km worlds, and an absolute 900 m sleeve on
        // a 4 km moon is a quarter of its radius. The body does not get caves --
        // it gets hollowed, because the FEATURES are the size of the WORLD.
        //
        // This is not a depth cap. A traverse or a branchwork trunk is still
        // allowed clean through a body -- that was never the problem and
        // test/Through.cs still has to pass. What changes is that a small body
        // gets proportionally smaller passages, so a through-cave on a moon is a
        // crawl you squeeze along, not a tunnel you fly a ship down.
        //
        // Dimensionless terms (Width in noise units, Soft, Wobble, Chambers,
        // Regions, Rough, Joints, Avens, Speleothems, Mouths, Ore fraction) are
        // NOT touched: they describe character, not size.
        //
        // ScaleFloor stops a tiny body collapsing to microscopic detail the
        // clipmap cannot render; ScaleCeil keeps big worlds at the tuned look
        // rather than growing caves without limit.
        public float ScaleRadius = 60000f;  // the radius these metres were tuned for; 0 = no scaling
        public float ScaleFloor  = 0.45f;
        public float ScaleCeil   = 1.0f;

        public float SizeFactor(float planetRadius)
        {
            if (ScaleRadius <= 0f || planetRadius <= 0f) return 1f;
            float k = planetRadius / ScaleRadius;
            if (k < ScaleFloor) k = ScaleFloor;
            if (k > ScaleCeil)  k = ScaleCeil;
            return k;
        }

        /// <summary>
        /// A copy scaled to this body. WHAT SCALES IS THE PLANET, NOT THE CAVE.
        ///
        /// The first version of this method multiplied every metre by k, which is the
        /// obvious reading of "scale to the body" and is wrong. A player is 1.8 m on a
        /// 60 km world and 1.8 m on a 5.9 km one; so is a small grid, a drill and a
        /// jetpack. At the 0.18 floor the old code turned a 1.6 m tributary into 0.29 m
        /// -- under a single voxel, so it carved nothing at all -- and a 13.5 m trunk
        /// into 2.4 m. That is the whole of "I did not see any caves" on the moons, and
        /// it also shrank the lattice CELL to 19.8 m, which is what made the skeleton
        /// cache thrash and cost 701 s of worker time in one session.
        ///
        /// So only the terms that are measured against the WORLD scale: how deep the
        /// cave country reaches, how far apart regional features sit, where the water
        /// table is. Everything that a person walks through keeps the size it was tuned
        /// at.
        /// </summary>
        public CaveParams ScaledTo(float planetRadius)
        {
            float k = SizeFactor(planetRadius);
            if (k >= 0.999f && k <= 1.001f) return this;
            var p = Clone();
            // PLANET-RELATIVE: depth bands, regional spacing, the water table.
            p.Scale *= k;
            p.DepthMetres *= k;  p.Taper *= k;        p.TraverseHalo *= k;
            p.WaterTable *= k;   p.OreSpacing *= k;   p.OreDepth *= k;
            // HUMAN-SCALE, LEFT ALONE: BranchCell, BranchRadius, BranchWall,
            // BranchMeander, BranchTop, BranchSpacing, TraverseBore, TraverseWall,
            // FloorLift, PitDepth, Seal, Strata, StrataPeriod, JointDepth, Pockets,
            // SpeleothemLength, OreRadius, TreeGuardProbe.
            return p;
        }

        /// <summary>The v0.4 look: square band, hard wall, nothing else.</summary>
        //
        // THE THREE LEGACY PRESETS TURN THE v1.2 TERMS OFF EXPLICITLY. Each of them is a
        // promise about a look that shipped -- "the v0.4 look", "the v0.5 look" -- and a
        // preset that quietly grew stalactites the day a new field was added would not be
        // that look any more. A new default belongs in the DEFAULTS, not in the presets
        // that exist to reproduce the past.
        public static CaveParams Classic() { return new CaveParams { Round = 0f, Soft = 0f, Wobble = 0f, Layering = 0f, WidthVar = 0f, Chambers = 0f, FloorLift = 0f, Regions = 0f, Canyons = 0f, Pits = 0f, Rough = 0f, RoomLayers = 0f, Strata = 0f, Joints = 0f, Pockets = 0f, Rubble = 0f, Mouths = 1f, Speleothems = 0f, Avens = 0f, WaterTable = 0f }; }
        /// <summary>The v0.5 look: round warped tubes with rooms, no karst terms, no definition.</summary>
        public static CaveParams Tubes() { return new CaveParams { Soft = 0.25f, Regions = 0f, Canyons = 0f, Pits = 0f, Rough = 0f, RoomLayers = 0f, Strata = 0f, Joints = 0f, Pockets = 0f, Rubble = 0f, Mouths = 1f, Speleothems = 0f, Avens = 0f, WaterTable = 0f }; }
        /// <summary>The v0.6 look: karst fields, smooth walls.</summary>
        public static CaveParams Karst() { return new CaveParams { Soft = 0.25f, Strata = 0f, Joints = 0f, Pockets = 0f, Rubble = 0f, Mouths = 1f, Speleothems = 0f, Avens = 0f, WaterTable = 0f }; }

        /// <summary>
        /// A LAVA TUBE, which is not a karst cave and should not be built out of karst terms.
        ///
        /// A limestone cave is dissolved out of rock over a long time by water finding
        /// every joint and bed, and the result is a branching, textured, many-levelled
        /// network -- which is what every other preset here makes. A lava tube is the
        /// opposite: the crust of a single flow chills and the still-molten rock inside
        /// drains away, leaving ONE long smooth conduit. It was made once, quickly, by
        /// something that did not care about the joints.
        ///
        /// So the whole karst apparatus is switched off rather than turned down. No
        /// bedding, no jointing, no solution pockets, no dripstone -- basalt does not do
        /// any of that. Big Scale and low Wobble give the long straight run; Round 1 and
        /// low Rough give the glazed tube; Layering keeps it near one level, because a
        /// flow follows the ground. What is left on is Rubble, for the breakdown piles
        /// where the roof has fallen in, and Pits, which on a lava tube read as the
        /// skylights those collapses open. Chambers stay low: a tube widens, it does not
        /// branch into a chamber network.
        /// </summary>
        public static CaveParams LavaTube()
        {
            return new CaveParams
            {
                Width = 0.09f, Scale = 700f, DepthMetres = 400f, MaxLod = 5,
                Round = 1f, Soft = 0.10f, Wobble = 0.10f, Layering = 0.55f, WidthVar = 0.35f,
                Chambers = 0.12f, FloorLift = 3f,
                Regions = 0.35f, Canyons = 0f, Pits = 0.35f, PitDepth = 60f, Rough = 0.12f, RoomLayers = 0f,
                Strata = 0f, StrataPeriod = 5f, Joints = 0f, JointDepth = 0f, Pockets = 0f, Rubble = 0.55f,
                Mouths = 0.35f, Seal = 40f,
                Speleothems = 0f, SpeleothemLength = 0f,
                Avens = 0.15f,
                WaterTable = 0f
            };
        }
    }

    /// <summary>Value noise: trilinear interpolation of a hashed lattice, in [-1,1]. Hash/Noise3 are the definition; NoiseCache is the fast path.</summary>
    public static class CaveNoise
    {
        public static float Hash(int seed, int x, int y, int z)
        {
            unchecked
            {
                uint h = (uint)seed;
                h ^= (uint)x * 0x8da6b343u; h ^= (uint)y * 0xd8163841u; h ^= (uint)z * 0xcb1ab31fu;
                h *= 0x9E3779B1u; h ^= h >> 15; h *= 0x85EBCA77u; h ^= h >> 13;
                return (h & 0xFFFFFF) / 8388607.5f - 1f;
            }
        }
        public static float Smooth(float t) { return t * t * (3f - 2f * t); }
        public static float Lerp3(float c000, float c100, float c010, float c110, float c001, float c101, float c011, float c111, float fx, float fy, float fz)
        {
            float x00 = c000 + (c100 - c000) * fx, x10 = c010 + (c110 - c010) * fx;
            float x01 = c001 + (c101 - c001) * fx, x11 = c011 + (c111 - c011) * fx;
            float y0v = x00 + (x10 - x00) * fy, y1v = x01 + (x11 - x01) * fy;
            return y0v + (y1v - y0v) * fz;
        }
        public static float Noise3(int seed, float x, float y, float z)
        {
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y), z0 = (int)Math.Floor(z);
            return Lerp3(Hash(seed, x0, y0, z0), Hash(seed, x0 + 1, y0, z0), Hash(seed, x0, y0 + 1, z0), Hash(seed, x0 + 1, y0 + 1, z0),
                         Hash(seed, x0, y0, z0 + 1), Hash(seed, x0 + 1, y0, z0 + 1), Hash(seed, x0, y0 + 1, z0 + 1), Hash(seed, x0 + 1, y0 + 1, z0 + 1),
                         Smooth(x - x0), Smooth(y - y0), Smooth(z - z0));
        }
    }

    /// <summary>
    /// One noise field with its current lattice cell's eight corners cached.
    /// Sample() == CaveNoise.Noise3(seed, ...) bit for bit.
    ///
    /// CaveSampler is constructed once per ReadRange request, but the generator calls
    /// ReadRange continuously while streaming a planet. Constructing its 24-25 caches
    /// for every 33^3 block was allocation churn on the voxel workers, not new cave
    /// work. Rent() gives each worker one cache per noise seed; a cache's last lattice
    /// cell is only a memoized value, so sharing it between sequential samplers with
    /// the same seed cannot change a sample. The pool is thread-local: no lock, no
    /// cross-worker mutable state, and no fixed-cap fallback that could quietly turn
    /// the fast path off on a multi-planet save.
    /// </summary>
    public sealed class NoiseCache
    {
        private static Dictionary<int, NoiseCache> _threadPool;   // [ThreadStatic] removed: a mod has no worker threads and the attribute is prohibited
        private readonly int _seed;
        private int _x0 = int.MinValue, _y0, _z0;
        private float c000, c100, c010, c110, c001, c101, c011, c111;
        public NoiseCache(int seed) { _seed = seed; }

        /// <summary>
        /// *** A PRIVATE SET OF CACHES, FOR A WORKER ONLY. ***
        ///
        /// The static pool below is correct on one thread and is left exactly as it is, because
        /// that is the path the game runs and it must not change. It is NOT safe on two: `Rent`
        /// hands every caller the SAME cache object, so two samplers that each believe their
        /// caches are private share a memoized lattice cell. Measured, two threads, 120,000
        /// points: **7,897 values wrong, worst error 1.000000** -- a full open-to-solid flip --
        /// and 3 of 800 concurrent constructions threw on the Dictionary itself.
        ///
        /// A worker therefore constructs its sampler with `privateCaches: true` and shares
        /// nothing. Nothing else changes, and a mod with no worker threads running pays nothing.
        /// </summary>
        public sealed class Pool
        {
            private readonly Dictionary<int, NoiseCache> _bySeed = new Dictionary<int, NoiseCache>();
            public NoiseCache Rent(int seed)
            {
                NoiseCache cache;
                if (_bySeed.TryGetValue(seed, out cache)) return cache;
                cache = new NoiseCache(seed);
                _bySeed.Add(seed, cache);
                return cache;
            }
            public int Count { get { return _bySeed.Count; } }
        }

        /// <summary>Return this worker's cache for a deterministic noise seed.</summary>
        public static NoiseCache Rent(int seed)
        {
            var pool = _threadPool;
            if (pool == null) { pool = new Dictionary<int, NoiseCache>(); _threadPool = pool; }
            NoiseCache cache;
            if (pool.TryGetValue(seed, out cache)) return cache;
            cache = new NoiseCache(seed);
            pool.Add(seed, cache);
            return cache;
        }

        public float Sample(float x, float y, float z)
        {
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y), z0 = (int)Math.Floor(z);
            if (x0 != _x0 || y0 != _y0 || z0 != _z0)
            {
                _x0 = x0; _y0 = y0; _z0 = z0;
                c000 = CaveNoise.Hash(_seed, x0, y0, z0);         c100 = CaveNoise.Hash(_seed, x0 + 1, y0, z0);
                c010 = CaveNoise.Hash(_seed, x0, y0 + 1, z0);     c110 = CaveNoise.Hash(_seed, x0 + 1, y0 + 1, z0);
                c001 = CaveNoise.Hash(_seed, x0, y0, z0 + 1);     c101 = CaveNoise.Hash(_seed, x0 + 1, y0, z0 + 1);
                c011 = CaveNoise.Hash(_seed, x0, y0 + 1, z0 + 1); c111 = CaveNoise.Hash(_seed, x0 + 1, y0 + 1, z0 + 1);
            }
            return CaveNoise.Lerp3(c000, c100, c010, c110, c001, c101, c011, c111, CaveNoise.Smooth(x - x0), CaveNoise.Smooth(y - y0), CaveNoise.Smooth(z - z0));
        }
    }

    /// <summary>
    /// ONE RULE: which worlds it applies to, and what the caves do there.
    ///
    /// ORDER IS NOT SEMANTIC, AND THAT IS A DELIBERATE CHOICE. The obvious design is a
    /// list where the first match wins, and it has two problems. The small one is that
    /// writing "ProcSys_*" above "ProcSys_Volcanic" silently stops the volcanic rule ever
    /// applying, and nothing tells you. The large one is the fingerprint: if order decides
    /// the answer then order must be hashed, and two people who typed the same rules in a
    /// different order would carve differently -- correctly reported as a mismatch, but a
    /// mismatch they cannot see by reading their two config files side by side.
    ///
    /// So the MOST SPECIFIC rule wins instead, whatever order it sits in. Exact name beats
    /// a wildcard; a longer literal beats a shorter one. The list is a set, the fingerprint
    /// sorts it, and two configs with the same rules agree no matter how they were typed.
    /// </summary>
    public static class CaveField
    {
        public static int Seed(string generator, Vector3I storageSize, int offset)
        {
            unchecked
            {
                int h = 17;
                if (generator != null) foreach (char c in generator) h = h * 31 + c;
                h = h * 31 + storageSize.X; h = h * 31 + storageSize.Y; h = h * 31 + storageSize.Z;
                return h ^ (offset * 0x2545F491);
            }
        }
        // names kept for the tests
        public static float Hash(int seed, int x, int y, int z) { return CaveNoise.Hash(seed, x, y, z); }
        public static float Noise3(int seed, float x, float y, float z) { return CaveNoise.Noise3(seed, x, y, z); }

        /// <summary>
        /// The version of the CARVE, which is not the version of the build. Two people
        /// playing together need the same field, not the same package: a Torch server on
        /// 1.3.0-dedicated and a Pulsar client on 1.3.0 carve identical rock, and a
        /// fingerprint that disagreed about that would be worse than no fingerprint. So
        /// this string lives in the one file the Agree test proves is the same on both
        /// sides, and it is bumped when the field changes, not when a package does.
        /// </summary>
        /// 1.4 moved the sample point. Every voxel used to be sampled at its CENTRE
        /// (index * size + size/2); Keen samples the lattice VERTEX. MyPlanetShapeProvider
        /// .ReadContentRange computes localPos = MinInLod * lodVoxelSize - m_translation and
        /// then steps by lodVoxelSize per voxel, with no half added anywhere -- so the cave
        /// field sat half a voxel away from the terrain's own distance field, and the offset
        /// GREW with detail level: 0.5 m at LOD 0, 16 m at LOD 5. That is a second source of
        /// LOD disagreement on top of the one 1.1.1 fixed. Corrected in 1.4, which moves every
        /// existing cave by half a voxel -- hence the version bump, so the fingerprint says so
        /// out loud instead of two people quietly disagreeing about where the wall is.
        public const string FieldVersion = "1.7";

        /// <summary>
        /// The storage-local position of voxel index v at this LOD -- the ONE place either
        /// edition is allowed to answer that question, so the two builds cannot drift on it.
        ///
        /// It matches Keen exactly. MyPlanetShapeProvider.ReadContentRange builds
        ///     localPos = MinInLod * (1 << (Lod & 31)) - m_translation
        /// and walks it by one voxel size per step, so the distance field is sampled at the
        /// lattice VERTEX. Adding half a voxel (which this did until 1.4) put the cave field
        /// somewhere Keen never evaluates, and because the offset is half of 2^lod it also
        /// meant a coarse read and a fine read of the same ground sampled different points:
        /// 16 m apart at LOD 5. Both are why the seam work was never quite finished.
        /// </summary>
        public static Vector3 VoxelPosition(ref Vector3I v, int lodIndex)
        {
            int voxel = 1 << lodIndex;
            return new Vector3(v.X * voxel, v.Y * voxel, v.Z * voxel);
        }

        /// <summary>
        /// Eight hex characters over the settings that decide the shape of the rock.
        /// If two people show the same eight characters they will dig into the same
        /// caves; if they differ, one of them will walk into a wall the other cannot see.
        ///
        /// TORCH SETTINGS ARE DELIBERATELY EXCLUDED. The lamp is a light on one player's
        /// own client; it moves no voxels. Folding it in would report a mismatch between
        /// two players whose caves are identical and one of whom simply likes a longer
        /// beam, which trains people to ignore the one check that matters. Anything named
        /// Lamp* is skipped by NAME, so a future lamp setting is excluded automatically
        /// and nobody has to remember this paragraph.
        ///
        /// These were called Torch* until 1.5.1. In Space Engineers modding "Torch" is the
        /// dedicated server host, so TorchRange in a config file read as a server setting to
        /// everyone including the author. Old config files still load: see the legacy
        /// elements on Plugin.Config.
        /// </summary>
        /// <summary>
        /// STUBBED FOR THE MOD. The real one hashes every setting with SHA256 so a config change
        /// can be detected; System.Security.Cryptography is not on the script whitelist, and the
        /// fingerprint is a diagnostic rather than part of the field, so nothing in the carve
        /// depends on it.
        /// </summary>
        public static string Fingerprint(CaveParams p) { return "fp-unavailable-in-mod"; }
    }

    /// <summary>
    /// The cave function proper. One instance per ReadRange call (or per
    /// finder scan / slice); holds the seed, the parameters, the planet
    /// centre and radius, the local surface radius, and one NoiseCache per
    /// field. Not shared between threads.
    /// </summary>
    public sealed class CaveSampler
    {
        const int SWarp = 0x1b873593, SWidth = 0x27d4eb2f, SB = 0x5bd1e995, SRoom = 0x165667b1, SRegion = 0x3c6ef372,
                  SCanA = 0x7f4a7c15, SCanB = 0x2545f491, SCanGate = 0x1f83d9ab, SPit = 0x5be0cd19, SPitGate = 0x6a09e667, SRough = 0x0bb67ae8, SLayer = 0x03c6ef37,
                  SStrata = 0x510e527f, SStrataLat = 0x1b05688c, SJoint = 0x1f83d9ac, SPock1 = 0x5be0cd1a, SPock2 = 0x6a09e668, SRubble = 0x3b67ae86,
                  SMouth = 0x2f6d1c4b,
                  SDrip = 0x1e3779b9, SDripLen = 0x05ebca6b, SAven = 0x42b2ae35;

        private readonly CaveParams _c;
        private readonly int _seed;        // the traverse axis comes from the seed, not from a noise cache
        private readonly Vector3 _centre;
        private readonly float _R;            // planet reference radius (for the anisotropic frame)
        private float _surfaceR;              // local surface radius, set per block / per point
        private readonly NoiseCache _wx, _wy, _wz, _a, _b, _wid, _room, _reg, _ca, _cb, _cgate, _pit, _pgate, _rough, _layer;
        private readonly NoiseCache _strata, _strataLat, _joint, _pock1, _pock2, _rubble, _mouth;
        // RENTED ONLY IF USED. A sampler is built per ReadRange -- per 33^3 block, on a
        // voxel worker thread -- so even the thread-local pool must not accumulate
        // feature-specific caches for features this world has switched off. Measured
        // before pooling: creating these unconditionally cost 25% on a preset with
        // every v1.2 term OFF, which is a bill nobody had agreed to pay.
        private readonly NoiseCache _drip, _dripLen, _aven;
        private readonly float _mouthTh;      // noise threshold above which the surface is mouth country

        /// <summary>Non-null ONLY for a worker's sampler; null means the shared static pool.</summary>
        private readonly NoiseCache.Pool _pool;
        /// <summary>Non-null ONLY for a worker's sampler; null means Branchwork's shared cache.</summary>
        private readonly Branchwork.Cache _branch;

        /// <summary>
        /// Set for the duration of ONE re-evaluation, by `Density`, when it has established
        /// that the point sits on an up-facing surface. `Detail` multiplies the joint and
        /// pocket terms by it.
        ///
        /// An instance field and not a static: every worker thread owns its own
        /// `CaveSampler` (that is what `privateCaches` is for), so this needs no
        /// synchronisation and `[ThreadStatic]` is not whitelisted anyway.
        /// </summary>
        private float _floorAtten = 1f;
        /// <summary>True when this sampler shares nothing and may be used off the game thread.</summary>
        public bool IsPrivate { get { return _pool != null; } }

        public CaveSampler(int seed, CaveParams c, Vector3 centre, float planetRadius)
            : this(seed, c, centre, planetRadius, false) { }

        /// <summary>
        /// `privateCaches: true` gives this sampler its own noise and skeleton caches so it can
        /// be driven from a worker thread. False -- the default, and every existing call site --
        /// takes the shared statics exactly as before.
        /// </summary>
        public CaveSampler(int seed, CaveParams c, Vector3 centre, float planetRadius, bool privateCaches)
        {
            if (privateCaches) { _pool = new NoiseCache.Pool(); _branch = new Branchwork.Cache(); }
            _c = c; _seed = seed; _centre = centre; _R = planetRadius; _surfaceR = planetRadius;
            _wx = RentCache(seed ^ SWarp); _wy = RentCache(seed ^ unchecked(SWarp * 3)); _wz = RentCache(seed ^ unchecked(SWarp * 5));
            _a = RentCache(seed); _b = RentCache(seed ^ SB); _wid = RentCache(seed ^ SWidth); _room = RentCache(seed ^ SRoom);
            _reg = RentCache(seed ^ SRegion); _ca = RentCache(seed ^ SCanA); _cb = RentCache(seed ^ SCanB); _cgate = RentCache(seed ^ SCanGate);
            _pit = RentCache(seed ^ SPit); _pgate = RentCache(seed ^ SPitGate); _rough = RentCache(seed ^ SRough); _layer = RentCache(seed ^ SLayer);
            _strata = RentCache(seed ^ SStrata); _strataLat = RentCache(seed ^ SStrataLat); _joint = RentCache(seed ^ SJoint);
            _pock1 = RentCache(seed ^ SPock1); _pock2 = RentCache(seed ^ SPock2); _rubble = RentCache(seed ^ SRubble);
            _mouth = RentCache(seed ^ SMouth); _mouthTh = MouthThreshold(c.Mouths);
            if (c.Speleothems > 0f && c.SpeleothemLength > 0.5f)
            {
                _drip = RentCache(seed ^ SDrip); _dripLen = RentCache(seed ^ SDripLen);
            }
            if (c.Avens > 0f) _aven = RentCache(seed ^ SAven);
        }

        /// <summary>Shared pool, or this sampler's own when it was built for a worker.</summary>
        private NoiseCache RentCache(int seed)
        { return _pool != null ? _pool.Rent(seed) : NoiseCache.Rent(seed); }

        // The value noise is not uniform on [-1,1]: it is bell-shaped, so "a third of the surface" is not
        // "noise above one third". Measured on 400,000 samples: the fraction of the field above a threshold.
        // FILLED ELEMENT BY ELEMENT -- the ONLY change to these two lines, and it changes no
        // value. `float[] x = { ... }` compiles to RuntimeHelpers.InitializeArray with a
        // System.RuntimeFieldHandle operand, which the whitelist gate flags as denied. The
        // numbers are the plugin's, untouched.
        private static readonly float[] MouthQ = new float[15];
        private static readonly float[] MouthT = new float[15];
        static CaveSampler()
        {
            MouthQ[0]=0f;    MouthQ[1]=0.05f; MouthQ[2]=0.1f;  MouthQ[3]=0.15f; MouthQ[4]=0.2f;
            MouthQ[5]=0.3f;  MouthQ[6]=0.4f;  MouthQ[7]=0.5f;  MouthQ[8]=0.6f;  MouthQ[9]=0.7f;
            MouthQ[10]=0.8f; MouthQ[11]=0.85f;MouthQ[12]=0.9f; MouthQ[13]=0.95f;MouthQ[14]=1f;
            MouthT[0]=1.001f;  MouthT[1]=0.612f;  MouthT[2]=0.493f;  MouthT[3]=0.405f;
            MouthT[4]=0.332f;  MouthT[5]=0.209f;  MouthT[6]=0.102f;  MouthT[7]=0f;
            MouthT[8]=-0.100f; MouthT[9]=-0.208f; MouthT[10]=-0.331f;MouthT[11]=-0.404f;
            MouthT[12]=-0.491f;MouthT[13]=-0.612f;MouthT[14]=-1.001f;
        }

        /// <summary>The noise threshold that leaves the given fraction of the surface as mouth country.</summary>
        public static float MouthThreshold(float fraction)
        {
            float q = MathHelper.Clamp(fraction, 0f, 1f);
            for (int i = 1; i < MouthQ.Length; i++)
                if (q <= MouthQ[i]) { float u = (q - MouthQ[i - 1]) / (MouthQ[i] - MouthQ[i - 1]); return MouthT[i - 1] + u * (MouthT[i] - MouthT[i - 1]); }
            return -1.001f;
        }

        /// <summary>
        /// *** CONDUIT ROUTING AS THE SKELETON, SO EVERY OTHER FEATURE STILL APPLIES. ***
        ///
        /// Owner, 2026-10-11: *"I want conduits style, but exagerated so i can drive and fly
        /// through it, but with the detail we had in branchwork"*, then -- correcting me when
        /// I listed them as cost rather than content -- *"canyons, chambers, pits and avens
        /// are also cave features i want"*.
        ///
        /// He is right, and the field's own structure makes this cheap to honour. The skeleton
        /// is a MAX UNION: `atCentre = max(DeepShaft, Branchwork)`, and canyons, chambers,
        /// pits, avens, rooms, strata, joints and pockets are all applied AFTERWARDS to
        /// whatever the skeleton gave. So the network does not need a parallel carver with a
        /// parallel feature set -- it only needs to be another term in that max.
        ///
        /// Swapping one term is therefore the whole change. Routing comes from hydrology
        /// (sinks, springs, bedding partings, measured joint angles); every morphological
        /// feature and every number he tuned keeps working on top of it, because none of them
        /// ever knew which skeleton produced the passage they were decorating.
        ///
        /// WHY THIS IS NOT THE OLD COST BACK. The march was expensive because it searched a
        /// VOLUME with the full generator union at every cell. This is one spatial-hash lookup
        /// -- `ConduitIndex.NearestSeg` -- against a list the geology already built.
        ///
        /// The wall convention matches `Branchwork.Density`: 1 on the axis, 0.5 at the wall,
        /// tapering outside. `HoverW` is applied as an ELLIPSE, so a vadose canyon reads
        /// taller than wide in the voxels exactly as the router intended it.
        /// </summary>
        public static ConduitIndex Conduits;
        public static bool ConduitSkeleton = true;

        public float ConduitOpenness(ref Vector3 rel)
        {
            var idx = Conduits;
            if (!ConduitSkeleton || idx == null) return 0f;

            Conduit.Seg sg; float d, t;
            try { if (!idx.NearestSeg(rel, out sg, out d, out t)) return 0f; }
            catch { return 0f; }

            float rad = sg.RadA + (sg.RadB - sg.RadA) * t;
            if (rad < 0.1f) return 0f;
            if (d > rad * 2.5f) return 0f;              // far outside: cheap reject

            Vector3 ax = sg.B - sg.A;
            float L = ax.Length();
            if (L < 1e-3f) return 0f;
            ax /= L;

            Vector3 foot = sg.A + ax * (t * L);
            Vector3 off = rel - foot;
            off -= ax * Vector3.Dot(off, ax);           // perpendicular only

            // Local up, so "taller than wide" means taller in the player's sense.
            Vector3 up = foot;
            float ur = up.Length();
            if (ur > 1f) up /= ur; else up = Vector3.Up;
            up -= ax * Vector3.Dot(up, ax);
            float ul = up.Length();
            if (ul > 1e-3f) up /= ul; else return 0f;

            float dUp = Vector3.Dot(off, up);
            float dAc = (off - up * dUp).Length();

            float hw = sg.HoverW > 0.1f ? sg.HoverW : 1f;
            float ra = rad, rb = rad * hw;
            float nr = (float)Math.Sqrt((dAc * dAc) / (ra * ra) + (dUp * dUp) / (rb * rb));
            if (nr >= 2f) return 0f;
            return 1f - 0.5f * nr;                      // 1 axis, 0.5 wall -- Branchwork's convention
        }

        /// <summary>1 where the surface is mouth country, 0 where the crust is sealed; the transition is 0.16 of the noise range wide.</summary>
        public float MouthCountry(ref Vector3 rel)
        {
            float m = _mouth.Sample(rel.X / (_c.Scale * 5f) + 23.1f, rel.Y / (_c.Scale * 5f) - 14.7f, rel.Z / (_c.Scale * 5f) + 8.3f);
            return SmoothStep(_mouthTh - 0.08f, _mouthTh + 0.08f, m);
        }

        /// <summary>
        /// *** THE SAME TEST, WITHOUT NEEDING A SAMPLER. ***
        ///
        /// Owner, 2026-10-11: *"you know how to make this work because it was proven within
        /// branchwork and you keep fighting me by being lazy."* He is right. Branchwork put
        /// cave mouths everywhere because `Mouths` is a FRACTION OF THE SURFACE -- his tune
        /// is 0.28, so 28% of the planet is mouth country, tested per point against a
        /// large-scale noise field. The conduit router opens a mouth only where a sink has a
        /// 3.5 km2 catchment, which is 1,089 entrances on a whole planet and a mean spacing of
        /// 6.4 km.
        ///
        /// This is the proven test, lifted verbatim -- same noise seed, same scale, same
        /// offsets, same threshold curve -- so the network can use it instead of me inventing
        /// a second way to decide where a cave opens. The instance method above now shares it,
        /// so the two can never drift.
        /// </summary>
        public static float MouthCountryAt(CaveParams c, int seed, ref Vector3 rel)
        {
            if (c == null || c.Scale <= 0.01f) return 0f;
            var n = NoiseCache.Rent(seed ^ SMouth);
            if (n == null) return 0f;
            float th = MouthThreshold(c.Mouths);
            float m = n.Sample(rel.X / (c.Scale * 5f) + 23.1f,
                               rel.Y / (c.Scale * 5f) - 14.7f,
                               rel.Z / (c.Scale * 5f) + 8.3f);
            return SmoothStep(th - 0.08f, th + 0.08f, m);
        }

        /// <summary>The local surface radius along this block's direction (planet-centre-relative). Pits use it to know how close the surface is.</summary>
        public void SetSurfaceRadius(float surfaceR) { _surfaceR = surfaceR; }

        /// <summary>
        /// The block surface radius currently set. Exposed so the surface-grid
        /// delegate can read it instead of CAPTURING it: a closure that captures
        /// a per-block value has to be rebuilt every block, and rebuilding it
        /// means rebuilding the sampler and throwing away its surface cache.
        /// Reading it here lets one delegate outlive thousands of blocks.
        /// </summary>
        public float SurfaceRadius { get { return _surfaceR; } }

        /// <summary>
        /// THE CARVE MUST BE A FUNCTION OF POSITION, AND WITHOUT THIS IT IS NOT.
        ///
        /// Depth below the surface feeds the seal, the pits and the avens, and depth
        /// needs a surface radius. Asking the shape provider per voxel is far too
        /// expensive, so the surface radius was taken ONCE PER REQUEST, at the block's
        /// centre, and used for all 33^3 voxels. That makes the answer depend on which
        /// block asked -- and the game reads the same ground through many different
        /// blocks, at different offsets and different LODs.
        ///
        /// Measured on 200,000 points against a synthetic surface with ordinary relief:
        /// the same world point came out rock in one request and cave in another 0.038%
        /// of the time between neighbouring blocks at the same LOD, and 0.129% between a
        /// LOD 0 and a LOD 3 read, worst case a full flip. That is a seam you can walk
        /// up to, and it is exactly the failure the LOD work in 1.1.1 was about.
        ///
        /// The fix is a lattice fixed in STORAGE SPACE: corners every SurfaceSpacing
        /// metres on an absolute grid, cached, trilinearly interpolated. Nothing about it
        /// refers to the request, so two requests covering the same point get the same
        /// number by construction.
        ///
        /// It is used at LOD 0..SurfaceGridMaxLod only, and the ceiling is set by what the
        /// corners cost. A 33^3 block spans 33 voxels, so at 64 m spacing the lattice needs
        /// 2^3 corners at LOD 0, 5^3 at LOD 3, 9^3 at LOD 4 -- against 35,937 voxels, all
        /// cheap. LOD 5 wants 17^3 and LOD 6 wants 34^3, which is more corners than voxels.
        /// Above the ceiling the per-block value stands: the block is a kilometre across,
        /// nobody is standing on it, and that is the behaviour it has always had.
        /// </summary>
        public void SetSurfaceGrid(Func<Vector3, float> radiusAt)
        {
            _radiusAt = radiusAt;
            if (radiusAt != null && _surfCache == null) _surfCache = new Dictionary<long, float>();
        }

        public const float SurfaceSpacing = 64f;
        public const int SurfaceGridMaxLod = 4;

        private Func<Vector3, float> _radiusAt;
        // Allocated by SetSurfaceGrid, not by the constructor. A sampler is built per
        // block; allocating this dictionary unconditionally cost 54% on a bench that
        // never even used the lattice. That is the second time in this file that a
        // per-block allocation for an unused feature has shown up as a big number, so:
        // if a feature is off, it should cost nothing at all, including its storage.
        private Dictionary<long, float> _surfCache;
        private long[] _surfOrder;
        private int _surfHead, _surfCount;
        public const int SurfaceCacheCap = 8192;

        /// <summary>
        /// Keep a corner, dropping the OLDEST when full -- never wiping the lot.
        ///
        /// This used to be "if (Count > 8192) Clear()", and clearing mid-block means
        /// re-querying the planet shape for corners computed moments ago. It cannot
        /// fire as the code stands: the sampler is per block, and the block with the
        /// most corners at a LOD where the lattice is on is LOD 4 at 1,000 of them.
        /// But that is an accident of one constant. Raise SurfaceGridMaxLod to 6 --
        /// a one-line config-shaped change somebody will reasonably try -- and a
        /// block wants 42,875 corners, the wipe fires repeatedly inside a single
        /// block, and the cost lands on GetDistanceToSurfaceCacheless, which is the
        /// expensive call this cache exists to avoid.
        ///
        /// Dropping the oldest instead cannot do that at any ceiling. The idea is
        /// the co-developer's; in his build the cache is per WORKER THREAD and lives
        /// across blocks, so it fills for real and the wipe was costing him every day.
        /// </summary>
        private void Remember(long key, float v)
        {
            if (_surfOrder == null) _surfOrder = new long[SurfaceCacheCap];
            if (_surfCount >= SurfaceCacheCap)
            {
                _surfCache.Remove(_surfOrder[_surfHead]);
                _surfOrder[_surfHead] = key;
                _surfHead = (_surfHead + 1) % SurfaceCacheCap;
            }
            else { _surfOrder[_surfCount] = key; _surfCount++; }
            _surfCache[key] = v;
        }
        private bool _haveCell;
        private int _cx, _cy, _cz;
        private float _s000, _s100, _s010, _s110, _s001, _s101, _s011, _s111;

        private float Corner(int ix, int iy, int iz)
        {
            long key = ((long)(ix & 0x1FFFFF) << 42) | ((long)(iy & 0x1FFFFF) << 21) | (long)(iz & 0x1FFFFF);
            float v;
            if (_surfCache.TryGetValue(key, out v)) return v;
            v = _radiusAt(new Vector3(ix * SurfaceSpacing, iy * SurfaceSpacing, iz * SurfaceSpacing));
            Remember(key, v);
            return v;
        }

        /// <summary>Surface radius at a point: the lattice when one is set, otherwise the per-block value.</summary>
        private float SurfaceAt(ref Vector3 p)
        {
            if (_radiusAt == null) return _surfaceR;
            float gx = p.X / SurfaceSpacing, gy = p.Y / SurfaceSpacing, gz = p.Z / SurfaceSpacing;
            int ix = (int)Math.Floor(gx), iy = (int)Math.Floor(gy), iz = (int)Math.Floor(gz);
            if (!_haveCell || ix != _cx || iy != _cy || iz != _cz)
            {
                _s000 = Corner(ix, iy, iz);         _s100 = Corner(ix + 1, iy, iz);
                _s010 = Corner(ix, iy + 1, iz);     _s110 = Corner(ix + 1, iy + 1, iz);
                _s001 = Corner(ix, iy, iz + 1);     _s101 = Corner(ix + 1, iy, iz + 1);
                _s011 = Corner(ix, iy + 1, iz + 1); _s111 = Corner(ix + 1, iy + 1, iz + 1);
                _cx = ix; _cy = iy; _cz = iz; _haveCell = true;
            }
            return CaveNoise.Lerp3(_s000, _s100, _s010, _s110, _s001, _s101, _s011, _s111,
                                   gx - ix, gy - iy, gz - iz);
        }

        /// <summary>
        /// The local surface radius at a point, from the canonical lattice when one is set.
        /// Public because the CARVE needs it too, not just the field: the depth cull at the
        /// bottom of the cave band used to be computed from the block's single surface radius
        /// while everything else used the lattice, which left the FLOOR of the band a function
        /// of which block asked. Measured before the fix, on 400,000 points in the last 60 m
        /// of a 900 m band: neighbouring blocks disagreed about carving 0.97% of them, and a
        /// LOD 0 read disagreed with a LOD 3 read on 3.33%.
        /// </summary>
        public float SurfaceRadiusAt(ref Vector3 p) { return SurfaceAt(ref p); }

        /// <summary>True when a canonical surface lattice has been supplied.</summary>
        public bool HasSurfaceGrid { get { return _radiusAt != null; } }

        public bool IsCave(ref Vector3 p) { return Density(ref p) > 0.5f; }

        /// <summary>0 rock .. 1 open, 0.5 = the wall, with the floor clip.</summary>
        public float Density(ref Vector3 p)
        {
            float f = DensityRaw(ref p);
            if (f <= 0f) return f;
            Vector3 rel = p - _centre;
            float r = rel.Length();
            if (r < 1f) return f;

            // *** IS THIS AN UP-FACING SURFACE? ONE PROBE, NO AXIS, NO GRADIENT. ***
            //
            // I spent a while looking for the passage axis so I could take a wall normal,
            // and it is not in scope here -- `Branchwork.Nearest` hands back a wall
            // coordinate and a radius, not a centre-line point. Threading one through would
            // have been a change to half the field.
            //
            // It is not needed. A floor is simply a place with more void ABOVE it than at
            // it. One probe straight up answers that for any shape of room -- a tube, a
            // chamber, a bench, a breakdown pile -- without knowing which of them made it.
            //
            // The band test comes first and does the real work of keeping this cheap:
            // relief only exists near a wall, so deep rock and open air never pay. The cost
            // is two extra `DensityRaw` calls on the thin shell that is actually near a
            // surface, and `MsField` / `us/cell` will say what that is worth rather than me
            // estimating it.
            //
            // `upness` is a BLEND, not a flag. A hard floor/wall switch would leave a visible
            // seam exactly where the wall meets the floor, which is the one place a player
            // stands and looks.
            // How up-facing this surface is, carried to the sediment pass at the end of the
            // method. Computed once; both the relief attenuation and the levelling use it, so
            // they can never disagree about what counts as a floor.
            float upness = 0f;
            // NOT gated on `FloorRelief` any more. The sediment pass at the end of this
            // method needs `upness` too, and tying it to the relief knob meant turning relief
            // attenuation off silently disabled the levelling as well -- two features sharing
            // one switch without saying so.
            bool wantUp = (_c.FloorRelief < 1f && (_c.Joints > 0f || _c.Pockets > 0f))
                       || _c.FloorSediment > 0.05f;
            if (wantUp && f > 0.15f && f < 0.95f)
            {
                Vector3 up0 = rel / r;
                Vector3 above = p + up0 * _c.FloorProbeM;
                float fa = DensityRaw(ref above);
                if (fa > f)
                {
                    upness = (fa - f) * 2f;
                    if (upness > 1f) upness = 1f;
                    if (_c.FloorRelief < 1f && (_c.Joints > 0f || _c.Pockets > 0f))
                    {
                        try
                        {
                            _floorAtten = 1f - (1f - _c.FloorRelief) * upness;
                            f = DensityRaw(ref p);
                        }
                        finally { _floorAtten = 1f; }
                    }   // never leave it set on this sampler
                    if (f <= 0f) return f;

                }
            }

            // MID-AIR IN THE BORE GETS NO DECORATION, BECAUSE IT CANNOT HAVE ANY.
            //
            // Both passes below put rock BACK near a surface: breakdown needs a floor
            // within 3 m, dripstone reaches SpeleothemLength from a ceiling or floor.
            // A voxel thirty metres from the nearest wall can receive neither, and the
            // code establishes that by sampling the field to find out -- per voxel.
            //
            // THIS IS WHAT MADE THE FLIGHT PATH EXPENSIVE, and it is the opposite of the
            // obvious guess. In the sleeve most voxels are rock, so Density returns at
            // the line above and never reaches here; in the bore EVERY voxel is open, so
            // all 35,937 of them ran both passes. Measured on a block on the axis: the
            // bore cost the same as the rock beside it, for entirely different reasons.
            //
            // Inside the bore the clearance is known analytically -- the tube is open by
            // construction and continuous along its axis, so the nearest rock is the bore
            // wall. No sampling needed, and no rock is lost: the wall itself still has
            // clearance below the threshold, so it still grows dripstone and still
            // collects breakdown. Only the empty middle is skipped.
            if (DeepShaft.On(_c))
            {
                float need = _c.SpeleothemLength;
                if (_c.Rubble > 0f && need < 3f) need = 3f;
                if (_c.FloorLift > need) need = _c.FloorLift;
                if (DeepShaft.Clearance(_c, ref rel, _seed) > need + 1f) return f;
            }

            // *** SEDIMENT: LEVEL THE FIELD SIDEWAYS, IN THE DOMAIN ITS PROBE CAN SEE. ***
            //
            // Owner, 2026-10-11: *"i want the floor drivable dammit!"*  Probe before this
            // change: DRIVABLE 3.5% of columns, largest connected patch 23 m2 of 2304,
            // steps >= 1 m on 49.8% of adjacent column pairs.
            //
            // The lateral minimum over points at the SAME height as this one. Rock beside
            // you at your own height means you are in a gap between teeth, and a gap
            // between teeth is where sand sits. Mid-passage air has air beside it and is
            // untouched, so this cannot flood a passage -- that property comes from the
            // operation, not from a cap.
            //
            // IT RUNS HERE AND NOT AT THE END OF THE METHOD, and the reason is the probe.
            // An earlier attempt today moved it after `FloorLift`, `Rubble` and
            // `Speleothems` on the argument that sand arrives last and buries the
            // breakdown -- true of caves, false of this code, because the four probes
            // below call `DensityRaw`, which contains NONE of those three. Run at the end
            // it compared a decorated `f` against a raw `lo`; decoration only ever lowers
            // `f`, so `lo < f` fired LESS often and the move made the levelling weaker
            // than doing nothing to it. Here both sides are the raw field and the
            // comparison means what it says.
            //
            // So this levels the FIELD's own spikes -- joints, pockets, strata. Keeping the
            // DECORATIONS off the floor is a separate job, done by `SpeleothemFloor` and by
            // the boulder flank below, because that is where those obstacles come from.
            if (_c.FloorSediment > 0.05f && upness > 0f)
            {
                Vector3 upS = rel / r;
                Vector3 e1, e2;
                Tangents(ref upS, out e1, out e2);
                float sm = _c.FloorSediment;
                float lo = f;
                Vector3 q;
                q = p + e1 * sm; float q1 = DensityRaw(ref q); if (q1 < lo) lo = q1;
                q = p - e1 * sm; float q2 = DensityRaw(ref q); if (q2 < lo) lo = q2;
                q = p + e2 * sm; float q3 = DensityRaw(ref q); if (q3 < lo) lo = q3;
                q = p - e2 * sm; float q4 = DensityRaw(ref q); if (q4 < lo) lo = q4;
                // Blended by upness, so the wall-to-floor join stays a curve, not a step.
                if (lo < f) f = f + (lo - f) * upness;
                if (f <= 0f) return f;
            }
            if (_c.FloorLift > 0f)
            {
                Vector3 below = p - rel * (_c.FloorLift / r);
                float fb = DensityRaw(ref below);
                if (fb < f) f = fb;
            }
            if (_c.Rubble > 0f && f > 0.5f)
            {
                // BREAKDOWN: where the floor is within 3 m below, blocky boulders (a blob noise at 4 m) are put back.
                //
                // THE FLOOR IS THE LIFTED FLOOR, and until 1.7 it was not, which made
                // this whole feature dead on any world with FloorLift of 3 or more --
                // both of the configs in use. The two conditions were exactly
                // incompatible: rubble needs rock within 3 m BELOW and an open voxel
                // HERE, while FloorLift replaces the density here with the density
                // FloorLift metres below. Set the lift to 3 and every voxel with a
                // floor within 3 m has already been turned to rock by the lift, so the
                // `f > 0.5` gate above rejects precisely the voxels rubble exists for.
                // Nothing errored. Rubble simply never ran, at any setting, and the
                // config said 0.35.
                //
                // Probing the lifted floor instead costs one sample on the voxels that
                // reach here and puts the boulders where the floor actually is.
                Vector3 under = p - rel * (3f / r);
                float fu = DensityRaw(ref under);
                if (fu >= 0.5f && _c.FloorLift > 0f)
                {
                    Vector3 under2 = under - rel * (_c.FloorLift / r);
                    float fu2 = DensityRaw(ref under2);
                    if (fu2 < fu) fu = fu2;
                }
                if (fu < 0.5f)
                {
                    float bn = _rubble.Sample(rel.X / 4f + 1.3f, rel.Y / 4f - 3.1f, rel.Z / 4f + 5.9f);
                    // Coverage scaled by `FloorClutter`: a higher threshold keeps the
                    // strong sites and drops the marginal ones, which turns an even scatter
                    // into clumps with drivable ground between them.
                    float fc0 = _c.FloorClutter < 0f ? 0f : (_c.FloorClutter > 1f ? 1f : _c.FloorClutter);
                        float th = 0.75f - 0.35f * _c.Rubble * fc0;
                    // *** THE BOULDER NEEDS A FLANK, OR IT IS A STEP. ***
                    //
                    // `RubbleFlank` is the half-width of this transition. It was a hardcoded
                    // 0.06, and 0.06 on a 4 m blob noise is a wall: the 0 -> 1 ramp spans
                    // about a quarter of a metre, so every boulder edge is a vertical face
                    // one to four metres tall. That is the measured 49.8% of adjacent column
                    // pairs differing by a metre or more, and it is not something sand can
                    // fix, because the sand pass probes the raw field and never sees these.
                    //
                    // WIDENING IT DOES NOT SPREAD THE BOULDERS. The rock surface sits where
                    // `rock` crosses 0.5, which is `bn == th` whatever the width is, so the
                    // FOOTPRINT is unchanged and only the SLOPE of the flank changes. Same
                    // boulders, same coverage, same look from a distance -- with sides a
                    // rover can climb instead of a kerb it stops against.
                    float fl = _c.RubbleFlank < 0.02f ? 0.02f : _c.RubbleFlank;
                    float rock = SmoothStep(th - fl, th + fl, bn);            // 1 inside a boulder
                    float fr = 1f - rock;
                    if (fr < f) f = fr;
                }
            }
            if (_c.Speleothems > 0f && _c.SpeleothemLength > 0.5f && f > 0.5f)
            {
                float solid = Speleothem(ref p, ref rel, r);
                if (solid > 0f) { float fs = 1f - solid; if (fs < f) f = fs; }
            }
            return f;
        }

        /// <summary>
        /// DRIPSTONE: stalactites, stalagmites, and the columns where the two meet.
        ///
        /// Returns 0 (open air) .. 1 (solid formation). Like breakdown it puts rock
        /// BACK, so it can only ever close a passage, never open one -- which is what
        /// keeps it out of the way of every guarantee the rest of the field makes.
        ///
        /// THE SITE FIELD IS A COLUMN, NOT A BLOB, and that is the whole trick. It is
        /// sampled in a frame with kr = 0.03, so it barely varies along the radius:
        /// one site is a vertical thread of noise several metres tall. A stalactite
        /// hanging from the ceiling and the stalagmite growing under it therefore
        /// share one site and line up, and where the passage is short enough they
        /// meet and become a column without that ever being written down.
        ///
        /// COST IS PAID ONLY WHERE A FORMATION CAN EXIST. The site test is one noise
        /// sample and rejects about ninety-five per cent of open voxels before any
        /// geometry is touched; only the survivors pay for the ceiling and floor
        /// search, and that search stops at the first step that finds rock.
        /// </summary>
        private float Speleothem(ref Vector3 p, ref Vector3 rel, float r)
        {
            var c = _c;
            float sx, sy, sz; Frame(ref rel, r, 0.03f, 2.5f, out sx, out sy, out sz);
            float ridge = 1f - Math.Abs(_drip.Sample(sx + 61.7f, sy - 22.3f, sz + 14.1f));
            // Also measured rather than guessed: the first threshold left dripstone on
            // 0.4% of open passage at the default, which at voxel scale is nothing at all.
            // Sparser than the number that shipped in 1.2.3: that one was tuned against
            // % of open VOLUME, which is the wrong metric -- a one-voxel shell on every
            // surface is a tiny volume and a total visual takeover. Tuned against wall
            // coverage now, which is what the eye actually sees.
            float th = 0.972f - 0.030f * c.Speleothems;
            if (ridge <= th) return 0f;                      // the cheap rejection: no site here
            float strength = (ridge - th) / (1f - th);       // 0 at a site's edge .. 1 on its axis

            // Not every formation is the same length, or a cave floor looks like a comb.
            float lenN = _dripLen.Sample(sx * 0.4f + 5.5f, sy * 0.4f + 9.9f, sz * 0.4f - 3.3f);
            float reach = c.SpeleothemLength * (0.45f + 0.55f * (lenN * 0.5f + 0.5f));
            if (reach < 0.5f) return 0f;

            Vector3 up = new Vector3(rel.X / r, rel.Y / r, rel.Z / r);

            // IT HAS TO BE A CEILING OR A FLOOR, NOT JUST ANY ROCK NEARBY.
            //
            // Reported 2026-09-08 with a screenshot: every wall in the cave wearing a
            // fuzz of thin blades. The cause was this test being satisfied by ANY
            // surface. Beside a vertical wall, or inside a narrow slot, "is there rock
            // within reach upwards" is often yes -- so a site anchored there, at full
            // cone thickness because it sits right at the root, and the result is
            // spikes growing sideways out of every surface in the cave.
            //
            // A stalactite needs open space AROUND it, not just above it. Two tangential
            // probes at half the reach cost two samples and refuse anything growing in a
            // crack, a slot, or against a wall.
            Vector3 t1 = Vector3.CalculatePerpendicularVector(up);
            Vector3 t2 = Vector3.Cross(up, t1);
            float side = reach * 0.5f;
            Vector3 q1 = new Vector3(p.X + t1.X * side, p.Y + t1.Y * side, p.Z + t1.Z * side);
            if (DensityRaw(ref q1) <= 0.5f) return 0f;
            Vector3 q2 = new Vector3(p.X - t1.X * side, p.Y - t1.Y * side, p.Z - t1.Z * side);
            if (DensityRaw(ref q2) <= 0.5f) return 0f;
            Vector3 q3 = new Vector3(p.X + t2.X * side, p.Y + t2.Y * side, p.Z + t2.Z * side);
            if (DensityRaw(ref q3) <= 0.5f) return 0f;
            Vector3 q4 = new Vector3(p.X - t2.X * side, p.Y - t2.Y * side, p.Z - t2.Z * side);
            if (DensityRaw(ref q4) <= 0.5f) return 0f;

            float dCeil = RockWithin(ref p, ref up, reach, 1f);
            float dFloor = RockWithin(ref p, ref up, reach, -1f);
            if (dCeil < 0f && dFloor < 0f) return 0f;        // mid-air, nothing to grow from

            // A cone: full thickness at the root, nothing at the tip.
            float t = 0f;
            if (dCeil >= 0f) { float u = 1f - dCeil / reach; if (u > t) t = u; }
            // `SpeleothemFloor` SCALES THE FLOOR CONE, and until today it scaled nothing:
            // the field was declared, defaulted, documented -- and read in no expression
            // anywhere in this file, with a hardcoded 0.9 sitting in its place. A switch
            // nothing reads is not a switch. The 0.9 was "stalagmites are stubbier"; the
            // knob is the same idea made adjustable, which is what the floor needs, since
            // `SpeleothemLength` is 5 m and a forest of 5 m stalagmites is not a floor.
            //
            // It thins AND thins out, in one number, because `t` feeds the acceptance test
            // `k = strength - (1 - t)` below: a lower cone is also a rarer one. Stalactites
            // keep their full reach -- this is the floor side only.
            float sf = _c.SpeleothemFloor < 0f ? 0f : _c.SpeleothemFloor;
            if (dFloor >= 0f && sf > 0f) { float u = (1f - dFloor / reach) * sf; if (u > t) t = u; }

            float k = strength - (1f - t);
            return k <= 0f ? 0f : MathHelper.Clamp(k / 0.22f, 0f, 1f);
        }

        /// <summary>
        /// Metres along dir*up to the first solid rock, or -1 if there is none within
        /// reach. Three steps, coarse on purpose: this runs in the carve's inner loop
        /// and a formation only has to look like it is attached, not be surveyed.
        /// </summary>
        private float RockWithin(ref Vector3 p, ref Vector3 up, float reach, float dir)
        {
            const int Steps = 3;
            for (int i = 1; i <= Steps; i++)
            {
                float d = reach * i / Steps;
                Vector3 q = new Vector3(p.X + up.X * d * dir, p.Y + up.Y * d * dir, p.Z + up.Z * d * dir);
                if (DensityRaw(ref q) <= 0.5f) return d;
            }
            return -1f;
        }

        /// <summary>
        /// The density a voxel of 2^lod metres can honestly carry: the MEAN over the voxel centre
        /// and its six face centres.
        ///
        /// WHY, AND IT IS THE ONE THING A SINGLE SAMPLE CANNOT DO. The carve asks the field one
        /// question per voxel, at the voxel's centre. At LOD 0 that is a 1 m question about a 16 m
        /// passage and the answer is meaningful. At LOD 6 the voxel is 64 m and the passage is still
        /// 32 m: the sample is far below Nyquist, so whether a 64 m cube comes out open is close to a
        /// coin toss -- and a won toss is 64 m of SOLID ROCK turned into a flat-faced hole.
        ///
        /// WHY MEAN AND NOT MIN. v1.4 through v1.6.0 took the MINIMUM here, on the argument that the
        /// honest coarse question is "is the passage at least a voxel wide". That kills the false
        /// openings -- it takes them to exactly 0.00% -- but it is not a downsample, it is an erosion,
        /// and it pays for that in the other direction. test/LodTruth.cs measures both directions
        /// against the same ground truth (the fraction of the voxel actually open at LOD 0, from 125
        /// subsamples), which is the content a mip level is DEFINED to carry:
        ///
        ///     lod 6   RMS err   of true rock opened   of true cave deleted
        ///     single   0.1169          2.08%                  3.45%
        ///     min      0.1264          0.00%                 86.90%
        ///     mean     0.0643          0.51%                  7.59%
        ///
        /// The mean is closer to truth than either at EVERY lod from 2 to 6, and its two error rates
        /// are the only balanced pair. Min's 86.90% is the ring edge test/Ring.cs has been reporting:
        /// a cave carved in the near band and solid rock one ring out, joined by a straight line.
        /// Averaging also dilutes a single lucky sample by 7, which is the failure min was chosen to
        /// stop, so nothing is given back there.
        ///
        /// LOD 0 AND 1 ARE UNTOUCHED. The hot path costs exactly what it did, saves and player edits
        /// pin LOD 0 only, so this changes distant appearance on existing worlds and nothing a player
        /// has walked on or built against. There is deliberately no FieldVersion bump.
        ///
        /// COST, MEASURED, NOT ASSUMED (test/LodBench.cs, one 33^3 request per lod). The six probes
        /// are now always taken once the centre is open, where min could return early on the first
        /// closed probe. Against a bare centre sample: lod 0 and 1 are 1.00-1.02x (untouched), lod 2
        /// is 2.17x, and lod 3..6 fall from 1.58x to 1.34x. Against the min it replaces, the extra
        /// is 7% at lod 2 and 24% at lod 6. An earlier draft of this comment claimed "under a percent
        /// of ReadRange"; that was a guess and the bench says otherwise, so here are the numbers.
        /// </summary>
        /// <summary>The lod the carve is asking about, for the terms that can answer more cheaply at a coarse one.</summary>
        private int _lodHint;

        public float DensityAtLod(ref Vector3 p, int lod)
        {
            _lodHint = lod;
            try {
            float f = Density(ref p);
            if (lod < 2 || f <= 0f) return f;
            float h = (1 << lod) * 0.5f;
            Vector3 q;
            float sum = f;
            q = new Vector3(p.X + h, p.Y, p.Z); sum += Density(ref q);
            q = new Vector3(p.X - h, p.Y, p.Z); sum += Density(ref q);
            q = new Vector3(p.X, p.Y + h, p.Z); sum += Density(ref q);
            q = new Vector3(p.X, p.Y - h, p.Z); sum += Density(ref q);
            q = new Vector3(p.X, p.Y, p.Z + h); sum += Density(ref q);
            q = new Vector3(p.X, p.Y, p.Z - h); sum += Density(ref q);
            f = sum * (1f / 7f);
            return f < 0f ? 0f : (f > 1f ? 1f : f);
            } finally { _lodHint = 0; }
        }

        /// <summary>Anisotropic frame: kr scales radial spacing, tangential spacing stays 1. Returns coordinates in wavelengths of `scale`.</summary>
        private void Frame(ref Vector3 rel, float r, float kr, float scale, out float x, out float y, out float z)
        {
            float m = (_R + kr * (r - _R)) / r / scale;      // n * (R + kr (r - R)) / scale
            x = rel.X * m; y = rel.Y * m; z = rel.Z * m;
        }

        private static float Band(float t, float soft) { return soft > 0f ? MathHelper.Clamp((1f - t) / soft + 0.5f, 0f, 1f) : (t <= 1f ? 1f : 0f); }
        private static float SmoothStep(float e0, float e1, float v) { float t = MathHelper.Clamp((v - e0) / (e1 - e0), 0f, 1f); return t * t * (3f - 2f * t); }

        /// <summary>
        /// DEFINITION: the rock's structure, as a shift of the wall coordinate t (positive = rock intrudes,
        /// negative = rock recedes), in units of the passage radius. Only evaluated near a wall.
        ///   Strata   bedding: a 1-D profile over the radius (beds are spherical shells) with a slow lateral
        ///            modulation, sharpened so hard beds stand as ledges and soft beds recede.
        ///   Joints   vertical fissures: a ridged noise in a frame stretched 7x radially; where the ridge is
        ///            sharp the wall is cut JointDepth metres deeper.
        ///   Pockets  two octaves of ridged noise: solution pockets and scallops.
        /// </summary>
        /// <summary>Two axes across `up`, picked so neither is degenerate.</summary>
        private static void Tangents(ref Vector3 up, out Vector3 e1, out Vector3 e2)
        {
            Vector3 a = Math.Abs(up.Y) < 0.9f ? new Vector3(0f, 1f, 0f) : new Vector3(1f, 0f, 0f);
            e1 = Vector3.Normalize(Vector3.Cross(up, a));
            e2 = Vector3.Cross(up, e1);
        }

        private float Detail(ref Vector3 rel, float r, float radiusM)
        {
            var c = _c;
            float d = 0f;
            if (c.Strata > 0f)
            {
                float sN = _strata.Sample(r / c.StrataPeriod, 0.37f, 0.11f);                          // 1-D over the radius
                float lat = _strataLat.Sample(rel.X / 40f + 2.1f, rel.Y / 40f - 6.3f, rel.Z / 40f + 9.7f);   // which beds are hard here
                float hard = SmoothStep(-0.15f, 0.15f, sN + 0.35f * lat);                              // 0 soft bed .. 1 hard bed
                d += c.Strata * (hard - 0.5f) / radiusM;
            }
            if (c.Joints > 0f)
            {
                float jx, jy, jz; Frame(ref rel, r, 0.15f, 6f, out jx, out jy, out jz);                 // 6 m apart, 7x taller than wide
                float ridge = 1f - Math.Abs(_joint.Sample(jx + 3.3f, jy - 1.7f, jz + 8.9f));
                float cut = SmoothStep(0.78f, 0.95f, ridge) * c.Joints;
                d -= c.JointDepth * cut * _floorAtten / radiusM;
            }
            if (c.Pockets > 0f)
            {
                float p1 = 1f - Math.Abs(_pock1.Sample(rel.X / 3f + 7.7f, rel.Y / 3f + 1.2f, rel.Z / 3f - 4.4f));
                float p2 = 1f - Math.Abs(_pock2.Sample(rel.X / 1.5f - 2.2f, rel.Y / 1.5f + 5.5f, rel.Z / 1.5f + 3.1f));
                float pk = 0.7f * p1 * p1 + 0.3f * p2 * p2 - 0.35f;                                    // about -0.35 .. +0.65
                d -= c.Pockets * pk * _floorAtten / radiusM;
            }
            return d;
        }

        /// <summary>Band with definition applied only where it matters: within half a radius of the wall.</summary>
        private float BandDetailed(float t, float soft, ref Vector3 rel, float r, float radiusM, float rough)
        {
            return BandDetailed(t, soft, ref rel, r, radiusM, rough, 0f);
        }

        /// <param name="maxShift">
        /// The most the definition terms may move this wall, in units of the passage
        /// radius; 0 means no limit.
        ///
        /// ONLY THE TREE ASKS FOR A LIMIT, and the worm field must not get one even
        /// though it looks like the same kind of safety. Karst12 asserts that with the
        /// v1.2 terms off the worm field is BIT-IDENTICAL to 1.1.2, and a clamp of 0.35
        /// broke that on one point in two hundred thousand -- a single voxel, worth
        /// 0.18 of density, in the one place where a regional width had collapsed far
        /// enough for a 1.5 m joint to be most of the passage. A promise about
        /// reproducing an old version is not the sort of thing that holds "almost
        /// everywhere", so the limit belongs at the call site that needs it.
        /// </param>
        private float BandDetailed(float t, float soft, ref Vector3 rel, float r, float radiusM, float rough, float maxShift)
        {
            t += rough;
            if (t > 0.4f && t < 1.6f && (_c.Strata > 0f || _c.Joints > 0f || _c.Pockets > 0f))
            {
                // THE DETAIL IS IN METRES AND THE PASSAGE MIGHT NOT BE METRES WIDE.
                // Detail divides by the passage radius, which is right -- a 1.5 m joint
                // is a shelf in a hall and a doorway in a crawl -- but taken to its
                // limit it stops being detail: a 1.6 m branchwork crawl with JointDepth
                // 1.5 would have the joint cut nearly a whole radius, which is not a
                // fissure in the wall, it is a different passage.
                float dt = Detail(ref rel, r, radiusM);
                if (maxShift > 0f)
                {
                    if (dt > maxShift) dt = maxShift; else if (dt < -maxShift) dt = -maxShift;
                }
                t += dt;
            }
            return Band(t, soft);
        }

        public float DensityRaw(ref Vector3 p)
        {
            var c = _c;
            Vector3 rel = p - _centre;
            float r = rel.Length();
            if (r < 1f)
            {
                // THE DEAD CENTRE OF THE PLANET IS NOT AUTOMATICALLY ROCK.
                //
                // This guard is here because the anisotropic frame divides by r, and
                // returning "rock" was right for as long as nothing could legitimately be
                // at r = 0. A shaft through the planet can: test/Through.cs walks the
                // centreline metre by metre and found exactly one closed metre, at t = 0,
                // on the one seed whose axis passes nearest the origin.
                //
                // One metre of stone at the exact centre of a 122 km hole is the kind of
                // defect that becomes a legend before it becomes a bug report. The shaft
                // needs no frame and no r, so it can answer here.
                float atCentre = DeepShaft.On(c) ? DeepShaft.Density(c, ref rel, _seed) : 0f;
                // The conduit network is a SKELETON, like branchwork, so running both would
                // put two independent cave systems through the same rock. "Conduits style"
                // means the routed one replaces the noise one; everything downstream --
                // canyons, chambers, pits, avens, strata, joints, pockets -- is untouched and
                // still decorates whichever skeleton is in play.
                bool conduitSkel = ConduitSkeleton && Conduits != null;
                if (Branchwork.On(c) && !conduitSkel)
                {
                    float bc = _branch == null
                                 ? Branchwork.Density(c, ref rel, _seed, _R, _lodHint)
                                 : Branchwork.Density(c, ref rel, ref rel, _seed, _R, _lodHint, _branch);
                    if (bc > atCentre) atCentre = bc;
                }
                // *** THE ROUTED NETWORK, UNIONED LIKE ANY OTHER SKELETON. ***
                float cc0 = ConduitOpenness(ref rel);
                if (cc0 > atCentre) atCentre = cc0;
                return atCentre;
            }
            // INSIDE THE BORE, NOTHING ELSE CAN CHANGE THE ANSWER.
            //
            // The shaft is applied at the BOTTOM of this method as max(f, shaft), so a
            // voxel inside the bore is open whatever the noise says -- and the noise was
            // being evaluated anyway, in full, for every voxel of every block along the
            // flight path. A 140 m bore swallows an entire 33 m LOD 0 block, so those
            // blocks were paying the whole field to compute a value that max() then threw
            // away.
            //
            // EXACTLY EQUIVALENT, WHICH IS WHY IT CAN GO IN FRONT: max(f, 1) is 1 for any
            // f in [0,1], so returning 1 here returns what the bottom of the method would
            // have returned. test/Through.cs asserts that against the full path rather
            // than taking the algebra on trust.
            //
            // This is the cost that showed up as worker threads over 100% and the mesh
            // failing to keep up with a ship at 100 m/s. It is the one saving here that
            // costs nothing at all -- no term removed, no detail dropped, no setting to
            // explain. The rock outside the bore is unchanged.
            if (DeepShaft.On(c))
            {
                float bore = DeepShaft.Density(c, ref rel, _seed);
                if (bore >= 1f) return 1f;
            }

            float depth = SurfaceAt(ref p) - r;                       // metres below the local surface (negative above)
            float x = rel.X / c.Scale, y = rel.Y / c.Scale, z = rel.Z / c.Scale;

            // THE WATER TABLE. Above it a cave is drained and a stream cuts DOWN, which
            // makes tall narrow vadose canyons. Below it the passage is full and
            // dissolves in every direction at once, which makes round phreatic tubes.
            // That single division is most of why real caves look the way they do at any
            // given level, and it costs nothing here: no new noise, just two existing
            // terms leaning on one number.
            //
            // phre is 0 well above the table and 1 well below it, over a 40 m transition.
            // WaterTable = 0 switches the whole thing off and every term below is then
            // bit-identical to 1.1.2 -- which is asserted in the regression, not assumed.
            float phre = c.WaterTable > 0f
                ? MathHelper.Clamp((depth - c.WaterTable) / 40f + 0.5f, 0f, 1f)
                : 0f;

            // REGIONS: a very slow noise (8 wavelengths). It must NOT rescale the coordinates (they are hundreds
            // of wavelengths from the planet centre; a varying scale smears the field into streaks). It scales the
            // tube WIDTH per area, fades tubes out entirely where it is low (caveless country), and gates canyons
            // and pits. Real karst varies in passage size and existence, not in spacing.
            float reg = c.Regions > 0f ? _reg.Sample(x / 8f + 3.3f, y / 8f - 7.1f, z / 8f + 12.9f) : 0f;   // [-1,1]
            float regW = c.Regions > 0f ? MathHelper.Clamp((reg + 0.45f) / 0.3f, 0f, 1f) * (1f + c.Regions * 1.2f * reg) : 1f;

            // WARP at half the wavelength
            float wx = 0f;
            if (c.Wobble > 0f)
            {
                const float wf = 2f;
                wx = _wx.Sample(x * wf + 11.3f, y * wf + 7.7f, z * wf + 3.1f);
                float wy = _wy.Sample(x * wf - 5.9f, y * wf + 13.1f, z * wf - 9.4f);
                float wz = _wz.Sample(x * wf + 2.2f, y * wf - 17.5f, z * wf + 6.6f);
                x += wx * c.Wobble; y += wy * c.Wobble; z += wz * c.Wobble;
            }

            // ROUGH: small-scale term added to every wall coordinate (wavelength Scale/6)
            float rough = c.Rough > 0f ? c.Rough * 0.6f * (Math.Abs(_rough.Sample(x * 6f + 41.2f, y * 6f - 3.3f, z * 6f + 27.7f)) - 0.4f) : 0f;

            float f = 0f;

            // TUBES
            float lay = c.Layering > 0f ? c.Layering * (float)Math.Sin((r / c.Scale + wx * c.Wobble) * 6.2831853f) : 0f;
            float a = _a.Sample(x, y, z) + lay;
            float wmax = c.Width * (1f + c.WidthVar) * (1f + 1.2f * c.Regions);
            // WIDTH ZERO MEANS NO WORMS, WHICH IT DID NOT.
            //
            // `w` is floored at 0.002 so a regional width can never collapse to
            // nothing, and with Width = 0 that floor plus the Soft ramp left a
            // hair-thin tube along the ZERO CONTOUR of the tube noise. A plan-view
            // render of the branchonly preset came out full of long smooth closed
            // curves that were not branchwork at all -- they were contour lines, and
            // they are the shape you get when a threshold is set exactly at zero.
            // The picture found it; 3.43% of the slice was open with the worms
            // supposedly off.
            if (c.Width > 0f && regW > 0f && a <= wmax && a >= -wmax)
            {
                float w = c.Width * regW;                                // regional width
                if (c.WidthVar > 0f) { w *= 1f + c.WidthVar * _wid.Sample(x / 3f + 31.7f, y / 3f - 4.2f, z / 3f + 19.9f); if (w < 0.002f) w = 0.002f; }
                if (a <= w && a >= -w)
                {
                    float b = _b.Sample(x + 37.1f, y - 11.7f, z + 5.3f);
                    float aa = a / w, bb = b / w;
                    // Below the water table the passage rounds out; above it keeps the configured shape.
                    float round = c.WaterTable > 0f ? c.Round + (1f - c.Round) * phre : c.Round;

                    float t = round >= 1f ? (float)Math.Sqrt(aa * aa + bb * bb)
                            : round <= 0f ? Math.Max(Math.Abs(aa), Math.Abs(bb))
                            : round * (float)Math.Sqrt(aa * aa + bb * bb) + (1f - round) * Math.Max(Math.Abs(aa), Math.Abs(bb));
                    f = BandDetailed(t, c.Soft, ref rel, r, 0.7f * w * c.Scale, rough);
                }
            }

            // CANYONS: two-band worms in a radially stretched frame (kr = 0.3: features ~3x taller than wide), narrower, gated by region
            if (c.Canyons > 0f && f < 1f)
            {
                float gate = c.Regions > 0f ? _cgate.Sample(x / 6f - 9.9f, y / 6f + 4.4f, z / 6f - 2.2f) : 0.3f;   // [-1,1]
                float gw = MathHelper.Clamp((gate + c.Canyons + 0.1f) * 1.5f, 0f, 1f) * Math.Min(regW, 1f);   // 0 = no canyons here; none outside cave country
                if (c.WaterTable > 0f) gw *= 1f - phre;                 // a drained stream cuts canyons; a flooded one does not
                if (gw > 0f)
                {
                    float cx, cy, cz; Frame(ref rel, r, 0.3f, c.Scale * 0.7f, out cx, out cy, out cz);
                    cx += wx * c.Wobble; cy += wx * c.Wobble * 0.5f;
                    float wc = c.Width * gw;
                    float ca = _ca.Sample(cx + 5.5f, cy + 9.1f, cz - 14.2f);
                    if (ca <= wc && ca >= -wc)
                    {
                        float cb = _cb.Sample(cx - 21.3f, cy + 2.8f, cz + 8.4f);
                        float aa = ca / wc, bb = cb / wc;
                        float t = (float)Math.Sqrt(aa * aa + bb * bb);
                        float fc = BandDetailed(t, c.Soft, ref rel, r, 0.7f * wc * c.Scale * 0.7f, rough);
                        if (fc > f) f = fc;
                    }
                }
            }

            // ROOMS: blob noise in a flattened frame (kr = 2), threshold lowered by Chambers, thin level layers put back
            if (c.Chambers > 0f && f < 1f)
            {
                float rx, ry, rz; Frame(ref rel, r, 2f, c.Scale * 1.5f, out rx, out ry, out rz);
                float bl = _room.Sample(rx + 8.8f, ry + 21.2f, rz - 13.4f);
                float th = 1f - 0.35f * c.Chambers;
                float bd = bl - th;                                                                     // wall at 0, ramp 0.06 wide
                if (bd > -0.06f && bd < 0.06f && (c.Strata > 0f || c.Joints > 0f || c.Pockets > 0f)) bd -= Detail(ref rel, r, 40f) * 0.06f * 2f;
                float fr = MathHelper.Clamp(bd / 0.06f + 0.5f, 0f, 1f);
                if (fr > 0f && c.RoomLayers > 0f)
                {
                    // Minecraft's cave_layer: a squared noise with y_scale 8 -> thin level sheets of stone inside the room
                    float lx, ly, lz; Frame(ref rel, r, 8f, c.Scale * 0.5f, out lx, out ly, out lz);
                    float ln = _layer.Sample(lx + 1.1f, ly - 2.2f, lz + 3.3f);
                    fr -= c.RoomLayers * 2f * ln * ln;
                    if (fr < 0f) fr = 0f;
                }
                if (fr > f) f = fr;
            }

            // PITS: blob noise stretched vertically (kr = 0.5) whose threshold falls towards the surface, gated by region
            if (c.Pits > 0f && f < 1f && depth < c.PitDepth)
            {
                float gate = c.Regions > 0f ? _pgate.Sample(x / 6f + 17.3f, y / 6f - 8.8f, z / 6f + 6.1f) : 0.3f;
                float gp = MathHelper.Clamp((gate + c.Pits + 0.1f) * 1.5f, 0f, 1f) * Math.Min(regW, 1f);
                if (gp > 0f)
                {
                    float px, py, pz; Frame(ref rel, r, 0.5f, c.Scale * 0.45f, out px, out py, out pz);
                    float bn = _pit.Sample(px - 3.7f, py + 12.4f, pz + 9.9f);
                    float near = MathHelper.Clamp(1f - depth / c.PitDepth, 0f, 1f);   // 1 at the surface, 0 at PitDepth
                    float th = 0.95f - 0.55f * near * gp;                               // threshold drops as the surface nears
                    float pd = bn - th;
                    if (pd > -0.08f && pd < 0.08f && (c.Strata > 0f || c.Joints > 0f || c.Pockets > 0f)) pd -= Detail(ref rel, r, 25f) * 0.08f * 2f;
                    float fp = MathHelper.Clamp(pd / 0.08f + 0.5f, 0f, 1f);
                    if (fp > f) f = fp;
                }
            }

            // AVENS: blind shafts rising from a passage towards the surface WITHOUT
            // reaching it -- the thing you stand under with a torch and cannot see the
            // top of. A pit is the same shape opened from above; an aven is opened from
            // below and stops.
            //
            // THE ONE RULE THAT MATTERS: it is gated to depth greater than both Seal and
            // PitDepth, so an aven can never be the thing that breaks the crust. It is
            // also written BEFORE the seal below, so even if that gate were wrong the
            // seal would still close it outside mouth country. Two independent reasons
            // the surface stays whole, because "you should not be able to see through
            // the planet" is not a preference.
            if (c.Avens > 0f && f < 1f && depth > Math.Max(c.Seal, c.PitDepth))
            {
                float ax, ay, az; Frame(ref rel, r, 0.12f, c.Scale * 0.35f, out ax, out ay, out az);
                float an = _aven.Sample(ax + 44.4f, ay - 7.7f, az + 19.1f);
                float aridge = 1f - Math.Abs(an);
                // THE THRESHOLD HAS TO SIT VERY CLOSE TO 1, and the first version did not.
                //
                // aridge is 1 - |value noise|, and value noise is bell-shaped: most of its
                // mass is near zero, so aridge is near ONE most of the time. A threshold of
                // 0.95 - 0.18*Avens reads like "only the sharpest ridges", and is in fact a
                // gate most of the rock walks through. Measured at the default Avens = 0.3
                // it took open ground between 200 m and 800 m from 6.3% to 22.9% -- three
                // and a half times the cave, from a setting whose whole description is
                // "blind shafts". Nobody would have called that an aven; they would have
                // called it a bug, and rightly.
                //
                // Recalibrated against the measurement rather than against intuition:
                // 0.3 now adds about three points, 1.0 about ten.
                float ath = 0.9925f - 0.014f * c.Avens * Math.Min(regW, 1f);
                if (aridge > ath - 0.006f)
                {
                    float fa = MathHelper.Clamp((aridge - ath) / 0.006f + 0.5f, 0f, 1f);
                    if (fa > f) f = fa;
                }
            }

            // THE SEAL: outside mouth country the top Seal metres of crust stay whole. A passage rising into the
            // seal is scaled down and pinches out (density x k, and the wall sits at 0.5, so k <= 0.5 is solid);
            // inside mouth country nothing changes and tubes, canyons and pits break the surface as before.
            // A very slow noise (five tube wavelengths, 2 km at Scale 400) decides which is which, thresholded
            // so that Mouths is the fraction of the surface left open. Mouths = 1 is bit-identical to 1.0.
            if (f > 0f && c.Mouths < 1f && c.Seal > 0f && depth < c.Seal)
            {
                float open = MouthCountry(ref rel);
                float k = Math.Max(open, MathHelper.Clamp(depth / c.Seal, 0f, 1f));
                if (k < 1f) f *= k;
            }

            // THE TAPER: THE SEAL, AT THE OTHER END OF THE BAND.
            //
            // The band has always ended at a hard shell -- Carve simply stops carving at
            // DepthMetres -- and at 900 m on a 61 km planet nobody was ever going to
            // notice, because nobody was ever down there. Open the band to kilometres and
            // the shell becomes a thing you can stand on: a perfectly spherical floor at
            // a constant depth, under every cave on the planet, which is the one shape no
            // geology produces.
            //
            // So the last Taper metres scale the density down to nothing, exactly as the
            // seal scales it down at the top. The wall sits at 0.5, so a passage is solid
            // rock once k drops below a half: the caves thin, narrow and close over the
            // last stretch instead of being sliced off.
            //
            // IT IS A FUNCTION OF POSITION, which is the whole reason it lives here and
            // not in Carve. `depth` comes from the surface lattice, so two requests that
            // disagree about which block they belong to still agree about this voxel --
            // the property the seam and the band floor were both fixed to have, and the
            // property a fade is much easier to break than a cull.
            //
            // THE CULL STAYS. Carve still stops at DepthMetres, so rock below the band
            // costs one distance test and not a noise evaluation. The taper shapes the
            // last stretch inside the band; it does not extend it.
            if (f > 0f && c.Taper > 0f && c.DepthMetres > 0f && !DeepShaft.InHalo(c, ref rel, _seed))
            {
                // A TAPER CANNOT BE LONGER THAN HALF THE BAND, AND THIS IS NOT TIDINESS.
                //
                // An existing config.xml carries <DepthMetres>900</DepthMetres> and has no
                // <Taper> element at all, so it loads the OLD depth and the NEW taper
                // default: 900 and 900. Unclamped that fades the entire band from the
                // surface down -- k < 0.5 below 450 m, so every cave in the lower half of
                // the world closes, and the upper half is scaled down as well. A player
                // who updated the plugin and changed nothing would find their caves
                // filling in, with no setting to point at.
                //
                // Half the band is the most a fade can sensibly be: it still leaves a
                // quarter of the band as solid basement under the deepest passage.
                float fade = c.Taper;
                float half = c.DepthMetres * 0.5f;
                if (fade > half) fade = half;
                float into = depth - (c.DepthMetres - fade);
                if (into > 0f)
                {
                    float k = 1f - into / fade;
                    if (k <= 0f) f = 0f;
                    else f *= k;
                }
            }

            // THE TRAVERSE, LAST AND UNCONDITIONAL.
            //
            // After the seal and after the taper, because both of those exist to close a
            // passage as it approaches a boundary and this is the one passage that is
            // meant to cross them. Taking the max rather than adding keeps it a hole
            // rather than a brightener: where the shaft and an ordinary cave overlap the
            // shaft simply wins, and where they do not the shaft is the only thing there.
            //
            // The early return in the taper above was replaced by `f = 0` for exactly
            // this reason -- returning from inside the taper skipped the shaft, so a
            // traverse passing through the bottom of the band would have been sliced by
            // the very fade that was supposed to bury a different boundary.
            if (DeepShaft.On(c))
            {
                float tv = DeepShaft.Density(c, ref rel, _seed);
                if (tv > f) f = tv;
            }

            // THE TREE, TAKEN AS A MAXIMUM LIKE THE SHAFT.
            //
            // Beside the worm field rather than instead of it, deliberately: both can
            // be looked at in one world, and `width 0` leaves the tree on its own. It
            // is placed after the seal and the taper for the same reason the shaft is
            // -- a trunk's whole purpose is to reach the surface, and a rule written to
            // stop noise worms tearing the crust should not close the one passage that
            // is supposed to come out.
            //
            // AND SHAPED LIKE THE WORMS, WHICH UNTIL 1.7 IT WAS NOT. This is the whole
            // of "the caves were all worms with no rooms or overhangs". The tree used to
            // be added here as a finished density -- a tapered capsule with a linear wall
            // ramp -- AFTER every term that puts character into rock had already been
            // applied to the worm field and could no longer reach it. Strata, joints,
            // pockets and the roughness term shaped the worms; the tree ran underneath
            // them as smooth cones, and on a world where the tree was most of the cave
            // that is what you walked through: tubes.
            //
            // Now the tree reports how far into its wall the point is, as a FRACTION of
            // that passage's own radius, and the fraction goes through the same
            // BandDetailed the worms use. A 27 m trunk and a 1.6 m crawl therefore get
            // ledges and scallops in proportion to their own size, which is what happens
            // in rock: a bedding plane is the same thickness in a hall as in a crawl, so
            // it is a big feature in the crawl and a shelf in the hall. Dividing by the
            // passage radius inside Detail() is exactly that relationship, and it was
            // already written -- it simply had nothing to tell it how wide a branch was.
            if (Branchwork.On(c))
            {
                float bt, brad;
                if (_branch == null
                    ? Branchwork.Nearest(c, ref rel, _seed, _R, _lodHint, out bt, out brad)
                    : Branchwork.Nearest(c, ref rel, ref rel, _seed, _R, _lodHint, out bt, out brad, _branch))
                {
                    // BRANCHWALL IS METRES, AND IT MOVES THE WALL -- which took two
                    // goes to get right, and the first miss is worth recording because
                    // it is a trap in Band() rather than in this feature.
                    //
                    // Band(t, soft) crosses 0.5 at t = 1 FOR EVERY VALUE OF SOFT. Soft
                    // is the width of the blur, not the position of the wall. So the
                    // obvious conversion -- hand BranchWall over as the soft fraction --
                    // left the rock in exactly the same place at 0.5 m and at 8 m, and
                    // the liveness check called the setting inert a second time.
                    //
                    // What BranchWall meant before 1.7 was a linear ramp from open at
                    // the radius to solid BranchWall metres out, so the SURFACE sat at
                    // radius + BranchWall/2. Normalising the distance by that open
                    // radius reproduces it exactly, and the detail terms are then
                    // divided by the passage a player actually walks down rather than
                    // by the skeleton's nominal radius.
                    float half = c.BranchWall * 0.5f;
                    float bopen = brad + half;
                    float bt2 = bt * brad / bopen;
                    float bsoft = c.BranchWall > 0f
                                ? MathHelper.Clamp(c.BranchWall / bopen, 0.02f, 0.9f)
                                : c.Soft;
                    float bw = BandDetailed(bt2, bsoft, ref rel, r, bopen, rough, 0.35f);
                    if (bw > f) f = bw;
                }
            }
            return f;
        }
    }
}
