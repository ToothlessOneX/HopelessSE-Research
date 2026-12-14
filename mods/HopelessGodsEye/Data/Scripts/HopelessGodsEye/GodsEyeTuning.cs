// GodsEyeTuning - how the live picture adapts to what it costs. PURE.
//
// A feed frame takes the whole render frame (the main view shows the previous
// one), so a feed frame that costs much more than a main frame is a visible
// hitch: draw feeds less often, and smaller. A cheap one: more often, larger.
using System;

namespace HopelessGodsEye
{
    public static class FeedTuning
    {
        public static int NextRatio(int ratio, double feedMs, double mainMs, int min, int max)
        {
            if (feedMs > mainMs * 1.5) ratio++;
            else if (feedMs < mainMs * 0.8) ratio--;
            return Math.Max(min, Math.Min(max, ratio));
        }

        public static double NextScale(double scale, double feedMs, double mainMs)
        {
            if (feedMs > mainMs * 1.8) scale *= 0.85;
            else if (feedMs < mainMs * 0.9) scale *= 1.1;
            return Math.Max(0.25, Math.Min(0.75, scale));
        }
    }
}
