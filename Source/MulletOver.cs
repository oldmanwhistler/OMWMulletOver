using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using HarmonyLib;
using LudeonTK;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace OMWMulletOver
{
    public enum MulletOverIntensity
    {
        Off,
        Minor,
        Major,
        Extreme
    }

    public class OMW_MulletOverDef : Def
    {
        public MulletOverIntensity intensity = MulletOverIntensity.Off;
    }

    public class OMW_MulletOverHairColorDef : Def
    {
    }

    public class OMW_MulletOverStylingStationDef : Def
    {
        public ThingDef thingDef;

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string error in base.ConfigErrors()) yield return error;
            if (thingDef == null)
                yield return "thingDef is null";
            else if (thingDef.category != ThingCategory.Building || thingDef.building == null)
                yield return "thingDef must be a building";
            else if (!thingDef.hasInteractionCell)
                yield return "thingDef must define an interaction cell";
        }
    }

    internal sealed class MulletOverTraitSnapshot
    {
        public TraitDef def;
        public int degree;
    }

    internal sealed class MulletOverBaselineProfile
    {
        public List<MentalBreakDef> breakDefs = new List<MentalBreakDef>();
        public List<MulletOverTraitSnapshot> traits = new List<MulletOverTraitSnapshot>();
        public Ideo ideo;
        public XenotypeDef xenotype;
    }

    internal static class MulletOverBaselineBreaks
    {
        private static readonly Dictionary<int, MulletOverBaselineProfile> cache = new Dictionary<int, MulletOverBaselineProfile>();

        public static MulletOverBaselineProfile ForMap(Map map)
        {
            if (map == null || Faction.OfPlayerSilentFail == null) return null;
            if (cache.TryGetValue(map.uniqueID, out MulletOverBaselineProfile cached)) return cached;

            Pawn probe = null;
            Rand.PushState(871923);
            try
            {
                PawnGenerationRequest request = new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
                    tile: map.Tile, forceGenerateNewPawn: true, developmentalStages: DevelopmentalStage.Adult);
                probe = PawnGenerator.GeneratePawn(request);
                if (!CellFinder.TryFindRandomCell(map, c => c.Walkable(map) && c.GetThingList(map).Count == 0, out IntVec3 cell))
                    return null;
                GenSpawn.Spawn(probe, cell, map, WipeMode.Vanish);

                MulletOverBaselineProfile profile = new MulletOverBaselineProfile
                {
                    ideo = probe.Ideo,
                    xenotype = probe.genes?.Xenotype
                };
                if (probe.story?.traits != null)
                {
                    foreach (Trait trait in probe.story.traits.allTraits)
                    {
                        profile.traits.Add(new MulletOverTraitSnapshot { def = trait.def, degree = trait.Degree });
                    }
                }
                profile.breakDefs.AddRange(DefDatabase<MentalBreakDef>.AllDefsListForReading
                    .OrderBy(d => d.intensity).ThenBy(d => d.defName, StringComparer.OrdinalIgnoreCase));
                cache[map.uniqueID] = profile;
                return profile;
            }
            catch (Exception ex)
            {
                Log.Error("[OMW] Failed to test mental-break eligibility on a baseline colonist: " + ex);
                return null;
            }
            finally
            {
                if (probe != null)
                {
                    if (probe.Spawned) probe.DeSpawn();
                    if (Find.WorldPawns.Contains(probe)) Find.WorldPawns.RemovePawn(probe);
                    probe.Destroy();
                }
                Rand.PopState();
            }
        }

        public static List<MentalBreakDef> ForSettings() => DefDatabase<MentalBreakDef>.AllDefsListForReading
            .OrderBy(d => d.intensity)
            .ThenBy(d => d.defName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        public static void ApplyBaselineProfile(Pawn pawn, MulletOverBaselineProfile profile)
        {
            if (pawn == null || profile == null) return;
            if (pawn.story?.traits != null)
            {
                foreach (Trait trait in pawn.story.traits.allTraits.Where(t => t.sourceGene == null).ToList())
                    pawn.story.traits.RemoveTrait(trait, unsuppressConflicts: true);
                foreach (MulletOverTraitSnapshot snapshot in profile.traits)
                {
                    if (snapshot.def != null && !pawn.story.traits.HasTrait(snapshot.def))
                        pawn.story.traits.GainTrait(new Trait(snapshot.def, snapshot.degree));
                }
            }
            if (pawn.ideo != null && profile.ideo != null) pawn.ideo.SetIdeo(profile.ideo);
        }
    }

    public class OMWMulletOverMod : Mod
    {
        private readonly struct HairPermutationPreview
        {
            public readonly HairDef Hair;
            public readonly Color Color;

            public HairPermutationPreview(HairDef hair, Color color)
            {
                Hair = hair;
                Color = color;
            }
        }

        public static MulletOverSettings Settings;
        private int selectedTab;
        private Vector2 scroll;
        private Vector2 hairarchyScroll;
        private Vector2 hairColorScroll;
        private MulletOverIntensity? hairarchyIntensityFilter;
        private ModContentPack? hairarchyModFilter;
        private ModContentPack? hairTriggerModFilter;
        private string hairTriggerScrollToDefName;
        private MulletOverIntensity? permutationIntensityFilter;
        private Vector2 permutationScroll;
        private List<HairPermutationPreview> permutationPreviews = new List<HairPermutationPreview>();
        private string permutationStatusKey = "OMW_MulletOver_PermutationPrompt";

        public OMWMulletOverMod(ModContentPack content) : base(content)
        {
            Settings = GetSettings<MulletOverSettings>();
            var harmony = new Harmony("oldmanwhistler.MulletOver");
            harmony.PatchAll();
            Patch_SnapOut_CalmPawnDown.TryApply(harmony);
        }

        internal static void LogConfiguredHairStyles()
        {
            if (Settings?.debugLogging != true) return;
            foreach (MulletOverIntensity intensity in Enum.GetValues(typeof(MulletOverIntensity)))
            {
                List<string> styles = DefDatabase<HairDef>.AllDefsListForReading
                    .Where(h => Settings.IntensityFor(h) == intensity)
                    .Select(h => h.defName)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToList();
                string listing = styles.Count > 0 ? string.Join(", ", styles) : intensity == MulletOverIntensity.Off ? "(none)" : "(none; Bald fallback)";
                // Don't log the "Off" intensity if there are any other styles configured, since that will be the default for all other hairstyles.
                if ((intensity == MulletOverIntensity.Off) && styles.Count > 0) continue;
                Log.Message($"[OMW] {styles.Count} configured hairstyles for {intensity}: {listing}.");
            }
        }

        public override string SettingsCategory() => "OMW_MulletOver_SettingsCategory".Translate();

        public override void DoSettingsWindowContents(Rect inRect)
        {
            Rect tabRect = new Rect(inRect.x, inRect.y, 150f, inRect.height);
            if (Widgets.ButtonText(new Rect(tabRect.x, tabRect.y, tabRect.width, 36f), "OMW_MulletOver_MentalBreaks".Translate())) selectedTab = 0;
            if (Widgets.ButtonText(new Rect(tabRect.x, tabRect.y + 42f, tabRect.width, 36f), "OMW_MulletOver_HairStyles".Translate())) selectedTab = 1;
            if (Widgets.ButtonText(new Rect(tabRect.x, tabRect.y + 84f, tabRect.width, 36f), "OMW_MulletOver_Hairarchy".Translate())) selectedTab = 2;
            if (Widgets.ButtonText(new Rect(tabRect.x, tabRect.y + 126f, tabRect.width, 36f), "OMW_MulletOver_DyeHard".Translate())) selectedTab = 3;
            if (Widgets.ButtonText(new Rect(tabRect.x, tabRect.y + 168f, tabRect.width, 36f), "OMW_MulletOver_PermUtation".Translate())) selectedTab = 4;
            if (Widgets.ButtonText(new Rect(tabRect.x, tabRect.y + 210f, tabRect.width, 36f), "OMW_MulletOver_Debug".Translate())) selectedTab = 5;
            Rect content = new Rect(inRect.x + 165f, inRect.y, inRect.width - 165f, inRect.height);
            if (selectedTab == 0) DrawBreakSettings(content);
            else if (selectedTab == 1) DrawHairSettings(content);
            else if (selectedTab == 2) DrawHairarchy(content);
            else if (selectedTab == 3) DrawDyeHard(content);
            else if (selectedTab == 4) DrawPermUtation(content);
            else DrawDebugSettings(content);
        }

        private static string IntensityLabel(MulletOverIntensity intensity) => ("OMW_MulletOver_" + intensity).Translate();

        private void DrawBreakSettings(Rect rect)
        {
            List<MentalBreakDef> defs = MulletOverBaselineBreaks.ForSettings();
            Rect scrollRect = rect;
            scrollRect.yMax -= Prefs.DevMode ? 80f : 42f;
            Rect view = new Rect(0f, 0f, scrollRect.width - 16f, Mathf.Max(scrollRect.height * 4f, defs.Count * 50f + 360f));
            Widgets.BeginScrollView(scrollRect, ref scroll, view);
            Listing_Standard listing = new Listing_Standard();
            listing.Begin(view);
            listing.Label("OMW_MulletOver_HairMinimumDescription".Translate());
            Rect hairMinimumRow = listing.GetRect(32f);
            Widgets.Label(
                new Rect(hairMinimumRow.x, hairMinimumRow.y, hairMinimumRow.width * 0.55f, hairMinimumRow.height),
                "OMW_MulletOver_HairMinimum".Translate());
            Rect hairMinimumButton = new Rect(hairMinimumRow.x + hairMinimumRow.width * 0.56f, hairMinimumRow.y,
                hairMinimumRow.width * 0.44f, hairMinimumRow.height);
            if (Widgets.ButtonText(hairMinimumButton, Settings.hairMinimum.ToString()))
            {
                List<FloatMenuOption> options = MulletOverSettings.HairMinimumOptions
                    .Select(value => new FloatMenuOption(value.ToString(), () => Settings.hairMinimum = value))
                    .ToList();
                Find.WindowStack.Add(new FloatMenu(options));
            }

            listing.Gap(8f);
            listing.GapLine();
            listing.Gap(8f);
            listing.Label("OMW_MulletOver_ChanceDescription".Translate());

            if (Find.CurrentMap == null)
                listing.Label("OMW_MulletOver_BreakFilterNeedsMap".Translate());

            listing.Gap(8f);
            foreach (MentalBreakIntensity intensity in new[] { MentalBreakIntensity.Minor, MentalBreakIntensity.Major, MentalBreakIntensity.Extreme })
            {
                listing.Label(IntensityLabel((MulletOverIntensity)intensity));
                listing.GapLine();
                foreach (MentalBreakDef def in defs.Where(d => d.intensity == intensity))
                {
                    float value = Settings.ChanceFor(def);
                    listing.Label(def.defName + "   " + value.ToString("0") + "%");
                    float updated = listing.Slider(value, 0f, 100f);
                    if (Math.Abs(updated - value) > 0.01f) Settings.breakChances[def.defName] = updated;
                }
                listing.Gap(8f);
            }
            listing.End();
            Widgets.EndScrollView();
            if (Prefs.DevMode)
            {
                float buttonGap = 6f;
                float buttonWidth = (rect.width - buttonGap * 3f) / 4f;
                string[] presets = { "0%", "33%", "66%", "100%" };
                float[] values = { 0f, 33f, 66f, 100f };
                for (int i = 0; i < presets.Length; i++)
                {
                    int index = i;
                    Rect button = new Rect(rect.x + index * (buttonWidth + buttonGap), rect.yMax - 74f, buttonWidth, 32f);
                    if (Widgets.ButtonText(button, presets[index]))
                        foreach (MentalBreakDef def in defs)
                            Settings.breakChances[def.defName] = values[index];
                }
            }
            if (Widgets.ButtonText(new Rect(rect.x, rect.yMax - 36f, rect.width, 34f), "OMW_MulletOver_Reset".Translate()))
                Settings.breakChances.Clear();
        }

        private void DrawHairSettings(Rect rect)
        {
            string selectedMod = hairTriggerModFilter?.Name ?? "OMW_MulletOver_AllMods".Translate();
            if (Widgets.ButtonText(new Rect(rect.x, rect.y, Mathf.Min(260f, rect.width), 32f), selectedMod))
            {
                List<ModContentPack> hairMods = DefDatabase<HairDef>.AllDefsListForReading
                    .Select(h => h.modContentPack)
                    .OfType<ModContentPack>()
                    .Distinct()
                    .OrderBy(mod => mod.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(mod => mod.PackageId, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                List<FloatMenuOption> options = new List<FloatMenuOption>
                {
                    new FloatMenuOption("OMW_MulletOver_AllMods".Translate(), () => { hairTriggerModFilter = null; scroll = Vector2.zero; })
                };
                foreach (ModContentPack mod in hairMods)
                {
                    ModContentPack capturedMod = mod;
                    options.Add(new FloatMenuOption(mod.Name, () => { hairTriggerModFilter = capturedMod; scroll = Vector2.zero; }));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }

            var defs = DefDatabase<HairDef>.AllDefsListForReading
                .Where(h => hairTriggerModFilter == null || h.modContentPack == hairTriggerModFilter)
                .OrderBy(h => h.StyleItemCategory.LabelCap.ToString()).ThenBy(h => h.defName).ToList();
            Rect bodyRect = rect;
            bodyRect.yMin += 38f;
            bodyRect.yMax -= 42f;
            float zoomWidth = Mathf.Min(220f, rect.width * 0.32f);
            Rect scrollRect = bodyRect;
            scrollRect.width -= zoomWidth + 8f;
            Rect zoomRect = new Rect(scrollRect.xMax + 8f, bodyRect.y, zoomWidth, bodyRect.height);
            Rect view = new Rect(0f, 0f, scrollRect.width - 16f, Mathf.Max(scrollRect.height * 5f, defs.Count * 42f + 200f));
            HairDef hoveredHair = null;
            Widgets.BeginScrollView(scrollRect, ref scroll, view);
            Listing_Standard listing = new Listing_Standard();
            listing.Begin(view);
            foreach (var group in defs.GroupBy(h => h.StyleItemCategory).OrderBy(g => g.Key.LabelCap.ToString()))
            {
                listing.Label(group.Key.LabelCap);
                listing.GapLine();
                foreach (var modGroup in group.GroupBy(h => h.modContentPack)
                    .OrderBy(g => g.Key?.Name ?? "Unknown mod", StringComparer.OrdinalIgnoreCase)
                    .ThenBy(g => g.Key?.PackageId ?? "", StringComparer.OrdinalIgnoreCase))
                {
                    listing.Label("   " + (modGroup.Key?.Name ?? "Unknown mod"));
                    foreach (HairDef hair in modGroup.OrderBy(h => h.defName, StringComparer.OrdinalIgnoreCase))
                    {
                        Rect row = listing.GetRect(42f);
                        if (Mouse.IsOver(row)) hoveredHair = hair;
                        if (hairTriggerScrollToDefName == hair.defName)
                        {
                            scroll.y = Mathf.Max(0f, row.y - 60f);
                            hairTriggerScrollToDefName = null;
                        }
                        Rect button = new Rect(row.xMax - 112f, row.y + 4f, 108f, 30f);
                        DrawHairDirectionPreviews(new Rect(row.x, row.y, 120f, 38f), hair, grid: false);
                        float labelWidth = Mathf.Max(0f, button.xMin - row.x - 132f);
                        Widgets.Label(new Rect(row.x + 132f, row.y, labelWidth, 38f), hair.LabelCap);
                        MulletOverIntensity current = Settings.IntensityFor(hair);
                        if (Widgets.ButtonText(button, IntensityLabel(current)))
                        {
                            var options = new List<FloatMenuOption>();
                            foreach (MulletOverIntensity option in Enum.GetValues(typeof(MulletOverIntensity)))
                            {
                                MulletOverIntensity captured = option;
                                options.Add(new FloatMenuOption(IntensityLabel(captured), () => Settings.hairIntensities[hair.defName] = captured));
                            }
                            Find.WindowStack.Add(new FloatMenu(options));
                        }
                    }
                }
                listing.Gap(8f);
            }
            listing.End();
            Widgets.EndScrollView();
            if (hoveredHair != null)
            {
                DrawHairStyleHoverPreview(zoomRect, hoveredHair);
            }
            float footerWidth = (rect.width - 8f) / 2f;
            if (Widgets.ButtonText(new Rect(rect.x, rect.yMax - 36f, footerWidth, 34f), "OMW_MulletOver_Reset".Translate()))
                Settings.ResetHairSettingsToDefaults();
            if (Widgets.ButtonText(new Rect(rect.x + footerWidth + 8f, rect.yMax - 36f, footerWidth, 34f), "OMW_MulletOver_ExportXml".Translate()))
                ExportHairStylesToXml();
        }

        private static void DrawHairDirectionPreviews(Rect bounds, HairDef hair, bool grid)
        {
            Graphic_Multi graphic = hair.noGraphic ? null : hair.GraphicFor(null, Color.white) as Graphic_Multi;
            List<Texture2D> textures = new List<Texture2D>();
            Texture2D south = graphic?.MatSouth?.mainTexture as Texture2D;
            Texture2D east = graphic?.MatEast?.mainTexture as Texture2D;
            Texture2D north = graphic?.MatNorth?.mainTexture as Texture2D;
            if (south != null) textures.Add(south);
            if (east != null) textures.Add(east);
            if (north != null) textures.Add(north);
            if (graphic != null && !graphic.WestFlipped && graphic.MatWest.mainTexture != graphic.MatNorth.mainTexture
                && graphic.MatWest.mainTexture is Texture2D west)
                textures.Add(west);

            if (textures.Count == 0) return;
            const float gap = 4f;
            int columns = grid ? 2 : textures.Count;
            int rows = grid ? 2 : 1;
            float cellWidth = (bounds.width - gap * (columns - 1)) / columns;
            float cellHeight = (bounds.height - gap * (rows - 1)) / rows;
            Color oldColor = GUI.color;
            GUI.color = new Color(0.35f, 0.35f, 0.35f, 1f);
            for (int i = 0; i < textures.Count; i++)
            {
                int column = grid ? i % 2 : i;
                int row = grid ? i / 2 : 0;
                Rect imageRect = new Rect(bounds.x + column * (cellWidth + gap), bounds.y + row * (cellHeight + gap), cellWidth, cellHeight);
                if (i == 3)
                    GUI.DrawTextureWithTexCoords(imageRect, textures[i], new Rect(1f, 0f, -1f, 1f), true);
                else
                    GUI.DrawTexture(imageRect, textures[i], ScaleMode.ScaleToFit, true);
            }
            GUI.color = oldColor;
        }

        private static void ExportHairStylesToXml()
        {
            try
            {
                var xml = new StringBuilder();
                xml.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
                xml.AppendLine("<Defs>");
                foreach (HairDef hair in DefDatabase<HairDef>.AllDefsListForReading
                    .Where(h => Settings.IntensityFor(h) != MulletOverIntensity.Off)
                    .OrderBy(h => h.defName, StringComparer.Ordinal))
                {
                    xml.Append("  <OMWMulletOver.OMW_MulletOverDef");
                    if (hair.modContentPack != null && hair.modContentPack.PackageId != ModContentPack.CoreModPackageId)
                        xml.Append(" MayRequire=\"").Append(System.Security.SecurityElement.Escape(hair.modContentPack.PackageId)).Append("\"");
                    xml.AppendLine(">");
                    xml.AppendLine("    <defName>" + System.Security.SecurityElement.Escape(hair.defName) + "</defName>");
                    xml.AppendLine("    <intensity>" + Settings.IntensityFor(hair) + "</intensity>");
                    xml.AppendLine("  </OMWMulletOver.OMW_MulletOverDef>");
                }
                xml.AppendLine("</Defs>");
                string path = Path.Combine(GenFilePaths.ConfigFolderPath, "OMW_MulletOverDefaults.xml");
                Directory.CreateDirectory(GenFilePaths.ConfigFolderPath);
                File.WriteAllText(path, xml.ToString(), new UTF8Encoding(false));
                Messages.Message("OMW_MulletOver_ExportSuccess".Translate(path), MessageTypeDefOf.PositiveEvent);
            }
            catch (Exception ex)
            {
                Log.Error("[OMW] Failed to export hairstyle defaults: " + ex);
                Messages.Message("OMW_MulletOver_ExportFailed".Translate(ex.Message), MessageTypeDefOf.RejectInput);
            }
        }

        private void DrawHairarchy(Rect rect)
        {
            const float imageSize = 128f;
            const float columnGap = 12f;
            const float rowHeight = 156f;
            const int columns = 4;
            MulletOverIntensity[] allTiers = { MulletOverIntensity.Minor, MulletOverIntensity.Major, MulletOverIntensity.Extreme };
            float filterGap = 12f;
            float filterWidth = (rect.width - filterGap) * 0.5f;
            Widgets.Label(new Rect(rect.x, rect.y, filterWidth, 20f), "OMW_MulletOver_IntensityFilter".Translate());
            Widgets.Label(new Rect(rect.x + filterWidth + filterGap, rect.y, filterWidth, 20f), "OMW_MulletOver_ModsFilter".Translate());
            string intensityText = hairarchyIntensityFilter.HasValue ? IntensityLabel(hairarchyIntensityFilter.Value) : "OMW_MulletOver_All".Translate();
            if (Widgets.ButtonText(new Rect(rect.x, rect.y + 22f, filterWidth, 32f), intensityText))
            {
                List<FloatMenuOption> options = new List<FloatMenuOption>
                {
                    new FloatMenuOption("OMW_MulletOver_All".Translate(), () => { hairarchyIntensityFilter = null; hairarchyScroll = Vector2.zero; })
                };
                foreach (MulletOverIntensity tier in allTiers)
                {
                    MulletOverIntensity capturedTier = tier;
                    options.Add(new FloatMenuOption(IntensityLabel(tier), () => { hairarchyIntensityFilter = capturedTier; hairarchyScroll = Vector2.zero; }));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }

            List<ModContentPack> hairMods = DefDatabase<HairDef>.AllDefsListForReading
                .Select(h => h.modContentPack)
                .OfType<ModContentPack>()
                .Distinct()
                .OrderBy(mod => mod.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(mod => mod.PackageId, StringComparer.OrdinalIgnoreCase)
                .ToList();
            string modText = hairarchyModFilter?.Name ?? "OMW_MulletOver_AllMods".Translate();
            if (Widgets.ButtonText(new Rect(rect.x + filterWidth + filterGap, rect.y + 22f, filterWidth, 32f), modText))
            {
                List<FloatMenuOption> options = new List<FloatMenuOption>
                {
                    new FloatMenuOption("OMW_MulletOver_AllMods".Translate(), () => { hairarchyModFilter = null; hairarchyScroll = Vector2.zero; })
                };
                foreach (ModContentPack mod in hairMods)
                {
                    ModContentPack capturedMod = mod;
                    options.Add(new FloatMenuOption(mod.Name, () => { hairarchyModFilter = capturedMod; hairarchyScroll = Vector2.zero; }));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }

            MulletOverIntensity[] visibleTiers = hairarchyIntensityFilter.HasValue
                ? new[] { hairarchyIntensityFilter.Value }
                : allTiers;
            Dictionary<MulletOverIntensity, List<HairDef>> byTier = visibleTiers.ToDictionary(tier => tier, tier => DefDatabase<HairDef>.AllDefsListForReading
                .Where(h => !h.noGraphic && Settings.IntensityFor(h) == tier && (hairarchyModFilter == null || h.modContentPack == hairarchyModFilter))
                .OrderBy(h => h.LabelCap.ToString(), StringComparer.OrdinalIgnoreCase)
                .ThenBy(h => h.defName, StringComparer.OrdinalIgnoreCase).ToList());
            int totalRows = byTier.Values.Sum(list => (list.Count + columns - 1) / columns);
            Rect scrollRect = new Rect(rect.x, rect.y + 62f, rect.width, rect.height - 62f);
            float viewWidth = Mathf.Max(scrollRect.width - 16f, columns * imageSize + (columns - 1) * columnGap);
            float viewHeight = Mathf.Max(scrollRect.height, 100f + visibleTiers.Length * 44f + totalRows * rowHeight);
            Rect viewRect = new Rect(0f, 0f, viewWidth, viewHeight);
            HairDef hoveredHair = null;
            int hoveredColumn = 0;
            Widgets.BeginScrollView(scrollRect, ref hairarchyScroll, viewRect);
            float y = 0f;
            foreach (MulletOverIntensity tier in visibleTiers)
            {
                Widgets.Label(new Rect(0f, y, viewWidth, 30f), IntensityLabel(tier));
                y += 34f;
                List<HairDef> styles = byTier[tier];
                for (int i = 0; i < styles.Count; i++)
                {
                    int col = i % columns;
                    int row = i / columns;
                    float x = col * (imageSize + columnGap);
                    float itemY = y + row * rowHeight;
                    Rect tileRect = new Rect(x, itemY, imageSize, imageSize + 24f);
                    if (Mouse.IsOver(tileRect))
                    {
                        hoveredHair = styles[i];
                        hoveredColumn = col;
                    }
                    Rect textureRect = new Rect(x, itemY, imageSize, imageSize);
                    Widgets.DefIcon(textureRect, styles[i]);
                    if (Widgets.ButtonInvisible(textureRect))
                    {
                        selectedTab = 1;
                        hairTriggerModFilter = styles[i].modContentPack;
                        hairTriggerScrollToDefName = styles[i].defName;
                        scroll = Vector2.zero;
                    }
                    Text.Anchor = TextAnchor.MiddleCenter;
                    Widgets.Label(new Rect(x, itemY + imageSize, imageSize, 24f), styles[i].LabelCap);
                    Text.Anchor = TextAnchor.UpperLeft;
                }
                y += ((styles.Count + columns - 1) / columns) * rowHeight + 12f;
            }
            Widgets.EndScrollView();
            if (hoveredHair != null)
            {
                float previewWidth = Mathf.Min(220f, rect.width);
                float previewHeight = Mathf.Min(280f, Mathf.Max(0f, rect.height - 62f));
                float previewX = hoveredColumn < columns / 2 ? rect.xMax - previewWidth : rect.x;
                Rect previewRect = new Rect(previewX, rect.y + 62f, previewWidth, previewHeight);
                DrawHairStyleHoverPreview(previewRect, hoveredHair);
            }
        }

        private void DrawHairStyleHoverPreview(Rect previewRect, HairDef hair)
        {
            Widgets.DrawMenuSection(previewRect);
            float labelX = previewRect.x + 10f;
            float labelY = previewRect.y + 4f;
            string[] hierarchyLines =
            {
                "- " + hair.StyleItemCategory.LabelCap,
                "- " + (hair.modContentPack?.Name ?? "OMW_MulletOver_UnknownMod".Translate()),
                "- " + hair.LabelCap
            };
            for (int i = 0; i < hierarchyLines.Length; i++)
            {
                float indent = i * 14f;
                float labelWidth = previewRect.width - 20f - indent;
                float labelHeight = Mathf.Max(22f, Text.CalcHeight(hierarchyLines[i], labelWidth));
                Widgets.Label(new Rect(labelX + indent, labelY, labelWidth, labelHeight), hierarchyLines[i]);
                labelY += labelHeight;
            }
            float imageSize = Mathf.Min(previewRect.width - 20f, previewRect.yMax - labelY - 10f);
            if (imageSize > 0f)
            {
                Rect imageArea = new Rect(previewRect.center.x - imageSize * 0.5f, labelY + 4f, imageSize, imageSize);
                DrawHairDirectionPreviews(imageArea, hair, grid: true);
            }
        }

        private void DrawDyeHard(Rect rect)
        {
            const int columns = 4;
            const float tileWidth = 140f;
            const float tileHeight = 124f;
            const float gap = 12f;
            List<ColorDef> colors = Settings.HairColorsAtStylingStations();
            Rect scrollRect = rect;
            scrollRect.yMax -= 42f;
            float viewWidth = Mathf.Max(scrollRect.width - 16f, columns * tileWidth + (columns - 1) * gap);
            int rows = (colors.Count + columns - 1) / columns;
            Rect viewRect = new Rect(0f, 0f, viewWidth, Mathf.Max(scrollRect.height, rows * (tileHeight + gap) + 8f));
            Widgets.BeginScrollView(scrollRect, ref hairColorScroll, viewRect);
            for (int i = 0; i < colors.Count; i++)
            {
                ColorDef color = colors[i];
                int col = i % columns;
                int row = i / columns;
                Rect card = new Rect(col * (tileWidth + gap), row * (tileHeight + gap), tileWidth, tileHeight);
                Rect swatch = new Rect(card.x + 8f, card.y + 6f, card.width - 16f, 82f);
                bool disabled = Settings.HairColorDisabled(color);
                Widgets.DrawMenuSection(card);
                Widgets.DrawBoxSolid(swatch, color.color);
                Widgets.DrawBox(swatch, 1);
                if (disabled)
                {
                    Widgets.DrawBoxSolid(swatch, new Color(0f, 0f, 0f, 0.45f));
                    Text.Anchor = TextAnchor.MiddleCenter;
                    Widgets.Label(swatch, "OMW_MulletOver_Disabled".Translate());
                    Text.Anchor = TextAnchor.UpperLeft;
                }
                if (Widgets.ButtonInvisible(card)) Settings.SetHairColorDisabled(color, !disabled);
                if (Mouse.IsOver(card)) Widgets.DrawHighlight(card);
            }
            Widgets.EndScrollView();
            float footerWidth = (rect.width - 8f) / 2f;
            if (Widgets.ButtonText(new Rect(rect.x, rect.yMax - 36f, footerWidth, 34f), "OMW_MulletOver_Reset".Translate()))
                Settings.ResetHairColorsToDefaults();
            if (Widgets.ButtonText(new Rect(rect.x + footerWidth + 8f, rect.yMax - 36f, footerWidth, 34f), "OMW_MulletOver_ExportToDef".Translate()))
                ExportHairColorDefs();
        }

        private void DrawPermUtation(Rect rect)
        {
            const int columns = 4;
            const int rows = 6;
            const int previewCount = columns * rows;
            const float tileWidth = 136f;
            const float tileHeight = 122f;
            const float gap = 10f;
            float filterWidth = Mathf.Min(220f, rect.width * 0.4f);
            Widgets.Label(new Rect(rect.x, rect.y, filterWidth, 20f), "OMW_MulletOver_IntensityFilter".Translate());
            string intensityText = permutationIntensityFilter.HasValue ? IntensityLabel(permutationIntensityFilter.Value) : "OMW_MulletOver_All".Translate();
            if (Widgets.ButtonText(new Rect(rect.x, rect.y + 22f, filterWidth, 32f), intensityText))
            {
                List<FloatMenuOption> options = new List<FloatMenuOption>
                {
                    new FloatMenuOption("OMW_MulletOver_All".Translate(), () =>
                    {
                        permutationIntensityFilter = null;
                        permutationPreviews.Clear();
                        permutationStatusKey = "OMW_MulletOver_PermutationPrompt";
                        permutationScroll = Vector2.zero;
                    })
                };
                foreach (MulletOverIntensity tier in new[] { MulletOverIntensity.Minor, MulletOverIntensity.Major, MulletOverIntensity.Extreme })
                {
                    MulletOverIntensity capturedTier = tier;
                    options.Add(new FloatMenuOption(IntensityLabel(tier), () =>
                    {
                        permutationIntensityFilter = capturedTier;
                        permutationPreviews.Clear();
                        permutationStatusKey = "OMW_MulletOver_PermutationPrompt";
                        permutationScroll = Vector2.zero;
                    }));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }
            if (Widgets.ButtonText(new Rect(rect.x + filterWidth + 12f, rect.y + 22f, 150f, 32f), "OMW_MulletOver_Randomize".Translate()))
            {
                List<HairDef> hairStyles = DefDatabase<HairDef>.AllDefsListForReading
                    .Where(h => !h.noGraphic && (permutationIntensityFilter.HasValue
                        ? Settings.IntensityFor(h) == permutationIntensityFilter.Value
                        : Settings.IntensityFor(h) != MulletOverIntensity.Off))
                    .ToList();
                List<ColorDef> colors = Settings.HairColorsAvailableAtStylingStations();
                permutationPreviews.Clear();
                permutationScroll = Vector2.zero;
                if (hairStyles.Count == 0)
                {
                    permutationStatusKey = "OMW_MulletOver_PermutationNoStyles";
                }
                else if (colors.Count == 0)
                {
                    permutationStatusKey = "OMW_MulletOver_PermutationNoColors";
                }
                else
                {
                    permutationStatusKey = "OMW_MulletOver_PermutationPrompt";
                    for (int i = 0; i < previewCount; i++)
                    {
                        HairDef hair = hairStyles[Rand.Range(0, hairStyles.Count)];
                        ColorDef color = colors[Rand.Range(0, colors.Count)];
                        permutationPreviews.Add(new HairPermutationPreview(hair, color.color));
                    }
                }
            }

            Rect scrollRect = new Rect(rect.x, rect.y + 62f, rect.width, rect.height - 62f);
            float viewWidth = Mathf.Max(scrollRect.width - 16f, columns * tileWidth + (columns - 1) * gap);
            float viewHeight = Mathf.Max(scrollRect.height, rows * (tileHeight + gap) + 8f);
            Rect viewRect = new Rect(0f, 0f, viewWidth, viewHeight);
            Widgets.BeginScrollView(scrollRect, ref permutationScroll, viewRect);
            if (permutationPreviews.Count == 0)
            {
                Widgets.Label(new Rect(8f, 8f, viewWidth - 16f, 30f), permutationStatusKey.Translate());
            }
            else
            {
                for (int i = 0; i < permutationPreviews.Count; i++)
                {
                    HairPermutationPreview preview = permutationPreviews[i];
                    int column = i % columns;
                    int row = i / columns;
                    Rect card = new Rect(column * (tileWidth + gap), row * (tileHeight + gap), tileWidth, tileHeight);
                    Rect imageRect = new Rect(card.x + 8f, card.y + 6f, card.width - 16f, 88f);
                    Widgets.DrawMenuSection(card);
                    Graphic_Multi graphic = preview.Hair.GraphicFor(null, Color.white) as Graphic_Multi;
                    Texture2D texture = graphic?.MatSouth?.mainTexture as Texture2D;
                    if (texture != null)
                    {
                        Color oldColor = GUI.color;
                        GUI.color = preview.Color;
                        GUI.DrawTexture(imageRect, texture, ScaleMode.ScaleToFit, true);
                        GUI.color = oldColor;
                    }
                    Text.Anchor = TextAnchor.MiddleCenter;
                    Widgets.Label(new Rect(card.x + 4f, card.y + 96f, card.width - 8f, 22f), preview.Hair.LabelCap);
                    Text.Anchor = TextAnchor.UpperLeft;
                }
            }
            Widgets.EndScrollView();
        }

        private static void ExportHairColorDefs()
        {
            try
            {
                var xml = new StringBuilder();
                xml.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
                xml.AppendLine("<Defs>");
                foreach (ColorDef color in Settings.HairColorsAtStylingStations().Where(Settings.HairColorDisabled)
                    .OrderBy(c => c.defName, StringComparer.Ordinal))
                {
                    xml.Append("  <OMWMulletOver.OMW_MulletOverHairColorDef");
                    if (color.modContentPack != null && color.modContentPack.PackageId != ModContentPack.CoreModPackageId)
                        xml.Append(" MayRequire=\"").Append(System.Security.SecurityElement.Escape(color.modContentPack.PackageId)).Append("\"");
                    xml.AppendLine(">");
                    xml.AppendLine("    <defName>" + System.Security.SecurityElement.Escape(color.defName) + "</defName>");
                    xml.AppendLine("  </OMWMulletOver.OMW_MulletOverHairColorDef>");
                }
                xml.AppendLine("</Defs>");
                string path = Path.Combine(GenFilePaths.ConfigFolderPath, "OMW_MulletOverHairColorDefaults.xml");
                Directory.CreateDirectory(GenFilePaths.ConfigFolderPath);
                File.WriteAllText(path, xml.ToString(), new UTF8Encoding(false));
                Messages.Message("OMW_MulletOver_HairColorsExportSuccess".Translate(path), MessageTypeDefOf.PositiveEvent);
            }
            catch (Exception ex)
            {
                Log.Error("[OMW] Failed to export disabled hair colors: " + ex);
                Messages.Message("OMW_MulletOver_HairColorsExportFailed".Translate(ex.Message), MessageTypeDefOf.RejectInput);
            }
        }

        private void DrawDebugSettings(Rect rect)
        {
            Widgets.CheckboxLabeled(new Rect(rect.x, rect.y, rect.width, 30f), "OMW_MulletOver_DebugLogging".Translate(), ref Settings.debugLogging);
            Widgets.Label(new Rect(rect.x, rect.y + 36f, rect.width, 60f), "OMW_MulletOver_DebugDescription".Translate());
            if (Prefs.DevMode)
                Widgets.Label(new Rect(rect.x, rect.y + 104f, rect.width, 50f), "OMW_MulletOver_PrepareForRemovalDescription".Translate());
            if (Prefs.DevMode && Widgets.ButtonText(new Rect(rect.x, rect.y + 158f, Mathf.Min(320f, rect.width), 34f),
                "OMW_MulletOver_PrepareForRemoval".Translate()))
            {
                PrepareForModRemoval();
            }
        }

        private static void PrepareForModRemoval()
        {
            Settings.hairMinimum = 0;
            Settings.breakChances.Clear();
            foreach (MentalBreakDef def in DefDatabase<MentalBreakDef>.AllDefsListForReading)
                Settings.breakChances[def.defName] = 0f;

            Map map = Find.CurrentMap;
            if (map != null)
            {
                foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned.ToList())
                {
                    if (pawn.CurJob?.def == MulletOverJobDefOf.Mullet_Over)
                        pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, startNewJob: false);
                    if (pawn.MentalState?.def == MulletOverDefOf.Mullet_Over)
                        pawn.MentalState.RecoverFromState();
                }
            }

            Find.WindowStack.Add(new Dialog_MessageBox("OMW_MulletOver_RemovalReady".Translate(), "OK".Translate(), () => { }));
        }
    }

    [StaticConstructorOnStartup]
    public static class MulletOverStartup
    {
        static MulletOverStartup() => OMWMulletOverMod.LogConfiguredHairStyles();
    }

    [DefOf]
    public static class MulletOverDefOf
    {
        public static MentalStateDef Mullet_Over;
        static MulletOverDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(MulletOverDefOf));
    }

    [DefOf]
    public static class MulletOverJobDefOf
    {
        public static JobDef Mullet_Over;

        static MulletOverJobDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(MulletOverJobDefOf));
    }

    public class MentalState_MulletOver : MentalState
    {
        public HairDef selectedHair;

        public override string InspectLine => "OMW_MulletOver_StateInspect".Translate(pawn.Named("PAWN"));

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Defs.Look(ref selectedHair, "selectedHair");
        }
    }

    public class JobDriver_MulletOver : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) => pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.InteractionCell);
            Toil setup = ToilMaker.MakeToil("MulletOverSetupHaircut");
            setup.initAction = () =>
            {
                HairDef hair = (pawn.MentalState as MentalState_MulletOver)?.selectedHair;
                pawn.style.nextHairColor = null;
                Color? color = null;
                Thing dye = GenClosest.ClosestThing_Global_Reachable(pawn.Position, pawn.Map,
                    pawn.Map.listerThings.ThingsOfDef(ThingDefOf.Dye), PathEndMode.ClosestTouch,
                    TraverseParms.For(pawn), 9999f, t => !t.IsForbidden(pawn) && pawn.CanReserve(t, 1, 1));
                if (dye != null)
                {
                    List<ColorDef> availableColors = OMWMulletOverMod.Settings.HairColorsAvailableAtStylingStations();
                    if (availableColors.TryRandomElement(out ColorDef selectedColor)) color = selectedColor.color;
                }
                pawn.style.SetupNextLookChangeData(hair, pawn.style.beardDef, pawn.style.FaceTattoo, pawn.style.BodyTattoo, color);
            };
            setup.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return setup;
            yield return Toils_StyleChange.DoLookChange(TargetIndex.A, pawn);
            yield return Toils_StyleChange.FinalizeLookChange();
            Toil recover = ToilMaker.MakeToil("MulletOverRecover");
            recover.initAction = () =>
            {
                if (pawn.MentalState is MentalState_MulletOver state) state.RecoverFromState();
            };
            recover.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return recover;
        }
    }

    public static class MulletOverLogic
    {
        public static List<ThingDef> SupportedStylingStationDefs()
        {
            List<ThingDef> defs = DefDatabase<OMW_MulletOverStylingStationDef>.AllDefsListForReading
                .Where(def => def.thingDef != null && def.thingDef.category == ThingCategory.Building && def.thingDef.hasInteractionCell)
                .Select(def => def.thingDef)
                .Distinct()
                .ToList();
            if (!defs.Contains(ThingDefOf.StylingStation)) defs.Insert(0, ThingDefOf.StylingStation);
            return defs;
        }

        private static List<Building> StylingStationsOn(Map map)
        {
            List<Building> stations = new List<Building>();
            foreach (ThingDef def in SupportedStylingStationDefs())
            {
                List<Building> found = map.listerBuildings.AllBuildingsColonistOfDef(def);
                if (!found.NullOrEmpty()) stations.AddRange(found);
            }
            return stations;
        }

        private static bool HasActiveBaldOnlyGene(Pawn pawn)
        {
            GeneDef baldOnly = DefDatabase<GeneDef>.GetNamedSilentFail("Hair_BaldOnly");
            return baldOnly != null && pawn.genes?.GetGene(baldOnly)?.Active == true;
        }

        public static bool TryReplaceBreak(Pawn pawn, MentalBreakDef breakDef)
        {
            if (pawn?.Map == null || breakDef == null || !ModsConfig.IdeologyActive || OMWMulletOverMod.Settings == null) return false;
            if (HasActiveBaldOnlyGene(pawn))
            {
                LogCheck(pawn, breakDef, OMWMulletOverMod.Settings.ChanceFor(breakDef), false, "active Hair_BaldOnly gene");
                return false;
            }
            int freeColonists = pawn.Map.mapPawns.FreeColonistsSpawned.Count;
            float chance = freeColonists <= OMWMulletOverMod.Settings.hairMinimum
                ? 100f
                : OMWMulletOverMod.Settings.ChanceFor(breakDef);
            List<Building> stations = StylingStationsOn(pawn.Map);
            if (stations.NullOrEmpty())
            {
                LogCheck(pawn, breakDef, chance, false, "no styling station on this map");
                return false;
            }
            if (!Rand.Chance(chance / 100f))
            {
                LogCheck(pawn, breakDef, chance, false, "chance roll failed");
                return false;
            }
            if (!TryBeginHaircut(pawn, (MulletOverIntensity)breakDef.intensity, stations, out string reason))
            {
                LogCheck(pawn, breakDef, chance, false, reason);
                return false;
            }
            LogCheck(pawn, breakDef, chance, true, "haircut started");
            return true;
        }

        public static bool TryBeginHaircut(Pawn pawn, MulletOverIntensity intensity)
        {
            if (pawn?.Map == null || !ModsConfig.IdeologyActive) return false;
            List<Building> stations = StylingStationsOn(pawn.Map);
            if (!TryBeginHaircut(pawn, intensity, stations, out string reason))
            {
                Messages.Message("OMW_MulletOver_DebugFailed".Translate(reason), pawn, MessageTypeDefOf.RejectInput, historical: false);
                return false;
            }
            Messages.Message("OMW_MulletOver_DebugStarted".Translate(pawn.Named("PAWN")), pawn, MessageTypeDefOf.PositiveEvent, historical: false);
            return true;
        }

        private static bool TryBeginHaircut(Pawn pawn, MulletOverIntensity intensity, List<Building> stations, out string reason)
        {
            reason = "OMW_MulletOver_DebugReasonNoStylingStation".Translate().ToString();
            if (HasActiveBaldOnlyGene(pawn))
            {
                reason = "OMW_MulletOver_DebugReasonBaldOnly".Translate().ToString();
                return false;
            }
            if (stations.NullOrEmpty()) return false;
            Thing station = GenClosest.ClosestThing_Global_Reachable(pawn.Position, pawn.Map, stations,
                PathEndMode.InteractionCell, TraverseParms.For(pawn), 9999f,
                t => !t.IsForbidden(pawn) && pawn.CanReserve(t));
            if (station == null)
            {
                reason = "OMW_MulletOver_DebugReasonNoReachableStation".Translate().ToString();
                return false;
            }

            List<HairDef> eligible = DefDatabase<HairDef>.AllDefsListForReading
                .Where(h => !h.noGraphic && (int)OMWMulletOverMod.Settings.IntensityFor(h) == (int)intensity)
                .ToList();
            HairDef selectedHair;
            if (eligible.NullOrEmpty())
            {
                // Leave Brittney Allow: bald is the default if hair styles are configured for this mental break.
                selectedHair = HairDefOf.Bald;
            }
            else if (!eligible.TryRandomElement(out selectedHair))
            {
                reason = "OMW_MulletOver_DebugReasonNoEligibleHair".Translate().ToString();
                return false;
            }

            Job job = JobMaker.MakeJob(MulletOverJobDefOf.Mullet_Over, station);
            if (!pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc))
            {
                reason = "OMW_MulletOver_DebugReasonJobFailed".Translate().ToString();
                return false;
            }
            if (!pawn.mindState.mentalStateHandler.TryStartMentalState(MulletOverDefOf.Mullet_Over,
                "OMW_MulletOver_Reason".Translate(), forced: false, forceWake: false, causedByMood: true))
            {
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, startNewJob: false);
                reason = "OMW_MulletOver_DebugReasonStateFailed".Translate().ToString();
                return false;
            }
            if (pawn.MentalState is MentalState_MulletOver mulletState) mulletState.selectedHair = selectedHair;
            LogPickedStyle(intensity, selectedHair);
            reason = "haircut started; selected hairstyle: " + selectedHair.defName;
            return true;
        }

        private static void LogPickedStyle(MulletOverIntensity intensity, HairDef hair)
        {
            if (OMWMulletOverMod.Settings?.debugLogging == true)
                Log.Message($"[OMW] Haircut selected: intensity={intensity}; hairstyle={hair.defName} ({hair.LabelCap}).");
        }

        private static void LogCheck(Pawn pawn, MentalBreakDef breakDef, float chance, bool succeeded, string detail)
        {
            if (OMWMulletOverMod.Settings?.debugLogging == true)
                Log.Message($"[OMW] Mullet Over check for {pawn.LabelShort} / {breakDef.defName}: configured {chance:0.#}% chance; {(succeeded ? "SUCCEEDED" : "FAILED")} ({detail}).");
        }
    }

    public static class Patch_SnapOut_CalmPawnDown
    {
        public static void TryApply(Harmony harmony)
        {
            if (ModLister.GetActiveModWithIdentifier("weilbyte.snapout") == null) return;
            Type workGiverType = AccessTools.TypeByName("SnapOut.WorkGiver_CalmPawnDown");
            var target = workGiverType == null ? null : AccessTools.Method(workGiverType, "JobOnThing", new[] { typeof(Pawn), typeof(Thing), typeof(bool) });
            if (target == null)
            {
                Log.Warning("[OMW] Snap Out! is active, but its calm-down work giver could not be found for compatibility patching.");
                return;
            }
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(Patch_SnapOut_CalmPawnDown), nameof(Prefix)));
        }

        public static bool Prefix(Pawn pawn, Thing targetThing, ref Job __result)
        {
            if (targetThing is Pawn targetPawn && targetPawn.MentalState is MentalState_MulletOver)
            {
                __result = null;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(MentalBreaker), nameof(MentalBreaker.TryDoMentalBreak))]
    public static class Patch_MentalBreaker_TryDoMentalBreak
    {
        public static bool Prefix(MentalBreaker __instance, Pawn ___pawn, MentalBreakDef breakDef, ref bool __result)
        {
            try
            {
                if (!Traverse.Create(__instance).Method("CanHaveMentalBreak").GetValue<bool>()) return true;
                if (breakDef?.Worker == null || !breakDef.Worker.BreakCanOccur(___pawn))
                {
                    __result = false;
                    return false;
                }
                if (!MulletOverLogic.TryReplaceBreak(___pawn, breakDef)) return true;
                __result = true;
                return false;
            }
            catch (Exception ex)
            {
                Log.Warning("[OMW] Mullet Over could not replace a mental break: " + ex);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(DebugToolsPawns), "MentalBreak")]
    public static class Patch_DebugToolsPawns_MentalBreak
    {
        public static void Postfix(ref List<DebugActionNode> __result)
        {
            if (__result == null) return;
            HashSet<string> listedBreakDefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DebugActionNode node in __result)
            {
                MentalBreakDef def = DefDatabase<MentalBreakDef>.GetNamedSilentFail(node.label);
                if (def == null || node.pawnAction == null) continue;
                listedBreakDefs.Add(def.defName);
                Action<Pawn> vanillaAction = node.pawnAction;
                MentalBreakDef selectedDef = def;
                node.pawnAction = pawn =>
                {
                    if (selectedDef.Worker == null || !selectedDef.Worker.BreakCanOccur(pawn)) return;
                    if (!MulletOverLogic.TryReplaceBreak(pawn, selectedDef)) vanillaAction(pawn);
                    DebugActionsUtility.DustPuffFrom(pawn);
                };
            }
        }
    }

    public sealed class MulletOverScheduledBreak : IExposable
    {
        public Pawn pawn;
        public MentalBreakDef breakDef;
        public int triggerTick;

        public void ExposeData()
        {
            Scribe_References.Look(ref pawn, "pawn");
            Scribe_Defs.Look(ref breakDef, "breakDef");
            Scribe_Values.Look(ref triggerTick, "triggerTick", 0);
        }
    }

    public sealed class MulletOverScheduledBreaks : GameComponent
    {
        private List<MulletOverScheduledBreak> scheduled = new List<MulletOverScheduledBreak>();

        public MulletOverScheduledBreaks(Game game)
        {
        }

        public void Schedule(IList<Pawn> pawns, IList<MentalBreakDef> breakDefs, int triggerTick)
        {
            for (int i = 0; i < pawns.Count && i < breakDefs.Count; i++)
                scheduled.Add(new MulletOverScheduledBreak { pawn = pawns[i], breakDef = breakDefs[i], triggerTick = triggerTick });
        }

        public override void GameComponentTick()
        {
            for (int i = scheduled.Count - 1; i >= 0; i--)
            {
                MulletOverScheduledBreak entry = scheduled[i];
                if (Find.TickManager.TicksGame < entry.triggerTick) continue;
                scheduled.RemoveAt(i);
                if (entry.pawn?.Spawned != true || entry.pawn.Dead || entry.breakDef == null) continue;
                bool started = entry.pawn.mindState.mentalBreaker.TryDoMentalBreak("MentalStateReason_Mood".Translate(), entry.breakDef);
                if (!started) Log.Warning("[OMW] Scheduled debug mental break did not start: " + entry.breakDef.defName + " for " + entry.pawn.LabelShort + ".");
            }
        }

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref scheduled, "scheduledBreaks", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) scheduled ??= new List<MulletOverScheduledBreak>();
        }
    }

}
