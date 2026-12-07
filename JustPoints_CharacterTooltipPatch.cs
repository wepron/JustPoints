using HarmonyLib;
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ViewModelCollection.CharacterDeveloper;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Localization;

namespace JustPoints
{
    public static class JustPointsCharacterTooltipPatch
    {
        private static bool _applied = false;
        private static readonly ConditionalWeakTable<HintViewModel, string> _baseHintTexts =
            new ConditionalWeakTable<HintViewModel, string>();

        public static void Apply(Harmony harmony)
        {
            if (_applied || harmony == null) return;
            _applied = true;

            try
            {
                Type vmType = typeof(CharacterDeveloperVM);
                MethodInfo postfix = typeof(JustPointsCharacterTooltipPatch).GetMethod(
                    nameof(UpdateTooltipsPostfix), BindingFlags.Public | BindingFlags.Static);

                MethodInfo refreshMethod = vmType.GetMethod("RefreshValues", BindingFlags.Public | BindingFlags.Instance);
                if (refreshMethod != null && postfix != null)
                {
                    harmony.Patch(refreshMethod, postfix: new HarmonyMethod(postfix));
                    JustPointsLogger.Info("Harmony patched CharacterDeveloperVM.RefreshValues for tooltips.");
                }

                PropertyInfo currentCharProp = vmType.GetProperty("CurrentCharacter", BindingFlags.Public | BindingFlags.Instance);
                MethodInfo setCurrentChar = currentCharProp?.GetSetMethod(true);
                if (setCurrentChar != null && postfix != null)
                {
                    harmony.Patch(setCurrentChar, postfix: new HarmonyMethod(postfix));
                    JustPointsLogger.Info("Harmony patched CharacterDeveloperVM.set_CurrentCharacter for tooltips.");
                }
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("JustPointsCharacterTooltipPatch.Apply", ex);
            }
        }

        public static void UpdateTooltipsPostfix(CharacterDeveloperVM __instance)
        {
            try
            {
                if (__instance == null) return;

                var settings = JustPointsSettings.Instance;
                if (settings == null || !settings.EnableMod) return;

                Hero hero = __instance.CurrentCharacter?.Hero;
                if (hero == null || hero.Clan != Hero.MainHero?.Clan) return;

                bool isPlayer = hero == Hero.MainHero;
                bool isCompanion = !isPlayer && hero.IsWanderer;
                bool isFamily = !isPlayer && !isCompanion;

                // --- Тултип для очков характеристик (слева) ---
                bool attrEnabled = isPlayer ? settings.EnablePlayerAttribute : (isFamily ? settings.EnableFamilyAttribute : settings.EnableCompanionAttribute);
                int attrReq = isPlayer ? settings.PlayerKillsPerAttribute : (isFamily ? settings.FamilyKillsPerAttribute : settings.CompanionKillsPerAttribute);

                if (__instance.UnspentAttributePointsHint != null)
                {
                    if (attrEnabled && attrReq > 0)
                    {
                        int curAttrKills = settings.GetKillsForAttribute(hero);
                        TextObject attrLine = new TextObject("{=JP_TooltipAttr}Just Points: {CUR} / {REQ} kills to next attribute point.");
                        attrLine.SetTextVariable("CUR", curAttrKills);
                        attrLine.SetTextVariable("REQ", attrReq);

                        SetHintExtraLine(__instance.UnspentAttributePointsHint, attrLine.ToString());
                    }
                    else
                    {
                        SetHintExtraLine(__instance.UnspentAttributePointsHint, null);
                    }
                }

                // --- Тултип для очков фокуса (справа) ---
                bool focusEnabled = isPlayer ? settings.EnablePlayerFocus : (isFamily ? settings.EnableFamilyFocus : settings.EnableCompanionFocus);
                int focusReq = isPlayer ? settings.PlayerKillsPerFocus : (isFamily ? settings.FamilyKillsPerFocus : settings.CompanionKillsPerFocus);

                if (__instance.UnspentCharacterPointsHint != null)
                {
                    if (focusEnabled && focusReq > 0)
                    {
                        int curFocusKills = settings.GetKillsForFocus(hero);
                        TextObject focusLine = new TextObject("{=JP_TooltipFocus}Just Points: {CUR} / {REQ} kills to next focus point.");
                        focusLine.SetTextVariable("CUR", curFocusKills);
                        focusLine.SetTextVariable("REQ", focusReq);

                        SetHintExtraLine(__instance.UnspentCharacterPointsHint, focusLine.ToString());
                    }
                    else
                    {
                        SetHintExtraLine(__instance.UnspentCharacterPointsHint, null);
                    }
                }
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("UpdateTooltipsPostfix", ex);
            }
        }

        private static void SetHintExtraLine(HintViewModel hintVm, string extraLine)
        {
            if (hintVm == null) return;

            string current = hintVm.HintText?.ToString() ?? string.Empty;

            if (!_baseHintTexts.TryGetValue(hintVm, out string baseText))
            {
                int markerIdx = current.IndexOf("\n\nJust Points:", StringComparison.Ordinal);
                baseText = markerIdx >= 0 ? current.Substring(0, markerIdx) : current;
                _baseHintTexts.Add(hintVm, baseText);
            }

            string combined = string.IsNullOrEmpty(extraLine)
                ? baseText
                : (string.IsNullOrEmpty(baseText) ? extraLine : baseText + "\n\n" + extraLine);

            hintVm.HintText = new TextObject("{=!}" + combined);
        }
    }
}
