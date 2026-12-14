# HopelessVolumetrics - real cloud types, weather, and severe weather

Design note, 2026-10-23. Answers three asks: can clouds change with weather like
real life; can we have real cloud types; can we have hurricanes, tornadoes, hail.

Short answer to all three: yes, and the right way to get there is to **stop
painting appearance and start storing physics**. Cloud genus is not an artistic
choice in nature - it is the output of three numbers. If the textures carry
those numbers, the ten classical cloud types fall out of the shader for free,
and severe weather is the same model pushed past a threshold.

## 1. What the real classification actually is

The WMO sorts clouds into ten genera across three **etages** (levels). The etage
boundaries move with latitude, which matters to us because our weather map is
already latitude-aware:

| etage | polar | temperate | tropical | genera |
|---|---|---|---|---|
| High | 3-8 km | 5-13 km | 6-18 km | Cirrus, Cirrocumulus, Cirrostratus |
| Middle | 2-4 km | 2-7 km | 2-8 km | Altocumulus, Altostratus, Nimbostratus |
| Low | surface-2 km | surface-2 km | surface-2 km | Stratus, Stratocumulus, Cumulus, Cumulonimbus |

**This immediately explains why vanilla Space Engineers skies read as wallpaper.**
Measured from the game earlier today, Earthlike's four cloud layers sit at
6,840 / 7,200 / 10,800 / 14,400 m above sea level. Compare the table: that is
**entirely the high etage**. Vanilla has no low cloud and no middle cloud at
all - no cumulus, no stratus, nothing you could fly through or under. Every
cloud in the game is, in effect, cirrus painted to look like cumulus.

Fixing that is a definition change, not a shader change, and the plugin can make
it because it rewrites `CloudLayers` before the render objects are created.

## 2. The three numbers that decide everything

**Cloud base comes from the lifting condensation level.** Espy's equation:

```
LCL height ~= 125 m/K * (T - Td)
```

derived from the difference between the dry adiabatic lapse rate (~9.8 K/km) and
the dew-point lapse rate (~1.8 K/km), giving ~8 K/km, and 1/8 km per K = 125 m/K.
Accurate to about 1% under normal conditions.

We do not have to store temperature and dew point separately. Near-surface
relative humidity and dew-point depression are tied together closely enough that

```
T - Td ~= (100 - RH) / 5        (good for RH above roughly 50%)
LCL    ~= 25 m * (100 - RH)
```

so **relative humidity alone gives a realistic cloud base**: RH 95% -> 125 m,
RH 80% -> 500 m, RH 50% -> 1,250 m. Those are the right numbers for real skies.

**Stability decides shape.** Stable air spreads cloud into layers; unstable air
builds it vertically. This is the single switch between the *-stratus* family
and the *-cumulus* family at every etage.

**Instability magnitude decides depth, and therefore severity.** Convective
Available Potential Energy, in J/kg:

| CAPE | regime |
|---|---|
| < 1,000 | weak |
| 1,000 - 2,500 | moderate |
| 2,500 - 3,500 | very unstable |
| > 3,500 | extreme |

So: **humidity, stability, and the strength of that instability.** Three numbers.
Our weather map already has two channels, and the third is a consequence of the
other two plus altitude.

## 3. The genus table, as the shader will evaluate it

At a sample point the shader knows its altitude, the local humidity and the
local instability. That is enough to place every genus:

**Low etage (surface to 2 km)**
- stable, moist, base at the LCL -> **Stratus**: featureless sheet, no structure
- stable, moist, some mixing -> **Stratocumulus**: lumpy sheet, visible cells
- unstable, moderate CAPE -> **Cumulus**: detached heaps, flat base at the LCL,
  tops 1-3 km. The flat base is not a stylistic choice - every cumulus in a
  given airmass shares one base because they share one LCL.
- unstable, CAPE > ~1,000 -> **Cumulonimbus**: base at the LCL, top at the
  tropopause, anvil spreading where it hits the inversion

**Middle etage (2-7 km)**
- stable, moist -> **Altostratus**: grey sheet, sun visible as through glass
- slightly unstable, moist -> **Altocumulus**: rolls and patches
- deep moisture through the column -> **Nimbostratus**: thick, dark, raining,
  spanning low and middle together

**High etage (5-13 km temperate)**
- moist aloft -> **Cirrus**: ice, fibrous, wind-sheared streaks
- more moisture -> **Cirrostratus**: veil (and the 22-degree halo, if we want it)
- instability aloft -> **Cirrocumulus**: fine ripples

The nicest property of doing it this way: **a cumulonimbus automatically grows
its own cirrus anvil**, because deep convection carries moisture into the high
etage and the model then places high cloud there. Nothing has to special-case it.

### Getting high cloud to decorrelate from low cloud, for free

