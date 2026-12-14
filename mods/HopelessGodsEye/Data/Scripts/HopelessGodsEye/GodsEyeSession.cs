// THE MOD'S ONE CLOCK.
//
// A session component, so nothing outside the Mod API is needed. The game
// finds the screen script in this mod's assembly by itself; this component
// keeps the shared scan fresh and writes the log lines that let a failure be
// diagnosed from a player's log file:
//
//   on load        the credit line, then the core self-check (PASS or FAIL)
//   every second   one shared scan of the world
//   every minute   what the scan found, block shapes built, and the costs
//
// A dedicated server has no screens to draw, so it does none of this - except
// the server feed (ServerFeed): every two seconds each multiplayer client is
// sent the contacts near it (for the plugin's screens and this mod's own), and
// it carries out route FLY and alarm orders that clients send (Orders).
//
// On a machine with a player it also adds the terminal panel and actions
// (Terminal), the chat commands (Chat), and listens for the server's
// contacts (RemoteFeed).
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.Components;

namespace HopelessGodsEye
{
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation | MyUpdateOrder.AfterSimulation)]
    public class GodsEyeSession : MySessionComponentBase
    {
        /// <summary>Game ticks since load; shape building is budgeted per tick.</summary>
        public static int Tick;
        bool m_active, m_failed, m_touchFailed;

        public override void LoadData()
        {
            Tick = 0;
            // The touch message handler runs everywhere, a dedicated server too:
            // it is the server that switches a player's tools off.
            Touch.Load();
            Orders.Load();
            m_active = !(MyAPIGateway.Utilities != null && MyAPIGateway.Utilities.IsDedicated);
            if (!m_active) return;
            Credit.Announce();
            SelfCheck();
            Chat.Load();
            RemoteFeed.Load();
        }

        /// <summary>Touch reads the aim and the mouse every tick, before the
        /// character acts on this tick's input.</summary>
        bool m_terminal;

        public override void UpdateBeforeSimulation()
        {
            // Terminal controls are made once the session is running (the game's control list is ready then).
            if (m_active && !m_terminal) { m_terminal = true; Terminal.Load(); }
            if (m_touchFailed) return;
            try
            {
                if (m_active) Touch.ClientTick(Tick);
                Touch.ServerTick(Tick);
                ServerFeed.Tick(Tick);
                if (!m_active) Tick++;     // a dedicated server has no AfterSimulation work
            }
            catch (Exception e)
            {
                m_touchFailed = true;
                Credit.Log("touch failed and has stopped for this session: " + e);
            }
        }

        public override void UpdateAfterSimulation()
        {
            if (!m_active || m_failed) return;
            try
            {
                Tick++;
                if (Tick % 60 == 1) Scanner.Scan();
                if (Tick % 3600 == 61)
                {
                    Credit.Log(string.Format(
                        "scan: {0} entities -> {1} grids in {2} constructs, {3} characters, {4} planets, " +
                        "{5} asteroids{6}; {7:0.00} ms; shapes built {8} (last {9:0.00} ms, failed {10}); {11} screen(s)",
                        Scanner.LastEntityCount, Scanner.Grids, Scanner.Groups, Scanner.Characters,
                        Scanner.Planets, Scanner.Asteroids, Scanner.Capped ? " (CAPPED)" : "",
                        Scanner.LastScanMs, Shapes.Built, Shapes.LastBuildMs, Shapes.Failed, GodsEyeScript.LiveCount));
                    Credit.Log(string.Format("touch: aim ticks {0}, presses {1}, clicks {2}, calibration clicks {3}, shot stops {4}, tool switch-off: {5}",
                        Touch.AimTicks, Touch.Presses, Touch.Clicks, Touch.Calibrations, Touch.Stops, Touch.Path));
                    if (GodsEyeScript.LiveCount > 0) Credit.Log("status: " + Chat.Status());
                }
            }
            catch (Exception e)
            {
                m_failed = true;
                Credit.Log("the scan failed and has stopped for this session: " + e);
            }
        }

        protected override void UnloadData()
        {
            Touch.Unload();
            Orders.Unload();
            Chat.Unload();
            RemoteFeed.Unload();
            Terminal.Unload();
            OreProbe.Forget();
            Scanner.Forget();
            Shapes.Forget();
            GodsEyeScript.ForgetAll();
        }

        /// <summary>
        /// Draw a small known world with the real core and check the answer, so a
        /// broken build says so in the log on load rather than as a blank screen.
        /// The offline harness runs the same checks in far more depth.
        /// </summary>
        static void SelfCheck()
        {
            int pass = 0, total = 0;
            string fail = "";
            try
            {
                var w = new EyeWorld();
                var up = new V3(0, 1, 0);
                w.ScreenPosition = new V3(0, 60000, 0);
                w.Planet = new PlanetFacts { Valid = true, Name = "check", Center = new V3(0, 0, 0), Radius = 59990, AtmosphereRadius = 70000, Ground = Mat.Grass };
                w.SunDirection = new V3(0.3, 0.9, 0.3).Normalized();
                w.Utc = DateTime.UtcNow;
                var ship = new Contact { Id = 1, Kind = ContactKind.Ship, Rel = Relation.Self, Name = "check", Position = w.ScreenPosition,
                                         Forward = new V3(0, 0, -1), Up = up, Right = new V3(1, 0, 0), Radius = 10, LargeGrid = true };
                ship.Shape = new GridShape { CellM = 2.5 };
                for (int z = -3; z <= 3; z++) ship.Shape.Cells.Add(new ShapeCell { X = 0, Y = 0, Z = (short)z, Kind = CellKind.Armor });
                ship.ShapeOrigin = ship.Position;
                w.Contacts.Add(ship);

                var s = new EyeSettings();
                var scene = new EyeScene();
                var plan = scene.Plan(w, s);
                total++;
                if (plan.Target == ship && plan.OnPlanet) pass++; else fail += " plan";

                var f = new HeightField(17, plan.Focus, new V3(1, 0, 0), new V3(0, 0, -1), plan.Up, EyePlanner.FieldHalf(plan.Distance));
                int i, j;
                while (f.NextToSample(out i, out j)) f.Set(i, j, -10, Mat.Grass);
                w.Terrain = f;
                var list = scene.Render(w, s, new Viewport(0, 0, 512, 512, 19f, 30f), plan);

                total++;
                if (scene.LastRasterSprites > 20) pass++; else fail += " ground=" + scene.LastRasterSprites;
                total++;
                if (scene.LastShapeCells >= 5) pass++; else fail += " blocks=" + scene.LastShapeCells;
                total++;
                bool finite = true;
                for (int k = 0; k < list.Count; k++)
                {
                    var sp = list[k];
                    if (float.IsNaN(sp.X) || float.IsNaN(sp.Y) || float.IsNaN(sp.W) || float.IsNaN(sp.Rotation)) finite = false;
                }
                if (finite) pass++; else fail += " NaN";
                total++;
                if (EyeSettings.Parse(EyeSettings.DefaultSection()).Problems.Count == 0) pass++; else fail += " settings";
            }
            catch (Exception e)
            {
                fail += " threw: " + e.Message;
            }
            Credit.Log("self-check " + pass + "/" + total + (pass == total ? " PASS" : " FAIL:" + fail));
        }
    }
}
