using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.Global;
using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;

namespace JustPoints
{
    public sealed class HeroCombatData
    {
        // Буферы прогресса очков
        public int Kills { get; set; }
        public int KO { get; set; }
        public int FocusKills { get; set; }
        public int AttrKills { get; set; }

        // Общая боевая статистика
        public int StatKills { get; set; }
        public int StatKO { get; set; }
        public int StatHeroesDefeated { get; set; }
        public int StatBattles { get; set; }
        public int StatWins { get; set; }
        public int StatLosses { get; set; }
        public int StatDowns { get; set; }
        public int StatBestBattle { get; set; }
        public int StatBestStreak { get; set; }
        public int StatCurStreak { get; set; }

        // Бонус от мода Just Points
        public int BonusFocusAwarded { get; set; }
        public int BonusAttrAwarded { get; set; }

        // Нейтрализации по тирам врагов (Tier -> Count)
        public Dictionary<int, int> TierTakedowns { get; set; } = new Dictionary<int, int>();

        // Военная летопись по типам сражений
        public int FieldAttackWins { get; set; }
        public int FieldAttackLosses { get; set; }
        public int FieldDefenseWins { get; set; }
        public int FieldDefenseLosses { get; set; }
        public int SiegeAttackWins { get; set; }
        public int SiegeAttackLosses { get; set; }
        public int SiegeDefenseWins { get; set; }
        public int SiegeDefenseLosses { get; set; }
        public int HideoutWins { get; set; }
        public int HideoutLosses { get; set; }

        // Командование отрядом
        public int CommanderWins { get; set; }
        public int CommanderLosses { get; set; }
    }

    public class JustPointsSettings : AttributeGlobalSettings<JustPointsSettings>
    {
        public override string Id => "JustPointsSettings";
        public override string DisplayName => "Just Points";
        public override string FormatType => "json";

        // =============================================================
        // MAIN
        // =============================================================

        private bool _enableMod = true;
        [SettingPropertyGroup("{=JP_GroupMain}Main", GroupOrder = -1)]
        [SettingPropertyBool("{=JP_EnableMod}Enable mod", Order = 0, RequireRestart = false,
            HintText = "{=JP_EnableMod_Hint}Master switch for all features.")]
        public bool EnableMod
        {
            get => _enableMod;
            set
            {
                if (_enableMod != value)
                {
                    _enableMod = value;
                    OnPropertyChanged(nameof(EnableMod));
                    JustPointsLogger.Info($"Setting changed: EnableMod = {value}");
                }
            }
        }

        private bool _enableHerosPathIntegration = true;
        [SettingPropertyGroup("{=JP_GroupMain}Main")]
        [SettingPropertyBool("{=JP_EnableHerosPath}Integrate with Hero's Path", Order = 1, RequireRestart = false,
            HintText = "{=JP_EnableHerosPath_Hint}If Hero's Path - Auto Build Assignment is installed, triggers template auto-assignment right after battle instead of waiting for the next level-up.")]
        public bool EnableHerosPathIntegration
        {
            get => _enableHerosPathIntegration;
            set
            {
                if (_enableHerosPathIntegration != value)
                {
                    _enableHerosPathIntegration = value;
                    OnPropertyChanged(nameof(EnableHerosPathIntegration));
                    JustPointsLogger.Info($"Setting changed: EnableHerosPathIntegration = {value}");
                }
            }
        }

        private bool _showNotifications = true;
        [SettingPropertyGroup("{=JP_GroupMain}Main")]
        [SettingPropertyBool("{=JP_ShowNotifications}Show chat notifications", Order = 2, RequireRestart = false,
            HintText = "{=JP_ShowNotifications_Hint}Display a summary message in the bottom-left log when clan members earn focus or attribute points after battle.")]
        public bool ShowNotifications
        {
            get => _showNotifications;
            set
            {
                if (_showNotifications != value)
                {
                    _showNotifications = value;
                    OnPropertyChanged(nameof(ShowNotifications));
                    JustPointsLogger.Info($"Setting changed: ShowNotifications = {value}");
                }
            }
        }

        private bool _showCombatStatsInEncyclopedia = true;
        [SettingPropertyGroup("{=JP_GroupMain}Main")]
        [SettingPropertyBool("{=JP_ShowEncyclopediaStats}Show combat statistics in Encyclopedia", Order = 3, RequireRestart = false,
            HintText = "{=JP_ShowEncyclopediaStats_Hint}Display detailed combat statistics for clan heroes in the Information section of their Encyclopedia page.")]
        public bool ShowCombatStatsInEncyclopedia
        {
            get => _showCombatStatsInEncyclopedia;
            set
            {
                if (_showCombatStatsInEncyclopedia != value)
                {
                    _showCombatStatsInEncyclopedia = value;
                    OnPropertyChanged(nameof(ShowCombatStatsInEncyclopedia));
                    JustPointsLogger.Info($"Setting changed: ShowCombatStatsInEncyclopedia = {value}");
                }
            }
        }

