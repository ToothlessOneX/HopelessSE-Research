# Animal roster per biome: research values

Started 2026-11-05. One file for the 10 land biomes (Core/LandCover.cs order). Aim: three species where possible: a large
herbivore, a predator, a small prey animal, each the most abundant of its kind in that biome. Deciduous forest values are in
deciduous_animals.md.

Rules: "measured" = a study gives the number; "GAME CHOICE" = no number found, our pick. 1 ha = 0.01 km². 1 mi² = 2.59 km².

| # | Biome | Herbivore | Predator | Small prey | Status |
|---|---|---|---|---|---|
| 0 | Tundra | barren-ground caribou | arctic fox | brown lemming | caribou, fox v0.72.0; lemming v0.73.0 |
| 1 | Boreal | moose | grey wolf (in game) | snowshoe hare | hare v0.70.0, moose v0.71.0 |
| 2 | Deciduous | white-tailed deer (in game) | coyote (in game) | eastern cottontail (in game) | done |
| 3 | Temperate rain forest | Roosevelt elk | American black bear | Douglas squirrel | v0.74.0 |
| 4 | Tropical rain forest | collared peccary | ocelot | red-rumped agouti | v0.75.0 |
| 5 | Savanna | impala | spotted hyena | Cape hare | v0.76.0 |
| 6 | Desert | mule deer (derived from the elk) | kit fox (from the arctic fox) | black-tailed jackrabbit (from the snowshoe hare) | v0.77.0 |
| 7 | Grassland | pronghorn (from the impala) | coyote (in game) | black-tailed prairie dog (from the Douglas squirrel) | v0.77.0 |
| 8 | Shrubland | mule deer | gray fox (from the arctic fox) | California ground squirrel (from the Douglas squirrel) | v0.77.0 |
| 9 | Cold desert | pronghorn | coyote | black-tailed jackrabbit | v0.77.0 |

---

## 1. Boreal

### Snowshoe hare (Lepus americanus)

