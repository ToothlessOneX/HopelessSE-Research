"""Pronghorn (Antilocapra americana), a buck, for tools/animal_body.py (2026-11-05). DERIVED from tools/animals/impala.py (both slender
plains ruminants of the same build; tools/animals/derive.py).
SIZES: museum specimens (iDigBio / Arctos adults): weight 37 kg (35-40.4, n 4), total length 1420 mm (1320-1490, n 13), tail 120 mm, ear
150 mm, hind foot 410 mm -> head and body 1.30 m. The impala spec unscaled (K = 1.0: head-body 1.15 m) holds 79 L -> 32-40 kg at the
moose/caribou 0.40-0.51 kg/L, the pronghorn's 37 kg; the body is kept (GAME CHOICE: 0.15 m shorter than the specimens' head and body).
CHANGES from the impala (seen on "Pronghorn (8694970815).jpg", Wikimedia Commons, USFWS Pacific Southwest Region, public domain; a buck
side-on): short black horns, upright, the tips hooked back, a forward prong; no haunch stripes or fetlock tufts; white belly, rump and
two white throat bands; dark face mask. COAT sampled in the browser (median boxes): tan back and sides 168/129/100, neck 186/146/109,
face 171/156/144, horns dark (GAME CHOICE 40/36/34; the photo's 100/102/102 box caught background).
GAITS: the impala's (walk at Froude 0.10; the Heglund & Taylor preferred gallop of 37 kg); refitted.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import derive
derive.run(globals(), "impala.py", 1.0, "Pronghorn", 37.0, [
    ('Cap((0.03 * x, Y(239), zz(843)), (0.07 * x, Y(150), zz(790)), 0.022, 0.016, "head", 0.008),',
     'Cap((0.035 * x, Y(239), zz(843)), (0.045 * x, Y(150), zz(838)), 0.022, 0.016, "head", 0.008),   # upright horn'),
    ('Cap((0.07 * x, Y(150), zz(790)), (0.09 * x, Y(100), zz(785)), 0.016, 0.012, "head", 0.006),',
     'Cap((0.045 * x, Y(150), zz(838)), (0.04 * x, Y(118), zz(812)), 0.014, 0.008, "head", 0.006),   # tip hooked back'),
    ('Cap((0.09 * x, Y(100), zz(785)), (0.075 * x, Y(75), zz(805)), 0.012, 0.006, "head", 0.004),',
     'Cap((0.042 * x, Y(185), zz(840)), (0.045 * x, Y(178), zz(862)), 0.012, 0.006, "head", 0.004),   # the prong'),
    ('''BACK, FLANK, HEAD, WHITE, BLACK, HORN, LEG, EYE = (C(185, 125, 85), C(205, 165, 130), C(192, 157, 130), C(228, 222, 212), C(25, 20, 18),
    C(55, 47, 42), C(200, 165, 128), C(10, 8, 8))''',
     '''BACK, FLANK, HEAD, WHITE, BLACK, HORN, LEG, EYE = (C(168, 129, 100), C(178, 138, 105), C(171, 156, 144), C(232, 228, 220), C(30, 25, 22),
    C(40, 36, 34), C(178, 140, 108), C(10, 8, 8))'''),
    ('''    stripe = (np.abs(z - zz(398)) < 0.012) & (y > Y(420)) & (y < Y(320)) & (np.abs(x) > 0.05)   # black stripe down each haunch
    c = np.where(stripe[:, None], R(BLACK), c)''',
     '''    c = np.where(((z > zz(440)) & (y > Y(420)) & (y < Y(300)))[:, None], R(WHITE), c)   # the white rump
    for zb in (zz(800), zz(760)):                                                               # two white throat bands
        c = np.where(((np.abs(z - zb) < 0.025) & (y < Y(300)) & (y > Y(380)))[:, None], R(WHITE), c)
    c = mix(c, R(BLACK), np.clip((zz(900) - z) / 0.04, 0, 1) * 0.6)                              # dark face mask'''),
    ('    tuft = (y < Y(660)) & (y > Y(690)) & (np.abs(x) > 0.07) & (z > zz(470)); c = np.where(tuft[:, None], R(BLACK), c)   # hind-fetlock tufts\n', ''),
    ('''HORN_SEGS = [(np.array(a), np.array(b)) for x in (1, -1) for a, b in (((0.03 * x, Y(239), zz(843)), (0.07 * x, Y(150), zz(790))),
             ((0.07 * x, Y(150), zz(790)), (0.09 * x, Y(100), zz(785))), ((0.09 * x, Y(100), zz(785)), (0.075 * x, Y(75), zz(805))))]''',
     '''HORN_SEGS = [(np.array(a), np.array(b)) for x in (1, -1) for a, b in (((0.035 * x, Y(239), zz(843)), (0.045 * x, Y(150), zz(838))),
             ((0.045 * x, Y(150), zz(838)), (0.04 * x, Y(118), zz(812))), ((0.042 * x, Y(185), zz(840)), (0.045 * x, Y(178), zz(862))))]'''),
], fit={"walk": (0.004, 0.320, -0.253, -0.040, 4.6), "run": (0.006, 0.334, -0.055, -0.150, 9.8)})   # fitted by tools/animal_tune.py 2026-11-05: walk 1.5 mm, gallop 0.0 mm. Volume check: 78.8 L -> 32-40 kg.
SOURCES = ["iDigBio / Arctos specimen measurements (Antilocapra americana)", "Wikimedia Commons: Pronghorn (8694970815).jpg (USFWS, public domain)",
           "tools/animals/impala.py (shape, gait)", "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
