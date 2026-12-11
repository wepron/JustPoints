using System;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Extensions;
using TaleWorlds.Core;

namespace JustPoints
{
    internal static class JustPointsHerosPathIntegration
    {
        private static bool _herosPathChecked = false;
        private static PropertyInfo _hpTemplateStoreInstanceProp;
        private static PropertyInfo _hpTemplateListProp;
        private static MethodInfo _hpFindHeroTemplateMethod;
        private static ConstructorInfo _hpHeroTargetCtor;
        private static MethodInfo _hpCatchUpMethod;

        private static void InitHerosPathReflection()
        {
            if (_herosPathChecked) return;
            _herosPathChecked = true;
            try
            {
                Assembly hpAssembly = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(a => a.GetName().Name.StartsWith("HeroPathAutoBuildAssignment", StringComparison.OrdinalIgnoreCase));

                if (hpAssembly == null)
                {
                    JustPointsLogger.Info("Hero's Path assembly not found (optional integration skipped).");
                    return;
                }

                Type storeType = hpAssembly.GetType("HeroPathAutoBuildAssignment.Data.TemplateStore");

                Type charUtilsType = hpAssembly.GetType("HeroPathAutoBuildAssignment.Utils.TemplateHeroUtils")
                                  ?? hpAssembly.GetType("HeroPathAutoBuildAssignment.Utils.CharacterUtils");

                Type targetType = hpAssembly.GetType("HeroPathAutoBuildAssignment.AutoAssignment.HeroAutoAssignTarget")
                               ?? hpAssembly.GetType("HeroPathAutoBuildAssignment.Models.HeroAutoAssignTarget");

                Type autoAssignType = hpAssembly.GetType("HeroPathAutoBuildAssignment.AutoAssignment.AutoAssign")
                                   ?? hpAssembly.GetType("HeroPathAutoBuildAssignment.Behaviors.AutoAssign");

                if (storeType == null || charUtilsType == null || targetType == null || autoAssignType == null)
                {
                    JustPointsLogger.Warn("Hero's Path detected, but expected types were not found.");
                    return;
                }

                _hpTemplateStoreInstanceProp = storeType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                _hpTemplateListProp = storeType.GetProperty("TemplateList", BindingFlags.Public | BindingFlags.Instance);
                _hpFindHeroTemplateMethod = charUtilsType.GetMethod("FindHeroAssignedTemplate", BindingFlags.Public | BindingFlags.Static);
                _hpHeroTargetCtor = targetType.GetConstructor(new[] { typeof(Hero) });
                _hpCatchUpMethod = autoAssignType.GetMethod("CatchUpAssignedHero", BindingFlags.Public | BindingFlags.Static);

                if (_hpTemplateStoreInstanceProp != null && _hpTemplateListProp != null &&
                    _hpFindHeroTemplateMethod != null && _hpHeroTargetCtor != null && _hpCatchUpMethod != null)
                {
                    JustPointsLogger.Info("Hero's Path integration initialized successfully.");
                }
                else
                {
                    JustPointsLogger.Warn("Hero's Path detected, but one or more reflection members are missing.");
                    _hpCatchUpMethod = null;
                }
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("InitHerosPathReflection", ex);
                _hpCatchUpMethod = null;
            }
        }

        public static void TryTriggerHerosPath(Hero hero)
        {
            try
            {
                var settings = JustPointsSettings.Instance;
                if (settings == null || !settings.EnableHerosPathIntegration) return;

                InitHerosPathReflection();
                if (_hpCatchUpMethod == null || hero == null) return;

                object storeInstance = _hpTemplateStoreInstanceProp.GetValue(null);
                if (storeInstance == null) return;

                object templateList = _hpTemplateListProp.GetValue(storeInstance);
                if (templateList == null) return;

                object assignedTemplate = _hpFindHeroTemplateMethod.Invoke(null, new object[] { hero, templateList });
                if (assignedTemplate == null) return;

                object target = _hpHeroTargetCtor.Invoke(new object[] { hero });
                if (target == null) return;

                _hpCatchUpMethod.Invoke(null, new object[] { target, assignedTemplate });
                JustPointsLogger.Info($"Triggered Hero's Path CatchUpAssignedHero for '{hero.Name}' ({hero.StringId}).");

                // Fallback: Hero's Path перестаёт тратить очки характеристик, если все 90 квадратиков фокуса заполнены.
                if (hero.HeroDeveloper != null &&
                    hero.HeroDeveloper.UnspentAttributePoints > 0 &&
                    !JustPointsProgression.CanHeroSpendMoreFocus(hero) &&
                    JustPointsProgression.CanHeroSpendMoreAttributes(hero))
                {
                    int maxAttr = Campaign.Current?.Models?.CharacterDevelopmentModel?.MaxAttribute ?? 10;
                    var attributes = new[]
                    {
                        DefaultCharacterAttributes.Vigor,
                        DefaultCharacterAttributes.Control,
                        DefaultCharacterAttributes.Endurance,
                        DefaultCharacterAttributes.Cunning,
                        DefaultCharacterAttributes.Social,
                        DefaultCharacterAttributes.Intelligence,
                    };

                    while (hero.HeroDeveloper.UnspentAttributePoints > 0 && JustPointsProgression.CanHeroSpendMoreAttributes(hero))
                    {
                        CharacterAttribute lowestAttr = null;
                        int lowestVal = int.MaxValue;
                        foreach (var attr in attributes)
                        {
                            if (attr == null) continue;
                            int val = hero.GetAttributeValue(attr);
                            if (val < maxAttr && val < lowestVal)
                            {
                                lowestVal = val;
                                lowestAttr = attr;
                            }
                        }
                        if (lowestAttr == null) break;
                        hero.HeroDeveloper.AddAttribute(lowestAttr, 1, true);
                    }
                    JustPointsLogger.Info($"Filled remaining attributes up to cap for '{hero.Name}' ({hero.StringId}).");
                }
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error($"TryTriggerHerosPath({hero?.StringId ?? "null"})", ex);
            }
        }
    }
}