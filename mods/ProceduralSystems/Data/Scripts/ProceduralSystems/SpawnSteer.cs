using System;
using System.Collections.Generic;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// Put a player's FIRST spawn in this world on the recommended start body.
    ///
    /// WHAT THE GAME DOES WITHOUT THIS. The respawn screen offers drop pods to
    /// planets it knows about, and in a system this mod generated the game knows
    /// nothing useful: it picks. A new player can land on an airless rock with
    /// no ice two orbits from anything breathable, and the mod's own advice
    /// about where to start arrives in chat after they have already fallen.
    ///
    /// WHAT THIS DOES. It listens for the game placing a player
    /// (MyVisualScriptLogicProvider.PlayerSpawned), waits a few ticks so the
    /// pod exists and is settled, and then moves the pod -- or the character,
    /// if there is no pod -- to two kilometres above FLAT, DRY ground on the
    /// day side of the body StartPicker ranks best, oriented to that ground.
    /// The pod's parachute and thrusters do the rest, exactly as they would
    /// over the planet the game chose.
    ///
    /// HOW THE GROUND IS CHOSEN. Starting at the point under the star and
    /// spiralling outward in rings up to RingDegrees[last] away, each
    /// candidate is projected to the surface and tested for flatness the way
    /// the game's own MyPlanetExtensions.IsSurfaceFlat does it (Sandbox.Game.dll
    /// IL, 1.209): surface samples around the point, the plane they lie in,
    /// pass when |normal . up| >= FlatDot, the cosine of the steepest slope
    /// allowed. It is done HERE with GetClosestSurfacePointGlobal rather than
    /// by calling IsSurfaceFlat, because the first build that called it was
    /// refused by the game's compiler (2026-09-06: the last parameter is out,
    /// not ref) and whether the method is whitelisted at all is unproven;
    /// GetClosestSurfacePointGlobal is proven. Every candidate is also tested
    /// at four points FlatSampleMetres out, so a boulder beside a flat centre
    /// fails it. With Water Mod present a candidate under its liquid is skipped
    /// (Depth < 0). The first site that passes wins; if none does, the
    /// sub-stellar point is used as before and the log and the message say so.
    /// The pod is stood on the chosen ground with MatrixD.CreateWorld (up =
    /// away from the planet's centre), so it arrives upright over the new
    /// world rather than in the attitude the old one gave it.
    ///
    /// ONCE, EVER, PER IDENTITY. The identity is written into the layout the
    /// moment it is steered, and the layout is what the save persists, so a
    /// rejoin, a death or a server restart never moves anyone again. Medical
    /// rooms and survival kits are never touched: only a first spawn is one.
    /// That rule is the whole safety of the feature and it is checked.
    ///
    /// NOT WHEN IT WOULD BE WRONG. Off by config (SteerFirstSpawn, which also
    /// dies with RecommendStart). Off when there is nothing to recommend. Off
    /// when the recommended body is not actually loaded. Not moved at all when
    /// the game already put the player within that body's reach -- but still
    /// marked, so they are not moved later either.
    ///
    /// SERVER ONLY. Entity positions are the server's to set.
    /// </summary>
    public sealed class SpawnSteer
    {
        /// <summary>Height above the surface to drop from. A pod's parachute wants room.</summary>
        public const double DropHeight = 2000.0;

        /// <summary>
        /// Ticks between the spawn event and the move. The event fires as the
        /// game creates the character; the pod it sits in is built over the
        /// following frames, and moving a grid that is still being assembled
        /// is how you get a player standing in space next to their pod.
        /// Half a second, at sixty ticks.
        /// </summary>
        public const int DelayTicks = 30;

        /// <summary>
        /// "Already there": within this many radii of the recommended body's
        /// centre, the game's own placement stands.
        /// </summary>
        public const double AlreadyThereRadii = 1.5;

        /// <summary>cos(15 degrees): the steepest ground a first landing gets.</summary>
        public const double FlatDot = 0.9659;

        /// <summary>The four extra flatness samples sit this far from the centre.</summary>
        public const double FlatSampleMetres = 25.0;

        /// <summary>Angular radius of each search ring around the sub-stellar point.</summary>
        public static readonly double[] RingDegrees = { 0.5, 1.0, 2.0, 4.0, 8.0, 15.0 };

        /// <summary>Candidates per ring.</summary>
        public const int RingPoints = 8;

        // ---- what the game supplies, behind delegates so a test can supply it instead ----

        /// <summary>Nearest surface point to a world position.</summary>
        public static Func<MyPlanet, Vector3D, Vector3D> Surface =
            (pl, p) => pl.GetClosestSurfacePointGlobal(ref p);

        /// <summary>Is the surface at this point flat enough (FlatDot)? Default: sampled here, see the class note.</summary>
        public static Func<MyPlanet, Vector3D, bool> SurfaceFlat = DefaultSurfaceFlat;

        /// <summary>The plane test samples this far from the point, as the game's own test does (15 m).</summary>
        public const double PlaneSampleMetres = 15.0;

        /// <summary>Liquid depth at a point (negative = under the surface), or null with no liquid / no Water Mod. Session wires it.</summary>
        public static Func<MyPlanet, Vector3D, float?> LiquidDepth = null;

        /// <summary>A world matrix standing on the surface at a point, up pointing away from the planet's centre.</summary>
        public static Func<MyPlanet, Vector3D, MatrixD> Placement = DefaultPlacement;

        /// <summary>
        /// Does this identity already own something in the world that is not a
        /// drop pod? Behind a delegate so a test can answer it without a game.
        /// </summary>
        public static Func<long, bool> HasFootprint = DefaultHasFootprint;

        /// <summary>
        /// A PLAYER WHO HAS BUILT SOMETHING IS NOT ON THEIR FIRST SPAWN.
        ///
        /// The identity list above catches a returning player who was here when
        /// the session started. This catches the rest: someone whose identity
        /// was created after the snapshot, on a world that was regenerated, or
        /// on a save whose layout was replaced -- any path that loses the list.
        /// It is about the world, not about our bookkeeping, so it cannot go
        /// stale and it needs nothing persisted.
        ///
        /// A RESPAWN POD DOES NOT COUNT, and getting that wrong would disable
        /// the feature entirely. When the game spawns a new player's drop pod it
        /// runs, in this order (SpaceEngineers.Game, MySpaceRespawnComponent, IL
        /// 1.210): grid.ChangeGridOwnership(player identity), grid.IsRespawnGrid
        /// = true, player.RespawnShip.Add(grid). So a brand new player owns a
        /// grid before their first frame, and "owns any grid" would have meant
        /// "never steer anybody". IsRespawnGrid is the game's own word for the
        /// difference and it is what is tested here.
        ///
        /// IMyPlayer.Grids is NOT used and must not be: MyPlayer.AddGrid is
        /// called from one place only, MyCubeGridOwnershipManager.UpdatePlayer-
        /// Grids, and only for MySession.Static.LocalHumanPlayer. On a dedicated
        /// server there is no local human player, so that set is empty for
        /// everyone and the test would silently pass for a player with a city.
        /// </summary>
        public static bool DefaultHasFootprint(long identityId)
        {
            try
            {
                var entities = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(entities, e => e is IMyCubeGrid);
                foreach (var entity in entities)
                {
                    var grid = entity as IMyCubeGrid;
                    if (grid == null || grid.IsRespawnGrid) continue;
                    var big = grid.BigOwners;
                    if (big != null) for (int i = 0; i < big.Count; i++) if (big[i] == identityId) return true;
                    var small = grid.SmallOwners;
                    if (small != null) for (int i = 0; i < small.Count; i++) if (small[i] == identityId) return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                // Cannot tell: assume they live here. Refusing to move a new
                // player wastes a nicety; moving a settled one wrecks their game.
                Log.Error("SpawnSteer.HasFootprint", ex);
                return true;
            }
        }

        public static MatrixD DefaultPlacement(MyPlanet planet, Vector3D surfacePoint)
        {
            Vector3D up = Vector3D.Normalize(surfacePoint - planet.PositionComp.GetPosition());
            Vector3D forward = Perpendicular(up);
            return MatrixD.CreateWorld(surfacePoint, forward, up);
        }

        /// <summary>
        /// The game's own flatness test, done with proven calls: three surface
        /// samples on a circle of PlaneSampleMetres around the point, the
        /// normal of the plane through them, |normal . up| against FlatDot.
        /// Also refuses a point whose samples fail to come back finite.
        /// </summary>
        public static bool DefaultSurfaceFlat(MyPlanet planet, Vector3D surfacePoint)
        {
            Vector3D centre = planet.PositionComp.GetPosition();
            Vector3D up = surfacePoint - centre;
            if (up.LengthSquared() < 1.0) return false;
            up = Vector3D.Normalize(up);
            Vector3D e1 = Perpendicular(up);
            Vector3D e2 = Vector3D.Normalize(Vector3D.Cross(up, e1));
            const double c120 = -0.5, s120 = 0.8660254037844386;
            Vector3D p0 = Surface(planet, surfacePoint + e1 * PlaneSampleMetres);
            Vector3D p1 = Surface(planet, surfacePoint + (e1 * c120 + e2 * s120) * PlaneSampleMetres);
            Vector3D p2 = Surface(planet, surfacePoint + (e1 * c120 - e2 * s120) * PlaneSampleMetres);
            Vector3D n = Vector3D.Cross(p1 - p0, p2 - p0);
            double len = n.Length();
            if (double.IsNaN(len) || len < 1e-9) return false;
            return Math.Abs(Vector3D.Dot(n / len, up)) >= FlatDot;
        }

        private struct Pending { public long IdentityId; public int Ticks; }

        private readonly Func<SystemLayout> _getLayout;
        private readonly Func<ValidatedConfig> _getConfig;
        private readonly Action<ulong, string> _say;
        private readonly List<Pending> _pending = new List<Pending>();
        private bool _registered;

        /// <summary>
        /// WHO WAS ALREADY HERE. Identities that existed in this world before
        /// this session started, and which therefore cannot be having their
        /// first spawn in it. Rebuilt from the world's own identity table each
        /// session and never written to the save, so it costs one call, cannot
        /// go stale, and adds no junk to anybody's layout.
        ///
        /// Left EMPTY on a world this session generated. There are no returning
        /// players on a world that did not exist a minute ago, and seeding one
        /// would silently disable the whole feature for the person who just
        /// created it.
        /// </summary>
        private readonly HashSet<long> _preexisting = new HashSet<long>();
        private bool _snapshotTaken;
        private bool _worldExisted;

        /// <summary>
        /// SETTLED FOR THIS SESSION, in memory only. A refusal about the world
        /// rather than the player -- nothing worth recommending, the body is
        /// not loaded, no player object behind the identity yet -- must not be
        /// written to the save, because next session it may not be true. But it
        /// must not leave the identity ELIGIBLE either: that is what let a
        /// refusal at 20:00 turn into a teleport at 23:00, when the player had
        /// long since built a base and only died. Declined here, retried never
        /// this session, reconsidered from scratch next.
        /// </summary>
        private readonly HashSet<long> _settled = new HashSet<long>();

        /// <summary>Identities whose spawn we saw this session, so the snapshot cannot mistake a new arrival for an old hand.</summary>
        private readonly HashSet<long> _seenSpawn = new HashSet<long>();

        /// <summary>The identity table could not be read; refuse to move anyone rather than guess.</summary>
        private bool _snapshotFailed;

        /// <summary>Mirror of layout.SteeredIdentities for O(1) lookup; the list stays the persisted form.</summary>
        private readonly HashSet<long> _steeredLookup = new HashSet<long>();
        private int _steeredLookupCount = -1;

        /// <summary>Set by Update when a steer was written to the layout; Session saves.</summary>
        public bool LayoutDirty;

        public SpawnSteer(Func<SystemLayout> getLayout, Func<ValidatedConfig> getConfig, Action<ulong, string> say)
        {
            _getLayout = getLayout;
            _getConfig = getConfig;
            _say = say;
        }

        /// <summary>
        /// Told by Session at load: was this world read off the disk, or
        /// generated just now? Only an existing world can have returning
        /// players, and only an existing world gets the snapshot below.
        /// </summary>
        public void SetExistingWorld(bool existed)
        {
            _worldExisted = existed;
        }

        /// <summary>
        /// Take the "who was already here" snapshot, once, as early as the game
        /// will answer. Called from Update, because at LoadData time the
        /// identity table is not necessarily filled yet; the first tick that
        /// returns anything is the one that counts, and a world with genuinely
        /// no identities simply leaves the set empty and steers normally.
        ///
        /// Identities we have ALREADY seen spawn this session are excluded. On
        /// a busy server somebody can connect before the first tick, and they
        /// really are new; the snapshot must not swallow them.
        /// </summary>
        private void TakeSnapshot()
        {
            if (_snapshotTaken) return;
            if (!_worldExisted) { _snapshotTaken = true; return; }
            try
            {
                var identities = new List<IMyIdentity>();
                MyAPIGateway.Players.GetAllIdentites(identities, null);
                if (identities.Count == 0) return;          // not loaded yet; ask again next tick
                int kept = 0;
                for (int i = 0; i < identities.Count; i++)
                {
                    var id = identities[i];
                    if (id == null) continue;
                    long identityId = id.IdentityId;
                    if (_seenSpawn.Contains(identityId)) continue;
                    if (_preexisting.Add(identityId)) kept++;
                }
                _snapshotTaken = true;
                Log.Info("SpawnSteer: " + kept + " identities were already in this world when it loaded; " +
                         "none of them can be having a first spawn here, so none will be moved");
            }
            catch (Exception ex)
            {
                // Cannot read the identity table: steer nobody rather than
                // risk moving a player who has lived here for months.
                _snapshotTaken = true;
                _snapshotFailed = true;
                Log.Error("SpawnSteer.TakeSnapshot (first-spawn steering disabled for this session)", ex);
            }
        }

        public void Register()
        {
            if (_registered) return;
            try
            {
                MyVisualScriptLogicProvider.PlayerSpawned += OnPlayerSpawned;
                _registered = true;
                Log.Debug("SpawnSteer registered (PlayerSpawned)");
            }
            catch (Exception ex) { Log.Error("SpawnSteer.Register failed", ex); }
        }

        public void Unregister()
        {
            if (!_registered) return;
            try { MyVisualScriptLogicProvider.PlayerSpawned -= OnPlayerSpawned; }
            catch (Exception ex) { Log.Error("SpawnSteer.Unregister failed", ex); }
            _registered = false;
            _pending.Clear();
        }

        /// <summary>The event. Decide nothing here beyond "is this a candidate"; queue it.</summary>
        public void OnPlayerSpawned(long identityId)
        {
            try
            {
                // Recorded before any other test, so that a player who
                // connects between world load and the first tick is known to be
                // new when the snapshot is taken a moment later.
                _seenSpawn.Add(identityId);

                var cfg = _getConfig != null ? _getConfig() : null;
                if (cfg == null || !cfg.SteerFirstSpawn) return;
                var layout = _getLayout != null ? _getLayout() : null;
                if (layout == null) return;
                if (_preexisting.Contains(identityId)) return;   // was here before this session: not a first spawn
                if (_settled.Contains(identityId)) return;       // already decided against, this session
                if (Steered(layout, identityId)) return;
                foreach (var p in _pending) if (p.IdentityId == identityId) return;
                _pending.Add(new Pending { IdentityId = identityId, Ticks = DelayTicks });
                Log.Info("SpawnSteer: first spawn of identity " + identityId + " queued");
            }
            catch (Exception ex) { Log.Error("SpawnSteer.OnPlayerSpawned", ex); }
        }

        /// <summary>Once per tick from Session, server only.</summary>
        public void Update()
        {
            TakeSnapshot();
            if (_pending.Count == 0) return;
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                var p = _pending[i];
                p.Ticks--;
                if (p.Ticks > 0) { _pending[i] = p; continue; }
                _pending.RemoveAt(i);
                try { Steer(p.IdentityId); }
                catch (Exception ex) { Log.Error("SpawnSteer.Steer " + p.IdentityId, ex); }
            }
        }

        // ------------------------------------------------------------------

        /// <summary>How many bot spawns have been declined this session, so the log says it once and counts the rest.</summary>
        private int _botsSeen;

        private static string SafeName(IMyPlayer player)
        {
            try { return string.IsNullOrEmpty(player.DisplayName) ? "unnamed" : player.DisplayName; }
            catch { return "unnamed"; }
        }

        /// <summary>
        /// Has this identity already had its one steer? The persisted form is
        /// the list in the layout; this keeps a set beside it so the answer is
        /// O(1) on a save that has collected hundreds of entries, and rebuilds
        /// that set whenever the list has changed underneath us (a load, a
        /// regeneration, an admin edit).
        /// </summary>
        private bool Steered(SystemLayout layout, long identityId)
        {
            var list = layout.SteeredIdentities;
            if (list == null) return false;
            if (_steeredLookupCount != list.Count)
            {
                _steeredLookup.Clear();
                for (int i = 0; i < list.Count; i++) _steeredLookup.Add(list[i]);
                _steeredLookupCount = list.Count;
            }
            return _steeredLookup.Contains(identityId);
        }

        /// <summary>Write the identity into the layout: it has had its chance, for good.</summary>
        private void Mark(SystemLayout layout, long identityId)
        {
            if (layout.SteeredIdentities == null) layout.SteeredIdentities = new List<long>();
            if (Steered(layout, identityId)) return;
            layout.SteeredIdentities.Add(identityId);
            _steeredLookup.Add(identityId);
            _steeredLookupCount = layout.SteeredIdentities.Count;
            LayoutDirty = true;
        }

        /// <summary>
        /// Decided against for THIS SESSION and not written to the save. Used
        /// for every refusal that is about the state of the world rather than
        /// about the player, so that the answer is reconsidered next session
        /// but never revisited an hour later, mid-game, on a respawn.
        /// </summary>
        private void Decline(long identityId, string why)
        {
            if (_settled.Add(identityId))
                Log.Info("SpawnSteer: identity " + identityId + " left where it spawned (" + why + ")");
        }

        private void Steer(long identityId)
        {
            var cfg = _getConfig != null ? _getConfig() : null;
            var layout = _getLayout != null ? _getLayout() : null;
            if (cfg == null || !cfg.SteerFirstSpawn || layout == null) return;
            if (layout.SteeredIdentities == null) layout.SteeredIdentities = new List<long>();
            if (Steered(layout, identityId)) return;

            // THE THREE WAYS WE KNOW THIS IS NOT A FIRST SPAWN.
            //
            // Read them before anything is chosen or moved. Each is cheap, and
            // each on its own is enough to leave the player exactly where the
            // game put them.
            if (_snapshotFailed)
            {
                Decline(identityId, "the world's identity table could not be read this session");
                return;
            }
            if (_preexisting.Contains(identityId))
            {
                Decline(identityId, "this identity was already in the world when it loaded");
                return;
            }

            var best = StartPicker.Best(layout);
            if (best == null) { Decline(identityId, "nothing to recommend"); return; }

            IMyEntity ent;
            if (!MyAPIGateway.Entities.TryGetEntityById(best.Body.EntityId, out ent) || !(ent is MyPlanet))
            {
                Decline(identityId, "the recommended body " + best.Body.Name + " is not loaded");
                return;
            }
            var planet = (MyPlanet)ent;

            var players = new List<IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(players, pl => pl.IdentityId == identityId);
            if (players.Count == 0) { Decline(identityId, "no player object behind it"); return; }
            var player = players[0];

            // A BOT IS NOT A PLAYER, AND THIS IS WHERE THAT WAS FORGOTTEN.
            //
            // MyVisualScriptLogicProvider.PlayerSpawned fires for every
            // character the game places, and a bot mod's NPC is one: Space
            // Engineers models a bot as a player sharing its owner's Steam id
            // with a non-zero serial (MyPlayer.IsBot is exactly that test), so
            // MyAPIGateway.Players.GetPlayers hands them back beside the humans
            // and player.SteamUserId is the SERVER OWNER'S id, not zero.
            //
            // Without this guard a world running a bot spawner teleported every
            // NPC it created to the recommended start body and told the host
            // "Your first drop was moved to ..." each time. Reported 2026-09-06
            // from a 35-mod world: 28 bot identities steered in 25 minutes, 24
            // messages to one player, and hostile NPCs raining onto the planet
            // he was standing on. Each one was also written into
            // SteeredIdentities, so the save grew a permanent junk entry per bot.
            //
            // GpsManager.IsBot is the same two-part test the GPS manager, the
            // net handler and the join handler already use (IsBot, or no Steam
            // account at all, and a throw counts as a bot). SpawnSteer was the
            // one caller that never asked. Nothing is marked, moved or said.
            if (GpsManager.IsBot(player))
            {
                _botsSeen++;
                if (_botsSeen <= 3 || _botsSeen % 50 == 0)
                    Log.Info("SpawnSteer: identity " + identityId + " is a bot (" +
                             SafeName(player) + "), not a player; left where it spawned" +
                             (_botsSeen > 1 ? " -- " + _botsSeen + " so far this session" : ""));
                return;
            }

            var character = player.Character;
            if (character == null) { Decline(identityId, "no character yet"); return; }

            // THE LAST AND STRONGEST TEST: do they already own something here?
            //
            // This is the one that does not depend on any bookkeeping of ours.
            // A player with a base, a rover, a claimed wreck -- anything that is
            // not the drop pod they are sitting in -- is a resident, and a
            // resident is never moved, whatever our lists say. It is what
            // protects a world whose layout was regenerated, and it is the
            // answer to the report that brought this in: players returning to a
            // save were being pulled off the planets they had built on.
            if (HasFootprint(identityId))
            {
                Mark(layout, identityId);
                Log.Info("SpawnSteer: identity " + identityId + " (" + SafeName(player) + ") already owns grids in " +
                         "this world; left where they spawned and marked, so this is asked once and never again");
                return;
            }

            // Whatever we do next, this identity has had its one steer. Mark
            // first, so an exception below cannot lead to a second attempt.
            Mark(layout, identityId);

            Vector3D centre = planet.PositionComp.GetPosition();
            double radius = planet.MaximumRadius > 0 ? planet.MaximumRadius : best.Body.Size * 0.5;
            Vector3D here = character.WorldMatrix.Translation;
            if (Vector3D.Distance(here, centre) <= radius * AlreadyThereRadii)
            {
                Log.Info("SpawnSteer: identity " + identityId + " already at " + best.Body.Name + "; not moved");
                return;
            }

            Vector3D target, up, surface;
            double offDegrees;
            bool flat = Target(layout, planet, centre, radius, out target, out up, out surface, out offDegrees);

            // The pod, if the player is in one; otherwise the character.
            IMyCubeGrid grid = null;
            var controlled = player.Controller != null ? player.Controller.ControlledEntity : null;
            if (controlled != null && controlled.Entity != null)
            {
                grid = controlled.Entity as IMyCubeGrid;
                if (grid == null && controlled.Entity.Parent != null) grid = controlled.Entity.Parent as IMyCubeGrid;
            }

            string what;
            if (grid != null)
            {
                // Stand it on the chosen ground, then lift it to the drop height.
                MatrixD m;
                try { m = Placement(planet, surface); }
                catch (Exception ex) { Log.Error("SpawnSteer: placement threw; keeping the pod's attitude", ex); m = grid.WorldMatrix; }
                m.Translation = target;
                grid.SetWorldMatrix(m);
                what = "pod";
            }
            else
            {
                character.SetPosition(target);
                what = "character";
            }

            string where = flat
                ? "flat ground " + offDegrees.ToString("0.#") + " degrees from noon"
                : "the noon point; no flat ground found within " + RingDegrees[RingDegrees.Length - 1].ToString("0") + " degrees";
            Log.Info("SpawnSteer: moved " + what + " of identity " + identityId + " to " +
                     DropHeight.ToString("0") + " m above " + best.Body.Name + ", " + where);
            if (_say != null && player.SteamUserId != 0)
                _say(player.SteamUserId,
                     "Your first drop was moved to " + best.Body.Name + " (" + best.Reasons + ")" +
                     (string.IsNullOrEmpty(best.Cautions) ? "" : " -- mind: " + best.Cautions) +
                     ". Landing on " + (flat ? "flat ground" : "the day side; no flat ground was found") +
                     ". Once only; /procsys start explains the choice.");
        }

        /// <summary>
        /// Where above the body to put them: over flat, dry ground as near as
        /// possible to the point facing the star, so the first thing they see
        /// is daylight and the second is somewhere to stand, at DropHeight
        /// above the surface there. With no star the system centre stands in;
        /// with the body at the centre, any direction. Returns true if flat
        /// ground was found; false means the sub-stellar point is used as it
        /// is, and offDegrees is 0.
        /// </summary>
        public static bool Target(SystemLayout layout, MyPlanet planet, Vector3D centre, double radius,
                                  out Vector3D target, out Vector3D up, out Vector3D surface, out double offDegrees)
        {
            Vector3D toward = layout.Star != null ? layout.Star.GetCenter() : layout.CentreVector;
            Vector3D noon = toward - centre;
            noon = noon.LengthSquared() < 1.0 ? Vector3D.Up : Vector3D.Normalize(noon);

            Vector3D e1 = Perpendicular(noon);
            Vector3D e2 = Vector3D.Normalize(Vector3D.Cross(noon, e1));

            // The noon point itself, then the rings.
            if (FlatSite(planet, centre, noon, radius, out surface))
            {
                up = noon; target = surface + up * DropHeight; offDegrees = 0.0; return true;
            }
            for (int r = 0; r < RingDegrees.Length; r++)
            {
                double a = RingDegrees[r] * Math.PI / 180.0;
                double sa = Math.Sin(a), ca = Math.Cos(a);
                for (int k = 0; k < RingPoints; k++)
                {
                    double t = k * (2.0 * Math.PI / RingPoints);
                    Vector3D dir = Vector3D.Normalize(noon * ca + (e1 * Math.Cos(t) + e2 * Math.Sin(t)) * sa);
                    if (FlatSite(planet, centre, dir, radius, out surface))
                    {
                        up = dir; target = surface + up * DropHeight; offDegrees = RingDegrees[r]; return true;
                    }
                }
            }

            up = noon;
            Vector3D above = centre + noon * (radius * 1.5);
            surface = Surface(planet, above);
            target = surface + up * DropHeight;
            offDegrees = 0.0;
            return false;
        }

        /// <summary>
        /// Is the ground under this direction a landing site: flat at the
        /// centre and at four points FlatSampleMetres out, and not under
        /// liquid? The surface point comes back for the caller.
        /// </summary>
        public static bool FlatSite(MyPlanet planet, Vector3D centre, Vector3D dir, double radius, out Vector3D surface)
        {
            Vector3D above = centre + dir * (radius * 1.5);
            surface = Surface(planet, above);
            if (!Dry(planet, surface)) return false;
            if (!SurfaceFlat(planet, surface)) return false;

            Vector3D a1 = Perpendicular(dir);
            Vector3D a2 = Vector3D.Normalize(Vector3D.Cross(dir, a1));
            Vector3D[] around = {
                surface + a1 * FlatSampleMetres, surface - a1 * FlatSampleMetres,
                surface + a2 * FlatSampleMetres, surface - a2 * FlatSampleMetres };
            for (int i = 0; i < around.Length; i++)
            {
                Vector3D s = Surface(planet, around[i]);
                if (!Dry(planet, s) || !SurfaceFlat(planet, s)) return false;
            }
            return true;
        }

        private static bool Dry(MyPlanet planet, Vector3D surfacePoint)
        {
            if (LiquidDepth == null) return true;
            float? d;
            try { d = LiquidDepth(planet, surfacePoint); } catch { return true; }
            return !d.HasValue || d.Value >= 0f;
        }

        /// <summary>Any unit vector at right angles to v.</summary>
        public static Vector3D Perpendicular(Vector3D v)
        {
            Vector3D axis = Math.Abs(v.Y) < 0.9 ? Vector3D.Up : Vector3D.Right;
            return Vector3D.Normalize(Vector3D.Cross(v, axis));
        }
    }
}
