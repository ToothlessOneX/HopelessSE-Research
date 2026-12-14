// THE DIAL'S TERMINAL: a list of every gate (nearest first), a box to type an address, Dial and Close.
// Created once per session, shown only on HopelessGate Dial blocks. Every address is available from the
// start (owner, 2026-10-22), so the list holds all of them: built gates first, then planet gates.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;
using HopelessGalaxies.Core;

namespace HopelessGalaxies
{
    public static class GateControls
    {
        static bool s_done;
        static readonly Dictionary<long, string> s_typed = new Dictionary<long, string>();
        static readonly Dictionary<long, string> s_picked = new Dictionary<long, string>();

        public static void Forget() { s_done = false; s_typed.Clear(); s_picked.Clear(); }

        static bool Mine(IMyTerminalBlock b) { return b != null && b.BlockDefinition.SubtypeId == GateDial.Subtype; }
        static GateDial DialOf(IMyTerminalBlock b) { GateDial d; return b != null && GateDial.All.TryGetValue(b.EntityId, out d) ? d : null; }

        public static void Ensure()
        {
            if (s_done) return;
            s_done = true;
            var tc = MyAPIGateway.TerminalControls;

            var sep = tc.CreateControl<IMyTerminalControlSeparator, IMyTextPanel>("HopelessGate_Sep");
            sep.Visible = Mine; tc.AddControl<IMyTextPanel>(sep);

            var title = tc.CreateControl<IMyTerminalControlLabel, IMyTextPanel>("HopelessGate_Title");
            title.Label = MyStringId.GetOrCompute("HopelessGate: pick a gate or type an address");
            title.Visible = Mine; tc.AddControl<IMyTextPanel>(title);

            var list = tc.CreateControl<IMyTerminalControlListbox, IMyTextPanel>("HopelessGate_List");
            list.Title = MyStringId.GetOrCompute("Gates, nearest first");
            list.VisibleRowsCount = 10; list.Multiselect = false; list.Visible = Mine;
            list.ListContent = Fill;
            list.ItemSelected = (b, sel) => { if (sel.Count > 0) s_picked[b.EntityId] = sel[0].UserData as string; };
            tc.AddControl<IMyTextPanel>(list);

            var box = tc.CreateControl<IMyTerminalControlTextbox, IMyTextPanel>("HopelessGate_Address");
            box.Title = MyStringId.GetOrCompute("Address (6 or 7 glyph numbers)");
            box.Tooltip = MyStringId.GetOrCompute("For example 07-22-13-31-04-18. Leave it empty to dial the gate picked in the list.");
            box.Visible = Mine;
            box.Getter = b => { string t; return new StringBuilder(s_typed.TryGetValue(b.EntityId, out t) ? t : ""); };
            box.Setter = (b, sb) => s_typed[b.EntityId] = sb.ToString();
            tc.AddControl<IMyTextPanel>(box);

            var dial = tc.CreateControl<IMyTerminalControlButton, IMyTextPanel>("HopelessGate_Dial");
            dial.Title = MyStringId.GetOrCompute("Dial");
            dial.Visible = Mine;
            dial.Action = b =>
            {
                var d = DialOf(b); if (d == null) return;
                string t; s_typed.TryGetValue(b.EntityId, out t);
                if (string.IsNullOrWhiteSpace(t)) s_picked.TryGetValue(b.EntityId, out t);
                Say(b, string.IsNullOrWhiteSpace(t) ? "Pick a gate in the list or type an address." : d.RequestDial(t));
            };
            tc.AddControl<IMyTextPanel>(dial);

            var close = tc.CreateControl<IMyTerminalControlButton, IMyTextPanel>("HopelessGate_Close");
            close.Title = MyStringId.GetOrCompute("Close gate");
            close.Visible = Mine;
            close.Action = b => { var d = DialOf(b); if (d != null) Say(b, d.RequestClose()); };
            tc.AddControl<IMyTextPanel>(close);
        }

        static void Say(IMyTerminalBlock b, string text)
        {
            MyAPIGateway.Utilities.ShowNotification(text, 4000);
            b.RefreshCustomInfo();
        }

        static void Fill(IMyTerminalBlock b, List<MyTerminalControlListBoxItem> items, List<MyTerminalControlListBoxItem> selected)
        {
            var me = DialOf(b);
            if (Gates.Net == null || Gates.Sites == null)
            {
                items.Add(new MyTerminalControlListBoxItem(MyStringId.GetOrCompute(Galaxy.Config == null ? "(addresses are server-only for now)" : "(the galaxy is still being built)"), MyStringId.NullOrEmpty, null));
                return;
            }
            var at = b.GetPosition();
            string picked; s_picked.TryGetValue(b.EntityId, out picked);
            var rows = new List<KeyValuePair<double, MyTerminalControlListBoxItem>>();
            foreach (var d in GateDial.All.Values)
            {
                if (d == me || d.Address == null) continue;
                string addr = d.Address.ToString();
                string text = addr + "  " + (d.PlanetGate ? "gate on a planet: " : "") + d.Panel.CubeGrid.CustomName + " (" + Gates.SystemName(d.System) + ")" + (d.Ring == null ? " - no ring" : "");
                rows.Add(new KeyValuePair<double, MyTerminalControlListBoxItem>(Vector3D.Distance(at, d.Panel.GetPosition()),
                    new MyTerminalControlListBoxItem(MyStringId.GetOrCompute(text), MyStringId.GetOrCompute((Vector3D.Distance(at, d.Panel.GetPosition()) / 1000.0).ToString("N0") + " km"), addr)));
            }
            rows.Sort((p, q) => p.Key.CompareTo(q.Key));
            var planet = new List<KeyValuePair<double, MyTerminalControlListBoxItem>>();
            foreach (var g in Gates.Sites)
            {
                if (Gates.DialFor(g) != null) continue;                 // standing: listed with the built gates above
                double km = Gates.KmToPlanet(g.Body, at);
                string addr = g.Address.ToString();
                string bad = PlanetGates.Failed(g.Key);
                string text = addr + (g.Main ? " *" : "  ") + " " + Gates.BodyName(g.Body) + " (" + Gates.SystemName(g.System) + ")" + (bad != null ? " - cannot stand" : " - raised when dialled");
                planet.Add(new KeyValuePair<double, MyTerminalControlListBoxItem>(km, new MyTerminalControlListBoxItem(MyStringId.GetOrCompute(text), MyStringId.GetOrCompute(km.ToString("N0") + " km"), addr)));
            }
            planet.Sort((p, q) => p.Key.CompareTo(q.Key));
            int keep = Math.Min(planet.Count, 40);
            for (int i = 0; i < keep; i++) rows.Add(planet[i]);
            foreach (var r in rows)
            {
                items.Add(r.Value);
                if (picked != null && (r.Value.UserData as string) == picked) selected.Add(r.Value);
            }
        }
    }
}
