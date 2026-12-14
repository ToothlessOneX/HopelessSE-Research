using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using Sandbox.Game.Entities;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace ProceduralSystemsV3
{
    /// <summary>Server-owned lifecycle for the first, single-system v3 build.</summary>
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public sealed class SessionComponent : MySessionComponentBase
    {
        private const int SpawnIntervalTicks = 30;
        private const int GpsIntervalTicks = 60;
        private const string GpsPrefix = "[PSV3] ";

        private readonly List<IMyPlayer> _players = new List<IMyPlayer>();
        private readonly HashSet<long> _gpsSynced = new HashSet<long>();
        private SystemLayout _layout;
        private bool _isServer;
        private bool _ready;
        private bool _failed;
        private bool _spawnComplete;
        private int _tick;
        private int _nextBody;

        public override void LoadData()
        {
            _isServer = MyAPIGateway.Multiplayer == null || MyAPIGateway.Multiplayer.IsServer;
            Log.Info("Build 0.1.0 loaded (server=" + _isServer + ")");
        }

        public override void BeforeStart()
        {
            if (!_isServer) return;
            try
            {
                bool exists;
                string reason;
                if (!WorldStorage.TryLoad(out _layout, out exists, out reason))
                {
                    _failed = true;
                    Log.Error("Refusing to replace existing world layout: " + reason + ". The saved data is untouched.");
                    return;
                }

                List<PlanetCatalogue.Entry> catalogue = PlanetCatalogue.Discover();
                if (catalogue.Count == 0)
                {
                    _failed = true;
                    Log.Error("No eligible Workshop planet definitions are loaded. Add a planet mod to the world's selected mod list.");
                    return;
                }

                if (!exists)
                {
                    if (HasAnyPlanetEntity())
                    {
                        _failed = true;
                        Log.Error("This first build requires a world without existing planets. Create an Empty World to avoid overlap.");
                        return;
                    }

                    int seed = ResolveSeed();
                    _layout = SystemGenerator.Generate(seed, catalogue);
                    WorldStorage.Save(_layout);
                    Log.Info("Generated one system from seed " + seed + " using " + catalogue.Count +
                             " eligible Workshop planet definition(s); " + _layout.Bodies.Count + " bodies in layout.");
                }
                else
                {
                    var available = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (PlanetCatalogue.Entry entry in catalogue) available.Add(entry.Subtype);
                    foreach (BodySpec body in _layout.Bodies)
                    {
                        if (!available.Contains(body.GeneratorSubtype))
                        {
                            _failed = true;
                            Log.Error("Saved layout needs planet generator '" + body.GeneratorSubtype +
                                      "', which is not eligible or loaded. Restore that planet mod; saved layout is untouched.");
                            return;
                        }

                        if (body.Spawned)
                        {
                            IMyEntity entity;
                            if (body.EntityId == 0 ||
                                !MyAPIGateway.Entities.TryGetEntityById(body.EntityId, out entity) || entity == null)
                            {
                                body.Spawned = false;
                                body.EntityId = 0;
                            }
                        }
                    }
                    Log.Info("Loaded saved one-system layout (seed " + _layout.Seed +
                             ", " + _layout.Bodies.Count + " bodies).");
                }

                _nextBody = 0;
                _ready = true;
            }
            catch (Exception ex)
            {
                _failed = true;
                Log.Error("System initialization failed; existing saved data was not deliberately replaced: " + ex);
            }
        }

        public override void UpdateBeforeSimulation()
        {
            if (!_isServer || !_ready || _failed || _layout == null) return;
            _tick++;

            if (_tick % GpsIntervalTicks == 0) SyncGps();
            if (_spawnComplete || _tick % SpawnIntervalTicks != 0) return;

            while (_nextBody < _layout.Bodies.Count && _layout.Bodies[_nextBody].Spawned)
                _nextBody++;
            if (_nextBody >= _layout.Bodies.Count)
            {
                _spawnComplete = true;
                Log.Info("System spawn complete (" + _layout.Bodies.Count + " bodies).");
                return;
            }

            BodySpec body = _layout.Bodies[_nextBody];
            string error;
            if (!PlanetSpawner.Spawn(body, out error))
            {
                _failed = true;
                Log.Error("Stopped system spawning at '" + body.Name + "': " + error +
                          ". The layout remains saved so the cause can be fixed without rerolling.");
                return;
            }

            _nextBody++;
            WorldStorage.Save(_layout);
            Log.Info("Spawned " + body.Name + " (" + _nextBody + "/" + _layout.Bodies.Count + ").");
        }

        public override void SaveData()
        {
            if (!_isServer || _layout == null) return;
            try { WorldStorage.Save(_layout); }
            catch (Exception ex) { Log.Error("Could not save the current layout: " + ex); }
        }

        protected override void UnloadData()
        {
            SaveData();
            _layout = null;
            _ready = false;
            _gpsSynced.Clear();
            _players.Clear();
        }

        private static bool HasAnyPlanetEntity()
        {
            var entities = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(entities, delegate (IMyEntity entity)
            {
                return entity is MyPlanet;
            });
            return entities.Count > 0;
        }

        private void SyncGps()
        {
            var gps = MyAPIGateway.Session != null ? MyAPIGateway.Session.GPS : null;
            if (gps == null) return;

            _players.Clear();
            try { MyAPIGateway.Players.GetPlayers(_players); }
            catch (Exception ex)
            {
                Log.Error("Could not enumerate players for GPS sync: " + ex.GetType().Name);
                return;
            }

            foreach (IMyPlayer player in _players)
            {
                if (player == null || player.IdentityId == 0 || player.SteamUserId == 0) continue;
                long identityId = player.IdentityId;
                if (_gpsSynced.Contains(identityId)) continue;

                List<IMyGps> existing;
                try { existing = gps.GetGpsList(identityId); }
                catch { continue; }
                if (existing == null) continue;

                bool complete = true;
                foreach (BodySpec body in _layout.Bodies)
                {
                    if (!body.Spawned) { complete = false; continue; }
                    string markerName = GpsPrefix + body.Name;
                    bool found = false;
                    foreach (IMyGps item in existing)
                    {
                        if (item != null && string.Equals(item.Name, markerName, StringComparison.Ordinal))
                        { found = true; break; }
                    }
                    if (found) continue;

                    try
                    {
                        string description = (body.ParentIndex >= 0 ? "Moon" : "Planet") +
                            " -- " + body.GeneratorSubtype + ", " +
                            (body.DiameterMetres / 1000f).ToString("0") + " km across";
                        IMyGps marker = gps.Create(markerName, description,
                            new Vector3D(body.X, body.Y, body.Z), true, false);
                        if (marker == null) { complete = false; continue; }
                        marker.DiscardAt = null;
                        marker.GPSColor = new Color(120, 190, 255);
                        gps.AddGps(identityId, marker);
                    }
                    catch (Exception ex)
                    {
                        complete = false;
                        Log.Error("Could not add GPS for '" + body.Name + "': " + ex.GetType().Name);
                    }
                }

                if (complete && _spawnComplete) _gpsSynced.Add(identityId);
            }
            _players.Clear();
        }

        private static int ResolveSeed()
        {
            try
            {
                if (MyAPIGateway.Session != null && MyAPIGateway.Session.SessionSettings != null &&
                    MyAPIGateway.Session.SessionSettings.ProceduralSeed != 0)
                    return MyAPIGateway.Session.SessionSettings.ProceduralSeed;
            }
            catch { }
            return unchecked((int)DateTime.UtcNow.Ticks);
        }
    }
}

