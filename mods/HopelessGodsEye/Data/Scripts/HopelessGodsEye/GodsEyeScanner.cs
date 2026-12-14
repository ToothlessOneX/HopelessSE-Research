// WHAT EVERY GOD'S EYE SCREEN SHARES: THE LIST OF THINGS IN THE WORLD.
//
// One scan a second, from the session component, for every screen at once.
// Ten screens do not walk the entity list ten times. The scan keeps the
// ENTITY references and a few facts that rarely change (kind, owner, name,
// size); each screen reads live position, velocity and heading from those
// references when it draws, so the map moves at the screen's own rate even
// though the list is a second old.
//
// "Everything" means everything this machine has. In single player and on
// the host that is the whole world. A multiplayer client only has what the
// server streams to it (its sync distance), and nothing a mod does on the
// client can change that.
using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessGodsEye
{
    public class Tracked
    {
        public IMyEntity Entity;
        public ContactKind Kind;
        public long OwnerId;
        public string Name = "";
        public double Radius;
        public double Atmosphere;
        public bool Large;
    }

    public static class Scanner
    {
        public static readonly List<Tracked> Items = new List<Tracked>();
        /// <summary>Goes up by one per completed scan. Screens compare it to
        /// know when to refresh what they cache.</summary>
        public static int Version { get; private set; }
        public static int LastEntityCount { get; private set; }
        public static double LastScanMs { get; private set; }
        public static bool Capped { get; private set; }
        public static int Grids, Groups, Characters, Planets, Asteroids;

        /// <summary>A hard ceiling, so a world with thousands of wrecks cannot make
        /// one scan cost a frame. Asteroids count too.</summary>
        public const int MaxItems = 3000;

        static readonly HashSet<IMyEntity> s_ents = new HashSet<IMyEntity>();
        static readonly List<IMyCubeGrid> s_group = new List<IMyCubeGrid>();
        static readonly HashSet<long> s_seen = new HashSet<long>();
        static readonly List<IMyPlayer> s_players = new List<IMyPlayer>();
        static readonly Dictionary<long, long> s_charIdentity = new Dictionary<long, long>();
        static bool s_groupsFailed;

        public static void Scan()
        {
            DateTime t0 = DateTime.UtcNow;
            Items.Clear();
            s_seen.Clear();
            s_charIdentity.Clear();
            Capped = false;
            Grids = Groups = Characters = Planets = Asteroids = 0;

            // Which character belongs to which player, so a person gets their
            // faction colour and an NPC does not borrow one.
            s_players.Clear();
            MyAPIGateway.Players.GetPlayers(s_players);
            for (int i = 0; i < s_players.Count; i++)
            {
                var p = s_players[i];
                if (p == null || p.Character == null) continue;
                s_charIdentity[p.Character.EntityId] = p.IdentityId;
            }
            s_players.Clear();

            s_ents.Clear();
            MyAPIGateway.Entities.GetEntities(s_ents);
            LastEntityCount = s_ents.Count;

            foreach (var e in s_ents)
            {
                if (e == null || e.MarkedForClose || e.Closed) continue;
                if (Items.Count >= MaxItems) { Capped = true; break; }

                var grid = e as IMyCubeGrid;
                if (grid != null) { AddGrid(grid); continue; }

                var ch = e as IMyCharacter;
                if (ch != null)
                {
                    if (ch.IsDead) continue;
                    long id;
                    s_charIdentity.TryGetValue(ch.EntityId, out id);
                    Items.Add(new Tracked
                    {
                        Entity = ch, Kind = ContactKind.Character, OwnerId = id,
                        Name = ch.DisplayName ?? "character"
                    });
                    Characters++;
                    continue;
                }

                // MyPlanet, not an interface: the ModAPI interfaces do not expose
                // the radii, and the concrete type is whitelisted (HE and the
                // System Map both read it this way).
                var planet = e as MyPlanet;
                if (planet != null)
                {
                    Items.Add(new Tracked
                    {
                        Entity = planet, Kind = ContactKind.Planet, Name = PlanetName(planet),
                        Radius = planet.AverageRadius,
                        Atmosphere = planet.HasAtmosphere ? planet.AtmosphereRadius : 0
                    });
                    Planets++;
                    continue;
                }

                var vox = e as IMyVoxelBase;
                if (vox != null)
                {
                    // The box is the asteroid's STORAGE, which the rock does not
                    // fill. 0.6 of the smallest half-extent is a guess at the
                    // rock's size; it only sets the dot's size on the map.
                    var bb = vox.PositionComp.WorldAABB;
                    Vector3D half = bb.HalfExtents;
                    double r = Math.Min(half.X, Math.Min(half.Y, half.Z)) * 0.6;
                    Items.Add(new Tracked { Entity = vox, Kind = ContactKind.Asteroid, Radius = r });
                    Asteroids++;
                }
            }
            s_ents.Clear();

            Version++;
            LastScanMs = (DateTime.UtcNow - t0).TotalMilliseconds;
        }

        /// <summary>
        /// One contact per CONSTRUCT, not per grid: a ship with rotors and
        /// pistons is several grids, and drawing each would put three arrows
        /// on one ship. The largest grid by bounding box speaks for the group.
        /// </summary>
        static void AddGrid(IMyCubeGrid grid)
        {
            if (grid.Physics == null) return;           // projections and other ghosts
            if (s_seen.Contains(grid.EntityId)) return;

            s_group.Clear();
            if (!s_groupsFailed)
            {
                try { MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, s_group); }
                catch (Exception ex)
                {
                    s_groupsFailed = true;
                    s_group.Clear();
                    Credit.Log("grid groups unavailable, each grid will show separately: " + ex.Message);
                }
            }
            if (s_group.Count == 0) s_group.Add(grid);

            IMyCubeGrid best = grid;
            double bestV = -1;
            bool anyStatic = false;
            for (int i = 0; i < s_group.Count; i++)
            {
                var g = s_group[i];
                if (g == null) continue;
                s_seen.Add(g.EntityId);
                if (g.IsStatic) anyStatic = true;
                Vector3 sz = g.LocalAABB.Size;
                double v = (double)sz.X * sz.Y * sz.Z;
                if (v > bestV) { bestV = v; best = g; }
            }
            Grids += s_group.Count;
            Groups++;

            long owner = 0;
            if (best.BigOwners != null && best.BigOwners.Count > 0) owner = best.BigOwners[0];

            Items.Add(new Tracked
            {
                Entity = best,
                // One static grid pins the whole construct: a ship on a rotor of a base is part of the base.
                Kind = anyStatic ? ContactKind.Station : ContactKind.Ship,
                OwnerId = owner,
                Name = best.CustomName ?? best.DisplayName ?? "grid",
                Radius = best.LocalAABB.HalfExtents.Length(),
                Large = best.GridSizeEnum == MyCubeSize.Large
            });
        }

        static readonly List<IMyCubeGrid> s_homeMech = new List<IMyCubeGrid>(), s_homePhys = new List<IMyCubeGrid>();
        static readonly HashSet<long> s_homeIds = new HashSet<long>();
        public static int HomeChecks;

        /// <summary>
        /// What the screen stands on. Its construct (grids joined by rotors, pistons,
        /// hinges) is a BASE when any of its grids is static, else a SHIP. A ship is
        /// DOCKED when connectors or landing gear lock it to another construct (the
        /// game's Physical grid group); that construct's name, a base first.
        /// Returns a one-line description for the log.
        /// </summary>
        public static string HomeOf(IMyCubeGrid grid, EyeWorld w)
        {
            w.Home = HomeKind.Unknown; w.HomeName = ""; w.DockedTo = ""; w.DockedToBase = false;
            if (grid == null) return "no grid";
            HomeChecks++;
            s_homeMech.Clear(); s_homeIds.Clear();
            try { MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, s_homeMech); } catch { }
            if (s_homeMech.Count == 0) s_homeMech.Add(grid);
            bool stat = false; IMyCubeGrid big = grid; double bv = -1; int statN = 0;
            foreach (var g in s_homeMech)
            {
                if (g == null) continue;
                s_homeIds.Add(g.EntityId);
                if (g.IsStatic) { stat = true; statN++; }
                Vector3 sz = g.LocalAABB.Size; double v = (double)sz.X * sz.Y * sz.Z;
                if (v > bv) { bv = v; big = g; }
            }
            w.Home = stat ? HomeKind.Station : HomeKind.Ship;
            w.HomeName = big.CustomName ?? big.DisplayName ?? "";
            string note = (stat ? "base" : "ship") + " '" + w.HomeName + "' (" + s_homeMech.Count + " grids, " + statN + " static)";
            if (stat) return note;
            s_homePhys.Clear();
            try { MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Physical, s_homePhys); } catch { }
            IMyCubeGrid dock = null; bool dockStatic = false; double dv = -1;
            foreach (var g in s_homePhys)
            {
                if (g == null || s_homeIds.Contains(g.EntityId)) continue;
                Vector3 sz = g.LocalAABB.Size; double v = (double)sz.X * sz.Y * sz.Z;
                // A base beats a ship; then the biggest.
                if (dock == null || (g.IsStatic && !dockStatic) || (g.IsStatic == dockStatic && v > dv)) { dock = g; dockStatic = g.IsStatic; dv = v; }
            }
            if (dock != null)
            {
                w.DockedTo = dock.CustomName ?? dock.DisplayName ?? "grid";
                w.DockedToBase = dockStatic;
                note += " docked at " + (dockStatic ? "base" : "ship") + " '" + w.DockedTo + "' (" + s_homePhys.Count + " grids locked together)";
            }
            return note;
        }

        /// <summary>The ids of every grid mechanically joined to this one, itself included.</summary>
        public static void ConstructOf(IMyCubeGrid grid, HashSet<long> into)
        {
            into.Clear();
            if (grid == null) return;
            into.Add(grid.EntityId);
            if (s_groupsFailed) return;
            s_group.Clear();
            try { MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, s_group); }
            catch { s_group.Clear(); }
            for (int i = 0; i < s_group.Count; i++) if (s_group[i] != null) into.Add(s_group[i].EntityId);
            s_group.Clear();
        }

        /// <summary>"EarthLike-1234567d120000" reads as "EarthLike" on a screen.</summary>
        public static string PlanetName(MyPlanet p)
        {
            string n = p.StorageName ?? p.DisplayName ?? "planet";
            int dash = n.IndexOf('-');
            return dash > 0 ? n.Substring(0, dash) : n;
        }

        // ---- relations ------------------------------------------------

        /// <summary>
        /// How a thing owned by 'owner' stands to 'viewer'.
        ///
        /// Faction to faction when both have one. A factionless viewer against
        /// an NPC faction goes by reputation, with the engine's own bands:
        /// below -500 is hostile, 500 and above is friendly (HE measured these
        /// in SessionComponents_Economy.sbc). Two factionless players are
        /// neutral: the map will not guess at a fight it cannot see.
        /// </summary>
        public static Relation RelationOf(long viewer, long owner)
        {
            if (owner == 0) return Relation.Unowned;
            if (owner == viewer) return Relation.Own;
            try
            {
                var factions = MyAPIGateway.Session.Factions;
                var fv = viewer != 0 ? factions.TryGetPlayerFaction(viewer) : null;
                var fo = factions.TryGetPlayerFaction(owner);

                if (fv != null && fo != null)
                {
                    if (fv.FactionId == fo.FactionId) return Relation.Friend;
                    var r = factions.GetRelationBetweenFactions(fv.FactionId, fo.FactionId);
                    if (r == MyRelationsBetweenFactions.Enemies) return Relation.Hostile;
                    if (r == MyRelationsBetweenFactions.Friends) return Relation.Friend;
                    return Relation.Neutral;
                }
                if (fo != null && viewer != 0)
                {
                    int rep = factions.GetReputationBetweenPlayerAndFaction(viewer, fo.FactionId);
                    if (rep < -500) return Relation.Hostile;
                    if (rep >= 500) return Relation.Friend;
                    return Relation.Neutral;
                }
            }
            catch (Exception) { }
            return Relation.Neutral;
        }

        public static void Forget()
        {
            Items.Clear();
            s_ents.Clear();
            s_group.Clear();
            s_seen.Clear();
            s_players.Clear();
            s_charIdentity.Clear();
            s_groupsFailed = false;
            Version = 0;
        }
    }
}
