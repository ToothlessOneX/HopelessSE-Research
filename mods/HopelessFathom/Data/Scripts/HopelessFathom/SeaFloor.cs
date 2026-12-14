// Hopeless Fathom -- A REAL SEABED, AND NO TREES IN IT.
//
// Owner: *"Making an actual seabed under our water and culling the trees there
// would be nice if you could do that"*.
//
// WHY THE TREES ARE THERE AT ALL, which decides how to remove them
// ----------------------------------------------------------------
// Space Engineers does not know this planet has water. The sea is ours -- there
// is no water in the base game -- so the environment generator looked at terrain
// that happens to sit below a waterline we invented, saw grass material, and
// planted a forest. From the game's point of view it is a valley. Every tree
// under the sea is correct behaviour given what the game was told.
//
// TWO JOBS WITH VERY DIFFERENT COSTS, AND THEY ARE NOT SHIPPED THE SAME WAY
// -------------------------------------------------------------------------
//   * CULLING TREES is RUNTIME STATE. `DisableItemsInBox` asks the environment
//     sector to remove items inside a proven-submerged box from its render data.
//     Nothing is written to the save, and a sector rebuild can restore them, so
//     the culling sweep repeats as sectors stream in. The API has no result value
//     to confirm the visual outcome; the counter records matching items submitted.
//
//   * PAINTING THE SEABED is PERMANENT. `IMyStorage.WriteRange` writes materials
//     into the world's voxel storage, it is saved, and it SURVIVES REMOVING THIS
//     MOD. That is not a thing to do to someone's single-player world behind
//     their back, however good it looks. It is OFF by default and only runs when
//     the player asks for it by name, a bounded radius at a time, and says so in
//     the log every time.
//
// HOW THE SECTORS ARE REACHED, since the obvious route is closed
// --------------------------------------------------------------
// `MyPlanetEnvironmentComponent` is NOT whitelisted -- `Sandbox.Game.Entities.Planet`
// is an unlisted child of the listed `Sandbox.Game.Entities`, and a parent does not
// cover its children. But `MyEnvironmentSector extends VRage.Game.Entity.MyEntity`,
// so the sectors are ENTITIES and come out of MyAPIGateway.Entities like anything
// else. And `MyEnvironmentSectorExtensions` -- whitelisted, in the fully open
// `Sandbox.Game.WorldEnvironment` namespace -- carries
//
//     GetItemsInAabb(MyEnvironmentSector, ref BoundingBoxD, List<int>)
//     DisableItemsInBox(MyEnvironmentSector, ref BoundingBoxD)
//
// which take the SECTOR ENTITY and need no access to the logical sector hiding
// behind its private m_owner. The culler uses the engine's box-disable path for
// the render change and uses the item query only to report the affected count.
//
// WHY A BOX AND NOT PER-ITEM POSITIONS
// ------------------------------------
// Per-item positions live on the logical sector (`GetItem`, `IterateItems`), which
// is not reachable. The box is, and a box is enough IF it is used conservatively:
// a sub-box is disabled only when EVERY ONE of its eight corners is below the
// waterline. That cannot disable a tree that is above water -- which is the only
// error that would be visible and annoying -- at the cost of leaving a fringe of
// trees right at the shoreline, where the ground is barely submerged anyway.
// Subdividing the sector handles the shore gradient without any item data at all.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using Sandbox.Game.Entities;
using Sandbox.Game.WorldEnvironment;
using VRage.Game.Entity;
using VRage.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace HopelessFathom
{
    public static class SeaFloor
    {
        // ---- tree culling -------------------------------------------------------

        public static bool CullItems = true;

        /// <summary>
        /// Clear the "culling died" latch.
        ///
        /// STANDING RULE: a state a mod can enter must have a way out that the mod itself fires.
        /// `s_cullDead` had none -- `/seabed trees` flipped `CullItems` while the latch stayed
        /// set, so once culling died the toggle reported ON and did nothing until a reload.
        /// </summary>
        public static void ReviveCulling()
        {
            s_cullDead = false;
            CullFailures = 0;
            s_deadTick = 0;
        }

        /// <summary>Whether culling has latched off, for the instruments.</summary>
        public static bool CullingDead { get { return s_cullDead; } }

        /// <summary>Ticks between culling passes. Sectors stream in, so this must repeat.</summary>
        public static int CullEveryTicks = 60;

        /// <summary>Only sectors within this of the camera. Beyond it nothing is visible.</summary>
        public static double CullRangeM = 3000.0;

        /// <summary>Sector subdivisions per axis when it crosses a shoreline. 4 = 64 boxes.</summary>
        public static int CullSubdiv = 4;

        /// <summary>Only cull boxes at or below the local water surface.</summary>
        public static double CullMarginM = 0.0;

        /// <summary>Metres between sector probes. No sector-size constant ships, so this does
        /// not pretend to know one: every sector found contributes its AABB to a skip list, so
        /// the cost is driven by the number of SECTORS, not by this number.</summary>
        public static double CullProbeM = 96.0;

        /// <summary>Probe lookups per pass. The cursor carries across passes, so a wide range
        /// costs the same per frame and takes more frames.</summary>
        public static int CullProbesPerTick = 900;

        /// <summary>Sectors actually processed per pass.</summary>
        public static int CullSectorsPerTick = 24;

        /// <summary>Ticks the latch waits before retrying itself. 3600 = about a minute.</summary>
        public static int CullRetryTicks = 3600;

        /// <summary>False selects the old global-entity scan. It finds nothing; see CullTick.</summary>
        public static bool UseOwnerProbe = true;

        public static int SectorsSeen, SectorsCulled, BoxesDisabled, ItemsDisabled, CullFailures;
        public static int SectorsPending; public static long ProbesRun;

        static int s_tick;
        static bool s_cullDead;
        static int s_deadTick;
        static long s_cursor;
        static bool s_saidOwner, s_saidNoOwner, s_saidCulled;
        static IMyEnvironmentOwner s_owner;
        static MyPlanet s_ownerFor;
        static readonly List<BoundingBoxD> s_done = new List<BoundingBoxD>();
        static readonly List<int> s_itemIds = new List<int>();
        static readonly HashSet<IMyEntity> s_ents = new HashSet<IMyEntity>();

        public static void Forget()
        {
            s_tick = 0; s_cullDead = false; s_paintDead = false;
            s_deadTick = 0; s_cursor = 0; s_done.Clear();
            s_owner = null; s_ownerFor = null; s_saidOwner = false; s_saidNoOwner = false; s_saidCulled = false;
            SectorsSeen = SectorsCulled = BoxesDisabled = ItemsDisabled = CullFailures = 0;
            SectorsPending = 0; ProbesRun = 0;
            PaintedCells = PaintCalls = 0; s_paintQueued = false;
            ChunksPainted = SkippedDeep = 0; s_autoTick = 0; s_paintDone.Clear();
        }

        /// <summary>
        /// One culling pass. Driven from the sim half.
        ///
        /// REPEATS ON PURPOSE. Environment sectors stream in and out as the player moves, and a
        /// sector that arrives after the pass would otherwise keep its trees. The pass is cheap
        /// because it only touches sectors inside CullRangeM and skips any whose work is still
        /// pending.
        /// </summary>
        /// <summary>
        /// *** WHY THIS WAS NEVER CULLING ANYTHING. ***
        ///
        /// Owner, 2026-10-09: *"trees are still under the water ... you fixed nothing when I told
        /// you about it last time."* He is right, and this is why.
        ///
        /// The pass used to find its sectors like this:
        ///
        ///     MyAPIGateway.Entities.GetEntities(s_ents, null);
        ///     foreach (var e in s_ents) { var sector = e as MyEnvironmentSector; ... }
        ///
        /// `MyEnvironmentSector` DOES extend `MyEntity`, so that compiles and reads as obviously
        /// correct -- and it is never registered with `MyEntities`. Verified against the shipped
        /// `Sandbox.Game.dll`: the whole `MyEnvironmentSector` class body contains ZERO calls to
        /// `MyEntities::Add`. Sectors are owned by the planet's environment component and the
        /// global entity list has never contained one.
        ///
        /// So the loop iterated every entity in the world, matched nothing, incremented nothing,
        /// threw nothing and logged nothing. `SectorsSeen` stayed 0. What I "fixed" last time was
        /// the EXCEPTION path and the revive latch on a loop that cannot reach its exception path,
        /// because it never does any work. Evidence that this was the state: `Fathom.log` from the
        /// owner's 2026-10-09 session, 23,656 bytes, contains not one `seafloor:` line.
        ///
        /// *** THE ROUTE THAT ACTUALLY REACHES SECTORS, AND WHY IT IS THIS ONE. ***
        /// `MyPlanetEnvironmentComponent.GetSectorsInRange` is the natural call and it is
        /// **DENIED** by the mod whitelist -- `Sandbox.Game.Entities.Planet` is not a permitted
        /// namespace, and no shipped running code of ours uses it, so the gate stands. But that
        /// component implements `IMyEnvironmentOwner`, which lives in
        /// `Sandbox.Game.WorldEnvironment`, which IS permitted. So: walk the planet's component
        /// container, take the first component that IS an `IMyEnvironmentOwner`, and ask it for
        /// sectors by position. Compile-checked and gated: 16 referenced, 0 denied.
        ///
        /// There is no sector-size constant to read (`MyEnvironmentSectorConstants` carries only
        /// `MaximumLod`), so the probe does not assume one: it steps a grid, and every sector it
        /// finds contributes its own AABB to a skip list, so the probe count collapses to roughly
        /// the number of sectors rather than the number of grid cells.
        ///
        /// REPEATS ON PURPOSE -- sectors stream in and out as the player moves -- and is budgeted
        /// per tick with a cursor that carries across ticks, so a wide range costs the same per
        /// frame and simply takes more frames to sweep.
        /// </summary>
        public static void CullTick(Vector3D eye, Vector3D centre, double seaR)
        {
            if (!CullItems) return;

            // *** THE LATCH NOW HAS AN EXIT THE MOD ITSELF FIRES. ***
            // Standing rule, written down and then not followed: a state a mod can enter must
            // have a way out that the mod itself fires. `s_cullDead` only had `/seabed trees`,
            // which is a human typing a command -- not an exit. It cools down and retries.
            if (s_cullDead)
            {
                if (++s_deadTick < CullRetryTicks) return;
                s_deadTick = 0; s_cullDead = false; CullFailures = 0;
                FathomLog.Line("seafloor: culling cooled down after failures; retrying.", true);
            }

            if ((++s_tick % Math.Max(1, CullEveryTicks)) != 0) return;

            try
            {
                if (!UseOwnerProbe) { CullTickEntityScan(eye, centre, seaR); return; }

                var owner = Owner();
                if (owner == null)
                {
                    // A POSITIVE SIGNAL FOR THE FAILURE THAT HAS NO EXCEPTION. The old loop's
                    // silence is the whole reason this went unfixed for a day.
                    if (!s_saidNoOwner)
                    {
                        s_saidNoOwner = true;
                        FathomLog.Line("seafloor: no IMyEnvironmentOwner on the planet's component "
                            + "container -- tree culling cannot run. Nothing else is affected.", true);
                    }
                    return;
                }
                if (!s_saidOwner)
                {
                    s_saidOwner = true;
                    FathomLog.Line("seafloor: environment owner found; tree culling is live.", true);
                }

                Vector3D up = eye - centre;
                double upl = up.Length();
                if (upl < 1.0) return;
                up /= upl;
                Vector3D t1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(up));
                Vector3D t2 = Vector3D.Cross(up, t1);

                double probe = CullProbeM < 8.0 ? 8.0 : CullProbeM;
                int steps = (int)Math.Ceiling(CullRangeM / probe);
                int side = 2 * steps + 1;
                long total = (long)side * side;
                double rangeSq = CullRangeM * CullRangeM;

                s_done.Clear();
                int probes = 0, sectors = 0;
                while (probes < CullProbesPerTick && sectors < CullSectorsPerTick && probes < total)
                {
                    long idx = s_cursor % total;
                    s_cursor++;
                    probes++; ProbesRun++;

                    double ox = ((int)(idx % side) - steps) * probe;
                    double oy = ((int)(idx / side) - steps) * probe;
                    if (ox * ox + oy * oy > rangeSq) continue;

                    Vector3D d = (eye + t1 * ox + t2 * oy) - centre;
                    double dl = d.Length();
                    if (dl < 1.0) continue;
                    Vector3D at = centre + d / dl * seaR;

                    bool already = false;
                    for (int i = 0; i < s_done.Count; i++)
                        if (In(s_done[i], at)) { already = true; break; }
                    if (already) continue;

                    MyEnvironmentSector sec = null;
                    try { sec = owner.GetSectorForPosition(at); } catch { }
                    if (sec == null) continue;
                    SectorsSeen++;

                    BoundingBoxD box;
                    try { box = sec.PositionComp.WorldAABB; } catch { continue; }
                    s_done.Add(box);        // recorded even if skipped below, so we stop re-probing it
                    sectors++;

                    // HasWorkPending: a sector mid-build will have its items replaced, so
                    // disabling them now is wasted and may be undone. It is retried next sweep.
                    if (sec.HasWorkPending()) { SectorsPending++; continue; }

                    if (CullSector(sec, box, centre, seaR)) SectorsCulled++;
                }

                // ONE POSITIVE LINE WHEN IT FIRST DOES SOMETHING. The previous version could
                // not have produced this line at any point, which is the whole lesson.
                if (!s_saidCulled && BoxesDisabled > 0)
                {
                    s_saidCulled = true;
                    FathomLog.Line("seafloor: first submerged boxes submitted for culling -- " + Report(), true);
                }
            }
            catch (Exception ex)
            {
                // Log ToString(), not Message -- `Buoyancy.cs` states that rule in this same mod.
                CullFailures++;
                if (CullFailures == 1)
                    FathomLog.Line("seafloor: item culling THREW (1st of 6 allowed) -- "
                        + ex.ToString(), true);
                if (CullFailures > 6)
                {
                    s_cullDead = true; s_deadTick = 0;
                    FathomLog.Line("seafloor: item culling paused after " + CullFailures
                        + " failures; it retries itself in " + CullRetryTicks
                        + " ticks. Last throw -- " + ex.ToString(), true);
                }
            }
        }

        static bool In(BoundingBoxD b, Vector3D p)
        {
            return p.X >= b.Min.X && p.X <= b.Max.X
                && p.Y >= b.Min.Y && p.Y <= b.Max.Y
                && p.Z >= b.Min.Z && p.Z <= b.Max.Z;
        }

        /// <summary>
        /// The planet's environment owner, cached per planet. Reached by walking the component
        /// container rather than by naming `MyPlanetEnvironmentComponent`, which the whitelist
        /// denies. See the note on CullTick.
        /// </summary>
        static IMyEnvironmentOwner Owner()
        {
            MyPlanet pl = null;
            try { pl = PlanetWater.Planet; } catch { }
            if (pl == null) return null;
            if (!ReferenceEquals(pl, s_ownerFor)) { s_owner = null; s_ownerFor = pl; s_saidOwner = false; s_saidNoOwner = false; }
            if (s_owner != null) return s_owner;
            try
            {
                foreach (var c in pl.Components)
                {
                    var o = c as IMyEnvironmentOwner;
                    if (o != null) { s_owner = o; break; }
                }
            }
            catch { }
            return s_owner;
        }

        /// <summary>
        /// THE OLD DISCOVERY, KEPT BESIDE THE NEW ONE AND NOT IN THE WAY. It is retained because
        /// the standing rule is that a replaced path stays reachable, and because it documents a
        /// mistake worth not repeating -- not because it works. It cannot: sectors are not in the
        /// global entity list. `UseOwnerProbe = false` selects it.
        /// </summary>
        static void CullTickEntityScan(Vector3D eye, Vector3D centre, double seaR)
        {
            s_ents.Clear();
            MyAPIGateway.Entities.GetEntities(s_ents, null);
            double rangeSq = CullRangeM * CullRangeM;
            foreach (var e in s_ents)
            {
                var sector = e as MyEnvironmentSector;
                if (sector == null) continue;
                SectorsSeen++;
                if (sector.HasWorkPending()) { SectorsPending++; continue; }
                BoundingBoxD box;
                try { box = sector.PositionComp.WorldAABB; } catch { continue; }
                if (Vector3D.DistanceSquared(box.Center, eye) > rangeSq) continue;
                if (CullSector(sector, box, centre, seaR)) SectorsCulled++;
            }
        }

        /// <summary>
        /// Disable items in whichever parts of this sector are genuinely under water.
        /// Water level is local to each point because separate lakes can sit at different heights.
        /// Returns true if anything was disabled.
        /// </summary>
        static bool CullSector(MyEnvironmentSector sector, BoundingBoxD box,
                               Vector3D centre, double seaR)
        {
            // Sample a 3x3x3 lattice before subdividing. A single dry centre used to reject an
            // entire sector, including wet corners. Conversely, probing all 512 child boxes in
            // every dry sector was much too expensive.
            int wetSamples = WetSamples(box, centre, seaR);
            if (wetSamples == 0) return false;
            if (wetSamples == 27)
            {
                return DisableBoxItems(sector, box);
            }

            // The sector crosses a shoreline or lake boundary. Check each smaller box against
            // its own local lake levels; requiring all corners and the centre to be submerged
            // keeps dry trees safe while catching wet portions whose sector centre is on land.
            int n = CullSubdiv < 1 ? 1 : CullSubdiv;
            Vector3D step = (box.Max - box.Min) / n;
            bool any = false;
            for (int x = 0; x < n; x++)
            for (int y = 0; y < n; y++)
            for (int z = 0; z < n; z++)
            {
                Vector3D lo = box.Min + new Vector3D(step.X * x, step.Y * y, step.Z * z);
                var sub = new BoundingBoxD(lo, lo + step);
                if (WetSamples(sub, centre, seaR) != 27) continue;
                if (DisableBoxItems(sector, sub)) any = true;
            }
            return any;
        }

        static int WetSamples(BoundingBoxD box, Vector3D centre, double seaR)
        {
            int wet = 0;
            Vector3D step = (box.Max - box.Min) * 0.5;
            for (int x = 0; x <= 2; x++)
            for (int y = 0; y <= 2; y++)
            for (int z = 0; z <= 2; z++)
            {
                Vector3D point = box.Min + new Vector3D(step.X * x, step.Y * y, step.Z * z);
                if (WetAt(point, centre, seaR)) wet++;
            }
            return wet;
        }

        static bool DisableBoxItems(MyEnvironmentSector sector, BoundingBoxD box)
        {
            s_itemIds.Clear();
            sector.GetItemsInAabb(ref box, s_itemIds);
            if (s_itemIds.Count == 0) return false;

            // Use the environment sector's purpose-built render-cull API. EnableItem only calls
            // the item's storage-module OnItemEnable callback; for environmental definitions
            // without a storage module that callback is a no-op, even though our call counter
            // would still make it look like the tree had been removed. DisableItemsInBox goes
            // through the sector's logical data view and updates the rendered item instances.
            // The preceding query remains useful for an honest count of items in the affected box.
            sector.DisableItemsInBox(ref box);
            ItemsDisabled += s_itemIds.Count;
            BoxesDisabled++;
            return true;
        }

        static bool WetAt(Vector3D point, Vector3D centre, double seaR)
        {
            double level = LevelFor(point, centre, seaR);
            if (double.IsNaN(level)) return false;

            Vector3D radial = point - centre;
            double radius = radial.Length();
            if (radius > level - CullMarginM) return false;

            // Match the water/depth wet test: a point must be below this basin's surface
            // AND at or above the local terrain surface. Radius alone mistakes dry ground
            // inside a basin's broad directional cell for submerged ground.
            double ground = PlanetWater.GroundRadius(point);
            return Hydro.IsWetOrFlooded(ground, level, radius, false);
        }

        static Vector3D Corner(BoundingBoxD b, int i)
        {
            return new Vector3D((i & 1) == 0 ? b.Min.X : b.Max.X,
                                (i & 2) == 0 ? b.Min.Y : b.Max.Y,
                                (i & 4) == 0 ? b.Min.Z : b.Max.Z);
        }

        /// <summary>
        /// The waterline radius over a point. Use the same basin-resolved physics lookup as the
        /// water depth system, not the neighboring-cell render lookup; NaN means no basin water.
        /// </summary>
        static double LevelFor(Vector3D world, Vector3D centre, double seaR)
        {
            // *** NOT READY IS NOT PERMISSION, AND seaR IS NOT A WATERLINE HERE. ***
            //
            // This fell back to `seaR` until Lakes had solved. On this planet seaR is 60,841 m
            // and the terrain runs 59,400..67,200 m, so for the first minute of every session
            // every dry highland below 60,841 read as submerged -- which would have had the tree
            // cull deleting forests on dry land and the painter sanding them, both from one
            // global number on a planet with 421 separate lakes and no connected ocean.
            //
            // Until the waterline is actually known, the answer is "no water here", which every
            // caller already treats as "do nothing".
            if (!Lakes.Ready) return double.NaN;
            return Lakes.LevelForPhysics(world - centre); // NaN propagates; callers skip dry cells
        }

        // ---- the seabed material, OPT IN ---------------------------------------

        /// <summary>
        /// *** THIS WRITES THE SAVE, AND IT IS ON. ***
        ///
        /// Owner, 2026-10-09: *"seafloor paint was built to preform a function dammit. Why would
        /// we creat it to leave it turned off? that is stupid."* He is right. A feature shipped
        /// off by default is not a cautious feature, it is an absent one, and the whole reason the
        /// bed reads as bare rock is that nothing ever called the thing built to paint it.
        ///
        /// WORSE, AND THE PART THAT MAKES THE "SWITCH" A FICTION: nothing read this field.
        /// `PaintTick` gated on `s_paintQueued`, `QueuePaint` gated on nothing, and neither looked
        /// at `PaintEnabled` at all. The only thing actually keeping paint off was that the sole
        /// caller of `QueuePaint` was a chat command. So this was a dead field that read as a
        /// deliberate safety decision. It is now honoured in both places AND defaulted on.
        ///
        /// What makes that safe is the write itself, not the switch: MATERIAL ONLY, never
        /// Content, so the SHAPE of the terrain cannot change -- no holes, no floating ground,
        /// nothing that can strand a base. Every block is READ first, so no material is invented
        /// where there is no ground. Cells above the local waterline are skipped, columns with no
        /// water over them are skipped, and `BedSkinM` keeps it to the bed instead of repainting
        /// the whole submerged half of the planet. The worst case is a patch of the wrong colour,
        /// repaintable by painting it back.
        /// </summary>
        public static bool PaintEnabled = true;

        /// <summary>
        /// Paint the bed the player is actually at, without being asked. Off would mean the
        /// feature only exists for whoever remembers to type `/seabed paint`.
        /// </summary>
        public static bool PaintAuto = false;

        /// <summary>Ticks between auto-paint checks. 120 = twice a second's worth of idle cost.</summary>
        public static int PaintAutoEveryTicks = 120;

        /// <summary>
        /// Size of the bookkeeping cell for "this patch is done", in metres, keyed on DIRECTION
        /// from the planet centre so swimming up and down does not re-queue the same ground.
        /// </summary>
        public static double PaintChunkM = 200.0;

        /// <summary>
        /// Metres below the terrain surface that count as BED. A seabed is a skin: without this
        /// the pass repaints every voxel below the waterline, so mining under a lake would hit
        /// sand hundreds of metres down.
        /// </summary>
        public static double BedSkinM = 4.0;

        /// <summary>Material to paint the bed with, by subtype name. Resolved once, on demand.</summary>
        // *** "Sand_01" DOES NOT EXIST. *** This said Sand_01 for an entire segment and would
        // have failed its material lookup on first use. The shipped planetary set jumps straight
        // to Sand_02 -- there is no Sand_01 -- confirmed 2026-10-04 against
        // Content/Data/VoxelMaterials_planetary.sbc rather than from memory. 60 voxel material
        // subtypes ship in total; an earlier note in this project saying 43 was wrong.
        public static string BedMaterial = "Sand_02";

        /// <summary>Radius around the player painted by one /seabed paint. Bounded on purpose.</summary>
        public static double PaintRadiusM = 250.0;

        /// <summary>Voxels per side of one write block. 32 keeps each WriteRange small.</summary>
        public static int PaintBlock = 32;

        /// <summary>Blocks written per tick while a paint job runs.</summary>
        public static int PaintBlocksPerTick = 1;

        public static int PaintedCells, PaintCalls, ChunksPainted, SkippedDeep;
        static bool s_paintDead, s_paintQueued;
        static int s_autoTick;
        static double[] s_surf;
        static readonly HashSet<long> s_paintDone = new HashSet<long>();
        static Vector3D s_paintAt;
        static MyStorageData s_pdata;
        static byte s_bedIndex = 0xFF;
        static int s_px, s_py, s_pz, s_pn;
        static Vector3I s_pbase;

        /// <summary>Ask for a paint job centred on a point. Returns the message to show.</summary>
        public static string QueuePaint(Vector3D at)
        {
            if (!PaintEnabled) return "seabed: painting is disabled (SeaFloor.PaintEnabled).";
            if (s_paintDead) return "seabed: painting is off after a failure this session.";
            s_paintAt = at; s_paintQueued = true; s_px = s_py = s_pz = 0; s_pn = 0;
            return "seabed: painting " + BedMaterial + " within " + PaintRadiusM.ToString("0")
                 + " m. THIS IS WRITTEN INTO YOUR SAVE and survives removing the mod.";
        }

        public static void CancelPaint() { s_paintQueued = false; }
        public static bool Painting { get { return s_paintQueued; } }

        /// <summary>
        /// Advance a queued paint job. Material only -- never Content -- so the SHAPE of the
        /// terrain cannot change: no holes, no floating ground, nothing that could strand a
        /// base. The worst case is a patch of the wrong colour, which is undoable by painting
        /// it back.
        /// </summary>
        public static void PaintTick(MyPlanet planet, Vector3D centre, double seaR)
        {
            if (!PaintEnabled || s_paintDead || planet == null || !SeaBedPreparation.Authority) return;

            // *** QUEUE THE GROUND THE PLAYER IS STANDING IN, UNASKED. ***
            // Keyed on DIRECTION from the planet centre, so swimming up and down does not
            // re-queue the same patch, and a patch with no water over it is marked done so it is
            // tested once and never again.
            if (!s_paintQueued)
            {
                if (!PaintAuto || SeaBedPreparation.Enabled) return;
                if ((++s_autoTick % Math.Max(1, PaintAutoEveryTicks)) != 0) return;

                Vector3D eye;
                try { eye = PlanetWater.LastEye; } catch { return; }
                Vector3D rel = eye - centre;
                double rl = rel.Length();
                if (rl < 1.0) return;

                long k = ChunkKey(rel / rl * seaR);
                if (s_paintDone.Contains(k)) return;

                double lv = LevelFor(eye, centre, seaR);
                if (double.IsNaN(lv)) { s_paintDone.Add(k); return; }      // no water here
                double gr;
                try { gr = PlanetWater.GroundRadius(eye); } catch { return; }
                if (gr > lv) { s_paintDone.Add(k); return; }                // dry land here

                s_paintDone.Add(k);
                ChunksPainted++;
                QueuePaint(eye);
                FathomLog.Line("seabed: auto-painting " + BedMaterial
                    + " around the player (patch " + ChunksPainted + ", water "
                    + (lv - gr).ToString("0") + " m deep here).", true);
            }

            try
            {
                var vb = planet as IMyVoxelBase;
                if (vb == null) { s_paintDead = true; return; }
                var st = vb.Storage;
                if (st == null) return;
                if (s_pdata == null) s_pdata = new MyStorageData();
                if (s_bedIndex == 0xFF && !ResolveMaterial()) { s_paintQueued = false; return; }

                if (s_pn == 0)
                {
                    Vector3D rel = s_paintAt - vb.PositionLeftBottomCorner;
                    int r = (int)Math.Ceiling(PaintRadiusM);
                    s_pbase = new Vector3I((int)rel.X - r, (int)rel.Y - r, (int)rel.Z - r);
                    s_pn = (2 * r) / PaintBlock + 1;
                }

                for (int done = 0; done < PaintBlocksPerTick; done++)
                {
                    if (s_px >= s_pn)
                    {
                        s_paintQueued = false;
                        FathomLog.Line("seabed: paint finished -- " + PaintedCells
                            + " voxels set to " + BedMaterial + " over " + PaintCalls + " writes.", true);
                        return;
                    }
                    var min = s_pbase + new Vector3I(s_px * PaintBlock, s_py * PaintBlock, s_pz * PaintBlock);
                    var max = min + new Vector3I(PaintBlock - 1, PaintBlock - 1, PaintBlock - 1);
                    PaintBlockAt(st, vb, min, max, centre, seaR);

                    if (++s_pz >= s_pn) { s_pz = 0; if (++s_py >= s_pn) { s_py = 0; s_px++; } }
                }
            }
            catch (Exception e)
            {
                s_paintDead = true; s_paintQueued = false;
                FathomLog.Line("seabed: painting OFF after a throw -- " + e.ToString(), true);
            }
        }

        static void PaintBlockAt(IMyStorage st, IMyVoxelBase vb, Vector3I min, Vector3I max,
                                 Vector3D centre, double seaR)
        {
            Vector3I size = st.Size;
            if (min.X < 0 || min.Y < 0 || min.Z < 0) return;
            if (max.X >= size.X || max.Y >= size.Y || max.Z >= size.Z) return;

            // READ FIRST. A write must not invent material where there is no ground, so the
            // block is read, only the cells that already hold SOMETHING are changed, and the
            // rest is written back as it was.
            s_pdata.Resize(max - min + Vector3I.One);
            st.ReadRange(s_pdata, MyStorageDataTypeFlags.Material, 0, min, max);

            bool touched = false;
            Vector3I d = max - min + Vector3I.One;

            // *** TWO CHEAP REJECTS BEFORE ANY SURFACE SAMPLING. ***
            // A paint patch is a 500 m box around the player and most of it is air or water, so
            // the expensive pass below must not run for every block in it.
            //
            // First, with no planet queries at all: does this block hold anything paintable?
            bool anyPaintable = false;
            {
                int n = d.X * d.Y * d.Z;
                for (int i2 = 0; i2 < n; i2++)
                {
                    byte c2 = s_pdata.Material(i2);
                    if (c2 != 0 && c2 != s_bedIndex) { anyPaintable = true; break; }
                }
            }
            if (!anyPaintable) return;

            // Second, one waterline and one surface query for the whole block.
            {
                Vector3D bc = vb.PositionLeftBottomCorner
                            + new Vector3D(min.X + d.X * 0.5, min.Y + d.Y * 0.5, min.Z + d.Z * 0.5);
                double bcr = (bc - centre).Length();
                double half = 0.5 * Math.Sqrt((double)d.X * d.X + (double)d.Y * d.Y + (double)d.Z * d.Z);
                double lvc = LevelFor(bc, centre, seaR);
                if (double.IsNaN(lvc)) return;                       // no water over this block
                if (bcr - half > lvc) return;                        // wholly above the waterline
                double grc;
                try { grc = PlanetWater.GroundRadius(bc); } catch { grc = 0.0; }
                if (grc > 1.0 && (grc - BedSkinM) - bcr > half) return;   // wholly below the bed
            }

            // *** THE TERRAIN SURFACE, PER 4-VOXEL SUB-BLOCK. ***
            // The skin test needs the surface radius above each cell. Asking per voxel would be
            // 32,768 heightmap samples for one 32^3 block; asking per 4x4x4 sub-block is 512, and
            // the surface cannot move far across 4 m. The buffer is reused, not reallocated.
            const int sub = 4;
            int nsx = (d.X + sub - 1) / sub, nsy = (d.Y + sub - 1) / sub, nsz = (d.Z + sub - 1) / sub;
            int need = nsx * nsy * nsz;
            if (s_surf == null || s_surf.Length < need) s_surf = new double[need];
            for (int sz = 0; sz < nsz; sz++)
            for (int sy = 0; sy < nsy; sy++)
            for (int sx = 0; sx < nsx; sx++)
            {
                var c = new Vector3D(
                    min.X + Math.Min(d.X - 1, sx * sub + sub / 2),
                    min.Y + Math.Min(d.Y - 1, sy * sub + sub / 2),
                    min.Z + Math.Min(d.Z - 1, sz * sub + sub / 2));
                double g;
                try { g = PlanetWater.GroundRadius(vb.PositionLeftBottomCorner + c); }
                catch { g = 0.0; }
                s_surf[(sz * nsy + sy) * nsx + sx] = g;
            }
            for (int z = 0; z < d.Z; z++)
            for (int y = 0; y < d.Y; y++)
            for (int x = 0; x < d.X; x++)
            {
                var at = new Vector3I(x, y, z);
                int i = s_pdata.ComputeLinear(ref at);
                byte cur = s_pdata.Material(i);
                if (cur == 0) continue;                       // empty: nothing to repaint
                if (cur == s_bedIndex) continue;              // already the bed

                // *** DO NOT FIGHT THE SEDIMENT MODEL. ***
                // `SeaBedFill` writes Sand_02 on a worked bed and Soil on a deep calm one, from
                // the grain model. This painter writes one material everywhere. Left alone, the
                // two would oscillate on every deep bed: Fill writes Soil, this repaints Sand_02,
                // Fill writes Soil again -- each seeing the other's answer as "not mine" -- which
                // is unbounded WriteRange churn into the player's save and a bed that never
                // settles on the answer the grain model actually computed.
                //
                // The grain model is the better answer, so anything it has already written counts
                // as bed and is left as it is.
                byte bf = SeaBedFill.FineIndex, bc = SeaBedFill.CoarseIndex;
                if (bf != 0xFF && cur == bf) continue;
                if (bc != 0xFF && cur == bc) continue;
                Vector3D w = vb.PositionLeftBottomCorner + new Vector3D(min.X + x, min.Y + y, min.Z + z);
                double lv = LevelFor(w, centre, seaR);
                if (double.IsNaN(lv)) continue;               // no water over this column
                double rr = (w - centre).Length();
                if (rr > lv) continue;                        // above the waterline

                // BED, NOT BEDROCK. Only the skin under the terrain surface is a seabed; the
                // rock below it is rock, and painting it would put sand in every mine shaft
                // sunk under a lake.
                double sr = s_surf[((z / sub) * nsy + (y / sub)) * nsx + (x / sub)];
                if (sr <= 1.0) continue;
                if (sr - rr > BedSkinM) { SkippedDeep++; continue; }

                s_pdata.Material(i, s_bedIndex);
                PaintedCells++; touched = true;
            }
            if (!touched) return;
            st.WriteRange(s_pdata, MyStorageDataTypeFlags.Material, min, max);
            PaintCalls++;
        }

        /// <summary>A direction-keyed cell for the "already painted here" set.</summary>
        static long ChunkKey(Vector3D onSphere)
        {
            double m = PaintChunkM < 16.0 ? 16.0 : PaintChunkM;
            long x = (long)Math.Floor(onSphere.X / m);
            long y = (long)Math.Floor(onSphere.Y / m);
            long z = (long)Math.Floor(onSphere.Z / m);
            // Mask before widening: a negative component sign-extends and collides half the
            // planet with the other half.
            return ((long)(uint)(x & 0x1FFFFF) << 42)
                 | ((long)(uint)(y & 0x1FFFFF) << 21)
                 |  (long)(uint)(z & 0x1FFFFF);
        }

        static bool ResolveMaterial()
        {
            try
            {
                var def = Sandbox.Definitions.MyDefinitionManager.Static
                            .GetVoxelMaterialDefinition(BedMaterial);
                if (def == null)
                {
                    FathomLog.Line("seabed: no voxel material called '" + BedMaterial + "'.");
                    return false;
                }
                s_bedIndex = def.Index;
                return true;
            }
            catch (Exception e)
            { FathomLog.Line("seabed: material lookup failed -- " + e.ToString(), true); return false; }
        }

        public static string Report()
        {
            return "seafloor: " + (s_owner != null ? "owner ok" : "NO OWNER")
                 + ", " + ProbesRun + " probes, sectors " + SectorsSeen + " seen, "
                 + SectorsPending + " pending, " + SectorsCulled
                 + " culled, " + BoxesDisabled + " boxes, " + ItemsDisabled + " matching items submitted"
                 + (CullFailures > 0 ? (", " + CullFailures + " THROWS") : "")
                 + (s_cullDead ? " (CULLING OFF -- /seabed trees to revive)"
                               : (CullItems ? "" : " (culling toggled off)"))
                 + "; paint " + (PaintEnabled ? (PaintAuto ? "auto" : "manual") : "OFF")
                 + " " + ChunksPainted + " patches, " + PaintedCells + " voxels over "
                 + PaintCalls + " writes, " + SkippedDeep + " too deep to be bed"
                 + (s_paintQueued ? " (running)" : "");
        }
    }
}
