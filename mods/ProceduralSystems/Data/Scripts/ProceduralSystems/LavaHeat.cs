using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// MAKES THE LAVA HURT.
    ///
    /// WHY THIS EXISTS AT ALL
    ///
    /// Data/WaterConfig.xml puts a lava surface on Volcanic with no code. What
    /// it cannot do is make standing in it lethal, because Water Mod's only
    /// damage path scales on pressure:
    ///
    ///     WaterPhysicsComponentCharacter.cs:108
    ///     Character.DoDamage(Settings.CrushDamage * (FluidPressure / MaximumPressure),
    ///                        MyDamageType.Temperature, true);
    ///
    ///     WaterPhysicsComponentBase.cs:127
    ///     FluidPressure = Density * gravity * Math.Max(-FluidDepth, 0) / 1000;
    ///
    /// At the surface the depth term is zero, so the pressure is zero and the
    /// damage is zero. Worse, the liquid is set to basalt-melt density, so a
    /// character FLOATS -- it never gets deep enough for the pressure term to
    /// mean anything. Without this class a player can stand on an open lava
    /// lake indefinitely, which is the single most obviously wrong thing the
    /// feature could do.
    ///
    /// WHAT IT MODELS
    ///
    /// Heat, not pressure. Two regimes, and they are the two real ones:
    ///
    ///   CONTACT   at or below the surface. Immersion in silicate melt at
    ///             1400-1500 K. There is no survivable version of this and the
    ///             damage is set to kill an unarmoured character in well under
    ///             a second.
    ///
    ///   RADIANT   above the surface. An open melt surface radiates at roughly
    ///             sigma * T^4 = 5.67e-8 * 1450^4, about 250 kW/m2, and the
    ///             view factor from a point at height h over a pool of radius R
    ///             is R^2 / (R^2 + h^2). For a basin far wider than it is deep
    ///             that stays near 1 for the first few metres and then falls
    ///             off as an inverse square, which is what RadiantFalloff
    ///             below is. You cannot hover a few metres over a lava lake and
    ///             be fine, and now you cannot in game either.
    ///
    /// Damage type is MyDamageType.Temperature, the same one Water Mod uses, so
    /// anything that already resists heat resists this.
    ///
    /// IT IS COUPLED TO THE LIQUID, NOT TO THE ARCHETYPE.
    ///
    /// Nothing here fires unless the Water Mod API reports an actual liquid
    /// surface at that position. No Water Mod means no lava means no damage,
    /// with no dependency and no special case. It also means a player who
    /// removes the lava with /wdelete stops being burned by it, which is the
    /// behaviour anybody would expect and would be a bug report if it were the
    /// other way round.
    ///
    /// EVERYTHING IS BUDGETED. The queries below run against live physics on a
    /// server that may have a hundred grids in the air, so every pass has a
    /// hard cap and the grid work is round-robined. A feature that only bites
    /// on Volcanic must not cost anything on the other sixteen worlds.
    /// </summary>
    public class LavaHeat
    {
        // ------------------------------------------------------------------
        //  Tuning. These are the numbers; everything else is plumbing.
        // ------------------------------------------------------------------

        /// <summary>
        /// Ticks between passes. 30 is twice a second: fast enough that
        /// touching lava is instantly fatal rather than "fatal a moment later",
        /// slow enough that the entity queries are not a per-frame cost.
        /// </summary>
        public const int TicksPerPass = 30;

        /// <summary>Seconds one pass represents, for the per-second rates below.</summary>
        private const float PassSeconds = TicksPerPass / 60f;

        /// <summary>
        /// Character damage per second in contact with the melt. A stock
        /// character has 100 health, so this kills in about two thirds of a
        /// second: long enough to see what happened, short enough that nobody
        /// mistakes it for survivable.
        /// </summary>
        public const float ContactDamagePerSecond = 150f;

        /// <summary>
        /// Character damage per second from radiant heat AT the surface,
        /// before falloff. Standing on the shore is punishing but escapable.
        /// </summary>
        public const float RadiantDamagePerSecond = 30f;

        /// <summary>
        /// Height in metres at which radiant heat has fallen to half. From the
        /// view-factor form R^2/(R^2+h^2), this is the pool radius that shape
        /// implies -- a five metre lava pond. Real basins are far wider, so
        /// this is the CONSERVATIVE choice: it makes the heat die off faster
        /// with height than the physics would.
        /// </summary>
        public const float RadiantHalfHeightMetres = 5f;

        /// <summary>
        /// Above this height nothing is checked at all. Past it the falloff has
        /// taken the damage under a fifteenth of its surface value and the only
        /// thing another metre of range buys is more entity queries.
        /// </summary>
        public const float RadiantRangeMetres = 20f;

        /// <summary>
        /// Damage per second to a block in contact with the melt. Lower per
        /// block than the character figure because a grid has many of them and
        /// they are destroyed from the bottom up; a hull sinking into lava
        /// should come apart over several seconds, not vanish in one frame.
        /// </summary>
        public const float BlockDamagePerSecond = 40f;

        /// <summary>Grids examined per pass. Round-robined across candidates.</summary>
        public const int MaxGridsPerPass = 4;

        /// <summary>Blocks damaged per grid per pass. A cap, not a target.</summary>
        public const int MaxBlocksPerGrid = 60;

        /// <summary>
        /// Passes between rebuilds of the lava-planet list. Planets do not
        /// appear or lose their lava often, and the list costs an entity lookup
        /// and an API call each. 120 passes is a minute.
        /// </summary>
        private const int PassesPerPlanetRefresh = 120;

        // ------------------------------------------------------------------
        //  State
        // ------------------------------------------------------------------

        private readonly List<MyPlanet> _lavaPlanets = new List<MyPlanet>();
        private readonly List<IMyPlayer> _players = new List<IMyPlayer>();
        private readonly List<IMyEntity> _nearby = new List<IMyEntity>();
        private readonly List<IMySlimBlock> _blocks = new List<IMySlimBlock>();

        private int _tick;
        private int _pass;
        private int _gridCursor;
        private bool _enabled = true;
        private float _multiplier = 1f;

        /// <summary>Characters burned since load. Reported by /procsys doctor.</summary>
        public int CharacterHits { get; private set; }

        /// <summary>Blocks damaged since load.</summary>
        public int BlockHits { get; private set; }

        public int LavaPlanetCount { get { return _lavaPlanets.Count; } }

        public void Configure(bool enabled, float multiplier)
        {
            _enabled = enabled;
            _multiplier = multiplier < 0f ? 0f : (multiplier > 10f ? 10f : multiplier);
        }

        // ------------------------------------------------------------------
        //  The pass
        // ------------------------------------------------------------------

        /// <summary>
        /// Call once per tick from the session update. Server only -- damage
        /// applied on a client is not authoritative and would either be
        /// rejected or double-applied.
        /// </summary>
        public void Update(SystemLayout layout, WaterApi api, bool isServer)
        {
            if (!_enabled || !isServer) return;
            if (api == null || !api.IsReady) return;
            if (layout == null) return;

            _tick++;
            if (_tick % TicksPerPass != 0) return;

            try
            {
                if (_pass % PassesPerPlanetRefresh == 0) RefreshLavaPlanets(layout, api);
                _pass++;

                if (_lavaPlanets.Count == 0) return;

                BurnCharacters(api);
                BurnGrids(api);
            }
            catch (Exception ex)
            {
                Log.Error("Lava heat pass failed", ex);
            }
        }

        /// <summary>
        /// Which of our bodies actually have a liquid surface right now.
        ///
        /// THREE CONDITIONS, ALL OF THEM NECESSARY. The generator must be one
        /// this mod gives lava to, the entity must be loaded, and Water Mod
        /// must report a liquid on it. Dropping the last one is the tempting
        /// simplification and it is the wrong one: it would burn players on a
        /// Volcanic world in a save where the lava was never created or was
        /// deleted, which is a bug that looks exactly like a haunting.
        /// </summary>
        private void RefreshLavaPlanets(SystemLayout layout, WaterApi api)
        {
            _lavaPlanets.Clear();

            for (int i = 0; i < layout.Planets.Count; i++)
            {
                PlanetSpec spec = layout.Planets[i];
                if (spec == null || !spec.Spawned) continue;
                if (!PlanetGeometry.HasLava(spec.Generator)) continue;

                MyPlanet planet = LivePlanet(spec.EntityId);
                if (planet == null) continue;
                if (!api.HasLiquid(planet)) continue;

                _lavaPlanets.Add(planet);
            }
        }

        private void BurnCharacters(WaterApi api)
        {
            _players.Clear();
            try { MyAPIGateway.Players.GetPlayers(_players); }
            catch (Exception ex) { Log.Error("Lava heat: could not list players", ex); return; }

            for (int i = 0; i < _players.Count; i++)
            {
                IMyPlayer player = _players[i];
                if (player == null) continue;

                IMyCharacter character = player.Character;
                if (character == null || character.IsDead) continue;

                Vector3D pos = character.GetPosition();

                MyPlanet planet = NearestLavaPlanet(pos);
                if (planet == null) continue;

                float dps = HeatAt(pos, planet, api, RadiantDamagePerSecond, ContactDamagePerSecond);
                if (dps <= 0f) continue;

                try
                {
                    character.DoDamage(dps * PassSeconds * _multiplier,
                                       MyDamageType.Temperature, true);
                    CharacterHits++;
                }
                catch (Exception ex)
                {
                    Log.Error("Lava heat: DoDamage on a character threw", ex);
                }
            }
        }

        private void BurnGrids(WaterApi api)
        {
            // One planet per pass, cycled, so a system with several Volcanic
            // worlds costs the same per pass as a system with one.
            MyPlanet planet = _lavaPlanets[_pass % _lavaPlanets.Count];

            var sphere = new BoundingSphereD(planet.PositionComp.GetPosition(),
                                             planet.MaximumRadius + RadiantRangeMetres);

            _nearby.Clear();
            try
            {
                List<IMyEntity> hits = MyAPIGateway.Entities.GetEntitiesInSphere(ref sphere);
                if (hits != null) _nearby.AddRange(hits);
            }
            catch (Exception ex)
            {
                Log.Error("Lava heat: entity sphere query threw", ex);
                return;
            }

            int examined = 0;
            for (int i = 0; i < _nearby.Count && examined < MaxGridsPerPass; i++)
            {
                // Round-robin start point, so a busy world does not always burn
                // the first four grids in the list and never the fifth.
                int index = (_gridCursor + i) % _nearby.Count;

                var grid = _nearby[index] as IMyCubeGrid;
                if (grid == null || grid.Physics == null) continue;

                examined++;
                BurnGrid(grid, planet, api);
            }

            _gridCursor = _nearby.Count > 0 ? (_gridCursor + examined) % _nearby.Count : 0;
        }

        private void BurnGrid(IMyCubeGrid grid, MyPlanet planet, WaterApi api)
        {
            // Cheap rejection first: if the whole bounding box is clear of the
            // heat, no block in it can be in the heat.
            BoundingBoxD box = grid.WorldAABB;
            float? boxDepth = api.Depth(box.Center, planet);
            if (boxDepth == null) return;

            double reach = box.HalfExtents.Length() + RadiantRangeMetres;
            if (boxDepth.Value > reach) return;

            _blocks.Clear();
            try { grid.GetBlocks(_blocks); }
            catch (Exception ex) { Log.Error("Lava heat: GetBlocks threw", ex); return; }

            int damaged = 0;
            for (int i = 0; i < _blocks.Count && damaged < MaxBlocksPerGrid; i++)
            {
                IMySlimBlock block = _blocks[i];
                if (block == null) continue;

                Vector3D world;
                try { world = grid.GridIntegerToWorld(block.Position); }
                catch { continue; }

                // Blocks take CONTACT damage only. Radiant heat on a hull is
                // real, but applying it would cook a ship parked on a ridge
                // twenty metres up, and a player cannot see why. Contact is
                // legible: the part in the lava is the part that burns.
                float dps = HeatAt(world, planet, api, 0f, BlockDamagePerSecond);
                if (dps <= 0f) continue;

                try
                {
                    block.DoDamage(dps * PassSeconds * _multiplier,
                                   MyDamageType.Temperature, true);
                    damaged++;
                    BlockHits++;
                }
                catch (Exception ex)
                {
                    Log.Error("Lava heat: DoDamage on a block threw", ex);
                    return;   // one throw is a signature problem, not bad luck
                }
            }
        }

        // ------------------------------------------------------------------
        //  The model
        // ------------------------------------------------------------------

        /// <summary>
        /// Damage per second at a world position.
        ///
        /// Depth is NEGATIVE below the surface -- Water Mod's sign, see
        /// WaterApi.Depth. A null answer means there is no liquid there at all,
        /// which is not the same as being exactly at the surface and must not
        /// be rounded into it.
        /// </summary>
        private static float HeatAt(Vector3D position, MyPlanet planet, WaterApi api,
                                    float radiantDps, float contactDps)
        {
            float? depth = api.Depth(position, planet);
            if (depth == null) return 0f;

            float h = depth.Value;

            if (h <= 0f) return contactDps;             // in it
            if (radiantDps <= 0f) return 0f;            // blocks: contact only
            if (h > RadiantRangeMetres) return 0f;      // out of range

            return radiantDps * RadiantFalloff(h);
        }

        /// <summary>
        /// View factor from a point at height h over a pool of radius R:
        ///
        ///     F = R^2 / (R^2 + h^2)
        ///
        /// which is 1 at the surface, 1/2 at h = R, and falls as an inverse
        /// square well above it. R is RadiantHalfHeightMetres. This is a real
        /// radiative form, not an invented curve, and it is deliberately
        /// parameterised with a small pool so the heat dies off FASTER with
        /// height than an actual basin's would.
        /// </summary>
        public static float RadiantFalloff(float heightMetres)
        {
            if (heightMetres <= 0f) return 1f;
            float r = RadiantHalfHeightMetres;
            return (r * r) / (r * r + heightMetres * heightMetres);
        }

        private MyPlanet NearestLavaPlanet(Vector3D position)
        {
            MyPlanet best = null;
            double bestDist = double.MaxValue;

            for (int i = 0; i < _lavaPlanets.Count; i++)
            {
                MyPlanet p = _lavaPlanets[i];
                if (p == null) continue;

                double d = Vector3D.Distance(position, p.PositionComp.GetPosition());

                // Outside the body plus the heat's reach there is nothing to
                // compute. MaximumRadius is the top of the terrain, and the
                // lava sits well below it.
                if (d > p.MaximumRadius + RadiantRangeMetres) continue;

                if (d < bestDist) { bestDist = d; best = p; }
            }
            return best;
        }

        private static MyPlanet LivePlanet(long entityId)
        {
            if (entityId == 0) return null;
            try
            {
                IMyEntity entity;
                if (!MyAPIGateway.Entities.TryGetEntityById(entityId, out entity)) return null;
                return entity as MyPlanet;
            }
            catch (Exception ex)
            {
                Log.Error("Lava heat: entity lookup threw", ex);
                return null;
            }
        }

        public void Clear()
        {
            _lavaPlanets.Clear();
            _players.Clear();
            _nearby.Clear();
            _blocks.Clear();
            _tick = 0;
            _pass = 0;
            _gridCursor = 0;
        }
    }
}
