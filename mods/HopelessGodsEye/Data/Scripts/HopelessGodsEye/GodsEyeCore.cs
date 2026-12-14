// Hopeless God's Eye - God's Eye View, on a Space Engineers screen.
// Author: David Mulkey (Hopeless Engineering). Built with Claude.
//
// ==================================================================
//  GodsEyeCore - shared types and settings.
//
//  PURE: no Keen type appears in GodsEyeCore, GodsEyeCamera,
//  GodsEyeTerrain, GodsEyeStyle or GodsEyeScene. Those take plain data
//  (EyeWorld) and return plain sprite commands (EyeSprite), so the whole
//  picture can be tested and PREVIEWED outside the game from the same code
//  the game runs. Only GodsEyeScript, GodsEyeScanner, GodsEyeShapes and
//  GodsEyeSession talk to the game.
//
//  What it imitates (github.com/bilawalsidhu/gods-eye-view): a spy
//  satellite's view through a circular lens - real ground under an orbiting
//  oblique camera, vision modes (NORMAL, CRT, NVG, FLIR, NOIR), callout
//  boxes on tracked things, and the classified HUD around the lens.
//
//  ASCII only on disk. The degree sign is written as an escape.
// ==================================================================

using System;
using System.Collections.Generic;
using System.Text;

namespace HopelessGodsEye
{
    /// <summary>Double-precision vector. World positions are millions of metres
    /// from the origin, so nothing is subtracted in float.</summary>
    public struct V3
    {
        public double X, Y, Z;
        public V3(double x, double y, double z) { X = x; Y = y; Z = z; }

