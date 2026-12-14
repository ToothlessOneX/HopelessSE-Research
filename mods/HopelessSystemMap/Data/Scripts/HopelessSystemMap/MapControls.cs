// THE SYSTEM MAP'S TERMINAL CONTROLS.
//
// v2's technique (Integration/MapTerminalControls.cs): the controls are offered
// only to a block that has a screen running the map, through CustomControlGetter
// rather than AddControl -- so no other block's panel changes -- and every one of
// them reads and writes the block's Custom Data through MapOptions. The panel is
// a convenience over Custom Data, never a second store of the same setting.
//
// A failure here is contained and logged once: a control panel that throws does
// not build at all, and taking a player's whole terminal down to offer a map
// option would be a bad trade.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage.ModAPI;
using VRage.Utils;
using VRage.Game.GUI.TextPanel;
using HopelessSystemMap.Core;

namespace HopelessSystemMap
{
    public static class MapControls
    {
        const string Prefix = "HopelessSystemMap_";
        const long KeyAuto = 0, KeySystem = 1, KeyGround = 2, KeyBody = 100, KeyChart = 100000;
        static readonly List<IMyTerminalControl> s_controls = new List<IMyTerminalControl>();
        static bool s_created, s_hooked, s_moaned;

        /// <summary>From the game thread once a session exists; creates the controls once per process.</summary>
        public static void Ensure()
        {
            if (s_hooked || MyAPIGateway.TerminalControls == null) return;
            try
            {
                if (!s_created) { Create(); s_created = true; }
                MyAPIGateway.TerminalControls.CustomControlGetter += OnGetter;
                s_hooked = true;
            }
            catch (Exception e) { Moan("creating the map controls", e); s_hooked = true; }
        }

        public static void Unhook()
        {
            if (!s_hooked) return;
            try { if (MyAPIGateway.TerminalControls != null) MyAPIGateway.TerminalControls.CustomControlGetter -= OnGetter; } catch { }
            s_hooked = false;
        }

        static void OnGetter(IMyTerminalBlock block, List<IMyTerminalControl> controls)
        {
            try { if (block != null && controls != null && IsMapBlock(block)) controls.AddRange(s_controls); }
            catch (Exception e) { Moan("offering the map controls", e); }
        }

        static bool IsMapBlock(IMyTerminalBlock block)
        {
            try
            {
                var provider = block as Sandbox.ModAPI.Ingame.IMyTextSurfaceProvider;
                if (provider == null) return false;
                for (int i = 0; i < provider.SurfaceCount; i++)
                {
                    var s = provider.GetSurface(i);
                    if (s != null && s.ContentType == ContentType.SCRIPT && s.Script == SystemMapScript.Id) return true;
                }
            }
            catch { }
            return false;
        }

        static MapOptions Read(IMyTerminalBlock b)
        {
            return MapOptions.Parse(b != null ? b.CustomData : null);
        }

        static void Write(IMyTerminalBlock b, string key, string value)
        {
            if (b != null) b.CustomData = MapOptions.Set(b.CustomData, key, value);
        }

