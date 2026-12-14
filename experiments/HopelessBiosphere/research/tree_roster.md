# Plant roster per land biome (HopelessBiosphere, 2026-11-02)

Owner 2026-11-02: "You will need more trees than that." One model per biome is not enough: each biome gets the species that make up most of its stands, weighted by measured abundance where a source gives it. Each species is one model with 2-4 size/age variants (young, mature, old or dead), so a stand never repeats.

Every model: photos first, then branch cards + edited normals + hand LODs (~2k tris LOD0) + billboard far LOD (skill: foliage-asset-pipeline). GAME CHOICE where no number was found.

## Tropical rain forest (BCI 50 ha plot, Panama; 225 species, 21,457 trees; sads R package data `bci`)

| Species | trees | share | form (what the model is) |
|---|---|---|---|
| Faramea occidentalis | 1717 | 8.0 % | understory treelet, glossy leaves |
| Trichilia tuberculata | 1681 | 7.8 % | mid-canopy tree, compound leaves |
| Alseis blackiana | 983 | 4.6 % | canopy tree, straight bole |
| Oenocarpus mapora | 788 | 3.7 % | clustering palm |
| Poulsenia armata | 755 | 3.5 % | canopy tree, spiny, large leaves |
| Quararibea asterolepis | 724 | 3.4 % | canopy tree, tiered branches |
| Hirtella triandra | 681 | 3.2 % | understory tree |
| Gustavia superba | 644 | 3.0 % | treelet, leaves in rosettes at branch tips |
| Virola sebifera | 617 | 2.9 % | mid-canopy, whorled horizontal branches |
| Socratea exorrhiza | 346 | 1.6 % | stilt-root palm |
| Ceiba pentandra (emergent) | few | <1 % | emergent, buttresses, umbrella crown above the canopy |

Models: 8 (the first 9 forms merge treelets that look alike) + the emergent Ceiba as the landmark tree.

## Temperate rain forest (Hoh, Olympic NP; NPS)

Sitka spruce and western hemlock dominant (to ~76 m, 9-18 m around); bigleaf maple and vine maple (moss-draped); understory sword fern, lady fern, salmonberry, huckleberry, Oregon oxalis; moss on floor and trunks. Numbers NOT FOUND -> GAME CHOICE weights: Sitka spruce 35, western hemlock 35, bigleaf maple 15, western redcedar 10, vine maple 5.
Models: 5 trees + nurse log + sword fern + salmonberry.

## Temperate seasonal (deciduous) forest (USFS NSVB Region 9 National Forests, top 10 by biomass)

Sugar maple, red maple, white oak, quaking aspen, northern red oak, red pine, black cherry, yellow birch, black oak, paper birch (59.4 % of biomass together; per-species shares NOT FOUND -> weights by rank, GAME CHOICE).
Models: 8 (sugar maple, red maple, white oak, northern red oak, black cherry, yellow birch, red pine, aspen) + spicebush/witch-hazel shrub + fern.

## Boreal forest (interior Alaska FIA 2014 pilot, 98 plots: share of plots where recorded)

Black spruce 68 %, Alaska paper birch 67 %, white spruce 58 %, quaking aspen ~16 %, balsam poplar ~6 %, tamarack present; willows and green alder as shrubs. Single-condition plots: black spruce 38, birch 20, white spruce 8, aspen 3, balsam poplar 3.
Models: 6 (black spruce, white spruce, paper birch, aspen, balsam poplar, tamarack) + willow + alder.

## Savanna (Kruger NP landscape types)

Mopane, knob-thorn (Senegalia nigrescens), umbrella thorn (Vachellia tortilis), marula, red/russet bushwillow (Combretum), leadwood, baobab, sickle-bush, magic guarri; riverine: sycamore fig, jackal-berry, sausage tree. Abundance NOT FOUND -> GAME CHOICE: mopane 25, bushwillows 20, knob-thorn 15, umbrella thorn 15, marula 10, leadwood 5, sickle-bush 5, baobab 2, others 3.
Models: 9.

## Woodland / shrubland (chaparral: FEIS BpS 11050)

Chamise, buckbrush (Ceanothus cuneatus), manzanita, flannelbush, bush mallow, tree poppy; trees few. Add scrub oak and scattered coast live oak / gray pine for the woodland side (GAME CHOICE weights).
Models: 7 shrubs/trees.

## Desert, cold desert, grassland, tundra (no trees; shrubs and herbs)

