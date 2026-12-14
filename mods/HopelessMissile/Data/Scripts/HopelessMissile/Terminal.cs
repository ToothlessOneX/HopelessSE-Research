// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage.ModAPI;
using VRage.Game.ModAPI;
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
            b.RefreshCustomInfo();     // detailed info shows state and invalid settings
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
            foreach (var key in new[] { "ClearDelay", "TrackDelay", "ArmDelay", "ArmDist", "FuseDist", "TermRange", "NavN", "TermNav", "MaxFlight", "TouchRange" })
                Add(Slider(key));

            // --- GPS ---
            Add(Separator("SepGps"));
            var gps = tc.CreateControl<IMyTerminalControlTextbox, IMyUpgradeModule>(P + "Gps");
            gps.Title = MyStringId.GetOrCompute("GPS point");
            gps.Tooltip = MyStringId.GetOrCompute("Paste a GPS in the form GPS:name:x:y:z: . It is a search centre, not a target lock.");
            gps.Getter = b => { var c = Get(b); return new StringBuilder(c != null ? c.S.Gps : ""); };
            gps.Setter = (b, v) => Change(b, s => s.Gps = v.ToString());
            Add(gps);
            Add(Slider("Radius"));
            Add(Combo("Priority", "Target priority", "Which target to choose inside the search sphere.",
                new[] { "Closest to GPS point", "Closest to missile", "Largest", "Fastest" }, st => (long)st.Prio, (st, v) => st.Prio = (Priority)MathHelper.Clamp((int)v, 0, 3)));
            Add(Combo("Fallback", "If nothing is found", "Used when the search finds no enemy, and after a lost target.",
                new[] { "Strike the GPS point", "Search, then strike", "Search, then self-destruct", "Search, then disarm" }, st => (long)st.Fall, (st, v) => st.Fall = (Fallback)MathHelper.Clamp((int)v, 0, 3)));
            Add(Slider("SearchTime"));
            Add(Combo("Aim", "Aim at", "Which part of the target grid to hit, like the vanilla turret's subsystem targeting. The nearest working block of that kind; the centre when there is none.",
                new[] { "Centre", "Weapons", "Propulsion", "Power" }, st => (long)st.Aim, (st, v) => st.Aim = (AimAt)MathHelper.Clamp((int)v, 0, 3)));

            // --- cluster ---
            Add(Separator("SepCl"));
            Add(Switch("Cluster", "Cluster deployment", "Release the blocks named [Cluster] near the target. Does nothing when no block has the tag.", st => st.ClusterOn, (st, v) => st.ClusterOn = v));
            Add(Combo("DeployRef", "Deploy reference", "Time-to-go is measured to this point.", new[] { "Target", "GPS point" }, st => (long)st.DepRef, (st, v) => st.DepRef = (DeployRef)MathHelper.Clamp((int)v, 0, 1)));
            foreach (var key in new[] { "SpinTgo", "DeployTgo", "SpinRate", "SubCount", "Interval", "SubSafety" }) Add(Slider(key));
            Add(Switch("SpinDir", "Spin direction", "Roll direction during deployment.", st => st.SpinCcw, (st, v) => st.SpinCcw = v, "Left", "Right"));
            Add(Switch("Pattern", "Release pattern", "Sequential uses the release interval; simultaneous releases all at once.", st => st.Sequential, (st, v) => st.Sequential = v, "Seq.", "All"));
            Add(Combo("Post", "After deployment", "What the carrier does after the last release.", new[] { "Continue to target", "Self-destruct", "Disarm" }, st => (long)st.Post, (st, v) => st.Post = (PostDeploy)MathHelper.Clamp((int)v, 0, 2)));

            // --- safety and permission ---
            Add(Separator("SepSafe"));
            Add(Switch("Guard", "Friendly-fire guard", "Refuse a launch command when a friendly grid or player is within 400 m ahead of the nose or on the line to the target (up to 3 km). The launch ship itself is not checked.", st => st.FriendlyGuard, (st, v) => st.FriendlyGuard = v));
            Add(Combo("Access", "Who may fire", "Block access: anyone with access to this block. Owner only / Faction only: also guards the settings. Only the owner can change this.",
                new[] { "Block access", "Owner only", "Faction only" }, st => (long)st.Access, (st, v) => st.Access = (FireAccess)MathHelper.Clamp((int)v, 0, 2)));
            var test = tc.CreateControl<IMyTerminalControlButton, IMyUpgradeModule>(P + "SelfTestBtn");
            test.Title = MyStringId.GetOrCompute("Self-test");
            test.Tooltip = MyStringId.GetOrCompute("Check every thruster, gyro, warhead, camera, tank and battery of this missile. Nothing moves and nothing arms. The result shows on the screen and in the log.");
            test.Action = b => { var c = Get(b); if (c != null && MissileSession.Instance != null) MissileSession.Instance.RequestSelfTest(c); };
            Add(test);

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

            // --- TV guidance: view the next flying missile's camera, from any cockpit / remote / seat ---
            var cam = tc.CreateAction<IMyShipController>(P + "MissileCam");
            cam.Name = new StringBuilder("Missile camera (TV)");
            cam.Icon = @"Textures\GUI\Icons\Actions\Start.dds";
            cam.ValidForGroups = false;
            cam.Action = b => OperatorClient.CycleCamera();
            cam.Writer = (b, sb) => sb.Append("TV");
            tc.AddAction<IMyShipController>(cam);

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

            // --- more for scripts: read-only state, and actions ---
            ReadOnly<string>("RangeEst", c => c.Hud.RangeText);
            ReadOnly<string>("Phase", c => c.Hud.State);
            ReadOnly<string>("Notice", c => c.Hud.Notice);
            ReadOnly<bool>("Ready", c => c.Hud.Ready && c.Hud.State == "Ready");
            ReadOnly<bool>("Riding", c => c.Hud.State == "Riding");
            ReadOnly<string>("LastEvent", c => { var g = new List<IMyCubeGrid>(); MyAPIGateway.GridGroups.GetGroup(c.Block.CubeGrid, GridLinkTypeEnum.Physical, g); var ids = new List<long>(); foreach (var x in g) ids.Add(x.EntityId); return Board.Get(Board.Event, ids) ?? ""; });
            ReadOnly<float>("RearmProgress", c => { int left; return Rearm.Progress(c.Block.CubeGrid, out left); });
            Action("Reset", "Reset controller", c => MissileSession.Instance.RequestReset(c));
            Action("SelfTest", "Self-test", c => MissileSession.Instance.RequestSelfTest(c));
            Action("Retarget", "New target (from the launch ship)", c => MissileSession.Instance.RequestRetarget(c));

            Credit.Log("terminal controls created");
        }

        static void ReadOnly<T>(string id, Func<MissileController, T> get)
        {
            var p = MyAPIGateway.TerminalControls.CreateProperty<T, IMyUpgradeModule>(P + id);
            p.Visible = Ours; p.Enabled = Ours; p.SupportsMultipleBlocks = false;
            p.Getter = b => { var c = Get(b); return c != null ? get(c) : default(T); };
            p.Setter = (b, v) => { };
            MyAPIGateway.TerminalControls.AddControl<IMyUpgradeModule>(p);
        }

        static void Action(string id, string name, Action<MissileController> run)
        {
            var a = MyAPIGateway.TerminalControls.CreateAction<IMyUpgradeModule>(P + id);
            a.Name = new StringBuilder(name);
            a.Icon = @"Textures\GUI\Icons\Actions\Reset.dds";
            a.Enabled = Ours; a.ValidForGroups = true;
            a.Action = b => { var c = Get(b); if (c != null && MissileSession.Instance != null) run(c); };
            MyAPIGateway.TerminalControls.AddAction<IMyUpgradeModule>(a);
        }

        static void Add(IMyTerminalControl c, Func<IMyTerminalBlock, bool> vis = null)
        {
            if (vis == null) c.Visible = Ours; else c.Visible = b => Ours(b) && vis(b);
            c.SupportsMultipleBlocks = true;
            MyAPIGateway.TerminalControls.AddControl<IMyUpgradeModule>(c);
        }

        static IMyTerminalControl Separator(string id)
        {
            return MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlSeparator, IMyUpgradeModule>(P + id);
        }

        static IMyTerminalControl Switch(string id, string title, string tip, Func<Settings, bool> get, Action<Settings, bool> set, string on = "On", string off = "Off")
        {
            var c = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlOnOffSwitch, IMyUpgradeModule>(P + id);
            c.Title = MyStringId.GetOrCompute(title);
            c.Tooltip = MyStringId.GetOrCompute(tip);
            c.OnText = MyStringId.GetOrCompute(on);
            c.OffText = MyStringId.GetOrCompute(off);
            c.Getter = b => { var m = Get(b); return m != null && get(m.S); };
            c.Setter = (b, v) => Change(b, s => set(s, v));
            return c;
        }

        static IMyTerminalControl Combo(string id, string title, string tip, string[] items, Func<Settings, long> get, Action<Settings, long> set)
        {
            var c = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlCombobox, IMyUpgradeModule>(P + id);
            c.Title = MyStringId.GetOrCompute(title);
            c.Tooltip = MyStringId.GetOrCompute(tip);
            c.ComboBoxContent = l => { for (int i = 0; i < items.Length; i++) l.Add(new VRage.ModAPI.MyTerminalControlComboBoxItem { Key = i, Value = MyStringId.GetOrCompute(items[i]) }); };
            c.Getter = b => { var m = Get(b); return m != null ? get(m.S) : 0; };
            c.Setter = (b, v) => Change(b, st => set(st, v));
            return c;
        }

        static IMyTerminalControl Slider(string key)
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
            return c;
        }
    }
}
