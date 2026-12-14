// HOPELESS SUN -- THE RENDER THREAD: the disc, the corona and the glare (SunShader), one full-screen triangle a frame, ADDED to the lit scene
// (the LBuffer) in a prefix on MyAtmosphereRenderer.RenderGBuffer -- after the opaque scene and the lighting, before the game adds its
// atmosphere and draws the clouds over it (read out of VRage.Render11 IL; the same hook Hopeless Water draws its sea in, which runs first:
// its sea is then in the depth and hides the sun at the horizon). The depth is read, not written: no depth target is bound, the scene's
// depth is a shader resource (t40) for the disc's "background only" and the glare's share of the disc. Everything the engine caches is set
// through its own setters (as Hopeless Water's GpuWater does); our own slots (b12, t40, t41) are set raw and cleared after.
// Multisampling on (the depth is then a multisampled texture), a missing member, or three failures: off, and the game's own disc and flare
// come back (SunGame reads Live).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using DxBuffer = SharpDX.Direct3D11.Buffer;
using DxDevice = SharpDX.Direct3D11.Device;

namespace HopelessCosmos
{
    internal static class SunRender
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        static MethodInfo _atmoGBuffer, _compile11, _getVs, _getPs, _getAll, _setSrv, _setSamplers, _setCb, _vsSet, _psSet, _setBlend, _setDepth, _setRaster, _setIl, _setTopo,
            _draw, _frameCb, _gbDepth, _gbLBuffer, _dsSrv, _srvGet, _setRtv1, _setRtvNull, _screenVp, _msaa;
        static PropertyInfo _rcCtx;
        static FieldInfo _gbMain, _blendAdd, _noDepth, _nocull, _standardSamplers;
        static Type _profileType;
        internal static bool Hooked; internal static string Fault;
        internal static int Draws, Failures;
        static int _lastDraw = int.MinValue;
        /// <summary>Our disc was drawn within the last half second: the game's own disc and flare stand aside.</summary>
        internal static bool Live { get { return Hooked && Fault == null && !SunGame.Off && unchecked(Environment.TickCount - _lastDraw) < 500; } }

