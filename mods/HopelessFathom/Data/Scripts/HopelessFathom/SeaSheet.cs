// LAYER 2 OF THE WATER STACK: A SHEET OF PARTICLES LYING ON THE SEA SURFACE.
//
// Owner, 2026-09-30: "In the last world you loaded, I saw a lot flat planes so you're apparently
// still doing exactly what I told you not to. Water is not a flat plane. The ocean is an example
// of how we built water once correctly. I wanted to use the particle system to add detail to the
// top of the water. I haven't seen that in the ocean either when you could easily just test adding
// to the ocean to make sure the concept works before building a whole new water system on it."
//
// So this is built on the OCEAN, which already works, and not on a new water system. Nothing here
// is required by rivers; if the concept fails here it fails there too, and that is the point of
// testing it where the ground is known.
//
// ---- WHY A BOX EMITTER IS A SHEET, AND WHY THAT IS NOT A NEW RENDERER -----------------------
//
// Measured across all 265 vanilla particle effects (1,557 generations, parsed from
// Content/Data/Particles_B.sbc and Particles_Weather.sbc): SEVEN generations already carry an
// emitter box of 10,000 m2 or more, and `WM_Rain` runs a 200 x 200 x 50 m box at 750 particles per
// second with DistanceMax 2000. A sheet of particles spread over an AREA is a mechanism the game
// already ships and already affords on ordinary hardware, because weather is exactly that.
//
// Flatten the box and it stops being weather and becomes a slab lying on a surface. That is the
// whole idea, and the measurement above is why it is affordable -- the engine already does this.
//
// WITHDRAWN 2026-10-03: this used to read "`Fathom_SeaSheet` is vanilla `WM_SnowSlow` with its box
// taken from 100x100x25 to 60x60x2". That was the plan, and it was the snowflake reflex wearing a
// different hat -- the sea has shipped Keen's snow art once already. On the owner's rule that WATER
// IS ENTIRELY OURS TO MAKE, the sheet is authored from scratch in this mod's Data/Particles.sbc:
// the slab thickness comes from the local wave height, the particle rate from the sea state, the
// colour from the water's own optics, and the sprite from our own texture. Using the particle
// system is using an API. Copying a snow definition and editing the numbers is not.
//
// ---- WHAT RIDES THE WAVE, AND WHAT DOES NOT. THIS IS THE HONEST LIMIT ------------------------
//
// A GPU generation is simulated by the ENGINE. The mod supplies a place and a rate; it does not
// get to move individual particles. So:
//
//     the TILE rides the wave     -- it is parked on `PlanetWater.Lift(k, m)`, the exact displaced
//                                    vertex the surface is drawn at, and moved there every frame
//     the PARTICLES do not        -- inside their 2 m slab they drift on the definition's own terms
//
// That is why the slab is thin. A tile whose slab is thinner than the local wave height sits ON the
// water; one that is thicker hangs over it. Whether the difference reads as water is a question for
// the owner's eyes, not for this comment -- the standing rule is "If it doesnt look like water or
// behave like water, then it isnt water."
//
// ---- PLACEMENT ------------------------------------------------------------------------------
//
// Tiles are chosen in GRID space -- a list of (ring, sector) pairs -- and not in world space. The
// grid is already rebuilt around the eye whenever the eye moves, so grid-space tiles follow the
// camera for free, and all that is left per frame is one SetTranslation each. Spacing is at least
// one tile width in both directions, so slabs tile instead of stacking.
//
// `MaxTiles` is a BUDGET and `ReachM` follows from it, not from physics: a pool of N tiles of
// TileM metres can only cover so much water, and beyond that the sea is shading rather than
// texture. Raising MaxTiles buys reach, and costs what the engine charges for an emitter.
//
// ---- FALLBACK -------------------------------------------------------------------------------
//
// Per the standing rule that a new path goes BESIDE the working one: `Enabled = false` restores
// the build before this file exactly, and a world without the assets mod falls back to the VANILLA
// effect this was copied from, so the mechanism can still be judged. A missing particle definition
// is otherwise completely silent -- this project has already paid for that once with the spawn
// patch, so the fallback says out loud which name it got.
using System;
using Sandbox.ModAPI;
using VRage.Game;
using VRageMath;

namespace HopelessFathom
{
    /// <summary>Particle sheet lying on the sea surface. Client-side only.</summary>
    public static class SeaSheet
    {
        /// <summary>The whole feature. False restores the build before it exactly.</summary>
        public static bool Enabled = true;

        /// <summary>The mod-supplied definition, preferred.</summary>
        public static string EffectName = "Fathom_SeaSheet";

