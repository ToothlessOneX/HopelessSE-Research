// Crowd (v0.54.0, 2026-11-03): THE GPU ANIMAL LAYER, first in-game test. Owner, 2026-11-03: "we can render as many on the screen as we
// want with gpu shaders and then have them mutate into interactive entities in instances where the player is close enough to make
// contact with them" -- this file is the drawn layer only (no physics, no bot, not counted in the game's 32-bot limit).
// HOW (research/animal_draw_path_study.md, read from the game's IL and shaders):
//   - one RENDER-ONLY entity per group (a pack or herd of up to GroupMax animals) with the game's own Generic instance buffer, the way
//     the game draws its environment items (MyInstancedRenderSector.InstancedModelBuffer): CreateRenderEntity (flags CastShadows |
//     Visible | ForceOldPipeline; no DistanceFade: it shrinks models), CreateRenderInstanceBuffer(Generic), SetInstanceBuffer. The game
//     draws it in the G-buffer, the shadow cascades and the forward pass: its own light, shadow and fog, first and third person alike.
//   - each frame, per group: ONE UpdateRenderInstanceBufferRange (the whole array; the render side ignores the offset) and ONE
//     UpdateRenderObject (the group's matrix follows its centre, so the fp16 instance translation stays small: under 0.02 m steps).
//     Arrays come from a ring of 4: the render thread keeps a reference to the one it was sent.
//   - per animal: the instance matrix (heading on the ground, up = away from the planet centre, scale) and the colour mask
//     x = walk phase offset (cycles), y = log2 rate multiplier, w = vertex id offset knob (0). The walk itself runs on the GPU:
//     FishShader's crowd branch reads the pose from the VAT (Mod/Models/HS_Crowd.vat) bound here at VS t45 in a postfix on
//     MyRenderingPass.Begin (the base of the G-buffer, depth and forward passes), on that pass's own context (passes can be deferred).
//   - ground: each animal asks the planet for the ground under it every GroundEvery frames, staggered (MyPlanet.GetClosestSurfacePointGlobal);
//     between asks it keeps its height (it moves 0.67 m/s x 8/60 s = 9 cm). A probe reports the time of these asks.
// PROBES: crowd.* (groups, animals, update ms, ground asks and ms, VAT load/bind, render ids, faults). /bio crowd [n] | stop | hide | show.
// What else this changes: nothing while no crowd is spawned, except the VAT bind at VS t45 in the mesh passes (no game shader reads t45).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using Sandbox.Game.Entities;
using VRage.Game.Entity;
using Sandbox.Game.World;
using VRage;
using VRageMath;
using VRageMath.PackedVector;
using VRageRender;
using VRageRender.Messages;

