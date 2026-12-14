using System;
using System.Text;
using Sandbox.ModAPI;
using Sandbox.Game.Entities;
using VRage;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace CavernPortProbe
{
    /// <summary>
    /// *** DOES RevertShape HAND A CARVED REGION BACK TO THE GENERATOR? ***
    ///
    /// r2, after the first attempt was refused by the in-game compiler with exactly one error:
    ///
    ///     CavernProbe.cs(130,12): Error: The type or member 'IMyStorage' is prohibited
    ///
    /// THAT ERROR IS ITSELF A RESULT, and a large one. The decoded whitelist says
    /// `VRage.ModAPI.IMyStorage` sits in an allowed namespace registered for target ModApi, and
    /// the engine prohibits it anyway. So the decode can say ALLOWED and be WRONG -- the mirror
    /// of the known case where it says DENIED and is wrong. Permission is only ever settled by
    /// the in-game compile; everything else is a prediction. Recorded in probekit.
    ///
    /// WHAT IT COSTS US, stated rather than worked around: `DeleteRange` and `DeleteSupported`
    /// are MEMBERS OF IMyStorage. If the type cannot be named, they cannot be called, so the
    /// DeleteRange half of the original probe is not merely untested -- IT IS UNAVAILABLE TO
    /// MODS AT ALL. The compiler answered that question without needing a run. `RevertShape`
    /// survives because it lives on `IMyVoxelMaps` and takes an `IMyVoxelBase`, never a storage.
    ///
    /// HOW THIS VERSION MEASURES WITHOUT STORAGE. `MyVoxelBase.GetVoxelContentInBoundingBox_Fast`
    /// returns a `MyTuple<float,float>` and names no prohibited type in its signature. `MyPlanet`
    /// derives from `MyVoxelBase`, so the planet answers it directly. It is a RATIO rather than
    /// the raw bytes the first version compared, which is coarser -- a few voxels different would
    /// not show. That is a real loss of resolution and the report says so rather than implying a
    /// byte-exact verdict.
    ///
    /// EVERYTHING ELSE IN THE FIRST VERSION COMPILED. The log shows one error and one only, so
    /// MyPlanet, MyGamePruningStructure, CutOutShape, RevertShape, GetSphereVoxelHand,
    /// MyStorageData, typeof() and Nullable are all proven good against THIS game build. This
    /// version introduces exactly ONE new API so that, if it is also prohibited, the next log
    /// names it unambiguously.
    ///
    /// *** THE CONTROL IS STILL THE WHOLE DESIGN. *** Phase 1 reads the untouched content and
    /// keeps it. Phase 3's revert is compared against THAT, not against "is it solid again".
    /// If the control is empty the probe aborts, because a carve in air measures nothing. If the
    /// carve removes nothing the probe aborts, because the revert test would be meaningless.
    ///
    /// *** EVERY PHASE HAS A DELAY. *** Voxel operations are asynchronous; reading immediately
    /// after CutOutShape reads the state before it landed and would make a working carve look
    /// like a failed one. Nothing is ever read at load.
    ///
    /// LOADDATA IS GUARDED. The first version hooked chat with a bare
    /// `MyAPIGateway.Utilities.MessageEntered += ...`. Fathom -- which ships and runs -- checks
    /// `MyAPIGateway.Utilities == null` first and wraps the whole of LoadData in try/catch,
    /// because that property CAN be null there and the throw kills the component silently.
    /// Copied here. It was not the cause of this failure (the mod never compiled, so LoadData
    /// never ran), but it would have been the next one.
    ///
    /// Hopeless Engineering -- David Mulkey. Copyright (c) 2026. Diagnostic, not for release.
    /// </summary>
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class CavernProbe : MySessionComponentBase
    {
        public static double DepthM = 25.0;
        public static double RadiusM = 6.0;
        public static int    DelayTicks = 90;

        const string OutFile = "cavern-port-probe.txt";

        enum Phase { Idle, Carve, Revert, Done }
        Phase _phase = Phase.Idle;
        int  _wait;
        bool _init, _hooked;

        MyPlanet _planet;
        Vector3D _centre;
        BoundingBoxD _box;

        float _ctlA, _ctlB;       // THE CONTROL
        float _carvedA, _carvedB;
        readonly StringBuilder _log = new StringBuilder();

        static bool IsAuthority()
        {
            // Null on single player. A missing object AND a throw both mean "we are it".
            try { return MyAPIGateway.Multiplayer == null || MyAPIGateway.Multiplayer.IsServer; }
            catch { return true; }
        }

        public override void LoadData()
        {
            try
            {
                if (MyAPIGateway.Utilities == null) return;   // Fathom's guard: it CAN be null
                MyAPIGateway.Utilities.MessageEntered += OnMessage;
                _hooked = true;
            }
            catch { /* never let a hook failure kill the component */ }
        }

        protected override void UnloadData()
        {
            if (!_hooked) return;
            try { MyAPIGateway.Utilities.MessageEntered -= OnMessage; } catch { }
            _hooked = false;
        }

        void OnMessage(string msg, ref bool sendToOthers)
        {
            if (msg == null) return;
            string m = msg.Trim().ToLowerInvariant();
            if (!m.StartsWith("/cvp")) return;
            sendToOthers = false;
            if (m == "/cvp")     { Status(); return; }
            if (m == "/cvp run") { Begin();  return; }
            Say("commands: /cvp (state), /cvp run (measure)");
        }

        static void Say(string s) { try { MyAPIGateway.Utilities.ShowMessage("cvp", s); } catch { } }
        void Line(string s) { _log.AppendLine(s); Say(s); }

        static Vector3D? Player()
        {
            try
            {
                var p = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.Player;
                return p == null ? (Vector3D?)null : p.GetPosition();
            }
            catch { return null; }
        }

        /// <summary>Before changing the shape of a thing, prove the thing is loaded.</summary>
        void Status()
        {
            Say("authority=" + IsAuthority() + " hooked=" + _hooked);
            var p = Player();
            if (!p.HasValue) { Say("NO PLAYER POSITION"); return; }
            var pl = MyGamePruningStructure.GetClosestPlanet(p.Value);
            Say("planet=" + (pl == null ? "NULL" : (pl.StorageName ?? "(unnamed)")));
            if (pl == null) return;
            float a, b;
            if (Sample(pl, Box(p.Value), out a, out b))
                Say("content here: " + a.ToString("0.000000") + " / " + b.ToString("0.000000"));
            else
                Say("content query FAILED -- see log");
        }

        BoundingBoxD Box(Vector3D c)
        {
            double r = RadiusM + 2.0;
            return new BoundingBoxD(c - new Vector3D(r), c + new Vector3D(r));
        }

        /// <summary>
        /// The measurement. A world-space box with an identity matrix: the method transforms
        /// `localAabb` by `worldMatrix`, so identity makes the box mean what it says.
        /// Returns false if the call throws, which is reported rather than read as "empty" --
        /// a failed read and an empty region are not the same answer.
        /// </summary>
        static bool Sample(MyPlanet planet, BoundingBoxD worldBox, out float a, out float b)
        {
            a = 0f; b = 0f;
            try
            {
                MyTuple<float, float> t =
                    planet.GetVoxelContentInBoundingBox_Fast(worldBox, MatrixD.Identity);
                a = t.Item1; b = t.Item2;
                return true;
            }
            catch { return false; }
        }

        void Begin()
        {
            if (_phase != Phase.Idle && _phase != Phase.Done) { Say("already running"); return; }
            if (!IsAuthority()) { Say("not authority -- refusing to edit voxels"); return; }

            _log.Clear();
            _log.AppendLine("CAVERN PORT PROBE r2 -- does RevertShape restore generated content?");
            _log.AppendLine("DeleteRange is NOT TESTED because IMyStorage is prohibited to mods,");
            _log.AppendLine("so DeleteRange/DeleteSupported cannot be called from a mod at all.");
            _log.AppendLine("depth " + DepthM + " m, radius " + RadiusM + " m, delay " + DelayTicks + " ticks");

            var pos = Player();
            if (!pos.HasValue) { Line("ABORT: no player position"); Flush(); return; }
            _planet = MyGamePruningStructure.GetClosestPlanet(pos.Value);
            if (_planet == null) { Line("ABORT: no planet near the player"); Flush(); return; }

            // Straight DOWN from the surface point under the player, so the sphere is in rock.
            Vector3D surface = _planet.GetClosestSurfacePointGlobal(pos.Value);
            Vector3D down = Vector3D.Normalize(_planet.PositionComp.GetPosition() - surface);
            _centre = surface + down * DepthM;
            _box = Box(_centre);

            _log.AppendLine("planet=" + (_planet.StorageName ?? "(unnamed)"));

            if (!Sample(_planet, _box, out _ctlA, out _ctlB))
            { Line("ABORT: content query threw -- GetVoxelContentInBoundingBox_Fast unusable"); Flush(); return; }

            Line("PHASE 1 control: " + _ctlA.ToString("0.000000") + " / " + _ctlB.ToString("0.000000"));
            if (_ctlA <= 0f && _ctlB <= 0f)
            {
                Line("ABORT: control is EMPTY -- the test box is not in solid ground. "
                     + "Stand on solid terrain, or raise DepthM, and run again.");
                Flush(); _phase = Phase.Done; return;
            }

            Line("carving sphere r=" + RadiusM + " ...");
            Shape(true);
            _phase = Phase.Carve; _wait = DelayTicks;
        }

        void Shape(bool cut)
        {
            try
            {
                var hand = MyAPIGateway.Session.VoxelMaps.GetSphereVoxelHand();
                hand.Center = _centre;
                hand.Radius = (float)RadiusM;
                var vb = _planet as IMyVoxelBase;
                if (cut) MyAPIGateway.Session.VoxelMaps.CutOutShape(vb, hand);
                else     MyAPIGateway.Session.VoxelMaps.RevertShape(vb, hand);
            }
            catch (Exception e) { Line((cut ? "CutOutShape" : "RevertShape") + " THREW: " + e.ToString()); }
        }

        public override void UpdateAfterSimulation()
        {
            if (!_init) { _init = true; Say("cavern port probe r2 loaded. /cvp for state, /cvp run to measure."); }
            if (_phase == Phase.Idle || _phase == Phase.Done) return;
            if (_wait-- > 0) return;

            if (_phase == Phase.Carve)
            {
                if (!Sample(_planet, _box, out _carvedA, out _carvedB))
                { Line("ABORT: content query threw after carve"); Flush(); _phase = Phase.Done; return; }
                Line("PHASE 2 carve: " + _carvedA.ToString("0.000000") + " / " + _carvedB.ToString("0.000000"));
                if (_carvedA >= _ctlA && _carvedB >= _ctlB)
                {
                    // The carve is the precondition. Without it the revert measures nothing.
                    Line("ABORT: CutOutShape did not reduce content. Every later phase would be "
                         + "meaningless, so the probe stops here.");
                    Flush(); _phase = Phase.Done; return;
                }
                Line("reverting the same sphere ...");
                Shape(false);
                _phase = Phase.Revert; _wait = DelayTicks;
                return;
            }

            if (_phase == Phase.Revert)
            {
                float a, b;
                if (!Sample(_planet, _box, out a, out b))
                { Line("ABORT: content query threw after revert"); Flush(); _phase = Phase.Done; return; }
                Line("PHASE 3 revert: " + a.ToString("0.000000") + " / " + b.ToString("0.000000"));

                double dCtl   = Math.Abs(a - _ctlA)    + Math.Abs(b - _ctlB);
                double dCarve = Math.Abs(a - _carvedA) + Math.Abs(b - _carvedB);
                Line("   distance from CONTROL " + dCtl.ToString("0.000000")
                     + ", from CARVED " + dCarve.ToString("0.000000"));

                if (dCtl <= 1e-6)
                    Line(">>> RevertShape RESTORES the generated content (to the resolution of a "
                         + "ratio). Carving is REVERSIBLE: the port keeps a save-size lever.");
                else if (dCtl < dCarve)
                    Line(">>> RevertShape PARTIALLY restores. Closer to the control than to the "
                         + "carved state, but not exact -- needs a tolerance decision.");
                else
                    Line(">>> RevertShape DID NOT restore. Carving is PERMANENT for a mod, and "
                         + "with DeleteRange prohibited there is no save-size lever at all.");

                Line("NOTE: this is a ratio, not a byte-for-byte compare -- the first version "
                     + "could do that and IMyStorage being prohibited took it away. A few voxels "
                     + "different would not show here.");
                Flush();
                _phase = Phase.Done;
                return;
            }
        }

        /// <summary>
        /// Anything the owner is asked to run must write its result where this session can read
        /// it. A mod's only writer is MyAPIGateway.Utilities, so this lands under
        /// %AppData%\SpaceEngineers\Storage\ and is read back over the device bridge.
        /// </summary>
        void Flush()
        {
            try
            {
                using (var w = MyAPIGateway.Utilities.WriteFileInLocalStorage(OutFile, typeof(CavernProbe)))
                    w.Write(_log.ToString());
                Say("written: " + OutFile);
            }
            catch (Exception e) { Say("could not write result: " + e.ToString()); }
        }
    }
}