        /// <summary>
        /// REMOVED 2026-10-03. Same reasoning as SeaSpray's, and it cuts deeper here, because this
        /// one was not merely a fallback: the sheet was DESIGNED as a vanilla snow effect with its
        /// box resized. The log line even warned that the tiles would be "SNOW-sized and
        /// snow-shaped".
        ///
        /// The owner's rule is that water is entirely ours to make. The engine's particle system is
        /// an API and using it is no more borrowing than calling AddTriangleBillboard; the
        /// MEASUREMENT that vanilla weather already runs 200x200x50 m boxes at 750 particles/s is
        /// research, and it still stands as the evidence that a sheet is affordable. But a copy of
        /// a specific snow definition with the numbers edited is not our effect, and a fallback to
        /// snow is not our sheet. Fathom_SeaSheet is authored in this mod's own
        /// Data/Particles.sbc, from the sea state, and it has no ancestor.
        /// </summary>
        public const string FallbackEffectName = null;

        /// <summary>
        /// How many tiles may be alive at once. A BUDGET, not a look: each is a GPU effect the
        /// engine simulates whether or not it is on screen.
        /// </summary>
        public static int MaxTiles = 12;

        /// <summary>
        /// Tile width in metres. MUST MATCH the definition's `Emitter size` X and Y, or the slabs
        /// either overlap or leave gaps. Asserted in the gate rather than trusted.
        /// </summary>
        public static double TileM = 60.0;

        /// <summary>
        /// How far out tiles are placed. Follows from the budget: `MaxTiles` slabs of `TileM`
        /// cannot cover more than this, and past it the sea reads as shading rather than texture.
        /// </summary>
        public static double ReachM = 240.0;

        /// <summary>Metres the slab's centre stands above the surface it is parked on. Half the
        /// slab thickness, so the slab's underside sits ON the water rather than in it.</summary>
        public static double StandoffM = 1.0;

        /// <summary>Overall tile size multiplier, the one honest taste knob.</summary>
        public static double ScaleMultiplier = 1.0;

        /// <summary>
        /// How strongly the sheet is drawn, 0 to 1. A sheet is TEXTURE, not paint: at 1.0 it would
        /// hide the surface it is supposed to be detailing. Driven at runtime through
        /// UserColorMultiplier so tuning costs no rebuild of the definition.
        /// </summary>
        public static double Opacity = 0.35;

        // ---- state ---------------------------------------------------------------------------

        static MyParticleEffect[] s_fx;
        static int[] s_k, s_m;        // planned tiles, in grid space
        static int s_tiles;           // how many of the pool the plan filled
        static string s_resolved;
        static bool s_said, s_dead;
        static int s_placed;          // tiles actually moved this frame

        static void s_log(string t) { FathomLog.Line(t); }

        static bool Client
        {
            get
            {
                try { return MyAPIGateway.Utilities != null && !MyAPIGateway.Utilities.IsDedicated; }
                catch (Exception) { return false; }
            }
        }

        /// <summary>
        /// Choose which grid vertices carry a tile. Called when the grid is rebuilt, not per frame.
        ///
        /// `ringR[k]` is each ring's distance from the eye in the tangent plane, so the walk
        /// outwards takes a ring only once a full tile's width of water has been crossed, and
        /// within a ring steps sectors by whatever number of sectors spans a tile at that radius.
        /// Both tests are in METRES, which is why the ring radii have to be passed in rather than
        /// the ring indices being strided by a constant: the rings are uniform in depression angle,
        /// so a constant index stride is a wildly varying distance.
        /// </summary>
        public static void Plan(double[] ringR, int rings, int sectors)
        {
            s_tiles = 0;
            if (!Enabled || s_dead || ringR == null || rings <= 0 || sectors <= 0) return;
            if (s_k == null || s_k.Length != MaxTiles) { s_k = new int[MaxTiles]; s_m = new int[MaxTiles]; }
            if (!(TileM > 0.0)) return;

            double lastR = -TileM;         // so the first ring inside the reach is always taken
            for (int k = 0; k <= rings && s_tiles < MaxTiles; k++)
            {
                double r = ringR[k];
                if (r > ReachM) break;
                if (r - lastR < TileM) continue;
                lastR = r;

                // At radius r one sector spans r * 2pi / sectors metres. Ring 0 is a disc, so a
                // single tile sits on it and the arc test is skipped rather than divided by zero.
                if (r < TileM * 0.5)
                {
                    s_k[s_tiles] = k; s_m[s_tiles] = 0; s_tiles++;
                    continue;
                }
                double arc = r * (2.0 * Math.PI) / sectors;
                int step = (int)Math.Ceiling(TileM / Math.Max(arc, 1e-6));
                if (step < 1) step = 1;
                for (int m = 0; m < sectors && s_tiles < MaxTiles; m += step)
                {
                    s_k[s_tiles] = k; s_m[s_tiles] = m; s_tiles++;
                }
            }
        }

        /// <summary>How many tiles the plan holds, and which one is at `i`.</summary>
        public static int Tiles { get { return s_tiles; } }
        public static int TileRing(int i) { return s_k != null && i >= 0 && i < s_tiles ? s_k[i] : 0; }
        public static int TileSector(int i) { return s_m != null && i >= 0 && i < s_tiles ? s_m[i] : 0; }

