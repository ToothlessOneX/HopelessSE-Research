// THE PAGES.
//
// Five layouts, built out of Box cuts and Canvas patches, with no game type in
// sight. Each one is laid out in FRACTIONS of the box it is given and each
// piece of text is fitted to its own column by measurement, so the same code
// draws a 256-pixel cockpit screen and a 2048-pixel wide LCD without a special
// case for either. test/Face.cs builds all five at five real surface sizes and
// measures that every patch lands inside the section that asked for it.
//
// WHAT IS DRAWN RATHER THAN WRITTEN, and why:
//
//   - cloud amount is a column hanging from the top of the chart, because that
//     is where cloud is, and the eye reads "how much of the sky" off a hanging
//     bar faster than off "6/8". The number is there as well.
//   - rain rises from the bottom in the one blue that means water.
//   - temperature is a line, because a line has a SHAPE and a shape is what a
//     forecast is for: it says the cold comes in at four in the afternoon.
//   - wind is an arrow flying the way the air flies, with the compass point it
//     comes FROM written beside it, which is the meteorological convention and
//     the opposite of the vector.
//   - the sun is an arc from sunrise to sunset with a marker on it, which
//     shows at a glance both the time and how much daylight is left.
//
// WHAT IS NOT DRAWN: anything the model cannot do. There is no "chance of
// rain", because the model is not probabilistic; there is no stratiform rain in
// it at all, which is why the footer carries the caveat rather than leaving
// the player to find out.
using System;
using System.Collections.Generic;

namespace HopelessVolumetrics
{
    /// <summary>The resolved colours for one screen: the block's ink and
    /// background, and either the weather palette or a monochrome version of
    /// it.</summary>
    public struct Theme
    {
        public int Ground, Ink, Chrome, Faint;
        public int Warm, Cool, Freeze, Rain, Storm, Night;
        public IconPal Icon;

        public static Theme From(int ink, int ground, bool mono)
        {
            var t = new Theme();
            t.Ink = ink;
            t.Ground = ground;
            t.Chrome = Hue.Dim(ink, 0.58);
            t.Faint = Hue.Dim(ink, 0.30);
            t.Night = Hue.Mix(ground, 0xFFFFFF, 0.06);
            if (mono)
            {
                t.Warm = ink;
                t.Cool = Hue.Dim(ink, 0.70);
                t.Freeze = Hue.Dim(ink, 0.85);
                t.Rain = Hue.Dim(ink, 0.75);
                t.Storm = ink;
                t.Icon = IconPal.Mono(ink);
            }
            else
            {
                t.Warm = Pal.Warm;
                t.Cool = Pal.Cool;
                t.Freeze = Pal.Freeze;
                t.Rain = Pal.Rain;
                t.Storm = Pal.Bolt;
                t.Icon = IconPal.Colour();
            }
            return t;
        }
    }

    public static class WeatherFace
    {
        /// <summary>Smallest surface the full page is offered on. Below it the
        /// page would be legible only to whoever built it.</summary>
        public const float FullMinW = 256f, FullMinH = 248f;
        public const float NowMinH = 128f;

        /// <summary>What Page=Auto means on this surface. Decided from the
        /// surface, not from the block type: a wide LCD and a cockpit screen of
        /// the same pixel size should get the same page.</summary>
        public static Page Choose(float w, float h, ScreenOptions o)
        {
            if (o != null && o.Page != Page.Auto) return o.Page;
            if (w >= FullMinW && h >= FullMinH) return Page.Full;
            // A letterbox: two or more to one and not tall enough for the full
            // page. The hour chart is the one page that is BETTER wide.
            if (h >= 96f && w >= h * 2.0f) return Page.Hours;
            if (h >= NowMinH && w >= 192f) return Page.Now;
            return Page.Clock;
        }

