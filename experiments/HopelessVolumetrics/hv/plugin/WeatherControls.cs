// THE SCREEN'S OWN TERMINAL CONTROLS.
//
// HopelessSystemMap's technique (MapControls.cs), which is ProcSys v2's: the
// controls are offered through CustomControlGetter rather than added to every
// block of a type, so ONLY a block with a surface running this script gets
// them and nobody else's terminal panel changes. Every control reads and
// writes the block's Custom Data through ScreenOptions, so the panel is a
// convenience over Custom Data and never a second store of the same setting -
// a player can set a screen from either and the other agrees.
//
// A failure here is contained and logged once. A control panel that throws
// does not build at all, and taking a player's whole terminal down to offer a
// weather page would be a bad trade.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage.Game.GUI.TextPanel;
using VRage.ModAPI;
using VRage.Utils;

namespace HopelessVolumetrics.Plugin
{
    internal static class WeatherControls
    {
        const string Prefix = "HopelessWeather_";
        static readonly List<IMyTerminalControl> s_controls =
            new List<IMyTerminalControl>();
        static bool s_created, s_hooked, s_moaned;

        internal static bool Hooked { get { return s_hooked; } }
        internal static int Count { get { return s_controls.Count; } }

        /// <summary>From the game thread, once a session exists. Creates the
        /// controls once per process and hooks the getter once.</summary>
        internal static void Ensure()
        {
            if (s_hooked || MyAPIGateway.TerminalControls == null) return;
            try
            {
                if (!s_created) { Create(); s_created = true; }
                MyAPIGateway.TerminalControls.CustomControlGetter += OnGetter;
                s_hooked = true;
                Log.Line("weather screen: " + s_controls.Count
                         + " terminal controls offered to blocks running it");
            }
            catch (Exception e) { Moan("creating the controls", e); s_hooked = true; }
        }

        internal static void Unhook()
        {
            if (!s_hooked) return;
            try
            {
                if (MyAPIGateway.TerminalControls != null)
                    MyAPIGateway.TerminalControls.CustomControlGetter -= OnGetter;
            }
            catch (Exception) { }
            s_hooked = false;
        }

        static void OnGetter(IMyTerminalBlock block,
                             List<IMyTerminalControl> controls)
        {
            try
            {
                if (block != null && controls != null && IsWeatherBlock(block))
                    controls.AddRange(s_controls);
            }
            catch (Exception e) { Moan("offering the controls", e); }
        }

