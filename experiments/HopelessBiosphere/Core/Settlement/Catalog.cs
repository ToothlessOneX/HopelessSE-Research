// Catalog (v0.64.0, 2026-11-04): what the settlement generator knows about each game block it places, taken from the game's own data
// (Content/Data/CubeBlocks/*.sbc) and code (research/block_mechanics.md, decompiled 2026-11-04). Owner, 2026-11-04: "you need to
// understand the mechanics of the things you are placing before you make costly assumptions". Nothing here is guessed: a value that
// was not found is not used (oxygen tanks: ports UNKNOWN, so the generator places none).
//   Size, Center      : <Size>, <Center> of the definition (cells, before rotation)
//   Ports             : conveyor ports (cell, face) from the model dummies detector_conveyor* (research/tools/conveyor_ports.py)
//   Mounts            : faces with a mount point (face level; the game also checks the rectangle on the face)
//   Air               : how the block seals a room (MyGridGasSystem): All = IsAirTight true; None = never; Door = AirtightSlideDoor:
//                       Front only when fully closed, Left/Right/Top/Bottom always (full mount points), Back not
//   PowerIn/PowerOut  : MW when working (sbc or the code where the sbc has none)
using System;
using System.Collections.Generic;

namespace HopelessBiosphere.Settlement
{
    public enum Face { Front, Back, Left, Right, Top, Bottom }
    /// <summary>None: never seals. All: IsAirTight true. Door: AirtightSlideDoor (Front when closed; L/R/T/B always). DoorFB: generic
    /// airtight door, e.g. AirtightHangarDoor (MyAirtightDoorGeneric: Front and Back when fully closed; Top by its full mount point).
    /// Faces: no IsAirTight flag, sealed only on the faces in SealFaces (one mount point covers the whole face, 0.05 tolerance).</summary>
    public enum Air { None, All, Door, DoorFB, Faces }

    public sealed class BlockDef
    {
        public string Type, Subtype; public int SX = 1, SY = 1, SZ = 1, CX, CY, CZ; public Air Air = Air.None;
        public readonly List<KeyValuePair<int[], Face>> Ports = new List<KeyValuePair<int[], Face>>(); public Face[] Mounts = AllFaces;
        public double PowerIn, PowerOut, StoredMWh; public string Note = ""; public Face[] SealFaces = new Face[0];
        /// <summary>v0.67.1: single cell faces that seal (one mount point covers that cell's face whole: MyCubeBlockDefinition.InitPressurization),
        /// for blocks whose IsAirTight is unset -- local cell and face.</summary>
        public readonly List<KeyValuePair<int[], Face>> SealCells = new List<KeyValuePair<int[], Face>>();
        public BlockDef SealCell(int x, int y, int z, Face f) { SealCells.Add(new KeyValuePair<int[], Face>(new[] { x, y, z }, f)); return this; }
        public static readonly Face[] AllFaces = { Face.Front, Face.Back, Face.Left, Face.Right, Face.Top, Face.Bottom };
        public BlockDef Port(int x, int y, int z, params Face[] f) { foreach (var q in f) Ports.Add(new KeyValuePair<int[], Face>(new[] { x, y, z }, q)); return this; }
    }

    public static class Catalog
    {
        public static readonly Dictionary<string, BlockDef> Defs = new Dictionary<string, BlockDef>();
        static BlockDef D(string type, string sub, int sx = 1, int sy = 1, int sz = 1, Air air = Air.None, params Face[] mounts)
        { var d = new BlockDef { Type = type, Subtype = sub, SX = sx, SY = sy, SZ = sz, Air = air }; if (mounts.Length > 0) d.Mounts = mounts; Defs[sub == "" ? type : sub] = d; return d; }
        public static BlockDef Get(string key) { BlockDef d; return Defs.TryGetValue(key, out d) ? d : null; }

