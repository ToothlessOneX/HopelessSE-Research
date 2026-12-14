using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// Creates the voxel bodies described by a SystemLayout. SERVER ONLY.
    ///
    /// Idempotency is the entire point of this class. It runs on every world
    /// load, and on every load after the first it must do nothing. Two
    /// independent guards enforce that:
    ///
    ///   1. PlanetSpec.Spawned, persisted in the save.
    ///   2. A live scan of existing planet entities, matched by position.
    ///
    /// The second guard matters because the first can lie. If the game crashed
    /// between spawning a planet and saving, Spawned is false but the planet
    /// exists. Trusting the flag alone gives you a duplicate planet occupying
    /// the same coordinates -- which is unrecoverable without hand-editing
    /// the .sbs. Belt and braces here is cheap; the failure it prevents is not.
    /// </summary>
    public class PlanetSpawner
    {
        /// <summary>
        /// Two bodies closer than this are treated as the same body. Generous,
        /// because we compare against a planet's centre and SE may nudge
        /// placement slightly on creation.
        /// </summary>
        private const double SamePlanetToleranceMetres = 5000.0;

        /// <summary>
        /// What the spawn-time clearance check needs. Both may be null, and
        /// both being null is the ordinary case: it then falls back to
        /// enumerating live planets, which is all it did before.
        /// </summary>
        private readonly ValidatedConfig _config;
        private readonly RealGasGiantsApi _gasGiants;
        private readonly HashSet<string> _clearanceScanHolds =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public PlanetSpawner() : this(null, null) { }

        public PlanetSpawner(ValidatedConfig config, RealGasGiantsApi gasGiants)
        {
            _config = config;
            _gasGiants = gasGiants;
        }

        /// <summary>
        /// Spawn anything in the layout not already present.
        /// Returns the number of bodies newly created.
        /// </summary>
        /// <summary>
        /// Spawn every body that is missing, or at most <paramref name="budget"/>
        /// of them.
        ///
        /// A budget of 0 means no limit, which is the original behaviour and
        /// the default. A positive budget is what SpreadPlanetSpawn uses to
        /// build the system a couple of bodies per tick instead of freezing the
        /// load screen for 35-45 seconds. Which bodies get made, and where, is
        /// identical either way -- only the timing differs.
        /// </summary>
        public int SpawnMissing(SystemLayout layout, int budget = 0)
        {
            if (layout?.Planets == null) return 0;

            // Hard gate. A client that reaches this method is a bug, but the
            // gate means it is a harmless bug rather than a desync.
            if (!MyAPIGateway.Multiplayer.IsServer)
            {
                Log.Error("SpawnMissing called on a client -- ignored");
                return 0;
            }

            List<Vector3D> existing = GetExistingPlanetCentres();
            int created = 0;

            if (!PlanetSpawningWired)
            {
                Log.Info("Planet spawning is NOT WIRED (PlanetSpawner.PlanetSpawningWired = false). " +
                         "The CreatePlanet API needs to be identified -- see README. " +
                         (MarkersWithoutPlanets
                            ? "TEST MODE: marking bodies present so GPS markers are still created."
                            : "No markers will be created."));
            }

            foreach (var spec in layout.Planets)
            {
                if (spec == null) continue;

                // GUARD 1: exact identity. If we recorded an EntityId and that
                // entity is still a live planet, this body exists -- no
                // geometry involved, no tolerance to get wrong. This is the
                // check that should almost always fire on reload, and it is
                // first because it cannot produce a false negative the way a
                // distance comparison can.
                if (spec.Spawned && spec.EntityId != 0 && PlanetEntityExists(spec.EntityId))
                    continue;

                // GUARD 2: position. Compare CENTRES, not the requested
                // position -- see PlanetSpec.GetCenter for why those differ.
                Vector3D target = spec.GetCenter();

                if (spec.Spawned && IsPlanetNear(existing, target))
                    continue; // flag agrees with reality: nothing to do

                if (IsPlanetNear(existing, target))
                {
                    // Reality disagrees with the flag. Trust reality and repair
                    // the flag rather than spawning on top of an existing body.
                    Log.Info("Planet '" + spec.Name + "' already exists but was not " +
                             "flagged as spawned. Repairing flag.");
                    spec.Spawned = true;
                    continue;
                }

                // GUARD 3: SOMEBODY ELSE'S PLANET IS THERE.
                //
                // The layout was already laid out around whatever existed at
                // GENERATION time -- see ExistingWorlds. This is the same
                // question asked again at SPAWN time, and it is not redundant,
                // because the two moments are not the same moment.
                //
                // Mods that place planets do it from their own session
                // components, and session component order is the world's mod
                // list order, not something either mod controls. Real Solar
                // Systems instantiates its bodies as it builds its system;
                // Real Gas Giants answers its API only once its handshake has
                // completed, which takes a tick or two. Either can land after
                // our generation pass and before our spawn pass.
                //
                // Checking here removes the race entirely: whatever exists at
                // the instant before we create a voxel body is seen, whoever
                // put it there and whenever they did.
                string blockedBy;
                if (ExistingWorlds.BlockedAt(spec.GetCenter(), spec.Size * 0.5,
                                             _config, _gasGiants, out blockedBy))
                {
                    // NOT Log.Error, and the distinction matters more than it
                    // looks. This is the guard doing its job: something else
                    // is already there, so we decline the spot and try again
                    // next pass. Nothing has gone wrong and nothing needs
                    // fixing.
                    //
                    // It was logged as ERROR until a server owner read his log,
                    // found a red line with this mod's name on it, and posted
                    // that the mod should not be used on servers. A word that
                    // means "fault" spent on a condition that is not one costs
                    // more than it saves.
                    bool scanUnavailable = blockedBy != null &&
                        (blockedBy.StartsWith("the planet clearance scan failed", StringComparison.Ordinal) ||
                         blockedBy.StartsWith("the gas giant clearance query failed", StringComparison.Ordinal));
                    if (!scanUnavailable || _clearanceScanHolds.Add(spec.Name ?? string.Empty))
                    {
                        Log.Info("Holding '" + spec.Name + "' back this pass: " + blockedBy +
                                 ". The body is retried on a later pass.");
                    }
                    continue;
                }

                _clearanceScanHolds.Remove(spec.Name ?? string.Empty);

                if (!PlanetSpawningWired)
                {
                    // Test mode: pretend, so the rest of the pipeline runs.
                    if (MarkersWithoutPlanets && !spec.Spawned)
                    {
                        spec.Spawned = true;
                        created++;
                    }
                    continue;
                }

                if (TrySpawn(spec))
                {
                    spec.Spawned = true;
                    existing.Add(spec.GetCenter());
                    created++;

                    // Stop once the caller's budget is used. Everything still
                    // missing is picked up on the next call -- SpawnMissing is
                    // idempotent by design, so partial passes are safe.
                    if (budget > 0 && created >= budget) break;
                }
            }

            if (created > 0)
                Log.Info((PlanetSpawningWired ? "Created " : "Marked ") + created + " body/bodies");

            return created;
        }

        /// <summary>
        /// Set true once TrySpawn below actually creates planets.
        /// </summary>
        public const bool PlanetSpawningWired = true;

        /// <summary>
        /// TEST MODE. When spawning is unwired, still mark bodies as present
        /// so GPS markers are created at the layout coordinates. Now that
        /// spawning works this should stay false -- markers must only ever
        /// advertise bodies that actually exist.
        /// </summary>
        public const bool MarkersWithoutPlanets = false;

        private bool TrySpawn(PlanetSpec spec)
        {
            try
            {
                // The position argument is the MIN CORNER, not the centre.
                // Verified in Sandbox.Game.dll: IMyVoxelMaps.SpawnPlanet builds
                // a storage name and then calls
                //   MyWorldGenerator.AddPlanet(storageName, planetName,
                //       definitionName, positionMinCorner, seed, size, ...)
                // passing this argument straight into positionMinCorner.
                //
                // The offset is half the OCTREE STORAGE cube, not half the
                // diameter: storage rounds up to a power of two, so an 85km
                // planet gets a 131,072m volume and sits 22.8km per axis
                // outside the corner requested. PlanetGeometry models this.
                // Everything else in this mod treats PlanetSpec.Position as a
                // centre, so the conversion happens here and nowhere else.
                Vector3D minCorner = spec.GetSpawnMinCorner();

                Log.Info("Spawning '" + spec.Name + "' generator=" + spec.Generator +
                         " size=" + spec.Size.ToString("0") + "m seed=" + spec.PlanetSeed);

                // Verified against Sandbox.Game.dll metadata:
                //   Sandbox.Game.Entities.MyVoxelMaps
                //     .VRage.Game.ModAPI.IMyVoxelMaps.SpawnPlanet(
                //         string planetName, float size, int seed, Vector3D pos)
                //     -> returns IMyVoxelBase
                //
                // Note the argument order: position is LAST, and size is the
                // second argument, not the third. Getting this wrong compiles
                // fine when the types happen to line up and then spawns
                // planets in the wrong places.
                //
                // MyWorldGenerator.CreatePlanet / AddPlanet are the real
                // internal implementations but live in Sandbox.Game.World,
                // which is NOT whitelisted -- they would pass a decompiler
                // check and be rejected by the game's IL checker at load.
                IMyVoxelBase created = MyAPIGateway.Session.VoxelMaps.SpawnPlanet(
                    spec.Generator,
                    spec.Size,
                    spec.PlanetSeed,
                    minCorner);

                if (created == null)
                {
                    Log.Error("SpawnPlanet returned null for '" + spec.Name +
                              "'. Is generator subtype '" + spec.Generator +
                              "' present in this world's mod set?");
                    return false;
                }

                spec.EntityId = created.EntityId;

                // NAME THE ENTITY, NOT JUST THE GPS MARKER.
                //
                // Reported by a subscriber, who found it, fixed it in his own game
                // and sent the exact line. Until now the generated name was only
                // ever applied to the GPS marker, so everywhere the game asks the
                // ENTITY for its name you got the default instead.
                //
                // That default is built in MyPlanet's own init:
                //     if (Name == null) Name = StorageName + "-" + EntityId;
                // which is why it reads as "EarthLike-1234567890" -- the generator
                // subtype and an entity id. It is assigned only when Name is empty,
                // so setting it here, after SpawnPlanet has returned and init has
                // run, replaces it cleanly.
                //
                // Safe against duplicates: MyEntities.SetEntityName re-registers the
                // entity in m_entityNameDictionary with TryAdd and discards the
                // result, so two bodies sharing a name cannot throw.
                if (!string.IsNullOrWhiteSpace(spec.Name))
                    created.Name = spec.Name;

                // Record where it actually landed rather than trusting the
                // arithmetic. Every later check -- idempotency, GPS placement,
                // /procsys nearest -- uses this measured value.
                try
                {
                    Vector3D actual = created.PositionComp.GetPosition();
                    spec.CenterActual = new SerializableVector3D(actual);

                    // Drift is now a REGRESSION CHECK, not an expectation.
                    // PlanetGeometry should land the centre on the requested
                    // point; anything past the same-body tolerance means the
                    // storage-size model is wrong for this generator, most
                    // likely a HillParams.Max missing from its table.
                    double drift = Vector3D.Distance(actual, spec.Position.ToVector3D());
                    if (drift > SamePlanetToleranceMetres)
                        Log.Info("PLACEMENT: '" + spec.Name + "' (" + spec.Generator + ") landed " +
                                 (drift / 1000.0).ToString("0.0") + "km off target. " +
                                 "Check PlanetGeometry.HillMax for this subtype. " +
                                 "Using measured centre.");
                    else
                        Log.Debug("'" + spec.Name + "' placed within " +
                                  (drift / 1000.0).ToString("0.00") + "km of target");
                }
                catch (Exception ex)
                {
                    Log.Error("Could not read back centre for '" + spec.Name + "'", ex);
                }

                MyPlanet planet = created as MyPlanet;
                if (planet == null)
                {
                    // Spawned something, but not a planet. Worth knowing.
                    Log.Error("SpawnPlanet returned a non-planet voxel base for '" +
                              spec.Name + "'");
                }

                return true;
            }
            catch (Exception ex)
            {
                // One planet failing must not abort the rest of the system.
                Log.Error("Exception spawning '" + spec.Name + "'", ex);
                return false;
            }
        }

        /// <summary>
        /// True if this id resolves to a live planet entity. Exact test, no
        /// distance tolerance.
        /// </summary>
        private bool PlanetEntityExists(long entityId)
        {
            try
            {
                IMyEntity entity;
                if (!MyAPIGateway.Entities.TryGetEntityById(entityId, out entity)) return false;
                if (entity == null) return false;

                // TryGetEntityById tests Closed and NOT MarkedForClose, and the
                // engine only deregisters an id in Delete(), which happens a
                // tick later. So between Close() and that pass a destroyed
                // planet still resolves here -- and this is guard 1, checked
                // before anything else, so it would short-circuit the whole
                // decision. Reseed destroys bodies and calls SpawnMissing in the
                // same tick, which is exactly that window.
                if (entity.Closed || entity.MarkedForClose) return false;

                return entity is MyPlanet;
            }
            catch (Exception ex)
            {
                Log.Error("Entity lookup failed for " + entityId, ex);
                return false;
            }
        }

        /// <summary>
        /// Spawn any belt or ring asteroids not already present.
        ///
        /// Idempotency works exactly as it does for planets, and for the same
        /// reason: the persisted flag can lie if the game died mid-spawn. Each
        /// rock records its EntityId, and a reload skips anything whose id
        /// still resolves to a live voxel entity.
        ///
        /// Rocks are spawned in batches across ticks. Creating 90 voxel maps in
        /// one frame stalls the server visibly, and on a busy world that reads
        /// as a freeze rather than world generation.
        /// </summary>
        public int SpawnBeltBatch(SystemLayout layout, ValidatedConfig cfg, int budget)
        {
            if (layout == null || layout.Belts == null || budget <= 0) return 0;
            if (!MyAPIGateway.Multiplayer.IsServer) return 0;

            int made = 0;
            foreach (var belt in layout.Belts)
            {
                if (belt == null || belt.Spawned) continue;

                if (belt.EntityIds == null) belt.EntityIds = new List<long>();

                while (belt.EntityIds.Count < belt.Count && made < budget)
                {
                    int index = belt.EntityIds.Count;
                    float radius;
                    Vector3D pos = SystemGenerator.BeltRockPosition(belt, index, out radius);

                    long id = SpawnRock(belt, index, pos, radius);
                    belt.EntityIds.Add(id);      // 0 records a failure so we do not retry forever
                    made++;
                }

                if (belt.EntityIds.Count >= belt.Count)
                {
                    belt.Spawned = true;
                    int ok = 0;
                    foreach (long id in belt.EntityIds) if (id != 0) ok++;
                    Log.Info("Belt '" + belt.Name + "' complete: " + ok + "/" + belt.Count +
                             " asteroids");
                }
                if (made >= budget) break;
            }
            return made;
        }

        /// <summary>
        /// Captured asteroids: the irregular moons and the binary pairs.
        ///
        /// Batched like the belts, and for the same reason -- these are voxel
        /// maps, and creating several in one frame is a visible stall. Unlike a
        /// belt rock they are individually large, so the budget is small.
        ///
        /// A SPEC WITH AN ENTITY ID IS NEVER RESPAWNED. That id is what stops a
        /// reload from putting a second copy of every rock on top of the first,
        /// and it is why a failed spawn records 0 rather than being retried
        /// forever: a rock that could not be created once will not be created
        /// on the two hundredth attempt either, and the log already says why.
        /// </summary>
        public int SpawnAsteroidBatch(SystemLayout layout, ValidatedConfig cfg, int budget)
        {
            if (layout == null || layout.Asteroids == null || budget <= 0) return 0;
            if (!MyAPIGateway.Multiplayer.IsServer) return 0;

            int made = 0;

            for (int i = 0; i < layout.Asteroids.Count && made < budget; i++)
            {
                AsteroidSpec a = layout.Asteroids[i];
                if (a == null || a.Spawned) continue;

                long id = SpawnAsteroid(a);
                a.EntityId = id;
                a.Spawned = true;      // 0 records a failure so we do not retry forever
                made++;

                if (id != 0)
                    Log.Info("Asteroid '" + a.Name + "' spawned: " +
                             (a.Radius * 2f / 1000f).ToString("0.0") + " km across" +
                             (a.IsMoon ? ", captured moon" :
                              a.OrbitsAsteroid ? ", binary companion" : ", binary primary"));
            }

            return made;
        }

        private long SpawnAsteroid(AsteroidSpec spec)
        {
            try
            {
                // CreateProceduralVoxelMap takes the CENTRE, unlike SpawnPlanet
                // which takes a min corner. Same call the belts use; the only
                // difference here is the scale, and there is no clamp on it --
                // the octree is created lazily over the shape provider, so a
                // 19 km rock costs a seed and two leaves until somebody mines
                // it. See AsteroidSpec for the trace.
                var matrix = MatrixD.CreateWorld(spec.GetCenter(), Vector3D.Forward, Vector3D.Up);

                IMyVoxelMap rock = MyAPIGateway.Session.VoxelMaps.CreateProceduralVoxelMap(
                    spec.Seed, spec.Radius, matrix, spec.DepositSeed);

                if (rock == null)
                {
                    Log.Error("CreateProceduralVoxelMap returned null for asteroid '" +
                              spec.Name + "' at " + (spec.Radius * 2f / 1000f).ToString("0.0") +
                              " km across", null);
                    return 0;
                }

                // SAME FIX AS THE PLANET PATH, ONE FUNCTION UP -- NOT PART OF THE
                // SUBSCRIBER'S REPORT, which was about planets and the respawn menu.
                // It is here because the cause is identical: the generated name was
                // only ever reaching the GPS marker, so anything asking the ENTITY
                // got a default. Revert this block alone if named rocks are not
                // wanted; the planet fix above does not depend on it.
                if (!string.IsNullOrWhiteSpace(spec.Name))
                    rock.Name = spec.Name;

                return rock.EntityId;
            }
            catch (Exception ex)
            {
                Log.Error("Exception spawning asteroid '" + spec.Name + "'", ex);
                return 0;
            }
        }

        private long SpawnRock(BeltSpec belt, int index, Vector3D pos, float radius)
        {
            try
            {
                // CreateProceduralVoxelMap takes the CENTRE, unlike SpawnPlanet
                // which takes a min corner. Verified against Sandbox.Game.dll.
                //
                // depositSeed is separate from the shape seed, so ore layout is
                // derivable independently and stays stable if rock shapes are
                // ever retuned.
                var matrix = MatrixD.CreateWorld(pos, Vector3D.Forward, Vector3D.Up);
                IMyVoxelMap rock = MyAPIGateway.Session.VoxelMaps.CreateProceduralVoxelMap(
                    belt.Seed + index,
                    radius,
                    matrix,
                    belt.Seed + index * 7919);

                if (rock == null)
                {
                    Log.Error("CreateProceduralVoxelMap returned null for " + belt.Name +
                              " rock " + index);
                    return 0;
                }
                return rock.EntityId;
            }
            catch (Exception ex)
            {
                Log.Error("Exception spawning " + belt.Name + " rock " + index, ex);
                return 0;
            }
        }

        private List<Vector3D> GetExistingPlanetCentres()
        {
            var centres = new List<Vector3D>();

            try
            {
                var entities = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(entities, e => e is MyPlanet);

                foreach (var entity in entities)
                {
                    var planet = entity as MyPlanet;
                    if (planet == null) continue;

                    // A body destroyed earlier in THIS tick -- which is exactly
                    // what reseed does immediately before calling us -- is still
                    // enumerable until the engine collects it. Counting it as
                    // "already exists" would flag a new planet as spawned
                    // without ever creating it.
                    if (planet.Closed || planet.MarkedForClose) continue;

                    centres.Add(planet.PositionComp.GetPosition());
                }

                Log.Debug("Found " + centres.Count + " existing planet(s)");
            }
            catch (Exception ex)
            {
                Log.Error("Failed to enumerate existing planets", ex);
            }

            return centres;
        }

        private static bool IsPlanetNear(List<Vector3D> centres, Vector3D target)
        {
            foreach (var c in centres)
            {
                if (Vector3D.DistanceSquared(c, target) <=
                    SamePlanetToleranceMetres * SamePlanetToleranceMetres)
                    return true;
            }
            return false;
        }
    }
}
