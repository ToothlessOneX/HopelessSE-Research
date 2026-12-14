// PREVIEWS OF THE REAL THING.
//
// Builds the weather app's pages from the real model and writes the PATCH LIST
// out as text, which tools/face/render.py rasterises. Nothing here redraws or
// re-imagines anything: every pixel in a preview came out of WeatherFace, so a
// preview that looks wrong IS wrong.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using HopelessVolumetrics;

static class FaceDump
{
    const double R = 60000.0, DayLen = 7200.0, Y = 365.0, Tilt = 23.44;

    static WeatherFrame Frame(double latDeg, double dayNumber, double water)
    {
        var wind = WindProfile.Default(12.0, 0.0);
        if (!Climatology.Ready) Climatology.Open(R, DayLen, 22.0, Y, Tilt);
        double waterT = water > 0.5 ? 14.0 : double.NaN;
        return WeatherFrame.Build(latDeg, 0.3, dayNumber, water, waterT, Y,
                                  Tilt, Climatology.LoopYears, wind,
                                  Climatology.Context, 12, 2.0, 5, 3.0);
    }

    static void Write(StreamWriter w, string name, float sw, float sh,
                      float charW, float lineH, int fg, int bg,
                      WeatherFrame f, ScreenOptions o)
    {
        var c = new Canvas(sw, sh);
        c.CharW = charW; c.LineH = lineH;
        c.Fg = Hue.Foreground(Hue.R(fg), Hue.G(fg), Hue.B(fg));
        c.Bg = Hue.Ground(Hue.R(bg), Hue.G(bg), Hue.B(bg));
        WeatherFace.Build(c, f, o);
        w.WriteLine("FRAME\t" + name + "\t" + sw + "\t" + sh);
        foreach (var p in c.Items)
            w.WriteLine(string.Join("\t", new string[] {
                "P", ((int)p.Shape).ToString(),
                F(p.X), F(p.Y), F(p.W), F(p.H), F(p.Rotation),
                p.Rgb.ToString(), p.Alpha.ToString(),
                F(p.Scale), ((int)p.Align).ToString(),
                (p.Text ?? "").Replace("\t", " ") }));
    }

    static string F(float v)
    {
        return v.ToString("0.###", CultureInfo.InvariantCulture);
    }

    static void Main(string[] args)
    {
        string outPath = args.Length > 0 ? args[0] : "/tmp/hvm/face.txt";
        // Keen's default script colours: a saturated blue background and a
        // near-white foreground. Deliberately the ugly case.
        int keenBg = 0x0A2A44, keenFg = 0xE8F0F8;
        using (var w = new StreamWriter(outPath))
        {
            var mid = Frame(45.0, 195.583, 0.0);
            var sea = Frame(12.0, 20.25, 1.0);
            var pole = Frame(78.0, 350.6, 0.0);

            var auto = new ScreenOptions();
            var mono = ScreenOptions.Parse("[HopelessWeather]\nColour=Mono\n");
            var hours = ScreenOptions.Parse("[HopelessWeather]\nPage=Hours\n");
            var days = ScreenOptions.Parse("[HopelessWeather]\nPage=Days\n");
            var now = ScreenOptions.Parse("[HopelessWeather]\nPage=Now\n");

            // Every size is a real one: a large LCD's script surface is
            // 512x512, a wide panel's 512x307, a cockpit screen's 256x256,
            // and God's Eye measured that a screen raised to HD is 2048.
            Write(w, "full-512", 512, 512, 19f, 30f, keenFg, keenBg, mid, auto);
            Write(w, "full-wide", 512, 307, 19f, 30f, keenFg, keenBg, mid, auto);
            Write(w, "full-1024", 1024, 1024, 38f, 60f, keenFg, keenBg, mid, auto);
            Write(w, "full-small", 256, 256, 19f, 30f, keenFg, keenBg, mid, auto);
            Write(w, "clock-tiny", 160, 120, 19f, 30f, keenFg, keenBg, mid, auto);
            Write(w, "mono-512", 512, 512, 19f, 30f, keenFg, keenBg, mid, mono);
            Write(w, "hours-wide", 640, 200, 19f, 30f, keenFg, keenBg, mid, hours);
            Write(w, "days-512", 512, 320, 19f, 30f, keenFg, keenBg, mid, days);
            Write(w, "now-512", 512, 256, 19f, 30f, keenFg, keenBg, sea, now);
            Write(w, "tropic-512", 512, 512, 19f, 30f, keenFg, keenBg, sea, auto);
            Write(w, "polar-512", 512, 512, 19f, 30f, keenFg, keenBg, pole, auto);

            // A day, hour by hour, for the animation.
            for (int i = 0; i < 24; i++)
            {
                var f = Frame(45.0, 195.0 + i / 24.0, 0.0);
                Write(w, "day-" + i.ToString("00"), 512, 512, 19f, 30f,
                      keenFg, keenBg, f, auto);
            }
        }
        Console.WriteLine("wrote " + outPath);
    }
}
