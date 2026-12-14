"""
Shareable world recipe codes ("PL1:...") and pure-NumPy Workshop Thumbnail /
Studio Card PNG exporter (1024x512).

Zero external dependencies beyond Python stdlib (base64, json, struct, zlib)
and NumPy. Never imports Pillow or scipy.
"""
import base64
import json
import struct
import zlib

import numpy as np

# Compact 5x7 pixel font (rows packed as 5-bit ints, MSB on left).
_FONT_5X7 = {
    " ": (0, 0, 0, 0, 0, 0, 0),
    "A": (14, 17, 17, 31, 17, 17, 17),
    "B": (30, 17, 17, 30, 17, 17, 30),
    "C": (14, 17, 16, 16, 16, 17, 14),
    "D": (28, 18, 17, 17, 17, 18, 28),
    "E": (31, 16, 16, 30, 16, 16, 31),
    "F": (31, 16, 16, 30, 16, 16, 16),
    "G": (14, 17, 16, 23, 17, 17, 15),
    "H": (17, 17, 17, 31, 17, 17, 17),
    "I": (14, 4, 4, 4, 4, 4, 14),
    "J": (7, 2, 2, 2, 18, 18, 12),
    "K": (17, 18, 20, 24, 20, 18, 17),
    "L": (16, 16, 16, 16, 16, 16, 31),
    "M": (17, 27, 21, 21, 17, 17, 17),
    "N": (17, 25, 21, 19, 17, 17, 17),
    "O": (14, 17, 17, 17, 17, 17, 14),
    "P": (30, 17, 17, 30, 16, 16, 16),
    "Q": (14, 17, 17, 17, 21, 18, 13),
    "R": (30, 17, 17, 30, 20, 18, 17),
    "S": (15, 16, 16, 14, 1, 1, 30),
    "T": (31, 4, 4, 4, 4, 4, 4),
    "U": (17, 17, 17, 17, 17, 17, 14),
    "V": (17, 17, 17, 17, 17, 10, 4),
    "W": (17, 17, 17, 21, 21, 27, 17),
    "X": (17, 17, 10, 4, 10, 17, 17),
    "Y": (17, 17, 10, 4, 4, 4, 4),
    "Z": (31, 1, 2, 4, 8, 16, 31),
    "0": (14, 17, 19, 21, 25, 17, 14),
    "1": (4, 12, 4, 4, 4, 4, 14),
    "2": (14, 17, 1, 2, 4, 8, 31),
    "3": (30, 1, 1, 14, 1, 1, 30),
    "4": (2, 6, 10, 18, 31, 2, 2),
    "5": (31, 16, 30, 1, 1, 17, 14),
    "6": (14, 16, 16, 30, 17, 17, 14),
    "7": (31, 1, 2, 4, 8, 8, 8),
    "8": (14, 17, 17, 14, 17, 17, 14),
    "9": (14, 17, 17, 15, 1, 1, 14),
    ".": (0, 0, 0, 0, 0, 12, 12),
    ",": (0, 0, 0, 0, 4, 4, 8),
    ":": (0, 12, 12, 0, 12, 12, 0),
    "-": (0, 0, 0, 31, 0, 0, 0),
    "+": (0, 4, 4, 31, 4, 4, 0),
    "/": (1, 1, 2, 4, 8, 16, 16),
    "%": (24, 25, 2, 4, 8, 19, 3),
    "(": (2, 4, 8, 8, 8, 4, 2),
    ")": (8, 4, 2, 2, 2, 4, 8),
    "_": (0, 0, 0, 0, 0, 0, 31),
    "\u00b0": (12, 18, 18, 12, 0, 0, 0),
    "\u00b7": (0, 0, 0, 12, 12, 0, 0),
}

# Prebuild 5x7 glyph masks for fast array blitting
_GLYPHS = {}
for _ch, _rows in _FONT_5X7.items():
    _g = np.zeros((7, 5), dtype=bool)
    for _r, _bits in enumerate(_rows):
        for _c in range(5):
            if (_bits >> (4 - _c)) & 1:
                _g[_r, _c] = True
    _GLYPHS[_ch] = _g