        public static void Build(Canvas c, WeatherFrame f, ScreenOptions o)
        {
            if (o == null) o = new ScreenOptions();
            var th = Theme.From(c.Fg, c.Bg, o.Mono);
            c.Rect(c.Full, th.Ground);
            if (f == null || !f.Valid)
            {
                Trouble(c, th, f == null ? "no planet" : f.Why);
                return;
            }
            float u = Math.Min(c.W, c.H) / 512f;
            if (u < 0.2f) u = 0.2f;
            Box page = c.Full.Inset(6f * u);
            switch (Choose(c.W, c.H, o))
            {
                case Page.Clock: PageClock(c, page, f, o, th, u); break;
                case Page.Now: PageNow(c, page, f, o, th, u); break;
                case Page.Hours: PageHours(c, page, f, o, th, u); break;
                case Page.Days: PageDays(c, page, f, o, th, u); break;
                default: PageFull(c, page, f, o, th, u); break;
            }
        }

        // ---- pages ---------------------------------------------------------

        static void PageFull(Canvas c, Box page, WeatherFrame f,
                             ScreenOptions o, Theme th, float u)
        {
            // A GAP BETWEEN EVERY BAND. Each section is cut, then shrunk by
            // the gap before anything is drawn in it, so no section can ever
            // touch the next even when a label is fitted to the full height of
            // its own box.
            float gap = Math.Max(2f, 4f * u);
            Box rest;
            Box head = page.CutTop(page.H * 0.085f, out rest);
            Header(c, head, f, th, u, "HOPELESS WEATHER");
            Box clock = rest.CutTop(rest.H * 0.20f, out rest);
            ClockBand(c, clock.Inset(0f, gap * 0.5f, 0f, gap), f, o, th, u);
            Box now = rest.CutTop(rest.H * 0.285f, out rest);
            NowBand(c, now.Inset(0f, 0f, 0f, gap), f, o, th, u);
            Box foot = rest.CutBottom(Math.Max(10f, rest.H * 0.11f), out rest);
            Box hours = rest.CutTop(rest.H * 0.50f, out rest);
            HoursChart(c, hours.Inset(0f, 0f, 0f, gap * 0.5f), f, o, th, u,
                       true);
            DaysStrip(c, rest.Inset(0f, gap * 0.5f, 0f, 0f), f, o, th, u);
            Footer(c, foot.Inset(0f, gap * 0.4f, 2f * u, 0f), f, th, u);
        }

        static void PageNow(Canvas c, Box page, WeatherFrame f,
                            ScreenOptions o, Theme th, float u)
        {
            Box rest;
            Box head = page.CutTop(page.H * 0.13f, out rest);
            Header(c, head, f, th, u,
                   "NOW  " + ClockOf(f.DayFraction, o.TwelveHour));
            NowBand(c, rest.Inset(0f, Math.Max(2f, 4f * u), 0f, 0f), f, o, th, u);
        }

        static void PageHours(Canvas c, Box page, WeatherFrame f,
                              ScreenOptions o, Theme th, float u)
        {
            Box rest;
            Box head = page.CutTop(Math.Max(12f, page.H * 0.14f), out rest);
            Header(c, head, f, th, u, "NEXT "
                + (int)Math.Round(f.Hourly.Count > 0
                    ? f.Hourly[f.Hourly.Count - 1].HoursAhead : 12.0) + " HOURS");
            HoursChart(c, rest.Inset(0f, Math.Max(2f, 5f * u), 0f, 0f), f, o,
                       th, u, true);
        }

        static void PageDays(Canvas c, Box page, WeatherFrame f,
                             ScreenOptions o, Theme th, float u)
        {
            Box rest;
            Box head = page.CutTop(Math.Max(12f, page.H * 0.12f), out rest);
            Header(c, head, f, th, u, f.Daily.Count + "-DAY OUTLOOK");
            Box foot = rest.CutBottom(Math.Max(10f, rest.H * 0.09f), out rest);
            DaysStrip(c, rest.Inset(0f, Math.Max(2f, 4f * u), 0f, 0f), f, o,
                      th, u);
            Footer(c, foot, f, th, u);
        }

        static void PageClock(Canvas c, Box page, WeatherFrame f,
                              ScreenOptions o, Theme th, float u)
        {
            Box rest;
            Box top = page.CutTop(page.H * 0.52f, out rest);
            string t = ClockOf(f.DayFraction, o.TwelveHour);
            c.Label(top, t, c.FitBox(t, top, 8f, 0.25f, 0.92f), th.Ink,
                    Align.Center);
            Box line2 = rest.CutTop(rest.H * 0.42f, out rest);
            string d = Calendar.ShortDate(f.Date);
            c.Label(line2, d, c.FitBox(d, line2, 3f, 0.2f, 0.85f), th.Chrome,
                    Align.Center);
            string s3 = f.Date.SeasonName + "  " + Temp(f.Now.TempC, o.Fahrenheit);
            c.Label(rest, s3, c.FitBox(s3, rest, 2f, 0.2f, 0.85f), th.Chrome,
                    Align.Center);
        }

