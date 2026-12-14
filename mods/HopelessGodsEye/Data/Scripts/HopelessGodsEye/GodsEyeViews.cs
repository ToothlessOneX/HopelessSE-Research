// GodsEyeViews - second pictures, scanlines, keyboard shortcuts, linked
// screens. PURE.
//
//   PIP     a small inset picture in the view's upper right
//   SPLIT   the view in two halves, side by side
//   The second picture's camera: a wide top-down OVERVIEW when the main view
//   is close, a CLOSE look at the target when it is far, or your own SELF.
//
//   Scanlines are one small texture the plugin makes from Pixels() and the
//   HUD stretches over the picture (one sprite, not hundreds).
//
//   Linked screens share a target lock through a LinkBoard: the last screen
//   the player touched wins, and the others follow.

using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    /// <summary>A rectangle on the screen, pixels.</summary>
    public struct Box
    {
        public float X0, Y0, X1, Y1;
        public bool On;
        public Box(float x0, float y0, float x1, float y1) { X0 = x0; Y0 = y0; X1 = x1; Y1 = y1; On = true; }
        public float W { get { return X1 - X0; } }
        public float H { get { return Y1 - Y0; } }
        public float Cx { get { return (X0 + X1) / 2; } }
        public float Cy { get { return (Y0 + Y1) / 2; } }
        public bool Contains(float x, float y) { return On && x >= X0 && x <= X1 && y >= Y0 && y <= Y1; }
    }

    /// <summary>The second picture's camera and where it is drawn.</summary>
    public struct InsetPlan
    {
        public bool On;
        public Box Rect;
        public V3 Focus, Up, North;
        public double YawRad, TiltDeg, Distance;
        public InsetView View;
        public string Label;
        public long SubjectId;
    }

    public static class Insets
    {
        /// <summary>Auto picks OVERVIEW when the main camera is closer than this.</summary>
        public const double CloseBelowM = 2000;
        public const double OverviewMul = 8, OverviewMinM = 3000;
        public const double CloseTilt = 20, SelfTilt = 35, SelfOrbitDegPerSec = 6;
        /// <summary>PIP: the inset's width as a share of the open view, and its shape.</summary>
        public const float PipShare = 0.30f, PipAspect = 1.6f;

        /// <summary>Where the main picture and the second picture go.</summary>
        public static void Rects(EyeLayout layout, Lens lens, Viewport vp, float pad, out Box main, out Box second)
        {
            float x0 = lens.Full ? lens.X0 : vp.X, x1 = lens.Full ? lens.X1 : vp.X + vp.W;
            float y0 = lens.Full ? lens.Y0 : vp.Y, y1 = lens.Full ? lens.Y1 : vp.Y + vp.H;
            main = new Box(vp.X, vp.Y, vp.X + vp.W, vp.Y + vp.H);
            second = new Box();
            if (layout == EyeLayout.Split)
            {
                // Two halves of the open view, between the top bar and the dock.
                float mid = (float)Math.Round((x0 + x1) / 2);
                main = new Box(x0, y0, mid, y1);
                second = new Box(mid, y0, x1, y1);
                return;
            }
            if (layout == EyeLayout.Pip)
            {
                float w = (x1 - x0) * PipShare, h = w / PipAspect;
                float maxH = (y1 - y0) * 0.42f;
                if (h > maxH) { h = maxH; w = h * PipAspect; }
                float m = pad * 2;
                second = new Box(x1 - m - w, y0 + m, x1 - m, y0 + m + h);
            }
        }

        /// <summary>The open view narrowed to the main half, for a split screen.</summary>
        public static Lens MainLens(Lens lens, Box main, EyeLayout layout)
        {
            if (layout != EyeLayout.Split) return lens;
            lens.X1 = main.X1;
            lens.Cx = (lens.X0 + lens.X1) / 2;
            lens.R = Math.Min(lens.X1 - lens.X0, lens.Y1 - lens.Y0) / 2 * 0.9f;
            return lens;
        }

        /// <summary>Plan the second picture's camera from the main plan.</summary>
        public static InsetPlan Plan(ViewPlan main, EyeWorld w, InsetView want, double now)
        {
            var p = new InsetPlan { On = true, Up = main.Up, North = main.North };
            InsetView v = want;
            if (v == InsetView.Auto) v = main.Distance < CloseBelowM ? InsetView.Overview : InsetView.Close;
            Contact subj = null;
            if (v == InsetView.Close) subj = main.Target ?? (main.Candidates != null ? Intel.SelfOf(main.Candidates) : null);
            if (v == InsetView.Self) subj = main.Candidates != null ? Intel.SelfOf(main.Candidates) : null;
            if ((v == InsetView.Close || v == InsetView.Self) && subj == null) v = InsetView.Overview;
            p.View = v;
            if (v == InsetView.Overview)
            {
                p.Focus = main.Focus;
                p.Distance = Math.Max(main.Distance * OverviewMul, OverviewMinM);
                p.TiltDeg = 90;
                p.YawRad = 0;
                p.Label = "OVERVIEW";
                return p;
            }
            p.SubjectId = subj.Id;
            p.Focus = subj.Position;
            p.Up = LocalUp(w, subj.Position, subj, main.Up);
            p.North = new V3(0, 1, 0);
            if (Math.Abs(V3.Dot(p.North, p.Up)) > 0.98) p.North = new V3(0, 0, -1);
            if (v == InsetView.Close)
            {
                p.Distance = EyePlanner.AutoDistance(subj) * 0.5;
                p.TiltDeg = CloseTilt;
                p.YawRad = BehindYaw(subj, p.Up, p.North);
                p.Label = "CLOSE " + EyeSettings.Clip(EyeSettings.Ascii(subj.Name).ToUpperInvariant(), 16);
            }
            else
            {
                p.Distance = EyePlanner.AutoDistance(subj) * 0.8;
                p.TiltDeg = SelfTilt;
                p.YawRad = now * SelfOrbitDegPerSec * Math.PI / 180;
                p.Label = subj.Kind == ContactKind.Station ? "OWN BASE" : "OWN SHIP";
            }
            return p;
        }

        /// <summary>Away from the planet's centre near a planet, else the subject's own up.</summary>
        public static V3 LocalUp(EyeWorld w, V3 at, Contact subj, V3 fallback)
        {
            if (w.Planet.Valid)
            {
                double reach = Math.Max(w.Planet.AtmosphereRadius, w.Planet.Radius * 1.5);
                V3 fc = at - w.Planet.Center;
                if (fc.Length() < reach && fc.LengthSq() > 1) return fc.Normalized();
            }
            if (subj != null && subj.Up.LengthSq() > 0.5) return subj.Up.Normalized();
            return fallback.LengthSq() > 0.5 ? fallback : new V3(0, 1, 0);
        }

        /// <summary>The yaw that puts the camera behind the subject's motion (or nose).</summary>
        public static double BehindYaw(Contact t, V3 up, V3 north)
        {
            V3 f = t.Velocity.Length() > 2 ? t.Velocity : t.Forward;
            V3 fh = f - up * V3.Dot(f, up);
            if (fh.LengthSq() < 1e-6) return 0;
            V3 n0 = (north - up * V3.Dot(north, up)).Normalized();
            V3 e0 = V3.Cross(n0, up).Normalized();
            fh = fh.Normalized();
            return Math.Atan2(V3.Dot(fh, e0), V3.Dot(fh, n0));
        }

        public static InsetView NextView(InsetView v) { return (InsetView)(((int)v + 1) % 4); }
        public static EyeLayout NextLayout(EyeLayout l) { return (EyeLayout)(((int)l + 1) % 3); }
        public static ShowFilter NextShow(ShowFilter f) { return (ShowFilter)(((int)f + 1) % 5); }
    }

    /// <summary>The scanline texture: dark rows with clear rows between. The
    /// plugin uploads exactly these pixels; the preview draws exactly these rows.</summary>
    public static class EyeScan
    {
        public const string Texture = "GodsEyeScanlines";
        public const int W = 4, H = 256;
        /// <summary>Alpha of a dark row (0..255).</summary>
        public const int DarkAlpha = 110;

        public static int RowAlpha(int y) { return (y & 1) == 1 ? DarkAlpha : 0; }

        /// <summary>RGBA, black, premultiplied (so black stays black at any alpha).</summary>
        public static byte[] Pixels()
        {
            var d = new byte[W * H * 4];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++) d[(y * W + x) * 4 + 3] = (byte)RowAlpha(y);
            return d;
        }
    }

    /// <summary>Keys the screen answers while the aim is on it.</summary>
    public enum EyeKey { None = 0, D1, D2, D3, D4, D5, D6, D7, D8, D9, D0, Left, Right, Up, Down }

    public static class Shortcuts
    {
        static readonly Style[] ModeKeys = { Style.Normal, Style.Crt, Style.Nvg, Style.Flir, Style.Noir, Style.Sat };

        /// <summary>What a key does, as the button it stands for.
        ///   1-6 vision modes   7 TOP  8 OBL  9 LOW   0 AUTO/HOLD
        ///   LEFT/RIGHT previous/next contact   UP/DOWN zoom in/out</summary>
        public static bool For(EyeKey k, out UiRegion r)
        {
            r = new UiRegion();
            if (k >= EyeKey.D1 && k <= EyeKey.D6) { r.Action = UiAction.Mode; r.Arg = (int)ModeKeys[k - EyeKey.D1]; return true; }
            switch (k)
            {
                case EyeKey.D7: r.Action = UiAction.View; r.Arg = 90; return true;
                case EyeKey.D8: r.Action = UiAction.View; r.Arg = 55; return true;
                case EyeKey.D9: r.Action = UiAction.View; r.Arg = 25; return true;
                case EyeKey.D0: r.Action = UiAction.Auto; return true;
                case EyeKey.Left: r.Action = UiAction.Prev; return true;
                case EyeKey.Right: r.Action = UiAction.Next; return true;
                case EyeKey.Up: r.Action = UiAction.ZoomIn; return true;
                case EyeKey.Down: r.Action = UiAction.ZoomOut; return true;
            }
            return false;
        }

        public const string Help = "KEYS 1-6 MODE  7/8/9 VIEW  0 AUTO  ARROWS TARGET/ZOOM";
    }

    /// <summary>Shared target locks, by link name. The adapter keeps one for the session.</summary>
    public class LinkBoard
    {
        struct Entry { public long Id; public int Version; }
        readonly Dictionary<string, Entry> _links = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        int _version;

        public int Publish(string link, long id)
        {
            _version++;
            _links[link] = new Entry { Id = id, Version = _version };
            return _version;
        }

        /// <summary>A lock newer than 'seen' on this link, if any.</summary>
        public bool Poll(string link, ref int seen, out long id)
        {
            id = 0;
            Entry e;
            if (!_links.TryGetValue(link, out e) || e.Version <= seen) return false;
            seen = e.Version;
            id = e.Id;
            return true;
        }

        public void Clear() { _links.Clear(); }
        public int Count { get { return _links.Count; } }
    }

    /// <summary>One screen's side of a link: publish its own new locks, take the others'.</summary>
    public class LinkSync
    {
        long _last;
        int _seen;
        public int Sent, Taken;

        public void Step(LinkBoard board, string link, UiState ui)
        {
            if (board == null || string.IsNullOrEmpty(link)) return;
            if (ui.PinnedId != 0 && ui.PinnedId != _last)
            {
                _last = ui.PinnedId;
                _seen = board.Publish(link, _last);
                Sent++;
                return;
            }
            long id;
            if (board.Poll(link, ref _seen, out id) && id != ui.PinnedId)
            {
                ui.PinnedId = id; ui.AutoCycle = false; ui.HasAnchor = false; ui.ClearPan();
                _last = id;
                Taken++;
                ui.LastEvent = "linked lock";
            }
        }
    }
}
