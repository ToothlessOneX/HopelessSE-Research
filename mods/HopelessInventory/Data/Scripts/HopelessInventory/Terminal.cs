// Hopeless Inventory -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// TERMINAL CONTROLS on the Inventory Manager (K menu): an on/off box or a slider for every setting in Setting.All,
// and a quota list with - / + / urgent / add. Every control writes the manager's Custom Data (CfgEdit / QuotaEdit,
// PURE), so Custom Data stays the one place the settings live and it syncs to the server by itself.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;

namespace HopelessInventory
{
    public static class Terminal
    {
        static bool s_done;
        public static int Writes;
        static IMyTerminalControlListbox s_list;

        static InventoryManager M(IMyTerminalBlock b) { return b == null || b.GameLogic == null ? null : b.GameLogic.GetAs<InventoryManager>(); }
        static bool Ours(IMyTerminalBlock b) { return M(b) != null; }

        public static void Create()
        {
            if (s_done) return; s_done = true;
            try
            {
                var tc = MyAPIGateway.TerminalControls;
                var sep = tc.CreateControl<IMyTerminalControlSeparator, IMyUpgradeModule>("HInv_Sep"); sep.Visible = Ours; tc.AddControl<IMyUpgradeModule>(sep);
                var lab = tc.CreateControl<IMyTerminalControlLabel, IMyUpgradeModule>("HInv_Label"); lab.Label = MyStringId.GetOrCompute("Hopeless Inventory"); lab.Visible = Ours; tc.AddControl<IMyUpgradeModule>(lab);

                // quotas
                s_list = tc.CreateControl<IMyTerminalControlListbox, IMyUpgradeModule>("HInv_Quotas");
                s_list.Title = MyStringId.GetOrCompute("Quotas (have / keep, ! = urgent)"); s_list.Visible = Ours; s_list.VisibleRowsCount = 8; s_list.Multiselect = false;
                s_list.ListContent = (b, items, sel) =>
                {
                    var m = M(b); if (m == null) return;
                    foreach (var r in m.V.Quotas)
                    {
                        string t = r.Name + "   " + Layout.Count(r.Have) + " / " + Layout.Count(r.Target) + (m.Cfg.Urgent.Contains(r.Key) ? "  !" : "") + (r.Queued > 0 ? "   (" + Layout.Count(r.Queued) + " queued)" : "");
                        var it = new MyTerminalControlListBoxItem(MyStringId.GetOrCompute(t), MyStringId.GetOrCompute(Items.Display(r.Key)), r.Key);
                        items.Add(it); if (r.Key == m.QuotaPick) sel.Add(it);
                    }
                };
                s_list.ItemSelected = (b, sel) => { var m = M(b); if (m != null && sel.Count > 0) m.QuotaPick = sel[0].UserData as string; };
                tc.AddControl<IMyUpgradeModule>(s_list);
                Button(tc, "HInv_QMinus", "Quota -", "Lower the picked quota one step", b => EditQuota(b, -1));
                Button(tc, "HInv_QPlus", "Quota +", "Raise the picked quota one step", b => EditQuota(b, 1));
                Button(tc, "HInv_QUrgent", "Urgent on / off", "Urgent quotas go first and to the front of the queue", b => EditQuota(b, 0));
                var tb = tc.CreateControl<IMyTerminalControlTextbox, IMyUpgradeModule>("HInv_QNew");
                tb.Title = MyStringId.GetOrCompute("Add quota (item name)"); tb.Visible = Ours;
                tb.Getter = b => { var m = M(b); return new StringBuilder(m != null ? m.NewQuota ?? "" : ""); };
                tb.Setter = (b, v) => { var m = M(b); if (m != null) m.NewQuota = v.ToString(); };
                tc.AddControl<IMyUpgradeModule>(tb);
                Button(tc, "HInv_QAdd", "Add quota", "Adds the item above to [Quotas]", AddQuota);

                // every setting
                foreach (var st in Setting.All)
                {
                    var s = st;
                    if (s.IsBool)
                    {
                        var cb = tc.CreateControl<IMyTerminalControlCheckbox, IMyUpgradeModule>("HInv_" + s.Key);
                        cb.Title = MyStringId.GetOrCompute(s.Label); cb.Tooltip = MyStringId.GetOrCompute(s.Tip); cb.Visible = Ours;
                        cb.Getter = b => { var m = M(b); return m != null && s.Get(m.Cfg) > 0.5; };
                        cb.Setter = (b, v) => Write(b, s, v ? 1 : 0);
                        tc.AddControl<IMyUpgradeModule>(cb);
                    }
                    else
                    {
                        var sl = tc.CreateControl<IMyTerminalControlSlider, IMyUpgradeModule>("HInv_" + s.Key);
                        sl.Title = MyStringId.GetOrCompute(s.Label); sl.Tooltip = MyStringId.GetOrCompute(s.Tip); sl.Visible = Ours;
                        sl.SetLimits((float)s.Min, (float)s.Max);
                        sl.Getter = b => { var m = M(b); return m == null ? (float)s.Min : (float)s.Get(m.Cfg); };
                        sl.Setter = (b, v) => Write(b, s, Math.Round(v / s.Step) * s.Step);
                        sl.Writer = (b, sb) => { var m = M(b); if (m != null) sb.Append(Setting.Format(s, s.Get(m.Cfg))); };
                        tc.AddControl<IMyUpgradeModule>(sl);
                    }
                }
                Credit.Log("terminal: " + (Setting.All.Length + 8) + " controls made");
            }
            catch (Exception e) { Credit.Log("terminal controls failed: " + e); }
        }

