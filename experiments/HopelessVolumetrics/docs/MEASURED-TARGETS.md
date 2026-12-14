# What the cloud model is measured against

Every number here came from a published source, was checked against the code,
and has a test behind it. Where the model disagrees with measurement that is
said plainly rather than smoothed over.

Last updated 2026-10-24.

228 checks in `run.sh` hold the claims below. 52 of them are new today and each
was broken on purpose before it was kept.

## The global picture

| Quantity | Measured | Source |
|---|---|---|
| Total cloud amount | 67.6% (land 58.4, ocean 71.7) | ISCCP 1986-93 annual mean, Rossow and Schiffer (1999) Table 5 |
| Mean cloud optical thickness | 3.9 (land 3.8, ocean 3.9) | same |
| Mean cloud-top pressure | 583 mb (land 490, ocean 625) | same |
| Mean cloud-top temperature | 262.1 K | same |
| Mean cloud water path | 65.8 g/m2 (land 75.5, ocean 61.4) | same |
| ISCCP optical depth bins | 0.02-1.3, 1.3-3.6, 3.6-9.4, 9.4-23, 23-60, >60 | Marchand et al. (2010) Table 1a |
| ISCCP cloud-top pressure bins | 10-180, 180-310, 310-440, 440-560, 560-680, 680-800, >800 hPa | Marchand et al. (2010) Table 1b |
| Low cloud with tau > 9.4 | about a fifth of it, North Pacific | Marchand et al. (2010) |

### How much of the sky is each kind of cloud

Percent of area, daytime; ice phase first, liquid in brackets. ISCCP, same
table. These add to about 68%, which is the total cloud amount above.

| Type | Land | Ocean | Total |
|---|---|---|---|
| Cumulus | 1.2 (6.8) | 1.3 (13.2) | 1.2 (11.3) |
| Stratocumulus | 0.9 (6.7) | 0.9 (13.2) | 0.9 (11.2) |
| Stratus | 0.3 (1.5) | 0.2 (1.8) | 0.2 (1.7) |
| Altocumulus | 5.5 (2.9) | 5.0 (4.8) | 5.1 (4.2) |
| Altostratus | 4.0 (4.0) | 3.8 (3.9) | 3.8 (4.0) |
| Nimbostratus | 1.3 (1.5) | 0.9 (0.9) | 1.0 (1.1) |
| Cirrus | 15.8 | 12.0 | 13.2 |
| Cirrostratus | 5.3 | 6.0 | 5.8 |
| Deep convection | 2.5 | 2.7 | 2.6 |

**About 40% of the Earth's cloud area is above the boundary layer, and this
model draws none of it.** Altocumulus plus altostratus is about 18% of the
sky; cirrus plus cirrostratus plus deep convection is about 22%. Everything
the simulation produces today is a boundary-layer deck. That is the largest
single gap, and it is a gap in what is drawn, not in what is known.

## Low cloud, which is what the model does have

| Quantity | Measured | Source | Model |
|---|---|---|---|
| Marine Sc liquid water path | 40-150 g/m2 | Wood (2012) | 107 g/m2 |
| Marine Sc thickness | 200-500 m, median 320 | Wood (2012) | 300 m |
| Midlatitude/Arctic Sc thickness | median 420 m | Wood (2012) | - |
| Cloud-top longwave flux divergence | 50-90 W/m2, in the top few metres | Wood (2012) | not modelled |
| Cloud-base longwave divergence | a few to 20 W/m2 over about 100 m | Wood (2012) | not modelled |
| Entrainment closure | we/w* = A w*^2/(h db); A about 0.2 dry, much larger for Sc | Wood (2012) | lateral only |
| Diurnal LWP amplitude | over 20% of the mean, peak before dawn | Wood (2012) | night profile only |
| Land diurnal amplitude | roughly double the ocean's | Wood (2012) | not modelled |
| Droplet number, remote marine | 50 per cm3 or less, under 10 when very clean | Wood (2012) | 100 |
| Droplet number, continental | over 200, some air over 500 per cm3 | Wood (2012) | 600 |
| Subadiabaticity from entrainment | about 20% | Nicholls and Leighton (1986) via Wood | fitted per plume |