        static void Trouble(Canvas c, Theme th, string why)
        {
            Box b = c.Full.Inset(8f);
            Box rest;
            Box top = b.CutTop(b.H * 0.5f, out rest);
            c.Label(top, "HOPELESS WEATHER",
                    c.FitBox("HOPELESS WEATHER", top, 0.9f, 0.2f, 0.7f),
                    th.Ink, Align.Center);
            string w2 = why ?? "";
            c.Label(rest, w2, c.FitBox(w2, rest, 0.7f, 0.2f, 0.5f), th.Chrome,
                    Align.Center);
        }

        // ---- bands ---------------------------------------------------------

        static void Header(Canvas c, Box b, WeatherFrame f, Theme th, float u,
                           string title)
        {
            Box rest;
            Box rule = b.CutBottom(Math.Max(1.5f, 2f * u), out rest);
            string right = f.Place + "  " + f.Date.SeasonName;
            float sc = c.FitBox(title + "   " + right, rest, 1.0f, 0.2f, 0.9f);
            c.Label(rest, title, sc, th.Ink, Align.Left);
            c.Label(rest, right, sc, th.Chrome, Align.Right);
            c.Rule(rule, Math.Max(1.5f, 2f * u), th.Chrome, 255);
        }

        /// <summary>The time, the date, and the sun's day as an arc.</summary>
        static void ClockBand(Canvas c, Box b, WeatherFrame f, ScreenOptions o,
                              Theme th, float u)
        {
            Box right, left = b.CutLeft(b.W * 0.52f, out right);
            left = left.Inset(0f, 2f * u, 4f * u, 2f * u);

            Box lrest;
            Box big = left.CutTop(left.H * 0.56f, out lrest);
            string t = ClockOf(f.DayFraction, o.TwelveHour);
            c.Label(big, t, c.FitBox(t, big, 4.5f, 0.3f, 0.98f), th.Ink,
                    Align.Left);

            Box l2 = lrest.CutTop(lrest.H * 0.5f, out lrest);
            string d = Calendar.ShortDate(f.Date);
            c.Label(l2, d, c.FitBox(d, l2, 1.4f, 0.2f, 0.9f), th.Chrome,
                    Align.Left);

            string cyc = "day " + f.DayNumber.ToString("F1") + " of "
                       + f.LoopYears + "y cycle";
            c.Label(lrest, cyc, c.FitBox(cyc, lrest, 0.9f, 0.18f, 0.85f),
                    th.Faint, Align.Left);

            SunArc(c, right, f, o, th, u);
        }