        public static V3 operator +(V3 a, V3 b) { return new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static V3 operator -(V3 a, V3 b) { return new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static V3 operator *(V3 a, double k) { return new V3(a.X * k, a.Y * k, a.Z * k); }
        public static V3 operator -(V3 a) { return new V3(-a.X, -a.Y, -a.Z); }

        public static double Dot(V3 a, V3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
        public static V3 Cross(V3 a, V3 b)
        {
            return new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        }
        public double Length() { return Math.Sqrt(X * X + Y * Y + Z * Z); }
        public double LengthSq() { return X * X + Y * Y + Z * Z; }
        public bool IsFinite()
        {
            return !(double.IsNaN(X) || double.IsNaN(Y) || double.IsNaN(Z) ||
                     double.IsInfinity(X) || double.IsInfinity(Y) || double.IsInfinity(Z));
        }
        public V3 Normalized()
        {
            double l = Length();
            return l > 1e-9 ? new V3(X / l, Y / l, Z / l) : new V3(0, 0, 0);
        }
    }

    public struct Rgba
    {
        public byte R, G, B, A;
        public Rgba(int r, int g, int b, int a = 255)
        {
            R = Clamp(r); G = Clamp(g); B = Clamp(b); A = Clamp(a);
        }
        static byte Clamp(int v) { return (byte)(v < 0 ? 0 : v > 255 ? 255 : v); }
        public Rgba WithAlpha(int a) { return new Rgba(R, G, B, a); }
        public Rgba Scaled(double k) { return new Rgba((int)(R * k), (int)(G * k), (int)(B * k), A); }
        public static Rgba Lerp(Rgba a, Rgba b, double t)
        {
            if (t < 0) t = 0; else if (t > 1) t = 1;
            return new Rgba((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t),
                            (int)(a.B + (b.B - a.B) * t), (int)(a.A + (b.A - a.A) * t));
        }
        public bool SameAs(Rgba o) { return R == o.R && G == o.G && B == o.B && A == o.A; }
        public double Luma() { return (0.299 * R + 0.587 * G + 0.114 * B) / 255.0; }
    }

    public enum ContactKind { Ship = 0, Station = 1, Character = 2, Planet = 3, Asteroid = 4 }

    /// <summary>How a contact stands to the owner of the screen.</summary>
    /// <summary>What the screen is built on: a ship (it can move), a static base (it cannot), or unknown.</summary>
    public enum HomeKind { Unknown = 0, Ship = 1, Station = 2 }

    public enum Relation { Self = 0, Own = 1, Friend = 2, Neutral = 3, Hostile = 4, Unowned = 5 }

    /// <summary>What a block is, as far as the picture cares.</summary>
    public enum CellKind : byte { Armor = 0, Thrust = 1, Power = 2, Glass = 3, Weapon = 4, Machine = 5, Light = 6 }

    public struct ShapeCell
    {
        public short X, Y, Z;     // in shape units, grid-local Right/Up/Backward
        public CellKind Kind;
        /// <summary>How damaged the worst block in this cell is: 0 whole .. 255 destroyed.</summary>
        public byte Damage;
    }

    /// <summary>A grid's blocks, merged into cubes of CellM metres so a big ship
    /// stays within a sprite budget. Built by the adapter from the real blocks.</summary>
    public class GridShape
    {
        public double CellM;
        public readonly List<ShapeCell> Cells = new List<ShapeCell>();
    }

    public enum Mat : byte { Unknown = 0, Rock = 1, Soil = 2, Grass = 3, Sand = 4, Snow = 5, Ice = 6, Alien = 7, Rust = 8, Moon = 9 }

    public class Contact
    {
        public long Id;
        public ContactKind Kind;
        public Relation Rel;
        public string Name = "";
        public V3 Position;
        public V3 Velocity;
        /// <summary>World axes of the grid or character. Zero when unknown.</summary>
        public V3 Forward, Up, Right;
        public double Radius;
        public double AtmosphereRadius;
        public bool LargeGrid;
        /// <summary>The real block layout, or null (characters, or not built yet).</summary>
        public GridShape Shape;
        /// <summary>World position of shape cell (0,0,0)'s centre.</summary>
        public V3 ShapeOrigin;
        /// <summary>Planets: a ground colour class for globe views.</summary>
        public Mat PlanetMat;

        internal double Distance;
        /// <summary>Relative to your own ship: closing speed and closest approach.</summary>
        public Approach Approach;
        /// <summary>Hostiles only: higher is more dangerous.</summary>
        public double Threat;
        /// <summary>The target's numbers (adapter), or null.</summary>
        public GridDetail Detail;
        /// <summary>The owner's faction tag and colour (adapter); empty / alpha 0 when none.</summary>
        public string FactionTag = "";
        public Rgba FactionColor;
        /// <summary>Height over the ground, metres (adapter); negative when unknown.</summary>
        public double Altitude = -1;
        /// <summary>Sent by the server (beyond this client's sync distance): no entity, no blocks.</summary>
        public bool Remote;
    }

    public enum Style { Normal = 0, Crt = 1, Nvg = 2, Flir = 3, Noir = 4, Sat = 5 }

    /// <summary>How the screen is split: one picture, a picture-in-picture inset, or two halves.</summary>
    public enum EyeLayout { Single = 0, Pip = 1, Split = 2 }
    /// <summary>What the second picture shows. Auto: a wide overview when the main view is close, else a close look.</summary>
    public enum InsetView { Auto = 0, Overview = 1, Close = 2, Self = 3 }
    /// <summary>Which contacts by relation: all, yours, yours and friends, hostile only, neutral only.</summary>
    public enum ShowFilter { All = 0, Own = 1, Friendly = 2, Hostile = 3, Neutral = 4 }
    /// <summary>A screen's job. Main: the full console. Map: top-down, north up, wide.
    /// Chase: behind the target. Intel: a contact board, no picture. Table: the Console block's holo table, a 3D sand table above it.</summary>
    public enum ScreenRole { Main = 0, Map = 1, Chase = 2, Intel = 3, Sky = 4, Holo = 5, System = 6, Table = 7 }
    /// <summary>Scanline overlay: Auto draws it in CRT and NVG only.</summary>
    public enum ScanMode { Auto = 0, On = 1, Off = 2 }

    /// <summary>The planet the camera is over, if any.</summary>
    public struct PlanetFacts
    {
        public bool Valid;
        public string Name;
        public V3 Center;
        public double Radius;
        public double AtmosphereRadius;
        public Mat Ground;
    }

    /// <summary>Everything the screen is allowed to know, captured once a frame.</summary>
    public class EyeWorld
    {
        public long ScreenId;
        public long SelfGridId;
        /// <summary>The screen's own construct (adapter): a ship, a static base (any grid of it static), or unknown.</summary>
        public HomeKind Home;
        /// <summary>The construct's name (its biggest grid).</summary>
        public string HomeName = "";
        /// <summary>A ship locked by connector or landing gear to another construct: that construct's name ("" when free), and whether it is a static base.</summary>
        public string DockedTo = "";
        public bool DockedToBase;
        public V3 ScreenPosition;
        public readonly List<Contact> Contacts = new List<Contact>();
        public PlanetFacts Planet;
        /// <summary>Unit vector toward the sun, or zero when unknown.</summary>
        public V3 SunDirection;
        public HeightField Terrain;
        public double SessionSeconds;
        public DateTime Utc;
        public bool Capped;
        /// <summary>What the screen costs, written by the adapter, shown on HD screens.</summary>
        public string Status = "";
        /// <summary>The raster cell size the scene used this frame, pixels.</summary>
        public float CellPx;
        /// <summary>The player's GPS markers (adapter).</summary>
        public readonly List<Waypoint> Waypoints = new List<Waypoint>();
        /// <summary>Natural gravity at the focus, g (negative: unknown).</summary>
        public double GravityG = -1;
        /// <summary>Weather at the focus: name and intensity 0..1 (empty: clear or unknown).</summary>
        public string Weather = "";
        public double WeatherIntensity;
        /// <summary>The ore under the cursor's ground point (adapter), empty if none.</summary>
        public string CursorOre = "";
        /// <summary>Your own ship's weapon ranges, metres, longest first (adapter).</summary>
        public readonly List<double> WeaponRanges = new List<double>();
        /// <summary>Snaps a ground point to the real surface (adapter); null leaves it.</summary>
        public Func<V3, V3> GroundSnap;
        /// <summary>Natural gravity at a point, m/s^2 (adapter: the game's own gravity providers); null when unknown.</summary>
        public Func<V3, V3> GravityAt;
        /// <summary>Planets and moons the sky view names (adapter fills from the scan).</summary>
        public readonly List<Contact> Bodies = new List<Contact>();
        /// <summary>The ore at a ground point (adapter: voxel material under it at a few depths); "" for none.</summary>
        public Func<V3, string> OreAt;
        /// <summary>Hopeless Encounters' live encounters (adapter reads its saved state), for the system map.</summary>
        public readonly List<EncounterMark> Encounters = new List<EncounterMark>();
        /// <summary>Your ship for route planning (adapter): mass, kg; negative when unknown.</summary>
        public double ShipMassKg = -1;
        /// <summary>Hydrogen used per newton-second of thrust, litres (adapter: measured in flight, else from the thruster definitions); negative when the ship has no hydrogen thrusters.</summary>
        public double H2LitresPerNs = -1;
        /// <summary>True when H2LitresPerNs was measured from the tanks while thrusting.</summary>
        public bool H2Measured;
        /// <summary>Hydrogen in the ship's tanks now, and their capacity, litres; negative when unknown.</summary>
        public double H2StoredL = -1, H2CapacityL = -1;
        /// <summary>The world's speed limit for your ship, m/s; negative when unknown.</summary>
        public double MaxSpeed = -1;
        /// <summary>The Console block's hologram (adapter), for the table screen's readout.</summary>
        public SandStatus Sand;
    }

    public enum Align { Left = 0, Center = 1, Right = 2 }
    public enum SpriteShape { Rect = 0, Circle = 1, Ring = 2, Triangle = 3, Text = 4, Texture = 5 }

    /// <summary>One draw command, in surface pixels. For Text, X/Y is the top of
    /// the line at the alignment point, as Space Engineers places text.</summary>
    public struct EyeSprite
    {
        public SpriteShape Shape;
        public float X, Y, W, H;
        /// <summary>Radians, clockwise, as MySprite uses it.</summary>
        public float Rotation;
        public Rgba Color;
        public string Text;
        public float Scale;
        public Align Align;
    }

    /// <summary>The visible part of the surface, in pixels, and the font as measured
    /// on that surface.</summary>
    public struct Viewport
    {
        public float X, Y, W, H;
        public float CharW;
        public float LineH;
        public Viewport(float x, float y, float w, float h, float charW, float lineH)
        {
            X = x; Y = y; W = w; H = h; CharW = charW; LineH = lineH;
        }
    }

    // ==================================================================
    //  Settings - the [GodsEye] section of the block's Custom Data.
    // ==================================================================

    public class EyeSettings
    {
        public Style Mode = Style.Normal;
        /// <summary>FLIR palette: true = ironbow ("Predator"), false = white-hot mono.</summary>
        public bool Ironbow = true;
        /// <summary>Camera tilt below the horizon, degrees. 90 = straight down.</summary>
        public double TiltDeg = 55;
        /// <summary>Orbit speed, degrees per second. 0 holds still.</summary>
        public double OrbitDegPerSec = 4;
        /// <summary>Multiplies the automatic camera distance.</summary>
        public double Zoom = 1;
        /// <summary>Seconds per target before cycling to the next. 0 = no cycling.</summary>
        public double CycleSeconds = 20;
        /// <summary>Contacts farther than this from the screen are not cycled to.</summary>
        public double CycleRangeM = 20000;
        /// <summary>Pin the camera to the first contact whose name contains this.</summary>
        public string Target = "";
        /// <summary>Raster cell size in pixels; 0 = automatic (the screen picks the
        /// smallest cell its measured frame time allows).</summary>
        public int CellPx = 0;
        /// <summary>Milliseconds per frame the automatic resolution aims for.</summary>
        public double BudgetMs = 6;
        public int Labels = 5;
        public bool Contacts = true;
        public bool Hud = true;
        /// <summary>Trails behind contacts, velocity vectors ahead of them, range rings round the target.</summary>
        public bool Trails = true, Vectors = true, Rings = true;
        /// <summary>How far ahead the velocity vectors reach, seconds.</summary>
        public double VectorSec = 30;
        /// <summary>Trails coloured by speed (slow blue to fast red) instead of standing.</summary>
        public bool TrailSpeed = true;
        /// <summary>Top-down radar in the corner of the view.</summary>
        public bool MiniMap = true;
        /// <summary>Hostiles first, most dangerous first (else nearest first).</summary>
        public bool ThreatFirst = true;
        /// <summary>Your ship's turret ranges as rings round it.</summary>
        public bool WeaponRings = true;
        /// <summary>GPS markers drawn in the view and the mini-map.</summary>
        public bool Waypoints = true;
        /// <summary>Touch input on this screen.</summary>
        public bool Touch = true;
        /// <summary>Custom Data asked for a calibration (Touch=calibrate).</summary>
        public bool TouchCalibrate;
        /// <summary>How far from the camera a screen can be touched, metres.</summary>
        public double TouchRangeM = 6;
        /// <summary>Live picture size as a fraction of the screen's (plugin): 0.25..1.</summary>
        public double FeedScale = -1;      // -1 = auto
        /// <summary>Feed=off: no live picture on this screen (the HUD only).</summary>
        public bool FeedOff;
        /// <summary>Colour tint on the picture (Tint=amber, green, blue, red, cyan or #RRGGBB).</summary>
        public bool HasTint;
        public V3 Tint = new V3(1, 1, 1);
        public ScanMode Scanlines = ScanMode.Auto;
        public EyeLayout Layout = EyeLayout.Pip;
        public InsetView Inset = InsetView.Auto;
        public ShowFilter Show = ShowFilter.All;
        public FollowMode Follow = FollowMode.Orbit;
        public ScreenRole Role = ScreenRole.Main;
        /// <summary>Screens with the same Link name share their target lock.</summary>
        public string Link = "";
        /// <summary>Keyboard shortcuts while the aim is on the screen.</summary>
        public bool Keys = true;
        /// <summary>System map layers (Role=system): hostile sighting history, ore per planet, holdings by faction, Hopeless Encounters sites.</summary>
        public bool MapHistory = true, MapOre = true, MapOwners = true, MapEncounters = true;
        /// <summary>Spoken navigation lines: gravity edges, asteroid fields, route set.</summary>
        public bool VoiceNav = true;
        /// <summary>Role=holo shows the whole system instead of one ship (HoloView=system).</summary>
        public bool HoloSystem;
        /// <summary>Role=table (Console block): the 3D sand table is projected above the table.</summary>
        public bool Holo = true;
        /// <summary>The sand table's side, metres; -1 = 1.5x the camera distance (the zoom buttons work).</summary>
        public double HoloSizeM = -1;
        /// <summary>Cells along a side of the sand table (12..96).</summary>
        public int HoloCells = SandTable.DefaultN;
        /// <summary>Hills drawn this many times higher than true (0.5..8).</summary>
        public double HoloRelief = SandTable.DefaultRelief;
        /// <summary>Seconds between hologram updates at most (each update is sent to every player).</summary>
        public double HoloEverySec = 3;
        /// <summary>Most blocks in the hologram (1000..20000).</summary>
        public int HoloBlocks = SandTable.DefaultMaxBlocks;
        /// <summary>Extra lift of the hologram above the table, in its blocks (-50..50).</summary>
        public int HoloLift;
        /// <summary>Projector scale; -1 = fit the table.</summary>
        public double HoloScale = -1;
        /// <summary>FLIR on the live picture: real block heat glows on top (thrusters, reactors, machines, bodies).</summary>
        public bool Heat = true;
        /// <summary>Unpowered (ballistic) paths under gravity for airborne contacts, with impact time.</summary>
        public bool Paths = true;
        /// <summary>Faction tags before names, and a faction colour stripe in lists.</summary>
        public bool FactionTags = true;
        /// <summary>Damaged blocks marked on the target in the live picture.</summary>
        public bool Damage = true;
        /// <summary>ROUTE points stand this high over the ground, metres.</summary>
        public double RouteAltM = 50;
        /// <summary>Seconds of track history kept for REPLAY.</summary>
        public double ReplaySec = 600;
        /// <summary>Block or group name (on this ship) switched on by the alarm; empty = no alarm output.</summary>
        public string Alarm = "";
        /// <summary>What raises the alarm: 1 collision, 2 hostile within AlarmRange, 3 both.</summary>
        public int AlarmOn = 3;
        public double AlarmRangeM = 3000;
        /// <summary>Spoken alerts (collision, hostile, all clear) for players near this screen.</summary>
        public bool Voice = true;
        /// <summary>Heard within this distance of the screen, metres.</summary>
        public double VoiceRangeM = 30;
        /// <summary>0..100.</summary>
        public int VoiceVolume = 80;
        /// <summary>Part of an installed Windows voice's name; empty = the default voice.</summary>
        public string VoiceName = "";
        /// <summary>How alerts are worded: ryan (sarcastic, David's choice) or plain.</summary>
        public string VoiceTheme = "ryan";
        /// <summary>The made voice (GodsEyeVoiceFx): auto = the one named like the theme, none = the stock voice, or a preset name.</summary>
        public string VoicePreset = "auto";
        /// <summary>Wall=name col row cols rows: one picture across several screens.</summary>
        public WallPlace Wall;
        /// <summary>Keys given in Custom Data (lower case): a role only fills the rest.</summary>
        public readonly HashSet<string> Given = new HashSet<string>();

        public readonly List<string> Problems = new List<string>();
        public bool FoundSection;

        public const string Section = "GodsEye";

        public static EyeSettings Parse(string customData)
        {
            var s = new EyeSettings();
            if (string.IsNullOrEmpty(customData)) return s;
            bool inSection = false;
            var lines = customData.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    string name = line.Substring(1, line.Length - 2).Trim();
                    inSection = string.Equals(name, Section, StringComparison.OrdinalIgnoreCase);
                    if (inSection) s.FoundSection = true;
                    continue;
                }
                if (!inSection) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) { s.Problems.Add("no '=' in: " + Clip(line, 24)); continue; }
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                s.Given.Add(key);
                s.Apply(key, line.Substring(eq + 1).Trim());
            }
            s.ApplyRole();
            return s;
        }

