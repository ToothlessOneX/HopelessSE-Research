using System;
using System.Collections.Generic;
using System.Text;

namespace ProceduralSystems
{
    /// <summary>
    /// Compact, 100% ModAPI-safe binary codec for persisting SystemLayout in
    /// world storage without XML bloat.
    ///
    /// Uses pure managed bit-packing, string-table deduplication, varint
    /// encoding, optional-field bitmasks, and a trailing FNV-1a integrity
    /// checksum. Avoids System.IO, Marshal, unsafe, and System.IO.Compression
    /// so it compiles cleanly under the Space Engineers script whitelist.
    ///
    /// Wire format (Base64-encoded after the "PSB1:" ASCII prefix):
    ///   [4 bytes]  Magic 'P','S','B','1'
    ///   [varint]   String table count + UTF-8 length-prefixed strings
    ///   [varint]   FormatVersion
    ///   [int32]    Seed
    ///   [varint]   Archetype string index (0 = null, else index + 1)
    ///   [1 byte]   Top-level presence flags (bit0=Centre non-zero, bit1=Star!=null)
    ///   [optional] Centre (3x double)
    ///   [optional] Star (StarSpec)
    ///   [list]     SystemCentres (count varint + 3x double each)
    ///   [list]     Stars (count varint + StarSpec each)
    ///   [list]     Planets (count varint + PlanetSpec each)
    ///   [list]     Belts (count varint + BeltSpec each)
    ///   [list]     Asteroids (count varint + AsteroidSpec each)
    ///   [list]     ForeignBodies (count varint + ForeignBodySpec each)
    ///   [list]     SteeredIdentities (count varint + int64 each)
    ///   [uint32]   FNV-1a checksum over all preceding bytes
    ///
    /// Legacy XML saves do not start with "PSB1:" and continue to load through
    /// MyAPIGateway.Utilities.SerializeFromXML with zero migration risk.
    /// </summary>
    public static class LayoutCodec
    {
        public const string Prefix = "PSB1:";

        private const byte Magic0 = (byte)'P';
        private const byte Magic1 = (byte)'S';
        private const byte Magic2 = (byte)'B';
        private const byte Magic3 = (byte)'1';

        public static bool IsPacked(string raw)
        {
            return raw != null && raw.Length > Prefix.Length &&
                   raw.StartsWith(Prefix, StringComparison.Ordinal);
        }

        public static string Encode(SystemLayout layout)
        {
            byte[] bytes = EncodeBytes(layout);
            return Prefix + Convert.ToBase64String(bytes);
        }

