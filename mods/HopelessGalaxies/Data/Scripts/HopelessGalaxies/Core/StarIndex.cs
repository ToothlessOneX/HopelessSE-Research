// FINDING A STAR SYSTEM, AS ARITHMETIC.
//
// The catalogue holds 125 stars; the streamer only ever makes a handful of their
// bodies real, and a GPS marker only exists for a body that is real. So a player
// can see the six planets around them and nothing about the 124 other systems --
// which is a galaxy you cannot navigate.
//
// This is the part of the answer that needs no game: which systems are nearest,
// what a system is called, and what "S12" in a chat command means. It lives in
// Core so tools/Systems.cs can check it against the real catalogue offline. The
// engine half -- the GPS entries and the chat command -- is Plugin/Systems.cs.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public static class StarIndex
    {
        /// <summary>
        /// The n nearest systems to a point, nearest first. Ties break on index so
        /// the answer never flickers between two equidistant stars.
        /// </summary>
        public static int[] Nearest(List<Star> stars, double x, double y, double z, int n)
        {
            if (stars == null || stars.Count == 0 || n <= 0) return new int[0];
            if (n > stars.Count) n = stars.Count;
            var d = new double[stars.Count];
            var idx = new int[stars.Count];
            for (int i = 0; i < stars.Count; i++)
            {
                double dx = stars[i].X - x, dy = stars[i].Y - y, dz = stars[i].Z - z;
                d[i] = dx * dx + dy * dy + dz * dz;
                idx[i] = i;
            }
            Array.Sort(idx, (a, b) => d[a] != d[b] ? d[a].CompareTo(d[b]) : a.CompareTo(b));
            var r = new int[n];
            Array.Copy(idx, r, n);
            return r;
        }

        /// <summary>Distance in metres from a point to a system's star.</summary>
        public static double Distance(Star s, double x, double y, double z)
        {
            double dx = s.X - x, dy = s.Y - y, dz = s.Z - z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>Planets and moons per system, from the catalogue as built.</summary>
        public static void Count(List<Body> bodies, int systems, out int[] planets, out int[] moons)
        {
            planets = new int[systems]; moons = new int[systems];
            if (bodies == null) return;
            foreach (var b in bodies)
            {
                if (b.System < 0 || b.System >= systems) continue;
                if (b.IsMoon) moons[b.System]++; else planets[b.System]++;
            }
        }

        /// <summary>
        /// The GPS name. IT MUST NOT CHANGE BETWEEN SESSIONS: the game hashes a
        /// marker by its name and its coordinates, and that hash is how a marker
        /// saved in the world is recognised as ours next time rather than added a
        /// second time. So nothing here depends on where the player is or what
        /// has been visited -- only on the catalogue, which is a function of the
        /// galaxy seed.
        /// </summary>
        public static string Name(Star s, int planets, int moons)
        {
            string star = s.Class >= 0 && s.Class < Catalogue.StarName.Length ? Catalogue.StarName[s.Class] : "?";
            return "S" + s.Index + " system  " + star + " star, "
                 + planets + (planets == 1 ? " planet" : " planets")
                 + (moons > 0 ? " + " + moons + (moons == 1 ? " moon" : " moons") : "");
        }

        /// <summary>
        /// "S12", "s12", "12" -> 12. Anything else, or a number outside the
        /// galaxy, -> -1. Planet names ("S12-p3") are accepted and mean their
        /// system, because that is what a player will copy off a marker.
        /// </summary>
        public static int Parse(string text, int systems)
        {
            if (string.IsNullOrEmpty(text)) return -1;
            string t = text.Trim();
            if (t.Length > 0 && (t[0] == 'S' || t[0] == 's')) t = t.Substring(1);
            int dash = t.IndexOf('-');
            if (dash > 0) t = t.Substring(0, dash);
            int n;
            if (!int.TryParse(t, out n)) return -1;
            return n >= 0 && n < systems ? n : -1;
        }
    }
}