        /// <summary>
        /// Set one key in the [GodsEye] section of Custom Data and return the new
        /// text (the terminal controls write through this). An existing line for
        /// the key is replaced in place; otherwise the key goes at the end of the
        /// section; with no section, one is added at the end. Everything else,
        /// other sections and comments, is kept as it was.
        /// </summary>
        public static string SetKey(string customData, string key, string value)
        {
            string text = customData ?? "";
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            var lines = new List<string>(text.Replace("\r\n", "\n").Split('\n'));
            if (lines.Count == 1 && lines[0].Length == 0) lines.Clear();
            int start = -1, end = lines.Count;   // the section's header line, and the line after its last
            for (int i = 0; i < lines.Count; i++)
            {
                string l = lines[i].Trim();
                if (l.StartsWith("[") && l.EndsWith("]"))
                {
                    bool ours = string.Equals(l.Substring(1, l.Length - 2).Trim(), Section, StringComparison.OrdinalIgnoreCase);
                    if (start >= 0 && end == lines.Count) end = i;
                    if (ours && start < 0) start = i;
                }
            }
            string entry = key + "=" + value;
            if (start < 0)
            {
                while (lines.Count > 0 && lines[lines.Count - 1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
                if (lines.Count > 0) lines.Add("");
                lines.Add("[" + Section + "]");
                lines.Add(entry);
                lines.Add("");
                return string.Join(nl, lines);
            }
            for (int i = start + 1; i < end; i++)
            {
                string l = lines[i].Trim();
                int eq = l.IndexOf('=');
                if (eq <= 0 || l.StartsWith(";") || l.StartsWith("#")) continue;
                if (string.Equals(l.Substring(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase)) { lines[i] = entry; return string.Join(nl, lines); }
            }
            int at = end;
            while (at - 1 > start && lines[at - 1].Trim().Length == 0) at--;
            lines.Insert(at, entry);
            return string.Join(nl, lines);
        }

        /// <summary>The screen is a Console block's holo table: Role=table unless Custom Data chose a role.</summary>
        public void UseTableDefaults()
        {
            if (Given.Contains("role")) return;
            Role = ScreenRole.Table;
            ApplyRole();
        }

        /// <summary>A role sets its own defaults for every key Custom Data did not give.</summary>
        void ApplyRole()
        {
            if (Wall.On)
            {
                // One picture across the wall: no insets; the tiles other than the
                // leader (0 0) show the picture and its marks only.
                Layout = EyeLayout.Single;
                if (!Wall.Leader) { Hud = false; MiniMap = false; Touch = Given.Contains("touch") && Touch; }
                // The leader keeps its left column and dock; the right column would cover the seam.
                else if (!Given.Contains("contacts")) Contacts = false;
            }
            switch (Role)
            {
                case ScreenRole.Map:
                    if (!Given.Contains("tilt")) TiltDeg = 90;
                    if (!Given.Contains("orbit")) OrbitDegPerSec = 0;
                    if (!Given.Contains("zoom")) Zoom = 6;
                    if (!Given.Contains("layout")) Layout = EyeLayout.Single;
                    if (!Given.Contains("minimap")) MiniMap = false;
                    if (!Given.Contains("follow")) Follow = FollowMode.Fixed;
                    break;
                case ScreenRole.Chase:
                    if (!Given.Contains("follow")) Follow = FollowMode.Chase;
                    if (!Given.Contains("zoom")) Zoom = 0.6;
                    if (!Given.Contains("layout")) Layout = EyeLayout.Single;
                    break;
                case ScreenRole.Intel:
                    FeedOff = true;
                    Layout = EyeLayout.Single;
                    break;
                case ScreenRole.Sky:
                    if (!Given.Contains("layout")) Layout = EyeLayout.Single;
                    if (!Given.Contains("minimap")) MiniMap = false;
                    break;
                case ScreenRole.Holo:
                    FeedOff = true;
                    Layout = EyeLayout.Single;
                    break;
                case ScreenRole.Table:
                    FeedOff = true;
                    Layout = EyeLayout.Single;
                    if (!Given.Contains("minimap")) MiniMap = false;
                    break;
                case ScreenRole.System:
                    Layout = EyeLayout.Single;
                    if (!Given.Contains("tilt")) TiltDeg = 62;
                    if (!Given.Contains("minimap")) MiniMap = false;
                    break;
            }
        }

        /// <summary>A tint by name or #RRGGBB, as 0..1 per channel.</summary>
        public static bool TintOf(string v, out V3 c)
        {
            c = new V3(1, 1, 1);
            switch (v)
            {
                case "amber": c = new V3(1, 0.72, 0.30); return true;
                case "green": c = new V3(0.50, 1, 0.50); return true;
                case "blue": c = new V3(0.55, 0.75, 1); return true;
                case "red": c = new V3(1, 0.42, 0.38); return true;
                case "cyan": c = new V3(0.45, 1, 1); return true;
            }
            string h = v.StartsWith("#") ? v.Substring(1) : v;
            int x;
            if (h.Length == 6 && int.TryParse(h, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out x))
            {
                c = new V3(((x >> 16) & 255) / 255.0, ((x >> 8) & 255) / 255.0, (x & 255) / 255.0);
                return true;
            }
            return false;
        }

        private void Apply(string key, string val)
        {
            string v = val.ToLowerInvariant();
            double d;
            switch (key)
            {
                case "mode":
                case "style":
                    if (v == "normal") { Mode = Style.Normal; return; }
                    if (v == "crt") { Mode = Style.Crt; return; }
                    if (v == "nvg" || v == "nv" || v == "nightvision") { Mode = Style.Nvg; return; }
                    if (v == "flir" || v == "thermal") { Mode = Style.Flir; return; }
                    if (v == "noir") { Mode = Style.Noir; return; }
                    if (v == "sat" || v == "satellite") { Mode = Style.Sat; return; }
                    Problems.Add("mode: " + Clip(val, 12));
                    return;
                case "palette":
                    if (v == "ironbow") { Ironbow = true; return; }
                    if (v == "whitehot" || v == "mono") { Ironbow = false; return; }
                    Problems.Add("palette: " + Clip(val, 12));
                    return;
                case "tilt":
                    if (Num(v, out d) && d >= 20 && d <= 90) { TiltDeg = d; return; }
                    Problems.Add("tilt: " + Clip(val, 12)); return;
                case "orbit":
                    if (Num(v, out d) && d >= -60 && d <= 60) { OrbitDegPerSec = d; return; }
                    Problems.Add("orbit: " + Clip(val, 12)); return;
                case "zoom":
                    if (Num(v, out d) && d >= 0.1 && d <= 50) { Zoom = d; return; }
                    Problems.Add("zoom: " + Clip(val, 12)); return;
                case "cycle":
                    if (Num(v.TrimEnd('s'), out d) && d >= 0 && d <= 3600) { CycleSeconds = d; return; }
                    Problems.Add("cycle: " + Clip(val, 12)); return;
                case "cyclerange":
                    if (Dist(v, out d) && d >= 100 && d <= 1e7) { CycleRangeM = d; return; }
                    Problems.Add("cyclerange: " + Clip(val, 12)); return;
                case "target":
                    Target = Clip(Ascii(val), 32); return;
                case "resolution":
                    if (v == "auto") { CellPx = 0; return; }
                    if (v == "low") { CellPx = 12; return; }
                    if (v == "medium") { CellPx = 8; return; }
                    if (v == "high") { CellPx = 6; return; }
                    int px;
                    if (int.TryParse(v, out px) && px >= 2 && px <= 32) { CellPx = px; return; }
                    Problems.Add("resolution: " + Clip(val, 12)); return;
                case "labels":
                    int n;
                    if (int.TryParse(v, out n) && n >= 0 && n <= 20) { Labels = n; return; }
                    Problems.Add("labels: " + Clip(val, 12)); return;
                case "budget":
                    if (Num(v.Replace("ms", ""), out d) && d >= 1 && d <= 50) { BudgetMs = d; return; }
                    Problems.Add("budget: " + Clip(val, 12)); return;
                case "touch":
                    if (v == "calibrate") { Touch = true; TouchCalibrate = true; return; }
                    Touch = Flag(v, Touch, key); return;
                case "feed":
                    if (v == "auto") { FeedScale = -1; FeedOff = false; return; }
                    if (v == "off" || v == "none") { FeedOff = true; return; }
                    if (v == "quarter") { FeedScale = 0.25; return; }
                    if (v == "half") { FeedScale = 0.5; return; }
                    if (v == "full") { FeedScale = 1; return; }
                    if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) && d >= 0.25 && d <= 1) { FeedScale = d; return; }
                    Problems.Add("feed: " + Clip(val, 12)); return;
                case "touchrange":
                    if (Dist(v, out d) && d >= 1 && d <= 50) { TouchRangeM = d; return; }
                    Problems.Add("touchrange: " + Clip(val, 12)); return;
                case "contacts": Contacts = Flag(v, Contacts, key); return;
                case "hud": Hud = Flag(v, Hud, key); return;
                case "trails": Trails = Flag(v, Trails, key); return;
                case "trailcolor": TrailSpeed = v != "standing" && v != "relation"; return;
                case "minimap": MiniMap = Flag(v, MiniMap, key); return;
                case "sort": ThreatFirst = v != "distance"; return;
                case "weaponrings": WeaponRings = Flag(v, WeaponRings, key); return;
                case "waypoints": Waypoints = Flag(v, Waypoints, key); return;
                case "vectors": Vectors = Flag(v, Vectors, key); return;
                case "rings": Rings = Flag(v, Rings, key); return;
                case "vectorsec":
                    if (Num(v, out d) && d >= 5 && d <= 600) { VectorSec = d; return; }
                    Problems.Add("vectorsec: " + Clip(val, 12)); return;
                case "tint":
                    if (v == "none" || v == "off" || v == "") { HasTint = false; return; }
                    V3 tc;
                    if (TintOf(v, out tc)) { HasTint = true; Tint = tc; return; }
                    Problems.Add("tint: " + Clip(val, 12)); return;
                case "scanlines":
                    if (v == "auto") { Scanlines = ScanMode.Auto; return; }
                    Scanlines = Flag(v, Scanlines != ScanMode.Off, key) ? ScanMode.On : ScanMode.Off; return;
                case "layout":
                    if (v == "single" || v == "one") { Layout = EyeLayout.Single; return; }
                    if (v == "pip" || v == "inset") { Layout = EyeLayout.Pip; return; }
                    if (v == "split" || v == "two") { Layout = EyeLayout.Split; return; }
                    Problems.Add("layout: " + Clip(val, 12)); return;
                case "inset":
                    if (v == "auto") { Inset = InsetView.Auto; return; }
                    if (v == "overview" || v == "wide") { Inset = InsetView.Overview; return; }
                    if (v == "close") { Inset = InsetView.Close; return; }
                    if (v == "self" || v == "own") { Inset = InsetView.Self; return; }
                    Problems.Add("inset: " + Clip(val, 12)); return;
                case "show":
                    if (v == "all") { Show = ShowFilter.All; return; }
                    if (v == "own" || v == "mine") { Show = ShowFilter.Own; return; }
                    if (v == "friendly" || v == "friends") { Show = ShowFilter.Friendly; return; }
                    if (v == "hostile" || v == "enemy") { Show = ShowFilter.Hostile; return; }
                    if (v == "neutral") { Show = ShowFilter.Neutral; return; }
                    Problems.Add("show: " + Clip(val, 12)); return;
                case "follow":
                    if (v == "orbit") { Follow = FollowMode.Orbit; return; }
                    if (v == "chase") { Follow = FollowMode.Chase; return; }
                    if (v == "fixed") { Follow = FollowMode.Fixed; return; }
                    Problems.Add("follow: " + Clip(val, 12)); return;
                case "role":
                    if (v == "main" || v == "console") { Role = ScreenRole.Main; return; }
                    if (v == "map") { Role = ScreenRole.Map; return; }
                    if (v == "chase") { Role = ScreenRole.Chase; return; }
                    if (v == "intel" || v == "board") { Role = ScreenRole.Intel; return; }
                    if (v == "sky") { Role = ScreenRole.Sky; return; }
                    if (v == "holo" || v == "hologram") { Role = ScreenRole.Holo; return; }
                    if (v == "system" || v == "systemmap" || v == "solar") { Role = ScreenRole.System; return; }
                    if (v == "table" || v == "sand" || v == "sandtable") { Role = ScreenRole.Table; return; }
                    Problems.Add("role: " + Clip(val, 12)); return;
                case "link":
                    Link = Clip(Ascii(val), 24).Trim(); return;
                case "keys": Keys = Flag(v, Keys, key); return;
                case "wall":
                    if (v.Length == 0 || v == "off" || v == "none") { Wall = new WallPlace(); return; }
                    WallPlace wp;
                    if (HopelessGodsEye.Wall.Parse(val, out wp)) { Wall = wp; return; }
                    Problems.Add("wall: name col row cols rows"); return;
                case "heat": Heat = Flag(v, Heat, key); return;
                case "paths": Paths = Flag(v, Paths, key); return;
                case "alarm": Alarm = Clip(Ascii(val), 40).Trim(); return;
                case "voice": Voice = Flag(v, Voice, key); return;
                case "voicenav": VoiceNav = Flag(v, VoiceNav, key); return;
                case "maphistory": MapHistory = Flag(v, MapHistory, key); return;
                case "mapore": MapOre = Flag(v, MapOre, key); return;
                case "mapowners": MapOwners = Flag(v, MapOwners, key); return;
                case "mapencounters": MapEncounters = Flag(v, MapEncounters, key); return;
                case "holoview":
                    if (v == "system" || v == "map") { HoloSystem = true; return; }
                    if (v == "ship" || v == "target" || v.Length == 0) { HoloSystem = false; return; }
                    Problems.Add("holoview: " + Clip(val, 12)); return;
                case "holo": Holo = Flag(v, Holo, key); return;
                case "holosize":
                    if (v == "auto") { HoloSizeM = -1; return; }
                    if (Dist(v, out d) && d >= SandTable.MinSideM && d <= SandTable.MaxSideM) { HoloSizeM = d; return; }
                    Problems.Add("holosize: " + Clip(val, 12)); return;
                case "holocells":
                    { int hc; if (int.TryParse(v, out hc) && hc >= SandTable.MinN && hc <= 96) { HoloCells = hc; return; } }
                    Problems.Add("holocells: " + Clip(val, 12)); return;
                case "holorelief":
                    if (Num(v.TrimEnd('x'), out d) && d >= 0.5 && d <= 8) { HoloRelief = d; return; }
                    Problems.Add("holorelief: " + Clip(val, 12)); return;
                case "holoevery":
                    if (Num(v.TrimEnd('s'), out d) && d >= 1 && d <= 60) { HoloEverySec = d; return; }
                    Problems.Add("holoevery: " + Clip(val, 12)); return;
                case "holoblocks":
                    { int hb; if (int.TryParse(v, out hb) && hb >= 1000 && hb <= 20000) { HoloBlocks = hb; return; } }
                    Problems.Add("holoblocks: " + Clip(val, 12)); return;
                case "hololift":
                    { int hl; if (int.TryParse(v, out hl) && hl >= -50 && hl <= 50) { HoloLift = hl; return; } }
                    Problems.Add("hololift: " + Clip(val, 12)); return;
                case "holoscale":
                    if (v == "auto") { HoloScale = -1; return; }
                    if (Num(v, out d) && d >= 0.02 && d <= 1) { HoloScale = d; return; }
                    Problems.Add("holoscale: " + Clip(val, 12)); return;
                case "voicerange":
                    if (Dist(v, out d) && d >= 1 && d <= 1000) { VoiceRangeM = d; return; }
                    Problems.Add("voicerange: " + Clip(val, 12)); return;
                case "voicevolume":
                    int vv;
                    if (int.TryParse(v, out vv) && vv >= 0 && vv <= 100) { VoiceVolume = vv; return; }
                    Problems.Add("voicevolume: " + Clip(val, 12)); return;
                case "voicename": VoiceName = Clip(Ascii(val), 40).Trim(); return;
                case "voicepreset":
                    {
                        string pn = v.Length == 0 ? "auto" : v;
                        bool okName = pn.Length <= 32;
                        foreach (char ch in pn) if (!(char.IsLetterOrDigit(ch) && ch < 128) && ch != '-' && ch != '_') okName = false;
                        if (okName) { VoicePreset = pn; return; }
                        Problems.Add("voicepreset: " + Clip(val, 12)); return;
                    }
                case "voicetheme":
                    if (v == "ryan" || v == "plain") { VoiceTheme = v; return; }
                    Problems.Add("voicetheme: " + Clip(val, 12)); return;
                case "alarmon":
                    if (v == "both" || v == "all") { AlarmOn = 3; return; }
                    if (v == "collision") { AlarmOn = 1; return; }
                    if (v == "hostile") { AlarmOn = 2; return; }
                    if (v == "off" || v == "none") { AlarmOn = 0; return; }
                    Problems.Add("alarmon: " + Clip(val, 12)); return;
                case "alarmrange":
                    if (Dist(v, out d) && d >= 50 && d <= 1e6) { AlarmRangeM = d; return; }
                    Problems.Add("alarmrange: " + Clip(val, 12)); return;
                case "factiontags": FactionTags = Flag(v, FactionTags, key); return;
                case "damage": Damage = Flag(v, Damage, key); return;
                case "routealt":
                    if (Dist(v, out d) && d >= 0 && d <= 10000) { RouteAltM = d; return; }
                    Problems.Add("routealt: " + Clip(val, 12)); return;
                case "replay":
                    if (Num(v.TrimEnd('s'), out d) && d >= 60 && d <= 3600) { ReplaySec = d; return; }
                    Problems.Add("replay: " + Clip(val, 12)); return;
                default:
                    Problems.Add("unknown key: " + Clip(key, 16)); return;
            }
        }

        public static string DefaultSection()
        {
            return "[" + Section + "]\n" +
                   "Role=main\nMode=normal\nPalette=ironbow\nTilt=55\nOrbit=4\nZoom=1\nCycle=20\nCycleRange=20km\n" +
                   "Target=\nResolution=auto\nBudget=6\nLabels=5\nContacts=true\nHud=true\nTouch=on\nTouchRange=6\nFeed=auto\nTrails=true\nVectors=true\nVectorSec=30\nRings=true\nTrailColor=speed\nMiniMap=true\nSort=threat\nWeaponRings=true\nWaypoints=true\n" +
                   "Layout=pip\nInset=auto\nShow=all\nFollow=orbit\nTint=none\nScanlines=auto\nLink=\nKeys=on\nHeat=on\nPaths=on\nFactionTags=on\nDamage=on\nRouteAlt=50\nReplay=600\nAlarm=\nAlarmOn=both\nAlarmRange=3km\nVoice=on\nVoiceRange=30\nVoiceVolume=80\nVoiceName=\nVoiceTheme=ryan\nVoicePreset=auto\nVoiceNav=on\nMapHistory=on\nMapOre=on\nMapOwners=on\nMapEncounters=on\nHoloView=ship\nHolo=on\nHoloSize=auto\nHoloCells=48\nHoloRelief=2\nHoloEvery=3\nHoloBlocks=8000\nHoloLift=0\nHoloScale=auto\n";
        }

        public static string ModeName(Style m)
        {
            switch (m)
            {
                case Style.Crt: return "CRT";
                case Style.Nvg: return "NVG";
                case Style.Flir: return "FLIR";
                case Style.Noir: return "NOIR";
                case Style.Sat: return "SAT";
            }
            return "NORMAL";
        }

        public static string LayoutName(EyeLayout l) { return l == EyeLayout.Single ? "single" : l == EyeLayout.Split ? "split" : "pip"; }
        public static string ShowName(ShowFilter f)
        {
            switch (f) { case ShowFilter.Own: return "own"; case ShowFilter.Friendly: return "friendly"; case ShowFilter.Hostile: return "hostile"; case ShowFilter.Neutral: return "neutral"; }
            return "all";
        }
        public static string RoleName(ScreenRole r)
        {
            switch (r) { case ScreenRole.Map: return "map"; case ScreenRole.Chase: return "chase"; case ScreenRole.Intel: return "intel"; case ScreenRole.Sky: return "sky"; case ScreenRole.Holo: return "holo"; case ScreenRole.System: return "system"; case ScreenRole.Table: return "table"; }
            return "main";
        }
        public static string InsetName(InsetView v)
        {
            switch (v) { case InsetView.Overview: return "overview"; case InsetView.Close: return "close"; case InsetView.Self: return "self"; }
            return "auto";
        }

        /// <summary>Whether a contact passes Show=. Your own ship always does.</summary>
        public static bool ShowPasses(ShowFilter f, Relation r)
        {
            if (r == Relation.Self) return true;
            switch (f)
            {
                case ShowFilter.Own: return r == Relation.Own;
                case ShowFilter.Friendly: return r == Relation.Own || r == Relation.Friend;
                case ShowFilter.Hostile: return r == Relation.Hostile;
                case ShowFilter.Neutral: return r == Relation.Neutral || r == Relation.Unowned;
            }
            return true;
        }

        /// <summary>Scanlines on for this mode?</summary>
        public bool ScanlinesFor(Style m)
        {
            return Scanlines == ScanMode.On || (Scanlines == ScanMode.Auto && (m == Style.Crt || m == Style.Nvg));
        }

        static bool Num(string v, out double d)
        {
            return double.TryParse(v, System.Globalization.NumberStyles.Float,
                                   System.Globalization.CultureInfo.InvariantCulture, out d);
        }

        static bool Dist(string v, out double m)
        {
            double mult = 1;
            string n = v;
            if (n.EndsWith("km")) { mult = 1000; n = n.Substring(0, n.Length - 2); }
            else if (n.EndsWith("m")) n = n.Substring(0, n.Length - 1);
            if (!Num(n.Trim(), out m)) return false;
            m *= mult;
            return true;
        }

        static bool IsTrue(string v) { return v == "true" || v == "on" || v == "yes" || v == "1"; }
        static bool IsFalse(string v) { return v == "false" || v == "off" || v == "no" || v == "0"; }

        bool Flag(string v, bool current, string key)
        {
            if (IsTrue(v)) return true;
            if (IsFalse(v)) return false;
            Problems.Add(key + ": " + Clip(v, 12));
            return current;
        }

        internal static string Clip(string s, int n)
        {
            if (s == null) return "";
            return s.Length <= n ? s : s.Substring(0, n);
        }

        /// <summary>Printable ASCII only: LCD fonts draw a box for a missing glyph.</summary>
        internal static string Ascii(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                sb.Append(c >= 32 && c < 127 ? c : '?');
            }
            return sb.ToString();
        }
    }
}
