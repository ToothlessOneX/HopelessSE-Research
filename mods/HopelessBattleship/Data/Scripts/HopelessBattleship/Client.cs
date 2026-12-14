// Hopeless Battleship -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// WHAT A TAP DOES. PURE. The screen draws from the last ViewState the server sent and turns taps into
// commands. Ship selection and ROTATE are local (no network) until the ship is placed.
using System.Collections.Generic;
using VRage.Game.GUI.TextPanel;
using VRageMath;

namespace HopelessBattleship
{
    public struct Order { public char Cmd; public string Arg; }

    public class BoardClient
    {
        public ViewState S = new ViewState();
        public readonly BoardView V = new BoardView();
        public bool TargetScreen;          // the LCD is tagged [Target]
        public string Note = "";
        public int NoteUntil;

        public View CurrentView
        {
            get
            {
                if (S.Phase == Phase.Placement) return View.Place;
                if (S.Phase == Phase.Battle) return TargetScreen ? View.Target : View.Fleet;
                return View.Fleet;
            }
        }
        public bool LobbyShown { get { return S.Phase == Phase.Lobby || S.Phase == Phase.Over || (S.MySide < 0 && S.Phase != Phase.Battle); } }

        public void Say(string n, int now) { Note = n ?? ""; NoteUntil = now + 30; }

        /// Draw from the current state. now = redraw counter (6 per second).
        public void Draw(RectangleF vp, List<MySprite> o, int now)
        {
            string note = now < NoteUntil ? Note : "";
            if (LobbyShown)
            {
                var s = S; string keep = s.Note; s.Note = note;
                LobbyLayout.Build(s, V, LobbyLayout.Why(s), vp, o);
                s.Note = keep;
                return;
            }
            V.View = CurrentView; V.Mode = S.Mode;
            V.Side = S.MySide == 1 ? "RED" : S.MySide == 0 ? "BLUE" : "SPECTATOR";
            V.Title = "vs " + (S.MySide == 1 ? S.Names[0] : S.Names[1]);
            V.Fleet = V.View == View.Target ? S.Enemy : S.Mine;
            V.MyTurn = S.MyTurn; V.IsReady = S.MySide >= 0 && S.Ready[S.MySide];
            if (V.View == View.Place)
            {
                if (V.IsReady) V.Status = S.Ready[1 - S.MySide] ? "Both ready" : "Waiting for " + (S.MySide == 0 ? "RED" : "BLUE") + " to place ships";
                else if (V.Selected >= 0) V.Status = "Tap a cell for the " + Fleet.Types[V.Selected].Name + "'s bow";
                else V.Status = "Tap a ship in the list";
            }
            else if (S.MyTurn) V.Status = V.View == View.Target ? "YOUR TURN - tap a cell to fire" : "YOUR TURN - fire on the TARGET screen";
            else if (S.MySide >= 0 && S.Turn == S.MySide) V.Status = "Your team's turn - a team-mate fires";
            else V.Status = (S.Turn == 1 && S.Level >= 0 ? "COMPUTER" : S.Turn == 0 ? "BLUE" : "RED") + " is aiming...";
            V.Event = note.Length > 0 ? note : S.Event;
            BoardLayout.Build(V, vp, o);
        }

        /// A finished tap at the hit id. Returns the command to send, if any.
        public Order? Tap(int id, int now)
        {
            if (id == Id.None) return null;
            if (LobbyShown)
            {
                switch (id)
                {
                    case Id.JoinBlue: return new Order { Cmd = Cmd.Join, Arg = "0" };
                    case Id.JoinRed: return new Order { Cmd = Cmd.Join, Arg = "1" };
                    case Id.Leave: return new Order { Cmd = Cmd.Join, Arg = "-1" };
                    case Id.Computer: return new Order { Cmd = Cmd.Computer, Arg = "" };
                    case Id.Mode: return new Order { Cmd = Cmd.Mode, Arg = "" };
                    case Id.Start: return new Order { Cmd = S.Phase == Phase.Over ? Cmd.NewGame : Cmd.Start, Arg = S.Phase == Phase.Over ? "start" : "" };
                }
                return null;
            }
            if (V.View == View.Place)
            {
                if (id >= Id.ShipBase && id < Id.ShipBase + Fleet.Types.Length) { V.Selected = id - Id.ShipBase; return null; }
                if (id == Id.Rotate) { V.Down = !V.Down; return null; }
                if (id == Id.Random) return new Order { Cmd = Cmd.Random, Arg = "" };
                if (id == Id.Clear) return new Order { Cmd = Cmd.Clear, Arg = "" };
                if (id == Id.Ready) return new Order { Cmd = Cmd.Ready, Arg = "" };
                if (id >= Id.CellBase && id < Id.CellBase + 100 && V.Selected >= 0)
                {
                    int c = id - Id.CellBase, x = c % Fleet.N, y = c / Fleet.N, t = V.Selected;
                    if (!S.Mine.Fits(t, x, y, V.Down)) { Say(Fleet.Types[t].Name + " does not fit there", now); return null; }
                    // next unplaced ship is selected for the next tap
                    int next = -1; for (int i = 0; i < Fleet.Types.Length; i++) if (i != t && S.Mine.Ships[i] == null) { next = i; break; }
                    V.Selected = next;
                    return new Order { Cmd = Cmd.Place, Arg = t + "," + x + "," + y + "," + (V.Down ? 1 : 0) };
                }
                return null;
            }
            if (V.View == View.Target && S.MyTurn && id >= Id.CellBase && id < Id.CellBase + 100)
            {
                int c = id - Id.CellBase;
                return new Order { Cmd = Cmd.Fire, Arg = (c % Fleet.N) + "," + (c / Fleet.N) };
            }
            return null;
        }

        /// Aim moved: hover cell for the ghost / ring.
        public void Hover(int id)
        {
            V.Hover = id;
            if (id >= Id.CellBase && id < Id.CellBase + 100) { V.HoverX = (id - Id.CellBase) % Fleet.N; V.HoverY = (id - Id.CellBase) / Fleet.N; }
            else { V.HoverX = -1; V.HoverY = -1; }
        }
    }
}
