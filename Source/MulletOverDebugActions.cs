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
            if (!TryFindDebugStorageAndPrisonAreas(map, clickCell, stationPlacements,
                out CellRect dyeArea, out CellRect foodArea, out CellRect prisonInterior))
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
                    if (def.defName == "Rebellion" && pawn.guest != null)
                        pawn.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Slave);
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

            SpawnDyeStockpile(map, dyeArea);
            SpawnFoodStockpile(map, foodArea);
            SpawnPrisonAndPrisoner(map, prisonInterior, profile);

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
                if (def.defName == "Rebellion" && !TrySpawnRebellionSupportPawn(map, pawn, profile))
                    Log.Warning("[OMW] Could not spawn a nearby slave to support the Rebellion debug test.");
                if (station == null || !def.Worker.BreakCanOccur(pawn))
                    Log.Warning("[OMW] Test pawn could not pass BreakCanOccur after spawn for " + def.defName + ".");
            }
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

        private static bool TryFindDebugStorageAndPrisonAreas(Map map, IntVec3 center, List<StationPlacement> stations,
            out CellRect dyeArea, out CellRect foodArea, out CellRect prisonInterior)
        {
            dyeArea = default;
            foodArea = default;
            prisonInterior = default;
            List<CellRect> stationRects = stations.Select(s => GenAdj.OccupiedRect(s.Cell, Rot4.North, s.Def.size)).ToList();
            HashSet<IntVec3> interactionCells = stations.Select(s => s.Cell + s.Def.interactionCellOffset.RotatedBy(Rot4.North)).ToHashSet();
            List<CellRect> reserved = new List<CellRect>();
            if (!TryFindEmptyArea(map, center, 3, 1, stationRects, interactionCells, reserved, 0, out dyeArea))
                return false;
            reserved.Add(dyeArea);
            if (!TryFindEmptyArea(map, center, 5, 2, stationRects, interactionCells, reserved, 0, out foodArea))
                return false;
            reserved.Add(foodArea);
            if (!TryFindEmptyArea(map, center, 6, 10, stationRects, interactionCells, reserved, 1, out CellRect prisonOuter))
                return false;
            prisonInterior = CellRect.FromLimits(prisonOuter.minX + 1, prisonOuter.minZ + 1, prisonOuter.maxX - 1, prisonOuter.maxZ - 1);
            return true;
        }

        private static bool TryFindEmptyArea(Map map, IntVec3 center, int width, int height, List<CellRect> stationRects,
            HashSet<IntVec3> interactionCells, List<CellRect> reserved, int padding, out CellRect area)
        {
            area = default;
            float radius = Mathf.Min(Mathf.Sqrt(map.Size.x * map.Size.x + map.Size.z * map.Size.z), GenRadial.MaxRadialPatternRadius - 0.01f);
            foreach (IntVec3 start in GenRadial.RadialCellsAround(center, radius, useCenter: true))
            {
                CellRect candidate = CellRect.FromLimits(start.x, start.z, start.x + width - 1, start.z + height - 1);
                CellRect padded = CellRect.FromLimits(candidate.minX - padding, candidate.minZ - padding, candidate.maxX + padding, candidate.maxZ + padding);
                bool valid = true;
                foreach (IntVec3 cell in padded)
                {
                    if (!cell.InBounds(map) || !cell.Walkable(map) || cell.GetThingList(map).Count != 0 || map.zoneManager.ZoneAt(cell) != null
                        || interactionCells.Contains(cell) || stationRects.Any(r => r.Contains(cell)) || reserved.Any(r => r.Contains(cell)))
                    {
                        valid = false;
                        break;
                    }
                }
                if (valid)
                {
                    area = candidate;
                    return true;
                }
            }
            return false;
        }

        private static Zone_Stockpile MakeRestrictedStockpile(Map map, CellRect area, ThingDef allowedDef)
        {
            Zone_Stockpile zone = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, map.zoneManager);
            map.zoneManager.RegisterZone(zone);
            zone.settings.filter.SetDisallowAll();
            zone.settings.filter.SetAllow(allowedDef, true);
            foreach (IntVec3 cell in area) zone.AddCell(cell);
            return zone;
        }

        private static void SpawnDyeStockpile(Map map, CellRect area)
        {
            MakeRestrictedStockpile(map, area, ThingDefOf.Dye);
            SpawnFullDyeStacks(map, area.ToList());
        }

        private static void SpawnFoodStockpile(Map map, CellRect area)
        {
            MakeRestrictedStockpile(map, area, ThingDefOf.MealSimple);
            int remaining = 100;
            foreach (IntVec3 cell in area)
            {
                if (remaining <= 0) break;
                Thing food = ThingMaker.MakeThing(ThingDefOf.MealSimple);
                food.stackCount = Math.Min(food.def.stackLimit, remaining);
                remaining -= food.stackCount;
                GenSpawn.Spawn(food, cell, map, WipeMode.Vanish);
            }
        }

        private static void SpawnPrisonAndPrisoner(Map map, CellRect interior, MulletOverBaselineProfile profile)
        {
            ThingDef wallDef = ThingDefOf.Wall;
            ThingDef doorDef = ThingDefOf.Door;
            ThingDef wallStuff = GenStuff.DefaultStuffFor(wallDef);
            ThingDef doorStuff = GenStuff.DefaultStuffFor(doorDef);
            int doorX = interior.minX + 1;
            int doorZ = interior.minZ - 1;
            for (int x = interior.minX - 1; x <= interior.maxX + 1; x++)
            {
                if (x != doorX) SpawnBuilding(wallDef, wallStuff, new IntVec3(x, 0, interior.minZ - 1), map);
                SpawnBuilding(wallDef, wallStuff, new IntVec3(x, 0, interior.maxZ + 1), map);
            }
            for (int z = interior.minZ; z <= interior.maxZ; z++)
            {
                SpawnBuilding(wallDef, wallStuff, new IntVec3(interior.minX - 1, 0, z), map);
                SpawnBuilding(wallDef, wallStuff, new IntVec3(interior.maxX + 1, 0, z), map);
            }
            SpawnBuilding(doorDef, doorStuff, new IntVec3(doorX, 0, doorZ), map);

            Building_Bed bed = (Building_Bed)ThingMaker.MakeThing(ThingDefOf.Bed, GenStuff.DefaultStuffFor(ThingDefOf.Bed));
            bed.SetFaction(Faction.OfPlayer);
            bed.ForPrisoners = true;
            IntVec3 bedCell = new IntVec3(interior.minX + 1, 0, interior.minZ + 1);
            GenSpawn.Spawn(bed, bedCell, map, Rot4.North, WipeMode.Vanish);

            PawnGenerationRequest request = new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
                tile: map.Tile, forceGenerateNewPawn: true, developmentalStages: DevelopmentalStage.Adult,
                fixedIdeo: profile.ideo, forcedXenotype: profile.xenotype);
            Pawn prisoner = PawnGenerator.GeneratePawn(request);
            MulletOverBaselineBreaks.ApplyBaselineProfile(prisoner, profile);
            prisoner.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Prisoner);
            IntVec3 prisonerCell = new IntVec3(interior.minX + 2, 0, interior.minZ + 5);
            GenSpawn.Spawn(prisoner, prisonerCell, map, WipeMode.Vanish);
            bed.CompAssignableToPawn?.TryAssignPawn(prisoner);
        }

        private static void SpawnBuilding(ThingDef def, ThingDef stuff, IntVec3 cell, Map map)
        {
            Thing building = ThingMaker.MakeThing(def, def.MadeFromStuff ? stuff : null);
            building.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(building, cell, map, Rot4.North, WipeMode.Vanish);
        }

        private static bool TrySpawnRebellionSupportPawn(Map map, Pawn rebelPawn, MulletOverBaselineProfile profile)
        {
            if (!CellFinder.TryFindRandomCellNear(rebelPawn.Position, map, 5,
                cell => cell.InBounds(map) && cell.Walkable(map) && cell.GetThingList(map).Count == 0,
                out IntVec3 supportCell))
                return false;

            PawnGenerationRequest request = new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
                tile: map.Tile, forceGenerateNewPawn: true, developmentalStages: DevelopmentalStage.Adult,
                fixedIdeo: profile.ideo, forcedXenotype: profile.xenotype);
            Pawn supportPawn = PawnGenerator.GeneratePawn(request);
            MulletOverBaselineBreaks.ApplyBaselineProfile(supportPawn, profile);
            if (supportPawn.guest == null)
            {
                DestroyUnspawnedPawn(supportPawn);
                return false;
            }
            supportPawn.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Slave);
            GenSpawn.Spawn(supportPawn, supportCell, map, WipeMode.Vanish);
            return supportPawn.IsSlave && supportPawn.Spawned && supportPawn.CanReach(rebelPawn, PathEndMode.Touch, Danger.Deadly);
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
                if (GenSpawn.Spawn(dye, cell, map, WipeMode.Vanish) == null
                    && !GenPlace.TryPlaceThing(dye, cell, map, ThingPlaceMode.Near, extraValidator: candidate => cells.Contains(candidate)))
                {
                    Log.Warning("[OMW] Could not place a dye stack for the breakdown debug setup at " + cell + ".");
                    if (!dye.Spawned && !dye.Destroyed) dye.Destroy();
                }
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