        public static byte[] EncodeBytes(SystemLayout layout)
        {
            if (layout == null) throw new ArgumentNullException("layout");

            // Pass 1: build deduplicated string table for repeated strings
            // (Generator subtypes, BodyClass, Archetype, SpectralClass).
            var strings = new StringTable();
            strings.Intern(layout.Archetype);
            if (layout.Star != null) strings.Intern(layout.Star.SpectralClass);
            if (layout.Stars != null)
            {
                for (int i = 0; i < layout.Stars.Count; i++)
                    if (layout.Stars[i] != null) strings.Intern(layout.Stars[i].SpectralClass);
            }
            if (layout.Planets != null)
            {
                for (int i = 0; i < layout.Planets.Count; i++)
                {
                    PlanetSpec p = layout.Planets[i];
                    if (p == null) continue;
                    strings.Intern(p.Generator);
                    strings.Intern(p.BodyClass);
                }
            }
            if (layout.ForeignBodies != null)
            {
                for (int i = 0; i < layout.ForeignBodies.Count; i++)
                {
                    ForeignBodySpec f = layout.ForeignBodies[i];
                    if (f != null) strings.Intern(f.Generator);
                }
            }

            var w = new Writer(4096);
            w.WriteByte(Magic0);
            w.WriteByte(Magic1);
            w.WriteByte(Magic2);
            w.WriteByte(Magic3);

            // String table
            w.WriteVarUInt((uint)strings.Values.Count);
            for (int i = 0; i < strings.Values.Count; i++)
                w.WriteRawString(strings.Values[i]);

            // Header
            w.WriteVarInt(layout.FormatVersion);
            w.WriteInt32(layout.Seed);
            w.WriteVarUInt(strings.IndexOf(layout.Archetype));

            bool hasCentre = !IsZero(layout.Centre);
            bool hasStar = layout.Star != null;
            byte topFlags = (byte)((hasCentre ? 1 : 0) | (hasStar ? 2 : 0));
            w.WriteByte(topFlags);
            if (hasCentre) WriteVec3D(w, layout.Centre);
            if (hasStar) WriteStar(w, layout.Star, strings);

            // SystemCentres
            int centreCount = layout.SystemCentres != null ? layout.SystemCentres.Count : 0;
            w.WriteVarUInt((uint)centreCount);
            for (int i = 0; i < centreCount; i++)
                WriteVec3D(w, layout.SystemCentres[i]);

            // Stars
            int starCount = layout.Stars != null ? layout.Stars.Count : 0;
            w.WriteVarUInt((uint)starCount);
            for (int i = 0; i < starCount; i++)
            {
                StarSpec s = layout.Stars[i];
                w.WriteByte(s != null ? (byte)1 : (byte)0);
                if (s != null) WriteStar(w, s, strings);
            }

            // Planets
            int planetCount = layout.Planets != null ? layout.Planets.Count : 0;
            w.WriteVarUInt((uint)planetCount);
            for (int i = 0; i < planetCount; i++)
            {
                PlanetSpec p = layout.Planets[i];
                if (p == null)
                {
                    w.WriteVarUInt(0);
                    continue;
                }
                WritePlanet(w, p, strings);
            }

            // Belts
            int beltCount = layout.Belts != null ? layout.Belts.Count : 0;
            w.WriteVarUInt((uint)beltCount);
            for (int i = 0; i < beltCount; i++)
            {
                BeltSpec b = layout.Belts[i];
                if (b == null)
                {
                    w.WriteByte(0);
                    continue;
                }
                WriteBelt(w, b);
            }

            // Asteroids
            int astCount = layout.Asteroids != null ? layout.Asteroids.Count : 0;
            w.WriteVarUInt((uint)astCount);
            for (int i = 0; i < astCount; i++)
            {
                AsteroidSpec a = layout.Asteroids[i];
                if (a == null)
                {
                    w.WriteByte(0);
                    continue;
                }
                WriteAsteroid(w, a);
            }

            // ForeignBodies
            int foreignCount = layout.ForeignBodies != null ? layout.ForeignBodies.Count : 0;
            w.WriteVarUInt((uint)foreignCount);
            for (int i = 0; i < foreignCount; i++)
            {
                ForeignBodySpec f = layout.ForeignBodies[i];
                if (f == null)
                {
                    w.WriteByte(0);
                    continue;
                }
                WriteForeignBody(w, f, strings);
            }

            // SteeredIdentities
            int steeredCount = layout.SteeredIdentities != null ? layout.SteeredIdentities.Count : 0;
            w.WriteVarUInt((uint)steeredCount);
            for (int i = 0; i < steeredCount; i++)
                w.WriteInt64(layout.SteeredIdentities[i]);

            uint checksum = ComputeFnv1a(w.Buffer, w.Length);
            w.WriteUInt32(checksum);
            return w.ToArray();
        }

        public static SystemLayout Decode(string raw)
        {
            if (!IsPacked(raw))
                throw new FormatException("Missing PSB1 header prefix.");

            byte[] bytes = Convert.FromBase64String(raw.Substring(Prefix.Length));
            return DecodeBytes(bytes);
        }

        public static SystemLayout DecodeBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 8)
                throw new FormatException("Packed layout buffer is truncated.");

            if (bytes[0] != Magic0 || bytes[1] != Magic1 || bytes[2] != Magic2 || bytes[3] != Magic3)
                throw new FormatException("Packed layout magic mismatch.");