        /// <summary>Current conditions: the glyph, the temperature, the three
        /// numbers that matter, and the wind.</summary>
        static void NowBand(Canvas c, Box b, WeatherFrame f, ScreenOptions o,
                            Theme th, float u)
        {
            // THE GLYPH COMES FROM THE MODEL'S OWN VERDICT, not from a
            // second guess at it: the kind and the phase were decided by
            // walking a particle down the real profile.
            var sky = SkyIcon.For(f.Now.Kind, f.Now.Phase, f.Now.Daylight);
            Box rest;
            Box icon = b.CutLeft(Math.Min(b.W * 0.26f, b.H * 0.95f), out rest);
            SkyIcon.Draw(c, icon.Inset(2f * u), sky, th.Ground, th.Icon);

            bool rose = o.Rose && rest.W > 120f * u && rest.H > 80f * u;
            Box roseBox = new Box();
            if (rose)
                roseBox = rest.CutRight(Math.Min(rest.W * 0.32f, rest.H * 0.98f),
                                        out rest);
            rest = rest.Inset(4f * u, 0f, 4f * u, 0f);

            Box text;
            Box temp = rest.CutTop(rest.H * 0.52f, out text);
            // The word first, so the temperature is fitted to what is LEFT and
            // cannot print through it.
            Box word = temp.CutRight(temp.W * 0.40f, out temp);
            string nm = SkyIcon.Name(sky);
            c.Label(word, nm, c.FitBox(nm, word, 1.0f, 0.2f, 0.5f), th.Chrome,
                    Align.Right);
            string tt = Temp(f.Now.TempC, o.Fahrenheit);
            c.Label(temp, tt, c.FitBox(tt, temp, 3.6f, 0.3f, 0.95f),
                    TempColour(f.Now.TempC, th), Align.Left);

            int lines = 3;
            float ls = Math.Min(0.95f, text.H / (lines * c.LineH));
            if (ls < 0.2f) ls = 0.2f;
            Box lrest = text;
            Box r1 = lrest.CutTop(text.H / lines, out lrest);
            string d1 = "dew " + Temp(f.Now.DewPointC, o.Fahrenheit)
                      + "   cloud " + Report.Oktas(f.Now.CloudCover);
            c.Label(r1, d1, Math.Min(ls, c.FitBox(d1, r1, ls, 0.18f, 0.9f)),
                    th.Chrome, Align.Left);
            Box r2 = lrest.CutTop(text.H / lines, out lrest);
            string d2 = "base " + f.Now.CloudBaseM.ToString("F0") + "m"
                      + (f.Now.CloudTopM > f.Now.CloudBaseM + 1.0
                        ? "   top " + f.Now.CloudTopM.ToString("F0") + "m" : "");
            c.Label(r2, d2, Math.Min(ls, c.FitBox(d2, r2, ls, 0.18f, 0.9f)),
                    th.Chrome, Align.Left);
            string wet = f.Now.RainMmPerHour >= 0.005
                ? Precipitation.Name(f.Now.Phase) + " "
                  + f.Now.RainMmPerHour.ToString("F2") + "mm/h"
                : WeatherTypes.Name(f.Now.Kind);
            if (f.Now.FlashesPerMinute > 0.05)
                wet += "   " + f.Now.FlashesPerMinute.ToString("F1") + " fl/min";
            c.Label(lrest, wet,
                    Math.Min(ls, c.FitBox(wet, lrest, ls, 0.18f, 0.9f)),
                    f.Now.FlashesPerMinute > 0.5 ? th.Storm
                        : (f.Now.RainMmPerHour >= 0.05 ? th.Rain : th.Faint),
                    Align.Left);

            if (rose) Rose(c, roseBox, f, th, u);
        }

        // ---- the sun's day -------------------------------------------------

        static void SunArc(Canvas c, Box b, WeatherFrame f, ScreenOptions o,
                           Theme th, float u)
        {
            Box rest;
            Box labels = b.CutBottom(Math.Max(8f, b.H * 0.26f), out rest);
            float base_ = rest.Bottom - 1f;
            float rx = rest.W * 0.44f;
            float ry = Math.Min(rest.H * 0.82f, rx * 0.62f);
            float cx = rest.Cx;
            float thick = Math.Max(1.5f, 2f * u);

            c.Rect(rest.X, base_ - thick * 0.5f, rest.W, thick, th.Faint, 255);

            if (f.SunriseFraction < 0.0)
            {
                // No sunrise and no sunset here today. Say so instead of
                // printing a time that does not exist.
                string word = f.PolarDay ? "sun never sets" : "sun never rises";
                c.Label(rest, word, c.FitBox(word, rest, 0.9f, 0.18f, 0.5f),
                        f.PolarDay ? th.Icon.Sun : th.Chrome, Align.Center);
                string p2 = f.PolarDay ? "polar day" : "polar night";
                c.Label(labels, p2, c.FitBox(p2, labels, 0.6f, 0.18f, 0.9f),
                        th.Faint, Align.Center);
                return;
            }

            // The arc, left to right, sunrise to sunset.
            const int Seg = 16;
            float px = 0f, py = 0f;
            for (int i = 0; i <= Seg; i++)
            {
                double a = Math.PI * i / Seg;
                float x = cx - rx * (float)Math.Cos(a);
                float y = base_ - ry * (float)Math.Sin(a);
                if (i > 0) c.Line(px, py, x, y, thick, th.Chrome, 255);
                px = x; py = y;
            }

            // Where the sun is now. Outside the daylight hours it sits on the
            // horizon at the end it has gone past, dimmed, so the arc still
            // reads as "the day is over" rather than as missing data.
            double day = f.SunsetFraction - f.SunriseFraction;
            double t = day > 1e-6
                ? (f.DayFraction - f.SunriseFraction) / day : 0.5;
            bool up = t >= 0.0 && t <= 1.0;
            if (t < 0.0) t = 0.0; if (t > 1.0) t = 1.0;
            float sx = cx - rx * (float)Math.Cos(Math.PI * t);
            float sy = base_ - (up ? ry * (float)Math.Sin(Math.PI * t) : 0f);
            float r = Math.Max(2.5f, Math.Min(rest.H * 0.22f, rx * 0.12f));
            SkyIcon.Disc(c, sx, sy, r, up ? th.Icon.Sun
                                          : Hue.Dim(th.Icon.Sun, 0.4), 255);

            Box lrest;
            Box l = labels.CutLeft(labels.W * 0.5f, out lrest);
            float es = Math.Min(c.FitBox("up 00:00a", l, 0.75f, 0.18f, 0.9f),
                                c.FitBox("dn 00:00a", lrest, 0.75f, 0.18f, 0.9f));
            c.Label(l, "up " + ClockOf(f.SunriseFraction, o.TwelveHour), es,
                    th.Faint, Align.Left);
            c.Label(lrest, "dn " + ClockOf(f.SunsetFraction, o.TwelveHour), es,
                    th.Faint, Align.Right);
        }

