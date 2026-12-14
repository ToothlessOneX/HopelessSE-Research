// GodsEyeWire - contacts from the server, and the screen wall. PURE.
//
//   WIRE  A multiplayer client only has the entities the server streams to
//         it (sync distance). The God's Eye MOD, on the server, scans the
//         whole world and sends each player the contacts near them, with the
//         relation worked out for that player. This is the byte format both
//         ends share: integers only (millimetres, mm/s, centimetres), little
//         endian, so it needs nothing outside the Mod API whitelist.
//   WALL  Screens named into a wall (Wall=name col row cols rows) show one
//         picture across all of them: the leader (0 0) plans the camera; every
//         screen draws its own tile of it with an off-centre projection.

using System;
using System.Collections.Generic;
using System.Text;

namespace HopelessGodsEye
{
    public struct WireContact
    {
        public long Id;
        public ContactKind Kind;
        public Relation Rel;
        public bool Large;
        public string Name, FactionTag;
        public V3 Position, Velocity;
        public double Radius;
    }

    public static class ContactWire
    {
        /// <summary>Message channel (the mod's touch channel is 39517).</summary>
        public const ushort Channel = 39518;
        public const byte Version = 1;
        public const int MaxContacts = 400, MaxName = 32, MaxTag = 8;
        static readonly byte[] Magic = { (byte)'G', (byte)'E', (byte)'W' };

        public static byte[] Encode(List<WireContact> list, double serverTime)
        {
            var b = new List<byte>(64 + list.Count * 64);
            b.AddRange(Magic); b.Add(Version);
            I64(b, (long)Math.Round(serverTime * 1000));
            int n = Math.Min(list.Count, MaxContacts);
            I32(b, n);
            for (int i = 0; i < n; i++)
            {
                var c = list[i];
                I64(b, c.Id);
                b.Add((byte)c.Kind); b.Add((byte)c.Rel); b.Add((byte)(c.Large ? 1 : 0));
                Str(b, c.Name, MaxName); Str(b, c.FactionTag, MaxTag);
                I64(b, Mm(c.Position.X)); I64(b, Mm(c.Position.Y)); I64(b, Mm(c.Position.Z));
                I32(b, (int)Clamp(Mm(c.Velocity.X), int.MaxValue)); I32(b, (int)Clamp(Mm(c.Velocity.Y), int.MaxValue)); I32(b, (int)Clamp(Mm(c.Velocity.Z), int.MaxValue));
                I32(b, (int)Clamp((long)Math.Round(c.Radius * 100), int.MaxValue));
            }
            return b.ToArray();
        }

        /// <summary>False for anything malformed: wrong magic, version or length.</summary>
        public static bool Decode(byte[] d, out List<WireContact> list, out double serverTime)
        {
            list = new List<WireContact>(); serverTime = 0;
            try
            {
                if (d == null || d.Length < 16 || d[0] != Magic[0] || d[1] != Magic[1] || d[2] != Magic[2] || d[3] != Version) return false;
                int p = 4;
                serverTime = R64(d, ref p) / 1000.0;
                int n = R32(d, ref p);
                if (n < 0 || n > MaxContacts) return false;
                for (int i = 0; i < n; i++)
                {
                    var c = new WireContact();
                    c.Id = R64(d, ref p);
                    if (p + 3 > d.Length) return false;
                    c.Kind = (ContactKind)d[p++]; c.Rel = (Relation)d[p++]; c.Large = d[p++] != 0;
                    if ((int)c.Kind > 4 || (int)c.Rel > 5) return false;
                    c.Name = RStr(d, ref p); c.FactionTag = RStr(d, ref p);
                    c.Position = new V3(R64(d, ref p) / 1000.0, R64(d, ref p) / 1000.0, R64(d, ref p) / 1000.0);
                    c.Velocity = new V3(R32(d, ref p) / 1000.0, R32(d, ref p) / 1000.0, R32(d, ref p) / 1000.0);
                    c.Radius = R32(d, ref p) / 100.0;
                    list.Add(c);
                }
                return p == d.Length;
            }
            catch (IndexOutOfRangeException) { list.Clear(); return false; }
        }

