// GodsEyeIntel - how each contact moves relative to you. PURE.
//
// Relative to your own ship (the screen's construct; the screen itself when
// there is none): closing speed, and the closest point of approach on straight
// lines at present velocities - how near, and how soon. Hostiles are ranked by
// threat; anything that will pass inside the collision distance within a
// minute raises a warning.
using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public struct Approach
    {
        public bool Valid;
        /// <summary>Metres per second the gap is shrinking (negative: opening).</summary>
        public double Closing;
        /// <summary>Seconds to the closest point of approach (negative: already past).</summary>
        public double Tcpa;
        /// <summary>Distance at the closest point of approach, metres.</summary>
        public double Dcpa;
    }

    public struct EyeEvent
    {
        public double Time;
        public string Text;
        public Relation Rel;
    }

    public static class Intel
    {
        public const double CollideM = 60, CollideSec = 60;

        public static Approach Of(V3 p, V3 v, V3 refP, V3 refV)
        {
            var a = new Approach { Valid = true };
            V3 rp = p - refP, rv = v - refV;
            double d = rp.Length();
            a.Closing = d > 1e-6 ? -V3.Dot(rp, rv) / d : 0;
            double vv = V3.Dot(rv, rv);
            if (vv < 1e-6) { a.Tcpa = 0; a.Dcpa = d; return a; }
            a.Tcpa = -V3.Dot(rp, rv) / vv;
            a.Dcpa = a.Tcpa > 0 ? (rp + rv * a.Tcpa).Length() : d;
            return a;
        }

        /// <summary>Your own ship among the contacts, or null.</summary>
        public static Contact SelfOf(List<Contact> list)
        {
            if (list == null) return null;
            for (int i = 0; i < list.Count; i++) if (list[i] != null && list[i].Rel == Relation.Self) return list[i];
            return null;
        }

        /// <summary>True when the screen's own construct is a static base (it cannot move).</summary>
        public static bool OnBase(EyeWorld w) { return w != null && w.Home == HomeKind.Station; }

        /// <summary>"BASE ALPHA", "SHIP KESTREL", "SHIP KESTREL DOCKED AT ALPHA"; "" when unknown.</summary>
        public static string HomeLine(EyeWorld w, int max)
        {
            if (w == null || w.Home == HomeKind.Unknown) return "";
            string n = EyeSettings.Ascii(w.HomeName ?? "").ToUpperInvariant();
            string s = (w.Home == HomeKind.Station ? "BASE" : "SHIP") + (n.Length > 0 ? " " + n : "");
            if (w.Home == HomeKind.Ship && !string.IsNullOrEmpty(w.DockedTo))
                s += " DOCKED AT " + EyeSettings.Ascii(w.DockedTo).ToUpperInvariant();
            return EyeSettings.Clip(s, max);
        }

        /// <summary>Is this contact the screen's own construct, and a static base?</summary>
        public static bool IsOwnBase(Contact c) { return c != null && c.Rel == Relation.Self && c.Kind == ContactKind.Station; }

        /// <summary>Will it pass inside the collision distance within a minute?</summary>
        public static bool Collision(Contact c, double selfRadius)
        {
            var a = c.Approach;
            if (!a.Valid || c.Rel == Relation.Self) return false;
            return a.Tcpa > 0 && a.Tcpa < CollideSec && a.Dcpa < Math.Max(CollideM, (c.Radius + selfRadius) * 1.2);
        }

        /// <summary>Threat: hostiles only. Near, closing fast, soon at closest approach = high.</summary>
        public static double Threat(Contact c)
        {
            if (c.Rel != Relation.Hostile) return 0;
            var a = c.Approach;
            double near = 1000.0 / (1000.0 + c.Distance);
            double closing = a.Valid ? Math.Max(0, a.Closing) / 50.0 : 0;
            double soon = a.Valid && a.Tcpa > 0 ? 60.0 / (60.0 + a.Tcpa) : 0;
            return near + closing + 0.5 * soon;
        }

        /// <summary>Fill every contact's approach relative to 'self' (or the screen), and threat.</summary>
        public static void Fill(List<Contact> list, Contact self, V3 screen)
        {
            V3 rp = self != null ? self.Position : screen, rv = self != null ? self.Velocity : new V3(0, 0, 0);
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                if (c == self) { c.Approach = new Approach(); c.Threat = 0; continue; }
                c.Approach = Of(c.Position, c.Velocity, rp, rv);
                c.Threat = Threat(c);
            }
        }
    }
}