def encode_share_code(data_dict):
    """Encode a planet recipe dictionary into a compact `PL1:...` share code."""
    if not isinstance(data_dict, dict):
        raise ValueError("Recipe data must be a dict")
    payload = json.dumps(data_dict, separators=(",", ":"), sort_keys=True).encode("utf-8")
    raw = base64.urlsafe_b64encode(zlib.compress(payload, 9)).decode("ascii")
    return "PL1:" + raw.rstrip("=")


def decode_share_code(code_str):
    """Decode a `PL1:...` share code back into a planet recipe dict."""
    s = (code_str or "").strip()
    if not s.startswith("PL1:"):
        raise ValueError("Invalid share code: expected 'PL1:' prefix.")
    body = s[4:].strip()
    pad = "=" * ((4 - len(body) % 4) % 4)
    try:
        raw = base64.urlsafe_b64decode(body + pad)
        data = json.loads(zlib.decompress(raw).decode("utf-8"))
    except Exception as exc:
        raise ValueError("Corrupted or invalid share code (%s)" % exc)
    if not isinstance(data, dict):
        raise ValueError("Share code did not contain a valid recipe object.")
    return data


def _encode_png_rgb(rgb_u8):
    """Minimal pure-Python 24-bit RGB PNG encoder (zero Pillow)."""
    h, w, _ = rgb_u8.shape
    raw = b"".join(b"\x00" + rgb_u8[y].tobytes() for y in range(h))

    def chunk(tag, data):
        crc = zlib.crc32(tag + data) & 0xFFFFFFFF
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", crc)

    return (
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0))
        + chunk(b"IDAT", zlib.compress(raw, 6))
        + chunk(b"IEND", b"")
    )


def _draw_text(canvas, x, y, text, color, scale=2):
    """Blit crisp scaled bitmap text onto `canvas` (H, W, 3) uint8."""
    ch_h, ch_w = canvas.shape[:2]
    col = np.asarray(color, dtype=np.uint8)
    s = max(1, int(scale))
    adv = 6 * s
    cx = int(x)
    cy = int(y)
    for ch in str(text).upper():
        g = _GLYPHS.get(ch)
        if g is None:
            cx += adv
            continue
        if cx + 5 * s > ch_w:
            break
        if cy >= 0 and cy + 7 * s <= ch_h and cx >= 0:
            patch = np.repeat(np.repeat(g, s, axis=0), s, axis=1)
            canvas[cy:cy + 7 * s, cx:cx + 5 * s][patch] = col
        cx += adv


def _draw_box(canvas, x1, y1, x2, y2, fill, border=None):
    H, W = canvas.shape[:2]
    x1, y1 = max(0, x1), max(0, y1)
    x2, y2 = min(W, x2), min(H, y2)
    if x2 <= x1 or y2 <= y1:
        return
    canvas[y1:y2, x1:x2] = np.asarray(fill, dtype=np.uint8)
    if border is not None:
        bc = np.asarray(border, dtype=np.uint8)
        canvas[y1:y1 + 1, x1:x2] = bc
        canvas[y2 - 1:y2, x1:x2] = bc
        canvas[y1:y2, x1:x1 + 1] = bc
        canvas[y1:y2, x2 - 1:x2] = bc


