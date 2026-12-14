// HOPELESSGATE: EVERY SYSTEM'S ADDRESS, WHICH PLANETS CARRY A GATE, AND THE CHAT THAT READS THEM.
//
// Addresses are built with the galaxy (same seed, same system numbering) and are all public from the start
// (owner, 2026-10-22). Gates stand on random planets of every system, home included (owner, 2026-10-22;
// Core/GatePlan.cs). Nothing here is stored: both are pure functions of the seed and the bodies.
//
// Not yet here: the gate structures themselves, dialling and travel (later stages). A multiplayer client
// has no galaxy seed until the settings are sent to it, so the chat says what is missing there.
//
// Chat:
//   /hg gate             the ten nearest gates: address, planet, distance (the main gate of a system marked *)
//   /hg gate all         every gate
//   /hg gate here        the system you are in, its address and its gates
//   /hg gate <address>   which gate an address reaches; 6 glyphs = the system's main gate, 7 = one planet's gate
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using VRageMath;
using HopelessGalaxies.Core;
using HopelessGalaxies.Map;

namespace HopelessGalaxies
{
    public static class Gates
    {
        public static GateNetwork Net { get; private set; }
        public static List<GateSite> Sites { get; private set; }
        static List<Star> s_stars;
        static List<Body> s_bodies;

        public static void Forget() { Net = null; Sites = null; s_stars = null; s_bodies = null; }

        /// <summary>Called by Galaxy.Build once the stars and bodies are final.</summary>
        public static void Build(ulong seed, List<Star> stars, List<Body> bodies, GatePlanSettings settings)
        {
            s_stars = stars; s_bodies = bodies;
            Net = GateNetwork.Build(seed, stars.Count);
            Sites = GatePlan.Build(seed, bodies, Net, i => GatePlan.KeyOf(bodies[i]), settings);
            int moons = 0; foreach (var g in Sites) if (bodies[g.Body].IsMoon) moons++;
            Log.Info("gates: " + Net.Count + " system addresses (home " + Net.Of(0) + "), " + Sites.Count + " planet gates ("
                     + moons + " on moons)" + (Net.Collisions > 0 ? ", " + Net.Collisions + " duplicate address draw(s) redrawn" : ""));
        }

        public static string SystemName(int s) { return s == 0 ? "Home" : "System " + s; }

        static double KmToStar(int s, Vector3D at)
        {
            var st = s_stars[s];
            return Vector3D.Distance(at, new Vector3D(st.X, st.Y, st.Z)) / 1000.0;
        }

        static double KmToBody(int b, Vector3D at)
        {
            var bd = s_bodies[b];
            return Math.Max(0.0, Vector3D.Distance(at, new Vector3D(bd.X, bd.Y, bd.Z)) - bd.Radius) / 1000.0;
        }

        public static double KmToPlanet(int body, Vector3D at) { return KmToBody(body, at); }
        public static string BodyName(int body) { return s_bodies != null && body >= 0 && body < s_bodies.Count ? (s_bodies[body].Name ?? "?") : "?"; }

        static string Line(GateSite g, Vector3D at)
        {
            var b = s_bodies[g.Body];
            return g.Address + (g.Main ? " *" : "  ") + " " + (b.Name ?? "?") + (b.IsMoon ? " (moon)" : "") + ", " + SystemName(g.System)
                   + ", " + KmToBody(g.Body, at).ToString("N0") + " km"
                   + (DialFor(g) != null ? ", standing" : PlanetGates.Failed(g.Key) != null ? ", cannot stand (" + PlanetGates.Failed(g.Key) + ")" : PlanetGates.Standing(g.Key) ? ", standing (its dial is starting)" : ", raised when its planet exists or when dialled");
        }

        /// <summary>The system whose reach (plus the map's discovery range) holds this point, or -1.</summary>
        public static int SystemAt(Vector3D at)
        {
            if (s_stars == null) return -1;
            int best = -1; double bestD = double.MaxValue;
            for (int s = 0; s < s_stars.Count; s++)
            {
                double reach = Spawner.ReachOf(s);
                if (s == 0 && Galaxy.Config != null) reach = Math.Max(reach, Galaxy.Config.HomeExtentKm * 1000.0);
                if (!(reach > 0)) continue;
                double d = KmToStar(s, at) * 1000.0;
                if (d <= reach + MapHost.BodyRange && d < bestD) { bestD = d; best = s; }
            }
            return best;
        }

        public static int NearestSystem(Vector3D at)
        {
            if (s_stars == null) return -1;
            int best = -1; double bd = double.MaxValue;
            for (int s = 0; s < s_stars.Count; s++) { double d = KmToStar(s, at); if (d < bd) { bd = d; best = s; } }
            return best;
        }

        /// <summary>The 7th glyphs already used in system s: its planet gates' (unless `me` is a planet gate) and other dials'.</summary>
        static HashSet<int> Taken(int s, GateDial me)
        {
            var t = new HashSet<int>();
            if (!(me != null && me.PlanetGate)) foreach (var site in Sites) if (site.System == s) t.Add(site.Suffix);
            foreach (var d in GateDial.All.Values) if (d != me && d.System == s && d.Suffix >= 0) t.Add(d.Suffix);
            return t;
        }

        public static bool SuffixFree(int s, int g, GateDial me)
        {
            if (Net == null || Sites == null) return false;
            return GatePlan.SuffixFree(Net.Of(s), g, Taken(s, me));
        }

        public static int FreeSuffix(int s, GateDial me)
        {
            if (Net == null || Sites == null) return -1;
            return GatePlan.FreeSuffix(Net.Of(s), Taken(s, me));
        }