        static Catalog()
        {
            const Face F = Face.Front, B = Face.Back, L = Face.Left, R = Face.Right, T = Face.Top, Bo = Face.Bottom;
            // structure (CubeBlocks_Armor, _Interiors, _Windows, _Doors, _Logistics)
            D("CubeBlock", "LargeBlockArmorBlock", air: Air.All);
            D("CubeBlock", "LargeInteriorPillar", mounts: new[] { T, Bo });
            D("CubeBlock", "LargeStairs", 1, 1, 2);
            D("CubeBlock", "WindowRound", air: Air.All, mounts: new[] { B, Bo, F, R });                 // IsAirTight true: a sealing wall window (no longer used: owner 2026-11-04, "the curved windows ... look horrible")
            // flat windows (CubeBlocks_Windows.sbc): no IsAirTight flag; the pane is the Right (+X) face, the one full mount point -> sealed there only
            D("CubeBlock", "Window1x1Flat", air: Air.Faces, mounts: new[] { F, T, B, Bo, R }).SealFaces = new[] { R };
            D("CubeBlock", "Window1x2Flat", 1, 1, 2, Air.Faces, F, T, B, Bo, R).SealFaces = new[] { R };
            // 2:1 armour slopes (CubeBlocks_Armor.sbc): the high side is the Front; Base 1 -> 0.5, Tip 0.5 -> 0; a ramp rises 1 cell over 2 (26.6 deg)
            D("CubeBlock", "LargeBlockArmorSlope2Base", mounts: new[] { F, Bo, B, L, R });
            D("CubeBlock", "LargeBlockArmorSlope2Tip", mounts: new[] { F, Bo, L, R });
            D("AirtightSlideDoor", "LargeBlockSlideDoor", air: Air.Door).PowerIn = 0.001;               // 0.00001 idle, 0.001 moving
            // AirtightHangarDoor "" (CubeBlocks_Doors.sbc): one 1 x 3 x 1 segment of a hangar door (7.5 m tall); mount points Top (full) and
            // partial Left/Right; MyAirtightHangarDoor : MyAirtightDoorGeneric -> seals Front and Back when fully closed (MyGridGasSystem.IsDoorAirtight)
            var hd = D("AirtightHangarDoor", "", 1, 3, 1, Air.DoorFB, T, L, R); hd.PowerIn = 0.001; Defs["AirtightHangarDoor"] = hd;
            D("Conveyor", "LargeBlockConveyor", air: Air.All).Port(0, 0, 0, F, B, L, R, T, Bo);         // IsAirTight true; ports on all 6 faces
            // v0.67.1 tubes (CubeBlocks_Logistics.sbc; ports from the models' detector_conveyorline dummies). Owner 2026-11-04: use straight, 90 and
            // T pieces, not junctions everywhere. MEASURED in the game code: a ConveyorConnector (tube, 90) is an IMyConveyorSegmentBlock -- a run of
            // them merges into one conveyor line; a Conveyor (junction, T) is an IMyConveyorEndpointBlock -- a node of the conveyor graph.
            // Seal: no IsAirTight flag, so a face seals only where ONE mount point covers it whole (MyCubeBlockDefinition.InitPressurization).
            D("ConveyorConnector", "ConveyorTube", mounts: new[] { T, Bo }).Port(0, 0, 0, T, Bo);                                                   // ports +-Y; seals nothing
            D("ConveyorConnector", "ConveyorTubeCurved", mounts: new[] { R, Bo }).Port(0, 0, 0, R, Bo);                                            // ports +X, -Y
            D("Conveyor", "ConveyorTubeT", mounts: new[] { L, R, Bo }).Port(0, 0, 0, L, R, Bo);                                                    // ports +-X, -Y
            D("ConveyorConnector", "ConveyorTubeDuct", 1, 1, 1, Air.Faces, F, B, L, R, T, Bo).Port(0, 0, 0, L, R).SealFaces = new[] { F, T, Bo };    // ports +-X
            D("ConveyorConnector", "ConveyorTubeDuctCurved", 1, 1, 1, Air.Faces, F, B, L, R, T, Bo).Port(0, 0, 0, R, Bo).SealFaces = new[] { F, T, L };   // ports +X, -Y
            D("Conveyor", "ConveyorTubeDuctT", 1, 1, 1, Air.Faces, F, B, L, R, T, Bo).Port(0, 0, 0, L, R, Bo).SealFaces = new[] { F, T };            // ports +-X, -Y
            D("InteriorLight", "SmallLight", mounts: new[] { B }).PowerIn = 0.00006;
            // utilities (CubeBlocks_Production, _Energy, _Medical, _Communications)
            var o2 = D("OxygenGenerator", "", 1, 2, 1, Air.All).Port(0, 1, 0, T).Port(0, 0, 0, Bo, B, F); o2.PowerIn = 0.5; o2.Note = "25 ice/s -> 250 L/s O2 + 500 L/s H2";
            D("AirVent", "", mounts: new[] { B }).Port(0, 0, 0, B).PowerIn = 0.1;                        // fills the room its own cell is in
            var irr = D("OxygenGenerator", "IrrigationSystem", 1, 1, 2).Port(0, 0, 0, F, T).Port(0, 0, 1, T).SealCell(0, 0, 0, Bo).SealCell(0, 0, 1, Bo);   // bottom: one mount point over both cells irr.PowerIn = 0.25; irr.Mounts = new[] { Bo, F, B, T };
            D("FunctionalBlock", "LargeBlockFarmPlot", mounts: new[] { B, Bo, F, L, R }).Port(0, 0, 0, Bo).SealCell(0, 0, 0, Bo).PowerIn = 0.02;   // bottom: one full mount point (CubeBlocks_Production.sbc) -> sealed   // no sun needed; water by conveyor
            var alg = D("FunctionalBlock", "LargeBlockAlgaeFarm", 3, 1, 1); alg.CX = 2; alg.Port(2, 0, 0, R).PowerIn = 0.02;  // sun only, outdoors
            D("Assembler", "FoodProcessor").Port(0, 0, 0, T, L, Bo).SealCell(0, 0, 0, Bo).PowerIn = 0.56;   // bottom: one full mount point -> sealed                      // rations and seeds (FoodProcessorRations, FoodProcessorSeeds)
            var asm = D("Assembler", "LargeAssembler", 1, 1, 2, Air.All).Port(0, 0, 1, B).Port(0, 0, 0, T, F, Bo); asm.PowerIn = 0.56;
            var refi = D("Refinery", "LargeRefinery", 2, 4, 2, Air.None, B, F, Bo, T); refi.CX = 1; refi.CZ = 1; refi.Port(1, 0, 1, Bo, R).Port(1, 3, 1, T).Port(0, 0, 1, L); refi.PowerIn = 0.56;
            var box = D("CargoContainer", "LargeBlockLargeContainer", 3, 3, 3); box.SealCell(1, 0, 1, Bo); box.Port(1, 1, 0, F).Port(1, 1, 2, B).Port(0, 1, 1, L).Port(2, 1, 1, R).Port(1, 0, 1, Bo).Port(1, 2, 1, T);   // bottom seal: one mount point over the middle cell only (CubeBlocks_Logistics.sbc)
            var med = D("MedicalRoom", "LargeMedicalRoom", 2, 1, 2, Air.None, T, Bo); med.CZ = 1; med.PowerIn = 0.002; med.Note = "respawn + healing when powered and owned";
            var bat = D("BatteryBlock", "LargeBlockBatteryBlock", air: Air.All); bat.PowerOut = 12; bat.StoredMWh = 3;
            var sol = D("SolarPanel", "LargeBlockSolarPanel", 4, 2, 1, Air.None, R, L, T, Bo, F); sol.PowerOut = 0.16;   // two-sided; 100 m clear line to the sun
            var wind = D("WindTurbine", "LargeBlockWindTurbine", 3, 3, 3, Air.None, Bo); wind.CX = 1; wind.CZ = 1; wind.PowerOut = 0.4;
            D("RadioAntenna", "LargeBlockRadioAntenna", 1, 6, 2, Air.None, Bo).PowerIn = 0.002;
            D("Beacon", "LargeBlockBeacon", 1, 2, 1).PowerIn = 0.01;
            // furniture (CubeBlocks_DecorativePack: DLC "DecorativeBlocks"; owner 2026-11-04: DLC blocks allowed)
            D("CryoChamber", "LargeBlockBed").PowerIn = 0.00003;
            D("CargoContainer", "LargeBlockLockers", mounts: new[] { Bo, F, L, R, T });
            D("Cockpit", "LargeBlockBathroom"); D("Cockpit", "LargeBlockToilet", mounts: new[] { Bo, R });
            D("Kitchen", "LargeBlockKitchen", mounts: new[] { Bo, F, L, R, T });
            D("CubeBlock", "LargeBlockDeskChairless", mounts: new[] { Bo, F, L, R }); D("Cockpit", "LargeBlockDesk", mounts: new[] { Bo, F, L, R });
            D("TextPanel", "LargeLCDPanel", mounts: new[] { Bo, F, L, R, T }).PowerIn = 0.00006;
        }
    }