## Mid-level cloud, not yet drawn

| Quantity | Measured | Source |
|---|---|---|
| Supercooled liquid layer depth | mean 350 m, range 80-1000 | Carey et al. (2008) |
| Ice layer depth | mean 1180 m, range 170-2240 | Carey et al. (2008) |
| Mixed-phase layer | starts 30 m below top, mean 310 m deep | Carey et al. (2008) |
| Ice virga below base | mean 870 m, up to 1880 | Carey et al. (2008) |
| Liquid cloud top temperature | -12 to -26 C, heights 4600-6300 m | Carey et al. (2008) |
| Peak LWC position | at or near cloud top, 9 of 12 profiles | Carey et al. (2008) |
| Glaciated cloud max LWC | below 0.02 g/m3 | Carey et al. (2008) |
| Altocumulus liquid depth | just over 200 m | Lloyd et al. (2020) |
| Potential temperature well mixed | at least 600 m below the inversion | Lloyd et al. (2020) |
| Cloud top | 5400-5800 m at -27 to -31 C | Lloyd et al. (2020) |
| Peak LWC | near 0.1 g/m3 at cloud top, mostly subadiabatic | Lloyd et al. (2020) |
| Droplet number | about 30 per cm3, constant in cloud | Lloyd et al. (2020) |
| TKE | about 0.5 m2/s2, 150-400 m below the inversion | Lloyd et al. (2020) |
| Vertical velocity sigma | 0.5 m/s at 150 m below the inversion | Lloyd et al. (2020) |
| Updraft / downdraft peaks | +1.5 / -2.0 m/s in the liquid cloud | Lloyd et al. (2020) |
| Skewness of w' | -0.20 to -0.79, NEGATIVE | Lloyd et al. (2020) |
| Ice production temperature | about -30 C | Lloyd et al. (2020) |
| Ice crystal number | 0.5-5 per litre | Lloyd et al. (2020) |
| Layer lifetime | 9-10 hours in one case | Carey et al. (2008) |

The negative skewness is the structural point, and it is why a mid-level deck
cannot be built out of the surface parcel this model already has. A
stratocumulus deck is driven from BELOW by surface heating, so its vertical
velocity distribution is positively skewed - narrow strong updrafts in a broad
weak sink. An altocumulus is driven from ABOVE by longwave cooling at its own
top, so the skewness reverses: narrow strong DOWNdrafts. The cloud sits in the
top 200-350 m of a circulation 600 m or more deep that hangs beneath it.

## High cloud, not yet drawn

| Quantity | Measured | Source |
|---|---|---|
| Occurrence | 37-43% of the time, midlatitude site | Mandija et al. (2024) |
| Mean cloud mid height | 10.8 +/- 1.35 km | same |
| Mean geometrical thickness | about 1.6 km | same |
| Mean mid-cloud temperature | -54.9 C | same |
| Modal base / mid / top | 10.5 / 11.3 / 12.2 km | same |
| Mean optical depth | 0.39 +/- 0.46 | same |
| Subvisible / thin / opaque | COD < 0.03 / 0.03-0.3 / > 0.3 | same |
| Occurrence of each | 5.2% / 57.1% / 37.7% | same |
| Single-layer fraction | 66.7% | same |

Optical depth 0.39 is the number to hold on to. A cirrus veil is not a white
cloud; it is a haze that cuts the sun a little and shows as structure against
a blue sky. The model's boundary-layer deck runs an optical depth two to three
orders of magnitude larger than this.

## Cloud geometry

| Quantity | Measured | Source | Model |
|---|---|---|---|
| Cloud size distribution | lognormal, location 1000 m, spread 0.5 | Stull, Practical Meteorology eq. 6.6 | CloudSize.Density, exact to four figures |
| Dominant width | about 800 m | same | 778 m, = L exp(-S^2) |
| Diameter against depth, cumuliform | roughly equal | Stull ch. 6 | not enforced |
| Cloud-shadow perimeter fractal dimension | 1.35 +/- 0.05 (Lovejoy 1982, 1 km to 1000 km); 1.32 from Stull's own box count; cirrus 1.37, trade cumulus 1.28, cumulonimbus 1.18 | Stull eq. 6.7, Lovejoy (1982), Batista-Tomas (2016) | **1.290 on the shipped weather map, up from 1.023** |
| Sky cover in oktas | clear 0, few 1-2, scattered 3-4, broken 5-7, overcast 8 | Stull ch. 6 | - |
| WMO etage boundaries, midlatitude | low surface-2 km, middle 2-7, high 5-13 | Stull Table 6-1 | - |
| Tropopause height | 8 km polar, 11 midlatitude, 18 tropical | Stull ch. 6 | 11 km implied |

