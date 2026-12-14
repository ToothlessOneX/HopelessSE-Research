// Emits the synoptic fields as raw float32 for the texture generator.
// The physics stays in C# with the rest of the simulation; the texture
// writer stays in Python. Nothing is reimplemented on either side.
using System;
using System.Globalization;
using System.IO;
using HopelessVolumetrics;

static class GenSynoptic
{
    static int Main(string[] a)
    {
        int nx = a.Length > 0 ? int.Parse(a[0]) : 2048;
        int ny = a.Length > 1 ? int.Parse(a[1]) : 1024;
        double R = a.Length > 2 ? double.Parse(a[2], CultureInfo.InvariantCulture) : 60000.0;
        double T0 = a.Length > 3 ? double.Parse(a[3], CultureInfo.InvariantCulture) : 22.0;
        string outPath = a.Length > 4 ? a[4] : "/tmp/synoptic.raw";

        var s = Synoptic.Earthlike();
        double peak = s.PeakFrontogenesis(R, T0);
        double peakAdv = s.PeakAdvection(R, T0);
        Console.Error.WriteLine("peak frontogenesis {0:E3}, scaling to {1} m/s",
                                peak, Synoptic.ObservedFrontalAscent);

        // The scale-invariant part of the cloud field. Its roughness is not a
        // choice: the Hurst exponent is 2 minus Lovejoy's measured cloud
        // perimeter dimension, and the octave count is whatever this map width
        // can hold without aliasing. See src/CloudField.cs.
        var field = CloudField.Earthlike();
        field.Octaves = CloudField.OctavesFor(nx);
        Console.Error.WriteLine(
            "fractal field: Hurst {0:F3} for perimeter dimension {1:F2}, "
            + "{2} octaves at map width {3}",
            field.Hurst, CloudField.LovejoyDimension, field.Octaves, nx);

        // Three fields per texel: ascent (METRES of lifting, not a velocity -
        // Synoptic.Lift is an ascent rate times a residence time), temperature
        // (C), and the scale-invariant coverage field (roughly unit variance,
        // zero mean).
        using (var w = new BinaryWriter(File.Create(outPath)))
        {
            for (int j = 0; j < ny; j++)
            {
                double lat = 90.0 - 180.0 * (j + 0.5) / ny;
                for (int i = 0; i < nx; i++)
                {
                    double lon = 2.0 * Math.PI * (i + 0.5) / nx;
                    w.Write((float)s.Lift(lat, lon, R, T0, peak, peakAdv));
                    w.Write((float)s.Temperature(lat, lon, T0));
                    w.Write((float)field.FractalAt(lat, lon));
                }
            }
        }
        Console.Error.WriteLine("wrote {0} ({1}x{2}, 3 floats per texel)", outPath, nx, ny);
        return 0;
    }
}
