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
    /// PLANETS THAT WERE ALREADY HERE.
    ///
    /// THE SITUATION THIS EXISTS FOR
    ///
    /// Subscribers install this mod on top of worlds that already have planets
    /// in them -- most often hand-placed setups like Real Solar Systems, but
    /// also anything built with the world editor. The generator did not know
    /// they were there. It generated a system around the origin from the seed
    /// alone and the spawner placed bodies at those coordinates, with no test
    /// against what the world already contained.
    ///
    /// It usually looked fine, because a hand-placed system and a generated one
    /// rarely happen to want the same cubic kilometre. "Usually fine" is not a
    /// property you can ship: the failure, when it lands, is a hundred-kilometre
    /// voxel body materialising inside somebody's existing planet, and voxels
    /// do not politely merge.
    ///
    /// WHAT THIS DOES, AND WHAT IT DELIBERATELY DOES NOT
    ///
    /// It does two separable things, and the split matters:
    ///
    ///   BEFORE ANYTHING IS SPAWNED, foreign planets are found and our layout
    ///   is moved out of their way. Bodies are rotated around their own orbit,
    ///   which keeps the orbit radius -- and therefore the strictly-increasing
    ///   orbit ordering the whole generator is built on -- exactly as generated.
    ///   Only the phase changes. A body that cannot be cleared at any phase is
    ///   dropped rather than fudged.
    ///
    ///   AFTER THINGS ARE SPAWNED, it only ever reports. If someone adds Real
    ///   Solar System to a world where our planets already exist, moving a
    ///   spawned planet would teleport terrain out from under whatever is built
    ///   on it. Nothing is moved; /procsys doctor says what overlaps and leaves
    ///   the decision to a human.
    ///
    /// SEED STABILITY
    ///
    /// With no foreign planets present -- the overwhelmingly common case, and
    /// every existing save -- Resolve returns immediately and touches nothing.
    /// The published seeds must keep producing byte-identical layouts, and
    /// regress/Foreign.cs asserts exactly that.
    ///
    /// WHY THE LIST IS PERSISTED
    ///
    /// The decision is made ONCE, at first generation, and written into the
    /// layout. Re-deciding on every load would let a layout drift as mods come
    /// and go, and a body that had been moved to clear something no longer
    /// present would have no way back to where the seed says it belongs.
    /// </summary>
    public static class ExistingWorlds
    {
        /// <summary>
        /// How close two centres must be before a live planet is taken to BE
        /// one of our layout entries rather than a foreign body.
        ///
        /// Generous on purpose. The alternative -- matching on EntityId alone --
        /// fails for the one case that matters most: a layout restored from a
        /// save whose planets the engine re-created with different ids. Getting
        /// this wrong in that direction would classify our own planets as
        /// foreign and move the system off them.
        /// </summary>
        public const double SameBodyToleranceMetres = 1000.0;

        /// <summary>
        /// Phase steps tried when moving a body out of the way. Five degrees:
        /// fine enough to find a gap in a crowded system, coarse enough that
        /// the search is bounded and the result is easy to reason about.
        /// </summary>
        private const int PhaseSteps = 72;

        // ------------------------------------------------------------------
        //  Detection
        // ------------------------------------------------------------------

        /// <summary>
        /// Every planet in the world that is not one of ours.
        ///
        /// Returns an empty list on any failure rather than throwing. Callers
        /// that need to distinguish that from a genuinely empty world use
        /// TryScan.
        /// </summary>
        public static List<ForeignBodySpec> Scan(SystemLayout ours)
        {
            return Scan(ours, null);
        }

        /// <summary>
        /// As above, and asks Real Gas Giants whether each body is one of its
        /// own. The label is worth carrying because a gas giant is not a place
        /// anyone lands: reporting one as an ordinary planet in /procsys doctor
        /// invites exactly the wrong conclusion about why a world was moved.
        /// </summary>
        public static List<ForeignBodySpec> Scan(SystemLayout ours, RealGasGiantsApi gasGiants)
        {
            return Scan(ours, gasGiants, true);
        }

        /// <summary>
        /// As above, with the log line optional.
        ///
        /// WHY THAT SWITCH EXISTS. This was written to be called once, at
        /// generation, where a line naming every foreign world is exactly what
        /// somebody reading a support log wants. The LCD map then started
        /// calling it on a timer so a screen can draw bodies that appeared after
        /// generation -- and a once-per-generation log line called every few
        /// seconds, forever, is how a log file becomes useless. The scan is the
        /// same; only the announcement is not.
        /// </summary>
        public static List<ForeignBodySpec> Scan(SystemLayout ours, RealGasGiantsApi gasGiants,
                                                 bool announce)
        {
            var found = new List<ForeignBodySpec>();
            TryScan(ours, gasGiants, announce, out found);
            return found;
        }

        /// <summary>
        /// As Scan, but distinguishes an empty world from a failed entity
        /// enumeration. Generation can still build its deterministic layout
        /// after a failed scan; PlanetSpawner will hold each body until its
        /// spawn-time clearance scan succeeds.
        /// </summary>
        public static bool TryScan(SystemLayout ours, RealGasGiantsApi gasGiants,
                                   bool announce, out List<ForeignBodySpec> found)
        {
            found = new List<ForeignBodySpec>();

            try
            {
                var entities = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(entities, e => e is MyPlanet);

                foreach (var entity in entities)
                {
                    var planet = entity as MyPlanet;
                    if (planet == null) continue;

                    // Closed or closing bodies are still enumerable for the rest
                    // of the tick. Reseed destroys the system and regenerates in
                    // the same tick, so counting those would have every one of
                    // our own planets come back as foreign.
                    if (planet.Closed || planet.MarkedForClose) continue;

                    Vector3D centre = planet.PositionComp.GetPosition();
                    if (IsOurs(ours, planet.EntityId, centre)) continue;

                    var spec = new ForeignBodySpec();
                    spec.Name = SafeName(planet);
                    spec.Generator = SafeGenerator(planet);
                    spec.Position = new SerializableVector3D(centre);
                    spec.Radius = RadiusOf(planet);
                    spec.EntityId = planet.EntityId;

                    if (gasGiants != null)
                    {
                        float ggRadius;
                        if (gasGiants.TryGetGasGiant(planet, out ggRadius))
                        {
                            spec.IsGasGiant = true;
                            // Its own radius is authoritative over MaximumRadius,
                            // which describes a voxel shell the gas giant may not
                            // use the way an ordinary planet does.
                            if (ggRadius > 0f) spec.Radius = ggRadius;
                        }
                    }
                    found.Add(spec);
                }

                if (announce && found.Count > 0)
                    Log.Info("Found " + found.Count + " planet(s) that were here before this " +
                             "system: " + Describe(found));
                return true;
            }
            catch (Exception ex)
            {
                if (announce)
                    Log.Error("Could not enumerate pre-existing planets. The layout will be " +
                              "generated, but each body will wait for a successful spawn-time " +
                              "clearance scan.", ex);
                found = new List<ForeignBodySpec>();
                return false;
            }
        }

        private static bool IsOurs(SystemLayout ours, long entityId, Vector3D centre)
        {
            if (ours == null || ours.Planets == null) return false;

            for (int i = 0; i < ours.Planets.Count; i++)
            {
                PlanetSpec p = ours.Planets[i];
                if (p == null) continue;

                if (p.EntityId != 0 && p.EntityId == entityId) return true;

                if (p.Spawned &&
                    Vector3D.DistanceSquared(p.Position.ToVector3D(), centre) <=
                        SameBodyToleranceMetres * SameBodyToleranceMetres)
                    return true;
            }
            return false;
        }

        private static double RadiusOf(MyPlanet planet)
        {
            // MaximumRadius folds in HillParams.Max, so it is the radius the
            // terrain can actually reach rather than the sea-level mean.
            // Clearance has to be measured against the mountains.
            try
            {
                return planet.MaximumRadius;
            }
            catch (Exception)
            {
                return 0.0;
            }
        }

        private static string SafeName(MyPlanet planet)
        {
            try
            {
                string n = planet.StorageName;
                if (!string.IsNullOrEmpty(n)) return n;
            }
            catch (Exception) { }
            return "planet " + planet.EntityId;
        }

        private static string SafeGenerator(MyPlanet planet)
        {
            try
            {
                if (planet.Generator != null && planet.Generator.Id.SubtypeName != null)
                    return planet.Generator.Id.SubtypeName;
            }
            catch (Exception) { }
            return "";
        }

        // ------------------------------------------------------------------
        //  Avoidance, before anything is spawned
        // ------------------------------------------------------------------

        /// <summary>
        /// Move our unspawned bodies clear of the foreign ones.
        ///
        /// Returns the number of bodies moved. Anything that could not be
        /// cleared at any phase is REMOVED from the layout, with its moons,
        /// and logged -- a system with one fewer planet is a working system,
        /// and a planet inside somebody else's planet is not.
        /// </summary>
        public static int Resolve(SystemLayout layout, ValidatedConfig cfg,
                                  out int dropped)
        {
            dropped = 0;
            if (layout == null || layout.Planets == null) return 0;
            if (layout.ForeignBodies == null || layout.ForeignBodies.Count == 0)
                return 0;                       // the ordinary case: change nothing

            double gap = cfg != null ? cfg.MinSurfaceGap : 30000.0;
            Vector3D centre = layout.Centre.ToVector3D();

            int moved = 0;
            var doomed = new List<int>();

            for (int i = 0; i < layout.Planets.Count; i++)
            {
                PlanetSpec p = layout.Planets[i];
                if (p == null || p.Spawned) continue;
                if (p.IsMoon) continue;         // moons ride with their parent

                if (!Conflicts(layout, p, centre, gap, i)) continue;

                double angle;
                if (TryFindClearPhase(layout, i, centre, gap, out angle))
                {
                    RotateAbout(layout, i, centre, angle);
                    moved++;
                    Log.Info("Moved " + p.Name + " " + Degrees(angle) +
                             " around its orbit to clear a planet that was already here. " +
                             "Its orbit radius is unchanged.");
                }
                else
                {
                    doomed.Add(i);
                }
            }

            // Removed last, and by descending index, so the ParentRef indices
            // of everything still in the list stay valid while we work.
            doomed.Sort();
            for (int k = doomed.Count - 1; k >= 0; k--)
            {
                PlanetSpec p = layout.Planets[doomed[k]];
                // Info, not Error, for the same reason as the overlap guard in
                // PlanetSpawner: a body that yields to a planet somebody else
                // put there first is the design working, not a fault. Server
                // owners read their logs.
                Log.Info("Dropped " + p.Name + ": every position on its orbit overlaps a " +
                         "planet that was already in this world, so it yields rather than " +
                         "spawning on top of one. Expected on a world that already had " +
                         "planets in it.");
                dropped += RemoveWithMoons(layout, doomed[k]);
            }

            if (moved > 0 || dropped > 0)
                Log.Info("Pre-existing planets: " + moved + " of our bodies moved, " +
                         dropped + " dropped.");

            return moved;
        }

        /// <summary>
        /// Does this body, or any of its moons, come within the clearance of a
        /// foreign body? Our own bodies are checked too, so a phase chosen to
        /// dodge a foreign planet cannot land on one of ours.
        /// </summary>
        private static bool Conflicts(SystemLayout layout, PlanetSpec p,
                                      Vector3D centre, double gap, int selfIndex)
        {
            if (Overlaps(layout, p.Position.ToVector3D(), p.Size * 0.5, gap)) return true;

            for (int j = 0; j < layout.Planets.Count; j++)
            {
                PlanetSpec m = layout.Planets[j];
                if (m == null || !m.IsMoon || m.ParentIndex != selfIndex) continue;
                if (Overlaps(layout, m.Position.ToVector3D(), m.Size * 0.5, gap)) return true;
            }
            return false;
        }

        private static bool Overlaps(SystemLayout layout, Vector3D pos, double radius,
                                     double gap)
        {
            for (int f = 0; f < layout.ForeignBodies.Count; f++)
            {
                ForeignBodySpec fb = layout.ForeignBodies[f];
                if (fb == null) continue;
                double need = radius + fb.Radius + gap;
                if (Vector3D.DistanceSquared(pos, fb.Position.ToVector3D()) < need * need) return true;
            }
            return false;
        }

        /// <summary>
        /// Walk the orbit in five-degree steps, alternating either way from the
        /// generated position, and take the first phase that clears everything.
        ///
        /// Alternating rather than sweeping one way is deliberate: it keeps the
        /// body as near as possible to where the seed put it, so a system with
        /// one foreign planet in it still looks like the system that seed
        /// describes.
        /// </summary>
        private static bool TryFindClearPhase(SystemLayout layout, int index,
                                              Vector3D centre, double gap,
                                              out double angle)
        {
            angle = 0.0;
            PlanetSpec p = layout.Planets[index];

            Vector3D arm = p.Position.ToVector3D() - centre;
            if (arm.LengthSquared() < 1.0) return false;   // at the centre: nothing to rotate

            for (int step = 1; step <= PhaseSteps / 2; step++)
            {
                double sweep = MathHelper.TwoPi * step / PhaseSteps;

                for (int sign = 1; sign >= -1; sign -= 2)
                {
                    double candidate = sweep * sign;
                    if (ClearAt(layout, index, centre, gap, candidate))
                    {
                        angle = candidate;
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool ClearAt(SystemLayout layout, int index, Vector3D centre,
                                    double gap, double angle)
        {
            PlanetSpec p = layout.Planets[index];
            Vector3D moved = RotateY(p.Position.ToVector3D(), centre, angle);
            if (Overlaps(layout, moved, p.Size * 0.5, gap)) return false;
            if (HitsOurs(layout, index, moved, p.Size * 0.5, gap)) return false;

            for (int j = 0; j < layout.Planets.Count; j++)
            {
                PlanetSpec m = layout.Planets[j];
                if (m == null || !m.IsMoon || m.ParentIndex != index) continue;

                Vector3D mm = RotateY(m.Position.ToVector3D(), centre, angle);
                if (Overlaps(layout, mm, m.Size * 0.5, gap)) return false;
                if (HitsOurs(layout, j, mm, m.Size * 0.5, gap)) return false;
            }
            return true;
        }

        /// <summary>
        /// Would this position collide with one of OUR bodies? Skips the body
        /// itself and anything that moves with it, since those are being
        /// rotated by the same amount and keep their relative geometry exactly.
        /// </summary>
        private static bool HitsOurs(SystemLayout layout, int selfIndex, Vector3D pos,
                                     double radius, double gap)
        {
            for (int j = 0; j < layout.Planets.Count; j++)
            {
                if (j == selfIndex) continue;
                PlanetSpec o = layout.Planets[j];
                if (o == null) continue;

                // Moving with us: the parent and its moons rotate together.
                if (o.IsMoon && o.ParentIndex == selfIndex) continue;
                PlanetSpec self = layout.Planets[selfIndex];
                if (self != null && self.IsMoon && j == self.ParentIndex) continue;

                double need = radius + o.Size * 0.5 + gap;
                if (Vector3D.DistanceSquared(pos, o.Position.ToVector3D()) < need * need) return true;
            }
            return false;
        }

        /// <summary>
        /// Rotate a point about the vertical axis through the system centre.
        ///
        /// Written out rather than built on MatrixD.CreateFromAxisAngle for two
        /// reasons. It is the only rotation this file needs -- the generator
        /// lays orbits in the XZ plane with Y as the system's up -- and a matrix
        /// helper would have to be modelled in the offline stubs, where a
        /// row-versus-column convention mistake would make every offline test
        /// agree with a rotation the game does not perform. Four lines of
        /// trigonometry are the same in both places.
        ///
        /// Rotation about an axis through the centre is an isometry, so the
        /// body's distance from the centre -- its orbit radius, the invariant
        /// the whole generator is ordered by -- is preserved exactly.
        /// </summary>
        private static Vector3D RotateY(Vector3D point, Vector3D centre, double angle)
        {
            Vector3D v = point - centre;
            double c = Math.Cos(angle);
            double s = Math.Sin(angle);
            return new Vector3D(
                centre.X + v.X * c + v.Z * s,
                centre.Y + v.Y,
                centre.Z - v.X * s + v.Z * c);
        }

        /// <summary>
        /// Rotate a body and its moons about the system centre.
        ///
        /// Rotation is linear, so applying the SAME rotation to a parent and
        /// its moons leaves every parent-moon separation exactly as generated.
        /// Moving the parent alone would stretch its moons across the system.
        /// </summary>
        private static void RotateAbout(SystemLayout layout, int index, Vector3D centre,
                                        double angle)
        {
            layout.Planets[index].Position = new SerializableVector3D(
                RotateY(layout.Planets[index].Position.ToVector3D(), centre, angle));

            for (int j = 0; j < layout.Planets.Count; j++)
            {
                PlanetSpec m = layout.Planets[j];
                if (m == null || !m.IsMoon || m.ParentIndex != index) continue;
                m.Position = new SerializableVector3D(
                    RotateY(m.Position.ToVector3D(), centre, angle));
            }

            // Rings and captured rocks are part of the planet's system too.
            // Resolve runs before spawning, so moving only the PlanetSpecs
            // would detach these dependents from the body they orbit.
            if (layout.Belts != null)
            {
                foreach (BeltSpec belt in layout.Belts)
                {
                    if (belt == null || !belt.IsRing || belt.ParentIndex != index) continue;
                    belt.Centre = new SerializableVector3D(
                        RotateY(belt.Centre.ToVector3D(), centre, angle));
                }
            }

            if (layout.Asteroids != null)
            {
                var attached = new HashSet<int>();
                bool changed;
                do
                {
                    changed = false;
                    for (int i = 0; i < layout.Asteroids.Count; i++)
                    {
                        AsteroidSpec a = layout.Asteroids[i];
                        if (a == null || attached.Contains(i)) continue;
                        if (a.ParentPlanetIndex == index ||
                            (a.OrbitsAsteroid && attached.Contains(a.ParentAsteroidIndex)))
                        {
                            attached.Add(i);
                            changed = true;
                        }
                    }
                } while (changed);

                foreach (int asteroidIndex in attached)
                {
                    AsteroidSpec a = layout.Asteroids[asteroidIndex];
                    a.Position = new SerializableVector3D(
                        RotateY(a.Position.ToVector3D(), centre, angle));
                }
            }
        }

        /// <summary>Remove a planet and its moons. Returns how many went.</summary>
        private static int RemoveWithMoons(SystemLayout layout, int index)
        {
            var killedPlanets = new HashSet<int>();
            killedPlanets.Add(index);
            bool changed;
            do
            {
                changed = false;
                for (int j = 0; j < layout.Planets.Count; j++)
                {
                    PlanetSpec p = layout.Planets[j];
                    if (p != null && p.IsMoon && killedPlanets.Contains(p.ParentIndex) &&
                        killedPlanets.Add(j)) changed = true;
                }
            } while (changed);

            // A captured rock belongs to its planet; a binary companion
            // belongs to its asteroid. Remove the full dependent chain before
            // changing either index space.
            var killedAsteroids = new HashSet<int>();
            if (layout.Asteroids != null)
            {
                do
                {
                    changed = false;
                    for (int i = 0; i < layout.Asteroids.Count; i++)
                    {
                        AsteroidSpec a = layout.Asteroids[i];
                        if (a == null || killedAsteroids.Contains(i)) continue;
                        if ((a.IsMoon && killedPlanets.Contains(a.ParentPlanetIndex)) ||
                            (a.OrbitsAsteroid && killedAsteroids.Contains(a.ParentAsteroidIndex)))
                        {
                            killedAsteroids.Add(i);
                            changed = true;
                        }
                    }
                } while (changed);
            }

            // Rings are tied to a planet by layout-wide index. Drop rings on
            // removed bodies and shift every surviving ring past each hole.
            if (layout.Belts != null)
            {
                for (int i = layout.Belts.Count - 1; i >= 0; i--)
                {
                    BeltSpec b = layout.Belts[i];
                    if (b == null || !b.IsRing) continue;
                    int parent = b.ParentIndex;
                    if (killedPlanets.Contains(parent))
                    {
                        layout.Belts.RemoveAt(i);
                        continue;
                    }
                    b.SetParentIndex(parent - CountBefore(killedPlanets, parent));
                }
            }

            if (layout.Asteroids != null)
            {
                for (int i = layout.Asteroids.Count - 1; i >= 0; i--)
                {
                    if (killedAsteroids.Contains(i)) layout.Asteroids.RemoveAt(i);
                }
                foreach (AsteroidSpec a in layout.Asteroids)
                {
                    if (a == null) continue;
                    if (a.IsMoon)
                    {
                        int parent = a.ParentPlanetIndex;
                        a.SetParentPlanet(parent - CountBefore(killedPlanets, parent));
                    }
                    else if (a.OrbitsAsteroid)
                    {
                        int parent = a.ParentAsteroidIndex;
                        a.SetParentAsteroid(parent - CountBefore(killedAsteroids, parent));
                    }
                }
            }

            int removed = killedPlanets.Count;
            for (int gone = layout.Planets.Count - 1; gone >= 0; gone--)
            {
                if (killedPlanets.Contains(gone)) layout.Planets.RemoveAt(gone);
            }

            foreach (PlanetSpec p in layout.Planets)
            {
                if (p == null || !p.IsMoon) continue;
                int parent = p.ParentIndex;
                p.SetParentIndex(parent - CountBefore(killedPlanets, parent));
            }
            return removed;
        }

        private static int CountBefore(HashSet<int> removed, int index)
        {
            int count = 0;
            foreach (int candidate in removed)
                if (candidate < index) count++;
            return count;
        }

        // ------------------------------------------------------------------
        //  Clearance, asked again at the moment of spawning
        // ------------------------------------------------------------------

        /// <summary>
        /// Is this a place we must not create a planet?
        ///
        /// WHY THIS IS ASKED TWICE
        ///
        /// Resolve already laid the system out around whatever existed when it
        /// generated. This is the same question at a different MOMENT, and the
        /// moment is the point. Mods that place planets do it from their own
        /// session components, in the world's mod list order, which neither mod
        /// controls. Real Solar Systems instantiates bodies while it builds its
        /// system; Real Gas Giants only answers its API once its handshake has
        /// completed. Either can land between our generation pass and our spawn
        /// pass, and generation-time avoidance cannot see something that does
        /// not exist yet.
        ///
        /// Asked here, immediately before a voxel body is created, the answer
        /// covers whatever is there by then, whoever put it there.
        ///
        /// It fails CLOSED on an incomplete scan. A body is held and retried
        /// rather than spawned where an unseen planet may already be. A
        /// successful scan that finds no conflict still returns clear.
        /// </summary>
        public static bool BlockedAt(Vector3D centre, double radius,
                                     ValidatedConfig cfg, RealGasGiantsApi gasGiants,
                                     out string reason)
        {
            reason = null;
            double gap = cfg != null ? cfg.MinSurfaceGap : 30000.0;

            // ---- a live planet that is not one of ours ---------------------
            try
            {
                var entities = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(entities, e => e is MyPlanet);

                foreach (var entity in entities)
                {
                    var planet = entity as MyPlanet;
                    if (planet == null) continue;
                    if (planet.Closed || planet.MarkedForClose) continue;

                    Vector3D theirs = planet.PositionComp.GetPosition();
                    double theirRadius = RadiusOf(planet);

                    // Our own body, already there: that is the idempotency
                    // case and PlanetSpawner has already handled it. Anything
                    // within the same-body tolerance is not an obstacle.
                    double d = Vector3D.Distance(centre, theirs);
                    if (d <= SameBodyToleranceMetres) continue;

                    double need = radius + theirRadius + gap;
                    if (d < need)
                    {
                        reason = SafeName(planet) + " is " + Km(d) + " km away and needs " +
                                 Km(need) + " km";
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                reason = "the planet clearance scan failed (" + ex.GetType().Name +
                         "); this body will be retried";
                return true;
            }

            // ---- a gas giant's REACH, which a radius check cannot see -------
            //
            // Rings and atmosphere extend well past the voxel body, so a point
            // can clear every radius above and still be inside somebody's ring
            // system. Real Gas Giants answers both directly. Absent, these are
            // no-ops and the radius checks above stand on their own.
            if (gasGiants != null)
            {
                try
                {
                    if (gasGiants.IsInsideGasGiant(centre))
                    {
                        reason = "the point is inside a gas giant";
                        return true;
                    }
                    if (gasGiants.RingInfluenceAt(centre) > 0f)
                    {
                        reason = "the point is inside a gas giant's ring system";
                        return true;
                    }
                    if (gasGiants.IsInsideGasGiantAtmosphere(centre))
                    {
                        reason = "the point is inside a gas giant's atmosphere";
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    reason = "the gas giant clearance query failed (" + ex.GetType().Name +
                             "); this body will be retried";
                    return true;
                }
            }

            return false;
        }

        // ------------------------------------------------------------------
        //  Reporting, after anything is spawned
        // ------------------------------------------------------------------

        /// <summary>
        /// Overlaps between our SPAWNED bodies and planets in the world, for
        /// /procsys doctor. Reports only. Moving a spawned planet would take
        /// the ground out from under anything built on it.
        /// </summary>
        public static List<string> Report(SystemLayout layout, ValidatedConfig cfg)
        {
            var lines = new List<string>();
            if (layout == null || layout.Planets == null) return lines;

            List<ForeignBodySpec> foreign = Scan(layout);
            if (foreign.Count == 0) return lines;

            double gap = cfg != null ? cfg.MinSurfaceGap : 30000.0;
            lines.Add("PRE-EXISTING: " + foreign.Count + " planet(s) in this world are not ours");

            for (int f = 0; f < foreign.Count; f++)
            {
                ForeignBodySpec fb = foreign[f];
                lines.Add("  " + fb.Name +
                          (string.IsNullOrEmpty(fb.Generator) ? "" : " (" + fb.Generator + ")") +
                          "  radius " + Km(fb.Radius) + " km" +
                          (fb.IsGasGiant ? "  GAS GIANT" : ""));
            }

            int clashes = 0;
            for (int i = 0; i < layout.Planets.Count; i++)
            {
                PlanetSpec p = layout.Planets[i];
                if (p == null) continue;

                for (int f = 0; f < foreign.Count; f++)
                {
                    ForeignBodySpec fb = foreign[f];
                    double need = p.Size * 0.5 + fb.Radius + gap;
                    double d = Vector3D.Distance(p.Position.ToVector3D(), fb.Position.ToVector3D());
                    if (d >= need) continue;

                    clashes++;
                    lines.Add("  CLASH: " + p.Name + " is " + Km(d) + " km from " + fb.Name +
                              ", which needs " + Km(need) + " km" +
                              (p.Spawned ? " -- already spawned, NOT moved" : ""));
                }
            }

            if (clashes == 0)
                lines.Add("  no overlaps: every one of our bodies clears them");
            else
                lines.Add("  " + clashes + " overlap(s). Bodies already spawned are left alone " +
                          "on purpose; moving one would move the ground under anything built " +
                          "on it. /procsys reseed regenerates clear of them.");

            return lines;
        }

        private static string Describe(List<ForeignBodySpec> list)
        {
            var parts = new List<string>();
            for (int i = 0; i < list.Count && i < 6; i++) parts.Add(list[i].Name);
            if (list.Count > parts.Count) parts.Add("and " + (list.Count - parts.Count) + " more");
            return string.Join(", ", parts.ToArray());
        }

        private static string Km(double metres)
        {
            return (metres / 1000.0).ToString("0",
                System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string Degrees(double radians)
        {
            return (radians * 180.0 / Math.PI).ToString("0",
                System.Globalization.CultureInfo.InvariantCulture) + " degrees";
        }
    }
}