        internal static List<string> Resolve(Func<string, Type> type)
        {
            var miss = new List<string>();
            Func<string, Type> T = n => { var t = type(n); if (t == null) miss.Add("type " + n); return t; };
            var atmo = T("VRageRender.MyAtmosphereRenderer"); var rcT = T("VRage.Render11.RenderContext.MyRenderContext"); var stage = T("VRage.Render11.RenderContext.MyCommonStage");
            var gb = T("VRage.Render11.Resources.MyGBuffer"); var ds = T("VRage.Render11.Resources.IDepthStencil"); var srvB = T("VRage.Render11.Resources.ISrvBindable");
            var common = T("VRageRender.MyCommon"); var blends = T("VRage.Render11.Resources.MyBlendStateManager"); var depths = T("VRage.Render11.Resources.MyDepthStencilStateManager");
            var rasters = T("VRage.Render11.Resources.MyRasterizerStateManager"); var samplers = T("VRage.Render11.Resources.MySamplerStateManager");
            var compiler = T("VRageRender.MyShaderCompiler"); var profile = T("VRageRender.MyShaderProfile"); var render11 = T("VRageRender.MyRender11");
            if (miss.Count > 0) return miss;
            _atmoGBuffer = atmo.GetMethods(All).FirstOrDefault(x => x.Name == "RenderGBuffer" && x.GetParameters().Length == 1 && x.GetParameters()[0].ParameterType == rcT);
            _compile11 = compiler.GetMethods(All).FirstOrDefault(x => x.Name == "Compile" && x.GetParameters().Length == 11 && x.ReturnType == typeof(byte[]));
            _profileType = profile;
            _rcCtx = rcT.GetProperty("DeviceContext", All);
            _getVs = rcT.GetMethod("get_VertexShader", All); _getPs = rcT.GetMethod("get_PixelShader", All); _getAll = rcT.GetMethod("get_AllShaderStages", All);
            _setSrv = stage.GetMethods(All).FirstOrDefault(x => x.Name == "SetSrv" && x.GetParameters().Length == 2 && x.GetParameters()[0].ParameterType == typeof(int) && x.GetParameters()[1].ParameterType.Name == "ISrvBindable");
            _setSamplers = stage.GetMethods(All).FirstOrDefault(x => x.Name == "SetSamplers" && x.GetParameters().Length == 2 && x.GetParameters()[1].ParameterType.IsArray);
            var allT = _getAll != null ? _getAll.ReturnType : null;
            _setCb = allT == null ? null : allT.GetMethods(All).FirstOrDefault(x => x.Name == "SetConstantBuffer" && x.GetParameters().Length == 2 && x.GetParameters()[1].ParameterType.Name == "IConstantBuffer");
            _vsSet = _getVs == null ? null : _getVs.ReturnType.GetMethods(All).FirstOrDefault(x => x.Name == "Set" && x.GetParameters().Length == 1 && x.GetParameters()[0].ParameterType == typeof(VertexShader));
            _psSet = _getPs == null ? null : _getPs.ReturnType.GetMethods(All).FirstOrDefault(x => x.Name == "Set" && x.GetParameters().Length == 1 && x.GetParameters()[0].ParameterType == typeof(PixelShader));
            _setBlend = rcT.GetMethods(All).FirstOrDefault(x => x.Name == "SetBlendState" && x.GetParameters().Length == 2);
            _setDepth = rcT.GetMethods(All).FirstOrDefault(x => x.Name == "SetDepthStencilState" && x.GetParameters().Length == 2);
            _setRaster = rcT.GetMethods(All).FirstOrDefault(x => x.Name == "SetRasterizerState" && x.GetParameters().Length == 1);
            _setIl = rcT.GetMethods(All).FirstOrDefault(x => x.Name == "SetInputLayout" && x.GetParameters().Length == 1 && x.GetParameters()[0].ParameterType == typeof(InputLayout));
            _setTopo = rcT.GetMethods(All).FirstOrDefault(x => x.Name == "SetPrimitiveTopology" && x.GetParameters().Length == 1);
            _draw = rcT.GetMethods(All).FirstOrDefault(x => x.Name == "Draw" && x.GetParameters().Length == 2);
            // SetRtv(IRtvBindable): the target with NO depth target (SetRtv(dsv, rtv) would read dsv.Dsv of a null)
            _setRtv1 = rcT.GetMethods(All).FirstOrDefault(x => x.Name == "SetRtv" && x.GetParameters().Length == 1 && x.GetParameters()[0].ParameterType.Name == "IRtvBindable");
            _setRtvNull = rcT.GetMethod("SetRtvNull", All, null, Type.EmptyTypes, null);
            _screenVp = rcT.GetMethod("SetScreenViewport", All, null, Type.EmptyTypes, null);
            _frameCb = common.GetMethod("get_FrameConstants", All);
            _gbMain = gb.GetField("Main", All); _gbDepth = gb.GetMethod("get_DepthStencil", All); _gbLBuffer = gb.GetMethod("get_LBuffer", All);
            _dsSrv = ds.GetMethod("get_SrvDepth", All); _srvGet = srvB.GetMethod("get_Srv", All);
            _blendAdd = blends.GetField("BlendAdditive", All); _noDepth = depths.GetField("IgnoreDepthStencil", All);
            _nocull = rasters.GetField("NocullRasterizerState", All); _standardSamplers = samplers.GetField("StandardSamplers", All);
            _msaa = render11.GetMethod("get_MultisamplingEnabled", All);
            var named = new Dictionary<string, object>
            {
                { "MyAtmosphereRenderer.RenderGBuffer(rc)", _atmoGBuffer }, { "MyShaderCompiler.Compile(11)", _compile11 }, { "MyRenderContext.DeviceContext", _rcCtx },
                { "MyRenderContext.VertexShader", _getVs }, { "MyRenderContext.PixelShader", _getPs }, { "MyRenderContext.AllShaderStages", _getAll },
                { "MyCommonStage.SetSrv(int, ISrvBindable)", _setSrv }, { "MyCommonStage.SetSamplers(int, ISamplerState[])", _setSamplers },
                { "MyAllShaderStages.SetConstantBuffer(int, IConstantBuffer)", _setCb }, { "MyVertexStage.Set(VertexShader)", _vsSet }, { "MyPixelStage.Set(PixelShader)", _psSet },
                { "MyRenderContext.SetBlendState(2)", _setBlend }, { "MyRenderContext.SetDepthStencilState(2)", _setDepth }, { "MyRenderContext.SetRasterizerState", _setRaster },
                { "MyRenderContext.SetInputLayout(InputLayout)", _setIl }, { "MyRenderContext.SetPrimitiveTopology", _setTopo }, { "MyRenderContext.Draw(2)", _draw },
                { "MyRenderContext.SetRtv(IRtvBindable)", _setRtv1 }, { "MyRenderContext.SetRtvNull()", _setRtvNull }, { "MyRenderContext.SetScreenViewport()", _screenVp },
                { "MyCommon.FrameConstants", _frameCb }, { "MyGBuffer.Main", _gbMain }, { "MyGBuffer.DepthStencil", _gbDepth }, { "MyGBuffer.LBuffer", _gbLBuffer },
                { "IDepthStencil.SrvDepth", _dsSrv }, { "ISrvBindable.Srv", _srvGet }, { "MyBlendStateManager.BlendAdditive", _blendAdd },
                { "MyDepthStencilStateManager.IgnoreDepthStencil", _noDepth }, { "MyRasterizerStateManager.NocullRasterizerState", _nocull },
                { "MySamplerStateManager.StandardSamplers", _standardSamplers }, { "MyRender11.MultisamplingEnabled", _msaa },
            };
            foreach (var kv in named) if (kv.Value == null) miss.Add(kv.Key);
            return miss;
        }

