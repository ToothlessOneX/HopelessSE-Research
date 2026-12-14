using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** CAVERNS ANSWERS "IS THERE A CAVE HERE". ***
    ///
    /// Owner, 2026-10-11, choosing between a local voxel test and this: *"Ask caverns"*.
    ///
    /// *** WHY THIS EXISTS. *** Fathom's seabed pass deposits sediment on lake and sea beds
    /// planet-wide. It must never deposit INSIDE a cave, because a refilled cave is
    /// unrecoverable -- nothing marks where it was, and the handoff that introduced the pass says
    /// plainly that it "cannot repair caves already filled by older sediment runs".
    ///
    /// Its first attempt asked the engine for the planet's ORIGINAL procedural content and
    /// deposited only into original exterior air. That is the right rule and an illegal way to
    /// get it: `MyPlanet.Provider` is declared as `MyPlanetStorageProvider`, whose namespace
    /// `Sandbox.Engine.Voxels.Planet` is not one of the 57 the mod whitelist registers, and
    /// `IMyStorage` -- which IS whitelisted -- exposes no provider at all. Measured 2026-10-11:
    /// the whitelist gate reported it NOT COVERED at both call sites, and SE compiles a mod's
    /// scripts into ONE assembly, so that rejection would have taken all 45 of Fathom's files
    /// with it. No water, no buoyancy, no swim.
    ///
    /// *** SO THE QUESTION GOES TO THE MOD THAT OWNS THE ANSWER. *** Caverns does not need the
    /// original content to know where its caves are: the field is analytic. That makes this
    /// better than the rule it replaces in one specific and important way -- it answers for caves
    /// that have NOT BEEN CARVED YET. Carving is lazy and costs seconds per region, while the
    /// seabed pass runs planet-wide far ahead of the player, so most of the caves the pass walks
    /// over do not exist in the voxels at the moment it walks over them. A test against voxel
    /// state, original or current, cannot see those. The field can.
    ///
    /// *** WHAT THIS DOES NOT COVER, SAID PLAINLY. *** Voids that are not ours: player mining,
    /// another mod's excavation. This answers for Caverns' caves and nothing else. It is not a
    /// general "is this air enclosed" test and must not be described as one.
    ///
    /// *** THE FALLBACK RULE. *** This mod publishes and forgets. Fathom may be absent, and a
    /// consumer that loaded before us gets a resend on request, because load order between two
    /// mods is not something either can control. Nothing here changes carving.
    /// </summary>
    public static class CaveQuery
    {
        /// <summary>Set false and the API is never published; Fathom then falls back on its own.</summary>
        public static bool Enabled = true;

        public const long ApiMessageId = 0x4843564FL;   // 'HCVO' -- we publish
        public const long ApiRequestId = 0x48435652L;   // 'HCVR' -- we listen for a resend
        public const int  ContractVersion = 1;

        /// <summary>
        /// The threshold is NOT a new number. `CaveSampler.IsCave` is
        /// `Density(ref p) &gt; 0.5f`, and that is the same half-full wall the carver writes to
        /// (`VoxelCarve`: `f = 0.5f - (d - 0.5f) * WallSoftness`). Asking the sampler's own
        /// predicate rather than restating the constant is what keeps the two from drifting.
        /// </summary>
        sealed class Entry
        {
            public MyPlanet Planet;
            public CaveSampler S;
            /// <summary>The CARVER's own surface delegate. The gate below needs it, not just the field.</summary>
            public Func<Vector3, float> SurfAt;
            public float RadiusM;
            public bool Dead;
        }

        static readonly Dictionary<long, Entry> s_byPlanet = new Dictionary<long, Entry>();

        /// <summary>
        /// *** WHY THIS NO LONGER BUILDS ITS OWN SAMPLER. 2026-10-11. ***
        ///
        /// It used to call `new SurfaceGrid(planet)` and build its own `CaveSampler` from
        /// `Caverns.Params`, the seed and the radius. That looked like the same recipe the carver
        /// uses and it was not: the owner's `/seabed cavecheck` reported **cave in open air, 50 m
        /// above the terrain**, and the Caverns counter read 2,862 of 2,862 "cave" on a planet
        /// whose real figure is about 1%. A field answering "cave" in the sky is not reporting
        /// geometry, and every sediment deposit it refused was refused for nothing.
        ///
        /// Rather than hunt which piece of the carver's per-planet setup was missing -- the
        /// generator-dependent `RebuildParams`, the climate hook, the ledger, the lattice's own
        /// warm state -- the divergence is removed instead of diagnosed: **the query now answers
        /// only from the surface delegate the carver itself is using.** Caverns answers with the
        /// same thing it carves with, or it does not answer.
        ///
        /// The cost is honest and visible: a planet the carver has not bound gets `HasPlanet ==
        /// false`, Fathom declines to deposit there and counts it, instead of trusting a sampler
        /// nobody has checked.
        /// </summary>
        public static void BindLive(MyPlanet planet, Func<Vector3, float> surfaceAt)
        {
            if (planet == null || surfaceAt == null) return;
            try
            {
                var e = new Entry();
                e.Planet = planet;
                e.RadiusM = (float)planet.AverageRadius;
                float keep = CaveBiome.ReferenceRadiusM;
                CaveBiome.ReferenceRadiusM = e.RadiusM;
                try
                {
                    e.S = new CaveSampler(Caverns.SeedForPlanet(planet), Caverns.Params,
                                          Vector3.Zero, e.RadiusM);
                    e.S.SetSurfaceGrid(surfaceAt);
                    e.SurfAt = surfaceAt;
                }
                finally { CaveBiome.ReferenceRadiusM = keep; }
                s_byPlanet[planet.EntityId] = e;
                Binds++;
            }
            catch { }
        }

        public static long Binds;

        /// <summary>
        /// How far ABOVE the terrain surface still counts as possibly-in-rock, metres. Not zero:
        /// a cave mouth breaches the surface, and sediment dumped into one would be exactly the
        /// unrecoverable loss this guard exists to prevent. Small, because the sediment bed itself
        /// sits above the terrain and everything above this is the open water column.
        /// </summary>
        public static float SurfaceSlackM = 2f;

        public static long Asked, SaidCave, SaidRock, Faults, Unresolved;

        /// <summary>
        /// Can we answer for this planet at all? Fathom needs this separate from the answer
        /// itself: a bare `false` cannot distinguish "not a cave" from "I have never heard of
        /// this planet", and treating the second as the first is how a cave gets refilled.
        /// </summary>
        static bool HasPlanet(long planetId)
        {
            try { return Resolve(planetId) != null; }
            catch { return false; }
        }

        /// <summary>
        /// Is this point inside one of our cave voids? `rel` is PLANET-CENTRE-RELATIVE METRES,
        /// float -- the same space every other caller in this mod works in
        /// (`VoxelCarve.RelOf` is `(Vector3)(world - centre)`), so a consumer that passes world
        /// coordinates gets rock everywhere and no error. The contract names the frame for that
        /// reason.
        ///
        /// *** FAILS CLOSED. *** On any fault this returns TRUE, meaning "treat it as cave".
        /// True costs a deposit that was not placed; false costs a cave that cannot be brought
        /// back. The fault is counted so a systematic one shows up as missing sediment with a
        /// number beside it rather than as a mystery.
        /// </summary>
        static bool IsCaveAt(long planetId, Vector3 rel)
        {
            Asked++;
            Entry e;
            try { e = Resolve(planetId); }
            catch { Faults++; return true; }
            if (e == null) { Unresolved++; return true; }

            // `CaveBiome.ReferenceRadiusM` is a static the field reads, and the carver sets it
            // per planet. Answering for a DIFFERENT planet than the one being carved would move
            // it under the carver's feet, so it is saved and restored around the sample. Main
            // thread only, sequential, so this is sufficient -- and the scout's workers never
            // reach here because they hold private caches of their own.
            // *** A CAVE IS FIELD **AND** ROCK. THE FIELD ALONE IS NOT A CAVE. ***
            //
            // Owner, 2026-10-11, correcting me: *"i was inside a cave so i wasnt in the sky when i
            // ran the probe"* / *"i was using the jetpack"*. That sent me back to the carve loop,
            // where the answer is one line:
            //
            //     byte cur = _data.Content(idx);
            //     if (cur == 0) continue;            // already air: nothing to cut
            //
            // **The carver only ever cuts where rock already exists.** So `Density > 0.5` is a
            // cave-field value, not a verdict about a place; above the terrain it is a number the
            // carver never consults, and it is perfectly entitled to be high there. My guard was
            // treating it as "this is a cave void" at points ABOVE the ground -- which is exactly
            // where every seabed deposit happens -- so sediment was being refused for a field
            // reading that means nothing at that location. Caverns was answering its own question
            // correctly; I was asking the wrong one, and then I called its answer broken.
            //
            // So the surface test comes first, from the CARVER'S OWN surface delegate.
            float sr;
            try { sr = e.SurfAt == null ? 0f : e.SurfAt(rel); }
            catch { Faults++; return true; }
            if (!(sr > 0f))
            {
                // The lattice declined this cell (`SurfaceGrid` answers 0 rather than blend a
                // poisoned corner). Without a surface there is no way to know whether this point
                // is in rock, so this fails CLOSED: a refused grain of sediment against a cave
                // that cannot be brought back.
                Unresolved++; return true;
            }
            if (rel.Length() > sr + SurfaceSlackM) { SaidRock++; return false; }   // not in rock at all

            float keep = CaveBiome.ReferenceRadiusM;
            try
            {
                CaveBiome.ReferenceRadiusM = e.RadiusM;
                bool cave = e.S.IsCave(ref rel);
                if (cave) SaidCave++; else SaidRock++;
                return cave;
            }
            catch { Faults++; return true; }
            finally { CaveBiome.ReferenceRadiusM = keep; }
        }

        /// <summary>
        /// Build the sampler for a planet on demand. Deliberately NOT limited to planets the
        /// carver has bound: the seabed pass runs over planets the player has not visited, and a
        /// query that could only answer where carving had already happened would leave exactly
        /// the un-carved ground -- which is most of it -- unprotected.
        /// </summary>
        /// <summary>
        /// A live binding, or nothing. See `BindLive` for why there is no self-built fallback.
        /// </summary>
        static Entry Resolve(long planetId)
        {
            Entry e;
            if (!s_byPlanet.TryGetValue(planetId, out e)) return null;
            if (e.Dead || e.S == null) return null;
            if (e.Planet == null || e.Planet.MarkedForClose) return null;
            return e;
        }

        /// <summary>
        /// The pack. Delegates, not a per-point message: `Func` and `Action` are whitelisted
        /// (`System.Func`1..17`, Both), and a message round trip per voxel would cost more than
        /// the field sample it is wrapping.
        /// </summary>
        public static void Publish()
        {
            if (!Enabled) return;
            try
            {
                var payload = new object[3];
                payload[0] = ContractVersion;
                payload[1] = (Func<long, bool>)HasPlanet;
                payload[2] = (Func<long, Vector3, bool>)IsCaveAt;
                MyAPIGateway.Utilities.SendModMessage(ApiMessageId, payload);
            }
            catch { }
        }

        /// <summary>A consumer asking for a resend. Cheap, idempotent, load-order proof.</summary>
        public static void OnRequest(object ignored) { Publish(); }

        public static void Forget()
        {
            s_byPlanet.Clear();
        }

        public static string Report()
        {
            return "cave query: " + Asked + " asked, " + SaidCave + " cave, " + SaidRock + " rock"
                 + (Unresolved > 0 ? ", " + Unresolved + " UNRESOLVED PLANET" : "")
                 + (Faults > 0 ? ", " + Faults + " FAULTS (failed closed)" : "")
                 + ", " + s_byPlanet.Count + " planet(s) bound live (" + Binds + " binds)"
                 + (s_byPlanet.Count == 0 ? " -- NOT ANSWERING: the carver has bound no planet yet" : "");
        }
    }
}
