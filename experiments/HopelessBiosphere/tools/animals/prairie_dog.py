"""Black-tailed prairie dog (Cynomys ludovicianus), for tools/animal_body.py (2026-11-05). DERIVED from tools/animals/douglas_squirrel.py
(both ground-dwelling sciurids; tools/animals/derive.py).
SIZES: museum specimens (iDigBio / Arctos adults): weight 907 g (473-1310, n 11), total length 355 mm (305-395, n 23), tail 75 mm (67-84),
hind foot 59 mm, ear 12 mm -> head and body 280 mm. The Douglas squirrel spec (182 mm, 210 g) scaled by (907/210)^(1/3) = 1.63 -> 297 mm.
CHANGES from the squirrel: the short tail (75 mm, black-tipped: the species' name) in place of the bushy one; tiny ears (12 mm); no side
stripe; a stockier body (half-width 0.030 -> 0.041 m before scaling: GAME CHOICE, the volume check gave 0.5-0.6 kg). COAT sampled in the browser on "Cynomys ludovicianus standing with catching food.jpg" (Wikimedia Commons, Kyu3, CC BY-SA 4.0;
1280 x 1707 px, a zoo animal standing up; colours only, median boxes): back 142/139/133, body 126/122/110, belly 126/130/125, head
106/108/105 (cool indoor light: GAME CHOICE warmed toward buff, 160/138/108 back, 175/155/125 belly), tail tip 95/85/59 -> black tip.
GAITS: the squirrel's (the Heglund & Taylor trot-gallop speed of 907 g for moving, GAME CHOICE as the squirrel; the H&T gallop); refitted.
Idle: sitting, nose down. They spawn in colonies: see Game/Crowd.cs (group size).
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import derive
derive.run(globals(), "douglas_squirrel.py", (907 / 210) ** (1 / 3), "PrairieDog", 0.907, [
    ('    Cap(P3(0, 800, 555), P3(0, 905, 450), 0.010, 0.020, "tail", 0.006),  # bushy tail: up from the rump ...',
     '    Cap(P3(0, 795, 545), P3(0, 870, 530), 0.010, 0.010, "tail", 0.005),  # short tail (75 mm)'),
    ('    Cap(P3(0, 905, 450), P3(0, 995, 350), 0.020, 0.027, "tail", 0.006),\n', ''),
    ('    Cap(P3(0, 995, 350), P3(0, 1095, 430), 0.027, 0.024, "tail", 0.006), # ... over and down\n', ''),
    ('E(P3(0, 600, 455), (0.030, 0.038, 0.055), "spine", 0.012),', 'E(P3(0, 600, 460), (0.041, 0.042, 0.055), "spine", 0.012),   # stocky (volume check: 2.2 L was too light)'),
    ('E(P3(0, 730, 515), (0.029, 0.036, 0.024), "pelvis", 0.012),', 'E(P3(0, 730, 515), (0.038, 0.038, 0.026), "pelvis", 0.012),'),
    ('SOLIDS += [E((0.012 * x, Y(225), zz(368)), (0.003, 0.012, 0.007), "ear" + s, 0.003),', 'SOLIDS += [E((0.013 * x, Y(258), zz(372)), (0.003, 0.005, 0.005), "ear" + s, 0.003),'),
    ('''BACK, HEAD, BELLY, LEG, TAIL, TIP, STRIPE, RING, NOSE, EYE = (C(158, 151, 154), C(183, 162, 139), C(245, 202, 142), C(211, 159, 113),
    C(156, 130, 106), C(91, 84, 85), C(70, 64, 62), C(225, 215, 200), C(60, 45, 40), C(8, 8, 8))''',
     '''BACK, HEAD, BELLY, LEG, TAIL, TIP, STRIPE, RING, NOSE, EYE = (C(160, 138, 108), C(150, 130, 104), C(175, 155, 125), C(165, 140, 108),
    C(160, 138, 108), C(35, 30, 25), C(160, 138, 108), C(200, 190, 170), C(60, 45, 40), C(8, 8, 8))'''),
    ('tail = z > zz(810); c = np.where(tail[:, None], mix(R(TAIL), R(TIP), np.clip((z - zz(1000)) / 0.03, 0, 1)), c)',
     'tail = z > zz(810); c = np.where(tail[:, None], mix(R(TAIL), R(TIP), np.clip((z - zz(845)) / 0.008, 0, 1)), c)   # black tail tip'),
], fit={"walk": (0.0, -0.003, -0.091, -0.006, 2.7), "run": (0.0, 0.023, -0.090, -0.020, 0.2)})   # fitted by tools/animal_tune.py 2026-11-05: moving 4.5 mm, gallop 32.5 mm (short legs). Volume check: 2.8 L -> about 0.8 kg at the squirrel's density.
SOURCES = ["iDigBio / Arctos specimen measurements (Cynomys ludovicianus)", "Wikimedia Commons: Cynomys ludovicianus standing with catching food.jpg (Kyu3, CC BY-SA 4.0)",
           "tools/animals/douglas_squirrel.py (shape, gait)", "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
