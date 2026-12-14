using System;
using System.Collections.Generic;
using ProtoBuf;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// The complete description of a generated system.
    ///
    /// This is the single source of truth. The server generates it once,
    /// persists it, and ships it to clients verbatim. Clients never generate
    /// anything -- that is what makes desync structurally impossible rather
    /// than merely unlikely.
    /// </summary>
    [ProtoContract]
    public class SystemLayout
    {
        /// <summary>Bumped when the generator changes shape. See Session.cs.</summary>
        [ProtoMember(1)] public int FormatVersion = CurrentFormatVersion;

        [ProtoMember(2)] public int Seed;
        [ProtoMember(3)] public List<PlanetSpec> Planets = new List<PlanetSpec>();

        // ProtoMember 4 was StarSpec in the Real Stars build. Deliberately
        // not reused: a v3 layout written by that build may still carry it,
        // and ProtoBuf would hand those bytes to whatever claimed the number.
        // Numbers are cheap; silent misreads are not.

        /// <summary>System character, e.g. Compact or Sparse. Cosmetic plus
        /// generation weighting; see SystemGenerator.</summary>
        [ProtoMember(5)] public string Archetype;

        /// <summary>Asteroid belts and planetary rings.</summary>
        [ProtoMember(6)] public List<BeltSpec> Belts = new List<BeltSpec>();

        /// <summary>
        /// The system's star, for the Real Stars integration. NULL on every
        /// layout generated before v5 and on every migrated layout -- see the
        /// v4 -> v5 note in Session.TryMigrate. Null also means "no star was
        /// ever asked for", which is exactly what StarIntegration checks, so
        /// no separate enabled flag is carried here.
        ///
        /// Number 7, not 4. Four is burned by the removed build; reusing it
        /// would let a v3 save's bytes land in this field.
        /// </summary>
        [ProtoMember(7)] public StarSpec Star;

        /// <summary>
        /// Every star in the world, one per system, in generation order.
        ///
        /// Star ABOVE IS STILL THE FIRST ONE and still the field forty-odd
        /// places read. That is not laziness: a world has exactly one star
        /// until somebody turns SystemCount up, and rewriting every caller to
        /// index a list to find the value it has always had would be a large
        /// edit that fixes nothing. NormaliseStars keeps the two in step.
        ///
        /// EMPTY MEANS ONE STAR -- which is what every save written before
        /// this field existed deserialises to, and what a single-system world
        /// still writes. Read it through StarOf or AllStars rather than
        /// touching it directly, so the old shape and the new one behave the
        /// same.
        ///
        /// Real Stars supports this. Read out of its SunManager, which keeps
        /// `List&lt;SunComponent&gt; sunComps` keyed by planet storage name and
        /// sums their contributions into one brightness -- so several stars in
        /// one world is a thing it was built for, not a thing we are getting
        /// away with.
        /// </summary>
        [ProtoMember(11)] public List<StarSpec> Stars = new List<StarSpec>();

        /// <summary>
        /// Put Star and Stars into agreement, whichever of them was filled in.
        ///
        /// CALLED FROM THE _layout SETTER in Session, which is the single point
        /// every one of the five assignment paths goes through -- generation, a
        /// loaded save, a client receiving one, a reseed, and unload. A sixth
        /// will be added one day by somebody who has never heard of this
        /// method, and it will still be normalised.
        /// </summary>
        public void NormaliseStars()
        {
            if (Stars == null) Stars = new List<StarSpec>();

            // An old save: one star in the field, nothing in the list.
            if (Stars.Count == 0 && Star != null) Stars.Add(Star);

            // A freshly merged multi-system layout: the list is authoritative.
            if (Stars.Count > 0) Star = Stars[0];

            for (int i = 0; i < Stars.Count; i++)
                if (Stars[i] != null) Stars[i].SystemIndex = i;
        }

        /// <summary>
        /// The star system i orbits, or null if that system has none.
        ///
        /// NULL IS NORMAL. Without Real Stars installed no system has ever had
        /// a star, and a system whose star failed to spawn has none either.
        /// </summary>
        public StarSpec StarOf(int systemIndex)
        {
            if (Stars != null && systemIndex >= 0 && systemIndex < Stars.Count)
                return Stars[systemIndex];
            return systemIndex == 0 ? Star : null;
        }

        /// <summary>
        /// Where the system's centre sits in world space. Zero for every
        /// layout before v6 and for every ordinary system, which is why the
        /// absent case has to mean the origin.
        ///
        /// Non-zero only for a Singularity system. The black hole belongs at
        /// the point the planets ring, and that point cannot be the world
        /// origin, because the world origin is where Space Engineers spawns
        /// the player -- a hundred-thousand-g body there is an instant death
        /// on entering the world. So the whole system is generated around zero
        /// and then translated bodily out to here.
        ///
        /// Read distances through DistanceFromCentre, not Vector3D.Length(),
        /// anywhere you mean "how far out is this body".
        /// </summary>
        [ProtoMember(8)] public SerializableVector3D Centre;

        /// <summary>
        /// Planets that were in this world BEFORE we generated -- hand-placed
        /// systems like Real Solar System, or anything built in the editor.
        ///
        /// Recorded once, at first generation, and never re-decided. See
        /// ExistingWorlds for why: a body moved to clear something that has
        /// since been uninstalled has no way back to where the seed says it
        /// belongs, so re-deciding on every load would let a layout drift as
        /// mods come and go.
        ///
        /// Number 9, and NO FORMAT VERSION BUMP. An absent list deserialises
        /// as empty, and empty is exactly the right meaning for every layout
        /// written before this field existed: no foreign planets were recorded,
        /// so none are avoided. Bumping the version would have made every
        /// existing save fail the version check for a field that is optional
        /// by construction.
        /// </summary>
        /// <summary>
        /// The centre of each system in this world, in generation order.
        ///
        /// EMPTY MEANS ONE SYSTEM, and that is what every save written before
        /// this field existed deserialises to. Anything reading it has to
        /// treat empty as "one system, centred on Centre" rather than as "no
        /// systems", because that is what an old world genuinely is.
        ///
        /// SystemCentres[0] is always the same point as Centre. The duplicate
        /// is deliberate: Centre is what forty-four places already read, and
        /// making them all index a list to find a value they have always had
        /// would be a large edit to fix nothing.
        /// </summary>
        [ProtoMember(10)] public List<SerializableVector3D> SystemCentres =
            new List<SerializableVector3D>();

        /// <summary>How many systems this world has. Never less than one.</summary>
        public int SystemCount
        {
            get { return SystemCentres == null || SystemCentres.Count == 0 ? 1 : SystemCentres.Count; }
        }

        /// <summary>
        /// The centre of system i, falling back to the layout's own centre.
        /// </summary>
        public Vector3D CentreOf(int systemIndex)
        {
            if (SystemCentres == null || systemIndex < 0 || systemIndex >= SystemCentres.Count)
                return Centre.ToVector3D();
            return SystemCentres[systemIndex].ToVector3D();
        }

        /// <summary>
        /// Irregular bodies: captured asteroid moons, and binary asteroids.
        ///
        /// A SEPARATE LIST FROM Planets, and that is not tidiness. These are
        /// procedural voxel maps, not MyPlanet entities. They have no gravity,
        /// no atmosphere, no generator definition and no ore mapping table.
        /// Everything that walks Planets -- placement clearance, the ore
        /// commands, the survey line, day cycles -- would have to special-case
        /// every one of them, and the first time somebody forgot, a player
        /// would get a survey line for a rock or a moon would be handed an
        /// atmosphere it does not have.
        ///
        /// Appending them here also means EVERY EXISTING SEED IS UNTOUCHED.
        /// The planet list, its indices and its RNG draws are exactly what they
        /// were; this list is new and is filled from a stream of its own.
        /// </summary>
        [ProtoMember(12)] public List<AsteroidSpec> Asteroids =
            new List<AsteroidSpec>();

        /// <summary>
        /// Identities whose first spawn has already been steered to the
        /// recommended start. Persisted so a rejoin or a server restart never
        /// moves anyone twice; see SpawnSteer. Absent on older layouts, which
        /// read as empty and steer everyone once, which is the right behaviour
        /// for a world that has never had the feature.
        /// </summary>
        [ProtoMember(13)] public List<long> SteeredIdentities = new List<long>();

        [ProtoMember(9)] public List<ForeignBodySpec> ForeignBodies =
            new List<ForeignBodySpec>();

        public Vector3D CentreVector { get { return Centre.ToVector3D(); } }

        /// <summary>Orbit radius of a point -- its distance from the system's
        /// centre, which is not the world origin in every system.</summary>
        public double DistanceFromCentre(Vector3D worldPos)
        {
            return Vector3D.Distance(worldPos, Centre.ToVector3D());
        }

        public const int CurrentFormatVersion = 6;
    }

    /// <summary>
    /// The system's star, as handed to Real Stars' SpawnStar.
    ///
    /// Every field here is a PARAMETER OF THAT CALL, deliberately, rather than
    /// a tidier abstraction over it. The star is generated once from the seed
    /// and persisted, so a world keeps the same star across loads even if the
    /// generator's taste in stars changes later -- and if Real Stars is not
    /// installed, this record simply sits in the save doing nothing until it
    /// is.
    /// </summary>
    [ProtoContract]
    public class StarSpec
    {
        [ProtoMember(1)] public string Name;

        /// <summary>
        /// Usually the system origin. NOT the origin in a Singularity system:
        /// there the black hole holds the centre and the star is placed on an
        /// inner orbit around it.
        /// </summary>
        [ProtoMember(2)] public SerializableVector3D Position;

        /// <summary>Radius in metres. Real Stars takes a radius, not a diameter.</summary>
        [ProtoMember(3)] public float Radius;

        // Colour is carried as three ints because SpawnStar takes a Vector3I,
        // and packing it into a Color would mean converting twice and losing
        // the ability to express a value above 255 if the API ever allows one.
        [ProtoMember(4)] public int ColorR;
        [ProtoMember(5)] public int ColorG;
        [ProtoMember(6)] public int ColorB;

        [ProtoMember(7)] public float EffectBrightness;
        [ProtoMember(8)] public float LightBrightness;
        [ProtoMember(9)] public float DamageRadius;
        [ProtoMember(10)] public float GravityStrength;
        [ProtoMember(11)] public float GravityFalloff;

        /// <summary>Set once the star entity exists. Same idempotency contract
        /// as PlanetSpec.Spawned.</summary>
        [ProtoMember(12)] public bool Spawned;

        /// <summary>Entity id of the star, resolved by proximity after spawn --
        /// SpawnStar returns void, so there is nothing else to key on.</summary>
        [ProtoMember(13)] public long EntityId;

        /// <summary>Cosmetic label: M, K, G, F or A. Drives nothing.</summary>
        [ProtoMember(14)] public string SpectralClass;

        /// <summary>
        /// The star's ACTUAL centre, read back off the entity after it spawns.
        /// Zero means "not measured yet -- fall back to Position".
        ///
        /// Same reason PlanetSpec has one. Real Stars' SpawnStar hands its
        /// position argument to SpawnPlanet, which consumes it as a min corner,
        /// so the body lands half an octree away from the point we asked for --
        /// about 28 km for its fixed 19 km star. StarIntegration pre-compensates
        /// for that and then measures anyway, because a prediction is a
        /// prediction and the GPS marker should sit on the real thing.
        /// </summary>
        [ProtoMember(15)] public SerializableVector3D CenterActual;

        /// <summary>
        /// Which system this star belongs to. 0 in every world written before
        /// there was more than one, which is correct: they had one system and
        /// one star.
        /// </summary>
        [ProtoMember(16)] public int SystemIndex;

        public bool HasCenter
        {
            get { return CenterActual.X != 0.0 || CenterActual.Y != 0.0 || CenterActual.Z != 0.0; }
        }

        /// <summary>Measured centre if known, else the requested position.</summary>
        public Vector3D GetCenter()
        {
            return HasCenter ? CenterActual.ToVector3D() : Position.ToVector3D();
        }

        public Vector3I GetColorV3I()
        {
            return new Vector3I(ColorR, ColorG, ColorB);
        }

        public Color GetGpsColor()
        {
            return new Color(
                (byte)MathHelper.Clamp(ColorR, 0, 255),
                (byte)MathHelper.Clamp(ColorG, 0, 255),
                (byte)MathHelper.Clamp(ColorB, 0, 255));
        }
    }

    [ProtoContract]
    public class PlanetSpec
    {
        /// <summary>Display name. Also the GPS marker name, minus the prefix.</summary>
        [ProtoMember(1)] public string Name;

        /// <summary>
        /// Planet generator definition subtype -- must match a
        /// MyObjectBuilder_PlanetGeneratorDefinition present in the world's
        /// mod set (e.g. "EarthLike", "Mars", "Triton").
        /// </summary>
        [ProtoMember(2)] public string Generator;

        [ProtoMember(3)] public SerializableVector3D Position;

        /// <summary>Diameter in metres.</summary>
        [ProtoMember(4)] public float Size;

        /// <summary>Per-planet voxel seed, derived from the world seed.</summary>
        [ProtoMember(5)] public int PlanetSeed;

        /// <summary>GPS marker colour, packed.</summary>
        [ProtoMember(6)] public int ColorPacked;

        /// <summary>
        /// Set by the server once the voxel entity actually exists. Persisted.
        /// This is the idempotency guard: on reload we skip anything already
        /// true, so planets are never respawned or nudged.
        /// </summary>
        [ProtoMember(7)] public bool Spawned;

        /// <summary>EntityId of the spawned planet, for verification on load.</summary>
        [ProtoMember(8)] public long EntityId;

        /// <summary>
        /// ONE-BASED index into SystemLayout.Planets of this body's parent.
        /// 0 means "no parent" -- i.e. this body orbits the system origin.
        ///
        /// The one-based encoding is deliberate. ProtoBuf omits default values
        /// from the wire, so a zero-based ParentIndex would make "child of
        /// planet 0" indistinguishable from "field absent" after a round trip
        /// -- every planet in the system would silently become a moon of the
        /// innermost body. Offsetting by one makes the absent case mean
        /// exactly what we want it to mean.
        ///
        /// Always read this through ParentIndex / IsMoon rather than directly.
        /// </summary>
        [ProtoMember(9)] public int ParentRef;


        /// <summary>
        /// The planet's ACTUAL world-space centre, read back from the entity
        /// after it spawns. Zero means "not yet known -- fall back to Position".
        ///
        /// This exists because Position is the value we ASK for and this is the
        /// value we GET, and they are not the same. IMyVoxelMaps.SpawnPlanet
        /// forwards its position argument to MyWorldGenerator.AddPlanet's
        /// positionMinCorner parameter, so the body's centre ends up half a
        /// diameter away on every axis. Comparing a requested min corner
        /// against a real centre is what made the idempotency check fail and
        /// respawn every planet on every world load.
        ///
        /// Not version-gated: absent on older layouts, which read as zero and
        /// take the fallback path. That is why adding it needs no migration.
        /// </summary>
        [ProtoMember(12)] public SerializableVector3D CenterActual;

        // ProtoMembers 10 and 11 are SKIPPED, not free. The removed Real Stars
        // build added per-planet day-cycle fields to this class as well as the
        // star to SystemLayout, and the numbers it used were never written
        // down. Ten and eleven are the two gaps in this contract, which makes
        // them the two likeliest candidates. Starting the new fields at 13
        // costs nothing and removes the guess.

        /// <summary>
        /// Whether this body should turn under its sun. False means tidally
        /// locked: one face permanently lit, which is a real design choice for
        /// close-in worlds and for moons, not a failure to set a value.
        ///
        /// Only meaningful when Real Stars is present. Ignored otherwise.
        /// </summary>
        [ProtoMember(13)] public bool DayCycleEnabled;

        /// <summary>Length of one day in SECONDS, as Real Stars expects.</summary>
        [ProtoMember(14)] public float DayLengthSeconds;

        [ProtoMember(15)] public bool SpinCounterClockwise;

        /// <summary>
        /// Body class. Null or empty means an ordinary planet or moon -- which
        /// is every body in every layout written before v5, so the absent case
        /// has to be the common case.
        ///
        /// "Exotic" marks something that is a planet only in the sense that the
        /// engine spawns it through SpawnPlanet: currently the black hole at
        /// the centre of a Singularity system. Exotic bodies are excluded from
        /// moons, rings, ore lookups and the temperature colour ramp, and
        /// carry a hazard warning on their GPS marker.
        /// </summary>
        [ProtoMember(16)] public string BodyClass;

        /// <summary>
        /// True once Real Stars has accepted this body's day cycle. Persisted
        /// so a reload does not re-push settings the other mod already stores
        /// in its own save data.
        /// </summary>
        [ProtoMember(17)] public bool CycleApplied;

        /// <summary>
        /// RESERVED. Nothing reads or writes this any more.
        ///
        /// It recorded whether the Procedural Cubemap API had rewritten a
        /// body's terrain. That integration has been removed, and the field
        /// stays behind DELIBERATELY, because removing a ProtoMember number
        /// does not free it: worlds saved while stamping was enabled have an
        /// 18 on the wire, and deleting the field would hand that number to
        /// whatever gets added next. Those saves would then decode someone
        /// else's data into a field that was never theirs.
        ///
        /// So: do not delete it, do not renumber around it, and do not reuse
        /// 18. The next field added here takes 19.
        /// </summary>
        [ProtoMember(18)] public bool TerrainStamped;

        /// <summary>
        /// Which system this body belongs to. 0 for every world written before
        /// multiple systems existed, which is correct: they had one.
        ///
        /// ParentRef stays a layout-wide index, NOT a per-system one. Moons are
        /// appended after every primary within a system and the systems are
        /// concatenated afterwards, so a merge has to add the base offset to
        /// every non-zero ParentRef. Making the index system-relative instead
        /// would have meant touching every existing reader.
        /// </summary>
        [ProtoMember(19)] public int SystemIndex;

        public const string ClassExotic = "Exotic";

        /// <summary>
        /// True for a hazard body such as a black hole. Everything that walks
        /// the planet list for "real" worlds must exclude these.
        /// </summary>
        public bool IsExotic
        {
            get
            {
                return !string.IsNullOrEmpty(BodyClass) &&
                       string.Equals(BodyClass, ClassExotic, StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>True once CenterActual holds a real measurement.</summary>
        public bool HasCenter
        {
            get { return CenterActual.X != 0.0 || CenterActual.Y != 0.0 || CenterActual.Z != 0.0; }
        }

        /// <summary>
        /// Best known centre: measured if we have it, otherwise the requested
        /// position corrected by half the diameter, which is where the engine
        /// will actually put it.
        /// </summary>
        public Vector3D GetCenter()
        {
            if (HasCenter) return CenterActual.ToVector3D();

            // NOT SPAWNED YET: nothing has placed this body, so Position is
            // simply the centre the generator asked for. The spawner converts
            // it to a min corner itself, in GetSpawnMinCorner.
            //
            // This case used to fall into the legacy branch below and report a
            // centre half an octree cube out -- about 113 km for an 85 km
            // planet. PlanetSpawner's duplicate guard compares that point
            // against real bodies with a 5 km tolerance, so if the game ever
            // died between SpawnPlanet and the next save, the reload looked in
            // the wrong place, found nothing, and spawned a second planet on
            // top of the first.
            if (!Spawned) return Position.ToVector3D();

            // Legacy fallback: a body spawned before CenterActual existed had
            // its min corner placed at Position, so its real centre is half an
            // OCTREE STORAGE cube away -- not half a diameter. See
            // PlanetGeometry for why those differ.
            return PlanetGeometry.CenterFromMinCorner(
                Position.ToVector3D(), Size, Generator);
        }

        /// <summary>
        /// The min corner to hand to SpawnPlanet so the body's centre lands on
        /// the orbit this spec describes.
        /// </summary>
        public Vector3D GetSpawnMinCorner()
        {
            return PlanetGeometry.MinCornerFor(
                Position.ToVector3D(), Size, Generator);
        }

        /// <summary>True if this body orbits another body rather than the star.</summary>
        public bool IsMoon
        {
            get { return ParentRef > 0; }
        }

        /// <summary>Zero-based parent index, or -1 if this body has no parent.</summary>
        public int ParentIndex
        {
            get { return ParentRef - 1; }
        }

        public void SetParentIndex(int zeroBasedIndex)
        {
            ParentRef = zeroBasedIndex < 0 ? 0 : zeroBasedIndex + 1;
        }

        public Color GetColor()
        {
            return new Color(ColorPacked);
        }

        public void SetColor(Color c)
        {
            ColorPacked = c.PackedValue != 0 ? (int)c.PackedValue : 0;
        }
    }

    /// <summary>
    /// An asteroid belt or a planetary ring.
    ///
    /// Deliberately NOT streamed. Vanilla streams procedural asteroids in and
    /// out by distance, but anything a player has mined is lost when its cell
    /// unloads unless the modification is tracked. A fixed, deterministic
    /// scattering that persists is simpler and cannot eat someone's work, at
    /// the cost of a permanent entity count that the config caps.
    /// </summary>
    /// <summary>
    /// A captured asteroid: a moon that is a rock, or half of a binary pair.
    ///
    /// WHY THESE ARE VOXEL MAPS AND NOT SMALL PLANETS
    ///
    /// Because that is what they are. A captured body keeps the shape it had
    /// when it was caught -- Phobos is 22 km across and lumpy, Deimos 12 km,
    /// and neither is round because neither is heavy enough to have pulled
    /// itself into a sphere. Space Engineers models exactly that distinction:
    /// a MyPlanet is a displaced sphere with a gravity generator, and a
    /// procedural voxel map is an irregular rock with none.
    ///
    /// So the loss is real and it is the correct loss. THESE BODIES HAVE NO
    /// GRAVITY OF THEIR OWN. One orbiting a planet sits inside its parent's
    /// well, which at 2.5 to 6 parent radii is about four thousandths of a g,
    /// so a player walks it like any other zero-g rock. Phobos is 0.0006 g.
    ///
    /// SIZE IS NOT THE CONSTRAINT IT LOOKS LIKE. There is no clamp anywhere in
    /// the creation path: MyGuiScreenDebugSpawnMenu.CreateProceduralAsteroidStorage
    /// hands the size to MyCompositeShapeProvider.CreateAsteroidShape, rounds
    /// it up with MyVoxelCoordSystems.FindBestOctreeSize -- which just doubles
    /// from 32 until it fits, with no ceiling -- and constructs a
    /// MyOctreeStorage over it. And that storage is LAZY:
    /// MyOctreeStorage.ResetInternal adds exactly ONE MyProviderLeaf for
    /// content and one for materials, wrapping the shape provider at the root.
    /// Nothing is materialised until somebody digs, and only the cells they
    /// dig are split out. A moon-sized rock therefore costs a seed, a radius
    /// and two leaves at spawn.
    /// </summary>
    [ProtoContract]
    public class AsteroidSpec
    {
        [ProtoMember(1)] public string Name;

        /// <summary>Centre, in world metres.</summary>
        [ProtoMember(2)] public SerializableVector3D Position;

        /// <summary>Radius in metres. CreateProceduralVoxelMap takes this directly.</summary>
        [ProtoMember(3)] public float Radius;

        /// <summary>Shape seed. The deposit seed is derived from it, not stored.</summary>
        [ProtoMember(4)] public int Seed;

        /// <summary>
        /// WHAT THIS ORBITS, IN THREE CASES, and the encoding is compact
        /// because it has to survive an old save that has never heard of it:
        ///
        ///      0  the system centre -- a free asteroid, or the large half of
        ///         a binary pair
        ///    > 0  Planets[ParentRef - 1], one-based: a captured moon
        ///    &lt; 0  Asteroids[-ParentRef - 1], one-based: the small half of a
        ///         binary, orbiting the large half
        ///
        /// Zero is the default a deserialised old spec gets, and zero means
        /// "orbits the centre", which is the only one of the three that is
        /// meaningful without any other data. One-based on the positive side
        /// for the same reason every other spec in this file is: index 0 and
        /// "no parent" would otherwise be the same value.
        /// </summary>
        [ProtoMember(5)] public int ParentRef;

        [ProtoMember(6)] public int SystemIndex;

        [ProtoMember(7)] public long EntityId;
        [ProtoMember(8)] public bool Spawned;

        /// <summary>True for the smaller half of a binary pair.</summary>
        [ProtoMember(9)] public bool IsCompanion;

        public Vector3D GetCenter() { return Position.ToVector3D(); }

        /// <summary>True if this rock orbits a planet rather than the star.</summary>
        public bool IsMoon { get { return ParentRef > 0; } }

        /// <summary>True if this rock orbits another asteroid.</summary>
        public bool OrbitsAsteroid { get { return ParentRef < 0; } }

        /// <summary>Zero-based planet index, or -1 if it does not orbit one.</summary>
        public int ParentPlanetIndex
        {
            get { return ParentRef > 0 ? ParentRef - 1 : -1; }
        }

        /// <summary>Zero-based asteroid index, or -1 if it does not orbit one.</summary>
        public int ParentAsteroidIndex
        {
            get { return ParentRef < 0 ? -ParentRef - 1 : -1; }
        }

        public void SetParentPlanet(int zeroBased)
        {
            ParentRef = zeroBased < 0 ? 0 : zeroBased + 1;
        }

        public void SetParentAsteroid(int zeroBased)
        {
            ParentRef = zeroBased < 0 ? 0 : -(zeroBased + 1);
        }

        /// <summary>
        /// The deposit seed, derived rather than stored.
        ///
        /// Separate from the shape seed so the ore layout can be reasoned
        /// about independently, and so retuning rock shapes later would not
        /// move every deposit. Same split the belts already use.
        /// </summary>
        public int DepositSeed { get { return Seed + 7919; } }
    }

    [ProtoContract]
    public class BeltSpec
    {
        [ProtoMember(1)] public string Name;

        /// <summary>-1 for a system belt, otherwise the ONE-BASED index of the
        /// planet this ring surrounds. Same encoding reason as ParentRef.</summary>
        [ProtoMember(2)] public int ParentRef;

        /// <summary>Centre of the annulus. Origin for a belt, the planet for a ring.</summary>
        [ProtoMember(3)] public SerializableVector3D Centre;

        [ProtoMember(4)] public double InnerRadius;
        [ProtoMember(5)] public double OuterRadius;

        /// <summary>Half-thickness perpendicular to the plane.</summary>
        [ProtoMember(6)] public double Thickness;

        [ProtoMember(7)] public float Inclination;
        [ProtoMember(8)] public float PlaneYaw;

        [ProtoMember(9)] public int Seed;
        [ProtoMember(10)] public int Count;
        [ProtoMember(11)] public float MinAsteroidRadius;
        [ProtoMember(12)] public float MaxAsteroidRadius;

        /// <summary>Entity ids of everything spawned, so a reload does not
        /// duplicate the belt and cleanup can find it again.</summary>
        [ProtoMember(13)] public List<long> EntityIds = new List<long>();

        [ProtoMember(14)] public bool Spawned;

        /// <summary>Which system this belt belongs to. 0 in every old world.</summary>
        [ProtoMember(15)] public int SystemIndex;

        public bool IsRing { get { return ParentRef > 0; } }
        public int ParentIndex { get { return ParentRef - 1; } }
        public void SetParentIndex(int zeroBased)
        {
            ParentRef = zeroBased < 0 ? 0 : zeroBased + 1;
        }
    }

    /// <summary>
    /// Vector3D is not ProtoBuf-serializable in the mod sandbox, so carry the
    /// components explicitly. Keep this dumb and total -- no properties that
    /// can throw during deserialization.
    /// </summary>
    [ProtoContract]
    public struct SerializableVector3D
    {
        [ProtoMember(1)] public double X;
        [ProtoMember(2)] public double Y;
        [ProtoMember(3)] public double Z;

        public SerializableVector3D(Vector3D v)
        {
            X = v.X; Y = v.Y; Z = v.Z;
        }

        public Vector3D ToVector3D()
        {
            return new Vector3D(X, Y, Z);
        }
    }

    /// <summary>
    /// One planet that was here before us.
    ///
    /// A snapshot, not a live handle. It records what the body was and where,
    /// at the moment we decided to avoid it, so the decision can be explained
    /// later even if the mod that placed it has been removed.
    /// </summary>
    [ProtoContract]
    public class ForeignBodySpec
    {
        [ProtoMember(1)] public string Name;

        /// <summary>Planet generator subtype, if it could be read. May be empty.</summary>
        [ProtoMember(2)] public string Generator;

        [ProtoMember(3)] public SerializableVector3D Position;

        /// <summary>
        /// Radius in METRES, taken from MyPlanet.MaximumRadius -- the radius
        /// the terrain can actually reach, not the sea-level mean. Clearance
        /// has to be measured against the mountains.
        /// </summary>
        [ProtoMember(4)] public double Radius;

        [ProtoMember(5)] public long EntityId;

        /// <summary>
        /// True when Real Gas Giants claims this body as one of its own.
        ///
        /// Recorded rather than re-asked, because the answer needs the other
        /// mod present and the reason a world was moved should still be
        /// explainable after that mod is uninstalled.
        /// </summary>
        [ProtoMember(6)] public bool IsGasGiant;
    }

}
