// 2026-10-26 KEEN'S OWN PLANET SURFACE, OFFLINE (owner: "the height map isn't the final detail layer ... you are placing streams on terrain that
// is going to change when the final detail applies"). Sandbox.Game's MyPlanetShapeProvider, the class the game writes a planet's voxels from,
// built here without its native part (VRage.Native.dll is Windows only): every managed field its constructor sets (IL read 2026-10-26: radius,
// hills, inner/outer radius, heightmap, pixel sizes, map step scale) and its SurfaceDetailSampler (Init's IL: Factor = radius*pi/2 / Size,
// slope range as cosines, Transition 0 for EarthLike, Scale). The surface along a direction is then read exactly as Hydro reads it in the game
// (ShapeSurface.For: GetValueForPositionCacheless, then SignedDistanceLocal for the detail): Keen's bicubic heightmap and his detail texture.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using Sandbox.Engine.Voxels.Planet;
using VRageMath;

static class KeenShape
{
    const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static void Set(object o, string name, object v) { var f = o.GetType().GetField(name, F); if (f == null) throw new MissingFieldException(o.GetType().Name, name); f.SetValue(o, v); }

    /// <summary>dir: the six faces (f.u16, Keen's 16-bit PNGs as raw) and detail (detail.u8, 1024 x 1024); null detail: none.</summary>
    public static unsafe MyPlanetShapeProvider Make(string dir, int res, float radius, float hillMin, float hillMax, string detail, int detailRes, float dSize, float dScale, float slopeMin, float slopeMax, float transition)
    {
        var faces = new MyHeightmapFace[6];
        for (int f = 0; f < 6; f++)
        {
            var b = File.ReadAllBytes(Path.Combine(dir, f + ".u16")); var face = new MyHeightmapFace(res);
            fixed (byte* pb = b) { ushort* src = (ushort*)pb; for (int y = 0; y < res; y++) { int rs = face.GetRowStart(y); for (int x = 0; x < res; x++) face.Data[rs + x] = src[y * res + x]; } }
            faces[f] = face;
        }
        var cube = new MyHeightCubemap("planet", faces, res);
        var s = (MyPlanetShapeProvider)FormatterServices.GetUninitializedObject(typeof(MyPlanetShapeProvider));
        float maxH = hillMax * radius, minH = hillMin * radius;
        Set(s, "m_radius", radius); Set(s, "m_translation", Vector3.Zero);
        Set(s, "m_maxHillHeight", maxH); Set(s, "m_minHillHeight", minH);
        typeof(MyPlanetShapeProvider).GetProperty("InnerRadius", F).SetValue(s, radius + minH, null);
        typeof(MyPlanetShapeProvider).GetProperty("OuterRadius", F).SetValue(s, radius + maxH, null);
        Set(s, "m_heightmap", cube);
        Set(s, "m_mapResolutionMinusOne", res - 1);
        float ratio = maxH - minH; Set(s, "m_heightRatio", ratio); Set(s, "m_heightRatioRecip", 1f / ratio);
        float faceW = (float)(radius * Math.PI * 0.5);
        float px = faceW / res; Set(s, "m_pixelSize", px); Set(s, "m_pixelSizeRecip2", 0.5f / px);
        float step = px / ratio; Set(s, "m_mapStepScale", step); Set(s, "m_mapStepScaleSquare", step * step);
        if (detail != null)
        {
            var dt = Activator.CreateInstance(typeof(MyHeightDetailTexture), F, null, new object[] { File.ReadAllBytes(detail), (uint)detailRes }, null);
            var st = typeof(MyPlanetShapeProvider).GetNestedType("SurfaceDetailSampler", BindingFlags.NonPublic);
            object sm = Activator.CreateInstance(st);
            Func<float, float> cosd = deg => (float)Math.Cos(MathHelper.ToRadians(deg));
            Set(sm, "m_detail", dt); Set(sm, "Size", dSize); Set(sm, "Factor", faceW / dSize);
            Set(sm, "m_min", cosd(slopeMax)); Set(sm, "m_max", cosd(slopeMin));
            Set(sm, "m_in", cosd(slopeMax - transition)); Set(sm, "m_out", cosd(slopeMin + transition));
            float mn = cosd(slopeMax), mx = cosd(slopeMin), mi = cosd(slopeMax - transition), mo = cosd(slopeMin + transition);
            Set(sm, "m_inRecip", 1f / (mi - mn)); Set(sm, "m_outRecip", 1f / (mx - mo));
            Set(sm, "m_mid", cosd((slopeMax + slopeMin) / 2)); Set(sm, "Scale", dScale);
            Set(s, "m_detail", sm);
        }
        return s;
    }

    delegate float CachelessFn(MyPlanetShapeProvider s, int face, ref Vector2 tc, out Vector3 n);
    delegate float SdFn(MyPlanetShapeProvider s, Vector3 p, float lod);
    delegate void TexFn(ref Vector3 p, out int face, out Vector2 tc);

    /// <summary>direction -> the surface's radius (Hydro's ShapeSurface.For, the same calls).</summary>
    public static Func<Vector3D, double> Surface(MyPlanetShapeProvider shape, bool withDetail)
    {
        var cl = (CachelessFn)Delegate.CreateDelegate(typeof(CachelessFn), typeof(MyPlanetShapeProvider).GetMethod("GetValueForPositionCacheless", F, null, new[] { typeof(int), typeof(Vector2).MakeByRefType(), typeof(Vector3).MakeByRefType() }, null));
        var sd = (SdFn)Delegate.CreateDelegate(typeof(SdFn), typeof(MyPlanetShapeProvider).GetMethod("SignedDistanceLocal", F, null, new[] { typeof(Vector3), typeof(float) }, null));
        var tex = (TexFn)Delegate.CreateDelegate(typeof(TexFn), typeof(MyCubemapHelpers).GetMethod("CalculateSampleTexcoord", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
        var prep = typeof(MyPlanetShapeProvider).GetMethod("PrepareCache", F);
        double radius = shape.Radius;
        return d =>
        {
            prep.Invoke(shape, null);
            var p = new Vector3((float)(d.X * radius), (float)(d.Y * radius), (float)(d.Z * radius));
            int face; Vector2 tc; tex(ref p, out face, out tc);
            Vector3 n; float h = cl(shape, face, ref tc, out n);
            if (float.IsNaN(h) || float.IsInfinity(h)) return double.NaN;
            double rs = radius + h;
            if (!withDetail) return rs;
            var q = new Vector3((float)(d.X * rs), (float)(d.Y * rs), (float)(d.Z * rs));
            float sv = sd(shape, q, 1f);
            if (!float.IsNaN(sv) && !float.IsInfinity(sv) && n.Z > 0.05f && Math.Abs(sv) < 8) rs -= sv / n.Z;
            return rs;
        };
    }
}
