// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;

namespace HopelessMissile
{
    /// Terminal controls, toolbar actions and Programmable Block properties.
    /// Every control is shown only on Hopeless Missile Controller blocks.
    static class Terminal
    {
        static bool s_done;
        const string P = "HM.";

        static MissileController Get(IMyTerminalBlock b)
        {
            return b != null && b.GameLogic != null ? b.GameLogic.GetAs<MissileController>() : null;
        }
        static bool Ours(IMyTerminalBlock b) { return Get(b) != null; }

        /// Apply a change made by the local player.
        static void Change(IMyTerminalBlock b, Action<Settings> edit)
        {
            var c = Get(b); if (c == null) return;
            var s = Settings.Parse(c.S.Serialize());
            edit(s);
            c.ApplySettings(s, true);
            RefreshUi(b);
        }

        static void RefreshUi(IMyTerminalBlock b)
        {
            // re-evaluates Visible on all controls (no API call for that; toggling ShowInToolbarConfig is the usual trick)
            b.RefreshCustomInfo();
            var tb = b as IMyTerminalBlock;
            if (tb != null) { bool v = tb.ShowInToolbarConfig; tb.ShowInToolbarConfig = !v; tb.ShowInToolbarConfig = v; }
        }

        public static void Ensure()
        {
            if (s_done) return;
            s_done = true;
            var tc = MyAPIGateway.TerminalControls;

            Add(Separator("Sep0"));
            var lab = tc.CreateControl<IMyTerminalControlLabel, IMyUpgradeModule>(P + "Title");
            lab.Label = MyStringId.GetOrCompute("Missile Controller (Hopeless Engineering)");
            Add(lab);

            // --- mode ---
            var mode = tc.CreateControl<IMyTerminalControlCombobox, IMyUpgradeModule>(P + "Mode");
            mode.Title = MyStringId.GetOrCompute("Target mode");
            mode.Tooltip = MyStringId.GetOrCompute("Host target: use the target the host had at launch.\nGPS neighbourhood: find a target near a GPS point.");
            mode.ComboBoxContent = l =>
            {
                l.Add(new VRage.ModAPI.MyTerminalControlComboBoxItem { Key = 0, Value = MyStringId.GetOrCompute("Host target") });
                l.Add(new VRage.ModAPI.MyTerminalControlComboBoxItem { Key = 1, Value = MyStringId.GetOrCompute("GPS neighbourhood") });
            };
            mode.Getter = b => { var c = Get(b); return c != null ? (long)c.S.Mode : 0; };
            mode.Setter = (b, v) => Change(b, s => s.Mode = (TargetMode)MathHelper.Clamp((int)v, 0, 1));
            Add(mode);

            Add(Switch("HostToggle", "Capture host target", "At launch, take the host grid's current target (turret, custom turret, AI block or locked target).", s => s.UseHostTarget, (s, v) => s.UseHostTarget = v));
            Add(Switch("AutoLaunch", "Auto-launch on separation", "Start the flight when the missile separates from its host. When off, only the Launch action starts it.", s => s.AutoLaunch, (s, v) => s.AutoLaunch = v));

            // --- delays and guidance ---
            foreach (var key in new[] { "ClearDelay", "TrackDelay", "ArmDelay", "ArmDist", "FuseDist", "TermRange", "NavN", "MaxFlight" })
                Add(Slider(key, null));

            // --- GPS ---
            Add(Separator("SepGps"));
            var gps = tc.CreateControl<IMyTerminalControlTextbox, IMyUpgradeModule>(P + "Gps");
            gps.Title = MyStringId.GetOrCompute("GPS point");
            gps.Tooltip = MyStringId.GetOrCompute("Paste a GPS in the form GPS:name:x:y:z: . It is a search centre, not a target lock.");
            gps.Getter = b => { var c = Get(b); return new StringBuilder(c != null ? c.S.Gps : ""); };
            gps.Setter = (b, v) => Change(b, s => s.Gps = v.ToString());
            Add(gps);

            // --- launch / reset ---
            Add(Separator("SepAct"));
            var launch = tc.CreateControl<IMyTerminalControlButton, IMyUpgradeModule>(P + "LaunchBtn");
            launch.Title = MyStringId.GetOrCompute("Launch");
            launch.Tooltip = MyStringId.GetOrCompute("Capture the host target, then release the [Launch] blocks (or the missile's own links).");
            launch.Action = b => { var c = Get(b); if (c != null && MissileSession.Instance != null) MissileSession.Instance.RequestLaunch(c); };
            Add(launch);
            var reset = tc.CreateControl<IMyTerminalControlButton, IMyUpgradeModule>(P + "ResetBtn");
            reset.Title = MyStringId.GetOrCompute("Reset controller");
            reset.Tooltip = MyStringId.GetOrCompute("Return a finished controller to Idle so it can be used again.");
            reset.Action = b => { var c = Get(b); if (c != null && MissileSession.Instance != null) MissileSession.Instance.RequestReset(c); };
            Add(reset);

            // --- toolbar action ---
            var act = tc.CreateAction<IMyUpgradeModule>(P + "Launch");
            act.Name = new StringBuilder("Launch missile");
            act.Icon = @"Textures\GUI\Icons\Actions\Start.dds";
            act.Enabled = Ours;
            act.ValidForGroups = true;
            act.Action = b => { var c = Get(b); if (c != null && MissileSession.Instance != null) MissileSession.Instance.RequestLaunch(c); };
            act.Writer = (b, sb) => { var c = Get(b); sb.Append(c == null ? "" : c.InFlight ? "FLY" : c.Phase == Phase.Ready ? "RDY" : c.Phase.ToString().Substring(0, Math.Min(4, c.Phase.ToString().Length))); };
            tc.AddAction<IMyUpgradeModule>(act);

            // --- Programmable Block properties ---
            var pEnt = tc.CreateProperty<long, IMyUpgradeModule>(P + "HandoffEntity");
            pEnt.Visible = Ours; pEnt.Enabled = Ours; pEnt.SupportsMultipleBlocks = false;
            pEnt.Getter = b => { var c = Get(b); return c != null ? c.HandoffEntity : 0; };
            pEnt.Setter = (b, v) => { var c = Get(b); if (c != null) c.HandoffEntity = v; };
            tc.AddControl<IMyUpgradeModule>(pEnt);

            var pPos = tc.CreateProperty<Vector3D, IMyUpgradeModule>(P + "HandoffPos");
            pPos.Visible = Ours; pPos.Enabled = Ours; pPos.SupportsMultipleBlocks = false;
            pPos.Getter = b => { var c = Get(b); return c != null ? c.HandoffPos : Vector3D.Zero; };
            pPos.Setter = (b, v) => { var c = Get(b); if (c != null) c.HandoffPos = v; };
            tc.AddControl<IMyUpgradeModule>(pPos);

            var pStat = tc.CreateProperty<string, IMyUpgradeModule>(P + "Status");
            pStat.Visible = Ours; pStat.Enabled = Ours; pStat.SupportsMultipleBlocks = false;
            pStat.Getter = b => { var c = Get(b); return c != null ? c.StatusText : ""; };
            pStat.Setter = (b, v) => { };
            tc.AddControl<IMyUpgradeModule>(pStat);

            Credit.Log("terminal controls created");
        }