        private bool _countSimulatedBattles = true;
        [SettingPropertyGroup("{=JP_GroupMain}Main")]
        [SettingPropertyBool("{=JP_CountSimulated}Count simulated battles (Send Troops)", Order = 4, RequireRestart = false,
            HintText = "{=JP_CountSimulated_Hint}Count kills and knockouts scored by your clan heroes during auto-resolved (simulated) battles.")]
        public bool CountSimulatedBattles
        {
            get => _countSimulatedBattles;
            set
            {
                if (_countSimulatedBattles != value)
                {
                    _countSimulatedBattles = value;
                    OnPropertyChanged(nameof(CountSimulatedBattles));
                    JustPointsLogger.Info($"Setting changed: CountSimulatedBattles = {value}");
                }
            }
        }

        private bool _countClanSimulatedBattles = true;
        [SettingPropertyGroup("{=JP_GroupMain}Main")]
        [SettingPropertyBool("{=JP_CountClanSimulated}Count other clan parties' simulated battles", Order = 5, RequireRestart = false,
            HintText = "{=JP_CountClanSimulated_Hint}Count kills and knockouts scored by your clan members leading or fighting in separate clan parties, caravans, or sieges across the map.")]
        public bool CountClanSimulatedBattles
        {
            get => _countClanSimulatedBattles;
            set
            {
                if (_countClanSimulatedBattles != value)
                {
                    _countClanSimulatedBattles = value;
                    OnPropertyChanged(nameof(CountClanSimulatedBattles));
                    JustPointsLogger.Info($"Setting changed: CountClanSimulatedBattles = {value}");
                }
            }
        }

        // =============================================================
        // KNOCKOUTS
        // =============================================================

        private bool _countKnockouts = true;
        [SettingPropertyGroup("{=JP_GroupKnockouts}Knockouts", GroupOrder = 5)]
        [SettingPropertyBool("{=JP_CountKnockouts}Count knockouts (unconscious)", Order = 0, RequireRestart = false,
            HintText = "{=JP_CountKnockouts_Hint}Convert non-lethal knockouts (blunt weapons, charge damage, etc.) into kills at the configured exchange rate.")]
        public bool CountKnockouts
        {
            get => _countKnockouts;
            set
            {
                if (_countKnockouts != value)
                {
                    _countKnockouts = value;
                    OnPropertyChanged(nameof(CountKnockouts));
                    JustPointsLogger.Info($"Setting changed: CountKnockouts = {value}");
                }
            }
        }

        [SettingPropertyGroup("{=JP_GroupKnockouts}Knockouts")]
        [SettingPropertyInteger("{=JP_KnockoutsPerKill}Knockouts per 1 kill", 1, 100, Order = 1, RequireRestart = false,
            HintText = "{=JP_KnockoutsPerKill_Hint}How many enemy knockouts equal 1 full kill for focus and attribute progression.")]
        public int KnockoutsPerKill { get; set; } = 5;

        // =============================================================
        // FOCUS POINTS
        // =============================================================

        private bool _enablePlayerFocus = true;
        [SettingPropertyGroup("{=JP_GroupFocus}Focus Points", GroupOrder = 10)]
        [SettingPropertyBool("{=JP_EnablePlayerFocus}Enable (Player)", Order = 0, RequireRestart = false,
            HintText = "{=JP_EnablePlayerFocus_Hint}Enable focus points from kills for player.")]
        public bool EnablePlayerFocus
        {
            get => _enablePlayerFocus;
            set { if (_enablePlayerFocus != value) { _enablePlayerFocus = value; OnPropertyChanged(nameof(EnablePlayerFocus)); } }
        }

        [SettingPropertyGroup("{=JP_GroupFocus}Focus Points")]
        [SettingPropertyInteger("{=JP_PlayerKillsPerFocus}Kills per focus point (Player)", 1, 5000, Order = 1, RequireRestart = false,
            HintText = "{=JP_PlayerKillsPerFocus_Hint}Kills required to gain 1 focus point for player.")]
        public int PlayerKillsPerFocus { get; set; } = 50;