The fractal dimension has now been measured and it is the clearest statement
of the organisation gap anywhere in this document. `CloudSize.FractalDimension`
coarsens the thresholded coverage field by majority vote and fits the growth of
its perimeter: a disc comes out at 0.998, independent random pixels at 2.018,
so the instrument spans the range. The coverage field comes out at **1.012**.

That is the outline of a circle. **Fixed, and measured on the artefact rather
than the model.** The level sets of a scale-invariant field with Hurst exponent
H have fractal dimension 2 - H, so Lovejoy's 1.35 fixes H at 0.65 and nothing
in the code chooses it. `src/CloudField.cs` raises that field with as many
octaves as the map width can hold without aliasing, and the weather map is
built from it.

Measured before and after on the shipped 2048x1024 map, with the same
global-mean solve applied to both so the comparison is fair:

| | old noise, 3 octaves at 0.14 | CloudField, 8 octaves at Lovejoy's exponent |
|---|---|---|
| boundary fractal dimension | 1.023 | **1.290** |
| area-weighted mean cover | 0.676 | 0.676 |
| 5th / 95th percentile of cover | 0.506 / 0.912 | 0.000 / 1.000 |
| fraction of texels above half cover | **0.955** | **0.721** |

The last row is the one that matters for how the planet reads from orbit. The
old map had 95.5% of its texels above half cover, in a narrow band from 0.51 to
0.91 - a grey overcast everywhere, with no genuinely clear sky anywhere on the
planet. The new map is bimodal, as cloud fraction is observed to be, and the
subtropics are actually clear.

The remaining 1.29 against 1.35 is resolution: the finest octave the map can
hold without aliasing is 1024 cycles on a 2048-texel map, which is exactly
Nyquist. Roughness below one map texel has to come from the shader's detail
noise, which is the third component of Schneider's structure and exactly what
it is for.

A straight box count was tried first and gave 0.75 for a plain disc, where the
answer has to be 1: on a digitised circle the staircase runs flat for several
pixels, so small tiles along those runs come out entirely inside or entirely
outside and the count undershoots. The bias was almost exactly the size of the
signal, reporting 0.77 for the coverage field - the circle looked fractal and
the field looked as smooth as a circle. The instrument is now checked against
two shapes of known dimension before it is pointed at anything.

Three more wrong turns, all caught by measuring rather than by assuming the
change had worked:

- A **linear** synoptic term grew without bound, so where it dominated the
  clamp pinned the field flat and the cloud edge ran along a smooth synoptic
  contour. Raising its weight from 0 to 6 took the zonal span from 0.07 to the
  measured 0.25 and took the boundary dimension from 1.302 down to 1.117 - the
  weather and the shape in direct competition, every setting sacrificing one.
  Bounding it with a tanh resolves it, and is the more physical form, because
  cloud fraction saturates.
- The **octave count** was fixed at ten, so the finest octave was eight times
  past Nyquist and aliased into white noise. The field measured 1.566 where
  1.35 was derived. The roughness was right and the sampling was wrong, and the
  number alone cannot tell those apart. The arithmetic also has to be done in
  cycles around the planet, not in the noise lattice's own units, because a
  lattice frequency f on a unit sphere is 2*pi*f cycles round a great circle -
  forgetting the 2*pi lets through six times too many octaves.
- The field's **standard deviation was 0.38, not 1**, because dividing by the
  root-sum-square of the octave amplitudes makes the octaves commensurable
  without making the total unit variance. The amplitude constant was documented
  as "one standard deviation of cloud fraction" and was silently 0.38 of that.

## Convection

