# Gaian: every image made while building it

Made 2026-10-17. Times are when each image was made (container clock).

Not included: the twelve finished 8192 maps (about 250 MB). They are already in your Mods\Gaian folder and are rebuilt by JOIN-GAIAN-MAPS.bat.

## 01 first whole-planet pass (256-1024)

- `01-tect_plate.png` (12:15): Tectonic plates (each colour one plate; yellow continental, blue oceanic)
- `02-tect_prov.png` (12:15): Tectonic provinces: shelves, ridges, belts, trenches, hotspots
- `03-tect_E.png` (12:15): Ground height straight out of the plate model
- `04-clim_T.png` (12:17): First climate: temperature
- `05-clim_P.png` (12:18): First climate: rainfall
- `06-lem_K1e-05.png` (12:20): Landscape model, erodibility K = 1e-5
- `07-lem_K8e-06.png` (12:20): Landscape model, K = 8e-6
- `08-lem_K4e-06.png` (12:20): Landscape model, K = 4e-6
- `09-lem_K2e-06.png` (12:20): Landscape model, K = 2e-6
- `10-lem.png` (12:21): Landscape model, the pick from that sweep
- `11-t512_small.png` (12:25): 512 terrain, whole planet
- `12-t512_crop.png` (12:25): 512 terrain, close crop of one coast
- `13-terrain512.png` (12:32): Terrain at 512 per face
- `14-terrain1024.png` (12:34): Terrain at 1024 per face

## 02 fine-detail tests

- `01-shade_before.png` (12:51): Hillshade of a test tile before the detail pass
- `02-shade_after.png` (12:51): The same tile after it
- `03-tile_base.png` (12:52): Detail test tile: starting ground
- `04-tile_a.png` (12:52): Detail test tile: version A
- `05-tile_b.png` (12:53): Detail test tile: version B

## 03 tectonics at 8192 and the seam fix

- `01-tect8192_preview.png` (12:56): 8192 tectonic ground, whole-planet preview
- `02-tile2_a.png` (13:16): Test tile pair, first try (left before, right after erosion)
- `03-tile2_a_s.png` (13:16): The same, small
- `04-tz_front_q.png` (13:17): Front face ground from tectonics: the straight one-texel creases at plate boundaries show here
- `05-prov_front_q.png` (13:17): Front face provinces for the same area
- `06-spikes.png` (13:24): Close-up of the seam spikes (red line = plate boundary)
- `07-tile2_b.png` (14:49): Test tile pair, second try
- `08-tile2_b_s.png` (14:49): The same, small
- `09-tile2_m2e-6.png` (14:52): Coast tile, erosion K = 2e-6
- `10-tile2_m6e-7.png` (14:52): Coast tile, K = 6e-7
- `11-tile2_m2e-6_s.png` (14:52): The same, small
- `12-tile2_m6e-7_s.png` (14:52): The same, small
- `13-tile2_c1.2e-6.png` (14:53): Hotspot volcano tile, K = 1.2e-6
- `14-tile2_c6e-7.png` (14:54): Hotspot volcano tile, K = 6e-7
- `15-tile2_c1.2e-6_s.png` (14:54): The same, small
- `16-tile2_c6e-7_s.png` (14:54): The same, small
- `17-tzface0.png` (14:55): Face 0 ground after the continuous-boundary rewrite
- `18-tzface2.png` (14:55): Face 2 ground after the rewrite
- `19-tect_v1v2.png` (14:56): Tectonics v1 (left) against v2 (right) at the same spot

## 04 climate at 8192

- `01-climP.png` (16:32): Rainfall after fitting to the one-third-desert figure (blue wet, red dry)

## 05 landscape model tuning at 8192

- `01-lem_r0_front.png` (17:19): Front face after landscape round 0
- `02-tile2_u1_8e-7.png` (17:20): Uplift share 1.0, K 8e-7: every range driven to the threshold slope
- `03-tile2_u0.25_8e-7.png` (17:20): Uplift share 0.25, K 8e-7
- `04-tile2_u0.25_2e-6.png` (17:20): Uplift share 0.25, K 2e-6
- `05-tile2_u0.1_2e-6.png` (17:21): Uplift share 0.1, K 2e-6
- `06-tile2_v0.25_3e-7_0.0036.png` (17:21): Uplift 0.25, K 3e-7, hillslope creep 0.0036
- `07-tile2_v0.25_3e-7_0.02.png` (17:22): Uplift 0.25, K 3e-7, creep 0.02
- `08-tile2_v0.25_8e-7_0.02.png` (17:22): Uplift 0.25, K 8e-7, creep 0.02
- `09-v_s.png` (17:22): Creep comparison, small
- `10-tile2_w.png` (17:23): Test run W (settings not recorded in the file name)
- `11-w_s.png` (17:23): The same, small
- `12-tile2_x5e4_8e-7.png` (17:23): Time step 5e4 yr, K 8e-7
- `13-tile2_x5e4_2e-6.png` (17:23): Time step 5e4 yr, K 2e-6
- `14-tile2_x1e5_1.5e-6.png` (17:24): Time step 1e5 yr, K 1.5e-6 (the values used)
- `15-x_s.png` (17:24): Time-step comparison, small
- `16-tile2_j0.6.png` (17:24): River-path jitter 0.6
- `17-tile2_j1.0.png` (17:25): River-path jitter 1.0 (used): no grid-straight rivers
- `18-j_s.png` (17:25): Jitter comparison, small
- `19-tile2_jc.png` (17:25): Final settings on the hotspot tile
- `20-jc_s.png` (17:25): The same, small

## 06 finished planet

- `01-final_0.png` (20:32): Finished terrain, close view 1
- `02-final_1.png` (20:32): Finished terrain, close view 2 (coast)
- `03-front_biomes.png` (21:39): Front face coloured by biome
- `04-thumb.png` (22:10): The mod thumbnail (Gaian from space)
