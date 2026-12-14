using System;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace HopelessCavernsMod
{
    /// <summary>One explicit, named change the owner made to a cave parameter.</summary>
    public sealed class CaveKnob
    {
        [XmlAttribute] public string Name = "";
        [XmlAttribute] public float Value;
        public CaveKnob() { }
        public CaveKnob(string n, float v) { Name = n; Value = v; }
    }

    /// <summary>
    /// *** NAME -> FIELD WITHOUT REFLECTION, AND A COPY THAT IS NOT MemberwiseClone. ***
    ///
    /// Both exist because of one defect. `ApplyPlanetTuning` called
    /// `LiveConfig.ApplyFor(Params, gen)` where `Params` IS the object the world config was
    /// deserialised into -- the same reference, not a copy -- so a planet preset overwrote the
    /// saved values in place, and `/caverns save` then wrote the preset back into
    /// `HopelessCaverns.xml`. Anything the owner put in that file was eaten on first approach to
    /// a planet. Worse: once a number is IN the file, the file wins over every later change to
    /// the code defaults, which is exactly how his tuned look sat hidden behind source defaults
    /// for a week.
    ///
    /// So the base comes from code, the planet preset is applied to a COPY, and the owner's own
    /// changes are a short explicit list applied LAST: defaults -> preset -> overrides.
    ///
    /// REFLECTION IS NOT WHITELISTED, so the mapping is a switch, generated from the field list
    /// of `CaveParams` -- the only honest way to keep this many fields in step.
    ///
    /// `MemberwiseClone` IS NOT USED, though `CaveParams.Copy()` offers it. Whether the IL
    /// checker admits it is a PREDICTION until it is read out of `AllowDefaultNamespaces`, and
    /// the two existing wrappers are never called anywhere, so the running mod does not prove it
    /// either. An explicit copy costs nothing and cannot be refused.
    /// </summary>
    public static class CaveKnobs
    {
        /// <summary>Set one parameter by name. False if there is no such parameter.</summary>
        public static bool TrySet(CaveParams p, string name, float v)
        {
            if (p == null || string.IsNullOrEmpty(name)) return false;
            switch (name)
            {
                case "TreeGuard": p.TreeGuard = v != 0f; return true;
                case "Avens": p.Avens = v; return true;
                case "BranchCell": p.BranchCell = v; return true;
                case "BranchCore": p.BranchCore = v; return true;
                case "BranchGrow": p.BranchGrow = v; return true;
                case "BranchJitter": p.BranchJitter = v; return true;
                case "BranchMeander": p.BranchMeander = v; return true;
                case "BranchRadius": p.BranchRadius = v; return true;
                case "BranchRooms": p.BranchRooms = v; return true;
                case "BranchSpacing": p.BranchSpacing = v; return true;
                case "BranchTop": p.BranchTop = v; return true;
                case "BranchWall": p.BranchWall = v; return true;
                case "Branchwork": p.Branchwork = v; return true;
                case "Canyons": p.Canyons = v; return true;
                case "Chambers": p.Chambers = v; return true;
                case "DepthMetres": p.DepthMetres = v; return true;
                case "FloorLift": p.FloorLift = v; return true;
                case "JointDepth": p.JointDepth = v; return true;
                case "Joints": p.Joints = v; return true;
                case "LampBrightness": p.LampBrightness = v; return true;
                case "LampCone": p.LampCone = v; return true;
                case "LampGlow": p.LampGlow = v; return true;
                case "LampRange": p.LampRange = v; return true;
                case "Layering": p.Layering = v; return true;
                case "MaxWallShift": p.MaxWallShift = v; return true;
                case "MinHeadroomM": p.MinHeadroomM = v; return true;
                case "Mouths": p.Mouths = v; return true;
                case "Ore": p.Ore = v; return true;
                case "OreBand": p.OreBand = v; return true;
                case "OreDepth": p.OreDepth = v; return true;
                case "OreRadius": p.OreRadius = v; return true;
                case "OreSpacing": p.OreSpacing = v; return true;
                case "PitDepth": p.PitDepth = v; return true;
                case "Pits": p.Pits = v; return true;
                case "Pockets": p.Pockets = v; return true;
                case "FloorRelief": p.FloorRelief = v; return true;
                case "FloorSediment": p.FloorSediment = v; return true;
                case "FloorClutter": p.FloorClutter = v; return true;
                case "FloorProbeM": p.FloorProbeM = v; return true;
                case "SpeleothemFloor": p.SpeleothemFloor = v; return true;
                case "Regions": p.Regions = v; return true;
                case "RoomLayers": p.RoomLayers = v; return true;
                case "Rough": p.Rough = v; return true;
                case "Round": p.Round = v; return true;
                case "Rubble": p.Rubble = v; return true;
                case "Scale": p.Scale = v; return true;
                case "ScaleCeil": p.ScaleCeil = v; return true;
                case "ScaleFloor": p.ScaleFloor = v; return true;
                case "ScaleRadius": p.ScaleRadius = v; return true;
                case "Seal": p.Seal = v; return true;
                case "Soft": p.Soft = v; return true;
                case "SpeleothemLength": p.SpeleothemLength = v; return true;
                case "Speleothems": p.Speleothems = v; return true;
                case "Strata": p.Strata = v; return true;
                case "StrataPeriod": p.StrataPeriod = v; return true;
                case "Taper": p.Taper = v; return true;
                case "Thin": p.Thin = v; return true;
                case "TraverseBore": p.TraverseBore = v; return true;
                case "TraverseHalo": p.TraverseHalo = v; return true;
                case "TraverseWall": p.TraverseWall = v; return true;
                case "TreeGuardProbe": p.TreeGuardProbe = v; return true;
                case "TrunkLink": p.TrunkLink = v; return true;
                case "VineDaylightM": p.VineDaylightM = v; return true;
                case "VineLength": p.VineLength = v; return true;
                case "Vines": p.Vines = v; return true;
                case "WallPaint": p.WallPaint = v; return true;
                case "WallStepM": p.WallStepM = v; return true;
                case "WaterTable": p.WaterTable = v; return true;
                case "Width": p.Width = v; return true;
                case "WidthVar": p.WidthVar = v; return true;
                case "Wobble": p.Wobble = v; return true;
                case "BranchBend": p.BranchBend = (int)Math.Round((double)v); return true;
                case "BranchFactor": p.BranchFactor = (int)Math.Round((double)v); return true;
                case "BranchHorizons": p.BranchHorizons = (int)Math.Round((double)v); return true;
                case "BranchLevelDrop": p.BranchLevelDrop = (int)Math.Round((double)v); return true;
                case "BranchLevels": p.BranchLevels = (int)Math.Round((double)v); return true;
                case "MaxCarveLevel": p.MaxCarveLevel = (int)Math.Round((double)v); return true;
                case "MaxLod": p.MaxLod = (int)Math.Round((double)v); return true;
                case "SeedOffset": p.SeedOffset = (int)Math.Round((double)v); return true;
                case "Traverses": p.Traverses = (int)Math.Round((double)v); return true;
                default: return false;
            }
        }

        /// <summary>Read one parameter by name, as a float. False if there is no such parameter.</summary>
        public static bool TryGet(CaveParams p, string name, out float v)
        {
            v = 0f;
            if (p == null || string.IsNullOrEmpty(name)) return false;
            switch (name)
            {
                case "TreeGuard": v = (p.TreeGuard ? 1f : 0f); return true;
                case "Avens": v = p.Avens; return true;
                case "BranchCell": v = p.BranchCell; return true;
                case "BranchCore": v = p.BranchCore; return true;
                case "BranchGrow": v = p.BranchGrow; return true;
                case "BranchJitter": v = p.BranchJitter; return true;
                case "BranchMeander": v = p.BranchMeander; return true;
                case "BranchRadius": v = p.BranchRadius; return true;
                case "BranchRooms": v = p.BranchRooms; return true;
                case "BranchSpacing": v = p.BranchSpacing; return true;
                case "BranchTop": v = p.BranchTop; return true;
                case "BranchWall": v = p.BranchWall; return true;
                case "Branchwork": v = p.Branchwork; return true;
                case "Canyons": v = p.Canyons; return true;
                case "Chambers": v = p.Chambers; return true;
                case "DepthMetres": v = p.DepthMetres; return true;
                case "FloorLift": v = p.FloorLift; return true;
                case "JointDepth": v = p.JointDepth; return true;
                case "Joints": v = p.Joints; return true;
                case "LampBrightness": v = p.LampBrightness; return true;
                case "LampCone": v = p.LampCone; return true;
                case "LampGlow": v = p.LampGlow; return true;
                case "LampRange": v = p.LampRange; return true;
                case "Layering": v = p.Layering; return true;
                case "MaxWallShift": v = p.MaxWallShift; return true;
                case "MinHeadroomM": v = p.MinHeadroomM; return true;
                case "Mouths": v = p.Mouths; return true;
                case "Ore": v = p.Ore; return true;
                case "OreBand": v = p.OreBand; return true;
                case "OreDepth": v = p.OreDepth; return true;
                case "OreRadius": v = p.OreRadius; return true;
                case "OreSpacing": v = p.OreSpacing; return true;
                case "PitDepth": v = p.PitDepth; return true;
                case "Pits": v = p.Pits; return true;
                case "Pockets": v = p.Pockets; return true;
                case "FloorRelief": v = p.FloorRelief; return true;
                case "FloorSediment": v = p.FloorSediment; return true;
                case "FloorClutter": v = p.FloorClutter; return true;
                case "FloorProbeM": v = p.FloorProbeM; return true;
                case "SpeleothemFloor": v = p.SpeleothemFloor; return true;
                case "Regions": v = p.Regions; return true;
                case "RoomLayers": v = p.RoomLayers; return true;
                case "Rough": v = p.Rough; return true;
                case "Round": v = p.Round; return true;
                case "Rubble": v = p.Rubble; return true;
                case "Scale": v = p.Scale; return true;
                case "ScaleCeil": v = p.ScaleCeil; return true;
                case "ScaleFloor": v = p.ScaleFloor; return true;
                case "ScaleRadius": v = p.ScaleRadius; return true;
                case "Seal": v = p.Seal; return true;
                case "Soft": v = p.Soft; return true;
                case "SpeleothemLength": v = p.SpeleothemLength; return true;
                case "Speleothems": v = p.Speleothems; return true;
                case "Strata": v = p.Strata; return true;
                case "StrataPeriod": v = p.StrataPeriod; return true;
                case "Taper": v = p.Taper; return true;
                case "Thin": v = p.Thin; return true;
                case "TraverseBore": v = p.TraverseBore; return true;
                case "TraverseHalo": v = p.TraverseHalo; return true;
                case "TraverseWall": v = p.TraverseWall; return true;
                case "TreeGuardProbe": v = p.TreeGuardProbe; return true;
                case "TrunkLink": v = p.TrunkLink; return true;
                case "VineDaylightM": v = p.VineDaylightM; return true;
                case "VineLength": v = p.VineLength; return true;
                case "Vines": v = p.Vines; return true;
                case "WallPaint": v = p.WallPaint; return true;
                case "WallStepM": v = p.WallStepM; return true;
                case "WaterTable": v = p.WaterTable; return true;
                case "Width": v = p.Width; return true;
                case "WidthVar": v = p.WidthVar; return true;
                case "Wobble": v = p.Wobble; return true;
                case "BranchBend": v = (float)p.BranchBend; return true;
                case "BranchFactor": v = (float)p.BranchFactor; return true;
                case "BranchHorizons": v = (float)p.BranchHorizons; return true;
                case "BranchLevelDrop": v = (float)p.BranchLevelDrop; return true;
                case "BranchLevels": v = (float)p.BranchLevels; return true;
                case "MaxCarveLevel": v = (float)p.MaxCarveLevel; return true;
                case "MaxLod": v = (float)p.MaxLod; return true;
                case "SeedOffset": v = (float)p.SeedOffset; return true;
                case "Traverses": v = (float)p.Traverses; return true;
                default: return false;
            }
        }

        /// <summary>Field-by-field copy: every numeric field, then the material names.</summary>
        public static CaveParams CopyOf(CaveParams src)
        {
            if (src == null) return null;
            var dst = new CaveParams();
            dst.TreeGuard = src.TreeGuard;
            dst.Avens = src.Avens;
            dst.BranchCell = src.BranchCell;
            dst.BranchCore = src.BranchCore;
            dst.BranchGrow = src.BranchGrow;
            dst.BranchJitter = src.BranchJitter;
            dst.BranchMeander = src.BranchMeander;
            dst.BranchRadius = src.BranchRadius;
            dst.BranchRooms = src.BranchRooms;
            dst.BranchSpacing = src.BranchSpacing;
            dst.BranchTop = src.BranchTop;
            dst.BranchWall = src.BranchWall;
            dst.Branchwork = src.Branchwork;
            dst.Canyons = src.Canyons;
            dst.Chambers = src.Chambers;
            dst.DepthMetres = src.DepthMetres;
            dst.FloorLift = src.FloorLift;
            dst.JointDepth = src.JointDepth;
            dst.Joints = src.Joints;
            dst.LampBrightness = src.LampBrightness;
            dst.LampCone = src.LampCone;
            dst.LampGlow = src.LampGlow;
            dst.LampRange = src.LampRange;
            dst.Layering = src.Layering;
            dst.MaxWallShift = src.MaxWallShift;
            dst.MinHeadroomM = src.MinHeadroomM;
            dst.Mouths = src.Mouths;
            dst.Ore = src.Ore;
            dst.OreBand = src.OreBand;
            dst.OreDepth = src.OreDepth;
            dst.OreRadius = src.OreRadius;
            dst.OreSpacing = src.OreSpacing;
            dst.PitDepth = src.PitDepth;
            dst.Pits = src.Pits;
            dst.Pockets = src.Pockets;
            dst.FloorRelief = src.FloorRelief;
            dst.FloorSediment = src.FloorSediment;
            dst.FloorClutter = src.FloorClutter;
            dst.FloorProbeM = src.FloorProbeM;
            dst.SpeleothemFloor = src.SpeleothemFloor;
            dst.Regions = src.Regions;
            dst.RoomLayers = src.RoomLayers;
            dst.Rough = src.Rough;
            dst.Round = src.Round;
            dst.Rubble = src.Rubble;
            dst.Scale = src.Scale;
            dst.ScaleCeil = src.ScaleCeil;
            dst.ScaleFloor = src.ScaleFloor;
            dst.ScaleRadius = src.ScaleRadius;
            dst.Seal = src.Seal;
            dst.Soft = src.Soft;
            dst.SpeleothemLength = src.SpeleothemLength;
            dst.Speleothems = src.Speleothems;
            dst.Strata = src.Strata;
            dst.StrataPeriod = src.StrataPeriod;
            dst.Taper = src.Taper;
            dst.Thin = src.Thin;
            dst.TraverseBore = src.TraverseBore;
            dst.TraverseHalo = src.TraverseHalo;
            dst.TraverseWall = src.TraverseWall;
            dst.TreeGuardProbe = src.TreeGuardProbe;
            dst.TrunkLink = src.TrunkLink;
            dst.VineDaylightM = src.VineDaylightM;
            dst.VineLength = src.VineLength;
            dst.Vines = src.Vines;
            dst.WallPaint = src.WallPaint;
            dst.WallStepM = src.WallStepM;
            dst.WaterTable = src.WaterTable;
            dst.Width = src.Width;
            dst.WidthVar = src.WidthVar;
            dst.Wobble = src.Wobble;
            dst.BranchBend = src.BranchBend;
            dst.BranchFactor = src.BranchFactor;
            dst.BranchHorizons = src.BranchHorizons;
            dst.BranchLevelDrop = src.BranchLevelDrop;
            dst.BranchLevels = src.BranchLevels;
            dst.MaxCarveLevel = src.MaxCarveLevel;
            dst.MaxLod = src.MaxLod;
            dst.SeedOffset = src.SeedOffset;
            dst.Traverses = src.Traverses;
            dst.TreeGuardMaterial = src.TreeGuardMaterial;
            dst.OreSubtype = src.OreSubtype;
            dst.WallMaterial = src.WallMaterial;
            dst.VineMaterial = src.VineMaterial;
            return dst;
        }

        /// <summary>
        /// Apply a list of named overrides, and SAY which names were not understood. A misspelled
        /// knob that silently does nothing is the failure this return value exists to stop --
        /// "a config applier that is empty is worse than one that does not exist".
        /// </summary>
        public static string Apply(CaveParams p, List<CaveKnob> list)
        {
            if (p == null || list == null || list.Count == 0) return "overrides: none";
            int ok = 0;
            string bad = null;
            for (int i = 0; i < list.Count; i++)
            {
                var k = list[i];
                if (k == null) continue;
                if (TrySet(p, k.Name, k.Value)) ok++;
                else bad = (bad == null ? k.Name : bad + ", " + k.Name);
            }
            return "overrides: " + ok + " applied"
                 + (bad == null ? "" : "  *** UNKNOWN AND IGNORED: " + bad + " ***");
        }

        /// <summary>Record or replace one override, so the file keeps one entry per knob.</summary>
        public static void Record(List<CaveKnob> list, string name, float v)
        {
            if (list == null || string.IsNullOrEmpty(name)) return;
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && list[i].Name == name) { list[i].Value = v; return; }
            list.Add(new CaveKnob(name, v));
        }

        /// <summary>Every settable parameter name. Used by the knob test and by `/caverns dump`.</summary>
        public static string[] Names
        {
            get
            {
                return new string[] {
                    "TreeGuard",
                    "Avens",
                    "BranchCell",
                    "BranchCore",
                    "BranchGrow",
                    "BranchJitter",
                    "BranchMeander",
                    "BranchRadius",
                    "BranchRooms",
                    "BranchSpacing",
                    "BranchTop",
                    "BranchWall",
                    "Branchwork",
                    "Canyons",
                    "Chambers",
                    "DepthMetres",
                    "FloorLift",
                    "JointDepth",
                    "Joints",
                    "LampBrightness",
                    "LampCone",
                    "LampGlow",
                    "LampRange",
                    "Layering",
                    "MaxWallShift",
                    "MinHeadroomM",
                    "Mouths",
                    "Ore",
                    "OreBand",
                    "OreDepth",
                    "OreRadius",
                    "OreSpacing",
                    "PitDepth",
                    "Pits",
                    "Pockets",
                    "FloorRelief",
                    "FloorSediment",
                    "FloorClutter",
                    "FloorProbeM",
                    "SpeleothemFloor",
                    "Regions",
                    "RoomLayers",
                    "Rough",
                    "Round",
                    "Rubble",
                    "Scale",
                    "ScaleCeil",
                    "ScaleFloor",
                    "ScaleRadius",
                    "Seal",
                    "Soft",
                    "SpeleothemLength",
                    "Speleothems",
                    "Strata",
                    "StrataPeriod",
                    "Taper",
                    "Thin",
                    "TraverseBore",
                    "TraverseHalo",
                    "TraverseWall",
                    "TreeGuardProbe",
                    "TrunkLink",
                    "VineDaylightM",
                    "VineLength",
                    "Vines",
                    "WallPaint",
                    "WallStepM",
                    "WaterTable",
                    "Width",
                    "WidthVar",
                    "Wobble",
                    "BranchBend",
                    "BranchFactor",
                    "BranchHorizons",
                    "BranchLevelDrop",
                    "BranchLevels",
                    "MaxCarveLevel",
                    "MaxLod",
                    "SeedOffset",
                    "Traverses",
                };
            }
        }
    }
}