        /// <summary>A compass with the wind flying across it. The ARROW points
        /// the way the air moves; the WORD is where it comes from, which is the
        /// convention everyone who sails or flies already has.</summary>
        static void Rose(Canvas c, Box b, WeatherFrame f, Theme th, float u)
        {
            Box rest;
            Box under = b.CutBottom(Math.Max(8f, b.H * 0.22f), out rest);
            float r = Math.Min(rest.W, rest.H) * 0.46f;
            float cx = rest.Cx, cy = rest.Cy;
            float thick = Math.Max(1.2f, 1.6f * u);

            const int Seg = 16;
            float px = 0f, py = 0f;
            for (int i = 0; i <= Seg; i++)
            {
                double a = 2.0 * Math.PI * i / Seg;
                float x = cx + r * (float)Math.Cos(a);
                float y = cy + r * (float)Math.Sin(a);
                if (i > 0) c.Line(px, py, x, y, thick, th.Faint, 255);
                px = x; py = y;
            }
            float ks = Math.Min(0.6f, r / (2.2f * c.CharW));
            if (ks > 0.18f)
            {
                c.Text("N", cx, cy - r * 0.82f - c.LineH * ks * 0.5f, ks,
                       th.Faint, Align.Center);
                c.Text("S", cx, cy + r * 0.82f - c.LineH * ks * 0.5f, ks,
                       th.Faint, Align.Center);
                c.Text("W", cx - r * 0.82f, cy - c.LineH * ks * 0.5f, ks,
                       th.Faint, Align.Center);
                c.Text("E", cx + r * 0.82f, cy - c.LineH * ks * 0.5f, ks,
                       th.Faint, Align.Center);
            }

            // Screen y runs DOWN and the model's heading runs anticlockwise
            // from east, so the screen angle is its negative. Getting this
            // wrong turns every northerly into a southerly.
            double h = f.Now.WindHeadingRad;
            float ax = (float)Math.Cos(h), ay = -(float)Math.Sin(h);
            float len = r * 0.72f;
            float at = Math.Max(2f, r * 0.14f);
            c.Line(cx - ax * len, cy - ay * len, cx + ax * len * 0.55f,
                   cy + ay * len * 0.55f, at, th.Ink, 255);
            // The head: two short bars swept back from the tip.
            float tipx = cx + ax * len, tipy = cy + ay * len;
            double sa = Math.Atan2(ay, ax);
            for (int s = -1; s <= 1; s += 2)
            {
                double ba = sa + Math.PI + s * 0.5;
                c.Line(tipx, tipy,
                       tipx + (float)Math.Cos(ba) * r * 0.34f,
                       tipy + (float)Math.Sin(ba) * r * 0.34f,
                       at, th.Ink, 255);
            }
            c.Line(cx + ax * len * 0.55f, cy + ay * len * 0.55f, tipx, tipy,
                   at, th.Ink, 255);

            string w = f.Now.WindSpeedMs.ToString("F1") + " "
                     + Report.WindFrom(f.Now.WindHeadingRad)
                     + " F" + Report.Beaufort(f.Now.WindSpeedMs);
            c.Label(under, w, c.FitBox(w, under, 0.8f, 0.16f, 0.9f), th.Chrome,
                    Align.Center);
        }

