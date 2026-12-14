using System;
using System.Text;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** WHAT THE NETWORK INTENDED, IN THE SAME UNITS AS WHAT GOT CARVED. ***
    ///
    /// Owner, 2026-10-11: *"Create the appropriate probe commands we will need for me to help
    /// you tune the build"*.
    ///
    /// The conduit network is a ROUTE LIST, so unlike the field it can be asked directly what
    /// it means to build -- no sampling, no sweep, no inference. That makes it the one half of
    /// a pair that has been missing all day:
    ///
    ///     /caverns network   what the generator INTENDED   (reads the route list)
    ///     /caverns rooms     what the voxels ACTUALLY ARE  (reads the carved world)
    ///
    /// **The size bands here are deliberately identical to `RoomProbe`'s.** That is the whole
    /// point. If the network says 20% hall and the voxels say 3%, the carve is not faithful to
    /// the route and the bug is in the carving. If both say 3%, the route itself is wrong and
    /// the bug is in the geology. Today was spent unable to tell those two apart, because
    /// only one side was ever measured.
    ///
    /// One caution carried over from `RoomProbe`: this probe counts SEGMENTS, so it is
    /// weighted by passage count, while `RoomProbe` samples voxels and is weighted by VOLUME.
    /// One hall holds thousands of times the volume of a crawl. The two will therefore
    /// disagree even when both are right -- compare the SHAPE of the distributions, not the
    /// percentages head to head. Stated here rather than discovered later.
    /// </summary>
    public static class ConduitProbe
    {
        public static string Report(ConduitIndex idx, Func<Vector3, float> surfaceAt,
                                    long opsEmitted, long regionsCarved)
        {
            if (idx == null) return "network: no conduit index -- is the carver on and geology Ready?";
            int n = idx.SegCount;
            if (n <= 0) return "network: 0 segments. The route list is EMPTY, so nothing can carve.";

            // Same bands as RoomProbe, by radius rather than by inscribed clearance.
            var band = new int[6];
            int mouths = 0, leads = 0, phreatic = 0, canyons = 0;
            double totalLenM = 0, sumHW = 0, sumRad = 0;
            float maxRad = 0;
            double depthSum = 0; int depthN = 0;
            float shallowest = float.MaxValue, deepest = float.MinValue;

            // *** MOUTHS GET THEIR OWN TEST, AT THE TOP, NOT THE MIDPOINT. ***
            // A mouth is built to breach: its top is placed at `surface + shaftRadius` so the
            // carve definitively opens the ground. Measuring its MIDPOINT says nothing --
            // that sits below the surface by design even on a perfectly good mouth. So the
            // question is whether the HIGHEST END clears the local surface. If it does not,
            // the shaft was hollowed out UNDER a lid, and what the player finds on the
            // surface is a dome of leftover rock instead of an opening.
            int mouthsAbove = 0, mouthsBuried = 0;
            double mouthClearSum = 0;
            float worstBuried = 0f;

            for (int i = 0; i < n; i++)
            {
                var sg = idx.Seg(i);
                float rad = 0.5f * (sg.RadA + sg.RadB);
                float len = (sg.B - sg.A).Length();
                totalLenM += len;
                sumRad += rad;
                sumHW += sg.HoverW;
                if (rad > maxRad) maxRad = rad;
                if (sg.IsMouth)
                {
                    mouths++;
                    if (surfaceAt != null)
                    {
                        // The higher of the two ends, against the surface directly over it.
                        Vector3 topEnd = sg.A.LengthSquared() >= sg.B.LengthSquared() ? sg.A : sg.B;
                        float srm;
                        try { srm = surfaceAt(topEnd); } catch { srm = 0f; }
                        if (srm > 1f)
                        {
                            float clear = topEnd.Length() - srm;   // >0 = above ground = breaches
                            mouthClearSum += clear;
                            if (clear > 0f) mouthsAbove++;
                            else { mouthsBuried++; if (-clear > worstBuried) worstBuried = -clear; }
                        }
                    }
                }
                if (sg.IsLead) leads++;
                if (sg.Phreatic) phreatic++;
                if (sg.HoverW > 1.3f) canyons++;          // taller than wide = vadose canyon

                int b = 0;
                if (rad >= 1.5f) b = 1;
                if (rad >= 3f) b = 2;
                if (rad >= 6f) b = 3;
                if (rad >= 12f) b = 4;
                if (rad >= 20f) b = 5;
                band[b]++;

                // Depth below the local surface at the segment midpoint.
                if (surfaceAt != null)
                {
                    Vector3 mid = (sg.A + sg.B) * 0.5f;
                    float sr;
                    try { sr = surfaceAt(mid); } catch { sr = 0f; }
                    if (sr > 1f)
                    {
                        float d = sr - mid.Length();
                        depthSum += d; depthN++;
                        if (d < shallowest) shallowest = d;
                        if (d > deepest) deepest = d;
                    }
                }
            }

            var sb = new StringBuilder();
            sb.Append("NETWORK ").Append(n).Append(" segments, ")
              .Append((totalLenM / 1000.0).ToString("0.0")).Append(" km of passage, ")
              .Append(mouths).Append(" mouths");
            sb.Append("\n  radius: mean ").Append((sumRad / n).ToString("0.0"))
              .Append(" m, max ").Append(maxRad.ToString("0.0")).Append(" m");
            sb.Append("\n  ");
            string[] names = { "crawl <1.5m", "passage 1.5-3m", "room 3-6m", "hall 6-12m", "cavern 12-20m", "vast >20m" };
            for (int b = 0; b < 6; b++)
            {
                sb.Append(names[b]).Append(" ").Append((100.0 * band[b] / n).ToString("0.0")).Append("%");
                if (b < 5) sb.Append(" | ");
            }
            sb.Append("\n  shape: H/W mean ").Append((sumHW / n).ToString("0.00"))
              .Append(" (1 = round tube, >1 = canyon), ")
              .Append((100.0 * canyons / n).ToString("0")).Append("% canyon, ")
              .Append((100.0 * phreatic / n).ToString("0")).Append("% phreatic");
            sb.Append("\n  ").Append((100.0 * leads / n).ToString("0"))
              .Append("% blind leads (dead ends, not through routes)");
            if (depthN > 0)
                sb.Append("\n  depth below surface: mean ").Append((depthSum / depthN).ToString("0"))
                  .Append(" m, shallowest ").Append(shallowest.ToString("0"))
                  .Append(" m, deepest ").Append(deepest.ToString("0")).Append(" m");

            if (mouths > 0 && (mouthsAbove + mouthsBuried) > 0)
            {
                int mt = mouthsAbove + mouthsBuried;
                sb.Append("\n  MOUTHS vs the real ground: ").Append(mouthsAbove).Append(" breach, ")
                  .Append(mouthsBuried).Append(" BURIED")
                  .Append("  (mean clearance ").Append((mouthClearSum / mt).ToString("0.0")).Append(" m)");
                if (mouthsBuried > 0)
                    sb.Append("\n    *** ").Append((100.0 * mouthsBuried / mt).ToString("0"))
                      .Append("% of mouths never reach the surface -- worst is ")
                      .Append(worstBuried.ToString("0")).Append(" m short. Those carve a hollow under a")
                      .Append(" lid, and the player finds a BUMP instead of an opening. ***");
            }

            // *** THE CLAIM THAT JUSTIFIED THE SWITCH, MEASURED RATHER THAN QUOTED. ***
            // The source records "mean 14.4 carve operations per region" against the march's
            // 510-815 at 4 m. That figure is a COMMENT, and a comment is where the 1.5 us
            // field cost lived before in-engine measurement put it at 5.45. So it gets
            // re-measured here, live, and if it does not hold the switch was sold on a number
            // that was not true.
            if (regionsCarved > 0)
            {
                double per = (double)opsEmitted / regionsCarved;
                sb.Append("\n  OPS/REGION: ").Append(per.ToString("0.0"))
                  .Append(" over ").Append(regionsCarved).Append(" regions")
                  .Append("  [recorded claim 14.4; the march was 510-815 at 4 m -> ")
                  .Append(per > 0.01 ? (510.0 / per).ToString("0") : "?").Append("-")
                  .Append(per > 0.01 ? (815.0 / per).ToString("0") : "?").Append("x]");
            }
            else sb.Append("\n  OPS/REGION: no regions carved from the network yet -- walk a little.");

            return sb.ToString();
        }
    }
}
