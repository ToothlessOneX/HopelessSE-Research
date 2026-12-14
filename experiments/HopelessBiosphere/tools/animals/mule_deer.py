"""Mule deer (Odocoileus hemionus), a doe, for tools/animal_body.py (2026-11-05). DERIVED from tools/animals/roosevelt_elk.py (both
cervids, the same body plan; tools/animals/derive.py).
SIZES: museum specimens (iDigBio / Arctos adults): weight 49 kg (n 11), total length 1575 mm (1480-1575, n 5), tail 190 mm, ear 175 mm
(126-185, n 11), hind foot 466 mm. The elk cow spec (2.35 m, 270 kg) scaled by (49/270)^(1/3) = 0.566 gives 1.33 m nose to rump and
0.80 m at the withers (the specimens: 1.575 m total less the 0.19 m tail = 1.39 m).
CHANGES from the elk: the mule deer's big ears (175 mm against the scaled elk's 106 mm -> 1.65 times, grown from the base, wider); a
longer tail (190 mm) with a black tip; the white rump of the elk kept; no dark mane. COAT sampled in the browser on "a mule deer doe"
(Commons search 'Odocoileus hemionus female profile', first result: Hustvedt, CC BY-SA 3.0; 1280 x 819 px, on snow): the animal's pixels
(darker than the snow) p50 110/86/56, p80 132/117/87 -> side 120/96/66, back 132/117/87 (GAME CHOICE between them); head, neck and legs
GAME CHOICE near them; white rump and throat, black tail tip (photo).
GAITS: the elk's (walk at Froude 0.10; the Heglund & Taylor preferred gallop of 49 kg); refitted.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import derive
EK = 1.65
derive.run(globals(), "roosevelt_elk.py", (49.0 / 270.0) ** (1 / 3), "MuleDeer", 49.0, [
    ('SOLIDS += [E((0.06 * x, Y(180), zz(641)), (0.02, 0.075, 0.04), "ear" + s, 0.015, rot_z(math.radians(-25 * x))),',
     'SOLIDS += [E((0.065 * x, Y(204) + (Y(180) - Y(204)) * %r, zz(641)), (0.03, 0.075 * %r, 0.065), "ear" + s, 0.015, rot_z(math.radians(-18 * x))),   # preview: at 32 deg the ears hardly showed from the side' % (EK, EK)),
    ('E(P3(0, 214, 262), (0.04, 0.06, 0.035), "tail", 0.02),', 'E(P3(0, 210, 300), (0.035, 0.11, 0.03), "tail", 0.02),   # tail 190 mm'),
    ('''SIDE, BACK, NECK, HEAD, LEG, RUMP, HOOF, NOSE, EYE = (C(186, 166, 128), C(196, 178, 140), C(119, 85, 58), C(92, 55, 36), C(75, 45, 32),
    C(222, 205, 170), C(30, 25, 22), C(25, 20, 18), C(8, 8, 8))''',
     '''SIDE, BACK, NECK, HEAD, LEG, RUMP, HOOF, NOSE, EYE = (C(120, 96, 66), C(132, 117, 87), C(125, 104, 78), C(128, 108, 84), C(138, 114, 86),
    C(228, 224, 214), C(30, 25, 22), C(25, 20, 18), C(8, 8, 8))'''),
    ("    c = np.where((y < Y(528))[:, None], R(HOOF), c)",
     "    c = np.where((y < Y(528))[:, None], R(HOOF), c)\n    c = np.where(((z > zz(200)) & (y < Y(330)) & (y > Y(400)))[:, None], R(NOSE), c)   # the black tail tip"),
], fit={"walk": (0.001, 0.544, -0.162, -0.010, 2.2), "run": (0.008, 0.497, -0.113, -0.100, 1.7)})   # fitted by tools/animal_tune.py 2026-11-05: walk 0.0 mm, gallop 28.6 mm (body drop held to 3 cm walking, 10 cm galloping). Volume check: 96.7 L -> 39-49 kg.
SOURCES = ["iDigBio / Arctos specimen measurements (Odocoileus hemionus)", "Wikimedia Commons: mule deer doe (Hustvedt, CC BY-SA 3.0)",
           "tools/animals/roosevelt_elk.py (shape, gait)", "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