        static long Mm(double v) { return (long)Math.Round(v * 1000); }
        static long Clamp(long v, long m) { return v > m ? m : v < -m ? -m : v; }
        static void I32(List<byte> b, int v) { for (int k = 0; k < 4; k++) b.Add((byte)(v >> (8 * k))); }
        static void I64(List<byte> b, long v) { for (int k = 0; k < 8; k++) b.Add((byte)(v >> (8 * k))); }
        static void Str(List<byte> b, string s, int max)
        {
            s = EyeSettings.Ascii(s ?? "");
            if (s.Length > max) s = s.Substring(0, max);
            b.Add((byte)s.Length);
            for (int i = 0; i < s.Length; i++) b.Add((byte)s[i]);
        }
        static int R32(byte[] d, ref int p) { int v = 0; for (int k = 0; k < 4; k++) v |= d[p++] << (8 * k); return v; }
        static long R64(byte[] d, ref int p) { long v = 0; for (int k = 0; k < 8; k++) v |= (long)d[p++] << (8 * k); return v; }
        static string RStr(byte[] d, ref int p)
        {
            int n = d[p++];
            if (p + n > d.Length) throw new IndexOutOfRangeException();
            var sb = new StringBuilder(n);
            for (int i = 0; i < n; i++) sb.Append((char)d[p++]);
            return sb.ToString();
        }
    }

    /// <summary>The last list from the server, moved on by velocity until the next one.</summary>
    public class RemoteContacts
    {
        public const double StaleSec = 10;
        List<WireContact> _list = new List<WireContact>();
        double _at = double.NegativeInfinity;
        public int Received, Rejected;
        public int Count { get { return _list.Count; } }
        public double At { get { return _at; } }

        public void Set(List<WireContact> list, double localTime) { _list = list; _at = localTime; Received++; }
        public void Clear() { _list = new List<WireContact>(); _at = double.NegativeInfinity; }

        /// <summary>Fill contacts not already known locally (by id); dead reckoned to 'now'.</summary>
        public int AddTo(List<Contact> into, HashSet<long> known, double now, Func<Contact> make)
        {
            if (now - _at > StaleSec) return 0;
            double dt = Math.Max(0, now - _at);
            int added = 0;
            foreach (var w in _list)
            {
                if (known.Contains(w.Id)) continue;
                var c = make();
                c.Id = w.Id; c.Kind = w.Kind; c.Rel = w.Rel; c.LargeGrid = w.Large;
                c.Name = w.Name ?? ""; c.FactionTag = w.FactionTag ?? ""; c.FactionColor = new Rgba(0, 0, 0, 0);
                c.Position = w.Position + w.Velocity * dt; c.Velocity = w.Velocity;
                c.Radius = w.Radius; c.Shape = null; c.Detail = null; c.Altitude = -1;
                c.Forward = new V3(0, 0, -1); c.Up = new V3(0, 1, 0); c.Right = new V3(1, 0, 0);
                c.Remote = true;
                into.Add(c);
                added++;
            }
            return added;
        }
    }

    // ================================================================ wall
    public struct WallPlace
    {
        public bool On;
        public string Name;
        public int Col, Row, Cols, Rows;
        public bool Leader { get { return On && Col == 0 && Row == 0; } }
    }

    /// <summary>What the leader publishes every frame: the camera and the look.</summary>
    public struct WallShot
    {
        public int Version;
        public double Time;
        public V3 Position, Look, Right, Up;
        public double Distance;
        public Style Mode;
        public bool Ironbow;
        public long TargetId;
    }