    /// <summary>Block orientation: local -Z -> Fwd, +Y -> Up, +X -> Fwd x Up (Space Engineers' Base6Directions).</summary>
    public static class Orient
    {
        public static int[] V(Dir d) { switch (d) { case Dir.Forward: return new[] { 0, 0, -1 }; case Dir.Backward: return new[] { 0, 0, 1 }; case Dir.Left: return new[] { -1, 0, 0 }; case Dir.Right: return new[] { 1, 0, 0 }; case Dir.Up: return new[] { 0, 1, 0 }; default: return new[] { 0, -1, 0 }; } }
        public static Dir Of(int[] v) { if (v[2] < 0) return Dir.Forward; if (v[2] > 0) return Dir.Backward; if (v[0] < 0) return Dir.Left; if (v[0] > 0) return Dir.Right; return v[1] > 0 ? Dir.Up : Dir.Down; }
        public static int[] Cross(int[] a, int[] b) { return new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] }; }
        /// <summary>A local vector (block axes) in grid axes.</summary>
        public static int[] T(Dir f, Dir u, int x, int y, int z)
        { var F = V(f); var U = V(u); var R = Cross(F, U); return new[] { x * R[0] + y * U[0] - z * F[0], x * R[1] + y * U[1] - z * F[1], x * R[2] + y * U[2] - z * F[2] }; }
        public static int[] FaceV(Face fc) { switch (fc) { case Face.Front: return new[] { 0, 0, -1 }; case Face.Back: return new[] { 0, 0, 1 }; case Face.Left: return new[] { -1, 0, 0 }; case Face.Right: return new[] { 1, 0, 0 }; case Face.Top: return new[] { 0, 1, 0 }; default: return new[] { 0, -1, 0 }; } }
        public static int[] FaceIn(Dir f, Dir u, Face fc) { var v = FaceV(fc); return T(f, u, v[0], v[1], v[2]); }
        /// <summary>The orientation (Up kept up) whose Right (+X) face points along n: a flat window's pane facing n.</summary>
        public static Dir[] PaneOut(int[] n) { foreach (var o in All()) { if (o[1] != Dir.Up) continue; var v = FaceIn(o[0], o[1], Face.Right); if (v[0] == n[0] && v[1] == n[1] && v[2] == n[2]) return o; } return null; }
        public static IEnumerable<Dir[]> All()
        {
            foreach (Dir f in Enum.GetValues(typeof(Dir))) foreach (Dir u in Enum.GetValues(typeof(Dir)))
            { var a = V(f); var b = V(u); if (a[0] * b[0] + a[1] * b[1] + a[2] * b[2] != 0) continue; yield return new[] { f, u }; }
        }
    }
}
