"""Gray fox (Urocyon cinereoargenteus), for tools/animal_body.py (2026-11-05). DERIVED from tools/animals/arctic_fox.py (tools/animals/derive.py).
SIZES: museum specimens (iDigBio / Arctos adults): weight 3450 g (2000-5000, n 30), total length 960 mm (860-1011, n 44), tail 374 mm, ear
74 mm, hind foot 135 mm -> head and body 586 mm. The arctic fox spec (0.60 m, 3.65 kg) scaled by (3.45/3.65)^(1/3) = 0.981 -> 0.59 m.
CHANGES from the arctic fox: ears a little longer (74 mm against the scaled model's 72 mm visible ear: 1.1 times, GAME CHOICE rounding
up for the autumn fur that hides the arctic fox's ears); a longer, less bushy tail (374 mm) with a black top stripe and black tip; the
coat sampled in the browser on "Gray fox IMG 4738 (42312152165).jpg" (Wikimedia Commons, Renee Grayson, CC BY 2.0; median boxes):
grizzled grey back and head 133/134/143, rusty neck sides 156/110/76 and 132/110/86, chest 129/99/69, black muzzle stripe 41/49/61,
dark rusty ear backs 70/53/45; white throat (photo; GAME CHOICE 225/222/215).
GAITS: the arctic fox's (walk at Froude 0.10; the Heglund & Taylor preferred gallop of 3.45 kg); refitted.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import derive
EK = 1.1
derive.run(globals(), "arctic_fox.py", (3.45 / 3.65) ** (1 / 3), "GrayFox", 3.45, [
    ('E((0.032 * x, Y(236), zz(690 if x > 0 else 728)), (0.01, 0.04, 0.024), "ear" + s,',
     'E((0.032 * x, Y(253) + (Y(236) - Y(253)) * %r, zz(690 if x > 0 else 728)), (0.01, 0.04 * %r, 0.025), "ear" + s,' % (EK, EK)),
    ('Cap(P3(0, 226, 350), P3(0, 150, 440), 0.045, 0.07, "tail", 0.02),', 'Cap(P3(0, 226, 350), P3(0, 140, 450), 0.04, 0.055, "tail", 0.02),'),
    ('Cap(P3(0, 150, 440), P3(0, 62, 580), 0.07, 0.04, "tail", 0.02),', 'Cap(P3(0, 140, 450), P3(0, 40, 600), 0.055, 0.035, "tail", 0.02),'),
    ('''BACK, SIDE, PALE, SHOULDER_C, HEAD, MUZZLE, EAR, BELLY, TAIL, LEG, NOSE, EYE = (C(172, 163, 158), C(171, 172, 164), C(184, 185, 174), C(119, 115, 109),
    C(112, 106, 98), C(123, 122, 120), C(150, 148, 142), C(153, 151, 135), C(166, 162, 150), C(112, 101, 95), C(25, 22, 22), C(120, 95, 40))''',
     '''BACK, SIDE, PALE, SHOULDER_C, HEAD, MUZZLE, EAR, BELLY, TAIL, LEG, NOSE, EYE = (C(133, 134, 143), C(150, 118, 88), C(225, 222, 215), C(156, 110, 76),
    C(132, 134, 139), C(41, 49, 61), C(70, 53, 45), C(205, 195, 180), C(128, 128, 134), C(140, 105, 75), C(25, 22, 22), C(120, 95, 40))'''),
    ('tail = z > zz(232); c = np.where(tail[:, None], mix(R(TAIL), R(PALE), noise(P, 0.01) * 0.5), c)',
     'tail = z > zz(232); c = np.where(tail[:, None], mix(R(TAIL), R(SHOULDER_C), np.clip(-up, 0, 1) * 0.6), c)\n    c = np.where((tail & ((up > 0.6) | (z > zz(70))))[:, None], R(NOSE), c)   # black top stripe and tip (gray fox photo)'),
], fit={"walk": (0.001, 0.220, -0.090, -0.022, 0.7), "run": (0.006, 0.177, -0.014, -0.047, 4.1)})   # fitted by tools/animal_tune.py 2026-11-05: walk 0.0 mm, gallop 0.0 mm. Volume check: 14.6 L -> 3.3 kg at the arctic fox's density.
SOURCES = ["iDigBio / Arctos specimen measurements (Urocyon cinereoargenteus)", "Wikimedia Commons: Gray fox IMG 4738 (42312152165).jpg (Renee Grayson, CC BY 2.0)",
           "tools/animals/arctic_fox.py (shape, gait)", "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
