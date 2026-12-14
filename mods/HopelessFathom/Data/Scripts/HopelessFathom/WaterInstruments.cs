using System;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRageMath;

namespace HopelessFathom
{
    /// <summary>Lightweight local depth and hydrostatic-pressure HUD.</summary>
    public static class WaterInstruments
    {
        public static bool Enabled = true;
        const double UpdateIntervalSeconds = 0.5;
        static double s_nextUpdate;
        static IMyHudNotification s_notice;
        static bool s_visible;
        static double s_lastDepth;
        static double s_lastPressureKPa;

        static double Now()
        {
            try { return MyAPIGateway.Session == null ? 0.0 : MyAPIGateway.Session.ElapsedPlayTime.TotalSeconds; }
            catch { return 0.0; }
        }

        public static void Update()
        {
            if (!Enabled || MyAPIGateway.Session == null || MyAPIGateway.Utilities == null
                || MyAPIGateway.Utilities.IsDedicated || !PlanetWater.Bound)
            { Hide(); return; }

            double now = Now();
            if (now < s_nextUpdate) return;
            s_nextUpdate = now + UpdateIntervalSeconds;

            var camera = MyAPIGateway.Session.Camera;
            if (camera == null) { Hide(); return; }
            Vector3D position = camera.Position;

            double depth;
            try { depth = PlanetWater.DepthAt(position); }
            catch { Hide(); return; }
            s_lastDepth = depth;
            if (!(depth > 0.0)) { s_lastPressureKPa = 0.0; Hide(); return; }

            double gravity = PlanetWater.GravityAt(position);
            double pressurePa = WaterPhysics.PressureAtGameDepth(WaterLiquids.At(position), depth,
                gravity, PlanetWater.BoundScale, PlanetWater.BoundVertical);
            s_lastPressureKPa = pressurePa / 1000.0;
            string pressure = double.IsNaN(pressurePa) || double.IsInfinity(pressurePa)
                ? "Water pressure: unavailable"
                : "Water pressure: " + s_lastPressureKPa.ToString("0.0") + " kPa (gauge)";
            string text = "FATHOM  |  UNDERWATER\n"
                + "Camera depth: " + depth.ToString("0.0") + " m\n"
                + pressure;

            try
            {
                if (s_notice == null)
                    s_notice = MyAPIGateway.Utilities.CreateNotification(text, 1200, "White");
                s_notice.Text = text;
                s_notice.AliveTime = 1200;
                s_notice.Show();
                s_visible = true;
            }
            catch { Hide(); }
        }

        public static string[] Command(string arg)
        {
            string value = (arg ?? "").Trim();
            if (value.Length == 0 || value.Equals("status", StringComparison.OrdinalIgnoreCase))
                return new[] { "water instruments: " + (Enabled ? "on" : "off")
                    + " | camera depth " + s_lastDepth.ToString("0.0") + " m"
                    + " | water pressure " + s_lastPressureKPa.ToString("0.0") + " kPa gauge" };
            if (value.Equals("on", StringComparison.OrdinalIgnoreCase))
            { Enabled = true; return new[] { "water instruments: on; depth and water-column pressure show while submerged." }; }
            if (value.Equals("off", StringComparison.OrdinalIgnoreCase))
            { Enabled = false; Hide(); return new[] { "water instruments: off." }; }
            return new[] { "use /water instruments [on|off|status]." };
        }

        static void Hide()
        {
            if (!s_visible) return;
            try { if (s_notice != null) s_notice.Hide(); } catch { }
            s_visible = false;
        }

        public static void Reset()
        {
            Hide();
            s_notice = null;
            s_nextUpdate = 0.0;
            s_visible = false;
            s_lastDepth = s_lastPressureKPa = 0.0;
        }
    }
}
