using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// Everything this mod does WITH Real Stars, in one place.
    ///
    /// Kept separate from RealStarsApi on purpose: that class is a transport
    /// and knows nothing about systems, and this one is policy and knows
    /// nothing about delegates. If the official RealStarsApiClient.cs is
    /// dropped in to replace the reconstruction, only the handful of calls at
    /// the bottom of this file have to be repointed.
    ///
    /// SERVER ONLY. The star is world state; a client spawning its own would be
    /// a desync in the most literal sense. In practice clients never even reach
    /// the handshake -- config is server-side, so Load() is not called there --
    /// and they do not need to: every /procsys command executes on the server
    /// and replies over the net channel, so the sun queries run there too.
    ///
    /// TIMING is the thing this class exists to get right. A mod API handshake
    /// completes on some tick after both mods have loaded, and there is no
    /// event to wait on -- so BeforeStart is too early to spawn a star and
    /// LoadData is far too early. Instead the work is deferred into the update
    /// loop, retried on a cadence, and then STOPS: once the star exists and
    /// every planet has taken its day cycle, this costs one boolean per tick.
    /// A retry loop that never gives up is the same bug as a throwing update
    /// loop, just quieter.
    /// </summary>
    public class StarIntegration
    {
        /// <summary>
        /// Retries of the endpoint request before we conclude Real Stars is not
        /// here. At the caller's 60-tick cadence that is roughly 30 seconds,
        /// which is long enough for a heavily-modded world to finish loading
        /// and short enough that the log line arrives while someone is still
        /// looking at it.
        /// </summary>
        private const int MaxHandshakeAttempts = 30;

        /// <summary>Day cycles pushed per pass. There is no measured cost to
        /// doing all of them at once, but a bounded batch cannot become one.</summary>
        private const int CyclesPerPass = 8;

        private readonly RealStarsApi _api = new RealStarsApi();

        private ValidatedConfig _cfg;
        private bool _isServer;
        private bool _enabled;
        private bool _gaveUp;
        private bool _announcedReady;
        private int _attempts;

        public RealStarsApi Api { get { return _api; } }

        /// <summary>True once the handshake has completed.</summary>
        public bool Ready { get { return _enabled && _api.IsReady; } }

        /// <summary>True when we have stopped trying.</summary>
        public bool GaveUp { get { return _gaveUp; } }

        // ===================================================================
        //  Lifecycle
        // ===================================================================

        /// <summary>
        /// Registration only -- matches the rest of this mod's LoadData
        /// contract. No entity, definition or player access happens here.
        /// </summary>
        public void Load(ValidatedConfig cfg, bool isServer)
        {
            _cfg = cfg;
            _isServer = isServer;
            _enabled = cfg != null && cfg.RealStarsEnabled;

            if (!_enabled)
            {
                Log.Info("Real Stars integration disabled in config.");
                return;
            }

            _api.Load(cfg.RealStarsApiChannel);

            // A zero channel is a configured-off state, not a failure. Stop
            // here rather than spending thirty seconds of retries on a channel
            // we know does not exist.
            if (!_api.Configured)
            {
                _enabled = false;
                _gaveUp = true;
            }
        }

        public void Unload()
        {
            try { _api.Unload(); }
            catch (Exception ex) { Log.Error("Real Stars: unload failed", ex); }
            _enabled = false;
        }

        // ===================================================================
        //  Deferred work
        // ===================================================================

        /// <summary>
        /// Called on the caller's sync cadence. Returns true if the layout was
        /// modified and needs persisting.
        /// </summary>
        public bool Update(SystemLayout layout)
        {
            if (!_enabled || _gaveUp || layout == null) return false;

            if (!_api.IsReady)
            {
                _attempts++;
                _api.RequestEndpoints();

                if (_attempts >= MaxHandshakeAttempts)
                {
                    _gaveUp = true;
                    Log.Info("Real Stars: no response on channel after " + _attempts +
                             " attempts. Either the mod is not in this world, or " +
                             "RealStarsApiChannel is wrong. Continuing without a star; " +
                             "run /procsys star for details.");
                }
                return false;
            }

            if (!_announcedReady)
            {
                _announcedReady = true;
                Log.Info("Real Stars: " + _api.StatusText());
            }

            // Clients get the sun queries and nothing else.
            if (!_isServer) return false;

            bool dirty = false;
            if (EnsureStar(layout)) dirty = true;
            if (ApplyDayCycles(layout)) dirty = true;
            return dirty;
        }

        /// <summary>
        /// Spawn the system's star, or adopt one that already exists.
        ///
        /// Adoption first, always. SpawnStar returns void, so the only way to
        /// know which entity we created is to look for it afterwards -- which
        /// means a crash between spawning and saving leaves a real star in the
        /// world with Spawned still false. Looking before spawning turns that
        /// from "two stars, permanently" into "one star, flag repaired", which
        /// is the same reasoning PlanetSpawner uses for planets and the same
        /// failure it is protecting against.
        /// </summary>
        /// <summary>
        /// One star per system, not one per world.
        ///
        /// A three-system world used to get a single star at the first
        /// system's centre and two systems in the dark, tens of thousands of
        /// kilometres from the only light source. Real Stars keeps a LIST of
        /// suns -- SunManager's `List&lt;SunComponent&gt; sunComps`, keyed by
        /// planet storage name, summed into one brightness -- so this is a
        /// shape it supports rather than one it tolerates.
        ///
        /// ONE PER PASS, deliberately. Spawning a star is a voxel body and a
        /// config write in another mod; doing five in a tick is a stall on the
        /// frame a world loads. The sync loop comes back.
        /// </summary>
        private bool EnsureStar(SystemLayout layout)
        {
            if (layout == null) return false;
            layout.NormaliseStars();

            for (int i = 0; i < layout.Stars.Count; i++)
            {
                StarSpec s = layout.Stars[i];
                if (s == null || s.Spawned) continue;
                if (EnsureOneStar(layout, s)) return true;
            }
            return false;
        }

        private bool EnsureOneStar(SystemLayout layout, StarSpec star)
        {
            if (star == null || star.Spawned) return false;

            Vector3D wanted = star.Position.ToVector3D();

            long existing = FindStarNear(layout, wanted, StarSearchRadius());

            // A SECOND, MUCH WIDER LOOK, AND ONLY EVER TO AVOID A DUPLICATE.
            //
            // Sixty kilometres is the right window for "did a crash lose our
            // flag between spawning and saving", because a body does not move
            // after it is spawned. It is the wrong window for "is there already
            // a star here", because a star is a 19 km body wearing a corona
            // that can reach 900 km, and two stars 300 km apart are two stars
            // INSIDE each other -- which is what a player sees, and what was
            // reported.
            //
            // So before creating one, look out as far as the two coronas could
            // possibly reach. Anything carrying Real Stars' own subtype out
            // there and claimed by nothing is either a star from a reseed that
            // could not sweep it or one an admin placed; adopting it and
            // re-tuning it to this seed's class is strictly better than lighting
            // a second one inside it. The offset is logged, because a star
            // several hundred kilometres from where the layout wanted it is a
            // thing someone should be able to find out about.
            if (existing == 0)
            {
                double reach = star.Radius + StarMaxRadiusMetres;
                existing = FindStarNear(layout, wanted, reach);
                if (existing != 0)
                {
                    MyPlanet near = ResolvePlanet(existing);
                    double off = near != null
                        ? Vector3D.Distance(near.PositionComp.GetPosition(), wanted)
                        : 0.0;
                    Log.Info("Real Stars: a star already stands " +
                             (off / 1000.0).ToString("0") + "km from this system's star " +
                             "point, close enough that a new one would sit inside it. " +
                             "Adopting it instead of spawning a second.");
                }
            }

            if (existing != 0)
            {
                star.EntityId = existing;
                star.Spawned = true;
                RecordActualCentre(star);

                // Re-push our properties onto the adopted body.
                //
                // We get here when the star exists but our flag said it did
                // not -- a crash between spawning and saving. Real Stars keeps
                // its StarInfo in its own config, and that write may not have
                // landed either, which would leave a star in the world with
                // default colour, brightness and gravity instead of the ones
                // this seed rolled. Pushing once, only on this repair path,
                // fixes that without fighting an admin who has deliberately
                // retuned the star through Real Stars' own tools.
                MyPlanet adopted = ResolvePlanet(existing);
                if (adopted != null &&
                    _api.SetStarInfo(adopted, star.Radius / 1000f, star.GetColorV3I(),
                                     star.EffectBrightness, star.LightBrightness,
                                     star.DamageRadius / 1000f, star.GravityStrength,
                                     star.GravityFalloff))
                {
                    _api.SetStarName(adopted, star.Name ?? "Primary");
                    ApplyRadiation(adopted);
                    Log.Info("Real Stars: re-applied this seed's star properties to the " +
                             "adopted body.");
                }

                Log.Info("Real Stars: adopted an existing star near the intended point " +
                         "(id=" + existing + "); flag repaired rather than spawning a second.");
                return true;
            }

            if (!_api.CanSpawnStar)
            {
                Log.Error("Real Stars: connected, but SpawnStar did not bind. No star " +
                          "will be created. See /procsys star.");
                _gaveUp = true;
                return false;
            }

            // Pre-compensate for the min-corner trap.
            //
            // Real Stars forwards this argument to SpawnPlanet, which treats it
            // as a min corner -- so passing the centre we want puts the star
            // half an octree away, about 28 km. This is the same bug that once
            // put every planet marker off to one side of its planet, and it is
            // corrected the same way.
            Vector3D minCorner = PlanetGeometry.MinCornerFor(
                wanted, PlanetGeometry.RealStarVoxelSize, "RealStar");

            Log.Info("Real Stars: spawning class " + (star.SpectralClass ?? "?") +
                     " star, radius " + (star.Radius / 1000f).ToString("0") + "km at " +
                     (wanted.Length() / 1000.0).ToString("0,0") + "km from the origin");

            // KILOMETRES. Real Stars multiplies StarInfo.Radius and
            // DamageRadius by 1000 wherever it uses them as distances, so it
            // wants km while this mod stores metres everywhere else. Passing
            // metres made a 563 km star into a 563,000 km one with a 901,000 km
            // incineration sphere -- the whole system inside it -- and killed a
            // player 78 metres from the world origin. Convert here, once, at
            // the boundary, exactly as ModConfig converts km to metres at the
            // other one.
            MyPlanet created = _api.SpawnStar(minCorner,
                                              star.Radius / 1000f, star.GetColorV3I(),
                                              star.EffectBrightness, star.LightBrightness,
                                              star.DamageRadius / 1000f,
                                              star.GravityStrength, star.GravityFalloff);

            if (created == null)
            {
                Log.Error("Real Stars: SpawnStar returned no entity. No star this pass.");
                return false;
            }

            star.EntityId = created.EntityId;
            star.Spawned = true;
            RecordActualCentre(star, created);

            // Name it in Real Stars' own UI, so its star list and ours agree.
            // Entirely optional -- an older build without SetStarName simply
            // leaves the star unnamed there.
            _api.SetStarName(created, star.Name ?? "Primary");
            ApplyRadiation(created);

            Log.Info("Real Stars: star created (id=" + star.EntityId + ")");
            return true;
        }

        /// <summary>
        /// Push the configured radiation strength onto a star.
        ///
        /// SpawnStar hardcodes 1.0 into the StarInfo it builds and takes no
        /// radiation argument, so this is necessarily a second call. Applied
        /// only when the star is created or repaired -- re-pushing on every
        /// load would fight an admin who has retuned it, exactly as with the
        /// day cycles. /procsys star radiation is the way to change it live.
        ///
        /// Skipped when the value already matches Real Stars' own default, so
        /// a stock configuration makes no call at all.
        /// </summary>
        private void ApplyRadiation(MyPlanet star)
        {
            if (_cfg == null || star == null) return;
            if (!_api.CanSetRadiation) return;

            const float realStarsDefault = 1.0f;
            float wanted = _cfg.StarRadiationStrength;
            if (Math.Abs(wanted - realStarsDefault) < 0.0001f) return;

            if (_api.SetStarRadiation(star, wanted))
                Log.Info("Real Stars: star radiation set to " + wanted.ToString("0.##") +
                         (wanted <= 0f
                             ? " -- solar radiation is off, airless worlds are survivable"
                             : " (Real Stars' default is 1)"));
            else
                Log.Error("Real Stars: SetStarRadiation was refused; radiation stays at " +
                          "the mod's default of 1.");
        }

        /// <summary>
        /// Change the live star's radiation strength. Returns false if there is
        /// no star, or Real Stars will not take it.
        /// </summary>
        public bool TrySetLiveRadiation(SystemLayout layout, float strength, out string detail)
        {
            detail = null;
            if (!Ready) { detail = "Real Stars is not connected."; return false; }
            if (!_api.CanSetRadiation) { detail = "SetStarRadiation did not bind."; return false; }
            if (layout == null) { detail = "this world has no layout."; return false; }
            layout.NormaliseStars();

            // EVERY star, not just the first. Radiation is a property of each
            // one, and an admin asking for a safer world means the whole world
            // -- leaving the other systems at their old value would be a
            // command that reports success and half works.
            int changed = 0, refused = 0, missing = 0;
            foreach (StarSpec s in layout.Stars)
            {
                if (s == null || !s.Spawned) { missing++; continue; }

                MyPlanet star = ResolvePlanet(s.EntityId);
                if (star == null) { missing++; continue; }

                if (_api.SetStarRadiation(star, strength)) changed++;
                else refused++;
            }

            if (changed == 0)
            {
                detail = refused > 0
                    ? "Real Stars refused the change."
                    : "this world has no spawned star.";
                return false;
            }

            Log.Info("Real Stars: radiation set to " + strength.ToString("0.##") +
                     " on " + changed + " star(s) by command" +
                     (refused > 0 ? ", " + refused + " refused" : "") +
                     (missing > 0 ? ", " + missing + " not spawned yet" : "") + ".");

            if (refused > 0 || missing > 0)
                detail = changed + " of " + layout.Stars.Count + " star(s) changed.";
            return true;
        }

        /// <summary>Live radiation strength, or -1 if it cannot be read.</summary>
        public float GetLiveRadiation(SystemLayout layout)
        {
            // The FIRST spawned star's value. With several stars they are all
            // set together by TrySetLiveRadiation, so one reading answers the
            // question; a world where they have drifted apart is one somebody
            // has retuned through Real Stars' own tools, and this reporting a
            // single number is the least of it.
            if (!Ready || layout == null) return -1f;
            layout.NormaliseStars();

            foreach (StarSpec s in layout.Stars)
            {
                if (s == null || !s.Spawned) continue;
                MyPlanet star = ResolvePlanet(s.EntityId);
                if (star == null) continue;
                float v;
                if (_api.TryGetStarRadiation(star, out v)) return v;
            }
            return -1f;
        }

        /// <summary>
        /// Measure where the star actually landed and keep that, exactly as
        /// PlanetSpawner does for planets.
        ///
        /// The drift line is a REGRESSION CHECK, not an expectation: the
        /// pre-compensation above should land it on the requested point, and a
        /// large miss means Real Stars changed its star size or SpawnPlanet
        /// changed its contract. Either way the measured value is used, so a
        /// bad prediction costs marker accuracy and nothing else.
        /// </summary>
        private static void RecordActualCentre(StarSpec star, MyPlanet entity = null)
        {
            try
            {
                MyPlanet planet = entity ?? ResolvePlanet(star.EntityId);
                if (planet == null) return;

                Vector3D actual = planet.PositionComp.GetPosition();
                star.CenterActual = new SerializableVector3D(actual);

                double drift = Vector3D.Distance(actual, star.Position.ToVector3D());
                if (drift > 5000.0)
                    Log.Info("Real Stars: PLACEMENT -- star landed " +
                             (drift / 1000.0).ToString("0.0") + "km off target. Check " +
                             "PlanetGeometry.RealStarVoxelSize against Real Stars' " +
                             "API_SpawnStar. Using the measured centre.");
                else
                    Log.Debug("Real Stars: star placed within " +
                              (drift / 1000.0).ToString("0.00") + "km of target");
            }
            catch (Exception ex)
            {
                Log.Error("Real Stars: could not read back the star's centre", ex);
            }
        }

        /// <summary>
        /// How far from the intended point to accept a star as "ours".
        ///
        /// A flat 60 km, and no longer scaled to the star's radius. The radius
        /// argument turned out not to describe the body at all -- Real Stars
        /// spawns a fixed 19 km voxel whatever radius you ask for -- so scaling
        /// by it was measuring the wrong thing, and at 900 km it opened a
        /// window wide enough to reach the black hole at the centre of a
        /// Singularity system.
        ///
        /// 60 km covers the ~28 km min-corner offset with room to spare, and a
        /// crash between spawning and saving cannot move a body further than
        /// that.
        /// </summary>
        private static double StarSearchRadius()
        {
            return 60000.0;
        }

        /// <summary>
        /// The largest star this mod will ever make, in metres. ModConfig caps
        /// it at StarMaxRadiusKm = 900, and it is used here as the outer limit
        /// on how far away another star could still overlap this one.
        /// </summary>
        private const double StarMaxRadiusMetres = 900000.0;

        /// <summary>
        /// Was this body made by Real Stars' star generator? See
        /// Session.StarGenerator for why the name is a fact rather than a guess.
        /// </summary>
        private static bool IsStarGenerator(MyPlanet planet)
        {
            if (planet == null) return false;
            try
            {
                var generator = planet.Generator;
                return generator != null &&
                       string.Equals(generator.Id.SubtypeName, Session.StarGenerator,
                                     StringComparison.Ordinal);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Nearest planet entity to a point that Real Stars agrees is a star,
        /// or 0.
        ///
        /// Three filters, and each one is load-bearing:
        ///
        ///   * Distance, so we do not adopt something across the system.
        ///
        ///   * NOT one of our own bodies. This is the important one. Every
        ///     planet in the layout records its entity id, and a black hole
        ///     sitting at the origin of a Singularity system is a MyPlanet like
        ///     any other -- so without this check a star spawned a few thousand
        ///     kilometres away could be "found" as the black hole, and the
        ///     layout would then hold the same entity twice under two names.
        ///
        ///   * Real Stars' own IsStar test, when GetStarInfo bound. If it did
        ///     not, the two filters above carry it: they are enough because the
        ///     only things near the star's intended position are things we put
        ///     there and can therefore recognise.
        /// </summary>
        private long FindStarNear(SystemLayout layout, Vector3D position, double tolerance)
        {
            try
            {
                var claimed = new HashSet<long>();
                if (layout != null && layout.Planets != null)
                {
                    foreach (var spec in layout.Planets)
                        if (spec != null && spec.EntityId != 0) claimed.Add(spec.EntityId);
                }

                var entities = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(entities, e => e is MyPlanet);

                long best = 0;
                double bestDist = tolerance;

                foreach (var entity in entities)
                {
                    var planet = entity as MyPlanet;
                    if (planet == null) continue;
                    if (claimed.Contains(planet.EntityId)) continue;

                    double d = Vector3D.Distance(planet.PositionComp.GetPosition(), position);
                    if (d > bestDist) continue;

                    // TWO INDEPENDENT TESTS, AND THE SUBTYPE IS THE ONE THAT
                    // CANNOT FAIL OPEN.
                    //
                    // IsStar asks Real Stars whether it holds StarInfo for this
                    // body, and it is skipped entirely when that endpoint did
                    // not bind -- so on an older Real Stars build the only
                    // filters left were distance and "not one of ours". That was
                    // survivable at sixty kilometres and is not at the width
                    // this search now runs to, where a planet of another mod's
                    // could sit inside the window. The subtype check needs
                    // nothing bound: every star Real Stars makes is spawned as
                    // "RealStar" by its own API, in one line.
                    if (!IsStarGenerator(planet)) continue;
                    if (_api.CanTestStar && !_api.IsStar(planet)) continue;

                    bestDist = d;
                    best = planet.EntityId;
                }

                return best;
            }
            catch (Exception ex)
            {
                Log.Error("Real Stars: star lookup failed", ex);
                return 0;
            }
        }

        /// <summary>
        /// Push each planet's rotation period to Real Stars.
        ///
        /// CycleApplied is persisted, so this runs once per body per world
        /// rather than once per load. Re-pushing every load would fight any
        /// change an admin made through Real Stars' own tools, and the whole
        /// point of storing the value in our layout is that OUR number is the
        /// one that came from the seed -- not that it is the one that must win
        /// forever.
        /// </summary>
        private bool ApplyDayCycles(SystemLayout layout)
        {
            if (_cfg == null || !_cfg.DayCyclesEnabled) return false;
            if (!_api.CanSetPlanetInfo) return false;
            if (layout.Planets == null) return false;

            int done = 0;
            bool dirty = false;

            foreach (var spec in layout.Planets)
            {
                if (done >= CyclesPerPass) break;
                if (spec == null || spec.CycleApplied || spec.IsExotic) continue;
                if (!spec.Spawned || spec.EntityId == 0) continue;

                MyPlanet planet = ResolvePlanet(spec.EntityId);
                if (planet == null) continue;

                done++;

                // Never send zero. Real Stars' API_SetPlanetInfo hardcodes
                // DayCycleEnabled = true regardless of what it is passed, and
                // then clamps the period to a minimum of one second -- so a
                // request for "locked, no cycle" came back as a planet
                // spinning once per second. The generator now always produces
                // a real period; this floor is the belt to that braces.
                float seconds = spec.DayLengthSeconds;
                if (seconds < 60f) seconds = 60f;

                if (_api.SetPlanetInfo(planet, true, seconds, spec.SpinCounterClockwise))
                {
                    spec.CycleApplied = true;
                    dirty = true;
                    Log.Debug("Real Stars: " + spec.Name + " -> " +
                              (seconds / 60f).ToString("0") + " min day");
                }
                else
                {
                    // Mark it applied anyway. A refusal is a decision by the
                    // other mod, and retrying it every sync for the life of the
                    // world would turn one refusal into a permanent log leak.
                    spec.CycleApplied = true;
                    dirty = true;
                    Log.Debug("Real Stars: SetPlanetInfo declined " + spec.Name +
                              "; not retrying.");
                }
            }

            return dirty;
        }

        private static MyPlanet ResolvePlanet(long entityId)
        {
            try
            {
                IMyEntity entity;
                if (!MyAPIGateway.Entities.TryGetEntityById(entityId, out entity)) return null;
                return entity as MyPlanet;
            }
            catch (Exception ex)
            {
                Log.Error("Real Stars: entity lookup failed for " + entityId, ex);
                return null;
            }
        }

        // ===================================================================
        //  Queries used by the chat commands
        // ===================================================================

        /// <summary>
        /// Sun brightness at a point, 0-1ish, or false if unavailable.
        /// This is the number behind the "solar" line in /procsys info.
        /// </summary>
        public bool TryGetSunBrightness(Vector3D position, out float brightness,
                                        out double distanceToSun)
        {
            brightness = 0f;
            distanceToSun = -1.0;

            if (!Ready || !_api.CanReadSun) return false;

            Vector3D sunPos;
            float sunRadius;
            if (!_api.TryGetSunInfo(position, out sunPos, out brightness, out sunRadius))
                return false;

            distanceToSun = Vector3D.Distance(position, sunPos);
            return true;
        }

        /// <summary>
        /// The day cycle Real Stars is ACTUALLY running for a body, rather than
        /// the one we asked it for. Those differ if an admin has changed it
        /// through Real Stars' own tools, and when they differ the live value
        /// is the true one -- so /procsys info asks this first and falls back
        /// to the layout only when the API cannot answer.
        /// </summary>
        public bool TryGetLiveCycle(long entityId, out bool enabled, out float seconds,
                                    out bool counterClockwise)
        {
            enabled = false;
            seconds = 0f;
            counterClockwise = false;

            if (!Ready || entityId == 0) return false;
            MyPlanet planet = ResolvePlanet(entityId);
            if (planet == null) return false;

            return _api.TryGetPlanetCycle(planet, out enabled, out seconds, out counterClockwise);
        }

        /// <summary>
        /// Plain-English verdict on running solar panels somewhere. Thresholds
        /// are judgement calls, not physics: they are set where the difference
        /// starts to change what you would actually build.
        /// </summary>
        public static string SolarVerdict(float brightness)
        {
            if (brightness >= 0.9f) return "full output";
            if (brightness >= 0.6f) return "good";
            if (brightness >= 0.3f) return "weak -- oversize the array";
            if (brightness >= 0.08f) return "marginal -- reactors advised";
            return "effectively dark";
        }

        /// <summary>Multi-line state for /procsys star.</summary>
        public string StatusText(SystemLayout layout)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== Real Stars ===");
            sb.AppendLine("Mod in world : " +
                (ModCompat.HasWorkshopMod(ModCompat.RealStarsWorkshopId)
                    ? "yes (workshop " + ModCompat.RealStarsWorkshopId + ")"
                    : "not by workshop id -- a reupload would also read as no"));
            sb.AppendLine("API          : " + _api.StatusText());
            if (_gaveUp && !_api.IsReady)
                sb.AppendLine("               gave up after " + _attempts + " attempts");

            if (layout == null || layout.Star == null)
            {
                sb.AppendLine("Star         : none in this layout");
                sb.AppendLine("               (worlds generated before v5 are never " +
                              "retrofitted -- reseed for a star)");
                return sb.ToString();
            }

            StarSpec s = layout.Star;
            sb.AppendLine("Star         : class " + (s.SpectralClass ?? "?") + ", radius " +
                          (s.Radius / 1000f).ToString("0") + "km, " +
                          (s.Spawned ? "spawned (id=" + s.EntityId + ")" : "NOT SPAWNED"));
            Vector3D p = s.GetCenter();
            sb.AppendLine("Position     : " + (p.Length() / 1000.0).ToString("0,0") +
                          "km from the origin" +
                          (s.HasCenter ? " (measured)" : " (requested)"));

            // Read the gravity back off the live entity. "We called SpawnStar"
            // and "there is a star out there with the gravity we asked for" are
            // different claims, and only the second one is worth printing.
            if (s.Spawned && s.EntityId != 0)
            {
                MyPlanet live = ResolvePlanet(s.EntityId);
                float strength, falloff;
                if (live != null && _api.TryGetStarGravity(live, out strength, out falloff))
                    sb.AppendLine("Gravity      : " + strength.ToString("0.##") + "g, falloff " +
                                  falloff.ToString("0.##") + " (read from the entity)");

                float rad = GetLiveRadiation(layout);
                if (rad >= 0f)
                    sb.AppendLine("Radiation    : " + rad.ToString("0.##") +
                                  (rad <= 0f ? " -- off" : " (1 is Real Stars' default)") +
                                  ". Airless worlds get NO protection from it.");
            }

            // EVERY star, not just the first. A multi-system world has one per
            // system, and a status line that reports one of five is a status
            // line that hides the four that might be wrong.
            if (layout.Stars != null && layout.Stars.Count > 1)
            {
                for (int i = 1; i < layout.Stars.Count; i++)
                {
                    StarSpec extra = layout.Stars[i];
                    if (extra == null) continue;
                    sb.AppendLine("System " + (i + 1) + "     : class " +
                                  (extra.SpectralClass ?? "?") + ", " +
                                  (extra.Radius / 1000f).ToString("0") + "km, " +
                                  (extra.GetCenter().Length() / 1000.0).ToString("0,0") +
                                  "km out, " +
                                  (extra.Spawned ? "spawned" : "NOT SPAWNED"));
                }
            }

            // Stars nothing in the layout points at. This is the line the
            // duplicate-star report would have been answered by: a world that
            // has been reseeded a few times could carry several, all sitting on
            // an inner orbit near each other, and nothing anywhere said so.
            int strays = Session.CountStrayStars(layout);
            if (strays > 0)
                sb.AppendLine("Stray stars  : " + strays + " star(s) belong to no system. " +
                              "They are almost certainly left over from a reseed on an " +
                              "older build. /procsys star clean removes them.");

            int cycles = 0, slow = 0, pending = 0;
            float lockedAt = _cfg != null ? _cfg.LockedDaySeconds : 86400f;
            foreach (var spec in layout.Planets)
            {
                if (spec == null || spec.IsExotic) continue;
                if (!spec.CycleApplied) { pending++; continue; }
                if (spec.DayLengthSeconds >= lockedAt * 0.99f) slow++; else cycles++;
            }
            sb.AppendLine("Day cycles   : " + cycles + " turning, " + slow +
                          " near-locked, " + pending + " pending");

            return sb.ToString();
        }
    }
}