            int payloadLen = bytes.Length - 4;
            uint expected = ReadUInt32At(bytes, payloadLen);
            uint actual = ComputeFnv1a(bytes, payloadLen);
            if (expected != actual)
                throw new FormatException("Packed layout checksum mismatch.");

            var r = new Reader(bytes, payloadLen);
            r.Skip(4);

            // String table
            int strCount = (int)r.ReadVarUInt();
            var strings = new string[strCount];
            for (int i = 0; i < strCount; i++)
                strings[i] = r.ReadRawString();

            var layout = new SystemLayout
            {
                FormatVersion = r.ReadVarInt(),
                Seed = r.ReadInt32(),
                Archetype = ReadTableString(r, strings),
            };

            byte topFlags = r.ReadByte();
            if ((topFlags & 1) != 0) layout.Centre = ReadVec3D(r);
            if ((topFlags & 2) != 0) layout.Star = ReadStar(r, strings);

            // SystemCentres
            int centreCount = (int)r.ReadVarUInt();
            layout.SystemCentres = new List<SerializableVector3D>(centreCount);
            for (int i = 0; i < centreCount; i++)
                layout.SystemCentres.Add(ReadVec3D(r));

            // Stars
            int starCount = (int)r.ReadVarUInt();
            layout.Stars = new List<StarSpec>(starCount);
            for (int i = 0; i < starCount; i++)
            {
                byte present = r.ReadByte();
                layout.Stars.Add(present != 0 ? ReadStar(r, strings) : null);
            }

            // Planets
            int planetCount = (int)r.ReadVarUInt();
            layout.Planets = new List<PlanetSpec>(planetCount);
            for (int i = 0; i < planetCount; i++)
                layout.Planets.Add(ReadPlanet(r, strings));

            // Belts
            int beltCount = (int)r.ReadVarUInt();
            layout.Belts = new List<BeltSpec>(beltCount);
            for (int i = 0; i < beltCount; i++)
                layout.Belts.Add(ReadBelt(r));

            // Asteroids
            int astCount = (int)r.ReadVarUInt();
            layout.Asteroids = new List<AsteroidSpec>(astCount);
            for (int i = 0; i < astCount; i++)
                layout.Asteroids.Add(ReadAsteroid(r));

            // ForeignBodies
            int foreignCount = (int)r.ReadVarUInt();
            layout.ForeignBodies = new List<ForeignBodySpec>(foreignCount);
            for (int i = 0; i < foreignCount; i++)
                layout.ForeignBodies.Add(ReadForeignBody(r, strings));

            // SteeredIdentities
            int steeredCount = (int)r.ReadVarUInt();
            layout.SteeredIdentities = new List<long>(steeredCount);
            for (int i = 0; i < steeredCount; i++)
                layout.SteeredIdentities.Add(r.ReadInt64());

            if (r.Position != payloadLen)
                throw new FormatException("Packed layout trailing bytes detected.");

