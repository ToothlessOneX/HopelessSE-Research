// A SYSTEM FREEZES THE MOMENT A PLAYER REACHES IT.
//
// The galaxy is regenerated from the seed on every load, which is fine for systems nobody has been to -- and
// wrong for one that has planets standing in it. A generator change (a mod update, a new setting) would move
// the bodies the catalogue believes in away from the planets the save contains: measured on 2026-10-05, ONE
// moon-sizing fix moved 394 of 512 bodies, the furthest by 7,472 km. So when a player reaches a system its
// star and every body are written down, and from then on the stored copy is the system and the generator's
// opinion of it is ignored. Storage grows with where players have been, not with the size of the galaxy.
//
// RULES CARRIED FROM ProceduralSystems v2, word for word where they were written down:
//   "Do NOT silently regenerate -- that would move planets in an existing save. Refuse and let the player
//    decide." Unreadable text, a parse failure, or a format from a NEWER build all REFUSE: the caller
//    switches the generated galaxy off for the session and says why, and must not save over the file.
//   A seed mismatch is the ONE safe discard: the player reseeded on purpose.
//   Parent indices are stored SYSTEM-LOCAL. A galaxy-wide index means nothing once the body count of any
//   earlier system changes; a moon whose parent points at the wrong body orbits a stranger.
//
// FORMAT: plain text, one record per line, invariant culture, doubles round-trip ("R"), so it survives a
// version change and can be read by a person. Pure: the harness checks every rule above.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HopelessGalaxies.Core
{
    public sealed class StoredSystem
    {
        public Star Star;
        public readonly List<Body> Bodies = new List<Body>();     // Parent is SYSTEM-LOCAL here
        public readonly List<Feature> Features = new List<Feature>(); // ParentBody is SYSTEM-LOCAL here (-1 = the star)
    }

    public sealed class GalaxyStore
    {
        public const int Format = 1;
        public ulong Seed;
        /// <summary>
        /// The galactic centre, stored the first time the galaxy is built and never moved by a generator change:
        /// a silently moved origin makes every galactic distance wrong by a fixed offset, the hardest kind of
        /// wrong to notice.
        /// </summary>
        public bool HasCentre; public double CentreX, CentreY, CentreZ;
        /// <summary>System index (as the galaxy numbers it) -> its frozen copy.</summary>
        public readonly SortedDictionary<int, StoredSystem> Systems = new SortedDictionary<int, StoredSystem>();

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string D(double v) { return v.ToString("R", Inv); }

        // ------------------------------------------------------------------ snapshot and apply

        /// <summary>Freeze system `s` from the live lists (galaxy-wide parents become system-local).</summary>
        public StoredSystem Snapshot(int s, IList<Star> stars, IList<Body> bodies, IList<Feature> features = null)
        {
            var ss = new StoredSystem { Star = stars[s] };
            var local = new Dictionary<int, int>();
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i].System == s) { local[i] = ss.Bodies.Count; ss.Bodies.Add(bodies[i]); }
            for (int k = 0; k < ss.Bodies.Count; k++)
            {
                var b = ss.Bodies[k]; int lp;
                b.Parent = b.Parent >= 0 && local.TryGetValue(b.Parent, out lp) ? lp : -1;
                ss.Bodies[k] = b;
            }
            if (features != null)
                foreach (var f in features)
                {
                    if (f.System != s) continue;
                    var g = f; int lp;
                    g.ParentBody = -1;
                    if (f.ParentSeed != 0)
                        for (int i = 0; i < bodies.Count; i++)
                            if (bodies[i].System == s && bodies[i].Seed == f.ParentSeed && local.TryGetValue(i, out lp)) { g.ParentBody = lp; break; }
                    ss.Features.Add(g);
                }
            Systems[s] = ss;
            return ss;
        }

        /// <summary>
        /// The galaxy with every frozen system put back exactly as stored. `stars` is changed in place; the
        /// returned list replaces `generated`. Body order: system by system, in system order, so a frozen system
        /// whose body count differs from what the generator now makes still lands in one contiguous run.
        /// `firstSystem` is the first generated system index; parents are re-based to the new global indices.
        /// </summary>
        public List<Body> Apply(List<Star> stars, List<Body> generated, int firstSystem)
        {
            var bySystem = new SortedDictionary<int, List<Body>>();
            foreach (var b in generated)
            {
                List<Body> l;
                if (!bySystem.TryGetValue(b.System, out l)) bySystem[b.System] = l = new List<Body>();
                l.Add(b);
            }
            var outList = new List<Body>(generated.Count);
            int globalBase = 0;
            for (int s = firstSystem; s < stars.Count; s++)
            {
                StoredSystem ss;
                if (Systems.TryGetValue(s, out ss))
                {
                    var st = ss.Star; st.Index = s; stars[s] = st;
                    foreach (var sb in ss.Bodies)
                    {
                        var b = sb; b.System = s;
                        b.Parent = sb.Parent >= 0 && sb.Parent < ss.Bodies.Count ? globalBase + sb.Parent : -1;
                        outList.Add(b);
                    }
                    globalBase += ss.Bodies.Count;
                }
                else
                {
                    List<Body> l;
                    if (!bySystem.TryGetValue(s, out l)) continue;
                    // generated parents are galaxy-wide indices into `generated`; re-base them
                    var oldIndex = new Dictionary<int, int>();
                    int k = 0;
                    for (int i = 0; i < generated.Count; i++) if (generated[i].System == s) oldIndex[i] = globalBase + k++;
                    foreach (var gb in l)
                    {
                        var b = gb; int np;
                        b.Parent = gb.Parent >= 0 && oldIndex.TryGetValue(gb.Parent, out np) ? np : -1;
                        outList.Add(b);
                    }
                    globalBase += l.Count;
                }
            }
            return outList;
        }

        /// <summary>
        /// The features with every frozen system's own put back; ParentBody re-resolved against the final body
        /// list by the parent's seed (indices move when systems are frozen, seeds do not).
        /// </summary>
        public List<Feature> ApplyFeatures(List<Feature> generated, IList<Body> finalBodies)
        {
            var bySeed = new Dictionary<ulong, int>();
            for (int i = 0; i < finalBodies.Count; i++) bySeed[finalBodies[i].Seed] = i;
            var outList = new List<Feature>();
            foreach (var f in generated) if (!Systems.ContainsKey(f.System)) outList.Add(f);
            foreach (var kv in Systems)
                foreach (var sf in kv.Value.Features)
                {
                    var f = sf; f.System = kv.Key;
                    if (sf.ParentBody >= 0 && sf.ParentBody < kv.Value.Bodies.Count) f.ParentSeed = kv.Value.Bodies[sf.ParentBody].Seed;
                    else f.ParentSeed = 0;
                    outList.Add(f);
                }
            for (int i = 0; i < outList.Count; i++)
            {
                var f = outList[i]; int at;
                f.ParentBody = f.ParentSeed != 0 && bySeed.TryGetValue(f.ParentSeed, out at) ? at : -1;
                outList[i] = f;
            }
            outList.Sort((a, b) => a.System != b.System ? a.System.CompareTo(b.System) : ((int)a.Kind).CompareTo((int)b.Kind));
            return outList;
        }

        // ------------------------------------------------------------------ text

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.Append("# HopelessGalaxies: systems players have reached, frozen as they were. Do not edit while the world is running.\n");
            sb.Append("format ").Append(Format).Append('\n');
            sb.Append("seed ").Append(Seed.ToString(Inv)).Append('\n');
            if (HasCentre) sb.Append("centre ").Append(D(CentreX)).Append(' ').Append(D(CentreY)).Append(' ').Append(D(CentreZ)).Append('\n');
            foreach (var kv in Systems)
            {
                var st = kv.Value.Star;
                sb.Append("system ").Append(kv.Key.ToString(Inv)).Append(' ').Append(D(st.X)).Append(' ').Append(D(st.Y)).Append(' ')
                  .Append(D(st.Z)).Append(' ').Append(st.Class.ToString(Inv)).Append(' ').Append(D(st.Luminosity)).Append('\n');
                for (int k = 0; k < kv.Value.Bodies.Count; k++)
                {
                    var b = kv.Value.Bodies[k];
                    sb.Append("body ").Append(k.ToString(Inv)).Append(' ').Append(b.Parent.ToString(Inv)).Append(' ')
                      .Append(b.IsMoon ? '1' : '0').Append(' ').Append(b.Index.ToString(Inv)).Append(' ')
                      .Append(D(b.X)).Append(' ').Append(D(b.Y)).Append(' ').Append(D(b.Z)).Append(' ')
                      .Append(D(b.Radius)).Append(' ').Append(D(b.Gravity)).Append(' ').Append(D(b.OrbitAu)).Append(' ')
                      .Append(D(b.Luminosity)).Append(' ').Append(b.StarClass.ToString(Inv)).Append(' ')
                      .Append(b.Seed.ToString(Inv)).Append(' ').Append(Word(b.Graft)).Append(' ').Append(Word(b.Name)).Append('\n');
                }
                foreach (var f in kv.Value.Features)
                    sb.Append("feature ").Append(((int)f.Kind).ToString(Inv)).Append(' ').Append(f.ParentBody.ToString(Inv)).Append(' ')
                      .Append(f.Seed.ToString(Inv)).Append(' ').Append(D(f.X)).Append(' ').Append(D(f.Y)).Append(' ').Append(D(f.Z)).Append(' ')
                      .Append(D(f.InnerR)).Append(' ').Append(D(f.OuterR)).Append(' ').Append(D(f.Thickness)).Append(' ')
                      .Append(D(f.Inclination)).Append(' ').Append(D(f.Yaw)).Append(' ').Append(f.Count.ToString(Inv)).Append(' ')
                      .Append(D(f.MinRockR)).Append(' ').Append(D(f.MaxRockR)).Append(' ').Append(D(f.Radius)).Append(' ')
                      .Append(f.Spawned ? '1' : '0').Append(' ').Append(Word(f.Name)).Append('\n');
            }
            sb.Append("end\n");
            return sb.ToString();
        }

        // One token, reversibly: % is escaped first, then space, tab and a lone "-" (which means "none").
        static string Word(string s)
        {
            if (s == null) return "-";
            if (s.Length == 0) return "%00";
            string w = s.Replace("%", "%25").Replace(" ", "%20").Replace("\t", "%09");
            return w == "-" ? "%2D" : w;
        }
        static string Unword(string s)
        {
            if (s == "-") return null;
            if (s == "%00") return "";
            return s.Replace("%2D", "-").Replace("%09", "\t").Replace("%20", " ").Replace("%25", "%");
        }

        /// <summary>
        /// Parse. Returns null and a reason when the text must be REFUSED (unreadable, newer format, truncated).
        /// </summary>
        public static GalaxyStore Parse(string text, out string refusal)
        {
            refusal = null;
            if (text == null) { refusal = "no text"; return null; }
            var g = new GalaxyStore();
            StoredSystem cur = null; int curIndex = -1;
            bool sawFormat = false, sawEnd = false;
            var lines = text.Replace("\r\n", "\n").Split('\n');
            for (int n = 0; n < lines.Length; n++)
            {
                string line = lines[n].Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var f = line.Split(' ');
                try
                {
                    switch (f[0])
                    {
                        case "format":
                            int v = int.Parse(f[1], Inv);
                            if (v > Format) { refusal = "written by a newer build (format " + v + ", this build reads " + Format + ")"; return null; }
                            if (v < 1) { refusal = "format " + v + " is not one this build knows"; return null; }
                            sawFormat = true; break;
                        case "seed": g.Seed = ulong.Parse(f[1], Inv); break;
                        case "centre":
                            g.HasCentre = true; g.CentreX = double.Parse(f[1], Inv); g.CentreY = double.Parse(f[2], Inv); g.CentreZ = double.Parse(f[3], Inv);
                            break;
                        case "feature":
                        {
                            if (cur == null) { refusal = "line " + (n + 1) + ": a feature before any system"; return null; }
                            var ft = new Feature
                            {
                                Kind = (FeatureKind)int.Parse(f[1], Inv), System = curIndex, ParentBody = int.Parse(f[2], Inv), Seed = ulong.Parse(f[3], Inv),
                                X = double.Parse(f[4], Inv), Y = double.Parse(f[5], Inv), Z = double.Parse(f[6], Inv),
                                InnerR = double.Parse(f[7], Inv), OuterR = double.Parse(f[8], Inv), Thickness = double.Parse(f[9], Inv),
                                Inclination = double.Parse(f[10], Inv), Yaw = double.Parse(f[11], Inv), Count = int.Parse(f[12], Inv),
                                MinRockR = double.Parse(f[13], Inv), MaxRockR = double.Parse(f[14], Inv), Radius = double.Parse(f[15], Inv),
                                Spawned = f[16] == "1", Name = Unword(string.Join(" ", f, 17, f.Length - 17)),
                            };
                            if (ft.Kind < FeatureKind.Belt || ft.Kind > FeatureKind.Companion) { refusal = "line " + (n + 1) + ": feature kind " + (int)ft.Kind; return null; }
                            if (ft.ParentBody < -1 || ft.ParentBody >= cur.Bodies.Count) { refusal = "line " + (n + 1) + ": feature parent " + ft.ParentBody + " is not a body of its system"; return null; }
                            cur.Features.Add(ft);
                            break;
                        }
                        case "system":
                            curIndex = int.Parse(f[1], Inv);
                            cur = new StoredSystem();
                            cur.Star = new Star { Index = curIndex, X = double.Parse(f[2], Inv), Y = double.Parse(f[3], Inv), Z = double.Parse(f[4], Inv),
                                                  Class = int.Parse(f[5], Inv), Luminosity = double.Parse(f[6], Inv) };
                            if (g.Systems.ContainsKey(curIndex)) { refusal = "line " + (n + 1) + ": system " + curIndex + " appears twice"; return null; }
                            g.Systems[curIndex] = cur; break;
                        case "body":
                            if (cur == null) { refusal = "line " + (n + 1) + ": a body before any system"; return null; }
                            int k = int.Parse(f[1], Inv);
                            if (k != cur.Bodies.Count) { refusal = "line " + (n + 1) + ": body " + k + " out of order"; return null; }
                            var b = new Body
                            {
                                System = curIndex, Parent = int.Parse(f[2], Inv), IsMoon = f[3] == "1", Index = int.Parse(f[4], Inv),
                                X = double.Parse(f[5], Inv), Y = double.Parse(f[6], Inv), Z = double.Parse(f[7], Inv),
                                Radius = double.Parse(f[8], Inv), Gravity = double.Parse(f[9], Inv), OrbitAu = double.Parse(f[10], Inv),
                                Luminosity = double.Parse(f[11], Inv), StarClass = int.Parse(f[12], Inv), Seed = ulong.Parse(f[13], Inv),
                                Graft = Unword(f[14]), Name = Unword(string.Join(" ", f, 15, f.Length - 15)),
                            };
                            if (b.Parent >= k || b.Parent < -1) { refusal = "line " + (n + 1) + ": parent " + b.Parent + " is not an earlier body of its system"; return null; }
                            if (!(b.Radius > 0)) { refusal = "line " + (n + 1) + ": radius " + b.Radius; return null; }
                            cur.Bodies.Add(b); break;
                        case "end": sawEnd = true; break;
                        default: refusal = "line " + (n + 1) + ": unknown record '" + f[0] + "'"; return null;
                    }
                }
                catch (Exception e) { refusal = "line " + (n + 1) + ": " + e.GetType().Name; return null; }
            }
            if (!sawFormat) { refusal = "no format line"; return null; }
            if (!sawEnd) { refusal = "the file is truncated (no end line)"; return null; }
            return g;
        }
    }
}