        // ---- the hour chart ------------------------------------------------

        /// <summary>Cloud hangs from the top, rain rises from the bottom, and
        /// the temperature is a line across the middle. Night is a darker
        /// column behind all three.</summary>
        static void HoursChart(Canvas c, Box b, WeatherFrame f, ScreenOptions o,
                               Theme th, float u, bool labels)
        {
            var hs = f.Hourly;
            if (hs == null || hs.Count < 2) return;
            Box plot = b, axis = new Box();
            if (labels)
                axis = b.CutBottom(Math.Max(9f, b.H * 0.17f), out plot);
            Box scaleCol = plot.CutLeft(Math.Min(plot.W * 0.16f,
                                c.CharW * 0.55f * 5f), out plot);
            plot = plot.Inset(2f * u, 2f * u, 2f * u, 0f);

            double tlo, thi;
            f.HourRange(out tlo, out thi);
            double rainMax = f.PeakHourRain();

            int n = hs.Count;
            float cw = plot.W / n;
            float cloudH = plot.H * 0.34f;
            float rainH = plot.H * 0.26f;

            // night, then cloud, then rain: back to front.
            for (int i = 0; i < n; i++)
            {
                float x = plot.X + i * cw;
                if (!hs[i].Daylight)
                    c.Rect(x, plot.Y, cw, plot.H, th.Night, 255);
            }
            for (int i = 0; i < n; i++)
            {
                float x = plot.X + i * cw;
                double cover = hs[i].CloudCover;
                if (cover <= 0.001) continue;
                float hgt = (float)(cover * cloudH);
                int col = Hue.Mix(th.Icon.CloudDark, th.Icon.CloudLit,
                                  Math.Min(1.0, cover));
                c.Rect(x + cw * 0.08f, plot.Y, cw * 0.84f, hgt, col, 255);
            }
            for (int i = 0; i < n; i++)
            {
                float x = plot.X + i * cw;
                double rain = hs[i].RainMmPerHour;
                if (rain < 0.02) continue;
                float hgt = (float)(Math.Min(1.0, rain / rainMax) * rainH);
                c.Rect(x + cw * 0.22f, plot.Bottom - hgt, cw * 0.56f, hgt,
                       th.Rain, 255);
                if (hs[i].Storm)
                    c.Rect(x + cw * 0.38f, plot.Bottom - hgt - 4f * u,
                           cw * 0.24f, 3f * u, th.Storm, 255);
            }

            // The temperature band is the middle of the plot, clear of both.
            Box band = new Box(plot.X, plot.Y + cloudH * 0.55f, plot.W,
                               plot.H - cloudH * 0.55f - rainH * 0.70f);
            float thick = Math.Max(1.8f, 2.4f * u);
            if (tlo < 0.0 && thi > 0.0)
            {
                float zy = band.Bottom - (float)((0.0 - tlo) / (thi - tlo)) * band.H;
                c.Dotted(band.X, band.Right, zy, Math.Max(1f, 1.4f * u),
                         Math.Max(2f, 4f * u), th.Freeze, 255);
            }
            float lx = 0f, ly = 0f;
            for (int i = 0; i < n; i++)
            {
                float x = plot.X + (i + 0.5f) * cw;
                float y = band.Bottom
                        - (float)((hs[i].TempC - tlo) / (thi - tlo)) * band.H;
                if (i > 0) c.Line(lx, ly, x, y, thick, th.Warm, 255);
                lx = x; ly = y;
            }
            for (int i = 0; i < n; i++)
            {
                float x = plot.X + (i + 0.5f) * cw;
                float y = band.Bottom
                        - (float)((hs[i].TempC - tlo) / (thi - tlo)) * band.H;
                SkyIcon.Disc(c, x, y, Math.Max(1.6f, thick * 0.9f),
                             TempColour(hs[i].TempC, th), 255);
            }

            // The scale: the band's two ends, which is all a reader needs to
            // put a number on the line's shape.
            float ss = Math.Min(0.6f, c.FitScale(Temp(thi, o.Fahrenheit),
                                     scaleCol.W, 0.6f, 0.18f));
            ss = Math.Min(ss, band.H * 0.28f / Math.Max(1f, c.LineH));
            if (ss > 0.14f)
            {
                c.Text(Temp(thi, o.Fahrenheit), scaleCol.Right,
                       band.Y - c.LineH * ss * 0.2f, ss, th.Faint, Align.Right);
                c.Text(Temp(tlo, o.Fahrenheit), scaleCol.Right,
                       band.Bottom - c.LineH * ss * 0.8f, ss, th.Faint,
                       Align.Right);
            }

            if (!labels) return;
            // Hour labels, thinned until they fit: never overlapping, which is
            // why the step is computed from the measured width rather than
            // picked.
            float need = c.CharW * 0.55f * 5f;
            int step = Math.Max(1, (int)Math.Ceiling(need / Math.Max(1f, cw)));
            float hsz = c.FitBox("00:00a", new Box(0f, 0f, cw * step * 0.92f,
                                     axis.H), 0.55f, 0.14f, 0.95f);
            for (int i = 0; i < n; i += step)
            {
                // CLAMPED to the plot, because the last label is centred on
                // the last column and half of it hangs off the right-hand edge
                // of a narrow screen otherwise. Found by the containment test
                // at 160x120, which is the smallest surface anyone puts a
                // script on.
                string lab = ClockOf(hs[i].DayFraction, o.TwelveHour);
                float half = c.TextWidth(lab, hsz) * 0.5f;
                float x = plot.X + (i + 0.5f) * cw;
                if (x - half < b.X) x = b.X + half;
                if (x + half > b.Right) x = b.Right - half;
                c.Text(lab, x, axis.Y + (axis.H - c.LineH * hsz) * 0.5f, hsz,
                       th.Faint, Align.Center);
            }
        }

