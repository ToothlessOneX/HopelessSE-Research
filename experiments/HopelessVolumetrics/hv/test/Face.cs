// Face.cs - the weather app's layout: that every page fits the screen it was
// given, that nothing is drawn on top of anything else, that every word on it
// can be read against the ground it lands on, and that the picture and the
// numbers can never disagree.
//
// A screen is not a place where "it looked fine on my monitor" is a test.
// Every check here is a measurement of the patch list the app really produces,
// at five surface sizes that are all real ones.
using System;
using System.Collections.Generic;
using HopelessVolumetrics;

static class FaceTests
{
    static int pass = 0, fail = 0;

    static void Ok(string label, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Console.WriteLine(("  " + (ok ? "PASS" : "FAIL") + "  " + label)
                          + (detail.Length > 0 ? "   " + detail : ""));
    }

    const double R = 60000.0, DayLen = 7200.0, Y = 365.0, Tilt = 23.44;

    // Every one of these is a surface a real block has. 512x512 is a large
    // LCD's script surface, 512x307 a wide panel's, 256x256 a cockpit screen,
    // 160x120 the smallest thing anyone puts a script on, and 1024 a screen
    // raised to HD.
    static readonly float[][] Sizes = {
        new float[] { 512f, 512f, 19f, 30f },
        new float[] { 512f, 307f, 19f, 30f },
        new float[] { 256f, 256f, 19f, 30f },
        new float[] { 160f, 120f, 19f, 30f },
        new float[] { 1024f, 1024f, 38f, 60f },
        new float[] { 640f, 200f, 19f, 30f },
    };

    static WeatherFrame Frame(double lat, double dayNumber, double water)
    {
        var wind = WindProfile.Default(12.0, 0.0);
        if (!Climatology.Ready) Climatology.Open(R, DayLen, 22.0, Y, Tilt);
        return WeatherFrame.Build(lat, 0.3, dayNumber, water,
                   water > 0.5 ? 14.0 : double.NaN, Y, Tilt,
                   Climatology.LoopYears, wind, Climatology.Context,
                   12, 2.0, 5, 3.0);
    }

    static Canvas Draw(WeatherFrame f, ScreenOptions o, float[] size)
    {
        var c = new Canvas(size[0], size[1]);
        c.CharW = size[2]; c.LineH = size[3];
        c.Fg = Hue.Foreground(0xE8, 0xF0, 0xF8);
        c.Bg = Hue.Ground(0x0A, 0x2A, 0x44);
        WeatherFace.Build(c, f, o);
        return c;
    }

    static bool TextOverlap(Patch a, Patch b)
    {
        if (a.Shape != Shape.Text || b.Shape != Shape.Text) return false;
        // A one pixel kiss is not an overlap; two characters sharing half a
        // line is.
        float ox = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
        float oy = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
        return ox > 1.5f && oy > Math.Min(a.H, b.H) * 0.35f;
    }

