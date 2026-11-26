using System;
using System.Collections.Generic;
using System.Linq;
using LudeonTK;
using RimWorld;
using UnityEngine;
using Verse;

namespace OMWMulletOver
{    
    public static class MulletOverDebugActions
    {
        [DebugAction("Mull It Over", "MulletOver - Spawn pawns on the edge of breaking down", requiresIdeology = true, actionType = DebugActionType.ToolMap, allowedGameStates = AllowedGameStates.PlayingOnMap)]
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
            if (!clickCell.InBounds(map) || !TryFindTestStationCells(map, clickCell, profile.breakDefs.Count, out List<IntVec3> stationCells))
            {
                Messages.Message("OMW_MulletOver_DebugSetupNoStations".Translate(), MessageTypeDefOf.RejectInput);
                return;
            }
            if (!TryFindDyeCells(map, clickCell, stationCells, out List<IntVec3> dyeCells))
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
                IntVec3 stationCell = stationCells[i];
                Building station = (Building)ThingMaker.MakeThing(ThingDefOf.StylingStation, GenStuff.DefaultStuffFor(ThingDefOf.StylingStation));
                station.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(station, stationCell, map, Rot4.North, WipeMode.Vanish);
                IntVec3 interactionCell = stationCell + ThingDefOf.StylingStation.interactionCellOffset.RotatedBy(Rot4.North);
                Pawn pawn = testPawns[i];
                GenSpawn.Spawn(pawn, interactionCell, map, WipeMode.Vanish);
                if (pawn.needs?.mood != null && def.intensity != MentalBreakIntensity.None)
                    pawn.needs.mood.CurLevel = Mathf.Max(0f, pawn.mindState.mentalBreaker.MentalBreakThresholdFor(def.intensity) - 0.001f);
                if (station == null || !def.Worker.BreakCanOccur(pawn))
                    Log.Warning("[OMW] Test pawn could not pass BreakCanOccur after spawn for " + def.defName + ".");
            }
            SpawnFullDyeStacks(map, dyeCells);
            scheduler.Schedule(testPawns, profile.breakDefs, Find.TickManager.TicksGame + 300);
            Messages.Message("OMW_MulletOver_DebugSetupSuccess".Translate(testPawns.Count), MessageTypeDefOf.PositiveEvent);
        }

        private static bool TryFindTestStationCells(Map map, IntVec3 center, int count, out List<IntVec3> result)
        {
            result = new List<IntVec3>();
            List<CellRect> occupiedRects = new List<CellRect>();
            HashSet<IntVec3> interactions = new HashSet<IntVec3>();
            ThingDef stationDef = ThingDefOf.StylingStation;
            float radius = Mathf.Min(Mathf.Sqrt(map.Size.x * map.Size.x + map.Size.z * map.Size.z), GenRadial.MaxRadialPatternRadius - 0.01f);
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, radius, useCenter: true))
            {
                if (!cell.InBounds(map) || !GenSpawn.CanSpawnAt(stationDef, cell, map, Rot4.North, canWipeEdifices: false)) continue;
                IntVec3 interaction = cell + stationDef.interactionCellOffset.RotatedBy(Rot4.North);
                if (!interaction.InBounds(map) || !interaction.Walkable(map) || interaction.GetThingList(map).Count != 0 || interactions.Contains(interaction)) continue;
                CellRect occupied = GenAdj.OccupiedRect(cell, Rot4.North, stationDef.size);
                if (occupiedRects.Any(existing => existing.Any(occupied.Contains) || existing.Contains(interaction)) || occupied.Any(interactions.Contains)) continue;
                result.Add(cell);
                occupiedRects.Add(occupied);
                interactions.Add(interaction);
                if (result.Count == count) return true;
            }
            result.Clear();
            return false;
        }

        private static bool TryFindDyeCells(Map map, IntVec3 center, List<IntVec3> stationCells, out List<IntVec3> dyeCells)
        {
            dyeCells = new List<IntVec3>();
            ThingDef stationDef = ThingDefOf.StylingStation;
            List<CellRect> stationRects = stationCells.Select(c => GenAdj.OccupiedRect(c, Rot4.North, stationDef.size)).ToList();
            HashSet<IntVec3> interactionCells = stationCells.Select(c => c + stationDef.interactionCellOffset.RotatedBy(Rot4.North)).ToHashSet();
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

        [DebugAction("Mull It Over", "Mullet Over Minor", actionType = DebugActionType.ToolMapForPawns, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void MulletOverMinor(Pawn pawn) => MulletOverLogic.TryBeginHaircut(pawn, MulletOverIntensity.Minor);

        [DebugAction("Mull It Over", "Mullet Over Major", actionType = DebugActionType.ToolMapForPawns, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void MulletOverMajor(Pawn pawn) => MulletOverLogic.TryBeginHaircut(pawn, MulletOverIntensity.Major);

        [DebugAction("Mull It Over", "Mullet Over Extreme", actionType = DebugActionType.ToolMapForPawns, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void MulletOverExtreme(Pawn pawn) => MulletOverLogic.TryBeginHaircut(pawn, MulletOverIntensity.Extreme);
    }
}