        // ---- the five days -------------------------------------------------

        static void DaysStrip(Canvas c, Box b, WeatherFrame f, ScreenOptions o,
                              Theme th, float u)
        {
            var ds = f.Daily;
            if (ds == null || ds.Count == 0) return;
            double lo, hi;
            f.DayRange(out lo, out hi);
            int n = ds.Count;
            float gap = Math.Max(1f, 3f * u);
            for (int i = 0; i < n; i++)
            {
                Box col = b.Column(i, n, gap);
                Box rest;
                // Fractions of the COLUMN, so every day gets the same shape
                // whatever the strip's height: name, glyph, the range bar,
                // the two numbers.
                Box name = col.CutTop(col.H * 0.17f, out rest);
                Box icon = rest.CutTop(rest.H * 0.38f, out rest);
                Box nums = rest.CutBottom(rest.H * 0.36f, out rest);
                Box bar = rest;

                string lab = Calendar.MonthShort[Math.Max(ds[i].Date.Month - 1, 0)]
                           + " " + ds[i].Date.DayOfMonth;
                c.Label(name, lab, c.FitBox(lab, name, 0.7f, 0.14f, 0.95f),
                        i == 0 ? th.Ink : th.Chrome, Align.Center);

                // The glyph is fed the day's MEAN rain rate over its daylight
                // hours, not its total: a day with 2 mm spread over fourteen
                // hours is drizzle, and a day with 2 mm in one hour is a
                // shower, and they should not get the same picture.
                var sky = SkyIcon.Pick(ds[i].MeanCover,
                              ds[i].RainMm / Math.Max(1.0, ds[i].DaylightHours),
                              ds[i].PeakFlashesPerMin, true,
                              (ds[i].MaxTempC + ds[i].MinTempC) * 0.5);
                float d = Math.Min(icon.H, col.W * 0.86f);
                SkyIcon.Draw(c, new Box(icon.Cx - d * 0.5f, icon.Y, d,
                                        Math.Min(d, icon.H)), sky, th.Ground,
                             th.Icon);

                // A bar on a track. The track is the whole week's range, so a
                // short bar high up reads as a cold bright day at a glance and
                // the numbers underneath only confirm it.
                bar = bar.Inset(0f, Math.Max(1f, 2f * u), 0f,
                                Math.Max(1f, 2f * u));
                float bw = Math.Max(3f, Math.Min(col.W * 0.34f, 18f * u));
                c.Rect(bar.Cx - bw * 0.18f, bar.Y, bw * 0.36f, bar.H,
                       Hue.Dim(th.Faint, 0.7), 255);
                float y0 = bar.Bottom - (float)((ds[i].MinTempC - lo) / (hi - lo)) * bar.H;
                float y1 = bar.Bottom - (float)((ds[i].MaxTempC - lo) / (hi - lo)) * bar.H;
                if (y1 > y0) { float t = y0; y0 = y1; y1 = t; }
                if (y1 < bar.Y) y1 = bar.Y;
                if (y0 > bar.Bottom) y0 = bar.Bottom;
                float cap = Math.Max(1.5f, 2.5f * u);
                c.Rect(bar.Cx - bw * 0.5f, y1, bw, Math.Max(cap * 2f, y0 - y1),
                       Hue.Mix(th.Cool, th.Warm, 0.45), 255);
                c.Rect(bar.Cx - bw * 0.5f, y1, bw, cap, th.Warm, 255);
                c.Rect(bar.Cx - bw * 0.5f,
                       Math.Max(y1 + cap, y0 - cap), bw, cap, th.Cool, 255);

                // Rain, where there is any, sits on the bar's own column.
                if (ds[i].RainMm >= 0.1)
                {
                    string rr = ds[i].RainMm.ToString("F1");
                    Box wet = new Box(bar.X, bar.Bottom - c.LineH * 0.4f,
                                      bar.W, c.LineH * 0.4f);
                    c.Label(wet, rr, c.FitBox(rr, wet, 0.5f, 0.12f, 0.95f),
                            th.Rain, Align.Center);
                }
                if (ds[i].StormHours > 0.5)
                    c.Rect(bar.Cx + bw * 0.6f, bar.Y, Math.Max(2f, 3f * u),
                           bar.H * 0.3f, th.Storm, 255);

                string num = ds[i].MaxTempC.ToString("F0") + "/"
                           + ds[i].MinTempC.ToString("F0");
                c.Label(nums, num, c.FitBox("-99/-99", nums, 0.65f, 0.12f, 0.9f),
                        th.Chrome, Align.Center);
            }
        }

