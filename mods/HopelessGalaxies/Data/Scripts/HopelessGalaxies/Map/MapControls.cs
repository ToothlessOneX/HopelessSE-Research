// THE GALAXY MAP'S TERMINAL CONTROLS.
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
using HopelessGalaxies.Core;

namespace HopelessGalaxies.Map
{
    public static class MapControls
    {
        const string Prefix = "HopelessGalaxies_";
        const long GroundKey = 100000;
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
                    if (s != null && s.ContentType == ContentType.SCRIPT && s.Script == MapScript.Id) return true;
                }
            }
            catch { }
            return false;
        }

        static MapOptions Read(IMyTerminalBlock b)
        {
            return MapOptions.Parse(b != null ? b.CustomData : null, MapHost.Stars != null ? MapHost.Stars.Count : 0);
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
            label.Label = MyStringId.GetOrCompute("Hopeless Galaxies Map"); label.Visible = IsMapBlock; s_controls.Add(label);

            // VIEW: Auto, Galaxy, Ground, then every discovered system. Keys are
            // small ints: 0 Auto, 1 Galaxy, 2+s system s, and GroundKey. A pinned
            // body (View=S12-p3) is Custom Data only; the list would be 750 long.
            var view = tc.CreateControl<IMyTerminalControlCombobox, IMyTerminalBlock>(Prefix + "view");
            view.Title = MyStringId.GetOrCompute("View");
            view.Tooltip = MyStringId.GetOrCompute("Auto follows the system you are in. Only systems you have discovered can be pinned.");
            view.Visible = IsMapBlock;
            view.ComboBoxContent = list =>
            {
                list.Add(new VRage.ModAPI.MyTerminalControlComboBoxItem { Key = 0, Value = MyStringId.GetOrCompute("Auto (current system)") });
                list.Add(new VRage.ModAPI.MyTerminalControlComboBoxItem { Key = 1, Value = MyStringId.GetOrCompute("Galaxy") });
                list.Add(new VRage.ModAPI.MyTerminalControlComboBoxItem { Key = GroundKey, Value = MyStringId.GetOrCompute("Ground (contour chart)") });
                var found = new List<int>(MapHost.Found.Systems); found.Sort();
                foreach (int s in found) list.Add(new VRage.ModAPI.MyTerminalControlComboBoxItem { Key = 2 + s, Value = MyStringId.GetOrCompute("S" + s) });
            };
            view.Getter = b => { var o = Read(b); return o.View == MapOptions.ViewAuto ? 0 : o.View == MapOptions.ViewGalaxy ? 1 : o.View == MapOptions.ViewGround ? GroundKey : 2 + o.View; };
            view.Setter = (b, k) => Write(b, "View", k == 0 ? "Auto" : k == 1 ? "Galaxy" : k == GroundKey ? "Ground" : "S" + (k - 2));
            s_controls.Add(view);

            var tilt = tc.CreateControl<IMyTerminalControlSlider, IMyTerminalBlock>(Prefix + "tilt");
            tilt.Title = MyStringId.GetOrCompute("Tilt");
            tilt.Tooltip = MyStringId.GetOrCompute("Degrees above the galactic plane. 90 looks straight down.");
            tilt.Visible = IsMapBlock; tilt.SetLimits(10, 90);
            tilt.Getter = b => (float)Read(b).TiltDeg;
            tilt.Setter = (b, v) => Write(b, "Tilt", MapOptions.F(Math.Round(v)));
            tilt.Writer = (b, sb) => sb.Append(Read(b).TiltDeg.ToString("0")).Append(" deg");
            s_controls.Add(tilt);

            var spin = tc.CreateControl<IMyTerminalControlSlider, IMyTerminalBlock>(Prefix + "spin");
            spin.Title = MyStringId.GetOrCompute("Galaxy spin");
            spin.Tooltip = MyStringId.GetOrCompute("How fast the galaxy view turns when nobody is touching the screen.");
            spin.Visible = IsMapBlock; spin.SetLimits(0, 20);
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

            var globe = tc.CreateControl<IMyTerminalControlCheckbox, IMyTerminalBlock>(Prefix + "globe");
            globe.Title = MyStringId.GetOrCompute("Shaded globes");
            globe.Tooltip = MyStringId.GetOrCompute("Off draws a visited planet as a contour chart instead of a picture.");
            globe.Visible = IsMapBlock;
            globe.Getter = b => !Read(b).GlobeContour;
            globe.Setter = (b, v) => Write(b, "Globe", v ? "Shaded" : "Contour");
            s_controls.Add(globe);
        }

        static void Moan(string what, Exception e)
        {
            if (s_moaned) return;
            s_moaned = true;
            MyLog.Default.WriteLineAndConsole("[HopelessGalaxies] galaxy map terminal controls: " + what + " failed once and was contained; Custom Data still sets every option. " + e.Message);
        }
    }
}
