using System;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Utils;
using VRageMath;

namespace HopelessFathom
{
    /// <summary>Client-side underwater ambience and transition sounds for Fathom water.</summary>
    public static class WaterAudio
    {
        public static bool Enabled = true;
        static readonly MySoundPair UnderwaterLoop = new MySoundPair("HopelessFathom_Underwater");
        static readonly MySoundPair SurfaceLoop = new MySoundPair("HopelessFathom_Surface");
        static readonly MySoundPair BubbleCue = new MySoundPair("HopelessFathom_Bubbles");
        static readonly MySoundPair SplashCue = new MySoundPair("HopelessFathom_Splash");
        static MyEntity3DSoundEmitter s_underwater;
        static MyEntity3DSoundEmitter s_surface;
        static MyEntity3DSoundEmitter s_bubbles;
        static MyEntity3DSoundEmitter s_splash;
        static readonly Random s_random = new Random();
        static double s_nextBubble;
        static double s_nextCheck;

        static double Now()
        {
            try { return MyAPIGateway.Session == null ? 0.0 : MyAPIGateway.Session.ElapsedPlayTime.TotalSeconds; }
            catch { return 0.0; }
        }

        static MyEntity3DSoundEmitter Emitter(ref MyEntity3DSoundEmitter emitter)
        {
            if (emitter == null) emitter = new MyEntity3DSoundEmitter(null);
            return emitter;
        }

        public static void Update()
        {
            if (!Enabled || MyAPIGateway.Session == null || MyAPIGateway.Utilities == null
                || MyAPIGateway.Utilities.IsDedicated)
            { Stop(); return; }

            double now = Now();
            if (now < s_nextCheck) return;
            s_nextCheck = now + 0.12;

            var camera = MyAPIGateway.Session.Camera;
            if (camera == null) { Stop(); return; }

            Vector3D position = camera.Position;
            double depth;
            try { depth = PlanetWater.DepthAt(position); }
            catch { depth = 0.0; }
            if (depth <= 0.0)
            {
                StopUnderwater();
                double altitude = (position - PlanetWater.Centre).Length() - PlanetWater.SeaRadius;
                if (altitude < 0.0 || altitude > 70.0) { StopSurface(); return; }
                var surface = Emitter(ref s_surface);
                if (!surface.IsPlaying) surface.PlaySound(SurfaceLoop, force2D: true);
                surface.VolumeMultiplier = (float)MathHelper.Clamp(0.34 * (1.0 - altitude / 70.0), 0.0, 0.34);
                return;
            }
            StopSurface();

            float volume = (float)MathHelper.Clamp(0.42 + depth / 250.0, 0.42, 0.78);
            var loop = Emitter(ref s_underwater);
            if (!loop.IsPlaying) loop.PlaySound(UnderwaterLoop, force2D: true);
            loop.VolumeMultiplier = volume;

            if (now >= s_nextBubble)
            {
                var bubbles = Emitter(ref s_bubbles);
                if (!bubbles.IsPlaying)
                {
                    Vector3D offset = new Vector3D(NextSigned(), NextSigned(), NextSigned());
                    if (offset.LengthSquared() < 1e-5) offset = Vector3D.Up;
                    offset.Normalize();
                    bubbles.SetPosition(position + offset * (2.0 + s_random.NextDouble() * 5.0));
                    bubbles.VolumeMultiplier = volume * 0.32f;
                    bubbles.PlaySound(BubbleCue);
                }
                s_nextBubble = now + 9.0 + s_random.NextDouble() * 13.0;
            }
        }

        static double NextSigned() { return s_random.NextDouble() * 2.0 - 1.0; }

        /// <summary>Play once at the waterline when the player enters with meaningful speed.</summary>
        public static void Splash(Vector3D position, double strength)
        {
            if (!Enabled || MyAPIGateway.Session == null || MyAPIGateway.Utilities == null
                || MyAPIGateway.Utilities.IsDedicated) return;
            var emitter = Emitter(ref s_splash);
            if (emitter.IsPlaying) return;
            emitter.SetPosition(position);
            emitter.VolumeMultiplier = (float)MathHelper.Clamp(0.28 + strength * 0.72, 0.0, 1.0);
            emitter.PlaySound(SplashCue);
        }

        static void Stop()
        {
            StopUnderwater();
            StopSurface();
        }

        static void StopUnderwater()
        {
            try { if (s_underwater != null && s_underwater.IsPlaying) s_underwater.StopSound(true, false); } catch { }
            try { if (s_bubbles != null && s_bubbles.IsPlaying) s_bubbles.StopSound(true, false); } catch { }
            s_nextBubble = 0.0;
        }

        static void StopSurface()
        {
            try { if (s_surface != null && s_surface.IsPlaying) s_surface.StopSound(true, false); } catch { }
        }

        public static string[] Command(string arg)
        {
            if (arg.Equals("on", StringComparison.OrdinalIgnoreCase)) Enabled = true;
            else if (arg.Equals("off", StringComparison.OrdinalIgnoreCase))
            { Enabled = false; Stop(); }
            else if (arg.Length != 0)
                return new string[] { "water audio: use /water audio [on|off]." };
            return new string[] { "water audio: " + (Enabled ? "ON" : "OFF")
                + " (underwater and shore ambience, bubbles, and entry splashes)." };
        }

        public static void Reset()
        {
            Stop();
            try { if (s_underwater != null) s_underwater.Cleanup(); } catch { }
            try { if (s_surface != null) s_surface.Cleanup(); } catch { }
            try { if (s_bubbles != null) s_bubbles.Cleanup(); } catch { }
            try { if (s_splash != null) s_splash.Cleanup(); } catch { }
            s_underwater = null;
            s_surface = null;
            s_bubbles = null;
            s_splash = null;
            s_nextCheck = 0.0;
        }
    }
}