        /// <summary>Has this block got a surface actually running the weather
        /// screen? Asked of the surface's own Script property, so a cockpit
        /// with the app on one of its six screens gets the controls and a
        /// cockpit without it does not.</summary>
        static bool IsWeatherBlock(IMyTerminalBlock block)
        {
            try
            {
                var provider = block as Sandbox.ModAPI.Ingame.IMyTextSurfaceProvider;
                if (provider == null) return false;
                for (int i = 0; i < provider.SurfaceCount; i++)
                {
                    var s = provider.GetSurface(i);
                    if (s != null && s.ContentType == ContentType.SCRIPT
                        && s.Script == WeatherScreen.Id) return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        static ScreenOptions Read(IMyTerminalBlock b)
        {
            return ScreenOptions.Parse(b != null ? b.CustomData : null);
        }

        static void Write(IMyTerminalBlock b, string key, string value)
        {
            if (b != null) b.CustomData = ScreenOptions.Set(b.CustomData, key, value);
        }

        static void Create()
        {
            var tc = MyAPIGateway.TerminalControls;

            var sep = tc.CreateControl<IMyTerminalControlSeparator,
                                       IMyTerminalBlock>(Prefix + "sep");
            sep.Visible = IsWeatherBlock;
            s_controls.Add(sep);

            var label = tc.CreateControl<IMyTerminalControlLabel,
                                         IMyTerminalBlock>(Prefix + "label");
            label.Label = MyStringId.GetOrCompute(WeatherScreen.DisplayName);
            label.Visible = IsWeatherBlock;
            s_controls.Add(label);

            // PAGE. Auto picks by the surface's size: the full page on
            // anything 256 pixels square or larger, the hour chart on a
            // letterbox, the clock on something tiny.
            var page = tc.CreateControl<IMyTerminalControlCombobox,
                                        IMyTerminalBlock>(Prefix + "page");
            page.Title = MyStringId.GetOrCompute("Page");
            page.Tooltip = MyStringId.GetOrCompute(
                "Auto fits the page to this screen's size. Full is the clock,"
                + " now, the next twelve hours and the five-day outlook"
                + " together.");
            page.Visible = IsWeatherBlock;
            page.ComboBoxContent = list =>
            {
                Add(list, 0, "Auto");
                Add(list, 1, "Full");
                Add(list, 2, "Now");
                Add(list, 3, "Next 12 hours");
                Add(list, 4, "5-day outlook");
                Add(list, 5, "Clock");
            };
            page.Getter = b => (long)Read(b).Page;
            page.Setter = (b, k) =>
            {
                string v = k == 1 ? "Full" : k == 2 ? "Now" : k == 3 ? "Hours"
                         : k == 4 ? "Days" : k == 5 ? "Clock" : "Auto";
                Write(b, "Page", v);
            };
            s_controls.Add(page);

            var units = tc.CreateControl<IMyTerminalControlOnOffSwitch,
                                         IMyTerminalBlock>(Prefix + "units");
            units.Title = MyStringId.GetOrCompute("Units");
            units.OnText = MyStringId.GetOrCompute("F");
            units.OffText = MyStringId.GetOrCompute("C");
            units.Visible = IsWeatherBlock;
            units.Getter = b => Read(b).Fahrenheit;
            units.Setter = (b, v) => Write(b, "Units", v ? "F" : "C");
            s_controls.Add(units);

            var clock = tc.CreateControl<IMyTerminalControlOnOffSwitch,
                                         IMyTerminalBlock>(Prefix + "clock");
            clock.Title = MyStringId.GetOrCompute("Clock");
            clock.OnText = MyStringId.GetOrCompute("12 h");
            clock.OffText = MyStringId.GetOrCompute("24 h");
            clock.Visible = IsWeatherBlock;
            clock.Getter = b => Read(b).TwelveHour;
            clock.Setter = (b, v) => Write(b, "Clock", v ? "12" : "24");
            s_controls.Add(clock);

            var colour = tc.CreateControl<IMyTerminalControlOnOffSwitch,
                                          IMyTerminalBlock>(Prefix + "colour");
            colour.Title = MyStringId.GetOrCompute("Colour");
            colour.OnText = MyStringId.GetOrCompute("Ink");
            colour.OffText = MyStringId.GetOrCompute("Weather");
            colour.Tooltip = MyStringId.GetOrCompute(
                "Weather draws rain blue and the sun gold. Ink draws the whole"
                + " page in this screen's own foreground colour.");
            colour.Visible = IsWeatherBlock;
            colour.Getter = b => Read(b).Mono;
            colour.Setter = (b, v) => Write(b, "Colour", v ? "Mono" : "Auto");
            s_controls.Add(colour);

            var rose = tc.CreateControl<IMyTerminalControlCheckbox,
                                        IMyTerminalBlock>(Prefix + "rose");
            rose.Title = MyStringId.GetOrCompute("Compass");
            rose.Tooltip = MyStringId.GetOrCompute(
                "The wind rose on the current-conditions panel. Turn it off on"
                + " a narrow screen to give the numbers more room.");
            rose.Visible = IsWeatherBlock;
            rose.Getter = b => Read(b).Rose;
            rose.Setter = (b, v) => Write(b, "Rose", v ? "On" : "Off");
            s_controls.Add(rose);

            // A button rather than a hidden rule: a player who has never seen
            // the Custom Data section can put a commented copy of it there and
            // edit from a known starting point.
            var write = tc.CreateControl<IMyTerminalControlButton,
                                         IMyTerminalBlock>(Prefix + "template");
            write.Title = MyStringId.GetOrCompute("Write settings to Custom Data");
            write.Tooltip = MyStringId.GetOrCompute(
                "Puts this screen's current settings into Custom Data, where"
                + " they can be copied to another screen.");
            write.Visible = IsWeatherBlock;
            write.Action = b =>
            {
                try
                {
                    var o = Read(b);
                    string t = b.CustomData;
                    t = ScreenOptions.Set(t, "Page", o.PageText());
                    t = ScreenOptions.Set(t, "Units", o.Fahrenheit ? "F" : "C");
                    t = ScreenOptions.Set(t, "Clock", o.TwelveHour ? "12" : "24");
                    t = ScreenOptions.Set(t, "Colour", o.Mono ? "Mono" : "Auto");
                    t = ScreenOptions.Set(t, "Rose", o.Rose ? "On" : "Off");
                    b.CustomData = t;
                }
                catch (Exception e) { Moan("writing the template", e); }
            };
            s_controls.Add(write);
        }

        static void Add(List<MyTerminalControlComboBoxItem> list, long key,
                        string text)
        {
            list.Add(new MyTerminalControlComboBoxItem
            {
                Key = key,
                Value = MyStringId.GetOrCompute(text)
            });
        }

        static void Moan(string what, Exception e)
        {
            if (s_moaned) return;
            s_moaned = true;
            Log.Line("weather screen terminal controls: " + what
                     + " failed once and was contained; Custom Data still sets"
                     + " every option. " + e.Message);
        }
    }
}