        static void Footer(Canvas c, Box b, WeatherFrame f, Theme th, float u)
        {
            Box right, left = b.CutLeft(b.W * 0.62f, out right);
            string s = "(" + Forecast.RainCaveat + ")";
            string r = "sun " + f.SunElevationDeg.ToString("F0") + " deg";
            float sc = Math.Min(c.FitBox(s, left, 0.65f, 0.14f, 0.95f),
                                c.FitBox(r, right, 0.65f, 0.14f, 0.95f));
            c.Label(left, s, sc, th.Faint, Align.Left);
            c.Label(right, r, sc, th.Faint, Align.Right);
        }

        // ---- small shared things -------------------------------------------

        static int TempColour(double tc, Theme th)
        {
            if (tc <= 0.0) return th.Freeze;
            double k = tc / 30.0;
            if (k > 1.0) k = 1.0;
            return Hue.Mix(th.Cool, th.Warm, k);
        }

        /// <summary>A temperature, in whichever unit the screen is set to.
        /// There is no degree sign anywhere in this plugin: the shipped source
        /// is ASCII, and an LCD font that has not got the glyph draws a box.
        /// </summary>
        public static string Temp(double tc, bool fahrenheit)
        {
            if (fahrenheit) return (tc * 9.0 / 5.0 + 32.0).ToString("F0") + "F";
            return tc.ToString("F0") + "C";
        }

        public static string ClockOf(double fraction, bool twelveHour)
        {
            if (!twelveHour) return Calendar.ClockString(fraction);
            double f = fraction - Math.Floor(fraction);
            int mins = (int)Math.Round(f * 24.0 * 60.0);
            if (mins >= 1440) mins -= 1440;
            int h = mins / 60, m = mins % 60;
            string ap = h < 12 ? "a" : "p";
            int h12 = h % 12; if (h12 == 0) h12 = 12;
            return h12.ToString("00") + ":" + m.ToString("00") + ap;
        }
    }
}
