// 2026-10-25 (overlord, with a picture: "use this for the sun"): a COLOUR photograph instead -- NASA SDO's orange Sun, an extreme-ultraviolet
// composite with its prominences and a flare's plume past the limb ("Courtesy of NASA/SDO and the AIA, EVE, and HMI science teams").
// tools/suncolour.py fits the limb (a circle through 1440 edge points, 0.7 px residual), cuts a square 1.3 disc radii a side round it,
// normalises the disc's mean luminance to 1 and stores it as "HSU2": int32 size, int32 mips, float32 scale, float32 extent, then RGBA8
// sRGB levels. The shader draws it as it is (its own colours, its own bright limb), scaled to the disc's luminance, under the air.
// HOPELESS SUN -- THE DISC'S IMAGE: the real Sun in white light, from NASA's Solar Dynamics Observatory (HMI continuum intensitygram,
// 617.3 nm; "Courtesy of NASA/SDO and the HMI science team"; SDO images are not copyrighted). tools/sunimage.py crops the disc, makes it a
// square of the disc's diameter with every mip level, normalised so the disc's centre is 1, and the plugin carries it as a resource:
//   "HSUN" (4 bytes), int32 size, int32 mips, float32 scale, then each level's bytes (R8, size >> level squared), the largest first.
// Each byte is the photosphere over its own radial mean (spots dark, faculae bright, the limb darkening divided out: the shader puts the
// law's own per channel back), times 255 / scale.
// No image in the build: the disc is drawn with its limb darkening alone (SunShader: HS_Misc.x 0).
using System;
using System.IO;
using SharpDX;
using SharpDX.Direct3D11;

namespace HopelessCosmos
{
    internal static class SunImage
    {
        internal const string Resource = "HopelessSun.assets.SunDisc.hsun";
        internal static string Note = "not loaded";
        internal static float Scale = 1, Extent = 1;
        /// <summary>1: a grey photosphere ("HSUN", detail over the limb-darkening law); 2: a colour photograph ("HSU2", drawn as it is,
        /// the square Extent disc radii a side: the overlord's NASA SDO Sun, 2026-10-25); 0: none.</summary>
        internal static int Mode;

        /// <summary>Read the resource: its size, its levels (R8). Null when the build carries none or it is malformed.</summary>
        internal static byte[][] Read(Stream s, out int size)
        {
            size = 0; Mode = 0;
            if (s == null) return null;
            using (var r = new BinaryReader(s))
            {
                string magic = new string(r.ReadChars(4));
                int bpp;
                if (magic == "HSUN") { bpp = 1; Mode = 1; }
                else if (magic == "HSU2") { bpp = 4; Mode = 2; }
                else return null;
                size = r.ReadInt32(); int mips = r.ReadInt32(); Scale = r.ReadSingle(); Extent = Mode == 2 ? r.ReadSingle() : 1;
                if (size < 16 || size > 8192 || mips < 1 || mips > 14 || !(Scale > 0.5f && Scale < 64f) || !(Extent >= 1f && Extent < 4f)) { Mode = 0; return null; }
                var levels = new byte[mips][];
                for (int l = 0; l < mips; l++) { int n = Math.Max(1, size >> l); levels[l] = r.ReadBytes(n * n * bpp); if (levels[l].Length != n * n * bpp) { Mode = 0; return null; } }
                return levels;
            }
        }

        internal static ShaderResourceView Make(SharpDX.Direct3D11.Device device)
        {
            try
            {
                int size;
                var levels = Read(typeof(SunImage).Assembly.GetManifestResourceStream(Resource), out size);
                if (levels == null) { Note = "the build carries no image"; return null; }
                var boxes = new DataBox[levels.Length]; var pins = new System.Runtime.InteropServices.GCHandle[levels.Length];
                try
                {
                    for (int l = 0; l < levels.Length; l++)
                    {
                        pins[l] = System.Runtime.InteropServices.GCHandle.Alloc(levels[l], System.Runtime.InteropServices.GCHandleType.Pinned);
                        boxes[l] = new DataBox(pins[l].AddrOfPinnedObject(), Math.Max(1, size >> l) * (Mode == 2 ? 4 : 1), 0);
                    }
                    var tex = new Texture2D(device, new Texture2DDescription
                    {
                        Width = size, Height = size, MipLevels = levels.Length, ArraySize = 1, Format = Mode == 2 ? SharpDX.DXGI.Format.R8G8B8A8_UNorm_SRgb : SharpDX.DXGI.Format.R8_UNorm,
                        SampleDescription = new SharpDX.DXGI.SampleDescription(1, 0), Usage = ResourceUsage.Immutable, BindFlags = BindFlags.ShaderResource,
                    }, boxes);
                    Note = (Mode == 2 ? "the colour photograph, " : "the photosphere, ") + size + " x " + size + ", " + levels.Length + " levels";
                    return new ShaderResourceView(device, tex);
                }
                finally { foreach (var p in pins) if (p.IsAllocated) p.Free(); }
            }
            catch (Exception ex) { Note = "the image could not be made: " + ex.Message; return null; }
        }
    }
}