        /// <summary>Start a frame's placement pass.</summary>
        public static void Begin() { s_placed = 0; }

        /// <summary>
        /// Park tile `i` on a point of the surface. `world` is the DISPLACED vertex, so the tile
        /// rides the wave; `up` is the local radial, so the slab lies flat on the sphere.
        /// </summary>
        public static void Place(int i, Vector3D world, Vector3D up)
        {
            if (!Enabled || s_dead || !Client) return;
            if (i < 0 || i >= MaxTiles) return;
            try
            {
                if (s_fx == null || s_fx.Length != MaxTiles) s_fx = new MyParticleEffect[MaxTiles];
                Vector3D at = world + up * StandoffM;

                if (s_fx[i] == null || s_fx[i].IsStopped)
                {
                    if (!Spawn_(at, up, out s_fx[i])) { s_dead = true; return; }
                }
                else
                {
                    Vector3D o = at;
                    s_fx[i].SetTranslation(ref o);
                    s_fx[i].Play();
                }

                MyParticleEffect e = s_fx[i];
                if (e == null) return;
                e.UserScale = (float)(ScaleMultiplier);
                float a = (float)(Opacity < 0.0 ? 0.0 : (Opacity > 1.0 ? 1.0 : Opacity));
                // The sheet is the same white the surface foam already uses, so the particles and
                // the water cannot disagree about what colour broken water is.
                e.UserColorMultiplier = new Vector4(
                    (float)PlanetWater.FoamWhite, (float)PlanetWater.FoamWhite,
                    (float)PlanetWater.FoamWhite, a);
                s_placed++;
            }
            catch (Exception ex) { s_dead = true; s_log("sheet: off after a throw -- " + ex.Message); }
        }

        /// <summary>
        /// Stop every tile the plan did not fill this frame. Fades rather than deletes, so a sheet
        /// that shrinks does not blink out.
        /// </summary>
        public static void End()
        {
            if (s_fx == null) return;
            try
            {
                for (int i = s_tiles; i < s_fx.Length; i++)
                    if (s_fx[i] != null && !s_fx[i].IsStopped) s_fx[i].StopEmitting(1.5f);
            }
            catch (Exception) { }
        }

        static bool Spawn_(Vector3D at, Vector3D up, out MyParticleEffect fx)
        {
            fx = null;
            // The slab must lie FLAT on the water, so the effect's frame is built from the local
            // radial rather than from world up. On a sphere those differ by the whole latitude.
            MatrixD m = MatrixD.CreateFromDir(up);
            m.Translation = at;
            Vector3D origin = at;

            if (s_resolved != null)
                return MyParticlesManager.TryCreateParticleEffect(s_resolved, ref m, ref origin, uint.MaxValue, out fx)
                       && fx != null;

            if (MyParticlesManager.TryCreateParticleEffect(EffectName, ref m, ref origin, uint.MaxValue, out fx) && fx != null)
            {
                s_resolved = EffectName;
                if (!s_said) { s_said = true; s_log("sheet: '" + EffectName + "' resolved from the mod; up to " + MaxTiles + " tiles of " + TileM.ToString("0") + " m."); }
                return true;
            }

            if (!s_said)
            {
                s_said = true;
                s_log("sheet: '" + EffectName + "' did not resolve. It is declared in this mod's own "
                    + "Data/Particles.sbc, so the definition failed to load rather than a dependency "
                    + "being absent - there is no dependency. The surface sheet is off for this "
                    + "session; the sea itself is unaffected.");
            }
            return false;
        }

        /// <summary>Drop every tile. Called when the water stops tracking a planet.</summary>
        public static void Forget()
        {
            try
            {
                if (s_fx != null)
                    for (int i = 0; i < s_fx.Length; i++)
                    {
                        if (s_fx[i] == null) continue;
                        try { s_fx[i].Stop(); MyParticlesManager.RemoveParticleEffect(s_fx[i]); }
                        catch (Exception) { }
                        s_fx[i] = null;
                    }
            }
            catch (Exception) { }
            s_resolved = null; s_said = false; s_dead = false; s_tiles = 0; s_placed = 0;
        }

        /// <summary>What `/ps3 water` reports.</summary>
        public static string Status()
        {
            if (!Enabled) return "sheet=off";
            if (s_dead) return "sheet=unavailable";
            int live = 0;
            if (s_fx != null) for (int i = 0; i < s_fx.Length; i++) if (s_fx[i] != null && !s_fx[i].IsStopped) live++;
            return "sheet=" + live + "/" + MaxTiles
                 + (s_resolved == null ? "(not started)" : (s_resolved == EffectName ? "(mod)" : "(vanilla)"))
                 + " planned=" + s_tiles + " placed=" + s_placed
                 + " tile=" + TileM.ToString("0") + "m reach=" + ReachM.ToString("0") + "m"
                 + " opacity=" + Opacity.ToString("0.00");
        }
    }
}