    public static class Wall
    {
        /// <summary>"name col row cols rows" (col, row from 0; e.g. "bridge 1 0 3 1").</summary>
        public static bool Parse(string v, out WallPlace w)
        {
            w = new WallPlace();
            var p = (v ?? "").Trim().Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length != 5) return false;
            int c, r, cs, rs;
            if (!int.TryParse(p[1], out c) || !int.TryParse(p[2], out r) || !int.TryParse(p[3], out cs) || !int.TryParse(p[4], out rs)) return false;
            if (cs < 1 || rs < 1 || cs > 8 || rs > 8 || c < 0 || r < 0 || c >= cs || r >= rs) return false;
            w = new WallPlace { On = cs * rs > 1, Name = EyeSettings.Clip(EyeSettings.Ascii(p[0]), 24), Col = c, Row = r, Cols = cs, Rows = rs };
            return true;
        }

        /// <summary>The tile camera: the leader's camera, with this screen's piece of
        /// the whole wall's picture plane (screens all the same size).</summary>
        public static OrbitCamera Tile(WallShot s, WallPlace w, float tileW, float tileH, double fovDeg)
        {
            var c = new OrbitCamera { Position = s.Position, Look = s.Look, Right = s.Right, Up = s.Up, Distance = s.Distance };
            double bigHalfH = w.Rows * tileH / 2.0;
            c.F = bigHalfH / Math.Tan(Math.Max(5, Math.Min(120, fovDeg)) * Math.PI / 360);
            c.Cx = (float)(w.Cols * tileW / 2.0 - w.Col * tileW);
            c.Cy = (float)(w.Rows * tileH / 2.0 - w.Row * tileH);
            return c;
        }

        /// <summary>The tile's piece of the picture plane at distance 1, for the
        /// renderer's off-centre projection: left, right, bottom, top.</summary>
        public static void Extents(WallPlace w, float tileW, float tileH, double fovDeg, out double l, out double r, out double b, out double t)
        {
            double ty = Math.Tan(Math.Max(5, Math.Min(120, fovDeg)) * Math.PI / 360);
            double tx = ty * (w.Cols * tileW) / (w.Rows * tileH);
            l = -tx + 2 * tx * w.Col / w.Cols; r = l + 2 * tx / w.Cols;
            t = ty - 2 * ty * w.Row / w.Rows; b = t - 2 * ty / w.Rows;
        }

        /// <summary>
        /// The renderer's own projection for a tile. The game builds it from FOV
        /// and the viewport's aspect, then writes ProjectionOffsetX/Y into M31/M32;
        /// measured with the game's VRage.Math: ndc = M11 * x/-z - M31 (and the
        /// same for y with M22, M32). So the tile's FOV is its own height, and the
        /// offsets move its centre to the tile's place in the whole picture.
        /// </summary>
        public static void Projection(WallPlace w, float tileW, float tileH, double fovDeg, out double fovRad, out double offX, out double offY)
        {
            double l, r, b, t;
            Extents(w, tileW, tileH, fovDeg, out l, out r, out b, out t);
            double hy = (t - b) / 2, hx = (r - l) / 2;
            fovRad = 2 * Math.Atan(hy);
            double m11 = 1 / hx, m22 = 1 / hy;
            offX = m11 * (l + r) / 2;
            offY = m22 * (b + t) / 2;
        }

        public static WallShot Shot(OrbitCamera cam, Style mode, bool ironbow, long targetId, double time)
        {
            return new WallShot { Position = cam.Position, Look = cam.Look, Right = cam.Right, Up = cam.Up, Distance = cam.Distance, Mode = mode, Ironbow = ironbow, TargetId = targetId, Time = time };
        }
    }

    /// <summary>Leaders' shots by wall name (the adapter keeps one for the session).</summary>
    public class WallBoard
    {
        readonly Dictionary<string, WallShot> _w = new Dictionary<string, WallShot>(StringComparer.OrdinalIgnoreCase);
        int _version;
        public void Publish(string name, WallShot s) { s.Version = ++_version; _w[name] = s; }
        public bool Get(string name, double now, double maxAge, out WallShot s)
        {
            return _w.TryGetValue(name, out s) && now - s.Time <= maxAge;
        }
        public void Clear() { _w.Clear(); }
        public int Count { get { return _w.Count; } }
    }
}
