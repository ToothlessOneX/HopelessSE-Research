// =============================================================================
//  FATHOM -- V3, a plain double vector
//  Hopeless Engineering.
// =============================================================================
//
//  Lifted verbatim from this author's own ProcSys v3 (`Core/Cube.cs`), where it
//  exists so the measurement layer never has to depend on VRageMath. `Instruments`
//  takes and returns it, which is the only reason Fathom needs it.
//
//  IT IS THE STRUCT ALONE AND NOT THE FILE IT CAME FROM. `Cube.cs` is the
//  cube-sphere face projection -- six faces, u/v to a unit direction -- and Fathom
//  projects nothing: it reads a planet the game already built. Copying the whole
//  file to get one struct would have brought a coordinate system this mod has no
//  use for, and someone would eventually have wondered which one was authoritative.
//
//  Double precision on purpose. A sea radius on an EarthLike is around 60 km and
//  the wave amplitudes that ride on it are centimetres, so a float's ~7 significant
//  digits is the wrong tool: 60,000 m + 0.01 m is where it starts losing the wave.

using System;

namespace HopelessFathom
{
    public struct V3
    {
        public double X, Y, Z;
        public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public V3 Unit()
        {
            double l = Math.Sqrt(X * X + Y * Y + Z * Z);
            return new V3(X / l, Y / l, Z / l);
        }
    }
}