        static void Create()
        {
            var tc = MyAPIGateway.TerminalControls;

            var sep = tc.CreateControl<IMyTerminalControlSeparator, IMyTerminalBlock>(Prefix + "sep");
            sep.Visible = IsMapBlock; s_controls.Add(sep);

            var label = tc.CreateControl<IMyTerminalControlLabel, IMyTerminalBlock>(Prefix + "label");
            label.Label = MyStringId.GetOrCompute("Hopeless System Map"); label.Visible = IsMapBlock; s_controls.Add(label);

            // VIEW: Auto, System, Ground, then each body in the world, then each body's chart. The list is built
            // when the panel opens, so a planet spawned mid-session is in it. Keys index the model as it is then;
            // the Setter writes the body's NAME, so Custom Data stays meaningful after the model changes.
            var view = tc.CreateControl<IMyTerminalControlCombobox, IMyTerminalBlock>(Prefix + "view");
            view.Title = MyStringId.GetOrCompute("View");
            view.Tooltip = MyStringId.GetOrCompute("Auto: the whole system, and the ground when this screen is near it. A planet: it and its moons. Chart: its whole surface.");
            view.Visible = IsMapBlock;
            view.ComboBoxContent = list =>
            {
                list.Add(new VRage.ModAPI.MyTerminalControlComboBoxItem { Key = KeyAuto, Value = MyStringId.GetOrCompute("Auto") });
                list.Add(new VRage.ModAPI.MyTerminalControlComboBoxItem { Key = KeySystem, Value = MyStringId.GetOrCompute("Whole system") });
                list.Add(new VRage.ModAPI.MyTerminalControlComboBoxItem { Key = KeyGround, Value = MyStringId.GetOrCompute("Ground (contour chart)") });
                var m = SystemMapHost.Model;
                for (int i = 0; i < m.Bodies.Count; i++)
                    list.Add(new VRage.ModAPI.MyTerminalControlComboBoxItem { Key = KeyBody + i, Value = MyStringId.GetOrCompute(m.Bodies[i].Label) });
                for (int i = 0; i < m.Bodies.Count; i++)
                    list.Add(new VRage.ModAPI.MyTerminalControlComboBoxItem { Key = KeyChart + i, Value = MyStringId.GetOrCompute(m.Bodies[i].Label + " chart") });
            };
            view.Getter = b =>
            {
                var o = Read(b); var m = SystemMapHost.Model;
                if (o.View == ViewMode.System) return KeySystem;
                if (o.View == ViewMode.Ground) return KeyGround;
                int i = (o.View == ViewMode.Body || o.View == ViewMode.Chart) ? m.Find(o.BodyName) : -1;
                if (i >= 0) return (o.View == ViewMode.Chart ? KeyChart : KeyBody) + i;
                return KeyAuto;
            };
            view.Setter = (b, k) =>
            {
                var m = SystemMapHost.Model;
                string v = k == KeySystem ? "System" : k == KeyGround ? "Ground" : "Auto";
                if (k >= KeyChart && k - KeyChart < m.Bodies.Count) v = "Chart:" + m.Bodies[(int)(k - KeyChart)].Label;
                else if (k >= KeyBody && k < KeyChart && k - KeyBody < m.Bodies.Count) v = m.Bodies[(int)(k - KeyBody)].Label;
                Write(b, "View", v);
            };
            s_controls.Add(view);

            var tilt = tc.CreateControl<IMyTerminalControlSlider, IMyTerminalBlock>(Prefix + "tilt");
            tilt.Title = MyStringId.GetOrCompute("Tilt");
            tilt.Tooltip = MyStringId.GetOrCompute("Degrees above the system's plane. 90 looks straight down.");
            tilt.Visible = IsMapBlock; tilt.SetLimits(10, 90);
            tilt.Getter = b => (float)Read(b).TiltDeg;
            tilt.Setter = (b, v) => Write(b, "Tilt", MapOptions.F(Math.Round(v)));
            tilt.Writer = (b, sb) => sb.Append(Read(b).TiltDeg.ToString("0")).Append(" deg");
            s_controls.Add(tilt);

            var spin = tc.CreateControl<IMyTerminalControlSlider, IMyTerminalBlock>(Prefix + "spin");
            spin.Title = MyStringId.GetOrCompute("Spin");
            spin.Tooltip = MyStringId.GetOrCompute("How fast the map turns when nobody is touching the screen.");
            spin.Visible = IsMapBlock; spin.SetLimits(-20, 20);
            spin.Getter = b => (float)Read(b).SpinDeg;
            spin.Setter = (b, v) => Write(b, "Spin", MapOptions.F(Math.Round(v)));
            spin.Writer = (b, sb) => sb.Append(Read(b).SpinDeg.ToString("0")).Append(" deg/s");
            s_controls.Add(spin);

            var labels = tc.CreateControl<IMyTerminalControlSlider, IMyTerminalBlock>(Prefix + "labels");
            labels.Title = MyStringId.GetOrCompute("Labels");
            labels.Visible = IsMapBlock; labels.SetLimits(0, 3);
            labels.Getter = b => Read(b).Labels;
            labels.Setter = (b, v) => Write(b, "Labels", ((int)Math.Round(v)).ToString());
            labels.Writer = (b, sb) => { int l = Read(b).Labels; sb.Append(l == 0 ? "none" : l == 1 ? "few" : l == 2 ? "normal" : "many"); };
            s_controls.Add(labels);

        }

        static void Moan(string what, Exception e)
        {
            if (s_moaned) return;
            s_moaned = true;
            MyLog.Default.WriteLineAndConsole("[HopelessSystemMap] terminal controls: " + what + " failed once and was contained; Custom Data still sets every option. " + e.Message);
        }
    }
}
