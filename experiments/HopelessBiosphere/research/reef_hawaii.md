# Hawaii reef bottom life (HopelessSeabed v0.28-0.29), the reef food web's site: Kaloko-Honokohau, Kona

## Urchins (density mode, Data/benthos.csv)
| Species | n/m2 | Source |
|---|---|---|
| Heterocentrotus mamillatus | 0.317 | Marrack et al. 2014, PCSU TR 190, Table 6 (Kaloko-10m, Kaloko-Shallow, fall 2006 + summer 2007, n/17.5 m2: 4.1, 7.0, 5.2, 5.9) |
| Tripneustes gratilla | 0.344 | same (5.5, 7.8, 3.5, 7.3) |
| Echinothrix sp. | 0.154 | same (3.7, 2.8, 3.4, 0.9); E. diadema is the common one in West Hawaii (DAR 2008 Puako/Pauoa: 5.71-7.44 vs E. calamaris 0.38-0.48 per 100 m2) |
| Echinometra mathaei | (mass mode, 5.6) | same survey: 77.7-144 per 17.5 m2 = 4.4-8.2 |
Sizes: Lewis et al. 2018 PLOS ONE (Maui: T. gratilla test 7.0 cm, H. mammillatus 154.3 g); Ebert 1988 Pac. Sci. 42 (Honaunau Bay spines);
Clark 1971 via Wikipedia (H. mamillatus test > 8 cm, spines to 10 cm).

## Stony corals (density mode, group "Corals")
NOAA PIFSC NCRMP adult colonies >= 5 cm (NCEI 0298217), West Hawaii (lon < -155.85, lat 19.3-20.3), 2013/2016/2019/2024, 53 site visits,
564.45 m2. Raw rows: coral_westhawaii_ncrmp.json. All corals 9.69 colonies/m2.
| Taxon | 5-20 cm | 20-60 cm | 60+ cm | form |
|---|---|---|---|---|
| Porites lobata | 3.092 | 1.626 | 0.167 | 2056/2757 mounding |
| Porites compressa | 0.937 | 0.539 | 0.087 | 734/882 branching |
| Montipora capitata | 0.714 | 0.094 | 0.002 | 368/457 encrusting-mounding |
| Pocillopora meandrina (+ complex) | 0.306 | 0.163 | 0 | branching |
| Pavona varians (not modelled yet) | 0.268 | 0.071 | 0.009 | encrusting |
| Porites sp. (unidentified, not modelled) | 1.139 total | | | |
Pocillopora height/length 0.55: Marrack 2014 Table 10. Branch size: Smith 2019 NMFS status review.

## Note on the older coral patches
The HS_CoralCrest/Slope/Deep environment items (tools/make_coralcanopy.py) are Acropora tables and elkhorn. West Hawaii data above has no
Acropora in the top 10 taxa. Not changed: owner decision.