        private bool _enableFamilyFocus = true;
        [SettingPropertyGroup("{=JP_GroupFocus}Focus Points")]
        [SettingPropertyBool("{=JP_EnableFamilyFocus}Enable (Family)", Order = 2, RequireRestart = false,
HintText = "{=JP_EnableFamilyFocus_Hint}Enable focus points from kills for family members.")]
        public bool EnableFamilyFocus
        {
            get => _enableFamilyFocus;
            set { if (_enableFamilyFocus != value) { _enableFamilyFocus = value; OnPropertyChanged(nameof(EnableFamilyFocus)); } }
        }
        [SettingPropertyGroup("{=JP_GroupFocus}Focus Points")]
        [SettingPropertyInteger("{=JP_FamilyKillsPerFocus}Kills per focus point (Family)", 1, 5000, Order = 3, RequireRestart = false,
        HintText = "{=JP_FamilyKillsPerFocus_Hint}Kills required to gain 1 focus point for family members.")]
        public int FamilyKillsPerFocus { get; set; } = 15;
        private bool _enableCompanionFocus = true;
        [SettingPropertyGroup("{=JP_GroupFocus}Focus Points")]
        [SettingPropertyBool("{=JP_EnableCompanionFocus}Enable (Companions)", Order = 4, RequireRestart = false,
        HintText = "{=JP_EnableCompanionFocus_Hint}Enable focus points from kills for companions.")]
        public bool EnableCompanionFocus
        {
            get => _enableCompanionFocus;
            set { if (_enableCompanionFocus != value) { _enableCompanionFocus = value; OnPropertyChanged(nameof(EnableCompanionFocus)); } }
        }
        [SettingPropertyGroup("{=JP_GroupFocus}Focus Points")]
        [SettingPropertyInteger("{=JP_CompanionKillsPerFocus}Kills per focus point (Companions)", 1, 5000, Order = 5, RequireRestart = false,
        HintText = "{=JP_CompanionKillsPerFocus_Hint}Kills required to gain 1 focus point for companions.")]
        public int CompanionKillsPerFocus { get; set; } = 15;
        // =============================================================
        // ATTRIBUTE POINTS
        // =============================================================
        private bool _enablePlayerAttribute = true;
        [SettingPropertyGroup("{=JP_GroupAttribute}Attribute Points", GroupOrder = 20)]
        [SettingPropertyBool("{=JP_EnablePlayerAttribute}Enable (Player)", Order = 0, RequireRestart = false,
        HintText = "{=JP_EnablePlayerAttribute_Hint}Enable attribute points from kills for player.")]
        public bool EnablePlayerAttribute
        {
            get => _enablePlayerAttribute;
            set { if (_enablePlayerAttribute != value) { _enablePlayerAttribute = value; OnPropertyChanged(nameof(EnablePlayerAttribute)); } }
        }
        [SettingPropertyGroup("{=JP_GroupAttribute}Attribute Points")]
        [SettingPropertyInteger("{=JP_PlayerKillsPerAttribute}Kills per attribute point (Player)", 1, 5000, Order = 1, RequireRestart = false,
        HintText = "{=JP_PlayerKillsPerAttribute_Hint}Kills required to gain 1 attribute point for player.")]
        public int PlayerKillsPerAttribute { get; set; } = 200;
        private bool _enableFamilyAttribute = true;
        [SettingPropertyGroup("{=JP_GroupAttribute}Attribute Points")]
        [SettingPropertyBool("{=JP_EnableFamilyAttribute}Enable (Family)", Order = 2, RequireRestart = false,
        HintText = "{=JP_EnableFamilyAttribute_Hint}Enable attribute points from kills for family members.")]
        public bool EnableFamilyAttribute
        {
            get => _enableFamilyAttribute;
            set { if (_enableFamilyAttribute != value) { _enableFamilyAttribute = value; OnPropertyChanged(nameof(EnableFamilyAttribute)); } }
        }
        [SettingPropertyGroup("{=JP_GroupAttribute}Attribute Points")]
        [SettingPropertyInteger("{=JP_FamilyKillsPerAttribute}Kills per attribute point (Family)", 1, 5000, Order = 3, RequireRestart = false,
        HintText = "{=JP_FamilyKillsPerAttribute_Hint}Kills required to gain 1 attribute point for family members.")]
        public int FamilyKillsPerAttribute { get; set; } = 60;
        private bool _enableCompanionAttribute = true;
        [SettingPropertyGroup("{=JP_GroupAttribute}Attribute Points")]
        [SettingPropertyBool("{=JP_EnableCompanionAttribute}Enable (Companions)", Order = 4, RequireRestart = false,
        HintText = "{=JP_EnableCompanionAttribute_Hint}Enable attribute points from kills for companions.")]
        public bool EnableCompanionAttribute
        {
            get => _enableCompanionAttribute;
            set { if (_enableCompanionAttribute != value) { _enableCompanionAttribute = value; OnPropertyChanged(nameof(EnableCompanionAttribute)); } }
        }
        [SettingPropertyGroup("{=JP_GroupAttribute}Attribute Points")]
        [SettingPropertyInteger("{=JP_CompanionKillsPerAttribute}Kills per attribute point (Companions)", 1, 5000, Order = 5, RequireRestart = false,
        HintText = "{=JP_CompanionKillsPerAttribute_Hint}Kills required to gain 1 attribute point for companions.")]
        public int CompanionKillsPerAttribute { get; set; } = 60;
        // =============================================================
        // LOGGING
        // =============================================================
        private bool _enableLogging = false;
        [SettingPropertyGroup("{=JP_GroupLogging}Logging", GroupOrder = 100)]
        [SettingPropertyBool("{=JP_EnableLogging}Enable logging", Order = 0, RequireRestart = false,
        HintText = @"{=JP_EnableLogging_Hint}Write detailed diagnostic logs to Documents\Mount and Blade II Bannerlord\Configs\JustPoints\Logs.")]
        public bool EnableLogging
        {
            get => _enableLogging;
            set
            {
                if (_enableLogging != value)
                {
                    _enableLogging = value;
                    OnPropertyChanged(nameof(EnableLogging));
                    JustPointsLogger.Info($"Setting changed: EnableLogging = {value}", force: true);
                }
            }
        }
        // =============================================================
        // RUNTIME STORAGE (приватное поле — НЕ утекает в JSON MCM)
        // =============================================================
        private readonly Dictionary<string, HeroCombatData> _heroData = new Dictionary<string, HeroCombatData>(StringComparer.Ordinal);
        public Dictionary<string, HeroCombatData> GetAllHeroData() => _heroData;
        public void ClearAllRuntimeData()
        {
            _heroData.Clear();
        }
        public HeroCombatData GetOrCreateHeroData(Hero hero)
        {
            if (hero == null || string.IsNullOrEmpty(hero.StringId)) return null;
            return GetOrCreateHeroDataById(hero.StringId);
        }
        public HeroCombatData GetOrCreateHeroDataById(string heroId)
        {
            if (string.IsNullOrEmpty(heroId)) return null;
            if (!_heroData.TryGetValue(heroId, out HeroCombatData data) || data == null)
            {
                data = new HeroCombatData();
                _heroData[heroId] = data;
            }
            if (data.TierTakedowns == null)
                data.TierTakedowns = new Dictionary<int, int>();
            return data;
        }
        public HeroCombatData TryGetHeroData(Hero hero)
        {
            if (hero == null || string.IsNullOrEmpty(hero.StringId)) return null;
            return _heroData.TryGetValue(hero.StringId, out HeroCombatData data) ? data : null;
        }
        // Progression helpers
        public int GetKillsForHero(Hero hero) => TryGetHeroData(hero)?.Kills ?? 0;
        public void SetKillsForHero(Hero hero, int kills) { var d = GetOrCreateHeroData(hero); if (d != null) d.Kills = Math.Max(0, kills); }
        public void AddKillsForHero(Hero hero, int killsToAdd) { if (killsToAdd > 0) SetKillsForHero(hero, GetKillsForHero(hero) + killsToAdd); }
        public int GetKnockoutsForHero(Hero hero) => TryGetHeroData(hero)?.KO ?? 0;
        public void SetKnockoutsForHero(Hero hero, int knockouts) { var d = GetOrCreateHeroData(hero); if (d != null) d.KO = Math.Max(0, knockouts); }
        public void AddKnockoutsForHero(Hero hero, int knockoutsToAdd) { if (knockoutsToAdd > 0) SetKnockoutsForHero(hero, GetKnockoutsForHero(hero) + knockoutsToAdd); }
        public int GetKillsForFocus(Hero hero) => TryGetHeroData(hero)?.FocusKills ?? 0;
        public void SetKillsForFocus(Hero hero, int kills) { var d = GetOrCreateHeroData(hero); if (d != null) d.FocusKills = Math.Max(0, kills); }
        public void AddKillsForFocus(Hero hero, int killsToAdd) { if (killsToAdd > 0) SetKillsForFocus(hero, GetKillsForFocus(hero) + killsToAdd); }
        public int GetKillsForAttribute(Hero hero) => TryGetHeroData(hero)?.AttrKills ?? 0;
        public void SetKillsForAttribute(Hero hero, int kills) { var d = GetOrCreateHeroData(hero); if (d != null) d.AttrKills = Math.Max(0, kills); }
        public void AddKillsForAttribute(Hero hero, int killsToAdd) { if (killsToAdd > 0) SetKillsForAttribute(hero, GetKillsForAttribute(hero) + killsToAdd); }
        public static void LogMcmError(string context, Exception ex) => JustPointsLogger.Error($"MCM:{context}", ex);
    }
}