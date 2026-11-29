using System;
using System.Collections.Generic;
using System.Linq;
using LudeonTK;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace OMWMulletOver
{    
    public static class MulletOverDebugActions
    {
        private readonly struct StationPlacement
        {
            public readonly ThingDef Def;
            public readonly IntVec3 Cell;

            public StationPlacement(ThingDef def, IntVec3 cell)
            {
                Def = def;
                Cell = cell;
            }
        }

        [DebugAction("MulletOver", requiresIdeology = true, actionType = DebugActionType.ToolMap, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static DebugActionNode SpawnBreakdownTestAction() => new DebugActionNode(
            "T: MulletOver - Spawn pawns on the edge of breaking down", DebugActionType.ToolMap, SpawnBreakdownTest)
        {
            labelGetter = () => "T: " + "OMW_MulletOver_DebugSpawnBreakdownAction".Translate()
        };

        private static void SpawnBreakdownTest()
        {
            Map map = Find.CurrentMap;
            if (map == null)
            {
                Messages.Message("OMW_MulletOver_DebugSetupNoMap".Translate(), MessageTypeDefOf.RejectInput);
                return;
            }
            MulletOverBaselineProfile profile = MulletOverBaselineBreaks.ForMap(map);
            if (profile == null || profile.breakDefs.Count == 0)
            {
                Messages.Message("OMW_MulletOver_DebugSetupNoEligibleBreaks".Translate(), MessageTypeDefOf.RejectInput);
                return;
            }
            IntVec3 clickCell = UI.MouseCell();
            List<ThingDef> stationDefs = MulletOverLogic.SupportedStylingStationDefs();
            if (!clickCell.InBounds(map) || !TryFindTestStationCells(map, clickCell, stationDefs, profile.breakDefs.Count, out List<StationPlacement> stationPlacements))
            {
                Messages.Message("OMW_MulletOver_DebugSetupNoStations".Translate(), MessageTypeDefOf.RejectInput);
                return;
            }
            if (!TryFindDyeCells(map, clickCell, stationPlacements, out List<IntVec3> dyeCells))
            {
                Messages.Message("OMW_MulletOver_DebugSetupNoDyeCells".Translate(), MessageTypeDefOf.RejectInput);
                return;
            }
            MulletOverScheduledBreaks scheduler = Current.Game.GetComponent<MulletOverScheduledBreaks>();
            if (scheduler == null)
            {
                Messages.Message("OMW_MulletOver_DebugSetupFailed".Translate(), MessageTypeDefOf.RejectInput);
                return;
            }
            List<Pawn> testPawns = new List<Pawn>();
            try
            {
                foreach (MentalBreakDef def in profile.breakDefs)
                {
                    PawnGenerationRequest request = new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
                        tile: map.Tile, forceGenerateNewPawn: true, developmentalStages: DevelopmentalStage.Adult,
                        fixedIdeo: profile.ideo, forcedXenotype: profile.xenotype);
                    Pawn pawn = PawnGenerator.GeneratePawn(request);
                    testPawns.Add(pawn);
                    MulletOverBaselineBreaks.ApplyBaselineProfile(pawn, profile);
                    string displayName = def.LabelCap.ToString();
                    if (string.IsNullOrWhiteSpace(displayName)) displayName = def.defName;
                    pawn.Name = new NameTriple(displayName, displayName, displayName);
                }
            }
            catch (Exception ex)
            {
                foreach (Pawn pawn in testPawns) DestroyUnspawnedPawn(pawn);
                Log.Error("[OMW] Failed to generate breakdown test pawns: " + ex);
                Messages.Message("OMW_MulletOver_DebugSetupFailed".Translate(), MessageTypeDefOf.RejectInput);
                return;
            }

            for (int i = 0; i < profile.breakDefs.Count; i++)
            {
                MentalBreakDef def = profile.breakDefs[i];
                StationPlacement placement = stationPlacements[i];
                Thing stationThing = placement.Def.MadeFromStuff
                    ? ThingMaker.MakeThing(placement.Def, GenStuff.DefaultStuffFor(placement.Def))
                    : ThingMaker.MakeThing(placement.Def);
                Building station = (Building)stationThing;
                station.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(station, placement.Cell, map, Rot4.North, WipeMode.Vanish);
                IntVec3 interactionCell = placement.Cell + placement.Def.interactionCellOffset.RotatedBy(Rot4.North);
                Pawn pawn = testPawns[i];
                GenSpawn.Spawn(pawn, interactionCell, map, WipeMode.Vanish);
                if (pawn.needs?.mood != null && def.intensity != MentalBreakIntensity.None)
                    pawn.needs.mood.CurLevel = Mathf.Max(0f, pawn.mindState.mentalBreaker.MentalBreakThresholdFor(def.intensity) - 0.001f);
                if (def.defName == "TargetedTantrum") TrySpawnTantrumTarget(pawn);
                if (station == null || !def.Worker.BreakCanOccur(pawn))
                    Log.Warning("[OMW] Test pawn could not pass BreakCanOccur after spawn for " + def.defName + ".");
            }
            SpawnFullDyeStacks(map, dyeCells);
            scheduler.Schedule(testPawns, profile.breakDefs, Find.TickManager.TicksGame + 300);
            Messages.Message("OMW_MulletOver_DebugSetupSuccess".Translate(testPawns.Count), MessageTypeDefOf.PositiveEvent);
        }

        private static bool TryFindTestStationCells(Map map, IntVec3 center, List<ThingDef> stationDefs, int count, out List<StationPlacement> result)
        {
            result = new List<StationPlacement>();
            if (stationDefs.NullOrEmpty()) return false;
            List<CellRect> occupiedRects = new List<CellRect>();
            HashSet<IntVec3> interactions = new HashSet<IntVec3>();
            float radius = Mathf.Min(Mathf.Sqrt(map.Size.x * map.Size.x + map.Size.z * map.Size.z), GenRadial.MaxRadialPatternRadius - 0.01f);
            for (int i = 0; i < count; i++)
            {
                ThingDef stationDef = stationDefs[i % stationDefs.Count];
                bool placed = false;
                foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, radius, useCenter: true))
                {
                    if (!cell.InBounds(map) || !GenSpawn.CanSpawnAt(stationDef, cell, map, Rot4.North, canWipeEdifices: false)) continue;
                    IntVec3 interaction = cell + stationDef.interactionCellOffset.RotatedBy(Rot4.North);
                    if (!interaction.InBounds(map) || !interaction.Walkable(map) || interaction.GetThingList(map).Count != 0 || interactions.Contains(interaction)) continue;
                    CellRect occupied = GenAdj.OccupiedRect(cell, Rot4.North, stationDef.size);
                    if (occupiedRects.Any(existing => existing.Any(occupied.Contains) || existing.Contains(interaction)) || occupied.Any(interactions.Contains)) continue;
                    result.Add(new StationPlacement(stationDef, cell));
                    occupiedRects.Add(occupied);
                    interactions.Add(interaction);
                    placed = true;
                    break;
                }
                if (!placed)
                {
                    result.Clear();
                    return false;
                }
            }
            return true;
        }

        private static bool TryFindDyeCells(Map map, IntVec3 center, List<StationPlacement> stations, out List<IntVec3> dyeCells)
        {
            dyeCells = new List<IntVec3>();
            List<CellRect> stationRects = stations.Select(s => GenAdj.OccupiedRect(s.Cell, Rot4.North, s.Def.size)).ToList();
            HashSet<IntVec3> interactionCells = stations.Select(s => s.Cell + s.Def.interactionCellOffset.RotatedBy(Rot4.North)).ToHashSet();
            float radius = Mathf.Min(Mathf.Sqrt(map.Size.x * map.Size.x + map.Size.z * map.Size.z), GenRadial.MaxRadialPatternRadius - 0.01f);
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, radius, useCenter: true))
            {
                if (!cell.InBounds(map) || !cell.Walkable(map) || cell.GetThingList(map).Count != 0 || interactionCells.Contains(cell)) continue;
                if (stationRects.Any(rect => rect.Contains(cell))) continue;
                dyeCells.Add(cell);
                if (dyeCells.Count == 3) return true;
            }
            dyeCells.Clear();
            return false;
        }

        private static bool TrySpawnTantrumTarget(Pawn pawn)
        {
            Thing gold = ThingMaker.MakeThing(ThingDefOf.Gold);
            float valuePerUnit = gold.def.BaseMarketValue;
            if (valuePerUnit <= 0f)
            {
                gold.Destroy();
                return false;
            }
            gold.stackCount = Mathf.CeilToInt(301f / valuePerUnit);
            if (gold.stackCount > gold.def.stackLimit)
            {
                gold.Destroy();
                return false;
            }
            float radius = Mathf.Min(5f, GenRadial.MaxRadialPatternRadius - 0.01f);
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(pawn.Position, radius, useCenter: false))
            {
                if (!cell.InBounds(pawn.Map) || !cell.Walkable(pawn.Map) || cell.GetThingList(pawn.Map).Count != 0
                    || !pawn.CanReach(cell, PathEndMode.OnCell, Danger.Deadly))
                    continue;
                GenSpawn.Spawn(gold, cell, pawn.Map, WipeMode.Vanish);
                gold.SetForbidden(true, warnOnFail: false);
                return true;
            }
            gold.Destroy();
            return false;
        }

        private static void SpawnFullDyeStacks(Map map, List<IntVec3> cells)
        {
            foreach (IntVec3 cell in cells)
            {
                Thing dye = ThingMaker.MakeThing(ThingDefOf.Dye);
                dye.stackCount = dye.def.stackLimit;
                GenSpawn.Spawn(dye, cell, map, WipeMode.Vanish);
            }
        }

        private static void DestroyUnspawnedPawn(Pawn pawn)
        {
            if (pawn == null) return;
            if (pawn.Spawned) pawn.DeSpawn();
            if (Find.WorldPawns.Contains(pawn)) Find.WorldPawns.RemovePawn(pawn);
            pawn.Destroy();
        }

        [DebugAction("MulletOver", actionType = DebugActionType.ToolMapForPawns, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static DebugActionNode MulletOverMinorAction() => new DebugActionNode(
            "T: MulletOver Minor", DebugActionType.ToolMapForPawns, pawnAction: MulletOverMinor)
        {
            labelGetter = () => "T: " + "OMW_MulletOver_DebugMulletOverMinorAction".Translate()
        };

        private static void MulletOverMinor(Pawn pawn) => MulletOverLogic.TryBeginHaircut(pawn, MulletOverIntensity.Minor);

        [DebugAction("MulletOver", actionType = DebugActionType.ToolMapForPawns, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static DebugActionNode MulletOverMajorAction() => new DebugActionNode(
            "T: MulletOver Major", DebugActionType.ToolMapForPawns, pawnAction: MulletOverMajor)
        {
            labelGetter = () => "T: " + "OMW_MulletOver_DebugMulletOverMajorAction".Translate()
        };

        private static void MulletOverMajor(Pawn pawn) => MulletOverLogic.TryBeginHaircut(pawn, MulletOverIntensity.Major);

        [DebugAction("MulletOver", actionType = DebugActionType.ToolMapForPawns, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static DebugActionNode MulletOverExtremeAction() => new DebugActionNode(
            "T: MulletOver Extreme", DebugActionType.ToolMapForPawns, pawnAction: MulletOverExtreme)
        {
            labelGetter = () => "T: " + "OMW_MulletOver_DebugMulletOverExtremeAction".Translate()
        };

        private static void MulletOverExtreme(Pawn pawn) => MulletOverLogic.TryBeginHaircut(pawn, MulletOverIntensity.Extreme);
    }
}