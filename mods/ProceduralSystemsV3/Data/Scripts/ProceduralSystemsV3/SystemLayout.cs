using System.Collections.Generic;

namespace ProceduralSystemsV3
{
    /// <summary>The stable, persisted description of one generated system.</summary>
    public sealed class SystemLayout
    {
        public int FormatVersion { get; set; }
        public int Seed { get; set; }
        public List<BodySpec> Bodies { get; set; }

        public SystemLayout()
        {
            FormatVersion = 1;
            Bodies = new List<BodySpec>();
        }
    }

    /// <summary>A planet or moon whose generator comes from the world's mod set.</summary>
    public sealed class BodySpec
    {
        public string Name { get; set; }
        public string GeneratorSubtype { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
        public float DiameterMetres { get; set; }
        public float HillMax { get; set; }
        public int VoxelSeed { get; set; }
        public int ParentIndex { get; set; }
        public bool Spawned { get; set; }
        public long EntityId { get; set; }

        public BodySpec()
        {
            ParentIndex = -1;
        }
    }
}