        static void Add(IMyTerminalControl c)
        {
            c.Visible = Ours;
            c.SupportsMultipleBlocks = true;
            MyAPIGateway.TerminalControls.AddControl<IMyUpgradeModule>(c);
        }

        static IMyTerminalControl Separator(string id)
        {
            return MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlSeparator, IMyUpgradeModule>(P + id);
        }

        static IMyTerminalControl Switch(string id, string title, string tip, Func<Settings, bool> get, Action<Settings, bool> set)
        {
            var c = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlOnOffSwitch, IMyUpgradeModule>(P + id);
            c.Title = MyStringId.GetOrCompute(title);
            c.Tooltip = MyStringId.GetOrCompute(tip);
            c.OnText = MyStringId.GetOrCompute("On");
            c.OffText = MyStringId.GetOrCompute("Off");
            c.Getter = b => { var m = Get(b); return m != null && get(m.S); };
            c.Setter = (b, v) => Change(b, s => set(s, v));
            return c;
        }

        static IMyTerminalControl Slider(string key, Func<IMyTerminalBlock, bool> visible)
        {
            int i = Settings.NumIndex(key);
            var d = Settings.Nums[i];
            var c = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlSlider, IMyUpgradeModule>(P + key);
            c.Title = MyStringId.GetOrCompute(d.Title);
            c.Tooltip = MyStringId.GetOrCompute(d.Tooltip + "\nDefault " + d.Def + " " + d.Unit + ", range " + d.Min + " to " + d.Max + ".");
            c.SetLimits(d.Min, d.Max);
            c.Getter = b => { var m = Get(b); return m != null ? m.S.Num[i] : d.Def; };
            c.Setter = (b, v) => Change(b, s => s.Num[i] = MathHelper.Clamp(v, d.Min, d.Max));
            c.Writer = (b, sb) => { var m = Get(b); float v = m != null ? m.S.Num[i] : d.Def; sb.Append(v.ToString(v >= 100 ? "0" : "0.0#")).Append(' ').Append(d.Unit); };
            if (visible != null) c.Visible = b => Ours(b) && visible(b);
            return c;
        }
    }
}