namespace HopelessBiosphere
{
    static class Crowd
    {
        internal const int GroupMax = 50, GroundEvery = 8, Ring = 4;
        // THE SWAP (v0.54.1): a drawn animal close enough to touch becomes a BODY -- our own entity (not a bot: not counted in the game's
        // 32-bot limit) with the SAME model, drawn by the SAME VAT branch with the SAME phase (its key colour x = the instance's phase), at
        // the SAME matrix, plus a kinematic capsule the player collides with. Its slot in the group's buffer gets a zero matrix (drawn
        // nowhere). Offline swap check (tools/vat_swap.py): 0 pose jump when the phase is handed over this way (both read the VAT).
        // GAME CHOICE: promote within 12 m, back to drawn beyond 16 m (hysteresis), at most 8 bodies (the closest).
        internal const double PromoteM = 12, DemoteM = 16; internal const int BodyMax = 8;
        // v0.59.0: the animal under the crosshair gets a body out to AimM (GAME CHOICE 300 m, a hunting-rifle range), within AimRadiusM
        // of the aim line (GAME CHOICE 1.2 m: the body plus aim error)
        internal const double AimM = 300, AimRadiusM = 1.2;
        // capsule from the wolf's bind pose (Keen's Wolf01 box: 0.38 x 1.08 x 1.86 m, nose at -Z): spine 0.6 m up, 0.55 m forward to 0.45 m back
        // v0.55.0: species. Model HS_Crowd_<Name>.mwm (tools/crowd_export.py); walk speed = the speed its clip was made or measured at.
        internal sealed class Kind
        {
            public string Name; public float Speed, CapR, Kg; public Vector3 CapA, CapB;
            public double[] PerKm2 = new double[10]; public double MeanGroup = 1;
            public double ClipS = 1.0;
            /// <summary>Health: Keen's wolf has 85 (Stats.sbc WolfHealth) at about 40 kg; others scale with mass^(2/3) (GAME CHOICE: the
            /// area a shot must cross grows with the body's surface, not its volume).</summary>
            public float Health { get { return (float)(85.0 * Math.Pow(Kg / 40.0, 2.0 / 3.0)); } }
            /// <summary>Raw meat items (Keen's MammalMeatRaw, 5 kg each) from one carcass of this mass: field-dressed 78 % of live weight
            /// (Pennsylvania Game Commission deer weight chart, 70-80 %), boneless meat 48.5 % of field-dressed (Ohio DNR venison yield
            /// survey: 52.19 lb from 107.56 lb). Rounded; at least 1.</summary>
            /// v0.69.0: stochastic rounding (whole items of 5 kg, the expected meat right): a 1.2 kg cottontail gives 0.45 kg -> one item in
            /// about 9 % of kills; a wolf's 15.1 kg -> 3 items, 1 time in 50 four. (Was: at least 1 item -- 11 x a rabbit's meat.)
            public int MeatItems(float scale, Random rng) { double x = Kg * scale * scale * scale * 0.78 * 0.4852 / 5.0; int n = (int)Math.Floor(x); return n + (rng.NextDouble() < x - n ? 1 : 0); }   // the walk clip's length (s): the material's WindFrequency is 1 / ClipS   // > 0: a fixed flight distance (GAME CHOICE); 0: the deer's measured temperature rule (FleeM)
            /// <summary>Flight initiation distance from a person on foot. Deer: read from Sutton & Heske 2017 (Human-Wildlife Interactions
            /// 11:86, Fig. 2A, Illinois state parks): FID falls with air temperature along about 72 m at -20 C to 3 m at 40 C -> 49 - 1.15 T,
            /// held to 10-80 m (their measured spread). Used for the deer (Response: Deer rules); wolf and coyote have their own (Response).</summary>
            public double FleeM(double tempC) { if (double.IsNaN(tempC)) tempC = 10; return Math.Max(10, Math.Min(80, 49 - 1.15 * tempC)); }   // wild layer: density by LandCover biome, mean group size
            public string Model { get { return ModelOf(Name); } }
            internal static string ModelOf(string clipName) { return Path.Combine(Plugin.Folder, "Mod", "Models", "HS_Crowd_" + clipName + ".mwm"); }
            /// <summary>v0.61.0: the clips besides the walk (each its own model + VAT blocks, tools/crowd_export.py). Null: none yet.</summary>
            public Gait Run, Idle; Gait _walk;
            /// <summary>v0.69.0: share of calm time spent moving (1 = always walking, the wolf); below 1 the group sits (Idle clip) and moves
            /// in bouts of about BoutS seconds. FreezeStill: when alert it holds still instead of playing its idle (a cottontail freezes).</summary>
            public double MoveShare = 1, BoutS = 2; public bool FreezeStill;
            public Gait Walk { get { return _walk ?? (_walk = new Gait { Name = Name, ClipS = ClipS, Speed = Speed, Rate = 0 }); } }
        }
        /// <summary>One clip of a kind: its model name, its length (s), its ground speed at the shader rate Rate (log2 of the cadence
        /// multiplier, the instance key's y).</summary>
        internal sealed class Gait { public string Name; public double ClipS; public float Speed, Rate; public string Model { get { return Kind.ModelOf(Name); } } }
        /// <summary>The run: Keen's Wolf_Run clip (a gallop, 0.4 s) at the PREFERRED GALLOP of the animal's mass, Heglund & Taylor 1988
        /// (J Exp Biol 138:301, Table 2 and 3): speed 2.78 M^0.176 m/s, stride frequency 4.44 M^-0.156 /s. For the 40 kg wolf that is
        /// 5.3 m/s at 2.50 Hz -- the clip's own 2.5 Hz; its front paws in stance move at 5.8-6.1 m/s (tools/clip_speed.py). The coyote
        /// (14.8 kg, our morph) gallops at 4.5 m/s, 2.92 Hz.</summary>
        static Gait Gallop(string name, double kg, double clipS)
        {
            double v = 2.78 * Math.Pow(kg, 0.176), f = 4.44 * Math.Pow(kg, -0.156);
            return new Gait { Name = name, ClipS = clipS, Speed = (float)v, Rate = (float)(Math.Log(f * clipS) / Math.Log(2)) };
        }
        /// <summary>Standing: Keen's Wolf_Idle_01 (3.33 s, looks round), at its own rate.</summary>
        static Gait Stand(string name, double clipS) { return new Gait { Name = name, ClipS = clipS, Speed = 0, Rate = 0 }; }
        /// <summary>v0.70.0 the snowshoe hare's clip lengths (s), as tools/animal_body.py built them: hop stride 0.348 m at 1.68 m/s, run
        /// stride 1.333 m at 12.1 m/s (Alexander & Jayes 1983 at the rest-pose hip height 0.102 m).</summary>
        const double HareHopS = 0.20720299230395298, HareRunS = 0.1101548629780501;
        /// <summary>v0.71.0 the moose's clip lengths (s), as tools/animal_body.py built them: walk stride 1.580 m at 1.189 m/s (Alexander &
        /// Jayes 1983 at Froude 0.10, hip 1.44 m); gallop at the Heglund & Taylor 1988 frequency of 335 kg, 1.793 Hz.</summary>
        const double MooseWalkS = 1.3293317245539067, MooseRunS = 0.5578584550972521;
        /// <summary>v0.72.0 the caribou's clip lengths (s): walk stride 1.025 m at 0.957 m/s (A&J at Froude 0.10, hip 0.934 m); gallop at
        /// the Heglund & Taylor frequency of 86 kg, 2.216 Hz.</summary>
        const double CaribouWalkS = 1.0704558863945335, CaribouRunS = 0.45123085436795696;
        /// <summary>v0.72.0 the arctic fox's clip lengths (s): walk stride 0.361 m at 0.568 m/s (A&J at Froude 0.10, hip 0.329 m); gallop at
        /// the Heglund & Taylor frequency of 3.65 kg, 3.63 Hz.</summary>
        const double FoxWalkS = 0.6355448808589802, FoxRunS = 0.2756352243561288;
        /// <summary>v0.73.0 the lemming's clip lengths (s): moving stride 0.093 m at 0.808 m/s (A&J, hip 0.030 m); gallop at the Heglund &
        /// Taylor frequency of 50.5 g, 7.07 Hz.</summary>
        const double LemmingWalkS = 0.11559590290803294, LemmingRunS = 0.14136128517536758;
        /// <summary>v0.74.0 temperate rain forest, clip lengths (s) as tools/animal_body.py built them: Roosevelt elk walk 1.098 m stride at
        /// 0.99 m/s (A&J at Froude 0.10, hip 0.995 m), gallop at the H&T frequency of 270 kg; black bear walk at Froude 0.15, gallop at the
        /// H&T frequency of 120 kg; Douglas squirrel moving clip at the H&T trot-gallop speed of 210 g, gallop at the H&T frequency.</summary>
        const double ElkWalkS = 1.1082927920769434, ElkRunS = 0.5393985530269843;
        const double BearWalkS = 0.82663779021576, BearRunS = 0.47530163065825337;
        const double SquirrelWalkS = 0.15052400601841703, SquirrelRunS = 0.1765563084974343;
        /// <summary>v0.75.0 tropical rain forest, clip lengths (s) as tools/animal_body.py built them: peccary and ocelot walk at Froude 0.15,
        /// agouti at Froude 0.15; each gallop at the Heglund & Taylor frequency of its mass (20, 10, 4 kg).</summary>
        const double PeccaryWalkS = 0.6285757055906893, PeccaryRunS = 0.3593996991330764;
        const double OcelotWalkS = 0.6396037436038275, OcelotRunS = 0.32256484217872594;
        const double AgoutiWalkS = 0.41471122426022483, AgoutiRunS = 0.279600786379755;
        /// <summary>v0.76.0 savanna, clip lengths (s) as tools/animal_body.py built them: impala walk at Froude 0.10, hyena at 0.15, each
        /// gallop at the Heglund & Taylor frequency of its mass (45.8, 40 kg); Cape hare hop 1.79 m/s (H&T trot-gallop of 2 kg), run 12.1 m/s.</summary>
        const double ImpalaWalkS = 0.9551332174865583, ImpalaRunS = 0.4089893926039205;
        const double HyenaWalkS = 0.7372073822750395, HyenaRunS = 0.400440862880452;
        const double CapeHareHopS = 0.21630598952138255, CapeHareRunS = 0.11735191922856665;
        /// <summary>v0.77.0 desert, grassland, shrubland, cold desert: clip lengths (s) as tools/animal_body.py built them (the derived specs of
        /// tools/animals/derive.py: mule deer from the elk, kit and gray fox from the arctic fox, pronghorn from the impala, prairie dog and ground
        /// squirrel from the Douglas squirrel; the jackrabbit from the snowshoe hare). Walks as their bases, gallops at the H&T frequency.</summary>
        const double MuleDeerWalkS = 0.8339241700534502, MuleDeerRunS = 0.41332113981293994;
        const double KitFoxWalkS = 0.5749133764939985, KitFoxRunS = 0.25094451595030004;
        const double JackrabbitHopS = 0.2212439150060799, JackrabbitRunS = 0.11240923058612728;
        const double PronghornWalkS = 0.9551332174865583, PronghornRunS = 0.39560019667731455;
        const double PrairieDogWalkS = 0.1877038187846645, PrairieDogRunS = 0.22182156584580687;
        const double GrayFoxWalkS = 0.6296036881133315, GrayFoxRunS = 0.2732227188589201;
        const double GroundSquirrelWalkS = 0.173577285095098, GroundSquirrelRunS = 0.2045834303769015;
        internal static readonly Kind[] Kinds = {
            // wolf: Keen's Wolf_Walk; 0.669 m/s measured from its paws (tools/vat_crowd.py). Capsule from Keen's Wolf01 box (0.38 x 1.08 x 1.86 m).
            // Mass: adult grey wolf 30-60 kg (Mech & Boitani 2003); kinematic body, so the mass is only for the record.
            new Kind { Name = "Wolf", Speed = 0.669f, CapA = new Vector3(0, 0.6f, -0.55f), CapB = new Vector3(0, 0.6f, 0.45f), CapR = 0.3f, Kg = 40f, ClipS = 1.0,   // response to the player: Core/Animals/Response.cs (Wam et al. 2014)
                // boreal: 39 wolves per 1000 km2 (Bearville, north-central Minnesota; the HopelessWolves calibration, Core/Animals); packs of six
                PerKm2 = new double[] { 0, 0.039, 0, 0, 0, 0, 0, 0, 0, 0 }, MeanGroup = 6 },
            // deer: OUR walk (tools/gait_author.py: Alexander & Jayes 1983 stride and duty factors, diagonality 25 % after Cartmill et al. 2002)
            // at 0.808 m/s (the wolf clip's Froude number at the deer's 1.0 m hip height). Capsule from Keen's ME_deer box (0.40 x 1.52 x 1.96 m).
            new Kind { Name = "Deer", Speed = 0.808f, CapA = new Vector3(0, 0.85f, -0.6f), CapB = new Vector3(0, 0.85f, 0.5f), CapR = 0.3f, Kg = 55f, ClipS = 1.1804390806137015,
                // deciduous: 3.6 deer per km2 in winter, the middle of the pre-settlement 3.1-4.2 (McCabe & McCabe 1984, as cited by the West
                // Virginia DNR deer plan 2012; research/deciduous_animals.md): a forest with its predators and no modern culling. The modern
                // eastern US mean, 6.9 in 1996 (Hanberry & Abrams 2019), is a herd without large predators. Group size 3: GAME CHOICE.
                PerKm2 = new double[] { 0, 0, 3.6, 0, 0, 0, 0, 0, 0, 0 }, MeanGroup = 3 },
            // coyote: OUR model body (tools/morph_coyote.py: Keen's wolf at the Maine coyote's measured size, Gese & Bekoff 2004; coat from a
            // photo) on Keen's wolf walk; 0.562 m/s measured from its own paws. Density: 0.175/km2, the resident packs of our coyote model
            // (Core/Animals/EnergyPack.cs; Cape Cod, Way et al. 2009). Group 2: GAME CHOICE (packs of 3-4 often travel apart).
            // Mass 14.8 kg (Maine mean). Capsule = the wolf's x 0.65.
            new Kind { Name = "Coyote", Speed = 0.562f, CapA = new Vector3(0, 0.4f, -0.36f), CapB = new Vector3(0, 0.4f, 0.3f), CapR = 0.2f, Kg = 14.8f, ClipS = 1.0,   // response to the player: Core/Animals/Response.cs (Breck et al. 2019)
                // v0.77.0 also grassland 0.5/km2 (GAME CHOICE inside the 0.2-2.3/km2 of Knowlton et al. 1999, as cited by the Dugway study) and
                // cold desert 0.07/km2 (Dugway Proving Ground, Great Basin, fecal-DNA spatial capture-recapture 2013-14: 0.065-0.079/km2).
                PerKm2 = new double[] { 0, 0, 0.175, 0, 0, 0, 0, 0.5, 0, 0.07 }, MeanGroup = 2 },
            // v0.69.0 eastern cottontail: OUR model and clips (tools/animal_body.py, tools/animals/cottontail.py: shape on the owner's standing
            // photo, measured sizes, half-bound gait). Walk = the hop at 1.60 m/s (Heglund & Taylor 1988 slowest gallop of 1.2 kg), Run = 8.1 m/s
            // (top speed, 29-40 km/h), Idle = sitting, nibbling. Mass 1.2 kg (ADW 0.8-1.53). Density 0.25/ha in the deciduous forest: the
            // value the coyote energy model already uses (Core/Animals/EnergyPack.cs: about 1/ha at forest edges, none measured inside the
            // forest). Solitary. Capsule from the body: 0.47 m long, back 0.24 m.
            // GAME CHOICES (no measured value found): moving 15 % of calm time in bouts of about 1.5 s (a rabbit sits and feeds, hops a few
            // times, sits again); it freezes when alert.
            new Kind { Name = "Cottontail", Speed = 1.60f, CapA = new Vector3(0, 0.13f, -0.12f), CapB = new Vector3(0, 0.13f, 0.14f), CapR = 0.08f, Kg = 1.2f, ClipS = 0.245,
                PerKm2 = new double[] { 0, 0, 25, 0, 0, 0, 0, 0, 0, 0 }, MeanGroup = 1, MoveShare = 0.15, BoutS = 1.5, FreezeStill = true },
            // v0.70.0 snowshoe hare (boreal): OUR model (tools/animals/snowshoe_hare.py: shape on a Wikimedia Commons photo, Cephas CC BY-SA 4.0;
            // sizes from ADW: 1.43-1.55 kg, hind foot 117-147 mm). Walk = the hop at 1.68 m/s (Heglund & Taylor 1988 trot-gallop speed of
            // 1.5 kg), Run = 12.1 m/s ("up to 27 mile per hour", ADW), Idle = sitting. DENSITY: Kluane (Yukon) control grids, Krebs et al.
            // (Kluane book ch. 8): peak spring 1.6-2.0 hares/ha (autumn up to 3.1), low 0.01-0.1/ha; the cycle is about 10 years. GAME CHOICE:
            // 0.25/ha = 25/km2, a mid-cycle value (about the geometric middle of peak and low); no cycle simulated yet. Solitary.
            // GAME CHOICES as the cottontail: moving 15 % of calm time in bouts of about 1.5 s; it freezes when alert (crypsis).
            new Kind { Name = "SnowshoeHare", Speed = 1.68f, CapA = new Vector3(0, 0.12f, -0.15f), CapB = new Vector3(0, 0.12f, 0.15f), CapR = 0.08f, Kg = 1.5f, ClipS = HareHopS,
                PerKm2 = new double[] { 0, 25, 0, 0, 0, 0, 0, 0, 0, 0 }, MeanGroup = 1, MoveShare = 0.15, BoutS = 1.5, FreezeStill = true },
            // v0.71.0 moose (boreal), an adult cow: OUR model (tools/animals/moose.py: shape on a Wikimedia Commons photo, KimonBerlin CC BY-SA
            // 2.0; ADW sizes: cows 270-400 kg, 2.3-3.0 m long). Walk 1.19 m/s (Froude 0.10: GAME CHOICE browsing walk), Run = the Heglund &
            // Taylor preferred gallop of 335 kg, Idle = standing, browsing. DENSITY: 0.04-0.4 moose/km2 where wolves and bears hunt them
            // (Gasaway et al. 1992); GAME CHOICE 0.13/km2, the geometric middle. GROUP: FEIS (Jackson Hole) 58 % single, 26 % pairs, 16 % three
            // or more -> mean group 1.6. Capsule from the body: 2.6 m long, back 1.85 m.
            new Kind { Name = "Moose", Speed = 1.189f, CapA = new Vector3(0, 1.15f, -0.85f), CapB = new Vector3(0, 1.15f, 0.9f), CapR = 0.5f, Kg = 335f, ClipS = MooseWalkS,
                PerKm2 = new double[] { 0, 0.13, 0, 0, 0, 0, 0, 0, 0, 0 }, MeanGroup = 1.6 },
            // v0.72.0 barren-ground caribou (tundra), a cow: OUR model (tools/animals/caribou.py: shape on a USFWS photo, public domain, ANWR;
            // 86 kg: Beverly herd mature cows). Walk 0.96 m/s (Froude 0.10: GAME CHOICE as the moose), Run = the Heglund & Taylor preferred
            // gallop of 86 kg, Idle = standing, grazing. DENSITY: precalving May 1983, northeastern mainland NWT: study-area mean about
            // 0.35/km2 (strata 0.064-1.02; Arctic journal 65093). GROUP: gregarious (ADW); measured mean group sizes only in figures (Cameron
            // et al. 1979) -> GAME CHOICE 8. Capsule from the body: 1.75 m long, back 1.0 m.
            new Kind { Name = "Caribou", Speed = 0.957f, CapA = new Vector3(0, 0.75f, -0.5f), CapB = new Vector3(0, 0.75f, 0.6f), CapR = 0.3f, Kg = 86f, ClipS = CaribouWalkS,
                PerKm2 = new double[] { 0.35, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, MeanGroup = 8 },
            // v0.72.0 arctic fox (tundra): OUR model (tools/animals/arctic_fox.py: shape on a Wikimedia Commons photo, Billy Lindblom CC BY 2.0,
            // Svalbard; 3.65 kg, head-body 0.60 m: HMW). Walk 0.57 m/s (Froude 0.10: GAME CHOICE), Run = the Heglund & Taylor preferred gallop
            // of 3.65 kg, Idle = standing, nose to the ground. DENSITY: Erkuta, low-Arctic Yamal (BMC Ecol. 2017): 1.6 breeding dens per
            // 100 km2 (0-6 by year), 17 dens per 100 km2 in all -> GAME CHOICE 0.05 adults/km2 (two adults a breeding den plus non-breeders).
            // Forages alone: group 1 (GAME CHOICE). Capsule from the body: 0.6 m long (and the tail), back 0.43 m.
            new Kind { Name = "ArcticFox", Speed = 0.568f, CapA = new Vector3(0, 0.3f, -0.18f), CapB = new Vector3(0, 0.3f, 0.2f), CapR = 0.12f, Kg = 3.65f, ClipS = FoxWalkS,
                PerKm2 = new double[] { 0.05, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, MeanGroup = 1 },
            // v0.73.0 brown lemming (tundra): OUR model (tools/animals/lemming.py: sizes from museum specimens, n 65-76 adults: 50.5 g, 136 mm;
            // shape on a Lemmus lemmus museum mount, coat from a wild L. trimucronatus photo). Moving clip 0.81 m/s (the Heglund & Taylor
            // trot-gallop speed of 50.5 g: GAME CHOICE, they scurry), Run = the H&T preferred gallop of 50.5 g, Idle = sitting, nose down.
            // DENSITY: peaks "usually 10-15 ind/ha" in the Canadian Arctic (Fauteux et al. 2015), cycles of about 3.8 years at Barrow (Holt
            // 2025) -> GAME CHOICE 0.5/ha = 50/km2 (low-to-middle of the cycle; no cycle simulated yet; a crowd of 1000+/km2 near the player
            // would cost too many draw groups). Solitary; moves in short dashes (15 % of calm time, bouts of 1 s: GAME CHOICE), freezes.
            new Kind { Name = "Lemming", Speed = 0.808f, CapA = new Vector3(0, 0.035f, -0.04f), CapB = new Vector3(0, 0.035f, 0.05f), CapR = 0.03f, Kg = 0.0505f, ClipS = LemmingWalkS,
                PerKm2 = new double[] { 50, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, MeanGroup = 1, MoveShare = 0.15, BoutS = 1.0, FreezeStill = true },
            // v0.74.0 Roosevelt elk (temperate rain forest), a cow: OUR model (tools/animals/roosevelt_elk.py: shape on a Wikimedia Commons
            // photo, David J. Stang CC BY-SA 4.0; 270 kg: cows 261-283 kg, Robb 2001 via Wikipedia; NPS: females 272-317 kg). Walk 0.99 m/s
            // (Froude 0.10: GAME CHOICE as the moose), Run = the H&T preferred gallop of 270 kg, Idle = standing, grazing. DENSITY: Olympic NP
            // old-growth valleys, helicopter census 1985-86: observed 8.0-11.6 elk/km2 (Houston, Moorhead & Olson, USGS 70194135) -> 8.0 (the
            // low end: the valleys are the best range). GROUP: Hoh Rain Forest cows "in herds of around 20" (NPS Olympic) -> 20.
            // Capsule from the body: 2.35 m long, back 1.42 m.
            new Kind { Name = "RooseveltElk", Speed = 0.991f, CapA = new Vector3(0, 0.95f, -0.75f), CapB = new Vector3(0, 0.95f, 0.75f), CapR = 0.4f, Kg = 270f, ClipS = ElkWalkS,
                PerKm2 = new double[] { 0, 0, 0, 8.0, 0, 0, 0, 0, 0, 0 }, MeanGroup = 20 },
            // v0.74.0 American black bear (temperate rain forest), a female: OUR model (tools/animals/black_bear.py: shape on a Wikimedia Commons
            // photo, Dwayne Reilander CC BY-SA 4.0; head-body 1.5 m, 120 kg: females 90-140 kg, Nowak 1991). Walk 0.97 m/s (Froude 0.15:
            // GAME CHOICE), Run = the H&T preferred gallop of 120 kg, Idle = standing, nose down. DENSITY: Olympic Peninsula GMU 615, 2022:
            // 31.2 bears/100 km2 (95 % CI 17.4-44.0; WDFW 2023, hair snares and spatial capture-recapture) -> 0.312/km2. Solitary: group 1.
            // Capsule from the body: 1.5 m long, back 0.91 m.
            new Kind { Name = "BlackBear", Speed = 0.966f, CapA = new Vector3(0, 0.55f, -0.5f), CapB = new Vector3(0, 0.55f, 0.45f), CapR = 0.33f, Kg = 120f, ClipS = BearWalkS,
                PerKm2 = new double[] { 0, 0, 0, 0.312, 0, 0, 0, 0, 0, 0 }, MeanGroup = 1 },
            // v0.74.0 Douglas squirrel (temperate rain forest): OUR model (tools/animals/douglas_squirrel.py: sizes ADW, shape and coat on a
            // Wikimedia Commons photo, VJAnderson CC BY-SA 4.0; 210 g). Moving clip 1.10 m/s (the H&T trot-gallop speed of 210 g: GAME CHOICE,
            // they scamper), Run = the H&T preferred gallop, Idle = sitting, nose down. DENSITY: 0.4/ha in late-seral forest (Carey 1995, via
            // Carey 2002) -> 40/km2. Territorial, alone: group 1. Moves in short dashes (30 % of calm time, bouts of 2 s: GAME CHOICE), freezes.
            new Kind { Name = "DouglasSquirrel", Speed = 1.099f, CapA = new Vector3(0, 0.05f, -0.07f), CapB = new Vector3(0, 0.05f, 0.08f), CapR = 0.045f, Kg = 0.21f, ClipS = SquirrelWalkS,
                PerKm2 = new double[] { 0, 0, 0, 40, 0, 0, 0, 0, 0, 0 }, MeanGroup = 1, MoveShare = 0.3, BoutS = 2.0, FreezeStill = true },
            // v0.75.0 collared peccary (tropical rain forest): OUR model (tools/animals/peccary.py: shape on a Commons photo, Alan Vernon
            // CC BY 2.0; 20 kg, head-body 0.80 m: Ultimate Ungulate 14-31 kg, 80-105 cm). Walk 0.73 m/s (Froude 0.15: GAME CHOICE), Run =
            // the H&T preferred gallop of 20 kg, Idle = rooting. DENSITY: 1.24/km2 mean over 33 Peruvian Amazon localities (0-6.7; Folia
            // Amazonica, IIAP, fixed-width transects); GROUP: mean 5 (1-15), same study. Capsule from the body: 0.8 m long, back 0.51 m.
            new Kind { Name = "Peccary", Speed = 0.735f, CapA = new Vector3(0, 0.33f, -0.3f), CapB = new Vector3(0, 0.33f, 0.3f), CapR = 0.18f, Kg = 20f, ClipS = PeccaryWalkS,
                PerKm2 = new double[] { 0, 0, 0, 0, 1.24, 0, 0, 0, 0, 0 }, MeanGroup = 5 },
            // v0.75.0 ocelot (tropical rain forest): OUR model (tools/animals/ocelot.py: museum sizes (iDigBio, head-body 0.75 m), shape on a
            // Commons photo, Dick Culbert CC BY 2.0; 10 kg: IUCN Cat SG 8-15.1 kg). Walk 0.75 m/s (Froude 0.15: GAME CHOICE), Run = the
            // H&T preferred gallop of 10 kg, Idle = standing, sniffing. DENSITY: 24.84 (SE 6.27) per 100 km2, Amana Reserve, central
            // Amazonia (camera traps, spatial capture-recapture; PubMed 27191598) -> 0.248/km2. Solitary: group 1.
            new Kind { Name = "Ocelot", Speed = 0.747f, CapA = new Vector3(0, 0.3f, -0.28f), CapB = new Vector3(0, 0.3f, 0.3f), CapR = 0.13f, Kg = 10f, ClipS = OcelotWalkS,
                PerKm2 = new double[] { 0, 0, 0, 0, 0.248, 0, 0, 0, 0, 0 }, MeanGroup = 1 },
            // v0.75.0 red-rumped agouti (tropical rain forest): OUR model (tools/animals/agouti.py: shape on a Commons photo, Nick Block
            // CC BY 4.0; 4 kg, 0.55 m: 3-5.9 kg, 49-64 cm, secondary). Walk 0.48 m/s (Froude 0.15: GAME CHOICE), Run = the H&T preferred
            // gallop of 4 kg, Idle = feeding, nose down. DENSITY: 19-28/km2 island-wide on Trinidad (7-44 between sites; Mammalia
            // 2020-0093, DISTANCE transects) -> 19 (the low end: Trinidad is hunted but the mainland has more predators: GAME CHOICE).
            // Solitary or in pairs: group 1 (GAME CHOICE); feeds in short moves (40 % of calm time, bouts of 3 s: GAME CHOICE), freezes.
            new Kind { Name = "Agouti", Speed = 0.485f, CapA = new Vector3(0, 0.16f, -0.2f), CapB = new Vector3(0, 0.16f, 0.22f), CapR = 0.09f, Kg = 4f, ClipS = AgoutiWalkS,
                PerKm2 = new double[] { 0, 0, 0, 0, 19, 0, 0, 0, 0, 0 }, MeanGroup = 1, MoveShare = 0.4, BoutS = 3.0, FreezeStill = true },
            // v0.76.0 impala (savanna), a ram: OUR model (tools/animals/impala.py: shape on a Commons photo, Warren Garst CC BY-SA 4.0;
            // 45.8 kg: museum specimen median, iDigBio n 13). Walk 0.85 m/s (Froude 0.10: GAME CHOICE), Run = the H&T preferred gallop,
            // Idle = grazing. DENSITY: Kruger NP 2012 distance sampling 158,220-228,012 impala (SANBI Red List) over 19,485 km2 -> 8.1-11.7,
            // 9.9/km2. GROUP: NOT FOUND -> GAME CHOICE 15 (breeding herds). Capsule from the body: 1.15 m long, back 0.9 m.
            new Kind { Name = "Impala", Speed = 0.854f, CapA = new Vector3(0, 0.62f, -0.45f), CapB = new Vector3(0, 0.62f, 0.45f), CapR = 0.25f, Kg = 45.8f, ClipS = ImpalaWalkS,
                PerKm2 = new double[] { 0, 0, 0, 0, 0, 9.9, 0, 0, 0, 0 }, MeanGroup = 15 },
            // v0.76.0 spotted hyena (savanna): OUR model (tools/animals/hyena.py: shape on a Commons photo, Bernard Dupont CC BY-SA 2.0;
            // 40 kg: specimens 38.6 kg, n 2). Walk 0.86 m/s (Froude 0.15: GAME CHOICE), Run = the H&T preferred gallop of 40 kg, Idle =
            // standing, sniffing. DENSITY: Phinda Private Game Reserve 2014 capture-recapture 8.8/100 km2 (Kruger 2-20; SANBI Red List,
            // Crocuta crocuta) -> 0.088/km2. GROUP: clans forage alone or in small groups -> GAME CHOICE 2. Capsule: 1.16 m long, 0.75 m.
            new Kind { Name = "Hyena", Speed = 0.861f, CapA = new Vector3(0, 0.5f, -0.45f), CapB = new Vector3(0, 0.5f, 0.45f), CapR = 0.25f, Kg = 40f, ClipS = HyenaWalkS,
                PerKm2 = new double[] { 0, 0, 0, 0, 0, 0.088, 0, 0, 0, 0 }, MeanGroup = 2 },
            // v0.76.0 Cape hare (savanna): OUR model (tools/animals/cape_hare.py: the snowshoe hare spec scaled to 2.0 kg (1.5-2.5 kg,
            // krugerpark.co.za), longer ears and the coat measured on a Commons photo, Haplochromis CC BY-SA 3.0). Hop 1.79 m/s (H&T
            // trot-gallop of 2 kg), Run 12.1 m/s (the snowshoe's: no Cape hare speed found), Idle = sitting. DENSITY: Benfontein Game Farm,
            // Northern Cape: 16.5/km2 (4.7-24.8 in South Africa; SANBI Red List, Lepus) -> 16.5. Solitary, freezes (as the cottontail).
            new Kind { Name = "CapeHare", Speed = 1.79f, CapA = new Vector3(0, 0.12f, -0.12f), CapB = new Vector3(0, 0.12f, 0.12f), CapR = 0.1f, Kg = 2.0f, ClipS = CapeHareHopS,
                PerKm2 = new double[] { 0, 0, 0, 0, 0, 16.5, 0, 0, 0, 0 }, MeanGroup = 1, MoveShare = 0.15, BoutS = 1.5, FreezeStill = true },
            // v0.77.0 mule deer (desert; shrubland), a doe: OUR model (tools/animals/mule_deer.py, derived from the elk: 49 kg, museum specimens
            // n 11). Walk at Froude 0.10, Run = the H&T preferred gallop, Idle = grazing. DENSITY: desert: Belmont Mountains, Arizona 0.5/km2
            // (Albert & Krausman 1993, as cited in Calif. Fish Game 92:55; Imperial County 0.05-0.13); shrubland: Santa Catalina Island
            // chaparral and coastal sage 6.3-16.9/km2 (escholarship 847923z8) -> 6.3 (the low end: an island without predators). GROUP: GAME CHOICE 3.
            new Kind { Name = "MuleDeer", Speed = 0.746f, CapA = new Vector3(0, 0.55f, -0.45f), CapB = new Vector3(0, 0.55f, 0.45f), CapR = 0.25f, Kg = 49f, ClipS = MuleDeerWalkS,
                PerKm2 = new double[] { 0, 0, 0, 0, 0, 0, 0.5, 0, 6.3, 0 }, MeanGroup = 3 },
            // v0.77.0 kit fox (desert): OUR model (tools/animals/kit_fox.py, derived from the arctic fox: museum sizes, head-body 0.49 m, 2.0 kg).
            // DENSITY: Upper Chuckwalla Valley (Colorado Desert, California) 0.18 +- 0.05/km2, 2012-14 capture-recapture (core.ac.uk 79651451;
            // other sites 0.14-1.57). Solitary forager: group 1.
            new Kind { Name = "KitFox", Speed = 0.514f, CapA = new Vector3(0, 0.22f, -0.15f), CapB = new Vector3(0, 0.22f, 0.16f), CapR = 0.1f, Kg = 2.0f, ClipS = KitFoxWalkS,
                PerKm2 = new double[] { 0, 0, 0, 0, 0, 0, 0.18, 0, 0, 0 }, MeanGroup = 1 },
            // v0.77.0 black-tailed jackrabbit (desert; cold desert): OUR model (tools/animals/jackrabbit.py, from the snowshoe hare: 2.38 kg, ears
            // 127 mm, museum specimens). Hop 1.88 m/s (H&T trot-gallop of 2.38 kg), Run 15.6 m/s ("30-35 mph", ADW). DENSITY: cold desert:
            // Utah 100/km2 (California Wildlife Habitat Relationships, CDFW); hot desert: NOT FOUND -> GAME CHOICE 20/km2. Solitary, freezes.
            new Kind { Name = "Jackrabbit", Speed = 1.88f, CapA = new Vector3(0, 0.14f, -0.13f), CapB = new Vector3(0, 0.14f, 0.13f), CapR = 0.11f, Kg = 2.38f, ClipS = JackrabbitHopS,
                PerKm2 = new double[] { 0, 0, 0, 0, 0, 0, 20, 0, 0, 100 }, MeanGroup = 1, MoveShare = 0.15, BoutS = 1.5, FreezeStill = true },
            // v0.77.0 pronghorn (grassland; cold desert), a buck: OUR model (tools/animals/pronghorn.py, from the impala: 37 kg, museum specimens).
            // DENSITY: Wyoming Basins (sagebrush steppe and grassland) 0.04/ha = 4/km2 (95 % CI 3-5; Leu et al. 2011, USGS WBEA ch. 8) -> 4 in
            // both. GROUP: NOT FOUND -> GAME CHOICE 8.
            new Kind { Name = "Pronghorn", Speed = 0.854f, CapA = new Vector3(0, 0.62f, -0.45f), CapB = new Vector3(0, 0.62f, 0.45f), CapR = 0.25f, Kg = 37f, ClipS = PronghornWalkS,
                PerKm2 = new double[] { 0, 0, 0, 0, 0, 0, 0, 4, 0, 4 }, MeanGroup = 8 },
            // v0.77.0 black-tailed prairie dog (grassland): OUR model (tools/animals/prairie_dog.py, from the Douglas squirrel: 907 g, museum
            // specimens). DENSITY: 1.03-6.45/ha inside colonies (San Pedro basin, Sonora; USFS treesearch 44482); the share of land in colonies
            // NOT FOUND -> GAME CHOICE 5 % at 3.5/ha = 17.5/km2, in groups of 10 (a coterie). Moves in short dashes, freezes.
            new Kind { Name = "PrairieDog", Speed = 1.508f, CapA = new Vector3(0, 0.06f, -0.08f), CapB = new Vector3(0, 0.06f, 0.09f), CapR = 0.06f, Kg = 0.907f, ClipS = PrairieDogWalkS,
                PerKm2 = new double[] { 0, 0, 0, 0, 0, 0, 0, 17.5, 0, 0 }, MeanGroup = 10, MoveShare = 0.3, BoutS = 2.0, FreezeStill = true },
            // v0.77.0 gray fox (shrubland): OUR model (tools/animals/gray_fox.py, from the arctic fox: 3.45 kg, head-body 0.59 m, museum specimens).
            // DENSITY: Pelee Island, Ontario 1.4/km2 ("very much within the range of measured densities from U.S. populations"; COSEWIC; from
            // field observations, not mark-recapture) -> 1.4. Solitary: group 1.
            new Kind { Name = "GrayFox", Speed = 0.563f, CapA = new Vector3(0, 0.26f, -0.2f), CapB = new Vector3(0, 0.26f, 0.2f), CapR = 0.12f, Kg = 3.45f, ClipS = GrayFoxWalkS,
                PerKm2 = new double[] { 0, 0, 0, 0, 0, 0, 0, 0, 1.4, 0 }, MeanGroup = 1 },
            // v0.77.0 California ground squirrel (shrubland): OUR model (tools/animals/ground_squirrel.py, from the Douglas squirrel: 540 g).
            // DENSITY: 32 adults/ha in colonies (Concord Naval Weapons Station; Loredo-Prendeville et al. 1994, via CalEcotox) -> GAME CHOICE
            // 50/km2 over the shrubland (colonies on its open edges). Moves in short dashes, freezes.
            new Kind { Name = "GroundSquirrel", Speed = 1.348f, CapA = new Vector3(0, 0.06f, -0.08f), CapB = new Vector3(0, 0.06f, 0.09f), CapR = 0.05f, Kg = 0.54f, ClipS = GroundSquirrelWalkS,
                PerKm2 = new double[] { 0, 0, 0, 0, 0, 0, 0, 0, 50, 0 }, MeanGroup = 1, MoveShare = 0.3, BoutS = 2.0, FreezeStill = true },
        };
        static Crowd()
        {
            foreach (var k in Kinds)
                if (k.Name == "Wolf" || k.Name == "Coyote") { k.Run = Gallop(k.Name + "Run", k.Kg, 0.4); k.Idle = Stand(k.Name + "Idle", 10.0 / 3.0); }
                else if (k.Name == "Cottontail") { k.Run = new Gait { Name = "CottontailRun", ClipS = 0.146, Speed = 8.1f, Rate = 0 }; k.Idle = Stand("CottontailIdle", 3.0); }
                else if (k.Name == "Moose") { k.Run = Gallop("MooseRun", k.Kg, MooseRunS); k.Idle = Stand("MooseIdle", 6.0); }
                else if (k.Name == "Caribou") { k.Run = Gallop("CaribouRun", k.Kg, CaribouRunS); k.Idle = Stand("CaribouIdle", 6.0); }
                else if (k.Name == "ArcticFox") { k.Run = Gallop("ArcticFoxRun", k.Kg, FoxRunS); k.Idle = Stand("ArcticFoxIdle", 6.0); }
                else if (k.Name == "Lemming") { k.Run = Gallop("LemmingRun", k.Kg, LemmingRunS); k.Idle = Stand("LemmingIdle", 6.0); }
                else if (k.Name == "RooseveltElk") { k.Run = Gallop("RooseveltElkRun", k.Kg, ElkRunS); k.Idle = Stand("RooseveltElkIdle", 6.0); }
                else if (k.Name == "BlackBear") { k.Run = Gallop("BlackBearRun", k.Kg, BearRunS); k.Idle = Stand("BlackBearIdle", 6.0); }
                else if (k.Name == "DouglasSquirrel") { k.Run = Gallop("DouglasSquirrelRun", k.Kg, SquirrelRunS); k.Idle = Stand("DouglasSquirrelIdle", 6.0); }
                else if (k.Name == "Peccary") { k.Run = Gallop("PeccaryRun", k.Kg, PeccaryRunS); k.Idle = Stand("PeccaryIdle", 6.0); }
                else if (k.Name == "Ocelot") { k.Run = Gallop("OcelotRun", k.Kg, OcelotRunS); k.Idle = Stand("OcelotIdle", 6.0); }
                else if (k.Name == "Agouti") { k.Run = Gallop("AgoutiRun", k.Kg, AgoutiRunS); k.Idle = Stand("AgoutiIdle", 6.0); }
                else if (k.Name == "Impala") { k.Run = Gallop("ImpalaRun", k.Kg, ImpalaRunS); k.Idle = Stand("ImpalaIdle", 6.0); }
                else if (k.Name == "Hyena") { k.Run = Gallop("HyenaRun", k.Kg, HyenaRunS); k.Idle = Stand("HyenaIdle", 6.0); }
                else if (k.Name == "CapeHare") { k.Run = new Gait { Name = "CapeHareRun", ClipS = CapeHareRunS, Speed = 12.1f, Rate = 0 }; k.Idle = Stand("CapeHareIdle", 3.0); }
                else if (k.Name == "MuleDeer") { k.Run = Gallop("MuleDeerRun", k.Kg, MuleDeerRunS); k.Idle = Stand("MuleDeerIdle", 6.0); }
                else if (k.Name == "KitFox") { k.Run = Gallop("KitFoxRun", k.Kg, KitFoxRunS); k.Idle = Stand("KitFoxIdle", 6.0); }
                else if (k.Name == "Jackrabbit") { k.Run = new Gait { Name = "JackrabbitRun", ClipS = JackrabbitRunS, Speed = 15.6f, Rate = 0 }; k.Idle = Stand("JackrabbitIdle", 3.0); }
                else if (k.Name == "Pronghorn") { k.Run = Gallop("PronghornRun", k.Kg, PronghornRunS); k.Idle = Stand("PronghornIdle", 6.0); }
                else if (k.Name == "PrairieDog") { k.Run = Gallop("PrairieDogRun", k.Kg, PrairieDogRunS); k.Idle = Stand("PrairieDogIdle", 6.0); }
                else if (k.Name == "GrayFox") { k.Run = Gallop("GrayFoxRun", k.Kg, GrayFoxRunS); k.Idle = Stand("GrayFoxIdle", 6.0); }
                else if (k.Name == "GroundSquirrel") { k.Run = Gallop("GroundSquirrelRun", k.Kg, GroundSquirrelRunS); k.Idle = Stand("GroundSquirrelIdle", 6.0); }
                else if (k.Name == "SnowshoeHare") { k.Run = new Gait { Name = "SnowshoeHareRun", ClipS = HareRunS, Speed = 12.1f, Rate = 0 }; k.Idle = Stand("SnowshoeHareIdle", 3.0); }
        }
        internal static Kind FindKind(string w) { foreach (var k in Kinds) if (k.Name.StartsWith(w ?? "", StringComparison.OrdinalIgnoreCase) && (w ?? "").Length > 0) return k; return null; }
        internal static string Fault, Note = "no crowd";
        internal static bool Hidden;

        internal sealed class Group
        {
            public uint RenderId = uint.MaxValue, BufferId = uint.MaxValue; public int N; public MyPlanet Planet; public Vector3D Centre;
            public Vector3D[] Pos; public Vector3[] Fwd; public float[] Scale, Phase, Turn; public double Heading;
            public readonly MyInstanceData[][] Arrays = new MyInstanceData[Ring][]; public int RingI;
            public MyEntity[] Body; public WaterView Water; public Kind K; public bool Wild;
            public bool Fleeing; public Vector3D LastCentre; public double TempC = double.NaN; public float Rate = 0;
            public bool[] Dead; public string CellKey;
            public HopelessBiosphere.Animals.Response R; public bool Hit, Holding; public float[] HoldP;
            public HopelessBiosphere.Animals.Pack Pack; public HopelessBiosphere.Animals.Animal[] Animals;   // v0.60.0: the wolf simulation's pack (Game/WolfLife)
            public long MeatId; public double FeedT;
            public double BoutT; public bool Moving;   // v0.69.0 bouts of a sitting kind
            public Gait Cur; public string Model { get { return (Cur ?? K.Walk).Model; } }   // v0.61.0: the clip now shown   // v0.59.0: measured response to the player (Core/Animals/Response.cs)   // v0.59.0 hunting: killed animals stay out of the group (and of their wild cell)   // v0.58.0 flight from the player
        }
        static readonly List<Group> _groups = new List<Group>();
        static readonly Random _rng = new Random(20261103);
        static long _frame;



        // ---------------------------------------------------------------- spawn / stop (game thread, chat command)
        internal static string Spawn(int n, Kind kind = null)
        {
            if (!Plugin.Settings.CrowdOn) return "crowd.on = 0 in the settings: no crowd";
            kind = kind ?? Kinds[0];
            if (!File.Exists(kind.Model)) return "crowd model missing: " + kind.Model;
            var ch = MySession.Static != null ? MySession.Static.LocalCharacter : null;
            Vector3D me = ch != null ? ch.PositionComp.GetPosition() : MySector.MainCamera != null ? MySector.MainCamera.Position : Vector3D.Zero;
            var planet = MyGamePruningStructure.GetClosestPlanet(me);
            if (planet == null) return "no planet near you";
            Stop();
            n = Math.Max(1, Math.Min(n, 5000)); var sw = Stopwatch.StartNew(); int made = 0;
            Vector3D up0 = Vector3D.Normalize(me - planet.PositionComp.GetPosition());
            Vector3D east = Vector3D.Normalize(Vector3D.Cross(up0, Math.Abs(up0.Y) < 0.9 ? Vector3D.Up : Vector3D.Right)), north = Vector3D.Cross(east, up0);
            while (made < n)
            {
                int k = Math.Min(GroupMax, n - made); var g = new Group { N = k, Planet = planet, Pos = new Vector3D[k], Fwd = new Vector3[k], Scale = new float[k], Phase = new float[k], Turn = new float[k], Body = new MyEntity[k], Dead = new bool[k], Water = WaterOf(planet), K = kind };
                double r = 30 + 170 * Math.Sqrt(_rng.NextDouble()), a = _rng.NextDouble() * 2 * Math.PI;   // group centres 30-200 m away (GAME CHOICE for the test)
                Vector3D c = me + (east * Math.Cos(a) + north * Math.Sin(a)) * r; g.Heading = _rng.NextDouble() * 2 * Math.PI;
                for (int i = 0; i < k; i++)
                {
                    double rr = 12 * Math.Sqrt(_rng.NextDouble()), aa = _rng.NextDouble() * 2 * Math.PI;      // pack spread 12 m (GAME CHOICE)
                    var p = c + (east * Math.Cos(aa) + north * Math.Sin(aa)) * rr; g.Pos[i] = Ground(planet, p);
                    for (int tries = 0; tries < 20 && UnderWater(g, g.Pos[i]); tries++)                     // never placed in the sea or a lake
                    { Probe.Count("crowd.spawn_water_retries"); double a2 = _rng.NextDouble() * 2 * Math.PI, r2 = 30 + 170 * Math.Sqrt(_rng.NextDouble()); g.Pos[i] = Ground(planet, me + (east * Math.Cos(a2) + north * Math.Sin(a2)) * r2); }
                    var up = Vector3D.Normalize(g.Pos[i] - planet.PositionComp.GetPosition());
                    var f = Vector3D.Reject(east * Math.Cos(g.Heading) + north * Math.Sin(g.Heading), up); g.Fwd[i] = (Vector3)Vector3D.Normalize(f);
                    g.Scale[i] = 0.9f + 0.2f * (float)_rng.NextDouble(); g.Phase[i] = (float)_rng.NextDouble(); g.Turn[i] = 0;
                }
                Centre(g); g.LastCentre = g.Centre; g.TempC = TempAt(planet, g.Water, g.Centre); _groups.Add(g); made += k;
            }
            Hidden = false;
            Probe.Set("crowd.animals", made.ToString()); Probe.Set("crowd.groups", _groups.Count.ToString()); Probe.Time("crowd.spawn_ms", sw.Elapsed.TotalMilliseconds);
            Note = made + " " + kind.Name.ToLowerInvariant() + (kind.Name == "Deer" ? "" : "s") + " in " + _groups.Count + " groups";
            Plugin.Log("crowd: spawned " + Note + " round " + me + " (" + sw.Elapsed.TotalMilliseconds.ToString("F1") + " ms); VAT " + VatState());
            return "crowd: " + Note + " within 200 m (GPU drawn, no physics). VAT " + VatState() + ". /bio crowd stop | hide | show | probe crowd";
        }

        // ---------------------------------------------------------------- groups made by the wild layer (Game/Wild.cs)
        internal sealed class Handle { internal Group G; }
        /// <summary>One group of animals at these ground points, all facing a heading. Returns a handle for RemoveGroup.</summary>
        internal static Handle AddGroup(MyPlanet planet, Kind kind, IList<Vector3D> ground, double heading, Random rng)
        {
            int k = ground.Count; if (k == 0) return null;
            var g = new Group { N = k, Planet = planet, Pos = new Vector3D[k], Fwd = new Vector3[k], Scale = new float[k], Phase = new float[k], Turn = new float[k], Body = new MyEntity[k], Dead = new bool[k], Water = WaterOf(planet), K = kind, Heading = heading, Wild = true };
            var pc = planet.PositionComp.GetPosition();
            for (int i = 0; i < k; i++)
            {
                g.Pos[i] = ground[i]; var up = Vector3D.Normalize(ground[i] - pc);
                var e = Vector3D.Normalize(Vector3D.Cross(up, Math.Abs(up.Y) < 0.9 ? Vector3D.Up : Vector3D.Right)); var n = Vector3D.Cross(e, up);
                g.Fwd[i] = (Vector3)Vector3D.Normalize(e * Math.Cos(heading + (rng.NextDouble() - 0.5)) + n * Math.Sin(heading + (rng.NextDouble() - 0.5)));
                g.Scale[i] = 0.9f + 0.2f * (float)rng.NextDouble(); g.Phase[i] = (float)rng.NextDouble();
            }
            Centre(g); g.LastCentre = g.Centre; g.TempC = TempAt(planet, g.Water, g.Centre); _groups.Add(g); return new Handle { G = g };
        }
        internal static bool IsUnderWater(MyPlanet planet, Vector3D ground) { return UnderWater(new Group { Planet = planet, Water = WaterOf(planet) }, ground); }
        internal static Vector3D GroundAt(MyPlanet planet, Vector3D at) { return Ground(planet, at); }
        internal static void RemoveGroup(Handle h)
        {
            if (h == null || h.G == null) return; var g = h.G; h.G = null;
            for (int i = 0; i < g.N; i++) if (g.Body[i] != null) { try { g.Body[i].Close(); } catch { } g.Body[i] = null; }
            try
            {
                if (g.RenderId != uint.MaxValue) MyRenderProxy.RemoveRenderObject(g.RenderId, MyRenderProxy.ObjectType.Entity, false);
                if (g.BufferId != uint.MaxValue) MyRenderProxy.RemoveRenderObject(g.BufferId, MyRenderProxy.ObjectType.InstanceBuffer, false);
            }
            catch (Exception e) { Probe.Error("crowd.remove", e); }
            _groups.Remove(g);
        }
        internal static int GroupCount { get { return _groups.Count; } }

        /// <summary>Removes the /bio crowd test groups (the wild layer's groups stay: Game/Wild.cs owns them).</summary>
        internal static void Stop()
        {
            var test = _groups.FindAll(g => !g.Wild);
            foreach (var g in test) RemoveGroup(new Handle { G = g });
            if (test.Count > 0) Plugin.Log("crowd: removed " + test.Count + " test groups");
            Note = "no crowd test"; Probe.Set("crowd.animals", "0"); Probe.Set("crowd.groups", "0");
        }

        internal static string Show(bool show)
        {
            Hidden = !show;
            foreach (var g in _groups) if (g.RenderId != uint.MaxValue) MyRenderProxy.UpdateRenderObjectVisibility(g.RenderId, show, false);
            Plugin.Log("crowd: " + (show ? "shown" : "hidden") + " (A/B for the frame time probe crowd.frame_ms)");
            return "crowd " + (show ? "shown" : "hidden") + ": compare /bio probe crowd.frame_ms";
        }

        static int _groundAsks; static double _groundMs;
        static Vector3D Ground(MyPlanet p, Vector3D at)
        {
            var t = Stopwatch.GetTimestamp(); var s = p.GetClosestSurfacePointGlobal(ref at);
            _groundMs += (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency; _groundAsks++; return s;
        }

        /// <summary>Mean annual air temperature (C) at a ground point, from Hopeless Water's climate (the land view). NaN if none.
        /// GAME CHOICE until the season clock is read here: the annual mean, not today's temperature.</summary>
        static double TempAt(MyPlanet p, WaterView v, Vector3D ground)
        {
            try
            {
                var l = v == null ? null : v.Land; if (l == null) return double.NaN;
                var r = ground - p.PositionComp.GetPosition(); double gr = r.Length(), surfM = (gr - l.Shift) / l.K - l.R, mean, warm, rain; var d = r / gr;
                l.G.At(d.X, d.Y, d.Z, surfM, out mean, out warm, out rain); return mean;
            }
            catch (Exception e) { Probe.Error("crowd.temp", e); return double.NaN; }
        }

        static WaterView WaterOf(MyPlanet p) { foreach (var v in WaterLink.Views) if (v.Provider == p.Provider.Material) return v; return null; }
        /// <summary>Ground under the sea or a lake of Hopeless Water (the same rule as StandItems.NoLandPlantInWater).</summary>
        static bool UnderWater(Group g, Vector3D ground)
        {
            var v = g.Water; if (v == null) return false;
            var r = ground - g.Planet.PositionComp.GetPosition(); double gr = r.Length(); var d = r / gr; double level = double.NaN;
            if (!double.IsNaN(v.Sea) && (v.Ocean(d) || (v.OceanNear != null && gr < v.Sea && v.OceanNear(d)))) level = v.Sea;
            else { int L = v.LakeAt(d); if (L >= 0 && L < v.LakeLevel.Length) level = v.LakeLevel[L]; }
            return !double.IsNaN(level) && gr < level;
        }

        static void Centre(Group g) { var c = Vector3D.Zero; for (int i = 0; i < g.N; i++) c += g.Pos[i]; g.Centre = c / g.N; }

        // ---------------------------------------------------------------- per frame (game thread)
        static long _lastTs; static double _frameAcc; static int _frameN;
        internal static void Tick(double dt)
        {
            long now = Stopwatch.GetTimestamp();
            if (_lastTs != 0) { _frameAcc += (now - _lastTs) * 1000.0 / Stopwatch.Frequency; if (++_frameN == 120) { Probe.Set("crowd.frame_ms", (_frameAcc / _frameN).ToString("F2") + (Hidden ? " (hidden)" : _groups.Count > 0 ? " (shown, " + Note + ")" : " (no crowd)")); _frameAcc = 0; _frameN = 0; } }
            _lastTs = now;
            if (MySession.Static == null || !MySession.Static.Ready) { if (_groups.Count > 0) { _groups.Clear(); Note = "no crowd (session ended)"; } return; }   // the renderer dropped its objects
            if (_groups.Count == 0 || Fault != null) return;
            var sw = Stopwatch.StartNew(); _frame++; _groundAsks = 0; _groundMs = 0;
            var chp = MySession.Static.LocalCharacter; Vector3D me = chp != null ? chp.PositionComp.GetPosition() : MySector.MainCamera != null ? MySector.MainCamera.Position : Vector3D.Zero;
            double pspeed = chp != null && chp.Physics != null ? chp.Physics.LinearVelocity.Length() : 0;
            double detect = HopelessBiosphere.Animals.Response.DetectFromSpeed(pspeed, chp != null && chp.IsCrouching); Probe.Set("crowd.player_detect", detect.ToString("F1") + " (" + pspeed.ToString("F1") + " m/s)");
            foreach (var g in _groups)
            {
                var pc = g.Planet.PositionComp.GetPosition();
                g.Heading += (_rng.NextDouble() - 0.5) * 0.02;                                    // the pack's slow wander (GAME CHOICE for the test)
                var gUp = Vector3D.Normalize(g.Centre - pc);
                var gE = Vector3D.Normalize(Vector3D.Cross(gUp, Math.Abs(gUp.Y) < 0.9 ? Vector3D.Up : Vector3D.Right)); var gN = Vector3D.Cross(gE, gUp);
                var want = gE * Math.Cos(g.Heading) + gN * Math.Sin(g.Heading);
                // v0.59.0 RESPONSE TO THE PLAYER (Core/Animals/Response.cs, measured: research/predator_behaviour.md): the whole group answers
                // from its nearest member. Running = the walk clip at 4x cadence (FleeRate 2: 4x speed, same stride: no foot slide; wolf 2.7 m/s,
                // coyote 2.2, deer 3.2) -- GAME CHOICE until a run clip (a real flight is a trot or gallop, faster).
                var rules = HopelessBiosphere.Animals.ResponseRules.For(g.K.Name);
                if (g.R == null && rules != null) g.R = new HopelessBiosphere.Animals.Response(rules, new Random(_rng.Next()));
                double near = double.MaxValue; int ni = 0; for (int i = 0; i < g.N; i++) { if (g.Dead[i]) continue; double di = (g.Pos[i] - me).Length(); if (di < near) { near = di; ni = i; } }
                bool fleeing = false, standing = false, facing = false;
                if (g.R != null)
                {
                    double fac = 1; bool tol = false;
                    if (g.Pack != null) { fac = HopelessBiosphere.Animals.WildPacks.DistanceFactor(g.Pack); tol = HopelessBiosphere.Animals.Taming.Tolerates(g.Pack); }
                    var before = g.R.Step(near, detect, dt, (g.Centre - g.LastCentre).Length(), g.Hit, g.K.FleeM(g.TempC), fac, tol); g.Hit = false;
                    if (g.R.State != before)
                    {
                        Probe.Count("crowd.mood." + g.K.Name.ToLowerInvariant() + "." + g.R.State.ToString().ToLowerInvariant());
                        if (_saidFlee++ < 12) Plugin.Log("crowd: " + g.K.Name.ToLowerInvariant() + " group " + before + " -> " + g.R.State + " (" + g.R.Last + "; detect " + detect.ToString("F1") + (double.IsNaN(g.TempC) ? "" : ", " + g.TempC.ToString("F0") + " C") + ")");
                    }
                    fleeing = g.R.Running; standing = g.R.Standing; facing = g.R.FacesPlayer;
                    if (g.R.AwayFromPlayer && !standing) { var away = Vector3D.Reject(g.Centre - me, gUp); if (away.LengthSquared() > 1e-6) { away.Normalize(); want = away; g.Heading = Math.Atan2(away.Dot(gN), away.Dot(gE)); } }
                    if (facing || g.R.TowardPlayer) { var to = Vector3D.Reject(me - g.Centre, gUp); if (to.LengthSquared() > 1e-6) want = Vector3D.Normalize(to); }
                    // v0.60.0 meat on the ground: a calm pack walks to it and eats it (Game/WolfLife.Eat)
                    if (g.Pack != null && !fleeing && !g.R.AwayFromPlayer && g.R.State != HopelessBiosphere.Animals.Mood.Alert)
                    {
                        var meat = Meat(g); if (meat != null) { var to = Vector3D.Reject(meat.PositionComp.GetPosition() - g.Centre, gUp); if (to.LengthSquared() > 1e-6) { want = Vector3D.Normalize(to); standing = false; } }
                    }
                }
                g.Fleeing = fleeing; g.LastCentre = g.Centre;
                // v0.61.0 the clip: run (gallop) when fleeing, idle when standing, else the walk. A kind without the clip keeps the walk
                // at 4x cadence (running) or held (standing), as in v0.59.0.
                // v0.69.0: a sitting kind moves in bouts while calm (MoveShare of the time)
                bool sitting = false;
                if (g.K.MoveShare < 1 && !fleeing && !standing && (g.R == null || g.R.State == HopelessBiosphere.Animals.Mood.Unaware))
                {
                    g.BoutT -= dt; if (g.BoutT <= 0) { g.Moving = !g.Moving; double mean = g.Moving ? g.K.BoutS : g.K.BoutS * (1 - g.K.MoveShare) / g.K.MoveShare; g.BoutT = -mean * Math.Log(1 - _rng.NextDouble() * 0.999); }
                    sitting = !g.Moving;
                }
                var gait = fleeing && g.K.Run != null ? g.K.Run : (standing || sitting) && g.K.Idle != null ? g.K.Idle : g.K.Walk; SetGait(g, gait);
                double speed;
                if (gait != g.K.Walk) { speed = gait.Speed; Hold(g, standing && g.K.FreezeStill); }   // v0.69.0: a freezing animal holds its pose
                else { SetRate(g, fleeing ? FleeRate : 0f); Hold(g, standing); speed = standing ? 0 : g.K.Speed * (fleeing ? Math.Pow(2, FleeRate) : 1.0); }
                for (int i = 0; i < g.N; i++)
                {
                    if (g.Dead[i]) continue;
                    var up = Vector3D.Normalize(g.Pos[i] - pc);
                    var toC = g.Centre - g.Pos[i]; double dc = toC.Length();
                    var aim = want + (dc > 8 ? toC / dc * Math.Min(1, (dc - 8) / 8) : Vector3D.Zero);    // stay with the pack (8 m, GAME CHOICE)
                    var f = Vector3D.Normalize(Vector3D.Reject((Vector3D)g.Fwd[i] * 6 + Vector3D.Normalize(aim), up));       // turn slowly toward the aim
                    g.Fwd[i] = (Vector3)f;
                    var was = g.Pos[i]; g.Pos[i] += f * (speed * dt * g.Scale[i]);
                    if ((i + _frame) % GroundEvery == 0)
                    {
                        g.Pos[i] = Ground(g.Planet, g.Pos[i]);
                        if (UnderWater(g, g.Pos[i])) { g.Pos[i] = was; g.Fwd[i] = -g.Fwd[i]; Probe.Count("crowd.water_turns"); }   // turn back at the shore
                    }
                }
                Centre(g);
            }
            Bodies();
            foreach (var g in _groups) Send(g, g.Planet.PositionComp.GetPosition());
            Probe.Time("crowd.update_ms", sw.Elapsed.TotalMilliseconds);
            Probe.Count("crowd.ground_asks", _groundAsks); if (_groundAsks > 0) Probe.Time("crowd.ground_ms_per_frame", _groundMs);
        }

        // ---------------------------------------------------------------- the swap: drawn <-> body (game thread)
        static readonly List<KeyValuePair<double, long>> _near = new List<KeyValuePair<double, long>>();
        static int _bodies, _saidSwap, _saidFlee;
        /// <summary>When the cadence changes, the shader's phase frac(t x rate + x) would jump; the instance's phase offset is shifted so the
        /// pose is continuous: offset' = offset + t x (rate_old - rate_new) (rates in cycles per second, t = the game's frameTime).</summary>
        static float _phaseShift(Group g, int i) { return 0f; }
        static System.Reflection.FieldInfo _frameTimeF; static bool _frameTimeTried;
        /// <summary>The renderer's frame time (VRageRender.MyCommon.m_frameTime, the value the shader reads as frame_.frameTime).</summary>
        static double ShaderTime()
        {
            if (!_frameTimeTried) { _frameTimeTried = true; var t = AccessTools.TypeByName("VRageRender.MyCommon"); _frameTimeF = t == null ? null : AccessTools.Field(t, "m_frameTime"); if (_frameTimeF == null) Plugin.Log("crowd: MyCommon.m_frameTime not found: the walk may jump when an animal starts or stops running"); }
            try { return _frameTimeF == null ? 0 : (float)_frameTimeF.GetValue(null); } catch { return 0; }
        }
        /// <summary>Changes a group's cadence (log2 multiplier) without a pose jump: the shader computes frac(t f 2^y + x); x is moved so the
        /// phase at the current shader time t is unchanged.</summary>
        /// <summary>Changes the clip a group shows: its render entity is made again with the clip's model (next Send), its bodies go
        /// back to the GPU and come again with the new model (next Bodies). The cadence is the clip's own (Gait.Rate).</summary>
        static void SetGait(Group g, Gait want)
        {
            if (want != g.K.Walk && !File.Exists(want.Model)) { if (_saidMissing++ < 3) Plugin.Log("crowd: clip model missing, the walk stays: " + want.Model); Probe.Count("crowd.gait_model_missing"); want = g.K.Walk; }
            var cur = g.Cur ?? g.K.Walk; if (want == cur) return;
            try
            {
                if (g.RenderId != uint.MaxValue) MyRenderProxy.RemoveRenderObject(g.RenderId, MyRenderProxy.ObjectType.Entity, false);
                if (g.BufferId != uint.MaxValue) MyRenderProxy.RemoveRenderObject(g.BufferId, MyRenderProxy.ObjectType.InstanceBuffer, false);
            }
            catch (Exception e) { Probe.Error("crowd.gait_remove", e); }
            g.RenderId = uint.MaxValue; g.BufferId = uint.MaxValue;
            for (int i = 0; i < g.N; i++) if (g.Body[i] != null) Demote(g, i, "clip change");
            g.Cur = want; g.Rate = want.Rate; g.Holding = false;
            Probe.Count("crowd.gait." + want.Name.ToLowerInvariant());
        }
        static int _saidMissing;
        internal const float FleeRate = 2f;   // log2 of the cadence multiplier while running (the shader allows -3..3)
        static void SetRate(Group g, float rate)
        {
            if (rate == g.Rate) return; double t = ShaderTime(), f = 1.0 / (g.Cur ?? g.K.Walk).ClipS, d = t * f * (Math.Pow(2, g.Rate) - Math.Pow(2, rate));
            for (int i = 0; i < g.N; i++)
            {
                g.Phase[i] = (float)((g.Phase[i] + d) % 1.0 + 1.0) % 1.0f;
                if (g.Body[i] != null) g.Body[i].Render.ColorMaskHsv = new Vector3(g.Phase[i], rate, 0);
            }
            g.Rate = rate;
        }
        // ---------------------------------------------------------------- meat for the wolf packs (v0.60.0)
        internal const double MeatSeekM = 40, MeatEatM = 2.0;   // GAME CHOICE: how far a pack notices meat on the ground, and the eating reach
        /// <summary>The meat this group is going for (looked up once a second within MeatSeekM of the group); eaten when a living member
        /// is within MeatEatM of it.</summary>
        static Sandbox.Game.Entities.MyFloatingObject Meat(Group g)
        {
            Sandbox.Game.Entities.MyFloatingObject fo = null;
            if (g.MeatId != 0) { MyEntity e; if (MyEntities.TryGetEntityById(g.MeatId, out e)) fo = e as Sandbox.Game.Entities.MyFloatingObject; if (fo == null || fo.Closed) { g.MeatId = 0; fo = null; } }
            g.FeedT += 1.0 / 60; if (fo == null && g.FeedT >= 1.0)
            {
                g.FeedT = 0; var sph = new BoundingSphereD(g.Centre, MeatSeekM); double best = double.MaxValue;
                foreach (var e in MyEntities.GetTopMostEntitiesInSphere(ref sph))
                {
                    var f = e as Sandbox.Game.Entities.MyFloatingObject; if (f == null || f.Closed || f.Item.Content == null) continue;
                    string sub = f.Item.Content.SubtypeName ?? ""; if (sub.IndexOf("Meat", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    double d = (f.PositionComp.GetPosition() - g.Centre).LengthSquared(); if (d < best) { best = d; fo = f; }
                }
                if (fo != null) { g.MeatId = fo.EntityId; Probe.Count("wolves.meat_seen"); Plugin.Log("wolves: a pack goes for " + fo.Item.Amount + " " + fo.Item.Content.SubtypeName + " " + Math.Sqrt(best).ToString("F0") + " m away"); }
            }
            if (fo == null) return null;
            var at = fo.PositionComp.GetPosition();
            for (int i = 0; i < g.N; i++)
            {
                if (g.Dead[i] || (g.Pos[i] - at).Length() > MeatEatM + 0.5) continue;
                int items = (int)fo.Item.Amount; double kg = items * 5.0; bool carrion = WolfLife.IsCarrion(at);
                double left = WolfLife.Eat(g.Pack, kg, carrion); int eaten = (int)Math.Ceiling((kg - left) / 5.0 - 1e-9);
                if (eaten <= 0) { Probe.Count("wolves.meat_refused_full"); g.MeatId = 0; return null; }   // a full pack leaves it
                var item = fo.Item; Sandbox.Game.Entities.MyFloatingObjects.RemoveFloatingObject(fo);
                if (eaten < items) try { Sandbox.Game.Entities.MyFloatingObjects.Spawn(new MyPhysicalInventoryItem((VRage.MyFixedPoint)(items - eaten), item.Content), at, Vector3D.CalculatePerpendicularVector(Vector3D.Normalize(at - g.Planet.PositionComp.GetPosition())), Vector3D.Normalize(at - g.Planet.PositionComp.GetPosition()), null, null); } catch (Exception e) { Probe.Error("wolves.meat_rest", e); }
                Plugin.Log("wolves: the pack ate " + eaten + " of " + items + " " + item.Content.SubtypeName + (carrion ? " (carrion: a dead wolf's meat, teaches nothing)" : " (the player's gift)") + "; pack affinity " + HopelessBiosphere.Animals.Taming.PackAffinity(g.Pack).ToString("F3"));
                g.MeatId = 0; return null;
            }
            return fo;
        }

        /// <summary>Standing (Alert, looking back): the walk pose is held. The shader's phase is frac(t f 2^rate + x); while held, x is set
        /// every frame so the phase stays where it was when the animal stopped (no idle clip yet).</summary>
        static void Hold(Group g, bool on)
        {
            if (!on && !g.Holding) return; double t = ShaderTime(), tf = t / (g.Cur ?? g.K.Walk).ClipS * Math.Pow(2, g.Rate);
            if (g.HoldP == null) g.HoldP = new float[g.N];
            for (int i = 0; i < g.N; i++)
            {
                if (on && !g.Holding) g.HoldP[i] = (float)(((tf + g.Phase[i]) % 1.0 + 1.0) % 1.0);
                if (on) { g.Phase[i] = (float)(((g.HoldP[i] - tf) % 1.0 + 1.0) % 1.0); if (g.Body[i] != null) g.Body[i].Render.ColorMaskHsv = new Vector3(g.Phase[i], g.Rate, 0); }
            }
            g.Holding = on;
        }
        static void Bodies()
        {
            var sw = Stopwatch.StartNew();
            var ch = MySession.Static.LocalCharacter; Vector3D me = ch != null ? ch.PositionComp.GetPosition() : MySector.MainCamera != null ? MySector.MainCamera.Position : Vector3D.Zero;
            _near.Clear(); var cam = MySector.MainCamera;
            for (int gi = 0; gi < _groups.Count; gi++)
            {
                var g = _groups[gi];
                // AIM: the animal under the crosshair within AimM gets a body first (priority 0), so a shot from range hits something real.
                if (cam != null && (g.Centre - cam.Position).Length() < AimM + 30)
                    for (int i = 0; i < g.N; i++)
                    {
                        if (g.Dead[i]) continue; var c = g.Pos[i] + Vector3D.Normalize(g.Pos[i] - g.Planet.PositionComp.GetPosition()) * g.K.CapA.Y * g.Scale[i];
                        var fwdv = (Vector3D)cam.ForwardVector; var rel = c - cam.Position; double along = rel.Dot(fwdv); if (along < 0 || along > AimM) continue;
                        if ((rel - fwdv * along).Length() < AimRadiusM) { _near.Add(new KeyValuePair<double, long>(-1, ((long)gi << 32) | (uint)i)); Probe.Count("crowd.aim_picks"); }
                    }
                if ((g.Centre - me).LengthSquared() > (DemoteM + 40) * (DemoteM + 40)) { for (int i = 0; i < g.N; i++) if (g.Body[i] != null && !Aimed(gi, i)) Demote(g, i, "far"); continue; }
                for (int i = 0; i < g.N; i++) { if (g.Dead[i]) continue; double d = (g.Pos[i] - me).Length(); if (d < (g.Body[i] != null ? DemoteM : PromoteM)) _near.Add(new KeyValuePair<double, long>(d, ((long)gi << 32) | (uint)i)); else if (g.Body[i] != null) Demote(g, i, "beyond " + DemoteM + " m"); }
            }
            _near.Sort((a, b) => a.Key.CompareTo(b.Key));
            for (int k = 0; k < _near.Count; k++)
            {
                var g = _groups[(int)(_near[k].Value >> 32)]; int i = (int)(_near[k].Value & 0xffffffff);
                if (k < BodyMax) { if (g.Body[i] == null) Promote(g, i, _near[k].Key); }
                else if (g.Body[i] != null) Demote(g, i, "budget");
            }
            _bodies = 0;
            foreach (var g in _groups) for (int i = 0; i < g.N; i++)
            {
                var e = g.Body[i]; if (e == null) continue; _bodies++;
                var up = Vector3D.Normalize(g.Pos[i] - g.Planet.PositionComp.GetPosition());
                e.WorldMatrix = MatrixD.CreateScale(g.Scale[i]) * MatrixD.CreateWorld(g.Pos[i], (Vector3D)g.Fwd[i], up);
            }
            Probe.Set("crowd.bodies", _bodies + " of at most " + BodyMax + " (promote within " + PromoteM + " m, back beyond " + DemoteM + " m)");
            Probe.Time("crowd.body_ms", sw.Elapsed.TotalMilliseconds);
        }

        static bool Aimed(int gi, int i) { long key = ((long)gi << 32) | (uint)i; foreach (var kv in _near) if (kv.Value == key && kv.Key < 0) return true; return false; }

        /// <summary>An animal killed by the player: its body goes, the carcass leaves its meat (Kind.MeatItems) as a floating item, and the
        /// animal stays out of its group and its wild cell for the session (the ledger will carry it later).</summary>
        internal static void Kill(Group g, int i, string cause)
        {
            if (g.Dead[i]) return; g.Dead[i] = true;
            var at = g.Body[i] != null ? g.Body[i].PositionComp.GetPosition() : g.Pos[i];
            if (g.Body[i] != null) { try { g.Body[i].Close(); } catch { } g.Body[i] = null; }
            int n = g.K.MeatItems(g.Scale[i], _rng);
            if (n > 0) try
            {
                var up = Vector3D.Normalize(at - g.Planet.PositionComp.GetPosition());
                var item = new MyPhysicalInventoryItem((VRage.MyFixedPoint)n, VRage.ObjectBuilders.MyObjectBuilderSerializer.CreateNewObject<VRage.Game.MyObjectBuilder_ConsumableItem>("MammalMeatRaw"));
                Sandbox.Game.Entities.MyFloatingObjects.Spawn(item, at + up * 0.5, Vector3D.CalculatePerpendicularVector(up), up);
            }
            catch (Exception e) { Probe.Error("crowd.meat", e); }
            Probe.Count("crowd.killed." + g.K.Name.ToLowerInvariant()); Probe.Count("crowd.meat_items", n);
            if (g.Animals != null && i < g.Animals.Length) WolfLife.Killed(g.Animals[i], at);   // the simulation's wolf dies (v0.60.0)
            else if (g.CellKey != null) Wild.Killed(g.CellKey, g.K.Name);
            Plugin.Log("crowd: a " + g.K.Name.ToLowerInvariant() + " was killed (" + cause + "); " + n + " raw meat (" + (g.K.Kg * g.Scale[i] * g.Scale[i] * g.Scale[i]).ToString("F0") + " kg animal)");
        }

        static void Promote(Group g, int i, double dist)
        {
            try
            {
                var e = new CrowdBody { G = g, I = i, Hp = g.K.Health * g.Scale[i] * g.Scale[i] }; e.Init(null, g.Model, null, null, null); e.Save = false; e.SyncFlag = false; e.Flags &= ~VRage.ModAPI.EntityFlags.Sync;
                var up = Vector3D.Normalize(g.Pos[i] - g.Planet.PositionComp.GetPosition());
                e.WorldMatrix = MatrixD.CreateScale(g.Scale[i]) * MatrixD.CreateWorld(g.Pos[i], (Vector3D)g.Fwd[i], up);
                MyEntities.Add(e);
                e.Render.EnableColorMaskHsv = true; e.Render.ColorMaskHsv = new Vector3(g.Phase[i], g.Rate, 0);    // the same phase the instance carried
#pragma warning disable 618
                Sandbox.Engine.Physics.MyPhysicsHelper.InitCapsulePhysics(e, VRage.Utils.MyStringHash.GetOrCompute("Wood"), g.K.CapA * g.Scale[i], g.K.CapB * g.Scale[i], g.K.CapR * g.Scale[i], g.K.Kg,
                    0f, 0f, (ushort)Sandbox.Engine.Physics.MyPhysics.CollisionLayers.DefaultCollisionLayer, VRage.Game.Components.RigidBodyFlag.RBF_KINEMATIC);
#pragma warning restore 618
                if (e.Physics != null) e.Physics.Enabled = true; else Probe.Count("crowd.body_no_physics");
                g.Body[i] = e; Probe.Count("crowd.promotions");
                if (_saidSwap++ < 3) Plugin.Log("crowd: animal at " + dist.ToString("F1") + " m became a body (same model, VAT and phase " + g.Phase[i].ToString("F3") + "; capsule " + (e.Physics != null ? "on" : "MISSING") + ")");
            }
            catch (Exception ex) { Probe.Error("crowd.promote", ex); }
        }

        static void Demote(Group g, int i, string why)
        {
            try { g.Body[i].Close(); } catch (Exception ex) { Probe.Error("crowd.demote", ex); }
            g.Body[i] = null; Probe.Count("crowd.demotions." + why.Split(' ')[0]);
        }

        static void Send(Group g, Vector3D pc)
        {
            try
            {
                var arr = g.Arrays[g.RingI] ?? (g.Arrays[g.RingI] = new MyInstanceData[g.N]); g.RingI = (g.RingI + 1) % Ring;
                var box = BoundingBox.CreateInvalid();
                for (int i = 0; i < g.N; i++)
                {
                    var up = (Vector3)Vector3D.Normalize(g.Pos[i] - pc); var local = (Vector3)(g.Pos[i] - g.Centre);
                    var m = g.Body[i] != null || g.Dead[i] ? new Matrix() : Matrix.CreateScale(g.Scale[i]) * Matrix.CreateWorld(local, g.Fwd[i], up);   // a body: drawn nowhere here
                    arr[i] = new MyInstanceData(m); arr[i].ColorMaskHSV = new HalfVector4(g.Phase[i] - _phaseShift(g, i), g.Rate, 0, 0);
                    box.Include(local);
                }
                box.Inflate(2.5f);                                                                // the wolf is 1.9 m long, 1.1 m high
                if (g.RenderId == uint.MaxValue)
                {
                    g.RenderId = MyRenderProxy.CreateRenderEntity("HS crowd " + g.K.Name + " " + _groups.IndexOf(g), g.Model, MatrixD.CreateTranslation(g.Centre),
                        VRageRender.Import.MyMeshDrawTechnique.MESH, RenderFlags.CastShadows | RenderFlags.Visible | RenderFlags.ForceOldPipeline, CullingOptions.Default,
                        Color.White, Vector3.Zero, 0f, 100000f, 0, 1f, true, false);
                    g.BufferId = MyRenderProxy.CreateRenderInstanceBuffer("HS crowd IB " + _groups.IndexOf(g), MyRenderInstanceBufferType.Generic, uint.MaxValue);
                    MyRenderProxy.UpdateRenderInstanceBufferRange(g.BufferId, arr, 0, false);
                    MyRenderProxy.SetInstanceBuffer(g.RenderId, g.BufferId, 0, g.N, box, null);
                    Probe.Count("crowd.render_entities_made");
                    if (Hidden) MyRenderProxy.UpdateRenderObjectVisibility(g.RenderId, false, false);
                }
                else MyRenderProxy.UpdateRenderInstanceBufferRange(g.BufferId, arr, 0, false);
                MyRenderProxy.UpdateRenderObject(g.RenderId, MatrixD.CreateTranslation(g.Centre), box, -1, null);
                Probe.Count("crowd.buffer_updates");
            }
            catch (Exception e) { Fault = e.GetType().Name + ": " + e.Message; Probe.Error("crowd.send", e); Plugin.Log("crowd: FAULT " + Fault + " -- crowd stopped"); }
        }

        // ---------------------------------------------------------------- the VAT on the GPU (render thread)
        static byte[] _vatBytes; static int _vatW, _vatH; static volatile bool _vatLoading;
        static SharpDX.Direct3D11.Texture2D _vatTex; static SharpDX.Direct3D11.ShaderResourceView _vatSrv; static string _vatFault;
        static long _binds;

        internal static string VatState() { return _vatSrv != null ? "on the GPU (" + _vatW + " x " + _vatH + ", bound " + _binds + " times)" : _vatFault != null ? "FAULT " + _vatFault : _vatBytes != null ? "read, not yet on the GPU" : "not read yet"; }

        internal static void Init()
        {
            Probe.Gauge("crowd.vat", VatState); Probe.Gauge("crowd.note", () => Note + (Fault != null ? " FAULT " + Fault : ""));
            Probe.Gauge("crowd.shader", () => FishShader.CrowdNote);
            if (!Plugin.Settings.CrowdOn || _vatLoading) return; _vatLoading = true;
            Task.Run(() =>
            {
                try
                {
                    var path = Path.Combine(Plugin.Folder, "Mod", "Models", "HS_Crowd.vat");
                    if (!File.Exists(path)) { _vatFault = "missing " + path; return; }
                    var b = File.ReadAllBytes(path); int[] wh; using (var ms = new MemoryStream(b)) wh = FishShader.LoadVatHeader(ms);
                    int head = 24 + 16 * FishShader.VatBlocks.Count; if (b.Length != head + wh[0] * wh[1] * 8) { _vatFault = "size " + b.Length + " is not " + (head + wh[0] * wh[1] * 8); return; }
                    _vatW = wh[0]; _vatH = wh[1]; var px = new byte[wh[0] * wh[1] * 8]; Buffer.BlockCopy(b, head, px, 0, px.Length); _vatBytes = px;
                    Plugin.Log("crowd: VAT read, " + _vatW + " x " + _vatH + " fp16 RGBA, " + FishShader.VatBlocks.Count + " blocks, " + FishShader.VatFrames + " frames");
                }
                catch (Exception e) { _vatFault = e.Message; Probe.Error("crowd.vat_read", e); }
            });
        }

        static unsafe void MakeVat()
        {
            if (_vatSrv != null || _vatBytes == null || _vatFault != null) return;
            try
            {
                var render11 = AccessTools.TypeByName("VRageRender.MyRender11");
                var dev = render11 == null ? null : AccessTools.Property(render11, "DeviceInstance")?.GetValue(null, null) as SharpDX.Direct3D11.Device;
                if (dev == null) { _vatFault = "no Direct3D device (MyRender11.DeviceInstance)"; return; }
                fixed (byte* p = _vatBytes)
                {
                    var desc = new SharpDX.Direct3D11.Texture2DDescription
                    {
                        Width = _vatW, Height = _vatH, MipLevels = 1, ArraySize = 1, Format = SharpDX.DXGI.Format.R16G16B16A16_Float,
                        SampleDescription = new SharpDX.DXGI.SampleDescription(1, 0), Usage = SharpDX.Direct3D11.ResourceUsage.Immutable,
                        BindFlags = SharpDX.Direct3D11.BindFlags.ShaderResource
                    };
                    _vatTex = new SharpDX.Direct3D11.Texture2D(dev, desc, new[] { new SharpDX.DataRectangle((IntPtr)p, _vatW * 8) });
                }
                _vatSrv = new SharpDX.Direct3D11.ShaderResourceView(dev, _vatTex);
                Plugin.Log("crowd: VAT on the GPU (" + _vatW + " x " + _vatH + ", " + (_vatBytes.Length / 1024) + " KB), bound at VS t" + FishShader.VatSlot + " in every mesh pass");
                _vatBytes = null;
            }
            catch (Exception e) { _vatFault = e.GetType().Name + ": " + e.Message; Probe.Error("crowd.vat_gpu", e); Plugin.Log("crowd: VAT FAULT " + _vatFault); }
        }

        [HarmonyPatch]
        static class BindPatch
        {
            static MethodInfo _rc; static PropertyInfo _ctx;
            static bool Prepare()
            {
                var pass = AccessTools.TypeByName("VRageRender.MyRenderingPass"); var rcT = AccessTools.TypeByName("VRage.Render11.RenderContext.MyRenderContext");
                _rc = pass == null ? null : AccessTools.PropertyGetter(pass, "RC"); _ctx = rcT == null ? null : AccessTools.Property(rcT, "DeviceContext");
                bool ok = pass != null && AccessTools.Method(pass, "Begin") != null && _rc != null && _ctx != null;
                Plugin.Log("crowd: VAT bind " + (ok ? "hooked on MyRenderingPass.Begin (postfix)" : "NOT hooked: MyRenderingPass.Begin / RC / DeviceContext not found -- crowd animals cannot move"));
                if (!ok) _vatFault = "bind hook not found";
                return ok;
            }
            static MethodBase TargetMethod() { return AccessTools.Method(AccessTools.TypeByName("VRageRender.MyRenderingPass"), "Begin"); }
            static void Postfix(object __instance)
            {
                if (_vatSrv == null) { if (_vatBytes != null) MakeVat(); if (_vatSrv == null) return; }
                try
                {
                    var ctx = _ctx.GetValue(_rc.Invoke(__instance, null), null) as SharpDX.Direct3D11.DeviceContext;
                    if (ctx == null) { Probe.Count("crowd.bind_no_context"); return; }
                    ctx.VertexShader.SetShaderResource(FishShader.VatSlot, _vatSrv); _binds++;
                }
                catch (Exception e) { Probe.Error("crowd.bind", e); }
            }
        }
    }

    /// <summary>The body of a crowd animal near the player: the game's projectiles, tools and explosions damage any entity that is an
    /// IMyDestroyableObject (MyProjectile.DoDamage, read from the IL 2026-11-04). At 0 health the animal dies (Crowd.Kill: meat).</summary>
    sealed class CrowdBody : MyEntity, VRage.Game.ModAPI.Interfaces.IMyDestroyableObject
    {
        internal Crowd.Group G; internal int I; internal float Hp;
        public float Integrity { get { return Hp; } }
        public bool UseDamageSystem { get { return false; } }
        public void OnDestroy() { Crowd.Kill(G, I, "destroyed"); }
        public bool DoDamage(float damage, VRage.Utils.MyStringHash damageSource, bool sync, VRage.Game.ModAPI.MyHitInfo? hitInfo = null, long attackerId = 0, long realHitEntityId = 0, bool shouldDetonateAmmo = true, VRage.Utils.MyStringHash? extraInfo = null)
        {
            if (Hp <= 0) return false;
            Hp -= damage; Probe.Count("crowd.hits"); Probe.Set("crowd.last_hit", damage.ToString("F1") + " (" + damageSource + ") on a " + G.K.Name.ToLowerInvariant() + ", " + Math.Max(0, Hp).ToString("F0") + " left");
            G.Hit = true; if (Hp > 0 && G.Animals != null && I < G.Animals.Length) WolfLife.Hurt(G.Animals[I], damage / Math.Max(1f, G.K.Health));                                                                     // the rest of the group runs (Response: hit)
            if (Hp <= 0) Crowd.Kill(G, I, damageSource.ToString());
            return true;
        }
    }
}
