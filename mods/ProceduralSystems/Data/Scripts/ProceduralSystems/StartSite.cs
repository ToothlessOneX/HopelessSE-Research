using System;
using Sandbox.Game.Entities;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// A LANDING SITE, NOT A LANDING.
    ///
    /// /procsys start already names the best body and says why. It stops there,
    /// and "Continental" is a 90 km ball -- knowing which one to aim at does not
    /// tell you where to put the pod down.
    ///
    /// This finds a specific patch of ground on that body: flat at the centre
    /// and at four points 25 m out, not under liquid, as near the sub-stellar
    /// point as it can manage so you land in daylight. Then it hands you the
    /// coordinates and a GPS.
    ///
    /// THE MACHINERY IS NOT NEW, AND THAT IS THE POINT.
    ///
    /// SpawnSteer.Target has done exactly this search since the spawn-steering
    /// work: noon first, then rings at 0.5, 1, 2, 4, 8 and 15 degrees, eight
    /// points each. What was withdrawn on 2026-09-09 was MOVING PEOPLE, because
    /// players returning to a save were being pulled off planets they had built
    /// on. The search itself was never the problem and is proven code.
    ///
    /// So this adds no search, no generation and no terrain of its own. It calls
    /// the existing one and prints the answer.
    ///
    /// ADVICE ONLY, AND IT HAS TO STAY THAT WAY.
    ///
    /// Nothing here moves a player, a pod or a grid. The only side effect is one
    /// GPS marker, for the one player who asked, which they can delete. That
    /// also keeps it clear of Hopeless Encounters' spawn mechanics: this never
    /// touches a spawn, it describes the ground.
    ///
    /// COST. Each candidate is five GetClosestSurfacePointGlobal calls -- one
    /// cubemap sample each, no raycast -- and the search gives up after 49
    /// candidates. Worst case is 245 samples, against the 512 WaterLevel already
    /// spends on a chat command without anybody noticing.
    /// </summary>
    public static class StartSite
    {
        /// <summary>The marker this adds. One per player; re-running replaces it.</summary>
        public const string GpsName = "ProcSys landing site";

        /// <summary>Worst case candidates: the noon point plus six rings of eight.</summary>
        public const int MaxCandidates = 1 + 6 * 8;

        public struct Site
        {
            public PlanetSpec Body;
            public Vector3D Surface;
            public double OffDegrees;

            /// <summary>False means no flat dry ground was found and Surface is the sub-stellar point as-is.</summary>
            public bool Flat;
        }

        /// <summary>
        /// Find a site on <paramref name="body"/>. The planet must be loaded --
        /// the search reads its real surface, so an unloaded planet has no
        /// answer and must not be guessed at.
        /// </summary>
        public static bool Find(SystemLayout layout, PlanetSpec body, MyPlanet planet, out Site site)
        {
            site = new Site();
            if (layout == null || body == null || planet == null) return false;

            site.Body = body;

            Vector3D centre;
            try { centre = planet.PositionComp.GetPosition(); }
            catch { centre = body.GetCenter(); }

            // MaximumRadius when the entity can tell us, the spec otherwise --
            // the same order SpawnSteer itself uses.
            double radius;
            try { radius = planet.MaximumRadius > 0 ? planet.MaximumRadius : body.Size * 0.5; }
            catch { radius = body.Size * 0.5; }
            if (radius <= 0.0) return false;

            Vector3D target, up, surface;
            double off;
            bool flat = SpawnSteer.Target(layout, planet, centre, radius, out target, out up, out surface, out off);

            site.Surface = surface;
            site.OffDegrees = off;
            site.Flat = flat;
            return true;
        }

        /// <summary>
        /// The line a player reads. Says plainly when the ground is not flat,
        /// rather than handing over a coordinate and letting them find out.
        /// </summary>
        public static string Describe(Site site)
        {
            if (site.Body == null) return "no site";

            var sb = new System.Text.StringBuilder();
            sb.Append(site.Body.Name).Append(": ");
            if (!site.Flat)
            {
                sb.Append("NO FLAT DRY GROUND FOUND within 15 degrees of the day side. ")
                  .Append("The marker is the sub-stellar point and the ground there may be ")
                  .Append("steep or under liquid -- look before you commit.");
                return sb.ToString();
            }

            sb.Append("flat, dry ground");
            if (site.OffDegrees <= 0.0) sb.Append(" at the sub-stellar point");
            else sb.Append(" ").Append(site.OffDegrees.ToString("0.#")).Append(" degrees off the sub-stellar point");
            sb.Append(". Level across 25 m in four directions, and not under liquid.");
            return sb.ToString();
        }

        /// <summary>GPS-paste form, so it can be typed as well as marked.</summary>
        public static string GpsString(Site site)
        {
            if (site.Body == null) return "";
            return "GPS:" + GpsName + " " + site.Body.Name + ":"
                 + site.Surface.X.ToString("0.##") + ":"
                 + site.Surface.Y.ToString("0.##") + ":"
                 + site.Surface.Z.ToString("0.##") + ":";
        }
    }
}