        static void Button(IMyTerminalControls tc, string id, string title, string tip, Action<IMyTerminalBlock> act)
        {
            var bt = tc.CreateControl<IMyTerminalControlButton, IMyUpgradeModule>(id);
            bt.Title = MyStringId.GetOrCompute(title); bt.Tooltip = MyStringId.GetOrCompute(tip); bt.Visible = Ours; bt.Action = act;
            tc.AddControl<IMyUpgradeModule>(bt);
        }

        static void Write(IMyTerminalBlock b, Setting s, double v)
        {
            var m = M(b); if (m == null) return;
            v = Math.Max(s.Min, Math.Min(s.Max, v));
            b.CustomData = CfgEdit.Set(b.CustomData, s.Key, Setting.Format(s, v));
            bool f; m.Cfg = Config.Parse(b.CustomData, out f); Writes++;
            if (Writes <= 5) Credit.Log("terminal: " + s.Key + " = " + Setting.Format(s, v) + " on " + m.Id);
        }

        static void EditQuota(IMyTerminalBlock b, int sign)
        {
            var m = M(b); if (m == null || string.IsNullOrEmpty(m.QuotaPick)) return;
            double nv; b.CustomData = QuotaEdit.Apply(b.CustomData, m.QuotaPick, sign, out nv);
            bool f; m.Cfg = Config.Parse(b.CustomData, out f); Writes++;
            m.RefreshQuotaRows(); if (s_list != null) s_list.RedrawControl();
        }

        static Dictionary<string, double> s_all;
        static void AddQuota(IMyTerminalBlock b)
        {
            var m = M(b); if (m == null || string.IsNullOrEmpty(m.NewQuota)) return;
            if (s_all == null)
            {
                s_all = new Dictionary<string, double>();
                foreach (var d in MyDefinitionManager.Static.GetPhysicalItemDefinitions()) if (d.Public) s_all[Items.Key(d.Id.TypeId.ToString(), d.Id.SubtypeName)] = 1;
            }
            string key = Request.Match(m.NewQuota, s_all);
            if (key == null) { MyAPIGateway.Utilities.ShowNotification("No item called '" + m.NewQuota + "'", 3000, "Red"); return; }
            double nv; b.CustomData = QuotaEdit.Apply(b.CustomData, key, 1, out nv);
            bool f; m.Cfg = Config.Parse(b.CustomData, out f); Writes++; m.QuotaPick = key; m.NewQuota = "";
            m.RefreshQuotaRows(); if (s_list != null) s_list.RedrawControl();
            MyAPIGateway.Utilities.ShowNotification("Quota added: " + Items.Display(key) + " = " + nv, 3000);
        }
    }
}