        /// <summary>The dial standing for a planet site, or null.</summary>
        public static GateDial DialFor(GateSite site)
        {
            foreach (var d in GateDial.All.Values) if (d.PlanetGate && d.System == site.System && d.Suffix == site.Suffix) return d;
            return null;
        }

        /// <summary>The planet site of a system with this 7th glyph, or -1.</summary>
        static int SiteOf(int sys, int suffix)
        {
            for (int k = 0; k < Sites.Count; k++) if (Sites[k].System == sys && Sites[k].Suffix == suffix) return k;
            return -1;
        }

        /// <summary>
        /// The gate an address reaches. 7 glyphs: exactly that gate. 6 glyphs: the system's main planet gate,
        /// or its next planet gate if the main one could not stand, or else a built gate there.
        /// Either `gate` (a standing dial) or `site` (a planet gate still to be raised: its planet is not in the
        /// world yet, or it is but the gate is not up) comes back; neither, and the reason, when nothing can answer.
        /// </summary>
        public static string Resolve(GateAddress a, out GateDial gate, out int site)
        {
            gate = null; site = -1;
            if (Net == null || Sites == null) return "The galaxy is not built yet.";
            int sys = Net.SystemOf(a);
            if (sys < 0) return a + " reaches no system in this galaxy.";
            if (a.Count > GateAddress.Length)
            {
                int g = a[GateAddress.Length];
                foreach (var d in GateDial.All.Values) if (d.System == sys && d.Suffix == g) { gate = d; return null; }
                int k = SiteOf(sys, g);
                if (k < 0) return "No gate in " + SystemName(sys) + " has the glyph " + g.ToString("00") + " as its 7th.";
                string bad = PlanetGates.Failed(Sites[k].Key);
                if (bad != null) return "The gate on " + BodyName(Sites[k].Body) + " could not stand: " + bad + ".";
                site = k; return null;
            }
            // planet gates in order: the main one first
            var order = new List<int>();
            for (int k = 0; k < Sites.Count; k++) if (Sites[k].System == sys) { if (Sites[k].Main) order.Insert(0, k); else order.Add(k); }
            foreach (int k in order)
            {
                if (PlanetGates.Failed(Sites[k].Key) != null) continue;
                var d = DialFor(Sites[k]);
                if (d != null) { gate = d; return null; }
                site = k; return null;
            }
            GateDial low = null;
            foreach (var d in GateDial.All.Values) if (d.System == sys && d.Ring != null && (low == null || d.Suffix < low.Suffix)) low = d;
            gate = low;
            return gate == null ? "No gate can stand in " + SystemName(sys) + " (every planned one is under water) and nobody has built one." : null;
        }

        /// <summary>The text for one "/hg gate ..." command. `at` is where the asking player is.</summary>
        public static string Answer(string args, Vector3D at)
        {
            if (Net == null || Sites == null || s_stars == null)
                return Galaxy.Config == null
                    ? "Gate addresses come from the galaxy's settings, which only the server has for now. Multiplayer clients get them in a later stage."
                    : "The galaxy is not built yet; try again in a few seconds.";
            args = (args ?? "").Trim();
            if (args.Length == 0 || args.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                bool all = args.Length > 0;
                var order = new List<int>();
                for (int k = 0; k < Sites.Count; k++) order.Add(k);
                order.Sort((p, q) => KmToBody(Sites[p].Body, at).CompareTo(KmToBody(Sites[q].Body, at)));
                int n = all ? order.Count : Math.Min(10, order.Count);
                var sb = new StringBuilder();
                sb.Append(all ? "All " + Sites.Count + " gates, nearest first (* = its system's main gate, reached by the first 6 glyphs):"
                              : "The " + n + " nearest of " + Sites.Count + " gates (* = main gate; /hg gate all for every one):");
                for (int i = 0; i < n; i++) sb.Append("\n").Append(Line(Sites[order[i]], at));
                if (GateDial.All.Count > 0)
                {
                    sb.Append("\nBuilt gates:");
                    foreach (var d in GateDial.All.Values)
                        sb.Append("\n").Append(d.Address != null ? d.Address.ToString() : "(no address yet)").Append("  ").Append(d.Panel.CubeGrid.CustomName)
                          .Append(", ").Append(SystemName(d.System)).Append(", ").Append((Vector3D.Distance(at, d.Panel.GetPosition()) / 1000.0).ToString("N0")).Append(" km, ").Append(d.Status);
                }
                return sb.ToString();
            }
            if (args.Equals("here", StringComparison.OrdinalIgnoreCase))
            {
                int s = SystemAt(at);
                if (s < 0) return "You are between systems; the nearest gates are listed by /hg gate.";
                var sb = new StringBuilder("You are in " + SystemName(s) + ". Its address is " + Net.Of(s) + ". Its gates:");
                foreach (var g in Sites) if (g.System == s) sb.Append("\n").Append(Line(g, at));
                return sb.ToString();
            }
            string why;
            var a = GateAddress.Parse(args, out why);
            if (a == null) return "Not an address: " + why + ".";
            int sys = Net.SystemOf(a);
            if (sys < 0) return a + " reaches no system in this galaxy.";
            int k2 = GatePlan.Find(Sites, Net, a);
            if (k2 < 0) return a + " is " + SystemName(sys) + ", but no gate there has the glyph " + a[GateAddress.Length].ToString("00") + " as its 7th.";
            return a + " reaches " + Line(Sites[k2], at) + ".";
        }
    }
}
