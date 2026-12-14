"""Kit fox (Vulpes macrotis), for tools/animal_body.py (2026-11-05). DERIVED from tools/animals/arctic_fox.py (tools/animals/derive.py).
SIZES: museum specimens (iDigBio / Arctos adults): total length 775 mm (752-815, n 26), tail 284 mm (n 28), ear 80 mm (n 30), hind foot
119 mm; weight 2.0 kg (n 2: weak) -> head and body 491 mm. The arctic fox spec (head-body 0.60 m, 3.65 kg) scaled by (2.0/3.65)^(1/3) =
0.818 gives 0.49 m: the specimens' head and body.
CHANGES from the arctic fox (seen on "Vulpes macrotis mutica full figure.jpg", Wikimedia Commons, California Department of Fish and
Game, public domain; 296 x 197 px): big ears (80 mm against the scaled arctic fox model's 60 mm visible ear -> 1.34 times, grown from the
base); a thinner, not bushy tail with a black tip; the coat sampled in the browser (median boxes): grizzled grey back 152/154/155, pale
sides and head about 221/226/215 and 200/208/205 (the photo has a green cast: GAME CHOICE neutral), buff legs 204/192/171, belly in
shade 144/133/122, tail 132/134/135, black tail tip, dark ear backs 51/51/61.
GAITS: the arctic fox's (walk at Froude 0.10, GAME CHOICE; the Heglund & Taylor preferred gallop of 2.0 kg); refitted.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import derive
EK = 1.34
derive.run(globals(), "arctic_fox.py", (2.0 / 3.65) ** (1 / 3), "KitFox", 2.0, [
    ('E((0.032 * x, Y(236), zz(690 if x > 0 else 728)), (0.01, 0.04, 0.024), "ear" + s,',
     'E((0.032 * x, Y(253) + (Y(236) - Y(253)) * %r, zz(690 if x > 0 else 728)), (0.011, 0.04 * %r, 0.027), "ear" + s,' % (EK, EK)),
    ('Cap(P3(0, 226, 350), P3(0, 150, 440), 0.045, 0.07, "tail", 0.02),', 'Cap(P3(0, 226, 350), P3(0, 150, 440), 0.035, 0.045, "tail", 0.02),'),
    ('Cap(P3(0, 150, 440), P3(0, 62, 580), 0.07, 0.04, "tail", 0.02),', 'Cap(P3(0, 150, 440), P3(0, 62, 580), 0.045, 0.03, "tail", 0.02),'),
    ('''BACK, SIDE, PALE, SHOULDER_C, HEAD, MUZZLE, EAR, BELLY, TAIL, LEG, NOSE, EYE = (C(172, 163, 158), C(171, 172, 164), C(184, 185, 174), C(119, 115, 109),
    C(112, 106, 98), C(123, 122, 120), C(150, 148, 142), C(153, 151, 135), C(166, 162, 150), C(112, 101, 95), C(25, 22, 22), C(120, 95, 40))''',
     '''BACK, SIDE, PALE, SHOULDER_C, HEAD, MUZZLE, EAR, BELLY, TAIL, LEG, NOSE, EYE = (C(152, 154, 155), C(205, 200, 185), C(221, 226, 215), C(160, 158, 152),
    C(200, 208, 205), C(210, 205, 195), C(51, 51, 61), C(200, 195, 185), C(132, 134, 135), C(204, 192, 171), C(25, 22, 22), C(120, 95, 40))'''),
    ('tail = z > zz(232); c = np.where(tail[:, None], mix(R(TAIL), R(PALE), noise(P, 0.01) * 0.5), c)',
     'tail = z > zz(232); c = np.where(tail[:, None], mix(R(TAIL), R(PALE), noise(P, 0.01) * 0.5), c)\n    c = np.where((z > zz(105))[:, None], R(NOSE), c)   # the black tail tip (kit fox photo)'),
], fit={"walk": (0.001, 0.183, -0.075, -0.022, 0.7), "run": (0.005, 0.117, -0.033, -0.079, 2.4)})   # fitted by tools/animal_tune.py 2026-11-05: walk 0.0 mm, gallop 0.0 mm. Volume check: 8.0 L, 0.49 times the arctic fox's 16.3 L (mass ratio 0.55; slimmer tail) -> 1.8 kg at its density.
SOURCES = ["iDigBio / Arctos specimen measurements (Vulpes macrotis)", "Wikimedia Commons: Vulpes macrotis mutica full figure.jpg (CDFG, public domain)",
           "tools/animals/arctic_fox.py (shape, gait)", "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