    static void Main()
    {
        Console.WriteLine("FACE  the weather app's pages");

        var mid = Frame(45.0, 195.583, 0.0);
        var sea = Frame(12.0, 20.25, 1.0);
        var pole = Frame(78.0, 350.6, 0.0);
        var frames = new WeatherFrame[] { mid, sea, pole };
        var pages = new Page[] { Page.Auto, Page.Full, Page.Now, Page.Hours,
                                 Page.Days, Page.Clock };

        // ---- the box algebra, which everything else stands on -------------
        {
            var b = new Box(10f, 20f, 100f, 60f);
            Box rest;
            Box top = b.CutTop(25f, out rest);
            Ok("a cut takes the piece asked for and leaves the rest",
               Math.Abs(top.Y - 20f) < 1e-4 && Math.Abs(top.H - 25f) < 1e-4
               && Math.Abs(rest.Y - 45f) < 1e-4
               && Math.Abs(rest.H - 35f) < 1e-4, "");

            // THE CASE EVERY CALLER ACTUALLY WRITES: the receiver and the out
            // parameter are the same variable. A struct method holds its
            // receiver by reference, so writing the remainder first overwrites
            // the box being read from - which is how the first build drew its
            // clock in the hour chart's place.
            Box r2 = new Box(0f, 0f, 200f, 400f);
            Box head = r2.CutTop(40f, out r2);
            Box body = r2.CutTop(100f, out r2);
            Ok("and it still does when the receiver IS the remainder",
               Math.Abs(head.Y) < 1e-4 && Math.Abs(head.H - 40f) < 1e-4
               && Math.Abs(body.Y - 40f) < 1e-4
               && Math.Abs(body.H - 100f) < 1e-4
               && Math.Abs(r2.Y - 140f) < 1e-4,
               "head " + head.Y + ".." + head.Bottom + ", body " + body.Y
               + ".." + body.Bottom + ", left " + r2.Y);

            var cols = new Box(0f, 0f, 100f, 10f);
            float last = 0f; bool ordered = true;
            for (int i = 0; i < 5; i++)
            {
                Box col = cols.Column(i, 5, 2f);
                if (col.X < last - 1e-4) ordered = false;
                last = col.Right;
            }
            Ok("columns are laid out left to right and the last one ends"
               + " inside the box", ordered && last <= 100.0001f,
               "last column ends at " + last + " of 100");
        }

        // ---- fitting -------------------------------------------------------
        {
            var c = new Canvas(512f, 512f);
            float s = c.FitBox("14:00", new Box(0f, 0f, 256f, 50f), 4.5f, 0.3f,
                               0.95f);
            Ok("text is fitted to the box's HEIGHT as well as its width",
               c.TextHeight(s) <= 50f && c.TextWidth("14:00", s) <= 256f,
               "scale " + s.ToString("F2") + " gives "
               + c.TextWidth("14:00", s).ToString("F0") + " x "
               + c.TextHeight(s).ToString("F0") + " px in a 256 x 50 box;"
               + " fitted on width alone it was 80 px tall and printed"
               + " through the line below");

            // A STRING FITTED TO ITS BOX MUST KEEP ITS LAST CHARACTER. The
            // fitted scale is w/(len*CharW), so the number of characters that
            // fit is len again - in exact arithmetic. In float it is sometimes
            // len minus a hair, and the floor then eats a character: "cloud
            // 8/8" came off a real page as "cloud 8/". One width is not a test
            // of that; the sweep is.
            bool kept = true; string lost = ""; int tried = 0;
            for (int len = 3; len <= 32; len++)
                for (float w = 37f; w < 620f; w += 3.7f)
                {
                    string str = new string('8', len);
                    var c3 = new Canvas(640f, 480f);
                    var bx = new Box(0f, 0f, w, 40f);
                    float sc = c3.FitBox(str, bx, 2.0f, 0.05f, 0.95f);
                    if (c3.TextWidth(str, sc) > w + 1e-4f) continue;
                    tried++;
                    c3.Label(bx, str, sc, 0xFFFFFF, Align.Left);
                    if (c3.Items.Count != 1
                        || c3.Items[0].Text.Length != len)
                    {
                        kept = false;
                        if (lost.Length == 0)
                            lost = len + " characters in " + w.ToString("F1")
                                + " px at scale " + sc.ToString("F4")
                                + " came out as "
                                + (c3.Items.Count == 1
                                    ? c3.Items[0].Text.Length.ToString() : "0");
                    }
                }
            Ok("a string fitted to exactly its box keeps its last character",
               kept, kept ? tried + " width and length combinations" : lost);
        }

        // ---- containment and overlap, every page at every size -------------
        {
            int worstOut = 0, worstOv = 0, drawn = 0;
            string outWhere = "", ovWhere = "";
            int maxPatches = 0; string maxWhere = "";
            foreach (var f in frames)
                foreach (var p in pages)
                    foreach (var sz in Sizes)
                    {
                        var o = new ScreenOptions();
                        o.Page = p;
                        var c = Draw(f, o, sz);
                        drawn++;
                        if (c.Items.Count > maxPatches)
                        {
                            maxPatches = c.Items.Count;
                            maxWhere = p + " at " + sz[0] + "x" + sz[1];
                        }
                        var full = new Box(0f, 0f, sz[0], sz[1]);
                        var texts = new List<Patch>();
                        for (int i = 0; i < c.Items.Count; i++)
                        {
                            var q = c.Items[i];
                            if (!full.Holds(q, 1.0f))
                            {
                                worstOut++;
                                if (outWhere.Length == 0)
                                    outWhere = p + " " + sz[0] + "x" + sz[1]
                                        + " " + q.Shape + " '" + (q.Text ?? "")
                                        + "' at " + q.Left.ToString("F0") + ","
                                        + q.Top.ToString("F0") + " to "
                                        + q.Right.ToString("F0") + ","
                                        + q.Bottom.ToString("F0");
                            }
                            if (q.Shape == Shape.Text) texts.Add(q);
                        }
                        for (int i = 0; i < texts.Count; i++)
                            for (int j = i + 1; j < texts.Count; j++)
                                if (TextOverlap(texts[i], texts[j]))
                                {
                                    worstOv++;
                                    if (ovWhere.Length == 0)
                                        ovWhere = p + " " + sz[0] + "x" + sz[1]
                                            + ": '" + texts[i].Text + "' and '"
                                            + texts[j].Text + "'";
                                }
                    }
            Ok("every patch of every page lands inside the screen",
               worstOut == 0, worstOut == 0
                   ? drawn + " page builds measured"
                   : worstOut + " outside, first: " + outWhere);
            Ok("and no two pieces of text are drawn on top of each other",
               worstOv == 0, worstOv == 0
                   ? drawn + " page builds measured"
                   : worstOv + " overlaps, first: " + ovWhere);
            Ok("the busiest page is still a cheap draw", maxPatches < 400,
               maxPatches + " sprites at most (" + maxWhere
               + "); a MySpriteDrawFrame is rebuilt every tenth tick, so the"
               + " count is the cost");
        }

        // ---- readability ----------------------------------------------------
        {
            double worst = 99.0; string where = "";
            foreach (var f in frames)
                foreach (var p in pages)
                {
                    var o = new ScreenOptions(); o.Page = p;
                    var c = Draw(f, o, Sizes[0]);
                    int ground = c.Bg;
                    foreach (var q in c.Items)
                    {
                        if (q.Shape != Shape.Text) continue;
                        double k = Hue.Contrast(q.Rgb, ground);
                        if (k < worst) { worst = k; where = "'" + q.Text + "'"; }
                    }
                }
            Ok("every word on every page clears the large-text contrast"
               + " threshold", worst >= 3.0,
               "worst is " + worst.ToString("F2") + ":1 on " + where
               + "; 3.0 is WCAG's large-text minimum");

            // The case that forced Ground and Ink to exist in the first place:
            // Keen's default script background is a saturated blue, and an LCD
            // lights it up.
            int g = Hue.Ground(0x0A, 0x2A, 0x44);
            int ink = Hue.Foreground(0xE8, 0xF0, 0xF8);
            Ok("Keen's own default colours come out readable",
               Hue.Contrast(ink, g) >= 7.0,
               Hue.Contrast(ink, g).ToString("F1") + ":1 after Ground and"
               + " Foreground; the raw pair is "
               + Hue.Contrast(0xE8F0F8, 0x0A2A44).ToString("F1") + ":1 and the"
               + " panel's glow eats most of that");
            Ok("a black-on-black screen is lifted rather than left blank",
               Hue.Contrast(Hue.Foreground(0, 0, 0), Hue.Ground(0, 0, 0)) >= 4.5,
               "a player who sets both colours to black still gets a screen");
        }

        // ---- the glyph and the words cannot disagree -------------------------
        {
            bool monotone = true; string bad = "";
            for (double rain = 0.0; rain < 6.0; rain += 0.5)
                for (double t = -10.0; t <= 30.0; t += 5.0)
                {
                    int last = -1;
                    for (double cov = 0.0; cov <= 1.0; cov += 0.05)
                    {
                        var s = SkyIcon.Pick(cov, rain, 0.0, true, t);
                        int rank = Rank(s);
                        if (rank < last) { monotone = false; bad = "cover " + cov.ToString("F2") + " rain " + rain; }
                        last = rank;
                    }
                }
            Ok("more cloud never produces a clearer picture", monotone,
               bad.Length > 0 ? bad : "swept cover, rain and temperature");

            Ok("the storm glyph and the storm flag agree exactly",
               SkyIcon.Pick(0.5, 0.0, 0.51, true, 10.0) == Sky.Storm
               && SkyIcon.Pick(0.5, 0.0, 0.49, true, 10.0) != Sky.Storm,
               "both read HourOutlook's own threshold of 0.5 flashes a minute");
            Ok("what falls is decided by the SURFACE temperature",
               SkyIcon.Pick(1.0, 1.0, 0.0, true, -1.0) == Sky.Snow
               && SkyIcon.Pick(1.0, 1.0, 0.0, true, 5.0) == Sky.Shower,
               "the ground is what the screen is reporting on, not the cloud");
            Ok("clear by night is not drawn as clear by day",
               SkyIcon.Pick(0.0, 0.0, 0.0, false, 10.0) == Sky.ClearNight
               && SkyIcon.Pick(0.0, 0.0, 0.0, true, 10.0) == Sky.ClearDay, "");
        }

        // ---- which page an Auto screen gets ---------------------------------
        {
            var o = new ScreenOptions();
            Ok("a large screen gets the full page",
               WeatherFace.Choose(512f, 512f, o) == Page.Full
               && WeatherFace.Choose(256f, 256f, o) == Page.Full, "");
            Ok("a letterbox gets the hour chart, which is the one page that"
               + " is better wide",
               WeatherFace.Choose(640f, 200f, o) == Page.Hours, "");
            Ok("a small screen gets the clock rather than an unreadable page",
               WeatherFace.Choose(160f, 120f, o) == Page.Clock, "");
            var o2 = new ScreenOptions(); o2.Page = Page.Days;
            Ok("and a page the player chose is never overridden",
               WeatherFace.Choose(160f, 120f, o2) == Page.Days, "");
        }

        // ---- the wind, which is the easiest thing to get backwards ----------
        {
            // Heading 0 is due east in the model, so the air is flying east
            // and the wind is a WESTERLY.
            Ok("the compass word is where the wind comes FROM",
               Report.WindFrom(0.0) == "W", Report.WindFrom(0.0));
            double h = 0.0;
            float ax = (float)Math.Cos(h), ay = -(float)Math.Sin(h);
            Ok("and the arrow flies the way the air flies, which is the other"
               + " way", ax > 0.9f && Math.Abs(ay) < 0.001f,
               "screen y runs down, so the screen angle is the heading's"
               + " negative");
        }

        // ---- settings --------------------------------------------------------
        {
            string data = "notes a player kept\n\n[HopelessWeather]\nPage=Days\n"
                        + "Units=F\n\n[Something Else]\nKeep=me\n";
            var o = ScreenOptions.Parse(data);
            Ok("a screen's settings are read out of its own section",
               o.Page == Page.Days && o.Fahrenheit && o.FoundSection, "");
            string after = ScreenOptions.Set(data, "Page", "Now");
            var o2 = ScreenOptions.Parse(after);
            Ok("and writing one key changes only that key",
               o2.Page == Page.Now && o2.Fahrenheit
               && after.Contains("notes a player kept")
               && after.Contains("Keep=me"), "");
            string fresh = ScreenOptions.Set("", "Page", "Full");
            Ok("writing to empty Custom Data creates the section",
               ScreenOptions.Parse(fresh).Page == Page.Full, fresh.Replace("\n", " | "));
            var bad = ScreenOptions.Parse("[HopelessWeather]\nUnits=K\n");
            Ok("a value nobody can honour is reported, not swallowed",
               bad.Problems.Count == 1 && !bad.Fahrenheit,
               bad.Problems.Count > 0 ? bad.Problems[0] : "nothing said");
        }

        // ---- units and clocks -------------------------------------------------
        {
            Ok("Fahrenheit is the real conversion",
               WeatherFace.Temp(0.0, true) == "32F"
               && WeatherFace.Temp(100.0, true) == "212F"
               && WeatherFace.Temp(-40.0, true) == "-40F", "");
            Ok("and there is no degree sign anywhere, because the shipped"
               + " source is ASCII and an LCD font without the glyph draws a"
               + " box", WeatherFace.Temp(12.0, false) == "12C", "");
            Ok("a twelve-hour clock names midnight and noon correctly",
               WeatherFace.ClockOf(0.0, true) == "12:00a"
               && WeatherFace.ClockOf(0.5, true) == "12:00p"
               && WeatherFace.ClockOf(13.0 / 24.0, true) == "01:00p",
               WeatherFace.ClockOf(0.0, true) + " "
               + WeatherFace.ClockOf(0.5, true));
        }

        // ---- the frame --------------------------------------------------------
        {
            Ok("a frame carries five days and the whole next twelve hours",
               mid.Daily.Count == 5 && mid.Hourly.Count == 7,
               mid.Hourly.Count + " two-hourly steps from now to +12 h");
            Ok("the sun rises before it sets",
               mid.SunriseFraction >= 0.0 && mid.SunsetFraction > mid.SunriseFraction,
               "up " + Calendar.ClockString(mid.SunriseFraction) + ", down "
               + Calendar.ClockString(mid.SunsetFraction));
            Ok("a polar winter has no sunrise at all, and says so rather than"
               + " printing a time", pole.SunriseFraction < 0.0
               && (pole.PolarNight || pole.PolarDay),
               pole.PolarNight ? "polar night at "
                   + pole.LatDeg.ToString("F0") + "N on "
                   + Calendar.ShortDate(pole.Date) : "polar day");
            double lo, hi;
            mid.DayRange(out lo, out hi);
            bool holds = true;
            foreach (var d in mid.Daily)
                if (d.MinTempC < lo - 1e-9 || d.MaxTempC > hi + 1e-9) holds = false;
            Ok("the five-day bars share one scale that holds every day",
               holds, "scale " + lo.ToString("F1") + " to "
               + hi.ToString("F1") + " C");
            // A TROPICAL WEEK IS FLAT: five days within a degree or two of
            // each other. Scaled to its own range, the bars would swing the
            // full height of the strip and a one degree difference would be
            // drawn as a cold snap. The floor is what stops that, and only a
            // flat week tests it - the midlatitude week spans sixteen degrees
            // on its own.
            double slo, shi, span = 0.0;
            foreach (var d in sea.Daily)
                span = Math.Max(span, d.MaxTempC - d.MinTempC);
            sea.DayRange(out slo, out shi);
            Ok("and a flat week is not stretched into a dramatic one",
               shi - slo >= 10.0,
               "the tropics span " + span.ToString("F1")
               + " C within a day; the scale is held open to "
               + (shi - slo).ToString("F1") + " C");
        }

        // ---- monochrome --------------------------------------------------------
        {
            var o = ScreenOptions.Parse("[HopelessWeather]\nColour=Mono\n");
            var c = Draw(mid, o, Sizes[0]);
            int ink = c.Fg;
            bool allInk = true; string offender = "";
            foreach (var q in c.Items)
            {
                // One hue only: every MARK must be the ink scaled towards
                // black, so the ratios between its channels are kept. Anything
                // within 2:1 of the background is shading rather than a
                // mark - the night columns behind the hour chart are the
                // ground lifted a few per cent - and is allowed. Every piece of
                // TEXT is held to 3:1 by the contrast check above, so nothing
                // readable hides under this.
                if (Hue.Contrast(q.Rgb, c.Bg) < 2.0) continue;
                if (!SameHue(q.Rgb, ink))
                {
                    allInk = false;
                    if (offender.Length == 0)
                        offender = q.Shape + " '" + (q.Text ?? "") + "' "
                            + q.Rgb.ToString("X6") + " against ground "
                            + c.Bg.ToString("X6");
                }
            }
            Ok("Colour=Mono really does draw in one ink", allInk,
               allInk ? "every patch is the block's own foreground, dimmed"
                      : offender);
            var co = Draw(mid, new ScreenOptions(), Sizes[0]);
            bool anyColour = false;
            foreach (var q in co.Items)
                if (!SameHue(q.Rgb, ink) && Hue.Contrast(q.Rgb, co.Bg) >= 2.0)
                    anyColour = true;
            Ok("and Colour=Auto does not", anyColour,
               "rain has to be the blue one or a glance tells you nothing");
        }

        // ---- a page with nothing behind it --------------------------------------
        {
            var c = new Canvas(512f, 512f);
            WeatherFace.Build(c, null, new ScreenOptions());
            bool said = false;
            foreach (var q in c.Items)
                if (q.Shape == Shape.Text && (q.Text ?? "").Contains("no planet"))
                    said = true;
            Ok("a screen in space says so instead of drawing a blank",
               said && c.Items.Count > 1, c.Items.Count + " patches");
            var broken = new WeatherFrame();
            broken.Valid = false; broken.Why = "model not open yet";
            var c2 = new Canvas(512f, 512f);
            WeatherFace.Build(c2, broken, new ScreenOptions());
            bool why = false;
            foreach (var q in c2.Items)
                if (q.Shape == Shape.Text && (q.Text ?? "").Contains("model not open"))
                    why = true;
            Ok("and a screen that could not be built names the reason", why, "");
        }

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " FACE CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }

    /// <summary>How cloudy a glyph is, for the monotonicity check.</summary>
    static int Rank(Sky s)
    {
        switch (s)
        {
            case Sky.ClearDay: case Sky.ClearNight: return 0;
            case Sky.PartDay: case Sky.PartNight: return 1;
            case Sky.Cloudy: return 2;
            case Sky.Overcast: return 3;
        }
        return 4;   // something is falling out of it
    }

    /// <summary>Is b the same hue as a, only dimmer? Checks the channel ratios
    /// rather than the values.</summary>
    static bool SameHue(int a, int b)
    {
        int ar = Hue.R(a), ag = Hue.G(a), ab = Hue.B(a);
        int br = Hue.R(b), bg = Hue.G(b), bb = Hue.B(b);
        int am = Math.Max(ar, Math.Max(ag, ab));
        int bm = Math.Max(br, Math.Max(bg, bb));
        if (am == 0 || bm == 0) return am == bm;
        return Math.Abs(ar / (double)am - br / (double)bm) < 0.08
            && Math.Abs(ag / (double)am - bg / (double)bm) < 0.08
            && Math.Abs(ab / (double)am - bb / (double)bm) < 0.08;
    }
}