| Parameter | Value | Source |
|---|---|---|
| Mass | 1.43-1.55 kg | Animal Diversity Web: https://animaldiversity.org/accounts/Lepus_americanus |
| Total length | 413-518 mm | ADW |
| Hind foot | 117-147 mm | ADW |
| Ear (notch to tip) | 62-70 mm | ADW |
| Top speed | "up to 27 mile per hour" (12.1 m/s) | ADW |
| Density, cycle peak | 1.6-2.0 hares/ha in spring (highest autumn 3.1/ha), 1988-1990 | Kluane, Yukon, control grids: Krebs et al., Kluane book ch. 8: https://www.zoology.ubc.ca/~krebs/downloads/Kluane%20Book%20-%20Ch08%20-%20Hare%20Demography.pdf |
| Density, cycle low | 0.01-0.1 hares/ha, spring 1993 | same |
| Density (other) | low 1965: 42-74 per 100 acres; peak 1970: 2,830-5,660 per 100 acres | Keith & Windberg 1978, central Alberta, as given by FEIS: https://www.fs.usda.gov/database/feis/animals/mammal/leam/all.html (the peak looks wrong by the unit; not used) |
| Femur | none for L. americanus; L. europaeus 132.4 mm, Sylvilagus floridanus 81.8 mm | Cermak et al., Acta Palaeontol. Pol. 52:447, Table 3: https://app.pan.pl/archive/published/app52/app52-447.pdf |
| Gait | "employs the rabbit type of locomotion" | Averianov 1995, cited in the same paper |
| Flight initiation distance | NOT FOUND (a 2024 U. Montana thesis used FID, numbers not in the abstract: https://scholarworks.umt.edu/etd/12344) | |
| Reference photo | "Lepus americanus PGJ 03.jpg", Cephas, CC BY-SA 4.0: https://commons.wikimedia.org/wiki/File:Lepus_americanus_PGJ_03.jpg | |

GAME CHOICE in game: 25 hares/km² (mid-cycle); femur 95 mm (L. europaeus scaled by mass^(1/3)); response as the cottontail.

### Moose (Alces alces)

| Parameter | Value | Source |
|---|---|---|
| Density with wolves and bears | 0.04-0.4 moose/km² | Gasaway et al. 1992, as given by ADF&G intensive-management reference (1.51_00.pdf) |

| Mass, Alaska (largest) | bulls 540-680 kg (1,200-1,500 lb); cows 360-590 kg | FEIS Alces americanus: https://www.fs.usda.gov/database/feis/animals/mammal/alam/all.html |
| Density, whole range | <0.1 to >24 per mi² (0.04-9.3/km²); lowest on arctic tundra, highest in parks without hunting or predators | same |
| Group size | 3 or fewer most common (Jackson Hole: 58 % single, 26 % pairs, 16 % three or more) | same |
| Predators | large moose stand and kick; small moose flee (trot over obstacles, swim) | same |

| Mass, length (ADW) | cows 270-400 kg, 2.3-3.0 m; bulls 360-600 kg, 2.4-3.1 m; up to 2.3 m at the shoulder; ears 250 mm; tail 80-120 mm | ADW: https://animaldiversity.org/accounts/Alces_alces/ (read in the browser) |
| Speed | "Maximum speeds have been clocked at 56 km/hr and sustained speeds at 9.6 km/hr" | ADW |
| Social | "the least social species among cervids, remaining fairly solitary except during the mating season" | ADW |
| Flight after a person on skis | ran, trotted or galloped 293 +- 222 m; approached from 70-100 m | Baskin, Ball & Danell 2004, Alces 40:123: https://alcesjournal.org/index.php/alces/article/download/445/527/2369 |
| Disturbed cows (Norway) | moved 1364 m mean (117-7326) at calf checks, settled after about two hours; 2338 m when flushed in the hunting season | To run or stay: anti-hunter behaviour of female moose: https://openpolar.no/Record/fthsinnlandet:oai:brage.inn.no:11250%2F132247 |
| Flight initiation distance | NOT FOUND (Sweden skiing study, 12 cows: "varied among individuals", no numbers in the abstract) | https://openpolar.no/Record/fthsinnlandet:oai:brage.inn.no:11250%2F2602722 |
| Reference photo | "Cameron Pass Moose 2 (6171191228).jpg", KimonBerlin, CC BY-SA 2.0: https://commons.wikimedia.org/wiki/File:Cameron_Pass_Moose_2_(6171191228).jpg | |

GAME CHOICES in game (v0.71.0): an adult cow (no antlers), 335 kg; 0.13/km² (geometric middle of 0.04-0.4); walk at Froude 0.10; alert 100 m, flight 50 m.

## 0. Tundra

### Barren-ground caribou (Rangifer tarandus groenlandicus)

| Parameter | Value | Source |
|---|---|---|
| Density, precalving May 1983 | study-area mean about 0.35/km² (strata 0.064-1.02) | northeastern mainland NWT, Arctic journal article 65093 |
| Mass, length, height (ADW) | 55-318 kg; total length 150-230 cm; shoulder up to 120 cm; short tail; both sexes carry antlers (cows keep theirs until spring) | ADW: https://animaldiversity.org/accounts/Rangifer_tarandus/ (read in the browser) |
| Speed | "can reach speeds of 80 km/hr" | ADW |
| Reaction to people on foot (West Greenland) | flight threshold 145.6 m (groups) / 93.4 m (singles); run 129.9 m (groups) / 93.0 m (singles), 146.6 m at calving; n = 249 approaches | Aastrup 2000, Polar Research 19:83: https://polarresearch.net/index.php/polar/article/download/2188/5439 |
| Cow mass (Beverly herd, 1982-87) | mature pregnant cows 85.3-87.1 kg (95 % CI), non-pregnant 74.0-79.4 kg | Arctic journal 63486: https://journalhosting.ucalgary.ca/index.php/arctic/article/download/63486/47423/181822 |
| Group size | means only in a figure (Central Arctic herd, 1975: peaks mid-July and September) | Cameron et al. 1979, Can. Field-Nat. 93: https://www.adfg.alaska.gov/static/home/library/pdfs/wildlife/propubs/79_cameron_etal_caribou_distribution_group_composition_tap.pdf |
| Reference photo | "Caribou (48750748221).jpg", USFWS Alaska, public domain: https://commons.wikimedia.org/wiki/File:Caribou_(48750748221).jpg | |
| Social | gregarious; herds | ADW |

### Arctic fox (Vulpes lagopus)

| Parameter | Value | Source |
|---|---|---|
| Breeding (active) dens | mean 1.6 per 100 km² (range 0-6 by year), 2007-2016, rising with small-rodent abundance | Erkuta, low-Arctic Yamal, Russia: "Vole abundance and reindeer carcasses determine breeding activity of Arctic foxes in low Arctic Yamal, Russia", BMC Ecol. 2017, doi 10.1186/s12898-017-0142-z (PMC5602845, read in the browser) |
| All dens (4+ entrances) | 17 per 100 km² | same |
| Study area | 130 km² (2007) to 230 km² (2014) | same |
| Mass | average 5.2 kg (AnAge, via ADW) | ADW: https://animaldiversity.org/accounts/Vulpes_lagopus/ (read in the browser) |
| Head-body, tail, mass (HMW) | head-body 55-75 cm (males), 50-65 cm (females); tail 28-42.5 cm (m), 25.5-32 cm (f); weight 3.58-4.23 kg (m), 3.14-3.69 kg (f) (decimal points garbled in the Zenodo text; read as above) | Wilson & Mittermeier 2009, Handbook of the Mammals of the World 1, Canidae pp. 436-437: https://zenodo.org/record/6335049 |
| Diet | inland and in summer mostly lemmings; caches food | ADW |
| Dens | low mounds 1-4 m high, 4-8 entrances, tunnels about 30 m², used for centuries | ADW |
| Litter | usually 5-8, up to 25, by lemming supply | ADW |
| Reaction to people at dens (Fennoscandia) | many more vigilant already at 500 m; first hid at 300 m; hiding chance rose quickly at about 200 m; recommended approach distance >= 300 m | Arctic Fox Responses to Tourism Activity, J. Wildl. Manage., doi 10.1002/jwmg.21827: https://openpolar.no/Record/crwiley:10.1002%2Fjwmg.21827 |
| Reference photo | "Arcticfox (Alopex lagopus) at Svalbard.jpg", Billy Lindblom, CC BY 2.0: https://commons.wikimedia.org/wiki/File:Arcticfox_(Alopex_lagopus)_at_Svalbard.jpg | |

### Brown lemming (Lemmus trimucronatus)

| Parameter | Value | Source |
|---|---|---|
| Peak density | "usually 10-15 ind/ha" at peaks elsewhere in the Canadian Arctic or Greenland | Fauteux, Gauthier & Berteaux 2015, J. Anim. Ecol. 84:1412: https://uqar.ca/app/uploads/2024/05/2015_fauteux_et_al_jae.pdf |
| Cycle | peaks about every 3.8 years (2-6) at Barrow, Alaska | Holt 2025, Animals 15:3436, doi 10.3390/ani15233436 (abstract via https://www.owlresearchinstitute.org/single-post/ori-publishes-paper-historical-review-brown-lemming) |
| Adult sizes (museum specimens) | weight 50.5 g median (10-90 %: 35-68.7, n 65); total length 136 mm (122-155, n 76); tail 13 mm (10-19); hind foot with claw 19 mm (17-21); ear 10 mm (8-11, n 64) | iDigBio / Arctos specimen records, 3695 records, 82 adults (tools/browser/idigbio_measurements.js, 2026-11-05) |
| Reference photos | shape: "Norway lemming (Lemmus lemmus), Natural History Museum, London" (John Cummings, CC BY-SA 3.0); coat: "Lemmus trimucronatus 28785694.jpg" (oncidium_fan, CC BY-SA 4.0, Northeast Cape AK) | |
| Flight initiation distance | NOT FOUND | |

GAME CHOICES in game (v0.73.0): 50/km² (0.5/ha, low-to-middle of the cycle), moves at the H&T trot-gallop speed of 50.5 g.

## 3. Temperate rain forest (Pacific Northwest)

### Roosevelt elk (Cervus canadensis roosevelti)

| Parameter | Value | Source |
|---|---|---|
| Density, old-growth valleys | observed 8.0-11.6 elk/km²; with a provisional 74 % sightability, 10.8-16.0 elk/km² (helicopter census, 18 counts, 1985-86) | Houston, Moorhead & Olson, Roosevelt elk density in old-growth forests of Olympic National Park: https://pubs.usgs.gov/publication/70194135 |
| Mass | cows 261-283 kg (575-625 lb); bulls 320-500 kg | Robb 2001, The Ultimate Guide to Elk Hunting, as cited by Wikipedia (secondary): https://en.wikipedia.org/wiki/Roosevelt_elk |

### American black bear (Ursus americanus)

| Parameter | Value | Source |
|---|---|---|
| Density, Olympic Peninsula (GMU 615, 2022) | 31.2 bears/100 km² (95 % CI 17.4-44.0); over 1 year old 25.0/100 km² | WDFW 2023 statewide black bear density monitoring (hair snares, DNA, spatial capture-recapture): https://wdfw.wa.gov/sites/default/files/publications/02476/wdfw02476_0.pdf |
| Density, other western WA units | Willapa Hills 7.7, Toutle 7.6, Mt. Baker Hwy 28.3, Stillaguamish 16.4-25.7, Mashel 16.9 per 100 km² | same |

### Douglas squirrel (Tamiasciurus douglasii)

| Parameter | Value | Source |
|---|---|---|
| Density | 0.4/ha in late-seral (old) forest; 0.1/ha in thinned and legacy second growth (Fort Lewis, WA) | Carey 1995, Ecol. Appl. 5:646, and Carey et al. 1999, as given in Carey 2002 (Wildl. Soc. Bull. 30:547): https://webarchive.library.unt.edu/eot2008/20090514083859/http://www.fs.fed.us/pnw/pubs/journals/pnw_2002_carey002.pdf |


---

## Museum specimen medians (iDigBio / Arctos dynamicProperties, adults; tools/browser/idigbio_measurements.js, 2026-11-05)

n, median, 10th and 90th percentile. Weight g, lengths mm. Few records = weak (marked).

| Species | Weight | Total length | Tail | Hind foot | Ear |
|---|---|---|---|---|---|
| Leopardus pardalis (ocelot) | n 1: 8300 (weak) | n 5: 1070 (951-1150) | 320 (144-340) | 157 | 62 |
| Antilocapra americana (pronghorn) | n 4: 37000 (35000-40400) | n 13: 1420 (1320-1490) | 120 | 410 | 150 |
| Cynomys ludovicianus (black-tailed prairie dog) | n 11: 907 (473-1310) | n 23: 355 (305-395) | 75 | 59 | 12 |
| Lepus californicus (black-tailed jackrabbit) | n 42: 2380 (p90 3060) | n 55: 585 (488-645) | 83 | 132 | 127 |
| Odocoileus hemionus (mule deer) | n 11: 49000 (p90 65900) | n 5: 1575 (1480-1575) | 190 | 466 | 175 |
| Otospermophilus / Spermophilus beecheyi (California ground squirrel) | n 14: 570 (295-630); n 17: 512 | n 78: 422 (390-465) | 174 | 56 | 28 |
| Urocyon cinereoargenteus (gray fox) | n 30: 3450 (2000-5000) | n 44: 960 (860-1011) | 374 | 135 | 74 |
| Vulpes macrotis (kit fox) | n 2: 2000 (weak) | n 26: 775 (752-815) | 284 | 119 | 80 |
| Aepyceros melampus (impala) | n 13: 45810 (38330-48300) | none | | | |
| Crocuta crocuta (spotted hyena) | n 2: 38560 (weak) | n 2: 1303 (weak) | 225 | 235 | 110 |
| Lepus saxatilis (scrub hare) | n 1: 2320 (weak) | n 1: 540 (weak) | 100 | | |
| Pecari tajacu, Dasyprocta leporina / punctata | no adult measurements | | | | |

## 4. Tropical rain forest

### Collared peccary (Pecari tajacu)

| Parameter | Value | Source |
|---|---|---|
| Density | mean 1.24 ind/km² over 33 Peruvian Amazon localities (0-6.7); group mean 5 (1-15); fixed-width line transects | Folia Amazónica (IIAP), Population status of collared and white-lipped peccaries in the Peruvian Amazon: https://revistas.iiap.gob.pe/index.php/foliaamazonica/article/download/429/500 |
| Size | 14-31 kg; head-body 80-105 cm; shoulder 30-50 cm; tail 2-4.5 cm; groups 2-20 (up to 54) | Ultimate Ungulate, Pecari tajacu: https://ultimateungulate.com/Artiodactyla/Pecari_tajacu.html |

### Ocelot (Leopardus pardalis)

| Parameter | Value | Source |
|---|---|---|
| Density | 24.84 ± SE 6.27 per 100 km², Amanã Reserve, central Amazonia (camera traps, spatial capture-recapture, 3 dry seasons) | PubMed 27191598: https://pubmed.ncbi.nlm.nih.gov/27191598/ |

### Red-rumped agouti (Dasyprocta leporina)

| Parameter | Value | Source |
|---|---|---|
| Density | 7-44/km² between sites, 19-28/km² island-wide (Trinidad; DISTANCE transects) | Mammalia 2020-0093: https://www.degruyterbrill.com/document/doi/10.1515/mammalia-2020-0093/html |

## 5. Savanna

| Species | Parameter | Value | Source |
|---|---|---|---|
| Impala | Density | Kruger NP 2012: 158,220-228,012 (distance sampling) over 19,485 km² -> 8.1-11.7/km² | SANBI Red List, common impala: https://speciesstatus.sanbi.org/assessment/last-assessment/1933/ |
| Impala | Flight | more flight-prone where hunted (no metre values reached) | Tarakini et al. 2014, S. Afr. J. Wildl. Res. 44:76 (FAO AGRIS record) |
| Spotted hyena | Density | Phinda 8.8/100 km² (2014, capture-recapture); Mkhuze 6.7; Kruger 0.02-0.2/km²; Kgalagadi 0.9/100 km² | SANBI Red List, Crocuta crocuta: https://speciesstatus.sanbi.org/taxa/detail/01999 |
| Cape hare | Density | Benfontein Game Farm 16.5/km²; South Africa 4.7-24.8/km² | SANBI Red List, Lepus: https://speciesstatus.sanbi.org/assessment/last-assessment/2332/ |
| Cape hare | Mass | 1.5-2.5 kg; about 2.5 kg | krugerpark.co.za (africa_cape_hare); namibian.org (cape-hare) |

## 6-9. Desert, grassland, shrubland, cold desert

Several species here are DERIVED from a measured spec of the same body plan (tools/animals/derive.py): scaled by mass^(1/3) from museum
specimen medians, with the differing parts (ears, horns, tail, coat) changed and recorded in each spec.

| Species | Parameter | Value | Source |
|---|---|---|---|
| Mule deer | Density, desert | Belmont Mountains, AZ 0.5/km² (Albert & Krausman 1993); Imperial Co., CA 0.05-0.13/km² (mark-recapture 1999-2004); Buenos Aires NWR 0.9-2.5 | California Fish and Game 92(2):55-66 (2006): https://nrm.dfg.ca.gov/FileHandler.ashx?DocumentID=45794 |
| Mule deer | Density, shrubland | Santa Catalina Island 6.3-16.9/km² (chaparral and coastal sage) | https://escholarship.org/uc/item/847923z8 |
| Kit fox | Density | Upper Chuckwalla Valley 0.18 ± 0.05/km² (2012-14); other sites 0.14-1.57 | https://core.ac.uk/download/79651451.pdf |
| Black-tailed jackrabbit | Density | Utah 100/km² | California Wildlife Habitat Relationships: https://nrm.dfg.ca.gov/FileHandler.ashx?DocumentID=2375 |
| Black-tailed jackrabbit | Speed, ears, mass | 30-35 mph zigzag; ears 10-13 cm; 1.3-3.1 kg | ADW Lepus californicus |
| Coyote | Density, Great Basin | Dugway Proving Ground 0.065-0.079/km² (fecal DNA SCR, 2013-14); elsewhere 0.2-2.3 (Knowlton et al. 1999) | https://core.ac.uk/download/188141922.pdf |
| Pronghorn | Density | Wyoming Basins 0.04/ha = 4/km² (95 % CI 3-5) | Leu et al. 2011, USGS WBEA ch. 8 (sagemap) |
| Pronghorn, mule deer | Flight | 70 % probability of flushing within 100 m of trails (Antelope Island, Utah) | czaw.org summary of Taylor & Knight 2003 |
| Mule deer | Alert/flight | distances plateau 250 m / 750 m from the townsite (no metre means) | Price, Strombom & Blumstein 2014, Curr. Zool. 60 |
| Prairie dog | Density | 1.03-6.45/ha inside colonies (Sonora) | USFS treesearch 44482 |
| Gray fox | Density | Pelee Island 1.4/km² ("within the range of measured densities from U.S. populations") | COSEWIC grey fox report, chapter 9 |
| California ground squirrel | Density | 32 adults/ha (Concord NWS) | CalEcotox, Loredo-Prendeville et al. 1994 |