        internal static void TryInit(Harmony h)
        {
            try
            {
                var miss = Resolve(n => AccessTools.TypeByName(n));
                if (miss.Count > 0) { Fault = "the game's renderer does not have: " + string.Join(", ", miss); Log.Line("sun: the disc and glare are OFF -- " + Fault); return; }
                // after Hopeless Water's prefix (Priority.First): its sea is in the depth by then
                h.Patch(_atmoGBuffer, prefix: new HarmonyMethod(typeof(SunRender).GetMethod("BeforeAtmosphere", All)) { priority = Priority.Low });
                Hooked = Harmony.GetPatchInfo(_atmoGBuffer) != null;
                Log.Line("sun: " + (Hooked ? "the disc, the corona and the glare are drawn before the atmosphere (a prefix on MyAtmosphereRenderer.RenderGBuffer)" : "the atmosphere hook did not attach"));
            }
            catch (Exception ex) { Fault = ex.Message; Log.Line("sun: the disc and glare are OFF -- " + ex); }
        }

        // ------------------------------------------------------------------ the frame
        static DxDevice _device; static VertexShader _vs; static PixelShader _ps; static DxBuffer _cb; static ShaderResourceView _image;
        static System.Threading.Tasks.Task<byte[][]> _job; static bool _tried; static string _shaderPath;
        internal static bool TestImage;                        // test/SunCheck binds its own image
        internal static readonly float[] Cb = new float[SunShader.CbFloats];
        static bool _first = true;