            return layout;
        }

        public static uint ComputeFnv1a(byte[] data, int length)
        {
            uint hash = 2166136261u;
            for (int i = 0; i < length; i++)
            {
                hash ^= data[i];
                hash *= 16777619u;
            }
            return hash;
        }

        // ---- Record writers / readers -------------------------------------

        private static void WriteStar(Writer w, StarSpec s, StringTable strings)
        {
            bool hasEntity = s.EntityId != 0;
            bool hasCenter = !IsZero(s.CenterActual);
            bool hasSys = s.SystemIndex != 0;
            byte flags = (byte)(
                (s.Spawned ? 1 : 0) |
                (hasEntity ? 2 : 0) |
                (hasCenter ? 4 : 0) |
                (hasSys ? 8 : 0));
            w.WriteByte(flags);
            w.WriteNullableString(s.Name);
            WriteVec3D(w, s.Position);
            w.WriteSingle(s.Radius);
            w.WriteVarInt(s.ColorR);
            w.WriteVarInt(s.ColorG);
            w.WriteVarInt(s.ColorB);
            w.WriteSingle(s.EffectBrightness);
            w.WriteSingle(s.LightBrightness);
            w.WriteSingle(s.DamageRadius);
            w.WriteSingle(s.GravityStrength);
            w.WriteSingle(s.GravityFalloff);
            w.WriteVarUInt(strings.IndexOf(s.SpectralClass));
            if (hasEntity) w.WriteInt64(s.EntityId);
            if (hasCenter) WriteVec3D(w, s.CenterActual);
            if (hasSys) w.WriteVarInt(s.SystemIndex);
        }

        private static StarSpec ReadStar(Reader r, string[] strings)
        {
            byte flags = r.ReadByte();
            var s = new StarSpec
            {
                Spawned = (flags & 1) != 0,
                Name = r.ReadNullableString(),
                Position = ReadVec3D(r),
                Radius = r.ReadSingle(),
                ColorR = r.ReadVarInt(),
                ColorG = r.ReadVarInt(),
                ColorB = r.ReadVarInt(),
                EffectBrightness = r.ReadSingle(),
                LightBrightness = r.ReadSingle(),
                DamageRadius = r.ReadSingle(),
                GravityStrength = r.ReadSingle(),
                GravityFalloff = r.ReadSingle(),
                SpectralClass = ReadTableString(r, strings),
            };
            if ((flags & 2) != 0) s.EntityId = r.ReadInt64();
            if ((flags & 4) != 0) s.CenterActual = ReadVec3D(r);
            if ((flags & 8) != 0) s.SystemIndex = r.ReadVarInt();
            return s;
        }

        private static void WritePlanet(Writer w, PlanetSpec p, StringTable strings)
        {
            bool hasEntity = p.EntityId != 0;
            bool hasParent = p.ParentRef != 0;
            bool hasCenter = !IsZero(p.CenterActual);
            bool hasDayLen = p.DayLengthSeconds != 0f;
            bool hasBodyClass = p.BodyClass != null;
            bool hasSys = p.SystemIndex != 0;
            bool hasColor = p.ColorPacked != 0;

            uint flags = 1u; // bit 0 = non-null sentinel
            if (p.Spawned) flags |= 1u << 1;
            if (p.DayCycleEnabled) flags |= 1u << 2;
            if (p.SpinCounterClockwise) flags |= 1u << 3;
            if (p.CycleApplied) flags |= 1u << 4;
            if (p.TerrainStamped) flags |= 1u << 5;
            if (hasEntity) flags |= 1u << 6;
            if (hasParent) flags |= 1u << 7;
            if (hasCenter) flags |= 1u << 8;
            if (hasDayLen) flags |= 1u << 9;
            if (hasBodyClass) flags |= 1u << 10;
            if (hasSys) flags |= 1u << 11;
            if (hasColor) flags |= 1u << 12;

            w.WriteVarUInt(flags);
            w.WriteNullableString(p.Name);
            w.WriteVarUInt(strings.IndexOf(p.Generator));
            WriteVec3D(w, p.Position);
            w.WriteSingle(p.Size);
            w.WriteInt32(p.PlanetSeed);
            if (hasColor) w.WriteInt32(p.ColorPacked);
            if (hasEntity) w.WriteInt64(p.EntityId);
            if (hasParent) w.WriteVarInt(p.ParentRef);
            if (hasCenter) WriteVec3D(w, p.CenterActual);
            if (hasDayLen) w.WriteSingle(p.DayLengthSeconds);
            if (hasBodyClass) w.WriteVarUInt(strings.IndexOf(p.BodyClass));
            if (hasSys) w.WriteVarInt(p.SystemIndex);
        }

        private static PlanetSpec ReadPlanet(Reader r, string[] strings)
        {
            uint flags = r.ReadVarUInt();
            if ((flags & 1u) == 0) return null;

            var p = new PlanetSpec
            {
                Spawned = (flags & (1u << 1)) != 0,
                DayCycleEnabled = (flags & (1u << 2)) != 0,
                SpinCounterClockwise = (flags & (1u << 3)) != 0,
                CycleApplied = (flags & (1u << 4)) != 0,
                TerrainStamped = (flags & (1u << 5)) != 0,
                Name = r.ReadNullableString(),
                Generator = ReadTableString(r, strings),
                Position = ReadVec3D(r),
                Size = r.ReadSingle(),
                PlanetSeed = r.ReadInt32(),
            };
            if ((flags & (1u << 12)) != 0) p.ColorPacked = r.ReadInt32();
            if ((flags & (1u << 6)) != 0) p.EntityId = r.ReadInt64();
            if ((flags & (1u << 7)) != 0) p.ParentRef = r.ReadVarInt();
            if ((flags & (1u << 8)) != 0) p.CenterActual = ReadVec3D(r);
            if ((flags & (1u << 9)) != 0) p.DayLengthSeconds = r.ReadSingle();
            if ((flags & (1u << 10)) != 0) p.BodyClass = ReadTableString(r, strings);
            if ((flags & (1u << 11)) != 0) p.SystemIndex = r.ReadVarInt();
            return p;
        }

        private static void WriteBelt(Writer w, BeltSpec b)
        {
            bool hasCentre = !IsZero(b.Centre);
            bool hasSys = b.SystemIndex != 0;
            bool hasIds = b.EntityIds != null && b.EntityIds.Count > 0;
            byte flags = (byte)(
                1 | // non-null sentinel
                (b.Spawned ? 2 : 0) |
                (hasCentre ? 4 : 0) |
                (hasSys ? 8 : 0) |
                (hasIds ? 16 : 0));

            w.WriteByte(flags);
            w.WriteNullableString(b.Name);
            w.WriteVarInt(b.ParentRef);
            if (hasCentre) WriteVec3D(w, b.Centre);
            w.WriteDouble(b.InnerRadius);
            w.WriteDouble(b.OuterRadius);
            w.WriteDouble(b.Thickness);
            w.WriteSingle(b.Inclination);
            w.WriteSingle(b.PlaneYaw);
            w.WriteInt32(b.Seed);
            w.WriteVarInt(b.Count);
            w.WriteSingle(b.MinAsteroidRadius);
            w.WriteSingle(b.MaxAsteroidRadius);
            if (hasSys) w.WriteVarInt(b.SystemIndex);

            if (hasIds)
            {
                // Bit-packed presence mask + raw 64-bit values for non-zero IDs.
                // Preserves exact list length and 0 slots (failed spawns) while
                // avoiding 8-byte writes for zeros and eliminating XML tags.
                int n = b.EntityIds.Count;
                w.WriteVarUInt((uint)n);
                int maskBytes = (n + 7) >> 3;
                int maskOffset = w.Reserve(maskBytes);
                for (int i = 0; i < n; i++)
                {
                    long id = b.EntityIds[i];
                    if (id != 0)
                    {
                        w.Buffer[maskOffset + (i >> 3)] |= (byte)(1 << (i & 7));
                        w.WriteInt64(id);
                    }
                }
            }
        }

        private static BeltSpec ReadBelt(Reader r)
        {
            byte flags = r.ReadByte();
            if ((flags & 1) == 0) return null;

            var b = new BeltSpec
            {
                Spawned = (flags & 2) != 0,
                Name = r.ReadNullableString(),
                ParentRef = r.ReadVarInt(),
            };
            if ((flags & 4) != 0) b.Centre = ReadVec3D(r);
            b.InnerRadius = r.ReadDouble();
            b.OuterRadius = r.ReadDouble();
            b.Thickness = r.ReadDouble();
            b.Inclination = r.ReadSingle();
            b.PlaneYaw = r.ReadSingle();
            b.Seed = r.ReadInt32();
            b.Count = r.ReadVarInt();
            b.MinAsteroidRadius = r.ReadSingle();
            b.MaxAsteroidRadius = r.ReadSingle();
            if ((flags & 8) != 0) b.SystemIndex = r.ReadVarInt();

            if ((flags & 16) != 0)
            {
                int n = (int)r.ReadVarUInt();
                int maskBytes = (n + 7) >> 3;
                int maskStart = r.ReadSliceOffset(maskBytes);
                b.EntityIds = new List<long>(n);
                for (int i = 0; i < n; i++)
                {
                    bool nonZero = (r.Buffer[maskStart + (i >> 3)] & (1 << (i & 7))) != 0;
                    b.EntityIds.Add(nonZero ? r.ReadInt64() : 0L);
                }
            }
            return b;
        }

        private static void WriteAsteroid(Writer w, AsteroidSpec a)
        {
            bool hasEntity = a.EntityId != 0;
            bool hasParent = a.ParentRef != 0;
            bool hasSys = a.SystemIndex != 0;
            byte flags = (byte)(
                1 | // non-null sentinel
                (a.Spawned ? 2 : 0) |
                (a.IsCompanion ? 4 : 0) |
                (hasEntity ? 8 : 0) |
                (hasParent ? 16 : 0) |
                (hasSys ? 32 : 0));

            w.WriteByte(flags);
            w.WriteNullableString(a.Name);
            WriteVec3D(w, a.Position);
            w.WriteSingle(a.Radius);
            w.WriteInt32(a.Seed);
            if (hasParent) w.WriteVarInt(a.ParentRef);
            if (hasSys) w.WriteVarInt(a.SystemIndex);
            if (hasEntity) w.WriteInt64(a.EntityId);
        }

        private static AsteroidSpec ReadAsteroid(Reader r)
        {
            byte flags = r.ReadByte();
            if ((flags & 1) == 0) return null;

            var a = new AsteroidSpec
            {
                Spawned = (flags & 2) != 0,
                IsCompanion = (flags & 4) != 0,
                Name = r.ReadNullableString(),
                Position = ReadVec3D(r),
                Radius = r.ReadSingle(),
                Seed = r.ReadInt32(),
            };
            if ((flags & 16) != 0) a.ParentRef = r.ReadVarInt();
            if ((flags & 32) != 0) a.SystemIndex = r.ReadVarInt();
            if ((flags & 8) != 0) a.EntityId = r.ReadInt64();
            return a;
        }

        private static void WriteForeignBody(Writer w, ForeignBodySpec f, StringTable strings)
        {
            bool hasEntity = f.EntityId != 0;
            byte flags = (byte)(
                1 | // non-null sentinel
                (f.IsGasGiant ? 2 : 0) |
                (hasEntity ? 4 : 0));

            w.WriteByte(flags);
            w.WriteNullableString(f.Name);
            w.WriteVarUInt(strings.IndexOf(f.Generator));
            WriteVec3D(w, f.Position);
            w.WriteDouble(f.Radius);
            if (hasEntity) w.WriteInt64(f.EntityId);
        }

        private static ForeignBodySpec ReadForeignBody(Reader r, string[] strings)
        {
            byte flags = r.ReadByte();
            if ((flags & 1) == 0) return null;

            var f = new ForeignBodySpec
            {
                IsGasGiant = (flags & 2) != 0,
                Name = r.ReadNullableString(),
                Generator = ReadTableString(r, strings),
                Position = ReadVec3D(r),
                Radius = r.ReadDouble(),
            };
            if ((flags & 4) != 0) f.EntityId = r.ReadInt64();
            return f;
        }

        private static bool IsZero(SerializableVector3D v)
        {
            return v.X == 0.0 && v.Y == 0.0 && v.Z == 0.0;
        }

        private static void WriteVec3D(Writer w, SerializableVector3D v)
        {
            w.WriteDouble(v.X);
            w.WriteDouble(v.Y);
            w.WriteDouble(v.Z);
        }

        private static SerializableVector3D ReadVec3D(Reader r)
        {
            return new SerializableVector3D
            {
                X = r.ReadDouble(),
                Y = r.ReadDouble(),
                Z = r.ReadDouble(),
            };
        }

        private static string ReadTableString(Reader r, string[] strings)
        {
            uint idx = r.ReadVarUInt();
            if (idx == 0) return null;
            int pos = (int)(idx - 1);
            if (pos < 0 || pos >= strings.Length)
                throw new FormatException("String table index out of range.");
            return strings[pos];
        }

        private static uint ReadUInt32At(byte[] buf, int offset)
        {
            return (uint)(buf[offset] |
                         (buf[offset + 1] << 8) |
                         (buf[offset + 2] << 16) |
                         (buf[offset + 3] << 24));
        }

        // ---- Helpers ------------------------------------------------------

        private sealed class StringTable
        {
            public readonly List<string> Values = new List<string>();
            private readonly Dictionary<string, uint> _map =
                new Dictionary<string, uint>(StringComparer.Ordinal);

            public void Intern(string s)
            {
                if (s == null || _map.ContainsKey(s)) return;
                uint id = (uint)(Values.Count + 1); // 0 reserved for null
                Values.Add(s);
                _map[s] = id;
            }

            public uint IndexOf(string s)
            {
                if (s == null) return 0;
                uint id;
                if (_map.TryGetValue(s, out id)) return id;
                Intern(s);
                return _map[s];
            }
        }

        private sealed class Writer
        {
            public byte[] Buffer;
            public int Length;

            public Writer(int initialCapacity)
            {
                Buffer = new byte[initialCapacity];
            }

            private void Ensure(int extra)
            {
                int needed = Length + extra;
                if (needed <= Buffer.Length) return;
                int cap = Buffer.Length * 2;
                while (cap < needed) cap *= 2;
                var next = new byte[cap];
                System.Buffer.BlockCopy(Buffer, 0, next, 0, Length);
                Buffer = next;
            }

            public int Reserve(int count)
            {
                Ensure(count);
                int start = Length;
                Length += count;
                return start;
            }

            public void WriteByte(byte v)
            {
                Ensure(1);
                Buffer[Length++] = v;
            }

            public void WriteUInt32(uint v)
            {
                Ensure(4);
                Buffer[Length++] = (byte)v;
                Buffer[Length++] = (byte)(v >> 8);
                Buffer[Length++] = (byte)(v >> 16);
                Buffer[Length++] = (byte)(v >> 24);
            }

            public void WriteInt32(int v) { WriteUInt32(unchecked((uint)v)); }

            public void WriteInt64(long v)
            {
                ulong u = unchecked((ulong)v);
                Ensure(8);
                Buffer[Length++] = (byte)u;
                Buffer[Length++] = (byte)(u >> 8);
                Buffer[Length++] = (byte)(u >> 16);
                Buffer[Length++] = (byte)(u >> 24);
                Buffer[Length++] = (byte)(u >> 32);
                Buffer[Length++] = (byte)(u >> 40);
                Buffer[Length++] = (byte)(u >> 48);
                Buffer[Length++] = (byte)(u >> 56);
            }

            public void WriteSingle(float v)
            {
                byte[] b = BitConverter.GetBytes(v);
                Ensure(4);
                Buffer[Length++] = b[0];
                Buffer[Length++] = b[1];
                Buffer[Length++] = b[2];
                Buffer[Length++] = b[3];
            }

            public void WriteDouble(double v)
            {
                WriteInt64(BitConverter.DoubleToInt64Bits(v));
            }

            public void WriteVarUInt(uint v)
            {
                Ensure(5);
                while (v >= 0x80u)
                {
                    Buffer[Length++] = (byte)((v & 0x7Fu) | 0x80u);
                    v >>= 7;
                }
                Buffer[Length++] = (byte)v;
            }

            public void WriteVarInt(int v)
            {
                uint zz = unchecked((uint)((v << 1) ^ (v >> 31)));
                WriteVarUInt(zz);
            }

            public void WriteRawString(string s)
            {
                if (s == null) { WriteVarUInt(0); return; }
                byte[] utf8 = Encoding.UTF8.GetBytes(s);
                WriteVarUInt((uint)utf8.Length);
                Ensure(utf8.Length);
                System.Buffer.BlockCopy(utf8, 0, Buffer, Length, utf8.Length);
                Length += utf8.Length;
            }

            public void WriteNullableString(string s)
            {
                if (s == null) { WriteVarUInt(0); return; }
                byte[] utf8 = Encoding.UTF8.GetBytes(s);
                WriteVarUInt((uint)(utf8.Length + 1)); // 0 = null, 1 = ""
                Ensure(utf8.Length);
                System.Buffer.BlockCopy(utf8, 0, Buffer, Length, utf8.Length);
                Length += utf8.Length;
            }

            public byte[] ToArray()
            {
                var copy = new byte[Length];
                System.Buffer.BlockCopy(Buffer, 0, copy, 0, Length);
                return copy;
            }
        }

        private sealed class Reader
        {
            public readonly byte[] Buffer;
            private readonly int _limit;
            public int Position;

            public Reader(byte[] buffer, int limit)
            {
                Buffer = buffer;
                _limit = limit;
            }

            private void Need(int count)
            {
                if (count < 0 || Position + count > _limit)
                    throw new FormatException("Unexpected end of packed layout.");
            }

            public void Skip(int count) { Need(count); Position += count; }

            public int ReadSliceOffset(int count)
            {
                Need(count);
                int start = Position;
                Position += count;
                return start;
            }

            public byte ReadByte()
            {
                Need(1);
                return Buffer[Position++];
            }

            public int ReadInt32()
            {
                Need(4);
                int v = Buffer[Position] |
                        (Buffer[Position + 1] << 8) |
                        (Buffer[Position + 2] << 16) |
                        (Buffer[Position + 3] << 24);
                Position += 4;
                return v;
            }

            public long ReadInt64()
            {
                Need(8);
                ulong lo = (uint)(Buffer[Position] |
                                 (Buffer[Position + 1] << 8) |
                                 (Buffer[Position + 2] << 16) |
                                 (Buffer[Position + 3] << 24));
                ulong hi = (uint)(Buffer[Position + 4] |
                                 (Buffer[Position + 5] << 8) |
                                 (Buffer[Position + 6] << 16) |
                                 (Buffer[Position + 7] << 24));
                Position += 8;
                return unchecked((long)(lo | (hi << 32)));
            }

            public float ReadSingle()
            {
                Need(4);
                float v = BitConverter.ToSingle(Buffer, Position);
                Position += 4;
                return v;
            }

            public double ReadDouble()
            {
                return BitConverter.Int64BitsToDouble(ReadInt64());
            }

            public uint ReadVarUInt()
            {
                uint result = 0;
                int shift = 0;
                while (true)
                {
                    if (shift >= 35) throw new FormatException("Malformed varint.");
                    byte b = ReadByte();
                    result |= (uint)(b & 0x7F) << shift;
                    if ((b & 0x80) == 0) return result;
                    shift += 7;
                }
            }

            public int ReadVarInt()
            {
                uint zz = ReadVarUInt();
                return unchecked((int)((zz >> 1) ^ (uint)-(int)(zz & 1u)));
            }

            public string ReadRawString()
            {
                int len = (int)ReadVarUInt();
                Need(len);
                string s = len == 0 ? string.Empty : Encoding.UTF8.GetString(Buffer, Position, len);
                Position += len;
                return s;
            }

            public string ReadNullableString()
            {
                uint encoded = ReadVarUInt();
                if (encoded == 0) return null;
                int len = (int)(encoded - 1);
                Need(len);
                string s = len == 0 ? string.Empty : Encoding.UTF8.GetString(Buffer, Position, len);
                Position += len;
                return s;
            }
        }
    }
}
