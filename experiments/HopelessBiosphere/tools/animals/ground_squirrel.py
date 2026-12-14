"""California ground squirrel (Otospermophilus beecheyi), for tools/animal_body.py (2026-11-05). DERIVED from
tools/animals/douglas_squirrel.py (both sciurids; tools/animals/derive.py).
SIZES: museum specimens (iDigBio / Arctos adults): weight 512-570 g (n 14-17), total length 422 mm (390-465, n 78), tail 174 mm, hind foot
56 mm, ear 28 mm -> head and body 248 mm. The Douglas squirrel spec (182 mm, 210 g) scaled by (540/210)^(1/3) = 1.37 -> 249 mm.
CHANGES from the Douglas squirrel: a less bushy tail (radii 0.65 times; the length kept: 174 mm against the scaled squirrel's ~180 mm);
ears without tufts; no orange underparts; mottled coat. COAT sampled in the browser on "Otospermophilus beecheyi Stanford April 2011
002.jpg" (Wikimedia Commons, King of Hearts, CC BY-SA 3.0; 960 x 640 px; median boxes): back 161/138/131, side 158/136/129, head
149/134/141; pale flecks and a paler belly: GAME CHOICE.
GAITS: the squirrel's (moving at the Heglund & Taylor trot-gallop speed of 540 g, GAME CHOICE; the H&T gallop); refitted.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import derive
derive.run(globals(), "douglas_squirrel.py", (540 / 210) ** (1 / 3), "GroundSquirrel", 0.54, [
    ('Cap(P3(0, 800, 555), P3(0, 905, 450), 0.010, 0.020, "tail", 0.006),', 'Cap(P3(0, 800, 555), P3(0, 905, 450), 0.0065, 0.013, "tail", 0.005),'),
    ('Cap(P3(0, 905, 450), P3(0, 995, 350), 0.020, 0.027, "tail", 0.006),', 'Cap(P3(0, 905, 450), P3(0, 995, 350), 0.013, 0.0175, "tail", 0.005),'),
    ('Cap(P3(0, 995, 350), P3(0, 1095, 430), 0.027, 0.024, "tail", 0.006),', 'Cap(P3(0, 995, 350), P3(0, 1095, 430), 0.0175, 0.0155, "tail", 0.005),'),
    ('SOLIDS += [E((0.012 * x, Y(225), zz(368)), (0.003, 0.012, 0.007), "ear" + s, 0.003),', 'SOLIDS += [E((0.012 * x, Y(240), zz(370)), (0.003, 0.009, 0.007), "ear" + s, 0.003),'),
    ('''BACK, HEAD, BELLY, LEG, TAIL, TIP, STRIPE, RING, NOSE, EYE = (C(158, 151, 154), C(183, 162, 139), C(245, 202, 142), C(211, 159, 113),
    C(156, 130, 106), C(91, 84, 85), C(70, 64, 62), C(225, 215, 200), C(60, 45, 40), C(8, 8, 8))''',
     '''BACK, HEAD, BELLY, LEG, TAIL, TIP, STRIPE, RING, NOSE, EYE = (C(161, 138, 131), C(149, 134, 141), C(195, 185, 170), C(158, 136, 129),
    C(150, 130, 118), C(120, 105, 95), C(158, 136, 129), C(215, 208, 195), C(60, 45, 40), C(8, 8, 8))'''),
    ("c = np.where((noise(P, 0.0018) < 0.3)[:, None], mix(c, R(TIP), full(0.3)), c)                      # grizzled",
     "c = np.where((noise(P, 0.0018) < 0.3)[:, None], mix(c, R(TIP), full(0.3)), c)                      # grizzled\n    c = np.where((noise(P + 0.5, 0.003) < 0.18)[:, None], mix(c, R(RING), full(0.6)), c)                 # pale flecks (photo)"),
], fit={"walk": (0.0, 0.004, -0.076, -0.006, 1.1), "run": (0.0, 0.015, -0.076, -0.020, 0.1)})   # fitted by tools/animal_tune.py 2026-11-05: moving 2.6 mm, gallop 25.4 mm. Volume check: 1.5 L -> about 0.44 kg at the squirrel's density.
SOURCES = ["iDigBio / Arctos specimen measurements (Otospermophilus beecheyi)", "Wikimedia Commons: Otospermophilus beecheyi Stanford April 2011 002.jpg (King of Hearts, CC BY-SA 3.0)",
           "tools/animals/douglas_squirrel.py (shape, gait)", "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