        static void BeforeAtmosphere(object __0)
        {
            object rc = __0;
            var s = SunGame.State;
            if (!Hooked || Fault != null || SunGame.Off || rc == null || s == null) return;
            if ((bool)_msaa.Invoke(null, null)) { if (_first) { _first = false; Log.Line("sun: multisampling is on -- the game's own disc and flare are kept"); } return; }
            DeviceContext ctx = null;
            try
            {
                if (!Ensure()) return;
                ctx = _rcCtx.GetValue(rc, null) as DeviceContext;
                if (ctx == null) throw new InvalidOperationException("the render context has no device context");
                object main = _gbMain.GetValue(null);
                object depth = _gbDepth.Invoke(main, null), lbuffer = _gbLBuffer.Invoke(main, null);
                var depthSrv = _srvGet.Invoke(_dsSrv.Invoke(depth, null), null) as ShaderResourceView;
                if (depthSrv == null) throw new InvalidOperationException("the scene's depth has no shader view");
                // the lit scene as the target, NO depth target (the depth is read as a texture)
                _screenVp.Invoke(rc, null);
                _setRtv1.Invoke(rc, new object[] { lbuffer });
                object vs = _getVs.Invoke(rc, null), ps = _getPs.Invoke(rc, null), all = _getAll.Invoke(rc, null);
                _setBlend.Invoke(rc, new object[] { _blendAdd.GetValue(null), null });
                _setDepth.Invoke(rc, new object[] { _noDepth.GetValue(null), 0 });
                _setRaster.Invoke(rc, new object[] { _nocull.GetValue(null) });
                _setIl.Invoke(rc, new object[] { null });
                _setTopo.Invoke(rc, new object[] { PrimitiveTopology.TriangleList });
                _vsSet.Invoke(vs, new object[] { _vs });
                _psSet.Invoke(ps, new object[] { _ps });
                _setCb.Invoke(all, new object[] { 0, _frameCb.Invoke(null, null) });
                object samplers = _standardSamplers.GetValue(null);
                _setSamplers.Invoke(ps, new object[] { 0, samplers });
                Fill(s);
                var box = ctx.MapSubresource(_cb, 0, MapMode.WriteDiscard, SharpDX.Direct3D11.MapFlags.None);
                Utilities.Write(box.DataPointer, Cb, 0, Cb.Length);
                ctx.UnmapSubresource(_cb, 0);
                ctx.VertexShader.SetConstantBuffer(SunShader.CbSlot, _cb); ctx.PixelShader.SetConstantBuffer(SunShader.CbSlot, _cb);
                ctx.VertexShader.SetShaderResource(SunShader.DepthSlot, depthSrv); ctx.PixelShader.SetShaderResource(SunShader.DepthSlot, depthSrv);
                ctx.PixelShader.SetShaderResource(SunShader.ImageSlot, _image);
                _draw.Invoke(rc, new object[] { 3, 0 });
                Draws++; _lastDraw = Environment.TickCount;
                if (_first) { _first = false; Log.Line("sun: the first frame drawn (disc " + (s.Visible * 100).ToString("0") + " % uncovered by the bodies" + (_image != null ? (SunImage.Mode == 2 ? ", the colour photograph on the disc" : ", the photosphere image on the disc") : ", the disc's limb darkening alone") + ")"); }
            }
            catch (Exception ex)
            {
                Failures++;
                if (Failures >= 3) { Fault = Describe(ex); Log.Line("sun: the disc and glare are OFF after 3 failures (the game's own come back) -- " + ex); }
                else Log.Line("sun: a frame failed -- " + Describe(ex));
            }
            finally
            {
                try
                {
                    if (ctx != null)
                    {
                        ctx.VertexShader.SetConstantBuffer(SunShader.CbSlot, null); ctx.PixelShader.SetConstantBuffer(SunShader.CbSlot, null);
                        ctx.VertexShader.SetShaderResource(SunShader.DepthSlot, null); ctx.PixelShader.SetShaderResource(SunShader.DepthSlot, null);
                        ctx.PixelShader.SetShaderResource(SunShader.ImageSlot, null);
                    }
                    _setRtvNull.Invoke(rc, null);
                }
                catch { }
            }
        }

        static void Put(int o, float x, float y, float z, float w) { Cb[o] = x; Cb[o + 1] = y; Cb[o + 2] = z; Cb[o + 3] = w; }

        /// <summary>The constant buffer from the frame's sun (SunShader's layout).</summary>
        internal static void Fill(SunState s)
        {
            Put(0, s.Sun.X, s.Sun.Y, s.Sun.Z, s.Alpha);
            var wt = SunGame.WaterT;   // under water: the direct beam left (2026-11-07)
            Put(4, s.Disc.X * wt.X, s.Disc.Y * wt.Y, s.Disc.Z * wt.Z, 1);
            Put(8, s.Glare.X * wt.X, s.Glare.Y * wt.Y, s.Glare.Z * wt.Z, s.Visible * SunGame.RockSeen);   // off the screen: the bodies AND the rock near the camera (2026-11-07)
            Put(12, s.Tau.X, s.Tau.Y, s.Tau.Z, s.InAir ? 1 : 0);
            Put(16, s.Up.X, s.Up.Y, s.Up.Z, 0);
            Put(20, s.TOut.X, s.TOut.Y, s.TOut.Z, s.CoronaBoost);
            double r1, r2, g1, g2, b1, b2, i1, i2;
            SunPhysics.LdCoefficients(SunPhysics.ChannelNm[0], out r1, out r2); SunPhysics.LdCoefficients(SunPhysics.ChannelNm[1], out g1, out g2);
            SunPhysics.LdCoefficients(SunPhysics.ChannelNm[2], out b1, out b2); SunPhysics.LdCoefficients(SunPhysics.ImageNm, out i1, out i2);
            Put(24, (float)r1, (float)r2, (float)g1, (float)g2);
            Put(28, (float)b1, (float)b2, (float)i1, (float)i2);
            Put(32, _image != null || TestImage ? SunImage.Mode : 0, 0, StreakCount, HaloDeg);
            Put(44, GlareCap, SunImage.Scale, SunImage.Extent, 0);
            Put(36, s.Frame1.X, s.Frame1.Y, s.Frame1.Z, 0);
            Put(40, s.Frame2.X, s.Frame2.Y, s.Frame2.Z, 0);
        }
        internal const float StreakCount = 180, HaloDeg = 3.0f;   // CHOSEN: the ciliary corona's streaks round the circle; the lenticular halo's radius at 549 nm (Simpson 1953: 3-4 degrees)
        /// <summary>CHOSEN: the glare's radiance is soft-capped at a quarter of the disc's (g / (1 + g / cap)): the screen cannot hold the
        /// real sun's range, so the glare is computed from a sky-relative brightness far from the sun and must not outshine the disc near it.</summary>
        internal const float GlareCap = 0.25f * SunGame.DiscLuminance;