- Hot desert (Mojave/Sonoran): creosote bush, white bursage, Joshua tree, saguaro, ocotillo, cholla, mesquite (washes).
- Cold desert: big sagebrush, rabbitbrush, Utah juniper, bunchgrass.
- Grassland: grass tufts (big bluestem / blue grama), forbs.
- Tundra: dwarf birch, diamond-leaf willow, Labrador tea, cotton-grass tussocks, lichen mats.
Models: ~16.

## Total

About 60 models. Order: the biomes with the most land on EarthLike (v7 climate) first, and where Keen's trees are most wrong: tropical rain forest, savanna, boreal, deciduous, temperate rain forest, chaparral, then the shrub biomes.

## Food-web count: savanna (measured 2026-11-02)

Source: Baskerville et al. 2011, PLoS Comput Biol 7:e1002321, Tables S1-S2 (figshare 130042, CC BY 4.0; saved in research/serengeti/): 161 species, 129 plants, 23 herbivores, 9 carnivores, 592 feeding links (mammals only; birds and insects are not in this web).
Greedy cover (tools/foodweb_cover.py): every herbivore keeps at least K of the plants it eats in the source.

| K | plants | which |
|---|---|---|
| 1 | 3 | |
| 3 | 11 | Themeda triandra, Cynodon dactylon, Heteropogon contortus, Andropogon greenwayi, Panicum maximum, Aristida, Acacia robusta, A. senegal, A. seyal, Echinochloa haploclada, Hyperthelia dissoluta |
| 5 | 18 | the 11 + Solanum incanum, Sporobolus ioclados, Hibiscus, Bothriochloa insculpta, Acacia tortilis, Digitaria ternata, Harpachne schimperi, Hyparrhenia filipendula |

Most-eaten plants: red oat grass Themeda triandra (19 of 23 herbivores), Bermuda grass Cynodon dactylon (17), Heteropogon contortus (15). 30 of the 129 plants feed one herbivore only.
Plan for savanna: the K=5 set (18 food plants: 12 grasses as variants of 3 tuft meshes, 4 acacias, 1 shrub, 1 forb) + the look trees (marula, baobab, Balanites, Commiphora) -> about 14 models, 22 variants. The savanna species follow the Serengeti web, not Kruger.

## Food-web count: tundra and boreal forest (GloBI, 2026-11-02)

Source: GloBI (api.globalbioticinteractions.org /taxon/<herbivore>/eats, read 2026-11-02, saved research/globi/globi_diets_2026-11-02.json, 22 herbivores). Diet records are from each animal's whole range; only genera on the biome's flora list count (research/globi/flora_tundra.txt: Toolik Lake plot dominants, arcticatlas TL Table 1; flora_boreal.txt: FIA 2014 + Kluane + BOREAS genera, the rest marked GAME CHOICE). Coarse records count as food groups GRASS, SEDGE, MOSS, LICHEN. Tool: tools/globi_cover.py.

| Biome | herbivores with local food | food genera (all) | K=3 | K=5 |
|---|---|---|---|---|
| Tundra | 8 of 10 (lemming L. trimucronatus and ground squirrel: no usable records) | 29 | 4 | 7: grass, willow, moss, sedge, Carex, horsetail, lichen |
| Boreal | 12 of 13 (Myodes rutilus: none) | 42 | 9 | 12: grass, Rubus, birch, willow, aspen/poplar, larch, spruce, serviceberry, horsetail, cotton-grass, lichen, cinquefoil |

Moss and lichen are ground materials (no model). So the minimum models: tundra ~5, boreal ~11; all local foods: tundra ~22, boreal ~36. GloBI is thin for small rodents (lemmings, voles recorded only as "Poaceae", "Bryophyta"): the minimum is a floor, not the target.

## Food-web count: all 10 biomes (2026-11-02)