def render_studio_card_png(
    globe_rgb_arr,
    name,
    archetype,
    seed,
    res,
    hill_span,
    sea=0.0,
    gravity=1.0,
    atmo_label="ARCHETYPE",
    p99=None,
    wall_ok=None,
    features=(),
    share_code="",
):
    """Render a 1024x512 2026 Obsidian/Cyan Studio card PNG for Workshop thumbnails."""
    W, H = 1024, 512
    img = np.zeros((H, W, 3), dtype=np.uint8)

    # Obsidian background + subtle radial cyan aura behind left-stage globe
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    dist = np.hypot(xx - 252.0, yy - 256.0)
    glow = np.exp(-(dist / 260.0) ** 2)
    img[..., 0] = np.clip(11.0 + glow * 16.0, 0, 255).astype(np.uint8)
    img[..., 1] = np.clip(15.0 + glow * 34.0, 0, 255).astype(np.uint8)
    img[..., 2] = np.clip(23.0 + glow * 48.0, 0, 255).astype(np.uint8)

    # Outer frame accent
    _draw_box(img, 0, 0, W, 2, (36, 52, 74))
    _draw_box(img, 0, H - 2, W, H, (36, 52, 74))
    _draw_box(img, 0, 0, 2, H, (36, 52, 74))
    _draw_box(img, W - 2, 0, W, H, (36, 52, 74))

    # Composite rendered globe on left (down/upsample nearest/bilinear cleanly to fit 440x440)
    g_u8 = np.clip(globe_rgb_arr * 255.0, 0, 255).astype(np.uint8)
    gh, gw = g_u8.shape[:2]
    target = 440
    if gh != target or gw != target:
        ys = np.clip((np.arange(target) * gh) // target, 0, gh - 1)
        xs = np.clip((np.arange(target) * gw) // target, 0, gw - 1)
        g_u8 = g_u8[ys[:, None], xs[None, :]]

    gx0, gy0 = 32, 36
    # Mask off globe background (#0f121a approx) smoothly into studio radial background
    g_yy, g_xx = np.mgrid[0:target, 0:target]
    r_mask = ((g_xx - target * 0.5) ** 2 + (g_yy - target * 0.5) ** 2) <= (target * 0.49) ** 2
    img[gy0:gy0 + target, gx0:gx0 + target][r_mask] = g_u8[r_mask]

    # Right-side studio info panel
    rx = 508
    _draw_text(img, rx, 40, "PLANETLAB STUDIO · PROCEDURAL SYSTEMS", (56, 217, 236), scale=2)
    _draw_text(img, rx, 70, str(name or archetype)[:15], (238, 243, 249), scale=4)
    _draw_text(
        img, rx, 114,
        "%s  ·  SEED %s  ·  %d PX" % (str(archetype).upper(), str(seed), int(res)),
        (137, 154, 180), scale=2,
    )
    _draw_box(img, rx, 144, W - 40, 146, (36, 52, 74))

    # 2x2 Metric Cards
    cards = [
        ("GRAVITY", "%.2f G" % float(gravity), (238, 243, 249)),
        ("ATMOSPHERE", str(atmo_label)[:16], (56, 217, 236)),
        ("RELIEF / SEA", "SPAN %.3f  ·  SEA %.2f" % (float(hill_span), float(sea)), (238, 243, 249)),
        (
            "SLOPE & WALL GUARD",
            ("P99 %.1f°  ·  %s" % (p99, "PASS" if wall_ok else "CHECK"))
            if p99 is not None else "WALL GUARD 80° ON",
            (52, 211, 153) if wall_ok is not False else (245, 176, 65),
        ),
    ]
    cw, ch = 228, 72
    for idx, (label, val, col) in enumerate(cards):
        cx = rx + (idx % 2) * (cw + 16)
        cy = 166 + (idx // 2) * (ch + 14)
        _draw_box(img, cx, cy, cx + cw, cy + ch, (22, 32, 48), border=(36, 52, 74))
        _draw_text(img, cx + 14, cy + 14, label, (137, 154, 180), scale=1)
        _draw_text(img, cx + 14, cy + 36, val[:18], col, scale=2)

    # Features ribbon
    _draw_box(img, rx, 344, W - 40, 412, (17, 24, 36), border=(36, 52, 74))
    _draw_text(img, rx + 14, 358, "ACTIVE GEOLOGY & BIOMES", (137, 154, 180), scale=1)
    feat_txt = "  ·  ".join(features[:6]) if features else "STANDARD ARCHETYPE RELIEF"
    _draw_text(img, rx + 14, 380, feat_txt[:36], (56, 217, 236), scale=2)

    # Share code footer
    _draw_box(img, rx, 428, W - 40, 474, (17, 24, 36), border=(36, 52, 74))
    _draw_text(img, rx + 14, 440, "RECIPE SHARE CODE", (137, 154, 180), scale=1)
    if share_code:
        _draw_text(img, rx + 14, 454, str(share_code)[:37] + "...", (238, 243, 249), scale=2)
    else:
        _draw_text(img, rx + 14, 454, "MADE WITH PLANETLAB 2026", (238, 243, 249), scale=2)

    return _encode_png_rgb(img)