        static bool Ensure()
        {
            if (_vs != null && _ps != null) return true;
            if (_tried) return false;
            if (_job != null)
            {
                if (!_job.IsCompleted) return false;
                _tried = true;
                byte[][] r;
                try { r = _job.Result; } catch (Exception ex) { Fault = "the shader compile threw: " + (ex.InnerException ?? ex).Message; Log.Line("sun: OFF -- " + Fault); return false; }
                if (r[0] == null || r[1] == null) return false;
                _vs = new VertexShader(_device, r[0]); _ps = new PixelShader(_device, r[1]);
                _cb = new DxBuffer(_device, new BufferDescription { SizeInBytes = Cb.Length * 4, Usage = ResourceUsage.Dynamic, BindFlags = BindFlags.ConstantBuffer, CpuAccessFlags = CpuAccessFlags.Write });
                _image = SunImage.Make(_device);
                Log.Line("sun: the shader compiled by the game's compiler (" + r[0].Length + " + " + r[1].Length + " B) -> " + _shaderPath + (_image != null ? "; the disc image is loaded (" + SunImage.Note + ")" : "; no disc image (" + SunImage.Note + ")"));
                return true;
            }
            var render11 = AccessTools.TypeByName("VRageRender.MyRender11");
            var prop = render11.GetProperty("DeviceInstance", All);
            _device = prop == null ? null : prop.GetValue(null, null) as DxDevice;
            if (_device == null) { Fault = "no device"; Log.Line("sun: OFF -- no Direct3D device found (MyRender11.DeviceInstance)"); return false; }
            string folder = Path.Combine(Log.Folder, "Shaders");
            Directory.CreateDirectory(folder);
            _shaderPath = Path.Combine(folder, "HopelessSun.hlsl");
            if (!File.Exists(_shaderPath) || File.ReadAllText(_shaderPath) != SunShader.Source) File.WriteAllText(_shaderPath, SunShader.Source);
            string path = _shaderPath;
            _job = System.Threading.Tasks.Task.Factory.StartNew(() => new[] { Compile(path, 0), Compile(path, 1) }, System.Threading.Tasks.TaskCreationOptions.LongRunning);
            Log.Line("sun: compiling its shader in the background");
            return false;
        }

        static byte[] Compile(string path, int profile)
        {
            var args = new object[] { path, new ShaderMacro[0], Enum.ToObject(_profileType, profile), Brand.Prefix + "/HopelessSun.hlsl", true, false, false, null, null, false, false };
            try
            {
                var bytes = (byte[])_compile11.Invoke(null, args);
                if (bytes == null) { Fault = "the shader did not compile (" + (profile == 0 ? "vertex" : "pixel") + ")"; Log.Line("sun: OFF -- " + Fault + ":\n" + (args[7] as string)); }
                return bytes;
            }
            catch (Exception ex)
            {
                Fault = "the shader did not compile (" + (profile == 0 ? "vertex" : "pixel") + ")";
                Log.Line("sun: OFF -- " + Fault + " -- " + Describe(ex) + (args[7] as string != null ? ":\n" + args[7] : ""));
                return null;
            }
        }

        static string Describe(Exception ex)
        {
            var inner = ex; while (inner is TargetInvocationException && inner.InnerException != null) inner = inner.InnerException;
            return ReferenceEquals(inner, ex) ? ex.Message : ex.Message + " -> " + inner.GetType().Name + ": " + inner.Message;
        }

        internal static string Status()
        {
            return Fault != null ? "the disc and glare OFF: " + Fault : !Hooked ? "not hooked" : _vs == null ? (_job != null && !_job.IsCompleted ? "compiling its shader" : "waiting for the renderer") : (Live ? "drawn (" + Draws + " frames)" : "not drawn lately (" + Draws + " frames so far)");
        }
    }
}