Same method (GloBI diets of 77 herbivores filtered by each biome's local flora; savanna from the Serengeti web). Flora lists in research/globi/: tropical = BCI 50 ha plot genera; deciduous = NETN quadrats/trees/shrubs; grassland = Konza PVC02 (codyn knz_001d); desert = Mojave region list (Wikipedia); chaparral = Santa Monica Mtns (CSUN) + FEIS BpS 11050; cold desert = FEIS BpS 1125; temperate rain = USGS + NPS Olympic pages. Full table: research/globi/min_sets.txt.

Minimum food plants (every herbivore keeps 5 of its foods): tundra 7, boreal 12, tropical 7, deciduous 12, temperate rain 10, chaparral 6, desert 18, grassland 6, cold desert 5, savanna 18. Together 74 food genera (moss and lichen are ground). GloBI is thin for small rodents and for grassland and cold-desert herbivores (7 and 10 local food genera), so these are floors. Plan: 74 food plants + the forest trees that set each biome's look -> about 120 models, with grasses sharing tuft meshes.

## Savanna in the game (v0.43.0, 2026-11-03)

Measured before building (game IL and EarthLike files):
- Item spots: legacy planets (EarthLike) get ItemsPerSqMeter 0.0034 (one spot per ~290 m2), sector 200 m, random scan
  (MyWorldEnvironmentDefinition.FromLegacyPlanet). Item types made there: Tree, Bush, Forageable, VoxelMap.
- A spot: the mapping for (biome value, voxel material) whose rule passes; one weighted draw from its items' densities
  (MyProceduralLogicalSector.GetItemForPosition). Keen's rules go by material name, so our own materials get only our items.
- Keen's tree LODs: LOD1 20 m, LOD2 65-150 m, LOD3 300-450 m = 12-27 tris of crossed planes.
So: grass is ground foliage (cards in the material's texture array, GPU billboards), not items (34 spots/ha is far too few for a sward).
- HS_SavannaLong (45 % of savanna ground): long grass cards (red oat 6 of 14 cards, GAME CHOICE share for the dominant grass), trees 0.7 + shrubs 0.2 a spot.
- HS_SavannaShort (30 %): short-grass plain cards, shrubs 0.25 a spot, no trees (Serengeti short-grass plains are treeless).
- Trees ~24 a ha on long grass, ~11 a ha over all savanna: canopy ~10-14 % against 24 % measured (SC01, Kruger). The spot count
  limits it (Keen's own dense forest is 0.6 a spot). GAME CHOICE until clump models (2-4 trees a spot) exist.
- Tree weights (GAME CHOICE, no Serengeti abundance found): umbrella thorn 25, desert date 14, robust thorn 12, gum arabic 12,
  red acacia 12, myrrh 12, marula 8, baobab 5 (a quarter of baobabs leafless). Shrubs: Solanum 60, Hibiscus 40.

## Boreal in the game (v0.44.0)

- Grounds: HS_BorealFloor (moss floor under the trees, copy of Keen's Woods_grass, landcover 70) and HS_BorealMeadow (openings and wet meadows, copy of Keen's Grass, landcover 15). Fallbacks when boreal.on 0 or not loaded: Woods_grass, Grass.
- Cards: BorealFloor 8 (horsetail 3, cloudberry 3, bluejoint 1, cotton-grass 1), BorealMeadow 8 (bluejoint 4, cotton-grass 2, horsetail 1, cloudberry 1); 1.0 x 1.5 m; density 3 / 5 (GAME CHOICE).
- HS_BorealTrees weights: black spruce 38, paper birch 20, white spruce 8, aspen 3, balsam poplar 3 (interior Alaska FIA single-condition plots), tamarack 4 (GAME CHOICE).
- HS_BorealShrubs weights: Bebb willow 30, green alder 25, raspberry 20, serviceberry 15, shrubby cinquefoil 10 (GAME CHOICE).
- Chance a spot (plugin defaults): floor trees 0.75 + shrubs 0.2; meadow trees 0.15 + shrubs 0.45. Same spot limit as savanna (0.0034 per m2), so the forest is open: about 1 tree per 390 m2 on the floor. Real black-spruce stands are denser; clump models are the fix (later).

## Deciduous forest measured (NETN 2006-2026, 2026-11-03)

Source: NPS NETN Forest Monitoring 2006-2026 data package (IRMA 2315861): TreesByEvent (761440), StandTreeHeights (761438), MicroplotShrubs (761425), QuadSpecies (761429). Deciduous parks only (not ACAD), no QA/QC visits, last visit per plot: 198 plots, 2300 live trees (status A*). Tool: tools/netn_trees.js.
- Live basal area share: eastern white pine 14.6, sugar maple 11.4, red maple 11.0, eastern hemlock 10.1, northern red oak 9.4, tulip tree 6.9, black oak 5.6, black birch 4.7, white oak 4.0, American beech 3.6, white ash 2.5, chestnut oak 1.4, yellow birch 1.2 (stems: sugar maple 17.6, red maple 13.7, hemlock 11.0, white pine 9.1, black birch 7.3, beech 5.9).
- Stand heights: co-dominant median 26.1 m (p10 19.5, p90 34.1, n 2143); intermediate median 19.7 m (p10 14.9, p90 25.0).
- Microplot shrub cover share: Japanese barberry 20.9, exotic honeysuckle 15.9, glossy buckthorn 9.7, witch-hazel 7.7, spicebush 7.5, multiflora rose 4.6, Rubus (all) ~8.6. The top three are invasive exotics.
- Quadrat cover share: ferns ~15 (sensitive fern 6.5, hay-scented 1.9, intermediate wood fern 1.8, cinnamon 1.6, lady 1.4, Christmas 1.1, New York 1.1), Carex 4.2, Rubus 4.4, sugar maple and beech seedlings 6.1. Food forbs are rare under the canopy: Ranunculus 0.14, Elymus 0.10, Taraxacum 0.04, Rumex 0.04, Malus 0.06 -> they belong in openings.

## Tropical rain forest in the game (v0.46.0)

- Weights: BCI 50 ha census tree counts (sads `bci`, 21,457 trees): Faramea (+Hirtella) 2403, Trichilia 1763, Alseis 983, Virola 806, Oenocarpus 788, Poulsenia 755, Quararibea 724, Gustavia 644, Inga 443, Socratea 346, Cecropia 289, Astrocaryum 201, Alchornea 157, Ceiba 39, Attalea 33, Anacardium 22. All 7 K=5 food genera are in (Astrocaryum, Cecropia, Inga, Anacardium, Attalea, Faramea, Alchornea).
- Heights: Wright et al. 2010 Ecology data supplement, BCI maximum HEIGHT (Faramea 15.7, Trichilia 29.3, Alseis 28.6, Poulsenia 36.2, Quararibea 33.5, Gustavia 20.6, Virola 30.5/37.3, Hirtella 22.7, Inga marginata 24.3, Cecropia insignis 30.6, Alchornea 19.2); palms and emergents from Wikipedia / Monaco Nature Encyclopedia / Useful Tropical Plants. Leaf sizes mostly GAME CHOICE.
- Shrubs (Psychotria, Piper) and floor cards (palm seedlings, Danaea-type fern): GAME CHOICE stand-ins; the census counts trees >= 10 cm dbh only.
- Known limits: the spot limit makes the forest far more open than BCI (~430 stems/ha >= 10 cm); palm crowns read small and erect at a distance.

## Temperate rain forest measured (NCCN 2005-2018, 2026-11-03)

Source: NPS NCCN Forest Vegetation Monitoring data package 2005-2018 (IRMA 2306277), TreeObservations (722323). Plots OLYM.1-* (Olympic NP west-side valleys and coast, 0-300 m: Queets, Bogachiel, Quinault, Coast; 6 x 1 ha) and LEWI.* (Cape Disappointment Sitka spruce, 6 x 1 ha). Last survey (2018), live trees. Tool: tools/nccn_trees.js.
- OLYM.1: 95 live stems/ha, 65.9 m2/ha. Basal area share: Sitka spruce 52.2, western hemlock 23.6, Douglas-fir 11.1, western redcedar 10.7, bigleaf maple 1.8, black cottonwood 0.5. Stems: hemlock 332, spruce 157, redcedar 44, Douglas-fir 22, maple 8, alder 4, cottonwood 2, cascara 2.
- LEWI: 50 stems/ha, 19.0 m2/ha: spruce 57.5 % BA (90 stems), hemlock 41.6 % (168), cascara 34 stems, alder 2, Pacific crabapple 2, English holly 3 (exotic, left out).
- West-side 600-900 m plots (OLYM.3-023/027/057): Douglas-fir 195, hemlock 293, Pacific silver fir 42 (7.7 % of stems), redcedar 5, western white pine 10.
- Live heights (all surveys): Sitka spruce p10 16.2 / median 50.4 / p90 74.5 / max 81.5 m (n 77); western hemlock 8.6 / 39 / 52.4 / 64.5 (n 111); western redcedar 26.4 / 42.7 / 53.2 (n 44); Douglas-fir 70.1 / 76.7 / 80.4 (n 22); cascara 3.5 / 8.2 / 11.3 (n 10); Pacific silver fir median 11, p90 24.3 (n 356, all parks).
- DBH median: spruce 105 cm, hemlock 46, redcedar 104, Douglas-fir 148, bigleaf maple 87, red alder 36, cascara 12.
- Trunk moss abundance (% of trunk): median 90 (n 367 trees with a value).
- Snags: 16 % of tree records; snag height median 4.3 m, p90 17.6.
- Understory (WA DNR, Olympic Experimental State Forest plant associations, PISI/OXOR, 8 plots; constancy only, cover not read): sword fern 100, deer fern 100, Oregon oxalis 100, feather moss 100, flat moss 100, red huckleberry 88, salmonberry 88, shield fern 88, small-flowered woodrush 88, Smith's fairybells 88, fool's huckleberry 38, salal 38.
- K=5 food set (GloBI): GRASS, Abies, Acer, Rubus, Vaccinium, Pseudotsuga, Arctostaphylos, LICHEN, MOSS, Picea.

Plan (weights = stems of OLYM.1 + LEWI): western hemlock 500, Sitka spruce 247, western redcedar 44, cascara 36, Douglas-fir 22, bigleaf maple 8, red alder 6; Pacific silver fir 70 (GAME CHOICE: the 7.7 % stem share of the west-side 600-900 m plots, for the Abies food). Shrubs: salmonberry, red huckleberry (constancy 88), vine maple (Acer food; NPS Hoh, GAME CHOICE weight). Floor cards: sword fern, deer fern, Oregon oxalis, woodrush (GRASS food), kinnikinnick (Arctostaphylos food, GAME CHOICE: it is on the Olympic flora list but not in PISI/OXOR); moss is the ground colour.

## Chaparral measured (NPS SAMO vegetation-map plots, 2026-11-03)

Source: Field data for the Vegetation Mapping Inventory Project of Santa Monica Mountains NRA, open-format data package (IRMA 2312924): tPlotEvents (726943), tPlotEventSpecies (726944, Real_Cover, stratum "All"), tSpecies, xVegAssociation_lu. Chaparral = plot events whose NVC association is a Shrubland led by Adenostoma, Ceanothus, Arctostaphylos, Quercus berberidifolia, Cercocarpus, Heteromeles, Rhus ovata or Prunus ilicifolia: 1062 plot events (Ceanothus spinosus 145, C. megacarpus 133, C. megacarpus-Malosma 91, Adenostoma 55, Q. berberidifolia 54...). Tool: tools/samo_chaparral.js.
- Mean cover (sum / plots) and constancy: chamise 6.2 / 55 %, bigpod ceanothus 5.5 / 38 %, greenbark ceanothus 4.1 / 28 %, laurel sumac 2.3 / 52 %, scrub oak 2.1 / 19 %, toyon 1.9 / 46 %, mountain mahogany 1.8 / 28 %, black sage 1.6 / 41 %, hairy ceanothus 1.3, hoaryleaf ceanothus 1.2, Adenostoma sparsifolium 0.8, sugar bush 0.7 / 33 %, California buckwheat 0.46, coast live oak 0.44 / 22 %, monkeyflower 0.41, hollyleaf cherry 0.4, Eastwood manzanita 0.38, chaparral yucca 0.14 / 24 %, California walnut 0.10 / 7 %.
- Grasses and forbs: Bromus (all) ~0.43, Melica imperfecta 0.30, Stipa ~0.17, Avena ~0.13, Brassica nigra + Hirschfeldia 0.12.
- Ground (where recorded): sand 14 %, small rocks 10 %, litter 10 %, large rocks 2.7 %. Heights: not in the data; Wikipedia ranges.
- K=5 food set (GloBI): Avena, GRASS, Quercus, Arctostaphylos, Brassica, Juglans: all in (wild oat, bromes/melic, scrub and live oak, manzanita, mustard, walnut).

## Hot desert measured (NPS Joshua Tree vegetation-map plots, 2026-11-03)

Source: Field data for the Vegetation Mapping Inventory Project of Joshua Tree NP, open-format data package (IRMA 2312919): tPlotEvents (726841), tPlotEventSpecies (726842, Real_Cover summed over strata), tSpecies (726846). Desert = plot events whose Alliance_Scientific is led by Larrea, Ambrosia, Encelia, Yucca brevifolia, Yucca schidigera, Cylindropuntia, Opuntia, Fouquieria, Parkinsonia, Olneya, Psorothamnus, Prosopis, Atriplex, Pleuraphis rigida, Hymenoclea, Ephedra, Coleogyne, Chilopsis, Krameria, Acacia, Geraea: 425 plot events (Larrea-Ambrosia 150, Yucca brevifolia 78, Larrea-Encelia 55, Yucca schidigera 42, Parkinsonia-Olneya 26, Acacia greggii 22...). Tool: tools/vmi_mix.js.
- Mean cover / constancy: creosote 1.37 / 46 %, blackbrush 0.48 / 11 %, big galleta 0.43 / 28 %, red brome 0.40 / 17 %, white bursage 0.39 / 46 %, cheesebush 0.30 / 35 %, brittlebush 0.30 / 33 %, desert lavender 0.28, catclaw 0.28 / 24 %, palo verde 0.26, Mojave yucca 0.26 / 24 %, desert willow 0.21, honey mesquite 0.20, Mormon tea 0.19 / 25 %, buckwheat 0.16, smoke tree 0.13, Joshua tree 0.12 / 19 %, desert needlegrass 0.10, silver cholla 0.07 / 32 %, beavertail 0.03 / 16 %, globemallow 0.03 / 14 %, hedgehog cactus 0.02 / 10 %. Cryptogamic crust 0.28 / 29 %.
- K=5 food set (GloBI, 18 genera): in = GRASS, Ambrosia, Encelia, Bromus, Opuntia, Echinocereus, Sphaeralcea, Palafoxia; low or absent in JOTR desert plots = Agave, Boerhavia, Brandegea (vine), Calochortus, Chylismia, Cirsium, Cryptantha, Fallugia, Artemisia, Arctostaphylos (later: annual forb cards).

## Grassland measured (NPS WICA, v0.50.0, 2026-11-03)
Source: Field data for the Vegetation Mapping Inventory Project of Wind Cave National Park - Open Format Data Package (NPS IMD 2022,
https://doi.org/10.57830/2314702; files WICA_Plots.csv 740677, WICA_Plots-Species.csv 740676; plots 1997-1998). Read in a browser tab on
irma.nps.gov (Real.Cover summed / plots). 31 plots with Physio.Class herbaceous; the wet ones (spikerush, bulrush, cordgrass) left out.
- Upland (20 plots: Stipa comata - Bouteloua gracilis - Carex filifolia 10, Schizachyrium - Bouteloua / Carex filifolia 5, Andropogon gerardii -
  Schizachyrium 1, + 4 more by name): little bluestem 11.6 (const 65 %), threadleaf sedge 5.75 (80 %), big bluestem 4.25, needle-and-thread 4.0,
  sideoats grama 2.6, western wheatgrass 2.3, slimflower scurfpea 2.15 (85 %), Japanese brome 2.1, blue grama 1.75, Kentucky bluegrass 1.75,
  leadplant 1.7, Louisiana sagewort 1.65. Ground: bare 8.3 %, litter 21 %, H cover 40.5 %, S2 9.8 %. Herb layer <0.5 m in 19 of 20.
- Swales and flats (18 plots: Pascopyrum smithii - Nassella viridula 4, Poa pratensis 4, + others matched by name): Kentucky bluegrass 9.6 (83 %),
  western wheatgrass 7.9 (72 %), ponderosa pine 7.0 (forest edge: not used), scurfpea 5.6, green needlegrass 5.5, leadplant 4.2, little bluestem 3.4,
  Louisiana sagewort 2.7. Ground: bare 4.7 %, litter 25 %, S2 10.3 %.
- Shrub stratum in all 31 herbaceous plots (sum of Real.Cover): prairie rose 26, leadplant 19, fringed sagewort 14, broom snakeweed 4.5,
  skunkbush 3, western snowberry 3, soapweed yucca 2.5, sand cherry 2.5, prairie sagewort 2.5.
- No trees: the upland plots' T layer is 0; ponderosa pine only where the prairie meets the Black Hills forest.
Sizes: Wikipedia (each species), minnesotawildflowers.info (prairie rose, western snowberry), USU Range Plants (skunkbush), kswildflower.org (western wheatgrass).

## Cold desert measured (NPS DINO, v0.51.0, 2026-11-03)
Source: Field data for the Vegetation Mapping Inventory Project of Dinosaur National Monument - Open Format Data Package (NPS IMD, IRMA 2314526;
DINO_tblVegetation.csv 735805, DINO_tblVegetationDetails.csv 735806, DINO_tblEnvironment.csv 735794; plots 2002-2004). Cover classes from the
package metadata (tlkpCoverAA): T 0-1 %, P >1-5 %, 1a >5-10 %, 1b 10-15 %, 02 15-25 % ... 09 85-95 %; each class read at its midpoint.
- Sagebrush steppe (190 plots, alliance Artemisia tridentata / nova / arbuscula): Wyoming big sagebrush 12.0 (const 57 %), mountain big sagebrush 5.8,
  cheatgrass 3.5 (50 %), basin big sagebrush 3.4, muttongrass 3.0 (57 %), needle-and-thread 2.7, black sagebrush 2.4, bluebunch wheatgrass 1.6,
  Sandberg bluegrass 1.2, bitterbrush 0.9, mountain snowberry 0.8, Junegrass 0.7, sulphur buckwheat 0.7, Utah serviceberry 0.6, Utah juniper 0.6 (25 %),
  broom snakeweed 0.5, arrowleaf balsamroot 0.5, shadscale 0.4, Indian ricegrass 0.4, rubber rabbitbrush 0.4, plains prickly pear 0.3.
  Ground: bare 28 %, litter 51 %, gravel 9 %, rock 4 %, cryptogam 3 %.
- Salt desert (39 plots, alliance Atriplex / Sarcobatus / Krascheninnikovia / Grayia): cheatgrass 9.6 (69 %), greasewood 7.7 (51 %), shadscale 2.0 (69 %),
  Wyoming big sagebrush 2.0, mat saltbush 1.0, needle-and-thread 1.0, winterfat 1.0, Indian ricegrass 0.9, galleta 0.8, alkali sacaton 0.8.
  Ground: bare 47 %, litter 34 %, cryptogam 5 %.
Stand-ins (GAME CHOICE): western snowberry model for mountain snowberry, beavertail model for plains prickly pear, Sandberg bluegrass for muttongrass,
shadscale for mat saltbush. Sizes: Wikipedia (each species), USU Range Plants (black sagebrush).

## Tundra measured (NPS ARCN, v0.52.0, 2026-11-03)
Source: Field data for the Vegetation Mapping Inventory Project of Gates of the Arctic National Park and Preserve - Open Format Data Package (NPS IMD,
IRMA 2314551; the Arctic Network ecological land survey: GAAR_tbl_ARCN_Final_Plot_Data.csv 736563, GAAR_tbl_VegCoverBySpecies.csv 736574 (cover in %),
GAAR_tbl_Veg_Structure.csv 736573; plots 2002-2005 in BELA, CAKR, GAAR, KOVA, NOAT). Plot classes by EcoVegStruct (REF_Ecotype_Veg_Structures).
- Moist shrub / tussock tundra (317 plots: Low Shrub 278 + Tussock Meadow 39; upland 172, lowland 87): dwarf birch 10.0 (const 51 %), diamondleaf willow
  8.6 (47 %), Hylocomium moss 6.5, Sphagnum 6.5, bog blueberry 5.8 (54 %), Labrador tea 4.3 (43 %), lingonberry 3.7, horsetail 2.7, tussock cottongrass
  2.5, Richardson's willow 2.3, Bigelow's sedge 2.2 (40 %), grayleaf willow 2.1, net-leaf willow 1.7, crowberry 1.6, cloudberry 1.2, feltleaf willow 1.1,
  Siberian alder 0.7. Structure: moss 43 %, low shrub 35 %, dwarf shrub 28 %, graminoid 16 %, tussock 8 %, lichen 7 %, bare 4 %.
- Dry dwarf-shrub heath (203 plots, Dwarf Shrub; alpine 148): mountain avens 12.2 + entire-leaf avens 5.6 (const 44 / 18 %), white heather 3.5 (43 %),
  bog blueberry 2.9, crowberry 2.1, net-leaf willow 1.8, lingonberry 1.6, lichens (Flavocetraria, Cetraria, Cladonia, Stereocaulon, Thamnolia) ~6,
  dwarf birch 0.9. Structure: dwarf shrub 46 %, lichen 19 %, moss 19 %, bare 18 %.
Sizes: Wikipedia (each species). Stand-ins (GAME CHOICE): Richardson's willow model for grayleaf willow, mountain avens for entire-leaf avens, reindeer
lichen for all fruticose lichens, green alder (A. viridis) = Siberian alder (A. viridis ssp. crispa).
