using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace OMWMulletOver
{    
    public class MulletOverSettings : ModSettings
    {
        public Dictionary<string, float> breakChances = new Dictionary<string, float>();
        public Dictionary<string, MulletOverIntensity> hairIntensities = new Dictionary<string, MulletOverIntensity>();
        public Dictionary<string, bool> hairColorDisabled = new Dictionary<string, bool>();
        public int hairMinimum = 1;
        public bool debugLogging;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref breakChances, "breakChances", LookMode.Value, LookMode.Value);
            Scribe_Collections.Look(ref hairIntensities, "hairIntensities", LookMode.Value, LookMode.Value);
            Scribe_Collections.Look(ref hairColorDisabled, "hairColorDisabled", LookMode.Value, LookMode.Value);
            Scribe_Values.Look(ref hairMinimum, "hairMinimum", 1);
            Scribe_Values.Look(ref debugLogging, "debugLogging", false);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                breakChances ??= new Dictionary<string, float>();
                hairIntensities ??= new Dictionary<string, MulletOverIntensity>();
                hairColorDisabled ??= new Dictionary<string, bool>();
                if (!HairMinimumOptions.Contains(hairMinimum)) hairMinimum = 1;
            }
        }

        public static readonly int[] HairMinimumOptions = { 0, 1, 2, 3, 4, 5, 7, 10, 12, 15, 20, 25, 30, 35, 40, 45, 50, 60, 70, 80, 90, 100, 120 };

        public float ChanceFor(MentalBreakDef def)
        {
            if (breakChances.TryGetValue(def.defName, out float chance)) return Mathf.Clamp(chance, 0f, 100f);
            return def.intensity switch
            {
                MentalBreakIntensity.Minor => 30f,
                MentalBreakIntensity.Major => 15f,
                MentalBreakIntensity.Extreme => 5f,
                _ => 0f
            };
        }

        public MulletOverIntensity IntensityFor(HairDef hair)
        {
            if (hairIntensities.TryGetValue(hair.defName, out MulletOverIntensity value)) return value;
            OMW_MulletOverDef def = DefDatabase<OMW_MulletOverDef>.GetNamedSilentFail(hair.defName);
            return def?.intensity ?? MulletOverIntensity.Off;
        }

        public void ResetHairSettingsToDefaults()
        {
            hairIntensities.Clear();
            foreach (HairDef hair in DefDatabase<HairDef>.AllDefsListForReading)
            {
                OMW_MulletOverDef def = DefDatabase<OMW_MulletOverDef>.GetNamedSilentFail(hair.defName);
                if (def != null) hairIntensities[hair.defName] = def.intensity;
            }
        }

        public bool HairColorDisabled(ColorDef color)
        {
            if (hairColorDisabled.TryGetValue(color.defName, out bool disabled)) return disabled;
            return DefDatabase<OMW_MulletOverHairColorDef>.GetNamedSilentFail(color.defName) != null;
        }

        public void SetHairColorDisabled(ColorDef color, bool disabled) => hairColorDisabled[color.defName] = disabled;

        public void ResetHairColorsToDefaults() => hairColorDisabled.Clear();

        public List<ColorDef> HairColorsAtStylingStations()
        {
            List<ColorDef> available = new List<ColorDef>();
            foreach (ColorDef color in DefDatabase<ColorDef>.AllDefsListForReading)
            {
                if (!color.displayInStylingStationUI || available.Any(existing => existing.color.WithinDiffThresholdFrom(color.color, 0.15f)))
                    continue;
                available.Add(color);
            }
            return available;
        }

        public List<ColorDef> HairColorsAvailableAtStylingStations() =>
            HairColorsAtStylingStations().Where(color => !HairColorDisabled(color)).ToList();
    }
}