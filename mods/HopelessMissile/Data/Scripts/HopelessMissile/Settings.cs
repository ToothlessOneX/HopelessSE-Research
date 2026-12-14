// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using VRageMath;

namespace HopelessMissile
{
    public enum TargetMode { HostTarget = 0, GpsNeighbourhood = 1 }
    public enum Priority { ClosestToPoint = 0, ClosestToMissile = 1, Largest = 2, Fastest = 3 }
    public enum Fallback { StrikePoint = 0, SearchThenStrike = 1, SearchThenSelfDestruct = 2, SearchThenDisarm = 3 }
    public enum PostDeploy { ContinueToTarget = 0, SelfDestruct = 1, Disarm = 2 }
    public enum DeployRef { Target = 0, GpsPoint = 1 }
    /// Like the vanilla turret's subsystem targeting.
    public enum AimAt { Center = 0, Weapons = 1, Propulsion = 2, Power = 3 }

    /// One numeric setting: key, default, min, max. The table drives storage,
    /// validation and the terminal sliders, so the three can never disagree.
    public class NumDef
    {
        public string Key, Title, Tooltip, Unit;
        public float Def, Min, Max;
        public bool LargeOnly;
        public NumDef(string key, string title, string unit, float def, float min, float max, string tip)
        { Key = key; Title = title; Unit = unit; Def = def; Min = min; Max = max; Tooltip = tip; }
    }

    public class Settings
    {
        // ---- numeric settings (seconds, metres, m/s, rpm) ----
        public static readonly NumDef[] Nums = new NumDef[]
        {
            new NumDef("ClearDelay", "Launch clearance delay", "s", 1.5f, 0f, 10f, "Seconds of straight, unsteered thrust after launch."),
            new NumDef("TrackDelay", "Tracking delay", "s", 1.0f, 0f, 30f, "Seconds after launch before guidance starts. Guidance starts at max(clearance, tracking)."),
            new NumDef("ArmDelay", "Arming delay", "s", 3.0f, 0f, 60f, "Seconds after launch before the warheads can arm. Independent of guidance."),
            new NumDef("ArmDist", "Arming safe distance", "m", 50f, 0f, 2000f, "The warheads also stay safe until the missile is this far from the host."),
            new NumDef("FuseDist", "Proximity fuse", "m", 6f, 1f, 100f, "Detonate when the target is this close (armed only)."),
            new NumDef("TermRange", "Terminal range", "m", 800f, 50f, 5000f, "Inside this distance guidance uses the terminal navigation constant."),
            new NumDef("NavN", "Navigation constant", "", 4f, 2f, 8f, "Proportional navigation gain N."),
            new NumDef("MaxFlight", "Max flight time", "s", 180f, 10f, 1200f, "After this time the missile self-destructs if armed, else it goes inert."),
            new NumDef("Radius", "Search radius", "m", 1000f, 50f, 20000f, "GPS mode: targets are searched inside this sphere around the GPS point."),
            new NumDef("SearchTime", "Search time", "s", 30f, 0f, 300f, "GPS mode fallback: seconds of search pattern before the fallback action."),
            // cluster
            new NumDef("DeployTgo", "Deploy at time-to-go", "s", 4f, 0.5f, 60f, "Cluster: release when time-to-go to the reference point falls to this."),
            new NumDef("SpinTgo", "Spin-up at time-to-go", "s", 6f, 0.5f, 60f, "Cluster: start spinning when time-to-go falls to this."),
            new NumDef("SpinRate", "Spin rate", "rpm", 30f, 0f, 300f, "Cluster: roll rate during deployment, revolutions per minute."),
            new NumDef("SubCount", "Submunitions to release", "", 0f, 0f, 64f, "Cluster: 0 = all tagged [Cluster] release blocks."),
            new NumDef("Interval", "Release interval", "s", 0.2f, 0f, 5f, "Cluster: seconds between releases in sequential pattern."),
            new NumDef("SubSafety", "Submunition safety delay", "s", 1.0f, 0f, 30f, "Cluster: seconds after release before submunition warheads arm."),
            new NumDef("TermNav", "Terminal navigation constant", "", 3f, 2f, 8f, "Gain N inside terminal range. Lower than cruise: close in, a high N over-steers faster than the gyros can turn (measured: N 3 from 800 m hit every reachable target)."),
            new NumDef("TouchRange", "Touch reach", "m", 10f, 2f, 50f, "How far from your head you can touch the controller screen. The aim is a ray: no angle limit."),
        };
        public static readonly int TouchIndex = NumIndex("TouchRange");

