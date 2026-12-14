# Benthos inventory 2 (HopelessSeabed) - fills gaps of inventory 1

Count/m2 = group biomass (g/m2 wet) / mass of one animal. Full sources in `benthos_inventory2.json`. Text marked UNVERIFIED is not from a fetched source.

| Template | Group | Species | Mass g | How | Model /m2 | Field /m2 |
|---|---|---|---|---|---|---|
| kelp | Other urchins | Diadema mexicanum | 47.4 | congener proxy | 0.0981 | 0.47 |
| kelp | Spiny lobsters | Panulirus gracilis | 327 | law at sourced size (measured monthly means 317-428 g) | 0.00917 | - |
| kelp | Slipper lobster | Scyllarides astori | 560 | congener proxy | 0.00714 | - |
| kelp | Hexaplex gastropod | Hexaplex princeps | 192.3 | congener proxy | 0.01872 | - |
| kelp | Anemones | Aiptasia sp. | - | NOT SOURCED | - | - |
| kelp | Chitons | Chiton goodalli | 27.4 | law at sourced size | 0.10401 | - |
| kelp | Other sea cucumbers | not named by Okey 2004; candidate Holothuria kefersteinii | - | NOT SOURCED | - | - |
| kelp | Filter + suspension feeders | Megabalanus peninsularis | - | NOT SOURCED | - | - |
| seagrass | Bivalves | Pinna nobilis | 1321 | law at sourced size | 0.00212 | 0.014 |
| seagrass | Sea stars | Marthasterias glacialis | 35.1 | LOW CONFIDENCE law | 0.01994 | - |
| seagrass | Gorgonians | Paramuricea clavata | - | NOT SOURCED | - | - |
| seagrass | Suspensivores | Halocynthia papillosa, Microcosmus sabatieri | - | NOT SOURCED | - | 7 |
| seagrass | Decapods | Palinurus elephas | 363 | law at sourced size | 0.03691 | - |
| seagrass | Crabs | Maja crispata | - | NOT SOURCED | - | - |
| seagrass | Gastropods | not resolved; Hexaplex trunculus law available | - | NOT SOURCED | - | - |
| polar | Other macrobenthos | Gorgonocephalus arcticus | 213.7 | measured mean | 0.06177 | - |
| polar | Epifaunal filter feeders | Heliometra glacialis | 13.4 | measured mean | 1.49254 | - |
| polar | Epifaunal filter feeders | Umbellula encrinus | 40.3 | measured mean | 0.49628 | - |
| polar | Epifaunal filter feeders | Geodia barretti | - | NOT SOURCED | - | - |
| open_cold | Sessile epifauna | Alcyonium digitatum | - | NOT SOURCED | - | - |
| open_cold | Sessile epifauna | Flustra foliacea | 13 | single worked-example colony, NOT a mean | 8.07692 | - |
| open_cold | Sessile epifauna | Metridium senile | - | NOT SOURCED | - | - |
| reef | Benthic invertebrates | Holothuria atra | 38.6 | measured mean | 1.10104 | - |
| deep | Benthic invertebrates crustacea | - | - | NOT SOURCED | - | - |
| deep | Benthic invertebrates other | - | - | NOT SOURCED | - | - |

## Notes

- Field checks: Diadema model 0.098/m2 vs ETP field 0.47 (4.8x low). Pinna model 0.0021 vs Port-Cros 0.014-0.08 (7-38x low).
- Polar filter-feeder rows (Heliometra, Umbellula, Geodia) share one group; split is GAME CHOICE. Model /m2 shown assumes the whole group is that one species.
- Hexaplex mass range 65-192 g by proxy; Holothuria atra 38.6 g vs ~283 g by source.
- Conversion ratios (Ricciardi & Bourget 1998, % of wet): Porifera DW 16.2 / AFDW 10.5; Actiniaria AFDW 13.3; Ascidiacea DW 6.2; Asteroidea DW 28.6 / AFDW 9.7; Ophiuroidea AFDW 6.5; Holothuroidea AFDW 8.2; Bivalvia AFDW 5.5; Cirripedia AFDW 3.9; Decapoda DW 25.4. No value for Gorgonacea/Alcyonacea/Hydrozoa. Flustra damp:dry 6.2 (Stebbing 1971).
- Still missing: Aiptasia, Megabalanus, black coral, other Galapagos cucumbers, Paramuricea wet, ascidians/sponges wet, Maja crispata, Posidonia gastropods, Alcyonium/Metridium wet, Geodia typical mass, deep groups.
- Blocked / not reached: int-res.com PDFs (AB 24:151 Alvarado 2016; MEPS 163:245 - read via vliz copy instead), doi 10.12754/data-2021-0002-01 (Gogina 2022 WW/DW data), bco-dmo 649708 data table, PMC4834350 (reCAPTCHA), scholarspace.manoa.hawaii.edu (Cloudflare), media.suub.uni-bremen.de (Anubis), repositorio.uac.pt (Anubis), ir.lib.uth.gr/11615/25674 (robots), two Cambridge URLs too long for proxy.
- Photos: Commons pages found by search; file licences not opened. Several are genus-level or congener (marked in JSON notes).