Real skies often show cirrus over a clear low level - that is the classic
warm-front signature, where high cloud runs hundreds of kilometres ahead of the
surface system because upper winds are much faster.

We reproduce that without a third data channel by **sampling the weather map at
a rotated direction for the high etage**, offset along the upper-level wind.
Physically motivated, free, and it gives exactly the look it should.

## 4. Severe weather

Everything the user asked for is the same model past a threshold. These are real
operational numbers, not invented ones.

**Thunderstorm**: CAPE above ~1,000 J/kg. Already covered by the Cb branch.

**Supercell**: CAPE plus **0-6 km bulk shear of 35-40 knots**. Shear is what
separates updraft from downdraft and lets a storm persist instead of raining
itself out. Visually it is what tilts the tower and spreads the anvil downwind -
and a tilted, sheared tower is instantly readable as "that one is dangerous".

**Tornado**: a supercell plus a **low cloud base**. Operationally the level of
free convection below ~2,000 m makes tornadoes more likely with supercells. In
our model that is the LCL term again, so a humid airmass lowers the base and
raises tornado risk by the same arithmetic that drew the cloud. No new field.

**Hail**: strong updraft, so it tracks CAPE directly, gated on the updraft
reaching above the freezing level. Size scales with CAPE.

**Hurricane**: the six preconditions, from NOAA's Hurricane Research Division -

1. sea surface temperature at least **26.5 C**, through roughly **50 m** depth
2. an atmosphere unstable enough for moist convection
3. moist air in the mid-troposphere, around **5 km**
4. at least **500 km from the equator** (below that the Coriolis force is too
   weak to spin up a vortex)
5. a pre-existing near-surface disturbance with vorticity and convergence
6. vertical wind shear **below about 10 m/s** (20 knots) through the troposphere

Note condition 6 is the opposite of the supercell requirement - shear *makes*
supercells and *kills* hurricanes. That tension is real and worth keeping,
because it means the two severe-weather types naturally occur in different
places, which is what happens on Earth.

**This is where HopelessHydro pays off.** Hydro already carries sea surface
state, wind speed and fetch. Conditions 1 and 6 are things it already knows. A
hurricane that forms over warm water, intensifies while shear stays low, and
collapses when it crosses land or cold water is not a scripted set piece - it
is those six tests evaluated every tick. That is the version worth building.

## 5. What this needs that we do not have yet

Honest accounting, because the gap matters more than the plan.

**A static baked weather map cannot change.** Everything above describes a
*field*; the two textures we generated today hold one frozen sample of it. For
weather that evolves, something must update per frame. That means a C# patch
that either rewrites a small dynamic texture or feeds storm parameters in a
constant buffer. The cloud constant buffer is engine-owned, so this is a real
piece of work - bounded, but real, and it is the gate on all of section 4.

**Ten genera is not ten branches.** Implemented literally that is a branchy,
slow shader. It should be a continuum with the genera as landmarks: two
continuous axes (stratiform-to-cumuliform, and depth) plus altitude, with the
named types being regions of that space. Same output, no branching.

**The low etage changes the cost picture and we have not measured it.** All of
today's cost work assumed the vanilla 67,200-70,800 m slab. Clouds at 500 m to
3 km are much closer to the camera, so they cover more screen and need finer
steps. The chord gets shorter, which helps, but samples-per-pixel near the
camera goes up. **This has to be measured before anyone promises it.**

**Severe weather needs a simulation, not just a shader.** Storms that form,
move, and decay are a plugin-side system with its own state - the same ledger
pattern HopelessWolves already uses for animals, where most storms are numbers
and only nearby ones get fully represented.

## 6. Order of work

1. Shader that marches the two textures we already have, at the **vanilla**
   altitudes. Proves the march, the atlas sampling and the cost. Nothing new.
2. Move the layer down and add the vertical profile, so low and middle etages
   exist at all. This is where it stops looking like Space Engineers.
3. Genus continuum from humidity and instability. Cirrus anvils appear here.
4. Dynamic weather: the C# per-frame feed. Unlocks everything moving.
5. Severe weather on top of the dynamic field, with the thresholds in section 4.

Steps 1 and 2 are the ones that change how the game looks. Steps 4 and 5 are the
ones the user is most excited about, and they depend on 1-3 being solid, so the
temptation to jump to hurricanes should be resisted until the march is measured.

## Sources

- WMO International Cloud Atlas, etage definitions and genera
  https://cloudatlas.wmo.int/en/some-useful-concepts-levels.html
- Lifting condensation level / Espy's equation
  https://en.wikipedia.org/wiki/Lifting_condensation_level
- Severe weather parameter thresholds (CAPE, bulk shear, LFC height)
  https://www.lakeeriewx.com/Reference/SevereReference.html
- NOAA AOML Hurricane Research Division, tropical cyclogenesis preconditions
  https://www.aoml.noaa.gov/hrd/tcfaq/A15.html