        public static int NumIndex(string key)
        {
            for (int i = 0; i < Nums.Length; i++) if (Nums[i].Key == key) return i;
            return -1;
        }

        public float[] Num = new float[Nums.Length];
        public TargetMode Mode = TargetMode.HostTarget;
        public bool UseHostTarget = true;   // host toggle: capture the host's target at launch
        public bool AutoLaunch = true;      // detect separation automatically
        public string Gps = "";
        public Priority Prio = Priority.ClosestToPoint;
        public Fallback Fall = Fallback.StrikePoint;
        public bool ClusterOn = true;       // acts only when [Cluster] blocks exist
        public bool SpinCcw = false;
        public bool Sequential = true;
        public DeployRef DepRef = DeployRef.Target;
        public PostDeploy Post = PostDeploy.ContinueToTarget;
        public AimAt Aim = AimAt.Center;
        public bool FriendlyGuard = true;   // refuse a launch whose way out crosses a friendly grid or player
        public FireAccess Access = FireAccess.BlockAccess;
        public int Theme = 0;               // screen colours: 0 blue, 1 amber, 2 green, 3 night (red)
        public bool Training = false;       // warheads never arm; a pass within fuse range scores a training hit

        public Settings() { for (int i = 0; i < Nums.Length; i++) Num[i] = Nums[i].Def; }

        public float this[string key]
        {
            get { return Num[NumIndex(key)]; }
            set { int i = NumIndex(key); Num[i] = MathHelper.Clamp(value, Nums[i].Min, Nums[i].Max); }
        }

        public float ClearDelay { get { return Num[0]; } }
        public float TrackDelay { get { return Num[1]; } }
        public float ArmDelay { get { return Num[2]; } }
        public float ArmDist { get { return Num[3]; } }
        public float FuseDist { get { return Num[4]; } }
        public float TermRange { get { return Num[5]; } }
        public float NavN { get { return Num[6]; } }
        public float MaxFlight { get { return Num[7]; } }
        public float Radius { get { return Num[8]; } }
        public float SearchTime { get { return Num[9]; } }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Settings version 2: SpinRate is in rpm (version 1 saved it in rad/s).</summary>
        public const int Version = 2;
        public const double RpmToRadPerSec = Math.PI / 30.0;      // 1 rpm = 2 pi rad / 60 s

        /// <summary>The roll rate in rad/s, for the controller.</summary>
        public double SpinRadPerSec { get { return this["SpinRate"] * RpmToRadPerSec; } }

        public string Serialize()
        {
            var sb = new StringBuilder();
            sb.Append("v=").Append(Version).Append(';');
            for (int i = 0; i < Nums.Length; i++) sb.Append(Nums[i].Key).Append('=').Append(Num[i].ToString("R", Inv)).Append(';');
            sb.Append("Mode=").Append((int)Mode).Append(';');
            sb.Append("Host=").Append(UseHostTarget ? 1 : 0).Append(';');
            sb.Append("Auto=").Append(AutoLaunch ? 1 : 0).Append(';');
            sb.Append("Prio=").Append((int)Prio).Append(';');
            sb.Append("Fall=").Append((int)Fall).Append(';');
            sb.Append("Cl=").Append(ClusterOn ? 1 : 0).Append(';');
            sb.Append("Ccw=").Append(SpinCcw ? 1 : 0).Append(';');
            sb.Append("Seq=").Append(Sequential ? 1 : 0).Append(';');
            sb.Append("DRef=").Append((int)DepRef).Append(';');
            sb.Append("Post=").Append((int)Post).Append(';');
            sb.Append("Aim=").Append((int)Aim).Append(';');
            sb.Append("FG=").Append(FriendlyGuard ? 1 : 0).Append(';');
            sb.Append("FA=").Append((int)Access).Append(';');
            sb.Append("Th=").Append(Theme).Append(';');
            sb.Append("Tr=").Append(Training ? 1 : 0).Append(';');
            // GPS last: it may contain ';' only if the player typed one; we strip them.
            sb.Append("Gps=").Append((Gps ?? "").Replace(";", "").Replace("\n", " "));
            return sb.ToString();
        }