| Quantity | Measured | Source | Model |
|---|---|---|---|
| Fractional entrainment rate | epsilon = 0.2/R | Simpson and Wiggert (1969), Simpson (1971), Siebesma and Cuijpers (1995) | Plume.EntrainConstant |
| Entrainment drag coefficient b | published range 0.5 to 2, several studies use 1 | Vogel et al. (2021) review, Table 2 | 1.0 |
| Kessler autoconversion threshold | 0.001 kg/kg | Kessler (1969) | Plume.AutoconversionThreshold |
| Kessler autoconversion rate | 0.001 per second | Kessler (1969) | Plume.AutoconversionRate |
| Kessler accretion | k2 qc qr^0.875, k2 = 2.2 /s | Kessler (1969) | NOT MODELLED |
| Convective inhibition bands | under 60 J/kg breaks if triggered, 60-100 needs an exceptional trigger, over 100 unlikely | Stull Table 14-4 | Parcel.OrdinaryTrigger |

## Where the model still disagrees with measurement

Said here rather than left for someone to find.

1. **No mid-level or high cloud at all.** About 40% of the Earth's cloud area.
   The physics for it is in the tables above; none of it is built.

2. **Deep convective water path is still too high.** A severe plume carries
   about 16 kg/m2 where a few kg/m2 is the observation. The cause is known:
   Kessler accretion is not modelled, and ice-phase fallout is represented by
   an observational ceiling rather than by crystal growth and aggregation. The
   warm part of a tower sits at the 3.5 g/m3 ceiling for three kilometres and
   that alone is 10 kg/m2.

3. **The compact profile the renderer evaluates is a poor fit to a deep
   cloud.** Worst-point error against the plume integration: 6% for a marine
   deck, 48% for a 12 km tower. A single exponential cannot represent
   cap-then-glaciate. Bounded by a test at 0.60 so it cannot drift further
   unnoticed.

4. **Cloud-top radiative cooling is not modelled.** 50-90 W/m2 across the top
   few metres is what drives a stratocumulus-topped boundary layer, deepens it
   overnight, and makes the liquid water path peak before dawn with an
   amplitude over 20% of the mean. The nocturnal model cools the SURFACE
   (Stull's stable-boundary-layer equations) and does not cool the cloud top.

5. **One airmass for the whole planet.** The size distribution now gives a
   spread of optical depths from one airmass, which is the larger half of the
   problem, but every cell of the weather map still shares a single sounding.

7. **The zonal cloud climatology is TYPED, and it should not be.** Earth's
   cloud amount near 20 degrees runs 10-15% below the global mean and the
   midlatitude storm region near 60 degrees runs 15-25% above it (Stubenrauch
   et al. 2013), a span of about +0.26. The frontogenesis model produces 0.08
   to 0.10, with a sign that flips between -0.099 sampled at 2048x1024 and
   +0.075 at 384x192 - and a signal whose sign depends on the sampling is
   weaker than the noise in measuring it. So the model has almost no
   latitude-organised cloud signal at all, rather than one that is backwards.

   The mechanism is understood. Cloud fraction is a clamped quantity, so its
   mean is concave near the overcast end, and a latitude with strong fronts and
   clear air between them averages out LESS cloudy than one with uniform weak
   ascent. The model's 60 degrees has high ascent VARIANCE, not a high ascent
   mean - five frontal lobes with clear air between them. On Earth the storm
   track is cloudy between the fronts as well, because post-frontal air over a
   cold ocean fills with stratocumulus, and that cloud is not controlled by
   synoptic ascent at all. It is controlled by the boundary layer, which this
   model does not couple to the map.

   There is also **no ITCZ**: zonal-mean ascent within 15 degrees of the
   equator is four orders of magnitude below the midlatitude value, because
   frontogenesis is a midlatitude mechanism and tropical convergence is driven
   by the Hadley circulation, which is not modelled.

   Until that exists the weather map keeps a typed latitude table, labelled in
   the generator as what it is, because deleting it would make the planet worse
   rather than purer.

6. **Entrainment is lateral only.** Wood's closure for a stratocumulus deck is
   cloud-top entrainment driven by radiative cooling, which is a different
   mechanism from the 0.2/R lateral entrainment of a plume, and it is the one
   that sets a deck's depth.
