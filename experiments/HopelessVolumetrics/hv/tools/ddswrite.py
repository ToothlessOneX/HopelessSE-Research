"""
Minimal DDS writer with a DX10 extended header.

Why this exists: Space Engineers' texture loader (VRage.Render11,
MyFileTexture::Load) forces every texture type except NORMALMAP_GLOSS through
MyResourceUtils.MakeSrgb. MakeSrgb only rewrites formats that HAVE an sRGB
variant - measured from its IL, that set is exactly:

    28 R8G8B8A8_UNORM -> 29      71 BC1_UNORM -> 72
    74 BC2_UNORM      -> 75      77 BC3_UNORM -> 78
    87 B8G8R8A8_UNORM -> 91      88 B8G8R8X8_UNORM -> 93
    98 BC7_UNORM      -> 99

Its default branch is `ldarg.0; ret` - the format is returned unchanged.
So authoring in a format absent from that set is what keeps our data LINEAR.
R16_UNORM (56) and R16G16_UNORM (35) are both absent. That is the whole trick.

No dependencies beyond the standard library and numpy.
"""
import struct

DXGI = {
    "R16G16_UNORM": 35,
    "R16_UNORM": 56,
    "R8G8_UNORM": 49,
    "R8_UNORM": 61,
    "R16G16B16A16_UNORM": 11,
}

# Formats MakeSrgb will rewrite. Authoring in any of these loses linearity.
SRGB_CAPABLE = {28, 71, 74, 77, 87, 88, 98}

BYTES_PER_PIXEL = {
    35: 4, 56: 2, 49: 2, 61: 1, 11: 8,
}

DDSD_CAPS        = 0x1
DDSD_HEIGHT      = 0x2
DDSD_WIDTH       = 0x4
DDSD_PITCH       = 0x8
DDSD_PIXELFORMAT = 0x1000
DDSD_MIPMAPCOUNT = 0x20000
DDPF_FOURCC      = 0x4
DDSCAPS_TEXTURE  = 0x1000
DDSCAPS_MIPMAP   = 0x400000
DDSCAPS_COMPLEX  = 0x8


def write_dds(path, mips, fmt_name):
    """mips: list of (width, height, raw bytes), largest first. Uncompressed only."""
    fmt = DXGI[fmt_name]
    if fmt in SRGB_CAPABLE:
        raise ValueError(
            "%s (dxgi %d) is in MakeSrgb's rewrite set; the engine would force it "
            "to sRGB and our data would be gamma-decoded." % (fmt_name, fmt))
    bpp = BYTES_PER_PIXEL[fmt]
    w0, h0, _ = mips[0]

    for (w, h, data) in mips:
        expect = w * h * bpp
        if len(data) != expect:
            raise ValueError("mip %dx%d: got %d bytes, expected %d"
                             % (w, h, len(data), expect))

    flags = DDSD_CAPS | DDSD_HEIGHT | DDSD_WIDTH | DDSD_PITCH | DDSD_PIXELFORMAT
    caps = DDSCAPS_TEXTURE
    if len(mips) > 1:
        flags |= DDSD_MIPMAPCOUNT
        caps |= DDSCAPS_MIPMAP | DDSCAPS_COMPLEX

    hdr = bytearray()
    hdr += b"DDS "
    hdr += struct.pack("<I", 124)            # dwSize
    hdr += struct.pack("<I", flags)
    hdr += struct.pack("<I", h0)
    hdr += struct.pack("<I", w0)
    hdr += struct.pack("<I", w0 * bpp)       # pitch for uncompressed
    hdr += struct.pack("<I", 0)              # depth
    hdr += struct.pack("<I", len(mips))      # mipMapCount
    hdr += b"\x00" * 44                      # dwReserved1[11]
    # DDS_PIXELFORMAT
    hdr += struct.pack("<I", 32)             # pf size
    hdr += struct.pack("<I", DDPF_FOURCC)
    hdr += b"DX10"
    hdr += struct.pack("<I", 0)              # RGBBitCount
    hdr += struct.pack("<IIII", 0, 0, 0, 0)  # masks
    hdr += struct.pack("<I", caps)
    hdr += struct.pack("<IIII", 0, 0, 0, 0)  # caps2..reserved2
    assert len(hdr) == 128, len(hdr)
    # DDS_HEADER_DXT10
    hdr += struct.pack("<IIIII", fmt, 3, 0, 1, 0)  # format, dim=TEXTURE2D, misc, arr, misc2
    assert len(hdr) == 148, len(hdr)

    with open(path, "wb") as f:
        f.write(bytes(hdr))
        for (_, _, data) in mips:
            f.write(data)
    return 148 + sum(len(d) for (_, _, d) in mips)
