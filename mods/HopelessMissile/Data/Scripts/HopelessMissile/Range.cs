// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// RANGE ESTIMATE (pre-launch) from the game's own numbers, measured in IL:
//   gas: a tank's output is per second (MyGasTank.GasOutputPerSecond = source CurrentOutputByType; the
//        tank subtracts output/60 each tick), so tank litres / thruster sink litres-per-second = seconds
//   power: battery MWh * 3600 / sink MW = seconds
// The flight recorder measures the real use in flight and logs both, so the estimate is checked.
// Space, no gravity, no drag (Space Engineers has no air drag on grids); the speed limit is the world's.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.Game.ObjectBuilders.Definitions;
using VRage.ModAPI;
using VRageMath;

namespace HopelessMissile
{
    public struct RangeIn
    {
        public double Mass, Thrust, H2, H2Rate, El, ElRate, VMax, MaxFlight;
        public override string ToString()
        {
            return "mass " + Mass.ToString("0") + " kg, fwd thrust " + (Thrust / 1000).ToString("0.#") + " kN, H2 " + H2.ToString("0") + " L at " + H2Rate.ToString("0.##") + " L/s, power " + El.ToString("0.###") + " MWh at " + ElRate.ToString("0.###") + " MW, max speed " + VMax.ToString("0") + " m/s, max flight " + MaxFlight.ToString("0") + " s";
        }
    }

    public struct RangeOut
    {
        public double Accel, Burn, TopSpeed, Range;
        public string Limit;          // "fuel", "power", "time", "no thrust", "no fuel"
    }

    /// PURE.
    public static class RangeEstimate
    {
        public static RangeOut Estimate(RangeIn i)
        {
            var o = new RangeOut { Limit = "time" };
            if (i.Thrust <= 0 || i.Mass <= 0) { o.Limit = "no thrust"; return o; }
            o.Accel = i.Thrust / i.Mass;
            double burn = double.MaxValue;
            if (i.H2Rate > 0) { double b = i.H2 / i.H2Rate; if (b < burn) { burn = b; o.Limit = "fuel"; } }
            if (i.ElRate > 0) { double b = i.El * 3600 / i.ElRate; if (b < burn) { burn = b; o.Limit = "power"; } }
            if (burn <= 0) { o.Limit = "no fuel"; return o; }
            double T = Math.Max(0, i.MaxFlight);
            double b0 = Math.Min(burn, T);
            if (b0 >= T) o.Limit = "time";
            o.Burn = burn == double.MaxValue ? -1 : burn;
            double t1 = i.VMax > 0 ? i.VMax / o.Accel : double.MaxValue;
            if (b0 <= t1)
            {
                o.TopSpeed = o.Accel * b0;
                o.Range = 0.5 * o.Accel * b0 * b0 + o.TopSpeed * (T - b0);   // coast after burn-out (no drag in space)
            }
            else
            {
                o.TopSpeed = i.VMax;
                o.Range = 0.5 * o.Accel * t1 * t1 + i.VMax * (T - t1);
            }
            return o;
        }

        public static string Short(RangeOut o)
        {
            if (o.Limit == "no thrust") return "NO FWD THRUST";
            if (o.Limit == "no fuel") return "NO FUEL ON BOARD";
            string r = o.Range >= 10000 ? (o.Range / 1000).ToString("0") + " km" : o.Range >= 1000 ? (o.Range / 1000).ToString("0.0") + " km" : o.Range.ToString("0") + " m";
            return "~" + r + (o.Limit == "time" ? " (time)" : " (" + o.Limit + " " + o.Burn.ToString("0") + " s)");
        }
    }

    /// Game side: reads the missile's own part (nesting-aware).
    public static class RangeGather
    {
        public static readonly MyDefinitionId H2 = new MyDefinitionId(typeof(MyObjectBuilder_GasProperties), "Hydrogen");
        public static readonly MyDefinitionId El = new MyDefinitionId(typeof(MyObjectBuilder_GasProperties), "Electricity");

        static float SinkMax(IMyEntity e, MyDefinitionId id)
        {
            var s = e.Components.Get<MyResourceSinkComponentBase>();
            if (s == null) return 0;
            foreach (var a in s.AcceptedResources) if (a == id) return s.MaxRequiredInputByType(id);
            return 0;
        }

        public static bool HoldsH2(IMyGasTank t)
        {
            var d = Sandbox.Definitions.MyDefinitionManager.Static.GetCubeBlockDefinition(t.BlockDefinition) as Sandbox.Definitions.MyGasTankDefinition;
            return d != null && d.StoredGasId == H2;
        }

        /// Stored hydrogen (L) and battery energy (MWh) in these blocks: also used by the flight recorder.
        public static void Stores(List<IMyGasTank> tanks, List<IMyBatteryBlock> bats, out double h2, out double el)
        {
            h2 = 0; el = 0;
            foreach (var t in tanks) if (!t.Closed && t.IsFunctional) h2 += t.Capacity * t.FilledRatio;
            foreach (var b in bats) if (!b.Closed && b.IsFunctional && b.Enabled) el += b.CurrentStoredPower;
        }

        public static RangeIn Gather(MissileController c, NestMap nm, List<int> part, List<IMyGasTank> tanks, List<IMyBatteryBlock> bats)
        {
            var i = new RangeIn();
            tanks.Clear(); bats.Clear();
            Vector3D fwd = c.Block.WorldMatrix.Forward;
            for (int k = 0; k < nm.Blocks.Count; k++)
            {
                int r = nm.G.Region[k];
                if (r < 0 || !part.Contains(r)) continue;
                var s = nm.Blocks[k];
                i.Mass += s.Mass;
                var fb = s.FatBlock;
                if (fb == null) continue;
                var ent = (IMyEntity)fb;
                if (ent.HasInventory) for (int n = 0; n < ent.InventoryCount; n++) i.Mass += (double)ent.GetInventory(n).CurrentMass;
                if (!fb.IsFunctional) continue;
                var t = fb as IMyThrust;
                if (t != null)
                {
                    if (!t.Enabled) continue;
                    if (Vector3D.Dot(t.WorldMatrix.Backward, fwd) > 0.9)          // pushes toward the nose (force = -ThrustForwardVector)
                    {
                        i.Thrust += t.MaxEffectiveThrust;
                        i.H2Rate += SinkMax(t, H2);
                        i.ElRate += SinkMax(t, El);
                    }
                    continue;
                }
                if (fb is IMyGyro) { i.ElRate += SinkMax(fb, El); continue; }
                var tank = fb as IMyGasTank; if (tank != null && HoldsH2(tank)) { tanks.Add(tank); continue; }
                var bat = fb as IMyBatteryBlock; if (bat != null) { bats.Add(bat); continue; }
            }
            Stores(tanks, bats, out i.H2, out i.El);
            var env = Sandbox.Definitions.MyDefinitionManager.Static.EnvironmentDefinition;
            i.VMax = c.Block.CubeGrid.GridSizeEnum == MyCubeSize.Large ? env.LargeShipMaxSpeed : env.SmallShipMaxSpeed;
            i.MaxFlight = c.S.MaxFlight;
            return i;
        }
    }
}
