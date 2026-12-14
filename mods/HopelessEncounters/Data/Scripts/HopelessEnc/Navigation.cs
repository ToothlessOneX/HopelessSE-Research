using System;
using System.Collections.Generic;
using VRageMath;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Navigation - deciding where a ship should fly, and admitting when
    //  it could not get there.
    //
    //  PURE. Every route here is arithmetic on vectors. GameBridge does
    //  the probing (it is the only file allowed to ask the game whether
    //  something is in the way) and hands the answer back as a struct.
    //
    //  WHY THIS FILE EXISTS AT ALL, given the game already has a pathfinder.
    //
    //  IMyRemoteControl.SetCollisionAvoidance(true) is already switched on
    //  in GameBridge.SetCourse. Behind that flag sits Keen's
    //  MyAutopilotPathfindingComponent.FindAvoidPath, which is a real 3D
    //  any-angle avoider built on VRage.Game.AI.MyPathfindingOctree. That
    //  is a better pathfinder than anything this mod is going to write and
    //  it costs nothing, so it stays.
    //
    //  Its limit is precise, and it is the whole reason for this file:
    //
    //      MyPathfindingOctree..ctor(IMyCubeGrid grid, MyPathfindingOctreeNode root)
    //
    //  The octree is built PER GRID. Keen's autopilot routes around
    //  player-built structures and does not octree voxels at all. So
    //  asteroids and planet terrain are invisible to it.
    //
    //  Two more facts, both read out of the shipped assemblies rather than
    //  a wiki, that shape everything below:
    //
    //    - Sandbox.Game.AI, Sandbox.Game.AI.Pathfinding and VRage.Game.AI
    //      are ALL absent from the mod whitelist (SpaceEngineers.Game.dll,
    //      AllowDefaultNamespaces). Keen's octree cannot be called
    //      directly. SetCollisionAvoidance is the only door.
    //
    //    - THERE IS NO SHAPE CAST in the mod API. IMyPhysics offers rays
    //      only, and MyPhysicsHelper offers construction helpers, not
    //      queries. "Sphere-cast toward the target" has to be synthesised
    //      from a broadphase box test plus a volumetric sphere test.
    //
    //  So the policy is: let Keen handle grids, handle voxels ourselves,
    //  and spend nothing at all in the overwhelmingly common case where
    //  the line to the target is clear.
    //
    //  PHASE 0 FIRST. StuckLedger below is instrumentation, and it ships
    //  before any planner does. The claim "voxels are the only gap" is
    //  reasoning from a constructor signature, which is evidence but not
    //  proof. Measure where ships actually fail, then build only what the
    //  measurement asks for. A planner written against a guess is a
    //  planner that fixes the wrong thing at full price.
    // ==================================================================

    /// <summary>Why a ship could not proceed. Ordered roughly by how much
    /// work the fix costs, so the ledger reads as a to-do list.</summary>
    public enum NavBlock
    {
        /// <summary>Nothing in the way. The common case, and free.</summary>
        Clear = 0,
        /// <summary>A player-built or NPC grid. Keen's octree already
        /// handles this; if it shows up in the ledger the octree is not
        /// doing its job and that is worth knowing.</summary>
        Grid = 1,
        /// <summary>An asteroid or other voxel body. Keen does not octree
        /// voxels, so this is the gap this mod has to cover.</summary>
        Voxel = 2,
        /// <summary>Planet surface. Handled by routing over it rather than
        /// through it - see PlanetRoute.</summary>
        Terrain = 3,
        /// <summary>The ship stopped making progress without anything
        /// obvious in front of it. Usually a thrust or gravity problem
        /// rather than a routing one.</summary>
        NoProgress = 4
    }

    /// <summary>One probe answer, as GameBridge measured it.</summary>
    public struct NavProbe
    {
        public NavBlock Block;
        /// <summary>Where the obstruction starts, when there is one.</summary>
        public Vector3D Hit;
        /// <summary>Metres from the ship to Hit. Zero when clear.</summary>
        public double Distance;

        public static NavProbe Clear()
        {
            NavProbe p;
            p.Block = NavBlock.Clear;
            p.Hit = Vector3D.Zero;
            p.Distance = 0.0;
            return p;
        }
    }

    /// <summary>What the ship should do next. Deliberately small - this
    /// mod does not fly ships, it points them.</summary>
    public enum NavAction
    {
        /// <summary>Straight at it. Costs nothing.</summary>
        Direct = 0,
        /// <summary>Follow the waypoints in NavPlan.Legs.</summary>
        Route = 1,
        /// <summary>Give up this tick and try again later. Better than
        /// flying into a rock while a planner is still thinking.</summary>
        Hold = 2
    }

    /// <summary>A route, as a short list of points. Never more than a
    /// handful - a NPC ship with forty waypoints looks worse than one
    /// with three, not better.</summary>
    public class NavPlan
    {
        public NavAction Action = NavAction.Direct;
        public readonly List<Vector3D> Legs = new List<Vector3D>();
        /// <summary>Why this plan is not simply Direct. Carried so the
        /// ledger can attribute the cost.</summary>
        public NavBlock Because = NavBlock.Clear;

        public NavPlan() { }
        public NavPlan(NavAction a, NavBlock why) { Action = a; Because = why; }
    }

    // Routing uses the PlanetInfo already defined in BridgeTypes.cs
    // (EntityId, Name, Center, AverageRadius, MaxRadius, HasAtmosphere,
    // IsValid). An earlier draft of this file declared a second struct of
    // the same name with a friendlier shape, which is exactly the kind of
    // near-duplicate that later gets edited on one side only. MaxRadius is
    // the right field to route against: it already includes the planet's
    // tallest terrain, so clearing it clears everything.

    public static class Navigation
    {
        /// <summary>How far above the surface a transiting ship climbs
        /// before it cruises. High enough to clear terrain and the tallest
        /// thing anybody builds, low enough that the climb is not the whole
        /// journey.</summary>
        public const double TransitAltitude = 3500.0;

        /// <summary>Below this, a planetary hop is short enough that
        /// climbing to transit altitude looks ridiculous - the ship would
        /// go up three kilometres to move two. Fly it direct and let the
        /// probe deal with any hill.</summary>
        public const double ShortHopMetres = 6000.0;

        /// <summary>Probe cadence. Sixty times a second is the wrong
        /// answer by two orders of magnitude: the obstacle field a ship
        /// flies through does not change meaningfully within a second,
        /// and the probe is the expensive part.</summary>
        public const int ProbeIntervalTicks = 45;

        /// <summary>Sideways offset used when stepping around a voxel, as
        /// a multiple of the obstruction distance. Small enough to look
        /// deliberate, large enough to clear a typical asteroid shoulder.</summary>
        public const double SidestepShare = 0.6;

        // ------------------------------------------------------------------
        //  The decision
        // ------------------------------------------------------------------

        /// <summary>
        /// Given where a ship is, where it is going, what the probe found
        /// and what planet it is near, decide what to do.
        ///
        /// The order matters and is deliberate. A planetary transit is
        /// resolved BEFORE the probe is consulted, because climbing out of
        /// a gravity well sidesteps terrain entirely rather than routing
        /// around it - it is both cheaper and what a competent pilot
        /// actually does. Only in free space, or on a short hop, does the
        /// obstruction probe get a say.
        /// </summary>
        public static NavPlan Decide(Vector3D from, Vector3D to, NavProbe probe, PlanetInfo planet)
        {
            double journey = Vector3D.Distance(from, to);

            if (planet.IsValid && journey > ShortHopMetres)
            {
                var route = PlanetRoute(from, to, planet);
                if (route != null) return route;
            }

            if (probe.Block == NavBlock.Clear)
                return new NavPlan(NavAction.Direct, NavBlock.Clear);

            if (probe.Block == NavBlock.NoProgress)
                return new NavPlan(NavAction.Hold, NavBlock.NoProgress);

            return Sidestep(from, to, probe);
        }

        /// <summary>
        /// Climb out, cruise, descend. Three vector operations and no
        /// search at all.
        ///
        /// Returns null when both ends are already above transit altitude,
        /// because then there is nothing to climb over and the caller
        /// should fall through to the probe.
        /// </summary>
        public static NavPlan PlanetRoute(Vector3D from, Vector3D to, PlanetInfo planet)
        {
            if (!planet.IsValid) return null;

            double transit = planet.MaxRadius + TransitAltitude;
            double fromR = Vector3D.Distance(from, planet.Center);
            double toR = Vector3D.Distance(to, planet.Center);

            if (fromR >= transit && toR >= transit) return null;

            var plan = new NavPlan(NavAction.Route, NavBlock.Terrain);

            if (fromR < transit)
                plan.Legs.Add(planet.Center + SafeNormalise(from - planet.Center) * transit);

            if (toR < transit)
                plan.Legs.Add(planet.Center + SafeNormalise(to - planet.Center) * transit);

            plan.Legs.Add(to);
            return plan;
        }

        /// <summary>
        /// One waypoint off to the side of the obstruction, then the
        /// destination.
        ///
        /// This is deliberately NOT a planner and will not solve a concave
        /// obstacle - a ship that sidesteps into a crater will sidestep out
        /// again and oscillate. That failure is real and is exactly what
        /// Phase 3 (octree plus Lazy Theta*) exists to fix, if the ledger
        /// shows it happening often enough to be worth the cost. Until
        /// then this is honest: it fixes the common case, and the ledger
        /// counts the rest instead of pretending they do not exist.
        /// </summary>
        public static NavPlan Sidestep(Vector3D from, Vector3D to, NavProbe probe)
        {
            var plan = new NavPlan(NavAction.Route, probe.Block);

            Vector3D along = SafeNormalise(to - from);
            Vector3D side = PerpendicularTo(along);
            double reach = probe.Distance > 1.0 ? probe.Distance : 1.0;

            plan.Legs.Add(from + along * (reach * 0.5) + side * (reach * SidestepShare));
            plan.Legs.Add(to);
            return plan;
        }

        // ------------------------------------------------------------------
        //  Vector helpers. Kept here rather than inline because every one
        //  of them has a degenerate case that returns NaN if you let it,
        //  and a NaN waypoint hands the autopilot a destination it will
        //  chase forever.
        // ------------------------------------------------------------------

        /// <summary>Normalise, or return Forward for a zero vector.
        /// Vector3D.Normalize on zero gives NaN, and a NaN waypoint is a
        /// ship that flies away and never arrives.</summary>
        public static Vector3D SafeNormalise(Vector3D v)
        {
            double len = v.Length();
            if (len < 1e-6) return Vector3D.Forward;
            return v / len;
        }

        /// <summary>Any unit vector at right angles to this one. Picks the
        /// world axis least parallel to the input first, so the cross
        /// product never degenerates.</summary>
        public static Vector3D PerpendicularTo(Vector3D v)
        {
            Vector3D n = SafeNormalise(v);
            Vector3D axis = Math.Abs(n.Y) < 0.9 ? Vector3D.Up : Vector3D.Right;
            Vector3D c = Vector3D.Cross(n, axis);
            return SafeNormalise(c);
        }

        /// <summary>True when every component of every waypoint is a real
        /// number. Called before a plan is handed to the game, because one
        /// NaN is worth more damage than the whole feature is worth.</summary>
        public static bool PlanIsSane(NavPlan plan)
        {
            if (plan == null) return false;
            for (int i = 0; i < plan.Legs.Count; i++)
            {
                Vector3D p = plan.Legs[i];
                if (double.IsNaN(p.X) || double.IsNaN(p.Y) || double.IsNaN(p.Z)) return false;
                if (double.IsInfinity(p.X) || double.IsInfinity(p.Y) || double.IsInfinity(p.Z)) return false;
            }
            return true;
        }
    }

    // ==================================================================
    //  StuckLedger - the Phase 0 measurement.
    //
    //  This ships BEFORE any planner. It answers, from a real world rather
    //  than from a constructor signature, the question "what actually
    //  defeats an NPC ship". If the answer is Voxel and Terrain, a voxel
    //  planner is worth building. If it is Grid, then Keen's octree is not
    //  doing what its signature implies and the fix is somewhere else
    //  entirely. If it is NoProgress, the problem was never routing.
    //
    //  Deliberately tiny: five counters and a handful of recent examples.
    //  A diagnostic that costs measurable performance stops being run.
    // ==================================================================
    public class StuckLedger
    {
        /// <summary>How many recent examples to keep. Enough to spot a
        /// pattern, few enough that nobody thinks about the memory.</summary>
        public const int Recent = 12;

        private readonly int[] _counts = new int[5];
        private readonly List<string> _recent = new List<string>();
        private int _probes;
        private int _clear;

        /// <summary>Total probes run. The denominator for everything else.</summary>
        public int Probes { get { return _probes; } }

        /// <summary>Probes that found nothing in the way. This number
        /// being very high is the good outcome and the argument for
        /// probing at all rather than planning always.</summary>
        public int ClearProbes { get { return _clear; } }

        public int Count(NavBlock b)
        {
            int i = (int)b;
            if (i < 0 || i >= _counts.Length) return 0;
            return _counts[i];
        }

        /// <summary>Share of probes that came back clear, 0..1. Returns 1
        /// with no probes yet, because "nothing has gone wrong" is the
        /// honest reading of an empty ledger.</summary>
        public double ClearShare()
        {
            if (_probes <= 0) return 1.0;
            return (double)_clear / _probes;
        }

        public void Record(NavBlock block, string who)
        {
            _probes++;
            int i = (int)block;
            if (i >= 0 && i < _counts.Length) _counts[i]++;

            if (block == NavBlock.Clear) { _clear++; return; }

            _recent.Add((who ?? "?") + " blocked by " + block);
            while (_recent.Count > Recent) _recent.RemoveAt(0);
        }

        public IEnumerable<string> RecentBlocks() { return _recent; }

        public void Forget()
        {
            for (int i = 0; i < _counts.Length; i++) _counts[i] = 0;
            _recent.Clear();
            _probes = 0;
            _clear = 0;
        }

        /// <summary>The Phase 0 verdict, in words, for /hope nav.
        /// Deliberately says "not enough evidence" rather than guessing:
        /// the whole point of this ledger is to stop a planner being built
        /// against an assumption.</summary>
        public string Verdict()
        {
            if (_probes < 20) return "not enough evidence yet - " + _probes + " probes";

            int grid = _counts[(int)NavBlock.Grid];
            int voxel = _counts[(int)NavBlock.Voxel] + _counts[(int)NavBlock.Terrain];
            int none = _counts[(int)NavBlock.NoProgress];
            int blocked = grid + voxel + none;

            if (blocked == 0) return "nothing has been blocked - the direct path is enough";
            if (voxel >= grid && voxel >= none)
                return "voxels dominate - a voxel planner is the fix worth costing";
            if (grid > voxel && grid >= none)
                return "grids dominate - Keen's octree is not doing its job, look there first";
            return "mostly no-progress - this is thrust or gravity, not routing";
        }
    }
}