        public static Settings Parse(string s)
        {
            var st = new Settings();
            if (string.IsNullOrEmpty(s)) return st;
            int gi = s.IndexOf("Gps=");
            if (gi >= 0) { st.Gps = s.Substring(gi + 4); s = s.Substring(0, gi); }
            // Version: blocks saved before 2 hold SpinRate in rad/s.
            int ver = 1;
            foreach (var part in s.Split(';')) if (part.StartsWith("v=")) { int pv; if (int.TryParse(part.Substring(2), NumberStyles.Integer, Inv, out pv)) ver = pv; }
            foreach (var part in s.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string k = part.Substring(0, eq), v = part.Substring(eq + 1);
                int ni = NumIndex(k);
                float f;
                if (ni >= 0)
                {
                    if (float.TryParse(v, NumberStyles.Float, Inv, out f))
                    {
                        if (k == "SpinRate" && ver < 2) f = (float)(f / RpmToRadPerSec);   // rad/s -> rpm, same spin as before
                        st.Num[ni] = MathHelper.Clamp(f, Nums[ni].Min, Nums[ni].Max);
                    }
                    continue;
                }
                int n; if (!int.TryParse(v, NumberStyles.Integer, Inv, out n)) continue;
                switch (k)
                {
                    case "Mode": st.Mode = (TargetMode)MathHelper.Clamp(n, 0, 1); break;
                    case "Host": st.UseHostTarget = n != 0; break;
                    case "Auto": st.AutoLaunch = n != 0; break;
                    case "Prio": st.Prio = (Priority)MathHelper.Clamp(n, 0, 3); break;
                    case "Fall": st.Fall = (Fallback)MathHelper.Clamp(n, 0, 3); break;
                    case "Cl": st.ClusterOn = n != 0; break;
                    case "Ccw": st.SpinCcw = n != 0; break;
                    case "Seq": st.Sequential = n != 0; break;
                    case "DRef": st.DepRef = (DeployRef)MathHelper.Clamp(n, 0, 1); break;
                    case "Post": st.Post = (PostDeploy)MathHelper.Clamp(n, 0, 2); break;
                    case "Aim": st.Aim = (AimAt)MathHelper.Clamp(n, 0, 3); break;
                    case "FG": st.FriendlyGuard = n != 0; break;
                    case "FA": st.Access = (FireAccess)MathHelper.Clamp(n, 0, 2); break;
                    case "Th": st.Theme = MathHelper.Clamp(n, 0, 3); break;
                    case "Tr": st.Training = n != 0; break;
                }
            }
            return st;
        }

        /// Parse "GPS:name:x:y:z:" (extra fields such as colour are ignored).
        public static bool TryParseGps(string s, out Vector3D p, out string name)
        {
            p = Vector3D.Zero; name = "";
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim();
            int i = s.IndexOf("GPS:", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return false;
            var f = s.Substring(i + 4).Split(':');
            if (f.Length < 4) return false;
            double x, y, z;
            if (!double.TryParse(f[1], NumberStyles.Float, Inv, out x)) return false;
            if (!double.TryParse(f[2], NumberStyles.Float, Inv, out y)) return false;
            if (!double.TryParse(f[3], NumberStyles.Float, Inv, out z)) return false;
            name = f[0]; p = new Vector3D(x, y, z);
            return true;
        }

        /// Problems that stop the controller from arming for launch. Empty = valid.
        public List<string> Problems()
        {
            var l = new List<string>();
            Vector3D p; string n;
            if (Mode == TargetMode.GpsNeighbourhood && !TryParseGps(Gps, out p, out n))
                l.Add("GPS mode needs a GPS point (GPS:name:x:y:z:).");
            if (Num[4] * 2 > Num[3] && Num[3] > 0)
                l.Add("Note: fuse distance is more than half the arming distance.");
            if (ClusterOn)
            {
                if (this["SpinTgo"] < this["DeployTgo"]) l.Add("Cluster: spin-up time-to-go must be >= deploy time-to-go.");
                if (DepRef == DeployRef.GpsPoint && !TryParseGps(Gps, out p, out n)) l.Add("Cluster: deploy reference is GPS but no GPS point is set.");
            }
            return l;
        }

        public bool Blocking(List<string> problems)
        {
            foreach (var s in problems) if (!s.StartsWith("Note:")) return true;
            return false;
        }
    }
}
