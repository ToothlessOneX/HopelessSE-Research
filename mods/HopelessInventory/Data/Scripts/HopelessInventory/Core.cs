// Hopeless Inventory -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// PURE logic: no game types here.
// Item keys are "Type/Subtype" with the MyObjectBuilder_ prefix removed, e.g. "Component/SteelPlate".
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HopelessInventory
{
    public enum Cat { Ore, Ice, Ingot, Component, Tool, Ammo, Bottle, Misc, Gravel }

    public static class Items
    {
        public static readonly string[] CatTag = { "[Ore]", "[Ice]", "[Ingot]", "[Component]", "[Tool]", "[Ammo]", "[Bottle]", "[Misc]", "[Gravel]" };
        public const string EjectTag = "[Eject]", AlertTag = "[Alert]", DisassembleTag = "[Disassemble]", NoUnloadTag = "[NoUnload]", LockerTag = "[Locker]", PickupTag = "[Pickup]";
        public const string LockTag = "[Lock]", NoAutoTag = "[NoAuto]", ScreenTag = "[Inventory]";

        public static string Key(string typeId, string subtype)
        {
            if (typeId.StartsWith("MyObjectBuilder_")) typeId = typeId.Substring(16);
            return typeId + "/" + subtype;
        }
        public static string TypeOf(string key) { int i = key.IndexOf('/'); return i < 0 ? "Component" : key.Substring(0, i); }
        public static string SubOf(string key) { int i = key.IndexOf('/'); return i < 0 ? key : key.Substring(i + 1); }

        public static Cat CatOf(string key)
        {
            string t = TypeOf(key), s = SubOf(key);
            switch (t)
            {
                case "Ore": return s == "Ice" ? Cat.Ice : Cat.Ore;
                case "Ingot": return s == "Stone" ? Cat.Gravel : Cat.Ingot;
                case "Component": return Cat.Component;
                case "PhysicalGunObject": return Cat.Tool;
                case "AmmoMagazine": return Cat.Ammo;
                case "OxygenContainerObject": case "GasContainerObject": return Cat.Bottle;
                default: return Cat.Misc;
            }
        }

        /// Container categories an item may go to, best first (ice falls back to [Ore], bottles to [Tool]).
        public static Cat[] Targets(Cat c)
        {
            switch (c)
            {
                case Cat.Ice: return new[] { Cat.Ice, Cat.Ore };
                case Cat.Bottle: return new[] { Cat.Bottle, Cat.Tool };
                case Cat.Gravel: return new[] { Cat.Gravel, Cat.Ingot };
                default: return new[] { c };
            }
        }

        /// Category tags in a block name. Case-insensitive. [Ingots] and [Components] also match.
        public static List<Cat> TagsOf(string name)
        {
            var l = new List<Cat>();
            if (string.IsNullOrEmpty(name)) return l;
            string n = name.ToLowerInvariant();
            for (int i = 0; i < CatTag.Length; i++)
            {
                string tag = CatTag[i].ToLowerInvariant();
                string plural = tag.Substring(0, tag.Length - 1) + "s]";
                if (n.Contains(tag) || n.Contains(plural)) l.Add((Cat)i);
            }
            return l;
        }
        public static bool Has(string name, string tag) { return name != null && name.IndexOf(tag, StringComparison.OrdinalIgnoreCase) >= 0; }

        /// Quota names: "SteelPlate" means a component; "Ammo/NATO_25x184mm" or "AmmoMagazine/..." are full keys.
        public static string QuotaKey(string name)
        {
            name = name.Trim();
            int i = name.IndexOf('/');
            if (i < 0) return "Component/" + name;
            string t = name.Substring(0, i), s = name.Substring(i + 1);
            if (t.Equals("Ammo", StringComparison.OrdinalIgnoreCase)) t = "AmmoMagazine";
            if (t.Equals("Tool", StringComparison.OrdinalIgnoreCase)) t = "PhysicalGunObject";
            if (t.Equals("Bottle", StringComparison.OrdinalIgnoreCase)) t = "OxygenContainerObject";
            return t + "/" + s;
        }
        /// Name for screens: ore and ingots say which ("Iron Ore", "Iron Ingot"); ice, stone gravel stay short.
        public static string Display(string key)
        {
            string t = TypeOf(key), sub = SubOf(key);
            if (t == "Ore") return sub == "Ice" || sub == "Stone" ? sub : sub + " Ore";
            if (t == "Ingot") return sub == "Stone" ? "Gravel" : sub + " Ingot";
            return sub;
        }
        public static string QuotaName(string key) { return TypeOf(key) == "Component" ? SubOf(key) : key; }
    }

    /// Settings in the manager's CustomData (INI style). Every feature defaults ON.
    public class Config
    {
        public bool Sort = true, Quotas = true, Refineries = true, Reactors = true, Screens = true, DockedShips = false,
            Ice = true, Ammo = true, Bottles = true, Gravel = true, Alerts = true, Unload = true, Restock = true, BuildList = true, Disassemble = true, Touch = true,
            Locker = true, WelderFeed = true, PowerGuard = true, Balance = true, Gas = true,
            Request = true, Bases = true, IceSaver = true, Stats = true, Trash = true, HudAlerts = true, Report = true, LifeSupport = true;
        public double IceSaverHigh = 95, IceSaverLow = 60, HudAlertRange = 2000, ReportMinutes = 60;
        public readonly HashSet<string> Urgent = new HashSet<string>();   // quotas written Motor=50!
        public readonly List<string> TrashList = new List<string>();      // [Trash]: item keys always thrown out
        public double PowerLow = 15, PowerResume = 30, GasAlert = 20, LockerReach = 4;
        public double TouchReach = 10;
        public double FuelLarge = 50, FuelSmall = 10, RefineryFill = 50, QueueBatch = 100, IceFill = 50, AmmoFill = 50, GravelEjectAt = 90, CargoAlert = 90, FuelAlertHours = 1;
        public readonly List<KeyValuePair<string, double>> Quota = new List<KeyValuePair<string, double>>();
        public readonly List<string> OrePriority = new List<string>();   // empty = auto (lowest ingot stock first)
        public readonly List<KeyValuePair<string, double>> Max = new List<KeyValuePair<string, double>>();   // [Max]: above this goes to disassembly
        public readonly List<string> Problems = new List<string>();

        public static readonly string[,] DefaultQuota =
        {
            { "SteelPlate", "1000" }, { "InteriorPlate", "300" }, { "Construction", "500" }, { "Computer", "200" },
            { "MetalGrid", "200" }, { "Motor", "200" }, { "LargeTube", "100" }, { "SmallTube", "300" },
            { "Display", "50" }, { "BulletproofGlass", "100" }, { "PowerCell", "50" }, { "Girder", "100" },
            { "Detector", "20" }, { "RadioCommunication", "20" }, { "Medical", "10" }, { "Reactor", "20" },
            { "Thrust", "50" }, { "SolarCell", "20" },
        };

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static Config Defaults()
        {
            var c = new Config();
            for (int i = 0; i < DefaultQuota.GetLength(0); i++) c.Quota.Add(new KeyValuePair<string, double>(Items.QuotaKey(DefaultQuota[i, 0]), double.Parse(DefaultQuota[i, 1], Inv)));
            return c;
        }

        /// Parse CustomData. Text outside our sections is kept by Write. Unknown or bad lines go to Problems.
        public static Config Parse(string text, out bool found)
        {
            found = false;
            var c = new Config();
            if (text == null) text = "";
            string sec = null; bool quotaSeen = false;
            foreach (var raw in text.Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("#") || l.StartsWith(";")) continue;
                if (l.StartsWith("[") && l.EndsWith("]")) { sec = l.Substring(1, l.Length - 2).Trim(); if (sec == Credit.Section) found = true; if (sec == "Quotas") quotaSeen = true; continue; }
                if (sec == Credit.Section)
                {
                    int e = l.IndexOf('='); if (e < 0) { c.Problems.Add("not key=value: " + l); continue; }
                    string k = l.Substring(0, e).Trim(), v = l.Substring(e + 1).Trim();
                    bool b; double d;
                    switch (k.ToLowerInvariant())
                    {
                        case "sort": if (Bool(v, out b)) c.Sort = b; else c.Problems.Add("Sort: " + v); break;
                        case "quotas": if (Bool(v, out b)) c.Quotas = b; else c.Problems.Add("Quotas: " + v); break;
                        case "refineries": if (Bool(v, out b)) c.Refineries = b; else c.Problems.Add("Refineries: " + v); break;
                        case "reactors": if (Bool(v, out b)) c.Reactors = b; else c.Problems.Add("Reactors: " + v); break;
                        case "screens": if (Bool(v, out b)) c.Screens = b; else c.Problems.Add("Screens: " + v); break;
                        case "ice": if (Bool(v, out b)) c.Ice = b; else c.Problems.Add("Ice: " + v); break;
                        case "ammo": if (Bool(v, out b)) c.Ammo = b; else c.Problems.Add("Ammo: " + v); break;
                        case "bottles": if (Bool(v, out b)) c.Bottles = b; else c.Problems.Add("Bottles: " + v); break;
                        case "gravel": if (Bool(v, out b)) c.Gravel = b; else c.Problems.Add("Gravel: " + v); break;
                        case "alerts": if (Bool(v, out b)) c.Alerts = b; else c.Problems.Add("Alerts: " + v); break;
                        case "unload": if (Bool(v, out b)) c.Unload = b; else c.Problems.Add("Unload: " + v); break;
                        case "restock": if (Bool(v, out b)) c.Restock = b; else c.Problems.Add("Restock: " + v); break;
                        case "buildlist": if (Bool(v, out b)) c.BuildList = b; else c.Problems.Add("BuildList: " + v); break;
                        case "disassemble": if (Bool(v, out b)) c.Disassemble = b; else c.Problems.Add("Disassemble: " + v); break;
                        case "touch": if (Bool(v, out b)) c.Touch = b; else c.Problems.Add("Touch: " + v); break;
                        case "locker": if (Bool(v, out b)) c.Locker = b; else c.Problems.Add("Locker: " + v); break;
                        case "welderfeed": if (Bool(v, out b)) c.WelderFeed = b; else c.Problems.Add("WelderFeed: " + v); break;
                        case "powerguard": if (Bool(v, out b)) c.PowerGuard = b; else c.Problems.Add("PowerGuard: " + v); break;
                        case "balance": if (Bool(v, out b)) c.Balance = b; else c.Problems.Add("Balance: " + v); break;
                        case "gas": if (Bool(v, out b)) c.Gas = b; else c.Problems.Add("Gas: " + v); break;
                        case "request": if (Bool(v, out b)) c.Request = b; else c.Problems.Add("Request: " + v); break;
                        case "bases": if (Bool(v, out b)) c.Bases = b; else c.Problems.Add("Bases: " + v); break;
                        case "icesaver": if (Bool(v, out b)) c.IceSaver = b; else c.Problems.Add("IceSaver: " + v); break;
                        case "stats": if (Bool(v, out b)) c.Stats = b; else c.Problems.Add("Stats: " + v); break;
                        case "trash": if (Bool(v, out b)) c.Trash = b; else c.Problems.Add("Trash: " + v); break;
                        case "hudalerts": if (Bool(v, out b)) c.HudAlerts = b; else c.Problems.Add("HudAlerts: " + v); break;
                        case "report": if (Bool(v, out b)) c.Report = b; else c.Problems.Add("Report: " + v); break;
                        case "lifesupport": if (Bool(v, out b)) c.LifeSupport = b; else c.Problems.Add("LifeSupport: " + v); break;
                        case "icesaverhigh": if (Num(v, 1, 100, out d)) c.IceSaverHigh = d; else c.Problems.Add("IceSaverHigh: " + v); break;
                        case "icesaverlow": if (Num(v, 0, 100, out d)) c.IceSaverLow = d; else c.Problems.Add("IceSaverLow: " + v); break;
                        case "hudalertrange": if (Num(v, 0, 1e7, out d)) c.HudAlertRange = d; else c.Problems.Add("HudAlertRange: " + v); break;
                        case "reportminutes": if (Num(v, 0, 10000, out d)) c.ReportMinutes = d; else c.Problems.Add("ReportMinutes: " + v); break;
                        case "powerlow": if (Num(v, 0, 100, out d)) c.PowerLow = d; else c.Problems.Add("PowerLow: " + v); break;
                        case "powerresume": if (Num(v, 0, 100, out d)) c.PowerResume = d; else c.Problems.Add("PowerResume: " + v); break;
                        case "gasalert": if (Num(v, 0, 100, out d)) c.GasAlert = d; else c.Problems.Add("GasAlert: " + v); break;
                        case "lockerreach": if (Num(v, 1, 20, out d)) c.LockerReach = d; else c.Problems.Add("LockerReach: " + v); break;
                        case "touchreach": if (Num(v, 1, 30, out d)) c.TouchReach = d; else c.Problems.Add("TouchReach: " + v); break;
                        case "icefill": if (Num(v, 1, 100, out d)) c.IceFill = d; else c.Problems.Add("IceFill: " + v); break;
                        case "ammofill": if (Num(v, 1, 100, out d)) c.AmmoFill = d; else c.Problems.Add("AmmoFill: " + v); break;
                        case "graveleject": if (Num(v, 1, 100, out d)) c.GravelEjectAt = d; else c.Problems.Add("GravelEject: " + v); break;
                        case "cargoalert": if (Num(v, 1, 100, out d)) c.CargoAlert = d; else c.Problems.Add("CargoAlert: " + v); break;
                        case "fuelalerthours": if (Num(v, 0, 1000, out d)) c.FuelAlertHours = d; else c.Problems.Add("FuelAlertHours: " + v); break;
                        case "dockedships": if (Bool(v, out b)) c.DockedShips = b; else c.Problems.Add("DockedShips: " + v); break;
                        case "reactorfuellarge": if (Num(v, 0, 100000, out d)) c.FuelLarge = d; else c.Problems.Add("ReactorFuelLarge: " + v); break;
                        case "reactorfuelsmall": if (Num(v, 0, 100000, out d)) c.FuelSmall = d; else c.Problems.Add("ReactorFuelSmall: " + v); break;
                        case "refineryfill": if (Num(v, 1, 100, out d)) c.RefineryFill = d; else c.Problems.Add("RefineryFill: " + v); break;
                        case "queuebatch": if (Num(v, 1, 100000, out d)) c.QueueBatch = d; else c.Problems.Add("QueueBatch: " + v); break;
                        default: c.Problems.Add("unknown setting " + k); break;
                    }
                }
                else if (sec == "Quotas")
                {
                    int e = l.IndexOf('='); double d; string val = e < 0 ? "" : l.Substring(e + 1).Trim(); bool urgent = val.EndsWith("!");
                    if (urgent) val = val.Substring(0, val.Length - 1).Trim();
                    if (e < 0 || !Num(val, 0, 1e9, out d)) { c.Problems.Add("quota line: " + l); continue; }
                    string qk = Items.QuotaKey(l.Substring(0, e));
                    c.Quota.Add(new KeyValuePair<string, double>(qk, d)); if (urgent) c.Urgent.Add(qk);
                }
                else if (sec == "Max")
                {
                    int e = l.IndexOf('='); double d;
                    if (e < 0 || !Num(l.Substring(e + 1).Trim(), 0, 1e9, out d)) { c.Problems.Add("max line: " + l); continue; }
                    c.Max.Add(new KeyValuePair<string, double>(Items.QuotaKey(l.Substring(0, e)), d));
                }
                else if (sec == "Trash")
                {
                    int e = l.IndexOf('='); string name = (e < 0 ? l : l.Substring(0, e)).Trim();
                    if (name.Length > 0) c.TrashList.Add(Items.QuotaKey(name));
                }
                else if (sec == "OrePriority")
                {
                    foreach (var p in l.Split(','))
                    {
                        var o = p.Trim(); if (o.Length == 0 || o.Equals("auto", StringComparison.OrdinalIgnoreCase)) continue;
                        c.OrePriority.Add(o);
                    }
                }
            }
            if (!quotaSeen) c.Quota.AddRange(Defaults().Quota);          // no [Quotas] section yet: the defaults
            return c;
        }

        static bool Bool(string v, out bool b)
        {
            v = v.ToLowerInvariant(); b = v == "true" || v == "on" || v == "yes" || v == "1";
            return b || v == "false" || v == "off" || v == "no" || v == "0";
        }
        static bool Num(string v, double lo, double hi, out double d)
        {
            return double.TryParse(v, NumberStyles.Float, Inv, out d) && d >= lo && d <= hi;
        }

        /// Our three sections, written in full (used the first time, so the player sees every setting).
        public string Write()
        {
            var sb = new StringBuilder();
            sb.Append('[').Append(Credit.Section).Append("]\n");
            sb.Append("# ").Append(Credit.Banner()).Append(". Every feature is on by default.\n");
            sb.Append("Sort=").Append(Sort).Append('\n');
            sb.Append("Quotas=").Append(Quotas).Append('\n');
            sb.Append("Refineries=").Append(Refineries).Append('\n');
            sb.Append("Reactors=").Append(Reactors).Append('\n');
            sb.Append("Screens=").Append(Screens).Append('\n');
            sb.Append("# Touch: click the manager's own screen: page tabs, and - / + on the QUOTAS page (needs terminal access). Reach in metres.\n");
            sb.Append("Touch=").Append(Touch).Append('\n').Append("TouchReach=").Append(TouchReach.ToString(Inv)).Append('\n');
            sb.Append("# Locker: a cargo box named [Locker] is kept stocked; a player within LockerReach m gets the [Locker] list\n# (in that box's Custom Data; [Locker:PlayerName] for one player) put into their own inventory.\n");
            sb.Append("Locker=").Append(Locker).Append('\n').Append("LockerReach=").Append(LockerReach.ToString(Inv)).Append('\n');
            sb.Append("# WelderFeed: a docked ship with a working projector gets the parts its blueprint still needs.\n");
            sb.Append("WelderFeed=").Append(WelderFeed).Append('\n');
            sb.Append("# PowerGuard: battery charge below PowerLow % switches OFF refineries and assemblers (not [NoAuto] ones)\n# until it is back to PowerResume %. Only the blocks it switched off are switched on again.\n");
            sb.Append("PowerGuard=").Append(PowerGuard).Append('\n').Append("PowerLow=").Append(PowerLow.ToString(Inv)).Append('\n').Append("PowerResume=").Append(PowerResume.ToString(Inv)).Append('\n');
            sb.Append("# Balance: boxes with the same tag are kept equally full.\n");
            sb.Append("Balance=").Append(Balance).Append('\n');
            sb.Append("# Gas: hydrogen and oxygen tank levels on the PLAN page; alert below GasAlert %.\n");
            sb.Append("Gas=").Append(Gas).Append('\n').Append("GasAlert=").Append(GasAlert.ToString(Inv)).Append('\n');
            sb.Append("# Request: chat /hinv get 50 steel -> a box named [Pickup] near you (or your inventory at a [Locker]).\n");
            sb.Append("Request=").Append(Request).Append('\n');
            sb.Append("# Bases: the BASES page shows your other bases with a manager in two-way antenna range (or laser-linked).\n");
            sb.Append("Bases=").Append(Bases).Append('\n');
            sb.Append("# IceSaver: O2/H2 generators OFF when every gas has tanks at IceSaverHigh %, ON again below IceSaverLow %.\n");
            sb.Append("IceSaver=").Append(IceSaver).Append('\n').Append("IceSaverHigh=").Append(IceSaverHigh.ToString(Inv)).Append('\n').Append("IceSaverLow=").Append(IceSaverLow.ToString(Inv)).Append('\n');
            sb.Append("# Stats: the STATS page (how busy each refinery and assembler is, what it made per hour).\n");
            sb.Append("Stats=").Append(Stats).Append('\n');
            sb.Append("# Trash: items in the [Trash] list go out through [Eject] connectors.\n");
            sb.Append("Trash=").Append(Trash).Append('\n');
            sb.Append("# HudAlerts: new alerts show on screen and in chat for players with access within HudAlertRange m.\n");
            sb.Append("HudAlerts=").Append(HudAlerts).Append('\n').Append("HudAlertRange=").Append(HudAlertRange.ToString(Inv)).Append('\n');
            sb.Append("# Report: a chat summary every ReportMinutes (0 = only on /hinv report).\n");
            sb.Append("Report=").Append(Report).Append('\n').Append("ReportMinutes=").Append(ReportMinutes.ToString(Inv)).Append('\n');
            sb.Append("# LifeSupport: medical rooms and survival kits checked for power and gas (PLAN page, alerts).\n");
            sb.Append("LifeSupport=").Append(LifeSupport).Append('\n');
            sb.Append("# Ice into O2/H2 generators, ammo into guns and turrets (percent of their space), empty bottles to refill.\n");
            sb.Append("Ice=").Append(Ice).Append('\n').Append("IceFill=").Append(IceFill.ToString(Inv)).Append('\n');
            sb.Append("Ammo=").Append(Ammo).Append('\n').Append("AmmoFill=").Append(AmmoFill.ToString(Inv)).Append('\n');
            sb.Append("Bottles=").Append(Bottles).Append('\n');
            sb.Append("# Gravel goes to a [Gravel] box; above GravelEject % cargo it goes out of connectors named [Eject].\n");
            sb.Append("Gravel=").Append(Gravel).Append('\n').Append("GravelEject=").Append(GravelEjectAt.ToString(Inv)).Append('\n');
            sb.Append("# Alerts: lights and sound blocks named [Alert], and a red line on the screens.\n");
            sb.Append("# Docked ships (by connector, yours or your faction's): ore and ice come in; a ship with a [Load] list in any block's\n# Custom Data (lines like SteelPlate=200) is topped up from here.\n");
            sb.Append("Unload=").Append(Unload).Append('\n').Append("Restock=").Append(Restock).Append('\n');
            sb.Append("# Build list: parts for the blocks a projector still shows are queued too.\n");
            sb.Append("BuildList=").Append(BuildList).Append('\n');
            sb.Append("# Disassemble: items above their [Max] go to an assembler named [Disassemble]. No [Max] lines = nothing happens.\n");
            sb.Append("Disassemble=").Append(Disassemble).Append('\n');
            sb.Append("Alerts=").Append(Alerts).Append('\n').Append("CargoAlert=").Append(CargoAlert.ToString(Inv)).Append('\n').Append("FuelAlertHours=").Append(FuelAlertHours.ToString(Inv)).Append('\n');
            sb.Append("# DockedShips=true also sorts ships docked by connector (they may belong to someone else).\n");
            sb.Append("DockedShips=").Append(DockedShips).Append('\n');
            sb.Append("# Uranium (kg) kept in each reactor.\n");
            sb.Append("ReactorFuelLarge=").Append(FuelLarge.ToString(Inv)).Append('\n');
            sb.Append("ReactorFuelSmall=").Append(FuelSmall.ToString(Inv)).Append('\n');
            sb.Append("# Refinery input kept this full (percent of its volume).\n");
            sb.Append("RefineryFill=").Append(RefineryFill.ToString(Inv)).Append('\n');
            sb.Append("# Most of one item put in the assembler queues at one time.\n");
            sb.Append("QueueBatch=").Append(QueueBatch.ToString(Inv)).Append('\n');
            sb.Append("\n[Quotas]\n# Keep this many in stock. Name = component; use Ammo/<subtype>, Tool/<subtype> or Bottle/<subtype> for others.\n");
            foreach (var q in Quota) sb.Append(Items.QuotaName(q.Key)).Append('=').Append(q.Value.ToString(Inv)).Append(Urgent.Contains(q.Key) ? "!" : "").Append('\n');
            sb.Append("\n[Trash]\n# Items always thrown out through connectors named [Eject], one per line, e.g. Ore/Scrap\n");
            foreach (var t in TrashList) sb.Append(Items.QuotaName(t)).Append('\n');
            sb.Append("\n[Max]\n# Most to keep; the rest is disassembled (assembler named [Disassemble]). Example: SteelPlate=20000\n");
            foreach (var q in Max) sb.Append(Items.QuotaName(q.Key)).Append('=').Append(q.Value.ToString(Inv)).Append('\n');
            sb.Append("\n[OrePriority]\n# Ore names, best first, e.g. Platinum, Uranium, Iron. Empty or auto = the ingot you have least of first.\nauto\n");
            return sb.ToString();
        }
    }

    /// One setting in the [HopelessInventory] section, for the terminal controls. Bools are 0 / 1. PURE.
    public class Setting
    {
        public string Key, Label, Tip; public bool IsBool; public double Min, Max, Step = 1; public Func<Config, double> Get;
        static Setting B(string k, string label, string tip, Func<Config, bool> g) { return new Setting { Key = k, Label = label, Tip = tip, IsBool = true, Min = 0, Max = 1, Get = c => g(c) ? 1 : 0 }; }
        static Setting N(string k, string label, string tip, double lo, double hi, double step, Func<Config, double> g) { return new Setting { Key = k, Label = label, Tip = tip, Min = lo, Max = hi, Step = step, Get = g }; }
        public static readonly Setting[] All =
        {
            B("Sort", "Sort cargo", "Items go to boxes tagged [Ore] [Ingot] [Component] ...", c => c.Sort),
            B("Balance", "Balance boxes", "Boxes with the same tag kept equally full", c => c.Balance),
            B("Quotas", "Keep quotas", "Queue assemblers for the [Quotas] list", c => c.Quotas),
            B("BuildList", "Projector build list", "Parts that projectors need count as quotas", c => c.BuildList),
            B("Refineries", "Feed refineries", "Ore into refineries, least ingots first", c => c.Refineries),
            B("Reactors", "Fuel reactors", "Uranium into reactors", c => c.Reactors),
            B("Ice", "Ice to generators", "Ice into O2/H2 generators", c => c.Ice),
            B("IceSaver", "Ice saver", "Generators off when tanks are full", c => c.IceSaver),
            B("Ammo", "Ammo to guns", "Ammo into turrets and guns", c => c.Ammo),
            B("Bottles", "Refill bottles", "Bottles to generators and tanks; switches auto-refill on", c => c.Bottles),
            B("Gravel", "Eject gravel", "Gravel out through [Eject] connectors when cargo is full", c => c.Gravel),
            B("Trash", "Eject trash", "[Trash] list out through [Eject] connectors", c => c.Trash),
            B("Unload", "Unload docked ships", "Ore, ice, gravel off docked ships", c => c.Unload),
            B("Restock", "Restock docked ships", "[Load] lists and ship profiles", c => c.Restock),
            B("WelderFeed", "Welder ship feed", "Parts for a docked ship's projector", c => c.WelderFeed),
            B("Disassemble", "Disassemble surplus", "Above [Max], in an assembler named [Disassemble]", c => c.Disassemble),
            B("Locker", "Lockers", "[Locker] boxes stock players", c => c.Locker),
            B("Request", "Item requests", "/hinv get to a [Pickup] box", c => c.Request),
            B("PowerGuard", "Power guard", "Production off when batteries are low", c => c.PowerGuard),
            B("Gas", "Gas levels", "H2 and O2 on the PLAN page", c => c.Gas),
            B("LifeSupport", "Life support check", "Medical rooms and survival kits", c => c.LifeSupport),
            B("Alerts", "Alerts", "[Alert] lights and sound blocks", c => c.Alerts),
            B("HudAlerts", "Alerts on HUD", "New alerts on screen and in chat", c => c.HudAlerts),
            B("Report", "Shift report", "Chat summary every ReportMinutes", c => c.Report),
            B("Stats", "Production stats", "STATS page", c => c.Stats),
            B("Bases", "Other bases", "BASES page", c => c.Bases),
            B("Screens", "Screens", "Draw on the manager and [Inventory] screens", c => c.Screens),
            B("Touch", "Touch screen", "Click the manager's screen", c => c.Touch),
            B("DockedShips", "Sort docked ships", "Also sort ships docked by connector", c => c.DockedShips),
            N("ReactorFuelLarge", "Reactor fuel large (kg)", "Uranium kept in each large reactor", 0, 1000, 5, c => c.FuelLarge),
            N("ReactorFuelSmall", "Reactor fuel small (kg)", "Uranium kept in each small reactor", 0, 200, 1, c => c.FuelSmall),
            N("RefineryFill", "Refinery fill (%)", "", 1, 100, 5, c => c.RefineryFill),
            N("QueueBatch", "Queue batch", "Most of one item queued at a time", 1, 1000, 10, c => c.QueueBatch),
            N("IceFill", "Ice fill (%)", "", 1, 100, 5, c => c.IceFill),
            N("AmmoFill", "Ammo fill (%)", "", 1, 100, 5, c => c.AmmoFill),
            N("GravelEject", "Eject gravel above (%)", "Cargo fill", 1, 100, 5, c => c.GravelEjectAt),
            N("CargoAlert", "Cargo alert (%)", "", 1, 100, 5, c => c.CargoAlert),
            N("FuelAlertHours", "Uranium alert (hours)", "", 0, 100, 0.5, c => c.FuelAlertHours),
            N("GasAlert", "Gas alert (%)", "", 0, 100, 5, c => c.GasAlert),
            N("PowerLow", "Power guard off below (%)", "", 0, 100, 5, c => c.PowerLow),
            N("PowerResume", "Power guard on at (%)", "", 0, 100, 5, c => c.PowerResume),
            N("IceSaverHigh", "Ice saver off at (%)", "", 1, 100, 5, c => c.IceSaverHigh),
            N("IceSaverLow", "Ice saver on below (%)", "", 0, 100, 5, c => c.IceSaverLow),
            N("LockerReach", "Locker reach (m)", "", 1, 20, 1, c => c.LockerReach),
            N("TouchReach", "Touch reach (m)", "", 1, 30, 1, c => c.TouchReach),
            N("HudAlertRange", "HUD alert range (m)", "", 0, 50000, 500, c => c.HudAlertRange),
            N("ReportMinutes", "Report every (min)", "0 = only on /hinv report", 0, 600, 15, c => c.ReportMinutes),
        };
        public static string Format(Setting s, double v) { return s.IsBool ? (v > 0.5 ? "true" : "false") : v.ToString(CultureInfo.InvariantCulture); }
    }

    /// Change one key=value line in the [HopelessInventory] section, keeping every other line. PURE.
    public static class CfgEdit
    {
        public static string Set(string text, string key, string value)
        {
            var lines = new List<string>((text ?? "").Replace("\r\n", "\n").Split('\n'));
            bool inSec = false; int sec = -1, last = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                string l = lines[i].Trim();
                if (l.StartsWith("[") && l.EndsWith("]")) { inSec = l == "[" + Credit.Section + "]"; if (inSec) { sec = i; last = i; } continue; }
                if (!inSec || l.Length == 0 || l.StartsWith("#")) continue;
                last = i;
                int e = l.IndexOf('='); if (e < 0) continue;
                if (l.Substring(0, e).Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) { lines[i] = key + "=" + value; return string.Join("\n", lines); }
            }
            if (sec < 0) { lines.Insert(0, "[" + Credit.Section + "]"); lines.Insert(1, key + "=" + value); return string.Join("\n", lines); }
            lines.Insert(last + 1, key + "=" + value); return string.Join("\n", lines);
        }
    }

    /// "/hinv get 50 steel plate" and item names. PURE.
    public static class Request
    {
        public static bool Parse(string text, out double amount, out string term)
        {
            amount = 1; term = ""; if (text == null) return false;
            var p = text.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int i = 0; if (p.Length > 0 && p[0].StartsWith("/")) i++;
            if (p.Length > i && p[i].Equals("get", StringComparison.OrdinalIgnoreCase)) i++;
            double d; if (p.Length > i && double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d > 0) { amount = d; i++; }
            term = string.Join(" ", p, i, p.Length - i).Trim();
            return term.Length > 0;
        }
        static string Norm(string t) { var sb = new StringBuilder(); foreach (char c in t.ToLowerInvariant()) if (char.IsLetterOrDigit(c)) sb.Append(c); return sb.ToString(); }
        /// Best item key for a typed name: exact name, then name starts with it, then contains it; components first, then most in stock.
        public static string Match(string term, Dictionary<string, double> stock)
        {
            string t = Norm(term); if (t.Length == 0) return null;
            string best = null; int bestScore = -1; double bestHave = -1;
            foreach (var kv in stock)
            {
                if (kv.Value <= 0) continue;
                string a = Norm(Items.Display(kv.Key)), b = Norm(Items.SubOf(kv.Key));
                int sc = a == t || b == t ? 3 : a.StartsWith(t) || b.StartsWith(t) ? 2 : a.Contains(t) || b.Contains(t) ? 1 : 0;
                if (sc == 0) continue;
                if (Items.CatOf(kv.Key) == Cat.Component) sc = sc * 2 + 1; else sc *= 2;
                if (sc > bestScore || sc == bestScore && kv.Value > bestHave) { best = kv.Key; bestScore = sc; bestHave = kv.Value; }
            }
            return best;
        }
    }

    /// Ship profiles: a base connector named "Dock [Miner]" gives a ship docked there the [Profile:Miner] list
    /// from the manager's Custom Data. PURE.
    public static class Profiles
    {
        static readonly string[] Known = { "[Eject]", "[NoUnload]", "[Lock]", "[NoAuto]", "[Inventory]", "[Alert]" };
        public static List<KeyValuePair<string, double>> For(string connectorName, string managerText)
        {
            var o = new List<KeyValuePair<string, double>>(); if (string.IsNullOrEmpty(connectorName)) return o;
            int i = 0;
            while ((i = connectorName.IndexOf('[', i)) >= 0)
            {
                int e = connectorName.IndexOf(']', i); if (e < 0) break;
                string tag = connectorName.Substring(i, e - i + 1); i = e + 1;
                bool known = false; foreach (var k in Known) if (k.Equals(tag, StringComparison.OrdinalIgnoreCase)) known = true;
                if (known) continue;
                var l = LoadList.Section(managerText, "[Profile:" + tag.Substring(1, tag.Length - 2).Trim() + "]", null);
                foreach (var q in l) { int j = o.FindIndex(x => x.Key == q.Key); if (j < 0) o.Add(q); else if (q.Value > o[j].Value) o[j] = q; }
            }
            return o;
        }
    }

    /// How busy one production block is, and what it made, over the last hour, in one-minute buckets. PURE.
    public class Throughput
    {
        class Bucket { public double T; public int Busy, Wait, Total; public readonly Dictionary<string, double> Made = new Dictionary<string, double>(); }
        readonly List<Bucket> m_b = new List<Bucket>();
        Bucket Cur(double t) { if (m_b.Count == 0 || t - m_b[m_b.Count - 1].T >= 60) { m_b.Add(new Bucket { T = t }); while (m_b.Count > 61) m_b.RemoveAt(0); } return m_b[m_b.Count - 1]; }
        public void Sample(double t, bool busy, bool waiting) { var b = Cur(t); b.Total++; if (busy) b.Busy++; else if (waiting) b.Wait++; }
        public void Made(double t, string key, double amount) { var b = Cur(t); double a; b.Made.TryGetValue(key, out a); b.Made[key] = a + amount; }
        public double Span(double now) { return m_b.Count == 0 ? 0 : now - m_b[0].T; }
        public double BusyPct { get { int b = 0, n = 0; foreach (var x in m_b) { b += x.Busy; n += x.Total; } return n == 0 ? 0 : 100.0 * b / n; } }
        public double WaitPct { get { int w = 0, n = 0; foreach (var x in m_b) { w += x.Wait; n += x.Total; } return n == 0 ? 0 : 100.0 * w / n; } }
        /// Per hour over the buckets kept (at least 2 minutes of data, else false).
        public bool PerHour(double now, Dictionary<string, double> into)
        {
            double span = Span(now); if (span < 120) return false;
            foreach (var x in m_b) foreach (var kv in x.Made) { double a; into.TryGetValue(kv.Key, out a); into[kv.Key] = a + kv.Value * 3600 / span; }
            return true;
        }
    }

    /// Quota editing from the touch screen. PURE.
    public static class QuotaEdit
    {
        /// One click step: 5 under 50, 25 under 500, 100 under 5000, else 1000.
        public static double Step(double v) { return v < 50 ? 5 : v < 500 ? 25 : v < 5000 ? 100 : 1000; }
        public static double Next(double v, int sign)
        {
            double st = sign > 0 ? Step(v) : Step(Math.Max(0, v - 1e-9));
            double n = sign > 0 ? Math.Floor(v / st) * st + st : Math.Ceiling(v / st) * st - st;
            return Math.Max(0, n);
        }
        /// The Custom Data with the [Quotas] line for key moved one step (added when missing; the section too).
        /// Every other line is kept as it was. newValue = the value written.
        public static string Apply(string text, string key, int sign, out double newValue)
        {
            text = text ?? ""; newValue = 0;
            var lines = new List<string>(text.Replace("\r\n", "\n").Split('\n'));
            bool inQ = false; int sec = -1, last = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                string l = lines[i].Trim();
                if (l.StartsWith("[") && l.EndsWith("]")) { inQ = l == "[Quotas]"; if (inQ) { sec = i; last = i; } continue; }
                if (!inQ) continue;
                if (l.Length > 0 && !l.StartsWith("#") && !l.StartsWith(";")) last = i;
                int e = l.IndexOf('='); double d;
                if (e < 0 || l.StartsWith("#") || Items.QuotaKey(l.Substring(0, e)) != key) continue;
                string val = l.Substring(e + 1).Trim(); bool urgent = val.EndsWith("!"); if (urgent) val = val.TrimEnd('!').Trim();
                if (!double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) d = 0;
                newValue = sign == 0 ? d : Next(d, sign);
                if (sign == 0) urgent = !urgent;           // sign 0 = switch urgent on / off
                lines[i] = l.Substring(0, e).Trim() + "=" + newValue.ToString(CultureInfo.InvariantCulture) + (urgent ? "!" : "");
                return string.Join("\n", lines);
            }
            newValue = sign == 0 ? 0 : Next(0, sign);
            string add = Items.QuotaName(key) + "=" + newValue.ToString(CultureInfo.InvariantCulture) + (sign == 0 ? "!" : "");
            if (sec < 0) { while (lines.Count > 0 && lines[lines.Count - 1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1); lines.Add(""); lines.Add("[Quotas]"); lines.Add(add); }
            else lines.Insert(last + 1, add);
            return string.Join("\n", lines);
        }
    }

    /// What a build list still costs: parts short, the ingots for them, the ingots short and the ore to mine. PURE.
    public class Bill
    {
        public readonly Dictionary<string, double> PartsShort = new Dictionary<string, double>(), IngotNeed = new Dictionary<string, double>(),
            IngotShort = new Dictionary<string, double>(), OreShort = new Dictionary<string, double>();
        public readonly List<string> NoRecipe = new List<string>();

        /// parts: what the projectors still need. perUnit: ingots one part uses. oreFor(ingot, out ore, out orePerIngot).
        public static Bill Of(Dictionary<string, double> parts, Dictionary<string, double> stock, Func<string, List<KeyValuePair<string, double>>> perUnit, OreFor oreFor)
        {
            var b = new Bill();
            foreach (var p in parts)
            {
                double h; stock.TryGetValue(p.Key, out h);
                double sh = Math.Ceiling(p.Value - h); if (sh <= 0) continue;
                b.PartsShort[p.Key] = sh;
                var per = perUnit(p.Key); if (per == null) { b.NoRecipe.Add(p.Key); continue; }
                foreach (var q in per) { double a; b.IngotNeed.TryGetValue(q.Key, out a); b.IngotNeed[q.Key] = a + q.Value * sh; }
            }
            var oreNeed = new Dictionary<string, double>();
            foreach (var n in b.IngotNeed)
            {
                double h; stock.TryGetValue(n.Key, out h);
                double sh = n.Value - h; if (sh <= 1e-6) continue;
                b.IngotShort[n.Key] = sh;
                string ore; double ratio; if (!oreFor(n.Key, out ore, out ratio)) continue;
                double a; oreNeed.TryGetValue(ore, out a); oreNeed[ore] = a + sh * ratio;
            }
            foreach (var o in oreNeed) { double oh; stock.TryGetValue(o.Key, out oh); if (o.Value - oh > 1e-6) b.OreShort[o.Key] = o.Value - oh; }
            return b;
        }
    }
    public delegate bool OreFor(string ingot, out string ore, out double orePerIngot);

    /// A docked ship's [Load] list (in any block's Custom Data): "SteelPlate=200", "Ingot/Uranium=50". PURE.
    public static class LoadList
    {
        public static List<KeyValuePair<string, double>> Parse(string text, List<string> problems) { return Section(text, "[Load]", problems); }

        /// The item list in one section ("[Load]", "[Locker]", "[Locker:David]"). PURE.
        public static List<KeyValuePair<string, double>> Section(string text, string header, List<string> problems)
        {
            var l = new List<KeyValuePair<string, double>>(); if (string.IsNullOrEmpty(text)) return l;
            bool on = false;
            foreach (var raw in text.Split('\n'))
            {
                string t = raw.Trim(); if (t.Length == 0 || t.StartsWith("#")) continue;
                if (t.StartsWith("[") && t.EndsWith("]")) { on = t.Equals(header, StringComparison.OrdinalIgnoreCase); continue; }
                if (!on) continue;
                int e = t.IndexOf('='); double d;
                if (e < 0 || !double.TryParse(t.Substring(e + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d) || d < 0) { if (problems != null) problems.Add("load line: " + t); continue; }
                l.Add(new KeyValuePair<string, double>(Items.QuotaKey(t.Substring(0, e)), d));
            }
            return l;
        }
        public static bool Has(string text) { return text != null && text.IndexOf("[Load]", StringComparison.OrdinalIgnoreCase) >= 0; }

        /// A player's locker list: [Locker] for everyone, then [Locker:Name] lines for that player replace or add. PURE.
        public static List<KeyValuePair<string, double>> Locker(string text, string player, List<string> problems)
        {
            var all = Section(text, "[Locker]", problems);
            if (!string.IsNullOrEmpty(player))
                foreach (var p in Section(text, "[Locker:" + player + "]", problems))
                {
                    int i = all.FindIndex(x => x.Key == p.Key);
                    if (i >= 0) all[i] = p; else all.Add(p);
                }
            return all;
        }

        /// What a locker box itself keeps: for each item the most any player's list asks. PURE.
        public static List<KeyValuePair<string, double>> LockerStock(string text, List<string> players)
        {
            var o = new List<KeyValuePair<string, double>>();
            var lists = new List<List<KeyValuePair<string, double>>> { Locker(text, null, null) };
            foreach (var p in players) lists.Add(Locker(text, p, null));
            foreach (var l in lists) foreach (var q in l)
                {
                    int i = o.FindIndex(x => x.Key == q.Key);
                    if (i < 0) o.Add(q); else if (q.Value > o[i].Value) o[i] = q;
                }
            return o;
        }
    }

    // ------------------------------------------------------------------ planners (PURE)

    public struct Move { public int From, To; public string Key; public double Amount; public override string ToString() { return Key + " " + Amount + " " + From + "->" + To; } }
    public struct Order { public int Assembler; public string Key; public double Amount; }

    public class Box   // one inventory as the planner sees it
    {
        public int Id; public string Name = ""; public double Free, Cap;       // free and total volume, m3
        public readonly List<Cat> Tags = new List<Cat>();
        public bool Locked, Source = true;                                     // Source: items may be taken out
        public readonly Dictionary<string, double> Items = new Dictionary<string, double>();
    }

    public static class Plan
    {
        /// Sorting: every item in a source box that is not tagged for its category goes to a box tagged for it,
        /// the one with most free volume first. vol(key) = m3 per unit; whole(key) = whole units only.
        public static List<Move> Sort(List<Box> boxes, Func<string, double> vol, Func<string, bool> whole, int budget)
        {
            var moves = new List<Move>();
            foreach (var src in boxes)
            {
                if (src.Locked || !src.Source) continue;
                foreach (var kv in src.Items)
                {
                    if (moves.Count >= budget) return moves;
                    var cat = Items.CatOf(kv.Key);
                    var targets = Items.Targets(cat);
                    bool home = false; foreach (var t in targets) if (src.Tags.Contains(t)) home = true;
                    if (home) continue;
                    double left = kv.Value, v = Math.Max(vol(kv.Key), 1e-9);
                    foreach (var t in targets)
                    {
                        if (left <= 0) break;
                        var dests = boxes.FindAll(b => !b.Locked && b != src && b.Tags.Contains(t) && b.Free > v * 0.999);
                        dests.Sort((a, b) => b.Free.CompareTo(a.Free));
                        foreach (var d in dests)
                        {
                            if (left <= 0 || moves.Count >= budget) break;
                            double fit = d.Free / v; if (whole(kv.Key)) fit = Math.Floor(fit);
                            double amt = Math.Min(left, fit); if (amt <= 0) continue;
                            moves.Add(new Move { From = src.Id, To = d.Id, Key = kv.Key, Amount = amt });
                            d.Free -= amt * v; left -= amt;
                        }
                    }
                }
            }
            return moves;
        }

        /// Quotas: shortfall = quota - stock - already queued; split over the assemblers that can make it.
        /// canMake(assembler, key). At most batch per item per call.
        public static List<Order> Queue(List<KeyValuePair<string, double>> quota, Dictionary<string, double> stock, Dictionary<string, double> queued,
            int assemblers, Func<int, string, bool> canMake, double batch)
        {
            var o = new List<Order>();
            foreach (var q in quota)
            {
                double have, inQ; stock.TryGetValue(q.Key, out have); queued.TryGetValue(q.Key, out inQ);
                double need = Math.Min(Math.Floor(q.Value - have - inQ), batch);
                if (need < 1) continue;
                var able = new List<int>(); for (int a = 0; a < assemblers; a++) if (canMake(a, q.Key)) able.Add(a);
                if (able.Count == 0) continue;
                double each = Math.Floor(need / able.Count), rest = need - each * able.Count;
                for (int i = 0; i < able.Count; i++)
                {
                    double amt = each + (i < rest ? 1 : 0);
                    if (amt >= 1) o.Add(new Order { Assembler = able[i], Key = q.Key, Amount = amt });
                }
            }
            return o;
        }

        /// Quotas with materials (0.3.0): as Queue, but an order only takes the ingots that are in stock. perUnit(key) =
        /// the ingots one item uses (blueprint prerequisites / results, divided by the assembler efficiency).
        /// The ingots for orders already in the queues are kept back first. needs: "Motor: needs 140 Iron Ingot".
        public static List<Order> QueueWithMaterials(List<KeyValuePair<string, double>> quota, Dictionary<string, double> stock, Dictionary<string, double> queued,
            int assemblers, Func<int, string, bool> canMake, double batch, Func<string, List<KeyValuePair<string, double>>> perUnit, List<string> needs)
        {
            var avail = new Dictionary<string, double>(stock);
            foreach (var kv in queued)
            {
                var pu = perUnit(kv.Key); if (pu == null) continue;
                foreach (var p in pu) { double a; avail.TryGetValue(p.Key, out a); avail[p.Key] = a - p.Value * kv.Value; }
            }
            var o = new List<Order>();
            foreach (var q in quota)
            {
                double have, inQ; stock.TryGetValue(q.Key, out have); queued.TryGetValue(q.Key, out inQ);
                double need = Math.Min(Math.Floor(q.Value - have - inQ), batch);
                if (need < 1) continue;
                var pu = perUnit(q.Key);
                double can = need; string shortKey = null; double shortAmt = 0;
                if (pu != null)
                    foreach (var p in pu)
                    {
                        if (p.Value <= 0) continue;
                        double a; avail.TryGetValue(p.Key, out a);
                        double fit = Math.Floor(Math.Max(0, a) / p.Value + 1e-9);
                        if (fit < can) can = fit;
                        double miss = need * p.Value - Math.Max(0, a);
                        if (miss > shortAmt) { shortAmt = miss; shortKey = p.Key; }
                    }
                if (shortKey != null && needs != null) needs.Add(Items.QuotaName(q.Key) + ": needs " + Math.Ceiling(shortAmt) + " " + Items.Display(shortKey));
                if (can < 1) continue;
                var one = new List<KeyValuePair<string, double>> { new KeyValuePair<string, double>(q.Key, can) };
                var part = Queue(one, stock, queued, assemblers, canMake, batch);
                if (part.Count == 0) continue;
                o.AddRange(part);
                if (pu != null) foreach (var p in pu) { double a; avail.TryGetValue(p.Key, out a); avail[p.Key] = a - p.Value * can; }
            }
            return o;
        }

        /// Unload a docked ship: items for which take(key) is true go from the ship's boxes to base boxes tagged for
        /// their category (best first), else to untagged base cargo with room. Locked boxes are skipped.
        public static List<Move> Unload(List<Box> ship, List<Box> bases, Func<string, bool> take, Func<string, double> vol, Func<string, bool> whole, int budget)
        {
            var moves = new List<Move>();
            foreach (var src in ship)
            {
                if (src.Locked) continue;
                foreach (var kv in src.Items)
                {
                    if (!take(kv.Key) || kv.Value <= 0) continue;
                    double left = kv.Value, v = Math.Max(vol(kv.Key), 1e-9);
                    var order = new List<Box>();
                    foreach (var t in Items.Targets(Items.CatOf(kv.Key))) foreach (var b in bases) if (!b.Locked && b.Tags.Contains(t) && !order.Contains(b)) order.Add(b);
                    foreach (var b in bases) if (!b.Locked && b.Tags.Count == 0 && !order.Contains(b)) order.Add(b);
                    foreach (var d in order)
                    {
                        if (left <= 1e-9 || moves.Count >= budget) break;
                        double fit = d.Free / v; if (whole(kv.Key)) fit = Math.Floor(fit);
                        double amt = Math.Min(left, fit); if (amt <= 0) continue;
                        moves.Add(new Move { From = src.Id, To = d.Id, Key = kv.Key, Amount = amt }); d.Free -= amt * v; left -= amt;
                    }
                    if (moves.Count >= budget) return moves;
                }
            }
            return moves;
        }

        /// Restock a docked ship to its load list: shortfall = wanted - what the ship has; taken from base cargo
        /// (not locked) into the ship boxes with most room. short = what the base could not give.
        public static List<Move> Restock(List<KeyValuePair<string, double>> load, Dictionary<string, double> shipHave, List<Box> baseCargo, List<Box> shipBoxes,
            Func<string, double> vol, Func<string, bool> whole, int budget, Dictionary<string, double> shortOut)
        {
            var moves = new List<Move>();
            foreach (var q in load)
            {
                double have; shipHave.TryGetValue(q.Key, out have);
                double need = q.Value - have; if (whole(q.Key)) need = Math.Floor(need);
                if (need <= 1e-9) continue;
                double v = Math.Max(vol(q.Key), 1e-9);
                foreach (var src in baseCargo)
                {
                    if (need <= 1e-9 || moves.Count >= budget) break;
                    double a; if (src.Locked || !src.Items.TryGetValue(q.Key, out a) || a <= 0) continue;
                    var dests = shipBoxes.FindAll(b => !b.Locked && b.Free >= v * 0.999); dests.Sort((x, y) => y.Free.CompareTo(x.Free));
                    foreach (var d in dests)
                    {
                        if (need <= 1e-9 || a <= 1e-9 || moves.Count >= budget) break;
                        double fit = d.Free / v; if (whole(q.Key)) fit = Math.Floor(fit);
                        double amt = Math.Min(Math.Min(need, a), fit); if (amt <= 0) continue;
                        moves.Add(new Move { From = src.Id, To = d.Id, Key = q.Key, Amount = amt });
                        d.Free -= amt * v; a -= amt; need -= amt; src.Items[q.Key] = a;
                    }
                }
                if (need > 1e-6 && shortOut != null) shortOut[q.Key] = need;
            }
            return moves;
        }

        /// Quotas plus build lists: target = max(quota, build need). The build need is what the projector still needs
        /// plus nothing more, so stock already held counts toward it. PURE.
        public static List<KeyValuePair<string, double>> Merge(List<KeyValuePair<string, double>> quota, Dictionary<string, double> build)
        {
            var o = new List<KeyValuePair<string, double>>(); var seen = new HashSet<string>();
            foreach (var q in quota) { double b; build.TryGetValue(q.Key, out b); o.Add(new KeyValuePair<string, double>(q.Key, Math.Max(q.Value, b))); seen.Add(q.Key); }
            foreach (var kv in build) if (!seen.Contains(kv.Key) && kv.Value > 0) o.Add(new KeyValuePair<string, double>(kv.Key, kv.Value));
            return o;
        }

        /// Surplus above [Max]: whole units. PURE.
        public static Dictionary<string, double> Surplus(List<KeyValuePair<string, double>> max, Dictionary<string, double> stock, Dictionary<string, double> beingDisassembled)
        {
            var o = new Dictionary<string, double>();
            foreach (var m in max)
            {
                double h, d; stock.TryGetValue(m.Key, out h); beingDisassembled.TryGetValue(m.Key, out d);
                double x = Math.Floor(h - d - m.Value); if (x >= 1) o[m.Key] = x;
            }
            return o;
        }

        /// Boxes with the same tags are kept equally full (by volume). Fill fraction above the group's average + slack
        /// gives to boxes below average - slack. Locked boxes and untagged boxes are left out. PURE.
        public static List<Move> Balance(List<Box> boxes, Func<string, double> vol, Func<string, bool> whole, int budget, double slack)
        {
            var moves = new List<Move>(); var groups = new Dictionary<string, List<Box>>();
            foreach (var b in boxes)
            {
                if (b.Locked || b.Tags.Count == 0 || b.Cap <= 0) continue;
                var t = new List<Cat>(b.Tags); t.Sort(); string k = string.Join(",", t);
                List<Box> g; if (!groups.TryGetValue(k, out g)) groups[k] = g = new List<Box>(); g.Add(b);
            }
            foreach (var g in groups.Values)
            {
                if (g.Count < 2) continue;
                double used = 0, cap = 0; foreach (var b in g) { used += b.Cap - b.Free; cap += b.Cap; }
                double avg = used / cap;
                var rec = g.FindAll(b => (b.Cap - b.Free) / b.Cap < avg - slack);
                foreach (var d in g)
                {
                    double fill = (d.Cap - d.Free) / d.Cap; if (fill <= avg + slack) continue;
                    double excess = (d.Cap - d.Free) - avg * d.Cap;
                    var keys = new List<string>(d.Items.Keys); keys.Sort((x, y) => (d.Items[y] * vol(y)).CompareTo(d.Items[x] * vol(x)));
                    foreach (var key in keys)
                    {
                        double v = Math.Max(vol(key), 1e-9), have = d.Items[key];
                        foreach (var r in rec)
                        {
                            if (excess <= v * 0.5 || have <= 1e-9 || moves.Count >= budget) break;
                            double room = avg * r.Cap - (r.Cap - r.Free); if (room <= v * 0.5) continue;
                            double amt = Math.Min(have, Math.Min(excess, room) / v); if (whole(key)) amt = Math.Floor(amt);
                            if (amt <= 0) continue;
                            moves.Add(new Move { From = d.Id, To = r.Id, Key = key, Amount = amt });
                            r.Free -= amt * v; d.Free += amt * v; excess -= amt * v; have -= amt; d.Items[key] = have;
                        }
                        if (excess <= v * 0.5 || moves.Count >= budget) break;
                    }
                }
            }
            return moves;
        }

        /// Power guard with a gap between off and on: true = production should be paused. PURE.
        public static bool PowerPause(bool pausedNow, double chargePct, double low, double resume)
        {
            if (pausedNow) return chargePct < Math.Max(resume, low);
            return chargePct < low;
        }

        /// Ice saver with a gap: true = generators should be off. fills = tank fill % per gas that has tanks. PURE.
        public static bool IceOff(bool offNow, List<double> fills, double low, double high)
        {
            if (fills.Count == 0) return false;
            if (offNow) { foreach (var f in fills) if (f < Math.Min(low, high)) return false; return true; }
            foreach (var f in fills) if (f < high) return false;
            return true;
        }

        /// Quotas in the order they are worked: urgent ones first, the rest as written. PURE.
        public static List<KeyValuePair<string, double>> UrgentFirst(List<KeyValuePair<string, double>> q, HashSet<string> urgent)
        {
            var o = new List<KeyValuePair<string, double>>(); foreach (var x in q) if (urgent.Contains(x.Key)) o.Add(x); foreach (var x in q) if (!urgent.Contains(x.Key)) o.Add(x); return o;
        }

        /// [Max] never goes below the stock-level target (quota or build need), so nothing is made and taken apart in a loop. PURE.
        public static List<KeyValuePair<string, double>> SafeMax(List<KeyValuePair<string, double>> max, List<KeyValuePair<string, double>> keep)
        {
            var o = new List<KeyValuePair<string, double>>();
            foreach (var m in max)
            {
                double k = 0; foreach (var q in keep) if (q.Key == m.Key) k = Math.Max(k, q.Value);
                o.Add(new KeyValuePair<string, double>(m.Key, Math.Max(m.Value, k)));
            }
            return o;
        }

        /// The keys of an inventory's items that are bottles below full. PURE.
        public static bool NeedsRefill(double level) { return level < 0.99; }

        /// Ore order for the refineries: the priority list first (ores in stock only), then the rest by the
        /// ingot you have least of. ingotOf(ore) = the ingot key that ore makes, or null.
        public static List<string> OreOrder(List<string> priority, Dictionary<string, double> oreStock, Dictionary<string, double> ingotStock, Func<string, string> ingotOf)
        {
            var l = new List<string>();
            foreach (var p in priority) { string k = "Ore/" + p; double a; if (oreStock.TryGetValue(k, out a) && a > 0 && !l.Contains(k)) l.Add(k); }
            var rest = new List<string>();
            foreach (var kv in oreStock) if (kv.Value > 0 && !l.Contains(kv.Key) && ingotOf(kv.Key) != null) rest.Add(kv.Key);
            rest.Sort((a, b) =>
            {
                double ia, ib; ingotStock.TryGetValue(ingotOf(a), out ia); ingotStock.TryGetValue(ingotOf(b), out ib);
                int c = ia.CompareTo(ib); return c != 0 ? c : string.CompareOrdinal(a, b);
            });
            l.AddRange(rest);
            return l;
        }

        /// Refineries: fill each refinery's input with the first ore in order it can refine, up to fill (m3 free
        /// to use = Free). Ore in cargo is shared equally between the refineries that want the same ore.
        public static List<Move> Refine(List<string> order, List<Box> refineries, List<Box> cargo, Func<int, string, bool> canRefine,
            Func<string, double> vol, int budget)
        {
            var moves = new List<Move>();
            var want = new Dictionary<string, List<Box>>();
            foreach (var r in refineries)
            {
                if (r.Free <= 0) continue;
                foreach (var ore in order) if (canRefine(r.Id, ore)) { List<Box> l; if (!want.TryGetValue(ore, out l)) want[ore] = l = new List<Box>(); l.Add(r); break; }
            }
            foreach (var ore in order)
            {
                List<Box> rs; if (!want.TryGetValue(ore, out rs)) continue;
                double v = Math.Max(vol(ore), 1e-9), total = 0;
                foreach (var c in cargo) { double a; if (!c.Locked && c.Items.TryGetValue(ore, out a)) total += a; }
                if (total <= 0) continue;
                double share = total / rs.Count;
                foreach (var r in rs)
                {
                    double need = Math.Min(share, r.Free / v);
                    foreach (var c in cargo)
                    {
                        if (need <= 1e-6 || moves.Count >= budget) break;
                        double a; if (c.Locked || !c.Items.TryGetValue(ore, out a) || a <= 0) continue;
                        double amt = Math.Min(a, need);
                        moves.Add(new Move { From = c.Id, To = r.Id, Key = ore, Amount = amt });
                        c.Items[ore] = a - amt; need -= amt; r.Free -= amt * v;
                    }
                }
            }
            return moves;
        }

        /// Reactors: bring each up to its target (kg of fuel). Not enough fuel: share it so all get the same
        /// fraction of their target. fuel = the fuel key. target[i] = kg wanted, have[i] = kg now.
        public static List<Move> Fuel(string fuel, List<Box> reactors, double[] target, List<Box> cargo, int budget)
        {
            var moves = new List<Move>();
            double avail = 0; foreach (var c in cargo) { double a; if (!c.Locked && c.Items.TryGetValue(fuel, out a)) avail += a; }
            double needAll = 0; var need = new double[reactors.Count];
            for (int i = 0; i < reactors.Count; i++) { double h; reactors[i].Items.TryGetValue(fuel, out h); need[i] = Math.Max(0, target[i] - h); needAll += need[i]; }
            if (needAll <= 0 || avail <= 0) return moves;
            double f = Math.Min(1, avail / needAll);
            for (int i = 0; i < reactors.Count; i++)
            {
                double give = need[i] * f;
                foreach (var c in cargo)
                {
                    if (give <= 1e-6 || moves.Count >= budget) break;
                    double a; if (c.Locked || !c.Items.TryGetValue(fuel, out a) || a <= 0) continue;
                    double amt = Math.Min(a, give);
                    moves.Add(new Move { From = c.Id, To = reactors[i].Id, Key = fuel, Amount = amt });
                    c.Items[fuel] = a - amt; give -= amt;
                }
            }
            return moves;
        }
    }
}
