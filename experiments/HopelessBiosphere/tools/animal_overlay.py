#!/usr/bin/env python3
"""animal_overlay.py (2026-11-04). Checks a spec's shape against its reference photo: the rest-pose surface (the same field animal_body.py
meshes) is projected side-on at the spec's own photo scale (PX m/px, ground at the photo row 450, z = -(x - 373) PX) and its outline drawn
over the photo, with the area overlap (IoU of the silhouettes, model vs a mask made from the photo by colour distance to the grass).
Saved tool. usage: python3 animal_overlay.py <species> <photo> <out.png>"""
import sys, os, importlib, numpy as np, cv2
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "animals"))
import animal_body as AB
S = importlib.import_module(sys.argv[1]); img = cv2.imread(sys.argv[2]); H, W = img.shape[:2]
xs, ys = np.meshgrid(np.arange(W), np.arange(H)); z = S.zz(xs); y = S.Y(ys)   # the spec's own photo mapping
# side silhouette: a pixel is body if the field is < 0 anywhere along x (sampled -0.1..0.1 m)
inside = np.zeros((H, W), bool); P = np.stack([np.zeros_like(z), y, z], -1).reshape(-1, 3)
for xv in np.linspace(-0.09, 0.09, 73):
    P[:, 0] = xv; inside |= (AB.field(P, S.SOLIDS) < 0).reshape(H, W)
m8 = inside.astype(np.uint8) * 255; cnt, _ = cv2.findContours(m8, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)
out = img.copy(); cv2.drawContours(out, cnt, -1, (0, 0, 255), 2)
if os.environ.get("GRASS") != "1": cv2.putText(out, "red: model rest pose", (10, 25), cv2.FONT_HERSHEY_SIMPLEX, 0.6, (255, 255, 255), 2); cv2.imwrite(sys.argv[3], out); print("outline drawn (no silhouette score: GRASS=1 only)"); sys.exit(0)
hsv = cv2.cvtColor(img, cv2.COLOR_BGR2HSV); grass = (hsv[..., 0] > 30) & (hsv[..., 0] < 90) & (hsv[..., 1] > 60)
photo = ~grass; photo[:40] = False; photo[-40:] = False
k = cv2.morphologyEx(photo.astype(np.uint8), cv2.MORPH_OPEN, np.ones((7, 7), np.uint8)); n, lab, st, _ = cv2.connectedComponentsWithStats(k)
big = 1 + np.argmax(st[1:, cv2.CC_STAT_AREA]); animal = lab == big
pc, _ = cv2.findContours(animal.astype(np.uint8) * 255, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE); cv2.drawContours(out, pc, -1, (255, 255, 0), 1)
iou = (inside & animal).sum() / max(1, (inside | animal).sum())
cv2.putText(out, "red: model rest pose, cyan: photo animal; IoU %.2f" % iou, (10, 25), cv2.FONT_HERSHEY_SIMPLEX, 0.6, (255, 255, 255), 2)
cv2.imwrite(sys.argv[3], out); print("IoU %.3f" % iou)
