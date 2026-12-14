using System;
using System.Collections.Generic;
using System.Text;
using System.Diagnostics;
using Sandbox.ModAPI;
using Sandbox.Game.Entities;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** HOPELESS CAVERNS, AS A MOD. ***
    ///
    /// The plugin generates caves; this carves them. That difference is forced, not chosen, and
    /// it was established by measurement rather than assumed:
    ///
    ///   Sandbox.Engine.Voxels.Planet.MyPlanetStorageProvider   DENIED (whitelist)
    ///   Sandbox.Engine.Voxels.MyStorageBase                    DENIED
    ///   HarmonyLib / System.Reflection / System.Type           DENIED
    ///   VRage.ModAPI.IMyStorage                                PROHIBITED (the in-game compiler
    ///                                                          said so; the whitelist decode
    ///                                                          wrongly said it was allowed)
    ///
    /// So there is no generation hook and no way to write voxels directly. Only shapes can be
    /// carved -- and because Branchwork is a lattice of linked nodes rather than noise, shapes
    /// are enough to reproduce the geometry exactly. See CaveSegments.cs.
    ///
    /// *** WHAT CHANGES FOR A PLAYER, HONESTLY. ***
    ///   * The plugin's caves cost nothing and exist everywhere at once. These are carved near
    ///     players, so a region has caves once someone has been there.
    ///   * Carving writes voxel deltas, so the save grows. That is the real budget and it is
    ///     unmeasured; `/caverns stats` reports what has been carved so it can be measured.
    ///   * The work is on the GAME THREAD. `System.Threading.Thread` and `Task` are both denied
    ///     to mods, so the plugin's worker threads are not available and everything here is
    ///     budgeted per tick instead. `CapsulesPerTick` is the throttle.
    ///
    /// *** WHY AUTO-REVERT IS OFF. ***
    /// `RevertShape` deletes the stored delta and hands the range back to the generator -- read
    /// out of the engine: MyOctreeStorage.DeleteRangeInternal replaces the node with a
    /// MyProviderLeaf wrapping the planet's own provider. It is a real save-size lever and it is
    /// still DEFAULTED OFF, because it cannot tell our carve from a player's. Reverting a region
    /// someone has built or mined in destroys their work. Until this mod can prove a region is
    /// untouched, the safe default is to keep the delta. `/caverns revert` exists for testing.
    ///
    /// Hopeless Engineering -- David Mulkey. Copyright (c) 2026.
    /// </summary>
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class Caverns : MySessionComponentBase
    {
        // ---- budget ------------------------------------------------------------------------
        /// <summary>Region edge in metres. Small enough to carve inside a few seconds.</summary>
        public static float RegionM = 192f;
        /// <summary>Carve regions whose centre is within this distance of a player.</summary>
        public static double CarveRadiusM = 420.0;

        /// <summary>
        /// *** CARVE WHERE HE IS GOING, NOT ALL ROUND HIM. ***
        ///
        /// The scan walks Chebyshev shells innermost-first, which is right, but WITHIN a shell
        /// the order is whatever the dz/dy/dx loops happen to produce -- so about half the
        /// frontier work lands BEHIND the player. At a measured 8.4 s per region that is half the
        /// budget spent on ground he has already left.
        ///
        /// This is ordering only. It cannot change what a region looks like, because a region's
        /// geometry is a function of position and seed; it changes which one is done first.
        /// Shell order is untouched, so the region under his feet is still carved before anything
        /// in the shell beyond it.
        /// </summary>
        public static bool AimAhead = true;

        /// <summary>
        /// How far from dead ahead still counts as ahead, as a dot product. 0.0 is the forward
        /// hemisphere; 0.35 is a cone of about 70 degrees either side, which keeps the sides fed
        /// while still refusing the ground behind him.
        /// </summary>
        public static float AimDot = 0.35f;

        /// <summary>
        /// Below this speed there is no direction worth aiming at, so the symmetric order stands.
        /// Walking is about 6 m/s; this is slow enough to catch a walk and fast enough that
        /// turning on the spot does not thrash the order.
        /// </summary>
        public static double AimMinSpeedMs = 2.0;

        /// <summary>Admissions that were ahead of the player, and behind, so the aim is measurable.</summary>
        public static long AimedAhead, AimedBehind, AimIdle;
        /// <summary>
        /// Capsules carved per tick. THE throttle: raise it and the frame pays.
        ///
        /// 20 is measured, not picked. The gauge reports 376-646 capsules per 192 m region after
        /// region-clipping, so 20/tick finishes a region in roughly half a second. Before the
        /// clipping fix it was 28,362 per region -- any budget would have been wrong then.
        /// </summary>
        public static int CapsulesPerTick = 20;
        /// <summary>Ticks to wait after load before touching anything. Never carve at load.</summary>
        public static int SettleTicks = 300;

        public static CaveParams Params = new CaveParams();

        /// <summary>
        /// Which generator carves. False = the plugin's branchwork (the owner's look).
        ///
        /// EVERY CONSUMER FOLLOWS THIS, not just the carve. Replacing a generator and leaving a
        /// consumer pointed at the old one has now happened three times in this mod -- `find`,
        /// then the paint and furnishing, then the flora -- so the light model and `find` are
        /// switched here with the carve rather than independently.
        /// </summary>
        /// *** THE CONDUIT NETWORK IS NOW THE CARVER. ***
        ///
        /// Owner, 2026-10-11: *"this is what I meant to switch to ages ago and forgot about.
        /// Switch it for me"*.
        ///
        /// Why it is the right carver and not merely a faster one: the march SEARCHES a
        /// volume to find where the cave is (96^3 = 884,736 samples for one region at 2 m).
        /// A routed network already knows -- measured mean 14.4 carve operations per region
        /// against the march's 510-815 at 4 m, a 35-60x reduction -- and the geometry is
        /// better rather than worse, because a passage starts at a sink, ends at a spring,
        /// stays in soluble rock, follows a bedding parting and bends at a measured joint
        /// angle.
        ///
        /// **IT IS A DIFFERENT GENERATOR, NOT AN OPTIMISATION.** The switch message in this
        /// file has always called branchwork "your tuned look", and that is accurate: weeks
        /// of tuning were done against branchwork. He is starting a new save to see this,
        /// which is the only honest way to look at it -- the carve is cut-only, so flipping
        /// in an existing world would overlay conduit passages on branchwork caves and show
        /// both at once.
        ///
        /// The march remains the fallback: no network (unbuilt or failed geology) and it
        /// runs exactly as before.
        public static bool UseConduits = true;

        /// <summary>
        /// Carve the conduit network as a FIELD TERM (full detail, benches, every tuned
        /// feature) rather than as ellipsoid ops (fast, smooth tubes, no detail).
        /// </summary>
        public static bool ConduitAsField = true;

        // ================= IS FATHOM IN THE SAVE? =================
        //
        // Owner, 2026-10-11: *"we need a switch on anything that can be cut when fathom isnt in
        // the save. I believe that could save time and maybe storage"*.
        //
        // *** DETECTED, WITH A SWITCH AS AN OVERRIDE -- NOT A SWITCH HE HAS TO REMEMBER. ***
        // A handshake would have been the obvious design and it is the wrong one: Fathom sends
        // its water-table request from `LoadData`, and load order between two mods is not
        // something either can control, so a request can arrive before this mod has registered a
        // handler and be lost. The mod list has no such timing: it is a fact about the save.
        //
        // 0 = auto (detect), 1 = assume present, 2 = assume absent. Persisted, because a world
        // the owner runs without Fathom should not pay for it on every load.
        public static int ForFathom = 0;

        static int s_fathomSeen = -1;          // -1 unknown, 0 absent, 1 present

        /// <summary>
        /// Is HopelessFathom loaded in this save? Read once from `Session.Mods` and cached: it
        /// cannot change within a session.
        /// </summary>
        public static bool FathomPresent
        {
            get
            {
                if (ForFathom == 1) return true;
                if (ForFathom == 2) return false;
                if (s_fathomSeen >= 0) return s_fathomSeen == 1;
                s_fathomSeen = 0;
                try
                {
                    var mods = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.Mods;
                    if (mods != null)
                        for (int i = 0; i < mods.Count; i++)
                        {
                            string a = mods[i].Name ?? "";
                            string b = mods[i].FriendlyName ?? "";
                            if (a.IndexOf("hopelessfathom", StringComparison.OrdinalIgnoreCase) >= 0
                             || b.IndexOf("hopelessfathom", StringComparison.OrdinalIgnoreCase) >= 0)
                            { s_fathomSeen = 1; break; }
                        }
                }
                catch { s_fathomSeen = 0; }
                return s_fathomSeen == 1;
            }
        }

        /// <summary>
        /// Does anything want the water table? Fathom's presence, an explicit override, or an
        /// actual request that has already arrived -- so a detection miss still cannot strand a
        /// consumer that asks out loud.
        /// </summary>
        public static bool WantWaterTable
        { get { return FathomPresent || s_tableRequested; } }

        static bool s_tableRequested;

        /// <summary>The plugin's distance finder, migrated. Stepped under its own budget.</summary>
        readonly CaveFinder _finder = new CaveFinder();
        bool _finderGoto;
        /// <summary>Default sweep when `/caverns find` is given no radius. The plugin took one.</summary>
        public static double FindRadiusM = 2000.0;
        public static bool Enabled = true;
        public static double MaxDepthM = 1200.0;

        // ---- THE SELF-MEASURED BUDGET -----------------------------------------------------
        /// <summary>
        /// Milliseconds per tick this mod is allowed to spend carving. THE budget, and the only
        /// number here that is a judgement rather than a measurement: 1.5 ms is about 9% of a
        /// 60 fps frame.
        ///
        /// Everything else sizes itself against it. I shipped CapsulesPerTick = 20 as a guess
        /// derived from an offline carve COUNT, which says nothing about what a carve costs on
        /// the owner's machine -- and the cost is the thing that decides how much wall detail is
        /// affordable. System.Diagnostics.Stopwatch is whitelisted for mods, so the mod can
        /// simply measure itself instead of me guessing twice.
        /// </summary>
        public static double TargetMsPerTick = 1.5;
        /// <summary>Hard ceiling, so a cheap carve cannot let the queue eat the frame anyway.</summary>
        public static int MaxPerTick = 400;
        /// <summary>
        /// Scallops carved around each segment. 0 disables wall detail entirely.
        ///
        /// NOT a taste setting -- it is sized against the MEASURED carve cost below. Detail is
        /// the first thing to go when the budget is tight, because a cave with plain walls is
        /// worse than a cave with plain walls and a stuttering frame.
        /// </summary>
        public static int ScallopsPerSegment = 8;
        /// <summary>Below this many carves a second, wall detail is not attempted at all.</summary>
        public static double DetailNeedsCarvesPerSec = 400.0;

        static readonly Stopwatch _watch = new Stopwatch();
        static readonly Stopwatch _swatch = new Stopwatch();
        static double _usPerSample;     // smoothed, microseconds per density evaluation
        static long   _samplesTimed;
        /// <summary>
        /// Milliseconds a tick may spend SAMPLING the field. Separate from the carve budget
        /// because they are different costs and either can dominate: a density evaluation is
        /// the whole combined field -- twenty-odd noise samples plus a Branchwork skeleton --
        /// while a carve is a voxel operation on the engine side.
        ///
        /// Measured per region: 110,592 samples at a 4 m step. Whether that is one second or
        /// twenty is a property of the machine, so the machine decides it.
        /// </summary>
        public static double SampleMsPerTick = 1.5;
        static double _usPerCarve;      // exponentially smoothed, microseconds
        static long   _carvesTimed;
        static CavernsConfig _cfg;

        // ---- state -------------------------------------------------------------------------
        /// <summary>
        /// Region key -> highest LOD level already carved there, or -1 for "settled, never carve"
        /// (all sky, or past the depth limit). Replaces a plain done-set: with refinement a
        /// region is not finished when it has been visited once, it is finished when it has
        /// been taken to the level its distance deserves -- and that target changes as the
        /// player moves, so the ledger has to remember how far it got rather than whether it went.
        /// </summary>
        Dictionary<long, int> _level = new Dictionary<long, int>();

        /// <summary>
        /// *** ONE LEDGER PER PLANET. ***
        ///
        /// `_level`'s keys are packed REGION INDICES and nothing else -- see `Key` -- so region
        /// (3, -7, 12) on the moon and region (3, -7, 12) on the home planet were the same
        /// entry. `_planet` is reassigned without clearing anything, so flying from one body to
        /// another inherited the other one's sky rejections, depth rejections and completion
        /// marks: a region already carved on planet A would be refused on planet B as "at
        /// target", and a region that was sky on A would be refused on B as settled. Caves
        /// missing on the second planet you visit, and no log line to say why.
        ///
        /// A dictionary per `EntityId` also means coming BACK to a planet keeps its progress
        /// instead of re-carving everything, which matters now that a region is expensive.
        /// </summary>
        readonly Dictionary<long, Dictionary<long, int>> _ledgers = new Dictionary<long, Dictionary<long, int>>();
        long _ledgerFor;

        /// <summary>
        /// *** THE REGION BEING CARVED RIGHT NOW, AND WHAT IT WAS BEFORE. ***
        ///
        /// `_level[k] = VoxelDone` used to be written the instant `_voxel.Begin` returned true --
        /// before one voxel was written. A carve that then threw, or a world that unloaded
        /// mid-region, left the region marked FINAL and it was never looked at again: a
        /// half-carved cave with no way back to it, and `_rejAtTarget` counting it as a success.
        /// The mark is now made when the carve actually finishes, and put back if it does not.
        /// </summary>
        long _flightKey; int _flightWas; bool _inFlight;
        readonly List<CaveSegments.Seg> _queue = new List<CaveSegments.Seg>();
        /// <summary>
        /// Wall detail, drained only after the passage itself exists. A separate queue rather
        /// than one mixed list because order matters: scalloping a wall that has not been carved
        /// yet puts dishes in solid rock.
        /// </summary>
        readonly List<CaveSegments.Seg> _detail = new List<CaveSegments.Seg>();

        /// <summary>
        /// *** POST-CARVE FILLS, ON THEIR OWN LIST, DRAINED FIRST. ***
        ///
        /// Owner, 2026-10-10: *"we need to work on the timing to allow the flora close to the
        /// mouth to spawn because as it currently sits the additive features will never trigger
        /// because the carve is continuous."* Correct, and I caused it an hour earlier.
        ///
        /// Making every cut drain before every fill fixed scallops deleting flora and created a
        /// starvation: `Spend` takes at most `CapsulesPerTick` (20) operations a tick, and with
        /// `_queue` and `_scallops` ahead of `_detail`, flora only moves when BOTH cut lists are
        /// empty. While the player keeps walking, new regions keep being admitted and the march
        /// keeps producing cuts, so they are never both empty and the fills sit there forever.
        ///
        /// The two rules are not actually in conflict, because they are about different scopes:
        ///   * cuts must precede fills WITHIN A REGION -- that is what protects a plant;
        ///   * a DIFFERENT region's cuts must never starve a finished region's plants.
        ///
        /// Everything on this list comes from `VoxelCarve`'s grow phase, which only runs once its
        /// region's carve is final and the region is sealed with `VoxelDone`. So nothing on this
        /// list has a pending cut of its own anywhere, and it is safe to drain ahead of the far
        /// path's cuts. `_detail` keeps the march's per-segment furnishing, which IS same-region
        /// as the cuts in `_queue` and therefore stays behind the barrier.
        /// </summary>
        readonly List<CaveSegments.Seg> _grow = new List<CaveSegments.Seg>();
        /// <summary>
        /// Scallops, kept SEPARATE from the features above, because measurement showed they are
        /// 84% of all the work in a region (2,916 of 3,664) while dripstone, breakdown and vines
        /// together are 6%. One mixed queue drained in order would spend the budget on wall
        /// texture and starve the things that actually stop a cave reading as a subtracted hole.
        /// Cheap and load-bearing first; expensive and optional last.
        /// </summary>
        readonly List<CaveSegments.Seg> _scallops = new List<CaveSegments.Seg>();
        readonly List<IMyPlayer> _players = new List<IMyPlayer>();
        int _playerTurn;

        /// <summary>
        /// Last seen position per player, for the travel direction. Deliberately NOT
        /// `Controller.ControlledEntity.Physics.LinearVelocity`: a character's physics body is
        /// null for a tick around a respawn or a seat change, and reading it unguarded is exactly
        /// the dereference that crashed the game on 2026-10-10 -- from the ENGINE's side, in
        /// `MySectorWeatherComponent.ApplyParticle`. A position delta needs no physics at all.
        /// </summary>
        readonly Dictionary<long, Vector3D> _lastSeen = new Dictionary<long, Vector3D>();        // whose frontier the scan starts from this tick -- see the note below
        MyPlanet _planet;
        SurfaceGrid _surf;

        /// <summary>
        /// This planet's geology and hydrology, built a slice per tick. See `PlanetGeology`.
        /// </summary>
        PlanetGeology _geo;
        bool _geoPublished;
        readonly List<ConduitIndex.Op> _ops = new List<ConduitIndex.Op>();
        readonly List<int> _findIds = new List<int>();
        string _findEntranceWhat;
        int _findSinkCount, _findDrySpringCount;
        Vector3D _findEntranceDir;
        double _findEntranceArcM;
        int _carvedFromNetwork;
        /// <summary>Regions whose carve came from the network. `_opsEmitted` alone cannot
        /// give a mean -- it needs its own denominator, not a count of something else.</summary>
        int _regionsFromNetwork;

        /// <summary>
        /// *** THE CONTRACT WITH THE WATER MOD. ***
        ///
        /// Owner, 2026-10-08: the water mod *"needs to know what we are carving and adding in
        /// paralel and where"*, and *"fathoms water model is flawed. it needed the cave work to
        /// complete."* Both true. `Hydro.IsWetOrFlooded` tests a point against ONE water radius
        /// per direction; on land that radius is the lake or sea surface, which sits BELOW the
        /// terrain, so every void inside a hill is unconditionally dry and an underground lake
        /// cannot exist. The missing thing is not machinery -- Fathom's `Lakes` already handles
        /// many bodies at their own levels -- it is a SOURCE of underground levels. That source is
        /// the cave network, so it is published from here.
        ///
        /// Payload is `object[]`, versioned, and carries NOTHING but primitives and arrays: our
        /// structs live in our assembly and the receiving mod cannot see them.
        ///
        ///   [0] int    contract version (2)
        ///   [1] long   planet EntityId
        ///   [2] int    W           grid width
        ///   [3] int    H           grid height
        ///   [4] double minRadiusM  the radius heights are measured from
        ///   [5] double[] springGround  THE REGIONAL FIELD: the base-level GROUND elevation each
        ///                              cell drains to, metres, row-major, W*H, NORTH ROW FIRST
        ///   [6] double[] perchR        perched table radius, or 0 where there is none
        ///   [7] double damping         how much of the local relief above base level the table
        ///                              gives up, 0..1
        ///
        /// *** WHY v2 SHIPS THE REGIONAL FIELD AND NOT THE TABLE. ***
        /// v1 shipped a table baked at cell resolution, and the cells are about 740 m across. A
        /// water table is a SUBDUED REPLICA OF THE LOCAL GROUND, so a table evaluated from a
        /// 740 m average and then applied to metre-scale geometry sits above the real ground
        /// wherever the ground dips below its own cell mean -- measured at **63% of conduit
        /// segments** before this was fixed. `springGround` is a genuinely regional quantity and
        /// is happy at 740 m; the ground is not. So the consumer evaluates
        ///
        ///     table = ground - damping * (ground - springGround[cell])
        ///
        /// with ITS OWN ground, which Fathom already has as `gr = GroundRadius(p)` on the exact
        /// line that needs this. The table is then below that ground by construction and there is
        /// nothing to clamp.
        ///
        /// The cell lookup, matching `RiverFlow.LatOf`/`LonOf` exactly -- a half-cell or a sign
        /// out and the water is in the wrong valley with no symptom to debug:
        ///
        ///   lat = asin(dir.Y)                       lon = atan2(dir.Z, dir.X)
        ///   y   = floor((0.5 - lat/PI) * H)         clamped to [0, H-1]
        ///   x   = floor(((lon + PI) / (2*PI)) * W)  wrapped into [0, W-1]
        ///   cell = y * W + x
        /// </summary>
        public const long WaterTableMessageId = 0x48435754L;      // 'HCWT' -- we publish
        public const int  WaterTableContractVersion = 2;

        /// <summary>
        /// A consumer sends this to ask for a resend. Load order between two mods is not
        /// something either can control, so a consumer that started after us would otherwise miss
        /// the one broadcast and sit dry forever. Payload is ignored.
        /// </summary>
        public const long WaterTableRequestId = 0x48435752L;      // 'HCWR' -- we listen
        readonly FieldCarver _field = new FieldCarver();
        readonly VoxelCarve _voxel = new VoxelCarve();

        /// <summary>
        /// *** CARVE BY WRITING VOXELS, THE WAY THE PLUGIN DID. ***
        /// The plugin WAS the voxel generator and evaluated the field per voxel at 1 m.
        /// `FieldCarver` substituted an 8/4/2 m lattice of ellipsoid stamps for that, and every
        /// complaint about the look follows from the substitution rather than from the field.
        /// `IMyStorage.WriteRange` is Mod API and is already writing per-voxel Content in this
        /// same game through HopelessFathom, so the substitution was never necessary.
        /// False falls back to `FieldCarver`, which stays in the build per the standing rule.
        /// </summary>
        public static bool UseVoxelCarve = true;

        /// <summary>
        /// Ledger value meaning "carved at one metre, and that is final". Deliberately not a LOD
        /// level: there is nothing finer than a voxel, so this region is never revisited.
        /// </summary>
        const int VoxelDone = 9;

        /// <summary>
        /// "The coarse march has taken this region as far as it can; only a one-metre upgrade
        /// remains." NOT a LOD level and NOT a completion -- see the admission ladder. It exists
        /// so that a refused `_voxel.Begin` cannot be mistaken for a finished region.
        /// </summary>
        const int FallbackDone = 8;
        /// <summary>
        /// TRUE marches the real combined density field; FALSE runs the older skeleton path
        /// (Branchwork enumerated as capsules, plus hand-ported features).
        ///
        /// Exactly one of them may run. DensityRaw already calls Branchwork.Density, so the
        /// field CONTAINS the tree -- and Speleothems, Rubble and FloorLift are terms in it too.
        /// Running both would carve the tree twice and furnish it twice. The skeleton path is
        /// kept because the standing rule is that a new path goes beside the working one, not
        /// on top of it.
        /// </summary>
        public static bool UseField = true;
        int  _tick, _carved, _regions, _painted, _filled;

        // *** WHY A REGION WAS REFUSED, COUNTED. ***
        // The owner reported the carve doing nothing and I had no way to answer: 3,936 lines of
        // game log contained not one line from this mod, because every diagnostic it has goes to
        // CHAT, which this session cannot read. Fathom logs through MyLog and those lines come
        // back fine, so the capability was there and unused. These counters exist so "nothing is
        // carving" is a MEASUREMENT with a reason attached, not a guess.
        int _rejFar, _rejSettled, _rejSky, _rejDeep, _rejNoAnswer, _rejAtTarget, _admitted, _opsEmitted;
        /// <summary>Only SOME of a region's eight corners answered, so no verdict was recorded.
        /// Separate from `_rejNoAnswer` because the causes differ -- see the admission test.</summary>
        int _rejPartial;
        /// <summary>One-metre carves that could not be started, and regions still owed one.</summary>
        int _voxelRefused;
        /// <summary>The worst single `UpdateAfterSimulation` this session, in milliseconds.</summary>
        double _worstTickMs;
        /// <summary>The tick the current backlog started on, cleared when it drains.</summary>
        int _oldestPending;
        /// <summary>Regions still owed work, as of the last periodic line.</summary>
        int _pendingNow;
        int _lastLogTick;

        /// <summary>Into the game log, where this session can actually read it.</summary>
        /// <summary>
        /// *** HOW MUCH OF HIS WORLD IS STILL UNDER-OPENED. ***
        ///
        /// Owner, 2026-10-11: *"are you going to give my rooms back?"*
        ///
        /// The answer is yes and the reason is structural, but he should not have to take my
        /// word for it after today. A region that got the 4 m pass only sits at
        /// `PrePassLevel` (1); the one-metre pass is refused only at `VoxelDone` (9), so a
        /// coarse-only region is still admitted. And the carve only ever REMOVES, so the
        /// coarse 2.6 m spheres are a SUBSET of the true chamber -- the one-metre pass opens
        /// it out to full width when it gets there. Chambers are under-opened, not destroyed.
        ///
        /// (What is NOT recoverable is the opposite case: a narrow passage the coarse pass
        /// over-widened to 2.6 m. Nothing can tighten that. So the lasting mark of the
        /// threading mistake is over-wide crawls, not missing rooms.)
        ///
        /// This counts the ledger so he can watch `coarse` fall and `full` rise.
        /// </summary>
        string LevelReport()
        {
            int settled = 0, coarse = 0, mid = 0, full = 0, other = 0;
            try
            {
                foreach (var kv in _level)
                {
                    int v = kv.Value;
                    if (v < 0) settled++;
                    else if (v == VoxelDone) full++;
                    else if (VoxelCarve.PrePassLevel >= 0 && v == VoxelCarve.PrePassLevel) coarse++;
                    else if (v >= 0) mid++;
                    else other++;
                }
            }
            catch { }
            int live = coarse + mid + full;
            return "regions: " + full + " at FULL 1 m, " + coarse + " COARSE-ONLY (4 m, rooms still shut)"
                 + (mid > 0 ? ", " + mid + " mid-ladder" : "")
                 + ", " + settled + " settled (sky/too deep)"
                 + (live > 0 ? "  -- " + (100.0 * full / live).ToString("0") + "% opened out" : "")
                 + (other > 0 ? ", " + other + " ?" : "");
        }

        internal static void Log(string s)
        { try { MyLog.Default.WriteLineAndConsole("[HopelessCaverns] " + s); } catch { } }
        bool _hooked, _said;

        static bool IsAuthority()
        {
            // Null on single player, which IS the server. A throw also means we are it.
            try { return MyAPIGateway.Multiplayer == null || MyAPIGateway.Multiplayer.IsServer; }
            catch { return true; }
        }

        public override void LoadData()
        {
            try
            {
                if (MyAPIGateway.Utilities == null) return;   // it CAN be null here
                MyAPIGateway.Utilities.MessageEntered += OnMessage;
                MyAPIGateway.Utilities.RegisterMessageHandler(WaterTableRequestId, OnWaterTableRequest);
                // The cave-void query, for Fathom's seabed pass. Published immediately and
                // again on request: it carries only delegates, so unlike the water table it
                // needs no geology to be ready first.
                MyAPIGateway.Utilities.RegisterMessageHandler(CaveQuery.ApiRequestId, CaveQuery.OnRequest);
                CaveQuery.Publish();
                _hooked = true;
            }
            catch { }
        }

        protected override void UnloadData()
        {
            if (!_hooked) return;
            try { MyAPIGateway.Utilities.MessageEntered -= OnMessage; } catch { }
            // A handler left registered on a session that is going away is a leak the next
            // session inherits.
            try { MyAPIGateway.Utilities.UnregisterMessageHandler(WaterTableRequestId, OnWaterTableRequest); } catch { }
            try { MyAPIGateway.Utilities.UnregisterMessageHandler(CaveQuery.ApiRequestId, CaveQuery.OnRequest); } catch { }
            // The samplers hold a planet and a surface lattice. Both belong to the session
            // that is going away, and a delegate we published is still held by Fathom.
            try { CaveQuery.Forget(); } catch { }
            // Hand the light back to the engine's pool. A mod that leaks one leaks it for the
            // whole process, not just the session.
            try { Lantern.Close(); } catch { }
            _hooked = false;
        }


        /// <summary>
        /// *** PUSH THE LIVE CONFIG'S LAMP VALUES INTO THE LANTERN. ***
        /// `LampRange`, `LampCone`, `LampBrightness` and `LampGlow` have been in `CaveParams` and
        /// written by `LiveConfig.Tuned()` since the plugin, and until now **nothing read them**.
        /// The owner's tuned numbers sat in the world config doing nothing -- a config field that
        /// no code consumes is worse than one that does not exist, because it reads as working.
        ///
        /// Plugin semantics are preserved: `LampRange <= 0` means "leave the game's own 35 m
        /// alone", so it switches the lantern off rather than setting a zero-length beam. The
        /// brightness and glow terms are only applied when positive, for the same reason.
        /// </summary>
        static void ApplyLamp()
        {
            try
            {
                var p = Params;
                if (p == null) return;
                Lantern.RangeM = p.LampRange;
                Lantern.Enabled = p.LampRange > 0f;
                if (p.LampCone > 0f) Lantern.ConeDegrees = p.LampCone;
                if (p.LampBrightness > 0f) Lantern.Intensity = p.LampBrightness;
                if (p.LampGlow > 0f) Lantern.GlowM = p.LampGlow;
                if (!Lantern.Enabled) Lantern.Close();
            }
            catch (Exception e) { Log("lamp config: " + e.ToString()); }
        }

        /// <summary>
        /// *** EVERY COMMAND'S ANSWER GOES TO THE LOG AS WELL AS THE SCREEN. ***
        /// This was `ShowMessage` alone, so the output of every `/caverns` command -- scout,
        /// threads, lithology, every probe -- existed only on the owner's screen and could not be
        /// read back from here. Found 2026-10-11 when he ran `/caverns lithology` and the result
        /// was nowhere: the standing rule is that anything he is asked to run must write its
        /// result where this session can read it, and this one line was breaking it for the whole
        /// command surface. Fathom's `Say` has always done both.
        /// </summary>
        static void Say(string s)
        {
            try { Log("  -> " + s); } catch { }
            try { MyAPIGateway.Utilities.ShowMessage("caverns", s); } catch { }
        }

        void OnMessage(string msg, ref bool sendToOthers)
        {
            if (msg == null) return;
            string m = msg.Trim().ToLowerInvariant();
            if (!m.StartsWith("/caverns")) return;
            sendToOthers = false;

            if (m == "/caverns" || m == "/caverns stats") { Stats(); return; }

            if (m == "/caverns lantern" || m.StartsWith("/caverns lantern "))
            {
                var tail = m.Length > 17 ? m.Substring(17).Trim() : "";
                if (tail == "off") { Lantern.Enabled = false; Lantern.Close(); Say(Lantern.Report()); return; }
                if (tail == "on") { Lantern.Enabled = true; Say(Lantern.Report()); return; }
                if (tail.Length > 0)
                {
                    // "lantern <range> [cone] [glow]" -- range first because it is the one thing
                    // anyone actually wants to change.
                    var parts = tail.Split(' ');
                    float v;
                    if (float.TryParse(parts[0], out v) && v >= 0f)
                    {
                        Lantern.RangeM = v;
                        Lantern.Enabled = v > 0f;
                        if (parts.Length > 1 && float.TryParse(parts[1], out v)) Lantern.ConeDegrees = v;
                        if (parts.Length > 2 && float.TryParse(parts[2], out v)) Lantern.GlowM = v;
                        // mirror into Params so `/caverns save` persists it with everything else,
                        // instead of the knob living only until the world unloads
                        if (Params != null)
                        {
                            Params.LampRange = Lantern.RangeM;
                            Params.LampCone = Lantern.ConeDegrees;
                            Params.LampGlow = Lantern.GlowM;
                            Params.LampBrightness = Lantern.Intensity;
                        }
                        // AND INTO THE OVERRIDES, or the next planet preset takes them back.
                        // Mirroring into `Params` alone was enough when `Params` was what got
                        // saved; it is not enough now that the base comes from code.
                        if (_cfg != null)
                        {
                            CaveKnobs.Record(_cfg.Overrides, "LampRange", Lantern.RangeM);
                            CaveKnobs.Record(_cfg.Overrides, "LampCone", Lantern.ConeDegrees);
                            CaveKnobs.Record(_cfg.Overrides, "LampGlow", Lantern.GlowM);
                            CaveKnobs.Record(_cfg.Overrides, "LampBrightness", Lantern.Intensity);
                        }
                    }
                    else { Say("lantern <metres> [cone deg] [glow m] | on | off"); return; }
                }
                Say(Lantern.Report());
                return;
            }
            if (m == "/caverns find" || m.StartsWith("/caverns find ")
             || m == "/caverns goto" || m.StartsWith("/caverns goto "))
            {
                _finderGoto = m.StartsWith("/caverns goto");
                double rad = FindRadiusM;
                int sp = m.LastIndexOf(' ');
                if (sp > 0)
                {
                    double v;
                    var tail = m.Substring(sp + 1);
                    if (double.TryParse(tail, out v) && v > 0) rad = v;
                }
                if (_planet == null || _surf == null)
                { Say("no planet yet -- walk around for a few seconds first"); return; }
                if (_finder.Running) { Say(_finder.Report()); return; }

                var cen = _planet.PositionComp.GetPosition();
                Vector3D me;
                try { me = MyAPIGateway.Session.Player.GetPosition(); }
                catch { Say("no player"); return; }

                // *** ASK THE GENERATOR THAT IS ACTUALLY CARVING. ***
                //
                // `CaveFinder` sweeps the DENSITY FIELD. That is the right question while
                // branchwork carves -- the field IS branchwork -- and the wrong one the moment
                // the conduit network is switched on, because the field knows nothing about the
                // routed network and the network is then what gets carved. The old failure mode
                // of this command was a GPS marker on solid rock; this is the same mistake one
                // level up, and it would have come back the first time the owner typed
                // `/caverns conduit` and then `/caverns find`.
                //
                // The network does not need a sweep at all: it knows its own mouths, and 538/538
                // of them measured open to the sky. So ask it directly and answer in one tick.
                if (UseConduits && _geo != null && _geo.Ready)
                {
                    if (!_geo.ConduitsBuilt) { string cr0 = _geo.BuildConduitsNow(); Log(cr0); }

                    // *** NO RADIUS ON THIS PATH. ***
                    //
                    // `FindRadiusM` is 2 km, which is the right bound for `CaveFinder`: that
                    // sweeps a grid of the density field and the cost grows with the square of
                    // the radius. The network is a LIST of 1,088 known positions, so a radius
                    // buys nothing and costs everything.
                    //
                    // MEASURED 2026-10-11, owner: *"caverns find is finding no mouths"*.
                    // 1,088 mouths on a 60 km planet is one per 4.16e7 m2 -- a mean spacing of
                    // 6.4 km. Expected within the 2 km default: **0.3**. So about seventy per
                    // cent of the time there is honestly no mouth in range and the command was
                    // telling the truth in a way that reads exactly like a failure.
                    //
                    // Scanning all of them is a few hundred microseconds. Always answer with
                    // the nearest, and say how far it is.
                    if (MarkConduitMouths((Vector3)(me - cen), double.MaxValue)) return;
                    Say("the conduit network reports NO mouths at all (" 
                        + (_geo.Conduits == null ? "no network" : _geo.Conduits.Segs.Count + " segs, 0 flagged IsMouth")
                        + ") -- that is a routing fault, not a range problem.");
                    return;
                }

                _finder.Begin(Params, SeedFor(_planet), (float)_planet.AverageRadius,
                              _surf.Radius, (Vector3)(me - cen), rad, 12);
                Say("sweeping " + (rad / 1000.0).ToString("0.00") + " km for cave mouths -- "
                    + "grid " + (2 * _finder.GridN + 1) + "^2 at "
                    + _finder.Spacing.ToString("0.0") + " m. This runs over several seconds; "
                    + "/caverns find again for progress.");
                return;
            }
            if (m == "/caverns conduit")
            {
                UseConduits = !UseConduits;
                // *** THE NETWORK IS BUILT ON DEMAND NOW, AND THIS IS THE DEMAND. ***
                // Geology reaches Ready without routing the conduits, because routing them cost
                // a measured 951 ms in one tick for a carver that is off by default. Asking for
                // the conduit carver is asking for the route, so pay for it here, where the
                // owner has just typed the word and a one-second hitch is self-explanatory.
                if (UseConduits && _geo != null && _geo.Ready && !_geo.ConduitsBuilt)
                {
                    string cr = _geo.BuildConduitsNow();
                    Log(cr); Say(cr);
                }
                CaveBiome.Conduits = (UseConduits && _geo != null && _geo.Ready) ? _geo.Index : null;
                // *** CANCEL THE CARVERS BEFORE WIPING THE LEDGER. ***
                // Without this an in-flight region keeps carving with the OLD parameters and then
                // grows flora into ground that has just been unmarked and is about to be carved
                // again -- plants placed against a shape that no longer exists. Cancel drops its
                // pending sites for the same reason: they describe a carve that did not finish.
                //
                // `_detail.Clear()` below does discard flora already queued, and that is correct
                // here and only here: every region has just lost its mark, so each one is
                // re-carved and re-grown from the new parameters. The furnishing is rebuilt, not
                // lost. It is only safe BECAUSE the carve is cut-only and the grow is per region.
                AbandonFlight("carver cancelled"); _voxel.Cancel(); _field.Cancel();
                ForgetAllRegions(); _queue.Clear(); _detail.Clear(); _scallops.Clear(); _grow.Clear(); FloraProbe.Forget();
                Say("carving with " + (UseConduits
                        ? "the CONDUIT NETWORK (process-driven: sinks, springs, bedding horizons)"
                        : "the PLUGIN'S BRANCHWORK (your tuned look)")
                    + ". Regions cleared, so walk a little and it re-carves. "
                    + "Runtime only -- /caverns save writes it to the world config.");
                Log("carver switched to " + (UseConduits ? "conduit network" : "branchwork"));
                return;
            }
            if (m == "/caverns fathom" || m.StartsWith("/caverns fathom "))
            {
                string a = m.Length > 16 ? m.Substring(16).Trim() : "";
                if (a == "auto") { ForFathom = 0; s_fathomSeen = -1; }
                else if (a == "on") ForFathom = 1;
                else if (a == "off") ForFathom = 2;
                Say("fathom: " + (ForFathom == 0 ? "auto" : ForFathom == 1 ? "forced ON" : "forced OFF")
                    + " -> " + (FathomPresent ? "PRESENT" : "absent")
                    + (s_tableRequested ? " (and the table has been requested)" : ""));
                Say("   water table " + (WantWaterTable ? "WANTED" : "not wanted")
                    + "; karst column " + (_geo == null ? "no geology"
                       : _geo.KarstBuilt ? "built" : "DEFERRED (saves Karst 146 ms + Table 248 ms a load)"));
                Say("   this saves LOAD TIME and per-planet memory, not save size: the water table");
                Say("   is never persisted, and Caverns' own voxel writes are the caves either way.");
                if (a.Length == 0) Say("  usage: /caverns fathom auto | on | off");
                return;
            }
            if (m == "/caverns karst")
            {
                if (_geo == null || !_geo.Ready) { Say("karst: geology not ready yet"); return; }
                Say(_geo.BuildKarstNow());
                return;
            }
            if (m == "/caverns lithology" || m.StartsWith("/caverns lithology "))
            {
                // *** HOW MUCH OF *THIS* PLANET CAN HOLD KARST. MEASURED, NOT IMPORTED. ***
                //
                // Owner, 2026-10-11: *"2 doesnt apply because we are not working on earth. it is
                // earthlike which is not defined the same way"*. He is right. I had priced a
                // domain restriction at ~7x off the Earth figure of "about 15% of land is
                // carbonate", and an EarthLike is not Earth -- its rock is whatever `Lithology`
                // generates from a submerged tropical shelf, its own latitudes and its own sea
                // stands. The number has to come from the world, and the world already knows it.
                //
                // `Lithology` itself makes the same point about its predecessor:
                // `SolubleFraction = 0.28f` "was answerable to nothing".
                //
                // *** AND THE USEFUL FIGURE IS NOT THE SURFACE ONE. ***
                // A carve region is 192 m of rock spanning a range of depths, so it can only be
                // rejected when NO depth inside it is soluble. The surface fraction flatters the
                // saving; the "no soluble bed anywhere in the column" fraction is the one that
                // would actually let work be skipped.
                if (_geo == null || !_geo.Ready)
                { Say("lithology: geology not ready yet"); return; }
                if (_geo.Lith == null)
                {
                    // Deferred, not missing. He asked for it by name, so build it.
                    Say(_geo.BuildKarstNow());
                    if (_geo.Lith == null) { Say("lithology: the column could not be built"); return; }
                }
                if (_surf == null) { Say("lithology: no surface lattice yet"); return; }
                int n = 2048;
                string la = m.Length > 18 ? m.Substring(18).Trim() : "";
                if (la.Length > 0) { int q; if (int.TryParse(la, out q) && q >= 64 && q <= 20000) n = q; }

                var lith = _geo.Lith;
                float mean = (float)_planet.AverageRadius;
                int[] depths = new int[] { 2, 50, 150, 300, 600 };
                int[] hit = new int[depths.Length];
                int anyCol = 0, answered = 0;
                double golden = Math.PI * (3.0 - Math.Sqrt(5.0));
                for (int i = 0; i < n; i++)
                {
                    double yy = 1.0 - 2.0 * (i + 0.5) / n;
                    double rr = Math.Sqrt(Math.Max(0.0, 1.0 - yy * yy));
                    double th = golden * i;
                    var dir = new Vector3((float)(rr * Math.Cos(th)), (float)yy, (float)(rr * Math.Sin(th)));
                    float sr;
                    try { sr = _surf.Radius(dir * mean); } catch { continue; }
                    if (!(sr > 0f)) continue;            // the lattice declined; not evidence either way
                    answered++;
                    bool col = false;
                    for (int k = 0; k < depths.Length; k++)
                    {
                        bool sol;
                        try { sol = lith.IsSoluble(sr - depths[k], ref dir); } catch { continue; }
                        if (sol) { hit[k]++; col = true; }
                    }
                    if (col) anyCol++;
                }
                if (answered == 0) { Say("lithology: the surface lattice answered nothing -- cannot measure"); return; }
                Say("lithology on " + _planet.StorageName + ": " + answered + " of " + n + " directions answered");
                for (int k = 0; k < depths.Length; k++)
                    Say("   soluble at surface-" + depths[k] + " m: "
                        + (100.0 * hit[k] / answered).ToString("0.0") + "%");
                double rej = 100.0 * (answered - anyCol) / answered;
                Say("   SOLUBLE SOMEWHERE in the top 600 m: " + (100.0 * anyCol / answered).ToString("0.0") + "%");
                Say("   -> rejectable on lithology alone: " + rej.ToString("0.0") + "% of the surface"
                    + (rej > 1.0 ? "  (a " + (100.0 / Math.Max(1.0, 100.0 - rej)).ToString("0.0") + "x cut if gated)"
                                 : "  -- no saving here"));
                Say("   NOTE: only dissolution features should be gated on this. DeepShaft is a bore");
                Say("   and fractures are everywhere, so gating the whole field would delete them.");
                return;
            }
            if (m.StartsWith("/caverns floorrelief "))
            {
                // RELIEF ON UP-FACING SURFACES. 1 = as before, 0 = bare floor. Joints and
                // pockets only; strata is untouched, because it is a function of radius and
                // cannot roughen a near-horizontal surface anyway.
                float v;
                if (float.TryParse(m.Substring(21).Trim(), out v) && v >= 0f && v <= 1f)
                {
                    Params.FloorRelief = v;
                    if (_cfg != null) CaveKnobs.Record(_cfg.Overrides, "FloorRelief", v);
                    AbandonFlight("carver cancelled"); _voxel.Cancel(); _field.Cancel();
                    ForgetAllRegions(); _queue.Clear(); _detail.Clear(); _scallops.Clear(); _grow.Clear(); FloraProbe.Forget();
                    Say("floorrelief = " + v.ToString("0.00")
                        + "  (1 = as before, 0 = bare). Walls and ceilings are UNCHANGED.");
                    Say("  already-carved rock is NOT undone -- fly to fresh ground, then /caverns floor there.");
                    Say("  baseline to beat: 48.8% and 53.3% of adjacent metres were a 1 m+ climb.");
                }
                else Say("usage: /caverns floorrelief 0.30   (0..1)");
                return;
            }

            if (m.StartsWith("/caverns speleofloor "))
            {
                // THE FLOOR-SIDE DRIPSTONE BUDGET. Stalactites are untouched at any value --
                // the drama is overhead, the obstruction is underfoot, and he only objected
                // to the second one. Measured starting point, to be checked against
                // `/caverns floor`'s 48.8%-of-steps-over-1m baseline.
                float v;
                if (float.TryParse(m.Substring(21).Trim(), out v) && v >= 0f && v <= 1f)
                {
                    Params.SpeleothemFloor = v;
                    if (_cfg != null) CaveKnobs.Record(_cfg.Overrides, "SpeleothemFloor", v);
                    AbandonFlight("carver cancelled"); _voxel.Cancel(); _field.Cancel();
                    ForgetAllRegions(); _queue.Clear(); _detail.Clear(); _scallops.Clear(); _grow.Clear(); FloraProbe.Forget();
                    Say("speleofloor = " + v.ToString("0.00")
                        + " (1 = as before, 0 = bare floor). Stalactites unchanged.");
                    Say("  already-carved rock is NOT undone -- this applies to ground carved from now on,");
                    Say("  so judge it in fresh terrain and re-run /caverns floor there.");
                }
                else Say("usage: /caverns speleofloor 0.45   (0..1)");
                return;
            }

            if (m == "/caverns scan" || m.StartsWith("/caverns scan "))
            {
                // THE FULL SURFACE CENSUS. No sampling, no line of sight, no vantage point.
                string a4 = m.Length > 14 ? m.Substring(14).Trim() : "";
                int sd4 = 96;
                if (a4.Length > 0 && !int.TryParse(a4, out sd4)) sd4 = 96;
                if (_planet == null) { Say("scan: no planet bound yet"); return; }
                var pl4 = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.Player;
                if (pl4 == null || pl4.Character == null) { Say("scan: no character"); return; }
                Vector3D w4 = pl4.Character.PositionComp.GetPosition();
                Say("scan: reading every face in a " + sd4 + " m block...");
                string rp4;
                try { rp4 = RoomProbe.SurfaceScan(_planet, w4, sd4); }
                catch (Exception ex) { Caverns.Log("surfacescan THREW -- " + ex.ToString()); rp4 = "scan: threw, see log"; }
                string[] l4 = rp4.Split('\n');
                for (int li = 0; li < l4.Length; li++) Say(l4[li]);
                return;
            }

            if (m == "/caverns network")
            {
                // WHAT THE GENERATOR INTENDED. Pairs with `/caverns rooms`, which reads what
                // actually got carved, in the SAME size bands and the same H/W units.
                if (!UseConduits) { Say("network: the conduit carver is OFF (/caverns conduit)"); return; }
                if (_geo == null || !_geo.Ready) { Say("network: geology not Ready yet -- wait a moment"); return; }
                if (!_geo.ConduitsBuilt)
                {
                    Say("network: not routed yet, routing now...");
                    string br = _geo.BuildConduitsNow(); Log(br); Say(br);
                }
                string rep3;
                try
                {
                    rep3 = ConduitProbe.Report(_geo.Index,
                                               _surf == null ? null : (Func<Vector3, float>)_surf.Radius,
                                               _opsEmitted, _carvedFromNetwork > 0 ? _regionsFromNetwork : 0);
                }
                catch (Exception ex) { Caverns.Log("conduitprobe THREW -- " + ex.ToString()); rep3 = "network: threw, see log"; }
                string[] l3 = rep3.Split('\n');
                for (int li = 0; li < l3.Length; li++) Say(l3[li]);
                return;
            }

            if (m == "/caverns floor" || m.StartsWith("/caverns floor "))
            {
                // Owner, 2026-10-11: *"The only thing I would change is making things less
                // spiky especially the cave floor as it makes it hard to traverse"*. Two
                // candidate causes with different fixes; this tells them apart by
                // WAVELENGTH rather than letting me pick the one I already believe.
                string a = m.Length > 15 ? m.Substring(15).Trim() : "";
                int gn = 48;
                if (a.Length > 0 && !int.TryParse(a, out gn)) gn = 48;
                if (_planet == null) { Say("floor: no planet bound yet"); return; }
                var plr2 = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.Player;
                if (plr2 == null || plr2.Character == null) { Say("floor: no character"); return; }
                Vector3D w2 = plr2.Character.PositionComp.GetPosition();
                Say("floor: scanning a " + gn + " m grid under you...");
                string rp2;
                try { rp2 = RoomProbe.FloorScan(_planet, w2, gn); }
                catch (Exception ex) { Caverns.Log("floorscan THREW -- " + ex.ToString()); rp2 = "floor: threw, see log"; }
                string[] l2 = rp2.Split('\n');
                for (int li = 0; li < l2.Length; li++) Say(l2[li]);
                return;
            }

            if (m == "/caverns rooms" || m.StartsWith("/caverns rooms "))
            {
                // *** THE ACCEPTANCE TARGET, MEASURED IN THE WORLD HE IS STANDING IN. ***
                // Owner, 2026-10-11: *"Rooms not just connected tubes"*, and before that
                // *"The look was a product of the carve paired with my config. I don't know
                // how you will rectify that"*. He is right that the look cannot survive a
                // carve change by argument -- so it gets measured first, and the measurement
                // is of VOXELS, not of the field. Read-only; carves nothing.
                string a = m.Length > 15 ? m.Substring(15).Trim() : "";
                int ns = 2000;
                if (a.Length > 0 && !int.TryParse(a, out ns)) ns = 2000;
                if (_planet == null) { Say("rooms: no planet bound yet -- stand on or near one"); return; }
                var plr = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.Player;
                if (plr == null || plr.Character == null) { Say("rooms: no character to measure around"); return; }
                Vector3D where = plr.Character.PositionComp.GetPosition();
                Say("rooms: measuring " + ns + " voids in a " + RoomProbe.BlockM + " m block...");
                string rep;
                try { rep = RoomProbe.Run(_planet, where, ns, SeedForPlanet(_planet)); }
                catch (Exception ex) { Caverns.Log("roomprobe THREW -- " + ex.ToString()); rep = "rooms: threw, see log"; }
                string[] lines = rep.Split('\n');
                for (int li = 0; li < lines.Length; li++) Say(lines[li]);
                return;
            }

            if (m == "/caverns prepass" || m.StartsWith("/caverns prepass "))
            {
                // THE 4 m MARCH, WHICH IS THE PASS THAT DEFINES THE LOOK. `/caverns threads`
                // governs the 1 m voxel cut; this governs the march in front of it. Separate
                // switches on purpose: they are separate carvers with separate costs, and the
                // march is the one that was never measured until today.
                //
                // Like the cut's switch, a size change applies on the NEXT region -- the
                // buffers and their private samplers are built in `Begin`.
                string a = m.Length > 17 ? m.Substring(17).Trim() : "";
                if (a == "on") FieldCarver.Threaded = true;
                else if (a == "off") FieldCarver.Threaded = false;
                else if (a.StartsWith("verify ", StringComparison.OrdinalIgnoreCase))
                {
                    int n;
                    if (int.TryParse(a.Substring(7).Trim(), out n) && n >= 0 && n <= 1000000)
                    { FieldCarver.FieldCheckEvery = n; Say("verify: 1 cell in " + (n == 0 ? "OFF" : n.ToString())); }
                    else Say("  verify wants 0..1000000 (0 = off)");
                }
                else if (a.Length > 0)
                {
                    int n;
                    if (int.TryParse(a, out n) && n >= 256 && n <= 262144)
                    { FieldCarver.BatchCells = n; Say("prepass batch " + n + " cells -- applies on the NEXT region"); }
                    else Say("  batch wants 256..262144 cells");
                }
                Say("prepass march " + (FieldCarver.Threaded ? "THREADED" : "SERIAL")
                    + ", batch " + FieldCarver.BatchCells + " x" + FieldCarver.Batches
                    + ", verify 1 in " + (FieldCarver.FieldCheckEvery == 0 ? "OFF" : FieldCarver.FieldCheckEvery.ToString()));
                Say(FieldCarver.Timings());
                if (FieldCarver.ThresholdMismatches > 0)
                    Say("  *** THE PREFETCH CHANGED THE CARVE DECISION " + FieldCarver.ThresholdMismatches
                      + " TIMES. Threading was switched off by the mod. The look is NOT safe threaded. ***");
                if (a.Length == 0)
                    Say("  usage: /caverns prepass on | off | <cells> | verify <n>");
                return;
            }

            if (m == "/caverns threads" || m.StartsWith("/caverns threads "))
            {
                // THE SAME DEAL AS THE SCOUT: a toggle he can reach without a redeploy, because
                // the fallback serial cut is still in the build and must stay reachable.
                // A batch change only takes effect on the NEXT region -- the slots and their
                // private samplers are built in `Begin` -- and saying so beats him measuring a
                // number that has not applied yet.
                string a = m.Length > 17 ? m.Substring(17).Trim() : "";
                if (a == "on") VoxelCarve.Threaded = true;
                else if (a == "off") VoxelCarve.Threaded = false;
                else if (a.StartsWith("block ", StringComparison.OrdinalIgnoreCase))
                {
                    // *** WRITES ARE 24% OF THE CARVE AND EACH ONE CARRIES ONLY 512 VOXELS. ***
                    // 0.60 ms a `WriteRange` x 86,796 calls. At Block 16 each write carries 4,096
                    // voxels -- eight times fewer calls, eight times larger. It also changes the
                    // scout's verdict granularity and the whole-void shortcut, so it is a thing
                    // to MEASURE rather than to assume, which is what this knob is for.
                    int n;
                    if (int.TryParse(a.Substring(6).Trim(), out n) && n >= 2 && n <= 32)
                    { VoxelCarve.Block = n; Say("block " + n + " (" + (n*n*n) + " voxels a write) -- applies on the NEXT region"); }
                    else Say("  block wants 2..32");
                }
                else if (a.StartsWith("audit ", StringComparison.OrdinalIgnoreCase))
                {
                    int n;
                    if (int.TryParse(a.Substring(6).Trim(), out n) && n >= 0 && n <= 100000)
                    { VoxelCarve.SkipAuditEvery = n; Say("skip audit: 1 in " + (n == 0 ? "OFF" : n.ToString())); }
                }
                else if (a.Length > 0)
                {
                    int n;
                    if (int.TryParse(a, out n) && n >= 1 && n <= 64)
                    { VoxelCarve.BatchBlocks = n; Say("batch " + n + " -- applies on the NEXT region"); }
                }
                Say("threaded cut " + (VoxelCarve.Threaded ? "ON" : "OFF")
                    + ", batch " + VoxelCarve.BatchBlocks);
                Say(VoxelCarve.Breakdown());
                if (a.Length == 0)
                {
                    Say("  usage: /caverns threads on | off | <batch> | block <n> | audit <n>");
                    Say("  block " + VoxelCarve.Block + " (" + (VoxelCarve.Block*VoxelCarve.Block*VoxelCarve.Block)
                        + " voxels a write), skip audit 1 in " + VoxelCarve.SkipAuditEvery);
                }
                return;
            }
            if (m == "/caverns scout" || m.StartsWith("/caverns scout "))
            {
                // A TOGGLE HE CAN REACH WITHOUT A REDEPLOY. The scout is off by default after it
                // coincided with a weather crash that has no precedent in his logs; this is how
                // it gets tested deliberately instead of during a session he wanted to play.
                string a = m.Length > 15 ? m.Substring(15).Trim() : "";
                if (a == "on") CarveScout.Enabled = true;
                else if (a == "off") { CarveScout.Enabled = false; }
                Say("scout " + (CarveScout.Enabled ? "ON" : "OFF") + " (workers " + CarveScout.Workers + ")");
                Say(CarveScout.Report());
                if (a != "on" && a != "off") Say("  usage: /caverns scout on | off");
                return;
            }
            if (m == "/caverns climate")
            {
                // *** THE IN-GAME CHECK FOR "what kind of area is this". ***
                // The owner's complaint was grass in a snowfield. This is how he confirms the
                // answer at his own feet instead of taking a log line's word for it.
                if (_planet == null || _surf == null)
                { Say("no planet yet -- walk around for a few seconds first"); return; }
                Vector3D pw;
                try { pw = MyAPIGateway.Session.Player.GetPosition(); }
                catch { Say("no player"); return; }
                var relp = (Vector3)(pw - _planet.PositionComp.GetPosition());
                var z = _surf.ZoneAt(relp);
                CaveBiome.Ensure();
                Say("climate here: " + CaveClimate.Name(z).ToUpper()
                    + "   entrance floor " + CaveClimate.EntranceFloor(z)
                    + " / wall " + CaveClimate.EntranceWall(z)
                    + "   twilight " + CaveClimate.Twilight(z)
                    + "   dark floor " + CaveClimate.WetFloor(z) + " wet, "
                    + CaveClimate.DryFloor(z) + " dry");
                Say(_surf.ZoneReport() + "   palette: " + CaveBiome.LastReport);
                Log("/caverns climate at " + relp + " -> " + CaveClimate.Name(z)
                    + "  " + _surf.ZoneReport());
                return;
            }
            if (m == "/caverns on")  { Enabled = true;  Say("on");  return; }
            if (m == "/caverns off") { Enabled = false; Say("off"); return; }
            if (m.StartsWith("/caverns thin "))
            {
                float v;
                if (float.TryParse(m.Substring(14).Trim(), out v) && v >= 0f && v <= 1f)
                {
                    Params.Thin = v;
                    if (_cfg != null) CaveKnobs.Record(_cfg.Overrides, "Thin", v);
                    AbandonFlight("carver cancelled"); _voxel.Cancel(); _field.Cancel();
                ForgetAllRegions(); _queue.Clear(); _detail.Clear(); _scallops.Clear(); _grow.Clear(); FloraProbe.Forget(); _scallops.Clear();
                    Say("thin = " + v.ToString("0.00") + "; already-carved regions are NOT undone, "
                        + "so this applies to regions carved from now on.");
                }
                else Say("usage: /caverns thin 0.45");
                return;
            }
            if (m == "/caverns reload")
            {
                _cfg = CavernsConfig.Load();
                // *** RE-APPLY THIS PLANET'S PRESET IMMEDIATELY, NOT "NEXT TIME". ***
                // Clearing `_tunedFor` only arms `ApplyPlanetTuning`, and that is called from
                // ONE place: the branch that builds a new `PlanetGeology`. Standing on the same
                // planet, geology is not rebuilt, so the preset was never re-applied and a
                // reload left the base-plus-overrides set running with no planet tuning at all.
                _tunedFor = null;
                string gen = GenOf(_planet);
                RebuildParams(gen);
                if (!string.IsNullOrEmpty(gen)) _tunedFor = gen;
                RegionM = _cfg.RegionM; CarveRadiusM = _cfg.CarveRadiusM;
                CapsulesPerTick = _cfg.CapsulesPerTick; SettleTicks = _cfg.SettleTicks;
                MaxDepthM = _cfg.MaxDepthM;
                UseConduits = _cfg.UseConduitNetwork;
                ForFathom = _cfg.ForFathom;
                AbandonFlight("carver cancelled"); _voxel.Cancel(); _field.Cancel();
                ForgetAllRegions(); _queue.Clear(); _detail.Clear(); _scallops.Clear(); _grow.Clear(); FloraProbe.Forget(); _scallops.Clear();
                Say("config reloaded from world storage: " + CavernsConfig.FileName);
                return;
            }
            if (m == "/caverns save")
            {
                if (_cfg == null) _cfg = new CavernsConfig();
                // *** `_cfg.Caves = Params` USED TO BE HERE AND IT IS THE BUG. ***
                // `Params` is base + this planet's preset + overrides; writing it back made the
                // preset permanent and shadowed every later change to the code's defaults.
                // Only the owner's explicit overrides and the world-level scalars are saved.
                _cfg.Version = CavernsConfig.CurrentVersion;
                _cfg.MaxDepthM = MaxDepthM;
                _cfg.RegionM = RegionM; _cfg.CarveRadiusM = CarveRadiusM;
                _cfg.CapsulesPerTick = CapsulesPerTick; _cfg.SettleTicks = SettleTicks;
                _cfg.UseConduitNetwork = UseConduits;   // or the toggle is lost on the next load
                _cfg.ForFathom = ForFathom;
                CavernsConfig.Save(_cfg);
                Say("config written: " + CavernsConfig.FileName);
                return;
            }
            // The old local search, which answers a DIFFERENT question: what is within a
            // couple of regions of my feet, right now. `/caverns find` is the distance sweep.
            if (m == "/caverns here") { Find(); return; }
            if (m == "/caverns revert") { RevertHere(); return; }
            Say("/caverns [stats|on|off|conduit|thin <0..1>|reload|save|revert]");
            Say("  find [radius m]   sweep for cave mouths and GPS them   (default "
                + FindRadiusM.ToString("0") + " m)");
            Say("  goto [radius m]   the same, but mark only the nearest");
            Say("  climate          what kind of area you are standing on, and its palette");
            Say("  here              what is within a couple of regions of my feet");
            Say("  lantern [m] [cone] [glow]   helmet lamp reach (stock 35m/68deg); on|off");
        }

        void Stats()
        {
            Say("enabled=" + Enabled + " authority=" + IsAuthority()
                + " planet=" + (_planet == null ? "none" : (_planet.StorageName ?? "(unnamed)"))
                + " netcarves=" + _carvedFromNetwork
                + " " + (_geo == null ? "no geology" : _geo.Describe()));
            Say("fill: " + _filled + " (dripstone/breakdown/vines); paint: " + _painted + " ops, " + CavePaint.LastReport);
            Say("carver: " + (UseConduits ? "conduit network" : "BRANCHWORK (tuned look)")
                + "; tuning applied for '" + (_tunedFor ?? "?") + "'"
                + " Branchwork=" + Params.Branchwork.ToString("0.##")
                + " Scale=" + Params.Scale.ToString("0")
                + " BranchRadius=" + Params.BranchRadius.ToString("0.##")
                + " BranchHorizons=" + Params.BranchHorizons);
            Say("regions=" + _regions + " tracked=" + _level.Count + " capsules=" + _carved
                + " queued=" + _queue.Count + "+" + _detail.Count + "f+" + _scallops.Count + "s" + " thin=" + Params.Thin.ToString("0.00")
                + " levels=0.." + Params.MaxCarveLevel);
            Say("carve cost " + (_usPerCarve > 0 ? _usPerCarve.ToString("0") + " us each" : "not measured yet")
                + ", budget now " + CapsulesPerTick + "/tick for " + TargetMsPerTick.ToString("0.0") + " ms"
                + " (" + (_usPerCarve > 0 ? (1000000.0 / _usPerCarve).ToString("0") : "?") + " carves/s)"
                + ", timed " + _carvesTimed);
            Say(_field.Report());
            Say(LevelReport());
            Say("field cost " + (_usPerSample > 0 ? _usPerSample.ToString("0.00") + " us/sample" : "not measured")
                + ", budget " + FieldCarver.SamplesPerTick + "/tick for " + SampleMsPerTick.ToString("0.0") + " ms"
                + "; this region is " + (int)Math.Pow(Math.Ceiling(RegionM / FieldCarver.StepFor(_field.Level)), 3) + " samples");
            Say("surface grid: " + _surf.Queries + " queries, " + _surf.Misses + " terrain samples");
            Say("region=" + RegionM + "m radius=" + CarveRadiusM + "m budget=" + CapsulesPerTick + "/tick"
                + " maxDepth=" + MaxDepthM + "m");
            Say("radius=" + Params.BranchRadius + "m grow=" + Params.BranchGrow
                + " cell=" + Params.BranchCell + "m horizons=" + Params.BranchHorizons
                + " (0 = to the core)");
        }

        /// <summary>
        /// A planet-relative region key. Packed into a long so the ledger is a HashSet of
        /// primitives rather than of boxed structs -- this is checked every tick per player.
        /// 21 bits a component covers +/-1,048,576 regions, which at 192 m is far past any planet.
        /// </summary>
        static long Key(Vector3I r)
        {
            // CAST THROUGH uint BEFORE WIDENING. `(long)(r.Z & 0x1FFFFF)` sign-extends a
            // negative int, so the high bits flood the field above it and two different regions
            // hash to one key -- and half of every planet has negative coordinates, so this
            // would have mis-ledgered caves on one side of the world and nowhere else. The
            // compiler flagged it (CS0675) and the warning was right.
            return ((long)(uint)(r.X & 0x1FFFFF) << 42)
                 | ((long)(uint)(r.Y & 0x1FFFFF) << 21)
                 |  (long)(uint)(r.Z & 0x1FFFFF);
        }

        static Vector3I RegionOf(Vector3 rel)
        {
            return new Vector3I((int)Math.Floor(rel.X / RegionM),
                                (int)Math.Floor(rel.Y / RegionM),
                                (int)Math.Floor(rel.Z / RegionM));
        }

        /// <summary>
        /// Deterministic per planet. The plugin derives its seed from the generator name and the
        /// storage size; a mod cannot see the provider, so the storage NAME stands in. It is
        /// stable for the life of a world, which is the property that matters: the same region
        /// re-carved next session must produce the same caves.
        /// </summary>
        /// <summary>
        /// Hand the water table to whoever is listening. Fire and forget: the water mod may not
        /// be installed, and this mod must not care. Re-sent on a late request so load order
        /// cannot matter.
        /// </summary>
        /// <summary>A consumer asking for a resend. Cheap, idempotent, and load-order proof.</summary>
        void OnWaterTableRequest(object ignored)
        {
            // Somebody asked out loud, so the table is wanted whatever the detection concluded.
            s_tableRequested = true;
            if (_geo != null && _geo.Ready && !_geo.KarstBuilt)
            { string kr = _geo.BuildKarstNow(); Log(kr); }
            if (_geoPublished) { PublishWaterTable(); return; }
            // Not built yet: PublishWaterTable will fire on its own when the geology completes.
        }

        void PublishWaterTable()
        {
            if (_geo == null || !_geo.Ready || _geo.Table == null) return;
            try
            {
                var t = _geo.Table;
                var payload = new object[8];
                payload[0] = WaterTableContractVersion;
                payload[1] = _geo.PlanetId;
                payload[2] = t.W;
                payload[3] = t.H;
                payload[4] = _geo.MeanSurfaceR;
                payload[5] = t.RawSpringGround;
                payload[6] = t.RawPerchR;
                payload[7] = WaterTable.Damping;
                MyAPIGateway.Utilities.SendModMessage(WaterTableMessageId, payload);
                _geoPublished = true;
            }
            catch (Exception e)
            {
                try { MyAPIGateway.Utilities.ShowMessage("Caverns", "water-table publish failed: " + e.ToString()); }
                catch { }
            }
        }

        /// <summary>
        /// The same seed, for `CaveQuery`. A wrapper rather than a visibility change so
        /// every existing `SeedFor` call site stays exactly as it was.
        /// </summary>
        public static int SeedForPlanet(MyPlanet p) { return SeedFor(p); }

        static int SeedFor(MyPlanet p)
        {
            string n = p.StorageName ?? "planet";
            unchecked
            {
                int h = 17;
                for (int i = 0; i < n.Length; i++) h = h * 31 + n[i];
                return h;
            }
        }

        public override void UpdateAfterSimulation()
        {
            _tick++;
            // TIME THE WHOLE TICK, not a slice of it. Both carvers already respect their own
            // budgets; what nobody measured is the TOTAL, which is what drops a frame.
            _tickWatch.Restart();
            try { UpdateBody(); }
            finally
            {
                _tickWatch.Stop();
                double tms = _tickWatch.Elapsed.TotalMilliseconds;
                if (tms > _worstTickMs) _worstTickMs = tms;
            }
        }

        readonly Stopwatch _tickWatch = new Stopwatch();

        void UpdateBody()
        {
            if (_cfg == null)
            {
                // Loaded on the first tick rather than in LoadData, because the utilities object
                // is not reliably there yet and a config read is not worth the risk of killing
                // the component. Nothing is carved before SettleTicks anyway.
                _cfg = CavernsConfig.Load();
                RebuildParams(null);
                RegionM = _cfg.RegionM; CarveRadiusM = _cfg.CarveRadiusM;
                CapsulesPerTick = _cfg.CapsulesPerTick; SettleTicks = _cfg.SettleTicks;
                MaxDepthM = _cfg.MaxDepthM;
                UseConduits = _cfg.UseConduitNetwork;
            }
            if (!_said && _tick == SettleTicks)
            {
                _said = true;
                Say("Hopeless Caverns (mod) ready. /caverns for stats.");
            }
            // ---- THE LANTERN. CLIENT-SIDE VISUAL, SO IT RUNS BEFORE EVERY GATE BELOW. ----
            //
            // *** IT USED TO SIT FIFTY LINES FURTHER DOWN, UNDER A COMMENT CLAIMING IT RAN
            // "before any early return". IT DID NOT. *** Three returns were above it:
            //
            //   if (_tick < SettleTicks) return;          -- dark for the first five seconds
            //   if (!Enabled || !IsAuthority()) return;   -- NEVER LIT ON A MULTIPLAYER CLIENT
            //   if (_finder.Running) { ...; return; }      -- frozen in place during /caverns here
            //
            // Carving is the server's job and belongs behind the authority gate. A light on the
            // local player's head is not: a joined client is never the authority, so the lamp
            // simply did not exist for anyone but a single-player host. Single player IS the
            // authority, which is exactly why this survived testing.
            //
            // A dedicated server still gets nothing: no camera to light, no local character to
            // carry it, and `MyLights` is a render-side pool that a headless host should not be
            // touching at all.
            if (!MyAPIGateway.Utilities.IsDedicated)
            {
                try
                {
                    var _sess = MyAPIGateway.Session;
                    var _ctl = _sess != null ? _sess.ControlledObject : null;
                    Lantern.Tick(_ctl != null ? _ctl.Entity as IMyCharacter : null);
                }
                catch (Exception e) { Log("lantern tick: " + e.ToString()); }
            }

            // EVERY PROBE NEEDS A DELAY, and so does this: a carve on tick one would run against
            // a half-built world and against a planet whose radii are not yet meaningful.
            if (_tick < SettleTicks) return;
            if (!Enabled || !IsAuthority()) return;

            // The distance finder gets its own slice, before anything else spends the tick.
            // *** A SEARCH NO LONGER STOPS THE WORLD. ***
            //
            // This used to `return` from the whole update while a sweep was running, so
            // `/caverns find` suspended every carver for as long as it took -- and since the
            // sweep's own deadline was gated on successful probes (see `CaveFinder.Visited`), a
            // planet that declined its queries could run the entire grid in one tick with
            // carving stopped throughout. The sweep keeps its own small budget and the tick goes
            // on to carve with what is left.
            if (_finder.Running)
            {
                if (_finder.Step()) MarkFinderResults();
            }

            // *** THE LINE WHOSE ABSENCE MADE THIS UNDIAGNOSABLE. ***
            // At the TOP, before every early return: a queue with work in it returns at the
            // Spend() guard below, and the field march returns above that, so a log statement
            // placed at the end of this method reports only on the ticks where nothing happened.
            if (_tick - _lastLogTick >= 600)
            {
                _lastLogTick = _tick;
                // *** NAMED FOR WHAT IT IS. *** This started as "oldest pending region" and it
                // was not that: `_oldestPending` was set on the first admission ever and never
                // cleared, so it would have reported the age of the session. It is the age of
                // the CURRENT BACKLOG -- cleared whenever the backlog empties -- which is the
                // honest version of the same question and needs no per-region bookkeeping.
                _pendingNow = PendingRegions();
                if (_pendingNow == 0) _oldestPending = 0;
                Log("tick " + _tick
                    + " | geo=" + (_geo == null ? "none" : (_geo.Ready ? "ready" : _geo.State.ToString()))
                    + " idx=" + (_geo != null && _geo.Index != null ? "yes" : "NO")
                    + " field=" + (_field.Active ? "marching" : "idle")
                    + FieldCarver.Timings()
                    + " voxel=" + (_voxel.Active ? "carving" : "idle")
                    + " vx=" + _voxel.VoxelsOpened + "/" + _voxel.BlocksCarved + "b"
                    + " | admitted=" + _admitted + " ops=" + _opsEmitted
                    + " carved=" + _carved + " painted=" + _painted + " filled=" + _filled
                    + " | queue=" + _queue.Count + "/" + _detail.Count + "/" + _scallops.Count
                    + " grow=" + _grow.Count
                    + " | refused: far=" + _rejFar + " settled=" + _rejSettled
                    + " sky=" + _rejSky + " deep=" + _rejDeep
                    + " noanswer=" + _rejNoAnswer + " partial=" + _rejPartial + " attarget=" + _rejAtTarget
                    + " | tracked=" + _level.Count
                    + " | " + LevelReport()
                    + " | " + (_surf == null ? "climate: no lattice" : _surf.ZoneReport())
                    + " | surf q=" + (_surf == null ? -1L : _surf.Queries)
                    + " miss=" + (_surf == null ? -1L : _surf.Misses)
                    + " | branchwork=" + Params.Branchwork.ToString("0.00")
                    + " thin=" + Params.Thin.ToString("0.00")
                    + " regionM=" + RegionM.ToString("0") + " carveR=" + CarveRadiusM.ToString("0")
                    + " | " + VoxelCarve.Breakdown()
                    + " | aim=" + (AimAhead ? "on" : "off")
                    + " ahead=" + AimedAhead + " behind=" + AimedBehind + " idle=" + AimIdle
                    + " | " + CarveScout.Report()
                    + " | " + CaveQuery.Report()
                    + " scoutSkips=" + VoxelCarve.ScoutSkips
                    + " | worstTick=" + _worstTickMs.ToString("0.0") + "ms"
                    + " pending=" + _pendingNow
                    + " backlogAgeTicks=" + (_oldestPending > 0 ? (_tick - _oldestPending) : 0)
                    + " voxelRefused=" + _voxelRefused
                    + " blockFail=" + _voxel.Failures + " writes=" + _voxel.Writes
                    + " | paint=" + CavePaint.LastReport);
                Log(Lantern.Report());
                // Only when flora actually asked for something. With caverns flora retired this
                // would otherwise print an all-zero line every tick into the log the carve is
                // diagnosed from. A probe reporting on nothing is noise, not evidence.
                if (FloraProbe.Requested > 0) Log(FloraProbe.Report());
            }

            // ---- READ BACK WHAT WAS PLANTED, after its delay. Before any early return, or a
            // busy carve would postpone the one measurement that says whether flora exists. ----
            if (FloraProbe.Enabled && _planet != null)
            {
                try { FloraProbe.Tick(_planet, _planet.PositionComp.GetPosition(), _tick); } catch { }
            }

            // ---- the voxel carve writes storage directly, so it produces no queue work ----
            if (_voxel.Active)
            {
                // `Active` covers both phases -- the cut and then the grow -- so no second region
                // is begun until this one is carved AND furnished.
                _voxel.Step(VoxelCarve.BudgetMs, _grow);
                if (!_voxel.Active)
                {
                    // CARVED *AND* FURNISHED -- `Active` covers both phases -- so the region is
                    // genuinely final and only now earns its mark.
                    CommitFlight(VoxelDone);
                    Log(_voxel.Report());
                }
                // The plants the grow phase just emitted are Fill operations waiting in _grow.
                // Spend them in the same tick rather than returning, or a region's worth lands in
                // one lump at the end and the queue reading is meaningless in between.
                if (_grow.Count > 0 || _queue.Count > 0 || _detail.Count > 0 || _scallops.Count > 0) Spend();
                return;
            }

            // ---- the march produces work; Spend consumes it. Both in the same tick, because
            // a march that produced nothing would otherwise idle a tick before carving. ----
            // Hold the march when the carve queue is already deep -- see
            // `FieldCarver.QueueHighWater`. `Spend` below still runs in this same tick, so a
            // hold drains the backlog rather than idling.
            int pending = _queue.Count + _detail.Count + _scallops.Count + _grow.Count;
            if (_field.Active && pending >= FieldCarver.QueueHighWater) FieldCarver.MarchHeld++;
            else if (_field.Active)
            {
                _swatch.Reset(); _swatch.Start();
                int want = FieldCarver.SamplesPerTick;
                _field.Step(_queue, _detail, want);
                _swatch.Stop();
                if (want > 0)
                {
                    double us = _swatch.Elapsed.TotalMilliseconds * 1000.0 / want;
                    _usPerSample = _usPerSample <= 0 ? us : _usPerSample + (us - _usPerSample) / 16.0;
                    _samplesTimed += want;
                    if (_usPerSample > 0.01)
                    {
                        int n2 = (int)(SampleMsPerTick * 1000.0 / _usPerSample);
                        if (n2 < 50) n2 = 50;
                        if (n2 > 20000) n2 = 20000;
                        FieldCarver.SamplesPerTick += (n2 > FieldCarver.SamplesPerTick) ? 25
                                                    : (n2 < FieldCarver.SamplesPerTick ? -25 : 0);
                        if (FieldCarver.SamplesPerTick < 50) FieldCarver.SamplesPerTick = 50;
                    }
                }
            }

            if (_grow.Count > 0 || _queue.Count > 0 || _detail.Count > 0 || _scallops.Count > 0) { Spend(); return; }
            // One slice of geology per tick, under its own measured budget. Carving waits: a
            // passage routed before the water table exists would be the wrong shape, and a sink
            // placed before the drainage is eroded would be in the wrong valley.
            if (_geo != null && !_geo.Ready)
            {
                _geo.Step();
                if (_geo.State == PlanetGeology.Phase.Failed)
                {
                    Log("GEOLOGY FAILED: " + _geo.Describe());
                    Say("geology failed on this planet -- carving with the old field. " + _geo.Describe());
                    _geo = null;                  // fall back; never stall forever
                }
                else if (_geo.Ready)
                {
                    Log("GEOLOGY READY: " + _geo.Describe());
                    Log("index: " + (_geo.Index == null ? "NULL -- the conduit path cannot run"
                        : ("buckets=" + _geo.Index.Buckets + " segs=" + _geo.Index.SegCount)));
                    Say(_geo.Describe());
                    PublishWaterTable();
                }
                return;
            }

            if (_field.Active) return;        // still marching, nothing carvable yet

            if ((_tick & 31) != 0) return;         // look for new work twice a second, not 60x
            FindWork();
        }

        /// <summary>
        /// Re-apply the owner's tuned config for THIS planet's generator, then let the world's
        /// own config file override on top. Order matters: tuned base, then the generator rule,
        /// then anything he has explicitly set for this world.
        /// </summary>
        string _tunedFor;

        /// <summary>
        /// *** WHAT THE PLAYER FEELS, NOT WHAT THE AVERAGE SAYS. ***
        ///
        /// Every throughput figure in this mod so far has been a mean -- evaluations a second,
        /// seconds a region -- and a mean cannot say that one tick took 90 ms, or that a region
        /// admitted four minutes ago is still unfinished. Those are the two things a player
        /// actually notices. Both are in the periodic line now, with the refused one-metre
        /// starts and the failed blocks beside them.
        ///
        /// Regions still owed work on the CURRENT planet: looked at, not settled, not finished.
        /// </summary>
        int PendingRegions()
        {
            if (_level == null) return 0;
            int n = 0;
            foreach (var kv in _level)
                if (kv.Value >= 0 && kv.Value != VoxelDone) n++;
            return n;
        }

        /// <summary>
        /// Forget the carve progress on EVERY planet, not just the one underfoot. Anything that
        /// changes the shape of the caves -- a config reload, a carver switch, a knob -- changes
        /// it on all of them, and a ledger that still remembers the old shape is how a planet
        /// you flew away from keeps caves nobody can reproduce.
        /// </summary>
        void ForgetAllRegions()
        {
            foreach (var kv in _ledgers) kv.Value.Clear();
            if (_level != null) _level.Clear();
        }

        /// <summary>Point `_level` at this planet's own ledger, creating it on first visit.</summary>
        void UseLedgerFor(MyPlanet planet)
        {
            long id = planet == null ? 0L : planet.EntityId;
            if (id == _ledgerFor && _level != null) return;
            // An in-flight carve belongs to the ledger it was begun in; it cannot be committed
            // into a different planet's book.
            AbandonFlight("planet changed");
            Dictionary<long, int> led;
            if (!_ledgers.TryGetValue(id, out led))
            {
                led = new Dictionary<long, int>();
                _ledgers[id] = led;
                Log("ledger: new region book for planet " + (planet == null ? "none" : (planet.StorageName ?? id.ToString()))
                    + " (" + _ledgers.Count + " tracked)");
            }
            _level = led; _ledgerFor = id;
        }

        /// <summary>Remember what a region was, so a carve that does not finish can be retried.</summary>
        void BeginFlight(long k, int was)
        {
            _flightKey = k; _flightWas = was; _inFlight = true;
        }

        /// <summary>The carve finished. NOW it is done.</summary>
        void CommitFlight(int level)
        {
            if (!_inFlight) return;
            _level[_flightKey] = level;
            _inFlight = false;
        }

        /// <summary>The carve did not finish. Put the region back the way it was so it retries.</summary>
        void AbandonFlight(string why)
        {
            if (!_inFlight) return;
            if (_level != null)
            {
                if (_flightWas <= -2) _level.Remove(_flightKey);
                else _level[_flightKey] = _flightWas;
            }
            _inFlight = false;
            Log("region carve abandoned (" + why + ") -- put back for a retry");
        }

        /// <summary>
        /// *** DEFAULTS -> PLANET PRESET -> THE OWNER'S OVERRIDES, IN THAT ORDER, ON A COPY. ***
        ///
        /// `Params` is a WORKING SET, rebuilt from scratch whenever any input to it changes. It
        /// is never the object the config owns, because the previous arrangement -- one shared
        /// `CaveParams` that the planet preset mutated in place and `/caverns save` then wrote
        /// back out -- meant a preset could become a saved value, and a saved value shadows
        /// every later change to the code. Both halves of that have cost a week before.
        ///
        /// `gen` null means "no planet yet": base plus overrides, so a knob is in effect from
        /// the first tick rather than from the first planet.
        /// </summary>
        void RebuildParams(string gen)
        {
            if (_cfg == null) return;
            var p = CaveKnobs.CopyOf(_cfg.Caves);
            if (p == null) p = LiveConfig.Tuned();
            if (!string.IsNullOrEmpty(gen))
            {
                LiveConfig.ApplyFor(p, gen);
                if (!LiveConfig.CavesEnabledFor(gen))
                {
                    p.Branchwork = 0f;
                    Log("tuning: caves are OFF for generator '" + gen + "' by the owner's config.");
                }
            }
            Log("config: v" + _cfg.Version + " base=code"
                + (string.IsNullOrEmpty(gen) ? " preset=none" : " preset=" + gen)
                + "  " + CaveKnobs.Apply(p, _cfg.Overrides));
            Params = p;
            ApplyLamp();
        }

        /// <summary>This planet's generator subtype, or null. One place, because two places
        /// disagreeing about which preset is in effect is how `/caverns reload` lost it.</summary>
        static string GenOf(MyPlanet planet)
        {
            if (planet == null) return null;
            try { return planet.Generator != null ? planet.Generator.Id.SubtypeName : null; }
            catch { return null; }
        }

        void ApplyPlanetTuning(MyPlanet planet)
        {
            string gen = GenOf(planet);
            if (string.IsNullOrEmpty(gen)) return;
            if (gen == _tunedFor) return;
            _tunedFor = gen;
            try
            {
                // *** ON A COPY. *** `LiveConfig.ApplyFor(Params, gen)` used to run against the
                // very object the config was loaded into, so the preset overwrote the saved
                // values in place and `/caverns save` then wrote the preset into the file.
                RebuildParams(gen);
                Log("tuning: applied '" + gen + "' -- Branchwork=" + Params.Branchwork.ToString("0.##")
                    + " Scale=" + Params.Scale.ToString("0")
                    + " BranchRadius=" + Params.BranchRadius.ToString("0.##")
                    + " BranchHorizons=" + Params.BranchHorizons
                    + " WaterTable=" + Params.WaterTable.ToString("0")
                    + "  (" + LiveConfig.BaseFieldCount + " base fields, "
                    + LiveConfig.RuleCount + " rules available)");
            }
            catch (Exception e) { Log("tuning: FAILED for '" + gen + "' -- " + e.ToString()); }
        }

        /// <summary>
        /// GPS the conduit network's own mouths within `radiusM`, nearest first. Returns false if
        /// there are none, so the caller can say so rather than marking nothing.
        ///
        /// A mouth segment is a thing the carve BREACHES, which is a stronger claim than "the
        /// field says there is a cave near here": the sweep's answer is a sample of a field, this
        /// one is the geometry that will be cut.
        /// </summary>
        bool MarkConduitMouths(Vector3 fromRel, double radiusM)
        {
            if (_geo == null || _geo.Conduits == null || _planet == null) return false;
            var segs = _geo.Conduits.Segs;
            if (segs == null || segs.Count == 0) return false;

            // TWO PARALLEL LISTS, NOT A TUPLE. `MyTuple` is not in scope here and
            // `System.Tuple`'s items are read-only, so an in-place sort cannot write them back.
            var dists = new List<double>();
            var where = new List<Vector3>();
            for (int i = 0; i < segs.Count; i++)
            {
                if (!segs[i].IsMouth) continue;
                var a = segs[i].A;
                double d = Vector3.Distance(a, fromRel);
                if (d > radiusM) continue;
                dists.Add(d); where.Add(a);
            }
            if (dists.Count == 0) return false;

            // Nearest first. An insertion sort: a few hundred mouths at most, and `Comparison<T>`
            // is of uncertain whitelist standing -- the same reason the region shells are not
            // sorted either.
            for (int i = 1; i < dists.Count; i++)
            {
                double dv = dists[i]; var pv = where[i];
                int j = i - 1;
                while (j >= 0 && dists[j] > dv)
                { dists[j + 1] = dists[j]; where[j + 1] = where[j]; j--; }
                dists[j + 1] = dv; where[j + 1] = pv;
            }

            var cen = _planet.PositionComp.GetPosition();
            for (int i = 0; i < _gps.Count; i++)
                try { MyAPIGateway.Session.GPS.RemoveLocalGps(_gps[i]); } catch { }
            _gps.Clear();

            int want = dists.Count < 12 ? dists.Count : 12;
            for (int i = 0; i < want; i++)
            {
                try
                {
                    var g = MyAPIGateway.Session.GPS.Create(
                        "Cave mouth " + (i + 1) + " (" + (dists[i] / 1000.0).ToString("0.00") + " km)",
                        "conduit network mouth", cen + (Vector3D)where[i], true, false);
                    MyAPIGateway.Session.GPS.AddLocalGps(g);
                    _gps.Add(g);
                }
                catch { }
            }
            Say(want + " conduit mouth(s) marked, nearest " + (dists[0] / 1000.0).ToString("0.00")
                + " km. Asked the NETWORK, not the density field -- the network is what carves.");
            return true;
        }

        /// <summary>GPS every mouth the sweep found, nearest first.</summary>
        void MarkFinderResults()
        {
            Say(_finder.Report());
            if (_finder.Mouths.Count == 0)
            {
                Say("nothing within " + (_finder.Radius / 1000.0).ToString("0.00")
                    + " km. Try a bigger radius: /caverns find 8000");
                return;
            }
            var cen = _planet.PositionComp.GetPosition();
            try
            {
                var list = MyAPIGateway.Session.GPS.GetGpsList(MyAPIGateway.Session.Player.IdentityId);
                for (int i = 0; i < list.Count; i++)
                    if (list[i].Name != null && list[i].Name.StartsWith("cave mouth"))
                        MyAPIGateway.Session.GPS.RemoveGps(MyAPIGateway.Session.Player.IdentityId, list[i]);
            }
            catch { }

            int n = _finderGoto ? 1 : _finder.Mouths.Count;
            for (int i = 0; i < n && i < _finder.Mouths.Count; i++)
            {
                var mo = _finder.Mouths[i];
                try
                {
                    var g = MyAPIGateway.Session.GPS.Create(
                        "cave mouth " + (i + 1) + " (" + (mo.Distance / 1000.0).ToString("0.00") + " km)",
                        mo.Hits + " surface hits",
                        cen + (Vector3D)mo.Position, true, false);
                    MyAPIGateway.Session.GPS.AddGps(MyAPIGateway.Session.Player.IdentityId, g);
                }
                catch { }
            }
            Say("marked " + n + " -- nearest " + (_finder.Mouths[0].Distance / 1000.0).ToString("0.00")
                + " km. These are sampled from the SAME field the carve uses, so a marker is a cave.");
            Log("finder: " + _finder.Mouths.Count + " mouths, nearest "
                + _finder.Mouths[0].Distance.ToString("0") + " m, radius "
                + _finder.Radius.ToString("0") + " m");
        }

        void FindWork()
        {
            _players.Clear();
            try { MyAPIGateway.Players.GetPlayers(_players); } catch { return; }

            // *** ROUND-ROBIN, BECAUSE ADMISSION RETURNS AS SOON AS IT STARTS WORK. ***
            // Scanning from index 0 every tick means player 0's frontier is always served first,
            // and since one region is carved at a time a player who keeps exploring can hold the
            // carver indefinitely while everyone else stands in solid rock. Starting the scan at
            // a rotating offset gives each player a turn. Single player is unaffected -- one
            // player, one offset -- which is why this could not have been noticed here.
            if (_players.Count > 0) _playerTurn = (_playerTurn + 1) % _players.Count;
            for (int pi = 0; pi < _players.Count; pi++)
            {
                Vector3D pos;
                int i = (pi + _playerTurn) % _players.Count;
                try { pos = _players[i].GetPosition(); } catch { continue; }

                var planet = MyGamePruningStructure.GetClosestPlanet(pos);
                if (planet == null) continue;
                if (_planet != planet || _surf == null)
                {
                    _surf = new SurfaceGrid(planet);
                    // The paint asks this for "what kind of area is this" -- see CaveClimate.Ground.
                    // Rebound with the lattice, so it can never answer for the previous planet.
                    CaveClimate.Ground = _surf.ZoneAt;
                    // And the cave-void query gets THIS lattice, not one of its own. Its own
                    // reported cave in open air; see CaveQuery.BindLive.
                    try { CaveQuery.BindLive(planet, _surf.Radius); } catch { }
                }
                _planet = planet;
                UseLedgerFor(planet);

                // A new planet needs its geology built before any of it means anything.
                if (_geo == null || _geo.PlanetId != planet.EntityId)
                {
                    _geo = new PlanetGeology(planet, SeedFor(planet));
                    // Route conduits against the SAME surface the carve cuts to. Without
                    // this the mouth is aimed with one surface and opened with another, and
                    // 18% of them came out buried -- measured, 2026-10-11.
                    if (_surf != null) _geo.Surface = new GridSurfaceProbe(_surf, (float)planet.AverageRadius);
                    _geoPublished = false;

                    // *** THIS PLANET'S OWN TUNED NUMBERS. ***
                    // The config carries 38 per-generator rules -- Mars and Pertam on one set,
                    // Moon and the volcanic worlds on a lavatube preset, Europa/Triton/Glacial
                    // on ice, RealStar with caves off. The plugin applied them by reflection,
                    // which is not whitelisted, so the mod gave EVERY planet EarthLike's
                    // numbers. LiveConfig writes them out instead, so no reflection is needed.
                    ApplyPlanetTuning(planet);
                }

                Vector3D centre = planet.PositionComp.GetPosition();
                var rel = (Vector3)(pos - centre);

                // THE TRAVEL DIRECTION, FROM WHERE HE WAS LAST TIME THIS RAN. FindWork runs twice
                // a second, so the delta is over about half a second -- long enough to be a
                // direction and short enough to follow a turn.
                Vector3 aimDir = Vector3.Zero;
                bool aimOn = false;
                try
                {
                    long pid = _players[i].IdentityId;
                    Vector3D was;
                    if (_lastSeen.TryGetValue(pid, out was))
                    {
                        Vector3D step = pos - was;
                        double moved = step.Length();
                        // Half a second at AimMinSpeedMs. A jump or a teleport gives a huge delta
                        // and still points the right way, so only the floor is checked.
                        if (AimAhead && moved > AimMinSpeedMs * 0.5)
                        {
                            aimDir = Vector3.Normalize((Vector3)step);
                            aimOn = true;
                        }
                    }
                    _lastSeen[pid] = pos;
                }
                catch { aimOn = false; }
                if (!aimOn) AimIdle++;

                // Regions near the player, admitted by the eight-corner test below. This used
                // to read "only underground ... a region whose centre is above the surface has
                // no rock in it", and that CENTRE test is long gone -- a box is not a point, and
                // a box straddling the surface is precisely where a mouth is.
                int span = (int)Math.Ceiling(CarveRadiusM / RegionM);
                var here = RegionOf(rel);

                // *** NEAREST REGION FIRST, AND THAT IS NOT A NICETY. ***
                //
                // This scanned dz, dy, dx from -span and took the FIRST admissible region, which
                // is a CORNER of the box -- about 580 m away at span 3 -- so the region the
                // player is standing in was carved last. With FieldCarver that cost a few
                // seconds and nobody noticed. At one metre a region is tens of seconds of work,
                // so corner-first means the cave under your feet is the last thing to appear and
                // the player concludes there is no cave.
                //
                // Shells of equal Chebyshev distance, innermost first. 1,372 index tests at span
                // 3, which is nothing, and no sort and no comparison delegate -- `Comparison<T>`
                // is of uncertain whitelist standing and is not worth risking for an ordering
                // this cheap to get right.
                // *** TWO PASSES OVER THE SAME SHELLS: PLACEHOLDERS FIRST, DETAIL SECOND. ***
                //
                // With a coarse pre-pass in front of the one-metre carve, a single sweep would
                // give the nearest region its four-metre pass, then immediately spend fifteen
                // seconds taking that ONE region to one metre while its twenty-six neighbours
                // were still solid rock. The player would watch one room sharpen inside a
                // mountain of nothing.
                //
                // Phase 0 admits only regions that still need their cheap pass; phase 1 admits
                // everything else. Because admission RETURNS as soon as it starts work, phase 1
                // is only reached on a tick where no region in range is still waiting for its
                // placeholder. The standing rule is that ordering cannot fix a throughput
                // deficit -- true, and this is not trying to: the throughput came from the
                // 24x cheaper pass. Ordering decides which of the two kinds of work goes first.
                // *** AHEAD FIRST, WITHIN EACH SHELL. ***
                // Two sub-passes rather than a sort: `Comparison<T>` is of uncertain whitelist
                // standing and the note above says so. `aim == 0` takes only what is ahead,
                // `aim == 1` takes the rest, so nothing is ever dropped -- only deferred.
                int aims = aimOn ? 2 : 1;
                for (int phase = 0; phase < 2; phase++)
                for (int shell = 0; shell <= span; shell++)
                for (int aim = 0; aim < aims; aim++)
                for (int dz = -span; dz <= span; dz++)
                for (int dy = -span; dy <= span; dy++)
                for (int dx = -span; dx <= span; dx++)
                {
                    int cheb = Math.Max(Math.Abs(dx), Math.Max(Math.Abs(dy), Math.Abs(dz)));
                    if (cheb != shell) continue;
                    var r = new Vector3I(here.X + dx, here.Y + dy, here.Z + dz);
                    long k = Key(r);
                    int have;
                    if (!_level.TryGetValue(k, out have)) have = -2;   // -2 = never looked
                    if (have == -1) { if (phase == 0) _rejSettled++; continue; }        // settled: sky or too deep

                    var cMin = new Vector3(r.X * RegionM, r.Y * RegionM, r.Z * RegionM);
                    var cMid = cMin + new Vector3(RegionM * 0.5f);
                    if (Vector3.Distance(cMid, rel) > CarveRadiusM) { if (phase == 0) _rejFar++; continue; }

                    // AHEAD, OR DEFERRED TO THE SECOND SUB-PASS. Shell 0 is the region he stands
                    // in -- one region, no direction -- so it is never deferred.
                    bool ahead = true;
                    if (aimOn)
                    {
                        if (shell > 0)
                        {
                            Vector3 toCell = cMid - rel;
                            float len = toCell.Length();
                            ahead = len < 1f || Vector3.Dot(toCell / len, aimDir) >= AimDot;
                        }
                        // SHELL 0 IS HIS OWN REGION and is always "ahead" -- never deferred, and
                        // emitted ONCE. Skipping the filter entirely here instead (the first
                        // version of this line) put shell 0 in BOTH sub-passes: the probe counted
                        // 44 emissions where there are 43 regions. One duplicate admission is
                        // cheap; the habit of letting a loop emit twice is not.
                        if (aim == 0 && !ahead) continue;
                        if (aim == 1 && ahead) continue;
                    }

                    // ================= THE ADMISSION TEST =================
                    //
                    // REWRITTEN, NOT RETUNED. The previous version asked ONE
                    // GetClosestSurfacePointGlobal at the region centre and used that single
                    // radius to answer three questions about a 192 m box: is it sky, is it too
                    // deep, and how deep is everything inside it. I adjusted its threshold twice
                    // -- once to let mouths through, once for the depth band -- and both times
                    // the premise stayed wrong: a box is not a point, and on a hillside the
                    // surface moves further across one region than the entire 50 m seal.
                    //
                    // This asks about the BOX. Eight corners, each against its OWN local surface
                    // through the cached grid, so the answer cannot be right in the middle and
                    // wrong at the edges.
                    //
                    //   wholly sky   -> every corner above its surface      -> skip, and settle it
                    //   wholly deep  -> every corner past the depth limit   -> skip, and settle it
                    //   anything else-> some of this box is carvable rock   -> carve it
                    //
                    // Only a box that is ENTIRELY one thing is marked done. A box that straddles
                    // is admitted, because straddling the surface is exactly where a cave mouth
                    // happens and straddling the depth limit is where the system bottoms out.
                    float dMin = float.MaxValue, dMax = float.MinValue;
                    int answers = 0;
                    for (int ci = 0; ci < 8; ci++)
                    {
                        var corner = new Vector3(
                            cMin.X + ((ci & 1) != 0 ? RegionM : 0f),
                            cMin.Y + ((ci & 2) != 0 ? RegionM : 0f),
                            cMin.Z + ((ci & 4) != 0 ? RegionM : 0f));
                        float sr = _surf.Radius(corner);
                        if (sr <= 0f) continue;               // planet declined; ignore this corner
                        answers++;
                        float dep = sr - corner.Length();     // >0 underground
                        if (dep < dMin) dMin = dep;
                        if (dep > dMax) dMax = dep;
                    }

                    // *** A PERMANENT REJECTION NEEDS ALL EIGHT ANSWERS, NOT ONE. ***
                    //
                    // This was a `bool answered` set by the FIRST corner the planet replied
                    // about, and the two rejections below then write `-1` -- settled for the rest
                    // of the session. ONE corner answering "above its surface" was enough to
                    // brand a whole 192 m box as sky while the other seven sat underground and
                    // full of cave. The box test exists precisely because a box is not a point,
                    // and it was drawing its conclusion from as little as one eighth of a box.
                    //
                    // No answers at all is "ask again later", as before. A PARTIAL answer is also
                    // "ask again later", counted separately so the log distinguishes the two --
                    // they have different causes: a planet not ready yet, against a surface query
                    // that failed along one direction.
                    if (answers == 0) { if (phase == 0) _rejNoAnswer++; continue; }
                    if (answers < 8) { if (phase == 0) _rejPartial++; continue; }

                    if (dMax <= 0f) { _level[k] = -1; if (phase == 0) _rejSky++; continue; }                       // all sky
                    if (MaxDepthM > 0 && dMin > MaxDepthM) { _level[k] = -1; if (phase == 0) _rejDeep++; continue; } // all too deep

                    // ---- WHAT LEVEL DOES THIS REGION DESERVE? ----
                    // Distance decides, exactly as the engine's own terrain LOD does: coarse on
                    // arrival so the cave EXISTS, finer while you stay near it. A region already
                    // at its target is skipped, so standing still refines rather than re-carving.
                    double dist = Vector3.Distance(cMid, rel);

                    // *** ONE METRE IS FOR WHAT YOU CAN SEE. THE REST IS THE CHEAP PATH. ***
                    //
                    // Owner, 2026-10-09: *"It stops aftercarving half the cave"*. It had not
                    // stopped -- the log said `voxel=carving` at the end -- he was standing at
                    // the frontier. Measured from that session: 54,890 field evaluations a
                    // second, 387,584 evaluations per region, so 7.1 s a region, and
                    // CarveRadiusM 420 m is 343 regions = about 40 minutes before the ground
                    // around him is finished.
                    //
                    // I nearly "fixed" this with a region-level emptiness triage. MEASURED FIRST,
                    // and it was the wrong fix: all 27 regions around the marker contain cave, so
                    // a region triage skips nothing there, and the per-block rejection is only
                    // 32% of the cost anyway (124,416 of 387,584). The volume is the cost.
                    //
                    // So one metre is spent where it can be seen, and everything further away
                    // keeps the coarse ellipsoid march -- which is the LOD structure the owner
                    // described himself: "the game already does a detail pass as the player gets
                    // close and continues to refine as you stand in the area."
                    // *** ONE MARCH LEVEL FOR EVERYONE WHEN THE ONE-METRE CARVER IS ON. ***
                    //
                    // The distance ladder -- 8 m far, 4 m middle, 2 m close -- was built for a
                    // world where the march WAS the cave. With the one-metre carver running it
                    // does two things and both are bad.
                    //
                    // It makes the cave DEPEND ON HOW YOU ARRIVED. Carving is cut-only, so the
                    // final wall is the union of every pass that ever ran there. Measured, three
                    // fixed reference regions: a region you walk up to (8 m, then 4 m, then 1 m)
                    // ends up 1.28x the true cave volume, and one you teleport into (4 m then
                    // 1 m) 1.11x -- the two differ by 16.8% OF THE CAVE VOLUME, and the teleport
                    // result is a strict subset of the walk-in one. Same seed, same region, two
                    // different caves.
                    //
                    // And the eight-metre pass is the expensive half of that difference in the
                    // only currency that matters: it keeps 10.2% of the thin walls against 44.9%
                    // for four metres at 0.65. Fins, pillars and bridges, gone before you got
                    // there, unrecoverably.
                    //
                    // So: every region gets the SAME march, at `PrePassLevel`, and the only
                    // question left is whether it has also had its one-metre pass. That makes
                    // the geometry a function of position and seed alone -- which is what
                    // "reproducible regardless of approach direction" means -- and it is why
                    // level 2 no longer appears at all: its distance band is inside the
                    // one-metre radius, so one metre runs there instead.
                    //
                    // WHAT IT COSTS: a far region is 110,592 evaluations at four metres instead
                    // of 13,824 at eight, about 2.0 s instead of 0.25 s. That is affordable
                    // precisely BECAUSE the pre-pass exists: the far field no longer has to beat
                    // the player's frontier on its own.
                    //
                    // The ladder stands unchanged when the voxel carver is off, where the march
                    // is final and the owner's 0.866 is the right trade.
                    int target = UseVoxelCarve && VoxelCarve.PrePassLevel >= 0
                               ? VoxelCarve.PrePassLevel
                               : (dist < CarveRadiusM * 0.33 ? FieldCarver.Levels - 1
                                  : dist < CarveRadiusM * 0.66 ? 1 : 0);

                    bool wantVoxel = UseVoxelCarve && dist <= VoxelCarve.RadiusM;

                    // A region inside the one-metre radius gets its cheap pass FIRST -- see
                    // `VoxelCarve.PrePassLevel`. `preDone` is false only while that is still owed.
                    bool preDone = VoxelCarve.PrePassLevel < 0 || !wantVoxel
                                 || have >= VoxelCarve.PrePassLevel;
                    bool needsPre = wantVoxel && !preDone;
                    if (phase == 0 && !needsPre) continue;    // phase 0 is placeholders only
                    if (phase == 1 && needsPre) continue;     // and phase 1 is everything else

                    // VoxelDone is its own sentinel and not a LOD level, because a one-metre
                    // carve is FINAL -- there is nothing finer to refine to. A region the coarse
                    // march already finished (have == Levels-1) must still be upgradable when the
                    // player walks into it, which a plain `have >= target` test would refuse.
                    if (wantVoxel)
                    {
                        if (have == VoxelDone) { if (phase == 1) _rejAtTarget++; continue; }
                    }
                    else
                    {
                        if (have >= target) { if (phase == 1) _rejAtTarget++; continue; }
                    }

                    // THE PRE-PASS JUMPS STRAIGHT TO ITS LEVEL. Walking the ladder 0 -> 1 would
                    // run an eight-metre march first, and eight metres is the one that removes
                    // 7.1% of the rock the fine pass wanted to keep -- permanently, because
                    // carving is cut-only.
                    // *** THE LADDER HAS A TOP, AND "THE MARCH IS DONE" IS NOT "THE CAVE IS
                    // DONE". ***
                    //
                    // Two bugs met here, and the second was my own fix for the first.
                    //
                    // The ORIGINAL: for a `wantVoxel` region the only value that closed the
                    // ledger entry was `VoxelDone`, so if the one-metre carve could not start --
                    // no voxel storage, `Begin` refusing -- `next` climbed 2, 3, 4 ... 9 while
                    // `StepFor` kept halving. Level 8 is a three-centimetre march over a 192 m
                    // region.
                    //
                    // MY FIX: cap the ladder by writing `VoxelDone`. That is worse, because it
                    // fires BEFORE `_voxel.Begin` is reached on the retry tick. One transient
                    // refusal -- the carver busy, a storage not ready -- and the region was
                    // branded finished at four metres and never looked at again. A region that
                    // has run out of MARCH levels has not run out of hope; the one-metre upgrade
                    // is exactly what it is still waiting for.
                    //
                    // So there are now two terminal marks. `FallbackDone` means "the march has
                    // taken this as far as it can; only a one-metre upgrade remains" and stays
                    // admissible while the player is close enough to want one. `VoxelDone` means
                    // finished, and only `CommitFlight` writes it, after the carve says so.
                    bool marchExhausted = !needsPre
                                       && (have == FallbackDone || have >= FieldCarver.Levels - 1);

                    int next;
                    if (needsPre) next = VoxelCarve.PrePassLevel;
                    else if (marchExhausted) next = FallbackDone;
                    else if (have < 0) next = (UseVoxelCarve && VoxelCarve.PrePassLevel >= 0)
                                             ? VoxelCarve.PrePassLevel : 0;
                    else if (have >= VoxelDone) next = VoxelDone;
                    else next = have + 1;

                    // NO EXTRA CLOSURE IS NEEDED FOR A REGION THE PLAYER HAS LEFT. I wrote one
                    // here and then traced it: it cannot be reached. A region sitting at
                    // `FallbackDone` whose player has walked away is no longer `wantVoxel`, so
                    // its gate becomes `have >= target`, and 8 is at or above every march target
                    // -- the ordinary at-target skip already covers it, and covers it
                    // REVERSIBLY, so walking back brings the one-metre upgrade with you. A guard
                    // nothing can reach is not a guard.
                    // *** THE MARK IS `next`, NOT `VoxelDone`, AND THAT DISTINCTION IS THE FIX. ***
                    //
                    // Every path below has to leave something in the ledger or the scan admits
                    // this region again next tick, forever -- a hole I put here once by making
                    // this line conditional, which left the conduit branch unmarked.
                    //
                    // But `next` is a PROGRESS level, not a completion: the region stays
                    // admissible until it reaches `VoxelDone`, so an interrupted carve is
                    // retried rather than written off. Only `CommitFlight` writes `VoxelDone`,
                    // and only after the one-metre carve says it has finished.
                    _level[k] = next;
                    if (next == 0) _regions++;
                    _admitted++;
                    if (_oldestPending == 0) _oldestPending = _tick;
                    int sd = SeedFor(planet);
                    // Every surface question below goes through the cached grid, per point.
                    // There is deliberately no region-wide surface radius any more: that single
                    // value was the broken premise behind both the missing cave mouths and a
                    // seal applied at the wrong depth across every slope on the planet.
                    Func<Vector3, float> surfaceAt = _surf.Radius;

                    // *** THE CONDUIT NETWORK IS THE CARVE INSTRUCTION LIST. ***
                    //
                    // `FieldCarver` marches the density field on a lattice -- 8 m, then 4 m, then
                    // 2 m -- to FIND where the cave is. That is the right thing when the cave is
                    // defined as a field, and the cost is proportional to VOLUME: a 192 m region
                    // at 2 m is 96^3 = 884,736 samples.
                    //
                    // A routed network is not a field. We generated every passage and know where
                    // all of them are, so there is nothing to search for. Measured: **mean 14.4
                    // carve operations per region, p50 9, max 91**, against the march's 510-815 at
                    // 4 m and up to 4,311 at L2. A 35-60x reduction, for geometry that is better
                    // rather than worse -- it starts at a sink, ends at a spring, stays in soluble
                    // rock, follows a bedding parting and bends at a measured joint angle.
                    //
                    // The march stays as the fallback, per the standing rule: no network (an
                    // unbuilt or failed geology) and it runs exactly as before.
                    // *** THE NETWORK FEEDS THE FIELD NOW, SO THE FIELD DOES THE CARVING. ***
                    //
                    // Owner: *"I want conduits style ... but with the detail we had in
                    // branchwork"*, and *"canyons, chambers, pits and avens are also cave
                    // features i want"*.
                    //
                    // The ellipsoid path carves `ConduitIndex.OpsFor` directly, which is 100x
                    // cheaper and produces a SMOOTH TUBE: it never evaluates the field, so
                    // strata, joints, pockets, canyons, chambers, pits, avens and benches all
                    // sit on the other side of a boundary the ops never cross.
                    //
                    // With `CaveSampler.ConduitOpenness` the routing IS a field term, so the
                    // ordinary voxel carve gives conduit shape AND every feature he tuned,
                    // including `CaveLedges` benches, which only `VoxelCarve` and `FieldCarver`
                    // can express because a bench is rock DECLINED, not an ellipsoid.
                    //
                    // `ConduitAsField` false falls back to the ellipsoid ops, which stay in the
                    // build as the fast path.
                    bool fromNetwork = false;
                    if (UseConduits && !ConduitAsField && _geo != null && _geo.Ready && _geo.Index != null)
                    {
                        fromNetwork = true;
                        _ops.Clear();
                        _geo.Index.OpsFor(cMin, RegionM, _ops);
                        for (int oi = 0; oi < _ops.Count; oi++)
                        {
                            var op = _ops[oi];
                            // The op's frame: `Along` is the passage axis, and the cross-section
                            // is wide-by-tall across it -- a round phreatic tube or a vadose
                            // canyon taller than wide, which is Palmer's own distinction.
                            Vector3 e1, e2;
                            // *** `tall` HAS TO MEAN TALL. ***
                            // This was `FractureSet.Tangent(ref op.Along, ...)`, whose reference
                            // axis is GLOBAL Y, and `sg.RB` below is the TALL half-axis of the
                            // cross-section. A vadose canyon is taller than it is wide, so with
                            // a global-Y frame every such passage was rolled by the angle
                            // between global Y and local up -- lying on its side near the poles
                            // and correct only near the XZ equator.
                            Vector3 upAt = op.Centre;
                            float upLen = upAt.Length();
                            upAt = upLen > 1f ? upAt / upLen : Vector3.Up;
                            FractureSet.CrossSection(ref op.Along, ref upAt, out e1, out e2);
                            var sg = new CaveSegments.Seg();
                            sg.Centre = op.Centre;
                            sg.Axis = op.Along;
                            sg.E1 = e1;
                            sg.E2 = e2;
                            sg.RA = op.Radii.X;
                            sg.RB = op.Radii.Y;
                            sg.HalfLen = op.Radii.Z;

                            // *** PAINT THE PASSAGE. ***
                            // This said `255` -- "leave the paint to CaveBiome" -- and CaveBiome
                            // never got asked, because this branch then RETURNED past every
                            // furnishing call below. The result was the only thing the mod
                            // actually carved: bare, unpainted, unfurnished grey tubes. Owner:
                            // *"I mean full work and that means paint and flora as well"*.
                            //
                            // Same question the old builder asked, at the same place: one
                            // material for the tube, from this point and the radial normal.
                            float opSR = surfaceAt(op.Centre);
                            if (opSR > 0f)
                            {
                                Vector3 nUp = Vector3.Normalize(op.Centre);
                                sg.Material = CavePaint.For(Params, sd, ref op.Centre,
                                                            ref nUp, opSR);
                            }
                            else sg.Material = 255;     // planet declined: keep Keen's paint

                            sg.IsFill = false;
                            _queue.Add(sg);
                        }
                        _carvedFromNetwork += _ops.Count;
                        _opsEmitted += _ops.Count;
                        _regionsFromNetwork++;
                    }

                    if (!fromNetwork)
                    {
                        // THE FIELD, WRITTEN INTO THE VOXELS AT ONE METRE. One pass is final --
                        // there is no coarse-then-refine, because there is nothing coarse about
                        // it -- so the region is marked at its top level immediately and will
                        // not be re-examined.
                        // The scout needs the LATTICE, not just the surface delegate, because
                        // it has to freeze it before a worker can read it. See SurfaceGrid.Frozen.
                        _voxel.Grid = _surf;
                        if (wantVoxel && preDone && !_voxel.Active
                            && _voxel.Begin(Params, sd, (float)planet.AverageRadius, surfaceAt,
                                            planet, centre, cMin, RegionM))
                        {
                            // *** NOT `_level[k] = VoxelDone` HERE. *** Not one voxel has been
                            // written yet. The mark goes on when `_voxel` reports it finished.
                            if (aimOn && shell > 0) { if (ahead) AimedAhead++; else AimedBehind++; }
                            BeginFlight(k, have);
                            // A region that `Begin` finishes outright never reaches the
                            // `_voxel.Active` branch that commits it, and with no mark on it the
                            // scan would admit it again next tick, forever. Commit it here.
                            if (!_voxel.Active) CommitFlight(VoxelDone);
                            return;
                        }

                        // A one-metre carve was wanted and could not be started. Do NOT fall
                        // through to a finer march: the region is already at its march ceiling,
                        // and `StepFor(FallbackDone)` is three centimetres. Record the refusal,
                        // leave the mark at `FallbackDone`, and come back for it.
                        if (wantVoxel && preDone && marchExhausted)
                        {
                            _voxelRefused++;
                            continue;
                        }

                        if (UseField)
                        {
                            // PLACEHOLDER OR FINAL? Whenever the one-metre carver is running at
                            // all, any march may be overtaken by it, so it is a placeholder and
                            // uses the conservative radius -- see `FieldCarver.PreRadiusFactor`.
                            // The owner's 0.866 stands for a configuration with no voxel carve,
                            // where the march IS the cave.
                            // The march needs the LATTICE to freeze, not just the delegate,
                            // for the same reason the voxel carver does.
                            FieldCarver.Grid = _surf;
                            _field.Begin(Params, sd, (float)planet.AverageRadius, surfaceAt,
                                         cMin, RegionM, next, UseVoxelCarve);
                            return;    // the march furnishes as it goes, inside FieldCarver
                        }

                        CaveSegments.Build(Params, sd, (float)planet.AverageRadius, surfaceAt,
                                           cMin, cMin + new Vector3(RegionM), _queue);
                    }

                    // Wall detail only if the measured throughput can pay for it. Until the
                    // first timing exists _usPerCarve is 0 and detail is skipped, so the mod
                    // never commits to a cost it has not yet measured.
                    int sc = ScallopsPerSegment;
                    if (_usPerCarve <= 0 || 1000000.0 / _usPerCarve < DetailNeedsCarvesPerSec) sc = 0;
                    CaveBiome.Ensure();
                    CaveFlora.EnsureMaterials();
                    float pR = (float)planet.AverageRadius;
                    for (int q = 0; q < _queue.Count; q++)
                    {
                        var sg = _queue[q];
                        if (sc > 0)
                            CaveSegments.Scallops(Params, sd, ref sg, pR, surfaceAt, sc, _scallops);

                        // ---- ROCK PUT BACK, AND THINGS GROWN ----
                        // These are cheap next to the scallops (one site test rejects ~95% of
                        // stations before any geometry) and they are what stops the result
                        // reading as a subtracted hole.
                        // FLOOR FIRST, and the order is load-bearing. Dripstone and breakdown
                        // measure the passage height to place themselves; if the floor is laid
                        // after them, a stalagmite is rooted where the floor used to be and ends
                        // up buried, and breakdown sinks into rock that was not there when it
                        // was positioned. The queue drains last-in-first-out, so adding the
                        // floor FIRST carves it LAST -- which is the wrong way round. Add it
                        // last so it is applied first.
                        CaveFeatures.Dripstone(Params, sd, ref sg, pR, CavePaint.Stone, _detail);
                        CaveFeatures.Rubble   (Params, sd, ref sg, pR, CavePaint.Stone, _detail);
                        CaveFeatures.Vines    (Params, sd, ref sg, pR, surfaceAt,
                                               CavePaint.Vine, _detail);
                        // THE SEVEN LIGHT-ZONED COMMUNITIES. Called here rather than only from
                        // FieldCarver, which is the dead path -- see CaveFeatures.Grow.
                        CaveFeatures.Grow     (Params, sd, ref sg, pR, surfaceAt, _detail);
                        // Added LAST so the LIFO queue applies it FIRST: everything above
                        // positions itself against the passage height, and all of it should be
                        // standing on the finished floor rather than on the bare tube.
                        CaveFeatures.Floor    (Params, sd, ref sg, CavePaint.Stone, _detail);
                    }
                    return;                      // one region at a time; the budget does the rest
                }
            }
        }

        /// <summary>Carve at most CapsulesPerTick of the queue. The whole throttle lives here.</summary>
        void Spend()
        {
            if (_planet == null) { _queue.Clear(); return; }
            Vector3D centre = _planet.PositionComp.GetPosition();
            _watch.Reset(); _watch.Start();
            int n = 0;
            while ((_grow.Count > 0 || _queue.Count > 0 || _detail.Count > 0 || _scallops.Count > 0) && n < CapsulesPerTick)
            {
                // *** EVERY CUT BEFORE EVERY FILL. ***
                //
                // This read: passage, then the features that furnish it, THEN wall texture --
                // `_queue`, `_detail`, `_scallops`. It reads like a sensible build order and it
                // deletes flora, because `_scallops` are CUTS. `CaveSegments.Scallops` never sets
                // `IsFill`, so it defaults false and every scallop is an
                // `OperationType.Cut`. Flora is `IsFill = true` and is seated ON the wall, which
                // is exactly where scallops bite -- so a plant placed from `_detail` was removed
                // moments later by a scallop from `_scallops`.
                //
                // Owner, 2026-10-10: *"make sure that flora addition happens after the carve and
                // is not deleted"*. Within a tick that means draining both cut lists first and
                // the fill list last. Nothing is lost by waiting: a pending fill stays in its
                // list, it is not dropped.
                // `_grow` FIRST: post-carve fills for a sealed region, which no pending cut can
                // threaten, and which would otherwise never drain while the carve continues.
                // Then the two cut lists, then the march's own same-region furnishing.
                var src = _grow.Count > 0 ? _grow
                        : (_queue.Count > 0 ? _queue
                        : (_scallops.Count > 0 ? _scallops : _detail));
                bool fromGrow = ReferenceEquals(src, _grow);
                var sg = src[src.Count - 1];
                src.RemoveAt(src.Count - 1);
                n++;
                try
                {
                    // *** AN ORIENTED TRIAXIAL ELLIPSOID, NOT A BALL. ***
                    //
                    // RequestVoxelOperationElipsoid takes three independent radii and a full
                    // transform as raw primitives -- no MyShape -- so a mod can call it, and the
                    // cross-section it carves can be wide and low, tall and narrow, or tilted.
                    // CutOutShape's sphere/capsule hands cannot do any of that, which is why the
                    // previous build could only vary the wall ALONG a passage and not around it.
                    //
                    // An ellipsoid is symmetric about each of its own axes, so only the MAGNITUDE
                    // per axis matters and the handedness of the frame cannot flip the shape.
                    Vector3D c = centre + (Vector3D)sg.Centre;
                    MatrixD m = MatrixD.CreateWorld(c, (Vector3D)sg.Axis, (Vector3D)sg.E2);
                    var radii = new Vector3(sg.RA, sg.RB, sg.HalfLen);

                    if (sg.IsFill)
                    {
                        // LAST-CHANCE CAVES-WIN, at the single point every deposit passes
                        // through. The per-feature guards above are the cheap early rejects;
                        // this is the one that cannot be bypassed by a code path I add later
                        // and forget to guard -- which is exactly how the first four deposit
                        // types ended up with one guard between them.
                        // The single point every deposit passes through, so nothing can be
                        // added later and forgotten. It protects ENTRANCES ONLY -- chokes,
                        // sumps, sediment and columns are all allowed to close a passage,
                        // because that is what real caves do.
                        // EITHER CARVER'S SAMPLER. This read `_field.Sampler` only, so once
                        // VoxelCarve became the near path the field's sampler was null and every
                        // deposit bypassed the entrance guard -- the one check that cannot be
                        // bypassed by a code path added later. VoxelCarve carries its own.
                        var guardSampler = _voxel.Sampler != null ? _voxel.Sampler : _field.Sampler;
                        if (guardSampler != null)
                        {
                            float lgt = 0f;
                            try { lgt = CaveBiome.LightNear(Params, SeedFor(_planet),
                                          ref sg.Centre, _surf.Radius(sg.Centre), _surf.Radius); }
                            catch { }
                            if (!FillGuard.Allow(Params, SeedFor(_planet), guardSampler,
                                                 ref sg.Centre,
                                                 Math.Max(sg.RA, Math.Max(sg.RB, sg.HalfLen)), lgt))
                                continue;
                        }

                        // ADDING rock: dripstone, breakdown, vines. The material argument IS the
                        // fill material, so a vine is ONE call -- no separate paint pass.
                        _planet.RequestVoxelOperationElipsoid(radii, m, sg.Material,
                                                              MyVoxelBase.OperationType.Fill);
                        _filled++;
                        // *** PROBE AT THE POINT OF THE REQUEST. ***
                        // This is a REQUEST, not a write: it returns before the voxel changes, so
                        // `_filled` counts intentions and proves nothing about the world. The
                        // probe records the seat and the material asked for and reads the voxel
                        // back later. Only `_grow` is sampled -- that list is exclusively plants.
                        if (fromGrow) FloraProbe.Expect(ref sg.Centre, sg.Material, _tick);
                        continue;
                    }

                    _planet.RequestVoxelOperationElipsoid(radii, m, 0, MyVoxelBase.OperationType.Cut);
                    _carved++;

                    // *** PAINT THE SURFACE WE JUST EXPOSED. ***
                    // Same shape, same transform, Paint instead of Cut. 255 means the game does
                    // not know that material, or the face did not need repainting -- in either
                    // case the right thing is to leave Keen's paint rather than paint nothing.
                    if (sg.Material != 255)
                    {
                        _planet.RequestVoxelOperationElipsoid(radii * 1.08f, m, sg.Material,
                                                              MyVoxelBase.OperationType.Paint);
                        _painted++;
                        n++;                     // a paint costs a carve; charge it to the budget
                    }
                }
                catch (Exception e)
                {
                    // A carve that throws disables the mod and SAYS SO, rather than throwing
                    // every tick for the rest of the session.
                    Enabled = false;
                    _queue.Clear(); _detail.Clear(); _scallops.Clear();
                    Say("carve failed, caverns disabled -- " + e.ToString());
                    return;
                }
            }

            // ---- MEASURE, THEN SIZE THE NEXT TICK'S BUDGET ----
            //
            // One batch per tick, timed as a batch: a per-carve stopwatch would cost more than
            // the thing it measures. The smoothing is a 1/16 EWMA so a single stutter -- a chunk
            // meshing, a save -- cannot collapse the budget, while a genuine change moves it
            // within a second or so.
            _watch.Stop();
            if (n > 0)
            {
                double us = _watch.Elapsed.TotalMilliseconds * 1000.0 / n;
                _usPerCarve = _usPerCarve <= 0 ? us : _usPerCarve + (us - _usPerCarve) / 16.0;
                _carvesTimed += n;

                if (_usPerCarve > 1.0)
                {
                    int want = (int)(TargetMsPerTick * 1000.0 / _usPerCarve);
                    if (want < 1) want = 1;
                    if (want > MaxPerTick) want = MaxPerTick;
                    // Move toward the target rather than snapping to it, for the same reason the
                    // average is smoothed.
                    CapsulesPerTick += (want - CapsulesPerTick) > 0 ? 1 : (want < CapsulesPerTick ? -1 : 0);
                }
            }
        }

        /// <summary>
        /// GPS the nearest carved passages, because a cave you cannot find is a cave you cannot
        /// judge. The plugin has `/caverns find` for the same reason; this is the mod's version
        /// and it has an easier job -- the plugin has to SEARCH a density field for openings,
        /// while this already knows every segment it carved.
        ///
        /// Markers are LOCAL and are replaced each call, so repeated use cannot litter a save.
        /// </summary>
        void Find()
        {
            if (_planet == null) { Say("no planet yet -- walk around for a few seconds first"); return; }
            Vector3D pos;
            try { pos = MyAPIGateway.Session.Player.GetPosition(); } catch { Say("no player"); return; }

            Vector3D centre = _planet.PositionComp.GetPosition();
            var rel = (Vector3)(pos - centre);
            int sd = SeedFor(_planet);

            // *** ASK THE NETWORK, NOT THE OLD LATTICE. ***
            //
            // This used to call `CaveSegments.Build`, which derives passages from `Branchwork`'s
            // noise lattice. Once the conduit network became the thing that gets carved, that
            // answer stopped being where any cave is -- so `find` either reported nothing or, far
            // worse, put a GPS marker on solid rock. Reported by the owner the first time he used
            // it after the change.
            var near = new List<CaveSegments.Seg>();
            float searchM = RegionM * 3f;

            if (UseConduits && _geo != null && _geo.Ready && _geo.Index != null)
            {
                _findIds.Clear();
                _geo.Index.Near(rel, searchM, _findIds);
                for (int i = 0; i < _findIds.Count; i++)
                {
                    var cs = _geo.Index.Seg(_findIds[i]);
                    float len = Vector3.Distance(cs.A, cs.B);
                    var sg = new CaveSegments.Seg();
                    sg.Centre = (cs.A + cs.B) * 0.5f;
                    sg.Axis = len > 0.01f ? Vector3.Normalize(cs.B - cs.A) : Vector3.Up;
                    sg.RA = cs.RadA; sg.RB = cs.RadA * cs.HoverW; sg.HalfLen = len * 0.5f;
                    sg.Material = 255; sg.IsFill = false;
                    near.Add(sg);
                }

                // *** THE WAY IN -- AND ONLY ONES THAT ARE ACTUALLY HOLES. ***
                //
                // This used to scan `Karst.Sinks` plus every overflow spring, and reported the
                // total as "from N sinks + M dry springs". Measured on the real EarthLike
                // numbers: of 213 overflow springs, only 16 lie within reach of a passage, so
                // 197 of the advertised entrances WERE NOT HOLES. Sending someone across a
                // planet to one of those is the same failure as the GPS-on-solid-rock bug, just
                // slower to notice.
                //
                // So the question is asked of the carve instead of the hydrology: a MOUTH
                // SEGMENT is a thing the carve will breach, and 538/538 of them measure open to
                // the sky. If it has a mouth it is an entrance; if it has no mouth it is not
                // offered, whatever the hydrology thinks resurges there.
                if (_geo.Conduits != null)
                {
                    double bestD = double.MaxValue; Vector3D bestDir = Vector3D.Zero; string what = null;
                    _findSinkCount = 0;
                    _findDrySpringCount = _geo.Conduits.OverflowMouths;
                    var pdir = Vector3D.Normalize(rel);
                    var segs = _geo.Conduits.Segs;
                    for (int i = 0; i < segs.Count; i++)
                    {
                        if (!segs[i].IsMouth) continue;
                        _findSinkCount++;
                        // The mouth's top end sits above the surface, so its direction IS the
                        // entrance direction -- no cell centre, no flow grid, no 700 m of slack.
                        var md = Vector3D.Normalize((Vector3D)segs[i].A);
                        var d2 = Vector3D.Dot(md, pdir);
                        double arc = Math.Acos(Math.Max(-1.0, Math.Min(1.0, d2))) * _planet.AverageRadius;
                        if (arc < bestD) { bestD = arc; bestDir = md; what = "cave mouth"; }
                    }
                    // Held, not marked yet: the GPS list is cleared further down, so a marker
                    // placed here would be wiped the moment it was made.
                    _findEntranceWhat = what;
                    _findEntranceDir = bestDir;
                    _findEntranceArcM = bestD;
                }
            }
            else
            {
                // Fallback: no geology yet, so the old lattice is all there is.
                var lo = rel - new Vector3(RegionM);
                var hi = rel + new Vector3(RegionM);
                CaveSegments.Build(Params, sd, (float)_planet.AverageRadius,
                                   _surf.Radius, lo, hi, near);
            }

            // *** CLEAR AND MARK THE ENTRANCE BEFORE THE EMPTY CHECK. ***
            //
            // These three steps used to come AFTER an `if (near.Count == 0) return;`, which meant
            // the entrance marker was unreachable in exactly the case it exists for: standing on
            // ground that is not karst, with no conduit in range, wanting to know where to walk.
            // The message even read "try the marked entrance" while referring to a marker that
            // had never been created. Reported by the owner: *"I can not see the marked entrance
            // in gps"*.
            for (int i = 0; i < _gps.Count; i++)
                try { MyAPIGateway.Session.GPS.RemoveLocalGps(_gps[i]); } catch { }
            _gps.Clear();

            // THE WAY IN. `temporary: false`, because the point of it is to walk there.
            if (_findEntranceWhat != null)
            {
                // *** HONOUR SurfaceGrid's CONTRACT. ***
                // Its own doc says it returns "0 if the planet cannot answer, which callers must
                // treat as 'do not carve here' rather than as depth 0". This line ignored that:
                // a zero made `at = centre`, putting the marker at the PLANET'S CORE, where it
                // exists and is invisible. Ask the planet directly as a second try, and fall back
                // to the reference sphere rather than to the middle of the world.
                var edir = (Vector3)_findEntranceDir;
                float er = _surf.Radius(edir * (float)_planet.AverageRadius);
                if (er < 1f)
                {
                    try
                    {
                        var p2 = centre + _findEntranceDir * _planet.MaximumRadius;
                        er = (float)(_planet.GetClosestSurfacePointGlobal(p2) - centre).Length();
                    }
                    catch { er = 0f; }
                }
                if (er < 1f) { er = (float)_planet.AverageRadius; Say("entrance: surface unknown, marking on the reference sphere"); }
                var at = centre + _findEntranceDir * er;
                try
                {
                    var g = MyAPIGateway.Session.GPS.Create(
                        "cave entrance (" + _findEntranceWhat + ")",
                        "a " + _findEntranceWhat + ", " + (_findEntranceArcM / 1000.0).ToString("0.00")
                            + " km away -- this is a way in",
                        at, true, false);
                    MyAPIGateway.Session.GPS.AddLocalGps(g);
                    _gps.Add(g);
                    Say("nearest entrance: " + _findEntranceWhat + " "
                        + (_findEntranceArcM / 1000.0).ToString("0.00") + " km away, marked"
                        + " (" + _findSinkCount + " carved mouths on this planet, "
                        + _findDrySpringCount + " of them dry springs)");
                }
                catch (Exception e) { Say("entrance gps failed: " + e.ToString()); }
                _findEntranceWhat = null;
            }

            if (near.Count == 0)
            {
                if (_geo == null || !_geo.Ready)
                    Say("geology not built yet -- no entrance known. "
                        + (_geo == null ? "no geology on this planet" : _geo.Describe()));
                else
                    Say("no conduit within " + searchM.ToString("0")
                        + " m -- this ground is not karst. The entrance marker above is the way in.");
                return;
            }

            // The widest few, because the big ones are the ones worth walking to.
            //
            // SELECTED BY HAND, NOT List.Sort. Sort takes a System.Comparison`1 and the
            // whitelist gate flagged that type as denied -- and this is about to be used for a
            // clean test run, where a prohibited-member compile error costs a world load for
            // nothing. A five-element selection does not need a delegate, so it does not take
            // the risk. (Whether Comparison`1 is genuinely refused is untested either way; the
            // point is that nothing here needs to find out today.)
            int want = Math.Min(5, near.Count);
            var pick = new int[want];
            var used = new bool[near.Count];
            for (int k2 = 0; k2 < want; k2++)
            {
                int best = -1; float bestW = -1f;
                for (int i = 0; i < near.Count; i++)
                {
                    if (used[i]) continue;
                    float wsum = near[i].RA + near[i].RB;
                    if (wsum > bestW) { bestW = wsum; best = i; }
                }
                if (best < 0) { want = k2; break; }
                used[best] = true; pick[k2] = best;
            }

            for (int k2 = 0; k2 < want; k2++)
            {
                int i = pick[k2];
                Vector3D w = centre + (Vector3D)near[i].Centre;
                double d = Vector3D.Distance(w, pos);
                try
                {
                    var g = MyAPIGateway.Session.GPS.Create(
                        "cave " + (2f * Math.Min(near[i].RA, near[i].RB)).ToString("0.0") + " m",
                        "carved passage, " + d.ToString("0") + " m away", w, true, false);
                    MyAPIGateway.Session.GPS.AddLocalGps(g);
                    _gps.Add(g);
                }
                catch (Exception e) { Say("gps failed: " + e.Message); return; }
            }
            Say("marked " + want + " of " + near.Count + " passages nearby");
        }

        readonly List<IMyGps> _gps = new List<IMyGps>();

        /// <summary>
        /// Hand the region under the player back to the generator. TESTING ONLY, and destructive:
        /// RevertShape deletes every delta in the box, which includes anything a player built or
        /// mined there. This is why auto-revert is off.
        /// </summary>
        void RevertHere()
        {
            if (!IsAuthority()) { Say("not authority"); return; }
            Vector3D pos;
            try { pos = MyAPIGateway.Session.Player.GetPosition(); } catch { Say("no player"); return; }
            var planet = MyGamePruningStructure.GetClosestPlanet(pos);
            if (planet == null) { Say("no planet"); return; }
            Vector3D centre = planet.PositionComp.GetPosition();
            var rel = (Vector3)(pos - centre);
            var r = RegionOf(rel);
            var cMid = new Vector3((r.X + 0.5f) * RegionM, (r.Y + 0.5f) * RegionM, (r.Z + 0.5f) * RegionM);
            try
            {
                var hand = MyAPIGateway.Session.VoxelMaps.GetBoxVoxelHand();
                var half = new Vector3D(RegionM * 0.5);
                var w = centre + (Vector3D)cMid;
                hand.Boundaries = new BoundingBoxD(w - half, w + half);
                MyAPIGateway.Session.VoxelMaps.RevertShape(planet as IMyVoxelBase, hand);
                _level.Remove(Key(r));   // forget the LOD state too, so it re-carves from L0
                Say("reverted region " + r + " -- ANY PLAYER WORK IN IT IS GONE TOO.");
            }
            catch (Exception e) { Say("revert failed: " + e.ToString()); }
        }
    }
}
